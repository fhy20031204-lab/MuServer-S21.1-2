namespace MuServer.GameServer;

/// <summary>Manager 登记面的一条记录（原版记录 <b>32136 B</b> 的头部 + 袋内容挂点）。
///
/// <para><b>一手依据</b>：<c>ida_pseudo/GameServer_pseudo/shard_015.json</c> 键 <c>0x140388970</c>
/// = <c>sub_140388970</c>（EventItemBagManager 装载器）。记录步长 32136 B 由
/// <c>sub_14043D440</c> 的 <c>v5 = 32136LL * n0x3E7</c> 直证；<c>v10 = &amp;off_140D652C0[4017 * idx + 1]</c>
/// 把「已登记」字节写在记录首字节（<c>*(_BYTE *)v10 = 1</c>，扫描侧
/// <c>LOBYTE((&amp;off_140D652C0)[v5 / 8 + 1])</c> 读的正是它）。</para>
///
/// <para>字段写入序（伪码逐句）：<c>+12</c> Index（<c>*((_DWORD *)v10 + 1)</c>）·
/// <c>+16</c> ItemIndex · <c>+20</c> ItemLevel · <c>+24</c> MonsterClass ·
/// <c>+28</c> SpecialValue；行末 <c>end</c> 由逐字节比较 <c>aEnd_68</c> 终止。</para>
/// </summary>
internal sealed class EventBagManagerRecord
{
    /// <summary>Index（0..999；原版 <c>&gt; 0x3E7</c> 致命）。</summary>
    public int Index { get; init; }

    /// <summary>ItemIndex 列；<c>*</c> ⇒ −1。</summary>
    public int ItemIndex { get; init; }

    /// <summary>ItemLevel 列；<c>*</c> ⇒ −1。</summary>
    public int ItemLevel { get; init; }

    /// <summary>MonsterClass 列；<c>*</c> ⇒ −1（原版 <c>if (n0x7D0 != -1)</c> 直证）。</summary>
    public int MonsterClass { get; init; }

    /// <summary>SpecialValue 列；<c>*</c> ⇒ −1（原版 <c>if (n0x63 != -1)</c> 直证）。</summary>
    public int SpecialValue { get; init; }

    /// <summary>行尾注释（第 6 个 token 起的原文；原版 MemScript 只取前 5 个 token 作数，
    /// 余下部分落在记录的注释区 —— 本仓按空白重连，文本等价）。</summary>
    public string Comment { get; init; } = string.Empty;

    /// <summary>已登记标志（原版记录首字节；未登记的下标不装目录件）。</summary>
    public bool Registered { get; init; }

    /// <summary>该记录上挂的袋（<c>sub_14037F690</c> 把袋内容写进同一记录；
    /// 目录里没有对应件时为 null）。</summary>
    public EventItemBag? Bag { get; set; }
}

/// <summary>单袋 XML 的 <c>&lt;BagConfig&gt;</c> + <c>&lt;BagItems&gt;</c> 结果。</summary>
internal sealed class EventItemBag
{
    /// <summary>sub_1403824A0 owns this alternate reward schema; classic selection must not consume it.</summary>
    public bool HasExtendedConfiguration { get; init; }

    /// <summary>
    /// <c>&lt;BagConfigEx&gt;</c> 的 Config 记录（文档序）。原版把整批挂在袋记录 <c>+32088</c> 起的一个
    /// vector 上（<b>3704 B/条</b>；<c>+32080</c> 那 8 B 是 Ex 结构自己的头，用途本轮未取证），
    /// 运行期分派判据是 <c>begin != end</c>
    /// （<c>sub_1403818C0:69</c> / <c>sub_140380DA0:92-94</c>）⇒ <b>空 vector 仍走 classic</b>，
    /// 与「文件里有没有 <c>BagConfigEx</c> 元素」（<see cref="HasExtendedConfiguration"/>）不是一回事。
    /// </summary>
    public IReadOnlyList<EventBagExConfig> ExConfigs { get; init; } = Array.Empty<EventBagExConfig>();
    /// <summary>袋名（<c>&lt;BagConfig Name&gt;</c>，原版 <c>strcpy_s(a1+8, 0x20, …)</c> ⇒ 32 B 缓冲）。</summary>
    public string Name { get; init; } = string.Empty;

