using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// ★ 原版 <c>CEffectManager</c> 的 <b>Effect 表</b>（500 条 × 108B）—— 数据源
/// <c>Data/Effect.txt</c> 的行为兼容装载器。
///
/// <para><b>一手证据链（2026-09-20，总账 §三十一.4 / 取证档
/// 《CG BF20 入口与Effect表定界》）</b>：表体 <c>unk_140BBF238</c> 在 IDB 内 54,000 字节
/// 全零、11 个数据引用**全是读**、全量伪码里 <c>108 * i</c> 的赋值形态 0 处 ⇒ 由运行期装载器填充。
/// RTTI 串 <c>.?AVCEffectManager@@</c> / <c>.?AVCEffect@@</c> 定了身份。</para>
///
/// <para><b>★ 只读 live RPM 对账（同一轮，管理员终端）</b>：运行期 <b>395 行占用 / 108 行绑定
/// 真实 itemID（去重 105 件）</b>；而 <c>Effect.txt</c> 剔 <c>//</c> 注释、空行与**尾部
/// <c>end</c> 标记行**后恰为 <b>395 数据行 / 108 绑定行</b> —— 零丢失，故本类的装载判据
/// 就是「同一套剔除规则 + <c>Index &lt; 500</c>」，不必反推原版装载器。</para>
///
/// <para><b>行内字段（108B/条）</b>：<c>+0</c> = 行哨兵（== 自身 Index，原版扫表判据
/// <c>row[+0] == i</c>，未使用行为 <c>0xFFFFFFFF</c>；config 的 Index 从 1 起 ⇒ <b>row 0 永不使用</b>）、
/// <c>+4</c> = <c>Group</c>、<c>+8</c> = <c>ItemIndex</c>（未绑定 = <c>0xFFFFFFFF</c>）、
/// <c>+76..104</c> = <c>Save/Type/Flag/Count/Value1..4</c>。
/// ★ 后八列的偏移是<b>推定</b>（Effect.txt 列序 × 108 容量吻合 × <c>sub_140352EE0</c> 读点位置
/// 三者交叉），<b>未从装载器侧钉死</b> ⇒ 逐列依据见 <see cref="EffectRow"/> 文档。</para>
///
/// <para><b>★ 接线现状（第二十轮更新）</b>：本表已是 CG <c>BF 20</c> <b>效果开关路（归宿④）</b>
/// 的判据，并按 <see cref="EffectInstances"/> 的槽位字段取用 Save/Type/Flag/Value1..4。
/// 仍<b>未接</b>的是三元组激活路的需求属性门 <c>sub_1403778D0</c>
/// <c>[CheckMountStatusForEquip]</c> 与客户端消息表 902..905（总账 §三十二.6）。</para>
/// </summary>
internal sealed class EffectTable
{
    /// <summary>表容量 —— 原版扫表上界 <c>500</c>（<c>sub_140377EB0</c> 的 <c>++v6 &gt;= 500</c>）。</summary>
    public const int Capacity = 500;

    /// <summary>未绑定物品 / 空行的哨兵值（原版 <c>0xFFFFFFFF</c>；<c>Effect.txt</c> 里写作 <c>*</c>）。</summary>
    public const uint NoneSentinel = 0xFFFFFFFF;

    /// <summary>列头：<c>Index Group ItemIndex Name Save Type Flag Count Value1..4</c>。</summary>
    public const string ColumnHeaderMarker = "Index";

    private readonly EffectRow?[] _rows = new EffectRow?[Capacity];

    /// <summary>已装载的行数（对账用 —— 权威包实测 395）。</summary>
    public int Count { get; private set; }

    /// <summary>绑定了物品主码的行数（对账用 —— 权威包实测 108）。</summary>
    public int BoundCount { get; private set; }

    /// <summary>Index 越界（&gt;= 500）而被丢弃的行数（对账用 —— 须与「尾部 <c>end</c> 标记行」一并算）。</summary>
    public int OverflowCount { get; private set; }

    /// <summary>按 <c>Index</c> 取行；未装载 ⇒ null。</summary>
    public EffectRow? FindByIndex(int index) =>
        index >= 0 && index < Capacity ? _rows[index] : null;

    /// <summary>
    /// 按物品主码查绑定行 —— 复刻原版的<b>线性扫表</b>语义
    /// （<c>sub_140377EB0</c>:0x140377eed / <c>sub_1403780A0</c>:0x140378c2a 形态一致）：
    /// <c>for i in 0..500: if (row[i].Index == i &amp;&amp; row[i].ItemIndex == itemIndex) ⇒ 命中</c>，
    /// 即<b>行号升序取首个</b>绑定该物品的行。同一物品被多行绑定时，返回行号最小者。
    /// </summary>
    public EffectRow? FindByItemIndex(ushort itemIndex)
    {
        for (int i = 0; i < Capacity; ++i)
        {
            if (_rows[i] is EffectRow row && row.Index == i && row.ItemIndex == itemIndex)
            {
                return row;
            }
        }

        return null;
    }

