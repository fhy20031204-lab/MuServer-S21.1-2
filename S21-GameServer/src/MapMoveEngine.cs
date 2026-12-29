namespace MuServer.GameServer;

/// <summary>
/// 引擎返回值（原版 <c>sub_1404AD190</c> 的 <c>return 1</c> / <c>return 0</c>）。
/// </summary>
internal enum MoveGateOutcome
{
    /// <summary>拒绝（原版 <c>return 0</c>）：走 <b>LABEL_302</b> —— 登记当前位置为重生点 + 回发
    /// <c>GCTeleportSend</c>（客户端据此「弹回」）。</summary>
    Rejected = 0,

    /// <summary>已移动（原版 <c>return 1</c>）：走 <b>LABEL_289</b> —— 落点写盘 + 登记重生点 +
    /// 回发 <c>GCTeleportSend</c>。</summary>
    Moved = 1,
}

/// <summary>
/// <b>地图移动引擎</b> —— 原版 <c>sub_1404AD190</c>（997 行伪码，Lua 名 <c>gObjMoveGate</c>）的
/// 清室重写（第五十二轮）。传送族**最后一环**：<c>MoveObjectTo</c> 门③ 与 CG <c>0x55</c> 门⑤ 的
/// 共同下游。
///
/// <para><b>★ Lua 名一手取证（本刀新得）</b>：绑定注册块在主 tick <c>sub_14002E120</c> 内
/// （<c>ida_pseudo/GameServer_pseudo/shard_002.json</c> 行 3560–3580），函数指针与名字符串成对：
/// <c>v1348 = sub_1404AD190 → "gObjMoveGate"</c> · <c>v1349 = sub_1404AE8A0 → "gObjTeleport"</c> ·
/// <c>v1350 = sub_1404AEB10 → "gObjSummonAlly"</c> · <c>v1342 = sub_1404AB610 →
/// "gObjTeleportMagicUse"</c>。全表 222 条已抽为 <c>.ida-mcp/_lua_api_roster.tsv</c>。</para>
///
/// <para><b>★ 字段名一手订正（推翻本仓此前的「传送锁」叫法）</b>：
/// 引擎收尾写的 <c>+563/+564/+566/+567</c> 在字段表里已有具名条目 ——
/// <c>+563 RegenOk</c> · <c>+564 RegenMapNumber</c> · <c>+566 RegenMapX</c> · <c>+567 RegenMapY</c>
/// （紧随其后的 <c>+568 RegenTime</c> / <c>+572 MaxRegenTime</c> 同族）。即<b>引擎收尾是「把落点登记为重生点」</b>，
/// 而非「上锁」：成功时登记新位置、被拒时登记原位置 —— 两条路径都写，语义自洽。
/// ⚠ 但 <c>+563</c> 是<b>多写者状态位</b>（全仓实测写值 0/1/2/3：本引擎与 <c>gObjTeleport</c> 写 1、
/// <c>gObjSummonAlly</c> 与倒计时泵写 0、<c>sub_1402A0E70</c> 写 1、<c>sub_1403EF580</c> 写 3），
/// 且被 12+ 处移动/视口函数当**前置门**读（<c>*(char*)(x+563) &lt;= 0</c> 才放行）。
/// 其完整状态机未取证 ⇒ <b>本实装只照抄引擎内的读写，不解释其全局语义</b>（开账）。</para>
///
/// <para><b>门序（0x1404ad190..0x1404ae6f1）</b>：</para>
/// <list type="number">
/// <item><b>入口清理（未建模段）</b>：坐骑子对象 <c>+5664</c> 的 <c>+36</c> 清零；<c>+1882</c>
///   （<c>SkillSummonPartyTime</c>）非 0 ⇒ 清零 + 发 272 号消息；当前图 ∈ 11..17 ∪ {52} 的
///   竞技场/事件清理。★ 其中 <b><c>+1882 = 0</c> 是纯状态写，已建模</b>（其余登记）。</item>
/// <item><b>早退门（0x1404ad2e0..0x1404ad340）</b>：<c>+563 != 0</c> ⇒ 拒；<c>gate &gt; 0x3E7</c> ⇒ 拒；
///   <c>Gate[gate].Index &gt; 0x3E7</c> ⇒ 拒。</item>
/// <item><b>目标门解析</b>：<c>TargetGate = Gate[gate].TargetGate</c>；非 0 时须
///   <c>≤ 0x3E7</c> 且 <c>Gate[TargetGate].Index ≤ 0x3E7</c>，否则拒；<b>为 0 时目标行 = 源行</b>。</item>
/// <item><b>落点随机化（0x1404ad366..0x1404ad3ea）</b>：在<b>目标行</b>的矩形
///   <c>[X, TX) × [Y, TY)</c> 内均匀取点（半开区间：<c>roll(max − min) + min</c>，零宽时退化为 min），
///   逐点过碰撞位图 —— <c>&amp;4</c> 与 <c>&amp;8</c> <b>双清</b>才落；<b>最多 50 次</b>，全败 ⇒ 拒。
///   ★ <b>只判 &amp;4/&amp;8，不判 &amp;2</b>（动态占用位）—— 照抄原版，落点不避让占位者。</item>
/// <item><b>资格窗（0x1404ad473..0x1404ae78d）</b>：⚠ <b>判的是源行 <c>v10 = Gate[gate]</c>，不是目标行
///   <c>v12</c></b>（取证档 §二 段 5 记作「对 TargetGate 行」—— <b>本刀订正为源行</b>）。
///   等级 = <c>MasterLevel(+1924) + Level(+184)</c>，<b>无条件相加</b>（与 CG 0x86 的
///   <c>EffectiveLevel</c> 条件相加<b>不同</b>）；转生 = <c>Reset(+2320)</c>；账号等级 = <c>AccountLevel(+2012)</c>。
///   五判任一不过 ⇒ 发 224 号消息（<b>参数取目标行 <c>dst.MinLevel</c></b>，与判据不同源 —— 照抄）⇒ 拒。</item>
/// <item><b>个人商店门（0x1404ad479..0x1404ad4a5）</b>：★ <b>本刀订正</b> —— <c>+1396</c> 在字段表里是
///   <c>PShopOpen</c>（个人商店开启位），不是取证档所称的「<c>+1396</c> 隧道对」。
///   判据：<c>PShopOpen != 0</c> 且（当前图 <c>30</c> ∧ 目标图 <c>0</c>）或（当前图 <c>0</c> ∧
///   目标图 <c>30</c>）⇒ 拒。即<b>摆摊中禁 0↔30 图互跳</b>。</item>
/// <item><b>成功尾（LABEL_289）</b>：离图清理 <c>sub_14005D140</c> → 写 <c>X/TX/Dir/PathCount/Teleport/
///   ViewState/MiniMapState/Y/TY/Map/MiniMapValue</c> → 视口重算 → <b>发 <c>GCTeleportSend</c></b> →
///   视口重建 → 写 <c>RegenMapNumber/X/Y</c> 与 <c>RegenOk = 1</c> → 玩家另置
///   <c>LastTeleportTime(+1872) = 10</c> → <c>return 1</c>。</item>
/// <item><b>拒绝尾（LABEL_302）</b>：<b>发 <c>GCTeleportSend</c>（地图 = 当前图、坐标 = 当前坐标）</b> →
///   视口重建 → 写 <c>RegenMapX/Y/MapNumber</c> 与 <c>RegenOk = 1</c> → <c>return 0</c>。
///   ★ <b>LABEL_302 不是「空拒绝」</b>：它既回帧又写四个字段（取证档 §二 段 3 只记「拒」—— 本刀订正）。</item>
/// </list>
///
/// <para><b>★ <c>GCTeleportSend</c>（原版 <c>sub_1403E3CA0</c>，12B）</b>：自报家门的日志串
/// <c>[INSTANCE][ERROR] GCTeleportSend, send map number is invalid</c> 确证其身份。
/// 签名 7 参 <c>(lpObj, objIdx, MoveNumber, MapNumber, MapX, MapY, Dir)</c>；S12 参考源码
/// （<c>Sources S12/GameServer/GameServer/protocol.cpp:13244</c>，<b>仓外</b>）的 6 参版本
/// <c>GCTeleportSend(LPOBJ, WORD MoveNumber, BYTE MapNumber, BYTE MapX, BYTE MapY, BYTE Dir)</c>
/// 与之同源（S21 多一个 objIdx 形参）。
/// <b>S12 结构体</b>（<c>protocol.h:2126</c>，<c>#pragma pack(1)</c>）= <c>PBMSG_HEAD h(C3:1C)</c> +
/// <c>BYTE Unk</c> + <c>WORD Type</c> + <c>BYTE MapNumber</c> + <c>BYTE Unk1</c> + <c>BYTE MapX</c> +
/// <c>BYTE MapY</c> + <c>BYTE Dir</c> = <b>11B</b>（<c>h.size = sizeof(pMsg)</c>）。
/// ⚠ <b>S21 实发 12B</b>（伪码 <c>sub_14048E280(…, 12)</c>，且帧头字节 <c>[1] = 0x0C</c> 自洽）⇒
/// S21 结构体比 S12 长 1B。本实装取 <c>[0..10]</c> 按 S12 字段序（S21 伪码栈偏移与之一一对应），
/// <b><c>[3]</c> 与 <c>[11]</c> 补 0 并登记</b>（S12 的 <c>Unk</c> 显式置 0；<c>[11]</c> 是 S21 追加字节，
/// 伪码未写 ⇒ 线上为栈残留）。<c>Type</c> 语义亦已漂移：S12 写 <c>256</c>（Warp）/ <c>0</c>，
/// <b>S21 伪码写 <c>1</c> / <c>0</c></b>（<c>if (a3 &gt; 0) LOWORD(a3) = 1</c>）⇒ 从 S21。</para>
///
/// <para><b>半建模登记（不发 / 不写，计数见下）</b>：① 视口重建 <c>gObjViewportListProtocolCreate</c>
/// （<c>sub_1404AA840</c>）与 <c>gObjClearViewport</c>（<c>sub_1404A9980</c>）—— 视口模型未建；
/// ② 离图清理 <c>sub_14005D140</c>（按图号分派）· 视口重算 <c>sub_140371ED0</c> ·
/// 广播 <c>sub_140020DD0</c> · 事件挂钩 <c>sub_1401DD8D0</c> · 57/58 图 6B 特例 ·
/// 坐骑子对象 <c>+5664</c> 清理 · 11..17/52 图清理；
/// ③ 特殊地图钩子族（<c>targetMap ∈ {7,10,39,132}</c> 的物品扫描、<c>sub_140353530</c>、
/// <c>sub_1403A3870</c> 失败转派）；
/// ⑤ 失败消息本体的字符串表（<c>sub_1403BBE00(…, 224/272/274/275)</c>）—— 只计数不发；
/// 229 号（地图开放门）已接线。</para>
/// <para><b>★ 2026-11-02 G-10/11：地图开放门已建模</b> —— <c>sub_1404AD190:313-326</c>：
/// <c>!GensFamily(+2376) ∧ target ≥ 0</c> 时读 68B/行 MapManager 表
/// （<c>sub_140006D30</c> 初始化全 1，<c>sub_1403AFEA0</c> 按 <c>MapManager.txt</c> 逐行覆盖，
/// 列 14 = GensBattle 落 <c>+56</c>）。<c>target ≥ 245</c> 跳过；
/// <c>row[0] ≤ 0xF4 ∧ (unsigned)(row[14]+1) &gt; 1</c> ⇒ 发 229 号消息并走 LABEL_301 → LABEL_302。
/// 部署件实测：实际传送目标图全部在 MapManager 内，仅 map 63 的 GensBattle=1 ⇒ 只关这一张。</para>
/// <para>以上其余未建模支路<b>不改变本引擎的返回值</b>（原版这些支路均不 return 0），故本实装与
/// 原版在「是否移动」这一点上逐字一致（地图开放门与 50 次落点失败除外，二者已按原版拒绝）。</para>
/// </summary>
internal static class MapMoveEngine
{
    /// <summary>门号消费侧上界（<c>gate &gt; 0x3E7</c> ⇒ 拒）。</summary>
    public const int GateIndexMax = 0x3E7;

