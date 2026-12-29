using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 0x0F/0x03 —— 改名 + 扣除 WCoinP/WCoinC（sub_14001CA50，56B）。
///
/// 原版流程：
///   SELECT WCoinP,WCoinC FROM CashShopData WHERE AccountID='req[12]'
///     无行/SQL失败                                  → status[54] = 3
///     有行 → 若 WCoinP &lt; req[56] 或 WCoinC &lt; req[60]  → status[54] = 3（余额不足，不写库）
///            否则 EXEC WZ_RenameCharacter 'req[12]','req[32]','req[43]'
///                 失败/无行                            → status[54] = 2
///                 成功 → status[54] = 该结果集**第一列**的值（QueryResult）
///                        若为 1 → 结束；否则 UPDATE CashShopData SET WCoinP=WCoinP-req[56],
///                        WCoinC=WCoinC-req[60] WHERE AccountID=req[12]
///
/// 回包 56B：**[10..22] 与 [24..53] 均为请求回显**（原版由 4 组重叠拷贝拼成），[54] = status，
///         本帧没有 [12..15] result 字段。[23] 与 [55] 原版**一字节不写**（栈填充）⇒ 保持 0 并出窗；
///         2026-11-01 的「25 张帧恒 0xFF ⇒ 复现」已于 2026-11-04 被同轮 `0f-03-short-p` 给 `00` 反证
///         （判据、结构偏移与同族 0F/04、0x11 的一致处置见 <see cref="BuildResponse"/> 的注释）。
/// </summary>
internal sealed class CRenameCharacterPointsHandler : IDataHandler
{
    private const int FrameSize = 56;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CRenameCharacterPointsHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0F;
    public byte? SubHead => 0x03;
    public string Name => "CRenameCharacterPoints(0x0F/03)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 64)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 64)");
            return;
        }

        string account = Family0F.ReadCString(req, 12);
        string oldName = Family0F.ReadCString(req, 32);
        string newName = Family0F.ReadCString(req, 43);
        int decP = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(56, 4));
        int decC = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(60, 4));
        int status = 3;

        try
        {
            using var conn = _db.Create();
            int coinP, coinC;
            bool hasRow;
            using (var q = (OdbcCommand)conn.CreateCommand())
            {
                q.CommandText = "SELECT WCoinP,WCoinC FROM CashShopData WHERE AccountID=?";
                q.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                using var reader = await q.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                coinP = hasRow ? Family0F.Col(reader, "WCoinP") : -1;
                coinC = hasRow ? Family0F.Col(reader, "WCoinC") : -1;
            }

            if (!CanDeduct(hasRow, coinP, coinC, decP, decC))
            {
                status = 3;
            }
            else
            {
                int renameResult;
                bool renameOk;
                using (var r = (OdbcCommand)conn.CreateCommand())
                {
                    r.CommandText = "{ CALL WZ_RenameCharacter(?,?,?) }";
                    r.Parameters.Add(new OdbcParameter("@a", OdbcType.VarChar) { Value = account });
                    r.Parameters.Add(new OdbcParameter("@n1", OdbcType.VarChar) { Value = oldName });
                    r.Parameters.Add(new OdbcParameter("@n2", OdbcType.VarChar) { Value = newName });
                    using var reader = await r.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    renameOk = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                    renameResult = renameOk && reader.FieldCount > 0 && !reader.IsDBNull(0)
                        ? Convert.ToInt32(reader[0])
                        : -1;
                }

                if (!renameOk)
                {
                    status = 2;
                }
                else
                {
                    (status, bool deduct) = ResolveRenameOutcome(renameResult);
                    if (deduct)
                    {
                        using var u = (OdbcCommand)conn.CreateCommand();
                        u.CommandText = "UPDATE CashShopData SET WCoinP=?,WCoinC=? WHERE AccountID=?";
                        u.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = coinP - decP });
                        u.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = coinC - decC });
                        u.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                        await u.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        await connection.SendFrameAsDevsAsync(BuildResponse(req, status), 0x0F, 0x03, cancellationToken)
            .ConfigureAwait(false);
        _log.Info($"[{Name}] account={account} {oldName}->{newName} status={status}");
    }

    /// <summary>
    /// 0x0F/03 回帧（56B，**纯函数**）。一手伪码 <c>sub_14001CA50</c> 里这一帧完全由请求拼成：
    /// <c>[10..22]</c> 与 <c>[24..53]</c> 是 4 组重叠拷贝的净效果（<c>req+10/+12/+19/+24/+32/+39/+43/+50</c>），
    /// 状态落 <c>[54]</c>（<c>n3@[rbp-12h]</c>）——**整帧没有一字节写 <c>[23]</c> 或 <c>[55]</c>**
    /// （<c>[23]=rbp-31h</c> 落在 <c>v25[5]</c> 的跨度里但没有语句经手，<c>[55]=rbp-11h</c> 是 <c>n3</c> 之后的填充位）。
    /// ★ 这两位 2026-11-04 起**归零**：2026-11-01 的 25 张帧（5 进程 × 5 支）恒 <c>FF</c> 曾判它「稳定⇒复现」，
    /// 但 2026-11-04 原版进程在同一批用例上给 <c>00</c> ⇒ 跨进程不稳定，按本仓口径（稳定才复现、
    /// 不稳定归零 + 收窗）改判；NativeAB 侧 <c>0f-03-*</c> 五支已把这两位移出比较窗。
    /// ⚠ 同族的 <c>0x0F/04</c> 的 <c>[23]</c>/<c>[33..35]</c> 本轮仍实测 FF、未被反证 ⇒ **暂不动**，列为待复核。
    /// 另：同形状不套兄弟支 —— <c>0x0B</c> 改名帧的同两位 5 个独立进程实测就是 <c>00</c>。
    /// 本帧**没有**币数、没有 result dword —— 死件当年把它当「查两币」实现，往 <c>[10..17]</c> 写币，
    /// 是把另一条帧的形状套在了这条上。
    /// </summary>
    internal static byte[] BuildResponse(byte[] req, int status)
    {
        var resp = new byte[FrameSize];
        resp[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), FrameSize);
        resp[5] = 0xF9; resp[6] = 0x03; resp[8] = 0x0F;
        Array.Copy(req, 10, resp, 10, 13);   // [10..22] = req[10..22]
        // [23] 与 [55]：原版无写点 ⇒ 保持缓冲区 0。旧实现按 0xFF 复现是依据 2026-11-01 的
        // 25 张样本（5 进程 × 5 支恒 FF），但 2026-11-04 的原版进程在同一批用例上给的是 **0x00**
        // （`build/ds-native-ab/20261104-012312_18b687/0f-03-short-p/`）⇒ 属跨进程不稳定残值。
        // 按本仓自有口径（`Program.Cases.cs` 11-00/[45..47] 同条）：**稳定才复现，不稳定一律归零 + 收窗**。
        Array.Copy(req, 24, resp, 24, 30);   // [24..53] = req[24..53]
        resp[54] = (byte)status;
        return resp;
    }

    /// <summary>
    /// 改名 SP 返回码 → (回帧状态, 是否扣币)（纯函数，供台架断言）。
    /// <para>一手伪码 <c>sub_14001CA50</c>：结果集第一列 <c>atoi</c> 后 <c>n3 = 该值</c>，
    /// 但**只有 == 1 时跳过扣币**——所以返回 2 是「状态 2 且照样把两币扣掉」，
    /// 而「SP 调用失败/无行」那一条才是 <c>n3 = 2</c> 且**不扣币**。同码不同路，写反就少扣或多扣。</para>
    /// </summary>
    internal static (int Status, bool Deduct) ResolveRenameOutcome(int renameResult)
        => (renameResult, renameResult != 1);

    /// <summary>
    /// 0x0F/03 扣款前置判定（纯函数，供台架断言）。
    /// <para><b>原版语义</b>（<c>sub_14001CA50</c> :95）：<c>if (v13 &lt; *(_DWORD*)(a2+56) || v15 &lt; *(_DWORD*)(a2+60))
    /// goto LABEL_24;</c> —— 只比大小，无行时 <c>v13/v15</c> 取自 SELECT 失败支。</para>
    /// <para>★ 2026-10-25（P1-4/T5）：<b>⚠ 加固项，非原版语义。</b>原版没有 <c>&gt;= 0</c> 校验，
    /// 负数扣减额会让 <c>coin - dec</c> 反向加币（<c>WCoinP - (-100)</c> = <c>WCoinP + 100</c>）。
    /// 本实现显式拒绝负值，代价是这一处与原版存在可观测差异，登记在案。</para>
    /// </summary>
    internal static bool CanDeduct(bool hasRow, int coinP, int coinC, int decP, int decC)
        => hasRow && decP >= 0 && decC >= 0 && coinP >= decP && coinC >= decC;
}

