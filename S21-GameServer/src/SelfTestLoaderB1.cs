namespace MuServer.GameServer;

/// <summary>
/// R140 · B1 装载器台架：SocketItemType/SocketItemOption/380ItemOption/ItemOptionWing/
/// ItemStack/PeriodExtendableItem/RingDurabilityDecrease + ItemGradeOption 消费接线。
/// <para>真实件取用户指定的一键端原版 <c>SERVER\Data</c>（只读，不落仓内 Data）。</para>
/// </summary>
internal static class SelfTestLoaderB1
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b1: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string dataRoot = Path.Combine(serverRoot, "Data");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b1"));

        // ---- 1) 真实件解析：7 个装载器逐表字段抽查 ----
        SocketItemTypeTable socketTypes = SocketItemTypeTable.Load(
            Path.Combine(dataRoot, "Item", "Socket - Settings", "SocketItemType.xml"), log);
        Check(socketTypes.IsLoaded && socketTypes.Count == 231, "SocketItemType real XML loads 231 registered items");
        Check(socketTypes.IsRegistered(26) && socketTypes.MaxSocket(26) == 3, "SocketItemType index 26 MaxSocket=3");
        Check(!socketTypes.IsRegistered(25), "SocketItemType index 25 is not registered");

        SocketItemOptionTable socketOptions = SocketItemOptionTable.Load(
            Path.Combine(dataRoot, "Item", "Socket - Settings", "SocketItemOption.xml"), log);
        Check(socketOptions.OptionCount == 30 && socketOptions.BonusCount == 40 && socketOptions.SpecialCount == 2,
            "SocketItemOption real XML loads 30/40/2 slots");
        Check(socketOptions.TryGetOption(0, out SocketItemOptionTable.OptionRow option0)
            && option0.Element == 1 && option0.Level == 0 && option0.Rate == 30
            && option0.Values[0] == 11 && option0.Values[1] == 12,
            "SocketItemOption option 0 keeps Element/Level/Rate/Value1/Value2");
        Check(socketOptions.TryGetBonus(0, out SocketItemOptionTable.BonusRow bonus0)
            && bonus0.SubIndex == 0 && bonus0.MinItemSection == 0 && bonus0.MaxItemSection == 4
            && bonus0.Value == 11 && bonus0.RequiredOptionTypes[0] == 1,
            "SocketItemOption bonus 0 keeps ranges/Value/ReqOptionType1");
        Check(socketOptions.TryGetSpecial(0, out SocketItemOptionTable.SpecialRow special0)
            && special0.Value == 3 && special0.RequiredOptionTypeCounts[0] == 1
            && special0.RequiredOptionTypeCounts[3] == 1,
            "SocketItemOption special 0 keeps Value/ReqOptionTypeCount1..4");

        Item380OptionTable item380 = Item380OptionTable.Load(
            Path.Combine(dataRoot, "Item", "380 Items - Setting", "380ItemOption.txt"), log);
        Check(item380.Count == 8, "380ItemOption real file loads 8 rows (Index 1..8)");
        Check(item380.TryGet(1, out Item380OptionTable.Row r380)
            && r380.Name == "Add Attack Success Rate PvP" && r380.Value == 10,
            "380ItemOption row 1 name/value preserved");
        Check(item380.TryGet(7, out Item380OptionTable.Row r380SetSd) && r380SetSd.Value == 1,
            "380ItemOption row 7 Set SD Recovery Type=1");

        ItemOptionWingTable wings = ItemOptionWingTable.Load(
            Path.Combine(dataRoot, "Item", "ItemOptionWing.txt"), log);
        Check(wings.Count == 113, "ItemOptionWing real file loads 113 rows");
        Check(wings.TryGet(6274, out ItemOptionWingTable.Row wing)
            && wing.DefenseA == 2 && wing.IncDamageA == 20 && wing.IncDamageB == 2
            && wing.DecDamageA == 20 && wing.DecDamageB == 2 && wing.RequireLevelA == 0,
            "ItemOptionWing row 6274 keeps all six numeric columns");

        ItemStackTable stacks = ItemStackTable.Load(
            Path.Combine(dataRoot, "Item", "ItemStack.xml"), log);
        Check(stacks.Count == 32, "ItemStack real XML loads 32 rows");
        Check(stacks.TryGet(6159, out ItemStackTable.Row chaos)
            && chaos.Level == -1 && chaos.CreateItemIndex == -1 && chaos.MultiSplit == 1,
            "ItemStack 6159 keeps native defaults and MultiSplit=1");
        Check(stacks.TryGet(6288, out ItemStackTable.Row mithril)
            && mithril.CreateItemIndex == 6289 && mithril.MultiSplit == -1,
            "ItemStack 6288 maps CreateItemIndex=6289 / MultiSplit=-1");

        // ★ R187：sub_1403A1640 的等级门（a3 == -1 ⇒ 不比；否则行 Level == -1 通配或精确相等）。
        //   权威包 32 行 Level 全 -1 ⇒ 真表上两个重载同解；下面用合成行钉住那三种取值。
        var levelTable = ItemStackTable.Parse(
            "<ItemStack><Item Index=\"7\" Level=\"3\" CreateItemIndex=\"77\" MultiSplit=\"0\" />"
            + "<Item Index=\"8\" Level=\"-1\" CreateItemIndex=\"88\" MultiSplit=\"0\" /></ItemStack>");
        Check(levelTable.TryGet(7, 3, out _) && levelTable.TryGet(7, -1, out _)
            && !levelTable.TryGet(7, 4, out _),
            "ItemStack level gate: exact hit and -1 wildcard pass, a mismatching level is rejected");
        Check(levelTable.TryGet(8, 9, out _) && levelTable.TryGet(8, 9, out ItemStackTable.Row wild)
            && wild.CreateItemIndex == 88,
            "ItemStack row with Level=-1 matches any requested level (native wildcard)");
        Check(!levelTable.TryGet(9, 3, out _), "ItemStack level gate keeps the index miss as a miss");

        PeriodExtendableItemTable periods = PeriodExtendableItemTable.Load(
            Path.Combine(dataRoot, "Item", "PeriodExtendableItem.txt"), log);
        Check(periods.Count == 61, "PeriodExtendableItem real file has 61 distinct flags (12/449 duplicated, byte-set is idempotent)");
        Check(periods.IsExtendable(13, 64) && !periods.IsExtendable(13, 63),
            "PeriodExtendableItem 13/64 flagged while 13/63 is not");

        RingDurabilityDecreaseTable rings = RingDurabilityDecreaseTable.Load(
            Path.Combine(dataRoot, "Item", "RingDurabilityDecrease.xml"), log);
        Check(rings.Count == 0, "RingDurabilityDecrease deployment file is an empty table (native fact)");

        ItemGradeOptionTable gradeOptions = ItemGradeOptionTable.Load(
            Path.Combine(dataRoot, "Item", "ItemGradeOption.xml"), log);
        Check(gradeOptions.KindCount == 2 && gradeOptions.OptionCount == 22,
            "ItemGradeOption real XML loads both KindA groups / 22 rows");

        // ---- 2) 缺文件降级 + 原版错误分支 ----
        Check(SocketItemTypeTable.Load(Path.Combine(Path.GetTempPath(), "absent-b1.xml"), log) == SocketItemTypeTable.Empty,
            "missing SocketItemType degrades to Empty");
        Check(!ItemStackTable.Load(Path.Combine(Path.GetTempPath(), "absent-b1.xml"), log).TryGet(0, out _),
            "missing ItemStack degrades to Empty");
        bool ringOverflow = false;
        try
        {
            _ = RingDurabilityDecreaseTable.Parse(
                "<RingDurabilityDecrease><Item Index=\"11264\" DecDur=\"1\" CheckSafeZone=\"1\"/></RingDurabilityDecrease>");
        }
        catch (InvalidDataException) { ringOverflow = true; }
        Check(ringOverflow, "RingDurabilityDecrease rejects native index overflow 11264");
        bool socketOverflow = false;
        try
        {
            _ = SocketItemTypeTable.Parse(
                "<SocketItemType><Item Section=\"22\" Type=\"0\" MaxSocket=\"1\"/></SocketItemType>");
        }
        catch (InvalidDataException) { socketOverflow = true; }
        Check(socketOverflow, "SocketItemType rejects (Section<<9)+Type >= 11264");

        // ---- 3) 消费钉子 A：SocketItemType MaxSocket -> 生产 socket 字节 ----
        SocketItemTypeTable.Install(SocketItemTypeTable.Parse(
            "<SocketItemType><Item Section=\"0\" Type=\"26\" MaxSocket=\"2\"/></SocketItemType>"));
        ItemTable socketItems = ItemTable.Parse("""
            <ItemList><Section Index="0">
              <Item Index="26" ItemGroup="6" KindA="76" Slot="24" Width="1" Height="1" TwoHand="0" ItemOverlap="0" />
            </Section></ItemList>
            """);
        ItemEntry socketEntry = socketItems.Find(26) ?? throw new InvalidOperationException("socket fixture item 26 missing");
        byte[] cappedTwo = ItemSerialOptionGenerator.BuildSocketOptions(26, socketEntry, 5);
        Check(cappedTwo.SequenceEqual(new byte[] { 0xFE, 0xFE, 0xFF, 0xFF, 0xFF }),
            "SocketItemType MaxSocket=2 caps production socket bytes at two FE");
        Check(ItemOptionMaskExemptions.IsRegistered(26) && !ItemOptionMaskExemptions.IsRegistered(25),
            "+226 mask exemption is served by the loaded SocketItemType table");

        SocketItemTypeTable.Install(SocketItemTypeTable.Parse(
            "<SocketItemType><Item Section=\"0\" Type=\"26\" MaxSocket=\"4\"/></SocketItemType>"));
        byte[] cappedFour = ItemSerialOptionGenerator.BuildSocketOptions(26, socketEntry, 5);
        Check(cappedFour.SequenceEqual(new byte[] { 0xFE, 0xFE, 0xFE, 0xFE, 0xFF }),
            "changing MaxSocket 2->4 changes production socket bytes (table is read)");
        SocketItemTypeTable.Install(SocketItemTypeTable.Empty);
        byte[] fallback = ItemSerialOptionGenerator.BuildSocketOptions(26, socketEntry, 5);
        Check(fallback.SequenceEqual(new byte[] { 0xFE, 0xFE, 0xFE, 0xFF, 0xFF }),
            "unloaded table falls back to the 231-code runtime snapshot and capacity 3");

        // ---- 4) 消费钉子 B：ItemGradeOption GradeRate -> 事件袋卓越字节 ----
        ItemGradeOptionTable.Install(ItemGradeOptionTable.Parse("""
            <ItemGradeOption>
              <OptionList>
                <ItemOption ItemKindA="76" ItemOptionType="0">
                  <Option Index="0" GradeValue0="3" GradeValue1="5" GradeValue2="0" GradeValue3="0" GradeValue4="0" GradeValue5="0" GradeValue6="0" GradeValue7="0" GradeValue8="0" GradeValue9="0" Rate="5000" />
                  <Option Index="1" GradeValue0="10" GradeValue1="25" GradeValue2="0" GradeValue3="0" GradeValue4="0" GradeValue5="0" GradeValue6="0" GradeValue7="0" GradeValue8="0" GradeValue9="0" Rate="5000" />
                </ItemOption>
              </OptionList>
              <RateList>
                <RateOption ItemKindA="76" ItemOptionType="0">
                  <Option Index="0" GradeRate0="8" GradeRate1="0" GradeRate2="0" GradeRate3="0" GradeRate4="0" GradeRate5="0" GradeRate6="0" GradeRate7="0" GradeRate8="0" GradeRate9="0" />
                  <Option Index="1" GradeRate0="0" GradeRate1="8" GradeRate2="0" GradeRate3="0" GradeRate4="0" GradeRate5="0" GradeRate6="0" GradeRate7="0" GradeRate8="0" GradeRate9="0" />
                </RateOption>
              </RateList>
            </ItemGradeOption>
            """));
        ItemTable gradeItems = ItemTable.Parse("""
            <ItemList><Section Index="0">
              <Item Index="0" ItemGroup="6" KindA="76" Slot="24" Width="1" Height="1" ItemOverlap="0" />
            </Section></ItemList>
            """);
        ItemOptionRateTable excellentRates = ItemOptionRateTable.Parse("""
            4
            0 0 10000
            end
            """);
        EventBagExDropInfo dropInfo = new(
            Index: 0, Section: 0, SectionRate: 1, MoneyAmount: 0, OptionValue: 0,
            GCStorageType: 0, GCRewardType: 0, GCExpireDay: 0,
            AccountLevel: [0, 0, 0, 0], ClassFlags: [1, 1, 1, 1, 1, 1, 1, 1],
            Ruud: [], CashShop: [],
            Items: [new EventBagExItem(0, 0, 0, 0, 0, -1, -1, -1, -1, 0, -1, -1, 0, 0, 0)]);
        EventBagExResult graded = EventItemBagExRoll.RollItem(
            dropInfo, new CountingRandom(0, 0, 1, 0), excellentRates, gradeItems, fireworks: false);
        Check(graded.Kind == EventBagExKind.Item && graded.Item?.Excellent == 0x11,
            "event-bag excellent goes through ItemGradeOption (option 1 / tier 1 -> 0x11)");

        ItemGradeOptionTable.Install(ItemGradeOptionTable.Parse("""
            <ItemGradeOption>
              <OptionList>
                <ItemOption ItemKindA="76" ItemOptionType="0">
                  <Option Index="0" GradeValue0="3" GradeValue1="5" GradeValue2="0" GradeValue3="0" GradeValue4="0" GradeValue5="0" GradeValue6="0" GradeValue7="0" GradeValue8="0" GradeValue9="0" Rate="5000" />
                  <Option Index="1" GradeValue0="10" GradeValue1="25" GradeValue2="0" GradeValue3="0" GradeValue4="0" GradeValue5="0" GradeValue6="0" GradeValue7="0" GradeValue8="0" GradeValue9="0" Rate="5000" />
                </ItemOption>
              </OptionList>
              <RateList>
                <RateOption ItemKindA="76" ItemOptionType="0">
                  <Option Index="0" GradeRate0="8" GradeRate1="0" GradeRate2="0" GradeRate3="0" GradeRate4="0" GradeRate5="0" GradeRate6="0" GradeRate7="0" GradeRate8="0" GradeRate9="0" />
                  <Option Index="1" GradeRate0="8" GradeRate1="0" GradeRate2="0" GradeRate3="0" GradeRate4="0" GradeRate5="0" GradeRate6="0" GradeRate7="0" GradeRate8="0" GradeRate9="0" />
                </RateOption>
              </RateList>
            </ItemGradeOption>
            """));
        EventBagExResult gradedTierZero = EventItemBagExRoll.RollItem(
            dropInfo, new CountingRandom(0, 0, 1, 0), excellentRates, gradeItems, fireworks: false);
        Check(gradedTierZero.Kind == EventBagExKind.Item && gradedTierZero.Item?.Excellent == 0x10,
            "changing GradeRate tier 1->0 changes the event-bag excellent byte (0x11 -> 0x10)");

        ItemGradeOptionTable.Install(ItemGradeOptionTable.Empty);

        // ---- 5) Host 装载链：Path.dat 键 -> 7 张表（变异点：删任意 Install 即红） ----
        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB1(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(ItemGradeOptionTable.Current.KindCount == 2 && ItemGradeOptionTable.Current.OptionCount == 22,
            "host LoadDataPlaneB1 installs ItemGradeOption (2 KindA / 22 rows)");
        Check(SocketItemTypeTable.Current.IsLoaded && SocketItemTypeTable.Current.Count == 231,
            "host LoadDataPlaneB1 installs SocketItemType (231)");
        Check(SocketItemOptionTable.Current.OptionCount == 30
            && SocketItemOptionTable.Current.BonusCount == 40
            && SocketItemOptionTable.Current.SpecialCount == 2,
            "host LoadDataPlaneB1 installs SocketItemOption (30/40/2)");
        Check(ItemOptionWingTable.Current.Count == 113, "host LoadDataPlaneB1 installs ItemOptionWing (113)");
        Check(ItemStackTable.Current.Count == 32, "host LoadDataPlaneB1 installs ItemStack (32)");
        Check(PeriodExtendableItemTable.Current.Count == 61, "host LoadDataPlaneB1 installs PeriodExtendableItem (61 distinct)");
        Check(Item380OptionTable.Current.Count == 8, "host LoadDataPlaneB1 installs 380ItemOption (8)");
        Check(RingDurabilityDecreaseTable.Current.Count == 0, "host LoadDataPlaneB1 installs empty RingDurabilityDecrease");

        SocketItemTypeTable.Install(SocketItemTypeTable.Empty);
        SocketItemOptionTable.Install(SocketItemOptionTable.Empty);
        Item380OptionTable.Install(Item380OptionTable.Empty);
        ItemOptionWingTable.Install(ItemOptionWingTable.Empty);
        ItemStackTable.Install(ItemStackTable.Empty);
        PeriodExtendableItemTable.Install(PeriodExtendableItemTable.Empty);
        RingDurabilityDecreaseTable.Install(RingDurabilityDecreaseTable.Empty);
        ItemGradeOptionTable.Install(ItemGradeOptionTable.Empty);


        // ---- 8) ★ 判据「接了生产消费的件必须随构建落 bin」（G-44 收口，2026-11-01 R161/R162）----
        // 此前这批件缺失只打 Warn（LuckyItemTable.cs:112），台架又只读一键端根目录 ⇒ 缺件永远不红。
        // 这里直接对**构建产物目录**（AppContext.BaseDirectory）逐件断言，缺一即 FAIL。
        // 名单 = `.ida-mcp/_r140_loader_gap.tsv` 的 file 列去重（49 件），逐件随 csproj 的 `Data\Item\**\*.*` 通配落 bin。
        string binItemRoot = Path.Combine(AppContext.BaseDirectory, "Data", "Item");
        string[] requiredItems =
        [
"380 Items - Setting\\380ItemOption.txt",
"380 Items - Setting\\380ItemType.txt",
"Item.xml",
"ItemDrop.xml",
"ItemOption - Settings\\ItemOption.xml",
"ItemOptionWing.txt",
"ItemOptionRate.txt",
"ItemStack.xml",
"ItemValue.txt",
"JewelOfHarmony - Settings\\JewelOfHarmonyType.txt",
"JewelOfHarmony - Settings\\HarmonyRefinementOption.xml",
"Lucky Item - Settings\\LuckySystem.xml",
"Muun - Settings\\MuunOption.xml",
"Muun - Settings\\MuunInfo.xml",
"Muun - Settings\\MuunAddOption.xml",
"Muun - Settings\\MuunExchange.txt",
"Pentagram - Settings\\PentagramOption.xml",
"Pentagram - Settings\\PentagramJewelOption.xml",
"Pentagram - Settings\\PentagramJewelMixRate.txt",
"SetItem - Settings\\SetItemOption.xml",
"SetItem - Settings\\SetItemType.xml",
"Socket - Settings\\SocketItemOption.xml",
"Socket - Settings\\SocketItemType.xml",
"ElementalItemRefinemen - Settings\\ElementalItemRefinemenMixRate.xml",
"ItemDecomposition - Settings\\ItemDecomposition.xml",
"Mastery - Settings\\MasteryOption.xml",
"Mastery - Settings\\MasteryOptionRate.xml",
"Mastery - Settings\\MasteryChangeOption.xml",
"Mastery - Settings\\MasteryItemMix.xml",
"SocketSystemCombination - Settings\\SocketSystemCombinationMix.xml",
"SocketSystemCombination - Settings\\SocketSystemCombinationMixUpgrade.xml",
"WingAttribute.txt",
"EarringItemOption.txt",
"PeriodExtendableItem.txt",
"ItemGradeOption.xml",
"MonsterSoulConverter\\MonsterSoulConversion.txt",
"MonsterSoulConverter\\MonsterSoulConversionMissionInfo.txt",
"Guardian - Settings\\GuardianMix.txt",
"Guardian - Settings\\GuardianOption.txt",
"ElementalItemRefinemen - Settings\\ElementalUpgrade.xml",
"Pentagram - Settings\\ErrtelMastery.xml",
"ItemEquipment.xml",
"ArtifactSystem - Settings\\ArtifactSystem.xml",
"CollectItemCount.xml",
"WingExchange.xml",
"GoblinCombination - Settings\\GoblinCombination.xml",
"WingCore.xml",
"RingDurabilityDecrease.xml",
"LegendaryItem.xml",
        ];
        foreach (string rel in requiredItems)
        {
            string path = Path.Combine(binItemRoot, rel);
            Check(File.Exists(path), $"bin 缺件 Data/Item/{rel} ⇒ 该表的消费链在生产里静默空转（G-44 判据：件必须随构建落 bin）");
        }
        Check(requiredItems.Length >= 49, "覆盖面 = 装载器裁定表 49 件全量（少一件说明名单被裁剪）");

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
            "loader-b1: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT to the folder " +
            "containing GameServer\\DATA\\GameServerInfo - Path.dat and Data\\");
    }

    private sealed class CountingRandom(params uint[] rolls) : IBagRandom, IBagRandomUInt32
    {
        private int _index;
        public int Next() => unchecked((int)NextUInt32());
        public uint NextUInt32() => _index < rolls.Length
            ? rolls[_index++] : throw new InvalidOperationException("random script exhausted");
    }
}
