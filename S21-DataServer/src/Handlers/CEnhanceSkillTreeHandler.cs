using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CEnhanceSkillTree（实装 2026-09-14，替换原 head 级占位）。
/// IDA 还原自主分发器 case 0x0D（按 pkt[6] 分支）:
///   0x0D/0x31 读 → sub_140042740: SELECT * FROM EnhanceSkillTree WHERE CharacterIndex=%I64d
///     回 688B（回包头常量 n852017=0x000D0031，Size=688）:
///       [10..22][24..42]=请求回显（[23] 栈残留不写） [43]=残留
///       [44..47]=EnhancePoint（列缺失→-1，NULL→0） [48..527]=hex解码(EnhanceSkill,480B)
///       [528..687]=hex解码(EnhanceSkillPassive,160B)；无行→EP=0、双 blob 全 0xFF（仍回包）
///   0x0D/0x60 写 → sub_140042A50: SELECT Name … 无行 INSERT / 有行 UPDATE，**无回包**
///     请求 688B: Name@23(null 结尾) EnhancePoint@36(u32) EnhanceSkill 480B@40
///               EnhanceSkillPassive 160B@520 CharacterIndex@680(i64)
///     blob 以 SQL_C_BINARY 绑 SQL_VARCHAR（服务端隐式转 hex 文本存储，读侧经解码器还原）
///   其它 sub（0x30 走 CMasterSkillTree 写、未知 sub）：原版静默 return 1，不注册，交 Census 兜底。
/// </summary>
internal sealed class CEnhanceSkillTreeHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0x0D;
    public byte? SubHead => _sub;
    public string Name => "CEnhanceSkillTree(0x0D/0x" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CEnhanceSkillTreeHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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
        byte[] req = packet.ToArray();

        if (_sub == 0x31)
            await HandleRead(req, connection, cancellationToken).ConfigureAwait(false);
        else // 0x60 写
            await HandleWrite(req, cancellationToken).ConfigureAwait(false);
    }

    // ---- 读（sub=0x31，回 688B；成功/无行都回包）----
    private async Task HandleRead(byte[] req, ServerConnection connection, CancellationToken ct)
    {
        if (req.Length < 56) { _log.Warn($"[{Name}] too short: {req.Length}"); return; }
        long characterIndex = BitConverter.ToInt64(req, 48);
        int enhancePoint = 0;
        var skill = new byte[480];
        var passive = new byte[160];
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM EnhanceSkillTree WHERE CharacterIndex=?";
            cmd.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
            using var r = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await r.ReadAsync(ct).ConfigureAwait(false))
            {
                // 原版无行路径: EP=0，双 blob memset 0xFF
                Array.Fill(skill, (byte)0xFF);
                Array.Fill(passive, (byte)0xFF);
            }
            else
            {
                enhancePoint = QueryManagerCodec.ColumnAsInt(r, "EnhancePoint");
                QueryManagerCodec.HexDecodeColumn(r, "EnhanceSkill", skill);           // 列缺失→全 0
                QueryManagerCodec.HexDecodeColumn(r, "EnhanceSkillPassive", passive);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            Array.Fill(skill, (byte)0xFF);
            Array.Fill(passive, (byte)0xFF);
        }

        var resp = new byte[688];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), 688);
        resp[5] = 0xF9;
        resp[6] = 0x31;     // n852017=0x000D0031 → [6]=sub [8]=head（硬编码常量，非回显请求 sub）
        resp[8] = 0x0D;
        QueryManagerCodec.Echo(req, resp, 10, 12);
        QueryManagerCodec.Echo(req, resp, 12, 23);
        QueryManagerCodec.Echo(req, resp, 24, 43);   // [24..42]；[23]/[43] 栈残留不写
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), enhancePoint);
        Buffer.BlockCopy(skill, 0, resp, 48, 480);
        Buffer.BlockCopy(passive, 0, resp, 528, 160);
        await connection.SendFrameAsDevsAsync(resp, 0x0D, 0x31, ct).ConfigureAwait(false);
        _log.Info($"[{Name}] read CharacterIndex={characterIndex} EP={enhancePoint}");
    }

    // ---- 写（sub=0x60，无回包）----
    private async Task HandleWrite(byte[] req, CancellationToken ct)
    {
        if (req.Length < 688) { _log.Warn($"[{Name}] write too short: {req.Length}"); return; }
        GbkInit.Ensure();
        string name = CharacterCore.ReadStr(req, 23, 13);
        int enhancePoint = BitConverter.ToInt32(req, 36);
        long characterIndex = BitConverter.ToInt64(req, 680);
        var skill = new byte[480];
        var passive = new byte[160];
        Buffer.BlockCopy(req, 40, skill, 0, 480);
        Buffer.BlockCopy(req, 520, passive, 0, 160);

        try
        {
            using var conn = _db.Create();
            bool exists;
            using (var chk = (OdbcCommand)conn.CreateCommand())
            {
                chk.CommandText = "SELECT Name FROM EnhanceSkillTree WHERE CharacterIndex=?";
                chk.Parameters.Add(new OdbcParameter("@c", OdbcType.BigInt) { Value = characterIndex });
                var v = await chk.ExecuteScalarAsync(ct).ConfigureAwait(false);
                exists = v is not null && v is not DBNull;
            }
            using var cmd = (OdbcCommand)conn.CreateCommand();
            if (exists)
            {
                cmd.CommandText = "UPDATE EnhanceSkillTree SET EnhancePoint=?,EnhanceSkill=?,EnhanceSkillPassive=? WHERE CharacterIndex=?";
                cmd.Parameters.Add(QueryManagerCodec.P("@p", OdbcType.Int, enhancePoint));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@s", 480, skill));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@p2", 160, passive));
                cmd.Parameters.Add(QueryManagerCodec.P("@c", OdbcType.BigInt, characterIndex));
            }
            else
            {
                cmd.CommandText = "INSERT INTO EnhanceSkillTree (Name,EnhancePoint,EnhanceSkill,EnhanceSkillPassive,CharacterIndex) VALUES (?,?,?,?,?)";
                cmd.Parameters.Add(QueryManagerCodec.P("@n", OdbcType.VarChar, name));
                cmd.Parameters.Add(QueryManagerCodec.P("@p", OdbcType.Int, enhancePoint));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@s", 480, skill));
                cmd.Parameters.Add(QueryManagerCodec.PBlob("@p2", 160, passive));
                cmd.Parameters.Add(QueryManagerCodec.P("@c", OdbcType.BigInt, characterIndex));
            }
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] write CharacterIndex={characterIndex} Name={name} EP={enhancePoint} exists={exists}");
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");   // 原版 DS_SQLExec 失败静默
        }
    }
}

