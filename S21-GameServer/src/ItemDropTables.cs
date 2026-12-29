using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// <c>Data/Item/ItemOptionRate.txt</c> —— 原版 <c>sub_14039EF40</c> 装载的七节加权表。
///
/// <para><b>取证</b>：路径键 <c>[PathInfo] ItemOptionRate</c>（S21 <c>GameServerInfo - Path.dat</c>
/// 实测 <c>Item\ItemOptionRate.txt</c>）；装载器由 <c>sub_14043D8F0</c> 以
/// <c>a1+32268</c> 的路径槽调入。每节是一棵以 Index 为键的 <c>std::map</c>
/// （节根 <c>qword_1494C5B48/58/68/…</c>），消费方 <c>sub_14039FAA0</c>（Level，16 列）、
/// <c>sub_14039FC10</c>（Skill，2 列）、<c>sub_14039FDC0</c>（Luck，2 列）、
/// <c>sub_14039FF70</c>（JoL，8 列）、<c>sub_1403A0220</c>（Exc，7 列）、
/// <c>sub_1403A04A0</c>（Set，3 列）、<c>sub_1403A0660</c>（Socket，6 列）把
/// <c>RateN &gt; 0</c> 的 <c>(值=N, 权重=RateN)</c> 灌进 <c>CRandomManager</c> 再抽一个。</para>
///
/// <para>行键（文件注释原文）：<c>0</c>=Common · <c>1</c>=Exc · <c>2</c>=Set ·
/// <c>3</c>=ChaosItemMix · <c>9</c>=MossMerchant · <c>10</c>=Lucky · <c>11..53</c>=EventItemBag。
/// S20.2-3 与 S21.1-2 的该文件逐字节相同（本机 <c>diff</c> 实测，均 205 行）。</para>
/// </summary>
internal sealed class ItemOptionRateTable
{
    internal const int SectionLevel = 0;
    internal const int SectionSkill = 1;
    internal const int SectionLuck = 2;
    internal const int SectionJewelOfLife = 3;
    internal const int SectionExcellent = 4;
    internal const int SectionSet = 5;
    internal const int SectionSocket = 6;
    internal const int SectionCount = 7;

    /// <summary>怪物普通掉落的 Common 支（原版 <c>sub_1403C1540</c> 传的 <c>v115</c> 是卓越旗，
    /// 普通取0、卓越取1；地图独立套装生成器取2）。</summary>
    internal const int RowCommon = 0;

    private readonly Dictionary<int, int[]>[] _sections =
        [new(), new(), new(), new(), new(), new(), new()];

    /// <summary>缺件降级值：查不到任何行 ⇒ <see cref="Roll"/> 恒回 0（与原版出参预置 0 同形）。</summary>
    internal static ItemOptionRateTable Empty { get; } = new();

    /// <summary>已装载的行数（各节合计），供装载日志与规模账使用。</summary>
    internal int RowCount => _sections.Sum(section => section.Count);

    internal int SectionRowCount(int section) =>
        (uint)section < SectionCount ? _sections[section].Count : 0;

    /// <summary>该行该节的权重和；缺行 ⇒ 0。</summary>
    internal int Total(int section, int row)
    {
        if ((uint)section >= SectionCount || !_sections[section].TryGetValue(row, out int[]? rates)) { return 0; }
        int total = 0;
        foreach (int rate in rates) { if (rate > 0) { total += rate; } }
        return total;
    }

    /// <summary>
    /// 加权抽取，返回列号（即选项值）。<paramref name="roll"/> 取任意非负整数（调用方给
    /// <c>Random.Shared.Next()</c>），内部按 <c>roll % 权重和</c> 走累计权重。
    /// 缺行 / 权重全零 ⇒ 0：原版 <c>sub_14039FAA0</c> 查不到键时 <c>return 0</c> 且
    /// <b>不写出参</b>，而调用方已把出参预置为 0。
    /// </summary>
    internal int Roll(int section, int row, int roll)
    {
        int total = Total(section, row);
        if (total <= 0 || !_sections[section].TryGetValue(row, out int[]? rates)) { return 0; }
        int remaining = ((roll % total) + total) % total;
        for (int column = 0; column < rates.Length; column++)
        {
            if (rates[column] <= 0) { continue; }
            remaining -= rates[column];
            if (remaining < 0) { return column; }
        }
        return 0;
    }

