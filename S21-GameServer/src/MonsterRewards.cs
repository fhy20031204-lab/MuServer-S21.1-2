using System.Buffers.Binary;

namespace MuServer.GameServer;

internal static class MonsterRewards
{
    // Configuration and runtime bonuses are i32. Use a wider intermediate so a
    // large (valid) rate cannot wrap a positive reward into a negative value.
    public static int ScaleExperience(int baseExperience, int accountRate, long percent)
        => (int)Math.Clamp((decimal)Math.Max(0, baseExperience) * Math.Max(0, accountRate)
            * Math.Max(0, percent) / 100, 0, int.MaxValue);

    public static int GoldAmount(long seed, int amountRate)
        => (int)Math.Clamp((decimal)Math.Max(0, seed) * Math.Max(0, amountRate) / 100, 0, int.MaxValue);

    public static int GoldAmount(long seed, int amountRate, long effectPercent, int mapPercent)
    {
        // sub_1403C1540 truncates after each percentage operation.
        var value = (System.Numerics.BigInteger)Math.Max(0, seed) * Math.Max(0, amountRate) / 100;
        value = value * Math.Max(0, effectPercent) / 100 * Math.Max(0, mapPercent) / 100;
        return (int)System.Numerics.BigInteger.Min(value, int.MaxValue);
    }

    public static int BaseExperience(int playerLevel, int monsterExpLevel, long contribution, float maxLife)
    {
        if (contribution <= 0 || maxLife <= 0) { return 0; }
        int index = playerLevel > monsterExpLevel ? 1 : 0;
        double value = Evaluate(0, index, [Math.Min(playerLevel, monsterExpLevel), playerLevel, monsterExpLevel, playerLevel]);
        long baseExp = Math.Max(1, (long)value);
        int share = (int)Evaluate(0, 3, [baseExp, Math.Min(contribution, (long)maxLife), (int)maxLife]);
        return Math.Max(1, share);
    }

    public static int RenewalPartyExperience(int highestLevel, int monsterExpLevel, long damage, float maxLife,
        float multiplier, int memberLevel, long levelSum)
    {
        if (damage <= 0 || !float.IsFinite(maxLife) || maxLife < 1 || levelSum <= 0) { return 0; }
        // 0x1403FB380 call-site disassembly: 0/[0 or 1] takes min/highest/expLevel/highest;
        // 0/3 takes truncated base/damage/maxLife; 0/4 takes pool/float/member/sum.
        long basis = (long)Evaluate(0, highestLevel > monsterExpLevel ? 1 : 0,
            [Math.Min(highestLevel, monsterExpLevel), highestLevel, monsterExpLevel, highestLevel]);
        if (basis < 0) { basis = 1; }
        long pool = (long)Evaluate(0, 3, [basis, Math.Min(damage, (long)maxLife), (long)maxLife]);
        double share = Evaluate(0, 4, [unchecked((uint)pool), multiplier, memberLevel, levelSum]);
        return (int)Math.Clamp(Math.Truncate(share), 1, int.MaxValue);
    }

    /// <summary>
    /// 离开 <paramref name="level"/> 所需的**累计**经验 —— <c>Formula.txt</c> 型 17
    /// （row 0 用于 ≤255，row 1 用于 &gt;255；参数被 <c>Math.Min(level, 400)</c> 截顶）。
    /// <para>★ 2026-11-01 R144 交叉验证：原版运行期把这张公式表**逐等级求值**成
    /// <c>qword_14482BB78[]</c>（洗点写块 <c>obj+200</c> 读的就是它，见 <see cref="LevelExpCurve"/>）。
    /// live 只读实测 <c>[0..401]</c> 与 <c>Threshold(n-1)</c> 逐点相等，且 row 2 里硬写的
    /// <c>3892250000</c> == 实测 <c>[401]</c> ⇒ 本方法就是那张表的托管等价物，不要再开第二份常量。
    /// 一手建表点：<c>sub_14035DF70</c> 启动初始化里 <c>for (i=1..400) table[i+1] =
    /// sub_140309360(dword_148AAF2B0 /*公式容器*/, 17, i&gt;0xFF ? 1 : 0, i)</c>。</para>
    /// </summary>
    public static long Threshold(int level)
    {
        if (level <= 0) { return 0; }
        return (long)Evaluate(17, level <= 255 ? 0 : 1, Enumerable.Repeat((double)Math.Min(level, 400), 6).ToArray());
    }

