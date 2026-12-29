using System.Collections.Concurrent;
using System.Data;
using System.Data.Odbc;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;
using MuServer.Protocol;

namespace MuServer.DataServer;

/// <summary>
/// 一个已注册 GameServer 的登记项。
/// 三个数字字段与名字对应原版日志 <c>"ServerInfo (%s) (%d) (%d) (%d)"</c> 的四参族
/// （DEVS 帧 [14]=Name / [12]=Port / [64]=ServerCode / [66]=Extra，见 <see cref="Handlers.RegistrationHandler"/>）。
/// <para><c>Id</c> 仅 C1 兼容路径有值（C1 帧 [3]）；DEVS 帧无此字段，固定为 0。</para>
/// </summary>
internal sealed record GameServerEntry(int Slot, byte Id, ushort Port, string Name, ushort ServerCode, ushort Extra);

internal sealed class DataServerHost : IAsyncDisposable
{
    private readonly DataServerOptions _options;
    private readonly ServerLog _log;
    private readonly ConcurrentDictionary<int, GameServerEntry> _servers = new();
    private readonly ConcurrentDictionary<int, ServerConnection> _connections = new();

    /// <summary>
    /// 20 槽服务器注册表（原版 <c>sub_1400291A0</c>，2026-10-24 P1-5/P1-5b）：
    /// 上限 20、死槽 10s 可顶替、满槽拒连；定向转发（0xFD/20 按 ServerCode、0xFD/21 按槽号）的查找面。
    /// </summary>
    private readonly GameServerSlotTable _slots = new();

    /// <summary>
    /// 把一帧广播给**所有已连接连接**（对应原版 FUN_140042ed0 的"遍历 20 个服务器槽位"）。
    /// 用于 0xE0/0x00 服务器信息广播。
    /// </summary>
    internal async Task BroadcastFrameAsync(byte[] frame, CancellationToken cancellationToken)
    {
        int sent = 0, failed = 0;
        var ids = string.Join(",", _connections.Keys);
        _log.Info($"[Broadcast] 目标连接数={_connections.Count} ids=[{ids}] frameLen={frame.Length}");
        // 与 BroadcastDevsFrameAsync 同口径：只发给已注册（占槽）的 GS；未注册连接不得收业务帧。
        foreach (var kv in _servers)
        {
            if (!_connections.TryGetValue(kv.Key, out ServerConnection? conn))
            {
                continue;
            }
            try
            {
                // 注意：frame 是新分配的缓冲（头未生成），不能用 frame[6]/frame[8] 取 sub/head。
                // 实测真实流量（_cut_proxy.log 的 16 个 0xE0 帧）：帧头是 [6]=0x00 [7]=0x02 ——
                // 即 sub 位置为 0x00、0x02 落在 [7]。故 head/sub 传 (0xE0, 0x00)，tag7 传 0x02。
                await conn.SendFrameAsDevsAsync(frame, 0xE0, 0x00, cancellationToken, tag7: 0x02).ConfigureAwait(false);
                sent++;
                _log.Info($"[Broadcast] -> conn={kv.Key} OK");
            }
            catch (Exception ex)
            {
                failed++;
                _log.Warn($"[Broadcast] -> conn={kv.Key} FAILED: {ex.GetType().Name}: {ex.Message}");
            }
        }
        _log.Info($"[Broadcast] 0xE0/0x02 sent={sent} failed={failed}");
    }
    /// <summary>
    /// 把已组装好的帧以指定 (head,sub) 广播给**全部已注册（占槽）的 GameServer 连接**
    /// （对应原版 20 槽遍历：槽号&lt;20 且活跃 且连接非空）。2026-10-24 起由 <see cref="_slots"/>
    /// 驱动（原版 <c>sub_1400291A0</c> 的槽有效性判据），不再遍历连接字典。
    /// </summary>
    internal async Task BroadcastDevsFrameAsync(byte[] frame, byte head, byte sub, CancellationToken cancellationToken)
    {
        int sent = 0, failed = 0;
        foreach ((int slot, int connectionId) in _slots.ActiveSlots())
        {
            if (!_connections.TryGetValue(connectionId, out ServerConnection? conn))
            {
                continue;
            }

            try
            {
                await conn.SendFrameAsDevsAsync(frame, head, sub, cancellationToken).ConfigureAwait(false);
                sent++;
            }
            catch (Exception ex)
            {
                failed++;
                _log.Warn($"[Broadcast] slot={slot} conn={connectionId} FAILED: {ex.GetType().Name}: {ex.Message}");
            }
        }

        _log.Info($"[Broadcast] 0x{head:X2}/0x{sub:X2} len={frame.Length} slots={_slots.ActiveCount} sent={sent} failed={failed}");
    }

    /// <summary>
    /// 按 20 槽广播一帧，**<paramref name="tag7"/> 可指定**，并允许给「请求方槽」单独一份帧变体。
    ///
    /// <para><b>为什么要这一层</b>（2026-10-25，P1-1 收尾）：<see cref="BroadcastFrameAsync"/> 把
    /// <c>tag7</c> 硬编码成 <c>0x02</c>（那是 0xE0/op2 服务器信息广播的实测值），而 0xE0 公会族的
    /// 回包 <c>tag7 == pkt[7]</c>（建会 = <c>0x30</c>、删会 = <c>0x31</c> …）。用旧入口发公会帧会把
    /// <c>[7]</c> 冲成 <c>0x02</c>，GS 认不出应答 —— 故宁可新增入口，也不改旧行为。</para>
    /// <para><b>两份帧的原因</b>：原版建会成功支遍历 20 槽时逐槽把 <c>[11]</c> 改成 <c>槽 == 请求方</c>
    /// （<c>FUN_140043D90</c> 伪码 :132-151），所以请求方与其它槽的帧**只差 [11] 一个字节**。
    /// <paramref name="frameForRequester"/> 为 null 时全部槽共用 <paramref name="frameForOthers"/>。</para>
    /// </summary>
    internal async Task BroadcastDevsFrameTaggedAsync(byte[] frameForOthers, byte[]? frameForRequester,
        byte head, byte sub, byte tag7, int requesterConnectionId, CancellationToken cancellationToken)
    {
        int sent = 0, failed = 0;
        foreach ((int slot, int connectionId) in _slots.ActiveSlots())
        {
            if (!_connections.TryGetValue(connectionId, out ServerConnection? conn))
            {
                continue;
            }
            byte[] frame = frameForRequester is not null && connectionId == requesterConnectionId
                ? frameForRequester
                : frameForOthers;
            try
            {
                // frame 会被 SendFrameAsDevsAsync 就地重写帧头，两份变体各自独立缓冲（不共享引用）。
                await conn.SendFrameAsDevsAsync(frame, head, sub, cancellationToken, tag7: tag7).ConfigureAwait(false);
                sent++;
            }
            catch (Exception ex)
            {
                failed++;
                _log.Warn($"[Broadcast] slot={slot} conn={connectionId} FAILED: {ex.GetType().Name}: {ex.Message}");
            }
        }

        _log.Info($"[Broadcast] 0x{head:X2}/0x{sub:X2} tag7=0x{tag7:X2} len={frameForOthers.Length} " +
                  $"slots={_slots.ActiveCount} sent={sent} failed={failed}");
    }

