using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ElementalUpgrade.xml（原版 <c>sub_1401FEC80</c>）—— 根 Level0..15 + 六节：
/// <list type="bullet">
/// <item>PentagramUpgradeMix/Mix 与 ErrtelUpgradeMix/Mix：键 <c>MainIndex+(MainType&lt;&lt;9)</c>，88B 记录</item>
/// <item>ErrtelUpgradeRateInfo/ErrtelInfo：键 Rank（不含 MasteryGrade，跨精通同 Rank 先入胜），Level[11]</item>
/// <item>ErrtelLevelUpRateInfo/LevelUpInfo 与 ElementalOptionLevelUpRateInfo/LevelUpInfo：
/// 一条 LevelUpInfo 展开 10 个 Level（Level0..9 / ElementalRune0..9）</item>
/// <item>PentagramElementalOptionInfo/ElementalInfo：键 <c>Type+(Index&lt;&lt;9)</c> → OptionIndex</item>
/// </list>
/// <para>★ 部署件根节点含重复 <c>Level0</c> 属性（非良构 XML），原生解析器容错 ⇒ 本类在解析前
/// 对每个起始标签的重复属性保留首值（<see cref="CollapseDuplicateAttributes"/>）；该数据缺陷单独登记。</para>
/// </summary>
internal sealed class ElementalUpdradeTable
{
    internal sealed record MixRow(
        int Key, int MainMasteryGrade, int MainType, int MainIndex,
        int[] MaterialTypes, int[] MaterialIndexes, int[] MaterialDurations,
        int ResultMasteryGrade, int ResultType, int ResultIndex,
        int EnhancedLevel, int ElementMaintenance, int ErtelSlotMaintenance);

    internal sealed record ErrtelInfoRow(int MasteryGrade, int Rank, int[] Levels);

    internal readonly record struct LevelUpRateRow(int Level, int Rate, int ElementalRune);

    internal sealed record ElementalInfoRow(int Index, int Type, int OptionIndex);

    private readonly Dictionary<int, int> _levels = new();
    private readonly Dictionary<int, MixRow> _pentagramMixes = new();
    private readonly Dictionary<int, MixRow> _errtelMixes = new();
    private readonly Dictionary<int, ErrtelInfoRow> _errtelInfos = new();
    private readonly Dictionary<int, LevelUpRateRow> _errtelLevelUpRates = new();
    private readonly Dictionary<int, LevelUpRateRow> _elementalLevelUpRates = new();
    private readonly Dictionary<int, ElementalInfoRow> _elementalInfos = new();

    internal static ElementalUpdradeTable Empty { get; } = new();
    internal static ElementalUpdradeTable Current { get; private set; } = Empty;
    internal static void Install(ElementalUpdradeTable? table) => Current = table ?? Empty;

    internal int LevelCount => _levels.Count;
    internal int PentagramMixCount => _pentagramMixes.Count;
    internal int ErrtelMixCount => _errtelMixes.Count;
    internal int ErrtelInfoCount => _errtelInfos.Count;
    internal int ErrtelLevelUpCount => _errtelLevelUpRates.Count;
    internal int ElementalLevelUpCount => _elementalLevelUpRates.Count;
    internal int ElementalInfoCount => _elementalInfos.Count;

    internal int Level(int level) => _levels.TryGetValue(level, out int value) ? value : 0;
    internal bool TryGetPentagramMix(int key, out MixRow row) => _pentagramMixes.TryGetValue(key, out row!);
    internal bool TryGetErrtelMix(int key, out MixRow row) => _errtelMixes.TryGetValue(key, out row!);
    internal bool TryGetErrtelInfo(int rank, out ErrtelInfoRow row) => _errtelInfos.TryGetValue(rank, out row!);
    internal bool TryGetErrtelLevelUpRate(int level, out LevelUpRateRow row) =>
        _errtelLevelUpRates.TryGetValue(level, out row);
    internal bool TryGetElementalLevelUpRate(int level, out LevelUpRateRow row) =>
        _elementalLevelUpRates.TryGetValue(level, out row);
    internal bool TryGetElementalInfo(int key, out ElementalInfoRow row) => _elementalInfos.TryGetValue(key, out row!);

