using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ★ G-29 <b>BossBattle 件面</b> —— <c>Data\Event\BossBattleEvent.xml</c> 的托管读面。
///
/// <para><b>为什么这一族优先</b>：<c>GameServerInfo - Event.dat</c> 的八个 <see cref="EventEnableFamily"/>
/// 开关里，<b>只有</b> <c>BossBattleEventSwitch</c>（槽 15945）在部署件里真的有值（实测 <b>1</b>），
/// 另配 <c>BossBattleEventMinLevel = 800</c>（15946）与 <c>BossBattleMaxUser = 6</c>（15947）。
/// ⇒ 血堡/恶魔广场/苦痛广场那一圈在现网是关的，<b>BossBattle 是出厂唯一被允许开的一族</b>。
/// 而它的时刻/Boss/任务三张表全在这个 XML 里，本仓此前<b>一件都没导入</b>。</para>
///
/// <para><b>件来源（一手）</b>：<c>FULL_BASE_S21.1-2_13.03.2026\Data\Event\BossBattleEvent.xml</c> 与
/// <c>MUPAK…\MUS2026\SERVER\Data\Event\BossBattleEvent.xml</c> <b>逐字节全等</b>
/// （sha256 <c>027fe963cfe3ebe7a0df72d880294c0efabe2ba2d763817bd016757370bdf91e</c>），
/// 路径由 <c>GameServerInfo - Path.dat</c> 第 123 行
/// <c>[PathInfo] BossBattleEvent = Event\BossBattleEvent.xml</c> 给出 ⇒ 本仓走同一个键，不自造路径。</para>
///
/// <para><b>★ 这件同时回证了 R171 挂的一条待证</b>：分节件（<c>BloodCastle.dat</c>）的通配写作
/// <c>*</c>，而本件的 <c>&lt;Info Year="-1" Month="-1" Day="-1" DayOfWeek="-1" …/&gt;</c> 用的是
/// <b>-1</b> —— 与 <c>CScheduleManager</c> 入槽函数 <c>sub_140439110</c> 的空槽哨兵<b>完全同一</b>
/// （年 -1 ⇒ 取当年、月/日 -1 ⇒ 取 1、时分秒 -1 ⇒ 取 0）。两种件形喂同一个哨兵
/// ⇒ R171 登记 ①「<c>*</c> 如何换成 -1 未经一手证明」现在有了强旁证：<c>*</c> 与 -1 是同一语义的两种写法。</para>
///
/// <para><b>件面</b>：
/// <list type="bullet">
/// <item>根属性 <c>WarningTime=5 / NotifyTime=0 / EventTime=5 / CloseTime=0</c>（分钟）——
///   与血堡第 0 节的四个列名同名同序，见 <see cref="SectionDataFile"/>。</item>
/// <item><c>&lt;Schedule&gt;&lt;Info/&gt;</c>：一行，每日 <b>00:05</b>（四列 -1 = 不设约束）。
///   七列名 Year/Month/Day/DayOfWeek/Hour/Minute/Second 与 <c>sub_140439110</c> 的七个入参同形。</item>
/// <item><c>&lt;MonsterInfo&gt;</c>：5 只 Boss（919 Illusion of Kundun / 921 Medusa / 922 Selupan /
///   923 Nix / 924 God of Darkness），各带 <c>AppearProbability=10000</c>（万分比 ⇒ 100%）、
///   落点 <c>X=124 Y=149</c>、<c>MaxLife=80000000</c>、<c>BonusLife=2000000</c> +
///   <c>BonusPlayerCnt=3</c>（按人数追加生命）、<c>LifeCicle=10</c>、<c>MonsterLevel=105</c>、
///   <c>DamageMin/Max</c>、<c>Defense</c>、<c>ElementalDamageMin/Max</c>。</item>
/// <item><c>&lt;RewardInfo&gt;</c>：3 条任务 —— <c>MissionType</c> 1=伤害达标（objective 1,000,000 →
///   10318×1 + 10350×1）、2=最高伤害（→10350×2）、3=最后一击（→10350×2），
///   未用槽位一律 <c>-1</c>，<c>ExpireDayCnt=7</c>。</item>
/// </list></para>
///
/// <para><b>★ 消费边界（别读成「BossBattle 已能玩」）</b>：本类交付的是<b>件面</b>与
/// <see cref="BuildScheduleSlots"/> 这条<b>已接线</b>的排期生产者（<c>Family = BossBattle</c> 时
/// 供 <see cref="EventSchedule"/>）。<b>Boss 生成</b>（<c>MonsterInfo</c> 五只）与<b>任务发奖</b>
/// （<c>RewardInfo</c> 三条）目前<b>只有装载、没有生产消费者</b>，按本仓铁律记作半条腿；
/// 入场门链的剩余档位见 <see cref="BossBattleProtocol"/> 与总账 G-29。</para>
/// </summary>
internal sealed class BossBattleEventTable
{
    /// <summary>权威包实测规模（自检钉住件不被换掉）。</summary>
    public const int VendorScheduleRowCount = 1;
    public const int VendorMonsterCount = 5;
    public const int VendorMissionCount = 3;

