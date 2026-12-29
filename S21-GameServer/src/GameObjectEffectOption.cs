using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b><c>EFFECT_OPTION</c> 子对象</b> —— <c>OBJECTSTRUCT.EffectOption</c>（偏移 **2436**）的下挂成员。
///
/// <para><b>为什么单独建这个类</b>：它是 691 条绑定里唯一的 <c>Kind.SubObject</c>，
/// 由**独立绑定类** <c>EFFECT_OPTION</c> 注册（证据：<c>recovered_strings.txt:86620</c>
/// 有 <c>sol::detail::ctti_get_type_name&lt;struct EFFECT_OPTION&gt;</c>）。
/// 脚本写法是 <c>lpObj.EffectOption.AddHPRecoveryRate</c>，所以代理必须能再下钻一层。</para>
///
/// <para><b>成员范围</b>：全库脚本实际用到的只有 **8 个**（<c>grep EffectOption\.</c>）：
/// <c>AddHPRecovery</c> / <c>AddMPRecovery</c> / <c>AddBPRecovery</c> / <c>AddSDRecovery</c>
/// 及其 <c>*Rate</c> 四兄弟。本类只接这 8 个 —— 其余成员（<c>AddDamageBase</c>、
/// <c>MulMaxHP</c>、<c>AbsorbHP</c> …）脚本不用，未建模即返回 nil 并记账。</para>
///
/// <para><b>★ 偏移（二进制定案）</b>：来自 <c>sub_14002E120</c>（Lua API 注册总函数）里的
/// 形态 —— 偏移先赋给局部变量，再连同名字传给注册器：</para>
/// <code>
/// n160_1 = 160; sub_1400662B0(v101, "AddHPRecovery",     &amp;n160_1);
/// n164_1 = 164; sub_1400662B0(v101, "AddMPRecovery",     &amp;n164_1);
/// n168_1 = 168; sub_1400662B0(v101, "AddBPRecovery",     &amp;n168_1);
/// n172_1 = 172; sub_1400662B0(v101, "AddSDRecovery",     &amp;n172_1);
/// n176_1 = 176; sub_140066090(v101, "AddHPRecoveryRate", &amp;n176_1);
/// n180_1 = 180; sub_140066090(v101, "AddMPRecoveryRate", &amp;n180_1);
/// n184_1 = 184; sub_140066090(v101, "AddBPRecoveryRate", &amp;n184_1);
/// n188_1 = 188; sub_140066090(v101, "AddSDRecoveryRate", &amp;n188_1);
/// </code>
/// 8 个偏移**连续、步长 4**，且两个注册器不同 ⇒ 两组成员类型不同（见下）。
///
/// <para><b>⚠ 类型的取信等级（诚实登记）</b>：两个注册器
/// （<c>sub_1400662B0</c> 与 <c>sub_140066090</c>）的**函数体里读不出 C 类型**
/// （只看到各自再调 <c>sub_14009D960</c> / <c>sub_14009CEC0</c>，最终类型藏在上层）。
/// 故类型由**脚本语义**定：<c>rate = rate + ... + AddHPRecoveryRate</c> 中 <c>rate</c>
/// 是浮点（3.0/5.0）⇒ <c>*Rate</c> 为浮点；<c>recoveryLife + ... + AddHPRecovery</c>
/// 为平值累加 ⇒ <c>Add*Recovery</c> 为整型。
/// **本实现统一按托管 <c>double</c> 镜像**（不走原始字节），故 Lua 侧两种语义都正确；
/// 将来若拿到 C 类型应回来标注。</para>
/// </summary>
internal sealed class GameObjectEffectOption
{
    /// <summary>父对象里的偏移（<c>OBJECTSTRUCT.EffectOption</c>）。</summary>
    public const int ParentOffset = 2436;

    // ⚠ 下标必须**显式传入**：若让 Member 自己回头查 All 求下标，
    //   会在 All 的静态初始化期间读到尚未赋值的 All（null）⇒ 循环依赖。
    private static readonly Member[] Members =
    [
        new(0, "AddHPRecovery", 160, false),
        new(1, "AddMPRecovery", 164, false),
        new(2, "AddBPRecovery", 168, false),
        new(3, "AddSDRecovery", 172, false),
        new(4, "AddHPRecoveryRate", 176, true),
        new(5, "AddMPRecoveryRate", 180, true),
        new(6, "AddBPRecoveryRate", 184, true),
        new(7, "AddSDRecoveryRate", 188, true),
    ];

    /// <summary>静态成员表：名字 → (偏移, 是否“比率”=浮点)。脚本用到的 8 个。</summary>
    public static IReadOnlyList<Member> All => Members;

    private static readonly Dictionary<string, Member> ByName =
        All.ToDictionary(m => m.Name, StringComparer.Ordinal);

    private readonly double[] _values = new double[All.Count];

    /// <summary>名字查成员；不存在返回 <c>false</c>。</summary>
    public static bool TryFind(string name, out Member? member) => ByName.TryGetValue(name, out member);

    /// <summary>是否为已建模成员（用于「未建模 ⇒ 记账」而非静默返 nil）。</summary>
    public static bool IsKnown(string name) => ByName.ContainsKey(name);

    /// <summary>按名字读。</summary>
    public bool TryGet(string name, out double value)
    {
        if (!ByName.TryGetValue(name, out Member? member))
        {
            value = 0;
            return false;
        }

        value = _values[member.Index];
        return true;
    }

    /// <summary>按名字写。</summary>
    public bool TrySet(string name, double value)
    {
        if (!ByName.TryGetValue(name, out Member? member))
        {
            return false;
        }

        _values[member.Index] = value;
        return true;
    }

    /// <summary>EFFECT_OPTION 的一个成员。</summary>
    /// <param name="index">在本类数组里的下标。</param>
    /// <param name="name">成员名。</param>
    /// <param name="offset">相对 <c>EFFECT_OPTION</c> 起始的字节偏移（二进制实锤）。</param>
    /// <param name="isRate"><c>true</c> = 比率（浮点语义）；<c>false</c> = 平值（整型语义）。</param>
    public sealed record Member(int Index, string Name, int Offset, bool IsRate);
}
