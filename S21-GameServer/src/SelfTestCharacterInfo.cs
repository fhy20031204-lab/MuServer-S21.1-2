namespace MuServer.GameServer;

/// <summary>
/// <c>GameServerInfo - Character.dat</c> → <see cref="CharacterInfoTable"/> 的生产接线自检。
///
/// <para><b>覆盖六块</b>：</para>
/// <list type="number">
/// <item>部署件实测：<c>ResolveDataPath(config.CharacterInfoDataPath, AppContext.BaseDirectory, out _)</c>
///   解析到、字节数 26,243、<c>LoadedKeyCount</c> / <c>MissingKeyCount</c> / <c>SourceKeys.Count</c> 真值。</item>
/// <item>站点面：<c>SiteCount == 1203</c>（482 字面 + 1 <c>result</c> + 13×16 + 2×256）、17 个空洞、
///   class 序 = <c>sub_1404B5130</c> 的 case 表。</item>
/// <item>具名常数抽查：<c>DuelDamageRate</c> … <c>MaxMulShielDefenceRate</c> … <c>SDRecoveryOnSafeZone</c>
///   （真值从部署件读，逐条断言）。</item>
/// <item>逐职业 + 矩阵：9 族 × 16 = 144 槽、2 个 16×16 = 512 槽，全序对齐
///   <c>{职业}DamageRatePvP</c> / <c>{攻}DamageRateTo{守}</c> 的<b>前缀</b>拼法（<c>sub_14017B850</c> insert 0）；
///   并验证敷署件缺列的语义（<c>*ElementalDamageRateToCS</c> 整列缺失 ⇒ 0、
///   裸键 <c>NovaDamageConstA</c> 与装载器 <c>DWNovaDamageConstA</c> 不同名 ⇒ 读 <c>"1.0"</c> 截断值 1）。</item>
/// <item>语义分派：<c>GetPrivateProfileIntA</c> 六反例、<c>atof</c> 前缀截断、Nova 三族的 0 ⇒ 27/6/2 回填、
///   恢复率族的 <c>float 位型</c> 往返。</item>
/// <item>缺键 + 错误件：临时夹具缺键读原版第三参（1 / 0 / 1.0f），空文件 / 非 ini / 缺件 ⇒ 空表且 <c>Current</c> 不抛。</item>
/// </list>
/// </summary>
internal static class SelfTestCharacterInfo
{
    public static int Run()
    {
        int checks = 0;
        void Assert(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("CharacterInfoTable self-test failed: " + message);
            }
        }

        // ── ① 部署件实测 ────────────────────────────────────────────
        var config = new GameServerConfig();
        string? resolved = GameServerConfig.ResolveDataPath(
            config.CharacterInfoDataPath, AppContext.BaseDirectory, out string[] tried);
        Assert(resolved is not null,
            "CharacterInfoDataPath 必须解析到部署件；试过： " + string.Join(" | ", tried));
        Assert(new FileInfo(resolved!).Length == 26_243,
            $"部署件字节数应为 26,243，实测 {new FileInfo(resolved!).Length}");