/// <summary>
/// 复刻原版 QueryManager 的列读取原语（stricmp 列查找 + atoi/atoi64 + sub_1400621D0 hex 解码）。
/// 语义：列不存在 → -1（atoi 路径）/ 全 0（blob 路径）；列存在但 NULL → 0（atoi("")）。
/// </summary>
internal static class QueryManagerCodec
{
    public static OdbcParameter P(string n, OdbcType t, object v) => new(n, t) { Value = v };

    /// <summary>
    /// 二进制槽位绑定。目标列实测都是 varbinary（`EnhanceSkillTree.EnhanceSkill` varbinary(480)、
    /// `.EnhanceSkillPassive` varbinary(160)、`MasterSkillTree.MasterSkill` varbinary(360)），
    /// 原版按 <c>SQL_C_BINARY</c> + 显式长度绑定 ⇒ 内含 0x00 也原样入库。
    /// ⚠ 这里曾写 <c>OdbcType.VarChar</c> 并注释成「复刻 SQL_C_BINARY→SQL_VARCHAR」——那是把
    ///   ODBC 常量方向读反了：<c>System.Data.Odbc</c> 的 VarChar 对应 <c>SQL_C_CHAR</c>，
    ///   值只接受 string/char[]，交 byte[] 会在 ExecuteNonQuery 当场
    ///   <c>InvalidCastException: Unable to cast object of type 'System.Byte[]' to type 'System.Char[]'</c>
    ///   （2026-10-31 由 NativeAB 的 varbinary(32) 探针在真库上抓到，见 DS 总账 §三·一 D-5）。
    ///   后果不是「存错值」而是「这条写腿整体静默不执行」——异常被各 handler 的方法级 catch 收成 WARN。
    /// </summary>
    public static OdbcParameter PBlob(string n, int size, byte[] blob) => new(n, OdbcType.VarBinary, size) { Value = blob };