    internal static ElementalUpdradeTable Load(string path, ServerLog? log)
    {
        try
        {
            ElementalUpdradeTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[ElementalUpdrade] levels={table.LevelCount} pentagramMix={table.PentagramMixCount} " +
                $"errtelMix={table.ErrtelMixCount} errtelInfo={table.ErrtelInfoCount} " +
                $"errtelLevelUp={table.ErrtelLevelUpCount} elementalLevelUp={table.ElementalLevelUpCount} " +
                $"elementalInfo={table.ElementalInfoCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ElementalUpdrade] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ElementalUpdradeTable Parse(string content)
    {
        XDocument document = XDocument.Parse(CollapseDuplicateAttributes(content), LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ElementalUpgrade" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ElementalUpgrade root element missing");

        var table = new ElementalUpdradeTable();
        for (int level = 0; level < 16; level++)
        {
            table._levels[level] = ParseInt(root.Attribute($"Level{level}")?.Value);
        }

        ParseMixes(root, "PentagramUpgradeMix", table._pentagramMixes);
        ParseMixes(root, "ErrtelUpgradeMix", table._errtelMixes);

        XElement? errtelInfoSection = root.Descendants("ErrtelUpgradeRateInfo").FirstOrDefault();
        if (errtelInfoSection is not null)
        {
            foreach (XElement element in errtelInfoSection.Elements().Where(e => e.Name.LocalName == "ErrtelInfo"))
            {
                int rank = ParseInt(element.Attribute("Rank")?.Value);
                int[] levels = new int[11];
                for (int i = 0; i < levels.Length; i++)
                {
                    levels[i] = ParseInt(element.Attribute($"Level{i}")?.Value);
                }

                table._errtelInfos.TryAdd(rank, new ErrtelInfoRow(
                    ParseInt(element.Attribute("MasteryGrade")?.Value), rank, levels));
            }
        }

        ParseLevelUpRates(root, "ErrtelLevelUpRateInfo", table._errtelLevelUpRates);
        ParseLevelUpRates(root, "ElementalOptionLevelUpRateInfo", table._elementalLevelUpRates);

        XElement? elementalInfoSection = root.Descendants("PentagramElementalOptionInfo").FirstOrDefault();
        if (elementalInfoSection is not null)
        {
            foreach (XElement element in elementalInfoSection.Elements()
                         .Where(e => e.Name.LocalName == "ElementalInfo"))
            {
                int index = ParseInt(element.Attribute("Index")?.Value);
                int type = ParseInt(element.Attribute("Type")?.Value);
                int key = type + (index << 9);
                table._elementalInfos.TryAdd(key, new ElementalInfoRow(
                    index, type, ParseInt(element.Attribute("OptionIndex")?.Value)));
            }
        }

        return table;
    }

    private static void ParseMixes(XElement root, string sectionName, Dictionary<int, MixRow> destination)
    {
        XElement? section = root.Descendants(sectionName).FirstOrDefault();
        if (section is null) { return; }
        foreach (XElement element in section.Elements().Where(e => e.Name.LocalName == "Mix"))
        {
            int mainType = ParseInt(element.Attribute("MainType")?.Value);
            int mainIndex = ParseInt(element.Attribute("MainIndex")?.Value);
            int[] types = new int[4];
            int[] indexes = new int[4];
            int[] durations = new int[4];
            for (int i = 0; i < 4; i++)
            {
                types[i] = ParseInt(element.Attribute($"MType{i}")?.Value);
                indexes[i] = ParseInt(element.Attribute($"MIndex{i}")?.Value);
                durations[i] = ParseInt(element.Attribute($"MDur{i}")?.Value);
            }

            int key = mainIndex + (mainType << 9);
            destination.TryAdd(key, new MixRow(
                key,
                ParseInt(element.Attribute("MainMasteryGrade")?.Value),
                mainType,
                mainIndex,
                types,
                indexes,
                durations,
                ParseInt(element.Attribute("RMasteryGrade")?.Value),
                ParseInt(element.Attribute("RType")?.Value),
                ParseInt(element.Attribute("RIndex")?.Value),
                ParseInt(element.Attribute("Enhancedlevel")?.Value),
                ParseInt(element.Attribute("ElementMaintenance")?.Value),
                ParseInt(element.Attribute("ErtelSlotMaintenance")?.Value)));
        }
    }

    private static void ParseLevelUpRates(
        XElement root, string sectionName, Dictionary<int, LevelUpRateRow> destination)
    {
        XElement? section = root.Descendants(sectionName).FirstOrDefault();
        if (section is null) { return; }
        foreach (XElement element in section.Elements().Where(e => e.Name.LocalName == "LevelUpInfo"))
        {
            for (int level = 0; level < 10; level++)
            {
                destination.TryAdd(level, new LevelUpRateRow(
                    level,
                    ParseInt(element.Attribute($"Level{level}")?.Value),
                    ParseInt(element.Attribute($"ElementalRune{level}")?.Value)));
            }
        }
    }

    /// <summary>重复属性保留首值（部署件根节点 Level0 重复；原生解析器容错，严格 XML 会拒收）。</summary>
    /// <remarks>属性值必须同时认双引号与单引号 —— XML 两种都合法（<c>W3C XML 1.0 §3.1</c>），
    /// 旧写法只匹配 <c>"..."</c>，于是单引号属性在这一步被整条丢掉：属性名都不进重建串，
    /// 后面的 <c>XElement.Attribute</c> 读到 null 走默认值 ⇒ 表现为「件里有这一列，程序看不见」。</remarks>
    internal static string CollapseDuplicateAttributes(string xml)
    {
        return Regex.Replace(xml, @"<([A-Za-z_][\w.:-]*)(\s+[^<>]*?)(/?)>", match =>
        {
            string name = match.Groups[1].Value;
            string attributes = match.Groups[2].Value;
            string selfClose = match.Groups[3].Value;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var builder = new StringBuilder("<").Append(name);
            foreach (Match attribute in Regex.Matches(attributes,
                    @"([A-Za-z_][\w.:-]*)\s*=\s*(?:""[^""]*""|'[^']*')"))
            {
                if (seen.Add(attribute.Groups[1].Value)) { builder.Append(' ').Append(attribute.Value); }
            }

            return builder.Append(selfClose).Append('>').ToString();
        });
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}
