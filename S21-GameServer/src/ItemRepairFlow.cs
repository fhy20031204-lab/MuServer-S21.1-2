using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★★ 0x34 修理链路实装（2026-09-28 第一百二十五轮，**有行为码**）——
/// 复刻原版三函数：<c>sub_14039B930</c>（CG 外层：域门 + 修理全部循环）、
/// <c>sub_140393F00</c>（门链 12 条 + 成功路径：扣钱 → Convert → 耐久恢复满 → 重算 → 8B 回帧）、
/// <c>sub_14038FB10</c>（计价公式）。
///
/// <para><b>取证</b>：<c>docs/物品修理_0x34计价取证_2026-09-27.md</c> §一~§十
/// （121 轮解码 · 122 轮批量取数：四常量 + 三表归一 + +136 结案 ·
/// 123 轮折扣引擎 · 124 轮数据来源 = Item.xml + ItemValue.txt）。</para>
///
/// <para><b>计价公式（sub_14038FB10，§三，四常量 122 轮实测）</b>：</para>
/// <code>
/// p = (int)槽+136（基准价，ItemValue 合成）；普通物品 p /= 3；
/// clamp 2e9；按 10/100 档取整；X=√p, r=⁴√p；
/// cost = r·(X·3.0)·(1.0 − cur/mx) + 1.0；
/// cur ≤ 0 ⇒ 特例组 ×2，否则 ×1.4；a3==1 ⇒ ×2.1；按 10/100 档取整返回。
/// </code>
///
/// <para><b>门链取舍（§二 12 条，登记偏差逐条对号）</b>：6 条常量门直接实装；
/// 门③ = <c>命中 i_34 ⇒ 拒</c>（该树唯一插入者 = Lucky 装载器，成员即 <c>LuckySystem.xml</c> 的
/// 143 件自然衰减清单，走 <see cref="LuckyItemTable"/>）+ <c>槽 +230 ⇒ 拒</c>；
/// 表项有效性另立一段（原门⑤ 的 <c>+8 > 0x2BFF</c> 支）按 <see cref="ItemTable"/>.Find 等价；
/// 门⑤⑫（表字段门）用 ItemTable 的 ItemGroup/KindA 列等价；
/// 门⑥ = <c>!HIDWORD(T1[68n+64])</c>：该 qword 视图绝对 <c>+516</c> 换到<b>记录自身视角</b>是
/// <c>+508 = Item.xml Repair 列</c>（装载器 <c>v48[127]</c>；记录基址比 qword 视图基址晚 8 字节，见 §8.1）
/// ⇒ <c>Repair == 0 ⇒ 拒修</c>，★ 2026-10-31 认定并实装（权威包实测 2521 件 =1 / 2180 件 =0）；
/// 门⑧（配置闸）静态三值全关（§8.4）⇒ 按不触发实装；
/// 折扣（<c>sub_1403E9030</c>）无 MUUN ⇒ 恒返 0（§9.6）⇒ 不折扣。
/// 槽 +136 基准价：本实装从 ItemValue/Item.xml **实时合成**（原版是 Convert 链上
/// <c>sub_14037D100</c> 预写进槽 —— 我方装载器尚不写 +136，等价取值不落库，已登记）。</para>
/// </summary>
internal static class ItemRepairFlow
{
    // ---- 计价公式四常量（122 轮 IDA 实测：0x14083F860/870/8D8/908）----
    /// <summary><c>F_860</c> = 基数项 + 损耗因子（<c>(f32)</c>0x3F800000）。</summary>
    public const float F860 = 1.0f;

    /// <summary><c>F_870</c> = 耐久为 0 特例（非特殊物品）系数（0x3FB33333）。</summary>
    public const float F870 = 1.4f;

    /// <summary><c>F_8D8</c> = 修理全部（<c>a3==1</c>）倍率（0x40066666）。</summary>
    public const float F8D8 = 2.1f;

    /// <summary><c>F_908</c> = 价格梯度分母（0x40400000）。</summary>
    public const float F908 = 3.0f;

