namespace MuServer.GameServer;

/// <summary>
/// 装备<b>自然衰减</b>（耐久随时间扣减）—— 原码链路：
/// <c>gObjSecondProc</c>（<c>sub_1404AF910</c>，每对象每 1 s）→ 磨损派发器
/// <c>sub_1404011B0</c>（<c>obj+112 TimeCount</c> 整十分频，<b>每 10 s 一拍</b>）→
/// 四条腿 <c>sub_14037EDE0 / EAB0 / EBC0 / ECD0</c>（按装备槽号分派）→
/// 扣耐久后 <c>sub_14037EF00</c>（耐久分档系数 <c>+220</c> 重算 + 命中变化才重算整槽）→
/// 派发器发 <c>C1 08 2A ⟨槽⟩ ⟨(u8)耐久⟩</c>（与修理内层落账帧同一编码
/// <see cref="ItemFamilyProtocol.BuildRepairApply"/>）。
///
/// <para><b>派发器两环的门不同，勿合并</b>：第一环（槽 2..9）门 =
/// <c>主码 ≤ 0x2BFF ∧ (u8)槽+230 == 0</c>；第二环（槽 10..11）门 =
/// <c>主码 ≤ 0x2BFF ∧ 槽+230 != 1</c> ⇒ <c>+230 = 2</c> 的件只走第二环。
/// 两条腿内部又各自再查一次 <c>+230 != 0</c>（EAB0/EBC0/ECD0 有、EDE0 无）。</para>
///
/// <para><b>两套相反的清单门</b>（<c>i_34</c> = <see cref="LuckyItemTable"/>）：
/// 2..6 号腿要求<b>命中</b>（上限取 <c>node+44</c> = LuckySystem.xml 的 <c>Decay</c>）；
/// 7 / 9 / 10..11 号腿要求<b>未命中</b>（上限取对象列，见下）。
/// 8 号槽原码是 <c>break</c>（<b>故意不磨损</b>）⇒ 本仓同样不给它腿。</para>
///
/// <para><b>扣减量恒 1.0f</b>（<c>dword_14083F860</c>）—— 由 <c>sub_14037EF00</c> 的分档常量
/// <b>反推钉死</b>：同支写入字面量 <c>1065353216</c>（=1.0f）而比较对象是该全局 ⇒ 全局恒等于字面量；
/// 旁证 = 同函数另三支字面量 <c>1061997773/1060320051/1058642330</c>（=0.8/0.7/0.6f）
/// 对应 <c>qword_14083F8A8/8A0/898</c>，与本仓 <see cref="ItemDurability.Coefficient"/>
/// 的 0/0.5/0.6/0.7/0.8/1.0 六档逐档吻合。</para>
///
/// <para><b>7 / 9 / 10..11 号腿的上限算式</b>（<c>sub_14037EAB0/EBC0/ECD0</c> 三处同形）：
/// <c>cap = obj列 × (564 × 配置倍率 / 100) / 100</c>，对象列 =
/// <c>+3308</c>（<c>WingDurabilityRate</c>）/ <c>+3316</c>（<c>PendantDurabilityRate</c>）/
/// <c>+3320</c>（<c>RingDurabilityRate</c>），初值 100 由对象清初始化块 <c>sub_1404A79C0</c> 落
/// （见 <see cref="GameObjectProperties.DurabilityRateDefault"/>），重算 pass 只做 <c>+=</c>；
/// 配置倍率 = <c>Common.dat [GameServerInfo]</c> 同名三键（装载器 <c>sub_14044FB10</c>，
/// 见 <see cref="GameServerConfig.WingDurabilityRate"/>）。比较按 <c>(int)counter ≤ (int)cap</c>
/// 原样的<b>有符号</b>语义（<see cref="WearCap"/>）。</para>
///
/// <para><b>步长来源分三族</b>：2..6 号恒 10；7 / 9 号 = <c>(脚下地格 &amp; 1) ^ 1</c>
/// （<c>sub_1402A52E0</c> 取 CMapClass 后读 <c>tile[x + width*y]</c>，越界取 4 ⇒ 与 1 无交 ⇒ 步长 1；
/// 本仓由调用方按 <see cref="MapCollisionTables.IsSafeZone"/> 传入 <c>onSafeTile</c>）；
/// 10..11 号 = 逐物品查 <see cref="RingDurabilityDecreaseTable"/>
/// （已登记 ⇒ <c>DecDur</c>，且 <c>CheckSafeZone ∧ 安全区 ⇒ 0；未登记 ⇒
/// 6924 / 0x19D1..0x1A7A 一族的硬编码步长，见 <see cref="RingWearStep"/>）。</para>
///
/// <para><b>未复刻的副作用</b>：分档变化时原码另调 <c>sub_1404018B0(&amp;off_144340B10, userIdx)</c>
/// （单例方法，与 <c>+228</c> 的写/清同源，语义未取证）⇒ 本仓只记 <see cref="TierChanged"/> 计数、
/// 不追发额外刷新帧。10..11 号腿成功支还调 <c>sub_140469800</c>（按戒指主码映射一个 372..477 的
/// 效果/槽号）+ <c>sub_1404AA840</c>（按 obj+128 型别走五条刷新支）+ 地图 57/58 的一条
/// <c>C3 13 …</c> 帧 ⇒ 三者语义未取证，随该腿一起未实装（如实登记，不做近似）。</para>
///
/// <para><b>节拍差异</b>：本仓没有独立秒拍线程，磨损拍复用 <c>GroundTick</c> 的 1 s 拍
/// （与宿主 <c>DispatchTimerThreadHook</c> 同一处置口径）。</para>
/// </summary>
internal static class ItemWearFlow
{
    /// <summary>每次磨损事件扣的耐久量 —— 原码 <c>dword_14083F860</c>（=1.0f，推导见类型注释）。</summary>
    internal const float DurabilityStep = 1.0f;

