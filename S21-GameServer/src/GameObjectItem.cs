namespace MuServer.GameServer;

/// <summary>
/// ★ <b>GameItem 子对象</b> —— Lua 侧 <c>lpObj.Inventory[i]</c> 取到的那个物品对象。
///
/// <para><b>它包的是什么</b>：<b>312B 背包槽记录本身</b>（<see cref="ItemSlot"/>），不是另一份结构。
/// 判据（三条独立）：① 原版五个取值族的伪码读的都是 <c>a1+6 / +16 / +18 / +20 / +22 / +32 / +36 / +228</c>，
/// 全部落在 312B 内；② sol2 总注册器 <c>sub_14002E120</c> 的 <c>v100</c>(GameItem) 段
/// 77 个属性偏移 0..308 亦全落在 312B 内；③ <c>INVENTORY_SIZE = 239</c>（<c>Define.lua:73</c>）
/// 与本仓既有「<c>sess+1176</c> 起 239 槽 × 312B」逐字吻合。
/// 一手来源见 <c>docs/sol2总注册器_0x14002E120取证_2026-10-12.md</c> §三/§八。</para>
///
/// <para><b>成员范围（实测，不是照官方文档抄）</b>：对活脚本树 <c>Data/Scripts/LuaCalc/</c>
/// （15 个 <c>.lua</c>，剔除 <c>--</c> 注释行、并剔除已否证的 Quest 树）统计对象成员访问，
/// 物品对象真正被用到的只有 <b>3 属性 + 4 方法</b>：</para>
/// <list type="bullet">
/// <item><c>m_Index</c>×2（<c>Damage.lua:24</c> · <c>DeathPenalty.lua:92</c>）</item>
/// <item><c>m_Level</c>×1（<c>DeathPenalty.lua:93</c>）</item>
/// <item><c>m_IsValidItem</c>×1（<c>Damage.lua:26</c>）</item>
/// <item><c>IsItem()</c>×2 · <c>IsPentagramItem()</c>×1 · <c>IsPentagramJewel()</c>×1 ·
/// <c>GetBookSuccessRate()</c>×3</item>
/// </list>
/// <para>官方 GameItem 文档列了 11 个属性（<c>m_Durability</c> / <c>m_Option1..3</c> / <c>m_SocketOption</c> /
/// <c>m_Serial</c> …），注册器里更多达 77 属性 + 106 方法；<b>本类只接活脚本真用的那几个</b> ——
/// 与 <see cref="GameObjectEffectOption"/>「全库只用 8 个 ⇒ 只接 8 个」同一处置。
/// 其余成员未建模即返回 nil 并记账（<c>LuaInterpreter.NoteUnmodelledProperty</c> 同族口径）。</para>
///
/// <para><b>★ 顺带接的同构取值族（4 个）</b>：<c>GetDamageMin</c> / <c>GetDamageMax</c> /
/// <c>GetDefenseSuccessRate</c> / <c>GetDefense</c> 与 <c>GetBookSuccessRate</c> <b>共用同一道三门前置</b>、
/// 只差返回字段（伪码 206/206/205/206/211 字符，逐个一手核对过），
/// 且四者的字段偏移与 sol2 注册表 <c>m_DamageMin</c>@16 / <c>m_DamageMax</c>@18 /
/// <c>m_DefenseSuccessRate</c>@20 / <c>m_Defense</c>@22 <b>逐条吻合</b>（第五源互证）。
/// ⚠ <b>活脚本目前不调这四个</b> ⇒ 接它们属「证据齐、成本近零」而非「有生产调用方」，
/// 与 <see cref="ItemTable.IsSummonClass"/> 那条「调用方状态」注记同一口径，特此登记。</para>
///
/// <para><b>⚠ 已登记偏差（勿当等价）</b>：<c>+228</c>（<c>m_IsValidItem</c>）现由装载期按主码推导
/// （<see cref="InventoryLedger.SetEquipmentOccupiedFlag"/> 族：<c>ItemIndex &lt;= 0x2BFF ? 1 : 0</c>），
/// 而原版由 <c>sub_1404018B0</c> 写/清、且 <c>sub_140393900</c> 失败分支还会<b>主动清零</b>。
/// ⇒ 合法物品两者同为 1，但「原版主动清零」那条路径本仓不复现，
/// 于是 <c>GetBookSuccessRate</c> 等五个取值族在该路径上会<b>偏大</b>（原版返 0，本仓返真值）。</para>
/// </summary>
internal sealed class GameObjectItem
{
    private readonly ItemSlot _slot;
    private readonly ItemTable _table;

