using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// 原版 LuckyItem 全局 RB 树 <c>i_34</c>（装载器 <c>sub_1403AB6A0</c>）的托管实装。
///
/// <para><b>数据源</b>：<c>Data/Item/Lucky Item - Settings/LuckySystem.xml</c> 的
/// <c>LuckyListItem/*/ItemList/Item</c>；每项按 <c>Category&lt;&lt;9 | Index</c> 展平成 itemID
/// （伪码 <c>v202 = v97 + (v91 &lt;&lt; 9)</c>，v91=Category、v97=Index；插入 <c>sub_1403ADE70(&amp;i_34, …)</c>）。
/// <c>LuckyMainItem/CardInfo</c> 进的是另一张 <c>i_57</c>，不在本表。</para>
///
/// <para><b>节点头记录 144 B（<c>sub_1404FFDD8(0x90)</c>）与列认定</b>（2026-11-01 一手反汇编 +
/// 装载器 <c>13_sub_1403AB6A0.c</c> 逐条对齐，插入件 <c>sub_1403ADE70</c> 的落盘序列
/// <c>+28=dword0 / +32..47=dword1..4 / +48..63=dword5..8 / … / +124..139=dword24..27</c>）：
/// <c>+28</c> 键、<c>+32</c> 键副本、<c>+36/+40</c> 装载期两列（原码 <c>__PAIR64__(v81, v194)</c>，
/// 全库无读者）、<c>+44</c> = XML <c>Decay</c>、<c>+48..+72</c> = <c>Option0..Option6</c>、
/// <c>+76..+136</c> = 16 职业列（<c>DW DK FE MG DL SU RF GL RW SL GC KM LM IK AL CS</c>，
/// 由 <c>sub_1404B5130(n)</c> 逐名列匹配）。</para>
///
/// <para>★ <b>只有 <c>+44 = Decay</c> 一列有读者</b>：离线全库 15,934 函数扫描（<c>.ida-mcp/_r141_i34_readers.txt</c>）
/// 里 29 个函数触及 <c>i_34</c>，除 <c>sub_14037EDE0</c> 读 <c>node+44</c> 外全部只做成员判定
/// （读 <c>+25</c> 哨兵 / <c>+28</c> 键）⇒ 16 职业列与 <c>Option0..6</c> 是<b>装载但不消费</b>，
/// 本表因此不为其建模（见总账 §1.8 登记）。成员判定语义 = 磨损腿 / 修理门③ / 仓库存入 / 可叠物品拆分
/// （<c>sub_1403BF970</c> ⇒ 命中即拒拆）共同用的那道「衰减清单」门。</para>
///
/// <para><b>当前消费点</b>：仓库存入 <c>sub_140395740:66..78</c> 在物品主码有效性之后、
/// <c>+230</c> 时效门之前查 <c>i_34</c>，命中 ⇒ 返回 -1（不可存仓）；
/// 修理链门⑥（<see cref="ItemRepairFlow"/>）同向；
/// 装备自然衰减腿 <see cref="ItemWearFlow"/> 取 <c>Decay</c> 作磨损计数上限。
/// 个人商店上架（<c>0x1402448D0</c>）也查同一棵树；本仓该写链仍走 EXDS，GS 侧未再加判。</para>
/// </summary>
internal static class LuckyItemTable
{
    /// <summary>键 → <c>Decay</c>（原码 <c>node+44</c>）。键存在即「在衰减清单里」。</summary>
    private static Dictionary<int, int>? _decayByItem;

    public static bool IsLoaded => _decayByItem is not null;

    public static int Count => _decayByItem?.Count ?? 0;

    public static void Install(IEnumerable<LuckyItemEntry> entries)
    {
        var map = new Dictionary<int, int>();
        foreach (LuckyItemEntry entry in entries)
        {
            if ((uint)entry.ItemIndex <= ItemTable.ItemIndexMax)
            {
                // 原码 sub_1403ADE70 只在「键未命中」时建节（命中 ⇒ v13=0 不写）⇒ 重复键首条胜。
                map.TryAdd(entry.ItemIndex, entry.Decay);
            }
        }

        _decayByItem = map;
    }

    public static void Clear() => _decayByItem = null;

    public static bool IsLuckyItem(int itemIndex) => _decayByItem?.ContainsKey(itemIndex) == true;

    /// <summary>取 <c>Decay</c>（<c>node+44</c>）—— 原码缺该列时 <c>strtol</c> 兜底 0，故未写属性 = 0。</summary>
    public static bool TryGetWearDecay(int itemIndex, out int decay)
    {
        if (_decayByItem is { } map)
        {
            return map.TryGetValue(itemIndex, out decay);
        }

        decay = 0;
        return false;
    }

    public static LuckyItemParseResult Parse(string xml)
    {
        var entries = new List<LuckyItemEntry>();
        int invalid = 0;
        XElement? list = XDocument.Parse(xml).Root?.Element("LuckyListItem");
        if (list is null)
        {
            return new LuckyItemParseResult(entries, invalid);
        }

        foreach (XElement item in list.Elements("ItemList").SelectMany(listElement => listElement.Elements("Item")))
        {
            if (!int.TryParse(item.Attribute("Category")?.Value, out int category)
                || !int.TryParse(item.Attribute("Index")?.Value, out int index))
            {
                invalid++;
                continue;
            }

            int itemId = (category << 9) + index;
            if ((uint)itemId > ItemTable.ItemIndexMax)
            {
                invalid++;
                continue;
            }

            // Decay 缺省/非法 ⇒ 0（原码 LABEL_317 的兜底值）。
            int.TryParse(item.Attribute("Decay")?.Value, out int decay);
            entries.Add(new LuckyItemEntry(itemId, decay));
        }

        return new LuckyItemParseResult(entries, invalid);
    }

    public static bool Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            Clear();
            log?.Warn($"[LuckyItem] ★ 未装载（{path} 不存在）⇒ 仓库 LuckyItem 禁存门不生效。");
            return false;
        }

        try
        {
            LuckyItemParseResult parsed = Parse(File.ReadAllText(path));
            Install(parsed.Entries);
            int noDecay = parsed.Entries.Count(entry => entry.Decay == 0);
            log?.Info(
                $"[LuckyItem] 装载完成：{Count} 项" +
                (noDecay > 0 ? $"（Decay 缺省 0 的 {noDecay} 项 ⇒ 磨损计数一超即扣耐久）" : "") +
                (parsed.InvalidCount > 0 ? $"（无效/越界 {parsed.InvalidCount} 项已跳过）" : ""));
            return true;
        }
        catch (Exception exception) when (exception is IOException or System.Xml.XmlException)
        {
            Clear();
            log?.Warn($"[LuckyItem] ★ 解析失败（{path}）：{exception.Message} ⇒ 禁存门不生效。");
            return false;
        }
    }
}

/// <summary>一条 <c>i_34</c> 记录 —— <c>Decay</c> = 原码 <c>node+44</c> 唯一被消费的列。</summary>
internal readonly record struct LuckyItemEntry(int ItemIndex, int Decay);

internal readonly record struct LuckyItemParseResult(IReadOnlyList<LuckyItemEntry> Entries, int InvalidCount);
