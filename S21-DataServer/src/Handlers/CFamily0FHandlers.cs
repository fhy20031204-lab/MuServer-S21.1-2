using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x0F 家族公共工具。本家族的分发体内联在分发器里（IDA case 0xF，L1058-1183），
/// 具体逻辑在各自的 helper 函数里。
/// 请求里的账号/角色名是**以 NUL 结尾的 C 串**，起始偏移各不相同（见各 handler 注释）。
/// </summary>
internal static class Family0F
{
    /// <summary>从请求帧的 off 起读一个 NUL 结尾 C 串（GBK）。</summary>
    public static string ReadCString(byte[] req, int off)
    {
        if (off >= req.Length)
        {
            return string.Empty;
        }

        int end = Array.IndexOf(req, (byte)0, off);
        if (end < 0)
        {
            end = req.Length;
        }

        return Gbk(req, off, end - off);
    }

    /// <summary>按 GBK 编码成字节（无 NUL 终止）。</summary>
    public static byte[] GbkBytes(string s)
    {
        GbkInit.Ensure();
        return Encoding.GetEncoding("GBK").GetBytes(s ?? string.Empty);
    }

    /// <summary>按 GBK 解码 req[off..off+len)。</summary>
    public static string Gbk(byte[] req, int off, int len)
    {
        if (len <= 0 || off >= req.Length)
        {
            return string.Empty;
        }

        if (off + len > req.Length)
        {
            len = req.Length - off;
        }

        GbkInit.Ensure();
        return Encoding.GetEncoding("GBK").GetString(req, off, len);
    }

    /// <summary>
    /// 取整数列。**区分两种"没有值"**（原版靠 atoi 的语义自然区分）：
    ///   列不存在   → 原版扫描列名失败 → -1
    ///   列存在但 NULL → 原版把空串喂给 atoi → **0**
    /// 实测证据：WZ_GetResetInfo 对不存在的账号返回 4 列且**全 NULL**，
    /// 原版回包三个字段是 0（不是 -1）。
    /// </summary>
    /// <summary>64 位整数列（NULL 视作 0，原版 atoi64 对空串得 0）。</summary>
    public static long Col64(IDataRecord reader, string name, long missingColumnFallback = -1L)
    {
        try
        {
            int ordinal = reader.GetOrdinal(name);
            return reader.IsDBNull(ordinal) ? 0L : Convert.ToInt64(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return missingColumnFallback;
        }
    }

    /// <summary>浮点列（NULL → 0）。</summary>
    public static double ColDouble(IDataRecord reader, string name)
    {
        try
        {
            int ordinal = reader.GetOrdinal(name);
            return reader.IsDBNull(ordinal) ? 0d : Convert.ToDouble(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return 0d;
        }
    }

    /// <summary>按原版 strncpy_s 的语义把文本列写进帧的定长字段（不足补 0，超长截断）。</summary>
    public static void WriteFixed(IDataRecord reader, string name, byte[] dest, int off, int max)
    {
        string s = ColText(reader, name);
        GbkInit.Ensure();
        byte[] raw = Encoding.GetEncoding("GBK").GetBytes(s);
        int n = Math.Min(raw.Length, max);
        Array.Copy(raw, 0, dest, off, n);
        if (off + max < dest.Length)
        {
            dest[off + max] = 0;   // strncpy_s 的 NUL 终止
        }
    }

    /// <summary>文本列（NULL → 空串，与原版 strncpy_s 空串一致）。</summary>
    public static string ColText(IDataRecord reader, string name)
    {
        try
        {
            int ordinal = reader.GetOrdinal(name);
            return reader.IsDBNull(ordinal) ? string.Empty : Convert.ToString(reader[ordinal]) ?? string.Empty;
        }
        catch (IndexOutOfRangeException)
        {
            return string.Empty;
        }
    }

    public static int Col(IDataRecord reader, string name, int missingColumnFallback = -1)
    {
        try
        {
            int ordinal = reader.GetOrdinal(name);
            return reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader[ordinal]);
        }
        catch (IndexOutOfRangeException)
        {
            return missingColumnFallback;
        }
    }
}

/// <summary>
/// 0x0F/00 · 0x0F/01 · 0x0F/10 —— 重置信息查询三兄弟。
/// 证据：IDA sub_14001C000 / sub_14001C260 / sub_14001C4C0 三个函数**结构逐字相同**，
///       只有 帧头 sub、存储过程名、三个列名 不同（唯一差别是 n983040/n983041/n983056 常量）。
///
/// 请求：EXEC &lt;proc&gt; '&lt;req[12] 起 C 串&gt;','&lt;req[32] 起 C 串&gt;'
///   原版把 a2+12 / a2+32 直接当 C 串传给 SQL。
///
/// 回包 56B（原版末尾无条件 sub_1400772F0(..., 56)，**没有失败早退**）：
///   [10..22] = req[10..22]   ← 原版是 *(u64*)(a2+12) + *(u32*)(a2+19) 两次重叠拷贝的净效果
///   [23]     = 未写（原版从 a2 拷 12..19 / 19..22，跳过 23）
///   [24..42] = req[24..42]   ← 同样是两次重叠拷贝的净效果
///   [44..47] = ResetDay        （缺列 = -1）
///   [48..51] = ResetWek        （缺列 = -1）
///   [52..55] = ResetMon        （缺列 = -1）
///   本帧**没有 result 字段**，[12..15] 已被上面的回显覆盖。
/// </summary>
internal sealed class CResetInfoHandler : IDataHandler
{
    private const int FrameSize = 56;

