using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// <c>Data\Custom\QuestWindows.xml</c>（原版 <c>sub_14042C7F0</c>，79 KB 伪码；
/// PathInfo 键 <c>CustomQuestWindows</c> → <c>Custom\QuestWindows.xml</c>）。
///
/// <para><b>★ 部署件缺失（2026-11-01 R167 实测）</b>：本仓 <c>Data\Custom\</c> 只有
/// <c>CustomJewel.txt</c> 一件；一键端 <c>MUS2026\SERVER\Data\Custom\</c> 的 24 件里也<b>没有</b>
/// <c>QuestWindows.xml</c>；Path.dat 231 键中该键存在但两棵树都无实体文件
/// ⇒ <b>本表在生产上恒为空</b>。本类因此只做「装载器 + 表类」，
/// <b>不接功能</b>（与 <see cref="ItemToolTipLevelTable"/> 同档；客户补件后即可生效）。</para>
///
/// <para><b>XML 形状（一手伪码 <c>0x14042c7f0</c> 逐属性取证）</b>：</para>
/// <code>
/// &lt;QuestWindows Enable="1" NpcNumber=".." NpcMap=".." NpcX=".." NpcY=".."&gt;
///   &lt;QuestTab ID="0"&gt;                       &lt;!-- 3 个 tab；ID 越界报 "error quest windows id overflow" --&gt;
///     &lt;Info Quest="6800" Level=".." Reset=".." MasterReset=".."
///           QuestName=".." Daily=".." OncePerAccount=".."&gt;
///       &lt;Mission&gt;&lt;Info MissionType=".." Map=".." MClass=".." MLevelMin=".."
///                       MLevelMax=".." ItemInfo=".." Count=".." /&gt;&lt;/Mission&gt;
///       &lt;Reward&gt;&lt;Info RewardType=".." ItemInfo=".." ItemCount=".." /&gt;&lt;/Reward&gt;
///       &lt;QuestDrop&gt;&lt;Info Act=".." NeedQuest=".." IType=".." IIndex=".." IMinLevel=".."
///                          IMaxLevel=".." IMaxOption=".." ILuck=".." ISkill=".." IExc=".."
///                          IAcc=".." IDur=".." IDrop=".." MonsterMinLevel=".."
///                          MonsterMaxLevel=".." MonsterMap=".." /&gt;&lt;/QuestDrop&gt;
///     &lt;/Info&gt;
///   &lt;/QuestTab&gt;
/// &lt;/QuestWindows&gt;
/// </code>
/// <para>★ 元素名只出现 <c>QuestWindows</c> / <c>QuestTab</c> / <c>Mission</c> / <c>Reward</c> /
/// <c>QuestDrop</c> / <c>Info</c>；其余 36 个名字全是<b>属性</b>（伪码里属性名走
/// <c>j_strcmp</c> 与手工字节比较两条腿，两种都只比对属性名）。</para>
///
/// <para><b>Enable 取值口径（照抄伪码）</b>：首字节 <c>'1'</c> 直接为真；否则按
/// <c>c-84</c> 过 <c>_bittest64(0x2100000021, c-84)</c>（bit 0 / bit 37）⇒ <c>'T'(84)</c> /
/// <c>'y'(121)</c> 也为真，其余一律假。</para>
///
/// <para><b>与门函数 <c>sub_14042FFA0</c> 的接口</b>（284B 记录，已证偏移）：
/// <c>+28 = Level</c>（与 <c>obj+1924 + obj+184</c> 即 MasterLevel+Level 比较）、
/// <c>+32 = Reset</c>（比 <c>obj+2320</c>）、<c>+36 = MasterReset</c>（比 <c>obj+2324</c>）、
/// <c>+40 = Daily</c>（byte）、<c>+41 = OncePerAccount</c>（byte）。
/// 本类按语义字段建模，不承诺其余偏移。</para>
/// </summary>
internal sealed class QuestWindowsTable
{
    /// <summary>根元素属性 <c>NpcNumber/NpcMap/NpcX/NpcY</c>。</summary>
    internal readonly record struct NpcInfo(int Number, int Map, int X, int Y);

