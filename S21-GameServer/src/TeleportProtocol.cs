namespace MuServer.GameServer;

/// <summary>
/// CG <c>0xBF</c> 码族传送双子码（第四十七轮）：
/// <b>0x85 = 传送信息查询</b>（原版 <c>sub_14001D860</c>，28B 应答）·
/// <b>0x86 = 传送执行</b>（原版 <c>sub_14001D9A0</c>，6B 应答 <c>C1 06 55 55 [type] [result]</c>）。
///
/// <para><b>★ 归属订正（本刀一手裁决，推翻取证档 §十四 的「CG 0x55」）</b>：
/// 分发器 <c>sub_1404162C0</c> 伪码（shard_016）里，<c>case 191LL</c>（0xBF）的内层
/// <c>switch(帧[3])</c> 才是这两个 handler 的宿主 —— <c>case 0x85u → sub_14001D860</c>、
/// <c>case 0x86u → sub_14001D9A0</c>；一级码 <c>case 85LL</c>（0x55）的真身是
/// <c>sub_140366060</c>（公会方向，与 gs_cg_master_rebuilt.tsv 记载一致）。
/// 取证档把 6B 回帧头 <c>C1 06 55 55</c> 误读成了请求码 0x55 —— 实际那是<b>回帧头常量</b>
/// （<c>n1431635649 = 0x555506C1</c>，小端 C1 06 55 55），请求码从来不是 0x55。</para>
///
/// <para><b>0x86 的完整门序（sub_14001D9A0，0x14001d9c3..0x14001df35）</b>：
/// ① 五重门（+24==3 / +128∈{1,6} / +30≤0 / +3432==0 / <c>sub_1404B3950≠1</c>）→
/// ② 组队门（<c>sub_1404E6E90==1 ∧ sub_1404E6DB0</c> 拒）⇒ 回 <b>result 5</b> 直接 return →
/// ③ 目标槽读（type 2/3：槽 +0==+8 ⇒ 空；其余：+0x520 objIdx 越界或
///    <c>Time_0[objIdx]+252==0.0f</c> ⇒ result 3；+0x518 指针空 ⇒ result 3）→
/// ④ 目标+8 的 Gate == -1 ⇒ result 3 →
/// ⑤ type≠0：Gate 有效性（≥0x3E8 / 自索引&gt;0x3E7 / Map&gt;0xF4 ⇒ result 3）→
///    MoveList 按图升序扫（100 行无命中 ⇒ result 3）→ 等级/重置窗（不过 ⇒ <b>result 2</b>）→
///    金币门（+344&gt;4 ⇒ ×50；不足 ⇒ result 1）→ 扣减（下限 0）→ LABEL_70 →
/// ⑥ type==0：<c>sub_1403A3A40==6</c> 才进危险物品/卷轴支（7196/7 检查 + 239 槽扫 6704，
///    两无 ⇒ result 4；有则消耗）⇒ LABEL_70；≠6 ⇒ result 2 →
/// ⑦ LABEL_70：sub_14001D510 类型前置检查 → 可传送旗立 ⇒（type0 ∧ 组队：5 成员逐个移动 +
///    广播 11B <c>C1 0B BF 54</c>）→ sub_1404AD190 移动自己 → <b>回帧 result 0（成功）</b>；
///    旗不立 ⇒ result 3。★ 成功路径<b>会回帧</b>（n5 初值 0，LABEL_47 统一发送）。</para>
///
/// <para><b>★ 零像裁定（第四十八轮升级为已取证，取证档 目标槽写入者取证_2026-09-22.md）</b>：
/// 目标槽 = <b>事件系统 CBossFightSystem 的 9 个类型槽</b>（基址 unk_144C4F160，3368 B/类型；
/// record 指针 @+1352 由 <c>[BossFightSystem][SetMonster]</c> sub_14001CF60 在事件激活时写入，
/// 类型头/record+8 Gate 由 Event.dat 装载器 sub_14001B330 写入）——此前「伪码库零命中」是
/// <b>离线检索盲区</b>（基址算术 + 形参别名），不是静态不可达。部署态（Event.dat 不开 Boss 战事件）
/// 下 +1352 恒空 ⇒ type 2/3 走 ③ 的 +0==+8 空判、其余走 objIdx/指针空判 ⇒ <b>所有 type 都落 result 3</b>
/// —— 这是<b>运行期稳态</b>，与原版行为逐字一致；开启 Boss 战事件的部署包才需要 ⑤⑥⑦ 完整门序。</para>
///
/// <para><b>半建模登记</b>：① 0x85 的 28B 应答帧头 4 字节在原版是<b>未初始化栈值</b>
/// （<c>v10</c> 无任何初始化 store，函数体内也无 head 常量）⇒ 线上帧头不可一手定值 ⇒
/// 本实装<b>不发</b>该帧、计数登记（MoveObjectTo 门②「不发计数」同口径）；
/// 布局与装载预设（<c>n2=2 / v13=-1 / v14=-1 / v15=0 / v16[0]=0</c>）已文档化进
/// <see cref="BuildQueryReply"/> 并由自检钉住。② <c>sub_1404B3950</c>（玩法态位旗）未建模 ⇒
/// 按放行（0x7E 刀先例，<see cref="PlayStateGateStubPasses"/> 计数）。③ 组队门：在队判定
/// <c>sub_1404E6E90</c> ↔ <see cref="GameObjectPartyTable.IsParty"/>（已建模，复刻 sub_140268570）；
/// 许可判定 <c>sub_1404E6DB0</c> 未建模 ⇒ 按「许可」放行、恒不产生 result 5
/// （<see cref="PartyPermissionStubPasses"/> 计数）。④ <c>sub_1404AD190</c> 移动引擎
/// <b>已建模</b>（<see cref="MapMoveEngine.MoveGate"/>，第五十二轮）⇒ ⑦ 直接调用。
/// ⑤ LABEL_70 的类型前置检查 <c>sub_14001D510</c>（事件系统全局依赖，shard_002）未建模 ⇒
/// 按「可传送旗立」放行（<see cref="PrecheckStubPasses"/> 计数）。</para>
///
/// <para><b>★ 本轮实装（G8 收口，取证 = shard_002 sub_14001D9A0 全文 + 04a §G8 补实现要点）</b>：
/// 完整门序执行器 <see cref="ExecuteGateSequence"/> 落地 —— ⑤ 支（type≠0：Gate 有效性 →
/// MoveList 按图扫描 → 等级/重置窗 → 金币门 + 扣减）与 ⑥ 支（type 0：等级档 ==6 →
/// 危险物品 7196/7 扫描（<c>sub_14038FD50</c> 复刻）/ 卷轴 6704 扫描 + 消耗）逐字复刻；
/// ⑦ 调 <see cref="MapMoveEngine.MoveGate"/> 后<b>不论引擎成败一律回 result 0</b>（原版如此，
/// 0x14001df2a：sub_1404AD190 返回值不消费）。③ 目标槽默认零像（<see cref="TargetSlotProvider"/>
/// 未接线 = null ⇒ 恒 Empty ⇒ result 3，运行期稳态与旧行为逐字一致），开启 Boss 战事件的
/// 部署包注入 provider 即激活全链。</para>
/// </summary>
internal static class TeleportProtocol
{
    /// <summary>传送信息查询子码（原版 case 0x85u → sub_14001D860）。
    /// ⚠ 声明为 <c>int</c> 是刻意的（同 <see cref="ItemFamilyProtocol.EffectToggleSubcode"/>）：
    /// <c>gs_gap_reconcile.py</c> 把 <c>const byte = 0xNN</c> 当作「按 CG 注册的一级码」，
    /// 而 0x85/0x86 只存在于 0xBF 的<b>内层</b> switch —— 用 byte 会触发方向校验误报。</summary>
    public const int SubQuery = 0x85;

