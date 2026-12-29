namespace MuServer.GameServer;

/// <summary>0x24 背包→背包执行器的三种终态（原版 <c>sub_140394300</c> 的返回值 + <c>&amp;a5</c> 旗语义）。</summary>
internal enum InventoryMoveStatus
{
    /// <summary>原版返回 <c>-1</c>：门失败 / 插入失败 / 合并后源仍有余量 —— 回 24B 拒绝帧。</summary>
    Rejected,

    /// <summary>真实移动成功（原版返回 <c>a5=0</c>）—— 回 24B 成功帧（[4]=0、槽=目标、外观=目标槽）。</summary>
    Moved,

    /// <summary>
    /// 堆叠合并清空了源槽（原版 <c>sub_140392170</c> 置 <c>*a5=0</c> ⇒ 返回 0）—— 已发 5B
    /// <c>C1 05 28 01 ⟨源槽⟩</c>，回 24B 成功帧（外观=目标槽的新堆叠）。
    /// </summary>
    MergedSourceEmpty,
}

/// <summary>
/// ★ <b>0x24 物品移动 —— 背包→背包执行器</b>（G-22 第一批，2026-10-26）。
/// 原版 <c>sub_140394300</c>（253 行伪码）的逐门复刻 + 堆叠合并 <c>sub_140392170</c>。
///
/// <para><b>为什么本类存在</b>：旧账（第二十二轮起的 <c>HandleItemMove</c> 注释）称
/// 「sFlag==0 无执行分支、一路落到 [ItemMove Unk Metod]」—— <b>该判断是误读</b>：
/// 分发器 <c>sub_140397580</c> 对 <c>sFlag==0 ∧ tFlag==0</c> 在反作弊旗（<c>obj+4685/+4687</c>）
/// 未置位时直接调 <c>sub_140394300</c>；<c>[ItemMove Unk Metod]</c> 日志只对真正未知的
/// 旗组合（sFlag==21 的非法 tFlag、sFlag==22∧tFlag!=22、其余未登记 sFlag）触发。
/// 本类即该执行器的托管实装。</para>
///
/// <para><b>门序（照抄原版，顺序有意义）</b>：</para>
/// <list type="number">
/// <item>槽域门：源/目标各自 <c>≤ 0xCB</c> 或 <c>∈ {236,237,238}</c>（<c>(u16)(slot-236) &gt; 2 ⇒ 拒</c>）；</item>
/// <item>扩展行门：源与目标各自按段查 <c>sess+2000</c>（<see cref="ClientSession.InventoryLevel"/>）——
/// <c>[0x4C,0x6C)≥1 · [0x6C,0x8C)≥2 · [0x8C,0xAC)≥3 · [0xAC,0xCC)≥4</c>，<c>≥0xCC</c> 免查；</item>
/// <item><c>源 == 目标 ⇒ 拒</c>；</item>
/// <item>防复制门 <c>sub_1404AED80</c> ⇒ <see cref="DuplicateItemGuard.HasDuplicate"/>（背包与本人交易箱；
/// 原版八段扫描 + 断链，见 G-27 登记）；</item>
/// <item>可堆叠类 + <c>+248==1</c> 拒：<c>sub_140379FA0</c> = <c>KindA∈{46,47} ∨ (ItemGroup&amp;0xFF)==20</c>；</item>
/// <item>22 类耐久封印拒：<c>(BYTE)ItemGroup==22 ∧ 耐久(+36)==254.0f</c>
/// （常量 <c>dword_14083F9D4</c> = <b>254.0f</b>，2026-10-26 自脱壳镜像
/// <c>dump/GameServerU.exe</c> <c>.data</c> 直读钉值）；</item>
/// <item>目标槽门 <c>sub_140390730</c>：主码有效门 + <b>网格区（12..235 且 ∉{236..238}）直通</b>；
/// 装备区（0..11/236..238）已复刻 <c>sub_140390730</c> 全门序（等级/五维/16 职业列/Slot/双手/
/// 地图黑名单/另一手同码）；空装备槽可真实搬入，<b>装备聚合/重算由宿主回调</b>；</item>
/// <item>堆叠合并 <c>sub_140392170</c>（同码同级 ⇒ 耐久=数量转移，<c>ItemOverlap</c> 为容量列）；</item>
/// <item>真实移动：释放源格（<c>sub_1403911A0(…,255)</c>）→ 312B 整拷 → 定点插入
/// <c>sub_1403918E0</c>（目标空门 + 网格适配）→ 清源记录（<c>sub_140391CB0</c>）。</item>
/// </list>
///
/// <para><b>已登记偏差（不伪造）</b>：</para>
/// <list type="bullet">
/// <item>插入失败后<b>回补源格占用</b>：原版只回滚交易窗快照（<c>sess+1184</c> 的 224B），源格保持
/// 释放态（网格⇄账本失同步的原版边缘缺陷）；重写版维持自建不变量「网格 ⇄ 账本一致」
/// （<see cref="InventoryGrid.RebuildFromInventory"/> 同款理由），失败即回补；</item>
/// <item>合并恰好装满（<c>目标==容量</c>）时按原版走满堆变换支（R192）：<see cref="ItemStackTable"/>
/// 命中 <c>CreateItemIndex</c> ⇒ 清目标（<c>sub_140391CB0</c>）+ 5B <c>C1 05 28 槽 01</c> +
/// 235 背包直投取号（07/00，回包由 <c>HandleItemSerialReply</c> 落格）；无换码行或取号未受理
/// 才退回 8B 数量帧并保留满堆；</item>
/// <item>ITR/ITL 特例（地图 45..50/98..99 ∧ 物品 7391）只保留日志，原版还调
/// <c>sub_140227870/sub_14022BFC0</c>（幻影寺院登记，未建模）；</item>
/// <item><c>sub_1404BF730</c>（容器操作审计）、<c>sub_1402AA090</c>（脚本通知）、
/// <c>sub_140393B50</c>（移动后重算链）—— 审计降级为日志行，后两者未接线。</item>
/// </list>
/// </summary>
internal static class ItemMoveExecutor
{
    /// <summary>槽域上界（<c>0xCB</c>）—— 越过它只剩 {236,237,238} 三槽合法。</summary>
    public const int GridSlotMax = 0xCB;

