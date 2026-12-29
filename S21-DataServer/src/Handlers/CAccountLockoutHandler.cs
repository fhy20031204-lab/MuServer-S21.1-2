using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// CAccountLockout (P0)。IDA 还原自原版 sub_1400296E0 分发器:
///   0xFD/0x10 -> sub_140008130  SELECT * FROM AccountLockout WHERE AccountIndex=%I64d
///   0xFD/0x11 -> sub_140008870  SELECT * FROM AccountLockout WHERE AccountIndex=%I64d
/// </summary>
internal sealed class CAccountLockoutHandler : IDataHandler
{
    private readonly byte _sub;
    public byte Head => 0xFD;
    public byte? SubHead => _sub;
    public string Name => "CAccountLockout(0xFD/" + _sub.ToString("X2") + ")";

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public CAccountLockoutHandler(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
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

        // 原版 sub_140008130/140008870 请求体偏移(a2):
        //   +10 Account(11B) +21 LastAddress(16B) +37 HWID(74B)
        //   +111 State +112 Trade +113 Inventory +114 Warehouse +115 PersonalShop
        //   +116 Buy +117 Sell +118 ChaosMix +119 CashShop +120 Chat +121 Post (各 1B)
        //   +128 AccountIndex(i64)   ← **写支（0x11）**
        // ★ 2026-10-25（P1-4/T2）：**⚠ 2026-10-25 订正 —— 读支不走 +128。**
        //   锚：sub_140008870（0x11 写）:13 `*(_QWORD *)(a2 + 128)`；sub_140008130（0x10 读）:59
        //   `v6 = *(_QWORD *)(a2 + 32)`。旧实现两条都按 +32 取，写支把请求 [32..39]
        //   （HuntingUserOpen 之类的业务字段）当成 AccountIndex ⇒ 更新/插入到错误账号。
        if (packet.Length < (SubWrite ? WriteRequestMinLength : ReadRequestMinLength))
        {
            _log.Warn($"[{Name}] packet too short: {packet.Length}");
            return;
        }
        byte[] sb = packet.ToArray();
        string account = SubWrite ? System.Text.Encoding.GetEncoding("GBK").GetString(sb, 10, 11).TrimEnd((char)0) : "";
        string lastAddress = SubWrite ? System.Text.Encoding.ASCII.GetString(sb, 21, 16).TrimEnd((char)0) : "";
        string hwid = SubWrite ? System.Text.Encoding.ASCII.GetString(sb, 37, 74).TrimEnd((char)0) : "";
        byte state = SubWrite ? sb[111] : (byte)0, trade = SubWrite ? sb[112] : (byte)0, inventory = SubWrite ? sb[113] : (byte)0, warehouse = SubWrite ? sb[114] : (byte)0, personalShop = SubWrite ? sb[115] : (byte)0;
        byte buy = SubWrite ? sb[116] : (byte)0, sell = SubWrite ? sb[117] : (byte)0, chaosMix = SubWrite ? sb[118] : (byte)0, cashShop = SubWrite ? sb[119] : (byte)0, chat = SubWrite ? sb[120] : (byte)0, post = SubWrite ? sb[121] : (byte)0;
        long accountIndex = BitConverter.ToInt64(sb, AccountIndexOffset(_sub));

        try
        {
            using var conn = _db.Create();
            using var cmd = (System.Data.Odbc.OdbcCommand)conn.CreateCommand();
            if (SubWrite)
            {
                cmd.CommandText =
                    "UPDATE AccountLockout SET LastAddress=?,HWID=?,State=?,Trade=?,Inventory=?,Warehouse=?,PersonalShop=?," +
                    "Buy=?,Sell=?,ChaosMix=?,CashShop=?,Chat=?,Post=? WHERE AccountIndex=?; " +
                    "IF @@ROWCOUNT=0 INSERT INTO AccountLockout (Account,LastAddress,HWID,State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post,AccountIndex) " +
                    "VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)";
                AddParams(cmd, account, lastAddress, hwid, state, trade, inventory, warehouse, personalShop, buy, sell, chaosMix, cashShop, chat, post, accountIndex);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] upsert Account={account} AccountIndex={accountIndex}");
            }
            else
            {
                // 原版 sub_140008130 读支（:59-95 + :286）：
                //   ① SELECT * FROM AccountLockout WHERE AccountIndex=%I64d（AccountIndex 取 a2+32）；
                //   ② SELECT 失败或无行 ⇒ INSERT 新鲜行（Account=a2+16、LastAddress=NULL、HWID='None'、
                //      十一开关 0、AccountIndex）并把行标志 v46 置 1；
                //   ③ 无论上面成败，函数尾部**无条件** send 28B 回请求方槽。
                // ★2026-10-25（P1-2 修复）：旧实现 ① catch 只 WARN 不回帧（⇒ 登录期 DB 抖动时 GS
                //   等锁表状态超时）且 ② 无行不建行（⇒ 后续写支依赖行存在时再走 INSERT 分支）。
                bool hasRow = false;
                var switches = new long[LockoutSwitchCount];
                for (int i = 0; i < switches.Length; i++) switches[i] = -1;   // 缺列 ⇒ atoi 取不到 ⇒ -1 ⇒ 落帧 0xFF
                try
                {
                    cmd.CommandText = "SELECT * FROM AccountLockout WHERE AccountIndex=?";
                    cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter("@a", System.Data.Odbc.OdbcType.BigInt) { Value = accountIndex });
                    using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                    {
                        hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                        if (hasRow)
                        {
                            for (int i = 0; i < switches.Length; i++)
                                switches[i] = CharacterCore.ColI64(reader, LockoutSwitchColumns[i], -1);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // 原版 :68 的 sub_140061E40 返回 0（SELECT 失败）与无行**同路** ⇒ 也走 INSERT（:73-91）。
                    _log.Warn($"[{Name}] select failed → 原版同路 INSERT（仍发 28B）: {ex.Message}");
                    hasRow = false;
                }

                if (!hasRow)
                {
                    // 原版 :73-94 的无行建行；Account 取 a2+16（11B）—— 与写支 0x11 的 a2+10 不同槽，逐字照抄。
                    string insertAccount = System.Text.Encoding.GetEncoding("GBK")
                        .GetString(sb, FreshInsertAccountOffset, FreshInsertAccountLength).TrimEnd((char)0);
                    await InsertFreshLockoutAsync(conn, insertAccount, accountIndex, cancellationToken).ConfigureAwait(false);
                }

                var resp = BuildReadFrame(sb, hasRow, switches);
                await connection.SendFrameAsDevsAsync(resp, 0xFD, _sub, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] query AccountIndex={accountIndex} hasRow={hasRow}");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");
            if (!SubWrite)
            {
                // 原版 :286 的 28B 在函数尾部无条件发送 —— 连接创建都失败的极端情况下也尽力补发一次
                // （hasRow=false 语义：[16]=1、[17..27]=0）。写支（0x11）不在此列。
                try
                {
                    var resp = BuildReadFrame(sb, false, null);
                    await connection.SendFrameAsDevsAsync(resp, 0xFD, _sub, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex2) when (ex2 is not OperationCanceledException)
                {
                    _log.Warn($"[{Name}] fallback 28B also failed: {ex2.Message}");
                }
            }
        }
    }

    /// <summary>
    /// 原版 <c>sub_140008130:73-94</c> 的无行建行：
    /// <c>INSERT INTO AccountLockout (Account,LastAddress,HWID,State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post,AccountIndex)
    /// VALUES (req[16..26], NULL, 'None', 0,0,0,0,0,0,0,0,0,0,0, AccountIndex)</c>。
    /// ⚠ Account 取 <c>a2+16</c>（11B）—— 与写支 0x11 的 <c>a2+10</c> **不同槽**（伪码 :77 vs sub_140008870:13），逐字照抄。
    /// INSERT 失败原版不处理（继续发 28B），本实现只记 WARN、不抛。
    /// </summary>
    private async Task InsertFreshLockoutAsync(System.Data.IDbConnection conn, string account,
                                               long accountIndex, CancellationToken ct)
    {
        try
        {
            using var cmd = (System.Data.Odbc.OdbcCommand)conn.CreateCommand();
            cmd.CommandText = FreshInsertSql;
            cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter("?", System.Data.Odbc.OdbcType.VarChar) { Value = account });
            cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter("?", System.Data.Odbc.OdbcType.BigInt) { Value = accountIndex });
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _log.Info($"[{Name}] no-row INSERT Account={account} AccountIndex={accountIndex}（原版 :73-94，回帧 [16]=1）");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[{Name}] fresh INSERT failed（原版不处理该错误，仍发 28B）: {ex.Message}");
        }
    }

    /// <summary>0x11 = 写支（upsert）；0x10 = 读支。</summary>
    private bool SubWrite => _sub == 0x11;

    /// <summary>
    /// 原版 <c>sub_140008130:73-91</c> 的无行建行 SQL（参数化等价：<c>LastAddress=NULL</c>、
    /// <c>HWID='None'</c> 字面、十一开关全 0、AccountIndex 为第二个 <c>?</c>）。
    /// 提成常量供 SelfTest.BatchT 断言形状（改回旧实现必 RED）。
    /// </summary>
    internal const string FreshInsertSql =
        "INSERT INTO AccountLockout (Account,LastAddress,HWID,State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post,AccountIndex) " +
        "VALUES (?,NULL,'None',0,0,0,0,0,0,0,0,0,0,0,?)";

    /// <summary>无行建行的 Account 请求内偏移与长度（原版 :77 = <c>a2+16</c>，11B）——
    /// 与写支 0x11 的 <c>a2+10</c> **不同槽**（伪码 :77 vs <c>sub_140008870</c>:13），逐字照抄。</summary>
    internal const int FreshInsertAccountOffset = 16;
    internal const int FreshInsertAccountLength = 11;

    /// <summary>回包 11 个开关列，顺序即原版 <c>v47..v57 @[17..27]</c> 的落点顺序。</summary>
    internal static readonly string[] LockoutSwitchColumns =
    {
        "State", "Trade", "Inventory", "Warehouse", "PersonalShop",
        "Buy", "Sell", "ChaosMix", "CashShop", "Chat", "Post",
    };

    internal const int LockoutSwitchCount = 11;

    /// <summary>
    /// AccountIndex 的请求内偏移。<b>两条支不同</b> ——
    /// 锚：<c>sub_140008130</c>（0xFD/0x10 读）:59 <c>v6 = *(_QWORD *)(a2 + 32)</c>；
    /// <c>sub_140008870</c>（0xFD/0x11 写）:13 <c>*(_QWORD *)(a2 + 128)</c>（并在 :47 用于 INSERT）。
    /// </summary>
    internal static int AccountIndexOffset(byte sub) => sub == 0x11 ? 128 : 32;

    /// <summary>0xFD/0x10 请求最小长度：读支要吃到 <c>req[32..39]</c> ⇒ 40。</summary>
    internal const int ReadRequestMinLength = 40;

    /// <summary>0xFD/0x11 请求最小长度：写支要吃到 <c>req[128..135]</c> ⇒ 136。</summary>
    internal const int WriteRequestMinLength = 136;

    /// <summary>
    /// 0xFD/0x10 回包 28B，按原版 <c>sub_140008130</c> 的栈布局逐字节复原：
    /// <code>
    /// n56@0=0x38 · n28@1=28 · v43@5=0xF9 · n16580624@6=0x00FD0010(⇒ [6]=0x10 sub, [8]=0xFD head)
    /// v45 @[12..15] = req[12..15]   (:66  v45 = *(_DWORD *)(a2 + 12))
    /// v46 @[16]     = 行标志 0=有行 / 1=无行或 SQL 失败  (:67 置 0；:94 无行支置 1)
    /// v47..v57 @[17..27] = State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post
    /// </code>
    /// 无行时 <c>v47..v57</c> 原版不赋值（栈垃圾）—— 按项目约定写 0（掩码），与 [10..11]/[23] 同处理。
    /// 缺列时原版 <c>atoi</c> 取不到 ⇒ -1 ⇒ 落帧 0xFF。
    /// ★2026-10-25（P1-2）：本帧**无条件发送**（原版 :286 在函数尾部）—— 调用方即使在 DB 异常
    /// 路径也要发（读支 fallback 与无行 INSERT 之后各一条发送点）。
    /// </summary>
    internal static byte[] BuildReadFrame(byte[] req, bool hasRow, long[]? switches)
    {
        const int len = 28;
        var resp = new byte[len];
        resp[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(resp.AsSpan(1, 4), len);
        resp[5] = 0xF9; resp[6] = 0x10; resp[8] = 0xFD;
        if (req.Length >= 16) Array.Copy(req, 12, resp, 12, 4);
        resp[16] = hasRow ? (byte)0 : (byte)1;
        if (hasRow && switches is not null)
        {
            for (int i = 0; i < LockoutSwitchCount && i < switches.Length; i++)
                resp[17 + i] = unchecked((byte)switches[i]);
        }
        return resp;
    }

    private static void AddParams(System.Data.Odbc.OdbcCommand cmd, string account, string lastAddress, string hwid,        byte state, byte trade, byte inventory, byte warehouse, byte personalShop,
        byte buy, byte sell, byte chaosMix, byte cashShop, byte chat, byte post, long accountIndex)
    {
        void Add(string n, object v, System.Data.Odbc.OdbcType t) => cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter(n, t) { Value = v });
        // UPDATE 子句顺序: LastAddress,HWID,State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post,AccountIndex
        Add("@uLastAddress", lastAddress, System.Data.Odbc.OdbcType.VarChar);
        Add("@uHWID", hwid, System.Data.Odbc.OdbcType.VarChar);
        foreach (var f in new byte[] { state, trade, inventory, warehouse, personalShop, buy, sell, chaosMix, cashShop, chat, post })
            Add("@u" + Guid.NewGuid().ToString("N").Substring(0, 8), f, System.Data.Odbc.OdbcType.TinyInt);
        Add("@uAccountIndex", accountIndex, System.Data.Odbc.OdbcType.BigInt);
        // INSERT 子句顺序: Account,LastAddress,HWID,State...,Post,AccountIndex
        Add("@iAccount", account, System.Data.Odbc.OdbcType.VarChar);
        Add("@iLastAddress", lastAddress, System.Data.Odbc.OdbcType.VarChar);
        Add("@iHWID", hwid, System.Data.Odbc.OdbcType.VarChar);
        foreach (var f in new byte[] { state, trade, inventory, warehouse, personalShop, buy, sell, chaosMix, cashShop, chat, post })
            Add("@i" + Guid.NewGuid().ToString("N").Substring(0, 8), f, System.Data.Odbc.OdbcType.TinyInt);
        Add("@iAccountIndex", accountIndex, System.Data.Odbc.OdbcType.BigInt);
    }
}
