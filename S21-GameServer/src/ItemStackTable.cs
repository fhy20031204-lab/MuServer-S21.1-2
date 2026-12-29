using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ItemStack.xml（原版 <c>sub_1403A0EE0</c>）—— 拆分/换码映射：
/// <c>&lt;Item Index Level CreateItemIndex MultiSplit/&gt;</c>。
/// <para>缺省值来自伪码：Index=0、Level=−1、CreateItemIndex=−1、MultiSplit=0；
/// 映射按 Index 插入（<c>std::map::insert</c> ⇒ 重复 Index 先到先得）。</para>
/// </summary>
internal sealed class ItemStackTable
{
    internal sealed record Row(int Index, int Level, int CreateItemIndex, int MultiSplit);

    private readonly Dictionary<int, Row> _rows = new();

    internal static ItemStackTable Empty { get; } = new();
    internal static ItemStackTable Current { get; private set; } = Empty;
    internal static void Install(ItemStackTable? table) => Current = table ?? Empty;
    internal int Count => _rows.Count;

    internal bool TryGet(int index, out Row row) => _rows.TryGetValue(index, out row!);

    /// <summary>
    /// ★ 原版 <c>sub_1403A1640(a1, a2 = 主码, a3 = 等级)</c> 的**等级门**：主码命中后还要过
    /// 「<c>a3 == -1</c> ⇒ 不比；否则行 <c>Level == -1</c>（通配）或 <c>== a3</c>」才返回
    /// <c>CreateItemIndex</c>，否则返回 <c>-1</c>。一手伪码 =
    /// <c>v8 = *(DWORD*)(i_1 + 36); if (v8 == -1 || v8 == a3) return *(DWORD*)(i_1 + 44);</c>
    /// （<c>i_1 + 36</c> = 行 <c>Level</c>、<c>+ 44</c> = 行 <c>CreateItemIndex</c>）。
    /// <para>权威包 <c>ItemStack.xml</c> 32 行<b>全是 <c>Level = -1</c></b> ⇒ 今天两种重载结果相同；
    /// 但换码链（0x24 满堆）真正接线时必须走这一版，否则「同主码不同等级」会误换码。</para>
    /// </summary>
    internal bool TryGet(int index, int level, out Row row)
    {
        if (!_rows.TryGetValue(index, out row!))
        {
            return false;
        }

        return level == -1 || row.Level == -1 || row.Level == level;
    }

    internal static ItemStackTable Load(string path, ServerLog? log)
    {
        try
        {
            ItemStackTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ItemStack] loaded {table.Count} records from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ItemStack] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ItemStackTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ItemStack" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ItemStack root element missing");

        var table = new ItemStackTable();
        foreach (XElement element in root.Descendants("Item"))
        {
            // ★ Index 坏值不能当 0 收：0 是合法物品号，收进去会以「真件」的身份被 TryGet 命中，
            //   且 TryAdd 让首条占位 ⇒ 后面真正的 0 号反被丢掉。缺属性仍按 0（原口径），
            //   属性在但读不出数才跳行并计数。
            if (IsMalformedInt(element, "Index", table)) continue;
            int index = ParseInt(element, "Index", 0, table);
            int level = ParseInt(element, "Level", -1, table);
            int create = ParseInt(element, "CreateItemIndex", -1, table);
            int multiSplit = ParseInt(element, "MultiSplit", 0, table);
            table._rows.TryAdd(index, new Row(index, level, create, multiSplit));
        }

        return table;
    }

    private static int ParseInt(XElement element, string attribute, int fallback, ItemStackTable table)
    {
        string? raw = element.Attribute(attribute)?.Value;
        if (raw is null) return fallback;                     // 件里没写这一列 ⇒ 原口径取默认值
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            // 属性写了但读不出数：不能与「没写」混为一条，否则部署件改坏时静默按默认值跑。
            table.MalformedAttributes++;
            return fallback;
        }
        return value;
    }

    /// <summary>属性存在但无法解析为整数 ⇒ true（缺属性不算坏，走原默认值口径）。</summary>
    private static bool IsMalformedInt(XElement element, string attribute, ItemStackTable table)
    {
        string? raw = element.Attribute(attribute)?.Value;
        if (raw is null) return false;
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return false;
        table.MalformedAttributes++;
        return true;
    }

    /// <summary>装载期发现的坏属性计数（缺列不计，只数「写了但读不出」）。</summary>
    internal int MalformedAttributes { get; private set; }
}
