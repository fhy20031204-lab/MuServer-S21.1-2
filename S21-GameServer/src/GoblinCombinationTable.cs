using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// GoblinCombination.xml（原版 <c>sub_14020DBC0</c>）—— <b>只读 Enabled</b>，写 <c>byte_144CF028C</c>；
/// 原版解析完根属性后立即释放 XML 树，<b>完全不解析</b> CombinationMaterials / CombinationResult /
/// Mix / MaterialList / CharmOption（伪码 L195-223）。故本类只建模开关，不虚构材料/配方表。
/// <para>消费：0xE8/01、/03、/04 三个 handler 首行 <c>if (!Enabled) return</c>。</para>
/// </summary>
internal sealed class GoblinCombinationTable
{
    private GoblinCombinationTable(bool enabled) => Enabled = enabled;

    internal static GoblinCombinationTable Empty { get; } = new(false);
    internal static GoblinCombinationTable Current { get; private set; } = Empty;
    internal static void Install(GoblinCombinationTable? table) => Current = table ?? Empty;

    internal bool Enabled { get; }

    internal static GoblinCombinationTable Load(string path, ServerLog? log)
    {
        try
        {
            GoblinCombinationTable table = Parse(File.ReadAllText(path));
            log?.Info($"[GoblinCombination] Enabled={table.Enabled} (native loads only the root switch) from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[GoblinCombination] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static GoblinCombinationTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "GoblinCombination" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("GoblinCombination root element missing");

        string? enabled = root.Attribute("Enabled")?.Value;
        return new GoblinCombinationTable(
            int.TryParse(enabled, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value != 0);
    }
}
