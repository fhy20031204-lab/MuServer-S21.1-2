using System.Buffers.Binary;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0xF8 亚卡战场（ArcaBattle）家族批量实装 — 2026-09-14，B 档 20 项（缺口重盘 B 残留 0xF8×20）。
///
/// 证据：主分发器 0x1400296E0 <c>case 0xF8</c>（L5459）→ 20 个 sub 函数（底稿 <c>_arca_subs.c</c>）
///   + 5 个 helper（底稿 <c>_arca_helpers.c</c>）。全部照 case 体逐字实装，参数偏移见各类注释。
///
/// 回包法则（全族）：伪码十进制常量 16252971..16253010 = 0x00F800XX，按小端落在帧 [6..9]，
///   即 [6]=回包sub、[8]=0xF8 —— 与 ServerConnection.SendFrameAsync / SendFrameAsDevsAsync 一致。
///   ⚠ 回包 sub 普遍 ≠ 请求 sub（0x2A→0x2B、0x30→0x31、0x54→**0x2B**…），逐项见注释。
///
/// 广播：0x38/0x41/0x43/0x47/0x4B 原版遍历 20 个服务器槽位（qword_142E71C00 链表，
///   槽位状态 ≤0x13、在用、连接非空、[110] 字段 == 请求里的 ServerCode）。
///   沿用 0x80 族约定（CSiegeBroadcastHandler）：不臆造槽位过滤，广播给所有已注册 GS 并记日志。
/// </summary>
internal static class ArcaF8Util
{
    /// <summary>原版按列名 stricmp 扫描结果集；列缺失 → -1，列存在但 NULL → 0（atoi("")，实装总结第六节定案）。</summary>
    public static int ColI32(OdbcDataReader r, string col)
    {
        try
        {
            int i = r.GetOrdinal(col);
            return r.IsDBNull(i) ? 0 : Atoi(Convert.ToString(r[i]));
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return -1;
        }
    }

    /// <summary>原版 strncpy_s(dst, N+1, src, N)：最多 N 字符；列缺失/NULL → 空串。</summary>
    public static string ColName(OdbcDataReader r, string col, int max)
    {
        try
        {
            int i = r.GetOrdinal(col);
            if (r.IsDBNull(i)) return string.Empty;
            string s = Convert.ToString(r[i]) ?? string.Empty;
            return s.Length <= max ? s : s[..max];
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return string.Empty;
        }
    }

    /// <summary>按列序号读 int；NULL → 0；越界 → fallback（原版对应未绑定的 memset 0 缓冲）。</summary>
    public static int ColI32ByIndex(OdbcDataReader r, int index, int fallback = 0)
    {
        try
        {
            if (index >= r.FieldCount || r.IsDBNull(index)) return fallback;
            return Atoi(Convert.ToString(r[index]));
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>C atoi 语义：跳过空白、可选符号、取前导数字，饱和到 int 范围。</summary>
    public static int Atoi(string? s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        int sign = 1;
        if (i < s.Length && (s[i] == '-' || s[i] == '+'))
        {
            if (s[i] == '-') sign = -1;
            i++;
        }

        long v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9')
        {
            v = v * 10 + (s[i] - '0');
            if (v > uint.MaxValue) v = uint.MaxValue;
            i++;
        }

        long result = sign * v;
        if (result > int.MaxValue) return int.MaxValue;
        if (result < int.MinValue) return int.MinValue;
        return (int)result;
    }

    /// <summary>字符串按 GBK 定长写入（原版 strncpy_s 拷的是库内原始字节，等宽 GBK）。</summary>
    public static byte[] NameBytes(string s, int len)
    {
        GbkInit.Ensure();
        var enc = Encoding.GetEncoding("GBK");
        var dst = new byte[len];
        byte[] src = enc.GetBytes(s);
        int n = Math.Min(src.Length, len);
        // 不要把 GBK 双字节字符切成半个：按 0x81..0xFE + trail 结构回退到完整字符边界。
        int valid = 0;
        while (valid < n)
        {
            byte c = src[valid];
            if (c < 0x80) { valid++; continue; }
            if (valid + 2 > n) break;
            valid += 2;
        }
        n = valid;
        Array.Copy(src, dst, n);
        return dst;
    }

    /// <summary>按列名读 long（atoi64 语义）；列缺失 → -1，NULL/空 → 0。</summary>
    public static long ColI64(OdbcDataReader r, string col)
    {
        try
        {
            int i = r.GetOrdinal(col);
            if (r.IsDBNull(i)) return 0;
            long.TryParse(Convert.ToString(r[i]), out long v);
            return v;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return -1;
        }
    }
}

/// <summary>
/// 0xF8/0x2A 战盟报名查询（sub_1400093F0）→ 回包 <b>0xF8/0x2B</b>（14B）。
///   EXEC WZ_ArcaBattleGuildSelect '%s'(name@10)。
///   exec 失败 / fetch 无行 / 结果 == -1 → <b>不回包</b>（原版只记 error-L3）。
///   回包: [10]=atoi(第0列) 截 byte，[12..13]=UserIndex=req[22..23]。
/// </summary>
internal sealed class CArcaGuildJoinSelectHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaGuildJoinSelectHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x2A;
    public string Name => "CArcaGuildJoinSelect(0xF8/2A)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 24) { _log.Warn($"[{Name}] too short ({req.Length} < 24)"); return; }

        string name = CharacterCore.ReadStr(req, 10, 12);
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleGuildSelect ?";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = name });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (GuildSelect #2), no reply");
                return;
            }

            int result = ArcaF8Util.ColI32ByIndex(reader, 0);
            if (result == -1)
            {
                _log.Warn($"[{Name}] result=-1 (GuildSelect #3), no reply");
                return;
            }

            var payload = new byte[4];
            payload[0] = (byte)result;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(22, 2)));
            await connection.SendFrameAsync(0xF8, 0x2B, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] name={name} result={result} → 0xF8/2B 14B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x30 战盟报名写入（sub_1400095E0）→ 回包 <b>0xF8/0x31</b>（14B）。
