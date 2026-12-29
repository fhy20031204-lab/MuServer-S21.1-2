namespace MuServer.GameServer;

/// <summary>R167 · B7 台架：ItemToolTipLevel（26 键 / 105 行）+ ArchangelUpgrade（14 行 / type0）。</summary>
internal static class SelfTestLoaderB7
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("loader-b7: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string itemRoot = Path.Combine(serverRoot, "Data", "Item");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-loader-b7"));

        ItemToolTipLevelTable toolTip = ItemToolTipLevelTable.Load(
            Path.Combine(itemRoot, "ItemToolTipLevel.xml"), log);
        Check(toolTip.KeyCount == 26 && toolTip.RowCount == 105,
            $"ItemToolTipLevel loads 26 map keys / 105 rows (实得 {toolTip.KeyCount}/{toolTip.RowCount})");
        // 键 = Type + (Section << 9)：Section 14 / Type 23 ⇒ 7191，Level 0/1 两行追加进同一向量。
        Check(toolTip.TryGet(7191, out IReadOnlyList<ItemToolTipLevelTable.Row> key7191)
            && key7191.Count == 2
            && key7191[0] == new ItemToolTipLevelTable.Row(7191, 0, "Scroll of the Emperor")
            && key7191[1] == new ItemToolTipLevelTable.Row(7191, 1, "Ring of Honor"),
            "ItemToolTipLevel key 7191 = (Section14<<9)|Type23 keeps two Level rows (push_back)");
        Check(toolTip.TryGet(7179, out IReadOnlyList<ItemToolTipLevelTable.Row> key7179)
            && key7179.Count == 16 && key7179[0].Level == 0 && key7179[15].Level == 15
            && key7179[0].Name == "Box of Luck",
            "ItemToolTipLevel key 7179 = (Section14<<9)|Type11 accumulates 16 Level rows");
        Check(toolTip.TryGet(6155, out IReadOnlyList<ItemToolTipLevelTable.Row> key6155)
            && key6155.Count == 7
            && key6155[6] == new ItemToolTipLevelTable.Row(6155, 6, "Soldier Summoning Orb"),
            "ItemToolTipLevel key 6155 = (Section12<<9)|Type11 last row is Soldier Summoning Orb");
        Check(!toolTip.TryGet(0, out _), "ItemToolTipLevel has no key 0");
        Check(ItemToolTipLevelTable.Load(Path.Combine(Path.GetTempPath(), "absent-b7.xml"), log)
            == ItemToolTipLevelTable.Empty, "missing ItemToolTipLevel degrades to Empty");

        // 缺 Name ⇒ 空串（原生 unk_14055C33C = 单个 0x00）；缺 Section/Type/Level ⇒ 0。
        ItemToolTipLevelTable boundedToolTip = ItemToolTipLevelTable.Parse("""
            <ItemToolTipLevel>
              <Item Section="1" Type="2" Level="3" Name="named" />
              <Item Section="1" Type="2" />
            </ItemToolTipLevel>
            """);
        Check(boundedToolTip.KeyCount == 1
            && boundedToolTip.TryGet(514, out IReadOnlyList<ItemToolTipLevelTable.Row> bounded)
            && bounded.Count == 2
            && bounded[0] == new ItemToolTipLevelTable.Row(514, 3, "named")
            && bounded[1] == new ItemToolTipLevelTable.Row(514, 0, string.Empty),
            "ItemToolTipLevel absent Name ⇒ empty string, absent Level ⇒ 0, duplicate key appends");

        ArchangelUpgradeMixTable archangel = ArchangelUpgradeMixTable.Load(
            Path.Combine(itemRoot, "ArchangelUpgrade - Setting", "ArchangelUpgradeMix.xml"), log);
        Check(archangel.Count == 14 && archangel.OptionUpgradeType == 0,
            $"ArchangelUpgrade loads 14 rows with OptionUpgradeType 0 (实得 {archangel.Count}/{archangel.OptionUpgradeType})");
        Check(archangel.TryGet(19, out ArchangelUpgradeMixTable.Row divineSword)
            && divineSword == new ArchangelUpgradeMixTable.Row(19, 51, -1, -1, -1, -1, -1, -1, -1),
            "ArchangelUpgrade Index 0019 → IndexResult 0051 with seven -1 options");
        Check(archangel.TryGet(1082, out ArchangelUpgradeMixTable.Row absoluteHammer)
            && absoluteHammer.IndexResult == 1083,
            "ArchangelUpgrade Index 1082 → IndexResult 1083");
        Check(!archangel.TryGet(20, out _), "ArchangelUpgrade has no Index 20");
        Check(ArchangelUpgradeMixTable.Load(Path.Combine(Path.GetTempPath(), "absent-b7.xml"), log)
            == ArchangelUpgradeMixTable.Empty, "missing ArchangelUpgrade degrades to Empty");

        // 重复 Index ⇒ 保留首条（原生只在 map 未命中分支建节点）；OptionUpgradeType 从根属性读。
        ArchangelUpgradeMixTable duplicate = ArchangelUpgradeMixTable.Parse("""
            <ArchangelWeaponMix OptionUpgradeType="1">
              <Item Index="7" IndexResult="70" Option0="1" />
              <Item Index="7" IndexResult="99" Option0="5" />
            </ArchangelWeaponMix>
            """);
        Check(duplicate.Count == 1 && duplicate.OptionUpgradeType == 1
            && duplicate.TryGet(7, out ArchangelUpgradeMixTable.Row first)
            && first.IndexResult == 70 && first.Option0 == 1 && first.Option1 == 0,
            "ArchangelUpgrade duplicate Index keeps the first row and absent Option1 ⇒ 0");

        // ---- R167 追加：QuestWindows（PathInfo 键 CustomQuestWindows）----
        // ★ 部署件缺失：两棵树的 Data\Custom 都没有 QuestWindows.xml ⇒ 生产恒空表。
        //   本段只钉「装载器形状 + Enable 真值口径 + 缺件降级」，不钉行数（客户补件后会变）。
        Check(QuestWindowsTable.IsEnabled("1") && QuestWindowsTable.IsEnabled("T")
            && QuestWindowsTable.IsEnabled("y") && QuestWindowsTable.IsEnabled("1abc")
            && !QuestWindowsTable.IsEnabled("0") && !QuestWindowsTable.IsEnabled("N")
            && !QuestWindowsTable.IsEnabled("n") && !QuestWindowsTable.IsEnabled("")
            && !QuestWindowsTable.IsEnabled(null),
            "QuestWindows Enable truth table: '1'/T/y true, 0/N/n/empty/null false (原生 _bittest64(0x2100000021))");
        QuestWindowsTable synthetic = QuestWindowsTable.Parse("""
            <QuestWindows Enable="T" NpcNumber="247" NpcMap="0" NpcX="133" NpcY="120">
              <QuestTab ID="2">
                <Info Quest="6800" Level="400" Reset="10" MasterReset="5" QuestName="Trial"
                      Daily="1" OncePerAccount="1">
                  <Mission><Info MissionType="1" Map="0" MClass="2" MLevelMin="1" MLevelMax="400"
                                ItemInfo="7201,1" Count="10" /></Mission>
                  <Reward><Info RewardType="0" ItemInfo="7201,1" ItemCount="3" /></Reward>
                  <QuestDrop><Info Act="1" NeedQuest="6800" IType="0" IIndex="7201" IMinLevel="1"
                                   IMaxLevel="15" IMaxOption="0" ILuck="0" ISkill="0" IExc="0"
                                   IAcc="0" IDur="0" IDrop="0" MonsterMinLevel="10"
                                   MonsterMaxLevel="99" MonsterMap="0" /></QuestDrop>
                </Info>
              </QuestTab>
            </QuestWindows>
            """);
        Check(synthetic.Enabled && synthetic.Npc == new QuestWindowsTable.NpcInfo(247, 0, 133, 120)
            && synthetic.TabCount == 1 && synthetic.QuestCount == 1
            && synthetic.MissionCount == 1 && synthetic.RewardCount == 1 && synthetic.DropCount == 1,
            "QuestWindows synthetic fixture parses 1 tab / 1 quest / 1+1+1 rows");
        QuestWindowsTable.QuestRow questRow = null!;
        Check(synthetic.TryGetTab(2, out QuestWindowsTable.Tab tab2) && tab2.Quests.Count == 1
            && synthetic.TryGetQuestAt(2, 0, out questRow)
            && questRow == tab2.Quests[0]
            && questRow.Quest == 6800 && questRow.Level == 400 && questRow.Reset == 10
            && questRow.MasterReset == 5 && questRow.QuestName == "Trial"
            && questRow.Daily && questRow.OncePerAccount,
            "QuestWindows quest row keeps Quest/Level/Reset/MasterReset/QuestName/Daily/OncePerAccount");
        Check(questRow.Missions[0] == new QuestWindowsTable.MissionRow(1, 0, 2, 1, 400, "7201,1", 10)
            && questRow.Rewards[0] == new QuestWindowsTable.RewardRow(0, "7201,1", 3)
            && questRow.Drops[0] == new QuestWindowsTable.DropRow(
                1, 6800, 0, 7201, 1, 15, 0, 0, 0, 0, 0, 0, 0, 10, 99, 0),
            "QuestWindows Mission/Reward/QuestDrop rows keep their 7/3/16 attribute order");
        Check(synthetic.TryGetQuest(6800, out QuestWindowsTable.QuestRow byIndex)
            && byIndex.Quest == 6800 && !synthetic.TryGetQuest(6801, out _)
            && !synthetic.TryGetTab(0, out _) && !synthetic.TryGetQuestAt(2, 1, out _),
            "QuestWindows lookups reject missing quest / tab / out-of-range index");
        Check(QuestWindowsTable.Load(Path.Combine(Path.GetTempPath(), "absent-b7-qw.xml"), log)
            == QuestWindowsTable.Empty, "missing QuestWindows degrades to Empty (deployed file absent in both trees)");

        string pathDat = Path.Combine(serverRoot, "GameServer", "DATA", "GameServerInfo - Path.dat");
        var host = new GameServerHost(new GameServerConfig { PathInfoDataPath = pathDat }, new GameOptions(), log);
        string previousCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(serverRoot, "GameServer"));
            host.LoadDataPlaneB7(pathDat);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Check(ItemToolTipLevelTable.Current.KeyCount == 26 && ArchangelUpgradeMixTable.Current.Count == 14,
            "host LoadDataPlaneB7 installs both tables through PathInfo keys");
        // ★ QuestWindows：两棵树都缺件 ⇒ 装的是空表；若客户补了 Data\Custom\QuestWindows.xml 则自动 >0。
        Check(ReferenceEquals(QuestWindowsTable.Current, QuestWindowsTable.Empty)
            || QuestWindowsTable.Current.TabCount > 0,
            "host LoadDataPlaneB7 installs QuestWindows (empty while the deployed file is absent)");

        ItemToolTipLevelTable.Install(ItemToolTipLevelTable.Empty);
        ArchangelUpgradeMixTable.Install(ArchangelUpgradeMixTable.Empty);
        QuestWindowsTable.Install(QuestWindowsTable.Empty);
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
            "loader-b7: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT");
    }
}
