using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x80 攻城战写侧族 (实装 2026-09-12)。
///
/// 证据链（全部来自反编译原文 + 建库脚本，无推测项均标注）：
///   分发器 sub_1400296E0 case 0x80/XX → 各 case 函数（地址见下）
///   伪码：reverse-artifacts/analysis_outputs/ds_all_functions.c
///   存储过程：MuOnline Create Script.sql（WZ_CS_* 11 个）
///
/// 族内公共铁律（每个 case 都一致，已逐条核对）：
///   请求 [10..11] = MapSvrGroup(u16 LE)（个别 case 还从 [0x0c]/[0x10]/[0x14]… 取参数）
///   回包 [0]=0x38 [1..4]=整帧长(i32 LE) [5]=0xF9 [6]=sub [8]=0x80
///        [12..15]=result(i32) [16..17]=MapSvrGroup 回显，其后按各 case 回显请求字段
///   回包长度 = 反编译里 FUN_1400772f0(conn, &buf, N) 的 N，逐 case 抄录
///
/// result 语义（原版扫第一行结果的列名 "QueryResult"）：
///   默认族：SQL 打不开/无行 → 0；有行且有该列 → 列值；有行但无该列 → -1
///   0x05 例外：无行/失败 → 0；有行且列值 != 0 → 1；列值 == 0 → 0；无该列 → 1
/// </summary>
internal abstract class CSiegeWriteHandlerBase : IDataHandler
{
    protected readonly ServerLog _log;
    protected readonly IDbConnectionFactory _db;
    protected readonly DataServerOptions _options;