///   EXEC WZ_ArcaBattleGuildInsert '%s'(guild@21), '%s'(acct@10), %d(dword@32)。
///   exec 失败 / 无行 / 结果 -1 → 不回包；回包: [10]=结果 byte，[12..13]=UserIndex=req[36..37]。
/// </summary>
internal sealed class CArcaGuildJoinInsertHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaGuildJoinInsertHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x30;
    public string Name => "CArcaGuildJoinInsert(0xF8/30)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 38) { _log.Warn($"[{Name}] too short ({req.Length} < 38)"); return; }

        string guild = CharacterCore.ReadStr(req, 21, 11);
        string acct = CharacterCore.ReadStr(req, 10, 11);
        int dword32 = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4));
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleGuildInsert ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = guild });
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = acct });
            cmd.Parameters.Add(new OdbcParameter("@d", OdbcType.Int) { Value = dword32 });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (GuildInsert #2), no reply");
                return;
            }

            int result = ArcaF8Util.ColI32ByIndex(reader, 0);
            if (result == -1)
            {
                _log.Warn($"[{Name}] result=-1 (GuildInsert #3), no reply");
                return;
            }

            var payload = new byte[4];
            payload[0] = (byte)result;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)));
            await connection.SendFrameAsync(0xF8, 0x31, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] guild={guild} acct={acct} result={result} → 0xF8/31 14B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x32 成员报名写入（sub_1400097D0）→ 回包 <b>0xF8/0x33</b>（14B）。
///   EXEC WZ_ArcaBattleGuildMemberInsert '%s'(guild@21), '%s'(acct@10), %d(dword@32)。
///   与 0x30 完全同构，仅存储过程与回包 sub 不同；回包: [10]=结果 byte，[12..13]=req[36..37]。
/// </summary>
internal sealed class CArcaGuildMemberJoinHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaGuildMemberJoinHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x32;
    public string Name => "CArcaGuildMemberJoin(0xF8/32)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 38) { _log.Warn($"[{Name}] too short ({req.Length} < 38)"); return; }

        string guild = CharacterCore.ReadStr(req, 21, 11);
        string acct = CharacterCore.ReadStr(req, 10, 11);
        int dword32 = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4));
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleGuildMemberInsert ?, ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = guild });
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = acct });
            cmd.Parameters.Add(new OdbcParameter("@d", OdbcType.Int) { Value = dword32 });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (GuildMemberInsert #2), no reply");
                return;
            }

            int result = ArcaF8Util.ColI32ByIndex(reader, 0);
            if (result == -1)
            {
                _log.Warn($"[{Name}] result=-1 (GuildMemberInsert #3), no reply");
                return;
            }

            var payload = new byte[4];
            payload[0] = (byte)result;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(36, 2)));
            await connection.SendFrameAsync(0xF8, 0x33, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] guild={guild} acct={acct} result={result} → 0xF8/33 14B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x34 成员参战查询（sub_1400099C0，DBIsArcaBattleEnter）→ 回包 <b>0xF8/0x35</b>（14B）。
///   EXEC WZ_ArcaBattleMemberSelect '%s'(name@10)。
///   回包: [10]=结果 byte，[11]=req[21]（u8），[12..13]=req[22..23]。失败路径不回包。
/// </summary>
internal sealed class CArcaMemberEnterHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaMemberEnterHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x34;
    public string Name => "CArcaMemberEnter(0xF8/34)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 24) { _log.Warn($"[{Name}] too short ({req.Length} < 24)"); return; }

        string name = CharacterCore.ReadStr(req, 10, 11);
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleMemberSelect ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (DBIsArcaBattleEnter #2), no reply");
                return;
            }

            int result = ArcaF8Util.ColI32ByIndex(reader, 0);
            if (result == -1)
            {
                _log.Warn($"[{Name}] result=-1 (DBIsArcaBattleEnter #3), no reply");
                return;
            }

            var payload = new byte[4];
            payload[0] = (byte)result;
            payload[1] = req[21];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(22, 2)));
            await connection.SendFrameAsync(0xF8, 0x35, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] name={name} result={result} → 0xF8/35 14B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x38 胜方战盟落库（sub_140009BB0，GDReqArcaBattleInfo）→ <b>广播 0xF8/0x3A</b>（112B）。
