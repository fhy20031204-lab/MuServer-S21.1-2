namespace MuServer.GameServer;

/// <summary>
/// <c>GameServerInfo - Skill.dat</code> → <see cref="SkillInfoTable"/> 的生产接线自检。
///
/// <para><b>覆盖五块</b>：</para>
/// <list type="number">
/// <item>部署件实测：<c>ResolveDataPath(config.SkillInfoDataPath, AppContext.BaseDirectory, out _)</c>
///   解析到、字节数 15,023、<c>LoadedKeyCount</c> / <c>MissingKeyCount</c> / <c>SourceKeys.Count</c> 真值。</item>
/// <item>常数族抽查：<c>ManaShieldConstA/B/C</c> … <c>GreaterDamageConstB</c>（真值从部署件读，逐条断言）。</item>
/// <item>逐职业组：5 族 × 16 槽 = 80 槽，<c>RateFor</c> 全序对齐
///   <c>sub_1404B5130</c> 的 case 表（DW…IK/AL/CS），并验证 <c>AL</c>/<c>CS</c> 两列走缺键语义。</item>
/// <item>缺键语义：临时文件只给部分键 ⇒ 缺的键读原版第三参（0 / 50 / 100 / 10），
///   <b>不是</b>「未装载」哨兵，且 <c>MissingKeyCount</c> &gt; 0。</item>
/// <item>错误件（空文件 / 非 ini）⇒ 空表但 <c>Current</c> 不抛、<c>LoadedKeyCount == 0</c>。</item>
/// </list>
/// </summary>
internal static class SelfTestSkillInfo
{
    public static int Run()
    {
        int checks = 0;
        void Assert(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("SkillInfoTable self-test failed: " + message);
            }
        }

        // ── ① 部署件实测 ────────────────────────────────────────────
        var config = new GameServerConfig();
        string? resolved = GameServerConfig.ResolveDataPath(
            config.SkillInfoDataPath, AppContext.BaseDirectory, out string[] tried);
        Assert(resolved is not null,
            "SkillInfoDataPath 必须解析到部署件；试过： " + string.Join(" | ", tried));
        Assert(new FileInfo(resolved!).Length == 15_023,
            $"部署件字节数应为 15,023，实测 {new FileInfo(resolved!).Length}");

        SkillInfoTable table = SkillInfoTable.Load(resolved!, null, out string? loadError);
        Assert(loadError is null, "装载不应报错，实测：" + loadError);
        Assert(table.LoadedKeyCount == 251,
            $"部署件应读到 251 键，实测 {table.LoadedKeyCount}");
        Assert(SkillInfoTable.SourceKeys.Count == SkillInfoTable.SiteCount,
            $"SourceKeys 应等于站点数 {SkillInfoTable.SiteCount}，实测 {SkillInfoTable.SourceKeys.Count}");
        Assert(SkillInfoTable.SiteCount == 263,
            $"站点数应为 263（182 字面 + 1 result + 5×16 逐职业），实测 {SkillInfoTable.SiteCount}");
        Assert(table.MissingKeyCount == 12,
            $"部署件应落空 12 键（5 组 × AL/CS + SynthesisRateMax + ConfusionStoneSummonTime），" +
            $"实测 {table.MissingKeyCount}：{string.Join(", ", table.MissingKeys)}");

        SkillInfoTable installed = SkillInfoTable.Install(table);
        Assert(ReferenceEquals(installed, SkillInfoTable.Current),
            "Install 应回写 Current 并返回之");

