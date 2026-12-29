using MoonSharp.Interpreter;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>L4 属性引擎的宿主 API</b>（纯函数族 —— 不依赖角色/技能等游戏状态的那批）。
///
/// <para><b>为什么先做这批</b>：对 <c>LuaCalc/**</c> 全树做依赖映射后，
/// 有些入口（<c>AttackRate</c>/<c>BP</c>/<c>DefenseRate</c>/<c>Elemental</c>/<c>SD</c>/<c>PetDefense</c>）
/// **只用 <c>GetUser</c>**；而 <c>Damage</c> 这类还额外需要几个**纯算术/纯查询**的函数。
/// 本文件实现其中**语义可由二进制定案**的那几个。</para>
///
/// <para><b>★ 取信等级标注</b>（本项目规矩：说清每条是「读到的」还是「推断的」）：</para>
/// <list type="table">
/// <item><term>★ 对象表布局常量（<c>OBJECT_START_MONSTER</c> / <c>MAX_OBJECT_MONSTER</c> /
/// <c>MAX_OBJECT_SUMMON</c> / <c>OBJECT_START_USER</c> / <c>MAX_OBJECT_USER</c> / <c>MAX_OBJECT</c>）</term>
/// <description>★★★ <b>二进制定案 + 四谓词对撞</b>（第三十一轮）：见下方
/// <see cref="ObjectStartUser"/> 一组常量的注释块。⚠ 原版把它们注册成 <b>0 参闭包</b>
/// 而<b>不是数值常量</b>（官方文档标 "Constant" 是错的，脚本侧一律写作 <c>XXX()</c>）。</description></item>
/// <item><term>GET_ITEM</term><description>★★ <b>二进制定案</b>：<c>sub_14003A5E0(a1,a2) { return (unsigned)(a2 + (a1 &lt;&lt; 9)); }</c>
/// （注册器 <c>sub_14005FE40</c> 把该指针当 upvalue 经 trampoline <c>sub_14013D560</c> 绑成全局）。
/// 与官方文档「Section*512 + Index」<b>逐字一致</b> —— 两源对撞。</description></item>
/// <item><term>SET_NUMBERLW</term><description>★★ <b>二进制定案</b>：实现体 <c>sub_140039650(unsigned __int16 a1) { return a1; }</c>
/// ⇒ 形参已是 <c>unsigned __int16</c>，调用处按 ABI 截断。等价于 <c>val &amp; 0xFFFF</c>。</description></item>
/// <item><term>SET_NUMBERHW</term><description>★ <b>名称 + 官方文档</b>：注册器把具名函数
/// <c>HIWORD_w</c>（Windows <c>HIWORD</c> 宏包装 = <c>(x&gt;&gt;16)&amp;0xFFFF</c>）当 upvalue 绑成全局
/// （<c>sub_14005E400</c> → trampoline <c>sub_140144010</c>）。
/// ⚠ <c>HIWORD_w</c> 本体<b>不在本仓库的伪码分片里</b>（具名符号、非 <c>sub_</c>），
/// 故本条的证据等级比上面两条<b>低一档</b> —— 官方文档「Returns High Word. WORD」与之独立吻合。
/// 若将来拿到该符号的字节，应回来补成二进制定案。</description></item>
/// <item><term>GetTickCount / GetLargeRand</term><description>★ <b>仅官方文档</b>
/// （尚未逐条回溯到实现体）。语义无歧义，但**未做二进制定案**。</description></item>
/// <item><term>OBJECT_RANGE</term><description>★★ <b>二进制定案</b>（第三十一轮）：<c>sub_1400395A0</c>
/// 的字面量判据 = <c>0 ≤ index &lt; 26000</c>。</description></item>
/// </list>
///
/// <para><b>⚠ 未实装/只保留注入点</b>：效果表的完整来源、增强技能表与大师技能表的生产装载仍未取证；
/// 未装载时相关技能查询按原版无有效表项处理（返回 0/false），不伪造数据。
/// <c>gObjCalcDistance</c> 仍是 sol2 重载分发器（真本体未追）。</para>
/// </summary>
internal static class LuaCalcHostApi
{
    /// <summary>物品分组大小 —— 二进制 <c>(group &lt;&lt; 9)</c>，官方文档「Section*512」。</summary>
    public const int ItemGroupStride = 512;

    /// <summary>物品组号上限（官方：group 0-15）。</summary>
    public const int MaxItemGroup = 15;

    // ══════════════════════════════════════════════════════════════════════════════════
    //  ★★★ 对象表布局常量（第三十一轮 · 一手取证 + 四谓词对撞）
    //
    //  原版注册器 <c>sub_14002E120</c>（1,332 个名字）里，这一族**不是数值常量**：
    //  每个名字都被绑成一个 **0 参闭包**（<c>lua_pushcclosure(v2, sub_14013D3C0, 2)</c>），
    //  闭包的 upvalue 是一个「返回常量」的微型函数指针，调用时才取值。
    //  ⇒ 脚本侧必须写 `OBJECT_START_USER()`；官方文档标 "Constant" 是**标注错误**
    //    （<c>Routes.lua:224</c> 正是写作 `OBJECT_START_USER()`，与二进制一致）。
    //  ⚠ 因此本实装**必须注册成可调用函数**，注册成数值会让脚本抛
    //    `attempt to call a number value` —— 那与「缺口」是同一种失败，只是换了条错。
    //
    //  值（每个都由一个独立的「return 常量」函数坐实）：
    //    MAX_OBJECT_MONSTER  = 20000  ← sub_140039560
    //    MAX_OBJECT_USER     = 3000   ← sub_140039570
    //    MAX_OBJECT_SUMMON   = 3000   ← sub_140039570（与 USER 同一函数；原版复用）
    //    MAX_OBJECT          = 26000  ← sub_140039580
    //    OBJECT_START_USER   = 23000  ← sub_140039590
    //    OBJECT_START_MONSTER= 0      ← sub_14002A970（IDA 把它误标成 CRT 符号 UserMathErrorFunction）
    //
    //  ★ 对撞一（**四个谓词函数**，各自的字面量都写在函数体里，是最强的一手）：
    //    OBJECT_RANGE(i)          = 0 ≤ i < 26000   ← sub_1400395A0
    //    OBJECT_MONSTER_RANGE(i)  = 0 ≤ i < 20000   ← sub_1400395C0
    //    OBJECT_SUMMON_RANGE(i)   = 20000 ≤ i < 23000 ← sub_1400395E0
    //    OBJECT_USER_RANGE(i)     = 23000 ≤ i < 26000 ← sub_140039600
    //    ⇒ 三个区间**首尾相接、无洞无叠**，且总和 = 20000 + 3000 + 3000 = 26000 = MAX_OBJECT。
    //  ★ 对撞二（本仓**既有**的独立取证值）：GameObjectProperties.SlotMaxIndex = 25999 = MAX_OBJECT - 1。
    //  ★ 对撞三（脚本侧用法）：Routes.lua:224 `for i = OBJECT_START_USER(), OBJECT_START_USER() + MAX_OBJECT_USER() - 1`
    //    ⇒ 一始一量（不是「始+末」），与 23000 / 3000 的定义逐字吻合。
    //
    //  ⚠ 顺带结掉一条旧账：本文件 OBJECT_RANGE 原先注释「上界是否用同一常量未单独取证」
    //    —— 本轮由 sub_1400395A0 本体坐实 = 26000，即 SlotMaxIndex + 1。
    // ══════════════════════════════════════════════════════════════════════════════════

    /// <summary>怪物区起始索引 —— <c>sub_14002A970() { return 0; }</c>。</summary>
    public const int ObjectStartMonster = 0;

    /// <summary>怪物槽数量 —— <c>sub_140039560() { return 20000; }</c>。区间 <c>[0, 20000)</c>。</summary>
    public const int MaxObjectMonster = 20000;

    /// <summary>召唤物槽数量 —— <c>sub_140039570() { return 3000; }</c>。区间 <c>[20000, 23000)</c>。</summary>
    public const int MaxObjectSummon = 3000;

    /// <summary>用户区起始索引 —— <c>sub_140039590() { return 23000; }</c>。区间 <c>[23000, 26000)</c>。</summary>
    public const int ObjectStartUser = 23000;

    /// <summary>用户槽数量 —— <c>sub_140039570() { return 3000; }</c>（与召唤槽同值同函数）。</summary>
    public const int MaxObjectUser = 3000;

    /// <summary>
    /// 对象总数 —— <c>sub_140039580() { return 26000; }</c>。
    /// ★ 写成 <see cref="GameObjectProperties.SlotMaxIndex"/> + 1 而非再抄一个 26000：
    /// 两者是**同一事实的两条独立取证**（本值来自 <c>sub_140039580</c>，后者来自 GetUser 链），
    /// 且 <c>OBJECT_RANGE</c> 的上界就是 <c>sub_1400395A0</c> 里的字面量 26000。
    /// </summary>
    public const int MaxObject = GameObjectProperties.SlotMaxIndex + 1;

    private static readonly Random RngShim = Random.Shared;

    // ---- CheckEnhanceLevel 依赖的**全局配置**（原版 dword_1444D4970 / _4984 / _4980） ----
    // ★ 第八十轮定案（全图零写 xref，.ida-mcp/_r80_skill_switches_zero_write.md）：
    //   原版镜像里**没有任何指令写这七个开关**，加载值全 0 ⇒ 不打补丁的原版恒为 0、门恒拒。
    //   默认**关闭** = 与原版出厂行为**一致**，不再是保守假设。
    //   （若要模拟运营打了开关的服，可从宿主配置打开；语义与原版内存补丁同构。）

    /// <summary>
    /// 强化等级功能的总开关 —— 对应原版两个全局 <c>dword</c>（<c>1444D4984</c> 与 <c>1444D4970</c>）之积。
    /// ★ 原版零写 xref（R80）⇒ 恒 0；默认 <c>false</c> 与原版出厂行为一致。
    /// </summary>
    internal static bool EnhanceEnabled { get; set; }

    /// <summary>
    /// 强化等级所需的最低 <c>MasterLevel</c> —— 对应原版全局 <c>dword_1444D4980</c>。
    /// 原版同为 0（零写 xref，R80）；该值只作门内阈值比较，0 不额外放行。
    /// </summary>
    internal static int EnhanceMasterLevelMin { get; set; }

    /// <summary>
    /// 大师角色判定开关 —— 原版 <c>dword_1444D4970</c>。
    /// ★ 原版零写 xref（R80）⇒ 恒 0；默认关闭与原版出厂行为一致。
    /// </summary>
    internal static bool MasterSkillEnabled { get; set; }

    /// <summary>
    /// 大师技能值的等级门旁路 —— 原版 <c>dword_1444D4974</c>；默认关闭。
    /// ★ 原版零写 xref（R80）⇒ 恒 0，即原版 400 级门**总是生效**；默认关是忠实复刻。
    /// </summary>
    internal static bool MasterSkillLevelGateBypass { get; set; }

    /// <summary>
    /// Ability 等级功能总开关 —— 原版 <c>dword_1444D4990</c>。
    /// ★ 原版零写 xref（R80）⇒ 恒 0；默认关闭与原版出厂行为一致。
    /// </summary>
    internal static bool AbilityEnabled { get; set; }

    /// <summary>Ability 总等级阈值 —— 原版 <c>dword_1444D4994</c>；原版同为 0（零写 xref，R80）。</summary>
    internal static int AbilityTotalLevelMin { get; set; }

    /// <summary>「Lua 值 → GameObject」的还原器（由解释器提供，见 <c>BuildUserProxy</c>）。</summary>
    internal delegate bool GameObjectResolver(DynValue value, out GameObject? obj);

