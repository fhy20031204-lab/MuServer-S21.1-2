using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// RingDurabilityDecrease.xml（原版 <c>sub_1404378B0</c>）—— 11264 槽 × 9B：
/// <c>+0 Index</c>（自索引，初值 −1）、<c>+4 DecDur</c>（初值 0）、<c>+8 CheckSafeZone</c>（初值 0）。
/// <para>记录：<c>&lt;Item Index DecDur CheckSafeZone/&gt;</c>；Index ≥ 11264 原版打
/// <c>[RingDurabilityDecrease] error itemIndex overflow</c> 并中止装载 ⇒ 本实现抛错后降级空表。</para>
/// <para>CheckSafeZone 原版判据：首字符 <c>'1'</c>，或首字符在 <c>'T'</c>（84）/
/// <c>'Y'</c>（89）位图内 ⇒ true；其余 false。</para>
/// </summary>
internal sealed class RingDurabilityDecreaseTable
{
    internal const int Capacity = 11264;

    private readonly int[] _index = new int[Capacity];
    private readonly int[] _decDur = new int[Capacity];
    private readonly bool[] _checkSafeZone = new bool[Capacity];

    internal RingDurabilityDecreaseTable()
    {
        Array.Fill(_index, -1);
    }

    internal static RingDurabilityDecreaseTable Empty { get; } = new();
    internal static RingDurabilityDecreaseTable Current { get; private set; } = Empty;
    internal static void Install(RingDurabilityDecreaseTable? table) => Current = table ?? Empty;
    internal int Count { get; private set; }

    internal bool IsRegistered(int itemIndex) =>
        (uint)itemIndex < Capacity && _index[itemIndex] == itemIndex;

    internal bool TryGet(int itemIndex, out int decDur, out bool checkSafeZone)
    {
        decDur = 0;
        checkSafeZone = false;
        if (!IsRegistered(itemIndex)) { return false; }
        decDur = _decDur[itemIndex];
        checkSafeZone = _checkSafeZone[itemIndex];
        return true;
    }

    internal static RingDurabilityDecreaseTable Load(string path, ServerLog? log)
    {
        try
        {
            RingDurabilityDecreaseTable table = Parse(File.ReadAllText(path));
            log?.Info($"[RingDurabilityDecrease] loaded {table.Count} records from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[RingDurabilityDecrease] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static RingDurabilityDecreaseTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "RingDurabilityDecrease" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("RingDurabilityDecrease root element missing");

        var table = new RingDurabilityDecreaseTable();
        foreach (XElement element in root.Descendants("Item"))
        {
            int index = ParseInt(element, "Index");
            if ((uint)index >= Capacity)
            {
                throw new InvalidDataException(
                    $"[RingDurabilityDecrease] error itemIndex overflow itemIndex:{index}");
            }

            if (table._index[index] < 0) { table.Count++; }
            table._index[index] = index;
            table._decDur[index] = ParseInt(element, "DecDur");
            table._checkSafeZone[index] = ParseCheckSafeZone(element.Attribute("CheckSafeZone")?.Value);
        }

        return table;
    }

    private static bool ParseCheckSafeZone(string? value)
    {
        if (string.IsNullOrEmpty(value)) { return false; }
        char first = value[0];
        return first == '1' || first == 'T' || first == 'Y';
    }

    private static int ParseInt(XElement element, string attribute) =>
        int.TryParse(element.Attribute(attribute)?.Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) ? value : 0;
}
