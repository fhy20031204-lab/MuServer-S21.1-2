namespace MuServer.GameServer;

/// <summary>R140 · B3b 台架：ElementalUpdrade 六节 + 重复属性容错归一。</summary>
internal static class SelfTestLoaderB3b
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b3b: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string dataRoot = Path.Combine(serverRoot, "Data");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b3b"));

        string normalized = ElementalUpdradeTable.CollapseDuplicateAttributes("<X A=\"1\" A=\"2\" B=\"3\"/>");
        Check(normalized.Contains("A=\"1\"") && !normalized.Contains("A=\"2\"") && normalized.Contains("B=\"3\""),
            "duplicate XML attributes keep the first value (native tolerant parser)");

        ElementalUpdradeTable table = ElementalUpdradeTable.Load(
            Path.Combine(dataRoot, "Item", "ElementalItemRefinemen - Settings", "ElementalUpgrade.xml"), log);
        Check(table.LevelCount == 16 && table.Level(11) == 80 && table.Level(15) == 100,
            "ElementalUpdrade root Level0..15 loads (Level11=80 / Level15=100)");
        Check(table.PentagramMixCount == 10 && table.ErrtelMixCount == 4,
            "ElementalUpdrade Mix tables load 10 pentagram / 4 errtel rows");
        int pentagramKey = 212 + (12 << 9);
        Check(table.TryGetPentagramMix(pentagramKey, out ElementalUpdradeTable.MixRow pentaMix)
            && pentaMix.MainMasteryGrade == 0 && pentaMix.ResultIndex == 503
            && pentaMix.MaterialTypes[1] == 14 && pentaMix.MaterialIndexes[1] == 13
            && pentaMix.MaterialDurations[1] == 30
            && pentaMix.ElementMaintenance == 1 && pentaMix.ErtelSlotMaintenance == 1,
            "ElementalUpdrade pentagram mix key MainIndex+(MainType<<9) and 88B fields");
        int errtelMixKey = 221 + (12 << 9);
        Check(table.TryGetErrtelMix(errtelMixKey, out ElementalUpdradeTable.MixRow errtelMix)
            && errtelMix.ResultIndex == 505,
            "ElementalUpdrade errtel mix row 221/12");
        Check(table.ErrtelInfoCount == 6
            && table.TryGetErrtelInfo(1, out ElementalUpdradeTable.ErrtelInfoRow rank1)
            && rank1.MasteryGrade == 0 && rank1.Levels[6] == 70 && rank1.Levels[10] == 100,
            "ElementalUpdrade ErrtelInfo keyed by Rank (Level[11])");
        Check(table.ErrtelLevelUpCount == 10
            && table.TryGetErrtelLevelUpRate(0, out ElementalUpdradeTable.LevelUpRateRow errtel0)
            && errtel0.Rate == 65 && errtel0.ElementalRune == 1
            && table.TryGetErrtelLevelUpRate(9, out ElementalUpdradeTable.LevelUpRateRow errtel9)
            && errtel9.Rate == 30 && errtel9.ElementalRune == 9,
            "ElementalUpdrade Errtel LevelUpInfo expands Level0..9");
        Check(table.ElementalLevelUpCount == 10
            && table.TryGetElementalLevelUpRate(0, out ElementalUpdradeTable.LevelUpRateRow elemental0)
            && elemental0.Rate == 65 && elemental0.ElementalRune == 1
            && table.TryGetElementalLevelUpRate(9, out ElementalUpdradeTable.LevelUpRateRow elemental9)
            && elemental9.Rate == 40 && elemental9.ElementalRune == 5,
            "ElementalUpdrade Elemental LevelUpInfo expands Level0..9");
        int elementalKey = 505 + (12 << 9);
        Check(table.ElementalInfoCount == 4
            && table.TryGetElementalInfo(elementalKey, out ElementalUpdradeTable.ElementalInfoRow info)
            && info.Index == 12 && info.Type == 505 && info.OptionIndex == 0,
            "ElementalUpdrade ElementalInfo key Type+(Index<<9)");

        Check(ElementalUpdradeTable.Load(Path.Combine(Path.GetTempPath(), "absent-b3b.xml"), log) == ElementalUpdradeTable.Empty,
            "missing ElementalUpdrade degrades to Empty");

        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB3b(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(ElementalUpdradeTable.Current.PentagramMixCount == 10
            && ElementalUpdradeTable.Current.ErrtelMixCount == 4
            && ElementalUpdradeTable.Current.LevelCount == 16,
            "host LoadDataPlaneB3b installs ElementalUpdrade (16 levels / 10+4 mixes)");

        ElementalUpdradeTable.Install(ElementalUpdradeTable.Empty);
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
            "loader-b3b: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