    private readonly byte _sub;
    private readonly string _proc;
    private readonly string _dayCol;
    private readonly string _wekCol;
    private readonly string _monCol;
    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CResetInfoHandler(byte sub, string proc, string dayCol, string wekCol, string monCol,
        ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _sub = sub;
        _proc = proc;
        _dayCol = dayCol;
        _wekCol = wekCol;
        _monCol = monCol;
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0F;
    public byte? SubHead => _sub;
    public string Name => $"CResetInfo(0x0F/{_sub:X2} {_proc})";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 43)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 43)");
            return;
        }

        int day = -1, wek = -1, mon = -1;
        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "{ CALL " + _proc + "(?,?) }";
            cmd.Parameters.Add(new OdbcParameter("@account", OdbcType.VarChar) { Value = Family0F.ReadCString(req, 12) });
            cmd.Parameters.Add(new OdbcParameter("@name", OdbcType.VarChar) { Value = Family0F.ReadCString(req, 32) });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                day = Family0F.Col(reader, _dayCol);
                wek = Family0F.Col(reader, _wekCol);
                mon = Family0F.Col(reader, _monCol);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] resp = new byte[FrameSize];
        Array.Copy(req, 10, resp, 10, 13);   // [10..22]
        resp[23] = 0;                        // 原版不写这一格
        Array.Copy(req, 24, resp, 24, 19);   // [24..42]
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), day);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), wek);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(52, 4), mon);
        await connection.SendFrameAsDevsAsync(resp, 0x0F, _sub, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] day={day} wek={wek} mon={mon}");
    }
}