    public int DropZen { get; init; }
    public int ItemDropRate { get; init; }
    public int ItemDropCount { get; init; }
    public int SetItemDropRate { get; init; }
    public int ItemDropType { get; init; }
    public int Fireworks { get; init; }
    public int GCStorageType { get; init; }
    public int GCRewardType { get; init; }
    public int GCExpireDay { get; init; }

    /// <summary><c>&lt;BagItems&gt;</c> 下的 <c>&lt;Item&gt;</c>（原版记录最多 500 条：
    /// <c>if ((unsigned int)n0x1F3 &lt;= 0x1F3)</c>）。</summary>
    public IReadOnlyList<EventItemBagItem> Items { get; init; } = Array.Empty<EventItemBagItem>();

    /// <summary>装载来源文件名（相对 <c>EventItemBag\</c>）。</summary>
    public string? SourceFile { get; init; }

    /// <summary>
    /// 因 <see cref="EventItemBagTable.MaxExDropInfoPerConfig"/> 被截断的 DropInfo 条数
    /// （原版此处是栈越界，本仓截断 + 计数；S21 部署件恒 0）。
    /// </summary>
    public int ExTruncatedDropInfos { get; init; }
}

/// <summary>单件（原版记录 = 64 B / 16 dword：<c>v242..v245</c> 四个 <c>__int128</c> 原样写入）。</summary>
internal sealed record EventItemBagItem(
    int Section,
    int Type,
    int MinLevel,
    int MaxLevel,
    int Durability,
    int Skill,
    int Luck,
    int Option,
    int Excellent,
    int SetOption,
    int SetOptionIndex,
    int SocketOption,
    int SocketProbalty1,
    int SocketProbalty2,
    int SocketProbalty3,
    int SocketProbalty4,
    int SocketProbalty5,
    int ItemTypeIndex);

/// <summary>
/// Ex 袋 <c>&lt;BagConfigEx&gt;/&lt;Config&gt;</c> 一条 —— 原版记录 <b>3704 B</b>。
///
/// <para><b>一手布局</b>（<c>shard_015.json:0x1403824a0</c> 尾部 <c>LABEL_777</c>）：
/// <c>+0</c> Index · <c>+4</c> DropRate · <c>+8</c> EqualAttributes ·
/// <c>+16</c> 起 <b>20</b> 条 184 B 的 DropInfo（<c>sub_140500084(v394+16, v402, 184, 20, …)</c>）·
/// <c>+3696</c>（= <c>v394[924]</c>）DropInfo 计数；步长 3704 由 <c>v8[1] += 3704LL</c> 与
/// <c>sub_140387920</c> 的 <c>i_1 += 3704</c> 双证。</para>
///
/// <para>★ Config 与 DropInfo 的绑定键是 <b>Index</b>（<c>if ( v399 == v58 )</c>），
/// 而 DropInfo 与 Ruud/CashShop/ItemEx 的绑定键是 <b>Section</b>
/// （<c>if ( v409 == v173 )</c> / <c>== v210</c> / <c>== v271</c>）。</para>
/// </summary>
internal sealed record EventBagExConfig(
    int Index,
    int DropRate,
    int EqualAttributes,
    IReadOnlyList<EventBagExDropInfo> DropInfos);

/// <summary>
/// Ex 袋 <c>&lt;BagDropInfoEx&gt;/&lt;DropInfo&gt;</c> 一条 —— 原版记录 <b>184 B / 46 dword</b>：
/// <c>+0..+47</c> 十二个标量（Index Section SectionRate MoneyAmount OptionValue GCStorageType
/// GCRewardType GCExpireDay AccountLevel0..3），<c>+48..+111</c> 十六个职业旗，
/// <c>+112/+136/+160</c> 三个 vector 头（ItemEx / RuudInfo / CashShopInfo，见
/// <c>sub_1403824A0</c> 尾部 <c>v393+14 / +17 / +20</c> 三次 vector 赋值）。
///
/// <para>★ <b>缺属性默认值不是 0</b>：<c>AccountLevel0..3</c> 与 16 个职业旗在属性<b>缺失</b>时
/// 原版写 <b>1</b>（<c>LABEL_173: v89 = 1</c> / <c>LABEL_179: v94 = 1</c>），
/// 属性在位但值不可解析才是 0。其余标量缺属性 ⇒ 0（<c>strtol</c> 同形）。</para>
///
/// <para>★ 职业旗的<b>下标语义</b> = <c>sub_1404B5130</c> 的 case 序
/// （<see cref="SkillInfoTable.ClassSuffixes"/>：DW DK FE MG DL SU RF GL RW SL GC <b>KM LM</b> IK AL CS），
/// 而 S21 数据件里属性书写序是 … GC <b>LM KM</b> IK …（KM/LM 对调）。原版按<b>名字</b>查
/// （<c>j_strcmp(sub_1404B5130(i), 属性名)</c>）⇒ 书写序无关；按下标映射会串两列。</para>
/// </summary>
internal sealed record EventBagExDropInfo(
    int Index,
    int Section,
    int SectionRate,
    int MoneyAmount,
    int OptionValue,
    int GCStorageType,
    int GCRewardType,
    int GCExpireDay,
    IReadOnlyList<int> AccountLevel,
    IReadOnlyList<int> ClassFlags,
    IReadOnlyList<EventBagExRuud> Ruud,
    IReadOnlyList<EventBagExCashShop> CashShop,
    IReadOnlyList<EventBagExItem> Items);

