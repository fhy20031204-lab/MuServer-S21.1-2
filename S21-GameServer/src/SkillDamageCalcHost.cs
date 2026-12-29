using MoonSharp.Interpreter;

namespace MuServer.GameServer;

/// <summary>
/// 厂商技能公式脚本 <c>LuaCalc/Skill/SkillDamageCalc.lua</c> 的宿主面：模块名、入口名、唯一调用口。
///
/// <para><b>为什么需要它</b>：脚本本身没有一个 C# 调用者（<c>grep SkillDamageCalc src</c> 只命中注释），
/// 而二进制里 <c>SkillDamageProc</c> · <c>DamageVisualSplit</c> · <c>SkillCombo</c> ·
/// <c>GetSkillDamageTypeBYClass</c> 四个名字<b>成组存在</b>（= 宿主按名查的 Lua 全局）
/// ⇒ 原版是宿主侧加载并直调的，与 <c>CharacterCalc</c> 同型。</para>
///
/// <para><b>当前消费者</b>：自检（真脚本 + 真对象夹具）。生产战斗路径尚未消费 ——
/// 0x19 的 <c>ValidateSkillUse</c> 门链经 <see cref="CombatPipeline.HitJudge"/> 依赖
/// <see cref="CombatPipeline.SkillRadio"/>，该注入点生产恒 null ⇒ 门链恒拒 ⇒ 尾段不可达；
/// <c>InitDamage</c> 的基础伤害口径亦未取证。两者闭合前，本类只提供可调用性，不改战斗结果。</para>
/// </summary>
internal static class SkillDamageCalcHost
{
    /// <summary>宿主侧加载名（<c>LuaCalc/Skill/SkillDamageCalc.lua</c>）。</summary>
    public const string ModuleName = "LuaCalc.Skill.SkillDamageCalc";

    /// <summary>脚本导出入口（<c>SkillDamageCalc.lua:185</c>）。</summary>
    public const string EntryPoint = "SkillDamageProc";

    /// <summary>
    /// ★ <b>支持型/特殊技能的分派表</b> —— 一手：<c>sub_140465C00</c>（1997 行，技能执行分派器）里
    /// <c>v19 = n495 - 5</c> / <c>v19 = n495 - 217</c> 两段 <c>switch</c>，其中签名参数是
    /// <c>CSkill* a4</c>、<c>n495 = *(u16*)(a4 + 10)</c>（manifest L113/L118）。因此分派键是<b>技能索引</b>。
    /// 它不是 Skill.xml 2584B 记录的 +10：原生加载器只写 +0 与 +260..+404，+4..+259 未写。逐条：
    /// <code>
    /// skill  16  → sub_140469CC0 → Lua "SkillManaShield"      (sub_140465C00 L1412-1413)
    /// skill  27  → sub_14046A510 → Lua "SkillGreaterDefense"  (L1428-1429)
    /// skill  28  → sub_14046AA40 → Lua "SkillGreaterDamage"   (L1430-1431)
    /// skill  48  → inline → Lua "SkillGreaterLife"             (L1665-1676, strcpy "SkillGreaterLife")
    /// skill 217  → sub_14046DDA0 → Lua "SkillDamageReflect"   (L305-309 + sub_14046DDA0 L87)
    /// </code>
    /// <para>⇒ 这五条就是「脚本名 ↔ 技能索引」的桥。**未映射的**（26→sub_140469FC0、29..34→sub_14046B010、
    /// 43→sub_14046B5B0、44/45/46/57/73/74→sub_14046C820、218/219→…）这些没有 Lua 名，属 C 侧逻辑，未拆。</para>
    /// <para>⚠ 本表只<b>记录分派事实</b>：本仓应用侧仍无 effect 引擎，所以它现在只被自检用来断言
    /// 「映射到的五个名字都在脚本里且可调用」—— 不冒充玩法已接。Heal(26) 走原生 C 函数，未映射。</para>
    /// </summary>
    public static readonly IReadOnlyDictionary<int, string> SupportEffectDispatch =
        new Dictionary<int, string>
        {
            [16] = "SkillManaShield",
            [27] = "SkillGreaterDefense",
            [28] = "SkillGreaterDamage",
            [48] = "SkillGreaterLife",
            [217] = "SkillDamageReflect",
        };

    /// <summary>
    /// 支持型（增益/治疗/反射）公式入口 —— 厂商脚本里都是<b>纯函数</b>，返回 1~3 个数：
    /// <c>SkillManaShield → (value1, value2, count)</c>、<c>SkillHeal → value</c>、
    /// <c>SkillGreaterDefense/Damage/Life → (value, count)</c>、<c>SkillDamageReflect → (value, count)</c>。
    /// <para>★ 这六个名字在 <c>Data/Scripts/LuaCalc/Skill/SkillDamageCalc.lua</c> 里都是顶层函数
    /// （ManaShield 在 :318、Heal :358、GreaterDefense :390、DamageReflect :590），本仓此前只探了伤害入口
    /// <see cref="EntryPoint"/> 是否存在 ⇒ 支持型这一族连「可不可调用」都没查过。本轮起启动期一并探
    /// （只探<b>存在性</b>与<b>可调用性</b>，不替它们决定怎么用 —— 应用侧要的是 effect 引擎，仍缺）。</para>
    /// </summary>
    public static readonly string[] SupportEntries =
    [
        "SkillManaShield", "SkillHeal", "SkillGreaterDefense",
        "SkillGreaterDamage", "SkillGreaterLife", "SkillDamageReflect",
    ];

