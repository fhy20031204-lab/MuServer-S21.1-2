using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CMultiPostList（0xFD/0x22 读 · 0xFD/0x23 写）—— 2026-10-17 续审重写。
///
/// <para><b>原版两条完全不同的路</b>（IDA 伪码 <c>ida_pseudo/ds_pseudo/shard_001.json</c>）：</para>
/// <list type="bullet">
/// <item><b>0x22</b> <c>sub_14005A350</c>：<c>SELECT * FROM MultiPostList WHERE name='%s'</c>（name=req+16）；
/// <b>SQLFetch == 100（无行）⇒ 关闭游标直接 return，不回任何帧</b>；
/// 有行才建 <b>320B</b> 帧：<c>[0]=0x38 [1..4]=320 [5]=0xF9 [6]=0x22 [8]=0xFD</c> ·
/// <c>[12..15]=req+12</c> 回显 · <c>[16]=status</c> · <c>[17+60i..]</c> = List1..5
/// （每列经 <c>sub_1400621D0</c> <b>hex 串→60B 二进制</b>解码；列缺 = 全 0，列 NULL = 解码空串 ⇒ 全 0）。</item>
/// <item><b>0x23</b> <c>sub_14005A7A0</c>：<b>写侧，无回帧</b>。
/// <c>SELECT * ... WHERE name=req+10</c> → 有行 UPDATE、无行 INSERT；
/// 载荷 = <c>name(req+10,11B)</c> · <c>status(req+21,1B)</c> · <c>List1..5(req+22/+82/+142/+202/+262 各 60B)</c>，
/// 列表以 <b>SQL_C_BINARY 60B</b> 绑定（原版 <c>SQLBindParameter(...,-2,-3,0x3C,...)</c>）。</item>
/// </list>
///
/// <para>★ 旧实现的四处偏差（续审逐条证）：① 0x23 被当读侧、② 状态写 [41] 而原版 [16]、
/// ③ 列表写 [42+60i] 而原版 [17+60i]（且 42+4×60 超出 320 ⇒ List5 必抛）、
/// ④ 列表未过 HexCodec、且无行时仍回帧。</para>
/// </summary>
internal sealed class CMultiPostListHandler : IDataHandler
{
    /// <summary>原版 <c>n320 = 320</c>（定长；10B 帧头 + 2B 未用 + 4B 回显 + 1B status + 5×60B 列表 + 3B 尾）。</summary>
    internal const int FrameSize = 320;

    private readonly byte _sub;
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CMultiPostList(0xFD/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMultiPostListHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub; _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] b = packet.ToArray();
        if (_sub == 0x22)
        {
            await ReadAsync(b, connection, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await WriteAsync(b, cancellationToken).ConfigureAwait(false);
        }
    }

    // ── 0x22：读侧（无行 = 不回帧） ────────────────────────────────────────────

    private async Task ReadAsync(byte[] b, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (b.Length < 27) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
        string name = ReadName(b, 16, 11);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT status, List1, List2, List3, List4, List5 FROM MultiPostList WHERE name=?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // 原版：SQLFetch == 100 ⇒ SQLCloseCursor + SQLFreeStmt，直接 return（不回帧）。
                _log.Info($"[{Name}] no row for name={name} -> silent (原版不回帧)");
                return;
            }

            byte status = ReadByteByOrdinal(reader, 0);
            var lists = new byte[5][];
            for (int i = 0; i < 5; i++)
            {
                lists[i] = ReadBlobByOrdinal(reader, i + 1, 60);
            }

