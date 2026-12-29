using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// <c>Data/Item/ItemDrop.xml</c> 特殊掉落表 —— 原版装载器 <c>sub_140388E20</c>
/// （<c>ida_pseudo/GameServer_pseudo/shard_015.json</c>，全文
/// <c>docs/evidence/gs-gap-repair-20261030/raw_0x140388e20.txt</c>）。
///
/// <para><b>记录形状</b>：72 B/条，18 个 i32，按解析序落
/// <c>Index/Level/Grade/Option0..6/Duration/Durability/MapNumber/MonsterClass/
/// MonsterLevelMin/MonsterLevelMax/ItemBagIndex/DropRate</c>。装载前整体清零（最多 3,000 条），
/// <c>Name</c> 属性原生不读。数值走 <c>strtol</c>：十进制，<c>0x</c> 前缀按十六进制；
/// 属性缺失 ⇒ 0，唯一例外是 <c>Durability</c> 缺失 ⇒ −1。</para>
///
/// <para><b>消费现状（如实）</b>：消费者 <c>sub_140389F20</c> 调用点在 <c>sub_1403C1540:757</c>
/// （事件袋之后、普通候选池之前），但其速率修正前置 <c>sub_1402D49C0</c> 的 30×11 dword 表
/// 装载器不在 2026-09-05 伪码快照里 ⇒ 本仓只落装载器，<b>不接线消费者</b>，
/// 避免产出「率偏离原生」的假实装。缺口仍归总账 G-02。</para>
/// </summary>
internal sealed class ItemDropSpecialTable
{
    /// <summary>原版清场长度 <c>0x34BC0 / 72</c> = 3,000 条；超出时原生越界，本实现截断。</summary>
    internal const int MaxRecords = 3000;

    internal readonly record struct Entry(
        int Index,
        int Level,
        int Grade,
        int Option0,
        int Option1,
        int Option2,
        int Option3,
        int Option4,
        int Option5,
        int Option6,
        int Duration,
        int Durability,
        int MapNumber,
        int MonsterClass,
        int MonsterLevelMin,
        int MonsterLevelMax,
        int ItemBagIndex,
        int DropRate);

    private readonly List<Entry> _entries = new();

    internal static ItemDropSpecialTable Empty { get; } = new();
    internal static ItemDropSpecialTable Current { get; private set; } = Empty;
    internal static void Install(ItemDropSpecialTable? table) => Current = table ?? Empty;

    internal int Count => _entries.Count;
    internal IReadOnlyList<Entry> Entries => _entries;

    internal static ItemDropSpecialTable Load(string path, ServerLog? log)
    {
        try
        {
            ItemDropSpecialTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ItemDrop] loaded rows={table.Count} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or System.Xml.XmlException)
        {
            log?.Warn($"[ItemDrop] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ItemDropSpecialTable Parse(string content)
    {
        var table = new ItemDropSpecialTable();
        XDocument document = XDocument.Parse(content);
        XElement? root = document.Root;
        if (root is null || root.Name.LocalName != "ItemDrop")
        {
            return table;
        }

        foreach (XElement info in root.Elements())
        {
            if (info.Name.LocalName != "Info")
            {
                continue;
            }

            if (table._entries.Count >= MaxRecords)
            {
                break;
            }

            table._entries.Add(ParseEntry(info));
        }

        return table;
    }

    private static Entry ParseEntry(XElement info) => new(
        Index: NativeInt(info.Attribute("Index")?.Value),
        Level: NativeInt(info.Attribute("Level")?.Value),
        Grade: NativeInt(info.Attribute("Grade")?.Value),
        Option0: NativeInt(info.Attribute("Option0")?.Value),
        Option1: NativeInt(info.Attribute("Option1")?.Value),
        Option2: NativeInt(info.Attribute("Option2")?.Value),
        Option3: NativeInt(info.Attribute("Option3")?.Value),
        Option4: NativeInt(info.Attribute("Option4")?.Value),
        Option5: NativeInt(info.Attribute("Option5")?.Value),
        Option6: NativeInt(info.Attribute("Option6")?.Value),
        Duration: NativeInt(info.Attribute("Duration")?.Value),
        // 原生只在 Durability 属性节点缺席时预置 -1；节点在场但内容为空 ⇒ strtol("") = 0。
        Durability: info.Attribute("Durability") is { } durability
            ? NativeInt(durability.Value)
            : -1,
        MapNumber: NativeInt(info.Attribute("MapNumber")?.Value),
        MonsterClass: NativeInt(info.Attribute("MonsterClass")?.Value),
        MonsterLevelMin: NativeInt(info.Attribute("MonsterLevelMin")?.Value),
        MonsterLevelMax: NativeInt(info.Attribute("MonsterLevelMax")?.Value),
        ItemBagIndex: NativeInt(info.Attribute("ItemBagIndex")?.Value),
        DropRate: NativeInt(info.Attribute("DropRate")?.Value));

    /// <summary>
    /// <c>strtol</c> 口径：跳过前导空白、识别符号与 <c>0x</c> 前缀、无数字 ⇒ 0；
    /// 越界钳到 i32（原生把 64 位结果直接截断，本实现选安全钳位）。
    /// </summary>
    private static int NativeInt(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        int index = 0;
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        bool negative = false;
        if (index < text.Length && (text[index] == '+' || text[index] == '-'))
        {
            negative = text[index] == '-';
            index++;
        }

        int numberBase = 10;
        if (index + 1 < text.Length && text[index] == '0'
            && (text[index + 1] == 'x' || text[index + 1] == 'X'))
        {
            numberBase = 16;
            index += 2;
        }

        long value = 0;
        bool any = false;
        for (; index < text.Length; index++)
        {
            int digit = text[index] switch
            {
                >= '0' and <= '9' => text[index] - '0',
                >= 'a' and <= 'f' => text[index] - 'a' + 10,
                >= 'A' and <= 'F' => text[index] - 'A' + 10,
                _ => -1,
            };
            if (digit < 0 || digit >= numberBase)
            {
                break;
            }

            any = true;
            value = value * numberBase + digit;
            if (value > int.MaxValue + 1L)
            {
                value = int.MaxValue + 1L;
                break;
            }
        }

        if (!any)
        {
            return 0;
        }

        if (negative)
        {
            value = -value;
        }

        return value switch
        {
            > int.MaxValue => int.MaxValue,
            < int.MinValue => int.MinValue,
            _ => (int)value,
        };
    }
}