namespace MuServer.GameServer;

/// <summary>
/// ★ <c>[ItemValue][Load]</c>（原版 <c>sub_1403A1780</c>）—— <b>每项价值覆盖表</b>的重写版
/// （2026-09-28 第一百二十五轮，0x34 修理实装刀）。
///
/// <para><b>一手证据链</b>：</para>
/// <list type="bullet">
/// <item><b>装载器</b> <c>sub_1403A1780</c>（63 行，串自报 <c>"[ItemValue][Load]: error item index
/// overflow :%d"</c> + <c>"end"</c> 块终结）：MemScript 逐行读 4 个数（→f32→int），越界门
/// <c>index &gt; 0x2BFF</c>；装载前先把 <c>qword_14321BBE0</c>（= <c>off_14321BBE0</c>，
/// 每 ItemIndex 3 指针的挂链头）的 <c>[3i+1]/[3i+2]</c> 对齐。与读侧 <c>sub_14037D100</c> 的
/// <c>qword_14321BBE8[3*n]</c>（§八.2）同族 —— 原版把覆盖值挂在链上，遍历求和/覆盖。</item>
/// <item><b>文件</b> = Path.dat <c>[PathInfo] ItemValue=Item\ItemValue.txt</c>（第 124 轮键面一手）；
/// 权威包实测 285 行，列头 <c>//Index  Level  Grade  Value  Comment</c>，如
/// <c>2055 0..3 → 100/1400/2200/3000</c>（Bolt）、<c>6159 * * 810000</c>（Jewel of Chaos）。
/// <c>*</c> = 通配（该维不过滤）；行内 <c>//</c> 起为注释。</item>
/// <item><b>语义</b>（结合 <c>sub_14037D100</c> 的消费序，2026-10-30 第五刀逐字订正）：先取 Item.xml 的
/// <c>Value</c> 列（表项 +352）做底价（无命中行时的回退）；ItemValue.txt 的命中行覆盖 ——
/// 节点 = <c>{Index, Level, Grade, Value}</c>，<b>沿文件序首个命中即返回</b>；
/// Level 匹配槽 <c>+8</c>、Grade 匹配槽 <c>+203</c>（<c>-1</c> = 通配）；
/// 命中后若表项 <c>ItemOverlap</c> 非 0 且主码 ∉ {2055, 2063} ⇒ <c>Value × 槽 +36</c>。
/// 旧版「取最后命中行 + 忽略 Grade + 不乘 +36」三处均已按一手伪码订正。</item>
/// </list>
///
/// <para><b>降级口径</b>：文件缺失/解析失败 ⇒ 空表（合成退回 XML <c>Value</c> 底价），
/// 与 CustomJewelTable/ItemTable 同款「原版致命、重写版安全降级」登记偏差。</para>
/// </summary>
internal sealed class ItemValueTable
{
    private sealed class Row
    {
        public int Index = -1;      // -1 = 通配
        public int Level = -1;      // -1 = 通配
        public int Grade = -1;      // -1 = 通配（原版节点第 3 个 dword，匹配槽 +203）
        public int Value;
    }

    /// <summary>按 ItemIndex 挂行（保文件序 —— 「最后命中生效」的裁定基础）。</summary>
    private readonly Dictionary<int, List<Row>> _byIndex = new();

    public int RowCount { get; private set; }

    public static ItemValueTable Empty { get; } = new();

    /// <summary>最近一次装载的表 —— 供槽取派生链（无宿主引用）查基准价。</summary>
    internal static ItemValueTable Current { get; private set; } = Empty;
    internal static void Install(ItemValueTable? table) => Current = table ?? Empty;

    /// <summary>表是否已装载（槽价预写只在装载后生效，缺件保持「不伪造」）。</summary>
    internal bool IsLoaded { get; private set; }

    /// <summary>原生 <c>0xB2D05E00</c> = 3,000,000,000（基准价上限）。</summary>
    internal const long PriceCeiling = 3_000_000_000L;

    /// <summary>原生 <c>dword_14083F908</c> = 3.0f（<c>+132</c> = 基准价 ÷ 3）。</summary>
    internal const float ThirdPriceDivisor = 3.0f;

