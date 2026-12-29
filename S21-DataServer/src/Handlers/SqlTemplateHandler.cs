using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// SqlTemplateHandler —— 声明式 SQL 直通层（实装 2026-09-14，批量吃 A 档"常量 SQL + 包内偏移实参"项）。
/// 每项一条声明：(head, sub守卫?) + 可选探测语句 + 无行/有行分支语句，参数 = (类型, 包内偏移)。
/// 原版语义：case 体格式化 SQL → DS_SQLExec → 静默返回（本批 16 项全部不回包，LABEL_182/496 清理路径）。
/// 字符串参数 = NUL 结尾 GBK 串（等价原版 '%s' 对 C 串的读取）；数值参数按 LE 定宽读取。
/// 探测分支复刻 `if (!DS_SQLExec(probe) || SQLFetch==100) → 无行分支 else 有行分支`。
///
/// 参数类型 Str 用 ReadStr(req, off, 帧尾) —— 与原版 '%s' 一致（读到 NUL，包长即上界）。
/// 0xED 特例（2026-10-31 定案）：原版探针 SQL 写 `?`，但执行器 sub_140061E40 是 vsprintf 拼串
/// （_stdio_common_vsprintf_s），vararg 里的 v3+32 **不会被替换**；孤立执行时 ODBC 对未绑定 `?`
/// 报 07002（本机实测）⇒ 探针失败。同语句句柄上若先前有 SQLBindParameter（FUN_140008870/
/// FUN_1400144D0/FUN_1400239D0 共用连接槽 +24 的 handle，且 SQLFreeStmt(…,2)=SQL_UNBIND
/// 不解参数绑定），探针会复用残留参数 ⇒ 原版净行为依赖连接历史，不能确定性复刻。
/// 本实现按显式绑定 HardwareId 执行，属**接受差异**；0xED 当前无 GS 生产点。
/// </summary>
internal class SqlTemplateHandler : IDataHandler
{
    public enum PType { Str, U8, U16, I32, I64, Const, Blob, F64 }

    internal sealed class TParam
    {
        public required PType Type;
        public int Off;        // Str: 包内起始偏移；Blob: 起始偏移；Const: 恒值
        public int Len;        // Blob 字节数
    }

    internal sealed class TStmt
    {
        public required string Sql;
        public TParam[] Params = Array.Empty<TParam>();
    }

    private readonly byte _head;
    private readonly byte? _exactSub;   // 非空 = 精确 (head,sub) 注册（B 档漏 sub 用）
    private readonly byte? _guardSub;   // 非空时仅该 sub 生效（head 级注册，其余静默）
    private readonly TStmt[] _singles;  // 顺序执行的单语句（1..2 条）
    private readonly TStmt? _probe;
    private readonly TStmt? _onNoRow;
    private readonly TStmt? _onRow;
    private readonly string _label;

    private readonly ServerLog _log;
    private readonly IDbConnectionFactory _db;
    private readonly DataServerOptions _options;

    public byte Head => _head;
    public byte? SubHead => _exactSub;  // 精确 sub 注册（B 档）或 head 级（A 档）
    public string Name => _label;

