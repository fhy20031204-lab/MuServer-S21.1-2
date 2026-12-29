namespace MuServer.GameServer;

/// <summary>
/// ★ G-29 排期/奖励<b>数据生产者</b> —— <c>Data\Event\BloodCastle.dat</c> 的托管类型化读面。
///
/// <para><b>为什么这条件存在</b>：本仓此前把 BC 的开战时刻判成「证据缺口」，只在
/// <see cref="EventSchedule"/> 留了「槽由调用方注入」的机制腿，交付态因此<b>一个活动都不会跑</b>
/// （ini 里 <c>Schedule=</c> 空 ⇒ 不建控制器）。现场复核推翻该前提：两份厂商包
/// （<c>FULL_BASE_S21.1-2_13.03.2026\Data\Event\</c> 与 <c>MUPAK…\MUS2026\SERVER\Data\Event\</c>）
/// 都有 <c>BloodCastle.dat</c>，sha256 同为 <c>17ad11fe…201f6e72</c> / 1,561 B，
/// 且 <c>GameServerInfo - Path.dat</c> 第 77 行就登记了
/// <c>[PathInfo] BloodCastle = Event\BloodCastle.dat</c> ⇒ 原生 GS 确实打开这个件。</para>
///
/// <para><b>节 → 语义（一手 = 件内 <c>//</c> 列名行本身，不是推断）</b>：
/// <list type="bullet">
/// <item>节 0：<c>WarningTime / NotifyTime / EventTime / CloseTime</c> = <c>5 / 1 / 15 / 4</c> 分钟。
///   这四个名字在原生读者侧同样以<b>字面列名</b>出现（<c>sub_1402D5D50</c> 用 <c>j_strcmp</c>
///   逐条比 "WarningTime"/"NotifyTime"/"EventTime"/"CloseTime" 落到
///   <c>dword_148AAAE04/E08/E0C/E10</c>）⇒ 列名与用途对齐，本仓不必另起名字。</item>
/// <item>节 1：<c>Year / Month / Day / DoW / Hour / Minute / Second</c>，12 行 ⇒ 一天的 12 场。
///   七列与原生排期槽的<b>七个 dword</b> 同形：实例侧 <c>CBloodCastle::SetState_EMPTY</c>
///   （<c>sub_1402D0610</c>）遍历 <c>a1+13656..13664</c> 的 28B 条目，按
///   <c>sub_140439110(&amp;sched, e[0], e[1], e[2], e[4], e[5], e[6], e[3])</c> 入
///   <c>CScheduleManager</c> —— 即 <c>[0]Year [1]Month [2]Day [3]DoW [4]Hour [5]Minute [6]Second</c>，
///   与本节列序<b>逐位一致</b>。</item>
/// <item>节 2/3：<c>Level 0..7</c> 的 <c>ExperienceTable1/2</c> 与 <c>MoneyTable1/2</c> ——
///   按档位的经验/金币对。<b>注意本仓不裁定它是「完场奖励」还是「场内击杀奖励」</b>：
///   件里只有列名，两侧的读者都不在伪码快照；G-29 说的「完场 <c>SpecialValue</c> 奖励」
///   是另一条机制（选袋/并栈/Gremory 兜底），<b>不能</b>靠这两节宣告结案。</item>
/// <item>节 4：<c>Level 0..7</c> 的 <c>GateNpcLife / StatueNpcLife</c> —— 血堡门像/守护神耐久，
///   与 <c>sub_1402D0610</c> 里 <c>"CBloodCastle::ClearMonster"</c> 那 200 槽同族对象，
///   但本仓仍未接血堡战斗面。</item>
/// </list></para>
///
/// <para><b>★ 未闭环处如实登记（别把本类读成「BC 活动已跑起来」）</b>：
/// ① 原生把 <c>*⇒无约束</c> 的<b>读者</b>不在伪码快照里（快照里只有读者
/// <c>sub_1402D0610</c>，<c>a1+13656</c> 的写者零命中，与 G-02「装载器不在快照」同一类缺口）；
/// 而 <c>sub_140439110</c> 的空槽哨兵是 <b>-1</b>（年=-1 取当年、月/日=-1 取 1、时分秒=-1 取 0），
/// 件里 <c>*</c> 与该哨兵如何互换<b>未经一手证明</b> ⇒ 本仓按<b>件自己的约定</b>解释
/// <c>*</c> = 「该维不设约束」，并把它记成待证，不冒认成原生逐字等价。
/// ② BC 件里<b>没有</b>战斗类型列（<c>TryOut/SemiFinal/Final</c> 三档是
/// <c>ChaosCastleSurvival.dat</c> 的形状）⇒ <see cref="BuildScheduleSlots"/> 的档号由调用方给，
/// 本类不替调用方决定。
/// ③ 件装载 ≠ 玩法可用：本类只把「时刻/档位数值」变成有源可依；`EventTime` 与 `CloseTime`
/// 已分别落进行窗与 Clean 窗（<see cref="EventScheduleSlot.CloseMinutes"/>），
/// 奖励的<b>施加腿</b>（<c>SpecialValue</c> 选袋 / Gremory 兜底 / DS <c>0xEC/01</c> 持久提交）
/// 与血堡战斗面（门像/守护神/怪物清理）仍未接，见总账 G-29。</para>
/// </summary>
internal sealed class BloodCastleEventTable
{
    /// <summary>件内四节的固定节号（实测 = 0/1/2/3/4；本类只读 0..4）。</summary>
    public const int SectionPhases = 0;
    public const int SectionSchedule = 1;
    public const int SectionExperience = 2;
    public const int SectionMoney = 3;
    public const int SectionNpcLife = 4;