    internal GameObjectItem(ItemSlot slot, ItemTable table)
    {
        _slot = slot;
        _table = table;
    }

    // ------------------------------------------------------------------
    //  属性（3 个）—— Lua 名带 m_ 前缀，映射在 LuaInterpreter.BuildItemProxy
    // ------------------------------------------------------------------

    /// <summary><c>m_Index</c> = 槽 <c>+6</c> 物品主码（空槽 <c>0xFFFF</c>）。</summary>
    public int Index => _slot.ItemIndex;

    /// <summary><c>m_Level</c> = 槽 <c>+8</c> 等级（u16 小端，源 <c>a3[1] &gt;&gt; 3 &amp; 0xF</c>）。</summary>
    public int Level => _slot.Level;

    /// <summary>
    /// <c>m_IsValidItem</c> = 槽 <c>+228</c>。★ 2026-10-12 定名（此前记作「装备占用标志」/「暂名」）。
    /// ⚠ 推导来源偏差见类文档末段。
    /// </summary>
    public int IsValidItem => _slot.EquipmentOccupiedFlag;

    // ------------------------------------------------------------------
    //  判定方法（3 个）
    // ------------------------------------------------------------------

    /// <summary>
    /// <b><c>IsItem</c></b> —— 原版 <c>sub_140378EF0</c>（一手伪码，<c>shard_017</c>，142 字符）：
    /// <code>
    /// __int16 n11264 = *(_WORD *)(a1 + 6);
    /// return n11264 &gt;= 0 &amp;&amp; n11264 &lt; 11264;
    /// </code>
    /// ★ <b>纯范围判定，不查 544B 表</b> —— 与 <see cref="IsPentagramItem"/> 的「表项有效」门不是一回事。
    /// ★ <b>按有符号读照抄</b>：主码 <c>0xFFFF</c>（空槽）作 <c>__int16</c> 是 <c>-1</c> ⇒ <c>&gt;= 0</c> 不成立 ⇒ 返回 false，
    /// 正是「空槽不是物品」。若改成无符号比较，<c>0xFFFF &lt; 11264</c> 为假也能得到同结果，
    /// 但 <c>0x8000..0xFFFE</c> 区间两种读法一致、<c>&gt;= 0</c> 那一支才是原版写法 ⇒ 不化简。
    /// </summary>
    public bool IsItem()
    {
        short index = (short)_slot.ItemIndex;
        return index >= 0 && index < ItemTable.Capacity;
    }

    /// <summary>
    /// <b><c>IsPentagramItem</c></b> —— 原版 <c>sub_140379430</c>；判据本体已收拢到
    /// <see cref="ItemTable.IsPentagramItem"/>（与 <see cref="MuunInfoTable.TakesRec260"/> 的 ② 支共用单一承载）。
    /// </summary>
    public bool IsPentagramItem() => _table.IsPentagramItem(_slot.ItemIndex);

    /// <summary>
    /// <b><c>IsPentagramJewel</c></b> —— 原版 <c>sub_140379490</c>；判据本体已收拢到
    /// <see cref="ItemTable.IsPentagramJewel"/>（= <see cref="MuunInfoTable.TakesRec260"/> 的 ③ 支，
    /// 含 <c>idx∈[6649,6652]</c> 那条**绕过所有门**的顶层 OR）。
    /// </summary>
    public bool IsPentagramJewel() => _table.IsPentagramJewel(_slot.ItemIndex);

    // ------------------------------------------------------------------
    //  ★ 2026-10-16「类①八件」之五 —— Lua GameItem 方法
    //  一手来源：原版 sub_140379730 / sub_140379D90 / sub_140379F20 /
    //            sub_14037A020 / sub_14037A0D0（逐个伪码 + 反汇编）
    //  ⚠ 这五件**不在离线伪码库**：库是 2026-09-05 的快照，当时它们**还不是函数**
    //    （后来经递归下降 / 注册器分析补上）⇒ 本仓另行取证后实装。
    //    取证档 = .ida-mcp/_tp/类①八件定名与原版实现_2026-10-16.md
    //  ⚠ 注册名取自 gs_sol2_registrar.tsv 的 v100(GameItem) 段（原名两个拼写照抄不改）；
    //    **活脚本零调用** ⇒ 属「面的余量」而非缺口 —— 与下面「取值族 5 个」同一口径，
    //    这一点在实装轮即登记，避免日后被当成「有生产调用方」。
    //  ⚠ 三个表类判据（IsMasteryItem / IsArtifact / IsEquipamentFlagItem）的**本体已收拢到
    //    <see cref="ItemTable"/>**（与 IsPentagramItem / IsSummonClass 同一处置）；
    //    另两个是**纯硬编码物品号**、不查表，故本体留在本类。
    // ------------------------------------------------------------------