        CharacterInfoTable table = CharacterInfoTable.Load(resolved!, null, out string? loadError);
        Assert(loadError is null, "装载不应报错，实测：" + loadError);
        Assert(table.LoadedKeyCount == 779,
            $"部署件应读到 779 键，实测 {table.LoadedKeyCount}");
        Assert(table.MissingKeyCount == 424,
            $"部署件应落空 424 键（整族裁剪 + Nova 拼法差异 + DarkHorse 注释行），实测 {table.MissingKeyCount}");
        Assert(CharacterInfoTable.SourceKeys.Count == CharacterInfoTable.SiteCount,
            $"SourceKeys 应等于站点数 {CharacterInfoTable.SiteCount}，实测 {CharacterInfoTable.SourceKeys.Count}");
        Assert(CharacterInfoTable.SiteCount == 1203,
            $"站点数应为 1203（482 字面 + 1 result + 13×16 + 2×256），实测 {CharacterInfoTable.SiteCount}");
        Assert(CharacterInfoTable.FirstSlot == 16323 && CharacterInfoTable.LastSlot == 17542,
            $"槽区应为 16323..17542，实测 {CharacterInfoTable.FirstSlot}..{CharacterInfoTable.LastSlot}");
        Assert(CharacterInfoTable.SpanSlotCount == 1220,
            $"槽区跨度应为 1220，实测 {CharacterInfoTable.SpanSlotCount}");
        Assert(CharacterInfoTable.HoleSlots.Length == 17,
            $"空洞应为 17 槽（17074 + 17119..17134），实测 {CharacterInfoTable.HoleSlots.Length}");
        Assert(CharacterInfoTable.HoleSlots[0] == 17074 && CharacterInfoTable.HoleSlots[16] == 17134,
            "空洞边界应为 17074 与 17134");
        Assert(CharacterInfoTable.SiteCount == 1220 - CharacterInfoTable.HoleSlots.Length,
            "站点数必须 = 跨度 − 空洞（1220 − 17）");

        CharacterInfoTable installed = CharacterInfoTable.Install(table);
        Assert(ReferenceEquals(installed, CharacterInfoTable.Current), "Install 应回写 Current 并返回之");