///   count=req[10]；逐条 EXEC WZ_ArcaBattleWinGuildInsert '%s'(str@20i+16), %d(i32@20i+28),
///   %d(u16@20i+32), %d(u16@20i+34), 100（末参恒 100）。**循环内无 fetch**（DS_SQLExec 不自动 Fetch）。
///   任一条 exec 失败 → 中止且<b>不广播</b>；全部成功（含 count=0）→ 广播:
///   [10]=count，每盟 20B @ [12+20i]: [0..7]=req[16+20i..](8B) [8]=req[24+20i] [12..15]=req[28+20i..](i32)
///   [16..17]=req[32+20i..] [18..19]=req[34+20i..]，[9..11] 补 0。
///   广播只发给槽分组 == <c>req[12..13]</c> 的 GS（原版 :7310-7317 的 20 槽循环）；112B 帧最多 5 条记录。
/// </summary>
internal sealed class CArcaWinGuildInsertHandler : IDataHandler
{
    /// <summary>0xF8/38 广播记录容量：帧长恒 112B ⇒ [12..111] 最多 5 条 20B 记录。</summary>
    internal const int MaxBroadcastRecords = 5;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly GroupMulticastDelegate _broadcastToGroup;

    public CArcaWinGuildInsertHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options, GroupMulticastDelegate broadcastToGroup)
    {
        _log = log; _db = db; _options = options; _broadcastToGroup = broadcastToGroup;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x38;
    public string Name => "CArcaWinGuildInsert(0xF8/38)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 13) { _log.Warn($"[{Name}] too short ({req.Length} < 13)"); return; }

        int rawCount = req[10];
        int count = ClampRecordCount(rawCount);
        if (count != rawCount)
            _log.Warn($"[{Name}] count={rawCount} exceeds {MaxBroadcastRecords}-record frame; clamped (native writes past 112B stack buffer)");
        ushort group = TargetGroup(req);
        try
        {
            using var conn = _db.Create();
            for (int i = 0; i < count; i++)
            {
                int strOff = 20 * i + 16;
                if (strOff + 20 > req.Length) { _log.Warn($"[{Name}] record {i} beyond packet, abort"); return; }
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ArcaBattleWinGuildInsert ?, ?, ?, ?, 100";
                cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = CharacterCore.ReadStr(req, strOff, req.Length - strOff) });
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.Int) { Value = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(strOff + 12, 4)) });
                cmd.Parameters.Add(new OdbcParameter("@b", OdbcType.Int) { Value = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(strOff + 16, 2)) });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(strOff + 18, 2)) });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var frame = new byte[112];
            frame[10] = (byte)count;
            for (int i = 0; i < count; i++)
            {
                int src = 20 * i + 16;
                int dst = 12 + 20 * i;
                Array.Copy(req, src, frame, dst, 8);                       // [0..7] 8B
                frame[dst + 8] = req[src + 8];                             // [8] u8
                Array.Copy(req, src + 12, frame, dst + 12, 4);             // [12..15] i32
                Array.Copy(req, src + 16, frame, dst + 16, 2);             // [16..17] u16
                Array.Copy(req, src + 18, frame, dst + 18, 2);             // [18..19] u16
            }

            // 原版 FUN_140009BB0 :7310-7317：只向「槽记录分组 == req[12..13]」的 GS 广播。
            await _broadcastToGroup(frame, 0xF8, 0x3A, group, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] count={count} group={group} → broadcast 0xF8/3A 112B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>原版以 112B 栈帧容纳 5 条记录；超出即越界写（未定义）。按帧容量钳制，避免托管异常吞掉广播。</summary>
    internal static int ClampRecordCount(int rawCount) => Math.Min(rawCount, MaxBroadcastRecords);

    /// <summary>原版广播过滤键：<c>*(short*)(param_2 + 0xc)</c>。</summary>
    internal static ushort TargetGroup(byte[] req) =>
        req.Length >= 14 ? BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(12)) : (ushort)0;
}

/// <summary>
/// 0xF8/0x3B 战盟组号查询（sub_14000A250）→ 回包 <b>0xF8/0x3C</b>（14B）。
///   EXEC WZ_ArcaBattleGuildGroupNumSelect '%s'(name@10)。
///   exec 失败 / 无行 / SQL 错误 → 不回包；结果 == 0 → 也不回包（原版仅记 "iResult == 0" 错误）。
///   回包: [10..11]=结果 i16，[12..13]=req[22..23]。
/// </summary>
internal sealed class CArcaGuildGroupNumHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaGuildGroupNumHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x3B;
    public string Name => "CArcaGuildGroupNum(0xF8/3B)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 24) { _log.Warn($"[{Name}] too short ({req.Length} < 24)"); return; }

        string name = CharacterCore.ReadStr(req, 10, 12);
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleGuildGroupNumSelect ?";
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = name });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (#2), no reply");
                return;
            }

            int result = ArcaF8Util.ColI32ByIndex(reader, 0);
            if (result == 0)
            {
                _log.Warn($"[{Name}] result==0, no reply (原版 iResult==0 错误路径)");
                return;
            }

            var payload = new byte[4];
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0, 2), (short)result);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(22, 2)));
            await connection.SendFrameAsync(0xF8, 0x3C, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] name={name} result={result} → 0xF8/3C 14B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x3D 赛事信息删除（sub_14000A450，GDReqArcaBattleInfoDelete）。<b>不回包</b>。
