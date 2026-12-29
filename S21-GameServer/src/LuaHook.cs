namespace MuServer.GameServer;

/// <summary>
/// Lua 事件钩子契约 —— 20 个钩子的<b>唯一权威清单</b>。
///
/// <para><b>为什么是 20</b>（2026-09-19 <b>二进制裁定</b>，见
/// <c>docs/Lua桥接层规格_2026-09-19.md</c> §3.2~§3.4）：</para>
/// <code>
/// 来源                                          数量   含 OnValidateSkillUse
/// ───────────────────────────────────────────────────────────────────────────
/// GameServer.exe 字符串表（★ 生产方，最硬）      20   ✅
/// LuaScript/System/ScriptCore.lua（脚本）        20   ✅
/// Server_LuaAPI_Documentation.md（文档）         18   ❌（且漏 OnCheckUserKiller）
/// ───────────────────────────────────────────────────────────────────────────
/// 裁定                                           20
/// </code>
/// <list type="bullet">
/// <item><b>文档漏列 2 个</b>：<see cref="CheckUserKiller"/> · <see cref="ValidateSkillUse"/>。</item>
/// <item><b>文档多列 3 个</b>：<see cref="MapChange"/> · <see cref="TradeStart"/> ·
/// <see cref="TradeConfirm"/>（<c>ScriptCore.lua</c> 未实现 fan-out ——
/// 但★ <b>二进制里有它们的名字</b>，故它们<b>确实是钩子</b>，只是脚本侧没接）。
/// 这三条<b>不</b>属于「多列」，见下方「★ 对三阶取信顺序的修正」。</item>
/// </list>
///
/// <para>★ <b>本次订正推翻了我此前写下的「16 键 / 文档 18 / 并集 19」</b> ——
/// 那个「16」<b>在仓库里找不到任何出处</b>（两份 <c>ScriptCore.lua</c> md5 相同，都是 20 键）。
/// 真实数字是 <b>二进制 20 / 脚本 20 / 文档 18</b>，三源一致支持 <b>20</b>。</para>
///
/// <para>★★ <b>对三阶取信顺序的修正</b>：原顺序记作「伪码 &gt; 脚本 &gt; 文档」，理由是
/// 「脚本只是消费方」。本次发现 <c>OnValidateSkillUse</c> 在<b>脚本里有 fan-out 实现</b>、
/// 在<b>文档里完全没有</b> —— 说明「脚本」这一阶<b>并不总是比文档弱</b>，
/// 它有时是<b>唯一的书面证据</b>。故顺序修正为：</para>
/// <code>
/// 二进制字符串（生产方的静态痕迹） ≥ 伪码（生产方的行为） &gt; 脚本 &gt; 文档
/// </code>
/// <para>并保留原附注：<b>任何一阶都不足以单独断案，必须两阶以上对撞。</b></para>
///
/// <para><b>返回值语义不统一，必须逐钩子区分</b>（实装前必读）：</para>
/// <code>
/// 钩子                 返回值语义                        依据
/// ─────────────────────────────────────────────────────────────────────────
/// OnItemGet/Drop       0 = 消费 / 1 = 放行               ScriptCore.lua:98-110
/// OnCommandManager     1 = 拦截 / 0 = 放行               ScriptCore.lua:70-75
/// OnNpcTalk            1 = 拦截 / 0 = 放行               ScriptCore.lua:77-82
/// OnCheckUserTarget    1 = 拦截 / 0 = 放行               ScriptCore.lua:84-89
/// OnCheckUserKiller    1 = 拦截 / 0 = 放行               ScriptCore.lua:91-96
/// OnMonsterDie         恒 0（注释：「Siempre debe retornar un valor」）
/// OnPacketRecv         原样返回，生产调用点丢弃          sub_14005CF70 / sub_1404162C0
/// OnValidateSkillUse   ★ false/0 = 否决，否则放行        ScriptCore.lua:161-172（**布尔语义**）
/// 其余 12 个           无返回值
/// </code>
///
/// <para><b>2026-10-28 PacketRecv 仲裁</b>：shard_003 的 sub_14005CF70 原样返回 Lua 值；
/// shard_016 的 sub_1404162C0 case 254 只调用它再 break，未使用返回值。
/// 因而本通道保留原值用于诊断，宿主不据此吞包、转交或再次派发。
/// 文档与 Routes.lua 的 0/1 注释冲突不再影响该生产调用点；live-original 0xFE 抓帧仍缺。</para>
///
/// <para>★ <b>第二号风险：OnItemDrop 的实参个数（2026-11-01 二次裁定，推翻 2026-09-19 的「3 个」）</b>
/// —— 旧裁定把反汇编里的<b>栈槽顺序</b>当成了 Lua 实参顺序。sol2 的实参数组是<b>从右向左</b>落的：
/// 内存里最低槽 = <b>最后一个</b>实参。S21 脱壳镜像 <c>sub_140396E60</c>（Drop handler）的实参块是
/// <c>v46 = 槽记录指针</c> · <c>v47 = 帧[4]</c> · <c>v48 = 帧[3]</c> · <c>v49 = 帧[5]</c> ·
/// <c>n0x6590_1 = aIndex</c>，升序读是「物品→Y→X→槽→索引」⇒ 逻辑顺序正是
/// <b>(aIndex, slot, x, y, item)</b> 五个。</para>
/// <code>
/// 钩子        官方文档                          引擎实参向量（S21 镜像实测）        裁定
/// ─────────────────────────────────────────────────────────────────────────────────────────
/// OnItemGet   (index, itemIndex, itemObj)  =3  (aIndex, index, itemObj)        =3   ✅ 一致
/// OnItemDrop  (index, slot, x, y, itemObj) =5  (aIndex, slot, x, y, itemObj)   =5   ✅ 一致
/// </code>
/// <para><b>交叉验证</b>：同族 Get 侧 <c>sub_140395E60</c> 的实参块升序是
/// 「物品→mapItemIndex→aIndex」，而官方签名是 <c>(aIndex, mapItemIndex, item)</c> ——
/// 同一套<b>逆序</b>关系，证明不是 Drop 独有。官方 S21.2-3 文档亦明写 ScriptCore 转发全部五个参数；
/// 厂商 S20.2-3 的 <c>ScriptCore.lua</c> 只声明 3 个形参，是<b>脚本侧</b>的旧缺陷（S21.2-3 已修）。</para>
/// <para>⇒ 本仓按 <b>5 个实参</b>装配：第 2 = 源槽（帧[5]）、第 3 = X（帧[3]）、第 4 = Y（帧[4]）、
/// 第 5 = 物品代理。</para>
/// </summary>
internal enum LuaHook
{
    // ── 生命周期（无返回值）────────────────────────────────
    /// <summary><c>OnReadScript()</c> —— 脚本加载时。</summary>
    ReadScript,

