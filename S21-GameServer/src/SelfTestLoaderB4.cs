namespace MuServer.GameServer;

/// <summary>R140 · B4 台架：分解 + 大师四表 + Socket 组合两表 + 装备 Buff 表。</summary>
internal static class SelfTestLoaderB4
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b4: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string dataRoot = Path.Combine(serverRoot, "Data", "Item");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b4"));

        ItemDecompositionTable decomposition = ItemDecompositionTable.Load(
            Path.Combine(dataRoot, "ItemDecomposition - Settings", "ItemDecomposition.xml"), log);
        Check(decomposition.Count == 5, "ItemDecomposition loads 5 Info rows");
        Check(decomposition.TryGet(0, out ItemDecompositionTable.Row firstDecomposition)
            && firstDecomposition.ItemKind == 1 && firstDecomposition.ItemBagMode == 0
            && firstDecomposition.AcquisitionCount == 1
            && firstDecomposition.RateNormal == 10000 && firstDecomposition.RIndexNormal == 7458
            && firstDecomposition.RateRare == 0 && firstDecomposition.RIndexRare == -1
            && firstDecomposition.RateEpic == 0 && firstDecomposition.RIndexEpic == -1
            && firstDecomposition.NeedMoneyManual == 300 && firstDecomposition.NeedMoneyAuto == 1000,
            "ItemDecomposition 44B field order and row 0 values");
        Check(ItemDecompositionTable.Load(Path.Combine(Path.GetTempPath(), "absent-b4.xml"), log)
            == ItemDecompositionTable.Empty, "missing ItemDecomposition degrades to Empty");

        MasteryItemOptionTable masteryOption = MasteryItemOptionTable.Load(
            Path.Combine(dataRoot, "Mastery - Settings", "MasteryOption.xml"), log);
        Check(masteryOption.OptionCount == 9 && masteryOption.BonusOptionCount == 6
            && masteryOption.OptionDropCount == 15,
            "MasteryOption loads 9 options / 6 bonus / 15 drops (comments tolerated)");
        Check(masteryOption.Options[0] == new MasteryItemOptionTable.OptionRow(0, 6, 0)
            && masteryOption.OptionDrops[0] == new MasteryItemOptionTable.DropRow(0, 0, -1, 1000),
            "MasteryOption first option and first drop values");
        Check(MasteryItemOptionTable.Load(Path.Combine(Path.GetTempPath(), "absent-b4.xml"), log)
            == MasteryItemOptionTable.Empty, "missing MasteryOption degrades to Empty");

        MasteryItemOptionRateTable masteryRate = MasteryItemOptionRateTable.Load(
            Path.Combine(dataRoot, "Mastery - Settings", "MasteryOptionRate.xml"), log);
        Check(masteryRate.ItemCount == 30 && masteryRate.OptionCount == 723,
            "MasteryOptionRate loads 30 ItemInfo / 723 Option rows");
        Check(masteryRate.TryGetRows(42, out IReadOnlyList<MasteryItemOptionRateTable.RateRow> swordRows)
            && swordRows.Count >= 1
            && swordRows[0] == new MasteryItemOptionRateTable.RateRow(
                0, 3, -1, -1, -1, -1, -1, 40000, 500000, 1000000),
            "MasteryOptionRate key Type+(Section<<9)=42 keeps Option1..6/Bonus/Rate columns");
        MasteryItemOptionRateTable duplicateRate = MasteryItemOptionRateTable.Parse("""
            <MasteryOptionRate>
              <ItemInfo Section="1" Type="2">
                <Option Option1="1" Option2="2" BonusOption="3" OptionRate="4" LuckRate="5" SkillRate="6" />
                <Option Option1="7" Option2="8" BonusOption="9" OptionRate="10" LuckRate="11" SkillRate="12" />
              </ItemInfo>
            </MasteryOptionRate>
            """);
        Check(duplicateRate.TryGetRows(2 + (1 << 9), out IReadOnlyList<MasteryItemOptionRateTable.RateRow> dupRows)
            && dupRows.Count == 2 && dupRows[1].Option1 == 7,
            "duplicate MasteryOptionRate keys append instead of overwrite");

        MasteryChangeItemOptionTable changeOption = MasteryChangeItemOptionTable.Load(
            Path.Combine(dataRoot, "Mastery - Settings", "MasteryChangeOption.xml"), log);
        Check(changeOption.ArmorCount == 16 && changeOption.ShieldCount == 48 && changeOption.WeaponCount == 48,
            "MasteryChangeOption loads 16 armor / 48 shield / 48 weapon rows");
        Check(changeOption.Armor[0] == new MasteryChangeItemOptionTable.ArmorRow(0, 1, 0, -1, 595000),
            "MasteryChangeOption armor row 0 fields and positional Seq");
        Check(changeOption.Weapon[0].Seq == 0 && changeOption.Weapon[0].Rate == 77000
            && changeOption.Weapon[0].Exc[0][0] == 0 && changeOption.Weapon[0].Exc[1][0] == 3
            && changeOption.Weapon[0].Exc[2][0] == 0xFF && changeOption.Weapon[0].Exc[3][0] == 0xFF,
            "MasteryChangeOption weapon Exc slots and -1 -> five 0xFF");
        Check(changeOption.Shield[0].Rate == 76000
            && changeOption.Shield[0].Exc[0][0] == 10 && changeOption.Shield[0].Exc[0][1] == 11
            && changeOption.Shield[0].Exc[0][2] == 10 && changeOption.Shield[0].Exc[0][3] == 0
            && changeOption.Shield[0].Exc[1][0] == 8 && changeOption.Shield[0].Exc[1][2] == 12,
            "MasteryChangeOption shield Exc ';' arrays fill up to four bytes");
        bool shieldOverflow = false;
        try
        {
            _ = MasteryChangeItemOptionTable.Parse("""
                <MasteryChangeOption><Shield><Option Exc1="1;2;3;4;5" Rate="1" /></Shield></MasteryChangeOption>
                """);
        }
        catch (InvalidDataException) { shieldOverflow = true; }
        Check(shieldOverflow, "shield Exc with five values reports native overflow");
        bool shieldCorrupt = false;
        try
        {
            _ = MasteryChangeItemOptionTable.Parse("""
                <MasteryChangeOption><Shield><Option Exc1="1;x" Rate="1" /></Shield></MasteryChangeOption>
                """);
        }
        catch (InvalidDataException) { shieldCorrupt = true; }
        Check(shieldCorrupt, "shield Exc with non-numeric token reports native corrupted");

        MasteryItemMixTable masteryMix = MasteryItemMixTable.Load(
            Path.Combine(dataRoot, "Mastery - Settings", "MasteryItemMix.xml"), log);
        Check(masteryMix.MaterialCount == 1759 && masteryMix.MixCount == 2363
            && masteryMix.RandomResultCount == 6,
            "MasteryItemMix loads 1759 materials / 2363 distinct mix IDs (2482 rows) / 6 random results");
        Check(masteryMix.TryGetMaterial(0, out MasteryItemMixTable.MaterialRow material0)
            && material0.IndexMin == 7007 && material0.IndexMax == 7007
            && material0.CountMin == 1 && material0.CountMax == 1 && material0.SpecialItem == 0,
            "MasteryItemMix material 0 range fields");
        Check(masteryMix.TryGetMix(78, out MasteryItemMixTable.MixRow mix78)
            && mix78.OptionKeepType == 8 && mix78.SuccessRate == 100 && mix78.Money == 0
            && mix78.Width == 4 && mix78.Height == 4 && mix78.RequiereLevel == 10
            && mix78.RandomId == -1 && mix78.ItemBagIndex == -1
            && mix78.MaterialCount == 2 && mix78.RateTockenCont == 1
            && mix78.MaterialIds[0] == 0 && mix78.MaterialIds[1] == 1 && mix78.MaterialIds[2] == -1
            && mix78.RateTypes[0] == 32 && mix78.RateValues[0] == 0
            && mix78.ResultItemIndex == 4194 && mix78.ResultItemLevel == 0
            && mix78.ResultItemDurability == 0,
            "MasteryItemMix mix 78 MID[8]/RateToken[32]/ResultItem columns");
        Check(masteryMix.TryGetRandomResult(0, out int[] randomItems0)
            && randomItems0.Length == 5 && randomItems0[0] == 472 + (14 << 9),
            "MasteryItemMix RandomCombinationResult key Cat<<9|Index");
        MasteryItemMixTable firstWins = MasteryItemMixTable.Parse("""
            <MasteryItemMix>
              <CombinationMaterials>
                <Material ID="3" IndexMin="1" IndexMax="2" />
                <Material ID="3" IndexMin="9" IndexMax="9" />
              </CombinationMaterials>
              <CombinationResult>
                <Mix ID="5" SuccessRate="10" RandomID="-1" ItemBagIndex="-1" />
                <Mix ID="5" SuccessRate="99" RandomID="-1" ItemBagIndex="-1" />
              </CombinationResult>
            </MasteryItemMix>
            """);
        Check(firstWins.TryGetMaterial(3, out MasteryItemMixTable.MaterialRow dupMaterial)
            && dupMaterial.IndexMin == 1
            && firstWins.TryGetMix(5, out MasteryItemMixTable.MixRow dupMix)
            && dupMix.SuccessRate == 10,
            "MasteryItemMix duplicate Material/Mix IDs keep the first row");

        SocketSystemCombinationMixTable socketMix = SocketSystemCombinationMixTable.Load(
            Path.Combine(dataRoot, "SocketSystemCombination - Settings", "SocketSystemCombinationMix.xml"), log);
        Check(socketMix.LevelCount == 20 && socketMix.ExtendedLevel20 == 1,
            "SocketSystemCombinationMix loads 20 SeedSphereEnhance levels + ExtendedLevel20");
        Check(socketMix.SocketUpgrade == new SocketSystemCombinationMixTable.UpgradeRow(
                10000000, 80, 0, 0, 0)
            && socketMix.UnSocketSeed == new SocketSystemCombinationMixTable.SectionRow(10000000, 100)
            && socketMix.UnsocketSeedSphere == new SocketSystemCombinationMixTable.SectionRow(10000000, 90),
            "SocketSystemCombinationMix seven-section scalars");
        Check(socketMix.TryGetLevel(0, out SocketSystemCombinationMixTable.LevelRow level0)
            && level0.Money == 10000000 && level0.RuneCnt == 4 && level0.Rate == 100
            && socketMix.TryGetLevel(19, out SocketSystemCombinationMixTable.LevelRow level19)
            && level19.Money == 69000000 && level19.RuneCnt == 21 && level19.Rate == 100,
            "SocketSystemCombinationMix Level[20] Money/RuneCnt/Rate arrays");

        SocketSystemCombinationUpgradeTable socketUpgrade = SocketSystemCombinationUpgradeTable.Load(
            Path.Combine(dataRoot, "SocketSystemCombination - Settings", "SocketSystemCombinationMixUpgrade.xml"), log);
        Check(socketUpgrade.MaterialCount == 118 && socketUpgrade.RequirementKeyCount == 117
            && socketUpgrade.RequirementRecordCount == 468
            && socketUpgrade.ResultCount == 118 && socketUpgrade.FailCount == 118,
            "SocketSystemCombinationUpgrade loads 118/117 keys(468 records)/118/118");
        Check(socketUpgrade.TryGetMaterial(0, out SocketSystemCombinationUpgradeTable.MaterialRow material)
            && material.ItemCatIndex == 31 + (5 << 9) && material.ItemMinLevel == 11
            && material.ItemMaxLevel == 15 && material.MinSocketCount == 2
            && material.ReqMoney == 10000000,
            "SocketSystemCombinationUpgrade material 0 ItemCat<<9|Index and money");
        Check(socketUpgrade.TryGetRequirements(0, out IReadOnlyList<SocketSystemCombinationUpgradeTable.RequirementRow> req0)
            && req0.Count == 4 && req0[0].ItemCatIndex == 364 + (14 << 9)
            && req0[0].ItemLevel == -1 && req0[0].ItemDurability == -1 && req0[0].ItemCount == 1
            && req0[3].ItemCatIndex == 15 + (12 << 9) && req0[3].ItemCount == 1,
            "SocketSystemCombinationUpgrade StartID..EndID expands four requirement records");
        Check(socketUpgrade.TryGetResult(0, out SocketSystemCombinationUpgradeTable.ResultRow result0)
            && result0.SuccessRate == 8000 && result0.ItemCatIndex == 35 + (5 << 9)
            && result0.SkillRate == 2000 && result0.LuckRate == 2000
            && result0.SlotRates.SequenceEqual([3000, 4500, 2500, 0, 0]),
            "SocketSystemCombinationUpgrade result 0 rates and SlotRate[5]");
        Check(socketUpgrade.TryGetFail(0, out SocketSystemCombinationUpgradeTable.FailRow fail0)
            && fail0.FailType == 1 && fail0.ItemCatIndex == 31 + (5 << 9)
            && fail0.ItemLevel == -1 && fail0.LevelDownValue == -1 && fail0.Skill == -1
            && fail0.Option == -1 && fail0.Luck == -1 && fail0.SocketSlot == -1,
            "SocketSystemCombinationUpgrade fail 0 eleven fields");
        SocketSystemCombinationUpgradeTable slotDefault = SocketSystemCombinationUpgradeTable.Parse("""
            <SocketItemUpgrade><CombinationResult>
              <Combination ID="9" SuccessRate="1" ItemCat="1" ItemIndex="2" SlotCreateType="3" SlotRate1="7" />
            </CombinationResult></SocketItemUpgrade>
            """);
        Check(slotDefault.TryGetResult(9, out SocketSystemCombinationUpgradeTable.ResultRow defaultResult)
            && defaultResult.SlotRates.SequenceEqual([7, 255, 255, 255, 255]),
            "absent SlotRate2..5 default to native 255");

        ItemEquipmentTable equipment = ItemEquipmentTable.Load(
            Path.Combine(dataRoot, "ItemEquipment.xml"), log);
        Check(equipment.Count == 5, "ItemEquipment loads 5 rows");
        Check(equipment.TryGet(11 + (5 << 9), out ItemEquipmentTable.Row kundunStaff)
            && kundunStaff.BuffType == 384 && kundunStaff.Value0 == 20 && kundunStaff.Value1 == 0
            && kundunStaff.ClassFlags[11] == 1
            && kundunStaff.ClassFlags.Where((flag, index) => index != 11).All(flag => flag == 0),
            "ItemEquipment key Type+(Section<<9) and KM-only class flags");
        Check(equipment.TryGet(307 + (12 << 9), out ItemEquipmentTable.Row lemuriaOrb)
            && lemuriaOrb.BuffType == 377 && lemuriaOrb.ClassFlags[12] == 1,
            "ItemEquipment Lemuria's Orb LM flag");

        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB4(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(ItemDecompositionTable.Current.Count == 5
            && MasteryItemOptionTable.Current.OptionCount == 9
            && MasteryItemOptionRateTable.Current.OptionCount == 723
            && MasteryChangeItemOptionTable.Current.WeaponCount == 48
            && MasteryItemMixTable.Current.MixCount == 2363
            && SocketSystemCombinationMixTable.Current.LevelCount == 20
            && SocketSystemCombinationUpgradeTable.Current.ResultCount == 118
            && ItemEquipmentTable.Current.Count == 5,
            "host LoadDataPlaneB4 installs all eight tables");

        ItemDecompositionTable.Install(ItemDecompositionTable.Empty);
        MasteryItemOptionTable.Install(MasteryItemOptionTable.Empty);
        MasteryItemOptionRateTable.Install(MasteryItemOptionRateTable.Empty);
        MasteryChangeItemOptionTable.Install(MasteryChangeItemOptionTable.Empty);
        MasteryItemMixTable.Install(MasteryItemMixTable.Empty);
        SocketSystemCombinationMixTable.Install(SocketSystemCombinationMixTable.Empty);
        SocketSystemCombinationUpgradeTable.Install(SocketSystemCombinationUpgradeTable.Empty);
        ItemEquipmentTable.Install(ItemEquipmentTable.Empty);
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
            "loader-b4: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
