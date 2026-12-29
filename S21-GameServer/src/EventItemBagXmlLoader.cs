using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// 单袋 XML 装载器 —— 原版 <c>sub_14037F690</c>（<c>shard_015.json</c> 键 <c>0x14037f690</c>）。
///
/// <para><b>路径</b>：由 <c>sub_14043D440</c> 以
/// <c>sub_14037F690(record, "EventItemBag\\&lt;FindFirstFile 文件名&gt;")</c> 传入；
/// 文件以 <c>fopen(FileName, "rb")</c> + XML 解析器打开（伪码 <c>fopen</c> / <c>sub_1402B6BF0</c>，
/// 失败 <c>"Error - %s file load failed! (%s)"</c> + <c>__debugbreak()</c>）。</para>
///
/// <para><b>认的节点（逐字 <c>j_strcmp</c>/逐字节比较，大小写敏感）</b>：
/// 根 <c>ItemBag</c> → 首个子节点 <c>BagConfig</c> → 其属性；同级 <c>BagItems</c> → 其子节点
/// <c>Item</c> → 其属性。</para>
///
/// <para><b>认的属性（= 上述字符串表里被 <c>j_strcmp</c> 比较过的全部名字）</b>：</para>
/// <code>
/// BagConfig : Name DropZen ItemDropRate ItemDropCount SetItemDropRate ItemDropType
///             Fireworks GCStorageType GCRewardType GCExpireDay
/// Item      : Section Type MinLevel MaxLevel Durability Skill Luck Option Excellent
///             SetOption SetOptionIndex SocketOption SocketProbalty1 SocketProbalty2
///             SocketProbalty3 SocketProbalty4 SocketProbalty5
/// </code>
/// <para>★ 记录布局（直证）：BagConfig 写 <c>a1+8</c>(Name, 32 B) / <c>+40..+72</c> 九个 dword；
/// 每件写 64 B（<c>v242..v245</c> 四个 <c>__int128</c>，从 <c>a1+76</c> 起，最多 500 件，
/// 计数在 <c>a1+32076</c>）。第 1 个 dword = <c>Section &lt;&lt; 9 | Type</c>
/// （<c>n11264 = v118 + (v108 &lt;&lt; 9)</c>），越界 <c>&gt;= 11264</c> 或负 ⇒ −1。</para>
///
/// <para><b>⚠ 更正一处常见误记</b>：<c>SocketOption</c> 与 <c>SocketProbalty1..5</c>
/// <b>确实</b>出现在本装载器的字符串表里（伪码 <c>aSocketoption</c> 1214-1248 行、
/// <c>aSocketprobalty</c>/<c>_0.._3</c> 1249-1424 行），并写入 <c>v244/v245</c> ⇒ 本类<b>建模</b>它们。
/// 只有「未出现在装载器字符串表」的字段才不建模。</para>
///
/// <para><b>不建模项（有据）</b>：</para>
/// <list type="bullet">
/// <item><c>&lt;Item Name&gt;</c>：物品节点上装载器不比较 <c>"Name"</c>（只在 <c>BagConfig</c> 上比较），
///   故袋名之外的名字只是注释性文本，不读、不入模型。</item>
/// <item>行尾 <c>sub_1403824A0(a1 + 32080, FileName)</c> 创建的 56 B 附属对象：该函数不在
///   本函数的字符串表里，也无字段断言 ⇒ 不建模（只记「存在该调用」）。
///   <para>★ <b>2026-10-28 订正（原判失效）</b>：<c>sub_1403824A0</c> 不是「56 B 附属对象」，而是
///   <b>Ex 奖励面（<c>BagConfigEx</c> 族）的整套解析器</b>（129,398 字符 / 2551 行 / 5 类节点）：
///   写 <c>a1+32080</c> 起的一个 vector（<b>3704 B/条</b> Config，内含 <b>184 B × 20</b> 的 DropInfo，
///   DropInfo 再挂 60 B 的 ItemEx / 12 B 的 RuudInfo / 28 B 的 CashShop Info 三个 vector）。
///   「56 B」是当时只看调用点、未展开被调函数的推定。现已建模 ⇒ 见 <c>ParseExConfigs</c>
///   与 <see cref="EventBagExConfig"/> 族。</para></item>
/// </list>
///
/// <para><b>降级差异</b>：原版文件缺失/XML 坏 ⇒ <c>__debugbreak()</c>（进程终止）；
/// 本仓返回 null + 一句错误串，由 <see cref="EventItemBagTable.ScanDirectory"/> 记 WARN 并跳过该袋。
/// 单件 <c>Section*512+Type == -2</c> 原版也是致命（<c>"Dont Support Item"</c>）⇒ 本仓记 −1 并继续。</para>
/// </summary>
internal static class EventItemBagXmlLoader
{
    /// <summary>从文件载入；失败 ⇒ null + <paramref name="error"/>（不抛）。</summary>
    public static EventItemBag? Load(string path, out string? error) => Load(path, out error, out _);

