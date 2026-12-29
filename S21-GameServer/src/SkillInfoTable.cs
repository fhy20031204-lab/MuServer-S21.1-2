using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 逐职业倍率族 —— 与原版 <c>sub_1404B5130</c> 的 <b>class 序号</b>一一对应（0..15），
/// 是 <see cref="SkillInfoTable.RateFor"/> 的族选择器。
/// <para>★ 成员顺序/取值 = 伪码 <c>case 0..15</c> 原文抄录：
/// <c>DW / DK / FE / MG / DL / SU / RF / GL / RW / SL / GC / KM / LM / IK / AL / CS</c>
/// （<c>case 14 = aAl "AL"</c>、<c>case 15 = aCs_2 "CS"</c> —— 这两个 case 在
/// <c>ManaShieldRate</c> 那组伪码的 <c>for ( i = 0; i &lt; 0x10; ++i )</c> 里也会被拼进键名，
/// 而部署件里<b>没有</b> <c>*AL</c> / <c>*CS</c> 两组 ⇒ 这两列按原版缺键语义读第三参 <b>0</b>）。</para>
/// </summary>
internal enum SkillRateFamily
{
    ManaShieldRate = 0,
    GreaterDefenseRate = 1,
    GreaterDamageRate = 2,
    GreaterLifeRate = 3,
    ReflectDamageRate = 4,
}

/// <summary>
/// <c>GameServerInfo - Skill.dat</c>（251 键 / 装载器 187 个站点 / 展开 263 槽）的类型化模型。
///
/// <para><b>一手来源</b>：装载器 <c>sub_140454CB0</c>（<c>ida_pseudo/GameServer_pseudo/shard_017.json</c>
/// 键 <c>0x140454cb0</c>，58,999 字符）；调用点 <c>sub_14043F1B0</c>（<c>shard_016.json</c> 键
/// <c>0x14043f1b0</c>）——
/// <c>sub_140454CB0(a1, "GameServerInfo", ".\\Data\\GameServerInfo - Skill.dat")</c>
/// 位于 <c>strcpy_s(Destination_6, …, Source_0); strcat_s(…, a1 + 55308)</c> 那两段<b>之前</b>，
/// 与 <c>Skill.xml</c> 侧装载同批。</para>
///
/// <para><b>部署件</b>：<c>Data\GameServerInfo - Skill.dat</c>，15,023 B，
/// sha256 <c>af62ec2034cd8c4b245899824340a4ca31e081a0f139edb3e55fa889c3c4ac4</c> ——
/// 与 <c>S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\GameServer\DATA\</c> 及
/// <c>S21\奇迹 S21-1-2\…\MUS2026\SERVER\GameServer\DATA\</c> 两份逐字节全等。
/// 实测 <b>251</b> 个 <c>Key = Value</c>、1 个节 <c>[GameServerInfo]</c>、490 个 CRLF、
/// 值域 <c>[0, 65000]</c>、无重复键、无 <c>0x</c>/八进制写法。</para>
///
/// <para><b>2026-10-29 消费更新</b>：SwordFuryConstA/B 已进入 HitJudge / CheckSkillRadio；
/// 0x1444C54F0 + 4*18335/18336 = dword_1444D736C/7370。其它族不能据此宣称闭合。
/// 以下是早期仅按槽号检索的历史结果（★ 2026-10-29 第六刀注：该口径已被
/// <c>tools/gs_numeric_consumer_evidence.py</c> 的**具名全局**解析取代 —— 同一份证据表里
/// <c>skillfamily</c> 有 <b>74</b> 条引用（<c>docs/evidence/numeric-consumers-2026-10-29/config_global_references.tsv</c>），
/// ⇒ 下面「未定位到」是**搜法**的问题而非原版不消费，别按字面引用；同族订正见 <c>ChaosMixInfoTable</c> 的类注释。
/// 口径 = 搜 18092..18361 的槽号字面量、
/// 字节偏移 72368..73444、以及配置结构体基址 <c>off_1444C54F0</c> 的 <c>+N</c>/<c>(DWORD*)+N</c> 形态）：</para>
/// <list type="bullet">
/// <item><b>未定位到直接读取这批槽号的函数</b>。全仓只有 <c>sub_140454CB0</c>（装载器本身）
///   命中，另有 <c>sub_140453A80</c> 命中 18350..18356 —— 那 6 个槽属于
///   <c>GameServerInfo - Custom.dat</c>（<c>AnnounceChaosMix</c> 等），与 Skill.dat 的 18357..18361 相邻但不同件。</item>
/// <item>间接线索：技能公式族在 S21 是 <b>Lua 脚本侧</b>（<c>Data\Scripts\LuaCalc\Skill\SkillDamageCalc.lua</c>
///   的 <c>SkillManaShield</c> / <c>SkillGreaterDefense</c> / <c>SkillGreaterDamage</c> / <c>SkillGreaterLife</c> /
///   <c>SkillDamageReflect</c> 等），脚本里这些常数是**函内字面量**（<c>VALUE_BASE = 10</c> 等），
///   本仓尚无 <c>GetServerInfo(key)</c> 一类的 Lua 取键 API ⇒ 常数与脚本之间那一跳同样待接。
///   其入口伪码可对上：<c>SkillManaShield</c> → <c>sub_140469CC0</c>、<c>SkillGreaterDefense</c> → <c>sub_14046A510</c>、
///   <c>SkillGreaterDamage</c> → <c>sub_14046AA40</c>、<c>SkillGreaterLife</c> → <c>sub_140465C00</c>、
///   <c>SkillDamageReflect</c> → <c>sub_14046DDA0</c>。</item>
/// </list>
///
/// <para><b><c>GetPrivateProfileIntA</c> 语义（本类逐条复刻，判据见 <see cref="ParseProfileInt"/>）</b>：
/// 原版是 Win32 API，<c>int.TryParse</c> 与它<b>不等价</b>（实测六个反例：<c>0x1f</c>、<c>010</c>、
/// <c>12abc</c>、<c>9999999999</c>、<c>+7</c>、空值）⇒ 本类<b>自己实现</b>等价解析。</para>
/// </summary>
internal sealed class SkillInfoTable
{
    /// <summary>装载器第一个槽号（<c>a1[18092]</c> = <c>ManaShieldConstA</c>）。</summary>
    public const int FirstSlot = 18092;

    /// <summary>装载器最后一个槽号（<c>a1[18361]</c> = <c>DisableSkillVerification</c>，经 <c>result</c> 回写）。</summary>
    public const int LastSlot = 18361;

    /// <summary>站点总数（<b>263</b> = 182 个字面 <c>a1[N]</c> + 1 个 <c>result</c> 回写槽 + 5 组 × 16 逐职业展开）。
    /// 原文的 <b>187</b> 个「站点表达式」= 182 字面 + 5 个 <c>a1[i + BASE]</c> 循环体。</summary>
    public const int SiteCount = 263;

    /// <summary>逐职业循环数（伪码里 5 个 <c>for ( x = 0; x &lt; 0x10; ++x )</c>）。</summary>
    public const int PerClassFamilyCount = 5;

    /// <summary>逐职业循环的 class 槽宽（每族 16 槽）。</summary>
    public const int ClassCount = 16;

    /// <summary>原版逐职业表 <c>sub_1404B5130</c> 的 case 表，索引 = class 序号。</summary>
    public static readonly string[] ClassSuffixes =
    [
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL", "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS",
    ];