    /// <summary>落点随机化最大尝试次数（<c>++v16 &gt;= 50</c>）。</summary>
    public const int LandingAttempts = 50;

    /// <summary><c>MoveNumber &gt; 0</c> 时归一化的值（伪码 <c>LOWORD(a3) = 1</c>）。</summary>
    public const short MoveNumberWarp = 1;

    /// <summary>
    /// CG <c>0xF3</c> 的子码 <c>0x12</c> = 「客户端地图数据装载完成」（原版 <c>case 0x12u → sub_14041E8C0</c>；
    /// S12 <c>protocol.cpp:236</c> 同码位 → <c>gObjMoveDataLoadingOK</c>）。
    /// </summary>
    public const int SubMoveDataLoaded = 0x12;

    /// <summary><c>GCTeleportSend</c> 帧长（S21：<c>sub_14048E280(…, 12)</c>，帧头字节自洽）。</summary>
    public const int FrameLength = 12;

    /// <summary><c>GCTeleportSend</c> 帧头：<c>[0] = 0xC3</c>、<c>[2] = 0x1C</c>（<c>n3267 = 0x0CC3</c> + <c>n28 = 28</c>）。</summary>
    public const byte FrameHeadCode = 0xC3;

    /// <summary><c>GCTeleportSend</c> 子头（原版 <c>n28 = 28 = 0x1C</c>）。</summary>
    public const byte FrameSubCode = 0x1C;

