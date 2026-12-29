namespace MuServer.GameServer;

/// <summary>
/// 重算 <b>pass #4</b> —— Harmony（和谐精炼）选项施加。原版三件套：
/// 驱动 <c>sub_140249B80</c>（12 槽固定环）+ 家族判定 <c>sub_1402499C0</c>
/// + 施加器 <c>sub_140249CA0</c>（四张跳表）。日志串 <c>[HarmonyRefinement][InsertOption]
/// HARMONY_OPTION_TYPE_ARMOR_INCREASE_NONE_3 / _12</c>。
///
/// <para><b>取证口径</b>：本 pass 的伪码是「键在、值非空、但信息不足」那一类
/// （相位 0 的家族 switch 跳进相位 1 的共享标号池，<c>goto</c> 汤），所以全部结论来自
/// <b>反汇编</b> + IDA 对跳表目标的逐格标注。逐地址底稿：
/// <c>S21-GameServer/.ida-runs/r182_harmony.txt</c>（两条函数全文）、
/// <c>r183_harmony_cat.txt</c>（判定函数 + xref + 日志串）、
/// <c>r183_jpt.txt</c>（四张跳表 46 格实落点 + 另四个判定调用者）、
/// <c>r183_args.txt</c>（参数映射的机器码铁证）。</para>
///
/// <para><b>槽里读什么</b>：装备环 12 槽（<c>[obj+0x498] + 312*i</c>，本仓 =
/// <see cref="InventoryLedger.EquipmentSlotCount"/>），门 = 主码 ≤ <c>0x2BFF</c> ·
/// 槽 <c>+228</c> 有效 · 槽 <c>+276/+278/+280</c> 三个 u16 选项字<b>至少一个</b>满足
/// <c>字 != 0xFFFF &amp;&amp; (字 &amp; 0xF) != 0</c> · 家族 ≠ 0。
/// 三字的编码 = <c>低 4 位选项号 (1..13) · bits5+ 档位值</c>
/// （<c>选项 = 字 &amp; 0xF</c>，<c>档位 = 字 &gt;&gt; 5</c>；bit4 原版不读）。</para>
///
/// <para><b>参数映射（本轮机器码定死，别再按 IDA 的 <c>arg_XX</c> 标签猜）</b>：
/// 驱动只往栈上写两格 —— <c>[rsp+20h] = 字&gt;&gt;5</c>、<c>[rsp+28h] = 相位旗</c>；
/// 施加器（无栈帧叶子）读 <c>[rsp+28h]</c>（= 驱动 <c>+20h</c> = <b>档位</b>，加法用量）
/// 与 <c>[rsp+30h]</c>（= 驱动 <c>+28h</c> = <b>相位旗</b>，选链用）。
/// 铁证 = <c>0x140249C60</c> 的 <c>44 88 7C 24 28</c> / <c>0x140249C65</c> 的
/// <c>44 89 44 24 20</c> / <c>0x140249CA0</c> 的 <c>80 7C 24 30 00</c> /
/// <c>0x140249CA5</c> 的 <c>8B 4C 24 28</c>，与反编译器签名
/// <c>(a1, a2=对象, a3=家族, a4=选项, a5=档位, a6=相位)</c> 一致。
/// ⇒ <b>加的是档位值，不是 1</b>；而 <c>a6</c> 才是 <c>sub_1404018B0</c> 两轮传的 1 / 0。</para>
///
/// <para><b>两条链（选链只看相位旗，不看档位）</b>：</para>
/// <list type="bullet">
/// <item><c>a6 != 0</c>（相位 1）⇒ 家族 1/2/4 只放行选项 <b>1,2,3</b>，家族 3 只放行
/// <b>1</b>，其余一律 default。这三支的落点<b>全是镜像五维</b>
/// （<c>+0x118/0x11C/0x124</c> 与_armor_的 <c>+0x120</c>）⇒ 与 <see cref="SocketItemOptionApply"/>
/// 的「a3=1 轮只走五维」同形，故本仓相位 1 写成 <see cref="ApplyFirstPhase"/>。</item>
/// <item><c>a6 == 0</c>（相位 0）⇒ 选项 1/2/3 <b>全部</b>被截进 default（家族 1/2/3/4 都截），
/// 只剩选项 ≥ 4 ⇒ <see cref="ApplySecondPhase"/>。</item>
/// </list>
///
/// <para><b>四张跳表 = 四个家族</b>（跳表身份由 <c>HarmonyRefinementOption.xml</c> 的
/// 四节名逐项对上，见下）。编译器把相同的格合并到同一落点，⇒ 家族 1/2/4 的
/// 选项 1,2,3,4,6,7,8,10 共用同一批落点，<b>只有选项 5 与 11 按家族分叉</b>：</para>
/// <code>
/// 选项  家族1/2/4 落点                     家族3(Armor) 落点
/// 1     +0x118 Str   (280, 仅相位1)         +0x120 Vit  (288, 仅相位1)
/// 2     +0x11C Dex  (284, 仅相位1)          ✗ 不可达：相位 0 无条件截 opt 2/3，相位 1 家族 3 只放行 1
/// 3     +0x124 Ene  (292, 仅相位1)          ✗ 不可达：同上（日志 NONE_3 这一格是死代码）
/// 4     +0x398 AttackSuccessRate (920)      +0x148 AddBP (328)
/// 5     1→SIMD 840..852 PhysicDamage        +0x168 AddLife (360)
///       2→824,828 MagicDamage               +0x16C AddMana (364)
///       4→832,836 CurseDamage               f32 3144 / 3148 见 7、8
/// 6     +0xC10 CriticalDamage (3088)        → 同左之外的自己那张表：见 9/11
/// 7     +0xC18 ExcellentDamage (3096)       f32 +0xC48 HPRecovery (3144) += (float)档位
/// 8     +0xBF8 SkillDamageBonus (3064)      f32 +0xC4C MPRecovery (3148) += (float)档位
/// 9     default（XML 名 = Item Durability）  +0xCC0 DamageReduction (3264)
/// 10    +0xC8C DecreaseShieldGaugeRate(3212) default（XML 名 = Item Durability）
/// 11    见下公式族                           +0xC88 ShieldGaugeRate (3208)
/// 12    ——（表只有 11 格）                   日志 NONE_12（XML 里也没有第 12 项）
/// 13    ——                                  公式 → +0x168 AddLife
/// </code>
///
/// <para><b>公式族（选项 11，Armor 是选项 13）</b> —— XML 名都是
/// <c>5% of mana converted to … Damage</c>：
/// <c>v = trunc(((float)槽[+0x16C] 对象 AddMana + 对象 [+0x10C] MaxMana(float)) * K / 100f + 档位)</c>，
/// <c>K = 5.0</c>（<c>dword_14083F938</c>）或 <c>-5.0</c>（<c>dword_14083FA50</c>），
/// 除数 <c>100.0</c>（<c>dword_14083F9BC</c>）。<b>Staff 是唯一不加档位的</b>：它用
/// <c>K = -5.0</c> 且对 <c>824/828/832/836</c> 做 <c>sub</c> —— 负负得正，净效果仍是
/// 加 5% 法力，但截断方向与「+档位」这两点与家族 1/4 不同，照抄不改。
/// 常量三枚本轮从 PE 直读（<c>5.0 / 100.0 / -5.0</c>）。</para>
///
/// <para><b>家族判据 <c>sub_1402499C0</c></b>（输入 = 槽 <c>+6</c> 主码，<b>带符号</b>短整型）：</para>
/// <list type="number">
/// <item><c>[0, 2560)</c> 且 <c>∉ {2055, 2063}</c> ⇒ 表项 <c>+0 ≤ 0x2BFF</c>（未装载 = 0x2C00 ⇒ 直接
/// 落家族 1）∧ <c>ItemGroup ≤ 45 ∧ ItemGroup ∈ {1,13,14,53}</c>（位图 <c>0x200000004002</c>）
/// ∧ <c>KindA == 84</c> ⇒ <b>2 Staff</b>，否则 ⇒ <b>1 Weapon</b>；</item>
/// <item><c>[2560, 3072)</c> ⇒ 同一组表项门，<c>KindA == 14</c> ⇒ <b>4 Book</b>，否则 ⇒ <b>2 Staff</b>；</item>
/// <item>其余（含 <c>{2055, 2063}</c>、负数、<c>≥3072</c>）⇒ <c>(u32)(主码-3072) ≤ 0xBFF</c>
/// ? <b>3 Armor</b> : <b>0</b>（0 = 驱动整槽跳过）。</item>
/// </list>
/// <para>真件实测（权威包 <c>Item.xml</c> 4,701 行，<c>.ida-mcp/_r183_harmony_data.py</c>；
/// ★ R184 自纠<strong>之后</strong>的口径）：家族 1 = 308 件（Kris / Rapier / Crossbow 全系，
/// <c>ItemGroup=1 ∧ KindA≠84</c>）· 家族 2 = 159 件（<b>19 件 Magic Gun</b> 走 <c>KindA==84</c>
/// 那支 + Skull Staff / Basic Magic Book 等 <c>2560..3071</c> 段全体）·
/// 家族 3 = 2,112 件（3072 起 Small Shield…）· 家族 4 = <b>14 件魔法书</b>
/// （Book of Samut / Neil / Lagle / Book of Bloodangel / Manticore / Brilliant / Apocalypse /
/// Lightning…，<c>ItemGroup ∈ {1,14} ∧ KindA == 14</c>）·
/// 家族 0 = 2,108 件（含 <c>2055 Bolt</c> · <c>2063 Arrow</c> 两支弹药、<c>6144</c> 起的翅膀，
/// 以及 <b>16 件耳环</b>：耳环 <c>ItemGroup == 19</c> ⇒ Harmony 不吃耳环，自洽）。</para>
///
/// <para><b>为什么这套映射可信</b>：<c>HarmonyRefinementOption.xml</c> 的四节
/// （Weapon / Staff / Armor / Books，各 11 行，按 <c>Index</c> = 选项号）与上表<b>逐格对上</b>：
/// ① Armor 节缺 Index 3 与 12 —— 正好是家族 3 跳表里<b>唯二只打日志</b>的两格；
/// ② 四节都有 Index 9 = <c>Increase Item Durability</c>，而跳表里 9（家族 3 是 10）
/// 全是 default —— 耐久不是属性；③ 三处「选项 5」的 XML 名
/// （Increase Damage / Increase Wizardry Damage / Increase Curse Damage）分别对上
/// 物理四槽 / 魔法 824,828 / 诅咒 832,836；④ 选项 11 的名字
/// 「5% of mana converted to …」对上公式族，Armor 的 13 对上「10% of mana to life」
/// （★ 名字写 10%，机器码用的是同一枚 <c>5.0</c> 常量 —— 文档与代码不一致时按代码，
/// 这条已在总账登记）。</para>
///
/// <para><b>写点分两路（与 <see cref="SocketItemOptionApply"/> 同口径）</b>：
/// 镜像五维走 <see cref="CharacterAttributes.Add"/>（相位 1 专用，别的 pass 也在同一轮播种它）；
/// <c>328/360/364</c> 走 <c>SessInt148/168/16C</c> —— 这三槽每轮被派生重算
/// <b>覆写</b>，所以必须在重算之后追加，且**逐槽即时追加**（家族 1/2/4 的选项 11 与家族的
/// 选项 13 要读<b>当场</b>的 <c>364</c>，先写的槽会改变后写的槽的公式值）；
/// 其余偏移经 <see cref="ObjectContributionLedger"/> 以本 pass 贡献差值写入，
/// 多 pass 同偏移互不抹除。</para>
///
/// <para><b>实装边界（诚实登记）</b>：① Armor 节的两条日志支里只有 <c>NONE_12</c> 真能走到，
/// <c>NONE_3</c> 与 <c>Increase Defense</c>（Index 2）一起被相位门截死 ⇒ 本 pass 对 Armor 的
/// 选项 2/3 <b>不写任何值</b>，<see cref="Stats.Logged"/> 只计 12 那一格；
/// ② 施加器返回值原版未初始化且无人读 ⇒ 托管侧不伪造返回值；
/// ③ <c>cvttss2si</c> 在溢出/NaN 时返回 <c>0x80000000</c>，本 pass 的输入域
/// （法力 ≤ 65000 量级 + 档位 ≤ 2047）到不了，未建模；
/// ④ 选项 10（家族 3）与 9（家族 1/2/4）在跳表里就是 default —— 「Increase Item Durability」
/// 由耐久链另行处理，不在属性面施加。</para>
/// </summary>
internal static class HarmonyStatApply
{
    /// <summary>装备固定环（原版 12 × 312B，与 <see cref="SetItemStatApply"/> 同环）。</summary>
    internal const int EquipmentRing = InventoryLedger.EquipmentSlotCount;