    public SqlTemplateHandler(byte head, string label, TStmt single, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : this(head, null, label, single, null, null, null, null, log, db, options) { }

    public SqlTemplateHandler(byte head, string label, TStmt single, TStmt? single2, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : this(head, null, label, single, single2, null, null, null, log, db, options) { }

    public SqlTemplateHandler(byte head, byte? guardSub, string label,
        TStmt? single, TStmt? single2, TStmt? probe, TStmt? onNoRow, TStmt? onRow,
        ServerLog log, IDbConnectionFactory db, DataServerOptions options, byte? exactSub = null)
    {
        _head = head; _exactSub = exactSub; _guardSub = guardSub; _label = label;
        _singles = (single, single2) switch
        {
            (not null, not null) => new[] { single, single2 },
            (not null, null) => new[] { single },
            _ => Array.Empty<TStmt>(),
        };
        _probe = probe; _onNoRow = onNoRow; _onRow = onRow;
        _log = log; _db = db; _options = options;
    }

    public async Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        var obs = DataProtocol.Observe(packet.Span);
        _log.Info($"[{Name}] conn={connection.Id} sub=0x{obs.SubHead:X2} size={obs.Size}");
        if (_options.CaptureOnly) return;
        if (_guardSub.HasValue && obs.SubHead != _guardSub.Value) return;   // 原版其余 sub 静默 return 1
        if (_exactSub.HasValue && obs.SubHead != _exactSub.Value) return;   // 精确注册：dispatcher 保证命中，双保险

        byte[] req = packet.ToArray();
        GbkInit.Ensure();
        try
        {
            using var conn = _db.Create();
            if (_singles.Length > 0)
            {
                foreach (var s in _singles)
                    await ExecAsync(conn, s, req, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                bool exists;
                try
                {
                    using var probe = Build(_probe!, req, conn);
                    using DbDataReader r = await probe.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    exists = await r.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // 原版 `if (!DS_SQLExec(probe) || SQLFetch==100)`：探针执行失败与无行走同一分支。
                    _log.Warn($"[{Name}] probe failed → no-row branch: {ex.Message}");
                    exists = false;
                }
                var stmt = exists ? _onRow! : _onNoRow!;
                await ExecAsync(conn, stmt, req, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{Name}] exists={exists}");
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[{Name}] db error: {ex.Message}");   // 原版 DS_SQLExec 失败静默
        }
    }

    private static async Task ExecAsync(IDbConnection conn, TStmt s, byte[] req, CancellationToken ct)
    {
        using DbCommand cmd = Build(s, req, conn);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static DbCommand Build(TStmt s, byte[] req, IDbConnection conn)
    {
        DbCommand cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = s.Sql;
        foreach (var p in s.Params)
        {
            OdbcParameter? bound = Parameter(p, req);
            if (bound is not null) cmd.Parameters.Add(bound);
        }
        return cmd;
    }

    /// <summary>
    /// 单条声明参数 → OdbcParameter。<b>抽成独立函数只为可测</b>：本层原先把命令强转成
    /// <c>OdbcCommand</c>（<see cref="Build"/>），脚本化 IDbConnectionFactory 进不来 ⇒ 整层
    /// 没有任何自检覆盖，`PType.Blob` 的绑定型错值因此能在真库上静默毁掉整条写腿而不被
    /// `--self-test` 发现（2026-10-31 NativeAB f2-02 抓到，见总账 §三·一 D-5）。
    /// 2026-10-31 起 <see cref="Build"/> 改用 <c>DbCommand</c>（参数仍是 OdbcParameter），
    /// X36 钉绑定型、X37 用脚本库驱动整层钉「探针失败走无行分支」。
    /// </summary>
    internal static OdbcParameter? Parameter(TParam p, byte[] req)
    {
        switch (p.Type)
        {
            case PType.Str:
                return new OdbcParameter("@p", OdbcType.VarChar)
                { Value = CharacterCore.ReadStr(req, p.Off, req.Length - p.Off) };
            case PType.U8:
                return new OdbcParameter("@p", OdbcType.TinyInt) { Value = req[p.Off] };
            case PType.U16:
                return new OdbcParameter("@p", OdbcType.Int)
                { Value = BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(p.Off, 2)) };
            case PType.I32:
                return new OdbcParameter("@p", OdbcType.Int) { Value = BitConverter.ToInt32(req, p.Off) };
            case PType.I64:
                return new OdbcParameter("@p", OdbcType.BigInt) { Value = BitConverter.ToInt64(req, p.Off) };
            case PType.Const:
                return new OdbcParameter("@p", OdbcType.Int) { Value = p.Off };
            case PType.F64:
                return new OdbcParameter("@p", OdbcType.Double) { Value = BitConverter.ToDouble(req, p.Off) };
            case PType.Blob:
                byte[] blob = new byte[p.Len];
                int n = Math.Min(p.Len, Math.Max(0, req.Length - p.Off));
                Buffer.BlockCopy(req, p.Off, blob, 0, n);
                // 二进制槽位必须按 SQL_C_BINARY 绑：本仓 B() 只用于 binary/varbinary 列
                // （SNSData.Data binary(256)、HelperData.Data binary(512)、ArtifactSystem.ItemInfo varbinary(25)）。
                // ⚠ 曾写 OdbcType.VarChar（注释称「复刻 SQL_C_BINARY→SQL_VARCHAR」）—— 方向读反：
                //   OdbcType.VarChar = SQL_C_CHAR，值只收 string/char[]，交 byte[] 会在 ExecuteNonQuery
                //   抛 InvalidCastException，被上层 catch 收成 WARN ⇒ 整条写腿在真库上静默不执行。
                //   同型缺陷与判据见 QueryManagerCodec.PBlob 的注释。
                return new OdbcParameter("@p", OdbcType.VarBinary, p.Len) { Value = blob };
            default:
                return null;
        }
    }
}

/// <summary>
/// 2026-09-14 批次：A 档 16 项声明（SQL 原文与偏移逐字取自主分发器 case 体，
/// 机读底稿 `.ida-mcp/_a_tier_cases.txt`，缺口重盘附录 A 为对照本）。全部不回包。
/// 未入批（需手工）：0x0B(校验+回包) 0x22/0x34(计数循环) 0x31(blob+MuHelper开关)
///   0x84/0x89(循环+20B回包) 0xEE(族分流+回包)；0xED 在批中（带 sub==2 守卫）。
/// </summary>
internal static class SqlTemplateRegistry
{
    private static SqlTemplateHandler.TParam P(SqlTemplateHandler.PType t, int off) => new() { Type = t, Off = off };
    private static SqlTemplateHandler.TParam C(int v) => new() { Type = SqlTemplateHandler.PType.Const, Off = v };
    private static SqlTemplateHandler.TParam B(int off, int len) => new() { Type = SqlTemplateHandler.PType.Blob, Off = off, Len = len };

    private static SqlTemplateHandler.TStmt S(string sql, params SqlTemplateHandler.TParam[] ps)
        => new() { Sql = sql, Params = ps };

    // ---- 单语句 10 项 ----
    internal static readonly SqlTemplateHandler.TStmt ResetInfo = S("EXEC WZ_SetResetInfo ?,?,?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 12), P(SqlTemplateHandler.PType.Str, 23),
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40),
        P(SqlTemplateHandler.PType.I32, 44), P(SqlTemplateHandler.PType.I32, 48));

    internal static readonly SqlTemplateHandler.TStmt MasterResetInfo = S("EXEC WZ_SetMasterResetInfo ?,?,?,?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 12), P(SqlTemplateHandler.PType.Str, 23),
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40),
        P(SqlTemplateHandler.PType.I32, 44), P(SqlTemplateHandler.PType.I32, 48),
        P(SqlTemplateHandler.PType.I32, 52));

    internal static readonly SqlTemplateHandler.TStmt EnhanceResetInfo = S("EXEC WZ_SetEnhanceResetInfo ?,?,?,?,?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 12), P(SqlTemplateHandler.PType.Str, 23),
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40),
        P(SqlTemplateHandler.PType.I32, 44), P(SqlTemplateHandler.PType.I32, 48),
        P(SqlTemplateHandler.PType.I32, 52), P(SqlTemplateHandler.PType.I32, 56));

