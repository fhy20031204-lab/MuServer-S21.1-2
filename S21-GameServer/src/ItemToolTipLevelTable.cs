using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ItemToolTipLevel.xml（原版 <c>sub_14032B4C0</c>，PathInfo 键 <c>ItemToolTipLevel</c>；
/// 驱动者 = 数据面编排器 <c>sub_14043B850</c>，本仓 <c>GameServerHost.LoadDataPlaneB7</c>）。
///
/// <para><b>容器形状（一手伪码）</b>：<c>std::map&lt;int, std::vector&lt;40B 记录&gt;&gt;</c>
/// （<c>qword_1492C33E8</c> 根 + <c>qword_1492C33F0</c> 计数；节点 0x40B，键在 <c>+32</c>，
/// 向量三指针在 <c>+40/+48/+56</c>）。</para>
/// <list type="bullet">
/// <item>map 键 = <c>Type + (Section &lt;&lt; 9)</c>（伪码 <c>v92 = v22 + (v28 &lt;&lt; 9)</c>；
/// <c>v22</c> = <c>Type</c>、<c>v28</c> = <c>Section</c>）。</item>
/// <item>向量元素 40B = <c>{ int Key（与 map 键同值）, int Level, std::string Name（32B MSVC SSO） }</c>
/// （伪码 <c>*v60 = v92; v60[1] = v93; sub_14017B610(v60 + 2, &amp;v94)</c>，<c>v93</c> = <c>Level</c>）。</item>
/// <item>重复 map 键 ⇒ <b>追加</b>到既有向量（<c>sub_140333140</c> push_back），<b>不去重</b>；
/// 新键 ⇒ <c>sub_1404FFDD8(0x40)</c> 建节点 + <c>sub_140018250</c> 挂树。</item>
/// <item>缺 <c>Name</c> 属性 ⇒ 空串（伪码 <c>v56 = &amp;unk_14055C33C</c>，PE 直读 = 单个 <c>0x00</c>）；
/// 缺 <c>Section</c>/<c>Type</c>/<c>Level</c> ⇒ 0。</item>
/// </list>
///
/// <para>★ <b>GS 侧零读者</b>：容器 <c>qword_1492C33E8</c> 在全镜像内只有 ctor（<c>sub_1402B72B0</c> 段）
/// 与本装载器两条引用，无任何业务读点 ⇒ 本仓只建装载器/表类，<b>不接功能</b>（疑客户端显示表）。
/// 本节结论与 <c>_r140_loader_gap.tsv</c> 第 51 行一致。</para>
/// </summary>
internal sealed class ItemToolTipLevelTable
{
    /// <summary>40B 向量元素：<c>Key</c> 与 map 键同值，<c>Level</c> 为行级等级，<c>Name</c> 为显示名。</summary>
    internal readonly record struct Row(int Key, int Level, string Name);

    private readonly Dictionary<int, List<Row>> _entries = new();

    internal static ItemToolTipLevelTable Empty { get; } = new();
    internal static ItemToolTipLevelTable Current { get; private set; } = Empty;
    internal static void Install(ItemToolTipLevelTable? table) => Current = table ?? Empty;

    /// <summary>map 键数（= 原版 <c>qword_1492C33F0</c> 的 map size）。</summary>
    internal int KeyCount => _entries.Count;

    /// <summary>向量元素总数（重复键已按 push_back 累加）。</summary>
    internal int RowCount => _entries.Values.Sum(rows => rows.Count);

    internal bool TryGet(int key, out IReadOnlyList<Row> rows)
    {
        if (_entries.TryGetValue(key, out List<Row>? found))
        {
            rows = found;
            return true;
        }

        rows = Array.Empty<Row>();
        return false;
    }

    internal static ItemToolTipLevelTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[ItemToolTipLevel] 缺件 {path} ⇒ 空表（GS 零读者，不影响玩法）");
            return Empty;
        }

        try
        {
            ItemToolTipLevelTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ItemToolTipLevel] keys={table.KeyCount} rows={table.RowCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ItemToolTipLevel] 解析失败 {path}: {error.Message} ⇒ 空表");
            return Empty;
        }
    }

    /// <summary>按原版装载器逐属性取值；根元素必须是 <c>ItemToolTipLevel</c>。</summary>
    internal static ItemToolTipLevelTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ItemToolTipLevel" } parsedRoot
            ? parsedRoot
            : throw new InvalidDataException("ItemToolTipLevel root element missing");

        var table = new ItemToolTipLevelTable();
        foreach (XElement item in root.Elements().Where(e => e.Name.LocalName == "Item"))
        {
            int section = ParseInt(item.Attribute("Section")?.Value);
            int type = ParseInt(item.Attribute("Type")?.Value);
            int key = type + (section << 9);
            string name = item.Attribute("Name")?.Value ?? string.Empty;
            (table._entries.TryGetValue(key, out List<Row>? rows)
                ? rows
                : table._entries[key] = []).Add(new Row(key, ParseInt(item.Attribute("Level")?.Value), name));
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}