    /// <summary>
    /// <b>槽号 → 键名 → 原版第三参</b> 全表（263 条，按槽号升序）。
    /// <para>★ 这是「原版内存布局」的<b>唯一承载</b>：顺序即 <c>a1</c> 的 dword 顺序，不是字典序。</para>
    /// <para>★ 槽 <c>18350..18356</c> 是<b>空洞</b>（7 个）—— 它们是
    /// <c>GameServerInfo - Custom.dat</c> 装载器 <c>sub_140453A80</c> 写的槽，不属本件。</para>
    /// </summary>
    private static readonly Site[] Sites =
    [
        new(18092, "ManaShieldConstA", 0),
        new(18093, "ManaShieldConstB", 0),
        new(18094, "ManaShieldConstC", 0),
        new(18095, "ManaShieldRateDW", 0),
        new(18096, "ManaShieldRateDK", 0),
        new(18097, "ManaShieldRateFE", 0),
        new(18098, "ManaShieldRateMG", 0),
        new(18099, "ManaShieldRateDL", 0),
        new(18100, "ManaShieldRateSU", 0),
        new(18101, "ManaShieldRateRF", 0),
        new(18102, "ManaShieldRateGL", 0),
        new(18103, "ManaShieldRateRW", 0),
        new(18104, "ManaShieldRateSL", 0),
        new(18105, "ManaShieldRateGC", 0),
        new(18106, "ManaShieldRateKM", 0),
        new(18107, "ManaShieldRateLM", 0),
        new(18108, "ManaShieldRateIK", 0),
        new(18109, "ManaShieldRateAL", 0),
        new(18110, "ManaShieldRateCS", 0),
        new(18111, "ManaShieldTimeConstA", 0),
        new(18112, "ManaShieldTimeConstB", 0),
        new(18113, "ManaShieldMaxRate", 0),
        new(18114, "DefenseConstA", 0),
        new(18115, "DefenseTimeConstA", 0),
        new(18116, "HealConstA", 0),
        new(18117, "HealConstB", 0),
        new(18118, "GreaterDefenseConstA", 0),
        new(18119, "GreaterDefenseConstB", 0),
        new(18120, "GreaterDefenseRateDW", 0),
        new(18121, "GreaterDefenseRateDK", 0),
        new(18122, "GreaterDefenseRateFE", 0),
        new(18123, "GreaterDefenseRateMG", 0),
        new(18124, "GreaterDefenseRateDL", 0),
        new(18125, "GreaterDefenseRateSU", 0),
        new(18126, "GreaterDefenseRateRF", 0),
        new(18127, "GreaterDefenseRateGL", 0),
        new(18128, "GreaterDefenseRateRW", 0),
        new(18129, "GreaterDefenseRateSL", 0),
        new(18130, "GreaterDefenseRateGC", 0),
        new(18131, "GreaterDefenseRateKM", 0),
        new(18132, "GreaterDefenseRateLM", 0),
        new(18133, "GreaterDefenseRateIK", 0),
        new(18134, "GreaterDefenseRateAL", 0),
        new(18135, "GreaterDefenseRateCS", 0),
        new(18136, "GreaterDefenseTimeConstA", 0),
        new(18137, "GreaterDamageConstA", 0),
        new(18138, "GreaterDamageConstB", 0),
        new(18139, "GreaterDamageRateDW", 0),
        new(18140, "GreaterDamageRateDK", 0),
        new(18141, "GreaterDamageRateFE", 0),
        new(18142, "GreaterDamageRateMG", 0),
        new(18143, "GreaterDamageRateDL", 0),
        new(18144, "GreaterDamageRateSU", 0),
        new(18145, "GreaterDamageRateRF", 0),
        new(18146, "GreaterDamageRateGL", 0),
        new(18147, "GreaterDamageRateRW", 0),
        new(18148, "GreaterDamageRateSL", 0),
        new(18149, "GreaterDamageRateGC", 0),
        new(18150, "GreaterDamageRateKM", 0),
        new(18151, "GreaterDamageRateLM", 0),
        new(18152, "GreaterDamageRateIK", 0),
        new(18153, "GreaterDamageRateAL", 0),
        new(18154, "GreaterDamageRateCS", 0),
        new(18155, "GreaterDamageTimeConstA", 0),
        new(18156, "SummonMonster1", 0),
        new(18157, "SummonMonster2", 0),
        new(18158, "SummonMonster3", 0),
        new(18159, "SummonMonster4", 0),
        new(18160, "SummonMonster5", 0),
        new(18161, "SummonMonster6", 0),
        new(18162, "SummonMonster7", 0),
        new(18163, "SummonMonster8", 0),
        new(18164, "GreaterLifeConstA", 0),
        new(18165, "GreaterLifeConstB", 0),
        new(18166, "GreaterLifeConstC", 0),
        new(18167, "GreaterLifeRateDW", 0),
        new(18168, "GreaterLifeRateDK", 0),
        new(18169, "GreaterLifeRateFE", 0),
        new(18170, "GreaterLifeRateMG", 0),
        new(18171, "GreaterLifeRateDL", 0),
        new(18172, "GreaterLifeRateSU", 0),
        new(18173, "GreaterLifeRateRF", 0),
        new(18174, "GreaterLifeRateGL", 0),
        new(18175, "GreaterLifeRateRW", 0),
        new(18176, "GreaterLifeRateSL", 0),
        new(18177, "GreaterLifeRateGC", 0),
        new(18178, "GreaterLifeRateKM", 0),
        new(18179, "GreaterLifeRateLM", 0),
        new(18180, "GreaterLifeRateIK", 0),
        new(18181, "GreaterLifeRateAL", 0),
        new(18182, "GreaterLifeRateCS", 0),
        new(18183, "GreaterLifeTimeConstA", 0),
        new(18184, "GreaterLifeTimeConstB", 0),
        new(18185, "GreaterLifeMaxRate", 0),
        new(18186, "FireSlashConstA", 0),
        new(18187, "FireSlashConstB", 0),
        new(18188, "FireSlashTimeConstA", 0),
        new(18189, "FireSlashMaxRate", 0),
        new(18190, "GreaterCriticalDamageConstA", 0),
        new(18191, "GreaterCriticalDamageConstB", 0),
        new(18192, "GreaterCriticalDamageTimeConstA", 0),
        new(18193, "GreaterCriticalDamageTimeConstB", 0),
        new(18194, "SternTimeConstA", 0),
        new(18195, "GreaterManaConstA", 0),
        new(18196, "GreaterManaTimeConstA", 0),
        new(18197, "InvisibilityTimeConstA", 0),
        new(18198, "BrandTimeConstA", 0),
        new(18199, "InfinityArrowTimeConstA", 0),
        new(18200, "MagicDamageImmunityTimeConstA", 0),
        new(18201, "PhysiDamageImmunityTimeConstA", 0),
        new(18202, "DrainLifeConstA", 0),
        new(18203, "DrainLifeConstB", 0),
        new(18204, "ReflectDamageConstA", 0),
        new(18205, "ReflectDamageConstB", 0),
        new(18206, "ReflectDamageRateDW", 0),
        new(18207, "ReflectDamageRateDK", 0),
        new(18208, "ReflectDamageRateFE", 0),
        new(18209, "ReflectDamageRateMG", 0),
        new(18210, "ReflectDamageRateDL", 0),
        new(18211, "ReflectDamageRateSU", 0),
        new(18212, "ReflectDamageRateRF", 0),
        new(18213, "ReflectDamageRateGL", 0),
        new(18214, "ReflectDamageRateRW", 0),
        new(18215, "ReflectDamageRateSL", 0),
        new(18216, "ReflectDamageRateGC", 0),
        new(18217, "ReflectDamageRateKM", 0),
        new(18218, "ReflectDamageRateLM", 0),
        new(18219, "ReflectDamageRateIK", 0),
        new(18220, "ReflectDamageRateAL", 0),
        new(18221, "ReflectDamageRateCS", 0),
        new(18222, "ReflectDamageTimeConstA", 0),
        new(18223, "ReflectDamageTimeConstB", 0),
        new(18224, "ReflectDamageMaxRate", 0),
        new(18225, "SwordPowerConstA", 0),
        new(18226, "SwordPowerConstB", 0),
        new(18227, "SwordPowerTimeConstA", 0),
        new(18228, "SwordPowerTimeConstB", 0),
        new(18229, "SwordPowerMaxRate", 0),
        new(18230, "SleepConstA", 0),
        new(18231, "SleepConstB", 0),
        new(18232, "SleepTimeConstA", 0),
        new(18233, "SleepTimeConstB", 0),
        new(18234, "SleepMaxTime", 0),
        new(18235, "LesserDefenseConstA", 0),
        new(18236, "LesserDefenseConstB", 0),
        new(18237, "LesserDefenseConstC", 0),
        new(18238, "LesserDefenseConstD", 0),
        new(18239, "LesserDefenseTimeConstA", 0),
        new(18240, "LesserDefenseTimeConstB", 0),
        new(18241, "LesserDefenseMaxRate", 0),
        new(18242, "LesserDamageConstA", 0),
        new(18243, "LesserDamageConstB", 0),
        new(18244, "LesserDamageConstC", 0),
        new(18245, "LesserDamageConstD", 0),
        new(18246, "LesserDamageTimeConstA", 0),
        new(18247, "LesserDamageTimeConstB", 0),
        new(18248, "LesserDamageMaxRate", 0),
        new(18249, "SahamuttConstA", 0),
        new(18250, "NeilConstA", 0),
        new(18251, "MagicCircleConstA", 0),
        new(18252, "MagicCircleTimeConstA", 0),
        new(18253, "ShieldRecoverConstA", 0),
        new(18254, "ShieldRecoverConstB", 0),
        new(18255, "DragonSlayerConstA", 0),
        new(18256, "DragonSlayerConstB", 0),
        new(18257, "DragonSlayerConstC", 0),
        new(18258, "DragonSlayerConstD", 0),
        new(18259, "DragonSlayerMaxRate", 0),
        new(18260, "GreaterIgnoreDefenseRateConstA", 0),
        new(18261, "GreaterIgnoreDefenseRateConstB", 0),
        new(18262, "GreaterIgnoreDefenseRateTimeConstA", 0),
        new(18263, "GreaterIgnoreDefenseRateTimeConstB", 0),
        new(18264, "FitnessConstA", 0),
        new(18265, "FitnessConstB", 0),
        new(18266, "FitnessTimeConstA", 0),
        new(18267, "FitnessTimeConstB", 0),
        new(18268, "GreaterDefenseSuccessRateConstA", 0),
        new(18269, "GreaterDefenseSuccessRateConstB", 0),
        new(18270, "GreaterDefenseSuccessRateTimeConstA", 0),
        new(18271, "GreaterDefenseSuccessRateTimeConstB", 0),
        new(18272, "PartyHealConstA", 0),
        new(18273, "PartyHealConstB", 0),
        new(18274, "BlessConstA", 0),
        new(18275, "BlessTimeConstA", 0),
        new(18276, "BlindConstA", 0),
        new(18277, "BlindConstB", 0),
        new(18278, "BlindConstC", 0),
        new(18279, "BlindTimeConstA", 0),
        new(18280, "EarthPrisonConstA", 0),
        new(18281, "IronDefenseConstA", 0),
        new(18282, "IronDefenseConstB", 0),
        new(18283, "IronDefenseTimeConstA", 0),
        new(18284, "BloodHowlingConstA", 0),
        new(18285, "BloodHowlingConstB", 0),
        new(18286, "BloodHowlingTimeConstA", 0),
        new(18287, "ApplyElementalHPAbsorbRate", 0),
        new(18288, "ApplyElementalSDAbsorbRate", 0),
        new(18289, "ApplyBastionEffectRate", 0),
        new(18290, "ApplyBastionEffectTime", 0),
        new(18291, "ApplyHemorrhageEffectRate", 0),
        new(18292, "ApplyHemorrhageEffectTime", 0),
        new(18293, "ApplyParalysisEffectRate", 0),
        new(18294, "ApplyParalysisEffectTime", 0),
        new(18295, "ApplyBondageEffectRate", 0),
        new(18296, "ApplyBondageEffectTime", 0),
        new(18297, "ApplyPunishEffectRate", 0),
        new(18298, "ApplyPunishEffectMaxDamage", 0),
        new(18299, "ApplyBlindnessEffectRate", 0),
        new(18300, "ApplyBlindnessEffectTime", 0),
        new(18301, "ApplyBlindnessEffectTimeDuration", 50),
        new(18302, "EvasionTimeConstA", 0),
        new(18303, "CircleShieldConstA", 0),
        new(18304, "CircleShieldConstB", 0),
        new(18305, "CircleShieldTimeConstA", 0),
        new(18306, "ObsidianConstA", 0),
        new(18307, "ObsidianTimeConstA", 0),
        new(18308, "WrathConstA", 0),
        new(18309, "WrathConstB", 0),
        new(18310, "WrathTimeConstA", 0),
        new(18311, "BurstConstA", 0),
        new(18312, "BurstTimeConstA", 0),
        new(18313, "ArchangelWillConstA", 0),
        new(18314, "ArchangelWillConstB", 0),
        new(18315, "ArchangelWillTimeConstA", 0),
        new(18316, "MightConstA", 0),
        new(18317, "MightConstB", 0),
        new(18318, "MightTimeConstA", 0),
        new(18319, "MightTimeConstB", 0),
        new(18320, "HasteConstA", 0),
        new(18321, "HasteConstB", 0),
        new(18322, "HasteTimeConstA", 0),
        new(18323, "HasteTimeConstB", 0),
        new(18324, "DarknessConstA", 0),
        new(18325, "DarknessConstB", 0),
        new(18326, "DarknessTimeConstA", 0),
        new(18327, "DarknessTimeConstB", 0),
        new(18328, "DarknessMaxRate", 0),
        new(18329, "BatFlockConstA", 0),
        new(18330, "DetectionConstA", 0),
        new(18331, "DetectionTimeConstA", 0),
        new(18332, "DemolishConstA", 0),
        new(18333, "DemolishConstB", 0),
        new(18334, "DemolishTimeConstA", 0),
        new(18335, "SwordFuryConstA", 0),
        new(18336, "SwordFuryConstB", 0),
        new(18337, "SwordFuryTimeConstA", 0),
        new(18338, "StrongConvictionConstA", 0),
        new(18339, "StrongConvictionConstB", 0),
        new(18340, "StrongConvictionConstC", 0),
        new(18341, "StrongConvictionConstD", 0),
        new(18342, "StrongConvictionConstE", 0),
        new(18343, "StrongConvictionConstF", 0),
        new(18344, "StrongConvictionTimeConstA", 0),
        new(18345, "SolidProtectionConstA", 0),
        new(18346, "SolidProtectionConstB", 0),
        new(18347, "SolidProtectionConstC", 0),
        new(18348, "SolidProtectionConstD", 0),
        new(18349, "SolidProtectionTimeConstA", 0),
        new(18357, "ReflectionBarrierDamageRate", 0),
        new(18358, "ReflectionBarrierRate", 0),
        new(18359, "SynthesisRateMax", 100),
        new(18360, "ConfusionStoneSummonTime", 10),
        new(18361, "DisableSkillVerification", 0),
    ];