    // ---- IsWing3BoundItem 的字面量（原版 sub_140379D90 的裸常量，照抄不改名）----
    private const int Wing3BoundBaseA = 6574;
    private const int Wing3BoundSpanA = 0x2B;
    private const ulong Wing3BoundMaskA = 0x840000000FFUL;
    private const int Wing3BoundLoneA = 6640;
    private const int Wing3BoundBaseB = 6303;
    private const int Wing3BoundSpanB = 0x24;
    private const ulong Wing3BoundMaskB = 0x1000040001UL;
    private const int Wing3BoundLoneB = 6172;
    private const int Wing3BoundLoneC = 10754;

    // ---- IsRaven 的字面量（原版 sub_14037A0D0 的裸常量）----
    private const int RavenLoneA = 6661;
    private const int RavenRangeBase = 10488;
    private const int RavenRangeSpan = 2;
    private const int RavenLoneB = 10496;

    /// <summary><c>IsMasteryItem</c> —— 原版 <c>sub_140379730</c>；本体在 <see cref="ItemTable.IsMasteryItem"/>。</summary>
    public bool IsMasteryItem() => _table.IsMasteryItem(_slot.ItemIndex);

    /// <summary><c>IsArtifact</c> —— 原版 <c>sub_140379F20</c>；本体在 <see cref="ItemTable.IsArtifact"/>。</summary>
    public bool IsArtifact() => _table.IsArtifact(_slot.ItemIndex);

    /// <summary><c>IsEquipamentFlagItem</c>（★ 原版拼写，少一个 <c>t</c>）—— 原版 <c>sub_14037A020</c>；
    /// 本体在 <see cref="ItemTable.IsEquipamentFlagItem"/>。</summary>
    public bool IsEquipamentFlagItem() => _table.IsEquipamentFlagItem(_slot.ItemIndex);

    /// <summary>
    /// <b><c>IsWing3BoundItem</c></b>（★ 原版拼写）—— 原版 <c>sub_140379D90</c>（105 B，**不在伪码库**）：
    /// <code>
    /// v1 = *(_WORD *)(a1 + 6);                                  // ★ 无符号读
    /// return ( (unsigned __int16)(v1 - 6574) &lt;= 0x2Bu &amp;&amp; _bittest64(&amp;0x840000000FFLL, v1 - 6574) )
    ///     || v1 == 6640
    ///     || ( (unsigned __int16)(v1 - 6303) &lt;= 0x24u &amp;&amp; _bittest64(&amp;0x1000040001LL, v1 - 6303) )
    ///     || v1 == 6172
    ///     || v1 == 10754;
    /// </code>
    /// ★ <b>纯硬编码物品号，不查 544B 表</b> —— 与 <see cref="IsMasteryItem"/> 一族的分水岭。
    /// ★ 位图与基址的**机器展开**（本仓取证档初版手算错两张位图，故把展开结果留在此处备核）：
    /// A 支基 <c>6574</c> · 位 <c>{0..7,38,43}</c> ⇒ 物品 <c>6574..6581 · 6612 · 6617</c>；
    /// B 支基 <c>6303</c> · 位 <c>{0,18,36}</c> ⇒ 物品 <c>6303 · 6321 · 6339</c>。
    /// </summary>
    public bool IsWing3BoundItem()
    {
        ushort index = _slot.ItemIndex;

        // ★ `idx - 基址` **先截成 u16** 再比：小于基址的 idx 会回绕成极大值、上界门自然不成立
        //   —— 照抄原版写法（原版就是 `(unsigned __int16)(v1 - base)` 后再 `_bittest64`）。
        ushort offsetA = (ushort)(index - Wing3BoundBaseA);
        if (offsetA <= Wing3BoundSpanA && ((Wing3BoundMaskA >> offsetA) & 1UL) != 0UL)
        {
            return true;
        }

        if (index == Wing3BoundLoneA)
        {
            return true;
        }

        ushort offsetB = (ushort)(index - Wing3BoundBaseB);
        if (offsetB <= Wing3BoundSpanB && ((Wing3BoundMaskB >> offsetB) & 1UL) != 0UL)
        {
            return true;
        }

        return index == Wing3BoundLoneB || index == Wing3BoundLoneC;
    }