    /// <summary>
    /// 「不分档」占位档号 —— 与 <see cref="BloodCastleEventTable.UntieredBattleType"/> 同一理由：
    /// 本件里<b>没有</b>战斗类型列，而该值只进阶段日志与控制器内部状态、<b>不写任何出站帧</b>。
    /// </summary>
    public const int UntieredBattleType = 1;

    /// <summary>一条排期（-1 = 该维不设约束，同原生哨兵）。</summary>
    internal readonly record struct ScheduleRow(
        int Year, int Month, int Day, int DayOfWeek, int Hour, int Minute, int Second)
    {
        /// <summary>-1 通配折成本地星期集合（全七天），否则按原生 wDay 1=周一…7=周日。</summary>
        internal IReadOnlySet<DayOfWeek> Days() => DayOfWeek < 0
            ? new HashSet<DayOfWeek>((DayOfWeek[])Enum.GetValues(typeof(DayOfWeek)))
            : DayOfWeek is < 1 or > 7
                ? new HashSet<DayOfWeek>()
                : new HashSet<DayOfWeek> { (DayOfWeek)(DayOfWeek % 7) };

        /// <summary>年/月/日任一为具体值 ⇒ 本仓槽模型没有这一维（见 <c>BloodCastleEventTable</c> 同条登记）。</summary>
        internal bool IsDateUnconstrained => Year < 0 && Month < 0 && Day < 0;
    }

    /// <summary>一只 Boss 的件面（字段名与 XML 属性逐一对应，本类不解释用途之外的语义）。</summary>
    internal readonly record struct Monster(
        int Class, int AppearProbability, int X, int Y, long MaxLife, long BonusLife,
        int BonusPlayerCnt, int LifeCicle, int MonsterLevel, int DamageMin, int DamageMax,
        int Defense, int ElementalDamageMin, int ElementalDamageMax, string Name);

    /// <summary>一条任务：最多五组奖励物品，未用槽位在件里就是 -1（原样保留，不当 0）。</summary>
    internal readonly record struct Mission(
        int MissionType, long MissionObjective, int[] RewardIndex, int[] RewardCount, int ExpireDayCnt);

    public static BossBattleEventTable Empty { get; } = new();

    public static BossBattleEventTable Current { get; private set; } = Empty;

    public static void Install(BossBattleEventTable? table) => Current = table ?? Empty;

    public bool IsLoaded => Schedule.Count > 0;

    public string SourcePath { get; private set; } = string.Empty;

    /// <summary>装载期硬错误计数（属性缺失 / 非数 / 越界），与「件里没有」分开登记。</summary>
    /// <remarks>只由 <c>Parse</c> 写。槽重建不计数于此，见 <see cref="DiscardedSlots"/>。</remarks>
    public int MalformedRows { get; private set; }