    private readonly record struct Site(int Slot, string Key, int Default);

    private readonly int[] _slots = new int[LastSlot - FirstSlot + 1];

    /// <summary>本实例实际在文件里读到的键数（部署件实测 <b>251</b>）。</summary>
    public int LoadedKeyCount { get; private set; }

    /// <summary>本实例落空的键数（<see cref="SiteCount"/> − <see cref="LoadedKeyCount"/>；
    /// 部署件实测 <b>12</b>：5 组 × {AL, CS} 十键 + <c>SynthesisRateMax</c> + <c>ConfusionStoneSummonTime</c>）。</summary>
    public int MissingKeyCount => SiteCount - LoadedKeyCount;

    /// <summary>落空的键名清单（部署件的 12 条，顺序 = 槽号序，供审计对账）。</summary>
    public IReadOnlyList<string> MissingKeys { get; private set; } = Array.Empty<string>();

    /// <summary>原始键名清单（263 条，顺序 = 槽号序）。</summary>
    public static IReadOnlyList<string> SourceKeys { get; } = Sites.Select(site => site.Key).ToArray();

    /// <summary>当前安装的表；未装载 ⇒ 空表（全槽取原版第三参，不抛）。</summary>
    public static SkillInfoTable Current { get; private set; } = new SkillInfoTable();

    /// <summary>安装/卸载（<c>null</c> ⇒ 空表）。返回安装后的 <see cref="Current"/>。</summary>
    public static SkillInfoTable Install(SkillInfoTable? table)
    {
        Current = table ?? new SkillInfoTable();
        return Current;
    }

    /// <summary>按槽号取原版 dword（越界 ⇒ 0，不抛）。</summary>
    public int Get(int slot) =>
        slot >= FirstSlot && slot <= LastSlot ? _slots[slot - FirstSlot] : 0;

    /// <summary>
    /// 逐职业倍率族统一入口。<paramref name="classIndex"/> 的序号语义 = <c>sub_1404B5130</c>
    /// 的 case 序号（0 = DW … 13 = IK、14 = AL、15 = CS）；
    /// 越界 ⇒ <c>-1</c>（本仓既有的「无效哨兵」口径，<b>不是</b> 0 —— 0 是合法读值）。
    /// </summary>
    public int RateFor(SkillRateFamily family, int classIndex)
    {
        if (classIndex < 0 || classIndex >= ClassCount)
        {
            return -1;
        }

        int baseSlot = family switch
        {
            SkillRateFamily.ManaShieldRate => 18095,
            SkillRateFamily.GreaterDefenseRate => 18120,
            SkillRateFamily.GreaterDamageRate => 18139,
            SkillRateFamily.GreaterLifeRate => 18167,
            SkillRateFamily.ReflectDamageRate => 18206,
            _ => throw new ArgumentOutOfRangeException(nameof(family), family, "未登记的逐职业族"),
        };
        return Get(baseSlot + classIndex);
    }

    // ══════════════════════════════════════════════════════════════════
    //  具名访问口 —— 逐条 = 装载器 <c>a1[槽号]</c> 一字不差（263 槽中 183 个字面站点；
    //  5 组逐职业 80 槽经 <see cref="RateFor"/> 暴露，不重复开 80 个属性）
    // ══════════════════════════════════════════════════════════════════

    /// <summary><c>ManaShieldConstA</c> —— 原版槽 <c>a1[18092]</c>。</summary>
    public int ManaShieldConstA => _slots[18092 - FirstSlot];

    /// <summary><c>ManaShieldConstB</c> —— 原版槽 <c>a1[18093]</c>。</summary>
    public int ManaShieldConstB => _slots[18093 - FirstSlot];

    /// <summary><c>ManaShieldConstC</c> —— 原版槽 <c>a1[18094]</c>。</summary>
    public int ManaShieldConstC => _slots[18094 - FirstSlot];

    /// <summary><c>ManaShieldTimeConstA</c> —— 原版槽 <c>a1[18111]</c>。</summary>
    public int ManaShieldTimeConstA => _slots[18111 - FirstSlot];

    /// <summary><c>ManaShieldTimeConstB</c> —— 原版槽 <c>a1[18112]</c>。</summary>
    public int ManaShieldTimeConstB => _slots[18112 - FirstSlot];

