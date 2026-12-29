using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ★ 0x22 入包四前置的最后一件 —— <b>544B/项物品表（宽/高列）的数据源</b>。
/// 原版 = <c>CItemManager</c> 全局实例（对象基 <c>0x142C43B80</c>，表在 <c>+8</c> 即
/// <c>0x142C43B88</c>，<b>11264 项 × 544B</b>），由
/// <b><c>CItemManager::LoadXML</c>（<c>sub_14038AB20</c>，128KB 巨函数）</b>装载。
///
/// <para><b>一手证据链（2026-09-20，IDA :13338 + 伪码库 + 权威包对读）</b>：</para>
/// <list type="bullet">
/// <item><b>文件</b>：<c>GameServerInfo - Path.dat [PathInfo] Item=Item\item.xml</c>
/// （调用者 <c>sub_14043D8F0</c> L52-54 读配置拼路径后调 LoadXML）⇒ 权威包
/// <c>MUS2026/SERVER/Data/Item/Item.xml</c>（2.8 MB，22 节 / 4701 项）。
/// ★ <b>代别已定源（第二十八轮，总账 §41.3）</b>：该路径在盘上确实存在，且与
/// <c>S21/奇迹s21/MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026/Data/Item/Item.xml</c>
/// <b>逐字节全等</b>（2,804,045 B / sha <c>cda914f8392e</c>，全盘另有 download 一份同 sha）
/// ⇒ 本类的取证<b>从头就是 S21 代</b>，不像 Effect/CustomJewel 那样曾拿仓内 <c>reference/</c>
/// 的 S20.2-3 件兑「权威包」（⚠ 与「仓内 <c>reference/</c> 只有 S20 一棵树」这条挂账同源）。
/// ★ 仓内 <c>reference/</c> 那份 = 2,546,931 B / <c>f89d2aef35f6</c> = <b>21 节 / 4,341 项</b>。
/// ⚠ 但「S20 那一份」并非单一实体：S20.2-3 代内部实测有 <b>5 个不同 sha</b> ⇒ 代别引用要落到 sha。
/// ★ <b>两代之差不是宽高</b>（本轮全量比对）：共同 4,341 项的 Width/Height <b>逐条零差异</b>，
///   差的是 <b>S21 独有 360 项</b>（如主码 135 <c>Imperial Sword [S]</c> 1×4）
///   ⇒ 装错代的后果 = 那 360 个主码在 0x22 恒判「表查无此码 ⇒ 拒帧」，而表非空 ⇒ <b>比空表隐蔽</b>。</item>
/// <item><b>索引铁证</b>（装载器 L846→L877→L918→L954）：元素 <c>Section@Index</c>
/// 经 <c>n14_2 &lt;&lt; 9</c>（× <b>512</b>），加 <c>Item@Index</c> = 扁平 itemID；
/// 越界判据 <c>≥ 11264 / &gt; 0x2BFF</c> 报
/// <c>"CItemManager::LoadXML error itemindex overflow itemIndex:%d"</c>（日志串自报家门）。
/// 22 节 × 512 = 11264 与表容量 <b>逐位吻合</b>；经典物品对拍：Bless=7181（14×512+13）、
/// Soul=7182 —— 均与 MU 传统码位一致。</item>
/// <item><b>宽高写点</b>（装载器 L1073 / L1114）：<c>Width</c> 属性 → <c>v48[6]</c>、
/// <c>Height</c> → <c>v48[7]</c>。★ <b>2026-09-23 订正：实落 <c>+24</c> / <c>+28</c>，不是 <c>+32/+36</c></b>
/// —— 一手 store 位移直出（<c>mov [r15+18h]</c> / <c>mov [r15+1Ch]</c>，探针
/// <c>.ida-mcp/_probe_itemtable_offsets2.py</c>）；<c>+32</c> = <c>Serial</c>、<c>+36</c> = <c>Option</c>。
/// 原载「<c>i_66</c> = 表基+8 视角 ⇒ 实落 +32/+36」<b>是推定且推错了</b>：<c>i_66</c> 根本不是 IDA 全局名
/// （<c>get_name_ea_simple</c> 返回 <c>BADADDR</c>），而 <c>v48</c> 就是<b>数组基视角</b>的记录基
/// ⇒ <c>v48[6]</c> = <c>+24</c>。★ <b>「与消费侧 <c>sub_140391710</c> 的 <c>v5[8]/v5[9]</c> 双向吻合」这句
/// 仍未证实也未否证</b>：该函数读的确是 <c>[r13+0x20]/[r13+0x24]</c>（= <b>对象基</b>视角的宽高），
/// 但它全文<b>不引用任何表基址</b> ⇒ <c>r13</c> 是入参、其视角在本函数内不可判（挂账，见取证档 §9.4）。
/// 缺属性 ⇒ 写 <b>0</b>（L1083/L1467 默认分支）；缺 <c>Index</c> ⇒ 0（L887/L952）。</item>
/// <item><b>初始化器</b> <c>sub_140006510</c>：11264 项全清（名字区 <c>+44..+299</c>
/// memset 0x100）——静态全零/空，<b>纯运行时表</b>（与 CustomJewel 同族结论）。</item>
/// <item><b>交叉印证（CustomJewel）</b>：<c>CustomJewel.txt</c> 的 7671..7676 落在
/// Section 14 Item 503-508（Maple Leaf Box / Errtel Capsule 槽位，1×1/1×2）——一键端
/// 复用既有槽位、由 CustomJewel 的 ModelName 覆盖模型（"Jewel180"..），宽高即为入包尺寸。</item>
/// </list>
///
/// <para><b>★ 表项字段映射（2026-09-20 第十五轮一手取证，<c>CItemManager::LoadXML</c> = <c>sub_14038AB20</c>）</b>：
/// 装载器把表项<b>就地</b>构造在 <c>v49 = &amp;dword_142C43B88[136 * n11264]</c> 上（先 <c>sub_14038A9C0(v49)</c> 清空），
/// 故 <c>v49[N]</c> 即「表项 + <c>4N</c>」：</para>
/// <list type="bullet">
/// <item><c>+0</c> = 展平 itemID —— <c>*v49 = n11264</c>（= <c>Section@Index &lt;&lt; 9 | Item@Index</c>）；
/// ★ 这解释了消费侧的 <c>entry+0 &gt; 0x2BFF</c> 门 = 「该表项从未装载 / 索引非法」；</item>
/// <item><c>+4</c> = XML <c>ItemGroup</c>（<c>aItemgroup_0</c> 比较后 <c>v49[1] = strtol(...)</c>）；</item>
/// <item><c>+8</c> = XML <c>KindA</c>（<c>aKinda</c> 后 <c>v49[2]</c>；★ 附一个特例：<c>KindA == 71 ⇒ v49[86] = 0</c>）；</item>
/// <item><c>+12</c> = XML <c>KindB</c>（<c>aKindb</c> 后 <c>v49[3]</c>）；</item>
/// <item><c>+16</c> = XML <c>Slot</c>（<c>aSlot_6</c> 后 <c>v49[4]</c>）；</item>
/// <item><c>+24</c> / <c>+28</c> = <c>Width</c> / <c>Height</c>（★ 2026-09-23 订正，原载 <c>+32/+36</c>；见上条）；</item>
/// <item><c>+32</c> / <c>+36</c> = <c>Serial</c> / <c>Option</c>（★ 同轮一手位移直出）；</item>
/// <item><b><c>+312</c> = <c>MagicDamageRate</c></b>（★ 2026-09-23 新取；两个独立 <c>strcmp</c> 分支都写
/// <c>mov [r15+138h]</c>）—— 它就是槽记录 <c>+32</c> 的来源（<c>sub_14037A450</c>：
/// <c>*(_WORD *)(a1 + 32) = *((_WORD *)v14 + 156)</c>，<c>v14</c> 基址实测 = <c>dword_142C43B88</c>），
/// 也是第 38 轮那两个「故意不注册」的 <c>GetFormula*</c> 的乘数之一。
/// ★ <b>本类已载该列</b>（2026-09-23 第七十七轮订正：原写「⚠ 本类未载该列（加了就是零引用成员）
/// ⇒ 待耐久系数与有物旗一并实装时再加」—— **已失效**：第 66 轮起 <c>Parse</c> 真读
/// <c>MagicDamageRate</c> 属性，且 <c>ItemDurability</c> 的槽派生真消费它 ⇒ 不再是零引用成员。
/// 见 <c>docs/宠物结构翻案_obj0x498身份定案_2026-09-23.md</c> §五/§九。）</item>
/// <item><b><c>+480</c> = <c>SetOptionStatType</c></b>（★ 2026-11-02 第一百一十四轮一手取证；
/// 装载器 <c>sub_14038AB20</c> 的三个分支各写一条 <c>v48[120] = strtol(...)</c>、
/// <c>else ⇒ v48[120] = 0</c>；清场件 <c>sub_14038A9C0</c> 只把它当 qword 写 0）。
/// 权威包 <c>Data\Item\item.xml</c> 实测该属性出现 <b>3,053 次</b>，取值直方图
/// <c>6:1155 · 0:777 · 4:713 · 1:191 · 3:147 · 2:70</c> ⇒ 全部落在唯一读者
/// <c>sub_140457B80</c> 的 <c>switch (0..6)</c> 档位域内（列身份坐实，不是类比）。
/// ⚠ <b>空哨兵 −1 与「缺属性 ⇒ 0」在原生物面上同义</b>：<c>sub_140457B80</c> 的门是
/// <c>(u32)(v + 1) &gt; 1</c> ⇒ −1 与 0 都不加属性；本类按装载器口径把缺属性记 <b>0</b>，
/// 不冒认 −1（−1 只出现在 <c>sub_140457980</c> 自己的判据里）。</item>
/// <item>⚠ <b>两种基址视角并存、相差 8 字节</b>：本列表全部是<b>数组基</b> <c>0x142C43B88</c> 视角；
/// 而 <c>sub_140377D50</c> 用<b>对象基</b> <c>0x142C43B80</c>（其 <c>+8/+12/+16</c> dword 恰 = 数组基的
/// <c>+0/+4/+8</c>）⇒ <b>引用任何偏移前必须先说清是哪个视角</b>。这正是本仓 <c>+32/+36</c> 那条错账的成因。</item>
/// </list>
///
/// <para><b>本实装范围</b>：解析 0x22 入包所需的 <c>Width/Height</c>，加上第十五轮为「召唤类判据」
/// 而取证的 <c>ItemGroup/KindA/KindB/Slot</c>（见 <see cref="IsSummonClass"/>）；<c>Name</c> 供日志。
/// 544B 表的其余 30+ 列（Damage/Durability/职业位…）按「不伪造」原则**不碰**。</para>
/// <para>⚠ <b>0x22 成功路径接线仍有一件前置</b>：装载期网格重建（DS 选角回包已有物品如何占格）
/// 未取证 —— 见 <c>docs/入包网格系统取证_2026-09-20.md</c> §五。</para>
/// </summary>
internal sealed class ItemTable
{
    /// <summary>表容量 —— 装载器越界判据 <c>n11264 &gt;= 11264 ⇒ 溢出</c>（0x2C00）。</summary>
    public const int Capacity = 11264;