    /// <summary>Production CRandomManager mapping; missing rows consume no random draw.</summary>
    internal int Roll(int section, int row, IBagRandom random)
    {
        int total = Total(section, row);
        return total <= 0 ? 0 : Roll(section, row, NativeWeightedRandom.Next(total, random));
    }

    /// <summary>
    /// 该行该节是否<b>真能抽</b>（行存在且权重和 &gt; 0）—— Ex 袋支必须先问这个再决定要不要
    /// 消耗随机数：七个消费方（<c>sub_14039FAA0/FC10/FDC0/FF70</c>、<c>sub_1403A0220/A04A0/A0660</c>）
    /// 都是「<c>std::map::lower_bound</c> 未命中 ⇒ <c>return 0</c> 且<b>不写出参、不掷骰</b>」，
    /// 权重全零时 <c>sub_1400294C0</c> 也因 <c>total == 0</c> 直接返回 0。
    /// <para>调用方据此保留预置值（Level 预置 = <c>ItemEx@Level</c>，socket 预置 = 0xFF），
    /// 并让随机数流与原版<b>消耗次数</b>一致（取值口径仍是 <c>roll % total</c>，见 <see cref="Roll"/>）。</para>
    /// </summary>
    internal bool HasRow(int section, int row) =>
        (uint)section < SectionCount && Total(section, row) > 0;

    internal static ItemOptionRateTable Load(string path, ServerLog? log)
    {
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException
            or InvalidDataException)
        {
            log?.Warn($"[ItemOptionRate] unavailable: {e.Message}; option rolls degrade to 0");
            return Empty;
        }
    }

    /// <summary>
    /// 文件格式：若干节，每节 = 一行裸节号 → 一行 <c>//Index Rate0 … RateN Comment</c> 表头（注释）→
    /// 若干数据行 → <c>end</c>。表头是 <c>//</c> 注释、剥掉即空 ⇒ 列宽以<b>本节第一条数据行</b>为准，
    /// 同节后续行必须等宽（文件里唯一的完整性判据）。
    /// </summary>
    internal static ItemOptionRateTable Parse(string content)
    {
        var table = new ItemOptionRateTable();
        int section = -1;
        int columns = 0;
        foreach (string source in content.Split('\n'))
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 1)
            {
                if (tokens[0].Equals("end", StringComparison.OrdinalIgnoreCase)) { section = -1; continue; }
                section = int.Parse(tokens[0], CultureInfo.InvariantCulture);
                if ((uint)section >= SectionCount)
                { throw new InvalidDataException($"ItemOptionRate section {section} out of range"); }
                columns = 0;
                continue;
            }
            if (section < 0) { throw new InvalidDataException("ItemOptionRate row outside a section"); }
            if (columns == 0) { columns = tokens.Length - 1; }
            else if (tokens.Length - 1 != columns)
            { throw new InvalidDataException($"ItemOptionRate section {section} row width {tokens.Length - 1} != {columns}"); }
            int row = int.Parse(tokens[0], CultureInfo.InvariantCulture);
            var rates = new int[columns];
            for (int i = 0; i < columns; i++)
            { rates[i] = int.Parse(tokens[i + 1], CultureInfo.InvariantCulture); }
            table._sections[section][row] = rates;
        }
        return table;
    }
}

/// <summary>
/// 怪物等级 → 可掉落物品码的候选池。
///
/// <para><b>取证</b>：<c>sub_1403D6050</c> 先把 600 级 × 100 槽全填 -1、计数清 0；
/// <c>sub_1403D8AC0</c> 遍历 11264 项物品表（544B/项），对
/// <c>+40 Drop != 0</c>（装载器 <c>sub_14038AB20</c> 的 <c>v49[10] = Item.xml@Drop</c>）
/// 且 <c>+300 Level >= 0</c>（同装载器 <c>v49[75] = Item.xml@Level</c>）的项，
/// 把 ItemIndex 追加进 <c>[Level-2, Level+4]</c> <b>七个</b>等级桶
/// （桶基址 <c>0x1442FEE70/…FF004/…FF198/…FF32C/…FF4C0/…FF654/…FF7E8</c> 相隔 404B = 一行，
/// 即同一张表的 -2..+4 行；桶下标越界即跳过，每桶满 100 即停）。</para>
///
/// <para>消费方 <c>sub_1403C1540</c>：先按当前支过滤桶内条目，再
/// <c>candidates[rand() % min(count,99)]</c>。<b>Common 支的过滤门</b>只有
/// <c>dword_144561B18[2*idx] &gt; 0x2BFF</c>（= 该码<b>未</b>登记 ⇒ 收），
/// 即剔除 <see cref="ItemOptionMaskExemptions"/> 的 231 个登记码；
/// 卓越支另排除380登记项且限小于6144；socket地图保留全部已登记候选。</para>
/// </summary>
internal sealed class ItemDropPool
{
    /// <summary>原版等级桶数（<c>(unsigned)(level ± k) &lt;= 0x257</c>）。</summary>
    internal const int LevelCount = 600;