    /// <summary>
    /// 把本族函数注册进脚本全局。
    /// </summary>
    /// <param name="script">MoonSharp 脚本。</param>
    /// <param name="resolve">Table 代理 → GameObject 的反查（效果族需要）。</param>
    internal static void Register(Script script, GameObjectResolver resolve)
    {
        script.Globals["GET_ITEM"] = (Func<double, double, double>)GetItem;
        script.Globals["SET_NUMBERHW"] = (Func<double, double>)SetNumberHw;
        script.Globals["SET_NUMBERLW"] = (Func<double, double>)SetNumberLw;
        script.Globals["GetTickCount"] = (Func<double>)GetTickCount;
        script.Globals["OBJECT_RANGE"] = (Func<double, bool>)ObjectRange;
        script.Globals["GetLargeRand"] = (Func<double, double>)GetLargeRand;

        // ★ 对象表布局常量（第三十一轮）—— **必须注册成 0 参函数**，见上方常量块的注释：
        //   原版是闭包不是数值，脚本侧写作 `OBJECT_START_USER()`。
        //   注册成数值会让 Routes.lua 抛 `attempt to call a number value`。
        script.Globals["OBJECT_START_MONSTER"] = (Func<double>)(() => ObjectStartMonster);
        script.Globals["MAX_OBJECT_MONSTER"] = (Func<double>)(() => MaxObjectMonster);
        script.Globals["MAX_OBJECT_SUMMON"] = (Func<double>)(() => MaxObjectSummon);
        script.Globals["OBJECT_START_USER"] = (Func<double>)(() => ObjectStartUser);
        script.Globals["MAX_OBJECT_USER"] = (Func<double>)(() => MaxObjectUser);
        script.Globals["MAX_OBJECT"] = (Func<double>)(() => MaxObject);

        // 同族谓词（本轮一并由 sub_1400395C0/E0/00 坐实区间；OBJECT_RANGE 见上方常量块）
        script.Globals["OBJECT_MONSTER_RANGE"] = (Func<double, bool>)ObjectMonsterRange;
        script.Globals["OBJECT_SUMMON_RANGE"] = (Func<double, bool>)ObjectSummonRange;
        script.Globals["OBJECT_USER_RANGE"] = (Func<double, bool>)ObjectUserRange;

        // ★ 效果族**必须收 DynValue**：脚本侧拿到的是 Table 代理，
        //   声明收 GameObject 会抛 `cannot convert a table to a clr type GameObject`。
        script.Globals["CheckEffect"] = (Func<DynValue, double, bool>)((o, i) => CheckEffect(resolve, o, i));
        script.Globals["CheckEffectByGroup"] =
            (Func<DynValue, double, bool>)((o, g) => CheckEffectByGroup(resolve, o, g));
        script.Globals["CheckEnhanceLevel"] =
            (Func<DynValue, bool>)(o => CheckEnhanceLevel(resolve, o));
        script.Globals["CheckMasterLevel"] =
            (Func<DynValue, bool>)(o => CheckMasterLevel(resolve, o));
        script.Globals["CheckAbilityLevel"] =
            (Func<DynValue, bool>)(o => CheckAbilityLevel(resolve, o));
        script.Globals["GetMasterSkillValue"] =
            (Func<DynValue, double, double>)((o, skill) => GetMasterSkillValue(resolve, o, skill));
        script.Globals["GetMasterSkillLevel"] =
            (Func<DynValue, double, double>)((o, skill) => GetMasterSkillLevel(resolve, o, skill));
        script.Globals["GetEnhanceSkillValue"] =
            (Func<DynValue, double, double, double>)((o, skill, group) => GetEnhanceSkillValue(resolve, o, skill, group));
        // SkillDamageCalc.lua compares this result with numeric zero (`~= 0`). Returning a
        // CLR/Lua boolean would make `false ~= 0` true in Lua, accidentally opening every
        // party/range gate. The source contract is therefore the integer-like 0/1 result.
        script.Globals["CheckSkillRadio"] =
            (Func<DynValue, double, double, double, double, double, double>)
            ((o, skill, x1, y1, x2, y2) =>
                CheckSkillRadio(resolve, o, skill, x1, y1, x2, y2) ? 1.0 : 0.0);

        // ★ 公式族（第三十八轮起；第六十六轮 GetFormula* 实装刀收口）——
        //   原版全部是 `sub_140039XXX` 单行壳，走 `sub_140309360(&qword_148AAF2B0, 7, index, …)`。
        //   ★ 8 个**全部注册**：`SwordPowerMagicDamage` / `DarknessCurseDamage` 的实参来自
        //   背包槽 1/0（`obj+0x498` = `+1176` = InventoryLedger，非「宠物结构」——第 63 轮翻案），
        //   槽 `+32/+220` 由 `ItemDurability.ApplySlotDerivation` 派生。
        script.Globals["GetFormulaSwordPowerMagicDamage"] =
            (Func<DynValue, double>)(o => GetFormulaSwordPowerMagicDamage(resolve, o));
        script.Globals["GetFormulaSwordPowerAttackSpeed"] =
            (Func<DynValue, double>)(o => GetFormulaSwordPowerAttackSpeed(resolve, o));
        script.Globals["GetFormulaSwordPowerLifeReduction"] =
            (Func<DynValue, double>)(o => GetFormulaSwordPowerLifeReduction(resolve, o));
        script.Globals["GetFormulaSwordPowerDefenseRate"] =
            (Func<DynValue, double>)(o => GetFormulaSwordPowerDefenseRate(resolve, o));
        script.Globals["GetFormulaDarknessCurseDamage"] =
            (Func<DynValue, double>)(o => GetFormulaDarknessCurseDamage(resolve, o));
        script.Globals["GetFormulaDarknessDefense"] =
            (Func<DynValue, double>)(o => GetFormulaDarknessDefense(resolve, o));
        script.Globals["GetFormulaDarknessLifeReduction"] =
            (Func<DynValue, double>)(o => GetFormulaDarknessLifeReduction(resolve, o));
        script.Globals["GetFormulaBatFlockDOTDamage"] =
            (Func<DynValue, double>)(o => GetFormulaBatFlockDOTDamage(resolve, o));

        // ★ 发送族（第四十轮）。形参序由**厂商脚本**核定（不是从 C 签名猜）：
        //   SkillDamageCalc.lua 17 处 `GCSkillAttackSend(lpObj, SkillIndex, lpTarget, 1)`；
        //   Routes.lua:91 `MoveObjectTo(player, route.cityMap, route.destX, route.destY, true)`。
        //   ⚠ target 是 **GameObject**（C 里那个 `*a3` 是 sol2 传对象指针所致）。
        script.Globals["GCSkillAttackSend"] =
            (Func<DynValue, double, DynValue, double, bool>)
            ((o, s, t, f) => GcSkillAttackSend(resolve, o, s, t, f));
        script.Globals["MoveObjectTo"] =
            (Func<DynValue, double, double, double, bool, bool>)
            ((o, m, x, y, h) => MoveObjectTo(resolve, o, m, x, y, h));

        // ★ 辅助族（第四十一轮）。
        // gObjCalcDistance **有两个重载**（原版 sub_1401293A0 按 lua_gettop 分流 2 参 / 4 参）
        // ⇒ 固定 arity 的 Func 注册不了，必须用可变参回调；多参不匹配按原版抛 luaL_error 等价错。
        script.Globals["gObjCalcDistance"] = DynValue.NewCallback((ctx, args) =>
        {
            int offset = args.IsMethodCall ? 1 : 0;
            int count = args.Count - offset;
            if (count == 2)
            {
                return DynValue.NewNumber(GObjCalcDistance(resolve, args[offset], args[offset + 1]));
            }

            if (count == 4)
            {
                return DynValue.NewNumber(DistanceFormula(
                    args[offset].Number,
                    args[offset + 1].Number,
                    args[offset + 2].Number,
                    args[offset + 3].Number));
            }

            DistanceArityRejected++;
            throw new ScriptRuntimeException(
                "sol: no matching function call takes this number of arguments and the specified types");
        });
        script.Globals["CGItemDropRecv"] =
            (Func<DynValue, double, double, double, bool, bool>)
            ((o, s, x, y, m) => CgItemDropRecv(resolve, o, s, x, y, m));
        script.Globals["CheckDuel"] = (Func<DynValue, DynValue, bool>)((a, b) => CheckDuel(resolve, a, b));

        // ---- 第七十六轮：补 S21 脚本真调用的两个（真缺口 5 → 3）----
        //   签名与实现体见各自方法注释；⚠ 另 3 个证据不全，**不注册**（不伪造）。
        // ---- 第九十四轮：爆炸族两 API（P1 刀一，真缺口 3 → 1）----
        //   形参序由**厂商脚本**核定：SkillDamageCalc.lua:110
        //   `SkillSpinStepExplosion(ctx.lpObj, ctx.lpTarget, ctx.skill, damage * 0.7)`（4 参）；
        //   :133/146/160/167 `SkillMagicGladiatorExplosion(ctx.lpObj, SKILL_X, damage * 0.7)`（3 参）。
        //   语义 = 两爆炸引擎全文复刻（CombatPipeline；P1 边界见该类注释）。
        script.Globals["SkillSpinStepExplosion"] =
            (Func<DynValue, DynValue, double, double, bool>)
            ((o, t, s, d) => SkillSpinStepExplosion(resolve, o, t, s, d));
        script.Globals["SkillMagicGladiatorExplosion"] =
            (Func<DynValue, double, double, bool>)
            ((o, s, d) => SkillMagicGladiatorExplosion(resolve, o, s, d));
        script.Globals["gObjCheckDuelStatus"] =
            (Func<DynValue, DynValue, bool>)((a, b) => GObjCheckDuelStatus(resolve, a, b));
        // ---- 2026-10-14：gObjCheckWarStatus（sol2 全局段收口轮挖出的真缺口，代码地图 §四-55）----
        //   形参序由**厂商脚本**核定：SkillDamageCalc.lua:530
        //   `and gObjCheckWarStatus(lpObj, lpTarget) ~= 1`（2 参，与紧邻的 gObjCheckDuelStatus 同形）。
        //   ★ 二进制侧独立互证：两者**共用同一 dispatcher sub_14013D5D0**（同 dispatcher = 同签名族，
        //     判据出自 tools/gs_sol2_globals.py）⇒ 签名 (obj, target) → bool 不靠猜。
        //   语义 = sub_1404A96E0 逐字复刻；公会战争态字节走 GuildWarState 注入口（未注入 ⇒ 双方无公会）。
        script.Globals["gObjCheckWarStatus"] =
            (Func<DynValue, DynValue, bool>)((a, b) => GObjCheckWarStatus(resolve, a, b));
        script.Globals["gObjCharacterReduceZen"] =
            (Func<DynValue, double, bool, bool, bool>)
            ((o, amount, notify, checkOnly) => GObjCharacterReduceZen(resolve, o, amount, notify, checkOnly));
        script.Globals["GetMountIndex"] = (Func<DynValue, double>)(o => GetMountIndex(resolve, o));

        // ---- 第九十六轮：GDWareHouseReducePenaltyMoney（P1 刀二，真缺口 1 → 0）----
        //   形参由厂商脚本核定：DeathPenalty.lua:230 `GDWareHouseReducePenaltyMoney(lpObj, iDownMoneyRate)`（2 参）。
        //   语义 = PK 惩罚：把该账号仓库金额改为当前的 rate%（DS 侧 UPDATE；40B 帧契约见方法注释）。
        script.Globals["GDWareHouseReducePenaltyMoney"] =
            (Func<DynValue, double, bool>)
            ((o, rate) => GDWareHouseReducePenaltyMoney(resolve, o, rate));

        // ---- AddEffect：14 参（官方文档签名 = 二进制形参向量）----
        //   收 DynValue 而非 GameObject —— MoonSharp 递过来的是 Table 代理。
        //   参数序：type, index, count, v1..v6, buffSendValue, attackerIndex, rmv
        script.Globals["AddEffect"] = (Func<
            DynValue, double, double, double, double, double, double, double, double, double,
            double, double, double, double>)((obj, type, index, count, v1, v2, v3, v4, v5, v6, buff, atk, rmv)
            => AddEffect(resolve, obj, type, index, count, v1, v2, v3, v4, v5, v6, buff, atk, rmv));

        // ---- GetSkillEffect(skillIndex) → number ----
        script.Globals["GetSkillEffect"] = (Func<double, double>)(GetSkillEffect);

        // ---- 组队三函数（官方文档签名 = 二进制形参向量）----
        script.Globals["IsParty"] = (Func<DynValue, bool>)(o => IsParty(resolve, o));
        script.Globals["GetMemberIndex"] = (Func<DynValue, double, double>)((o, n) => GetMemberIndex(resolve, o, n));
        script.Globals["GetPKPartyPenalty"] = (Func<DynValue, double>)(o => GetPkPartyPenalty(resolve, o));

        // ---- ★ 2026-10-16「类①八件」之三 —— 三个全局（原版不在伪码库，另行取证后实装）----
        //   注册名取自 gs_sol2_registrar.tsv 的 global 段；**活脚本零调用** ⇒ 属「面的余量」
        //   而非缺口（与 lua_api_gap.py 的「脚本真调用」判据同一口径）—— 实装轮即登记，
        //   避免日后被当成「有生产调用方」。取证档 = .ida-mcp/_tp/类①八件定名与原版实现_2026-10-16.md
        //
        //   ★ arity 是**反汇编实测**的，不是照抄官方文档。注册链路共 5 层（一手）：
        //       注册 helper sub_14006BC90 → lua_pushcclosure(L, sub_14013D5B0, 2) + lua_setglobal
        //       dispatcher  sub_14013D5B0 → `lea rdx, sub_14013F780 ; jmp sub_14002A4D0`（12 B 转发壳）
        //       try/catch   sub_14002A4D0 → `try { fn() } catch { lua_error }`（异常转 Lua error）
        //       通用蹦床    sub_14013F780 → ★ `lua_type(L,1)` + 解第 1 个参数 ⇒ **只解一个参数**
        //                     fn = lua_touserdata(L, LUA_REGISTRYINDEX-2)（即 upvalue 携带的真实现）
        //       真实现      sub_1404B2B30 / sub_1404B2B60 / sub_1404B2BF0
        //   ⚠★ 官方文档把 gObjAuthorityCodeSet 写作 `(aIndex, code)` **两参**，与二进制实测**冲突**
        //     ⇒ 按本仓铁律「**二进制字符串 ≥ 伪码 > 脚本 > 文档**」取 **1 参**，冲突已在取证档登记。
        script.Globals["gObjAuthorityCodeSet"] =
            (Func<DynValue, double>)(o => GObjAuthorityCodeSet(resolve, o));
        script.Globals["gObjGetGuildUnionNumber"] =
            (Func<DynValue, double>)(o => GObjGetGuildUnionNumber(resolve, o));
        script.Globals["gObjGetRelationShip"] =
            (Func<DynValue, DynValue, double>)((a, b) => GObjGetRelationShip(resolve, a, b));
    }

    /// <summary>读对象的 <c>U32</c> 属性；未建模/读不出 ⇒ <c>false</c>（调用方走降级支）。</summary>
    private static bool TryGetU32(GameObject? go, string name, out uint value)
    {
        value = 0;
        if (go is null || !go.TryGet(name, out object? raw) || raw is null)
        {
            return false;
        }

        value = raw as uint? ?? unchecked((uint)Convert.ToInt64(raw));
        return true;
    }

