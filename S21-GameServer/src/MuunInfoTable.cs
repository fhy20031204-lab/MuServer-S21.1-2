using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// muun 表 —— 原版 <c>dword_149FDF2E8</c>（56B/条 × 11264）的重建，
/// 装载器 = <c>sub_1403E5870</c>（全表先填 <b>-1</b> 再解析 MuunInfo.xml 覆写）。
///
/// <para><b>装载器语义（一手伪码 <c>.ida-mcp/_gs_1403E5870_muun_loader.c</c>，第一百零六轮全文读取）</b>：</para>
/// <list type="bullet">
/// <item>**先填 -1**：<c>for i in [0,11264): entry[i].Index = -1</c>，其余 13 个字段清 0
///   （⇒ 未列物品的 Index = -1，106 轮仲裁「普通物品恒 LABEL_7」的根基）；</item>
/// <item>文件打开失败 = <c>__debugbreak()</c>（原版运行期没有「表缺失」态）；本仓降级为空表 + Warn
///   （与 ItemTable/CustomJewelTable 同族登记偏差）；</item>
/// <item>XML 路径 = <c>GameServerInfo - Path.dat</c> 的 <c>[PathInfo] MuunInfo</c>
///   （S21 一键端实测 = <c>Item\Muun - Settings\MuunInfo.xml</c>；伪码 <c>sub_140440320</c>，
///   配置缓冲 +34572）。</item>
/// </list>
///
/// <para><b>XML 属性 → 56B 条目映射（一手逐字段）</b>：</para>
/// <code>
/// entry+0  = Index               (strtol，≥11264 ⇒ "[MuunSystem][LoadInfo] error itemindex overflow" 致命)
/// entry+4  = Type                entry+8  = SubType
/// entry+12 = Rank                entry+16 = OptionGroup
/// entry+20 = AddOptionType       entry+24 = SetPeriod
/// entry+48 = Duration            entry+52 = EvolutionItemIndex
/// (+32/+40 = OptionStartDate/OptionEndDate 经日期解析助手，重写版不消费不建模)
/// </code>
///
/// <para><b>消费面（rec[260] 五触发，`MuunInfoTable.ResolveRec260Source`）</b>：
/// <c>sub_140392DA0</c>（编码）/ <c>sub_1403933B0</c>（解码）的 a2[6] 来源仲裁 ——
/// 默认 <c>slot[248]</c>（LABEL_7/LABEL_19）；「带选项/muun 类/宠物书/专属集」物品取 <c>slot[260]</c>。
/// 判据链见 <see cref="MuunInfoTable.ResolveRec260Source"/> 与代码地图 §四-45 处置块。</para>
///
/// <para><b>净室参照</b>：XML 属性名与取值范围交叉参照 QianYu《位义表_Muun体系》（9 属性一手吻合；
/// OptionStartDate/OptionEndDate 为日期对）—— 格式起点，判据以伪码一手为准。</para>
/// </summary>
internal sealed class MuunInfoTable
{
    /// <summary>表容量（与 muun 条目步长 56B 同源的物品域上界 0x2C00）。</summary>
    public const int Capacity = 11264;

    /// <summary>物品主码上限（0x2BFF）。</summary>
    public const int ItemIndexMax = 0x2BFF;

    private readonly int[] _index = new int[Capacity];

    /// <summary>空表 —— 文件缺失/解析失败时的降级值：全部条目保持**装载器初值 -1**（未列形态）。</summary>
    public static MuunInfoTable Empty { get; } = CreateEmpty();

    private MuunInfoTable()
    {
        for (int i = 0; i < Capacity; i++)
        {
            _index[i] = -1;
        }
    }

    private static MuunInfoTable CreateEmpty() => new();

    /// <summary>muun 区段下界（S21/S20 真档实测 8192..8701，只列 muun 专属物品）。</summary>
    public const int MuunIndexBase = 8192;

