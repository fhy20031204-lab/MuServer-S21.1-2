using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CDeathRecords（0xFD/0x17 写 · 0xFD/0x18 读）—— 2026-10-17 续审重写。
///
/// <para><b>原版两条路（IDA 伪码 <c>ida_pseudo/ds_pseudo/shard_000.json</c>）：</b></para>
/// <list type="bullet">
/// <item><b>0x17</b> <c>sub_140026D80</c>：一次请求写 <b>两行</b>——
/// ① <c>CharacterIndex=req+72 ∧ KillerName=req+22</c> 的 SELECT ⇒ 无行 INSERT（Murdered=1/Killed=0）否则 <c>Murdered+=1</c>；
/// ② <c>CharacterIndex=req+80 ∧ KillerName=req+10</c> 的 SELECT ⇒ 无行 INSERT（Murdered=0/Killed=1）否则 <c>Killed+=1</c>。
/// 两侧的 cLevel/Guild 分别取 <c>+40/+55</c> 与 <c>+36/+44</c>，KillerClass 分别取 <c>+33/+21</c>。
/// 旧实现只写第①行、且把 <c>_sub==0x18</c> 也接成写侧 ⇒ 第②行与整条读侧都丢。</item>
/// <item><b>0x18</b> <c>sub_140026FE0</c>：<b>读侧</b>。
/// <c>SELECT TOP 50 * FROM DeathRecords WHERE CharacterIndex=req+32 ORDER BY Date DESC</c>；
/// 回 <b>20B 头 + 60B × N</b> 帧，且 <b>响应 sub = 0x17</b>（反汇编实证 <c>[r15+6]=0x00FD0017</c>）：
/// <c>[12..15]=req+12</c> 回显 · <c>[16..19]=行数</c>。SQL 成功即回（0 行也回，count=0）。</item>
/// </list>
///
/// <para><b>60B 记录布局</b>（一手：<c>[rsp+38]/[rsp+48]</c> 两 16B 段 + <c>v34</c> 的两次 OWORD 拷贝）：
/// <c>[0..10]</c> KillerName · <c>[11]</c> KillerClass · <c>[12..15]</c> cLevel ·
/// <c>[16..26]</c> Guild · <c>[27]</c> 原版未初始化（写 0） · <c>[28..31]</c> Murdered ·
/// <c>[32..35]</c> Killed · <c>[36..39]</c> Map · <c>[40..59]</c> Date（19 字符 + 补 0）。</para>
/// </summary>
internal sealed class CDeathRecordsHandler : IDataHandler
{
    /// <summary>读侧帧头长（20B）。</summary>
    internal const int ListHeaderSize = 20;
    /// <summary>单条记录长（60B）。</summary>
    internal const int RecordSize = 60;
    /// <summary>原版 <c>SELECT TOP %d</c> 的 50。</summary>
    internal const int MaxRecords = 50;

