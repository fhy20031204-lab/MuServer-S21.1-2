using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>Slice-L6：GameObject 对象模型</b> —— 脚本里的 <c>lpObj</c> / <c>player</c>。
///
/// <para><b>为什么需要这一层</b>：脚本全库有 <b>815 次属性读 + 3 次属性写</b>
/// （<c>GetUser</c> 103 次）。此前 <c>LuaInterpreter</c> 只能用 <c>DynValue.Nil</c>
/// 顶替 <c>GetUser</c> ⇒ 所有依赖对象的脚本路径全断。本类把
/// 「Lua 侧的属性名」映射到「会话对象上的正确字段」，<b>并保持原版的类型语义</b>。</para>
///
/// <para><b>★ 类型语义为什么必须精确（本轮最重要的订正）</b>：
/// 原版把属性偏移作为闭包 upvalue 交给<b>按类型专用</b>的蹦床
/// （见 <see cref="GameObjectProperties"/>），所以每个属性有<b>固定的读写宽度</b>。
/// 若一律按 <c>int</c> 处理，会出现三类静默错误：</para>
/// <list type="bullet">
/// <item><c>Life</c> / <c>Mana</c> 实为 <b>float</b> —— 按 int 读得到位模式
/// （<c>1000.0f</c> → <c>1148846080</c>），脚本里的血量判断会全错。</item>
/// <item><c>Experience</c> / <c>Money</c> 实为 <b>i64</b> —— 按 int 读会在 21 亿处翻负。</item>
/// <item><c>Level</c> / <c>Map</c> / <c>Type</c> / <c>Class</c> 实为 <b>u16</b> ——
/// 宽度写错会踩到相邻字段（<c>Class</c>=180 紧邻 <c>DBClass</c>=182）。</item>
/// </list>
///
/// <para><b>★ <c>CloseCount</c> / <c>CloseType</c> 的特殊性（本轮新发现）</b>：
/// 它们的 Lua 蹦床是<b>单字节 + 单字符字符串</b>版本（<c>lua_pushlstring(_,1)</c>），
/// 即 Lua 侧看到的是<b>一个字符的字符串</b>，不是数字。而 C++ 内部多处用
/// <c>*(_WORD *)(sess+30) = 261</c> 一次写两字节（<c>0x0105</c> ⇒ 30=5, 31=1），
/// 因为 30/31 是**两个独立的 1 字节字段**被合并存储。
/// ⇒ 本类两者都按 <b>1 字节</b>处理（<c>byte</c>），Lua 桥接层按字符串呈现。</para>
///
/// <para><b>★ 实例同一性（<c>GetUser</c> 缓存）</b>：原版 <c>sub_14003E7E0</c> 把创建出的
/// userdata <c>luaL_ref</c> 缓存在 per-slot 槽位（<c>16*idx+160</c>）
/// ⇒ <b><c>GetUser(i) == GetUser(i)</c> 必须为真</b>（Lua 侧用 <c>==</c> 做身份比较）。
/// 故包装器必须<b>每槽一份、会话期间复用</b>，见 <see cref="GameObjectTable"/>。</para>
///
/// <para><b>⚠ 未实现的属性面（诚实登记）</b>：原版属性表里
/// <c>Index</c> / <c>Name</c> / <c>Account</c> 等
/// <b>没有原始偏移</b>（属派生/字符串类，走另一条注册路径）
/// ⇒ <see cref="TryGet"/> 返回 false 而不是编一个值。</para>
///
/// <para>★ 2026-09-23 第七十七轮订正两处：① 原写「原版 <b>691</b> 条属性」—— 现值 <b>693</b>
/// （第四十一轮补 <c>X@352</c>/<c>Y@354</c>；由 <c>SelfTest</c> 断言 <c>All.Length == 693</c> 钉住）；
/// ② 原文把 <c>X</c>/<c>Y</c> 列进「没有原始偏移」——**已失效**，二者正是那一轮补进来的、
/// 有偏移有类型（<c>I16</c>）。⇒ 本段是「订正了别处、漏订正本处」的又一例。</para>
/// </summary>
internal sealed class GameObject
{
    /// <summary>
    /// 影子缓冲 —— 承载「无会话镜像」的属性（见 <see cref="GameObjectStorage"/> 的两段式说明）。
    /// 大小 = 原生对象块 5808 字节 + 尾部合成影子区（两张屏蔽名单/多公告缓存，见
    /// <see cref="GameObjectProperties.NativeStructSize"/> 与各 Shadow 常量）。
    /// </summary>
    private readonly byte[] _shadow = new byte[GameObjectProperties.StructSize];

    // ================================================================
    //  ★ 技能数组最小模型（两条独立原版数组）
    //
    //  大师技能：obj+1952，120×32B；强化技能：obj+4376，120×32B。
    //  当前数据源尚未逐字段接入，故默认全部为空槽；自检/后续装载器通过下方
    //  internal 注入点写入，避免把零内存误当成技能 0。
    // ================================================================
    private readonly GameObjectMasterSkillSlot[] _masterSkillSlots =
        new GameObjectMasterSkillSlot[GameObjectMasterSkillSlot.SlotCount];
    /// <summary>强化技能 120 槽的只读视图（obj+4376；0x7E 05 计数环消费，第四十五轮）。</summary>
    internal GameObjectEnhanceSkillSlot[] EnhanceSlots => _enhanceSkillSlots;

    private readonly GameObjectEnhanceSkillSlot[] _enhanceSkillSlots =
        new GameObjectEnhanceSkillSlot[GameObjectEnhanceSkillSlot.SlotCount];

    // ================================================================
    //  ★ L4：效果（buff）系统 —— 依据 `CheckEffect` / `CheckEffectByGroup` 的
    //    二进制实现重建的**最小模型**（见 LuaCalcHostApi 的类注释）。
    //
    //    sub_1400398F0(obj, index):
    //        index <= 0x1F3
    //     && (slot = map[3*index]) < 0x38
    //     && effects[slot*40 + 35] != 1
    //    ⇒ 槽表未登记的项必须是「无效槽」（否则零内存会被误判成"全部生效"）。
    //      原版显然是这么初始化的（0xFF 或等价），本模型照此办理。
    // ================================================================

    /// <summary>效果索引上限（含）—— 二进制 <c>n0x1F3 &lt;= 0x1F3</c>。</summary>
    public const int MaxEffectIndex = 0x1F3;

    /// <summary>同时生效的效果槽上限 —— 二进制 <c>&lt; 0x38u</c>。</summary>
    public const int EffectSlotCount = 0x38;

    /// <summary>「效果索引 → 槽号」表每项的字节数 —— 二进制 <c>3 * index</c>。</summary>
    public const int EffectSlotMapStride = 3;

    /// <summary>单个效果项的字节数 —— 二进制 <c>40 * slot</c>。</summary>
    public const int EffectEntrySize = 40;

    /// <summary>效果项内「是否失效」的字节偏移 —— 二进制 <c>+35</c>；<c>!= 1</c> 视为生效。</summary>
    public const int EffectDisabledOffset = 35;

    // ================================================================
    //  效果槽（CEffect）40 字节字段布局 —— 一手证据 sub_1403529F0（槽初始化器）
    //  与 sub_140352EE0 的槽清零段（`*(_DWORD*)(v27+8)=0xFFFF; ...`）。
    //  含义：空槽由 +8 == 0xFFFF 判定（★ 不是靠 +35）。
    // ================================================================

    /// <summary>槽内效果索引（u16）—— <c>0xFFFF</c> = 空槽（★ 分配判据）。</summary>
    public const int EffectIndexOffset = 8;