    internal readonly record struct MissionRow(
        int MissionType, int Map, int MClass, int MLevelMin, int MLevelMax, string ItemInfo, int Count);

    internal readonly record struct RewardRow(int RewardType, string ItemInfo, int ItemCount);

    internal readonly record struct DropRow(
        int Act, int NeedQuest, int IType, int IIndex, int IMinLevel, int IMaxLevel, int IMaxOption,
        int ILuck, int ISkill, int IExc, int IAcc, int IDur, int IDrop,
        int MonsterMinLevel, int MonsterMaxLevel, int MonsterMap);

    internal sealed record QuestRow(
        int Quest, int Level, int Reset, int MasterReset, string QuestName, bool Daily, bool OncePerAccount,
        IReadOnlyList<MissionRow> Missions, IReadOnlyList<RewardRow> Rewards, IReadOnlyList<DropRow> Drops);

    internal sealed record Tab(int Id, IReadOnlyList<QuestRow> Quests);

    private readonly List<Tab> _tabs = [];

    internal static QuestWindowsTable Empty { get; } = new();
    internal static QuestWindowsTable Current { get; private set; } = Empty;
    internal static void Install(QuestWindowsTable? table) => Current = table ?? Empty;

    internal bool Enabled { get; private set; }
    internal NpcInfo Npc { get; private set; }
    internal IReadOnlyList<Tab> Tabs => _tabs;
    internal int TabCount => _tabs.Count;
    internal int QuestCount => _tabs.Sum(tab => tab.Quests.Count);
    internal int MissionCount => _tabs.Sum(tab => tab.Quests.Sum(q => q.Missions.Count));
    internal int RewardCount => _tabs.Sum(tab => tab.Quests.Sum(q => q.Rewards.Count));
    internal int DropCount => _tabs.Sum(tab => tab.Quests.Sum(q => q.Drops.Count));

    /// <summary>按 tab 号取整段（原生 <c>qword_14A07C058[3*tab]</c> 的向量口径）。</summary>
    internal bool TryGetTab(int tabId, out Tab tab)
    {
        foreach (Tab candidate in _tabs)
        {
            if (candidate.Id == tabId)
            {
                tab = candidate;
                return true;
            }
        }

        tab = null!;
        return false;
    }

    /// <summary>按 tab + 记录下标取任务行（原生 <c>v8 + 284*v9</c>，越界即静默）。</summary>
    internal bool TryGetQuestAt(int tabId, int index, out QuestRow row)
    {
        row = null!;
        if (!TryGetTab(tabId, out Tab tab) || (uint)index >= (uint)tab.Quests.Count)
        {
            return false;
        }

        row = tab.Quests[index];
        return true;
    }

    /// <summary>按任务号全表查（原生门函数用的是「tab + 记录下标」两条路，本方法供台架/后续接线用）。</summary>
    internal bool TryGetQuest(int quest, out QuestRow row)
    {
        foreach (Tab tab in _tabs)
        {
            foreach (QuestRow candidate in tab.Quests)
            {
                if (candidate.Quest == quest)
                {
                    row = candidate;
                    return true;
                }
            }
        }

        row = null!;
        return false;
    }