            byte[] frame = BuildReadFrame(status, lists, BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(12, 4)));
            await connection.SendFrameAsDevsAsync(frame, 0xFD, _sub, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] query name={name} status=0x{status:X2}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// 320B 读侧帧（供自检直接锚定）。
    /// 偏移一手：原版栈缓冲 <c>[rsp+30]=0x38 · [rsp+31]=0x140(320) · [rsp+35]=0xF9 ·
    /// [rsp+36]=0x00FD0022 · [rsp+3C]=echo · [rsp+40]=status · [rsp+41]=List1 …</c>。
    /// </summary>
    internal static byte[] BuildReadFrame(byte status, IReadOnlyList<byte[]> lists, int session = 0)
    {
        byte[] frame = new byte[FrameSize];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), FrameSize);
        frame[5] = 0xF9;
        frame[6] = 0x22;
        frame[7] = 0x00;
        frame[8] = 0xFD;
        frame[9] = 0x00;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), session);
        frame[16] = status;
        for (int i = 0; i < 5; i++)
        {
            // 列类型 = varbinary（同族 S21 schema 全用 varbinary；原版 sub_1400621D0 是 ODBC binary→char 的十六进制文本还原）
            byte[] raw = i < lists.Count ? lists[i] ?? [] : [];
            raw.AsSpan(0, Math.Min(60, raw.Length)).CopyTo(frame.AsSpan(17 + 60 * i, 60));
        }

        return frame;
    }

    // ── 0x23：写侧（无回帧） ──────────────────────────────────────────────────

    private async Task WriteAsync(byte[] b, CancellationToken cancellationToken)
    {
        if (b.Length < 322) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
        string name = ReadName(b, 10, 11);
        int status = b[21];
        var lists = new byte[5][];
        for (int i = 0; i < 5; i++)
        {
            lists[i] = b.AsSpan(22 + 60 * i, 60).ToArray();
        }

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var sel = (OdbcCommand)conn.CreateCommand())
            {
                sel.CommandText = "SELECT COUNT(*) FROM MultiPostList WHERE name=?";
                sel.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                exists = Convert.ToInt32(await sel.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0) > 0;
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = exists
                ? "UPDATE MultiPostList SET status=?,List1=?,List2=?,List3=?,List4=?,List5=? WHERE name=?"
                : "INSERT INTO MultiPostList (name,status,List1,List2,List3,List4,List5) VALUES (?,?,?,?,?,?,?)";
            if (!exists)
            {
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            }

            cmd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = status });
            for (int i = 0; i < 5; i++)
            {
                // 原版 SQL_C_BINARY / SQL_BINARY，ColumnSize = 0x3C
                cmd.Parameters.Add(new OdbcParameter("@l" + i, OdbcType.VarBinary) { Value = lists[i] });
            }

            if (exists)
            {
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            }

            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            // 原版 0x23 全程无回帧（只 SELECT/INSERT/UPDATE + CloseCursor）。
            _log.Info($"[{Name}] {(exists ? "UPDATE" : "INSERT")} name={name} status={status}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    // ── 列读取：原版语义「列缺失 = -1 / 列存在但 NULL = 0」与「列缺失 = 空串」 ──

    private static int Ordinal(DbDataReader reader, int index)
    {
        // 原版按列名 stricmp 找列；这里按 SELECT 的列序取，但保留「缺列」的可表达性。
        return index < reader.FieldCount ? index : -1;
    }

    private static byte ReadByteByOrdinal(DbDataReader reader, int index)
    {
        int ord = Ordinal(reader, index);
        if (ord < 0) return 0xFF;                    // 列缺失 ⇒ atoi 前的 -1 ⇒ 0xFF
        if (reader.IsDBNull(ord)) return 0x00;       // 列存在但 NULL ⇒ atoi("") = 0
        return Convert.ToByte(reader.GetValue(ord));
    }

    private static byte[] ReadBlobByOrdinal(DbDataReader reader, int index, int length)
    {
        byte[] buf = new byte[length];
        if (index >= reader.FieldCount || reader.IsDBNull(index)) return buf;
        object v = reader.GetValue(index);
        if (v is byte[] raw)
        {
            raw.AsSpan(0, Math.Min(length, raw.Length)).CopyTo(buf);
        }
        else
        {
            // Native ODBC string extraction exposes binary columns as hexadecimal.
            // A typed byte[] above is already decoded; text must pass through HexCodec.
            string hex = Convert.ToString(v) ?? string.Empty;
            bool binaryColumn = reader.GetDataTypeName(index).ToLowerInvariant() is "blob" or "binary" or "varbinary" or "image";
            if (binaryColumn && hex.StartsWith("X'", StringComparison.OrdinalIgnoreCase) && hex.EndsWith('\''))
                hex = hex[2..^1];
            else if (binaryColumn && hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                hex = hex[2..];
            HexCodec.Decode(hex, buf);
        }

        return buf;
    }

    private static string ReadTextByOrdinal(DbDataReader reader, int index)
    {
        int ord = Ordinal(reader, index);
        if (ord < 0 || reader.IsDBNull(ord)) return string.Empty;
        object v = reader.GetValue(ord);
        return v is byte[] bytes
            ? System.Text.Encoding.ASCII.GetString(bytes)
            : Convert.ToString(v) ?? string.Empty;
    }

    private static string ReadName(byte[] b, int offset, int length)
    {
        int end = offset;
        int limit = Math.Min(b.Length, offset + length);
        while (end < limit && b[end] != 0) end++;
        return System.Text.Encoding.GetEncoding("GBK").GetString(b, offset, end - offset);   // P1-1: name
    }
}
