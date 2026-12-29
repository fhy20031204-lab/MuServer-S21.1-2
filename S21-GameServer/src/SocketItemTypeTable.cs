using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// SocketItemType.xml（原版 <c>sub_14048D0A0</c>，<c>dword_144561B18/B1C</c> 两张 11264 槽成对表）。
///
/// <para>记录：<c>&lt;Item Section="…" Type="…" MaxSocket="…"/&gt;</c>；
/// 槽号 = <c>(Section &lt;&lt; 9) | Type</c>，越界（&lt;0 或 ≥11264）在原版是
/// <c>[SocketItemType][Load] error index overflow</c> 并中止整次装载 ⇒ 本实现同样抛错后降级空表。</para>
///
/// <para>原版清表：<c>B18[2n] = -1</c>、<c>B1C[2n] = 0</c>（n = 0..11263）。
/// 登记行写 <c>B18[2n] = n</c>、<c>B1C[2n] = MaxSocket</c>（缺属性 ⇒ 0）。
/// 消费谓词 <c>B18[2n] ≤ 0x2BFF</c> = 本类的 <see cref="IsRegistered"/>；容量 = <see cref="MaxSocket"/>。</para>
/// </summary>
internal sealed class SocketItemTypeTable
{
    internal const int Capacity = 11264;

    private readonly int[] _index = new int[Capacity];
    private readonly int[] _maxSocket = new int[Capacity];

    internal SocketItemTypeTable()
    {
        Array.Fill(_index, -1);
    }

    internal static SocketItemTypeTable Empty { get; } = new();

    /// <summary>原版 .data 表在装载前无“已加载”概念；Empty 表示未装载，走静态快照回退。</summary>
    internal static SocketItemTypeTable Current { get; private set; } = Empty;

    internal bool IsLoaded { get; private init; }
    internal int Count { get; private set; }

    internal static void Install(SocketItemTypeTable? table) => Current = table ?? Empty;

    internal bool IsRegistered(int itemIndex) =>
        (uint)itemIndex < Capacity && _index[itemIndex] == itemIndex;

    internal int MaxSocket(int itemIndex) => IsRegistered(itemIndex) ? _maxSocket[itemIndex] : 0;

    /// <summary>已装载表走表内 MaxSocket；未装载时回退调用方给定的既有常量。</summary>
    internal int MaxSocketOr(int itemIndex, int fallback) => IsLoaded ? MaxSocket(itemIndex) : fallback;

    internal static SocketItemTypeTable Load(string path, ServerLog? log)
    {
        try
        {
            SocketItemTypeTable table = Parse(File.ReadAllText(path));
            log?.Info($"[SocketItemType] loaded {table.Count} records from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[SocketItemType] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static SocketItemTypeTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "SocketItemType" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("SocketItemType root element missing");

        var table = new SocketItemTypeTable { IsLoaded = true };
        foreach (XElement item in root.Descendants("Item"))
        {
            int section = ParseInt(item.Attribute("Section")?.Value);
            int type = ParseInt(item.Attribute("Type")?.Value);
            long flat = ((long)section << 9) + type;
            if (flat < 0 || flat >= Capacity)
            {
                throw new InvalidDataException($"[SocketItemType][Load] error index overflow:{flat}");
            }

            int index = (int)flat;
            if (table._index[index] < 0)
            {
                table.Count++;
            }

            table._index[index] = index;
            table._maxSocket[index] = ParseInt(item.Attribute("MaxSocket")?.Value);
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}