    /// <summary>条目状态：≥11264 ⇒ 溢出被拒（原版致命）；-1 ⇒ 未列（= 装载器初值）。</summary>
    public int GetIndex(ushort itemIndex) =>
        itemIndex < Capacity ? _index[itemIndex] : -1;

    /// <summary>该物品是否在 MuunInfo.xml 里列过（Index != -1 且非溢出）。</summary>
    public bool IsListed(ushort itemIndex) => GetIndex(itemIndex) >= 0 && GetIndex(itemIndex) < Capacity;

    /// <summary>已列条目数（诊断/自检用）。</summary>
    public int Count { get; private set; }

    /// <summary>装载期被溢出判据拒掉的条目数（原版逐条 overflow 日志 + JUMPOUT 中止装载；
    /// 重写版聚合计数并继续 —— 与 ItemTable.OverflowCount 同款降级）。</summary>
    public int OverflowCount { get; private set; }

    // ------------------------------------------------------------------
    //  rec[260] 五触发 —— 共享谓词（编码 sub_140392DA0 / 解码 sub_1403933B0 同款）
    // ------------------------------------------------------------------

    /// <summary>
    /// 带选项判据的忠实版（<c>sub_14048C020</c> → <c>sub_14048C260</c>）：
    /// 物品在登记表内 **且** 五选项槽 <c>slot[255..259]</c> 任一非空。
    /// 槽空值判据（逐槽，<c>sub_14048C260</c>）：<c>0xFF</c> 恒空；
    /// <c>0xFE</c> 仅当该槽对应 +226 掩码位为 0 才算空；其余值非空。
    /// ⚠ 0xFE 的掩码位空判需五组掩码位（+226 的 0xC0/0x30/0x0C/0x03 与 +203 的 0x48），
    /// 本谓词只对「存在任一非 0xFF/0xFE 字节」作答——0xFE 全槽特例留建模登记。
    /// </summary>
    public static bool HasLiveOption(ushort itemIndex, ReadOnlySpan<byte> slot)
    {
        if (!ItemOptionMaskExemptions.IsRegistered(itemIndex))
        {
            return false;
        }

        for (int i = 255; i <= 259; i++)
        {
            byte b = slot[i];
            if (b != 0xFF && b != 0xFE)
            {
                return true;
            }
        }

        return false;
    }

    // ★ 2026-10-12 Slice-6A：原有的 4 个 ItemGroup/KindA 常量已迁出到 ItemTable
    //   （PentagramItemGroup=25 · PentagramJewelItemGroup=26 ·
    //    PentagramJewelAltItemGroup=8 · PentagramJewelAltKindA=44），
    //   原取证注记（QianYu 实测件数等）随迁、一字未丢。
    //   为什么迁：TakesRec260 的 ②③ 支已委托给 ItemTable.IsPentagramItem / IsPentagramJewel
    //   （它们同时是 Lua 物品对象的方法本体），本类不再是这两个判据的承载点 ⇒
    //   常量留在这里就成了 4 个零引用孤儿 + 与 ItemTable 侧同值的第二份定义
    //   （gs_zeroref_census.py 当轮即报 129→133）。单一承载原则：判据在哪、常量在哪。
    //   下面 Mithril* / MuunRange* 不迁 —— 仍由本类 IsMithrilPair / IsInMuunRange（④⑤ 支）使用。

    /// <summary>专属集支：原版 <c>((idx - 6288) &amp; 0xFFFFFFFA) == 0</c> 且排除 6293。
    /// ★ 2026-10-31 订正（E37）：此前把掩码误写成 16 位视图 <c>0xFFFA</c>（「只留 bit0」），
    /// 实际原生常数是 **0xFFFFFFFA**（shard_009 `0x14019EFD0` 实读：
    /// <c>((idx-6288)&amp;0xFFFFFFFA)!=0 ∨ idx==6293 ⇒ 非专属</c>）——bit0 与 bit2 都保留
    /// ⇒ 集 = {6288, 6289, 6292, 6293} 减 6293 = **{6288, 6289, 6292}**（与 S13 掩码一致）。</summary>
    public const int MithrilFragment = 6288;

