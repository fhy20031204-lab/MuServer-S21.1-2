namespace MuServer.GameServer;

/// <summary>
/// P0 怪物数据面装载编排（<c>MonsterManager / EliteMonster / BackSpining / Skill×3 / AI×5</c>）。
///
/// <para>路径优先走 <c>GameServerConfig.ResolvePathInfo</c>（<c>GameServerInfo - Path.dat</c>
/// 的 <c>[PathInfo]</c> 键，与 Quest 三件同款）；缺件不致命：对应表保持 <c>null</c>，
/// 所有 <c>TryGet</c> 恒 false，并在日志里打 WARN。装载顺序与原版一致
/// （Manager/Elite/BackSpining → SkillElement/Unit/Skill → AI），表间无依赖。</para>
///
/// <para><b>接线状态</b>：本类负责装载与查询，运行时由各消费者驱动。
/// AI/技能表已由 MonsterAiAutomata、MonsterSkillCasting 和 MonsterWorld 消费；
/// Elite/BackSpining 等剩余表仍未接行为，不能把全量装载当作全量玩法验收。</para>
/// </summary>
internal sealed class MonsterDataPlane
{
    private MonsterDataPlane() { }

    public MonsterManagerTable? Manager { get; private init; }
    public EliteMonsterTable? Elite { get; private init; }
    public BackSpiningTable? BackSpining { get; private init; }
    public MonsterSkillElementTable? SkillElement { get; private init; }
    public MonsterSkillUnitTable? SkillUnit { get; private init; }
    public MonsterSkillTable? Skill { get; private init; }
    public MonsterAiTables? Ai { get; private init; }

    /// <summary>★ 2026-11-01：坎图鲁阶段刷怪表（<c>sub_1403A9090</c>，Path.dat 键
    /// <c>[PathInfo] KanturuMonsterSetBase</c>）。原版编排器 <c>sub_14043E940</c> 把它排在
    /// MonsterManager 之后、<c>sub_1403D9AD0</c>（MonsterSetBase 目录扫描）之前。
    /// 消费方 = <c>sub_1403A9330</c>（Kanturu 阶段放怪），属未复刻的运行时子系统 ⇒ 本仓接而未消费。</summary>
    public KanturuStageSpawnTable? KanturuSetBase { get; private init; }

    /// <summary>★ 2026-11-01：MovePath_35.dat（<c>sub_1403D3590</c>，原版由 MonsterAIElement
    /// 装载器末尾<b>硬编码路径</b>追加读取，不读 Path.dat 键）。
    /// 消费方在原版走指针间接（伪码库里 <c>unk_149E38DE0</c> 只有装载器一处引用）⇒ 接而未消费。</summary>
    public MovePathTable? MovePath { get; private init; }

    public bool TryGetKanturuStage(int stage, out IReadOnlyList<KanturuStageSpawnRow> rows)
    {
        if (KanturuSetBase is not null) { return KanturuSetBase.TryGetStageRows(stage, out rows); }
        rows = [];
        return false;
    }

    public bool TryGetMovePathSlot(int slot, out MovePathRow row)
    {
        if (MovePath is not null) { return MovePath.TryGetSlot(slot, out row); }
        row = null!;
        return false;
    }

    public bool TryGetMonsterName(int map, out string name)
    {
        if (Manager is not null) { return Manager.TryGetName(map, out name); }
        name = string.Empty;
        return false;
    }

    public bool TryGetEliteEffects(int effectType, out IReadOnlyList<EliteMonsterEffect> effects)
    {
        if (Elite is not null) { return Elite.TryGet(effectType, out effects); }
        effects = [];
        return false;
    }

    public bool TryGetBackSpiningDistance(int monsterClass, out int distance)
    {
        if (BackSpining is not null) { return BackSpining.TryGet(monsterClass, out distance); }
        distance = 0;
        return false;
    }

    public bool TryGetSkill(int monster, out MonsterSkillRow row)
    {
        if (Skill is not null) { return Skill.TryGet(monster, out row); }
        row = null!;
        return false;
    }