/// <summary>Ex 袋 <c>&lt;BagRuudInfoEx&gt;/&lt;RuudInfo&gt;</c> —— 原版 12 B/条（Section RuudMin RuudMax）。</summary>
internal sealed record EventBagExRuud(int Section, int RuudMin, int RuudMax);

/// <summary>
/// Ex 袋 <c>&lt;BagCashShopEx&gt;/&lt;Info&gt;</c> —— 原版 28 B/条
/// （Section ItemIndex ItemLevel WcointMin WcointMax GoblinPointMin GoblinPointMax）。
/// S21 部署件 424 份里只有 <b>1 份</b>带该节点。
/// </summary>
internal sealed record EventBagExCashShop(
    int Section,
    int ItemIndex,
    int ItemLevel,
    int WcointMin,
    int WcointMax,
    int GoblinPointMin,
    int GoblinPointMax);

/// <summary>
/// Ex 袋 <c>&lt;BagItemsEx&gt;/&lt;ItemEx&gt;</c> —— 原版 <b>60 B / 15 dword</b>，
/// 步长由 <c>v64 = 60 * v62</c> 与 <c>*((_QWORD *)&amp;v421 + 1) += 60LL</c> 双证。
///
/// <para>★ <c>Option0..Option6</c> <b>不是</b>选项值，而是
/// <c>Data/Item/ItemOptionRate.txt</c> 七节的<b>行号</b>（消费方
/// <c>sub_14039FAA0/FC10/FDC0/FF70</c>、<c>sub_1403A0220/A04A0/A0660</c> 各查一节）；
/// 行号查不到（含 <c>-1</c>）⇒ 原版 <c>return 0</c> 且<b>不写出参</b> ⇒ 保留预置值
/// （Level 预置 = 本记录的 <c>Level</c>，其余预置 0，socket 预置 0xFF）。</para>
///
/// <para>★ <c>Index</c> 是<b>展平物品码</b>（不是 classic 的 <c>Section &lt;&lt; 9 | Type</c>），
/// 消费侧按 <c>*(unsigned __int16 *)(rec + 4)</c> 读 ⇒ 截断到 16 位无符号；
/// <c>Section</c> 只作归组键。<c>Attribute</c> 是<b>时限秒数</b>（消费侧
/// <c>time64(nullptr) + *(rec+48)</c>），不是元素属性。</para>
/// </summary>
internal sealed record EventBagExItem(
    int Section,
    int ItemIndex,
    int Level,
    int Grade,
    int Durability,
    int Option0,
    int Option1,
    int Option2,
    int Option3,
    int Option4,
    int Option5,
    int Option6,
    int Attribute,
    int ErrtelOptionLevel,
    int Duration);

/// <summary>两级装载的计数报告（启动日志与自检共用同一份读数）。</summary>
internal sealed record EventItemBagLoadReport(
    int ManagerRows,
    int RegisteredIndexes,
    int FolderFiles,
    int NamedFiles,
    int LoadedBags,
    int DistinctBagIndexes,
    int UnregisteredSkipped,
    int BadBags,
    int RepairedBags,
    int InvalidNames,
    int OverwrittenBags,
    int MissingBagFileCount);