    /// <summary>专属集第三件（<c>(6292-6288)&amp;0xFFFFFFFA == 0</c> 命中；E37 补）。</summary>
    public const int MithrilThird = 6292;

    /// <summary>专属集支排除项（<c>((idx - 6288) &amp; 0xFFFFFFFA) == 0</c> 命中 {6288,6289,6292,6293}，但原版显式排除 6293）。</summary>
    public const int MithrilExcluded = 6293;

    /// <summary>muun 支：idx ∈ 6649..6672（<c>(ushort)(idx - 6649) &lt;= 3</c>？—— **不是**：64 位视角是 u16 域，
    /// 真集 = 6649..6652；106 轮重仲裁，105 轮文档的「6649..6672」系同款视角误读，已订正）。</summary>
    public const int MuunRangeBase = 6649;

    /// <summary>muun 支：上限含端点（base+3）。</summary>
    public const int MuunRangeEnd = 6652;

    // ------------------------------------------------------------------
    //  静态安装点（FormulaTable.Install 同款）—— 供 EncodeAppearance15 / 解码器消费
    // ------------------------------------------------------------------

    /// <summary>当前安装的表；未装载 ⇒ <see cref="Empty"/>（全 -1 ⇒ 五触发只余非表依赖支）。</summary>
    public static MuunInfoTable Current { get; private set; } = Empty;

    /// <summary>安装/卸载（null ⇒ 回 <see cref="Empty"/>；台架 try/finally 隔离用）。</summary>
    public static void Install(MuunInfoTable? table) => Current = table ?? Empty;

    /// <summary>
    /// rec[260] 判定用的 544B 表视图（ItemGroup/KindA 两支数据源）。
    /// 未注入 ⇒ 空表 ⇒ 该两支恒不触发（与原版「表项未装载」门同形）；
    /// 宿主装载 Item.xml 后与 <see cref="Install"/> 一起注入（GameServerHost 同点接线）。
    /// </summary>
    public static ItemTable ItemTableView { get; private set; } = ItemTable.Empty;

    /// <summary>连同 544B 表视图一起安装（<paramref name="itemTable"/> 传 null ⇒ 回空表视图）。</summary>
    public static void InstallWithItemTable(MuunInfoTable? table, ItemTable? itemTable)
    {
        Install(table);
        ItemTableView = itemTable ?? ItemTable.Empty;
    }

