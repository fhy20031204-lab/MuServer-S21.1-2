using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Xml.Linq;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer.Handlers;

/// <summary>一条 <c>&lt;Item&gt;</c>：原版 case 0x07 里 16 个 dword 的记录（只用前 8 个）。</summary>
internal sealed class ItemDropEntry
{
    public int Index;
    public int Level;
    public int IsLuck;
    public int IsSkill;
    public int IsSetItem;
    public int IsExeItem;
    public int IsSocket;
    public int MaxDrop;
    public string Name = string.Empty;
}

/// <summary>一条 <c>&lt;ItemList&gt;</c>：DayOfWeek 1..7（周日=1）+ DropType（10 = ITEM_DROP）。</summary>
internal sealed class ItemDropRule
{
    public int DayOfWeek;
    public int DropType;
    public readonly List<ItemDropEntry> Items = new();

    /// <summary>原版记录 <c>+48</c>：今日已清零标志（跨日会被清回 0）。</summary>
    internal bool ResetDone;
}

/// <summary>
/// <c>ItemDropLimit</c> 子系统 —— 原版三处一手伪码：
/// <list type="bullet">
/// <item><c>sub_14004F680</c>：XML 装载（根 <c>ItemDropLimit Enabled</c> → <c>ItemList DayOfWeek/DropType</c> → <c>Item Index/Level/IsLuck/IsSkill/IsSetItem/IsExeItem/IsSocket/MaxDrop</c>）。</item>
/// <item><c>sub_1400506C0</c>：0x07 的闸门（命中规则 → 查/插/自增 <c>DropCount</c> → 超限返回 1）。</item>
/// <item><c>sub_14001E890</c> 的 10s 定时块：<c>DayOfWeek == tm_wday+1</c> 且今日未清 ⇒
/// <c>UPDATE ItemDropLimit SET DropCount=0 WHERE DropType=%d</c>；非本日 ⇒ 把标志清回 0。</item>
/// </list>
/// <para>★ 语义细节全部照抄原版，包括两处「看起来像 bug」的地方：
/// ① 物品 **是 IsLuck 时完全不校验规则的 IsLuck**（只有 <c>!isLuck</c> 支才要求规则 <c>== -1</c>）；
/// ② 计数器键里 <c>Level/IsLuck/IsSkill/IsSetItem/IsExeItem</c> 用**规则值**，只有 <c>IsSocket</c> 用**实际有无孔**。</para>
/// <para>★ 可选属性缺省值全部是 <c>0</c>（原版 <c>sub_14004F680</c> 八条缺省支：
/// Index/Level/IsLuck/IsSkill/IsSetItem/IsExeItem/IsSocket/MaxDrop 均置 0），不是 <c>-1</c>。
/// 因此 XML 省略可选属性时：<c>Level=0</c> 只匹配 **0 级**掉落；<c>IsLuck=0</c> 对**非 luck**
/// 物品永不命中（只有规则 <c>== -1</c> 才是通配；luck 物品走怪癖①整段跳过该校验）；
/// <c>IsSkill/IsSetItem/IsExeItem/IsSocket=0</c> 要求物品**真带**对应属性才命中。
/// 只有显式写 <c>-1</c> 才是通配。</para>
/// <para>规则容器等价于原版 <c>std::map&lt;DropType, …&gt;</c>：同一 DropType 只有一节点、
/// <b>first-wins</b>（后出现的同键 <c>ItemList</c> 整条丢弃，<c>ds_all_functions.c:51301</c> 的入树判据），
/// 折叠实现见 <see cref="FoldRulesFirstWins"/>；周清零因此对每个 DropType 只发一条 UPDATE。</para>
/// <para>★ 两处**有意偏离**原版（均已登记）：① <see cref="ShouldKeepResetDone"/> —— 清零 SQL 失败不把
/// 「今日已清」标志置上，下一轮重试（原版无条件置 1）；② 0x07 侧 DB 异常回拦截帧（审计 P3-5 选项 b）。</para>
/// </summary>
internal sealed class ItemDropLimitTable
{
    // 同一 DS 的多条 GS 连接会并行进入限额读改写；串行化避免两次读取同一个剩余额度。
    private readonly SemaphoreSlim _allocationGate = new(1, 1);
    /// <summary>
    /// 原版 <c>std::map&lt;DropType, …&gt;</c> 的等价容器（键 = 节点 <c>+0x20</c> 的 DropType）。
    /// <c>sub_14004F680</c> 用 <c>lower_bound</c> 查找、仅在键不存在时分配节点 ⇒ 同 DropType 的
    /// 后续 <c>ItemList</c> 整条丢弃（不合并、不覆盖）；清零块按节点各发一次
    /// <c>UPDATE ItemDropLimit SET DropCount=0 WHERE DropType=%d</c>，故一个 DropType 每天只清一次。
    /// 用 <see cref="SortedDictionary{TKey,TValue}"/> 同时保留原版按键升序遍历的次序。
    /// </summary>
    private readonly SortedDictionary<int, ItemDropRule> _rules = new();