    /// <summary>三个 Harmony 选项字所在槽偏移（+276 / +278 / +280）。</summary>
    internal const int WordOffset = 276;
    internal const int WordCount = 3;

    /// <summary>空字哨兵（<c>0xFFFF</c>：低 4 位是 0xF，必须靠哨兵判，不能只看低 4 位）。</summary>
    internal const int EmptyWord = 0xFFFF;

    internal const int OptionMask = 0xF;
    internal const int LevelShift = 5;

    internal const int CategoryWeapon = 1;
    internal const int CategoryStaff = 2;
    internal const int CategoryArmor = 3;
    internal const int CategoryBook = 4;

    /// <summary>两个 <c>KindA</c> 魔数（表项 <c>+8</c>）：84 ⇒ Staff 支（真件 = Magic Gun 全系），
    /// 14 ⇒ Book 支（真件 = 14 本魔法书：Book of Samut / Neil / Lagle / Apocalypse…）。</summary>
    internal const int MagicWeaponKindA = 84;
    internal const int BookKindA = 14;

    /// <summary><c>ItemGroup</c> 位图 <c>0x200000004002</c> = bit 1/13/14/53
    /// （<c>ItemGroup ≤ 45</c> 门在先 ⇒ 53 不可达）。权威包实测：只有 <c>ItemGroup == 1</c> 与
    /// <c>== 14</c> 真落到门上（14 全在 <c>2560..3071</c> 段 ⇒ Book 支可达）。</summary>
    internal static bool IsHarmonyItemGroup(int itemGroup) => itemGroup is 1 or 13 or 14 or 53;

