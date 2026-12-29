using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// Gens 族三帧的共用构造（2026-10-19 刀：修「head 级通配吞并有 SQL 的子码」）。
///
/// <para><b>为什么单独成刀</b>：原版 0x11/00 · 0x11/03 · 0x11/04 是**三个完全不同的函数**
/// （<c>sub_140046610</c> / <c>sub_140046D50</c> / <c>sub_140047020</c>），
/// 旧实现由 head 级通配 <c>CGensSystemHandler(0x11/*)</c> 一肩挑 ⇒
/// 三个有 SQL 的子码全部走同一条「Gens_Rank COUNT + WZ_GetCharacterGensInfo」路：
/// <c>0x11/03</c> 的 <c>UPDATE Contribution</c> 从不执行、<c>0x11/04</c> 的 <c>Gens_Reward</c> 从不被读。</para>
///
/// <para><b>三帧同构</b>（一手伪码逐字段）：56B 定长；
/// <c>[10..11]</c> / <c>[12..22]</c> / <c>[24..31]</c> / <c>[32..42]</c> 回显；
/// <c>[43]</c> = 结果标志（0 成功 / 1 失败）；<c>[44]</c> = Family（req+43，**失败支可能是 0**）；
/// <c>[23]</c> = **保持 0**（伪码里是 <c>uStack_65</c>[19..22] 与 <c>local_60</c>[24..31] 之间的栈填充，原版不写；
///   2026-11-01 曾按「多轮恒 FF」复现，同族 <c>11-03-same</c>（2026-11-02）与 <c>0f-04-norow</c>（2026-11-04）实测到 FF/00 跨进程翻转 ⇒ 现归零 + 收窗，三子码一致）；
/// <c>[45..47]</c> = **保持 0**（同一用例两轮独立进程分别给 `FF FF FF` 与 `00 00 00` ⇒ 未初始化缓冲区，不是写入 ⇒ 对拍不收，判据见总账 §三）；
/// <c>[48..51]</c> = Rank；<c>[52..55]</c> = Contribution / Status。
/// 列语义：**列缺失 ⇒ -1，NULL ⇒ 0**（原版 <c>atoi("")</c>）。</para>
/// </summary>
internal static class GensFrames
{
    internal const int FrameSize = 56;