    /// <summary>
    /// 大师经验累进表 —— 复刻 <c>sub_1403B4C20</c>：<c>array[i] = f(400 + i)</c>（i = 1..2000），
    /// <c>f</c> = <c>Formula.txt</c> type 17 的 row 2..9（按 x 分段），所有 <c>%d</c> 取同一个 x。
    /// 分段（原生 <c>n401</c> 判据）：401..600→2 · 601..770→3 · 771..800→4 · 801..999→5 ·
    /// 1000..1449→6 · 1450..1499→7 · 1500..1599→8 · 1600..2000→9。
    /// </summary>
    public static long MasterCumulative(int level)
    {
        if (level <= 0) { return 0; }
        int x = 400 + level;
        int row = x switch
        {
            <= 600 => 2,
            <= 770 => 3,
            <= 800 => 4,
            <= 999 => 5,
            <= 1449 => 6,
            <= 1499 => 7,
            <= 1599 => 8,
            _ => 9,
        };
        return (long)EvaluateRepeated(17, row, x);
    }

    /// <summary>
    /// 同一实参重复填满格式串的全部 <c>%d/%f</c> 占位符 —— 原生 <c>sub_1403B4C20</c> 的分段公式
    /// 每个 <c>%d</c> 都指同一个等级值（如 row 3 的 <c>(%d-600)</c> 与 <c>(9+%d)</c>），
    /// 而 <c>vsprintf</c> 侧按占位符数取参。
    /// </summary>
    private static double EvaluateRepeated(int type, int index, double value)
    {
        if (!FormulaTable.TryGetCurrent(type, index, out string formula))
        {
            throw new InvalidOperationException($"Experience formula missing: {type}/{index}");
        }

        int placeholders = 0;
        for (int i = 0; i + 1 < formula.Length; i++)
        {
            if (formula[i] == '%' && formula[i + 1] is 'd' or 'f')
            {
                placeholders++;
                i++;
            }
        }

        double result = FormulaEvaluator.Evaluate(formula,
            Enumerable.Repeat(value, Math.Max(1, placeholders)).ToArray(), out int missing, out bool error);
        if (missing != 0 || error || !double.IsFinite(result))
        {
            throw new InvalidDataException("Invalid experience formula");
        }

        return result;
    }

    /// <summary>
    /// 升到下一大师等级所需经验 —— 原生 <c>sub_1404A7C90</c>：
    /// <c>qword_14329D060[n] - qword_14329D058[n]</c> = <c>array[n+1] - array[n]</c>。
    /// </summary>
    public static long MasterThreshold(int masterLevel)
    {
        if (masterLevel < 0) { return 0; }
        long current = MasterCumulative(masterLevel);
        long next = MasterCumulative(masterLevel + 1);
        return Math.Max(0, next - current);
    }

    private static double Evaluate(int type, int index, IReadOnlyList<double> args)
    {
        if (!FormulaTable.TryGetCurrent(type, index, out string formula))
        { throw new InvalidOperationException($"Experience formula missing: {type}/{index}"); }
        double value = FormulaEvaluator.Evaluate(formula, args, out int missing, out bool error);
        if (missing != 0 || error || !double.IsFinite(value)) { throw new InvalidDataException("Invalid experience formula"); }
        return value;
    }

    public static int ApplyExperience(CharacterAttributes attributes, int amount, int levelPoints)
    {
        if (amount <= 0 || attributes.Level >= 400) { return 0; }
        long experience = checked(attributes.Experience + amount);
        int levels = 0;
        while (attributes.Level < 400 && experience >= Threshold(attributes.Level))
        {
            attributes.Level++;
            attributes.LevelUpPoints = checked(attributes.LevelUpPoints + levelPoints);
            levels++;
        }
        // sub_1403FC1B0 leaves the old level's next threshold when 399 reaches
        // 400; surplus must not spill into the separate master controller.
        attributes.Experience = attributes.Level == 400 ? Threshold(399) : experience;
        return levels;
    }

    /// <summary>
    /// Mirrors the S21 probability gate in sub_1403C1540: the aliased monster pointer
    /// p_n0x658F reads MoneyRate at WORD +496 (byte +992), defaults the divisor to 1,
    /// and accepts when roll % divisor &lt; 10. A negative field is rejected defensively;
    /// this does not claim to emulate native signed-negative-rate behavior.
    /// </summary>
    public static bool MoneyDropRollSucceeds(int moneyRate, int roll)
        => moneyRate >= 0 && roll >= 0 && roll < Math.Max(1, moneyRate) && roll < 10;