/// <summary>
/// ★ P0「活动发奖统一出口」：<c>EventItemBagManager.txt</c> + <c>EventItemBag\*.xml</c> 两级装载。
///
/// <para><b>一手依据（全部来自 <c>E:/MU单机/S20S21服务端逆向/ida_pseudo/GameServer_pseudo/</c>）</b></para>
/// <list type="number">
/// <item><c>shard_016.json</c> 键 <c>0x14043d440</c> = <c>sub_14043D440</c>（目录扫描）：
///   先 <c>sub_140388970(managerPath)</c>，再 <c>FindFirstFileA("EventItemBag\\*")</c>；
///   文件名判据 = 第 0..2 字节 <c>isdigit</c> · 第 3 字节 <c>0x20</c>(空格) · 第 4 字节 <c>'-'</c> ·
///   第 5 字节 <c>0x20</c>；<c>atoi(文件名) &gt; 0x3E7</c> ⇒ 致命日志；已登记 ⇒
///   <c>sub_14037F690(record, "EventItemBag\\&lt;文件名&gt;")</c>，未登记 ⇒
///   WARN <c>"it exists in the EventItemBag folder but not in the EventItemBagManager.txt"</c> 并跳过。</item>
/// <item><c>shard_015.json</c> 键 <c>0x140388970</c>：行 = <c>Index ItemIndex ItemLevel MonsterClass
///   SpecialValue Comment</c>；Index &gt; 0x3E7 致命；MonsterClass 允许 −1（<c>*</c>），否则必须
///   <c>[0, 0x7D0)</c> 且在其登记表里不重复（重复 ⇒ <c>"monster class value duplicated"</c>）；
///   SpecialValue 允许 −1，否则必须 <c>[0, 0x63)</c>（<c>99</c>，不是 2000）且不重复；
///   全部通过后写「已登记」字节。</item>
/// <item><c>shard_015.json</c> 键 <c>0x14037f690</c>：单袋 XML 装载器（见
///   <see cref="EventItemBagXmlLoader"/> 的字段表与「不建模项」说明）。</item>
/// </list>
///
/// <para><b>与原版致命路径的差异（本仓惯例：坏行拒收 + WARN，不崩）</b>：原版上述每个 <c>error</c>
/// 分支都是 <c>__debugbreak()</c>/<c>std::_Xlength_error()</c>（进程终止）；本仓把
/// ① Index 越界 ② MonsterClass 越界/重复 ③ SpecialValue 越界/重复 ④ 数值列不可解析
/// 统一降级为「整行拒收 + 计数 + WARN」，其余行继续装。⑤ 目录里下标越界
/// （<c>atoi &gt; 999</c>）在原版同样致命 —— 但 <b>该分支实际不可达</b>：三字节 <c>atoi</c> 上限 999，
/// 而 <c>"1000 - …"</c> 在第 4 字节是 <c>'0'</c> 不是空格 ⇒ 先被文件名判据挡掉。本仓保留
/// 该防御分支（计数 <c>BadBags</c> 之外的 <c>InvalidNames</c> 域），不臆造语义。</para>
///
/// <para><b>重复下标</b>：原版没有 Index 重复判据 —— 直接按数组下标覆写
/// （<c>off_140D652C0[4017 * idx + 1]</c>），且 MonsterClass/SpecialValue 登记表里的旧指针
/// 不会被清掉。本仓同形：后行覆盖前行（<c>DuplicateIndexCount</c> 计数），登记表保留首次占用。</para>
///
/// <para><b>目录扫描顺序</b>：原版是 <c>FindFirstFileA</c> 的文件系统序（未定义）；S21 包里有
/// <b>11 个下标各两份文件</b>（100/101/196/200/201/202/203/291/294/295/311）⇒ 同一记录会被
/// 后一份覆盖。本仓按文件名 <c>Ordinal</c> 排序扫描（确定序），并计 <c>OverwrittenBags</c>。</para>
///
/// <para>消费端：MonsterClass 的 classic 袋由 GameServerHost.EventItemBag 消费，
/// 复用 DS 取序列号和地面管线。BagConfigEx、套装/socket/特殊构造与 SpecialValue/Gremory
/// 仍未实装；不能把装载袋数当作发奖覆盖数。</para>
/// </summary>
internal sealed class EventItemBagTable
{
    /// <summary>Manager Index 上界（含）。原版 <c>if (n0x3E7 &gt; 0x3E7)</c> ⇒ 致命。</summary>
    public const int MaxManagerIndex = 0x3E7;

    /// <summary>Manager 记录槽数（0..999）。</summary>
    public const int ManagerSlotCount = MaxManagerIndex + 1;

    /// <summary>MonsterClass 登记表容量（<c>0x7D0</c> = 2000；<c>&gt;= 0x7D0</c> 越界）。</summary>
    public const int MaxMonsterClass = 0x7D0;