///   EXEC WZ_ArcaBattleInfoDelete（无参）；fetch 无行仅记错误。
/// </summary>
internal sealed class CArcaInfoDeleteHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaInfoDeleteHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x3D;
    public string Name => "CArcaInfoDelete(0xF8/3D)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleInfoDelete";
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (#2)");
                return;
            }

            _ = ArcaF8Util.ColI32ByIndex(reader, 0);   // 原版 atoi 但不消费
            _log.Info($"[{Name}] exec ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x41 参战成员下限广播（sub_14000A880 + helper sub_14000A9E0）→ <b>广播 0xF8/0x42</b>（71B）。
///   ① EXEC WZ_ArcaBattleGuildNamesSelect（无参）逐行取 ≤6 个 G_Name（列缺失 → 空名）；
///   ② 每盟 EXEC WZ_ArcaBattleMemberUnderSelect '%s'，第 0 列 atoi = 未满员成员数；
///      任一 ② 无行 → 原版只记错误、<b>不广播</b>。
///   广播帧: [10]=战盟数（可为 0），每盟 10B @ [11+10i]: [0]=成员数 byte，[1..8]=战盟名(8B)，[9]=0。
/// </summary>
internal sealed class CArcaJoinMemberUnderHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly GroupMulticastDelegate _broadcastToGroup;

    public CArcaJoinMemberUnderHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options, GroupMulticastDelegate broadcastToGroup)
    {
        _log = log; _db = db; _options = options; _broadcastToGroup = broadcastToGroup;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x41;
    public string Name => "CArcaJoinMemberUnder(0xF8/41)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 12) { _log.Warn($"[{Name}] too short ({req.Length} < 12)"); return; }

        try
        {
            var names = new List<string>();
            var counts = new List<int>();
            using (var conn = _db.Create())
            {
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "EXEC WZ_ArcaBattleGuildNamesSelect";
                    using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (names.Count < 6 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        names.Add(ArcaF8Util.ColName(reader, "G_Name", 8));
                    }
                }

                foreach (string name in names)
                {
                    using var cmd2 = (OdbcCommand)conn.CreateCommand();
                    cmd2.CommandText = "EXEC WZ_ArcaBattleMemberUnderSelect ?";
                    cmd2.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = name });
                    using var r2 = (OdbcDataReader)await cmd2.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (!await r2.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        _log.Warn($"[{Name}] MemberUnderSelect no row: {name}，不广播");
                        return;
                    }

                    counts.Add(ArcaF8Util.ColI32ByIndex(r2, 0));
                }
            }

            var frame = new byte[71];
            frame[10] = (byte)counts.Count;
            for (int i = 0; i < counts.Count; i++)
            {
                int off = 11 + 10 * i;
                frame[off] = (byte)counts[i];
                ArcaF8Util.NameBytes(names[i], 8).CopyTo(frame, off + 1);
            }

            // 原版 FUN_14000A880 :7841-7843：只发给槽分组 == req[10..11] 的 GS。
            await _broadcastToGroup(frame, 0xF8, 0x42, BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)), cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] guilds={counts.Count} → broadcast 0xF8/42 71B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x43 最弱战盟取消（sub_14000AC90 + helper sub_14000ADB0）→ <b>广播 0xF8/0x44</b>（65B）。
