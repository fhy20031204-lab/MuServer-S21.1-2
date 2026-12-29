namespace MuServer.GameServer;

/// <summary>
/// P0「活动发奖统一出口」自检（2026-10-31）—— 两级装载器的判据面：
/// ① Manager 合成夹具（`*` ⇒ −1 / Index 越界 / MonsterClass 重复·越界 / SpecialValue 重复·越界）；
/// ② 目录扫描合成夹具（命名判据 + 未登记跳过 + 越界名拒收）；
/// ③ 部署件实测（S21 权威包 424 份袋 / 410 行 Manager / 缺失 4 个下标）。
///
/// <para>原版判据出处：<c>shard_015.json 0x140388970</c> / <c>0x14037f690</c>、
/// <c>shard_016.json 0x14043d440</c>（见 <see cref="EventItemBagTable"/> 类注释）。</para>
/// </summary>
internal static class SelfTestEventItemBag
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("eventbag: " + message); }
        }

        // ---- ① Manager 合成夹具 ----
        // 行序照原版 `Index ItemIndex ItemLevel MonsterClass SpecialValue Comment`；
        // `*` 由 MemScript 记 −1（MonsterClass/SpecialValue 两列的 `!= -1` 分支直证）。
        string[] managerLines =
        [
            "//Index ItemIndex ItemLevel MonsterClass SpecialValue Comment",
            "0   7179  0  *     *  //Box of Luck",
            "1   *     *  55    *  //Skeleton King",
            "2   100   3  56    0  //normal",
            "3   101   4  56    1  //monster class duplicated -> reject",
            "4   102   5  2000  2  //monster class overflow (>= 0x7D0) -> reject",
            "5   103   6  57    99 //special value overflow (>= 0x63) -> reject (whole row, MC 57 must stay free)",
            "6   104   7  58    0  //special value duplicated (0 taken by row 2) -> reject",
            "1000 105  8  59    3  //index overflow (> 0x3E7) -> reject",
            "7   106   9  57    2  // MC 57 / SV 2 reusable after the rejects above",
            "end",
        ];
        EventItemBagTable manager = EventItemBagTable.ParseManager(managerLines);
        Check(manager.ManagerRowCount == 4 && manager.RegisteredIndexCount == 4, "Manager 夹具接受 4 行（0/1/2/7）");
        Check(manager.EndMarkerSeen, "Manager `end` 终止标记被识别（原版 aEnd_68 逐字节比较）");
        Check(manager.RejectedIndexCount == 1, "Index 1000 越界拒收（原版 > 0x3E7 致命）");
        Check(manager.RejectedMonsterClassCount == 2, "MonsterClass 重复 + 2000 越界各拒 1 行（原版两分支均致命）");
        Check(manager.RejectedSpecialValueCount == 2, "SpecialValue 99 越界 + 重复各拒 1 行（原版两分支均致命）");
        Check(manager.TryGetManager(0, out EventBagManagerRecord zero)
              && zero.ItemIndex == 7179 && zero.ItemLevel == 0
              && zero.MonsterClass == -1 && zero.SpecialValue == -1,
            "`*` ⇒ −1（记录 0：MonsterClass/SpecialValue 两列 −1）");
        Check(zero.Comment == "//Box of Luck", "第 6 token 起的注释原文保留");
        Check(manager.TryGetManager(1, out EventBagManagerRecord one)
              && one.ItemIndex == -1 && one.ItemLevel == -1 && one.MonsterClass == 55,
            "记录 1：ItemIndex/ItemLevel 列 `*` ⇒ −1，MonsterClass 55");
        Check(manager.TryGetManager(7, out EventBagManagerRecord seven)
              && seven.MonsterClass == 57 && seven.SpecialValue == 2,
            "被拒行不占登记表（MC 57 / SV 2 可被后续行使用）");
        Check(!manager.TryGetManager(1000, out _), "越界 Index 不入槽");
        Check(!manager.TryGetManager(5, out _), "被拒行不入槽");

        EventItemBagTable previous = EventItemBagTable.Current;
        string fixtureDir = Path.Combine(Path.GetTempPath(), "gs-eventbag-" + Guid.NewGuid().ToString("N"));
        try
        {
            // ---- ② 目录扫描合成夹具 ----
            Directory.CreateDirectory(fixtureDir);
            const string bagXml =
                "<ItemBag><BagConfig Name=\"A\" DropZen=\"10\" ItemDropRate=\"0x10\" ItemDropCount=\"1\" " +
                "SetItemDropRate=\"0\" ItemDropType=\"0\" Fireworks=\"1\" GCStorageType=\"0\" " +
                "GCRewardType=\"0\" GCExpireDay=\"0\"/>" +
                "<BagItems><Item Section=\"0\" Type=\"6\" MinLevel=\"0\" MaxLevel=\"4\" Durability=\"0\" " +
                "Skill=\"0\" Luck=\"1\" Option=\"0\" Excellent=\"0\" SetOption=\"0\" " +
                "SocketOption=\"0\" SocketProbalty1=\"0\" SocketProbalty2=\"0\" SocketProbalty3=\"0\" " +
                "SocketProbalty4=\"0\" SocketProbalty5=\"0\" Name=\"Gladius\"/></BagItems></ItemBag>";
            File.WriteAllText(Path.Combine(fixtureDir, "000 - A.xml"), bagXml);
            File.WriteAllText(Path.Combine(fixtureDir, "001 - B.xml"), bagXml);
            File.WriteAllText(Path.Combine(fixtureDir, "1000 - C.xml"), bagXml);
            File.WriteAllText(Path.Combine(fixtureDir, "abc.xml"), bagXml);
            File.WriteAllText(Path.Combine(fixtureDir, "002-x.xml"), bagXml);

            EventItemBagTable scanTable = EventItemBagTable.ParseManager(["0 7179 0 * * //only zero", "end"]);
            EventItemBagLoadReport report = scanTable.ScanDirectory(fixtureDir, null);
            Check(report.FolderFiles == 5, "扫描夹具：目录 5 个文件");
            Check(report.NamedFiles == 2, "扫描夹具：命名合判据 2 个（000 - A / 001 - B）");
            Check(report.LoadedBags == 1 && report.DistinctBagIndexes == 1, "扫描夹具：只装已登记的 000");
            Check(report.UnregisteredSkipped == 1, "扫描夹具：001 未登记 ⇒ 跳过（原版同句 WARN）");
            Check(report.InvalidNames == 3, "扫描夹具：1000 - C / abc.xml / 002-x.xml 命名不合判据");
            Check(scanTable.TryGetBag(0, out EventItemBag fixtureBag)
                  && fixtureBag.Name == "A" && fixtureBag.Items.Count == 1
                  && fixtureBag.Items[0].ItemTypeIndex == 6,
                "扫描夹具：袋 0 解析成功（Section=0 Type=6 ⇒ 类型号 6）");
            Check(fixtureBag.ItemDropRate == 16, "strtol 0x 前缀 ⇒ 16 进制（伪码 v27 前缀判定）");
            Check(!scanTable.TryGetBag(1, out _), "扫描夹具：未登记下标取不到袋");

            // 命名判据直测（原版第 4/5/6 字节 = 空格/'-'/空格）
            Check(EventItemBagTable.TryParseBagFileName("000 - A.xml", out int parsedIndex, out _) && parsedIndex == 0,
                "命名判据：000 - A.xml ⇒ 0");
            Check(!EventItemBagTable.TryParseBagFileName("1000 - C.xml", out _, out _),
                "命名判据：1000 - C.xml 第 4 字节不是空格 ⇒ 拒（原版 atoi>0x3E7 分支因此不可达）");
            Check(!EventItemBagTable.TryParseBagFileName("002-x.xml", out _, out _),
                "命名判据：002-x.xml 缺空格 ⇒ 拒");

            // ---- ③ 部署件实测 ----
            string baseDirectory = AppContext.BaseDirectory;
            string pathInfo = Path.Combine(baseDirectory, "Data", "GameServerInfo - Path.dat");
            string managerPath = GameServerConfig.ResolvePathInfo(
                pathInfo, "EventItemBagManager", new GameServerConfig().EventItemBagManagerDataPath,
                baseDirectory, out _);
            string bagDirectory = GameServerConfig.ResolvePathInfoDirectory(
                pathInfo, "EventItemBag", new GameServerConfig().EventItemBagDataDirectory,
                baseDirectory, out _);
            Check(File.Exists(managerPath) && Path.GetFileName(managerPath) == "EventItemBagManager.txt",
                "Path.dat 键 EventItemBagManager 解析到部署件");
            Check(Directory.Exists(bagDirectory) && Path.GetFileName(bagDirectory.TrimEnd('\\', '/')) == "EventItemBag",
                "Path.dat 键 EventItemBag（目录键）经 Directory.Exists 解析到部署目录");

            EventItemBagTable deployed = EventItemBagTable.Load(managerPath, bagDirectory, null);
            Check(deployed.ManagerRowCount == 410, "部署件：Manager 数据行 410（S21 包实测）");
            Check(deployed.RegisteredIndexCount == 410, "部署件：已登记下标 410");
            Check(deployed.Report.FolderFiles == 424, "部署件：EventItemBag 目录 424 份 XML");
            Check(deployed.Report.NamedFiles == 424, "部署件：424 份全部命名合法");
            Check(deployed.Report.LoadedBags == 417, $"部署件：装载 {deployed.Report.LoadedBags} 份（期望 417 = 424 − 7 未登记；坏件 {deployed.Report.BadBags}）");
            Check(deployed.Report.DistinctBagIndexes == 406, "部署件：去重后 406 个下标有袋（11 个下标各两份）");
            Check(deployed.Report.UnregisteredSkipped == 7, "部署件：未登记跳过 7（下标 400..406）");
            Check(deployed.Report.OverwrittenBags == 11, "部署件：同下标后件覆盖 11 次");
            Check(deployed.Report.BadBags == 0 && deployed.Report.InvalidNames == 0, "部署件：无坏件、无命名不合判据件");
            Check(deployed.Report.RepairedBags == 15,
                "部署件：15 份「注释后又写一遍 XML 声明」的袋走修复支（002 / 088..092 / 443..451）");
            Check(deployed.Report.MissingBagFileCount == 4, "部署件：Manager 有而目录无件的下标 4 个（439..442）");
            Check(deployed.TryGetManager(0, out EventBagManagerRecord deployedZero)
                  && deployedZero.ItemIndex == 7179 && deployedZero.ItemLevel == 0
                  && deployedZero.MonsterClass == -1 && deployedZero.SpecialValue == -1,
                "部署件：下标 0 的 Manager 行（ItemIndex 7179 / 两列 `*`）");
            Check(deployed.TryGetBag(0, out EventItemBag boxOfLuck) && boxOfLuck.Name == "Box of Luck",
                "部署件：下标 0 袋名 = Box of Luck");
            Check(boxOfLuck.Items.Count == 51, "部署件：下标 0 袋 51 件（XML 实测）");
            EventItemBagItem first = boxOfLuck.Items[0];
            Check(first.Section == 0 && first.Type == 6 && first.MinLevel == 0 && first.MaxLevel == 4
                  && first.Durability == 0 && first.Skill == 0 && first.Luck == 1 && first.Option == 0
                  && first.Excellent == 0 && first.SetOption == 0 && first.SetOptionIndex == 0
                  && first.SocketOption == 0 && first.SocketProbalty1 == 0 && first.SocketProbalty5 == 0
                  && first.ItemTypeIndex == 6,
                "部署件：下标 0 首件字段与 XML 原文一致（Section=0 Type=6 MaxLevel=4 Luck=1 / Gladius 行）");
            Check(boxOfLuck.DropZen == 0 && boxOfLuck.ItemDropRate == 10000 && boxOfLuck.ItemDropCount == 1
                  && boxOfLuck.Fireworks == 1,
                "部署件：下标 0 BagConfig（DropZen 0 / ItemDropRate 10000 / ItemDropCount 1 / Fireworks 1）");
            Check(!deployed.TryGetBag(439, out _) && deployed.TryGetManager(439, out _),
                "部署件：439 已登记但无目录件 ⇒ TryGetBag false（缺口不伪造成空袋）");

            // ---- ③·补 Ex（BagConfigEx 族）部署件实测 ----
            // 期望值由独立脚本按同一选择规则复算（Manager 已登记下标 → 文件名 Ordinal 序 →
            // 同下标后件覆盖 → 逐 Config 按 Index 收 DropInfo → 逐 DropInfo 按 Section 收
            // Ruud/CashShop/ItemEx），不是从本实现的输出回抄。
            // ★ 复算第一版把 ItemEx 数成 7950，差 14：那 14 条是 6 份袋（027 / 410 / 446 / 447 /
            //   449 / 450）里被 <!-- --> 注释掉的 <ItemEx> 行。剥注释后独立复算 = 7936，与本实现一致
            //   ⇒ 这一格反过来证明了「解析走真 XML、不吃注释行」。
            Check(deployed.ExBags == 278, $"部署件：带 Ex Config 的袋 {deployed.ExBags}（期望 278）");
            Check(deployed.ExConfigCount == 570, $"部署件：Ex Config 合计 {deployed.ExConfigCount}（期望 570）");
            Check(deployed.ExDropInfoCount == 726, $"部署件：Ex DropInfo 合计 {deployed.ExDropInfoCount}（期望 726）");
            Check(deployed.ExItemCount == 7936, $"部署件：Ex ItemEx 归组后合计 {deployed.ExItemCount}（期望 7936，按 DropInfo 重复计）");
            Check(deployed.ExRuudCount == 204, $"部署件：Ex RuudInfo 归组后合计 {deployed.ExRuudCount}（期望 204）");
            Check(deployed.ExCashShopCount == 1, $"部署件：Ex CashShop Info 合计 {deployed.ExCashShopCount}（期望 1）");
            Check(deployed.ExDropInfoTruncated == 0,
                $"部署件：20 条容量截断 {deployed.ExDropInfoTruncated}（期望 0；实测单 Config 最多 11 条）");

            Check(deployed.TryGetBag(1, out EventItemBag skeletonKing) && skeletonKing.ExConfigs.Count == 3,
                "部署件：袋 1（Skeleton King）3 条 Config");
            Check(skeletonKing.ExConfigs.All(config => config.DropRate == 10000 && config.EqualAttributes == 0),
                "部署件：袋 1 三条 Config 皆 DropRate=10000 / EqualAttributes=0 ⇒ 一次击杀三份奖励");
            EventBagExDropInfo kingSix = skeletonKing.ExConfigs[0].DropInfos.Single();
            Check(kingSix.Index == 0 && kingSix.Section == 6 && kingSix.SectionRate == 10000
                  && kingSix.MoneyAmount == 0 && kingSix.OptionValue == 0,
                "部署件：袋 1 Config0 的 DropInfo（Index 0 / Section 6 / SectionRate 10000）");
            Check(kingSix.Items.Count == 9 && kingSix.Ruud.Count == 0 && kingSix.CashShop.Count == 0,
                $"部署件：袋 1 Section 6 归到 9 件 ItemEx（实得 {kingSix.Items.Count}）");
            EventBagExItem kingFirst = kingSix.Items[0];
            Check(kingFirst.ItemIndex == 7221 && kingFirst.Level == 0 && kingFirst.Grade == 0
                  && kingFirst.Durability == 2 && kingFirst.Option0 == 1 && kingFirst.Option1 == 0
                  && kingFirst.Option6 == 0 && kingFirst.Attribute == 0 && kingFirst.ErrtelOptionLevel == 0
                  && kingFirst.Duration == 0,
                "部署件：袋 1 首件 ItemEx 字段与 XML 原文一致（Index 7221 / Durability 2 / Option0 1）");
            Check(kingSix.AccountLevel.SequenceEqual([1, 1, 1, 1]),
                "部署件：袋 1 AccountLevel0..3 全 1（原版 v17[player[503] + 8] 的门恒过）");
            Check(kingSix.ClassFlags.Count == 16 && kingSix.ClassFlags.All(flag => flag == 1),
                "部署件：袋 1 的 16 个职业旗全 1");
            EventBagExDropInfo kingRuud = skeletonKing.ExConfigs[2].DropInfos.Single();
            Check(kingRuud.Section == 5 && kingRuud.Items.Count == 0
                  && kingRuud.Ruud.Single() is { RuudMin: 10, RuudMax: 100 },
                "部署件：袋 1 Config2 = Section 5 的纯 RUUD 支（10..100，无 ItemEx）");
            Check(skeletonKing.ExConfigs[1].DropInfos.Single().Items.Count == 1,
                "部署件：袋 1 Config1 = Section 7 单件（Death King's Bone）");

            // 职业旗的两种非平凡形态：显式 0（禁该职业）与属性缺失（原版默认 1，不是 0）。
            Check(deployed.TryGetBag(210, out EventItemBag speedBox), "部署件：袋 210 在册（[Speed] Archangel Weapon Box）");
            EventBagExDropInfo speedInfo = speedBox.ExConfigs[0].DropInfos[0];
            Check(speedInfo.SectionRate == 5000, $"部署件：袋 210 SectionRate = {speedInfo.SectionRate}（期望 5000，非满权重）");
            Check(speedInfo.ClassFlags[0] == 0 && speedInfo.ClassFlags[1] == 1 && speedInfo.ClassFlags[2] == 0,
                "部署件：袋 210 职业旗 DW=0 / DK=1 / FE=0（XML 原值，下标序 = sub_1404B5130）");
            Check(speedInfo.ClassFlags[11] == 1 && speedInfo.ClassFlags[12] == 1 && speedInfo.ClassFlags[15] == 1,
                "部署件：袋 210 的 KM/LM/CS 属性**缺失** ⇒ 原版默认 1（LABEL_179），不是 0");

            // 443..451 的 <DropInfo> 把 AccountLevel0..3 各写两遍：原版属性查找取首见，本仓修复支同语义。
            Check(deployed.TryGetBag(443, out EventItemBag elixir)
                  && elixir.ExConfigs[0].DropInfos[0].AccountLevel.SequenceEqual([1, 1, 1, 1]),
                "部署件：袋 443 重名 AccountLevel0..3 去重后仍全 1（保留首见 = 原版 while 链首个 strcmp 命中）");
        }
        finally
        {
            // 静态 State 复位（主自检后续用例读 Current 时不得看到夹具表）
            EventItemBagTable.Install(previous);
            try { Directory.Delete(fixtureDir, recursive: true); } catch (IOException) { }
        }

        return checks;
    }
}