    /// <summary>成功后玩家另置 <c>+1872 LastTeleportTime = 10</c>。</summary>
    public const byte LastTeleportStamp = 10;

    /// <summary>玩家对象类型（<c>+128 Type == 1</c>）。</summary>
    public const int ObjectTypeUser = 1;

    /// <summary>机器人对象类型（<c>+128 Type == 6</c>；握手与引擎均把它与玩家同待）。</summary>
    public const int ObjectTypeBot = 6;

    /// <summary><c>+24 Connected == 3</c>（在游戏内；握手与本引擎的公共前置）。</summary>
    public const int ConnectedInGame = 3;

    /// <summary><c>+540 State == 1</c> —— 「地图数据装载中」相位（<c>sub_1403EF580</c> 置、tick 消费）。</summary>
    public const int StateMoveDataLoading = 1;

    /// <summary><c>+540 State == 2</c> —— 「装载完成、正常游戏中」（tick 置）。</summary>
    public const int StateNormal = 2;

    /// <summary>引擎成功/拒绝尾写入的 <c>+540 State</c> 值（<c>0x1404ae2f3</c>；S12 <c>CastleSiege.cpp:5130</c> 同值）。</summary>
    public const int StateAfterGateMove = 32;

    /// <summary>
    /// 落点随机源 —— <c>roll(bound)</c> 返回 <c>[0, bound)</c>，对应原版
    /// <c>sub_1404B46A0(...) % v18</c>。可注入以便自检确定性（<see cref="LuaCalcHostApi.RngShim"/> 同款约定）。
    /// </summary>
    internal delegate int LandingRoll(int bound);

    private static readonly LandingRoll DefaultRoll = static bound => bound <= 0 ? 0 : Random.Shared.Next(bound);

    private static LandingRoll _roll = DefaultRoll;

    /// <summary>落点随机源（自检注入点；置 <c>null</c> 复位为默认）。</summary>
    internal static LandingRoll? Roll
    {
        get => _roll;
        set => _roll = value ?? DefaultRoll;
    }

    /// <summary>回帧出口 —— 与 <see cref="LuaCalcHostApi.SendFrame"/> 同型同源，由宿主一并接线。</summary>
    internal static LuaCalcHostApi.FrameSender? SendFrame { get; set; }

    /// <summary>
    /// 按对象槽号取对象 —— 对应原版的全局对象表（<c>n0x658F_30[]</c> / <c>Time_0[]</c>）。由宿主接线。
    /// </summary>
    internal static Func<int, GameObject?>? ResolveObject { get; set; }
    /// <summary>null = local map; true/false = submitted/rejected remote transfer.</summary>
    internal static Func<GameObject, int, int, int, bool?>? RouteMapServer { get; set; }

    /// <summary>
    /// 语言表提示出口（消息号 → 0x0D 帧）。原版 <c>sub_1403BBE00</c> + <c>sub_1403EB490</c>；
    /// 当前用于地图开放门拒绝（229 号）。语言表缺项/未接线 ⇒ 返回 null 并只计数。
    /// </summary>
    internal static Func<int, byte[]?>? BuildLanguageNotice { get; set; }

    /// <summary>
    /// 待握手的对象槽号集 —— <c>RegenOk ∈ {1,2,3}</c> 的对象。
    /// ★ 这是**本重写版自己的调度账**：原版每 tick 扫全部 26,000 槽（<c>sub_1403EF9A0</c> 的 <c>while</c> 循环），
    /// 本仓只需扫「刚走过门的那几个」。
    /// </summary>
    private static readonly HashSet<int> HandshakePending = [];

    // ==================== 计数（自检锚点） ====================

    /// <summary>成功移动次数（<c>return 1</c>）。</summary>
    public static int Moved { get; private set; }