    /// <summary>0x11/00 · 0x11/03 · 0x11/04 的公共 56B 回帧。</summary>
    internal static byte[] Build(byte[] req, byte sub, byte result, byte family, int low, int high)
    {
        var frame = new byte[FrameSize];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), FrameSize);
        frame[5] = 0xF9;
        frame[6] = sub;
        frame[8] = 0x11;
        CopyEcho(req, frame, 10, 12);   // word@10
        CopyEcho(req, frame, 12, 23);   // qword@12 + dword@19
        // [23] 保持 0：伪码里它是 uStack_65([19..22]) 与 local_60([24..31]) 之间的**栈填充**，原版一字节不写。
        // 曾按 2026-11-01 的「多轮恒 FF」复现；同族 11-03-same 于 2026-11-02 实测跨进程 FF/00 翻转、
        // 0f-04-norow 于 2026-11-04 同样翻转 ⇒ 恒 FF 只是采样未撞上，11-00/11-04 一并归零 + 收窗。
        CopyEcho(req, frame, 24, 32);   // qword@24
        CopyEcho(req, frame, 32, 43);   // qword@32 + dword@39
        frame[43] = result;
        frame[44] = family;
        // [45..47] 保持 0：**实测不稳定** —— 同一个原版二进制、同一个用例，2026-11-01 两轮独立进程
        // 分别给出 `FF FF FF` 与 `00 00 00` ⇒ 那是未初始化缓冲区，不是原版的写入。
        // 判据（总账 §三「原版未写窗口的口径」行）：跨进程稳定 ⇒ 复现；不稳定 ⇒ 归 0 + 对拍收窗 + 登记。
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(48, 4), low);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(52, 4), high);
        return frame;
    }

    /// <summary>
    /// 0x11/03 的「名次变化」广播帧（原版 <c>sub_140047280</c>）：**24B**，
    /// <c>[6]=0x70 [8]=0x11</c>，<c>[12..15]=Family</c>，<c>[16..19]=低名次</c>，<c>[20..23]=高名次</c>。
    /// ★ 原版此支**不发** 56B 回帧，只遍历 20 个服务器槽位广播这一条。
    /// </summary>
    internal static byte[] BuildRankNotify(byte family, uint low, uint high)
    {
        var frame = new byte[24];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 24);
        frame[5] = 0xF9;
        frame[6] = 0x70;
        frame[8] = 0x11;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), family);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16, 4), unchecked((int)low));
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20, 4), unchecked((int)high));
        return frame;
    }

    /// <summary>
    /// 0x11/01 的 **48B** 回帧（原版 case 0x11 内联：<c>strcpy(_80,"80")</c> + <c>*(WORD*)&amp;_80[3]=0</c>
    /// ⇒ <c>[1..4]=48</c>）。与 56B 三帧的区别：**没有 [44]=Family**。
    /// <para>★ 2026-11-01 跨进程实测（5 个独立原版进程，用例 <c>11-01-row</c>）：<b>整帧 48 字节逐位稳定</b>，
    /// 且 <c>[23]</c> 与 <c>[44..47]</c> 都是 <c>00</c> —— 与 56B 帧的 <c>[23]=FF</c> 不同（两条帧的栈缓冲不同），
    /// 旧注释写的「原版未初始化，真机为 FF FF 00」与实测不符，已按实测订正。对拍窗口因此<b>不收任何位</b>。</para>
    /// </summary>
    internal static byte[] BuildDelete(byte[] req, byte result)
    {
        const int size = 48;
        var frame = new byte[size];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), size);
        frame[5] = 0xF9;
        frame[6] = 0x01;
        frame[8] = 0x11;
        CopyEcho(req, frame, 10, 12);
        CopyEcho(req, frame, 12, 23);
        CopyEcho(req, frame, 24, 32);
        CopyEcho(req, frame, 32, 43);
        frame[43] = result;
        return frame;
    }

    private static void CopyEcho(byte[] req, byte[] frame, int from, int toExcl)
    {
        int n = Math.Min(toExcl, req.Length) - from;
        if (n > 0)
        {
            Buffer.BlockCopy(req, from, frame, from, n);
        }
    }

    /// <summary>原版 QueryManager 列查找语义：列缺失 ⇒ -1，NULL ⇒ 0（<c>atoi("")</c>），否则按 atoi 容错。</summary>
    internal static int ColInt(IDataRecord reader, string column)
    {
        int ordinal;
        try { ordinal = reader.GetOrdinal(column); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException) { return -1; }
        if (reader.IsDBNull(ordinal)) return 0;
        object v = reader.GetValue(ordinal);
        return v switch
        {
            string s => BattleCoreCharacterCopy.Atoi(s),
            byte[] b => BattleCoreCharacterCopy.Atoi(System.Text.Encoding.ASCII.GetString(b)),
            int i => i,
            long l => unchecked((int)l),
            short sh => sh,
            byte by => by,
            double d => (int)d,
            float f => (int)f,
            decimal m => (int)m,
            _ => 0,   // 原版绑定缓冲空串 → atoi=0，不抛
        };
    }
}

/// <summary>0x11/03 的广播委托（由 <c>DataServerHost</c> 注入，遍历已注册的 GS 连接）。</summary>
internal delegate Task GensBroadcastDelegate(byte[] frame, byte head, byte sub, CancellationToken cancellationToken);

