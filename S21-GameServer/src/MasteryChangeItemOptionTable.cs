using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// MasteryChangeOption.xml（原版 <c>sub_1402A6A20</c>）—— 大师洗练三向量。
///
/// <list type="bullet">
/// <item>Armor/&lt;Option&gt; → 11B {Seq, SetOption, Luck, BonusOption, Rate}；Seq 按节内顺序 0..N-1。</item>
/// <item>Shield/&lt;Option&gt; → 40B {Seq, Exc[6][5], Luck, BonusOption, Rate}；ExcN 以 ';'
/// 分隔至多 4 个整数（第 5 个即报原生 overflow）；"-1" 或 "*" ⇒ 五个 0xFF。</item>
/// <item>Weapon/&lt;Option&gt; → 同一 40B 布局，但 ExcN 是单整数，只填每槽首字节。</item>
/// </list>
/// <para>装载前清空三向量；缺失属性按 0。原版对非法 / 超长 Exc 串走
/// "error value array corrupted/overflow" 中止，本实现以 <see cref="InvalidDataException"/> 表达。</para>
/// </summary>
internal sealed class MasteryChangeItemOptionTable
{
    internal sealed record ArmorRow(int Seq, int SetOption, int Luck, int BonusOption, int Rate);

    internal sealed record OptionRow(int Seq, byte[][] Exc, int Luck, int BonusOption, int Rate);

    private readonly List<ArmorRow> _armor = new();
    private readonly List<OptionRow> _shield = new();
    private readonly List<OptionRow> _weapon = new();

    internal static MasteryChangeItemOptionTable Empty { get; } = new();
    internal static MasteryChangeItemOptionTable Current { get; private set; } = Empty;
    internal static void Install(MasteryChangeItemOptionTable? table) => Current = table ?? Empty;

    internal int ArmorCount => _armor.Count;
    internal int ShieldCount => _shield.Count;
    internal int WeaponCount => _weapon.Count;
    internal IReadOnlyList<ArmorRow> Armor => _armor;
    internal IReadOnlyList<OptionRow> Shield => _shield;
    internal IReadOnlyList<OptionRow> Weapon => _weapon;

    internal static MasteryChangeItemOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            MasteryChangeItemOptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[MasteryChangeItemOption] loaded armor={table.ArmorCount} " +
                $"shield={table.ShieldCount} weapon={table.WeaponCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[MasteryChangeItemOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MasteryChangeItemOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "MasteryChangeOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("MasteryChangeOption root element missing");

        var table = new MasteryChangeItemOptionTable();
        foreach (XElement section in root.Elements())
        {
            IEnumerable<XElement> options = section.Elements().Where(e => e.Name.LocalName == "Option");
            switch (section.Name.LocalName)
            {
                case "Armor":
                    int armorSeq = 0;
                    foreach (XElement option in options)
                    {
                        table._armor.Add(new ArmorRow(
                            armorSeq++, AttrInt(option, "SetOption"), AttrInt(option, "Luck"),
                            AttrInt(option, "BonusOption"), AttrInt(option, "Rate")));
                    }
                    break;
                case "Shield":
                    int shieldSeq = 0;
                    foreach (XElement option in options)
                    {
                        table._shield.Add(new OptionRow(
                            shieldSeq++, ParseShieldExc(option), AttrInt(option, "Luck"),
                            AttrInt(option, "BonusOption"), AttrInt(option, "Rate")));
                    }
                    break;
                case "Weapon":
                    int weaponSeq = 0;
                    foreach (XElement option in options)
                    {
                        table._weapon.Add(new OptionRow(
                            weaponSeq++, ParseWeaponExc(option), AttrInt(option, "Luck"),
                            AttrInt(option, "BonusOption"), AttrInt(option, "Rate")));
                    }
                    break;
            }
        }
        return table;
    }

    private static byte[][] ParseShieldExc(XElement option)
    {
        var exc = new byte[6][];
        for (int i = 0; i < 6; i++)
        {
            exc[i] = new byte[5];
            string? raw = option.Attribute($"Exc{i + 1}")?.Value;
            if (raw is null) { continue; }
            if (raw is "-1" or "*")
            {
                Array.Fill(exc[i], (byte)0xFF);
                continue;
            }

            string[] tokens = raw.Split(';');
            if (tokens.Length >= 5)
            {
                throw new InvalidDataException($"Shield Exc{i + 1} value array overflow [{raw}]");
            }
            for (int k = 0; k < tokens.Length; k++)
            {
                if (!int.TryParse(tokens[k], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                {
                    throw new InvalidDataException($"Shield Exc{i + 1} value array corrupted [{raw}]");
                }
                exc[i][k] = unchecked((byte)value);
            }
        }
        return exc;
    }

    private static byte[][] ParseWeaponExc(XElement option)
    {
        var exc = new byte[6][];
        for (int i = 0; i < 6; i++)
        {
            exc[i] = new byte[5];
            exc[i][0] = unchecked((byte)AttrInt(option, $"Exc{i + 1}"));
        }
        return exc;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}