    /// <summary>物品主码上限（槽 +6，与物品族/宝石兜底链同域）。</summary>
    public const int ItemIndexMax = 0x2BFF;

    /// <summary>节步长 —— 装载器 <c>m_1 = n14_2 &lt;&lt; 9</c>（Section@Index × 512）。</summary>
    public const int SectionStride = 512;

    private readonly ItemEntry?[] _entries = new ItemEntry?[Capacity];

    /// <summary>空表 —— 物品表未装载/解析失败时的降级值（尺寸查询恒未命中）。</summary>
    public static ItemTable Empty { get; } = new();

    /// <summary>最近一次装载的表 —— 供无宿主引用的 pass（socket 选项码的 5 孔门）查询。</summary>
    internal static ItemTable Current { get; private set; } = Empty;
    internal static void Install(ItemTable? table) => Current = table ?? Empty;

    /// <summary>已登记条目数（原版以「表项 +8 写回自身 ID」为登记标记；空槽为 null）。</summary>
    public int Count { get; private set; }

    /// <summary>装载期被越界判据拒掉的条目数（原版逐条打 overflow 日志；重写版聚合计数）。</summary>
    public int OverflowCount { get; private set; }

    /// <summary>按扁平 itemID 查尺寸；未登记（含未装载/空槽）⇒ null。</summary>
    public ItemEntry? Find(ushort itemIndex) =>
        itemIndex < Capacity ? _entries[itemIndex] : null;