    /// <summary><c>OnShutScript()</c> —— 热重载脚本时。</summary>
    ShutScript,

    /// <summary><c>OnTimerThread()</c> —— 服务器 tick 循环。</summary>
    TimerThread,

    /// <summary><c>OnConnectDataBase()</c> —— DB 连接后。</summary>
    ConnectDataBase,

    /// <summary><c>OnCharacterEntry(index)</c> —— 玩家进游戏。</summary>
    CharacterEntry,

    /// <summary><c>OnCharacterClose(index)</c> —— 玩家离开。</summary>
    CharacterClose,

    /// <summary><c>OnUserDie(victimIndex, killerIndex)</c> —— 玩家死亡。</summary>
    UserDie,

    /// <summary><c>OnUserRespawn(index, killType)</c> —— 复活。</summary>
    UserRespawn,

    /// <summary><c>OnMapChange(index, oldMap, newMap)</c> —— 换图（<b>仅官方文档有</b>）。</summary>
    MapChange,

    /// <summary><c>OnTradeStart(index, targetIndex)</c> —— 交易请求（<b>仅官方文档有</b>）。</summary>
    TradeStart,

    /// <summary><c>OnTradeConfirm(index, targetIndex)</c> —— 交易确认（<b>仅官方文档有</b>）。</summary>
    TradeConfirm,

    // ── 有返回值：1 = 拦截 ─────────────────────────────────
    /// <summary><c>OnCommandManager(index, code, arg)</c> —— 命令族；<b>1 = 拦截</b>。</summary>
    CommandManager,

    /// <summary><c>OnNpcTalk(index, npcIndex)</c>；<b>1 = 拦截</b>。</summary>
    NpcTalk,