    /// <summary>计价 clamp 上界（公式 <c>p &gt; 2000000000</c>）。</summary>
    public const int PriceClampMax = 2_000_000_000;

    // ---- 门链常量集合（§二，全部一手）----
    /// <summary>门⑦：<c>n==2055 ∨ n==2063 ∨ 6274≤n≤6279 ⇒ 拒</c>（箭矢类常量集）。</summary>
    public const int Gate7A = 2055;
    public const int Gate7B = 2063;
    public const int Gate7RangeBase = 6274;
    public const int Gate7RangeLen = 6;     // (u16)(n-6274) ≤ 5

    /// <summary>门⑨：<c>n==6676 ∧ 槽+8（等级）≤ 2 ⇒ 拒</c>。</summary>
    public const int Gate9Index = 6676;
    public const int Gate9LevelMax = 2;

    /// <summary>门⑩：<c>6666≤n≤6672</c> 且位图 <c>0x4000001F8000001</c> 的 <c>bit(n-6666)</c> 置位 ⇒ 拒
    /// （bits 0,15..19,30,38 → 码 6666 / 6681..6685 / 6696 / 6704）。</summary>
    public const int Gate10Base = 6666;
    public const ulong Gate10Mask = 0x4000001F8000001UL;

    /// <summary>门⑪：<c>n==6732 ∨ n==6778 ⇒ 拒</c>。</summary>
    public const int Gate11A = 6732;
    public const int Gate11B = 6778;

    /// <summary>门④：<c>n ≥ 0x2C00 ⇒ 拒</c>（与公式域门同一上界）。</summary>
    public const int Gate4IndexMax = 0x2C00;

    /// <summary>门①：<c>lvl &gt; 0xB ∧ (u8)(lvl+20) &gt; 2</c>（对非特例组）。</summary>
    public const int Gate1LevelMin = 0x0B;

    // ---- 特例组（公式 ×2 / 门①豁免共用；一手两组码）----
    /// <summary>组 A = {6660, 10487}；组 B = {6661, 10488..10490, 10496} —— 并集判据。</summary>
    public static bool IsSpecialRepairGroup(int itemIndex) =>
        itemIndex == 6660 || itemIndex == 10487
        || itemIndex == 6661 || (itemIndex >= 10488 && itemIndex <= 10490)
        || itemIndex == 10496;

    /// <summary>门②：<c>n==41 ⇒ 拒</c>。</summary>
    public const int Gate2Index = 41;

    // ---- 原版 dword_1444D42A8 —— ★ 2026-10-30 定名：装载器 sub_14044FB10 的 a1+60856
    //      = [GameServerInfo] IsBattleCoreServer（不是「调试开关」；部署件 = 0）----
    /// <summary>=1 时计价恒返 1（原版 BattleCore 服口径）。由宿主按 <c>IsBattleCoreServer</c> 注入。</summary>
    public static bool BattleCorePriceOne { get; set; }

    // ==================================================================
    //  计价公式（sub_14038FB10 逐行）
    // ==================================================================