    /// <summary>按扁平 itemID 取宽高（0x22 入包的消费面）。</summary>
    public bool TryGetSize(ushort itemIndex, out int width, out int height)
    {
        ItemEntry? entry = Find(itemIndex);
        width = entry?.Width ?? 0;
        height = entry?.Height ?? 0;
        return entry is not null;
    }

    // ------------------------------------------------------------------
    //  召唤/坐骑类判据（2026-09-20 第十五轮）
    // ------------------------------------------------------------------

    /// <summary>召唤类第一支：<c>ItemGroup</c> 取值。</summary>
    public const int SummonItemGroup = 20;

    /// <summary>召唤类第一支：<c>KindA</c> 取值。</summary>
    public const int SummonKindA = 79;

    /// <summary>召唤类第二支：单靠 <c>KindA</c> 即成立。</summary>
    public const int MountKindA = 46;

    /// <summary>
    /// ★ <b>召唤/坐骑类判据</b> —— 原版 <c>sub_140377D50</c> 的两条接受分支（一手反汇编）：
    /// <code>
    /// if ( entry[+0] &gt; 0x2BFF || entry[+8] != 46 )        // KindA != 46
    ///     if ( entry[+0] &gt; 0x2BFF || entry[+4] != 20 || entry[+8] != 79 )   // ItemGroup != 20 || KindA != 79
    ///         return 0;                                  // 不合格
    /// </code>
    /// ⇒ 成立条件 = <c>KindA == 46</c> <b>或</b>（<c>ItemGroup == 20</c> 且 <c>KindA == 79</c>）；
    /// <c>entry[+0] &gt; 0x2BFF</c> 是「表项未装载 / 索引非法」门。
    ///
    /// <para>★ <b>真实数据验证（2026-09-20，权威包 Item.xml 实测）</b>：<c>ItemGroup=20 ∧ KindA=79</c>
    /// 恰好命中 <b>13 件</b>，且<b>全部是宠物坐骑</b> —— Leviathan · Tauros · Fierce Lion · Shining Tail ·
    /// Ullr · Phantasmal Steed · Ice Dragon（各含 <c>[Rare]</c> 变体，Section 20 内 Index 51-484）。
    /// <c>KindA=46</c> 另有 10 件。⇒ 该门**不是死码**，语义确为「召唤类」。</para>
    ///
    /// <para>★ **调用方状态（第二十五轮回改）**：本判据**已在生产被调用** ——
    /// <c>GameServerHost.HandleItemEffectToggle</c> 的门① 就是它（`ApplyEffectToggle` 内
    /// <c>if (!_itemTable.IsSummonClass(itemIndex))</c>）。原注释「当前无生产调用方 ⇒ 本条不是
    /// 「已实装」」自第十九轮起即已过期（代码地图 §十 第二十一轮列为「注释与实现相反」②，本轮回改）；
    /// 该处判决已由总账 §三十二.3 承载，当时只回改了文档、漏回了代码。</para>
    /// <para>⚠ 仍然成立的一半：三元组**激活侧**（子码 254）与 6B 通知帧的发送决策另需
    /// <c>record+248</c> 旗标与需求属性门，那两扇门仍未建模（总账 §二十八.2 / §三十）。</para>
    /// </summary>
    public bool IsSummonClass(ushort itemIndex)
    {
        ItemEntry? found = Find(itemIndex);
        if (found is not ItemEntry entry)
        {
            return false;                       // 未装载 ⇒ 原版同形：不合格
        }

        if (entry.Index > ItemIndexMax)
        {
            return false;                       // 原版 entry[+0] > 0x2BFF ⇒ 不合格
        }

        return entry.KindA == MountKindA
            || (entry.ItemGroup == SummonItemGroup && entry.KindA == SummonKindA);
    }

    // ------------------------------------------------------------------
    //  五角星（Pentagram）族判据 —— Lua 物品对象的两个方法本体
    //  一手来源：sol2 总注册器 sub_14002E120 的 v100(GameItem) 段
    //  ⇒ 见 docs/sol2总注册器_0x14002E120取证_2026-10-12.md §四/§八
    // ------------------------------------------------------------------