    internal readonly record struct Stats(int Applied, int Logged, int OutOfTable);

    /// <summary>
    /// <c>sub_1402499C0</c> 全文等价。输入 = 槽 <c>+6</c> 的<b>带符号</b>主码。
    /// <para>★ 字段口径（R184 自纠，两轮实测对撞出来的）：三道门读的基址是
    /// <c>off_142C43B80</c> = <b>物品表数组基址再往前 8 字节</b>（数组基 =
    /// <c>dword_142C43B88</c> —— 铁证是 <c>sub_14037A450</c> 的
    /// <c>*(_WORD*)(a1+32) = *((_WORD*)v14+156)</c>：<c>v14</c> 是 dword 指针，
    /// <c>156 × 4 = 624</c>？不，<c>156</c> 个 <b>WORD</b> = 字节 <b>312</b> =
    /// 表项 <c>+312 MagicDamageRate</c> ⇒ 数组基正是 <c>0x142C43B88</c>）。于是
    /// <c>[rdx+8]</c> = 表项 <c>+0</c>（展平主码；清场件 <c>sub_14038A9C0</c> 在这里写
    /// <c>0x2C00</c> 当「未装载」哨兵）、<c>[rdx+0Ch]</c> = 表项 <c>+4</c> =
    /// <see cref="ItemEntry.ItemGroup"/>、<c>[rdx+10h]</c> = 表项 <c>+8</c> =
    /// <see cref="ItemEntry.KindA"/>，<b>不是</b> KindA/KindB/Slot。
    /// ★ 误读的代价是可测的：按 KindB 判 ⇒ 权威包里家族 4 恒 0 件；按 ItemGroup/KindA 判 ⇒
    /// 家族 4 正是 14 本魔法书，家族 2 是 19 件 Magic Gun（KindA 84）。</para>
    /// <para>未装载的行（表项 <c>+0 = 0x2C00</c>）⇒ 第一道门就失手 ⇒ 落进家族 1（低段）
    /// 或家族 2（<c>2560..3071</c> 段），<b>不是</b>跳过。</para>
    /// </summary>
    public static int CategoryOf(ItemTable table, int itemIndex)
    {
        ArgumentNullException.ThrowIfNull(table);
        int index = unchecked((short)itemIndex);          // 原版 movsx r8d, word ptr [槽+6]

        // ★ 掩码是 0xFFFFFFF7 = ~8（**只**清 bit3），不是「低三位」：被排除的主码因此只有
        //   两个 —— (码-2055) & ~8 == 0 ⇔ 码-2055 ∈ {0, 8} ⇔ 2055 Bolt · 2063 Arrow，
        //   即两支**弹药**。写成 ~7 会错扩成 2055..2062（把六支弩也吞掉），是本轮自纠的一格。
        if (index >= 0 && index < 2560 && ((index - 2055) & ~8) != 0)
        {
            // 表项 +0 = 0x2C00（清场件写的「未装载」哨兵）⇒ 第一道门就失手 ⇒ Weapon。
            if (table.Find((ushort)index) is not ItemEntry entry
                || entry.ItemGroup > 45 || !IsHarmonyItemGroup(entry.ItemGroup))
            {
                return CategoryWeapon;
            }

            return entry.KindA == MagicWeaponKindA ? CategoryStaff : CategoryWeapon;
        }

        if (index >= 2560 && index < 3072)
        {
            // 同一条 +0 门，只是这一段的兜底是 Staff。
            if (table.Find((ushort)index) is not ItemEntry entry
                || entry.ItemGroup > 45 || !IsHarmonyItemGroup(entry.ItemGroup))
            {
                return CategoryStaff;
            }

            return entry.KindA == BookKindA ? CategoryBook : CategoryStaff;
        }

        // 负数 / [2055,2062] / ≥3072 三支共用同一段「家族 3 区间」判据。
        return unchecked((uint)(index - 3072)) <= 0xBFFu ? CategoryArmor : 0;
    }

