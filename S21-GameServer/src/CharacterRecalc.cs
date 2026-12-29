using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ 装备属性重算引擎 —— 复刻 <c>ObjectManager::CharacterCalcAttribute</c>
/// （<c>sub_1404018B0</c>，日志串 <c>[ObjectManager][CharacterCalcAttribute]</c>）。
///
/// <para><b>取证</b>：<c>.ida-mcp/_gs_calcattr_passes.md</c>（15 pass 清单 + 加成段写者判决）·
/// <c>_gs_equip_type_table.md</c>（装备聚合器）· <c>_gs_insertoption_map.tsv</c>（选项 id→目标）。</para>
///
/// <para><b>三段结构</b>（勿混）：</para>
/// <code>
/// 语义   基础段          镜像 Add*         加成段 Bonus
/// Str    sess+0x0E8      sess+0x118        sess+0x12C
/// 140B [28..35]/[62] = clamp(基础)          ← 单值，无 add（取证档 §五.1）
/// 140B [120..139]    = clamp(基础+加成)     ← 五对 u32
/// 52B  C1 34 55 57   = bonus+base 五对
/// </code>
///
/// <para><b>迭代骨架</b>（每轮）：镜像 ← 装备合计 <c>0x9D4</c> → 清加成 → 15 pass → 复验装备；
/// 非法装备则重跑（≤1000），<b>不是数值收敛</b>。</para>
///
/// <para><b>实装边界（诚实登记）</b>：</para>
/// <list type="bullet">
/// <item>✅ 选项施加器 <c>sub_140458260</c> 的 id 0..4 / 24（五维/全属性 → 镜像+加成对）；
/// id 5..31 直接写目标偏移（见 <see cref="InsertOption"/>）。</item>
/// <item>✅ 380 物品选项施加 <c>sub_1402B7F40</c> —— <see cref="Item380OptionApply"/>：
/// 已登记 380 物品 + <c>a3[9] bit3</c>（槽 <c>+254 = 0x80</c>）⇒ PvP 四值 / MaxLife / AddShield / SD 恢复。</item>
/// <item>✅ Socket 选项施加 <c>sub_14048C760/C260/CAA0</c> —— <see cref="SocketItemOptionApply"/>：
/// 选项码 → <c>SocketItemOption</c> 50×20 值表 + <c>+260</c> bonus + 元素计数 special（<c>a3=1</c> 轮只走 34..37 五维）。</item>
/// <item>✅ 套装属性施加 <c>sub_140457B80</c>（15-pass 里的 <b>#1</b>）—— <see cref="SetItemStatApply"/>：
/// 固定环 12 槽 → 表项 <c>+480</c> 的 <c>col</c> 决定镜像下标（<b>3↔4 是互换的，照抄</b>），
/// 加值是槽 <c>+227</c>（为 0 走 <c>5*((+226&gt;&gt;2)&amp;3)</c> 兜底）；门含
/// <see cref="ItemSetTypeTable"/>（= 反汇编里的 <c>n3_11</c> ≡ <c>qword_1445265D8</c>）与
/// <see cref="ItemDurability.ExclorSetItemPacked"/>（= <c>sub_14048C020</c>）。★ R179 落码。</item>
/// <item>✅ Harmony 选项施加 <c>sub_140249B80</c>（15-pass 里的 <b>#4</b>）—— <see cref="HarmonyStatApply"/>：
/// 固定环 12 槽 → 槽 <c>+276/+278/+280</c> 三个 u16（<c>低 4 位选项号 · bits5+ 档位</c>），
/// 家族由 <c>sub_1402499C0</c> 按 <c>ItemTable</c> 的 <c>KindA/KindB/Slot</c> 判成
/// Weapon/Staff/Armor/Book 四支，<b>加数是档位</b>不是 1；两相位分工与 #6 同形
/// （a3=1 只写镜像五维，a3=0 写其余）。★ R183 落码，反汇编一手（伪码不可用）。</item>
/// <item>✅ 迭代骨架 + 加成清零 + 镜像种子（装备五维合计的<b>部分</b>类型码表）。</item>
/// <item>✅ 52B 重算通知帧 <c>C1 34 55 57</c> + 140B <c>[120..139]</c> 槽 —— ★ **第一百一十三轮已接线**
/// （接在**加点路径**上；此前自第七十七轮起记作「构造器已实装但生产零调用」）。
/// ⚠ 只接了 49 个 caller 中的**加点叶子 1 个** —— 其余（洗点 2 · 升级 3 · 穿卸 · 耐久 9 · 技能树 6 ·
/// Artifact 3 · 修理 2 …）逐叶子仍待接线，且**次数各不相同**（原版按「写入块个数」发）。见代码地图 §四-23。</item>
/// <item>⬜ 装备聚合器**输出无消费者**（★ 2026-09-23 第七十七轮订正：原写「⬜ 装备聚合器 237 case 全表
/// （仅落 629..633 五维子集）」—— 全表**第 71 轮已建**（251 case，非 237；见 <see cref="EquipmentAggregator"/>），
/// 真正仍开的是**结果去哪**：本方法把合计区只搬五维进 <c>attrs.Add[]</c>，而 <c>Add[]</c> 在生产**零读者**、
/// <c>Total()</c> 只算 <c>Base + Bonus</c> ⇒ 515 条写入写后即弃。全文见代码地图 §四-23。）；
/// ★ **2026-11-02 R172 按现码订正 pass 清单**：旧行写「pass#4/5/6/9/11/13/14/15」有两处错 ——
/// #5 <c>sub_1402B7F40</c> 与 #6 <c>sub_14048C760</c> **早已实装**（见 <see cref="Item380OptionApply"/> /
/// <see cref="SocketItemOptionApply"/>），而 #1/#3/#8/#10/#12 五条**从未实装却没被列进来**。
/// 按取证底稿 <c>.ida-mcp/_gs_calcattr_passes.md</c> 的 15-pass 表与 <see cref="Recalculate"/> 现码逐条对，
/// ★ <b>2026-11-02 R179 再订正：#1 已实装</b>（<see cref="SetItemStatApply"/>，接在镜像播种之后、
/// 两个 a3=1 相位之前，与原版调用位次一致）；
/// ★ <b>2026-11-02 R183 再三订正：#4 已实装</b>（<see cref="HarmonyStatApply"/>）；
/// ★ <b>2026-11-02 R193：#10 已实装</b>（<see cref="MasteryItemOptionApply"/> 两相位）；
/// ★ <b>2026-11-02 R194：#11 已实装</b>（<see cref="MasteryGradeOptionApply"/> 两相位，
/// <c>i_35</c> 即 <see cref="ItemGradeOptionTable"/> 的 map <c>qword_144EA4820</c>）。
/// 连同 #3（<see cref="SetItemExtraStatApply"/>）与 #12（<see cref="EarringStatApply"/>）、
/// #15（<see cref="LegendaryItemOptionApply"/>，R195 两相位）、#8/#9（<see cref="PentagramStatApply"/>，
/// 2026-11-05 一手伪码落码，见该类头注），15 pass 现已接 **13** 条：
/// 真实待办剩**两条** ——
/// #13 <c>sub_1401A3A50</c>（门 <c>obj[666]≠0</c>）、#14 <c>sub_140019D90</c>（门 <c>obj[687]≠0</c>）。
/// （★ 2026-11-04 订正：旧文写「10 条 / 剩五条含 #15」是 R195 前的快照，与现码矛盾。）
/// #1/#2/#3/#4/#5/#6/#7/#10/#11/#12/#15 已实装，不要重复排期。⇒ 归 G-43 排。</item>
/// <item>⬜ Lua 公式族（CharacterCalc*）—— 注入点已留，调用方传 <c>LuaInterpreter</c> 时才跑。</item>
/// </list>
/// </summary>
internal static class CharacterRecalc
{
    /// <summary>
    /// ★ 2026-11-03（高/危报告 <c>InventoryLedger.cs:118</c>）：重算时被清位的装备槽累计数
    /// （= 原版 <c>sub_140393900</c> 复验失败 ⇒ <c>+228 = 0</c> 的次数；自检/状态面）。
    /// </summary>
    internal static int RecalcFlagCleared { get; private set; }
    /// <summary>重算通知帧长（原版 <c>sub_1404018B0</c> 尾部 <c>C1 34 55 57</c>）。</summary>
    public const int RecalcNotifyLength = 52;

