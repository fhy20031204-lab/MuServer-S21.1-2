using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private readonly Guid _saveOutboxOwner = Guid.NewGuid();
    private sealed record RetainedSave(string Account, string Name, DateTime CreatedUtc, byte[] Frame, Guid Owner);
    private sealed record RetainedRuudSave(string Account, string Name, DateTime CreatedUtc, byte[] Frame, Guid Owner);
    private string SaveOutboxPath => Path.Combine(Path.GetFullPath(_options.PendingSaveDirectory,
        AppContext.BaseDirectory), _config.ServerCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
    private string RetainedSavePath((string Account, string Name) key) => Path.Combine(SaveOutboxPath,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Account + "\0" + key.Name))) + ".json");
    private string RuudOutboxPath => Path.Combine(SaveOutboxPath, "ruud");
    private string RetainedRuudSavePath((string Account, string Name) key) => Path.Combine(RuudOutboxPath,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Account + "\0" + key.Name))) + ".json");

    private void RetainFailedRuudSave((string Account, string Name) key, byte[] frame)
    {
        try
        {
            Directory.CreateDirectory(RuudOutboxPath);
            string path = RetainedRuudSavePath(key), temporary = path + ".tmp";
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new RetainedRuudSave(key.Account, key.Name, DateTime.UtcNow, frame, _saveOutboxOwner));
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { file.Write(data); file.Flush(flushToDisk: true); }
            File.Move(temporary, path, overwrite: true);
            File.Delete(path + ".expired");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _log.Warn($"[RuudSave] CRITICAL: durable wallet outbox write failed ({error.GetType().Name})"); }
    }

    private bool HasRetainedRuudSave((string Account, string Name) key) =>
        File.Exists(RetainedRuudSavePath(key)) || File.Exists(RetainedRuudSavePath(key) + ".expired");

    // 判定读 .json 与 .json.expired 两个名字，故提交成功后必须一并清掉 .expired；
    // 只删 .json 会让 HasRetained* 永远为真，该角色的存档位被一张过期图永久占住。
    private void RemoveRetainedRuudSave((string Account, string Name) key)
    {
        try
        {
            string path = RetainedRuudSavePath(key);
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".expired")) File.Delete(path + ".expired");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _log.Warn($"[RuudSave] sent update retained on disk: {error.GetType().Name}; review before restart"); }
    }

    private void LoadRetainedRuudSave((string Account, string Name) key)
    {
        string path = RetainedRuudSavePath(key);
        if (!File.Exists(path) || _pendingRuudSaves.ContainsKey(key)) return;
        try
        {
            if (new FileInfo(path).Length > 4096) { File.Move(path, path + ".expired", overwrite: true); return; }
            RetainedRuudSave? save;
            try { save = JsonSerializer.Deserialize<RetainedRuudSave>(File.ReadAllBytes(path)); }
            catch (JsonException) { File.Move(path, path + ".expired", overwrite: true); return; }
            if (save is null || save.Account != key.Account || save.Name != key.Name
                || !IsValidRuudSaveFrame(save.Frame, save.Name) || save.Owner != _saveOutboxOwner
                || DateTime.UtcNow - save.CreatedUtc > TimeSpan.FromMilliseconds(_options.PendingSaveTtlMs))
            { File.Move(path, path + ".expired", overwrite: true); return; }
            if (_pendingRuudSaves.Count < _options.PendingSaveMemoryLimit)
                _pendingRuudSaves[key] = save.Frame;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _log.Warn($"[RuudSave] outbox read failed: {error.GetType().Name}"); }
    }

    private void LoadRetainedRuudSaves()
    {
        if (!Directory.Exists(RuudOutboxPath)) return;
        foreach (string path in Directory.EnumerateFiles(RuudOutboxPath, "*.json"))
        {
            if (_pendingRuudSaves.Count >= _options.PendingSaveMemoryLimit) break;
            try
            {
                if (new FileInfo(path).Length > 4096) { File.Move(path, path + ".expired", overwrite: true); continue; }
                RetainedRuudSave? save = JsonSerializer.Deserialize<RetainedRuudSave>(File.ReadAllBytes(path));
                if (save is null || string.IsNullOrEmpty(save.Account) || string.IsNullOrEmpty(save.Name)
                    || !string.Equals(Path.GetFullPath(path), Path.GetFullPath(RetainedRuudSavePath((save.Account, save.Name))), StringComparison.OrdinalIgnoreCase)
                    || !IsValidRuudSaveFrame(save.Frame, save.Name) || save.Owner != _saveOutboxOwner
                    || DateTime.UtcNow - save.CreatedUtc > TimeSpan.FromMilliseconds(_options.PendingSaveTtlMs))
                { File.Move(path, path + ".expired", overwrite: true); continue; }
                var key = (save.Account, save.Name);
                if (!_pendingRuudSaves.ContainsKey(key)) _pendingRuudSaves[key] = save.Frame;
            }
            catch (JsonException) { try { File.Move(path, path + ".expired", overwrite: true); } catch (IOException) { } }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { _log.Warn($"[RuudSave] outbox scan failed: {error.GetType().Name}"); }
        }
    }

    private static bool IsValidRuudSaveFrame(byte[]? frame, string name)
    {
        if (frame is null || frame.Length != RuudSaveProtocol.RequestLength
            || frame[0] != GameProtocol.DevsMarker
            || System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) != frame.Length
            || frame[5] != GameProtocol.DevsConstant || frame[6] != 0 || frame[7] != 0 || frame[8] != 0xEA || frame[9] != 0
            || GameProtocol.ReadFixedString(frame.AsSpan(10, 11)) != name)
            return false;
        int amount = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(24, 4));
        return amount >= 0 && amount <= RuudSaveProtocol.RuudCap;
    }

    private void RetainFailedCharacterSave((string Account, string Name) key, byte[] frame)
    {
        if (_pendingCharacterSaves.ContainsKey(key) || _pendingCharacterSaves.Count < _options.PendingSaveMemoryLimit)
            _pendingCharacterSaves[key] = frame;
        try
        {
            Directory.CreateDirectory(SaveOutboxPath);
            string path = RetainedSavePath(key), temporary = path + ".tmp";
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new RetainedSave(key.Account, key.Name, DateTime.UtcNow, frame, _saveOutboxOwner));
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None,
                4096, FileOptions.WriteThrough))
            { file.Write(data); file.Flush(flushToDisk: true); }
            File.Move(temporary, path, overwrite: true);
            File.Delete(path + ".expired");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"[CharacterSave] CRITICAL: durable outbox write failed ({error.GetType().Name}); memory={_pendingCharacterSaves.Count}/{_options.PendingSaveMemoryLimit}");
        }
    }

    private bool HasRetainedCharacterSave((string Account, string Name) key) =>
        File.Exists(RetainedSavePath(key)) || File.Exists(RetainedSavePath(key) + ".expired");

    // 与 Ruud 支同因：HasRetainedCharacterSave 认 .json 与 .json.expired 两个名字，
    // 只删 .json 会让提交成功的角色仍被一张过期镜像卡住选角。
    private void RemoveRetainedCharacterSave((string Account, string Name) key)
    {
        try
        {
            string path = RetainedSavePath(key);
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".expired")) File.Delete(path + ".expired");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _log.Warn($"[CharacterSave] sent image retained on disk: {error.GetType().Name}; review before restart"); }
    }

    private void LoadRetainedCharacterSaves()
    {
        if (!Directory.Exists(SaveOutboxPath)) return;
        try
        {
            foreach (string path in Directory.EnumerateFiles(SaveOutboxPath, "*.json"))
            {
                if (new FileInfo(path).Length > 32_768)
                { File.Move(path, path + ".expired", overwrite: true); _log.Warn("[CharacterSave] oversized retained image quarantined"); continue; }
                RetainedSave? save;
                try { save = JsonSerializer.Deserialize<RetainedSave>(File.ReadAllBytes(path)); }
                catch (JsonException)
                { File.Move(path, path + ".expired", overwrite: true); _log.Warn("[CharacterSave] corrupt retained image quarantined"); continue; }
                if (save is null || save.Frame is null || string.IsNullOrEmpty(save.Account) || string.IsNullOrEmpty(save.Name))
                { File.Move(path, path + ".expired", overwrite: true); continue; }
                var key = (save.Account, save.Name);
                // A previous process cannot prove it still owns the character's JS
                // lease. Preserve its image for reconciliation rather than replaying
                // an old save over a newer character written by another GS.
                if (save.Owner != _saveOutboxOwner || save.Frame.Length != CharacterSaveSnapshot.SaveRequestSize || save.Frame[8] != 0x30
                    || DateTime.UtcNow - save.CreatedUtc > TimeSpan.FromMilliseconds(_options.PendingSaveTtlMs))
                {
                    _pendingCharacterSaves.Remove(key);
                    File.Move(path, path + ".expired", overwrite: true);
                    _log.Warn("[CharacterSave] retained image expired or belongs to a previous process; quarantined, character select blocked until reconciliation");
                    continue;
                }
                if (!_pendingCharacterSaves.ContainsKey(key) && _pendingCharacterSaves.Count < _options.PendingSaveMemoryLimit)
                    _pendingCharacterSaves[key] = save.Frame;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _log.Warn($"[CharacterSave] outbox read failed: {error.GetType().Name}"); }
    }
    // One bounded entry per serial: later snapshots cannot discard an unsubmitted item after it moves.
    private sealed record RetainedPeriodicItemSave(string Account, string Name, DateTime CreatedUtc, byte[] Frame, Guid Owner);
    private string PeriodicItemOutboxPath => Path.Combine(SaveOutboxPath, "periodic-items");
    private string PeriodicItemKeyPrefix((string Account, string Name) key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Account + "\0" + key.Name))) + "-";
    private string RetainedPeriodicItemSavePath((string Account, string Name, uint Serial) key) =>
        Path.Combine(PeriodicItemOutboxPath, PeriodicItemKeyPrefix((key.Account, key.Name)) + key.Serial.ToString("X8") + ".json");

    private bool HasRetainedPeriodicItemSave((string Account, string Name) key) =>
        Directory.Exists(PeriodicItemOutboxPath) && Directory.EnumerateFiles(PeriodicItemOutboxPath,
            PeriodicItemKeyPrefix(key) + "*.json").Any();
    private bool HasQuarantinedPeriodicItemSave((string Account, string Name) key) =>
        Directory.Exists(PeriodicItemOutboxPath) && Directory.EnumerateFiles(PeriodicItemOutboxPath,
            PeriodicItemKeyPrefix(key) + "*.json.expired").Any();

    private void RetainFailedPeriodicItemSave((string Account, string Name) key, byte[] frame)
    {
        for (int row = 24; row < frame.Length; row += 8)
        {
            uint serial = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(row));
            var itemKey = (key.Account, key.Name, serial);
            byte[] single = GameProtocol.BuildDevsFrame(0x18, 0x34, new byte[22]);
            frame.AsSpan(10, 14).CopyTo(single.AsSpan(10)); single[23] = 1;
            frame.AsSpan(row, 8).CopyTo(single.AsSpan(24));
            if (_pendingPeriodicItemSaves.ContainsKey(itemKey) || _pendingPeriodicItemSaves.Count < _options.PendingSaveMemoryLimit)
                _pendingPeriodicItemSaves[itemKey] = single;
            try
            {
                Directory.CreateDirectory(PeriodicItemOutboxPath);
                string path = RetainedPeriodicItemSavePath(itemKey), temporary = path + ".tmp";
                byte[] data = JsonSerializer.SerializeToUtf8Bytes(new RetainedPeriodicItemSave(key.Account, key.Name,
                    DateTime.UtcNow, single, _saveOutboxOwner));
                using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                { file.Write(data); file.Flush(flushToDisk: true); }
                File.Move(temporary, path, overwrite: true);
                // Preserve quarantined previous-owner evidence; a new save cannot resolve its ownership.
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { _log.Warn($"[PeriodicItemSave] CRITICAL: expiry outbox write failed ({error.GetType().Name}) serial={serial}"); }
        }
    }

    private void RemoveRetainedPeriodicItemSave((string Account, string Name, uint Serial) key)
    {
        try { File.Delete(RetainedPeriodicItemSavePath(key)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _log.Warn($"[PeriodicItemSave] sent expiry retained on disk ({error.GetType().Name}); review before restart"); }
    }

    private void LoadRetainedPeriodicItemSaves((string Account, string Name)? only = null)
    {
        if (!Directory.Exists(PeriodicItemOutboxPath)) return;
        try
        {
            string pattern = only is { } key ? PeriodicItemKeyPrefix(key) + "*.json" : "*.json";
            foreach (string path in Directory.EnumerateFiles(PeriodicItemOutboxPath, pattern))
            {
                if (_pendingPeriodicItemSaves.Count >= _options.PendingSaveMemoryLimit) break;
                if (new FileInfo(path).Length > 4096) { File.Move(path, path + ".expired", overwrite: true); continue; }
                RetainedPeriodicItemSave? save;
                try { save = JsonSerializer.Deserialize<RetainedPeriodicItemSave>(File.ReadAllBytes(path)); }
                catch (JsonException) { File.Move(path, path + ".expired", overwrite: true); continue; }
                if (save is null || string.IsNullOrEmpty(save.Account) || string.IsNullOrEmpty(save.Name)
                    || save.Frame is null || save.Frame.Length != 32 || save.Frame[0] != GameProtocol.DevsMarker
                    || System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(save.Frame.AsSpan(1)) != 32
                    || save.Frame[5] != GameProtocol.DevsConstant || save.Frame[6] != 0x34 || save.Frame[7] != 0
                    || save.Frame[8] != 0x18 || save.Frame[9] != 0 || save.Frame[23] != 1
                    || GameProtocol.ReadFixedString(save.Frame.AsSpan(12, 11)) != save.Account)
                { File.Move(path, path + ".expired", overwrite: true); continue; }
                var itemKey = (save.Account, save.Name, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(save.Frame.AsSpan(24)));
                if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(RetainedPeriodicItemSavePath(itemKey)), StringComparison.OrdinalIgnoreCase)
                    || save.Owner != _saveOutboxOwner
                    || DateTime.UtcNow - save.CreatedUtc > TimeSpan.FromMilliseconds(_options.PendingSaveTtlMs))
                { File.Move(path, path + ".expired", overwrite: true); continue; }
                if (!_pendingPeriodicItemSaves.ContainsKey(itemKey)) _pendingPeriodicItemSaves[itemKey] = save.Frame;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _log.Warn($"[PeriodicItemSave] outbox read failed: {error.GetType().Name}"); }
    }

}