    /// <summary><c>ManaShieldMaxRate</c> —— 原版槽 <c>a1[18113]</c>。</summary>
    public int ManaShieldMaxRate => _slots[18113 - FirstSlot];

    /// <summary><c>DefenseConstA</c> —— 原版槽 <c>a1[18114]</c>。</summary>
    public int DefenseConstA => _slots[18114 - FirstSlot];

    /// <summary><c>DefenseTimeConstA</c> —— 原版槽 <c>a1[18115]</c>。</summary>
    public int DefenseTimeConstA => _slots[18115 - FirstSlot];

    /// <summary><c>HealConstA</c> —— 原版槽 <c>a1[18116]</c>。</summary>
    public int HealConstA => _slots[18116 - FirstSlot];

    /// <summary><c>HealConstB</c> —— 原版槽 <c>a1[18117]</c>。</summary>
    public int HealConstB => _slots[18117 - FirstSlot];

    /// <summary><c>GreaterDefenseConstA</c> —— 原版槽 <c>a1[18118]</c>。</summary>
    public int GreaterDefenseConstA => _slots[18118 - FirstSlot];

    /// <summary><c>GreaterDefenseConstB</c> —— 原版槽 <c>a1[18119]</c>。</summary>
    public int GreaterDefenseConstB => _slots[18119 - FirstSlot];

    /// <summary><c>GreaterDefenseTimeConstA</c> —— 原版槽 <c>a1[18136]</c>。</summary>
    public int GreaterDefenseTimeConstA => _slots[18136 - FirstSlot];

    /// <summary><c>GreaterDamageConstA</c> —— 原版槽 <c>a1[18137]</c>。</summary>
    public int GreaterDamageConstA => _slots[18137 - FirstSlot];

    /// <summary><c>GreaterDamageConstB</c> —— 原版槽 <c>a1[18138]</c>。</summary>
    public int GreaterDamageConstB => _slots[18138 - FirstSlot];

    /// <summary><c>GreaterDamageTimeConstA</c> —— 原版槽 <c>a1[18155]</c>。</summary>
    public int GreaterDamageTimeConstA => _slots[18155 - FirstSlot];

    /// <summary><c>SummonMonster1</c> —— 原版槽 <c>a1[18156]</c>。</summary>
    public int SummonMonster1 => _slots[18156 - FirstSlot];

    /// <summary><c>SummonMonster2</c> —— 原版槽 <c>a1[18157]</c>。</summary>
    public int SummonMonster2 => _slots[18157 - FirstSlot];

    /// <summary><c>SummonMonster3</c> —— 原版槽 <c>a1[18158]</c>。</summary>
    public int SummonMonster3 => _slots[18158 - FirstSlot];

    /// <summary><c>SummonMonster4</c> —— 原版槽 <c>a1[18159]</c>。</summary>
    public int SummonMonster4 => _slots[18159 - FirstSlot];

    /// <summary><c>SummonMonster5</c> —— 原版槽 <c>a1[18160]</c>。</summary>
    public int SummonMonster5 => _slots[18160 - FirstSlot];

    /// <summary><c>SummonMonster6</c> —— 原版槽 <c>a1[18161]</c>。</summary>
    public int SummonMonster6 => _slots[18161 - FirstSlot];

    /// <summary><c>SummonMonster7</c> —— 原版槽 <c>a1[18162]</c>。</summary>
    public int SummonMonster7 => _slots[18162 - FirstSlot];

    /// <summary><c>SummonMonster8</c> —— 原版槽 <c>a1[18163]</c>。</summary>
    public int SummonMonster8 => _slots[18163 - FirstSlot];

    /// <summary><c>GreaterLifeConstA</c> —— 原版槽 <c>a1[18164]</c>。</summary>
    public int GreaterLifeConstA => _slots[18164 - FirstSlot];

    /// <summary><c>GreaterLifeConstB</c> —— 原版槽 <c>a1[18165]</c>。</summary>
    public int GreaterLifeConstB => _slots[18165 - FirstSlot];

    /// <summary><c>GreaterLifeConstC</c> —— 原版槽 <c>a1[18166]</c>。</summary>
    public int GreaterLifeConstC => _slots[18166 - FirstSlot];

    /// <summary><c>GreaterLifeTimeConstA</c> —— 原版槽 <c>a1[18183]</c>。</summary>
    public int GreaterLifeTimeConstA => _slots[18183 - FirstSlot];

    /// <summary><c>GreaterLifeTimeConstB</c> —— 原版槽 <c>a1[18184]</c>。</summary>
    public int GreaterLifeTimeConstB => _slots[18184 - FirstSlot];

    /// <summary><c>GreaterLifeMaxRate</c> —— 原版槽 <c>a1[18185]</c>。</summary>
    public int GreaterLifeMaxRate => _slots[18185 - FirstSlot];

    /// <summary><c>FireSlashConstA</c> —— 原版槽 <c>a1[18186]</c>。</summary>
    public int FireSlashConstA => _slots[18186 - FirstSlot];

    /// <summary><c>FireSlashConstB</c> —— 原版槽 <c>a1[18187]</c>。</summary>
    public int FireSlashConstB => _slots[18187 - FirstSlot];

    /// <summary><c>FireSlashTimeConstA</c> —— 原版槽 <c>a1[18188]</c>。</summary>
    public int FireSlashTimeConstA => _slots[18188 - FirstSlot];

    /// <summary><c>FireSlashMaxRate</c> —— 原版槽 <c>a1[18189]</c>。</summary>
    public int FireSlashMaxRate => _slots[18189 - FirstSlot];

    /// <summary><c>GreaterCriticalDamageConstA</c> —— 原版槽 <c>a1[18190]</c>。</summary>
    public int GreaterCriticalDamageConstA => _slots[18190 - FirstSlot];

    /// <summary><c>GreaterCriticalDamageConstB</c> —— 原版槽 <c>a1[18191]</c>。</summary>
    public int GreaterCriticalDamageConstB => _slots[18191 - FirstSlot];

    /// <summary><c>GreaterCriticalDamageTimeConstA</c> —— 原版槽 <c>a1[18192]</c>。</summary>
    public int GreaterCriticalDamageTimeConstA => _slots[18192 - FirstSlot];

    /// <summary><c>GreaterCriticalDamageTimeConstB</c> —— 原版槽 <c>a1[18193]</c>。</summary>
    public int GreaterCriticalDamageTimeConstB => _slots[18193 - FirstSlot];

    /// <summary><c>SternTimeConstA</c> —— 原版槽 <c>a1[18194]</c>。</summary>
    public int SternTimeConstA => _slots[18194 - FirstSlot];

    /// <summary><c>GreaterManaConstA</c> —— 原版槽 <c>a1[18195]</c>。</summary>
    public int GreaterManaConstA => _slots[18195 - FirstSlot];

    /// <summary><c>GreaterManaTimeConstA</c> —— 原版槽 <c>a1[18196]</c>。</summary>
    public int GreaterManaTimeConstA => _slots[18196 - FirstSlot];

    /// <summary><c>InvisibilityTimeConstA</c> —— 原版槽 <c>a1[18197]</c>。</summary>
    public int InvisibilityTimeConstA => _slots[18197 - FirstSlot];

    /// <summary><c>BrandTimeConstA</c> —— 原版槽 <c>a1[18198]</c>。</summary>
    public int BrandTimeConstA => _slots[18198 - FirstSlot];

    /// <summary><c>InfinityArrowTimeConstA</c> —— 原版槽 <c>a1[18199]</c>。</summary>
    public int InfinityArrowTimeConstA => _slots[18199 - FirstSlot];

    /// <summary><c>MagicDamageImmunityTimeConstA</c> —— 原版槽 <c>a1[18200]</c>。</summary>
    public int MagicDamageImmunityTimeConstA => _slots[18200 - FirstSlot];

    /// <summary><c>PhysiDamageImmunityTimeConstA</c> —— 原版槽 <c>a1[18201]</c>。</summary>
    public int PhysiDamageImmunityTimeConstA => _slots[18201 - FirstSlot];

    /// <summary><c>DrainLifeConstA</c> —— 原版槽 <c>a1[18202]</c>。</summary>
    public int DrainLifeConstA => _slots[18202 - FirstSlot];

    /// <summary><c>DrainLifeConstB</c> —— 原版槽 <c>a1[18203]</c>。</summary>
    public int DrainLifeConstB => _slots[18203 - FirstSlot];

    /// <summary><c>ReflectDamageConstA</c> —— 原版槽 <c>a1[18204]</c>。</summary>
    public int ReflectDamageConstA => _slots[18204 - FirstSlot];

    /// <summary><c>ReflectDamageConstB</c> —— 原版槽 <c>a1[18205]</c>。</summary>
    public int ReflectDamageConstB => _slots[18205 - FirstSlot];

    /// <summary><c>ReflectDamageTimeConstA</c> —— 原版槽 <c>a1[18222]</c>。</summary>
    public int ReflectDamageTimeConstA => _slots[18222 - FirstSlot];