    public static MonsterDataPlane Load(GameServerConfig config, string pathInfoFile, ServerLog? log)
    {
        string baseDirectory = AppContext.BaseDirectory;
        MonsterManagerTable? manager = TryLoad("MonsterManager", "MonsterManager", config.MonsterManagerDataPath,
            pathInfoFile, baseDirectory, MonsterManagerTable.Load, log);
        EliteMonsterTable? elite = TryLoad("EliteMonster", "EliteMonster", config.EliteMonsterDataPath,
            pathInfoFile, baseDirectory, EliteMonsterTable.Load, log);
        BackSpiningTable? backSpining = TryLoad("BackSpining", "BackSpining", config.BackSpiningDataPath,
            pathInfoFile, baseDirectory, BackSpiningTable.Load, log);
        MonsterSkillElementTable? skillElement = TryLoad("MonsterSkillElement", "MonsterSkillElement",
            config.MonsterSkillElementDataPath, pathInfoFile, baseDirectory, MonsterSkillElementTable.Load, log);
        MonsterSkillUnitTable? skillUnit = TryLoad("MonsterSkillUnit", "MonsterSkillUnit",
            config.MonsterSkillUnitDataPath, pathInfoFile, baseDirectory, MonsterSkillUnitTable.Load, log);
        MonsterSkillTable? skill = TryLoad("MonsterSkill", "MonsterSkill", config.MonsterSkillDataPath,
            pathInfoFile, baseDirectory, MonsterSkillTable.Load, log);

        // ★ 2026-11-01：坎图鲁阶段刷怪表（sub_1403A9090）。原版编排器 sub_14043E940 的次序 =
        //   AI 五表 → Monster → MonsterManager → **KanturuMonsterSetBase** → MonsterSetBase 目录扫描。
        //   缺件 ⇒ null，TryGetKanturuStage 恒 false（与原版「装不上就 0 行」同形，不伪造阶段）。
        KanturuStageSpawnTable? kanturu = TryLoad("KanturuMonsterSetBase", "KanturuMonsterSetBase",
            config.KanturuMonsterSetBaseDataPath, pathInfoFile, baseDirectory,
            KanturuStageSpawnTable.Parse, log);

        // ★ 2026-11-01：MovePath_35.dat（sub_1403D3590）。原版**硬编码**路径
        //   `Monster\AI\MovePath\MovePath_35.dat`（不读 Path.dat），由 MonsterAIElement
        //   装载器 sub_1403D0650 末尾追加调用 ⇒ 这里从同一基准目录拼，不走键面。
        MovePathTable? movePath = null;
        try
        {
            string movePathFile = Path.Combine(baseDirectory, "Data",
                MovePathTable.RelativePath.Replace('\\', Path.DirectorySeparatorChar));
            if (!File.Exists(movePathFile))
            {
                // 原版 fopen 失败 ⇒ "[%s] MemScript open failed"，表保持 0 行。
                log?.Warn($"[MonsterTable] MovePath_35 missing: {movePathFile}（原版 sub_1403D3590 硬编码路径）");
            }
            else
            {
                movePath = MovePathTable.Parse(movePathFile);
                LogReport(GetReport(movePath, "MovePath_35"), log);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException)
        {
            log?.Warn($"[MonsterTable] MovePath_35 unavailable: {exception.Message}");
        }

        MonsterAiTables? aiTables = null;
        string automata = Resolve("MonsterAIAutomata", config.MonsterAIAutomataDataPath, pathInfoFile,
            baseDirectory, log);
        string element = Resolve("MonsterAIElement", config.MonsterAIElementDataPath, pathInfoFile,
            baseDirectory, log);
        string group = Resolve("MonsterAIGroup", config.MonsterAIGroupDataPath, pathInfoFile,
            baseDirectory, log);
        string rule = Resolve("MonsterAIRule", config.MonsterAIRuleDataPath, pathInfoFile,
            baseDirectory, log);
        string unit = Resolve("MonsterAIUnit", config.MonsterAIUnitDataPath, pathInfoFile,
            baseDirectory, log);
        try
        {
            aiTables = MonsterAiTables.Load(automata, element, group, rule, unit);
            LogReport(aiTables.AutomataReport, log);
            LogReport(aiTables.ElementReport, log);
            LogReport(aiTables.GroupReport, log);
            LogReport(aiTables.RuleReport, log);
            LogReport(aiTables.UnitReport, log);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException)
        {
            log?.Warn($"[MonsterTable] MonsterAI* unavailable: {exception.Message}");
        }

        return new MonsterDataPlane
        {
            Manager = manager,
            Elite = elite,
            BackSpining = backSpining,
            SkillElement = skillElement,
            SkillUnit = skillUnit,
            Skill = skill,
            Ai = aiTables,
            KanturuSetBase = kanturu,
            MovePath = movePath
        };
    }

    private static T? TryLoad<T>(string name, string key, string fallback, string pathInfoFile,
        string baseDirectory, Func<string, T> load, ServerLog? log) where T : class
    {
        string path = Resolve(key, fallback, pathInfoFile, baseDirectory, log);
        try
        {
            T table = load(path);
            LogReport(GetReport(table, name), log);
            return table;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException)
        {
            log?.Warn($"[MonsterTable] {name} unavailable: {exception.Message}; file={path}");
            return null;
        }
    }

    private static string Resolve(string key, string fallback, string pathInfoFile,
        string baseDirectory, ServerLog? log)
    {
        string path = GameServerConfig.ResolvePathInfo(pathInfoFile, key, fallback,
            baseDirectory, out _);
        if (!File.Exists(path))
        {
            log?.Warn($"[MonsterTable] {key} missing: {path}");
        }
        return path;
    }

    private static MonsterTableReport GetReport(object table, string name) => table switch
    {
        MonsterManagerTable manager => manager.Report,
        EliteMonsterTable elite => elite.Report,
        BackSpiningTable backSpining => backSpining.Report,
        MonsterSkillElementTable element => element.Report,
        MonsterSkillUnitTable unit => unit.Report,
        MonsterSkillTable skill => skill.Report,
        // ★ 2026-11-01：两个遗留解析器的报告形状不同（各自只保留装载期需要的计数），
        //   故这里把它们的字段映射到统一的 MonsterTableReport 上，便于同一行日志格式。
        KanturuStageSpawnTable kanturu => new(name, kanturu.Report.Rows, kanturu.Report.Loaded,
            kanturu.Report.Rejected + kanturu.Report.CapacityRejects, kanturu.Report.Duplicates,
            kanturu.Report.OutOfRange, kanturu.Report.EndSeen, null),
        MovePathTable movePath => new(name, movePath.Report.Rows, movePath.Report.Loaded,
            movePath.Report.Rejected + movePath.Report.CapacityRejects, 0, 0,
            movePath.Report.EndSeen, null),
        _ => new MonsterTableReport(name, 0, 0, 0, 0, 0, false, "report unavailable")
    };

    private static void LogReport(MonsterTableReport report, ServerLog? log)
    {
        if (!report.Ok)
        {
            log?.Warn($"[MonsterTable] {report.Name} unavailable ({report.Error})");
            return;
        }
        string level = report.Rejected > 0 ? "WARN" : "INFO";
        string message = $"[MonsterTable] {report.Name} {report.Summary}";
        if (level == "WARN") { log?.Warn(message); } else { log?.Info(message); }
    }
}
