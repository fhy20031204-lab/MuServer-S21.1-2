namespace MuServer.GameServer;

/// <summary>
/// <c>0x22 CGItemGetRecv</c> 的 S21 新增守卫（批 A）。
///
/// <para><b>证据</b>：原版 <c>sub_140395E60</c>（IDA 9.5 现跑，707 行），
/// 守卫链与拒绝串见 <c>_diff_s20_s21/0x22_S21守卫链_取证_2026-10-17.md</c> §二。
/// 该链在 S20 里<b>完全不存在</b>：S20 的 <c>[ItemGet]</c> 家族共 6 条串，<b>0 条</b> reject。</para>
///
/// <para><b>与五重门的分工</b>：原版入口的索引/类型/状态(<c>+128</c>)/<c>+30</c>/<c>+3432</c>
/// 五个静默门已由 <see cref="ClientSession.CanActInGame"/> 覆盖（<c>sub_1404A8D10</c>，
/// 自检见 <c>VerifySessionStateMachine</c>）；本类只补其后三关，顺序与原文一致：
/// <c>DieRegen(+562)</c> → <c>Interface(+1164)</c> → <c>DuelSpectator(sub_14034FC50)</c>。</para>
///
/// <para><b>拒绝动作</b>：三关都发 <b>22 B 拒帧</b>（原版 <c>sub_14048E280(..., 22)</c>），
/// 与 <c>MAP_ITEM_RANGE</c> 同一帧形 —— 与五重门的"裸 return 不发帧"严格不同。</para>
/// </summary>
internal enum ItemGetGate
{
    /// <summary>三关全过。</summary>
    Pass = 0,

    /// <summary>#1 <c>DieRegen(obj+562) != 0</c> —— 死亡等待复活中。</summary>
    DieRegen = 1,

    /// <summary>
    /// #2 <c>(Interface(obj+1164) &amp; 3) != 0 &amp;&amp; (((u16)Interface) &gt;&gt; 6) != 3</c> ——
    /// 接口占用中（3 是原版放行值）。
    /// </summary>
    InterfaceBusy = 2,

    /// <summary>#3 <c>sub_14034FC50(obj) != 0</c> —— 决斗观战者不得拾取。</summary>
    DuelSpectator = 3,
}

/// <summary>
/// <c>0x22</c> 的**事务进行中拒因**（R165）：原生 <c>sub_140395E60</c> L156-180，
/// 在 DuelSpectator 之后、<c>MAP_ITEM_RANGE</c> 之前。
/// </summary>
internal enum ItemGetTransactionGate
{
    /// <summary>两把状态锁都不在「进行中」。</summary>
    Pass = 0,

    /// <summary>角色还原事务未结束 —— "CharacterRestore transaction check failed"。</summary>
    CharacterRestore = 1,

    /// <summary>个人摊位请求在途 —— "PersonalShopReqDB"。</summary>
    PersonalShopRequest = 2,
}

/// <summary>
/// <c>0x22</c> 的**表依赖拒因**（R163）：<c>CheckItemGive</c> 之后、Lua 钩子之前的两关，
/// 由 <see cref="ItemGetGuards.EvaluateTableGate"/> 判定；命中即发 22B 拒帧并打原生串形日志。
/// </summary>
internal enum ItemGetTableGate
{
    /// <summary>两关全过。</summary>
    Pass = 0,

    /// <summary><c>KindB == 11</c> —— "IsEventItem ItemIndex=%d"。</summary>
    EventItem = 1,

    /// <summary>muun 表命中或 <c>KindB == 12 ∧ KindA ∈ {0,67}</c> —— "IsMuunItem/IsMuunUtil ItemIndex=%d"。</summary>
    MuunItemOrUtil = 2,
}

/// <summary><see cref="ItemGetGate"/> 的纯判定（无副作用，便于自检直接覆盖）。</summary>
internal static class ItemGetGuards
{
    /// <summary>原版 Interface 放行值：<c>((u16)word &gt;&gt; 6) == 3</c>。</summary>
    public const int InterfaceIdleType = 3;