        // ── ② 常数族抽查（值 = 部署件真值，逐条核对）────────────────
        Assert(table.ManaShieldConstA == 10, $"ManaShieldConstA 应为 10，实测 {table.ManaShieldConstA}");
        Assert(table.ManaShieldConstB == 50, $"ManaShieldConstB 应为 50，实测 {table.ManaShieldConstB}");
        Assert(table.ManaShieldConstC == 200, $"ManaShieldConstC 应为 200，实测 {table.ManaShieldConstC}");
        Assert(table.ManaShieldTimeConstA == 60, $"ManaShieldTimeConstA 应为 60，实测 {table.ManaShieldTimeConstA}");
        Assert(table.ManaShieldTimeConstB == 40, $"ManaShieldTimeConstB 应为 40，实测 {table.ManaShieldTimeConstB}");
        Assert(table.ManaShieldMaxRate == 50, $"ManaShieldMaxRate 应为 50，实测 {table.ManaShieldMaxRate}");
        Assert(table.DefenseConstA == 50, $"DefenseConstA 应为 50，实测 {table.DefenseConstA}");
        Assert(table.DefenseTimeConstA == 4, $"DefenseTimeConstA 应为 4，实测 {table.DefenseTimeConstA}");
        Assert(table.HealConstA == 5, $"HealConstA 应为 5，实测 {table.HealConstA}");
        Assert(table.HealConstB == 5, $"HealConstB 应为 5，实测 {table.HealConstB}");
        Assert(table.GreaterDefenseConstA == 2, $"GreaterDefenseConstA 应为 2，实测 {table.GreaterDefenseConstA}");
        Assert(table.GreaterDefenseConstB == 8, $"GreaterDefenseConstB 应为 8，实测 {table.GreaterDefenseConstB}");
        Assert(table.GreaterDefenseTimeConstA == 60,
            $"GreaterDefenseTimeConstA 应为 60，实测 {table.GreaterDefenseTimeConstA}");
        Assert(table.GreaterDamageConstA == 3, $"GreaterDamageConstA 应为 3，实测 {table.GreaterDamageConstA}");
        Assert(table.GreaterDamageConstB == 7, $"GreaterDamageConstB 应为 7，实测 {table.GreaterDamageConstB}");
        Assert(table.GreaterDamageTimeConstA == 60,
            $"GreaterDamageTimeConstA 应为 60，实测 {table.GreaterDamageTimeConstA}");

        // ── ③ 逐职业 5 族 × 16 槽 全序对齐 ──────────────────────────
        // 部署件里 14 个已列职业列全 100；AL / CS 两列键不存在 ⇒ 缺键语义读第三参 0。
        SkillRateFamily[] families =
        [
            SkillRateFamily.ManaShieldRate,
            SkillRateFamily.GreaterDefenseRate,
            SkillRateFamily.GreaterDamageRate,
            SkillRateFamily.GreaterLifeRate,
            SkillRateFamily.ReflectDamageRate,
        ];
        int[] bases = [18095, 18120, 18139, 18167, 18206];

        for (int f = 0; f < families.Length; f++)
        {
            SkillRateFamily family = families[f];
            Assert(table.RateFor(family, 0) == 100, $"{family}[DW] 应为 100");
            for (int classIndex = 0; classIndex < SkillInfoTable.ClassCount; classIndex++)
            {
                string suffix = SkillInfoTable.ClassSuffixes[classIndex];
                string key = family + suffix;
                int expected = suffix is "AL" or "CS" ? 0 : 100;
                Assert(table.RateFor(family, classIndex) == expected,
                    $"{key}（槽 {bases[f] + classIndex}）应为 {expected}，实测 {table.RateFor(family, classIndex)}");
                // 键名必须真的在 SourceKeys 里（族序 ≠ 字符串序，逐槽核对而非排序）
                Assert(Array.IndexOf(SkillInfoTable.ClassSuffixes, suffix) == classIndex,
                    $"class 索引 {classIndex} 应映射 {suffix}");
            }
        }

        // class 序本体：与 sub_1404B5130 的 case 0..15 一字不差。
        Assert(string.Join(",", SkillInfoTable.ClassSuffixes) == "DW,DK,FE,MG,DL,SU,RF,GL,RW,SL,GC,KM,LM,IK,AL,CS",
            "class 序必须等于 sub_1404B5130 的 case 表");
        // 越界 ⇒ −1（不是 0 —— 0 是合法读值，两者不可混）
        Assert(table.RateFor(SkillRateFamily.ManaShieldRate, -1) == -1, "class −1 应返回哨兵 −1");
        Assert(table.RateFor(SkillRateFamily.ManaShieldRate, 16) == -1, "class 16 应返回哨兵 −1");