    /// <summary>
    /// 从文件加载。缺失/解析失败 ⇒ <b>空表</b>并告警 —— 与 <see cref="ItemTable.Load"/>、
    /// <see cref="CustomJewelTable.Load"/> 同款降级（原版对坏配置是致命路径，登记为偏差）。
    /// ★ 路径怎么挑到真正读得到的那一个，见 <see cref="GameServerConfig.ResolveDataPath"/>
    /// （第二十六轮建在本案上，第二十七轮因宝石表也要用而移入 <c>GameServerConfig</c>）。
    /// </summary>
    public static EffectTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[EffectTable] Effect 表缺失（{path}）⇒ 一切物品均无 effect 绑定");
            return new EffectTable();
        }

        try
        {
            EffectTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[EffectTable] 已加载 {path}：{table.Count} 行 / 绑定物品 {table.BoundCount} 行" +
                (table.OverflowCount > 0 ? $"（{table.OverflowCount} 行 Index 越界被弃）" : ""));
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[EffectTable] 解析失败（{path}）：{exception.Message} ⇒ 空表");
            return new EffectTable();
        }
    }

    /// <summary>
    /// 解析 <c>Effect.txt</c> 内容。剔除规则<b>必须与 live 对账一致</b>：
    /// <c>//</c> 注释（含列头行）· 空行 · <b>尾部 <c>end</c> 标记行</b>（★ 它是终结标记不是数据 ——
    /// 曾把它误算成「1 条 Index 越界被装载器丢弃」，总账 §31.4 撤回条目 ①）。
    /// </summary>
    public static EffectTable Parse(string content)
    {
        var table = new EffectTable();
        foreach (string rawLine in content.Split('\n'))
        {
            int comment = rawLine.IndexOf("//", StringComparison.Ordinal);
            string line = comment >= 0 ? rawLine[..comment] : rawLine;

            // 只切前三个数字列；Name 带引号且可含空格 ⇒ 不解析其后各列（偏移未取证）。
            string[] head = SplitFirstThree(line);
            if (head.Length < 3)
            {
                continue;
            }

            // 一手：MemScript 收尾逐字节 Ordinal（见 MiningTable 同注）⇒ 大写 END 不闭表。
            if (string.Equals(head[0], "end", StringComparison.Ordinal)
                || !int.TryParse(head[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
            {
                continue;                                       // 含 `end` 标记行与任何非数字开头行
            }

            if (index < 0 || index >= Capacity)
            {
                table.OverflowCount++;
                continue;
            }

            if (!int.TryParse(head[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int group))
            {
                continue;
            }

            uint itemIndex = ParseItemIndex(head[2]);
            // ★ 2026-10-31 修 D6：Name 列（引号包裹，可含空格）按引号成组切出，进 64B 结构槽。
            string[] tail = SplitRemaining(line, 3);
            string name = tail.Length > 0 ? tail[0].Trim('"') : string.Empty;
            var row = new EffectRow(
                index,
                group,
                itemIndex,
                name,
                ParseSigned(head: tail, 1),      // Save   = 行 +76
                ParseSigned(head: tail, 2),      // Type   = 行 +80
                ParseSigned(head: tail, 3),      // Flag   = 行 +84
                ParseSigned(head: tail, 4),      // Count  = 行 +88
                ParseSigned(head: tail, 5),      // Value1 = 行 +92
                ParseSigned(head: tail, 6),      // Value2 = 行 +96
                ParseSigned(head: tail, 7),      // Value3 = 行 +100
                ParseSigned(head: tail, 8));     // Value4 = 行 +104
            EffectRow? previous = table._rows[index];
            if (previous is null)
            {
                table.Count++;
            }
            else if (previous.Value.ItemIndex != NoneSentinel)
            {
                table.BoundCount--;                             // 后写覆盖先写：先退旧行的绑定计数
            }

            if (itemIndex != NoneSentinel)
            {
                table.BoundCount++;
            }

            table._rows[index] = row;
        }

        return table;
    }

    /// <summary>
    /// 取列头之后的数值列（<c>Save Type Flag Count Value1..4</c>）。
    /// ★ <c>Name</c> 带引号且可含空格 ⇒ 必须按引号切，不能裸按空白切
    /// （否则 <c>"Hawk Figurine"</c> 会切成两个 token，把后续各列整体错位）。
    /// </summary>
    private static string[] SplitRemaining(string line, int skipLeadingColumns)
    {
        var tokens = new List<string>();
        int i = 0;
        int seen = 0;
        while (i < line.Length)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i]))
            {
                i++;
            }

            if (i >= line.Length)
            {
                break;
            }

            int start = i;
            if (line[i] == '"')
            {
                int closing = line.IndexOf('"', i + 1);
                if (closing < 0)
                {
                    closing = line.Length;                      // 未闭合引号 ⇒ 吃到行尾
                }

                i = closing + 1;
            }
            else
            {
                while (i < line.Length && !char.IsWhiteSpace(line[i]))
                {
                    i++;
                }
            }

            if (++seen <= skipLeadingColumns)
            {
                continue;                                       // 前三列已由 SplitFirstThree 取走
            }

            tokens.Add(line.Substring(start, i - start));
        }

        return tokens.ToArray();
    }

    /// <summary>数值列取数：<c>*</c>（原版 <c>-1</c>）与非数字 ⇒ <c>-1</c>。</summary>
    private static int ParseSigned(string[] head, int ordinal) =>
        ordinal < head.Length
        && int.TryParse(head[ordinal], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : -1;

    /// <summary><c>*</c> = 未绑定（原版 <c>0xFFFFFFFF</c>）；非数字亦按未绑定处理。</summary>
    private static uint ParseItemIndex(string token) =>
        uint.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint value)
            ? value
            : NoneSentinel;

    /// <summary>
    /// 跳过前 <paramref name="skipLeadingColumns"/> 个字段后，取其余全部字段。
    /// ★ <c>Name</c> 带引号且可含空格 ⇒ 必须按引号成组切，不能裸按空白切
    /// （否则 <c>"Hawk Figurine"</c> 会切成两个 token，把其后各列整体错位一格）。
    /// 调用侧传 4 = 前三列（由 <see cref="SplitFirstThree"/> 取走）+ Name。
    /// </summary>
    private static string[] SplitFirstThree(string line)
    {
        var tokens = new List<string>(3);
        int i = 0;
        while (i < line.Length && tokens.Count < 3)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i]))
            {
                i++;
            }

            int start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i]))
            {
                i++;
            }

            if (i > start)
            {
                tokens.Add(line.Substring(start, i - start));
            }
        }

        return tokens.ToArray();
    }
}