    /// <summary>SpecialValue 登记表容量（<c>0x63</c> = 99；<c>&gt;= 0x63</c> 越界）。</summary>
    public const int MaxSpecialValue = 0x63;

    /// <summary>单袋最多条目数（原版 <c>n0x1F3 &lt;= 0x1F3</c> ⇒ 0..499 可写，第 501 条起静默丢弃）。</summary>
    public const int MaxBagItems = 0x1F3 + 1;

    /// <summary>
    /// 单条 Ex Config 能带的 DropInfo 数（原版 <c>sub_1404FFE14(v402, 184, <b>20</b>, …)</c> 的
    /// 栈数组容量，且 <c>sub_140500084(…, 184, <b>20</b>, …)</c> 只拷 20 条）。
    /// <para>⚠ 原版<b>没有</b>写入门（<c>v402[23 * v403++]</c> 无界）而计数照实写
    /// <c>v394[924] = v403</c> ⇒ 第 21 条起是栈越界 + 消费侧读越界。本仓按容量截断并计数
    /// （<see cref="ExDropInfoTruncated"/>），不复刻越界。S21 部署件实测单 Config 最多 <b>11</b> 条
    /// ⇒ 该门在本包恒不触发。</para>
    /// </summary>
    public const int MaxExDropInfoPerConfig = 20;

    /// <summary>物品类型编号上界（<c>Section &lt;&lt; 9 | Type</c>，<c>&gt;= 11264</c> ⇒ −1）。</summary>
    public const int ItemTypeCount = 11264;

    private readonly EventBagManagerRecord?[] _slots = new EventBagManagerRecord?[ManagerSlotCount];
    private readonly HashSet<int> _monsterClasses = [];
    private readonly HashSet<int> _specialValues = [];

    /// <summary>空表。</summary>
    public static EventItemBagTable Empty { get; } = new();

    /// <summary>当前安装的表；未装载 ⇒ <see cref="Empty"/>。</summary>
    public static EventItemBagTable Current { get; private set; } = Empty;

    /// <summary>安装/卸载（null ⇒ 回 <see cref="Empty"/>）。</summary>
    public static void Install(EventItemBagTable? table) => Current = table ?? Empty;

    /// <summary>Manager 接受的行数（= 已登记下标数，两者在本实现里恒等）。</summary>
    public int ManagerRowCount { get; private set; }

    /// <summary>已登记下标数（<see cref="_slots"/> 非空项）。</summary>
    public int RegisteredIndexCount { get; private set; }

    /// <summary>是否见到 <c>end</c> 终止标记（原版 <c>aEnd_68</c> 逐字节比较）。</summary>
    public bool EndMarkerSeen { get; private set; }

    /// <summary>Index 越界 / 负数 / 不可解析 ⇒ 拒收行数。</summary>
    public int RejectedIndexCount { get; private set; }

    /// <summary>MonsterClass 越界或重复 ⇒ 拒收行数。</summary>
    public int RejectedMonsterClassCount { get; private set; }

    /// <summary>SpecialValue 越界或重复 ⇒ 拒收行数。</summary>
    public int RejectedSpecialValueCount { get; private set; }

    /// <summary>列数不足 / 数值不可解析 ⇒ 拒收行数。</summary>
    public int MalformedCount { get; private set; }

    /// <summary>同一 Index 出现多次（后者覆盖前者，原版同形）的次数。</summary>
    public int DuplicateIndexCount { get; private set; }

