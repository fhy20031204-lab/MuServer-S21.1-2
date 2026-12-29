using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// LegendaryItem.xml（原版 <c>sub_140023F50</c>）—— 六节：
///
/// <list type="bullet">
/// <item>LegendaryItemSetType/Set：OptionID 0..999（越界原生 debugbreak ⇒ 抛异常）。
/// 每条 4 个 <c>Section{i}&lt;&lt;9|Type{i}</c>；code 越界存 −1 不计数；同条重复 code 计数 +1；
/// 同 OptionID 再现 ⇒ 整条重置后覆盖（最后一条胜）。</item>
/// <item>LegendaryWeaponOptionList/Group/Option：ItemGroup 0..3（越界中止），4 个独立 map 键 ID，先入胜。</item>
/// <item>LegendaryItemBonusOption：原生双重同名查找 ⇒ 容器恒空（部署件 6 行白写，逐字复刻）。</item>
/// <item>OptionArmorList/Option 与 OptionWeaponList/Option：map 键 Level，先入胜。</item>
/// <item>LegendaryCreateOptionMix/BonusOptionArmor|Weapon/Option：{Level, Rate} 向量追加。</item>
/// <item>LegendaryOptionRate/{ArmorList,SwordList,ShieldList,FaryShieldList,LancerShieldList}/Option：
/// 行序即 Index；Armor 读 SetOption，其余 SetOption 槽恒 0（Excellent0/1 原生解析后丢弃）。</item>
/// </list>
/// </summary>
internal sealed class LegendaryItemTable
{
    internal const int MaxSetOptionId = 1000;
    internal const int MaxItemGroup = 4;
    internal const int MaxCode = 11264;

    internal sealed record SetRow(int OptionId, int[] Codes, IReadOnlyDictionary<int, int> CodeCounts);
    internal sealed record WeaponRow(int Id, int FormulaId, int OptionType, int Val2);
    internal sealed record OptionRow(int Level, int[] Options, int[] Values);
    internal sealed record CreateRow(int Level, int Rate);
    internal sealed record RateRow(int Index, int SetOption, int Luck, int BonusLevel, int OptionRate, int UnkRate);

    private readonly Dictionary<int, SetRow> _sets = new();
    private readonly Dictionary<int, WeaponRow>[] _weaponGroups =
        Enumerable.Range(0, MaxItemGroup).Select(_ => new Dictionary<int, WeaponRow>()).ToArray();
    private readonly Dictionary<int, OptionRow> _armorOptions = new();
    private readonly Dictionary<int, OptionRow> _weaponOptions = new();
    private readonly List<CreateRow> _createArmor = new();
    private readonly List<CreateRow> _createWeapon = new();
    private readonly List<RateRow>[] _optionRates =
        Enumerable.Range(0, 5).Select(_ => new List<RateRow>()).ToArray();

    internal static LegendaryItemTable Empty { get; } = new();
    internal static LegendaryItemTable Current { get; private set; } = Empty;
    internal static void Install(LegendaryItemTable? table) => Current = table ?? Empty;

    internal int SetCount => _sets.Count;
    internal int WeaponGroupRecordCount => _weaponGroups.Sum(map => map.Count);
    internal int ArmorOptionCount => _armorOptions.Count;
    internal int WeaponOptionCount => _weaponOptions.Count;
    internal int CreateArmorCount => _createArmor.Count;
    internal int CreateWeaponCount => _createWeapon.Count;
    internal int ArmorRateCount => _optionRates[0].Count;
    internal int SwordRateCount => _optionRates[1].Count;
    internal int ShieldRateCount => _optionRates[2].Count;
    internal int FaryShieldRateCount => _optionRates[3].Count;
    internal int LancerShieldRateCount => _optionRates[4].Count;

    internal IReadOnlyDictionary<int, SetRow> Sets => _sets;
    internal IReadOnlyDictionary<int, WeaponRow> WeaponGroup(int group) => _weaponGroups[group];
    internal IReadOnlyDictionary<int, OptionRow> ArmorOptions => _armorOptions;
    internal IReadOnlyDictionary<int, OptionRow> WeaponOptions => _weaponOptions;
    internal IReadOnlyList<CreateRow> CreateArmor => _createArmor;
    internal IReadOnlyList<CreateRow> CreateWeapon => _createWeapon;
    internal IReadOnlyList<RateRow> OptionRates(int list) => _optionRates[list];

    internal bool TryGetSet(int optionId, out SetRow row) => _sets.TryGetValue(optionId, out row!);
    internal bool TryGetWeapon(int group, int id, out WeaponRow row) =>
        _weaponGroups[group].TryGetValue(id, out row!);
    internal bool TryGetArmorOption(int level, out OptionRow row) => _armorOptions.TryGetValue(level, out row!);
    internal bool TryGetWeaponOption(int level, out OptionRow row) => _weaponOptions.TryGetValue(level, out row!);

