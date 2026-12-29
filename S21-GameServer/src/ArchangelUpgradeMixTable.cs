using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ArchangelUpgradeMix.xml（原版 <c>sub_1401977A0</c>，PathInfo 键 <c>ArchangelUpgrade</c>；
/// 驱动者 = 数据面编排器 <c>sub_14043B0A0</c>，本仓 <c>GameServerHost.LoadDataPlaneB7</c>）。
///
/// <para><b>一手伪码（<c>ida_pseudo/GameServer_pseudo/shard_009.json</c> 键 <c>0x1401977a0</c>）</b>：</para>
/// <list type="bullet">
/// <item>装载前先清表：<c>qword_144CEFD40 = 0</c>（map size 归零）。</item>
/// <item>根元素名必须是 <c>ArchangelWeaponMix</c>（<c>j_strcmp(aArchangelweapo, …)</c>）；
/// 根属性 <c>OptionUpgradeType</c> ⇒ 标量 <c>dword_144CEFD30</c>（缺属性/缺根 ⇒ 0）。</item>
/// <item>子元素 <c>Item</c>，属性 <c>Index</c> / <c>IndexResult</c> / <c>Option0</c>..<c>Option6</c>；
/// 全部经 <c>strtol</c>（缺属性 ⇒ 0）。</item>
/// <item>容器 = <c>std::map&lt;int, 72B 节点&gt;</c>（<c>qword_144CEFD38</c>）：节点 0x48B，
/// <c>+28</c> = 键（= <c>Index</c>）、<c>+32</c> = 键副本、<c>+36</c> = <c>IndexResult</c>、
/// <c>+40..+64</c> = <c>Option0..6</c>。<b>重复 Index ⇒ 不插入</b>（只在“未命中”分支建节点）。</item>
/// </list>
///
/// <para>★ 消费者 = <c>sub_1402F2260</c>（0x86/0x87 AbsoluteArchangel）：32 槽 × 312B 合成窗
/// （<c>sess+1248</c>）配方 <c>7511×1 + 7181/7182/7184×30 + 6159×1</c>，并取窗内唯一
/// “等级 15 ∧ <c>槽+202 == 4</c>” 的装备按 <c>Index</c> 查本表拿 <c>IndexResult</c>。
/// 该消费者依赖尚未建模的 32 槽合成窗容器 ⇒ 本仓先落<b>装载器/表类</b>，
/// 合成链登记在总账 G-45 A④ 之外的「Archangel 合成链」待办里，不在此假装已接。</para>
/// </summary>
internal sealed class ArchangelUpgradeMixTable
{
    /// <summary>72B 节点载荷：<c>{ Index(键), IndexResult, Option0..6 }</c>。</summary>
    internal readonly record struct Row(
        int Index, int IndexResult,
        int Option0, int Option1, int Option2, int Option3, int Option4, int Option5, int Option6);

    private readonly Dictionary<int, Row> _rows = new();

    internal static ArchangelUpgradeMixTable Empty { get; } = new();
    internal static ArchangelUpgradeMixTable Current { get; private set; } = Empty;
    internal static void Install(ArchangelUpgradeMixTable? table) => Current = table ?? Empty;

    /// <summary>原版标量 <c>dword_144CEFD30</c>：0 = 原版全属性（固定 1798/39 选项），1 = 自定义选项。</summary>
    internal int OptionUpgradeType { get; private set; }

    internal int Count => _rows.Count;
    internal IReadOnlyCollection<Row> Rows => _rows.Values;

    internal bool TryGet(int itemIndex, out Row row) => _rows.TryGetValue(itemIndex, out row);

    internal static ArchangelUpgradeMixTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[ArchangelUpgrade] 缺件 {path} ⇒ 空表（0x86/0x87 合成查表恒空）");
            return Empty;
        }

        try
        {
            ArchangelUpgradeMixTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ArchangelUpgrade] rows={table.Count} optionUpgradeType={table.OptionUpgradeType} " +
                $"from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ArchangelUpgrade] 解析失败 {path}: {error.Message} ⇒ 空表");
            return Empty;
        }
    }

    internal static ArchangelUpgradeMixTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ArchangelWeaponMix" } parsedRoot
            ? parsedRoot
            : throw new InvalidDataException("ArchangelWeaponMix root element missing");

        var table = new ArchangelUpgradeMixTable
        {
            OptionUpgradeType = ParseInt(root.Attribute("OptionUpgradeType")?.Value),
        };

        foreach (XElement item in root.Elements().Where(e => e.Name.LocalName == "Item"))
        {
            int index = ParseInt(item.Attribute("Index")?.Value);
            // 原版只在“map 未命中”分支建节点 ⇒ 重复 Index 保留首条。
            table._rows.TryAdd(index, new Row(
                index,
                ParseInt(item.Attribute("IndexResult")?.Value),
                ParseInt(item.Attribute("Option0")?.Value),
                ParseInt(item.Attribute("Option1")?.Value),
                ParseInt(item.Attribute("Option2")?.Value),
                ParseInt(item.Attribute("Option3")?.Value),
                ParseInt(item.Attribute("Option4")?.Value),
                ParseInt(item.Attribute("Option5")?.Value),
                ParseInt(item.Attribute("Option6")?.Value)));
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}