    /// <summary>拒绝总次数（<c>return 0</c>，含全部支路）。</summary>
    public static int Rejected { get; private set; }

    /// <summary>拒绝支路：<c>+563 != 0</c>（早退门一）。</summary>
    public static int RejectedRegenFlag { get; private set; }

    /// <summary>拒绝支路：门号 / 自索引越界（<c>gate &gt; 0x3E7</c> 或 <c>Gate[x].Index &gt; 0x3E7</c>）。</summary>
    public static int RejectedGateRange { get; private set; }

    /// <summary>拒绝支路：TargetGate 越界或目标行自索引越界。</summary>
    public static int RejectedTargetGate { get; private set; }

    /// <summary>拒绝支路：落点 50 次全败（LABEL_301）。</summary>
    public static int RejectedLanding { get; private set; }

    /// <summary>拒绝支路：资格窗五判任一不过（LABEL_301）。</summary>
    public static int RejectedWindow { get; private set; }

    /// <summary>落点重试累计次数（含成功那次之前的所有失败尝试；用于量 50 次上限的压力）。</summary>
    public static int LandingRetries { get; private set; }

    /// <summary>落点被碰撞位图挡下的累计次数（<c>&amp;4</c> 或 <c>&amp;8</c> 命中，或出界）。</summary>
    public static int LandingBlocked { get; private set; }

    /// <summary>已建模的状态写：入口处清 <c>+1882 SkillSummonPartyTime</c> 的次数。</summary>
    public static int SummonCountdownCancelled { get; private set; }

    /// <summary>未建模：视口重建（<c>gObjViewportListProtocolCreate</c> + <c>gObjClearViewport</c>）被跳过的次数。</summary>
    public static int ViewportRebuildSkipped { get; private set; }

    /// <summary>未建模：离图清理 <c>sub_14005D140</c> 被跳过的次数（成功路径）。</summary>
    public static int LeaveMapHookSkipped { get; private set; }

    /// <summary>未建模：特殊地图钩子族被跳过的次数。</summary>
    public static int MapGateHookSkipped { get; private set; }

    /// <summary>拒绝支路：非 Gens 玩家进入 GensBattle 地图（229 号消息）。</summary>
    public static int RejectedMapClosed { get; private set; }

    /// <summary>未建模：失败消息（224/272/274/275 号字符串）被扣发的次数；229 已接线。</summary>
    public static int FailureMessageWithheld { get; private set; }

    /// <summary>回帧出口未接线导致扣发的次数。</summary>
    public static int SendSkippedNoHost { get; private set; }

    /// <summary><c>F3 12</c>（客户端地图装载完成）被受理并推进 <c>RegenOk 1 → 2</c> 的次数。</summary>
    public static int MoveDataLoadedAcks { get; private set; }

    /// <summary>tick 里 <c>RegenOk == 2 ⇒ 3</c> 并用 <c>RegenMap*</c> 重写坐标的次数。</summary>
    public static int RegenLandingApplied { get; private set; }

    /// <summary>tick 里 <c>RegenOk == 3 ⇒ 0</c> 解锁的次数。</summary>
    public static int RegenUnlocked { get; private set; }

    /// <summary>tick 里 <c>Teleport(+560) == 3 ⇒ 0</c> 复位的次数。</summary>
    public static int TeleportPhaseReset { get; private set; }

    /// <summary>重置全部计数（自检用）。</summary>
    public static void ResetCounters()
    {
        Moved = 0;
        Rejected = 0;
        RejectedRegenFlag = 0;
        RejectedGateRange = 0;
        RejectedTargetGate = 0;
        RejectedLanding = 0;
        RejectedWindow = 0;
        LandingRetries = 0;
        LandingBlocked = 0;
        SummonCountdownCancelled = 0;
        ViewportRebuildSkipped = 0;
        LeaveMapHookSkipped = 0;
        MapGateHookSkipped = 0;
        RejectedMapClosed = 0;
        FailureMessageWithheld = 0;
        SendSkippedNoHost = 0;
        MoveDataLoadedAcks = 0;
        RegenLandingApplied = 0;
        RegenUnlocked = 0;
        TeleportPhaseReset = 0;
        HandshakePending.Clear();
    }

    // ==================== 帧构造 ====================

    /// <summary>
    /// <c>GCTeleportSend</c> 12B 帧 —— 复刻 <c>sub_1403E3CA0</c>：
    /// <code>
    /// [0..1] C3 0C        ← n3267 = 3267 = 0x0CC3（小端；[1] 即长度字节 12）
    /// [2]    1C           ← n28 = 28
    /// [3]    00           ← S12 的 Unk（显式 0）；S21 伪码未写 ⇒ 补 0（登记）
    /// [4..5] Type (i16)   ← MoveNumber &gt; 0 ? 1 : MoveNumber（★ S12 此处是 256，S21 已漂移为 1）
    /// [6..7] MapNumber    ← n0xF5_2（★ S12 是 BYTE MapNumber + BYTE Unk1，S21 伪码按 WORD 写）
    /// [8]    MapX         ← a5
    /// [9]    MapY         ← a6
    /// [10]   Dir          ← a7
    /// [11]   00           ← S21 追加的第 12 字节，伪码未写 ⇒ 补 0（登记）
    /// </code>
    /// </summary>
    public static byte[] BuildTeleportSend(int moveNumber, int map, int x, int y, int dir)
    {
        var frame = new byte[FrameLength];
        frame[0] = FrameHeadCode;
        frame[1] = FrameLength;
        frame[2] = FrameSubCode;
        short type = (short)(moveNumber > 0 ? MoveNumberWarp : moveNumber);
        frame[4] = (byte)type;
        frame[5] = (byte)(type >> 8);
        frame[6] = (byte)map;
        frame[7] = (byte)(map >> 8);
        frame[8] = (byte)x;
        frame[9] = (byte)y;
        frame[10] = (byte)dir;
        return frame;
    }

