using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// <c>0xFE/01</c> RestoreOffline 列表下发（原版 <c>sub_140063C50</c>，由分发器 case 0xFE 的
/// <c>pkt[6]==1</c> 分支调用）。一手伪码：<c>ds_all_functions.c:66265</c> / <c>ds_decomp.json</c>。
///
/// <para><b>原版流程（逐句）</b>：</para>
/// <code>
/// ① DELETE FROM RestoreOffline where GETDATE() &gt; DATEADD(ss,%d,Data)
///      %d = ((RestoreHour + RestoreDay*24)*60 + RestoreMinute)*60（ini 三键缺省 0）
/// ② SELECT * FROM RestoreOffline WHERE ServerCode=req[12..15](i32)
///      SELECT 失败 ⇒ 直接 return（**不回帧、不 UPDATE**）
/// ③ 逐行：Status 列存在且 atoi(Status)==0 ⇒ 跳过；Account/Name/Type 取值；
///      Account 重复或 Name 重复 ⇒ 跳过
/// ④ 回帧：head=0xFE sub=0x01，帧头 12B（[10..11]=行数 u16）
///      行 23B = Account[11] + Name[11] + Type[1]；缓冲 2MB，长度 &gt; 0x1FFFE8 时先发再续
/// ⑤ UPDATE RestoreOffline SET Status=%d WHERE ServerCode=%d（值恒 0，条件仅 ServerCode）
/// </code>
/// <para>★ 没有广播：只发回请求方（原版 <c>qword_142E71C30[15*serverIndex]</c> 单连接）。</para>
/// </summary>
internal sealed class CRestoreOfflineListHandler : IDataHandler
{
    internal const int RowSize = 23;
    internal const int HeaderSize = 12;
    internal const int AccountSize = 11;
    internal const int NameSize = 11;

    /// <summary>原版发送缓冲 0x200000 的续帧阈值（<c>0x1FFFE8 &lt; 当前长度</c> 时先发）。</summary>
    internal const int FlushThreshold = 0x1FFFE8;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CRestoreOfflineListHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0xFE;
    public byte? SubHead => 0x01;
    public string Name => "CRestoreOfflineList(0xFE/01)";

    /// <summary>帧内的一行（Account/Name 各 11B，末尾 NUL 补齐；Type 1B）。</summary>
    internal readonly record struct RestoreRow(string Account, string Name, byte Type);

    /// <summary>
    /// Status 列语义（原版 <c>atoi(Status)==0 ⇒ 跳过该行</c>）：
    /// 列缺失（<paramref name="status"/> = null）⇒ 保留；0 ⇒ 跳过；非 0 ⇒ 保留。
    /// </summary>
    internal static bool IncludeRowForStatus(int? status) => status is null || status.Value != 0;

