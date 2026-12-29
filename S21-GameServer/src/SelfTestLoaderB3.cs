namespace MuServer.GameServer;

/// <summary>
/// R140 · B3 装载器台架：JewelOfHarmonyType/HarmonyRefinement、PentagramOption/
/// PentagramJewelOption/PentagramJewelMixRate、ElementalItemRefinemenMixRate、ErrtelMastery。
/// 真实件取用户指定一键端原版 <c>SERVER\Data</c>（只读）；七表均装载就绪、消费缺位。
/// </summary>
internal static class SelfTestLoaderB3
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b3: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string dataRoot = Path.Combine(serverRoot, "Data");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b3"));

        JewelOfHarmonyTypeTable harmonyTypes = JewelOfHarmonyTypeTable.Load(
            Path.Combine(dataRoot, "Item", "JewelOfHarmony - Settings", "JewelOfHarmonyType.txt"), log);
        Check(harmonyTypes.Count == 85, "JewelOfHarmonyType real file loads 85 rows");
        Check(harmonyTypes.TryGetLevel(0, out int harmonyLevel0) && harmonyLevel0 == 4,
            "JewelOfHarmonyType key 0 level 4");
        Check(harmonyTypes.TryGetLevel(5644, out int harmonyMax) && harmonyMax == 4,
            "JewelOfHarmonyType max key 5644 level 4");

        HarmonyRefinementTable harmony = HarmonyRefinementTable.Load(
            Path.Combine(dataRoot, "Item", "JewelOfHarmony - Settings", "HarmonyRefinementOption.xml"), log);
        Check(harmony.Count == 44, "HarmonyRefinement real XML loads 44 distinct rows (11 per section)");
        Check(harmony.Rows(HarmonyRefinementTable.Section.Weapon).Count == 11
            && harmony.Rows(HarmonyRefinementTable.Section.Staff).Count == 11
            && harmony.Rows(HarmonyRefinementTable.Section.Armor).Count == 11
            && harmony.Rows(HarmonyRefinementTable.Section.Books).Count == 11,
            "HarmonyRefinement section counts 11 each");
        Check(harmony.OptionRate1 == 70 && harmony.OptionRate2 == 40
            && harmony.OptionRate3 == 10 && harmony.MaxBonusLevel == 5,
            "HarmonyRefinement root OptionRate1/2/3 and MaxBonusLevel");
        Check(harmony.TryGet(HarmonyRefinementTable.Section.Weapon, 1, out HarmonyRefinementTable.OptionRow weapon1)
            && weapon1.OptionRate == 50 && weapon1.LowerRate == 60 && weapon1.LowerMax == 6
            && weapon1.MediumRate == 40 && weapon1.MediumMax == 15
            && weapon1.HigherRate == 20 && weapon1.HigherMax == 29
            && weapon1.MajorRate == 10 && weapon1.MajorMax == 30 && weapon1.Formula == 1,
            "HarmonyRefinement Weapon row 1 keeps all tiers and Formula");
        Check(harmony.TryGet(HarmonyRefinementTable.Section.Staff, 1, out HarmonyRefinementTable.OptionRow staff1)
            && staff1.Formula == 0,
            "HarmonyRefinement non-Weapon Formula is not parsed (native only Weapon)");

        PentagramOptionTable pentagram = PentagramOptionTable.Load(
            Path.Combine(dataRoot, "Item", "Pentagram - Settings", "PentagramOption.xml"), log);
        Check(pentagram.PentagramCount == 26 && pentagram.ErrtelCount == 31,
            "PentagramOption real XML loads 26 Pentagram / 31 Errtel rows");
        int pentagramKey = 12 * 512 + 200;
        Check(pentagram.TryGetPentagram(pentagramKey, out PentagramOptionTable.PentagramRow penta)
            && penta.Type == 12 && penta.Index == 200 && penta.OptionNums.All(value => value == 0),
            "PentagramOption key Type*512+Index and OptionNum1..7");
        Check(pentagram.TryGetErrtel(1, out PentagramOptionTable.ErrtelRow errtel)
            && errtel.Value == 5 && errtel.Types[0] == 0 && errtel.Ranks[0] == 1
            && errtel.Levels[0] == 0 && errtel.Types[4] == -1 && errtel.Ranks[4] == -1,
            "PentagramOption Errtel 1 keeps Value and five Type/Rank/Level slots");

        PentagramJewelOptionTable jewelOption = PentagramJewelOptionTable.Load(
            Path.Combine(dataRoot, "Item", "Pentagram - Settings", "PentagramJewelOption.xml"), log);
        Check(jewelOption.Count == 82, "PentagramJewelOption real XML loads 82 records");
        Check(jewelOption.Rows[0] is { Index: 0, ItemIndex: 6365, RankNumber: 1, RankOption: 1, RankOptionRate: 10000 }
            && jewelOption.Rows[0].Values[0] == 30,
            "PentagramJewelOption first record keeps all fields and Value0");
        Check(jewelOption.TryFind(6365, 1, 1, out _), "PentagramJewelOption lookup by ItemIndex/RankNumber/RankOption");

        PentagramJewelMixRateTable mixRate = PentagramJewelMixRateTable.Load(
            Path.Combine(dataRoot, "Item", "Pentagram - Settings", "PentagramJewelMixRate.txt"), log);
        Check(mixRate.Count == 11, "PentagramJewelMixRate real file loads 11 rows");
        Check(mixRate.TryGet(0, out PentagramJewelMixRateTable.Row rate0)
            && rate0.Rates.SequenceEqual([10000, 9000, 8000, 8000, 8000]),
            "PentagramJewelMixRate index 0 keeps MixRate0..4");
        // Native loader consumes tokens, not lines: section and records can share a line,
        // and a six-token record may span lines. Duplicate keys retain the first record.
        PentagramJewelMixRateTable streamed = PentagramJewelMixRateTable.Parse(
            "0 7 1 2\n// split record\n3 4 5 7 9 9 9 9 9 end\n0 8 6 7 8 9 10 end");
        Check(streamed.Count == 2 && streamed.TryGet(7, out var split)
            && split.Rates.SequenceEqual([1, 2, 3, 4, 5]),
            "PentagramJewelMixRate accepts packed/split records and retains first duplicate");
        Check(streamed.TryGet(8, out var second) && second.Rates.SequenceEqual([6, 7, 8, 9, 10]),
            "PentagramJewelMixRate resumes section reader after end");
        Check(PentagramJewelMixRateTable.Parse("1 2 3 end").Count == 0,
            "PentagramJewelMixRate ignores nonzero section tokens (not an arbitrary latch)");
        bool incomplete = false;
        try { _ = PentagramJewelMixRateTable.Parse("0 1 2 3 4 5"); }
        catch (InvalidDataException) { incomplete = true; }
        Check(incomplete, "PentagramJewelMixRate rejects truncated record");

        ElementalItemRefinemenMixRateTable elemental = ElementalItemRefinemenMixRateTable.Load(
            Path.Combine(dataRoot, "Item", "ElementalItemRefinemen - Settings", "ElementalItemRefinemenMixRate.xml"),
            log);
        Check(elemental.RankCount == 5 && elemental.LevelCount == 10
            && elemental.SpecialCount == 8 && elemental.ErrtelCount == 4 && elemental.SpecialEnabled,
            "ElementalItemRefinemenMixRate loads rank5/level10/special8/errtel4 and Enabled");
        Check(elemental.TryGetRank(0, out ElementalItemRefinemenMixRateTable.RankRow rank0)
            && rank0.Money == 0 && rank0.MaxRank == 5,
            "ElementalMixRank MaxRank 3 is promoted to native 5");
        Check(elemental.TryGetLevel(0, out ElementalItemRefinemenMixRateTable.LevelRow level0)
            && level0.Money == 100000
            && level0.Runes.SequenceEqual([1, 1, 3, 5, 0])
            && level0.Rates.SequenceEqual([100, 100, 100, 100, 0]),
            "ElementalMixLevel 0 keeps Rune[5]/Rate[5]");
        Check(elemental.ErrtelRates[0] == new ElementalItemRefinemenMixRateTable.ErrtelRow(6365, 4000),
            "ElementalMix ErrtelRate first pair 6365/4000");

        ErrtelMasteryTable errtelMastery = ErrtelMasteryTable.Load(
            Path.Combine(dataRoot, "Item", "Pentagram - Settings", "ErrtelMastery.xml"), log);
        Check(errtelMastery.RateCount == 4 && errtelMastery.OptionCount == 2,
            "ErrtelMastery real XML loads 4 rates / 2 options");
        int errtelKey = 505 + (12 << 9);
        Check(errtelMastery.TryGetRate(errtelKey, out ErrtelMasteryTable.RateRow rateRow)
            && rateRow.Section == 12 && rateRow.Type == 505
            && rateRow.Indexes.SequenceEqual([0, 1, -1]) && rateRow.Rates.SequenceEqual([500000, 500000, -1]),
            "ErrtelMastery rate key Type+(Section<<9)");
        Check(errtelMastery.TryGetOption(0, out ErrtelMasteryTable.OptionRow optionRow)
            && optionRow.IndexA[0] == 0 && optionRow.ValueA[0] == 40
            && optionRow.IndexB[0] == -1 && optionRow.ValueB[0] == -1
            && optionRow.IndexA[2] == 2 && optionRow.ValueA[2] == 60
            && optionRow.IndexB[2] == 5 && optionRow.ValueB[2] == 100,
            "ErrtelMastery option 0 keeps IndexA/B and values");

        Check(JewelOfHarmonyTypeTable.Load(Path.Combine(Path.GetTempPath(), "absent-b3.txt"), log) == JewelOfHarmonyTypeTable.Empty,
            "missing JewelOfHarmonyType degrades to Empty");
        Check(HarmonyRefinementTable.Load(Path.Combine(Path.GetTempPath(), "absent-b3.xml"), log).Count == 0,
            "missing HarmonyRefinement degrades to Empty");

        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB3(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(JewelOfHarmonyTypeTable.Current.Count == 85, "host LoadDataPlaneB3 installs JewelOfHarmonyType (85)");
        Check(HarmonyRefinementTable.Current.Count == 44, "host LoadDataPlaneB3 installs HarmonyRefinement (44)");
        Check(PentagramOptionTable.Current.PentagramCount == 26 && PentagramOptionTable.Current.ErrtelCount == 31,
            "host LoadDataPlaneB3 installs PentagramOption (26/31)");
        Check(PentagramJewelOptionTable.Current.Count == 82, "host LoadDataPlaneB3 installs PentagramJewelOption (82)");
        Check(PentagramJewelMixRateTable.Current.Count == 11, "host LoadDataPlaneB3 installs PentagramJewelMixRate (11)");
        Check(ElementalItemRefinemenMixRateTable.Current.ErrtelCount == 4,
            "host LoadDataPlaneB3 installs ElementalItemRefinemenMixRate (4 errtel rates)");
        Check(ErrtelMasteryTable.Current.RateCount == 4, "host LoadDataPlaneB3 installs ErrtelMastery (4 rates)");

        JewelOfHarmonyTypeTable.Install(JewelOfHarmonyTypeTable.Empty);
        HarmonyRefinementTable.Install(HarmonyRefinementTable.Empty);
        PentagramOptionTable.Install(PentagramOptionTable.Empty);
        PentagramJewelOptionTable.Install(PentagramJewelOptionTable.Empty);
        PentagramJewelMixRateTable.Install(PentagramJewelMixRateTable.Empty);
        ElementalItemRefinemenMixRateTable.Install(ElementalItemRefinemenMixRateTable.Empty);
        ErrtelMasteryTable.Install(ErrtelMasteryTable.Empty);

        return checks;
    }

    private static string FindOriginalServerRoot()
    {
        string? env = Environment.GetEnvironmentVariable("S21_ORIGINAL_SERVER_ROOT");
        string[] candidates =
        [
            env ?? string.Empty,
            @"E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER",
            @"E:\MU单机\S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026",
        ];
        foreach (string candidate in candidates)
        {
            if (candidate.Length == 0) { continue; }
            if (File.Exists(Path.Combine(candidate, "GameServer", "DATA", "GameServerInfo - Path.dat"))
                && Directory.Exists(Path.Combine(candidate, "Data")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "loader-b3: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