    /// <summary>特殊三槽基（装备/宠物区，无网格语义）。</summary>
    public const int SpecialSlotBase = 236;

    /// <summary>22 类「耐久封印」判值 —— <c>dword_14083F9D4</c> = 254.0f（脱壳镜像直读）。</summary>
    public const float SealedDurability = 254.0f;

    /// <summary>合并后源槽清理阈值 —— <c>dword_14083F860</c> = 1.0f（脱壳镜像直读）。</summary>
    public const float MergeSourceClearThreshold = 1.0f;

    /// <summary>幻影寺院 ITR 地图段下界（原版 <c>(map-45)&lt;=5</c>）。</summary>
    public const int IllusionTempleMapFirst = 45;

    /// <summary>幻影寺院 ITR 地图段上界（含）。</summary>
    public const int IllusionTempleMapLast = 50;

    /// <summary>ITL 地图段下界（原版 <c>(map-98)&lt;=1</c>）。</summary>
    public const int ItlMapFirst = 98;

    /// <summary>ITL 地图段上界（含）。</summary>
    public const int ItlMapLast = 99;

    /// <summary>ITR/ITL 特例物品主码（钥匙类 7391）。</summary>
    public const ushort IllusionTempleKeyItem = 7391;

    /// <summary>未实装门的固定登记（供文档/总账引用，不自检展开）。</summary>
    public static IReadOnlyList<string> UnmodelledGates { get; } =
    [
        "equipZone sub_140390730 已复刻（等级/五维含 +250/+252 减免/16 职业列/Slot/双手/地图/另一手/替代需求支）；常规装备可移回背包；仍缺特殊宠物槽卸装生命周期",
        "anti-cheat 前置旗 obj+4685/+4687（无写入者建模）⇒ 恒走执行器",
        "sub_1404AED80 的 5 段未建模容器 + 断链（G-27）；已扫描背包、本人交易箱与本人已开张摊位（G-42）",
        "满堆变换：235 背包直投已接（R192）；236/237/254/255 四类目的地与 obj+4107 五种待接收帧仍未建模",
        "sub_140227870/sub_14022BFC0 幻影寺院登记、sub_1402AA090 脚本通知、sub_140393B50 重算链",
    ];