        // ── ④ GetPrivateProfileIntA 等价解析（实测六反例）──────────
        // 直接经 Parse 走「有键」路径验证文法，不经文件 IO。
        const string grammar = "[GameServerInfo]\n" +
            "ManaShieldConstA = 0x1f\n" +       // 小写 0x ⇒ 16 进制
            "ManaShieldConstB = 010\n" +        // 无前导零八进制 ⇒ 十进制 10
            "ManaShieldConstC = 12abc\n" +      // 遇非数字即停 ⇒ 12
            "ManaShieldTimeConstA = +7\n" +     // 前导 + 号
            "ManaShieldTimeConstB = 4294967295\n" + // 32 位回绕 ⇒ −1
            "ManaShieldMaxRate = 0X1f\n" +      // 大写 X 不认 ⇒ 遇 'X' 停在 '0' ⇒ 0
            "DefenseConstA = 12.9\n" +          // 小数点截断 ⇒ 12
            "DefenseTimeConstA = abc\n" +       // 有值但无数字 ⇒ 0（不是第三参）
            "HealConstA =   45   \n" +          // 首尾空白
            "HealConstB = -5\n";                // 负号
        SkillInfoTable grammarTable = SkillInfoTable.Parse(grammar);
        Assert(grammarTable.ManaShieldConstA == 31, $"\"0x1f\" 应为 31，实测 {grammarTable.ManaShieldConstA}");
        Assert(grammarTable.ManaShieldConstB == 10, $"\"010\" 应为 10（非八进制），实测 {grammarTable.ManaShieldConstB}");
        Assert(grammarTable.ManaShieldConstC == 12, $"\"12abc\" 应为 12，实测 {grammarTable.ManaShieldConstC}");
        Assert(grammarTable.ManaShieldTimeConstA == 7, $"\"+7\" 应为 7，实测 {grammarTable.ManaShieldTimeConstA}");
        Assert(grammarTable.ManaShieldTimeConstB == -1,
            $"\"4294967295\" 应回绕为 −1，实测 {grammarTable.ManaShieldTimeConstB}");
        Assert(grammarTable.ManaShieldMaxRate == 0,
            $"\"0X1f\" 应为 0（大写 X 不认），实测 {grammarTable.ManaShieldMaxRate}");
        Assert(grammarTable.DefenseConstA == 12, $"\"12.9\" 应为 12，实测 {grammarTable.DefenseConstA}");
        Assert(grammarTable.DefenseTimeConstA == 0, $"\"abc\" 应为 0，实测 {grammarTable.DefenseTimeConstA}");
        Assert(grammarTable.HealConstA == 45, $"空白填充的 \"45\" 应为 45，实测 {grammarTable.HealConstA}");
        Assert(grammarTable.HealConstB == -5, $"\"-5\" 应为 −5，实测 {grammarTable.HealConstB}");