    /// <summary>权威包的实测规模（自检钉住件不被换掉）。</summary>
    public const int VendorScheduleRowCount = 12;
    public const int VendorRewardLevelCount = 8;

    /// <summary>
    /// 「不分档」占位档号 —— <b>不是</b>取证来的原生常数：BC 件里没有战斗类型列
    /// （<c>TryOut/SemiFinal/Final</c> 三档是 <c>ChaosCastleSurvival.dat</c> 第 1 节的形状）。
    /// <para>本仓 <see cref="EventScheduleSlot.BattleType"/> 只流向阶段日志与
    /// <c>EventActivityController.BattleType</c> 内部状态，<b>不写进任何出站帧</b> ⇒ 用它做
    /// 「单一档」占位不改变对外可观测行为；一旦哪天有帧要吃这个值，必须先回原生取证，别沿用此处。</para>
    /// </summary>
    public const int UntieredBattleType = 1;

    /// <summary>一条排期（七列原样；<see cref="ScheduleRow.IsWildcard"/> 标记该维是 <c>*</c>）。</summary>
    internal readonly record struct ScheduleRow(
        bool YearAny, int Year, bool MonthAny, int Month, bool DayAny, int Day,
        bool DayOfWeekAny, int DayOfWeek, int Hour, int Minute, int Second)
    {
        /// <summary>把 <c>DoW</c> 折成<b>本地</b>星期集合：<c>*</c> ⇒ 全七天；数字按原生 <c>wDay</c> 口径
        /// （1=周一 … 7=周日，与 <see cref="GameServerHost.TryParseScheduleSlot"/> 同一折算）。</summary>
        internal IReadOnlySet<DayOfWeek> Days()
        {
            if (DayOfWeekAny)
            {
                return new HashSet<DayOfWeek>((DayOfWeek[])Enum.GetValues(typeof(DayOfWeek)));
            }

            // 原生 wDay 1..7（周一=1）；越界 ⇒ 空集，交给 EventScheduleSlot.IsValid 丢槽。
            // ★ 折的是 <c>DoW</c> 列，不是「几号」那列 —— 件里 Day 通配时 TryCol 填 0，
            //   误读 Day 会让每一条显式星期排期折成空集被静默丢弃（2026-11-03 R3 复核轮）。
            return DayOfWeek is < 1 or > 7
                ? new HashSet<DayOfWeek>()
                : new HashSet<DayOfWeek> { (DayOfWeek)(DayOfWeek % 7) };
        }
    }

    /// <summary>完场奖励一行（列 1/列 2 原样保留，本类不解释两列之差）。</summary>
    internal readonly record struct LevelPair(int Level, int Value1, int Value2);

    /// <summary>Gate/Statue NPC 耐久一行。</summary>
    internal readonly record struct LevelNpcLife(int Level, int GateNpcLife, int StatueNpcLife);

    public static BloodCastleEventTable Empty { get; } = new();

    public static BloodCastleEventTable Current { get; private set; } = Empty;

    public static void Install(BloodCastleEventTable? table) => Current = table ?? Empty;

    /// <summary>装载期硬错误计数（列名缺失、值非数等）—— 与「件里没有该节」分开登记。</summary>
    /// <remarks>只由装载路径写；槽重建另计于 <see cref="DiscardedSlots"/>，否则调度器每重建一次
    /// 就把坏行数再刷一遍，日志里的非法数不再是装载指标。</remarks>
    public int MalformedRows { get; private set; }

    /// <summary>最近一次槽重建丢弃的排期行数（显式日期那一维 / 槽越界）。</summary>
    public int DiscardedSlots { get; private set; }

    public bool IsLoaded => Schedule.Count > 0;

    public string SourcePath { get; private set; } = string.Empty;