    private readonly byte _sub;
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CDeathRecords(0xFD/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CDeathRecordsHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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
        if (_sub == 0x17)
        {
            await RecordDeathAsync(b, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await ListRecordsAsync(b, connection, cancellationToken).ConfigureAwait(false);
        }
    }

    // ── 0x17：一次请求写两行（原版 ① Murdered / ② Killed） ────────────────────

    private async Task RecordDeathAsync(byte[] b, CancellationToken cancellationToken)
    {
        if (b.Length < 88) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }

        string victim = ReadName(b, 10, 11);
        int victimClass = b[21];
        string killer = ReadName(b, 22, 11);
        int killerClass = b[33];
        int map = BitConverter.ToInt32(b, 68);

        try
        {
            using var conn = (DbConnection)_db.Create();
            // 0x17 两行（Murdered/Killed）必须同事务：原生逐条自动提交，第二行失败会留下半套台账。
            // SERIALIZABLE + SELECT ... WITH (UPDLOCK,HOLDLOCK) 同时封住 SELECT COUNT → INSERT 的 TOCTOU。
            using var tx = conn.BeginTransaction(IsolationLevel.Serializable);

            // ① 被杀记录：CharacterIndex = +72，KillerName = +22，Murdered += 1
            await UpsertAsync(conn, tx,
                name: victim, cls: victimClass, killerName: killer, killerClass: killerClass,
                level: BitConverter.ToInt32(b, 40), guild: ReadName(b, 55, 12), map: map,
                characterIndex: BitConverter.ToInt64(b, 72),
                counterColumn: "Murdered", insertMurdered: 1, insertKilled: 0,
                cancellationToken).ConfigureAwait(false);

            // ② 击杀记录：CharacterIndex = +80，KillerName = +10，Killed += 1
            await UpsertAsync(conn, tx,
                name: killer, cls: killerClass, killerName: victim, killerClass: victimClass,
                level: BitConverter.ToInt32(b, 36), guild: ReadName(b, 44, 11), map: map,
                characterIndex: BitConverter.ToInt64(b, 80),
                counterColumn: "Killed", insertMurdered: 0, insertKilled: 1,
                cancellationToken).ConfigureAwait(false);

            tx.Commit();
            _log.Info($"[{Name}] 0x17 victim={victim} killer={killer} ci={BitConverter.ToInt64(b, 72)}/{BitConverter.ToInt64(b, 80)}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    private static async Task UpsertAsync(
        DbConnection conn, DbTransaction tx,
        string name, int cls, string killerName, int killerClass,
        int level, string guild, int map, long characterIndex,
        string counterColumn, int insertMurdered, int insertKilled,
        CancellationToken cancellationToken)
    {
        bool exists;
        using (var sel = (DbCommand)conn.CreateCommand())
        {
            sel.Transaction = tx;
            // 原版：SELECT * FROM DeathRecords WHERE CharacterIndex=%I64d AND KillerName='%s'
            // 行锁/范围锁把 SELECT→INSERT 的 TOCTOU 关掉（并发首写只允许一个 INSERT）。
            sel.CommandText = "SELECT COUNT(*) FROM DeathRecords WITH (UPDLOCK,HOLDLOCK) WHERE CharacterIndex=? AND KillerName=?";
            sel.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            sel.Parameters.Add(new OdbcParameter("@kn", OdbcType.VarChar) { Value = killerName });
            exists = Convert.ToInt64(await sel.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L) > 0;
        }

        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.Transaction = tx;
        if (exists)
        {
            // 原版：UPDATE DeathRecords SET cLevel=%d,Guild='%s',<counter>+=1,Map=%d,Date=getdate()
            cmd.CommandText =
                $"UPDATE DeathRecords SET cLevel=?,Guild=?,{counterColumn}+=1,Map=?,Date=getdate() " +
                "WHERE CharacterIndex=? AND KillerName=?";
            cmd.Parameters.Add(new OdbcParameter("@lv", OdbcType.Int) { Value = level });
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = guild });
            cmd.Parameters.Add(new OdbcParameter("@m", OdbcType.Int) { Value = map });
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
            cmd.Parameters.Add(new OdbcParameter("@kn", OdbcType.VarChar) { Value = killerName });
        }
        else
        {
            // 原版：INSERT INTO DeathRecords (Name,Class,KillerName,KillerClass,cLevel,Guild,Murdered,Killed,Map,Date,CharacterIndex)
            cmd.CommandText =
                "INSERT INTO DeathRecords (Name,Class,KillerName,KillerClass,cLevel,Guild,Murdered,Killed,Map,Date,CharacterIndex) " +
                "VALUES (?,?,?,?,?,?,?,?,?,getdate(),?)";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = name });
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = cls });
            cmd.Parameters.Add(new OdbcParameter("@kn", OdbcType.VarChar) { Value = killerName });
            cmd.Parameters.Add(new OdbcParameter("@kc", OdbcType.Int) { Value = killerClass });
            cmd.Parameters.Add(new OdbcParameter("@lv", OdbcType.Int) { Value = level });
            cmd.Parameters.Add(new OdbcParameter("@g", OdbcType.VarChar) { Value = guild });
            cmd.Parameters.Add(new OdbcParameter("@mur", OdbcType.Int) { Value = insertMurdered });
            cmd.Parameters.Add(new OdbcParameter("@kil", OdbcType.Int) { Value = insertKilled });
            cmd.Parameters.Add(new OdbcParameter("@m", OdbcType.Int) { Value = map });
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });
        }

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // ── 0x18：读侧（TOP 50，响应 sub = 0x17） ─────────────────────────────────

    private async Task ListRecordsAsync(byte[] b, ServerConnection connection, CancellationToken cancellationToken)
    {
        if (b.Length < 40) { _log.Warn($"[{Name}] too short: {b.Length}"); return; }
        int echo = BitConverter.ToInt32(b, 12);
        long characterIndex = BitConverter.ToInt64(b, 32);

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText =
                "SELECT TOP " + MaxRecords + " * FROM DeathRecords WHERE CharacterIndex=? ORDER BY Date DESC";
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = characterIndex });

            var rows = new List<DeathRecord>(MaxRecords);
            using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                int oKillerName = FindOrdinal(reader, "KillerName");
                int oKillerClass = FindOrdinal(reader, "KillerClass");
                int oLevel = FindOrdinal(reader, "cLevel");
                int oGuild = FindOrdinal(reader, "Guild");
                int oMurdered = FindOrdinal(reader, "Murdered");
                int oKilled = FindOrdinal(reader, "Killed");
                int oMap = FindOrdinal(reader, "Map");
                int oDate = FindOrdinal(reader, "Date");

                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    rows.Add(new DeathRecord(
                        KillerName: Text(reader, oKillerName),
                        KillerClass: Int(reader, oKillerClass),
                        CLevel: Int(reader, oLevel),
                        Guild: Text(reader, oGuild),
                        Murdered: Int(reader, oMurdered),
                        Killed: Int(reader, oKilled),
                        Map: Int(reader, oMap),
                        Date: DateText(reader, oDate)));
                    if (rows.Count >= MaxRecords) break;
                }
            }

            byte[] frame = BuildListFrame(echo, rows);
            // 原版响应的 code 字节是 0x17（请求是 0x18）——反汇编 [r15+6] = 0x00FD0017。
            await connection.SendFrameAsDevsAsync(frame, 0xFD, 0x17, cancellationToken).ConfigureAwait(false);
            _log.Info($"[{Name}] 0x18 list ci={characterIndex} rows={rows.Count}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }
    }

    /// <summary>
    /// 读侧回帧：<c>20B 头 + 60B × N</c>（供自检直接锚定）。
    /// 头一手：<c>[0]=0x38 [1..4]=总长 [5]=0xF9 [6]=0x17 [8]=0xFD [10..11]=原版未初始化(0)
    /// [12..15]=echo [16..19]=行数</c>。
    /// </summary>
    internal static byte[] BuildListFrame(int echo, IReadOnlyList<DeathRecord> records)
    {
        int count = Math.Min(MaxRecords, records.Count);
        byte[] frame = new byte[ListHeaderSize + RecordSize * count];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x17;
        frame[7] = 0x00;
        frame[8] = 0xFD;
        frame[9] = 0x00;
        // [10..11] 原版取自未初始化栈字（v31），本实现写 0。
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), echo);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16, 4), count);

        for (int i = 0; i < count; i++)
        {
            DeathRecord r = records[i];
            int o = ListHeaderSize + RecordSize * i;
            WriteName(frame, o, 11, r.KillerName);
            frame[o + 11] = (byte)r.KillerClass;
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o + 12, 4), r.CLevel);
            WriteName(frame, o + 16, 11, r.Guild);
            // [o+27] 原版 Destination_1[11] 无写者（未初始化）⇒ 本实现写 0。
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o + 28, 4), r.Murdered);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o + 32, 4), r.Killed);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o + 36, 4), r.Map);
            WriteName(frame, o + 40, 20, r.Date);
        }

        return frame;
    }

    /// <summary>读侧一条 60B 记录（列含义见类注释）。</summary>
    internal readonly record struct DeathRecord(
        string KillerName, int KillerClass, int CLevel, string Guild,
        int Murdered, int Killed, int Map, string Date);

    // ── 列读取：原版「列缺失 ⇒ -1 / 列存在但 NULL ⇒ atoi("")=0」 ─────────────

    private static int FindOrdinal(DbDataReader reader, string name)
    {
        for (int i = 0; i < reader.FieldCount; i++)
        {
            if (string.Equals(reader.GetName(i), name, StringComparison.OrdinalIgnoreCase)) return i;
        }

        return -1;
    }

    private static int Int(DbDataReader reader, int ordinal)
    {
        if (ordinal < 0) return -1;
        if (reader.IsDBNull(ordinal)) return 0;
        object v = reader.GetValue(ordinal);
        if (v is string s) return int.TryParse(s, out int n) ? n : 0;
        try
        {
            return Convert.ToInt32(v);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;   // 原版 atoi：非整数列按 0，不因单列脏值丢整条读侧
        }
    }

    private static string Text(DbDataReader reader, int ordinal)
    {
        if (ordinal < 0 || reader.IsDBNull(ordinal)) return string.Empty;
        object v = reader.GetValue(ordinal);
        return v is byte[] bytes ? System.Text.Encoding.GetEncoding("GBK").GetString(bytes) : Convert.ToString(v) ?? string.Empty;   // P1-1: 名字列原字节
    }

    /// <summary>
    /// Date 列：原版 <c>strncpy_s(dest, 0x14, row, 0x13)</c> —— 取结果集字符串的前 19 字符。
    /// ODBC 对 datetime 的字符串形态是 <c>yyyy-MM-dd HH:mm:ss[.fff]</c>，故这里统一格式化为 19 字符；
    /// 若驱动已给字符串则按原版截 19。
    /// </summary>
    private static string DateText(DbDataReader reader, int ordinal)
    {
        if (ordinal < 0 || reader.IsDBNull(ordinal)) return string.Empty;
        object v = reader.GetValue(ordinal);
        string s = v switch
        {
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
            _ => Convert.ToString(v) ?? string.Empty,
        };
        return s.Length <= 19 ? s : s[..19];
    }

    internal static void WriteName(byte[] buf, int offset, int length, string value)
    {
        // P1-1：原版 strncpy 原字节 —— 中文按 GBK 落帧，不再 '?' 钳位。
        byte[] bytes = System.Text.Encoding.GetEncoding("GBK").GetBytes(value);
        int n = Math.Min(length, bytes.Length);
        bytes.AsSpan(0, n).CopyTo(buf.AsSpan(offset, n));
        if (n < length) buf.AsSpan(offset + n, length - n).Clear();   // strncpy_s：余量补 NUL
    }

    private static string ReadName(byte[] b, int offset, int length)
    {
        int end = offset;
        int limit = Math.Min(b.Length, offset + length);
        while (end < limit && b[end] != 0) end++;
        return System.Text.Encoding.GetEncoding("GBK").GetString(b, offset, end - offset);   // P1-1: killer/victim
    }
}