    /// <summary>传送执行子码（原版 case 0x86u → sub_14001D9A0）。声明为 <c>int</c>，理由同上。</summary>
    public const int SubExecute = 0x86;

    /// <summary>上行帧最小长度（C1 size BF sub type）—— 原版读 a2+4 前无长度门（登记为改进）。</summary>
    public const int MinFrameLength = 5;

    /// <summary>0x86 执行应答长度（原版 sub_14048E280 的 len 实参 6）。</summary>
    public const int ReplyLength = 6;

    /// <summary>6B 回帧前 4 字节常量 0x555506C1 的小端展开（n1431635649，0x14001da44）。</summary>
    public static readonly byte[] ReplyHead = [0xC1, 0x06, 0x55, 0x55];

    /// <summary>0x85 查询应答长度（原版 sub_14048E280 的 len 实参 28）。</summary>
    public const int QueryReplyLength = 28;

    /// <summary>结果码：成功（移动引擎调毕后经 LABEL_47 发出；n5 初值 0，0x14001da4b）。</summary>
    public const byte ResultSuccess = 0;

    /// <summary>结果码：金币不足（0x14001dd91，n5=1）。</summary>
    public const byte ResultMoney = 1;

    /// <summary>结果码：等级/重置窗不过（type≠0，窗判在按图首中行上做）·
    /// type 0 的 <c>sub_1403A3A40 != 6</c> 状态门（0x14001dd66，n5=2）。</summary>
    public const byte ResultStateGate = 2;

    /// <summary>结果码：传送目标无效（LABEL_86/LABEL_46：目标槽空 · Gate==-1 ·
    /// Gate 越界 · MoveList 无命中 · 前置检查旗不立；n5=3）。</summary>
    public const byte ResultInvalidTarget = 3;

    /// <summary>结果码：type 0 危险物品检查未过且无传送卷轴 6704（0x14001dc27，n5=4）。</summary>
    public const byte ResultDangerItem = 4;

    /// <summary>结果码：组队门拒绝（0x14001da7b，n5=5，回帧后直接 return）。</summary>
    public const byte ResultPartyGate = 5;

    /// <summary>0x85 28B 帧的结果旗装载预设（n2 = 2，0x14001d8b3；D510 会覆写 a4，
    /// 零像下本实装不跑 D510 ⇒ 按预设原样）。</summary>
    public const byte QueryFlagPreset = 2;

    /// <summary>传送卷轴物品号（0x14001dbb0 的比较常量 6704 = 0x1A30）。</summary>
    public const int TeleportScrollItem = 6704;

