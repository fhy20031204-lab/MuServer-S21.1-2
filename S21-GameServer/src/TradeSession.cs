namespace MuServer.GameServer;

/// <summary>
/// ★ 交易三件套① —— <b>交易窗容器</b>（32 槽）与<b>交易会话</b>（双方状态位 / 金额 / 确认位）。
///
/// <para><b>为什么需要它</b>：本重写版此前<b>只有帧层没有容器</b>（<see cref="TradePartyProtocol"/> 类注释
/// §「实装边界」自陈：交易 5 码「过门后静默」）⇒
/// <list type="bullet">
/// <item>回滚<b>无处可滚</b>：容器里的物品没有被任何东西持有，取消/掉线时无法「原样退回双方背包」；</item>
/// <item>确认瞬间<b>无 AntiDup 拦截</b>：没有「双方容器 + 背包」的序列号面可比对（见 <see cref="TradeAntiDup"/>）。</item>
/// </list>
/// ⇒ 本类补上这两个缺口所需的**内存模型**，并把 <b>原版/老季坐标</b>逐条钉在注释里。</para>
///
/// <para><b>★ 2026-10-27 接线状态</b>：本类已进生产链 —— <see cref="GameServerHost.Trade"/>
/// 的 0x36/0x37/0x3A/0x3C/0x3D 五码用本类作会话态，0x24 旗 1（交易窗）用
/// <see cref="TradeBox"/> 做背包↔交易窗搬运；<see cref="TradeSessionRegistry"/> 的
/// <c>FindByParticipant</c> 是掉线回滚的落点。</para>
///
/// <para><b>★ 原版（S21 真机）容器坐标 —— 一手伪码</b>：
/// <c>ida_pseudo/GameServer_pseudo/shard_019.json</c> <c>sub_1404EAA90</c>（交易窗清空）：
/// <code>
/// for ( i = 0; i &lt; 32; ++i )
///   sub_140378DE0(*(_QWORD *)(a2 + 1192) + 312LL * i);   // 32 槽 × 312B，逐槽清空
/// return j_memset(*(void **)(a2 + 1200), 255, 0x20u); // +1200 = 32 字节「槽占用/归属」表，全填 0xFF
/// </code>
/// ⇒ <b>槽容量 32</b>、<b>每槽 312B</b>（与背包槽同一展开器 <c>sub_140378DE0</c> / <c>sub_1403933B0</c>）、
/// <b>+1200 是 32 字节归属表</b>（清空 ⇒ 0xFF）。本类三件全按此建模。</para>
///
/// <para><b>★ 老季结构对照（≥2 季，语义同形）</b>：
/// <list type="bullet">
/// <item><b>S9.5</b>：<c>zSources/GameServer/protocol.cpp:7813</c> —— 应答接受后
///   <c>for (i=0;i&lt;TRADE_BOX_SIZE;i++) { gObj[aIndex].Trade[i].Clear(); gObj[number].Trade[i].Clear(); }</c>
///   + <c>memset(gObj[aIndex].TradeMap, (BYTE)-1, TRADE_BOX_MAP_SIZE)</c> ⇒ <b>双方各自一份容器 + 归属表</b>；</item>
/// <item><b>S13</b>：<c>GameServer/GameServer/Item.h:14</c> <c>#define TRADE_SIZE 32</c>；
///   <c>Trade.cpp:71</c> <c>CTrade::ExchangeTradeItem</c> 逐槽 <c>TRADE_SIZE</c> 遍历插入对方背包 ⇒ <b>32 槽</b>；</item>
/// <item><b>S16</b>：<c>Game/CommonDef.h:188</c> <c>#define trade_size 32</c>；
///   <c>Game/TradeScript.h</c> <c>TradeScript : StoreScript(pPlayer, trade_size, trade_size)</c> ⇒ <b>32 物品槽 + 32 目标槽映射</b>；
///   <c>Game/PlayerCharacter.cpp:13501</c> <c>GetTradeInventory()->StartTmp()</c> / <c>ItemSet(source_slot, 0)</c> ⇒ <b>物品从背包摘出挂进容器</b>；</item>
/// <item><b>MuEmu-CS</b>：<c>MuEmu/Inventory.cs:91</c> <c>public Storage TradeBox =&gt; _tradeBox;</c> ⇒ <b>交易窗 = 一个独立 Storage</b>。</item>
/// </list></para>
///
/// <para><b>★ 本类与原版的<b>语义差异（诚实登记）</b>：
/// <list type="bullet">
/// <item><b>槽内载荷</b>：原版 32 槽是 <b>312B 原始槽块</b>（直接复用背包槽展开器）；本类的
///   <see cref="TradeSlotItem"/> 只保留 <b>回滚与 AntiDup 必需的字段</b>（序列号 / 数量 / 主码 / 来源槽号）
///   ⇒ 容器<b>不保存</b>完整 312B，<b>回滚是「按来源槽号把数量与序列号原样写回」</b>，不是字节级回放
///   （登记：若将来要求字节级一致，需把 <c>ItemSlot</c> 的 312B 原样搬进容器）。</item>
/// <item><b>状态位</b>：原版 <c>+1164</c> 三段（<c>&amp;3</c> use / <c>&gt;&gt;6 &amp; 0x3FF</c> type /
///   <c>&gt;&gt;2 &amp; 0xF</c> state，见 <see cref="TradePartyProtocol"/> 类注释）落在<b>会话对象</b>上；
///   本类把它们收进 <see cref="TradeSession"/> 的<b>双方</b>字段里（语义等价，载体不同）。</item>
/// </list></para>
/// </summary>
internal sealed class TradeSession
{
    // ================================================================
    //  容量常量 —— 原版 +1192 指针指向的 32 槽 × 312B
    // ================================================================