/// <summary>
/// <c>0x11/00</c> Gens 信息（原版 <c>sub_140046610</c>）。
/// <code>
/// SELECT * FROM Gens_Rank WHERE CharacterIndex=%I64d AND Family=%d
///   ├ 命中 → [44]=Family → EXEC WZ_GetCharacterGensInfo → Rank/Contribution
///   └ 未命中/失败 → INSERT INTO Gens_Rank (Name,Family,Contribution,CharacterIndex) VALUES('%s',%d,0,%I64d)
///                   └ INSERT 失败 ⇒ [43]=1 且 **[44]=0**（原版 v33 此时还没写 Family）
/// 任一 EXEC 失败/无行 ⇒ LABEL_34：[43]=1，[48..55]=0，**仍然回 56B**。
/// </code>
/// </summary>
internal sealed class CGensInfoHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGensInfoHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x11;
    public byte? SubHead => 0x00;
    public string Name => "CGensInfo(0x11/00)";

    /// <summary>请求：<c>Name</c> 11B@32（GBK，NUL 截断）· <c>Family</c> 1B@43 · <c>CharacterIndex</c> i64@48。</summary>
    internal static (long CharacterIndex, byte Family, string Name) ParseRequest(byte[] req)
        => (BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8)),
            req[43],
            CharacterCore.ReadStr(req, 32, 11));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < GensFrames.FrameSize)
        {
            _log.Warn($"[{Name}] too short: {req.Length} < {GensFrames.FrameSize}");
            return;
        }

        var (characterIndex, family, charName) = ParseRequest(req);

        byte result = 1;
        byte familyOut = 0;
        int rank = 0, contribution = 0;

        try
        {
            using var conn = _db.Create();

            // ① SELECT * FROM Gens_Rank WHERE CharacterIndex AND Family
            bool hasRow = false;
            try
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "SELECT * FROM Gens_Rank WHERE CharacterIndex=? AND Family=?";
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                cmd.Parameters.Add(new OdbcParameter("@f", OdbcType.Int) { Value = (int)family });
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] SELECT Gens_Rank failed: {ex.Message}");
                hasRow = false;      // 原版 SQLExec 失败同样落到 INSERT 支
            }

            bool insertedOk = true;
            if (!hasRow)
            {
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = "INSERT INTO Gens_Rank (Name,Family,Contribution,CharacterIndex) VALUES (?,?,0,?)";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                    cmd.Parameters.Add(new OdbcParameter("@f", OdbcType.Int) { Value = (int)family });
                    cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] INSERT Gens_Rank failed: {ex.Message}");
                    insertedOk = false;
                }
            }

            if (insertedOk)
            {
                familyOut = family;      // 原版 HIBYTE(v33) 在 INSERT 成功后才写
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = "EXEC WZ_GetCharacterGensInfo ?, ?";
                    cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                    cmd.Parameters.Add(new OdbcParameter("@f", OdbcType.Int) { Value = (int)family });
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        rank = GensFrames.ColInt(reader, "Rank");                   // 缺列 ⇒ -1，NULL ⇒ 0
                        contribution = GensFrames.ColInt(reader, "Contribution");
                        result = 0;
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] EXEC WZ_GetCharacterGensInfo failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] frame = GensFrames.Build(req, 0x00, result, familyOut, rank, contribution);
        await connection.SendFrameAsDevsAsync(frame, 0x11, 0x00, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] CharacterIndex={characterIndex} family={family} result={result} rank={rank} contribution={contribution}");
    }
}