    /// <summary>危险物品检查码（sub_14038FD50 第 3 参 7196，0x14001db3c）。</summary>
    public const int DangerCheckCode = 7196;

    /// <summary>危险物品检查类别（sub_14038FD50 第 4 参 7）。</summary>
    public const int DangerCheckKind = 7;

    /// <summary>0x85 查询应答被扣发（帧头未验证）的计数。</summary>
    public static int QueryReplyWithheld { get; internal set; }

    /// <summary>0x86 执行按零像（<see cref="TargetSlotProvider"/> 未接线）回 result 3 的计数。</summary>
    public static int ExecuteZeroImageReplies { get; internal set; }

    /// <summary>重置运行计数（自检用，同 LuaCalcHostApi.ResetCounters 先例）。</summary>
    public static void ResetCounters()
    {
        QueryReplyWithheld = 0;
        ExecuteZeroImageReplies = 0;
        ExecuteGateRuns = 0;
        EntryGateNoReplies = 0;
        PlayStateGateStubPasses = 0;
        PartyPermissionStubPasses = 0;
        TargetSlotEmptyReplies = 0;
        TargetGateUnsetReplies = 0;
        MoneyDeductions = 0;
        MoneyRecalcSkipped = 0;
        ScrollsConsumed = 0;
        DangerItemsConsumed = 0;
        ConsumeFailures = 0;
        PrecheckStubPasses = 0;
        PartyMembersMoved = 0;
        PartyBroadcastSkippedNoHost = 0;
        ConsumeFrameSkippedNoHost = 0;
        PartyMoveSkippedNoResolver = 0;
    }

    /// <summary>
    /// 构造 0x86 的 6B 回帧 <c>C1 06 55 55 [type] [result]</c>。
    /// ★ 任何 result 路径的 type 都取自请求帧[4]（v53 = *(a2+4)，0x14001da39）；
    /// [5] = n5（result，初值 0）。帧长字段 06 与实发 6 字节自洽。
    /// </summary>
    public static byte[] BuildReply(byte type, byte result)
    {
        byte[] frame = new byte[ReplyLength];
        ReplyHead.CopyTo(frame, 0);
        frame[4] = type;
        frame[5] = result;
        return frame;
    }

    /// <summary>
    /// 0x85 的 28B 帧构造（<b>布局文档化 + 自检消费；生产不发送</b> —— 帧头 4 字节在原版是
    /// 未初始化栈值，见类注释半建模①）。
    /// <para>布局（rsp+60h 起）：+4=type（n9_1）· +5=结果旗（n2，装载预设 2）·
    /// +6..7/+8..9 = x/y（v13 预设 -1 ⇒ 0xFFFF；D510 的 a7/a8）·
    /// +14..17 = 冷却秒（v14 预设 -1 ⇒ 0xFFFFFFFF；D510 的 a5）·
    /// +18..25 = 事件系统两 dword（v15 预设 0；a9/a10）· +26 = 事件旗（a11）·
    /// +27 = 可传送旗（a6，D510 在「可传送」支置 1）。★ +0..3 = 未初始化栈 ⇒ 补 0。</para>
    /// </summary>
    public static byte[] BuildQueryReply(byte type)
    {
        byte[] frame = new byte[QueryReplyLength];
        frame[4] = type;
        frame[5] = QueryFlagPreset;
        frame[6] = 0xFF;
        frame[7] = 0xFF;
        frame[8] = 0xFF;
        frame[9] = 0xFF;
        frame[14] = 0xFF;
        frame[15] = 0xFF;
        frame[16] = 0xFF;
        frame[17] = 0xFF;
        return frame;
    }

