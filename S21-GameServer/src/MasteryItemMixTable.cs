using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// MasteryItemMix.xml（原版 <c>sub_1401CB210</c>）—— 大师合成四容器：
///
/// <list type="bullet">
/// <item>CombinationMaterials/Material，键 ID（先入胜）：13 个 int；</item>
/// <item>CombinationResult/Mix，键 ID（先入胜）：RandomID/ItemBagIndex 缺属性时 -1，
/// MID[8]、RateType[32]/RateValue[32]、ResultItem 三者按数组装载；</item>
/// <item>RandomCombinationResult/Result → 键 ID，值为 Item 的 <c>Index+(Cat&lt;&lt;9)</c> 序列。</item>
/// </list>
/// <para>原版忽略 MixOption/MoneyType/CharmOption/Name 等展示字段；装载前四容器全清。</para>
/// </summary>
internal sealed class MasteryItemMixTable
{
    internal sealed record MaterialRow(
        int Id, int IndexMin, int IndexMax, int LevelMin, int LevelMax,
        int OptionMin, int OptionMax, int DurabilityMin, int DurabilityMax,
        int CountMin, int CountMax, int SpecialItem);

    internal sealed record MixRow(
        int Id, int RandomId, int ItemBagIndex, int OptionKeepType, int SuccessRate, int Money,
        int Width, int Height, int RequiereLevel, int MaterialCount, int RateTockenCont,
        int[] MaterialIds, int[] RateTypes, int[] RateValues,
        int ResultItemIndex, int ResultItemLevel, int ResultItemDurability);

    private readonly Dictionary<int, MaterialRow> _materials = new();
    private readonly Dictionary<int, MixRow> _mixes = new();
    private readonly Dictionary<int, int[]> _randomResults = new();

    internal static MasteryItemMixTable Empty { get; } = new();
    internal static MasteryItemMixTable Current { get; private set; } = Empty;
    internal static void Install(MasteryItemMixTable? table) => Current = table ?? Empty;

    internal int MaterialCount => _materials.Count;
    internal int MixCount => _mixes.Count;
    internal int RandomResultCount => _randomResults.Count;
    internal IReadOnlyDictionary<int, MaterialRow> Materials => _materials;
    internal IReadOnlyDictionary<int, MixRow> Mixes => _mixes;
    internal IReadOnlyDictionary<int, int[]> RandomResults => _randomResults;

    internal bool TryGetMaterial(int id, out MaterialRow row) => _materials.TryGetValue(id, out row!);
    internal bool TryGetMix(int id, out MixRow row) => _mixes.TryGetValue(id, out row!);
    internal bool TryGetRandomResult(int id, out int[] items) => _randomResults.TryGetValue(id, out items!);

    internal static MasteryItemMixTable Load(string path, ServerLog? log)
    {
        try
        {
            MasteryItemMixTable table = Parse(File.ReadAllText(path));
            log?.Info($"[MasteryItemMix] loaded materials={table.MaterialCount} " +
                $"mixes={table.MixCount} randomResults={table.RandomResultCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[MasteryItemMix] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MasteryItemMixTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "MasteryItemMix" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("MasteryItemMix root element missing");

        var table = new MasteryItemMixTable();
        foreach (XElement section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "CombinationMaterials":
                    foreach (XElement material in section.Elements().Where(e => e.Name.LocalName == "Material"))
                    {
                        int id = AttrInt(material, "ID");
                        table._materials.TryAdd(id, new MaterialRow(
                            id,
                            AttrInt(material, "IndexMin"), AttrInt(material, "IndexMax"),
                            AttrInt(material, "LevelMin"), AttrInt(material, "LevelMax"),
                            AttrInt(material, "OptionMin"), AttrInt(material, "OptionMax"),
                            AttrInt(material, "DurabilityMin"), AttrInt(material, "DurabilityMax"),
                            AttrInt(material, "CountMin"), AttrInt(material, "CountMax"),
                            AttrInt(material, "SpecialItem")));
                    }
                    break;
                case "CombinationResult":
                    foreach (XElement mix in section.Elements().Where(e => e.Name.LocalName == "Mix"))
                    {
                        int id = AttrInt(mix, "ID");
                        table._mixes.TryAdd(id, BuildMix(id, mix));
                    }
                    break;
                case "RandomCombinationResult":
                    foreach (XElement result in section.Elements().Where(e => e.Name.LocalName == "Result"))
                    {
                        int id = AttrInt(result, "ID");
                        int[] items = result.Elements().Where(e => e.Name.LocalName == "Item")
                            .Select(item => AttrInt(item, "Index") + (AttrInt(item, "Cat") << 9))
                            .ToArray();
                        table._randomResults.TryAdd(id, items);
                    }
                    break;
            }
        }
        return table;
    }

    private static MixRow BuildMix(int id, XElement mix)
    {
        int[] materialIds = new int[8];
        XElement? materialList = mix.Elements().FirstOrDefault(e => e.Name.LocalName == "MaterialList");
        for (int i = 0; i < 8; i++)
        {
            materialIds[i] = materialList is null ? 0 : AttrInt(materialList, $"MID{i}");
        }

        int[] rateTypes = new int[32];
        int[] rateValues = new int[32];
        XElement? rateToken = mix.Elements().FirstOrDefault(e => e.Name.LocalName == "RateToken");
        for (int i = 0; i < 32; i++)
        {
            if (rateToken is null) { continue; }
            rateTypes[i] = AttrInt(rateToken, $"RateType{i}");
            rateValues[i] = AttrInt(rateToken, $"RateValue{i}");
        }

        XElement? resultItem = mix.Elements().FirstOrDefault(e => e.Name.LocalName == "ResultItem");
        return new MixRow(
            id,
            AttrIntOrDefault(mix, "RandomID", -1),
            AttrIntOrDefault(mix, "ItemBagIndex", -1),
            AttrInt(mix, "OptionKeepType"),
            AttrInt(mix, "SuccessRate"),
            AttrInt(mix, "Money"),
            AttrInt(mix, "Width"),
            AttrInt(mix, "Height"),
            AttrInt(mix, "RequiereLevel"),
            AttrInt(mix, "MaterialCount"),
            AttrInt(mix, "RateTockenCont"),
            materialIds, rateTypes, rateValues,
            resultItem is null ? 0 : AttrInt(resultItem, "ItemIndex"),
            resultItem is null ? 0 : AttrInt(resultItem, "ItemLevel"),
            resultItem is null ? 0 : AttrInt(resultItem, "ItemDurability"));
    }

    private static int AttrInt(XElement element, string name) => AttrIntOrDefault(element, name, 0);

    private static int AttrIntOrDefault(XElement element, string name, int fallback)
    {
        XAttribute? attribute = element.Attribute(name);
        if (attribute is null) { return fallback; }
        return int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
    }
}