    /// <summary>最近一次槽重建丢弃的排期行数（本仓槽模型没有的那一维 / 槽越界）。</summary>
    /// <remarks>每次 <c>BuildScheduleSlots</c> 归零重计：调度器反复重建时，共用一个计数器会把
    /// 「装载了几条坏行」刷成「坏行 × 重建次数」，日志里的非法数就成了假指标。</remarks>
    public int DiscardedSlots { get; private set; }

    public int WarningTime { get; private set; }
    public int NotifyTime { get; private set; }
    public int EventTime { get; private set; }
    public int CloseTime { get; private set; }

    public IReadOnlyList<ScheduleRow> Schedule => _schedule;
    public IReadOnlyList<Monster> Monsters => _monsters;
    public IReadOnlyList<Mission> Missions => _missions;

    private readonly List<ScheduleRow> _schedule = [];
    private readonly List<Monster> _monsters = [];
    private readonly List<Mission> _missions = [];

    public static BossBattleEventTable Load(string path, ServerLog? log)
    {
        try
        {
            if (!File.Exists(path))
            {
                log?.Warn($"[BossBattleEvent] 件缺失 ⇒ 空表（该族无件侧排期）：{path}");
                return Empty;
            }

            BossBattleEventTable table = Parse(File.ReadAllText(path), out string error);
            if (error.Length > 0)
            {
                log?.Warn($"[BossBattleEvent] 件形非法 ⇒ 空表：{path}：{error}");
                return Empty;
            }

            table.SourcePath = path;
            log?.Info($"[BossBattleEvent] 装载：Warning={table.WarningTime} Notify={table.NotifyTime} "
                + $"Event={table.EventTime} Close={table.CloseTime} 排期={table.Schedule.Count} "
                + $"Boss={table.Monsters.Count} 任务={table.Missions.Count}"
                + (table.MalformedRows > 0 ? $" 非法={table.MalformedRows}" : string.Empty)
                + $" ← {path}");
            return table;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[BossBattleEvent] 读取失败 ⇒ 空表：{path}：{ex.Message}");
            return Empty;
        }
    }

    internal static BossBattleEventTable Parse(string content, out string error)
    {
        error = string.Empty;
        var table = new BossBattleEventTable();
        XDocument doc;
        try
        {
            doc = XDocument.Parse(content, LoadOptions.None);
        }
        catch (System.Xml.XmlException ex)
        {
            error = ex.Message;
            return table;
        }

        XElement? root = doc.Root;
        if (root is null || root.Name.LocalName != "BossBattleEvent")
        {
            error = $"根元素不是 BossBattleEvent（实得 {root?.Name.LocalName ?? "<null>"}）";
            return table;
        }

        table.WarningTime = Math.Max(0, AttrInt(root, "WarningTime", out bool _));
        table.NotifyTime = Math.Max(0, AttrInt(root, "NotifyTime", out bool _));
        table.EventTime = Math.Max(0, AttrInt(root, "EventTime", out bool _));
        table.CloseTime = Math.Max(0, AttrInt(root, "CloseTime", out bool _));

        foreach (XElement info in Elements(root, "Schedule", "Info"))
        {
            if (!TryAttr(info, "Hour", out int hour) || !TryAttr(info, "Minute", out int minute))
            {
                table.MalformedRows++;
                continue;
            }

            // 缺属性 ⇒ -1（= 该维不设约束），与件里显式写的 -1 同一语义；不拿 0 当默认（0 = 整点/1 号）。
            table._schedule.Add(new ScheduleRow(
                TryAttr(info, "Year", out int year) ? year : -1,
                TryAttr(info, "Month", out int month) ? month : -1,
                TryAttr(info, "Day", out int day) ? day : -1,
                TryAttr(info, "DayOfWeek", out int dow) ? dow : -1,
                hour, minute,
                TryAttr(info, "Second", out int second) ? second : -1));
        }

        foreach (XElement info in Elements(root, "MonsterInfo", "Info"))
        {
            if (!TryAttr(info, "Class", out int classIndex))
            {
                table.MalformedRows++;
                continue;
            }

            table._monsters.Add(new Monster(
                classIndex,
                AttrInt(info, "AppearProbability", out _),
                AttrInt(info, "X", out _), AttrInt(info, "Y", out _),
                AttrLong(info, "MaxLife"), AttrLong(info, "BonusLife"),
                AttrInt(info, "BonusPlayerCnt", out _), AttrInt(info, "LifeCicle", out _),
                AttrInt(info, "MonsterLevel", out _),
                AttrInt(info, "DamageMin", out _), AttrInt(info, "DamageMax", out _),
                AttrInt(info, "Defense", out _),
                AttrInt(info, "ElementalDamageMin", out _), AttrInt(info, "ElementalDamageMax", out _),
                (string?)info.Attribute("Name") ?? string.Empty));
        }

        foreach (XElement info in Elements(root, "RewardInfo", "Info"))
        {
            if (!TryAttr(info, "MissionType", out int missionType))
            {
                table.MalformedRows++;
                continue;
            }

            var index = new int[5];
            var count = new int[5];
            for (int i = 0; i < 5; i++)
            {
                // 件里未用槽位显式写 -1 ⇒ 缺属性时同样落 -1，不静默变 0（0 是「物品号 0」另一个意思）。
                index[i] = TryAttr(info, $"MissionRewardIndex{i}", out int v) ? v : -1;
                count[i] = TryAttr(info, $"MissionRewardCount{i}", out int c) ? c : -1;
            }

            table._missions.Add(new Mission(
                missionType, AttrLong(info, "MissionObjective"), index, count,
                AttrInt(info, "ExpireDayCnt", out _)));
        }

        return table;
    }