    /// <summary>节 0：<c>WarningTime</c>（提前多少分钟进入可入场等待期）。</summary>
    public int WarningTime { get; private set; }

    /// <summary>节 0：<c>NotifyTime</c>。本类只装载，<b>不</b>推断它该触发什么广播。</summary>
    public int NotifyTime { get; private set; }

    /// <summary>节 0：<c>EventTime</c>（进行中的分钟数）。</summary>
    public int EventTime { get; private set; }

    /// <summary>节 0：<c>CloseTime</c>（收尾清场的分钟数）。</summary>
    public int CloseTime { get; private set; }

    public IReadOnlyList<ScheduleRow> Schedule => _schedule;

    public IReadOnlyList<LevelPair> ExperienceByLevel => _experience;

    public IReadOnlyList<LevelPair> MoneyByLevel => _money;

    public IReadOnlyList<LevelNpcLife> NpcLifeByLevel => _npcLife;

    private readonly List<ScheduleRow> _schedule = [];
    private readonly List<LevelPair> _experience = [];
    private readonly List<LevelPair> _money = [];
    private readonly List<LevelNpcLife> _npcLife = [];

    /// <summary>
    /// 读件。缺件 / 解析失败 ⇒ <see cref="Empty"/> 并落一条 Warn（<b>不</b>抛，也不拿默认值凑一张能跑的表）。
    /// </summary>
    public static BloodCastleEventTable Load(string path, ServerLog? log)
    {
        try
        {
            if (!File.Exists(path))
            {
                log?.Warn($"[BloodCastle] 件缺失 ⇒ 空表（排期无数据生产者）：{path}");
                return Empty;
            }

            string content = File.ReadAllText(path);
            if (!SectionDataFile.TryParse(content, out SectionDataFile file, out string error))
            {
                log?.Warn($"[BloodCastle] 件形非法 ⇒ 空表：{path}：{error}");
                return Empty;
            }

            var table = new BloodCastleEventTable { SourcePath = path };
            table.ReadPhases(file);
            table.ReadSchedule(file);
            table.ReadLevelPairs(file);
            table.ReadNpcLife(file);

            log?.Info($"[BloodCastle] 装载：Warning={table.WarningTime} Notify={table.NotifyTime} "
                + $"Event={table.EventTime} Close={table.CloseTime} 排期={table.Schedule.Count} 行 "
                + $"经验={table.ExperienceByLevel.Count} 金币={table.MoneyByLevel.Count} "
                + $"NPC={table.NpcLifeByLevel.Count}"
                + (table.MalformedRows > 0 ? $" 非法行={table.MalformedRows}" : string.Empty)
                + $" ← {path}");
            return table;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or InvalidDataException or NotSupportedException or System.Xml.XmlException)
        {
            log?.Warn($"[BloodCastle] 读取失败 ⇒ 空表：{path}：{ex.Message}");
            return Empty;
        }
    }

    /// <summary>纯文本入口（台架用，不落盘）。</summary>
    internal static BloodCastleEventTable Parse(string content, out string error)
    {
        if (!SectionDataFile.TryParse(content, out SectionDataFile file, out error))
        {
            return Empty;
        }

        var table = new BloodCastleEventTable { SourcePath = "<inline>" };
        table.ReadPhases(file);
        table.ReadSchedule(file);
        table.ReadLevelPairs(file);
        table.ReadNpcLife(file);
        return table;
    }

    /// <summary>
    /// 把件里的排期折成 <see cref="EventScheduleSlot"/>。<paramref name="battleType"/> 由调用方给
    /// （BC 件里没有该列，见类型注释 ②）；<c>EventTime</c> 作进行分钟数，与节 0 同源。
    /// <para>日期三列（Year/Month/Day）在本仓的槽模型里<b>没有对应维度</b>（原版
    /// <c>CScheduleManager</c> 支持「具体某年某月某日」的一次性场次）⇒ 件里三列全 <c>*</c>
    /// 时无损；一旦出现显式日期，本方法<b>丢槽并计一条</b> <see cref="DiscardedSlots"/>，
    /// 不拿「忽略日期」假装等价。</para>
    /// </summary>
    public List<EventScheduleSlot> BuildScheduleSlots(int battleType)
    {
        var slots = new List<EventScheduleSlot>();
        if (battleType <= 0)
        {
            return slots;
        }

        int duration = Math.Max(1, EventTime);
        int close = Math.Max(1, CloseTime);
        DiscardedSlots = 0;   // 每次重建重新计，不与上一轮累加
        foreach (ScheduleRow row in Schedule)
        {
            if (!row.YearAny || !row.MonthAny || !row.DayAny)
            {
                DiscardedSlots++;
                continue;
            }

            var slot = new EventScheduleSlot(row.Days(), row.Hour, row.Minute, duration, battleType, close);
            if (slot.IsValid)
            {
                slots.Add(slot);
            }
            else
            {
                DiscardedSlots++;
            }
        }

        return slots;
    }