    internal static QuestWindowsTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            // 部署件缺失是**当前常态**（两棵树的 Data\Custom 都没有 QuestWindows.xml），
            // 按 Info 记一行即可，不刷 WARN。
            log?.Info($"[QuestWindows] 缺件 {path} ⇒ 空表（部署件缺失，原版同件两棵树都没有）");
            return Empty;
        }

        try
        {
            QuestWindowsTable table = Parse(File.ReadAllText(path));
            log?.Info($"[QuestWindows] enabled={table.Enabled} tabs={table.TabCount} quests={table.QuestCount} " +
                $"missions={table.MissionCount} rewards={table.RewardCount} drops={table.DropCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[QuestWindows] 解析失败 {path}: {error.Message} ⇒ 空表");
            return Empty;
        }
    }

    internal static QuestWindowsTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "QuestWindows" } parsedRoot
            ? parsedRoot
            : throw new InvalidDataException("QuestWindows root element missing");

        var table = new QuestWindowsTable
        {
            Enabled = IsEnabled(root.Attribute("Enable")?.Value),
            Npc = new NpcInfo(
                ParseInt(root.Attribute("NpcNumber")?.Value),
                ParseInt(root.Attribute("NpcMap")?.Value),
                ParseInt(root.Attribute("NpcX")?.Value),
                ParseInt(root.Attribute("NpcY")?.Value)),
        };

        foreach (XElement tabElement in root.Descendants().Where(e => e.Name.LocalName == "QuestTab"))
        {
            var quests = new List<QuestRow>();
            foreach (XElement rowElement in tabElement.Descendants()
                .Where(e => e.Attribute("Quest") is not null))
            {
                quests.Add(new QuestRow(
                    ParseInt(rowElement.Attribute("Quest")?.Value),
                    ParseInt(rowElement.Attribute("Level")?.Value),
                    ParseInt(rowElement.Attribute("Reset")?.Value),
                    ParseInt(rowElement.Attribute("MasterReset")?.Value),
                    rowElement.Attribute("QuestName")?.Value ?? string.Empty,
                    ParseInt(rowElement.Attribute("Daily")?.Value) != 0,
                    ParseInt(rowElement.Attribute("OncePerAccount")?.Value) != 0,
                    ReadInfos(rowElement, "Mission", e => new MissionRow(
                        ParseInt(e.Attribute("MissionType")?.Value),
                        ParseInt(e.Attribute("Map")?.Value),
                        ParseInt(e.Attribute("MClass")?.Value),
                        ParseInt(e.Attribute("MLevelMin")?.Value),
                        ParseInt(e.Attribute("MLevelMax")?.Value),
                        e.Attribute("ItemInfo")?.Value ?? string.Empty,
                        ParseInt(e.Attribute("Count")?.Value))),
                    ReadInfos(rowElement, "Reward", e => new RewardRow(
                        ParseInt(e.Attribute("RewardType")?.Value),
                        e.Attribute("ItemInfo")?.Value ?? string.Empty,
                        ParseInt(e.Attribute("ItemCount")?.Value))),
                    ReadInfos(rowElement, "QuestDrop", e => new DropRow(
                        ParseInt(e.Attribute("Act")?.Value),
                        ParseInt(e.Attribute("NeedQuest")?.Value),
                        ParseInt(e.Attribute("IType")?.Value),
                        ParseInt(e.Attribute("IIndex")?.Value),
                        ParseInt(e.Attribute("IMinLevel")?.Value),
                        ParseInt(e.Attribute("IMaxLevel")?.Value),
                        ParseInt(e.Attribute("IMaxOption")?.Value),
                        ParseInt(e.Attribute("ILuck")?.Value),
                        ParseInt(e.Attribute("ISkill")?.Value),
                        ParseInt(e.Attribute("IExc")?.Value),
                        ParseInt(e.Attribute("IAcc")?.Value),
                        ParseInt(e.Attribute("IDur")?.Value),
                        ParseInt(e.Attribute("IDrop")?.Value),
                        ParseInt(e.Attribute("MonsterMinLevel")?.Value),
                        ParseInt(e.Attribute("MonsterMaxLevel")?.Value),
                        ParseInt(e.Attribute("MonsterMap")?.Value)))));
            }

            table._tabs.Add(new Tab(ParseInt(tabElement.Attribute("ID")?.Value), quests));
        }

        return table;
    }

    /// <summary>取 <paramref name="container"/> 段下每个 <c>Info</c> 子行。</summary>
    private static IReadOnlyList<T> ReadInfos<T>(XElement row, string container, Func<XElement, T> map)
    {
        var rows = new List<T>();
        foreach (XElement section in row.Elements().Where(e => e.Name.LocalName == container))
        {
            foreach (XElement info in section.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                rows.Add(map(info));
            }
        }

        return rows;
    }

    /// <summary>原版 Enable 口径：<c>'1'</c> / <c>'T'</c>(84) / <c>'y'</c>(121) 为真。</summary>
    internal static bool IsEnabled(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        char first = token[0];
        return first == '1' || first == 'T' || first == 'y';
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}