    /// <summary>通知帧头常量 <c>LODWORD = 0x575534C1</c>（LE：C1 34 55 57）。</summary>
    public const uint RecalcNotifyHeader = 0x575534C1;

    /// <summary>迭代上限（原版 <c>while (++v32 &lt;= 1000)</c>）。</summary>
    public const int MaxIterations = 1000;

    /// <summary>
    /// 大师树 flag=0 第二相位的简单直写 case 表（<c>sub_1403B4F90</c> 一手抽取）：
    /// id → (对象字节偏移, 0=i32 / 1=f32 / 2=u8)。只收「纯加法」case；
    /// 乘算/百分比/条件跳转 case 仍登记未建模。
    /// </summary>
    private static readonly Dictionary<int, (int Offset, byte Kind)> MasterDirectOptions = new()
    {
        { 300, (3304, 0) },
        { 301, (3228, 0) },
        { 302, (376, 0) },
        { 303, (3164, 1) },
        { 304, (1102, 2) },
        { 305, (3320, 0) },
        { 306, (3176, 1) },
        { 307, (3160, 1) },
        { 308, (1101, 2) },
        { 309, (932, 0) },
        { 310, (3168, 1) },
        { 311, (1099, 2) },
        { 312, (3312, 0) },
        { 316, (3328, 1) },
        { 317, (312, 0) },
        { 318, (308, 0) },
        { 319, (304, 0) },
        { 320, (300, 0) },
        { 325, (920, 0) },
        { 334, (360, 0) },
        { 338, (364, 0) },
        { 341, (328, 0) },
        { 347, (3224, 0) },
        { 352, (3216, 0) },
        { 354, (3076, 1) },
        { 361, (852, 0) },
        { 364, (848, 0) },
        { 366, (3084, 1) },
        { 367, (3352, 0) },
        { 368, (3348, 0) },
        { 369, (3092, 1) },
        { 370, (3068, 1) },
        { 371, (3076, 1) },
        { 372, (3356, 0) },
        { 386, (828, 0) },
        { 399, (932, 0) },
        { 401, (3216, 0) },
        { 402, (932, 0) },
        { 405, (824, 0) },
        { 407, (828, 0) },
        { 437, (932, 0) },
        { 440, (932, 0) },
        { 442, (852, 0) },
        { 443, (848, 0) },
        { 457, (828, 0) },
        { 466, (836, 0) },
        { 467, (3216, 0) },
        { 471, (832, 0) },
        { 473, (836, 0) },
        { 478, (828, 0) },
        { 488, (828, 0) },
        { 506, (316, 0) },
        { 528, (932, 0) },
        { 531, (3216, 0) },
        { 532, (932, 0) },
        { 535, (3324, 0) },
        { 578, (3304, 0) },
        { 579, (3228, 0) },
        { 580, (376, 0) },
        { 581, (3164, 1) },
        { 582, (1102, 2) },
        { 583, (3320, 0) },
        { 584, (3176, 1) },
        { 585, (3160, 1) },
        { 586, (1101, 2) },
        { 587, (932, 0) },
        { 588, (3168, 1) },
        { 589, (1099, 2) },
        { 590, (3312, 0) },
        { 594, (3328, 1) },
        { 595, (312, 0) },
        { 596, (308, 0) },
        { 597, (304, 0) },
        { 598, (300, 0) },
        { 599, (920, 0) },
        { 600, (360, 0) },
        { 601, (364, 0) },
        { 602, (328, 0) },
        { 603, (3224, 0) },
        { 607, (852, 0) },
        { 609, (848, 0) },
        { 610, (3084, 1) },
        { 611, (3336, 1) },
        { 612, (3332, 1) },
        { 613, (3092, 1) },
        { 614, (3068, 1) },
        { 615, (3076, 1) },
        { 616, (3356, 0) },
        { 617, (3072, 1) },
        { 623, (3372, 1) },
        { 624, (3364, 1) },
        { 625, (3368, 1) },
        { 626, (3380, 0) },
        { 628, (3384, 1) },
        { 629, (3388, 1) },
        { 630, (3396, 0) },
        { 634, (3368, 1) },
        { 636, (3372, 1) },
        { 637, (3380, 0) },
        { 639, (3384, 1) },
        { 640, (3388, 1) },
        { 641, (3392, 0) },
        { 643, (3372, 1) },
        { 645, (3368, 1) },
        { 646, (3380, 0) },
        { 648, (3384, 1) },
        { 649, (3388, 1) },
        { 650, (3392, 0) },
        { 656, (3380, 0) },
        { 658, (3384, 1) },
        { 659, (3388, 1) },
        { 660, (3392, 0) },
        { 663, (3372, 1) },
        { 664, (3364, 1) },
        { 665, (3368, 1) },
        { 666, (3380, 0) },
        { 668, (3384, 1) },
        { 669, (3388, 1) },
        { 670, (3372, 1) },
        { 672, (3368, 1) },
        { 673, (3380, 0) },
        { 675, (3384, 1) },
        { 676, (3388, 1) },
        { 680, (3380, 0) },
        { 682, (3384, 1) },
        { 683, (3388, 1) },
        { 704, (932, 0) },
        { 707, (932, 0) },
        { 711, (884, 0) },
        { 712, (888, 0) },
        { 713, (3372, 1) },
        { 715, (3368, 1) },
        { 716, (3380, 0) },
        { 718, (3384, 1) },
        { 719, (3388, 1) },
        { 743, (360, 0) },
        { 746, (952, 0) },
        { 756, (3368, 1) },
        { 758, (3372, 1) },
        { 759, (3380, 0) },
        { 761, (3384, 1) },
        { 762, (3388, 1) },
        { 763, (3392, 0) },
        { 790, (3380, 0) },
        { 791, (3364, 1) },
        { 792, (3384, 1) },
        { 793, (3388, 1) },
        { 814, (312, 0) },
        { 815, (308, 0) },
        { 816, (304, 0) },
        { 817, (300, 0) },
        { 839, (3380, 0) },
        { 842, (3380, 0) },
        { 845, (828, 0) },
        { 850, (828, 0) },
        { 888, (3364, 1) },
        { 889, (3380, 0) },
        { 899, (3380, 0) },
        { 902, (828, 0) },
        { 906, (5704, 0) },
        { 907, (828, 0) },
        { 909, (928, 0) },
        { 910, (3068, 1) },
    };