    /// <summary>槽 <c>+276 + 2*i</c> 的 u16 选项字（小端，= 原版 <c>movzx word</c>）。</summary>
    internal static ushort WordAt(ItemSlot slot, int index) => slot.GetUInt16(WordOffset + 2 * index);

    internal static int OptionOf(ushort word) => word & OptionMask;
    internal static int LevelOf(ushort word) => word >> LevelShift;

    /// <summary>驱动的四道门（主码上限 · +228 · 三选项字至少一个实字 · 家族非 0）。</summary>
    private static bool TrySlot(ItemSlot slot, ItemTable table, out int category)
    {
        category = 0;
        int code = slot.ItemIndex;
        if ((ushort)code > ItemTable.ItemIndexMax || slot.EquipmentOccupiedFlag == 0)
        {
            return false;
        }

        bool any = false;
        for (int i = 0; i < WordCount; i++)
        {
            ushort word = WordAt(slot, i);
            if (word != EmptyWord && OptionOf(word) != 0)
            {
                any = true;
                break;
            }
        }

        if (!any)
        {
            return false;
        }

        category = CategoryOf(table, code);
        return category != 0;
    }

    /// <summary>
    /// 相位 1（原版 <c>a6 != 0</c> 那条链）允许的<b>镜像五维</b>落点：
    /// 家族 1/2/4 的选项 1→<c>+0x118</c> · 2→<c>+0x11C</c> · 3→<c>+0x124</c>，
    /// 家族 3 只有选项 1→<c>+0x120</c>。返回 <c>-1</c> = default（不写）。
    /// ★ 注意选项 3 落 <c>+0x124</c>（= <c>AddEnergy</c>）而不是 <c>+0x120</c>：
    /// 与 <see cref="SetItemStatApply.MirrorIndex"/> 那对「col 3 ↔ col 4 互换」同族的错位。
    /// </summary>
    internal static int FirstPhaseMirror(int category, int option)
    {
        if (category == CategoryArmor)
        {
            return option == 1 ? CharacterAttributes.StatVitality : -1;
        }

        return option switch
        {
            1 => CharacterAttributes.StatStrength,
            2 => CharacterAttributes.StatDexterity,
            3 => CharacterAttributes.StatEnergy,
            _ => -1,
        };
    }