    /// <summary>两级装载的最近一次扫描读数。</summary>
    public EventItemBagLoadReport Report { get; private set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>走「重复 XML 声明」修复支的袋数（S21 包 15 份；见 <see cref="EventItemBagXmlLoader.Load(string, out string?, out bool)"/>）。</summary>
    public int RepairedBags { get; private set; }

    /// <summary>带 Ex Config 记录的袋数（= 运行期会走 <c>sub_140386AB0</c> 分支的袋数）。</summary>
    public int ExBags { get; private set; }

    /// <summary>全部袋的 Ex Config 条数合计。</summary>
    public int ExConfigCount { get; private set; }

    /// <summary>全部袋的 Ex DropInfo 条数合计。</summary>
    public int ExDropInfoCount { get; private set; }

    /// <summary>全部袋的 Ex ItemEx 条数合计。</summary>
    public int ExItemCount { get; private set; }

    /// <summary>全部袋的 Ex RuudInfo 条数合计。</summary>
    public int ExRuudCount { get; private set; }

    /// <summary>全部袋的 Ex CashShop Info 条数合计（S21 部署件实测 1）。</summary>
    public int ExCashShopCount { get; private set; }

    /// <summary>因 20 条容量被截断的 Ex DropInfo 合计（S21 部署件实测 0）。</summary>
    public int ExDropInfoTruncated { get; private set; }

    /// <summary>已登记记录（按 Index 升序）。</summary>
    public IEnumerable<EventBagManagerRecord> Records =>
        _slots.Where(slot => slot is not null).Select(slot => slot!);

    /// <summary>按 Index 取 Manager 记录（仅已登记）。</summary>
    public bool TryGetManager(int index, out EventBagManagerRecord record)
    {
        if (index >= 0 && index < ManagerSlotCount && _slots[index] is { Registered: true } slot)
        {
            record = slot;
            return true;
        }

        record = null!;
        return false;
    }

    /// <summary>按 Index 取已装载的袋（未登记或目录缺件 ⇒ false）。</summary>
    public bool TryGetBag(int index, out EventItemBag bag)
    {
        if (TryGetManager(index, out EventBagManagerRecord record) && record.Bag is { } loaded)
        {
            bag = loaded;
            return true;
        }

        bag = null!;
        return false;
    }

    /// <summary>
    /// MemScript 数值语义：<c>*</c> ⇒ −1（原版 MonsterClass/SpecialValue 两列的
    /// <c>!= -1</c> 分支直证；ItemIndex/ItemLevel 列无该分支，沿用同一词法但未消费）。
    /// 其余 token 十进制解析；不可解析 ⇒ false（本仓降级为拒收行）。
    /// </summary>
    private static bool TryScriptNumber(string token, out int value)
    {
        if (token == "*")
        {
            value = -1;
            return true;
        }

        return int.TryParse(token, System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    /// <summary>解析 Manager 文本（MemScript：空行/`//` 跳过，`end` 终止）。</summary>
    public static EventItemBagTable ParseManager(IEnumerable<string> lines)
    {
        var table = new EventItemBagTable();
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (line == "end")
            {
                table.EndMarkerSeen = true;
                break;
            }

            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 5)
            {
                table.MalformedCount++;
                continue;
            }

            if (!TryScriptNumber(tokens[0], out int index) || index < 0)
            {
                table.RejectedIndexCount++;
                continue;
            }

            if (index > MaxManagerIndex)
            {
                table.RejectedIndexCount++;
                continue;
            }

            if (!TryScriptNumber(tokens[1], out int itemIndex)
                || !TryScriptNumber(tokens[2], out int itemLevel)
                || !TryScriptNumber(tokens[3], out int monsterClass)
                || !TryScriptNumber(tokens[4], out int specialValue))
            {
                table.MalformedCount++;
                continue;
            }

            // MonsterClass：−1 = 无绑定；否则 [0, 2000) 且登记表内唯一（原版两分支都致命）。
            if (monsterClass != -1
                && (monsterClass < 0 || monsterClass >= MaxMonsterClass
                    || table._monsterClasses.Contains(monsterClass)))
            {
                table.RejectedMonsterClassCount++;
                continue;
            }

            // SpecialValue：−1 = 无绑定；否则 [0, 99) 且唯一。
            if (specialValue != -1
                && (specialValue < 0 || specialValue >= MaxSpecialValue
                    || table._specialValues.Contains(specialValue)))
            {
                table.RejectedSpecialValueCount++;
                continue;
            }

            if (monsterClass != -1)
            {
                table._monsterClasses.Add(monsterClass);
            }

            if (specialValue != -1)
            {
                table._specialValues.Add(specialValue);
            }

            if (table._slots[index] is not null)
            {
                table.DuplicateIndexCount++;
            }

            table._slots[index] = new EventBagManagerRecord
            {
                Index = index,
                ItemIndex = itemIndex,
                ItemLevel = itemLevel,
                MonsterClass = monsterClass,
                SpecialValue = specialValue,
                Comment = tokens.Length > 5 ? string.Join(' ', tokens[5..]) : string.Empty,
                Registered = true,
            };
        }

        table.ManagerRowCount = table._slots.Count(slot => slot is not null);
        table.RegisteredIndexCount = table.ManagerRowCount;
        return table;
    }

    /// <summary>从文件装 Manager；缺失/解析失败 ⇒ 空表 + WARN。</summary>
    public static EventItemBagTable LoadManager(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            log?.Warn($"[EventItemBagTable] EventItemBagManager.txt 缺失（{path}）⇒ 空表（目录件将全部按未登记跳过）");
            // 返回新实例而非 Empty 单例：随后还要在它上面做目录扫描（写 Report/计数），
            // 不能污染 Empty/Current 共享态。
            return new EventItemBagTable();
        }

        try
        {
            EventItemBagTable table = ParseManager(File.ReadAllLines(path));
            log?.Info($"[EventItemBagTable] 已加载 {path}：{table.ManagerRowCount} 行 / 已登记 {table.RegisteredIndexCount} 个下标" +
                      $"（拒收：Index {table.RejectedIndexCount} · MonsterClass {table.RejectedMonsterClassCount}" +
                      $" · SpecialValue {table.RejectedSpecialValueCount} · 格式 {table.MalformedCount}）");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[EventItemBagTable] EventItemBagManager.txt 解析失败（{path}）：{exception.Message} ⇒ 空表");
            return new EventItemBagTable();
        }
    }