        // ── ② 具名常数抽查（值 = 部署件真值）────────────────────────
        Assert(table.DuelDamageRate == 60, $"DuelDamageRate 应为 60，实测 {table.DuelDamageRate}");
        Assert(table.GensDamageRate == 60, $"GensDamageRate 应为 60，实测 {table.GensDamageRate}");
        Assert(table.CustomArenaDamageRate == 50, $"CustomArenaDamageRate 应为 50，实测 {table.CustomArenaDamageRate}");
        Assert(table.ChaosCastleDamageRate == 50, $"ChaosCastleDamageRate 应为 50，实测 {table.ChaosCastleDamageRate}");
        Assert(table.ChaosCastleSurvivalDamageRate == 50,
            $"ChaosCastleSurvivalDamageRate 应为 50，实测 {table.ChaosCastleSurvivalDamageRate}");
        Assert(table.IllusionTempleDamageRate == 50,
            $"IllusionTempleDamageRate 应为 50，实测 {table.IllusionTempleDamageRate}");
        Assert(table.CastleSiegeDamageRate1 == 40, $"CastleSiegeDamageRate1 应为 40，实测 {table.CastleSiegeDamageRate1}");
        Assert(table.CastleSiegeDamageRate2 == 0, $"CastleSiegeDamageRate2 应为 0，实测 {table.CastleSiegeDamageRate2}");
        Assert(table.CastleSiegeDamageRate3 == 5, $"CastleSiegeDamageRate3 应为 5，实测 {table.CastleSiegeDamageRate3}");
        Assert(table.GeneralDamageRatePvP == 100, $"GeneralDamageRatePvP 应为 100，实测 {table.GeneralDamageRatePvP}");
        Assert(table.GeneralDamageRatePvM == 100, $"GeneralDamageRatePvM 应为 100，实测 {table.GeneralDamageRatePvM}");
        Assert(table.ReflectDamageRatePvP == 100, $"ReflectDamageRatePvP 应为 100，实测 {table.ReflectDamageRatePvP}");
        Assert(table.ReflectDamageRatePvM == 100, $"ReflectDamageRatePvM 应为 100，实测 {table.ReflectDamageRatePvM}");
        Assert(table.AddDamageSuccessRate == 5, $"AddDamageSuccessRate 应为 5，实测 {table.AddDamageSuccessRate}");
        Assert(table.SpecialRateLimitSwitch == 1, $"SpecialRateLimitSwitch 应为 1，实测 {table.SpecialRateLimitSwitch}");
        Assert(table.BattleCombatSwitch == 1, $"BattleCombatSwitch 应为 1，实测 {table.BattleCombatSwitch}");
        Assert(table.MaxDamageReductionRate == 60, $"MaxDamageReductionRate 应为 60，实测 {table.MaxDamageReductionRate}");
        Assert(table.MaxDamageReflectionRate == 70, $"MaxDamageReflectionRate 应为 70，实测 {table.MaxDamageReflectionRate}");
        Assert(table.MaxExcellentDamageRate == 70, $"MaxExcellentDamageRate 应为 70，实测 {table.MaxExcellentDamageRate}");
        Assert(table.MaxCriticalDamageRate == 70, $"MaxCriticalDamageRate 应为 70，实测 {table.MaxCriticalDamageRate}");
        Assert(table.MaxMulShielDefenceRate == 1800,
            $"MaxMulShielDefenceRate 应为 1800，实测 {table.MaxMulShielDefenceRate}");
        Assert(table.SDRecoveryOnSafeZone == 1,
            $"SDRecoveryOnSafeZone 应为 1（唯一第三参非 0 的整型站点），实测 {table.SDRecoveryOnSafeZone}");
        Assert(table.DKDamageMultiplierConstA == 10, $"DKDamageMultiplierConstA 应为 10，实测 {table.DKDamageMultiplierConstA}");
        Assert(table.DLDamageMultiplierConstA == 20, $"DLDamageMultiplierConstA 应为 20，实测 {table.DLDamageMultiplierConstA}");
        Assert(table.RFDamageMultiplierConstC == 10, $"RFDamageMultiplierConstC 应为 10，实测 {table.RFDamageMultiplierConstC}");
        Assert(table.SLDamageMultiplierConstB == 28, $"SLDamageMultiplierConstB 应为 28，实测 {table.SLDamageMultiplierConstB}");
        Assert(table.SLDamageMultiplierMaxRate == 500, $"SLDamageMultiplierMaxRate 应为 500，实测 {table.SLDamageMultiplierMaxRate}");
        Assert(table.DarkSpiritCriticalDamageRate == 30,
            $"DarkSpiritCriticalDamageRate 应为 30，实测 {table.DarkSpiritCriticalDamageRate}");
        Assert(table.DarkSpiritAttackSuccessRateConstA == 1000,
            $"DarkSpiritAttackSuccessRateConstA 应为 1000，实测 {table.DarkSpiritAttackSuccessRateConstA}");
        Assert(table.MuunRangeAttackRate == 0, $"MuunRangeAttackRate 应为 0，实测 {table.MuunRangeAttackRate}");
        Assert(table.SatanIncDamageConstA == 30, $"SatanIncDamageConstA 应为 30，实测 {table.SatanIncDamageConstA}");
        Assert(table.AngelDecDamageConstA == 20, $"AngelDecDamageConstA 应为 20，实测 {table.AngelDecDamageConstA}");
        Assert(table.MariaDecDamageConstA == 30, $"MariaDecDamageConstA 应为 30，实测 {table.MariaDecDamageConstA}");
        Assert(table.ComboDamageConstA == 2, $"ComboDamageConstA 应为 2，实测 {table.ComboDamageConstA}");
        Assert(table.EarthquakeDamageConstA == 10, $"EarthquakeDamageConstA 应为 10，实测 {table.EarthquakeDamageConstA}");
        Assert(table.ElectricSparkDamageConstA == 10,
            $"ElectricSparkDamageConstA 应为 10，实测 {table.ElectricSparkDamageConstA}");
        Assert(table.DLSkillDamageConstB == 50, $"DLSkillDamageConstB 应为 50，实测 {table.DLSkillDamageConstB}");
        Assert(table.DuelElementalDamageRate == 60,
            $"DuelElementalDamageRate 应为 60，实测 {table.DuelElementalDamageRate}");
        Assert(table.CastleSiegeElementalDamageRate1 == 40,
            $"CastleSiegeElementalDamageRate1 应为 40，实测 {table.CastleSiegeElementalDamageRate1}");
        Assert(table.GeneralElementalDamageRatePvM == 100,
            $"GeneralElementalDamageRatePvM 应为 100，实测 {table.GeneralElementalDamageRatePvM}");