    /// <summary>相位 1 整支：只加镜像五维，档位为量。返回实际写出的格数。</summary>
    public static int ApplyFirstPhase(CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(table);

        int applied = 0;
        int ring = Math.Min(EquipmentRing, inventory.Length);
        for (int i = 0; i < ring; i++)
        {
            ItemSlot slot = inventory[i];
            if (!TrySlot(slot, table, out int category))
            {
                continue;
            }

            for (int w = 0; w < WordCount; w++)
            {
                ushort word = WordAt(slot, w);
                int mirror = FirstPhaseMirror(category, OptionOf(word));
                if (mirror < 0)
                {
                    continue;
                }

                attrs.Add[mirror] += LevelOf(word);
                applied++;
            }
        }

        return applied;
    }

    /// <summary>
    /// 公式族 —— 家族 1 选项 11 / 家族 4 选项 11 / 家族 3 选项 13：
    /// <c>trunc((((float)AddMana@+0x16C + MaxMana@+0x10C) * 5 / 100) + 档位)</c>。
    /// 读的是<b>当场</b>对象值 ⇒ 调用点必须在逐槽循环内、且 <c>364</c> 的追加要发生在读之前。
    /// </summary>
    internal static int ManaToDamage(CharacterAttributes attrs, int level) =>
        (int)(((float)attrs.SessInt16C + attrs.SessFloat10C) * 5.0f / 100.0f + level);