    /// <summary>
    /// 从文件载入（<paramref name="repaired"/> = 是否走了「重复 XML 声明」修复支）。
    ///
    /// <para><b>为什么需要修复支（S21 包实测，不是猜）</b>：424 份里有 <b>15 份</b>
    /// （下标 002 / 088..092 / 443..451）在头部注释<b>之后又写了一遍</b>
    /// <c>&lt;?xml version="1.0" encoding="utf-8"?&gt;</c> —— 严格 XML 解析器报
    /// “XML or text declaration not at start of entity”，而原版 GS 启动时这 15 个下标都在
    /// Manager 登记表里（若原版解析失败会走 <c>__debugbreak</c> 直接死）⇒ 原版解析器容忍该形态。
    /// 本仓按「删掉重复声明、保留第一处」重试；仍有 9 份（443..451）卡在
    /// <c>&lt;DropInfo&gt;</c> 的 <c>AccountLevel0..3</c> 重名属性上，再按「同名属性保留首见」重试。
    /// 两步都只作用于解析文本（磁盘字节不动），计数在 <see cref="EventItemBagTable.RepairedBags"/>。</para>
    /// </summary>
    public static EventItemBag? Load(string path, out string? error, out bool repaired)
    {
        repaired = false;
        try
        {
            XDocument document;
            try
            {
                document = XDocument.Load(path, LoadOptions.None);
            }
            catch (XmlException)
            {
                // ★ 原件 S21 包有 15 份不是严格 XML（厂商失误，见上方说明）：
                //   ① 头注释后又写一遍 <?xml?>（002 / 088..092 / 443..451）；
                //   ② <DropInfo> 里 AccountLevel0..3 各写两遍（443..451）。
                //   原版 GS 启动不死 ⇒ 其解析器两处都容忍。本仓按「先删重复声明、再删同名属性
                //   （保留首见）」重试；只作用于解析文本，磁盘字节不动，计数在 RepairedBags。
                string text = File.ReadAllText(path);
                bool changed = TryStripDuplicateDeclarations(text, out string candidate);
                XDocument parsed;
                try
                {
                    parsed = XDocument.Parse(candidate);
                }
                catch (XmlException)
                {
                    if (!TryDedupeAttributes(candidate, out string deduped))
                    {
                        throw;
                    }

                    parsed = XDocument.Parse(deduped);
                    changed = true;
                }

                document = parsed;
                repaired = changed;
            }

            return Parse(document, Path.GetFileName(path), out error);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or XmlException or InvalidOperationException or ArgumentException)
        {
            error = exception.Message;
            repaired = false;
            return null;
        }
    }

    /// <summary>删除第 2 处起的 <c>&lt;?xml …?&gt;</c> 声明；没有重复声明 ⇒ false。</summary>
    private static bool TryStripDuplicateDeclarations(string text, out string sanitized)
    {
        sanitized = text;
        int first = text.IndexOf("<?xml", StringComparison.OrdinalIgnoreCase);
        int second = first < 0
            ? -1
            : text.IndexOf("<?xml", first + 5, StringComparison.OrdinalIgnoreCase);
        if (second < 0)
        {
            return false;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        builder.Append(text, 0, second);
        int at = second;
        while (at >= 0 && at < text.Length)
        {
            int end = text.IndexOf("?>", at, StringComparison.Ordinal);
            if (end < 0)
            {
                builder.Append(text, at, text.Length - at);
                break;
            }

            at = text.IndexOf("<?xml", end + 2, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                builder.Append(text, end + 2, text.Length - end - 2);
                break;
            }

            builder.Append(text, end + 2, at - end - 2);
        }

        sanitized = builder.ToString();
        return true;
    }

    /// <summary>
    /// 删除同一开始标签内<b>重名属性</b>的后续出现（保留首见）。S21 的 9 份
    /// <c>443..451</c> 在 <c>&lt;DropInfo&gt;</c> 上把 <c>AccountLevel0..3</c> 各写了两遍；
    /// 该节点不被本装载器读取（字符串表无 <c>DropInfo</c>/<c>AccountLevel</c>），
    /// 删重只为让整份文档可解析。无重复 ⇒ false。
    /// <para>★ <b>2026-10-28 订正</b>：「该节点不被读取」只对 <b>classic</b> 支
    /// （<c>sub_14037F690</c>）成立；Ex 支 <c>sub_1403824A0</c> <b>确实读</b> <c>DropInfo</c> 与
    /// <c>AccountLevel0..3</c>。原版属性查找是 <c>while</c> 链上第一个 <c>j_strcmp</c> 命中即
    /// <c>break</c> ⇒ <b>取首见</b>，与本修复支同语义（不是「只为可解析」的权宜）。</para>
    /// </summary>
    private static bool TryDedupeAttributes(string text, out string sanitized)
    {
        sanitized = text;
        var output = new System.Text.StringBuilder(text.Length);
        bool changed = false;
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] != '<')
            {
                output.Append(text[i]);
                i++;
                continue;
            }