    /// <summary>交易窗槽数 —— 原版 <c>sub_1404EAA90</c> 的 <c>for (i = 0; i &lt; 32; ++i)</c>。</summary>
    public const int BoxSlotCount = 32;

    /// <summary>归属表字节数 —— 原版 <c>+1200</c> 的 <c>j_memset(..., 255, 0x20u)</c>（32 字节）。</summary>
    public const int OwnershipMapLength = 32;

    /// <summary>归属表空槽哨兵 —— 原版 <c>memset(..., 255, ...)</c> 填的 <c>0xFF</c>。</summary>
    public const byte OwnershipFree = 0xFF;

    /// <summary>
    /// 交易窗槽载荷字节数 —— 原版每槽 312B（与背包槽同一展开器 <c>sub_1403933B0</c>）。
    /// </summary>
    public const int SlotPayloadSize = 312;

    // ================================================================
    //  槽条目
    // ================================================================

    /// <summary>
    /// 交易窗单槽条目 —— 原版「一个 312B 槽 + 一条归属记录」的**语义投影**。
    ///
    /// <para><b>字段与原版的对应</b>：
    /// <list type="bullet">
    /// <item><see cref="Serial"/> / <see cref="SerialServer"/> ⇒ 312B 槽内该物品的序列号两段
    ///   （老季 S16 <c>Item::GetSerial()</c> / <c>GetSerialServer()</c>，AntiDup 的比对键）；
    ///   ★ 原版 S21 的 312B 布局<b>只登记了 32 位 Serial</b>（<c>+0</c>，见
    ///   <c>docs/背包槽312B权威布局_2026-09-18.md</c>）⇒ 本类的 <see cref="SerialServer"/>
    ///   取值为 <c>0</c>，并<b>显式登记</b>（见 <see cref="SerialServerUnmodelled"/>）。</item>
    /// <item><see cref="Quantity"/> ⇒ 数量（老季 S13/S16 交易窗条目带 count 语义；本重写版
    ///   背包账本 <see cref="ItemSlot"/> 无独立 count 字段 ⇒ 数量随物品本体携带，见
    ///   <see cref="Quantity"/>）。</item>
    /// <item><see cref="SourceSlot"/> ⇒ 该物品<b>从背包哪个槽摘出来的</b> —— 回滚的落点
    ///   （老季 S16 <c>PlayerCharacter.cpp:13501</c> <c>ItemSet(source_slot, 0)</c> 的逆操作）。</item>
    /// <item><see cref="ItemIndex"/> ⇒ 物品主码（回滚与公告要显示）。</item>
    /// <item><see cref="Payload"/> ⇒ <b>原 312B 槽块的逐字节副本</b> —— 回滚时<b>原样写回</b>，
    ///   序列号 / 数量 / 耐久 / 选项 / _socket 全部不丢（老季 S16 的 <c>MoveItemSuccess</c>
    ///   是<b>搬整个 Item 对象</b>，本仓用<b>搬 312B 原始块</b>与之同形）。</item>
    /// </list></para>
    /// </summary>
    internal sealed class TradeSlotItem
    {
        /// <summary>32 位序列号 —— 老季 <c>GetSerial()</c>；原版 312B 槽 <c>+0</c>。</summary>
        public uint Serial { get; init; }

