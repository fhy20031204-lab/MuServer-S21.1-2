using System.Globalization;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 逐职业倍率族 —— class 序号 = 原版 <c>sub_1404B5130</c> 的 <b>case 序</b>（0..15），
/// 是 <see cref="CharacterInfoTable.RateFor"/> 的族选择器。
/// <para>★ 成员顺序/取值 = 伪码 <c>case 0..15</c> 原文抄录：
/// <c>DW / DK / FE / MG / DL / SU / RF / GL / RW / SL / GC / KM / LM / IK / AL / CS</c>
/// （<c>ida_pseudo/GameServer_pseudo/shard_018.json</c> 键 <c>0x1404b5130</c>）。
/// 13 个逐职业循环全部按 <c>for ( x = 0; x &lt; 0x10; ++x )</c> 展开，故 16 列齐；
/// 部署件对 <c>Nova*</c> 三族用了<b>无职业前缀</b>的写法（见 <see cref="NovaDamageConstA"/>），
/// 那不是本族的拼法。</para>
/// </summary>
internal enum CharacterRateFamily
{
    DamageRatePvP = 0,
    DamageRatePvM = 1,
    DamageStuckRate = 2,
    DamageStuckRateWithFenrir = 3,
    NovaDamageConstA = 4,
    NovaDamageConstB = 5,
    NovaDamageConstC = 6,
    ElementalDamageRatePvP = 7,
    ElementalDamageRatePvM = 8,
}

/// <summary>
/// <c>GameServerInfo - Character.dat</c>（键面件记法 785 原始键行 = 783 键 + 2 注释行，文件内 797 条含重复行 /
/// 装载器 491 个整型站点 + 7 个字符串站点 /
/// 展开 1203 槽）的类型化模型。
///
/// <para><b>一手来源</b>：装载器 <c>sub_140446410</c>（<c>ida_pseudo/GameServer_pseudo/shard_016.json</c>
/// 键 <c>0x140446410</c>，164,820 字符）；调用点 = 编排器 <c>sub_14043B140</c>（同 shard 键 <c>0x14043b140</c>）：
/// <c>sub_140446410(a1, "GameServerInfo", ".\\Data\\GameServerInfo - Character.dat")</c>。
/// 主装载序 = <c>sub_14035DF70</c>（<c>shard_014.json</c> 键 <c>0x14035df70</c>）：它把
/// <c>sub_14043B140</c> 排在第 <b>3</b> 位，而 <c>sub_14043F1B0</c>（<c>Skill.dat</c>）排在第 <b>16</b> 位
/// ⇒ <b>Character.dat 先于 Skill.dat 装载</b>（本仓宿主按此相对序接线，见 <c>GameServerHost</c>）。
/// 同一函数还给 <c>WM_COMMAND 0x800A</c> 留了单件重载入口（<c>sub_14043B140</c> 可独立重跑）。</para>
///
/// <para><b>部署件</b>：<c>Data\GameServerInfo - Character.dat</c>，26,243 B，
/// sha256 <c>54e761ea0e5859bcc0cfaddf9f9b797eb67daeb053d0906bc051b5687c476b38</c> ——
/// <c>S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\GameServer\DATA\</c> 与
/// <c>S21\奇迹 S21-1-2\…\MUS2026\SERVER\GameServer\DATA\</c> 两份<b>逐字节全等</b>（<c>cmp</c> + sha256 实测同值）。
/// 实测：1 个节 <c>[GameServerInfo]</c>、<b>797</b> 条 <c>Key = Value</c> 行 —— 其中 783 个不同键、
/// 另有 <c>CSElementalDamageRateToAL</c> 重复 14 次（共 15 行，首现胜 ⇒ 不影响读值）、
/// 再加 2 行 <c>//DarkHorseDecDamageConstA/B</c>（注释掉的键，不计入 797）⇒ 键面记法
/// 「785 原始键行 = 783 键 + 2 注释行」与「797 含重复行」两种计数都成立，本类按<b>键名</b>去重对齐。
/// ASCII + CRLF、全部数值形（含 64 个浮点值，如 <c>0.037</c>）。</para>
///
/// <para><b>槽位面</b>：首槽 <c>a1[16323]</c>（<c>DuelDamageRate</c>）、末槽 <c>a1[17542]</c>
/// （<c>GCElementalDefenseSuccessRateConstA</c>，经 <c>result</c> 回写）；共 <b>1203</b> 个站点
/// = 482 个字面 <c>a1[N]</c> + 1 个 <c>result</c> + 13 个 <c>for(0..0x10)</c> 逐职业循环（208 槽）
/// + 2 个 16×16 矩阵循环（512 槽）。槽区跨 1220 个 dword，其中 <b>17 个空洞</b>：
/// <c>17074</c>（单槽）与 <c>17119..17134</c>（16 槽，<c>GCDefenseSuccessRatePvPConstC</c> 与
/// <c>DWDefenseConstA</c> 之间）—— 伪码里没有对这两个区间的任何写入。</para>
///
/// <para><b>键名拼法（★ 决定一切的一跳）</b>：逐职业键 = <b>职业前缀 + 族名</b>，不是族名 + 后缀。
/// 依据是 <c>sub_14017B850</c>（<c>shard_009.json</c> 键 <c>0x14017b850</c>）= <c>std::string::insert(pos=0, …)</c>，
/// 调用处第二实参恒为 <c>0</c>；矩阵族先用它 <c>insert(0, 职业A)</c>，再用 <c>sub_14017B310</c>（append）拼
/// <c>职业B</c> ⇒ <c>ALDamageRateToDW</c>。⇒ 部署件里 <c>DWDamageRatePvP</c> 一类键与装载器同形，
/// 而 <c>NovaDamageConstA/B/C</c> 三个<b>裸键</b>与装载器拼出的 <c>DWNovaDamageConstA…</c> <b>不同名</b>
/// ⇒ 那三族在部署件上按缺键语义读 <c>"1.0"</c> 的截断值 <b>1</b>（文件里的 20/5/2 实际读不到）。</para>
///
/// <para><b>三种读取语义（逐站点分派，见 <see cref="SiteKind"/>）</b>：</para>
/// <list type="number">
/// <item><b>整型</b>（491 − 7 = 484 个 <c>GetPrivateProfileIntA</c> 站点，含 <c>result</c> 回写）：
///   第三参全为 <b>0</b>，唯 <c>SDRecoveryOnSafeZone</c>（<c>a1[16839]</c>）为 <b>1</b>。</item>
/// <item><b>字符串→atof→float</b>（4 个恢复率族 × 16）：第三参是字符串 <c>"1.0"</c>，
///   <c>atof</c> 后 <c>*(float *)&amp;a1[slot] = v</c> ⇒ 槽里是 <b>float 位型</b>，不是整数。
///   缺键 ⇒ <c>1.0f</c>（位型 <c>0x3F800000</c>）。</item>
/// <item><b>字符串→atof→(int)</b>（<c>NovaDamageConstA/B/C</c> 3 族 × 16）：第三参同样是 <c>"1.0"</c>，
///   但随后 <c>(int)v</c> 截断，且<b>截断值 == 0 时回填</b> <c>27 / 6 / 2</c>
///   （<c>if (!(int)v40) a1[ii + 16727] = 27;</c> 等）—— 这条回填是<b>槽语义</b>的一部分，已复刻。</item>
/// </list>
///
/// <para><b>2026-10-29 消费更新</b>：总 PvP/PvM 倍率、职业倍率和 PvP 对阵矩阵已进入
/// 普通打怪与 CombatPipeline 的伤害路径。剩余常数族仍开放。下面是早期只搜槽号的历史记录，
/// 不能据此声称消费点不存在：全语料
/// （<c>ida_pseudo/GameServer_pseudo/*.json</c>，口径同 <c>Skill.dat</c> 那一轮）扫描结果：</para>
/// <list type="bullet">
/// <item>配置结构体基址 <c>&amp;off_1444C54F0</c> 全文仅 <b>108</b> 处引用，分布在
///   <c>sub_14035D4E0</c>/<c>sub_14035DF70</c>/<c>sub_14035F820</c>（shard_014，均为装载/菜单/路径字符串）
///   与 <c>sub_14031C0E0…sub_1403248B0</c>（shard_013，技能/命令面）。这些引用的槽号/字节偏移全部
///   <b>落在本件区间之外</b>：<c>15485 · 15847 · 16200 · 17584 · 17588 · 17606 · 17610 · 17616 · 17624 ·
///   17672 · 17676 · 17687 · 17691 · 17715 · 17719 · 17954 · 17958 · 17963 · 17967 · 18059 · 18063 · 18067 ·
///   18071</c> 与字节 <c>70288…72324</c> —— 均属 <c>Command.dat</c> / <c>Common.dat</c> / <c>Skill.dat</c> 的槽区。</item>
/// <item>本件槽号字面量（16323..17542）与字节偏移（65292..70168）<b>全库零命中</b>（除装载器自身外）；
///   以 16323..17542 为字面量的其它函数只命中无关结构（如 <c>a1+17176</c> 属 276 B 记录表的字段）。</item>
/// </list>
/// <para>旧结论已订正：IDA 将字段显示成绝对全局名。基址 0x1444C54F0 + 4*slot 可复原
/// dword_1444D542C/5430/545C/549C/54DC；sub_1402BD460 LABEL_414 直接读取这些字段。
/// 复跑脚本见 tools/gs_numeric_consumer_evidence.py；不能把已接的普通倍率扩大成完整战斗公式。</para>
///
/// <para><b><c>GetPrivateProfileIntA</c> 语义</b>：逐条复刻（与 <see cref="SkillInfoTable"/> 同一实现，
/// 判据 = 本机 kernel32 实测 40 例）—— <c>int.TryParse</c> 与它<b>不等价</b>
/// （反例：<c>0x1f</c>/<c>010</c>/<c>12abc</c>/<c>9999999999</c>/<c>+7</c>/空值）。
/// 浮点站点用 <see cref="ParseProfileDouble"/> 复刻 <c>atof</c>（C locale <c>strtod</c>：跳前导空白、
/// 取最长合法数值前缀、失败 0.0）。</para>
/// </summary>
internal sealed class CharacterInfoTable
{
    /// <summary>装载器第一个槽号（<c>a1[16323]</c> = <c>DuelDamageRate</c>）。</summary>
    public const int FirstSlot = 16323;

    /// <summary>装载器最后一个槽号（<c>a1[17542]</c> = <c>GCElementalDefenseSuccessRateConstA</c>，经 <c>result</c> 回写）。</summary>
    public const int LastSlot = 17542;

    /// <summary>站点总数（<b>1203</b> = 482 字面 + 1 <c>result</c> + 13×16 逐职业 + 2×256 矩阵）。</summary>
    public const int SiteCount = 1203;

    /// <summary>字面 <c>a1[N] = GetPrivateProfileIntA(...)</c> 站点数（伪码实测 <b>482</b>）。</summary>
    public const int LiteralSiteCount = 482;

    /// <summary>逐职业循环数（<c>for ( x = 0; x &lt; 0x10; ++x )</c>，伪码实测 <b>13</b>）。</summary>
    public const int PerClassFamilyCount = 13;

    /// <summary>16×16 矩阵循环数（伪码实测 <b>2</b>：<c>DamageRateTo</c> / <c>ElementalDamageRateTo</c>）。</summary>
    public const int MatrixFamilyCount = 2;

    /// <summary>逐职业循环的 class 槽宽（每族 16 槽）。</summary>
    public const int ClassCount = 16;

    /// <summary>槽区跨度（<see cref="LastSlot"/> − <see cref="FirstSlot"/> + 1 = <b>1220</b>）。</summary>
    public const int SpanSlotCount = LastSlot - FirstSlot + 1;

    /// <summary>原版逐职业表 <c>sub_1404B5130</c> 的 case 表，索引 = class 序号。</summary>
    public static readonly string[] ClassSuffixes =
    [
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL", "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS",
    ];

    /// <summary>槽区内的 17 个空洞（伪码无写入）：<c>17074</c> 单槽、<c>17119..17134</c> 十六槽。</summary>
    public static readonly int[] HoleSlots =
    [
        17074,
        17119, 17120, 17121, 17122, 17123, 17124, 17125, 17126,
        17127, 17128, 17129, 17130, 17131, 17132, 17133, 17134,
    ];

    /// <summary><c>1.0f</c> 的 dword 位型（4 个恢复率族的原版第三参 <c>"1.0"</c> 对应值）。</summary>
    private const int FloatOneBits = 0x3F800000;

    /// <summary>1 个站点的读取语义。</summary>
    private enum SiteKind
    {
        /// <summary><c>GetPrivateProfileIntA</c>（第三参 = <see cref="Site.Default"/>）。</summary>
        Int = 0,

        /// <summary><c>GetPrivateProfileStringA(default "1.0")</c> → <c>atof</c> → float 位型写槽。</summary>
        Float = 1,

        /// <summary><c>GetPrivateProfileStringA(default "1.0")</c> → <c>atof</c> → <c>(int)</c>；
        /// 截断值 0 ⇒ 回填 <see cref="Site.Correction"/>。</summary>
        TruncatedStringInt = 2,
    }

    private readonly record struct Site(int Slot, string Key, int Default, SiteKind Kind, int Correction = 0);

