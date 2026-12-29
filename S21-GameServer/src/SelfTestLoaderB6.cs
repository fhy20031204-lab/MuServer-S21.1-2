namespace MuServer.GameServer;

/// <summary>R140 · B6 台架：ItemOption 11264 键×16 槽 + SetItemOption 1000×324B。</summary>
internal static class SelfTestLoaderB6
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b6: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string itemRoot = Path.Combine(serverRoot, "Data", "Item");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b6"));

        ItemOptionTable itemOption = ItemOptionTable.Load(
            Path.Combine(itemRoot, "ItemOption - Settings", "ItemOption.xml"), log);
        Check(itemOption.TypeCount == 22 && itemOption.ItemCount == 2722
            && itemOption.OptionCount == 16305 && itemOption.KeyCount == 2718,
            "ItemOption loads 22 Sections / 2722 Items / 16305 Options / 2718 keys");
        Check(itemOption.TryGetOptions(0, 0, out IReadOnlyList<ItemOptionTable.OptionRec> kris)
            && kris.Count == 1
            && kris[0] == new ItemOptionTable.OptionRec(0, 0, -1, 1, -1, -1, -1, -1),
            "ItemOption key 0 Type 0 keeps Index/Value/Requiere* fields");
        Check(itemOption.TryGetOptions(4510, 1, out IReadOnlyList<ItemOptionTable.OptionRec> dup1)
            && dup1.Count == 2
            && dup1[0] == new ItemOptionTable.OptionRec(84, 5, -1, -1, 1, -1, -1, -1)
            && itemOption.TryGetOptions(4510, 2, out IReadOnlyList<ItemOptionTable.OptionRec> dup2)
            && dup2.Count == 2
            && !itemOption.TryGetOptions(4510, 3, out _),
            "ItemOption duplicate key 4510 appends Types 1/2/4/5 and leaves Type 3 empty");
        Check(ItemOptionTable.Load(Path.Combine(Path.GetTempPath(), "absent-b6.xml"), log)
            == ItemOptionTable.Empty, "missing ItemOption degrades to Empty");
        ItemOptionTable bounded = ItemOptionTable.Parse("""
            <ItemOption>
              <Section Type="0"><Item Index="0">
                <Option Type="15" Index="1" />
                <Option Type="16" Index="2" />
              </Item></Section>
              <Section Type="22"><Item Index="1"><Option Type="0" Index="3" /></Item></Section>
            </ItemOption>
            """);
        Check(bounded.OptionCount == 1 && bounded.KeyCount == 1
            && bounded.TryGetOptions(0, 15, out IReadOnlyList<ItemOptionTable.OptionRec> type15)
            && type15.Count == 1,
            "ItemOption drops Type 16 and key >= 11264 instead of native out-of-bounds write");

        SetItemOptionTable setOption = SetItemOptionTable.Load(
            Path.Combine(itemRoot, "SetItem - Settings", "SetItemOption.xml"), log);
        Check(setOption.Count == 1000, "SetItemOption loads 1000 rows");
        Check(setOption.TryGet(0, out SetItemOptionTable.Row row0)
            && row0.Name.Length == 0
            && row0.Slots.All(pair => pair == new SetItemOptionTable.Pair(-1, -1))
            && row0.Full.All(pair => pair == new SetItemOptionTable.Pair(-1, -1))
            && row0.Legendary.All(pair => pair == new SetItemOptionTable.Pair(-1, -1)),
            "SetItemOption row 0 is the all -1 sentinel row");
        Check(setOption.TryGet(1, out SetItemOptionTable.Row row1)
            && row1.Name == "Warrior's"
            && row1.Slots[0] == new SetItemOptionTable.Pair(0, 10)
            && row1.Slots[1] == new SetItemOptionTable.Pair(-1, -1)
            && row1.Slots[2] == new SetItemOptionTable.Pair(19, 10)
            && row1.Slots[6] == new SetItemOptionTable.Pair(14, 5)
            && row1.Slots[10] == new SetItemOptionTable.Pair(1, 10)
            && row1.Full[0] == new SetItemOptionTable.Pair(15, 5)
            && row1.Full[1] == new SetItemOptionTable.Pair(17, 5)
            && row1.Full[2] == new SetItemOptionTable.Pair(0, 25)
            && row1.Full[3] == new SetItemOptionTable.Pair(-1, -1),
            "SetItemOption row 1 six Option pairs + three Full pairs, Name preserved");
        Check(setOption.TryGet(2, out SetItemOptionTable.Row row2)
            && row2.Full[0] == new SetItemOptionTable.Pair(8, 30)
            && setOption.TryGet(100, out SetItemOptionTable.Row row100)
            && row100.Name == "Apprentice Magic Knight's"
            && row100.Slots[0] == new SetItemOptionTable.Pair(8, 7)
            && row100.Full[2] == new SetItemOptionTable.Pair(25, 20),
            "SetItemOption rows 2 and 100 keyed by Index");
        SetItemOptionTable boundedSet = SetItemOptionTable.Parse($"""
            <SetItemOption>
              <Option Index="1000" Name="dropped" />
              <Option Index="7" Name="{new string('x', 70)}" Option1_0="1" Value1_0="2" />
            </SetItemOption>
            """);
        Check(boundedSet.Count == 1 && boundedSet.TryGet(7, out SetItemOptionTable.Row truncated)
            && truncated.Name.Length == 63
            && truncated.Slots[0] == new SetItemOptionTable.Pair(1, 2)
            && truncated.Slots[1] == new SetItemOptionTable.Pair(0, 0),
            "SetItemOption drops Index 1000, truncates Name to 63, absent attrs default 0");

        ItemDropSpecialTable itemDrop = ItemDropSpecialTable.Load(
            Path.Combine(itemRoot, "ItemDrop.xml"), log);
        Check(itemDrop.Count == 198, "ItemDrop loads the deployed 198 <Info> rows");
        Check(itemDrop.Entries[0] == new ItemDropSpecialTable.Entry(
                6159, 0, 0, -1, -1, -1, -1, -1, -1, -1, 0, -1, -1, -1, 12, 150, -1, 1000),
            "ItemDrop row 0 maps all 18 fields in native order; absent Durability = -1");
        Check(itemDrop.Entries[197] == new ItemDropSpecialTable.Entry(
                10517, 0, 0, -1, -1, -1, -1, -1, -1, -1, 0, -1, 143, -1, 1, -1, -1, 1000),
            "ItemDrop row 197 keeps leading-zero MonsterLevelMin=001 as decimal 1");
        Check(itemDrop.Entries.All(row => row.Durability == -1),
            "ItemDrop absent Durability defaults to -1 on every deployed row");

        ItemDropSpecialTable parsedDrop = ItemDropSpecialTable.Parse("""
            <ItemDrop>
              <Info Index="0x10" Level="001" Grade="-5" Option0="3" Option1="4" Option2="5"
                    Option3="6" Option4="7" Option5="8" Option6="9" Duration="10" Durability=""
                    MapNumber="11" MonsterClass="12" MonsterLevelMin="13" MonsterLevelMax="14"
                    ItemBagIndex="15" DropRate="16" Name="ignored" />
              <Info Index="2" Level="0" />
              <Other Index="9" />
            </ItemDrop>
            """);
        Check(parsedDrop.Count == 2
            && parsedDrop.Entries[0] == new ItemDropSpecialTable.Entry(
                16, 1, -5, 3, 4, 5, 6, 7, 8, 9, 10, 0, 11, 12, 13, 14, 15, 16),
            "ItemDrop parses 0x hex / leading zeros; present-empty Durability = 0; Name ignored");
        Check(parsedDrop.Entries[1] == new ItemDropSpecialTable.Entry(
                2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, 0, 0, 0, 0, 0),
            "ItemDrop missing numeric attrs default 0; missing Durability = -1; row still appended");
        Check(ItemDropSpecialTable.Parse("<ItemDropX />").Count == 0,
            "ItemDrop requires the exact ItemDrop root");

        string cappedRows = string.Concat(
            Enumerable.Range(0, ItemDropSpecialTable.MaxRecords + 1)
                .Select(i => $"<Info Index=\"{i}\" />"));
        ItemDropSpecialTable cappedDrop = ItemDropSpecialTable.Parse($"<ItemDrop>{cappedRows}</ItemDrop>");
        Check(cappedDrop.Count == ItemDropSpecialTable.MaxRecords,
            "ItemDrop caps at native 0x34BC0/72 = 3000 records instead of overflowing");

        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB6(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(ItemOptionTable.Current.KeyCount == 2718 && SetItemOptionTable.Current.Count == 1000
            && ItemDropSpecialTable.Current.Count == 198,
            "host LoadDataPlaneB6 installs ItemOption / SetItemOption / ItemDrop");

        ItemOptionTable.Install(ItemOptionTable.Empty);
        SetItemOptionTable.Install(SetItemOptionTable.Empty);
        ItemDropSpecialTable.Install(ItemDropSpecialTable.Empty);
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
            "loader-b6: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