/// <summary>
/// <c>0x11/03</c> Gens 贡献值（原版 <c>sub_140046D50</c>）。
/// <code>
/// UPDATE Gens_Rank SET Contribution=%d WHERE CharacterIndex=%I64d     (Contribution=i32@48, ci=i64@56)
///   └ 失败 ⇒ [43]=1，回 56B
/// EXEC WZ_GetCharacterGensInfo → Rank / Contribution
///   └ 失败/无行 ⇒ [43]=1，回 56B
/// ★ Rank == req+44（u32）⇒ 回 56B；
///   不等 ⇒ **不发 56B**，改为广播 24B <c>0x11/70</c>（Family + min/max 两个名次）。
/// </code>
/// </summary>
internal sealed class CGensContributionHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly GensBroadcastDelegate _broadcast;

    public CGensContributionHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options, GensBroadcastDelegate broadcast)
    {
        _log = log;
        _db = db;
        _options = options;
        _broadcast = broadcast;
    }

    public byte Head => 0x11;
    public byte? SubHead => 0x03;
    public string Name => "CGensContribution(0x11/03)";

    /// <summary>请求：<c>Contribution</c> i32@48 · <c>OldRank</c> u32@44 · <c>Family</c> 1B@43 · <c>CharacterIndex</c> i64@56。</summary>
    internal static (long CharacterIndex, int Contribution, byte Family, uint OldRank) ParseRequest(byte[] req)
        => (BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(56, 8)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(48, 4)),
            req[43],
            BinaryPrimitives.ReadUInt32LittleEndian(req.AsSpan(44, 4)));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 64)
        {
            _log.Warn($"[{Name}] too short: {req.Length} < 64");
            return;
        }

        var (characterIndex, contribution, family, oldRank) = ParseRequest(req);

        byte result = 1;
        byte familyOut = 0;
        int rank = 0, newContribution = 0;

        try
        {
            using var conn = _db.Create();

            // ① UPDATE Gens_Rank SET Contribution
            bool updateOk = true;
            try
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "UPDATE Gens_Rank SET Contribution=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@v", OdbcType.Int) { Value = contribution });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[{Name}] UPDATE Gens_Rank failed: {ex.Message}");
                updateOk = false;
            }

            if (updateOk)
            {
                familyOut = family;      // 原版 HIBYTE(v30) 在 UPDATE 之后、EXEC 之前写
                try
                {
                    using var cmd = (OdbcCommand)conn.CreateCommand();
                    cmd.CommandText = "EXEC WZ_GetCharacterGensInfo ?, ?";
                    cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                    cmd.Parameters.Add(new OdbcParameter("@f", OdbcType.Int) { Value = (int)family });
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        rank = GensFrames.ColInt(reader, "Rank");
                        newContribution = GensFrames.ColInt(reader, "Contribution");
                        result = 0;
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn($"[{Name}] EXEC WZ_GetCharacterGensInfo failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        // ★ 名次没变 ⇒ 回 56B；变了 ⇒ 只广播 24B，不回 56B（原版 return sub_140047280(...)）
        if (result == 0 && unchecked((uint)rank) != oldRank)
        {
            uint lo = Math.Min(unchecked((uint)rank), oldRank);
            uint hi = Math.Max(unchecked((uint)rank), oldRank);
            byte[] notify = GensFrames.BuildRankNotify(family, lo, hi);
            await _broadcast(notify, 0x11, 0x70, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] CharacterIndex={characterIndex} rank {oldRank} → {rank} ⇒ broadcast 0x11/70 (lo={lo} hi={hi})");
            return;
        }

        byte[] frame = GensFrames.Build(req, 0x03, result, familyOut, rank, newContribution);
        await connection.SendFrameAsDevsAsync(frame, 0x11, 0x03, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] CharacterIndex={characterIndex} contribution={contribution} result={result} rank={rank} contributionNow={newContribution}");
    }
}

/// <summary>
/// <c>0x11/04</c> Gens 奖励状态（原版 <c>sub_140047020</c>）。
/// <code>
/// SELECT Rank,Status FROM Gens_Reward WHERE CharacterIndex=%I64d
///   ├ 命中 → [44]=Family · [48..51]=Rank · [52..55]=Status
///   └ 失败/无行 → [43]=1（[44]=0），仍回 56B
/// 无写侧（原版此码不 INSERT/UPDATE）。
/// </code>
/// </summary>
internal sealed class CGensRewardHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGensRewardHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x11;
    public byte? SubHead => 0x04;
    public string Name => "CGensReward(0x11/04)";

    internal static long ParseCharacterIndex(byte[] req)
        => BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < GensFrames.FrameSize)
        {
            _log.Warn($"[{Name}] too short: {req.Length} < {GensFrames.FrameSize}");
            return;
        }

        long characterIndex = ParseCharacterIndex(req);
        byte family = req[43];

        byte result = 1;
        byte familyOut = 0;
        int rank = 0, status = 0;

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT Rank,Status FROM Gens_Reward WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                familyOut = family;      // 原版 HIBYTE(v26) 只在命中支写
                rank = GensFrames.ColInt(reader, "Rank");
                status = GensFrames.ColInt(reader, "Status");
                result = 0;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] frame = GensFrames.Build(req, 0x04, result, familyOut, rank, status);
        await connection.SendFrameAsDevsAsync(frame, 0x11, 0x04, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] CharacterIndex={characterIndex} result={result} rank={rank} status={status}");
    }
}