    /// <summary>支持型入口里**存在**几个（<c>Function</c>/<c>ClrFunction</c> 都算）。</summary>
    internal static int CountPresentSupport(LuaInterpreter interpreter)
    {
        int present = 0;
        foreach (string name in SupportEntries)
        {
            DataType type = interpreter.Underlying.Globals.Get(name).Type;
            if (type is DataType.Function or DataType.ClrFunction)
            {
                present++;
            }
        }

        return present;
    }

    /// <summary>
    /// 调一个<b>支持型</b>公式并取出它的全部数值返回（0..3 个）。
    /// <para>与 <see cref="TryCompute"/> 同一条纪律：入口缺失 / 抛异常 / 记错误 / 返回值里混进非数字
    /// ⇒ <c>false</c>；脚本裸 <c>return</c>（Void）是**成功**，给出空数组。</para>
    /// <para>★ 本方法<b>只计算、不应用</b> —— 支持型要落地得先进 effect 引擎（`obj+1968`/`obj+1960` 两张表）。</para>
    /// </summary>
    internal static bool TryComputeSupport(
        LuaInterpreter interpreter,
        string name,
        int casterIndex,
        int targetIndex,
        int skill,
        int group,
        out double[] values)
    {
        values = [];
        int errorsBefore = interpreter.Errors.Count;
        DynValue result;
        try
        {
            result = interpreter.CallGlobal(name, casterIndex, targetIndex, skill, group);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }

        if (interpreter.Errors.Count != errorsBefore)
        {
            return false;
        }

        if (result.Type == DataType.Void)
        {
            return true;
        }

        if (result.Type == DataType.Number)
        {
            values = [result.Number];
            return true;
        }

        IList<DynValue>? tuple = result.Type == DataType.Tuple ? result.Tuple : null;
        if (tuple is null || tuple.Count == 0)
        {
            return false;
        }

        var numbers = new double[tuple.Count];
        for (int i = 0; i < tuple.Count; i++)
        {
            if (tuple[i].Type != DataType.Number)
            {
                return false;
            }

            numbers[i] = tuple[i].Number;
        }

        values = numbers;
        return true;
    }

    /// <summary>
    /// 以「不可解析的用户号」为参真调一次支持型公式：脚本在 <c>GetUser</c> 返 nil 时自己走早退
    /// （例如 <c>SkillManaShield</c> 的 <c>return 0, 0, 0</c>）⇒ 不报错且返回全数字，就说明**这个入口真能调**。
    /// <para>fail-closed：入口不存在 / 抛异常 / 记错误 / 返回值里有非数字 ⇒ <c>false</c>。</para>
    /// </summary>
    internal static bool TryProbeSupport(LuaInterpreter interpreter, string name, out int numericReturns)
    {
        if (!TryComputeSupport(interpreter, name, 0, 0, 0, 0, out double[] values))
        {
            numericReturns = 0;
            return false;
        }

        numericReturns = values.Length;
        return true;
    }

    /// <summary>
    /// 调 <c>SkillDamageProc(aIndex, bIndex, skill, count, combo, InitDamage)</c> 取技能伤害。
    ///
    /// <para><b>fail-closed</b>：三类情形一律返回 <c>false</c> ——
    /// ① 脚本未加载 / 入口全局不存在（<see cref="LuaInterpreter.CallGlobal"/> 记错误并返 <c>nil</c>）；
    /// ② 调用抛异常或超时（<see cref="LuaTimeoutGuard"/> 的异常原样上抛，这里隔离）；
    /// ③ 返回值不是有限数字（NaN/Inf）。调用方<b>不得</b>把失败当 0 伤害用。</para>
    ///
    /// <para><b>不是失败的情形</b>：<c>GetUser(aIndex)</c> 不可解析时，脚本自身
    /// （<c>SkillDamageCalc.lua:189-191</c>）就返回 <c>InitDamage</c> —— 那是脚本合同，
    /// 这里如实以 <c>true</c> 透传，不擅自改判。</para>
    ///
    /// <para><b>不转整型</b>：脚本返回的是原样 double（如 <c>(InitDamage*rate)/100</c> 可能带小数）。
    /// 原版把 Lua number 落到伤害整型的口径未取证 ⇒ 此处不替消费者决定截断还是取整。</para>
    /// </summary>
    internal static bool TryCompute(
        LuaInterpreter interpreter,
        int casterIndex,
        int targetIndex,
        int skill,
        int count,
        int combo,
        double initDamage,
        out double damage)
    {
        damage = 0;
        int errorsBefore = interpreter.Errors.Count;
        DynValue result;
        try
        {
            result = interpreter.CallGlobal(
                EntryPoint, casterIndex, targetIndex, skill, count, combo, initDamage);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }

        if (interpreter.Errors.Count != errorsBefore || result.Type != DataType.Number)
        {
            return false;
        }

        double value = result.Number;
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return false;
        }

        damage = value;
        return true;
    }
}