        // 缺键面（部署件整族裁剪 / 注释行 / 拼法差异）—— 都是原版第三参，不是「未装载」哨兵。
        Assert(table.DisableAttackSameAlliance == 0, "DisableAttackSameAlliance 部署件无键 ⇒ 0");
        Assert(table.MuunCriticalDamageRate == 0, "MuunCriticalDamageRate 部署件无键 ⇒ 0");
        Assert(table.DarkHorseDecDamageConstA == 0,
            $"DarkHorseDecDamageConstA 在部署件是 // 注释行 ⇒ 0，实测 {table.DarkHorseDecDamageConstA}");
        Assert(table.DarkHorseDecDamageConstB == 0,
            $"DarkHorseDecDamageConstB 在部署件是 // 注释行 ⇒ 0，实测 {table.DarkHorseDecDamageConstB}");
        Assert(table.MissingKeys.Contains("DarkHorseDecDamageConstA"),
            "DarkHorseDecDamageConstA 必须出现在 MissingKeys（注释行不参与读取）");
        Assert(!table.MissingKeys.Contains("GoldenFenrirDecDamageConstA"),
            "GoldenFenrirDecDamageConstA 不是装载器站点（文件里有、装载器不读）⇒ 不进 MissingKeys");

        // ── ③ 逐职业 9 族 + 2 矩阵 全序对齐 ────────────────────────
        CharacterRateFamily[] families =
        [
            CharacterRateFamily.DamageRatePvP,
            CharacterRateFamily.DamageRatePvM,
            CharacterRateFamily.DamageStuckRate,
            CharacterRateFamily.DamageStuckRateWithFenrir,
            CharacterRateFamily.NovaDamageConstA,
            CharacterRateFamily.NovaDamageConstB,
            CharacterRateFamily.NovaDamageConstC,
            CharacterRateFamily.ElementalDamageRatePvP,
            CharacterRateFamily.ElementalDamageRatePvM,
        ];

        for (int classIndex = 0; classIndex < CharacterInfoTable.ClassCount; classIndex++)
        {
            string suffix = CharacterInfoTable.ClassSuffixes[classIndex];
            Assert(table.RateFor(CharacterRateFamily.DamageRatePvP, classIndex) == 100,
                $"{suffix}DamageRatePvP 应为 100，实测 {table.RateFor(CharacterRateFamily.DamageRatePvP, classIndex)}");
            Assert(table.RateFor(CharacterRateFamily.DamageRatePvM, classIndex) == 100,
                $"{suffix}DamageRatePvM 应为 100，实测 {table.RateFor(CharacterRateFamily.DamageRatePvM, classIndex)}");
            Assert(table.RateFor(CharacterRateFamily.DamageStuckRate, classIndex) == 15,
                $"{suffix}DamageStuckRate 应为 15，实测 {table.RateFor(CharacterRateFamily.DamageStuckRate, classIndex)}");
            // 部署件无 *DamageStuckRateWithFenrir（整族缺）⇒ 第三参 0。
            Assert(table.RateFor(CharacterRateFamily.DamageStuckRateWithFenrir, classIndex) == 0,
                $"{suffix}DamageStuckRateWithFenrir 部署件缺键 ⇒ 0");
            // 部署件只写了**无职业前缀**的 NovaDamageConstA/B/C ⇒ 装载器的 {职业}Nova… 全缺
            // ⇒ GetPrivateProfileStringA 的第三参 "1.0" ⇒ atof 1.0 ⇒ (int) 1（非 0，不回填 27/6/2）。
            Assert(table.RateFor(CharacterRateFamily.NovaDamageConstA, classIndex) == 1,
                $"{suffix}NovaDamageConstA 应读缺键默认 \"1.0\" ⇒ 1，实测 {table.RateFor(CharacterRateFamily.NovaDamageConstA, classIndex)}");
            Assert(table.RateFor(CharacterRateFamily.NovaDamageConstB, classIndex) == 1,
                $"{suffix}NovaDamageConstB 应读缺键默认 ⇒ 1");
            Assert(table.RateFor(CharacterRateFamily.NovaDamageConstC, classIndex) == 1,
                $"{suffix}NovaDamageConstC 应读缺键默认 ⇒ 1");
            Assert(table.RateFor(CharacterRateFamily.ElementalDamageRatePvP, classIndex) == 100,
                $"{suffix}ElementalDamageRatePvP 应为 100");
            Assert(table.RateFor(CharacterRateFamily.ElementalDamageRatePvM, classIndex) == 100,
                $"{suffix}ElementalDamageRatePvM 应为 100");
        }