    /// <summary>
    /// 五角星物品：<c>ItemGroup</c> 取值。
    /// <para>★ 2026-10-12 自 <c>MuunInfoTable.PetBookItemGroup</c> 迁入（该处已成零引用孤儿）。
    /// 原取证注记随迁：<b>宠物书/精灵书支</b> —— QianYu 实测 <c>ItemGroup == 25</c> 命中
    /// Muren's Book 等（instruction 书）<b>25 件</b>。</para>
    /// <para>★ 名义订正：一手名取 <b>Pentagram</b>（判定它的函数就叫 <c>IsPentagramItem</c> =
    /// <c>sub_140379430</c>，见 <c>docs/sol2总注册器_0x14002E120取证_2026-10-12.md</c> §四）；
    /// 「宠物书」是本仓早先按 rec[260] 取证给的用途名。<b>两者不矛盾</b>：同一个 ItemGroup 值
    /// 在 <c>TakesRec260</c> 里服务「取 rec[260]」、在 Lua 物品对象里服务「是不是五角星物品」。</para>
    /// </summary>
    public const int PentagramItemGroup = 25;

    /// <summary>
    /// 五角星宝石第一支：<c>ItemGroup</c> 取值。
    /// ★ 自 <c>MuunInfoTable.PetItemGroup</c> 迁入；原注记：<b>精灵书支</b> —— Errtel 精灵 <b>12 件</b>。
    /// </summary>
    public const int PentagramJewelItemGroup = 26;

    /// <summary>
    /// 五角星宝石第二支：<c>ItemGroup</c> 取值（与 <see cref="PentagramJewelAltKindA"/> 联判）。
    /// ★ 自 <c>MuunInfoTable.WingItemGroup</c> 迁入；原注记：<b>翼/翅膀支</b>。
    /// </summary>
    public const int PentagramJewelAltItemGroup = 8;

    /// <summary>
    /// 五角星宝石第二支：<c>KindA</c> 取值。★ 自 <c>MuunInfoTable.WingKindA</c> 迁入。
    /// </summary>
    public const int PentagramJewelAltKindA = 44;

    /// <summary>
    /// <b><c>IsPentagramItem</c></b> —— 原版 <c>sub_140379430</c>（一手伪码，
    /// <c>ida_pseudo/GameServer_pseudo/shard_017.json</c>）：
    /// <code>
    /// n = *(__int16 *)(a1 + 6);                       // 槽 +6 = m_Index
    /// return (unsigned __int16)n &lt;= 0x2BFF
    ///     &amp;&amp; (unsigned)i_66[136 * n] &lt;= 0x2BFF        // 544B 表 +0（数组基视角）
    ///     &amp;&amp; i_66[136 * n + 1] == 25;                 // 544B 表 +4 = ItemGroup
    /// </code>
    /// 外层 <c>idx &lt;= 0x2BFF</c> 已被 <see cref="Find"/> 的 <c>itemIndex &lt; Capacity</c> 吸收
    /// （<c>Capacity = 11264 = 0x2C00</c>）；内层 <c>表+0</c> 门即 <see cref="IsSummonClass"/> 同款
    /// 「表项未装载 / 索引非法」门。
    /// </summary>
    public bool IsPentagramItem(ushort itemIndex)
    {
        ItemEntry? found = Find(itemIndex);
        if (found is not ItemEntry entry)
        {
            return false;                       // 未装载 ⇒ 原版同形：不合格
        }

        if (entry.Index > ItemIndexMax)
        {
            return false;                       // 原版 表[+0] > 0x2BFF ⇒ 不合格
        }

        return entry.ItemGroup == PentagramItemGroup;
    }

    /// <summary>
    /// <b><c>IsPentagramJewel</c></b> —— 原版 <c>sub_140379490</c>（一手伪码，<c>shard_017</c>）：
    /// <code>
    /// n = *(__int16 *)(a1 + 6);
    /// result = (unsigned __int16)n &lt;= 0x2BFF
    ///       &amp;&amp; ( (unsigned)rec[+0] &lt;= 0x2BFF &amp;&amp; rec[+4] == 26
    ///          || ((unsigned)rec[+0] &lt;= 0x2BFF &amp;&amp; rec[+4] == 8 &amp;&amp; rec[+8] == 44) )
    ///       || (unsigned __int16)(n - 6649) &lt;= 3;      // ★ 此支**绕过所有门**
    /// </code>
    /// ★ 伪码用 <c>(&amp;off_142C43B80)[68*n+1]</c> 的 LODWORD/HIDWORD（<b>对象基</b>视角，表在 <c>+8</c>），
    /// 还原后与 <see cref="IsPentagramItem"/> 的 <c>i_66[136*n+k]</c>（<b>数组基</b>视角）读的是<b>同一组字段</b>：
    /// 数组基 <c>+0</c> 展平 itemID · <c>+4</c> ItemGroup · <c>+8</c> KindA。视角纪律见本文件头。
    /// <para>★ 末支 <c>idx∈[6649,6652]</c>（= <see cref="MuunInfoTable.MuunRangeBase"/>..<see cref="MuunInfoTable.MuunRangeEnd"/>）
    /// 是**顶层 OR**，表未装载也成立 ⇒ 必须放在 <see cref="Find"/> 之前判，否则空表下会漏。</para>
    /// </summary>
    public bool IsPentagramJewel(ushort itemIndex)
    {
        // ★ 绕过支先行：与表状态无关（一手伪码里它是顶层 OR 的右操作数）
        if (itemIndex >= MuunInfoTable.MuunRangeBase && itemIndex <= MuunInfoTable.MuunRangeEnd)
        {
            return true;
        }

        ItemEntry? found = Find(itemIndex);
        if (found is not ItemEntry entry)
        {
            return false;                       // 未装载 ⇒ 原版同形：不合格
        }

        if (entry.Index > ItemIndexMax)
        {
            return false;                       // 原版 表[+0] > 0x2BFF ⇒ 不合格
        }

        return entry.ItemGroup == PentagramJewelItemGroup
            || (entry.ItemGroup == PentagramJewelAltItemGroup && entry.KindA == PentagramJewelAltKindA);
    }