    /// <summary>
    /// 合成 ItemIndex 的基准价 —— 逐字复刻 <c>sub_14037D100</c> L153-197 的挂链扫描：
    /// 节点 = 4 dword <c>{Index, Level, Grade, Value}</c>，<b>首个命中即返回</b>；
    /// Level 匹配槽 <c>+8</c>（i16）、Grade 匹配槽 <c>+203</c>（u8），<c>-1</c> = 通配；
    /// 命中后若表项 <c>ItemOverlap(+128) != 0</c> 且主码 <b>∉ {2055, 2063}</b> ⇒
    /// <c>Value × (float)(槽 +36)</c>（堆叠物品的 +36 就是数量）。
    /// </summary>
    /// <param name="itemIndex">物品主码。</param>
    /// <param name="level">槽 +8 等级。</param>
    /// <param name="grade">槽 +203（原版 Excellent 列）。</param>
    /// <param name="durability">槽 +36（f32；堆叠物品即数量）。</param>
    /// <param name="itemOverlap">Item.xml <c>ItemOverlap</c>（表项 +512）&gt; 0。</param>
    /// <param name="xmlValue">Item.xml <c>Value</c> 列底价（无命中行时的回退，降级口径见类注释）。</param>
    public int ResolvePrice(int itemIndex, int level, int grade, float durability, bool itemOverlap, int xmlValue)
        => (int)RoundPrice(ResolveRawPrice(itemIndex, level, grade, durability, itemOverlap, xmlValue));

    /// <summary>取整前的基准价（原生 <c>sub_14037D100</c> 的 <c>v5</c>/<c>v23</c>）。</summary>
    internal long ResolveRawPrice(int itemIndex, int level, int grade, float durability, bool itemOverlap, int xmlValue)
    {
        int price = xmlValue;
        if (!_byIndex.TryGetValue(itemIndex, out List<Row>? rows))
        {
            return FallbackPrice(itemIndex, price, MuunInfoTable.Current.IsListed((ushort)itemIndex));
        }

        foreach (Row row in rows)
        {
            if (row.Level != -1 && row.Level != level)
            {
                continue;
            }

            if (row.Grade != -1 && row.Grade != grade)
            {
                continue;
            }

            // 2055/2063 豁免 —— 原生 `((*i_1 - 2055) & 0xFFFFFFF7) != 0` 才乘。
            return itemOverlap && ((itemIndex - 2055) & unchecked((int)0xFFFFFFF7)) != 0
                ? (long)(row.Value * durability)
                : row.Value;
        }

        return FallbackPrice(itemIndex, price, MuunInfoTable.Current.IsListed((ushort)itemIndex));
    }

    /// <summary>
    /// 槽价预写（原生 <c>sub_14037D100</c>，<c>Sub14037A450</c> Convert 链的一环）：
    /// <c>+136</c> = 基准价（clamp 3e9 → 10/100 两档取整）；<c>+132</c> = <b>取整前</b>基准价 ÷ 3.0f
    /// 后同样两档取整（伪码 <c>v5 / dword_14083F908</c> 用的是未取整的 <c>v5</c>）。
    /// 表未装载 / 主码未登记 ⇒ 不写（保持清空态的 0，不伪造）。
    /// </summary>
    internal void ApplySlotPrice(ItemSlot slot, ItemTable table)
    {
        if (slot.ItemIndex > ItemTable.ItemIndexMax || table.Find(slot.ItemIndex) is not { } entry)
        {
            return;
        }

        long raw = ResolveRawPrice(slot.ItemIndex, slot.Level, slot.GetByte(203), slot.Durability,
            entry.ItemOverlap > 0, entry.Value);
        if (raw < 0) { raw = 0; }
        if (raw > PriceCeiling) { raw = PriceCeiling; }

        slot.SetSingle(136, RoundPrice(raw));
        slot.SetSingle(132, RoundPrice((long)(raw / ThirdPriceDivisor)));
    }

    /// <summary>原生 <c>dword_14083FA0C</c> = 1,500,000（PE 直读）：无 ItemValue 命中且 MuunInfo 已列时的回退价。</summary>
    public const int MuunPriceFallback = 1_500_000;

    /// <summary>Muun 回退命中次数（诊断/台架）。</summary>
    internal static int MuunFallbackHits;

    /// <summary>
    /// 无 ItemValue 命中时的回退（<c>sub_14037D100</c> L209-216）：原生先看 group-25 公式（本仓
    /// 未建模 `v6[97]` 列 ⇒ 跳过），再看 MuunInfo 登记表 —— 已列 ⇒ <see cref="MuunPriceFallback"/>；
    /// 两者都不命中才回退 XML <c>Value</c>（本仓降级口径，原版走另一条等级价公式）。
    /// </summary>
    internal static int FallbackPrice(int itemIndex, int xmlValue, bool muunListed)
    {
        if (muunListed)
        {
            MuunFallbackHits++;
            return MuunPriceFallback;
        }

        return xmlValue;
    }