        Assert(Array.IndexOf(CharacterInfoTable.ClassSuffixes, "AL") == 14, "class 14 必须是 AL");
        Assert(Array.IndexOf(CharacterInfoTable.ClassSuffixes, "CS") == 15, "class 15 必须是 CS");
        Assert(table.RateFor(CharacterRateFamily.DamageRatePvP, -1) == -1, "class −1 应返回哨兵 −1");
        Assert(table.RateFor(CharacterRateFamily.DamageRatePvP, 16) == -1, "class 16 应返回哨兵 −1");

        // 16×16 矩阵（前缀拼法：{攻}DamageRateTo{守}）
        Assert(table.DamageRateTo(0, 0) == 100, $"DWDamageRateToDW 应为 100，实测 {table.DamageRateTo(0, 0)}");
        Assert(table.DamageRateTo(0, 15) == 100, "DWDamageRateToCS 应为 100");
        Assert(table.DamageRateTo(14, 14) == 100, "ALDamageRateToAL 应为 100");
        Assert(table.DamageRateTo(15, 15) == 100, "CSDamageRateToCS 应为 100");
        Assert(table.DamageRateTo(-1, 0) == -1, "攻方 class −1 应返回哨兵 −1");
        Assert(table.DamageRateTo(0, 16) == -1, "守方 class 16 应返回哨兵 −1");

        Assert(table.ElementalDamageRateTo(0, 0) == 100,
            $"DWElementalDamageRateToDW 应为 100，实测 {table.ElementalDamageRateTo(0, 0)}");
        Assert(table.ElementalDamageRateTo(14, 0) == 100, "ALElementalDamageRateToDW 应为 100");
        // 部署件 CS 行只写了 CSElementalDamageRateToAL（重复 15 行的复制痕迹），ToDW/ToCS 全缺。
        Assert(table.ElementalDamageRateTo(15, 0) == 0,
            "CSElementalDamageRateToDW 部署件缺键 ⇒ 0");
        Assert(table.ElementalDamageRateTo(15, 14) == 100,
            "CSElementalDamageRateToAL 应为 100（该行唯一存在的列）");
        Assert(table.ElementalDamageRateTo(0, 15) == 0,
            "DWElementalDamageRateToCS 部署件缺整列 ⇒ 0");

        // 恢复率 4 族 = float 位型
        Assert(table.HPRecoveryRate(0) == 0f, $"DWHPRecoveryRate 应为 0，实测 {table.HPRecoveryRate(0)}");
        Assert(table.MPRecoveryRate(0) == 0.037f, $"DWMPRecoveryRate 应为 0.037，实测 {table.MPRecoveryRate(0)}");
        Assert(table.BPRecoveryRate(0) == 3f, $"DWBPRecoveryRate 应为 3，实测 {table.BPRecoveryRate(0)}");
        Assert(table.BPRecoveryRate(1) == 5f, $"DKBPRecoveryRate 应为 5，实测 {table.BPRecoveryRate(1)}");
        Assert(table.SDRecoveryRate(15) == 4f, $"CSSDRecoveryRate 应为 4，实测 {table.SDRecoveryRate(15)}");
        Assert(float.IsNaN(table.HPRecoveryRate(16)), "恢复率越界应返回 NaN");
        Assert(table.Get(16775) == BitConverter.SingleToInt32Bits(0f),
            "Get(16775) 应按原版 dword 返回 float 位型 0x00000000");
        Assert(table.Get(16791) == BitConverter.SingleToInt32Bits(0.037f),
            "Get(16791) 应返回 0.037f 的位型");
        Assert(table.Get(17074) == 0, "空洞槽 17074 应取 0");
        Assert(table.Get(17119) == 0, "空洞槽 17119 应取 0");
        Assert(table.Get(17543) == 0, "越界槽 17543 应取 0");