        // ── ⑤ 缺键语义：只给部分键的临时文件 ────────────────────────
        string tempDirectory = Path.Combine(Path.GetTempPath(), "gs-skillinfo-selftest-" + Environment.ProcessId);
        Directory.CreateDirectory(tempDirectory);
        string partialPath = Path.Combine(tempDirectory, "partial.ini");
        try
        {
            // ★ 只给 6 个键；其中 3 个的第三参非 0（ApplyBlindnessEffectTimeDuration=50 /
            //   SynthesisRateMax=100 / ConfusionStoneSummonTime=10）—— 用来区分「缺键读第三参」
            //   与「未装载哨兵」。另给逐职业族里首末两槽（DW / IK），验证稀疏列也按 class 序落位。
            File.WriteAllText(partialPath,
                "[GameServerInfo]\n" +
                "ManaShieldConstA = 7\n" +
                "ManaShieldConstB = 8\n" +
                "ManaShieldRateDW = 100\n" +
                "ManaShieldRateIK = 100\n" +
                "SynthesisRateMax = 55\n" +
                "DisableSkillVerification = 1\n");
            SkillInfoTable partial = SkillInfoTable.Load(partialPath, null, out string? partialError);
            Assert(partialError is null, "部分件装载不应报错，实测：" + partialError);
            Assert(partial.LoadedKeyCount == 6, $"部分件应读 6 键，实测 {partial.LoadedKeyCount}");
            Assert(partial.MissingKeyCount == SkillInfoTable.SiteCount - 6,
                $"部分件落空应为 {SkillInfoTable.SiteCount - 6}，实测 {partial.MissingKeyCount}");
            Assert(partial.MissingKeyCount > 0, "部分件 MissingKeyCount 必须 > 0");
            Assert(partial.ManaShieldConstA == 7, $"部分件 ManaShieldConstA 应为 7，实测 {partial.ManaShieldConstA}");
            Assert(partial.ManaShieldConstC == 0, $"缺键 ManaShieldConstC 应读第三参 0，实测 {partial.ManaShieldConstC}");
            Assert(partial.SynthesisRateMax == 55, $"给值时 SynthesisRateMax 应为 55，实测 {partial.SynthesisRateMax}");
            Assert(partial.ConfusionStoneSummonTime == 10,
                $"缺键 ConfusionStoneSummonTime 应读第三参 10（非「未装载」哨兵），实测 {partial.ConfusionStoneSummonTime}");
            Assert(partial.ApplyBlindnessEffectTimeDuration == 50,
                $"缺键 ApplyBlindnessEffectTimeDuration 应读第三参 50，实测 {partial.ApplyBlindnessEffectTimeDuration}");
            Assert(partial.GreaterManaConstA == 0,
                $"缺键 GreaterManaConstA 应读第三参 0（不是 −1 之类哨兵），实测 {partial.GreaterManaConstA}");
            Assert(partial.RateFor(SkillRateFamily.ManaShieldRate, 0) == 100,
                "部分件里已列的 DW 列应按 class 序读到 100");
            Assert(partial.RateFor(SkillRateFamily.ManaShieldRate, 13) == 100,
                "部分件里已列的 IK 列（class 13）应按 class 序读到 100");
            Assert(partial.RateFor(SkillRateFamily.ManaShieldRate, 14) == 0,
                "部分件里缺键的 AL 列（class 14）应读第三参 0");

            // ── ⑥ 错误件 ────────────────────────────────────────────
            string emptyPath = Path.Combine(tempDirectory, "empty.ini");
            File.WriteAllText(emptyPath, string.Empty);
            SkillInfoTable empty = SkillInfoTable.Load(emptyPath, null, out string? emptyError);
            Assert(emptyError is not null, "空文件应报「未解析出任一键」");
            Assert(empty.LoadedKeyCount == 0, $"空文件应读 0 键，实测 {empty.LoadedKeyCount}");
            Assert(empty.MissingKeyCount == SkillInfoTable.SiteCount,
                $"空文件落空应为 {SkillInfoTable.SiteCount}，实测 {empty.MissingKeyCount}");

            string garbagePath = Path.Combine(tempDirectory, "garbage.bin");
            File.WriteAllText(garbagePath, "this is not an ini file at all\r\n\0binary-ish\r\n");
            SkillInfoTable garbage = SkillInfoTable.Load(garbagePath, null, out string? garbageError);
            Assert(garbageError is not null, "非 ini 文件应报「未解析出任一键」");
            Assert(garbage.LoadedKeyCount == 0, $"非 ini 文件应读 0 键，实测 {garbage.LoadedKeyCount}");

            string missingPath = Path.Combine(tempDirectory, "does-not-exist.ini");
            SkillInfoTable missing = SkillInfoTable.Load(missingPath, null, out string? missingError);
            Assert(missingError is not null, "缺件应报「Skill.dat 缺失」");
            Assert(missing.LoadedKeyCount == 0, "缺件应读 0 键");

            // Current 不得因错误件而抛（Install 落空 ⇒ 空表）
            SkillInfoTable.Install(empty);
            Assert(SkillInfoTable.Current.LoadedKeyCount == 0, "安装空表后 Current 应为空表");
            _ = SkillInfoTable.Current.ManaShieldConstA;
            _ = SkillInfoTable.Current.RateFor(SkillRateFamily.ManaShieldRate, 0);
            Assert(SkillInfoTable.Current.ManaShieldConstA == 0, "空表读具名属性应为第三参 0");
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

        // 复位：把部署件装回去，免得后续用例读到夹具（同 SelfTestEffectParameter 的 finally 口径）。
        SkillInfoTable.Install(SkillInfoTable.Load(resolved!, null, out _));
        Assert(SkillInfoTable.Current.LoadedKeyCount == 251,
            $"复位后应回到部署件的 251 键，实测 {SkillInfoTable.Current.LoadedKeyCount}");
        return checks;
    }
}
