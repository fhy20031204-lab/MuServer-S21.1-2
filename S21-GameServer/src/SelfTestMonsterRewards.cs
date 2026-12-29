using System.Buffers.Binary;

namespace MuServer.GameServer;

internal static class SelfTestMonsterRewards
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("monster-rewards: " + message); }
        }

        FormulaTable? previous = FormulaTable.Current;
        try
        {
            string formulaPath = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt");
            FormulaTable table = FormulaTable.Load(formulaPath, null, out string? formulaError);
            Check(formulaError is null && table.Sections.Count > 0,
                $"deployed Formula.txt loads in a standalone process (error={formulaError ?? "none"})");
            FormulaTable.Install(table);

            // ---- ★ G-10/11 地图开放门：MapManager 68B 行的 +0/+56（sub_1403AFEA0 → dword_143265588）----
            MonsterRewardMapRates mapRows = MonsterRewardMapRates.Parse(
            [
                "0  0 12 100 100 1000 0 0 100 1 1 1 1 1 0 1 //Lorencia",
                "63 0 12 100 100 1000 0 0 100 1 1 1 1 1 1 1 //Gens battle map",
                "244 0 12 100 100 1000 0 0 100 1 1 1 1 1 -1 1 //last covered map",
            ]);
            Check(!mapRows.IsGateClosedToNonGens(0) && mapRows.IsGateClosedToNonGens(63)
                  && !mapRows.IsGateClosedToNonGens(244)
                  && !mapRows.IsGateClosedToNonGens(245)
                  && mapRows.IsGateClosedToNonGens(200),
                "map gate: GensBattle=1 rejects, 0/-1 allow, target>=245 skips, uncovered rows keep the all-1 initializer");
            Check(mapRows.GateRowCount == 3, "map gate: +0/+56 kept for every MapManager row");
            Check(!new MonsterRewardMapRates().IsGateClosedToNonGens(63),
                "map gate: an unloaded MapManager does not hard-close every map");

            var tradeMaps = MonsterRewardMapRates.Parse([
                "60 0 12 100 100 0 0 0 100 1 1 1 0 0 0 1",
                "61 0 12 100 100 0 0 0 100 1 1 0 1 1 0 1",
                "62 0 12 100 100 0 0 0 100 1 1 -1 1 1 0 1"]);
            Check(tradeMaps.IsTradeEnabled(60) && !tradeMaps.IsTradeEnabled(61)
                && !tradeMaps.IsTradeEnabled(62) && tradeMaps.IsTradeEnabled(63)
                && !tradeMaps.IsTradeEnabled(245) && !tradeMaps.IsTradeEnabled(-1),
                "trade getter reads column11, accepts only1, and retains native all1 initializer for missing rows");
            Check(TradePartyProtocol.IsTradeMapForbidden(9) && TradePartyProtocol.IsTradeMapForbidden(11)
                && TradePartyProtocol.IsTradeMapForbidden(23) && TradePartyProtocol.IsTradeMapForbidden(65)
                && TradePartyProtocol.IsTradeMapForbidden(68) && TradePartyProtocol.IsTradeMapForbidden(82)
                && TradePartyProtocol.IsTradeMapForbidden(90) && TradePartyProtocol.IsTradeMapForbidden(103)
                && TradePartyProtocol.IsTradeMapForbidden(106) && TradePartyProtocol.IsTradeMapForbidden(7000)
                && TradePartyProtocol.IsTradeMapForbidden(10999), "native trade event-map bans include both range endpoints");
            Check(!TradePartyProtocol.IsTradeMapForbidden(0) && !TradePartyProtocol.IsTradeMapForbidden(10)
                && !TradePartyProtocol.IsTradeMapForbidden(24) && !TradePartyProtocol.IsTradeMapForbidden(69)
                && !TradePartyProtocol.IsTradeMapForbidden(81) && !TradePartyProtocol.IsTradeMapForbidden(91)
                && !TradePartyProtocol.IsTradeMapForbidden(102) && !TradePartyProtocol.IsTradeMapForbidden(107)
                && !TradePartyProtocol.IsTradeMapForbidden(6999) && !TradePartyProtocol.IsTradeMapForbidden(11000),
                "native trade ban boundaries do not expand into neighboring maps");

            Check(MonsterRewards.ScaleExperience(100, 10, 100) == 1000,
                "reward seed applies account and runtime rates before award eligibility");
            Check(MonsterRewards.ScaleExperience(int.MaxValue, int.MaxValue, int.MaxValue) == int.MaxValue,
                "large reward rates saturate without integer overflow");
            Check(MonsterRewards.GoldAmount(1000, 50) == 500
                && MonsterRewards.GoldAmount(long.MaxValue, int.MaxValue) == int.MaxValue,
                "gold scaling has its own seed and saturating intermediate");
            Check(MonsterRewards.GoldAmount(-1, 50) == 0 && MonsterRewards.GoldAmount(1000, 0) == 0,
                "invalid seed and disabled amount rate do not create gold");

            Check(MonsterRewards.MoneyDropRollSucceeds(0, 0),
                "MoneyRate=0 normalizes its native divisor to one, so roll zero passes");
            Check(!MonsterRewards.MoneyDropRollSucceeds(-1, 0), "negative MoneyRate cannot enable gold");
            Check(MonsterRewards.MoneyDropRollSucceeds(10, 0)
                && MonsterRewards.MoneyDropRollSucceeds(10, 9),
                "positive MoneyRate preserves accepted roll values below the existing cutoff");
            Check(!MonsterRewards.MoneyDropRollSucceeds(10, 10)
                && !MonsterRewards.MoneyDropRollSucceeds(20, 10),
                "rolls at or above the existing cutoff are rejected");
            Check(!MonsterRewards.MoneyDropRollSucceeds(10, -1)
                && !MonsterRewards.MoneyDropRollSucceeds(10, 20)
                && !MonsterRewards.MoneyDropRollSucceeds(0, 1),
                "out-of-range roll inputs are rejected");

            // ---- ★ G-02 普通掉落（同一原生函数 sub_1403C1540 的物品支）----
            Check(MonsterRewards.ItemDropThreshold(100, 40, 100) == 40,
                "S21 vector: MapManager[4]=100 x ItemDropRate_AL=40 x player baseline 100 => threshold 40");
            Check(MonsterRewards.ItemDropThreshold(100, 40, 150) == 60
                && MonsterRewards.ItemDropThreshold(50, 40, 100) == 20,
                "threshold scales with the player rate sum and with the map ItemDropRate column");
            Check(MonsterRewards.ItemDropThreshold(100, 0, 100) == 0
                && MonsterRewards.ItemDropThreshold(100, 40, 0) == 0,
                "a missing AL rate or a zero player baseline disables ordinary drops (native missing-key default)");
            Check(MonsterRewards.ItemDropThreshold(100, 40, 100, 200) == 80
                && MonsterRewards.ItemDropThreshold(100, 40, 100, 100) == 40,
                "the sub_1402D49C0 type-2 slot is an identity at 100 and multiplies at 200 (G-21 hook)");
            Check(MonsterRewards.ItemDropThreshold(1000, 1000, 1000) == 100000
                && MonsterRewards.ItemDropThreshold(int.MaxValue, int.MaxValue, int.MaxValue) == int.MaxValue,
                "large drop rates truncate per stage and saturate without overflow");
            Check(MonsterRewards.ItemDropThreshold(-5, 40, 100) == 0
                && MonsterRewards.ItemDropThreshold(100, -5, 100) == 0,
                "negative rate inputs are clamped to zero rather than flipping the threshold sign");

            Check(MonsterRewards.ItemDropRollSucceeds(130, 39, 40)
                && MonsterRewards.ItemDropRollSucceeds(0, 0, 40),
                "S21 vector: Bull Fighter ItemRate=130 accepts roll 39 under threshold 40; ItemRate 0 normalizes to divisor 1");
            Check(!MonsterRewards.ItemDropRollSucceeds(130, 40, 40)
                && !MonsterRewards.ItemDropRollSucceeds(130, 0, 0)
                && !MonsterRewards.ItemDropRollSucceeds(-1, 0, 40),
                "roll at/above the threshold, a zero threshold, and a negative ItemRate all reject");

            Check(MonsterRewards.OrdinaryDropLevel(6144, 9) == 0
                && MonsterRewards.OrdinaryDropLevel(0x1800, 15) == 0
                && MonsterRewards.OrdinaryDropLevel(0x17FF, 9) == 9,
                "item codes >= 0x1800 (orbs/summons, 255 of them in the deployed Item.xml) force drop level 0");

            var rates = ItemOptionRateTable.Parse(
                "0\n//Index Rate0 Rate1 Rate2 Rate3 Comment\n"
                + "0 7000 1500 1000 500 //Level Option (Common)\n1 10000 0 0 0 //Level Option (Exc)\nend\n"
                + "1\n//Index Rate0 Rate1 Comment\n0 9400 600 //Skill Option (Common)\nend\n");
            Check(rates.RowCount == 3 && rates.SectionRowCount(ItemOptionRateTable.SectionLevel) == 2,
                "ItemOptionRate sections and rows are indexed separately");
            Check(rates.Total(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon) == 10000,
                "the deployed Common level row (7000/1500/1000/500) sums to 10000");
            Check(rates.Roll(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon, 0) == 0
                && rates.Roll(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon, 6999) == 0
                && rates.Roll(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon, 7000) == 1
                && rates.Roll(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon, 9500) == 3,
                "the level roll walks cumulative weights exactly like CRandomManager");
            Check(rates.Roll(ItemOptionRateTable.SectionSkill, ItemOptionRateTable.RowCommon, 9399) == 0
                && rates.Roll(ItemOptionRateTable.SectionSkill, ItemOptionRateTable.RowCommon, 9400) == 1,
                "the skill roll honours the deployed 9400/600 split");
            Check(rates.Roll(ItemOptionRateTable.SectionLevel, 1, 5000) == 0
                && rates.Roll(ItemOptionRateTable.SectionLuck, ItemOptionRateTable.RowCommon, 5000) == 0
                && rates.Roll(ItemOptionRateTable.SectionSocket, 9, 5000) == 0,
                "an all-weight row returns column 0, and a missing row degrades to 0 (native leaves the out-param untouched)");
            Check(ItemOptionRateTable.Empty.Roll(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon, 12345) == 0,
                "the empty table (missing ItemOptionRate.txt) degrades every option to 0");
            // 部署件形状锁 —— S20.2-3 与 S21.1-2 该文件逐字节相同（sha256 e7dd584c…），
            // 七节齐备、总行 179；节序 0 Level / 1 Skill / 2 Luck / 3 JoL / 4 Exc / 5 Set / 6 Socket。
            ItemOptionRateTable deployed = ItemOptionRateTable.Load(
                Path.Combine(AppContext.BaseDirectory, "Data", "Item", "ItemOptionRate.txt"), null);
            Check(deployed.RowCount == 179
                && deployed.SectionRowCount(ItemOptionRateTable.SectionLevel) == 49
                && deployed.SectionRowCount(ItemOptionRateTable.SectionSkill) == 9
                && deployed.SectionRowCount(ItemOptionRateTable.SectionLuck) == 19
                && deployed.SectionRowCount(ItemOptionRateTable.SectionJewelOfLife) == 36
                && deployed.SectionRowCount(ItemOptionRateTable.SectionExcellent) == 31
                && deployed.SectionRowCount(ItemOptionRateTable.SectionSet) == 9
                && deployed.SectionRowCount(ItemOptionRateTable.SectionSocket) == 26,
                $"the deployed ItemOptionRate.txt carries all seven sections (49/9/19/36/31/9/26 = 179 rows), got {deployed.RowCount}");
            Check(rates.Roll(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon, -1) == 3
                && rates.Roll(ItemOptionRateTable.SectionLevel, ItemOptionRateTable.RowCommon, 10000) == 0,
                "the roll index is folded into range, so an out-of-range draw cannot escape the row");

            // 候选池：Item.xml 的 Drop/Level 两列 → [Level-2, Level+4] 七个桶（sub_1403D8AC0）。
            ItemTable dropItems = ItemTable.Parse(
                "<ItemList><Section Index=\"0\">"
                + "<Item Index=\"5\" Level=\"10\" Drop=\"1\" Name=\"pool\"/>"
                + "<Item Index=\"6\" Level=\"10\" Drop=\"0\" Name=\"nodrop\"/>"
                + "<Item Index=\"7\" Level=\"1\" Drop=\"1\" Name=\"low\"/>"
                + "<Item Index=\"26\" Level=\"10\" Drop=\"1\" Name=\"exempt\"/>"
                + "</Section></ItemList>");
            ItemDropPool pool = ItemDropPool.Build(dropItems);
            Check(pool.RegisteredCount(8) == 2 && pool.RegisteredCount(14) == 2
                && pool.RegisteredCount(5) == 1 && pool.RegisteredCount(7) == 0
                && pool.RegisteredCount(15) == 0,
                "a droppable item registers into exactly the seven buckets Level-2..Level+4");
            Check(pool.RegisteredCount(10) == 2 && pool.CandidateCount(10) == 1
                && pool.Pick(10, 0) == 5 && pool.Pick(10, 1) == 5,
                "the Common filter drops dword_144561B18-registered code 26, leaving only code 5");
            Check(pool.Pick(15, 0) == -1 && pool.Pick(-1, 0) == -1 && pool.Pick(600, 0) == -1,
                "an empty or out-of-range level bucket yields no item (native falls through to the gold branch)");
            Check(ItemDropPool.Empty.Pick(10, 0) == -1 && ItemDropPool.Empty.TotalRegistered == 0,
                "an unloaded Item.xml leaves the pool empty rather than throwing");

            // 每桶 100 上限 + 原版 `%99` 偏斜（满桶最后一格永不可达）。
            var bulk = new System.Text.StringBuilder("<ItemList><Section Index=\"0\">");
            for (int code = 200; code < 320; code++)
            { bulk.Append($"<Item Index=\"{code}\" Level=\"50\" Drop=\"1\" Name=\"bulk{code}\"/>"); }
            ItemDropPool capped = ItemDropPool.Build(ItemTable.Parse(bulk.Append("</Section></ItemList>").ToString()));
            Check(capped.RegisteredCount(50) == ItemDropPool.BucketCapacity
                && capped.CandidateCount(50) == ItemDropPool.BucketCapacity,
                "a level bucket stops registering at the native 100-slot capacity");
            var reachable = new HashSet<int>();
            for (int roll = 0; roll < 4096; roll++) { reachable.Add(capped.Pick(50, roll)); }
            Check(reachable.Count == 99 && !reachable.Contains(299) && reachable.Contains(298),
                "the native divisor clamp (n99>=100 => 99) leaves the 100th candidate unreachable");

            int upgradeGain = checked((int)MonsterRewards.Threshold(1));
            var attributes = new CharacterAttributes { Level = 1 };
            var grant = MonsterRewards.ApplyExperienceAndBuildFrame(attributes, monster: 123,
                amount: upgradeGain, levelPoints: 5);
            int levels = grant.Levels;
            Check(levels > 0 && attributes.Level > 1 && attributes.LevelUpPoints == levels * 5,
                "experience award crosses the level threshold and applies level points");

            // ★ 2026-11-04 G-06/20/26：果实点上限表（原生 sub_1400059E0 闭式生成 / 读者 sub_14035D440）。
            //   期望值全部由伪码里的字面魔数（0x51EB851F / 0x5DA3F131）手推复算得到，
            //   **不是**从本仓代码回读 —— 脱壳镜像里 off_140BD32A0 静态全 0（运行期建表），PE 直读取不到金标。
            Check(FruitMaxPoints.Lookup(classCode: 0, level: 1) == 2
                    && FruitMaxPoints.Lookup(classCode: 3, level: 1) == 2
                    && FruitMaxPoints.Lookup(classCode: 4, level: 1) == 2,
                "果实上限 L1 三表同为 2（累加器初值 2，未到首个增档点）");
            Check(FruitMaxPoints.Lookup(0, 10) == 4 && FruitMaxPoints.Lookup(0, 20) == 6
                    && FruitMaxPoints.Lookup(0, 100) == 22,
                "果实上限 default：L10=4 / L20=6 / L100=22");
            Check(FruitMaxPoints.Lookup(0, 200) == 50 && FruitMaxPoints.Lookup(3, 200) == 42
                    && FruitMaxPoints.Lookup(4, 200) == 47,
                "果实上限 L200 三表分档：default 50 / class3 42 / class4 47");
            Check(FruitMaxPoints.Lookup(0, 300) == 85 && FruitMaxPoints.Lookup(3, 300) == 70
                    && FruitMaxPoints.Lookup(4, 300) == 77,
                "果实上限 L300：default 85 / class3 70 / class4 77");
            Check(FruitMaxPoints.Lookup(0, 400) == 127 && FruitMaxPoints.Lookup(3, 400) == 100
                    && FruitMaxPoints.Lookup(4, 400) == 115,
                "果实上限末项 L400：default 127 / class3 100 / class4 115");
            // 读者前置 (u16)(Level-1) > 0x18F ⇒ 0 ⇒ Level 只认 1..400；0 与 401 都要归 0。
            Check(FruitMaxPoints.Lookup(0, 0) == 0 && FruitMaxPoints.Lookup(0, 401) == 0
                    && FruitMaxPoints.Lookup(3, 401) == 0 && FruitMaxPoints.Lookup(4, 0) == 0,
                "果实上限 Level 门：0 与 401 ⇒ 0（1..400 之外不查表）");
            bool monotonic = true;
            for (int lv = 2; lv <= FruitMaxPoints.TableEntries && monotonic; lv++)
            {
                monotonic = FruitMaxPoints.Lookup(0, lv) >= FruitMaxPoints.Lookup(0, lv - 1)
                    && FruitMaxPoints.Lookup(3, lv) >= FruitMaxPoints.Lookup(3, lv - 1)
                    && FruitMaxPoints.Lookup(4, lv) >= FruitMaxPoints.Lookup(4, lv - 1);
            }

            Check(monotonic, "三张表随 Level 单调不降（累加器只加不减的结构判据）");

            // ★ 帧面落点：+18/+22 必须真被写进去，且两支恒等（原生两支调的是同一个函数、
            //   而那个函数的第一参数根本没被读）。只测 Lookup 不测帧 = 接没接线无人守。
            var fruitEntity = new GameObject(1, null);
            Check(GameObjectStorage.TrySetU16(fruitEntity, 180, 0)          // Class
                    && GameObjectStorage.TrySetI16(fruitEntity, 184, 200)   // Level
                    && GameObjectStorage.TrySetU16(fruitEntity, 192, 7)     // FruitAddPoint
                    && GameObjectStorage.TrySetU16(fruitEntity, 194, 3),    // FruitSubPoint
                "果实帧夹具：Class/Level/Fruit 两笔可写");
            byte[] levelUpFrame = MonsterRewards.BuildLevelUp(fruitEntity);
            Check(levelUpFrame.Length == 52 && levelUpFrame[0] == 0xC1 && levelUpFrame[3] == 6,
                "升级帧仍是 C1 ⟨52⟩ A0 06 头");
            Check(BinaryPrimitives.ReadUInt16LittleEndian(levelUpFrame.AsSpan(16, 2)) == 7
                    && BinaryPrimitives.ReadUInt16LittleEndian(levelUpFrame.AsSpan(20, 2)) == 3,
                "升级帧 +16/+20 = 果实已用加/减点（7 / 3）");
            Check(BinaryPrimitives.ReadUInt16LittleEndian(levelUpFrame.AsSpan(18, 2)) == 50
                    && BinaryPrimitives.ReadUInt16LittleEndian(levelUpFrame.AsSpan(22, 2)) == 50,
                "升级帧 +18/+22 = 果实上限 50（Class 非 3/4 走 default 表；两支恒等 = 原生同一次查表）");
            GameObjectStorage.TrySetU16(fruitEntity, 180, 3);
            Check(BinaryPrimitives.ReadUInt16LittleEndian(MonsterRewards.BuildLevelUp(fruitEntity).AsSpan(18, 2)) == 42,
                "升级帧 +18 随 Class 换表：Class=3 ⇒ 42");

            byte[] frame = grant.Frame;
            Check(frame.Length == 20 && frame[0] == 0xC3 && frame[1] == 20 && frame[2] == 0x9C,
                "experience award uses the captured C3 9C frame shape");
            Check(BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(3, 2)) == 123
                && BinaryPrimitives.ReadInt64BigEndian(frame.AsSpan(5, 8)) == upgradeGain
                && upgradeGain > 0,
                "the upgrade-tick experience frame retains the nonzero award amount");
            return checks;
        }
        finally
        {
            FormulaTable.Install(previous);
        }
    }
}