    /// <summary>
    /// sub_1403C1540 的普通掉落<b>阈值</b>（同一函数里金币支的姊妹式）：
    /// <code>
    /// inner = ItemDropRate_AL[acc] * (装备加成@2592 + ItemDropRate@3136) / 100
    /// thr   = (mapItemDropRate * inner) / 100 * Bonus(type 2) / 100
    /// </code>
    /// 原生逐段整数截断（<c>v104 = n100_2 * (dword_1444D4670[acc] * (p[648]+p[784]) / 100)</c>，
    /// 再 <c>(v104 / 100 * sub_1402D49C0(...)) / 100</c>）。<paramref name="bonusPercent"/> =
    /// <c>sub_1402D49C0(100, monster, 2, 100, -1, -1, class, level)</c> 的输出；Bonus 表
    /// 尚未装载（缺口 G-21）⇒ 调用方传 100，即该段恒等。
    /// </summary>
    public static int ItemDropThreshold(int mapItemDropRate, int accountRate, long playerRatePercent,
        int bonusPercent = 100)
    {
        // 逐段截断顺序照抄原生：inner 先除一次 100，v104 不除，末段 (v104/100*bonus)/100。
        // 中间量用 BigInteger —— 三个 i32 相乘会越过 long（与同文件 GoldAmount 同款处理）。
        var inner = (System.Numerics.BigInteger)Math.Max(0, accountRate)
            * Math.Max(0, playerRatePercent) / 100;
        System.Numerics.BigInteger value = Math.Max(0, mapItemDropRate) * inner;
        value = value / 100 * Math.Max(0, bonusPercent) / 100;
        return (int)System.Numerics.BigInteger.Min(value, int.MaxValue);
    }

    /// <summary>
    /// sub_1403C1540 的普通掉落<b>门</b>：除数 = 怪物 <c>ItemRate</c>（对象 +990），为 0 时兜 1，
    /// <c>rand() % 除数 &lt; 阈值</c> 判落。与 <see cref="MoneyDropRollSucceeds"/> 同款口径 ——
    /// 负字段防御性拒，不宣称复刻原生有符号负率行为。
    /// </summary>
    public static bool ItemDropRollSucceeds(int itemRate, int roll, int threshold)
        => itemRate >= 0 && roll >= 0 && threshold > 0 && roll % Math.Max(1, itemRate) < threshold;

    /// <summary>
    /// sub_1403C1540：物品码 <c>&gt;= 0x1800</c>（技能球 / 召唤兽系，S21 部署数据实测 255 件）
    /// 的掉落等级强制 0。同级另两条特例 —— <c>7185/7186 → 等级 1</c>、
    /// <c>7514..7518 → ElementalAttribute + 7513</c> 重映射 —— 在部署的 Item.xml 里
    /// <c>Drop="0"</c> ⇒ 永不入候选池，故不实装（见缺口登记）。
    /// </summary>
    public static int OrdinaryDropLevel(int itemIndex, int rolledLevel)
        => (ushort)itemIndex >= 0x1800 ? 0 : rolledLevel;

    public static byte[] BuildExperience(int monster, int amount)
    {
        var frame = new byte[20]; // 0x14041FF60; byte15 is normalized native stack padding.
        frame[0] = 0xC3; frame[1] = 20; frame[2] = 0x9C;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(3), (ushort)monster);
        BinaryPrimitives.WriteInt64BigEndian(frame.AsSpan(5), amount);
        return frame;
    }

    public static (int Levels, byte[] Frame) ApplyExperienceAndBuildFrame(
        CharacterAttributes attributes, int monster, int amount, int levelPoints)
    {
        int levels = ApplyExperience(attributes, amount, levelPoints);
        return (levels, BuildExperience(monster, amount));
    }

    public static byte[] BuildLevelUp(GameObject entity)
    {
        var frame = new byte[52]; // 0x1404207B0, base level-up branch.
        frame[0] = 0xC1; frame[1] = 52; frame[2] = 0xA0; frame[3] = 6;
        void Word(int offset, int value) => BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(offset), (ushort)Math.Clamp(value, 0, 65000));
        void Dword(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(offset), value);
        int life = MonsterProtocol.Read(entity, "MaxLife") + MonsterProtocol.Read(entity, "AddLife");
        int mana = MonsterProtocol.Read(entity, "MaxMana") + MonsterProtocol.Read(entity, "AddMana");
        int shield = MonsterProtocol.Read(entity, "MaxShield") + MonsterProtocol.Read(entity, "AddShield");
        int bp = MonsterProtocol.Read(entity, "MaxBP") + MonsterProtocol.Read(entity, "AddBP");
        Word(4, MonsterProtocol.Read(entity, "Level")); Word(6, MonsterProtocol.Read(entity, "LevelUpPoint"));
        Word(8, life); Word(10, mana); Word(12, shield); Word(14, bp);
        Word(16, MonsterProtocol.Read(entity, "FruitAddPoint")); Word(20, MonsterProtocol.Read(entity, "FruitSubPoint"));
        // ★ 果实点上/下限（原生两支都是同一个 `sub_14035D440`，且**该函数的第一参数根本没被读过**
        //   ⇒ +18 与 +22 在原版里恒等，不是「两个不同的表」）。见 <see cref="FruitMaxPoints"/>。
        int fruitMax = FruitMaxPoints.Lookup(
            MonsterProtocol.Read(entity, "Class"), MonsterProtocol.Read(entity, "Level"));
        Word(18, fruitMax); Word(22, fruitMax);
        Dword(24, MonsterProtocol.Read(entity, "LevelUpPoint")); Dword(28, life); Dword(32, mana);
        Dword(36, bp); Dword(40, shield);
        GameObjectStorage.TryGetI32(entity, 200, out int lowExperience); Dword(44, lowExperience);
        GameObjectStorage.TryGetI32(entity, 208, out int lowNext); Dword(48, lowNext);
        return frame;
    }
}