    /// <summary>
    /// ★ <c>gObjAuthorityCodeSet(lpObj)</c> —— 复刻 <c>sub_1404B2B30</c>（47 B，**不在离线伪码库**）。
    ///
    /// <para>读 <c>Authority@516</c>，按位决定 <c>AuthorityCode@520</c>：</para>
    /// <code>
    /// v1 = *(u32*)(obj + 516);
    /// if ((v1 &amp; 1) == 0) {
    ///     if ((v1 &amp; 2) != 0) { *(u32*)(obj + 520) = -1; }                    // 0xFFFFFFFF
    ///     else if ((v1 &amp; 4) == 0) {
    ///         if ((v1 &amp; 8) != 0 || (LOBYTE(v1) = v1 &amp; 0x30, (u8)v1 == 0x20))
    ///             *(u32*)(obj + 520) |= 0x3F;
    ///     }
    /// }
    /// return v1;
    /// </code>
    ///
    /// <para>★★ <b>一处易漏的反汇编细节</b>：<c>1404B2B51 and al,30h</c> 是<b>在原值上就地改低字节</b>，
    /// 而该路径的 <c>1404B2B5E retn</c> 返回的就是**已被改过的 eax** ⇒ 返回值低字节 = <c>原值 &amp; 0x30</c>，
    /// **不是**原 <c>v1</c>。Hex-Rays 的伪码把这点藏进了逗号表达式里，靠反汇编才看得出 ⇒ 本实现照抄。</para>
    ///
    /// <para><b>两个字段都已建模</b>（<see cref="GameObjectProperties"/> 的 <c>Authority</c>/<c>AuthorityCode</c>，
    /// 来源注册点 <c>0x14012a020</c>）⇒ 本函数**完整实装，无降级支**。</para>
    /// </summary>
    internal static double GObjAuthorityCodeSet(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !TryGetU32(go, "Authority", out uint v))
        {
            return 0;
        }

        if ((v & 1) == 0)
        {
            if ((v & 2) != 0)
            {
                go.TrySet("AuthorityCode", 0xFFFFFFFFu);
            }
            else if ((v & 4) == 0)
            {
                if ((v & 8) != 0)
                {
                    if (TryGetU32(go, "AuthorityCode", out uint cur))
                    {
                        go.TrySet("AuthorityCode", cur | 0x3Fu);
                    }
                }
                else
                {
                    // ★ `and al,30h` 就地改低字节（返回值随之改变）—— 照抄，见上方反汇编细节。
                    v = (v & 0xFFFFFF00u) | (v & 0x30u);
                    if ((v & 0xFFu) == 0x20u && TryGetU32(go, "AuthorityCode", out uint cur2))
                    {
                        go.TrySet("AuthorityCode", cur2 | 0x3Fu);
                    }
                }
            }
        }