    /// <summary><c>ReflectDamageTimeConstB</c> —— 原版槽 <c>a1[18223]</c>。</summary>
    public int ReflectDamageTimeConstB => _slots[18223 - FirstSlot];

    /// <summary><c>ReflectDamageMaxRate</c> —— 原版槽 <c>a1[18224]</c>。</summary>
    public int ReflectDamageMaxRate => _slots[18224 - FirstSlot];

    /// <summary><c>SwordPowerConstA</c> —— 原版槽 <c>a1[18225]</c>。</summary>
    public int SwordPowerConstA => _slots[18225 - FirstSlot];

    /// <summary><c>SwordPowerConstB</c> —— 原版槽 <c>a1[18226]</c>。</summary>
    public int SwordPowerConstB => _slots[18226 - FirstSlot];

    /// <summary><c>SwordPowerTimeConstA</c> —— 原版槽 <c>a1[18227]</c>。</summary>
    public int SwordPowerTimeConstA => _slots[18227 - FirstSlot];

    /// <summary><c>SwordPowerTimeConstB</c> —— 原版槽 <c>a1[18228]</c>。</summary>
    public int SwordPowerTimeConstB => _slots[18228 - FirstSlot];

    /// <summary><c>SwordPowerMaxRate</c> —— 原版槽 <c>a1[18229]</c>。</summary>
    public int SwordPowerMaxRate => _slots[18229 - FirstSlot];

    /// <summary><c>SleepConstA</c> —— 原版槽 <c>a1[18230]</c>。</summary>
    public int SleepConstA => _slots[18230 - FirstSlot];

    /// <summary><c>SleepConstB</c> —— 原版槽 <c>a1[18231]</c>。</summary>
    public int SleepConstB => _slots[18231 - FirstSlot];

    /// <summary><c>SleepTimeConstA</c> —— 原版槽 <c>a1[18232]</c>。</summary>
    public int SleepTimeConstA => _slots[18232 - FirstSlot];

    /// <summary><c>SleepTimeConstB</c> —— 原版槽 <c>a1[18233]</c>。</summary>
    public int SleepTimeConstB => _slots[18233 - FirstSlot];

    /// <summary><c>SleepMaxTime</c> —— 原版槽 <c>a1[18234]</c>。</summary>
    public int SleepMaxTime => _slots[18234 - FirstSlot];

    /// <summary><c>LesserDefenseConstA</c> —— 原版槽 <c>a1[18235]</c>。</summary>
    public int LesserDefenseConstA => _slots[18235 - FirstSlot];

    /// <summary><c>LesserDefenseConstB</c> —— 原版槽 <c>a1[18236]</c>。</summary>
    public int LesserDefenseConstB => _slots[18236 - FirstSlot];

    /// <summary><c>LesserDefenseConstC</c> —— 原版槽 <c>a1[18237]</c>。</summary>
    public int LesserDefenseConstC => _slots[18237 - FirstSlot];

    /// <summary><c>LesserDefenseConstD</c> —— 原版槽 <c>a1[18238]</c>。</summary>
    public int LesserDefenseConstD => _slots[18238 - FirstSlot];

    /// <summary><c>LesserDefenseTimeConstA</c> —— 原版槽 <c>a1[18239]</c>。</summary>
    public int LesserDefenseTimeConstA => _slots[18239 - FirstSlot];

    /// <summary><c>LesserDefenseTimeConstB</c> —— 原版槽 <c>a1[18240]</c>。</summary>
    public int LesserDefenseTimeConstB => _slots[18240 - FirstSlot];

    /// <summary><c>LesserDefenseMaxRate</c> —— 原版槽 <c>a1[18241]</c>。</summary>
    public int LesserDefenseMaxRate => _slots[18241 - FirstSlot];

    /// <summary><c>LesserDamageConstA</c> —— 原版槽 <c>a1[18242]</c>。</summary>
    public int LesserDamageConstA => _slots[18242 - FirstSlot];

    /// <summary><c>LesserDamageConstB</c> —— 原版槽 <c>a1[18243]</c>。</summary>
    public int LesserDamageConstB => _slots[18243 - FirstSlot];

    /// <summary><c>LesserDamageConstC</c> —— 原版槽 <c>a1[18244]</c>。</summary>
    public int LesserDamageConstC => _slots[18244 - FirstSlot];

    /// <summary><c>LesserDamageConstD</c> —— 原版槽 <c>a1[18245]</c>。</summary>
    public int LesserDamageConstD => _slots[18245 - FirstSlot];

    /// <summary><c>LesserDamageTimeConstA</c> —— 原版槽 <c>a1[18246]</c>。</summary>
    public int LesserDamageTimeConstA => _slots[18246 - FirstSlot];

    /// <summary><c>LesserDamageTimeConstB</c> —— 原版槽 <c>a1[18247]</c>。</summary>
    public int LesserDamageTimeConstB => _slots[18247 - FirstSlot];

    /// <summary><c>LesserDamageMaxRate</c> —— 原版槽 <c>a1[18248]</c>。</summary>
    public int LesserDamageMaxRate => _slots[18248 - FirstSlot];

    /// <summary><c>SahamuttConstA</c> —— 原版槽 <c>a1[18249]</c>。</summary>
    public int SahamuttConstA => _slots[18249 - FirstSlot];

    /// <summary><c>NeilConstA</c> —— 原版槽 <c>a1[18250]</c>。</summary>
    public int NeilConstA => _slots[18250 - FirstSlot];

    /// <summary><c>MagicCircleConstA</c> —— 原版槽 <c>a1[18251]</c>。</summary>
    public int MagicCircleConstA => _slots[18251 - FirstSlot];

    /// <summary><c>MagicCircleTimeConstA</c> —— 原版槽 <c>a1[18252]</c>。</summary>
    public int MagicCircleTimeConstA => _slots[18252 - FirstSlot];

    /// <summary><c>ShieldRecoverConstA</c> —— 原版槽 <c>a1[18253]</c>。</summary>
    public int ShieldRecoverConstA => _slots[18253 - FirstSlot];

    /// <summary><c>ShieldRecoverConstB</c> —— 原版槽 <c>a1[18254]</c>。</summary>
    public int ShieldRecoverConstB => _slots[18254 - FirstSlot];

    /// <summary><c>DragonSlayerConstA</c> —— 原版槽 <c>a1[18255]</c>。</summary>
    public int DragonSlayerConstA => _slots[18255 - FirstSlot];

    /// <summary><c>DragonSlayerConstB</c> —— 原版槽 <c>a1[18256]</c>。</summary>
    public int DragonSlayerConstB => _slots[18256 - FirstSlot];

    /// <summary><c>DragonSlayerConstC</c> —— 原版槽 <c>a1[18257]</c>。</summary>
    public int DragonSlayerConstC => _slots[18257 - FirstSlot];

    /// <summary><c>DragonSlayerConstD</c> —— 原版槽 <c>a1[18258]</c>。</summary>
    public int DragonSlayerConstD => _slots[18258 - FirstSlot];

    /// <summary><c>DragonSlayerMaxRate</c> —— 原版槽 <c>a1[18259]</c>。</summary>
    public int DragonSlayerMaxRate => _slots[18259 - FirstSlot];

    /// <summary><c>GreaterIgnoreDefenseRateConstA</c> —— 原版槽 <c>a1[18260]</c>。</summary>
    public int GreaterIgnoreDefenseRateConstA => _slots[18260 - FirstSlot];

    /// <summary><c>GreaterIgnoreDefenseRateConstB</c> —— 原版槽 <c>a1[18261]</c>。</summary>
    public int GreaterIgnoreDefenseRateConstB => _slots[18261 - FirstSlot];

    /// <summary><c>GreaterIgnoreDefenseRateTimeConstA</c> —— 原版槽 <c>a1[18262]</c>。</summary>
    public int GreaterIgnoreDefenseRateTimeConstA => _slots[18262 - FirstSlot];

    /// <summary><c>GreaterIgnoreDefenseRateTimeConstB</c> —— 原版槽 <c>a1[18263]</c>。</summary>
    public int GreaterIgnoreDefenseRateTimeConstB => _slots[18263 - FirstSlot];

    /// <summary><c>FitnessConstA</c> —— 原版槽 <c>a1[18264]</c>。</summary>
    public int FitnessConstA => _slots[18264 - FirstSlot];

    /// <summary><c>FitnessConstB</c> —— 原版槽 <c>a1[18265]</c>。</summary>
    public int FitnessConstB => _slots[18265 - FirstSlot];

    /// <summary><c>FitnessTimeConstA</c> —— 原版槽 <c>a1[18266]</c>。</summary>
    public int FitnessTimeConstA => _slots[18266 - FirstSlot];

    /// <summary><c>FitnessTimeConstB</c> —— 原版槽 <c>a1[18267]</c>。</summary>
    public int FitnessTimeConstB => _slots[18267 - FirstSlot];