    public bool Enabled { get; private init; }
    public string? LoadError { get; private init; }
    public int RuleCount => _rules.Count;
    public int EntryCount => _rules.Values.Sum(r => r.Items.Count);
    public IReadOnlyCollection<ItemDropRule> Rules => _rules.Values;

    public static ItemDropLimitTable Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new ItemDropLimitTable { LoadError = "file not found: " + path };
            }
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            return new ItemDropLimitTable { LoadError = ex.Message };
        }
    }

    /// <summary>从 XML 文本解析（台架用；与 <see cref="Load"/> 同一段逻辑）。</summary>
    public static ItemDropLimitTable Parse(string xml)
    {
        try
        {
            XDocument document = XDocument.Parse(xml);
            XElement? root = document.Root;
            if (root is null || root.Name.LocalName != "ItemDropLimit")
            {
                return new ItemDropLimitTable { LoadError = "root is not <ItemDropLimit>" };
            }

            bool enabled = ParseInt(root.Attribute("Enabled")?.Value, 0) != 0;
            var table = new ItemDropLimitTable { Enabled = enabled };
            if (!enabled)
            {
                return table;   // 原版 Enabled=0 ⇒ 直接跳过装载（LABEL_20）
            }

            var candidates = new List<ItemDropRule>();   // 逐条 <ItemList> 的解析产物（尚未折叠）
            foreach (XElement list in root.Elements("ItemList"))
            {
                var rule = new ItemDropRule
                {
                    DayOfWeek = ParseInt(list.Attribute("DayOfWeek")?.Value, 0),
                    DropType = ParseInt(list.Attribute("DropType")?.Value, 0),
                };
                foreach (XElement item in list.Elements("Item"))
                {
                    rule.Items.Add(new ItemDropEntry
                    {
                        Index = ParseInt(item.Attribute("Index")?.Value, 0),
                        // ★ 原版八条「属性缺失」缺省支全是 0（LABEL_101/170/171/172/148/153/154/211）。
                        //   0 不是通配：Level=0 只匹配 0 级；IsLuck=0 对非 luck 永不命中；
                        //   IsSkill/IsSetItem/IsExeItem/IsSocket=0 要求物品真带该属性。显式 -1 才是通配。
                        Level = ParseInt(item.Attribute("Level")?.Value, 0),
                        IsLuck = ParseInt(item.Attribute("IsLuck")?.Value, 0),
                        IsSkill = ParseInt(item.Attribute("IsSkill")?.Value, 0),
                        IsSetItem = ParseInt(item.Attribute("IsSetItem")?.Value, 0),
                        IsExeItem = ParseInt(item.Attribute("IsExeItem")?.Value, 0),
                        IsSocket = ParseInt(item.Attribute("IsSocket")?.Value, 0),
                        MaxDrop = ParseInt(item.Attribute("MaxDrop")?.Value, 0),
                        Name = item.Attribute("Name")?.Value ?? string.Empty,
                    });
                }
                // ★ 原版 std::map 语义：**first-wins**，同 DropType 的后一条 ItemList 整条丢弃
                //   （不合并、不覆盖）。折叠统一交给 FoldRulesFirstWins。
                candidates.Add(rule);
            }
            table._rules.Clear();
            foreach (KeyValuePair<int, ItemDropRule> pair in FoldRulesFirstWins(candidates))
            {
                table._rules.Add(pair.Key, pair.Value);
            }
            return table;
        }
        catch (Exception ex)
        {
            return new ItemDropLimitTable { LoadError = ex.Message };
        }
    }

    /// <summary>
    /// <c>DropType → 规则</c> 的折叠（原版 <c>std::map&lt;DropType, vector&gt;</c> 语义，<b>first-wins</b>）。
    /// <para><b>一手证据</b> <c>reverse-artifacts/analysis_outputs/ds_all_functions.c:51281-51332</c>
    /// （<c>FUN_14004f680</c> 装载尾）：先按 <c>DropType</c>（节点键在 <c>+0x20</c> = <c>node[4]</c>）
    /// 走 <c>DAT_1401b65e0</c> 这棵树做 lower_bound ——
    /// <c>if (*(int *)(puVar17 + 4) &lt; local_1b8) 走右孩子; else { 走左孩子; puVar23 = 该节点 }</c>（<c>:51288-51293</c>），
    /// 随后的入树判据是 <c>if (候选._Isnil() != 0 || local_1b8 &lt; 候选.key)</c>（<c>:51301</c>）才
    /// <c>FUN_14007f5fc(0x50)</c> 分配节点（<c>:51308</c>，键写入 <c>:51312</c>）并 <c>FUN_1400090a0</c> 插入（<c>:51330</c>）。
    /// ⇒ 候选键 <c>== DropType</c> 时（既非 nil 又不满足 <c>DropType &lt; key</c>）**整段跳过**：
    /// 旧节点原样保留、新 <c>ItemList</c> 的临时 vector 由 <c>FUN_140050ce0(&amp;local_1a0)</c>（<c>:51332</c>）直接析构。
    /// 这就是 <c>map::insert</c>／<c>_Try_emplace</c> 的 **first-wins**，不是 last-wins，也不是合并。</para>
    /// <para>后果（审计 P3-4）：一个 DropType 只有一个节点 ⇒ 10s 清零块对该 DropType 只发一条
    /// <c>UPDATE … WHERE DropType=%d</c>。旧实现是 <c>List</c> + 遍历全部 rule ⇒ 7 条同 DropType 的
    /// <c>ItemList</c> 会把同一个计数器一天清 7 次，限流形同虚设。</para>
    /// </summary>
    internal static IEnumerable<KeyValuePair<int, ItemDropRule>> FoldRulesFirstWins(IEnumerable<ItemDropRule> parsed)
    {
        var map = new SortedDictionary<int, ItemDropRule>();   // 键升序 = 原版中序遍历次序
        foreach (ItemDropRule rule in parsed)
        {
            if (ShouldDiscardDuplicateRule(map.ContainsKey(rule.DropType)))
            {
                continue;
            }
            map.Add(rule.DropType, rule);
        }
        return map;
    }

    /// <summary>入树判据的纯函数形态：键已存在 ⇒ 后一条整条丢弃（first-wins）。</summary>
    internal static bool ShouldDiscardDuplicateRule(bool dropTypeAlreadyPresent) => dropTypeAlreadyPresent;

    private static int ParseInt(string? text, int fallback)
        => int.TryParse(text, out int value) ? value : fallback;

    /// <summary>
    /// 原版 <c>sub_1400506C0</c> 的匹配段。返回 <c>null</c> = 未命中 ⇒ **放行**。
    /// </summary>
    public ItemDropEntry? Match(int dropType, int index, int level, bool isLuck, bool isSkill,
                                bool isSetItem, bool isExeItem, ReadOnlySpan<byte> socket)
    {
        if (!_rules.TryGetValue(dropType, out ItemDropRule? rule))
        {
            return null;
        }

        bool hasSocket = socket.Length < 5
            || socket[0] != 0xFF || socket[1] != 0xFF || socket[2] != 0xFF || socket[3] != 0xFF || socket[4] != 0xFF;

        foreach (ItemDropEntry entry in rule.Items)
        {
            if (entry.Index != index) continue;
            if (!(entry.Level == -1 || entry.Level >= level)) continue;
            // ★ 原版：只有「物品不是 Luck」这一支才要求规则的 IsLuck == -1；是 Luck 时整段跳过。
            if (!isLuck && entry.IsLuck != -1) continue;
            if (!(entry.IsSkill == -1 || isSkill)) continue;
            if (!(entry.IsSetItem == -1 || isSetItem)) continue;
            if (!(entry.IsExeItem == -1 || isExeItem)) continue;
            if (!(entry.IsSocket == -1 || hasSocket)) continue;
            return entry;
        }
        return null;
    }

    /// <summary>
    /// 0x07 的闸门：返回 <c>true</c> = 拦截（原版返回值 1 ⇒ 回帧 <c>[78]=1</c> 且不发 serial）。
    /// 生产取号调用 failClosedOnDbError=true，计数SQL失败即停止取号；false保留原版失败放行语义。
    /// </summary>
    public async Task<bool> IsBlockedAsync(IDbConnection connection, int dropType, int index, int level,
                                           bool isLuck, bool isSkill, bool isSetItem, bool isExeItem,
                                           byte[] socket, ServerLog log, CancellationToken cancellationToken,
                                           bool failClosedOnDbError = false)
    {
        await _allocationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await IsBlockedCoreAsync(connection, dropType, index, level, isLuck, isSkill, isSetItem,
                isExeItem, socket, log, cancellationToken, failClosedOnDbError).ConfigureAwait(false);
        }
        finally { _allocationGate.Release(); }
    }

    private async Task<bool> IsBlockedCoreAsync(IDbConnection connection, int dropType, int index, int level,
                                           bool isLuck, bool isSkill, bool isSetItem, bool isExeItem,
                                           byte[] socket, ServerLog log, CancellationToken cancellationToken,
                                           bool failClosedOnDbError)
    {
        ItemDropEntry? entry = Match(dropType, index, level, isLuck, isSkill, isSetItem, isExeItem, socket);
        if (entry is null)
        {
            return false;
        }
        if (IsHardBlock(entry.MaxDrop))
        {
            return true;    // 命中但 MaxDrop<1 ⇒ 一律拦
        }

        bool hasSocket = socket.Length < 5
            || socket[0] != 0xFF || socket[1] != 0xFF || socket[2] != 0xFF || socket[3] != 0xFF || socket[4] != 0xFF;

        using var cmd = (DbCommand)connection.CreateCommand();
        cmd.CommandText =
            "SELECT DropCount FROM ItemDropLimit WHERE DropType=? AND [Index]=? AND [Level]=? AND IsLuck=? " +
            "AND IsSkill=? AND IsSetItem=? AND IsExeItem=? AND IsSocket=?";
        cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = dropType });
        cmd.Parameters.Add(new OdbcParameter("@i", OdbcType.Int) { Value = index });
        cmd.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = entry.Level });
        cmd.Parameters.Add(new OdbcParameter("@lk", OdbcType.Int) { Value = entry.IsLuck });
        cmd.Parameters.Add(new OdbcParameter("@sk", OdbcType.Int) { Value = entry.IsSkill });
        cmd.Parameters.Add(new OdbcParameter("@st", OdbcType.Int) { Value = entry.IsSetItem });
        cmd.Parameters.Add(new OdbcParameter("@ex", OdbcType.Int) { Value = entry.IsExeItem });
        cmd.Parameters.Add(new OdbcParameter("@so", OdbcType.Int) { Value = hasSocket ? 1 : 0 });

        int dropCount;
        bool hasRow;
        bool selectFailed = false;
        try
        {
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            dropCount = hasRow ? GensFrames.ColInt(reader, "DropCount") : -1;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // ★ 原版 `if (!SQLExec(...) || SQLFetch()==100) { …INSERT…; return 0; }`：
            //   SELECT 失败与「无行」共用 INSERT 支 ⇒ 置无行，继续走下面的首次计数=1。
            //   INSERT 也失败 ⇒ catch 后放行（与原版一致）。
            //   真值 ds_all_functions.c:51482-51490（判据 `cVar3 == 0 || sVar4 == 100` → INSERT DropCount=1），
            //   该支末尾 `uVar7 = 0;`（<c>:51522</c>）⇒ 放行。审计 P3-3/V3：这里**不能**跳过建行。
            log.Warn($"[ItemDropLimit] SELECT failed: {ex.Message}");
            if (failClosedOnDbError) throw;
            selectFailed = true;
            hasRow = false;
            dropCount = -1;
        }

        if (FallsIntoFirstCountBranch(selectFailed, hasRow))
        {
            try
            {
                using var insert = (DbCommand)connection.CreateCommand();
                insert.CommandText =
                    "INSERT INTO ItemDropLimit (DropType,[Index],[Level],IsLuck,IsSkill,IsSetItem,IsExeItem,IsSocket,DropCount) " +
                    "VALUES (?,?,?,?,?,?,?,?,1)";
                insert.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = dropType });
                insert.Parameters.Add(new OdbcParameter("@i", OdbcType.Int) { Value = index });
                insert.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = entry.Level });
                insert.Parameters.Add(new OdbcParameter("@lk", OdbcType.Int) { Value = entry.IsLuck });
                insert.Parameters.Add(new OdbcParameter("@sk", OdbcType.Int) { Value = entry.IsSkill });
                insert.Parameters.Add(new OdbcParameter("@st", OdbcType.Int) { Value = entry.IsSetItem });
                insert.Parameters.Add(new OdbcParameter("@ex", OdbcType.Int) { Value = entry.IsExeItem });
                insert.Parameters.Add(new OdbcParameter("@so", OdbcType.Int) { Value = hasSocket ? 1 : 0 });
                int affected = await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                if (failClosedOnDbError && affected == 0)
                    throw new InvalidOperationException("ItemDropLimit insert affected no rows");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.Warn($"[ItemDropLimit] INSERT failed: {ex.Message}");
                if (failClosedOnDbError) throw;
            }
            return false;   // 首次 ⇒ 放行
        }

        if (AllowsDropAndIncrements(entry.MaxDrop, dropCount))
        {
            try
            {
                using var update = (DbCommand)connection.CreateCommand();
                update.CommandText =
                    "UPDATE ItemDropLimit SET DropCount+=1 WHERE DropType=? AND [Index]=? AND [Level]=? AND IsLuck=? " +
                    "AND IsSkill=? AND IsSetItem=? AND IsExeItem=? AND IsSocket=?";
                update.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = dropType });
                update.Parameters.Add(new OdbcParameter("@i", OdbcType.Int) { Value = index });
                update.Parameters.Add(new OdbcParameter("@l", OdbcType.Int) { Value = entry.Level });
                update.Parameters.Add(new OdbcParameter("@lk", OdbcType.Int) { Value = entry.IsLuck });
                update.Parameters.Add(new OdbcParameter("@sk", OdbcType.Int) { Value = entry.IsSkill });
                update.Parameters.Add(new OdbcParameter("@st", OdbcType.Int) { Value = entry.IsSetItem });
                update.Parameters.Add(new OdbcParameter("@ex", OdbcType.Int) { Value = entry.IsExeItem });
                update.Parameters.Add(new OdbcParameter("@so", OdbcType.Int) { Value = hasSocket ? 1 : 0 });
                int affected = await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                if (failClosedOnDbError && affected == 0)
                    throw new InvalidOperationException("ItemDropLimit update affected no rows");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.Warn($"[ItemDropLimit] UPDATE failed: {ex.Message}");
                if (failClosedOnDbError) throw;
            }
            return false;
        }

        return true;    // MaxDrop <= DropCount ⇒ 拦
    }

    /// <summary>
    /// 纯判据（P3-3 / V3）：<b>SELECT 抛异常</b> 与 <b>查无行</b> 在原版里共用同一条
    /// 「<c>INSERT … DropCount=1</c> 然后放行」支（<c>ds_all_functions.c:51482</c> 的
    /// <c>if (cVar3 == '\0' || sVar4 == 100)</c> —— <c>cVar3</c> 是 ExecQuery 的返回值、
    /// <c>sVar4</c> 是 SQLFetch）⇒ 两种「没有既有计数」都必须建行，
    /// 不允许实现成「异常直接 return false 而不建行」（那会让下次再来一遍、且库里永远没有这一行）。
    /// </summary>
    internal static bool FallsIntoFirstCountBranch(bool selectFailed, bool hasRow) => selectFailed || !hasRow;

    /// <summary>
    /// 纯判据（V5，已验合规、不动语义）：命中规则但 <c>MaxDrop &lt; 1</c> ⇒ <b>一律拦</b>，
    /// 连 SELECT 都不发。真值 <c>ds_all_functions.c:51470-51472</c>
    /// <c>LAB_14005088d: if (piVar10[7] &lt; 1) { LAB_140050ac5: uVar7 = 1; }</c>。
    /// </summary>
    internal static bool IsHardBlock(int maxDrop) => maxDrop < 1;

    /// <summary>
    /// 纯判据（V5 的另一半）：已有计数 <c>dropCount</c> 时是否放行并自增。
    /// 真值 <c>ds_all_functions.c:51513</c> <c>if (piVar10[7] &lt;= iVar12) goto LAB_140050ac5;</c>
    /// ⇒ <c>MaxDrop &lt;= DropCount</c> 拦、<c>MaxDrop &gt; DropCount</c> 放行 + <c>DropCount+=1</c>。
    /// </summary>
    internal static bool AllowsDropAndIncrements(int maxDrop, int dropCount) => maxDrop > dropCount;

    /// <summary>
    /// 原版 WndProc 里的 10s 块：按 <c>tm_wday + 1</c>（周日=1）逐条 ItemList 判。
    /// 返回本轮真正要送 SQL 的规则（**已按「认领」语义置位标志**），供 <see cref="ResetDueAsync"/> 执行。
    /// <para>★ D2（审计 12 §四）：置位只是「本轮由我处理」的认领，
    /// <see cref="ResetDueAsync"/> 在 UPDATE 失败时会用 <see cref="ShouldKeepResetDone"/> 把它**回滚成未清**，
    /// 使下一个 10s tick 重试 ⇒ 「清零标志的最终值」等价于「UPDATE 成功后才置位」。
    /// 认领期间置位是有意为之：同一轮里 <c>TakeDueRules</c> 不会被重复领取
    /// （原版 <c>ds_all_functions.c:21362</c> 同样先判 <c>node[6] != 1</c> 才发 SQL）。</para>
    /// </summary>
    internal List<ItemDropRule> TakeDueRules(DateTime now)
    {
        int today = (int)now.DayOfWeek + 1;
        var due = new List<ItemDropRule>();

        foreach (ItemDropRule rule in _rules.Values)   // 一个 DropType 一个节点 ⇒ 一天最多清一次
        {
            if (rule.DayOfWeek != today)
            {
                rule.ResetDone = false;     // 原版 [48] = 0
                continue;
            }
            if (!IsDueForReset(rule.ResetDone))
            {
                continue;
            }
            rule.ResetDone = true;
            due.Add(rule);
        }

        return due;
    }

    /// <summary>纯判据：本日到期但「今日尚未清成功」⇒ 需要送 UPDATE（原版 <c>ds_all_functions.c:21362</c> 的 <c>node[6] != 1</c>）。</summary>
    internal static bool IsDueForReset(bool resetDone) => !resetDone;

    /// <summary>
    /// 清零标志的收口决策（D2 修法）：<b>只有 UPDATE 成功才保留</b>标志，失败 ⇒ 回滚为未清，下一轮重试。
    /// <para>★ 这是对原版的**有意偏离**（登记）：原版 <c>ds_all_functions.c:21363-21368</c> 发完
    /// <c>UPDATE ItemDropLimit SET DropCount=0 WHERE DropType=%d</c> 后不判 <c>FUN_140061e40</c> 的返回值，
    /// 紧跟着无条件 <c>*(undefined1 *)(plVar9 + 6) = 1;</c>（<c>:21368</c>）⇒ 一次瞬时 SQL 失败就把整周清零机会丢掉
    /// （审计 12 §四 D2「继承风险，非我方缺陷」的加固）。
    /// 偏离无害：<c>UPDATE … SET DropCount=0</c> 幂等，多试一次只会补回配额，不会重复给量。</para>
    /// </summary>
    internal static bool ShouldKeepResetDone(bool updateSucceeded) => updateSucceeded;

    /// <summary>
    /// 原版 WndProc 里的 10s 块：按 <c>tm_wday + 1</c>（周日=1）逐条 ItemList 判。
    /// 返回本轮真正执行成功的清零条数（用于日志/台架）。
    /// </summary>
    public async Task<int> ResetDueAsync(IDbConnection connection, DateTime now, ServerLog log, CancellationToken cancellationToken)
    {
        List<ItemDropRule> due = TakeDueRules(now);
        int done = 0;

        foreach (ItemDropRule rule in due)
        {
            bool ok = false;
            try
            {
                using var cmd = (OdbcCommand)connection.CreateCommand();
                cmd.CommandText = "UPDATE ItemDropLimit SET DropCount=0 WHERE DropType=?";
                cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.Int) { Value = rule.DropType });
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                ok = true;
            }
            catch (Exception ex)
            {
                log.Warn($"[ItemDropLimit] reset DropType={rule.DropType} failed: {ex.Message}");
            }

            // ★ D2：失败 ⇒ 标志回滚，下一个 10s tick 继续领这条（原版无条件置 1）。
            rule.ResetDone = ShouldKeepResetDone(ok);
            if (!ok)
            {
                continue;
            }
            done++;
            log.Info($"[ItemDropLimit] all limits of {rule.DropType} were reset [DayOfWeek:{rule.DayOfWeek}]");
        }

        return done;
    }
}