    // ------------------------------------------------------------------
    //  ★ 2026-10-16「类①八件」之三 —— 544B 表类判据（Lua GameItem 方法本体）
    //  一手来源：原版 sub_140379730 / sub_140379F20 / sub_14037A020（逐个伪码 + 反汇编）
    //  ⚠ 这三件**不在离线伪码库**：库是 2026-09-05 的快照，当时它们还不是函数
    //    （后来经递归下降 / 注册器分析补上）⇒ 本仓另行取证后实装。
    //    取证档 = .ida-mcp/_tp/类①八件定名与原版实现_2026-10-16.md
    //  ⚠ 注册名取自 gs_sol2_registrar.tsv 的 v100(GameItem) 段；**活脚本零调用**
    //    ⇒ 属「面的余量」而非缺口，与 IsSummonClass 那条「调用方状态」注记同一口径。
    //  ⚠ 位图**不许手算**（本仓取证档初版手算错两张位图的教训）—— 三个掩码的位展开
    //    见取证档，此处只存**原版字面量**。
    // ------------------------------------------------------------------

    /// <summary><c>IsMasteryItem</c> 的 <c>ItemGroup</c> 位图（原版字面量 <c>0x8000020804C000</c>）。</summary>
    private const ulong MasteryItemGroupMask = 0x8000020804C000UL;

    /// <summary><c>IsMasteryItem</c> 的 <c>ItemGroup</c> 上界（原版 <c>(unsigned)ItemGroup &lt;= 0x37</c>）。</summary>
    private const uint MasteryItemGroupMax = 0x37;

    /// <summary><c>IsArtifact</c> 的 <c>ItemGroup</c> 取值（原版 <c>== 28</c>）。</summary>
    private const int ArtifactItemGroup = 28;

    /// <summary><c>IsEquipamentFlagItem</c> 的 <c>ItemGroup</c> 低字节取值（原版 <c>(u8)… == 22</c>）。</summary>
    private const int EquipamentFlagItemGroupLowByte = 22;

    /// <summary>
    /// <b><c>IsMasteryItem</c></b> —— 原版 <c>sub_140379730</c>（65 B，<b>不在伪码库</b>）：
    /// <code>
    /// v1 = *(__int16 *)(a1 + 6);                                   // 槽 +6 = m_Index
    /// if ( (unsigned __int16)v1 &lt;= 0x2BFFu
    ///   &amp;&amp; (unsigned int)dword_142C43B88[136 * v1] &lt;= 0x2BFF )      // 表项 +0
    /// {
    ///   v2 = (unsigned int)dword_142C43B88[136 * v1 + 1];          // 表项 +4 = ItemGroup
    ///   if ( (unsigned int)v2 &lt;= 0x37 &amp;&amp; _bittest64(&amp;0x8000020804C000, v2) )
    ///       return true;
    /// }
    /// return false;
    /// </code>
    /// 外层 <c>idx &lt;= 0x2BFF</c> 已被 <see cref="Find"/> 的 <c>itemIndex &lt; Capacity</c> 吸收
    /// （与 <see cref="IsPentagramItem"/> 同一条纪律）。
    /// </summary>
    public bool IsMasteryItem(ushort itemIndex)
    {
        ItemEntry? found = Find(itemIndex);
        if (found is not ItemEntry entry)
        {
            return false;                       // 未装载 ⇒ 原版同形：不合格
        }

        if (entry.Index > ItemIndexMax)
        {
            return false;                       // 原版 表[+0] > 0x2BFF ⇒ 不合格
        }

        // ★ 无符号比较：原版是 `(unsigned int)v2 <= 0x37`；C# 的 int 若为负会**通过**有符号比较
        //   ⇒ 必须转 uint，否则负 ItemGroup 会被误判进位图分支（位移计数还会被 C# 掩成 & 63）。
        // ⚠★ 变异检查实测（2026-10-16，靶点 `M2-IsMasteryItem-去掉无符号转换`）判 **GREEN（没咬住）**，
        //   机理**已查明并登记**（不是漏测）：C# 里 `int <= uint` 会双双提升为 **long 有符号比较**
        //   ⇒ `-1 <= 55` 为真（与原版 `(unsigned)0xFFFFFFFF <= 0x37` 为假相反）；但紧接着的
        //   `MasteryItemGroupMask >> -1` 被 C# 掩成 `>> 63`，而本掩码 **bit63 = 0** ⇒ 仍得 0
        //   ⇒ 仍返回 false ⇒ **两条写法在本掩码下同结果、不可区分**。要区分须掩码 bit63 = 1，
        //   而掩码是**原版字面量**、不能改。
        //   ⇒ 该 `(uint)` 属「**不可观测的忠实性细节**」：保留它是因为它照抄原版语义，
        //     而非因为它当前能被断言区分（同型 GREEN 登记见代码地图 §四-52）。
        return IsMasteryGroup(entry.ItemGroup);
    }

    /// <summary>
    /// <see cref="IsMasteryItem"/> 的<b>表项视角</b>本体 —— 同一份原版字面量。
    /// 之所以单独开一个静态口：<c>sub_140457980</c>（<see cref="SetItemOptionLevel"/>）拿着
    /// 表项指针<b>内联</b>展开的是同一条判据，不经 <c>sub_140379730</c>。
    /// </summary>
    internal static bool IsMasteryGroup(int itemGroup) =>
        (uint)itemGroup <= MasteryItemGroupMax
        && ((MasteryItemGroupMask >> itemGroup) & 1UL) != 0UL;

    /// <summary>
    /// <b><c>IsArtifact</c></b> —— 原版 <c>sub_140379F20</c>（54 B，<b>不在伪码库</b>）：
    /// <code>
    /// v1 = *(__int16 *)(a1 + 6);
    /// return (unsigned __int16)v1 &lt;= 0x2BFFu
    ///     &amp;&amp; (unsigned int)dword_142C43B88[136 * v1] &lt;= 0x2BFF
    ///     &amp;&amp; dword_142C43B88[136 * v1 + 1] == 28;
    /// </code>
    /// </summary>
    public bool IsArtifact(ushort itemIndex)
    {
        ItemEntry? found = Find(itemIndex);
        if (found is not ItemEntry entry)
        {
            return false;
        }

        if (entry.Index > ItemIndexMax)
        {
            return false;
        }

        return entry.ItemGroup == ArtifactItemGroup;
    }

