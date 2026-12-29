using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CQuestExp（0xF7 读）—— 2026-10-17 续审四按原版重写。
///
/// <para><b>原版 <c>sub_14005BCB0</c>（伪码 shard_001 键 <c>0x14005bcb0</c>）：</b>
/// <c>SELECT * FROM T_QUEST_EXP_INFO WHERE CHAR_NAME=req+16</c>；SQL 成功即回（0 行也回，count=0），
/// 帧 = <b>16B 头 + 40B × N</b>（N ≤ <c>0x19</c>=25）：
/// <c>[0]=0x38 [1..4]=总长 [5]=0xF9 [6]=0x00 [8]=0xF6</c>（★ 响应 head 是 <b>0xF6</b>，与请求 0xF7 不同）·
/// <c>[10]=行数</c> · <c>[11]</c> 原版未初始化（写 0） · <c>[12..15]=req+12</c> 回显。</para>
///
/// <para><b>40B 记录</b>（一手：<c>LODWORD(v35)=n0xFF+(v11&lt;&lt;16)</c> · <c>WORD2(v35)=v15</c> ·
/// <c>*(QWORD*)&amp;v36[8]=v17</c> · <c>*(QWORD*)&amp;v36[16]=v20</c> · 三处 <c>sub_1400621D0(...,5)</c>）：
/// <c>[0..1] EPISODE · [2..3] QUEST_SWITCH · [4..5] PROG_STATE · [6..10] ASK_INDEX(hex) ·
/// [11..15] ASK_VALUE(hex) · [16..20] ASK_STATE(hex) · [21..23] 原版未初始化(写 0) ·
/// [24..31] StartDateConvert(i64) · [32..39] EndDateConvert(i64)</c>。</para>
///
/// <para>★ 旧实现五处错：只取 4 列（丢三个 hex 列与两个日期）· 记录 16B（应 40B）· 载荷从 [8] 起
/// （应 [16]）· 无行数字段 <c>[10]</c> 与回显 <c>[12..15]</c> · 响应 head 用 0xF7（应 0xF6）。</para>
/// </summary>
internal sealed class CQuestExpHandler : IDataHandler
{
    /// <summary>帧头长度（16B）。</summary>
    internal const int HeaderSize = 16;
    /// <summary>单条记录长度（40B）。</summary>
    internal const int RecordSize = 40;
    /// <summary>原版行数上限 <c>0x19</c>。</summary>
    internal const int MaxRows = 25;
    /// <summary>三处 hex 列解码长度（各 5B）。</summary>
    internal const int HexFieldSize = 5;

    private readonly byte _sub;
    public byte Head => 0xF7;
    public byte? SubHead => null;
    public string Name => "CQuestExp(0xF7)";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CQuestExpHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub;
        _log = log;
        _db = db;
        _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (packet.Length < 27) { _log.Warn($"[{Name}] too short"); return; }

        byte[] b = packet.ToArray();
        string charName = ReadName(b, 16, 11);
        int echo = BitConverter.ToInt32(b, 12);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText =
                "SELECT EPISODE,QUEST_SWITCH,PROG_STATE,ASK_INDEX,ASK_VALUE,ASK_STATE,StartDateConvert,EndDateConvert " +
                "FROM T_QUEST_EXP_INFO WHERE CHAR_NAME=?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });

            var rows = new List<QuestExpRow>(MaxRows);
            using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    // 原版 sub_14005BCB0 LABEL_42：EPISODE∉1..24 或 QUEST_SWITCH>255 的行跳过。
                    int ep = Int(reader, 0), qs = Int(reader, 1);
                    if (unchecked((uint)(ep - 1)) > 0x17 || unchecked((uint)qs) > 0xFF) continue;
                    rows.Add(new QuestExpRow(
                        Episode: (short)ep,
                        QuestSwitch: (short)qs,
                        ProgState: (short)Int(reader, 2),
                        AskIndex: Blob(reader, 3, HexFieldSize),
                        AskValue: Blob(reader, 4, HexFieldSize),
                        AskState: Blob(reader, 5, HexFieldSize),
                        StartDateConvert: Long(reader, 6),
                        EndDateConvert: Long(reader, 7)));
                    if (rows.Count >= MaxRows) break;
                }
            }

            byte[] frame = BuildReadFrame(echo, rows);
            // 原版响应 head = 0xF6（[6]=0x00 · [8]=0xF6），请求是 0xF7。
            await connection.SendFrameAsDevsAsync(frame, 0xF6, 0x00, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] CHAR_NAME={charName} rows={rows.Count}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>16B 头 + 40B × N（供自检锚定）。</summary>
    internal static byte[] BuildReadFrame(int echo, IReadOnlyList<QuestExpRow> rows)
    {
        int count = Math.Min(MaxRows, rows.Count);
        byte[] frame = new byte[HeaderSize + RecordSize * count];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[7] = 0x00;
        frame[8] = 0xF6;
        frame[9] = 0x00;
        frame[10] = (byte)count;
        // [11] 原版取自未初始化字节 v34 ⇒ 写 0。
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), echo);

        for (int i = 0; i < count; i++)
        {
            QuestExpRow r = rows[i];
            int o = HeaderSize + RecordSize * i;
            // 原版 dword = QUEST_SWITCH + (EPISODE<<16)，小端落帧 [0..1]=QS、[2..3]=EP。
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(o, 2), r.QuestSwitch);
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(o + 2, 2), r.Episode);
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(o + 4, 2), r.ProgState);
            // 列类型 = varbinary(5)（S21 schema 实证）：原样拷贝。
            CopyBlob(r.AskIndex, frame.AsSpan(o + 6, HexFieldSize));
            CopyBlob(r.AskValue, frame.AsSpan(o + 11, HexFieldSize));
            CopyBlob(r.AskState, frame.AsSpan(o + 16, HexFieldSize));
            // [o+21..23] 原版未初始化（v36[5..7] 无写者）⇒ 0。
            BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(o + 24, 8), r.StartDateConvert);
            BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(o + 32, 8), r.EndDateConvert);
        }

        return frame;
    }

    /// <summary>0xF7 读侧一条 40B 记录。</summary>
    internal readonly record struct QuestExpRow(
        short Episode, short QuestSwitch, short ProgState,
        byte[] AskIndex, byte[] AskValue, byte[] AskState,
        long StartDateConvert, long EndDateConvert);

    // ── 列读取：原版「列缺失 ⇒ -1 / 列存在但 NULL ⇒ atoi("")=0」 ─────────────

    private static int Int(DbDataReader reader, int ordinal)
    {
        if (ordinal >= reader.FieldCount) return -1;
        if (reader.IsDBNull(ordinal)) return 0;
        object v = reader.GetValue(ordinal);
        if (v is string s) return int.TryParse(s, out int n) ? n : 0;
        try
        {
            return Convert.ToInt32(v);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;   // 原版 atoi：非整数/越界列按 0，不因单列脏值丢整帧
        }
    }

    private static long Long(DbDataReader reader, int ordinal)
    {
        if (ordinal >= reader.FieldCount) return -1;
        if (reader.IsDBNull(ordinal)) return 0;
        object v = reader.GetValue(ordinal);
        if (v is string s) return long.TryParse(s, out long n) ? n : 0;
        try
        {
            return Convert.ToInt64(v);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }

    private static byte[] Blob(DbDataReader reader, int ordinal, int length)
    {
        byte[] buf = new byte[length];
        if (ordinal >= reader.FieldCount || reader.IsDBNull(ordinal)) return buf;
        object v = reader.GetValue(ordinal);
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

    private static void CopyBlob(byte[]? src, Span<byte> dst)
    {
        if (src is null) return;
        src.AsSpan(0, Math.Min(dst.Length, src.Length)).CopyTo(dst);
    }

    private static string ReadName(byte[] b, int offset, int length)
    {
        int end = offset;
        int limit = Math.Min(b.Length, offset + length);
        while (end < limit && b[end] != 0) end++;
        return System.Text.Encoding.GetEncoding("GBK").GetString(b, offset, end - offset);   // P1-1: CHAR_NAME
    }
}