    // ==================== 落点 ====================

    /// <summary>
    /// 单次落点取点 + 碰撞判 —— 复刻 <c>0x1404ad366..0x1404ad3e1</c>：
    /// 半开区间 <c>[min, max)</c>，零/负宽退化取 <c>min</c>；出界或 <c>&amp;4</c>/<c>&amp;8</c> 命中即废。
    /// </summary>
    /// <returns>是否可落。</returns>
    internal static bool TryRollLanding(TeleportTables.GateEntry target, out int x, out int y)
    {
        int xSpan = target.TargetX - target.X;
        x = xSpan <= 0 ? target.X : target.X + _roll(xSpan);

        int ySpan = target.TargetY - target.Y;
        y = ySpan <= 0 ? target.Y : target.Y + _roll(ySpan);

        // 出界判（原版读 CMapClass 的 +32 宽 / +36 高；本仓 TerrainBitmap.IsWalkable 已含同判）
        return MapCollisionTables.IsWalkable(target.Map, x, y);
    }

    // ==================== 主入口 ====================

    /// <summary>
    /// <b>移动引擎</b> —— 复刻 <c>sub_1404AD190(objIdx, gate)</c>。
    /// </summary>
    /// <param name="go">被移动的对象。</param>
    /// <param name="gate">门号（来自 Move 行的 <c>Gate</c> 字段，或 CG 0x86 的目标门）。</param>
    internal static MoveGateOutcome MoveGate(GameObject go, int gate)
    {
        ArgumentNullException.ThrowIfNull(go);

        // ---- ① 入口清理 ----
        // 坐骑子对象 +5664 的 +36 清零：未建模（子对象结构不在本仓模型内）。
        // +1882 SkillSummonPartyTime 非 0 ⇒ 清零 + 发 272 号消息：★ 清零已建模，消息扣发。
        if (GetU16(go, "SkillSummonPartyTime") != 0)
        {
            SetU16(go, "SkillSummonPartyTime", 0);
            SummonCountdownCancelled++;
            FailureMessageWithheld++;
        }

        // 当前图 ∈ 11..17 ∪ {52} 的竞技场/事件清理：未建模。
        int currentMap = GetU16(go, "Map");
        if ((currentMap >= 11 && currentMap <= 17) || currentMap == 52)
        {
            MapGateHookSkipped++;
        }

        // ---- ② 早退门 ----
        if (GetU8(go, "RegenOk") != 0)
        {
            RejectedRegenFlag++;
            return RejectViaLabel302(go, gate, currentMap);
        }

        if ((uint)gate > GateIndexMax)
        {
            RejectedGateRange++;
            return RejectViaLabel302(go, gate, currentMap);
        }

        if (!TeleportTables.TryGetGate(gate, out TeleportTables.GateEntry source)
            || (uint)source.Index > GateIndexMax)
        {
            RejectedGateRange++;
            return RejectViaLabel302(go, gate, currentMap);
        }

        // ---- ③ 目标门解析 ----
        TeleportTables.GateEntry target = source;
        if (source.TargetGate != 0)
        {
            if ((uint)source.TargetGate > GateIndexMax
                || !TeleportTables.TryGetGate(source.TargetGate, out target)
                || (uint)target.Index > GateIndexMax)
            {
                RejectedTargetGate++;
                return RejectViaLabel302(go, gate, currentMap);
            }
        }

        // ---- ④ 落点随机化（≤50 次）----
        int landingX = 0;
        int landingY = 0;
        bool landed = false;
        for (int attempt = 0; attempt < LandingAttempts; attempt++)
        {
            if (TryRollLanding(target, out landingX, out landingY))
            {
                landed = true;
                break;
            }

            LandingBlocked++;
            LandingRetries++;
        }

        if (!landed)
        {
            RejectedLanding++;
            return RejectViaLabel302(go, gate, currentMap);
        }

        // ---- ⑤ 资格窗（★ 判源行 source，不是目标行 target）----
        // 等级 = MasterLevel + Level（★ 无条件相加）；转生 = Reset；账号等级 = AccountLevel。
        int level = GetI32(go, "MasterLevel") + GetI16(go, "Level");
        int reset = GetI32(go, "Reset");
        int accountLevel = GetI32(go, "AccountLevel");

        if ((source.MinLevel != -1 && level < source.MinLevel)
            || (source.MaxLevel != -1 && level > source.MaxLevel)
            || (source.MinReset != -1 && reset < source.MinReset)
            || (source.MaxReset != -1 && reset > source.MaxReset)
            || accountLevel < source.AccountLevel)
        {
            // 消息参数取目标行 dst.MinLevel（★ 与判据不同源 —— 照抄原版）。
            FailureMessageWithheld++;
            RejectedWindow++;
            return RejectViaLabel302(go, gate, currentMap);
        }

        // ---- ⑥ 个人商店门（★ 本刀订正：+1396 = PShopOpen，不是「隧道对」）----
        // 复刻 0x1404ad479..0x1404ad4a5：摆摊中且（当前图 30 ∧ 目标图 0）或（当前图 0 ∧ 目标图 30）⇒ 拒。
        if (GetU8(go, "PShopOpen") != 0)
        {
            bool blocked = currentMap == 30 ? target.Map == 0
                : currentMap == 0 && target.Map == 30;
            if (blocked)
            {
                MapGateHookSkipped++;
                return RejectViaLabel302(go, gate, currentMap);
            }
        }

        // ---- ⑦ 地图开放门（sub_1404AD190:313-326）----
        // 原版：!GensFamily && target >= 0 时查 MapManager 68B 行；target >= 245 跳过；
        // row[0] <= 0xF4 && (unsigned)(row[14] + 1) > 1 ⇒ 发 229 号消息并 goto LABEL_301 → LABEL_302。
        if (GetI32(go, "GensFamily") == 0 && target.Map >= 0
            && MonsterRewardMapRates.Current.IsGateClosedToNonGens(target.Map))
        {
            SendLanguageNotice(go, 229);
            RejectedMapClosed++;
            return RejectViaLabel302(go, gate, currentMap);
        }

        // ---- ⑦½ 未建模的特殊地图钩子族（不改变返回值）----
        if (target.Map >= 245 || target.Map is 7 or 10 or 39 or 132)
        {
            MapGateHookSkipped++;
        }

        // Native remote branch calls 1403A3870 before the local movement tail.
        // A remote transfer must never mutate the source GS' map/viewport/grid.
        bool? remoteMove = RouteMapServer?.Invoke(go, target.Map, landingX, landingY);
        if (remoteMove.HasValue)
            return remoteMove.Value ? MoveGateOutcome.Moved : RejectViaLabel302(go, gate, currentMap);

        // ---- ⑦ 成功尾（LABEL_289）----
        LeaveMapHookSkipped++; // sub_14005D140（按图号分派的离图清理）

        int dir = target.Dir;
        // ★ +540 State = 32（0x1404ae2f3）—— 写在「成功路」上、LABEL_302 不写。
        //   它是 RegenOk 握手的输入端：随后由 sub_1403EF580 在 2→3 时改置 1，tick 再消费。
        SetI32(go, "State", StateAfterGateMove);
        SetI16(go, "X", landingX);
        SetI16(go, "TX", landingX);
        SetU8(go, "Dir", dir);
        SetI32(go, "PathCount", 0);
        SetU8(go, "Teleport", 0);
        SetU8(go, "ViewState", 0);
        SetI32(go, "MiniMapState", 0);
        SetI16(go, "Y", landingY);
        SetI16(go, "TY", landingY);
        SetU16(go, "Map", target.Map);
        SetI32(go, "MiniMapValue", -1);

        // Gate relocation leaves any player D7 endpoint reservation behind on the old map.
        // The original gate pseudo has no bit-2 writes, so release only this rewrite's
        // tracked reservation; it does not affect static terrain or another slot owner.
        DynamicMapOccupancy.Release(go);

        // 视口重算 sub_140371ED0 / 条件广播 sub_140020DD0 未建模；
        // ★ 第五十五轮起：视口重建做**已实装的那一件** —— 清空三数组（sub_1404A9980）。
        //   ⚠ **刻意不做销毁广播**：本刀核实过，S21 的引擎成功尾/拒绝尾都**没有** `sub_1404AA830`
        //   （= `sub_1404B8150`）调用，`sub_14005D140`/`sub_140371ED0`/`sub_1404AA840` 里也没有
        //   —— 与 S12 `gObjMoveGate` 首句 `gObjViewportListProtocolDestroy` **不同**。
        //   ⇒ S21 的「我走了」由**接收方自己**在视口维护 tick（`sub_1404AA8A0`）检测失效条目时发。
        //   该路径未建模（第二刀），故此处只清不发。
        ViewportTables.ClearViewport(go.Index);
        ViewportRebuildSkipped++;
        MapGateHookSkipped++;

        SendTeleport(go, gate, target.Map, landingX, landingY, dir);

        // 57/58 图 6B 特例：未建模。
        if (target.Map is 57 or 58)
        {
            MapGateHookSkipped++;
        }

        // ★ 登记重生点（本刀订正：+563 = RegenOk，非「传送锁」）—— 并进入握手待处理集。
        SetU16(go, "RegenMapNumber", target.Map);
        SetU8(go, "RegenMapX", landingX);
        SetU8(go, "RegenMapY", landingY);
        SetU8(go, "RegenOk", 1);
        HandshakePending.Add(go.Index);

        if (GetU16(go, "Type") == ObjectTypeUser)
        {
            SetU8(go, "LastTeleportTime", LastTeleportStamp);
        }

        Moved++;
        return MoveGateOutcome.Moved;
    }