    /// <summary>
    /// <b>槽号 → 键名 → 原版第三参</b> 全表（1203 条，按槽号升序）。
    /// <para>★ 这是「原版内存布局」的<b>唯一承载</b>：顺序即 <c>a1</c> 的 dword 顺序，不是字典序。</para>
    /// <para>★ <b>执行序与内存序不同</b>：伪码里 <c>BattleCombatSwitch</c>（槽 <c>16341</c>）是在
    /// <c>16346</c>（<c>MaxMulShielDefenceRate</c>）<b>之后</b>才写的（唯一一处逆序），
    /// 本表仍按槽号排列 —— 两者无依赖，读值不受影响。</para>
    /// <para>★ 空洞见 <see cref="HoleSlots"/>；这些槽号在本表里<b>不存在</b>，<see cref="Get"/> 返回 0。</para>
    /// </summary>
    private static readonly Site[] Sites =
    [
        new(16323, "DuelDamageRate", 0, SiteKind.Int),
        new(16324, "GensDamageRate", 0, SiteKind.Int),
        new(16325, "CustomArenaDamageRate", 0, SiteKind.Int),
        new(16326, "ChaosCastleDamageRate", 0, SiteKind.Int),
        new(16327, "ChaosCastleSurvivalDamageRate", 0, SiteKind.Int),
        new(16328, "IllusionTempleDamageRate", 0, SiteKind.Int),
        new(16329, "CastleSiegeDamageRate1", 0, SiteKind.Int),
        new(16330, "CastleSiegeDamageRate2", 0, SiteKind.Int),
        new(16331, "CastleSiegeDamageRate3", 0, SiteKind.Int),
        new(16332, "DisableAttackSameAlliance", 0, SiteKind.Int),
        new(16333, "DisableAttackSameGuild", 0, SiteKind.Int),
        new(16334, "DisableDisconnectIfReceiveAttack", 0, SiteKind.Int),
        new(16335, "GeneralDamageRatePvP", 0, SiteKind.Int),
        new(16336, "GeneralDamageRatePvM", 0, SiteKind.Int),
        new(16337, "ReflectDamageRatePvP", 0, SiteKind.Int),
        new(16338, "ReflectDamageRatePvM", 0, SiteKind.Int),
        new(16339, "AddDamageSuccessRate", 0, SiteKind.Int),
        new(16340, "SpecialRateLimitSwitch", 0, SiteKind.Int),
        new(16341, "BattleCombatSwitch", 0, SiteKind.Int),
        new(16342, "MaxDamageReductionRate", 0, SiteKind.Int),
        new(16343, "MaxDamageReflectionRate", 0, SiteKind.Int),
        new(16344, "MaxExcellentDamageRate", 0, SiteKind.Int),
        new(16345, "MaxCriticalDamageRate", 0, SiteKind.Int),
        new(16346, "MaxMulShielDefenceRate", 0, SiteKind.Int),
        new(16347, "DWDamageRatePvP", 0, SiteKind.Int),
        new(16348, "DKDamageRatePvP", 0, SiteKind.Int),
        new(16349, "FEDamageRatePvP", 0, SiteKind.Int),
        new(16350, "MGDamageRatePvP", 0, SiteKind.Int),
        new(16351, "DLDamageRatePvP", 0, SiteKind.Int),
        new(16352, "SUDamageRatePvP", 0, SiteKind.Int),
        new(16353, "RFDamageRatePvP", 0, SiteKind.Int),
        new(16354, "GLDamageRatePvP", 0, SiteKind.Int),
        new(16355, "RWDamageRatePvP", 0, SiteKind.Int),
        new(16356, "SLDamageRatePvP", 0, SiteKind.Int),
        new(16357, "GCDamageRatePvP", 0, SiteKind.Int),
        new(16358, "KMDamageRatePvP", 0, SiteKind.Int),
        new(16359, "LMDamageRatePvP", 0, SiteKind.Int),
        new(16360, "IKDamageRatePvP", 0, SiteKind.Int),
        new(16361, "ALDamageRatePvP", 0, SiteKind.Int),
        new(16362, "CSDamageRatePvP", 0, SiteKind.Int),
        new(16363, "DWDamageRatePvM", 0, SiteKind.Int),
        new(16364, "DKDamageRatePvM", 0, SiteKind.Int),
        new(16365, "FEDamageRatePvM", 0, SiteKind.Int),
        new(16366, "MGDamageRatePvM", 0, SiteKind.Int),
        new(16367, "DLDamageRatePvM", 0, SiteKind.Int),
        new(16368, "SUDamageRatePvM", 0, SiteKind.Int),
        new(16369, "RFDamageRatePvM", 0, SiteKind.Int),
        new(16370, "GLDamageRatePvM", 0, SiteKind.Int),
        new(16371, "RWDamageRatePvM", 0, SiteKind.Int),
        new(16372, "SLDamageRatePvM", 0, SiteKind.Int),
        new(16373, "GCDamageRatePvM", 0, SiteKind.Int),
        new(16374, "KMDamageRatePvM", 0, SiteKind.Int),
        new(16375, "LMDamageRatePvM", 0, SiteKind.Int),
        new(16376, "IKDamageRatePvM", 0, SiteKind.Int),
        new(16377, "ALDamageRatePvM", 0, SiteKind.Int),
        new(16378, "CSDamageRatePvM", 0, SiteKind.Int),
        new(16379, "DWDamageRateToDW", 0, SiteKind.Int),
        new(16380, "DWDamageRateToDK", 0, SiteKind.Int),
        new(16381, "DWDamageRateToFE", 0, SiteKind.Int),
        new(16382, "DWDamageRateToMG", 0, SiteKind.Int),
        new(16383, "DWDamageRateToDL", 0, SiteKind.Int),
        new(16384, "DWDamageRateToSU", 0, SiteKind.Int),
        new(16385, "DWDamageRateToRF", 0, SiteKind.Int),
        new(16386, "DWDamageRateToGL", 0, SiteKind.Int),
        new(16387, "DWDamageRateToRW", 0, SiteKind.Int),
        new(16388, "DWDamageRateToSL", 0, SiteKind.Int),
        new(16389, "DWDamageRateToGC", 0, SiteKind.Int),
        new(16390, "DWDamageRateToKM", 0, SiteKind.Int),
        new(16391, "DWDamageRateToLM", 0, SiteKind.Int),
        new(16392, "DWDamageRateToIK", 0, SiteKind.Int),
        new(16393, "DWDamageRateToAL", 0, SiteKind.Int),
        new(16394, "DWDamageRateToCS", 0, SiteKind.Int),
        new(16395, "DKDamageRateToDW", 0, SiteKind.Int),
        new(16396, "DKDamageRateToDK", 0, SiteKind.Int),
        new(16397, "DKDamageRateToFE", 0, SiteKind.Int),
        new(16398, "DKDamageRateToMG", 0, SiteKind.Int),
        new(16399, "DKDamageRateToDL", 0, SiteKind.Int),
        new(16400, "DKDamageRateToSU", 0, SiteKind.Int),
        new(16401, "DKDamageRateToRF", 0, SiteKind.Int),
        new(16402, "DKDamageRateToGL", 0, SiteKind.Int),
        new(16403, "DKDamageRateToRW", 0, SiteKind.Int),
        new(16404, "DKDamageRateToSL", 0, SiteKind.Int),
        new(16405, "DKDamageRateToGC", 0, SiteKind.Int),
        new(16406, "DKDamageRateToKM", 0, SiteKind.Int),
        new(16407, "DKDamageRateToLM", 0, SiteKind.Int),
        new(16408, "DKDamageRateToIK", 0, SiteKind.Int),
        new(16409, "DKDamageRateToAL", 0, SiteKind.Int),
        new(16410, "DKDamageRateToCS", 0, SiteKind.Int),
        new(16411, "FEDamageRateToDW", 0, SiteKind.Int),
        new(16412, "FEDamageRateToDK", 0, SiteKind.Int),
        new(16413, "FEDamageRateToFE", 0, SiteKind.Int),
        new(16414, "FEDamageRateToMG", 0, SiteKind.Int),
        new(16415, "FEDamageRateToDL", 0, SiteKind.Int),
        new(16416, "FEDamageRateToSU", 0, SiteKind.Int),
        new(16417, "FEDamageRateToRF", 0, SiteKind.Int),
        new(16418, "FEDamageRateToGL", 0, SiteKind.Int),
        new(16419, "FEDamageRateToRW", 0, SiteKind.Int),
        new(16420, "FEDamageRateToSL", 0, SiteKind.Int),
        new(16421, "FEDamageRateToGC", 0, SiteKind.Int),
        new(16422, "FEDamageRateToKM", 0, SiteKind.Int),
        new(16423, "FEDamageRateToLM", 0, SiteKind.Int),
        new(16424, "FEDamageRateToIK", 0, SiteKind.Int),
        new(16425, "FEDamageRateToAL", 0, SiteKind.Int),
        new(16426, "FEDamageRateToCS", 0, SiteKind.Int),
        new(16427, "MGDamageRateToDW", 0, SiteKind.Int),
        new(16428, "MGDamageRateToDK", 0, SiteKind.Int),
        new(16429, "MGDamageRateToFE", 0, SiteKind.Int),
        new(16430, "MGDamageRateToMG", 0, SiteKind.Int),
        new(16431, "MGDamageRateToDL", 0, SiteKind.Int),
        new(16432, "MGDamageRateToSU", 0, SiteKind.Int),
        new(16433, "MGDamageRateToRF", 0, SiteKind.Int),
        new(16434, "MGDamageRateToGL", 0, SiteKind.Int),
        new(16435, "MGDamageRateToRW", 0, SiteKind.Int),
        new(16436, "MGDamageRateToSL", 0, SiteKind.Int),
        new(16437, "MGDamageRateToGC", 0, SiteKind.Int),
        new(16438, "MGDamageRateToKM", 0, SiteKind.Int),
        new(16439, "MGDamageRateToLM", 0, SiteKind.Int),
        new(16440, "MGDamageRateToIK", 0, SiteKind.Int),
        new(16441, "MGDamageRateToAL", 0, SiteKind.Int),
        new(16442, "MGDamageRateToCS", 0, SiteKind.Int),
        new(16443, "DLDamageRateToDW", 0, SiteKind.Int),
        new(16444, "DLDamageRateToDK", 0, SiteKind.Int),
        new(16445, "DLDamageRateToFE", 0, SiteKind.Int),
        new(16446, "DLDamageRateToMG", 0, SiteKind.Int),
        new(16447, "DLDamageRateToDL", 0, SiteKind.Int),
        new(16448, "DLDamageRateToSU", 0, SiteKind.Int),
        new(16449, "DLDamageRateToRF", 0, SiteKind.Int),
        new(16450, "DLDamageRateToGL", 0, SiteKind.Int),
        new(16451, "DLDamageRateToRW", 0, SiteKind.Int),
        new(16452, "DLDamageRateToSL", 0, SiteKind.Int),
        new(16453, "DLDamageRateToGC", 0, SiteKind.Int),
        new(16454, "DLDamageRateToKM", 0, SiteKind.Int),
        new(16455, "DLDamageRateToLM", 0, SiteKind.Int),
        new(16456, "DLDamageRateToIK", 0, SiteKind.Int),
        new(16457, "DLDamageRateToAL", 0, SiteKind.Int),
        new(16458, "DLDamageRateToCS", 0, SiteKind.Int),
        new(16459, "SUDamageRateToDW", 0, SiteKind.Int),
        new(16460, "SUDamageRateToDK", 0, SiteKind.Int),
        new(16461, "SUDamageRateToFE", 0, SiteKind.Int),
        new(16462, "SUDamageRateToMG", 0, SiteKind.Int),
        new(16463, "SUDamageRateToDL", 0, SiteKind.Int),
        new(16464, "SUDamageRateToSU", 0, SiteKind.Int),
        new(16465, "SUDamageRateToRF", 0, SiteKind.Int),
        new(16466, "SUDamageRateToGL", 0, SiteKind.Int),
        new(16467, "SUDamageRateToRW", 0, SiteKind.Int),
        new(16468, "SUDamageRateToSL", 0, SiteKind.Int),
        new(16469, "SUDamageRateToGC", 0, SiteKind.Int),
        new(16470, "SUDamageRateToKM", 0, SiteKind.Int),
        new(16471, "SUDamageRateToLM", 0, SiteKind.Int),
        new(16472, "SUDamageRateToIK", 0, SiteKind.Int),
        new(16473, "SUDamageRateToAL", 0, SiteKind.Int),
        new(16474, "SUDamageRateToCS", 0, SiteKind.Int),
        new(16475, "RFDamageRateToDW", 0, SiteKind.Int),
        new(16476, "RFDamageRateToDK", 0, SiteKind.Int),
        new(16477, "RFDamageRateToFE", 0, SiteKind.Int),
        new(16478, "RFDamageRateToMG", 0, SiteKind.Int),
        new(16479, "RFDamageRateToDL", 0, SiteKind.Int),
        new(16480, "RFDamageRateToSU", 0, SiteKind.Int),
        new(16481, "RFDamageRateToRF", 0, SiteKind.Int),
        new(16482, "RFDamageRateToGL", 0, SiteKind.Int),
        new(16483, "RFDamageRateToRW", 0, SiteKind.Int),
        new(16484, "RFDamageRateToSL", 0, SiteKind.Int),
        new(16485, "RFDamageRateToGC", 0, SiteKind.Int),
        new(16486, "RFDamageRateToKM", 0, SiteKind.Int),
        new(16487, "RFDamageRateToLM", 0, SiteKind.Int),
        new(16488, "RFDamageRateToIK", 0, SiteKind.Int),
        new(16489, "RFDamageRateToAL", 0, SiteKind.Int),
        new(16490, "RFDamageRateToCS", 0, SiteKind.Int),
        new(16491, "GLDamageRateToDW", 0, SiteKind.Int),
        new(16492, "GLDamageRateToDK", 0, SiteKind.Int),
        new(16493, "GLDamageRateToFE", 0, SiteKind.Int),
        new(16494, "GLDamageRateToMG", 0, SiteKind.Int),
        new(16495, "GLDamageRateToDL", 0, SiteKind.Int),
        new(16496, "GLDamageRateToSU", 0, SiteKind.Int),
        new(16497, "GLDamageRateToRF", 0, SiteKind.Int),
        new(16498, "GLDamageRateToGL", 0, SiteKind.Int),
        new(16499, "GLDamageRateToRW", 0, SiteKind.Int),
        new(16500, "GLDamageRateToSL", 0, SiteKind.Int),
        new(16501, "GLDamageRateToGC", 0, SiteKind.Int),
        new(16502, "GLDamageRateToKM", 0, SiteKind.Int),
        new(16503, "GLDamageRateToLM", 0, SiteKind.Int),
        new(16504, "GLDamageRateToIK", 0, SiteKind.Int),
        new(16505, "GLDamageRateToAL", 0, SiteKind.Int),
        new(16506, "GLDamageRateToCS", 0, SiteKind.Int),
        new(16507, "RWDamageRateToDW", 0, SiteKind.Int),
        new(16508, "RWDamageRateToDK", 0, SiteKind.Int),
        new(16509, "RWDamageRateToFE", 0, SiteKind.Int),
        new(16510, "RWDamageRateToMG", 0, SiteKind.Int),
        new(16511, "RWDamageRateToDL", 0, SiteKind.Int),
        new(16512, "RWDamageRateToSU", 0, SiteKind.Int),
        new(16513, "RWDamageRateToRF", 0, SiteKind.Int),
        new(16514, "RWDamageRateToGL", 0, SiteKind.Int),
        new(16515, "RWDamageRateToRW", 0, SiteKind.Int),
        new(16516, "RWDamageRateToSL", 0, SiteKind.Int),
        new(16517, "RWDamageRateToGC", 0, SiteKind.Int),
        new(16518, "RWDamageRateToKM", 0, SiteKind.Int),
        new(16519, "RWDamageRateToLM", 0, SiteKind.Int),
        new(16520, "RWDamageRateToIK", 0, SiteKind.Int),
        new(16521, "RWDamageRateToAL", 0, SiteKind.Int),
        new(16522, "RWDamageRateToCS", 0, SiteKind.Int),
        new(16523, "SLDamageRateToDW", 0, SiteKind.Int),
        new(16524, "SLDamageRateToDK", 0, SiteKind.Int),
        new(16525, "SLDamageRateToFE", 0, SiteKind.Int),
        new(16526, "SLDamageRateToMG", 0, SiteKind.Int),
        new(16527, "SLDamageRateToDL", 0, SiteKind.Int),
        new(16528, "SLDamageRateToSU", 0, SiteKind.Int),
        new(16529, "SLDamageRateToRF", 0, SiteKind.Int),
        new(16530, "SLDamageRateToGL", 0, SiteKind.Int),
        new(16531, "SLDamageRateToRW", 0, SiteKind.Int),
        new(16532, "SLDamageRateToSL", 0, SiteKind.Int),
        new(16533, "SLDamageRateToGC", 0, SiteKind.Int),
        new(16534, "SLDamageRateToKM", 0, SiteKind.Int),
        new(16535, "SLDamageRateToLM", 0, SiteKind.Int),
        new(16536, "SLDamageRateToIK", 0, SiteKind.Int),
        new(16537, "SLDamageRateToAL", 0, SiteKind.Int),
        new(16538, "SLDamageRateToCS", 0, SiteKind.Int),
        new(16539, "GCDamageRateToDW", 0, SiteKind.Int),
        new(16540, "GCDamageRateToDK", 0, SiteKind.Int),
        new(16541, "GCDamageRateToFE", 0, SiteKind.Int),
        new(16542, "GCDamageRateToMG", 0, SiteKind.Int),
        new(16543, "GCDamageRateToDL", 0, SiteKind.Int),
        new(16544, "GCDamageRateToSU", 0, SiteKind.Int),
        new(16545, "GCDamageRateToRF", 0, SiteKind.Int),
        new(16546, "GCDamageRateToGL", 0, SiteKind.Int),
        new(16547, "GCDamageRateToRW", 0, SiteKind.Int),
        new(16548, "GCDamageRateToSL", 0, SiteKind.Int),
        new(16549, "GCDamageRateToGC", 0, SiteKind.Int),
        new(16550, "GCDamageRateToKM", 0, SiteKind.Int),
        new(16551, "GCDamageRateToLM", 0, SiteKind.Int),
        new(16552, "GCDamageRateToIK", 0, SiteKind.Int),
        new(16553, "GCDamageRateToAL", 0, SiteKind.Int),
        new(16554, "GCDamageRateToCS", 0, SiteKind.Int),
        new(16555, "KMDamageRateToDW", 0, SiteKind.Int),
        new(16556, "KMDamageRateToDK", 0, SiteKind.Int),
        new(16557, "KMDamageRateToFE", 0, SiteKind.Int),
        new(16558, "KMDamageRateToMG", 0, SiteKind.Int),
        new(16559, "KMDamageRateToDL", 0, SiteKind.Int),
        new(16560, "KMDamageRateToSU", 0, SiteKind.Int),
        new(16561, "KMDamageRateToRF", 0, SiteKind.Int),
        new(16562, "KMDamageRateToGL", 0, SiteKind.Int),
        new(16563, "KMDamageRateToRW", 0, SiteKind.Int),
        new(16564, "KMDamageRateToSL", 0, SiteKind.Int),
        new(16565, "KMDamageRateToGC", 0, SiteKind.Int),
        new(16566, "KMDamageRateToKM", 0, SiteKind.Int),
        new(16567, "KMDamageRateToLM", 0, SiteKind.Int),
        new(16568, "KMDamageRateToIK", 0, SiteKind.Int),
        new(16569, "KMDamageRateToAL", 0, SiteKind.Int),
        new(16570, "KMDamageRateToCS", 0, SiteKind.Int),
        new(16571, "LMDamageRateToDW", 0, SiteKind.Int),
        new(16572, "LMDamageRateToDK", 0, SiteKind.Int),
        new(16573, "LMDamageRateToFE", 0, SiteKind.Int),
        new(16574, "LMDamageRateToMG", 0, SiteKind.Int),
        new(16575, "LMDamageRateToDL", 0, SiteKind.Int),
        new(16576, "LMDamageRateToSU", 0, SiteKind.Int),
        new(16577, "LMDamageRateToRF", 0, SiteKind.Int),
        new(16578, "LMDamageRateToGL", 0, SiteKind.Int),
        new(16579, "LMDamageRateToRW", 0, SiteKind.Int),
        new(16580, "LMDamageRateToSL", 0, SiteKind.Int),
        new(16581, "LMDamageRateToGC", 0, SiteKind.Int),
        new(16582, "LMDamageRateToKM", 0, SiteKind.Int),
        new(16583, "LMDamageRateToLM", 0, SiteKind.Int),
        new(16584, "LMDamageRateToIK", 0, SiteKind.Int),
        new(16585, "LMDamageRateToAL", 0, SiteKind.Int),
        new(16586, "LMDamageRateToCS", 0, SiteKind.Int),
        new(16587, "IKDamageRateToDW", 0, SiteKind.Int),
        new(16588, "IKDamageRateToDK", 0, SiteKind.Int),
        new(16589, "IKDamageRateToFE", 0, SiteKind.Int),
        new(16590, "IKDamageRateToMG", 0, SiteKind.Int),
        new(16591, "IKDamageRateToDL", 0, SiteKind.Int),
        new(16592, "IKDamageRateToSU", 0, SiteKind.Int),
        new(16593, "IKDamageRateToRF", 0, SiteKind.Int),
        new(16594, "IKDamageRateToGL", 0, SiteKind.Int),
        new(16595, "IKDamageRateToRW", 0, SiteKind.Int),
        new(16596, "IKDamageRateToSL", 0, SiteKind.Int),
        new(16597, "IKDamageRateToGC", 0, SiteKind.Int),
        new(16598, "IKDamageRateToKM", 0, SiteKind.Int),
        new(16599, "IKDamageRateToLM", 0, SiteKind.Int),
        new(16600, "IKDamageRateToIK", 0, SiteKind.Int),
        new(16601, "IKDamageRateToAL", 0, SiteKind.Int),
        new(16602, "IKDamageRateToCS", 0, SiteKind.Int),
        new(16603, "ALDamageRateToDW", 0, SiteKind.Int),
        new(16604, "ALDamageRateToDK", 0, SiteKind.Int),
        new(16605, "ALDamageRateToFE", 0, SiteKind.Int),
        new(16606, "ALDamageRateToMG", 0, SiteKind.Int),
        new(16607, "ALDamageRateToDL", 0, SiteKind.Int),
        new(16608, "ALDamageRateToSU", 0, SiteKind.Int),
        new(16609, "ALDamageRateToRF", 0, SiteKind.Int),
        new(16610, "ALDamageRateToGL", 0, SiteKind.Int),
        new(16611, "ALDamageRateToRW", 0, SiteKind.Int),
        new(16612, "ALDamageRateToSL", 0, SiteKind.Int),
        new(16613, "ALDamageRateToGC", 0, SiteKind.Int),
        new(16614, "ALDamageRateToKM", 0, SiteKind.Int),
        new(16615, "ALDamageRateToLM", 0, SiteKind.Int),
        new(16616, "ALDamageRateToIK", 0, SiteKind.Int),
        new(16617, "ALDamageRateToAL", 0, SiteKind.Int),
        new(16618, "ALDamageRateToCS", 0, SiteKind.Int),
        new(16619, "CSDamageRateToDW", 0, SiteKind.Int),
        new(16620, "CSDamageRateToDK", 0, SiteKind.Int),
        new(16621, "CSDamageRateToFE", 0, SiteKind.Int),
        new(16622, "CSDamageRateToMG", 0, SiteKind.Int),
        new(16623, "CSDamageRateToDL", 0, SiteKind.Int),
        new(16624, "CSDamageRateToSU", 0, SiteKind.Int),
        new(16625, "CSDamageRateToRF", 0, SiteKind.Int),
        new(16626, "CSDamageRateToGL", 0, SiteKind.Int),
        new(16627, "CSDamageRateToRW", 0, SiteKind.Int),
        new(16628, "CSDamageRateToSL", 0, SiteKind.Int),
        new(16629, "CSDamageRateToGC", 0, SiteKind.Int),
        new(16630, "CSDamageRateToKM", 0, SiteKind.Int),
        new(16631, "CSDamageRateToLM", 0, SiteKind.Int),
        new(16632, "CSDamageRateToIK", 0, SiteKind.Int),
        new(16633, "CSDamageRateToAL", 0, SiteKind.Int),
        new(16634, "CSDamageRateToCS", 0, SiteKind.Int),
        new(16635, "DWDamageStuckRate", 0, SiteKind.Int),
        new(16636, "DKDamageStuckRate", 0, SiteKind.Int),
        new(16637, "FEDamageStuckRate", 0, SiteKind.Int),
        new(16638, "MGDamageStuckRate", 0, SiteKind.Int),
        new(16639, "DLDamageStuckRate", 0, SiteKind.Int),
        new(16640, "SUDamageStuckRate", 0, SiteKind.Int),
        new(16641, "RFDamageStuckRate", 0, SiteKind.Int),
        new(16642, "GLDamageStuckRate", 0, SiteKind.Int),
        new(16643, "RWDamageStuckRate", 0, SiteKind.Int),
        new(16644, "SLDamageStuckRate", 0, SiteKind.Int),
        new(16645, "GCDamageStuckRate", 0, SiteKind.Int),
        new(16646, "KMDamageStuckRate", 0, SiteKind.Int),
        new(16647, "LMDamageStuckRate", 0, SiteKind.Int),
        new(16648, "IKDamageStuckRate", 0, SiteKind.Int),
        new(16649, "ALDamageStuckRate", 0, SiteKind.Int),
        new(16650, "CSDamageStuckRate", 0, SiteKind.Int),
        new(16651, "DWDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16652, "DKDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16653, "FEDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16654, "MGDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16655, "DLDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16656, "SUDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16657, "RFDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16658, "GLDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16659, "RWDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16660, "SLDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16661, "GCDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16662, "KMDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16663, "LMDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16664, "IKDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16665, "ALDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16666, "CSDamageStuckRateWithFenrir", 0, SiteKind.Int),
        new(16667, "DKDamageMultiplierConstA", 0, SiteKind.Int),
        new(16668, "DLDamageMultiplierConstA", 0, SiteKind.Int),
        new(16669, "RFDamageMultiplierConstA", 0, SiteKind.Int),
        new(16670, "RFDamageMultiplierConstB", 0, SiteKind.Int),
        new(16671, "RFDamageMultiplierConstC", 0, SiteKind.Int),
        new(16672, "GLDamageMultiplierConstA", 0, SiteKind.Int),
        new(16673, "GLDamageMultiplierConstB", 0, SiteKind.Int),
        new(16674, "SLDamageMultiplierConstA", 0, SiteKind.Int),
        new(16675, "SLDamageMultiplierConstB", 0, SiteKind.Int),
        new(16676, "DKDamageMultiplierMaxRate", 0, SiteKind.Int),
        new(16677, "DLDamageMultiplierMaxRate", 0, SiteKind.Int),
        new(16678, "RFDamageMultiplierMaxRate", 0, SiteKind.Int),
        new(16679, "GLDamageMultiplierMaxRate", 0, SiteKind.Int),
        new(16680, "SLDamageMultiplierMaxRate", 0, SiteKind.Int),
        new(16681, "DarkSpiritRangeAttackRate", 0, SiteKind.Int),
        new(16682, "DarkSpiritCriticalDamageRate", 0, SiteKind.Int),
        new(16683, "DarkSpiritExcellentDamageRate", 0, SiteKind.Int),
        new(16684, "DarkSpiritAttackDamageMinConstA", 0, SiteKind.Int),
        new(16685, "DarkSpiritAttackDamageMinConstB", 0, SiteKind.Int),
        new(16686, "DarkSpiritAttackDamageMinConstC", 0, SiteKind.Int),
        new(16687, "DarkSpiritAttackDamageMaxConstA", 0, SiteKind.Int),
        new(16688, "DarkSpiritAttackDamageMaxConstB", 0, SiteKind.Int),
        new(16689, "DarkSpiritAttackDamageMaxConstC", 0, SiteKind.Int),
        new(16690, "DarkSpiritAttackSpeedConstA", 0, SiteKind.Int),
        new(16691, "DarkSpiritAttackSpeedConstB", 0, SiteKind.Int),
        new(16692, "DarkSpiritAttackSpeedConstC", 0, SiteKind.Int),
        new(16693, "DarkSpiritAttackSpeedConstD", 0, SiteKind.Int),
        new(16694, "DarkSpiritAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16695, "DarkSpiritAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16696, "DarkSpiritAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16697, "MuunRangeAttackRate", 0, SiteKind.Int),
        new(16698, "MuunCriticalDamageRate", 0, SiteKind.Int),
        new(16699, "MuunExcellentDamageRate", 0, SiteKind.Int),
        new(16700, "MuunAttackSpeedConstA", 0, SiteKind.Int),
        new(16701, "MuunAttackSpeedConstB", 0, SiteKind.Int),
        new(16702, "MuunAttackSpeedConstC", 0, SiteKind.Int),
        new(16703, "MuunAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16704, "MuunAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16705, "MuunAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16706, "SatanIncDamageConstA", 0, SiteKind.Int),
        new(16707, "DinorantIncDamageConstA", 0, SiteKind.Int),
        new(16708, "BlackFenrirIncDamageConstA", 0, SiteKind.Int),
        new(16709, "DemonIncDamageConstA", 0, SiteKind.Int),
        new(16710, "SkeletonIncDamageConstA", 0, SiteKind.Int),
        new(16711, "AngelDecDamageConstA", 0, SiteKind.Int),
        new(16712, "DinorantDecDamageConstA", 0, SiteKind.Int),
        new(16713, "DinorantDecDamageConstB", 0, SiteKind.Int),
        new(16714, "DarkHorseDecDamageConstA", 0, SiteKind.Int),
        new(16715, "DarkHorseDecDamageConstB", 0, SiteKind.Int),
        new(16716, "BlueFenrirDecDamageConstA", 0, SiteKind.Int),
        new(16717, "MariaDecDamageConstA", 0, SiteKind.Int),
        new(16718, "ComboDamageConstA", 0, SiteKind.Int),
        new(16719, "ComboDamageConstB", 0, SiteKind.Int),
        new(16720, "EarthquakeDamageConstA", 0, SiteKind.Int),
        new(16721, "EarthquakeDamageConstB", 0, SiteKind.Int),
        new(16722, "EarthquakeDamageConstC", 0, SiteKind.Int),
        new(16723, "ElectricSparkDamageConstA", 0, SiteKind.Int),
        new(16724, "ElectricSparkDamageConstB", 0, SiteKind.Int),
        new(16725, "DLSkillDamageConstA", 0, SiteKind.Int),
        new(16726, "DLSkillDamageConstB", 0, SiteKind.Int),
        new(16727, "DWNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16728, "DKNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16729, "FENovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16730, "MGNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16731, "DLNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16732, "SUNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16733, "RFNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16734, "GLNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16735, "RWNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16736, "SLNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16737, "GCNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16738, "KMNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16739, "LMNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16740, "IKNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16741, "ALNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16742, "CSNovaDamageConstA", 1, SiteKind.TruncatedStringInt, 27),
        new(16743, "DWNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16744, "DKNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16745, "FENovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16746, "MGNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16747, "DLNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16748, "SUNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16749, "RFNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16750, "GLNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16751, "RWNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16752, "SLNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16753, "GCNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16754, "KMNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16755, "LMNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16756, "IKNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16757, "ALNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16758, "CSNovaDamageConstB", 1, SiteKind.TruncatedStringInt, 6),
        new(16759, "DWNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16760, "DKNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16761, "FENovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16762, "MGNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16763, "DLNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16764, "SUNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16765, "RFNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16766, "GLNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16767, "RWNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16768, "SLNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16769, "GCNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16770, "KMNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16771, "LMNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16772, "IKNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16773, "ALNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16774, "CSNovaDamageConstC", 1, SiteKind.TruncatedStringInt, 2),
        new(16775, "DWHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16776, "DKHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16777, "FEHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16778, "MGHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16779, "DLHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16780, "SUHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16781, "RFHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16782, "GLHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16783, "RWHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16784, "SLHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16785, "GCHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16786, "KMHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16787, "LMHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16788, "IKHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16789, "ALHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16790, "CSHPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16791, "DWMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16792, "DKMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16793, "FEMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16794, "MGMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16795, "DLMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16796, "SUMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16797, "RFMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16798, "GLMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16799, "RWMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16800, "SLMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16801, "GCMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16802, "KMMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16803, "LMMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16804, "IKMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16805, "ALMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16806, "CSMPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16807, "DWBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16808, "DKBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16809, "FEBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16810, "MGBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16811, "DLBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16812, "SUBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16813, "RFBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16814, "GLBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16815, "RWBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16816, "SLBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16817, "GCBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16818, "KMBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16819, "LMBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16820, "IKBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16821, "ALBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16822, "CSBPRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16823, "DWSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16824, "DKSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16825, "FESDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16826, "MGSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16827, "DLSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16828, "SUSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16829, "RFSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16830, "GLSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16831, "RWSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16832, "SLSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16833, "GCSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16834, "KMSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16835, "LMSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16836, "IKSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16837, "ALSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16838, "CSSDRecoveryRate", FloatOneBits, SiteKind.Float),
        new(16839, "SDRecoveryOnSafeZone", 1, SiteKind.Int),
        new(16840, "DWPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16841, "DWPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16842, "DWPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16843, "DWPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16844, "DKPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16845, "DKPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16846, "DKPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16847, "DKPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16848, "FEPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16849, "FEPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16850, "FEPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16851, "FEPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16852, "MGPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16853, "MGPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16854, "MGPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16855, "MGPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16856, "DLPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16857, "DLPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16858, "DLPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16859, "DLPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16860, "DLPlasmaStormDamageConstE", 0, SiteKind.Int),
        new(16861, "SUPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16862, "SUPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16863, "SUPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16864, "SUPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16865, "RFPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16866, "RFPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16867, "RFPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16868, "RFPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16869, "GLPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16870, "GLPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16871, "GLPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16872, "GLPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16873, "RWPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16874, "RWPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16875, "RWPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16876, "RWPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16877, "SLPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16878, "SLPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16879, "SLPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16880, "SLPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16881, "GCPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16882, "GCPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16883, "GCPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16884, "GCPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16885, "LMPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16886, "LMPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16887, "LMPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16888, "LMPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16889, "KMPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16890, "KMPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16891, "KMPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16892, "KMPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16893, "IKPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16894, "IKPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16895, "IKPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16896, "IKPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16897, "ALPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16898, "ALPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16899, "ALPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16900, "ALPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16901, "CSPlasmaStormDamageConstA", 0, SiteKind.Int),
        new(16902, "CSPlasmaStormDamageConstB", 0, SiteKind.Int),
        new(16903, "CSPlasmaStormDamageConstC", 0, SiteKind.Int),
        new(16904, "CSPlasmaStormDamageConstD", 0, SiteKind.Int),
        new(16905, "DWPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16906, "DWPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16907, "DWMagicDamageMinConstA", 0, SiteKind.Int),
        new(16908, "DWMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16909, "DKPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16910, "DKPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16911, "DKMagicDamageMinConstA", 0, SiteKind.Int),
        new(16912, "DKMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16913, "FEPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16914, "FEPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16915, "FEPhysiDamageMinBowConstA", 0, SiteKind.Int),
        new(16916, "FEPhysiDamageMinBowConstB", 0, SiteKind.Int),
        new(16917, "FEPhysiDamageMaxBowConstA", 0, SiteKind.Int),
        new(16918, "FEPhysiDamageMaxBowConstB", 0, SiteKind.Int),
        new(16919, "FEMagicDamageMinConstA", 0, SiteKind.Int),
        new(16920, "FEMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16921, "MGPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16922, "MGPhysiDamageMinConstB", 0, SiteKind.Int),
        new(16923, "MGPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16924, "MGPhysiDamageMaxConstB", 0, SiteKind.Int),
        new(16925, "MGMagicDamageMinConstA", 0, SiteKind.Int),
        new(16926, "MGMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16927, "DLPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16928, "DLPhysiDamageMinConstB", 0, SiteKind.Int),
        new(16929, "DLPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16930, "DLPhysiDamageMaxConstB", 0, SiteKind.Int),
        new(16931, "DLMagicDamageMinConstA", 0, SiteKind.Int),
        new(16932, "DLMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16933, "SUPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16934, "SUPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16935, "SUMagicDamageMinConstA", 0, SiteKind.Int),
        new(16936, "SUMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16937, "RFPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16938, "RFPhysiDamageMinConstB", 0, SiteKind.Int),
        new(16939, "RFPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16940, "RFPhysiDamageMaxConstB", 0, SiteKind.Int),
        new(16941, "RFMagicDamageMinConstA", 0, SiteKind.Int),
        new(16942, "RFMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16943, "GLPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16944, "GLPhysiDamageMinConstB", 0, SiteKind.Int),
        new(16945, "GLPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16946, "GLPhysiDamageMaxConstB", 0, SiteKind.Int),
        new(16947, "GLMagicDamageMinConstA", 0, SiteKind.Int),
        new(16948, "GLMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16949, "RWPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16950, "RWPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16951, "RWMagicDamageMinConstA", 0, SiteKind.Int),
        new(16952, "RWMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16953, "SLPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16954, "SLPhysiDamageMinConstB", 0, SiteKind.Int),
        new(16955, "SLPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16956, "SLPhysiDamageMaxConstB", 0, SiteKind.Int),
        new(16957, "SLMagicDamageMinConstA", 0, SiteKind.Int),
        new(16958, "SLMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16959, "GCPhysiDamageMinConstA", 0, SiteKind.Int),
        new(16960, "GCPhysiDamageMaxConstA", 0, SiteKind.Int),
        new(16961, "GCMagicDamageMinConstA", 0, SiteKind.Int),
        new(16962, "GCMagicDamageMaxConstA", 0, SiteKind.Int),
        new(16963, "DWAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16964, "DWAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16965, "DWAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16966, "DWAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16967, "DKAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16968, "DKAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16969, "DKAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16970, "DKAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16971, "FEAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16972, "FEAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16973, "FEAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16974, "FEAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16975, "MGAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16976, "MGAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16977, "MGAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16978, "MGAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16979, "DLAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16980, "DLAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16981, "DLAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16982, "DLAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16983, "DLAttackSuccessRateConstE", 0, SiteKind.Int),
        new(16984, "SUAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16985, "SUAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16986, "SUAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16987, "SUAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16988, "RFAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16989, "RFAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16990, "RFAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16991, "RFAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16992, "GLAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16993, "GLAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16994, "GLAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16995, "GLAttackSuccessRateConstD", 0, SiteKind.Int),
        new(16996, "RWAttackSuccessRateConstA", 0, SiteKind.Int),
        new(16997, "RWAttackSuccessRateConstB", 0, SiteKind.Int),
        new(16998, "RWAttackSuccessRateConstC", 0, SiteKind.Int),
        new(16999, "RWAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17000, "SLAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17001, "SLAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17002, "SLAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17003, "SLAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17004, "GCAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17005, "GCAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17006, "GCAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17007, "GCAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17008, "DWAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17009, "DWAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17010, "DWAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17011, "DWAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17012, "DKAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17013, "DKAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17014, "DKAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17015, "DKAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17016, "FEAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17017, "FEAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17018, "FEAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17019, "FEAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17020, "MGAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17021, "MGAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17022, "MGAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17023, "MGAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17024, "DLAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17025, "DLAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17026, "DLAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17027, "DLAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17028, "SUAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17029, "SUAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17030, "SUAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17031, "SUAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17032, "RFAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17033, "RFAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17034, "RFAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17035, "RFAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17036, "GLAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17037, "GLAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17038, "GLAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17039, "GLAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17040, "RWAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17041, "RWAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17042, "RWAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17043, "RWAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17044, "SLAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17045, "SLAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17046, "SLAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17047, "SLAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17048, "GCAttackSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17049, "GCAttackSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17050, "GCAttackSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17051, "GCAttackSuccessRatePvPConstD", 0, SiteKind.Int),
        new(17052, "DWPhysiSpeedConstA", 0, SiteKind.Int),
        new(17053, "DWMagicSpeedConstA", 0, SiteKind.Int),
        new(17054, "DKPhysiSpeedConstA", 0, SiteKind.Int),
        new(17055, "DKMagicSpeedConstA", 0, SiteKind.Int),
        new(17056, "FEPhysiSpeedConstA", 0, SiteKind.Int),
        new(17057, "FEMagicSpeedConstA", 0, SiteKind.Int),
        new(17058, "MGPhysiSpeedConstA", 0, SiteKind.Int),
        new(17059, "MGMagicSpeedConstA", 0, SiteKind.Int),
        new(17060, "DLPhysiSpeedConstA", 0, SiteKind.Int),
        new(17061, "DLMagicSpeedConstA", 0, SiteKind.Int),
        new(17062, "SUPhysiSpeedConstA", 0, SiteKind.Int),
        new(17063, "SUMagicSpeedConstA", 0, SiteKind.Int),
        new(17064, "RFPhysiSpeedConstA", 0, SiteKind.Int),
        new(17065, "RFMagicSpeedConstA", 0, SiteKind.Int),
        new(17066, "GLPhysiSpeedConstA", 0, SiteKind.Int),
        new(17067, "GLMagicSpeedConstA", 0, SiteKind.Int),
        new(17068, "RWPhysiSpeedConstA", 0, SiteKind.Int),
        new(17069, "RWMagicSpeedConstA", 0, SiteKind.Int),
        new(17070, "SLPhysiSpeedConstA", 0, SiteKind.Int),
        new(17071, "SLMagicSpeedConstA", 0, SiteKind.Int),
        new(17072, "GCPhysiSpeedConstA", 0, SiteKind.Int),
        new(17073, "GCMagicSpeedConstA", 0, SiteKind.Int),
        new(17075, "DWDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17076, "DKDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17077, "FEDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17078, "MGDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17079, "DLDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17080, "SUDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17081, "RFDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17082, "GLDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17083, "RWDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17084, "SLDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17085, "GCDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17086, "DWDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17087, "DWDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17088, "DWDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17089, "DKDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17090, "DKDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17091, "DKDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17092, "FEDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17093, "FEDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17094, "FEDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17095, "MGDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17096, "MGDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17097, "MGDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17098, "DLDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17099, "DLDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17100, "DLDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17101, "SUDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17102, "SUDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17103, "SUDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17104, "RFDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17105, "RFDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17106, "RFDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17107, "GLDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17108, "GLDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17109, "GLDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17110, "RWDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17111, "RWDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17112, "RWDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17113, "SLDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17114, "SLDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17115, "SLDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17116, "GCDefenseSuccessRatePvPConstA", 0, SiteKind.Int),
        new(17117, "GCDefenseSuccessRatePvPConstB", 0, SiteKind.Int),
        new(17118, "GCDefenseSuccessRatePvPConstC", 0, SiteKind.Int),
        new(17135, "DWDefenseConstA", 0, SiteKind.Int),
        new(17136, "DKDefenseConstA", 0, SiteKind.Int),
        new(17137, "FEDefenseConstA", 0, SiteKind.Int),
        new(17138, "MGDefenseConstA", 0, SiteKind.Int),
        new(17139, "DLDefenseConstA", 0, SiteKind.Int),
        new(17140, "SUDefenseConstA", 0, SiteKind.Int),
        new(17141, "RFDefenseConstA", 0, SiteKind.Int),
        new(17142, "GLDefenseConstA", 0, SiteKind.Int),
        new(17143, "RWDefenseConstA", 0, SiteKind.Int),
        new(17144, "SLDefenseConstA", 0, SiteKind.Int),
        new(17145, "GCDefenseConstA", 0, SiteKind.Int),
        new(17146, "DuelElementalDamageRate", 0, SiteKind.Int),
        new(17147, "GensElementalDamageRate", 0, SiteKind.Int),
        new(17148, "CustomArenaElementalDamageRate", 0, SiteKind.Int),
        new(17149, "ChaosCastleElementalDamageRate", 0, SiteKind.Int),
        new(17150, "IllusionTempleElementalDamageRate", 0, SiteKind.Int),
        new(17151, "CastleSiegeElementalDamageRate1", 0, SiteKind.Int),
        new(17152, "CastleSiegeElementalDamageRate2", 0, SiteKind.Int),
        new(17153, "GeneralElementalDamageRatePvP", 0, SiteKind.Int),
        new(17154, "GeneralElementalDamageRatePvM", 0, SiteKind.Int),
        new(17155, "DWElementalDamageRatePvP", 0, SiteKind.Int),
        new(17156, "DKElementalDamageRatePvP", 0, SiteKind.Int),
        new(17157, "FEElementalDamageRatePvP", 0, SiteKind.Int),
        new(17158, "MGElementalDamageRatePvP", 0, SiteKind.Int),
        new(17159, "DLElementalDamageRatePvP", 0, SiteKind.Int),
        new(17160, "SUElementalDamageRatePvP", 0, SiteKind.Int),
        new(17161, "RFElementalDamageRatePvP", 0, SiteKind.Int),
        new(17162, "GLElementalDamageRatePvP", 0, SiteKind.Int),
        new(17163, "RWElementalDamageRatePvP", 0, SiteKind.Int),
        new(17164, "SLElementalDamageRatePvP", 0, SiteKind.Int),
        new(17165, "GCElementalDamageRatePvP", 0, SiteKind.Int),
        new(17166, "KMElementalDamageRatePvP", 0, SiteKind.Int),
        new(17167, "LMElementalDamageRatePvP", 0, SiteKind.Int),
        new(17168, "IKElementalDamageRatePvP", 0, SiteKind.Int),
        new(17169, "ALElementalDamageRatePvP", 0, SiteKind.Int),
        new(17170, "CSElementalDamageRatePvP", 0, SiteKind.Int),
        new(17171, "DWElementalDamageRatePvM", 0, SiteKind.Int),
        new(17172, "DKElementalDamageRatePvM", 0, SiteKind.Int),
        new(17173, "FEElementalDamageRatePvM", 0, SiteKind.Int),
        new(17174, "MGElementalDamageRatePvM", 0, SiteKind.Int),
        new(17175, "DLElementalDamageRatePvM", 0, SiteKind.Int),
        new(17176, "SUElementalDamageRatePvM", 0, SiteKind.Int),
        new(17177, "RFElementalDamageRatePvM", 0, SiteKind.Int),
        new(17178, "GLElementalDamageRatePvM", 0, SiteKind.Int),
        new(17179, "RWElementalDamageRatePvM", 0, SiteKind.Int),
        new(17180, "SLElementalDamageRatePvM", 0, SiteKind.Int),
        new(17181, "GCElementalDamageRatePvM", 0, SiteKind.Int),
        new(17182, "KMElementalDamageRatePvM", 0, SiteKind.Int),
        new(17183, "LMElementalDamageRatePvM", 0, SiteKind.Int),
        new(17184, "IKElementalDamageRatePvM", 0, SiteKind.Int),
        new(17185, "ALElementalDamageRatePvM", 0, SiteKind.Int),
        new(17186, "CSElementalDamageRatePvM", 0, SiteKind.Int),
        new(17187, "DWElementalDamageRateToDW", 0, SiteKind.Int),
        new(17188, "DWElementalDamageRateToDK", 0, SiteKind.Int),
        new(17189, "DWElementalDamageRateToFE", 0, SiteKind.Int),
        new(17190, "DWElementalDamageRateToMG", 0, SiteKind.Int),
        new(17191, "DWElementalDamageRateToDL", 0, SiteKind.Int),
        new(17192, "DWElementalDamageRateToSU", 0, SiteKind.Int),
        new(17193, "DWElementalDamageRateToRF", 0, SiteKind.Int),
        new(17194, "DWElementalDamageRateToGL", 0, SiteKind.Int),
        new(17195, "DWElementalDamageRateToRW", 0, SiteKind.Int),
        new(17196, "DWElementalDamageRateToSL", 0, SiteKind.Int),
        new(17197, "DWElementalDamageRateToGC", 0, SiteKind.Int),
        new(17198, "DWElementalDamageRateToKM", 0, SiteKind.Int),
        new(17199, "DWElementalDamageRateToLM", 0, SiteKind.Int),
        new(17200, "DWElementalDamageRateToIK", 0, SiteKind.Int),
        new(17201, "DWElementalDamageRateToAL", 0, SiteKind.Int),
        new(17202, "DWElementalDamageRateToCS", 0, SiteKind.Int),
        new(17203, "DKElementalDamageRateToDW", 0, SiteKind.Int),
        new(17204, "DKElementalDamageRateToDK", 0, SiteKind.Int),
        new(17205, "DKElementalDamageRateToFE", 0, SiteKind.Int),
        new(17206, "DKElementalDamageRateToMG", 0, SiteKind.Int),
        new(17207, "DKElementalDamageRateToDL", 0, SiteKind.Int),
        new(17208, "DKElementalDamageRateToSU", 0, SiteKind.Int),
        new(17209, "DKElementalDamageRateToRF", 0, SiteKind.Int),
        new(17210, "DKElementalDamageRateToGL", 0, SiteKind.Int),
        new(17211, "DKElementalDamageRateToRW", 0, SiteKind.Int),
        new(17212, "DKElementalDamageRateToSL", 0, SiteKind.Int),
        new(17213, "DKElementalDamageRateToGC", 0, SiteKind.Int),
        new(17214, "DKElementalDamageRateToKM", 0, SiteKind.Int),
        new(17215, "DKElementalDamageRateToLM", 0, SiteKind.Int),
        new(17216, "DKElementalDamageRateToIK", 0, SiteKind.Int),
        new(17217, "DKElementalDamageRateToAL", 0, SiteKind.Int),
        new(17218, "DKElementalDamageRateToCS", 0, SiteKind.Int),
        new(17219, "FEElementalDamageRateToDW", 0, SiteKind.Int),
        new(17220, "FEElementalDamageRateToDK", 0, SiteKind.Int),
        new(17221, "FEElementalDamageRateToFE", 0, SiteKind.Int),
        new(17222, "FEElementalDamageRateToMG", 0, SiteKind.Int),
        new(17223, "FEElementalDamageRateToDL", 0, SiteKind.Int),
        new(17224, "FEElementalDamageRateToSU", 0, SiteKind.Int),
        new(17225, "FEElementalDamageRateToRF", 0, SiteKind.Int),
        new(17226, "FEElementalDamageRateToGL", 0, SiteKind.Int),
        new(17227, "FEElementalDamageRateToRW", 0, SiteKind.Int),
        new(17228, "FEElementalDamageRateToSL", 0, SiteKind.Int),
        new(17229, "FEElementalDamageRateToGC", 0, SiteKind.Int),
        new(17230, "FEElementalDamageRateToKM", 0, SiteKind.Int),
        new(17231, "FEElementalDamageRateToLM", 0, SiteKind.Int),
        new(17232, "FEElementalDamageRateToIK", 0, SiteKind.Int),
        new(17233, "FEElementalDamageRateToAL", 0, SiteKind.Int),
        new(17234, "FEElementalDamageRateToCS", 0, SiteKind.Int),
        new(17235, "MGElementalDamageRateToDW", 0, SiteKind.Int),
        new(17236, "MGElementalDamageRateToDK", 0, SiteKind.Int),
        new(17237, "MGElementalDamageRateToFE", 0, SiteKind.Int),
        new(17238, "MGElementalDamageRateToMG", 0, SiteKind.Int),
        new(17239, "MGElementalDamageRateToDL", 0, SiteKind.Int),
        new(17240, "MGElementalDamageRateToSU", 0, SiteKind.Int),
        new(17241, "MGElementalDamageRateToRF", 0, SiteKind.Int),
        new(17242, "MGElementalDamageRateToGL", 0, SiteKind.Int),
        new(17243, "MGElementalDamageRateToRW", 0, SiteKind.Int),
        new(17244, "MGElementalDamageRateToSL", 0, SiteKind.Int),
        new(17245, "MGElementalDamageRateToGC", 0, SiteKind.Int),
        new(17246, "MGElementalDamageRateToKM", 0, SiteKind.Int),
        new(17247, "MGElementalDamageRateToLM", 0, SiteKind.Int),
        new(17248, "MGElementalDamageRateToIK", 0, SiteKind.Int),
        new(17249, "MGElementalDamageRateToAL", 0, SiteKind.Int),
        new(17250, "MGElementalDamageRateToCS", 0, SiteKind.Int),
        new(17251, "DLElementalDamageRateToDW", 0, SiteKind.Int),
        new(17252, "DLElementalDamageRateToDK", 0, SiteKind.Int),
        new(17253, "DLElementalDamageRateToFE", 0, SiteKind.Int),
        new(17254, "DLElementalDamageRateToMG", 0, SiteKind.Int),
        new(17255, "DLElementalDamageRateToDL", 0, SiteKind.Int),
        new(17256, "DLElementalDamageRateToSU", 0, SiteKind.Int),
        new(17257, "DLElementalDamageRateToRF", 0, SiteKind.Int),
        new(17258, "DLElementalDamageRateToGL", 0, SiteKind.Int),
        new(17259, "DLElementalDamageRateToRW", 0, SiteKind.Int),
        new(17260, "DLElementalDamageRateToSL", 0, SiteKind.Int),
        new(17261, "DLElementalDamageRateToGC", 0, SiteKind.Int),
        new(17262, "DLElementalDamageRateToKM", 0, SiteKind.Int),
        new(17263, "DLElementalDamageRateToLM", 0, SiteKind.Int),
        new(17264, "DLElementalDamageRateToIK", 0, SiteKind.Int),
        new(17265, "DLElementalDamageRateToAL", 0, SiteKind.Int),
        new(17266, "DLElementalDamageRateToCS", 0, SiteKind.Int),
        new(17267, "SUElementalDamageRateToDW", 0, SiteKind.Int),
        new(17268, "SUElementalDamageRateToDK", 0, SiteKind.Int),
        new(17269, "SUElementalDamageRateToFE", 0, SiteKind.Int),
        new(17270, "SUElementalDamageRateToMG", 0, SiteKind.Int),
        new(17271, "SUElementalDamageRateToDL", 0, SiteKind.Int),
        new(17272, "SUElementalDamageRateToSU", 0, SiteKind.Int),
        new(17273, "SUElementalDamageRateToRF", 0, SiteKind.Int),
        new(17274, "SUElementalDamageRateToGL", 0, SiteKind.Int),
        new(17275, "SUElementalDamageRateToRW", 0, SiteKind.Int),
        new(17276, "SUElementalDamageRateToSL", 0, SiteKind.Int),
        new(17277, "SUElementalDamageRateToGC", 0, SiteKind.Int),
        new(17278, "SUElementalDamageRateToKM", 0, SiteKind.Int),
        new(17279, "SUElementalDamageRateToLM", 0, SiteKind.Int),
        new(17280, "SUElementalDamageRateToIK", 0, SiteKind.Int),
        new(17281, "SUElementalDamageRateToAL", 0, SiteKind.Int),
        new(17282, "SUElementalDamageRateToCS", 0, SiteKind.Int),
        new(17283, "RFElementalDamageRateToDW", 0, SiteKind.Int),
        new(17284, "RFElementalDamageRateToDK", 0, SiteKind.Int),
        new(17285, "RFElementalDamageRateToFE", 0, SiteKind.Int),
        new(17286, "RFElementalDamageRateToMG", 0, SiteKind.Int),
        new(17287, "RFElementalDamageRateToDL", 0, SiteKind.Int),
        new(17288, "RFElementalDamageRateToSU", 0, SiteKind.Int),
        new(17289, "RFElementalDamageRateToRF", 0, SiteKind.Int),
        new(17290, "RFElementalDamageRateToGL", 0, SiteKind.Int),
        new(17291, "RFElementalDamageRateToRW", 0, SiteKind.Int),
        new(17292, "RFElementalDamageRateToSL", 0, SiteKind.Int),
        new(17293, "RFElementalDamageRateToGC", 0, SiteKind.Int),
        new(17294, "RFElementalDamageRateToKM", 0, SiteKind.Int),
        new(17295, "RFElementalDamageRateToLM", 0, SiteKind.Int),
        new(17296, "RFElementalDamageRateToIK", 0, SiteKind.Int),
        new(17297, "RFElementalDamageRateToAL", 0, SiteKind.Int),
        new(17298, "RFElementalDamageRateToCS", 0, SiteKind.Int),
        new(17299, "GLElementalDamageRateToDW", 0, SiteKind.Int),
        new(17300, "GLElementalDamageRateToDK", 0, SiteKind.Int),
        new(17301, "GLElementalDamageRateToFE", 0, SiteKind.Int),
        new(17302, "GLElementalDamageRateToMG", 0, SiteKind.Int),
        new(17303, "GLElementalDamageRateToDL", 0, SiteKind.Int),
        new(17304, "GLElementalDamageRateToSU", 0, SiteKind.Int),
        new(17305, "GLElementalDamageRateToRF", 0, SiteKind.Int),
        new(17306, "GLElementalDamageRateToGL", 0, SiteKind.Int),
        new(17307, "GLElementalDamageRateToRW", 0, SiteKind.Int),
        new(17308, "GLElementalDamageRateToSL", 0, SiteKind.Int),
        new(17309, "GLElementalDamageRateToGC", 0, SiteKind.Int),
        new(17310, "GLElementalDamageRateToKM", 0, SiteKind.Int),
        new(17311, "GLElementalDamageRateToLM", 0, SiteKind.Int),
        new(17312, "GLElementalDamageRateToIK", 0, SiteKind.Int),
        new(17313, "GLElementalDamageRateToAL", 0, SiteKind.Int),
        new(17314, "GLElementalDamageRateToCS", 0, SiteKind.Int),
        new(17315, "RWElementalDamageRateToDW", 0, SiteKind.Int),
        new(17316, "RWElementalDamageRateToDK", 0, SiteKind.Int),
        new(17317, "RWElementalDamageRateToFE", 0, SiteKind.Int),
        new(17318, "RWElementalDamageRateToMG", 0, SiteKind.Int),
        new(17319, "RWElementalDamageRateToDL", 0, SiteKind.Int),
        new(17320, "RWElementalDamageRateToSU", 0, SiteKind.Int),
        new(17321, "RWElementalDamageRateToRF", 0, SiteKind.Int),
        new(17322, "RWElementalDamageRateToGL", 0, SiteKind.Int),
        new(17323, "RWElementalDamageRateToRW", 0, SiteKind.Int),
        new(17324, "RWElementalDamageRateToSL", 0, SiteKind.Int),
        new(17325, "RWElementalDamageRateToGC", 0, SiteKind.Int),
        new(17326, "RWElementalDamageRateToKM", 0, SiteKind.Int),
        new(17327, "RWElementalDamageRateToLM", 0, SiteKind.Int),
        new(17328, "RWElementalDamageRateToIK", 0, SiteKind.Int),
        new(17329, "RWElementalDamageRateToAL", 0, SiteKind.Int),
        new(17330, "RWElementalDamageRateToCS", 0, SiteKind.Int),
        new(17331, "SLElementalDamageRateToDW", 0, SiteKind.Int),
        new(17332, "SLElementalDamageRateToDK", 0, SiteKind.Int),
        new(17333, "SLElementalDamageRateToFE", 0, SiteKind.Int),
        new(17334, "SLElementalDamageRateToMG", 0, SiteKind.Int),
        new(17335, "SLElementalDamageRateToDL", 0, SiteKind.Int),
        new(17336, "SLElementalDamageRateToSU", 0, SiteKind.Int),
        new(17337, "SLElementalDamageRateToRF", 0, SiteKind.Int),
        new(17338, "SLElementalDamageRateToGL", 0, SiteKind.Int),
        new(17339, "SLElementalDamageRateToRW", 0, SiteKind.Int),
        new(17340, "SLElementalDamageRateToSL", 0, SiteKind.Int),
        new(17341, "SLElementalDamageRateToGC", 0, SiteKind.Int),
        new(17342, "SLElementalDamageRateToKM", 0, SiteKind.Int),
        new(17343, "SLElementalDamageRateToLM", 0, SiteKind.Int),
        new(17344, "SLElementalDamageRateToIK", 0, SiteKind.Int),
        new(17345, "SLElementalDamageRateToAL", 0, SiteKind.Int),
        new(17346, "SLElementalDamageRateToCS", 0, SiteKind.Int),
        new(17347, "GCElementalDamageRateToDW", 0, SiteKind.Int),
        new(17348, "GCElementalDamageRateToDK", 0, SiteKind.Int),
        new(17349, "GCElementalDamageRateToFE", 0, SiteKind.Int),
        new(17350, "GCElementalDamageRateToMG", 0, SiteKind.Int),
        new(17351, "GCElementalDamageRateToDL", 0, SiteKind.Int),
        new(17352, "GCElementalDamageRateToSU", 0, SiteKind.Int),
        new(17353, "GCElementalDamageRateToRF", 0, SiteKind.Int),
        new(17354, "GCElementalDamageRateToGL", 0, SiteKind.Int),
        new(17355, "GCElementalDamageRateToRW", 0, SiteKind.Int),
        new(17356, "GCElementalDamageRateToSL", 0, SiteKind.Int),
        new(17357, "GCElementalDamageRateToGC", 0, SiteKind.Int),
        new(17358, "GCElementalDamageRateToKM", 0, SiteKind.Int),
        new(17359, "GCElementalDamageRateToLM", 0, SiteKind.Int),
        new(17360, "GCElementalDamageRateToIK", 0, SiteKind.Int),
        new(17361, "GCElementalDamageRateToAL", 0, SiteKind.Int),
        new(17362, "GCElementalDamageRateToCS", 0, SiteKind.Int),
        new(17363, "KMElementalDamageRateToDW", 0, SiteKind.Int),
        new(17364, "KMElementalDamageRateToDK", 0, SiteKind.Int),
        new(17365, "KMElementalDamageRateToFE", 0, SiteKind.Int),
        new(17366, "KMElementalDamageRateToMG", 0, SiteKind.Int),
        new(17367, "KMElementalDamageRateToDL", 0, SiteKind.Int),
        new(17368, "KMElementalDamageRateToSU", 0, SiteKind.Int),
        new(17369, "KMElementalDamageRateToRF", 0, SiteKind.Int),
        new(17370, "KMElementalDamageRateToGL", 0, SiteKind.Int),
        new(17371, "KMElementalDamageRateToRW", 0, SiteKind.Int),
        new(17372, "KMElementalDamageRateToSL", 0, SiteKind.Int),
        new(17373, "KMElementalDamageRateToGC", 0, SiteKind.Int),
        new(17374, "KMElementalDamageRateToKM", 0, SiteKind.Int),
        new(17375, "KMElementalDamageRateToLM", 0, SiteKind.Int),
        new(17376, "KMElementalDamageRateToIK", 0, SiteKind.Int),
        new(17377, "KMElementalDamageRateToAL", 0, SiteKind.Int),
        new(17378, "KMElementalDamageRateToCS", 0, SiteKind.Int),
        new(17379, "LMElementalDamageRateToDW", 0, SiteKind.Int),
        new(17380, "LMElementalDamageRateToDK", 0, SiteKind.Int),
        new(17381, "LMElementalDamageRateToFE", 0, SiteKind.Int),
        new(17382, "LMElementalDamageRateToMG", 0, SiteKind.Int),
        new(17383, "LMElementalDamageRateToDL", 0, SiteKind.Int),
        new(17384, "LMElementalDamageRateToSU", 0, SiteKind.Int),
        new(17385, "LMElementalDamageRateToRF", 0, SiteKind.Int),
        new(17386, "LMElementalDamageRateToGL", 0, SiteKind.Int),
        new(17387, "LMElementalDamageRateToRW", 0, SiteKind.Int),
        new(17388, "LMElementalDamageRateToSL", 0, SiteKind.Int),
        new(17389, "LMElementalDamageRateToGC", 0, SiteKind.Int),
        new(17390, "LMElementalDamageRateToKM", 0, SiteKind.Int),
        new(17391, "LMElementalDamageRateToLM", 0, SiteKind.Int),
        new(17392, "LMElementalDamageRateToIK", 0, SiteKind.Int),
        new(17393, "LMElementalDamageRateToAL", 0, SiteKind.Int),
        new(17394, "LMElementalDamageRateToCS", 0, SiteKind.Int),
        new(17395, "IKElementalDamageRateToDW", 0, SiteKind.Int),
        new(17396, "IKElementalDamageRateToDK", 0, SiteKind.Int),
        new(17397, "IKElementalDamageRateToFE", 0, SiteKind.Int),
        new(17398, "IKElementalDamageRateToMG", 0, SiteKind.Int),
        new(17399, "IKElementalDamageRateToDL", 0, SiteKind.Int),
        new(17400, "IKElementalDamageRateToSU", 0, SiteKind.Int),
        new(17401, "IKElementalDamageRateToRF", 0, SiteKind.Int),
        new(17402, "IKElementalDamageRateToGL", 0, SiteKind.Int),
        new(17403, "IKElementalDamageRateToRW", 0, SiteKind.Int),
        new(17404, "IKElementalDamageRateToSL", 0, SiteKind.Int),
        new(17405, "IKElementalDamageRateToGC", 0, SiteKind.Int),
        new(17406, "IKElementalDamageRateToKM", 0, SiteKind.Int),
        new(17407, "IKElementalDamageRateToLM", 0, SiteKind.Int),
        new(17408, "IKElementalDamageRateToIK", 0, SiteKind.Int),
        new(17409, "IKElementalDamageRateToAL", 0, SiteKind.Int),
        new(17410, "IKElementalDamageRateToCS", 0, SiteKind.Int),
        new(17411, "ALElementalDamageRateToDW", 0, SiteKind.Int),
        new(17412, "ALElementalDamageRateToDK", 0, SiteKind.Int),
        new(17413, "ALElementalDamageRateToFE", 0, SiteKind.Int),
        new(17414, "ALElementalDamageRateToMG", 0, SiteKind.Int),
        new(17415, "ALElementalDamageRateToDL", 0, SiteKind.Int),
        new(17416, "ALElementalDamageRateToSU", 0, SiteKind.Int),
        new(17417, "ALElementalDamageRateToRF", 0, SiteKind.Int),
        new(17418, "ALElementalDamageRateToGL", 0, SiteKind.Int),
        new(17419, "ALElementalDamageRateToRW", 0, SiteKind.Int),
        new(17420, "ALElementalDamageRateToSL", 0, SiteKind.Int),
        new(17421, "ALElementalDamageRateToGC", 0, SiteKind.Int),
        new(17422, "ALElementalDamageRateToKM", 0, SiteKind.Int),
        new(17423, "ALElementalDamageRateToLM", 0, SiteKind.Int),
        new(17424, "ALElementalDamageRateToIK", 0, SiteKind.Int),
        new(17425, "ALElementalDamageRateToAL", 0, SiteKind.Int),
        new(17426, "ALElementalDamageRateToCS", 0, SiteKind.Int),
        new(17427, "CSElementalDamageRateToDW", 0, SiteKind.Int),
        new(17428, "CSElementalDamageRateToDK", 0, SiteKind.Int),
        new(17429, "CSElementalDamageRateToFE", 0, SiteKind.Int),
        new(17430, "CSElementalDamageRateToMG", 0, SiteKind.Int),
        new(17431, "CSElementalDamageRateToDL", 0, SiteKind.Int),
        new(17432, "CSElementalDamageRateToSU", 0, SiteKind.Int),
        new(17433, "CSElementalDamageRateToRF", 0, SiteKind.Int),
        new(17434, "CSElementalDamageRateToGL", 0, SiteKind.Int),
        new(17435, "CSElementalDamageRateToRW", 0, SiteKind.Int),
        new(17436, "CSElementalDamageRateToSL", 0, SiteKind.Int),
        new(17437, "CSElementalDamageRateToGC", 0, SiteKind.Int),
        new(17438, "CSElementalDamageRateToKM", 0, SiteKind.Int),
        new(17439, "CSElementalDamageRateToLM", 0, SiteKind.Int),
        new(17440, "CSElementalDamageRateToIK", 0, SiteKind.Int),
        new(17441, "CSElementalDamageRateToAL", 0, SiteKind.Int),
        new(17442, "CSElementalDamageRateToCS", 0, SiteKind.Int),
        new(17443, "DWElementalDefenseConstA", 0, SiteKind.Int),
        new(17444, "DKElementalDefenseConstA", 0, SiteKind.Int),
        new(17445, "FEElementalDefenseConstA", 0, SiteKind.Int),
        new(17446, "MGElementalDefenseConstA", 0, SiteKind.Int),
        new(17447, "DLElementalDefenseConstA", 0, SiteKind.Int),
        new(17448, "SUElementalDefenseConstA", 0, SiteKind.Int),
        new(17449, "RFElementalDefenseConstA", 0, SiteKind.Int),
        new(17450, "GLElementalDefenseConstA", 0, SiteKind.Int),
        new(17451, "RWElementalDefenseConstA", 0, SiteKind.Int),
        new(17452, "SLElementalDefenseConstA", 0, SiteKind.Int),
        new(17453, "GCElementalDefenseConstA", 0, SiteKind.Int),
        new(17454, "DWElementalDamageMinConstA", 0, SiteKind.Int),
        new(17455, "DWElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17456, "DKElementalDamageMinConstA", 0, SiteKind.Int),
        new(17457, "DKElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17458, "FEElementalDamageMinConstA", 0, SiteKind.Int),
        new(17459, "FEElementalDamageMinConstB", 0, SiteKind.Int),
        new(17460, "FEElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17461, "FEElementalDamageMaxConstB", 0, SiteKind.Int),
        new(17462, "MGElementalDamageMinConstA", 0, SiteKind.Int),
        new(17463, "MGElementalDamageMinConstB", 0, SiteKind.Int),
        new(17464, "MGElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17465, "MGElementalDamageMaxConstB", 0, SiteKind.Int),
        new(17466, "DLElementalDamageMinConstA", 0, SiteKind.Int),
        new(17467, "DLElementalDamageMinConstB", 0, SiteKind.Int),
        new(17468, "DLElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17469, "DLElementalDamageMaxConstB", 0, SiteKind.Int),
        new(17470, "SUElementalDamageMinConstA", 0, SiteKind.Int),
        new(17471, "SUElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17472, "RFElementalDamageMinConstA", 0, SiteKind.Int),
        new(17473, "RFElementalDamageMinConstB", 0, SiteKind.Int),
        new(17474, "RFElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17475, "RFElementalDamageMaxConstB", 0, SiteKind.Int),
        new(17476, "GLElementalDamageMinConstA", 0, SiteKind.Int),
        new(17477, "GLElementalDamageMinConstB", 0, SiteKind.Int),
        new(17478, "GLElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17479, "GLElementalDamageMaxConstB", 0, SiteKind.Int),
        new(17480, "RWElementalDamageMinConstA", 0, SiteKind.Int),
        new(17481, "RWElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17482, "SLElementalDamageMinConstA", 0, SiteKind.Int),
        new(17483, "SLElementalDamageMinConstB", 0, SiteKind.Int),
        new(17484, "SLElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17485, "SLElementalDamageMaxConstB", 0, SiteKind.Int),
        new(17486, "GCElementalDamageMinConstA", 0, SiteKind.Int),
        new(17487, "GCElementalDamageMaxConstA", 0, SiteKind.Int),
        new(17488, "DWElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17489, "DWElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17490, "DWElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17491, "DWElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17492, "DKElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17493, "DKElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17494, "DKElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17495, "DKElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17496, "FEElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17497, "FEElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17498, "FEElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17499, "FEElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17500, "MGElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17501, "MGElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17502, "MGElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17503, "MGElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17504, "DLElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17505, "DLElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17506, "DLElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17507, "DLElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17508, "SUElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17509, "SUElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17510, "SUElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17511, "SUElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17512, "RFElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17513, "RFElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17514, "RFElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17515, "RFElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17516, "GLElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17517, "GLElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17518, "GLElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17519, "GLElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17520, "RWElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17521, "RWElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17522, "RWElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17523, "RWElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17524, "SLElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17525, "SLElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17526, "SLElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17527, "SLElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17528, "GCElementalAttackSuccessRateConstA", 0, SiteKind.Int),
        new(17529, "GCElementalAttackSuccessRateConstB", 0, SiteKind.Int),
        new(17530, "GCElementalAttackSuccessRateConstC", 0, SiteKind.Int),
        new(17531, "GCElementalAttackSuccessRateConstD", 0, SiteKind.Int),
        new(17532, "DWElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17533, "DKElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17534, "FEElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17535, "MGElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17536, "DLElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17537, "SUElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17538, "RFElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17539, "GLElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17540, "RWElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17541, "SLElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
        new(17542, "GCElementalDefenseSuccessRateConstA", 0, SiteKind.Int),
    ];

    private readonly int[] _slots = new int[SpanSlotCount];

    /// <summary>本实例实际在文件里读到的键数（部署件实测 <b>779</b>）。</summary>
    public int LoadedKeyCount { get; private set; }

    /// <summary>本实例落空的键数（<see cref="SiteCount"/> − <see cref="LoadedKeyCount"/>；
    /// 部署件实测 <b>424</b> —— 整族被裁剪的 <c>*Physi*</c> / <c>*Magic*</c> / <c>*Defense*</c> /
    /// <c>*AttackSuccessRate*</c> / <c>*ElementalAttack*</c> / <c>*Nova*</c> 等，逐条见 <see cref="MissingKeys"/>）。</summary>
    public int MissingKeyCount => SiteCount - LoadedKeyCount;

    /// <summary>落空的键名清单（部署件的 424 条，顺序 = 槽号序，供审计对账）。</summary>
    public IReadOnlyList<string> MissingKeys { get; private set; } = Array.Empty<string>();

    /// <summary>原始键名清单（1203 条，顺序 = 槽号序）。</summary>
    public static IReadOnlyList<string> SourceKeys { get; } = Sites.Select(site => site.Key).ToArray();

    /// <summary>当前安装的表；未装载 ⇒ 空表（全槽取原版第三参，不抛）。</summary>
    public static CharacterInfoTable Current { get; private set; } = new CharacterInfoTable();

    /// <summary>安装/卸载（<c>null</c> ⇒ 空表）。返回安装后的 <see cref="Current"/>。</summary>
    public static CharacterInfoTable Install(CharacterInfoTable? table)
    {
        Current = table ?? new CharacterInfoTable();
        return Current;
    }

    /// <summary>按槽号取原版 dword（越界/空洞 ⇒ 0，不抛）。
    /// <para>★ 4 个恢复率族的槽里是 <b>float 位型</b>，本方法按原版 dword 原样返回；
    /// 要取数值请用 <see cref="HPRecoveryRate"/> 等浮点入口。</para></summary>
    public int Get(int slot) =>
        slot >= FirstSlot && slot <= LastSlot ? _slots[slot - FirstSlot] : 0;

    /// <summary>
    /// 逐职业倍率族统一入口（9 族，16 列）。<paramref name="classIndex"/> 的序号语义 =
    /// <c>sub_1404B5130</c> 的 case 序号（0 = DW … 14 = AL、15 = CS）；
    /// 越界 ⇒ <c>-1</c>（本仓既有的「无效哨兵」口径，<b>不是</b> 0 —— 0 是合法读值）。
    /// </summary>
    public int RateFor(CharacterRateFamily family, int classIndex)
    {
        if (classIndex < 0 || classIndex >= ClassCount)
        {
            return -1;
        }

        int baseSlot = family switch
        {
            CharacterRateFamily.DamageRatePvP => 16347,
            CharacterRateFamily.DamageRatePvM => 16363,
            CharacterRateFamily.DamageStuckRate => 16635,
            CharacterRateFamily.DamageStuckRateWithFenrir => 16651,
            CharacterRateFamily.NovaDamageConstA => 16727,
            CharacterRateFamily.NovaDamageConstB => 16743,
            CharacterRateFamily.NovaDamageConstC => 16759,
            CharacterRateFamily.ElementalDamageRatePvP => 17155,
            CharacterRateFamily.ElementalDamageRatePvM => 17171,
            _ => throw new ArgumentOutOfRangeException(nameof(family), family, "未登记的逐职业族"),
        };
        return Get(baseSlot + classIndex);
    }

    /// <summary>
    /// 16×16 伤害倍率矩阵 <c>{攻方}DamageRateTo{守方}</c>（槽 <c>16*攻 + 守 + 16379</c>）。越界 ⇒ <c>-1</c>。
    /// </summary>
    public int DamageRateTo(int attackerClass, int targetClass)
    {
        if (attackerClass < 0 || attackerClass >= ClassCount ||
            targetClass < 0 || targetClass >= ClassCount)
        {
            return -1;
        }

        return Get(16379 + 16 * attackerClass + targetClass);
    }

    /// <summary>
    /// 16×16 元素伤害倍率矩阵 <c>{攻方}ElementalDamageRateTo{守方}</c>
    /// （槽 <c>16*攻 + 守 + 17187</c>）。越界 ⇒ <c>-1</c>。
    /// </summary>
    public int ElementalDamageRateTo(int attackerClass, int targetClass)
    {
        if (attackerClass < 0 || attackerClass >= ClassCount ||
            targetClass < 0 || targetClass >= ClassCount)
        {
            return -1;
        }

        return Get(17187 + 16 * attackerClass + targetClass);
    }

    /// <summary>恢复率族取值（float 位型的解码口）。越界 ⇒ <see cref="float.NaN"/>。</summary>
    private float RecoveryRate(int baseSlot, int classIndex) =>
        classIndex < 0 || classIndex >= ClassCount
            ? float.NaN
            : BitConverter.Int32BitsToSingle(_slots[baseSlot + classIndex - FirstSlot]);

    /// <summary><c>{职业}HPRecoveryRate</c>（槽 <c>16775 + class</c>，<b>float</b>）。</summary>
    public float HPRecoveryRate(int classIndex) => RecoveryRate(16775, classIndex);

    /// <summary><c>{职业}MPRecoveryRate</c>（槽 <c>16791 + class</c>，<b>float</b>）。</summary>
    public float MPRecoveryRate(int classIndex) => RecoveryRate(16791, classIndex);

    /// <summary><c>{职业}BPRecoveryRate</c>（槽 <c>16807 + class</c>，<b>float</b>）。</summary>
    public float BPRecoveryRate(int classIndex) => RecoveryRate(16807, classIndex);

    /// <summary><c>{职业}SDRecoveryRate</c>（槽 <c>16823 + class</c>，<b>float</b>）。</summary>
    public float SDRecoveryRate(int classIndex) => RecoveryRate(16823, classIndex);

    // ══════════════════════════════════════════════════════════════════
    //  具名访问口 —— 逐条 = 装载器 <c>a1[槽号]</c> 一字不差（482 个字面站点里
    //  的「非逐职业」那批；逐职业/矩阵 720 槽经 RateFor / DamageRateTo 暴露）
    // ══════════════════════════════════════════════════════════════════

    /// <summary><c>DuelDamageRate</c> —— 原版槽 <c>a1[16323]</c>（部署件 60）。</summary>
    public int DuelDamageRate => _slots[16323 - FirstSlot];

    /// <summary><c>GensDamageRate</c> —— 原版槽 <c>a1[16324]</c>（部署件 60）。</summary>
    public int GensDamageRate => _slots[16324 - FirstSlot];

    /// <summary><c>CustomArenaDamageRate</c> —— 原版槽 <c>a1[16325]</c>（部署件 50）。</summary>
    public int CustomArenaDamageRate => _slots[16325 - FirstSlot];

    /// <summary><c>ChaosCastleDamageRate</c> —— 原版槽 <c>a1[16326]</c>（部署件 50）。</summary>
    public int ChaosCastleDamageRate => _slots[16326 - FirstSlot];

    /// <summary><c>ChaosCastleSurvivalDamageRate</c> —— 原版槽 <c>a1[16327]</c>（部署件 50）。</summary>
    public int ChaosCastleSurvivalDamageRate => _slots[16327 - FirstSlot];

    /// <summary><c>IllusionTempleDamageRate</c> —— 原版槽 <c>a1[16328]</c>（部署件 50）。</summary>
    public int IllusionTempleDamageRate => _slots[16328 - FirstSlot];

    /// <summary><c>CastleSiegeDamageRate1</c> —— 原版槽 <c>a1[16329]</c>（部署件 40）。</summary>
    public int CastleSiegeDamageRate1 => _slots[16329 - FirstSlot];

    /// <summary><c>CastleSiegeDamageRate2</c> —— 原版槽 <c>a1[16330]</c>（部署件 0）。</summary>
    public int CastleSiegeDamageRate2 => _slots[16330 - FirstSlot];

    /// <summary><c>CastleSiegeDamageRate3</c> —— 原版槽 <c>a1[16331]</c>（部署件 5）。</summary>
    public int CastleSiegeDamageRate3 => _slots[16331 - FirstSlot];

    /// <summary><c>DisableAttackSameAlliance</c> —— 原版槽 <c>a1[16332]</c>。★ 部署件<b>无此键</b> ⇒ 第三参 0。</summary>
    public int DisableAttackSameAlliance => _slots[16332 - FirstSlot];

    /// <summary><c>DisableAttackSameGuild</c> —— 原版槽 <c>a1[16333]</c>。★ 部署件<b>无此键</b> ⇒ 第三参 0。</summary>
    public int DisableAttackSameGuild => _slots[16333 - FirstSlot];

    /// <summary><c>DisableDisconnectIfReceiveAttack</c> —— 原版槽 <c>a1[16334]</c>。★ 部署件<b>无此键</b> ⇒ 第三参 0。</summary>
    public int DisableDisconnectIfReceiveAttack => _slots[16334 - FirstSlot];

    /// <summary><c>GeneralDamageRatePvP</c> —— 原版槽 <c>a1[16335]</c>（部署件 100）。</summary>
    public int GeneralDamageRatePvP => _slots[16335 - FirstSlot];

    /// <summary><c>GeneralDamageRatePvM</c> —— 原版槽 <c>a1[16336]</c>（部署件 100）。</summary>
    public int GeneralDamageRatePvM => _slots[16336 - FirstSlot];

    /// <summary><c>ReflectDamageRatePvP</c> —— 原版槽 <c>a1[16337]</c>（部署件 100）。</summary>
    public int ReflectDamageRatePvP => _slots[16337 - FirstSlot];

    /// <summary><c>ReflectDamageRatePvM</c> —— 原版槽 <c>a1[16338]</c>（部署件 100）。</summary>
    public int ReflectDamageRatePvM => _slots[16338 - FirstSlot];

    /// <summary><c>AddDamageSuccessRate</c> —— 原版槽 <c>a1[16339]</c>（部署件 5）。</summary>
    public int AddDamageSuccessRate => _slots[16339 - FirstSlot];

    /// <summary><c>SpecialRateLimitSwitch</c> —— 原版槽 <c>a1[16340]</c>（部署件 1）。</summary>
    public int SpecialRateLimitSwitch => _slots[16340 - FirstSlot];

    /// <summary><c>BattleCombatSwitch</c> —— 原版槽 <c>a1[16341]</c>（部署件 1）。
    /// ★ <b>执行序最末</b>：伪码里它是 16323..16346 这批字面站点中<b>最后</b>被写的一个
    /// （在 <c>MaxMulShielDefenceRate</c> 之后），内存槽号仍是 16341。</summary>
    public int BattleCombatSwitch => _slots[16341 - FirstSlot];

    /// <summary><c>MaxDamageReductionRate</c> —— 原版槽 <c>a1[16342]</c>（部署件 60）。</summary>
    public int MaxDamageReductionRate => _slots[16342 - FirstSlot];

    /// <summary><c>MaxDamageReflectionRate</c> —— 原版槽 <c>a1[16343]</c>（部署件 70）。</summary>
    public int MaxDamageReflectionRate => _slots[16343 - FirstSlot];

    /// <summary><c>MaxExcellentDamageRate</c> —— 原版槽 <c>a1[16344]</c>（部署件 70）。</summary>
    public int MaxExcellentDamageRate => _slots[16344 - FirstSlot];

    /// <summary><c>MaxCriticalDamageRate</c> —— 原版槽 <c>a1[16345]</c>（部署件 70）。</summary>
    public int MaxCriticalDamageRate => _slots[16345 - FirstSlot];

    /// <summary><c>MaxMulShielDefenceRate</c> —— 原版槽 <c>a1[16346]</c>（部署件 1800）。</summary>
    public int MaxMulShielDefenceRate => _slots[16346 - FirstSlot];

    /// <summary><c>SDRecoveryOnSafeZone</c> —— 原版槽 <c>a1[16839]</c>（部署件 1）。
    /// ★ 484 个整型站点里<b>唯一</b>第三参非 0 的一个。</summary>
    public int SDRecoveryOnSafeZone => _slots[16839 - FirstSlot];

    /// <summary><c>DKDamageMultiplierConstA</c> —— 原版槽 <c>a1[16667]</c>（部署件 10）。</summary>
    public int DKDamageMultiplierConstA => _slots[16667 - FirstSlot];

    /// <summary><c>DLDamageMultiplierConstA</c> —— 原版槽 <c>a1[16668]</c>（部署件 20）。</summary>
    public int DLDamageMultiplierConstA => _slots[16668 - FirstSlot];

    /// <summary><c>RFDamageMultiplierConstA</c> —— 原版槽 <c>a1[16669]</c>（部署件 8）。</summary>
    public int RFDamageMultiplierConstA => _slots[16669 - FirstSlot];

    /// <summary><c>RFDamageMultiplierConstB</c> —— 原版槽 <c>a1[16670]</c>（部署件 10）。</summary>
    public int RFDamageMultiplierConstB => _slots[16670 - FirstSlot];

    /// <summary><c>RFDamageMultiplierConstC</c> —— 原版槽 <c>a1[16671]</c>（部署件 10）。</summary>
    public int RFDamageMultiplierConstC => _slots[16671 - FirstSlot];

    /// <summary><c>GLDamageMultiplierConstA</c> —— 原版槽 <c>a1[16672]</c>（部署件 10）。</summary>
    public int GLDamageMultiplierConstA => _slots[16672 - FirstSlot];

    /// <summary><c>GLDamageMultiplierConstB</c> —— 原版槽 <c>a1[16673]</c>（部署件 10）。</summary>
    public int GLDamageMultiplierConstB => _slots[16673 - FirstSlot];

    /// <summary><c>SLDamageMultiplierConstA</c> —— 原版槽 <c>a1[16674]</c>（部署件 8）。</summary>
    public int SLDamageMultiplierConstA => _slots[16674 - FirstSlot];

    /// <summary><c>SLDamageMultiplierConstB</c> —— 原版槽 <c>a1[16675]</c>（部署件 28）。</summary>
    public int SLDamageMultiplierConstB => _slots[16675 - FirstSlot];

    /// <summary><c>DKDamageMultiplierMaxRate</c> —— 原版槽 <c>a1[16676]</c>（部署件 500）。</summary>
    public int DKDamageMultiplierMaxRate => _slots[16676 - FirstSlot];

    /// <summary><c>DLDamageMultiplierMaxRate</c> —— 原版槽 <c>a1[16677]</c>（部署件 500）。</summary>
    public int DLDamageMultiplierMaxRate => _slots[16677 - FirstSlot];

    /// <summary><c>RFDamageMultiplierMaxRate</c> —— 原版槽 <c>a1[16678]</c>（部署件 500）。</summary>
    public int RFDamageMultiplierMaxRate => _slots[16678 - FirstSlot];

    /// <summary><c>GLDamageMultiplierMaxRate</c> —— 原版槽 <c>a1[16679]</c>（部署件 500）。</summary>
    public int GLDamageMultiplierMaxRate => _slots[16679 - FirstSlot];

    /// <summary><c>SLDamageMultiplierMaxRate</c> —— 原版槽 <c>a1[16680]</c>（部署件 500）。</summary>
    public int SLDamageMultiplierMaxRate => _slots[16680 - FirstSlot];

    /// <summary><c>DarkSpiritRangeAttackRate</c> —— 原版槽 <c>a1[16681]</c>（部署件 30）。</summary>
    public int DarkSpiritRangeAttackRate => _slots[16681 - FirstSlot];

    /// <summary><c>DarkSpiritCriticalDamageRate</c> —— 原版槽 <c>a1[16682]</c>（部署件 30）。</summary>
    public int DarkSpiritCriticalDamageRate => _slots[16682 - FirstSlot];

    /// <summary><c>DarkSpiritExcellentDamageRate</c> —— 原版槽 <c>a1[16683]</c>（部署件 0）。</summary>
    public int DarkSpiritExcellentDamageRate => _slots[16683 - FirstSlot];

    /// <summary><c>DarkSpiritAttackSuccessRateConstA</c> —— 原版槽 <c>a1[16694]</c>（部署件 1000）。</summary>
    public int DarkSpiritAttackSuccessRateConstA => _slots[16694 - FirstSlot];

    /// <summary><c>MuunRangeAttackRate</c> —— 原版槽 <c>a1[16697]</c>（部署件 0）。</summary>
    public int MuunRangeAttackRate => _slots[16697 - FirstSlot];

    /// <summary><c>MuunCriticalDamageRate</c> —— 原版槽 <c>a1[16698]</c>。★ 部署件<b>无此键</b> ⇒ 第三参 0。</summary>
    public int MuunCriticalDamageRate => _slots[16698 - FirstSlot];

    /// <summary><c>MuunExcellentDamageRate</c> —— 原版槽 <c>a1[16699]</c>（部署件 0）。</summary>
    public int MuunExcellentDamageRate => _slots[16699 - FirstSlot];

    /// <summary><c>SatanIncDamageConstA</c> —— 原版槽 <c>a1[16706]</c>（部署件 30）。</summary>
    public int SatanIncDamageConstA => _slots[16706 - FirstSlot];

    /// <summary><c>AngelDecDamageConstA</c> —— 原版槽 <c>a1[16711]</c>（部署件 20）。</summary>
    public int AngelDecDamageConstA => _slots[16711 - FirstSlot];

    /// <summary><c>DarkHorseDecDamageConstA</c> —— 原版槽 <c>a1[16714]</c>。
    /// ★ 部署件该行被 <c>//</c> 注释 ⇒ <b>无此键</b>，读第三参 0（注释里的 30 不生效）。</summary>
    public int DarkHorseDecDamageConstA => _slots[16714 - FirstSlot];

    /// <summary><c>DarkHorseDecDamageConstB</c> —— 原版槽 <c>a1[16715]</c>。★ 同上（部署件注释行）。</summary>
    public int DarkHorseDecDamageConstB => _slots[16715 - FirstSlot];

    /// <summary><c>MariaDecDamageConstA</c> —— 原版槽 <c>a1[16717]</c>（部署件 30）。</summary>
    public int MariaDecDamageConstA => _slots[16717 - FirstSlot];

    /// <summary><c>ComboDamageConstA</c> —— 原版槽 <c>a1[16718]</c>（部署件 2）。</summary>
    public int ComboDamageConstA => _slots[16718 - FirstSlot];

    /// <summary><c>ComboDamageConstB</c> —— 原版槽 <c>a1[16719]</c>（部署件 1）。</summary>
    public int ComboDamageConstB => _slots[16719 - FirstSlot];

    /// <summary><c>EarthquakeDamageConstA</c> —— 原版槽 <c>a1[16720]</c>（部署件 10）。</summary>
    public int EarthquakeDamageConstA => _slots[16720 - FirstSlot];

    /// <summary><c>ElectricSparkDamageConstA</c> —— 原版槽 <c>a1[16723]</c>（部署件 10）。</summary>
    public int ElectricSparkDamageConstA => _slots[16723 - FirstSlot];

    /// <summary><c>DLSkillDamageConstA</c> —— 原版槽 <c>a1[16725]</c>（部署件 25）。</summary>
    public int DLSkillDamageConstA => _slots[16725 - FirstSlot];

    /// <summary><c>DLSkillDamageConstB</c> —— 原版槽 <c>a1[16726]</c>（部署件 50）。</summary>
    public int DLSkillDamageConstB => _slots[16726 - FirstSlot];

    /// <summary><c>DuelElementalDamageRate</c> —— 原版槽 <c>a1[17146]</c>（部署件 60）。</summary>
    public int DuelElementalDamageRate => _slots[17146 - FirstSlot];

    /// <summary><c>GensElementalDamageRate</c> —— 原版槽 <c>a1[17147]</c>（部署件 60）。</summary>
    public int GensElementalDamageRate => _slots[17147 - FirstSlot];

    /// <summary><c>CustomArenaElementalDamageRate</c> —— 原版槽 <c>a1[17148]</c>（部署件 50）。</summary>
    public int CustomArenaElementalDamageRate => _slots[17148 - FirstSlot];

    /// <summary><c>ChaosCastleElementalDamageRate</c> —— 原版槽 <c>a1[17149]</c>（部署件 50）。</summary>
    public int ChaosCastleElementalDamageRate => _slots[17149 - FirstSlot];

    /// <summary><c>IllusionTempleElementalDamageRate</c> —— 原版槽 <c>a1[17150]</c>（部署件 50）。</summary>
    public int IllusionTempleElementalDamageRate => _slots[17150 - FirstSlot];

    /// <summary><c>CastleSiegeElementalDamageRate1</c> —— 原版槽 <c>a1[17151]</c>（部署件 40）。</summary>
    public int CastleSiegeElementalDamageRate1 => _slots[17151 - FirstSlot];

    /// <summary><c>CastleSiegeElementalDamageRate2</c> —— 原版槽 <c>a1[17152]</c>（部署件 0）。</summary>
    public int CastleSiegeElementalDamageRate2 => _slots[17152 - FirstSlot];

    /// <summary><c>GeneralElementalDamageRatePvP</c> —— 原版槽 <c>a1[17153]</c>（部署件 100）。</summary>
    public int GeneralElementalDamageRatePvP => _slots[17153 - FirstSlot];

    /// <summary><c>GeneralElementalDamageRatePvM</c> —— 原版槽 <c>a1[17154]</c>（部署件 100）。</summary>
    public int GeneralElementalDamageRatePvM => _slots[17154 - FirstSlot];


    // ══════════════════════════════════════════════════════════════════
    //  装载
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 从部署件装载。文件缺失 / 读取失败 / 解析失败一律 ⇒ 空表 + Warn，
    /// <b>不抛</b>（与 <see cref="SkillInfoTable.Load"/> 同款降级；原版这里是硬读，打开失败即静默全 0）。
    /// </summary>
    public static CharacterInfoTable Load(string path, ServerLog? log, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            error = $"Character.dat 缺失：{path}";
            log?.Warn($"[CharacterInfoTable] {error} ⇒ 全槽取原版第三参（整型多 0 / 恢复率 1.0），PvP/PvM 倍率静默空转");
            return new CharacterInfoTable();
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception)
        {
            error = $"读文件失败：{path}（{exception.GetType().Name}: {exception.Message}）";
            log?.Warn($"[CharacterInfoTable] {error}");
            return new CharacterInfoTable();
        }

        CharacterInfoTable table = Parse(text);
        if (table.LoadedKeyCount == 0)
        {
            error = $"未解析出任一键：{path}";
            log?.Warn($"[CharacterInfoTable] {error}");
        }
        else
        {
            log?.Info($"[CharacterInfoTable] 已加载 {path}：{table.LoadedKeyCount}/{SiteCount} 键" +
                (table.MissingKeyCount > 0 ? $"（落空 {table.MissingKeyCount}，多为原版整族裁剪面）" : string.Empty));
        }

        return table;
    }

    /// <summary>按原文解析（不做 IO）。逐站点按 <see cref="Site.Default"/> 兜底。</summary>
    public static CharacterInfoTable Parse(string text)
    {
        var table = new CharacterInfoTable();
        var values = ProfileFile.Read(text);
        var missing = new List<string>();
        int loaded = 0;

        foreach (Site site in Sites)
        {
            int index = site.Slot - FirstSlot;
            if (values.TryGet(site.Key, out string? raw))
            {
                table._slots[index] = site.Kind switch
                {
                    SiteKind.Int => ParseProfileInt(raw, site.Default),
                    SiteKind.Float => BitConverter.SingleToInt32Bits((float)ParseProfileDouble(raw)),
                    SiteKind.TruncatedStringInt => TruncateToInt(ParseProfileDouble(raw), site.Correction),
                    _ => site.Default,
                };
                loaded++;
            }
            else
            {
                // 缺键 ⇒ 原版第三参（整型 = 0/1；浮点 = "1.0" 的位型；Nova = "1.0" 截断后的 1）。
                table._slots[index] = site.Default;
                missing.Add(site.Key);
            }
        }

        table.LoadedKeyCount = loaded;
        table.MissingKeys = missing;
        return table;
    }

    /// <summary>
    /// <c>(int)atof(...)</c> 的等价：向零截断；截断值 0 时回填 <paramref name="correction"/>
    /// （原版 <c>if (!(int)v) a1[...] = 27/6/2;</c>）。NaN/越界按 x64 <c>cvttsd2si</c> 的
    /// <c>INT_MIN</c> 处理（非 0 ⇒ 不触发回填）。
    /// </summary>
    private static int TruncateToInt(double value, int correction)
    {
        if (double.IsNaN(value) || value < int.MinValue || value > int.MaxValue)
        {
            return int.MinValue;
        }

        int truncated = (int)value;
        return truncated == 0 ? correction : truncated;
    }

    /// <summary>
    /// <b><c>GetPrivateProfileIntA</c> 的等价数值解析</b>（判据 = 本机 kernel32 实测 40 例，
    /// 与 <see cref="SkillInfoTable"/> 逐条同实现）。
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
    ///   ★ 与「有值但无数字」不同：<c>"abc"</c> ⇒ <b>0</b>（不是第三参）。</item>
    /// <item>可选 <b>前导 <c>+</c> / <c>-</c></b>；单独一个 <c>+</c>/<c>-</c> ⇒ 0；符号后不允许空白。</item>
    /// <item>进制前缀<b>只认小写</b>：<c>0x</c> ⇒ 16、<c>0b</c> ⇒ 2、<c>0o</c> ⇒ 8；
    ///   <c>0X/0B/0O</c> 大写不认（当十进制读到 <c>'0'</c> 即停）。</item>
    /// <item><b>没有 C 风格的「前导 0 = 八进制」</b>：<c>"010"</c> ⇒ <b>10</b>。</item>
    /// <item>逐位累加，<b>遇到第一个非该进制的字符即停</b>（<c>"12abc"</c> ⇒ 12、<c>"12.9"</c> ⇒ 12）。</item>
    /// <item>累加器是 <b>32 位无符号、溢出即回绕</b>，最后按 <c>int32</c> 解释；负号在回绕后取补。</item>
    /// </list>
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

    /// <summary>
    /// <b><c>atof</c>（C locale <c>strtod</c>）的等价解析</b> —— 4 个恢复率族与 3 个 Nova 族走这条。
    ///
    /// <para><b>实测文法</b>：跳过前导空白 → 可选 <c>+</c>/<c>-</c> → 数字与至多一个小数点 →
    /// 可选 <c>e/E</c> 指数；<b>取最长的合法数值前缀</b>，其后字符一律忽略
    /// （<c>"0.037"</c> ⇒ 0.037、<c>"12abc"</c> ⇒ 12、<c>"abc"</c> ⇒ 0.0、
    /// <c>""</c> ⇒ 0.0 —— ★ 与整型的空串语义不同，这里<b>不会</b>回落到第三参）；
    /// 一个数字都没有 ⇒ <b>0.0</b>。</para>
    /// <para>★ 缺键时的 <c>"1.0"</c> 由调用方的 <see cref="Site.Default"/> 承载（<b>不</b>经本函数）。</para>
    /// </summary>
    private static double ParseProfileDouble(string? raw)
    {
        if (raw is null)
        {
            return 0.0;
        }

        int index = 0;
        while (index < raw.Length && char.IsWhiteSpace(raw[index]))
        {
            index++;
        }

        int start = index;
        if (index < raw.Length && raw[index] is '+' or '-')
        {
            index++;
        }

        int digits = 0;
        while (index < raw.Length && char.IsAsciiDigit(raw[index]))
        {
            index++;
            digits++;
        }

        if (index < raw.Length && raw[index] == '.')
        {
            index++;
            while (index < raw.Length && char.IsAsciiDigit(raw[index]))
            {
                index++;
                digits++;
            }
        }

        if (digits == 0)
        {
            return 0.0;
        }

        int mantissaEnd = index;
        if (index < raw.Length && raw[index] is 'e' or 'E')
        {
            index++;
            if (index < raw.Length && raw[index] is '+' or '-')
            {
                index++;
            }

            int exponentDigits = 0;
            while (index < raw.Length && char.IsAsciiDigit(raw[index]))
            {
                index++;
                exponentDigits++;
            }

            if (exponentDigits == 0)
            {
                index = mantissaEnd;
            }
        }

        return double.TryParse(raw.AsSpan(start, index - start), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double value) ? value : 0.0;
    }

    // ══════════════════════════════════════════════════════════════════
    //  INI 取值 —— 复刻 Win32 profile 读取的实测判据
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// <c>[GameServerInfo]</c> 节的最小解析器（本件只有一个节）。
    ///
    /// <para><b>四条实测判据</b>（本机 kernel32 实测，与 <c>Skill.dat</c> 同夹具）：</para>
    /// <list type="number">
    /// <item>节名与键名都<b>去首尾空白后大小写不敏感</b>比较。</item>
    /// <item>同键重复 ⇒ <b>先出现的胜</b> —— 本部署件的 <c>CSElementalDamageRateToAL</c> 重复 15 行，
    ///   首现值 100 即生效值。</item>
    /// <item>同名节重复出现 ⇒ <b>只读第一段</b>。</item>
    /// <item><c>;</c> 与 <c>#</c> 开头的行都是注释；本件另有 <c>//DarkHorseDecDamageConstA/B</c> 两行
    ///   形如键值但键名以 <c>//</c> 开头 ⇒ 显式跳过（装载器请求的是 <c>DarkHorseDecDamageConstA</c>，
    ///   与 <c>//DarkHorse…</c> 不同名 ⇒ 两种处理同结果：该键缺失）。</item>
    /// </list>
    /// </summary>
    private sealed class ProfileFile
    {
        /// <summary>节名（原版调用点第一实参字面量，<c>shard_016.json</c> 键 <c>0x140446410</c>）。</summary>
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

                if (line.StartsWith("//", StringComparison.Ordinal))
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