    /// <summary><c>OnCheckUserTarget(index, targetIndex)</c>；<b>1 = 拦截</b>。</summary>
    CheckUserTarget,

    /// <summary><c>OnCheckUserKiller(aIndex, bIndex)</c>；<b>1 = 拦截</b>（<b>仅脚本有</b>）。</summary>
    CheckUserKiller,

    // ── 有返回值：恒 0 ─────────────────────────────────────
    /// <summary><c>OnMonsterDie(killerIndex, monsterIndex)</c>；恒 0。</summary>
    MonsterDie,

    /// <summary>
    /// ★ <c>OnValidateSkillUse(aIndex, skillIndex, target)</c> —— 技能使用校验
    /// （<b>文档漏列</b>，脚本与二进制都有）。
    ///
    /// <para><b>返回值是「布尔语义」</b>（<c>ScriptCore.lua:161-172</c>，与其余钩子都不同）：
    /// <c>false</c> 或 <c>0</c> ⇒ <b>否决</b>；否则放行。
    /// 脚本实现体在<b>表不存在时</b>直接 <c>return true</c>（默认放行）。</para>
    ///
    /// <para>⚠ <b>触发点未取证</b>：只知道二进制里 <c>FUN_14045c610</c> / <c>FUN_14045cae0</c>
    /// 引用了这个字符串（<c>function_string_map.txt:38093</c>/<c>38099</c>），
    /// 二者位于 <c>0x45c610..0x45ced9</c>（挨着 <c>CSkillManager::SkillLugardsBlessing</c> 附近）
    /// ⇒ 疑在 <b>技能释放路径</b>，但<b>未经伪码坐实</b>。</para>
    /// </summary>
    ValidateSkillUse,

    // ── 有返回值：语义待仲裁 ───────────────────────────────
    /// <summary>
    /// <c>OnPacketRecv(index, header, packetObj)</c> —— <c>0xFE</c> 脚本包通道。
    /// ⚠ 返回值语义<b>文档与脚本冲突</b>，见 <see cref="LuaHook"/> 类文档「第一号风险」。
    /// </summary>
    PacketRecv,

    // ── 有返回值：0 = 消费（反直觉）─────────────────────────
    /// <summary><c>OnItemGet(aIndex, index, itemObj)</c>；<b>0 = 消费 / 1 = 放行</b>。3 实参（文档亦 3，一致）。</summary>
    ItemGet,

    /// <summary>
    /// <c>OnItemDrop(aIndex, slot, itemObj)</c>；<b>0 = 消费 / 1 = 放行</b>。
    /// ★ <b>3 实参</b>（伪码实测），<b>非</b>官方文档所写的 5 —— 见类文档「第二号风险」。
    /// </summary>
    ItemDrop,
}

/// <summary>
/// 钩子元数据 —— 名字、参数个数、返回值语义。
/// 名字即 <c>BridgeFunction_On*</c> 去掉前缀后的部分（引擎按 <c>"BridgeFunction_On" + Name</c> 查表）。
/// </summary>
internal static class LuaHookTable
{
    /// <summary>引擎在 Lua 侧查找的全局函数前缀（一手依据：<c>ScriptCore.lua</c> 全部函数名）。</summary>
    public const string BridgePrefix = "BridgeFunction_On";

    /// <summary>脚本自注册入口（<c>ScriptCore.lua:20</c>）。</summary>
    public const string AttachFunction = "BridgeFunctionAttach";