    /// <summary>2..6 号腿的计数步长 —— 原码派发器实参 <c>sub_14037EDE0(slot, userIdx, 10)</c>。</summary>
    internal const ushort ArmorWearStep = 10;

    /// <summary>磨损计数所在槽偏移 —— 312B 档原记「待定」，R141 定名为<b>磨损计数器</b>（u16）。</summary>
    internal const int WearCounterOffset = 44;

    /// <summary>派发器第一环的槽区间（2..9，含 8 号空腿）；第二环 = <see cref="RingSlotFirst"/>..<see cref="RingSlotLast"/>。</summary>
    internal const int ArmorSlotFirst = 2;
    internal const int ArmorSlotLast = 6;

    /// <summary>7 号槽（翅膀）腿 —— <c>sub_14037EAB0</c>，上限列 <c>obj+3308</c>。</summary>
    internal const int WingSlot = 7;

    /// <summary>8 号槽：原码 <c>break</c>，无腿。</summary>
    internal const int NoLegSlot = 8;

    /// <summary>9 号槽（吊坠）腿 —— <c>sub_14037EBC0</c>，上限列 <c>obj+3316</c>。</summary>
    internal const int PendantSlot = 9;

    /// <summary>10..11 号槽（双戒指）腿 —— <c>sub_14037ECD0</c>，上限列 <c>obj+3320</c>。</summary>
    internal const int RingSlotFirst = 10;
    internal const int RingSlotLast = 11;

    /// <summary>分频：整十拍才跑（<c>sub_1404011B0</c> 的 <c>v2 == 10 * (v2 / 10)</c>）。</summary>
    internal const int WearTickDivider = 10;

    /// <summary>上限算式的原码常数 564（三条腿字面量同一值）。</summary>
    internal const int WearCapBase = 564;

    /// <summary>配置倍率三键（原生 <c>dword_1444D469C / 46A4 / 46A8</c>），由宿主按 <c>Common.dat</c> 写入。</summary>
    internal static int WingPercent;
    internal static int PendantPercent;
    internal static int RingPercent;