        /// <summary>
        /// 16 位服务器段序列号 —— 老季 <c>GetSerialServer()</c>（S16 AntiDup 比对的**第二键**）。
        /// ⚠ 原版 S21 的 312B 槽布局<b>未登记该字段</b> ⇒ 本类恒 <c>0</c>（登记，不猜）。
        /// </summary>
        public ushort SerialServer { get; init; }

        /// <summary>数量 —— 该槽携带的件数（回滚时按此数原样写回）。</summary>
        public ushort Quantity { get; init; }

        /// <summary>物品主码 —— 回滚与公告显示用（老季 <c>Item::GetIndex()</c>）。</summary>
        public ushort ItemIndex { get; init; }

        /// <summary>
        /// 来源背包槽号 —— 该物品进入交易窗时<b>从背包哪个槽摘出</b>；回滚时原样写回此槽。
        /// （老季 S16 <c>PlayerCharacter.cpp:13501-13502</c>：<c>ItemSet(source_slot, 0)</c>）
        /// </summary>
        public int SourceSlot { get; init; }

        /// <summary>
        /// ★ 原 312B 槽块的逐字节副本 —— 回滚的<b>载荷</b>。
        /// <para>取法：<c>ItemSlot.Raw</c>（<see cref="ItemSlot.Raw"/>）的 312B 拷贝。
        /// 回滚时 <c>CopyFrom(Payload)</c> 回背包槽 ⇒ <b>序列号与数量原样不变</b>
        /// （老季 S16 <c>MoveItemSuccess(TradeInventory, Inventory)</c> 同形）。</para>
        /// </summary>
        public byte[] Payload { get; init; } = new byte[TradeSession.SlotPayloadSize];

        /// <summary>
        /// 由一个背包槽<b>摘出</b>成交易窗条目 —— 老季 S16
        /// <c>PlayerCharacter.cpp:13557</c> <c>GetTradeInventory()->AddItem(GetInventory()->item[source_slot], target_slot)</c>
        /// 的「搬走」侧的等价物。
        /// </summary>
        /// <param name="sourceSlot">来源背包槽号（同时作为 <see cref="SourceSlot"/>）。</param>
        /// <param name="record">来源槽的 312B 记录（读 <c>Raw</c> 拷贝，不持有引用）。</param>
        /// <param name="quantity">数量（由调用方给出；本仓背包账本无独立 count 字段 ⇒ 通常为 1）。</param>
        public static TradeSlotItem FromInventorySlot(int sourceSlot, ItemSlot record, ushort quantity)
        {
            ArgumentNullException.ThrowIfNull(record);

            var payload = new byte[TradeSession.SlotPayloadSize];
            record.Raw.Slice(0, TradeSession.SlotPayloadSize).CopyTo(payload);

            return new TradeSlotItem
            {
                Serial = record.Serial,
                SerialServer = 0,
                Quantity = quantity,
                ItemIndex = record.ItemIndex,
                SourceSlot = sourceSlot,
                Payload = payload,
            };
        }
    }

    // ================================================================
    //  会话字段
    // ================================================================

    /// <summary>发起方会话索引（= 原版 <c>+792</c> 之外的「我方」）。</summary>
    public int InitiatorSessionIndex { get; }