    public static int ColumnAsInt(OdbcDataReader r, string column)
    {
        int ord;
        try { ord = r.GetOrdinal(column); }
        catch { return -1; }                       // stricmp 找不到列名 → -1
        return r.IsDBNull(ord) ? 0 : Convert.ToInt32(r.GetValue(ord));
    }

    public static long ColumnAsInt64(OdbcDataReader r, string column)
    {
        int ord;
        try { ord = r.GetOrdinal(column); }
        catch { return -1; }                       // atoi64 列缺失 → -1
        return r.IsDBNull(ord) ? 0 : Convert.ToInt64(r.GetValue(ord));
    }

    /// <summary>
    /// 复刻 sub_1400621D0：输出先全 0，再对列文本按 hex 逐对解码——文本偶数下标=高 nibble、
    /// 奇数下标=低 nibble，直至 NUL/结尾/写满。列缺失或 NULL → 输出保持全 0。
    /// nibble 公式照抄原版（勿"修正"）：c&lt;'A' → c-'0'，否则 c-'7'；'a'-'f' 在原版同样产出
    /// 42..47 的"错值"，行为保持一致。b 按 signed char 语义参与比较。
    ///
    /// ⚠ 2026-10-31 真库订正（D-7）：原版读侧把列按 <c>SQL_C_CHAR</c> 取成 hex 文本再解码；
    ///   .NET ODBC 对 varbinary 列直接返回 <c>byte[]</c>（实测 EnhanceSkill/EnhanceSkillPassive/
    ///   MasterSkill/MonsterSoulMissionInfo 全是 <c>byte[]</c>）。旧实现只走 <c>ToString()</c>，
    ///   会把 <c>"System.Byte[]"</c> 当 hex 解成 6 字节垃圾后补 0 ⇒ 真库读帧整段坏。
    ///   口径：<b>byte[] → 原样拷贝</b>；字符串 → 保留 hex 解码回退（旧驱动/脚本夹具）。
    /// </summary>
    public static void HexDecodeColumn(OdbcDataReader r, string column, byte[] output)
    {
        object? value;
        try
        {
            int ord = r.GetOrdinal(column);
            if (r.IsDBNull(ord)) return;
            value = r.GetValue(ord);
        }
        catch { return; }                          // 列不存在 → memset 0 路径
        DecodeColumnValue(value, output);
    }

    /// <summary>列值解码的纯函数部分：byte[] 原样、字符串走 hex、NULL 不写（可被脚本夹具直接驱动）。</summary>
    public static void DecodeColumnValue(object? value, byte[] output)
    {
        if (value is null or DBNull) return;
        if (value is byte[] raw)
        {
            Buffer.BlockCopy(raw, 0, output, 0, Math.Min(raw.Length, output.Length));
            return;
        }

        string? text = value.ToString();
        if (string.IsNullOrEmpty(text)) return;

        int pos = 0;
        for (int k = 0; k < text.Length; k++)
        {
            int b = (sbyte)(byte)text[k];
            if (b == 0) break;                     // C 串 NUL 终止（.NET 串一般不含）
            int nib = b < 65 ? b - 48 : b - 55;    // signed char 比较，照抄
            if ((k & 1) == 0)
            {
                if (pos >= output.Length) break;   // 原版越界写落结构体 padding，此处收紧
                output[pos] = (byte)(nib * 16);
            }
            else
            {
                if (pos >= output.Length) break;
                output[pos] |= (byte)nib;
                pos++;
            }
        }
    }

    /// <summary>请求回显（绝对偏移）。</summary>
    public static void Echo(byte[] req, byte[] resp, int from, int toExcl)
        => Buffer.BlockCopy(req, from, resp, from, toExcl - from);
}