    /// <summary>
    /// <b><c>IsEquipamentFlagItem</c></b> —— 原版 <c>sub_14037A020</c>（52 B，<b>不在伪码库</b>）：
    /// <code>
    /// v1 = *(__int16 *)(a1 + 6);
    /// return (unsigned __int16)v1 &lt;= 0x2BFFu
    ///     &amp;&amp; (unsigned int)dword_142C43B88[136 * v1] &lt;= 0x2BFF
    ///     &amp;&amp; (unsigned __int8)dword_142C43B88[136 * v1 + 1] == 22;   // ★ 只比**低字节**
    /// </code>
    /// ⚠ 原版注册名拼作 <c>IsEquipamentFlagItem</c>（厂商侧拼写，少一个 <c>t</c>）—— <b>照抄不改</b>，
    /// 因为 Lua 侧按这个名字调。
    /// </summary>
    public bool IsEquipamentFlagItem(ushort itemIndex)
    {
        ItemEntry? found = Find(itemIndex);
        if (found is not ItemEntry entry)
        {
            return false;
        }

        if (entry.Index > ItemIndexMax)
        {
            return false;
        }

        return (entry.ItemGroup & 0xFF) == EquipamentFlagItemGroupLowByte;
    }

    // ------------------------------------------------------------------
    //  装载（Item.xml；格式对齐 CItemManager::LoadXML 的属性集子集）
    // ------------------------------------------------------------------