    internal static readonly SqlTemplateHandler.TStmt ExtClass = S("UPDATE AccountCharacter SET ExtClass=? WHERE Id=?",
        P(SqlTemplateHandler.PType.U16, 24), P(SqlTemplateHandler.PType.Str, 12));

    internal static readonly SqlTemplateHandler.TStmt CWInfoSave = S("EXEC WZ_CW_InfoSave ?,?,?",
        P(SqlTemplateHandler.PType.U16, 10), P(SqlTemplateHandler.PType.I32, 12),
        P(SqlTemplateHandler.PType.I32, 16));

    internal static readonly SqlTemplateHandler.TStmt DungeonLeagueRanking = S(
        "INSERT INTO DungeonLeagueEventRanking (Rank,Score,Name1,Name2,Name3,Name4,Name5,Name6,Name7,PlayDate) VALUES (?,?,?,?,?,?,?,?,?,getdate())",
        P(SqlTemplateHandler.PType.I32, 12), P(SqlTemplateHandler.PType.I32, 96),
        P(SqlTemplateHandler.PType.Str, 16), P(SqlTemplateHandler.PType.Str, 27),
        P(SqlTemplateHandler.PType.Str, 38), P(SqlTemplateHandler.PType.Str, 49),
        P(SqlTemplateHandler.PType.Str, 60), P(SqlTemplateHandler.PType.Str, 71),
        P(SqlTemplateHandler.PType.Str, 82));

