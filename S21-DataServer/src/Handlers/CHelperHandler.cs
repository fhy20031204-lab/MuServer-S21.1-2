using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CHelper（离线挂机设置 · 0xFD/0x26 读 · 0xFD/0x27 写）—— 2026-10-17 续审三重写。
///
/// <para><b>原版两条路（伪码 <c>ida_pseudo/ds_pseudo/shard_001.json</c> 键
/// <c>0x14005c840</c> / <c>0x14005cc80</c>）：</b></para>
/// <list type="bullet">
/// <item><b>0x26 读</b>：<c>SELECT * FROM OfflineHelper WHERE Account=req+16 AND Name=req+27</c>
/// （★ 读侧用的是 **+16/+27**，与写侧 +10/+21 **不同**）；无行 ⇒ <b>静默不回帧</b>；
/// 有行 ⇒ 回 <b>140B</b> 帧（<c>[0]=0x38 [1..4]=140 [5]=0xF9 [6]=0x26 [8]=0xFD [12..15]=req+12</c>），
/// 载荷 = **六个 hex 串列**解码后的定长区：
/// <c>[16..70] CustomAttackName 55B</c> · <c>[71..125] CustomAttackPassword 55B</c> ·
/// <c>[126..130] PartyLockStauts 5B</c> · <c>[131..135] SummonLockStauts 5B</c> ·
/// <c>[136..137] SpawnLockStauts 2B</c> · <c>[138..139] CharacterLockStatus 2B</c>。</item>
/// <item><b>0x27 写</b>：<c>SELECT ... WHERE Account=req+10 AND Name=req+21</c> → 有行 UPDATE、无行 INSERT；
/// 六个列按 <b>SQL_C_BINARY</b> 绑：<c>req+32(55)</c> · <c>req+87(55)</c> · <c>req+142(5)</c> ·
/// <c>req+147(5)</c> · <c>req+152(2)</c> · <c>req+154(2)</c>；<b>无回帧</b>。</item>
/// </list>
///
/// <para>★ 旧实现三处错：① 读侧 Account/Name 取 <c>+10/+21</c>（那是写侧偏移）；
/// ② 把六个列读成 4 个整数、只填 4 字节；③ 回帧只有 <c>10+55=65B</c>（原版 140B，且 55/55/5/5/2/2 六段）。
/// 本实现按原版逐段重建；写侧改为六段二进制参数。</para>
/// </summary>
internal sealed class CHelperHandler : IDataHandler
{
    /// <summary>原版 <c>n140 = 140</c>。</summary>
    internal const int FrameSize = 140;
    /// <summary>六个字段的长度（读侧解码窗口 / 写侧绑定长度，同一组）。</summary>
    internal static readonly int[] FieldLengths = [55, 55, 5, 5, 2, 2];
    /// <summary>读侧字段在帧内的起点。</summary>
    internal static readonly int[] ReadOffsets = [16, 71, 126, 131, 136, 138];
    /// <summary>写侧字段在请求内的起点。</summary>
    internal static readonly int[] WriteOffsets = [32, 87, 142, 147, 152, 154];
    /// <summary>DB 列名（顺序 = 读侧窗口顺序）。</summary>
    internal static readonly string[] Columns =
        ["CustomAttackName", "CustomAttackPassword", "PartyLockStauts", "SummonLockStauts", "SpawnLockStauts", "CharacterLockStatus"];

    private readonly byte _sub;
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CHelper(0xFD/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CHelperHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub;
        _log = log;
        _db = db;
        _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] b = packet.ToArray();
        if (_sub == 0x26)
        {
            await ReadAsync(b, connection, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await WriteAsync(b, cancellationToken).ConfigureAwait(false);
        }
    }

    // ── 0x26：读（+16/+27；无行静默；140B 帧） ───────────────────────────────