///   ① EXEC WZ_ArcaBattleGuildNamesSelect（无参）取 ≤6 个 G_Name；
///   ② 每盟 EXEC WZ_ArcaBattleMinGuildSelect '%s', %d(=req[10])，结果 atoi &lt; 0 → 进取消名单；
///   ③ 名单逐盟 EXEC WZ_ArcaBattleMinGuildDelete '%s'。
///   广播帧: [10]=取消数，每盟 9B @ [11+9i]: [0..7]=战盟名(8B)，[8]=0。
///   helper 失败 → 原版只记错误、不广播。
/// </summary>
internal sealed class CArcaMinGuildCancelHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;
    private readonly GroupMulticastDelegate _broadcastToGroup;

    public CArcaMinGuildCancelHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options, GroupMulticastDelegate broadcastToGroup)
    {
        _log = log; _db = db; _options = options; _broadcastToGroup = broadcastToGroup;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x43;
    public string Name => "CArcaMinGuildCancel(0xF8/43)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 14) { _log.Warn($"[{Name}] too short ({req.Length} < 14)"); return; }

        int filterParam = req[10];
        try
        {
            var names = new List<string>();
            var cancel = new List<string>();
            using (var conn = _db.Create())
            {
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "EXEC WZ_ArcaBattleGuildNamesSelect";
                    using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (names.Count < 6 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        names.Add(ArcaF8Util.ColName(reader, "G_Name", 8));
                    }
                }

                foreach (string name in names)
                {
                    using var cmd2 = (OdbcCommand)conn.CreateCommand();
                    cmd2.CommandText = "EXEC WZ_ArcaBattleMinGuildSelect ?, ?";
                    cmd2.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = name });
                    cmd2.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = filterParam });
                    using var r2 = (OdbcDataReader)await cmd2.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (!await r2.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        _log.Warn($"[{Name}] MinGuildSelect no row: {name}，不广播");
                        return;
                    }

                    if (ArcaF8Util.ColI32ByIndex(r2, 0) < 0)
                    {
                        cancel.Add(name);
                    }
                }

                foreach (string name in cancel)
                {
                    using var cmd3 = (OdbcCommand)conn.CreateCommand();
                    cmd3.CommandText = "EXEC WZ_ArcaBattleMinGuildDelete ?";
                    cmd3.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = name });
                    using var r3 = (OdbcDataReader)await cmd3.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (!await r3.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        _log.Warn($"[{Name}] MinGuildDelete no row: {name}，不广播");
                        return;
                    }

                    _ = ArcaF8Util.ColI32ByIndex(r3, 0);
                }
            }

            var frame = new byte[65];
            frame[10] = (byte)cancel.Count;
            for (int i = 0; i < cancel.Count; i++)
            {
                ArcaF8Util.NameBytes(cancel[i], 8).CopyTo(frame, 11 + 9 * i);
            }

            // 原版 FUN_14000AC90 :8002-8004：只发给槽分组 == req[12..13] 的 GS。
            ushort group = req.Length >= 14 ? BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(12, 2)) : (ushort)0;
            await _broadcastToGroup(frame, 0xF8, 0x44, group, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] cancel={cancel.Count}/{names.Count} group={group} → broadcast 0xF8/44 65B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x45 已报名人数查询（sub_14000B220，GDReqRegisteredMemberCnt）→ 回包 <b>0xF8/0x46</b>（14B）。
///   EXEC GuildMemberSelect %d(dword@12)。
///   回包: [10..11]=UserIndex=req[10..11]，[12]=结果 byte（⚠ 用户索引在前、结果在后）。失败不回包。
/// </summary>
internal sealed class CArcaRegisteredMemberCntHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaRegisteredMemberCntHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x45;
    public string Name => "CArcaRegisteredMemberCnt(0xF8/45)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short ({req.Length} < 16)"); return; }

        int guildNum = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC GuildMemberSelect ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = guildNum });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (#3), no reply");
                return;
            }

            int result = ArcaF8Util.ColI32ByIndex(reader, 0);
            if (result == -1)
            {
                _log.Warn($"[{Name}] result=-1, no reply");
                return;
            }

            var payload = new byte[4];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
            payload[2] = (byte)result;
            await connection.SendFrameAsync(0xF8, 0x46, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] guildNum={guildNum} result={result} → 0xF8/46 14B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x47 报名取消广播（sub_14000B3C0）→ <b>广播 0xF8/0x48</b>（19B，<b>无 SQL 纯中继</b>）。
///   原版帧只初始化了头 10 字节（[1..4]=19、[6..9]=0xF80048），[10..18] 为<b>未初始化栈</b>
///   —— 按项目约定写 0（不抄栈残留）。槽位匹配键 = req[10..11]。
/// </summary>
internal sealed class CArcaCancelRelayHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly GroupMulticastDelegate _broadcastToGroup;

    public CArcaCancelRelayHandler(ServerLog log, DataServerOptions options, GroupMulticastDelegate broadcastToGroup)
    {
        _log = log; _options = options; _broadcastToGroup = broadcastToGroup;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x47;
    public string Name => "CArcaCancelRelay(0xF8/47)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 12) { _log.Warn($"[{Name}] too short ({req.Length} < 12)"); return; }

        var frame = new byte[19];   // [10..18] 原版为未初始化栈 → 约定写 0
        ushort group = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2));
        await _broadcastToGroup(frame, 0xF8, 0x48, group, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] relayed group={group} → broadcast 0xF8/48 19B (payload=原版栈残留,按约定置 0)");
    }
}

/// <summary>
/// 0xF8/0x4B 报名取消广播 2（sub_14000B460）→ <b>广播 0xF8/0x4C</b>（19B，<b>无 SQL 纯中继</b>）。
///   帧载荷: [10..17]=req[12..19]（8B 原样），[18]=req[20]（u8）。槽位匹配键 = req[10..11]。
/// </summary>
internal sealed class CArcaCancelRelay2Handler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly DataServerOptions _options;
    private readonly GroupMulticastDelegate _broadcastToGroup;

    public CArcaCancelRelay2Handler(ServerLog log, DataServerOptions options, GroupMulticastDelegate broadcastToGroup)
    {
        _log = log; _options = options; _broadcastToGroup = broadcastToGroup;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x4B;
    public string Name => "CArcaCancelRelay2(0xF8/4B)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 21) { _log.Warn($"[{Name}] too short ({req.Length} < 21)"); return; }

        var payload = new byte[9];
        Array.Copy(req, 12, payload, 0, 8);
        payload[8] = req[20];
        var frame = new byte[19];
        payload.CopyTo(frame, 10);
        ushort group = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2));
        await _broadcastToGroup(frame, 0xF8, 0x4C, group, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] relayed group={group} → broadcast 0xF8/4C 19B");
    }
}