    /// <summary>从文件加载；文件缺失/解析失败时返回<b>空表</b>并告警
    /// （原版对坏 XML 是致命路径；重写版按安全默认降级 —— 与 CustomJewelTable 同款登记偏差）。</summary>
    public static ItemTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[ItemTable] 物品表缺失（{path}）⇒ 尺寸查询恒未命中（0x22 入包将恒拒）");
            return new ItemTable();
        }

        try
        {
            ItemTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[ItemTable] 已加载 {path}：{table.Count} 项" +
                (table.OverflowCount > 0 ? $"（{table.OverflowCount} 项 index 溢出被拒）" : ""));
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[ItemTable] 解析失败（{path}）：{exception.Message} ⇒ 空表");
            return new ItemTable();
        }
    }

    /// <summary>
    /// 解析 Item.xml 内容：<c>&lt;ItemList&gt; → &lt;Section Index&gt; → &lt;Item Index Width Height Name/&gt;</c>。
    /// 缺 <c>Index</c>/<c>Width</c>/<c>Height</c> ⇒ 0（装载器默认分支）；后写覆盖先写（表写语义）。
    ///
    /// <para>★ 2026-09-20 第十五轮：按表项映射表补取 <c>ItemGroup</c>（+4）· <c>KindA</c>（+8）·
    /// <c>KindB</c>（+12）· <c>Slot</c>（+16）—— 缺属性同样 ⇒ 0（装载器对每个属性都有 LABEL_xx 的
    /// 「取不到 ⇒ 写 0」分支）。</para>
    /// </summary>
    public static ItemTable Parse(string xmlContent)
    {
        var table = new ItemTable();
        foreach (XElement section in XDocument.Parse(xmlContent).Root!.Elements("Section"))
        {
            int sectionBase = ParseInt(section.Attribute("Index")?.Value) << 9;
            foreach (XElement item in section.Elements("Item"))
            {
                int id = sectionBase + ParseInt(item.Attribute("Index")?.Value);
                if (id < 0 || id > ItemIndexMax)
                {
                    // 原版：LoadXML error itemindex overflow（逐条日志 + 跳过该条）。
                    table.OverflowCount++;
                    continue;
                }

                var entry = new ItemEntry(
                    Index: id,
                    ItemGroup: ParseInt(item.Attribute("ItemGroup")?.Value),
                    KindA: ParseInt(item.Attribute("KindA")?.Value),
                    KindB: ParseInt(item.Attribute("KindB")?.Value),
                    Slot: ParseInt(item.Attribute("Slot")?.Value),
                    Level: ParseInt(item.Attribute("Level")?.Value),
                    Width: ParseInt(item.Attribute("Width")?.Value),
                    Height: ParseInt(item.Attribute("Height")?.Value),
                    DamageMin: ParseInt(item.Attribute("DamageMin")?.Value),
                    DamageMax: ParseInt(item.Attribute("DamageMax")?.Value),
                    MagicDamageRate: ParseInt(item.Attribute("MagicDamageRate")?.Value),
                    Defense: ParseInt(item.Attribute("Defense")?.Value),
                    DefenseSuccessRate: ParseInt(item.Attribute("DefenseSuccessRate")?.Value),
                    Durability: ParseInt(item.Attribute("Durability")?.Value),
                    ItemOverlap: ParseInt(item.Attribute("ItemOverlap")?.Value),
                    // ★ 第一百二十五轮（0x34 修理实装刀）：计价三列 —— 第 124 轮列映射
                    //   v48[88]=Value（= 表项 +352，slot+136 基准价源）· v48[89]=BuyMoney（+356）·
                    //   v48[127]=Repair（+508，修理旗）。缺属性 ⇒ 0（装载器默认分支）。
                    Value: ParseInt(item.Attribute("Value")?.Value),
                    BuyMoney: ParseInt(item.Attribute("BuyMoney")?.Value),
                    Repair: ParseInt(item.Attribute("Repair")?.Value),
                    Name: item.Attribute("Name")?.Value ?? "",
                    TwoHand: ParseInt(item.Attribute("TwoHand")?.Value),
                    // ★ 0x24 交易白名单源：原版 sub_140390BE0 判 544B 表 +488（i_66[136*n+122]）== 1。
                    //   Item.xml 的 Transaction 列在同一血统里就是「可交易」：普通装备为 1，
                    //   [Bound] 系列为 0（权威包实测）。列顺序映射未逐字节取证 ⇒ 按语义列装载并登记。
                    Transaction: ParseInt(item.Attribute("Transaction")?.Value),
                    // ★ G-02 普通掉落：候选池的入池门。原版 sub_1403D8AC0 读物品表 +40，
                    //   装载器 sub_14038AB20 的 `v49[10] = Item.xml@Drop`（+40 = 4*10）；
                    //   与 +300 的 Level（`v49[75]`）一起决定注册进哪七个等级桶。
                    Drop: ParseInt(item.Attribute("Drop")?.Value),
                    // ★ 第一百一十四轮：套装属性归属列 —— 装载器 sub_14038AB20 的
                    //   `v48[120] = strtol(...)`（表项 +480），三个分支都比 XML 属性
                    //   SetOptionStatType；缺属性 ⇒ 0（与空哨兵 -1 在 sub_140457B80 的
                    //   `(v+1) > 1` 门下同为「不加属性」）。R178 落生产者、R179 落消费者（重算 pass#1）。
                    SetOptionStatType: ParseInt(item.Attribute("SetOptionStatType")?.Value),
                    RequireLevel: ParseInt(item.Attribute("RequireLevel")?.Value),
                    RequireStrength: ParseInt(item.Attribute("RequireStrength")?.Value),
                    RequireDexterity: ParseInt(item.Attribute("RequireDexterity")?.Value),
                    RequireVitality: ParseInt(item.Attribute("RequireVitality")?.Value),
                    RequireEnergy: ParseInt(item.Attribute("RequireEnergy")?.Value),
                    RequireLeadership: ParseInt(item.Attribute("RequireLeadership")?.Value),
                    ClassFlags: ParseClassFlags(item),
                    Skill: ParseInt(item.Attribute("Skill")?.Value));
                if (table._entries[id] is null)
                {
                    table.Count++;
                }

                table._entries[id] = entry;
            }
        }

        return table;
    }

    /// <summary>
    /// Item.xml 的 16 职业列顺序（与 <c>sess+180</c> 的 Class 索引一致）。
    /// <para>★ <b>2026-10-28 订正（原序 KM/LM 对调，真缺陷）</b>：本数组此前写作
    /// <c>… GC LM KM IK …</c>，而职业下标的权威源是 <c>sub_1404B5130</c>
    /// （<c>shard_018.json:0x1404b5130</c>）的 case 表 = <c>… case 11: "KM" · case 12: "LM" …</c>，
    /// 且 <c>Data/Item/Item.xml</c> 自己的属性书写序也是 <c>… GC KM LM IK …</c>（实测 4701 件全同序）
    /// ⇒ 旧序把两列<b>对调</b>装进了数组，而消费侧 <c>ItemMoveExecutor.cs:378</c> 是
    /// <c>flags[attrs.Class]</c>（Class 11 = KM、12 = LM）⇒ KM 与 LM 的装备职业门互相串。
    /// 影响面实测：Item.xml 里 <b>344 / 4701</b> 件的 <c>KM</c> 与 <c>LM</c> 取值不同
    /// （如 Index 0..5 皆 <c>KM="1" LM="0"</c>）⇒ 这 344 件对 KM/LM 两职业的准入判定此前是反的。</para>
    /// </summary>
    private static readonly string[] ClassFlagNames =
    [
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL",
        "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS",
    ];

    /// <summary>装载器 strtol 语义的十进制子集（权威包全为十进制；缺属性 = 0）。</summary>
    private static int ParseInt(string? token) =>
        int.TryParse(token, out int value) ? value : 0;

    private static int[] ParseClassFlags(XElement item)
    {
        var flags = new int[ClassFlagNames.Length];
        for (int i = 0; i < flags.Length; i++)
        {
            flags[i] = ParseInt(item.Attribute(ClassFlagNames[i])?.Value);
        }

        return flags;
    }
}

