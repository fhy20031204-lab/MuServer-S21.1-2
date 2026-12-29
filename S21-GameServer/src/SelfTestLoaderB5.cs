namespace MuServer.GameServer;

/// <summary>R140 · B5 台架：翼属性 + 耳环 + Guardian 两表 + Artifact + 收集 + WingCore + LegendaryItem。</summary>
internal static class SelfTestLoaderB5
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b5: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string itemRoot = Path.Combine(serverRoot, "Data", "Item");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b5"));

        WingAttributeTable wing = WingAttributeTable.Load(Path.Combine(itemRoot, "WingAttribute.txt"), log);
        Check(wing.MixCount == 15 && wing.OptionRowCount == 7,
            "WingAttribute loads 15 mix rows / 7 option rows");
        Check(wing.TryGetMix(0, out WingAttributeTable.MixRow mix0)
            && mix0 == new WingAttributeTable.MixRow(0, 5000, 1000000, 1)
            && wing.MixMoneyRates[0] == 1000000 && wing.MixMoneyRates[1] == 1 && wing.MixMoneyRates[11] == 90,
            "WingAttribute section0 map and section1 12-int globals");
        Check(wing.Option[0] == 0 && wing.Option[1] == 10000 && wing.Option[17] == 193
            && wing.OptionRows[0].Index == 0 && wing.OptionRows[0].OptionRate == 8000
            && wing.OptionRows[0].Values[15] == 170,
            "WingAttribute section2 overwrite globals and section3 72B vector");
        Check(WingAttributeTable.Load(Path.Combine(Path.GetTempPath(), "absent-b5.txt"), log)
            == WingAttributeTable.Empty, "missing WingAttribute degrades to Empty");

        EarringSystemTable earring = EarringSystemTable.Load(
            Path.Combine(itemRoot, "EarringItemOption.txt"), log);
        Check(earring.OptionCount == 16 && earring.BonusCount == 8 && earring.ExtraCount == 69
            && earring.ProbabilityCount == 15,
            "EarringSystem loads 16 options / 8 bonus / 69 extra / 15 probabilities");
        Check(earring.Season.Season == 1 && earring.Season.Rates.SequenceEqual([7000, 2000, 1000, 0, 0]),
            "EarringSystem section0 Season/rate globals");
        Check(earring.TryGetOption(6593, out EarringSystemTable.OptionRow earringOption)
            && earringOption.Group == 0 && earringOption.Indexes[0] == 19
            && earringOption.Values[0] == 1 && earringOption.Rates[0] == 2000,
            "EarringSystem section1 map key Index and five triples");
        Check(earring.Bonus[0].Group == 0 && earring.Bonus[0].Indexes.SequenceEqual([21, 24, -1])
            && earring.Bonus[0].Values.SequenceEqual([7, 2, -1])
            && earring.Extra[0] == new EarringSystemTable.ExtraRow(0, 0, 200)
            && earring.TryGetProbability(0, out EarringSystemTable.ProbabilityRow probability)
            && probability == new EarringSystemTable.ProbabilityRow(0, 60, 1, 1000000),
            "EarringSystem section2/3 vectors and section4 map");

        GuardianMixTable mix = GuardianMixTable.Load(
            Path.Combine(itemRoot, "Guardian - Settings", "GuardianMix.txt"), log);
        Check(mix.Section0Count == 2 && mix.Section1Count == 1 && mix.LevelCount == 15
            && mix.Section3Count == 7 && mix.Section4Count == 55 && mix.Section5Count == 6
            && mix.Section6Count == 2 && mix.Section7RecordCount == 2,
            "GuardianMix loads 90 rows across eight sections");
        Check(mix.TryGetSection0(0, out GuardianMixTable.MainRow main0)
            && main0.MainSection == 13 && main0.MainType == 31 && main0.MainLevel == 0
            && main0.MaterialSections[0] == 14 && main0.MaterialTypes[0] == 13
            && main0.MaterialDurabilities[0] == 5 && main0.MaterialSections[4] == -1
            && main0.ReqMoney == 5000000 && main0.MixSuccessRate == 500000
            && main0.ResultSection == 13 && main0.ResultType == 4 && main0.ResultDurability == 0,
            "GuardianMix section0 25-column record");
        Check(mix.TryGetLevel(0, out GuardianMixTable.LevelRow level0)
            && level0.MaterialSections[0] == 14 && level0.MaterialTypes[0] == 467
            && level0.ReqMoney == 150000 && level0.MixSuccessRate == 700000 && level0.FailType == 0,
            "GuardianMix section2 level 0 19-column record");
        Check(mix.TryGetSection3(1, out GuardianMixTable.FourRow section3)
            && section3 == new GuardianMixTable.FourRow(1, 14, 470, 1)
            && mix.TryGetSection5(2, out GuardianMixTable.FourRow section5)
            && section5 == new GuardianMixTable.FourRow(2, 12, 484, 1000)
            && mix.TryGetSection7(1, out IReadOnlyList<GuardianMixTable.FourRow> section7)
            && section7.Count == 2 && section7[0] == new GuardianMixTable.FourRow(1, 20, 248, 900000),
            "GuardianMix section3/5 maps and section7 append");

        GuardianOptionTable guardianOption = GuardianOptionTable.Load(
            Path.Combine(itemRoot, "Guardian - Settings", "GuardianOption.txt"), log);
        Check(guardianOption.KnownIndexCount == 5 && guardianOption.KnownTypeCount == 5
            && guardianOption.IndexRowRecordCount == 35 && guardianOption.TypeRowRecordCount == 35,
            "GuardianOption loads 5/5 known indexes and 35/35 rows");
        Check(guardianOption.OptionRates.SequenceEqual([7000, 2000, 1000, 0])
            && guardianOption.ContainsIndex(0) && guardianOption.ContainsType(0),
            "GuardianOption section0/2/3 globals and known-index maps");
        Check(guardianOption.TryGetIndexRows(1, out IReadOnlyList<GuardianOptionTable.IndexRow> indexRows)
            && indexRows[0] == new GuardianOptionTable.IndexRow(1, 0, 0, 0, -1)
            && guardianOption.TryGetTypeRows(1, out IReadOnlyList<GuardianOptionTable.TypeRow> typeRows)
            && typeRows[0] == new GuardianOptionTable.TypeRow(1, 0, 0, 5, 0, 2, 7, 0),
            "GuardianOption section1/4 map key GuardianID append");

        ArtifactSystemTable artifact = ArtifactSystemTable.Load(
            Path.Combine(itemRoot, "ArtifactSystem - Settings", "ArtifactSystem.xml"), log);
        Check(artifact.GroupCount == 1 && artifact.ItemInfoCount == 7 && artifact.OptionRateCount == 7
            && artifact.ItemOptionCount == 31 && artifact.OptionListCount == 34
            && artifact.LevelUpCount == 15 && artifact.GradeUpCount == 8 && artifact.GradeUpEnabled,
            "ArtifactSystem loads seven sections (1/7/7/31/34/15/8, Enabled=1)");
        Check(artifact.TryGetGroup(0, out ArtifactSystemTable.GroupRow group)
            && group.FullBonusOptionGroup == 28 && group.ItemCode == 95 + (20 << 9)
            && group.InventorySlotInfo == "spider_slot" && group.ShapesLevelInfo == "spider_artifact"
            && group.GfxMsgId == 6084,
            "ArtifactSystem group 0 lowercased file names and iGroup<<9|iIndex");
        Check(artifact.TryGetItemInfo(96 + (20 << 9), out ArtifactSystemTable.ItemInfoRow itemInfo)
            && itemInfo.Group == 0 && itemInfo.Level == 1 && itemInfo.Color == 1
            && itemInfo.Rate == 217120 && itemInfo.IsBonusItem == 1,
            "ArtifactSystem ArtifactItemInfo key iGroup<<9|iIndex");
        Check(artifact.ItemOptions.TryGetValue(0, out List<ArtifactSystemTable.OptionRow>? optionRows)
            && optionRows.Count == 31 && optionRows[0].OptionIndex == 1
            && optionRows[0].Unk1 == 0 && optionRows[0].Rate == 300000,
            "ArtifactSystem ArtifactItemOptionInfo per-Group vector");
        Check(artifact.OptionRates.TryGetValue(0, out List<ArtifactSystemTable.OptionRateRow>? rateRows)
            && rateRows.Count == 7 && rateRows[0].Level == 1 && rateRows[0].Rate1 == 100
            && rateRows[0].Rate2 == 40 && rateRows[0].Rate3 == 20,
            "ArtifactSystem ArtifactItemOptionRateInfo RateOption1..3");
        Check(artifact.TryGetOptionList(1, out ArtifactSystemTable.OptionListRow optionList)
            && optionList.Index == 1 && optionList.Levels[0] == 1 && optionList.Levels[9] == 10
            && optionList.Rates[0] == 18000 && optionList.Rates[9] == 2000 && optionList.FormulaId == 1,
            "ArtifactSystem ArtifactOptionList OptionLevel0..9/OptionRate0..9/formulaID");
        Check(artifact.TryGetLevelUp(0, out ArtifactSystemTable.LevelUpRow levelUp)
            && levelUp.Rate == 1000000 && levelUp.TGroup == 20 && levelUp.TIndex == 94
            && levelUp.TCount == 1 && levelUp.Unk0 == -1 && levelUp.Unk1 == -1
            && levelUp.ReqMoney == 1000000,
            "ArtifactSystem LevelUp stores Unk0/Unk1 and drops Unk2..5");
        Check(artifact.TryGetGradeUp(1, out ArtifactSystemTable.GradeUpRow gradeUp)
            && gradeUp.Id == 0 && gradeUp.Rate == 900000 && gradeUp.MaterialTypes[0] == 20
            && gradeUp.MaterialIndexes[0] == 94 && gradeUp.MaterialCounts[0] == 20
            && gradeUp.MaterialTypes[1] == -1 && gradeUp.ReqMoney == 10000000,
            "ArtifactSystem ArtifactGradeUp key Grade and 3 material triples");
        ArtifactSystemTable artifactUnk = ArtifactSystemTable.Parse("""
            <ArtifactSystem><ArtifactItemOptionInfo>
              <Option Group="0" Level="1" OptionIndex="2" Unk1="7" Unk2="9" Rate="5" />
            </ArtifactItemOptionInfo></ArtifactSystem>
            """);
        Check(artifactUnk.ItemOptions[0][0].Unk1 == 0 && artifactUnk.ItemOptions[0][0].Unk2 == 0,
            "ArtifactItemOptionInfo reads lowercase unk1/unk2 (native literal) so XML Unk1/Unk2 stay 0");

        CollectItemCountTable collect = CollectItemCountTable.Load(
            Path.Combine(itemRoot, "CollectItemCount.xml"), log);
        Check(collect.Count == 10
            && collect.TryGet(126 + (20 << 9), out CollectItemCountTable.Row firstCollect)
            && firstCollect.Index == 0 && firstCollect.MaxCollect == 2500 && firstCollect.DropRate == 100
            && collect.TryGet(298 + (20 << 9), out CollectItemCountTable.Row lastCollect)
            && lastCollect.Index == 8 && lastCollect.MaxCollect == 3750,
            "CollectItemCount key IType+(ISection<<9) and 10 rows");

        WingCoreTable wingCore = WingCoreTable.Load(Path.Combine(itemRoot, "WingCore.xml"), log);
        Check(wingCore.MixOptionCount == 6 && wingCore.MixLevelGroupCount == 2
            && wingCore.CoreGroupCount == 1 && wingCore.CoreCount == 9 && wingCore.OptionGroupCount == 1,
            "WingCore loads 6 mix options / 2 level groups / 9 cores / 1 option group");
        Check(wingCore.MixOptions[0] == new WingCoreTable.MixOptionRow(0, 360000)
            && wingCore.MixOptions[5] == new WingCoreTable.MixOptionRow(5, 0),
            "WingCore MixOptionCount file-order vector");
        Check(wingCore.TryGetLevels(107, out WingCoreTable.LevelSlot[] slots107)
            && slots107[0] == new WingCoreTable.LevelSlot(0, 1000000, 100, 1)
            && wingCore.TryGetLevels(108, out WingCoreTable.LevelSlot[] slots108)
            && slots108[0].SuccessRate == 90 && slots108[14].Level == 14,
            "WingCore MixLevelUP 15 slots by Level");
        Check(wingCore.TryGetCore(107, 182 + (13 << 9), out WingCoreTable.CoreRow core)
            && core.Index == 0 && core.CoreType == 1 && core.OptionIndex == 23
            && core.FormulaId == 14 && core.FormulaSub == 2 && core.TextId == 1386 && core.Rate == 100000,
            "WingCore ItemCoreList key IType+(ISection<<9)");
        Check(wingCore.TryGetOptions(107, out WingCoreTable.OptionSlot[] optionSlots)
            && optionSlots[11] == new WingCoreTable.OptionSlot(1, 11, 170, 1390, 100000)
            && optionSlots[10].OptionIndex == 0,
            "WingCore OptionList writes by OptionIndex 11..22 into 24 slots");
        bool levelOverflow = false;
        try
        {
            _ = WingCoreTable.Parse("""
                <WingCore><MixLevelUP><ItemInfo ItemKindA="1"><Info Level="15" /></ItemInfo></MixLevelUP></WingCore>
                """);
        }
        catch (InvalidDataException) { levelOverflow = true; }
        Check(levelOverflow, "WingCore Level 15 reports native overflow");
        bool optionOverflow = false;
        try
        {
            _ = WingCoreTable.Parse("""
                <WingCore><OptionList><ItemOption ItemKindA="1"><Option OptionIndex="24" /></ItemOption></OptionList></WingCore>
                """);
        }
        catch (InvalidDataException) { optionOverflow = true; }
        Check(optionOverflow, "WingCore OptionIndex 24 reports native overflow");

        LegendaryItemTable legendary = LegendaryItemTable.Load(
            Path.Combine(itemRoot, "LegendaryItem.xml"), log);
        Check(legendary.SetCount == 37 && legendary.WeaponGroupRecordCount == 24
            && legendary.ArmorOptionCount == 3 && legendary.WeaponOptionCount == 3
            && legendary.CreateArmorCount == 4 && legendary.CreateWeaponCount == 4,
            "LegendaryItem loads 37 sets / 24 weapon options / 3+3 option levels / 4+4 create rows");
        Check(legendary.TryGetSet(326, out LegendaryItemTable.SetRow set326)
            && set326.Codes.SequenceEqual([128, 128, -1, -1])
            && set326.CodeCounts[128] == 2
            && legendary.TryGetSet(327, out LegendaryItemTable.SetRow set327)
            && set327.Codes[0] == 151 + (5 << 9) && !set327.CodeCounts.ContainsKey(-1),
            "LegendaryItem SetType code Section<<9|Type, duplicate count, -1 not counted");
        Check(legendary.TryGetWeapon(0, 255, out LegendaryItemTable.WeaponRow weapon255)
            && weapon255.FormulaId == 11 && weapon255.OptionType == 0 && weapon255.Val2 == 0
            && legendary.TryGetWeapon(1, 255, out LegendaryItemTable.WeaponRow shield255)
            && shield255.FormulaId == 17 && shield255.OptionType == 2 && shield255.Val2 == 2,
            "LegendaryItem WeaponOptionList four ItemGroup maps, key ID first-wins");
        Check(legendary.TryGetArmorOption(1, out LegendaryItemTable.OptionRow armor1)
            && armor1.Options.SequenceEqual([1, 2, -1, -1])
            && armor1.Values.SequenceEqual([33, 34, -1, -1])
            && legendary.TryGetWeaponOption(1, out LegendaryItemTable.OptionRow weapon1)
            && weapon1.Options.SequenceEqual([3, 4, 5, 6])
            && weapon1.Values.SequenceEqual([35, 36, 37, 38]),
            "LegendaryItem OptionArmorList/OptionWeaponList key Level");
        Check(legendary.CreateArmor[0] == new LegendaryItemTable.CreateRow(255, 595000)
            && legendary.CreateWeapon[0] == new LegendaryItemTable.CreateRow(255, 49000),
            "LegendaryItem CreateOptionMix armor/weapon vectors");
        Check(legendary.ArmorRateCount == 16 && legendary.SwordRateCount == 120
            && legendary.ShieldRateCount == 48 && legendary.FaryShieldRateCount == 48
            && legendary.LancerShieldRateCount == 48,
            "LegendaryItem OptionRate five lists row counts");
        Check(legendary.OptionRates(0)[0] == new LegendaryItemTable.RateRow(0, 1, 0, 255, 595000, 0)
            && legendary.OptionRates(1)[0] == new LegendaryItemTable.RateRow(0, 0, 0, 255, 77000, 0)
            && legendary.OptionRates(2)[0] == new LegendaryItemTable.RateRow(0, 0, 0, 255, 76000, 0),
            "LegendaryItem Armor SetOption kept; Sword/Shield excellent dropped");
        bool setOverflow = false;
        try
        {
            _ = LegendaryItemTable.Parse("""
                <LegendaryItem><LegendaryItemSetType><Set OptionID="1000" /></LegendaryItemSetType></LegendaryItem>
                """);
        }
        catch (InvalidDataException) { setOverflow = true; }
        Check(setOverflow, "LegendaryItem OptionID 1000 reports native overflow");
        bool groupOverflow = false;
        try
        {
            _ = LegendaryItemTable.Parse("""
                <LegendaryItem><LegendaryWeaponOptionList><Group ItemGroup="4" /></LegendaryWeaponOptionList></LegendaryItem>
                """);
        }
        catch (InvalidDataException) { groupOverflow = true; }
        Check(groupOverflow, "LegendaryItem ItemGroup 4 reports native overflow");

        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB5(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(WingAttributeTable.Current.MixCount == 15
            && EarringSystemTable.Current.OptionCount == 16
            && GuardianMixTable.Current.Section4Count == 55
            && GuardianOptionTable.Current.IndexRowRecordCount == 35
            && ArtifactSystemTable.Current.ItemOptionCount == 31
            && CollectItemCountTable.Current.Count == 10
            && WingCoreTable.Current.CoreCount == 9
            && LegendaryItemTable.Current.SetCount == 37,
            "host LoadDataPlaneB5 installs all eight tables");

        WingAttributeTable.Install(WingAttributeTable.Empty);
        EarringSystemTable.Install(EarringSystemTable.Empty);
        GuardianMixTable.Install(GuardianMixTable.Empty);
        GuardianOptionTable.Install(GuardianOptionTable.Empty);
        ArtifactSystemTable.Install(ArtifactSystemTable.Empty);
        CollectItemCountTable.Install(CollectItemCountTable.Empty);
        WingCoreTable.Install(WingCoreTable.Empty);
        LegendaryItemTable.Install(LegendaryItemTable.Empty);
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
            "loader-b5: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