    /// <summary><c>GreaterDefenseSuccessRateConstA</c> —— 原版槽 <c>a1[18268]</c>。</summary>
    public int GreaterDefenseSuccessRateConstA => _slots[18268 - FirstSlot];

    /// <summary><c>GreaterDefenseSuccessRateConstB</c> —— 原版槽 <c>a1[18269]</c>。</summary>
    public int GreaterDefenseSuccessRateConstB => _slots[18269 - FirstSlot];

    /// <summary><c>GreaterDefenseSuccessRateTimeConstA</c> —— 原版槽 <c>a1[18270]</c>。</summary>
    public int GreaterDefenseSuccessRateTimeConstA => _slots[18270 - FirstSlot];

    /// <summary><c>GreaterDefenseSuccessRateTimeConstB</c> —— 原版槽 <c>a1[18271]</c>。</summary>
    public int GreaterDefenseSuccessRateTimeConstB => _slots[18271 - FirstSlot];

    /// <summary><c>PartyHealConstA</c> —— 原版槽 <c>a1[18272]</c>。</summary>
    public int PartyHealConstA => _slots[18272 - FirstSlot];

    /// <summary><c>PartyHealConstB</c> —— 原版槽 <c>a1[18273]</c>。</summary>
    public int PartyHealConstB => _slots[18273 - FirstSlot];

    /// <summary><c>BlessConstA</c> —— 原版槽 <c>a1[18274]</c>。</summary>
    public int BlessConstA => _slots[18274 - FirstSlot];

    /// <summary><c>BlessTimeConstA</c> —— 原版槽 <c>a1[18275]</c>。</summary>
    public int BlessTimeConstA => _slots[18275 - FirstSlot];

    /// <summary><c>BlindConstA</c> —— 原版槽 <c>a1[18276]</c>。</summary>
    public int BlindConstA => _slots[18276 - FirstSlot];

    /// <summary><c>BlindConstB</c> —— 原版槽 <c>a1[18277]</c>。</summary>
    public int BlindConstB => _slots[18277 - FirstSlot];

    /// <summary><c>BlindConstC</c> —— 原版槽 <c>a1[18278]</c>。</summary>
    public int BlindConstC => _slots[18278 - FirstSlot];

    /// <summary><c>BlindTimeConstA</c> —— 原版槽 <c>a1[18279]</c>。</summary>
    public int BlindTimeConstA => _slots[18279 - FirstSlot];

    /// <summary><c>EarthPrisonConstA</c> —— 原版槽 <c>a1[18280]</c>。</summary>
    public int EarthPrisonConstA => _slots[18280 - FirstSlot];

    /// <summary><c>IronDefenseConstA</c> —— 原版槽 <c>a1[18281]</c>。</summary>
    public int IronDefenseConstA => _slots[18281 - FirstSlot];

    /// <summary><c>IronDefenseConstB</c> —— 原版槽 <c>a1[18282]</c>。</summary>
    public int IronDefenseConstB => _slots[18282 - FirstSlot];

    /// <summary><c>IronDefenseTimeConstA</c> —— 原版槽 <c>a1[18283]</c>。</summary>
    public int IronDefenseTimeConstA => _slots[18283 - FirstSlot];

    /// <summary><c>BloodHowlingConstA</c> —— 原版槽 <c>a1[18284]</c>。</summary>
    public int BloodHowlingConstA => _slots[18284 - FirstSlot];

    /// <summary><c>BloodHowlingConstB</c> —— 原版槽 <c>a1[18285]</c>。</summary>
    public int BloodHowlingConstB => _slots[18285 - FirstSlot];

    /// <summary><c>BloodHowlingTimeConstA</c> —— 原版槽 <c>a1[18286]</c>。</summary>
    public int BloodHowlingTimeConstA => _slots[18286 - FirstSlot];

    /// <summary><c>ApplyElementalHPAbsorbRate</c> —— 原版槽 <c>a1[18287]</c>。</summary>
    public int ApplyElementalHPAbsorbRate => _slots[18287 - FirstSlot];

    /// <summary><c>ApplyElementalSDAbsorbRate</c> —— 原版槽 <c>a1[18288]</c>。</summary>
    public int ApplyElementalSDAbsorbRate => _slots[18288 - FirstSlot];

    /// <summary><c>ApplyBastionEffectRate</c> —— 原版槽 <c>a1[18289]</c>。</summary>
    public int ApplyBastionEffectRate => _slots[18289 - FirstSlot];

    /// <summary><c>ApplyBastionEffectTime</c> —— 原版槽 <c>a1[18290]</c>。</summary>
    public int ApplyBastionEffectTime => _slots[18290 - FirstSlot];

    /// <summary><c>ApplyHemorrhageEffectRate</c> —— 原版槽 <c>a1[18291]</c>。</summary>
    public int ApplyHemorrhageEffectRate => _slots[18291 - FirstSlot];

    /// <summary><c>ApplyHemorrhageEffectTime</c> —— 原版槽 <c>a1[18292]</c>。</summary>
    public int ApplyHemorrhageEffectTime => _slots[18292 - FirstSlot];

    /// <summary><c>ApplyParalysisEffectRate</c> —— 原版槽 <c>a1[18293]</c>。</summary>
    public int ApplyParalysisEffectRate => _slots[18293 - FirstSlot];

    /// <summary><c>ApplyParalysisEffectTime</c> —— 原版槽 <c>a1[18294]</c>。</summary>
    public int ApplyParalysisEffectTime => _slots[18294 - FirstSlot];

    /// <summary><c>ApplyBondageEffectRate</c> —— 原版槽 <c>a1[18295]</c>。</summary>
    public int ApplyBondageEffectRate => _slots[18295 - FirstSlot];

    /// <summary><c>ApplyBondageEffectTime</c> —— 原版槽 <c>a1[18296]</c>。</summary>
    public int ApplyBondageEffectTime => _slots[18296 - FirstSlot];

    /// <summary><c>ApplyPunishEffectRate</c> —— 原版槽 <c>a1[18297]</c>。</summary>
    public int ApplyPunishEffectRate => _slots[18297 - FirstSlot];

    /// <summary><c>ApplyPunishEffectMaxDamage</c> —— 原版槽 <c>a1[18298]</c>。</summary>
    public int ApplyPunishEffectMaxDamage => _slots[18298 - FirstSlot];

    /// <summary><c>ApplyBlindnessEffectRate</c> —— 原版槽 <c>a1[18299]</c>。</summary>
    public int ApplyBlindnessEffectRate => _slots[18299 - FirstSlot];

    /// <summary><c>ApplyBlindnessEffectTime</c> —— 原版槽 <c>a1[18300]</c>。</summary>
    public int ApplyBlindnessEffectTime => _slots[18300 - FirstSlot];

    /// <summary><c>ApplyBlindnessEffectTimeDuration</c> —— 原版槽 <c>a1[18301]</c>。 ★ 原版第三参<b>非 0</b>。</summary>
    public int ApplyBlindnessEffectTimeDuration => _slots[18301 - FirstSlot];

    /// <summary><c>EvasionTimeConstA</c> —— 原版槽 <c>a1[18302]</c>。</summary>
    public int EvasionTimeConstA => _slots[18302 - FirstSlot];

    /// <summary><c>CircleShieldConstA</c> —— 原版槽 <c>a1[18303]</c>。</summary>
    public int CircleShieldConstA => _slots[18303 - FirstSlot];

    /// <summary><c>CircleShieldConstB</c> —— 原版槽 <c>a1[18304]</c>。</summary>
    public int CircleShieldConstB => _slots[18304 - FirstSlot];

    /// <summary><c>CircleShieldTimeConstA</c> —— 原版槽 <c>a1[18305]</c>。</summary>
    public int CircleShieldTimeConstA => _slots[18305 - FirstSlot];

    /// <summary><c>ObsidianConstA</c> —— 原版槽 <c>a1[18306]</c>。</summary>
    public int ObsidianConstA => _slots[18306 - FirstSlot];

    /// <summary><c>ObsidianTimeConstA</c> —— 原版槽 <c>a1[18307]</c>。</summary>
    public int ObsidianTimeConstA => _slots[18307 - FirstSlot];

    /// <summary><c>WrathConstA</c> —— 原版槽 <c>a1[18308]</c>。</summary>
    public int WrathConstA => _slots[18308 - FirstSlot];

    /// <summary><c>WrathConstB</c> —— 原版槽 <c>a1[18309]</c>。</summary>
    public int WrathConstB => _slots[18309 - FirstSlot];

    /// <summary><c>WrathTimeConstA</c> —— 原版槽 <c>a1[18310]</c>。</summary>
    public int WrathTimeConstA => _slots[18310 - FirstSlot];

    /// <summary><c>BurstConstA</c> —— 原版槽 <c>a1[18311]</c>。</summary>
    public int BurstConstA => _slots[18311 - FirstSlot];

    /// <summary><c>BurstTimeConstA</c> —— 原版槽 <c>a1[18312]</c>。</summary>
    public int BurstTimeConstA => _slots[18312 - FirstSlot];

