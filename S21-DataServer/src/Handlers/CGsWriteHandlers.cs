using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// GS 写侧三件套 (0x6F/01 · 0xF0/01 · 0xF1/01) — 分发器内联伪码还原 (2026-09-07),
/// 与批次⑥已实装的读侧 (0x6F/00 · 0xF0/00 · 0xF1/00) 配对。全部无回包(与原版一致)。
///
/// 0x6F/01 找回物品快照保存:
///   AccountID@16(C串) Name@27(C串) RestoreInven@40(240B)
///   SELECT by (AccountID,Name) → 无行 INSERT / 有行 UPDATE (原版双分支)。
/// 0xF0/01 收藏传送点保存:
///   Name@10(C串) count@24(i32) CharacterIndex@32(i64) + count×(WarpSlot u16, WarpIndex u16)@40
///   DELETE FROM FavoriteWarpList WHERE CharacterIndex → 逐条 INSERT。
/// 0xF1/01 进化兽信息保存:
///   Account@16(C串) Name@27(C串) + 5×(MonsterIndex,MonsterLevel,KillCount) i32@40..96 + AccumDmg(i64)@104
///   EXEC WZ_EvolutionMonsterInfoSave (SP 18 参与伪码逐位吻合)。
/// </summary>
internal sealed class CRestoreInvenSaveHandler : IDataHandler
{
    public byte Head => 0x6F;
    public byte? SubHead => 0x01;
    public string Name => "CRestoreInvenSave(0x6F/01)";

    private const int BlobSize = 240;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CRestoreInvenSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();
        if (b.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        string acct = LoginChainUtil.ReadStr(b, 16, 11);
        string charName = LoginChainUtil.ReadStr(b, 27, 11);
        byte[] blob = new byte[BlobSize];
        Array.Copy(b, 40, blob, 0, Math.Min(BlobSize, b.Length - 40));

        try
        {
            using var conn = (DbConnection)_db.Create();
            using var tx = conn.BeginTransaction();   // SELECT 存在性 + UPDATE/INSERT 同一事务，防并发首存撞键
            bool exists;
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT RestoreInven FROM T_RestoreItem_Inventory WITH (UPDLOCK,HOLDLOCK) WHERE AccountID=? AND Name=?";
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = charName });
                using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                exists = await r.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = exists
                    ? "UPDATE T_RestoreItem_Inventory SET RestoreInven=? WHERE AccountID=? AND Name=?"
                    : "INSERT INTO T_RestoreItem_Inventory (AccountID,Name,RestoreInven) VALUES (?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@b", OdbcType.VarBinary, BlobSize) { Value = blob });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = charName });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            tx.Commit();
            _log.Info($"[{Name}] saved Account={acct} Name={charName} blob={BlobSize}B ({(exists ? "UPDATE" : "INSERT")}) no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

internal sealed class CFavoriteWarpSaveHandler : IDataHandler
{
    public byte Head => 0xF0;
    public byte? SubHead => 0x01;
    public string Name => "CFavoriteWarpSave(0xF0/01)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CFavoriteWarpSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();
        if (b.Length < 40) { _log.Warn($"[{Name}] too short"); return; }
        string charName = LoginChainUtil.ReadStr(b, 10, 11);
        int count = BitConverter.ToInt32(b, 24);
        long characterIndex = BitConverter.ToInt64(b, 32);
        if (count < 0 || count > (b.Length - 40) / 4) { _log.Warn($"[{Name}] bad count {count}"); return; }

        try
        {
            using var conn = (DbConnection)_db.Create();
            using var tx = conn.BeginTransaction();
            using (var cmd = (DbCommand)conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM FavoriteWarpList WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            for (int i = 0; i < count; i++)
            {
                using var cmd = (DbCommand)conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO FavoriteWarpList (Name,WarpSlot,WarpIndex,CharacterIndex) VALUES (?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = charName });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = BitConverter.ToUInt16(b, 40 + i * 4) });
                cmd.Parameters.Add(new OdbcParameter("@w", OdbcType.Int) { Value = BitConverter.ToUInt16(b, 42 + i * 4) });
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            tx.Commit();
            _log.Info($"[{Name}] saved CharacterIndex={characterIndex} Name={charName} entries={count} no reply");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

internal sealed class CEvolutionMonsterSaveHandler : IDataHandler
{
    public byte Head => 0xF1;
    public byte? SubHead => 0x01;
    public string Name => "CEvolutionMonsterSave(0xF1/01)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEvolutionMonsterSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    { _log = log; _db = db; _options = options; }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] b = packet.ToArray();
        if (b.Length < 112) { _log.Warn($"[{Name}] too short"); return; }
        string acct = LoginChainUtil.ReadStr(b, 16, 11);
        string charName = LoginChainUtil.ReadStr(b, 27, 11);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            // 与原版 printf 一致: Account, Name, 5×(MonsterIndex,Level,KillCount), AccumDmg → 18 参
            cmd.CommandText = "EXEC WZ_EvolutionMonsterInfoSave ?, ?, " + string.Join(", ", Enumerable.Repeat("?", 16));
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar, 11) { Value = acct });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar, 11) { Value = charName });
            for (int i = 0; i < 15; i++)
                cmd.Parameters.Add(new OdbcParameter("@v" + i, OdbcType.Int) { Value = BitConverter.ToInt32(b, 40 + i * 4) });
            cmd.Parameters.Add(new OdbcParameter("@dmg", OdbcType.BigInt) { Value = BitConverter.ToInt64(b, 104) });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] saved Account={acct} Name={charName} no reply");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