    /// <summary>
    /// 按原版顺序判定三关。注意第二关的位宽：原版先把 <c>obj+1164</c> 当 u32 取 <c>&amp;3</c>，
    /// 再<b>截成 u16</b> 后右移 6 —— 这里逐位复刻，别改成 u32 右移。
    /// </summary>
    public static ItemGetGate Evaluate(byte dieRegen, uint interfaceWord, bool isDuelSpectator)
    {
        if (dieRegen != 0)
        {
            return ItemGetGate.DieRegen;
        }

        if ((interfaceWord & 3u) != 0)
        {
            ushort narrowed = (ushort)(interfaceWord & 0xFFFFu);
            if ((narrowed >> 6) != InterfaceIdleType)
            {
                return ItemGetGate.InterfaceBusy;
            }
        }

        if (isDuelSpectator)
        {
            return ItemGetGate.DuelSpectator;
        }

        return ItemGetGate.Pass;
    }

    /// <summary>
    /// <c>0x22</c> 的**表依赖拒因两关**（2026-11-01 R163，顺序照原生 <c>sub_140395E60</c>）：
    /// <c>CheckItemGive</c> 之后的 <b>IsEventItem</b>（伪码 L240-249，串标识符 <c>aItemgetRejectS_7</c>
    /// = <c>[ItemGet][Reject] … IsEventItem ItemIndex=%d</c>）与 <b>IsMuunItem/IsMuunUtil</b>
    /// （L250-259，<c>aItemgetRejectS_14</c>）。
    ///
    /// <para><b>IsEventItem</b> 判据 = 物品表项有效 ∧ <c>KindB == 11</c>
    /// （原生 <c>HIDWORD(item[68*idx+1]) == 11</c>；实测该 KindB 段 = Temple Guard 系活动装备）。
    /// 命中即拒 —— 活动装备不能靠地面拾取带走。</para>
    ///
    /// <para><b>IsMuunItem/IsMuunUtil</b> 两半（原生 <c>||</c> 结构）：
    /// ① muun 表命中（原生 <c>dword_149FDF2E8[14*idx] &lt;= 0x2BFF</c> ⇒ 该行确为 muun 条目）；
    /// ② 表未命中的兜底段 = <c>KindB == 12 ∧ (KindA == 0 ∨ KindA == 67)</c>
    /// （实测该 KindB 段 = Imperial 系；原码另有 <c>KindA ≥ 0x2C00</c> 的损坏记录支，按不可达不复制）。
    /// ★ muun 表未装载时**不启用 ①**（原生表恒在；本仓缺件时若照抄会把一切拾取判成 muun ⇒ 过度拒绝）。</para>
    /// </summary>
    public static ItemGetTableGate EvaluateTableGate(
        ItemEntry? entry, bool muunTableLoaded, bool muunListed)
    {
        if (entry is not { } item)
        {
            // 表项缺失不在此判 —— 入包段按「544B 表无效 ⇒ InventoryInsertItem failed」处理。
            return ItemGetTableGate.Pass;
        }

        if (item.KindB == EventItemKindB)
        {
            return ItemGetTableGate.EventItem;
        }

        if (muunTableLoaded && muunListed)
        {
            return ItemGetTableGate.MuunItemOrUtil;
        }

        if (item.KindB == MuunKindB && item.KindA is 0 or 67)
        {
            return ItemGetTableGate.MuunItemOrUtil;
        }

        return ItemGetTableGate.Pass;
    }