    /// <summary>
    /// 文件名判据（原版逐字节）：<c>[0..2]</c> 为数字 · <c>[3]</c> 空格 · <c>[4]</c> <c>'-'</c> ·
    /// <c>[5]</c> 空格。通过后 <c>atoi</c> 只可能得到 0..999（三字节），
    /// 故原版 <c>&gt; 0x3E7</c> 致命分支不可达 —— 这里仍保留 <paramref name="overflow"/> 供防御。
    /// </summary>
    public static bool TryParseBagFileName(string fileName, out int index, out bool overflow)
    {
        index = 0;
        overflow = false;
        if (fileName.Length < 6
            || !char.IsAsciiDigit(fileName[0])
            || !char.IsAsciiDigit(fileName[1])
            || !char.IsAsciiDigit(fileName[2])
            || fileName[3] != ' '
            || fileName[4] != '-'
            || fileName[5] != ' ')
        {
            return false;
        }

        index = (fileName[0] - '0') * 100 + (fileName[1] - '0') * 10 + (fileName[2] - '0');
        overflow = index > MaxManagerIndex;
        return true;
    }

    /// <summary>
    /// 扫描目录并只装载 Manager 已登记的下标。返回同一份计数写入 <see cref="Report"/>。
    /// <para>未登记 ⇒ WARN（原版同一句），坏件 ⇒ WARN 后跳过（不影响其它袋）。</para>
    /// </summary>
    public EventItemBagLoadReport ScanDirectory(string? directory, ServerLog? log)
    {
        int folderFiles = 0;
        int namedFiles = 0;
        int loadedBags = 0;
        int unregistered = 0;
        int badBags = 0;
        int repairedBags = 0;
        int invalidNames = 0;
        int overwritten = 0;
        var distinct = new HashSet<int>();

        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            log?.Warn($"[EventItemBagTable] EventItemBag 目录不存在（{directory ?? "<null>"}）⇒ 0 份袋被装载");
        }
        else
        {
            foreach (string path in Directory.EnumerateFiles(directory)
                         .OrderBy(item => item, StringComparer.Ordinal))
            {
                folderFiles++;
                string fileName = Path.GetFileName(path);
                if (!TryParseBagFileName(fileName, out int index, out bool overflow))
                {
                    invalidNames++;
                    continue;
                }

                if (overflow)
                {
                    // 原版：致命日志 "[ItemBagManager] error, index overflow [Index:%d]"（本轮判据下不可达）。
                    invalidNames++;
                    continue;
                }

                namedFiles++;
                if (!TryGetManager(index, out EventBagManagerRecord record))
                {
                    unregistered++;
                    log?.Warn($"[EventItemBagTable] warning, it exists in the EventItemBag folder but not in the EventItemBagManager.txt [Itembag index:{index}]（{fileName}）");
                    continue;
                }

                EventItemBag? bag = EventItemBagXmlLoader.Load(path, out string? error, out bool repaired);
                if (bag is null)
                {
                    badBags++;
                    log?.Warn($"[EventItemBagTable] 袋 XML 坏件（{path}）：{error} ⇒ 跳过该袋");
                    continue;
                }

                if (repaired)
                {
                    repairedBags++;
                }

                if (record.Bag is not null)
                {
                    overwritten++;
                }

                record.Bag = bag;
                loadedBags++;
                distinct.Add(index);
            }
        }