/// <summary>
/// 0x0F/04 CashShopData WCoinP 查询/扣款 —— IDA sub_14004F1A0（84 行，已全文解码）。
///
/// 原版流程：
///   SELECT * FROM CashShopData WHERE AccountID='&lt;req[12]&gt;'
///     无行 / SQL 失败        → status[32] = 1（不写库）
///     有行 → WCoinP = 列值（缺列 -1）；v12 = *(u32*)(req+44)
///            WCoinP &gt;= v12 → UPDATE CashShopData SET WCoinP=WCoinP-v12 WHERE AccountID=...（status 保持 0）
///            WCoinP &lt;  v12 → status[32] = 2（余额不足，不写库）
///
/// 回包 40B：
///   [10..11] = req[10..11]
///   [12..19] = req[12..19]、[19..22] = req[19..22]（两次重叠拷贝的净效果）
///   [23]     = 0（★ 栈填充，原版不写：2026-11-01 曾按 NativeAB <c>0f-04-*</c> 恒 FF 判成契约、硬写 0xFF；
///              2026-11-04 同一二进制的 <c>0f-04-norow</c> 给 00 ⇒ 跨轮不稳，回收为归零 + 出窗）
///   [24..31] = req[24..31]
///   [32]     = status（0 成功 / 1 无行或SQL失败 / 2 余额不足）
///   [33..35] = 0（★ 同上：local_58 只占 [32] 一字节，[33..35] 是它到 local_54([36]) 之间的填充；
///              「先落 dword -1 再覆盖低字节」是误读）
///   [36..39] = req[44..47]（请求里的扣款数额，原样回显）
/// 同样**没有 result 字段**，[12..15] 被回显覆盖。
/// </summary>
internal sealed class CCashShopPointHandler : IDataHandler
{
    private const int FrameSize = 40;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopPointHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0F;
    public byte? SubHead => 0x04;
    public string Name => "CCashShopPoint(0x0F/04)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 48)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 48)");
            return;
        }

        string account = Family0F.ReadCString(req, 12);
        int want = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4));
        int status = 0;

        try
        {
            using var conn = _db.Create();
            int coin;
            bool hasRow;
            using (var q = (OdbcCommand)conn.CreateCommand())
            {
                q.CommandText = "SELECT * FROM CashShopData WHERE AccountID=?";
                q.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                using var reader = await q.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                coin = hasRow ? Family0F.Col(reader, "WCoinP") : -1;
            }

            status = ResolveStatus(hasRow, coin, want);
            if (status == 0)
            {
                using var u = (OdbcCommand)conn.CreateCommand();
                u.CommandText = "UPDATE CashShopData SET WCoinP=? WHERE AccountID=?";
                u.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = ApplyDeduction(coin, want) });
                u.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                await u.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            status = 1;
        }

        byte[] resp = BuildResponse(req, status);
        await connection.SendFrameAsDevsAsync(resp, 0x0F, 0x04, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] account={account} want={want} status={status}");
    }

    /// <summary>
    /// 0x0F/04 回帧（40B，**纯函数**）。除 status 与请求回显外，<c>[23]</c> 与 <c>[33..35]</c>
    /// 是原版的**栈填充**，原版一个字节都不写 ⇒ 我方保持 0 并把它两移出比对窗口。
    /// 判据两层：
    /// ① 结构 —— 伪码 <c>FUN_14004f1a0</c> 的栈槽 <c>local_60</c> 起于 [24]、<c>local_54</c> 起于 [36]，
    ///    这两段既不被写也不被回显（请求里 [23]=0xF7 从未出现在回帧）；
    /// ② 实测 —— 同一二进制、同一 <c>0f-04-norow</c> 用例，2026-11-01/02 的 50+ 轮里 [23] 与 [33..35]
    ///    全是 0xFF，2026-11-04 的 120 例轮里 norow 独变 0x00（同轮 enough/short 仍 0xFF）。
    ///    跨轮取值不同 ⇒ 栈残渣，不是契约（总账「稳定 ⇒ 复刻 / 不稳定 ⇒ 归零并出窗」的第二节）。
    /// 2026-11-01 首跑三支同差 [23]（原版 FF / 在位实现 0）时误判成契约、硬写了 FF；本轮由 norow 反证回收。
    /// </summary>
    internal static byte[] BuildResponse(byte[] req, int status)
    {
        var resp = new byte[FrameSize];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), FrameSize);
        resp[5] = 0xF9; resp[6] = 0x04; resp[8] = 0x0F;
        Array.Copy(req, 10, resp, 10, 13);   // [10..22]（[23] 原版跳过，不回显）
        Array.Copy(req, 24, resp, 24, 8);    // [24..31]
        resp[32] = (byte)status;             // [33..35] 原版不写
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(36, 4),
            BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(44, 4)));
        return resp;
    }

    /// <summary>
    /// 原版 <c>FUN_14004F1A0</c> :50365-50376 的比较是 <b>uint</b>：
    /// <c>if (WCoinP &lt; (uint)req[44]) status=2</c>。负数 want 因此是 0xFFFFFFxx（恒不足），
    /// 旧实现用有符号比较会把 <c>coin - want</c> 写成 <c>coin + |want|</c>（反向发币）。
    /// </summary>
    internal static int ResolveStatus(bool hasRow, int coin, int want)
        => !hasRow ? 1 : (unchecked((uint)coin) < unchecked((uint)want) ? 2 : 0);

    /// <summary>原版同式 <c>uVar6 - uVar2</c> 的无符号减法。</summary>
    internal static int ApplyDeduction(int coin, int want)
        => unchecked((int)(unchecked((uint)coin) - unchecked((uint)want)));
}