/// <summary>
/// 0x0F/0x08 —— 大师技能树回档查询（sub_14005DE00，424B）。
///
/// ⚠ **回包头是 0xFD/0x33，不是请求的 0x0F/0x08** —— 实测确认（原版常量 n16580659 = 0xFD0033）。
///
/// SQL: SELECT * FROM MasterSkillTreeBack WHERE Name='req[32]'
/// 回包 424B：
///   [10..22] = req[10..22]（[23] 不写）
///   [24..31] = req[24..31]
///   [32..42] = req[32..42]（两次重叠拷贝的净效果，[43] 不写）
///   [44..47] = MasterLevel  (i32)   [48..51] = MasterPoint (i32)   [52..55] = 不写
///   [56..63] = MasterExperience (i64)
///   [64..423] = MasterSkill 解出的 360 字节二进制
///   无行 → 三个数值全 0，blob 全 0xFF；有行 → 数值取自列，blob = hex 解码（见 DecodeHex）
///
/// ⚠ MasterSkillTreeBack 表在本机 MuOnline 库里**不存在**（42S02），
///   所以"有行"路径无法实测；本实现按 sub_1400621D0 的 hex 解码语义写好，
///   但未经真库验证 —— 首次实况命中时应以原版回包为准复核。
/// </summary>
internal sealed class CMasterSkillTreeBackHandler : IDataHandler
{
    private const int FrameSize = 424;
    private const int BlobOffset = 64;
    private const int BlobSize = 360;   // 原版 memset 用 0x168

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMasterSkillTreeBackHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0F;
    public byte? SubHead => 0x08;
    public string Name => "CMasterSkillTreeBack(0x0F/08 → 应答 0xFD/33)";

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