/// <summary>
/// 0xF8/0x4D 战盟标记数查询（sub_14000B500）→ 回包 <b>0xF8/0x4E</b>（20B，<b>失败也回</b>）。
///   EXEC WZ_ArcaBattleMarkCntSelect %d(dword@12)。
///   exec 失败 / fetch 无行 → 结果 = -2（原版 LABEL_7 v10=-2）；回包: [10]=0，[12..13]=req[10..11]，
///   [16..19]=结果 i32。
/// </summary>
internal sealed class CArcaMarkCntSelectHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaMarkCntSelectHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x4D;
    public string Name => "CArcaMarkCntSelect(0xF8/4D)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short ({req.Length} < 16)"); return; }

        int guildNum = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));
        int result;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleMarkCntSelect ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = guildNum });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (#3) → result=-2");
                result = -2;
            }
            else
            {
                result = ArcaF8Util.ColI32ByIndex(reader, 0);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → result=-2: {ex.Message}");
            result = -2;
        }

        var payload = new byte[10];
        payload[0] = 0;   // 原版 v16=0
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(6, 4), result);
        await connection.SendFrameAsync(0xF8, 0x4E, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] guildNum={guildNum} result={result} → 0xF8/4E 20B");
    }
}

/// <summary>
/// 0xF8/0x4F 战盟标记登记（sub_14000B660，GDReqArcaBattleMarkReg）→ 回包 <b>0xF8/0x50</b>（14B，<b>成功不回、失败才回</b>）。
///   EXEC WZ_ArcaBattleMarkInsert '%s'(guild@23), %d(dword@36), '%s'(master@12), %u(dword@32)。
///   exec 成功且 fetch 有行 → close+free <b>直接 return（不回包）</b>；exec 失败或 fetch 无行 → 回
///   [10..11]=UserIndex=req[10..11]（u16），[12]=0。
/// </summary>
internal sealed class CArcaMarkRegHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaMarkRegHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x4F;
    public string Name => "CArcaMarkReg(0xF8/4F)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 40) { _log.Warn($"[{Name}] too short ({req.Length} < 40)"); return; }

        string guild = CharacterCore.ReadStr(req, 23, 13);
        int dword36 = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4));
        string master = CharacterCore.ReadStr(req, 12, 11);
        uint dword32 = BinaryPrimitives.ReadUInt32LittleEndian(req.AsSpan(32, 4));
        try
        {
            bool failed;
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ArcaBattleMarkInsert ?, ?, ?, ?";
                cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = guild });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = dword36 });
                cmd.Parameters.Add(new OdbcParameter("@m", OdbcType.VarChar) { Value = master });
                cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = unchecked((int)dword32) });
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                failed = !await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!failed)
            {
                _log.Info($"[{Name}] guild={guild} ok, no reply（原版成功路径直接 return）");
                return;
            }

            var payload = new byte[4];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
            payload[2] = 0;
            await connection.SendFrameAsync(0xF8, 0x50, payload, cancellationToken).ConfigureAwait(false);
            _log.Warn($"[{Name}] guild={guild} failed → 0xF8/50 14B 错误帧");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → 错误帧: {ex.Message}");
            try
            {
                var payload = new byte[4];
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
                payload[2] = 0;
                await connection.SendFrameAsync(0xF8, 0x50, payload, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex2) when (ex2 is not OperationCanceledException)
            {
                _log.Warn($"[{Name}] send error frame failed: {ex2.Message}");
            }
        }
    }
}

