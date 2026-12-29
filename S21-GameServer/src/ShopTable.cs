using System.Globalization;
using System.Text.RegularExpressions;

namespace MuServer.GameServer;

/// <summary>
/// NPC 商店数据面 —— 复刻原版 <c>ShopManager.txt</c>（<c>sub_14045CCF0</c>）+
/// <c>Shop\NNN - *.xml</c>（枚举 <c>sub_14045D0C0</c> / 解析 <c>sub_140459FA0</c>）。
///
/// <para><b>ShopManager.txt</b>：列 <c>Index MonsterClass Map X Y</c>，<c>*</c> = 通配(−1)；
/// 文件末行 <c>end</c> 终止；树按键升序，NPC 开店时取<b>中序首个命中</b>（原生 <c>sub_1403C3150</c>）。</para>
///
/// <para><b>Shop XML</b>：<c>&lt;Shop&gt;&lt;TabInfo Index="N"&gt;&lt;Item Section Type Level Durability
/// Skill Luck Option Excellent SetOption HarmonyOption OptionEx SocketOption0..4 SocketOptionBonus
/// SocketOptionEx0..2 HarmonyOptionEx0..2 Duration Name/&gt;</c>。扁平物品码 = <c>Type + (Section &lt;&lt; 9)</c>；
/// <c>&gt;= 11264</c> 视为无效丢弃（原生 <c>n11264 &gt;= 11264 ⇒ -1</c>）。
/// 只有 ShopManager 已登记的 Index 才会装载对应 XML（未登记文件跳过）。</para>
///
/// <para>证据：<c>docs/evidence/gs-shop-2026-10-29/manifest.txt</c> §2（含伪码行号）。</para>
/// </summary>
internal sealed class ShopTable
{
    /// <summary>物品主码上限（与 <see cref="ItemTable.Capacity"/> 同域）。</summary>
    public const int ItemCapacity = 11264;

    /// <summary>每个 tab 的槽位上限（原生 120 位）。</summary>
    public const int SlotsPerTab = 120;

    /// <summary>ShopManager 一行：<c>Index / MonsterClass / Map / X / Y</c>（-1 = 通配）。</summary>
    internal readonly record struct ManagerRow(int Index, int MonsterClass, int Map, int X, int Y)
    {
        public bool Matches(int monsterClass, int map, int x, int y)
            => (MonsterClass == -1 || MonsterClass == monsterClass)
                && (Map == -1 || Map == map)
                && (X == -1 || X == x)
                && (Y == -1 || Y == y);
    }

    /// <summary>一条商品（Shop XML 的 <c>&lt;Item&gt;</c> 属性全集 + 扁平物品码）。</summary>
    internal readonly record struct ShopItem(
        int Index,
        int Section,
        int Type,
        int Level,
        int Durability,
        int Skill,
        int Luck,
        int Option,
        int Excellent,
        int SetOption,
        int HarmonyOption,
        int OptionEx,
        int[] SocketOptions,
        int SocketOptionBonus,
        int[] SocketExOptions,
        int[] HarmonyExOptions,
        int Duration,
        string Name);

    /// <summary>一个 tab 的 120 槽（文件顺序填充，未用 = null）。</summary>
    internal sealed class ShopTab(int index)
    {
        public int Index { get; } = index;
        public ShopItem?[] Slots { get; } = new ShopItem?[SlotsPerTab];
        public int Count { get; set; }
    }

    internal sealed class Shop(int index)
    {
        public int Index { get; } = index;
        public SortedDictionary<int, ShopTab> Tabs { get; } = new();
        public int ItemCount { get; set; }
    }

    internal sealed record LoadReport(
        int ManagerRows,
        int ShopsLoaded,
        int UnregisteredFiles,
        int Tabs,
        int Items,
        int InvalidItems,
        string? Error);

    /// <summary>运行期已装好的商店表（原版 <c>CShopManager</c> 静态模型的镜像）。</summary>
    public static ShopTable? Current { get; private set; }

    public static void Install(ShopTable? table) => Current = table;

    public static bool TryGetCurrent(int shopIndex, out Shop shop)
    {
        shop = null!;
        return Current is not null && Current.TryGetShop(shopIndex, out shop);
    }

    private readonly List<ManagerRow> _rows;
    private readonly Dictionary<int, Shop> _shops;

    private ShopTable(List<ManagerRow> rows, Dictionary<int, Shop> shops)
    {
        _rows = rows;
        _shops = shops;
    }