    /// <summary>按原版布局组装一帧：12B 头 + 23B×count。纯函数，供台架钉住布局。</summary>
    internal static byte[] BuildFrame(IReadOnlyList<RestoreRow> rows, int start, int count)
    {
        var frame = new byte[HeaderSize + RowSize * count];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x01;
        frame[8] = 0xFE;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10, 2), (ushort)count);
        for (int i = 0; i < count; i++)
        {
            RestoreRow row = rows[start + i];
            int offset = HeaderSize + RowSize * i;
            WriteFixed(row.Account, frame.AsSpan(offset, AccountSize));
            WriteFixed(row.Name, frame.AsSpan(offset + AccountSize, NameSize));
            frame[offset + AccountSize + NameSize] = row.Type;
        }
        return frame;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly) return;
        byte[] req = packet.ToArray();
        if (req.Length < 16) { _log.Warn($"[{Name}] too short: {req.Length} < 16"); return; }

        int serverCode = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(12, 4));
        int timeoutSeconds = _options.RestoreOfflineTimeoutSeconds;

        try
        {
            using var conn = _db.Create();

            // ① 过期清理。原版忽略该 SQL 的失败（sub_140061E40 返回值未检查），故这里也降级继续。
            try
            {
                using var del = (OdbcCommand)conn.CreateCommand();
                del.CommandText = "DELETE FROM RestoreOffline where GETDATE() > DATEADD(ss,?,Data)";
                del.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = timeoutSeconds });
                await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"[{Name}] expiry delete failed (continue): {ex.Message}");
            }

            // ② SELECT。失败 ⇒ 原版 return：不回帧、不 UPDATE。
            var rows = new List<RestoreRow>();
            using (var sel = (OdbcCommand)conn.CreateCommand())
            {
                sel.CommandText = "SELECT * FROM RestoreOffline WHERE ServerCode=?";
                sel.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serverCode });
                using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                var accounts = new HashSet<string>(StringComparer.Ordinal);
                var names = new HashSet<string>(StringComparer.Ordinal);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (!IncludeRowForStatus(ReadStatus(reader))) continue;
                    string account = ReadColumnString(reader, "Account", AccountSize - 1);
                    string name = ReadColumnString(reader, "Name", NameSize - 1);
                    byte type = ReadType(reader);
                    // 原版两张 std::map 去重：Account 命中即跳过；Name 命中亦跳过。
                    if (!accounts.Add(account)) continue;
                    if (!names.Add(name)) continue;
                    rows.Add(new RestoreRow(account, name, type));
                }
            }

            // ④ 发帧（按原版 2MB 缓冲阈值续帧；通常一帧就够）。
            int sent = 0;
            int frames = 0;
            while (sent < rows.Count)
            {
                int count = Math.Min(rows.Count - sent, (FlushThreshold - HeaderSize) / RowSize);
                byte[] frame = BuildFrame(rows, sent, count);
                await connection.SendFrameAsDevsAsync(frame, 0xFE, 0x01, cancellationToken).ConfigureAwait(false);
                sent += count;
                frames++;
            }

            // ⑤ 标记已下发。值与条件逐字取伪码：SET Status=0 WHERE ServerCode=%d。
            using (var upd = (OdbcCommand)conn.CreateCommand())
            {
                upd.CommandText = "UPDATE RestoreOffline SET Status=? WHERE ServerCode=?";
                upd.Parameters.Add(new OdbcParameter("@st", OdbcType.Int) { Value = 0 });
                upd.Parameters.Add(new OdbcParameter("@s", OdbcType.Int) { Value = serverCode });
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            _log.Info($"[{Name}] serverCode={serverCode} rows={rows.Count} frames={frames} timeoutSec={timeoutSeconds}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>Status 列：缺失 ⇒ null；NULL/非数字 ⇒ 0（原版 atoi("")/atoi(NULL 缓冲) 语义）。</summary>
    private static int? ReadStatus(IDataRecord record)
    {
        int ordinal;
        try { ordinal = record.GetOrdinal("Status"); }
        catch (IndexOutOfRangeException) { return null; }
        if (record.IsDBNull(ordinal)) return 0;
        return int.TryParse(Convert.ToString(record.GetValue(ordinal)), out int value) ? value : 0;
    }

    private static byte ReadType(IDataRecord record)
    {
        int ordinal;
        try { ordinal = record.GetOrdinal("Type"); }
        catch (IndexOutOfRangeException) { return 0xFF; }   // 伪码 v16 = -1 ⇒ Str[22]=0xFF
        if (record.IsDBNull(ordinal)) return 0;
        return int.TryParse(Convert.ToString(record.GetValue(ordinal)), out int value) ? (byte)(value & 0xFF) : (byte)0;
    }

    /// <summary>原版 strncpy_s(dst, 11, src, 10)：最多 10 字符 + NUL，短值补 0。</summary>
    private static string ReadColumnString(IDataRecord record, string column, int maxChars)
    {
        int ordinal;
        try { ordinal = record.GetOrdinal(column); }
        catch (IndexOutOfRangeException) { return string.Empty; }
        if (record.IsDBNull(ordinal)) return string.Empty;
        string value = Convert.ToString(record.GetValue(ordinal)) ?? string.Empty;
        return value.Length <= maxChars ? value : value[..maxChars];
    }

    private static void WriteFixed(string value, Span<byte> destination)
    {
        // ★ 2026-10-24（P1-1/G3 根因 3，G1 坐实）：Account/Name 回帧须原 GBK 字节
        //   （ds_all_functions.c:66597-66602 strncpy 原字节），否则 GS 按名匹配失败。
        GbkInit.Ensure();
        destination.Clear();
        Encoding enc = Encoding.GetEncoding("GBK");
        byte[] bytes = enc.GetBytes(value);
        int count = Math.Min(bytes.Length, destination.Length - 1);
        bytes.AsSpan(0, count).CopyTo(destination);
    }
}