    internal static int TickCalls;
    internal static int WearApplied;
    internal static int TierChanged;

    /// <summary>宿主构造时把三键配置灌进本流（原生 = 进程级全局，本仓同为静态）。</summary>
    internal static void InstallRates(GameServerConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        WingPercent = config.WingDurabilityRate;
        PendantPercent = config.PendantDurabilityRate;
        RingPercent = config.RingDurabilityRate;
    }

    /// <summary>
    /// 一拍：把 <c>obj+112 TimeCount</c> 递增一次，整十时跑派发器两环。
    /// 返回值 = 需要发 <c>0x2A</c> 落账帧的槽号（<b>无变化时返回 null，不分配</b>）。
    /// </summary>
    /// <param name="entity">玩家对象（<c>TimeCount</c> 与三条上限列的唯一存储位，与原码同址）。</param>
    /// <param name="inventory">会话背包数组（前 12 槽 = 装备区，<see cref="InventoryLedger.EquipmentSlotCount"/>）。</param>
    /// <param name="onSafeTile">脚下地格属性字节的 &amp;1（原码 <c>v10</c>）；越界/无位图 = false。</param>
    internal static byte[]? TickPlayer(GameObject entity, ItemSlot[]? inventory, bool onSafeTile)
    {
        TickCalls++;
        if (inventory is null || inventory.Length <= ArmorSlotLast)
        {
            return null;
        }

        uint counter = GameObjectStorage.TryGetU32(entity, GameObjectProperties.TimeCount, out uint raw)
            ? raw
            : 0u;
        GameObjectStorage.TrySetU32(entity, GameObjectProperties.TimeCount, counter + 1);
        if (counter % WearTickDivider != 0)
        {
            return null;
        }

        ushort terrainStep = TerrainWearStep(onSafeTile);
        List<byte>? worn = null;

        // ---- 第一环：槽 2..9（原码 n2 = 2; … while (n2 < 10)，门 = +230 == 0）----
        for (int slotIndex = ArmorSlotFirst; slotIndex <= PendantSlot && slotIndex < inventory.Length; slotIndex++)
        {
            ItemSlot slot = inventory[slotIndex];
            if (slot.ItemIndex > ItemTable.ItemIndexMax || slot.Flag230 != 0)
            {
                continue;
            }

            bool applied = slotIndex switch
            {
                // 2..6：命中 i_34，上限 = node+44（Decay），步长恒 10。
                <= ArmorSlotLast => ApplyArmorWearStep(slot, ArmorWearStep),
                // 7：未命中 i_34，上限 = obj+3308 × 564 × 配置 /100/100，步长 = 地格位 ^ 1。
                WingSlot => ApplyOuterWearStep(slot, terrainStep,
                    WearCap(ReadRate(entity, GameObjectProperties.WingDurabilityRate), WingPercent)),
                // 9：同 7 号，列 = obj+3316。
                PendantSlot => ApplyOuterWearStep(slot, terrainStep,
                    WearCap(ReadRate(entity, GameObjectProperties.PendantDurabilityRate), PendantPercent)),
                // 8：原码 break。
                _ => false,
            };
            if (applied)
            {
                worn ??= [];
                worn.Add((byte)slotIndex);
            }
        }

        // ---- 第二环：槽 10..11（原码 n10 = 10; … while (n10 < 12)，门 = +230 != 1）----
        for (int slotIndex = RingSlotFirst; slotIndex <= RingSlotLast && slotIndex < inventory.Length; slotIndex++)
        {
            ItemSlot slot = inventory[slotIndex];
            if (slot.ItemIndex > ItemTable.ItemIndexMax || slot.Flag230 == 1)
            {
                continue;
            }

            ushort step = RingWearStep(slot.ItemIndex, onSafeTile, RingDurabilityDecreaseTable.Current);
            if (ApplyOuterWearStep(slot, step,
                    WearCap(ReadRate(entity, GameObjectProperties.RingDurabilityRate), RingPercent)))
            {
                worn ??= [];
                worn.Add((byte)slotIndex);
            }
        }

        return worn?.ToArray();
    }