    /// <summary>
    /// 家族 2（Staff）选项 11 专用：<c>K = -5.0</c> 且<b>不</b>加档位，落点用 <c>sub</c>
    /// —— 净效果是加 5% 法力，但截断方向与档位缺失是原版事实。
    /// </summary>
    internal static int StaffManaToDamage(CharacterAttributes attrs) =>
        (int)(((float)attrs.SessInt16C + attrs.SessFloat10C) * -5.0f / 100.0f);

    /// <summary>
    /// 相位 0 整支（选项 ≥ 4）。328/360/364 即时写 <see cref="CharacterAttributes"/>，
    /// 其余收进贡献账本、按 <c>go</c> 一次落地。
    /// </summary>
    public static Stats ApplySecondPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(table);

        var ints = new Dictionary<int, int>();
        var floats = new Dictionary<int, float>();
        int applied = 0, logged = 0, outOfTable = 0;

        int ring = Math.Min(EquipmentRing, inventory.Length);
        for (int i = 0; i < ring; i++)
        {
            ItemSlot slot = inventory[i];
            if (!TrySlot(slot, table, out int category))
            {
                continue;
            }

            for (int w = 0; w < WordCount; w++)
            {
                ushort word = WordAt(slot, w);
                int option = OptionOf(word);
                int level = LevelOf(word);
                // 相位 0 那条链对选项 1/2/3 一律 default（它们属于相位 1）。
                if (option is 0 or 1 or 2 or 3)
                {
                    continue;
                }

                if (ApplyOption(attrs, ints, floats, category, option, level, ref logged, ref outOfTable))
                {
                    applied++;
                }
            }
        }

        if (go is not null)
        {
            ObjectContributionLedger.Apply(go, typeof(HarmonyStatApply), ints, floats);
        }