/// <summary>
/// 544B 表项 —— 本实装只保留**已一手取证**的几列（偏移均相对表项基址，
/// 完整映射表见 <see cref="ItemTable"/> 类文档）。
/// ★ 第六十六轮补 <c>MagicDamageRate/Durability/ItemOverlap</c> 与消费缩放四列
/// （GetFormula* 实装刀；ItemOverlap = 表 <c>+512</c>，strcmp→store 一手）。
/// </summary>
/// <param name="Index">表项 <c>+0</c>：展平 itemID（装载器 <c>*v49 = n11264</c>）。</param>
/// <param name="ItemGroup">表项 <c>+4</c>：XML <c>ItemGroup</c>。</param>
/// <param name="KindA">表项 <c>+8</c>：XML <c>KindA</c>。</param>
/// <param name="KindB">表项 <c>+12</c>：XML <c>KindB</c>。</param>
/// <param name="Slot">表项 <c>+16</c>：XML <c>Slot</c>。</param>
/// <param name="Level">表项 <c>+300</c>：XML <c>Level</c>（+32 调整链除数）。</param>
/// <param name="Width">表项 <c>+24</c>：XML <c>Width</c>（入包占格宽）。</param>
/// <param name="Height">表项 <c>+28</c>：XML <c>Height</c>（入包占格高）。</param>
/// <param name="DamageMin">表项 <c>+304</c>：XML <c>DamageMin</c>。</param>
/// <param name="DamageMax">表项 <c>+308</c>：XML <c>DamageMax</c>。</param>
/// <param name="MagicDamageRate">表项 <c>+312</c>：XML <c>MagicDamageRate</c>。</param>
/// <param name="Defense">表项 <c>+320</c>：XML <c>Defense</c>。</param>
/// <param name="DefenseSuccessRate">表项 <c>+332</c>：XML <c>DefenseSuccessRate</c>。</param>
/// <param name="Durability">表项 <c>+344</c>：XML <c>Durability</c>（X 的底值）。</param>
/// <param name="ItemOverlap">表项 <c>+512</c>：XML <c>ItemOverlap</c>（&gt;0 ⇒ X 早退 1）。</param>
/// <param name="Value">表项 <c>+352</c>（dword 视图 <c>v48[88]</c>）：XML <c>Value</c>
/// —— <c>sub_14037D100</c> 由此写槽 <c>+136</c> 基准价（§八.2）。</param>
/// <param name="BuyMoney">表项 <c>+356</c>（<c>v48[89]</c>）：XML <c>BuyMoney</c>。</param>
/// <param name="Repair">表项 <c>+508</c>（<c>v48[127]</c>）：XML <c>Repair</c>（修理旗）。</param>
/// <param name="Name">XML <c>Name</c>，仅日志用途。</param>
/// <param name="TwoHand">XML <c>TwoHand</c>：<c>sub_140390730</c> 的双手武器门。</param>
/// <param name="RequireLevel">XML <c>RequireLevel</c>：<c>sub_140390730</c> 的等级门（Level+MasterLevel）。</param>
/// <param name="RequireStrength">XML <c>RequireStrength</c>：五维门（Base+Add）。</param>
/// <param name="RequireDexterity">XML <c>RequireDexterity</c>：五维门（Base+Add）。</param>
/// <param name="RequireVitality">XML <c>RequireVitality</c>：五维门（Base+Add）。</param>
/// <param name="RequireEnergy">XML <c>RequireEnergy</c>：五维门（Base+Add）。</param>
/// <param name="RequireLeadership">XML <c>RequireLeadership</c>：五维门（Base+Add）。</param>
/// <param name="ClassFlags">16 职业列（XML <c>DW DK FE MG DL SU RF GL RW SL GC KM LM IK AL CS</c>，
/// 序 = <c>sub_1404B5130</c> 的 case 表 ⇒ 下标 11 = KM、12 = LM）：
/// <c>sub_140390730</c> 按 <c>Class</c> 取列，0=该职业禁用，<c>ChangeUp+1</c> 为最低职业段。</param>
internal readonly record struct ItemEntry(
    int Index,
    int ItemGroup,
    int KindA,
    int KindB,
    int Slot,
    int Level,
    int Width,
    int Height,
    int DamageMin,
    int DamageMax,
    int MagicDamageRate,
    int Defense,
    int DefenseSuccessRate,
    int Durability,
    int ItemOverlap,
    int Value,
    int BuyMoney,
    int Repair,
    string Name,
    int TwoHand = 0,
    int Transaction = 0,
    int Drop = 0,
    /// <summary>表项 <c>+480</c>（dword 视图 <c>v48[120]</c>）：XML <c>SetOptionStatType</c>
    /// —— 套装属性归属档位。一手取证的读者 <c>sub_140457B80</c>（[SetItemOption][CalcSetItemStat]）
    /// 的门与分支：<c>0</c> 与 <c>-1</c> ⇒ 不加；<c>1</c>→镜像 dword[70] · <c>2</c>→[71] ·
    /// <c>4</c>→[72] · <c>3</c>→[73] · <c>5</c>→[74] · <c>6</c>→[70..73] 四路 SIMD 同加<b>且</b> [74]
    /// （★ <c>3</c> 与 <c>4</c> 的偏移是<b>互换</b>的，原版跳表实落点，照抄）；
    /// 其余 ⇒ 日志 <c>Option Attr Unk</c>。加的是槽 <c>+227</c>（为 0 时兜底
    /// <c>5 * ((槽+226 &gt;&gt; 2) &amp; 3)</c>）。生产者 = <see cref="SetItemOptionLevel"/>（R178）、
    /// 消费者 = 重算 pass#1 <see cref="SetItemStatApply"/>（R179），两者都由<b>反汇编</b>重取后落码
    /// ⇒ 本列现在是完整链路（线上可见于 52B 重算通知帧的 <c>[6+4i]</c>）；
    /// 套装<b>追加</b>腿 <c>sub_140457FA0</c>（pass#3）仍开，见总账 G-43。</summary>
    int SetOptionStatType = 0,
    int RequireLevel = 0,
    int RequireStrength = 0,
    int RequireDexterity = 0,
    int RequireVitality = 0,
    int RequireEnergy = 0,
    int RequireLeadership = 0,
    int[]? ClassFlags = null,
    /// <summary>表项 <c>+20</c>（<c>v48[5]</c>）：XML <c>Skill</c> —— S21 里兼作选项 0 的
    /// 类型覆盖（<c>sub_14037A450</c>：非 0 覆盖槽 <c>+46</c>；66 ⇒ 类型 0 且 <c>+224 = 1</c>）。</summary>
    int Skill = 0)
{
    /// <summary>
    /// 可交易 —— 原版 <c>sub_140390BE0</c> 的 544B 表 <c>+488 == 1</c> 门。
    /// 本仓以 Item.xml <c>Transaction</c> 列为源（普通装备 1 / <c>[Bound]</c> 0，权威包实测）。
    /// </summary>
    public bool IsTradeable => Transaction == 1;

    /// <summary>
    /// 可进怪物普通掉落候选池 —— 原版 <c>sub_1403D8AC0</c> 的 <c>物品表 +40 != 0</c> 门
    /// （装载器 <c>sub_14038AB20</c>：<c>v49[10] = Item.xml@Drop</c>）。
    /// </summary>
    public bool IsDroppable => Drop != 0;
}