    /// <summary>槽内子索引（u16）—— 源定义表 <c>+12</c>。</summary>
    public const int EffectSubIndexOffset = 10;

    /// <summary>槽内字段 <c>+12</c>（u8）—— 源定义表 <c>+84</c>。</summary>
    public const int EffectField12Offset = 12;

    /// <summary>槽内类型（u8）—— 源定义表 <c>+88</c>；<c>2</c> = 限时。</summary>
    public const int EffectTypeOffset = 13;

    /// <summary>槽内字段 <c>+14</c>（u8）—— 源定义表 <c>+92</c>。</summary>
    public const int EffectField14Offset = 14;

    /// <summary>持续/起始值（u32）—— 限时时为绝对时间，否则为剩余秒/次数。</summary>
    public const int EffectDurationStartOffset = 15;

    /// <summary>生效量（u32）—— 限时时为 <c>difftime(起始, now)</c>。</summary>
    public const int EffectDurationValueOffset = 19;

    /// <summary>六个效果数值（i16）的起始偏移，步长 2 —— <c>+23/+25/+27/+29/+31/+33</c>。</summary>
    public const int EffectValueOffset = 23;

    /// <summary>效果数值个数 —— 二进制写 6 个 u16。</summary>
    public const int EffectValueCount = 6;

    /// <summary>客户端 Buff 图标值（u8）—— <c>AddEffect</c> 路径恒 <c>255</c>。</summary>
    public const int EffectBuffSendOffset = 36;

    /// <summary>空槽哨兵 —— 二进制 <c>*(_WORD*)(slot+8) == 0xFFFF</c>。</summary>
    public const int EffectFreeSlotSentinel = 0xFFFF;

    private readonly byte[] _effectSlots = new byte[(MaxEffectIndex + 1) * EffectSlotMapStride];
    private readonly byte[] _effects = new byte[EffectSlotCount * EffectEntrySize];
    private int _activeEffects;

    /// <summary>
    /// ★ <c>EffectOption</c> 子对象（父偏移 <see cref="GameObjectEffectOption.ParentOffset"/> = 2436）。
    /// 脚本以 <c>lpObj.EffectOption.AddHPRecoveryRate</c> 形式下钻 —— 代理需再套一层。
    /// </summary>
    internal GameObjectEffectOption EffectOption { get; } = new();

    private readonly List<string> _faults = new();

    internal GameObject(int index, ClientSession? session)
    {
        Index = index;
        Session = session;

        Array.Fill(_masterSkillSlots,
            new GameObjectMasterSkillSlot(GameObjectMasterSkillSlot.Empty, GameObjectMasterSkillSlot.Empty, 0));
        Array.Fill(_enhanceSkillSlots,
            new GameObjectEnhanceSkillSlot(
                GameObjectEnhanceSkillSlot.Empty,
                GameObjectEnhanceSkillSlot.Empty,
                GameObjectEnhanceSkillSlot.Empty,
                0,
                GameObjectEnhanceSkillSlot.DefinitionFree));

        // ★ 槽表必须预置成「无效槽」：原版的判据是 `slot < 0x38`,
        //   而效果项内存为 0 时 `[+35] == 0 != 1` 会判成"生效"。
        //   若不预置，一个刚创建、什么 buff 都没有的角色会被查成"所有效果都生效" ——
        //   这正是不能拿零内存直接当模型的原因。
        _effectSlots.AsSpan().Fill(0xFF);

        // ★ 效果槽的「空槽」判据是 +8 == 0xFFFF（一手 sub_1403529F0 的第一行），
        //   不是 +35 —— 零内存会让 +8 读成 0（=「索引 0 的槽」），分配器就找不到空槽。
        //   +35 = 0（!= 1 即生效）、+36/+37 = 0xFF 是释放态残留值，照抄原版清槽序列的终值。
        for (int slot = 0; slot < EffectSlotCount; slot++)
        {
            WriteEffectSlotU16(slot, EffectIndexOffset, EffectFreeSlotSentinel);
            WriteEffectSlotU8(slot, EffectDisabledOffset, 0);
            WriteEffectSlotU8(slot, EffectBuffSendOffset, 0xFF);
            WriteEffectSlotU8(slot, EffectBuffSendOffset + 1, 0xFF);
        }

        // ★ 耐久减值倍率六列的原生初值（sub_1404A79C0 把 p[825..830] = obj+3300..+3320 一律写 100，
        //   之后重算 pass 只做 +=）。零内存会把 7/9/10..11 号磨损腿的上限算成 0 ⇒ 每拍都扣耐久，
        //   与原版差两个数量级，故必须在这里落初值而不是在使用点兜底。
        foreach (int rateOffset in DurabilityRateOffsets)
        {
            _ = GameObjectStorage.TrySetI32(this, rateOffset, GameObjectProperties.DurabilityRateDefault);
        }
    }

    /// <summary>原码 sub_1404A79C0 写 100 的六列（Weapon/Armor/Wing/Guardian/Pendant/Ring，obj+3300..+3320）。</summary>
    private static readonly int[] DurabilityRateOffsets =
    [
        GameObjectProperties.WeaponDurabilityRate,
        GameObjectProperties.ArmorDurabilityRate,
        GameObjectProperties.WingDurabilityRate,
        GameObjectProperties.GuardianDurabilityRate,
        GameObjectProperties.PendantDurabilityRate,
        GameObjectProperties.RingDurabilityRate,
    ];

    /// <summary>
    /// 注入一项大师技能（当前只供自检与后续数据装载器使用）。
    /// <c>slot</c> 对应原版 120 项数组下标；<c>matchIndex</c> 对应 +10 备用匹配键。
    /// </summary>
    internal bool SetMasterSkillSlot(int slot, int skillIndex, int matchIndex, int level)
    {
        if (slot < 0 || slot >= _masterSkillSlots.Length)
        {
            return false;
        }

        _masterSkillSlots[slot] = new GameObjectMasterSkillSlot(skillIndex, matchIndex, level);
        return true;
    }

    /// <summary>大师技能 120 槽只读遍历（pass#7 <c>sub_1403B4E40</c> 消费）。</summary>
    internal ReadOnlySpan<GameObjectMasterSkillSlot> MasterSkillSlots => _masterSkillSlots;

    internal void ClearSkillSlots()
    {
        Array.Fill(_masterSkillSlots,
            new GameObjectMasterSkillSlot(GameObjectMasterSkillSlot.Empty, GameObjectMasterSkillSlot.Empty, 0));
        Array.Fill(_enhanceSkillSlots,
            new GameObjectEnhanceSkillSlot(
                GameObjectEnhanceSkillSlot.Empty,
                GameObjectEnhanceSkillSlot.Empty,
                GameObjectEnhanceSkillSlot.Empty,
                0,
                GameObjectEnhanceSkillSlot.DefinitionFree));
    }

    /// <summary>注入一项强化技能（当前只供自检与后续数据装载器使用）。</summary>
    internal bool SetEnhanceSkillSlot(
        int slot,
        int skillIndex,
        int matchIndex,
        int group,
        int level,
        int definitionMarker = 0)
    {
        if (slot < 0 || slot >= _enhanceSkillSlots.Length)
        {
            return false;
        }

        _enhanceSkillSlots[slot] = new GameObjectEnhanceSkillSlot(
            skillIndex, matchIndex, group, level, definitionMarker);
        return true;
    }