            if (StartsWith(text, i, "<!--") || StartsWith(text, i, "<![CDATA[") || StartsWith(text, i, "<?"))
            {
                string terminator = StartsWith(text, i, "<!--") ? "-->"
                    : StartsWith(text, i, "<![CDATA[") ? "]]>" : "?>";
                int close = text.IndexOf(terminator, i + 2, StringComparison.Ordinal);
                int copyTo = close < 0 ? text.Length : close + terminator.Length;
                output.Append(text, i, copyTo - i);
                i = copyTo;
                continue;
            }

            int tagEnd = FindTagEnd(text, i);
            if (tagEnd < 0 || StartsWith(text, i, "</") || StartsWith(text, i, "<!"))
            {
                int copyTo = tagEnd < 0 ? text.Length : tagEnd + 1;
                output.Append(text, i, copyTo - i);
                i = copyTo;
                continue;
            }

            string body = text[(i + 1)..tagEnd];
            if (TryDedupeTagBody(body, out string dedupedBody))
            {
                output.Append('<').Append(dedupedBody).Append('>');
                changed = true;
            }
            else
            {
                output.Append('<').Append(body).Append('>');
            }

            i = tagEnd + 1;
        }

        sanitized = output.ToString();
        return changed;
    }

    private static bool StartsWith(string text, int at, string value) =>
        at + value.Length <= text.Length
        && string.Compare(text, at, value, 0, value.Length, StringComparison.Ordinal) == 0;

    private static int FindTagEnd(string text, int at)
    {
        char quote = '\0';
        for (int i = at + 1; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == quote) { quote = '\0'; }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryDedupeTagBody(string body, out string deduped)
    {
        deduped = body;
        int p = 0;
        while (p < body.Length && !char.IsWhiteSpace(body[p])) { p++; }
        string name = body[..p];
        var attributes = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool duplicated = false;
        while (p < body.Length)
        {
            while (p < body.Length && char.IsWhiteSpace(body[p])) { p++; }
            if (p >= body.Length) { break; }

            int start = p;
            while (p < body.Length && !char.IsWhiteSpace(body[p]) && body[p] != '=') { p++; }
            string attributeName = body[start..p];
            if (attributeName.Length == 0)
            {
                return false;
            }

            while (p < body.Length && char.IsWhiteSpace(body[p])) { p++; }
            if (p < body.Length && body[p] == '=')
            {
                p++;
                while (p < body.Length && char.IsWhiteSpace(body[p])) { p++; }
                if (p < body.Length && (body[p] == '"' || body[p] == '\''))
                {
                    char quote = body[p++];
                    int close = body.IndexOf(quote, p);
                    if (close < 0) { return false; }
                    p = close + 1;
                }
                else
                {
                    while (p < body.Length && !char.IsWhiteSpace(body[p])) { p++; }
                }
            }

            if (!seen.Add(attributeName))
            {
                duplicated = true;
                continue;
            }

            attributes.Add(body[start..p]);
        }

        if (!duplicated)
        {
            return false;
        }

        deduped = attributes.Count == 0 ? name : name + " " + string.Join(' ', attributes);
        return true;
    }



    /// <summary>解析已载入的文档；根不是 <c>ItemBag</c> ⇒ null（原版只认该名字）。</summary>
    public static EventItemBag? Parse(XDocument document, string? sourceFile, out string? error)
    {
        error = null;
        XElement? root = document.Root;
        if (root is null || root.Name.LocalName != "ItemBag")
        {
            error = $"根节点不是 ItemBag（实际 {root?.Name.LocalName ?? "<null>"}）";
            return null;
        }

        XElement? config = root.Elements().FirstOrDefault(node => node.Name.LocalName == "BagConfig");
        string name = config?.Attribute("Name")?.Value ?? string.Empty;
        // 原版 strcpy_s(..., 0x20, Source)：32 B 缓冲（≤31 字符 + NUL）。超长在原件里会走
        // strcpy_s 的无效参数处理器 ⇒ 本仓截断，不模拟 abort。
        if (name.Length > 31)
        {
            name = name[..31];
        }

        var items = new List<EventItemBagItem>();
        XElement? bagItems = root.Elements().FirstOrDefault(node => node.Name.LocalName == "BagItems");
        if (bagItems is not null)
        {
            foreach (XElement node in bagItems.Elements().Where(item => item.Name.LocalName == "Item"))
            {
                if (items.Count > 0x1F3)
                {
                    // 原版 if ((unsigned int)n0x1F3 <= 0x1F3) —— 第 501 件起静默丢弃（无日志）。
                    continue;
                }

                items.Add(ParseItem(node));
            }
        }

        var bag = new EventItemBag
        {
            HasExtendedConfiguration = root.Elements().Any(node => node.Name.LocalName == "BagConfigEx"),
            ExConfigs = ParseExConfigs(root, out int truncated),
            ExTruncatedDropInfos = truncated,
            Name = name,
            DropZen = ParseNumber(config?.Attribute("DropZen")?.Value),
            ItemDropRate = ParseNumber(config?.Attribute("ItemDropRate")?.Value),
            ItemDropCount = ParseNumber(config?.Attribute("ItemDropCount")?.Value),
            SetItemDropRate = ParseNumber(config?.Attribute("SetItemDropRate")?.Value),
            ItemDropType = ParseNumber(config?.Attribute("ItemDropType")?.Value),
            Fireworks = ParseNumber(config?.Attribute("Fireworks")?.Value),
            GCStorageType = ParseNumber(config?.Attribute("GCStorageType")?.Value),
            GCRewardType = ParseNumber(config?.Attribute("GCRewardType")?.Value),
            GCExpireDay = ParseNumber(config?.Attribute("GCExpireDay")?.Value),
            Items = items,
            SourceFile = sourceFile,
        };

        return bag;
    }

    private static EventItemBagItem ParseItem(XElement node)
    {
        int section = ParseNumber(node.Attribute("Section")?.Value);
        int type = ParseNumber(node.Attribute("Type")?.Value);

        // n11264 == -2 ⇒ 原版 "[EventItemBag][%s] Dont Support Item" 致命；本仓置 −1。
        int typeIndex = (int)((uint)section << 9) + type;
        if (typeIndex < 0 || typeIndex >= EventItemBagTable.ItemTypeCount)
        {
            typeIndex = -1;
        }

        // SetOptionIndex 的伪码怪形：整件**无任何属性**（i3[7] == null）⇒ −1；
        // 有属性但缺 SetOptionIndex ⇒ 0；有该属性 ⇒ strtol。照抄（S21 数据件件都有属性）。
        int setOptionIndex = node.HasAttributes ? ParseNumber(node.Attribute("SetOptionIndex")?.Value) : -1;

        return new EventItemBagItem(
            section,
            type,
            ParseNumber(node.Attribute("MinLevel")?.Value),
            ParseNumber(node.Attribute("MaxLevel")?.Value),
            ParseNumber(node.Attribute("Durability")?.Value),
            ParseNumber(node.Attribute("Skill")?.Value),
            ParseNumber(node.Attribute("Luck")?.Value),
            ParseNumber(node.Attribute("Option")?.Value),
            ParseNumber(node.Attribute("Excellent")?.Value),
            ParseNumber(node.Attribute("SetOption")?.Value),
            setOptionIndex,
            ParseNumber(node.Attribute("SocketOption")?.Value),
            ParseNumber(node.Attribute("SocketProbalty1")?.Value),
            ParseNumber(node.Attribute("SocketProbalty2")?.Value),
            ParseNumber(node.Attribute("SocketProbalty3")?.Value),
            ParseNumber(node.Attribute("SocketProbalty4")?.Value),
            ParseNumber(node.Attribute("SocketProbalty5")?.Value),
            typeIndex);
    }

    /// <summary>
    /// 解析 <c>&lt;BagConfigEx&gt;</c> 一族 —— 原版 <c>sub_1403824A0</c>
    /// （<c>shard_015.json:0x1403824a0</c>，2551 行），由 <c>sub_14037F690</c> 尾部以
    /// <c>sub_1403824A0(a1 + 32080, FileName)</c> 调入 ⇒ 与 classic 支<b>共用同一份文件</b>，
    /// 同一份 XML 被走两遍。
    ///
    /// <para><b>认的节点/属性（= 该函数字符串表全集，按伪码出现序）</b>：</para>
    /// <code>
    /// ItemBag → BagConfigEx  → Config   : Index DropRate EqualAttributes
    ///         → BagDropInfoEx→ DropInfo : Index Section SectionRate MoneyAmount OptionValue
    ///                                     GCStorageType GCRewardType GCExpireDay
    ///                                     AccountLevel0..3 + 16 个职业名属性
    ///         → BagRuudInfoEx→ RuudInfo : Section RuudMin RuudMax
    ///         → BagCashShopEx→ Info     : Section ItemIndex ItemLevel WcointMin WcointMax
    ///                                     GoblinPointMin GoblinPointMax
    ///         → BagItemsEx   → ItemEx   : Section Index Level Grade Durability Option0..Option6
    ///                                     Attribute ErrtelOptionLevel Duration
    /// </code>
    /// <para><c>ItemEx@Name</c> 装载器<b>不比较</b>（与 classic 的 <c>Item</c> 同）⇒ 不建模。</para>
    ///
    /// <para><b>归组键</b>：Config ↔ DropInfo 用 <b>Index</b>（<c>if ( v399 == v58 )</c>）；
    /// DropInfo ↔ Ruud/CashShop/ItemEx 用 <b>Section</b>（<c>v409 == v173 / v210 / v271</c>）—— 原版
    /// 对每条 DropInfo 都重扫整批 Ruud/CashShop/ItemEx 并只收 Section 相等者，本实现按 Section
    /// 预分组后取同集合（等价，避免 O(n²)）。</para>
    ///
    /// <para><b>属性名比较是大小写敏感的 <c>j_strcmp</c></b>，职业名来自 <c>sub_1404B5130(i)</c>
    /// （i = 0..15）⇒ 与 <see cref="SkillInfoTable.ClassSuffixes"/> 同表。</para>
    /// </summary>
    private static IReadOnlyList<EventBagExConfig> ParseExConfigs(XElement root, out int truncated)
    {
        truncated = 0;
        XElement? configEx = Child(root, "BagConfigEx");
        if (configEx is null)
        {
            return [];
        }

        List<XElement> dropInfos = Children(Child(root, "BagDropInfoEx"), "DropInfo");
        List<XElement> ruudInfos = Children(Child(root, "BagRuudInfoEx"), "RuudInfo");
        List<XElement> cashInfos = Children(Child(root, "BagCashShopEx"), "Info");
        List<XElement> itemInfos = Children(Child(root, "BagItemsEx"), "ItemEx");

        var configs = new List<EventBagExConfig>();
        foreach (XElement node in Children(configEx, "Config"))
        {
            int index = ParseNumber(node.Attribute("Index")?.Value);
            var matched = new List<EventBagExDropInfo>();
            foreach (XElement info in dropInfos)
            {
                if (ParseNumber(info.Attribute("Index")?.Value) != index)
                {
                    continue;
                }

                if (matched.Count == EventItemBagTable.MaxExDropInfoPerConfig)
                {
                    truncated++;
                    continue;
                }

                int section = ParseNumber(info.Attribute("Section")?.Value);
                matched.Add(new EventBagExDropInfo(
                    index,
                    section,
                    ParseNumber(info.Attribute("SectionRate")?.Value),
                    ParseNumber(info.Attribute("MoneyAmount")?.Value),
                    ParseNumber(info.Attribute("OptionValue")?.Value),
                    ParseNumber(info.Attribute("GCStorageType")?.Value),
                    ParseNumber(info.Attribute("GCRewardType")?.Value),
                    ParseNumber(info.Attribute("GCExpireDay")?.Value),
                    ParseFlags(info, AccountLevelNames),
                    ParseFlags(info, SkillInfoTable.ClassSuffixes),
                    [.. ruudInfos.Where(node => Section(node) == section).Select(ParseRuud)],
                    [.. cashInfos.Where(node => Section(node) == section).Select(ParseCashShop)],
                    [.. itemInfos.Where(node => Section(node) == section).Select(ParseItemEx)]));
            }

            configs.Add(new EventBagExConfig(
                index,
                ParseNumber(node.Attribute("DropRate")?.Value),
                ParseNumber(node.Attribute("EqualAttributes")?.Value),
                matched));
        }

        return configs;
    }

    /// <summary><c>AccountLevel0..3</c> 的属性名（下标 = 原版 <c>v17[player[503] + 8]</c> 的偏移序）。</summary>
    private static readonly string[] AccountLevelNames =
        ["AccountLevel0", "AccountLevel1", "AccountLevel2", "AccountLevel3"];

    /// <summary>
    /// 读一组「缺属性 ⇒ <b>1</b>」的门属性（原版 <c>LABEL_173: v89 = 1</c> /
    /// <c>LABEL_179: v94 = 1</c>；属性在位但值串为空 ⇒ 0，同 <c>strtol</c>）。
    /// </summary>
    private static int[] ParseFlags(XElement node, IReadOnlyList<string> names)
    {
        var values = new int[names.Count];
        for (int i = 0; i < names.Count; i++)
        {
            XAttribute? attribute = node.Attribute(names[i]);
            values[i] = attribute is null ? 1 : ParseNumber(attribute.Value);
        }

        return values;
    }

    private static int Section(XElement node) => ParseNumber(node.Attribute("Section")?.Value);

    private static EventBagExRuud ParseRuud(XElement node) => new(
        Section(node),
        ParseNumber(node.Attribute("RuudMin")?.Value),
        ParseNumber(node.Attribute("RuudMax")?.Value));

    private static EventBagExCashShop ParseCashShop(XElement node) => new(
        Section(node),
        ParseNumber(node.Attribute("ItemIndex")?.Value),
        ParseNumber(node.Attribute("ItemLevel")?.Value),
        ParseNumber(node.Attribute("WcointMin")?.Value),
        ParseNumber(node.Attribute("WcointMax")?.Value),
        ParseNumber(node.Attribute("GoblinPointMin")?.Value),
        ParseNumber(node.Attribute("GoblinPointMax")?.Value));

    private static EventBagExItem ParseItemEx(XElement node) => new(
        Section(node),
        ParseNumber(node.Attribute("Index")?.Value),
        ParseNumber(node.Attribute("Level")?.Value),
        ParseNumber(node.Attribute("Grade")?.Value),
        ParseNumber(node.Attribute("Durability")?.Value),
        ParseNumber(node.Attribute("Option0")?.Value),
        ParseNumber(node.Attribute("Option1")?.Value),
        ParseNumber(node.Attribute("Option2")?.Value),
        ParseNumber(node.Attribute("Option3")?.Value),
        ParseNumber(node.Attribute("Option4")?.Value),
        ParseNumber(node.Attribute("Option5")?.Value),
        ParseNumber(node.Attribute("Option6")?.Value),
        ParseNumber(node.Attribute("Attribute")?.Value),
        ParseNumber(node.Attribute("ErrtelOptionLevel")?.Value),
        ParseNumber(node.Attribute("Duration")?.Value));

    /// <summary>首个同名子节点（原版 <c>while</c> 链在第一个 <c>j_strcmp</c> 命中处 <c>break</c>）。</summary>
    private static XElement? Child(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(node => node.Name.LocalName == name);

    /// <summary>全部同名子节点，文档序（原版 <c>do…while ( node = node-&gt;next )</c>）。</summary>
    private static List<XElement> Children(XElement? parent, string name) =>
        parent is null ? [] : [.. parent.Elements().Where(node => node.Name.LocalName == name)];

    /// <summary>
    /// 原版逐属性都是 <c>strtol(值, nullptr, base)</c>，base 由「跳过空白 + 可选符号 + 其后的
    /// <c>0x</c>/<c>0X</c> 前缀」决定（伪码 <c>byte_14069EBF0[m] &amp; 8</c> 是 <c>isspace</c> 表，
    /// <c>*v27 == '0' &amp;&amp; (v27[1]-'X') &amp; 0xDF == 0</c> ⇒ 16 进制）。
    /// 缺属性/空串 ⇒ 0（<c>strtol</c> 返回 0 同形）。
    /// </summary>
    internal static int ParseNumber(string? token)    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return 0;
        }

        string text = token.Trim();
        int sign = 1;
        if (text.StartsWith('-'))
        {
            sign = -1;
            text = text[1..];
        }
        else if (text.StartsWith('+'))
        {
            text = text[1..];
        }

        bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (hex)
        {
            text = text[2..];
            return int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value)
                ? sign * value
                : 0;
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dec)
            ? sign * dec
            : 0;
    }
}
