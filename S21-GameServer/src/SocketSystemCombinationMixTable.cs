using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// SocketSystemCombinationMix.xml（原版 <c>sub_14048FDA0</c>）—— 七节标量 + 20 级数组：
///
/// <para>SocketUpgrade {MixMoney, MixRate, CreateType, SkillRate, LuckRate}；
/// UnSocketSeed / CombineSeedSphere / SeedSphereApplication / UnsocketSeedSphere /
/// SocketDecrease 各 {MixMoney, MixRate}；SeedSphereEnhance 含 ExtendedLevel20 与
/// Level[ID] 的 {Money, RuneCnt, Rate} 三个 20 槽数组。缺失节/属性按 0；
/// 原版对 ID 无越界检查（会写到相邻全局），本实现只接受 0..19 并记录警告。</para>
/// </summary>
internal sealed class SocketSystemCombinationMixTable
{
    internal sealed record SectionRow(int MixMoney, int MixRate);
    internal sealed record UpgradeRow(int MixMoney, int MixRate, int CreateType, int SkillRate, int LuckRate);
    internal sealed record LevelRow(int Id, int Money, int RuneCnt, int Rate);

    internal const int MaxLevels = 20;

    private readonly LevelRow[] _levels = Enumerable.Range(0, MaxLevels)
        .Select(id => new LevelRow(id, 0, 0, 0)).ToArray();
    private int _levelCount;

    internal static SocketSystemCombinationMixTable Empty { get; } = new();
    internal static SocketSystemCombinationMixTable Current { get; private set; } = Empty;
    internal static void Install(SocketSystemCombinationMixTable? table) => Current = table ?? Empty;

    internal UpgradeRow SocketUpgrade { get; private set; } = new(0, 0, 0, 0, 0);
    internal SectionRow UnSocketSeed { get; private set; } = new(0, 0);
    internal SectionRow CombineSeedSphere { get; private set; } = new(0, 0);
    internal SectionRow SeedSphereApplication { get; private set; } = new(0, 0);
    internal SectionRow UnsocketSeedSphere { get; private set; } = new(0, 0);
    internal SectionRow SocketDecrease { get; private set; } = new(0, 0);
    internal int ExtendedLevel20 { get; private set; }
    internal IReadOnlyList<LevelRow> Levels => _levels;
    internal int LevelCount => _levelCount;

    internal bool TryGetLevel(int id, out LevelRow row)
    {
        if ((uint)id < MaxLevels) { row = _levels[id]; return true; }
        row = null!;
        return false;
    }

    internal static SocketSystemCombinationMixTable Load(string path, ServerLog? log)
    {
        try
        {
            SocketSystemCombinationMixTable table = Parse(File.ReadAllText(path), log);
            log?.Info($"[SocketSystemCombinationMix] loaded levels={table.LevelCount} " +
                $"extendedLevel20={table.ExtendedLevel20} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[SocketSystemCombinationMix] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static SocketSystemCombinationMixTable Parse(string content, ServerLog? log = null)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "SocketSystemCombinationMix" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("SocketSystemCombinationMix root element missing");

        var table = new SocketSystemCombinationMixTable();
        foreach (XElement section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "SocketUpgrade":
                    table.SocketUpgrade = new UpgradeRow(
                        AttrInt(section, "MixMoney"), AttrInt(section, "MixRate"),
                        AttrInt(section, "CreateType"), AttrInt(section, "SkillRate"),
                        AttrInt(section, "LuckRate"));
                    break;
                case "UnSocketSeed":
                    table.UnSocketSeed = SectionOf(section);
                    break;
                case "CombineSeedSphere":
                    table.CombineSeedSphere = SectionOf(section);
                    break;
                case "SeedSphereApplication":
                    table.SeedSphereApplication = SectionOf(section);
                    break;
                case "UnsocketSeedSphere":
                    table.UnsocketSeedSphere = SectionOf(section);
                    break;
                case "SocketDecrease":
                    table.SocketDecrease = SectionOf(section);
                    break;
                case "SeedSphereEnhance":
                    table.ExtendedLevel20 = AttrInt(section, "ExtendedLevel20");
                    foreach (XElement level in section.Elements().Where(e => e.Name.LocalName == "Level"))
                    {
                        int id = AttrInt(level, "ID");
                        if ((uint)id >= MaxLevels)
                        {
                            log?.Warn($"[SocketSystemCombinationMix] Level ID {id} outside 0..{MaxLevels - 1}; native writes adjacent globals, dropped");
                            continue;
                        }
                        table._levels[id] = new LevelRow(
                            id, AttrInt(level, "Money"), AttrInt(level, "RuneCnt"), AttrInt(level, "Rate"));
                        table._levelCount++;
                    }
                    break;
            }
        }
        return table;
    }

    private static SectionRow SectionOf(XElement element) =>
        new(AttrInt(element, "MixMoney"), AttrInt(element, "MixRate"));

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}