    // ---- 选项 id → 语义（_gs_insertoption_map.tsv · 0..4 与 S13 完全吻合）----
    public const int OptAddStrength = 0;
    public const int OptAddDexterity = 1;
    public const int OptAddEnergy = 2;      // ★ 写 +292（注意与 3 的顺序差）
    public const int OptAddVitality = 3;    // ★ 写 +288
    public const int OptAddLeadership = 4;
    public const int OptAddAllStat = 24;

    /// <summary>
    /// 选项施加器 <c>sub_140458260</c> 的五维子集 + 常用直写 id。
    /// <c>flag=1</c> 只放行 id 0..4 与 24；<c>flag=0</c> 放行其余（两阶段调用，必须保留）。
    /// 五维写入<b>镜像 0x118..</b> 并同步加到 <b>加成 0x12C..</b>（pass#7 对加形态；普通选项只写镜像）。
    /// </summary>
    /// <param name="attrs">属性三段容器。</param>
    /// <param name="id">选项号。</param>
    /// <param name="value">金额。</param>
    /// <param name="phase1">true = 第一阶段（只放行五维/全属性）。</param>
    /// <param name="toMirror">true 时写镜像 Add*；false 时只写加成 Bonus（pass#7 对加）。</param>
    public static void InsertOption(
        CharacterAttributes attrs, int id, int value, bool phase1, bool toMirror = true)
    {
        if (phase1)
        {
            if (id is < OptAddStrength or > OptAddLeadership && id != OptAddAllStat)
            {
                return;
            }
        }
        else if (id is >= OptAddStrength and <= OptAddLeadership or OptAddAllStat)
        {
            return;
        }

        switch (id)
        {
            case OptAddStrength:
                AddStat(attrs, CharacterAttributes.StatStrength, value, toMirror);
                return;
            case OptAddDexterity:
                AddStat(attrs, CharacterAttributes.StatDexterity, value, toMirror);
                return;
            case OptAddEnergy:
                // ★ 顺序铁证：id2=Energy→+292，id3=Vitality→+288（与枚举序不同）
                AddStat(attrs, CharacterAttributes.StatEnergy, value, toMirror);
                return;
            case OptAddVitality:
                AddStat(attrs, CharacterAttributes.StatVitality, value, toMirror);
                return;
            case OptAddLeadership:
                AddStat(attrs, CharacterAttributes.StatLeadership, value, toMirror);
                return;
            case OptAddAllStat:
                for (int i = 0; i < CharacterAttributes.StatCount; i++)
                {
                    AddStat(attrs, i, value, toMirror);
                }

                return;
            default:
                // 其余 id 直写对象偏移（伤害/防御/生命族）—— 挂到 Derived 之外的扩展槽。
                ApplyDirectOffset(attrs, id, value);
                return;
        }
    }