/// <summary>
/// 果实点上限表 —— 原生 <c>sub_1400059E0</c> 是<b>闭式生成</b>的：不读任何配置文件/公式表，
/// 纯整数循环把三张 400 项 u32 表写进 <c>off_140BD32A0</c> 的元素下标 <c>+2 / +402 / +802</c>
/// （= 字节 <c>+8 / +1608 / +3208</c>）。脱壳镜像里该块<b>静态全 0</b>（运行期建表），
/// 故金标只能由伪码逐字节复算，不能由 PE 直读。
/// <para>读者 <c>sub_14035D440</c>：先 <c>(u16)(Level-1) &gt; 0x18F ⇒ 0</c>（Level 必须 1..400），
/// 再按 <c>obj+180 Class</c> 选表（3 / 4 / 其余），按 <c>Level-1</c> 取项。
/// ★ 中间那支 <c>sub_1404E2140(&amp;unk_14468BC40, 17) == 1 ⇒ 0xFFFF</c> 是特性注册表第 17 项（60B/项，以记录首DWORD等于17判已注册），
/// 本仓未建模该位图 ⇒ 不返 65535（如实登记，见总账 G-06/20/26）。</para>
/// </summary>
internal static class FruitMaxPoints
{
    /// <summary>表项数（原生循环 <c>n400 &lt; 400</c>，Level 1..400 各一项）。</summary>
    public const int TableEntries = 400;

    private static readonly int[] _default = new int[TableEntries];
    private static readonly int[] _class3 = new int[TableEntries];
    private static readonly int[] _class4 = new int[TableEntries];

    static FruitMaxPoints()
    {
        // 逐字节复刻 sub_1400059E0：三个累加器初值 2，只在 (v3+1) 是 10 的整倍数时增档，
        // 增档量用原生的魔数除法（0x51EB851F / 0x5DA3F131）而非「漂亮公式」——
        // 换写法就会在高档位错值，且错了也不报错。
        int acc = 2, acc3 = 2, acc4 = 2;
        for (int v3 = 0; ; v3++)
        {
            int levelOrdinal = v3 + 1;
            if (levelOrdinal == 10 * (levelOrdinal / 10))
            {
                int v5 = 3 * (v3 + 11);
                long hi = (1374389535L * v5) >> 32;
                long hi3 = (1570730897L * v5) >> 32;
                acc += (int)((uint)hi >> 31) + 2 + ((int)hi >> 7);
                acc3 += (int)((uint)hi3 >> 31) + 2 + ((int)hi3 >> 8);
                acc4 += v5 / 500 + 2;
            }

            _default[v3] = acc;
            _class3[v3] = acc3;
            _class4[v3] = acc4;
            if (levelOrdinal >= TableEntries)
            {
                break;
            }
        }
    }

    /// <summary>原生 <c>sub_14035D440</c>。Level 越界 ⇒ 0；其余按 Class 选表、按 Level-1 取项。</summary>
    public static int Lookup(int classCode, int level)
    {
        if ((ushort)(level - 1) > 0x18F)
        {
            return 0;
        }

        int i = level - 1;
        return classCode switch
        {
            3 => _class3[i],
            4 => _class4[i],
            _ => _default[i],
        };
    }
}