    /// <summary>
    /// 复刻 <c>sub_1404651C0</c> 的大师技能数组扫描（含 58→40、395→392 重映射）。
    /// </summary>
    internal bool TryFindMasterSkillSlot(int requestedSkillIndex, out GameObjectMasterSkillSlot slot)
    {
        int normalized = GameObjectMasterSkillTable.NormalizeSkillIndex(requestedSkillIndex);
        foreach (GameObjectMasterSkillSlot candidate in _masterSkillSlots)
        {
            if (candidate.SkillIndex == GameObjectMasterSkillSlot.Empty
                || !GameObjectMasterSkillTable.TryGetDefinition(candidate.SkillIndex, out _))
            {
                continue;
            }

            if (candidate.SkillIndex == normalized || candidate.MatchIndex == normalized)
            {
                slot = candidate;
                return true;
            }
        }

        slot = default;
        return false;
    }

    /// <summary>复刻 <c>sub_140465260</c> 的强化技能数组扫描。</summary>
    internal bool TryFindEnhanceSkillSlot(int requestedSkillIndex, int group, out GameObjectEnhanceSkillSlot slot)
    {
        int normalized = GameObjectMasterSkillTable.NormalizeSkillIndex(requestedSkillIndex);
        foreach (GameObjectEnhanceSkillSlot candidate in _enhanceSkillSlots)
        {
            if (candidate.SkillIndex == GameObjectEnhanceSkillSlot.Empty
                || candidate.DefinitionMarker == GameObjectEnhanceSkillSlot.DefinitionFree)
            {
                continue;
            }

            if ((candidate.SkillIndex == normalized || candidate.MatchIndex == normalized)
                && (group == -1 || candidate.Group == group))
            {
                slot = candidate;
                return true;
            }
        }

        slot = default;
        return false;
    }

    /// <summary>对象索引（原版 <c>Index</c>，无偏移 —— 派生自槽位号）。</summary>
    public int Index { get; }

    /// <summary>玩家的网络会话；怪物/NPC 为 null，属性直接存于独立对象缓冲。</summary>
    internal ClientSession? Session { get; }

    /// <summary>越界/非法访问记录（供自检与诊断，不静默吞）。</summary>
    public IReadOnlyList<string> Faults => _faults;

    /// <summary>
    /// ★ 存活判据 —— 复刻 <c>sub_14003E7E0</c> 的 <c>*(int*)(obj+24) == 3</c>。
    ///
    /// <para>⚠ <b>不是</b> <c>CanActInGame()</c>：后者是五重门（还查 <c>+128</c> 类型 ∈ {1,6}、
    /// <c>+30 &lt;= 0</c>、<c>+3432 == 0</c>）。原版 <c>GetUser</c> <b>只查 <c>+24 == 3</c></b>
    /// ⇒ 怪物（<c>Type=2</c>）与 NPC（<c>Type=3</c>）也能通过 <c>GetUser</c>。
    /// 这是<b>刻意复刻</b>，不是疏漏 —— 脚本里确有对怪物对象调 <c>GetUser</c> 的路径。</para>
    /// </summary>
    /// <summary>
    /// ★ <b><c>CheckEffect(index)</c></b> —— 复刻 <c>sub_1400398F0</c>。
    /// <code>index &lt;= 0x1F3 &amp;&amp; (slot = map[3*index]) &lt; 0x38 &amp;&amp; effects[slot*40+35] != 1</code>
    /// </summary>
    public bool CheckEffect(int index)
    {
        if (index < 0 || index > MaxEffectIndex)
        {
            return false;
        }

        int slot = _effectSlots[index * EffectSlotMapStride];
        if (slot >= EffectSlotCount)
        {
            return false;
        }

        return _effects[(slot * EffectEntrySize) + EffectDisabledOffset] != 1;
    }

    /// <summary>
    /// ★ <b><c>CheckEffectByGroup(group)</c></b> —— 复刻 <c>sub_140039930 → sub_1403536B0</c>。
    ///
    /// <para>原版先查<b>全局</b>「组 → 效果索引列表」表 <c>qword_140BCC528</c>（每项 3 个字，
    /// 取 <c>[0]</c>=首、<c>[1]</c>=尾），再对列表里每个索引做与 <see cref="CheckEffect"/> 相同的检查；
    /// 命中即真。该表由配置加载（本仓库未建模）。</para>
    ///
    /// <para>已装载 Effect.txt 的 Group 被写入实例 +10；扫描已占用且 +35 != 1 的槽，
    /// 可直接判定当前组归属，不依赖另建反向索引。</para>
    /// </summary>
    public bool CheckEffectByGroup(int group)
    {
        if (group < 0 || group > MaxEffectIndex)
        {
            return false;
        }

        return _activeEffects > 0 && GroupContainsActive(group);
    }

    private bool GroupContainsActive(int group)
    {
        for (int slot = 0; slot < EffectSlotCount; slot++)
        {
            if (ReadEffectSlotU16(slot, EffectIndexOffset) != EffectFreeSlotSentinel
                && ReadEffectSlotU16(slot, EffectSubIndexOffset) == group
                && ReadEffectSlotU8(slot, EffectDisabledOffset) != 1) { return true; }
        }
        return false;
    }

    /// <summary>
    /// ★ <b><c>CheckEnhanceLevel()</c></b> —— 复刻 <c>sub_14003DB20</c>。
    ///
    /// <para><code>
    /// flagA &amp;&amp; flagB
    ///   &amp;&amp; Level       &gt;= 400        // 偏移 184，I16
    ///   &amp;&amp; ChangeUp    &gt;= 3          // 偏移 183，U8（原版写的是 `&gt;=2 &amp;&amp; ... &amp;&amp; &gt;=3`，等价于 &gt;=3）
    ///   &amp;&amp; MasterLevel &gt;= threshold  // 偏移 1924，I32
    /// </code></para>
    ///
    /// <para>⚠ 两个全局开关与阈值<b>未经 live 取证</b>；默认关闭 ⇒ 恒 <c>false</c>。
    /// 详见 <see cref="LuaCalcHostApi.EnhanceEnabled"/>。</para>
    /// </summary>
    public bool CheckEnhanceLevel()
    {
        if (!LuaCalcHostApi.EnhanceEnabled)
        {
            return false;
        }

        if (!TryGet("Level", out object? levelRaw) || levelRaw is null
            || Convert.ToInt32(levelRaw) < EnhanceMinLevel)
        {
            return false;
        }

        if (!TryGet("ChangeUp", out object? changeUpRaw) || changeUpRaw is null
            || Convert.ToInt32(changeUpRaw) < EnhanceMinChangeUp)
        {
            return false;
        }

        if (!TryGet("MasterLevel", out object? masterRaw) || masterRaw is null)
        {
            return false;
        }

        return Convert.ToInt32(masterRaw) >= LuaCalcHostApi.EnhanceMasterLevelMin;
    }

    /// <summary>
    /// ★ <b><c>CheckDuel(other)</c></b> —— 复刻 <c>sub_14003E790</c>。
    ///
    /// <para><code>
    /// if (obj.Type == 1 &amp;&amp; other.Type == 1) {          // 双方都得是玩家（偏移 128，U16）
    ///   a = obj.DuelUser;                                // 偏移 1384，I32
    ///   b = other.DuelUser;
    ///   if (a &lt;= 0x658F &amp;&amp; b &lt;= 0x658F
    ///    &amp;&amp; a == other.Index &amp;&amp; b == obj.Index)        // ★ 必须**互相**登记
    ///     return true;
    /// }
    /// return false;
    /// </code></para>
    ///
    /// <para>★★ 三处偏移与 691 表吻合：<c>Type@128</c> · <c>DuelUser@1384</c> · 上界 <c>0x658F</c>。</para>
    /// </summary>
    public bool CheckDuelWith(GameObject other)
    {
        if (!TryGet("Type", out object? myTypeRaw) || myTypeRaw is null
            || Convert.ToInt32(myTypeRaw) != ObjectTypeUser)
        {
            return false;
        }

        if (!other.TryGet("Type", out object? otherTypeRaw) || otherTypeRaw is null
            || Convert.ToInt32(otherTypeRaw) != ObjectTypeUser)
        {
            return false;
        }

        if (!TryGet("DuelUser", out object? myPartnerRaw) || myPartnerRaw is null
            || !other.TryGet("DuelUser", out object? otherPartnerRaw) || otherPartnerRaw is null)
        {
            return false;
        }

        int mine = Convert.ToInt32(myPartnerRaw);
        int theirs = Convert.ToInt32(otherPartnerRaw);

        // 索引范围门（二进制 `<= 0x658F`）
        if (mine < 0 || mine > GameObjectProperties.SlotMaxIndex
            || theirs < 0 || theirs > GameObjectProperties.SlotMaxIndex)
        {
            return false;
        }

        return mine == other.Index && theirs == Index;
    }