    private static void AddStat(CharacterAttributes attrs, int stat, int value, bool toMirror)
    {
        if (toMirror)
        {
            attrs.Add[stat] += value;
        }

        attrs.Bonus[stat] += value;
    }

    /// <summary>
    /// id 5..31 / 120+ 的直写目标（按 <c>_gs_insertoption_map.tsv</c> 的 <c>bin_writes</c>）。
    /// 本刀只落与帧槽直接相关的几条；其余计入 <see cref="UnmappedOptionCount"/>（不编造）。
    /// </summary>
    private static void ApplyDirectOffset(CharacterAttributes attrs, int id, int value)
    {
        switch (id)
        {
            case 11: // ADD_MAX_LIFE → +360
                attrs.DirectAddLife += value;
                break;
            case 12: // ADD_MAX_MANA → +364
                attrs.DirectAddMana += value;
                break;
            case 13: // ADD_MAX_BP → +328
                attrs.DirectAddMaxBp += value;
                break;
            default:
                attrs.UnmappedOptionCount++;
                break;
        }
    }

    /// <summary>
    /// 聚合器：扫装备槽，把每件的 option 贡献**穿**进合计区（原版 <c>sub_1403537F0</c>）。
    /// ★ 第七十一轮起改由 <see cref="EquipmentAggregator"/> 驱动**全表**（**251** case，
    /// ★ 第七十七轮订正：原写 250，而 <c>SelfTest</c> 断言的是 <c>TableCaseCount == 251</c>），
    /// 本方法只剩「扫槽 + 方向」这一层；五维 = 合计区索引 629..633。
    /// ⚠ 合计区**其余索引（609..700 等）随 <c>totals</c> 这个局部数组一起丢弃**，且 <c>Add[]</c> 生产零读者
    /// ⇒ 见代码地图 §四-23。
    /// </summary>
    /// <param name="inventory">背包（装备槽 0..11 供聚合）。</param>
    /// <param name="totals">合计区（长度须 ≥ <see cref="EquipmentAggregator.TotalsCapacity"/>）。</param>
    /// <param name="go">对象（公式族实参来源；缺 ⇒ 公式计 0）。</param>
    /// <param name="stats">可选计数。</param>
    public static void AggregateEquipment(
        ItemSlot[] inventory,
        int[] totals,
        GameObject? go = null,
        EquipmentAggregator.AggregateStats? stats = null)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(totals);