    internal static readonly SqlTemplateHandler.TStmt CustomMonsterReward = S("EXEC WZ_CustomMonsterReward ?,?,?,?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 12), P(SqlTemplateHandler.PType.Str, 23),
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40),
        P(SqlTemplateHandler.PType.I32, 44), P(SqlTemplateHandler.PType.I32, 48),
        P(SqlTemplateHandler.PType.I32, 52));

    internal static readonly SqlTemplateHandler.TStmt CustomArenaRanking = S("EXEC WZ_CustomArenaRanking ?,?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 12), P(SqlTemplateHandler.PType.Str, 23),
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40),
        P(SqlTemplateHandler.PType.I32, 44));

    internal static readonly SqlTemplateHandler.TStmt TotalPKCount = S("UPDATE Character SET TotalPKCount += ? WHERE Name =?",
        C(1), P(SqlTemplateHandler.PType.Str, 10));

    internal static readonly SqlTemplateHandler.TStmt RuudMoney = S("UPDATE Character SET RuudMoney=? WHERE Name=?",
        P(SqlTemplateHandler.PType.I32, 24), P(SqlTemplateHandler.PType.Str, 10));

    // ---- 探测双写 5 项 ----
    internal static readonly SqlTemplateHandler.TStmt RankingDuelProbe = S("SELECT Name FROM RankingDuel WHERE Name=?", P(SqlTemplateHandler.PType.Str, 23));
    internal static readonly SqlTemplateHandler.TStmt RankingDuelNoRow = S("INSERT INTO RankingDuel (Name,WinScore,LoseScore) VALUES (?,?,?)",
        P(SqlTemplateHandler.PType.Str, 23), P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40));
    internal static readonly SqlTemplateHandler.TStmt RankingDuelRow = S("UPDATE RankingDuel SET WinScore=WinScore+?,LoseScore=LoseScore+? WHERE Name=?",
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40), P(SqlTemplateHandler.PType.Str, 23));

    internal static readonly SqlTemplateHandler.TStmt RankingBCProbe = S("SELECT Name FROM RankingBloodCastle WHERE Name=?", P(SqlTemplateHandler.PType.Str, 23));
    internal static readonly SqlTemplateHandler.TStmt RankingBCNoRow = S("INSERT INTO RankingBloodCastle (Name,Score) VALUES (?,?)",
        P(SqlTemplateHandler.PType.Str, 23), P(SqlTemplateHandler.PType.I32, 36));
    internal static readonly SqlTemplateHandler.TStmt RankingBCRow = S("UPDATE RankingBloodCastle SET Score=Score+? WHERE Name=?",
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.Str, 23));

    internal static readonly SqlTemplateHandler.TStmt RankingCCProbe = S("SELECT Name FROM RankingChaosCastle WHERE Name=?", P(SqlTemplateHandler.PType.Str, 23));
    internal static readonly SqlTemplateHandler.TStmt RankingCCNoRow = S("INSERT INTO RankingChaosCastle (Name,Score) VALUES (?,?)",
        P(SqlTemplateHandler.PType.Str, 23), P(SqlTemplateHandler.PType.I32, 36));
    internal static readonly SqlTemplateHandler.TStmt RankingCCRow = S("UPDATE RankingChaosCastle SET Score=Score+? WHERE Name=?",
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.Str, 23));

    internal static readonly SqlTemplateHandler.TStmt RankingDSProbe = S("SELECT Name FROM RankingDevilSquare WHERE Name=?", P(SqlTemplateHandler.PType.Str, 23));
    internal static readonly SqlTemplateHandler.TStmt RankingDSNoRow = S("INSERT INTO RankingDevilSquare (Name,Score) VALUES (?,?)",
        P(SqlTemplateHandler.PType.Str, 23), P(SqlTemplateHandler.PType.I32, 36));
    internal static readonly SqlTemplateHandler.TStmt RankingDSRow = S("UPDATE RankingDevilSquare SET Score=Score+? WHERE Name=?",
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.Str, 23));

    internal static readonly SqlTemplateHandler.TStmt RankingITProbe = S("SELECT Name FROM RankingIllusionTemple WHERE Name=?", P(SqlTemplateHandler.PType.Str, 23));
    internal static readonly SqlTemplateHandler.TStmt RankingITNoRow = S("INSERT INTO RankingIllusionTemple (Name,Score) VALUES (?,?)",
        P(SqlTemplateHandler.PType.Str, 23), P(SqlTemplateHandler.PType.I32, 36));
    internal static readonly SqlTemplateHandler.TStmt RankingITRow = S("UPDATE RankingIllusionTemple SET Score=Score+? WHERE Name=?",
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.Str, 23));

    internal static readonly SqlTemplateHandler.TStmt SNSDataProbe = S("SELECT Name FROM SNSData WHERE Name=?", P(SqlTemplateHandler.PType.Str, 23));
    internal static readonly SqlTemplateHandler.TStmt SNSDataNoRow = S("INSERT INTO SNSData (Name,Data) VALUES (?,?)",
        P(SqlTemplateHandler.PType.Str, 23), B(34, 256));
    internal static readonly SqlTemplateHandler.TStmt SNSDataRow = S("UPDATE SNSData SET Data=? WHERE Name=?",
        B(34, 256), P(SqlTemplateHandler.PType.Str, 23));

    // ---- sub 守卫 1 项 ----
    // 0xED 原版仅 sub==2 处理；三参偏移已由分发器伪码钉死（_dispatcher_296e0.txt:5086-5115）：
    //   SELECT/INSERT/UPDATE 均读 [10]=Account、[21]=Name、[32]=HardwareId。
    // 探针的 `?` 见类头「0xED 特例」：原版依赖句柄残留绑定，本实现显式绑 HWID（接受差异）。
    internal static readonly SqlTemplateHandler.TStmt BanMacProbe = S("SELECT * FROM BanMacInfo WHERE HardwareId=?", P(SqlTemplateHandler.PType.Str, 32));
    internal static readonly SqlTemplateHandler.TStmt BanMacNoRow = S("INSERT INTO BanMacInfo (Account,Name,HardwareId) VALUES (?,?,?)",
        P(SqlTemplateHandler.PType.Str, 10), P(SqlTemplateHandler.PType.Str, 21), P(SqlTemplateHandler.PType.Str, 32));
    internal static readonly SqlTemplateHandler.TStmt BanMacRow = S("UPDATE BanMacInfo SET Account=?,Name=? WHERE HardwareId=?",
        P(SqlTemplateHandler.PType.Str, 10), P(SqlTemplateHandler.PType.Str, 21), P(SqlTemplateHandler.PType.Str, 32));

    // ---- B 档第一家族批（2026-09-14，精确 sub 注册）----
    internal static readonly SqlTemplateHandler.TStmt ThirdQuestSet = S("UPDATE Character SET ThirdQuest=? WHERE Name=?",
        P(SqlTemplateHandler.PType.I32, 24), P(SqlTemplateHandler.PType.Str, 12));

    internal static readonly SqlTemplateHandler.TStmt MonsterKillCount = S("EXEC WZ_MonsterKillCount ?,?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 10), P(SqlTemplateHandler.PType.Str, 21),
        P(SqlTemplateHandler.PType.U16, 54), P(SqlTemplateHandler.PType.Str, 32), P(SqlTemplateHandler.PType.U16, 52));

    internal static readonly SqlTemplateHandler.TStmt BombHuntSetDelete = S("EXEC WZ_BombHuntSetDelete ?,?",
        P(SqlTemplateHandler.PType.Str, 10), P(SqlTemplateHandler.PType.Str, 21));

    internal static readonly SqlTemplateHandler.TStmt BombHuntLogSetSave = S("EXEC WZ_BombHuntLogSetSave ?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 10), P(SqlTemplateHandler.PType.Str, 21),
        P(SqlTemplateHandler.PType.U16, 32), P(SqlTemplateHandler.PType.U8, 34));

    internal static readonly SqlTemplateHandler.TStmt MuRummyCardDelete = S("DELETE MuRummyCard WHERE Name=?",
        P(SqlTemplateHandler.PType.Str, 21));
    internal static readonly SqlTemplateHandler.TStmt MuRummyDataDelete = S("DELETE MuRummyData WHERE Name=?",
        P(SqlTemplateHandler.PType.Str, 21));

    internal static readonly SqlTemplateHandler.TStmt HelperDataProbe = S("SELECT Name FROM HelperData WHERE CharacterIndex=?",
        P(SqlTemplateHandler.PType.I64, 552));
    internal static readonly SqlTemplateHandler.TStmt HelperDataNoRow = S("INSERT INTO HelperData (Name,Data,CharacterIndex) VALUES (?,?,?)",
        P(SqlTemplateHandler.PType.Str, 23), B(34, 512), P(SqlTemplateHandler.PType.I64, 552));
    internal static readonly SqlTemplateHandler.TStmt HelperDataRow = S("UPDATE HelperData SET Data=? WHERE CharacterIndex=?",
        B(34, 512), P(SqlTemplateHandler.PType.I64, 552));

    internal static readonly SqlTemplateHandler.TStmt MuunPeriodDelete = S("DELETE FROM MuunPeriodItem WHERE ItemSerial=?",
        P(SqlTemplateHandler.PType.I32, 24));

    internal static readonly SqlTemplateHandler.TStmt ArtifactDelete2 = S("DELETE FROM ArtifactSystem WHERE Slot=? AND GroupIndex=? AND CharacterIndex=?",
        P(SqlTemplateHandler.PType.I32, 52), P(SqlTemplateHandler.PType.I32, 48), P(SqlTemplateHandler.PType.I64, 40));
    internal static readonly SqlTemplateHandler.TStmt ArtifactInsert = S(
        "INSERT INTO ArtifactSystem (Account,Name,GroupIndex,Slot,ArtifactLevel,ArtifactColor,ItemInfo,CharacterIndex) VALUES (?,?,?,?,?,?,?,?)",
        P(SqlTemplateHandler.PType.Str, 12), P(SqlTemplateHandler.PType.Str, 23),
        P(SqlTemplateHandler.PType.U8, 48), P(SqlTemplateHandler.PType.U8, 49),
        P(SqlTemplateHandler.PType.U8, 50), P(SqlTemplateHandler.PType.U8, 51),
        B(52, 25), P(SqlTemplateHandler.PType.I64, 40));
    internal static readonly SqlTemplateHandler.TStmt ArtifactSlotMove = S(
        "UPDATE ArtifactSystem SET Slot=? WHERE Slot=? AND GroupIndex=? AND CharacterIndex=?",
        P(SqlTemplateHandler.PType.I32, 52), P(SqlTemplateHandler.PType.I32, 56),
        P(SqlTemplateHandler.PType.I32, 48), P(SqlTemplateHandler.PType.I64, 40));

    internal static readonly SqlTemplateHandler.TStmt WingCoreDelete = S("DELETE FROM WingCoreItem WHERE coreSerial=?",
        P(SqlTemplateHandler.PType.I64, 40));   // 原版 strcpy 动态组 SQL（gap 工具漏判实锤），参数 i64@40 按编码 0x1FFFBFFE7 推定

    internal static readonly SqlTemplateHandler.TStmt LabyrinthClearLog = S("EXEC WZ_LabyrinthClearLogSetSave ?,?,?,?",
        P(SqlTemplateHandler.PType.Str, 10), P(SqlTemplateHandler.PType.Str, 21),
        P(SqlTemplateHandler.PType.I32, 36), P(SqlTemplateHandler.PType.I32, 40));

    internal static readonly SqlTemplateHandler.TStmt PeriodBuffInsert = S("EXEC WZ_PeriodBuffInsert ?, ?, ?, ?",
        P(SqlTemplateHandler.PType.Str, 12), P(SqlTemplateHandler.PType.U16, 24),
        P(SqlTemplateHandler.PType.I32, 28), P(SqlTemplateHandler.PType.I32, 32));
    // 原版字面量同样不带 EXEC（_dispatcher_296e0.txt:1170/:4879），单语句批可跑；
    // 补 EXEC 是对「驱动改预处理/多语句」的加固，语义不变。
    internal static readonly SqlTemplateHandler.TStmt PeriodBuffDelete = S("EXEC WZ_PeriodBuffDelete ?, ?",
        P(SqlTemplateHandler.PType.Str, 14), P(SqlTemplateHandler.PType.U16, 12));
}

/// <summary>
/// B 档精确 (head,sub) 注册变体（2026-09-14）：head 已被其它 handler 占用时，
/// 漏 sub 项按精确键注册（dispatcher 精确键优先）。gap_reconcile 按 CTOR_HEAD_SUB 识别。
/// </summary>
internal sealed class SqlSubTemplateHandler : SqlTemplateHandler
{
    public SqlSubTemplateHandler(byte head, byte sub, string label, SqlTemplateHandler.TStmt single, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(head, null, label, single, null, null, null, null, log, db, options, exactSub: sub) { }

    public SqlSubTemplateHandler(byte head, byte sub, string label, SqlTemplateHandler.TStmt? probe, SqlTemplateHandler.TStmt? onNoRow, SqlTemplateHandler.TStmt? onRow, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(head, null, label, null, null, probe, onNoRow, onRow, log, db, options, exactSub: sub) { }

    public SqlSubTemplateHandler(byte head, byte sub, string label, SqlTemplateHandler.TStmt single, SqlTemplateHandler.TStmt? single2, ServerLog log, IDbConnectionFactory db, DataServerOptions options)
        : base(head, null, label, single, single2, null, null, null, log, db, options, exactSub: sub) { }
}