        // ── ④ 解析语义（文法 + 三族回填，不经文件 IO）────────────
        const string grammar = "[GameServerInfo]\n" +
            "DuelDamageRate = 0x1f\n" +             // 小写 0x ⇒ 31
            "GensDamageRate = 010\n" +              // 无前导零八进制 ⇒ 10
            "CustomArenaDamageRate = 12abc\n" +     // 遇非数字即停 ⇒ 12
            "ChaosCastleDamageRate = +7\n" +        // 前导 +
            "ChaosCastleSurvivalDamageRate = 4294967295\n" + // 32 位回绕 ⇒ −1
            "IllusionTempleDamageRate = 0X1f\n" +   // 大写 X 不认 ⇒ 0
            "CastleSiegeDamageRate1 = 12.9\n" +     // 小数点截断 ⇒ 12
            "CastleSiegeDamageRate2 = abc\n" +      // 有值但无数字 ⇒ 0
            "CastleSiegeDamageRate3 =   45   \n" +  // 首尾空白
            "AddDamageSuccessRate = -5\n" +         // 负号
            "DWHPRecoveryRate = 2.5\n" +            // atof ⇒ 2.5f
            "DKHPRecoveryRate = 0.037abc\n" +       // atof 前缀 ⇒ 0.037f
            "FEHPRecoveryRate = abc\n" +            // atof 失败 ⇒ 0f
            "DWNovaDamageConstA = 0\n" +            // 截断 0 ⇒ 回填 27
            "DKNovaDamageConstB = 0.9\n" +          // 截断 0 ⇒ 回填 6
            "FENovaDamageConstC = 12.9\n";          // 截断 12（非 0）⇒ 不回填
        CharacterInfoTable grammarTable = CharacterInfoTable.Parse(grammar);
        Assert(grammarTable.DuelDamageRate == 31, $"\"0x1f\" 应为 31，实测 {grammarTable.DuelDamageRate}");
        Assert(grammarTable.GensDamageRate == 10, $"\"010\" 应为 10（非八进制），实测 {grammarTable.GensDamageRate}");
        Assert(grammarTable.CustomArenaDamageRate == 12,
            $"\"12abc\" 应为 12，实测 {grammarTable.CustomArenaDamageRate}");
        Assert(grammarTable.ChaosCastleDamageRate == 7, $"\"+7\" 应为 7，实测 {grammarTable.ChaosCastleDamageRate}");
        Assert(grammarTable.ChaosCastleSurvivalDamageRate == -1,
            $"\"4294967295\" 应回绕为 −1，实测 {grammarTable.ChaosCastleSurvivalDamageRate}");
        Assert(grammarTable.IllusionTempleDamageRate == 0,
            $"\"0X1f\" 应为 0（大写 X 不认），实测 {grammarTable.IllusionTempleDamageRate}");
        Assert(grammarTable.CastleSiegeDamageRate1 == 12,
            $"\"12.9\" 应为 12，实测 {grammarTable.CastleSiegeDamageRate1}");
        Assert(grammarTable.CastleSiegeDamageRate2 == 0,
            $"\"abc\" 应为 0，实测 {grammarTable.CastleSiegeDamageRate2}");
        Assert(grammarTable.CastleSiegeDamageRate3 == 45,
            $"空白填充的 \"45\" 应为 45，实测 {grammarTable.CastleSiegeDamageRate3}");
        Assert(grammarTable.AddDamageSuccessRate == -5,
            $"\"-5\" 应为 −5，实测 {grammarTable.AddDamageSuccessRate}");
        Assert(grammarTable.HPRecoveryRate(0) == 2.5f,
            $"\"2.5\" 应为 2.5f，实测 {grammarTable.HPRecoveryRate(0)}");
        Assert(grammarTable.HPRecoveryRate(1) == 0.037f,
            $"\"0.037abc\" 应按 atof 前缀读 0.037f，实测 {grammarTable.HPRecoveryRate(1)}");
        Assert(grammarTable.HPRecoveryRate(2) == 0f,
            $"\"abc\" 的 atof 应为 0f（不是第三参），实测 {grammarTable.HPRecoveryRate(2)}");
        Assert(grammarTable.RateFor(CharacterRateFamily.NovaDamageConstA, 0) == 27,
            $"NovaDamageConstA 给 0 ⇒ 回填 27，实测 {grammarTable.RateFor(CharacterRateFamily.NovaDamageConstA, 0)}");
        Assert(grammarTable.RateFor(CharacterRateFamily.NovaDamageConstB, 1) == 6,
            $"NovaDamageConstB 给 0.9 ⇒ 截断 0 ⇒ 回填 6，实测 {grammarTable.RateFor(CharacterRateFamily.NovaDamageConstB, 1)}");
        Assert(grammarTable.RateFor(CharacterRateFamily.NovaDamageConstC, 2) == 12,
            $"NovaDamageConstC 给 12.9 ⇒ 截断 12（不回填），实测 {grammarTable.RateFor(CharacterRateFamily.NovaDamageConstC, 2)}");
        Assert(grammarTable.LoadedKeyCount == 16,
            $"文法夹具应读 16 键，实测 {grammarTable.LoadedKeyCount}");