/// <summary>
/// 0xF8/0x51 战盟标记排行（sub_14000B800 + helper sub_14000BA20）→ 回包 <b>0xF8/0x52</b>（120B）。
///   ① EXEC WZ_ArcaBattleMarkRankSelect %d(dword@12)：第 0 列 → [12]（byte），第 1 列 → [16..19]（i32）；
///      无行 → 两值置 0、[20]=0。（原版从绑定缓冲 atoi，第 1 列列名不可考，按序号取——A/B 待定案）
///   ② EXEC WZ_ArcaBattleTopRankSelect（无参）：≤6 行，每行 16B @ [24+16i]:
///      [0]=名次(行号+1)，[1..8]=G_Name(8B)，[12..15]=MarkCnt(i32，列缺失 → -1)。
///   回包: [10..11]=req[10..11]，[20]=①成功标志。
/// </summary>
internal sealed class CArcaMarkRankHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaMarkRankHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x51;
    public string Name => "CArcaMarkRank(0xF8/51)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short ({req.Length} < 16)"); return; }

        int guildNum = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));
        try
        {
            // ★ 2026-10-24（P1-10，G4 一手复核 sub_14000B800）：[12..15] 是 **dword**（local_10c=uVar4，
            //   旧实现只写 1B）；[20] = **TopRank 行数 1..6**（local_res18[0]，旧实现错当 MarkRankSelect
            //   有无行标志）；MarkRankSelect 无行 或 TopRank 无行 ⇒ [12..19]/[20] 与 96B 榜单整段清 0
            //   （原版 bVar1 && cVar2 门，旧实现榜单无条件照填）。
            int selfVal0 = 0, selfVal1 = 0;
            bool markRankOk = false;
            int topRankRows = 0;
            var topRank = new byte[96];
            using (var conn = _db.Create())
            {
                using (var cmd = (OdbcCommand)conn.CreateCommand())
                {
                    cmd.CommandText = "EXEC WZ_ArcaBattleMarkRankSelect ?";
                    cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = guildNum });
                    using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        selfVal0 = ArcaF8Util.ColI32ByIndex(reader, 0);
                        selfVal1 = ArcaF8Util.ColI32ByIndex(reader, 1);
                        markRankOk = true;
                    }
                    else
                    {
                        _log.Warn($"[{Name}] MarkRankSelect no row → frame zeroed (native same)");
                    }
                }

                using (var cmd2 = (OdbcCommand)conn.CreateCommand())
                {
                    cmd2.CommandText = "EXEC WZ_ArcaBattleTopRankSelect";
                    using var r2 = (OdbcDataReader)await cmd2.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    int row = 0;
                    while (row < 6 && await r2.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        // 行 16B：[0]=名次(行号+1)、[1..8]=G_Name(8B)、[12..15]=MarkCnt(i32)。
                        int off = 16 * row;
                        topRank[off] = (byte)(row + 1);
                        ArcaF8Util.NameBytes(ArcaF8Util.ColName(r2, "G_Name", 8), 8).CopyTo(topRank.AsSpan(off + 1));
                        BinaryPrimitives.WriteInt32LittleEndian(topRank.AsSpan(off + 12, 4), ArcaF8Util.ColI32(r2, "MarkCnt"));
                        row++;
                    }
                    topRankRows = row;
                }
            }

            var payload = new byte[110];   // payload 基 = 帧[10]
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
            if (markRankOk && topRankRows > 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(2, 4), selfVal0);      // 帧[12..15] dword
                BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(6, 4), selfVal1);      // 帧[16..19]
                payload[10] = (byte)topRankRows;                                             // 帧[20] = TopRank 行数
                topRank.CopyTo(payload, 14);                                                 // 帧[24..119]
            }
            await connection.SendFrameAsync(0xF8, 0x52, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] guildNum={guildNum} self=({selfVal0},{selfVal1}) markOk={markRankOk} topRows={topRankRows} → 0xF8/52 120B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            // 原版 0xF8/51 恒回 120B；SQL 失败时走零帧，不得让 GS 等超时。
            await connection.SendFrameAsync(0xF8, 0x52, new byte[110], cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// 0xF8/0x53 战盟标记注销（sub_14000BCA0，GDReqArcaBattleMarkRegDel）。<b>不回包</b>。
///   EXEC WZ_ArcaBattleMarkRegDel %d(dword@12)；结果 == -1 仅记错误。
/// </summary>
internal sealed class CArcaMarkRegDelHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaMarkRegDelHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x53;
    public string Name => "CArcaMarkRegDel(0xF8/53)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short ({req.Length} < 16)"); return; }

        int guildNum = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleMarkRegDel ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = guildNum });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _log.Warn($"[{Name}] no row (#2)");
                return;
            }

            int result = ArcaF8Util.ColI32ByIndex(reader, 0);
            if (result == -1) _log.Warn($"[{Name}] result=-1 (#3)");
            _log.Info($"[{Name}] guildNum={guildNum} result={result}, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0x54 前五判定（sub_14000BDE0，DBSelectArcaBattleIsTopRank）→ 回包 <b>0xF8/0x2B</b>（14B，<b>恒回包</b>）。
///   EXEC WZ_ArcaBattleMarkRankSelect %d(dword@12)。
///   verdict: exec 失败 / 无行 → -1；结果 ∈ [0,6) → 0；否则 → 6。
///   回包: [10]=verdict，[12..13]=req[10..11]。⚠ 回包 sub 是 0x2B（与 0x2A 查询同应答码），不是 0x55。
/// </summary>
internal sealed class CArcaIsTopRankHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaIsTopRankHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x54;
    public string Name => "CArcaIsTopRank(0xF8/54)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short ({req.Length} < 16)"); return; }

        int guildNum = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));
        sbyte verdict;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleMarkRankSelect ?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.Int) { Value = guildNum });
            using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                verdict = -1;
            }
            else
            {
                int rank = ArcaF8Util.ColI32ByIndex(reader, 0);
                verdict = rank >= 0 && rank < 6 ? (sbyte)0 : (sbyte)6;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error → verdict=-1: {ex.Message}");
            verdict = -1;
        }

        var payload = new byte[4];
        payload[0] = unchecked((byte)verdict);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)));
        await connection.SendFrameAsync(0xF8, 0x2B, payload, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] guildNum={guildNum} verdict={verdict} → 0xF8/2B 14B");
    }
}