    /// <summary>普通物品 <c>p /= 3</c> 的豁免组 —— 与特例修理组同一判据（§三）。</summary>
    public static int ComputePrice(
        ItemTable itemTable, ItemValueTable valueTable,
        ItemSlot slot, int repairAllFlag)
    {
        int itemIndex = slot.ItemIndex;
        if (itemIndex > ItemTable.ItemIndexMax)
        {
            return 0;
        }

        float max = slot.GetSingle(40);      // 耐久上限 +40
        float cur = slot.Durability;         // 当前耐久 +36
        if (cur == max)
        {
            return 0;                        // 已满 ⇒ 无需修
        }

        ItemEntry? entry = itemTable.Find((ushort)itemIndex);
        if (entry is not ItemEntry tableEntry || tableEntry.Index <= 0)
        {
            return 0;                        // 表项无效（原版 i_66[136n] ≤ 0x2BFF 门 + 挂链[86] 门）
        }

        if (BattleCorePriceOne)
        {
            return 1;
        }

        // 基准价：原版 = 槽+136（sub_14037D100 预写）；我方装载器不写 +136 ⇒ 实时合成
        // （Item.xml Value 底价 × ItemValue.txt 覆盖；§8.2/§10.1）。
        int price = valueTable.ResolvePrice(itemIndex, slot.Level, slot.GetByte(203), slot.Durability,
            tableEntry.ItemOverlap > 0, tableEntry.Value);
        if (!IsSpecialRepairGroup(itemIndex))
        {
            price /= 3;
        }

        if (price > PriceClampMax)
        {
            price = PriceClampMax;
        }

        if (price >= 100)
        {
            price = 10 * (price / 10);
        }

        if (price >= 1000)
        {
            price = 100 * (price / 100);
        }

        if (price <= 0)
        {
            return 0;
        }

        double x = Math.Sqrt(price);
        double r = Math.Sqrt(x);
        double cost = r * (x * F908) * (F860 - cur / max) + F860;

        if (cur <= 0.0)
        {
            cost = IsSpecialRepairGroup(itemIndex) ? cost + cost : cost * F870;
        }

        if (repairAllFlag == 1)
        {
            cost *= F8D8;
        }

        int q = (int)cost;
        if (q >= 100)
        {
            q = 10 * (q / 10);
            if (q >= 1000)
            {
                return 100 * (q / 100);
            }
        }

        return q;
    }

    // ==================================================================
    //  门链（sub_140393F00 前半，全部 return 0 = 拒修）
    // ==================================================================

    /// <summary>门链 —— 逐条对号 <c>sub_140393F00</c>；通过 = 可进入计价。</summary>
    public static bool PassesGateChain(ItemTable itemTable, ItemSlot slot)
    {
        int itemIndex = slot.ItemIndex;
        byte level = (byte)slot.Level;       // 槽 +8（u16 读低字节语义与原版 (u8) 一致）

        // 门①：非特例组 ∧ lvl>0xB ∧ (u8)(lvl+20)>2 ⇒ 拒
        if (!IsSpecialRepairGroup(itemIndex)
            && (level > Gate1LevelMin && (byte)(level + 20) > 2))
        {
            return false;
        }

        // 门②：n == 41
        if (itemIndex == Gate2Index)
        {
            return false;
        }

        // 门③（★ 2026-10-31 按原码订正方向）：`if (i_1 != i_34 || *(u8*)(a3+230)) return 0;`
        //   = **命中**区间树 ⇒ 拒修，或槽 `+230` 置位 ⇒ 拒修。
        //   该树只有一个插入点 —— Lucky 装载器 `sub_1403AB6A0` 经通用 map 模板 `sub_1403ADE70(&i_34, …)`，
        //   成员 = `LuckySystem.xml` 的 `LuckyListItem/ItemList/Item` 143 件（键 `Category<<9|Index`），
        //   语义是「会自然衰减的件不给 NPC 修」，不是旧文档写的「登记表 ⇒ 未登记拒修」。
        //   旧注释与本文件头把条件读反（原码是 `!=`，不是 `==`），已就地改正。
        if (LuckyItemTable.IsLuckyItem(itemIndex) || slot.Flag230 != 0)
        {
            return false;
        }

        // 表项有效性（原门⑤ 的 `LODWORD(T1[68n+1]) > 0x2BFF` 支，经 LABEL_24 归入「≥0x2C00 ⇒ 拒」）：
        //   等价 = 544B 表的托管版 ItemTable 查得到该码且行已填。
        ItemEntry? entry = itemTable.Find((ushort)itemIndex);
        if (entry is not ItemEntry tableEntry || tableEntry.Index <= 0)
        {
            return false;
        }

        // 门④：n ≥ 0x2C00（原版在计价器域门再查一次；此处等价提前）
        if (itemIndex >= Gate4IndexMax)
        {
            return false;
        }

        // 门⑤⑥（表 dword 视图 [68n+1] 高低半）→ ItemGroup/KindA 等价：
        //   LODWORD > 0x2BFF = 未装载；HIDWORD == 25 = group 25 排除（召唤类 group 20 家族之外）。
        //   ⚠ 等价映射（登记）：原版读 68-qword 视图的 +8/+12 双 dword，语义即
        //   「该行 ItemGroup 越界 ⇒ 未装载」与「ItemGroup == 25 ⇒ 拒」。
        if (tableEntry.ItemGroup == 25)
        {
            return false;
        }

        // 门⑥（★ 2026-10-31 认定并补实装）：原码 `!HIDWORD((&n6784_)[68*n+64]) ⇒ return 0`。
        //   qword 视图的 68n+64 = 绝对 +512，其 HI dword = 绝对 +516；而**记录自身视角**
        //   基址比 qword 视图基址晚 8 字节（§8.1：`i_66 = 0x142C43B88 = n6784_ + 8`）
        //   ⇒ 判据落在记录 **+508 = Item.xml `Repair` 列**（装载器 `sub_14038AB20` 的 `v48[127]`）。
        //   `Repair == 0 ⇒ 拒修`。权威包实测：`Repair=1` 2521 件 / `Repair=0` 2180 件。
        if (tableEntry.Repair == 0)
        {
            return false;
        }

        // 门⑦：常量集合
        if (itemIndex == Gate7A || itemIndex == Gate7B
            || (uint)(itemIndex - Gate7RangeBase) < Gate7RangeLen)
        {
            return false;
        }

        // 门⑧（配置闸）：静态三值全关（byte_140BBA078=0）⇒ 恒不触发，不建模（§8.4）。

        // 门⑨：6676 ∧ 槽+8 ≤ 2
        if (itemIndex == Gate9Index && slot.Level <= Gate9LevelMax)
        {
            return false;
        }

        // 门⑩：位图
        if ((uint)(itemIndex - Gate10Base) <= 0x3A
            && (Gate10Mask & (1UL << (itemIndex - Gate10Base))) != 0)
        {
            return false;
        }

        // 门⑪
        if (itemIndex == Gate11A || itemIndex == Gate11B)
        {
            return false;
        }

        // 门⑫（group 20 ∧ index 79 特例，与 CG 0x24 flag29 同判据）：
        //   原版读 544B 表 +8/+12/+16 = 对象基视角的 ItemGroup/KindA/KindB 三连。
        if (tableEntry.ItemGroup == 20 && tableEntry.KindA == 79)
        {
            return false;
        }

        return true;
    }