    /// <summary><c>ArchangelWillConstA</c> —— 原版槽 <c>a1[18313]</c>。</summary>
    public int ArchangelWillConstA => _slots[18313 - FirstSlot];

    /// <summary><c>ArchangelWillConstB</c> —— 原版槽 <c>a1[18314]</c>。</summary>
    public int ArchangelWillConstB => _slots[18314 - FirstSlot];

    /// <summary><c>ArchangelWillTimeConstA</c> —— 原版槽 <c>a1[18315]</c>。</summary>
    public int ArchangelWillTimeConstA => _slots[18315 - FirstSlot];

    /// <summary><c>MightConstA</c> —— 原版槽 <c>a1[18316]</c>。</summary>
    public int MightConstA => _slots[18316 - FirstSlot];

    /// <summary><c>MightConstB</c> —— 原版槽 <c>a1[18317]</c>。</summary>
    public int MightConstB => _slots[18317 - FirstSlot];

    /// <summary><c>MightTimeConstA</c> —— 原版槽 <c>a1[18318]</c>。</summary>
    public int MightTimeConstA => _slots[18318 - FirstSlot];

    /// <summary><c>MightTimeConstB</c> —— 原版槽 <c>a1[18319]</c>。</summary>
    public int MightTimeConstB => _slots[18319 - FirstSlot];

    /// <summary><c>HasteConstA</c> —— 原版槽 <c>a1[18320]</c>。</summary>
    public int HasteConstA => _slots[18320 - FirstSlot];

    /// <summary><c>HasteConstB</c> —— 原版槽 <c>a1[18321]</c>。</summary>
    public int HasteConstB => _slots[18321 - FirstSlot];

    /// <summary><c>HasteTimeConstA</c> —— 原版槽 <c>a1[18322]</c>。</summary>
    public int HasteTimeConstA => _slots[18322 - FirstSlot];

    /// <summary><c>HasteTimeConstB</c> —— 原版槽 <c>a1[18323]</c>。</summary>
    public int HasteTimeConstB => _slots[18323 - FirstSlot];

    /// <summary><c>DarknessConstA</c> —— 原版槽 <c>a1[18324]</c>。</summary>
    public int DarknessConstA => _slots[18324 - FirstSlot];

    /// <summary><c>DarknessConstB</c> —— 原版槽 <c>a1[18325]</c>。</summary>
    public int DarknessConstB => _slots[18325 - FirstSlot];

    /// <summary><c>DarknessTimeConstA</c> —— 原版槽 <c>a1[18326]</c>。</summary>
    public int DarknessTimeConstA => _slots[18326 - FirstSlot];

    /// <summary><c>DarknessTimeConstB</c> —— 原版槽 <c>a1[18327]</c>。</summary>
    public int DarknessTimeConstB => _slots[18327 - FirstSlot];

    /// <summary><c>DarknessMaxRate</c> —— 原版槽 <c>a1[18328]</c>。</summary>
    public int DarknessMaxRate => _slots[18328 - FirstSlot];

    /// <summary><c>BatFlockConstA</c> —— 原版槽 <c>a1[18329]</c>。</summary>
    public int BatFlockConstA => _slots[18329 - FirstSlot];

    /// <summary><c>DetectionConstA</c> —— 原版槽 <c>a1[18330]</c>。</summary>
    public int DetectionConstA => _slots[18330 - FirstSlot];

    /// <summary><c>DetectionTimeConstA</c> —— 原版槽 <c>a1[18331]</c>。</summary>
    public int DetectionTimeConstA => _slots[18331 - FirstSlot];

    /// <summary><c>DemolishConstA</c> —— 原版槽 <c>a1[18332]</c>。</summary>
    public int DemolishConstA => _slots[18332 - FirstSlot];

    /// <summary><c>DemolishConstB</c> —— 原版槽 <c>a1[18333]</c>。</summary>
    public int DemolishConstB => _slots[18333 - FirstSlot];

    /// <summary><c>DemolishTimeConstA</c> —— 原版槽 <c>a1[18334]</c>。</summary>
    public int DemolishTimeConstA => _slots[18334 - FirstSlot];

    /// <summary><c>SwordFuryConstA</c> —— 原版槽 <c>a1[18335]</c>。</summary>
    public int SwordFuryConstA => _slots[18335 - FirstSlot];

    /// <summary><c>SwordFuryConstB</c> —— 原版槽 <c>a1[18336]</c>。</summary>
    public int SwordFuryConstB => _slots[18336 - FirstSlot];

    /// <summary><c>SwordFuryTimeConstA</c> —— 原版槽 <c>a1[18337]</c>。</summary>
    public int SwordFuryTimeConstA => _slots[18337 - FirstSlot];

    /// <summary><c>StrongConvictionConstA</c> —— 原版槽 <c>a1[18338]</c>。</summary>
    public int StrongConvictionConstA => _slots[18338 - FirstSlot];

    /// <summary><c>StrongConvictionConstB</c> —— 原版槽 <c>a1[18339]</c>。</summary>
    public int StrongConvictionConstB => _slots[18339 - FirstSlot];

    /// <summary><c>StrongConvictionConstC</c> —— 原版槽 <c>a1[18340]</c>。</summary>
    public int StrongConvictionConstC => _slots[18340 - FirstSlot];

    /// <summary><c>StrongConvictionConstD</c> —— 原版槽 <c>a1[18341]</c>。</summary>
    public int StrongConvictionConstD => _slots[18341 - FirstSlot];

    /// <summary><c>StrongConvictionConstE</c> —— 原版槽 <c>a1[18342]</c>。</summary>
    public int StrongConvictionConstE => _slots[18342 - FirstSlot];

    /// <summary><c>StrongConvictionConstF</c> —— 原版槽 <c>a1[18343]</c>。</summary>
    public int StrongConvictionConstF => _slots[18343 - FirstSlot];

    /// <summary><c>StrongConvictionTimeConstA</c> —— 原版槽 <c>a1[18344]</c>。</summary>
    public int StrongConvictionTimeConstA => _slots[18344 - FirstSlot];

    /// <summary><c>SolidProtectionConstA</c> —— 原版槽 <c>a1[18345]</c>。</summary>
    public int SolidProtectionConstA => _slots[18345 - FirstSlot];

    /// <summary><c>SolidProtectionConstB</c> —— 原版槽 <c>a1[18346]</c>。</summary>
    public int SolidProtectionConstB => _slots[18346 - FirstSlot];

    /// <summary><c>SolidProtectionConstC</c> —— 原版槽 <c>a1[18347]</c>。</summary>
    public int SolidProtectionConstC => _slots[18347 - FirstSlot];

    /// <summary><c>SolidProtectionConstD</c> —— 原版槽 <c>a1[18348]</c>。</summary>
    public int SolidProtectionConstD => _slots[18348 - FirstSlot];

    /// <summary><c>SolidProtectionTimeConstA</c> —— 原版槽 <c>a1[18349]</c>。</summary>
    public int SolidProtectionTimeConstA => _slots[18349 - FirstSlot];

    /// <summary><c>ReflectionBarrierDamageRate</c> —— 原版槽 <c>a1[18357]</c>。</summary>
    public int ReflectionBarrierDamageRate => _slots[18357 - FirstSlot];

    /// <summary><c>ReflectionBarrierRate</c> —— 原版槽 <c>a1[18358]</c>。</summary>
    public int ReflectionBarrierRate => _slots[18358 - FirstSlot];

    /// <summary><c>SynthesisRateMax</c> —— 原版槽 <c>a1[18359]</c>。 ★ 部署件<b>无此键</b> ⇒ 取原版第三参。</summary>
    public int SynthesisRateMax => _slots[18359 - FirstSlot];

    /// <summary><c>ConfusionStoneSummonTime</c> —— 原版槽 <c>a1[18360]</c>。 ★ 部署件<b>无此键</b> ⇒ 取原版第三参。</summary>
    public int ConfusionStoneSummonTime => _slots[18360 - FirstSlot];

    /// <summary><c>DisableSkillVerification</c> —— 原版槽 <c>a1[18361]</c>。</summary>
    public int DisableSkillVerification => _slots[18361 - FirstSlot];


    // ══════════════════════════════════════════════════════════════════
    //  装载
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 从部署件装载。文件缺失 / 读取失败 / 解析失败一律 ⇒ 空表 + Warn，
    /// <b>不抛</b>（与 <c>MuunInfoTable.Load</c> / <c>ItemSetTypeTable.Load</c> 同款降级；
    /// 原版这里是「文件打不开就 <c>__debugbreak</c>」的硬失败，本仓按既有约定降级并登记）。
    /// </summary>
    public static SkillInfoTable Load(string path, ServerLog? log, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            error = $"Skill.dat 缺失：{path}";
            log?.Warn($"[SkillInfoTable] {error} ⇒ 全槽取原版第三参（多数为 0），战斗常数静默空转");
            return new SkillInfoTable();
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception)
        {
            error = $"读文件失败：{path}（{exception.GetType().Name}: {exception.Message}）";
            log?.Warn($"[SkillInfoTable] {error}");
            return new SkillInfoTable();
        }