    public int ManagerRowCount => _rows.Count;
    public int ShopCount => _shops.Count;
    public IReadOnlyList<ManagerRow> ManagerRows => _rows;

    public bool TryGetShop(int shopIndex, out Shop shop) => _shops.TryGetValue(shopIndex, out shop!);

    /// <summary>
    /// NPC → 商店索引：按 Index 升序取**首个**四列全命中者（−1 通配）。
    /// 原生在刷怪时写 <c>NPC+804</c>（<c>sub_1403C3150:87..147</c>）；本仓按需现算，语义等价。
    /// </summary>
    public int ResolveShopIndex(int monsterClass, int map, int x, int y)
    {
        foreach (ManagerRow row in _rows)
        {
            if (row.Matches(monsterClass, map, x, y))
            {
                return row.Index;
            }
        }

        return -1;
    }

    /// <summary>装载 <c>ShopManager.txt</c> + <c>shopDirectory</c> 下已登记的 XML。</summary>
    public static ShopTable Load(string managerPath, string shopDirectory, ServerLog? log, out LoadReport report)
    {
        var rows = new List<ManagerRow>();
        var shops = new Dictionary<int, Shop>();
        int unregistered = 0, tabs = 0, items = 0, invalid = 0;
        string? error = null;

        if (string.IsNullOrEmpty(managerPath) || !File.Exists(managerPath))
        {
            error = $"ShopManager 文件缺失：{managerPath}";
            log?.Warn($"[Shop] {error}");
        }
        else
        {
            foreach (string raw in File.ReadLines(managerPath))
            {
                string line = raw.Trim();
                int comment = line.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0)
                {
                    line = line[..comment].Trim();
                }

                if (line.Length == 0)
                {
                    continue;
                }

                if (line.Equals("end", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                string[] columns = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (columns.Length < 5)
                {
                    log?.Warn($"[Shop] ShopManager 行格式不符（列数 {columns.Length}）：{raw}");
                    continue;
                }

                int?[] values = new int?[5];
                bool ok = true;
                for (int i = 0; i < 5; i++)
                {
                    if (columns[i] == "*")
                    {
                        values[i] = -1;
                    }
                    else if (int.TryParse(columns[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                    {
                        values[i] = value;
                    }
                    else
                    {
                        ok = false;
                        break;
                    }
                }

                if (!ok)
                {
                    log?.Warn($"[Shop] ShopManager 行存在非整数列：{raw}");
                    continue;
                }

                rows.Add(new ManagerRow(values[0]!.Value, values[1]!.Value, values[2]!.Value,
                    values[3]!.Value, values[4]!.Value));
            }

            rows.Sort((a, b) => a.Index.CompareTo(b.Index));
        }

        if (!string.IsNullOrEmpty(shopDirectory) && Directory.Exists(shopDirectory))
        {
            var registered = rows.Select(r => r.Index).ToHashSet();
            string[] files = Directory.GetFiles(shopDirectory, "*.xml");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                int dash = name.IndexOf(" - ", StringComparison.Ordinal);
                if (dash <= 0 || !int.TryParse(name[..dash], NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int shopIndex))
                {
                    log?.Warn($"[Shop] 文件名不是「NNN - 名称.xml」：{name}");
                    continue;
                }

                if (!registered.Contains(shopIndex))
                {
                    unregistered++;
                    continue;
                }

                try
                {
                    // ★ 原版 MemScript 是**宽松**解析：29 个部署件里有 12 个含 `<!-- ---...--- -->`
                    //   这类非法 XML 注释（`--` 不能出现在注释内）⇒ 严格 XML 解析会整件丢弃。
                    //   这里先剥注释，再按 TabInfo/Item 标签做属性级解析（等价于 MemScript 的逐行读）。
                    string text = StripComments(File.ReadAllText(file));
                    Shop? shop = null;
                    ShopTab? tab = null;
                    foreach (Match match in TagPattern.Matches(text))
                    {
                        if (match.Groups["tab"].Success)
                        {
                            shop ??= new Shop(shopIndex);
                            int tabIndex = int.TryParse(match.Groups["idx"].Value, NumberStyles.Integer,
                                CultureInfo.InvariantCulture, out int parsed) ? parsed : 1;
                            if (!shop.Tabs.TryGetValue(tabIndex, out tab))
                            {
                                tab = new ShopTab(tabIndex);
                                shop.Tabs[tabIndex] = tab;
                            }
                        }
                        else if (match.Groups["item"].Success && shop is not null && tab is not null)
                        {
                            Dictionary<string, string> attributes = ParseAttributes(match.Groups["attrs"].Value);
                            int section = AttrInt(attributes, "Section", 0);
                            int type = AttrInt(attributes, "Type", 0);
                            int flat = type + (section << 9);
                            if (flat < 0 || flat >= ItemCapacity)
                            {
                                invalid++;
                                log?.Warn($"[Shop][{name}] Dont Support Item [Section:{section}][Type:{type}]");
                                continue;
                            }

                            if (tab.Count >= SlotsPerTab)
                            {
                                invalid++;
                                continue;
                            }

                            tab.Slots[tab.Count] = new ShopItem(
                                flat, section, type,
                                AttrInt(attributes, "Level", 0),
                                AttrInt(attributes, "Durability", 0),
                                AttrInt(attributes, "Skill", 0),
                                AttrInt(attributes, "Luck", 0),
                                AttrInt(attributes, "Option", 0),
                                AttrInt(attributes, "Excellent", 0),
                                AttrInt(attributes, "SetOption", 0),
                                AttrInt(attributes, "HarmonyOption", 0),
                                AttrInt(attributes, "OptionEx", 0),
                                [
                                    AttrInt(attributes, "SocketOption0", -1),
                                    AttrInt(attributes, "SocketOption1", -1),
                                    AttrInt(attributes, "SocketOption2", -1),
                                    AttrInt(attributes, "SocketOption3", -1),
                                    AttrInt(attributes, "SocketOption4", -1),
                                ],
                                AttrInt(attributes, "SocketOptionBonus", -1),
                                [
                                    AttrInt(attributes, "SocketOptionEx0", -1),
                                    AttrInt(attributes, "SocketOptionEx1", -1),
                                    AttrInt(attributes, "SocketOptionEx2", -1),
                                ],
                                [
                                    AttrInt(attributes, "HarmonyOptionEx0", -1),
                                    AttrInt(attributes, "HarmonyOptionEx1", -1),
                                    AttrInt(attributes, "HarmonyOptionEx2", -1),
                                ],
                                AttrInt(attributes, "Duration", 0),
                                attributes.GetValueOrDefault("Name", string.Empty));
                            tab.Count++;
                            shop.ItemCount++;
                            items++;
                        }
                    }

                    if (shop is not null)
                    {
                        foreach (ShopTab loadedTab in shop.Tabs.Values)
                        {
                            if (loadedTab.Count > 0)
                            {
                                tabs++;
                            }
                        }

                        shops[shopIndex] = shop;
                    }
                }
                catch (Exception exception) when (exception is IOException or System.Xml.XmlException
                    or UnauthorizedAccessException)
                {
                    log?.Warn($"[Shop] {name}: 解析失败 {exception.Message}");
                }
            }
        }

        report = new LoadReport(rows.Count, shops.Count, unregistered, tabs, items, invalid, error);
        log?.Info(
            $"[Shop] 装载完成：ShopManager {rows.Count} 行 / 店 {shops.Count} 个 / tab {tabs} 个 / 商品 {items} 件" +
            $"（未登记文件跳过 {unregistered} · 无效项 {invalid}）");
        return new ShopTable(rows, shops);
    }

    private static readonly Regex CommentPattern = new(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex TagPattern = new(
        @"(?<tab><TabInfo\s+Index=""(?<idx>[^""]*)""\s*>)|(?<item><Item\s+(?<attrs>[^>]*)>)",
        RegexOptions.Compiled);
    private static readonly Regex AttributePattern = new(@"(\w+)\s*=\s*""([^""]*)""", RegexOptions.Compiled);

    private static string StripComments(string text)
    {
        string previous;
        int guard = 0;
        do
        {
            previous = text;
            text = CommentPattern.Replace(text, string.Empty);
        }
        while (text != previous && ++guard < 8);
        return text;
    }

    private static Dictionary<string, string> ParseAttributes(string source)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in AttributePattern.Matches(source))
        {
            attributes[match.Groups[1].Value] = match.Groups[2].Value;
        }

        return attributes;
    }

    private static int AttrInt(Dictionary<string, string> attributes, string name, int fallback)
        => attributes.TryGetValue(name, out string? raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
}