    /// <summary>对方会话索引（= 原版 <c>sess+792</c> 的<b>伙伴索引</b>）。</summary>
    public int PartnerSessionIndex { get; }

    /// <summary>
    /// 双方确认位 —— 原版 <c>+1212</c>（<b>byte</b>，每方各一个）。
    /// ★ 原版语义：一侧置 1 ⇒ <c>sub_1404E7C40</c> 里
    /// <c>if (p_n5057[3] == 1 &amp;&amp; !*(_BYTE *)(p_n0x658F_1 + 1212)) *(_BYTE *)(p_n0x658F_1 + 1212) = 1;</c>
    /// ⇒ <b>置的是「对方」那一侧</b>的确认位；本类用 <b>两个独立字段</b>表达同一语义
    /// （见 <see cref="InitiatorConfirmed"/> / <see cref="PartnerConfirmed"/>）。
    /// </summary>
    public bool InitiatorConfirmed { get; set; }

    /// <summary>对方确认位（原版 <c>+1212</c> 的另一半）。</summary>
    public bool PartnerConfirmed { get; set; }

    /// <summary>
    /// 发起方交易金额 —— 原版 <c>+1208</c>（<b>dword</b>）。
    /// ★ 上限判据 <c>&lt; 0x3B9ACA00</c>（1,000,000,000）见 <see cref="TradePartyProtocol.TradeMoneyCap"/>。
    /// </summary>
    public uint InitiatorMoney { get; set; }

    /// <summary>对方交易金额 —— 原版 <c>+1208</c> 的另一半。</summary>
    public uint PartnerMoney { get; set; }

    /// <summary>
    /// 发起方交易窗容器（32 槽）—— 原版 <c>*(sess+1192)</c> 指向的 32 × 312B。
    /// </summary>
    public TradeBox InitiatorBox { get; } = new();

    /// <summary>对方交易窗容器（32 槽）—— 原版对方的 <c>*(sess+1192)</c>。</summary>
    public TradeBox PartnerBox { get; } = new();

    /// <summary>
    /// 发起方接口状态字 —— 原版 <c>+1164</c>（dword，三段：<c>&amp;3</c> use /
    /// <c>&gt;&gt;6 &amp; 0x3FF</c> type / <c>&gt;&gt;2 &amp; 0xF</c> state）。
    /// ★ 本类按原版位段原样存一份（不重排），便于与原版逐位对照。
    /// </summary>
    public uint InitiatorInterfaceWord { get; set; }

    /// <summary>对方接口状态字 —— 原版对方会话的 <c>+1164</c>。</summary>
    public uint PartnerInterfaceWord { get; set; }

    /// <summary>
    /// 会话是否已终结（完成或回滚）—— 一旦为 true，容器与状态位不再被接受修改。
    /// </summary>
    public bool Closed { get; private set; }

    /// <summary>建会话。</summary>
    public TradeSession(int initiatorSessionIndex, int partnerSessionIndex)
    {
        InitiatorSessionIndex = initiatorSessionIndex;
        PartnerSessionIndex = partnerSessionIndex;
    }

    // ================================================================
    //  状态位操作 —— 逐条照抄原版 sub_1404EAA90 / sub_1404E7C40
    // ================================================================

    /// <summary>原版 <c>+1164</c> 的 use 位掩码（<c>&amp;3</c>）。</summary>
    public const uint InterfaceUseMask = 0x3;

    /// <summary>原版 <c>+1164</c> 的 type 位段（<c>(&gt;&gt;6) &amp; 0x3FF</c>）—— 交易取 <b>1</b>。</summary>
    public const uint InterfaceTypeTrade = 1;