    /// <summary>
    /// <c>0x22</c> 的 <b>QuestObjectiveItemCount</b> 门（原生 <c>sub_140395E60</c> L262-305，
    /// 串标识符 <c>aItemgetRejectS_8</c> = <c>[ItemGet][Reject] … QuestObjectiveItemCount ItemIndex=%d Level=%d</c>）。
    ///
    /// <para>原码逐行遍历 <c>QuestObjective</c>（124B 记录 = 31 列，与本仓 <see cref="QuestObjectiveTable"/>
    /// 的 <c>RecordSize</c> 同值），命中条件 = 任务状态位图匹配（<c>RequireIndex</c> 查 2-bit 状态 ==
    /// <c>RequireState</c>，<c>RequireIndex == -1</c> 视为通配）∧ <c>Type == 1</c> ∧
    /// 列2 主码 == 地面主码 ∧ 列4 等级 == 地面等级 ∧ 该职业列（15+职业）≠ 0 且 ≤ 玩家等级+1 ∧
    /// <c>Quantity ≤ 背包内该物数量</c> ⇒ 拒。</para>
    ///
    /// <para>★ 计数腿的偏离登记：原码 <c>sub_14038FE90(v25, v5)</c> 只显式传了 2 个寄存器（a3/a4 为
    /// 上一段的残留值，属本仓已登记的「IDA 未跟踪变量」型），故 <c>a4</c>（等级过滤）无法静态判定；
    /// 本仓取 <b>等级 = 地面记录等级</b>（原码前一条已要求两者相等），即「同主码同等级的数量」。</para>
    /// </summary>
    /// <param name="table">任务目标表（<c>null</c>/空表 ⇒ 不拦）。</param>
    /// <param name="inventory">239 槽背包。</param>
    /// <param name="extLevel">扩展等级（<c>obj+2000</c>）。</param>
    /// <param name="questBitfield">任务状态位图（<c>obj+1816..1865</c>，50 B；不足 50 B ⇒ 不拦）。</param>
    /// <param name="classIndex">职业索引（<c>obj+180</c>）。</param>
    /// <param name="playerLevel">玩家等级。</param>
    /// <param name="itemIndex">地面物主码。</param>
    /// <param name="itemLevel">地面物等级（槽 <c>+8</c>）。</param>
    /// <param name="items">物品表（判可堆叠）。</param>
    /// <param name="blockedRow">命中的目标行（日志用；无命中 = <c>null</c>）。</param>
    public static bool BlocksQuestObjective(
        QuestObjectiveTable? table,
        ItemSlot[]? inventory,
        int extLevel,
        ReadOnlySpan<byte> questBitfield,
        int classIndex,
        int playerLevel,
        int itemIndex,
        int itemLevel,
        ItemTable? items,
        out QuestObjectiveTable.QuestObjective? blockedRow)
    {
        blockedRow = null;
        if (table is null || table.Count == 0 || inventory is null || questBitfield.Length < 50)
        {
            return false;
        }

        foreach (QuestObjectiveTable.QuestObjective row in table.Rows)
        {
            if (row.Type != QuestObjectiveType)
            {
                continue;
            }

            int questIndex = row.RequireIndex;
            if (questIndex != -1)
            {
                if (questIndex < 0 || questIndex > QuestStateMaxIndex)
                {
                    continue;
                }

                if (QuestStateOf(questBitfield, questIndex) != row.RequireState)
                {
                    continue;
                }
            }

            if (row.ItemIndex != itemIndex || row.Level != itemLevel)
            {
                continue;
            }

            int classRequirement = row.ClassRequirementOf(classIndex);
            if (classRequirement == 0 || classRequirement > playerLevel + 1)
            {
                continue;
            }

            int owned = InventoryLedger.CountByItem(inventory, extLevel, row.ItemIndex, itemLevel, items);
            if (row.Quantity <= owned)
            {
                blockedRow = row;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <c>0x22</c> 的 <b>Duplicate ring rejected</b> 门（原生 <c>sub_140395E60</c> L356-374，
    /// <c>aItemgetRejectS_12</c> = <c>[ItemGet][Reject] … Duplicate ring rejected ItemIndex=%d Level=%d</c>）。
    ///
    /// <para>原码：主码 <b>6676</b> 且槽 <c>+8</c> 等级 <b>≠ 0</b> ⇒ 跳过本门；主码 <b>6676</b>（等级 0）
    /// 或 <b>6694</b> ⇒ 查背包数量，<c>&gt; 0</c> 即拒。6676/6694 = 不可重复持有的戒指类。</para>
    /// </summary>
    public static bool BlocksDuplicateRing(
        int itemIndex, int itemLevel, int ownedCount)
        => itemIndex switch
        {
            DuplicateRingItemIndex when itemLevel != 0 => false,
            DuplicateRingItemIndex or DuplicateRingAltItemIndex => ownedCount > 0,
            _ => false,
        };

    /// <summary>任务目标门要求的 <c>Type</c> 列值（原生 <c>rec+4 == 1</c>）。</summary>
    public const int QuestObjectiveType = 1;

    /// <summary>任务状态位图索引上限（原生 <c>v24 &lt;= 0xC7</c>）。</summary>
    public const int QuestStateMaxIndex = 0xC7;

    /// <summary>不可重复持有的戒指主码（原生 <c>6676</c>）。</summary>
    public const int DuplicateRingItemIndex = 6676;

    /// <summary>不可重复持有的戒指主码（原生 <c>6694</c>）。</summary>
    public const int DuplicateRingAltItemIndex = 6694;

    /// <summary>
    /// 任务状态位图取 2 bit（原生 <c>(*(u8*)((q&gt;&gt;2) + obj + 1816) &gt;&gt; (2*(q&amp;3))) &amp; 3</c>）。
    /// </summary>
    public static int QuestStateOf(ReadOnlySpan<byte> bitfield, int questIndex)
    {
        int byteIndex = questIndex >> 2;
        if (byteIndex < 0 || byteIndex >= bitfield.Length)
        {
            return 0;
        }

        return (bitfield[byteIndex] >> (2 * (questIndex & 3))) & 3;
    }

    /// <summary>
    /// <b>事务进行中两关</b>（原生 <c>sub_140395E60</c> L156-180，顺序：CharacterRestore → PersonalShopReqDB）。
    ///
    /// <para><b>CharacterRestore</b>：原码取 <c>*(u64*)(obj+5696)</c> 的还原事务对象，
    /// 指针为空或 <c>*(u8*)obj == 1</c> 即拒（"CharacterRestore transaction check failed"）。
    /// 本仓等价物 = 会话状态位 <c>RestoreTransactionInFlight</c>（R191 起；旧「0x40 待回计数」
    /// 代理已随进世界 0x40 扩展时序撤除，2026-11-06）。★ 偏离：原码「对象指针为空」那一半
    /// 在本仓不成立（会话恒持有还原上下文）⇒ 只实现「进行中」一半。</para>
    ///
    /// <para><b>PersonalShopReqDB</b>：原码取 <c>*(u64*)(obj+5192)</c> 的摊位请求对象，
    /// 指针为空或 <c>*(u8*)(obj+1) == 1</c>（请求在途）即拒。本仓等价物 = 本会话在
    /// <c>_shopRegisterPending / _shopDeletePending / _shopProfilePending</c> 任一表里挂着单子。</para>
    /// </summary>
    public static ItemGetTransactionGate EvaluateTransactionGate(bool restorePending, bool shopRequestPending)
    {
        if (restorePending)
        {
            return ItemGetTransactionGate.CharacterRestore;
        }

        return shopRequestPending ? ItemGetTransactionGate.PersonalShopRequest : ItemGetTransactionGate.Pass;
    }

    /// <summary>日志用一句话（保留原版串，便于和伪码/GREP 对齐）。</summary>
    public static string DescribeTransaction(ItemGetTransactionGate gate) => gate switch
    {
        ItemGetTransactionGate.CharacterRestore => "CharacterRestore transaction check failed",
        ItemGetTransactionGate.PersonalShopRequest => "PersonalShopReqDB",
        _ => "pass",
    };

    /// <summary>活动装备的 KindB（原生 <c>== 11</c>；Temple Guard 系）。</summary>
    public const int EventItemKindB = 11;

    /// <summary>muun 系物品的 KindB（原生 <c>== 12</c>；Imperial 系）。</summary>
    public const int MuunKindB = 12;

    /// <summary>日志用的一句话（保留原版串的关键字，便于和伪码/GREP 对齐）。</summary>
    public static string Describe(ItemGetGate gate) => gate switch
    {
        ItemGetGate.Pass => "pass",
        ItemGetGate.DieRegen => "DieRegen",
        ItemGetGate.InterfaceBusy => "Interface.use/type",
        ItemGetGate.DuelSpectator => "DuelSpectator",
        _ => "unknown",
    };
}