    /// <summary>每桶容量（原版 <c>count &lt;= 0x63</c> 才写入）。</summary>
    internal const int BucketCapacity = 100;

    internal const int SpreadBelow = 2;
    internal const int SpreadAbove = 4;

    private readonly int[][] _registered;
    private readonly int[][] _candidates;
    private readonly int[][] _excellentCandidates;

    private ItemDropPool(int[][] registered, int[][] candidates, int[][] excellentCandidates)
    {
        _registered = registered;
        _candidates = candidates;
        _excellentCandidates = excellentCandidates;
    }

    internal static ItemDropPool Empty { get; } = Build(ItemTable.Empty);

    internal static ItemDropPool Build(ItemTable items, Item380TypeTable? item380 = null)
    {
        var buckets = new List<int>[LevelCount];
        for (int index = 0; index < ItemTable.Capacity; index++)
        {
            if (items.Find((ushort)index) is not { } entry || !entry.IsDroppable || entry.Level < 0) { continue; }
            for (int offset = -SpreadBelow; offset <= SpreadAbove; offset++)
            {
                int level = entry.Level + offset;
                if ((uint)level >= LevelCount) { continue; }
                (buckets[level] ??= []).Add(index);
            }
        }
        var registered = new int[LevelCount][];
        var candidates = new int[LevelCount][];
        var excellentCandidates = new int[LevelCount][];
        for (int level = 0; level < LevelCount; level++)
        {
            int[] raw = buckets[level] is { } list ? [.. list] : [];
            registered[level] = raw.Length > BucketCapacity ? raw[..BucketCapacity] : raw;
            candidates[level] = registered[level].Where(IsCommonCandidate).ToArray();
            excellentCandidates[level] = registered[level].Where(index => index < 6144
                && !(item380?.IsRegistered(index) ?? false) && IsCommonCandidate(index)).ToArray();
        }
        return new ItemDropPool(registered, candidates, excellentCandidates);
    }

    /// <summary>原版 Common 支的桶内过滤门（见类型注释）。</summary>
    internal static bool IsCommonCandidate(int itemIndex) => !ItemOptionMaskExemptions.IsRegistered(itemIndex);

    /// <summary>该等级桶的<b>登记</b>条数（过滤前，上限 100）。</summary>
    internal int RegisteredCount(int level) => (uint)level < LevelCount ? _registered[level].Length : 0;

    /// <summary>全表登记条数合计（含七桶重复计数，与原版逐桶追加同口径）—— 供装载日志判空。</summary>
    internal int TotalRegistered => _registered.Sum(bucket => bucket.Length);

    /// <summary>该等级桶过滤后的候选条数。</summary>
    internal int CandidateCount(int level) => (uint)level < LevelCount ? _candidates[level].Length : 0;

    internal IReadOnlyList<int> Candidates(int level) =>
        (uint)level < LevelCount ? _candidates[level] : [];

    internal IReadOnlyList<int> ExcellentCandidates(int level) =>
        (uint)level < LevelCount ? _excellentCandidates[level] : [];

    /// <summary>
    /// 抽一个候选物品码；桶空 ⇒ -1。<b>保留原版偏斜</b>：<c>sub_1403C1540</c> 在
    /// <c>n99 &gt;= 100</c> 时把除数钳到 99，故满桶的最后一个条目永不可达。
    /// </summary>
    internal int Pick(int level, int roll, bool excellent = false, bool socketMap = false)
    {
        if ((uint)level >= LevelCount) { return -1; }
        int[] pool = excellent ? _excellentCandidates[level] : socketMap ? _registered[level] : _candidates[level];
        if (pool.Length < 1) { return -1; }
        int divisor = Math.Min(pool.Length, BucketCapacity - 1);
        return pool[((roll % divisor) + divisor) % divisor];
    }
}