    /// <summary>
    /// ★ <b><c>GetMountIndex()</c></b> —— 复刻 <c>sub_14003F4D0</c>（逐字，自伪码库 shard_002 直取）。
    ///
    /// <para><code>
    /// v1 = *(u8*)(*(u8*)(a1+1363) + a1 + 1360);   // 槽号 = PetItemSwitch(1363) 索引 +1360 槽号映射表
    /// if ((u8)(v1 - 12) > 0xE2) return -1;         // 槽域 [12, 238]（0xE2=226；u8 回绕同时拦下 slot&lt;12）
    /// v2 = 312*v1 + *(u64*)(a1 + 1176);            // 槽址 = 背包基址 + 312×槽号
    /// if (!v2) return -1;
    /// code = *(u16*)(v2 + 6);                      // 槽+6 = 物品主码
    /// if ((u16)code > 0x2BFF) return -1;
    /// return code;
    /// </code></para>
    ///
    /// <para>★★ <b>1360 那条的读法（本轮订正）</b>：<c>*(u8*)(a1+1360)</c> <b>不是</b>「背包基址低字节」，
    /// 而是 <c>obj+1360</c> 处一张<b>槽号映射字节表</b>，以 <c>PetItemSwitch</c>（0/1=未骑/骑乘）为下标。
    /// 该偏移<b>没有</b> Lua 属性绑定（不在 691 表里）⇒ 属影子缓冲直读，生产写者未接线前恒 0。
    /// ⇒ 未骑乘（PetItemSwitch=0 且映射表[0]=0）时 slot=0，被域门判 -1 —— 与「无坐骑 ⇒ -1」语义一致。</para>
    ///
    /// <para>★★★ <b>交叉验证（三源吻合）</b>：域门 <c>[12, 238]</c> 恰是背包的<b>非装备区</b>
    /// （<see cref="InventoryLedger.SlotCount"/> = 239 槽，0..11 为装备位）—— 坐骑槽在背包主体区；
    /// 槽长 <c>312×slot</c> 与槽内 <c>+6</c> 主码、上限 <c>0x2BFF</c> 与 <see cref="ItemRecordDecoder.ItemIndexMax"/>
    /// 逐字吻合。这是对「属性→背包→物品码」链路的又一次独立印证。</para>
    ///
    /// <para>⚠ 官方文档写「未装备返回 0」，与二进制 <c>return 0xFFFFFFFF(-1)</c> <b>冲突</b> ——
    /// 按本项目取信顺序（二进制 &gt; 文档），<b>以 -1 为准</b>（已登记，见规格 §十九.5）。</para>
    /// </summary>
    /// <returns>坐骑物品主码；未骑乘/槽域外/背包未装载/空槽/主码越界 ⇒ <c>-1</c>。</returns>
    public int GetMountIndex()
    {
        // PetItemSwitch（+1363, U8）—— 691 表内、无会话镜像 ⇒ 影子缓冲
        if (!TryGet("PetItemSwitch", out object? switchRaw) || switchRaw is null)
        {
            return -1;
        }

        int slotMapIndex = Convert.ToInt32(switchRaw) & 0xFF;
        // 槽号映射表（obj+1360，无 Lua 绑定 ⇒ 影子直读）
        int slot = _shadow[MountSlotMapOffset + slotMapIndex];

        // 域门：(u8)(slot - 12) > 0xE2 ⇒ slot ∈ [12, 238]；u8 回绕天然拦下 slot < 12
        if (unchecked((byte)(slot - MountSlotMin)) > MountSlotRangeMax)
        {
            return -1;
        }

        // 背包未装载（选角前 Session.Inventory == null）⇒ 原版 *(u64*)(obj+1176)==0 分支
        ItemSlot[]? inventory = Session?.Inventory;
        if (inventory is null || slot >= inventory.Length)
        {
            return -1;
        }

        int code = inventory[slot].ItemIndex;   // 槽 +6（u16，小端）
        if ((ushort)code > ItemRecordDecoder.ItemIndexMax)
        {
            return -1;
        }

        return code;
    }

    /// <summary>对象类型「玩家」—— <c>Define.lua</c> 的 <c>OBJECT_USER</c>（二进制 <c>== 1</c>）。</summary>
    public const int ObjectTypeUser = 1;
    public const int ObjectTypeMonster = 2;
    public const int ObjectTypeNpc = 3;

    /// <summary>骑宠槽号映射表基址（<c>obj+1360</c>；无 Lua 绑定 ⇒ 影子直读）。</summary>
    public const int MountSlotMapOffset = 1360;

    /// <summary>骑宠槽域下沿（含）—— 二进制 <c>v1 - 12</c>。</summary>
    public const int MountSlotMin = 12;

    /// <summary>骑宠槽域宽（二进制 <c>0xE2</c> = 226）⇒ 上沿（含）= 12+226 = 238。</summary>
    public const int MountSlotRangeMax = 0xE2;

    /// <summary>强化等级判定的最低等级（二进制 <c>&gt;= 400</c>）。</summary>
    public const int EnhanceMinLevel = 400;

    /// <summary>强化等级判定的最低 ChangeUp（二进制等价于 <c>&gt;= 3</c>）。</summary>
    public const int EnhanceMinChangeUp = 3;

    /// <summary>
    /// ★ 第一百零七轮：任务状态位图基址（<c>obj+1816</c>；无 Lua 绑定 ⇒ 影子直读）。
    /// <para>旁证：属性表 <c>LoadWarehouse</c>@1812(I32) 与 <c>SendQuestInfo</c>@1866(Bool) 之间
    /// 正好 50 B 空隙 = 2 bit × 200 任务 ÷ 8。取证见 <see cref="QuestProtocol"/> 类注释。</para>
    /// </summary>
    public const int QuestBitfieldOffset = QuestProtocol.BitfieldOffset;

    /// <summary>任务状态位图字节数（= <see cref="QuestProtocol.BitfieldBytes"/>）。</summary>
    public const int QuestBitfieldBytes = QuestProtocol.BitfieldBytes;

    /// <summary>
    /// ★ 第一百零七轮：任务状态位图视图（<c>obj+1816..1865</c>）—— 0xA0 回显 / 0xA2 置位共用。
    /// </summary>
    internal Span<byte> QuestBitfield => Session?.QuestState is { } state
        ? state : _shadow.AsSpan(QuestBitfieldOffset, QuestBitfieldBytes);

    /// <summary>当前生效的效果数（供自检与观测）。</summary>
    public int ActiveEffectCount => _activeEffects;

