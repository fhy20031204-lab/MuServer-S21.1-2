namespace MuServer.GameServer;

/// <summary>
/// 一次成功算出的支持型技能数值（原版效果记录 <c>obj+1960</c> 里那一行的**已知三项**）。
///
/// <para><b>字段口径</b>：<c>Value1</c> / <c>Value2</c> / <c>Count</c> 就是 Lua 公式返回的三个数
/// （ManaShield：<c>rate / masteredValue / duration</c>；GreaterDefense/Damage/Life/Reflect 只返两个，
/// 此时 <see cref="Count"/> 保持 0）。★ <c>Count</c> 的<b>单位未取证</b>（脚本里叫 duration、基值 60），
/// 本类<b>不</b>把它换算成毫秒、也<b>不</b>据此得到期时刻 —— 换算规则是下一步要证的东西。</para>
///
/// <para><b>边界</b>：本类是「算出来的记录」+「落进对象 effect 表的那一步」。
/// ★ 2026-10-30 第五刀：自施法（target == caster）已按 <c>sub_140469CC0</c> 的实参序
/// 真写进 <see cref="GameObject"/> 的 <c>obj+1960/1968</c>（<c>count = Lua 第 3 返回值</c>、
/// <c>v1 = 第 1 个</c>、<c>v2 = 第 2 个</c>，逐字来自 <c>sub_1404854C0</c> 的三次
/// <c>sub_1400F7E60(…, index 0/1/2)</c> 倒序写入）；<b>非自施法</b>仍被
/// <c>+704</c> 公会信息指针 / <c>+732</c> 归属对象 / 决斗链挡住 ⇒ 不应用。
/// 伤害侧（ManaShield 分伤到魔力）、属性侧（Greater* 改攻防）与帧侧（781 行 per-class）都还没接。</para>
/// </summary>
internal sealed class SupportSkillBuff
{
    public required int SkillIndex { get; init; }

    public required string LuaName { get; init; }

    public required double Value1 { get; init; }

    public required double Value2 { get; init; }

    public required double Count { get; init; }

    /// <summary>落记录时的 <see cref="Environment.TickCount64"/>（只用于观测，不参与判定）。</summary>
    public required long AppliedAtMs { get; init; }
}

/// <summary>支持型技能的观测计数（与技能族同一口径：每个出口恰好一次）。</summary>
internal static class SupportSkillBuffs
{
    /// <summary>0x19 过门后识别为支持型（技能索引在分派表里）的次数。</summary>
    public static int Recognized { get; internal set; }

    /// <summary>数值真算出来并落在会话上的次数。</summary>
    public static int Applied { get; internal set; }

    /// <summary>被识别为支持型但公式算不出来（脚本缺失/报错/返回值非数字）的次数 —— fail-closed，不落到伤害支。</summary>
    public static int ComputeFailed { get; internal set; }

    /// <summary>★ 2026-10-30 第五刀：effect 真的写进 <see cref="GameObject"/>（<c>obj+1960/1968</c>）的次数。</summary>
    public static int EffectApplied { get; internal set; }

    /// <summary>目标不是自己 ⇒ 应用门（<c>sub_140469CC0</c> 的公会/决斗/同队链）未建模 ⇒ 不应用。</summary>
    public static int EffectApplySkippedNonSelf { get; internal set; }

    /// <summary>技能记录缺 <c>+288</c>（Effect Index）或越界 ⇒ 不应用。</summary>
    public static int EffectApplySkippedNoIndex { get; internal set; }

    /// <summary>有 Index 但 <see cref="GameObject.TryAddEffect"/> 失败（表项不符/槽满/限时未建模）。</summary>
    public static int EffectApplyFailed { get; internal set; }

    public static void ResetCounters()
    {
        Recognized = 0;
        Applied = 0;
        ComputeFailed = 0;
        EffectApplied = 0;
        EffectApplySkippedNonSelf = 0;
        EffectApplySkippedNoIndex = 0;
        EffectApplyFailed = 0;
    }
}