        string charName = Family0F.ReadCString(req, 32);
        int masterLevel = 0, masterPoint = 0;
        long masterExp = 0;
        bool hasRow = false;
        byte[] blob = new byte[BlobSize];
        Array.Fill(blob, (byte)0xFF);   // 原版无行分支 memset(v31, 0xFF, 0x168)

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM MasterSkillTreeBack WHERE Name=?";
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = charName });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                hasRow = true;
                masterLevel = Family0F.Col(reader, "MasterLevel");
                masterPoint = Family0F.Col(reader, "MasterPoint");
                masterExp = Family0F.Col64(reader, "MasterExperience");
                Array.Clear(blob);
                string hex = Family0F.ColText(reader, "MasterSkill");
                DecodeHex(hex, blob);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] resp = new byte[FrameSize];
        Array.Copy(req, 10, resp, 10, 13);   // [10..22]
        resp[23] = 0;
        Array.Copy(req, 24, resp, 24, 8);    // [24..31]
        Array.Copy(req, 32, resp, 32, 11);   // [32..42]
        resp[43] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(44, 4), masterLevel);
        BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(48, 4), masterPoint);
        BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(56, 8), masterExp);
        blob.CopyTo(resp, BlobOffset);
        // 注意：应答头是 0xFD/0x33，不是请求的 0x0F/0x08（原版即如此，实测确认）
        await connection.SendFrameAsDevsAsync(resp, 0xFD, 0x33, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] name={charName} hasRow={hasRow} lvl={masterLevel} pt={masterPoint} exp={masterExp}");
    }

    /// <summary>sub_1400621D0 的语义：把 MasterSkill 列的 hex 串解码成字节（每 2 个字符 1 字节）。</summary>
    private static void DecodeHex(string hex, byte[] dest)
    {
        int w = 0;
        for (int i = 0; i + 1 < hex.Length && w < dest.Length; i += 2)
        {
            int hi = HexVal(hex[i]);
            int lo = HexVal(hex[i + 1]);
            if (hi < 0 || lo < 0)
            {
                break;
            }

            dest[w++] = (byte)(hi << 4 | lo);
        }
    }

    /// <summary>原版: c &lt; 'A' ? c-48 : c-55</summary>
    private static int HexVal(char c) => c < 'A' ? c - 48 : c - 55;
}