        return v;
    }

    /// <summary>
    /// ★ <c>gObjGetGuildUnionNumber(lpObj)</c> —— 复刻 <c>sub_1404B2B60</c>（29 B，**不在离线伪码库**）：
    /// <code>
    /// result = *(u32**)(obj + 704);                 // 704 = 0x2C0
    /// if (result != nullptr) {
    ///     v2 = result[458];                         // 458*4 = +1832
    ///     return v2 != 0 ? v2 : *result;
    /// }
    /// return result;                                // nullptr ⇒ 0
    /// </code>
    ///
    /// <para>⚠★ <b>降级登记：我方 <c>obj+0x2C0</c>(704) <u>未建模</u></b> ⇒ 恒走「子对象为空」支、恒返 <c>0</c>。
    /// 这是**降级而非发明**——原版在该指针为空时**确实返回 0**，与 <see cref="GetPkPartyPenalty"/> 的
    /// 「表未装载 ⇒ 0」**同一型式**；但**不等于原版**：原版在子对象非空时返回 <c>[+1832]</c> 或 <c>[+0]</c>。
    /// ⇒ <b>一旦 <c>obj+0x2C0</c> 建模，本函数必须回改</b>（<c>SelfTest</c> 有断言锁定当前恒 0 行为，
    /// 改模型时该断言会红、逼人回来处理，与 <c>gs_doc_claims</c> 的 C/R 档同一思路）。</para>
    /// </summary>
    internal static double GObjGetGuildUnionNumber(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null)
        {
            return 0;
        }

        // obj+0x2C0 未建模 ⇒ 原版「result == nullptr」支返回 0。★ 不伪造非 0 值。
        return 0;
    }

    /// <summary>
    /// ★ <c>gObjGetRelationShip(lpObj, lpTarget)</c> —— 复刻 <c>sub_1404B2BF0</c>（69 B，**不在离线伪码库**）
    /// 调 <c>sub_1404A2250</c>（两对象关系查询，返回 <c>0/1/2</c> 三态）：
    /// <code>
    /// if (a1 &amp;&amp; a2) {
    ///     p1 = *(u64*)(a1 + 704); p2 = *(u64*)(a2 + 704);       // 704 = 0x2C0
    ///     if (p1 &amp;&amp; p2) {
    ///         edx = p1[0x728/4] ? p1[0x728/4] : *p1;            // [rax+728h] 优先、为 0 回退 [rax]
    ///         r8d = p2[0x728/4] ? p2[0x728/4] : *p2;
    ///         return sub_1404A2250(p1, edx, r8d);              // ⇒ 0 / 1 / 2
    ///     }
    /// }
    /// return 0;
    /// </code>
    ///
    /// <para>⚠★ <b>降级登记：<c>obj+0x2C0</c> 未建模</b> ⇒ 恒走「双指针任一为空」支、恒返 <c>0</c>
    /// （= 原版「无关系」）。同 <see cref="GObjGetGuildUnionNumber"/>，**不等于原版**，建模后须回改。</para>
    ///
    /// <para>★ 参数个数由官方文档与真实现**双证吻合**：文档 <c>(lpObj, lpTarget)</c>、实现 <c>f(a1, a2)</c>。</para>
    /// </summary>
    internal static double GObjGetRelationShip(GameObjectResolver resolve, DynValue objA, DynValue objB)
    {
        if (!resolve(objA, out GameObject? goA) || goA is null)
        {
            return 0;
        }

        if (!resolve(objB, out GameObject? goB) || goB is null)
        {
            return 0;
        }

        // 两侧 obj+0x2C0 均未建模 ⇒ 原版「p1 或 p2 为空」支返回 0。★ 不伪造关系值。
        return 0;
    }

    /// <summary>读对象的 <c>PartyNumber@692</c>（读不到按「未入队」= -1 处理）。</summary>
    private static int GetPartyNumber(GameObject? go)
    {
        if (go is null || !go.TryGet("PartyNumber", out object? raw) || raw is null)
        {
            return -1;
        }

        return Convert.ToInt32(raw);
    }

    /// <summary>★ <c>IsParty(lpObj)</c> —— 复刻 <c>sub_14003E730 → sub_140268570</c>（见 <see cref="GameObjectPartyTable.IsParty"/>）。</summary>
    internal static bool IsParty(GameObjectResolver resolve, DynValue obj)
        => resolve(obj, out GameObject? go) && GameObjectPartyTable.IsParty(GetPartyNumber(go));

    /// <summary>
    /// ★ <c>GetMemberIndex(lpObj, n)</c> —— 复刻 <c>sub_14003E750 → sub_1402684D0</c>。
    /// 门失败 ⇒ -1；槽空/成员索引非法 ⇒ <b>-2</b>（官方文档写 -1 与二进制冲突，以二进制为准）。
    /// </summary>
    internal static double GetMemberIndex(GameObjectResolver resolve, DynValue obj, double slot)
    {
        if (!resolve(obj, out GameObject? go))
        {
            return GameObjectPartyTable.GateFailed;
        }

        return GameObjectPartyTable.GetMemberIndex(GetPartyNumber(go), ToInt32(slot));
    }

    /// <summary>★ <c>GetPKPartyPenalty(lpObj)</c> —— 复刻 <c>sub_14003E770</c>（表未装载 ⇒ 0）。</summary>
    internal static double GetPkPartyPenalty(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go))
        {
            return 0;
        }

        return GameObjectPartyTable.GetPkPartyPenalty(GetPartyNumber(go));
    }

    /// <summary>
    /// ★★ <c>AddEffect(lpObj, type, index, count, v1..v6, buffSendValue, attackerIndex, rmv)</c>
    /// —— 复刻 <c>sub_140039730</c>（门控与槽模型见 <see cref="GameObject.TryAddEffect"/>）。
    ///
    /// <para>原版返回 <c>1</c>/<c>0</c>；<c>lpObj</c> 为空 ⇒ <c>0</c>。</para>
    /// </summary>
    internal static double AddEffect(
        GameObjectResolver resolve,
        DynValue obj,
        double type,
        double index,
        double count,
        double v1, double v2, double v3, double v4, double v5, double v6,
        double buffSendValue,
        double attackerIndex,
        double rmv)
    {
        if (!resolve(obj, out GameObject? go) || go is null)
        {
            return 0;
        }

        bool ok = go.TryAddEffect(
            ToInt32(type),
            ToInt32(index),
            ToInt32(count),
            ToInt32(v1), ToInt32(v2), ToInt32(v3), ToInt32(v4), ToInt32(v5), ToInt32(v6),
            ToInt32(buffSendValue),
            ToInt32(attackerIndex),
            ToInt32(rmv));
        return ok ? 1 : 0;
    }

    /// <summary>
    /// ★ <c>GetSkillEffect(skillIndex)</c> —— 复刻 <c>sub_14003DC30</c>：
    /// <c>index &gt; 0xBB7 ⇒ -1</c>；否则查技能表 <c>+288</c>。
    ///
    /// <para>⚠ <b>技能表未装载 ⇒ 恒 <c>-1</c></b>（已登记分叉，见 <see cref="GameObjectSkillTable.IsLoaded"/>）——
    /// 表的数据来源未取证，不猜。</para>
    /// </summary>
    internal static double GetSkillEffect(double skillIndex)
    {
        int index = ToInt32(skillIndex);
        if (index < 0 || index > GameObjectSkillTable.MaxSkillIndex)
        {
            return GameObjectSkillTable.Invalid;
        }

        return GameObjectSkillTable.TryGet(index, out int value) ? value : GameObjectSkillTable.Invalid;
    }

    /// <summary>
    /// ★ <c>GetMountIndex(obj)</c> —— 复刻 <c>sub_14003F4D0</c>（逐字，shard_002 直取）。
    /// 槽号 = <c>obj+1360</c> 槽号映射表[<c>PetItemSwitch</c>(1363)]；域门 <c>[12,238]</c>；
    /// 槽址 = 背包基址（1176）+ 312×槽；读槽 <c>+6</c> 主码；<c>&gt; 0x2BFF ⇒ -1</c>。
    /// 背包模型已于 2026-09-18 装载（<c>InventoryLedger</c>）⇒ 本函数解锁。
    /// 详见 <see cref="GameObject.GetMountIndex"/>。
    /// </summary>
    internal static double GetMountIndex(GameObjectResolver resolve, DynValue obj)
        => resolve(obj, out GameObject? go) && go is not null ? go.GetMountIndex() : -1;

    /// <summary>
    /// ★ <c>CheckDuel(obj, target)</c> —— 复刻 <c>sub_14003E790</c>。
    /// 双方都得是玩家，且**互相**把对方登记为 <c>DuelUser</c>（单向不算）。
    /// </summary>
    internal static bool CheckDuel(GameObjectResolver resolve, DynValue obj, DynValue target)
        => resolve(obj, out GameObject? a) && a is not null
        && resolve(target, out GameObject? b) && b is not null
        && a.CheckDuelWith(b);

    // ══════════════════════════════════════════════════════════════════════════════════
    //  ★ 第七十六轮（2026-09-23）：补上 S21 运行脚本**真调用**的两个宿主 API
    //
    //  背景：`tools/lua_api_gap.py` 直出「真缺口」= 5（第三十三轮时为 23，其后端续实装了 18 个）。
    //  本轮逐名追到每个的实现体后**按证据分档**：
    //    ✅ 证据齐 ⇒ 本轮实装：`gObjCharacterReduceZen`（`sub_1404B4210`）· `gObjCheckDuelStatus`（`sub_1404A9740`）
    //    ❌ **不实装**（本仓铁律：不臆造）：`SkillMagicGladiatorExplosion` · `GDWareHouseReducePenaltyMoney` ·
    //       `SkillSpinStepExplosion`（实现体/依赖链当时未取证完）
    //  ⇒ **真缺口 5 → 3**。
    //  ★★ 收口记录（其后两轮）：第九十四轮（P1 刀一）实装爆炸族两 API（CombatPipeline 全文复刻）；
    //     第九十六轮（P1 刀二）实装 `GDWareHouseReducePenaltyMoney`（40B 仓库罚金帧全文复刻 + DS 对侧支）。
    //     ⚠ 订正：第 76 轮说 `sub_1404BB130`（罚金帧构建器）「不在伪码库」——**不成立**，它一直在
    //     `ida_pseudo/shard_018`；当时缺的是**离线检索没找到 + DS 对侧消费支未取证**，不是证据不存在。
    //     「真缺口」至此 **0**（54/268）。
    //     ⚠★ 2026-10-14 订正：上面那句「真缺口 0（54/268）」的**分母已作废** —— `lua_api_gap.py`
    //     原分母「全库扫 lua_setglobal 且行尾带 // "名" 注释」漏掉 **31 个**全局（那些蹦床体内
    //     写作 `lua_setglobal(v3, gObjBackSpring);`，IDA 只在注册器调用点标了字符串）⇒ 真分母 = **294**
    //     （注册器 290 + 别处注册 4）。换分母后实测「真缺口 0 → **1**」，那一个正是
    //     `gObjCheckWarStatus`（活脚本真调用 4 次、当时未注册 ⇒ 调用即抛 nil）；
    //     ★ **本轮已实装** ⇒ 真缺口回到 **0**，但这次是**在 294 的分母下**成立的，与旧口径的 0 不是同一件事。
    //     证据链：`tools/gs_sol2_globals.py`（注册点直出）· `docs/sol2总注册器_0x14002E120取证 §十二`
    //     · `Lua桥接层规格 §23.4`（该 API 的取证早在该轮即已完成，当时归类为「对象模型缺口，不是 API 缺口」）。
    // ══════════════════════════════════════════════════════════════════════════════════

    /// <summary>原版 <c>sub_1404A9740</c> 读的 <c>DuelUser</c> —— 与 <c>GameObjectProperties</c> 的 <c>DuelUser@1384</c> 同一偏移（已定名）。</summary>
    private const int DuelUserOffset = 1384;

    /// <summary>
    /// 原版 <c>sub_1404A9740</c> 里 <c>*a1</c> 取的对象体**偏移 0** 的 dword。
    /// ⚠ <c>GameObjectProperties</c> 的定名表从**偏移 24** 起（偏移 0 无条目）⇒ 本字段**语义未定名**，
    /// 按本仓铁律「按原始偏移移植、不臆造字段名」如实读原始 dword，不做语义猜测。
    /// </summary>
    private const int ObjectLeadDwordOffset = 0;

    /// <summary>原版对象索引上界 <c>0x6590 = 26000</c>（与 <see cref="MaxObject"/> 同值，此处按该函数的字面量留档）。</summary>
    private const int DuelStatusMaxObject = 26000;

    /// <summary>原版字面量 <c>0x658F = 25999</c>（= 上界 − 1）。</summary>
    private const int DuelStatusMaxIndex = 25999;

    /// <summary>
    /// ★ 原版 <c>sub_1404A96E0</c>（<c>gObjCheckWarStatus</c>）读的 <c>*(QWORD*)(obj + 704)</c>
    /// = **公会对象指针**。★ 旁证（不是推断）：<c>GameObjectProperties</c> 定名表里
    /// <b><c>+700 = GuildNumber</c></b> ⇒ <c>+704</c> 正是紧随其后的公会指针槽
    /// （两名同出 <c>gs_sol2_registrar.tsv</c> 注册点直出）。
    /// ⚠ 本仓**未建模公会对象**（见 <c>GuildProtocol</c> 类注释的「实装边界」：
    /// <c>+704/+46/+1440/纹章 map</c> 与状态字 <c>+1164</c> 均未建模）⇒ 本常量现**无读者**，
    /// 只作留档；取值一律走 <see cref="GuildWarState"/> 注入口。
    /// </summary>
    internal const int GuildPointerOffset = 704;

    /// <summary>
    /// ★ 原版 <c>sub_1404A96E0</c> 读的 <c>*(BYTE*)(公会对象 + 1433)</c> = **公会战争态字节**。
    /// ⚠ **语义未取证** —— 只知分支结构区别对待 <c>==1</c> / <c>==0</c> / <c>其余值</c> 三档
    /// （见 <see cref="GObjCheckWarStatus"/> 的逐字转录）⇒ 按本仓铁律「按原始偏移移植、
    /// 不臆造字段名」留档为偏移常量，不起语义名。
    /// </summary>
    internal const int GuildWarStateOffset = 1433;

    /// <summary>
    /// ★★ <b>公会战争态字节的取值口</b>（原版两步：<c>*(QWORD*)(obj+704)</c> 拿公会对象 →
    /// <c>*(BYTE*)(公会+1433)</c> 拿战争态）。本仓未建模公会对象 ⇒ 两步合成一个注入口：
    /// <list type="bullet">
    /// <item><b>返回 <c>null</c></b> = 该对象**无公会**（= 原版 <c>+704 == 0</c>）</item>
    /// <item>返回具体字节 = 有公会，且其 <c>+1433</c> 为该值</item>
    /// </list>
    /// <para>⚠ <b>默认 <c>null</c> ⇒ 双方一律「无公会」⇒ <see cref="GObjCheckWarStatus"/> 恒返 <c>false</c></b>。
    /// 这**不是**「为了让脚本不抛而注册的恒 0 桩」—— 它是原版逻辑在「两个对象都没有公会」这一
    /// 输入下的**真实取值**（走 <c>else</c> 支的 <c>if (!v3) return 0;</c>），
    /// 且全逻辑已按伪码逐字移植 ⇒ 公会对象建模后把本委托接上即自动生效，无需改判据。
    /// 与 <see cref="MoneyChanged"/>（通知回调未建模时什么都不发）同一处置范式。</para>
    /// </summary>
    internal static Func<GameObject, byte?>? GuildWarState = null;

    /// <summary>
    /// ★★ <c>gObjCharacterReduceZen(lpObj, amount, bNotify, bCheckOnly)</c> —— 复刻 <c>sub_1404B4210</c>
    /// （逐字，<c>shard_017</c> 直取；Lua 面编组器 <c>sub_1401409E0</c>）。
    ///
    /// <para>二进制逐字：</para>
    /// <code>
    /// v4 = *(QWORD*)(obj + 216);          // ★ 216 = Money (I64) —— 本仓已在册
    /// if (v4 &lt; a2) return 0;              // 余额不足 ⇒ false
    /// if (a4 != 1) {                      // ★ a4 == 1 ⇒ **只检查不扣款**
    ///   v6 = v4 - a2;
    ///   v7 = (v6 &gt;= 1) ? v6 : 0;          // 钳到 0（余额恰够时 v6==0）
    ///   *(QWORD*)(obj + 216) = v7;
    ///   if (a3 == 1) sub_14041FAD0(*obj, v7);   // ★ a3 == 1 ⇒ 通知客户端
    /// }
    /// return 1;
    /// </code>
    ///
    /// <para>⚠ **未实装的一半（如实登记）**：<c>sub_14041FAD0</c> 是「金钱变更通知帧」，
    /// 本仓**尚无该帧的取证**（无对应构造），故 <c>bNotify</c> 这一路**只回调
    /// <see cref="MoneyChanged"/>、不发帧** —— 不伪造回帧。
    /// 脚本实参实测（`DeathPenalty.lua:228`）= <c>(lpObj, math.floor(deczen), false, false)</c> ⇒
    /// **通知与检查两支都不走**，故该缺口对当前脚本流**无行为影响**。</para>
    ///
    /// <para>⚠ 收参口径：原版用 <c>lua_toboolean</c>（**仅 nil/false 为假，0 为真**），
    /// 本仓按 C# <c>bool</c> 收参（MoonSharp 转换）。脚本侧实测一律传**字面 <c>false</c>** ⇒ 两条口径无分歧。</para>
    /// </summary>
    internal static bool GObjCharacterReduceZen(
        GameObjectResolver resolve, DynValue obj, double amount, bool notifyClient, bool checkOnly)
    {
        if (!resolve(obj, out GameObject? go) || go is null)
        {
            return false;
        }

        if (!go.TryGet("Money", out object? raw) || raw is null)
        {
            return false;
        }

        long zen = Convert.ToInt64(raw);

        // 原版：lua_isinteger ? lua_tointegerx : llround(lua_tonumberx)
        long need = (long)Math.Round(amount, MidpointRounding.AwayFromZero);

        if (zen < need)
        {
            return false;
        }

        if (!checkOnly)
        {
            long left = zen - need;
            if (left < 1)
            {
                left = 0;
            }

            go.TrySet("Money", left);

            if (notifyClient)
            {
                MoneyChanged?.Invoke(go, left);
            }
        }

        return true;
    }

    /// <summary>
    /// 金钱变更的通知回调 —— 原版 <c>sub_14041FAD0(objIndex, newMoney)</c>（**帧格式未取证**）。
    /// 本仓暂无该帧 ⇒ 置空时**什么都不发**，由 <see cref="GObjCharacterReduceZen"/> 如实登记。
    /// </summary>
    internal static Action<GameObject, long>? MoneyChanged = null;

    /// <summary>
    /// ★★ <c>gObjCheckDuelStatus(lpObj, lpTarget)</c> —— 复刻 <c>sub_1404A9740</c>
    /// （逐字，<c>shard_017</c> 直取；Lua 面编组器 <c>sub_14013F600</c>，返回 <c>lua_pushboolean</c>）。
    ///
    /// <para>二进制逐字（<c>_DWORD *a1</c> / <c>_DWORD *a2</c>，下标按 4 字节计）：</para>
    /// <code>
    /// n = a1[346];                          // ★ 346×4 = 1384 = DuelUser（本仓已定名）
    /// if ((unsigned)n &lt;= 0x658F) goto L4;   // 0x658F = 25999
    /// if ((unsigned)a2[346] &gt; 0x658F) return 0;
    /// if (n &gt;= 0) goto L4;
    /// return 1;
    /// L4: if (n &lt; 26000) return a1[0] != a2[0];   // ★ 偏移 0 的 dword（语义未定名）
    /// return 1;
    /// </code>
    ///
    /// <para>⚠ <c>a1[0]</c> 在 <c>GameObjectProperties</c> 里**没有条目**（该表从偏移 24 起）
    /// ⇒ 按铁律读原始 dword，不猜语义。</para>
    ///
    /// <para>⚠★ **脚本侧缺陷（原版同病，只登记）**：4 处调用一律写作
    /// <c>gObjCheckDuelStatus(lpObj, lpTarget) ~= 1</c>（<c>SkillDamageCalc.lua:531/571/984/2009</c>）。
    /// 本函数返回的是 **boolean**，而 Lua 里 boolean 与 number 永不等 ⇒ <c>~= 1</c> **恒为真**
    /// ⇒ 这个守卫**从不拦截任何东西**。与 <c>Welcome.lua:1</c> 传字符串字面量同族。</para>
    /// </summary>
    internal static bool GObjCheckDuelStatus(GameObjectResolver resolve, DynValue obj, DynValue target)
    {
        if (!resolve(obj, out GameObject? a) || a is null
            || !resolve(target, out GameObject? b) || b is null)
        {
            return false;
        }

        if (!GameObjectStorage.TryGetI32(a, DuelUserOffset, out int n)
            || !GameObjectStorage.TryGetI32(b, DuelUserOffset, out int m))
        {
            return false;
        }

        // 原版的两级 goto 归并为「是否落到 LABEL_4」的等价结构。
        bool atLabel4;
        if ((uint)n <= DuelStatusMaxIndex)
        {
            atLabel4 = true;
        }
        else if ((uint)m > DuelStatusMaxIndex)
        {
            return false;
        }
        else
        {
            atLabel4 = n >= 0; // n >= 0 ⇒ goto LABEL_4；n < 0 ⇒ return 1
        }

        if (!atLabel4)
        {
            return true;
        }

        if (n >= DuelStatusMaxObject)
        {
            return true;
        }

        return GameObjectStorage.TryGetI32(a, ObjectLeadDwordOffset, out int rawA)
            && GameObjectStorage.TryGetI32(b, ObjectLeadDwordOffset, out int rawB)
            && rawA != rawB;
    }

    /// <summary>
    /// ★★ <c>gObjCheckWarStatus(lpObj, lpTarget)</c> —— 复刻 <c>sub_1404A96E0</c>
    /// （逐字，<c>shard_017</c> 直取；蹦床 <c>sub_14006A740</c> · Lua 面 dispatcher
    /// <c>sub_14013D5D0</c> → 编组器 <c>sub_14013F600</c>，实测含 <c>lua_pushboolean</c> ⇒ 返回 bool）。
    ///
    /// <para>二进制逐字（<c>p = *(QWORD*)(a1+704)</c> 公会指针 · <c>q = *(QWORD*)(a2+704)</c> ·
    /// <c>w(x) = *(BYTE*)(x+1433)</c> 战争态字节）：</para>
    /// <code>
    /// v2 = *(QWORD*)(a1 + 704);                     // p
    /// if (v2 &amp;&amp; *(BYTE*)(v2 + 1433) == 1) {       // 有公会 ∧ w1 == 1
    ///     v3 = *(QWORD*)(a2 + 704);                 // q
    ///     if (!v3 || !*(BYTE*)(v3 + 1433)) return 1;   // 无公会 ∨ w2 == 0
    /// } else {
    ///     v3 = *(QWORD*)(a2 + 704);
    ///     if (!v3) return 0;                        // 无公会
    /// }
    /// if (*(BYTE*)(v3 + 1433) != 1) return 0;       // w2 != 1
    /// if (!v2) return 1;                            // p 无公会
    /// return *(BYTE*)(v2 + 1433) == 0;              // ★ w1 == 0（不是 w1 != 1）
    /// </code>
    ///
    /// <para>★★ <b>为什么不能化简成 XOR</b>（<c>Lua桥接层规格 §23.4</c> 早已点名这条分叉，本轮照办）：
    /// 在 <c>w ∈ {0,1}</c> 全域内它确实等价于「<c>w==1</c> 的异或」，但末行是 <b><c>w1 == 0</c></b>
    /// 而非 <c>w1 != 1</c> ⇒ 当 <c>w1 ∉ {0,1}</c>（如 2）且 <c>w2 == 1</c> 时，
    /// 逐字转录返 <b>false</b>，而任何「按真值异或」的化简都会返 <b>true</b>。
    /// <c>+1433</c> 的取值域未取证 ⇒ 不能断言 <c>∉{0,1}</c> 不可达 ⇒ 照分支结构原样移植。
    /// 该分叉点已由自检 <c>war-status/divergent-w1</c> 断言钉住（变异检查靶点）。</para>
    ///
    /// <para>⚠★ <b>脚本侧缺陷（原版同病，只登记不修）</b>：4 处调用一律写作
    /// <c>gObjCheckWarStatus(lpObj, lpTarget) ~= 1</c>（<c>SkillDamageCalc.lua:530/570/983/2008</c>，
    /// 分属 <c>SkillGreaterLife</c> / <c>SkillGreaterCriticalDamage</c> /
    /// <c>SkillGreaterDefenseSuccessRate</c> / <c>SkillCrowForces</c>）。本函数返回 <b>boolean</b>，
    /// 而 Lua 里 boolean 与 number 永不等 ⇒ <c>~= 1</c> <b>恒为真</b> ⇒ 这个守卫**从不拦截任何东西**，
    /// 与紧邻下一行的 <see cref="GObjCheckDuelStatus"/> **同病**（该方法注释里已登记同一句）。
    /// ⇒ ★ 推论：<b>本函数的返回值在那 4 个调用点上不可观测</b>，故自检**直接断言返回值**，
    /// 不试图经脚本守卫来验（经守卫验等于什么都没验）。</para>
    ///
    /// <para>★ 本轮修的是<b>「调用 nil 会抛」</b>那半边：此前该名字未注册，脚本一旦走到
    /// <c>and gObjCheckWarStatus(...)</c>（<c>lpTarget</c> 非 nil ⇒ 无短路保护）即
    /// <c>attempt to call a nil value</c>。登记见 <c>GameServer_代码地图 §四-55</c>。</para>
    ///
    /// <para>⚠ 实参解析失败（脚本传 nil / 非对象）⇒ 返 <c>false</c>，与
    /// <see cref="GObjCheckDuelStatus"/> 同款处置（原版此路径会解引用空指针崩，本仓不复刻崩）。</para>
    /// </summary>
    internal static bool GObjCheckWarStatus(GameObjectResolver resolve, DynValue obj, DynValue target)
    {
        if (!resolve(obj, out GameObject? a) || a is null
            || !resolve(target, out GameObject? b) || b is null)
        {
            return false;
        }

        // null = 原版 `+704 == 0`（无公会）；未注入 ⇒ 双方一律无公会（见 GuildWarState 注释）。
        byte? p = GuildWarState?.Invoke(a);
        byte? q = GuildWarState?.Invoke(b);
        bool hasP = p.HasValue, hasQ = q.HasValue;
        byte w1 = p.GetValueOrDefault(), w2 = q.GetValueOrDefault();

        if (hasP && w1 == 1)
        {
            if (!hasQ || w2 == 0)
            {
                return true;
            }
            // 原版此处**不返回**，落到下方尾部（q 有公会 ∧ w2 != 0）
        }
        else if (!hasQ)
        {
            return false;      // 原版 else 支的 `if (!v3) return 0;`
        }

        // ── 尾部（原版两个分支的汇合处；此处 q 必非空）──
        if (w2 != 1)
        {
            return false;
        }
        if (!hasP)
        {
            return true;
        }
        return w1 == 0;        // ★ 逐字：`== 0` 而非 `!= 1`（分叉点，勿化简）
    }

    /// <summary>
    /// ★ <c>CheckEnhanceLevel(obj)</c> —— 复刻 <c>sub_14003DB20</c>。
    ///
    /// <para>二进制逐字：</para>
    /// <code>
    /// if (dword_1444D4984) {                      // 全局开关 A
    ///   if (dword_1444D4970) {                    // 全局开关 B
    ///     if (*(int16*)(obj + 184) &gt;= 400) {      // ★ 184 = Level (I16)
    ///       n2 = *(BYTE*)(obj + 183);             // ★ 183 = ChangeUp (U8)
    ///       if (n2 &gt;= 2 &amp;&amp; *(DWORD*)(obj+1924) &gt;= dword_1444D4980 &amp;&amp; n2 &gt;= 3)
    ///         return true;                        //          ★ 1924 = MasterLevel (I32)
    ///     } } }
    /// return false;
    /// </code>
    ///
    /// <para>★★ 三个偏移与我方 691 表<b>逐条吻合</b>（<c>ChangeUp@183</c>、<c>Level@184</c>、
    /// <c>MasterLevel@1924</c>）—— 这是属性表与二进制之间的又一次独立交叉验证。</para>
    ///
    /// <para>⚠ <c>n2 &gt;= 2 &amp;&amp; ... &amp;&amp; n2 &gt;= 3</c> 是原版的冗余写法，等价于 <c>n2 &gt;= 3</c>。</para>
    /// </summary>
    internal static bool CheckEnhanceLevel(GameObjectResolver resolve, DynValue obj)
        => resolve(obj, out GameObject? go) && go is not null && go.CheckEnhanceLevel();

    /// <summary>
    /// ★★ <c>CheckMasterLevel(lpObj)</c> —— 复刻 <c>sub_14003DA90</c>。
    /// <c>dword_1444D4970 &amp;&amp; Level@184 &gt;= 400 &amp;&amp; ChangeUp@183 &gt;= 2</c>。
    /// ★ 原版开关零写 xref（R80，见 .ida-mcp/_r80_skill_switches_zero_write.md）⇒ 恒 0：
    ///   原版出厂态此函数**恒 false**；本实现 <c>MasterSkillEnabled=false</c> 与之一致。
    /// </summary>
    internal static bool CheckMasterLevel(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !MasterSkillEnabled)
        {
            return false;
        }

        return TryGetInt(go, "Level", out int level)
            && TryGetInt(go, "ChangeUp", out int changeUp)
            && level >= 400
            && changeUp >= 2;
    }

    /// <summary>
    /// ★★ <c>CheckAbilityLevel(lpObj)</c> —— 复刻 <c>sub_14000FF70</c>。
    /// 五个全局开关/阈值与四个对象字段全部保留；开关零写 xref（R80）⇒ 原版出厂恒 0，本实现默认关与之一致。
    /// </summary>
    internal static bool CheckAbilityLevel(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null
            || !AbilityEnabled
            || !EnhanceEnabled)
        {
            return false;
        }

        return TryGetInt(go, "Level", out int level)
            && TryGetInt(go, "ChangeUp", out int changeUp)
            && TryGetInt(go, "MasterLevel", out int masterLevel)
            && level >= 400
            && changeUp >= 2
            && masterLevel >= EnhanceMasterLevelMin
            && changeUp >= 3
            && masterLevel + level >= AbilityTotalLevelMin
            && changeUp >= 4;
    }

    /// <summary>
    /// ★★ <c>GetMasterSkillValue(lpObj, skillIndex)</c> ——
    /// 复刻 <c>sub_14003DAC0 → sub_1403B3A30</c>。
    /// 表未装载、对象技能槽未命中或职业块/等级越界 ⇒ 0。
    /// </summary>
    internal static double GetMasterSkillValue(GameObjectResolver resolve, DynValue obj, double skillIndex)
        => resolve(obj, out GameObject? go) && go is not null
            ? MasterSkillValueCore(go, ToInt32(skillIndex))
            : 0;

    /// <summary>
    /// 大师技能值核心 —— 复刻 <c>sub_1403B3A30</c>（**公式族也走它**，见 <see cref="GetFormulaDarknessDefense"/>）。
    /// 门序与原版逐字一致：① <c>dword_1444D4974</c> 旁路 或 <c>Level≥400 ∧ ChangeUp≥2</c> ·
    /// ② <c>Type == 1</c>（User）· ③ 对象技能槽 · ④ 主表类块 · ⑤ 槽 <c>+8</c> 的 0-based 等级 ≤ 20。
    /// </summary>
    internal static double MasterSkillValueCore(GameObject go, int skillIndex)
    {
        if (!MasterSkillLevelGateBypass
            && (!TryGetInt(go, "Level", out int level) || !TryGetInt(go, "ChangeUp", out int changeUp)
                || level < 400 || changeUp < 2))
        {
            return 0;
        }

        if (!TryGetInt(go, "Type", out int type) || type != GameObject.ObjectTypeUser)
        {
            return 0;
        }

        if (!go.TryFindMasterSkillSlot(skillIndex, out GameObjectMasterSkillSlot slot)
            || !TryGetInt(go, "Class", out int classIndex)
            || !GameObjectMasterSkillTable.TryGetValue(slot.SkillIndex, classIndex, slot.Level, out float value))
        {
            return 0;
        }

        return value;
    }

    /// <summary><c>GetMasterSkillLevel(lpObj, skillIndex)</c> —— 返回数组项 +8 的 1-based 等级。</summary>
    internal static double GetMasterSkillLevel(GameObjectResolver resolve, DynValue obj, double skillIndex)
    {
        if (!resolve(obj, out GameObject? go) || go is null
            || !TryGetInt(go, "Type", out int type)
            || type != GameObject.ObjectTypeUser)
        {
            return 0;
        }

        return go.TryFindMasterSkillSlot(ToInt32(skillIndex), out GameObjectMasterSkillSlot slot)
            ? slot.Level + 1
            : 0;
    }

    /// <summary>
    /// ★★ <c>GetEnhanceSkillValue(lpObj, skillIndex, group)</c> ——
    /// 复刻 <c>sub_14003DB00 → sub_14028B820</c>。返回值按原版 float 语义传回 Lua number。
    /// </summary>
    internal static double GetEnhanceSkillValue(
        GameObjectResolver resolve,
        DynValue obj,
        double skillIndex,
        double group)
        => resolve(obj, out GameObject? go) && go is not null
            ? EnhanceSkillValueCore(go, ToInt32(skillIndex), ToInt32(group))
            : 0;

    /// <summary>
    /// 强化技能值核心 —— 复刻 <c>sub_14028B820</c>。
    /// ★ 本函数同时是 <see cref="CheckSkillRadio"/> 里那条 **1009 加成**的实现
    /// （<c>sub_140462BF0</c> 直接以 <c>qword_147122940</c> 为表基址调用它，第八十五轮取证）。
    ///
    /// <para>门序与原版逐字一致：① <c>MasterLevel ≥ dword_1444D4980</c>
    /// （本仓 <see cref="EnhanceMasterLevelMin"/>，原版静态 0）· ② <c>ChangeUp ≥ 3</c>（<c>obj+183</c>）·
    /// ③ <c>Type == User</c>（<c>obj+128 == 1</c>）· ④ 槽扫描 <c>sub_140465260</c> ·
    /// ⑤ 强化表 <c>qword_147122940</c> 命中 ⇒ 返回 <c>(int)*(float*)(rec + 4·level + 32)</c>。</para>
    /// </summary>
    internal static double EnhanceSkillValueCore(GameObject go, int skillIndex, int group)
    {
        if (!TryGetInt(go, "MasterLevel", out int masterLevel)
            || !TryGetInt(go, "ChangeUp", out int changeUp)
            || !TryGetInt(go, "Type", out int type)
            || masterLevel < EnhanceMasterLevelMin
            || changeUp < 3
            || type != GameObject.ObjectTypeUser)
        {
            return 0;
        }

        if (!go.TryFindEnhanceSkillSlot(skillIndex, group, out GameObjectEnhanceSkillSlot slot)
            || !TryGetInt(go, "Class", out int classIndex)
            || !GameObjectEnhanceSkillTable.TryGetValue(
                slot.SkillIndex, classIndex, slot.Group, slot.Level, out float value))
        {
            return 0;
        }

        return value;
    }

    /// <summary>
    /// ★★ <c>CheckSkillRadio(lpObj, skillIndex, x1, y1, x2, y2)</c> ——
    /// 复刻 <c>sub_14003DFA0 → sub_140462BF0</c>：技能半径 ≥ 两点欧氏距离。
    ///
    /// <para><b>半径 = 技能主表[skill].<c>+276</c>（<c>Radio</c>）+ 1009 加成</b>（★ 第八十五轮一手取证，
    /// <c>sub_140462BF0</c> 全文 + 反汇编解出两个 Hex-Rays 未跟踪变量后定案，**是加法**）：</para>
    /// <code>
    /// v10 = 技能主表[skill].+276 ; if (v10 == 0) return false
    /// if (效果组 301 生效) v10 += dword_1444D7370       // Skill.dat SwordFuryConstB
    /// if (obj+128 == 1) {                                 // 仅 User
    ///     slot = sub_140465260(obj, skill, group=0xFF)     // ★ selector = 技能号
    ///     if (slot) v10 += sub_14028B820(qword_147122940, obj, 1009, slot[+14])   // slot[+14] = Group
    /// }
    /// return v10 &gt;= 欧氏距离
    /// </code>
    ///
    /// <para>数值消费订正：0x1444C54F0 + 4*18336 = dword_1444D7370，
    /// 由 Skill.dat 装载器以 a1[18336] 写入；旧“零写所以恒 0”的结论无效。</para>
    /// </summary>
    internal static bool CheckSkillRadio(
        GameObjectResolver resolve,
        DynValue obj,
        double skillIndex,
        double x1,
        double y1,
        double x2,
        double y2)
    {
        return resolve(obj, out GameObject? go) && go is not null
            && CheckSkillRadioCore(go, ToInt32(skillIndex), ToInt32(x1), ToInt32(y1), ToInt32(x2), ToInt32(y2));
    }

    internal static bool CheckSkillRadioCore(GameObject go, int skillIndex, int x1, int y1, int x2, int y2)
    {
        if (!GameObjectMasterSkillTable.TryGetDefinition(skillIndex, out GameObjectMasterSkillTable.Definition definition))
        {
            return false;
        }

        int radius = definition.Radius;

        // ★ 原版 `if (v10 == 0) return false;` —— 在两条加法**之前**。本仓此前漏了这道门
        //   （半径 0 且距离 0 时会误判为 true），第八十五轮补。
        if (radius == 0)
        {
            return false;
        }

        if (go.CheckEffectByGroup(301))
        {
            radius += SkillInfoTable.Current.SwordFuryConstB;
        }

        // ★ 1009 加成：原版 slot1 = sub_140465260(obj, skill, group=0xFF)，
        //   命中才取 `sub_14028B820(..., 1009, slot1[+14])`；slot1[+14] 即该槽的 Group。
        if (go.TryFindEnhanceSkillSlot(skillIndex, -1, out GameObjectEnhanceSkillSlot radioSlot))
        {
            radius += (int)EnhanceSkillValueCore(go, RadioBonusSelector, radioSlot.Group);
        }

        double dx = ToInt32(x1) - (double)ToInt32(x2);
        double dy = ToInt32(y1) - (double)ToInt32(y2);
        double distance = Math.Sqrt((dx * dx) + (dy * dy));
        return radius >= distance;
    }

    /// <summary><c>CheckSkillRadio</c> 半径加成的选择子 —— 原版 <c>sub_140462BF0</c> 里的
    /// <c>mov r8d, 3F1h</c>（<c>3F1h = 1009</c>）。</summary>
    internal const int RadioBonusSelector = 1009;

    // ==================== 公式族（第三十八轮） ====================
    //
    // 原版 8 个 `GetFormula*` 全在 `0x140039A30..0x140039DD0`，**每个都只是一行壳**：
    //     return 后处理( sub_140309360(&qword_148AAF2B0, 7, index, argv…) )
    // ★ 可变参 **Hex-Rays 全丢了**（反编译体只有 95~216 字符，看着像无参）—— 只能从反汇编读。
    //   x64 可变参序 = r9d, [rsp+20h], [rsp+28h], [rsp+30h]。
    //
    // | API | idx | 实参（对象偏移 → 我方属性名） | 后处理 |
    // |---|---|---|---|
    // | SwordPowerMagicDamage   | 0 | arg1 = AddEnergy+Energy；arg2..4 = 槽1武器项 v | (int)公式 + (int)大师技能 469 | ✅ 第66轮 |
    // | SwordPowerAttackSpeed   | 1 | arg1 = AddEnergy+Energy | (int)公式 | ✅ |
    // | SwordPowerLifeReduction | 2 | arg1 同上 | (int)(公式 × f32[obj+0x100] = MaxLife) | ✅ |
    // | SwordPowerDefenseRate   | 3 | arg1 同上 | (int)(公式 × (obj[0x11C]+obj[0x0EC]) = Dexterity+AddDexterity) | ✅ |
    // | DarknessCurseDamage     | 4 | arg1 同上；arg2..4 = 槽0武器项 v | (int)公式 + (int)大师技能 770 | ✅ 第66轮 |
    // | DarknessDefense         | 5 | arg1 同上 | (int)(公式 + 大师技能 771) | ✅ |
    // | DarknessLifeReduction   | 6 | arg1 同上 | (int)(公式 × MaxLife) | ✅ |
    // | BatFlockDOTDamage       | 9 | 四槽同值 = (i16)obj[0xB8]+obj[0x784] = **Level+MasterLevel** | (int)公式 | ✅ |

    /// <summary>`//Character`（type 7）段的公式取值。表未装 / 无该 index ⇒ false（调用方返回 0，**不编造**）。</summary>
    private static bool TryCharacterFormula(int index, IReadOnlyList<double> args, out double value)
    {
        value = 0;
        if (!FormulaTable.TryGetCurrent(CharacterFormulaType, index, out string formula))
        {
            return false;
        }

        value = FormulaEvaluator.Evaluate(formula, args, out _, out _);
        return true;
    }

    /// <summary><c>//Character</c> 段号（公式族全部走这一段）。</summary>
    internal const int CharacterFormulaType = 7;

    /// <summary>`…Defense` 额外加的那条大师技能号（原版 <c>mov r8d, 303h</c>）。</summary>
    internal const int DarknessDefenseAddSkill = 0x303;

    /// <summary>`…MagicDamage` 额外加的大师技能号（原版 <c>mov r8d, 1D5h</c>）——
    /// ★ 该 API **已注册**（第六十六轮起；第七十七轮订正本行原写的「当前**未注册**」，
    /// 与本文件注册处「★ 8 个**全部注册**」及自检「必须已注册」断言直接矛盾）。</summary>
    internal const int SwordPowerMagicDamageAddSkill = 0x1D5;

    /// <summary>`…CurseDamage` 额外加的大师技能号（原版 <c>mov r8d, 302h</c>）——
    /// ★ 该 API **已注册**（同上，第七十七轮订正）。</summary>
    internal const int DarknessCurseDamageAddSkill = 0x302;

    /// <summary>7 个 API 共用的第 1 实参 = <c>obj[0x124] + obj[0xF4]</c> = <c>AddEnergy + Energy</c>（总能量）。</summary>
    private static bool TryEnergyTotal(GameObject go, out double value)
    {
        value = 0;
        if (!TryGetInt(go, "Energy", out int energy) || !TryGetInt(go, "AddEnergy", out int addEnergy))
        {
            return false;
        }

        value = energy + addEnergy;
        return true;
    }

    /// <summary>原版一律 <c>cvttsd2si</c>（向零截断）后当整数返回。</summary>
    private static double Truncate(double value) => Math.Truncate(value);

    private static double FormulaWithEnergy(GameObjectResolver resolve, DynValue obj, int index)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !TryEnergyTotal(go, out double energy))
        {
            return 0;
        }

        return TryCharacterFormula(index, [energy], out double value) ? Truncate(value) : 0;
    }

    private static double FormulaWithScale(GameObjectResolver resolve, DynValue obj, int index, string scaleProperty)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !TryEnergyTotal(go, out double energy)
            || !TryGetFloat(go, scaleProperty, out float scale))
        {
            return 0;
        }

        return TryCharacterFormula(index, [energy], out double value) ? Truncate(value * scale) : 0;
    }

    /// <summary><c>GetFormulaSwordPowerAttackSpeed(lpObj)</c> —— 复刻 <c>sub_140039B30</c>（idx 1，<c>%d/500</c>）。</summary>
    internal static double GetFormulaSwordPowerAttackSpeed(GameObjectResolver resolve, DynValue obj)
        => FormulaWithEnergy(resolve, obj, 1);

    /// <summary><c>GetFormulaSwordPowerLifeReduction(lpObj)</c> —— <c>sub_140039BD0</c>（idx 2，再乘 <c>f32[obj+0x100]</c> = MaxLife）。</summary>
    internal static double GetFormulaSwordPowerLifeReduction(GameObjectResolver resolve, DynValue obj)
        => FormulaWithScale(resolve, obj, 2, "MaxLife");

    /// <summary><c>GetFormulaDarknessLifeReduction(lpObj)</c> —— <c>sub_140039D80</c>（idx 6，再乘 MaxLife）。</summary>
    internal static double GetFormulaDarknessLifeReduction(GameObjectResolver resolve, DynValue obj)
        => FormulaWithScale(resolve, obj, 6, "MaxLife");

    /// <summary><c>GetFormulaSwordPowerDefenseRate(lpObj)</c> —— <c>sub_140039B70</c>（idx 3，再乘 <c>obj[0x11C]+obj[0x0EC]</c> = Dexterity+AddDexterity）。</summary>
    internal static double GetFormulaSwordPowerDefenseRate(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !TryEnergyTotal(go, out double energy)
            || !TryGetInt(go, "Dexterity", out int dexterity) || !TryGetInt(go, "AddDexterity", out int addDexterity))
        {
            return 0;
        }

        return TryCharacterFormula(3, [energy], out double value)
            ? Truncate(value * (dexterity + addDexterity))
            : 0;
    }

    /// <summary><c>GetFormulaDarknessDefense(lpObj)</c> —— <c>sub_140039D20</c>（idx 5，再加 <c>sub_1403B3A30(obj, 771)</c>）。</summary>
    internal static double GetFormulaDarknessDefense(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !TryEnergyTotal(go, out double energy)
            || !TryCharacterFormula(5, [energy], out double value))
        {
            return 0;
        }

        return Truncate(value + MasterSkillValueCore(go, DarknessDefenseAddSkill));
    }

    /// <summary><c>GetFormulaBatFlockDOTDamage(lpObj)</c> —— <c>sub_140039DD0</c>（idx 9，四槽同值 = <c>Level+MasterLevel</c>）。</summary>
    internal static double GetFormulaBatFlockDOTDamage(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null
            || !TryGetInt(go, "Level", out int level) || !TryGetInt(go, "MasterLevel", out int masterLevel))
        {
            return 0;
        }

        double arg = level + masterLevel;
        return TryCharacterFormula(9, [arg, arg, arg, arg], out double value) ? Truncate(value) : 0;
    }

    /// <summary>
    /// <c>GetFormulaSwordPowerMagicDamage(lpObj)</c> —— 复刻 <c>sub_140039A30</c>（idx 0）。
    /// 门与 <c>v</c> 读<b>槽 1（左手）</b>：<c>+6</c> 主码 · <c>+228</c> 有物旗 · <c>+32</c> MagicDamageRate ·
    /// <c>+220</c> 耐久系数；缩放 = <c>obj[828]</c> MagicDamageMax；后处理 + 大师技能 <b>469</b>。
    /// </summary>
    internal static double GetFormulaSwordPowerMagicDamage(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !TryEnergyTotal(go, out double energy))
        {
            return 0;
        }

        double v = WeaponTermFromSlot(go, slotIndex: 1, requireKindA: 14, scaleProperty: "MagicDamageMax");
        return TryCharacterFormula(0, [energy, v, v, v], out double value)
            ? Truncate(value) + Truncate(MasterSkillValueCore(go, SwordPowerMagicDamageAddSkill))
            : 0;
    }

    /// <summary>
    /// <c>GetFormulaDarknessCurseDamage(lpObj)</c> —— 复刻 <c>sub_140039C20</c>（idx 4）。
    /// 门与 <c>v</c> 读<b>槽 0（右手）</b>；缩放 = <c>obj[836]</c> CurseDamageMax；+ 大师技能 <b>770</b>。
    /// </summary>
    internal static double GetFormulaDarknessCurseDamage(GameObjectResolver resolve, DynValue obj)
    {
        if (!resolve(obj, out GameObject? go) || go is null || !TryEnergyTotal(go, out double energy))
        {
            return 0;
        }

        double v = WeaponTermFromSlot(go, slotIndex: 0, requireKindA: 13, scaleProperty: "CurseDamageMax");
        return TryCharacterFormula(4, [energy, v, v, v], out double value)
            ? Truncate(value) + Truncate(MasterSkillValueCore(go, DarknessCurseDamageAddSkill))
            : 0;
    }

    /// <summary>
    /// 从背包槽取武器项 <c>v</c>（门失败 ⇒ 0，与原版 <c>xor r8d,r8d</c> 同形）。
    /// 表由 <see cref="InstallItemTable"/> 注入（未注入 ⇒ 门失败 ⇒ 0）。
    /// </summary>
    private static double WeaponTermFromSlot(GameObject go, int slotIndex, int requireKindA, string scaleProperty)
    {
        if (ItemTableShared is null
            || go.Session?.Inventory is not ItemSlot[] inventory
            || slotIndex < 0 || slotIndex >= inventory.Length
            || !TryGetInt(go, scaleProperty, out int scale))
        {
            return 0;
        }

        return ItemDurability.WeaponTerm(inventory[slotIndex], ItemTableShared, requireKindA, scale);
    }

    /// <summary>物品表（GetFormula* 的门用）—— 由 Host 装载后注入；未注入 ⇒ 武器项恒 0。</summary>
    internal static ItemTable? ItemTableShared { get; set; }

    /// <summary>Host 装载 Item.xml 后注入，供公式族门判使用。</summary>
    internal static void InstallItemTable(ItemTable? table) => ItemTableShared = table;

    // ==================== 发送族（第四十轮） ====================

    /// <summary>「按对象槽号发一帧」的宿主回调（由 <c>GameServerHost</c> 注入）。
    /// ★ 未注入 ⇒ 发送类 API **一律不发送**并计入 <see cref="SendSkippedNoHost"/>（不假装发过）。</summary>
    internal delegate bool FrameSender(int objectIndex, ReadOnlySpan<byte> frame);

    internal static FrameSender? SendFrame { get; set; }

    /// <summary>`GCSkillAttackSend` 未做**视口 75 项广播**的次数（`obj+1120` 未建模）。</summary>
    internal static int ViewportBroadcastSkipped { get; private set; }

    /// <summary>
    /// `MoveObjectTo` 门②未发出去的次数（第四十六轮细分）：表内地图扫 MoveList
    /// 无命中（原版同形不发）或命中但地图移动引擎 <c>sub_1404AD190</c>（5.9KB）未建模。
    /// ★ 两表未装载时全零行/零门的「零像」语义也走这里 —— 与原版静态全 0 时同形。</summary>
    internal static int TeleportGateSkipped { get; private set; }

    /// <summary>`MoveObjectTo` 门②命中传送行但引擎未建模而未发的次数（<see cref="TeleportGateSkipped"/> 的细分）。</summary>
    internal static int TeleportRowMatched { get; private set; }

    /// <summary>宿主发送回调未注入 ⇒ 未发的次数。</summary>
    internal static int SendSkippedNoHost { get; private set; }

    /// <summary>「发一帧到 DataServer（内部通道）」的宿主回调（由 <c>GameServerHost</c> 注入）。
    /// ★ 未注入 ⇒ 内部通道类 API **不发送**并计入 <see cref="SendSkippedNoHost"/>（不假装发过）。</summary>
    internal static Func<byte[], bool>? SendToDataServer { get; set; }

    /// <summary>仓库罚金帧已发往 DS 的次数（第九十六轮）。</summary>
    internal static int WareHousePenaltySent { get; private set; }

    /// <summary>会话身份缺失（<c>AccountId</c> 未绑定）⇒ 未组帧的次数。
    /// 原版此处会话必活（能取到账号/句柄）；重写版身份未绑定时不伪造帧。</summary>
    internal static int WareHousePenaltySkippedNoIdentity { get; private set; }

    internal static void ResetSendCounters()
    {
        ViewportBroadcastSkipped = 0;
        TeleportGateSkipped = 0;
        TeleportRowMatched = 0;
        SendSkippedNoHost = 0;
        WareHousePenaltySent = 0;
        WareHousePenaltySkippedNoIdentity = 0;
    }

    private static bool TrySend(int objectIndex, byte[] frame)
    {
        if (SendFrame is null)
        {
            SendSkippedNoHost++;
            return false;
        }

        return SendFrame(objectIndex, frame);
    }

    /// <summary>
    /// <c>GCSkillAttackSend(lpObj, skill, target, flag)</c> —— 复刻 <c>sub_14003E5D0 → sub_140484800</c>。
    /// 形参序由**厂商脚本一手核定**：`SkillDamageCalc.lua` 共 17 处
    /// `GCSkillAttackSend(lpObj, SkillIndex, lpTarget, 1)`（`lpTarget` 是 GameObject）。
    ///
    /// <para>⚠ <b>只发施法者自己那一帧</b>：原版发完还会遍历**视口 75 项**（<c>obj+1120</c>，6 B/项，
    /// 项 <c>[+1] ∈ {1,6}</c> 时向项 <c>[+2]</c> 的 objIdx 再发同一帧）。
    /// <c>obj+1120</c> 是**每对象运行期状态，本重写版未建模** ⇒ 这一段不发并计数
    /// （<see cref="ViewportBroadcastSkipped"/>）。即：施法者自己看得到，同屏其他人看不到。</para>
    /// </summary>
    internal static bool GcSkillAttackSend(
        GameObjectResolver resolve,
        DynValue obj,
        double skill,
        DynValue target,
        double flag)
    {
        if (!resolve(obj, out GameObject? caster) || caster is null
            || !resolve(target, out GameObject? victim) || victim is null)
        {
            return false;
        }

        byte[] frame = SkillSendProtocol.BuildGcSkillAttack(
            caster.Index, ToInt32(skill), victim.Index, ToInt32(flag));
        bool sent = false;
        if (TryGetInt(caster, "Type", out int type) && type == GameObject.ObjectTypeUser)
        {
            sent = TrySend(caster.Index, frame);
        }

        // ★ 第五十五轮起：视口 75 项广播**真发**（此前只发施法者自己那一帧并计数）。
        //   原版遍历的是 obj+1120（数组 B），对 [1] ∈ {1,6} 的条目发同一帧
        //   —— 即 `sub_1404B8150` 的判据，实装为 ViewportTables.BroadcastSeenBy。
        int broadcast = ViewportTables.BroadcastSeenBy(caster.Index, frame);
        if (broadcast == 0)
        {
            ViewportBroadcastSkipped++;
        }

        return sent;
    }

    // ---- 第九十四轮：爆炸族两 API（P1 刀一）—— 语义全部在 CombatPipeline（两引擎全文复刻）----

    /// <summary><c>SkillSpinStepExplosion(lpObj, lpTarget, skill, bonus)</c> —— 复刻
    /// <c>sub_14003E5A0 → sub_14003E3A0</c>（500B 全文）；实现体 = <see cref="CombatPipeline.SpinStepExplosion"/>。</summary>
    internal static bool SkillSpinStepExplosion(
        GameObjectResolver resolve,
        DynValue obj,
        DynValue target,
        double skill,
        double bonus)
    {
        if (!resolve(obj, out GameObject? caster) || caster is null
            || !resolve(target, out GameObject? victim) || victim is null)
        {
            return false;
        }

        return CombatPipeline.SpinStepExplosion(caster, victim, ToInt32(skill), bonus);
    }

    /// <summary><c>SkillMagicGladiatorExplosion(lpObj, skill, bonus)</c> —— 复刻
    /// <c>0x14003E5C0 → sub_140479820</c>（743B 全文）；实现体 = <see cref="CombatPipeline.MagicGladiatorExplosion"/>。</summary>
    internal static bool SkillMagicGladiatorExplosion(
        GameObjectResolver resolve,
        DynValue obj,
        double skill,
        double bonus)
    {
        if (!resolve(obj, out GameObject? caster) || caster is null)
        {
            return false;
        }

        return CombatPipeline.MagicGladiatorExplosion(caster, ToInt32(skill), bonus);
    }

    /// <summary>
    /// <c>GDWareHouseReducePenaltyMoney(lpObj, rate)</c> —— 复刻 <c>0x14005B6A0 → sub_1404BB130</c>（全文）。
    /// 形参由厂商脚本核定：<c>DeathPenalty.lua:230</c> 传 <c>(lpObj, iDownMoneyRate)</c>（P1 刀二，第九十六轮）。
    ///
    /// <para><b>语义（两侧一手伪码对撞）</b>：PK 惩罚 —— 把该账号仓库金额改为当前的 <c>rate%</c>。
    /// GS 侧组 40B DEVS 帧投内部通道（<c>sub_1404CA2E0(qword_144829228, 帧, 0x28)</c>，全库唯一
    /// 多租户上行管道，第九十轮批刀 C 定名）；
    /// DS 对侧（主分发器 <c>sub_1400296E0</c> 的 <c>case 5</c> / <c>sub=0x40</c> 支）读
    /// <c>SELECT Money FROM warehouse WHERE AccountIndex=&lt;帧[32..39]&gt;</c>，
    /// 算 <c>新Money = rate × Money / 100</c>（乘法 int 回绕、除法**无符号**；&lt;1 归 0）后
    /// <c>UPDATE warehouse SET Money=新Money</c>，<b>无回帧</b>。
    /// ★ 脚本实参名 <c>iDownMoneyRate</c> = <b>保留百分比</b>，不是扣减额 —— 帧[24..27] 的语义由
    /// DS 侧消费式坐实，不从名字推断。</para>
    ///
    /// <para><b>40B 帧布局（<c>sub_1404BB130</c> 逐字段 + 栈偏移换算）</b>：</para>
    /// <code>
    /// [0]      0x38        DEVS 魔数
    /// [1..4]   =40 (LE32)  帧总长
    /// [5]      0xF9        魔数2
    /// [6..9]   0x00050040  LE ⇒ [6]=0x40(sub) [7]=0x00(opcode) [8]=0x05(head) [9]=0x00
    /// [10..20] 账号 11B    = *(QWORD)(obj+131) + *(DWORD)(obj+138)（原版裸 11B 搬运；重写版
    ///                      ASCII + NUL 填充 + 截断，同 GameProtocol.WriteFixedString 口径）
    /// [21..23] 垫          原版未初始化（栈残留）；重写版置零 —— 已知偏差
    /// [24..27] rate (LE32) double→int 截断（0x14005B6A0 的 (unsigned int)(int)a2）
    /// [28..31] 垫          同 [21..23]
    /// [32..39] (QWORD LE)  *(QWORD)(obj+8) = 会话句柄（本仓 <c>ClientSession.SessionToken</c> 同源：
    ///                      DG 请求的 Handle 即与 sess+8 比对）—— DS 侧用它当 warehouse.AccountIndex 查询键
    /// </code>
    ///
    /// <para><b>重写版边界</b>：① 原版按 <c>obj+0</c> 自索引从全局表重取对象，重写版直接用解析到的对象
    /// （同一性由 GetUser 缓存保证）；② 原版无条件打日志串
    /// <c>[PkSystem][WareHouseZenReductionPenalty][Account:%s][Name:%s][PkLevel:%d][Amount:%d]</c>
    /// （账号@131 / 名字@142 / PkLevel@344），重写版以计数器承载（本层无日志注入面）；
    /// ③ 对象解析失败 / 身份未绑定 / 上游未连 ⇒ 返回 false 并计数（原版空槽会解引用崩溃，不复刻崩溃）。
    /// ★ 厂商脚本 <c>DeathPenalty.lua</c> 里 <c>enable_lose_zen = 0</c> —— 该链在出厂脚本整体关闭；
    /// 本实装只保证「打开时逐字节同帧、DS 侧同式消费」。</para>
    /// </summary>
    internal static bool GDWareHouseReducePenaltyMoney(
        GameObjectResolver resolve,
        DynValue obj,
        double rate)
    {
        if (!resolve(obj, out GameObject? go) || go is null)
        {
            return false;
        }

        ClientSession? session = go.Session;
        if (session?.AccountId is null)
        {
            WareHousePenaltySkippedNoIdentity++;
            return false;
        }

        if (SendToDataServer is null)
        {
            SendSkippedNoHost++;
            return false;
        }

        // ★ 原版 0x14005B6A0 = (unsigned int)(int)a2 —— C 裸截断（向零）；
        //   **不是**本仓通用的 llround 语义（ToInt32 服务 sol2 数字绑定的既有一族）。
        //   越界/非有限值按本仓既有约定归 0（原版此处为 UB，不复刻 UB）。
        int rateInt = rate is >= int.MinValue and <= int.MaxValue ? (int)rate : 0;
        byte[] frame = BuildWareHousePenaltyFrame(session.AccountId, session.SessionToken, rateInt);
        bool sent = SendToDataServer(frame);
        if (sent)
        {
            WareHousePenaltySent++;
        }

        return sent;
    }

    /// <summary>仓库罚金 40B 帧构建器 —— 布局见 <see cref="GDWareHouseReducePenaltyMoney"/>（纯函数，台架直测）。</summary>
    internal static byte[] BuildWareHousePenaltyFrame(string account, long sessionToken, int rate)
    {
        var frame = new byte[40];
        frame[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x40;
        frame[8] = 0x05;
        GameProtocol.WriteFixedString(frame.AsSpan(10, 11), account);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(24, 4), rate);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(32, 8), sessionToken);
        return frame;
    }

    /// <summary>
    /// <c>MoveObjectTo(lpObj, map, x, y, help)</c> —— 复刻 <c>sub_14003F870</c>。
    /// 形参序由厂商脚本 <c>Routes.lua:91</c> 与官方文档 <c>MoveObjectTo(obj, map, x, y, help)</c> 双证。
    ///
    /// <para><b>原版三门（第四十六轮按真语义补全，伪码 <c>.ida-mcp/_moveobj_real.c</c>）：</b>
    /// ① <c>map == 对象当前 map</c> ⇒ **直接发**；② <c>map &gt; 0xF4</c>（表外地图）⇒ **也直接发**
    /// （不经表 —— 原版 <c>if (n0xF4 &lt;= 0xF4)</c> 只圈表内地图）；③ 表内地图 ⇒
    /// MoveList 100 行升序扫首个「<c>行.Gate ≤ 0x3E7 ∧ Gate[行.Gate] 自索引 ≤ 0x3E7 ∧
    /// Gate[行.Gate].Map == map</c>」的行 ⇒ 命中再过 <c>sub_1404AD190</c>（**地图移动引擎**，
    /// 第五十二轮已实装为 <see cref="MapMoveEngine"/>）；扫完无命中或引擎拒绝 ⇒ 不发。</para>
    ///
    /// <para><b>★ 门③ 的两段式（第五十二轮钉住）</b>：原版命中后调
    /// <c>n0xF4_1 = sub_1404AD190(objIdx, 行.Gate)</c>，<b>返回 0 就直接 return、连 11B 帧都不发</b>；
    /// 返回 1 才落到 <c>LABEL_10</c> 发 <c>C1 0B BF 54</c>。★ 因此<b>一次成功传送会出两帧</b>：
    /// 引擎内部发的 12B <c>GCTeleportSend</c>（<c>C3 0C 1C</c>，带真实落点）+ 这里的 11B
    /// <c>MoveObjectTo</c>（带**请求坐标**，非落点 —— 照抄原版 <c>v15 = a3 / v16 = a4</c>）。
    /// 发后原版还会写 <c>会话+4480</c> 的 <c>+36=0xFF00 / +38=0xFF / +40=GetTickCount()</c>
    /// —— 该会话侧结构未建模，**未复刻**（登记）。</para>
    /// </summary>
    internal static bool MoveObjectTo(
        GameObjectResolver resolve,
        DynValue obj,
        double map,
        double x,
        double y,
        bool help)
    {
        if (!resolve(obj, out GameObject? go) || go is null)
        {
            return false;
        }

        int targetMap = ToInt32(map);
        if (!TryGetInt(go, "Map", out int currentMap))
        {
            TeleportGateSkipped++;
            return false;
        }

        // 门①：同图直接发（原版 goto LABEL_10）。
        if (targetMap == currentMap)
        {
            return TrySend(go.Index, SkillSendProtocol.BuildMoveObjectTo(ToInt32(x), ToInt32(y), targetMap, help));
        }

        // 门②（表外地图）：原版不经表直接发（if 只圈 map ≤ 0xF4）。
        if (targetMap > TeleportTables.MapMaxIndex)
        {
            return TrySend(go.Index, SkillSendProtocol.BuildMoveObjectTo(ToInt32(x), ToInt32(y), targetMap, help));
        }

        // 门②（表内地图）：MoveList 升序扫首个「Gate 有效 ∧ Gate[Gate].Map == 目标图」的行。
        int row = TeleportTables.FindRowByTargetMap(targetMap);
        if (row < 0)
        {
            // 原版扫完 100 行无命中 ⇒ return 当前图，不发（同形）。
            TeleportGateSkipped++;
            return false;
        }

        // 门③：命中行 ⇒ 过地图移动引擎 sub_1404AD190(objIdx, 行.Gate)（第五十二轮实装）。
        // ★ 行首 dword 就是 Gate 字段（Move 记录 offset 60）—— 由装载器 sub_1403E2C90 的
        //   `dword_14433BBF8[18*i]` 基址 + `strcpy_s(&Destinationa[4],…,0x20)` 的 72B 布局一手确认。
        TeleportRowMatched++;
        int gate = TeleportTables.TryGetMove(row)?.Gate ?? 0;
        if (MapMoveEngine.MoveGate(go, gate) != MoveGateOutcome.Moved)
        {
            // 引擎拒绝 ⇒ 原版 `return n0xF4_1`（0），连 11B MoveObjectTo 帧都不发。
            // 但引擎内部已按 LABEL_302 回发过 12B GCTeleportSend（客户端据此弹回原位）。
            TeleportGateSkipped++;
            return false;
        }

        return TrySend(go.Index, SkillSendProtocol.BuildMoveObjectTo(ToInt32(x), ToInt32(y), targetMap, help));
    }

    // ==================== 辅助族（第四十一轮）：gObjCalcDistance / CGItemDropRecv ====================

    /// <summary>距离公式的指数 —— 原版全局 <c>X</c> @ <c>0x14083F8D0</c>，实测字节
    /// <c>00 00 00 00 00 00 00 40</c> ⇒ <b><c>2.0</c></b>（double）。</summary>
    internal const double DistanceExponent = 2.0;

    /// <summary>
    /// 欧氏距离 —— 原版 <c>sub_14003F050(x1,y1,x2,y2)</c> 与 <c>sub_1404A8AD0(obj1,obj2)</c> **同一个算式**：
    /// <code>
    /// pow((float)(x1 - x2), X) + pow((float)(y1 - y2), X)  →  (int)sqrt(sum)
    /// </code>
    /// ★ 中间差用 **float**（原版 <c>cvtsi2ss/subss</c> 后 <c>cvtsd2ss</c>），指数是 double 全局。
    /// 原版那个 <c>X &lt; 0.0 ? j_sqrt(X) : sqrt(X)</c> 是 CRT 两个绑定的等价分支（指数 2 时 sum 不可能为负）⇒ 单 <c>Sqrt</c> 即可。
    /// </summary>
    internal static double DistanceFormula(double x1, double y1, double x2, double y2)
    {
        double sum = Math.Pow((float)x1 - (float)x2, DistanceExponent)
                     + Math.Pow((float)y1 - (float)y2, DistanceExponent);
        return Math.Truncate(Math.Sqrt(sum));
    }

    /// <summary>`gObjCalcDistance` 多参不匹配时的返回值（原版走 <c>luaL_error("sol: no matching function…")</c>）。</summary>
    internal const double DistanceNoMatch = -1.0;

    /// <summary>`gObjCalcDistance` 因形参个数不匹配（既非 2 也非 4）而失败的累计次数。</summary>
    internal static int DistanceArityRejected { get; private set; }

    /// <summary>`CGItemDropRecv` 因宿主注入器缺失而未注入的次数。</summary>
    internal static int ItemDropInjectSkipped { get; private set; }

    /// <summary>`CGItemDropRecv` 的宿主注入器（由 <c>GameServerHost</c> 接到**既有 0x23 路**上）。</summary>
    internal delegate bool ItemDropInjector(int objectIndex, int slot, int x, int y, int mode);

    internal static ItemDropInjector? InjectItemDrop { get; set; }

    /// <summary>
    /// <c>gObjCalcDistance(a, b)</c> / <c>gObjCalcDistance(x1, y1, x2, y2)</c> —— **两个重载**，
    /// 原版按 <c>lua_gettop</c> 分流（<c>sub_1401293A0</c>：<c>top == 2 → sub_14003F030</c> ·
    /// <c>top == 4 → sub_14003F050</c> · 其它 ⇒ <c>luaL_error</c>）。
    ///
    /// <para>★ 官方文档两个签名都在（<c>(obj1,obj2)</c> / <c>(x1,y1,x2,y2)</c>），
    /// 厂商脚本用的是 2 参形态：`and gObjCalcDistance(lpObj, lpTarget) &lt; MAX_DISTANCE`。
    /// 2 参时**任一为空 ⇒ <c>-1</c>**（原版 <c>sub_14003F030</c> 的 <c>else return 0xFFFFFFFF</c>）。</para>
    /// </summary>
    internal static double GObjCalcDistance(GameObjectResolver resolve, DynValue first, DynValue second)
    {
        if (!resolve(first, out GameObject? a) || a is null)
        {
            return DistanceNoMatch;
        }

        if (!resolve(second, out GameObject? b) || b is null)
        {
            return DistanceNoMatch;
        }

        if (!TryGetInt(a, "X", out int ax) || !TryGetInt(a, "Y", out int ay)
            || !TryGetInt(b, "X", out int bx) || !TryGetInt(b, "Y", out int by))
        {
            return DistanceNoMatch;
        }

        return DistanceFormula(ax, ay, bx, by);
    }

    /// <summary>
    /// <c>CGItemDropRecv(lpObj, slot, x, y, mode)</c> —— 复刻 <c>sub_14003DA40</c>。
    /// 形参序由**厂商脚本**核定：<c>DeathPenalty.lua:72</c>
    /// <c>CGItemDropRecv(lpObj, number, lpObj.X, lpObj.Y, true)</c>；官方文档同款 <c>(obj, slot, x, y, mode)</c>。
    ///
    /// <para>★ 它**不是发帧**，而是**注入一条 CG 掉落请求**：原版把帧缓冲交给
    /// <c>sub_140396E60(ItemManager, frame, objIdx, mode)</c> —— **正是 CG <c>0x23</c> 的 handler**。
    /// 帧布局逐字节吻合：<c>[3]=X</c> · <c>[4]=Y</c> · <c>[5]=槽</c>（与我方 <c>ItemFamilyProtocol</c> 的
    /// <c>CgOffsetDrop*</c> 一致）⇒ 本实装直接接**既有 0x23 路**。</para>
    ///
    /// <para>门（原版）：<c>obj != null &amp;&amp; x ≤ 0xFF &amp;&amp; y ≤ 0xFF</c>，否则返回 false。
    /// ⚠ 原版那个缓冲的头 3 字节**未初始化**（handler 不读）⇒ 本实装补一个合法头（语义等价，登记为改进）。</para>
    /// </summary>
    internal static bool CgItemDropRecv(
        GameObjectResolver resolve,
        DynValue obj,
        double slot,
        double x,
        double y,
        bool mode)
    {
        if (!resolve(obj, out GameObject? go) || go is null)
        {
            return false;
        }

        int slotIndex = ToInt32(slot);
        int dropX = ToInt32(x);
        int dropY = ToInt32(y);
        if (dropX > 0xFF || dropY > 0xFF)
        {
            return false;
        }

        if (InjectItemDrop is null)
        {
            ItemDropInjectSkipped++;
            return false;
        }

        return InjectItemDrop(go.Index, slotIndex, dropX, dropY, mode ? 1 : 0);
    }

    private static bool TryGetFloat(GameObject go, string name, out float value)
    {
        value = 0;
        if (!go.TryGet(name, out object? raw) || raw is null)
        {
            return false;
        }

        try
        {
            value = Convert.ToSingle(raw);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryGetInt(GameObject go, string name, out int value)
    {
        value = 0;
        if (!go.TryGet(name, out object? raw) || raw is null)
        {
            return false;
        }

        try
        {
            value = Convert.ToInt32(raw);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// ★ <c>CheckEffect(obj, index)</c> —— 复刻 <c>sub_1400398F0</c>.
    /// <c>index &lt;= 0x1F3 &amp;&amp; (slot = map[3*index]) &lt; 0x38 &amp;&amp; effects[slot*40+35] != 1</c>。
    /// </summary>
    internal static bool CheckEffect(GameObjectResolver resolve, DynValue obj, double index)
        => resolve(obj, out GameObject? go) && go is not null && go.CheckEffect(ToInt32(index));

    /// <summary>
    /// ★ <c>CheckEffectByGroup(obj, group)</c> —— 复刻 <c>sub_140039930 → sub_1403536B0</c>。
    /// 通过当前实例的 Group(+10) 与生效标记(+35) 查询，见 <see cref="GameObject.CheckEffectByGroup"/>。
    /// </summary>
    internal static bool CheckEffectByGroup(GameObjectResolver resolve, DynValue obj, double group)
        => resolve(obj, out GameObject? go) && go is not null && go.CheckEffectByGroup(ToInt32(group));

    /// <summary>
    /// ★ <c>GET_ITEM(group, index)</c> = <c>index + group * 512</c>。
    ///
    /// <para>二进制实现（<c>sub_14003A5E0</c>）：<c>return (unsigned int)(a2 + (a1 &lt;&lt; 9));</c>
    /// —— 注意形参顺序：先 <c>group</c>、后 <c>index</c>。</para>
    ///
    /// <para>★ 用 <c>&lt;&lt; 9</c> 而不是 <c>* 512</c> 是照抄原版形态（无符号 32 位回绕语义一致）。</para>
    /// </summary>
    internal static double GetItem(double group, double index)
    {
        int g = ToInt32(group);
        int i = ToInt32(index);
        return unchecked((uint)(i + (g << 9)));
    }

    /// <summary>
    /// ★ <c>SET_NUMBERHW(val)</c> = 高 16 位 = <c>(val &gt;&gt; 16) &amp; 0xFFFF</c>。
    /// 依据：绑定的是具名函数 <c>HIWORD_w</c> + 官方文档「Returns High Word」。
    /// </summary>
    internal static double SetNumberHw(double val)
    {
        int v = ToInt32(val);
        return unchecked((uint)v >> 16) & 0xFFFF;
    }

    /// <summary>
    /// ★★ <c>SET_NUMBERLW(val)</c> = 低 16 位 = <c>val &amp; 0xFFFF</c>。
    /// 依据：实现体形参就是 <c>unsigned __int16</c>（<c>sub_140039650</c>）⇒ 调用处被 ABI 截断。
    /// </summary>
    internal static double SetNumberLw(double val)
    {
        int v = ToInt32(val);
        return unchecked((ushort)v);
    }

    /// <summary>
    /// <c>GetTickCount()</c> —— 系统启动后毫秒数。
    ///
    /// <para>★ 原版返回 <c>DWORD</c>（32 位，约 49.7 天回绕）。本实现同样取低 32 位，
    /// 保持「回绕」这一可观测行为一致（脚本若做差值比较，32 位差值在回绕点仍正确）。</para>
    /// </summary>
    internal static double GetTickCount() => unchecked((uint)Environment.TickCount);

    /// <summary>
    /// <c>OBJECT_RANGE(index)</c> —— 索引是否有效（<b>全对象域</b>）。
    ///
    /// <para>★★ <b>上界已单独取证</b>（第三十一轮）：<c>sub_1400395A0(int i) { return i &gt;= 0 &amp;&amp; i &lt; 26000; }</c>
    /// —— 字面量就写在函数体里。此前的注释写「是否用同一常量未单独取证」，该疑问本轮关闭：
    /// 26000 即 <see cref="MaxObject"/> = <see cref="GameObjectProperties.SlotMaxIndex"/> + 1。</para>
    /// </summary>
    internal static bool ObjectRange(double index)
    {
        int i = ToInt32(index);
        return i >= 0 && i < MaxObject;
    }

    /// <summary>
    /// <c>OBJECT_MONSTER_RANGE(index)</c> —— <c>sub_1400395C0</c>：<c>0 ≤ i &lt; 20000</c>。
    /// </summary>
    internal static bool ObjectMonsterRange(double index)
    {
        int i = ToInt32(index);
        return i >= ObjectStartMonster && i < MaxObjectMonster;
    }

    /// <summary>
    /// <c>OBJECT_SUMMON_RANGE(index)</c> —— <c>sub_1400395E0</c>：<c>20000 ≤ i &lt; 23000</c>。
    /// ★ 注意本区间的两个端点都是**另外两个区的界**，不是本区自己的常量：
    /// 起点 = <see cref="MaxObjectMonster"/>，终点 = <see cref="ObjectStartUser"/>
    /// （原版没有 `OBJECT_START_SUMMON` 这个名字）。
    /// </summary>
    internal static bool ObjectSummonRange(double index)
    {
        int i = ToInt32(index);
        return i >= MaxObjectMonster && i < ObjectStartUser;
    }

    /// <summary>
    /// <c>OBJECT_USER_RANGE(index)</c> —— <c>sub_140039600</c>：<c>23000 ≤ i &lt; 26000</c>。
    /// </summary>
    internal static bool ObjectUserRange(double index)
    {
        int i = ToInt32(index);
        return i >= ObjectStartUser && i < MaxObject;
    }

    /// <summary>
    /// <c>GetLargeRand(val)</c> —— <c>[0, val)</c> 内的随机数（官方：exclusive）。
    /// </summary>
    internal static double GetLargeRand(double val)
    {
        int max = ToInt32(val);
        return max <= 0 ? 0 : RngShim.Next(max);
    }

    /// <summary>
    /// Lua 数值 → <c>int</c>（复刻原版 trampoline 的取数方式：
    /// 是整数就直接取，否则 <c>llround</c> 取整 —— 见 <c>sub_1401459C0</c>）。
    /// </summary>
    private static int ToInt32(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0;
        }

        // llround 是「四舍五入、远离零」；Math.Round 默认 ToEven，故显式指定
        double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded is >= int.MinValue and <= int.MaxValue ? (int)rounded : 0;
    }
}