        var missing = new List<int>();
        foreach (EventBagManagerRecord record in Records)
        {
            if (record.Bag is null)
            {
                missing.Add(record.Index);
            }
        }

        missing.Sort();
        if (missing.Count > 0)
        {
            log?.Warn($"[EventItemBagTable] Manager 已登记但 EventItemBag 目录无件：{missing.Count} 个（{string.Join(",", missing)}）⇒ 这些下标取不到袋");
        }

        RepairedBags = repairedBags;

        // Ex 面计数按**已安装的袋**重算（同下标两份文件时只算后者），避免把覆盖掉的件计进来。
        int exBags = 0;
        int exConfigs = 0;
        int exDropInfos = 0;
        int exItems = 0;
        int exRuud = 0;
        int exCashShop = 0;
        int exTruncated = 0;
        foreach (EventBagManagerRecord record in Records)
        {
            if (record.Bag is not { } bag || bag.ExConfigs.Count == 0)
            {
                continue;
            }

            exBags++;
            exConfigs += bag.ExConfigs.Count;
            exTruncated += bag.ExTruncatedDropInfos;
            foreach (EventBagExConfig config in bag.ExConfigs)
            {
                exDropInfos += config.DropInfos.Count;
                foreach (EventBagExDropInfo info in config.DropInfos)
                {
                    exItems += info.Items.Count;
                    exRuud += info.Ruud.Count;
                    exCashShop += info.CashShop.Count;
                }
            }
        }

        ExBags = exBags;
        ExConfigCount = exConfigs;
        ExDropInfoCount = exDropInfos;
        ExItemCount = exItems;
        ExRuudCount = exRuud;
        ExCashShopCount = exCashShop;
        ExDropInfoTruncated = exTruncated;
        if (exTruncated > 0)
        {
            log?.Warn($"[EventItemBagTable] Ex DropInfo 超出单 Config 容量 {MaxExDropInfoPerConfig} 被截断：{exTruncated} 条（原版此处为栈越界，本仓不复刻）");
        }

        Report = new EventItemBagLoadReport(
            ManagerRowCount, RegisteredIndexCount, folderFiles, namedFiles, loadedBags,
            distinct.Count, unregistered, badBags, repairedBags, invalidNames, overwritten, missing.Count);
        return Report;
    }

    /// <summary>
    /// 两级装载：Manager 文件 → 目录扫描。
    /// <para>目录候选序：① 显式解析到的目录（Path.dat 键 / 配置值）② Manager 文件同级的
    /// <c>EventItemBag</c>（原版从自身基准目录拼 <c>EventItemBag\%s</c>）。两条都试过仍无目录
    /// ⇒ WARN 并列出试过的路径（不抛）。</para>
    /// </summary>
    public static EventItemBagTable Load(string managerPath, string? directory, ServerLog? log)
    {
        EventItemBagTable table = LoadManager(managerPath, log);

        var tried = new List<string>();
        string? resolved = null;
        if (!string.IsNullOrWhiteSpace(directory))
        {
            tried.Add(directory);
            if (Directory.Exists(directory))
            {
                resolved = directory;
            }
        }

        string? managerDirectory = Path.GetDirectoryName(Path.GetFullPath(managerPath));
        if (managerDirectory is not null)
        {
            string sibling = Path.Combine(managerDirectory, "EventItemBag");
            tried.Add(sibling);
            if (resolved is null && Directory.Exists(sibling))
            {
                resolved = sibling;
            }
        }

        if (resolved is null)
        {
            log?.Warn($"[EventItemBagTable] EventItemBag 目录候选全部落空（试过：{string.Join(" | ", tried)}）");
        }

        EventItemBagLoadReport report = table.ScanDirectory(resolved, log);
        log?.Info(
            $"[EventItemBagTable] 目录={resolved ?? "<未解析>"}：文件 {report.FolderFiles} · 命名合法 {report.NamedFiles}" +
            $" · 装载袋 {report.LoadedBags}（去重下标 {report.DistinctBagIndexes}）· 未登记跳过 {report.UnregisteredSkipped}" +
            $" · 命名不合判据 {report.InvalidNames} · 坏件 {report.BadBags} · 重复 XML 声明修复 {report.RepairedBags}" +
            $" · 同下标覆盖 {report.OverwrittenBags} · 缺失登记 {report.MissingBagFileCount}");
        return table;
    }
}