    private async Task ReadAsync(byte[] b, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (b.Length < 38) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
        string account = ReadName(b, 16, 11);
        string name = ReadName(b, 27, 11);
        int echo = BitConverter.ToInt32(b, 12);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText =
                "SELECT " + string.Join(",", Columns) + " FROM OfflineHelper WHERE Account=? AND Name=?";
            cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // 原版：SQLFetch == 100 ⇒ 关游标直接 return（不回帧）。
                _log.Info($"[{Name}] no row Account={account} Name={name} -> silent");
                return;
            }

            var fields = new byte[6][];
            for (int i = 0; i < 6; i++)
            {
                fields[i] = ReadBlob(reader, i, FieldLengths[i]);
            }

            byte[] frame = BuildReadFrame(echo, fields);
            await connection.SendFrameAsDevsAsync(frame, 0xFD, 0x26, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] read Account={account} Name={name}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// 140B 读侧帧（供自检锚定）：<c>[16..70]/[71..125]/[126..130]/[131..135]/[136..137]/[138..139]</c>
    /// 依次是六个 hex 串列的 55/55/5/5/2/2 解码窗口。
    /// </summary>
    internal static byte[] BuildReadFrame(int echo, IReadOnlyList<byte[]> fields)
    {
        byte[] frame = new byte[FrameSize];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), FrameSize);
        frame[5] = 0xF9;
        frame[6] = 0x26;
        frame[7] = 0x00;
        frame[8] = 0xFD;
        frame[9] = 0x00;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), echo);
        for (int i = 0; i < 6; i++)
        {
            // 列类型 = varbinary（S21 schema 同族全 varbinary；原版 hex 解码是 ODBC binary→char 文本还原）
            byte[] raw = i < fields.Count ? fields[i] ?? [] : [];
            raw.AsSpan(0, Math.Min(FieldLengths[i], raw.Length)).CopyTo(frame.AsSpan(ReadOffsets[i], FieldLengths[i]));
        }

        return frame;
    }

    // ── 0x27：写（+10/+21；六段二进制参数；无回帧） ───────────────────────────

    private async Task WriteAsync(byte[] b, CancellationToken cancellationToken)
    {
        if (b.Length < 156) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
        string account = ReadName(b, 10, 11);
        string name = ReadName(b, 21, 11);
        var values = new byte[6][];
        for (int i = 0; i < 6; i++)
        {
            values[i] = b.AsSpan(WriteOffsets[i], FieldLengths[i]).ToArray();
        }

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var sel = (OdbcCommand)conn.CreateCommand())
            {
                sel.CommandText = "SELECT COUNT(*) FROM OfflineHelper WHERE Account=? AND Name=?";
                sel.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                sel.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
                exists = Convert.ToInt64(await sel.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L) > 0;
            }

            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = exists
                ? "UPDATE OfflineHelper SET " + string.Join(",", Array.ConvertAll(Columns, c => c + "=?")) +
                  " WHERE Account=? AND Name=?"
                : "INSERT INTO OfflineHelper (Account,Name," + string.Join(",", Columns) + ") VALUES (?,?," +
                  string.Join(",", Columns.Select(_ => "?")) + ")";
            if (!exists)
            {
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            }

            for (int i = 0; i < 6; i++)
            {
                // 原版 SQL_C_BINARY / SQL_BINARY，ColumnSize = 55/55/5/5/2/2
                cmd.Parameters.Add(new OdbcParameter("@f" + i, OdbcType.VarBinary) { Value = values[i] });
            }

            if (exists)
            {
                cmd.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            }

            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] {(exists ? "UPDATE" : "INSERT")} Account={account} Name={name}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static byte[] ReadBlob(DbDataReader reader, int index, int length)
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
            byte[] ascii = System.Text.Encoding.ASCII.GetBytes(Convert.ToString(v) ?? string.Empty);
            ascii.AsSpan(0, Math.Min(length, ascii.Length)).CopyTo(buf);
        }

        return buf;
    }

    private static string ReadName(byte[] b, int offset, int length)
    {
        int end = offset;
        int limit = Math.Min(b.Length, offset + length);
        while (end < limit && b[end] != 0) end++;
        return System.Text.Encoding.GetEncoding("GBK").GetString(b, offset, end - offset);   // P1-1: Account/Name
    }
}