    /// <summary>
    /// 按 ServerCode 定向发送（原版 <c>sub_1400458E0</c> 0xFD/20 的槽表匹配：遍历 20 槽找
    /// number == serverCode 的活跃槽，**只发一台**；找不到完全不发）。返回是否发出。
    /// </summary>
    internal async Task<bool> SendToServerCodeAsync(byte[] frame, byte head, byte sub, ushort serverCode, CancellationToken cancellationToken)
    {
        int? connectionId = _slots.FindConnectionByServerCode(serverCode);
        if (connectionId is null || !_connections.TryGetValue(connectionId.Value, out ServerConnection? conn))
        {
            return false;
        }
        try
        {
            await conn.SendFrameAsDevsAsync(frame, head, sub, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn($"[Relay] conn={connectionId} FAILED: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    // 0x17/33 falls back only when the target slot is absent. A failed send to
    // an existing target must propagate rather than masquerade as "not found".
    private async Task<bool> TryRelayToServerCodeAsync(byte[] frame, byte head, byte sub,
        ushort serverCode, CancellationToken cancellationToken)
    {
        int? target = _slots.FindConnectionByServerCode(serverCode);
        if (target is null || !_connections.TryGetValue(target.Value, out ServerConnection? connection))
            return false;
        await connection.SendFrameAsDevsAsync(frame, head, sub, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// 按槽位索引定向发送（原版 <c>sub_140045970</c> 0xFD/21：直接以 req[16..17] 为槽下标取连接）。
    /// 槽位无效/未占用 ⇒ 不发（返回 false）。
    /// </summary>
    /// <summary>连接 → ServerCode 反查（0x70 离线记录 [34..35] 用；未注册连接返回 null）。</summary>
    internal ushort? ServerCodeOf(int connectionId)
        => _servers.TryGetValue(connectionId, out var entry) ? entry.ServerCode : null;

    internal async Task<bool> SendToSlotAsync(byte[] frame, byte head, byte sub, ushort slot, CancellationToken cancellationToken)
    {
        int? connectionId = _slots.FindConnectionBySlot(slot);
        if (connectionId is null || !_connections.TryGetValue(connectionId.Value, out ServerConnection? conn))
        {
            return false;
        }
        try
        {
            await conn.SendFrameAsDevsAsync(frame, head, sub, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn($"[Relay] slot={slot} conn={connectionId} FAILED: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 按 MapSvrGroup 多播（原版 case 0x80/1C <c>GS_GDReqMapSvrMsgMultiCastIndex</c>，L4163-4173）：
    /// 遍历 20 槽，仅向「槽记录分组字段 == 请求方 req[10..11]」的 GS 发送；无匹配 ⇒ 一台都不发。
    /// ⚠ 归属假设（已在 CSiegeMulticastHandler 注释申报）：原版槽记录 +0x3C 的 u16 在注册帧里的
    /// 落位不可静态辨识（[64..65] ServerCode / [66..67] Extra 二选一），本实现按注册帧 Extra 字段
    /// 承接分组值；单 GS 部署（Extra=0 且 req[10..11]=0）行为与原版一致。
    /// </summary>
    internal async Task<int> BroadcastDevsFrameToGroupAsync(byte[] frame, byte head, byte sub, ushort group, CancellationToken cancellationToken)
    {
        int sent = 0, failed = 0;
        foreach (var kv in _servers)
        {
            if (kv.Value.Extra != group || !_connections.TryGetValue(kv.Key, out ServerConnection? conn))
            {
                continue;
            }
            try
            {
                await conn.SendFrameAsDevsAsync(frame, head, sub, cancellationToken).ConfigureAwait(false);
                sent++;
            }
            catch (Exception ex)
            {
                failed++;
                _log.Warn($"[GroupCast] group={group} conn={kv.Key} FAILED: {ex.GetType().Name}: {ex.Message}");
            }
        }
        _log.Info($"[GroupCast] 0x{head:X2}/0x{sub:X2} group={group} len={frame.Length} sent={sent} failed={failed}");
        return sent;
    }

    private readonly ConcurrentDictionary<int, Task> _connectionTasks = new();
    private readonly IpAllowList _ipAllowList;
    private readonly HeadCensus _census = new();
    private readonly HeadDispatcher _dispatcher;
    private readonly IDbConnectionFactory _dbFactory;
    /// <summary>
    /// 启动期 DB 探针结论（U 轮 2026-10-25，P0-2 可观测性）：<c>ok</c> / <c>failed</c> / <c>skipped</c>。
    /// <c>skipped</c> = <c>CaptureOnly=1</c>（NullDbConnectionFactory，不探）。写进启动日志与 status.json。
    /// </summary>
    private readonly string _dbProbe;
    private readonly FeatureRepositoryRegistry _features = new();
    private readonly ItemDropLimitTable _itemDropLimit;
    /// <summary>BattlePass 季表状态源（原版装载 <c>sub_1400106D0</c> + 调度 <c>sub_140010DB0</c> 的条目向量）。</summary>
    private readonly BattlePassSchedule _battlePassSchedule;
    /// <summary>
    /// 调度器运行时状态（原版 <c>a1+32</c> ID / <c>a1+72</c> 起 / <c>a1+112</c> 止）。
    /// 只由 <see cref="BattlePassLoopAsync"/> 读写；注册推送走 <see cref="BattlePassSchedule.Resolve"/>（粘性），
    /// 不读此字段 —— 两条链互不影响。
    /// </summary>
    private BattlePassState _battlePassState = BattlePassSchedule.IdleState;
    /// <summary>
    /// WM_TIMER(100) 五支的宿主。<b>在构造期建</b>而不是 RunAsync 局部：注册腿要在发 0xF2/0xF3 前
    /// await 它的首拍门（<see cref="WeeklyRollLoops.EnsureInitAsync"/>），空库首启才不会再回退兜底值。
    /// </summary>
    private readonly WeeklyRollLoops _weeklyRolls;
    /// <summary>原版 <c>a1+0x7C</c>「无激活季已广播」标志：事件 2 只发一次，开季时复位为 0。</summary>
    private bool _battlePassIdleBroadcastSent;
    /// <summary>公会内存表（原版 <c>CGuildManager</c>）：首请求懒装载，供 0xE0 的存在性/重复判断。</summary>
    private readonly GuildRegistry _guildRegistry = new();
    private readonly object _statusSync = new();
    private readonly object _lifecycleSync = new();
    private readonly CancellationTokenSource _shutdown = new();
    private TaskCompletionSource? _runCompletion;
    private bool _disposed;
    private TcpListener? _listener;
    private string? _statusPath;
    private int _nextConnectionId = -1;
    /// <summary>连接任务的单调 ID（与 <see cref="_nextConnectionId"/> 独立）。
    /// ⚠ 旧实现用 <c>_connectionTasks.Count</c> 当键 —— 任务结束后字典会留空洞，
    /// 数量再次相等时新任务会覆盖仍在运行的任务项，其续延回调还会删掉新任务的跟踪项（审查 P2）。</summary>
    private int _nextTaskId = -1;

    public DataServerHost(DataServerOptions options, ServerLog log, IDbConnectionFactory? dbFactory = null)
    {
        _options = options;
        _log = log;

        // IP 白名单（P1-3，2026-10-24）：UseControlIP 开启时装载失败 = 致命 —— 原版 FUN_140008ba0
        // 装载失败链 FUN_140066ca0 终止进程（"Subroutine does not return"，:68894-68899）；
        // 装载成功但空表 = 拒绝所有连接（原版查表不命中即拒，:28357）。旧实现「空表 ⇒ 全放行」
        // 是失败方向反转，已订正。格式按原版部署文件实证：首行计数、带引号 IP、"end" 结尾。
        if (options.UseControlIp)
        {
            _ipAllowList = IpAllowList.LoadOrThrow(
                Path.Combine(AppContext.BaseDirectory, options.AllowableIpListPath), log);
        }
        else
        {
            _ipAllowList = IpAllowList.Disabled();
        }

        _census = new HeadCensus();
        _dispatcher = new HeadDispatcher(log, _census);
        _dbFactory = options.CaptureOnly ? new NullDbConnectionFactory() : dbFactory ?? new SqlConnectionFactory(options);
        // 启动期 DB 探针（U 轮 2026-10-25，P0-2 可观测性）：CaptureOnly=0 时试连一次，立刻释放。
        // **非致命** —— 原版每条 SQL 都是自带连接的逐语句报错后继续跑（各 handler case 内
        // SQLExec 失败只打日志，进程不退出），探针失败也必须照跑；目的只是把"连接串/凭据配错"
        // 从"首个 GS 包才炸"提前成启动日志里的一行 dbProbe=failed。
        _dbProbe = ProbeDatabase(_dbFactory, options);

        // BattlePass 激活季状态源（原版 sub_140010DB0 等价物）：注册推送 0x90/0x02 的数据源。
        // 路径来自 ini 键 BattlePassPath（原版 :21317-21318；P2-10 修复，不再硬编码）。
        // 装载失败 = 致命（原版装载器 sub_1400106d0 失败链 "Error - %s file load failed!" :11757 终止）。
        string battlePassPath = ResolveBattlePassPath(options.BattlePassPath);
        _battlePassSchedule = new BattlePassSchedule(battlePassPath);
        if (_battlePassSchedule.LoadError is not null)
        {
            throw new InvalidOperationException(
                $"[BattlePass] {battlePassPath} load failed: {_battlePassSchedule.LoadError}" +
                "（原版装载失败即终止进程，sub_1400106d0 → FUN_140066ca0）");
        }
        _log.Info($"[BattlePass] schedule entries={_battlePassSchedule.EntryCount} " +
                  $"rootEnabled={_battlePassSchedule.RootEnabled} path={battlePassPath}");

        // ItemDropLimit（原版 sub_14004F680 装载 + sub_1400506C0 闸门）：路径来自 ini `ItemDropLimitPath`。
        // 装载失败 = 致命（P1-4，2026-10-24）：原版同链 FUN_140066ca0 终止；静默降级会让掉率闸门
        // 整个放行（旧实现的「启动成功但闸门失效」）。
        string dropLimitPath = ResolveDataPath(options.ItemDropLimitPath);
        _itemDropLimit = ItemDropLimitTable.Load(dropLimitPath);
        if (_itemDropLimit.LoadError is not null)
        {
            throw new InvalidOperationException(
                $"[ItemDropLimit] {dropLimitPath} load failed: {_itemDropLimit.LoadError}" +
                "（原版装载失败即终止进程；掉率闸门不得静默放行）");
        }
        _log.Info($"[ItemDropLimit] enabled={_itemDropLimit.Enabled} lists={_itemDropLimit.RuleCount} " +
                  $"entries={_itemDropLimit.EntryCount} path={dropLimitPath}");

        // WM_TIMER(100) 缺失五支（P0-1/P0-2/P1-5c + 日清/Labyrinth，2026-10-24）：
        // MSConverter/IGRenewal 周滚动 + 日清族 + Labyrinth 联赛 + CustomReward 日删。
        _weeklyRolls = new WeeklyRollLoops(_options, _dbFactory, _log,
            () => _battlePassState.Id, BroadcastDevsFrameAsync);

        // P0 skeleton: registration must stay; character/warehouse are census-only until Census phase2 validates live traffic
        _dispatcher.Register(new RegistrationHandler(_servers, _slots, _log, _dbFactory, _options,
            _battlePassSchedule, _weeklyRolls.EnsureInitAsync));
        // Native 296E0 shared SQL labels and non-SQL relay leaves (2026-10-26).
        _dispatcher.Register(new CCashShopSingleCurrencyQueryHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CMuRummyCardUpdateHandler(0x31, _log, _dbFactory, _options));
        _dispatcher.Register(new CMuRummyCardUpdateHandler(0x34, _log, _dbFactory, _options));
        _dispatcher.Register(new CMuHelperPlusDirectedRelayHandler(_log, _options,
            code => _slots.FindConnectionByServerCode(code) is int id && _connections.ContainsKey(id),
            TryRelayToServerCodeAsync, _slots.FindSlotByConnection));
        // GAP-2（DS-GAP4 §五，2026-10-26 第四轮）：原版 case 0xFF 只对 sub 0xFE/0xFF 加一，
        // 其余 sub 静默 return 1 ⇒ head 级通配注册即同构（无 SQL、无回帧，见 handler 注释）。
        // ⚠ 必须写成 `Register(new …)` 形式：`tools/gap_reconcile.py` 按「Register(new X(」解析注册面。
        _dispatcher.Register(new CUnknownHeadCounterHandler());
        _dispatcher.Register(new CharacterHandler(_log, _dbFactory, _options));
        // ★ 2026-10-19 刀：0x0E/01 从 CharacterHandler(0x0E/*) 手里拆出来（精确键优先）。
        //   旧实现该 handler 只分支 00/30/31，而 0x0E/01 在原版是 sub_14005C570（EventSantaClaus 每日状态，有 SQL）⇒ 静默落空。
        _dispatcher.Register(new CEventSantaClausHandler(_log, _dbFactory, _options));
        // ★ 2026-10-23 刀：0x05 拆三个精确键（原版 sub_1400296E0 case 5 按帧[6] 分派）
        //   00=读（6040B 回帧）/ 30=写（warehouse 或 ExtWarehouse + warehouse.pw，无回帧）/ 40=罚金（无回帧）。
        //   旧实现 head 级通配把 0x30 写帧吞进读支 ⇒ 仓库内容/金币/密码永不落库。
        _dispatcher.Register(new WarehouseHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new WarehouseHandler(0x30, _log, _dbFactory, _options));
        _dispatcher.Register(new WarehouseHandler(0x40, _log, _dbFactory, _options));
        // P0+P1 扩容(2026-09-05): head/sub 映射由 IDA 还原 sub_1400296E0 获得(296 项分发表)
        // ★ 2026-10-19 刀：0x10 的 7 个「曾被记成无 SQL」的子码全部拆成精确键（原版 case 0x10 内联 SQL）：
        //   00=QuestWorld 读（448B 帧）/ 30=QuestWorld 写 / 41=MuQuestInfo / 53=PlayTimeEvent /
        //   56=AnniversaryEventReward / 57=AnniversaryEvent / 81=QuestGuide。
        //   全部 13 个 sub 自此都有精确 handler ⇒ head 级空桩 C20thAnniversaryHandler 退役。
        _dispatcher.Register(new CQuestWorldQueryHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CQuestWorldSaveHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CQuestInfoSaveHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CPlayTimeEventSaveHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CAnniversaryRewardSaveHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CAnniversaryQuestSaveHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CQuestGuideSaveHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CAbilityEnhancementCoreHandler(0x10, _log, _dbFactory, _options));
        _dispatcher.Register(new CAbilityEnhancementCoreHandler(0x11, _log, _dbFactory, _options));
        _dispatcher.Register(new CAccountLockoutHandler(0x10, _log, _dbFactory, _options));
        _dispatcher.Register(new CAccountLockoutHandler(0x11, _log, _dbFactory, _options));
        _dispatcher.Register(new CArcaBattleHandler(0x3E, _log, _dbFactory, _options, BroadcastDevsFrameToGroupAsync));
        _dispatcher.Register(new CArcaBattleHandler(0x3F, _log, _dbFactory, _options));
        _dispatcher.Register(new CDevilSquareFinalHandler(0x03, _log, _dbFactory, _options));
        _dispatcher.Register(new CDevilSquareFinalHandler(0x05, _log, _dbFactory, _options)); // 0xFC/05 GetFinalPartyList 回显（原版 12B）
        _dispatcher.Register(new CAMSDataHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CAMSDataHandler(0x01, _log, _dbFactory, _options));
        // 原版实测（cap04b.txt 统计）对 0xF8/0x39 **零回包** —— 注销
        // ★ 2026-10-24（P1-11/P1-12）：0xF8/F0 改为恒 14B 广播全 GS、0xF8/39 应答体由
        //   WZ_ArcaBattleWinGuildSelect 填充 —— 需要广播委托（原版 FUN_140024b20 遍历 20 槽）。
        _dispatcher.Register(new CHeartbeatHandler(0x39, _log, _dbFactory, _options, BroadcastDevsFrameAsync));   // 0x39 → 0xF8/0x3A (112B 心跳应答)
        _dispatcher.Register(new CHeartbeatHandler(0xF0, _log, _dbFactory, _options, BroadcastDevsFrameAsync));
        
        // 通用stub handlers (无SQL操作，仅记录)
        _dispatcher.Register(new CGenericStubHandler(0xFE, _log, _options));  // 0xFE 其它 sub 的兜底（00/01/02 已有精确键，优先命中）
        _dispatcher.Register(new CArtifactSystemHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CBattleCoreHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CBattleCoreHandler(0x01, _log, _dbFactory, _options));
        // ★ 2026-10-23 刀：0x90 拆四把精确键（原版 sub_1400296E0 case 0x90 按帧[6] 分派）——
        //   00=读（FUN_140011A40，72B 头 + 20B×n，含每日任务跨日复位）/ 01=写（FUN_140012300，无回帧）/
        //   20=翅膀兑换读（FUN_140069050，56B）/ 21=翅膀兑换写（FUN_140069300，无回帧）。
        //   旧 head 级通配 CBattlePassHandler 只做 00 读、把 01/20/21 全吞掉（写支永不落库），且回帧 [6] 写死 0x20。
        //   0x90/02 是注册推送（RegistrationPushFrames），不经 dispatcher。
        _dispatcher.Register(new CBattlePassHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CBattlePassHandler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CWingExchangeHandler(0x20, _log, _dbFactory, _options));
        _dispatcher.Register(new CWingExchangeHandler(0x21, _log, _dbFactory, _options));
        // ★ 2026-10-23 刀：0xE9 拆三个精确键（原版 case 0xE9 按帧[6] 分派）：
        //   00=读（28B+12n 回帧）/ 01=INSERT BlockChat / 02=DELETE BlockChat；写支无回帧，其它 sub return 1。
        _dispatcher.Register(new CBlockChatHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CBlockChatHandler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CBlockChatHandler(0x02, _log, _dbFactory, _options));
        // 0xE7 按精确 sub 实装（2026-09-14）：00/01=CBattleCoreHandler、02=CEventInventoryHandler、
        //   03..07=CBattleCoreE7Handler（宠物跨库迁移/奖励查两向/取消清槽/查真实名）。
        //   08=原版 28B 广播（无 SQL，未实装）；其它 sub 原版静默。head 级占位 CChaosCastleSurvivalHandler 撤下。
        _dispatcher.Register(new CBattleCoreE7Handler(0x03, _log, _dbFactory, _options));
        _dispatcher.Register(new CBattleCoreE7Handler(0x04, _log, _dbFactory, _options));
        _dispatcher.Register(new CBattleCoreE7Handler(0x05, _log, _dbFactory, _options));
        _dispatcher.Register(new CBattleCoreE7Handler(0x06, _log, _dbFactory, _options));
        _dispatcher.Register(new CBattleCoreE7Handler(0x07, _log, _dbFactory, _options));
        _dispatcher.Register(new CCustomRewardHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CDeathRecordsHandler(0x17, _log, _dbFactory, _options));
        _dispatcher.Register(new CDeathRecordsHandler(0x18, _log, _dbFactory, _options));
        // 0x0D 家族按精确 sub 拆分实装（2026-09-14，替换 head 级占位 CEnhanceSkillTreeHandler）：
        //   case 0x0D 原版按 pkt[6] 分支：0x00→读(MasterSkillTree) 0x30→写(MasterSkillTree)
        //     0x31→读(EnhanceSkillTree) 0x60→写(EnhanceSkillTree)，其它 sub 静默 return 1（不注册，交 Census）
        _dispatcher.Register(new CMasterSkillTreeD0Handler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CMasterSkillTreeD0Handler(0x30, _log, _dbFactory, _options));
        _dispatcher.Register(new CEnhanceSkillTreeHandler(0x31, _log, _dbFactory, _options));
        _dispatcher.Register(new CEnhanceSkillTreeHandler(0x60, _log, _dbFactory, _options));
        // 0xEC 按精确 sub 拆分（原版 case 0xEC：[6]==0 读 sub_140045170、==1 写 sub_140045650、其它 return 1）。
        //   读帧修正为 28B：[16]=有无行、[17..24]=八列（旧实现写 [10..14]、5 列且标志反相）。
        _dispatcher.Register(new CEventEntryLimitHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CEventEntryLimitHandler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CEventInventoryHandler(_log, _dbFactory, _options));
        // ★ 2026-10-19 刀：0x11 族的六个 sub 全部改为精确键 ——
        //   00=CGensInfo（sub_140046610）· 01=CGensRankDelete（case 内联，48B 帧 + 无条件 24B 广播）·
        //   02=CGensRank（sub_140046A40，原有）· 03=CGensContribution（sub_140046D50）·
        //   04=CGensReward（sub_140047020）· 30=CGensRewardSave（case 内联写侧）。
        //   ⇒ head 级通配 CGensSystemHandler 退役（原版 0x11 的 default 是 return 1，不做事也不回帧）。
        _dispatcher.Register(new CGensInfoHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CGensRankDeleteHandler(_log, _dbFactory, _options, BroadcastDevsFrameAsync));
        _dispatcher.Register(new CGensContributionHandler(_log, _dbFactory, _options, BroadcastDevsFrameAsync));
        _dispatcher.Register(new CGensRewardHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CGensRewardSaveHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CItemCompensationLevelHandler(0x56, _log, _dbFactory, _options));
        _dispatcher.Register(new CItemCompensationLevelHandler(0x57, _log, _dbFactory, _options));
        _dispatcher.Register(new CLabyrinthHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CLabyrinthHandler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CLabyrinthHandler(0x08, _log, _dbFactory, _options));
        // 原版实测（cap04b.txt）对 0x77/0x09 **零回包** —— 但流量日志观测到7次，启用
        _dispatcher.Register(new CLabyrinthHandler(0x09, _log, _dbFactory, _options));
        // 0x1A 按精确 sub 拆分（原版 case 0x1A：00 读 sub_140056580 · 01/02 读内联帧 · 30 加币 · 31 扣币；其它 return 1）。
        //   ★ 伪码+反汇编复核：30 = current+req（>int.Max 封顶）、31 = current-req（下溢 0）；00 回帧是 40B 不是 56B。
        _dispatcher.Register(new CLuckyCoinHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CLuckyCoinHandler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CLuckyCoinHandler(0x02, _log, _dbFactory, _options));
        _dispatcher.Register(new CLuckyCoinHandler(0x30, _log, _dbFactory, _options));
        _dispatcher.Register(new CLuckyCoinHandler(0x31, _log, _dbFactory, _options));
        _dispatcher.Register(new CMUQuestHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CMasterSkillTreeHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CMuRummyMngHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CMultiPostListHandler(0x22, _log, _dbFactory, _options));
        _dispatcher.Register(new CMultiPostListHandler(0x23, _log, _dbFactory, _options));
        _dispatcher.Register(new CMuunSystemHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CPKLimitHandler(_log, _dbFactory, _options));
        // ★ 2026-10-23 刀：0x23 按原版分发器 case 0x23 拆四支精确键 ——
        //   00=读（FUN_14005E4E0，48B 头 + 18B×行回帧）· 30=多行 UPSERT（FUN_14005EE50）·
        //   31=单条 UPSERT（FUN_14005F200）· 32=DELETE（case 内联，b[34] 选键）。其余 sub return 1。
        _dispatcher.Register(new CPentagramSystemHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CPentagramSystemHandler(0x30, _log, _dbFactory, _options));
        _dispatcher.Register(new CPentagramSystemHandler(0x31, _log, _dbFactory, _options));
        _dispatcher.Register(new CPentagramSystemHandler(0x32, _log, _dbFactory, _options));
        _dispatcher.Register(new CPlayTimeEventHandler(0x52, _log, _dbFactory, _options));
        _dispatcher.Register(new CPlayTimeEventHandler(0x54, _log, _dbFactory, _options));
        _dispatcher.Register(new CQuestGuideHandler(_log, _dbFactory, _options));
        // ★ 2026-10-24 F 轮 R-lane 定案：sub_1400268A0/140026B70 的真实归属是 head 0xF2 的 sub 0x05/0x06
        //   （分发器 sub_1400296E0 case 0xF2 体），已由 (0xF2,通配) CMonsterSoulConverterHandler 承接。
        //   旧 (0xF1,0xF2)/(0xF1,0xF9) 两键在原版 headmap 中不存在 → 永不命中的死键，删除（类保留备用）。
        // _dispatcher.Register(new CDeathPenaltyEXPRecoveryHandler(0xF2, _log, _dbFactory, _options));
        // _dispatcher.Register(new CDeathPenaltyEXPRecoveryHandler(0xF9, _log, _dbFactory, _options));
        // ★ 2026-10-23 刀：0x0C 拆读写两把精确键（原版 case 0xC：pkt[6]==0 读、==0x30 写、其余 return 1）。
        //   旧实现 head 级通配把 0x30 写帧送进读路径 ⇒ 击杀进度不落库且多回一帧。
        _dispatcher.Register(new CQuestHandler(_log, _dbFactory, _options));                 // 0x0C/00
        _dispatcher.Register(new CQuestKillCountSaveHandler(_log, _dbFactory, _options));   // 0x0C/30
        _dispatcher.Register(new CQuestWindowsHandler(_log, _dbFactory, _options));      // 0xFD/59 QuestWindows 读侧（2026-09-12 实装）
        _dispatcher.Register(new CQuestWindowsSaveHandler(_log, _dbFactory, _options));  // 0xFD/60 QuestWindows UPSERT 写侧（2026-09-12 实装）
        _dispatcher.Register(new CQuestExpHandler(0xF7, _log, _dbFactory, _options));
        // ★ 2026-10-23 刀：0x7C 拆三个精确键（原版 case 0x7C 按帧[6] 分派）：
        //   00=读（2968B 回帧）/ 01=登记物品（SELECT→UPDATE/INSERT，无回帧）/ 02=删除物品（32B 回帧）。
        _dispatcher.Register(new CPersonalShopHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CPersonalShopHandler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CPersonalShopHandler(0x02, _log, _dbFactory, _options));
        _dispatcher.Register(new CHelperHandler(0x26, _log, _dbFactory, _options));
        _dispatcher.Register(new CHelperHandler(0x27, _log, _dbFactory, _options));
        _dispatcher.Register(new CMuHelperPlusHandler(0x31, _log, _dbFactory, _options));
        _dispatcher.Register(new CMuHelperPlusSaveHandler(_log, _dbFactory, _options));   // 0x17/32 MuHelperPlus 存盘(写侧，缺口重盘补)
        _dispatcher.Register(new CWebBankHandler(0x05, _log, _dbFactory, _options));
        _dispatcher.Register(new CWebBankHandler(0x06, _log, _dbFactory, _options));
        _dispatcher.Register(new CWingCoreHandler(0x05, _log, _dbFactory, _options));
        _dispatcher.Register(new CWingCoreHandler(0x06, _log, _dbFactory, _options));
        _dispatcher.Register(new CWingCoreHandler(0x08, _log, _dbFactory, _options));
        _dispatcher.Register(new CCashShop18Handler(0x03, _log, _dbFactory, _options));
        _dispatcher.Register(new CCashShop18Handler(0x10, _log, _dbFactory, _options));
        _dispatcher.Register(new CCashShop18Handler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CCashShop18Handler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CCashShopPeriodicHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CCashShop18Handler(0x06, _log, _dbFactory, _options));
        _dispatcher.Register(new CCashShop18Handler(0x08, _log, _dbFactory, _options));
        _dispatcher.Register(new CCashShop18Handler(0x85, _log, _dbFactory, _options));
        // 原版实测（cap04b.txt 统计）对 0x18/0x30 与 0x18/0x31 **零回包** —— 但流量日志观测到15次，启用0x30
        _dispatcher.Register(new CCashShop0FHandler(_log, _dbFactory, _options));   // 0x18/30 三币加币（零回帧）
        // ★ 2026-10-31 D1：删除两条幻影精确键 (0x03,0x03)/(0x04,0x04) ——
        //   原版 case 3/4 整函数直调、**不读 [6]**（无内层 sub 分派），0x03/0x04 分别由
        //   CCharacterDeleteHandler/CCharacterSelectHandler 以 head 级通配承载（下方 :545/:551）；
        //   留着精确键会在 sub=3/4 上抢占通配，把删角/选角帧送进现金商店模板。
        // ★ 2026-10-23：CCashShop0FHandler(0x13,0x13) 死注册已删 —— 原版顶层分发器（84 个 case）
        //   没有 head 0x13；0x13 只是 0x0F 的 sub，已由 CCashShopMultiPointHandler
        //   （0x0F/0x13，下方）承担。该键永不派发，留着只会在注册表里制造假覆盖风险。
        _dispatcher.Register(new CSiege81Handler(_log, _dbFactory, _options));
        // 旧 CCastleSiege2Handler 占位注册已删（2026-09-14 实况对拍时 Dispatcher 冲突告警发现：
        //   它在 0x81/-- 上被 CSiege81Handler 覆盖，注册后从未派发过，属死注册；类文件一并删除）
        //   与 0x80/00、0x82 用的是同一批存储过程，但 0x81 是两者合体且帧布局自成一套
        //   （72 头部 + 28×n），故不能复用那两个 handler。见 CSiege81Handler.cs 类注释。
        // 0xE4 家族按精确 sub 实装（2026-09-14，替换 head 级占位）：case 0xE4 按 pkt[6] switch，
        //   0x00 读排行(812B) / 0x01 Save / 0x02 GetPermission(20B) / 0x03 Renew / 0x04·0x05 BattleCore Set*Reward
        _dispatcher.Register(new CChaosCastleFinalHandler(0x00, _log, _dbFactory, _options));
        _dispatcher.Register(new CChaosCastleFinalHandler(0x01, _log, _dbFactory, _options));
        _dispatcher.Register(new CChaosCastleFinalHandler(0x02, _log, _dbFactory, _options));
        _dispatcher.Register(new CChaosCastleFinalHandler(0x03, _log, _dbFactory, _options));
        _dispatcher.Register(new CChaosCastleFinalHandler(0x04, _log, _dbFactory, _options));
        _dispatcher.Register(new CChaosCastleFinalHandler(0x05, _log, _dbFactory, _options));
        _dispatcher.Register(new CAnniversaryFamilyHandler(0x50, _log, _dbFactory, _options));
        _dispatcher.Register(new CAnniversaryFamilyHandler(0x55, _log, _dbFactory, _options));
        // 0x09 head 级由 CPetItemHandler 承担（静态表 0x09 → select_Pet_Level / T_PetItem_Info）。
        // 原 CFavoriteWarpHandler 挂在同一个键 0x09/-- 上、且类注释与实现都指向 Pet 查询，
        // 是复制粘贴改漏名字的副本（FavoriteWarp 属 0xF0，已有 CFavoriteWarpList/Save）—— 2026-09-12 删除。
        _dispatcher.Register(new CItemSerialHandler(_log, _dbFactory, _options, _itemDropLimit));
        _dispatcher.Register(new COptionDataHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CPetItemHandler(_log, _dbFactory, _options));

        // 数据驱动回显帧（2026-09-11 实测取证）：原版回包 = 请求回显 + 常量尾部
        //   0x0D/00·0x0D/31·0x11/02 已于 2026-09-14 由真 SQL handler 替换（CMasterSkillTreeD0Handler /
        //   CEnhanceSkillTreeHandler / CGensRankHandler，见上方 0x0D 注册块与 0x11 注册处）。
        //   —— 当时按"纯回显"建的模板经 IDA + 真帧对拍证实是占位（0x11/02 的 FixedTail 还错位到 [53..55]）。
        _dispatcher.Register(new CGensRankHandler(_log, _dbFactory, _options));   // 0x11/02 实装（替换 CEchoFrame 占位，2026-09-14）
        // 0xF2 家族（GS 有请求）：旧 CMonsterSoulConverterHandler(SubHead=null) 只 log 不回包，
        // 精确 sub 注册会优先命中（dispatcher 先查 (head,sub) 再退到 (head,null)）
        // 账号/角色基础批(2026-09-05, 分发表 0x01..0x4C 补缺; 0x00 已由 RegistrationHandler 覆盖)
        _dispatcher.Register(new CCharacterCreateHandler(_log, _dbFactory, _options));   // 0x02 WZ_CreateCharacter
        _dispatcher.Register(new CCharacterDeleteHandler(_log, _dbFactory, _options));   // 0x03 WZ_DeleteCharacter
        _dispatcher.Register(new CCharacterSaveHandler(_log, _dbFactory, _options));     // 0x30 角色存档回写
        _dispatcher.Register(new COptionDataSaveHandler(_log, _dbFactory, _options));    // 0x33 OptionData upsert
        _dispatcher.Register(new CGameIdReorderHandler(_log, _dbFactory, _options));     // 0x4C GameID 槽位重排
        // 角色链路三件套(2026-09-05 批次①下半)
        _dispatcher.Register(new CCharacterListHandler(_log, _dbFactory, _options));     // 0x01 角色列表
        _dispatcher.Register(new CCharacterSelectHandler(_log, _dbFactory, _options));   // 0x04 选角(9152B)
        _dispatcher.Register(new CCharacterListV2Handler(_log, _dbFactory, _options));   // 0x4B 物品快照 v2
        // 0xFD 杂项家族(2026-09-05 批次③; 0x05/06 WebBank、0x10/11 AccountLockout、0x17/18 DeathRecords
        //                0x22/23 MultiPostList、0x26/27 Helper、0x55 CustomReward、0x56/57 ItemCompensation、
        //                0x59/60 QuestWindows、0x30 PkLimit查询 此前已注册)
        _dispatcher.Register(new CMuAdsHandler(0x00, _log, _dbFactory, _options));       // MuAds 加 Points
        _dispatcher.Register(new CMuAdsHandler(0x01, _log, _dbFactory, _options));       // MuAds 查 BlockTime
        _dispatcher.Register(new CMuAdsHandler(0x02, _log, _dbFactory, _options));       // MuAds 写 BlockTime
        _dispatcher.Register(new CDngPvPPointHandler(_log, _dbFactory, _options));       // 0x07 DngPvP 积分
        _dispatcher.Register(new CBanChatPostHandler(0x08, _log, _dbFactory, _options)); // BanChatInfo 禁言
        _dispatcher.Register(new CBanChatPostHandler(0x09, _log, _dbFactory, _options)); // BanPostInfo 禁言(邮件)
        _dispatcher.Register(new CRestoreItemCheckHandler(_log, _dbFactory, _options));  // 0x28 找回单角色校验
        _dispatcher.Register(new CRestoreItemBatchHandler(_log, _dbFactory, _options));  // 0x29 找回批量校验
        _dispatcher.Register(new CPkLimitWriteHandler(_log, _dbFactory, _options));      // 0x31 PkLimit 写侧
        _dispatcher.Register(new CGuildWarLogHandler(_log, _dbFactory, _options));       // 0x50 帮战日志
        _dispatcher.Register(new CWossPvPHandler(0x51, _log, _dbFactory, _options));     // WossPvP 房间信息
        _dispatcher.Register(new CWossPvPHandler(0x52, _log, _dbFactory, _options));     // WossPvP 结算
        // 攻城战家族(2026-09-05 批次④; 0x80/0x81 由 CCastleSiegeHandler/CCastleSiege2Handler 覆盖)
        _dispatcher.Register(new CSiegeNpcInfoHandler(_log, _dbFactory, _options));      // 0x82 WZ_CS_GetCastleNpcInfo
        _dispatcher.Register(new CSiegeGuildMarkHandler(_log, _dbFactory, _options));    // 0x83 WZ_CS_GetAllGuildMarkRegInfo
        _dispatcher.Register(new CSiegeCalcGuildHandler(_log, _dbFactory, _options));    // 0x85 WZ_CS_GetCalcRegGuildList
        _dispatcher.Register(new CSiegeGuildSetHandler(_log, _dbFactory, _options));     // 0x87 WZ_CS_SetSiegeGuildInfo
        _dispatcher.Register(new CSiegeGuildInfoHandler(_log, _dbFactory, _options));    // 0x88 WZ_CS_GetSiegeGuildInfo
        _dispatcher.Register(new CCryWolfInfoHandler(_log, _dbFactory, _options));       // 0x1F WZ_CW_InfoLoad
        // 攻城战写侧族 0x80/XX (2026-09-12 实装; 精确 (head,sub) 注册优先于 CCastleSiegeHandler 的 0x80 head 级兜底)
        //   证据: 反编译 FUN_140024c20/140024f00/140018280/140025260/140025560/140025840/140025cb0/140025f20/1400260d0/140026280
        //   + MuOnline 建库脚本 WZ_CS_* 存储过程签名; result 语义逐 case 复刻
        _dispatcher.Register(new CSiegeCastleTotalInfoHandler(_log, _dbFactory, _options));   // 0x80/00 WZ_CS_GetCastleTotalInfo (64B 回包, 15 列)
        _dispatcher.Register(new CSiegeBroadcastHandler(_log, _options, BroadcastDevsFrameAsync)); // 0x80/0f 140B 原样广播（纯中继）
        _dispatcher.Register(new CSiegeNpcMarkHandler(_log, _dbFactory, _options));           // 0x80/10 WZ_CS_ReqRegGuildMark (40B, 名字黑名单)
        _dispatcher.Register(new CSiegeModifyMoneyHandler(_log, _dbFactory, _options));       // 0x80/18 WZ_CS_ModifyMoney (20B, 负值守卫)
        // 第二批 9 个 SQL 业务 + 2 个广播 (2026-09-12)
        _dispatcher.Register(new CSiegeOwnerGuildMasterHandler(_log, _dbFactory, _options));  // 0x80/01 WZ_CS_GetOwnerGuildMaster (44B)
        _dispatcher.Register(new CSiegeNpcRepairHandler(_log, _dbFactory, _options));         // 0x80/04 WZ_CS_ReqNpcRepair (44B)
        _dispatcher.Register(new CSiegeCastleTaxInfoHandler(_log, _dbFactory, _options));     // 0x80/06 WZ_CS_GetCastleTaxInfo (48B)
        _dispatcher.Register(new CSiegeModifyMoney2Handler(_log, _dbFactory, _options));      // 0x80/08 WZ_CS_ModifyMoney 另一入口 (40B)
        _dispatcher.Register(new CSiegeGuildMarkRegInfoHandler(_log, _dbFactory, _options));  // 0x80/0a WZ_CS_GetGuildMarkRegInfo (40B)
        _dispatcher.Register(new CSiegeModifyOwnerHandler(_log, _dbFactory, _options));       // 0x80/0c WZ_CS_ModifyCastleOwnerInfo (32B)
        _dispatcher.Register(new CSiegeRegAttackGuildHandler(_log, _dbFactory, _options));    // 0x80/0d WZ_CS_ReqRegAttackGuild (32B)
        _dispatcher.Register(new CSiegeGuildMarkResetHandler(_log, _dbFactory, _options));    // 0x80/11 WZ_CS_ModifyGuildMarkReset (36B)
        _dispatcher.Register(new CSiegeGuildGiveUpHandler(_log, _dbFactory, _options));       // 0x80/12 WZ_CS_ModifyGuildGiveUp (40B)
        _dispatcher.Register(new CSiegeBroadcast17Handler(_log, _options, BroadcastDevsFrameAsync)); // 0x80/17 36B 广播（纯中继）
        _dispatcher.Register(new CSiegeMulticastHandler(_log, _options, BroadcastDevsFrameAsync, BroadcastDevsFrameToGroupAsync));   // 0x80/1c 变长多播（len+20，F 轮起按 MapSvrGroup 过滤）
        _dispatcher.Register(new CSiegeNpcBuyHandler(_log, _dbFactory, _options));            // 0x80/03 WZ_CS_ReqNpcBuy (10 参)
        _dispatcher.Register(new CSiegeNpcUpgradeHandler(_log, _dbFactory, _options));        // 0x80/05 WZ_CS_ReqNpcUpgrade (5 参)
        _dispatcher.Register(new CSiegeTaxRateHandler(_log, _dbFactory, _options));           // 0x80/07 WZ_CS_ModifyTaxRate (3 参)
        _dispatcher.Register(new CSiegeScheduleHandler(_log, _dbFactory, _options));          // 0x80/09 WZ_CS_ModifyCastleSchedule (3 参)
        _dispatcher.Register(new CSiegeModifySiegeEndHandler(_log, _dbFactory, _options));    // 0x80/0b WZ_CS_ModifySiegeEnd (2 参)
        _dispatcher.Register(new CSiegeResetCastleSiegeHandler(_log, _dbFactory, _options));  // 0x80/0e WZ_CS_ResetCastleSiege (1 参)
        _dispatcher.Register(new CSiegeNpcRemoveHandler(_log, _dbFactory, _options));         // 0x80/16 WZ_CS_ReqNpcRemove (3 参)
        _dispatcher.Register(new CSiegeResetCastleTaxHandler(_log, _dbFactory, _options));    // 0x80/19 WZ_CS_ResetCastleTaxInfo (1 参)
        _dispatcher.Register(new CSiegeResetSiegeGuildHandler(_log, _dbFactory, _options));   // 0x80/1a WZ_CS_ResetSiegeGuildInfo (1 参)
        _dispatcher.Register(new CSiegeResetRegSiegeHandler(_log, _dbFactory, _options));     // 0x80/1b WZ_CS_ResetRegSiegeInfo (1 参)
        // 批次⑥(2026-09-06): 真客户端登录链采样缺口补齐(golden=_s21_re/live_test/_login_golden.json)
        // 0x0F 家族（2026-09-12 实装）— 重置信息三兄弟同构，参数化覆盖
        _dispatcher.Register(new CResetInfoHandler(0x00, "WZ_GetResetInfo",        "ResetDay",        "ResetWek",        "ResetMon",
            _log, _dbFactory, _options));   // 0x0F/00
        _dispatcher.Register(new CResetInfoHandler(0x01, "WZ_GetMasterResetInfo",  "MasterResetDay",  "MasterResetWek",  "MasterResetMon",
            _log, _dbFactory, _options));   // 0x0F/01
        _dispatcher.Register(new CResetInfoHandler(0x10, "WZ_GetEnhanceResetInfo", "EnhanceResetDay", "EnhanceResetWek", "EnhanceResetMon",
            _log, _dbFactory, _options));   // 0x0F/10
        _dispatcher.Register(new CCashShopPointHandler(_log, _dbFactory, _options));   // 0x0F/04 CashShopData WCoinP 查询/扣款
        _dispatcher.Register(new CRenameCharacterPointsHandler(_log, _dbFactory, _options));  // 0x0F/03 改名 + WCoinP/WCoinC 扣除
        _dispatcher.Register(new CMasterSkillTreeBackHandler(_log, _dbFactory, _options));    // 0x0F/08 大师技能树（应答 0xFD/0x33）
        _dispatcher.Register(new CMembPwdCheckHandler(_log, _dbFactory, _options));           // 0x0F/11 账号密码校验
        _dispatcher.Register(new CCashShopMultiPointHandler(_log, _dbFactory, _options));     // 0x0F/13 三币种扣除（应答 0x0F/0x12）
        // 零散缺口（2026-09-12）：都是不回包的写侧
        _dispatcher.Register(new CCashShopTripleHandler(_log, _dbFactory, _options));         // 0x18/31 三币种读改写
        _dispatcher.Register(new CArcaBattleGuildMarkHandler(_log, _dbFactory, _options));    // 0xF8/FD 战盟标记数更新
        _dispatcher.Register(new CArcaBattleResetHandler(_log, _dbFactory, _options));        // 0xF8/FE 亚卡战场全清
        _dispatcher.Register(new CQuestExpUserInfoSaveHandler(_log, _dbFactory, _options));   // 0xF6/-- 任务经验批量保存
        _dispatcher.Register(new CCharacterAccountQueryHandler(_log, _dbFactory, _options));  // 0x18/02 角色名→账号→货币/仓库
        _dispatcher.Register(new CCashShopInventoryHandler(_log, _dbFactory, _options));      // 0x18/04 商城库存查询
        _dispatcher.Register(new CMuRummySave32Handler(_log, _dbFactory, _options));          // 0x12/32 MuRummy 存盘
        _dispatcher.Register(new CMuRummySave35Handler(_log, _dbFactory, _options));          // 0x12/35 MuRummy 存盘（另一种包型）
        _dispatcher.Register(new CPeriodBuffSelectHandler(_log, _dbFactory, _options));       // 0xE8/03 周期道具列表（可多帧）
        _dispatcher.Register(new CBombHuntSetSelectHandler(_log, _dbFactory, _options));  // 0x12/20 WZ_BombHuntSetSelect
        _dispatcher.Register(new CBombHuntSetSaveHandler(_log, _dbFactory, _options));    // 0x12/21 WZ_BombHuntSetSave 存盘(写侧，缺口重盘补)
        _dispatcher.Register(new CHelperDataQueryHandler(_log, _dbFactory, _options));    // 0x17/00 HelperData
        _dispatcher.Register(new CSNSDataQueryHandler(_log, _dbFactory, _options));       // 0x24/-- SNSData（原版不按 sub 分支）
        _dispatcher.Register(new CEventInventoryQueryHandler(_log, _dbFactory, _options)); // 0x26/00 EventInventory
        _dispatcher.Register(new CEventInventorySaveHandler(_log, _dbFactory, _options));   // 0x26/30 EventInventory 存盘(写侧，真帧对拍暴露后补)
        _dispatcher.Register(new CMuunInventoryQueryHandler(_log, _dbFactory, _options)); // 0x27/00 MuunInventory
        _dispatcher.Register(new CMuunInventorySaveHandler(_log, _dbFactory, _options));   // 0x27/30 MuunInventory 存盘(写侧，缺口重盘补)
        _dispatcher.Register(new CRestoreInvenQueryHandler(_log, _dbFactory, _options));  // 0x6F/00 找回物品快照
        _dispatcher.Register(new CRestoreInvenSaveHandler(_log, _dbFactory, _options));   // 0x6F/01 找回物品快照保存(写侧 09-07)
        _dispatcher.Register(new CGremoryCaseListHandler(_log, _dbFactory, _options));    // 0xE5/02 GremoryCase 列表
        _dispatcher.Register(new CGremoryCaseWriteHandler(0x00, _log, _dbFactory, _options)); // 0xE5/00 用(写侧 09-07)
        _dispatcher.Register(new CGremoryCaseWriteHandler(0x01, _log, _dbFactory, _options)); // 0xE5/01 删(写侧 09-07)
        _dispatcher.Register(new CGremoryCaseAddItemHandler(_log, _dbFactory, _options));     // 0xE5/03 发放(写侧 09-07)
        _dispatcher.Register(new CFavoriteWarpListHandler(_log, _dbFactory, _options));   // 0xF0/00 传送点列表
        _dispatcher.Register(new CFavoriteWarpSaveHandler(_log, _dbFactory, _options));   // 0xF0/01 传送点保存(写侧 09-07)
        // ★ 2026-10-24 F 轮 P1-7：case 0xF0 缺失三通知支收口（_disp L5251-5316，帧头常量 0x00F00030/31/32）
        _dispatcher.Register(new CFavoriteWarpMulticastHandler(_log, _options, BroadcastDevsFrameAsync));   // 0xF0/30 14B 广播
        _dispatcher.Register(new CFavoriteWarpNotifyHandler(_log, _options, BroadcastDevsFrameAsync,
            connectionId => _slots.FindSlotByConnection(connectionId)));                                    // 0xF0/31 48B 广播（[16..19]=发送方槽）
        _dispatcher.Register(new CFavoriteWarpDirectedHandler(_log, _options, SendToSlotAsync));            // 0xF0/32 44B 定向（req[16..19] 槽号）
        _dispatcher.Register(new CEvolutionMonsterLoadHandler(_log, _dbFactory, _options)); // 0xF1/00 进化兽信息
        _dispatcher.Register(new CEvolutionMonsterSaveHandler(_log, _dbFactory, _options)); // 0xF1/01 进化兽保存(写侧 09-07)
        _dispatcher.Register(new CLoginNotifyHandler(0x70, null, _log, _dbFactory, _options, serverCodeOf: ServerCodeOf));   // F 轮接线：0x70 记录 [34..35] 取真值 ServerCode
        // 0xE0 公会族（原版 case 0xE0 → sub_140042ED0）：内部分流在 pkt[7]，不是 pkt[6]，
        //   故由 head 级 handler 承担。2026-09-13 之前这里是 CLoginNotifyHandler(0xE0,null,…)
        //   的占位，它只实现了 pkt[7]==2 的广播，整个公会 DB 半边（19 条 SQL）被静默吞掉。
        //   详见 CGuildE0Handler.cs 的类注释与 DataServer_语义覆盖对账 §2.1 第 16 项。
        // ★ 2026-10-25（P1-1 收尾）：第 6 个参数注入带 tag7 的 20 槽广播入口 —— 公会族回包
        //   [7]==pkt[7]（建会 0x30 等），走 BroadcastFrameAsync 会被硬编码 tag7=0x02 冲掉。
        _dispatcher.Register(new CGuildE0Handler(_log, _dbFactory, _options, BroadcastFrameAsync, _guildRegistry,
            BroadcastDevsFrameTaggedAsync));
        _dispatcher.Register(new CLoginNotifyHandler(0xE2, null, _log, _dbFactory, _options, execGiftUpdate: true));
        // 0xE8/03 原先由 CLoginNotifyHandler 吞帧占位（批次⑥"留下一批"），
        // 2026-09-12 已由真实实现 CPeriodBuffSelectHandler 取代 —— 见 L292。
        // 占位与真实实现同时注册会被后者覆盖，Dispatcher 的键冲突告警正是这样发现的。
        // 0xFB/AC 原吞帧占位注册已删（2026-09-14 实况对拍时冲突告警发现：新真实现 CITLUserEnterCnt
        //   按精确键覆盖了它——占位从此永不派发，保留只会制造冲突告警）
        _dispatcher.Register(new CLoginNotifyHandler(0xFE, 0x02, _log, _dbFactory, _options));
        _dispatcher.Register(new CLoginNotifyHandler(0xFE, 0x00, _log, _dbFactory, _options));   // 批次⑦: RestoreOffline upsert
        // ★ 2026-10-23：0xFE/01 = 原版 sub_140063C50（过期清理 + 按 ServerCode 列表下发 + Status 归零），
        //   此前被 head 级 CGenericStubHandler(0xFE) 兜底吞掉。精确键优先于 head 级兜底。
        _dispatcher.Register(new CRestoreOfflineListHandler(_log, _dbFactory, _options));
        _dispatcher.Register(new CLoginNotifyHandler(0xBC, 0x11, _log, _dbFactory, _options));   // 批次⑦: WZ_HuntingRecordInfoSave
        _dispatcher.Register(new CLoginNotifyHandler(0xBC, 0x12, _log, _dbFactory, _options));
        // 声明式 SQL 直通批（2026-09-14，A 档 16 项：SQL 原文+偏移逐字取自主分发器 case 体，
        //   全部 head 级、不回包；0xED 带 sub==2 守卫。声明表见 SqlTemplateRegistry）
        _dispatcher.Register(new SqlTemplateHandler(0x39, "SqlTemplate(0x39/ResetInfo)", SqlTemplateRegistry.ResetInfo, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x3A, "SqlTemplate(0x3A/MasterResetInfo)", SqlTemplateRegistry.MasterResetInfo, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x3B, "SqlTemplate(0x3B/EnhanceResetInfo)", SqlTemplateRegistry.EnhanceResetInfo, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x3C, null, "SqlTemplate(0x3C/RankingDuel)", null, null, SqlTemplateRegistry.RankingDuelProbe, SqlTemplateRegistry.RankingDuelNoRow, SqlTemplateRegistry.RankingDuelRow, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x3D, null, "SqlTemplate(0x3D/RankingBloodCastle)", null, null, SqlTemplateRegistry.RankingBCProbe, SqlTemplateRegistry.RankingBCNoRow, SqlTemplateRegistry.RankingBCRow, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x3E, null, "SqlTemplate(0x3E/RankingChaosCastle)", null, null, SqlTemplateRegistry.RankingCCProbe, SqlTemplateRegistry.RankingCCNoRow, SqlTemplateRegistry.RankingCCRow, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x3F, null, "SqlTemplate(0x3F/RankingDevilSquare)", null, null, SqlTemplateRegistry.RankingDSProbe, SqlTemplateRegistry.RankingDSNoRow, SqlTemplateRegistry.RankingDSRow, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x40, null, "SqlTemplate(0x40/RankingIllusionTemple)", null, null, SqlTemplateRegistry.RankingITProbe, SqlTemplateRegistry.RankingITNoRow, SqlTemplateRegistry.RankingITRow, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x42, "SqlTemplate(0x42/ExtClass)", SqlTemplateRegistry.ExtClass, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x49, "SqlTemplate(0x49/CWInfoSave)", SqlTemplateRegistry.CWInfoSave, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x4A, "SqlTemplate(0x4A/DungeonLeagueRanking)", SqlTemplateRegistry.DungeonLeagueRanking, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x4E, null, "SqlTemplate(0x4E/SNSData)", null, null, SqlTemplateRegistry.SNSDataProbe, SqlTemplateRegistry.SNSDataNoRow, SqlTemplateRegistry.SNSDataRow, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x52, "SqlTemplate(0x52/CustomMonsterReward)", SqlTemplateRegistry.CustomMonsterReward, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0x55, "SqlTemplate(0x55/CustomArenaRanking)", SqlTemplateRegistry.CustomArenaRanking, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0xE3, "SqlTemplate(0xE3/TotalPKCount)", SqlTemplateRegistry.TotalPKCount, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0xEA, "SqlTemplate(0xEA/RuudMoney)", SqlTemplateRegistry.RuudMoney, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlTemplateHandler(0xED, 2, "SqlTemplate(0xED/BanMacInfo)", null, null, SqlTemplateRegistry.BanMacProbe, SqlTemplateRegistry.BanMacNoRow, SqlTemplateRegistry.BanMacRow, _log, _dbFactory, _options));
        // A 档手工项（2026-09-14）：声明式层装不下的复杂语义
        _dispatcher.Register(new CRenameHandler(_log, _dbFactory, _options));              // 0x0B 改名（校验+56B 回包）
        _dispatcher.Register(new CLuckyItemHandler(_log, _dbFactory, _options));           // 0x22 sub0 读打包 / sub4A upsert
        _dispatcher.Register(new CPetItemSaveHandler(_log, _dbFactory, _options));         // 0x34 PetItem 循环 upsert
        _dispatcher.Register(new CInventorySaveHandler(_log, _dbFactory, _options));       // 0x31 Inventory blob+列门控
        _dispatcher.Register(new CCastleNpcHandler(0x84, _log, _dbFactory, _options));     // 0x84 攻城 NPC 买（循环+20B 回包）
        _dispatcher.Register(new CCastleNpcHandler(0x89, _log, _dbFactory, _options));     // 0x89 攻城 NPC 升（循环+20B 回包）
        _dispatcher.Register(new CEventChipsHandler(_log, _dbFactory, _options));          // 0xEE 四分支（查询/自增/血堡石/清零）
        _dispatcher.Register(new CMonsterSoulConverterHandler(_log, _dbFactory, _options)); // 0xF2 四分支（MSConverter 查询/落盘 + DeathExpRecovery 读/写，A 档收尾）
        // B 档第一家族批（2026-09-14，精确 sub 注册）：0x0F/12/17/27/75/77/E8 漏 sub 项
        _dispatcher.Register(new SqlSubTemplateHandler(0x0F, 0x05, "SqlTemplate(0x0F/05 ThirdQuest)", SqlTemplateRegistry.ThirdQuestSet, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x0F, 0x12, "SqlTemplate(0x0F/12 MonsterKillCount)", SqlTemplateRegistry.MonsterKillCount, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x12, 0x22, "SqlTemplate(0x12/22 BombHuntSetDelete)", SqlTemplateRegistry.BombHuntSetDelete, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x12, 0x23, "SqlTemplate(0x12/23 BombHuntLogSetSave)", SqlTemplateRegistry.BombHuntLogSetSave, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x12, 0x33, "SqlTemplate(0x12/33 MuRummyDelete)", SqlTemplateRegistry.MuRummyCardDelete, SqlTemplateRegistry.MuRummyDataDelete, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x17, 0x30, "SqlTemplate(0x17/30 HelperData)", SqlTemplateRegistry.HelperDataProbe, SqlTemplateRegistry.HelperDataNoRow, SqlTemplateRegistry.HelperDataRow, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x27, 0x03, "SqlTemplate(0x27/03 MuunPeriodDelete)", SqlTemplateRegistry.MuunPeriodDelete, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x75, 0x02, "SqlTemplate(0x75/02 ArtifactDelete)", SqlTemplateRegistry.ArtifactDelete2, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x75, 0x03, "SqlTemplate(0x75/03 ArtifactInsert)", SqlTemplateRegistry.ArtifactInsert, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x75, 0x04, "SqlTemplate(0x75/04 ArtifactSlotMove)", SqlTemplateRegistry.ArtifactSlotMove, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x75, 0x07, "SqlTemplate(0x75/07 WingCoreDelete)", SqlTemplateRegistry.WingCoreDelete, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0x77, 0x07, "SqlTemplate(0x77/07 LabyrinthClearLog)", SqlTemplateRegistry.LabyrinthClearLog, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0xE8, 0x01, "SqlTemplate(0xE8/01 PeriodBuffInsert)", SqlTemplateRegistry.PeriodBuffInsert, _log, _dbFactory, _options));
        _dispatcher.Register(new SqlSubTemplateHandler(0xE8, 0x02, "SqlTemplate(0xE8/02 PeriodBuffDelete)", SqlTemplateRegistry.PeriodBuffDelete, _log, _dbFactory, _options));
        _dispatcher.Register(new CCharCtlCodeHandler(_log, _dbFactory, _options));         // 0x0F/02 CtlCode 置位+32B 回包
        _dispatcher.Register(new CThirdQuestHandler(_log, _dbFactory, _options));          // 0x0F/06 ThirdQuest 读→0xFD/31
        _dispatcher.Register(new CMuRummyCardLoadHandler(_log, _dbFactory, _options));     // 0x12/30 MuRummyCard 27 槽循环
        _dispatcher.Register(new CCashShopInvInsertHandler(_log, _dbFactory, _options));   // 0x18/32 CashShopInventory 条件账号+f64
        _dispatcher.Register(new CCashShopPeriodicItemHandler(_log, _dbFactory, _options));// 0x18/34 周期道具循环 upsert
        _dispatcher.Register(new CMuunPeriodItemHandler(_log, _dbFactory, _options));      // 0x27/02 Muun 周期道具循环 upsert
        _dispatcher.Register(new CArtifactSaveHandler(_log, _dbFactory, _options));        // 0x75/01 Artifact DELETE+循环 INSERT
        // 0xF8 亚卡战场族（2026-09-14，B 档 20 项）：证据 = 主分发器 case 0xF8 → 20 sub 函数
        //   （底稿 _arca_subs.c / _arca_helpers.c）。回包 sub 常量 0x00F800XX 打包在 [6..9]，
        //   ⚠ 0x54 的回包 sub 是 0x2B（与 0x2A 查询同应答码）。广播 5 项沿用 0x80 族委托约定。
        _dispatcher.Register(new CArcaGuildJoinSelectHandler(_log, _dbFactory, _options));    // 0xF8/2A → 2B
        _dispatcher.Register(new CArcaGuildJoinInsertHandler(_log, _dbFactory, _options));    // 0xF8/30 → 31
        _dispatcher.Register(new CArcaGuildMemberJoinHandler(_log, _dbFactory, _options));    // 0xF8/32 → 33
        _dispatcher.Register(new CArcaMemberEnterHandler(_log, _dbFactory, _options));        // 0xF8/34 → 35
        _dispatcher.Register(new CArcaWinGuildInsertHandler(_log, _dbFactory, _options, BroadcastDevsFrameToGroupAsync)); // 0xF8/38 → 3A 按 req[12..13] 组播
        _dispatcher.Register(new CArcaGuildGroupNumHandler(_log, _dbFactory, _options));      // 0xF8/3B → 3C
        _dispatcher.Register(new CArcaInfoDeleteHandler(_log, _dbFactory, _options));         // 0xF8/3D 不回包
        _dispatcher.Register(new CArcaJoinMemberUnderHandler(_log, _dbFactory, _options, BroadcastDevsFrameToGroupAsync)); // 0xF8/41 → 42 按 req[10..11] 组播
        _dispatcher.Register(new CArcaMinGuildCancelHandler(_log, _dbFactory, _options, BroadcastDevsFrameToGroupAsync));  // 0xF8/43 → 44 按 req[12..13] 组播
        _dispatcher.Register(new CArcaRegisteredMemberCntHandler(_log, _dbFactory, _options)); // 0xF8/45 → 46
        _dispatcher.Register(new CArcaCancelRelayHandler(_log, _options, BroadcastDevsFrameToGroupAsync));   // 0xF8/47 → 48 按 req[10..11] 组播
        _dispatcher.Register(new CArcaCancelRelay2Handler(_log, _options, BroadcastDevsFrameToGroupAsync));  // 0xF8/4B → 4C 按 req[10..11] 组播
        _dispatcher.Register(new CArcaMarkCntSelectHandler(_log, _dbFactory, _options));      // 0xF8/4D → 4E（失败也回 -2）
        _dispatcher.Register(new CArcaMarkRegHandler(_log, _dbFactory, _options));            // 0xF8/4F → 50（成功不回）
        _dispatcher.Register(new CArcaMarkRankHandler(_log, _dbFactory, _options));           // 0xF8/51 → 52 120B
        _dispatcher.Register(new CArcaMarkRegDelHandler(_log, _dbFactory, _options));         // 0xF8/53 不回包
        _dispatcher.Register(new CArcaIsTopRankHandler(_log, _dbFactory, _options));          // 0xF8/54 → 2B 恒回包
        _dispatcher.Register(new CArcaGuildMarkAllDelHandler(_log, _dbFactory, _options));    // 0xF8/57 不回包
        _dispatcher.Register(new CArcaAllMarkCntHandler(_log, _dbFactory, _options));         // 0xF8/FB → FC 250×16B
        _dispatcher.Register(new CArcaAllJoinUserHandler(_log, _dbFactory, _options));        // 0xF8/E5 → E5 200×28B
        // 0xFB 幻影寺联赛族（2026-09-14，B 档 10 项 + 主档外 0xAC）：case 0xFB 按 pkt[6] 分流，
        //   证据 = 内联 case + 5 helper（底稿 .ida-mcp/_case_0xFB_ITL.c / _itl_helpers.c）。
        //   回包头常量 0x007D00XX → [8]=0x7D：出站帧清算抓到的 head=0x7D 未知帧由此消灭。
        _dispatcher.Register(new CITLGuildPointSaveHandler(_log, _dbFactory, _options));    // 0xFB/A1 不回包
        _dispatcher.Register(new CITLUserPointSaveHandler(_log, _dbFactory, _options));     // 0xFB/A2 不回包
        _dispatcher.Register(new CITLGuildEnterCountHandler(_log, _dbFactory, _options));   // 0xFB/A4 不回包
        _dispatcher.Register(new CITLRenewGuildRankHandler(_log, _dbFactory, _options));    // 0xFB/A5 不回包
        _dispatcher.Register(new CITLGuildRankHandler(_log, _dbFactory, _options));         // 0xFB/A6 → 0x7D/01
        _dispatcher.Register(new CITLTournamentHandler(_log, _dbFactory, _options));        // 0xFB/A7 → 0x7D/02
        _dispatcher.Register(new CITLRewardRenewHandler(_log, _dbFactory, _options));       // 0xFB/A8 不回包
        _dispatcher.Register(new CITLGetRewardListHandler(_log, _dbFactory, _options));     // 0xFB/A9 → 0x7D/09
        _dispatcher.Register(new CITLGiveRewardHandler(_log, _dbFactory, _options));        // 0xFB/AA 不回包
        _dispatcher.Register(new CITLGuildCntHandler(_log, _dbFactory, _options));          // 0xFB/AB → 0x7D/04 恒回包
        _dispatcher.Register(new CITLUserEnterCntHandler(_log, _dbFactory, _options));      // 0xFB/AC → 0x7D/05 恒回包（主档外）
        // 0xFC 恶魔广场最终战缺口批（2026-09-14，B 档 6 项；0x03/0x05 已由 CDevilSquareFinalHandler 覆盖）：
        //   证据 = 内联 case + 2 sub 函数（底稿 .ida-mcp/_case_0xFC.c / _dsf_subs.c）。回包头 = 0xFC（与请求同码）。
        _dispatcher.Register(new CDSFCanPartyEnterHandler(_log, _dbFactory, _options));     // 0xFC/00 → 00 恒回包 20B
        _dispatcher.Register(new CDSFDeprecatedStubHandler(0x01, "GD_DSF_SaveUserPoint DONT USE.", _log, _options));   // 0xFC/01 原版废弃
        _dispatcher.Register(new CDSFUpdatePartyPointHandler(_log, _dbFactory, _options));  // 0xFC/02 不回包
        _dispatcher.Register(new CDSFDeprecatedStubHandler(0x04, "GD_DSF_TodayPartyRank DONT USE.", _log, _options));  // 0xFC/04 原版废弃
        _dispatcher.Register(new CDSFDeprecatedStubHandler(0x06, "GD_DSF_InsertRewardUser DONT USE.", _log, _options)); // 0xFC/06 原版废弃
        _dispatcher.Register(new CDSFGetRewardHandler(_log, _dbFactory, _options));         // 0xFC/07 → 07 恒回包 20B
        // 尾批（2026-09-14，B 残留 5 + A 档 0x71）：证据 = case 0xBC/0xE7/0x71 + helper
        //   （底稿 .ida-mcp/_case_0xBC.c / _hunt_subs.c / _x71_helpers.c）。0xBC/11·12 已由 CLoginNotifyHandler 覆盖。
        _dispatcher.Register(new CHuntingRecordLoadHandler(_log, _dbFactory, _options));      // 0xBC/10 → 0A 88×n
        _dispatcher.Register(new CHuntingRecordUserOpenSaveHandler(_log, _dbFactory, _options)); // 0xBC/13 不回包
        _dispatcher.Register(new CHuntingRecordLoadCurrentHandler(_log, _dbFactory, _options)); // 0xBC/14 → 0D 104B
        _dispatcher.Register(new CHuntingRecordDeleteHandler(_log, _dbFactory, _options));    // 0xBC/15 不回包
        _dispatcher.Register(new CBattleCoreE7BroadcastHandler(_log, _options));              // 0xE7/08 → 08 28B（无 SQL）
        // ★ 2026-10-25（P1-3）：0x71 删除判据升级为原版全 dword `value[32..35] == (ServerCode<<16|userIndex)`，
        //   故必须注入与 0x70 写侧同一个 ServerCode 反查面（否则高字恒 0 = 退回"只比低字"的误删形态）。
        _dispatcher.Register(new COfflineDataMapHandler(_log, _options, serverCodeOf: ServerCodeOf)); // 0x71 内存 map 查删（无 SQL 无回包）
        // 深挖批（2026-09-15，剩余缺口收尾 6 项）：证据 = case 0xFD/0x17/0x18/0x0A/0x72 全文 + 目标函数
        //   （底稿 .ida-mcp/_fd2072_subs.c / _h17_34.c）。详见 CDeepDiveHandlers.cs 类注释。
        // ★ 2026-10-24（P1-8/P1-9）：0xFD/20·21 改走 20 槽定向发送（原版单台 GS；找不到不发），
        //   不再退化成全广播 —— 0xFD/20 按 ServerCode 查槽表、0xFD/21 按 req[16..17] 槽号直取。
        _dispatcher.Register(new CNotifyServerRelayHandler(_log, _options,
            (frame, head, sub, serverCode, ct) => SendToServerCodeAsync(frame, head, sub, serverCode, ct),
            connectionId => _slots.FindSlotByConnection(connectionId)));                     // 0xFD/20 → 20 同码 20B 定向
        _dispatcher.Register(new CNotifyServerBigRelayHandler(_log, _options,
            (frame, head, sub, slot, ct) => SendToSlotAsync(frame, head, sub, slot, ct)));    // 0xFD/21 → 21 同码 4224B 定向
        _dispatcher.Register(new CBadNameMapHandler(_log, _options));                          // 0x17/34 敏感名内存 map + 20B 回包
        _dispatcher.Register(new CCashShopInvDeleteHandler(_log, _dbFactory, _options));       // 0x18/33 CashShopInventory 删除（不回包）
        _dispatcher.Register(new CCheckTextSyntaxHandler(_log, _options));                     // 0x0A 名字校验 48B 回包
        _dispatcher.Register(new COfflineDataQueryHandler(_log, _options, BroadcastDevsFrameAsync, SendToServerCodeAsync));      // 0x72 → 20 120B + 命中后按 ServerCode 定向单 GS（F 轮 P1-3）
        _dispatcher.Register(new CQueryManagerHandler(_log, _options, SendToServerCodeAsync));                        // 0x28 head 级内部分支：名字注册表 11 sub CRUD（IDA MCP 定案；F 轮起 0x28/06 成功后按 ServerCode 定向 64B 通知）
        // 收官批（2026-09-15）：最后 6 个有真实行为的未覆盖项
        _dispatcher.Register(new CGlobalBroadcast1EHandler(_log, _options, BroadcastDevsFrameAsync));   // 0x1E 全服广播 20B
        _dispatcher.Register(new CGlobalBroadcast20Handler(_log, _options, BroadcastDevsFrameAsync));   // 0x20 全服广播 120B
        _dispatcher.Register(new CGlobalNoticeHandler(_log, _options, BroadcastDevsFrameAsync));        // 0x21 全服公告变长 164+n(≤2048)
        _dispatcher.Register(new CSiegeGuildUnionInfoHandler(_log, _dbFactory, _options));              // 0x86 WZ_CS_GetCsGuildUnionInfo
        _dispatcher.Register(new CGuildMemberBuffDeleteHandler(_log, _dbFactory, _options));            // 0xE8/05 WZ_GuildMemberBuffDelete
        _dispatcher.Register(new CGuildPeriodBuffInsertHandler(_log, _dbFactory, _options));            // 0xE8/04 公会全员 PeriodBuffInsert(DB 等价名册) —— B 档清零
        // ★2026-10-25（P2-6）：5 个 FeatureRepository 零 handler 消费（死抽象，登记在案）——
        //   旧日志按 `AccountLockout is not null ? 5 : 0` 恒报 5，易误读成"已接线 5 个"；改双读数。
        _log.Info($"[Dispatcher] skeleton ready: {_dispatcher.RegisteredCount} handlers, conflicts={_dispatcher.ConflictCount}, captureOnly={_options.CaptureOnly}, featureRepos=5(instantiated)/0(consumed-by-handlers)");
        foreach (string conflict in _dispatcher.Conflicts)
        {
            _log.Warn($"[Dispatcher] 注册表冲突: {conflict}");
        }
    }

    public int BoundPort { get; private set; }
    public HeadCensus Census => _census;
    public int ServerCount => _servers.Count;

    /// <summary>
    /// 原版 <c>qword_1401B6550</c> 等价物：head 0xFF 且 sub∈{FE,FF} 的累计帧数（GAP-2）。
    /// 原版无读者 ⇒ 生产面无行为依赖，仅供台架/诊断观测；⚠ 是**进程级**计数，不是业务计数。
    /// </summary>
    public long UnknownHeadCounter => CUnknownHeadCounterHandler.Count;

    /// <summary>
    /// 启动期 DB 探针（U 轮 2026-10-25，P0-2）：<see cref="_dbFactory"/> 建好后试连一次并立刻释放。
    /// <para><b>契约</b>：</para>
    /// <list type="bullet">
    ///   <item><c>CaptureOnly=1</c> ⇒ 返回 <c>skipped</c>（NullDbConnectionFactory 不连库，也不该被探）。</item>
    ///   <item>连通 ⇒ <c>ok</c>，日志 <c>[DB] probe OK (dsn=… / driver=… server=…)</c>（无凭据）。</item>
    ///   <item>失败 ⇒ <c>failed</c>，日志 WARN 一行原因 + 处置指引，**不抛**（原版语义：逐语句报错继续跑，
    ///     见壳内各 handler 的 SQLExec 失败只打日志）；绝不终止进程。</item>
    /// </list>
    /// </summary>
    private string ProbeDatabase(IDbConnectionFactory factory, DataServerOptions options)
    {
        if (options.CaptureOnly)
        {
            return "skipped";
        }

        try
        {
            using IDbConnection conn = factory.Create();
            _log.Info($"[DB] probe OK ({Repositories.DbConnectionString.Describe(options)})");
            // V-07 空库首启观测（2026-11-04）：连通 ≠ 交付库。原版启动期一条 SQL 都不发
            // （`sub_14001E890` = `ds_all_functions.c:21216-21478`，其中 SELECT/EXEC 计数为 0，
            // 唯一的 fail-closed 链是 :21286 的 `FUN_140008ba0()`＝AllowableIpList.txt 装载失败才终止）
            // ⇒ 空库照样启动、照样监听，之后逐语句报 42S02。我方保持同一方向：**只观测、不改判、绝不终止**，
            //   probe 状态照旧返回 ok（`dbProbe=` 字段的取值集合不因本行变化）。
            try
            {
                using var count = conn.CreateCommand();
                count.CommandText = "SELECT COUNT_BIG(*) FROM sys.tables";
                long tables = Convert.ToInt64(count.ExecuteScalar() ?? 0L);
                if (tables == 0)
                    _log.Warn($"[DB] 目标库表数=0（{Repositories.DbConnectionString.Describe(options)}）"
                        + "：连通正常但库是空的 ⇒ 每条业务 SQL 都会报 42S02 对象名无效；"
                        + "原版同向（启动不校验 schema、不建表、不终止），请还原发行备份或把 DbDatabase 指向交付库。");
                else
                    _log.Info($"[DB] probe tables={tables}");
            }
            catch (Exception ex)
            {
                _log.Info($"[DB] probe schema count skipped: {ex.GetType().Name}");
            }

            return "ok";
        }
        catch (Exception ex)
        {
            _log.Warn($"[DB] probe FAILED: {ex.GetType().Name}: {ex.Message}" +
                      "（所有写支将逐包失败；修 DbServer/DbDatabase/凭据，或改回 CaptureOnly=1）");
            return "failed";
        }
    }

    /// <summary>
    /// ini 里的相对路径按 exe BaseDirectory 解析；原样不存在时回退到部署布局
    /// <c>BaseDirectory/Data/Item/&lt;文件名&gt;</c>（只换目录，不换文件名）。
    /// </summary>
    private static string ResolveDataPath(string configured)
    {
        string direct = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured);
        if (File.Exists(direct))
        {
            return direct;
        }

        string fallback = Path.Combine(AppContext.BaseDirectory, "Data", "Item", Path.GetFileName(configured));
        return File.Exists(fallback) ? fallback : direct;
    }

    /// <summary>
    /// BattlePassPath 解析（P2-10）：原样（相对 BaseDirectory）→ 回退
    /// <c>BaseDirectory/Data/Event/BattlePass/&lt;文件名&gt;</c>（主侧部署布局，csproj 复制）。
    /// </summary>
    private static string ResolveBattlePassPath(string configured)
    {
        string direct = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured);
        if (File.Exists(direct))
        {
            return direct;
        }

        string fallback = Path.Combine(AppContext.BaseDirectory, "Data", "Event", "BattlePass", Path.GetFileName(configured));
        return File.Exists(fallback) ? fallback : direct;
    }

    /// <summary>注册表里被静默覆盖的次数；0 = 自洽。集成测试以此为回归护栏。</summary>
    public int DispatcherConflictCount => _dispatcher.ConflictCount;

    /// <summary>某 (head,sub) 是否有 handler（sub 传 null 查 head 级）。</summary>
    public bool IsHandlerRegistered(byte head, byte? sub) => _dispatcher.IsRegistered(head, sub);

    public IReadOnlyList<DispatchRegistration> DispatchInventory => _dispatcher.SnapshotRegistrations();

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        lock (_lifecycleSync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_runCompletion is not null) throw new InvalidOperationException("DataServerHost can only be run once.");
            _runCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        try { await RunCoreAsync(lifetime.Token).ConfigureAwait(false); }
        finally { _runCompletion.TrySetResult(); }
    }

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task statusLoop = Task.CompletedTask, dropLimitLoop = Task.CompletedTask,
            battlePassLoop = Task.CompletedTask, weeklyRollLoop = Task.CompletedTask,
            guildCacheLoad = Task.CompletedTask;
        try
        {
            _listener = new TcpListener(IPAddress.Any, _options.ListenPort);
            _listener.Start(backlog: 128);
            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _log.Info($"[SocketManager] Server started at port [{BoundPort}]");

            _statusPath = Path.Combine(AppContext.BaseDirectory, "runtime", "status.json");
            Directory.CreateDirectory(Path.GetDirectoryName(_statusPath)!);
            WriteStatus("running");
            // 启动面一行自洽（U 轮 2026-10-25）：
            //  · allow-ip 由"计数"改成**逐条 IP 明细**（原 `allow-ip=0` 无法判断是"没配"还是"配了没装载"）；
            //  · db= 是**脱敏后**的连接串（PWD=*** ，口令绝不出现在日志），dbProbe 是启动探针结论；
            //  · dbPath 说明当前连接串路径（dsn=… 兼容模式 / driver=…+server=… 原版形态）。
            _log.Info($"mode={(_options.CaptureOnly ? "capture-only" : "live")} " +
                      $"allow-ip=[{string.Join(", ", _ipAllowList.Items)}] use-control-ip={_options.UseControlIp} " +
                      $"symbols={_options.EnableSymbolsOnName} odbc={_options.OdbcDsn} handlers={_dispatcher.RegisteredCount} " +
                      $"db={Repositories.DbConnectionString.Redact(_dbFactory.ConnectionString)} dbProbe={_dbProbe} " +
                      $"dbPath={Repositories.DbConnectionString.Describe(_options)}");


            statusLoop = StatusLoopAsync(lifetime.Token);
            dropLimitLoop = ItemDropLimitLoopAsync(lifetime.Token);
            battlePassLoop = BattlePassLoopAsync(lifetime.Token);
            // WM_TIMER(100) 五支（实例在构造期建，注册腿共享它的首拍门）：
            // MSConverter/IGRenewal 周滚动 + 日清族 + Labyrinth 联赛 + CustomReward 日删。
            weeklyRollLoop = _weeklyRolls.RunAsync(lifetime.Token);
            // 公会内存表装载腿（原版 = init 期直接调 FUN_1400481E0 的 select_Guild）：
            // 0x28 浏览行尾 dword（原版公会记录 +0x84 = 成员等级均值）的生产者在这条腿上，
            // 装载失败不致命 —— GuildRegistry 自带 10s 退避，行尾取值确定性落 0。
            guildCacheLoad = _guildRegistry.EnsureLoadedAsync(_dbFactory, _log, lifetime.Token);
            while (!lifetime.Token.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(lifetime.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (lifetime.Token.IsCancellationRequested) { break; }
                TrackClient(client, lifetime.Token);
            }
        }
        finally
        {
            lifetime.Cancel();
            _listener?.Stop();
            // Accept has stopped. Its task is the sole owner of this shutdown snapshot.
            foreach (ServerConnection connection in _connections.Values.ToArray()) connection.Client.Dispose();
            Task[] tasks = _connectionTasks.Values.ToArray();
            if (tasks.Length > 0)
            {
                // Do not release the host/log while handlers still use them.
                try { await Task.WhenAll(tasks).ConfigureAwait(false); }
                catch (Exception exception) { _log.Warn($"Connection shutdown: {exception.GetType().Name}"); }
            }
            try { await statusLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
            try { await dropLimitLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
            try { await battlePassLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
            try { await weeklyRollLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
            try { await guildCacheLoad.ConfigureAwait(false); } catch (OperationCanceledException) { }
            WriteStatus("stopped");
            DumpCensus();
            _log.Info("DataServer stopped.");
        }
    }

    private void TrackClient(TcpClient client, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || _connections.Count >= _options.MaxConnections)
        {
            client.Dispose();
            return;
        }
        // 单调任务键（审查 P2）：不用 _connectionTasks.Count —— 任务结束后字典留空洞，
        // 数量再次相等时新任务会覆盖仍在运行的任务项。
        int taskId = Interlocked.Increment(ref _nextTaskId);
        int id = Interlocked.Increment(ref _nextConnectionId);
        var connection = new ServerConnection(id, client);
        _connections[id] = connection;
        Task task = HandleConnectionAsync(connection, cancellationToken);
        _connectionTasks[taskId] = task;
        _ = task.ContinueWith(completedTask => { _ = completedTask; _connectionTasks.TryRemove(taskId, out _); _connections.TryRemove(id, out _); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task HandleConnectionAsync(ServerConnection connection, CancellationToken cancellationToken)
    {
        IPAddress address = connection.RemoteAddress;
        if (_options.UseControlIp && !_ipAllowList.IsAllowed(address.ToString()))
        {
            _log.Warn($"[IP control] rejected unauthorized address {address}");
            connection.Client.Dispose();
            return;
        }
        connection.Client.NoDelay = true;
        _log.Info($"[ServerManager][{connection.Id}] AddServer ({connection.RemoteEndPoint})");
        WriteStatus("running");
        var receiveBuffer = new byte[32 * 1024];
        using var registrationDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        registrationDeadline.CancelAfter(TimeSpan.FromSeconds(_options.RegistrationTimeoutSeconds));
        try
        {
            NetworkStream stream = connection.Client.GetStream();
            while (!cancellationToken.IsCancellationRequested)
            {
                // Absolute deadline from accept; fragmented traffic cannot keep an unregistered socket alive.
                bool registered = _servers.ContainsKey(connection.Id);
                CancellationToken readToken = registered ? cancellationToken : registrationDeadline.Token;
                CancellationTokenSource? idleCts = null;
                CancellationToken waitToken = readToken;
                if (registered && _options.IdleTimeoutSeconds > 0)
                {
                    idleCts = CancellationTokenSource.CreateLinkedTokenSource(readToken);
                    idleCts.CancelAfter(TimeSpan.FromSeconds(_options.IdleTimeoutSeconds));
                    waitToken = idleCts.Token;
                }
                int received;
                try
                {
                    received = await stream.ReadAsync(receiveBuffer, waitToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!readToken.IsCancellationRequested)
                {
                    _log.Warn($"[ServerManager][{connection.Id}] idle timeout ({_options.IdleTimeoutSeconds}s) → close");
                    return;
                }
                finally
                {
                    idleCts?.Dispose();
                }
                if (received == 0) return;
                connection.Decoder.Append(receiveBuffer.AsSpan(0, received));
                while (connection.Decoder.TryRead(out MuPacketFrame? frame))
                {
                    if (frame is null) continue;
                    byte[] raw = frame.Raw;
                    _log.Packet($"conn={connection.Id} endpoint={connection.RemoteEndPoint} header=0x{(byte)frame.Header:X2} head=0x{frame.HeadCode:X2} size={frame.Size} hex={frame.ToHex(512)}");
                    try
                    {
                        await _dispatcher.DispatchAsync(raw, connection, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // 隔离单个帧的处理异常: 记日志继续, 绝不让一个 handler 的错误杀掉 GS 连接(实机 17:56 教训)
                        _log.Warn($"[Dispatch] conn={connection.Id} head=0x{frame.HeadCode:X2} frame error (isolated): {ex.Message}");
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (OperationCanceledException) when (registrationDeadline.IsCancellationRequested)
        { _log.Warn($"[Receive] conn={connection.Id} registration deadline exceeded"); }
        catch (Exception exception) when (exception is IOException or SocketException or InvalidDataException or ObjectDisposedException) { _log.Warn($"[Receive] conn={connection.Id} {exception.GetType().Name}: {exception.Message}"); }
        finally
        {
            _servers.TryRemove(connection.Id, out _);
            _slots.Remove(connection.Id);
            SessionStore.Drop(connection.Id);
            // 0x28 的名字缓存（map A/B）寿命 = 注册它的 GS 会话；原版在会话结束时就收回
            // （★2026-11-02 `28-browse-one` A/B 定案：同会话内条目在、换会话查不到）。
            int droppedNames = CQueryManagerHandler.DropSession(connection.Id);
            _log.Info($"[ServerManager][{connection.Id}] DelServer namesDropped={droppedNames}");
            connection.Client.Dispose();
            WriteStatus("running");
        }
    }

    private async Task StatusLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try { while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false)) WriteStatus("running"); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    /// <summary>
    /// ItemDropLimit 的按周清零（原版 <c>sub_14001E890</c> 的 10s 块）：
    /// <c>DayOfWeek == tm_wday+1</c> 且今日未清 ⇒ <c>UPDATE … SET DropCount=0 WHERE DropType=?</c>。
    /// capture-first 模式不写库（与全仓口径一致），条数/日志照打。
    /// </summary>
    private async Task ItemDropLimitLoopAsync(CancellationToken cancellationToken)
    {
        if (!_itemDropLimit.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (_options.CaptureOnly)
                {
                    continue;
                }
                try
                {
                    using IDbConnection conn = _dbFactory.Create();
                    await _itemDropLimit.ResetDueAsync(conn, DateTime.Now, _log, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[ItemDropLimit] reset loop error: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    /// <summary>
    /// BattlePass 调度器（原版 <c>sub_140010DB0</c> 的 10s 块 + <c>sub_140011100</c> 的装载期补行）。
    ///
    /// <para><b>首拍 = 装载期</b>（<c>sub_140011100</c>）：若此刻已有严格激活季，直接把三字段写进运行态并
    /// <c>SELECT * FROM BattlePassSchedule WHERE BattlePassID=%d</c>，**执行失败或无行**才
    /// <c>INSERT INTO BattlePassSchedule (BattlePassID,tStartDate,tEndDate) VALUES (%d,%d,%d)</c>。
    /// 装载期不广播（原版该函数无发送器调用）。</para>
    ///
    /// <para><b>后续每拍</b>（<c>sub_140010DB0</c>）判据取自 <see cref="BattlePassSchedule.Decide"/>：
    /// ① 激活季 ID 变化 ⇒ 先用**旧 ID** <c>UPDATE BattlePassDailyMissionInfo SET MissionStatus=0,
    /// MissionRequiereCount=0,MissionRepeatCount=0,StartDate=GETDATE() WHERE ID=%d</c>，再落新状态、
    /// INSERT 季行、广播 <c>0x90/02</c> 事件 <b>1</b>、清空闲标志；
    /// ② 无激活季且空闲帧未发过 ⇒ 广播事件 <b>2</b>（字段取**当前状态原值**，原版取自
    /// <c>a1+0x20/+0x48/+0x70</c>），置标志后不再重复；
    /// ③ 其余一律不写库、不广播。</para>
    ///
    /// <para>注册推送走 <see cref="BattlePassSchedule.Resolve"/>（粘性，事件号 0），与本循环的运行态互不影响。
    /// 档未加载成功（<see cref="BattlePassSchedule.LoadError"/> 非空）时整条循环不启动 ——
    /// 宁可不发，也不臆造季号。capture-only 模式不写库、不广播（与 <see cref="ItemDropLimitLoopAsync"/> 同口径）。</para>
    /// </summary>
    private async Task BattlePassLoopAsync(CancellationToken cancellationToken)
    {
        if (_battlePassSchedule.LoadError is not null)
        {
            _log.Warn($"[BattlePass] scheduler disabled: schedule not loaded ({_battlePassSchedule.LoadError})");
            return;
        }
        // 根开关（P1-7，2026-10-24）：原版每季处理前查一次按名开关（:11801 写 / :12042 读，
        // 为 0 则整段跳过）。开关 = BattlePass.xml 根元素 Enabled 属性（部署文件实证 "1" 开）。
        // 关闭时调度器静默停摆 —— 不开季、不广播事件 1/2（原版同向）。
        if (!_battlePassSchedule.RootEnabled)
        {
            _log.Warn("[BattlePass] scheduler disabled: root switch Enabled!=1 in BattlePass.xml");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        bool initialised = false;
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (_options.CaptureOnly)
                {
                    continue;
                }

                try
                {
                    DateTime now = DateTime.Now;
                    if (!initialised)
                    {
                        initialised = true;
                        if (_battlePassSchedule.TryGetActive(now, out BattlePassState startup))
                        {
                            _battlePassState = startup;
                            _log.Info($"[BattlePass][InitBattlePass] BattlePassID={startup.Id} " +
                                      $"start={startup.StartDate} end={startup.EndDate}");
                            using IDbConnection init = _dbFactory.Create();
                            await EnsureScheduleRowAsync(init, startup, cancellationToken).ConfigureAwait(false);
                        }
                        continue;   // 装载期不广播（原版 sub_140011100 无发送器调用）
                    }

                    BattlePassEvent kind = _battlePassSchedule.Decide(
                        _battlePassState, _battlePassIdleBroadcastSent, now, out BattlePassState emit);
                    if (kind == BattlePassEvent.None)
                    {
                        continue;
                    }

                    using IDbConnection conn = _dbFactory.Create();
                    if (kind == BattlePassEvent.SeasonStart)
                    {
                        await ResetSeasonMissionsAsync(conn, _battlePassState.Id, cancellationToken)
                            .ConfigureAwait(false);
                        _battlePassState = emit with { EventNumber = 0 };
                        await EnsureScheduleRowAsync(conn, _battlePassState, cancellationToken).ConfigureAwait(false);
                        _battlePassIdleBroadcastSent = false;
                        _log.Info($"[BattlePass] season switch -> id={emit.Id} start={emit.StartDate} end={emit.EndDate} " +
                                  $"(cleared missions of old id, inserted schedule row, broadcast event 1)");
                    }
                    else
                    {
                        _battlePassIdleBroadcastSent = true;
                        _log.Info($"[BattlePass] no active season ⇒ broadcast event 2 (id={emit.Id} " +
                                  $"start={emit.StartDate} end={emit.EndDate})");
                    }

                    await BroadcastDevsFrameAsync(
                        RegistrationPushFrames.BuildBattlePassFrame(emit), 0x90, 0x02, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Warn($"[BattlePass] schedule loop error: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    /// <summary>
    /// 原版 <c>sub_140011100</c>：<c>SELECT * FROM BattlePassSchedule WHERE BattlePassID=%d</c> 执行失败
    /// **或**无行 ⇒ 同一支 <c>INSERT INTO BattlePassSchedule (BattlePassID,tStartDate,tEndDate)</c>。
    /// 两支合并是伪码原样（<c>if (cVar4 == 0 || sVar5 == 100)</c>），不是我方加的兜底。
    /// </summary>
    private async Task EnsureScheduleRowAsync(IDbConnection conn, BattlePassState state, CancellationToken ct)
    {
        (int id, long start, long end) = BattlePassSchedule.ScheduleRow(state);
        bool rowPresent = false;
        try
        {
            using var sel = (OdbcCommand)conn.CreateCommand();
            sel.CommandText = "SELECT * FROM BattlePassSchedule WHERE BattlePassID=?";
            sel.Parameters.Add(new OdbcParameter("@id", OdbcType.Int) { Value = id });
            using var rdr = await sel.ExecuteReaderAsync(ct).ConfigureAwait(false);
            rowPresent = await rdr.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"[BattlePass] schedule SELECT failed (id={id}): {ex.Message}");
        }

        if (rowPresent)
        {
            return;
        }

        using var ins = (OdbcCommand)conn.CreateCommand();
        ins.CommandText = "INSERT INTO BattlePassSchedule (BattlePassID,tStartDate,tEndDate) VALUES (?,?,?)";
        ins.Parameters.Add(new OdbcParameter("@id", OdbcType.Int) { Value = id });
        ins.Parameters.Add(new OdbcParameter("@s", OdbcType.BigInt) { Value = start });
        ins.Parameters.Add(new OdbcParameter("@e", OdbcType.BigInt) { Value = end });
        await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        _log.Info($"[BattlePass] BattlePassSchedule row inserted id={id} start={start} end={end}");
    }

    /// <summary>原版 <c>sub_140010DB0</c> 开季支：清**旧季**（切换前的 ID）的每日任务水位。</summary>
    private async Task ResetSeasonMissionsAsync(IDbConnection conn, uint oldId, CancellationToken ct)
    {
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText =
            "UPDATE BattlePassDailyMissionInfo SET MissionStatus=0,MissionRequiereCount=0," +
            "MissionRepeatCount=0,StartDate=GETDATE() WHERE ID=?";
        cmd.Parameters.Add(new OdbcParameter("@id", OdbcType.Int) { Value = unchecked((int)oldId) });
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private void DumpCensus()
    {
        if (_census.TotalPackets == 0) return;
        _log.Info($"[Census] total packets={_census.TotalPackets} distinct head/sub pairs={_census.DistinctHeads}");
        foreach (KeyValuePair<string, long> pair in _census.Snapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal))
            _log.Info($"[Census] {pair.Key} count={pair.Value}");
    }

    private void WriteStatus(string state)
    {
        if (_statusPath is null) return;
        try
        {
            // dbProbe（U 轮 2026-10-25）：ok / failed / skipped —— 面板无需翻日志即可判"库通没通"。
            var status = new { state, pid = Environment.ProcessId, port = BoundPort, captureOnly = _options.CaptureOnly, dbProbe = _dbProbe, serverCount = _servers.Count, censusPackets = _census.TotalPackets, censusDistinctHeads = _census.DistinctHeads, dispatcherHandlers = _dispatcher.RegisteredCount, dispatcherConflicts = _dispatcher.ConflictCount, updatedUtc = DateTime.UtcNow };

            string json = JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true });
            string temp = _statusPath + "." + Environment.ProcessId + ".tmp";
            lock (_statusSync)
            {
                // 先写临时文件再原子替换：外部轮询不会读到截断/半截 JSON。
                File.WriteAllText(temp, json);
                File.Move(temp, _statusPath, overwrite: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public async ValueTask DisposeAsync()
    {
        Task completion;
        lock (_lifecycleSync)
        {
            if (!_disposed)
            {
                _disposed = true;
                _shutdown.Cancel();
            }
            completion = _runCompletion?.Task ?? Task.CompletedTask;
        }
        await completion.ConfigureAwait(false);
    }
}

internal sealed class IpAllowList
{
    private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);
    public int Count => _allowed.Count;

    /// <summary>
    /// 逐条 IP 明细（U 轮 2026-10-25）：启动日志用它替代裸计数 ——
    /// `allow-ip=0` 分不清"没配 / 文件里只有计数头 / 装载了但被 Trim 坏"。
    /// 排序固定（序数忽略大小写），便于跨次启动 diff。
    /// </summary>
    public IReadOnlyList<string> Items =>
        _allowed.OrderBy(ip => ip, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>UseControlIP = false 时的空表（宿主不查它）。</summary>
    public static IpAllowList Disabled() => new();

    /// <summary>
    /// 装载准入白名单（P1-3，2026-10-24 立；★ 2026-11-05 解析口径收口）。
    /// <para><b>★ 2026-11-05 起解析改走 <see cref="AccessListScript"/>（原生 CMemScript 流式游标）</b>：
    /// DS 与 JS <b>共用同一张部署文件</b> <c>AllowableIpList.txt</c>，原生 DS 装载器
    /// <c>FUN_140008ba0</c> + 分词器 <c>FUN_140057110</c> 与 JS 二进制同引擎（同
    /// <c>0x3ff640000000000</c> 数字起始掩码 / 同 <c>//</c> 注释 / 同 0xFF EOF / 同 4 字节小写
    /// <c>end</c> 比较 / 块起始位看 (int) 值）。旧实现按裸行解析的四处口径放宽（OrdinalIgnoreCase
    /// 比 <c>end</c>、<c>;</c>/<c>#</c> 整行当注释丢弃、<c>Contains('.')</c> 让无引号 IP 入表放行、
    /// <c>Trim('"')</c> 收半截引号条目）全部收口 —— 同一份文件在 JS/DS 两侧从此得到同一放行集
    /// （P1 访问控制放宽同形缺陷，[联动台账 §13.8](../../文档/跨服联动缺陷台账_2026-10-26.md)）。
    /// 四条同形针见 <c>SelfTestBatchY</c>。</para>
    /// <para>部署文件首行计数头 <c>0</c>、IP 行带双引号、<c>end</c> 结束；块内 token 原样入库
    /// （带不带引号均可，原生同形）。装载失败 = 抛（宿主构造期终止进程 —— 原版
    /// <c>FUN_140008ba0</c> 失败链 <c>FUN_140066ca0</c> "Subroutine does not return"）；
    /// 装载成功但空表 ⇒ <see cref="IsAllowed"/> 恒 false（拒绝所有，原版查表不命中即拒）。</para>
    /// </summary>
    public static IpAllowList LoadOrThrow(string path, ServerLog log)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"[IP control] AllowableIpList 文件不存在: {path}（原版装载失败即终止进程；" +
                "请从原版部署目录拷贝，或在 DataServer.ini 设 UseControlIP=0 显式关闭准入控制）");
        }

        var list = new IpAllowList();
        try
        {
            // 原生 DS 分词器 FUN_140057110 同 JS 引擎 ⇒ 解析口径直接移植 JS 侧已取证的类。
            AccessListScript script = AccessListScript.Parse(File.ReadAllText(path));
            if (script.TryGetSection(0, out IReadOnlyList<string> tokens))
            {
                foreach (string token in tokens)
                {
                    if (token.Length > 0)
                    {
                        list._allowed.Add(token);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                   or ArgumentException)
        {
            throw new InvalidOperationException($"[IP control] AllowableIpList 读取失败: {path}: {ex.Message}", ex);
        }

        if (list._allowed.Count == 0)
        {
            log.Warn("[IP control] AllowableIpList 为空表 ⇒ 将拒绝所有连接（原版语义，非全放行）");
        }
        return list;
    }

    /// <summary>空表 ⇒ 恒 false（拒绝所有）。原版：装载到的表为空 = 查表不命中 = 拒绝。</summary>
    public bool IsAllowed(string address) => _allowed.Contains(address);
}

internal sealed class ServerConnection
{
    // 来自多个 GS 的广播可与本连接的请求回包同时写入；一个连接只能有一个帧写者。
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    public ServerConnection(int id, TcpClient client)
    {
        Id = id;
        Client = client;
        RemoteEndPoint = (IPEndPoint?)client.Client.RemoteEndPoint ?? new IPEndPoint(IPAddress.None, 0);
    }
    public int Id { get; }
    public TcpClient Client { get; }
    public IPEndPoint RemoteEndPoint { get; }
    public IPAddress RemoteAddress => RemoteEndPoint.Address;
    /// <summary>
    /// 收流解码器。上限 <b>0x80000</b> = 原版接收缓冲（一手伪码 <c>sub_14001D260</c>：
    /// <c>recv(sock, buf, 0x80000 - len, 0)</c>）。
    /// ⚠ 旧值 0x8000（32KB）偏小：C2/C4 的长度字段是 **16 位**（<c>len = pkt[1]&lt;&lt;8 | pkt[2]</c>，
    /// 上限 65535），故 32KB 会**误拒**原版合法的大帧。抬高只放宽，不改变 ≤32KB 帧的既有行为。
    /// </summary>
    public MuPacketStreamDecoder Decoder { get; } = new(0x80000);

    /// <summary>
    /// 集中发送 DEVS 帧（2026-09-11 引入）。
    ///
    /// 背景：139 个 handler 各自手搓 10 字节帧头，靠人记"payload 从 [10] 起"，
    /// 结果同一类 bug（payload 写进帧头区）反复出现 4 轮：
    ///   - resp[4]=N  → 长度字段变天文数字 → GS 帧解析器**整条流错位**
    ///   - resp[8]=N  → 覆盖 head       → GS 认不出应答 → 会话中断
    ///
    /// 本方法做三件事：
    ///   1) 组装头：`[0]=0x38 [1..4]=u32LE 总长 [5]=0xF9 [6]=sub [8]=head`
    ///   2) **自校验**：长度字段与实际字节数一致；发送前再断言一次
    ///   3) 违规时**抛异常**（由 dispatcher 的 catch-all 隔离并记日志），
    ///      绝不把不自洽的帧放上 wire
    /// </summary>
    public async Task SendFrameAsync(byte head, byte sub, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        int total = 10 + payload.Length;
        if (total > 0xFFFF)
        {
            throw new InvalidOperationException(
                $"[SendFrame] 帧过长: head=0x{head:X2} sub=0x{sub:X2} payload={payload.Length} total={total}（上限 65535）");
        }

        var frame = new byte[total];
        frame[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), total);
        frame[5] = 0xF9;
        frame[6] = sub;
        frame[7] = 0;
        frame[8] = head;
        frame[9] = 0;
        payload.CopyTo(frame.AsMemory(10));

        VerifyFrame(frame, head, sub);
        await WriteFrameAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 发送"已按绝对偏移组装好"的帧，**发送前重写帧头**（2026-09-11 引入，替代逐处改偏移）。
    ///
    /// 背景：handler 里的数据一律写在 `resp[10..]`（绝对偏移语义）。
    /// 早期迁移方案要求把所有偏移改成 payload 相对（−10），但那样有致命缺陷：
    ///   - `WriteI32(resp, 7428, ...)` / `CopyBlob(resp, 6412, 1008, ...)` 这类**把偏移当函数参数**
    ///     的写法（仅 CCharacterSelectHandler 就有 40+ 处）无法被脚本识别，漏改即**静默坏帧**。
    ///
    /// 本方法把问题反转：**不动任何偏移**，只在发送时把帧头 5 个字段重写一遍：
    ///   [0]=0x38 · [1..4]=实际长度 · [5]=0xF9 · [6]=sub · [7]=tag7 · [8]=head · [9]=0
    /// 于是"漏改偏移"这一类风险**结构性消失** —— 因为根本没有偏移要改。
    ///
    /// 调用方无需删除原有的建帧行（`resp[0]=0x38; ...; resp[8]=HEAD;`），会被本方法覆盖。
    ///
    /// `tag7`：**默认 0，绝大多数帧都是 0**。唯一的例外是 0xE0 服务器信息广播 ——
    ///   实测真实流量（_cut_proxy.log 里 16 个 0xE0 帧）其帧头是 `[6]=0x00 [7]=0x02`，
    ///   即 sub 位置为 0、而 [7] 位置为 2。该值无法用默认路径表达，故开此参数。
    /// </summary>
    public async Task SendFrameAsDevsAsync(byte[] frame, byte head, byte sub, CancellationToken cancellationToken, byte tag7 = 0)
    {
        if (frame.Length < 10)
        {
            throw new InvalidOperationException(
                $"[SendFrameAsDevs] 帧太短: {frame.Length}（head=0x{head:X2} sub=0x{sub:X2}）");
        }

        // Each send owns its header and payload while awaiting the socket. Broadcast callers may share input.
        frame = frame.ToArray();
        // 取「重写之前」调用方自己钉的那一对 —— 下面的覆写会把它们抹掉，覆写后再读恒等于实参。
        byte pinnedHead = frame[8], pinnedSub = frame[6];
        frame[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = sub;
        frame[7] = tag7;   // 默认 0；仅 0xE0 广播用 0x02（实测真实流量）
        frame[8] = head;
        frame[9] = 0;

        VerifyFrame(frame, head, sub, pinnedHead, pinnedSub);
        await WriteFrameAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteFrameAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken)
    {
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await Client.GetStream().WriteAsync(frame, cancellationToken).ConfigureAwait(false); }
        catch
        {
            // 已经开始写帧后，发送异常/取消可能只写出前缀；关闭边界，禁止后续帧接在残帧后。
            Client.Dispose();
            throw;
        }
        finally { _sendGate.Release(); }
    }

    /// <summary>按给定字节原样发送（旧季 C1 应答不是 DEVS 帧，不能走帧头重写）。</summary>
    public Task SendRawAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken) =>
        WriteFrameAsync(frame, cancellationToken);

    /// <summary>
    /// 帧自洽性校验。任何"手搓帧"在发送前都应过一遍，防止把坏帧放上 wire。
    /// <para><paramref name="callerHead"/>/<paramref name="callerSub"/> 必须是**调用方自己在
    /// <c>frame[8]</c>/<c>frame[6]</c> 上钉过的那一对**，且只能在 <see cref="SendFrameAsDevsAsync"/>
    /// 重写帧头**之前**取。本方法自身写进去的 [0]/[1..4]/[5]/[6]/[8] 与实参恒等，拿它们自比对不出任何
    /// 缺陷；而「手工钉头被实参静默覆盖」这类真错（2026-10-30 查出两条：选角封禁通知把 `0xFD/sub`
    /// 钉在帧里却以 `0x04,0x00` 发出；离线私语帧乙钉 `0x73` 却带 `sub=0x20` 的错常量）只有比对覆盖前的
    /// 字节才拦得住。钉成 0 视为「没钉」—— 新建的 `byte[]` 默认就是 0。</para>
    /// </summary>
    public static void VerifyFrame(byte[] frame, byte expectedHead, byte expectedSub,
        byte? callerHead = null, byte? callerSub = null)
    {
        if (frame.Length < 10)
        {
            throw new InvalidOperationException($"[VerifyFrame] 帧太短: {frame.Length}");
        }

        if (frame[0] != 0x38)
        {
            throw new InvalidOperationException(
                $"[VerifyFrame] 帧起始应为 0x38，实际 0x{frame[0]:X2}（head=0x{expectedHead:X2} sub=0x{expectedSub:X2}）");
        }

        uint declared = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(1, 4));
        if (declared != (uint)frame.Length)
        {
            throw new InvalidOperationException(
                $"[VerifyFrame] 长度字段不自洽: 声明={declared}(0x{declared:X}) 实际={frame.Length} " +
                $"（head=0x{expectedHead:X2} sub=0x{expectedSub:X2}）— 检查是否有数据写进了 [1..4]");
        }

        if (frame[5] != 0xF9)
        {
            throw new InvalidOperationException(
                $"[VerifyFrame] 帧标记 [5] 应为 0xF9，实际 0x{frame[5]:X2}（head=0x{expectedHead:X2} sub=0x{expectedSub:X2}）");
        }

        if (frame[6] != expectedSub)
        {
            throw new InvalidOperationException(
                $"[VerifyFrame] sub 不匹配: [6]=0x{frame[6]:X2} 期望 0x{expectedSub:X2}（head=0x{expectedHead:X2}）");
        }

        if (frame[8] != expectedHead)
        {
            throw new InvalidOperationException(
                $"[VerifyFrame] head 不匹配: [8]=0x{frame[8]:X2} 期望 0x{expectedHead:X2}（sub=0x{expectedSub:X2}）");
        }

        // expectedHead==0 ⇒ 这一支根本不声明 opcode，[6..9] 按协议就该被清 0；此时帧里
        // [6]/[8] 上的非 0 字节是**被回显的数据**而非钉的头（注册 ACK 就是 `packet.ToArray()`
        // 原样回显 GS 的注册包，[8] 落在名字/IP 的 ASCII 上）。比对这种字节只会误报。
        if (callerHead is { } pinnedHead && expectedHead != 0 && pinnedHead != 0 && pinnedHead != expectedHead)
        {
            throw new InvalidOperationException(
                $"[VerifyFrame] 调用方钉的 head 被实参覆盖: 钉=0x{pinnedHead:X2} 实参=0x{expectedHead:X2} " +
                $"sub=0x{expectedSub:X2} —— 该帧上线的是实参那一支，钉的那对从未生效");
        }

        if (callerSub is { } pinnedSub && expectedHead != 0 && pinnedSub != 0 && pinnedSub != expectedSub)
        {
            throw new InvalidOperationException(
                $"[VerifyFrame] 调用方钉的 sub 被实参覆盖: 钉=0x{pinnedSub:X2} 实参=0x{expectedSub:X2} " +
                $"head=0x{expectedHead:X2} —— 该帧上线的是实参那一支，钉的那对从未生效");
        }
    }
}