    /// <summary>
    /// 2..6 号腿本体 —— 原码 <c>sub_14037EDE0(slot, userIdx, step)</c>，逐门对齐：
    /// 耐久 &lt; 1 ⇒ 不扣；<b>不在 <c>i_34</c> 衰减清单 ⇒ 不扣</b>；计数越 <c>node+44</c> 上限
    /// ⇒ 耐久 -1（下限 0）+ 计数归零 + 重算分档。该腿内部<b>不查</b> <c>+230</c>（门只在派发器）。
    /// </summary>
    internal static bool ApplyArmorWearStep(ItemSlot slot, ushort step)
    {
        if (DurabilityStep > slot.Durability)
        {
            return false;
        }

        if (!LuckyItemTable.TryGetWearDecay(slot.ItemIndex, out int decayCap))
        {
            return false;
        }

        return Accumulate(slot, step, decayCap);
    }

    /// <summary>
    /// 7 / 9 / 10..11 号腿本体（<c>sub_14037EAB0 / EBC0 / ECD0</c> 三处同形）：
    /// 耐久 &lt; 1 ⇒ 不扣；<b>命中 <c>i_34</c> ⇒ 不扣</b>（与护甲腿相反）；
    /// <c>+230</c> 非 0 ⇒ 不扣；计数越<b>对象列上限</b> ⇒ 耐久 -1 + 计数归零 + 重算分档。
    /// </summary>
    internal static bool ApplyOuterWearStep(ItemSlot slot, ushort step, int cap)
    {
        if (DurabilityStep > slot.Durability)
        {
            return false;
        }

        if (LuckyItemTable.IsLuckyItem(slot.ItemIndex))
        {
            return false;
        }

        if (slot.Flag230 != 0)
        {
            return false;
        }

        return Accumulate(slot, step, cap);
    }

    /// <summary>
    /// 三条腿共用的计数/扣减段：<c>(u16)槽+44 += step</c> ⇒ 按<b>有符号</b>比较
    /// <c>counter ≤ cap</c> 则只累计；越限 ⇒ 耐久 -1.0f（下限 0）、计数归零、分档变化则重算整槽。
    /// </summary>
    private static bool Accumulate(ItemSlot slot, ushort step, int cap)
    {
        ushort counter = (ushort)(slot.GetUInt16(WearCounterOffset) + step);
        slot.SetUInt16(WearCounterOffset, counter);
        if (counter <= cap)
        {
            return false;
        }

        float remaining = slot.Durability - DurabilityStep;
        slot.Durability = remaining < 0f ? 0f : remaining;
        slot.SetUInt16(WearCounterOffset, 0);
        WearApplied++;

        if (UpdateDurabilityTier(slot))
        {
            TierChanged++;
        }

        return true;
    }

    /// <summary>
    /// 磨损上限 —— 原码 <c>(unsigned)(*(_DWORD*)(obj+列) * (564 * 配置 / 100)) / 100</c>，
    /// 中间量按 <b>unsigned</b> 溢出、比较时再按 <b>signed</b> 解读（派发器 <c>(int)v12 ≤ (int)v13</c>）
    /// ⇒ 返回 <c>(int)</c> 的位模式回读值，不钳正。
    /// </summary>
    internal static int WearCap(int objectDurabilityRate, int configPercent)
    {
        uint scale = unchecked(564u * (uint)configPercent / 100u);
        return unchecked((int)((uint)objectDurabilityRate * scale / 100u));
    }