/// <summary>
/// 0x0F/0x11 —— 账号密码校验（sub_14001CD80，72B）。
///
/// SQL: SELECT memb__pwd FROM MEMB_INFO WHERE memb___id='req[14]'
///   无行 / SQL 失败 → status[10] = 1
///   有行 → 把 memb__pwd 前 9 字符拷进临时缓冲（NUL 结尾），与 req[51] 起的 C 串比较：
///          相同 → status[10] = 0；不同 → status[10] = 2
/// 实测：账号 1111 / 密码 1111（本包自带账号）→ [10]=0x00；不存在的账号 → [10]=0x01
///
/// 回包 72B：[10]=status，[11] 不写，[12..26]=req[10..24]，[27..31] 不写，
///           [32..50]=req[32..50]，[51..71] 不写。
/// </summary>
internal sealed class CMembPwdCheckHandler : IDataHandler
{
    private const int FrameSize = 72;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CMembPwdCheckHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0F;
    public byte? SubHead => 0x11;
    public string Name => "CMembPwdCheck(0x0F/11)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 55)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 55)");
            return;
        }

        string account = Family0F.ReadCString(req, 14);
        string given = Family0F.ReadCString(req, 51);
        int status = 1;

        try
        {
            using var conn = _db.Create();
            using var cmd = (OdbcCommand)conn.CreateCommand();
            cmd.CommandText = "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=?";
            cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // 原版 strncpy_s(buf, 10, col, 9) → 最多 9 字符 + NUL
                string stored = Family0F.ColText(reader, "memb__pwd");
                if (stored.Length > 9)
                {
                    stored = stored.Substring(0, 9);
                }

                status = string.Equals(stored, given, StringComparison.Ordinal) ? 0 : 2;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] resp = new byte[FrameSize];
        resp[10] = (byte)status;
        Array.Copy(req, 10, resp, 12, 15);   // [12..26] = req[10..24]
        Array.Copy(req, 32, resp, 32, 19);   // [32..50] = req[32..50]
        await connection.SendFrameAsDevsAsync(resp, 0x0F, 0x11, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] account={account} status={status}");
    }
}

/// <summary>
/// 0x0F/0x13 —— GoblinPoint + WCoinP + WCoinC 三币种扣款（sub_14001C720，40B）。
///
/// ⚠ **回包 sub 是 0x12，不是请求的 0x13**（原版常量 n983058 = 0x000F0012），实测确认。
///
/// SQL: SELECT GoblinPoint, WCoinP,WCoinC FROM CashShopData WHERE AccountID='req[12]'
///   无行 / SQL 失败                                   → status[32] = 3
///   有行 → 任一余额 &lt; 请求扣减额（req[32]/req[36]/req[40]） → status[32] = 3（不写库）
///          否则 UPDATE CashShopData SET GoblinPoint=g-a, WCoinP=p-b, WCoinC=c-c ...
///               → status[32] = 1
/// 回包 40B：[10..22]=req[10..22]（[23] 不写）、[24..31]=req[24..31]、[32]=status。
/// </summary>
internal sealed class CCashShopMultiPointHandler : IDataHandler
{
    private const int FrameSize = 40;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CCashShopMultiPointHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
    {
        _log = log;
        _db = db;
        _options = options;
    }

