using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MuServer.GameServer;

/// <summary>
/// Slice-1/2 host: loads <c>GameServerInfo - Common.dat</c>, opens the outbound
/// upstream connections (DataServer/JoinServer/EXDataServer; ConnectServer
/// registration is a later slice), listens on the client game port, and
/// publishes status.json.
///
/// Slice-2 tail (2026-09-16) closes the login loop end to end: the client login
/// frame is forwarded to the JoinServer as <c>C1 78 01</c>, and the JoinServer's
/// <c>C1 50 01</c> reply is routed back to the originating client as
/// <c>C1 05 22 FE &lt;code&gt;</c> (see <see cref="OnJoinServerFrame"/>).
///
/// Character selection and the 56 business heads are slices 3+ and remain out of scope.
/// </summary>
internal sealed partial class GameServerHost : IAsyncDisposable
{
    private readonly GameServerConfig _config;
    private readonly GameOptions _options;
    private readonly ServerLog _log;

    /// <summary>★ step8：在途走路状态（槽号 → 状态；ConcurrentDictionary 因 tick 线程与收包线程并发读写）。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, MovementProtocol.WalkPathState> _walkStates = new();
    private readonly HeadCensus _census = new();
    private readonly ConcurrentDictionary<string, Task> _upstreamTasks = new();
    private readonly ConcurrentDictionary<string, UpstreamConnection> _upstreams = new();

    /// <summary>
    /// ★ 第九十八轮（2026-10-23）接线：反作弊判定器。
    /// <para><b>此前整类从未被实例化</b> ⇒ <c>AntiHackManager</c> 的技能 CD / 瞬移距离 / 穿戴职业门
    /// 三项判定<strong>全部是死代码</strong>（原版 0x1402BBC70 / 0x1402BCD80 / 0x140390730 恒执行，
    /// 我方却从不调用）。这是 <c>_功能面对照/08-协议加密持久化与脚本宿主.md</c> §G1 判定的核心
    /// （原文写「比原判更重」）。</para>
    /// <para>同轮另修 <see cref="AntiHackManager"/> 内三处**形态漂移**：
    /// 技能 CD / 瞬移 / 穿戴三项判定此前被 <c>if (!_config.WriteAntiHackLog) return true;</c>
    /// 绑在<strong>日志开关</strong>上 ⇒ 运营关日志即静默关闭检查。已解耦为「判定恒执行 · 日志另走」。</para>
    /// </summary>
    private readonly AntiHackManager _antiHack;

    /// <summary>★ 2026-10-17：ConnectServer UDP 心跳的套接字（懒建；见
    /// <see cref="ConnectServerHeartbeatLoopAsync"/>）。</summary>
    private UdpClient? _connectServerUdp;

    /// <summary>已发出的 UDP 心跳计数（台架断言用；生产只记账不判定）。</summary>
    private long _connectServerHeartbeats;
    private ClientListener? _clientListener;
    // JS starts before the client listener: its 0x50 replay must survive that startup window.
    private readonly ClientIpControl _clientIpControl = new();
    private CustomJewelTable? _jewelTable;

    /// <summary>
    /// ★ 0x22 入包四前置的最后一件 —— 544B/项物品表（宽高列）。
    /// 原版 = <c>CItemManager::LoadXML</c> 装载 <c>Item\item.xml</c>（2.8MB，22 节 × 512）；
    /// 重写版只解析 0x22 入包所需的 Width/Height（+ Name 供日志），
    /// 见 <see cref="ItemTable"/> 类注释的一手证据链。
    /// </summary>
    private ItemTable _itemTable = ItemTable.Empty;

    /// <summary>价值覆盖表（125 轮）—— 0x34 修理计价基准价的覆盖源（<see cref="ItemValueTable"/>）。</summary>
    private ItemValueTable _itemValueTable = ItemValueTable.Empty;

    /// <summary>★ G-02 普通掉落：怪物等级 → 候选物品码的七桶表（原版 <c>sub_1403D8AC0</c> 建、
    /// <c>sub_1403C1540</c> 消费）。由 <see cref="_itemTable"/> 的 <c>Drop</c>/<c>Level</c> 两列构建，
    /// 故必须排在物品表装载之后。</summary>
    private ItemDropPool _itemDropPool = ItemDropPool.Empty;

    /// <summary>★ G-02 普通掉落：等级/技能/幸运/JoL 选项的加权表（原版 <c>sub_14039EF40</c> 装载
    /// <c>Item\ItemOptionRate.txt</c>）。缺件 ⇒ <see cref="ItemOptionRateTable.Empty"/>，抽取恒 0。</summary>
    private ItemOptionRateTable _itemOptionRates = ItemOptionRateTable.Empty;

    /// <summary>特殊 GradeOption 生成表（<c>sub_140245600</c> 装载，<c>sub_140246640</c> 消费）。</summary>
    private ItemGradeOptionTable _itemGradeOptions = ItemGradeOptionTable.Empty;

    /// <summary>SetItemType.xml link table; also backs S21 n3_11 set-option metadata.</summary>
    private ItemSetTypeTable _itemSetTypeTable = ItemSetTypeTable.Empty;

    /// <summary>ItemSerial 部分可调用的原版 GradeOption handler；返回字节序列不等于普通卓越掩码。</summary>
    internal ItemGradeOptionTable ItemGradeOptions => _itemGradeOptions;

    /// <summary>Effect 表（原版 <c>CEffectManager</c> 的 500×108B 表，源 <c>Data/Effect.txt</c>）——
    /// CG <c>BF 20</c> 激活/移除子路的判据料。★ **第二十轮起已进入生产判据链**：
    /// <see cref="ApplyEffectToggle"/> 用 <c>FindByItemIndex</c> 决定开关，故「仅由启动日志与自检消费」
    /// 的旧说法作废（代码地图 §十 第二十一轮把它列为「注释与实现相反」①，本轮回改）。
    /// ★ 下面这句也曾是真的、现已**三处全失效**（2026-09-23 第七十七轮订正）：原文写「默认
    /// <c>EffectDataPath</c> 指向仓库内不存在的路径 ⇒ 空表 ⇒ 判据恒不命中 ⇒ 归宿④ 在生产默认数据下
    /// 不可达（归属待拍板）」。实况：① 路径由 <see cref="GameServerConfig.ResolveDataPath"/> 两级候选
    /// 解析（第廿七轮，本文件下方装载点在用）；② 部署件 <c>S21-GameServer/Data/Effect.txt</c> 已入库并由
    /// csproj 拷进输出目录（第廿六轮）；③「归属待拍板」已于第廿六轮**就地消解**、代别差已于第廿七轮
    /// 裁定（总账 §四十.2）。实测装载 = <b>395 行 / 绑定物品 108 行</b>（S21 代；S20 代是 384/99）。
    /// ⚠ 本条是「注释引用了一个已结案的文档账」的标本 —— 上一句回改到一半就停了。</summary>
    private EffectTable _effectTable = new();

    /// <summary>
    /// ★ Slice-L1：Lua 桥接宿主（2026-09-19 接线）。
    /// <para><b>能力边界</b>：钩子注册/派发/返回值归一 + <c>0xFE</c> 累加缓冲全在；
    /// 真实 Lua 执行由 <see cref="_luaInterp"/> 承担（Slice-L4）。</para>
    /// </summary>
    private readonly LuaBridgeHost _lua;
    private DefaultClassInfoTable _defaultClassInfo = new();

    /// <summary>
    /// ★ <b>F-4（2026-10-26）：生产派发计数</b> —— 每个 <see cref="LuaHook"/> 被宿主调用了几次
    /// （下标 = 枚举值）。用于自检正面证明「四个钩子真的被生产代码派发」，而不是只看代码里有调用。
    /// <para>读线程 = 自检/状态面，写线程 = 会话接收线程 + GroundTick 线程
    /// ⇒ 写用 <see cref="Interlocked.Increment(ref int)"/>，读用 <see cref="Volatile.Read(ref int)"/>。</para>
    /// </summary>
    private readonly int[] _luaHookDispatchCounts = new int[LuaHookTable.All.Count];

    /// <summary>
    /// ★ <b>Slice-L4：真实 Lua 解释器</b>（MoonSharp 2.0.0，Lua 5.2 方言）。
    ///
    /// <para>为 <c>null</c> 的情形 = 脚本根目录未配置或不存在 ⇒ <b>降级为纯托管桥接</b>
    /// （钩子一律放行）。<b>这是有意的降级，不是失败</b> —— 与原版「Lua 脚本缺失则不接管」
    /// 的观感一致；但会在启动日志里显式写一行。</para>
    /// </summary>
    private LuaInterpreter? _luaInterp;
    private readonly ConcurrentDictionary<int, int> _mapBeforeLocalMove = new();
    private readonly ConcurrentQueue<(int Index, int OldMap, int NewMap)> _pendingLuaMapChanges = new();

    /// <summary>
    /// ★ <b>对象表</b>（<c>GetUser</c> 的宿主）。构造时与 <see cref="_clientListener"/> 绑定，
    /// 并在脚本解释器接线后注入（<see cref="LuaInterpreter.AttachObjectTable"/>）。
    /// <para>生命周期：<b>随 host</b>，不随解释器 —— 解释器可降级为 null，对象表仍在，
    /// 只是没有脚本会去用它。</para>
    /// </summary>
    private GameObjectTable? _objectTable;

    /// <summary>内部流解析器 —— <see cref="ItemRepairFlow"/> 等流程件取会话对象
    /// （等价于各 handler 内联的 <c>_objectTable?.GetUser(...)</c>）。</summary>
    internal GameObject? ResolveUserObject(ClientSession session) =>
        _objectTable?.GetUser((int)session.Id);

    /// <summary>
    /// ★ 四件前置③ —— 地面物品容器(按地图号分桶,对应原版 CMapClass 的地面物品面)。
    /// 地形位图未建模(构造不传 ⇒ 坐标门跳过,缺口已在类内登记);
    /// tick 由 <see cref="GroundTickLoopAsync"/> 每 <see cref="GroundTickIntervalMs"/>ms 驱动一次
    /// （2026-09-20 深夜第九轮补 —— 此前 <see cref="TickGroundItems"/> **零调用者**，
    /// 地面状态永远停在落地帧的 State=1 ⇒ 0x22 的 CheckItemGive 恒不成立，见总账 §二十二）。
    /// </summary>
    private readonly Dictionary<int, MapGroundItems> _groundByMap = new();

    /// <summary>
    /// 保护 <see cref="_groundByMap"/> 这个<b>字典</b>本身（分桶是懒建的 ⇒ tick 循环在后台枚举、
    /// 客户端线程在往里加键）。
    /// <para>★ 第一百零三轮订正：本注释原写「⚠ 它<b>不</b>串行化单张地图内部的状态机与增删 …
    /// 存在逻辑竞态（1s 粒度、60s 过期，窗口很窄）⇒ 已作为已知偏差登记」—— 那半句已不成立：
    /// 单张图内的分配/落地/释放现已由 <see cref="MapGroundItems"/> <b>自己的实例锁</b>串行化
    /// （§四-40⑤ 结案，总账 §一百零九）。本锁的职责就此收窄回「只护字典」，
    /// 且 <see cref="GroundFor"/> 取到桶即出锁 ⇒ 与本类的实例锁不构成持锁嵌套。</para>
    /// </summary>
    private readonly object _groundSync = new();

    /// <summary>
    /// 地面物品状态机的驱动间隔。<b>原版节拍未取证</b>（其 tick 挂载点不在本轮伪码取证范围内）；
    /// 取 1s 的理由：状态机的观察面只有 ±2 距离门与 <see cref="GameServerConfig.ItemDropTime"/> 级到期，
    /// 1s 粒度对这些无行为差异，且与宿主既有 <see cref="StatusLoopAsync"/> 的 5s 计时器同形。
    /// </summary>
    internal const int GroundTickIntervalMs = 1000;

    // ★ G-41（2026-10-31）：原先这里有个 assumption 级的 GroundExpireSeconds = 60，
    //   只服务 0x23 玩家丢包与交易取消回地面两条腿，与已取证的 ItemDropTime（S21 实测 30）
    //   在**同一张图**上并存 ⇒ 落地即不同轨。两条腿已改走 _config.ItemDropTime，常量删除。

    /// <summary>按地图号取(懒建)地面物品容器。</summary>
    internal MapGroundItems GroundFor(int mapNumber)
    {
        lock (_groundSync)
        {
            if (!_groundByMap.TryGetValue(mapNumber, out var ground))
            {
                ground = new MapGroundItems();
                ground.OwnerRefClearer = (owner, item, identity) => ClearExpiredGroundOwner(mapNumber, owner, item, identity);
                ground.DropPositionAllowed = (x, y) => !MapCollisionTables.HasTerrain(mapNumber)
                    || MapCollisionTables.IsItemDropAllowed(mapNumber, x, y);
                _groundByMap[mapNumber] = ground;
            }

            return ground;
        }
    }

    /// <summary>读对象的一个数值属性（<c>Kind.Char</c> 回字符串、<c>Kind.Bool</c> 回 bool，故按 Kind 分派）。</summary>
    private static bool TryReadInt(GameObject go, string name, out int value)
    {
        value = 0;
        if (!go.TryGet(name, out object? raw) || raw is null)
        {
            return false;
        }

        value = raw is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(raw);
        return true;
    }

    /// <summary>
    /// 地面物品 → 视口详情帧的单条记录源（<c>sub_1404B7400</c> 的取数段）：
    /// <c>Meta(slot)</c> 给 X/Y/State，<c>Record(slot).EncodeAppearance15()</c> 给 15B 外观
    /// （原版 <c>sub_140392DA0</c>）。
    /// </summary>
    private static GroundItemDetail? BuildGroundDetail(MapGroundItems ground, int slot)
    {
        if ((uint)slot >= MapGroundItems.SlotCount)
        {
            return null;
        }

        GroundItemMeta meta = ground.Meta(slot);
        if (meta.LiveGive == GroundItemMeta.LiveGiveFreed)
        {
            return null;   // 真释放（状态机 case 7）⇒ 不发
        }

        ItemSlot record = ground.Record(slot);
        return new GroundItemDetail(
            slot,
            meta.X,
            meta.Y,
            meta.State,
            record.EncodeAppearance15(),
            record.ItemIndex,
            (int)record.GetSingle(136));
    }

    /// <summary>
    /// ★ <b>Slice-6A（2026-10-12）</b>：把<b>地面槽</b>包成 Lua 侧物品对象 —— <c>OnItemGet</c> 的 <c>itemObj</c>。
    /// <para>原版 <c>sub_140395E60</c> 的 <c>local_80 = piVar21</c> 是<b>被拾取的地面物品记录</b>（312B），
    /// <b>不是背包槽</b> ⇒ 取 <see cref="MapGroundItems.Record"/>（344B = 312B 背包整拷 + 32B 元数据，
    /// 前 312B 即 <see cref="ItemSlot"/>）。</para>
    /// <para>域检照 <see cref="BuildGroundDetail"/> 的 <c>(uint)slot &gt;= SlotCount</c> 口径 ——
    /// 调用点上方 <c>CheckItemGive</c> 已挡掉非法下标，这里再兜一次，
    /// 避免把越界异常抛进 Lua 派发路径（那条路抛出去的现场不可读）。</para>
    /// </summary>
    private GameObjectItem? MakeGroundItem(MapGroundItems ground, int slot) =>
        (uint)slot >= MapGroundItems.SlotCount
            ? null
            : new GameObjectItem(ground.Record(slot), _itemTable);

    /// <summary>
    /// ★ <b>Slice-6A（2026-10-12）</b>：把<b>背包源槽</b>包成 Lua 侧物品对象 —— <c>OnItemDrop</c> 的 <c>itemObj</c>。
    /// <para>背包未装载（选角前 <c>Inventory == null</c>）或下标越界 ⇒ <c>null</c>，
    /// 钩子退化为 Slice-6A 之前的行为（<see cref="LuaBridgeHost.WrapItem"/> 对 null 同样安全）。</para>
    /// <para>⚠ <b>刻意在会话动作锁之外取</b>：钩子调用点本身就在锁外（持锁进 Lua 会与
    /// Lua 侧的门成环，见 <c>HandleItemDrop</c> 内那条注释）⇒ 这里读到的槽内容可能是并发前的快照。
    /// 原版单主循环天然串行、不存在这个窗口；<b>属已登记的时序偏差，不在本轮解决</b>。</para>
    /// </summary>
    private GameObjectItem? MakeInventoryItem(ClientSession session, int slot)
    {
        ItemSlot[]? inventory = session.Inventory;
        return inventory is not null && (uint)slot < (uint)inventory.Length
            ? new GameObjectItem(inventory[slot], _itemTable)
            : null;
    }

    /// <summary>
    /// 驱动全部地图的地面物品状态机(到期/消失序列/释放)。
    /// <para>取快照后再 tick：tick 内部不放锁，避免把 1s 节拍阻塞在客户端请求上。
    /// 快照之外新建的桶由下一拍覆盖。</para>
    /// </summary>
    public void TickGroundItems(uint nowMs)
    {
        _itemSerialRequests.Expire(nowMs);
        // ★ G-37：发奖 outbox 的重放腿挂在本 1 s 拍上（同序列号超时清理同一拍，粒度一致）。
        SweepRewardOutbox();
        MapGroundItems[] snapshot;
        lock (_groundSync)
        {
            snapshot = _groundByMap.Values.ToArray();
        }

        foreach (MapGroundItems ground in snapshot)
        {
            ground.Tick(nowMs);
        }
    }

    /// <summary>
    /// ★ <b>装备自然衰减拍</b>（2026-11-01）—— 原码 <c>gObjSecondProc</c>（<c>sub_1404AF910</c>）
    /// 每对象每 1 s 调一次磨损派发器 <c>sub_1404011B0</c>，派发器自己用 <c>obj+112 TimeCount</c>
    /// 做整十分频 ⇒ <b>每 10 s 才真扣一次</b>。本仓没有独立秒拍线程，挂在本 1 s 地上拍上
    /// （与 <see cref="DispatchTimerThreadHook"/> 同一处置口径：节拍差异如实登记，不伪造更细的时钟）。
    /// <para>扣过耐久 ⇒ 按原码派发器发 <c>C1 08 2A ⟨槽⟩ ⟨(u8)耐久⟩</c>（与修理内层落账帧同一编码）。
    /// 分档变化时原码还调 <c>sub_1404018B0</c> 标脏，本仓未建模（见 <see cref="ItemWearFlow"/> 类型注释）。</para>
    /// </summary>
    internal void TickItemWear()
    {
        ClientListener? listener = _clientListener;
        GameObjectTable? table = _objectTable;
        if (listener is null || table is null)
        {
            return;
        }

        foreach (int id in listener.SessionIds)
        {
            if (!listener.TryGetSession(id, out ClientSession? session) || session is null)
            {
                continue;
            }

            if (session.State != SessionState.InGame)
            {
                continue;
            }

            GameObject? entity = table.GetUser(id);
            if (entity is null || !ReferenceEquals(entity.Session, session))
            {
                continue;
            }

            ItemSlot[]? inventory = session.Inventory;
            // 原码派发器入口就把玩家脚下地格读一次（CMapClass[tile] & 1，越界取 4 ⇒ 恒 0）：
            // 7/9 号腿与 10..11 号腿的未登记支都取 v10 ^ 1 作步长，CheckSafeZone 的戒指在安全区不出步长。
            CharacterAttributes? attrs = session.Attributes;
            bool onSafeTile = attrs is not null
                && MapCollisionTables.IsSafeZone(attrs.MapNumber, attrs.PositionX, attrs.PositionY);
            byte[]? wornSlots = ItemWearFlow.TickPlayer(entity, inventory, onSafeTile);
            if (wornSlots is null || inventory is null)
            {
                continue;
            }

            foreach (byte slotIndex in wornSlots)
            {
                byte remaining = (byte)(int)inventory[slotIndex].Durability;
                _ = SendToClientAsync(session, ItemFamilyProtocol.BuildRepairApply(slotIndex, remaining));
            }
        }
    }

    private readonly object _statusSync = new();
    private string? _statusPath;

    public GameServerHost(GameServerConfig config, GameOptions options, ServerLog log)
    {
        config.ValidateMapRoutes();
        _config = config;
        // 机器人商店注册表（node+136 分流标志的重写侧供源，见 PersonalShopShelfCache.SetBotSellers）。
        _exShopSnapshots.SetBotSellers((config.PersonalShopBotSellerNames ?? string.Empty)
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        _options = options;
        _log = log;
        _lua = new LuaBridgeHost(log);
        // ★ 第九十八轮：反作弊判定器此前整类从未实例化 ⇒ 三项判定全是死代码（见字段注释）。
        _antiHack = new AntiHackManager(config, log)
        {
            // ★ 2026-11-03：四键处置出口接线（此前四键只写日志 ⇒ 等同死配置）。
            Disposition = OnAntiHackViolation,
        };
        // ★ 原版 dword_1444D42A8 = [GameServerInfo] IsBattleCoreServer（装载器 sub_14044FB10 a1+60856）：
        //   修理计价在 BattleCore 服恒返 1；部署件 = 0 ⇒ 关。
        ItemRepairFlow.BattleCorePriceOne = config.IsBattleCoreServer == 1;
        // 磨损腿的三条配置倍率（原生 dword_1444D469C/46A4/46A8，Common.dat 同名三键）。
        ItemWearFlow.InstallRates(config);
    }

    /// <summary>★ 第九十八轮：反作弊判定器（技能 CD / 瞬移距离 / 穿戴职业门）。</summary>
    internal AntiHackManager AntiHack => _antiHack;

    // ================================================================
    //  ★ 2026-11-03（高/中危报告：AntiHackManager.cs:103 死配置）
    //  反外挂四键的**处置出口**。原生三槽（0x1444D439C/43A0/43A4）在 .text 内双向无读者
    //  （docs/evidence/gs-r167-config-deadkeys-20261101/README.md §6.1），处置强度只能落在
    //  重写侧策略上；四键缺省全 0 ⇒ 默认部署与本轮之前逐字等价。
    //
    //  强度边界（不伪造）：公告 = 既有公告帧（GmCommandProtocol.BuildNoticeFrame）；
    //  断线 = 既有 DropSession；封号/拉黑 = **进程内**拒绝表（登录入口比对，不写库、不发上游帧）。
    // ================================================================

    /// <summary>被封号的账号（<c>AntihackBanCharacter</c>）—— 登录入口比对，命中即拒。</summary>
    private readonly ConcurrentDictionary<string, long> _antiHackBannedAccounts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>被封的硬件指纹（<c>AntihackBanHardwareId</c>）。</summary>
    private readonly ConcurrentDictionary<string, long> _antiHackBannedHardwareIds =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>自检面：处置出口被调用了几次（公告/断线/封号/拉黑各一）。</summary>
    internal int AntiHackDispositionCount => Volatile.Read(ref _antiHackDispositionCount);

    private int _antiHackDispositionCount;

    /// <summary>★ 2026-11-03：已发出的 <c>0x0F/0x02</c> 封号帧数（自检/状态面）。</summary>
    internal int AntiHackBanFramesSent => Volatile.Read(ref _antiHackBanFramesSent);

    private int _antiHackBanFramesSent;

    /// <summary>
    /// ★ 2026-11-03 R205：已发出的 <c>0x20/0x00</c> 120B 全服公告帧数（反外挂播报腿，自检/状态面）。
    /// </summary>
    internal int AntiHackPostFramesSent => Volatile.Read(ref _antiHackPostFramesSent);

    private int _antiHackPostFramesSent;

    /// <summary>
    /// 原生 <c>sub_1402BBC70</c> 播报腿的**字面量正文**（<c>v33 = "I am trying to use cheat"</c>）——
    /// 不是语言索引，原样进 120B 帧文本区。
    /// </summary>
    internal const string CheatDetectionPostText = "I am trying to use cheat";

    /// <summary>自检面：本进程内被封的账号 / 硬件指纹快照。</summary>
    internal IReadOnlyCollection<string> AntiHackBannedAccounts => _antiHackBannedAccounts.Keys.ToArray();

    internal IReadOnlyCollection<string> AntiHackBannedHardwareIds => _antiHackBannedHardwareIds.Keys.ToArray();

    /// <summary>
    /// 反外挂处置出口 —— 四键各自的副作用在这里落地（<see cref="AntiHackViolation"/> 里逐位指示）。
    /// </summary>
    private void OnAntiHackViolation(AntiHackViolation violation)
    {
        Interlocked.Increment(ref _antiHackDispositionCount);

        if (violation.Announce)
        {
            // 与 GM/系统公告同一条下行；红字档（4）与老季 CUSTOM_MESSAGE_ID_RED 同观感。
            BroadcastAnnouncement(GmCommandProtocol.BuildNoticeFrame(
                $"[AntiHack] {violation.Name}({violation.Account}) {violation.Reason}",
                TradeAntiDup.NoticeTypeRed));

            // ★ 2026-11-03 R205：原生 `sub_1402BBC70` 的播报支**同时**向 DS 发一条 120B
            //   `0x20/0x00`（`sub_14034D700(v32, 3, obj+142, "I am trying to use cheat", 0)`）——
            //   arg2 = 3、第 5 实参 = 0、正文是字面量。本仓此前只有本地广播（单 GS 可见、
            //   跨 GS 不可见），本轮按一手反汇编接上上行腿；门 = `SendGlobalPostInCheatDetection`（同原生）。
            if (_config.SendGlobalPostInCheatDetection == 1)
            {
                SendCheatDetectionPost(violation);
            }
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (violation.BanAccount && violation.Account.Length > 0)
        {
            _antiHackBannedAccounts[violation.Account] = now;
            _log.Warn($"[AntiHack][BanCharacter] account={violation.Account} reason={violation.Reason}");

            // ★ 2026-11-03（原生形态）：封号 = 向上游发 32B DEVS `0x0F/0x02`（见
            //   AntiHackDispositionProtocol 的逐字节注释）。本仓的进程内拒绝表只是兜底，
            //   真正的"封"由这条帧交给 DS 侧。缺省 AntihackBanCharacter=0 ⇒ 一帧不发。
            if (_upstreams.TryGetValue("DataServer", out UpstreamConnection? dsUpstream) && dsUpstream.Connected)
            {
                byte[] banFrame = AntiHackDispositionProtocol.BuildBanFrame(
                    violation.Name, (int)violation.Session.Id);
                if (dsUpstream.TrySendToUpstream(banFrame))
                {
                    Interlocked.Increment(ref _antiHackBanFramesSent);
                }
                else
                {
                    _log.Warn("[AntiHack][BanCharacter] 0x0F/0x02 封号帧发送失败（DS 链路拒收）");
                }
            }
            else
            {
                _log.Warn("[AntiHack][BanCharacter] DataServer 未连接 ⇒ 只落本地拒绝表，不冒充已封");
            }
        }

        if (violation.BanHardwareId && violation.HardwareId.Length > 0)
        {
            _antiHackBannedHardwareIds[violation.HardwareId] = now;
            _log.Warn($"[AntiHack][BanHardwareId] hwid={violation.HardwareId} reason={violation.Reason}");
        }

        // 封号/拉黑必然要断线：留在线上等于处置没发生。
        if (violation.Disconnect || violation.BanAccount || violation.BanHardwareId)
        {
            _clientListener?.DropSession(violation.Session);
        }
    }

    /// <summary>
    /// ★ 2026-11-03 R205：反外挂播报的**上行腿** —— 120B `0x20/0x00` 交给 DS 中继
    /// （DS 侧 `CGlobalBroadcast20Handler` 把 `[10..114]` 回显成 120B 再广播给全部已注册 GS）。
    /// <para>实参逐项照抄 `sub_1402BBC70` 的调用：arg1 = 服组、arg2 = <c>3</c>、名字 = 角色名、
    /// 正文 = <see cref="CheatDetectionPostText"/>、第 5 实参 = <c>0</c>。DS 未连 ⇒ 只留 Warn
    /// （本地广播已在调用点发过，不冒充跨服已送达）。</para>
    /// </summary>
    private void SendCheatDetectionPost(AntiHackViolation violation)
    {
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            _log.Warn("[AntiHack][GlobalPost] DataServer 未连接 ⇒ 120B 0x20/0x00 未发（仅本地广播）");
            return;
        }

        byte[] frame = NoticeProtocol.BuildGlobalPost(
            (ushort)_config.MapServerGroup,
            (ushort)_config.ServerCode,
            _config.ServerName,
            violation.Name,
            CheatDetectionPostText,
            mode: 3,
            trailing: 0);
        if (ds.TrySendToUpstream(frame))
        {
            Interlocked.Increment(ref _antiHackPostFramesSent);
        }
        else
        {
            _log.Warn("[AntiHack][GlobalPost] 0x20/0x00 发送失败（DS 链路拒收）");
        }
    }

    /// <summary>DS 0x36/0x35 snapshots populate this projection; a validated full
    /// snapshot enables evaluation. Membership writes wait for a successful DS reply.</summary>
    internal GuildProjection Guilds { get; } = new();

    /// <summary>Lua 桥接宿主（供集成自检检查 <c>0xFE</c> 通道与钩子派发）。</summary>
    internal LuaBridgeHost Lua => _lua;

    /// <summary>★ Slice-L4：真实 Lua 解释器（未接线时为 null）。</summary>
    internal LuaInterpreter? LuaInterp => _luaInterp;

    // ================================================================
    //  ★ F-4（2026-10-26）：四个「已实现但生产零派发」钩子的接线面
    //
    //  原版调用点（一手伪码；目录 ida_pseudo/GameServer_pseudo/）：
    //  ┌ OnCharacterEntry  shard_014.json 0x140347EB0 @0x14034AFFA
    //  │   （DGCharacterInfoRecv 成功装入对象表后）→ 1 实参 = *p_n0x658F（用户索引）
    //  ├ OnCharacterClose  shard_016.json 0x1403F2950（DelCharacterInfo 之前）
    //  │   → 1 实参 = 用户索引
    //  ├ OnTimerThread     shard_017.json 0x1404A31B0（主循环 phase 6 的 tick 体）
    //  │   → 0 实参（sub_1400809A0(state, name)，返回值不接收）
    //  └ OnCommandManager  shard_013.json 0x140319C30（GM 命令处理器）
    //      → 3 实参 (index, code, arg)；v16 = v67 != 0，随后 `if (v16) return 1;`
    //        ⇒ 非 0 = 拦截该命令
    // ================================================================

    /// <summary>某个钩子被生产派发的次数（自检用；见 <see cref="_luaHookDispatchCounts"/>）。</summary>
    internal int LuaHookDispatchCount(LuaHook hook) =>
        Volatile.Read(ref _luaHookDispatchCounts[(int)hook]);

    /// <summary>
    /// ★ <b>F-4 的统一派发口</b> —— 所有生产钩子都从这里进 <see cref="LuaBridgeHost.Dispatch"/>，
    /// 顺带记账。这样「哪个钩子在生产路径上一次都没跑」可由计数直接证伪，不必靠 grep。
    ///
    /// <para><b>异常口径</b>：本方法<b>不</b>捕异常。脚本异常/超时已由
    /// <see cref="LuaInterpreter.InvokeGlobalHook"/> 归一为 0（放行）；托管 handler 抛出的异常
    /// 属于宿主接线 bug，应当显形（台架会当场红）。<c>OnTimerThread</c> 的调用点另外包在
    /// <see cref="BackgroundTickGuard.Run"/> 内 —— tick 线程不允许被一拍打死。</para>
    ///
    /// <para><b>同步</b>：保持同步调用（不 async/await）—— <see cref="LuaExecutionGate.Run{T}"/>
    /// 的重入语义只对同步调用栈成立。</para>
    /// </summary>
    internal int DispatchLuaHook(LuaHook hook, params object?[] args)
    {
        Interlocked.Increment(ref _luaHookDispatchCounts[(int)hook]);
        return _lua.Dispatch(hook, args);
    }

    internal Action<int, int, byte[]> CreateLuaPacketSender(ClientListener listener) => (index, head, payload) =>
    {
        if (!listener.TryGetSession(index, out ClientSession? recipient)
            || recipient is null || recipient.IsClosing || !recipient.CanActInGame())
        {
            _log.Warn($"[Lua/SendPacket] target session {index} unavailable/inactive; packet dropped");
            return;
        }

        try
        {
            _ = SendToClientAsync(recipient, LuaBridgeHost.BuildSendPacketFrame(head, payload));
        }
        catch (ArgumentOutOfRangeException exception)
        {
            _log.Warn($"[Lua/SendPacket] session {index} head=0x{head:X} payload={payload.Length}B rejected: {exception.Message}");
        }
    };

    internal Action<int, byte[]> CreateLuaNoticeSender(ClientListener listener) => (index, frame) =>
    {
        if (listener.TryGetSession(index, out ClientSession? recipient)
            && recipient is not null && !recipient.IsClosing && recipient.CanActInGame())
            _ = SendToClientAsync(recipient, frame);
        else
            _log.Warn($"[Lua/GCNoticeSend] target session {index} unavailable/inactive; notice dropped");
    };

    /// <summary>
    /// ★ <b>F-4：<c>OnCharacterEntry(index)</c></b> —— 本仓的
    /// <c>DGCharacterInfoRecv</c> 等价点 = <see cref="HandleCharacterSelectReply"/> 的
    /// <c>found != 0</c> 成功支（属性/背包/网格装载完、选角回帧已发出）。
    /// <para>原版：<c>strcpy("BridgeFunction_OnCharacterEntry")</c> 后
    /// <c>sub_1400816D0(..., &amp;Time)</c>，<c>Time = *p_n0x658F</c> ⇒ <b>1 实参</b>。</para>
    /// <para>⚠ <c>found == 0</c>（DS 说角色不存在/未通过）<b>绝不</b>派发 —— 调用点本身只在成功支内；
    /// 本方法再用 <see cref="SessionState.InGame"/> 兜一层（<c>found == 0</c> 时状态停在 LoggedIn），
    /// 防止未来把调用点搬错位置。</para>
    /// </summary>
    internal int DispatchCharacterEntryHook(ClientSession session)
    {
        if (session.State != SessionState.InGame)
        {
            return 0;
        }

        return DispatchLuaHook(LuaHook.CharacterEntry, session.Id);
    }

    /// <summary>
    /// ★ <b>F-4：<c>OnCharacterClose(index)</c></b> —— 对应原版 <c>sub_1403F2950</c>
    /// 在 <c>DelCharacterInfo</c> 日志/清名字<b>之前</b>的钩子（1 实参 = 用户索引）。
    ///
    /// <para><b>只对已入游戏的角色派发</b>：原版该函数是对象拆除路径，纯连接/登录态
    /// （<see cref="SessionState.Connected"/> / <see cref="SessionState.LoggedIn"/>）
    /// 没有对象可拆 ⇒ 不触发。本仓用 <see cref="SessionState.InGame"/> 作等价判据。</para>
    ///
    /// <para><b>调用点</b>：<see cref="ClientListener.SessionClosingEarly"/>（<b>ActionSync 之外</b>）。
    /// 不能挂 <c>SessionClosing</c> —— 那是在 ActionSync 内触发，持锁进 Lua 会与
    /// <c>InjectItemDrop</c> 的「持 Lua 门等 ActionSync」成 ABBA，见该事件注释。</para>
    /// </summary>
    internal int DispatchCharacterCloseHook(ClientSession session)
    {
        if (session.State != SessionState.InGame)
        {
            return 0;
        }

        try { return DispatchLuaHook(LuaHook.CharacterClose, session.Id); }
        finally { _luaInterp?.QuestState.ClearPlayer(session.Id, _objectTable?.GetUser(session.Id)); }
    }

    /// <summary>
    /// ★ <b>F-4：<c>OnTimerThread()</c></b> —— 对应原版主循环 phase 6 的 <c>sub_1404A31B0</c>
    /// 尾部 <c>BridgeFunction_OnTimerThread</c>（0 实参，返回值不接收）。
    ///
    /// <para><b>⚠ 节拍差异（如实登记，不是等价实现）</b>：原版挂在主循环相位分发器
    /// <c>sub_14035EB30</c> 的 <c>case 6</c>；<b>主循环周期未取证</b>。本仓没有主循环，
    /// 复用 <see cref="GroundTickLoopAsync"/> 的 1s <see cref="GroundTickIntervalMs"/> 拍。
    /// 若原版主循环快于 1Hz，脚本侧计时/轮询会变慢；在本轮不伪造更精确的节拍。</para>
    /// </summary>
    internal int DispatchTimerThreadHook() =>
        DispatchLuaHook(LuaHook.TimerThread);

    /// <summary>
    /// ★ <b>F-4：<c>OnCommandManager(index, code, arg)</c></b> —— 对应原版
    /// <c>sub_140319C30</c>：实参向量 = (用户索引, 命令码 <c>v6</c>, 参数串)；
    /// 随后 <c>v16 = v67 != 0</c>、<c>if (v16) return 1;</c> ⇒ <b>非 0 = 拦截该命令</b>。
    ///
    /// <para>本仓以 <see cref="GmCommandProtocol.GmCommandSpec.Tag"/> 作 <c>code</c>
    /// （与原版 switch case 号同一登记面），<paramref name="args"/> = 命令词之后的参数串
    /// （<c>TryParseCommandLine</c> 的 out 参数，原版 <c>String2</c> 同段）。</para>
    ///
    /// <para><b>拦截语义</b>：返回 true ⇒ 调用方记日志并<b>直接 return</b>，
    /// 不执行 <see cref="GmCommandProtocol.Dispatch"/>。钩子返回 0 ⇒ 原路径不变。</para>
    ///
    /// <para>⚠ 本方法只应在「GM 权限 + 命令开关」门禁<b>通过之后</b>调用；
    /// 被拒命令（非 GM / 开关关闭）不得派发 —— 原版钩子位于被受理的命令处理器内部。</para>
    /// </summary>
    internal bool TryDispatchLuaCommandHook(
        ClientSession issuer,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        int verdict = DispatchLuaHook(LuaHook.CommandManager, issuer.Id, spec.Tag, args);
        if (verdict == 0)
        {
            return false;
        }

        _log.Info(
            $"[Lua/CommandManager] session={issuer.Id} tag={spec.Tag} word='{spec.Word}' " +
            $"args='{args}' ⇒ Lua 返回 {verdict}（拦截）⇒ 不执行原命令");
        return true;
    }

    /// <summary>
    /// ★ <b>Slice-L4：接线真实 Lua 解释器</b>。
    ///
    /// <para>脚本根目录的解析顺序（<b>不硬编码绝对路径</b>）：</para>
    /// <list type="number">
    /// <item>配置项（若 <c>LuaScriptPath</c> 存在）—— 未取证，暂留位；</item>
    /// <item><c>ContentRoot/Data/Scripts</c>（一键端标准布局）；</item>
    /// <item><c>ContentRoot/Scripts</c>；</item>
    /// <item><c>AppContext.BaseDirectory/Data/Scripts</c>。</item>
    /// </list>
    /// <para>任一命中且含 <c>LuaScript/ScriptMain.lua</c> 才接线；否则写日志并<b>降级</b>
    /// （<see cref="_luaInterp"/> 保持 null），不抛 —— 与「不伪造成功」的规矩一致：
    /// 没有脚本就是没有脚本，但服务仍能跑（钩子全放行）。</para>
    /// </summary>
    /// <returns>接线成功 = true。</returns>
    internal bool AttachLuaInterpreter()
    {
        string? pathInfo = GameServerConfig.ResolveDataPath(
            _config.PathInfoDataPath, AppContext.BaseDirectory, out _);
        if (pathInfo is not null && File.Exists(pathInfo))
        {
            LuaScriptPaths configured = _config.ResolveLuaScripts(AppContext.BaseDirectory);
            if (!File.Exists(configured.Main))
            {
                _log.Warn($"[Lua] configured Path.dat LuaScript entry missing: {configured.Main}; Lua remains disabled");
                return false;
            }

            return AttachLuaInterpreter(configured);
        }

        foreach (string candidate in EnumerateScriptRootCandidates())
        {
            if (!File.Exists(Path.Combine(candidate, "LuaScript", "ScriptMain.lua")))
            {
                continue;
            }

            if (AttachLuaInterpreter(LuaScriptPaths.FromScriptRoot(candidate))) return true;
        }

        _log.Warn(
            "[Lua] ⚠ no Data/Scripts with LuaScript/ScriptMain.lua found ⇒ Lua runs in " +
            "托管-only mode (all hooks pass through). Set the script root to enable scripts.");
        return false;
    }

    private bool AttachLuaInterpreter(LuaScriptPaths paths)
    {
        var interp = new LuaInterpreter(paths.Root, _lua, _log, paths: paths);
        if (!interp.LoadAll())
        {
            _log.Warn($"[Lua] ⚠ interpreter NOT attached (load errors): {string.Join("; ", interp.Errors)}");
            interp.Dispose();
            return false;
        }

        if (_objectTable is not null) interp.AttachObjectTable(_objectTable);
        _luaInterp = interp;
        _lua.ObjectTable = _objectTable;
        _log.Info(
            $"[Lua] ★ interpreter attached: root={paths.Root} scripts={interp.LoadedScriptCount} " +
            $"murequire={interp.MurequireCalls} attach={interp.AttachCalls} " +
            $"notices={interp.NoticeCalls} errors={interp.Errors.Count}");
        LoadSkillDamageCalc();
        LoadQuestScripts();
        _ = DispatchLuaHook(LuaHook.ReadScript);
        return true;
    }

    private void LoadQuestScripts()
    {
        if (_luaInterp is null) return;
        int errorsBefore = _luaInterp.Errors.Count;
        string questInfo = Path.Combine(Path.GetDirectoryName(_luaInterp.Paths.QuestMain)!, "Quest_Info.lua");
        if (File.Exists(_luaInterp.Paths.QuestMain))
            _luaInterp.LoadScriptFile(_luaInterp.Paths.QuestMain);
        else
            _log.Warn($"[Lua/Quest] configured QuestMain missing: {_luaInterp.Paths.QuestMain}");

        if (File.Exists(questInfo)) _luaInterp.LoadScriptFile(questInfo);
        else _log.Warn($"[Lua/Quest] Quest_Info missing beside QuestMain: {questInfo}");

        int errors = _luaInterp.Errors.Count - errorsBefore;
        bool mainEntry = _luaInterp.Underlying.Globals.Get("ChkProgQuest").Type
            == MoonSharp.Interpreter.DataType.Function;
        bool infoEntry = _luaInterp.Underlying.Globals.Get("SetQuestInfo").Type
            == MoonSharp.Interpreter.DataType.Function;
        _log.Info(
            $"[Lua/Quest] script trees read: QuestMain={mainEntry} QuestInfo={infoEntry} errors={errors}; " +
            "SetQuestInfo/NpcTalkClick not executed; task reward/state flows remain unavailable");
        if (errors > 0)
            _log.Warn($"[Lua/Quest] load errors: {string.Join(" | ", _luaInterp.Errors.Skip(errorsBefore).Take(8))}");
    }

    /// <summary>枚举可能的脚本根目录（按优先级）。</summary>
    private IEnumerable<string> EnumerateScriptRootCandidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "Data", "Scripts");
        yield return Path.Combine(AppContext.BaseDirectory, "Scripts");
        yield return Path.Combine(Directory.GetCurrentDirectory(), "Data", "Scripts");
    }

    public GameServerConfig Config => _config;

    public HeadCensus Census => _census;

    public int UpstreamCount => _upstreams.Count;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _statusPath = Path.Combine(AppContext.BaseDirectory, "runtime", "status.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_statusPath)!);
        WriteStatus("running");
        _log.Info(
            $"[ServerInfo] {_config.ServerName} (code={_config.ServerCode}) serverPort={_config.ServerPort} " +
            $"registerUpstreams={_options.RegisterWithUpstreams}");

        // ★ Slice-L4：接线真实 Lua（失败不阻断启动，但会写 WARN —— 不静默）
        AttachLuaInterpreter();

        // ★ G-37（对比册 N4）：读回磁盘上还没送完的发奖批次。本进程留下的等重放；
        //   上一个进程留下的按异主隔离（.expired + CRITICAL），不自动重放。
        LoadRetainedRewardBatches();

        // ★ G-29：活动闭环（阶段/入场限次/日清/异常退出）+ EventLoop 宿主驱动。
        //   两段配置都默认关：[EventActivity] Enabled=0 ⇒ 不建控制器；[EventLoop] Enabled=0 ⇒ 不启动 tick。
        if (!string.IsNullOrWhiteSpace(_config.SourceConfigPath))
        {
            LoadEventActivity(_config.SourceConfigPath);
        }

        // Keep upstreams alive until client teardown has submitted final character snapshots.
        using var lifetime = new CancellationTokenSource();
        Task statusLoop = StatusLoopAsync(lifetime.Token);
        Task groundTickLoop = GroundTickLoopAsync(lifetime.Token);
        Task walkTickLoop = WalkTickLoopAsync(lifetime.Token);
        Task moveHandshakeLoop = MoveHandshakeTickLoopAsync(lifetime.Token);
        Task connectServerHeartbeatLoop = ConnectServerHeartbeatLoopAsync(lifetime.Token);
        Task characterSaveLoop = CharacterSaveLoopAsync(lifetime.Token);
        Task monsterTickLoop = MonsterTickLoopAsync(lifetime.Token);
        Task shopRecoveryLoop = ShopRecoveryLoopAsync(lifetime.Token); // EX30-01: purchase journal reconciler
        Task? clientTask = null;   // ★ 第一百零二轮修 §四-41①：accept 任务要进 finally 的等待面（在 try 外声明才能被看到）
        try
        {
            StartUpstream("DataServer", _config.DataServerAddress, _config.DataServerPort, lifetime.Token);
            StartUpstream("JoinServer", _config.JoinServerAddress, _config.JoinServerPort, lifetime.Token);
            StartUpstream("EXDataServer", _config.EXDataServerAddress, _config.EXDataServerPort, lifetime.Token);

            // ★ G-29：EventLoop 的宿主驱动点（旧账「EventLoop 无宿主驱动」在这一行结案）。
            //   放在上游起来之后 —— 活动入场限次要查 DS，先有连接才谈得上查。
            if (!string.IsNullOrWhiteSpace(_config.SourceConfigPath))
            {
                StartEventLoop(_config.SourceConfigPath, lifetime.Token);
            }

            // CustomJewel 宝石表（0x26 Use 兜底链）：★ 第二十七轮起与 Effect 同款 —— 先解析路径再装载。
            // ⚠ 部署件必须是 **S21 那一代**（6 行宝石 + 6 行成功段 + 空失败段）；仓库 `reference/` 里的
            // 两份同名件是 **S20.2-3** 的**空配置**（正文只有 `0`/`end`/`1`/`end`/`2`/`end`，26 B）
            // ⇒ 拿错代 = 整条宝石链恒空，且看起来"厂商没配"（总账 §四十.1 把这条误判翻掉）。
            string jewelPath = GameServerConfig.ResolveDataPath(
                _config.CustomJewelPath, AppContext.BaseDirectory, out string[] jewelTried)
                ?? jewelTried[0];
            _jewelTable = CustomJewelTable.Load(jewelPath, _log);
            if (_jewelTable.Count == 0)
            {
                _log.Warn(
                    "[CustomJewel] ★ 空表 ⇒ CG 0x26 的宝石升级兜底链不生效。" +
                    $"试过的候选：{string.Join(" | ", jewelTried)}");
            }

            // 建角上限表（第九十九轮）：Data/Character/CharacterCreationLimit.xml —— 角色列表回帧 [11] 与建角门的数据源。
            // 原版 dword_14089E0BC / MaxCharacterCreateLimit；文件缺席 ⇒ 0（与原版 strtol 缺省同形）。
            string limitPath = GameServerConfig.ResolveDataPath(
                _config.CharacterCreationLimitPath, AppContext.BaseDirectory, out string[] limitTried)
                ?? limitTried[0];
            CharacterCreationLimitTable.Install(CharacterCreationLimitTable.Load(limitPath, _log));

            // 544B 物品表（0x22 入包宽高 · CG BF 20 的 ItemGroup/召唤判据数据源）。
            // ★ 第二十八轮：与 Effect/CustomJewel 同款 —— 先解析路径再装载。原由同 §三十九.2：
            //   默认键 `..\Data\Item\Item.xml` 从 checkout 直跑 dll 时落到仓库外 ⇒ 这条默认路径
            //   从来没被测过，而它的后果是**整面 0x22 恒走「表查无此码 ⇒ 22B 拒帧」**（比空表更隐蔽）。
            string itemPath = GameServerConfig.ResolveDataPath(
                _config.ItemDataPath, AppContext.BaseDirectory, out string[] itemTried)
                ?? itemTried[0];
            _itemTable = ItemTable.Load(itemPath, _log);
            ItemTable.Install(_itemTable);
        LuaCalcHostApi.InstallItemTable(_itemTable);
            if (_itemTable.Count == 0)
            {
                _log.Warn(
                    "[ItemTable] ★ 空表 ⇒ 0x22 入包恒拒（宽高查不到）、CG BF 20 的召唤判据恒不合格。" +
                    $"试过的候选：{string.Join(" | ", itemTried)}");
            }

            // 价值覆盖表（第一百二十五轮，0x34 修理实装刀）：Data/Item/ItemValue.txt ——
            // 原版 qword_14321BBE0 挂链族（[ItemValue][Load] = sub_1403A1780）；修理计价基准价覆盖源。
            // 路径键 = [PathInfo] ItemValue（S21 Path.dat 实测 Item\ItemValue.txt）。
            // 缺件 ⇒ 空表（合成退回 Item.xml Value 底价，与 CustomJewel/ItemTable 同款降级）。
            string itemValuePath = GameServerConfig.ResolveDataPath(
                _config.ItemValueDataPath, AppContext.BaseDirectory, out string[] itemValueTried)
                ?? itemValueTried[0];
            _itemValueTable = ItemValueTable.Load(itemValuePath, _log);
            ItemValueTable.Install(_itemValueTable);

            // LuckyItem 树（原版 i_34，装载器 sub_1403AB6A0）：仓库存入禁存门的数据源。
            string luckySystemPath = GameServerConfig.ResolveDataPath(
                _config.LuckySystemDataPath, AppContext.BaseDirectory, out string[] luckySystemTried)
                ?? luckySystemTried[0];
            if (!LuckyItemTable.Load(luckySystemPath, _log))
            {
                _log.Warn(
                    "[LuckyItem] ★ 空表 ⇒ 仓库存入不查 LuckyItem（原版 sub_140395740 的门静默失效）。" +
                    $"试过的候选：{string.Join(" | ", luckySystemTried)}");
            }

            // ★ 经验倍率表（原版 CExperienceTable / sub_14035CCB0）：四条经验支最后一段 /100×率/100 的数据源。
            //   缺件 ⇒ 空表 ⇒ 倍率恒 100 = 与接线前逐拍一致（原版取率口同款缺省）。
            string experienceTablePath = GameServerConfig.ResolveDataPath(
                _config.ExperienceTableDataPath, AppContext.BaseDirectory, out string[] experienceTableTried)
                ?? experienceTableTried[0];
            if (!ExperienceRateTable.Load(experienceTablePath, _log))
            {
                _log.Warn(
                    "[ExperienceTable] ★ 空表 ⇒ 经验倍率恒 100（原版 sub_14035D070/sub_14035D130 的缺省支）。" +
                    $"试过的候选：{string.Join(" | ", experienceTableTried)}");
            }

            // ★ G-29 实例服 0x9A 入场档位表（sub_140209D60 的数据源）。
            //   缺件 ⇒ 空表 ⇒ 档位不可解 ⇒ 实例服入场拒绝 code 2（不伪造成功）。
            string eventMapEntryPath = GameServerConfig.ResolveDataPath(
                _config.EventMapEntryInfoDataPath, AppContext.BaseDirectory, out string[] eventMapEntryTried)
                ?? eventMapEntryTried[0];
            if (!EventMapEntryInfoTable.Load(eventMapEntryPath, _log))
            {
                _log.Warn(
                    "[EventMapEntry] ★ 空表 ⇒ 实例服 0x9A 入场档位不可解（拒绝 code 2，不发成功帧）。" +
                    $"试过的候选：{string.Join(" | ", eventMapEntryTried)}");
            }

            // ★ G-34 NPC 商店（2026-10-29）：ShopManager.txt + Shop\NNN - *.xml。
            //   缺件 ⇒ 空表：0x30 开店不成立、0x32/0x33 保持「无商店模型」拒绝支（同款降级，不崩）。
            string shopManagerPath = GameServerConfig.ResolveDataPath(
                _config.ShopManagerDataPath, AppContext.BaseDirectory, out string[] shopManagerTried)
                ?? shopManagerTried[0];
            string shopDirectory = ResolveShopDirectory(shopManagerPath);
            _shopTable = ShopTable.Load(shopManagerPath, shopDirectory, _log, out ShopTable.LoadReport shopReport);
            ShopTable.Install(_shopTable);
            if (shopReport.ShopsLoaded == 0)
            {
                _log.Warn(
                    $"[Shop] ★ 空表 ⇒ 0x30 开店不成立、0x32/0x33 恒走拒绝支。" +
                    $"试过的 ShopManager 候选：{string.Join(" | ", shopManagerTried)}；目录={shopDirectory}");
            }

            // ★ G-02 普通掉落两张表（必须在 _itemTable 之后：候选池按 Item.xml 的 Drop/Level 两列建桶）。
            //   路径键 = [PathInfo] ItemOptionRate（S21 Path.dat 实测 Item\ItemOptionRate.txt）。
            //   缺件 ⇒ 空表：候选池 0 桶 ⇒ 普通掉落不产出（与 ItemValue/MuunInfo 同款降级，不崩）。
            string optionRatePath = GameServerConfig.ResolveDataPath(
                _config.ItemOptionRateDataPath, AppContext.BaseDirectory, out string[] optionRateTried)
                ?? optionRateTried[0];
            _itemOptionRates = ItemOptionRateTable.Load(optionRatePath, _log);
            string gradeOptionPath = GameServerConfig.ResolveDataPath(
                _config.ItemGradeOptionDataPath, AppContext.BaseDirectory, out string[] gradeOptionTried)
                ?? gradeOptionTried[0];
            _itemGradeOptions = ItemGradeOptionTable.Load(gradeOptionPath, _log);
            string item380PathInfo = GameServerConfig.ResolveDataPath(_config.PathInfoDataPath,
                AppContext.BaseDirectory, out var item380PathInfoTried) ?? item380PathInfoTried[0];
            string item380Path = GameServerConfig.ResolvePathInfo(item380PathInfo, "380ItemType",
                _config.Item380TypeDataPath, AppContext.BaseDirectory, out _);
            _item380Types = Item380TypeTable.Load(item380Path, _log);
            Item380TypeTable.Install(_item380Types);
            _itemDropPool = ItemDropPool.Build(_itemTable, _item380Types);
            if (_itemDropPool.TotalRegistered == 0)
            {
                _log.Warn("[ItemDrop] ★ 候选池空 ⇒ 怪物普通掉落不产出（Item.xml 的 Drop 列全 0 或表未装载）");
            }
            else
            {
                _log.Info($"[ItemDrop] 候选池 {_itemDropPool.TotalRegistered} 条登记 / 选项权重表 {_itemOptionRates.RowCount} 行");
            }
            // 阈值 = 地图列[4] × ItemDropRate_AL[档] × 玩家率 /100 /100 ⇒ AL 全 0 时阈值恒 0，
            // 掉落静默全灭。原生缺键默认就是 0，而参考端 Common.dat 四档均 40 ⇒ 这是**部署面**的坑，
            // 必须显式喊出来（同 §八「缺键 ≠ 有意写 0」的审计口径）。
            if (_config.ItemDropRates.All(rate => rate == 0) && _itemDropPool.TotalRegistered > 0)
            {
                _log.Warn("[ItemDrop] ★ ItemDropRate_AL0..3 全为 0 ⇒ 普通掉落阈值恒 0，怪物不会掉任何物品。" +
                    "参考端 S21 Common.dat 四档均为 40；确认 GameServerInfo - Common.dat 已部署并含这四个键");
            }
            if (_itemOptionRates.RowCount == 0)
            {
                _log.Warn($"[ItemOptionRate] ★ 空表 ⇒ 掉落物品恒为 +0/无技能/无幸运/无追加（试过：{string.Join(" | ", optionRateTried)}）");
            }
            if (_itemGradeOptions.KindCount == 0)
            {
                _log.Warn($"[ItemGradeOption] ★ 空表 ⇒ 特殊卓越生成器不命中（试过：{string.Join(" | ", gradeOptionTried)}）");
            }
            else
            {
                _log.Info($"[ItemGradeOption] {_itemGradeOptions.KindCount} KindA / {_itemGradeOptions.OptionCount} option rows loaded");
            }

            // muun 表（第一百零六轮）：Data/Item/Muun - Settings/MuunInfo.xml —— rec[260] 五触发的
            // muun 区段数据源（原版 dword_149FDF2E8，56B/条；装载器 sub_1403E5870 先全表填 -1）。
            // 路径键 = [PathInfo] MuunInfo（S21 Path.dat 实测 Item\Muun - Settings\MuunInfo.xml）。
            // 缺件 ⇒ 全表保持未列态（-1）⇒ rec[260] 只余非表依赖支，编码走 LABEL_7 常态（不崩）。
            string muunInfoPath = GameServerConfig.ResolveDataPath(
                _config.MuunInfoDataPath, AppContext.BaseDirectory, out string[] muunTried)
                ?? muunTried[0];
            MuunInfoTable.InstallWithItemTable(MuunInfoTable.Load(muunInfoPath, _log), _itemTable);

            // ★ 第一百零七轮：Quest 两表（CG 0xA0/0xA2 的数据源）。
            // 路径链 = 原版 Path.dat 的 [PathInfo] Quest / QuestObjective（编排器 sub_14043EE40 语义：
            // 前缀 + 键值）。Path.dat 与 IniDocument 同格式 ⇒ 直接复用其解析。
            string pathInfoFile = GameServerConfig.ResolveDataPath(
                _config.PathInfoDataPath, AppContext.BaseDirectory, out string[] pathInfoTried)
                ?? pathInfoTried[0];
            LoadDataPlaneB1(pathInfoFile);
            LoadDataPlaneB2(pathInfoFile);
            LoadDataPlaneB3(pathInfoFile);
            LoadDataPlaneB3b(pathInfoFile);
            LoadDataPlaneB4(pathInfoFile);
            LoadDataPlaneB5(pathInfoFile);
            LoadDataPlaneB6(pathInfoFile);
            LoadDataPlaneB7(pathInfoFile);
            // ★ G-29 排期数据生产者（2026-11-02）：血堡件走原生同一个 [PathInfo] BloodCastle 键。
            //   此前总账把 BC 的开战时刻判成「件不在仓库 ⇒ 证据缺口」，实测两份厂商包里都有该件
            //   且 Path.dat:77 已登记路径 ⇒ 判据作废。缺件仍按空表降级（不拿猜测常数凑玩法）。
            string bloodCastlePath = GameServerConfig.ResolvePathInfo(
                pathInfoFile, "BloodCastle", _config.BloodCastleDataPath, AppContext.BaseDirectory,
                out string[] bloodCastleTried);
            BloodCastleEventTable.Install(BloodCastleEventTable.Load(bloodCastlePath, _log));
            if (!BloodCastleEventTable.Current.IsLoaded)
            {
                _log.Warn(
                    "[BloodCastle] ★ 空表 ⇒ [EventActivity] 没有件侧排期可用（只能靠 ini 显式 Schedule）。" +
                    $"试过：{string.Join(" | ", bloodCastleTried)}");
            }

            // ★ G-29 BossBattle 件面（2026-11-02 R172）：走原生同一个 [PathInfo] BossBattleEvent 键。
            //   该族是 Event.dat 八开关里唯一在部署件里真有值的（BossBattleEventSwitch = 1），
            //   时刻 / Boss / 任务三张表只在这个件里 ⇒ 缺件 = 出厂唯一允许开的活动没有数据面。
            string bossBattlePath = GameServerConfig.ResolvePathInfo(
                pathInfoFile, "BossBattleEvent", _config.BossBattleEventDataPath, AppContext.BaseDirectory,
                out string[] bossBattleTried);
            BossBattleEventTable.Install(BossBattleEventTable.Load(bossBattlePath, _log));
            if (!BossBattleEventTable.Current.IsLoaded)
            {
                _log.Warn(
                    "[BossBattleEvent] ★ 空表 ⇒ 该族无件侧排期，且 Boss/任务两面无从取值。" +
                    $"试过：{string.Join(" | ", bossBattleTried)}");
            }

            string questPath = GameServerConfig.ResolvePathInfo(
                pathInfoFile, "Quest", _config.QuestDataPath, AppContext.BaseDirectory, out string[] questTried);
            string questObjectivePath = GameServerConfig.ResolvePathInfo(
                pathInfoFile, "QuestObjective", _config.QuestObjectiveDataPath, AppContext.BaseDirectory,
                out string[] questObjectiveTried);
            // ★ 第一百零七轮续八：奖励表（sub_14042AA60 装 QuestReward.xml → 116 B 记录，
            //   消费方 sub_14042B990）。⚠ 施加侧依赖未取证的通知族 ⇒ 当前只装载、不消费。
            string questRewardPath = GameServerConfig.ResolvePathInfo(
                pathInfoFile, "QuestReward", _config.QuestRewardDataPath, AppContext.BaseDirectory,
                out string[] questRewardTried);
            QuestTable.Install(QuestTable.Load(questPath, _log));
            QuestObjectiveTable.Install(QuestObjectiveTable.Load(questObjectivePath, _log));
            QuestRewardTable.Install(QuestRewardTable.Load(questRewardPath, _log));
            if (QuestRewardTable.Current.Count == 0)
            {
                _log.Warn($"[QuestRewardTable] ★ 空表 ⇒ 0xA2 满足支无奖励可施（试过：{string.Join(" | ", questRewardTried)}）");
            }
            if (QuestTable.Current.Count == 0)
            {
                _log.Warn($"[QuestTable] ★ 空表 ⇒ 0xA2 恒「查无记录」（试过：{string.Join(" | ", questTried)}）");
            }

            if (QuestObjectiveTable.Current.Count == 0)
            {
                _log.Warn(
                    "[QuestObjectiveTable] ★ 空表 ⇒ 需求判定恒通过（原版同形，非「无需求」）。" +
                    $"试过：{string.Join(" | ", questObjectiveTried)}");
            }

            // ★ 2026-11-02 数值面第二族：GameServerInfo - Character.dat（原版 sub_140446410 / 1203 站点）。
            //   一手：调用点 sub_14043B140（shard_016.json 键 0x14043b140）硬编码
            //   `sub_140446410(a1, "GameServerInfo", ".\\Data\\GameServerInfo - Character.dat")`。
            //   ★ 相对序（与任务默认锚点相反，按证据前移）：主装载器 sub_14035DF70
            //   （shard_014.json 键 0x14035df70）的调用序是
            //   sub_14043B140（第 3 位，Character）… sub_14043F1B0（第 16 位，Skill.dat）
            //   ⇒ 本块必须落在 [SkillInfo] 块**之前**，否则次序与原版相反。
            //   2026-10-29 消费订正：字段也被 IDA 显示为 0x1444C54F0+4*slot 的全局名。
            //   已接通总倍率/职业倍率/PvP 对阵矩阵；事件、元素、减伤等剩余族另记，非全量闭合。
            string characterInfoPath = GameServerConfig.ResolveDataPath(
                _config.CharacterInfoDataPath, AppContext.BaseDirectory, out string[] characterInfoTried)
                ?? characterInfoTried[0];
            CharacterInfoTable characterInfo =
                CharacterInfoTable.Load(characterInfoPath, _log, out string? characterInfoError);
            CharacterInfoTable.Install(characterInfo);
            BindCharacterDamageInfo(characterInfo);
            if (characterInfoError is null && characterInfo.LoadedKeyCount > 0)
            {
                _log.Info(
                    $"[CharacterInfo] ★ Character.dat 装载完成：{characterInfo.LoadedKeyCount} 槽有值 / " +
                    $"{CharacterInfoTable.SourceKeys.Count} 个站点（PvP {characterInfo.GeneralDamageRatePvP} · " +
                    $"PvM {characterInfo.GeneralDamageRatePvM} · Duel {characterInfo.DuelDamageRate} · " +
                    $"MaxReduction {characterInfo.MaxDamageReductionRate}）" +
                    (characterInfo.MissingKeyCount > 0 ? $"；⚠ 缺键 {characterInfo.MissingKeyCount}（原版整族裁剪面）" : ""));
            }
            else
            {
                _log.Warn(
                    "[CharacterInfo] ★ Character.dat 未装载 ⇒ PvP/PvM 倍率与伤害常数全取原版第三参（整型多 0），" +
                    $"逐职业倍率静默空转。试过的候选：{string.Join(" | ", characterInfoTried)}" +
                    (characterInfoError is null ? "" : $"；原因：{characterInfoError}"));
            }

            // ★ 2026-11-01 数值面第一族：GameServerInfo - Skill.dat（原版 sub_140454CB0 / 187 槽）。
            //   一手：编排器 sub_14043F1B0 硬编码 `".\\Data\\GameServerInfo - Skill.dat"` 并在
            //   **Skill.xml 记录头装载之前**调 sub_140454CB0 —— 本块放在 Path.dat 解析之后、
            //   SkillTable 装载之前，保持同一相对次序（数值常数先于定义表就位）。
            //   SwordFuryConstA/B 已由 HitJudge / Lua CheckSkillRadio 消费；
            //   ManaShield/Greater*/Heal 等旧常数与 S21 Lua 字面公式的关系仍单独开放。
            string skillInfoPath = GameServerConfig.ResolveDataPath(
                _config.SkillInfoDataPath, AppContext.BaseDirectory, out string[] skillInfoTried)
                ?? skillInfoTried[0];
            SkillInfoTable skillInfo = SkillInfoTable.Load(skillInfoPath, _log, out string? skillInfoError);
            SkillInfoTable.Install(skillInfo);
            if (skillInfoError is null && skillInfo.LoadedKeyCount > 0)
            {
                _log.Info(
                    $"[SkillInfo] ★ Skill.dat 装载完成：{skillInfo.LoadedKeyCount} 槽有值 / " +
                    $"{SkillInfoTable.SourceKeys.Count} 个站点（ManaShield {skillInfo.ManaShieldConstA}/" +
                    $"{skillInfo.ManaShieldConstB}/{skillInfo.ManaShieldConstC} · MaxRate {skillInfo.ManaShieldMaxRate} · " +
                    $"Heal {skillInfo.HealConstA}/{skillInfo.HealConstB}）" +
                    (skillInfo.MissingKeyCount > 0 ? $"；⚠ 缺键 {skillInfo.MissingKeyCount}" : ""));
            }
            else
            {
                _log.Warn(
                    "[SkillInfo] ★ Skill.dat 未装载 ⇒ ManaShield/Greater*/Heal/Defense 常数全取原版第三参（多数 0），" +
                    $"战斗常数静默空转。试过的候选：{string.Join(" | ", skillInfoTried)}" +
                    (skillInfoError is null ? "" : $"；原因：{skillInfoError}"));
            }

            // ★ P0 活动发奖统一出口（2026-10-31）：两级装载 —— Manager 登记面 + 目录扫描。
            //   原版编排 = sub_14043D440：先 sub_140388970(managerPath)（MemScript 词法），
            //   再 FindFirstFile("EventItemBag\\*")，只对「已登记」下标调 sub_14037F690 装单袋 XML。
            //   路径键 = [PathInfo] EventItemBagManager / EventItemBag（S21 Path.dat 第 131/132 行）。
            //   ★ 目录键必须用 Directory.Exists 判定（ResolvePathInfo 只判 File.Exists）。
            //   ⚠ 接而未消费：本仓尚无活动发奖调用方 ⇒ 只装载 + 提供 TryGetManager/TryGetBag。
            string eventBagManagerPath = GameServerConfig.ResolvePathInfo(
                pathInfoFile, "EventItemBagManager", _config.EventItemBagManagerDataPath,
                AppContext.BaseDirectory, out string[] eventBagManagerTried);
            string eventBagDirectory = GameServerConfig.ResolvePathInfoDirectory(
                pathInfoFile, "EventItemBag", _config.EventItemBagDataDirectory,
                AppContext.BaseDirectory, out string[] eventBagDirTried);
            if (!File.Exists(eventBagManagerPath))
            {
                _log.Warn(
                    "[EventItemBagTable] ★ Manager 件未解析到 ⇒ 目录件全部按未登记跳过。" +
                    $"试过的候选：{string.Join(" | ", eventBagManagerTried)}");
            }

            if (!Directory.Exists(eventBagDirectory))
            {
                _log.Warn(
                    "[EventItemBagTable] ★ EventItemBag 目录未解析到。" +
                    $"试过的候选：{string.Join(" | ", eventBagDirTried)}");
            }

            EventItemBagTable.Install(EventItemBagTable.Load(eventBagManagerPath, eventBagDirectory, _log));

            // ★ 2026-11-02 数值面第二族：ChaosMix.dat / Event.dat / Custom.dat 三件（原版均硬编码路径）。
            //   一手：主编排器 sub_14035DF70（shard_014.json 键 0x14035df70）的装载序列 ——
            //     sub_14043B0A0（→ sub_140442E40，ChaosMix）第 2 步 ·
            //     sub_14043C7C0（→ sub_140453E80，Event）第 6 步 ·
            //     sub_14043B850（→ sub_140453A80 + sub_14032AFF0 + sub_140337BC0，Custom）第 12 步。
            //   ⇒ 本块内**必须**保持 ChaosMix → Event → Custom 这一相对次序（原版第 2 < 第 6 < 第 12）。
            //   位置差异如实登记：原版的 ChaosMix/Event 在 EventItemBag（第 7 步）**之前**，本块挂在
            //   EventItemBag 装载点之后（本仓 EventItemBag 的接线位更靠后）⇒ 三件相对 EventItemBag 各偏晚，
            //   但三件彼此次序不变、且三者与 EventItemBag 无数据依赖（各自独立数值面），故不改语义。
            //   ⚠ 接而未消费：**ChaosMix / Custom 两件仍是**「只装载 + 访问口 + 审计」，运行期消费点
            //   （合成判定 / Custom 挂机与商店）本仓未实现 ⇒ 不得读成「合成成功率 / Custom 商店已生效」。
            //   ★ Event.dat 已于 2026-10-30 首次接上生产消费（两条腿，见 EventEnableGate 与
            //     EventSwitchListProtocol）：0x1403D8CE0 的八族开关门控阶段机、
            //     DG 0x26 → sub_14035C4C0 的 A7/36 清单推送（后者在 --event-switch-list-test
            //     的端到端里真的把六帧打到了客户端 socket 上，且发哪几帧由两份件的字节决定）。
            string chaosMixPath = GameServerConfig.ResolveDataPath(
                _config.ChaosMixInfoDataPath, AppContext.BaseDirectory, out string[] chaosMixTried)
                ?? chaosMixTried[0];
            ChaosMixInfoTable chaosMixInfo = ChaosMixInfoTable.Load(chaosMixPath, _log, out string? chaosMixError);
            ChaosMixInfoTable.Install(chaosMixInfo);
            if (chaosMixError is null && chaosMixInfo.LoadedKeyCount > 0)
            {
                _log.Info(
                    $"[ChaosMixInfo] ★ ChaosMix.dat 装载完成：{chaosMixInfo.LoadedKeyCount}/{ChaosMixInfoTable.SiteCount} 站点 · " +
                    $"ChaosItemMixRate_AL0..3 = {chaosMixInfo.RateFor(ChaosMixRateFamily.ChaosItemMixRate, 0)}/" +
                    $"{chaosMixInfo.RateFor(ChaosMixRateFamily.ChaosItemMixRate, 1)}/" +
                    $"{chaosMixInfo.RateFor(ChaosMixRateFamily.ChaosItemMixRate, 2)}/" +
                    $"{chaosMixInfo.RateFor(ChaosMixRateFamily.ChaosItemMixRate, 3)}" +
                    (chaosMixInfo.MissingKeyCount > 0 ? $"；⚠ 缺键 {chaosMixInfo.MissingKeyCount}" : ""));
            }
            else
            {
                _log.Warn(
                    "[ChaosMixInfo] ★ ChaosMix.dat 未装载 ⇒ 合成倍率族全取原版第三参（多为 0），静默空转。" +
                    $"试过的候选：{string.Join(" | ", chaosMixTried)}" +
                    (chaosMixError is null ? "" : $"；原因：{chaosMixError}"));
            }

            string eventInfoPath = GameServerConfig.ResolveDataPath(
                _config.EventInfoDataPath, AppContext.BaseDirectory, out string[] eventInfoTried)
                ?? eventInfoTried[0];
            EventInfoTable eventInfo = EventInfoTable.Load(eventInfoPath, _log, out string? eventInfoError);
            EventInfoTable.Install(eventInfo);
            if (eventInfoError is null && eventInfo.LoadedKeyCount > 0)
            {
                _log.Info(
                    $"[EventInfo] ★ Event.dat 装载完成：{eventInfo.LoadedKeyCount}/{EventInfoTable.SiteCount} 站点 · " +
                    $"Kanturu={eventInfo.KanturuEvent} · ImperialGuardian={eventInfo.ImperialGuardianEvent} · " +
                    $"BossBattle={eventInfo.BossBattleEventSwitch} · PlayTime={eventInfo.PlayTimeEventSwitch}" +
                    (eventInfo.MissingKeyCount > 0 ? $"；⚠ 缺键 {eventInfo.MissingKeyCount}（取第三参 0）" : ""));
            }
            else
            {
                _log.Warn(
                    "[EventInfo] ★ Event.dat 未装载 ⇒ 活动开关全取原版第三参 0（全部视为关闭）。" +
                    $"试过的候选：{string.Join(" | ", eventInfoTried)}" +
                    (eventInfoError is null ? "" : $"；原因：{eventInfoError}"));
            }

            string customInfoPath = GameServerConfig.ResolveDataPath(
                _config.CustomInfoDataPath, AppContext.BaseDirectory, out string[] customInfoTried)
                ?? customInfoTried[0];
            CustomInfoTable customInfo = CustomInfoTable.Load(customInfoPath, _log, out string? customInfoError);
            CustomInfoTable.Install(customInfo);
            if (customInfoError is null && customInfo.LoadedKeyCount > 0)
            {
                int customAttackSwitch = customInfo.GetGlobal("CustomAttackSwitch");
                int customStoreSwitch = customInfo.GetGlobal("CustomStoreSwitch");
                _log.Info(
                    $"[CustomInfo] ★ Custom.dat 装载完成：{customInfo.LoadedKeyCount}/{CustomInfoTable.SiteCount} 站点 · " +
                    $"Arena={customInfo.CustomArenaSwitch} · CustomAttack={customAttackSwitch} · " +
                    $"CustomStore={customStoreSwitch} · 未读键 {CustomInfoTable.UnreadFileKeys.Count}" +
                    (customInfo.MissingKeyCount > 0 ? $"；⚠ 缺键 {customInfo.MissingKeyCount}（取第三参）" : ""));
            }
            else
            {
                _log.Warn(
                    "[CustomInfo] ★ Custom.dat 未装载 ⇒ Custom 运营开关全取原版第三参，静默空转。" +
                    $"试过的候选：{string.Join(" | ", customInfoTried)}" +
                    (customInfoError is null ? "" : $"；原因：{customInfoError}"));
            }

            // SetItemType 链接表（+32 支 A 门 · qword_1445265D8）
            string setTypePath = GameServerConfig.ResolveDataPath(
                _config.SetItemTypeDataPath, AppContext.BaseDirectory, out string[] setTypeTried)
                ?? setTypeTried[0];
            ItemSetTypeTable setType = ItemSetTypeTable.Load(setTypePath, _log);
            _itemSetTypeTable = setType;
            ItemDurability.InstallSetTypeTable(setType);
            if (setType.Count == 0)
            {
                _log.Warn(
                    "[SetItemType] ★ 空表 ⇒ +32 支 A 恒跳过。" +
                    $"试过的候选：{string.Join(" | ", setTypeTried)}");
            }

            // Effect 表（CG BF 20 激活/移除子路的判据料）。★ 第二十六轮：先解析路径再装载。
            // 原由：配置默认值 `..\Data\Effect.txt` 只对**原版部署布局 + 该布局下的工作目录**成立，
            // 从 checkout 直接跑 dll 时它落到仓库外 ⇒ 这条默认装载路径**从来没被台架走到过**
            // （各套台架都自注临时路径，见总账 §三十八.2）。
            // ✅ 对账口径第二十七轮闭合：上一轮部署的是 **S20.2-3 代**的件（自印 384 行 / 绑定 99），
            // 而总账 §31.4 的 live RPM = **395 / 108** 是从**跑着的 S21 GS** 读的 ⇒ 差 11/9 的真因是**代别**，
            // 不是"运行期补行"也不是"探针计数不可信"。换挂 S21 代的件后本行自印应为 395 / 108
            // （S21 = S20 的严格超集：多 11 行,其中 9 行新绑定主码 10623..10631,共同主码取值零差异 —— 见总账 §四十.2）。
            string effectPath = GameServerConfig.ResolveDataPath(
                _config.EffectDataPath, AppContext.BaseDirectory, out string[] effectTried)
                ?? effectTried[0];
            _effectTable = EffectTable.Load(effectPath, _log);
            if (_effectTable.Count == 0)
            {
                // ★ 空表/缺失 ⇒ 定义表保持「未装载」（不伪造已装载）：TryGet 恒 false，
                //   AddEffect 走已登记的「无表」路径 —— 与下面的 WARN 同一语义。
                GameObjectEffectTable.Clear();
                // 空表 ⇒ 归宿④ 事实上不启用（激活一律落兜底 0xFF）。包面**一律不额外改动**：
                // 原版该表恒非空 ⇒ 「表空时该怎么走」没有一手对应物，故不自造拒绝分支，
                // 只把静默抬成一条 WARN 并列出试过的路径（★ 「装载失败 ⇒ 显式拒绝启用该路」
                // 之所以不做，理由与这条同源，已登记总账 §三十九）。
                _log.Warn(
                    "[EffectTable] ★ 空表 ⇒ CG BF 20 的效果开关路（归宿④）不生效：激活必回兜底 0xFF。" +
                    $"试过的候选：{string.Join(" | ", effectTried)}");
            }
            else
            {
                // ★ 定义表接线（原版装载器 sub_140352BB0，同一份 Effect.txt）：逐行映射为
                //   Parameter 的 500 槽记录；未出现的行 TryGet 恒 false（等价原版预填 +8 = -1）。
                int definitions = GameObjectEffectTable.LoadFromEffectTable(_effectTable);
                _log.Info(
                    $"[EffectTable] ★ Parameter 定义表已接线（sub_140352BB0）：{definitions} 条 / " +
                    $"EffectTable {_effectTable.Count} 行" +
                    (definitions == _effectTable.Count ? "（逐行对账一致）" : "（⚠ 对账不一致）"));
            }

            // 采矿表（CG 0x4C/00-01 的 (Index, Stage) 路由表）。处理器已在 Mining 分部接线；
            // Data/Mining.txt 随构建及发布输出，空表仍明确告警。
            string miningPath = GameServerConfig.ResolveDataPath(
                _config.MiningDataPath, AppContext.BaseDirectory, out string[] miningTried)
                ?? miningTried[0];
            MiningTable mining = MiningTable.Load(miningPath, _log);
            MiningTable.Install(mining);
            string defaultClassPath = GameServerConfig.ResolvePathInfo(pathInfoFile, "DefaultClassInfo",
                "Data/Character/DefaultClassInfo.txt", AppContext.BaseDirectory, out _);
            _defaultClassInfo = DefaultClassInfoTable.Load(defaultClassPath, _log);
            if (mining.Count == 0)
            {
                _log.Warn("[Mining] ★ 空表 ⇒ 采矿 (0x4C/00-01) 无路由表，起手请求将返回结果码 3。" +
                    $"试过的候选：{string.Join(" | ", miningTried)}");
            }

            // 技能表（大师技能树）。★ 第三十六轮 · A 刀：两个数据源**顺序即语义** ——
            // Skill.xml 写记录头 408 B（+0 自索引 / +276 Radio / +340 SkillUseType / 16 个职业标志），
            // MasterSkillTree.xml 写 16 个职业块（记录 + 408 + 136×Class）。
            // 顺序反了 ⇒ 类型门（+340 ∈ {3,4}）全灭 ⇒ 原版形态是**「技能树全空」而不是崩**（取证档 §3.1）。
            // 本装载器把两阶段串在**一个调用**里，调用方无从搞错；顺序门另有自检用例证明它确实咬人。
            string skillXmlPath = GameServerConfig.ResolveDataPath(
                _config.SkillDataPath, AppContext.BaseDirectory, out string[] skillTried)
                ?? skillTried[0];
            string masterTreePath = GameServerConfig.ResolveDataPath(
                _config.MasterSkillTreeDataPath, AppContext.BaseDirectory, out string[] masterTreeTried)
                ?? masterTreeTried[0];
            // 公式表（值块的数据源）—— 必须在技能表**之前**就绪，否则职业块不留值块。
            string formulaPath = GameServerConfig.ResolveDataPath(
                _config.FormulaDataPath, AppContext.BaseDirectory, out string[] formulaTried)
                ?? formulaTried[0];
            FormulaTable? formulaTable = null;
            if (File.Exists(formulaPath))
            {
                formulaTable = FormulaTable.Load(formulaPath, _log, out string? formulaError);
                FormulaSection? skillTree = formulaTable.FindSection(FormulaTable.SkillTreeType);
                _log.Info(
                    $"[FormulaTable] 装载完成：{formulaTable.Sections.Count} 段 / {formulaTable.Count} 条公式；" +
                    $"//SkillTree(type {FormulaTable.SkillTreeType}) = {skillTree?.Formulas.Count ?? 0} 条" +
                    (formulaError is null ? "" : $"；⚠ {formulaError}"));
            }
            else
            {
                _log.Warn(
                    "[FormulaTable] ★ 未装载 ⇒ 大师技能树职业块**值块**留空（GetMasterSkillValue 恒 0）" +
                    "、公式族 6 个 Lua API 一律返回 0；" +
                    $"试过的候选：{string.Join(" | ", formulaTried)}");
            }

            // ★ 公式族 Lua API 从静态位取表（公式族收 DynValue，取不到宿主装载器的作用域）。
            FormulaTable.Install(formulaTable);

            // 强化技能表（第三十九轮）。⚠ 与大师树**无顺序依赖**（不共用记录头）；但值块同样依赖公式表。
            string enhanceTreePath = GameServerConfig.ResolveDataPath(
                _config.EnhanceSkillTreeDataPath, AppContext.BaseDirectory, out string[] enhanceTried)
                ?? enhanceTried[0];
            IReadOnlyList<GameObjectEnhanceSkillTable.Definition> enhanceDefinitions =
                EnhanceSkillTreeXmlLoader.Load(enhanceTreePath, formulaTable, _log, out EnhanceSkillTreeLoadReport enhanceReport);
            if (enhanceReport.Ok && enhanceDefinitions.Count > 0)
            {
                GameObjectEnhanceSkillTable.Load(enhanceDefinitions);
                _log.Info(
                    $"[EnhanceSkillTree] 装载完成：记录 {enhanceDefinitions.Count}" +
                    $"（值块已装 {enhanceReport.FormulaEvaluated} · 留空 {enhanceReport.FormulaMissing}" +
                    $" · Skill 越界拒 {enhanceReport.SkillIndexRejected}）");
            }
            else
            {
                _log.Warn(
                    "[EnhanceSkillTable] ★ 未装载 ⇒ GetEnhanceSkillValue 恒 0。试过的候选：" +
                    $"{string.Join(" | ", enhanceTried)}" +
                    (enhanceReport.Error is null ? "" : $" ; 原因：{enhanceReport.Error}"));
            }

            // 强化被动表（第四十四轮）。值块同样依赖公式表（type 3，等级 1..40）；与强化主表无顺序依赖。
            string passiveTreePath = GameServerConfig.ResolveDataPath(
                _config.EnhanceSkillTreePassiveDataPath, AppContext.BaseDirectory, out string[] passiveTried)
                ?? passiveTried[0];
            IReadOnlyList<GameObjectEnhanceSkillPassiveTable.Definition> passiveDefinitions =
                EnhanceSkillTreePassiveXmlLoader.Load(passiveTreePath, formulaTable, _log, out EnhanceSkillTreePassiveLoadReport passiveReport);
            if (passiveReport.Ok && passiveDefinitions.Count > 0)
            {
                GameObjectEnhanceSkillPassiveTable.Load(passiveDefinitions);
                _log.Info(
                    $"[EnhanceSkillTreePassive] 装载完成：记录 {passiveDefinitions.Count}" +
                    $"（公式段已装 {passiveReport.SegmentsEvaluated} · 留空 {passiveReport.SegmentsMissing}" +
                    $" · Group 门拒 {passiveReport.GroupRejected} · Skill 越界拒 {passiveReport.SkillIndexRejected}）");
            }
            else
            {
                _log.Warn(
                    "[EnhanceSkillTreePassive] ★ 未装载 ⇒ 被动树查询恒空。试过的候选：" +
                    $"{string.Join(" | ", passiveTried)}" +
                    (passiveReport.Error is null ? "" : $" ; 原因：{passiveReport.Error}"));
            }

            // MagicField 表（第四十四轮）。不依赖公式表；Field 按 Type 直索引、Effect 按 ID 直索引。
            string magicFieldPath = GameServerConfig.ResolveDataPath(
                _config.MagicFieldDataPath, AppContext.BaseDirectory, out string[] magicTried)
                ?? magicTried[0];
            (IReadOnlyList<MagicFieldTable.FieldDefinition> magicFields,
                IReadOnlyList<MagicFieldTable.BuffDefinition> magicBuffs) =
                MagicFieldXmlLoader.Load(magicFieldPath, _log, out MagicFieldLoadReport magicReport);
            if (magicReport.Ok && magicFields.Count > 0)
            {
                MagicFieldTable.Load(magicFields, magicBuffs);
                _log.Info(
                    $"[MagicField] 装载完成：Field {magicReport.FieldCount} / Effect {magicReport.EffectCount}");
            }
            else
            {
                _log.Warn(
                    "[MagicField] ★ 未装载 ⇒ 异常场/buff 查询恒空。试过的候选：" +
                    $"{string.Join(" | ", magicTried)}" +
                    (magicReport.Error is null ? "" : $" ; 原因：{magicReport.Error}"));
            }

            // 传送表（第四十六轮）：原版 [ServerInfo] Move loaded successfully 块（sub_14043ECA0）
            // 按 Gate → Move → MoveSummon → FreeChannelSwitch 次序装载；本轮接前两件。
            string gatePath = GameServerConfig.ResolveDataPath(
                _config.GateDataPath, AppContext.BaseDirectory, out string[] gateTried)
                ?? gateTried[0];
            IReadOnlyList<TeleportTables.GateEntry> gateEntries =
                TeleportTableLoader.LoadGates(gatePath, _log, out GateTableLoadReport gateReport);
            string movePath = GameServerConfig.ResolveDataPath(
                _config.MoveDataPath, AppContext.BaseDirectory, out string[] moveTried)
                ?? moveTried[0];
            IReadOnlyList<TeleportTables.MoveEntry> moveEntries =
                TeleportTableLoader.LoadMoves(movePath, _log, out MoveListLoadReport moveReport);
            if (gateReport.Ok && gateEntries.Count > 0)
            {
                TeleportTables.LoadGates(gateEntries);
            }

            if (moveReport.Ok && moveEntries.Count > 0)
            {
                TeleportTables.LoadMoves(moveEntries);
            }

            if (gateReport.Ok && moveReport.Ok && TeleportTables.GateCount > 0)
            {
                _log.Info(
                    $"[ServerInfo] Move loaded successfully（Gate {TeleportTables.GateCount} / Move {TeleportTables.MoveCount}）" +
                    (gateReport.IndexRejected > 0 || moveReport.IndexRejected > 0
                        ? $"（越界拒 Gate {gateReport.IndexRejected} / Move {moveReport.IndexRejected}）"
                        : ""));
            }
            else
            {
                _log.Warn(
                    "[Move] ★ 未装载 ⇒ CG 0x55 / MoveObjectTo 门② 按原版零表形态运行。试过的候选：" +
                    $"{string.Join(" | ", gateTried.Concat(moveTried))}" +
                    (gateReport.Error is null ? "" : $"；Gate：{gateReport.Error}") +
                    (moveReport.Error is null ? "" : $"；Move：{moveReport.Error}"));
            }

            // ★ 2026-11-03（高/危报告 TeleportTables.cs:234）：**坏表不得静默生效**。
            //   此前 TryOpen 失败只写一格 report.Error、Index 越界只计数，服务照常启动 ⇒
            //   一张写坏的 Gate.xml 会让所有走门请求按「零表形态」跑（走门全放行/全失败，取决于调用方）。
            //   原版口径是装载失败即 ExitProcess(1)、gate index 越界亦为致命报错
            //   （S12 Init / 原版 sub_140360D00）。此处按「文件存在 ⇒ 失败即阻断启动」收口：
            //   * 缺文件仍是宽容档（最小部署可以不带 Gate.xml，装载为空 ⇒ 走门请求无表可查）；
            //   * 文件在但解析失败/根元素不符/Index 越界 ⇒ 直接抛，启动失败并留下可读原因。
            if (File.Exists(gatePath) && !gateReport.Ok)
            {
                throw new InvalidDataException(
                    $"[Gate] 表存在但装载失败，按原版口径阻断启动：{gatePath}（{gateReport.Error}）");
            }

            if (gateReport.IndexRejected > 0)
            {
                throw new InvalidDataException(
                    $"[Gate] Index 越界 {gateReport.IndexRejected} 行（域 0..{TeleportTables.GateSlotCount - 1}），"
                    + $"按原版口径阻断启动：{gatePath}");
            }

            if (File.Exists(movePath) && !moveReport.Ok)
            {
                throw new InvalidDataException(
                    $"[Move] 表存在但装载失败，按原版口径阻断启动：{movePath}（{moveReport.Error}）");
            }

            if (moveReport.IndexRejected > 0)
            {
                throw new InvalidDataException(
                    $"[Move] Index 越界 {moveReport.IndexRejected} 行（域 0..{TeleportTables.MoveSlotCount - 1}），"
                    + $"按原版口径阻断启动：{movePath}");
            }

            // 地图碰撞位图（第五十轮）：原版编排器 sub_14043E590（与 [ServerInfo] Move 块同批）
            // 先装 MapAttribute.xml（sub_1402504A0）再循环 0..244 读 Terrain\<FileName>.att
            // （sub_1403AE5D0 → CMapClass+24 位图 / +32 宽 / +36 高）；缺文件 = 原版 fopen 失败 = 空像放行。
            MapCollisionTables.Clear();
            string mapAttributePath = GameServerConfig.ResolveDataPath(
                _config.MapAttributeDataPath, AppContext.BaseDirectory, out string[] mapAttrTried)
                ?? mapAttrTried[0];
            IReadOnlyList<MapCollisionTables.MapEntry> mapEntries =
                MapCollisionLoader.LoadMapAttributes(mapAttributePath, _log, out MapAttributeLoadReport mapAttrReport);
            if (mapAttrReport.Ok && mapEntries.Count > 0)
            {
                MapCollisionTables.LoadMaps(mapEntries);
                // Terrain 目录无独立配置键（原版从基准目录拼 "Terrain\\%s"）：
                // 从 MapAttribute.xml 落点推导 —— Data\Move\MapAttribute.xml ⇒ ..\Terrain（同布局镜像）。
                string terrainDirectory = Path.GetFullPath(
                    Path.Combine(Path.GetDirectoryName(mapAttributePath) ?? ".", "..", "Terrain"));
                MapCollisionLoader.LoadTerrains(terrainDirectory, _log, out TerrainLoadReport terrainReport);
                _log.Info(
                    $"[ServerInfo] MapAttribute loaded successfully（Map {MapCollisionTables.MapCount} / 位图 {MapCollisionTables.BitmapCount} / 缺失 {terrainReport.Missing}）" +
                    (terrainReport.Missing > 0
                        ? $"：{string.Join(" / ", terrainReport.MissingNames)} 等（原版 fopen 失败像，空图放行）"
                        : ""));
            }
            else
            {
                _log.Warn(
                    "[MapAttribute] ★ 未装载 ⇒ 落点随机化按零尺寸位图全放行。试过的候选：" +
                    $"{string.Join(" | ", mapAttrTried)}" +
                    (mapAttrReport.Error is null ? "" : $"；原因：{mapAttrReport.Error}"));
            }

            IReadOnlyList<GameObjectMasterSkillTable.Definition> skillDefinitions =
                SkillTableXmlLoader.Load(skillXmlPath, masterTreePath, formulaTable, _log, out SkillTableLoadReport skillReport);
            if (skillReport.Ok && skillDefinitions.Count > 0)
            {
                GameObjectMasterSkillTable.Load(skillDefinitions);
                _log.Info(
                    $"[SkillTable] 装载完成：记录头 {skillReport.HeaderRecords} / 大师树行 {skillReport.MasterTreeRows}" +
                    $" ⇒ 记录 {skillDefinitions.Count} / 职业块 {skillReport.ClassBlocks}" +
                    $"（类型门拒 {skillReport.TypeGateRejected} · 无记录头拒 {skillReport.MissingHeader}" +
                    $" · 职业越界拒 {skillReport.ClassIndexRejected} · 技能号越界拒 {skillReport.SkillIndexRejected}）" +
                    $"；值块已装 {skillReport.LoadedClassValues} 个职业（求值 {skillReport.FormulaEvaluated}）" +
                    $" · 待装 {skillReport.ValueSlotsPending} 槽" +
                    $" · ExtValue 查无公式 {skillReport.FormulaMissing}" +
                    $" · 占位符多于实参 {skillReport.FormulaArgsMissing}");
            }
            else
            {
                _log.Warn(
                    "[SkillTable] ★ 未装载 ⇒ 技能族的**定义侧**（TryGetDefinition：半径 / 类型门 / 职业标志）" +
                    "与值块**都**不可用。试过的候选：" +
                    $"Skill.xml {string.Join(" | ", skillTried)} ; " +
                    $"MasterSkillTree.xml {string.Join(" | ", masterTreeTried)}" +
                    (skillReport.Error is null ? "" : $" ; 原因：{skillReport.Error}"));
            }

            // ★ G-06 前置：Skill.xml 的记录头字段（原版 sub_140460550；2584B 记录前 408B）。
            // 仅安装一手已定的 dword 字段；不填 Name 字节或 MasterSkillTree 的 +408.. 类块。
            GameObjectSkillRecordTable.Clear();
            IReadOnlyList<GameObjectSkillRecordTable.Definition> skillRecordFields =
                SkillTableXmlLoader.LoadSkillRecordFields(skillXmlPath, _log, out SkillRecordFieldLoadReport skillRecordReport);
            if (skillRecordReport.Ok && skillRecordFields.Count > 0)
            {
                GameObjectSkillRecordTable.Load(skillRecordFields);
                _log.Info(
                    $"[SkillRecord] 装载 Skill.xml 已证字段：{skillRecordReport.Records} 条" +
                    $"（Index 越界拒 {skillRecordReport.IndexRejected} · 重复 Index {skillRecordReport.DuplicateIndex}）");
            }
            else
            {
                _log.Warn(
                    "[SkillRecord] ★ SkillRecordField 不接 ⇒ CheckSkill* 记录门保持拒绝。试过的候选：" +
                    $"{string.Join(" | ", skillTried)}" +
                    (skillRecordReport.Error is null ? "" : $"；原因：{skillRecordReport.Error}"));
            }

            // Slice-2: client-facing game port
            LoadChatRuntime();
            _clientListener = new ClientListener(_config, _log, _census, _options.UseTransportCipher, _clientIpControl);

            // ★ 2026-11-03（高/危报告 GameServerConfig.cs:7）：`MaxWorkerThread` 此前零消费者。
            //   原生按它建 worker 线程池；托管侧等价物 = 线程池最小线程数（不设上限：
            //   上限交给运行时，避免把 IO 回调线程饿死）。只在 > 0 时生效，缺省 8 与运行时缺省相近。
            if (_config.MaxWorkerThread > 0)
            {
                ThreadPool.GetMinThreads(out int workerMin, out int ioMin);
                if (workerMin < _config.MaxWorkerThread)
                {
                    bool raised = ThreadPool.SetMinThreads(_config.MaxWorkerThread, ioMin);
                    _log.Info(
                        $"[ServerInfo] MaxWorkerThread={_config.MaxWorkerThread} ⇒ SetMinThreads({workerMin}→{_config.MaxWorkerThread}) " +
                        $"{(raised ? "ok" : "rejected by runtime")}");
                }
            }

            _log.Info(_config.UseControlIp
                ? "[IP control] native connection counter enabled (no AllowableIpList file)"
                : "[IP control] UseControlIP!=1: connection counter disabled");

            _lua.NoticeSend = CreateLuaNoticeSender(_clientListener);
            _lua.PacketSend = CreateLuaPacketSender(_clientListener);

            // ★ 发送族（第四十轮）：把「按对象槽号发一帧」注入 Lua 宿主层。
            //   对象槽号 == 会话号（GameObjectTable.GetUser 就是这么查的：TryGetSession(index)）。
            //   未注入 ⇒ 发送类 API 一律不发并计数（不假装发过）。
            LuaCalcHostApi.SendFrame = (objectIndex, frame) =>
            {
                if (!_clientListener.TryGetSession(objectIndex, out ClientSession? session) || session is null)
                {
                    return false;
                }

                _ = SendToClientAsync(session, frame.ToArray());
                return true;
            };

            // ★ 内部通道出口（第九十六轮）：`GDWareHouseReducePenaltyMoney` 的 40B DEVS 帧走 GS→DS 上游。
            //   原版 = sub_1404CA2E0(qword_144829228, 帧, 0x28)（通道对象队列化后由 worker 写 GS→DS socket）；
            //   重写版直写 DataServer 上游 —— 同一去路，逐字节同帧。未连上 ⇒ 不发（返回 false）。
            LuaCalcHostApi.SendToDataServer = frame =>
            {
                if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
                {
                    return false;
                }

                return TrySubmitDataServerFrame(ds, frame);
            };

            // ★ 地图移动引擎的回帧出口（第五十二轮）：GCTeleportSend（C3 0C 1C，12B）走同一条缝。
            MapMoveEngine.SendFrame = (index, frame) =>
            {
                bool sent = LuaCalcHostApi.SendFrame?.Invoke(index, frame) ?? false;
                if (frame.Length >= 4 && frame[2] == 0x1C
                    && _mapBeforeLocalMove.TryRemove(index, out int oldMap)
                    && _objectTable?.GetUser(index) is { } moved
                    && moved.TryGet("Map", out object? rawMap))
                {
                    int newMap = Convert.ToInt32(rawMap);
                    if (newMap != oldMap)
                    {
                        _pendingLuaMapChanges.Enqueue((index, oldMap, newMap));
                    }
                }
                return sent;
            };

            // ★ RegenOk 握手的对象解析（第五十三轮）：对应原版全局 n0x658F_30[]。
            MapMoveEngine.ResolveObject = index => _objectTable?.GetUser(index);
            MapMoveEngine.BuildLanguageNotice = messageId =>
                _chatRuntime.Messages.TryGetValue(messageId, out string? languageText)
                    && languageText is { Length: > 0 }
                    ? GmCommandProtocol.BuildNoticeFrame(languageText)
                    : null;
            MapMoveEngine.RouteMapServer = (player, map, x, y) =>
            {
                int oldMap = GetGoInt(player, "Map");
                bool? result = RouteMapServer(player, map, x, y);
                if (!result.HasValue && oldMap != map)
                    _mapBeforeLocalMove[player.Index] = oldMap;
                return result;
            };

            // ★ 视口广播出口（第五十五轮）：技能攻击的 75 项广播与销毁广播走同一条缝。
            ViewportTables.SendFrame = LuaCalcHostApi.SendFrame;

            // ★ 辅助族（第四十一轮）：CGItemDropRecv **不是发帧**，而是**注入一条 CG 0x23 掉落请求** ——
            //   原版把帧交给 sub_140396E60（= CG 0x23 的 handler）⇒ 这里直接接**既有 0x23 路**。
            //   帧布局逐字节吻合：`[3]=X · [4]=Y · [5]=槽`（原版缓冲头 3 字节未初始化、handler 不读 ⇒ 本实装补合法头）。
            LuaCalcHostApi.InjectItemDrop = (objectIndex, slot, dropX, dropY, mode) =>
            {
                if (!_clientListener.TryGetSession(objectIndex, out ClientSession? target) || target is null)
                {
                    return false;
                }

                byte[] frame =
                [
                    0xC1,
                    0x06,
                    ItemFamilyProtocol.CgItemDrop,
                    (byte)dropX,
                    (byte)dropY,
                    (byte)slot,
                ];
                _ = mode;
                HandleItemDrop(target, frame);
                return true;
            };            _clientListener.FrameReceived += OnClientFrameReceived;

            // ★ 对象表必须绑在**这个** listener 上（AttachLuaInterpreter 早于此运行，
            //   那时没有 listener，故那时不建表）。这里才是唯一合法的绑定点。
            GameObjectTable objectTable = new(_clientListener);
            _objectTable = objectTable;
            LoadMonsterWorld(objectTable);
            // ★ 槽回收 ⇒ 同步失效该槽的 Lua 对象包装器（复刻原版 luaL_ref 的槽身份语义）。
            //   漏挂的后果：槽被复用后 GetUser 返回上一个会话的包装器（指向已 Dispose 的会话）。
            _clientListener.SessionSlotReleased += objectTable.Forget;
            // ★ F-4：OnCharacterClose 必须挂在**锁外前哨** SessionClosingEarly，不能挂 SessionClosing
            //   （后者在 ActionSync 内触发；持 ActionSync 进 Lua 违反锁序，会与 InjectItemDrop 成 ABBA）。
            //   时机仍早于 SaveCharacter/SessionClosing ⇒ 会话还是 InGame、GetUser 仍可取到对象。
            //   原版锚点：shard_016 0x1403F2950，钩子 → DelCharacterInfo → 清名字。
            _clientListener.SessionClosingEarly += session => _ = DispatchCharacterCloseHook(session);
            _clientListener.SessionClosing += session =>
            {
                if (objectTable.GetUser((int)session.Id) is { } player)
                {
                    DynamicMapOccupancy.Release(player);
                }
            };
            // （旧 MonsterVisibility.Forget 钩子随 2026-10-25 统一视口轮退役；怪物侧状态由
            //   ViewportTables.Release + 收割/修剪统一清理，不再有第二份按会话记的成员表。）
            _clientListener.SessionClosing += session => _normalAttackAt.TryRemove(session, out _);
            _clientListener.SessionClosing += _itemSerialRequests.Cancel;
            _clientListener.SessionClosing += _antiHack.ForgetSession;
            // ★ 2026-11-03（高/危报告 LuaBridgeHost.cs:499）：0xFE 累加缓冲随会话拆链释放
            //   （此前全类零 Remove ⇒ 断线会话永久占内存，且槽号复用后新会话读到旧缓冲）。
            //   ★ 必须挂 **SessionClosingEarly**（在 ActionSync 之外触发）：SessionClosing 的订阅者
            //     全在 `session.ActionSync` 持有期内被调用，而 ForgetSession 要进 Lua 执行门 ⇒
            //     「持 ActionSync 等 Lua 门」正是本仓锁序不变式明令禁止的那条边（实测会把登录链挂死）。
            _clientListener.SessionClosingEarly += session => _lua.ForgetSession((int)session.Id);
            // ★ 2026-10-25 JS 联动轮：认证会话下线即发 C1 38 02（原 sub_1404A8540 对象拆除路径，GG-03）；
            //   人数变化由 GroundTick 的脏检查拍上报（TickJoinUserCount）。
            _clientListener.SessionClosing += SendJoinDisconnect;
            _clientListener.SessionClosing += SendExOffline;
            _clientListener.SessionClosing += session => SendWhisperDirectory(session, false);
            _clientListener.SessionClosing += ForgetGensFamily;
            _clientListener.SessionClosing += ForgetAmsData;
            _clientListener.SessionClosing += ForgetDeathRecovery;
            _clientListener.SessionClosing += ForgetCharacterExtensions;
            _clientListener.SessionClosing += ForgetMasterSkillTree;
            _clientListener.SessionClosing += session => _npcShopSessions.TryRemove(session.Id, out _);
            _clientListener.SessionClosing += ForgetCashShop;
            _clientListener.SessionClosing += ForgetPeriodicItems;
            _clientListener.SessionClosing += ForgetMining;
            _clientListener.SessionClosing += ForgetHuntingOpen;
            _clientListener.SessionClosing += ForgetBattlePass;
            _clientListener.SessionClosing += ForgetLabyrinthLeague;
            _clientListener.SessionClosing += ForgetQuestDataServerState;
            _clientListener.SessionClosing += ForgetWarehouseSession;
            _clientListener.SessionClosing += ForgetChatDataServerState;
            // ★ 2026-10-27 交易轮：必须在 SaveCharacter 之前 —— 交易窗物品先回包，
            //   否则下线存档会把「已摘进交易窗、尚未退回」的物品丢在容器里。
            _clientListener.SessionClosing += CloseTradeOnDisconnect;
            _clientListener.SessionClosing += session => SaveCharacter(session, "disconnect/shutdown");

            // ★ 第一百零三轮（§四-42 的<b>强制配套</b>，不是可选清理）：会话号自本轮起可复用，
            //   于是「按槽索引存的派生态」从**只是内存泄漏**升格为**正确性问题** ——
            //   不挂这两条，新占用者会继承上一个玩家的视口数组与 RegenOk 握手待办。
            _clientListener.SessionSlotReleased += ViewportTables.Release;
            _clientListener.SessionSlotReleased += ClearPersonalShopPending;
            _clientListener.SessionSlotReleased += MapMoveEngine.ForgetIndex;
            _clientListener.SessionSlotReleased += slot => _walkStates.TryRemove(slot, out _);
            _lua.ObjectTable = objectTable;
            _luaInterp?.ReplaceObjectTable(objectTable);

            // ================================================================
            // ★ 战斗释放门链接线（2026-10-24 接线轮；规格 = _功能面对照/impl/CS-战斗门链-本轮实装.md §三 锚点②）
            //
            // <para><b>接线准则</b>：只接<b>能忠实取源</b>的注入点；取不到源的<b>一律留 null</b>
            // （CombatPipeline 各门对 null 自带「未接线 ⇒ 宽容放行 + 计数」或「表未装载 ⇒ 恒拒 + 计数」
            // 的既有口径，宿主不替它编数值）。</para>
            //
            // <para><b>★ 门链裁决当前不用于改变对外行为</b>：<c>0x19</c> 在本重写版<b>两侧都不发帧</b>
            // （原版 sub_140483370 全体的每条拒绝支也都是裸 return ⇒ 静默，唯一出框点在爆炸引擎里），
            // 故 HandleSkillAttack 无论判过/判拒都与接线前逐字节同形；见该方法注释尾段。</para>
            // ================================================================

            // 显式钉住默认：减伤分支的数值口径全未取证（防御直减/减免/暴击/元素/PvP 皆为桩），
            // 翻开即改第九十四轮爆炸族「HP 直减」既有语义 ⇒ 本轮保持 false（仓库惯例：未接线恒关）。
            CombatPipeline.MitigationEnabled = false;

            // objIdx → 对象（原版 qword_14A0FAE30 读像 = 本仓 GetUser 同款）：Target 门（sub_140463AD0）
            // 与爆炸引擎的受害者解析共用；不接则 TargetFilter 恒走 AliveTripleSkipped 拒支。
            CombatPipeline.ResolveObject = index => _objectTable?.GetUser(index);
            // HitJudge(sub_1404629E0) 的半径 = 本次技能 2584B 记录的 +272（Range）；
            // 原版先判 `record+272 != 0`。旧接线读 MasterSkillTree 的 307 号 ⇒ 恒查不到 ⇒ 门恒拒（已订正）。
            CombatPipeline.SkillRadio = skill => GameObjectSkillRecordTable.ReadField(skill, 272);

            // ★ A-N2：爆炸/脚本族伤害对怪物的落地口（贡献/死亡/奖励结算 + 伤害帧）。
            CombatPipeline.ApplyObjectDamage = TryApplyExplosionMonsterDamage;

            // ★ 2026-11-03（高/危报告 CombatPipeline.cs:232）：爆炸族对**玩家**目标的落地口。
            //   此前玩家目标直接落 SubtractLife ⇒ 不掉死亡链、不发 C1 24 F3 / C1 18 37 ⇒「打不死」。
            //   现在与 0x19 同一条玩家伤害链（扣 HP/SD → 五连写 → 伤害帧 → OnUserDie / 死亡惩罚）。
            CombatPipeline.ApplyUserDamage = TryApplyExplosionPlayerDamage;

            // ★ 2026-11-03（高/危报告 CombatPipeline.cs:216）：目标过滤尾段的对抗关系门总闸。
            //   缺省 1 = 原生默认拒绝门（两个玩家之间无对抗关系 ⇒ TargetFilter 拒）；
            //   ini 写 0 可退回旧的重写全放行行为。
            CombatPipeline.TargetFilterPvpGate = _config.TargetFilterPvpGate;

            // ★ 2026-11-03 R206：传送等级窗（CG 0xBF）的两枚开关**不再是「静态 0、写者未定位」**——
            //   `0x1444D4970` = Common.dat `MasterSkillTree`（部署 1）、`0x1444D52AC` =
            //   `AllowUseMasterLevelInMoveAfterReset`（部署 0）。按 `0x14001DCD8/0x14001DCE4` 的两处
            //   读者接出：条件相加 = `MasterSkillTree != 0`，强制相加 = `AllowUseMasterLevel… == 1`。
            //   此前两者恒 false ⇒ 基础等级 ≥400 ∧ ChangeUp ≥2 的角色在等级窗里**少算大师级**（会被误拒）。
            TeleportProtocol.MasterLevelGateOn = _config.MasterSkillTree != 0;
            TeleportProtocol.ForceMasterLevelAdd = _config.AllowUseMasterLevelInMoveAfterReset == 1;

            // objIdx → 该对象的 effect 实例表（原版 obj+1960，本仓挂在会话上）。
            // ⚠ CombatPipeline 当前**未消费**该委托（+1968 状态槽未建模）⇒ 接上只为把数据源就位，
            //   不产生任何运行期差别（登记）。
            CombatPipeline.ResolveEffects = index => _objectTable?.GetUser(index)?.Session?.Effects;

            // 帧出口（收尾动画 GCSkillAttack 的 C3 09 19）：与 Lua 宿主 / 视口 / 移动引擎同一条缝。
            CombatPipeline.SendFrame = (index, frame) => LuaCalcHostApi.SendFrame?.Invoke(index, frame) ?? false;

            // ★ G-06：Skill.xml 的已证整数列现可供 CheckSkillMana/BP/Delay/Energy/Guild/Class 读；
            // 缺表或未覆盖字段仍由 ReadField 返回 -1，SkillRecordValid 因而 fail-closed。
            CombatPipeline.SkillRecordField = GameObjectSkillRecordTable.IsLoaded
                ? GameObjectSkillRecordTable.ReadField
                : null;

            // ★ 仍未接的两个注入点（数据/对象生产前置未闭合）：
            // SkillRadio 已在上方接入权威半径表；普通技能伤害仍缺合法 InitDamage 调用链。
            //   ② ResolveEquippedItemId —— 原版扫的是 obj+1360..1362 三字节槽号表 → obj+1176 背包 312B
            //      记录的 +6 主码（sub_140463ED0）。★ R182 按现码订正本仓状态：该槽号表在重写版**有类型也有清者**
            //      （ClientSession.SummonRefs = ActiveSummonSlots，ClearReferenceForSlot 已在 5393 / 事件 1148 /
            //      CustomJewel 298 三处生产调用），**缺的是「装」那一半 —— TryActivate 只有自检调用点** ⇒ 三元组恒空。
            //      ⇒ 先前写的「本仓无写者」不准确；结论不变但理由要说清：接上只会读到空槽，而原版这条是**拒绝门**
            //      （ScanWeaponSlots 里 scan 为 null 才 fail-open），接一个恒空的读法会把门推向 fail-closed ⇒ 方向错。
            //      真正的前置 = 召唤装备/激活腿（把 itemId+槽号写进 SummonRefs）未实装。
            //   ③ LearnedSkillProbe —— 等价件 = obj+1008 大师技能数组（sub_140464860 的取项步），
            //      本仓 GameObject 的 120 槽数组<b>生产侧无写者</b>（仅自检注入）⇒ 恒「未学」恒拒；
            //      按门链「宽容 + 计数」惯例留 null（LearnedCheckSkipped 记账）。

            // ★ 第一百零二轮修 §四-41①：accept 任务纳入关机等待（finally）+ 故障可见（OnlyOnFaulted 记 WARN）。
            //   原先它从未被 await/观察 —— 循环哪怕死了也零日志，直到关机才显形。
            clientTask = _clientListener.RunAsync(lifetime.Token);
            _ = clientTask.ContinueWith(
                task => _log.Warn($"[ClientListener] accept loop terminated unexpectedly: {task.Exception?.GetBaseException().Message}"),
                TaskContinuationOptions.OnlyOnFaulted);

            // Block until cancellation; the upstream loops run independently.
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_clientListener is not null)
            {
                await _clientListener.DisposeAsync().ConfigureAwait(false);
            }
            // ★ 2026-11-03 R223：`CloseGameServerSaveData`（原生 `dword_1444D4368`，读者 `0x1403602AB`）——
            //   =1 才在关服时把在线角色存档刷给 DS；=0 原生**不刷**（部署件 = 1 ⇒ 缺省行为与接线前一致）。
            //   此前本键是死配置、无条件 flush ⇒ 配 0 也照样刷，与原生相反。
            if (_config.CloseGameServerSaveData)
            {
                FlushPendingPeriodicItemSaves();
                FlushPendingCharacterSaves();
                if (PendingCharacterSaveCount != 0)
                    _log.Warn($"[CharacterSave] shutdown with {PendingCharacterSaveCount} unsubmitted snapshot(s); in-memory retry cannot survive process exit");
            }
            else
            {
                _log.Warn($"[CharacterSave] CloseGameServerSaveData=0 ⇒ 关服不刷存档（原生同形；丢弃 {PendingCharacterSaveCount} 份未提交快照）");
            }

            lifetime.Cancel();
            foreach (UpstreamConnection upstream in _upstreams.Values)
            {
                await upstream.DisposeAsync().ConfigureAwait(false);
            }

            Task[] tasks = _upstreamTasks.Values.ToArray();
            if (tasks.Length > 0)
            {
                try
                {
                    await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is TimeoutException or ArgumentException or OperationCanceledException)
                {
                    _log.Warn($"Timed out waiting for {tasks.Length} upstream task(s) to exit.");
                }
            }

            if (_luaInterp is not null)
            {
                _ = DispatchLuaHook(LuaHook.ShutScript);
                _luaInterp.Dispose();
                _luaInterp = null;
            }

            try
            {
                await statusLoop.ConfigureAwait(false);
                await groundTickLoop.ConfigureAwait(false);
                await moveHandshakeLoop.ConfigureAwait(false);
                await connectServerHeartbeatLoop.ConfigureAwait(false);
                await characterSaveLoop.ConfigureAwait(false);
                await monsterTickLoop.ConfigureAwait(false);
                await shopRecoveryLoop.ConfigureAwait(false);
                // ★ G-29：先做活动侧「一键清零」（异常退出支），再收 EventLoop。
                await StopEventLoopAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            // ★ 2026-10-17：UDP 心跳套接字随宿主一起收（不参与上面的 Task 等待面）。
            _connectServerUdp?.Dispose();
            _monsterWorld?.Dispose();
            _connectServerUdp = null;

            // ★ 第一百零二轮修 §四-41①：accept 任务进关机等待面（原先无人观察）。
            if (clientTask is not null)
            {
                try
                {
                    await clientTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            WriteStatus("stopped");
            DumpCensus();
            _log.Info("GameServer (slice-1 skeleton) stopped.");
        }
    }

    private void StartUpstream(string name, string address, int port, CancellationToken cancellationToken)
    {
        var upstream = new UpstreamConnection(
            name,
            address,
            port,
            _options.RegisterWithUpstreams,
            _config,
            _log,
            _census,
            _options.ReconnectDelayMs);
        _upstreams[name] = upstream;
        if (name == "JoinServer")
        {
            upstream.FrameReceived += OnJoinServerFrame;
        }
        else if (name == "DataServer")
        {
            upstream.FrameReceived += OnDataServerFrame;
            upstream.ConnectionEstablished += ReplayWhisperDirectory;
            upstream.ConnectionEstablished += connectedName =>
            {
                _ = connectedName;
                _ = DispatchLuaHook(LuaHook.ConnectDataBase);
            };
        }
        else if (name == "EXDataServer")
        {
            upstream.FrameReceived += OnEXDataServerFrame;
        }

        Task task = Task.Run(() => upstream.RunAsync(cancellationToken), cancellationToken);
        _upstreamTasks[name] = task;
    }

    /// <summary>
    /// Slice-2 tail: client login (C1 00) → JG join frame (C1 78, 120B) → JoinServer.
    /// Native evidence: CGConnectAccountRecv @0x14041D6A0 XORs client bytes with CF/AB/FC
    /// and packs a 120-byte frame to the JoinServer upstream (.ida-mcp/_gs_connect_account.c).
    /// </summary>
    internal void OnClientFrameReceived(ClientSession session, ReadOnlyMemory<byte> raw)
    {
        if (session.IsClosing) return;
        if (TryHandleAmsDataClient(session, raw.Span)) return;
        // ★ 2026-10-17 刀 1B 订正：**先归一化，再判登录**。
        //   原版收包链 = 仿射 → 分帧 → 上行 XOR32 链 → `sub_1401A4420`（wire→内码，**连子码一起置换**）→ 分发器。
        //   登录的真身是 wire `0x4D` / 链解码后 sub `0x03` → 内码 `0xF1` / `0x01`（case 241 → sub_14041D6A0），
        //   而不是 wire `0xF1`（那条 → 内码 `0xC2`，好友系统，**不是登录** —— 2026-10-17 实测订正）。
        //   故登录判据必须建立在**内码域**，否则永远接不住真登录帧。
        ReadOnlySpan<byte> frame = raw.Span;
        if (frame.Length > CgCodeOffset)
        {
            byte subCode = frame.Length > CgCodeOffset + 1 ? frame[CgCodeOffset + 1] : (byte)0;
            (byte internalCode, byte internalSub) = ClientCodeRemap.NormalizeFrame(frame[CgCodeOffset], subCode);
            bool subChanged = frame.Length > CgCodeOffset + 1 && internalSub != frame[CgCodeOffset + 1];
            if (internalCode != frame[CgCodeOffset] || subChanged)
            {
                byte[] rewritten = raw.ToArray();
                rewritten[CgCodeOffset] = internalCode;
                if (rewritten.Length > CgCodeOffset + 1)
                {
                    rewritten[CgCodeOffset + 1] = internalSub;
                }

                frame = rewritten;
            }
        }

        // 登录：内码 0xF1 + sub 0x01（归一化之后）
        if (frame.Length >= 4 && frame[CgCodeOffset] == 0xF1 && frame[CgCodeOffset + 1] == 0x01
            && JoinAuthProtocol.TryParseClientLogin(frame, out JoinAuthProtocol.ClientLogin login))
        {
            HandleClientLogin(session, raw, login);
            return;
        }

        // A shop purchase or item registration is an in-flight economic mutation:
        // until EXDS replies, do not let another client action spend the same Zen,
        // alter inventory, or change the selected character under that request.
        if (TryRejectShopMutationWhilePending(session, frame)) return;

        if (TryHandleNpcShopTabChange(session, frame)) return;
        if (TryHandleNpcShopClose(session, frame)) return;
        if (TryHandleWarehouseClient(session, frame)) return;
        // G-34：NPC 商店开店（原生 0x30 CNpcTalk；仓库 NPC 已在上一条消费）。
        if (TryHandleNpcShopOpen(session, frame)) return;
        if (TryHandleCashShopClient(session, frame)) return;
        if (TryHandleBattlePassClient(session, frame)) return;
        if (TryHandleLabyrinthLeagueClientRequest(session, frame)) return;
        if (TryHandleBlockChatClientFrame(session, frame)) return;
        if (frame.Length > CgCodeOffset && frame[CgCodeOffset] == 0x00)
        {
            HandleChat(session, frame);
            return;
        }
        if (frame.Length > CgCodeOffset && frame[CgCodeOffset] == 0x02)
        {
            HandleWhisper(session, frame);
            return;
        }
        if (GameProtocol.IsCharacterFamily(frame))
        {
            HandleCharacterFamily(session, frame);
            return;
        }

        // ★ 2026-09-18：洗点（0x0F）**不在客户端入站路径** —— 它是 DG（DEVS）方向的码，
        // 见 CommandResetProtocol 类注释与 OnDataServerFrame。此处原先的接线是错的。

        // ★ 2026-10-26 G4 补全轮：EXDS 三族客户端入口（内码 0xEF 组队匹配 10 支 / 0x7C 个人商店 /
        //   0xBF 的 0x83|0x84 helper 与 0x54|0x56 跨服交接）。原版分发器 case 239 = 0xEF（十支真 handler，
        //   client_sub 在帧[3]）、0x7C 单码（二级判别在帧[4]）、0xBF 的 0x83/0x84/0x54/0x56 四支。
        //   ★ 0xBF 那四支的子码是「客户端码」，不是 EXDS 子码：0x00 支在原版是空实现，勿再挂上去。
        //   证据与逐支线帧布局见 ExDataServerOuterProtocol 与 GameServerHost.EXDataServer.cs。
        if (TryHandleExPartyMatchingClient(session, frame)) { return; }
        if (TryHandleExShopClient(session, frame)) { return; }
        if (TryHandleExHelperClient(session, frame)) { return; }
        if (TryHandleExHandoverClient(session, frame)) { return; }

        // ★ R174：混沌合成机 —— CG 0x86 / 子码 0x91（原版 sub_1402F4730，分发器 0x140417E65）。
        //   只做门序 + 分派表；35 个执行体未接，门 8~12 的三个指针域未建模 ⇒ 对外行为不变（登记）。
        if (ChaosMixProtocol.IsChaosMixFrame(frame))
        {
            if (_objectTable?.GetUser(session.Id) is { } chaosEntity)
            {
                HandleChaosMix(session, chaosEntity, frame);
            }

            return;
        }

        // ★ R199：CG 0x35 物品分解（分发器 case 53 → sub_1402448D0 / 执行体 sub_140244230）。
        //   0x35 在重映射表里是恒等项；原版外层无论何因失败都回 12B C1 0C 35。
        if (frame.Length > CgCodeOffset && frame[CgCodeOffset] == ItemDecompositionProtocol.Head)
        {
            HandleItemDecomposition(session, frame);
            return;
        }

        // 物品族：7 个一级码 + 码族 0xD0（开箱在其子码 0xF2）
        if (ItemFamilyProtocol.IsItemFamilyCode(frame[CgCodeOffset])
            || ItemFamilyProtocol.IsItemFamilyD0(frame[CgCodeOffset]))
        {
            HandleItemFamily(session, frame);
            return;
        }

        // ★ 第十九轮接线（2026-09-20）：CG 0xBF 码族的子码 0x20 —— 物品 effect 开关 / 三元组入口。
        // 原版路径：case 191LL → switch(帧[3]) → case 0x20u: sub_140378A80（0x1404185db）。
        if (ItemFamilyProtocol.IsEffectToggleFrame(frame))
        {
            HandleItemEffectToggle(session, frame);
            return;
        }

        // ★ 第四十七轮接线（2026-09-22）：CG 0xBF 码族子码 0x85（传送信息查询）/ 0x86（传送执行）。
        // 原版路径：case 191LL → switch(帧[3]) → case 0x85u: sub_14001D860 · case 0x86u: sub_14001D9A0
        // （分发器伪码 shard_016 直证；归属订正见 TeleportProtocol 类注释）。
        if (frame[CgCodeOffset] == ItemFamilyProtocol.CgItemEffectToggle
            && frame.Length > 3
            && TeleportProtocol.IsTeleportSubcode(frame[3]))
        {
            HandleTeleport(session, frame);
            return;
        }

        // ★ 第四十五轮接线：CG 0x7E 码族（二级分派 帧[3]：01 主树 / 05 被动加点 / 07 属性确认）。
        // 原版路径：case 126LL → switch(帧[3]) → case 5u: sub_14028E230 · case 7u: sub_14028E880。
        if (frame[CgCodeOffset] == EnhanceSkillPassiveProtocol.CgEnhanceSkillTree
            && frame.Length > 3)
        {
            HandleEnhanceSkillTree(session, frame);
            return;
        }

        // ★ 第一百轮接线（2026-09-25）：CG 0x10 走路 + 0x0E 心跳 —— 坐标写点 + 视口广播 + 心跳回帧。
        // 原版路径：case 16 → sub_14041C0E0（a2=0 恒/a4=-1 恒，分发器反汇编 0x140416446..459）·
        // case 14 → sub_14041BF40。取证与偏差登记见 MovementProtocol 类注释与
        // docs/走路与心跳_0x10_0x0E取证_2026-09-25.md。
        // ★ step7 接线（2026-10-02）：内码 0xD7 普通走路（wire 0xA2）并入本族 —— case 215 → sub_14041CED0。
        if (MovementProtocol.IsMovementFamilyCode(frame[CgCodeOffset]))
        {
            HandleMovement(session, frame);
            return;
        }

        // ★ step7 接线（2026-10-02）：CG Main CheckSum（内码 0x03 ← wire 0x02）—— 校验开关 live=0 ⇒ 静默。
        // 原版路径：case 3 → sub_14041BE60（全文见 MainCheckProtocol 类注释）。
        if (frame[CgCodeOffset] == MainCheckProtocol.CgMainCheck)
        {
            HandleMainCheck(session, frame);
            return;
        }

        // ★ 2026-10-25 换服轮（GG-04 落地）：内码 0xB1 / sub 01 —— CGMapServerMoveAuthRecv
        // （wire 0x96 经 sub_1401A4420 归一化；原版分发器 case 177 → sub_14041CC00，最小帧 69B）。
        // 目标服侧的换服接管鉴权：票据比对 → 向 JS 发 C1 30 04。★ 0xAF（CGChaosCastleEnterRecv）
        // 是另一条链，见 TradePartyProtocol 常量注;本检查须在 TradeParty 族之前（族判定含 0xB1）。
        if (frame[CgCodeOffset] == TradePartyProtocol.CgMapServerMoveAuth && frame.Length > 3)
        {
            if (frame[3] == 0x01)
            {
                HandleMapServerMoveAuth(session, frame);
            }
            else
            {
                // 原版分派器 case 0xB1：sub != 1 → PacketUnk 日志后吞掉（不发帧）。
                _log.Warn($"[PacketUnk][Head:0xB1][SubHead:{frame[3]:X2}] session {session.Id}");
            }

            return;
        }

        // ★ 第一百三十三轮接线（2026-09-28）：交易 / 组队码族 —— **按地址簇批量**的首批。
        // 选批依据 = handler 地址邻接（交易 5 码 0x1404E72C0..0x1404E9B10、组队 3 码 0x1404E44F0..0x1404E51F0）
        // + 8/8 共享守卫 sub_1404A8D10（= CanActInGame；经新通道 ida_xrefs_to 实查 17 个调用点复核）。
        // ⚠ 本轮只实装**帧层** + 0x42「无队伍」路径；成功路径依赖未建模会话字段（+692/+1164/…），
        // 见 TradePartyProtocol 类注释的「实装边界」。选批方法与证据：文档/推进方式评估_2026-09-28.md。
        // ⚠★ 接线轮注：其中 `0x42` 内码**无 wire 源**（客户端不可达，见 ClientCodeRemap 类注释）⇒
        //   该分支在本构建下不可能被真客户端触发（原版 case 0x42 亦为死码）。
        if (TradePartyProtocol.IsFamilyCode(frame[CgCodeOffset]))
        {
            HandleTradePartyFamily(session, frame);
            return;
        }

        // ★ 2026-10-18 接线：好友系统码族 —— **按地址簇批量**的第二批（11 码）。
        // 选批依据 = 三条独立线索：① 日志串 CFriendSystem（全库 9 个全落此段）
        //   ② 11/11 共享封装器 sub_14020B700 ③ 地址簇 0x14020C520..0x14020DAA0（跨度 +0x1580）。
        // ★★ 定性：业务在 EXDataServer，GS 只做「五重门 → 组 inner 帧 → 插 0xE1 通道码 → 发上游」。
        //   回程由 OnEXDataServerFrame 按 sub_14020B880 接受已取证的七类通知/结果；邮件与名册仍待补。
        if (FriendProtocol.IsFamilyCode(frame[CgCodeOffset]))
        {
            HandleFriendFamily(session, frame);
            return;
        }

        // ★ 2026-10-18 接线：活动 / 奖励码族 —— **按地址簇批量**的第四批（4 码）。
        // 判族：地址簇 0x14030A3E0..0x14030B1A0（+0xDC0）+ 共享被调 sub_1404CA2E0 3/4 + 语义串。
        if (EventRewardProtocol.IsFamilyCode(frame[CgCodeOffset]))
        {
            HandleEventRewardFamily(session, frame);
            return;
        }

        // ★ 2026-10-30 接线（G-29 血堡客户端入场腿第一段）：内码 0x9A 单码（wire 0x81，
        //   ClientCodeRemap.Map[0x81] = 0x9A；分发器 sub_1404162C0 的 case 154LL → sub_1402D35C0）。
        //   帧层/门序/券扫描/拒绝帧见 HandleEventClientEntry；落点装配仍停在未建模件。
        if (frame.Length > CgCodeOffset && frame[CgCodeOffset] == EventEntryLimitProtocol.CgEventEntry)
        {
            HandleEventClientEntry(session, frame);
            return;
        }

        // ★ 2026-10-30 接线（G-29 BossBattle 入场腿）：内码 0x8B 的子码 08。
        // 分发器 sub_1404162C0 第 803 行 case 139LL → 第 804 行 switch(p[3]) → 第 827-828 行
        //   case 8u: sub_1401B4240(n3_2, p, index)。⚠ 同一内层的 3/4/5/6/0x20 是
        //   ArtifactMapInventory 族（sub_14019FC20/14019FD00/14019FDE0/14019FE90/140010670），
        //   本轮**不**认领 ⇒ 只截 sub==08，其余子码继续走后面的路由（最终落到 PacketUnk 登记）。
        if (frame.Length > CgCodeOffset + 1
            && frame[CgCodeOffset] == BossBattleProtocol.CgBossBattle
            && frame[CgCodeOffset + 1] == BossBattleProtocol.SubEntryRequest)
        {
            HandleBossBattleEntry(session, frame);
            return;
        }

        // ★ 2026-10-30 接线：内码 0x59 的子码族（分发器 sub_1404162C0 L465-481 case 89LL 内层 switch）。
        //   必须排在技能族之前 —— 0x59 在技能族判族表里，先到族入口就只剩一个 default 了。
        //   本轮 3u（PlayGuide 确认）整支接上；1u/4u 帧层分发 + 计数；其余子码按原版打 [PackUnk]。
        if (frame.Length > CgCodeOffset && frame[CgCodeOffset] == SkillAttackProtocol.CgSkillActionError)
        {
            HandleSkillActionReport(session, frame);
            return;
        }

        // ★ 技能攻击 / 反外挂码族接线（2026-10-18）：地址簇 0x140482D60..0x140484450 的 7 码。
        // 判族三条：字符串（0x19/0x1E 调 Lua 钩子 OnValidateSkillUse、0x59 自报 GCSkillActionRecv 错误串）
        //   + 共享被调（sub_140464860 6/7 = 技能号归一化器；sub_14034FC50 4/7 = 已实装的 DuelSpectator 门）
        //   + 地址簇 0x140482D60..0x140484450。
        // ⚠ 本轮只到「门序 + 解析 + 归一化」；伤害/命中/死亡帧仍由 CombatPipeline 的诚实桩承担。
        if (SkillAttackProtocol.IsFamilyCode(frame[CgCodeOffset]))
        {
            HandleSkillAttackFamily(session, frame);
            return;
        }

        if (frame[CgCodeOffset] == MonsterProtocol.AttackCode && _config.EnableMonsterSimulation)
        {
            HandleNormalMonsterAttack(session, frame);
            return;
        }

        // ★ 公会码族接线（2026-09-29）：地址簇 0x140364770..0x140367CD0 的 15 码。
        // 守卫分层与帧层取证见 GuildProtocol 类注释（判读底稿 .ida-mcp/_guild/）；
        // 本轮只实装帧层 —— 业务分支依赖未建模的公会对象/状态字（+1164/+704/纹章 map），
        // 过门后按码解析并静默，登记待接线（同交易族先例，不伪造成功/拒绝）。
        if (GuildProtocol.IsGuildFamilyCode(frame[CgCodeOffset]))
        {
            HandleGuildFamily(session, frame);
            return;
        }

        // ★ 第一百零七轮接线（2026-09-26）：CG 0xA0 任务信息查询 + 0xA2 任务状态设置。
        // 原版路径：case 160LL → sub_1404227B0（不接包）· case 162LL → sub_140422860（读 packet[3]）。
        // 取证与偏差见 QuestProtocol 类注释与 docs/Quest状态位图_0xA0_0xA2取证_2026-09-26.md。
        // ⚠★ 接线轮注：内码 0xA2 的 wire 源 = 0xB3（quest 状态真 wire 码）；wire 0xA2 另有所属
        //   （→内码 0xD7 移动方向流，见 step6 底稿），两者不可混。
        if (QuestProtocol.IsQuestFamilyCode(frame[CgCodeOffset]))
        {
            HandleQuest(session, frame);
            return;
        }

        // ★ Slice-L1 接线（2026-09-19）：0xFE 脚本自定义包通道 → Lua BridgeFunction_OnPacketRecv。
        // 原版 handler = sub_14005CF70（CG 总表 gs_cg_master_rebuilt.tsv:137，单码无子码）。
        // 放在物品族之后：0xFE 不在物品族码集里，顺序无冲突，此处只为与总表行序一致。
        if (ScriptPacketChannel.IsScriptPacket(frame[CgCodeOffset]))
        {
            HandleScriptPacket(session, frame);
            return;
        }

        // ★ G-50 采矿族（CG 0x4C/00-01-03，一手 sub_1403BD4D0 / BDC10 / BE2C0，分派 sub_1404162C0 case 76LL）。
        // 必须排在 TryHandleRecognizedSubcode 与 SwallowedPacketProtocol 之前：0x4C 属「二级判别字节」重载码
        // （见 GameProtocol 类注的码族清单），落到那两个兜底里就会被当未处理码吞掉。
        if (frame[CgCodeOffset] == MiningProtocol.Head)
        {
            HandleMiningFamily(session, frame);
            return;
        }

        // ★ 第八十八轮接线（2026-09-25）：L0 近免费 12 码 —— 原版归宿 = 记日志后吞掉 / 直接吞掉。
        // 一手核验：.ida-mcp/_l0_identity_live_2026-09-25.md（分发器 case 体原文 + 主跳转表稀疏性）。
        // 注意**不套五重门**：三组的原版 case 体里没有守卫调用（见 SwallowedPacketProtocol 类注释），
        // 未登录与已登录行为一致。
        // ⚠★ 接线轮注：其中内码 `0x3F`/`0x96` **无 wire 源**（客户端不可达，见 ClientCodeRemap 类注释）。
        // D1/00, D1/01 and EB/01 have native business handlers. Only
        // their remaining subcodes belong to the PacketUnk fallback.
        if (TryHandleRecognizedSubcode(session, frame)) { return; }
        if (SwallowedPacketProtocol.IsSilentlyHandled(frame))
        {
            HandleSwallowedPacket(session, frame);
            return;
        }

        // 其余 head 由后续 slice 接管
    }

    /// <summary>
    /// ★ 第八十八轮：L0 近免费 12 码的忠实建模（<see cref="SwallowedPacketProtocol"/> 类注释 = 全部一手依据）。
    /// 三组都<b>不发任何帧</b>：PacketUnk 组在帧[3]≠0 时打两条日志、Disabled 组无条件打一条、
    /// 吞掉组连日志都不打 —— 与原版 case 体逐段对齐。
    /// </summary>
    private void HandleSwallowedPacket(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte code = packet[CgCodeOffset];
        if (SwallowedPacketProtocol.IsPacketUnkLog(code))
        {
            if (SwallowedPacketProtocol.ShouldLogPacketUnk(packet))
            {
                _log.Warn(SwallowedPacketProtocol.BuildPacketUnkLogLine(code, packet[3]));
                _log.Warn(SwallowedPacketProtocol.BuildPacketInfoLogLine(packet));
            }

            return;
        }

        if (SwallowedPacketProtocol.IsDisabledFeature(code))
        {
            _log.Warn(SwallowedPacketProtocol.BuildDisabledLogLine(code));
            return;
        }

        // 吞掉组（0x89/AB/AC/B3/B4/B5）：原版 case 体为空 —— 这里真的什么都不做。
        // （census/PACKET_LOG 已在上游逐帧记账，与原版的可见痕迹等价。）
    }

    /// <summary>
    /// ★ 第一百轮：CG 0x10 走路 / 0x0E 心跳分派（<see cref="MovementProtocol"/> 类注释 = 全部一手依据）。
    /// </summary>
    private void HandleMovement(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet[CgCodeOffset] == MovementProtocol.CgLiveClient)
        {
            HandleLiveClient(session);
            return;
        }

        if (packet[CgCodeOffset] == MovementProtocol.CgWalk)
        {
            HandleWalk(session, packet);
            return;
        }

        HandlePosition(session, packet);
    }

    /// <summary>
    /// ★ 0x0E 心跳（原版 <c>sub_14041BF40</c>）：状态 ∈ {2,3} 才回 <c>C1 03 0E</c> + 记活跃 tick（原版 +92）。
    /// <para>原版检测支（延迟 <c>dword_1444D4348/434C</c> · 速度 <c>dword_1444D4340/4344</c>）四常量
    /// 静态全 0 且全库无写者 ⇒ 默认配置下检测关闭，本刀不实装（等价，见 MovementProtocol 偏差⑤）。</para>
    /// </summary>
    private void HandleLiveClient(ClientSession session)
    {
        if (!MovementProtocol.ShouldReplyLive(session.State))
        {
            return;
        }

        session.LastLiveTickMs = (uint)Environment.TickCount64;
        _ = SendToClientAsync(session, MovementProtocol.BuildLiveReply());
    }

    /// <summary>
    /// ★ 0x10 走路（原版 <c>sub_14041C0E0</c>）：守卫链 → 坐标写点（X/Y/TX/TY/OldX/OldY 六字段 +
    /// <see cref="CharacterAttributes.PositionX"/>/<see cref="CharacterAttributes.PositionY"/> 同步 = §四-27
    /// "另一个存储"的生产写点）→ <c>C1 07 4C</c> 发自己（Type==1）+ 视口广播。
    /// <para><b>跳过支（宽容偏差，登记）</b>：CheckJuper 瞬移校验（<c>sub_1402BCD80/1402BC930</c>，
    /// 帧[8..9] 语义静态死结待真帧）· <c>gObjCheckMapTile(obj,2)</c> 站位居门 · 地图占位位图维护。</para>
    /// </summary>
    private void HandlePosition(ClientSession session, ReadOnlySpan<byte> packet)
    {
        lock (session.ActionSync) { HandlePositionInsideActionGate(session, packet); }
    }

    private void HandlePositionInsideActionGate(ClientSession session, ReadOnlySpan<byte> packet)
    {
        // 伪码门①（a3 > 0x658F → return）：监听器已保证槽号合法，此门显式保留 =
        // 给 MovementProtocol.MaxSlot 一个忠实消费者（零引用计数），语义与原版同序（第一道）。
        if ((int)session.Id > MovementProtocol.MaxSlot)
        {
            return;
        }

        if (!session.CanActInGame())
        {
            return;
        }

        GameObject? go = _objectTable?.GetUser((int)session.Id);
        if (go is null)
        {
            return;
        }

        // 原生 <c>sub_14041C0E0</c> 第三道门：<c>if (*(_BYTE*)(obj+560)) return;</c> —— 瞬移进行中不许走路。
        // ⚠ +560 是 Kind.Char 格（读回来是单字符字符串），<b>不能</b>用 IsGoFlagSet（其契约是 `value is bool`
        //   ⇒ 恒 false，门恒不触发）；本轮同时把 GetGoIntTolerant 的字符串口径修对，两处才真的生效。
        if (GetGoInt(go, "Teleport") != 0)
        {
            return;
        }

        int mapNumber = GetGoInt(go, "Map");
        uint nowTickMs = (uint)Environment.TickCount64;
        if (MovementProtocol.IsChaosCastleWalkLimited(
                mapNumber, nowTickMs, GetGoInt(go, "ChaosCastleBlowTime")))
        {
            return;
        }

        if (mapNumber < 0 || mapNumber >= 0xF5)
        {
            return;
        }

        if (!MovementProtocol.TryParsePositionFrame(packet, out byte newX, out byte newY))
        {
            return;
        }

        int currentX = GetGoInt(go, "X");
        int currentY = GetGoInt(go, "Y");
        // 门⑨：0x10 用 AntihackOnTeleportDistanceX/Y（dword_1444D43BC/43C0），不是 0xD7 的 OnMoveDistance。
        if (!MovementProtocol.IsWithinTeleportDelta(currentX, currentY, newX, newY,
                _config.AntihackOnTeleportDistanceX, _config.AntihackOnTeleportDistanceY))
        {
            return;
        }

        if (!PassesPositionJumperGate(session, go, packet, newX, newY, currentX, currentY))
        {
            return;
        }

        // 原版 sub_14041C0E0 对当前坐标执行 bit-2 reservation 迁移，再同值写入六个坐标字段。
        int oldX = GetGoInt(go, "X"), oldY = GetGoInt(go, "Y");
        int oldTx = GetGoInt(go, "TX"), oldTy = GetGoInt(go, "TY");
        int oldReservedX = GetGoInt(go, "OldX"), oldReservedY = GetGoInt(go, "OldY");
        if (!DynamicMapOccupancy.TryCommitPathReservation(go, mapNumber, newX, newY, () =>
        {
            bool ok = go.TrySet("X", (short)newX) && go.TrySet("Y", (short)newY)
                && go.TrySet("TX", (short)newX) && go.TrySet("TY", (short)newY)
                && go.TrySet("OldX", (short)newX) && go.TrySet("OldY", (short)newY);
            if (!ok)
            {
                go.TrySet("X", (short)oldX); go.TrySet("Y", (short)oldY);
                go.TrySet("TX", (short)oldTx); go.TrySet("TY", (short)oldTy);
                go.TrySet("OldX", (short)oldReservedX); go.TrySet("OldY", (short)oldReservedY);
                return false;
            }
            if (session.Attributes is not null)
            {
                session.Attributes.PositionX = newX;
                session.Attributes.PositionY = newY;
            }
            return true;
        }))
        {
            return;
        }

        byte[] broadcast = MovementProtocol.BuildPositionBroadcast((int)session.Id, newX, newY);
        if (GetGoInt(go, "Type") == 1)
        {
            _ = SendToClientAsync(session, broadcast);
        }

        _ = ViewportTables.BroadcastSeenBy((int)session.Id, broadcast);
    }

    /// <summary>
    /// 0x10 跳跃支（原版 <c>sub_14041C0E0</c> 的 <c>obj+5040 != 0</c> 路径）：过
    /// <c>sub_1402BCD80 CheckJuper</c> 全门序。普通走路（<c>+5040 == 0</c>）沿用历史登记跳过。
    /// <para>成功 ⇒ 清 <c>+5032/-1 · +5040/0</c> 并放行坐标写点；失败 ⇒ 不改坐标（原版 return）。</para>
    /// <para>已登记偏差：① <c>+2236</c> 未建模，按 0（= 原生默认执行 CheckJuper）；
    /// ② 原生靠技能结束 <c>sub_1402CACE0</c> 清 <c>+5032/+5040</c>，本仓无技能结束生命周期
    /// ⇒ 帧内技能号与 <c>+5040</c> 不一致时先清态再按普通走路放行，避免永久卡死。</para>
    /// </summary>
    private bool PassesPositionJumperGate(
        ClientSession session, GameObject go, ReadOnlySpan<byte> packet,
        int frameX, int frameY, int currentX, int currentY)
    {
        int temporalSkill = GetGoInt(go, "TemporalSkillIndex");
        bool walkGate = _config.AntihackWalkJumperGate;
        if (temporalSkill == 0 && !walkGate)
        {
            // ★ R166 登记偏差（默认档）：原版对每一帧 0x10 都过门块（分发器 case 16 恒传 a2=0），
            //   但客户端普通走路帧 [8..9] 的填充值尚无真帧取证 ⇒ 默认不复刻这一档；
            //   打开 AntihackWalkJumperGate 后按 AntiHackManager.ShouldRunJumperGate 的判据走。
            return true;
        }

        if (!MovementProtocol.TryParseJumpPositionFrame(
                packet, out _, out _, out int frameSkill, out int targetSlot))
        {
            _log.Warn(
                $"[AntiHack] session {session.Id}: 0x10 jump frame {packet.Length}B < " +
                $"{MovementProtocol.JumpPositionFrameMinLength} ⇒ 坐标不变");
            return false;
        }

        if (temporalSkill != 0 && frameSkill != temporalSkill)
        {
            go.TrySet("SkillTargetIndex", -1);
            go.TrySet("TemporalSkillIndex", 0);
            return true;
        }

        // 普通走路档：只有 [8..9] 解析成真实目标对象才过门（原码 resolve 失败 ⇒ 无目标可比 ⇒ 放行）。
        if (!AntiHackManager.ShouldRunJumperGate(
                walkGate, temporalSkill, ResolveJumperTarget(targetSlot) is not null))
        {
            return true;
        }

        if (GetGoInt(go, "TeleportCarriageStatus") == 0
            && !MovementProtocol.IsJumpExemptPoint(GetGoInt(go, "Map"), frameX, frameY))
        {
            if (!_antiHack.CheckJuper(
                    (int)session.Id,
                    GetGoInt(go, "Map"),
                    currentX,
                    currentY,
                    frameX,
                    frameY,
                    frameSkill,
                    targetSlot,
                    temporalSkill,
                    GetGoInt(go, "SkillTargetIndex"),
                    ResolveJumperTarget,
                    ReadSkillRecordField))
            {
                _log.Warn(
                    $"[AntiHack] session {session.Id}: 0x10 jump skill={frameSkill} target={targetSlot} " +
                    $"({currentX},{currentY})→({frameX},{frameY}) ⇒ CheckJuper 拒，坐标不变");
                // ★ 2026-11-03：判定拒绝 ⇒ 进处置出口（四键缺省全 0 ⇒ 只多一行判定日志，行为不变）。
                _antiHack.AnnounceCheater(session, $"CheckJuper 拒：jump skill={frameSkill}");
                return false;
            }
        }

        go.TrySet("SkillTargetIndex", -1);
        go.TrySet("TemporalSkillIndex", 0);
        return true;
    }

    private AntiHackManager.JumperTarget? ResolveJumperTarget(int index)
    {
        GameObject? target = _objectTable?.GetUser(index);
        return target is null
            ? null
            : AntiHackManager.MakeJumperTarget(
                target.Index,
                GetGoInt(target, "Map"),
                GetGoInt(target, "X"),
                GetGoInt(target, "Y"),
                GetGoFloat(target, "Life"),
                GetGoInt(target, "State"));
    }

    private static int ReadSkillRecordField(int skillIndex, int byteOffset) =>
        CombatPipeline.SkillRecordField?.Invoke(skillIndex, byteOffset)
        ?? GameObjectSkillRecordTable.ReadField(skillIndex, byteOffset);

    /// <summary>
    /// ★ step7（2026-10-02）：内码 0xD7 普通走路（原版 <c>sub_14041CED0</c> 全文，
    /// <c>.ida-mcp/dyn/_step7_d7handler_decomp.c</c>；wire 0xA2 —— 采集 ×22 的「quest」帧实为走路帧）。
    /// <para><b>门链（逐段对齐）</b>：槽号 → state==3 → 帧解析（[3]=X / [4]=Y / [5]=朝向&lt;&lt;4|步数）→
    /// 门① 距离（帧起点 vs 当前坐标 ±15，<c>dword_1444D43AC</c> live=15）→ 路径展开（8 向增量表
    /// <c>word_140826940</c> live 直读）→ 门② 距离（终点 vs 当前，X 43AC / Y 43B0 live=15/15）→
    /// 门③ 碰撞位图 <c>&amp;0xC</c>（终点格）→ 落账（X/Y=路径起点、TX/TY=终点）→ 广播
    /// <c>C1 08 3D ⟨idx BE⟩⟨X⟩⟨Y⟩⟨dir&lt;&lt;4⟩</c> 发自己 + 75 槽视口。</para>
    /// <para><b>弹回（反外挂与碰撞失败）</b>：原版 <c>sub_1404B2A40</c> 合成
    /// <c>C1 0A 10 X 0 Y…</c> 帧调 0x10 handler ⇒ 本重写版直接以合成帧调
    /// <see cref="HandlePosition"/>（同款 C1 07 4C 广播拉回，行为等价）。</para>
    /// <para><b>未建模（登记）</b>：+560/+563/+5452 会话旗（其中 +5452 = MainCheck 请求旗，
    /// 置位者与清除者同挂未取证）· <c>sub_1404A9360</c> 限制地图门 · 装备/等级门（v6[171..723] ≥ 0x38 组）·
    /// 事件地图 45..50/98..99 清理支 · 地图占位位图 <c>&amp;2</c> 维护（52 轮只读口径同款）·
    /// 步进 tick（原版经 tick 逐步推进到终点，本刀 TX/TY 已落账、位不移）·
    /// 步数与帧长不一致时原版读 staging 越界残留、本刀截断到帧内。</para>
    /// <para><b>★ R176 订正（文档跟代码走）</b>：原写「+128 行走模式旗（按 1 处理 = 距离门恒生效）·
    /// +30/+3432/+3433 会话旗未建模」—— **三条都不对**：<c>+128</c> = <c>Type</c>、<c>+30</c> = <c>CloseCount</c>、
    /// <c>+3432</c> = <c>MapServerMoveQuit</c>、<c>+3433</c> = <c>MapServerMoveRequest</c>，四者
    /// <c>GameObjectProperties</c> 里**全部已定名**；且本函数里 <c>Type</c> 的唯一用处是
    /// 广播段的自收门（<c>Type == 1 ⇒ 也发自己</c>，见 <c>BuildWalkBroadcast</c> 之后那段），
    /// **与距离门无关**。距离门只读 <c>dword_1444D43AC/43B0</c>（<c>AntihackOnMoveDistanceX/Y</c>）。</para>
    /// </summary>
    private void HandleWalk(ClientSession session, ReadOnlySpan<byte> packet)
    {
        // The tick must not retain an old path across a stop/replacement commit.
        lock (session.ActionSync) { HandleWalkInsideActionGate(session, packet); }
    }

    private void HandleWalkInsideActionGate(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if ((int)session.Id > MovementProtocol.MaxSlot)
        {
            return;
        }

        if (!session.CanActInGame())
        {
            return;
        }

        GameObject? go = _objectTable?.GetUser((int)session.Id);
        if (go is null)
        {
            return;
        }

        if (!MovementProtocol.TryParseWalkFrame(packet, out byte frameX, out byte frameY, out int facingDir, out int stepCount))
        {
            return;
        }

        int currentX = GetGoInt(go, "X");
        int currentY = GetGoInt(go, "Y");

        // 门①：帧起点 vs 当前坐标（伪码 v12/v13 = 对象 X/Y − 帧[3]/[4]，阈 = dword_1444D43AC
        // = AntihackOnMoveDistanceX，双轴同值；+128 未建模按 1 处理）。
        // 原版日志 = "[AntiHack] Map Move Distance over config tiles, User Name : %s(%s)"（名, 账号）。
        if (!_antiHack.CheckMapMoveDistance(
                session.AccountId ?? "?", session.CharacterName ?? "?", currentX - frameX, currentY - frameY))
        {
            _log.Warn(
                $"[AntiHack] Map Move Distance over config tiles, User Name : " +
                $"{session.CharacterName ?? "?"}({session.AccountId ?? "?"})");
            // ★ 2026-11-03：判定拒绝 ⇒ 处置出口（四键缺省全 0 ⇒ 行为不变）。
            _antiHack.AnnounceCheater(session, "0xD7 走路：帧起点距当前坐标超 AntihackOnMoveDistanceX");
            SnapBackToCurrentPosition(session, currentX, currentY);
            return;
        }

        // 路径展开：dir0 已由帧[5] 高半字节给出，步 1..stepCount 从 [6..] 逐半字节取。
        // ★ step8：每步到达态全记（原版 +436/+466 到达数组 + +496 方向数组），交步进 tick 逐步推进。
        var steps = new List<MovementProtocol.WalkStep>(stepCount);
        int finalX = frameX;
        int finalY = frameY;
        for (int step = 1; step <= stepCount; step++)
        {
            if (!MovementProtocol.TryGetWalkStepDir(packet, step, out int dir))
            {
                break;
            }

            (sbyte dx, sbyte dy) = MovementProtocol.WalkDirDelta(dir);
            finalX += dx;
            finalY += dy;
            steps.Add(new MovementProtocol.WalkStep((byte)finalX, (byte)finalY, (byte)dir));
        }

        // 门②：终点 vs 当前坐标（X 43AC / Y 43B0 ⇒ AntihackOnMoveDistanceX/Y；LABEL_97 清路径态后弹回）。
        if (!MovementProtocol.IsWithinWalkEndDelta(currentX, currentY, finalX, finalY,
                _config.AntihackOnMoveDistanceX, _config.AntihackOnMoveDistanceY))
        {
            SnapBackToCurrentPosition(session, currentX, currentY);
            return;
        }

        // ★ 2026-11-03 R237/R240：原生 `sub_1402BD260`（走路路径门：逐段距离 > AntihackMoveDistanceOnWalk
        //   计一步、超距步数 > …Tolerance 拒；逐到达点静态地形 &4/&8 拒）已解出并落成
        //   `MovementProtocol.IsWalkPathAllowed`（纯算式 + 自检 r237-t01..t06），但**不在此处接线**：
        //   原生调用点 `0x14041D2C0` 是**条件支**——`0x14041D2A0..B9` 逐条为
        //   `r14w == 1` ∧ `[obj+0xEB8] == 0` ∧ `[obj+0x1234] == 0` ∧ `al != 0`，而 `al` 由
        //   「`map-123 <= 4` ∧ (X,Y) ∈ {(0xBE,0x41),(0xA7,0x3E)}」的**跳点豁免判据**给出
        //   （= 本仓 `MovementProtocol.IsJumpExemptPoint`）⇒ 它只在那几个豁免点上跑，**不是**走路接受路径的通用门。
        //   台架实证：按「通用门」接线会拒掉 `RunMovementFamilyTestAsync` 里 2 步的中途格（原生语义是
        //   「handler 只验终点格、中途由 step tick 拦」）⇒ 顺序/位置不对就是错的，故只留算式、接线待真帧定案。
        int mapNumber = GetGoInt(go, "Map");

        // 门③：终点格碰撞位图（原版 (cell & 0xC) != 0 ⇒ 弹回；IsWalkable = &4/&8 两道门，语义等价；
        // 无位图放行 = 原版零尺寸像同款）。
        if (mapNumber >= 0 && mapNumber < MapCollisionTables.MapSlotCount
            && !MapCollisionTables.IsWalkable(mapNumber, finalX, finalY))
        {
            SnapBackToCurrentPosition(session, currentX, currentY);
            return;
        }

        // 原版 sub_14041CED0 在接受路径时清对象缓存的旧 bit-2 格、预留路径终点格，
        // 随后 X/Y 写路径起点、OldX/OldY 写终点；失败路径不改旧预留。本地 ledger 用实例身份
        // 做同样的迁移，静态 .att 的 &4/&8 与运行时 bit-2 分开存储。
        int oldTx = GetGoInt(go, "TX"), oldTy = GetGoInt(go, "TY");
        int oldReservedX = GetGoInt(go, "OldX"), oldReservedY = GetGoInt(go, "OldY");
        bool committed = DynamicMapOccupancy.TryCommitPathReservation(go, mapNumber, finalX, finalY, () =>
        {
            bool ok = go.TrySet("X", (short)frameX)
                && go.TrySet("Y", (short)frameY)
                && go.TrySet("TX", (short)finalX)
                && go.TrySet("TY", (short)finalY)
                && go.TrySet("OldX", (short)finalX)
                && go.TrySet("OldY", (short)finalY);
            if (!ok)
            {
                go.TrySet("X", (short)currentX); go.TrySet("Y", (short)currentY);
                go.TrySet("TX", (short)oldTx); go.TrySet("TY", (short)oldTy);
                go.TrySet("OldX", (short)oldReservedX); go.TrySet("OldY", (short)oldReservedY);
                return false;
            }
            if (session.Attributes is not null)
            {
                session.Attributes.PositionX = frameX;
                session.Attributes.PositionY = frameY;
            }
            return true;
        });
        if (!committed)
        {
            SnapBackToCurrentPosition(session, currentX, currentY);
            return;
        }

        // 广播：C1 08 3D ⟨idx BE⟩⟨X⟩⟨Y⟩⟨dir<<4⟩ —— 发自己（mode==1）+ 75 槽视口。
        byte[] walkBroadcast = MovementProtocol.BuildWalkBroadcast((int)session.Id, finalX, finalY, facingDir);
        if (GetGoInt(go, "Type") == 1)
        {
            _ = SendToClientAsync(session, walkBroadcast);
        }

        _ = ViewportTables.BroadcastSeenBy((int)session.Id, walkBroadcast);

        // ★ step8：登记在途走路状态（原版 handler 置 +396=count+1 / +400=1 / +512 不设 ⇒ 首步立即到期）。
        //   步进 tick 每拍推进一步；途中任何一步被碰撞门拒绝 ⇒ 清态 + 弹回（见 TickWalkStep）。
        //   ⚠ 状态挂 host 字典而非 GameObject 属性袋 —— 属性袋是「绑定名→(类型,偏移)」的 Lua 面，
        //   自定义对象 TrySet 会静默 false（step8 实测踩坑）。
        if (steps.Count > 0)
        {
            _walkStates[(int)session.Id] = new MovementProtocol.WalkPathState
            {
                Steps = steps,
                BaseIntervalMs = MovementProtocol.WalkStepIntervalDefaultMs,
                Owner = session,
                MapNumber = mapNumber,
            };
        }
        else
        {
            // A zero-step frame or a path truncated before its first direction replaces
            // the previous request; retaining it lets the tick pull the player away.
            _walkStates.TryRemove((int)session.Id, out _);
        }
    }

    /// <summary>
    /// 弹回（原版 <c>sub_1404B2A40</c>：清旧占位 / 置新占位 / 合成 <c>C1 0A 10 X 0 Y…</c> 帧
    /// 调 0x10 handler sub_14041C0E0）—— 本重写版以同字节合成帧走 <see cref="HandlePosition"/>，
    /// 复用其坐标写点与 C1 07 4C 广播（占位位图 &amp;2 两侧同挂未建模）。
    /// </summary>
    private void SnapBackToCurrentPosition(ClientSession session, int currentX, int currentY)
    {
        byte[] synthetic =
        [
            0xC1,
            0x0A,
            MovementProtocol.CgPosition,
            (byte)currentX,
            0,
            (byte)currentY,
            0,
            0,
            0,
            0,
        ];
        HandlePosition(session, synthetic);
    }

    /// <summary>
    /// ★ step7：CG Main CheckSum（内码 0x03，原版 <c>sub_14041BE60</c>）。
    /// 校验支开关 <c>dword_1444D4360</c> live=0 ⇒ 死码；生产行为 = 静默 +
    /// 帧[3]==1 且 InGame 时置 +5452/+5456 请求旗 + <c>+124=0</c>。
    /// 旗的置位/消费（walk 门弹回）两侧同挂未建模（见 <see cref="MainCheckProtocol"/> 类注释）。
    /// </summary>
    private void HandleMainCheck(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4 || packet[3] != 1)
        {
            return;
        }

        if ((int)session.Id > MainCheckProtocol.MaxSlot || !session.CanActInGame())
        {
            return;
        }

        // 旗支未建模（登记）；+124 清零同理。可见行为 = 静默，与原版默认配置逐字节等价。
    }

    /// <summary>
    /// ★ 第一百零七轮：CG 0xA0 任务信息查询 / 0xA2 任务状态设置分派
    /// （<see cref="QuestProtocol"/> 类注释 = 全部一手依据）。
    /// </summary>
    private void HandleQuest(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet[CgCodeOffset] == QuestProtocol.CgQuestInfo)
        {
            HandleQuestInfo(session);
            return;
        }

        HandleQuestState(session, packet);
    }

    /// <summary>
    /// ★ 0xA0 任务信息查询（原版 <c>sub_1404227B0</c>，173 B）：
    /// 五重门 + <b>第⑥关 <c>sess+1866 == 0</c></b> ⇒ 回 54 B <c>C1 36 C0 C8</c> +
    /// <c>sess+1816..1865</c> 共 50 B ⇒ 末尾置 <c>sess+1866 = 1</c>。
    /// <para>★ 第⑥关比标准五重门多一道，且动作末尾把该位置 1 ⇒ <b>一次性闸门</b>
    /// （同次进入内第二次请求被挡）。原版 handler <b>不接包</b>，请求载荷被忽略。</para>
    /// </summary>
    private void HandleQuestInfo(ClientSession session)
    {
        if (!session.CanActInGame())
        {
            return;
        }

        GameObject? go = _objectTable?.GetUser((int)session.Id);
        if (go is null)
        {
            return;
        }

        // 第⑥关（伪码 `*(_BYTE *)(v2 + 1866) == 0`；属性名 SendQuestInfo）。
        if (GetGoInt(go, "SendQuestInfo") != 0)
        {
            return;
        }

        byte[] reply = QuestProtocol.BuildQuestInfoReply(go.QuestBitfield);
        go.TrySet("SendQuestInfo", true);
        _ = SendToClientAsync(session, reply);
    }

    /// <summary>0xA2 回帧的 <c>[5]</c> = 位图字节（伪码 <c>v9 &gt; 0xC7 ⇒ 0</c>，否则 <c>bitfield[v9 / 4]</c>）。</summary>
    private static byte BitfieldByte(GameObject go, int questId) =>
        questId >= 0 && questId / 4 < QuestProtocol.BitfieldBytes ? go.QuestBitfield[questId / 4] : (byte)0;

    /// <summary>
    /// ★ 0xA2 任务状态设置（原版 <c>sub_140422860</c>，786 B）：五重门 ⇒ 读 <c>packet[3]</c> = 任务 ID
    /// ⇒ 查 92 B 定义表（四道门）⇒ 查 124 B 需求表 ⇒ 按 state 分派 ⇒ 回 6 B
    /// <c>C1 06 86 &lt;ID&gt; &lt;旗&gt; &lt;字节&gt;</c>。
    /// <para>★ <b>第一百零八轮：两条支均已实装</b> ——
    /// 需求<b>不满足</b> ⇒ 回旗 <c>0xFF</c>；<b>满足</b> ⇒ 扣需求 → 施加奖励（每奖励一帧 0xA3 通知，
    /// 含 0xA0 前置与 75 槽视口补发）→ 写位图 → 初始化进度 → 回旗 <c>0/0xFF</c>
    /// （<c>state 2</c> 回 <c>0xFF</c>）。行为序 = 总账 §118.3 三态表。</para>
    /// <para>⚠ <b>仍登记</b>：<c>sub_1403FCF90</c>（2122 B 聚合区重建 —— 离线全文穷举证实它
    /// <b>只读 +182 不写</b> ⇒ 不影响通知实参取值，但外观/聚合区本身未闭合，归 §四-23 那一刀）·
    /// <c>sub_1404CA2E0</c> 内部通道（开关 <c>byte_1494FA6E9</c> 静态 0 无写者）·
    /// 奖励 <c>Type 4 / 5 / 128</c> 与扣除 <c>Type 1</c>（物品）·
    /// 通知帧 <c>[7]</c> = 原版栈洞 ⇒ 本仓发 0 · 各帧与 6 B 回帧的相对先后<b>未逐字节对拍</b>（L6 仍 0）。</para>
    /// </summary>
    private void HandleQuestState(ClientSession session, ReadOnlySpan<byte> packet)
    {
        lock (session.ActionSync)
            HandleQuestStateInsideActionGate(session, packet);
    }

    private void HandleQuestStateInsideActionGate(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!session.CanActInGame() || !IsQuestDataServerReady(session))
        {
            return;
        }

        GameObject? go = _objectTable?.GetUser((int)session.Id);
        if (go is null)
        {
            return;
        }

        // 原版读 `*(u8*)(a2 + 3)` ⇒ 短帧裸丢（对齐 88/100 轮先例）。
        if (packet.Length < QuestProtocol.QuestStateFrameMinLength)
        {
            return;
        }

        int questId = packet[3];

        // 原版 `sub_1404222B0`（300 B 全文）：查 92 B 定义表 + **四道门**
        // （等级上下界 / 重置门 / 职业门 / 职业 7 ∧ 任务 4..5 的位图例外）。任一不成立 ⇒ 整支不动作。
        // ★ 第一百零七轮续三：四道门已完整实装（见 QuestProtocol.TryResolveQuestRecord）。
        // ⚠ **仍开**（下一刀）：`sub_140429B90` 的 124 B 需求判定 + 6 B 回帧 + 写侧三函数 ——
        //   其中 **type 1（物品计数 `sub_14038FE90`）与 type 4（进度表 `sess+1900/1904`）未建模**，
        //   而 S21 数据**每个任务都含这两类行** ⇒ 判定无法完整化（见 QuestProtocol 类注释偏差 ②）。
        int classIndex = GetGoInt(go, "Class");
        int changeUp = GetGoInt(go, "ChangeUp");
        bool qualified = QuestProtocol.TryResolveQuestRecord(
            QuestTable.Current,
            questId,
            GetGoInt(go, "MasterLevel"),
            GetGoInt(go, "Level"),
            GetGoInt(go, "Reset"),
            classIndex,
            changeUp,
            go.QuestBitfield,
            out _);
        if (!qualified)
        {
            return;
        }

        // 原版 `sub_140429B90`（316 B 全文）：124 B 需求判定。
        // 不满足 ⇒ 回 6 B `C1 06 86 ⟨ID⟩ FF ⟨位图字节⟩`（旗 = 0xFF）。
        bool met = QuestProtocol.CheckQuestRequirement(
            QuestObjectiveTable.Current,
            _itemTable ?? ItemTable.Empty,
            session,
            questId,
            classIndex,
            changeUp,
            go.QuestBitfield);
        if (!met)
        {
            // 伪码：`v9 > 0xC7 ⇒ v11 = 0`，否则 `v11 = bitfield[v9 / 4]`。
            _ = SendToClientAsync(session,
                QuestProtocol.BuildQuestStateReply(questId, 0xFF, BitfieldByte(go, questId)));
            return;
        }

        // ---- 需求满足支（原版伪码定案）----
        //   state 0（未接）/3 ⇒ 扣 → 奖 → state = 1 · 回帧旗 0
        //   state 1（进行中）  ⇒ 扣 → 奖 → state = 2 · 回帧旗 0
        //   state 2（可交付）  ⇒ 扣 → 奖 → state = 2（不变） · 回帧旗 0xFF
        int state = QuestProtocol.GetState(go.QuestBitfield, questId);
        byte nextState = (byte)(state is 1 or 2 ? 2 : 1);
        byte flag = state == 2 ? (byte)0xFF : (byte)0;

        // ① 需求扣除（sub_140429DE0）—— 原版在扣的那一步即时发帧 ⇒ 紧随其后转发
        foreach (byte[] consumeFrame in QuestProtocol.ConsumeQuestRequirement(
                     QuestObjectiveTable.Current, session.QuestProgress, session,
                     questId, classIndex, changeUp, go.QuestBitfield, _itemTable))
        {
            _ = SendToClientAsync(session, consumeFrame);
        }

        // ② 奖励施加（sub_14042B990；★ 它读的是**旧状态** ⇒ 只在 state 1→2 那步真发奖）
        //   ⚠ 原版 LABEL_74 里的 sub_1403FCF90（聚合区重建 2122 B）本轮未复刻 —— 离线全文穷举
        //   证实它**只读 +182 不写**（`v3 = *(obj+182)` / `switch (*(obj+182) & 7)`）⇒ 通知实参取值
        //   不受影响；外观/聚合区本身要到 §四-23 消费链那一刀才闭合。
        foreach (byte[] notifyFrame in QuestProtocol.ApplyQuestReward(
                     QuestRewardTable.Current, session, questId, classIndex, changeUp, go.QuestBitfield,
                     plusStatPoint: _config.PlusStatPoint, recordField: CombatPipeline.SkillRecordField,
                     // ★ Type128 落的是实体上的 GiantMount 两字节（原生行 295..302 先清 +5505 再写 +5504），
                     //   消费方 = Viewport 外观记录 [64]；装载腿同一位置（见 §五.1c／G-49）。
                     setGiantMount: (mount, status) =>
                     {
                         _ = go.TrySet("GiantMountType", mount);
                         _ = go.TrySet("GiantMountStatus", status);
                     }))
        {
            SendQuestNotify(session, go, notifyFrame);
        }

        // ★ 2026-11-04 R216：转职类奖励（Type 2/16/32/64 → `PromoteClass`）改的是 **attrs** 上的
        //   DBClass/ChangeUp，而资格门与目标钩子读的是**实体**（obj+182 / obj+183）。原生 LABEL_73
        //   是直接写 obj 那两字节（`*((_BYTE*)obj+182)=v40; *((_BYTE*)obj+183)=v40 & 0xF`）。
        //   ★ 本仓两格的**存储形态不同**（一手核对 `GameObjectStorage.Mirrors`）：
        //     · obj+182 DBClass —— **有镜像**（`GameObjectStorage.cs:166` 直接读写 attrs.DBClass）
        //       ⇒ attrs 写就是实体写，无须再搬（搬了是同值自赋，留着只会误导后来人）。
        //     · obj+183 ChangeUp —— **无镜像**（全表只有 182 那一条，183 走 `_shadow` 字节）
        //       ⇒ 不同步则「刚转完职」的角色在下次判定里仍是旧 ChangeUp（与 R215 那格零写者
        //         是同一个存储分歧）。长期正解是给 183 补一条镜像（与 182/184/1924 同族），
        //         但那会改变 R215 已验证的形态 ⇒ 本轮按最小改动显式同步，登记见总账 §五.1c。
        //   ⚠ 只同步 ChangeUp：原生这段**不动** obj+180(Class)。
        //   ⚠ attrs 为空 ⇒ `ApplyQuestReward` 已在 818 行整支早退（没有任何奖励可同步），
        //     且此处**不能**写成 `?.ChangeUp ?? 0` —— 那会把实体那格清 0，比不同步更糟。
        if (session.Attributes is { } promoted)
        {
            _ = go.TrySet("ChangeUp", promoted.ChangeUp);
        }

        // ③ 写位图状态（写门 0xC7）
        QuestProtocol.TrySetState(go.QuestBitfield, questId, nextState);

        // ④ 进度表初始化（sub_140429CD0）
        QuestProtocol.InitQuestProgress(
            QuestObjectiveTable.Current, session.QuestProgress, questId, classIndex, changeUp, go.QuestBitfield);
        SubmitQuestKillCountSave(session, "quest-state");

        // ⑤ 6 B 回帧（sub_140429B90 的尾）
        //   ⚠ 它与①②各帧的**相对先后**只按 §118.3 的行为序排，未逐字节对拍（L6 仍 0）。
        _ = SendToClientAsync(session,
            QuestProtocol.BuildQuestStateReply(questId, flag, BitfieldByte(go, questId)));
    }

    /// <summary>
    /// 原版 <c>sub_140422FF0</c> 的三段：① 前置 <c>sub_140422F70</c> = 0xA0 的 54 B 位图回显
    /// （一次性闸门 <c>sess+1866</c>；★ 它**没有**五重门 —— 是内部发送器，不是协议入口）；
    /// ② 把 0xA3 帧发给本人；③ 沿 <c>obj+1120</c>（VpPlayer2）75 槽把同帧补发给
    /// <c>[0] != 0 ∧ [1] ∈ {1,6}</c> 的条目 —— 原版 <c>sub_14048E280</c> 只用第二实参定目标
    /// （第一实参是垃圾值），故补发目标 = 条目的 <c>[2..5]</c> 槽号。
    /// </summary>
    private void SendQuestNotify(ClientSession session, GameObject go, ReadOnlySpan<byte> frame)
    {
        if (GetGoInt(go, "SendQuestInfo") == 0)
        {
            _ = SendToClientAsync(session, QuestProtocol.BuildQuestInfoReply(go.QuestBitfield));
            go.TrySet("SendQuestInfo", true);
        }

        byte[] copy = frame.ToArray();
        _ = SendToClientAsync(session, copy);
        _ = ViewportTables.BroadcastSeenBy((int)session.Id, copy);
    }

    /// <summary>
    /// GameObject 属性读值转 int（缺属性 = 0；0x10 路径上四个字段都有装载者）。
    /// <para>★ 2026-10-30 订正：原先直接 <c>IConvertible.ToInt32</c> ⇒ 属性存的是**字符串形态**且为空
    /// （<c>TeleportCarriageStatus=""</c> 这类"列在表里但没人写过"的格）时炸 <c>FormatException</c>；
    /// 分发器跑在接收循环线程上，异常逃出 <c>ReceiveLoopAsync</c> 的 catch 过滤器 ⇒ 循环退出 +
    /// <c>ReleaseSlot</c>，症状是「客户端一发消息就掉线」而日志无痕（本轮由 0x1E 腿抓出）。
    /// ⇒ 统一走 <see cref="GetGoIntTolerant"/>，语义与旧版一致（能解析的照旧，不能的按 0）。
    /// ★ 2026-11-05 再订正：「不能的按 0」把 <c>Kind.Char</c> 那 18 格的**非零值也吞成 0**
    ///   （读回来是单字符字符串）⇒ 见 <see cref="GetGoIntTolerant"/> 的 ToCharByte 口径。
    /// ⚠ 同族曾有个 <c>IsGoFlagSet</c>（判 <c>value is bool</c>）：对 U8/Char 格恒 false，
    ///   两处调用点（走路 +560 门 / 采矿 +130 门）都已改成本方法的数值判据，该方法随之删除。
    /// </para>
    /// </summary>
    private static int GetGoInt(GameObject go, string propertyName) => GetGoIntTolerant(go, propertyName);

    /// <summary>
    /// ★ <b>Slice-L1：<c>0xFE</c> 脚本包 → Lua 桥</b>。
    ///
    /// <para>原版 <c>sub_14005CF70</c>：长度门 → 取 head → 追加进全局 <c>::Src</c> →
    /// 调 <c>BridgeFunction_OnPacketRecv</c> → 返回其返回值。<b>不做任何游戏业务</b>。</para>
    ///
    /// <para><b>⚠ 本重写版的两处已登记差异</b>（不得当作已验收）：</para>
    /// <list type="bullet">
    /// <item><b>未接 Lua 解释器</b> —— <c>_lua</c> 目前只跑「已注册的托管 handler」；
    /// 没有 handler 时 <see cref="LuaBridgeHost.Dispatch"/> 返回 0（放行），
    /// 与原版「Lua 未接管则走原路径」一致。</item>
    /// <item><b>五重门未施加</b> —— 本码在 CG 总表里是<b>单码</b>，未记「共享守卫 <c>sub_1404A8D10</c>」，
    /// 故不套 <see cref="ClientSession.CanActInGame"/>。<b>此判断未经一手取证</b>，
    /// 登记在规格 §八；若真机发现该码确受守卫，改这一处即可。</item>
    /// <item>★ <b>字段基准是「假定 <c>a3 = 帧首</c>」</b> —— 伪码给的是 <c>a3[4]</c>/<c>a3[6]</c>，
    /// 但 <c>a3</c> 是否含帧头<b>从未被独立取证</b>（见 <see cref="ScriptPacketChannel"/> 类注释的
    /// 2026-09-19 订正）。本调用点<b>显式</b>传入默认基准并在日志里标注该假定，
    /// 以免这些数字以「已知事实」的姿态传播。</item>
    /// </list>
    /// </summary>
    private void HandleScriptPacket(ClientSession session, ReadOnlySpan<byte> packet)
    {
        // ⚠ 基准显式化：下方三个常量合起来表达的是「假定 a3 = 帧首」这一**未取证**假定，
        //    不是「已测得的帧头长度」。取到真帧后应改这里（单点）。
        if (!ScriptPacketChannel.ParseWithBasis(
                packet,
                ScriptPacketChannel.DefaultSubHeaderOffset,
                ScriptPacketChannel.DefaultPayloadOffset,
                ScriptPacketChannel.DefaultMinimumLength,
                out ScriptPacketRequest request))
        {
            // 原版：if (n6 < 6) return 0 —— 裸丢，无日志。
            _log.Warn(
                $"[ScriptPacket] session {session.Id}: frame too short " +
                $"({packet.Length}B < {ScriptPacketChannel.DefaultMinimumLength}) ⇒ dropped");
            return;
        }

        // ★ 交给 Lua 桥（累加缓冲 + BridgeFunction_OnPacketRecv + 返回值归一）。
        // ★ Slice-L4：若有真解释器，**累加缓冲仍由桥持有**（原版 ::Src 是引擎全局），
        //    但钩子派发走真 Lua 全局函数 BridgeFunction_OnPacketRecv。
        // shard_016 sub_1404162C0 case 254 calls sub_14005CF70 then breaks;
        // the return is discarded. Do not redispatch or fabricate a fallback from 0/1.
        int verdict = _lua.OnScriptPacketReceived(session.Id, session.Id, request);
        _ = verdict;
    }

    // ================================================================
    //  CG 0xBF 0x85/0x86 —— 传送双子码（第四十七轮；
    //  取证档 技能表生产数据源取证_2026-09-21.md §十四 + 本刀归属订正，TeleportProtocol 类注释）
    // ================================================================

    /// <summary>
    /// 0xBF 码族二级分派：0x85 → 传送信息查询（28B 应答）/ 0x86 → 传送执行（6B 应答）。
    /// </summary>
    private void HandleTeleport(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!TeleportProtocol.TryParse(packet, out byte sub, out byte type))
        {
            // 短帧防御性丢弃（原版读 [4] 前无长度门 —— 登记为改进）。
            _log.Warn($"[Teleport] session {session.Id}: frame too short ({packet.Length}B) ⇒ dropped");
            return;
        }

        if (sub == TeleportProtocol.SubQuery)
        {
            HandleTeleportQuery(session, type);
            return;
        }

        HandleTeleportExecute(session, type);
    }

    /// <summary>
    /// ★ <b>0xBF 0x85 —— 传送信息查询</b>（原版 sub_14001D860 全文照抄，半建模见尾注）。
    ///
    /// <para>门序：五重门 → type &lt; 9 → 调 sub_14001D510（类型前置检查）填 28B 栈帧 →
    /// <c>sub_14048E280(…, 28)</c>。★ <b>本实装不发该帧</b>：28B 的帧头 4 字节在原版是
    /// <b>未初始化栈值</b>（v10 无任何 store，函数体内也无 head 常量）⇒ 线上帧头不可一手定值
    /// ⇒ 按「不发计数」同口径处理（<see cref="TeleportProtocol.QueryReplyWithheld"/>）；
    /// 布局与装载预设已文档化进 <see cref="TeleportProtocol.BuildQueryReply"/> 并由自检钉住。
    /// </para>
    /// </summary>
    private void HandleTeleportQuery(ClientSession session, byte type)
    {
        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[Teleport] session {session.Id}: 0x85 rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type})");
            return;
        }

        if (type >= 9)
        {
            // 原版 sub_14001D860 的 type 界（0x14001d89c）：≥9 静默丢。
            return;
        }

        TeleportProtocol.QueryReplyWithheld++;
        _log.Info(
            $"[Teleport] session {session.Id}: 0x85 query type={type} => 28B reply withheld " +
            "（帧头 4B 原版为栈残留，不可一手定值；布局已文档化，目标槽写入者未建模）");
    }

    /// <summary>
    /// ★ <b>0xBF 0x86 —— 传送执行</b>（原版 sub_14001D9A0 全文照抄，零像裁定见 TeleportProtocol 类注释）。
    ///
    /// <para>门序：五重门 → 组队门（未建模按放行）→ 目标槽读。★ <b>零像裁定（第四十八轮已取证）</b>：目标槽 =
    /// CBossFightSystem 9 类型槽（+1352 由 SetMonster 于事件激活时写）；部署态不开事件 ⇒ 恒空 ⇒
    /// type 2/3 的 +0==+8 空判、其余的 objIdx/指针空判全中 ⇒ <b>所有 type 都落 result 3</b>。
    /// ★ <b>接线轮（2026-10-24）</b>：本方法不再手搓零像，改调完整门序执行器
    /// <see cref="TeleportProtocol.ExecuteGateSequence"/>（①..⑦ 全序）—— <see cref="TeleportProtocol.TargetSlotProvider"/>
    /// 未注入 = 零像 ⇒ 执行器在 ③ 门前就返回 <c>result 3</c> 并把 <c>ExecuteZeroImageReplies</c> 记在同一本账上
    /// ⇒ <b>运行期与接线前逐字一致</b>（同 result、同帧、同计数），而 ⑤⑥⑦（MoveList 扫描 / 等级重置窗 /
    /// 金币门 / 危险物品与卷轴支 / 移动引擎 / 组队同行）随 provider 注入即整链激活。</para>
    /// ★ 成功路径会回帧 result 0（n5 初值 0，LABEL_47 统一发送）—— 零像下不可达。
    /// <para><b>① 五重门与 <see cref="ClientSession.CanActInGame"/> 的关系（本轮实测口径）</b>：
    /// 执行器的 <see cref="TeleportProtocol.PassesEntryGate"/> 读的是对象像 ——
    /// <c>Connected(+24)</c>/<c>Type(+128)</c> 有会话镜像（= State / SessionType），
    /// <c>CloseCount(+30)</c> 与 <c>MapServerMoveQuit(+3432)</c> <b>无镜像</b>（生产侧零写者 ⇒ 影子恒 0）
    /// ⇒ 凡过上方 host 五重门的会话，对象侧四判必同判 ⇒ 双保险不冲突、不会产生「该回帧却静默」的分叉。
    /// host 守卫因此<b>保留</b>（SelfTest 的 CanActInGame 面也依赖它）。</para>
    /// </summary>
    private void HandleTeleportExecute(ClientSession session, byte type)
    {
        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[Teleport] session {session.Id}: 0x86 rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type})");
            return;
        }

        // ① 五重门在对象侧的重述：无像 ⇒ 原版五重门读不到 +24==3 ⇒ 静默不回帧（n6 直返）。
        // （上方 host 守卫已保证在界会话必有像；本支只在槽回收竞态里可达。）
        GameObject? go = ResolveUserObject(session);
        if (go is null)
        {
            _log.Warn($"[Teleport] session {session.Id}: 0x86 对象像不可解析 ⇒ 静默（原版五重门同形）");
            return;
        }

        // ①..⑦ 完整门序（sub_14001D9A0）。★ 不注入 TargetSlotProvider = 零像稳态 ⇒ 恒 result 3；
        // 组队许可 sub_1404E6DB0 / 前置检查 sub_14001D510 / 玩法态旗 sub_1404B3950 三存根按放行 ⇒
        // result 5 与 ⑤⑥⑦ 各支在零像下均不可达（分账见 TeleportProtocol 计数器）。
        byte? result = TeleportProtocol.ExecuteGateSequence(
            go,
            type,
            session.Inventory,
            resolveObject: index => _objectTable?.GetUser(index),
            grid: session.Grid,
            itemTable: _itemTable);

        if (result is null)
        {
            // 五重门拒绝 ⇒ 不回帧（EntryGateNoReplies 已在执行器内计数）。
            _log.Info(
                $"[Teleport] session {session.Id}: 0x86 type={type} 被对象侧五重门拒 ⇒ 静默（原版同形）");
            return;
        }

        _ = SendToClientAsync(session, TeleportProtocol.BuildReply(type, result.Value));
    }

    /// <summary>客户端帧里一级码的位置（<c>C1 &lt;size&gt; &lt;码&gt; …</c>）。</summary>
    private const int CgCodeOffset = ItemFamilyProtocol.CgOffsetCode;

    // ================================================================
    //  CG 0x7E —— 强化被动树（第四十五轮；取证档 技能表生产数据源取证_2026-09-21.md §十二/§十三）
    // ================================================================

    /// <summary>0x7E 码族二级分派（原版 case 126LL 的内层 switch，伪码库 0x1404162c0 直证）。</summary>
    private void HandleEnhanceSkillTree(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte sub = packet[3];
        switch (sub)
        {
            case EnhanceSkillPassiveProtocol.SubPassiveLevelUp:
                HandlePassiveLevelUp(session, packet);
                break;
            case EnhanceSkillPassiveProtocol.SubStatsConfirm:
                HandlePassiveStatsConfirm(session, packet);
                break;
            case EnhanceSkillPassiveProtocol.SubMainTree:
                HandleMainTreeAdd(session, packet);
                break;
            default:
                _log.Warn(
                    $"[EnhanceSkillTree] session {session.Id}: 0x7E 子码 0x{sub:X2} 未取证" +
                    "（原版打 [PacketUnk][Head:0x7E][SubHead]）—— 不回帧");
                break;
        }
    }

    /// <summary>
    /// ★ <b>0x7E 05 —— 被动树加点</b>（原版 <c>sub_14028E230</c> 全文照抄，半建模见尾注）。
    ///
    /// <para>门序：特性开关 → 五重门（<see cref="ClientSession.CanActInGame"/>）→
    /// <c>+4392</c> 待定旗 → 200ms 节流（★ 节流基准在任何校验前就写，<c>0x14028e324</c>）→
    /// Class 界 → 表查（按 Group+Index，<i>查无只打日志不回帧</i>）→ 计数环 → 阶段/上限/消耗 →
    /// 点数门（不足回 result 7）→ 槽位 upsert → 成功回 18B（result 1）→ 特殊技能置待定旗。</para>
    ///
    /// <para>⚠ <b>未建模并登记</b>：① <c>sub_14028D1C0</c> 门（已有槽路径的唯一拦阻，按放行）；
    /// ② 特殊技能的效果应用 <c>sub_140352EE0</c>（14 参，§三十三 半建模账沿用）—— 只计数；
    /// ③ 成功后的两处通知 <c>sub_1404850D0</c> / <c>sub_1404018B0</c>；④ 值块 <c>lv+1 = 41</c>
    /// 的越界读按 0 补；⑤ 短帧防御性丢弃（原版读 [4..6] 前无长度门）。</para>
    /// </summary>
    internal void HandlePassiveLevelUp(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!_config.EnhancePassiveEnabled)
        {
            return;
        }

        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[PassiveTree] session {session.Id}: 0x7E 05 rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type})");
            return;
        }

        // +4392 待定旗：上一笔特殊技能还没被 0x7E 07 确认 ⇒ 静默丢（原版 0x14028e2bc）。
        if (session.PassivePendingFlag)
        {
            _log.Info($"[PassiveTree] session {session.Id}: 0x7E 05 dropped — pending confirm flag set");
            return;
        }

        // 200ms 节流（0x14028e2c8）；★ 基准写入在后续所有校验之前（0x14028e324）。
        uint now = (uint)Environment.TickCount;
        if (now - session.PassiveCooldownTick < EnhanceSkillPassiveProtocol.RateLimitMilliseconds)
        {
            return;
        }

        session.PassiveCooldownTick = now;

        // 短帧防御性丢弃（原版无长度门 —— 登记为改进）。
        if (!EnhanceSkillPassiveProtocol.TryParseLevelUp(packet, out byte group, out byte index, out byte levelUp))
        {
            _log.Warn($"[PassiveTree] session {session.Id}: frame too short ({packet.Length}B) ⇒ dropped");
            return;
        }

        ushort cls = session.SessionClass;
        if (cls > EnhanceSkillPassiveProtocol.MaxSessionClass)
        {
            // 原版：只打 [Error] Dont Have Info 日志，不回帧（0x14028e342）。
            _log.Warn(
                $"[PassiveTree] session {session.Id}: Dont Have Info [Group:{group}][Index:{index}][Class:{cls}]");
            return;
        }

        // 表查按 (Class, Group, Index) —— 命中前不知道技能号（PAIR64 判据 rec+4/+8，0x14028e3a7）。
        if (!GameObjectEnhanceSkillPassiveTable.TryGetByIndex(cls, group, index,
                out GameObjectEnhanceSkillPassiveTable.Definition? record))
        {
            _log.Warn(
                $"[PassiveTree] session {session.Id}: Dont Have Info [Group:{group}][Index:{index}][Class:{cls}]");
            return;
        }

        // 计数环（0x14028e3ff..0x14028e499）：120 槽强化技能里与被动组同色（Color == Group!=0）的等级总和。
        GameObjectEnhanceSkillSlot[] enhanceSlots = _objectTable?.GetUser(session.Id)?.EnhanceSlots ?? [];
        int totalLevels = EnhanceSkillPassiveProtocol.CountLinkedEnhanceLevels(
            enhanceSlots, cls, record.Group, GameObjectMasterSkillTable.IsValidPassiveMasterHeader);

        int stage = EnhanceSkillPassiveProtocol.SelectStage(
            totalLevels, record.PointConditions[0], record.PointConditions[1], record.PointConditions[2]);
        if (stage < 0)
        {
            // 原版 0x14028e4cd → LABEL_74：三阶段均不命中，读阶段配置/操作被动槽之前回结果 4。
            SendPassiveReply(session, EnhanceSkillPassiveProtocol.ResultInvalid, session.EnhancePassivePoints, 0, 0, 0, 0);
            return;
        }

        int maxPoint = record.MaxPoints[stage];
        int needPoint = record.NeedPoints[stage];
        if (levelUp > maxPoint)
        {
            // LABEL_74（n7=4）：请求超该阶段 MaxPoint（0x14028e4ec）。
            SendPassiveReply(session, EnhanceSkillPassiveProtocol.ResultInvalid, session.EnhancePassivePoints, 0, 0, 0, 0);
            return;
        }

        bool special = EnhanceSkillPassiveProtocol.IsSpecialSkill(record.SkillIndex);
        GameObjectEnhanceSkillSlot[] slots = session.PassiveSkillSlots;
        int existingIdx = EnhanceSkillPassiveProtocol.FindSlot(
            slots, record.SkillIndex, record.Group, GameObjectMasterSkillTable.IsValidPassiveMasterHeader);
        int cost = EnhanceSkillPassiveProtocol.ComputeCost(
            levelUp, needPoint, existingIdx >= 0 ? slots[existingIdx].Level : -1);

        if (existingIdx >= 0)
        {
            int currentLevel = slots[existingIdx].Level;
            if (levelUp <= currentLevel + 1)
            {
                // 原版 0x14028e521：目标 ≤ 现等级+1 ⇒ LABEL_74（n7=4）。
                SendPassiveReply(session, EnhanceSkillPassiveProtocol.ResultInvalid, session.EnhancePassivePoints, 0, 0, 0, 0);
                return;
            }

            int newLevel = EnhanceSkillPassiveProtocol.ExistingSlotNextLevel(special, levelUp, currentLevel);
            if (newLevel >= maxPoint)
            {
                // 原版 0x14028e5aa：新等级 ≥ MaxPoint ⇒ LABEL_74（n7=4）。
                SendPassiveReply(session, EnhanceSkillPassiveProtocol.ResultInvalid, session.EnhancePassivePoints, 0, 0, 0, 0);
                return;
            }

            // 原版点数门在槽位写入之前；先记下待提交值，等点数门通过再写槽。
            int existingNewLevel = newLevel;
            if (!TryCommitPassiveLevelUp(session, cost, () =>
                WritePassiveSlot(slots, existingIdx, record.SkillIndex, existingNewLevel, record.Group, cls)))
            {
                SendPassiveReply(session, EnhanceSkillPassiveProtocol.ResultPointsInsufficient, session.EnhancePassivePoints, 0, 0, 0, 0);
                return;
            }
        }
        else
        {
            if (!special && maxPoint < 1)
            {
                // 原版 0x14028e578：非特殊首学要求 MaxPoint ≥ 1 ⇒ 否则 LABEL_74（n7=4）。
                SendPassiveReply(session, EnhanceSkillPassiveProtocol.ResultInvalid, session.EnhancePassivePoints, 0, 0, 0, 0);
                return;
            }
        }

        // 点数门（0x14028e53c）—— 状态提交和点数扣除由同一事务助手控制。
        // 已有槽路径在上方处理；新槽写入与点数扣除在此作为同一个成功提交。
        if (existingIdx < 0)
        {
            int committedIdx = -1;
            bool committed = TryCommitPassiveLevelUp(session, cost, () =>
            {
                // 新槽（sub_140464EB0 → AddEnhancePassiveSkill）：找不到空槽原版**忽略返回值照走**（0x14028e5f1），
                // 本实装照抄这个不测并计数。
                int insertIdx = EnhanceSkillPassiveProtocol.FindInsertIndex(
                    slots, GameObjectMasterSkillTable.IsValidPassiveMasterHeader);
                if (insertIdx < 0)
                {
                    _log.Warn(
                        $"[PassiveTree] session {session.Id}: Any Slot Is empty [Index:{record.SkillIndex}] " +
                        "—— 原版忽略插入失败照走，本实装同形（槽未写）");
                    return;
                }

                int freshLevel = EnhanceSkillPassiveProtocol.FreshSlotLevel(special, levelUp, needPoint);
                WritePassiveSlot(slots, insertIdx, record.SkillIndex, freshLevel, record.Group, cls);
                committedIdx = insertIdx;
            });
            if (!committed)
            {
                SendPassiveReply(session, EnhanceSkillPassiveProtocol.ResultPointsInsufficient, session.EnhancePassivePoints, 0, 0, 0, 0);
                return;
            }

            existingIdx = committedIdx;
        }

        // 成功回帧：按技能号重查记录与槽（0x14028e648 / 0x14028e685）；任一查无 ⇒ 原版不发帧。
        if (!GameObjectEnhanceSkillPassiveTable.TryGet(cls, record.Group, record.SkillIndex,
                out GameObjectEnhanceSkillPassiveTable.Definition? reRecord)
            || existingIdx < 0)
        {
            _log.Warn(
                $"[PassiveTree] session {session.Id}: Dont Have Info [Group:{group}][Index:{index}][Class:{cls}]" +
                "（回查失败 ⇒ 原版亦不发帧）");
            return;
        }

        int level0 = slots[existingIdx].Level;
        int segment = EnhanceSkillPassiveProtocol.SelectValueSegment(reRecord, level0);
        int oneBased = level0 + 1;
        uint valueBits = EnhanceSkillPassiveProtocol.GetValueBits(reRecord, segment, oneBased);
        // ★ lv+1 = 41 越槽读取原版为越界读（段 1 越过记录尾）⇒ 补 0 并登记。
        uint nextBits = oneBased < GameObjectEnhanceSkillPassiveTable.ValueSlotCount
            ? EnhanceSkillPassiveProtocol.GetValueBits(reRecord, segment, oneBased + 1)
            : 0u;
        SendPassiveReply(
            session,
            EnhanceSkillPassiveProtocol.ResultSuccess,
            session.EnhancePassivePoints,
            (byte)(level0 + 1),
            (byte)reRecord.Index,
            valueBits,
            nextBits);

        // 尾部：只有四个特殊技能置待定旗 + 申请效果（0x14028e713..0x14028e823）。
        if (EnhanceSkillPassiveProtocol.IsSpecialSkill(reRecord.SkillIndex))
        {
            int effectId = EnhanceSkillPassiveProtocol.SpecialSkillEffect(reRecord.SkillIndex);
            int instanceSlot = session.Effects.FindSlot(effectId);
            if (instanceSlot < 0 || session.Effects.IsSlotRemoving(instanceSlot))
            {
                // ⚠ sub_140352EE0（14 参效果应用）未建模 —— 计数登记（§三十三 半建模账沿用）。
                _log.Info(
                    $"[PassiveTree] session {session.Id}: skill {reRecord.SkillIndex} ⇒ effect {effectId} " +
                    "apply (sub_140352EE0) 未建模，计数跳过");
            }

            session.PassivePendingFlag = true;
            session.PassivePendingSkill = (ushort)reRecord.SkillIndex;
        }

        // ⚠ sub_1404850D0（0x14028e5f1）/ sub_1404018B0（0x14028e60d）两处通知未建模，登记。
    }

    private static bool TryCommitPassiveLevelUp(ClientSession session, int cost, Action commit)
    {
        if (!EnhanceSkillPassiveProtocol.TryCommitWithPoints(
                session.EnhancePassivePoints, cost, commit, out int remainingPoints))
        {
            return false;
        }

        session.EnhancePassivePoints = remainingPoints;
        return true;
    }

    /// <summary>
    /// ★ <b>0x7E 07 —— 被动加点属性确认</b>（原版 <c>sub_14028E880</c>，半建模见尾注）。
    ///
    /// <para>门序：特性开关 → 五重门 → <c>+4392</c> 旗<b>必须已置</b>（未置 ⇒ 静默 return，不清）→
    /// kind 必须是玩家（Bot ⇒ 只清旗）→ 按待定技能找 40 槽 → 效果实例（283/288）在挂且非摘除中 ⇒
    /// 校验 <c>Σ(客户端 5×u16 + 实例基值 5×u16) == (int)值块[level] × (level+1)</c> ⇒
    /// 相等：落 buff（<b>未建模，计数</b>）+ 清 <c>+4392/+4394</c>；不等：只清 <c>+4392</c>。
    /// <b>任何路径都不回帧</b>（原版两支都只走 <c>sub_1404018B0</c> 通知，亦未建模）。</para>
    ///
    /// <para>⚠ <b>登记</b>：① <c>+1924 &lt; dword_1444D4980</c> 门按放行（两侧静态 0、运行期装填）；
    /// ② 倍率读法 = 值块浮点的<b>数值截断</b>（<c>sub_14028B8C0</c> 返回 float、调用方 (int) 截断 ——
    /// Hex-Rays 的位转换显示是误译，取证档 §十三.4）；③ 大师 +116（MatchIndex 第一级回退源）无名未建模。</para>
    /// </summary>
    private void HandlePassiveStatsConfirm(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!_config.EnhancePassiveEnabled)
        {
            return;
        }

        if (!session.CanActInGame())
        {
            return;
        }

        // +4392 未置 ⇒ 静默 return（原版整条 && 链断在旗上，不清任何东西，0x14028e8fa）。
        if (!session.PassivePendingFlag)
        {
            return;
        }

        // 短帧防御性丢弃（原版无长度门 —— 登记为改进）；按原版失败支语义清旗。
        if (!EnhanceSkillPassiveProtocol.TryParseStatsConfirm(packet, out EnhanceSkillPassiveProtocol.StatsAllocation stats))
        {
            session.PassivePendingFlag = false;
            return;
        }

        // kind 6（Bot）⇒ 只清旗（原版 0x14028e93d 的 goto LABEL_32）。
        if (session.Type != SessionType.Player)
        {
            session.PassivePendingFlag = false;
            return;
        }

        GameObjectEnhanceSkillSlot[] slots = session.PassiveSkillSlots;
        int slotIdx = EnhanceSkillPassiveProtocol.FindSlot(
            slots, session.PassivePendingSkill, -1, GameObjectMasterSkillTable.IsValidPassiveMasterHeader);
        if (slotIdx < 0)
        {
            session.PassivePendingFlag = false;
            return;
        }

        int skill = slots[slotIdx].SkillIndex;
        // 1138/1241 → 283（反查表字节 849）；其余（含 1143/1242）→ 288（字节 864）—— 原版缺省支。
        int effectId = skill is 1138 or 1241 ? 283 : 288;
        int instanceSlot = session.Effects.FindSlot(effectId);
        if (instanceSlot < 0 || session.Effects.IsSlotRemoving(instanceSlot))
        {
            session.PassivePendingFlag = false;
            return;
        }

        Span<ushort> baseValues = stackalloc ushort[EnhanceSkillPassiveProtocol.StatsCount];
        session.Effects.GetSlotBaseValues(instanceSlot, baseValues);
        int sum = stats.V1 + baseValues[0] + stats.V2 + baseValues[1] + stats.V3 + baseValues[2]
            + stats.V4 + baseValues[3] + stats.V5 + baseValues[4];

        // 期望值 = (int)被动值块[当前等级] × (当前等级+1)；
        // 门：class ≥ 3 ∧ 槽存在（0x14028eab3）。class &lt; 3 ⇒ 倍率 0 ⇒ 期望 0（客户端须全零分配）。
        int multiplier = 0;
        GameObjectEnhanceSkillSlot slot = slots[slotIdx];
        if (session.SessionClass >= 3
            && GameObjectEnhanceSkillPassiveTable.TryGet(session.SessionClass, slot.Group, skill,
                out GameObjectEnhanceSkillPassiveTable.Definition? record)
            && slot.Level < GameObjectEnhanceSkillPassiveTable.ValueSlotCount)
        {
            int segment = EnhanceSkillPassiveProtocol.SelectValueSegment(record, slot.Level);
            multiplier = (int)record.GetValue(segment, slot.Level);
        }

        int expected = multiplier * (slot.Level + 1);
        if (expected == sum)
        {
            // ⚠ sub_140353530 + sub_140352EE0（buff 落地，5 项属性）未建模 —— 计数登记。
            _log.Info(
                $"[PassiveTree] session {session.Id}: skill {skill} stats confirmed " +
                $"(sum {sum} == expected {expected}) ⇒ buff apply (sub_140352EE0) 未建模，计数跳过");
            session.PassivePendingSkill = 0;
        }
        else
        {
            _log.Info(
                $"[PassiveTree] session {session.Id}: skill {skill} stats mismatch " +
                $"(sum {sum} != expected {expected}) ⇒ 只清待定旗（原版 LABEL_32 同形）");
        }

        session.PassivePendingFlag = false;
    }

    /// <summary>发 18B <c>C1 12 7E 05</c> 回帧（原版 <c>sub_14048E280(…, &amp;buf, 18)</c>）。</summary>
    private void SendPassiveReply(
        ClientSession session,
        byte result,
        int remainingPoints,
        byte newLevel,
        byte index,
        uint valueBits,
        uint nextValueBits)
    {
        _ = SendToClientAsync(
            session,
            EnhanceSkillPassiveProtocol.BuildReply(
                result,
                (ushort)(remainingPoints & 0xFFFF),
                newLevel,
                index,
                valueBits,
                nextValueBits));
    }

    /// <summary>
    /// 槽位写入（<c>sub_14045D970</c> 的<b>已建模半边</b>）：<c>+8</c> 等级 ·
    /// <c>+10</c> MatchIndex（大师 <c>+116</c> 无名未建模 ⇒ 强化表 <c>+196</c> RelatedSkill → 技能号）·
    /// <c>+12</c> 技能 · <c>+14</c> Group · <c>+16</c> 标记 0xFFFF（与空槽同值，靠有效大师头区分占位 ——
    /// <see cref="EnhanceSkillPassiveProtocol.FindInsertIndex"/> 的第二判据正是为此）。
    /// ⚠ <c>+20/+24</c> 派生值无读者，未建模。
    /// </summary>
    private static void WritePassiveSlot(
        GameObjectEnhanceSkillSlot[] slots,
        int index,
        int skill,
        int level,
        int group,
        ushort sessionClass)
    {
        int matchIndex = skill;
        if (GameObjectEnhanceSkillTable.TryGet(skill, sessionClass, group,
                out GameObjectEnhanceSkillTable.Definition? definition)
            && definition.RelatedSkill != 0)
        {
            matchIndex = definition.RelatedSkill;
        }

        slots[index] = new GameObjectEnhanceSkillSlot(
            skill,
            matchIndex,
            group,
            level,
            GameObjectEnhanceSkillSlot.DefinitionFree);
    }

    /// <summary>
    /// 交易 / 组队码族（**地址簇首批**，9 码）分派 —— 按 <c>帧[2]</c> 一级码路由。
    ///
    /// <para><b>先过五重门</b>（原版 <c>sub_1404A8D10</c>，本族 8/8 码第一句都是它）：
    /// 失败 ⇒ <b>裸 <c>return</c>，不发任何帧</b>，对应 <see cref="ClientSession.CanActInGame"/>。</para>
    ///
    /// <para><b>本轮实装范围（诚实登记，勿读成「全族已实装」）</b>：</para>
    /// <list type="bullet">
    /// <item><c>0x42</c> 组队列表 —— <b>完整实装</b>：过门后回 <c>C1 05 42 00 00</c>。
    /// 这是原版在「会话无队伍」状态下送出的**完整帧**（<c>sub_1404E44F0</c> 的 <c>IsParty</c> 假支，
    /// 帧在 if 之外无条件发送），而本重写版无队伍生命周期 ⇒ <see cref="GameObjectPartyTable"/> 恒空
    /// ⇒ 该帧即**当前状态的忠实回帧**，非占位。</item>
    /// <item>其余 8 码 —— <b>仅帧层</b>（码常量 / 解析偏移 / 回帧构造器已在
    /// <see cref="TradePartyProtocol"/> 就位并一手取证）；业务分支依赖未建模会话字段
    /// （<c>+692</c> 队伍号 / <c>+1164</c> 状态位 / <c>+1208</c> 金额 / <c>+1212</c> 确认标志 等）
    /// ⇒ 过门后**解析帧并静默**，不发回帧。
    /// ⚠ 这与原版行为不同 —— 登记为**待接线**，既不伪造成功也不伪造拒绝。</item>
    /// </list>
    /// </summary>
    private void HandleTradePartyFamily(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte code = packet[CgCodeOffset];

        // 五重门（原版 sub_1404A8D10）—— 失败 = 静默 return，无回帧。
        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[TradeParty] session {session.Id}: code 0x{code:X2} rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type}, closeSign={session.ClosePendingSign}, closing={session.ClosingGuard})");
            return;
        }

        if (code == TradePartyProtocol.CgPartyRequest)
        {
            HandlePartyRequest(session, packet);
            return;
        }

        if (code == TradePartyProtocol.CgPartyRequestResult)
        {
            HandlePartyRequestResult(session, packet);
            return;
        }

        if (code == TradePartyProtocol.CgPartyDeleteMember)
        {
            HandlePartyDeleteMember(session, packet);
            return;
        }

        // ★ 2026-10-27 交易轮：交易 5 码由专用 handler 接管（此前只打帧层日志）。
        switch (code)
        {
            case TradePartyProtocol.CgTradeRequest:
                HandleTradeRequest(session, packet);
                return;
            case TradePartyProtocol.CgTradeResponse:
                HandleTradeResponse(session, packet);
                return;
            case TradePartyProtocol.CgTradeMoney:
                HandleTradeMoney(session, packet);
                return;
            case TradePartyProtocol.CgTradeOkButton:
                HandleTradeOkButton(session, packet);
                return;
            case TradePartyProtocol.CgTradeCancelButton:
                HandleTradeCancel(session, packet);
                return;
        }

        // 帧层：按一手取证偏移解析（见 TradePartyProtocol 的 CG 帧解析偏移节）。
        string parsed = DescribeTradePartyFrame(code, packet);
        _log.Warn(
            $"[TradeParty] session {session.Id}: code 0x{code:X2} 帧层已实装、业务分支未接线 ⇒ 不回帧" +
            $"（与原版不同，登记为待接线）; {parsed}");
    }

    /// <summary>
    /// 活动 / 奖励码族（4 码，地址簇 <c>0x14030A3E0..0x14030B1A0</c>）的处理 —— 2026-10-18 第四批。
    ///
    /// <para><b>本轮做到哪</b>：五重门 → 按码解析 → 静默。两个码的回帧常量已一手取到
    /// （<c>0x95</c> 的 <c>C1 08 4D ⟨sub⟩ ⟨u32⟩</c>、<c>0x4F</c> 的 <c>C1 14 4F 02 … code 5</c>），
    /// 但**触发条件依赖未建模状态**（<c>obj+5360</c> 遗物箱会话态完全没有模型）⇒
    /// 构造器就位、**运行时不发**。理由与好友族「890 号消息」、技能族「0x59 帧常量」同一条：
    /// **有常量、无发送链或无条件**，一律不伪造。</para>
    /// </summary>
    private void HandleEventRewardFamily(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte code = packet[CgCodeOffset];

        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[EventReward] session {session.Id}: code 0x{code:X2} rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type}, closeSign={session.ClosePendingSign}, closing={session.ClosingGuard})");
            return;
        }

        switch (code)
        {
            case EventRewardProtocol.CgGoldenArcher:
                byte sub = packet.Length > 3 ? packet[3] : (byte)0;
                _log.Info(
                    $"[EventReward] session {session.Id}: 0x95 GoldenArcher sub=0x{sub:X2} 帧长 {packet.Length} " +
                    "⇒ 回帧构造器就位（C1 08 4D ⟨sub⟩ ⟨u32⟩），触发条件（Rena 记录空间）未建模 ⇒ 不发");
                return;

            case EventRewardProtocol.CgLottoRegister:
                if (EventRewardProtocol.TryReadLottoSerial(packet, out int s1, out int s2, out int s3))
                {
                    _log.Info(
                        $"[EventReward] session {session.Id}: 0x9D 抽签登记 serial={s1}-{s2}-{s3} " +
                        "⇒ 原版只发 DEVS（sub_1404CA2E0），无客户端回帧；业务分支待接线");
                }
                else
                {
                    _log.Warn($"[EventReward] session {session.Id}: 0x9D 帧长 {packet.Length} < 18 ⇒ 解析失败，静默");
                }

                return;

            case EventRewardProtocol.CgGremoryCaseGet:
                _log.Info(
                    $"[EventReward] session {session.Id}: 0x4F GremoryCase 帧长 {packet.Length} " +
                    "⇒ 拒绝帧 C1 14 4F 02 ⟨code 5⟩ 已就位，但 obj+5360 会话态未建模 ⇒ 不发");
                return;

            default:
                _log.Info(
                    $"[EventReward] session {session.Id}: 0x97 EndEventChip（782B，原版无发送调用、无 a2 读）" +
                    "⇒ 过门即完成，与原版同形（纯吞）");
                return;
        }
    }

    /// <summary>
    /// 技能攻击 / 反外挂码族（7 码，地址簇 <c>0x140482D60..0x140484450</c>）的处理 —— 2026-10-18 第三批。
    ///
    /// <para><b>本轮做到哪</b>：五重门 → 按码解析 → 技能号归一化（原版 <c>sub_140464860</c>，
    /// 簇内 6/7 的脊柱）→ 静默。**不发任何帧**，理由见 <see cref="SkillAttackProtocol"/> 的实装边界：
    /// 7 码里唯一取到帧常量的是 <c>0x59</c>（<c>C1 06 14 01</c>），而它到底是"发出"还是
    /// "仅日志模板"未定案 ⇒ 不冒险发。</para>
    ///
    /// <para><b>为什么不是"没做"</b>：门序与归一化器是这族的**全部共享逻辑**，
    /// 一旦战斗管线落地，7 个 handler 只需各自接上业务分支；本方法就是那个共同入口。</para>
    ///
    /// <para>★ <b>接线轮订正（2026-10-24）</b>：<c>0x19</c> 已从 <c>default:</c> 析出为独立
    /// <c>case</c> → <see cref="HandleSkillAttack"/>（帧解析 + 实现体的目标域门/目标像/归一化前置 +
    /// <see cref="CombatPipeline"/> 释放门链调用；裁决只记账不改对外行为）。
    /// ★ <b>2026-10-30 的接线状态</b>：<c>0x19</c>/<c>0x1B</c>/<c>0x1E</c>/<c>0x4A</c> 四支都有独立 handler
    /// （<see cref="HandleSkillAttack"/> / <see cref="HandleSkillCancel"/> /
    /// <see cref="HandleDurationSkillAttack"/> / <see cref="HandleRageFighterSkillAttack"/>）；
    /// <c>0x59</c> 的子码族改在**判族之前**截（原生是内层 switch，见
    /// <see cref="HandleSkillActionReport"/>），其中 <c>/03</c> 已整支接上；<c>0xB0</c>（<c>sub_140484450</c>）仍走
    /// <c>default</c>，只登记过门；<c>0xD3</c>（<c>sub_140482D60</c>，反外挂/受击）同样还没接。</para>
    /// </summary>
    private void HandleSkillAttackFamily(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte code = packet[CgCodeOffset];

        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[SkillAttack] session {session.Id}: code 0x{code:X2} rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type}, closeSign={session.ClosePendingSign}, closing={session.ClosingGuard})");
            return;
        }

        switch (code)
        {
            case SkillAttackProtocol.CgSkillAttack:
                HandleSkillAttack(session, packet);
                return;

            case SkillAttackProtocol.CgSkillCancel:
                HandleSkillCancel(session, packet);
                return;

            case SkillAttackProtocol.CgRageFighterSkillAttack:
                HandleRageFighterSkillAttack(session, packet);
                return;

            // ★ 2026-10-30 G-06 接线：0x1E 此前连 case 都没有 ⇒ 走 default 的「未取证」口。
            case SkillAttackProtocol.CgDurationSkillAttack:
                HandleDurationSkillAttack(session, packet);
                return;

            case SkillAttackProtocol.CgUnknownB0:
                _log.Info(
                    $"[SkillAttack] session {session.Id}: 0xB0 未定名（原版调防复制 sub_1401AC690 + " +
                    $"sub_140226660/140228C50 两个未展开件）⇒ 帧层就位，语义待定性");
                return;

            default:
                _log.Info(
                    $"[SkillAttack] session {session.Id}: code 0x{code:X2}（wire 0x{SkillAttackProtocol.WireCode(code):X2}）" +
                    "过门 ⇒ 帧层就位、战斗分支未接线（伤害/命中/死亡帧仍由 CombatPipeline 的桩承担）");
                return;
        }
    }

    /// <summary>
    /// ★ <b>CG 0x19 —— 技能攻击（释放门链入口）</b>（实现体 <c>sub_140483370</c>，shard_017 全文 5791 B；
    /// 归属 = docs/技能攻击族_地址簇取证_2026-10-18.md:24，<b>不是</b>簇首 sub_140482D60 = 0xD3）。
    ///
    /// <para><b>本方法做三件事</b>：① 帧解析（两条交错大端 u16：目标 = <c>[3]&lt;&lt;8|[5]</c>、
    /// 技能 = <c>[4]&lt;&lt;8|[6]</c>，逐字照抄实现体的两条取字节表达式）；② 实现体在帧层上的
    /// 前置判（目标槽域门 <c>&lt; 0x6590</c> → 目标解析（同一趟 <c>+24==3</c> 门）→ 技能号归一化
    /// <c>sub_140464860</c>）；③ 调 <see cref="CombatPipeline.ValidateSkillUse"/>（12 道 CheckSkill*
    /// 释放门的聚合，等价于实现体里那串 <c>record+292/+296/+300/+304/+308/+344+4×Class</c> 与
    /// 收尾的 Lua 钩子 <c>BridgeFunction_OnValidateSkillUse</c>）。</para>
    ///
    /// <para>★★ <b>裁决不强制 ⇒ 对外行为逐字不变</b>：原版实现体的每一条拒绝支都是<b>裸 return</b>
    /// （不回帧、不打日志），过门后它也只是把参数交给攻击分派 <c>sub_1404653D0</c>（出框在那之后的
    /// 伤害引擎里，而伤害引擎在本重写版的入口是 Lua 侧 <c>SkillSpinStepExplosion</c> /
    /// <c>SkillMagicGladiatorExplosion</c>，由刻意留 null 的 <c>SkillRadio</c> 把关 ⇒ 仍不可达）。
    /// 本重写版同样两侧都不发帧，所以「判拒即返回」与「判过再继续」在 wire 层不可区分；
    /// 差异只有日志与计数器。⇒ 门链现在处于「<b>已接线、在跑、只记账</b>」状态：
    /// 门序 / 各门分账 / 拒绝原因都可观测，但<b>不会</b>误伤任何当前能成功的攻击
    /// （当前 0x19 在重写版本就什么都不做 —— 这正是「宽容方向」的落点）。</para>
    ///
    /// <para><b>★ 与实现体的既知差（登记，非静默）</b>：帧层前置三判未建模 ——
    /// <c>obj+130</c>（活物旗，恒未建模 ⇒ 不拦）、<c>obj+4660</c>（同类状态旗）、
    /// <c>sub_14034FC50</c>（决斗观战门，本仓只在 0x22 的 <see cref="ItemGetGuards"/> 面接了）；
    /// 门链内 <c>SkillRadio</c>/<c>SkillRecordField</c> 未接 ⇒ <b>Mana 门即停</b>
    /// （ValidateSkillUse 的第一道消耗门要 record+264，原始 2584B 记录未落库 ⇒ 恒 -1 恒拒）。
    /// 坐标取的是<b>对象表</b>的 X/Y（+352/+354），不是帧字段 —— 与实现体同形。</para>
    /// </summary>
    /// <summary>
    /// ★ G-06 接线：<c>0x1E</c> 持续技能攻击 —— 一手 <c>sub_140483860</c>（165 行）。
    /// <para><b>接到哪一步</b>：帧解析（技能号 = <c>[7]&lt;&lt;8 | [12]</c>）+ 原生<b>前缀门序全部六条</b>
    /// 都按伪码原序原条件实装；门后第一件要「每对象持续技能数组 <c>obj+1000 + 32×n</c>」或
    /// 「大师技能记录项」，两者本仓都<strong>没有写者</strong> ⇒ 只计数不裁决
    /// （<see cref="SkillAttackProtocol.SkillEffectStalledOnModel"/>）。这与 0x1B 的处理口径一致，
    /// <b>不</b>是把入口当成功能结案。</para>
    /// <para>原生门序逐条（每条形如 <c>… ⇒ return</c>，两侧都不回帧）：</para>
    /// <code>
    /// L18/20  index &lt; 0 ‖ index &gt;= 26000                          ⇒ 拒
    /// L22-24  obj+24 != 3（非玩家）‖ (obj+128==1 &amp;&amp; (obj+30 &gt; 0 ‖ obj+3432)) ⇒ 拒
    /// L25     obj+4660 != 0                                            ⇒ 拒
    /// L26-38  站在 (cell &amp; 1) != 0 的格上                             ⇒ 拒（&amp;1 的已证语义 = 安全区）
    /// L39-40  sub_14034FC50(决斗观战) ‖ (obj+560 &amp;&amp; !dword_1444D44E0) ⇒ 拒
    /// L41     skill = pkt[7]&lt;&lt;8 | pkt[12]
    /// L42-47  obj+128 != 1 ⇒ 查 obj+1000 + 32*skill，其 +12(u16) == 0xFFFF ⇒ 拒
    /// L48-52  obj+128 == 1 ⇒ sub_140464860 取记录项，取不到 ⇒ 拒
    /// </code>
    /// <para>⚠ <c>dword_1444D44E0</c> 的生产者未取证 ⇒ 按「未置位 = 0」处理，于是第 5 条退化成
    /// 「观战者 或 在传送中 ⇒ 拒」。<b>这个假设让门更严（fail-closed）</b>，不会放过原生会拒的请求；
    /// 若那个全局其实是 1，本仓就会多拒 —— 差额登记在此，不当已证。</para>
    /// </summary>
    /// <summary>
    /// ★ <b>CG 0x1B —— 技能取消</b>（实现体 <c>sub_140483C60</c>，32 行；底稿
    /// <c>build/gs-gap-20261030/0x140483C60.txt</c>）。
    /// <para><b>实现体只做两件事</b>：① 五条前缀门（<c>index ≤ 0x658F</c> · <c>obj+24==3</c> ·
    /// <c>obj+128 ∈ {1,6}</c> · <c>*(char*)(obj+30) ≤ 0</c> · <c>!obj+3432</c>，与本族另三支同形）；
    /// ② 算出 <b>Effect 表行号</b>（<c>rec+288</c>，越界/自号错 ⇒ 0xFFFFFFFF）交给
    /// <c>sub_140353530(obj, _, index)</c> 摘除。</para>
    /// <para>★ 2026-10-30 第五刀：字段语义**再订正** —— <c>rec+288</c> 是 <b>Effect Index</b> 不是时长
    /// （<c>sub_140352EE0</c> 的第 4 参、域 <c>≤ 0x1F3</c>；<c>sub_140353530</c> 第一门也是 <c>&gt; 0x1F3 ⇒ 0</c>）。
    /// 本仓 <see cref="GameObject"/> 的 <c>obj+1968</c> 反查表 / <c>obj+1960</c> 56×40B 槽就是这两张表
    /// ⇒ <see cref="GameObject.TryRemoveEffect"/> 逐条复刻摘除体，本 handler 现在**真的摘效果**。
    /// 781 行 per-class Buff 帧（<c>sub_140354C90</c> / <c>sub_140357200</c>）仍未建模 ⇒ 只摘不发明。</para>
    /// <para>⚠ 与旧实现的三处差（第三刀订正、第五刀保留）：① 不做 <c>sub_140464860</c> 归一化；
    /// ② 哨兵判的是 <b>记录 +0 的自号字段</b>（不是 +288）；③ 读记录走真实读取器（不再恒 0）。</para>
    /// </summary>
    private void HandleSkillCancel(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!SkillAttackProtocol.TryParseSkillCancel(packet, out int rawIndex))
        {
            SkillAttackProtocol.SkillAttackParseFailures++;
            _log.Warn(
                $"[SkillAttack] session {session.Id}: 0x1B 帧长 {packet.Length} < 5 ⇒ 取不到 [3]/[4] 的技能号" +
                " ⇒ 静默（原版无长度门，这里越界即不猜）");
            return;
        }

        SkillAttackProtocol.CancelFramesParsed++;

        if ((uint)session.Id >= SkillAttackProtocol.SkillAttackTargetBound)
        {
            RejectCancel(session, $"槽号 {session.Id} 越出 [0,0x{SkillAttackProtocol.SkillAttackTargetBound:X})");
            return;
        }

        GameObject? caster = ResolveUserObject(session);
        if (caster is null)
        {
            RejectCancel(session, "施法者对象不可解析（原生 obj+24 != 3 同形）");
            return;
        }

        int type = GetGoInt(caster, "Type");
        if (type is not (1 or 6) || GetGoInt(caster, "CloseCount") > 0
            || GetGoInt(caster, "MapServerMoveQuit") != 0)
        {
            RejectCancel(session,
                $"obj+128 Type={type} 不是 1 或 6，或 +30 关闭中，或 +3432 换服中");
            return;
        }

        // L13-24：skill = p[4] | (p[3] << 8)；越界或记录 +0 > 0xBB7 ⇒ 0xFFFFFFFF，否则 +288 原值（= Effect Index）。
        uint effectIndex = SkillAttackProtocol.ResolveCancelEffectIndex(rawIndex, CombatPipeline.SkillRecordField);
        if (effectIndex == SkillAttackProtocol.EffectIndexSentinel)
        {
            SkillAttackProtocol.CancelSentinelEffectIndexes++;
        }

        SkillAttackProtocol.CancelEffectLegReached++;
        bool removed = effectIndex != SkillAttackProtocol.EffectIndexSentinel
            && caster.TryRemoveEffect(unchecked((int)effectIndex));
        if (removed)
        {
            SkillAttackProtocol.CancelEffectsRemoved++;
            // sub_140354C90 / sub_140357200 的 781 行 per-class Buff 帧未建模 ⇒ 只摘不发明（差额记账）。
            SkillAttackProtocol.CancelEffectFramesSkipped++;
        }
        else
        {
            SkillAttackProtocol.CancelEffectNotPresent++;
        }

        _log.Info(
            $"[SkillAttack] session {session.Id}: 0x1B 技能取消 raw={rawIndex}" +
            $"（[3]<<8 | [4]，未归一化）effectIndex=0x{effectIndex:X8} ⇒ " +
            (removed
                ? "按 sub_140353530 摘除成功（+35=1、清槽、反查表清 0xFF）；781 行 per-class Buff 帧未建模 ⇒ 不发帧"
                : "摘除未命中（Index 越界/表内无此项）⇒ 原生同形 return 0，静默"));
    }

    private void RejectCancel(ClientSession session, string why)
    {
        SkillAttackProtocol.CancelGateRejected++;
        _log.Info($"[SkillAttack] session {session.Id}: 0x1B 被原生前缀门拒 ⇒ {why} ⇒ 静默（实现体每条拒绝支都是裸 return）");
    }

    private void HandleDurationSkillAttack(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!SkillAttackProtocol.TryParseDurationSkillAttack(packet, out int rawSkill))
        {
            SkillAttackProtocol.SkillAttackParseFailures++;
            _log.Warn(
                $"[SkillAttack] session {session.Id}: 0x1E 帧长 {packet.Length} < "
                + $"{SkillAttackProtocol.DurationSkillAttackMinFrameLength} ⇒ 取不到 [7]/[12] 的拆分技能号"
                + " ⇒ 静默（原版无长度门，这里越界即不猜）");
            return;
        }

        SkillAttackProtocol.DurationFramesParsed++;
        int index = session.Id;
        if (index < 0 || index >= 26000)
        {
            RejectDuration(session, $"槽号 {index} 越出 [0,26000)");
            return;
        }

        GameObject? caster = ResolveUserObject(session);
        if (caster is null)
        {
            RejectDuration(session, "施法者对象不可解析（原生 obj+24 != 3 同形）");
            return;
        }

        int mode = GetGoInt(caster, "Type");                 // obj+128
        if (mode == 1 && (GetGoInt(caster, "CloseCount") > 0 || GetGoInt(caster, "MapServerMoveQuit") != 0))
        {
            RejectDuration(session, "mode==1 且 关闭中/正在换服（obj+30/obj+3432）");
            return;
        }

        if (GetGoInt(caster, "TeleportCarriageStatus") != 0)   // obj+4660
        {
            RejectDuration(session, "obj+4660 传送马车状态非 0");
            return;
        }

        int map = GetGoInt(caster, "Map");
        if (MapCollisionTables.IsSafeZone(map, GetGoInt(caster, "X"), GetGoInt(caster, "Y")))
        {
            RejectDuration(session, $"站在安全区格 {map}:{GetGoInt(caster, "X")},{GetGoInt(caster, "Y")}（cell & 1）");
            return;
        }

        if (session.IsDuelSpectator || GetGoInt(caster, "Teleport") != 0)
        {
            RejectDuration(session, session.IsDuelSpectator ? "决斗观战者（sub_14034FC50）" : "obj+560 传送中");
            return;
        }

        if (mode != 1)
        {
            // 原生这一支是**按技能号直接当槽下标**取 obj+1000 + 32×skill，只看该处 +12 是不是 0xFFFF
            // （一手 sub_140483860 L61..65）。本仓建的是 AddSkill 的「82 槽找空位」侧（sub_1404644B0:96..101），
            // 两者对同一指针的**下标口径不同**；且 obj+128 != 1 的对象其 obj+1000 数组的**分配长度未取证**
            // （skill 可达 0xBB7，远超 82）⇒ 不猜，继续只登记。
            SkillAttackProtocol.SkillEffectStalledOnModel++;
            SkillAttackProtocol.DurationStalledOnModel++;
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x1E 六道门全过，raw 技能号={rawSkill} ⇒ "
                + $"原生 obj+128 != 1 这一支按技能号当槽下标查 obj+{SkillAttackProtocol.DurationSkillArrayOffset} + "
                + $"{SkillAttackProtocol.DurationSkillRecordStride}×skill 的 +{SkillAttackProtocol.DurationSkillValidField} 空槽哨兵；"
                + "本仓技能表是 AddSkill 的 82 槽侧，该支下标口径 + 数组长度未取证 ⇒ 不裁决（SkillEffectStalledOnModel 记账）");
            return;
        }

        if (!SkillAttackProtocol.TryNormalizeSkillIndex(rawSkill, out int skillIndex))
        {
            RejectDuration(session, $"技能号归一化返 0（raw={rawSkill} 越出 [0,{SkillAttackProtocol.SkillIndexLimit})）");
            return;
        }

        // ★ 第八轮：原生的「会不会这一招」从此由**每对象技能表**裁决（obj+1000 的 82 槽侧）。
        //   一手 sub_140483860 L67：v13 = sub_140464860(n40, obj, n40)，此后整条后续都包在 if (v13) 里
        //   ⇒ 查不到记录项 = 原生裸 return（静默，不是错误、没有回帧）。
        ObjectSkillList? skills = session.Skills;
        if (skills is null || !skills.TryGetLevel(skillIndex, out _))
        {
            SkillAttackProtocol.DurationSkillUnknown++;
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x1E raw={rawSkill} normalized={skillIndex} ⇒ "
                + $"obj+1000 技能表（{skills?.UsedSlots.ToString() ?? "未装载"} 槽）查不到该记录项 ⇒ "
                + "按 sub_140483860 的非空支落空静默（无回帧）");
            return;
        }

        SkillAttackProtocol.DurationSkillKnown++;
        SkillAttackProtocol.SkillEffectStalledOnModel++;
        SkillAttackProtocol.DurationStalledOnModel++;
        _log.Info(
            $"[SkillAttack] session {session.Id}: 0x1E 六道门全过，raw={rawSkill} normalized={skillIndex} ⇒ "
            + $"技能表命中（obj+1000 共 {skills.UsedSlots} 槽）"
            + "；原生此后要 Lua BridgeFunction_OnValidateSkillUse + sub_140463800 资格判定 + "
            + "sub_14041FB30 广播帧（三格均未建模 ⇒ 与 0x1B 同一登记口径）");
    }

    private void RejectDuration(ClientSession session, string why)
    {
        SkillAttackProtocol.DurationGateRejected++;
        _log.Info($"[SkillAttack] session {session.Id}: 0x1E 被原生前缀门拒 ⇒ {why} ⇒ 静默（原版每条拒绝支都是裸 return）");
    }

    /// <summary>
    /// ★ G-06 接线：<c>0x4A</c> 狂战士技能攻击 —— 一手 <c>sub_140483CF0</c>（110 行）。
    /// 旧状态是「只打一条『业务分支待接线』的日志」，连技能号都没解出来。
    /// <para>原生门序（与 0x1E <b>不同</b>，别当成同一段抄）：</para>
    /// <code>
    /// L17     index &lt;= 0x658F                                        否则整个不做事
    /// L19     obj+24 == 3                                              非玩家 ⇒ 拒
    /// L21     obj+128 != 1 ‖ (obj+30 &lt;= 0 &amp;&amp; !obj+3432)              否则拒
    /// L24     obj+130 != 0（Live）                                     死了 ⇒ 拒
    /// L25     !obj+560 &amp;&amp; !obj+4660                                    传送中 / 马车中 ⇒ 拒
    /// L27     skill = pkt[4]&lt;&lt;8 | pkt[6] → sub_140464860 取记录项；取不到 ⇒ 拒
    /// L34-35  obj+1074 = rec+10（u16）；mode==1 还要过 obj+3768 那条链才写 obj+1020 = rec+12
    /// </code>
    /// <para>⇒ 六条门全接 + <b>L27 的技能表查找已数据驱动</b>（第八轮 <see cref="ObjectSkillList"/>）。
    /// <b>第九轮</b>：L34 的 <c>obj+1074 = rec+10</c> 已接 —— 族归并号由
    /// <c>sub_1403B39C0</c> 的 MasterSkillTree 职业块 dword #29（= <c>RelatedSkill</c>，块内偏移
    /// <c>408 + 136·class + 116</c>）→ <c>sub_14028B6F0(…, 255)</c> 的 EnhanceSkillTree <c>+196</c>
    /// → 兜底自号 三级解析，见 <see cref="ObjectSkillList.ResolveFamilyGroup"/>。
    /// L35 的 <c>obj+1020 = rec+12</c> 与 <c>obj+1028 = 0</c> <b>分两档</b>：
    /// <c>obj+128 != 1</c> 时原生 <c>v7 != 1</c> 直接短路 ⇒ 已写；<c>obj+128 == 1</c> 时要
    /// <c>*(obj+3768)</c> 非空且 <c>sub_1402BC810</c>（对象动画时钟 <c>+1200/1204/1216/6728</c>）
    /// 与整条 <c>sub_1402BBC70</c>（11,783 B 多支）都过 —— 本仓只还原了其中的 BasicDelay 一支，
    /// <b>不拿单支冒充整链</b> ⇒ 那一档只计数（<c>RageFighterAntiHackChainMissing</c>）。</para>
    /// </summary>
    private void HandleRageFighterSkillAttack(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (session.Id > 25999)
        {
            _log.Info($"[SkillAttack] session {session.Id}: 0x4A 槽号越界 ⇒ 静默（原版 index<=0x658F 才做事）");
            return;
        }

        if (!SkillAttackProtocol.TryParseRageFighterSkillAttack(packet, out int rawSkill))
        {
            SkillAttackProtocol.SkillAttackParseFailures++;
            _log.Warn(
                $"[SkillAttack] session {session.Id}: 0x4A 帧长 {packet.Length} < "
                + $"{SkillAttackProtocol.RageFighterMinFrameLength} ⇒ 取不到 [4]/[6] 的拆分技能号 ⇒ 静默");
            return;
        }

        SkillAttackProtocol.RageFighterFramesParsed++;

        GameObject? caster = ResolveUserObject(session);
        if (caster is null)
        {
            RejectRage(session, "施法者对象不可解析（obj+24 != 3 同形）");
            return;
        }

        int mode = GetGoInt(caster, "Type");
        if (mode == 1 && (GetGoInt(caster, "CloseCount") > 0 || GetGoInt(caster, "MapServerMoveQuit") != 0))
        {
            RejectRage(session, "mode==1 且 关闭中/换服中（obj+30/obj+3432）");
            return;
        }

        if (GetGoInt(caster, "Live") == 0)
        {
            RejectRage(session, "obj+130 Live==0（已倒）");
            return;
        }

        if (GetGoInt(caster, "Teleport") != 0 || GetGoInt(caster, "TeleportCarriageStatus") != 0)
        {
            RejectRage(session, "传送中 / 马车中（obj+560 / obj+4660）");
            return;
        }

        if (!SkillAttackProtocol.TryNormalizeSkillIndex(rawSkill, out int skillIndex))
        {
            RejectRage(session, $"技能号归一化返 0（raw={rawSkill} 越出 [0,{SkillAttackProtocol.SkillIndexLimit})）");
            return;
        }

        // ★ 第八轮：原生 L27 的 sub_140464860 取记录项 ⇒ 整条后续包在 if (v8) 里；取不到就是裸 return。
        if (session.Skills is not { } rageSkills || !rageSkills.TryGetLevel(skillIndex, out _))
        {
            RejectRage(session,
                $"obj+1000 技能表（{(session.Skills?.UsedSlots.ToString() ?? "未装载")} 槽）查不到 {skillIndex} ⇒ "
                + "sub_140483CF0 的非空支落空");
            return;
        }

        // ★ 第九轮：原生 L34 `*(_WORD*)(obj+1074) = *(_WORD*)(rec+10)` 是**无条件**写（就在 if (v8) 的第一行），
        //   族归并号本轮已有权威来源 ⇒ 真的写；L35 那两格（obj+1020 = rec+12、obj+1028 = 0）
        //   只在 `v7 != 1`（obj+128 不是 1）时短路可达，否则要过 obj+3768 那条 AntiHack 链。
        int rageGroup = rageSkills.GroupOf(skillIndex);
        caster.TrySet("RageFighterSkill", rageGroup);
        SkillAttackProtocol.RageFighterSkillWritten++;

        bool chainShortCircuited = mode != 1;
        if (chainShortCircuited)
        {
            caster.TrySet("RageFighterSkillIndex", skillIndex);
            caster.TrySet("RageFighterSkillCount", 0);
            SkillAttackProtocol.RageFighterCastSlotWritten++;
        }
        else
        {
            // mode == 1 ⇒ 原生要 *(obj+3768) 非空且 sub_1402BC810（按对象动画时钟 +1200/1204/1216/6728 判帧）
            // 与整条 sub_1402BBC70（11,783 B 多支）都过；本仓只还原了其中的 BasicDelay 一支 ⇒ 不拿部分模型冒充整链。
            SkillAttackProtocol.RageFighterAntiHackChainMissing++;
        }

        SkillAttackProtocol.SkillEffectStalledOnModel++;
        SkillAttackProtocol.RageFighterStalledOnModel++;
        _log.Info(
            $"[SkillAttack] session {session.Id}: 0x4A 六道门全过，raw={rawSkill} normalized={skillIndex} ⇒ "
            + $"技能表命中（obj+1000 共 {rageSkills.UsedSlots} 槽），按原生 L34 写 obj+1074 = rec+10 = {rageGroup}"
            + (chainShortCircuited
                ? $"；obj+128 = {mode} != 1 ⇒ L35 短路可达 ⇒ 写 obj+1020 = {skillIndex}、obj+1028 = 0"
                : "；obj+128 == 1 ⇒ obj+1020/1028 要过 obj+3768 那条链（sub_1402BC810 动画时钟 + 整条 sub_1402BBC70 "
                  + "未建模，本仓只有 BasicDelay 一支 ⇒ 不冒充整链）⇒ 不写")
            + "；再往后（263 族支、50 槽位环、sub_14041FB30 广播帧）仍未建模 ⇒ 计数登记");
    }

    private void RejectRage(ClientSession session, string why)
    {
        SkillAttackProtocol.RageFighterGateRejected++;
        _log.Info($"[SkillAttack] session {session.Id}: 0x4A 被原生前缀门拒 ⇒ {why} ⇒ 静默（原版每条拒绝支都是裸 return）");
    }

    private void HandleSkillAttack(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!SkillAttackProtocol.TryParseSkillAttack(
                packet, out int rawSkill, out int targetIndex))
        {
            SkillAttackProtocol.SkillAttackParseFailures++;
            _log.Warn(
                $"[SkillAttack] session {session.Id}: 0x19 帧长 {packet.Length} < " +
                $"{SkillAttackProtocol.SkillAttackMinFrameLength} ⇒ 解析失败，静默（原版无长度门，此处防御性拒 + 计数）");
            return;
        }

        SkillAttackProtocol.SkillAttackFramesParsed++;

        // 目标槽域门（一手：`(unsigned int)n0x6590 >= 0x6590 ⇒ return`）。
        if ((uint)targetIndex >= SkillAttackProtocol.SkillAttackTargetBound)
        {
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 目标槽 {targetIndex} 越出 [0,0x{SkillAttackProtocol.SkillAttackTargetBound:X})" +
                "⇒ 静默（原版同形）");
            return;
        }

        // 施法者像（原版 obj+24==3 五重门已由上方 CanActInGame 承担 ⇒ 此处只取对象）。
        GameObject? caster = ResolveUserObject(session);
        if (caster is null)
        {
            _log.Warn($"[SkillAttack] session {session.Id}: 0x19 施法者对象不可解析 ⇒ 静默（原版 obj+24!=3 同形）");
            return;
        }

        // 目标像（原版对目标做同一趟 +24==3 门：`*(_DWORD*)(v9+24) != 3 ⇒ return`）。
        GameObject? target = _objectTable?.GetUser(targetIndex);
        if (target is null)
        {
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 目标 {targetIndex} 无像（不在界/已析）" +
                "⇒ 静默（原版同形，不回帧）");
            return;
        }

        // 技能号归一化 = sub_140464860 的前三条（58→40 · 395→392 · ≥3000 无效 ⇒ 原版 return）。
        if (!SkillAttackProtocol.TryNormalizeSkillIndex(rawSkill, out int skillIndex))
        {
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 raw={rawSkill} 技能号越出 [0,0x{SkillAttackProtocol.SkillIndexLimit:X})" +
                "⇒ 归一化器返 0，静默（原版 sub_140464860 同形）");
            return;
        }

        // BasicDelay 调用在释放门链通过后，见下方 sub_140483370 的原生门序。
        // ★ 释放门链（CheckSkill* 12 门聚合；entryType 实参口径 = 弱证据，见下）。
        bool gatePassed;
        try
        {
            gatePassed = CombatPipeline.ValidateSkillUse(
                caster,
                skillIndex,
                targetIndex,
                // entryType：实现体在 0x19 本体**不调** TargetFilter（sub_140463AD0 在爆炸引擎的
                // 视口环里才登场），此处按「1 = 用户侧」登记（CS-战斗门链 §三 锚点①同款口径）。
                entryType: 1,
                GetGoInt(caster, "X"),
                GetGoInt(caster, "Y"),
                GetGoInt(target, "X"),
                GetGoInt(target, "Y"),
                Environment.TickCount64);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 门链是观测面 ⇒ 任何求值异常一律退回接线前的「过门即静默」形态，绝不因它炸会话线程。
            SkillAttackProtocol.SkillAttackGateFaults++;
            _log.Warn(
                $"[SkillAttack] session {session.Id}: 0x19 释放门链求值异常" +
                $"（{exception.GetType().Name}: {exception.Message}）⇒ 按宽容放行，行为与接线前一致");
            return;
        }

        if (!gatePassed)
        {
            SkillAttackProtocol.SkillAttackGateRejected++;
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 skill={rawSkill}→{skillIndex} target={targetIndex}" +
                $" 被释放门链拒绝（ManaGateRejects={CombatPipeline.ManaGateRejects} 等分账见 CombatPipeline 计数器）" +
                "⇒ 静默（原版同形，不回帧；★ 该裁决不强制：两侧本就不发帧）");
            return;
        }

        // ★ 释放门链收尾 = 原生 sub_140483370 内按名派发的 BridgeFunction_OnValidateSkillUse
        //   （该全局名在实现体字符串表内，gs_kw 命中 140483370）。脚本布尔语义：
        //   false/0 ⇒ 否决（ScriptCore.lua:161-172），LuaBridgeHost 已把它归一成 1。
        //   原版每条拒绝支都是裸 return（两侧都不发帧）⇒ 此处同样静默 + 计数。
        if (DispatchLuaHook(LuaHook.ValidateSkillUse, session.Id, skillIndex, targetIndex) != 0)
        {
            SkillAttackProtocol.SkillAttackLuaVetoes++;
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 skill={rawSkill}→{skillIndex} target={targetIndex} " +
                "被 Lua OnValidateSkillUse 否决 ⇒ 静默（原版同形，不回帧）");
            return;
        }

        // 原生 sub_140483370 在释放门/Lua 通过后调用 CheckAllowSendSkill，skillType=1。
        // tDel 来源：sub_14048F5F0 将收包队列等待纳秒 / 1,000,000，经 sub_1404162C0 透传。
        // 本仓 FrameReceived 同步分发、无该队列，故 tDelMs=0；不是技能 CD 或阈值开关。
        // BasicDelay 阈值来自 Common.dat 的职业项（对象 +180 Class），缺省 100ms；日志开关不关门。
        if (!_antiHack.CheckAllowSendSkill(session, skillIndex, skillType: 1, tDelMs: 0))
        {
            _log.Info(
                $"[AntiHack] session {session.Id}: 0x19 技能 {skillIndex} 触发技能 CD 门 ⇒ 静默（原版 CheckAllowSendSkill 命中即拒）");
            // ★ 2026-11-03：判定拒绝 ⇒ 处置出口（四键缺省全 0 ⇒ 行为不变）。CheckAllowSendSkill 自身
            //   不持会话处置职责（它是纯判决 + 计时），处置统一在调用点，故这里补一次。
            _antiHack.AnnounceCheater(session, $"0x19 技能 CD 门命中 skill={skillIndex}");
            return;
        }

        SkillAttackProtocol.SkillAttackGatePassed++;

        // 原版 sub_140465C00 在施法入口写 +5032（目标槽）/ +5040（技能号），0x10 跳跃支据此
        // 跑 CheckJuper。本仓无技能结束清态链 ⇒ 只对跳类白名单落态，成功后由 0x10 清除。
        if (AntiHackManager.IsJumperSkill(skillIndex))
        {
            caster.TrySet("SkillTargetIndex", targetIndex);
            caster.TrySet("TemporalSkillIndex", skillIndex);
        }

        // ★ 2026-10-30 支持型分支：CSkill +10 是技能索引（不是 2584B Skill.xml 记录字段）。
        //   sub_140465C00 的签名含 CSkill* a4，manifest L118 将 *(WORD*)(a4+10) 定为技能索引；
        //   按这个索引查有 Lua 公式的原生分支，再只落观测记录，不进伤害支。
        //   Heal(26) 在原生走 C 侧 sub_140469FC0，未加入 Lua 支持表。
        //   应用侧（effect 引擎）未接 ⇒ 记录只供观测，见 SupportSkillBuff 的边界说明。
        if (SkillDamageCalcHost.SupportEffectDispatch.TryGetValue(skillIndex, out string? supportName))
        {
            SupportSkillBuffs.Recognized++;
            if (_luaInterp is not null && SkillDamageCalcHost.TryComputeSupport(
                    _luaInterp, supportName, caster.Index, target.Index, skillIndex, 0, out double[] support)
                && support.Length >= 1)
            {
                session.ActiveSupportBuff = new SupportSkillBuff
                {
                    SkillIndex = skillIndex,
                    LuaName = supportName,
                    Value1 = support[0],
                    Value2 = support.Length > 1 ? support[1] : 0,
                    Count = support.Length > 2 ? support[2] : 0,
                    AppliedAtMs = Environment.TickCount64,
                };
                SupportSkillBuffs.Applied++;
                DeductSkillCost(caster, skillIndex);
                ApplySupportEffect(caster, target, skillIndex, support);
                _log.Info(
                    $"[Support] session {session.Id}: 技能索引 {skillIndex} → {supportName} ⇒ " +
                    $"v1={support[0]:F3} v2={(support.Length > 1 ? support[1] : 0):F3} " +
                    $"count={(support.Length > 2 ? support[2] : 0):F3} ⇒ " +
                    $"effect 应用={SupportSkillBuffs.EffectApplied}/跳过非自施法={SupportSkillBuffs.EffectApplySkippedNonSelf}" +
                    $"/缺 Index={SupportSkillBuffs.EffectApplySkippedNoIndex}/失败={SupportSkillBuffs.EffectApplyFailed}");
            }
            else
            {
                SupportSkillBuffs.ComputeFailed++;
                _log.Warn(
                    $"[Support] session {session.Id}: 技能索引 {skillIndex} → {supportName} 但公式算不出来 ⇒ " +
                    "fail-closed（不落到伤害支，并计数）");
            }

            return;
        }

        ExecuteSkillAttack(session, caster, target, skillIndex);
    }

    /// <summary>
    /// ★ 支持型 effect 的应用腿（一手 <c>sub_140469CC0</c> + <c>sub_1404854C0</c>）：
    /// 只对<b>自施法</b>落地（非自施法的门链要 <c>+704</c> 公会信息指针 / <c>+732</c> 归属对象 / 决斗链，
    /// 本仓无承载 ⇒ 计数跳过）。Index = 技能记录 <c>+288</c>；<c>count/v1/v2</c> 依次取 Lua
    /// 第 3/1/2 个返回值 —— <c>sub_1404854C0</c> 把 return[0]/[1]/[2] 分别写进 <c>a4[2]/a4[1]/a4[0]</c>
    /// （即 <c>v26/v25/v24</c>），而 <c>sub_140352EE0</c> 的形参序是 <c>(count=v24, v1=v26, v2=v25…)</c>。
    /// buffSend = 255，attacker = 目标槽号（原生 <c>*(u32*)v9</c>）。
    /// </summary>
    private void ApplySupportEffect(GameObject caster, GameObject target, int skillIndex, double[] support)
    {
        if (target.Index != caster.Index)
        {
            SupportSkillBuffs.EffectApplySkippedNonSelf++;
            return;
        }

        int effectIndex = CombatPipeline.SkillRecordField?.Invoke(
            skillIndex, SkillAttackProtocol.SkillRecordEffectIndexOffset) ?? -1;
        if ((uint)effectIndex > 0x1F3)
        {
            SupportSkillBuffs.EffectApplySkippedNoIndex++;
            return;
        }

        if (caster.TryAddEffect(
                type: 0,
                index: effectIndex,
                count: (int)(support.Length > 2 ? support[2] : 0),
                v1: (int)support[0],
                v2: (int)(support.Length > 1 ? support[1] : 0),
                v3: 0, v4: 0, v5: 0, v6: 0,
                buffSendValue: 255,
                attackerIndex: target.Index))
        {
            SupportSkillBuffs.EffectApplied++;
        }
        else
        {
            SupportSkillBuffs.EffectApplyFailed++;
        }
    }

    /// <summary>
    /// 好友系统码族（11 码，地址簇 <c>0x14020C520..0x14020DAA0</c>）的处理 —— 2026-10-18 第二批。
    ///
    /// <para><b>为什么这 11 码能一次做完</b>：原版形态完全一致 —— 五重门 →
    /// <c>sub_1404DEDA0</c>（好友系统可用性门）→ 在栈上拼一帧 → <c>sub_14020B700</c> 封装成
    /// <c>… E1 ⟨子码⟩ …</c> 隧道帧发给 EXDataServer。**GS 侧没有任何业务分支**。</para>
    ///
    /// <para><b>本方法做的事</b>：门 → 按码组 inner 帧（<see cref="FriendProtocol"/>）→
    /// 插 <c>0xE1</c> → 发给 EXDataServer 上游。**逐字节忠实**，因为组帧所需的一切
    /// （会话槽 / 自己角色名 / 客户端帧里的名字与参数）我们都有。</para>
    ///
    /// <para><b>不做的三件事（登记待接线，不伪造）</b>：</para>
    /// <list type="number">
    /// <item>「好友系统不可用」提示支：原版 <c>sub_1404DEDA0</c> 为假时走
    /// <c>sub_1403BBE00(…,890)</c> + <c>sub_1403EB490</c>。890 号消息的帧字节未取证 ⇒ 本实现静默 + 日志。</item>
    /// <item>0xC1 的「目标是 NPC」专用拒绝支仍待接线，不因新增NPC实体自动完成。</item>
    /// <item>EXDS→GS 由 <see cref="OnEXDataServerFrame"/> 处理已证通知/结果；
    /// 2026-10-24 起邮件结果（D460 → C1 08 41 + result==1 扣 1000）与名册/邮件四回帧均已接线
    /// （<see cref="FriendReplyProtocol"/>）。</item>
    /// </list>
    /// </summary>
    private void HandleFriendFamily(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte code = packet[CgCodeOffset];

        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[Friend] session {session.Id}: code 0x{code:X2} rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type}, closeSign={session.ClosePendingSign}, closing={session.ClosingGuard})");
            return;
        }

        ushort slot = (ushort)session.Id;
        string selfName = session.CharacterName ?? string.Empty;

        byte[]? inner = code switch
        {
            // 0xC0：尾部那个字节是原版的全局开关 dword_1444D4260 低字节（本重写版无对应开关 ⇒ 0）。
            FriendProtocol.CgFriendList => FriendProtocol.BuildFriendList(slot, selfName, 0),

            // 0xC4：状态更新，把客户端 [3] 回显进 inner[16]；不是删除好友。
            FriendProtocol.CgFriendStateRequest => FriendProtocol.BuildFriendState(
                slot, selfName, packet.Length > 3 ? packet[3] : (byte)0),

            // 0xC1 / 0xC2：加好友请求 / 等待邀请应答 —— 目标名在客户端 [4..13]。
            FriendProtocol.CgFriendAddRequest => FriendProtocol.BuildFriendAddRequest(
                slot, selfName, FriendProtocol.ReadName(packet, 4)),

            FriendProtocol.CgFriendWaitAnswer => FriendProtocol.BuildFriendWaitAnswer(
                slot, selfName, packet.Length > 3 ? packet[3] : (byte)0,
                FriendProtocol.ReadName(packet, 4)),

            // 0xC3 删除 / 0xCA 建聊天房 / 0xCB 聊天邀请：名字起点在客户端 [3]。
            FriendProtocol.CgFriendDelete => FriendProtocol.BuildFriendDelete(
                slot, selfName, FriendProtocol.ReadName(packet, 3)),

            // 0xCA 建房 / 0xCB 邀请：本栈扩展帧的帧尾带玩家 IP 槽，EXDS 据此在 A0/A1 前对
            // ChatServer 发 0x50 准入授权（29 号 P0-1 生产链；对端不在线时槽写全 0，EXDS 跳过）。
            // ★ EX-04 风险 5：在线端点的 IP 取不到时**拒绝并显式报错**，不静默回落原生 26B/32B ——
            // 回落就意味着发不出 0x50，玩家会「连上即断」而 GS/EXDS 全程不报错。
            FriendProtocol.CgChatRoomCreate => BuildChatRoomCreateOrNull(session, packet, slot, selfName),
            FriendProtocol.CgChatInvite => BuildChatInviteOrNull(session, packet, slot, selfName),

            // 0xC9：无客户端载荷。
            FriendProtocol.CgFriendMailList => FriendProtocol.BuildMailList(slot, selfName),

            // 0xC7 / 0xC8：邮件索引 u16 在客户端 [4..5]。
            FriendProtocol.CgFriendMailRead => FriendProtocol.BuildMailRead(
                slot, selfName, packet.Length >= 6 ? BinaryPrimitives.ReadUInt16LittleEndian(packet[4..6]) : (ushort)0),

            FriendProtocol.CgFriendMailErase => FriendProtocol.BuildMailErase(
                slot, selfName, packet.Length >= 6 ? BinaryPrimitives.ReadUInt16LittleEndian(packet[4..6]) : (ushort)0),

            // 0xC5：邮件发送（变长）。邮件体长取自客户端 [52..53]，> 0x3E8 ⇒ 原版走 D460 拒绝支。
            FriendProtocol.CgFriendMailSend => BuildFriendMailSendOrNull(session, packet, slot, selfName),

            _ => null,
        };

        if (inner is null)
        {
            _log.Warn(
                $"[Friend] session {session.Id}: code 0x{code:X2} produced no EXDS tunnel frame " +
                "(invalid input or a locally handled rejection)");
            return;
        }

        byte[]? outer = FriendProtocol.WrapForExDataServer(inner);
        if (outer is null)
        {
            _log.Warn($"[Friend] session {session.Id}: code 0x{code:X2} inner 帧头 0x{inner[0]:X2} 不在 B700 的两个分支内");
            return;
        }

        if (!_upstreams.TryGetValue("EXDataServer", out UpstreamConnection? exds) || !exds.Connected)
        {
            byte[]? unavailable = BuildFriendUnavailableNotice();
            if (unavailable is not null) { _ = SendToClientAsync(session, unavailable); }
            _log.Warn(
                $"[Friend] session {session.Id}: code 0x{code:X2} 隧道帧已组好（{outer.Length}B，" +
                $"E1 子码 0x{outer[inner[0] == 0xC1 ? 3 : 4]:X2}）但 EXDataServer 未连接 ⇒ 未发送；" +
                (unavailable is null ? "语言表缺 890 文案 ⇒ 静默" : "已发 890 提示帧"));
            return;
        }

        exds.SendToUpstream(outer);
        _log.Info(
            $"[Friend] session {session.Id}: code 0x{code:X2} → EXDataServer 隧道帧 {outer.Length}B " +
            $"(inner {inner.Length}B, E1 子码 0x{outer[inner[0] == 0xC1 ? 3 : 4]:X2})");
    }

    /// <summary>
    /// 0xCA 建聊天房的准入门（EX-04 风险 5）：自己必然在线 ⇒ 自己的 IP 必须可得；对端在线时
    /// 对端的 IP 也必须可得。任一在线端点 IP 不可得 ⇒ **拒绝 + 显式报错**，不回落原生 26B ——
    /// 回落就意味着 EXDS 读不到帧尾 IP 槽、发不出 <c>C1 23 50</c>，玩家会「连上即断」且全程无报错。
    /// 对端离线是合法场景：friendIp 槽写全 0，EXDS 跳过该腿的 0x50（<see cref="FriendProtocol.BuildChatRoomCreate"/>）。
    /// </summary>
    private byte[]? BuildChatRoomCreateOrNull(ClientSession session, ReadOnlySpan<byte> packet, ushort slot, string selfName)
    {
        IPAddress? selfIp = SessionRemoteIp(session);
        ClientSession? peer = FindChatCharacter(FriendProtocol.ReadNameString(packet, 3));
        IPAddress? friendIp = SessionRemoteIp(peer);
        string? reject = FriendProtocol.AdmissionIpRejectReason(online: true, selfIp, "自己")
            ?? FriendProtocol.AdmissionIpRejectReason(peer is not null, friendIp, "建房对端");
        if (reject is not null)
        {
            _log.Warn(
                $"[Friend] session {session.Id}: 0xCA 建聊天房**已拒绝** —— {reject}。" +
                "★ EX-04 风险 5 闸门：不静默回落原生 26B 帧（回落 = 无 0x50 = 进房即被 ChatServer 踢且无报错）。");
            return null;
        }

        return FriendProtocol.BuildChatRoomCreate(slot, selfName, FriendProtocol.ReadName(packet, 3), selfIp, friendIp);
    }

    /// <summary>
    /// 0xCB 聊天邀请的准入门（EX-04 风险 5）：被邀者**在线**时其 IP 必须可得，否则拒绝 + 显式报错
    /// （回落 32B 就等于该玩家没有 0x50，进门即被踢）。被邀者**离线**是合法场景 ⇒ 保持原生 32B
    /// （<see cref="FriendProtocol.BuildChatInvite"/> 的 <c>invitedIp=null</c> 支），这也是 0x74 长度
    /// 在 48B/32B 之间跳的唯一合法原因。
    /// </summary>
    private byte[]? BuildChatInviteOrNull(ClientSession session, ReadOnlySpan<byte> packet, ushort slot, string selfName)
    {
        ClientSession? invited = FindChatCharacter(FriendProtocol.ReadNameString(packet, 3));
        IPAddress? invitedIp = SessionRemoteIp(invited);
        if (FriendProtocol.AdmissionIpRejectReason(invited is not null, invitedIp, "被邀玩家") is { } reject)
        {
            _log.Warn(
                $"[Friend] session {session.Id}: 0xCB 聊天邀请**已拒绝** —— {reject}。" +
                "★ EX-04 风险 5 闸门：不静默回落原生 32B 帧（回落 = 无 0x50 = 进房即被 ChatServer 踢且无报错）。" +
                "被邀者离线时回落 32B 仍合法，本条不是那种情况。");
            return null;
        }

        return FriendProtocol.BuildChatInvite(slot, selfName, packet, invitedIp);
    }

    /// <summary>
    /// 0xC5 邮件发送门：D130 余额不足本地回 D460 result 7；体长 &gt; 0x3E8 且余额足够时本地回 result 0；
    /// 有效请求才返回 EXDS 邮件帧。短帧/声明体不足可读字节数时按 malformed input 静默拒绝。
    /// </summary>
    private byte[]? BuildFriendMailSendOrNull(
        ClientSession session,
        ReadOnlySpan<byte> packet,
        ushort slot,
        string selfName)
    {
        if (packet.Length < 54)
        {
            _log.Warn(
                $"[Friend] session {session.Id}: 0xC5 frame too short to read the native size field " +
                "⇒ silent malformed-frame reject");
            return null;
        }

        int bodyLength = BinaryPrimitives.ReadUInt16LittleEndian(packet[52..54]);
        // sub_14020D130 checks Money@+216 before it forwards the request. Keep the
        // balance and size decisions under the same session gate as other currency mutations.
        // Native order is balance first (D460 result 7), then Size>1000 (D460 result 0).
        lock (session.ActionSync)
        {
            uint echo = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(4, 4));
            if (session.Money < FriendProtocol.MailSendFee)
            {
                _ = SendToClientAsync(session, FriendProtocol.BuildMailResult(7, echo));
                _log.Info(
                    $"[Friend] session {session.Id}: 0xC5 rejected before EXDS; Money {session.Money} " +
                    $"< fee {FriendProtocol.MailSendFee} (result 7, echo={echo})");
                return null;
            }

            if (bodyLength > FriendProtocol.MailBodyLimit)
            {
                _ = SendToClientAsync(session, FriendProtocol.BuildMailResult(0, echo));
                _log.Info(
                    $"[Friend] session {session.Id}: 0xC5 body size {bodyLength} exceeds " +
                    $"{FriendProtocol.MailBodyLimit}; D130 local result 0 (echo={echo})");
                return null;
            }

            // ★ 2026-10-31 补（A6/E9）：收件人空名门 —— 原版 D130 在 Size≤1000 支里
            //   `v16 = strlen(a2+8); if (v16) {…发送…} else {→ D460 result 0}`（shard_010 实读）。
            //   收件人名字段 = 帧[8..17]（10B，BuildMailSend 的 CopyAt(clientFrame,8,frame,22,10)），
            //   全 0（strlen==0）⇒ 本地回 result 0，不向 EXDS 转发。
            //   ⚠ 2026-10-31 复核订正：对照复核册 A6 原写「昵称含 '%' 回 result 0」与
            //   一手伪码不符（D130 全函数无 '%' 检查），按代码优先原则以伪码为准。
            bool recipientEmpty = true;
            for (int i = 8; i < 18; i++)
            {
                if (packet[i] != 0)
                {
                    recipientEmpty = false;
                    break;
                }
            }

            if (recipientEmpty)
            {
                _ = SendToClientAsync(session, FriendProtocol.BuildMailResult(0, echo));
                _log.Info(
                    $"[Friend] session {session.Id}: 0xC5 recipient name empty (strlen(a2+8)==0) " +
                    $"⇒ D130 local result 0 (echo={echo})");
                return null;
            }

            if (packet.Length < 54 + bodyLength)
            {
                _log.Warn(
                    $"[Friend] session {session.Id}: 0xC5 body size {bodyLength} exceeds available " +
                    $"client bytes ({packet.Length - 54}) ⇒ silent malformed-frame reject");
                return null;
            }

            return FriendProtocol.BuildMailSend(slot, selfName, packet, bodyLength);
        }
    }

    /// <summary>
    /// 公会码族（15 码，地址簇 0x140364770..0x140367CD0）的处理。
    /// ★ 2026-10-29 N1 订正：DS 侧真建会/入会已通（<see cref="Guilds"/> 有绑定）⇒
    /// 「无人有公会」世界同态前提已破。0x53/0xE1/0xE2/0xE9 四支改为**先查绑定**：
    /// 无绑定才回原版同态失败帧（<c>B1 00</c> / <c>result 16</c> / <c>E2 03</c>）；
    /// 有绑定 ⇒ 走 <see cref="GuildProjection.EvaluateLeave"/>/<see cref="GuildProjection.EvaluateUnion"/>
    /// 如实留桩，**不再回「无公会」假拒**（深支取证后在此接成功帧）。
    /// 其余码 = 过门后解析并静默（业务分支待接线）。
    /// </summary>
    private void HandleGuildFamily(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte code = packet[CgCodeOffset];

        if (!session.CanActInGame())
        {
            _log.Warn(
                $"[Guild] session {session.Id}: code 0x{code:X2} rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type}, closeSign={session.ClosePendingSign}, closing={session.ClosingGuard})");
            return;
        }

        switch (code)
        {
            case GuildProtocol.CgGuildMasterInfoSave when GuildProtocol.TryParseGuildCreateAnswer(packet, out var create):
                HandleGuildCreateRequest(session, create);
                return;

            case GuildProtocol.CgGuildRequest when GuildProtocol.TryParseGuildJoin(packet, out var join):
                HandleGuildJoinRequest(session, join);
                return;

            case GuildProtocol.CgGuildDelete when GuildProtocol.TryParseGuildDelete(packet, out var del):
                HandleGuildLeaveOrDismiss(session, packet, del);
                return;

            case GuildProtocol.CgGuildAssignStatus when GuildProtocol.TryParseGuildAssign(packet, out var assign):
                // 原版 0xE1（sub_140365BE0）：sub ∉ {1,2,3} 静默；特殊态(0x38)未建模跳过；
                // 无公会 → C1 0F E1 ⟨sub⟩ 16 ⟨name⟩。有绑定 ⇒ 联盟/敌对深支未取证，留桩不回假拒。
                if (assign.SubCommand is >= 1 and <= 3)
                {
                    if (!SessionHasGuildBinding(session))
                    {
                        _log.Warn($"[Guild] session {session.Id}: 0xE1 sub={assign.SubCommand} name=\"{assign.Name}\" ⇒ no guild, result 16 (native-faithful).");
                        _ = SendToClientAsync(session, GuildProtocol.BuildGuildAssignResult(assign.SubCommand, 16, assign.Name));
                        return;
                    }

                    Guilds.EvaluateUnion();
                    _log.Warn(
                        $"[Guild] session {session.Id}: 0xE1 sub={assign.SubCommand} name=\"{assign.Name}\" ⇒ " +
                        "player IS bound to a guild; union/status deep branch not yet recovered ⇒ deferred (N1).");
                }
                else
                {
                    _log.Warn($"[Guild] session {session.Id}: 0xE1 sub {assign.SubCommand} out of native range 1..3 ⇒ silent.");
                }
                return;

            case GuildProtocol.CgGuildAssignType:
                // 原版 0xE2（sub_140366E90）：无公会 → C1 05 E2 ⟨请求字节⟩ 0x10（HIBYTE(v18)=16，
                // 判读报告曾误作十进制 10 —— 台架抓住后回码订正）。16 = 无公会。
                byte requestByte = packet.Length > CgCodeOffset + 1 ? packet[CgCodeOffset + 1] : (byte)0;
                if (!SessionHasGuildBinding(session))
                {
                    _log.Warn($"[Guild] session {session.Id}: 0xE2 byte={requestByte} ⇒ no guild, result 0x10 (native-faithful).");
                    _ = SendToClientAsync(session, GuildProtocol.BuildGuildAssignType(requestByte, 16));
                    return;
                }

                Guilds.EvaluateUnion();
                _log.Warn(
                    $"[Guild] session {session.Id}: 0xE2 byte={requestByte} ⇒ player IS bound to a guild; " +
                    "union type deep branch not yet recovered ⇒ deferred, no 0x10 false reject (N1).");
                return;

            case GuildProtocol.CgUnionList:
                // ★ 2026-11-04 深支接入（一手 sub_140367880，.ida-mcp/_guild/0x140367880_0xE9.c）：
                //   门链 = 五重门（CanActInGame 已覆盖）+ +704 绑定；绑定存在再读公会对象 +1832（联盟号）：
                //   非 0 ⇒ 发 DS op233 查询（16B 信封：[10..11]=槽位小端、[12..15]=联盟号），
                //   回程由 DS→GS 0xE9 中继（GameServerHost.GuildDataServer.cs case 0xE9）送回本人；
                //   0 或无绑定 ⇒ C1 04 E2 03。原生另有 +128∈{1,6}/+30≤0/+3432==0 三道对象态门，
                //   本仓对象模型未建（与 0x52 同口径跳过）。公会镜像未装载 ⇒ 静默（不能拿镜像滞后
                //   冒充"无联盟"假拒，原版 +704 是直接对象指针不存在这个滞后态）。
                if (!SessionHasGuildBinding(session))
                {
                    _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(3));
                    return;
                }
                if (!Guilds.TryGetBinding((ushort)session.Id, out GuildPlayerBinding unionBinding)
                    || !Guilds.TryGetGuildByNumber(unionBinding.GuildNumber, out GuildEntry? unionListGuild)
                    || unionListGuild is null)
                {
                    _log.Info($"[Guild] session {session.Id}: 0xE9 ⇒ 有绑定但公会镜像未装载（号 {unionBinding.GuildNumber}）⇒ 静默");
                    return;
                }
                if (unionListGuild.Union == 0)
                {
                    _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(3));
                    return;
                }
                if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? unionDs) || unionDs is null
                    || !unionDs.Connected || !unionDs.TrySendToUpstream(
                        GuildDataServerProtocol.BuildUnionInfoRequest((ushort)session.Id, unionListGuild.Union)))
                {
                    _log.Warn($"[Guild] session {session.Id}: 0xE9 ⇒ op233 未发出（DataServer 不可用），联盟号 {unionListGuild.Union}");
                    return;
                }
                _log.Info($"[Guild] session {session.Id}: 0xE9 ⇒ DS op233 联盟号 {unionListGuild.Union}（回程走 0xE9 中继）");
                return;

            case GuildProtocol.CgGuildList:
                // 原版 sub_140364D80：请求体一个字节都不读；门链 = 五重门（上方 CanActInGame 已覆盖）
                // + +700!=0（= SessionHasGuildBinding）。无公会 ⇒ 裸 return 零帧；成员数 0 ⇒ 也整帧不发。
                // 帧源是 GS 本地公会镜像（DS 0x30/0x32/0x33/0x35/0x36 灌入）⇒ 零 DS 往返。
                if (!SessionHasGuildBinding(session)
                    || !Guilds.TryGetBinding((ushort)session.Id, out GuildPlayerBinding listBinding)
                    || !Guilds.TryGetGuildByNumber(listBinding.GuildNumber, out GuildEntry? listGuild)
                    || listGuild is null)
                {
                    _log.Info($"[Guild] session {session.Id}: 0x52 无公会绑定 ⇒ 静默（原版 +700==0 裸 return，零帧）");
                    return;
                }

                GuildEntry? listRival = null;
                if (listGuild.Rival > 0 && !Guilds.TryGetGuildByNumber(listGuild.Rival, out listRival))
                {
                    listRival = null;
                }

                var listMembers = new GuildProtocol.GuildListMember[listGuild.Members.Count];
                for (int i = 0; i < listMembers.Length; i++)
                {
                    string memberName = listGuild.Members[i];
                    // 原生初值 = -1（0xFF）：DS 成员行缺失时保持该字节，不编造 0。
                    listMembers[i] = new GuildProtocol.GuildListMember(
                        memberName,
                        listGuild.MemberServerCodes.TryGetValue(memberName, out ushort serverCode) ? (byte)serverCode : (byte)0xFF,
                        listGuild.MemberStatuses.TryGetValue(memberName, out byte memberStatus) ? memberStatus : (byte)0xFF);
                }

                byte[]? listFrame = GuildProtocol.BuildGuildList(
                    listGuild.Score,
                    warPoint: 0, // guild+1437 公会战点：本仓未建模（登记），恒 0
                    new GuildProtocol.GuildListRival(
                        listRival?.Name ?? string.Empty,
                        GuildProtocol.GuildNameNinthByte(listRival?.Name ?? string.Empty),
                        listRival?.MemberCount ?? 0,
                        listRival?.Mark),
                    listMembers);
                if (listFrame is null)
                {
                    _log.Info($"[Guild] session {session.Id}: 0x52 公会 {listGuild.Number} 成员数 0 ⇒ 原版整帧不发");
                    return;
                }

                _log.Info(
                    $"[Guild] session {session.Id}: 0x52 公会 {listGuild.Number} ⇒ C2 {listFrame.Length} E5 01，" +
                    $"{listMembers.Length} 员（GS 本地镜像，零 DS 往返）");
                _ = SendToClientAsync(session, listFrame);
                return;

            case GuildProtocol.CgGuildViewport when GuildProtocol.TryParseGuildViewport(packet, out uint viewportGuildNumber):
                // 原版 sub_140366D70：五重门（上方已过）→ 按公会号 `[4..7]` 查 GS 本地公会表；
                // 查不到 ⇒ 裸 return 零帧。命中 ⇒ 60B `C1 3C 66`：
                //   [4..7] 公会号 · [8] Type(+1828) · [9..16] 联盟名（按 +1832 查联盟公会） · [17..24] 公会名 · [25..56] 纹章。
                // ★ 与 0x52 不同：0x66 **不要求**请求者有公会。
                if (!Guilds.TryGetGuildByNumber((int)viewportGuildNumber, out GuildEntry? viewportGuild)
                    || viewportGuild is null)
                {
                    _log.Info($"[Guild] session {session.Id}: 0x66 公会号 {viewportGuildNumber} 无本地镜像 ⇒ 静默（原版 map 未命中裸 return）");
                    return;
                }

                string unionName = viewportGuild.UnionName;
                if (viewportGuild.Union > 0
                    && Guilds.TryGetGuildByNumber(viewportGuild.Union, out GuildEntry? unionGuild)
                    && unionGuild is not null && !string.IsNullOrEmpty(unionGuild.Name))
                {
                    unionName = unionGuild.Name;
                }

                _log.Info(
                    $"[Guild] session {session.Id}: 0x66 公会号 {viewportGuildNumber} ⇒ C1 3C 66（Type={viewportGuild.GuildType} union=\"{unionName}\"）");
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildViewport(viewportGuildNumber,
                    viewportGuild.GuildType, unionName, viewportGuild.Name, viewportGuild.Mark));
                return;

            case GuildProtocol.CgGuildResult when GuildProtocol.TryParseGuildJoinAnswer(packet, out var answer):
                HandleGuildJoinAnswer(session, answer);
                return;

            case GuildProtocol.CgRelationShipAns when GuildProtocol.TryParseRelationShipAns(packet, out var ans):
                // 原版 0xE6（sub_140367600，三批精读）：自/目标双五重门；目标门失败 ⇒ 自收 E2 03。
                // confirm ≠ 1 = **邀请中继支**：不碰公会对象，向目标发 C1 08 E6 ⟨值⟩⟨类型⟩ 0x20 ⟨idx BE⟩
                // （★ 订正：code 字节 0xE6，首批判读误作 0xE2）⇒ 世界同态可达，实装。
                // confirm == 1 = 应答支：双侧需公会对象 ⇒ 我方世界静默（忠实）。
                // +1164 的 0x380 清位在两分支后都执行（我方状态恒 0 = no-op）。
                if (_clientListener is null || !_clientListener.TryGetSession(ans.TargetIndex, out ClientSession? e6Target) || e6Target is null || !e6Target.CanActInGame())
                {
                    _log.Warn($"[Guild] session {session.Id}: 0xE6 target {ans.TargetIndex} not in game ⇒ E2 03 (native target gate).");
                    _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(3));
                    return;
                }

                if (ans.Confirm != 1)
                {
                    _log.Warn(
                        $"[Guild] session {session.Id}: 0xE6 relay value={ans.Value} type={ans.Type} → target {ans.TargetIndex} " +
                        "(C1 08 E6, no guild dependency — native-faithful).");
                    _ = SendToClientAsync(
                        e6Target,
                        GuildProtocol.BuildRelationShipAnswerNotify(ans.Value, ans.Type, ans.TargetIndex));
                }
                else
                {
                    _log.Warn(
                        $"[Guild] session {session.Id}: 0xE6 confirm=1 needs guild objects on both sides ⇒ silent (native-faithful).");
                }

                return;
        }

        string parsed = DescribeGuildFrame(code, packet);
        _log.Warn(
            $"[Guild] session {session.Id}: code 0x{code:X2} 帧层已实装、业务分支未接线 ⇒ 不回帧" +
            $"（与原版不同，登记为待接线）; {parsed}");
    }

    /// <summary>
    /// 0x50 入会申请（原版 sub_140364770 判定序）：目标 idx 大端；目标侧五重门失败 ⇒ 静默；
    /// 判定序 = 忙/+1368旗(E2 00) → 目标无公会或非会长(E2 04) → 已有公会(E2 05) → …
    /// 未投影（Guilds.Enabled=false 且无绑定）⇒ 保持常量 E2 04 世界同态支；
    /// DS 快照到达后由 <see cref="GuildProjection.EvaluateJoin"/> 按真实公会状态裁决。
    /// </summary>
    private void HandleGuildJoinRequest(ClientSession session, GuildProtocol.GuildJoinRequest join)
    {
        if (_clientListener is null || !_clientListener.TryGetSession(join.TargetIndex, out ClientSession? target) || target is null || !target.CanActInGame())
        {
            _log.Warn($"[Guild] session {session.Id}: 0x50 target {join.TargetIndex} not in game ⇒ silent (native target gate).");
            return;
        }

        // The projection remains disabled until a real DS full snapshot has been validated.
        GuildJoinVerdict verdict = Guilds.EvaluateJoin(
            BuildGuildPlayerView(session),
            BuildGuildPlayerView(target));

        switch (verdict.Outcome)
        {
            case GuildOpOutcome.NotProjected:
                // 投影未启用 ⇒ 保持既有常量拒帧（E2 04「目标无公会或非会长」）—— 与接线前同构。
                _log.Warn(
                    $"[Guild] session {session.Id}: 0x50 target {join.TargetIndex} has no guild ⇒ E2 04 " +
                    "(native-faithful; GuildProjection not projected ⇒ constant path).");
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(4));
                return;

            case GuildOpOutcome.Silent:
                // 原版实码无 else 支 ⇒ 静默（不���帧、不回包）。
                _log.Info(
                    $"[Guild] session {session.Id}: 0x50 target {join.TargetIndex} ⇒ silent " +
                    "(native silent branch; GuildProjection verdict).");
                return;

            case GuildOpOutcome.Reject:
                _log.Warn(
                    $"[Guild] session {session.Id}: 0x50 target {join.TargetIndex} ⇒ E2 " +
                    $"{verdict.ErrorSub:X2} (GuildProjection verdict).");
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(verdict.ErrorSub));
                return;

            case GuildOpOutcome.Deferred:
                // 分支形状已建、深支未取证 ⇒ 如实留桩：保持常量拒帧，不伪造成功路径。
                _log.Warn(
                    $"[Guild] session {session.Id}: 0x50 target {join.TargetIndex} ⇒ deferred " +
                    "(deep branches not yet取证 ⇒ constant E2 04, no fabricated success).");
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(4));
                return;

            case GuildOpOutcome.Accepted:
                _ = SendToClientAsync(target, GuildProtocol.BuildGuildJoinNotify(verdict.ApplicantIndex));
                return;
        }

        // 理论不可达（枚举穷举已覆盖）：保底走常量拒帧，绝不落空。
        _ = SendToClientAsync(session, GuildProtocol.BuildGuildError(4));
    }

    /// <summary>Build a live view from the session and DS-backed guild bindings.
    /// Native interface fields outside the modeled join handshake remain unmodeled.</summary>
    private GuildPlayerView BuildGuildPlayerView(ClientSession session)
    {
        ushort index = (ushort)session.Id;
        bool inGame = session.CanActInGame();
        string name = session.CharacterName ?? string.Empty;

        // PendingTarget is set mutually by EvaluateJoin and cleared by EvaluateResult.
        Guilds.TryGetBinding(index, out GuildPlayerBinding? binding);
        int pendingTarget = binding?.PendingTarget ?? -1;
        int stateWord = pendingTarget >= 0 ? 0x101 : 0;

        return new GuildPlayerView(
            index,
            inGame,
            name,
            GuildNumber: binding?.GuildNumber ?? 0,
            Level: session.Attributes?.Level ?? 0,
            ClassCode: session.Attributes?.Class ?? 0,
            Gens: 0,
            StateWord: stateWord,
            PendingTarget: pendingTarget,
            AcceptRequests: session.AcceptGuildRequests);
    }

    /// <summary>★ N1：DS 真建会/入会后绑定即存在；四支「无公会」回帧必须先过这一判。</summary>
    private bool SessionHasGuildBinding(ClientSession session) =>
        Guilds.TryGetBinding((ushort)session.Id, out GuildPlayerBinding? binding) && binding.GuildNumber > 0;

    /// <summary>按 <see cref="GuildProtocol"/> 的一手取证偏移描述公会 CG 帧（仅日志可见性，不产生行为）。</summary>
    private static string DescribeGuildFrame(byte code, ReadOnlySpan<byte> packet)
    {
        return code switch
        {
            GuildProtocol.CgGuildRequest when GuildProtocol.TryParseGuildJoin(packet, out var j)
                => $"join target={j.TargetIndex}",
            GuildProtocol.CgGuildResult when GuildProtocol.TryParseGuildJoinAnswer(packet, out var a)
                => $"answer={a.Answer} applicant={a.ApplicantIndex}",
            GuildProtocol.CgGuildDelete when GuildProtocol.TryParseGuildDelete(packet, out var d)
                => $"name1=\"{d.Name1}\" name2=\"{d.Name2}\"",
            GuildProtocol.CgGuildMasterInfoSave when GuildProtocol.TryParseGuildCreateAnswer(packet, out var c)
                => $"guild=\"{c.GuildName}\" emblem={c.Emblem.Length}B sub={c.Sub}",
            GuildProtocol.CgGuildViewport when GuildProtocol.TryParseGuildViewport(packet, out var n)
                => $"guildNumber={n}",
            GuildProtocol.CgGuildAssignStatus when GuildProtocol.TryParseGuildAssign(packet, out var s)
                => $"sub={s.SubCommand} type={s.Type} name=\"{s.Name}\"",
            GuildProtocol.CgRelationShipReq when GuildProtocol.TryParseRelationShipReq(packet, out var r)
                => $"type1={r.Type1} type2={r.Type2} target={r.TargetIndex} flag={r.Flag} name=\"{r.Name}\"",
            GuildProtocol.CgRelationShipAns when GuildProtocol.TryParseRelationShipAns(packet, out var w)
                => $"value={w.Value} type={w.Type} confirm={w.Confirm} target={w.TargetIndex}",
            GuildProtocol.CgGuildMasterAnswer or GuildProtocol.CgGuildMasterCreateCancel
                => $"byte@3={(packet.Length > 3 ? packet[3] : 0)}",
            GuildProtocol.CgGuildWar => $"answer@3={(packet.Length > 3 ? packet[3] : 0)}",
            GuildProtocol.CgGuildAssignType => $"requestByte@3={(packet.Length > 3 ? packet[3] : 0)}",
            GuildProtocol.CgGuildList or GuildProtocol.CgUnionList => "(no frame read)",
            GuildProtocol.CgGuildMatching => $"dword@4={(packet.Length >= 8 ? $"{packet[4]:X2} {packet[5]:X2} {packet[6]:X2} {packet[7]:X2}" : "----")}",
            _ => $"{packet.Length}B",
        };
    }

    /// <summary>
    /// 按 <see cref="TradePartyProtocol"/> 的一手取证偏移描述 CG 帧 —— 仅用于日志与台架可见性，
    /// **不产生行为**（★ 2026-10-27 交易轮订正旧注「业务分支未接线」：交易五码的业务分支已在
    /// <c>GameServerHost.Trade</c>，本方法只是同码的另一条日志描述路径）。
    /// </summary>
    private static string DescribeTradePartyFrame(byte code, ReadOnlySpan<byte> packet)
    {
        switch (code)
        {
            case TradePartyProtocol.CgTradeRequest:
                return TradePartyProtocol.TryReadBigEndianUInt16(packet, TradePartyProtocol.TradeRequestTargetOffset, out ushort t36)
                    ? $"target={t36}"
                    : "target=<帧太短>";

            case TradePartyProtocol.CgPartyRequest:
                return packet.Length >= TradePartyProtocol.PartyTargetFrameMinimumLength
                       && TradePartyProtocol.TryReadBigEndianUInt16(packet, TradePartyProtocol.PartyRequestTargetOffset, out ushort t40)
                    ? $"target={t40}"
                    : "target=<帧太短>";

            case TradePartyProtocol.CgPartyRequestResult:
                bool ok = TradePartyProtocol.TryReadBigEndianUInt16(packet, TradePartyProtocol.PartyResultTargetOffset, out ushort t41);
                byte accept = packet.Length > TradePartyProtocol.PartyResultAcceptOffset ? packet[TradePartyProtocol.PartyResultAcceptOffset] : (byte)0;
                return $"accept={accept} target={(ok ? t41.ToString() : "<帧太短>")}";

            case TradePartyProtocol.CgTradeMoney:
                return packet.Length >= TradePartyProtocol.TradeMoneyAmountOffset + 4
                    ? $"amount={System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(TradePartyProtocol.TradeMoneyAmountOffset, 4))}"
                    : "amount=<帧太短>";

            case TradePartyProtocol.CgTradeResponse:
                return packet.Length > TradePartyProtocol.TradeResponseFlagOffset
                    ? $"flag={packet[TradePartyProtocol.TradeResponseFlagOffset]}"
                    : "flag=<帧太短>";

            case TradePartyProtocol.CgTradeOkButton:
                return packet.Length > TradePartyProtocol.TradeOkFlagOffset
                    ? $"flag={packet[TradePartyProtocol.TradeOkFlagOffset]}"
                    : "flag=<帧太短>";

            default:
                return "无解析字段";
        }
    }

    /// <summary>
    /// Slice-4 物品族（Module #11）分派 —— 按 <c>帧[2]</c> 一级码路由到 8 个 handler 之一。
    ///
    /// <para><b>先过五重门</b>（原版 <c>sub_1404A8D10</c> 共享守卫，物品族 8 码全部内联同一套）：
    /// 会话号边界 → <c>+24==3</c> → <c>+0x80 ∈ {1,6}</c> → <c>+30 ≤ 0</c> → <c>+3432==0</c>。
    /// 守卫失败是**裸 <c>return</c>，不发任何帧** —— 这一点与业务层拒绝（要发帧）严格不同，
    /// 见 <see cref="ItemFamilyProtocol"/> 类注释的「守卫分层」。</para>
    /// </summary>
    private void HandleItemFamily(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte code = packet[CgCodeOffset];
        if (!session.CanActInGame())
        {
            // 原版五重门失败 = 静默 return 0，连回帧都没有。
            _log.Warn(
                $"[Item] session {session.Id}: code 0x{code:X2} rejected by the five-gate guard " +
                $"(state={session.State}, type={session.Type}, closeSign={session.ClosePendingSign}, closing={session.ClosingGuard})");
            return;
        }

        switch (code)
        {
            case ItemFamilyProtocol.CgItemGet:
                HandleItemGet(session, packet);
                break;
            case ItemFamilyProtocol.CgItemDrop:
                HandleItemDrop(session, packet);
                break;
            case ItemFamilyProtocol.CgItemUse:
                HandleItemUse(session, packet);
                break;
            case ItemFamilyProtocol.CgItemMove:
                HandleItemMove(session, packet);
                break;
            case ItemFamilyProtocol.CgItemBuy:
                HandleItemBuy(session, packet);
                break;
            case ItemFamilyProtocol.CgItemSell:
                HandleItemSell(session, packet);
                break;
            case ItemFamilyProtocol.CgItemRepair:
                HandleItemRepair(session, packet);
                break;
            case ItemFamilyProtocol.CgItemFamilyD0:
                // ★ 2026-09-18：0xD0 是**码族**（二级判别字节在 帧[3]），不是单一码。
                // 其子码表（一手反汇编，case 208LL 的内层 switch）：
                //   0x05 0x06 → 直接 return
                //   0x07 → sub_140422B80 · 0x08 → sub_140422ED0 · 0x09 → sub_1403EEAE0
                //   0x0A → sub_1403EECE0 · 0x10 → sub_1403EEE30 · 0xF0 → sub_140438050
                //   0xF2 → sub_14039BCD0（开箱；回帧 16B C1 10 A7 2A）
                _log.Warn(
                    $"[Item] session {session.Id}: 0xD0 码族 帧[3]=0x{(packet.Length > 3 ? packet[3] : 0):X2} " +
                    "— 子码表已取证，帧解析与回帧未实装；本次不回帧");
                break;
            default:
                // 物品族 7 个一级码已全部升出本档（0x22/0x23/0x24/0x26/0x32/0x33/0x34）；
                // 0xD0 码族见上。此后本档只剩未登记的杂码。
                _log.Warn(
                    $"[Item] session {session.Id}: code 0x{code:X2} — 回帧常量已证，帧解析待取证；本次不回帧");
                break;
        }
    }

    /// <summary>
    /// ★ <b>CG <c>BF 20</c> —— 物品 effect 开关 / 三元组入口</b>（第十九轮接线；一手
    /// <c>sub_140378A80</c>，取证档《CG BF20 入口与 Effect 表定界》）。
    ///
    /// <para><b>原版决策顺序（本实装逐段照抄）</b>：
    /// ① 会话索引边界 → <b>五重门</b>（<c>+24==3</c> · <c>+128(word)∈{1,6}</c> · <c>+30≤0</c> ·
    /// <c>+3432==0</c>，与物品族共享同一套，故复用 <see cref="ClientSession.CanActInGame"/>）；
    /// ② 读 <c>帧[4]</c>=背包槽、<c>帧[5]</c>=子码，并把回帧 <c>[5]</c> <b>预置为 0xFF</b>；
    /// ③ <b>外层槽门 <c>[12,203]</c></b>（<c>(u8)(slot-12) &gt; 0xBF</c>）—— ★ 它只决定
    /// <b>要不要走两条子路</b>，<b>不</b>决定回不回帧：越界分支跳到的是**第二个发送点**
    /// <c>0x140378d9d</c>（与 <c>LABEL_35</c> 同形的复制块），照样回 <c>BF 20 ⟨槽⟩ FF</c>；
    /// 只看伪码会把两处 <c>call</c> 读成一个 <c>goto LABEL_35</c> 而误判成静默 ——
    /// 本条判决本轮就先写错成「静默」，反汇编 <c>ja 0x140378D9D</c> 才纠正过来；
    /// ④ <c>sub_140377D50</c>（三元组路）→ ⑤ <c>sub_140378260</c>（特例路）；两路都未返 1 才继续；
    /// ⑥ 槽记录 <c>+6</c> 主码无效 ⇒ 发帧；⑦ 表项 <c>+4 ItemGroup==22</c> ⇒ 走
    /// <c>sub_14045C5B0</c> 并 <b>return（不回帧）</b>；⑧ 十件 Figurine/Charm/Horseshoe/Talisman
    /// 的 <c>+36</c>（f32，取值即子码 <c>254.0</c>/<c>255.0</c>）开关路；⑨ 收尾 <c>LABEL_35</c>
    /// 发 <c>C1 06 BF 20 ⟨槽⟩ ⟨子码⟩</c>。</para>
    ///
    /// <para><b>★ 本轮结案的一条旧账</b>：④ 的 <c>sub_140377D50</c> <b>尾部是无条件
    /// <c>return 1</c></b>（<c>0x140377e8c</c>，在 <c>if (v10==1)</c> <b>之外</b>）⇒ 只要
    /// 槽门+排除码+门①+子码四项齐备，外层就<b>不再发兜底帧</b>，而成功帧只由子路发。
    /// 这推翻了「三门决定发不发」的旧框架 —— 兜底帧其实由<b>外层</b>发，且是<b>默认行为</b>。</para>
    ///
    /// <para><b>⚠ 未接线登记（本刀只到决策骨架，宁缺勿伪）</b>：
    /// ④ 的子路成功支（写三元组 <c>+1348/+1360</c> · <c>record+248</c> · 发 <c>[5]=0xFE</c> 成功帧）
    /// 依赖三件未建模的前置 —— 需求属性门 <c>sub_1403778D0</c>（日志自报
    /// <c>[CheckMountStatusForEquip]</c>：六项 <c>sess+232..248 + 派生值 ≥ 槽记录+110..120</c>
    /// 需求，且判 <c>sess+544 Rest!=0</c> 即拒）、客户端消息表 <c>902/903/904/905</c>
    /// （<c>sub_1403EB490</c> + <c>off_14421A090</c>）、会话 effect 实例数组
    /// （<c>sess+1960</c> 40B/条 · <c>sess+1968</c> 3B/条 · <c>qword_140BCC528</c> 按 Group 串）。
    /// ⇒ 本方<b>恒判子路失败</b>，与原版「子路失败 ⇒ 一帧不发」<b>同形</b>；唯一分叉是
    /// <b>原版真能成功的那些情形我方静默</b>（坐骑/宠物激活、10 件开关物品的 <c>FE</c> 回帧）。
    /// 特例路 ⑤ <c>sub_140378260</c>（门 <c>sess+180(word)==4</c>）语义未取证，亦未接。</para>
    /// </summary>
    private void HandleItemEffectToggle(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!session.CanActInGame())
        {
            // 原版：五重门任一失败 ⇒ 裸 return，连兜底帧都不发。
            _log.Warn(
                $"[EffectToggle] session {session.Id}: BF 20 被五重门拒绝 " +
                $"(state={session.State}, type={session.Type}, closeSign={session.ClosePendingSign}, " +
                $"closing={session.ClosingGuard}) ⇒ 不回帧");
            return;
        }

        if (!ItemFamilyProtocol.TryParseEffectToggle(packet, out byte slot, out byte subcode))
        {
            _log.Warn(
                $"[EffectToggle] session {session.Id}: BF 20 帧长 {packet.Length}B " +
                $"< {ItemFamilyProtocol.ToggleFrameMinimumLength}B ⇒ 读不到 [4]/[5]，不回帧");
            return;
        }

        if (!ItemFamilyProtocol.IsInOuterToggleSlotRange(slot))
        {
            // ★ 越界**照样回帧** —— 一手反汇编：0x140378b1c 的 `ja` 跳的是 **0x140378d9d**，
            //   那里是**第二个发送点**（`mov r9d,6; lea r8,&帧; call sub_14048E280`），
            //   与 LABEL_35（0x140378d5a）同形 —— 编译器把发送块复制了一份，
            //   Hex-Rays 又把两处合并显示成同一个 `goto LABEL_35` ⇒ 只看伪码会误判成「跳出函数不发帧」。
            //   帧的 [4]/[5] 在 0x140378b06/0x140378b0e 就已按 槽 + 预置 0xFF 写好，与槽门无关。
            // ⇒ 外层槽门只决定**要不要走内层链**，不决定回不回帧。
            _log.Info(
                $"[EffectToggle] session {session.Id}: slot={slot} 越外层槽门 [12,203] ⇒ 跳过两条子路，" +
                "直接回兜底帧（原版第二个发送点 0x140378d9d）");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildSummonRefNotify(slot, ActiveSummonSlots.NotifyRemove));
            return;
        }

        if (TryTakeSummonRefPath(session, slot, subcode))
        {
            return;
        }

        ItemSlot[]? inventory = session.Inventory;
        if (inventory is not null)
        {
            ItemSlot record = inventory[slot];
            ushort itemIndex = record.ItemIndex;
            if (itemIndex <= ItemTable.ItemIndexMax)
            {
                if (_itemTable.Find(itemIndex) is ItemEntry entry
                    && entry.ItemGroup == ItemFamilyProtocol.EffectBoundItemGroup)
                {
                    // 原版 0x140378b97：ItemGroup==22 ⇒ 调 sub_14045C5B0 后 return —— **不回帧**。
                    // ⚠ 该专用路的动作未取证（权威包实测 39 件属该组），此处只复刻「不回帧」这一半。
                    _log.Info(
                        $"[EffectToggle] session {session.Id}: slot={slot} itemIndex=0x{itemIndex:X4} " +
                        "ItemGroup==22 ⇒ 专用路 sub_14045C5B0 未建模 ⇒ 不回帧（原版亦不回帧）");
                    return;
                }

                if (ItemFamilyProtocol.IsEffectToggleItem(itemIndex))
                {
                    byte replySubcode = ApplyEffectToggle(
                        session, record, itemIndex, subcode, slot);
                    _log.Info(
                        $"[EffectToggle] session {session.Id}: slot={slot} itemIndex=0x{itemIndex:X4} " +
                        $"上行子码 0x{subcode:X2} ⇒ 效果开关路（归宿④）回 0x{replySubcode:X2}，" +
                        $"槽记录 +36 现为 {record.Durability}，活跃实例数 {session.Effects.ActiveCount}");
                    _ = SendToClientAsync(session, ItemFamilyProtocol.BuildSummonRefNotify(slot, replySubcode));
                    return;
                }
            }
        }

        // ★ 兜底回帧 —— 原版进函数即把 [5] 预置为 0xFF，此后只在归宿④ 的激活成功支改成 0xFE。
        _log.Info(
            $"[EffectToggle] session {session.Id}: slot={slot} subcode=0x{subcode:X2} " +
            "两条子路均未接管 ⇒ 回兜底帧 C1 06 BF 20 ⟨槽⟩ FF");
        _ = SendToClientAsync(
            session,
            ItemFamilyProtocol.BuildSummonRefNotify(slot, ActiveSummonSlots.NotifyRemove));
    }

    /// <summary>
    /// ★ <b>归宿④ —— 效果开关路</b>（原版 <c>sub_140378A80</c>:0x140378bb4..0x140378d52 全文照抄）。
    ///
    /// <para>十件 Figurine / Charm / Horseshoe / Talisman 用槽记录 <c>+36</c>（f32）当开关旗，
    /// 其两个取值实测就是子码的浮点形态（254.0 = 开 / 255.0 = 关）：</para>
    /// <list type="bullet">
    /// <item><b>激活</b>（上行 <c>0xFE</c>）：需 <c>+36 == 255.0</c> ∧ Effect 行命中 ∧
    /// <b>该 Group 当前无活跃实例</b>（<c>0x140378c58: test rax,rax; jnz 发帧出口</c>）
    /// ⇒ 写 <c>+36 = 254.0</c> → 分配实例 → 回 <c>0xFE</c>；任一不满足 ⇒ 回 <c>0xFF</c>；</item>
    /// <item><b>摘除</b>（上行 <c>0xFF</c>）：需 <c>+36 == 254.0</c> ∧ 行命中 ∧
    /// <b>该 Group 有活跃实例</b>（<c>0x140378d3d: test rax,rax; jz 发帧出口</c> —— ★ 与激活侧<b>极性相反</b>）
    /// ⇒ 写 <c>+36 = 255.0</c> → 摘实例 → 回 <c>0xFF</c>（<b>拒绝时亦回 0xFF</b>，原版两侧同字节）。</item>
    /// </list>
    ///
    /// <para>★ <b>原版不测分配器的返回值</b>：<c>sub_140352EE0</c> 的 <c>char</c> 返回在该调用点
    /// 被直接丢弃 ⇒ 即使 56 槽全满或 <c>Type == 2</c> 限时被拒，原版照样写 <c>+36 = 254.0</c>
    /// 并回 <c>0xFE</c>。本实装<b>照抄这个不测</b>（宁与原版同错，不自作聪明改成回 FF）。</para>
    ///
    /// <para>⚠ <b>未建模的半边</b>：实例的<b>数值生效</b>（参数系统 <c>sub_140357200</c> /
    /// <c>sub_140354C90</c> / <c>sub_1403537F0</c>）与<b>周围玩家广播</b>
    /// （<c>sub_140357570</c>，判 <c>*(obj+24)==3</c>）⇒ 客户端会看到「开关成功」而角色属性不变。
    /// 另 <c>sub_140352EE0</c> 的 14 个实参只对齐了行侧的 Save/Type/Flag/Value1..4，
    /// 余下参数（含被 IDA 少印一个的那个）语义未取证 ⇒ 见取证档。</para>
    /// </summary>
    /// <returns>回帧的 <c>[5]</c> 字节。</returns>
    private byte ApplyEffectToggle(
        ClientSession session,
        ItemSlot record,
        ushort itemIndex,
        byte subcode,
        byte slot)
    {
        const byte activate = ActiveSummonSlots.NotifyActivate;
        const byte remove = ActiveSummonSlots.NotifyRemove;

        float state = record.Durability;
        if (state == 0f)
        {
            // 原版 0x140378be6：+36 == 0.0 ⇒ 直接 goto 发帧出口（[5] 仍是预置的 0xFF）。
            return remove;
        }

        EffectRow? row = _effectTable.FindByItemIndex(itemIndex);

        if (subcode == activate)
        {
            if (row is not EffectRow onRow || state != ItemFamilyProtocol.EffectStateOff)
            {
                return remove;
            }

            if (session.Effects.IsGroupActive(onRow.Group))
            {
                _log.Info(
                    $"[EffectToggle] session {session.Id}: Group {onRow.Group} 已有活跃实例 ⇒ 拒（原版 jnz 出口）");
                return remove;
            }

            record.Durability = ItemFamilyProtocol.EffectStateOn;      // 原版先写 +36，再调 applier
            // ★ 2026-10-31 修 D5：Type==2 限时 —— 原生 v21 = time64 + 行+96（Value2 秒）。
            uint effectExpiry = 0u;
            if (onRow.Type == 2 && onRow.Value2 != -1)
            {
                effectExpiry = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + unchecked((uint)onRow.Value2);
            }

            bool applied = session.Effects.TryAllocate(
                onRow.Index,
                onRow.Group,
                ToByte(onRow.Save),
                ToByte(onRow.Type),
                ToByte(onRow.Flag),
                expiry: effectExpiry,
                values: [ToU16(onRow.Value1), ToU16(onRow.Value2), ToU16(onRow.Value3), ToU16(onRow.Value4)]);
            if (!applied)
            {
                // ★ 原版此处同样不回退、不改回帧字节（返回值被丢弃）⇒ 本方只记日志，不"修正"。
                _log.Warn(
                    $"[EffectToggle] session {session.Id}: 实例分配未成功（槽满/Index 越界）" +
                    "⇒ 原版亦照样写 +36 并回 0xFE（返回值在该调用点被丢弃），本方与原版同形");
            }

            return activate;
        }

        if (subcode != remove || row is not EffectRow offRow
            || state != ItemFamilyProtocol.EffectStateOn)
        {
            return remove;
        }

        if (!session.Effects.IsGroupActive(offRow.Group))
        {
            return remove;                                             // 原版 jz 出口：不摘、不改 +36
        }

        record.Durability = ItemFamilyProtocol.EffectStateOff;
        if (!session.Effects.Remove(offRow.Index))
        {
            _log.Warn(
                $"[EffectToggle] session {session.Id}: 实例摘除未命中 Index {offRow.Index}" +
                "（IsGroupActive 与 Remove 之间的判据缝隙，见取证档）");
        }

        return remove;
    }

    private static byte ToByte(int value) => value is >= 0 and <= byte.MaxValue ? (byte)value : (byte)0;

    private static ushort ToU16(int value) => value is >= 0 and <= ushort.MaxValue ? (ushort)value : (ushort)0;

    /// <summary>
    /// 金币袋累加的原版算术（一手 <c>sub_140395E60:442..448</c>，<b>逐形态照抄</b>）：
    /// <c>(int)f32 截断</c> → <b>零扩展</b>进 qword 相加 → ≥ 2e9 ⇒ 封顶；
    /// 否则按 <b>dword + 有符号 int（32 位回绕）</b>取值再零扩展存回。
    /// ⇒ 负数金额在原版会因零扩展越顶而**直接封到 2e9**（原版自带的怪癖，照抄不自作聪明修）。
    /// </summary>
    internal static long ApplyGoldBagAmount(long current, float rawAmount)
    {
        int add = (int)rawAmount;
        ulong wrappedSum = (ulong)current + (uint)add;
        if (wrappedSum >= (ulong)ItemFamilyProtocol.MoneyCap)
        {
            return ItemFamilyProtocol.MoneyCap;
        }

        return (uint)((uint)current + add);
    }

    /// <summary>
    /// 原版 <c>sub_140377D50</c> 的<b>前置四判</b>（三元组/召唤类路）。
    /// </summary>
    /// <returns><c>true</c> = 该路<b>已接管</b>此帧（原版自此无条件 <c>return 1</c>）
    /// ⇒ 调用方<b>不得</b>再发兜底帧。⚠ 接管不等于成功：成功支未接线（见
    /// <see cref="HandleItemEffectToggle"/> 的「未接线登记」），故本方接管时不发任何帧。</returns>
    private bool TryTakeSummonRefPath(ClientSession session, byte slot, byte subcode)
    {
        if (!ItemFamilyProtocol.IsInInnerToggleSlotRange(slot))
        {
            return false;                                       // 原版 0x140377d6b return 0
        }

        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null)
        {
            return false;
        }

        ushort itemIndex = inventory[slot].ItemIndex;
        if (ItemFamilyProtocol.IsExcludedFromSummonRef(itemIndex))
        {
            // 原版：这四个主码被踢出通用路，改走 sub_140378260（门 sess+180(word)==4，未取证）。
            return false;
        }

        if (!_itemTable.IsSummonClass(itemIndex))
        {
            return false;                                       // 门①：ItemGroup==20 ∧ KindA==79，或 KindA==46
        }

        if (subcode != ActiveSummonSlots.NotifyActivate && subcode != ActiveSummonSlots.NotifyRemove)
        {
            return false;                                       // 原版 0x140377e39 return 0
        }

        _log.Info(
            $"[EffectToggle] session {session.Id}: slot={slot} itemIndex=0x{itemIndex:X4} " +
            $"subcode=0x{subcode:X2} ⇒ 召唤类路已接管（原版自此不再发兜底帧）；" +
            "子路成功支未接线（需求属性门 / 消息表 902..905 / effect 实例数组未建模）⇒ 不发帧");
        return true;
    }

    /// <summary>
    /// 0x22 CGItemGetRecv（拾取）。
    ///
    /// <para>原版 <c>sub_140395E60</c> 的守卫/拒绝链顺序（一手伪码 + 取证档 §一）：
    /// 五重门 → <c>MAP_ITEM_RANGE</c>(帧[3..4] ≥ 300) → <b>CheckItemGive</b>(地图 344B 槽
    /// 门序：距离/状态/Owner 锁) → Relics/IsEventItem/Muun/Quest 诸段(未实装) →
    /// <b>Lua OnItemGet</b>(返回 0 = 拒) → 入包（<c>InventoryInsertItem</c>，失败 =
    /// 「inventory full」同款 22B 帧）→ 成功路径。</para>
    ///
    /// <para><b>本实装（2026-09-20，四前置全结案后接线）</b>：CheckItemGive（
    /// <see cref="MapGroundItems"/>）→ Lua 钩子（顺位已按原版修正到 CheckItemGive 之后）→
    /// 544B 表查宽高（<see cref="ItemTable"/>，表项无效 = 原版 +8 门 ⇒ full 拒帧同形）→
    /// <see cref="InventoryGrid.TryAllocate"/>（放不下 ⇒ 原版 full 拒帧）→
    /// 312B 落槽 → 地面墓碑（<see cref="MapGroundItems.MarkPicked"/>）→
    /// 22B 回帧（<c>[7..21]</c> = <see cref="ItemSlot.EncodeAppearance15"/>）→
    /// 槽 <c>+230 ≠ 0</c> 追加 12B 通知帧。</para>
    ///
    /// <para>未实装段（Relics 7391 全图特例 / IsEventItem 全局表 / Muun 表 /
    /// QuestWindows 钩子 / gObjSearchDuplicateItem）保持跳过 —— 只在命中特定物品时
    /// 才有观察面，登记在案不伪造。</para>
    /// </summary>
    private void HandleItemGet(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ItemFamilyProtocol.TryParseGet(packet, out ItemFamilyProtocol.GetRequest request))
        {
            _log.Warn($"[ItemGet] session {session.Id}: frame too short ({packet.Length}B)");
            return;
        }

        // ---- ★ P0 批 A（2026-10-17）：S21 新增的三道业务门，顺序与原版一致 ----
        // 证据：sub_140395E60 的 #1 DieRegen(+562) / #2 Interface(+1164) / #3 DuelSpectator(sub_14034FC50)
        // —— 这三条串在 S20 里一条都没有（S20 的 [ItemGet] 家族 0 条 reject）。
        // 拒绝动作 = 22 B 拒帧（原版 sub_14048E280(..., 22)），与下方 MAP_ITEM_RANGE 同形。
        // 入口五重门（索引/类型/状态/+30/+3432）在 HandleItemFamily 的 CanActInGame 已过，不重复。
        // 详见 _diff_s20_s21/0x22_S21守卫链_取证_2026-10-17.md §二。
        ItemGetGate gate = ItemGetGuards.Evaluate(session.DieRegen, session.InterfaceWord, session.IsDuelSpectator);
        if (gate != ItemGetGate.Pass)
        {
            _log.Info(
                $"[ItemGet][Reject] {session.AccountId}[{session.CharacterName}] " +
                $"{ItemGetGuards.Describe(gate)} (DieRegen={session.DieRegen}, " +
                $"InterfaceWord=0x{session.InterfaceWord:X}, spectator={session.IsDuelSpectator}) ⇒ 22B 拒帧");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        // ---- ★ R191：事务进行中两关（原生 sub_140395E60:173-197，顺序 CharacterRestore → PersonalShopReqDB）----
        //   ★ 位置订正：原码这两关在 **MAP_ITEM_RANGE 之前**、对合法索引也生效（R165 曾把它们嵌在越界分支里 ⇒
        //     合法拾取永不判）。本轮按原生位置**上移**，并把 CharacterRestore 的错误等价物换掉：
        //   · 原码判据 = `v9 = *(QWORD*)(obj+5696)`；`!v9 ⇒ 拒`；进 `v9+32` 临界区后 `*(BYTE*)v9 == 1 ⇒ 拒`。
        //     该对象是构造器 `sub_1403B8790` 分配的 **72 B 堆对象**（源表 `a3+600`，一手见表 §五之补二），
        //     活玩家一定非空 ⇒ 真正生效的是**对象内那一字节旗**。
        //   · 本仓不建模该对象，只留状态位 `session.RestoreTransactionInFlight`（默认 false = 无在途还原事务）；
        //     **不再**用进世界 0x40 的待回计数顶替 —— 那条扩展时序已随 D-42 收尾撤除（2026-11-06），
        //     且它与原版的还原事务对象本来就语义不同（R165 当年正因为这个错误代理而不敢上移，见本轮订正）。
        //   · PersonalShopReqDB 原码 = `v10 = *(QWORD*)(obj+5192)`；`!v10 || *(BYTE*)(v10+1) == 1 ⇒ 拒`，
        //     本仓等价物 = `IsAnyShopRequestPending`（注册/删除/档案三类在途），语义对得上。
        ItemGetTransactionGate txGate = ItemGetGuards.EvaluateTransactionGate(
            restorePending: session.RestoreTransactionInFlight,
            shopRequestPending: IsAnyShopRequestPending(session));
        if (txGate != ItemGetTransactionGate.Pass)
        {
            _log.Info(
                $"[ItemGet][Reject] [{session.AccountId}[{session.CharacterName}]] " +
                $"{ItemGetGuards.DescribeTransaction(txGate)}");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        if (ItemFamilyProtocol.IsGroundIndexOutOfRange(request.GroundIndex))
        {
            // 原版拒绝段 MAP_ITEM_RANGE：帧[3..4] 大端 u16 ≥ 0x12C(300)。
            _log.Info($"[ItemGet] session {session.Id}: groundIndex={request.GroundIndex} ≥ 300 ⇒ MAP_ITEM_RANGE reject");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        // 原版拒绝段 #7 CheckItemGive（sub_1403AF3C0 门序，地面物品模型取证 §三）：
        // 槽有效(IsItem) → LiveGive/State(PLAYING) → 距离 ≤2 → Owner 拾取锁(record+225 豁免)。
        // ★ 组旗互查（原版双方 +692 相等豁免）未取证 ⇒ sameGroupAsOwner=false（缺口登记）。
        MapGroundItems ground = GroundFor(session.MapNumber);
        uint nowMs = (uint)Environment.TickCount64;
        int playerX = session.Attributes?.PositionX ?? 0;
        int playerY = session.Attributes?.PositionY ?? 0;
        // ★ 2026-11-01 R162：把布尔门升成「七条原因」并按原生串形打日志
        //   （一手伪码 sub_1403AF3C0，见 docs/evidence/gs-s20s21-native-20261101/families/）。
        MapGroundItems.GroundItemReject reject = ground.TryCheckItemGive(
            request.GroundIndex, playerX, playerY, session.Id, sameGroupAsOwner: false, nowMs,
            out GroundItemMeta meta);
        if (reject != MapGroundItems.GroundItemReject.None)
        {
            string who = $"{session.AccountId}[{session.CharacterName}]";
            int dx = meta.X - playerX;
            int dy = meta.Y - playerY;
            _log.Info(reject switch
            {
                MapGroundItems.GroundItemReject.SlotRange =>
                    $"[CheckItemGive][Reject] [{who}] MAP_ITEM_RANGE failed index={request.GroundIndex}",
                MapGroundItems.GroundItemReject.ItemInvalid =>
                    $"[CheckItemGive][Reject] [{who}] IsItem()==0 index={request.GroundIndex}",
                MapGroundItems.GroundItemReject.LiveGive =>
                    $"[CheckItemGive][Reject] [{who}] m_Give={(meta.LiveGive >> 8) & 0xFF} m_Live={meta.LiveGive & 0xFF} " +
                    $"index={request.GroundIndex} ItemIndex={ground.Record(request.GroundIndex).ItemIndex}",
                MapGroundItems.GroundItemReject.NotPlaying =>
                    $"[CheckItemGive][Reject] [{who}] m_State={meta.State} (not PLAYING) " +
                    $"index={request.GroundIndex} ItemIndex={ground.Record(request.GroundIndex).ItemIndex}",
                MapGroundItems.GroundItemReject.Distance =>
                    $"[CheckItemGive][Reject] [{who}] Distance too far dx={dx} dy={dy} ItemPos({meta.X},{meta.Y}) " +
                    $"PlayerPos({playerX},{playerY}) index={request.GroundIndex}",
                MapGroundItems.GroundItemReject.LootTimer =>
                    $"[CheckItemGive][Reject] [{who}] Loot timer active OwnerIndex={meta.OwnerIndex} " +
                    $"LootTime={meta.LootUnlockAtMs} Now={nowMs} index={request.GroundIndex}",
                _ => $"[CheckItemGive][Reject] [{who}] index={request.GroundIndex}",
            });

            // 原码 Loot timer 支额外发一条 0x0D 提示（文案 260 经 sub_1403BBE00 → sub_1403EB490）。
            if (reject == MapGroundItems.GroundItemReject.LootTimer)
            {
                NotifyLootBlocked(session);
            }

            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        // ---- ★ R163：表依赖拒因两关（原生 sub_140395E60 L240-259，顺序在 CheckItemGive 之后、Lua 之前）----
        //   IsEventItem（KindB==11）与 IsMuunItem/IsMuunUtil（muun 表命中 ∨ KindB==12 ∧ KindA∈{0,67}）。
        //   命中原生各打一条 `[ItemGet][Reject] …` 并走同一 22B 拒帧；muun 表未装载时不启用表一半（防过度拒绝）。
        ItemSlot gateRecord = ground.Record(request.GroundIndex);
        ItemEntry? pickupEntry = _itemTable.Find(gateRecord.ItemIndex);
        ItemGetTableGate tableGate = ItemGetGuards.EvaluateTableGate(
            pickupEntry,
            muunTableLoaded: MuunInfoTable.Current.Count > 0,
            muunListed: MuunInfoTable.Current.IsListed(gateRecord.ItemIndex));
        if (tableGate != ItemGetTableGate.Pass)
        {
            _log.Info(tableGate == ItemGetTableGate.EventItem
                ? $"[ItemGet][Reject] [{session.AccountId}[{session.CharacterName}]] IsEventItem ItemIndex={gateRecord.ItemIndex}"
                : $"[ItemGet][Reject] [{session.AccountId}[{session.CharacterName}]] IsMuunItem/IsMuunUtil ItemIndex={gateRecord.ItemIndex}");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        // ---- ★ R164：QuestObjectiveItemCount 门（原生 sub_140395E60 L262-305，串 aItemgetRejectS_8）----
        //   Type==1 ∧ 状态位图匹配(RequireIndex/RequireState) ∧ 主码+等级相等 ∧ 职业列 ≠0 且 ≤ 等级+1
        //   ∧ Quantity ≤ 背包内同主码同等级数量 ⇒ 拒。数量腿用 sub_14038FE90 的等价物 CountByItem。
        ReadOnlySpan<byte> questBits = session.QuestState is { } qstate ? qstate : ReadOnlySpan<byte>.Empty;
        if (ItemGetGuards.BlocksQuestObjective(
                QuestObjectiveTable.Current,
                session.Inventory,
                session.InventoryLevel,
                questBits,
                session.Attributes?.Class ?? 0,
                session.Attributes?.Level ?? 0,
                gateRecord.ItemIndex,
                gateRecord.Level,
                _itemTable,
                out QuestObjectiveTable.QuestObjective? blockedObjective))
        {
            _log.Info(
                $"[ItemGet][Reject] [{session.AccountId}[{session.CharacterName}]] " +
                $"QuestObjectiveItemCount ItemIndex={gateRecord.ItemIndex} Level={gateRecord.Level} " +
                $"(Quest={blockedObjective!.RequireIndex} Need={blockedObjective.Quantity})");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        // ★ Slice-L3（2026-09-19）：原版拒绝链后段（#11）—— Lua OnItemGet 钩子。
        // ★ 语义（2026-09-20 一手伪码，sub_140395E60 L394-404）：原版读的是**裸返回值**，
        //   `if (!n0x12C_1)` ⇒ 裸 0 = 拒绝（日志 "[ItemGet][Reject] … returned false" + 失败帧）。
        // ★★ 判据方向订正（2026-09-20 深夜第九轮，用例 12/12 实机复证）：这里拿到的**不是裸值**，
        //   而是 LuaBridgeHost 的**归一值** —— ZeroConsumes 档把 裸0→1、裸1→0
        //   （LuaInterpreter.cs:816 → LuaBridgeHost.cs:371），而桥的约定是
        //   <c>0 = 放行 / 1 = 该钩子已接管（拦截或消费）</c>（LuaBridgeHost.cs:295/:297）。
        //   ⇒ 拒绝条件是 **== 1**，不是 == 0。旧写法把两套口径混用，判定**恒为拒绝**，
        //   是 0x22 成功路径在生产不可达的第二条阻断（第一条见 §二十二 的 tick 缺驱动）。
        //   原版侧同样自洽：ScriptCore.lua 无 handler 时 return 1（放行）⇒ 归一 0 ⇒ 放行。
        // ★ Slice-6A（2026-10-12）：itemObj 已接 —— 原版传的是**地面物品记录**，
        //   见 MakeGroundItem 的注释（原「⚠ itemObj 传 null —— 物品对象模型未建」已作废）。
        GameObjectItem? groundItem = MakeGroundItem(ground, request.GroundIndex);
        int luaVerdict = _lua.OnItemGetHook(
            session.Id,
            request.GroundIndex,
            groundItem is null ? null : _lua.WrapItem(session.Id, groundItem));
        if (luaVerdict != 0)
        {
            _log.Info(
                $"[ItemGet] session {session.Id}: groundIndex={request.GroundIndex} " +
                $"LuaManager.OnItemGet 归一判据 = {luaVerdict}（已接管/消费）⇒ 回 22B 拒帧");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        // ---- ★ R164：Duplicate ring 门（原生 sub_140395E60 L356-374，串 aItemgetRejectS_12）----
        //   6676 且等级≠0 ⇒ 跳过；6676（等级 0）或 6694 ⇒ 背包内已有同主码同等级 ⇒ 拒。
        int ownedRing = session.Inventory is { } ringInv
            ? InventoryLedger.CountByItem(ringInv, session.InventoryLevel, gateRecord.ItemIndex, gateRecord.Level, _itemTable)
            : 0;
        if (ItemGetGuards.BlocksDuplicateRing(gateRecord.ItemIndex, gateRecord.Level, ownedRing))
        {
            _log.Info(
                $"[ItemGet][Reject] [{session.AccountId}[{session.CharacterName}]] " +
                $"Duplicate ring rejected ItemIndex={gateRecord.ItemIndex} Level={gateRecord.Level}");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGetReply());
            return;
        }

        // ---- ★ 金币袋分支（7183）—— Money@216 的第一条实装资金流（2026-09-21 第二十四轮）----
        // 一手 sub_140395E60:436..455：判 7183 ⇒ 地面槽打墓碑（+370=256/+372=8，与 MarkPicked 同形）
        // ⇒ 金币 += (int)记录+136(f32)（封顶 2e9，见 ApplyGoldBagAmount 的原版算术）⇒
        // 回帧 [3]=0xFE + [7..10]=金币大端 u32，**跳过入包**。
        // ⚠ 金额源头 = 怪物掉落的记录生成（未建模）—— 背包/商店来源的记录 +136 恒 0（解码器不写该列），
        // 原版同样如此 ⇒ 分支忠实，数值面挂账（总账 §三十七）。
        ItemSlot record = ground.Record(request.GroundIndex);
        if (record.ItemIndex == ItemFamilyProtocol.GoldBagItemIndex)
        {
            float rawAmount = record.GetSingle(136);
            long newMoney = ApplyGoldBagAmount(session.Money, rawAmount);
            session.Money = newMoney;
            ground.MarkPicked(request.GroundIndex);
            _log.Info(
                $"[ItemGet] session {session.Id}: groundIndex={request.GroundIndex} item=7183(金币袋) " +
                $"+{(int)rawAmount} ⇒ Money {newMoney} ⇒ 回 22B 金币袋帧（[3]=0xFE）");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildGetReplyGoldBag(packet[CgCodeOffset + 1], packet[CgCodeOffset + 2], (uint)newMoney));
            return;
        }

        // ---- 成功路径（原版 sub_140395E60 L563+ 锚点序列；record 已在金币袋分支前取好）----

        // 544B 表 +8 门（原版 391710 内联）：表项无效 ⇒ 入包失败 ⇒ full 拒帧同形。
        if (!_itemTable.TryGetSize(record.ItemIndex, out int width, out int height))
        {
            _log.Warn(
                $"[ItemGet] session {session.Id}: groundIndex={request.GroundIndex} " +
                $"itemIndex=0x{record.ItemIndex:X4} 不在 544B 物品表 ⇒ 视同 InventoryInsertItem failed ⇒ 22B 拒帧");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildGetReply(
                    echoFrame3: (byte)(request.GroundIndex >> 8), echoFrame4: (byte)request.GroundIndex));
            return;
        }

        // InventoryInsertItem（原版 sub_140391710）：按扩展等级扫网格 → 试占 →
        // 312B 落槽 → 写占用；返回 0xFF = inventory full（客户端帧中同值）。
        int slot = session.Grid.TryAllocate(width, height, session.InventoryLevel);
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null || slot < 0)
        {
            _log.Info(
                $"[ItemGet] session {session.Id}: groundIndex={request.GroundIndex} " +
                $"尺寸 {width}×{height} 网格放不下 ⇒ InventoryInsertItem failed (inventory full) ⇒ 22B 拒帧");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildGetReply(
                    echoFrame3: (byte)(request.GroundIndex >> 8), echoFrame4: (byte)request.GroundIndex));
            return;
        }

        // 312B 整拷落槽（原版 391710 的 12×OWORD 拷贝链，CopyFrom 逐字节等价）。
        inventory[slot].CopyFrom(record.Raw);

        // 地面槽墓碑（原版 +370 = 256 / +372 = 8）—— 释放由 tick 状态机 case 7 执行。
        ground.MarkPicked(request.GroundIndex);

        // 22B 回帧（原版成/拒同帧同长；成功时 [7..21] 由 sub_140392DA0 填物品外观）。
        _luaInterp?.QuestState.RecordItemAcquired(session.Id, _objectTable?.GetUser(session.Id),
            record.ItemIndex >> 9, record.ItemIndex & 511, record.Level, record.Flag200,
            option: record.Flag202, excellent: record.Flag203);
        // ★ [3] = 背包槽号（2026-09-20 一手订正）：原版 0x1403968d9 把 InventoryInsertItem
        //   的返回值写进 v89[3]，紧跟 `if (v89[3] == 0xFF)` 判满 ⇒ 0xFF 是 full/拒绝码，
        //   不是成功帧的取值。此前写死成帧头常量的一部分，客户端拿不到落槽。
        byte[] reply = ItemFamilyProtocol.BuildGetReply(
            (byte)slot,
            record.EncodeAppearance15(),
            (byte)(request.GroundIndex >> 8),
            (byte)request.GroundIndex);
        _ = SendToClientAsync(session, reply);

        // 原版 sub_14041FCA0 后处理未展开（登记）；槽 +230 ≠ 0 ⇒ 附加 12B 通知帧
        // （原版 315755713 = C1 0C D2 12）。★ 2026-09-20 第十一轮整帧实装（一手反汇编
        // 0x140396968..0x140396995）：[4..5] = 槽记录 +6 物品主码 · [6..7] = 背包槽
        // （= 上面 22B 帧的 [3]，同源）· [8..11] = 槽记录 +232 的低 dword。
        if (record.GetByte(230) != 0)
        {
            _ = SendToClientAsync(session,
                ItemFamilyProtocol.BuildExtraNotify(record.ItemIndex, (byte)slot, record.GetDword(232)));
        }

        _log.Info(
            $"[ItemGet] session {session.Id}: groundIndex={request.GroundIndex} " +
            $"item=0x{record.ItemIndex:X4} ({width}×{height}) ⇒ 入包槽 {slot}，22B 成功帧已发");
    }

    /// <summary>
    /// 0x23 CGItemDropRecv（丢弃）。
    ///
    /// <para>原版 <c>sub_140396E60</c> 的两层行为（<b>一手伪码</b>，见
    /// <c>docs/物品族回帧常量_2026-09-18.md</c> §3.5）：</para>
    /// <list type="bullet">
    /// <item>五重门失败 ⇒ 裸 <c>return 0</c>（已由 <see cref="HandleItemFamily"/> 处理）；</item>
    /// <item>业务层拒绝 ⇒ <c>goto LABEL_19 → LABEL_20</c>，发 <c>C1 05 CB 00 ⟨源槽⟩</c> 后 <c>return 0</c>。</item>
    /// </list>
    /// <para>本重写版实装：槽号拒绝区（<c>[0xCC,0xEB]</c> 与 <c>≥0xEF</c>）与「槽占用检查」两步；
    /// 后者的检查还没接上已装载的账本 ⇒ 走拒绝帧。**不伪造成功**。</para>
    /// </summary>
    private void HandleItemDrop(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ItemFamilyProtocol.TryParseDrop(packet, out ItemFamilyProtocol.DropRequest request))
        {
            _log.Warn($"[ItemDrop] session {session.Id}: frame too short ({packet.Length}B)");
            return;
        }

        if (ItemFamilyProtocol.IsRejectedDropSlot(request.SourceSlot))
        {
            // 原版判据：(u8)(slot+52) <= 0x1F 或 slot >= 0xEF ⇒ 拒（解得 slot ∈ [0xCC,0xEB]）。
            _log.Info(
                $"[ItemDrop] session {session.Id}: slot={request.SourceSlot} (0x{request.SourceSlot:X2}) " +
                "落在拒绝区 [0xCC,0xEB] ∪ [0xEF,0xFF] ⇒ 回 5B 拒绝帧");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildDropReply(false, request.SourceSlot));
            return;
        }

        // ★ 2026-10-31 修 A24：原生 sub_140396E60 前置三关（一手伪码 :70..80）——
        //   DieRegen(+562) / Interface(+1164) & 3 且非 0xC0 族 / 决斗观战者(sub_14034FC50)
        //   均 → LABEL_19/20，回 5B 拒绝帧 `C1 05 CB 00 ⟨槽⟩`。
        if (session.DieRegen != 0
            || ((session.InterfaceWord & 3) != 0 && (session.InterfaceWord & 0xFFC0) != 0xC0)
            || session.IsDuelSpectator)
        {
            _log.Info(
                $"[ItemDrop] session {session.Id}: slot={request.SourceSlot} DieRegen={session.DieRegen} " +
                $"InterfaceWord=0x{session.InterfaceWord:X} spectator={session.IsDuelSpectator} ⇒ 5B 拒绝帧");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildDropReply(false, request.SourceSlot));
            return;
        }

        // ★ Slice-L3（2026-09-19）：槽号拒绝区之外，调 Lua OnItemDrop 钩子。
        // 原版位置：sub_140396E60 在拒绝段之后、槽占用检查之前装配实参调钩子。
        // ★★ 2026-11-01 订正：实参是 5 个（旧账「3 个」把 sol2 的逆序栈槽当成了实参顺序）——
        //     逻辑序 = (aIndex, 源槽=帧[5], X=帧[3], Y=帧[4], itemObj)。证据见 LuaHook 类文档。
        //   返回值仍**不改变引擎走向**（语义未仲裁，`_ = dropVerdict` 照旧）。
        GameObjectItem? sourceItem = MakeInventoryItem(session, request.SourceSlot);
        int dropVerdict = _lua.OnItemDropHook(
            session.Id,
            request.SourceSlot,
            request.TargetX,
            request.TargetY,
            sourceItem is null ? null : _lua.WrapItem(session.Id, sourceItem));
        _ = dropVerdict;

        // ★ 第一百零三轮修 §四-40⑥：从「读源槽」到「清源槽」整段进会话动作锁 ——
        //   这段是 读-判-写（防复制门查全背包 → 落地占槽 → 扣槽），原版单主循环天然串行，
        //   重写版的 Lua 线程（InjectItemDrop 直调本路）与该会话接收线程可并发进同一段。
        //   ⚠ 钩子调用刻意留在锁**外**：持锁进 Lua = 「Lua 持门等本锁 ∧ 本线程持锁等门」成环。
        lock (session.ActionSync)
        {
            DropTailInsideActionGate(session, request);
        }
    }

    /// <summary>
    /// <see cref="HandleItemDrop"/> 的变更尾段 —— <b>全程在 <c>session.ActionSync</c> 内</b>由调用方持锁。
    /// <para>★ 本方法内<b>绝不</b>得出现任何 Lua 入口（<c>_lua.*</c> / <c>_luaInterp.*</c>）——
    /// 锁序不变式 <c>Lua 执行门 → ActionSync → MapGroundItems 实例锁</c> 单向，见
    /// <see cref="ClientSession.ActionSync"/>。</para>
    /// </summary>
    private void DropTailInsideActionGate(ClientSession session, ItemFamilyProtocol.DropRequest request)
    {
        // ★ 四件前置①（2026-09-20 实装）：源槽有效性 + 防复制门（原版 sub_1404AED80）。
        // 原版两态（逐条对齐，见 docs/地面物品模型取证_2026-09-20.md §七-①）：
        //   ① 源槽记录 +6 无效（空槽/越界）⇒ LABEL_19 ⇒ 回 5B 拒绝帧 C1 05 CB；
        //   ② 防复制门失败（同 Serial 第 2 处命中）⇒ **裸 return 0，不回任何帧**。
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null)
        {
            // 五重门（CanActInGame）已过 ⇒ 理论不可达；防御性拒绝帧（与旧路径一致）。
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildDropReply(false, request.SourceSlot));
            return;
        }

        ItemSlot sourceRecord = inventory[request.SourceSlot];
        if (sourceRecord.ItemIndex > DuplicateItemGuard.ItemIndexMax)
        {
            // 原版 L108：*(WORD*)(记录+6) > 0x2BFF ⇒ LABEL_19（业务层拒绝，发帧）。
            _log.Info(
                $"[ItemDrop] session {session.Id}: slot={request.SourceSlot} 记录无效 " +
                $"(itemIndex=0x{sourceRecord.ItemIndex:X4}) ⇒ LABEL_19 回 5B 拒绝帧");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildDropReply(false, request.SourceSlot));
            return;
        }

        // 已持本人 ActionSync；只读并发注册表，绝不反取 _tradeLifecycleSync。
        TradeSession? ownTrade = _tradeSessions.FindByParticipant(session.Id);
        if (DuplicateItemGuard.HasDuplicate(inventory, sourceRecord.Serial,
                ownTrade is null ? null : BoxOf(ownTrade, session.Id),
                s => PersonalShopDuplicateHits(session, s)))
        {
            // 原版 L110-111：防复制门失败 ⇒ return 0（不回物品族帧）；
            // ★ 2026-10-31 订正：原版在门内 L88-90 另发 0x0D 提示（sub_1403BBE00(482)+sub_1403EB490），
            //   旧登记「消息 482 未发」不成立 —— 现按原版发该提示帧。
            if (BuildDuplicateItemNotice() is { } duplicateNotice)
            {
                _ = SendToClientAsync(session, duplicateNotice);
            }

            _log.Warn(
                $"[ItemDrop] session {session.Id}: slot={request.SourceSlot} " +
                $"serial=0x{sourceRecord.Serial:X8} 防复制门命中（同 Serial ≥2 处）⇒ 裸 return + 482 提示帧");
            return;
        }

        // ★ 2026-10-31 修 A24：原生 `if ( *((_BYTE *)v16 + 230) ) goto LABEL_19;`（一手 :155）
        //   —— +230 影子/任务锁定槽不得丢弃，回 5B 拒绝帧。
        if (sourceRecord.GetByte(230) != 0)
        {
            _log.Info(
                $"[ItemDrop] session {session.Id}: slot={request.SourceSlot} +230={sourceRecord.GetByte(230)} " +
                "（影子/锁定槽）⇒ LABEL_19 5B 拒绝帧");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildDropReply(false, request.SourceSlot));
            return;
        }

        // ★ 四件前置③ 实装(2026-09-20):落地 → 扣源槽(含三元组联动)→ 5B 成功帧。
        // 原版成功尾链(sub_140396E60 L274..310):sub_1403AF020 落地 → 成功 ⇒
        // sub_140391CB0 扣背包(开头即三元组比对)→ LABEL_98 发 5B → sub_140393B50 通知;
        // 落地失败 ⇒ goto LABEL_20(回拒帧)。⚠ 全局表特例分支(召唤卷轴 7231/7267/7196/6676)
        // 未实装 —— 命中物品会走普通落地,行为偏差已登记(全局表未取证)。
        MapGroundItems ground = GroundFor(session.MapNumber);
        uint nowMs = (uint)Environment.TickCount64;
        int groundSlot = ground.TryInsert(sourceRecord, request.TargetX, request.TargetY, session.Id, nowMs,
            _config.ItemDropTime, ownerIdentity: session);
        if (groundSlot < 0)
        {
            // 原版落地失败 ⇒ LABEL_20 回拒帧(总账警告的「假实装」红线由此天然满足)。
            _log.Warn(
                $"[ItemDrop] session {session.Id}: slot={request.SourceSlot} at ({request.TargetX},{request.TargetY}) " +
                "落地失败(槽满/坐标门)⇒ 回 5B 拒绝帧 C1 05 CB 00");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildDropReply(false, request.SourceSlot));
            return;
        }

        // 扣源槽 —— 原版 sub_140391CB0:★ 开头先做三元组比对(四件前置②联动),
        // 命中 ⇒ 清组状态;6B 通知帧(子码 255)未实装(字节域未取证)——决策点留日志。
        if (session.SummonRefs.ClearReferenceForSlot(request.SourceSlot, out int removedGroup))
        {
            _log.Info(
                $"[ItemDrop] session {session.Id}: 扣槽联动 —— 三元组组 {removedGroup} 引用清空 " +
                "(原版此处另发 6B 子码 255 通知,未实装)");
        }

        // ★ Grid.Release 接线（2026-09-20，总账 §二十三.5 头号开账）：
        // 原版 sub_140391CB0（扣背包）在清槽**之前**调 sub_1403911A0(…,0xFF) 释放网格占区
        // （一手反汇编 0x140391d5b；分支判据 slot ∉ [0,11] ∪ [236,238] 才释放）。
        // 此前托管版只清账本、不清网格 ⇒ 网格「只进不出」，长期把背包撑成 inventory full
        // （集成用例 ⑧ 已实机复现：第二轮拾取落到槽 13 而非 12）。
        // ⚠ 宽高由 ReleaseByRecord 内部按槽记录主码查 544B 表取 —— 与原版同形。
        session.Grid.ReleaseByRecord(request.SourceSlot, sourceRecord, _itemTable, _log.Warn);
        inventory[request.SourceSlot] = ItemSlot.CreateCleared();
        InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
        _log.Info(
            $"[ItemDrop] session {session.Id}: slot={request.SourceSlot} 已落地 groundSlot={groundSlot} " +
            $"map={session.MapNumber} ({request.TargetX},{request.TargetY}) ⇒ 回 5B 成功帧 + " +
            "广播 sub_140393B50 未展开(登记)");
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildDropReply(true, request.SourceSlot));
    }

    /// <summary>
    /// 0x26 CGItemUseRecv（使用）。
    ///
    /// <para>原版 <c>sub_1403995A0</c>：五重门 + 反影子物品闸 → 守卫过后**立刻**回 24B 受理帧
    /// <c>C1 18 37 FD</c> → 之后按**背包槽内物品主码**（312B/槽，槽 <c>+6</c>，u16 ≤ 0x2BFF）
    /// 二级分发几十路 → 通用成功 <c>C1 05 28 ⟨源槽⟩ 01</c>（5B）· 通用失败 = 静默。</para>
    ///
    /// <para><b>本实装（2026-09-18 晚）</b>：守卫过 ⇒ 发 24B 受理帧 ⇒ 走<b>兜底链</b>
    /// （<see cref="CustomJewelTable.ProcessFallback"/>）：宝石表命中 → 应用 + 消耗源槽
    /// （5B 清空 / 8B 扣减帧）；未命中 → 静默（与原版「通用失败」等价）。
    /// 果实6671另走 HandleFruitUse（加/减点与整件消耗）；其余二级分支仍查取证底稿 §三。</para>
    /// </summary>
    private void HandleItemUse(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ItemFamilyProtocol.TryParseUse(packet, out ItemFamilyProtocol.UseRequest request))
        {
            _log.Warn($"[ItemUse] session {session.Id}: frame too short ({packet.Length}B)");
            return;
        }

        byte[] accept = ItemFamilyProtocol.BuildUseAccept(session.SessFloat0xFC, session.SessInt0x170);
        _log.Info(
            $"[ItemUse] session {session.Id}: source={request.SourceSlot} target={request.TargetSlot} " +
            $"flag=0x{request.Flag:X2} ⇒ 回 24B 受理帧 C1 18 37 FD");
        _ = SendToClientAsync(session, accept);

        // No Lua calls under ActionSync: serialize the jewel read/apply/consume
        // with drops, moves and character saves, which share the same inventory.
        lock (session.ActionSync)
        {
            HandleItemUseInsideActionGate(session, request);
        }
    }

    private void HandleItemUseInsideActionGate(ClientSession session, ItemFamilyProtocol.UseRequest request)
    {
        if (session.Inventory is { } inventory
            && CustomJewelTable.IsUsableFallbackSlot(request.SourceSlot)
            && inventory[request.SourceSlot].ItemIndex == FruitUseFlow.ItemIndex)
        {
            HandleFruitUse(session, request, inventory);
            return;
        }
        // 兜底链（docs/CGItemUse_0x26取证_2026-09-18.md §三 3.1 尾部 + §四）：
        // ① 脚本/注册表处理器（sub_1402AA5F0 i_6 红黑树 / sub_1404C3F20）—— 重写版无 Lua 面 ⇒ 恒不命中（登记）；
        // ② sub_1403354E0 宝石表命中 → sub_1403FF4A0 应用 → sub_140393E20 消耗源槽 1 个（5B/8B 回帧）；
        // ③ 未命中 → 技能树兜底（sub_140352EA0 系，未实装）⇒ 原版「通用失败 = 静默」收口。
        // ★ 2026-09-20：把 _itemTable 传进兜底链 —— 消耗清空源槽时要按主码取宽高释放网格占格
        //   （原版 sub_140393E20 → sub_140391CB0 → sub_1403911A0(…,0xFF)，一手反汇编 0x140393ec3）。
        CustomJewelTable.ProcessFallback(
            _jewelTable, session, request, _log, frame => _ = SendToClientAsync(session, frame),
            rng: null, itemTable: _itemTable);
    }

    private void HandleFruitUse(ClientSession session, ItemFamilyProtocol.UseRequest request, ItemSlot[] inventory)
    {
        if (!session.CanActInGame() || session.Attributes is not { } attrs
            || session.DieRegen != 0 || session.RestoreTransactionInFlight || IsAnyShopRequestPending(session)
            || (session.InterfaceWord & 3) != 0 && (session.InterfaceWord & 0xFFC0) != 0xC0
            || request.SourceSlot == request.TargetSlot) return;
        ItemSlot source = inventory[request.SourceSlot];
        bool targetInBag = request.TargetSlot is >= 12 and < 239;
        if (source.Flag230 == 1 && targetInBag) return; // native period-item transfer branch
        TradeSession? trade = _tradeSessions.FindByParticipant(session.Id);
        bool Duplicate(uint serial) => DuplicateItemGuard.HasDuplicate(inventory, serial,
            trade is null ? null : BoxOf(trade, session.Id), s => PersonalShopDuplicateHits(session, s));
        if (Duplicate(source.Serial) || targetInBag && Duplicate(inventory[request.TargetSlot].Serial))
        {
            if (BuildDuplicateItemNotice() is { } notice) _ = SendToClientAsync(session, notice);
            return;
        }
        FruitUseFlow.Result result = FruitUseFlow.Execute(attrs, inventory, source.Level,
            request.Flag != 0, session.AccountLevel, _config, _defaultClassInfo);
        _ = SendToClientAsync(session, result.Reply);
        if (result.Changed)
        {
            CharacterRecalc.Recalculate(attrs, inventory, go: _objectTable?.GetUser(session.Id), itemTable: _itemTable);
            _ = SendToClientAsync(session, CharacterRecalc.BuildRecalcNotifyFrame(attrs));
        }
        if (!result.Consume) return;
        // Native LABEL_156 deletes the whole item even on a probability failure.
        session.Grid.ReleaseByRecord(request.SourceSlot, source, _itemTable, w => _log.Warn(w));
        source.ClearInPlace();
        InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
        if (session.SummonRefs.ClearReferenceForSlot(request.SourceSlot, out _))
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildSummonRefNotify(request.SourceSlot, ActiveSummonSlots.NotifyRemove));
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildUseSuccess(request.SourceSlot));
    }

    /// <summary>
    /// 0x24 CGItemMoveRecv（移动）—— 决策骨架 + <b>背包→背包成功支</b>。
    ///
    /// <para>一手 <c>sub_140397580</c>（45KB，七种存储 × 各执行器）全文取证。★ <b>2026-10-26
    /// G-22 第一批订正</b>：旧注释（第二十二轮）所称「sFlag==0 无执行分支、落到 Unk Metod」
    /// 是<b>误读</b> —— 分发器对 <c>sFlag==0 ∧ tFlag==0</c> 在反作弊旗未置位时直接调
    /// <c>sub_140394300</c>（背包→背包执行器，本刀以 <see cref="ItemMoveExecutor"/> 复刻）；
    /// <c>[ItemMove Unk Metod]</c> 只对真正未知的旗组合触发。原「悬案」撤销。</para>
    /// <list type="bullet">
    /// <item><b>帧层</b>：sFlag[3] · u16 源槽[4..5] · tFlag[21] · u16 目标槽[22..23]；
    /// [6..20] 的 15B 客户端物品信息原版<b>从不读取</b>（S21 已退化为捎带载荷）。</item>
    /// <item><b>mover 回帧（24B <c>C3 18 4B</c>）</b>：「槽 ⟨X⟩ 现在装着 ⟨Y⟩」——
    /// 拒 = 源槽 + 源记录外观；成 = 目标槽 + 新内容（<see cref="ItemFamilyProtocol.ReplyMoveSelf"/>）。</item>
    /// <item><b>sFlag==0 ∧ tFlag==0（背包→背包）</b>：<see cref="ItemMoveExecutor"/> 全门序执行；
    /// 成功后目标槽 <c>+230≠0</c> ⇒ 追加 12B 时效物品通知（原版 <c>315755713</c> 支）。</item>
    /// <item><b>sFlag==0 ∧ tFlag==1（背包→交易窗）</b>：原版 <c>sub_140395260</c>；本轮已实装，
    /// 走 <see cref="HandleTradeBoxItemMove"/>（交易会话与 <c>+1164</c> 状态位门）。</item>
    /// <item><b>sFlag==1 ∧ tFlag==0（交易窗→背包）</b>：原版 <c>sub_140394870</c>；本轮已实装。
    /// ★ 2026-10-27 旗表订正：旧注记把旗 1 记成「装备位」是误标 —— 一手 <c>sub_1404EAA90</c>
    /// 证明 <c>+1192</c> 是交易窗；装备位是背包槽 0..11（走 sFlag==0 ∧ tFlag==0）。</item>
    /// <item><b>sFlag==0 ∧ tFlag==2（背包→仓库）</b>：★ 2026-10-29 P0-6 已实装 ——
    /// 原版 <c>sub_140395740</c>，走 <see cref="WarehouseMoveExecutor.TryStore"/>
    /// （240 槽 + <c>+1164</c> 三段门 + 栅格 <c>sub_1403928B0</c>）。</item>
    /// <item><b>sFlag==2 ∧ tFlag∈{0,2}（仓库→背包 / 仓内移动）</b>：已实装 ——
    /// <c>sub_140394B80</c>（含 <c>sub_1404B9DF0</c> 手续费与 <c>C1 0C B7 01</c> 回帧）与分发器内联
    /// <c>2↔2</c> 支，见 <see cref="WarehouseMoveExecutor"/>。</item>
    /// <item><b>其余跨容器（合成容器 +1248 / 缪恩 +1320 / 特殊 +1288 / 29↔29）</b>：原版有执行器，
    /// 本仓未建模 ⇒ 回 24B 拒绝帧，<b>不伪造成功</b>。</item>
    /// </list>
    ///
    /// <para>⚠ 未实装登记：① 合成容器（+1248）/缪恩（+1320）/特殊（+1288）/商店（+5192）与
    /// 29↔29 的存储表与执行器 ⇒ 这些 X→背包的成功路径仍为零（G-22 后续批次）；② 26B 视口广播
    /// <c>C1 1A A0 15</c>（原版每次回复后发，本仓无视口模型 ⇒ 构造器只进金标/自检）；
    /// ③ 成功钩子 <c>sub_14024CC00</c>（容器映射 0/1/2/3）与 <c>+659</c> 脏标子系统未接线；
    /// ④ 26B 广播源 <c>sess+1077..1096</c> 20B 语义未定名。
    /// <para>★ 2026-10-27：交易窗（旗 1）与 <c>+1164</c> 状态字已建模，见
    /// <see cref="HandleTradeBoxItemMove"/>；装备位（背包槽 0..11）的背包内移动仍走
    /// <see cref="ItemMoveExecutor"/>，不受旗 1 影响。</para>
    /// </summary>
    private void HandleItemMove(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ItemFamilyProtocol.TryParseMove(packet, out ItemFamilyProtocol.MoveRequest request))
        {
            // 原版对帧长无门（信任分发器缓冲），短帧会越界读 —— 重写版显式裸丢（已知偏差）。
            _log.Warn(
                $"[ItemMove] session {session.Id}: frame {packet.Length}B < " +
                $"{ItemFamilyProtocol.MoveFrameMinimumLength}B ⇒ 裸丢（原版此处不设防，登记偏差）");
            return;
        }

        // ★ 交易窗支必须**先**离开 session.ActionSync：交易移动要按
        //   _tradeLifecycleSync → 双方 ActionSync（ID 升序）取锁，反序会成环。
        if (request.SourceFlag == ItemFamilyProtocol.MoveStorageTrade
            || request.TargetFlag == ItemFamilyProtocol.MoveStorageTrade)
        {
            HandleTradeBoxItemMove(session, request);
            return;
        }

        lock (session.ActionSync)
        {
            HandleItemMoveInsideActionGate(session, request);
        }
    }

    /// <summary>
    /// 0x24 的读-判-写尾段 —— 全程在 <see cref="ClientSession.ActionSync"/> 内由调用方持锁。
    /// 锁序不变式与 <see cref="HandleItemDrop"/> 相同：Lua 执行门 → ActionSync → 网格/背包。
    /// </summary>
    private void HandleItemMoveInsideActionGate(ClientSession session, ItemFamilyProtocol.MoveRequest request)
    {
        // ---- 源侧记录外观（原版进函数即把回帧 [8..22] 按源表记录填好：sub_140392DA0(源表+312*源槽)）----
        bool sourceModeled = request.SourceFlag == ItemFamilyProtocol.MoveStorageInventory;
        ItemSlot[]? inventory = session.Inventory;
        ReadOnlySpan<byte> appearance15 = default;
        if (sourceModeled
            && !ItemFamilyProtocol.IsInventorySourceSlotOutOfRange(request.SourceSlot)
            && inventory is not null)
        {
            appearance15 = inventory[request.SourceSlot].EncodeAppearance15();
        }
        else if (request.SourceFlag == ItemFamilyProtocol.MoveStorageWarehouse
            && _warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? warehouseSource)
            && request.SourceSlot < WarehouseProtocol.ItemCount)
        {
            appearance15 = warehouseSource.Slots[request.SourceSlot].EncodeAppearance15();
        }

        // ---- 0x24 旗 2：仓库取放（sub_140395740 / sub_140394B80 / 旗 2↔2）----
        if (sourceModeled && request.TargetFlag == ItemFamilyProtocol.MoveStorageWarehouse)
        {
            if (TryWarehouseStore(session, request)) return;
            _log.Info(
                $"[ItemMove] session {session.Id}: sFlag=0 tFlag=2 src={request.SourceSlot} tgt={request.TargetSlot} " +
                "⇒ 仓库存入拒绝（仓库未装载/槽域/扩展仓/时效物品/防复制/目标槽或栅格门之一）⇒ 24B 拒绝帧");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, request.SourceSlot, appearance15));
            return;
        }

        if (request.SourceFlag == ItemFamilyProtocol.MoveStorageWarehouse)
        {
            if (request.TargetFlag is ItemFamilyProtocol.MoveStorageInventory or ItemFamilyProtocol.MoveStorageWarehouse
                && TryWarehouseTake(session, request))
            {
                return;
            }
            _log.Warn(
                $"[ItemMove] session {session.Id}: sFlag=2 tFlag=0x{request.TargetFlag:X2} " +
                $"src={request.SourceSlot} tgt={request.TargetSlot} ⇒ 仓库取出/仓内移动拒绝" +
                "（仓库未装载/锁/槽域/扩展仓/手续费/防复制/目标槽或栅格门之一）⇒ 24B 拒绝帧");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, request.SourceSlot, appearance15));
            return;
        }

        // ---- sFlag==0 ∧ tFlag==0：背包→背包执行器（sub_140394300 ⇒ ItemMoveExecutor）----
        if (sourceModeled && request.TargetFlag == ItemFamilyProtocol.MoveStorageInventory)
        {
            // ActionSync 内只读并发注册表；不反取交易生命周期锁。
            TradeSession? ownTrade = _tradeSessions.FindByParticipant(session.Id);
            InventoryMoveStatus status = ItemMoveExecutor.MoveInventoryToInventory(
                session, request.SourceSlot, request.TargetSlot, _itemTable,
                frame => _ = SendToClientAsync(session, frame),
                info: message => _log.Info(message),
                warn: message => _log.Warn(message),
                ownTradeBox: ownTrade is null ? null : BoxOf(ownTrade, session.Id),
                extraDupHits: s => PersonalShopDuplicateHits(session, s),
                duplicateNotice: BuildDuplicateItemNotice(),
                requestCreate: drop => SubmitInventoryCreate(session, drop));

            if (status is InventoryMoveStatus.Moved or InventoryMoveStatus.MergedSourceEmpty)
            {
                // LABEL_134/LABEL_195 成功形态：[4]=tFlag(0)、[6..7]=目标槽、[8..22]=目标槽外观
                //（sub_140392DA0(背包+312*目标槽)；合并清空支外观=合并后的目标堆叠）。
                _ = SendToClientAsync(
                    session,
                    ItemFamilyProtocol.BuildMoveReply(
                        ItemFamilyProtocol.MoveStorageInventory,
                        request.TargetSlot,
                        inventory![request.TargetSlot].EncodeAppearance15()));

                // 原版 :1450..1463：tFlag==0 且目标记录 +230≠0 ⇒ 12B 时效物品通知
                //（315755713 = C1 0C D2 12；[4..5]=主码、[6..7]=槽、[8..11]=+232 低 dword）。
                if (inventory[request.TargetSlot].GetByte(230) != 0)
                {
                    _ = SendToClientAsync(
                        session,
                        ItemFamilyProtocol.BuildExtraNotify(
                            inventory[request.TargetSlot].ItemIndex,
                            (byte)request.TargetSlot,
                            inventory[request.TargetSlot].GetDword(232)));
                }

                // 装备槽：原版 sub_140393B50 对源/目标各跑一次重算；本仓以
                // CharacterRecalc + 52B C1 34 55 57 回调，聚合 Add[] 的消费缺口仍按 §四-23 登记。
                RecalculateEquipmentAfterMove(session, request.SourceSlot, request.TargetSlot);

                return;
            }

            // 拒绝形态（含「合并已发生但源有余量」：8B 数量帧已由执行器发出）：
            // [4]=0xFF、[6..7]=源槽、[8..22]=源记录外观（进函数时预填）。
            _log.Info(
                $"[ItemMove] session {session.Id}: src={request.SourceSlot} tgt={request.TargetSlot} " +
                $"⇒ {status} ⇒ 24B 拒绝帧（目标槽门/域门/防复制/插入失败之一，详见执行器日志）");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildMoveReply(
                    ItemFamilyProtocol.MoveResultReject, request.SourceSlot, appearance15));

            // 原版 :1412 双零旗分支：源记录主码有效 ⇒ 追加 8B 耐久刷新（与 0x26 的扣减帧同帧同构）。
            if (!ItemFamilyProtocol.IsInventorySourceSlotOutOfRange(request.SourceSlot)
                && inventory is not null
                && inventory[request.SourceSlot].ItemIndex <= ItemFamilyProtocol.ItemMainCodeMax)
            {
                byte durability = (byte)(int)inventory[request.SourceSlot].Durability;
                _ = SendToClientAsync(
                    session,
                    ItemFamilyProtocol.BuildUseConsumePartial((byte)request.SourceSlot, durability));
            }

            return;
        }

        // ---- sFlag==0 ∧ 其他 tFlag：合成/缪恩等容器未建模 ⇒ 拒（不伪造成功）----
        if (sourceModeled)
        {
            _log.Info(
                $"[ItemMove] session {session.Id}: sFlag=0 tFlag=0x{request.TargetFlag:X2} " +
                $"src={request.SourceSlot} tgt={request.TargetSlot} ⇒ {DescribeMoveStorage(request.TargetFlag)} " +
                "未建模 ⇒ 24B 拒绝帧（G-22 后续批次登记）");
            _ = SendToClientAsync(
                session,
                ItemFamilyProtocol.BuildMoveReply(
                    ItemFamilyProtocol.MoveResultReject, request.SourceSlot, appearance15));
            return;
        }

        // ---- 其余源存储：本仓未建模 ⇒ 原版「业务层拒绝」形态，不伪造成功 ----
        _log.Warn(
            $"[ItemMove] session {session.Id}: sFlag=0x{request.SourceFlag:X2} tFlag=0x{request.TargetFlag:X2} " +
            $"src={request.SourceSlot} 非背包源（{DescribeMoveStorage(request.SourceFlag)}）—— 存储未建模 ⇒ " +
            "24B 拒绝帧（[8..22]=FF 填充，LABEL_29 形态；原版此路会执行移动，登记偏差）；" +
            "26B 视口广播不发送（无视口模型）");
        _ = SendToClientAsync(
            session,
            ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, request.SourceSlot));
    }

    /// <summary>0x24 存储旗的可读名（日志用；旗表见 <see cref="ItemFamilyProtocol"/>）。</summary>
    private static string DescribeMoveStorage(byte flag) => flag switch
    {
        ItemFamilyProtocol.MoveStorageInventory => "背包",
        ItemFamilyProtocol.MoveStorageTrade => "交易窗(+1192)",
        ItemFamilyProtocol.MoveStorageWarehouse => "仓库(+1216)",
        21 => "特殊容器(+1288)",
        ItemFamilyProtocol.MoveStorageMuun => "缪恩(+1320)",
        ItemFamilyProtocol.MoveStorageSpecial29 => "29 特例路",
        _ when flag == 3 || (flag >= 5 && flag <= 20) || flag == 27 => "合成容器(+1248)",
        _ => $"未知存储 0x{flag:X2}",
    };

    /// <summary>
    /// 0x32 CGItemBuyRecv（购买）—— **拒绝路径**（2026-09-21 第二十三轮）。
    ///
    /// <para>一手 <c>sub_14039A780</c>：帧读 <c>[3]</c>=商店物品位、<c>[4]</c>=二级查找键
    /// （嵌套红黑树的内层键）。原版的统一拒绝出口 LABEL_126 = <b>5B <c>C1 05 DF FF 00</c></b>
    /// （<see cref="ItemFamilyProtocol.ReplyBuyReject"/>），收口：NPC/商店查无、
    /// 状态机不符、<b>Money@216 不足</b>、宠物特例 6727..6731。</para>
    ///
    /// <para>本仓无商店模型 ⇒ 「NPC 查无此店」是恒真路径 ⇒ 回该拒帧是<b>忠实行为</b>。
    /// ⚠ 未实装登记：商店红黑树与商品数据 · 正常购买成功链
    /// （<c>sub_140391710</c> 入包 + 扣钱 + 店主进账 ≤20 亿 + 21B 回执 <c>C1 15 DF 00</c>，
    /// 构造器已按寄存器拷贝序建好供金标钉布局）· 仓库直购支
    /// （<c>sub_1403E7880</c>，23B <c>C1 17 4E 05</c>，载荷未取证）·
    /// 宠物特例支 <c>sub_14034CF90</c>。</para>
    /// </summary>
    private void HandleItemBuy(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ItemFamilyProtocol.TryParseBuy(packet, out ItemFamilyProtocol.BuyRequest request))
        {
            // 原版读 [3]/[4] 无长度门 —— 重写版显式裸丢（已知偏差）。
            _log.Warn($"[ItemBuy] session {session.Id}: frame {packet.Length}B < 5B ⇒ 裸丢（原版不设防，登记偏差）");
            return;
        }

        HandleNpcShopBuy(session, request);
    }

    /// <summary>
    /// 0x33 CGItemSellRecv（出售）—— **拒绝路径**（2026-09-21 第二十三轮）。
    ///
    /// <para>一手 <c>sub_14039B160</c>：帧读 <c>[3]</c>=源槽、<c>[4]</c>=源存储旗
    /// （1 = 特殊存储 <c>+1288</c> 表 / 0 = 背包）。域门与 0x23 Drop <b>同判据</b>
    /// （旗=0 复用 Drop 拒绝区公式；旗=1 上限 0x20）；NPC 未开（<c>sess+800 &gt; 0x31</c>）、
    /// 物品表无售价列（544B 表 +508）等 ⇒ 统一收口 <b>8B <c>C1 08 30 00</c></b>
    /// （<see cref="ItemFamilyProtocol.ReplySellResult"/>：[3]=结果、[4..7]=金币低 dword）。</para>
    ///
    /// <para>本仓无商店模型 ⇒ 恒走拒绝形态。⚠ 未实装登记：正常出售成功链
    /// （计价 + 金币入账 ≤20 亿 + 清槽 <c>sub_140391CB0</c> + 广播 + 8B 成功帧）·
    /// 特殊存储支（22B <c>C3 16 95 FE</c> 金币刷新 + 6B <c>C1 06 A7 01</c>，载荷未取证）·
    /// AntiDup 56（<c>+2236</c> 状态违例 → 断链）。</para>
    /// </summary>
    private void HandleItemSell(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ItemFamilyProtocol.TryParseSell(packet, out ItemFamilyProtocol.SellRequest request))
        {
            _log.Warn($"[ItemSell] session {session.Id}: frame {packet.Length}B < 5B ⇒ 裸丢（原版不设防，登记偏差）");
            return;
        }

        HandleNpcShopSell(session, request);
    }

    /// <summary>
    /// 0x34 CGItemRepairRecv（修理）—— **完整实装**（2026-09-28 第一百二十五轮，★ 有行为码）。
    ///
    /// <para>一手三函数：<c>sub_14039B930</c>（外层：域门 + 修理全部循环 + 0x18 计价帧）、
    /// <c>sub_140393F00</c>（门链 12 条 + 成功路径：扣钱 → 耐久恢复满 → 重算 → <b>0x2A 落账帧</b>）、
    /// <c>sub_14038FB10</c>（计价公式）。取证与判决全链见
    /// <c>docs/物品修理_0x34计价取证_2026-09-27.md</c> §一~§十；
    /// 实装见 <see cref="ItemRepairFlow"/>。</para>
    ///
    /// <para><b>帧形态（125 轮反汇编裁决）</b>：单槽成功 = 顺序两帧 —— 外层 8B
    /// <c>C1 08 18 ⟨计价 dword⟩</c> + 内层 8B <c>C1 08 2A ⟨槽⟩ ⟨耐久⟩</c>；
    /// 计价 0（满耐久/拒/钱不足）⇒ <b>静默</b>；域门失败（与 0x23 Drop 同域）或
    /// 旗=1 而扩展等级 &lt; 50 ⇒ 8B <c>C1 08 18</c> 全 0 形态。
    /// <b>修理全部</b>（0xFF）按 <c>sess+2000</c> 扩展等级取槽段上界
    /// （<see cref="ItemFamilyProtocol.RepairAllSlotLimit"/>）逐槽扫描，每槽成功各发一对帧，
    /// 循环结束后一次重算。</para>
    ///
    /// <para><b>登记偏差</b>：① 门⑧配置闸静态全关 ⇒ 按不触发（§8.4）；② 折扣
    /// <c>sub_1403E9030</c> 无 MUUN ⇒ 恒 0（§9.6）；③ 基准价 <c>+136</c> 由
    /// ItemValue/Item.xml 实时合成（原版 Convert 链 <c>sub_14037D100</c> 预写落槽）；
    /// ④ 0x2A 帧 [5]/[6..7] 特效支参数置 0；⑤ AntiDup 状态机违例 9 → 断链未建模；
    /// ⑥ 特例组音效支 <c>sub_1404201B0</c> 未建模。</para>
    /// </summary>
    private void HandleItemRepair(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!ItemFamilyProtocol.TryParseRepair(packet, out ItemFamilyProtocol.RepairRequest request))
        {
            _log.Warn($"[ItemRepair] session {session.Id}: frame {packet.Length}B < 5B ⇒ 裸丢（原版不设防，登记偏差）");
            return;
        }

        // 外层 sub_14039B930 前置门：旗=1（修理全部带确认？）∧ (u16)(sess+184) < 50 ⇒ 全 0 形态拒。
        //   （反汇编 0x14039BB0C：cmp word ptr [rbx+0B8h], 32h / jl ⇒ 50。）
        //   ★ 2026-10-31 订正（A27）：0xB8=184 是**角色等级**（CharacterAttributes.Level，
        //   装载器 sub_140405210: p[+92w]←raw+46 一手），此前误用扩展等级 InventoryLevel(sess+2000)。
        int characterLevel = session.Attributes?.Level ?? 0;
        if (request.Flag == 1 && characterLevel < 50)
        {
            _log.Info(
                $"[ItemRepair] session {session.Id}: flag=1 ∧ 角色等级(+184) {characterLevel} < 50 ⇒ 8B C1 08 18 全 0 形态");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildRepairResult(0));
            return;
        }

        if (ItemFamilyProtocol.IsRejectedRepairSlot(request.Slot))
        {
            _log.Info(
                $"[ItemRepair] session {session.Id}: slot={request.Slot} 落在拒绝域（与 0x23 Drop 同域，236..238 特例槽除外）" +
                "⇒ 8B C1 08 18 全 0 形态");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildRepairResult(0));
            return;
        }

        if (request.Slot == 0xFF)
        {
            int repaired = 0;
            long moneyBefore = session.Money;
            ItemRepairFlow.RepairAll(
                this, session, _itemTable, _itemValueTable, request.Flag,
                (slotIndex, remainingMoney, durability) =>
                {
                    repaired++;
                    // 原版顺序：内层 0x2A 落账先（计价器内部发），外层 0x18（扣后余额）后
                    // —— 2026-10-31 D9 订正（载荷=余额、仅余额非 0 才发）。
                    _ = SendToClientAsync(session, ItemFamilyProtocol.BuildRepairApply((byte)slotIndex, durability));
                    if (remainingMoney != 0)
                    {
                        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildRepairResult(remainingMoney));
                    }
                });
            long spent = Math.Max(0, moneyBefore - session.Money);

            if (repaired == 0)
            {
                _log.Info(
                    $"[ItemRepair] session {session.Id}: 修理全部（扩展等级 {session.InventoryLevel}）⇒ " +
                    "无可修（满耐久/表未列/钱不足）⇒ 静默（原版计价 0 不发帧）");
                return;
            }

            _log.Info(
                $"[ItemRepair] session {session.Id}: 修理全部 ⇒ {repaired} 槽修复，共 {spent} zen" +
                "（每槽一对帧 0x18+0x2A，循环外一次重算）");
            return;
        }

        uint remaining = ItemRepairFlow.RepairSlot(
            this, session, _itemTable, _itemValueTable, request.Slot, request.Flag, out byte[]? applyFrame);
        if (remaining == 0)
        {
            _log.Info(
                $"[ItemRepair] session {session.Id}: slot={request.Slot} flag=0x{request.Flag:X2} ⇒ " +
                "无可修（满耐久/门链拒/表未列/钱不足）⇒ 静默（原版计价 0 不发帧）");
            return;
        }

        // 原版顺序：内层 0x2A 落账先（sub_140393F00 内部发），外层 0x18 后 —— 2026-10-31 D2/D8 订正。
        if (applyFrame is not null)
        {
            _ = SendToClientAsync(session, applyFrame);
        }
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildRepairResult(remaining));

        _log.Info(
            $"[ItemRepair] session {session.Id}: slot={request.Slot} ⇒ 扣后余额 {remaining} zen，" +
            "耐久恢复满 ⇒ 回 0x2A 落账帧 + 0x18 余额帧（原版 a2[54] 载荷）");
    }

    /// <summary>
    /// 洗点链路 —— 帧 <c>C1 &lt;size&gt; 0F &lt;sub&gt; …</c> 且 <c>帧[6]==0x00</c>。
    ///
    /// <para>原版入口 <c>sub_140324AC0</c> = <c>CCommandManager::DGCommandResetRecv</c>
    /// （协议一级分发器 <c>sub_1403423F0</c> 的 <c>case 15</c> 内再按 <c>帧[6]</c>
    /// 分派的第 0 路）。编排逻辑在 <see cref="CommandResetFlow.Execute"/>。</para>
    /// </summary>
    /// <summary>
    /// 洗点链路 —— <b>DG（DEVS）方向</b>：<c>[0]=0x38</c> · <c>[6]=0x00</c>(sub) · <c>[8]=0x0F</c>(head)。
    ///
    /// <para>原版 <c>sub_1403423F0</c> 的 <c>case 0xF</c> → <c>sub_140324AC0</c>
    /// （<c>CCommandManager::DGCommandResetRecv</c>）。会话由 <c>帧[10]</c> 查得，
    /// 身份核对走与角色操作族同一套（<c>帧[12]</c> 账号 / <c>帧[24]</c> 句柄）。</para>
    ///
    /// <para><b>⚠ 回帧未实装（2026-09-18）</b>：原版本链路发的是
    /// <b>6B <c>C1 06 7E 03 ⟨u16⟩</c></b> 与 <b>12B <c>C1 0C FD 13 …</c></b>；
    /// 早先这里发 52B <c>C1 34 A0 11</c> —— 那是**从加点链路误植的**（52B 帧常量只存在于
    /// <c>sub_14041E6C0</c>）。两帧的**触发分支与载荷槽位尚未取证**，故本函数
    /// **只做校验与记账、不回帧**，避免再送一个错的帧给客户端。</para>
    /// </summary>
    private void HandleCommandReset(ReadOnlySpan<byte> packet)
    {
        if (!CharacterOpsProtocol.TryParseDgIdentity(packet, out CharacterOpsProtocol.DgIdentity identity))
        {
            _log.Warn($"[CmdReset] DG frame lacks identity fields ({packet.Length}B)");
            return;
        }

        if (!TryResolveCharacterOpSession(identity, "reset", out ClientSession session, out _))
        {
            return;
        }

        if (!CommandResetProtocol.TryParseRequest(packet, out CommandResetProtocol.ResetRequest request))
        {
            _log.Warn($"[CmdReset] session {session.Id}: frame too short ({packet.Length}B)");
            return;
        }

        var attrs = session.Attributes;
        if (attrs is null)
        {
            // 会话尚未建立角色 —— 原版守卫 sess[+0x18] != 0 会在此静默返回。
            _log.Warn($"[CmdReset] session {session.Id}: no character attributes bound");
            return;
        }

        long moneyBefore = session.Money;
        CommandResetFlow.Result result = CommandResetFlow.Execute(attrs, moneyBefore, request);
        // ★ 2026-11-01 R143：原码扣的是**金币本槽**（obj+216 = 0xD8，sol2 名 Money），
        //   且扣成功后立刻发 22B 金币刷新帧 `C3 16 95 FE ⟨金币 BE32⟩`（= `sub_14041FAD0`）。
        //   此前本仓把同址另记成影子「洗点额度」`session.AvailableQuota` ⇒ 金币永不减、也不刷金币帧。
        //   等级/计数写回在流里就地改 `attrs`（obj+184 Level 有镜像 ⇒ 单一真值，不再另写）。
        if (result.RemainingMoney != moneyBefore)
        {
            session.Money = result.RemainingMoney;
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGoldUpdate((uint)session.Money));
        }

        _log.Info(
            $"[CmdReset] session {session.Id}: {result.Outcome}, reclaimed {result.PointsReclaimed} " +
            $"(budgets {request.Budget1}/{request.Budget2}/{request.Budget3}, error=0x{result.ErrorCode:X2}, " +
            $"money {moneyBefore}→{session.Money}, level→{result.NewLevel}, reset 计数 {attrs.LevelProgression})");

        if (result.Outcome == CommandResetFlow.Outcome.Applied)
        {
            // ★★ 第一百一十四轮接线（代码地图 §四-23 第二刀）：原版 `sub_140324AC0` 的**写入块末尾**
            //   调 `sub_1404018B0`（重算 + 发 52B-B）。我方洗点此前**连重算都没调** ⇒
            //   `Add[]`/`Bonus[]`/`Derived[]` 停在旧值（`CommandResetFlow` 的类注释里写着
            //   「调 sub_14041FAD0 重算角色属性」，代码里却没有 —— 本轮一并补上）。
            //   ⚠ **模型差（已登记，不是漏发）**：原版有**两个**写入块（① 写职业初始五维 /
            //   ⑤ 五维循环消费存点数 `p[518..522]`），故发 **2** 次；我方模型只有一个写入块
            //   （`ResetAllocatedPoints` 回收五维）⇒ 按「发送点 = 属性写入块末尾」**发 1 次**。
            //   见 §一百一十三.7 与 §一百一十一.3。
            GameObject? go = _objectTable?.GetUser((int)session.Id);
            CharacterRecalc.Recalculate(attrs, session.Inventory, go: go, itemTable: _itemTable);
            _ = SendToClientAsync(session, CharacterRecalc.BuildRecalcNotifyFrame(attrs));
        }

        // ⬜ 回帧载荷未取证 ⇒ 不回帧（原版为 6B / 12B，非 52B）。
        _log.Warn(
            "[CmdReset] 回帧未实装：原版为 6B C1 06 7E 03 / 12B C1 0C FD 13，" +
            "分支与载荷槽位待取证 ⇒ 本帧不回（早先误发的 52B 属加点链路，已移除）；" +
            "★ 但 52B-B 重算通知已按 §四-23 第二刀接线（Applied 分支）");
    }

    /// <summary>
    /// 加点链路 —— 帧 <c>C1 &lt;size&gt; F3 06 …</c>，<c>帧[4]</c> = 属性下标。
    ///
    /// <para>原版入口 <c>sub_14041E6C0</c>（CG 一级分发器 <c>sub_1404162C0</c> 的
    /// <c>case 6</c>，唯一调用者 <c>0x1404199AE</c>）。核心
    /// <c>sub_1403FCC60(帧, 会话, 帧[4], 1)</c> 完成「判上限 + 扣点 + 加属性 +
    /// 触发重算」。</para>
    ///
    /// <para><b>失败支也回帧（2026-10-31 A17 订正）</b>：外层伪码（shard_016 实读）是
    /// <c>if (!sub_1403FCC60(...)) goto LABEL_21; … LABEL_21: send 52B; return;</c> ——
    /// 核心返 0（守卫拒/非法下标/超上限）与成功支<b>同样发 52B</b>（属性槽保持原值）。
    /// 此前「守卫失败/非法下标彻底静默」系误读；真正的静默支只有五重门
    /// （<c>+24==3 ∧ +0x80∈{1,6} ∧ +30≤0 ∧ +3432==0</c> 不满足）。</para>
    /// </summary>
    private void HandleAddPointRequest(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!AddPointProtocol.TryParseRequest(packet, out int statIndex))
        {
            _log.Warn($"[AddPoint] session {session.Id}: frame too short ({packet.Length}B)");
            return;
        }

        var attrs = session.Attributes;
        if (attrs is null)
        {
            // 五重门不满足 ⇒ 原版静默返回，不回帧。
            _log.Warn($"[AddPoint] session {session.Id}: no character attributes bound");
            return;
        }

        if (!AddPointProtocol.IsValidStatIndex(statIndex))
        {
            // 原版核心对非法下标 return 0 ⇒ 外层 LABEL_21 **照样发 52B**（A17 订正，不消耗点数）。
            _log.Warn($"[AddPoint] session {session.Id}: stat index {statIndex} out of range ⇒ 52B 原值回帧");
            _ = SendToClientAsync(session, AddPointProtocol.BuildReply(packet[AddPointProtocol.ReqOffsetStatIndex], attrs));
            return;
        }

        // 核心 sub_1403FCC60 自己的守卫：+0x80 必须严格 == 1，且可用点数 >= 本次点数。
        // 注意入口放行 +0x80 ∈ {1,6}，核心只放行 1 ⇒ 6 是死路径（见 AddPointProtocol.CoreStatGuard）。
        if (!AddPointProtocol.CoreStatGuard(attrs.UsageWord, attrs.LevelUpPoints, AddPointProtocol.PointsPerRequest))
        {
            // 原版核心返 0 ⇒ 外层 LABEL_21 照样发 52B（A17 订正；属性槽保持原值）。
            _log.Warn($"[AddPoint] session {session.Id}: core guard rejects (usage {attrs.UsageWord}, avail {attrs.LevelUpPoints}) ⇒ 52B 原值回帧");
            _ = SendToClientAsync(session, AddPointProtocol.BuildReply(packet[AddPointProtocol.ReqOffsetStatIndex], attrs));
            return;
        }

        bool applied = attrs.TryAllocate(statIndex, AddPointProtocol.PointsPerRequest, out int appliedPoints);
        byte[]? recalcNotify = null;
        if (applied)
        {
            GameObject? go = _objectTable?.GetUser((int)session.Id);
            CharacterRecalc.Recalculate(attrs, session.Inventory, go: go, itemTable: _itemTable);

            // ★★ 第一百一十三轮接线（代码地图 §四-23「消费链接线」第一刀）：
            //   原版加点叶子 `sub_1403FCC60` 的**写入块末尾**（写完五维 `*v9 = v11` 与扣点 `a2[47] -= a4`
            //   之后，见 0x1403FCC9B）**直接调 `sub_1404018B0`**，后者尾部发 52B-B `C1 34 55 57`
            //   （= 本件 `CharacterRecalc.BuildRecalcNotifyFrame`，此前**生产零调用**）。
            //   ⇒ 我方在同一个写入块的末尾补发。**三条保真约束（均为一手取证）**：
            //     ① **只在成功分支发** —— 原版超上限分支在写入块**之前**就 `return 0`（走日志支），不发 B；
            //     ② **B 先于 A** —— 叶子是在上层 `sub_14041E6C0` 的 `if (!sub_1403FCC60(...))` **条件里**
            //        被调用的，52B-A（`C1 34 A0 11`）在其后（失败走 LABEL_21、成功走尾段）才发
            //        ⇒ 本处先发 B，`reply` 在后；
            //     ③ **顺序必须保** —— 两帧**同为 `C1 34`**（长度字节也一样）⇒ 不得 fire-and-forget 连发
            //        （见 `SendToClientInOrder` 的注释）。
            recalcNotify = CharacterRecalc.BuildRecalcNotifyFrame(attrs);
        }

        // 原版无论成败都发同一个 52B 帧：成功时属性槽为新值，失败时保持原值。
        byte[] reply = AddPointProtocol.BuildReply(packet[AddPointProtocol.ReqOffsetStatIndex], attrs);

        _log.Info(applied
            ? $"[AddPoint] session {session.Id}: stat {statIndex} += {appliedPoints} (avail {attrs.LevelUpPoints})"
            : $"[AddPoint] session {session.Id}: stat {statIndex} rejected (avail {attrs.LevelUpPoints}, total {attrs.Total(statIndex)})");

        SendToClientInOrder(
            session,
            recalcNotify is null ? new[] { reply } : new[] { recalcNotify, reply });
    }

    /// <summary>
    /// **按序**连发多帧（★ 保序，不 fire-and-forget）。
    ///
    /// <para><b>为什么需要它</b>：本仓既有惯例是每帧一次 <c>_ = SendToClientAsync(...)</c>，
    /// 而 <c>SendToClientAsync</c> 是 async ⇒ 两次 fire-and-forget 调用对
    /// <c>ClientSession.SendAsync</c> 的 <c>_sendLock</c> 存在竞争，**不保证先调先写**。
    /// 本仓确已出现「同形两帧」的场景：**52B-B <c>C1 34 55 57</c> 与 52B-A <c>C1 34 A0 11</c>
    /// 同为 <c>C1 34</c>**（连长度字节都一样）⇒ 一旦乱序，客户端与台架都会把两帧认错。</para>
    ///
    /// <para>本件只对**需要保序**的调用点使用；其余单帧路径沿用既有 fire-and-forget 惯例，不在本轮改动范围。</para>
    /// </summary>
    private void SendToClientInOrder(ClientSession session, byte[][] frames)
    {
        _ = SendSequenceAsync(session, frames);
    }

    private async Task SendSequenceAsync(ClientSession session, byte[][] frames)
    {
        foreach (byte[] frame in frames)
        {
            await SendToClientAsync(session, frame).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Slice-3：按 <c>帧[3]</c> 分派 0xF3 子码 —— 0x00 列表 / 0x01 建角 / 0x02 删角 / 0x03 选角。
    /// 原版分发器 <c>sub_1404162C0</c> 的 <c>case 0xF3</c> 内嵌第二层 switch
    /// （<c>sub_14041DBE0</c> / <c>sub_14041DCA0</c> / <c>sub_14041E180</c> / <c>sub_14041E360</c>）。
    /// </summary>
    private void HandleCharacterFamily(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4)
        {
            return;
        }

        switch (packet[3])
        {
            case CharacterListProtocol.CgSubList:
                HandleCharacterListRequest(session);
                break;
            case CharacterOpsProtocol.CgSubCreate:
            case CharacterOpsProtocol.CgSubDelete:
            case CharacterOpsProtocol.CgSubInfo:
                HandleCharacterOpRequest(session, packet);
                break;
            case AddPointProtocol.SubAddPoint:
                HandleAddPointRequest(session, packet);
                break;
            case MapMoveEngine.SubMoveDataLoaded:
                HandleMoveDataLoaded(session);
                break;
            case GameProtocol.CgSubHardwareId:
                HandleHardwareId(session, packet);
                break;
            case CharacterOpsProtocol.CgSubNameCheck:
                // 原生 sub_14041E9C0：仅 LoggedIn（+24==2）回 15B 名字检查帧。
                if (session.State == SessionState.LoggedIn)
                {
                    _ = SendToClientAsync(session, CharacterOpsProtocol.BuildNameCheckReply(packet));
                }
                break;
            case CharacterOpsProtocol.CgSubSecurityBreach:
                // 原生 sub_14041EDA0：InGame 支只写字面日志 "[ClientSecurityBreach]"，不回帧。
                if (session.State == SessionState.InGame)
                {
                    _log.Warn(
                        $"[ClientSecurityBreach] {session.AccountId}[{session.CharacterName}] " +
                        $"(Code: {CharacterOpsProtocol.ReadSecurityBreachCode(packet)})");
                }
                break;
            case CharacterOpsProtocol.CgSubLanguageSelect:
                // 原生 sub_14041EFD0（jpt_14041995A case 230）：**无回帧**，只写 sess+3776。
                // 这是列表回包帧② 文案索引的唯一生产写者；不接则 +3776 恒 0。
                session.LanguageType = CharacterOpsProtocol.ResolveLanguageIndex(packet);
                break;
            case CharacterOpsProtocol.CgSubBattleCoreNotice:
                // 原生 sub_14041EC20（jpt_14041995A case 0x26）：仅 InGame；回 8B
                // `C1 08 A0 40 <i32 BattleCoreNotice>`。载荷 = Common.dat [GameServerInfo]
                // BattleCoreNotice（原生 dword_1444D42AC / cfg_disp 0xEDBC）——
                // 本仓此前未建模该键，接了也只能回 0，故与回帧同轮补。
                if (session.State == SessionState.InGame)
                {
                    _ = SendToClientAsync(session,
                        CharacterOpsProtocol.BuildBattleCoreNoticeReply(_config.BattleCoreNotice));
                }
                break;
            case CharacterOpsProtocol.CgSubEffectRemovalState:
                // 原生 sub_14041EE20（jpt_14041995A case 0x60）：仅 InGame；回 5B
                // `C1 05 A0 51 <bool>`，bool = effect 292 的实例 +35 摘除旗；
                // 反查表空哨兵（pos ≥ 0x38）也回 1 ⇒ 未挂载时不是 0。
                if (session.State == SessionState.InGame)
                {
                    bool pending = session.Effects.IsEffectRemovalPending(
                        CharacterOpsProtocol.EffectRemovalProbeIndex);
                    _ = SendToClientAsync(session,
                        CharacterOpsProtocol.BuildEffectRemovalStateReply(pending));
                }
                break;
            case CharacterOpsProtocol.CgSubMainSkillSelect:
                HandleMainSkillSelect(session, packet);
                break;
            case CharacterOpsProtocol.CgSubRename:
                HandleCharacterRenameRequest(session, packet);
                break;
            case CharacterOpsProtocol.CgSubOptionSave:
                HandleGameOptionSaveRequest(session, packet);
                break;
            default:
                _log.Warn($"[CharOps] session {session.Id}: unhandled F3 sub {packet[3]:X2}");
                break;
        }
    }

    /// <summary>
    /// CG <c>F3 FF</c> —— 硬件 ID 上报（★ 2026-10-17 刀 1B）。
    ///
    /// <para>原版 <c>sub_14036A210</c>（case 243 内 <b>switch 之外的</b> <c>if (sub == 255)</c> 支）：
    /// 从 <c>帧[4]</c> 起 74 B，用键 <c>FD 48 FF</c> 解出 71 字符 GUID，写 <c>sess+3778</c> 并置 <c>sess+3852=1</c>。
    /// <b>它是登录的前置</b>：登录 handler <c>sub_14041D6A0</c> 的第一道业务门就是 <c>+3852</c>（不满足直接 CloseClient）。</para>
    ///
    /// <para>实测锚点（L6 采集 78B 帧）：链解码后 <c>C1 4E 01 FF</c>，74 B 载荷解出
    /// <c>0B91B051-DFCFF7B0-C76B8D0D-B871EAD0-69746E65-00000010-178BFBFF-7EF8320B</c>，
    /// 正好命中该函数自校验的正则 <c>^[0-9A-F]{8}(-[0-9A-F]{8}){7}$</c>。</para>
    /// </summary>
    private void HandleHardwareId(ClientSession session, ReadOnlySpan<byte> packet)
    {
        const int HardwareIdLength = 74;
        if (packet.Length < 4 + HardwareIdLength)
        {
            _log.Warn($"[HWID] session {session.Id}: frame {packet.Length}B < {4 + HardwareIdLength}B; dropped");
            return;
        }

        ReadOnlySpan<byte> encoded = packet.Slice(4, HardwareIdLength);
        Span<byte> decoded = stackalloc byte[HardwareIdLength];
        for (int i = 0; i < HardwareIdLength; i++)
        {
            decoded[i] = (byte)(encoded[i] ^ HardwareIdKey[i % HardwareIdKey.Length]);
        }

        string hardwareId = Encoding.ASCII.GetString(decoded).TrimEnd('\0');
        session.HardwareId = hardwareId;
        _log.Info($"[HWID] session {session.Id}: {hardwareId}");
    }

    /// <summary>HWID 载荷混淆键（原版 <c>sub_14036A210</c> 内三字节循环）。</summary>
    private static readonly byte[] HardwareIdKey = [0xFD, 0x48, 0xFF];

    /// <summary>
    /// CG <c>F3 12</c> —— 客户端「地图数据装载完成」回执（第五十三轮）。
    ///
    /// <para>原版 <c>sub_1404162C0</c> 的 <c>case 243LL</c>（0xF3）内层 <c>case 0x12u → sub_14041E8C0(objIdx)</c>；
    /// S12 对照 <c>protocol.cpp:236 case 0x12: gObjMoveDataLoadingOK(aIndex);</c>（<b>函数名即语义</b>）。</para>
    ///
    /// <para>★ <b>它是 <c>RegenOk</c> 握手的唯一 1→2 触发点</b>：走门/传送后引擎把 <c>RegenOk</c> 置 1，
    /// 之后必须等客户端回本包才能推进；没有它 <c>RegenOk</c> 永不归零 ⇒
    /// <b>该对象此后每一次走门都会被早退门拦下</b>（0x1404ad2e0）。</para>
    /// </summary>
    private void HandleMoveDataLoaded(ClientSession session)
    {
        GameObject? go = _objectTable?.GetUser(session.Id);
        if (go is null)
        {
            _log.Warn($"[MoveData] session {session.Id}: no game object bound; F3 12 dropped");
            return;
        }

        if (!MapMoveEngine.NotifyMoveDataLoaded(go))
        {
            // 原版在 RegenOk != 1 时静默返回（gObjMoveDataLoadingOK 的 if 就是全部）。
            return;
        }

        _log.Info($"[MoveData] session {session.Id}: F3 12 ⇒ RegenOk 1→2（地图装载确认）");
    }

    /// <summary>
    /// CG <c>F3 E3</c> —— 主技能选择（原生 <c>sub_14041EEA0</c>，jpt_14041995A case <c>0xE3</c>）。
    /// <para>反汇编逐格（2026-11-05 IDA 直连）：<c>[4..5]</c> 大端 u16 → 与 <c>obj+5288</c> 比 →
    /// <c>sub_140464860</c> 已学门 → 写 <b>原值</b>到 5288 → 仅当值非 0 时：<c>obj+128==1</c> 且
    /// <c>sub_140465260(obj, skill, 0xFF)</c> 命中 ⇒ <c>obj+4416 = sub_14028B820(...,1008,slot+14)</c>；
    /// 然后 <c>obj+3768</c> 非空才刷动画时钟（本仓未建模 ⇒ 按空跳过，原生空指针同样跳）→
    /// 发 12B <c>C1 0C 55 94</c>（physi+enh / magic+enh）→ 清 5290/5292、写 5296 时刻。</para>
    /// </summary>
    private void HandleMainSkillSelect(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (session.State != SessionState.InGame || packet.Length < 6)
        {
            return;
        }

        GameObject? go = _objectTable?.GetUser(session.Id);
        if (go is null)
        {
            return;
        }

        int requested = (packet[4] << 8) | packet[5];
        if (GetGoIntTolerant(go, "MainSkillSelected") == requested)
        {
            return;                             // 原生：与 obj+5288 相同 ⇒ 整支裸返回（不回帧）
        }

        int normalized = GameObjectMasterSkillTable.NormalizeSkillIndex(requested);
        if (session.Skills is not { } skills || skills.FindSlotIndex(normalized) < 0)
        {
            // 原生 sub_140464860 未命中 ⇒ 裸返回。
            _log.Info($"[MainSkill] session {session.Id}: skill {requested} 未学 ⇒ 丢弃（sub_140464860）");
            return;
        }

        go.TrySet("MainSkillSelected", (ushort)requested);
        if (requested != 0)
        {
            int enhanced = 0;
            if (GetGoIntTolerant(go, "Type") == GameObject.ObjectTypeUser
                && go.TryFindEnhanceSkillSlot(normalized, -1, out GameObjectEnhanceSkillSlot slot))
            {
                enhanced = (int)LuaCalcHostApi.EnhanceSkillValueCore(
                    go, CharacterOpsProtocol.MainSkillEnhanceSelector, slot.Group);
            }

            go.TrySet("EnhancedSkillSpeed", enhanced);
        }

        int enhancedSpeed = GetGoIntTolerant(go, "EnhancedSkillSpeed");
        int physi = GetGoIntTolerant(go, "PhysiSpeed") + enhancedSpeed;
        int magic = GetGoIntTolerant(go, "MagicSpeed") + enhancedSpeed;
        _ = SendToClientAsync(session, CharacterOpsProtocol.BuildMainSkillSelectedReply(physi, magic));
        go.TrySet("MainSkillSelectedReqCount", 0);
        go.TrySet("MainSkillSelectedReqCheck", false);
        go.TrySet("MainSkillSelectedTicket", (uint)Environment.TickCount);
        _log.Info($"[MainSkill] session {session.Id}: {requested} 选中 enhanced={enhancedSpeed} " +
                  $"physi={physi} magic={magic}（obj+3768 动画时钟未建模，按空跳过）");
    }

    private void HandleClientLogin(ClientSession session, ReadOnlyMemory<byte> raw, JoinAuthProtocol.ClientLogin login)
    {
        // ★ 2026-10-31 修 E27：原生 sub_14041D6A0 先比对 21B 票据（[38..58] 四段），
        //   不符直接回 C1 05 22 FE 06，不转发 JS、不计尝试次数。
        if (_config.JoinMoveAuthTicket is { Length: JoinAuthProtocol.ClientTicketLength } expectedTicket
            && !JoinAuthProtocol.TicketMatches(raw.Span, expectedTicket))
        {
            _log.Warn(
                $"[Auth] session {session.Id}: 客户端票据不匹配 ⇒ C1 05 22 FE 06（原生 :112..114 / :231）");
            _ = SendToClientAsync(session, JoinAuthProtocol.BuildClientLoginReply(JoinAuthProtocol.ClientAuthTokenMismatch));
            return;
        }

        // ★ 2026-11-03（高/危报告 JoinAuthProtocol.cs:90）：客户端版本 / 序列号两道门。
        //   原生 sub_14041D6A0 在票据门之后、转发 JS 之前比对包内 +38 起 5B 版本串与 +43 起 16B 序列号，
        //   不符即回 C1 05 22 FE 06 并断开（S12 protocol.cpp:2703 / S13 Protocol.cpp:2246 同）。
        //   配置为空 = 不校验（宽容档，与 JoinMoveAuthTicket 同口径）。
        if (!JoinAuthProtocol.TryValidateClientIdentity(raw.Span, _config.ServerVersion, _config.ServerSerial))
        {
            _log.Warn(
                $"[Auth] session {session.Id}: 客户端版本/序列号不符 (期望 {_config.ServerVersion}/{_config.ServerSerial}) " +
                "⇒ C1 05 22 FE 06（原生 :120..130）");
            _ = SendToClientAsync(session, JoinAuthProtocol.BuildClientLoginReply(JoinAuthProtocol.ClientAuthTokenMismatch));
            return;
        }

        session.LoginAttempts++;

        // ★ 2026-11-03（高/中危报告：AntiHackManager.cs:103 死配置）：封号 / 拉黑的**消费点**。
        //   原生三槽在 .text 内无读者（处置强度落在 Themida 段，不可静态取证），故本仓把
        //   「封号 / 拉黑」落成进程内拒绝表：命中即回 C1 05 22 FE 06（与票据不符同码，客户端
        //   只看到「登录失败」）并断链，绝不把被封身份再转给 JoinServer。
        //   四键缺省全 0 ⇒ 两张表恒空 ⇒ 本段对默认部署零影响。
        bool accountBanned = login.Account.Length > 0 && _antiHackBannedAccounts.ContainsKey(login.Account);
        bool hwidBanned = !string.IsNullOrEmpty(session.HardwareId)
            && _antiHackBannedHardwareIds.ContainsKey(session.HardwareId);
        if (accountBanned || hwidBanned)
        {
            _log.Warn(
                $"[Auth] session {session.Id}: 反外挂封禁命中 (account={login.Account} banned={accountBanned}, " +
                $"hwid banned={hwidBanned}) ⇒ C1 05 22 FE 06 + 断链");
            _ = SendToClientAsync(session, JoinAuthProtocol.BuildClientLoginReply(JoinAuthProtocol.ClientAuthTokenMismatch));
            _clientListener?.DropSession(session);
            return;
        }

        UpstreamConnection? joinServer = _upstreams.TryGetValue("JoinServer", out UpstreamConnection? js) ? js : null;
        if (joinServer is null || !joinServer.Connected)
        {
            _log.Warn($"[Auth] session {session.Id}: JoinServer unavailable; closing login session (result 25)");
            _clientListener?.DropSession(session);
            return;
        }

        // ★ 2026-10-31 修 E26：原生把 session+56 的 16B 客户端 IP 串打进 JG [28..43]。
        string? clientIp = (session.Client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString();
        byte[] frame = JoinAuthProtocol.BuildJoinFrame(
            (ushort)session.Id, raw.Span, session.HardwareId, clientIp);
        if (!joinServer.TrySendToUpstream(frame))
        {
            _clientListener?.DropSession(session);
            return;
        }
        _log.Info($"[Auth] session {session.Id}: account={login.Account} → JG C1 78 01 ({frame.Length}B, clientIndex={session.Id}) sent (attempt {session.LoginAttempts})");
    }

    /// <summary>
    /// Slice-3：CGCharacterListRecv → DGCharacterList（DEVS）→ DataServer。
    /// 原版 <c>sub_14041DBE0</c> 只吃会话号，前置条件是会话已登录且账号非空。
    /// </summary>
    private void HandleCharacterListRequest(ClientSession session)
    {
        // 前置条件按原版 sub_14041DBE0 的「已登录且账号非空」。账号串只在登录回程里赋值，
        // 所以这里只核对账号 —— 未登录时它是 null，直接组帧会把 ArgumentNullException
        // 抛进该会话的接收循环（客户端侧的 catch 过滤器不接它 ⇒ 会话被打死）。
        // 不另加 State == LoggedIn 判据：那会把「进图后再要列表」这条现在能走通的路一并关掉，
        // 而原版对这一格没有取证。
        string? account = session.AccountId;
        if (string.IsNullOrEmpty(account))
        {
            _log.Warn(
                $"[CharList] session {session.Id}: list request has no bound account " +
                $"(state={session.State}); dropped per the native precondition");
            return;
        }

        if (!TryGetDataServer(session, "CharList", out UpstreamConnection dataServer))
        {
            return;
        }

        // ★ 2026-11-04（DS 中继抓帧取证）：原版 DG 请求 [24..31] 恒为 1，
        //   不是随机会话令牌 —— 传随机值会让 DataServer 查不到角色（回 48B 空列表）。
        //   原生原文：38 20 00 00 00 f9 00 00 01 00 d8 59 "1111" 00 … 01 00 00 00 00 00 00 00
        byte[] frame = CharacterListProtocol.BuildListRequest(
            (ushort)session.Id, account, 1);
        if (!SendCharacterRequest(session, dataServer, frame)) return;
        _log.Info($"[CharList] session {session.Id}: account={session.AccountId} → DG C1 01/00 ({frame.Length}B DEVS) sent");
    }

    /// <summary>
    /// Slice-3 续：0xF3 的 01/02/03 —— 建角 / 删角 / 选角。
    ///
    /// <para>前置条件（原版逐个 handler 已核）：会话 <c>+24==2</c>（已登录）且 <c>+131</c>（账号）非空；
    /// 选角额外要求 <c>+142==0</c>（尚未选过角色），建角/删角要求 <c>+32</c> 非 0。</para>
    ///
    /// <para><b>建角</b>：原版 <c>sub_14041DCA0</c> 在转发 DEVS **之前** 无条件先发一帧 46B
    /// <c>C1 2E A0 34</c>（<c>[4]=0</c>）—— 这是「受理」ACK，本实装照发。
    /// 另有一道功能位闸（会话 <c>+76</c> 的位标志族 + 全局开关 <c>dword_1444D4738</c>/<c>dword_1444D4858</c>），
    /// 本部署这些开关为 0，走「不转发」分支时只发 ACK。</para>
    ///
    /// <para><b>删角</b>：原版 <c>sub_14041E180</c> 的失败前置帧是 5B <c>C1 05 A0 23</c>，
    /// <c>[4]=2</c> 表示名字校验失败（<c>sub_1404A9040</c>），<c>[4]=0</c> 为一般失败
    /// （全局 <c>dword_1444D42A8==1</c> 直接判失败）。本部署该全局为 0，故只走「继续转发」路径。</para>
    /// </summary>
    private void HandleCharacterOpRequest(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (!CharacterOpsProtocol.TryParseClientOp(packet, out CharacterOpsProtocol.ClientOp op))
        {
            return;
        }

        if (session.State != SessionState.LoggedIn || string.IsNullOrEmpty(session.AccountId))
        {
            // 原版门:会话 +24 == 2(已登录)且 +131 账号非空;不符即静默丢弃。
            _log.Warn($"[CharOps] session {session.Id}: state={session.State} (need LoggedIn); F3/{op.Sub:X2} dropped");
            return;
        }

        // 原版选角要求会话尚未绑定角色名（session+142 == 0）
        if (op.Sub == CharacterOpsProtocol.CgSubInfo && !string.IsNullOrEmpty(session.CharacterName))
        {
            _log.Warn($"[CharOps] session {session.Id}: already bound to '{session.CharacterName}'; F3/03 rejected");
            return;
        }

        if (!TryGetDataServer(session, "CharOps", out UpstreamConnection dataServer))
        {
            return;
        }

        session.FrameCount++;

        switch (op.Sub)
        {
            case CharacterOpsProtocol.CgSubCreate:
            {
                // 受理 ACK 在转发之前
                _ = SendToClientAsync(session, CharacterOpsProtocol.BuildCreateAck());
                byte[] frame = CharacterOpsProtocol.BuildCreateRequest(
                    (ushort)session.Id, session.AccountId, CharacterListProtocol.DgHandle, op.Name, op.ClassCode);
                if (!SendCharacterRequest(session, dataServer, frame)) return;
                _log.Info($"[CharOps] session {session.Id}: create name='{op.Name}' class={op.ClassCode} → DG C1 02/00 ({frame.Length}B DEVS) sent");
                break;
            }

            case CharacterOpsProtocol.CgSubDelete:
            {
                byte[] frame = CharacterOpsProtocol.BuildDeleteRequest(
                    (ushort)session.Id, session.AccountId, CharacterListProtocol.DgHandle, op.Name, 0);
                if (!SendCharacterRequest(session, dataServer, frame)) return;
                _log.Info($"[CharOps] session {session.Id}: delete name='{op.Name}' → DG C1 03/00 ({frame.Length}B DEVS) sent");
                break;
            }

            case CharacterOpsProtocol.CgSubInfo:
            {
                if (session.MapMoveArrival.HasValue && session.MapMoveCharacterName != op.Name)
                { _log.Warn("[MapRoute] selected character differs from JS transfer identity"); _clientListener?.DropSession(session); return; }
                if (!FlushBeforeCharacterSelect(session.AccountId, op.Name))
                { _clientListener?.DropSession(session); return; }
                byte[] frame = CharacterOpsProtocol.BuildSelectRequest(
                    (ushort)session.Id, session.AccountId, CharacterListProtocol.DgHandle, op.Name);
                if (!SendCharacterRequest(session, dataServer, frame)) return;
                _log.Info($"[CharOps] session {session.Id}: select name='{op.Name}' → DG C1 04/00 ({frame.Length}B DEVS) sent");
                break;
            }
        }
    }

    /// <summary>
    /// CG <c>F3 16</c> —— 角色改名（★ 2026-11-05，G-52 余项由「缺 8 个」降为「缺 6 个」）。
    ///
    /// <para>原生 <c>sub_14041EA60</c>（<c>jpt_14041995A</c> case 22）：门 = <c>sess+24 == 2</c>
    /// （<see cref="SessionState.LoggedIn"/>）、<c>sess+131</c> 非空、<c>obj+8 != -1</c>，
    /// 之后组 56B DEVS（head <c>0x0B</c>）交 DS。<b>本函数本身不发任何客户端帧</b> ——
    /// 客户端看到的是 DS 回包后 <c>case 0xB</c> 的 25B <c>C1 19 A0 37</c>。</para>
    ///
    /// <para>★ 两个名字槽都是 <b>10 字节</b>（不是 11）：原生用 QWORD+WORD 拼 10B 再显式补 NUL。
    /// 截断帧（&lt; 24B）直接丢弃 —— 原生会读栈上残留，本仓不伪造。</para>
    /// </summary>
    private void HandleCharacterRenameRequest(ClientSession session, ReadOnlySpan<byte> packet)
    {
        const int second = 14;   // 第二个 10B 名字槽
        int need = second + CharacterOpsProtocol.DgRenameNameBytes;
        if (session.State != SessionState.LoggedIn || string.IsNullOrEmpty(session.AccountId))
        {
            _log.Warn($"[Rename] session {session.Id}: state={session.State} (need LoggedIn); F3/16 dropped");
            return;
        }

        if (packet.Length < need)
        {
            _log.Warn($"[Rename] session {session.Id}: frame {packet.Length}B < {need}B; F3/16 dropped");
            return;
        }

        string oldName = GameProtocol.ReadFixedString(packet.Slice(4, CharacterOpsProtocol.DgRenameNameBytes));
        string newName = GameProtocol.ReadFixedString(packet.Slice(second, CharacterOpsProtocol.DgRenameNameBytes));
        if (oldName.Length == 0 || newName.Length == 0)
        {
            _log.Warn($"[Rename] session {session.Id}: empty name slot (old='{oldName}' new='{newName}'); dropped");
            return;
        }

        if (!TryGetDataServer(session, "Rename", out UpstreamConnection dataServer))
        {
            return;
        }

        byte[] frame = CharacterOpsProtocol.BuildRenameRequest(
            (ushort)session.Id, session.AccountId, CharacterListProtocol.DgHandle, oldName, newName);
        if (!SendCharacterRequest(session, dataServer, frame))
        {
            return;
        }

        _log.Info($"[Rename] session {session.Id}: '{oldName}' → '{newName}' → DG 0B/00 ({frame.Length}B DEVS) sent");
    }

    /// <summary>
    /// CG <c>F3 30</c> —— 游戏选项存档（★ 2026-11-05）。原生 <c>sub_14041EC70</c>（case 48）：
    /// 门 = <c>sess+24 == 3</c>（<see cref="SessionState.InGame"/>）且 <c>sess &lt;= 0x658F</c>，
    /// 之后组 80B DEVS（head <c>0x33</c>）交 DS。
    ///
    /// <para><b>DS 不回包</b>（<c>COptionDataSaveHandler</c> 全文无发送）⇒ 这里<b>不能</b>走
    /// <see cref="SendCharacterRequest"/>：那条路要登记待答记账，收不到回包会在超时后把会话踢掉。</para>
    ///
    /// <para>字段来源三处：客户端帧（SkillKey/六开关/QWERLevel）、<c>obj+2332</c> ChangeSkin、
    /// <c>obj+16</c> CharacterIndex（本仓 = <see cref="ClientSession.CharacterIndex"/>，选角回包时落地）。</para>
    /// </summary>
    private void HandleGameOptionSaveRequest(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (session.State != SessionState.InGame
            || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName))
        {
            _log.Warn($"[OptionSave] session {session.Id}: state={session.State} (need InGame+name); F3/30 dropped");
            return;
        }

        GameObject? go = _objectTable?.GetUser(session.Id);
        if (go is null)
        {
            // 原生无条件解引用 obj+2332；state==3 必有对象 ⇒ 取不到就是接线错了，不当 0 处理。
            _log.Warn($"[OptionSave] session {session.Id}: state=InGame but no game object; F3/30 dropped");
            return;
        }

        if (session.CharacterIndex < 0)
        {
            // 原生写的是 obj+16；-1 = 未落地（DS 判无效/未选角）。伪造角色键会写错行。
            _log.Warn($"[OptionSave] session {session.Id}: CharacterIndex={session.CharacterIndex} (not selected); F3/30 dropped");
            return;
        }

        if (!TryGetDataServer(session, "OptionSave", out UpstreamConnection dataServer))
        {
            return;
        }

        int changeSkin = GetGoIntTolerant(go, "ChangeSkin");
        byte[] frame = CharacterOpsProtocol.BuildOptionSaveRequest(
            (ushort)session.Id, session.AccountId, session.CharacterName, packet, changeSkin, session.CharacterIndex);
        if (!dataServer.TrySendToUpstream(frame))
        {
            _log.Warn($"[OptionSave] session {session.Id}: send failed (no reply expected ⇒ no retry bookkeeping)");
            return;
        }

        _log.Info(
            $"[OptionSave] session {session.Id}: '{session.CharacterName}' charIndex={session.CharacterIndex} " +
            $"changeSkin={changeSkin} → DG 33/00 ({frame.Length}B DEVS) sent");
    }

    /// <summary>取 DataServer 上游；未就绪时记日志并返回 false。</summary>
    private bool TryGetDataServer(ClientSession session, string tag, out UpstreamConnection dataServer)
    {
        dataServer = _upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) ? ds : null!;
        if (dataServer is null || !dataServer.Connected)
        {
            _log.Warn($"[{tag}] session {session.Id}: DataServer upstream not connected; closing character request");
            _clientListener?.DropSession(session);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Slice-3 回程：DataServer 的 DGCharacterList 回包 → CG 应答 <c>C4 &lt;len16&gt; A0 53 …</c>。
    ///
    /// 原版 <c>sub_1403469C0</c> 从回包 +10/+12/+24 核对会话/账号/句柄，不符即
    /// <c>Invalid Account</c> → <c>CloseClient</c>（症状：进图后被踢），这里照做。
    /// </summary>
    internal void OnDataServerFrame(string upstreamName, byte[] raw)
    {
        if (!string.Equals(upstreamName, "DataServer", StringComparison.Ordinal)
            || !UpstreamReplyProtocol.TryReadHeader(raw, out var header))
        {
            _log.Warn($"[DataReply] invalid source or envelope: source={upstreamName}, size={raw.Length}");
            return;
        }
        if (TryHandleShopWithdrawalDataServerReply(raw, header)) return;
        if (TryHandleCastleSiegeTaxReply(raw, header)) return;
        if (TryHandleMonsterSoulConverterReply(raw, header)) return;
        // ★ 2026-11-05 G-43 前置链：DS→GS head 0x23 / sub 0x00 五角宝石选项回帧
        //   （sub_1403423F0 case 0x23 → sub_140412DD0；DS 侧出帧 CPentagramSystemHandler(0x00)
        //   自 2026-10-23 在位）。台账 §2.7「DS 侧从不发」登记与代码不符，见协议文件头订正注。
        if (TryHandlePentagramJewelReply(raw, header)) return;
        if (TryHandleEventEntryLimitReply(raw)) return;
        // ★ DG 0x26 = 活动开关清单推送（sub_1403423F0 case 0x26 → sub_14035C4C0）：
        //   Event.dat / Common.dat 那批开关的第一个生产消费者。
        if (TryHandleEventSwitchListRequest(raw, header)) return;
        if (header.Head == 0x0D && TryHandleMasterSkillTreeReply(raw)) return;
        if (header.Head == 0xE0 && TryHandleGuildChatDataServerReply(raw)) return;
        if (header.Head == 0xE0 && TryHandleGuildDataServerReply(raw)) return;
        if (TryHandleWarehouseDataServerReply(raw, header)) return;
        if (TryHandleQuestKillCountReply(raw)) return;
        if (TryHandleQueryManagerDataServerReply(raw)) return;
        if (TryHandleAmsDataReply(raw, header)) return;
        if (TryHandleDeathRecoveryReply(raw, header)) return;
        if (TryHandleCharacterExtensionReply(raw, header)) return;
        if (TryHandlePeriodicItemReply(raw, header)) return;
        if (TryHandleCashShopReply(raw, header)) return;
        if (TryHandleDataServerWeeklyPush(raw, header)) return;
        if (TryHandleHuntingOpenReply(raw, header)) return;
        if (TryHandleBattlePassReply(raw, header)) return;
        if (TryHandleLabyrinthLeagueDataServerReply(raw, header)) return;
        if (TryHandleGensFamilyReply(raw)) return;
        if (TryHandleChatDataServerReply(raw, header)) return;
        if (TryHandleAnnouncementReply(raw, header)) return;
        if (TryHandleWhisperReply(raw, header.Head, header.SubHead)) return;
        // ★ 2026-09-18 订正：洗点 <c>0x0F/0x00</c> 是 **DG（DEVS）方向的码**，
        // 由 DataServer 下发（原版 <c>sub_1403423F0</c> 的 <c>case 0xF</c> → <c>sub_140324AC0</c>）。
        // 早先它被挂在客户端入站路径上，**永远收不到真帧**。
        if (header.Head == 0x07)
        {
            HandleItemSerialReply(raw);
            return;
        }
        if (CommandResetProtocol.IsCommandReset(raw))
        {
            HandleCommandReset(raw);
            return;
        }
        // ★ R168：S21 ItemCoint 回帧 —— DEVS head 0x0F / sub 0x04（原版 sub_140313F60，
        //   入口 = sub_1403423F0 的 case 0xF → 内层 case 4）。
        if (ItemCointFlow.IsCointReply(raw))
        {
            HandleCointReply(raw);
            return;
        }

        // ★ R170：强化/被动技能树装载回帧 —— DG head 0x0D / sub 0x31（原版 sub_14028F1A0，
        //   入口 = sub_1403423F0 的 0x0D 族）。这是 EnhancePassivePoints 的唯一生产者。
        if (EnhanceSkillTreeProtocol.IsEnhanceSkillTreeReply(raw))
        {
            HandleEnhanceSkillTreeReply(raw);
            return;
        }

        if (CharacterListProtocol.TryParseListReply(raw, out CharacterListProtocol.ListReply reply))
        {
            HandleCharacterListReply(reply, raw);
            return;
        }

        // Slice-3 续：角色操作族回程（DG head 0x02/0x03/0x04）
        if (CharacterOpsProtocol.TryParseDgIdentity(raw, out CharacterOpsProtocol.DgIdentity identity))
        {
            int minimum = identity.Head switch { 0x02 => 46, 0x03 => 33, 0x04 => 6357, 0x0B => 55, _ => 32 };
            if (raw.Length < minimum)
            {
                _log.Warn($"[CharOps] truncated head={identity.Head:X2} reply; pending deadline retained");
                return;
            }
            switch (identity.Head)
            {
                case CharacterOpsProtocol.DgHeadCreate:
                    HandleCharacterCreateReply(identity, raw);
                    return;
                case CharacterOpsProtocol.DgHeadDelete:
                    HandleCharacterDeleteReply(identity, raw);
                    return;
                case CharacterOpsProtocol.DgHeadSelect:
                    HandleCharacterSelectReply(identity, raw);
                    return;
                case CharacterOpsProtocol.DgHeadRename:
                    HandleCharacterRenameReply(identity, raw);
                    return;
            }
        }

        Interlocked.Increment(ref _unhandledDataReplies);
        _log.Warn($"[DataReply] unsupported head=0x{header.Head:X2} sub={header.SubHead} size={raw.Length}; no state applied");
    }

    /// <summary>删角回程：DG head 0x03 回包 → 5B CG 帧 <c>C1 05 A0 23</c>（透传 DS 结果码）。</summary>
    private void HandleCharacterDeleteReply(CharacterOpsProtocol.DgIdentity identity, byte[] raw)
    {
        if (!TryResolveCharacterOpSession(identity, "delete", out ClientSession? session, out _))
        {
            return;
        }

        // 身份核对的门只有 32B（TryParseDgIdentity），结果码 [32] 得再长一字节才存在。
        if (raw.Length < 33)
        {
            _log.Warn(
                $"[CharOps] session {session.Id}: DG delete reply only {raw.Length}B; " +
                "the result byte [32] is missing → ignored");
            return;
        }

        byte result = raw[32];
        byte[] frame = CharacterOpsProtocol.BuildDeleteReply(raw);
        _log.Info($"[CharOps] session {session.Id}: delete result={result} → CG C1 05 A0 23 (5B)");

        if (result != 0)
        {
            // 删除成功：会话与角色名的绑定已失效，允许后续重新选角
            session.CharacterName = null;
            session.CharacterIndex = -1;
        }

        _ = SendToClientAsync(session, frame);
    }

    /// <summary>
    /// 改名回程：DG head <c>0x0B</c> 回包 → 25B CG 帧 <c>C1 19 A0 37</c>（★ 2026-11-05）。
    ///
    /// <para>原生 <c>sub_1403423F0</c> 的 <c>case 0xB</c> 是<b>就地构造</b>：门失败走
    /// <c>[DGCharacterNameChangeRecv] Invalid Account [%d](%s)(%I64d)</c> + 同族的 <c>CloseClient</c>
    /// （与本仓 <see cref="TryResolveCharacterOpSession"/> 的账号/句柄核对同一判据）；
    /// 门通过才把「旧名 10B + 新名 10B + 结果码」发回客户端。</para>
    ///
    /// <para>结果码语义由 DS 的 <c>WZ_RenameCharacter</c> 决定（本仓 <c>CRenameHandler</c> 按列 0 取），
    /// 本层只透传、不改判。</para>
    /// </summary>
    private void HandleCharacterRenameReply(CharacterOpsProtocol.DgIdentity identity, byte[] raw)
    {
        if (!TryResolveCharacterOpSession(identity, "rename", out ClientSession? session, out _))
        {
            return;
        }

        byte[] frame = CharacterOpsProtocol.BuildRenameReply(raw);
        string oldName = GameProtocol.ReadFixedString(raw.AsSpan(CharacterOpsProtocol.DgOffsetRenameOld,
            CharacterOpsProtocol.DgRenameNameBytes));
        string newName = GameProtocol.ReadFixedString(raw.AsSpan(CharacterOpsProtocol.DgOffsetRenameNew,
            CharacterOpsProtocol.DgRenameNameBytes));
        byte result = frame[24];

        // 成功（result != 0 才算改名落地？）—— 语义按 DS 返回值原样透传，本层不改角色名：
        // 客户端会重新拉一次列表，会话侧 +142 由下一次选角装载器写。这里只记日志。
        _log.Info(
            $"[Rename] session {session.Id}: '{oldName}' → '{newName}' result={result} " +
            $"→ CG C1 19 A0 37 (25B)");
        _ = SendToClientAsync(session, frame);
    }

    /// <summary>
    /// 选角回程：DG head 0x04 回包 → 140B CG 帧 <c>C3 8C A0 07</c>。
    ///
    /// <para>本重写版的会话对象远不如原版丰满，<see cref="CharacterOpsProtocol.BuildSelectReply"/>
    /// 只填 DS 回包里确实有对应字段的部分，其余留 0（详见其注释）。</para>
    /// </summary>
    private void HandleCharacterSelectReply(CharacterOpsProtocol.DgIdentity identity, byte[] raw)
    {
        if (!TryResolveCharacterOpSession(identity, "select", out ClientSession? session, out _))
        {
            return;
        }

        if (raw.Length < 6357)
        {
            _log.Warn($"[CharOps] session {session.Id}: DG select reply only {raw.Length}B; too short to project the CG reply");
            return;
        }

        // [43]=found —— DS 侧 0 表示角色不存在/未通过
        byte found = raw[43];
        byte[] frame = CharacterOpsProtocol.BuildSelectReply(raw);
        string selectedName = GameProtocol.ReadFixedString(raw.AsSpan(32, 11));
        if (session.MapMoveArrival.HasValue && session.MapMoveCharacterName != selectedName)
        { _log.Warn("[MapRoute] DS character differs from JS transfer identity"); _clientListener?.DropSession(session); return; }

        // ★ 2026-10-31 修 A20：S21 原生 sub_140347EB0 的三道断链门（一手伪码 :255/:284/:313）
        // ① CharacterIndex(reply+9144) == -1 ⇒ CloseClient(2045)
        // ② found(reply+43) == 0 ⇒ CloseClient(2051)，**不回 140B**
        // ③ CtlCode(reply+6356) & 1 ⇒ CloseClient(2057)（封号位）
        if (raw.Length >= MuServer.Protocol.CharacterWireLayout.CharacterIndex + 8
            && BinaryPrimitives.ReadInt64LittleEndian(
                raw.AsSpan(MuServer.Protocol.CharacterWireLayout.CharacterIndex, 8)) == -1)
        {
            _log.Warn($"[CharOps] session {session.Id}: DG select CharacterIndex=-1 ⇒ CloseClient（原生 :2045）");
            _clientListener?.DropSession(session);
            return;
        }

        if (found == 0)
        {
            _log.Warn($"[CharOps] session {session.Id}: DG select found=0 ⇒ CloseClient（原生 :2051，不回 140B）");
            _clientListener?.DropSession(session);
            return;
        }

        if ((raw[6356] & 1) != 0)
        {
            _log.Warn(
                $"[CharOps] session {session.Id}: CtlCode=0x{raw[6356]:X2} 封号位 ⇒ CloseClient（原生 :2057）");
            _clientListener?.DropSession(session);
            return;
        }

        session.CharacterName = selectedName;

        // ★ 2026-11-05：把 DS 分配的 CharacterIndex 落到会话（原生 obj+16）——
        //   F3/30 选项存档帧 [72..79] 的唯一来源。上面那道 -1 门已把它挡掉，
        //   所以能走到这里的值都是有效角色键。
        if (raw.Length >= MuServer.Protocol.CharacterWireLayout.CharacterIndex + 8)
        {
            session.CharacterIndex = BinaryPrimitives.ReadInt64LittleEndian(
                raw.AsSpan(MuServer.Protocol.CharacterWireLayout.CharacterIndex, 8));
        }

        // 选中角色后绑定属性模型 —— 洗点 / 加点链路的读写对象。
        // 加点是 CG 侧入口（0x0F 家族是洗点），此处先按 DS 实有字段装载。
        if (found != 0)
        {
            bool returningFromMapMove = session.MapMoveArrival.HasValue;
            session.Attributes = CharacterAttributes.FromDataServerSelectReply(raw);
            if (session.MapMoveArrival is { } arrival)
            {
                session.Attributes.MapNumber = arrival.Map;
                session.Attributes.PositionX = arrival.X;
                session.Attributes.PositionY = arrival.Y;
                session.MapMoveArrival = null;
                session.MapMoveCharacterName = null;
            }
            session.QuestState = raw.AsSpan(6357, QuestProtocol.BitfieldBytes).ToArray();

            // 背包账本 —— 原版装载器 sub_140405210 的 239 槽循环：
            //   清槽(sub_140378DE0) → sub_1403933B0(25B 记录, DS回包 +116 + 25*n)
            // 见 docs/背包槽312B权威布局_2026-09-18.md。
            session.Inventory = InventoryLedger.FromDataServerSelectReply(raw, _itemTable);
            InventoryLedger.DeriveAllSlots(session.Inventory, _itemTable);

            // ★ 第八轮：每对象技能表（原生 obj+1000）—— 选角回包 MagicList @6091 逐槽走 AddSkill 门。
            //   需求门对玩家恒适用（dword_1444D73D4 全库零写者 ⇒ 恒 0），所以「练过但如今不够需求」的
            //   技能在装载时就被丢掉 —— 原生同款，不擅自放宽。
            session.Skills = ObjectSkillList.FromDataServerMagicList(
                raw, session.Attributes, CombatPipeline.SkillRecordField);
            int skillRejected = session.Skills.RejectedRequireLevel + session.Skills.RejectedRequireEnergy
                + session.Skills.RejectedRequireLeadership + session.Skills.RejectedRequireClass;
            SkillAttackProtocol.AddDurationSkillListLoads(session.Skills.UsedSlots, skillRejected);
            if (session.Skills.UsedSlots > 0 || skillRejected > 0)
            {
                _log.Info(
                    $"[Skills] session {session.Id}: MagicList（选角回包 +{ObjectSkillList.MagicListOffset} 起 " +
                    $"{ObjectSkillList.MagicListBytes} B = 82 槽 × 3 B）装载 ⇒ 保留 {session.Skills.UsedSlots} 槽" +
                    (skillRejected > 0
                        ? $"，按原生需求门丢掉 Lv{session.Skills.RejectedRequireLevel}/" +
                          $"Ene{session.Skills.RejectedRequireEnergy}/Ldr{session.Skills.RejectedRequireLeadership}/" +
                          $"Cls{session.Skills.RejectedRequireClass}（sub_1404644B0 的 #1..#4 四条日志同义）"
                        : "（需求门零丢弃）"));
            }

            // 原版装载器 sub_140405210 尾部序列：+0x80=1（玩家）→ +24=3（游戏中）→ +142 名字绑定。
            session.Type = SessionType.Player;
            session.State = SessionState.InGame;
            session.CharNameBound = true;

            // ★ 2026-11-04 §五.1b：CtlCode → obj 516/520/524（原生同一装载器的同一位置）。
            //   必须排在 +24=3 之后 —— GetUser 的存活判据就是 State==InGame，写在前面拿不到实体。
            if (_objectTable?.GetUser(session.Id) is { } selectEntity)
            {
                (uint authority, uint authorityCode, uint penalty) =
                    CharacterOpsProtocol.DeriveAuthorityPenalty(raw[6356]);
                selectEntity.TrySet("Authority", authority);
                selectEntity.TrySet("AuthorityCode", authorityCode);
                selectEntity.TrySet("Penalty", penalty);

                // ★ 2026-11-04：同一装载器再往前两格 —— 原生
                //   `*((_WORD *)obj + 96) = *(_WORD *)(DS + 6408)` / `+ 97 = DS + 6410`，
                //   即果实已用加/减点在这里才落地。本仓此前**零处写**这两格 ⇒
                //   升级帧 +16/+20 恒 0（`BuildLevelUp` 只是读它们）。DS u16 一律小端（同 6338 MapNumber 口径）。
                selectEntity.TrySet("FruitAddPoint", BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(6408, 2)));
                selectEntity.TrySet("FruitSubPoint", BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(6410, 2)));

                // ★ 2026-11-04 R206：同一装载器再往后**四格**（伪码行 2793/2794 的 DS→obj 坐骑两字节，
                //   与行 2815/2816 的两个常量）。本仓此前这四格零处写，而消费者都在 ⇒
                //   外观帧 [64] 的坐骑位恒 0（`Viewport.cs`）、复活门恒 1000ms（`GameServerHost.Respawn.cs:53`
                //   读 +572，原生 4000+1000）、走路步进回落 250ms（`MovementProtocol` 读 +978，原生 400）。
                if (raw.Length >= 9138)
                {
                    selectEntity.TrySet("GiantMountType", raw[9136]);
                    selectEntity.TrySet("GiantMountStatus", raw[9137] & 1);
                }

                selectEntity.TrySet("MaxRegenTime", 4000);
                selectEntity.TrySet("MoveSpeed", 400);
            }
            else
            {
                _log.Warn($"[CharOps] session {session.Id}: 选角尾段取不到实体 ⇒ Authority/Penalty/果实点/坐骑/复活/步速八格未写（升级帧果实槽、外观帧 [64]、步长与复活门都会停在默认值）");
            }

            // ★ 2026-11-06（联动台账 §13.8 D-42 配套 GS 收尾）：进世界 0x40 扩展时序撤除。
            //   2026-10-25 JS 联动轮曾在选角完成时补发 C1 12 40（GG-01：让 JS 有账号状态记录，
            //   供 0x05/0x03/0x04/0x30 消费）——前置是本仓 JS 的 0x01 不建记录。JS 侧 D-42
            //   （0x01 成功当场建会话记录，2026-11-06 落码）后该前置已消失，原生形态恢复为：
            //   登录应答 [24..31] 定身份（HandleJoinLoginReply）、身份记录由 JS 登录腿自建，
            //   GS 不再有任何 0x40 发送点（原版唯一发送点在离线批量恢复 sub_1404355D0，
            //   本仓无该功能）。0x40 回程消费与 25 分支随之整体拆除。
            SendExPresence(session, reconnect: returningFromMapMove);
            SendWhisperDirectory(session, true);
            TickJoinUserCount();

            // ★ §四-27 装载写者收口：同步装载 DS 选角回包字段
            session.MapNumber = session.Attributes.MapNumber;
            session.SessionClass = session.Attributes.Class;
            session.Money = session.Attributes.Money;
            session.InventoryLevel = session.Attributes.ExtInventory;

            GameObject? go = _objectTable?.GetUser((int)session.Id);
            if (go is not null)
            {
                go.TrySet("Map", (ushort)session.Attributes.MapNumber);
                go.TrySet("X", (short)session.Attributes.PositionX);
                go.TrySet("Y", (short)session.Attributes.PositionY);
                go.TrySet("Class", session.Attributes.Class);
                go.TrySet("DBClass", session.Attributes.DBClass);
                // ★ 2026-11-05 G-49 装载腿：obj+332/336 = DefaultClassInfo 行内第 10/11 列（**F32**）。
                //   一手：装载器 sub_140405210 行 2809..2811 按 **obj 字节 180（职业号）** 取行，
                //   两次取值都不做类型转换（`p[83]/[84] = table[12*Class]`）；建表写者 sub_14033B130
                //   对前 6 列截断、对后 6 列原样拷位模式 ⇒ 两列是 float，不是 int。
                //   职业号**必须回读实体字节 180**（刚在上面写入），不用 attrs 别名兜底 ——
                //   两者一旦分叉，原生取的是 obj 那格的值。
                //   构造器 sub_14001AC80 行 93 用一条 QWORD -1 预置 332..339 ⇒ 越界/无表回落 -1f（NaN），不写 0。
                if (GameObjectStorage.TryGetU16(go, GameObjectProperties.Class, out ushort selectedClass))
                {
                    go.TrySet("VitalityToLife", _defaultClassInfo.VitalityToLife(selectedClass));
                    go.TrySet("EnergyToMana", _defaultClassInfo.EnergyToMana(selectedClass));
                }
                // ★ 2026-11-04 R215：**obj+183 ChangeUp 此前全仓零写者**，而它有三个生产读者
                //   （`GameServerHost.cs:2877` 任务资格门、`QuestObjectiveHooks.cs:280` 与 `:505`）。
                //   资格门的判据是**等值**（`TryResolveQuestRecord` 门④ `required != changeUp + 1 ⇒ 拒`），
                //   所以 ChangeUp 恒 0 时只有「职业列 = 1」的一转任务能过，**2..5 转的任务全线不可达**。
                //   一手装载器行 476：`obj+183 = DS[44] & 0xF`（attrs 侧同一式子早已解析，只差搬到实体）。
                go.TrySet("ChangeUp", session.Attributes.ChangeUp);
                go.TrySet("PKLevel", BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(6348, 4)));
                // sub_140405210 first calls sub_1404A4230, which initializes
                // Option@1368 to 3. A later OptionData load may override it.
                go.TrySet("Option", 3u);
                // ★ 2026-11-05 G-50：采矿握手两字段的**静值**必须显式建，否则门判错。
                //   原生对象构造函数（sub_14001AC80）没写 +2124/+2128，但清场路径
                //   （sub_1403BDC10 LABEL_64）把它们落成 `Stage=0 / Index=-1` —— 那对值就是
                //   「空闲」的定义，且 `Index` 的读侧一律带 `<= 0x658F` 无界前置 ⇒ 本仓若不建，
                //   未写过的 I32 读出 0，会被当成「已指向 0 号会话」，0x4C/00 的门 3 每次都拒。
                go.TrySet("MiningStage", MiningProtocol.IdleMiningStage);
                go.TrySet("MiningIndex", MiningProtocol.IdleMiningIndex);
                //   同族第三格：<c>Change(+780)</c> 的静值也是构造器显式写的（一手 <c>sub_14001AC80</c>
                //   `*(_QWORD*)(a1+780) = -1`）。采矿 00 支的门 `if (v5[195] >= 0) → 结果码 10` 读的就是它，
                //   本仓此前既不装载也不写 ⇒ 未写过的 I32 读出 0，门恒合 ⇒ 每一次 0x4C/00 都被 10 挡死。
                //   ⚠ 780 的**写者**（戒指形态号流 / <c>sub_1404AD190</c> 清场）本仓仍零接 ⇒ 这条门在
                //   接上写者之前只可能「不合」，不会误拒；登记见总账 G-50。
                go.TrySet("Change", -1);
                go.TrySet("Money", session.Attributes.Money);
                go.TrySet("ExtInventory", session.Attributes.ExtInventory);
                go.TrySet("ExtWarehouse", session.Attributes.ExtWarehouse);
                // ★ 2026-11-04 R208：任务资格门读的是**实体**上的 Reset/MasterLevel
                //   （`QuestProtocol.TryResolveQuestRecord` ← `GameServerHost.cs:2879-2885`），
                //   两支的承重性**不等**（变异实测）：Reset 此前全仓零写者 ⇒ 任何角色一进游戏就被按「0 转」裁决；
                //   MasterLevel 则由主树 DG 回帧那一腿（MasterSkillTreeProtocol.cs:226）在选角**之后**补写，
                //   ⇒ 本支补的是「选角完成 → 主树回帧」这段窗口里实体恒 0 的问题（原生在这段已是真值）。
                //   原生装载器无条件搬运：行 472 `obj+1924 = *(u16*)(DS+48)`、
                //   行 479 `obj+2320 = *(DWORD*)(DS+7428)`（attrs 侧同名解析已在 CharacterAttributes 里）。
                go.TrySet("MasterLevel", session.Attributes.MasterLevel);
                go.TrySet("Reset", session.Attributes.LevelProgression);
                // ⚠ 同族另三格（obj+2324 MasterReset ← DS[7432]、+2328 EnhanceReset ← DS[7436]、
                //   +2132/+2136 UseGuildMatching 对 ← DS[7440]/[7444]、+4016 DngPvpScore ← DS[7452]）
                //   本仓按名**零消费者** ⇒ 不接死腿，登记在总账 G-49。
                go.TrySet("Live", 1); go.TrySet("State", 1u); go.TrySet("PartyNumber", -1);
                go.TrySet("SummonIndex", -1);
                // ★ 2026-11-04 R209：原生装载器尾段一条**被整条漏掉的分支**（一手行 3046..3051）：
                //   `if (*(float*)(obj+252) == 0.0) { obj+540(State)=4; obj+562(DieRegen)=1;
                //   obj+568(RegenTime)=GetTickCount(); }` ⇒ 「带伤上线」的角色在原生一落地就是
                //   死亡待复活态，本仓此前只有 State=1 这一条 ⇒ 死者上线后**立刻能行动**
                //   （`ClientListener.cs:1103` 的 `DieRegen == 0` 门因此永远放行）。
                //   源值取 attrs 侧的**已装载** Life（原生也是在 2780 行装载 obj+252 之后才判）。
                //   闭环复核：复活支 `GameServerHost.Respawn.cs` 尾部会 `DieRegen=0` + `State=1`，
                //   其判据正是本轮 R206 补上的 MaxRegenTime(+572) ⇒ 不会把人永久冻死。
                if (CharacterOpsProtocol.ArrivesDying(session.Attributes.Derived[CharacterAttributes.DerivedLife]))
                {
                    go.TrySet("State", 4u);
                    go.TrySet("DieRegen", (byte)1);
                    go.TrySet("RegenTime", (uint)Environment.TickCount);
                }
                PreparePveStats(go);
            }

            CharacterRecalc.Recalculate(session.Attributes, session.Inventory, go: go, itemTable: _itemTable);
            frame = CharacterOpsProtocol.BuildSelectReplyWith(raw, session.Attributes);
            int usedSlots = InventoryLedger.CountUsed(session.Inventory);

            // 装载期网格重建 —— 原版「装载期显式重建」静态排除（3911A0 xref 全查无装载调用者），
            // 重写版按账本重建以维持「0x22 不覆盖已有物品」的可观察不变量（见
            // InventoryGrid.RebuildFromInventory 的取证链注释与 docs/入包网格系统取证_2026-09-20.md §五）。
            int gridRebuilt = session.Grid.RebuildFromInventory(session.Inventory, _itemTable, w => _log.Warn(w));

            if (raw.Length >= CharacterSaveSnapshot.SelectReplySize)
            {
                var snapshot = CharacterSaveSnapshot.Capture(raw);
                snapshot.CaptureInventoryBaseline(session.Inventory);
                session.SaveSnapshot = snapshot;
            }
            else
            {
                session.SaveSnapshot = null;
                _log.Warn($"[CharacterSave] session {session.Id}: select reply is incomplete; full snapshot unavailable");
            }

            _log.Info(
                $"[CharOps] session {session.Id}: inventory loaded — {usedSlots}/{InventoryLedger.SlotCount} slot(s) occupied, " +
                $"grid rebuilt {gridRebuilt} region(s)");
        }

        _log.Info(
            $"[CharOps] session {session.Id}: select found={found} name='{session.CharacterName}' " +
            $"map={raw[6338]} ctl={raw[6356]} → CG C3 8C A0 07 (140B)");
        _ = SendToClientAsync(session, frame);
        if (found != 0)
        {
            RememberBlockChatCharacterIndex(session, raw);
            RequestGensFamily(session, raw);
            RequestAmsData(session);
            RememberQuestDataServerState(session, raw);
            // ★ G-29：同一份选角回程也是「入场限次」的查询时机（唯一确认的 CharacterIndex 来源）。
            TryQueryEventEntryLimit(session, raw);
            RequestDeathRecovery(session, raw);
            RequestCharacterExtensions(session, raw);
            RequestPeriodicItemTimes(session);
            // ★ G-20：大师技能树 0x0D/00 读取（原生 sub_1403B75F0 的字段源）。
            if (raw.Length >= MuServer.Protocol.CharacterWireLayout.CharacterIndex + 8)
            {
                long masterCharacterIndex = BinaryPrimitives.ReadInt64LittleEndian(
                    raw[MuServer.Protocol.CharacterWireLayout.CharacterIndex..]);
                if (masterCharacterIndex >= 0) { RequestMasterSkillTree(session, masterCharacterIndex); }
            }
            ForgetCashShop(session);
            ForgetLabyrinthLeague(session);
            RequestHuntingOpen(session, raw);
            RequestBattlePass(session, raw);
            // ★ XSV-63：原生 entry 支发 F2/01 48B 查询（sub_140347EB0），DS 回 20+64N。
            RequestMonsterSoulConverter(session, raw);

            // ★ 2026-11-05 G-43 前置链：同一 handler 尾部连发 0x23/00 两支
            //   （原生 shard_014@0x140347EB0：`sub_140413100(i_2, objIdx, 0)` 紧跟
            //   `sub_140413100(n52, objIdx, 1)` —— 先 Type=0 按账号+名字、后 Type=1 按账号全域）。
            RequestPentagramJewelOptions(session);

            // ★ F-4：原版 DGCharacterInfoRecv（shard_014 0x140347EB0 @0x14034AFFA）在
            //   对象装载完成、出站初始化帧发完后调 OnCharacterEntry(index)；本仓等价点 =
            //   属性/背包/网格装载完 + 选角回帧已发出。found == 0 不进本支 ⇒ 不派发。
            _ = DispatchCharacterEntryHook(session);
        }
    }

    /// <summary>角色操作族回程的公共前置：定位会话 + 核对账号/句柄，不符即断链。</summary>
    private bool TryResolveCharacterOpSession(
        CharacterOpsProtocol.DgIdentity identity,
        string tag,
        out ClientSession session,
        out ClientListener listener)
    {
        session = null!;
        listener = _clientListener!;
        if (_clientListener is null
            || !_clientListener.TryGetSession(identity.Session, out ClientSession? found)
            || found is null)
        {
            _log.Warn($"[CharOps] DG {tag} reply for unknown session {identity.Session}; dropped");
            return false;
        }

        if (!string.Equals(found.AccountId, identity.Account, StringComparison.Ordinal)
            || identity.Handle != CharacterListProtocol.DgHandle)
        {
            _log.Warn(
                $"[CharOps] session {found.Id}: DG {tag} reply identity mismatch " +
                $"(account={identity.Account}, handle={identity.Handle}) → closing client");
            _clientListener.DropSession(found);
            return false;
        }

        CompleteCharacterRequest(found, identity.Head);
        session = found;
        return true;
    }

    /// <summary>建角回程：DG head 0x02 的 80B 回包 → 46B CG 帧 <c>C1 2E A0 34</c>。</summary>
    private void HandleCharacterCreateReply(CharacterOpsProtocol.DgIdentity identity, byte[] raw)
    {
        if (!TryResolveCharacterOpSession(identity, "create", out ClientSession? session, out _))
        {
            return;
        }

        byte[] frame = CharacterOpsProtocol.BuildCreateReply(raw);
        byte result = frame[4];
        frame[44] = (byte)session.FrameCount;
        _log.Info($"[CharOps] session {session.Id}: create result={result} slot={frame[15]} → CG C1 2E A0 34 (46B)");
        _ = SendToClientAsync(session, frame);
    }

    /// <summary>
    /// Slice-3 回程：DataServer 的 DGCharacterList 回包 → CG 应答 <c>C4 &lt;len16&gt; A0 53 …</c>。
    ///
    /// 原版 <c>sub_1403469C0</c> 从回包 +10/+12/+24 核对会话/账号/句柄，不符即
    /// <c>Invalid Account</c> → <c>CloseClient</c>（症状：进图后被踢），这里照做。
    /// </summary>
    private void HandleCharacterListReply(CharacterListProtocol.ListReply reply, byte[] raw)
    {
        ClientListener? listener = _clientListener;
        if (listener is null || !listener.TryGetSession(reply.Session, out ClientSession? session) || session is null)
        {
            _log.Warn($"[CharList] DG reply for unknown session {reply.Session}; dropped");
            return;
        }

        if (!string.Equals(session.AccountId, reply.Account, StringComparison.Ordinal)
            || reply.Handle != CharacterListProtocol.DgHandle)
        {
            _log.Warn(
                $"[CharList] session {session.Id}: DG reply identity mismatch " +
                $"(account={reply.Account}, handle={reply.Handle}) → closing client");
            listener.DropSession(session);
            return;
        }

        CompleteCharacterRequest(session, 0x01);
        byte[] frame = CharacterListProtocol.BuildListReply(raw);
        byte[] notice = CharacterListProtocol.BuildWelcomeNotice(session.LanguageType);
        byte[] classConfig = CharacterListProtocol.BuildClassConfigFrame();
        _log.Info(
            $"[CharList] session {session.Id}: {reply.CharacterCount} character(s) → " +
            $"CG C4 {frame.Length}B (moveCnt={reply.MoveCount}, createCount={reply.CreateCount}) " +
            $"+ C1 0D {notice.Length}B + C2 A0 E5 {classConfig.Length}B");
        // ★ G-51：原版 sub_1403469C0 尾段三帧是同一函数内**顺序连发**；这里必须走
        //   同一个 Task 顺序 await，三次 `_ = SendToClientAsync` 会各自抢 _sendLock，帧序不保证。
        _ = SendCharacterListBundleAsync(session, frame, notice, classConfig);
    }

    /// <summary>
    /// G-51：按原生帧序（列表 → 欢迎公告 → 职业配置表）顺序下发三帧。
    /// 每帧独立过 <c>SendToClientAsync</c> 是因为 C4 帧要套 DESX 信封、C2 帧只走仿射，
    /// 不能把三帧拼成一次写；顺序由本 Task 内的 await 保证（跨生产者插队与原版同）。
    /// </summary>
    private async Task SendCharacterListBundleAsync(
        ClientSession session, byte[] list, byte[] welcomeNotice, byte[] classConfig)
    {
        await SendToClientAsync(session, list).ConfigureAwait(false);
        await SendToClientAsync(session, welcomeNotice).ConfigureAwait(false);
        await SendToClientAsync(session, classConfig).ConfigureAwait(false);
    }

    /// <summary>
    /// Slice-2 tail return path: JoinServer login reply → client.
    ///
    /// Native <c>JGConnectAccountRecv</c> @0x1403A25B0 reads the session index at reply+4 and the
    /// result code at reply+46, then answers the client with the fixed 5-byte frame
    /// <c>C1 05 22 FE &lt;code&gt;</c>. Result 25 closes the socket without a reply. For every other
    /// non-success code the client receives the JoinServer code verbatim, except once the
    /// per-connection attempt counter has reached 3, where the native substitutes 8.
    ///
    /// Not modelled (deliberate): the native also has two branches that push a 56-byte
    /// <c>C1 38 02</c> disconnect frame to the JoinServer. Both are gated on bytes the native
    /// JoinServer never writes into its own reply — reply+47 and reply+52..53 are stack residue
    /// (see JoinServer 总账 8.1), and the second is further gated on <c>dword_1444D4264</c>,
    /// which is 0 in this deployment and never assigned by code. Neither branch can be
    /// reproduced deterministically, so the rewrite treats them as not taken.
    /// </summary>
    internal void HandleJoinLoginReply(byte[] raw)
    {
        if (!JoinAuthProtocol.TryParseJoinReply(raw, out JoinAuthProtocol.JoinReply reply))
        {
            return; // 80B 门由分派器保证；此路只处理登录应答
        }

        ClientListener? listener = _clientListener;
        if (listener is null || !listener.TryGetSession(reply.ClientIndex, out ClientSession? session) || session is null)
        {
            _log.Warn($"[Auth] JoinServer reply for unknown session {reply.ClientIndex} (result={reply.Result}); dropped");
            return;
        }

        if (session.State == SessionState.InGame)
        {
            _log.Warn($"[Auth] unsolicited/duplicate 80B reply for in-game session {session.Id}; ignored");
            return;
        }

        if (reply.Result == JoinAuthProtocol.ResultJoinFail)
        {
            _log.Warn($"[Auth] session {session.Id}: JoinServer result {reply.Result} → closing client (no reply frame)");
            listener.DropSession(session);
            return;
        }

        byte code;
        if (reply.Result == JoinAuthProtocol.ResultSuccess)
        {
            code = JoinAuthProtocol.ResultSuccess;
            session.AccountId = reply.Account;
            session.Authenticated = true;
            session.State = SessionState.LoggedIn;   // 原版 sub_1403A25B0 写 +24 = 2
            // ★ 2026-11-05（取证后补 25 语义轮）：原生成功支在同一处把应答 [24..31] 搬进
            //   obj+8（`*(_QWORD *)(v3 + 8) = *(_QWORD *)(a1 + 24)`，shard_015@0x1403a25b0）——
            //   即「账号句柄」的原生来源是**登录应答**，不是 0x40 回程。本仓的会话身份槽 =
            //   JoinAccountIndex（换服/仓库/商店取件的判据列），此前只在 0x40 回程设置，
            //   一旦 JS 侧复刻 0x01 建记录（D-42）⇒ 0x40 回 25 ⇒ 身份那一路静默降级
            //   （联动台账 §13.8）。这里按原生同位补读，登录即定身份。
            long loginAccountIndex = BinaryPrimitives.ReadInt64LittleEndian(reply.Raw.AsSpan(24, 8));
            if (loginAccountIndex > 0)
            {
                session.JoinAccountIndex = loginAccountIndex;
            }
            else
            {
                // 原生是逐字节复制（原生 JS 成功支恒写真值）；这里守 >0 防假体/异常应答的
                // 零窗口把缺省 -1 变 0 —— 下游判据列是 `< 0` 拒绝，0 会被当合法身份放行。
                _log.Warn($"[Auth] session {session.Id}: login reply has no usable AccountIndex at [24..31] "
                    + "（原生 obj+8 ← a1+24 同位；本仓保持 -1 待 0x40 回程补）");
            }
            _log.Info($"[Auth] session {session.Id}: account={reply.Account} authenticated (result=1, state→LoggedIn)");
        }
        else
        {
            code = session.LoginAttempts >= JoinAuthProtocol.MaxLoginAttempts
                ? JoinAuthProtocol.ClientTooManyAttempts
                : reply.Result;
            _log.Info($"[Auth] session {session.Id}: login rejected (joinResult={reply.Result}, attempts={session.LoginAttempts}) → client code {code}");
        }

        byte[] frame = JoinAuthProtocol.BuildClientLoginReply(code);
        _ = SendToClientAsync(session, frame);

        // ★ 2026-10-25 JS 联动轮（原 sub_1403A25B0 中段）：重复登录 result=3 且本连接已试 ≥2 次 ⇒
        //   本地扫同账号在服会话并关闭（sub_1403F3830(…, 2) 的同服支），让下一次登录可成。
        //   另一支（门 56 通过时发 C1 0E 30 账号查询让 JS 跨服找属主）的门语义未取证 ⇒ 不接，登记。
        if (reply.Result == 3 && session.LoginAttempts >= JoinAuthProtocol.MaxLoginAttempts
            && _clientListener is { } listener2)
        {
            foreach (int otherId in listener2.SessionIds)
            {
                if (otherId == session.Id
                    || !listener2.TryGetSession(otherId, out ClientSession? other) || other is null
                    || other.IsClosing || other.State != SessionState.InGame
                    || !string.Equals(other.AccountId, reply.Account, StringComparison.Ordinal))
                {
                    continue;
                }

                _log.Info($"[Auth] duplicate login account={reply.Account}: closing in-server session {otherId} (join result 3)");
                listener2.DropSession(other);
            }
        }
    }

    /// <summary>
    /// ★ 2026-10-25 换服轮（GG-04）：目标服侧换服接管鉴权 —— 原 <c>sub_14041CC00</c>
    /// （内码 <c>0xB1/sub 01</c> CGMapServerMoveAuthRecv）逐支对齐：
    /// <list type="number">
    /// <item>会话态门：原生 <c>+0x18 != 1</c>（非 Connected）⇒ <c>[CloseClient]</c> 日志 + 关会话
    /// （拆除路径自会发 <c>C1 38 02</c>）；</item>
    /// <item>票据门：配置了 <see cref="GameServerConfig.JoinMoveAuthTicket"/> 时与帧
    /// <c>[0x30..0x44]</c> 整体比对，不符 ⇒ 回 <c>C1 05 90 00 06</c>，不发 0x04
    /// （原生比对全局 DAT_1444D428C 族；空配置 = 宽松放行，登记差异）；</item>
    /// <item>防重发门：<c>+0x1C</c> 非零静默；通过则尝试计数 +1、窗口置 1、<c>+0xD69</c> 置位，
    /// 发 48B <c>C1 30 04</c>（账号明文 = 客户端帧 [4..0xE] XOR 解码；回显/stamp 原样）。</item>
    /// </list>
    /// 原生还记两个 GetTickCount 时间戳（<c>+0x5C/+0x64</c>）与客户端 tick（<c>+0x60</c>）——
    /// 本仓无消费者，仅日志（登记）。
    /// </summary>
    internal void HandleMapServerMoveAuth(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (session.State != SessionState.Connected)
        {
            _log.Warn($"[CloseClient] [fName:CGMapServerMoveAuthRecv,line:0xE87] session {session.Id}: state={session.State} ≠ Connected → dropping");
            _clientListener?.DropSession(session);
            return;
        }

        if (!JoinServerLinkProtocol.TryParseMapMoveAuth(packet, out JoinServerLinkProtocol.MapMoveAuthRequest auth))
        {
            _log.Warn($"[MapMoveAuth] session {session.Id}: malformed 0xB1 frame ({packet.Length}B); dropped");
            return;
        }

        byte[]? ticket = _config.JoinMoveAuthTicket;
        if (ticket is { Length: 21 } && !auth.Ticket.AsSpan().SequenceEqual(ticket))
        {
            _log.Warn(
                $"[MapMoveAuth] session {session.Id}: ticket mismatch for account={auth.Account} → C1 05 90 00 06");
            _ = SendToClientAsync(session, JoinServerLinkProtocol.BuildMoveResultReply(6));
            return;
        }

        if (session.MapMoveAuthWindow != 0)
        {
            return; // 原 +0x1C != 0：静默防重发
        }

        if (!TryGetJoinServerUpstream(out UpstreamConnection? upstream))
        {
            _log.Warn($"[MapMoveAuth] session {session.Id}: JoinServer upstream not connected; auth dropped");
            return;
        }

        session.MapMoveAuthAttempts++;
        session.MapMoveAuthWindow = 1;
        session.MapMoveAuthSent = true;
        byte[] frame = JoinServerLinkProtocol.BuildReconnectRequest(
            (ushort)session.Id, auth.Account, auth.AccountEcho, auth.StateStamp, (ushort)_config.ServerCode);
        if (upstream.TrySendToUpstream(frame))
        {
            _log.Info(
                $"[JoinServer] map move auth: session={session.Id} account={auth.Account} clientTick={auth.ClientTick} " +
                $"→ JG C1 30 04 ({frame.Length}B) [ticket {(ticket is null ? "off" : "on")}]");
        }
    }

    /// <summary>
    /// ★ 换服轮：0x03 换服应答（72B <c>C1 48 03</c>）—— 源服侧，原 <c>sub_1403A2B10</c>
    /// （case 3）逐支对齐。门禁与会话存活判据同 case 2（索引有效 ∧ 账号相等 ∧ 身份
    /// <c>-2</c> 或 = 会话 <see cref="ClientSession.JoinAccountIndex"/>；未采纳时跳过身份栏），
    /// 失败 ⇒ 日志 + CloseClient（原版行为，无回帧）。
    /// <list type="bullet">
    /// <item>status 0（失败）：回 40B 全零指路帧（<c>C3 28 90 01</c> 载荷全零 = 客户端判失败）。
    /// 原生同帧（memset 后发送）并置会话 <c>+540=2</c>；原生还发 effect 259 —— 未实装，登记。</item>
    /// <item>status 55（限流）：回 <c>C1 08 55 95 55 &lt;本服服码&gt;</c>；剩余秒只进日志
    /// （原生进 effect 940，未实装，登记）。</item>
    /// <item>status 1（成功）：按回显 <c>[46..47]</c> 目标服码查 <c>MoveTargetServers</c>：
    /// 命中 ⇒ 置 <c>MapMoveDeparting</c> 并回 <c>C3 28 90 01 &lt;IP&gt;&lt;port&gt;&lt;code&gt;&lt;16B tick&gt;</c>；
    /// 未命中 ⇒ 发 <c>C1 12 10</c> CHANGE（18B，原 <c>sub_1403A2B10:100</c> 兜底支）+ 全零指路帧。</item>
    /// </list>
    /// </summary>
    private void HandleJoinMoveReply(JoinServerLinkProtocol.MoveReply move)
    {
        ClientListener? listener = _clientListener;
        if (listener is null || !listener.TryGetSession(move.SessionIndex, out ClientSession? session) || session is null
            || session.IsClosing)
        {
            return;
        }

        if (!TryPassJoinIdentityGate(session, move.Account, move.Identity, "JGMapServerMoveRecv"))
        {
            return; // 门禁失败：原版 CloseClient 已在 Gate 内执行
        }

        lock (session.ActionSync)
        {
            if (session.MapMoveTargetServer is not { } expected || move.TargetServerCode != expected)
            { _log.Warn($"[MapRoute] unsolicited/mismatched move reply for slot {session.Id}"); return; }
            session.MapMoveTargetServer = null;

            switch (move.Status)
            {
                case 0:
                    _ = SendToClientAsync(session, JoinServerLinkProtocol.BuildMoveRedirect(null, 0, 0, default));
                    _log.Info($"[JoinServer] move rejected: session={session.Id} account={move.Account} → zeroed redirect (C3 28 90 01)");
                    break;

                case 55:
                    _ = SendToClientAsync(
                        session, JoinServerLinkProtocol.BuildMoveRateLimitedReply((ushort)_config.ServerCode));
                    _log.Info(
                        $"[JoinServer] move rate-limited: session={session.Id} account={move.Account} retryAfter={move.RetryAfterSeconds}s");
                    break;

                default:
                    if (move.Status != 1)
                    {
                        _ = SendToClientAsync(session, JoinServerLinkProtocol.BuildMoveRedirect(null, 0, 0, default));
                        break;
                    }
                    if (_config.MoveTargetServers.TryGetValue(move.TargetServerCode, out (string Ip, ushort Port) target))
                    {
                        session.MapMoveDeparting = true;
                        // ★ 2026-10-31 修 A14/A15：原生 sub_1403A2B10 成功支写 ClosingGuard=1 + CloseTick=GetTickCount，
                        //   由 gObjSecondProc 在 30s 后断链（sub_1404AF910:150..156）。
                        session.ClosingGuard = true;
                        session.CloseTick = (uint)Environment.TickCount64;
                        // ★ 2026-11-05 G-61：原生关链成功支同时把 obj+30 置 6（6 秒倒计时），
                        //   本仓此前只写会话侧 ClosingGuard/CloseTick ⇒ 五支 CloseCount>0 门恒不合。
                        //   由 GroundTickLoop 的 1s 拍逐秒递减（TickClosingSessions）。
                        if (_objectTable?.GetUser(session.Id) is { } departingGo)
                        {
                            GameObjectCloseFlow.TryBegin(departingGo, closeType: 0);
                        }
                        _ = SendToClientAsync(
                            session, JoinServerLinkProtocol.BuildMoveRedirect(target.Ip, target.Port, move.TargetServerCode, move.TickBlock));
                        _log.Info(
                            $"[JoinServer] move accepted: session={session.Id} account={move.Account} → server {move.TargetServerCode} " +
                            $"at {target.Ip}:{target.Port} (C3 28 90 01, tick={Convert.ToHexString(move.TickBlock)})");
                    }
                    else
                    {
                        // 原生兜底：本服服务器表查不到目标服 ⇒ 0x10 CHANGE 通知 JS + 全零指路帧。
                        if (TryGetJoinServerUpstream(out UpstreamConnection? upstream))
                        {
                            upstream.TrySendToUpstream(JoinServerLinkProtocol.BuildChangeNotice((ushort)session.Id, session.AccountId ?? move.Account));
                        }

                        _ = SendToClientAsync(session, JoinServerLinkProtocol.BuildMoveRedirect(null, 0, 0, default));
                        _log.Warn(
                            $"[JoinServer] move accepted but target {move.TargetServerCode} not in MoveTargetServers: " +
                            $"session={session.Id} → CHANGE notice + zeroed redirect");
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// ★ 换服轮：0x04 重连应答（88B <c>C1 58 04</c>）—— 目标服侧，原 <c>sub_1403A2F40</c>
    /// （case 4）逐支对齐：
    /// <list type="number">
    /// <item>在途窗口递减，递减前为 0 ⇒ <c>[CloseClient]</c>（未发起却收到应答）；</item>
    /// <item><c>0xD69</c>（鉴权已发）为 0 ⇒ <c>[CloseClient]</c>；</item>
    /// <item>会话态非 Connected ⇒ 发 0x02 下线后 return；</item>
    /// <item>result=1 且 bloc=0 且 AccountLevel 过容量门（原生 <c>DAT_1444d4264 &lt;= level</c>，
    /// 阈值未取证 ⇒ 0 恒过，登记）⇒ <b>接管</b>：账号/身份（<c>[80..87]</c> →
    /// <see cref="ClientSession.JoinAccountIndex"/>）采纳、会话态置 LoggedIn、回
    /// <c>C1 05 90 00 01</c>、随后触发角色列表请求（原 <c>FUN_14034cea0</c> → DS）；</item>
    /// <item>result=1 但 bloc≠0 ⇒ 发 0x02 + 回码 5；AccountLevel 低于门 ⇒ 发 0x02 + 回码 9；</item>
    /// <item>result≠1 ⇒ 回码 = result（尝试 &gt;2 改 8）。</item>
    /// </list>
    /// 原生成功支另有的 <c>DAT_1444d42bc</c> 可选前置帧（<c>C1 05 F8 38</c>）来源未取证 ⇒ 不实装，登记。
    /// </summary>
    private void HandleJoinReconnectReply(JoinServerLinkProtocol.ReconnectReply reconnect)
    {
        ClientListener? listener = _clientListener;
        if (listener is null || !listener.TryGetSession(reconnect.SessionIndex, out ClientSession? session) || session is null)
        {
            return;
        }

        int window = session.MapMoveAuthWindow;
        session.MapMoveAuthWindow = window - 1;
        if (window == 0)
        {
            _log.Warn($"[CloseClient] [fName:JGMapServerMoveAuthRecv,line:0x117] session {session.Id}: reconnect reply without pending auth");
            listener.DropSession(session);
            return;
        }

        if (!session.MapMoveAuthSent)
        {
            _log.Warn($"[CloseClient] [fName:JGMapServerMoveAuthRecv,line:0x11D] session {session.Id}: reconnect reply but 0xB1 never sent");
            listener.DropSession(session);
            return;
        }

        if (session.State != SessionState.Connected)
        {
            SendJoinDisconnect(session);
            return;
        }

        if (reconnect.Result == 1)
        {
            if (reconnect.BlocCode != 0)
            {
                SendJoinDisconnect(session);
                _ = SendToClientAsync(session, JoinServerLinkProtocol.BuildMoveResultReply(5));
                _log.Warn($"[JoinServer] reconnect blocked: session={session.Id} account={reconnect.Account} bloc={reconnect.BlocCode} → code 5");
                return;
            }

            session.State = SessionState.LoggedIn;               // 原 +0x18 = 2
            session.AccountId = reconnect.Account;
            session.Authenticated = true;
            session.JoinAccountIndex = (long)reconnect.AccountIndex;   // 原 *(qword*)(obj+8) = reply[80..87]
            session.AccountLevel = reconnect.AccountLevel == ushort.MaxValue ? 0 : reconnect.AccountLevel;
            session.AccountLevelLoaded = reconnect.AccountLevel != ushort.MaxValue;
            session.AccountExpireDate = reconnect.ExpireDate;
            session.AccountExpireUnixTime = ParseAccountExpiry(reconnect.ExpireDate);
            session.MapMoveArrival = (reconnect.Map, reconnect.MapX, reconnect.MapY);
            session.MapMoveCharacterName = reconnect.CharacterName;
            _ = SendToClientAsync(session, JoinServerLinkProtocol.BuildMoveResultReply(1));
            _log.Info(
                $"[ObjectManager][{session.Id}] AddAccountInfo ({reconnect.Account}) — take-over accepted " +
                $"(accountIndex={reconnect.AccountIndex}, lastServer={reconnect.LastServerCode}, map={reconnect.Map}, level={reconnect.AccountLevel})");
            HandleCharacterListRequest(session);                 // 原 FUN_14034cea0 → DS 角色列表
            return;
        }

        byte code = session.MapMoveAuthAttempts > 2 ? (byte)8 : reconnect.Result;
        _ = SendToClientAsync(session, JoinServerLinkProtocol.BuildMoveResultReply(code));
        _log.Warn(
            $"[JoinServer] reconnect rejected: session={session.Id} account={reconnect.Account} " +
            $"result={reconnect.Result} (accountIndex={reconnect.AccountIndex}) → client code {code}");
    }

    /// <summary>
    /// ★ 换服轮：JS 回帧门禁（原 <c>sub_1403A22E0</c> case 2/3/5 共用前段）——
    /// 会话存活 ∧ 账号相等 ∧ 帧身份 <c>= -2</c> ∨ = 会话身份。会话身份未采纳
    /// （<see cref="ClientSession.JoinAccountIndex"/> &lt; 0）时按「发 0 收 0」口径
    /// 与原生 <c>obj+8</c> 初始值 0 等价（0x01/0x40 应答都不写该栏）。
    /// 失败按原版：<c>[JG…] Invalid Account</c> 日志 + CloseClient。
    /// </summary>
    private bool TryPassJoinIdentityGate(ClientSession session, string replyAccount, ulong replyIdentity, string tag)
    {
        if (!string.IsNullOrEmpty(session.AccountId)
            && !string.Equals(session.AccountId, replyAccount, StringComparison.Ordinal))
        {
            _log.Warn($"[{tag}] Invalid Account [{session.Id}]({replyAccount}) — account mismatch, local={session.AccountId}");
            _clientListener?.DropSession(session);
            return false;
        }

        ulong expected = session.JoinAccountIndex >= 0 ? (ulong)session.JoinAccountIndex : 0;
        if (replyIdentity != unchecked((ulong)-2) && replyIdentity != expected)
        {
            _log.Warn(
                $"[{tag}] Invalid Account [{session.Id}]({replyAccount}) — identity mismatch " +
                $"(reply={replyIdentity}, session={expected})");
            _clientListener?.DropSession(session);
            return false;
        }

        return true;
    }


    /// <summary>
    /// ★ 2026-10-25 JS 联动轮：JoinServer 回帧按帧 <c>[2]</c> 分派 —— 复刻原版 GS 的
    /// JS 链路分派器 <c>sub_1403A22E0</c>（此前只认 80B 0x01 登录应答，其余整类丢弃，
    /// = 链路缺陷档 GG-05/06/08 一族）。
    ///
    /// <list type="bullet">
    /// <item>0x01（80B）：登录应答 —— 直接走既有登录路径 <see cref="HandleJoinLoginReply"/>。
    ///   ★ 2026-11-06（联动台账 §13.8 D-42 配套 GS 收尾）：旧实现先按会话在途 <c>C1 12 40</c>
    ///   计数把同形帧分流成 restore 应答 —— 那是为进世界 0x40 扩展时序服务的分流；发送撤除后
    ///   本服不再产生任何 0x40 请求，80B 帧只有登录应答一种身份（原生 <c>sub_1403A22E0</c> case 1 同形）。
    ///   对已 InGame 会话的迟到/乱入 80B 帧由 <see cref="HandleJoinLoginReply"/> 的在-game 门告警丢弃；</item>
    /// <item>0x02（40B）：下线应答 —— 校验账号/身份后关会话（原 case 2 → <c>sub_1403F3830(…,0)</c>；
    ///   身份校验「-2 或相等」自换服轮起按 <see cref="ClientSession.JoinAccountIndex"/> 补全）；</item>
    /// <item>0x03（72B）：换服应答 —— 源服侧消费（原 case 3 → <c>sub_1403A2B10</c>，
    ///   <see cref="HandleJoinMoveReply"/>；GG-04 落地）；</item>
    /// <item>0x04（88B）：重连应答 —— 目标服侧消费（原 case 4 → <c>sub_1403A2F40</c>，
    ///   <see cref="HandleJoinReconnectReply"/>；采纳 <c>[80..87]</c> AccountIndex 为会话身份）；</item>
    /// <item>0x30（32B）：强踢 —— 关会话（原 case 48 → <c>sub_1403A35D0</c>；校验失败的原版尾部
    ///   仍按索引 CloseClient ⇒ 本仓对号内会话一律关，账目不符只记日志）；</item>
    /// <item>0x42（40B）：账号通知 —— 关会话（原 case 66 → <c>sub_1403F3830(…,2)</c>）；</item>
    /// <item>0x40（12B）：人数广播 —— 入 300 槽服表（原 case 64 由 FreeChannelSwitch 特性门把守，
    ///   消费面未建模 ⇒ 只存不消费，登记）；</item>
    /// <item>0x41（6B）：槽位下线 —— 清服表（原 case 65）；</item>
    /// <item>0x50（93B）：服务数据回放 —— 按 IP 入表（原 case 80 → <c>sub_1402BA100</c>；无消费面，登记）；</item>
    /// <item>0x00（8B ACK）：<b>原版分派器无此 case</b> ⇒ 忽略对齐（GG-08 仲裁：不实装注册回读）。</item>
    /// </list>
    /// </summary>
    internal void OnJoinServerFrame(string upstreamName, byte[] raw)
    {
        if (raw.Length < 3)
        {
            return;
        }

        // 0x01 登录应答与链路族共表分派：80B 帧交给既有登录路径，其余按 [2] 走链路族。
        if (raw[2] == JoinAuthProtocol.JoinHead)
        {
            HandleJoinLoginReply(raw);
            return;
        }

        switch (raw[2])
        {
            case 0x05:
                HandleAccountLevelReply(raw);
                break;
            case 0x02 when JoinServerLinkProtocol.TryParseDisconnectAck(raw, out JoinServerLinkProtocol.DisconnectAck ack):
                HandleJoinDisconnectAck(ack);
                break;
            case 0x03 when JoinServerLinkProtocol.TryParseMoveReply(raw, out JoinServerLinkProtocol.MoveReply move):
                HandleJoinMoveReply(move);
                break;
            case 0x04 when JoinServerLinkProtocol.TryParseReconnectReply(raw, out JoinServerLinkProtocol.ReconnectReply reconnect):
                HandleJoinReconnectReply(reconnect);
                break;
            case 0x30 when JoinServerLinkProtocol.TryParseForceLogout(raw, out JoinServerLinkProtocol.ForceLogout kick):
                HandleJoinForceLogout(kick);
                break;
            case 0x42 when JoinServerLinkProtocol.TryParseAccountNotification(raw, out JoinServerLinkProtocol.AccountNotification notice):
                HandleJoinAccountNotification(notice);
                break;
            case 0x40 when JoinServerLinkProtocol.TryParseServerCount(raw, out JoinServerLinkProtocol.ServerCount count):
                HandleJoinServerCount(count);
                break;
            case 0x41 when JoinServerLinkProtocol.TryParseServerOffline(raw, out ushort offlineCode):
                _joinServerCounts.TryRemove(offlineCode, out _);
                _log.Info($"[JoinServer] server code {offlineCode} went offline (C1 06 41)");
                break;
            case 0x50 when JoinServerLinkProtocol.TryParseServerInfoReplay(raw, out JoinServerLinkProtocol.ServerInfoReplay replay):
                _clientIpControl.Verify(replay.IpAddress);
                _joinServerInfo.Set(replay.IpAddress, replay.InfoBlob);
                _log.Info($"[JoinServer] server-info replay: ip={replay.IpAddress} blob={replay.InfoBlob.Length}B (IP verified for connection control)");
                break;
            default:
                // 含 8B 注册 ACK（C1 08 00）——原版分派器无 case 0x00，忽略即对齐；帧已在 census 记账。
                break;
        }
    }

    private void HandleJoinDisconnectAck(JoinServerLinkProtocol.DisconnectAck ack)
    {
        if (_clientListener is null
            || !_clientListener.TryGetSession(ack.SessionIndex, out ClientSession? session) || session is null
            || session.IsClosing)
        {
            return; // 会话已随本地拆除路径消失 —— 应答只作确认，无事可做
        }

        if (!string.IsNullOrEmpty(ack.Account)
            && !string.Equals(session.AccountId, ack.Account, StringComparison.Ordinal))
        {
            // 原 case 2 账号不符即静默不动作
            _log.Warn($"[JoinServer] disconnect ack account mismatch (session={ack.SessionIndex}, ack={ack.Account}, local={session.AccountId})");
            return;
        }

        // ★ 2026-10-25 换服轮：身份门补全（原 case 2 的「obj+8 == -2 或 == 帧身份」，此前未建模跳过）。
        //   仅在会话已采纳身份（>= 0）时校验；不符按原版静默不动作（不关会话）。
        if (session.JoinAccountIndex >= 0
            && ack.Identity != unchecked((ulong)-2)
            && ack.Identity != (ulong)session.JoinAccountIndex)
        {
            _log.Warn(
                $"[JoinServer] disconnect ack identity mismatch (session={ack.SessionIndex}, " +
                $"ack={ack.Identity}, local={session.JoinAccountIndex}); no action per native case 2");
            return;
        }

        _log.Info($"[JoinServer] disconnect ack session={ack.SessionIndex} result={ack.Result} → closing client");
        _clientListener.DropSession(session);
    }

    private void HandleJoinForceLogout(JoinServerLinkProtocol.ForceLogout kick)
    {
        if (_clientListener is null
            || !_clientListener.TryGetSession(kick.SessionIndex, out ClientSession? session) || session is null)
        {
            _log.Warn($"[JoinServer] force logout for unknown session {kick.SessionIndex} (account={kick.Account})");
            return;
        }

        if (!string.IsNullOrEmpty(kick.Account)
            && !string.Equals(session.AccountId, kick.Account, StringComparison.Ordinal))
        {
            // 原 sub_1403A35D0 校验失败走日志 + CloseClient 尾 —— 仍按索引关闭（照抄）
            _log.Warn($"[JoinServer] force logout account mismatch (session={kick.SessionIndex}, kick={kick.Account}, local={session.AccountId}); closing anyway per native tail");
        }
        else
        {
            _log.Info($"[JoinServer] force logout session={kick.SessionIndex} account={kick.Account} (duplicate login elsewhere)");
        }

        _clientListener.DropSession(session);
    }

    private void HandleJoinAccountNotification(JoinServerLinkProtocol.AccountNotification notice)
    {
        // 原 case 66 → sub_1403F3830(…, 2)：与强踢同走 CharacterGameCloseSet。0x30 查询/GM 侧的
        // 通知本仓无差异化动作 ⇒ 关会话 + 日志（消费面登记在链路缺陷档 GG-06）。
        if (_clientListener is null
            || !_clientListener.TryGetSession(notice.SessionIndex, out ClientSession? session) || session is null)
        {
            return;
        }

        _log.Info($"[JoinServer] account notification session={notice.SessionIndex} account={notice.Account} → closing client");
        _clientListener.DropSession(session);
    }

    private void HandleJoinServerCount(JoinServerLinkProtocol.ServerCount count)
    {
        bool known = _joinServerCounts.TryGetValue(count.ServerCode, out JoinServerLinkProtocol.ServerCount previous);
        _joinServerCounts[count.ServerCode] = count;
        if (!known || previous.Current != count.Current || previous.Maximum != count.Maximum)
        {
            _log.Info($"[JoinServer] server code {count.ServerCode}: cur={count.Current}/max={count.Maximum} percent={count.Percent}");
        }
        // FreeChannelSwitch 特性门（原 byte_148AF6AD0）与 300 槽消费面未建模 ⇒ 只维护表，登记。
    }

    /// <summary>JoinServer 转来的互联服人数表（原 300 槽 qword_148AF5814 的最小像；自检/状态报告用）。</summary>
    internal IReadOnlyDictionary<ushort, JoinServerLinkProtocol.ServerCount> JoinServerCounts => _joinServerCounts;

    /// <summary>JoinServer 回放的服务数据（原 case 80 的 IP→74B map 最小像；无消费面，登记）。</summary>
    internal IReadOnlyDictionary<string, byte[]> JoinServerServerInfo => _joinServerInfo.Snapshot();

    private async Task SendToClientAsync(ClientSession session, byte[] frame, byte marker = 0xC1)
    {
        byte wireMarker = ClientSession.ResolveWireMarker(frame, marker);
        try
        {
            await session.SendAsync(frame, CancellationToken.None, marker).ConfigureAwait(false);
            _log.Info($"[Client:{session.Id}] tx {frame.Length}B{(wireMarker == 0xC1 ? string.Empty : $" marker=0x{wireMarker:X2}")} hex={Convert.ToHexString(frame.AsSpan(0, Math.Min(24, frame.Length)))}…");
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
            _log.Warn($"[Client:{session.Id}] send failed: {exception.Message}");
        }
    }

    private async Task StatusLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                // ★ 第一百零三轮修 §四-41②：一拍炸了不得带走循环。
                BackgroundTickGuard.Run("StatusLoop", _log, () => WriteStatus("running"));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// ★ 2026-10-17：ConnectServer 的 <b>UDP 心跳</b> —— 原版 GS 侧 <c>sub_14035F820</c> 的 16 字节帧。
    ///
    /// <para><b>取证</b>（<c>ida_pseudo/GameServer_pseudo/shard_014.json</c> 键 <c>0x14035f820</c>；
    /// 该函数是 WndProc，发送落在 WM_TIMER 分支）：</para>
    /// <code>
    /// v14 = &amp;buf[len];
    /// *(_WORD *)v14 = 4289;             // 0x10C1 ⇒ [0]=0xC1 [1]=0x10（帧长 16）
    /// v14[2] = 1;                       // head = 0x01
    /// v14[3] = BYTE3(v35);              // v35 是另一条 10B 帧的包体 ⇒ 复用缓冲残留，非字段
    /// *((_WORD *)v14 + 2) = n0x12B_2;   // [4..5] = server code
    /// v14[6] = v12;                     // [6] = load% = 100 * users / max
    /// v14[7] = BYTE7(v35);              // 同上，残留
    /// *((_WORD *)v14 + 4) = v11;        // [8..9] = 在线数
    /// *(_DWORD *)(v14 + 10) = 0;        // [10..13] = 0
    /// *((_WORD *)v14 + 7) = v10;        // [14..15] = 上限
    /// sendto(s, buf, len, 0, &amp;to, 16);
    /// </code>
    ///
    /// <para><b>接收侧对表</b>：原版 CS <c>sub_140011670</c> 收 C1 帧时取 <c>[2]</c> 为 head 交
    /// <c>sub_140016900</c>；重写版 <c>ConnectServerHost.ReceiveUdpAsync</c> 的 case 0x01 读
    /// serverCode@4 / load@6 / 4×u16@8 —— <b>逐字节吻合，CS 侧无需改动</b>。</para>
    ///
    /// <para><b>周期未证</b>：见 <see cref="GameServerConfig.ConnectServerHeartbeatMs"/>；
    /// 唯一有证据的约束是上界（CS 在线窗 10 s）。</para>
    ///
    /// <para>⚠ <b>这条链此前完全缺失</b>：重写版 GS 一个 UDP 套接字都没有，而 CS 的
    /// <c>IsServerOnline</c> 只由本帧喂 ⇒ 纯重写栈的服务器列表恒显示离线、
    /// 客户端选服（<c>F4 03</c>）永远拿不到回帧。</para>
    /// </summary>
    private async Task ConnectServerHeartbeatLoopAsync(CancellationToken cancellationToken)
    {
        if (_config.ConnectServerPort <= 0)
        {
            _log.Warn("[ConnectServerUdp] ⚠ ConnectServerPort <= 0 ⇒ 心跳不发（服务器列表会恒显示离线）");
            return;
        }

        int periodMs = _config.ConnectServerHeartbeatMs > 0 ? _config.ConnectServerHeartbeatMs : 5000;
        var endpoint = new System.Net.IPEndPoint(
            System.Net.IPAddress.Parse(_config.ConnectServerAddress), _config.ConnectServerPort);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(periodMs));
        _log.Info(
            $"[ConnectServerUdp] heartbeat -> {endpoint} every {periodMs} ms " +
            "(native period unproven; only the 10 s upper bound is evidenced)");
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                BackgroundTickGuard.Run("ConnectServerUdp", _log, () => SendConnectServerHeartbeat(endpoint));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>撞一次 16B UDP 心跳（帧布局见 <see cref="ConnectServerHeartbeatLoopAsync"/>）。</summary>
    private void SendConnectServerHeartbeat(System.Net.IPEndPoint endpoint)
    {
        int live = _clientListener?.SessionCount ?? 0;
        byte[] packet = BuildConnectServerHeartbeat(
            (ushort)_config.ServerCode,
            (ushort)Math.Clamp(live, 0, ushort.MaxValue),
            (ushort)Math.Clamp(_config.ServerMaxUserNumber, 0, ushort.MaxValue));

        _connectServerUdp ??= new UdpClient();
        _connectServerUdp.Send(packet, packet.Length, endpoint);
        Interlocked.Increment(ref _connectServerHeartbeats);
    }

    /// <summary>
    /// 16B UDP 心跳帧构造器（<b>纯函数</b>，台架逐字节钉住）。
    /// <para>[3]/[7] 恒 0：原版那两字节读的是另一条 10B 帧的复用缓冲
    /// （<c>BYTE3(v35)</c> / <c>BYTE7(v35)</c>），不是协议字段 —— 忠实建模的含义就是
    /// 不要把随机栈值当语义搬过来。</para>
    /// </summary>
    internal static byte[] BuildConnectServerHeartbeat(ushort serverCode, ushort users, ushort maxUsers)
    {
        byte[] packet = new byte[16];
        packet[0] = 0xC1;
        packet[1] = 0x10;                                   // 帧长 16
        packet[2] = 0x01;                                   // head：GS 心跳
        packet[3] = 0x00;                                   // 原版复用缓冲残留 ⇒ 0
        packet[4] = (byte)(serverCode & 0xFF);
        packet[5] = (byte)(serverCode >> 8);
        packet[6] = maxUsers > 0 ? (byte)Math.Min(100, 100 * users / maxUsers) : (byte)0;
        packet[7] = 0x00;                                   // 同上
        packet[8] = (byte)(users & 0xFF);
        packet[9] = (byte)(users >> 8);
        // [10..13] 保持 0（原版 *(DWORD*)(v14+10) = 0）
        packet[14] = (byte)(maxUsers & 0xFF);
        packet[15] = (byte)(maxUsers >> 8);
        return packet;
    }

    /// <summary>已发出的 UDP 心跳数（台架断言用；生产侧只记账不判定）。</summary>
    internal long ConnectServerHeartbeats => Interlocked.Read(ref _connectServerHeartbeats);

    /// <summary>
    /// 地面物品状态机的生产驱动循环（2026-09-20 深夜第九轮补）。
    ///
    /// <para>存在理由：<see cref="TickGroundItems"/> 此前<b>零调用者</b>，地面 <c>State</c> 恒停在
    /// <see cref="MapGroundItems"/> 插入时写的 1（落地帧），而 <c>CheckItemGive</c> 要求 2（PLAYING）
    /// ⇒ 0x22 的整个成功路径在生产<b>不可达</b>；且槽位释放只发生在 tick 的 case 7
    /// ⇒ 300 槽只占不放。两条都由 <c>GameServer_代码地图_2026-09-20.md</c> §一 静态判定、
    /// 由集成用例 12/12 实机复证（不给 tick ⇒ 日志停在 <c>CheckItemGive 不成立</c>）。</para>
    ///
    /// <para>⚠ 节拍与挂载点均为<b>重写版自订</b>：原版驱动方与间隔<b>未一手取证</b>，
    /// 见 <see cref="GroundTickIntervalMs"/> 的登记。</para>
    /// </summary>
    /// <summary>
    /// ★ step8（2026-10-03）：步进 tick 循环 —— 复刻 <c>sub_1403CF400</c>（全文见
    /// <c>.ida-mcp/dyn/_step8_tick3CF400_decomp.c</c>）的会话级驱动。
    /// 原版驱动 = <c>sub_14035EB30</c> 定时器作业遍历玩家槽 0..19999 逐个调步进引擎；
    /// 本重写版节拍 = <see cref="MovementProtocol.WalkTickLoopIntervalMs"/>（自订，间隔判定对节拍粒度稳健）。
    /// <para><b>每步推进</b>：读该步到达态 → 碰撞门（越界 / &amp;4 / &amp;8 ⇒ 清态+弹回）→
    /// 位置落到该步坐标（+352/354 + 属性镜像）→ 步号+1 → 完成（步号 &gt; 步数）清态。
    /// <b>间隔</b>：<c>now - 上步 &gt; base(+300 慢速旗) [×1.3 若偶方向]</c>（<see cref="MovementProtocol.WalkStepIntervalMs"/>）。
    /// <b>不发任何帧</b> —— 与原版一致（客户端本地模拟步进；唯一 wire 可观测 = 途中撞墙的弹回帧）。</para>
    /// <para><b>未建模（登记）</b>：步进门 <c>sub_1403D53D0</c>（+130/+563/+560/+540==2 + 装备门 ⇒ 恒放行）、
    /// +604 慢速旗（恒 false）、+978 玩家模板链（取二进制默认 250）。</para>
    /// </summary>
    private async Task WalkTickLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(MovementProtocol.WalkTickLoopIntervalMs));
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            BackgroundTickGuard.Run("WalkTickLoop", _log, () =>
            {
                uint nowTickMs = (uint)Environment.TickCount64;
                for (int slot = 0; slot <= MovementProtocol.MaxSlot; slot++)
                {
                    TickWalkStep(slot, nowTickMs);
                }
            });
        }
    }

    /// <summary>单步推进（<c>sub_1403CF400</c> 主体逐段转写；槽上无对象/无在途状态 ⇒ 原版空转同款）。</summary>
    private void TickWalkStep(int slotIndex, uint nowTickMs)
    {
        if (_clientListener?.TryGetSession(slotIndex, out ClientSession? current) != true || current is null)
        { _walkStates.TryRemove(slotIndex, out _); return; }
        lock (current.ActionSync)
        {
            if (!current.IsClosing) { TickWalkStepInsideActionGate(slotIndex, nowTickMs); }
        }
    }

    private void TickWalkStepInsideActionGate(int slotIndex, uint nowTickMs)
    {
        GameObject? go = _objectTable?.GetUser(slotIndex);
        if (go is null)
        {
            return;
        }

        if (!_walkStates.TryGetValue(slotIndex, out MovementProtocol.WalkPathState? state))
        {
            return;
        }

        if (GetGoInt(go, "Map") != state.MapNumber)
        {
            _walkStates.TryRemove(slotIndex, out _);
            return;
        }

        // 门 sub_1403D53D0（+130/+563/+560/+540==2 + 装备门）未建模 ⇒ 放行（登记）。
        if (state.NextStepIndex > state.Steps.Count)
        {
            _walkStates.TryRemove(slotIndex, out _);
            return;
        }

        // 槽号复用防串话：状态属主必须是当前槽上的会话，否则丢弃。
        if (_clientListener is null
            || !_clientListener.TryGetSession(slotIndex, out ClientSession? owner) || owner is null
            || !ReferenceEquals(state.Owner, owner))
        {
            _walkStates.TryRemove(slotIndex, out _);
            return;
        }

        MovementProtocol.WalkStep step = state.Steps[state.NextStepIndex - 1];
        // ★ G11 接线（2026-10-23）：逐拍活读对象 MoveSpeed(+978)/DelayLevel(+604) 求步进时长，
        //   取代恒 250ms 硬编码。MoveSpeed≤0 ⇒ 回落 250（原版建对象默认 0x1401f8f20 同款）；
        //   当前无 MoveSpeed/DelayLevel 写侧 ⇒ 行为与接线前逐拍等同，写侧落地后自动生效。
        int intervalMs = MovementProtocol.WalkStepIntervalForObject(go, step.Dir);
        if (nowTickMs - state.LastStepTickMs <= (uint)intervalMs)
        {
            return;
        }

        // 步号硬门（伪码 (int)v1[100] < 15；15 步路径在原版即推不完 —— 逐位复刻的怪癖）。
        if (state.NextStepIndex >= MovementProtocol.WalkMaxStepIndex)
        {
            return;
        }

        // 碰撞门：越界 / &4 / &8 ⇒ 清路径态 + 弹回（伪码 LABEL 段：清 +396/+400/+404 + 数组 → sub_1404B2A40）。
        int mapNumber = GetGoInt(go, "Map");
        if (mapNumber >= 0 && mapNumber < MapCollisionTables.MapSlotCount
            && !MapCollisionTables.IsWalkable(mapNumber, step.X, step.Y))
        {
            _walkStates.TryRemove(slotIndex, out _);
            SnapBackToCurrentPosition(owner, GetGoInt(go, "X"), GetGoInt(go, "Y"));
            return;
        }

        // 推进：+352/354 = 该步坐标（+ 属性镜像，与 0x10 handler 的写点同款）→ 步号+1 → 完成清态。
        go.TrySet("X", (short)step.X);
        go.TrySet("Y", (short)step.Y);
        if (_clientListener is not null
            && _clientListener.TryGetSession(slotIndex, out ClientSession? walker) && walker is not null
            && walker.Attributes is not null)
        {
            walker.Attributes.PositionX = step.X;
            walker.Attributes.PositionY = step.Y;
        }

        state.LastStepTickMs = nowTickMs;
        state.NextStepIndex++;
        if (state.NextStepIndex > state.Steps.Count)
        {
            _walkStates.TryRemove(slotIndex, out _);
        }
    }

    private async Task GroundTickLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(GroundTickIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                // ★ 第一百零三轮修 §四-41②：本拍内部任何异常（含 §四-40③⑤ 那类共享状态异常、
                //   装载边界异常）都只作废这一拍 —— 原先只接 OCE，一抛即**永久停摆且零日志**
                //   （地面槽只占不放 ⇒ 0x22 恒满；视口不再更新）。
                BackgroundTickGuard.Run("GroundTickLoop", _log, () =>
                {
                    TickGroundItems((uint)Environment.TickCount64);
                    TickClosingSessions((uint)Environment.TickCount64);
                    TickViewports();
                    // ★ 2026-11-01：装备自然衰减（原码 sub_1404AF910 → sub_1404011B0 的 1 s 拍；
                    //   真磨损由 obj+112 TimeCount 的整十分频决定 ⇒ 每 10 s 一次）。
                    TickItemWear();
                    // ★ 2026-10-27 复活支：原版 sub_1403EF580 的死亡态 tick（1→2 置位）+ LABEL_103 的复活执行。
                    //   挂在这个 1 s 拍上与原生「死亡满 MaxRegenTime+1000 ms 才转待复活」的粒度一致。
                    TickUserRespawn((uint)Environment.TickCount64);
                    // ★ 2026-10-25 JS 联动轮：0x20 人数上报的脏检查拍（原 sub_14035F820 的周期未取证 ⇒ 1s，EVIDENCE GAP）
                    TickJoinUserCount();
                    TickAccountLevels();
                    TickPeriodicItemReads();
                    TickMapServerMoves();

                    // ★ F-4：OnTimerThread（0 实参）。原版 = 主循环 phase 6（sub_14035EB30 的
                    //   case 6 → sub_1404A31B0 尾部）；⚠ 原版主循环周期未取证，本仓复用本 1s 拍
                    //   （节拍差异已在 DispatchTimerThreadHook 的文档里登记）。
                    //   放在 BackgroundTickGuard 内 ⇒ 脚本/托管 handler 炸掉只作废这一拍，循环不死。
                    _ = DispatchTimerThreadHook();
                });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// 视口人口/移除一拍（第五十五轮；2026-10-25 统一视口轮扩展到非玩家对象）。
    ///
    /// <para>判据全部一手（同图 ∧ 切比雪夫 ≤ 15 ∧ 目标 <c>Connected==3</c> ∧ 目标 <c>State∈{1,2}</c>），
    /// 见 <see cref="ViewportTables.PopulateNearby"/>。</para>
    ///
    /// <para><b>2026-10-25 统一视口轮</b>：① 候选集 = 活会话 <c>+</c> 对象表的非玩家快照
    /// （原版玩家扫全部 26,000 槽，天然包含怪物/NPC）；② A 数组收割扩到怪物/NPC 条目
    /// （<c>sub_1404B5BF0</c> 子集，见 <see cref="ViewportTables.Tick"/>）；③ 新增怪物/NPC
    /// 出现帧序列化（<c>sub_1404B6D00/B7050</c> 同族）；④ 收尾对每个非玩家对象跑 B 数组修剪
    /// （<c>sub_1404B5930/B5E30</c> 子集）。怪物<b>自己的 A 数组</b>（原版 PART 2 的怪物↔怪物
    /// 视口）本仓无消费者，不填充（登记，见施工记录）。</para>
    ///
    /// <para>⚠ 仍登记的收窄：节拍 = 复用 <see cref="GroundTickIntervalMs"/>（1s），原版跑主对象
    /// tick（节拍未取证）。候选量 O(玩家×(玩家+怪))，单图 Lorencia 规模可接受。</para>
    /// </summary>
    /// <summary>
    /// 关链倒计时扫描 —— 原生 <c>gObjSecondProc</c>（<c>sub_1404AF910</c> 26000 会话循环）：
    /// <c>ClosingGuard == 1</c> 且 <c>GetTickCount() - CloseTick &gt; 0x7530</c> ⇒
    /// <c>[CloseClient] line 5765</c> + closesocket + 会话清理。
    /// </summary>
    private void TickClosingSessions(uint nowMs)
    {
        if (_clientListener is null)
        {
            return;
        }

        foreach (int id in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(id, out ClientSession? session) || session is null)
            {
                continue;
            }

            // ★ 2026-11-05 G-61：原生 gObjSecondProc（sub_1404AF910 行 672-679）每秒 --obj+30，
            //   6→…→1 时按 +31 CloseType 分派保存/离场。本仓此前通用关闭流程完全不碰 obj+30
            //   ⇒ 五支 CloseCount>0 业务门恒不合。这里只把状态逐拍补齐，离场仍由下面 30s
            //   超时 / CloseSetFlag 驱动（30s vs 原生 6s 的既有差异登记在总账 G-61，不改时序）。
            GameObject? closingEntity = _objectTable?.GetUser(id);
            if (closingEntity is not null
                && GameObjectCloseFlow.Tick(closingEntity, out byte closeType, out _))
            {
                _log.Info($"[CloseClient] gObjSecondProc: session {id} obj+30 归 1 ⇒ 原生按 "
                    + $"CloseType={closeType} 分派保存/离场（本仓断链仍由 30s 超时驱动）");
            }

            // 原生 gObjSecondProc：InGame 玩家 CloseSetFlag(+0x8BC) 置位 ⇒ CloseClient（line 780）。
            if (session.CloseSetFlag && session.State == SessionState.InGame && session.Type == SessionType.Player)
            {
                _log.Info($"[CloseClient] gObjSecondProc: session {id} CloseSetFlag=1 ⇒ 断链");
                _clientListener.DropSession(session);
                continue;
            }

            if (!session.ClosingGuard || !ClientSession.IsCloseTimeout(nowMs, session.CloseTick))
            {
                continue;
            }

            _log.Info(
                $"[CloseClient] gObjSecondProc: session {id} ClosingGuard 超时 " +
                $"{unchecked(nowMs - session.CloseTick)}ms > 30000ms ⇒ 断链");
            _clientListener.DropSession(session);
        }
    }

    private void TickViewports()
    {
        if (_objectTable is null || _clientListener is null)
        {
            return;
        }

        GameObject? Resolve(int index) => _objectTable.GetUser(index);
        int GenerationOf(int index) =>
            _monsterWorld?.TryGetGeneration(index, out int generation) == true ? generation : 0;

        IReadOnlyList<int> ids = _clientListener.SessionIds;
        IReadOnlyList<GameObject> nonPlayers = _objectTable.NonPlayerSnapshot();
        var candidates = new List<int>(ids.Count + nonPlayers.Count);
        candidates.AddRange(ids);
        foreach (GameObject entity in nonPlayers) { candidates.Add(entity.Index); }

        // 单拍内复用的地面候选缓冲（本方法只在 GroundTickLoop 的单线程节拍里跑）。
        var groundCandidates = new List<(int Slot, int Map, int X, int Y, int State)>();

        foreach (int id in ids)
        {
            GameObject? go = _objectTable.GetUser(id);
            if (go is null)
            {
                continue;
            }

            // 一拍顺序（第五十六/六十一轮 + 2026-10-25 统一视口轮）：① 离场标记
            // （玩家条目 sub_1404B5600 + 怪物/NPC 条目 sub_1404B5BF0 子集）② 移除发帧+落地
            // ③ 新成员入队（gObjViewportListCreate，候选含非玩家）④ 物品详情帧（sub_1404B7400）
            // ⑤ 玩家出现帧（sub_1404B67E0）⑥ 怪物/NPC 出现帧（sub_1404B6D00/B7050 同族）。
            ViewportTables.Tick(id, go, Resolve);
            _ = ViewportTables.PopulateNearby(go, candidates, Resolve, GenerationOf);

            if (TryReadInt(go, "Map", out int ownerMap))
            {
                // ★ G-02：sub_1404B63C0(owner, 15) —— 原生 gObjViewportListCreate 的末句，
                //   把范围内的地面物品喂进视口 C 数组，下一句 FlushItemDetails 才有东西可发。
                //   此前 EnqueueItems 生产零调用者 ⇒ 地面物品（含金币与任务掉落）从不公告给客户端，
                //   只有 0x22 拾取能直查容器。判据（同图 ∧ State∈{1,2} ∧ 切比雪夫 ≤15）在
                //   EnqueueItems 内部，这里只供候选。
                if (TryReadInt(go, "X", out int ownerX) && TryReadInt(go, "Y", out int ownerY))
                {
                    MapGroundItems ground = GroundFor(ownerMap);
                    groundCandidates.Clear();
                    for (int slot = 0; slot < MapGroundItems.SlotCount; slot++)
                    {
                        if (ground.IsFree(slot)) { continue; }
                        GroundItemMeta meta = ground.Meta(slot);
                        groundCandidates.Add((slot, ownerMap, meta.X, meta.Y, meta.State));
                    }
                    _ = ViewportTables.EnqueueItems(id, ownerMap, ownerX, ownerY,
                        ViewportTables.Range, groundCandidates);
                    // ★ G-41：数组 C 的离场撤销 —— 先按镜像判据标 3，再发 C2 21 并清槽。
                    //   不标 3 的话客户端会留下「离视口后不消失」的幽灵地面物。
                    _ = ViewportTables.MarkOutOfViewItems(id, ownerMap, ownerX, ownerY,
                        ViewportTables.Range, groundCandidates);
                    _ = ViewportTables.FlushItemRemovals(id);
                }

                _ = ViewportTables.FlushItemDetails(id, slot => BuildGroundDetail(GroundFor(ownerMap), slot));
            }

            _ = ViewportTables.FlushPlayerAppearances(id, Resolve);
            _ = ViewportTables.FlushMonsterAppearances(id, Resolve, GenerationOf);
        }

        // 非玩家侧 B 数组（看到我的玩家）修剪：观察者断线/走门/跨图/超距 ⇒ 移除，
        // 使怪物广播的收件人快照与玩家侧收割保持同一套生命周期语义。
        foreach (GameObject entity in nonPlayers)
        {
            _ = ViewportTables.PruneSeers(entity, Resolve);
        }
    }

    /// <summary>
    /// <c>RegenOk</c> 握手 tick 的节拍（第五十三轮）。
    ///
    /// <para>⚠ <b>本值是重写版自订</b>：原版跑在<b>主对象 tick</b> 里（<c>sub_1403EF9A0</c> 的
    /// <c>while (n26000 &lt; 26000)</c> 全对象扫描，节拍未一手取证）。本仓取 100ms 作为折中 ——
    /// 握手的<b>主导时延在客户端装载地图</b>（数百 ms~数秒），服务端这一拍只是收尾。</para>
    /// </summary>
    internal const int MoveHandshakeTickIntervalMs = 100;

    /// <summary>
    /// 推进 <c>RegenOk</c> 四阶段握手（<c>1 →(F3 12)→ 2 →(本 tick)→ 3 → 0</c>）。
    /// 只在有待处理对象时做事（见 <see cref="MapMoveEngine.HandshakePendingCount"/>）。
    /// </summary>
    private async Task MoveHandshakeTickLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(MoveHandshakeTickIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                // ★ 第一百零三轮修 §四-41②：停摆后果 = RegenOk 握手停 → 走门早退恒拒（玩家换不了图）。
                BackgroundTickGuard.Run("MoveHandshakeTickLoop", _log, () =>
                {
                    _ = MapMoveEngine.TickAll();
                    while (_pendingLuaMapChanges.TryDequeue(out var change))
                        _ = DispatchLuaHook(LuaHook.MapChange, change.Index, change.OldMap, change.NewMap);
                });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void DumpCensus()
    {
        if (_census.TotalPackets == 0)
        {
            return;
        }

        _log.Info($"[Census] total packets={_census.TotalPackets} distinct head/sub pairs={_census.DistinctHeads}");
        foreach (KeyValuePair<string, long> pair in _census.Snapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            _log.Info($"[Census] {pair.Key} count={pair.Value}");
        }
    }

    private void WriteStatus(string state)
    {
        if (_statusPath is null)
        {
            return;
        }

        try
        {
            var status = new
            {
                state,
                pid = Environment.ProcessId,
                serverCode = _config.ServerCode,
                serverName = _config.ServerName,
                registerUpstreams = _options.RegisterWithUpstreams,
                upstreams = _upstreams.ToDictionary(pair => pair.Key, pair => pair.Value.Connected),
                censusPackets = _census.TotalPackets,
                censusDistinctHeads = _census.DistinctHeads,
                monsterWorldCapacity = MonsterWorldCapacity,
                activeMonsterWorldObjects = ActiveMonsterWorldObjects,
                updatedUtc = DateTime.UtcNow,
            };
            string json = JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true });
            lock (_statusSync)
            {
                File.WriteAllText(_statusPath, json);
            }
        }
        catch (IOException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_clientListener is not null)
            await _clientListener.DisposeAsync().ConfigureAwait(false);
        FlushPendingPeriodicItemSaves();
        FlushPendingCharacterSaves();
        foreach (UpstreamConnection upstream in _upstreams.Values)
        {
            await upstream.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// ★ 第一百零三轮修 §四-41② —— <b>后台循环的一拍围栏</b>。
///
/// <para><b>要治的病</b>：三个后台循环（状态文件 / 地面物品+视口 tick / RegenOk 握手 tick）
/// 原先只有 <c>catch (OperationCanceledException) when (已取消)</c> 一层，<b>循环体自身零 try</b>。
/// 于是任何一拍抛出非取消异常（§四-40 那类共享状态损坏、装载边界抛错、下游 handler 回归）
/// ⇒ 该 Task 静默完成 ⇒ <b>子系统永久停摆且日志里一个字都没有</b> ——
/// 表现是「进程活着，但地面槽只占不放 / 视口不再更新 / 换图恒拒」，
/// 与 §四-41① 那条 accept 死亡同族，是全仓最贵的「死亡即静默」形态。</para>
///
/// <para><b>为什么不是「吞掉异常」</b>：本围栏把每一次作废计入 <see cref="FailureCount"/>
/// 并以 WARN 落日志 ⇒ 可观测（台架正面断言它计数、且炸后仍继续跑）。
/// <see cref="OperationCanceledException"/> <b>不</b>吞（穿透到循环的取消出口，关机语义不变）。</para>
///
/// <para><b>为什么是静态件而非 host 实例方法</b>：<c>SelfTest.cs</c> 全文从不 <c>new GameServerHost</c>
/// （第七十七轮 §四 台架盲区那条），做成纯静态围栏 ⇒ 台架直接构造异常就能正面验证，
/// 不必为一条「死亡即静默」的修复再拖出整套 host 夹具。</para>
/// </summary>
internal static class BackgroundTickGuard
{
    private static int _failureCount;

    /// <summary>累计作废过多少拍（跨线程读，故用 <see cref="Volatile"/>）。</summary>
    public static int FailureCount => Volatile.Read(ref _failureCount);

    /// <summary>
    /// 跑一拍。<b>永不抛出</b>（除取消）；炸了计一次数并落 WARN。
    /// true = 这一拍干净跑完；false = 这一拍炸了，循环继续。
    /// </summary>
    public static bool Run(string subsystem, ServerLog log, Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Interlocked.Increment(ref _failureCount);
            log.Warn(
                $"[{subsystem}] tick failed, this tick discarded (loop stays alive): " +
                $"{exception.GetType().Name}: {exception.Message}");
            return false;
        }
    }
}