    /// <summary>全部 20 个钩子的元数据（<c>Name</c> · <c>Arity</c> · 返回值语义）。</summary>
    public static readonly IReadOnlyList<LuaHookInfo> All = new LuaHookInfo[]
    {
        new(LuaHook.ReadScript,        "ReadScript",        0, LuaHookReturn.None),
        new(LuaHook.ShutScript,        "ShutScript",        0, LuaHookReturn.None),
        new(LuaHook.TimerThread,       "TimerThread",       0, LuaHookReturn.None),
        new(LuaHook.ConnectDataBase,   "ConnectDataBase",   0, LuaHookReturn.None),
        new(LuaHook.CharacterEntry,    "CharacterEntry",    1, LuaHookReturn.None),
        new(LuaHook.CharacterClose,    "CharacterClose",    1, LuaHookReturn.None),
        new(LuaHook.UserDie,           "UserDie",           2, LuaHookReturn.None),
        new(LuaHook.UserRespawn,       "UserRespawn",       2, LuaHookReturn.None),
        new(LuaHook.MapChange,         "MapChange",         3, LuaHookReturn.None),
        new(LuaHook.TradeStart,        "TradeStart",        2, LuaHookReturn.None),
        new(LuaHook.TradeConfirm,      "TradeConfirm",      2, LuaHookReturn.None),
        new(LuaHook.CommandManager,    "CommandManager",    3, LuaHookReturn.OneBlocks),
        new(LuaHook.NpcTalk,           "NpcTalk",           2, LuaHookReturn.OneBlocks),
        new(LuaHook.CheckUserTarget,   "CheckUserTarget",   2, LuaHookReturn.OneBlocks),
        new(LuaHook.CheckUserKiller,   "CheckUserKiller",   2, LuaHookReturn.OneBlocks),
        new(LuaHook.MonsterDie,        "MonsterDie",        2, LuaHookReturn.TwoBlocks),
        // ★ 文档漏列（脚本与二进制都有）。返回值是**布尔语义**（false/0 = 否决）——
        //   本表暂归入 OneBlocks（非 0 = 拦截）会在「返回 true」时误判，故单列一档。
        new(LuaHook.ValidateSkillUse,  "ValidateSkillUse",  3, LuaHookReturn.BoolVetoes),
        new(LuaHook.PacketRecv,        "PacketRecv",        3, LuaHookReturn.PacketRecvRaw),
        new(LuaHook.ItemGet,           "ItemGet",           3, LuaHookReturn.ZeroConsumes),
        // ★ Arity = 3（不是官方文档写的 5）—— 伪码实参向量实测，见 LuaHook 类文档「第二号风险」。
        new(LuaHook.ItemDrop,          "ItemDrop",          5, LuaHookReturn.ZeroConsumes),
    };

    /// <summary>按枚举取元数据。</summary>
    public static LuaHookInfo Get(LuaHook hook) => All[(int)hook];
}

/// <summary>单个钩子的元数据。</summary>
/// <param name="Hook">枚举值。</param>
/// <param name="Name"><c>BridgeFunction_On</c> 之后的函数名。</param>
/// <param name="Arity">参数个数（不含 self）。</param>
/// <param name="Return">返回值语义。</param>
internal readonly record struct LuaHookInfo(LuaHook Hook, string Name, int Arity, LuaHookReturn Return)
{
    /// <summary>Lua 侧完整全局函数名，如 <c>BridgeFunction_OnItemGet</c>。</summary>
    public string FullName => LuaHookTable.BridgePrefix + Name;
}

/// <summary>钩子返回值语义分档 —— 实装分发时按档取判据，避免逐处硬编码。</summary>
internal enum LuaHookReturn
{
    /// <summary>无返回值（11 个）。</summary>
    None,

    /// <summary><c>1</c> = 拦截 / 放行（<c>OnCommandManager</c> 族，4 个）。</summary>
    OneBlocks,

    /// <summary>恒 0（<c>OnMonsterDie</c>）。</summary>
    AlwaysZero,
    /// <summary>S21 0x140409170: OnMonsterDie raw result 2 suppresses subsequent rewards.</summary>
    TwoBlocks,

    /// <summary><c>0</c> = 消费（<c>OnItemGet</c> / <c>OnItemDrop</c>，反直觉）。</summary>
    ZeroConsumes,

    /// <summary>
    /// ★ <b>布尔否决语义</b>（<c>OnValidateSkillUse</c>）——
    /// <c>false</c> / <c>0</c> ⇒ <b>否决</b>；其余（含 <c>true</c>）⇒ 放行。
    /// <para>⚠ 与 <see cref="OneBlocks"/> 的区别：后者是「非 0 = 拦截」，
    /// 而本档是「<b>0 = 拦截</b>」且脚本可能返回 <c>true</c>（<c>true ≠ 0</c> 但也不等于「拦截」）。
    /// 归一为引擎判据：<c>0 = 放行 / 1 = 否决</c>。</para>
    /// </summary>
    BoolVetoes,

    /// <summary>Raw script result. Native sub_1404162C0 case 254 discards it after sub_14005CF70.</summary>
    PacketRecvRaw,
}