    /// <summary>
    /// 背包→背包移动（<c>sub_140394300</c>）。副作用：会话背包/网格、<paramref name="send"/>
    /// 回调（8B 数量帧 / 5B 消耗帧）。线程模型与原版一致：调用方须在 <c>ActionSync</c> 内串行。
    /// </summary>
    public static InventoryMoveStatus MoveInventoryToInventory(
        ClientSession session,
        ushort sourceSlot,
        ushort targetSlot,
        ItemTable table,
        Action<byte[]> send,
        Action<string>? info = null,
        Action<string>? warn = null,
        TradeBox? ownTradeBox = null,
        Func<uint, int>? extraDupHits = null,
        byte[]? duplicateNotice = null,
        Func<ItemSerialProtocol.Drop, bool>? requestCreate = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(send);
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null)
        {
            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 1：槽域（源/目标各自）----
        if (!IsSlotInDomain(sourceSlot) || !IsSlotInDomain(targetSlot))
        {
            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 2：扩展行（源/目标各自，原版两段独立判定）----
        if (!PassesExpansionGate(sourceSlot, session.InventoryLevel)
            || !PassesExpansionGate(targetSlot, session.InventoryLevel))
        {
            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 3：源 == 目标 ----
        if (sourceSlot == targetSlot)
        {
            return InventoryMoveStatus.Rejected;
        }

        ItemSlot record = inventory[sourceSlot];
        int movedIndex = record.ItemIndex;

        // ---- 门 4：防复制（背包、本人交易箱、已建模的额外段；第 2 处同 Serial 命中 ⇒ 拒）----
        if (DuplicateItemGuard.HasDuplicate(inventory, record.Serial, ownTradeBox, extraDupHits))
        {
            // 原版 sub_1404AED80 L88-90：命中后经 sub_1403EB490 发 0x0D 提示帧（文案 482）。
            if (duplicateNotice is not null) { send(duplicateNotice); }
            warn?.Invoke(
                $"[ItemMove] session {session.Id}: slot {sourceSlot} serial 0x{record.Serial:X8} " +
                $"防复制门命中（DuplicateItemGuard.RejectMessageCode={DuplicateItemGuard.RejectMessageCode}）⇒ 拒");
            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 4½：时效件（+230）终局支（sub_1403995A0:176..183，2026-11-01 实装）----
        // 原码形状：源 +230==1 ∧ 目标 ∈ [0xC,0xEF) ⇒ ①目标也 +230≠0 ⇒ 走续期合并 sub_140274BC0；
        // ②无论合并成不成，**都直接 return** ⇒ 时效件在背包带内不会被普通移动、也不会进堆叠合并支。
        // 本仓照抄这个终局语义（空目标槽同样不动 —— 不是遗漏，是原版行为）。
        if (record.Flag230 == 1 && IsInventoryBandSlot(targetSlot))
        {
            if (inventory[targetSlot].Flag230 != 0)
            {
                bool extended = PeriodExtendFlow.TryExtend(
                    session, inventory, sourceSlot, targetSlot, table, send, info: info);
                info?.Invoke(
                    $"[ItemMove] session {session.Id}: 时效支 {sourceSlot}→{targetSlot} code 0x{movedIndex:X4} " +
                    $"⇒ 续期{(extended ? "成功" : "未成（门/上限未过）")}，本支终局（原码 return，不做普通移动）");
            }
            else
            {
                info?.Invoke(
                    $"[ItemMove] session {session.Id}: 源是时效件而目标 {targetSlot} 非时效件 " +
                    "⇒ 原码直接 return（既不移也不合）");
            }

            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 5：可堆叠类 + +248==1（sub_140379FA0）----
        if (IsStackMoveType(table, record.ItemIndex) && record.GetByte(248) == 1)
        {
            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 6：22 类耐久封印（dword_14083F9D4 = 254.0f）----
        if (IsItemGroupLowByte(table, record.ItemIndex, 22) && record.Durability == SealedDurability)
        {
            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 7：目标槽门（sub_140390730 全门序）----
        if (!PassesTargetSlotGate(record, targetSlot, table, session, inventory, out string? gateReason))
        {
            if (gateReason is not null)
            {
                info?.Invoke($"[ItemMove] session {session.Id}: target {targetSlot} ⇒ {gateReason}");
            }

            return InventoryMoveStatus.Rejected;
        }

        // ★ G-56⑦（2026-11-04 一手伪码取证）：原版 sub_140394300 **没有**「源/目标同为装备区 ⇒ 整体拒绝」
        //   这一门 —— 全文只有槽域、扩展背包、源≠目标、防复制、可堆叠、类型 22 封印、目标槽门
        //   sub_140390730、堆叠合并、网格释放/插入。装备目标槽能否落位全由门 7 逐项判
        //   （等级 / 五维+减免 / 职业 / Slot 配对 / 左右手冲突 / 成对槽 / 地图黑名单），
        //   本仓 PassesTargetSlotGate 已 1:1 复刻。此前自造的同域拒绝把武器↔盾、双翼等
        //   **合法重定位**（目标槽为空且门 7 放行）一并挡掉 ⇒ 摘除。
        //   ⚠ 原版也不做真正的「两件互换」：sub_1403918E0 定点插入要求目标槽为空，非空仍拒。
        //   特殊槽（宠物等）保持拒绝：本仓没有这些槽的 effect / 生命周期拆卸。
        if (sourceSlot >= SpecialSlotBase)
        {
            info?.Invoke($"[ItemMove] session {session.Id}: unsupported special source {sourceSlot}");
            return InventoryMoveStatus.Rejected;
        }

        // ---- 门 8：堆叠合并尝试（sub_140392170）；装备槽不合并 ----
        if (!IsEquipZoneSlot(targetSlot)
            && TryMergeStack(session, inventory, sourceSlot, targetSlot, table, send, info, requestCreate))
        {
            // 合并已发生：源被清空 ⇒ 成功（5B 已发）；否则原版返回 -1（8B 已发）。
            return inventory[sourceSlot].IsEmpty
                ? InventoryMoveStatus.MergedSourceEmpty
                : InventoryMoveStatus.Rejected;
        }

        // ---- 门 9：真实移动 ----
        if (!table.TryGetSize(record.ItemIndex, out int width, out int height))
        {
            // 原版：网格适配读表 +24/+28，表未装载 ⇒ 适配分支为假 ⇒ 插入 -1。
            return InventoryMoveStatus.Rejected;
        }

        session.Grid.ReleaseByRecord(sourceSlot, record, table, warn);

        // 定点插入（sub_1403918E0）：目标空门 + 主码有效门 + 网格适配。
        if (!TryPlaceIntoInventory(session, inventory, record.Raw, record.ItemIndex, targetSlot, table, info))
        {
            // 已登记偏差：原版此处不回补源格（网格失同步的边缘缺陷），重写版维持网格⇄账本不变量。
            session.Grid.OccupyForSlot(sourceSlot, width, height);
            return InventoryMoveStatus.Rejected;
        }

        if (IsEquipZoneSlot(targetSlot))
        {
            inventory[sourceSlot].ClearInPlace();
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
            info?.Invoke(
                $"[ItemMove] session {session.Id}: {sourceSlot} → equip {targetSlot} " +
                $"item 0x{movedIndex:X4} ⇒ Moved（装备聚合/重算由宿主回调）");
            return InventoryMoveStatus.Moved;
        }

        // ITR/ITL 特例日志（原版 sub_140227870/sub_14022BFC0 登记未建模，保留日志面）。
        if (record.ItemIndex == IllusionTempleKeyItem)
        {
            int map = session.MapNumber;
            if (map is >= IllusionTempleMapFirst and <= IllusionTempleMapLast)
            {
                info?.Invoke($"[ ITR ][gObjInventoryMoveItem] map {map} item 7391 ⇒ target {targetSlot}");
            }
            else if (map is >= ItlMapFirst and <= ItlMapLast)
            {
                info?.Invoke($"[ ITL ][gObjInventoryMoveItem] map {map} item 7391 ⇒ target {targetSlot}");
            }
        }

        // 清源记录（sub_140391CB0 的记录清空半段；格已在插入前释放）。
        inventory[sourceSlot].ClearInPlace();
        InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
        info?.Invoke(
            $"[ItemMove] session {session.Id}: {sourceSlot} → {targetSlot} " +
            $"item 0x{movedIndex:X4} ({width}×{height}) ⇒ Moved（审计：sub_1404BF730 降级为日志）");
        return InventoryMoveStatus.Moved;
    }

    /// <summary>
    /// 定点插入背包（<c>sub_1403918E0</c>）：目标空门 + 主码有效门 + 网格适配 / 装备槽直拷。
    /// 调用方负责源侧释放与日志；失败时不改动源记录。仓库取件（<c>sub_140394B80</c>）共用本插入器。
    /// </summary>
    internal static bool TryPlaceIntoInventory(
        ClientSession session,
        ItemSlot[] inventory,
        ReadOnlySpan<byte> raw,
        ushort itemIndex,
        ushort targetSlot,
        ItemTable table,
        Action<string>? info = null)
    {
        if (itemIndex > ItemTable.ItemIndexMax)
        {
            return false;
        }

        if (!table.TryGetSize(itemIndex, out int width, out int height))
        {
            return false;
        }

        if (inventory[targetSlot].ItemIndex <= ItemTable.ItemIndexMax)
        {
            return false;
        }

        if (IsEquipZoneSlot(targetSlot))
        {
            inventory[targetSlot].CopyFrom(raw);
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
            return true;
        }

        if (targetSlot < InventoryGrid.FirstSlot || targetSlot >= InventoryGrid.SpecialSlotFirst)
        {
            return false;
        }

        int cell = targetSlot - InventoryGrid.FirstSlot;
        if (session.Grid.TryOccupyRegion(
                cell,
                cell % InventoryGrid.Columns,
                cell / InventoryGrid.Columns,
                width,
                height) < 0)
        {
            return false;
        }

        inventory[targetSlot].CopyFrom(raw);
        inventory[targetSlot].EquipmentOccupiedFlag = 0;
        session.Grid.OccupyForSlot(targetSlot, width, height);
        return true;
    }

    /// <summary>槽域门：<c>≤ 0xCB</c> 或 <c>∈ {236,237,238}</c>（原版 <c>(u16)(slot-236) &gt; 2 ⇒ 拒</c>）。</summary>
    public static bool IsSlotInDomain(ushort slot) =>
        slot <= GridSlotMax || (ushort)(slot - SpecialSlotBase) <= 2;

    /// <summary>装备/宠物区槽（<c>sub_140390730</c> 完整门的作用域；网格区直通）。</summary>
    public static bool IsEquipZoneSlot(ushort slot) =>
        slot <= InventoryLedger.EquipmentSlotCount - 1 || (ushort)(slot - SpecialSlotBase) <= 2;

    /// <summary>
    /// 背包带（<c>sub_1403995A0</c> 的 <c>v14 = target ≥ 0xC ∧ target &lt; 0xEF</c>）——
    /// 时效支只在目标落在这个带里时触发（装备区 0..11 不算，236..238 也算带内）。
    /// </summary>
    public static bool IsInventoryBandSlot(ushort slot) => slot >= 0xC && slot < 0xEF;

    /// <summary>
    /// 扩展行门（原版两处同款阶梯）：<c>[0x4C,0x6C)≥1 · [0x6C,0x8C)≥2 · [0x8C,0xAC)≥3 · [0xAC,0xCC)≥4</c>；
    /// <c>≥0xCC</c>（只剩 236..238）与 <c>&lt;0x4C</c> 免查。
    /// </summary>
    public static bool PassesExpansionGate(ushort slot, int inventoryLevel)
    {
        if (slot < 0x4C || slot >= 0xCC)
        {
            return true;
        }

        int required = slot >= 0xAC ? 4 : slot >= 0x8C ? 3 : slot >= 0x6C ? 2 : 1;
        return inventoryLevel >= required;
    }

    // ---- sub_140390730 常量（伪码逐字）----
    private const ulong EquipMapMask = 0x27E00000FC0000;  // 18..23 · 45..50 · 53
    private const ulong WingItemMask = 0x4000001E0000001; // 相对 6666 的禁用集
    private const ulong WingPairMask = 0x40008000000101;  // 相对 6724 的配对集
    private const uint ShieldClassMask = 0x9802;          // 槽 1 职业 {1,11,12,15}
    private const ulong MasteryKindMask = 0x8000020804C000;
    private const int TwoHandOtherA = 2055;
    private const int TwoHandOtherB = 2063;

    /// <summary>记录 <c>+250</c>（u16）= 本件自带的「减少需求 Strength」——
    /// 一手 <c>sub_140390730:53/65</c>：`sum &lt; *(u16*)(a3+110) - *(u16*)(a3+250)`。</summary>
    public const int RequireReductionStrengthOffset = 250;

    /// <summary>记录 <c>+252</c>（u16）= 「减少需求 Dexterity」—— 一手 <c>:56/67</c>。</summary>
    public const int RequireReductionDexterityOffset = 252;

    /// <summary>
    /// 目标槽门 <c>sub_140390730</c> 全门序（2026-10-26 取证）：
    /// 主码 → 网格槽直通 → Slot=0xFF → Level+MasterLevel → 五维（mastery/class1 特例）
    /// → 16 职业列 → Slot 类型 → 槽 1 职业掩码 → 双手/盾 → 地图黑名单 → 另一手同码。
    /// <para><b>2026-10-30 补全</b>：记录 <c>+250/+252</c> 的需求减免已接（两支都参与，一手 :53..57/:65..68）；同时按一手订正替代需求支的配对 = <c>Str ∧ Energy</c>（旧写 <c>Str ∧ Dex</c> 会把「力量够而能量不足」这类本应放行的角色错拒 —— 原版 :53 的两个加数是 <c>a2[232]+a2[280]</c> 与 <c>a2[244]+a2[292]</c>）。仍登记：装备聚合/重算由宿主回调。</para>
    /// </summary>
    internal static bool PassesTargetSlotGate(
        ItemSlot record, ushort targetSlot, ItemTable table, ClientSession session,
        ItemSlot[] inventory, out string? reason)
    {
        reason = null;
        int itemIndex = record.ItemIndex;
        if (itemIndex > ItemTable.ItemIndexMax)
        {
            reason = "主码无效";
            return false;
        }

        if (!IsEquipZoneSlot(targetSlot))
        {
            return true;
        }

        if (session.Attributes is not { } attrs)
        {
            reason = "角色属性未装载";
            return false;
        }

        if (table.Find((ushort)itemIndex) is not { } entry || entry.Index > ItemTable.ItemIndexMax)
        {
            reason = "物品表未装载";
            return false;
        }

        int itemSlot = entry.Slot;
        if (itemSlot == 0xFF)
        {
            reason = "物品 Slot=0xFF";
            return false;
        }

        if (attrs.MasterLevel + attrs.Level < entry.RequireLevel)
        {
            reason = $"等级不足（{attrs.MasterLevel + attrs.Level} < {entry.RequireLevel}）";
            return false;
        }

        int str = attrs.Base[CharacterAttributes.StatStrength] + attrs.Add[CharacterAttributes.StatStrength];
        int dex = attrs.Base[CharacterAttributes.StatDexterity] + attrs.Add[CharacterAttributes.StatDexterity];
        int vit = attrs.Base[CharacterAttributes.StatVitality] + attrs.Add[CharacterAttributes.StatVitality];
        int ene = attrs.Base[CharacterAttributes.StatEnergy] + attrs.Add[CharacterAttributes.StatEnergy];
        int lead = attrs.Base[CharacterAttributes.StatLeadership] + attrs.Add[CharacterAttributes.StatLeadership];
        // ★ 记录 +250/+252 = 该件自带的「减少需求 Strength / Dexterity」（原版 u16 读，两支都参与）。
        //   一手判据：sub_140390730:53..57（替代需求支）与 :65..68（常规支）都是
        //   `sum < *(u16*)(a3+110) - *(u16*)(a3+250)` / `… (a3+112) - (a3+252)`。
        //   减免大于需求时差值为负 ⇒ 该轴恒过（原版 int 提升后比较，同款算术，不自修）。
        int reqStr = entry.RequireStrength - record.GetUInt16(RequireReductionStrengthOffset);
        int reqDex = entry.RequireDexterity - record.GetUInt16(RequireReductionDexterityOffset);
        bool masteryAlt = entry.KindA == 15 && HasKindBit(entry.KindA)
            || attrs.Class == 1 && entry.KindA <= 0x37 && HasKindBit(entry.KindA) && entry.Index < 512;
        // ★ 2026-10-30 配对订正：原版分支 1（KindA=15 的 mastery 或 class1 且 Index<512）把
        //   **Str 与 Energy 两条 AND 在一起**（`a2[232]+a2[280] < +110-+250` 且 `a2[244]+a2[292] < +114`），
        //   即「力量**或**敏捷…」之外的**替代需求**（法杖/书类：力量够或能量够即可）；
        //   旧写法误配成 `Str && Dex` ⇒ 会错拒「力量不足但能量足」的角色（比原版严）。
        bool statsFail = masteryAlt
            ? (str < reqStr && ene < entry.RequireEnergy) || dex < reqDex
                || vit < entry.RequireVitality || lead < entry.RequireLeadership
            : str < reqStr || dex < reqDex || vit < entry.RequireVitality
                || ene < entry.RequireEnergy || lead < entry.RequireLeadership;
        if (statsFail)
        {
            reason = $"五维不足（Str {str}/{reqStr} · Dex {dex}/{reqDex} · Vit {vit}/{entry.RequireVitality} · " +
                     $"Ene {ene}/{entry.RequireEnergy} · Ldr {lead}/{entry.RequireLeadership} · " +
                     $"减免 +250/+252 = {record.GetUInt16(RequireReductionStrengthOffset)}" +
                     $"/{record.GetUInt16(RequireReductionDexterityOffset)}" +
                     (masteryAlt ? " · 替代需求支（Str∧Ene）" : string.Empty) + "）";
            return false;
        }

        if (attrs.Class >= 16)
        {
            reason = $"职业号 {attrs.Class} ≥ 16";
            return false;
        }

        int classFlag = entry.ClassFlags is { Length: >= 16 } flags ? flags[attrs.Class] : 0;
        if (classFlag == 0 || attrs.ChangeUp + 1 < classFlag)
        {
            reason = $"职业列禁止（Class {attrs.Class} 列 {classFlag} · ChangeUp {attrs.ChangeUp}）";
            return false;
        }

        if (itemSlot != targetSlot)
        {
            if (targetSlot <= 1)
            {
                if (itemSlot > 1)
                {
                    reason = $"Slot {itemSlot} 不能进槽 {targetSlot}";
                    return false;
                }
            }
            else if (targetSlot is 10 or 11)
            {
                if (itemSlot is not (10 or 11))
                {
                    reason = $"Slot {itemSlot} 不能进翼槽 {targetSlot}";
                    return false;
                }
            }
            else
            {
                reason = $"Slot {itemSlot} 与目标槽 {targetSlot} 不匹配";
                return false;
            }
        }

        if (targetSlot == 1
            && (attrs.Class > 0x0D || ((ShieldClassMask >> attrs.Class) & 1) == 0)
            && (attrs.Class != 5 || (uint)(itemIndex - 2560) > 0x200))
        {
            reason = $"盾槽职业门（Class {attrs.Class}）";
            return false;
        }

        if (targetSlot == 0)
        {
            ItemSlot other = inventory[1];
            if (other.ItemIndex <= ItemTable.ItemIndexMax)
            {
                if (entry.TwoHand != 0 && other.ItemIndex != TwoHandOtherA)
                {
                    reason = $"双手武器与盾 {other.ItemIndex} 冲突";
                    return false;
                }

                if (other.GetByte(12) != 0 && itemIndex != TwoHandOtherB)
                {
                    reason = $"另一手双手标记冲突（需 {TwoHandOtherB}）";
                    return false;
                }
            }
        }
        else if (targetSlot == 1)
        {
            ItemSlot other = inventory[0];
            if (other.ItemIndex <= ItemTable.ItemIndexMax)
            {
                if (entry.TwoHand != 0 && other.ItemIndex != TwoHandOtherB)
                {
                    reason = $"盾与双手武器 {other.ItemIndex} 冲突";
                    return false;
                }

                if (other.GetByte(12) != 0 && itemIndex != TwoHandOtherA)
                {
                    reason = $"另一手双手标记冲突（需 {TwoHandOtherA}）";
                    return false;
                }
            }
        }

        int map = attrs.MapNumber;
        if (map == 7)
        {
            if (itemIndex is 6658 or 6659)
            {
                reason = $"地图 7 禁用 {itemIndex}";
                return false;
            }
        }
        else if (map <= 0x35 && ((EquipMapMask >> map) & 1) != 0 || map == 97)
        {
            int rel = itemIndex - 6666;
            if ((uint)rel <= 0x3A && ((WingItemMask >> rel) & 1) != 0)
            {
                reason = $"地图 {map} 禁用翼/武器 {itemIndex}";
                return false;
            }

            if (itemIndex is 6732 or 6778 or 6924 or 6609 or 6610)
            {
                reason = $"地图 {map} 禁用 {itemIndex}";
                return false;
            }
        }

        if (itemIndex != 6666)
        {
            if (itemIndex == 6676)
            {
                if (entry.Level != 0)
                {
                    return true;
                }
            }
            else if ((uint)(itemIndex - 6694) > 4)
            {
                if ((uint)(itemIndex - 6724) > 0x36
                    || ((WingPairMask >> (itemIndex - 6724)) & 1) == 0)
                {
                    return true;
                }
            }

            int otherSlot = targetSlot ^ 1;
            if ((uint)otherSlot < inventory.Length)
            {
                ItemSlot other = inventory[otherSlot];
                if (other.ItemIndex <= ItemTable.ItemIndexMax
                    && other.ItemIndex == itemIndex
                    && (itemIndex != 6676 || other.Level == entry.Level))
                {
                    reason = $"另一手同码 {itemIndex}";
                    return false;
                }
            }
        }

        return true;
    }

    private static bool HasKindBit(int kind) =>
        kind is >= 0 and < 64 && ((MasteryKindMask >> kind) & 1) != 0;

    /// <summary>
    /// 可堆叠移动类（<c>sub_140379FA0</c>）：<c>KindA∈{46,47} ∨ (ItemGroup&amp;0xFF)==20</c>；
    /// 表未装载 ⇒ 两支皆假（原版 else 分支 v2=n20=0）。
    /// </summary>
    internal static bool IsStackMoveType(ItemTable table, ushort itemIndex)
    {
        ItemEntry? entry = table.Find(itemIndex);
        if (entry is not { } found || found.Index > ItemTable.ItemIndexMax)
        {
            return false;
        }

        return found.KindA is 46 or 47 || (found.ItemGroup & 0xFF) == 20;
    }

    /// <summary>表 <c>ItemGroup</c> 低字节判（22 类封印门用；表未装载 ⇒ false）。</summary>
    internal static bool IsItemGroupLowByte(ItemTable table, ushort itemIndex, int lowByte)
    {
        ItemEntry? entry = table.Find(itemIndex);
        return entry is { } found
            && found.Index <= ItemTable.ItemIndexMax
            && (found.ItemGroup & 0xFF) == lowByte;
    }

    /// <summary>
    /// 堆叠合并（<c>sub_140392170</c>，120 行）—— 同码同级且目标未满 ⇒ 耐久（=数量）转移。
    /// 返回 <c>true</c> = 合并已发生（调用方按源槽是否清空定成败）；<c>false</c> = 不可合并，走真实移动。
    ///
    /// <para>⚠★ 下面的「恰好装满」支是**可达的常规路径，不是边角**（2026-11-02 R181 实测）：
    /// 原版在该支还要问 <c>sub_1403A1640</c>（<c>ItemStack.xml</c> 换码表），命中就清记录 + 5B 帧 +
    /// <c>sub_14034CF90</c> 造出<b>换码后的新件</b>。权威包 32 行全部 <c>ItemOverlap &gt; 0</c>、
    /// 其中 <b>21 行有 <c>CreateItemIndex</c></b>（含 Mithril Fragment / Symbol of Kundun / Elemental Powder /
    /// Energy Drink / 9 件 Bound Talisman 碎片）。R192 已按该链落地：换码命中即走
    /// <paramref name="requestCreate"/>（235 背包直投）；只有无换码行或取号未受理才退回
    /// 「保留满堆 + 8B 数量帧」。</para>
    /// </summary>
    private static bool TryMergeStack(
        ClientSession session,
        ItemSlot[] inventory,
        ushort sourceSlot,
        ushort targetSlot,
        ItemTable table,
        Action<byte[]> send,
        Action<string>? info,
        Func<ItemSerialProtocol.Drop, bool>? requestCreate)
    {
        ItemSlot source = inventory[sourceSlot];
        ItemSlot target = inventory[targetSlot];

        // 前置：两槽主码有效且相同、等级（+8）相同。
        ushort index = source.ItemIndex;
        if (index > ItemTable.ItemIndexMax
            || target.ItemIndex != index
            || target.ItemIndex > ItemTable.ItemIndexMax
            || source.Level != target.Level)
        {
            return false;
        }

        // 6288..6292 特例（≠6293）：还要求 +260 相同。
        if (((index - 6288) & 0xFFFA) == 0 && index != 6293
            && source.GetByte(260) != target.GetByte(260))
        {
            return false;
        }

        // 容量列（表 +512 ItemOverlap；原版 qword[68n+65] 的 LODWORD）。
        ItemEntry? entry = table.Find(index);
        if (entry is not { } found || found.Index > ItemTable.ItemIndexMax || found.ItemOverlap <= 0)
        {
            return false;
        }

        float max = found.ItemOverlap;
        float targetCount = target.Durability;
        if (targetCount >= max)
        {
            return false;
        }

        // 序列号门：源 Serial 非 0 且与目标相同 ⇒ 不合并（原版同款）。
        uint sourceSerial = source.Serial;
        if (sourceSerial != 0 && target.Serial == sourceSerial)
        {
            return false;
        }

        // 转移量 = min((int)(容量-目标), (int)源)（原版 v19 钳制语义）。
        float room = max - targetCount;
        float sourceCount = source.Durability;
        int transfer = (int)room;
        if (transfer > (int)sourceCount)
        {
            transfer = (int)sourceCount;
        }

        source.Durability = sourceCount - transfer;
        float merged = transfer + targetCount;
        target.Durability = merged;

        if (merged != max)
        {
            // 未满：8B 数量帧（C1 08 2A ⟨目标槽⟩ ⟨新数量⟩）—— 原版主路。
            send(ItemFamilyProtocol.BuildUseConsumePartial((byte)targetSlot, (byte)(int)merged));
        }
        else
        {
            // 恰好装满：原版 sub_140392170 先查 ItemStack.xml（sub_1403A1640），命中 ⇒
            // 清目标（sub_140391CB0）+ 5B `C1 05 28 槽 01` + 生成换码新件（235 背包直投）。
            bool transformed = false;
            if (requestCreate is not null
                && ItemStackTable.Current.TryGet(index, source.Level, out ItemStackTable.Row row)
                && row.CreateItemIndex != -1
                && (uint)row.CreateItemIndex <= ItemRecordDecoder.ItemIndexMax)
            {
                int durability = ItemDurability.ComputeCap(
                    table, row.CreateItemIndex, source.Level, 0, 0, default, null);
                var create = new ItemSerialProtocol.Drop(
                    row.CreateItemIndex, source.Level, 0, 0, 0, 0,
                    ItemSerialProtocol.InventoryDestination, 0, 0, session.Id, 6,
                    Durability: durability & 0xFF, SpecialOption: source.GetByte(260));
                // 先提交取号（原版是本地队列，不会失败；本仓 DS 断线时退化为保留满堆）。
                if (requestCreate(create))
                {
                    session.Grid.ReleaseByRecord(targetSlot, target, table);
                    target.ClearInPlace();
                    send(ItemFamilyProtocol.BuildUseSuccess((byte)targetSlot));
                    transformed = true;
                    info?.Invoke(
                        $"[ItemMove] session {session.Id}: {sourceSlot}+{targetSlot} 合并至满堆 {merged} ⇒ " +
                        $"清目标并换取 item={row.CreateItemIndex} level={source.Level} " +
                        $"durability={durability} special=0x{source.GetByte(260):X2}");
                }
            }

            if (!transformed)
            {
                send(ItemFamilyProtocol.BuildUseConsumePartial((byte)targetSlot, (byte)(int)merged));
                info?.Invoke(
                    $"[ItemMove] session {session.Id}: {sourceSlot}+{targetSlot} 合并至满堆 {merged}" +
                    "（无换码行或取号未受理 ⇒ 保留满堆并回数量帧，原版同形）");
            }
        }

        // 源余量 < 1.0f（dword_14083F860）⇒ 清源记录 + 释放源格 + 5B 消耗帧 ⇒ *a5=0（成功）。
        if (MergeSourceClearThreshold > source.Durability)
        {
            session.Grid.ReleaseByRecord(sourceSlot, source, table);
            source.ClearInPlace();
            send(ItemFamilyProtocol.BuildUseSuccess((byte)sourceSlot));
        }

        return true;
    }
}