    /// <summary>
    /// ★ 仅供自检：登记一个生效效果（分配槽 + 写槽表）。
    /// <para>本轮已改为<b>走忠实路径</b>（<see cref="TryAddEffect"/>）—— 此前它自己算
    /// <c>slot = _activeEffects</c>，与二进制的 first-fit 分配器<b>不一致</b>，
    /// 会让「槽分配」这件事在自检里被验成假象。</para>
    /// </summary>
    internal bool AddEffectForTest(int index)
        => TryAddEffect(type: 0, index: index, count: 1, v1: 0, v2: 0, v3: 0, v4: 0, v5: 0, v6: 0);

    /// <summary>
    /// ★ <c>sub_140353530</c> 的摘除腿（技能取消 <c>0x1B</c> 的下一步）：按 effect Index 走反查表
    /// （3B/项）→ 槽 → 校验槽内 <c>+8 == index</c>，然后 <c>+35 = 1</c>、清
    /// <c>+8/+10</c>（写 <c>0xFFFF</c>）、<c>+12..+14</c>、<c>+15..+22</c>、<c>+23..+30</c>、<c>+31..+34</c>，
    /// <c>+36/+37</c> 写 <c>0xFF</c>，最后把反查表三项清 <c>0xFF</c>。
    /// <para>⚠ 原生清槽前还调 <c>sub_140354C90</c>（分组视图）与 <c>sub_140357200</c>（781 行 per-class Buff 帧）；
    /// 本仓未建模 ⇒ 调用方只记账不伪造帧。</para>
    /// </summary>
    /// <returns><c>false</c> = Index 越界 / 反查表未命中 / 槽内索引不符（原生三种 return 0）。</returns>
    internal bool TryRemoveEffect(int index)
    {
        if (index < 0 || index > MaxEffectIndex)
        {
            return false;
        }

        int slot = _effectSlots[index * EffectSlotMapStride];
        if (slot >= EffectSlotCount || ReadEffectSlotU16(slot, EffectIndexOffset) != (ushort)index)
        {
            return false;
        }

        WriteEffectSlotU8(slot, EffectDisabledOffset, 1);
        ClearEffectSlot(slot);
        _effectSlots.AsSpan(index * EffectSlotMapStride, EffectSlotMapStride).Fill(0xFF);
        if (_activeEffects > 0)
        {
            _activeEffects--;
        }

        return true;
    }

    /// <summary>
    /// ★ 仅供自检：把一个已生效效果标记为失效（写 <c>[+35] = 1</c>）。
    /// 用于验证 <c>!= 1</c> 这一判据真的被遵守。
    /// </summary>
    internal bool DisableEffectForTest(int index)
    {
        if (index < 0 || index > MaxEffectIndex)
        {
            return false;
        }

        int slot = _effectSlots[index * EffectSlotMapStride];
        if (slot >= EffectSlotCount)
        {
            return false;
        }

        _effects[(slot * EffectEntrySize) + EffectDisabledOffset] = 1;
        return true;
    }

    /// <summary>
    /// ★★ <b><c>AddEffect</c>（复刻 <c>sub_140039730</c> → <c>sub_140352EE0</c> + <c>sub_1403529F0</c>）</b>
    ///
    /// <para><b>Lua 签名</b>（官方文档 14 参，与二进制形参向量逐个对上）：
    /// <c>AddEffect(lpObj, type, index, count, v1, v2, v3, v4, v5, v6, buffSendValue, attackerIndex, rmv)</c>。
    /// ⚠ <b><c>type</c></b> 在二进制里<b>不是「效果类型」而是布尔</b>：<c>LOB(byte) = (type != 0)</c>，
    /// 只决定「是否走调用方给的 <c>count</c>」。</para>
    ///
    /// <para><b>门控顺序（逐条复刻）</b>：</para>
    /// <list type="number">
    /// <item><b>概率门</b> <c>rmv != -1 &amp;&amp; rand()%100 &gt;= rmv</c> ⇒ 失败（<c>-1</c> 必成、<c>0</c> 必败）。</item>
    /// <item><b>索引域</b> <c>index &gt; 0x1F3</c> ⇒ 失败。</item>
    /// <item><b>定义表自索引</b>：表已装载时要求 <c>记录.自索引 == index</c>；未装载走「无表」路径（已登记分叉）。</item>
    /// <item><b>同索引已存在</b> ⇒ <b>并非拒绝而是刷新</b>：槽内索引 <c>&gt;= 0x1F4</c>，
    /// 或「同索引且四值中<b>任一</b>比现有槽值小」⇒ 拒绝；否则标失效 → 清槽 → 重初始化。</item>
    /// <item><b>分配</b>：无同索引 ⇒ 从槽 0 起 first-fit 找 <c>+8 == 0xFFFF</c>；56 槽全满 ⇒ 失败。</item>
    /// </list>
    ///
    /// <para><b>⚠ 已登记分叉（表未装载/空表）</b>：跳过自索引门、槽类型 <c>+13</c> 取 <c>0</c>、
    /// 持续与四值全用调用方实参 —— <b>这不是原版行为</b>。定义表的生产装载见
    /// <c>GameServerHost</c> ← <c>sub_140352BB0</c>（<see cref="GameObjectEffectTable.LoadFromEffectTable"/>）。</para>
    /// </summary>
    /// <returns>成功 = true（原版 1）；任一门未过 = false（原版 0）。</returns>
    public bool TryAddEffect(
        int type,
        int index,
        int count,
        int v1, int v2, int v3, int v4, int v5, int v6,
        int buffSendValue = 255,
        int attackerIndex = 0,
        int rmv = GameObjectEffectTable.UseArgument)
    {
        if (index < 0 || index > MaxEffectIndex)
        {
            return false;
        }

        // ② 概率门（原版 AddEffect 的第一行，先于一切对象检查）
        if (!PassesRemovalGate(Random.Shared.Next(100), rmv))
        {
            return false;
        }

        // ③ 定义表（生产装载见 GameServerHost ← sub_140352BB0；未装载 ⇒ 走「无表」路径）
        bool hasDefinition = GameObjectEffectTable.TryGet(index, out GameObjectEffectTable.Definition definition);
        bool typeBool = type != 0;

        // ④ 持续时长：typeBool 或表无默认 ⇒ 用 count；限时 ⇒ now + 表值
        int duration;
        if (typeBool || !hasDefinition || definition.Duration == GameObjectEffectTable.UseArgument)
        {
            duration = count;
        }
        else if (definition.Type == GameObjectEffectTable.TypeTimed)
        {
            duration = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + definition.Duration);
        }
        else
        {
            duration = definition.Duration;
        }

        int rv1 = ResolveValue(hasDefinition, 0, v1, definition);
        int rv2 = ResolveValue(hasDefinition, 1, v2, definition);
        int rv3 = ResolveValue(hasDefinition, 2, v3, definition);
        int rv4 = ResolveValue(hasDefinition, 3, v4, definition);

        int slotType = hasDefinition ? definition.Type : 0;
        int subIndex = hasDefinition ? definition.SubIndex : 0;
        int field12 = hasDefinition ? definition.Field84 : 0;
        int field14 = hasDefinition ? definition.Field92 : 0;

        // ⑥ 同索引已存在 ⇒ 比强弱后刷新
        int existing = FindEffectSlot(index);
        if (existing >= 0)
        {
            int slotIndex = ReadEffectSlotU16(existing, EffectIndexOffset);
            bool weaker = (ushort)rv1 < ReadEffectSlotU16(existing, EffectValueOffset)
                || (ushort)rv2 < ReadEffectSlotU16(existing, EffectValueOffset + 2)
                || (ushort)rv3 < ReadEffectSlotU16(existing, EffectValueOffset + 4)
                || (ushort)rv4 < ReadEffectSlotU16(existing, EffectValueOffset + 6);

            if (slotIndex >= MaxEffectIndex + 1 || (slotIndex == index && weaker))
            {
                return false;
            }

            WriteEffectSlotU8(existing, EffectDisabledOffset, 1);
            ClearEffectSlot(existing);
            if (!InitEffectSlot(existing, index, subIndex, field12, slotType, field14,
                    duration, [rv1, rv2, rv3, rv4, v5, v6], buffSendValue))
            {
                return false;
            }

            WriteEffectSlotMap(index, existing);
            return true;
        }