    /// <summary>
    /// <b>LABEL_302 拒绝尾</b> —— 复刻 <c>0x1404ae796..0x1404ae871</c>：
    /// 回发 <c>GCTeleportSend</c>（地图 = 当前图、坐标 = 当前坐标）→ 视口重建（未建模）→
    /// 写 <c>RegenMapX/Y/MapNumber</c> 与 <c>RegenOk = 1</c> → <c>return 0</c>。
    /// ★ 拒绝路径<b>同样回帧、同样登记重生点</b>，不是空拒绝。
    /// </summary>
    private static MoveGateOutcome RejectViaLabel302(GameObject go, int gate, int currentMap)
    {
        int x = GetI16(go, "X");
        int y = GetI16(go, "Y");
        int dir = GetU8(go, "Dir");

        SendTeleport(go, gate, currentMap, x, y, dir);

        // 视口重建：LABEL_302 同样调 sub_1404AA840 + sub_1404A9980 ⇒ 清空三数组（同成功尾，不发销毁）。
        ViewportTables.ClearViewport(go.Index);
        ViewportRebuildSkipped++;

        // 57/58 图 6B 特例：未建模。
        if (currentMap is 57 or 58)
        {
            MapGateHookSkipped++;
        }

        SetU8(go, "RegenMapX", x);
        SetU8(go, "RegenMapY", y);
        SetU16(go, "RegenMapNumber", currentMap);
        SetU8(go, "RegenOk", 1);
        HandshakePending.Add(go.Index);

        // 79 图事件挂钩 sub_1401DD8D0：未建模。
        if (currentMap == 79)
        {
            MapGateHookSkipped++;
        }

        Rejected++;
        return MoveGateOutcome.Rejected;
    }