/// <summary>
/// Effect 表的一条（原版 108B 的 <c>CEffect</c>）。
///
/// <para><b>★ 行内 108B 布局（第二十轮由 <c>sub_140352EE0</c> 的读点反推 + 容量吻合）</b>：
/// <c>+0</c> Index · <c>+4</c> Group · <c>+8</c> ItemIndex · <c>+12..75</c> Name(64B) ·
/// <c>+76</c> Save · <c>+80</c> Type · <c>+84</c> Flag · <c>+88</c> Count ·
/// <c>+92/96/100/104</c> Value1..4 ⇒ 合计 108 ✓
/// 一手读点：<c>*(u16*)(&amp;p_p_Parameter + 108n + 12)</c> = Group、
/// <c>*(u8*)(base + 108n + 84 / 88 / 92)</c> = Save / Type / Flag
/// （基址 = 0x140BBF230 = 行数组 <c>0x140BBF238 − 8</c>，又是 vptr 占前 8 字节那一型）。</para>
///
/// <para>⚠ 列名与偏移的对应是<b>推定</b>（由 Effect.txt 列序 + 108 容量吻合 + 读点位置三者交叉），
/// <b>未从 <c>CEffectManager</c> 装载器侧钉死</b>（装载器至今未定位，§31.4 旧账）⇒ 引用时标推定。</para>
/// </summary>
/// <param name="Index">行哨兵，恒等于自身行号（原版扫表判据 <c>row[+0] == i</c>）。</param>
/// <param name="Group">Effect 组号（同组互斥的门就走它，见 <c>EffectInstances.IsGroupActive</c>）。</param>
/// <param name="ItemIndex">绑定的物品主码，<see cref="EffectTable.NoneSentinel"/> = 未绑。</param>
/// <param name="Name">效果名（原版 <c>+12..75</c> 的 64B 槽；D6 已解析）。</param>
/// <param name="Save">是否可保存（<c>*</c> ⇒ -1 = 未配）。</param>
/// <param name="Type">效果类型 —— <b><c>2</c> = 限时</b>（原版据此走 <c>time64 + Value2</c> 到期门，
/// 调用方计算 expiry 传入 <see cref="EffectInstances.TryAllocate"/>）。</param>
/// <param name="Flag">标志列（语义未取证）。</param>
/// <param name="Count">数量列（语义未取证）。</param>
/// <param name="Value1">数值 1（下发给参数系统 <c>sub_140357200</c>，本方未接）。</param>
/// <param name="Value2">数值 2。</param>
/// <param name="Value3">数值 3。</param>
/// <param name="Value4">数值 4。</param>
internal readonly record struct EffectRow(
    int Index,
    int Group,
    uint ItemIndex,
    string Name,
    int Save,
    int Type,
    int Flag,
    int Count,
    int Value1,
    int Value2,
    int Value3,
    int Value4);