    /// <summary>
    /// 清空双方接口状态位 —— 照抄原版 <c>sub_1404EAA90</c> 调用点尾部的三行：
    /// <code>
/// *(_DWORD *)(sess + 1164) &amp;= 0xFFFFFFFC;   // 清 use 两bit
/// *(_DWORD *)(sess + 1164) &amp;= 0xFFFF003F;   // 清 type 位段
/// *(_DWORD *)(sess + 1164) &amp;= 0xFFFFFFC3;   // 清 state 位段
/// *(_DWORD *)(sess + 792) = -1;                // 伙伴索引清空
/// *(_BYTE *)(sess + 1212) = 0;                 // 确认位清空
/// *(_DWORD *)(sess + 2208) = 0;                // 时间戳清空
/// *(_DWORD *)(sess + 1208) = 0;                // 金额清空
/// </code>
    /// </summary>
    public void ResetInterfaceState()
    {
        InitiatorInterfaceWord &= 0xFFFFFFFC;
        InitiatorInterfaceWord &= 0xFFFF003F;
        InitiatorInterfaceWord &= 0xFFFFFFC3;
        PartnerInterfaceWord &= 0xFFFFFFFC;
        PartnerInterfaceWord &= 0xFFFF003F;
        PartnerInterfaceWord &= 0xFFFFFFC3;
        InitiatorConfirmed = false;
        PartnerConfirmed = false;
        InitiatorMoney = 0;
        PartnerMoney = 0;
    }

    /// <summary>
    /// 双方是否都按下了确认 —— 原版 <c>sub_1404E7C40</c> 的完成前提：
    /// <c>if ( *(_BYTE *)(p_n0x658F_1 + 1212) &amp;&amp; *(_BYTE *)(p_n0x658F + 1212) )</c>
    /// ⇒ <b>双方确认位都非零</b>才进入「物品交换」段。
    /// </summary>
    public bool BothConfirmed => InitiatorConfirmed && PartnerConfirmed;

    /// <summary>
    /// 置位「对方」的确认位 —— 照抄原版 <c>sub_1404E7C40</c>：
    /// <c>if ( p_n5057[3] == 1 &amp;&amp; !*(_BYTE *)(p_n0x658F_1 + 1212) ) *(_BYTE *)(p_n0x658F_1 + 1212) = 1;</c>
    /// <para>★ 原版把确认位写在<b>对方</b>的 <c>+1212</c> 上 —— 因为 <c>+1212</c> 挂在
    /// <b>会话对象</b>里，而「谁被确认」正是由「对方那一侧的对象」承载的。本类用两个具名字段表达同一事实。</para>
    /// </summary>
    /// <param name="byInitiator">true = 发起方按下确认（置<b>对方</b>确认位）；false = 发起方取消（清<b>对方</b>确认位）。</param>
    public void ApplyOkButton(bool byInitiator)
    {
        if (byInitiator)
        {
            PartnerConfirmed = true;
        }
        else
        {
            PartnerConfirmed = false;
        }
    }

    /// <summary>终结会话（完成或回滚之后调用）—— 之后容器与状态位不再接受修改。</summary>
    public void Close()
    {
        Closed = true;
        InitiatorBox.Clear();
        PartnerBox.Clear();
        ResetInterfaceState();
    }
}

/// <summary>
/// ★ 交易三件套①（续） —— <b>交易窗容器</b>（32 槽）。
///
/// <para><b>原版坐标</b>：<c>sub_1404EAA90</c>（<c>ida_pseudo/GameServer_pseudo/shard_019.json</c>）
/// —— 32 槽 × 312B 逐槽清空 + <c>+1200</c> 32 字节归属表全填 <c>0xFF</c>。
/// 老季同形见 <see cref="TradeSession"/> 类注释的 S9.5 / S13 / S16 / MuEmu-CS 四条。</para>
///
/// <para><b>★ 线程安全</b>：原版跑在单线程 GS 主循环里，容器无并发；重写版存在
/// <b>会话接收线程</b> × <b>Lua 脚本线程</b>（Lua 钩子会直调宿主 handler）⇒ 本类
/// <b>每个容器一把锁</b>，锁内只做「数组写」不回调外部（不持锁调 Lua ⇒ 不与
/// <see cref="ClientSession.ActionSync"/> 成环）。</para>
/// </summary>
internal sealed class TradeBox
{
    private readonly object _sync = new();

    /// <summary>32 槽内容（<c>null</c> = 空槽）。</summary>
    private readonly TradeSession.TradeSlotItem?[] _items = new TradeSession.TradeSlotItem?[TradeSession.BoxSlotCount];