        // ⑦ first-fit 找空槽
        int slot = AllocFreeEffectSlot();
        if (slot < 0)
        {
            return false;
        }

        if (!InitEffectSlot(slot, index, subIndex, field12, slotType, field14,
                duration, [rv1, rv2, rv3, rv4, v5, v6], buffSendValue))
        {
            return false;
        }

        WriteEffectSlotMap(index, slot);
        _activeEffects++;
        return true;
    }

    /// <summary>
    /// ★ <b>概率门判据（纯函数）</b> —— 复刻 <c>sub_140039730</c> 的
    /// <c>if (!a1 || (a13 != -1 &amp;&amp; rand() % 100 &gt;= a13)) return 0;</c>
    ///
    /// <para><b>为什么单独抽出来</b>：<c>rand()%100</c> 让边界<b>不可确定地观测</b> ——
    /// 第一版测试写「<c>rmv=0</c> ⇒ 必败」，而把判据改成 <c>&gt;</c> 后它<b>仍然通过</b>
    /// （只有 <c>rand()==0</c> 那 1% 才会露馅）⇒ 变异检查当场证明该断言<b>测不出</b>这个改动。
    /// 抽成纯函数后可以对 <c>roll</c> 穷举 0..99，把谓词钉死。</para>
    /// </summary>
    /// <param name="roll"><c>rand()%100</c> 的取值（0..99）。</param>
    /// <param name="rmv">调用方给的 <c>rmv</c>；<c>-1</c> = 必定成功。</param>
    /// <returns>放行 = true（原版<b>未</b> <c>return 0</c>）。</returns>
    internal static bool PassesRemovalGate(int roll, int rmv)
        => rmv == GameObjectEffectTable.UseArgument || roll < rmv;

    /// <summary>定义表覆盖规则：<c>-1</c>（或表未装载）⇒ 用调用方实参。</summary>
    private static int ResolveValue(
        bool hasDefinition, int ordinal, int argument, GameObjectEffectTable.Definition definition)
    {
        if (!hasDefinition || definition.ValueDefaults.Length <= ordinal)
        {
            return argument;
        }

        int fromTable = definition.ValueDefaults[ordinal];
        return fromTable == GameObjectEffectTable.UseArgument ? argument : fromTable;
    }

    /// <summary>
    /// 查「该索引当前占用的槽」—— ★ <b>经槽表</b>（<c>map[3*index]</c>），复刻原版的索引→槽查找，
    /// 并核对槽内索引确实等于它（防槽表脏数据）。无 ⇒ <c>-1</c>。
    ///
    /// <para>⚠ 这里<b>不</b>按 <c>+35 == 1</c> 过滤：原版那条查找是表驱动，
    /// 失效位只在 <see cref="CheckEffect"/> 里判；过滤掉会让「失效后再加同索引」
    /// 走成「分配新槽」，与「刷新复用原槽」的原版语义不符。</para>
    /// </summary>
    private int FindEffectSlot(int index)
    {
        int slot = _effectSlots[index * EffectSlotMapStride];
        if (slot < EffectSlotCount && ReadEffectSlotU16(slot, EffectIndexOffset) == (ushort)index)
        {
            return slot;
        }

        return -1;
    }

    /// <summary>first-fit 找空槽（<c>+8 == 0xFFFF</c>）；全满 ⇒ <c>-1</c>。</summary>
    private int AllocFreeEffectSlot()
    {
        for (int slot = 0; slot < EffectSlotCount; slot++)
        {
            if (ReadEffectSlotU16(slot, EffectIndexOffset) == EffectFreeSlotSentinel)
            {
                return slot;
            }
        }
        return -1;
    }

    /// <summary>
    /// 清空一个效果槽 —— 复刻 <c>sub_140352EE0</c> 替换旧效果前的清零序列：
    /// <c>+8=0xFFFF, +12=0, +14=0, +15..22=0, +23..30=0, +31..34=0, +35=0x00(经 WORD 0xFF00), +37=0xFF</c>。
    /// </summary>
    private void ClearEffectSlot(int slot)
    {
        WriteEffectSlotU16(slot, EffectIndexOffset, EffectFreeSlotSentinel);
        WriteEffectSlotU16(slot, EffectSubIndexOffset, EffectFreeSlotSentinel);
        WriteEffectSlotU16(slot, EffectField12Offset, 0);
        WriteEffectSlotU8(slot, EffectField14Offset, 0);
        WriteEffectSlotU32(slot, EffectDurationStartOffset, 0);
        WriteEffectSlotU32(slot, EffectDurationValueOffset, 0);
        WriteEffectSlotU32(slot, EffectValueOffset, 0);
        WriteEffectSlotU32(slot, EffectValueOffset + 4, 0);
        WriteEffectSlotU32(slot, EffectValueOffset + 8, 0);
        WriteEffectSlotU32(slot, EffectValueOffset + 10, 0);
        WriteEffectSlotU8(slot, EffectDisabledOffset, 0);
        WriteEffectSlotU8(slot, EffectBuffSendOffset, 0xFF);
        WriteEffectSlotU8(slot, EffectBuffSendOffset + 1, 0xFF);
    }

    /// <summary>
    /// 初始化效果槽 —— 复刻 <c>sub_1403529F0</c>（逐行）。
    ///
    /// <para>★ 首个判据是 <c>+8 == 0xFFFF</c>（空槽），<b>不是</b> <c>+35</c>。
    /// 限时（<c>type == 2</c>）时 <c>+15</c> 存<b>绝对截止时间</b>、<c>+19</c> 存<b>剩余秒数</b>，
    /// 且剩余 <c>&lt;= 0</c> 直接失败；非限时时 <c>+15 = 0</c>、<c>+19 = duration</c>。</para>
    /// </summary>
    private bool InitEffectSlot(
        int slot,
        int index,
        int subIndex,
        int field12,
        int type,
        int field14,
        int duration,
        int[] values,
        int buffSendValue)
    {
        if (ReadEffectSlotU16(slot, EffectIndexOffset) != EffectFreeSlotSentinel)
        {
            return false;
        }

        int start = 0;
        int value;
        if (type == GameObjectEffectTable.TypeTimed)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            start = duration;
            value = (int)(duration - now);
            if (value <= 0)
            {
                return false;   // 已过期 ⇒ 不落槽
            }
        }
        else
        {
            value = duration;
        }

        WriteEffectSlotU8(slot, EffectField14Offset, (byte)field14);
        for (int i = 0; i < EffectValueCount && i < values.Length; i++)
        {
            WriteEffectSlotU16(slot, EffectValueOffset + (i * 2), (ushort)values[i]);
        }

        WriteEffectSlotU8(slot, EffectBuffSendOffset, (byte)buffSendValue);
        WriteEffectSlotU16(slot, EffectIndexOffset, (ushort)index);
        WriteEffectSlotU16(slot, EffectSubIndexOffset, (ushort)subIndex);
        WriteEffectSlotU8(slot, EffectField12Offset, (byte)field12);
        WriteEffectSlotU8(slot, EffectTypeOffset, (byte)type);
        WriteEffectSlotU32(slot, EffectDurationStartOffset, (uint)start);
        WriteEffectSlotU32(slot, EffectDurationValueOffset, (uint)value);
        WriteEffectSlotU8(slot, EffectBuffSendOffset + 1, 0xFF);
        return true;
    }

    /// <summary>写「索引 → 槽」表项 —— 复刻 <c>map[3*i] = slot; *(u16*)(map+3*i+1) = index</c>。</summary>
    private void WriteEffectSlotMap(int index, int slot)
    {
        int at = index * EffectSlotMapStride;
        _effectSlots[at] = (byte)slot;
        BinaryPrimitives.WriteUInt16LittleEndian(_effectSlots.AsSpan(at + 1, 2), (ushort)index);
    }

    /// <summary>
    /// ★ 仅供自检：读「索引 → 槽」表里的槽号（<c>map[3*index]</c>）。
    /// <para>让断言能钉在<b>下标</b>上（first-fit 给的是哪个槽），而不只是「读写往返自洽」。</para>
    /// </summary>
    internal int EffectSlotOf(int index) => _effectSlots[index * EffectSlotMapStride];

    /// <summary>★ 仅供自检：读效果槽的 40 字节原始内容 —— 用于逐个钉住字段偏移。</summary>
    internal byte[] EffectSlotRaw(int slot)
        => _effects.AsSpan(slot * EffectEntrySize, EffectEntrySize).ToArray();

    /// <summary>★ 仅供自检：当前第一个空槽（<c>+8 == 0xFFFF</c>）；无 ⇒ <c>-1</c>。</summary>
    internal int FirstFreeEffectSlot => AllocFreeEffectSlot();

    /// <summary>★ 仅供自检：已占用的槽数（按 <c>+8 != 0xFFFF</c> 扫，不依赖计数器）。</summary>
    internal int AllocatedEffectSlots
    {
        get
        {
            int n = 0;
            for (int slot = 0; slot < EffectSlotCount; slot++)
            {
                if (ReadEffectSlotU16(slot, EffectIndexOffset) != EffectFreeSlotSentinel)
                {
                    n++;
                }
            }
            return n;
        }
    }

    private ushort ReadEffectSlotU16(int slot, int offset)
        => BinaryPrimitives.ReadUInt16LittleEndian(_effects.AsSpan((slot * EffectEntrySize) + offset, 2));

    private void WriteEffectSlotU16(int slot, int offset, ushort value)
        => BinaryPrimitives.WriteUInt16LittleEndian(_effects.AsSpan((slot * EffectEntrySize) + offset, 2), value);

    private void WriteEffectSlotU32(int slot, int offset, uint value)
        => BinaryPrimitives.WriteUInt32LittleEndian(_effects.AsSpan((slot * EffectEntrySize) + offset, 4), value);

    private byte ReadEffectSlotU8(int slot, int offset) => _effects[(slot * EffectEntrySize) + offset];

    private void WriteEffectSlotU8(int slot, int offset, byte value)
        => _effects[(slot * EffectEntrySize) + offset] = value;

    public bool IsAlive => GameObjectStorage.TryGetI32(this, GameObjectProperties.Connected, out int state)
        && state == (int)SessionState.InGame;

    // ---- 供 GameObjectStorage 使用的底层原语（internal，不进公共面）----

    /// <summary>取影子缓冲中从 <paramref name="offset"/> 起的切片。</summary>
    internal Span<byte> Shadow(int offset) => _shadow.AsSpan(offset);

    /// <summary>边界检查（越界即记账并返回 false）。</summary>
    internal bool CheckBounds(int offset, int width)
    {
        if (offset < 0 || width <= 0 || offset + width > _shadow.Length)
        {
            _faults.Add($"offset {offset} width {width} out of bounds (struct {_shadow.Length})");
            return false;
        }
        return true;
    }

    // ================================================================
    //  Lua 属性读写
    // ================================================================

    /// <summary>
    /// 按 <paramref name="name"/> 读属性 —— 复刻蹦床的 GET 分支。
    /// </summary>
    /// <param name="name">脚本里写的属性名（<c>lpObj.Life</c> 的 <c>Life</c>）。</param>
    /// <param name="value">
    /// 读出的值，按 <see cref="GameObjectProperties.Kind"/> 归一：
    /// <list type="bullet">
    /// <item><c>I32/U32/I16/U16/I64</c> → <see cref="int"/> / <see cref="uint"/> /
    /// <see cref="short"/> / <see cref="ushort"/> / <see cref="long"/></item>
    /// <item><c>F32</c> → <see cref="float"/></item>
    /// <item><c>Bool</c> → <see cref="bool"/></item>
    /// <item><c>U8</c> → <see cref="byte"/></item>
    /// <item><c>Char</c> → <see cref="string"/>（1 字符，复刻 <c>lua_pushlstring(_,1)</c>）</item>
    /// </list>
    /// </param>
    /// <returns>属性已建模 = true；无此属性/未建模 = false（调用方应返回 Lua <c>nil</c>）。</returns>
    public bool TryGet(string name, out object? value)
    {
        value = null;
        // These are native string members, omitted from the generated numeric
        // offset table. Read the same identity used by login/character selection.
        if (name == "Name" && Session is { } namedSession)
        {
            value = namedSession.CharacterName ?? string.Empty;
            return true;
        }
        if (name == "Account" && Session is { } accountSession)
        {
            value = accountSession.AccountId ?? string.Empty;
            return true;
        }
        GameObjectProperties.Binding? binding = GameObjectProperties.Find(name);
        if (binding is null)
        {
            return false;
        }

        switch (binding.Value.Kind)
        {
            case GameObjectProperties.Kind.I32:
                if (GameObjectStorage.TryGetI32(this, binding.Value.Offset, out int i32)) { value = i32; return true; }
                return false;
            case GameObjectProperties.Kind.U32:
                if (GameObjectStorage.TryGetU32(this, binding.Value.Offset, out uint u32)) { value = u32; return true; }
                return false;
            case GameObjectProperties.Kind.I16:
                if (GameObjectStorage.TryGetI16(this, binding.Value.Offset, out short i16)) { value = i16; return true; }
                return false;
            case GameObjectProperties.Kind.U16:
                if (GameObjectStorage.TryGetU16(this, binding.Value.Offset, out ushort u16)) { value = u16; return true; }
                return false;
            case GameObjectProperties.Kind.I64:
                if (GameObjectStorage.TryGetI64(this, binding.Value.Offset, out long i64)) { value = i64; return true; }
                return false;
            case GameObjectProperties.Kind.F32:
                if (GameObjectStorage.TryGetF32(this, binding.Value.Offset, out float f32)) { value = f32; return true; }
                return false;
            case GameObjectProperties.Kind.Bool:
                if (GameObjectStorage.TryGetU8(this, binding.Value.Offset, out byte bl)) { value = bl != 0; return true; }
                return false;
            case GameObjectProperties.Kind.U8:
                if (GameObjectStorage.TryGetU8(this, binding.Value.Offset, out byte u8)) { value = u8; return true; }
                return false;
            case GameObjectProperties.Kind.Char:
                // ★ 复刻 lua_pushlstring(_, 1)：读 1 字节，按 1 字符字符串呈现
                if (GameObjectStorage.TryGetU8(this, binding.Value.Offset, out byte ch))
                {
                    value = ch == 0 ? string.Empty : ((char)ch).ToString();
                    return true;
                }
                return false;
            case GameObjectProperties.Kind.SubObject:
                // 嵌套子对象（EffectOption）读取面本轮未接：其 19 个成员是独立绑定类。
                return false;
            default:
                return false;
        }
    }

    /// <summary>
    /// 按 <paramref name="name"/> 写属性 —— 复刻蹦床的 SET 分支。
    ///
    /// <para><b>★ 转换语义（复刻原版，不自行放宽）</b>：原版写的都是
    /// <c>lua_isinteger ? lua_tointegerx : llround(lua_tonumberx)</c>，
    /// 即 <b>先看是否整数，再退化到浮点并四舍五入</b>。本方法按同一顺序处理
    /// （见 <see cref="GameObjectStorage.ToInt"/> 等）。</para>
    ///
    /// <para>⚠ <c>Char</c> 档复刻 <c>lua_tolstring</c> 的 <c>*v6</c> ——
    /// 取字符串的<b>第一个字节</b>；空串写 0。</para>
    /// </summary>
    /// <returns>属性存在且可写 = true；否则 false（调用方应记账）。</returns>
    public bool TrySet(string name, object? rawValue)
    {
        GameObjectProperties.Binding? binding = GameObjectProperties.Find(name);
        if (binding is null)
        {
            return false;
        }

        int off = binding.Value.Offset;
        return binding.Value.Kind switch
        {
            GameObjectProperties.Kind.I32 => GameObjectStorage.TrySetI32(this, off, GameObjectStorage.ToInt(rawValue)),
            GameObjectProperties.Kind.U32 => GameObjectStorage.TrySetU32(this, off, (uint)GameObjectStorage.ToLong(rawValue)),
            GameObjectProperties.Kind.I16 => GameObjectStorage.TrySetI16(this, off, (short)GameObjectStorage.ToInt(rawValue)),
            GameObjectProperties.Kind.U16 => GameObjectStorage.TrySetU16(this, off, (ushort)GameObjectStorage.ToInt(rawValue)),
            GameObjectProperties.Kind.I64 => GameObjectStorage.TrySetI64(this, off, GameObjectStorage.ToLong(rawValue)),
            GameObjectProperties.Kind.F32 => GameObjectStorage.TrySetF32(this, off, GameObjectStorage.ToFloat(rawValue)),
            GameObjectProperties.Kind.Bool => GameObjectStorage.TrySetU8(this, off, GameObjectStorage.ToBool(rawValue) ? (byte)1 : (byte)0),
            GameObjectProperties.Kind.U8 => GameObjectStorage.TrySetU8(this, off, (byte)GameObjectStorage.ToInt(rawValue)),
            GameObjectProperties.Kind.Char => GameObjectStorage.TrySetU8(this, off, GameObjectStorage.ToCharByte(rawValue)),
            _ => false,
        };
    }

    /// <summary>
    /// 该属性名是否是<b>已知属性</b>（即便值读不出来）——
    /// 供 Lua 桥接层区分「属性不存在」（该返回 <c>nil</c>）
    /// 与「属性存在但未建模」（该记账 + 返回 <c>nil</c>）。
    /// </summary>
    public static bool IsKnownProperty(string name) => GameObjectProperties.Find(name) is not null;

    public override string ToString()
        => $"GameObject#{Index}(alive={IsAlive}, session={Session?.Id.ToString() ?? "none"})";
}