    // ==================================================================
    //  外层（sub_14039B930）：单槽 / 修理全部
    // ==================================================================

    /// <summary>单槽修理结果 —— 返 0 = 静默（原版不回帧）；非 0 = 扣后余额，观察者收 (槽, 扣后余额, 耐久字节)。</summary>
    public delegate void RepairObserver(int slotIndex, uint remainingMoney, byte durability);

    /// <summary>
    /// 单槽修理（<c>sub_140393F00</c> 成功路径）：
    /// 门链 → 计价 → 扣钱（<c>sess+216</c>）→ 耐久恢复满（<c>+36 ← +40</c>）→
    /// 装备槽重算（<c>sub_1404018B0</c> 等价，成功路径 §四.6）。
    /// ★ 2026-10-31 订正（D2/D9）：返回值对齐原版尾部 <c>return a2[54]</c> =
    /// **扣款后 Money 低 32 位**（此前误返回本次计价；0 = 无可修/拒绝，**不扣钱不修**）；
    /// <paramref name="applyFrame"/> 收内层 0x2A 落账帧（<c>C1 08 2A 槽 耐久</c>，反汇编
    /// <c>0x14039425C..290</c> 一手：内层成功路径自己发 —— 所以真序是 0x2A 先、外层 0x18 后）。
    /// </summary>
    public static uint RepairSlot(
        GameServerHost host, ClientSession session,
        ItemTable itemTable, ItemValueTable valueTable,
        int slotIndex, int repairFlag, out byte[]? applyFrame)
    {
        applyFrame = null;
        if (session.Inventory is null || slotIndex < 0 || slotIndex >= session.Inventory.Length)
        {
            return 0;
        }

        ItemSlot slot = session.Inventory[slotIndex];
        if (slot.IsEmpty || slot.ItemIndex > ItemTable.ItemIndexMax)
        {
            return 0;
        }

        if (!PassesGateChain(itemTable, slot))
        {
            return 0;
        }

        int cost = ComputePrice(itemTable, valueTable, slot, repairFlag);
        if (cost <= 0)
        {
            return 0;
        }

        long zen = session.Money;
        if (zen < cost)
        {
            return 0;                        // 原版 v21 < v19 ⇒ return 0（不扣不发）
        }

        session.Money = zen - cost >= 1 ? zen - cost : 0;

        // 耐久恢复满：+36 ← +40（§四.5）
        slot.Durability = slot.GetSingle(40);

        // 内层落账帧：C1 08 2A ⟨槽⟩ ⟨(u8)耐久⟩（原版 v26 = (int)槽+36 截断）
        applyFrame = ItemFamilyProtocol.BuildRepairApply(
            (byte)slotIndex, (byte)(int)slot.Durability);

        // 装备槽重算（§四.6：n0xB_1 ≤ 0xB ∨ 236..238 ∧ sub_14037EF00 ⇒ sub_1404018B0；
        // 我方按 CharacterRecalc 等价 —— 装备槽范围 0..11 与特例 236..238 才触发）。
        if (slotIndex <= 0x0B || (slotIndex >= 236 && slotIndex <= 238))
        {
            if (session.Attributes is not null)
            {
                GameObject? go = host.ResolveUserObject(session);
                CharacterRecalc.Recalculate(session.Attributes, session.Inventory, go: go);
            }
        }

        // 原版 return a2[54] = obj+216 低 32 位 = 扣后余额（D2 订正，见方法头注）。
        return (uint)Math.Min(session.Money, uint.MaxValue);
    }