    public byte Head => 0x0F;
    public byte? SubHead => 0x13;
    public string Name => "CCashShopMultiPoint(0x0F/13 → 应答 0x0F/12)";

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} size={obs.Size}");
        if (_options.CaptureOnly) return;

        byte[] req = packet.ToArray();
        if (req.Length < 44)
        {
            _log.Warn($"[{Name}] too short ({req.Length} < 44)");
            return;
        }

        string account = Family0F.ReadCString(req, 12);
        int decG = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4));
        int decP = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(36, 4));
        int decC = BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(40, 4));
        int status = 3;

        try
        {
            using var conn = _db.Create();
            int goblin, coinP, coinC;
            bool hasRow;
            using (var q = (OdbcCommand)conn.CreateCommand())
            {
                q.CommandText = "SELECT GoblinPoint, WCoinP,WCoinC FROM CashShopData WHERE AccountID=?";
                q.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                using var reader = await q.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                goblin = hasRow ? Family0F.Col(reader, "GoblinPoint") : -1;
                coinP = hasRow ? Family0F.Col(reader, "WCoinP") : -1;
                coinC = hasRow ? Family0F.Col(reader, "WCoinC") : -1;
            }

            if (CanDeduct(hasRow, goblin, coinP, coinC, decG, decP, decC))
            {
                using var u = (OdbcCommand)conn.CreateCommand();
                u.CommandText = "UPDATE CashShopData SET GoblinPoint=?, WCoinP=?,WCoinC=? WHERE AccountID=?";
                u.Parameters.Add(new OdbcParameter("@g", OdbcType.Int) { Value = goblin - decG });
                u.Parameters.Add(new OdbcParameter("@p", OdbcType.Int) { Value = coinP - decP });
                u.Parameters.Add(new OdbcParameter("@c", OdbcType.Int) { Value = coinC - decC });
                u.Parameters.Add(new OdbcParameter("@id", OdbcType.VarChar) { Value = account });
                await u.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                status = 1;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
        }

        byte[] resp = new byte[FrameSize];
        Array.Copy(req, 10, resp, 10, 13);   // [10..22]
        resp[23] = 0;
        Array.Copy(req, 24, resp, 24, 8);    // [24..31]
        resp[32] = (byte)status;
        await connection.SendFrameAsDevsAsync(resp, 0x0F, 0x12, cancellationToken).ConfigureAwait(false);
        _log.Info($"[{Name}] account={account} status={status}");
    }

    /// <summary>
    /// 0x0F/13 三币联合扣款判定（纯函数，供台架断言）。
    /// <para><b>原版语义</b>（<c>sub_14001C720</c> :110-118）：三段独立比较
    /// <c>goblin &lt; decG</c> / <c>coinP &lt; decP</c> / <c>coinC &lt; decC</c>，任一成立 ⇒ status=3。</para>
    /// <para>★ 2026-10-25（P1-4/T5）：<b>⚠ 加固项，非原版语义。</b>原版对三个<b>扣减额本身</b>不设下界，
    /// 送负数即反向加币。此处显式拒绝负值，登记为与原版的可观测差异。</para>
    /// <para>另注：账本 todo 里「补原版的 UPDATE 与 <c>CashShopDataLogSource</c> 写入」两条，
    /// 复核结论为 <b>已证不成立</b> —— UPDATE 本就在（原版 :120-126，本实现 :402 同款），
    /// 而 <c>CashShopDataLogSource</c> 在原版镜像里 <b>0 命中</b>（<c>pseudo_get.py --find</c> 无结果）。</para>
    /// </summary>
    internal static bool CanDeduct(bool hasRow, int goblin, int coinP, int coinC, int decG, int decP, int decC)
        => hasRow && decG >= 0 && decP >= 0 && decC >= 0
           && goblin >= decG && coinP >= decP && coinC >= decC;
}