    /// <summary>
    /// <b><c>IsRaven</c></b> —— 原版 <c>sub_14037A0D0</c>（47 B，**不在伪码库**）：
    /// <code>
    /// v1 = *(__int16 *)(a1 + 6);
    /// return v1 == 6661 || (unsigned __int16)(v1 - 10488) &lt;= 2u || v1 == 10496;
    /// </code>
    /// ⇒ 物品号 <c>{6661} ∪ {10488,10489,10490} ∪ {10496}</c>；同样**不查表**。
    /// ★ 原版这里就没有位图（三支是单点与短区间）⇒ 本实现也用字面量，不引位图凑形式。
    /// </summary>
    public bool IsRaven()
    {
        ushort index = _slot.ItemIndex;
        return index == RavenLoneA
            || (ushort)(index - RavenRangeBase) <= RavenRangeSpan
            || index == RavenLoneB;
    }

    // ------------------------------------------------------------------
    //  取值族（5 个）—— 共用一道三门前置
    // ------------------------------------------------------------------

    /// <summary>
    /// 五个取值族共用的前置门。原版逐字（以 <c>sub_14037E5F0</c> 为例，其余四个同形）：
    /// <code>
    /// if ( *(_WORD *)(a1 + 6) &gt; 0x2BFFu || !*(_BYTE *)(a1 + 228) || *(float *)(a1 + 36) == 0.0 )
    ///     return 0;
    /// </code>
    /// 翻译：<b>主码越界</b> ∨ <b><c>m_IsValidItem == 0</c></b> ∨ <b><c>m_Durability == 0.0</c></b> ⇒ 归零。
    /// <para>★ 主码那一项是<b>无符号</b>比较（<c>&gt; 0x2BFFu</c>），与 <see cref="IsItem"/> 的<b>有符号</b>读
    /// 不同轴 —— 两处各照各处的一手写法，不统一、不化简。</para>
    /// <para>★ 耐久那一项是 <b>f32 精确等值</b>比较（原版就是 <c>== 0.0</c>），不引入 epsilon。</para>
    /// </summary>
    private bool ValueGateOpen() =>
        _slot.ItemIndex <= ItemTable.ItemIndexMax
        && _slot.EquipmentOccupiedFlag != 0
        && _slot.Durability != 0.0f;

    /// <summary><c>GetDamageMin</c> —— <c>sub_14037E530</c>：<c>u16(+16)</c> = <c>m_DamageMin</c>。</summary>
    public int GetDamageMin() => ValueGateOpen() ? _slot.GetUInt16(16) : 0;

    /// <summary><c>GetDamageMax</c> —— <c>sub_14037E560</c>：<c>u16(+18)</c> = <c>m_DamageMax</c>。</summary>
    public int GetDamageMax() => ValueGateOpen() ? _slot.GetUInt16(18) : 0;

    /// <summary>
    /// <c>GetDefenseSuccessRate</c> —— <c>sub_14037E5C0</c>：<b><c>u8</c></b><c>(+20)</c> = <c>m_DefenseSuccessRate</c>。
    /// ⚠ <b>本族唯一一个读单字节的</b>（其余四个读 u16）—— 一手伪码
    /// <c>return *(unsigned __int8 *)(a1 + 20);</c>，照抄不按「同构」推定。
    /// </summary>
    public int GetDefenseSuccessRate() => ValueGateOpen() ? _slot.GetByte(20) : 0;

    /// <summary><c>GetDefense</c> —— <c>sub_14037E590</c>：<c>u16(+22)</c> = <c>m_Defense</c>。</summary>
    public int GetDefense() => ValueGateOpen() ? _slot.GetUInt16(22) : 0;

    /// <summary>
    /// <c>GetBookSuccessRate</c> —— <c>sub_14037E5F0</c>：<c>u16(+32) / 6</c>，即
    /// <b><c>m_MagicDamageRate / 6</c></b>（<b>整数除</b>，原版 <c>/ 6u</c>）。
    /// <para>★ 定名后语义读通：<b>法术书成功率</b>，三门不过（主码越界 / 物品无效 / 耐久为 0）⇒ <b>0</b>。
    /// <c>+32</c> 是 544B 物品表 <c>+312</c> 的副本，由 <c>sub_14037A450</c> 写入。</para>
    /// <para>活脚本调用点：<c>SkillDamageCalc.lua:764 / 796 / 831</c>，形态
    /// <c>rate = rate + spellBook:GetBookSuccessRate()</c>，其中
    /// <c>spellBook = lpObj.Inventory[2]</c>（<b>硬编码槽 2</b>）。</para>
    /// </summary>
    public int GetBookSuccessRate() => ValueGateOpen() ? _slot.MagicDamageRate / 6 : 0;
}