        SkillInfoTable table = Parse(text);
        if (table.LoadedKeyCount == 0)
        {
            error = $"未解析出任一键：{path}";
            log?.Warn($"[SkillInfoTable] {error}");
        }
        else
        {
            log?.Info($"[SkillInfoTable] 已加载 {path}：{table.LoadedKeyCount}/{SiteCount} 键" +
                (table.MissingKeyCount > 0 ? $"（落空 {table.MissingKeyCount}：{string.Join(", ", table.MissingKeys)}）" : string.Empty));
        }

        return table;
    }

    /// <summary>按原文解析（不做 IO）。逐站点按 <see cref="Site.Default"/> 兜底。</summary>
    public static SkillInfoTable Parse(string text)
    {
        var table = new SkillInfoTable();
        var values = ProfileFile.Read(text);
        var missing = new List<string>();
        int loaded = 0;

        foreach (Site site in Sites)
        {
            if (values.TryGet(site.Key, out string? raw))
            {
                table._slots[site.Slot - FirstSlot] = ParseProfileInt(raw, site.Default);
                loaded++;
            }
            else
            {
                // 缺键 ⇒ 原版第三参（<c>GetPrivateProfileIntA</c> 的 def）——
                // 263 站点里 260 个是 0、3 个非 0（18301 = 50 · 18359 = 100 · 18360 = 10）。
                table._slots[site.Slot - FirstSlot] = site.Default;
                missing.Add(site.Key);
            }
        }

        table.LoadedKeyCount = loaded;
        table.MissingKeys = missing;
        return table;
    }

    /// <summary>
    /// <b><c>GetPrivateProfileIntA</c> 的等价数值解析</b>（判据 = 本机 kernel32 实测 40 例，
    /// 夹具 <c>%TEMP%\lb_probe_ascii\final.ini</c>）。
    ///
    /// <para><b>与 <c>int.TryParse</c> 不等价的六个反例</b>（实测值 vs TryParse 值）：</para>
    /// <code>
    /// 值          GetPrivateProfileIntA   int.TryParse
    /// "0x1f"      31                     ✗false → 0
    /// "010"       10（十进制！非八进制）   10
    /// "12abc"     12                     ✗false → 0
    /// "9999999999" 1410065407（mod 2^32）  ✗false → 0
    /// "+7"        7                      7
    /// ""          ← 返回第三参（缺键语义）  ✗false → 0
    /// </code>
    ///
    /// <para><b>实测文法（逐条）</b>：</para>
    /// <list type="number">
    /// <item>先<b>去首尾空白</b>；去完是空串 ⇒ 返回 <paramref name="fallback"/>（第三参）。
    ///   ★ 注意与「有值但无数字」不同：<c>"abc"</c> ⇒ <b>0</b>（不是第三参）。</item>
    /// <item>可选 <b>前导 <c>+</c> / <c>-</c></b>（<c>"+7"</c> ⇒ 7、<c>"-5"</c> ⇒ −5）；
    ///   单独一个 <c>+</c>/<c>-</c> ⇒ 0。符号后<b>不允许空白</b>（<c>"+  5"</c> ⇒ 0）。</item>
    /// <item>进制前缀<b>只认小写</b>：<c>0x</c> ⇒ 16 进制、<c>0b</c> ⇒ 2 进制、<c>0o</c> ⇒ 8 进制。
    ///   <b><c>0X</c>/<c>0B</c>/<c>0O</c> 大写一律不认</b>（<c>"0X1f"</c> ⇒ 0，因为当十进制读到 <c>'0'</c>
    ///   就停在 <c>'X'</c>）。<c>"0x"</c> 空前缀 ⇒ 0。</item>
    /// <item><b>没有 C 风格的「前导 0 = 八进制」</b>：<c>"010"</c> ⇒ <b>10</b>（不是 8）、
    ///   <c>"00"</c> ⇒ 0。⇒ 这就是「它<b>不是</b> <c>strtol(base 0)</c>」的直接反证。</item>
    /// <item>逐位累加，<b>遇到第一个非该进制的字符即停</b>（<c>"12abc"</c> ⇒ 12、<c>"0x1G"</c> ⇒ 1、
    ///   <c>"12.9"</c> ⇒ 12、<c>"1_000"</c> ⇒ 1、<c>"45 67"</c> ⇒ 45）。</item>
    /// <item>累加器是 <b>32 位无符号、溢出即回绕</b>，最后按 <c>int32</c> 解释：
    ///   <c>"2147483648"</c> ⇒ −2147483648、<c>"4294967295"</c> ⇒ −1、
    ///   <c>"9999999999"</c> ⇒ 1410065407、<c>"99999999999999999999"</c> ⇒ 1661992959；
    ///   负号在<b>回绕后</b>取补：<c>"-4294967291"</c> ⇒ 5。</item>
    /// </list>
    ///
    /// <para>⇒ 结论：<b>吃 <c>0x</c> 前缀（仅小写）</b>，但<b>不吃</b>前导零八进制、<b>不做</b>
    /// <c>errno</c> 溢出报错。<c>int.TryParse</c> 三条全不满足 ⇒ 本仓自己实现。</para>
    /// </summary>
    private static int ParseProfileInt(string? raw, int fallback)
    {
        if (raw is null)
        {
            return fallback;
        }

        int start = 0;
        int end = raw.Length;
        while (start < end && char.IsWhiteSpace(raw[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(raw[end - 1]))
        {
            end--;
        }

        if (start == end)
        {
            return fallback;
        }

        bool negative = false;
        if (raw[start] is '+' or '-')
        {
            negative = raw[start] == '-';
            start++;
            if (start == end)
            {
                return 0;
            }
        }

        int radix = 10;
        if (end - start >= 2 && raw[start] == '0')
        {
            radix = raw[start + 1] switch
            {
                'x' => 16,
                'b' => 2,
                'o' => 8,
                _ => 10,
            };
            if (radix != 10)
            {
                start += 2;
            }
        }

        uint accumulator = 0;
        for (int index = start; index < end; index++)
        {
            int digit = raw[index] switch
            {
                >= '0' and <= '9' => raw[index] - '0',
                >= 'a' and <= 'f' => raw[index] - 'a' + 10,
                >= 'A' and <= 'F' => raw[index] - 'A' + 10,
                _ => -1,
            };
            if (digit < 0 || digit >= radix)
            {
                break;
            }

            accumulator = unchecked(accumulator * (uint)radix + (uint)digit);
        }

        if (negative)
        {
            accumulator = unchecked(0u - accumulator);
        }

        return unchecked((int)accumulator);
    }

    // ══════════════════════════════════════════════════════════════════
    //  INI 取值 —— 复刻 Win32 profile 读取的三条实测判据
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// <c>[GameServerInfo]</c> 节的最小解析器（本件只有一个节）。
    ///
    /// <para><b>三条实测判据</b>（本机 kernel32 实测，夹具同上）：</para>
    /// <list type="number">
    /// <item>节名与键名都<b>去首尾空白后大小写不敏感</b>比较
    ///   （<c>[ gameserverinfo ]</c> 与 <c>k</c>/<c>K</c> 都命中）。</item>
    /// <item>同键重复 ⇒ <b>先出现的胜</b>（<c>k=9</c> 后跟 <c>k=10</c> ⇒ 9）。</item>
    /// <item>同名节重复出现 ⇒ <b>只读第一段</b>（第一段之后的同名节整段不看）。</item>
    /// <item><c>;</c> 与 <c>#</c> 开头的行都是注释；行内 <c>;</c> 不特殊处理（值侧交给数值解析截断）。</item>
    /// </list>
    /// </summary>
    private sealed class ProfileFile
    {
        /// <summary>节名（原版调用点的第一实参字面量，<c>shard_017.json</c> 键 <c>0x140454cb0</c>）。</summary>
        private const string Section = "GameServerInfo";

        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public static ProfileFile Read(string text)
        {
            var file = new ProfileFile();
            bool inSection = false;
            bool sectionClosed = false;

            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line[0] is ';' or '#')
                {
                    continue;
                }

                if (line[0] == '[')
                {
                    int close = line.IndexOf(']');
                    if (close > 0)
                    {
                        string name = line[1..close].Trim();
                        if (!sectionClosed)
                        {
                            inSection = string.Equals(name, Section, StringComparison.OrdinalIgnoreCase);
                            sectionClosed = inSection;
                        }
                        else
                        {
                            inSection = false;
                        }
                    }

                    continue;
                }

                if (!inSection)
                {
                    continue;
                }

                int separator = line.IndexOf('=');
                if (separator < 1)
                {
                    continue;
                }

                string key = line[..separator].Trim();
                if (key.Length == 0)
                {
                    continue;
                }

                // 先出现的胜（Win32 实测口径）。
                file._values.TryAdd(key, line[(separator + 1)..]);
            }

            return file;
        }

        public bool TryGet(string key, out string? value) => _values.TryGetValue(key, out value);
    }
}