    /// <summary>
    /// 原生 <c>+136</c> 的两档取整（<c>sub_14037D100</c> L168-175）：<c>≥100</c> 向下取到 10、
    /// <c>≥1000</c> 再向下取到 100。常量由部署 PE 直读：<c>dword_14083F9BC=100.0</c>、
    /// <c>dword_14083F95C=10.0</c>、<c>dword_14083F9F4=1000.0</c>。
    /// <para>原生走 float 乘除；本仓价表与 XML Value 都在 int 安全域（&lt; 16,777,216），
    /// int 除与 float 结果逐值相同 ⇒ 用 int 保证可复算。</para>
    /// </summary>
    private static long RoundPrice(long value)
    {
        if (value >= 100)
        {
            value = 10 * (value / 10);
        }

        if (value >= 1000)
        {
            value = 100 * (value / 100);
        }

        return value;
    }

    public static ItemValueTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[ItemValue] 价值覆盖表缺失（{path}）⇒ 合成退回 Item.xml Value 底价（0x34 计价偏保守）");
            return new ItemValueTable();
        }

        try
        {
            ItemValueTable table = Parse(File.ReadAllLines(path));
            log?.Info($"[ItemValue] 已加载 {path}：{table.RowCount} 行");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[ItemValue] 解析失败（{path}）：{exception.Message} ⇒ 空表");
            return new ItemValueTable();
        }
    }

    /// <summary>
    /// 解析 <c>ItemValue.txt</c>：<c>Index Level Grade Value //comment</c> 行格式；
    /// <c>*</c> = 通配；<c>//</c> 与 <c>;</c> 后注释剥离；<c>end</c> 终结（原版 MemScript 块语义）；
    /// 越界行按原版 <c>[ItemValue][Load]: error item index overflow</c> 计数跳过。
    /// </summary>
    public static ItemValueTable Parse(string[] lines)
    {
        var table = new ItemValueTable();
        foreach (string rawLine in lines)
        {
            string line = rawLine;
            int comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
            {
                line = line[..comment];
            }

            comment = line.IndexOf(';', StringComparison.Ordinal);
            if (comment >= 0)
            {
                line = line[..comment];
            }

            string[] tokens = line.Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 1 && tokens[0] == "end")
            {
                break;
            }

            if (tokens.Length < 2)
            {
                continue;
            }

            var row = new Row();
            if (tokens[0] != "*")
            {
                if (!int.TryParse(tokens[0], out int idx))
                {
                    continue;
                }

                if (idx < 0 || idx > ItemTable.ItemIndexMax)
                {
                    continue;   // 原版 overflow 日志跳过
                }

                row.Index = idx;
            }

            // Level 维 = tokens[1]；Grade 维 = tokens[2]（原版节点第 3 个 dword ⇒ 匹配槽 +203）。
            // ⚠ 三列行（idx level value）没有 Grade 维 ⇒ 保持通配，别把 value 当 Grade 读。
            if (tokens.Length >= 2 && tokens[1] != "*"
                && int.TryParse(tokens[1], out int lvl))
            {
                row.Level = lvl;
            }

            if (tokens.Length >= 4 && tokens[2] != "*"
                && int.TryParse(tokens[2], out int grade))
            {
                row.Grade = grade;
            }

            // ★ 2026-10-31 修 D3：列序固定 `Index Level Grade Value`，取**第 4 列**；
            //   旧实现取 tokens[^1]，行尾带非注释文本时整行被丢。三列旧式行（idx level value）
            //   仍按第 3 列兜底。
            string? valueToken = tokens.Length >= 4 ? tokens[3] : tokens.Length == 3 ? tokens[2] : null;
            if (valueToken is null || valueToken == "*" || !int.TryParse(valueToken, out int value))
            {
                continue;
            }

            row.Value = value;
            if (row.Index >= 0)
            {
                if (!table._byIndex.TryGetValue(row.Index, out List<Row>? list))
                {
                    list = new List<Row>();
                    table._byIndex[row.Index] = list;
                }

                list.Add(row);
            }

            table.RowCount++;
        }

        table.IsLoaded = true;
        return table;
    }
}