/// <summary>
/// ★ 2026-11-05 G-61：原生 <c>obj+30 CloseCount</c> / <c>obj+31 CloseType</c> 的
/// <b>6 秒关链倒计时</b>状态生产者（一手，离线伪码库 <c>ida_pseudo/GameServer_pseudo/</c>）。
///
/// <para><b>三处一手证据</b>：</para>
/// <list type="bullet">
/// <item>初始化 <c>shard_017@0x1404a4230</c>：<c>*(_WORD *)(obj + 30) = -1;</c>（+30/+31 都 0xFF）。</item>
/// <item>触发 <c>shard_016@0x1403f3830</c>（CharacterGameCloseSet）：
/// <c>if ( *((char *)obj + 30) &gt; 0 ) return;</c> 防重入，随后 <c>*((_BYTE *)obj + 30) = 6;</c>，
/// <c>+31</c> 写 CloseType。</item>
/// <item>每秒 <c>shard_017@0x1404af910</c>（gObjSecondProc 行 672-679）：
/// <c>v94 = *((char*)obj+30); if (v94 &gt; 0) { if (v94 == 1) 按 +31 分派保存/离场; --*((_BYTE*)obj+30); }</c>。</item>
/// </list>
///
/// <para>本仓此前只有 GM <c>/disconnect</c> 单支写 6；通用关闭流程走
/// <c>ClientSession.ClosingGuard/CloseTick</c>（30s）且完全不碰 <c>obj+30</c> ⇒
/// 五支 <c>CloseCount &gt; 0</c> 业务门（混沌快照 / BossBattle / 事件活动 / 采矿 / 0x1B 取消）恒不合。</para>
///
/// <para>⚠ <b>口径边界（别照抄 -1）</b>：原生按 <c>signed char</c> 读，−1 与 0 对 <c>&gt; 0</c> 门等价；
/// 本仓 <c>Kind.Char</c> 格经 <c>GetGoIntTolerant → ToCharByte</c> 读成 <b>无符号字节</b>，
/// 若写 0xFF 会让 <c>GetGoInt("CloseCount") &gt; 0</c> 那两支门（BossBattle / EventActivity）
/// 把「未关闭」误判成「关闭中」⇒ 托管侧用<b>影子默认 0</b> 承载「未开始」，不写 0xFF。</para>
///
/// <para>本类只补<b>状态</b>，不改断链时序（仍由 30s 超时与 CloseSetFlag 驱动）；
/// 30s vs 原生 6s 的既有差异如实留在总账 G-61。</para>
/// </summary>
internal static class GameObjectCloseFlow
{
    public const int CloseCountOffset = 30;
    public const int CloseTypeOffset = 31;
    public const byte CountdownStart = 6;