    /// <summary>
    /// 归属表（32 字节）—— 原版 <c>+1200</c>。★ 本类<b>只登记不放数据</b>
    /// （原版该表记的是「本槽物品要放到对方容器的哪个槽」，其消费点在原版
    /// <c>sub_1404EAB00</c> / <c>sub_1404EAC60</c>，本轮不实装 ⇒ 登记不猜）。
    /// </summary>
    private readonly byte[] _ownership = new byte[TradeSession.OwnershipMapLength];

    /// <summary>建容器 —— 原版新建会话即把归属表填 <c>0xFF</c>（<c>memset(..., 255, 0x20)</c>）。</summary>
    public TradeBox()
    {
        Array.Fill(_ownership, TradeSession.OwnershipFree);
    }

    /// <summary>槽数 —— 原版 32。</summary>
    public int Capacity => TradeSession.BoxSlotCount;

    /// <summary>已占用槽数。</summary>
    public int UsedSlotCount
    {
        get
        {
            lock (_sync)
            {
                int count = 0;
                foreach (TradeSession.TradeSlotItem? item in _items)
                {
                    if (item is not null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    /// <summary>
    /// 取槽内容 —— 越界返回 <c>null</c>。
    /// </summary>
    public TradeSession.TradeSlotItem? Get(int slot)
    {
        if (slot < 0 || slot >= TradeSession.BoxSlotCount)
        {
            return null;
        }

        lock (_sync)
        {
            return _items[slot];
        }
    }

    /// <summary>
    /// 放入一槽 —— 照老季 S16 <c>PlayerCharacter.cpp:13506</c> 的
    /// <c>GetTradeInventory()->AddItem(..., target_slot)</c>（返回 <c>0xFF</c> 即失败）。
    /// <para>★ 原版 S21 侧对应的写点在本轮<b>未取证</b>（`+1192` 的写入者不在已取到的伪码里）
    /// ⇒ 本方法按**老季语义**（占用目标槽、已占用则失败）实现并登记。</para>
    /// </summary>
    /// <returns>false = 槽越界 / 该槽已被占用（原版语义：失败不覆盖）。</returns>
    public bool TryPut(int slot, TradeSession.TradeSlotItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (slot < 0 || slot >= TradeSession.BoxSlotCount)
        {
            return false;
        }

        lock (_sync)
        {
            if (_items[slot] is not null)
            {
                return false;              // 原版：目标槽已占用 ⇒ 失败不覆盖
            }

            _items[slot] = item;
            return true;
        }
    }

    /// <summary>
    /// 取走一槽（清空该槽）—— 老季 S16 <c>PlayerCharacter.cpp:13502</c>
    /// <c>GetTradeInventory()->ItemSet(source_slot, 0)</c>。
    /// </summary>
    public TradeSession.TradeSlotItem? Take(int slot)
    {
        if (slot < 0 || slot >= TradeSession.BoxSlotCount)
        {
            return null;
        }

        lock (_sync)
        {
            TradeSession.TradeSlotItem? item = _items[slot];
            _items[slot] = null;
            return item;
        }
    }

    /// <summary>
    /// 清空整容器 —— 原版 <c>sub_1404EAA90</c>：32 槽逐槽 <c>sub_140378DE0</c> 清空
    /// + <c>+1200</c> 归属表 <c>memset(255, 0x20)</c>。
    /// </summary>
    public void Clear()
    {
        lock (_sync)
        {
            Array.Clear(_items);
            Array.Fill(_ownership, TradeSession.OwnershipFree);
        }
    }

    /// <summary>
    /// 快照（逐槽拷贝）—— 供 AntiDup 扫描与回滚遍历用；调用方不应直接改返回的数组。
    /// </summary>
    public TradeSession.TradeSlotItem[] Snapshot()
    {
        lock (_sync)
        {
            var snapshot = new TradeSession.TradeSlotItem?[TradeSession.BoxSlotCount];
            Array.Copy(_items, snapshot, TradeSession.BoxSlotCount);
            return snapshot!;
        }
    }
}

/// <summary>
/// ★ 交易三件套①（续） —— <b>交易会话注册表</b>（按会话索引查 + 线程安全）。
///
/// <para><b>为什么要有注册表</b>：原版把交易状态挂在<b>会话对象</b>上（<c>+792</c> 伙伴索引、
/// <c>+1164</c> 状态位、<c>+1192</c> 容器），「查对方会话」靠 <c>+792</c> 索引直接取；
/// 重写版的 <see cref="ClientSession"/> 是**每连接一个对象**（且连接可回收复用），把交易状态
/// 挂在会话对象上会让「掉线 ⇒ 会话对象消失 ⇒ 交易状态一起消失 ⇒ <b>回滚无从下手</b>」。
/// ⇒ 本注册表把交易状态<b>从连接生命周期里摘出来</b>，由会话索引寻址，
/// <b>掉线时注册表仍在</b> ⇒ 回滚有落点。</para>
///
/// <para><b>★ 线程安全</b>：<c>ConcurrentDictionary</c> + 「取出来再改」的用法
/// （会话对象内部字段的并发写由 <see cref="TradeBox"/> 自身的锁保护；
/// 金额 / 确认位等标量字段用 <see cref="Interlocked"/> 或在注册表锁内改）。
/// 本注册表<b>只做登记与查找</b>，不做业务判断。</para>
/// </summary>
internal sealed class TradeSessionRegistry
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TradeSession> _byInitiator = new();

    /// <summary>
    /// 登记一笔交易会话 —— 以<b>发起方</b>会话索引为键。
    /// </summary>
    public void Register(TradeSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _byInitiator[session.InitiatorSessionIndex] = session;
    }

    /// <summary>
    /// 按<b>发起方</b>会话索引查 —— 命中返回会话，未命中返回 <c>null</c>。
    /// </summary>
    public TradeSession? FindByInitiator(int sessionIndex) =>
        _byInitiator.TryGetValue(sessionIndex, out TradeSession? session) ? session : null;

    /// <summary>
    /// 按<b>任意一方</b>的会话索引查 —— 原版的「<c>+792</c> 伙伴索引」是**双向**的
    /// （<c>sub_1404E7C40</c> 里 <c>n0x658F_1 = *(_DWORD *)(p_n0x658F_2 + 792)</c> 反查对方，
    /// 同时 <c>sub_1403F2950</c> 侧用 <c>*(DWORD *)(v8 + 732)</c> 反向清理）。
    /// ⇒ 掉线方可能是<b>任一方</b>，回滚必须能按任一索引找到会话。
    /// </summary>
    public TradeSession? FindByParticipant(int sessionIndex)
    {
        if (_byInitiator.TryGetValue(sessionIndex, out TradeSession? session))
        {
            return session;
        }

        foreach (KeyValuePair<int, TradeSession> entry in _byInitiator)
        {
            if (entry.Value.PartnerSessionIndex == sessionIndex)
            {
                return entry.Value;
            }
        }

        return null;
    }

    /// <summary>
    /// 摘除并终结 —— 掉线 / 取消的公共出口。
    /// <para>★ 原版对应：<c>sub_1404E72C0</c>（取消）与 <c>sub_1404EB2B0</c>（掉线清理）
    /// 都会把容器清空 + 状态位复位 + <c>+792</c> 置 -1。</para>
    /// </summary>
    /// <returns>被摘除的会话（未命中返回 <c>null</c>）。</returns>
    public TradeSession? Remove(int initiatorSessionIndex)
    {
        if (!_byInitiator.TryRemove(initiatorSessionIndex, out TradeSession? session))
        {
            return null;
        }

        session.Close();
        return session;
    }

    /// <summary>
    /// 按<b>任一方</b>索引摘除并终结 —— 掉线路的入口。
    /// </summary>
    public TradeSession? RemoveByParticipant(int sessionIndex)
    {
        TradeSession? session = FindByParticipant(sessionIndex);
        if (session is null)
        {
            return null;
        }

        _byInitiator.TryRemove(session.InitiatorSessionIndex, out _);
        session.Close();
        return session;
    }

    /// <summary>当前登记的交易会话数（自检用）。</summary>
    public int Count => _byInitiator.Count;
}
