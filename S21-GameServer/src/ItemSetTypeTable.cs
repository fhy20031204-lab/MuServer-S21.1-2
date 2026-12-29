using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ★ SetItemType 链接表（原版 <c>qword_1445265D8</c>，16 B/项 × 11264）——
/// <c>+32</c> 调整链支 A 的门。装载器 <c>CSetItemType::Load</c> = <c>sub_140459030</c>。
///
/// <para><b>数据源</b>：<c>[PathInfo] SetItemType=Item\SetItem - Settings\SetItemType.xml</c>。
/// 记录：<c>&lt;ItemOptionList Index=… OptionIndex0=… OptionIndex1=… OptionIndex2=…/&gt;</c>。</para>
///
/// <para><b>表项布局</b>（一手 store 位移 <c>0x14045941F..437</c>）：</para>
/// <code>
/// +0  dword = Index（自索引；未登记 = 0xFFFFFFFF）
/// +4  dword = OptionIndex0
/// +8  dword = OptionIndex1
/// +12 dword = OptionIndex2
/// </code>
/// 谓词：登记 ⇔ <c>表[code].Index ≤ 0x2BFF</c>（原版 <c>cmp dword, 2BFFh; ja 跳过</c>）。
/// </summary>
internal sealed class ItemSetTypeTable
{
    /// <summary>表容量（装载器越界判据 <c>Index ≥ 11264</c>）。</summary>
    public const int Capacity = 11264;

    private readonly int[] _index = new int[Capacity];
    private readonly int[] _opt0 = new int[Capacity];
    private readonly int[] _opt1 = new int[Capacity];
    private readonly int[] _opt2 = new int[Capacity];

    public ItemSetTypeTable()
    {
        Array.Fill(_index, -1);
        Array.Fill(_opt0, -1);
        Array.Fill(_opt1, -1);
        Array.Fill(_opt2, -1);
    }

    public int Count { get; private set; }

    public static ItemSetTypeTable Empty { get; } = new();

    /// <summary>
    /// 宿主装载后的当前表 —— <c>qword_1445265D8</c> 的等价物。
    /// ★ R179 收拢：此前这份静态只挂在 <see cref="ItemDurability"/> 的私有字段上
    /// （只喂 <c>+32</c> 支 A 那一格），而重算 pass <see cref="SetItemStatApply"/>
    /// 读的是**同一张表**（反汇编实证：`sub_140457B80` 里的 `n3_11` 就是
    /// <c>qword_1445265D8</c>，见 <c>.ida-runs/r179_n311.txt</c>）⇒ 单一真源放表类。
    /// </summary>
    internal static ItemSetTypeTable Current { get; private set; } = Empty;

    internal static void Install(ItemSetTypeTable? table) => Current = table ?? Empty;

    /// <summary>是否登记（原版 <c>表[2*code] ≤ 0x2BFF</c>）。</summary>
    public bool IsLinked(int code) =>
        (uint)code < Capacity && (uint)_index[code] <= ItemTable.ItemIndexMax;

    public bool TryGet(int code, out int option0, out int option1, out int option2)
    {
        option0 = option1 = option2 = 0;
        if (!IsLinked(code))
        {
            return false;
        }

        option0 = _opt0[code];
        option1 = _opt1[code];
        option2 = _opt2[code];
        return true;
    }

    public static ItemSetTypeTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[SetItemType] 链接表缺失（{path}）⇒ 支 A 恒跳过");
            return new ItemSetTypeTable();
        }

        try
        {
            ItemSetTypeTable table = Parse(File.ReadAllText(path));
            log?.Info($"[SetItemType] 已加载 {path}：{table.Count} 项");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[SetItemType] 解析失败（{path}）：{exception.Message} ⇒ 空表");
            return new ItemSetTypeTable();
        }
    }

    public static ItemSetTypeTable Parse(string xmlContent)
    {
        var table = new ItemSetTypeTable();
        XElement? root = XDocument.Parse(xmlContent).Root;
        if (root is null)
        {
            return table;
        }

        // <SetItemType><ItemOptionList …/></SetItemType>
        foreach (XElement item in root.Descendants("ItemOptionList"))
        {
            int index = ParseInt(item.Attribute("Index")?.Value);
            if (index < 0 || index >= Capacity)
            {
                continue;   // 原版：error index overflow
            }

            if (table._index[index] < 0)
            {
                table.Count++;
            }

            table._index[index] = index;
            table._opt0[index] = ParseInt(item.Attribute("OptionIndex0")?.Value);
            table._opt1[index] = ParseInt(item.Attribute("OptionIndex1")?.Value);
            table._opt2[index] = ParseInt(item.Attribute("OptionIndex2")?.Value);
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, out int value) ? value : 0;
}