/// <summary>
/// <c>0x11/01</c> Gens 名次删除（原版 case 0x11 的 <c>case 1</c> 内联体，非独立函数）。
/// <code>
/// DELETE FROM Gens_Rank WHERE CharacterIndex=%I64d          (req+48)
///   └ 成功 ⇒ [43]=0 / 失败 ⇒ [43]=1
/// 回 **48B** 帧（[44..47] 原版未初始化）
/// ★ 无论删除成败，随后**无条件**广播 24B <c>0x11/70</c>：
///   Family=req[43] · 低=req[44]+1（u32 回绕）· 高=0xFFFFFFFF
/// </code>
/// </summary>
internal sealed class CGensRankDeleteHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly GensBroadcastDelegate _broadcast;

    public CGensRankDeleteHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options, GensBroadcastDelegate broadcast)
    {
        _log = log;
        _db = db;
        _options = options;
        _broadcast = broadcast;
    }

    public byte Head => 0x11;
    public byte? SubHead => 0x01;
    public string Name => "CGensRankDelete(0x11/01)";

    internal static (long CharacterIndex, byte Family, uint OldRank) ParseRequest(byte[] req)
        => (BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8)),
            req[43],
            BinaryPrimitives.ReadUInt32LittleEndian(req.AsSpan(44, 4)));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < GensFrames.FrameSize)
        {
            _log.Warn($"[{Name}] too short: {req.Length} < {GensFrames.FrameSize}");
            return;
        }

        var (characterIndex, family, oldRank) = ParseRequest(req);

        byte result = 1;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Gens_Rank WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            result = 0;
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] DELETE Gens_Rank failed: {ex.Message}");
        }

        byte[] frame = GensFrames.BuildDelete(req, result);
        await connection.SendFrameAsDevsAsync(frame, 0x11, 0x01, cancellationToken).ConfigureAwait(false);

        // 原版无条件广播（在 if/else 之外）：lo = req[44]+1（u32 回绕），hi = 0xFFFFFFFF
        uint lo = unchecked(oldRank + 1);
        byte[] notify = GensFrames.BuildRankNotify(family, lo, 0xFFFFFFFFu);
        await _broadcast(notify, 0x11, 0x70, cancellationToken).ConfigureAwait(false);

        _log.Info($"[{Name}] CharacterIndex={characterIndex} result={result} ⇒ broadcast 0x11/70 (family={family} lo={lo} hi=FFFFFFFF)");
    }
}

/// <summary>
/// <c>0x11/30</c> Gens 奖励保存（原版 case 0x11 的 <c>case 0x30</c> 内联体）。
/// <code>
/// SELECT Name FROM Gens_Reward WHERE CharacterIndex=%I64d          (req+48)
///   ├ 无行/失败 → INSERT INTO Gens_Reward (Name,Rank,Status,CharacterIndex)
///   │              VALUES (req+23, i32@36, i32@40, i64@48)
///   └ 有行     → UPDATE Gens_Reward SET Status=i32@40 WHERE CharacterIndex=i64@48
/// **无回帧**（原版 goto LABEL_182 → return 1）
/// </code>
/// </summary>
internal sealed class CGensRewardSaveHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CGensRewardSaveHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x11;
    public byte? SubHead => 0x30;
    public string Name => "CGensRewardSave(0x11/30)";

    internal static (long CharacterIndex, string Name, int Rank, int Status) ParseRequest(byte[] req)
        => (BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(48, 8)),
            CharacterCore.ReadStr(req, 23, 11),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4)));

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < GensFrames.FrameSize)
        {
            _log.Warn($"[{Name}] too short: {req.Length} < {GensFrames.FrameSize}");
            return;
        }

        var (characterIndex, charName, rank, status) = ParseRequest(req);

        try
        {
            using var conn = _db.Create();

            bool hasRow = false;
            try
            {
                using var sel = (OdbcCommand)conn.CreateCommand();
                sel.CommandText = "SELECT Name FROM Gens_Reward WHERE CharacterIndex=?";
                sel.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // SELECT 失败 ≠ 无行；原版 SQL 失败直接结束，不能落 INSERT。
                _log.Warn($"[{Name}] SELECT Gens_Reward failed → skip write: {ex.Message}");
                return;
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (hasRow)
            {
                cmd.CommandText = "UPDATE Gens_Reward SET Status=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = status });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            }
            else
            {
                cmd.CommandText = "INSERT INTO Gens_Reward (Name,Rank,Status,CharacterIndex) VALUES (?,?,?,?)";
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
                cmd.Parameters.Add(new OdbcParameter("@r", OdbcType.Int) { Value = rank });
                cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = status });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        _log.Info($"[{Name}] CharacterIndex={characterIndex} Name={charName} rank={rank} status={status} (no reply)");
    }
}