    private static void SendTeleport(GameObject go, int moveNumber, int map, int x, int y, int dir)
    {
        byte[] frame = BuildTeleportSend(moveNumber, map, x, y, dir);
        if (SendFrame is null)
        {
            SendSkippedNoHost++;
            return;
        }

        _ = SendFrame(go.Index, frame);
    }

    private static void SendLanguageNotice(GameObject go, int messageId)
    {
        byte[]? notice = BuildLanguageNotice?.Invoke(messageId);
        if (notice is null || SendFrame is null)
        {
            FailureMessageWithheld++;
            return;
        }

        _ = SendFrame(go.Index, notice);
    }

    // ==================== ★★ RegenOk 四阶段握手（第五十三轮补：上一轮的实质缺陷） ====================

    /// <summary>
    /// <b><c>F3 12</c> —— 客户端「地图数据装载完成」回执</b>（复刻 <c>sub_14041E8C0</c>；
    /// S12 对照 <c>user.cpp:21794 gObjMoveDataLoadingOK</c>，<b>函数名即语义</b>）。
    ///
    /// <para>原版 S21 分派：<c>sub_1404162C0</c> 的 <c>case 243LL</c>（0xF3）内层
    /// <c>case 0x12u → sub_14041E8C0(objIdx)</c>（<c>ida_pseudo/…/shard_016.json</c>）。
    /// S12 同码位：<c>protocol.cpp:236 case 0x12: gObjMoveDataLoadingOK(aIndex);</c>。</para>
    ///
    /// <para>守卫（<c>0x14041e8ca..0x14041e917</c>）：<c>objIdx ≤ 0x658F</c> ∧ <c>+24 Connected == 3</c> ∧
    /// <c>+128 Type ∈ {1,6}</c>（玩家/机器人）∧ <c>+30 CloseCount ≤ 0</c> ∧ <c>+3432 MapServerMoveQuit == 0</c>。
    /// 动作：<c>RegenOk == 1 ⇒ 2</c>，随后发 0x0B 帧族（<c>sub_140376A50</c>）与九张图的 6B 状态帧 —— 帧层未建模，登记。</para>
    /// </summary>
    /// <returns>是否推进了握手。</returns>
    internal static bool NotifyMoveDataLoaded(GameObject go)
    {
        ArgumentNullException.ThrowIfNull(go);

        if (GetNum(go, "Connected") != ConnectedInGame
            || GetNum(go, "CloseCount") > 0
            || GetNum(go, "MapServerMoveQuit") != 0)
        {
            return false;
        }

        int type = GetNum(go, "Type");
        if (type != ObjectTypeUser && type != ObjectTypeBot)
        {
            return false;
        }

        if (GetNum(go, "RegenOk") != 1)
        {
            return false;
        }

        SetU8(go, "RegenOk", 2);
        MoveDataLoadedAcks++;
        return true;
    }

    /// <summary>
    /// <b>每对象 tick —— 推进并收尾 <c>RegenOk</c> 握手</b>。
    ///
    /// <para><b>① <c>2 → 3</c>（复刻 <c>sub_1403EF580</c> 的 <c>0x1403ef580</c> 内
    /// <c>(_WORD)n3 == 1 && +563 == 2</c> 段；S12 对照 <c>user.cpp:17353</c>）</b>：
    /// 用 <c>RegenMapNumber/X/Y</c> <b>重写 <c>+358 Map</c> 与 <c>+352/+386 X/TX · +354/+388 Y/TY</c></b>，
    /// 置 <c>RegenOk = 3</c>，置 <c>+540 State = 1</c>。
    /// ★ <b>这就是 <c>RegenMap*</c> 的真正用途</b>：不是「复活点」，而是
    /// <b>「客户端已确认的权威落点」</b> —— 客户端装载地图期间可能仍有在途移动包，
    /// 握手完成时用登记值覆盖坐标，把那些包丢弃（成功则覆盖为新落点，被拒则覆盖回原位 ⇒ 客户端弹回）。</para>
    ///
    /// <para><b>② <c>3 → 0</c>（复刻 <c>sub_1403EF9A0</c>；S12 对照 <c>user.cpp:17425</c>）</b>：
    /// <c>+24 == 3</c> 时 —— <c>+560 Teleport == 3 ⇒ 0</c>；<c>+540 State == 1 ⇒ State = 2</c> 且
    /// <b><c>RegenOk == 3 ⇒ 0</c></b>（照抄原版的三元写法：<c>v12 = 0; if (+563 != 3) v12 = +563;</c>）。
    /// ★ 因 ① 刚把 <c>State</c> 置 1，<b>② 在同一次 tick 内即成立</b> ⇒ 一个 tick 走完全链。</para>
    ///
    /// <para>⚠ <b>节拍差异（登记）</b>：原版跑在主对象 tick（约 10~20ms 级），本仓宿主只有
    /// <c>GroundTickLoopAsync</c> 的 <b>1s</b> 地面 tick ⇒ 握手收尾被拉长到 ≤1s。
    /// 语义（是否解锁、解锁后位置）一致，仅<b>解锁时延</b>不同。</para>
    /// </summary>
    internal static void Tick(GameObject go)
    {
        ArgumentNullException.ThrowIfNull(go);

        if (GetNum(go, "Connected") != ConnectedInGame)
        {
            return;
        }

        // ① sub_1403EF580：玩家 ∧ RegenOk == 2 ⇒ 用登记落点重写坐标 + 3 + State = 1
        if (GetNum(go, "Type") == ObjectTypeUser && GetNum(go, "RegenOk") == 2)
        {
            int regenMap = GetNum(go, "RegenMapNumber");
            int regenX = GetNum(go, "RegenMapX");
            int regenY = GetNum(go, "RegenMapY");

            SetI16(go, "X", regenX);
            SetI16(go, "TX", regenX);
            SetI16(go, "Y", regenY);
            SetI16(go, "TY", regenY);
            SetU16(go, "Map", regenMap);
            SetU8(go, "RegenOk", 3);
            SetI32(go, "State", StateMoveDataLoading);
            RegenLandingApplied++;
        }

        // ② sub_1403EF9A0：+560 == 3 ⇒ 0；State == 1 ⇒ State = 2 且 RegenOk == 3 ⇒ 0
        if (GetNum(go, "Teleport") == 3)
        {
            SetU8(go, "Teleport", 0);
            TeleportPhaseReset++;
        }

        if (GetNum(go, "State") == StateMoveDataLoading)
        {
            SetI32(go, "State", StateNormal);
            if (GetNum(go, "RegenOk") == 3)
            {
                SetU8(go, "RegenOk", 0);
                RegenUnlocked++;
            }
        }
    }