    protected CSiegeWriteHandlerBase(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    /// <summary>
    /// 整数列取值时把 `decimal`（SQL `money`/`decimal` 的 CLR 型）**向零截断**，不是四舍五入。
    /// ★ 2026-11-01 真库 A/B（`80-00-row`）判出的逐位可见偏移：库里 MONEY=123456.78 时原版发的是
    ///   123456，而 `Convert.ToInt64(123456.78m)` 给 123457（.NET 的 Convert 对 decimal 走四舍五入）。
    /// </summary>
    internal static long TruncateToInteger(object value, long fallback)
    {
        if (value is null or DBNull) return fallback;
        return value is decimal dec ? (long)System.Math.Truncate(dec) : Convert.ToInt64(value);
    }

    protected abstract byte SubCode { get; }

    /// <summary>原版回包整帧长度（含 10B DEVS 头），抄自 FUN_1400772f0 的 size 参数。</summary>
    protected abstract int FrameSize { get; }

    /// <summary>存储过程名（不带 dbo.）。</summary>
    protected abstract string ProcName { get; }

    protected virtual int MinRequestSize => 12;

    public byte Head => 0x80;
    public byte? SubHead => SubCode;
    public string Name => GetType().Name + $"(0x80/0x{SubCode:X2})";

    /// <summary>按存储过程形参顺序取参数；顺序已逐个对过建库脚本的 @ 声明。</summary>
    protected abstract object[] BuildArguments(byte[] req);

    /// <summary>
    /// 原版在打 SQL **之前**的拒收校验（如 0x10 WZ_CS_ReqRegGuildMark 的行会名字符黑名单）。
    /// 返回 false 表示原版会带着 result=0 直接回包、不碰数据库 —— 本实现照此跳过 DB 段。
    /// </summary>
    protected virtual bool TryAccept(byte[] req, out string reason)
    {
        reason = string.Empty;
        return true;
    }

    /// <summary>原版 0x80 写侧族行会名的起始偏移（各 case 都从 req+0x10 搬 8B + 补 0）。</summary>
    private const int SiegeGuildNameOffset = 0x10;

    /// <summary>原版 9 字节名字缓冲：8 字节实数据 + 第 9 字节写 0，故 strlen 最多 8。</summary>
    private const int SiegeGuildNameBytes = 8;

    /// <summary>
    /// 原版 0x80 攻城写侧族共用的行会名黑名单判定（FUN_140018700/189d0/18ba0/18d60/18f90/191c0 逐字同段）：
    /// <code>
    /// for (i = 0; i &lt; strlen(name); i++)
    ///     if (name[i] &lt; 0x28 &amp;&amp; ((0x8500000000 &gt;&gt; (name[i] &amp; 0x3f)) &amp; 1)) return 1;
    /// </code>
    /// 掩码 0x8500000000 置位 bit39/bit34/bit32 ⇒ 只拒 <b>0x27 单引号 / 0x22 双引号 / 0x20 空格</b>。
    /// 名字按 C 串处理：首个 NUL 截止；原版缓冲上限 8 字节，超出部分不参与判定。空名字合法（strlen=0）。
    /// </summary>
    protected internal static bool IsValidSiegeGuildName(ReadOnlySpan<byte> name) =>
        !TryFindBlacklistedNameByte(name, out _, out _);

    /// <summary>
    /// <see cref="IsValidSiegeGuildName(ReadOnlySpan{byte})"/> 的定位版：命中时回带下标与字节，供拒收日志逐 sub 对照。
    /// 名字切片上限 <see cref="SiegeGuildNameBytes"/>，遇到 NUL 即停（等价原版 strlen 先算长度再扫）。
    /// </summary>
    private static bool TryFindBlacklistedNameByte(ReadOnlySpan<byte> name, out int index, out byte badByte)
    {
        index = -1;
        badByte = 0;
        int limit = Math.Min(name.Length, SiegeGuildNameBytes);
        for (int i = 0; i < limit; i++)
        {
            byte c = name[i];
            if (c == 0)
            {
                break;                                  // strlen 在首个 NUL 处停止，之后的字节不判
            }

            if (c < 0x28 && ((0x8500000000UL >> (c & 0x3F)) & 1) != 0)
            {
                index = i;
                badByte = c;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 各 0x80 写侧 sub 在打 SQL 前共用的名字门（原版命中即 return 1 ⇒ 不触库、result=0）。
    /// 返回 false 后由基类 HandleAsync 走 SkipDatabaseException 既有路径（result=0 + WARN，不发明回帧）。
    /// <paramref name="fun"/> = 原版拒点所在辅助函数地址，写进 reason 便于逐 sub 对照审计。
    /// </summary>
    protected static bool TryAcceptSiegeGuildName(byte[] req, string fun, out string reason)
    {
        ReadOnlySpan<byte> name = req.Length > SiegeGuildNameOffset
            ? req.AsSpan(SiegeGuildNameOffset, Math.Min(SiegeGuildNameBytes, req.Length - SiegeGuildNameOffset))
            : ReadOnlySpan<byte>.Empty;                 // 短请求不越过 req.Length（原版越读我们不复制）

        if (!TryFindBlacklistedNameByte(name, out int index, out byte bad))
        {
            reason = string.Empty;
            return true;
        }

        reason = $"name byte 0x{bad:X2} at index {index} is blacklisted (原版 {fun} 0x8500000000 掩码 = 0x20/0x22/0x27)";
        return false;
    }

    /// <summary>回包 [20..] 起的请求字段回显（原版逐字段按绝对偏移搬运）。</summary>
    protected virtual void FillEcho(byte[] req, byte[] resp) { }

    protected virtual int ResolveResult(bool opened, bool rowPresent, bool columnPresent, int columnValue) =>
        !opened || !rowPresent ? 0 : columnPresent ? columnValue : -1;

    /// <summary>
    /// 有行时的额外列抓取（原版除 QueryResult 外还会读 TaxKind/TaxRate 之类的成果列）。
    /// 只在 reader 存活期间调用，派生类须在此把值拷进自己的字段。
    /// </summary>
    protected virtual void OnRow(IDataRecord reader) { }

    /// <summary>把 OnRow 抓到的额外列写进回包（原版各 case 的绝对偏移）。</summary>
    protected virtual void FillFromRow(byte[] resp) { }

    /// <summary>本帧的 SQL 是否执行成功（原版"是否越过 return 1"的边界）。</summary>
    protected bool LastSqlOk { get; private set; }

    /// <summary>本帧是否取到数据行。</summary>
    protected bool LastRowPresent { get; private set; }

    /// <summary>本帧的请求原样（供"无论有无行都要回显"的字段使用）。</summary>
    protected byte[] LastRequest { get; private set; } = Array.Empty<byte>();

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < MinRequestSize)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < {MinRequestSize})");
            return;
        }

        bool opened = false, rowPresent = false, columnPresent = false;
        int columnValue = 0;

        try
        {
            object[] args = BuildArguments(req);
            if (!TryAccept(req, out string rejectReason))
            {
                _log.Warn($"[{Name}] rejected pre-SQL: {rejectReason}");
                throw new SkipDatabaseException();   // 原版此路径不触库，直接回 result=0
            }

            using var conn = (DbConnection)_db.Create();
            using var cmd = (DbCommand)conn.CreateCommand();
            cmd.CommandText = "{ CALL " + ProcName + "(" + string.Join(",", args.Select(_ => "?")) + ") }";
            for (int i = 0; i < args.Length; i++)
            {
                cmd.Parameters.Add(SqlBind.Parameter("@p" + i, args[i]));
            }

            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            opened = true;   // 语义: SQL 真正执行成功并拿到结果集（供各 case 复刻原版分支用的边界）
            rowPresent = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (rowPresent)
            {
                try
                {
                    int ordinal = reader.GetOrdinal("QueryResult");
                    if (!reader.IsDBNull(ordinal))
                    {
                        columnValue = Convert.ToInt32(reader[ordinal]);
                    }
                    columnPresent = true;
                }
                catch (IndexOutOfRangeException)
                {
                    columnPresent = false; // 原版: 首行无 QueryResult 列 → iVar6 = -1
                }

                OnRow(reader);
            }
        }
        catch (SkipDatabaseException)
        {
            // 原版拒收路径：不打 SQL、不回错误日志
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            opened = false;   // 连接失败 / SQL 执行失败 / fetch 出错 —— 原版这三类都 return 1 → result 0
        }

        int result = ResolveResult(opened, rowPresent, columnPresent, columnValue);
        LastSqlOk = opened;
        LastRowPresent = rowPresent;
        LastRequest = req;

        byte[] resp = new byte[FrameSize];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), FrameSize);
        resp[5] = 0xF9;
        resp[6] = SubCode;
        resp[8] = 0x80;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(12, 4), result);
        BinaryPrimitives.WriteUInt16LittleEndian(resp.AsSpan(16, 2), ReadU16(req, 10));
        FillEcho(req, resp);
        FillFromRow(resp);
        await connection.SendFrameAsDevsAsync(resp, 0x80, SubCode, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] result={result} opened={opened} row={rowPresent} queryResultCol={columnPresent}");
    }

    /// <summary>TryAccept 拒收时用于跳过 DB 段的内部信号，不对外抛出语义。</summary>
    private sealed class SkipDatabaseException : Exception
    {
    }

    protected static ushort ReadU16(byte[] b, int off) => (ushort)(b[off] | (b[off + 1] << 8));
    protected static int ReadI32(byte[] b, int off) => off + 4 <= b.Length ? BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(off, 4)) : 0;
}