    internal static LegendaryItemTable Load(string path, ServerLog? log)
    {
        try
        {
            LegendaryItemTable table = Parse(File.ReadAllText(path));
            log?.Info($"[LegendaryItem] loaded sets={table.SetCount} weaponOptions={table.WeaponGroupRecordCount} " +
                $"armor={table.ArmorOptionCount} weapon={table.WeaponOptionCount} " +
                $"create={table.CreateArmorCount}/{table.CreateWeaponCount} " +
                $"rates={table.ArmorRateCount}/{table.SwordRateCount}/{table.ShieldRateCount}/" +
                $"{table.FaryShieldRateCount}/{table.LancerShieldRateCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[LegendaryItem] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static LegendaryItemTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "LegendaryItem" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("LegendaryItem root element missing");

        var table = new LegendaryItemTable();
        foreach (XElement section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "LegendaryItemSetType":
                    ParseSetTypes(table, section);
                    break;
                case "LegendaryWeaponOptionList":
                    ParseWeaponOptions(table, section);
                    break;
                case "LegendaryItemBonusOption":
                    // BonusOptionList 因原生双重同名查找恒空（部署件 6 行白写）；
                    // 同节的 OptionArmorList/OptionWeaponList 仍按原生读取。
                    foreach (XElement list in section.Elements())
                    {
                        if (list.Name.LocalName == "OptionArmorList") { ParseOptionList(table._armorOptions, list); }
                        else if (list.Name.LocalName == "OptionWeaponList") { ParseOptionList(table._weaponOptions, list); }
                    }
                    break;
                case "LegendaryCreateOptionMix":
                    ParseCreate(table, section);
                    break;
                case "LegendaryOptionRate":
                    ParseOptionRates(table, section);
                    break;
            }
        }
        return table;
    }

    private static void ParseSetTypes(LegendaryItemTable table, XElement section)
    {
        foreach (XElement set in section.Elements().Where(e => e.Name.LocalName == "Set"))
        {
            int optionId = AttrInt(set, "OptionID");
            if ((uint)optionId >= MaxSetOptionId)
            {
                throw new InvalidDataException($"LegendaryItem Set OptionID {optionId} outside 0..{MaxSetOptionId - 1}");
            }
            int[] codes = new int[4];
            var counts = new Dictionary<int, int>();
            for (int i = 0; i < 4; i++)
            {
                int code = AttrInt(set, $"Type{i}") + (AttrInt(set, $"Section{i}") << 9);
                if (code < 0 || code >= MaxCode) { codes[i] = -1; continue; }
                codes[i] = code;
                counts[code] = counts.TryGetValue(code, out int count) ? count + 1 : 1;
            }
            table._sets[optionId] = new SetRow(optionId, codes, counts);
        }
    }

    private static void ParseWeaponOptions(LegendaryItemTable table, XElement section)
    {
        foreach (XElement group in section.Elements().Where(e => e.Name.LocalName == "Group"))
        {
            int itemGroup = AttrInt(group, "ItemGroup");
            if ((uint)itemGroup >= MaxItemGroup)
            {
                throw new InvalidDataException($"LegendaryItem ItemGroup {itemGroup} outside 0..{MaxItemGroup - 1}");
            }
            foreach (XElement option in group.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                int id = AttrInt(option, "ID");
                table._weaponGroups[itemGroup].TryAdd(id, new WeaponRow(
                    id, AttrInt(option, "FormulaID"), AttrInt(option, "OptionType"), AttrInt(option, "Val2")));
            }
        }
    }

    private static void ParseOptionList(Dictionary<int, OptionRow> target, XElement section)
    {
        target.Clear();
        foreach (XElement option in section.Elements().Where(e => e.Name.LocalName == "Option"))
        {
            int[] options = new int[4];
            int[] values = new int[4];
            for (int i = 0; i < 4; i++)
            {
                options[i] = AttrInt(option, $"Option{i}");
                values[i] = AttrInt(option, $"OptionValue{i}");
            }
            int level = AttrInt(option, "Level");
            target.TryAdd(level, new OptionRow(level, options, values));
        }
    }

    private static void ParseCreate(LegendaryItemTable table, XElement section)
    {
        foreach (XElement list in section.Elements())
        {
            List<CreateRow> target = list.Name.LocalName switch
            {
                "BonusOptionArmor" => table._createArmor,
                "BonusOptionWeapon" => table._createWeapon,
                _ => null!,
            };
            if (target is null) { continue; }
            target.Clear();
            foreach (XElement option in list.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                target.Add(new CreateRow(AttrInt(option, "Level"), AttrInt(option, "Rate")));
            }
        }
    }

    private static void ParseOptionRates(LegendaryItemTable table, XElement section)
    {
        foreach (XElement list in section.Elements())
        {
            int slot = list.Name.LocalName switch
            {
                "ArmorList" => 0,
                "SwordList" => 1,
                "ShieldList" => 2,
                "FaryShieldList" => 3,
                "LancerShieldList" => 4,
                _ => -1,
            };
            if (slot < 0) { continue; }
            List<RateRow> target = table._optionRates[slot];
            target.Clear();
            int index = 0;
            foreach (XElement option in list.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                target.Add(new RateRow(
                    index++,
                    slot == 0 ? AttrInt(option, "SetOption") : 0,
                    AttrInt(option, "Luck"), AttrInt(option, "BonusLevel"),
                    AttrInt(option, "OptionRate"), AttrInt(option, "UnkRate")));
            }
        }
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}