    /// <summary>
    /// 上行帧解析（原版无长度门，此处防御性要求 ≥5）：<c>[2]=0xBF [3]=子码 [4]=type</c>。
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> frame, out byte sub, out byte type)
    {
        sub = 0;
        type = 0;
        if (frame.Length < MinFrameLength)
        {
            return false;
        }

        sub = frame[3];
        type = frame[4];
        return sub is SubQuery or SubExecute;
    }

    /// <summary>分发侧判据：帧[3] 是否传送双子码（宿主 = CG 0xBF 内层 switch）。</summary>
    public static bool IsTeleportSubcode(int sub) => sub is SubQuery or SubExecute;

    /// <summary>
    /// 等级窗判据（0x14001dd12）：强制开关 <c>dword_1444D52AC == 1</c>，或
    /// 大师开关 <c>dword_1444D4970</c> 开 ∧ 基础等级 ≥400 ∧ <c>+183 ChangeUp ≥ 2</c> ⇒
    /// 参与等级 = 基础 + 大师级（v5[481] = +1924），否则只用基础等级。
    /// （两开关静态 0、运行期装填 ⇒ 本仓默认关：<see cref="MasterLevelGateOn"/> /
    /// <see cref="ForceMasterLevelAdd"/>。）
    /// </summary>
    public static int EffectiveLevel(int baseLevel, int changeUp, int masterLevel, bool masterGateOn, bool forceMasterAdd = false) =>
        forceMasterAdd || (masterGateOn && baseLevel >= 400 && changeUp >= 2) ? baseLevel + masterLevel : baseLevel;

    /// <summary>
    /// 金币消耗（0x14001dd7e）：<c>+344 &gt; 4</c> ⇒ 消耗 ×50。
    /// ★ 字段名订正：<c>+344</c> 在字段表里是 <c>PKLevel</c>（<c>GameObjectProperties.cs:151</c>），
    /// 不是此前注释所称的「AccountLevel」（那是 <c>+2012</c>，MoveGate 资格窗用的才是它）。
    /// </summary>
    public static long MoveCost(int requireMoney, int pkLevel) =>
        pkLevel > 4 ? (long)requireMoney * 50 : requireMoney;

    /// <summary>
    /// MoveList 等级/重置窗（0x14001dd1a..0x14001dd64，在<b>按图首中的行</b>上判）：
    /// <c>-1 = 不设限</c>；四窗全过才继续，任一不过 ⇒ result 2（不再扫下一行 —— 原版无该循环）。
    /// </summary>
    public static bool PassesLevelResetWindow(TeleportTables.MoveEntry move, int level, int reset) =>
        (move.MinLevel == -1 || level >= move.MinLevel)
        && (move.MaxLevel == -1 || level <= move.MaxLevel)
        && (move.MinReset == -1 || reset >= move.MinReset)
        && (move.MaxReset == -1 || reset <= move.MaxReset);

    /// <summary>
    /// 对象传送支的 Gate 有效性（0x14001dc5c）：Gate 号 &lt; 0x3E8 且
    /// <see cref="TeleportTables.IsGateConsumable"/>（自索引 ≤ 0x3E7 ∧ Map ≤ 0xF4）。
    /// </summary>
    public static bool IsValidTargetGate(int gate) =>
        gate >= 0 && gate < TeleportTables.GateSlotCount && TeleportTables.IsGateConsumable(gate);

    // ================================================================
    //  0x86 完整门序执行器（本轮实装，缺口 G8 收口）——
    //  sub_14001D9A0（shard_002.json 键 0x14001d9a0）结构逐字复刻；
    //  三个未建模依赖按「诚实存根 + 计数」：目标槽（零像默认）、
    //  sub_1404E6DB0（组队许可）、sub_14001D510（LABEL_70 前置检查）。
    // ================================================================

    /// <summary>组队同行移动的成员槽数（LABEL_69 的 do..while，n5_1 &lt; 5）。</summary>
    public const int PartyMemberSlots = 5;

    /// <summary>组队同行的距离上界（<c>sub_1404A8AD0(自己, 成员) &lt; 10</c>，0x14001ddf2）。</summary>
    public const int PartyMemberDistanceMax = 10;

    /// <summary><c>sub_1403A3A40</c> 等级档的顶档值 —— type 0 须 ==6（0x14001db2c）、
    /// 同行成员须 ≥6（0x14001de0e）。档值域 −1..6。</summary>
    public const int LevelTierTop = 6;

    /// <summary>11B 组队同行广播帧头（<c>n1421806529 = 0x54BF0BC1</c> 小端，0x14001de55）。</summary>
    public static readonly byte[] PartyMoveHead = [0xC1, 0x0B, 0xBF, 0x54];

    /// <summary>组队同行广播帧长（原版 <c>sub_14048E280(…, 11)</c>；第 11 字节原版未初始化 ⇒ 补 0 登记）。</summary>
    public const int PartyMoveFrameLength = 11;

    /// <summary>目标槽读（③④ 门）的三态结果。</summary>
    public enum TargetRead
    {
        /// <summary>槽空（type 2/3 队列 head==tail；其余 objIdx 越界 / 生存期 0.0f / record 指针空）⇒ result 3。</summary>
        Empty,

        /// <summary>record 在但 Gate(record+8) == -1 ⇒ result 3（LABEL_85）。</summary>
        GateUnset,

        /// <summary>record 有效 ⇒ 进 ⑤（type≠0）/ ⑥（type 0）。</summary>
        Valid,
    }

    /// <summary>目标槽 record 像（CBossFightSystem 槽 +8/+12/+16 = Gate/X/Y；
    /// X/Y 是 LABEL_69 组队广播帧的坐标源，经 <c>sub_14001D510</c> 的 a7/a8 透传）。</summary>
    public readonly record struct TargetSlot(int Gate, int X, int Y);

    /// <summary>目标槽读取器（③ 门的数据源 = CBossFightSystem 9 类型槽）。</summary>
    public delegate TargetRead TargetSlotReader(byte type, out TargetSlot slot);

    /// <summary>目标槽读取器注入点。<b>null = 零像稳态</b>（部署态不开 Boss 战事件 ⇒ 恒 Empty ⇒
    /// result 3，与第四十八轮裁定的运行期行为逐字一致）；接线后全链激活。</summary>
    internal static TargetSlotReader? TargetSlotProvider { get; set; }

    /// <summary>大师级强制相加开关（<c>dword_1444D52AC == 1</c>，0x14001dcd8）—— 原版静态 0，本仓默认关。</summary>
    internal static bool ForceMasterLevelAdd { get; set; }

    /// <summary>大师级条件相加开关（<c>dword_1444D4970</c>，0x14001dce4）—— 原版静态 0，本仓默认关。</summary>
    internal static bool MasterLevelGateOn { get; set; }

    /// <summary>执行器被调用的次数（每次 0x86 一计）。</summary>
    public static int ExecuteGateRuns { get; internal set; }

    /// <summary>① 五重门拒绝 ⇒ <b>不回帧</b>静默返回的次数（执行器回 null）。</summary>
    public static int EntryGateNoReplies { get; internal set; }

    /// <summary>存根放行：<c>sub_1404B3950</c>（玩法态位旗）未建模的次数。</summary>
    public static int PlayStateGateStubPasses { get; internal set; }

    /// <summary>存根放行：<c>sub_1404E6DB0</c>（组队移动许可）未建模、在队即放行的次数（result 5 不可达）。</summary>
    public static int PartyPermissionStubPasses { get; internal set; }

    /// <summary>provider 已接线但目标槽报空 ⇒ result 3 的次数（零像默认走
    /// <see cref="ExecuteZeroImageReplies"/>，两账分开）。</summary>
    public static int TargetSlotEmptyReplies { get; internal set; }

    /// <summary>record 在但 Gate == -1 ⇒ result 3 的次数（LABEL_85）。</summary>
    public static int TargetGateUnsetReplies { get; internal set; }

    /// <summary>⑤ 金币扣减落地次数（含扣到下限 0）。</summary>
    public static int MoneyDeductions { get; internal set; }

    /// <summary>未建模：<c>sub_14041FAD0</c>（扣款后的重算/同步通知）被跳过的次数。</summary>
    public static int MoneyRecalcSkipped { get; internal set; }

    /// <summary>⑥ 传送卷轴 6704 消耗次数。</summary>
    public static int ScrollsConsumed { get; internal set; }

    /// <summary>⑥ 危险物品 7196/7 消耗次数（★ 走 <c>sub_140393E20</c> 的建模件；原版此支是
    /// <c>sub_140391CB0</c> 整槽清除 + 手搓 5B 帧 —— 耐久 &gt;1 时行为有差，登记为偏差）。</summary>
    public static int DangerItemsConsumed { get; internal set; }

    /// <summary>消耗调用被拒（槽界/空槽/背包未装载）的次数 —— 原版无此失败面（直写内存），登记。</summary>
    public static int ConsumeFailures { get; internal set; }

    /// <summary>存根放行：<c>sub_14001D510</c>（LABEL_70 类型前置检查）未建模、按「可传送旗立」放行次数。</summary>
    public static int PrecheckStubPasses { get; internal set; }

    /// <summary>⑦ 组队同行分支里成员被 <see cref="MapMoveEngine.MoveGate"/> 移动的次数。</summary>
    public static int PartyMembersMoved { get; internal set; }

    /// <summary>组队同行 11B 广播因回帧出口（<see cref="MapMoveEngine.SendFrame"/>）未接线而扣发的次数。</summary>
    public static int PartyBroadcastSkippedNoHost { get; internal set; }

    /// <summary>消耗回帧（5B/8B）因回帧出口未接线而扣发的次数。</summary>
    public static int ConsumeFrameSkippedNoHost { get; internal set; }

    /// <summary>组队同行分支因对象解析器未接线而整支跳过的次数。</summary>
    public static int PartyMoveSkippedNoResolver { get; internal set; }

    /// <summary>全零 Move 行（未装载行的零像；FindRowByTargetMap 对全零行不设防 —— 照抄）。</summary>
    private static readonly TeleportTables.MoveEntry ZeroMove =
        new(0, string.Empty, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>
    /// ① 五重门前四判（<c>+24 Connected==3 ∧ +128 Type∈{1,6} ∧ +30 CloseCount≤0 ∧
    /// +3432 MapServerMoveQuit==0</c>，0x14001d9c3..0x14001da0f）—— 宿主
    /// <c>CanActInGame</c> 的同款判据在 GameObject 侧的重述；第五判
    /// <c>sub_1404B3950 ≠ 1</c> 未建模 ⇒ 由执行器存根放行。
    /// </summary>
    public static bool PassesEntryGate(GameObject go)
    {
        ArgumentNullException.ThrowIfNull(go);
        return GetNum(go, "Connected") == MapMoveEngine.ConnectedInGame
            && GetNum(go, "Type") is MapMoveEngine.ObjectTypeUser or MapMoveEngine.ObjectTypeBot
            && GetNum(go, "CloseCount") <= 0
            && GetNum(go, "MapServerMoveQuit") == 0;
    }

    /// <summary>
    /// 背包扫描上界（<c>sub_14038FD50</c> 开头与 0x86 内联扫描同款，0x14001db6e）：
    /// <c>+2000 ExtInventory</c> 0/1/2/3 ⇒ 76/108/140/172 槽，其余 ⇒ 204 槽。
    /// </summary>
    public static int InventoryScanRange(int extInventory) => extInventory switch
    {
        0 => 76,
        1 => 108,
        2 => 140,
        3 => 172,
        _ => 204,
    };

    /// <summary>
    /// 危险物品扫描 —— <c>sub_14038FD50(obj, 7196, 7)</c> 复刻（shard_015）：
    /// 槽升序扫 [0, 上界)，首个「主码 ≤ 0x2BFF ∧ 主码 == <see cref="DangerCheckCode"/> ∧
    /// +8 选项 == <see cref="DangerCheckKind"/>」⇒ 槽号；扫完无中 ⇒ −1。
    /// </summary>
    public static int ScanDangerItem(ItemSlot[]? inventory, int extInventory)
    {
        if (inventory is null)
        {
            return -1;
        }

        int range = Math.Min(InventoryScanRange(extInventory), inventory.Length);
        for (int slot = 0; slot < range; slot++)
        {
            ItemSlot item = inventory[slot];
            if (item.ItemIndex <= ItemRecordDecoder.ItemIndexMax
                && item.ItemIndex == DangerCheckCode
                && item.GetUInt16(8) == DangerCheckKind)
            {
                return slot;
            }
        }

        return -1;
    }

    /// <summary>
    /// 传送卷轴扫描 —— 0x86 的<b>内联</b>扫描（0x14001dba2，与 sub_14038FD50 不同源）：
    /// 只比主码 == <see cref="TeleportScrollItem"/>（6704），<b>不判</b> ≤0x2BFF、不判选项。
    /// </summary>
    public static int FindScrollSlot(ItemSlot[]? inventory, int extInventory)
    {
        if (inventory is null)
        {
            return -1;
        }

        int range = Math.Min(InventoryScanRange(extInventory), inventory.Length);
        for (int slot = 0; slot < range; slot++)
        {
            if (inventory[slot].GetUInt16(6) == TeleportScrollItem)
            {
                return slot;
            }
        }

        return -1;
    }

    /// <summary>
    /// 等级档 —— <c>sub_1403A3A40(_, obj)</c> 复刻（shard_015）：读 <c>+180 Class</c> 与
    /// <c>+184 Level</c>，按职业族分两张等级带表返回 0..6，带外 ⇒ −1。
    /// Class ∈ {0,1,2,5,≥8} 走 40 起表（40..130/131..181/181..231/231..281/281..331/
    /// 331..349/350..400）；Class ∈ {3,4,6,7} 走 20 起表（20..110/111..161/161..211/
    /// 211..261/261..311/311..349/350..400）。★ 两表在 181/350 处有重叠边界 —— 照抄
    /// （先判先中，重叠值归低档）。
    /// </summary>
    public static int GetLevelTier(int classId, int level)
    {
        ushort cls = (ushort)classId;
        ushort lv = (ushort)level;
        if (cls == 5 || cls <= 2 || cls >= 8)
        {
            if ((ushort)(lv - 40) <= 0x5A) { return 0; }
            if ((ushort)(lv - 131) <= 0x31) { return 1; }
            if ((ushort)(lv - 181) <= 0x31) { return 2; }
            if ((ushort)(lv - 231) <= 0x31) { return 3; }
            if ((ushort)(lv - 281) <= 0x31) { return 4; }
            if ((ushort)(lv - 331) <= 0x12) { return 5; }
            if ((ushort)(lv - 350) <= 0x32) { return 6; }
            return -1;
        }

        if ((ushort)(lv - 20) <= 0x5A) { return 0; }
        if ((ushort)(lv - 111) <= 0x31) { return 1; }
        if ((ushort)(lv - 161) <= 0x31) { return 2; }
        if ((ushort)(lv - 211) <= 0x31) { return 3; }
        if ((ushort)(lv - 261) <= 0x31) { return 4; }
        if ((ushort)(lv - 311) <= 0x26) { return 5; }
        if ((ushort)(lv - 350) <= 0x32) { return 6; }
        return -1;
    }

    /// <summary>
    /// 11B 组队同行广播帧 <c>C1 0B BF 54 [x:2] [y:2] [map] [1] [0]</c> ——
    /// LABEL_69 的 <c>n1421806529</c> 帧（0x14001de4f..0x14001de94）：x/y 来自
    /// <c>sub_14001D510</c> 的 a7/a8（目标槽 record +12/+16；D510 存根下 = 注入值或 0），
    /// map = 成员当前图低字节（+358），[9] = 1；★ 第 11 字节原版未初始化栈 ⇒ 补 0（登记）。
    /// </summary>
    public static byte[] BuildPartyMoveFrame(int x, int y, int map)
    {
        byte[] frame = new byte[PartyMoveFrameLength];
        PartyMoveHead.CopyTo(frame, 0);
        frame[4] = (byte)x;
        frame[5] = (byte)(x >> 8);
        frame[6] = (byte)y;
        frame[7] = (byte)(y >> 8);
        frame[8] = (byte)map;
        frame[9] = 1;
        return frame;
    }

    /// <summary>
    /// <b>0x86 完整门序执行器</b> —— <c>sub_14001D9A0</c> 结构逐字复刻（门序见类注释 ①..⑦）。
    /// 返回 6B 应答帧的 result 字节；<b>null = 五重门拒绝（原版静默不回帧）</b>。
    /// 回帧本体（<c>C1 06 55 55 [type] [result]</c>）由宿主经 <see cref="BuildReply"/> 发出。
    ///
    /// <para>副作用（全走既有建模件）：金币扣减写 <c>Money(+216)</c>；卷轴/危险物品消耗走
    /// <see cref="CustomJewelTable.TryConsumeOne"/>（= sub_140393E20）并经
    /// <see cref="MapMoveEngine.SendFrame"/> 回 5B/8B 帧；移动走
    /// <see cref="MapMoveEngine.MoveGate"/>（= sub_1404AD190，含 GCTeleportSend 回帧与
    /// RegenOk 握手登记）。</para>
    ///
    /// <para>★ 原版两处「不消费返回值」照抄：MoveGate 成败<b>都回 result 0</b>（0x14001df2a）；
    /// 消耗件失败不中断门序（原版直写内存无失败面 ⇒ <see cref="ConsumeFailures"/> 登记）。</para>
    /// </summary>
    /// <param name="go">请求者对象（五重门/等级/金币/背包的宿主）。</param>
    /// <param name="type">请求帧[4] 的类型号（0=卷轴支，≠0=Move 列表支；目标槽按 3368×type 取）。</param>
    /// <param name="inventory">请求者背包 239 槽（<c>Session.Inventory</c>；null ⇒ 扫描恒 −1）。</param>
    /// <param name="resolveObject">对象槽解析器（组队同行支用；null ⇒ 该支整支跳过并计数）。</param>
    /// <param name="grid">会话网格（消耗清槽时释放占格；null ⇒ 跳过释放，TryConsumeOne 同口径）。</param>
    /// <param name="itemTable">544B 物品表（释放需按主码取宽高；null ⇒ 跳过释放）。</param>
    public static byte? ExecuteGateSequence(
        GameObject go,
        byte type,
        ItemSlot[]? inventory,
        Func<int, GameObject?>? resolveObject = null,
        InventoryGrid? grid = null,
        ItemTable? itemTable = null)
    {
        ArgumentNullException.ThrowIfNull(go);
        ExecuteGateRuns++;

        // ---- ① 五重门（不过 ⇒ 静默不回帧，0x14001d9c3）----
        if (!PassesEntryGate(go))
        {
            EntryGateNoReplies++;
            return null;
        }

        // 第五判 sub_1404B3950（玩法态位旗）未建模 ⇒ 放行（0x7E 刀先例）。
        PlayStateGateStubPasses++;

        // ---- ② 组队门（0x14001da6a：E6E90==1 ∧ E6DB0 拒 ⇒ result 5 直接 return）----
        int partyNumber = GetNum(go, "PartyNumber");
        bool inParty = GameObjectPartyTable.IsParty(partyNumber);
        if (inParty)
        {
            // sub_1404E6DB0（许可判定）未建模 ⇒ 按「许可」放行 ⇒ result 5 不可达。
            PartyPermissionStubPasses++;
        }

        // ---- ③④ 目标槽读 + Gate==-1 判（不过 ⇒ result 3）----
        TargetSlot slot = default;
        TargetRead read = TargetSlotProvider is null
            ? TargetRead.Empty
            : TargetSlotProvider(type, out slot);
        if (read != TargetRead.Valid)
        {
            if (read == TargetRead.GateUnset)
            {
                TargetGateUnsetReplies++;
            }
            else if (TargetSlotProvider is null)
            {
                ExecuteZeroImageReplies++;   // 零像稳态（旧账口径不变）
            }
            else
            {
                TargetSlotEmptyReplies++;
            }

            return ResultInvalidTarget;
        }

        int gate = slot.Gate;
        if (type != 0)
        {
            // ---- ⑤ type≠0：Gate 有效性 → MoveList 按图扫 → 等级/重置窗 → 金币门 ----
            if (!IsValidTargetGate(gate))
            {
                return ResultInvalidTarget;
            }

            _ = TeleportTables.TryGetGate(gate, out TeleportTables.GateEntry gateRow);
            int row = TeleportTables.FindRowByTargetMap(gateRow.Map);
            if (row < 0)
            {
                return ResultInvalidTarget;   // 100 行扫完无命中（LABEL_46）
            }

            TeleportTables.MoveEntry move = TeleportTables.TryGetMove(row) ?? ZeroMove;
            int level = EffectiveLevel(
                GetNum(go, "Level"),
                GetNum(go, "ChangeUp"),
                GetNum(go, "MasterLevel"),
                MasterLevelGateOn,
                ForceMasterLevelAdd);
            if (!PassesLevelResetWindow(move, level, GetNum(go, "Reset")))
            {
                return ResultStateGate;
            }

            long cost = MoveCost(move.RequireMoney, GetNum(go, "PKLevel"));
            long money = GetI64(go, "Money");
            if (money < cost)
            {
                return ResultMoney;
            }

            _ = go.TrySet("Money", Math.Max(money - cost, 0L));   // 下限 0（0x14001dd9d）
            MoneyDeductions++;
            MoneyRecalcSkipped++;   // sub_14041FAD0（扣款后重算/同步）未建模
        }
        else
        {
            // ---- ⑥ type==0：等级档 ==6 → 危险物品 7196/7 ∨ 卷轴 6704（两无 ⇒ result 4）----
            if (GetLevelTier(GetNum(go, "Class"), GetNum(go, "Level")) != LevelTierTop)
            {
                return ResultStateGate;
            }

            int ext = GetNum(go, "ExtInventory");
            int danger = ScanDangerItem(inventory, ext);
            int scroll = FindScrollSlot(inventory, ext);
            if (danger == -1)
            {
                if (scroll == -1)
                {
                    return ResultDangerItem;
                }

                if (ConsumeSlot(inventory, (byte)scroll, go.Index, grid, itemTable))
                {
                    ScrollsConsumed++;
                }
            }
            else if (ConsumeSlot(inventory, (byte)danger, go.Index, grid, itemTable))
            {
                DangerItemsConsumed++;
            }
        }

        // ---- ⑦ LABEL_69/70：sub_14001D510 前置检查（未建模 ⇒ 按「可传送旗立」放行）----
        PrecheckStubPasses++;

        if (type == 0 && inParty)
        {
            MovePartyMembers(go, gate, partyNumber, slot, resolveObject);
        }

        // 原版不消费 sub_1404AD190 返回值：被引擎拒绝（LABEL_302 弹回）也照回 result 0。
        _ = MapMoveEngine.MoveGate(go, gate);
        return ResultSuccess;
    }

    /// <summary>
    /// ⑦ 组队同行支（LABEL_69，0x14001ddb0..0x14001de94）：5 成员槽逐个过六判 ——
    /// 解析在界 ∧ <c>+24==3</c> ∧（<c>+128≠1</c> ∨（<c>+30≤0 ∧ +3432==0</c>））∧ 非本人 ∧
    /// 同图（+358）∧ 距离 &lt;10（<c>sub_1404A8AD0</c> = <see cref="LuaCalcHostApi.DistanceFormula"/>）∧
    /// 等级档 ≥6 —— 过则 <see cref="MapMoveEngine.MoveGate"/> 移动 + 发 11B 广播帧。
    /// ★ 六判顺序与「拒谁」逐字照抄（含 Type≠1 免检 CloseCount 的原版怪癖）。
    /// </summary>
    private static void MovePartyMembers(
        GameObject self,
        int gate,
        int partyNumber,
        TargetSlot slot,
        Func<int, GameObject?>? resolveObject)
    {
        if (resolveObject is null)
        {
            PartyMoveSkippedNoResolver++;
            return;
        }

        int selfMap = GetNum(self, "Map");
        for (int memberSlot = 0; memberSlot < PartyMemberSlots; memberSlot++)
        {
            int memberIndex = GameObjectPartyTable.GetMemberIndex(partyNumber, memberSlot);
            if (memberIndex < 0)
            {
                continue;   // GateFailed(-1) / SlotEmpty(-2)
            }

            GameObject? member = resolveObject(memberIndex);
            if (member is null)
            {
                continue;
            }

            if (GetNum(member, "Connected") != MapMoveEngine.ConnectedInGame)
            {
                continue;
            }

            if (GetNum(member, "Type") == MapMoveEngine.ObjectTypeUser
                && (GetNum(member, "CloseCount") > 0 || GetNum(member, "MapServerMoveQuit") != 0))
            {
                continue;
            }

            if (memberIndex == self.Index)
            {
                continue;
            }

            if (GetNum(member, "Map") != selfMap)
            {
                continue;
            }

            double distance = LuaCalcHostApi.DistanceFormula(
                GetNum(self, "X"), GetNum(self, "Y"),
                GetNum(member, "X"), GetNum(member, "Y"));
            if (distance >= PartyMemberDistanceMax)
            {
                continue;
            }

            if (GetLevelTier(GetNum(member, "Class"), GetNum(member, "Level")) < LevelTierTop)
            {
                continue;
            }

            _ = MapMoveEngine.MoveGate(member, gate);
            PartyMembersMoved++;

            byte[] frame = BuildPartyMoveFrame(slot.X, slot.Y, GetNum(member, "Map"));
            if (MapMoveEngine.SendFrame is null)
            {
                PartyBroadcastSkippedNoHost++;
            }
            else
            {
                _ = MapMoveEngine.SendFrame(memberIndex, frame);
            }
        }
    }

    /// <summary>
    /// 消耗一个槽（原版卷轴支 = <c>sub_140393E20(obj, slot, 1)</c>；危险物品支 =
    /// <c>sub_140391CB0</c> + 手搓 5B —— 本实装统一借 <see cref="CustomJewelTable.TryConsumeOne"/>
    /// 建模件，偏差见 <see cref="DangerItemsConsumed"/> 注释）并回 5B/8B 帧。
    /// </summary>
    private static bool ConsumeSlot(
        ItemSlot[]? inventory,
        byte slot,
        int objectIndex,
        InventoryGrid? grid,
        ItemTable? itemTable)
    {
        if (inventory is null
            || !CustomJewelTable.TryConsumeOne(inventory, slot, out byte[]? replyFrame, grid, itemTable))
        {
            ConsumeFailures++;
            return false;
        }

        if (replyFrame is not null)
        {
            if (MapMoveEngine.SendFrame is null)
            {
                ConsumeFrameSkippedNoHost++;
            }
            else
            {
                _ = MapMoveEngine.SendFrame(objectIndex, replyFrame);
            }
        }

        return true;
    }

    // ==================== 属性存取（与 MapMoveEngine 同款：走 GameObjectStorage 转换器，
    //   Kind.Char 回 1 字符串 / Kind.Bool 回 bool，直接 Convert 会炸）====================

    private static int GetNum(GameObject go, string name)
    {
        if (!go.TryGet(name, out object? value) || value is null)
        {
            return 0;
        }

        return value is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(value);
    }

    private static long GetI64(GameObject go, string name) =>
        go.TryGet(name, out object? value) && value is not null ? GameObjectStorage.ToLong(value) : 0L;
}