    /// <summary>按等级取完场经验对（节 2）；无该级 ⇒ false。</summary>
    public bool TryExperience(int level, out LevelPair pair) => TryFind(_experience, level, out pair);

    /// <summary>按等级取完场金币对（节 3）；无该级 ⇒ false。</summary>
    public bool TryMoney(int level, out LevelPair pair) => TryFind(_money, level, out pair);

    /// <summary>按等级取 Gate/Statue 耐久（节 4）；无该级 ⇒ false。</summary>
    public bool TryNpcLife(int level, out LevelNpcLife life)
    {
        life = default;
        foreach (LevelNpcLife row in _npcLife)
        {
            if (row.Level == level)
            {
                life = row;
                return true;
            }
        }

        return false;
    }

    private static bool TryFind(List<LevelPair> rows, int level, out LevelPair pair)
    {
        foreach (LevelPair row in rows)
        {
            if (row.Level == level)
            {
                pair = row;
                return true;
            }
        }

        pair = default;
        return false;
    }

    private void ReadPhases(SectionDataFile file)
    {
        if (!file.TryGetSection(SectionPhases, out SectionDataFile.Section phases))
        {
            return;
        }

        phases.TryGetInt("WarningTime", out int warning);
        phases.TryGetInt("NotifyTime", out int notify);
        phases.TryGetInt("EventTime", out int evTime);
        phases.TryGetInt("CloseTime", out int closeTime);
        WarningTime = Math.Max(0, warning);
        NotifyTime = Math.Max(0, notify);
        EventTime = Math.Max(0, evTime);
        CloseTime = Math.Max(0, closeTime);
    }

    private void ReadSchedule(SectionDataFile file)
    {
        if (!file.TryGetSection(SectionSchedule, out SectionDataFile.Section section))
        {
            return;
        }

        for (int r = 0; r < section.RowCount; r++)
        {
            bool yearAny = section.IsWildcard("Year", r);
            bool monthAny = section.IsWildcard("Month", r);
            bool dayAny = section.IsWildcard("Day", r);
            bool dowAny = section.IsWildcard("DoW", r);
            if (!TryCol(section, "Year", r, out int year, yearAny)
                || !TryCol(section, "Month", r, out int month, monthAny)
                || !TryCol(section, "Day", r, out int day, dayAny)
                || !TryCol(section, "DoW", r, out int dow, dowAny)
                || !section.TryGetInt("Hour", r, out int hour)
                || !section.TryGetInt("Minute", r, out int minute)
                || !section.TryGetInt("Second", r, out int second))
            {
                MalformedRows++;
                continue;
            }

            _schedule.Add(new ScheduleRow(yearAny, year, monthAny, month, dayAny, day,
                dowAny, dow, hour, minute, second));
        }
    }

    private void ReadLevelPairs(SectionDataFile file)
    {
        ReadPairSection(file, SectionExperience, "ExperienceTable1", "ExperienceTable2", _experience);
        ReadPairSection(file, SectionMoney, "MoneyTable1", "MoneyTable2", _money);
    }

    private void ReadPairSection(SectionDataFile file, int index, string column1, string column2,
        List<LevelPair> sink)
    {
        if (!file.TryGetSection(index, out SectionDataFile.Section section))
        {
            return;
        }

        for (int r = 0; r < section.RowCount; r++)
        {
            if (!section.TryGetInt("Level", r, out int level)
                || !section.TryGetInt(column1, r, out int v1)
                || !section.TryGetInt(column2, r, out int v2))
            {
                MalformedRows++;
                continue;
            }

            sink.Add(new LevelPair(level, v1, v2));
        }
    }

    private void ReadNpcLife(SectionDataFile file)
    {
        if (!file.TryGetSection(SectionNpcLife, out SectionDataFile.Section section))
        {
            return;
        }

        for (int r = 0; r < section.RowCount; r++)
        {
            if (!section.TryGetInt("Level", r, out int level)
                || !section.TryGetInt("GateNpcLife", r, out int gate)
                || !section.TryGetInt("StatueNpcLife", r, out int statue))
            {
                MalformedRows++;
                continue;
            }

            _npcLife.Add(new LevelNpcLife(level, gate, statue));
        }
    }

    /// <summary>通配列读不成数不算非法 —— 通配时取 0 占位，由 <c>*Any</c> 旗表达语义。</summary>
    private static bool TryCol(SectionDataFile.Section section, string column, int row,
        out int value, bool isWildcard)
    {
        if (isWildcard)
        {
            value = 0;
            return true;
        }

        return section.TryGetInt(column, row, out value);
    }
}