        foreach (ItemSlot slot in inventory)
        {
            if (slot.IsEmpty || slot.EquipmentOccupiedFlag == 0)
            {
                continue;
            }

            EquipmentAggregator.Apply(slot, totals, equip: true, go, stats);
        }
    }

    /// <summary>
    /// 主入口 —— 一轮重算（原版迭代环对「非法装备」重跑；本实装一轮即返回，
    /// 非法装备复验 <c>sub_140393900</c> 未接 ⇒ 不重试，已登记）。
    /// </summary>
    /// <param name="attrs">三段属性（Base 由 DS 填好；Add/Bonus 由本函数刷新）。</param>
    /// <param name="inventory">背包（装备槽 0..11 供聚合）。</param>
    /// <param name="applyExtra">可选的后续 pass 钩子（套装等）。</param>
    /// <param name="go">可选对象（传入时跑 pass#7 大师树 → Bonus 段）。</param>
    /// <param name="itemTable">
    /// ★ 2026-11-03（高/危报告 <c>InventoryLedger.cs:118</c>）：<b>装备需求复验用的物品表</b>。
    /// 传入 ⇒ 额外做「清位面」（需求不达标 ⇒ <c>+228 = 0</c>，原版 <c>sub_140393900</c>）；
    /// <c>null</c>（缺省）⇒ 只重建不复验 —— <b>刻意不用 <c>ItemTable.Current</c> 这个全局静态</b>：
    /// 台架与多实例场景下它是共享可变量（实测：整轮集成里被前序用例装过表后，
    /// 本用例的重算会按「别人的表」复验并改写槽 +228，导致存档载荷与预期不等）。
    /// 生产调用方传自己那份表（<c>_itemTable</c>），顺序无关。
    /// </param>
    public static void Recalculate(
        CharacterAttributes attrs,
        ItemSlot[]? inventory,
        Action<CharacterAttributes>? applyExtra = null,
        GameObject? go = null,
        ItemTable? itemTable = null)
    {
        ArgumentNullException.ThrowIfNull(attrs);

        // 1) 镜像 ← 装备五维合计（合计区 629..633 → 0x118）
        var totals = new int[EquipmentAggregator.TotalsCapacity];
        if (inventory is not null)
        {
            // ★ 原码 sub_1404018B0 在**所有 pass 之前**先用 sub_140378EF0 复验并重写 +228
            //   （固定 0..11 · 尾槽 236/237/238 · 动态槽 obj+1360/+1361/+1362/+1365），
            //   之后 sub_14039DD30 / sub_14039DED0 的选项扫描才以该旗为门 ⇒ 本仓同一位置重建。
            // ★ 2026-11-03（高/危报告 InventoryLedger.cs:118）：这里同时做**清位面** ——
            //   需求不达标的装备槽把 +228 清 0（原版 sub_140393900 复验失败即清），
            //   判据复用 sub_140390730 的同一道门（PassesTargetSlotGate），不另造规则。
            if (itemTable is null)
            {
                InventoryLedger.RebuildEquipmentOccupiedFlags(inventory, go);
            }
            else
            {
                int clearedFlags = InventoryLedger.VerifyEquipmentOccupiedFlags(
                    inventory, go?.Session, itemTable, go);
                if (clearedFlags > 0)
                {
                    RecalcFlagCleared += clearedFlags;
                }
            }

            AggregateEquipment(inventory, totals, go);
        }

        for (int i = 0; i < CharacterAttributes.StatCount; i++)
        {
            attrs.Add[i] = totals[EquipmentAggregator.FiveStatBase + i];
        }

        // 2) 加成段清零（0x12C..0x13C）
        Array.Clear(attrs.Bonus);

        // 2b) ★ 2026-10-31 补（C1/C2）：直写累加器（sess+360/364/328）每轮清零 ——
        //   它们的唯一写者是本轮 pass 里的 <see cref="ApplyDirectOffset"/>（加法），
        //   原版生命周期 = 「每轮清零累加器」；此前不清 ⇒ 第 5 步的 Derived[...] +=
        //   把上一轮的余量再叠一次（每多跑一轮重算就多加一遍）。
        attrs.DirectAddLife = 0;
        attrs.DirectAddMana = 0;
        attrs.DirectAddMaxBp = 0;
        // ★ 2026-10-31 修 C6/C7/C8/C9：原生在迭代前清零 p[90]/[91]/[82]/[94]
        //   （sub_1404018B0 L473 / L491），每轮再累加。
        attrs.SessInt168 = 0;
        attrs.SessInt16C = 0;
        attrs.SessInt148 = 0;
        attrs.SessInt178 = 0;

        // 2b′) ★ pass#1（R179）：套装属性施加 sub_140457B80 —— 原版 15 pass 里的**第一条**，
        //   扫固定环 12 槽把档位值加进镜像 0x118..（本仓 = attrs.Add[]，与上面第 1 步播种同源）。
        //   门里有一道 ItemSetTypeTable（SetItemType.xml 登记）⇒ 表未装时整支不加，与原版同形。
        if (inventory is not null)
        {
            SetItemStatApply.Apply(attrs, inventory, ItemTable.Current);
            // ★ pass#3 相位 1（R186，sub_140457FA0(a3=1)）：套装追加属性 —— 档位/Full/Legendary 三腿，
            //   相位 1 只放行选项 0..4 与 24（落点全是镜像五维）⇒ 与 #1/#4 同段。原版位次序 = #1 → #2 → #3 → #4。
            SetItemExtraStatApply.ApplyFirstPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#4 相位 1（R183，sub_140249B80(…, 1)）：a6 != 0 那条链只放行选项 1..3
            //   （家族 3 只放行 1），落点全是镜像五维 ⇒ 与 #1 同源同段。原版把它接在 #2/#3
            //   之后，那两条不碰 0x118.. ⇒ 位次差异不可观测，按本仓可读性就近放置。
            HarmonyStatApply.ApplyFirstPhase(attrs, inventory, ItemTable.Current);
            // ★ pass#12 相位 1（R184，sub_140286D30(…, 1)）：耳环绝对槽 237/238 的效果 0..4
            //   走镜像五维（★ 2↔3 互换），效果 ≥ 5 与 #4 一样继续进跳表。
            EarringStatApply.ApplyFirstPhase(attrs, inventory, ItemTable.Current, go);
        }

        // 2c) Socket 选项 a3=1 相位（sub_14048C760 → sub_14048CAA0）：只放行 34..37 五维。
        //     同一轮另有卓越选项 a3=1 相位（sub_14039DD30 → sub_14039DED0）：只放行类型 105。
        if (inventory is not null)
        {
            SocketItemOptionApply.ApplyFirstPhase(attrs, inventory);
            ItemOptionApply.ApplyFirstPhase(attrs, inventory, go);
        }

        // 3) 两阶段 InsertOption：先 flag=1（五维/全属性），再 flag=0（其余）
        applyExtra?.Invoke(attrs);

        // 4) ★ pass#7 大师树（sub_1403B4E40(v3, 1)）—— 加成段唯一 additive 写者
        if (go is not null)
        {
            CalcMasterSkillTreeOption(attrs, go);
        }

        // 4b) ★ pass#10 相位 1（R193，sub_1402A86E0(…,1)）：+259 的 Group 0 行加镜像五维。
        //     原版位次在 #7 之后、#11/#12 之前；本仓第一相位块到此为止。
        if (inventory is not null)
        {
            MasteryItemOptionApply.ApplyFirstPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#11 相位 1（R194，sub_1402469A0(…,1)）：+261 件的选项位置 7..10 → 镜像五维。
            MasteryGradeOptionApply.ApplyFirstPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#15 相位 1（R195，sub_140027AB0(…,1)）：Legendary +259 的 type 3 → 五维。
            LegendaryItemOptionApply.ApplyFirstPhase(attrs, inventory, ItemTable.Current, go);
        }

        // 5) 后处理：派生八项里与选项相关的直写项
        attrs.Derived[CharacterAttributes.DerivedMaxLife] += attrs.DirectAddLife;
        attrs.Derived[CharacterAttributes.DerivedMaxMana] += attrs.DirectAddMana;
        attrs.Derived[CharacterAttributes.DerivedMaxBp] += attrs.DirectAddMaxBp;

        // 5b) ★ 2026-10-31 修 C6/C7/C8/C9：四个派生槽重算 pass
        //   （sub_1404018B0 L2078/L2084/L2088/L2090；p[81]=+0x144, p[82]=+0x148,
        //    p[90]=+0x168, p[91]=+0x16C, p[93]=+0x174, p[94]=+0x178）。
        //   p[90] = p[625] + p[671]*f32[0x100]/100 - p[686]*f32[0x100]/100 - p[698]
        //   p[91] = p[626] + p[672]*f32[0x10C]/100 - p[687]*f32[0x10C]/100
        //   p[82] = p[627] + p[673]*p[81]/100 - p[688]*p[81]/100
        //   p[94] = p[628] + p[674]*p[93]/100 - p[689]*p[93]/100
        int hpBase = (int)attrs.SessFloat100;
        int mpBase = (int)attrs.SessFloat10C;
        attrs.SessInt168 = attrs.SessInt2500
            + (attrs.SessInt2684 * hpBase) / 100
            - (attrs.SessInt2744 * hpBase) / 100
            - attrs.SessInt2792;
        attrs.SessInt16C = attrs.SessInt2504
            + (attrs.SessInt2688 * mpBase) / 100
            - (attrs.SessInt2748 * mpBase) / 100;
        attrs.SessInt148 = attrs.SessInt2508
            + (attrs.SessInt2692 * attrs.SessInt144) / 100
            - (attrs.SessInt2752 * attrs.SessInt144) / 100;
        attrs.SessInt178 = attrs.SessInt2512
            + (attrs.SessInt2696 * attrs.SessInt174) / 100
            - (attrs.SessInt2756 * attrs.SessInt174) / 100;

        // 6) 380 物品选项（原版 sub_1402B7F40：380 登记 + a3[9] bit3）——
        //    PvP 四值 / MaxLife(+360) / AddShield(+376) / SDRecoveryType/Rate。
        if (inventory is not null)
        {
            // 原版 pass 序：卓越选项 a3=0 相位（sub_14039DD30）→ 380 → socket。
            ItemOptionApply.ApplySecondPhase(attrs, inventory, go);
            // ★ pass#3 相位 0（R186，sub_140457FA0(a3=0)）：套装追加属性的其余全部落点（选项 5..23/25..）。
            //   原版位次 = #1 → #2 → #3 → #4 ⇒ 必须在 #4 之前（#4 的公式族读 364，本 pass 的 12/125 会写它），
            //   且必须在 5b 的派生重算之后（328/360/364 每轮被那几行覆写）。
            SetItemExtraStatApply.ApplySecondPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#4 相位 0（R183，sub_140249B80(…, 0)）：选项 ≥ 4 的全部落点。
            //   必须在上面 5b 的派生重算<b>之后</b> —— 它要写的 328/360/364 每轮被那几行覆写，
            //   且它的公式族读的就是重算后的 364/268。原版位次：#2 → #3 → **#4** → #5 → #6。
            HarmonyStatApply.ApplySecondPhase(attrs, inventory, ItemTable.Current, go);
            Item380OptionApply.Apply(attrs, inventory, go);
            // 7) Socket 选项 a3=0 相位（sub_14048C760）：选项值 + +260 bonus + 元素 special。
            SocketItemOptionApply.ApplySecondPhase(attrs, inventory, go);
            // ★ pass#8/#9 相位 0（2026-11-05，sub_1404103E0/sub_140410F30）：五角宝石选项聚合 ——
            //   数据源 = DS 0x23/00 缓存（session.PentagramJewelOptions0，G-43 前置链 11-05 已接）。
            //   原版位次：#7 master → #8 → #9 → #10；相位 1（L502/504）对这两 pass 是空跑 ⇒ 只接相位 0。
            PentagramStatApply.ApplySecondPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#10 相位 0（R193，sub_1402A86E0(…,0)）：+255..257 的公式族与 +259 Group1。
            //   原版位次在 #6 之后、#11/#12 之前；落点全部在派生重算之后。
            MasteryItemOptionApply.ApplySecondPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#11 相位 0（R194，sub_1402469A0(…,0)）：+261 件的选项位置 0..6 → 战斗属性。
            MasteryGradeOptionApply.ApplySecondPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#12 相位 0（R184，sub_140286D30(…, 0)）：耳环效果 ≥ 5 的全部落点，
            //   原版位次在 #6 socket 之后（… #7 master → #8..#11 → **#12** → #13 → #14 → #15），
            //   且必须在派生重算之后（它的 328/360/364 与公式族读的都是重算后的值）。
            EarringStatApply.ApplySecondPhase(attrs, inventory, ItemTable.Current, go);
            // ★ pass#15 相位 0（R195，sub_140027AB0(…,0)）：Legendary +259 的非 type 3 落点。
            //   仅覆盖 +259 分支；相位 0 的 +258 特例支仍登记未移植（见类型注释）。
            LegendaryItemOptionApply.ApplySecondPhase(attrs, inventory, ItemTable.Current, go);
        }
    }

    // ==================== pass#7：CalcMasterSkillTreeOption ====================

    /// <summary>五维对 option id 簇（<c>sub_1403B4F90</c> flag=1 放行集）。</summary>
    private static bool IsFiveStatOption(int id) =>
        (uint)(id - 317) <= 3 || id == 506
        || (uint)(id - 595) <= 3 || (uint)(id - 814) <= 3;

    /// <summary>
    /// 大师技能树选项施加 <c>sub_1403B4F90</c> 的五维对子集（flag=1 相位）。
    /// 镜像 <c>0x118..</c> 与加成 <c>0x12C..</c> **同时 += (int)value</c>。
    /// </summary>
    public static void InsertMasterOption(CharacterAttributes attrs, int id, float value, bool phase1)
    {
        bool fiveStat = IsFiveStatOption(id);
        if (phase1 != fiveStat)
        {
            return;
        }

        int add = (int)value;   // cvttss2si 向零
        switch (id)
        {
            case 320:
            case 598:
            case 817:
                AddStat(attrs, CharacterAttributes.StatStrength, add, toMirror: true);
                return;
            case 319:
            case 597:
            case 816:
                AddStat(attrs, CharacterAttributes.StatDexterity, add, toMirror: true);
                return;
            case 318:
            case 596:
            case 815:
                AddStat(attrs, CharacterAttributes.StatVitality, add, toMirror: true);
                return;
            case 317:
            case 595:
            case 814:
                AddStat(attrs, CharacterAttributes.StatEnergy, add, toMirror: true);
                return;
            case 506:
                AddStat(attrs, CharacterAttributes.StatLeadership, add, toMirror: true);
                return;
        }
    }

    /// <summary>
    /// pass#7 主体 <c>sub_1403B4E40</c>（flag=1）—— 扫 120 槽大师技能，
    /// 经 MatchIndex 记录的职业块取 option id，再查 OptionId 记录的值块得金额。
    /// </summary>
    public static void CalcMasterSkillTreeOption(CharacterAttributes attrs, GameObject go)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(go);

        if (!go.TryGet("Class", out object? classRaw) || classRaw is null)
        {
            return;
        }

        CalcMasterSkillTreeOption(attrs, Convert.ToInt32(classRaw), go.MasterSkillSlots, go);
    }

    /// <summary>pass#7 的槽表入口（自检可不建 GameObject）。</summary>
    public static void CalcMasterSkillTreeOption(
        CharacterAttributes attrs,
        int classIndex,
        ReadOnlySpan<GameObjectMasterSkillSlot> slots,
        GameObject? go = null)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        if (classIndex is < 0 or > 0x0F)
        {
            return;
        }

        for (int i = 0; i < slots.Length; i++)
        {
            GameObjectMasterSkillSlot slot = slots[i];
            if (slot.SkillIndex == GameObjectMasterSkillSlot.Empty
                || slot.MatchIndex == GameObjectMasterSkillSlot.Empty)
            {
                continue;
            }

            // 门1：SkillIndex(+12) 记录 UseType ∈ {3,4}
            if (!TryGetMasterGate(slot.SkillIndex, out _))
            {
                continue;
            }

            // 门2：MatchIndex(+10) 记录 UseType ∈ {3,4}
            if (!TryGetMasterGate(slot.MatchIndex, out GameObjectMasterSkillTable.Definition? matchDef)
                || matchDef is null)
            {
                continue;
            }

            // option id = MatchIndex 记录的职业块.Skill
            if (!matchDef.Classes.TryGetValue(classIndex, out MasterSkillClassBlock classBlock))
            {
                continue;
            }

            int optionId = classBlock.Skill;
            int maxLevel = classBlock.MaxLevel;
            // level 索引 = min(slot.Level(+8), MaxLevel-1)
            int level = slot.Level;
            if (maxLevel > 0 && level >= maxLevel)
            {
                level = maxLevel - 1;
            }

            if (level < 0 || level > GameObjectMasterSkillTable.MaxMasterLevel)
            {
                continue;
            }

            // 金额 = OptionId 记录的 class 值块[level]（sub_1403B39C0 → +32+4*level）
            if (!GameObjectMasterSkillTable.TryGetValue(optionId, classIndex, level, out float value))
            {
                continue;
            }

            // flag=1 相位：只吃五维对
            InsertMasterOption(attrs, optionId, value, phase1: true);
            // flag=0 相位：非五维直写族（简单加法 case 表）
            if (go is not null && !IsFiveStatOption(optionId))
            {
                ApplyMasterOptionToObject(go, optionId, value);
            }
        }
    }

    /// <summary>
    /// 大师树选项直写对象（<c>sub_1403B4F90</c> flag=0 的简单加法支）：
    /// i32/byte 按 <c>+= (int)value</c>，f32 按 <c>+= value</c>。
    /// </summary>
    private static bool ApplyMasterOptionToObject(GameObject go, int optionId, float value)
    {
        if (!MasterDirectOptions.TryGetValue(optionId, out (int Offset, byte Kind) target))
        {
            return false;
        }

        return target.Kind switch
        {
            0 => GameObjectStorage.TryGetI32(go, target.Offset, out int iv)
                 && GameObjectStorage.TrySetI32(go, target.Offset, unchecked(iv + (int)value)),
            1 => GameObjectStorage.TryGetF32(go, target.Offset, out float fv)
                 && GameObjectStorage.TrySetF32(go, target.Offset, fv + value),
            2 => GameObjectStorage.TryGetU8(go, target.Offset, out byte bv)
                 && GameObjectStorage.TrySetU8(go, target.Offset, unchecked((byte)(bv + (int)value))),
            _ => false,
        };
    }

    private static bool TryGetMasterGate(
        int skillIndex, out GameObjectMasterSkillTable.Definition? definition)
    {
        definition = null;
        if (!GameObjectMasterSkillTable.TryGetDefinition(skillIndex, out GameObjectMasterSkillTable.Definition def))
        {
            return false;
        }

        // 原版 3B4E40：table[+340]-3 ≤ 1 ⇒ UseType ∈ {3,4}
        if (def.Type is < 3 or > 4)
        {
            return false;
        }

        definition = def;
        return true;
    }

    /// <summary>
    /// 52B 重算通知帧 <c>C1 34 55 57</c> —— 原版 <c>sub_1404018B0</c>（0x140404d6a..4e8d）尾部发给客户端。
    ///
    /// <para><b>帧布局（一手反汇编与栈帧实测）</b>：</para>
    /// <list type="bullet">
    /// <item><c>[0..3]</c>：头常量 <c>0x575534C1</c>（<c>C1 34 55 57</c> 小端）</item>
    /// <item><c>[4..23]</c>：五维 5 组 u16 对（各 4 字节）：
    ///   <c>[4 + 4*i .. 5 + 4*i]</c> = <c>(ushort)(Base[i] + Bonus[i])</c>（和：0xE8+0x12C 等），
    ///   <c>[6 + 4*i .. 7 + 4*i]</c> = <c>(short)(Add[i] - Bonus[i])</c>（差：0x118-0x12C 等，装备净加成）
    ///   —— <b>此处正是 <c>attrs.Add[]</c> 装备聚合成果在原版中的真实消费点</b>。</item>
    /// <item><c>[24..27]</c>：<c>sub_1402F59F0</c> 返回值（未建模留 0）</item>
    /// <item><c>[28..31]</c>：<c>attrs.LevelUpPoints</c>（剩余加点数，对应 <c>sess+0xBC</c>）</item>
    /// <item><c>[32..51]</c>：五维 5 个 i32 dword：<c>attrs.Total(i) = Base[i] + Bonus[i]</c></item>
    /// </list>
    /// </summary>
    public static byte[] BuildRecalcNotifyFrame(CharacterAttributes attrs)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        var frame = new byte[RecalcNotifyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, RecalcNotifyHeader);

        // [4..23] 五对 (Base + Bonus, Add - Bonus) 各 u16 LE（每维 4 字节）
        for (int i = 0; i < CharacterAttributes.StatCount; i++)
        {
            ushort sum = (ushort)(attrs.Base[i] + attrs.Bonus[i]);
            short diff = (short)(attrs.Add[i] - attrs.Bonus[i]);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4 + (i * 4), 2), sum);
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(6 + (i * 4), 2), diff);
        }

        // [24..27] sub_1402F59F0 返回值（未建模留 0）

        // [28..31] 可用加点数（sess+0xBC）
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(28, 4), attrs.LevelUpPoints);

        // [32..51] 五个 i32 dword: Total(i) = Base[i] + Bonus[i]
        for (int i = 0; i < CharacterAttributes.StatCount; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(32 + (i * 4), 4), attrs.Total(i));
        }

        return frame;
    }

    /// <summary>
    /// 140B <c>[120..139]</c> 五对 base+bonus（u32 × 5）—— 取证档 §五.3。
    /// 与 <c>[28..35]</c> 的「单值 clamp」不同，此处是**两段之和**再写 4 字节。
    /// </summary>
    public static void WriteSelectBonusPairs(Span<byte> frame140, CharacterAttributes attrs)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        for (int i = 0; i < CharacterAttributes.StatCount; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(
                frame140.Slice(120 + (i * 4)), attrs.Total(i));
        }
    }
}