    private static Span<byte> Slots(GameObject obj) =>
        obj.CheckBounds(CloseCountOffset, 2) ? obj.Shadow(CloseCountOffset) : default;

    /// <summary>按原生的有符号字节读（供诊断与承重断言）。</summary>
    public static sbyte CountOf(GameObject obj)
    {
        Span<byte> s = Slots(obj);
        return s.Length >= 1 ? unchecked((sbyte)s[0]) : (sbyte)0;
    }

    public static byte TypeOf(GameObject obj)
    {
        Span<byte> s = Slots(obj);
        return s.Length >= 2 ? s[1] : (byte)0;
    }

    /// <summary>触发关链：已在倒计时中（&gt; 0）即拒 —— 原生防重入门。</summary>
    public static bool TryBegin(GameObject obj, byte closeType)
    {
        Span<byte> s = Slots(obj);
        if (s.Length < 2 || unchecked((sbyte)s[0]) > 0) return false;
        s[0] = CountdownStart;
        s[1] = closeType;
        return true;
    }

    /// <summary>
    /// 每秒一拍：返回 <c>true</c> = 原生在该拍按 CloseType 分派保存/离场（<c>v94 == 1</c>）。
    /// 本仓不接离场（保持既有 30s 断链），只把事件交给宿主记账；<c>remaining</c> 为递减后的值。
    /// 减到 0 后不再进入（与原生 <c>&gt; 0</c> 门一致）。
    /// </summary>
    public static bool Tick(GameObject obj, out byte closeType, out sbyte remaining)
    {
        Span<byte> s = Slots(obj);
        closeType = s.Length >= 2 ? s[1] : (byte)0;
        remaining = 0;
        if (s.Length < 1) return false;
        sbyte current = unchecked((sbyte)s[0]);
        if (current <= 0) return false;
        bool dispatch = current == 1;
        s[0] = unchecked((byte)(current - 1));
        remaining = unchecked((sbyte)s[0]);
        return dispatch;
    }
}