        // ── ⑤ 缺键语义 + 错误件 ────────────────────────────────────
        string tempDirectory = Path.Combine(Path.GetTempPath(), "gs-characterinfo-selftest-" + Environment.ProcessId);
        Directory.CreateDirectory(tempDirectory);
        string partialPath = Path.Combine(tempDirectory, "partial.ini");
        try
        {
            // 只给 6 键：3 个普通整型、1 个非 0 第三参键（SDRecoveryOnSafeZone=1 的槽缺）、
            // 1 个恢复率（其余恢复率缺 ⇒ "1.0"）、1 个逐职业列。
            File.WriteAllText(partialPath,
                "[GameServerInfo]\n" +
                "DuelDamageRate = 7\n" +
                "GensDamageRate = 8\n" +
                "DWDamageRatePvP = 100\n" +
                "DWHPRecoveryRate = 2.5\n" +
                "ALDamageRateToAL = 90\n" +
                "MaxMulShielDefenceRate = 1700\n");
            CharacterInfoTable partial = CharacterInfoTable.Load(partialPath, null, out string? partialError);
            Assert(partialError is null, "部分件装载不应报错，实测：" + partialError);
            Assert(partial.LoadedKeyCount == 6, $"部分件应读 6 键，实测 {partial.LoadedKeyCount}");
            Assert(partial.MissingKeyCount == CharacterInfoTable.SiteCount - 6,
                $"部分件落空应为 {CharacterInfoTable.SiteCount - 6}，实测 {partial.MissingKeyCount}");
            Assert(partial.MissingKeyCount > 0, "部分件 MissingKeyCount 必须 > 0");
            Assert(partial.DuelDamageRate == 7, $"部分件 DuelDamageRate 应为 7，实测 {partial.DuelDamageRate}");
            Assert(partial.MaxMulShielDefenceRate == 1700,
                $"给值时 MaxMulShielDefenceRate 应为 1700，实测 {partial.MaxMulShielDefenceRate}");
            Assert(partial.SDRecoveryOnSafeZone == 1,
                $"缺键 SDRecoveryOnSafeZone 应读第三参 1（非「未装载」哨兵），实测 {partial.SDRecoveryOnSafeZone}");
            Assert(partial.HPRecoveryRate(1) == 1f,
                $"缺键 DKHPRecoveryRate 应读第三参 \"1.0\" ⇒ 1f，实测 {partial.HPRecoveryRate(1)}");
            Assert(partial.RateFor(CharacterRateFamily.NovaDamageConstA, 3) == 1,
                "缺键 Nova 族应读 \"1.0\" ⇒ 1，实测 " + partial.RateFor(CharacterRateFamily.NovaDamageConstA, 3));
            Assert(partial.RateFor(CharacterRateFamily.DamageRatePvP, 0) == 100,
                "部分件里已列的 DW 列应按 class 序读到 100");
            Assert(partial.RateFor(CharacterRateFamily.DamageRatePvP, 1) == 0,
                "部分件里缺键的 DK 列应读第三参 0");
            Assert(partial.DamageRateTo(14, 14) == 90,
                $"ALDamageRateToAL 应按矩阵序读 90，实测 {partial.DamageRateTo(14, 14)}");

            // ── ⑥ 错误件 ────────────────────────────────────────────
            string emptyPath = Path.Combine(tempDirectory, "empty.ini");
            File.WriteAllText(emptyPath, string.Empty);
            CharacterInfoTable empty = CharacterInfoTable.Load(emptyPath, null, out string? emptyError);
            Assert(emptyError is not null, "空文件应报「未解析出任一键」");
            Assert(empty.LoadedKeyCount == 0, $"空文件应读 0 键，实测 {empty.LoadedKeyCount}");
            Assert(empty.MissingKeyCount == CharacterInfoTable.SiteCount,
                $"空文件落空应为 {CharacterInfoTable.SiteCount}，实测 {empty.MissingKeyCount}");

            string garbagePath = Path.Combine(tempDirectory, "garbage.bin");
            File.WriteAllText(garbagePath, "this is not an ini file at all\r\n\0binary-ish\r\n");
            CharacterInfoTable garbage = CharacterInfoTable.Load(garbagePath, null, out string? garbageError);
            Assert(garbageError is not null, "非 ini 文件应报「未解析出任一键」");
            Assert(garbage.LoadedKeyCount == 0, $"非 ini 文件应读 0 键，实测 {garbage.LoadedKeyCount}");

            string missingPath = Path.Combine(tempDirectory, "does-not-exist.ini");
            CharacterInfoTable missing = CharacterInfoTable.Load(missingPath, null, out string? missingError);
            Assert(missingError is not null, "缺件应报「Character.dat 缺失」");
            Assert(missing.LoadedKeyCount == 0, "缺件应读 0 键");

            // Current 不得因错误件而抛（Install 落空 ⇒ 空表）
            CharacterInfoTable.Install(empty);
            Assert(CharacterInfoTable.Current.LoadedKeyCount == 0, "安装空表后 Current 应为空表");
            Assert(CharacterInfoTable.Current.DuelDamageRate == 0, "空表读具名属性应为第三参 0");
            Assert(CharacterInfoTable.Current.HPRecoveryRate(0) == 1f, "空表读恢复率应为第三参 \"1.0\" ⇒ 1f");
            Assert(CharacterInfoTable.Current.DamageRateTo(0, 0) == 0, "空表读矩阵应为第三参 0");
        }
        finally
        {
            try
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // 复位：把部署件装回去，免得后续用例读到夹具（同 SelfTestSkillInfo 的 finally 口径）。
        CharacterInfoTable.Install(CharacterInfoTable.Load(resolved!, null, out _));
        Assert(CharacterInfoTable.Current.LoadedKeyCount == 779,
            $"复位后应回到部署件的 779 键，实测 {CharacterInfoTable.Current.LoadedKeyCount}");
        return checks;
    }
}
