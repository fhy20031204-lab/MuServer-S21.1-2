using System.Globalization;
using System.Text.RegularExpressions;

namespace MuServer.GameServer;

/// <summary>
/// P0 怪物数据面自检：三张管理/精英/背刺表、技能三表、AI 五表与 MonsterSetBase 全量部署。
/// 合成夹具覆盖 <c>*⇒-1</c>、越界/重复拒收、<c>end</c> 段终结、引号名；部署件覆盖实际行数与
/// 关键样本（0=Lorencia、304 Witch Queen、AI Unit 1 "Monster General"、Noria 地图 3）。
/// </summary>
internal static class SelfTestMonsterDataPlane
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException(message); }
        }

        string temp = Path.Combine(Path.GetTempPath(), "gs-monster-plane-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            // ---------- MonsterManager 夹具：段号/引号名/重复/end ----------
            string managerPath = Path.Combine(temp, "MonsterManager.txt");
            File.WriteAllText(managerPath, """
                0
                //Map Name
                0 "Lorencia"
                1 "Dungeon"
                1 "Duplicate"
                2 "AfterSection"
                end
                3 "AfterEnd"
                """);
            MonsterManagerTable manager = MonsterManagerTable.Load(managerPath);
            Check(manager.Report.Rows == 4 && manager.Report.Loaded == 3 && manager.Report.Duplicates == 1,
                "MonsterManager fixture: duplicate map rejected, end drops trailing row");
            Check(manager.Report.EndSeen, "MonsterManager fixture: end marker seen");
            Check(manager.TryGetName(1, out string dungeon) && dungeon == "Dungeon"
                && !manager.TryGetName(3, out _), "MonsterManager fixture: quoted name kept, post-end row absent");

            // ---------- BackSpining 夹具：*⇒-1、越界、重复、end ----------
            string backPath = Path.Combine(temp, "BackSpining.txt");
            File.WriteAllText(backPath, """
                0
                //MonsterClass Distance
                1 100
                2 *
                2000 9
                1 7
                3 50
                end
                4 60
                """);
            BackSpiningTable back = BackSpiningTable.Load(backPath);
            Check(back.Report.Rows == 5 && back.Report.Loaded == 3
                && back.Report.OutOfRange == 1 && back.Report.Duplicates == 1,
                "BackSpining fixture: out-of-range class and duplicate rejected");
            Check(back.TryGet(2, out int wildcard) && wildcard == -1,
                "BackSpining fixture: '*' maps to -1");
            Check(!back.TryGet(4, out _), "BackSpining fixture: row after end ignored");

            // ---------- EliteMonster 夹具：段 0..4 门 + * 列 ----------
            string elitePath = Path.Combine(temp, "EliteMonster.txt");
            File.WriteAllText(elitePath, """
                0
                1 10 * * * 13 100
                end
                5
                1 10 * * * 13 100
                end
                """);
            EliteMonsterTable elite = EliteMonsterTable.Load(elitePath);
            Check(elite.Report.Rows == 2 && elite.Report.Loaded == 1 && elite.Report.OutOfRange == 1,
                "EliteMonster fixture: section >4 rejected");
            Check(elite.TryGet(0, out IReadOnlyList<EliteMonsterEffect> effects)
                && effects.Count == 1 && effects[0].EffectA == 10 && effects[0].EffectB == -1,
                "EliteMonster fixture: '*' columns are -1");

            // ---------- 技能三表夹具：引号名 / 索引门 / 重复 ----------
            string elementPath = Path.Combine(temp, "MonsterSkillElement.txt");
            File.WriteAllText(elementPath, """
                0
                1 "Stern" 0 10 3 * * * 0 0
                200 "Too High" 0 10 3 * * * 0 0
                1 "Duplicate" 0 10 3 * * * 0 0
                end
                """);
            MonsterSkillElementTable element = MonsterSkillElementTable.Load(elementPath);
            Check(element.Report.Rows == 3 && element.Report.Loaded == 1
                && element.Report.OutOfRange == 1 && element.Report.Duplicates == 1,
                "MonsterSkillElement fixture: index >199 and duplicate rejected");
            Check(element.TryGet(1, out MonsterSkillElementRow stern) && stern.Name == "Stern"
                && stern.IncAndDecType == -1, "MonsterSkillElement fixture: quoted name and '*' kept");

            string unitPath = Path.Combine(temp, "MonsterSkillUnit.txt");
            File.WriteAllText(unitPath, """
                0
                1 "Thunder Break" 1 0 * 6 300 1 * * * *
                1 "Duplicate" 1 0 * 6 300 1 * * * *
                end
                """);
            MonsterSkillUnitTable unit = MonsterSkillUnitTable.Load(unitPath);
            Check(unit.Report.Rows == 2 && unit.Report.Loaded == 1 && unit.Report.Duplicates == 1,
                "MonsterSkillUnit fixture: duplicate index rejected");
            Check(unit.TryGet(1, out MonsterSkillUnitRow thunder) && thunder.ScopeAngle == -1
                && thunder.ElementSlots.Count == 5, "MonsterSkillUnit fixture: 5 element slots kept");

            string skillPath = Path.Combine(temp, "MonsterSkill.txt");
            File.WriteAllText(skillPath, """
                0
                304 "Witch Queen" 0 4 0 1 * * * * * * * * * * * * * * * *
                2000 "Too High" 0 4 0 1 * * * * * * * * * * * * * * * *
                304 "Duplicate" 0 4 0 1 * * * * * * * * * * * * * * * *
                end
                """);
            MonsterSkillTable skill = MonsterSkillTable.Load(skillPath);
            Check(skill.Report.Rows == 3 && skill.Report.Loaded == 1
                && skill.Report.OutOfRange == 1 && skill.Report.Duplicates == 1,
                "MonsterSkill fixture: monster >1999 and duplicate rejected");
            Check(skill.TryGet(304, out MonsterSkillRow queen) && queen.Name == "Witch Queen"
                && queen.Types.Count == 10 && queen.Units.Count == 10
                && queen.Types[0] == 0 && queen.Units[0] == 4,
                "MonsterSkill fixture: 10 type/unit pairs and quoted name kept");

            // ---------- AI 夹具：Automata 越界 / Unit 引号 + DelayTime ----------
            string automataPath = Path.Combine(temp, "MonsterAIAutomata.txt");
            File.WriteAllText(automataPath, """
                0
                1 "General -> Go" 0 0 1 0 100 * * 1000
                1 "Bad Priority" 30 0 1 0 100 * * 1000
                end
                """);
            string aiElementPath = Path.Combine(temp, "MonsterAIElement.txt");
            File.WriteAllText(aiElementPath, """
                0
                1 "General Condition" 0 1 100 1000 * * *
                end
                """);
            string aiGroupPath = Path.Combine(temp, "MonsterAIGroup.txt");
            File.WriteAllText(aiGroupPath, """
                0
                1 0 340 0 10 11 31 2 0 34 110 77 * 1
                end
                """);
            string aiRulePath = Path.Combine(temp, "MonsterAIRule.txt");
            File.WriteAllText(aiRulePath, """
                0
                end
                """);
            string aiUnitPath = Path.Combine(temp, "MonsterAIUnit.txt");
            File.WriteAllText(aiUnitPath, """
                0
                1 "Monster General" 1700 1 1 8 3 5 4 * * *
                end
                """);
            MonsterAiTables ai = MonsterAiTables.Load(automataPath, aiElementPath, aiGroupPath,
                aiRulePath, aiUnitPath);
            Check(ai.AutomataReport.Rows == 2 && ai.AutomataReport.Loaded == 1
                && ai.AutomataReport.OutOfRange == 1, "AI Automata fixture: priority >29 rejected");
            Check(ai.TryGetUnit(1, out MonsterAiUnitRow general) && general.Name == "Monster General"
                && general.DelayTime == 1700 && general.AiClassAvoid == 4,
                "AI Unit fixture: quoted name, DelayTime and '*' class kept");
            Check(ai.RuleReport.Ok && ai.RuleReport.Loaded == 0,
                "AI Rule fixture: empty table loads as 0 rows without error");
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }

        // ---------- 部署件实测 ----------
        string root = Path.Combine(AppContext.BaseDirectory, "Data", "Monster");
        MonsterManagerTable shippedManager = MonsterManagerTable.Load(Path.Combine(root, "MonsterManager.txt"));
        Check(shippedManager.Report.Loaded == 126 && shippedManager.Report.Rejected == 0
            && shippedManager.TryGetName(0, out string lorencia) && lorencia == "Lorencia"
            && shippedManager.TryGetName(1, out string dungeonName) && dungeonName == "Dungeon",
            $"Shipped MonsterManager: 126 rows, 0=Lorencia/1=Dungeon (loaded {shippedManager.Report.Loaded})");

        EliteMonsterTable shippedElite = EliteMonsterTable.Load(Path.Combine(root, "EliteMonster.txt"));
        Check(shippedElite.Report.Loaded == 10 && shippedElite.Report.Rejected == 0,
            $"Shipped EliteMonster: 10 rows (loaded {shippedElite.Report.Loaded})");

        BackSpiningTable shippedBack = BackSpiningTable.Load(Path.Combine(root, "BackSpining.txt"));
        Check(shippedBack.Report.Ok && shippedBack.Report.Rows == 0 && shippedBack.Report.Loaded == 0,
            "Shipped BackSpining: 0 data rows, no false error");
        Check(!shippedBack.TryGet(58, out _), "Shipped BackSpining: no invented Tantalos row");

        MonsterSkillTable shippedSkill = MonsterSkillTable.Load(Path.Combine(root, "Skill", "MonsterSkill.txt"));
        Check(shippedSkill.Report.Loaded == 138 && shippedSkill.TryGet(304, out MonsterSkillRow witch)
            && witch.Name == "Witch Queen" && witch.Types.Count == 10 && witch.Units.Count == 10,
            $"Shipped MonsterSkill: 138 rows, 304 Witch Queen with 10 pairs (loaded {shippedSkill.Report.Loaded})");

        MonsterSkillUnitTable shippedUnit = MonsterSkillUnitTable.Load(
            Path.Combine(root, "Skill", "MonsterSkillUnit.txt"));
        Check(shippedUnit.Report.Loaded == 156 && shippedUnit.TryGet(1, out _),
            $"Shipped MonsterSkillUnit: 156 rows (loaded {shippedUnit.Report.Loaded})");

        MonsterSkillElementTable shippedElement = MonsterSkillElementTable.Load(
            Path.Combine(root, "Skill", "MonsterSkillElement.txt"));
        Check(shippedElement.Report.Rows == 163 && shippedElement.Report.Loaded == 157
            && shippedElement.Report.Duplicates == 6 && shippedElement.TryGet(1, out _),
            $"Shipped MonsterSkillElement: 163 rows => 157 loaded, 6 duplicate indexes rejected " +
            $"(loaded {shippedElement.Report.Loaded}/dups {shippedElement.Report.Duplicates})");

        MonsterAiTables shippedAi = MonsterAiTables.Load(
            Path.Combine(root, "AI", "MonsterAIAutomata.txt"),
            Path.Combine(root, "AI", "MonsterAIElement.txt"),
            Path.Combine(root, "AI", "MonsterAIGroup.txt"),
            Path.Combine(root, "AI", "MonsterAIRule.txt"),
            Path.Combine(root, "AI", "MonsterAIUnit.txt"));
        Check(shippedAi.AutomataReport.Loaded == 210 && shippedAi.ElementReport.Loaded == 69
            && shippedAi.GroupReport.Loaded == 81 && shippedAi.RuleReport.Loaded == 0
            && shippedAi.UnitReport.Loaded == 53,
            "Shipped AI tables: 210/69/81/0/53 rows");
        Check(shippedAi.TryGetUnit(1, out MonsterAiUnitRow shippedGeneral)
            && shippedGeneral.Name == "Monster General" && shippedGeneral.DelayTime == 1700,
            "Shipped AI Unit: 1 Monster General DelayTime 1700");

        // ---------- MonsterSetBase：目录 all 模式 ----------
        string spawnDirectory = Path.Combine(root, "MonsterSetBase");
        MonsterDirectoryLoad load = MonsterSpawnDirectory.Load(spawnDirectory, MonsterSpawnDirectory.AllMaps);
        var mapFiles = new Regex(@"^(?<map>[0-9]{3}) - .*\.xml$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        int distinctMaps = Directory.EnumerateFiles(spawnDirectory, "*.xml")
            .Select(path => mapFiles.Match(Path.GetFileName(path)))
            .Where(match => match.Success)
            .Select(match => int.Parse(match.Groups["map"].Value, CultureInfo.InvariantCulture))
            .Where(map => map < MapCollisionTables.MapSlotCount)
            .Distinct().Count();
        Check(load.Maps.Count == distinctMaps && load.Maps.All(map => map.Status == "loaded"),
            $"MonsterSetBase all: loaded {load.Maps.Count}/{distinctMaps} maps; " +
            string.Join("; ", load.Maps.Where(map => map.Status != "loaded")
                .Select(map => $"{map.Map}:{map.Status}:{map.Error}")));
        int quantity = load.Spawns.Sum(spawn => spawn.Quantity);
        Check(quantity == 15086 && quantity <= GameObjectTable.NonPlayerSlotCount,
            $"MonsterSetBase all: measured quantity {quantity} (expected 15086, cap 20000)");
        MonsterMapSpawnLoad noria = load.Maps.Single(map => map.Map == 3);
        Check(noria.Status == "loaded" && noria.Rows > 0,
            "MonsterSetBase map 3 (Noria): nested-comment file loads");
        Check(load.Spawns.Count(spawn => spawn.Map == 1) > 0, "MonsterSetBase map 1 (Dungeon): spawns present");

        IReadOnlyDictionary<int, MonsterDefinition> definitions =
            MonsterSpawnData.LoadDefinitions(Path.Combine(root, "Monster.xml"));
        Check(load.Spawns.Any(spawn => definitions.ContainsKey(spawn.Class)),
            "MonsterSetBase: at least one spawn class resolves in Monster.xml definitions");
        // 全量部署的 15,086 条刷点里，活动图（18-23/39/53/58/65-68/97/102-106）只有 NPC 行；
        // 没有任何 ObjectType=Monster 的行命中 0x1403EF9A0 排除族 ⇒ MonsterWorld 构造不会抛。
        int unsupportedMonsterRows = load.Spawns.Count(spawn => spawn.ObjectType == GameObject.ObjectTypeMonster
            && definitions.TryGetValue(spawn.Class, out MonsterDefinition? definition)
            && !MonsterWorld.SupportsOrdinaryRegenForTest(spawn, definition));
        Check(unsupportedMonsterRows == 0,
            $"MonsterSetBase all: no unsupported ordinary-monster rows before MonsterWorld " +
            $"(measured {unsupportedMonsterRows})");

        // ---------- 编排装载：Path.dat 键解析 + 缺件时 TryGet 恒 false ----------
        MonsterDataPlane plane = MonsterDataPlane.Load(new GameServerConfig(),
            Path.Combine(AppContext.BaseDirectory, "Data", "GameServerInfo - Path.dat"), null);
        Check(plane.Manager is not null && plane.Elite is not null && plane.BackSpining is not null
            && plane.SkillElement is not null && plane.SkillUnit is not null && plane.Skill is not null
            && plane.Ai is not null, "MonsterDataPlane: all eleven tables resolved through Path.dat");
        Check(plane.TryGetMonsterName(0, out string planeLorencia) && planeLorencia == "Lorencia"
            && plane.TryGetSkill(304, out MonsterSkillRow planeWitch) && planeWitch.Name == "Witch Queen",
            "MonsterDataPlane: TryGet delegates to the loaded tables");
        // ★ 2026-11-01：两个遗留解析器必须真的经编排装载器物化（Path.dat 键 + 硬编码路径两条不同路）。
        Check(plane.KanturuSetBase is not null && plane.KanturuSetBase.Rows.Count == 87,
            "MonsterDataPlane: ★ KanturuMonsterSetBase 经 [PathInfo] 键装载 87 行" +
            $"（实得 {(plane.KanturuSetBase is null ? "<null>" : plane.KanturuSetBase.Rows.Count.ToString())}）");
        Check(plane.TryGetKanturuStage(0, out IReadOnlyList<KanturuStageSpawnRow> planeStage0)
            && planeStage0.Count == 41 && planeStage0[0].Monster == 364 && planeStage0[0].Map == 39,
            "MonsterDataPlane: ★ Kanturu Stage 0 = 41 行、首行 Monster 364 / Map 39（文件实测）");
        Check(plane.MovePath is not null && plane.MovePath.Count == 221,
            "MonsterDataPlane: ★ MovePath_35 经硬编码路径装载 221 行" +
            $"（实得 {(plane.MovePath is null ? "<null>" : plane.MovePath.Count.ToString())}）");
        Check(plane.TryGetMovePathSlot(0, out MovePathRow planeSlot0)
            && planeSlot0.State == 3 && planeSlot0.Map == 34 && planeSlot0.X == 43 && planeSlot0.Y == 61,
            "MonsterDataPlane: ★ MovePath 槽 0 = 3/34/43/61（文件首条数据行）");

        var missingConfig = new GameServerConfig
        {
            MonsterManagerDataPath = Path.Combine(temp, "absent-manager.txt"),
            EliteMonsterDataPath = Path.Combine(temp, "absent-elite.txt"),
            BackSpiningDataPath = Path.Combine(temp, "absent-back.txt"),
            MonsterSkillDataPath = Path.Combine(temp, "absent-skill.txt"),
            MonsterSkillUnitDataPath = Path.Combine(temp, "absent-unit.txt"),
            MonsterSkillElementDataPath = Path.Combine(temp, "absent-element.txt"),
            MonsterAIAutomataDataPath = Path.Combine(temp, "absent-a.txt"),
            MonsterAIElementDataPath = Path.Combine(temp, "absent-e.txt"),
            MonsterAIGroupDataPath = Path.Combine(temp, "absent-g.txt"),
            MonsterAIRuleDataPath = Path.Combine(temp, "absent-r.txt"),
            MonsterAIUnitDataPath = Path.Combine(temp, "absent-u.txt"),
            KanturuMonsterSetBaseDataPath = Path.Combine(temp, "absent-kanturu.txt")
        };
        MonsterDataPlane missingPlane = MonsterDataPlane.Load(missingConfig,
            Path.Combine(temp, "absent-path.dat"), null);
        Check(missingPlane.Manager is null && missingPlane.Skill is null && missingPlane.Ai is null
            && missingPlane.KanturuSetBase is null
            && !missingPlane.TryGetMonsterName(0, out _) && !missingPlane.TryGetSkill(304, out _)
            && !missingPlane.TryGetBackSpiningDistance(1, out _)
            && !missingPlane.TryGetKanturuStage(0, out _),
            "MonsterDataPlane: missing tables stay null and every TryGet is false");
        // MovePath 走硬编码路径（不读配置）⇒ 缺配置不会让它缺席；这里只断言它独立于路径表配置。
        Check(missingPlane.MovePath is not null && missingPlane.MovePath.Count == 221,
            "MonsterDataPlane: ★ MovePath 走硬编码路径 ⇒ 与「所有 Path.dat 键全落空」的夹具并存" +
            "（原版 sub_1403D3590 同样不经键面）");

        return checks;
    }
}