    /// <summary>
    /// <b>每 tick 推进全部待握手对象</b> —— 宿主循环的入口（对应原版主对象 tick 的逐对象扫描）。
    /// </summary>
    /// <returns>本拍实际推进的对象数。</returns>
    public static int TickAll()
    {
        if (ResolveObject is null || HandshakePending.Count == 0)
        {
            return 0;
        }

        int advanced = 0;
        foreach (int index in HandshakePending.ToArray())
        {
            GameObject? go = ResolveObject(index);
            if (go is null)
            {
                HandshakePending.Remove(index);
                continue;
            }

            Tick(go);
            advanced++;

            if (GetNum(go, "RegenOk") == 0)
            {
                HandshakePending.Remove(index);
            }
        }

        return advanced;
    }

    /// <summary>待握手对象数（自检/状态报告用）。</summary>
    public static int HandshakePendingCount => HandshakePending.Count;

    /// <summary>
    /// ★ 第一百零三轮（§四-42 的配套）—— 对象槽回收时把它从<b>待握手名册</b>摘掉。
    /// <para><see cref="TickAll"/> 已会在 <c>ResolveObject(index)</c> 返 null 时自愈式移除，
    /// 但那最长要等一拍（<c>MoveHandshakeTickIntervalMs</c> = 100ms）。会话号自本轮起<b>可复用</b> ⇒
    /// 若新占用者在这一拍之内进到 InGame，它会凭空接上一个死人的握手待办。
    /// 一行成本换掉一个「靠时序侥幸」的窗口。</para>
    /// </summary>
    public static void ForgetIndex(int index) => HandshakePending.Remove(index);

    // ==================== 属性存取（按字段名，与 GameObjectProperties 表同源） ====================
    // ⚠ 必须走 GameObjectStorage 的转换器：本引擎读到的字段横跨 Kind.U8/U16/I16/I32/**Char**/**Bool**
    //   —— <c>Kind.Char</c> 的 Get 回值是**1 字符字符串**、<c>Kind.Bool</c> 回值是 <c>bool</c>
    //   （见 GameObject.Get 的按 Kind 分派），直接 Convert.ToInt32 会在 Char 上抛 FormatException
    //   （实测：PShopOpen 是 Bool、RegenOk/Dir 是 Char）。
    //   Set 侧无此问题：GameObject.Set 对 Char/Bool 各自调 ToCharByte/ToBool。

    private static int GetNum(GameObject go, string name)
    {
        if (!go.TryGet(name, out object? value) || value is null)
        {
            return 0;
        }

        return value is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(value);
    }

    private static int GetI16(GameObject go, string name) => GetNum(go, name);

    private static int GetU16(GameObject go, string name) => GetNum(go, name);

    private static int GetU8(GameObject go, string name) => GetNum(go, name);

    private static int GetI32(GameObject go, string name) => GetNum(go, name);

    /// <summary>
    /// ★ 2026-11-03（高/危报告 <c>MapMoveEngine.cs:717</c>）：四个 Set 别名此前**丢弃 <c>TrySet</c>
    /// 的返回值**。<c>GameObject.TrySet</c> 只在「属性已注册且 Kind 已建模」时返回 <c>true</c>
    /// （<c>GameObject.cs:964-985</c>）—— 属性名笔误、Kind 未建模、SubObject 一律返回 <c>false</c>
    /// 且不抛异常。引擎侧 RegenOk 握手链的写入（X/TX/Y/TY/Map/RegenOk/State/RegenMap*）全走这四个入口
    /// ⇒ 任一字段名笔误都会让握手停在中间态，而 <c>RegenLandingApplied++</c> 一类计数器照样自增，
    /// 日志与真实状态脱钩。此处统一收口：失败即记账（<see cref="SetFailed"/>）并经
    /// <see cref="SetFailureSink"/> 留一条 Warn，让「写失败」在运行期可见
    /// （旧季是直连成员赋值，写失败属编译期错误）。
    /// </summary>
    private static void SetChecked(GameObject go, string name, int value)
    {
        if (go.TrySet(name, value))
        {
            return;
        }

        SetFailed++;
        LastSetFailure = name;
        try { SetFailureSink?.Invoke($"MapMoveEngine: 属性写失败 {name}（Kind 未建模 / 属性名笔误）"); }
        catch (Exception) { /* 日志出口故障不得影响引擎走向 */ }
    }

    /// <summary>写失败次数（自检/状态面）。</summary>
    internal static int SetFailed { get; private set; }

    /// <summary>最近一次写失败的属性名。</summary>
    internal static string? LastSetFailure { get; private set; }

    /// <summary>写失败告警出口（宿主接 <c>_log.Warn</c>；null ⇒ 只记账）。</summary>
    internal static Action<string>? SetFailureSink { get; set; }

    private static void SetI16(GameObject go, string name, int value) => SetChecked(go, name, value);

    private static void SetU16(GameObject go, string name, int value) => SetChecked(go, name, value);

    private static void SetU8(GameObject go, string name, int value) => SetChecked(go, name, value);

    private static void SetI32(GameObject go, string name, int value) => SetChecked(go, name, value);
}