    /// <summary>
    /// 修理全部（<c>[3]==0xFF</c>，<c>sub_14039B930</c> LABEL 循环）：
    /// 按 <c>sess+2000</c> 扩展等级取槽段上界逐槽扫；每槽非 0 计价都发一帧
    /// （<c>sub_14048E280</c> 逐帧、非聚合 —— 一手 for 循环体内 send）；
    /// **循环结束后**再发一次重算通知（原版只在循环外调一次 <c>sub_1404018B0</c>）。
    /// ★ 2026-10-31 订正（D9）：观察者收的是原版 <c>return a2[54]</c> = **扣后余额**（非计价），
    /// 外层仅在该值非 0 时再发 0x18（0x2A 已由内层/观察者先发）。
    /// </summary>
    public static void RepairAll(
        GameServerHost host, ClientSession session,
        ItemTable itemTable, ItemValueTable valueTable,
        int repairFlag, RepairObserver onRepaired)
    {
        int limit = ItemFamilyProtocol.RepairAllSlotLimit(session.InventoryLevel);
        for (int i = 0; i < limit && session.Inventory is not null && i < session.Inventory.Length; i++)
        {
            ItemSlot slot = session.Inventory[i];
            if (slot.IsEmpty || slot.ItemIndex > ItemTable.ItemIndexMax)
            {
                continue;
            }

            if (!PassesGateChain(itemTable, slot))
            {
                continue;
            }

            int cost = ComputePrice(itemTable, valueTable, slot, repairFlag);
            if (cost <= 0)
            {
                continue;
            }

            long zen = session.Money;
            if (zen < cost)
            {
                continue;                    // 原版逐槽判钱，不足即跳过该槽
            }

            session.Money = zen - cost >= 1 ? zen - cost : 0;
            slot.Durability = slot.GetSingle(40);
            onRepaired(i, (uint)Math.Min(session.Money, uint.MaxValue), (byte)(int)slot.Durability);
        }

        if (session.Attributes is not null)
        {
            GameObject? go = host.ResolveUserObject(session);
            CharacterRecalc.Recalculate(session.Attributes, session.Inventory, go: go);
        }
    }
}