        return new Stats(applied, logged, outOfTable);
    }

    /// <summary>
    /// 施加器跳表的一格。返回是否真的写了对象。
    /// 三个 default 族分开表达：① 选项 9（家族 3 是 10）= XML 的 Item Durability；
    /// ② 越界（家族 1/2/4 的 ≥12、家族 3 的 ≥14）；③ 家族 3 的 3/12 = 只打日志。
    /// </summary>
    private static bool ApplyOption(
        CharacterAttributes attrs,
        Dictionary<int, int> ints,
        Dictionary<int, float> floats,
        int category,
        int option,
        int level,
        ref int logged,
        ref int outOfTable)
    {
        if (category == CategoryArmor)
        {
            // 家族 3 的表有 13 格，但选项 1/2/3 在进表之前就被相位门截走：
            // 相位 0 的 `lea eax,[r9-2] / cmp eax,1 / jbe DEFAULT` 是**无条件**的（不分家族），
            // 相位 1 对家族 3 又只放行选项 1 ⇒ Armor 节的 Index 2「Increase Defense」与
            // Index 3「日志 NONE_3」两格在整条 pass 上**打不到**（NONE_12 那格仍可打到）。
            // 这是原版事实，不是笔误：按 XML 名字补上 Defense 就是假实装。
            switch (option)
            {
                case 4: attrs.SessInt148 += level; return true;             // AddBP
                case 5: attrs.SessInt168 += level; return true;             // AddLife
                case 6: attrs.SessInt16C += level; return true;             // AddMana
                case 7: return Add(floats, 3144, level);                    // HPRecovery（f32）
                case 8: return Add(floats, 3148, level);                    // MPRecovery（f32）
                case 9: return Add(ints, 3264, level);                      // DamageReduction
                case 10: return false;                                      // Item Durability ⇒ default
                case 11: return Add(ints, 3208, level);                     // ShieldGaugeRate
                case 12: logged++; return false;                            // 日志 NONE_12
                case 13: attrs.SessInt168 += ManaToDamage(attrs, level); return true; // 法力→生命
                default: outOfTable++; return false;                        // 选项 ≥ 14
            }
        }

        // 家族 1/2/4：编译器把相同的格合并到同一落点 ⇒ 只有选项 5 与 11 按家族分叉。
        switch (option)
        {
            case 4: return Add(ints, 920, level);                            // AttackSuccessRate
            case 5:
                switch (category)
                {
                    case CategoryWeapon: AddPhysical(ints, level); return true;
                    case CategoryStaff: Add(ints, 824, level); Add(ints, 828, level); return true;
                    default: Add(ints, 832, level); Add(ints, 836, level); return true;
                }

            case 6: return Add(ints, 3088, level);                           // CriticalDamage
            case 7: return Add(ints, 3096, level);                           // ExcellentDamage
            case 8: return Add(ints, 3064, level);                           // SkillDamageBonus
            case 9: return false;                                            // Item Durability ⇒ default
            case 10: return Add(ints, 3212, level);                          // DecreaseShieldGaugeRate
            case 11:
                switch (category)
                {
                    case CategoryWeapon:
                        AddPhysical(ints, ManaToDamage(attrs, level));
                        return true;
                    case CategoryStaff:
                        return SubStaffMagic(attrs, ints);
                    default:
                    {
                        int value = ManaToDamage(attrs, level);
                        Add(ints, 824, value);
                        Add(ints, 828, value);
                        Add(ints, 832, value);
                        Add(ints, 836, value);
                        return true;
                    }
                }

            default: outOfTable++; return false;                             // 选项 ≥ 12
        }
    }

    /// <summary>
    /// 家族 1 的物理四槽 —— 原版一条 <c>movdqu/paddd/movdqu</c> 对
    /// <c>840/844/848/852</c> 同加（SIMD 落点，与 <see cref="SetItemStatApply"/> 的
    /// 「五维全加」同一族写法），<c>856</c>（ExtraDamageMin）<b>不在</b>覆盖范围内。
    /// </summary>
    private static void AddPhysical(Dictionary<int, int> ints, int value)
    {
        for (int offset = 840; offset <= 852; offset += 4)
        {
            Add(ints, offset, value);
        }
    }

    /// <summary>
    /// 家族 2 选项 11：<c>sub [824/828/832/836], trunc(... * -5 / 100)</c>。
    /// 账本只收「本 pass 的贡献」⇒ 减法在这里表达成<b>负的贡献值</b>，
    /// 与原版 <c>sub</c> 对同一基值的效果一致（净效果 = 加 5% 法力）。
    /// </summary>
    private static bool SubStaffMagic(CharacterAttributes attrs, Dictionary<int, int> ints)
    {
        int value = -StaffManaToDamage(attrs);
        Add(ints, 824, value);
        Add(ints, 828, value);
        Add(ints, 832, value);
        Add(ints, 836, value);
        return true;
    }

    private static bool Add(Dictionary<int, int> ints, int offset, int value)
    {
        ints[offset] = ints.TryGetValue(offset, out int old) ? old + value : value;
        return true;
    }

    private static bool Add(Dictionary<int, float> floats, int offset, int value)
    {
        floats[offset] = floats.TryGetValue(offset, out float old) ? old + value : value;
        return true;
    }
}