/// <summary>
/// 0xF8/0x57 战盟标记全清（sub_14000BF70）。<b>不回包</b>。
///   EXEC WZ_ArcaBattleGuildMarkInfoAllDel（无参、不看请求、无 fetch）。
/// </summary>
internal sealed class CArcaGuildMarkAllDelHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaGuildMarkAllDelHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0x57;
    public string Name => "CArcaGuildMarkAllDel(0xF8/57)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "EXEC WZ_ArcaBattleGuildMarkInfoAllDel";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] exec ok, no reply");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}

/// <summary>
/// 0xF8/0xFB 全标记数清单（sub_14000C0F0 + helper sub_14000C200）→ 回包 <b>0xF8/0xFC</b>（12B 头 + 16×n）。
///   EXEC WZ_ArcaBattleAllMarkCntSelect（无参）：≤250 行，每行 16B:
///   [0..7]=G_Name(8B)，[8]=0，[12..15]=MarkCnt(i32，列缺失 → -1)。
///   回包: [10..11]=行数(u16)，记录自 [12] 起。
/// </summary>
internal sealed class CArcaAllMarkCntHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaAllMarkCntHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0xFB;
    public string Name => "CArcaAllMarkCnt(0xF8/FB)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;

        try
        {
            var records = new List<(string Name, int Cnt)>();
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ArcaBattleAllMarkCntSelect";
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (records.Count < 250 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    records.Add((ArcaF8Util.ColName(reader, "G_Name", 8), ArcaF8Util.ColI32(reader, "MarkCnt")));
                }
            }

            var payload = new byte[2 + 16 * records.Count];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), (ushort)records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                int off = 2 + 16 * i;
                ArcaF8Util.NameBytes(records[i].Name, 8).CopyTo(payload, off);
                BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(off + 12, 4), records[i].Cnt);
            }

            await connection.SendFrameAsync(0xF8, 0xFC, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] rows={records.Count} → 0xF8/FC {payload.Length + 10}B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 原生 helper 失败只记 error-L3，外层仍用 v11=0 组 12B（count=0）发送；不能一帧不发。
            _log.Warn($"[{Name}] db error → 0xF8/FC count=0: {ex.Message}");
            try
            {
                var empty = new byte[2];
                await connection.SendFrameAsync(0xF8, 0xFC, empty, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception sendEx) when (sendEx is not OperationCanceledException)
            {
                _log.Warn($"[{Name}] send empty frame failed: {sendEx.Message}");
            }
        }
    }
}

/// <summary>
/// 0xF8/0xE5 全参战者清单（sub_14000C440 + helper sub_14000C5B0）→ 回包 <b>0xF8/0xE5</b>（11B 头 + 28×n）。
///   EXEC WZ_ArcaBattleAllJoinUserSelect（无参）：≤200 行，每行 28B:
///   [0..7]=G_Name(8B)，[12..15]=Number(i32，列缺失 → -1)，[16..25]=CharName(10B)。
///   回包: [10]=行数(u8)，记录自 [11] 起。helper 失败 → 原版只记错误、不回包。
/// </summary>
internal sealed class CArcaAllJoinUserHandler : IDataHandler
{
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CArcaAllJoinUserHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log; _db = db; _options = options;
    }

    public byte Head => 0xF8;
    public byte? SubHead => 0xE5;
    public string Name => "CArcaAllJoinUser(0xF8/E5)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        _log.Info($"[{Name}] conn={connection.Id} size={packet.Length}");
        if (_options.CaptureOnly) return;

        try
        {
            var records = new List<(string Guild, int Number, string CharName)>();
            using (var conn = _db.Create())
            {
                using var cmd = (OdbcCommand)conn.CreateCommand();
                cmd.CommandText = "EXEC WZ_ArcaBattleAllJoinUserSelect";
                using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (records.Count < 200 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    records.Add((ArcaF8Util.ColName(reader, "G_Name", 8), ArcaF8Util.ColI32(reader, "Number"), ArcaF8Util.ColName(reader, "CharName", 10)));
                }
            }

            var payload = new byte[1 + 28 * records.Count];
            payload[0] = (byte)records.Count;
            for (int i = 0; i < records.Count; i++)
            {
                int off = 1 + 28 * i;
                ArcaF8Util.NameBytes(records[i].Guild, 8).CopyTo(payload, off);
                BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(off + 12, 4), records[i].Number);
                ArcaF8Util.NameBytes(records[i].CharName, 10).CopyTo(payload, off + 16);
            }

            await connection.SendFrameAsync(0xF8, 0xE5, payload, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] rows={records.Count} → 0xF8/E5 {payload.Length + 10}B");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }
}
