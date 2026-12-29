namespace MuServer.GameServer;

/// <summary>
/// R140 · B2 装载器台架：MuunOption/MuunAddOption/MuunExchange、
/// MonsterSoulConverter/Mission、WingExchange、GoblinCombination。
/// 真实件取用户指定一键端原版 <c>SERVER\Data</c>（只读）；Goblin 只验 Enabled（原版不解析材料/配方）。
/// </summary>
internal static class SelfTestLoaderB2
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b2: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string dataRoot = Path.Combine(serverRoot, "Data");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b2"));

        MuunOptionTable muunOption = MuunOptionTable.Load(
            Path.Combine(dataRoot, "Item", "Muun - Settings", "MuunOption.xml"), log);
        Check(muunOption.GroupCount == 66 && muunOption.RowCount == 78,
            "MuunOption real XML loads 66 groups / 78 rows");
        Check(muunOption.TryGet(100, 500, out MuunOptionTable.Row muun100)
            && muun100.OptionType == 12 && muun100.MinLevel == 401 && muun100.MaxLevel == 800
            && muun100.Values.SequenceEqual([20, 10, 12, 14, 16, 18])
            && muun100.Option1ConditionType == 4 && muun100.Option1ConditionVal1 == 79
            && muun100.Option1ConditionVal2 == -1 && muun100.Option2ConditionType == 4
            && muun100.Option2ConditionVal1 == -1,
            "MuunOption group 100 row keeps Values/Condition fields");
        Check(muunOption.TryGet(0, 1, out MuunOptionTable.Row muun0) && muun0.OptionType == 2,
            "MuunOption group 0 level 1 selects Type 2");
        Check(muunOption.TryGet(100, 400, out MuunOptionTable.Row muun400) && muun400.Values[0] == 19,
            "MuunOption level 400 selects the Min1/Max400 row");
        Check(muunOption.TryGet(100, 801, out MuunOptionTable.Row muun801) && muun801.Values[0] == 21,
            "MuunOption level 801 selects the Min801/-∞ row");
        bool muunOverflow = false;
        try
        {
            MuunOptionTable parsed = MuunOptionTable.Parse("""
                <MuunOption><MuunOption>
                  <Info OptionGroup="0" OptionType="1" MinLevel="1" MaxLevel="-1" />
                  <Info OptionGroup="200" OptionType="2" MinLevel="1" MaxLevel="-1" />
                </MuunOption></MuunOption>
                """);
            muunOverflow = parsed.RowCount == 1;
        }
        catch (InvalidDataException) { muunOverflow = true; }
        Check(muunOverflow, "MuunOption group overflow drops the remaining rows (prefix kept)");

        MuunAddOptionTable muunAdd = MuunAddOptionTable.Load(
            Path.Combine(dataRoot, "Item", "Muun - Settings", "MuunAddOption.xml"), log);
        Check(muunAdd.TypeCount == 8 && muunAdd.RowCount == 10, "MuunAddOption real XML has 10 rows over 8 distinct types (duplicates append)");
        Check(muunAdd.TryGet(0, 1, out MuunAddOptionTable.Row add0)
            && add0.MinLevel == 1 && add0.MaxLevel == -1 && add0.AddOptionType == 1
            && add0.Values.All(value => value == 10),
            "MuunAddOption type 0 keeps AddOptionType/Values");

        MuunExchangeTable muunExchange = MuunExchangeTable.Load(
            Path.Combine(dataRoot, "Item", "Muun - Settings", "MuunExchange.txt"), log);
        Check(muunExchange.StoneOfEvolutionPoint == 2, "MuunExchange section 0 StoneOfEvolutionPoint=2");
        Check(muunExchange.RankRows.Count == 8 && muunExchange.RankRows[0] == new MuunExchangeTable.RankRow(1, 1, 0, 4),
            "MuunExchange section 1 rows (empty field collapses)");
        Check(muunExchange.SelectionRows.Count == 6
            && muunExchange.SelectionRows[0] == new MuunExchangeTable.SelectionRow(16, 240, 2, 0),
            "MuunExchange section 2 first row");
        Check(muunExchange.BagRows.Count == 7
            && muunExchange.BagRows[0] == new MuunExchangeTable.BagRow(0, 16, 211, 16, 411, 0, 0, 0, 0, 0, 0),
            "MuunExchange section 3 map keyed by Bag");
        bool muunExchangeBadWidth = false;
        try { _ = MuunExchangeTable.Parse("1\n1 1\nend\n"); }
        catch (InvalidDataException) { muunExchangeBadWidth = true; }
        Check(muunExchangeBadWidth, "MuunExchange rejects wrong row width");

        MonsterSoulConverterTable soul = MonsterSoulConverterTable.Load(
            Path.Combine(dataRoot, "Item", "MonsterSoulConverter", "MonsterSoulConversion.txt"), log);
        Check(soul.NumberOfPurchases == 3 && soul.Count == 5,
            "MonsterSoulConverter real file: purchases=3 / five entries");
        int itemCode = (14 << 9) | 460;
        Check(soul.TryGet(itemCode, out MonsterSoulConverterTable.Row soul460)
            && soul460.Index == 1 && soul460.Section == 14 && soul460.Type == 460 && soul460.ReqSoul == 2,
            "MonsterSoulConverter key=(Section<<9)|Type and ReqSoul");

        MonsterSoulConverterMissionTable mission = MonsterSoulConverterMissionTable.Load(
            Path.Combine(dataRoot, "Item", "MonsterSoulConverter", "MonsterSoulConversionMissionInfo.txt"),
            soul.Count, log);
        Check(mission.SectionCount == 5 && mission.RowCount == 27,
            "MonsterSoulConverterMission loads 5 sections / 27 rows");
        Check(mission.TryGetSection(1, out IReadOnlyList<MonsterSoulConverterMissionTable.Row> mission1)
            && mission1.Count == 6
            && mission1[0] == new MonsterSoulConverterMissionTable.Row(0, 33, 308, 500, 450000),
            "MonsterSoulConverterMission section 1 first row");
        Check(mission.TryGetSection(5, out IReadOnlyList<MonsterSoulConverterMissionTable.Row> mission5)
            && mission5.Count == 4,
            "MonsterSoulConverterMission section 5 has four rows");
        Check(MonsterSoulConverterMissionTable.Parse(File.ReadAllText(
                Path.Combine(dataRoot, "Item", "MonsterSoulConverter", "MonsterSoulConversionMissionInfo.txt")), 0).RowCount == 0,
            "MonsterSoulConverterMission stops when converter table is empty (native section bound)");

        WingExchangeTable wing = WingExchangeTable.Load(
            Path.Combine(dataRoot, "Item", "WingExchange.xml"), log);
        Check(wing.Enabled && wing.HeaderCount == 1 && wing.ItemCount == 15 && wing.OptionCount == 132,
            "WingExchange real XML loads Enabled + 1 header / 15 items / 132 options");
        int headerKey = (20 << 9) | 113;
        Check(wing.TryGetHeader(headerKey, out WingExchangeTable.HeaderRow header)
            && header.Id == 0 && header.GainOptionCnt == 100,
            "WingExchange header key=(20<<9)|113 GainOptionCnt=100");
        Check(wing.TryGetItems(0, out IReadOnlyList<WingExchangeTable.ItemRow> itemRows)
            && itemRows.Count == 15 && itemRows[0].Slot == 0 && itemRows[0].ItemSection == 12
            && itemRows[0].ItemType == 414 && itemRows[0].Level == 11
            && itemRows[0].Unk1 == 1 && itemRows[0].Unk2 == 1,
            "WingExchange item row keeps slot/packed item/level/unk");
        Check(wing.TryGetOptions(0, out IReadOnlyList<WingExchangeTable.OptionRow> optionRows)
            && optionRows.Count == 132 && optionRows[0].Option1 == 3 && optionRows[0].OptionLevel1 == 2
            && optionRows[0].Option2 == 6 && optionRows[0].OptionLevel2 == 2
            && optionRows[0].Option3 == -1 && optionRows[0].Option4 == -1
            && optionRows[0].OptionRate == 16666,
            "WingExchange option row keeps four option/level pairs and rate");

        GoblinCombinationTable goblin = GoblinCombinationTable.Load(
            Path.Combine(dataRoot, "Item", "GoblinCombination - Settings", "GoblinCombination.xml"), log);
        Check(goblin.Enabled, "GoblinCombination Enabled=1 (native loads only this switch)");

        Check(MuunOptionTable.Load(Path.Combine(Path.GetTempPath(), "absent-b2.xml"), log) == MuunOptionTable.Empty,
            "missing MuunOption degrades to Empty");
        Check(WingExchangeTable.Load(Path.Combine(Path.GetTempPath(), "absent-b2.xml"), log).HeaderCount == 0,
            "missing WingExchange degrades to Empty");

        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB2(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(MuunOptionTable.Current.RowCount == 78, "host LoadDataPlaneB2 installs MuunOption (78 rows)");
        Check(MuunAddOptionTable.Current.RowCount == 10, "host LoadDataPlaneB2 installs MuunAddOption (10 rows)");
        Check(MuunExchangeTable.Current.BagRows.Count == 7, "host LoadDataPlaneB2 installs MuunExchange (7 bags)");
        Check(MonsterSoulConverterTable.Current.Count == 5, "host LoadDataPlaneB2 installs MonsterSoulConverter (5 entries)");
        Check(MonsterSoulConverterMissionTable.Current.RowCount == 27, "host LoadDataPlaneB2 installs Mission (27 rows)");
        Check(WingExchangeTable.Current.OptionCount == 132, "host LoadDataPlaneB2 installs WingExchange (132 options)");
        Check(GoblinCombinationTable.Current.Enabled, "host LoadDataPlaneB2 installs GoblinCombination Enabled=1");

        MuunOptionTable.Install(MuunOptionTable.Empty);
        MuunAddOptionTable.Install(MuunAddOptionTable.Empty);
        MuunExchangeTable.Install(MuunExchangeTable.Empty);
        MonsterSoulConverterTable.Install(MonsterSoulConverterTable.Empty);
        MonsterSoulConverterMissionTable.Install(MonsterSoulConverterMissionTable.Empty);
        WingExchangeTable.Install(WingExchangeTable.Empty);
        GoblinCombinationTable.Install(GoblinCombinationTable.Empty);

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
            "loader-b2: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