    /// <summary>
    /// rec[260] 判据 —— 编码侧（<c>sub_140392DA0</c> 尾段）与解码侧（<c>sub_1403933B0</c> 首段镜像）
    /// 的**共享谓词**，取 rec[260] 当且仅当：
    /// ① 带选项（<paramref name="hasOptions"/>，<c>sub_14048C020</c>）∨
    /// ② 544B 表 ItemGroup==25（宠物书）∨
    /// ③ <c>sub_140379490</c>：ItemGroup==26 ∨ (ItemGroup==8 ∧ KindA==44) ∨ idx∈[6649,6652] ∨
    /// ④ <c>((idx-6288)&amp;0xFFFFFFFA)==0 ∧ idx≠6293</c>（= **{6288, 6289, 6292}**；2026-10-31 订正，
    /// 旧注「0xFFFA 只留 bit0」把 64 位常数读成了 16 位视图，E37）∨
    /// ⑤ ★ **muun 表命中**（<c>0 ≤ dword_149FDF2E8[14*idx] &lt; 11264</c> —— 装载器填过真值的条目；
    /// 未列物品 = -1 恒不触发，这正是 105 轮「普通物品恒 LABEL_7」的判据本体，
    /// 同时是 a2[5] 跳写 bits 的对偶条件）。
    /// 544B 表取 <see cref="ItemTableView"/>（未注入 ⇒ 空表 ⇒ ②③ 的表支恒不触发）。
    /// <para>★ 2026-10-12：<b>②③ 两支已委托给 <see cref="ItemTable"/> 的具名谓词</b>
    /// （<see cref="ItemTable.IsPentagramItem"/> = <c>sub_140379430</c> ·
    /// <see cref="ItemTable.IsPentagramJewel"/> = <c>sub_140379490</c>），因为它们同时是
    /// Lua 物品对象 <c>item:IsPentagramItem()</c> / <c>item:IsPentagramJewel()</c> 的方法本体
    /// —— 一手来源见 <c>docs/sol2总注册器_0x14002E120取证_2026-10-12.md</c> §四/§八。
    /// 委托前本类内联着同一判据的第二份实现，两处并存迟早分叉，故收拢为单一承载。</para>
    /// <para>⚠ <b>委托带来的两处口径变化（均为「更严 / 等价」，非行为回退）</b>：
    /// ① 新谓词多一道 <c>entry.Index &gt; 0x2BFF ⇒ false</c> 门（原内联版没有）——
    /// 但 <c>Find</c> 的登记标记本身就是「表项 +8（对象基）写回自身 ID」，已登记项恒满足该门 ⇒ 实际不触发；
    /// ② <c>IsPentagramJewel</c> 自带 <c>idx∈[6649,6652]</c> 顶层绕过支，与下方 <see cref="IsInMuunRange"/>
    /// <b>同域</b> ⇒ 后者自此对返回值不再有影响。<b>仍保留不删</b>：它是 ④⑤ 支既有形状的一部分，
    /// 删掉会让「muun 区段」这个概念在本类里失去承载点。</para>
    /// </summary>
    public bool TakesRec260(ushort itemIndex, bool hasOptions)
    {
        if (hasOptions)
        {
            return true;
        }

        if (ItemTableView.IsPentagramItem(itemIndex) || ItemTableView.IsPentagramJewel(itemIndex))
        {
            return true;                        // ②（IG25）∨ ③（IG26 ∨ IG8∧KindA44 ∨ 6649..6652）
        }

        return IsMithrilPair(itemIndex) || IsInMuunRange(itemIndex) || IsListed(itemIndex);
    }

    private static bool IsMithrilPair(ushort itemIndex) =>
        itemIndex is MithrilFragment or 6289 or MithrilThird;

    private static bool IsInMuunRange(ushort itemIndex) =>
        itemIndex >= MuunRangeBase && itemIndex <= MuunRangeEnd;
    // ------------------------------------------------------------------
    //  装载
    // ------------------------------------------------------------------

    /// <summary>装载器 strtol 语义（缺属性 = 0）。</summary>
    private static int ParseInt(string? token) => int.TryParse(token, out int v) ? v : 0;

    /// <summary>从文件加载；文件缺失 ⇒ 空表（全 -1）+ Warn。</summary>
    public static MuunInfoTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[MuunInfoTable] muun 表缺失（{path}）⇒ 全表保持未列态（-1）");
            return Empty;
        }

        try
        {
            MuunInfoTable table = Parse(File.ReadAllText(path));
            log?.Info($"[MuunInfoTable] 已加载 {path}：{table.Count} 条 muun 区段条目");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[MuunInfoTable] muun 表解析失败（{path}）：{exception.Message} ⇒ 全表保持未列态");
            return Empty;
        }
    }

    /// <summary>解析 MuunInfo.xml（MuunInfo/Info 节点 9 属性；越界条目计数并跳过）。</summary>
    public static MuunInfoTable Parse(string xmlContent)
    {
        var table = new MuunInfoTable();
        foreach (XElement info in XDocument.Parse(xmlContent).Root!.Elements("Info"))
        {
            int index = ParseInt(info.Attribute("Index")?.Value);
            if (index < 0 || index >= Capacity)
            {
                // 原版 "[MuunSystem][LoadInfo] error itemindex(%d) overflow" → JUMPOUT 中止装载。
                // 重写版聚合计数并继续（与 ItemTable.OverflowCount 同款登记偏差）。
                table.OverflowCount++;
                continue;
            }

            table._index[index] = index;
            table.Count++;
        }

        return table;
    }
}