    /// <summary>
    /// 10..11 号腿的步长选择 —— 原码派发器 <c>n10</c> 环的完整判据（表内 = <c>unk_14A07C0E0</c>
    /// 的 9 字节记录，装载器 <c>sub_1404378B0</c>，哨兵 <c>Index = -1</c>）：
    /// <list type="bullet">
    /// <item><b>已登记</b>（原码 <c>dword0 ≤ 0x2BFF</c>）⇒ <c>CheckSafeZone == 1 ∧ 安全区 ⇒ 0</c>，
    /// 否则 = <c>DecDur</c>；</item>
    /// <item><b>未登记</b>（哨兵 -1）⇒ 主码 &gt; 6924 = 地格位 ^ 1；== 6924 = 113；
    /// <c>0x19D1/0x19D2/0x1A0A/0x1A27/0x1A28/0x1A29/0x1A44/0x1A4C/0x1A7A</c> = 113；
    /// <c>0x1A14</c> = 安全区 ? 0 : 70；<c>0x1A26</c> = 安全区 ? 0 : 63；<c>0x1A2A</c> = 0；
    /// 其余 = 地格位 ^ 1。</item>
    /// </list>
    /// ⚠ 未登记支的地格步长与 7/9 号腿<b>同式</b>（原码两处都是 <c>v10 ^ 1</c>，
    /// <c>v10</c> = 地格 &amp; 1）⇒ 安全区不出步长、非安全区每次 +1。
    /// </summary>
    internal static ushort RingWearStep(int itemIndex, bool onSafeTile, RingDurabilityDecreaseTable table)
    {
        ushort terrainStep = TerrainWearStep(onSafeTile);
        if (table.TryGet(itemIndex, out int decDur, out bool checkSafeZone))
        {
            return checkSafeZone && onSafeTile ? (ushort)0 : unchecked((ushort)decDur);
        }

        if (itemIndex > 6924)
        {
            return terrainStep;
        }

        if (itemIndex == 6924)
        {
            return 113;
        }

        return itemIndex switch
        {
            0x19D1 or 0x19D2 or 0x1A0A or 0x1A27 or 0x1A28 or 0x1A29 or 0x1A44 or 0x1A4C or 0x1A7A => 113,
            0x1A14 => onSafeTile ? (ushort)0 : (ushort)70,
            0x1A26 => onSafeTile ? (ushort)0 : (ushort)63,
            0x1A2A => 0,
            _ => terrainStep,
        };
    }

    private static int ReadRate(GameObject entity, int offset)
        => GameObjectStorage.TryGetI32(entity, offset, out int rate) ? rate : 0;

    /// <summary>7 / 9 / 10..11 号腿的地格步长（原码派发器 <c>v10 ^ 1</c>：安全区 ⇒ 0，非安全区 ⇒ 1）。</summary>
    internal static ushort TerrainWearStep(bool onSafeTile) => onSafeTile ? (ushort)0 : (ushort)1;

    /// <summary>
    /// 耐久分档系数（槽 <c>+220</c>）重算 —— 原码 <c>sub_14037EF00</c>：
    /// 档位<b>没变 ⇒ 什么都不做、返回 0</b>；变了 ⇒ 写新档并<b>整槽重算</b>
    /// （原码 <c>sub_14037A450</c>，本仓 <see cref="ItemDurability.ApplySlotDerivation"/>）并返回 1。
    /// 分档门限 = 耐久上限（<c>+40</c>）的 0.2/0.3/0.4/0.5 四刀 ⇒ 六档
    /// 0 / 0.5 / 0.6 / 0.7 / 0.8 / 1.0，与 <see cref="ItemDurability.Coefficient"/> 同一张表。
    /// </summary>
    internal static bool UpdateDurabilityTier(ItemSlot slot)
    {
        float cap = slot.GetSingle(40);
        float next = ItemDurability.Coefficient(slot.Durability, cap);
        if (next == slot.GetSingle(220))
        {
            return false;
        }

        slot.SetSingle(220, next);
        ItemDurability.ApplySlotDerivation(slot, ItemTable.Current);
        return true;
    }
}