    private static IEnumerable<XElement> Elements(XElement root, string container, string child)
        => root.Elements().FirstOrDefault(e => e.Name.LocalName == container)?.Elements()
            .Where(e => e.Name.LocalName == child) ?? [];

    private static bool TryAttr(XElement element, string name, out int value)
    {
        string? raw = (string?)element.Attribute(name);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static int AttrInt(XElement element, string name, out bool present)
    {
        present = TryAttr(element, name, out int value);
        return value;
    }

    private static long AttrLong(XElement element, string name)
        => long.TryParse((string?)element.Attribute(name), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out long value) ? value : 0;

    /// <summary>
    /// 件排期 → <see cref="EventScheduleSlot"/>（本族已接线的消费腿）。
    /// <para>BossBattle 件里同样<b>没有</b>战斗类型列 ⇒ 档号由调用方给；≤0 时一条不建，
    /// 本类不替该族编档号。进行分钟数 = 件里的 <c>EventTime</c>。</para>
    /// </summary>
    public List<EventScheduleSlot> BuildScheduleSlots(int battleType)
    {
        var slots = new List<EventScheduleSlot>();
        if (battleType <= 0)
        {
            return slots;
        }

        int duration = Math.Max(1, EventTime);
        DiscardedSlots = 0;   // 每次重建重新计，不与上一轮累加
        foreach (ScheduleRow row in Schedule)
        {
            if (!row.IsDateUnconstrained)
            {
                // 本仓槽模型没有「某年某月某日」这一维 ⇒ 丢槽并记账，不降级成「每周重复」。
                DiscardedSlots++;
                continue;
            }

            var slot = new EventScheduleSlot(row.Days(), row.Hour, row.Minute, duration, battleType);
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

    /// <summary>按 <c>Class</c> 取一只 Boss 的件面；件里没有 ⇒ false（不拿默认值凑一只）。</summary>
    public bool TryMonster(int classIndex, out Monster monster)
    {
        foreach (Monster m in _monsters)
        {
            if (m.Class == classIndex)
            {
                monster = m;
                return true;
            }
        }

        monster = default;
        return false;
    }

    /// <summary>按 <c>MissionType</c> 取一条任务；无 ⇒ false。</summary>
    public bool TryMission(int missionType, out Mission mission)
    {
        foreach (Mission m in _missions)
        {
            if (m.MissionType == missionType)
            {
                mission = m;
                return true;
            }
        }

        mission = default;
        return false;
    }
}
