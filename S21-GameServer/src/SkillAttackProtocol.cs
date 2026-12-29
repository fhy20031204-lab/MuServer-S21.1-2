using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 技能攻击 / 反外挂码族（<b>地址簇</b> <c>0x140482D60..0x140484450</c>，2026-10-18 第三批）——
/// **7 个 CG 一级码的帧层 + 技能号归一化 + 门序**。
///
/// <para><b>为什么这 7 码是一批（三条线索）</b>：</para>
/// <list type="number">
/// <item><b>地址邻接</b>：<c>0x140482D60..0x140484450</c>（跨度 +0x16F0），段内无外族插入。</item>
/// <item><b>共享被调</b>（离线直出，6/7 起）：<c>sub_140464860</c> <b>6/7</b> ·
/// <c>sub_140463800</c> 4/7 · <c>sub_1402A52E0</c> 4/7 · <c>sub_1402BBC70</c> 4/7 ·
/// <c>sub_14034FC50</c> 4/7 · <c>sub_1402BC810</c> 4/7。</item>
/// <item><b>语义</b>：<c>0x19</c>/<c>0x1E</c> 直接调 Lua 钩子 <c>BridgeFunction_OnValidateSkillUse</c>；
/// <c>0x59</c> 自报 <c>[GCSkillActionRecv][Error] Skill Index:%d</c> 与
/// <c>Try Attack In Not Attack Area … errortype = %d</c>。</item>
/// </list>
///
/// <para><b>★★ 族内两个关键件</b>：</para>
/// <list type="bullet">
/// <item><b><c>sub_140464860</c>（6/7，脊柱）= 技能号归一化器</b>：
/// <c>58 → 40</c> · <c>395 → 392</c> · <c>&gt;= 3000 (0xBB8) ⇒ 无效（return 0）</c>，
/// 然后以归一化后的号去 <c>obj+1008</c>（技能表指针）按 <c>2 字节/项</c> 取。
/// ⇒ 本类 <see cref="NormalizeSkillIndex"/> **逐字照抄**这三条。</item>
/// <item><b><c>sub_14034FC50</c>（4/7）= 决斗观战门</b> —— 与本仓已实装的
/// <see cref="ItemGetGuards"/> 里那条**同一函数**（0x22 的 S21 三关之一）。
/// ⇒ 本族不需要新写守卫，直接复用。</item>
/// </list>
///
/// <para><b>帧常量（一手）</b>：<c>0x59</c> 的栈上常量 <c>n18089665 = 0x011406C1</c> ⇒
/// <b><c>C1 06 14 01</c></b>（len 6 / head 0x14 / sub 0x01）。其余 6 码在本轮取到的伪码里
/// **没有 &gt;0xFFFF 的帧常量**（它们的回帧若存在，走的是 <c>sub_14048E280</c> 之类的通用发送器，
/// 帧字节由参数拼成）—— 故本轮只对 0x59 的常量下断言，其余登记为未取证。</para>
///
/// <para><b>⚠ 实装边界（诚实登记，勿读成「战斗已实装」）</b>：</para>
/// <list type="bullet">
/// <item><c>0x1B</c> 技能取消 —— <b>结构已全解</b>：五重门 → 读**大端**技能号 <c>[3..4]</c> →
/// <c>&gt;= 0xBB8</c> 或技能记录 <c>+288 &gt; 0xBB7</c> ⇒ 传 <c>0xFFFFFFFF</c>，否则传该字段 →
/// <c>sub_140353530</c>（= <see cref="EffectInstances.Remove"/> 的原版）。**无回帧**。
/// ⚠ 但「技能号 → effect 实例」那一步要 <c>3000 × 2584B</c> 的技能表（<c>n3000_0</c>），
/// 本重写版的技能表模型未覆盖该字段 ⇒ **本轮只做实到解析与判定，不落 effect 摘除**。</item>
/// <item><c>0x19</c>/<c>0x1E</c> 技能攻击 —— 伤害/命中/死亡帧在
/// <see cref="CombatPipeline"/> 里仍是带计数器的诚实桩（§P1），本族只提供入口与门序。
/// ★ <b>接线轮订正（2026-10-24）</b>：<c>0x19</c> 的实现体 = <c>sub_140483370</c>
/// （<b>不是</b>簇首 <c>sub_140482D60</c> —— 分发器 <c>sub_1404162C0</c> 的 <c>case 211LL</c>
/// 即 <c>0xD3</c> 才指簇首，见 shard_016 与 docs/技能攻击族_地址簇取证_2026-10-18.md:24/:29）；
/// 其帧布局已落 <see cref="TryParseSkillAttack"/>，宿主 <c>HandleSkillAttack</c> 调释放门链
/// 但<b>不强制裁决</b>（原版每条拒绝支都是裸 return ⇒ 两侧都不发帧）。</item>
/// <item><c>0xD3</c>/<c>0x4A</c>/<c>0xB0</c> —— 帧层已定位，业务分支待接线。</item>
/// </list>
/// </summary>
internal static class SkillAttackProtocol
{
    // ---- 内码（= 原版分发器 case 值）----
    public const byte CgSkillAttack = 0x19;
    public const byte CgSkillCancel = 0x1B;
    public const byte CgDurationSkillAttack = 0x1E;
    public const byte CgRageFighterSkillAttack = 0x4A;
    public const byte CgSkillActionError = 0x59;
    public const byte CgBeattack = 0xD3;
    public const byte CgUnknownB0 = 0xB0;

    /// <summary>技能号有效上限（原版 <c>n0xBB8 = 3000</c>：<c>&gt;= 0xBB8</c> 一律无效）。</summary>
    public const int SkillIndexLimit = 3000;

    /// <summary>
    /// 技能记录 <c>+288</c> = <b>该技能挂的 effect Index</b>（不是时长）。一手三处：
    /// ① <c>sub_140483C60</c> L13-24 取出后原样传给 <c>sub_140353530</c>，而后者第 3 参按
    /// <c>≤ 0x1F3</c> 做反查表索引（<c>3*index</c> → 槽 → 槽内 <c>+8 == index</c>）⇒ 是 Index；
    /// ② <c>sub_140469CC0</c>（ManaShield）把同一字段作为 <c>sub_140352EE0</c> 的第 4 参（Index，域 ≤ 0x1F3）；
    /// ③ <c>0x1F3</c> 正是 Effect 表行号上限。⇒ 2026-10-30 第五刀把旧名「Duration」订正掉。
    /// </summary>
    public const int SkillRecordEffectIndexOffset = 288;

    /// <summary>技能记录里「记录自己的技能号」字段的偏移（一手 <c>sub_140483C60</c> L17：<c>*(_DWORD*)(rec + 0)</c>）。</summary>
    public const int SkillRecordIdOffset = 0;

    /// <summary>
    /// 记录自校验上限（一手 <c>sub_140483C60</c> L17：<c>*(_DWORD*)(rec) &gt; 0xBB7 ⇒ 传哨兵</c>）。
    /// <para>★ 2026-10-30 订正：这不是「时长的上限」，是<b>记录 +0 那个自号字段</b>的上限。
    /// 本仓此前把它套在 <c>+288</c> 的时长值上，且把技能号先过一遍归一化器 —— 两处都与实现体不符。</para>
    /// </summary>
    public const int SkillRecordIndexLimit = 0xBB7;

    /// <summary>effect Index 哨兵 —— 原生 <c>0xFFFFFFFF</c>（<c>&gt; 0x1F3</c> ⇒ <c>sub_140353530</c> 直接 return 0）。</summary>
    public const uint EffectIndexSentinel = 0xFFFFFFFF;

    private static readonly byte[] FamilyCodes =
    {
        CgSkillAttack, CgSkillCancel, CgDurationSkillAttack,
        CgRageFighterSkillAttack, CgSkillActionError, CgBeattack, CgUnknownB0,
    };

    public static bool IsFamilyCode(byte code) => Array.IndexOf(FamilyCodes, code) >= 0;

    /// <summary>内码 → 客户端 wire 码（台账 <c>client_code</c> 列）。</summary>
    public static byte WireCode(byte code) => code switch
    {
        CgSkillAttack => 0x32,
        CgSkillCancel => 0x1B,
        CgDurationSkillAttack => 0x1E,
        CgRageFighterSkillAttack => 0xCA,
        CgSkillActionError => 0x59,
        CgBeattack => 0x24,
        CgUnknownB0 => 0xB0,
        _ => 0,
    };

    /// <summary>
    /// 技能号归一化 —— 原版 <c>sub_140464860</c>（簇内 6/7 的脊柱）前 10 行**逐字照抄**：
    /// <c>58 ⇒ 40</c> · <c>395 ⇒ 392</c> · <c>&gt;= 3000 ⇒ 无效</c>。
    /// <para>★ 注意后两条的顺序：原版先判 <c>395</c> 改写成 <c>392</c>，**再**判 <c>&gt;= 0xBB8</c>；
    /// 而 <c>58</c> 走的是 <c>if / else</c> 的另一支 ⇒ 三者互不影响，顺序照抄即可。</para>
    /// </summary>
    public static bool TryNormalizeSkillIndex(int raw, out int normalized)
    {
        normalized = raw;
        if (raw == 58)
        {
            normalized = 40;
            return true;
        }

        if (raw == 395)
        {
            normalized = 392;
        }

        return normalized < SkillIndexLimit;
    }

    /// <summary>
    /// <c>0x1B</c> 技能取消的技能号解析 —— **大端** u16 @<c>[3..4]</c>
    /// （原版 <c>p[4] | (p[3] &lt;&lt; 8)</c>，注意是 <c>p[4]</c> 做低字节）。
    /// </summary>
    public static bool TryParseSkillCancel(ReadOnlySpan<byte> frame, out int skillIndex)
    {
        skillIndex = 0;
        if (frame.Length < 5)
        {
            return false;
        }

        skillIndex = frame[4] | (frame[3] << 8);
        return true;
    }

    /// <summary>
    /// ★ <c>0x1E</c> 持续技能攻击的技能号 —— <b>拆在两处的 12 位字段</b>：
    /// <c>skill = pkt[7] &lt;&lt; 8 | pkt[12]</c>
    /// （一手 <c>sub_140483860</c> L61：<c>n40 = *(U8*)(pkt+12) | (*(U8*)(pkt+7) &lt;&lt; 8)</c>）。
    /// <para>⇒ 帧至少要 <c>13</c> 字节（要摸到 <c>[12]</c>）。这一支的号<strong>不是</strong>大端连续 u16，
    /// 也<strong>不是</strong> 0x1B 那种 <c>[3..4]</c> —— 三个码三种读法，抄错一个字段就全族错位。</para>
    /// </summary>
    public static bool TryParseDurationSkillAttack(ReadOnlySpan<byte> frame, out int rawSkill)
    {
        rawSkill = 0;
        if (frame.Length < DurationSkillAttackMinFrameLength)
        {
            return false;
        }

        rawSkill = frame[12] | (frame[7] << 8);
        return true;
    }

    /// <summary>
    /// ★ <c>0x4A</c> 狂战士技能攻击的技能号 —— 同样是拆开的两字节，但位置不同：
    /// <c>skill = pkt[4] &lt;&lt; 8 | pkt[6]</c>（一手 <c>sub_140483CF0</c> L27：
    /// <c>*(U8*)(pkt+6) | (*(U8*)(pkt+4) &lt;&lt; 8)</c>）。
    /// <para>⇒ 帧至少要 <c>7</c> 字节。旧登记只写了「原版读 [4]/[6]」，这一轮把<strong>谁高谁低</strong>
    /// 也钉住：<c>[4]</c> 是高字节、<c>[6]</c> 是低字节。</para>
    /// </summary>
    public static bool TryParseRageFighterSkillAttack(ReadOnlySpan<byte> frame, out int rawSkill)
    {
        rawSkill = 0;
        if (frame.Length < RageFighterMinFrameLength)
        {
            return false;
        }

        rawSkill = frame[6] | (frame[4] << 8);
        return true;
    }

    /// <summary>
    /// 0x1E 在 <c>obj+128 != 1</c> 支里查的是<b>每对象</b>持续技能数组：
    /// <c>obj+1000 + 32 × skill</c>，再看记录 <c>+12</c>（u16）是不是 <c>0xFFFF</c> 空槽哨兵。
    /// <para>★ 第八轮订正：该支把<b>技能号当槽下标</b>直接用（一手 <c>sub_140483860</c> L61..65），
    /// 而 <c>sub_1404644B0</c> 侧证明 <c>obj+1000</c> 是 <b>82 槽</b>找空位的数组 —— 同一指针两种下标口径，
    /// 且 <c>obj+128 != 1</c> 对象的数组<b>分配长度未取证</b>（技能号可达 0xBB7）⇒ 该支继续只登记不裁决；
    /// <c>obj+128 == 1</c> 支走 <c>sub_140464860</c>，已由 <see cref="ObjectSkillList"/> 数据驱动。</para>
    /// </summary>
    public const int DurationSkillArrayOffset = 1000;
    public const int DurationSkillRecordStride = 32;
    public const int DurationSkillValidField = 12;

    // ================================================================
    //  ★ 接线轮（2026-10-24）：0x19 技能攻击帧解析
    //  一手实现体 = <c>sub_140483370</c>（shard_017 全文，5791B）—— ⚠ **不是** 地址簇首
    //  <c>sub_140482D60</c>，那个是 <c>0xD3</c>（分发器 <c>case 211LL → sub_140482D60</c>，
    //  shard_016 的 <c>sub_1404162C0</c> 逐字；归属表见 docs/技能攻击族_地址簇取证_2026-10-18.md:24/:29）。
    // ================================================================

    /// <summary>0x19 帧最小长度（原版体只读 <c>a2[3]/[4]/[5]/[6]</c> ⇒ 7 字节即可全覆盖；短帧不读）。</summary>
    public const int SkillAttackMinFrameLength = 7;

    /// <summary>0x1E 要摸到 <c>[12]</c> ⇒ 至少 <b>13</b> 字节；0x4A 要摸到 <c>[6]</c> ⇒ 至少 <b>7</b> 字节。
    /// ★ 这两个数是从「字段位置」推出来的<strong>下限</strong>，不是原版有的长度门（原版没有）。</summary>
    public const int DurationSkillAttackMinFrameLength = 13;
    public const int RageFighterMinFrameLength = 7;

    /// <summary>目标号高字节偏移（一手：<c>n0x6590 = a2[5] | (a2[3] &lt;&lt; 8)</c>，sub_140483370 中段）。</summary>
    public const int SkillAttackTargetHighOffset = 3;

    /// <summary>目标号低字节偏移（同上，<b>跳过</b> [4] —— 两支 u16 是<b>交错</b>存放的，非连续）。</summary>
    public const int SkillAttackTargetLowOffset = 5;

    /// <summary>技能号高字节偏移（一手：<c>n40 = a2[6] | (a2[4] &lt;&lt; 8)</c>，sub_140483370 后段）。</summary>
    public const int SkillAttackSkillHighOffset = 4;

    /// <summary>技能号低字节偏移（同上，跳过 [5]）。</summary>
    public const int SkillAttackSkillLowOffset = 6;

    /// <summary>目标槽号上界（一手：<c>(unsigned int)n0x6590 &gt;= 0x6590 ⇒ return</c>）。</summary>
    public const int SkillAttackTargetBound = 0x6590;

    /// <summary>
    /// <c>0x19</c> 技能攻击帧解析 —— 两条<b>交错</b>的大端 u16：
    /// <c>目标号 = [3]&lt;&lt;8 | [5]</c> · <c>技能号 = [4]&lt;&lt;8 | [6]</c>（逐字照抄
    /// <c>sub_140483370</c> 的两条取字节表达式）。
    /// <para>★ <b>帧里没有坐标</b>：判距用的是<b>对象表</b>两侧的 <c>+352/+354</c>
    /// （<c>*(__int16*)(p_n0x658F+352/354)</c> 与 <c>v9+352/354</c>），不是帧字段 ⇒
    /// 宿主侧坐标必须从 <see cref="GameObject"/> 的 <c>X</c>/<c>Y</c> 取，不得编帧内偏移。</para>
    /// <para>⚠ 帧 <c>[7]</c> 及以后（原版尾段可能挂多目标三元组，见 <c>0xD3</c> 的
    /// <c>3k+13/3k+15</c> 目标环）在本实现体<b>一次都没读</b> ⇒ 不据旁证落偏移，登记为未取证。</para>
    /// </summary>
    public static bool TryParseSkillAttack(ReadOnlySpan<byte> frame, out int skillIndex, out int targetIndex)
    {
        skillIndex = 0;
        targetIndex = 0;
        if (frame.Length < SkillAttackMinFrameLength)
        {
            return false;
        }

        targetIndex = (frame[SkillAttackTargetHighOffset] << 8) | frame[SkillAttackTargetLowOffset];
        skillIndex = (frame[SkillAttackSkillHighOffset] << 8) | frame[SkillAttackSkillLowOffset];
        return true;
    }

    // —— 0x19 接线轮观察面计数器（「数字要数不要记」）——

    /// <summary>0x19 帧解析成功次数（进入门链前的帧层账）。</summary>
    public static int SkillAttackFramesParsed { get; internal set; }

    /// <summary>0x19 短帧解析失败次数（原版无长度门，此处防御性拒 ⇒ 计数登记）。</summary>
    public static int SkillAttackParseFailures { get; internal set; }

    /// <summary>0x19 释放门链判「拒」的次数（★ 该裁决目前<b>不用于改变对外行为</b>，仅记账）。</summary>
    public static int SkillAttackGateRejected { get; internal set; }

    /// <summary>0x19 释放门链判「过」的次数。</summary>
    public static int SkillAttackGatePassed { get; internal set; }

    /// <summary>0x19 释放门链<b>求值抛异常</b>的次数（★ 该支按宽容放行 ⇒ 与接线前逐字同形；非零即需查）。</summary>
    public static int SkillAttackGateFaults { get; internal set; }

    /// <summary>0x1E / 0x4A 各自「帧解析成功」的次数。</summary>
    public static int DurationFramesParsed { get; internal set; }
    public static int RageFighterFramesParsed { get; internal set; }

    /// <summary>0x1B（技能取消）帧解析成功的次数 / 前缀门拒 / 走到 effect 摘除腿的次数 / 取到 Index 哨兵的次数。</summary>
    public static int CancelFramesParsed { get; internal set; }
    public static int CancelGateRejected { get; internal set; }
    public static int CancelEffectLegReached { get; internal set; }
    public static int CancelSentinelEffectIndexes { get; internal set; }

    /// <summary>0x1B 摘除成功 / 表里没有该 Index 的次数。</summary>
    public static int CancelEffectsRemoved { get; internal set; }
    public static int CancelEffectNotPresent { get; internal set; }

    /// <summary>0x1B 摘除成功但客户端 Buff 帧未发（<c>sub_140354C90</c> / <c>sub_140357200</c> 的 781 行 per-class 帧未建模）。</summary>
    public static int CancelEffectFramesSkipped { get; internal set; }

    /// <summary>0x1E 被原生前缀门拒掉的次数（门序里任何一条命中都算，具体哪条写进日志）。</summary>
    public static int DurationGateRejected { get; internal set; }

    /// <summary>0x4A 被其前缀门拒掉的次数（它的门序与 0x1E <b>不同</b>，见 handler 注）。</summary>
    public static int RageFighterGateRejected { get; internal set; }

    /// <summary>0x1E 停在「每对象持续技能数组未建模」这一格的次数。</summary>
    public static int DurationStalledOnModel { get; internal set; }

    /// <summary>0x4A 停在「2584B 记录里 <c>+10</c>/<c>+12</c> 两个未对齐 u16 无权威来源」这一格的次数。</summary>
    public static int RageFighterStalledOnModel { get; internal set; }

    /// <summary>
    /// 两条码合计的「停在未建模数据件」次数（= 上两项之和，保留是给台账/门当汇总用）。
    /// 这条不是失败计数，是「入口与门序已接、effect 未接」的差额账。
    /// </summary>
    public static int SkillEffectStalledOnModel { get; internal set; }

    /// <summary>★ 第八轮：0x1E 走到「查每对象技能表」这一步但<b>查不到</b>的次数
    /// （原生 <c>sub_140464860</c> 返 0 ⇒ 整支静默）。这是真裁决，不是停在模型缺口。</summary>
    public static int DurationSkillUnknown { get; internal set; }

    /// <summary>★ 第八轮：0x1E 技能表<b>查到</b>记录项的次数（= 过了原生的「会不会这一招」门）。
    /// 查到之后仍会停在下一格（Lua veto + <c>sub_140463ED0</c> 资格判定 + <c>sub_14041FB30</c>
    /// 广播帧未取证），那一格记 <see cref="SkillEffectStalledOnModel"/>。</summary>
    public static int DurationSkillKnown { get; internal set; }

    /// <summary>★ 第八轮：选角装载累计写入技能表的槽数与按需求门丢掉的条数（供台架与巡检读）。</summary>
    public static int DurationSkillListSlotsLoaded { get; internal set; }
    public static int DurationSkillListRejectedByRequirement { get; internal set; }

    /// <summary>★ 第九轮：0x4A 按原生 L34 无条件写 <c>obj+1074 = rec+10</c>（族归并号）的次数。</summary>
    public static int RageFighterSkillWritten { get; internal set; }

    /// <summary>★ 第九轮：<c>obj+128 != 1</c> 短路支写 <c>obj+1020/1028</c> 的次数。</summary>
    public static int RageFighterCastSlotWritten { get; internal set; }

    /// <summary>★ 第九轮：<c>obj+128 == 1</c> 时要过 <c>obj+3768</c> 那条 AntiHack 链，
    /// 而链上的 <c>sub_1402BC810</c>（对象动画时钟）与整条 <c>sub_1402BBC70</c>（11,783 B 多支）未建模 ⇒
    /// 只计数、不写 <c>obj+1020/1028</c>，也**不拿本仓已有的 BasicDelay 单支冒充整链**。</summary>
    public static int RageFighterAntiHackChainMissing { get; internal set; }

    public static void AddDurationSkillListLoads(int slots, int rejected)
    {
        DurationSkillListSlotsLoaded = checked(DurationSkillListSlotsLoaded + slots);
        DurationSkillListRejectedByRequirement = checked(DurationSkillListRejectedByRequirement + rejected);
    }

    /// <summary>
    /// 0x19 门链收尾的 Lua 钩子 <c>BridgeFunction_OnValidateSkillUse</c> 判「否决」的次数。
    /// 一手：该全局名在实现体 <c>sub_140483370</c> 的字符串引用表内（<c>gs_kw</c> 命中），
    /// 布尔语义 = <c>false/0</c> 否决（<c>ScriptCore.lua:161-172</c>）。
    /// </summary>
    public static int SkillAttackLuaVetoes { get; internal set; }

    /// <summary>0x19 尾支实际落伤害的次数（含怪物与玩家目标）。</summary>
    public static int SkillAttackDamageApplied { get; internal set; }

    /// <summary>0x19 尾支在命中/伤害型/脚本/身份门前放弃的次数。</summary>
    public static int SkillAttackDamageSkipped { get; internal set; }

    /// <summary>0x19 伤害尾支求值抛异常的次数（★ 该支按静默放弃 ⇒ 不炸会话线程；非零即需查）。</summary>
    public static int SkillAttackDamageFaults { get; internal set; }

    /// <summary>复位本族全部帧层计数（台架同款 <c>ResetCounters</c> 家族）。</summary>
    public static void ResetCounters()
    {
        SkillAttackFramesParsed = 0;
        SkillAttackParseFailures = 0;
        SkillAttackGateRejected = 0;
        SkillAttackGatePassed = 0;
        SkillAttackGateFaults = 0;
        SkillAttackLuaVetoes = 0;
        SkillAttackDamageApplied = 0;
        SkillAttackDamageSkipped = 0;
        SkillAttackDamageFaults = 0;
        DurationFramesParsed = 0;
        RageFighterFramesParsed = 0;
        CancelFramesParsed = 0;
        CancelGateRejected = 0;
        CancelEffectLegReached = 0;
        CancelSentinelEffectIndexes = 0;
        CancelEffectsRemoved = 0;
        CancelEffectNotPresent = 0;
        CancelEffectFramesSkipped = 0;
        DurationGateRejected = 0;
        RageFighterGateRejected = 0;
        DurationStalledOnModel = 0;
        RageFighterStalledOnModel = 0;
        SkillEffectStalledOnModel = 0;
        DurationSkillUnknown = 0;
        DurationSkillKnown = 0;
        DurationSkillListSlotsLoaded = 0;
        DurationSkillListRejectedByRequirement = 0;
        RageFighterSkillWritten = 0;
        RageFighterCastSlotWritten = 0;
        RageFighterAntiHackChainMissing = 0;
    }

    /// <summary>
    /// <c>0x1B</c> 取「要摘除的 effect Index」的<b>逐字照抄</b>（一手 <c>sub_140483C60</c> L13-24，32 行全文见
    /// <c>build/gs-gap-20261030/0x140483C60.txt</c>）：
    /// <code>
    /// skill = p[4] | (p[3] &lt;&lt; 8);                       // 大端：[3] 高、[4] 低（与 0x19 的 [3..5]/[4..6] 又不同）
    /// if ( skill &gt;= 0xBB8 || *(DWORD*)(3000-表 + 2584*skill) &gt; 0xBB7 )  ⇒ 0xFFFFFFFF
    /// else                                                                ⇒ *(DWORD*)(表项 + 288)   // ← Effect Index
    /// </code>
    /// <para>★ 2026-10-30 第五刀订正：<c>+288</c> 不是「时长」，是 <b>Effect 表行号</b> —— 实现体下一步把它原样
    /// 传进 <c>sub_140353530(_, _, index)</c>，那里按 <c>≤ 0x1F3</c> 走 <c>3*index</c> 反查表；同一字段在
    /// <c>sub_140469CC0</c>（ManaShield）里作为 <c>sub_140352EE0</c> 的 Index 形参。上一版「时长」口径作废。</para>
    /// <para>⚠ <b>不做归一化</b>：实现体这里没有 <c>sub_140464860</c>（58⇒40 / 395⇒392 只出现在
    /// 0x19/0x1E/0x4A 那三支）。</para>
    /// <para>⟂ 记录表读不到（<paramref name="readRecordField"/> 为 null）时返回哨兵：原生那条表恒在，
    /// 本仓没有表就是「取不到」⇒ 与 <c>rec+0 &gt; 0xBB7</c> 同一档（fail-closed 同形，不是猜值）。</para>
    /// </summary>
    public static uint ResolveCancelEffectIndex(int rawSkillIndex, Func<int, int, int>? readRecordField)
    {
        if ((uint)rawSkillIndex >= SkillIndexLimit)
        {
            return EffectIndexSentinel;
        }

        if (readRecordField is null)
        {
            return EffectIndexSentinel;
        }

        // 记录 +0 的自号字段：> 0xBB7 ⇒ 这条记录不是这个技能号的 ⇒ 哨兵。
        if (readRecordField(rawSkillIndex, SkillRecordIdOffset) > SkillRecordIndexLimit)
        {
            return EffectIndexSentinel;
        }

        // ★ Index 字段本身**不做**范围检查（原生直接取 +288 原值；> 0x1F3 由摘除函数拒）。
        return unchecked((uint)readRecordField(rawSkillIndex, SkillRecordEffectIndexOffset));
    }

    /// <summary>
    /// <c>0x59</c>/01 尾部那帧（一手 <c>sub_140483F40</c> L143-166，<b>2026-10-30 补齐</b>）：
    /// <c>n18089665 = 0x011406C1</c> ⇒ 头 4 字节 <c>C1 06 14 01</c>。
    /// <para>★ 三点此前记错/未定的，现已定案：</para>
    /// <list type="number">
    /// <item><b>它是「真发出」的帧</b>，不是日志模板：发送点是
    /// <c>sub_14048E280(3*i, 表项索引, &amp;n18089665, 6)</c>，在一张 <b>75 槽 × 6B</b> 的表
    /// （<c>obj+1120</c>，行 = {flag, type, u32 index}）上循环 <c>i = 0..74</c>，只发
    /// <c>flag != 0 且 type ∈ {1,6}</c> 的槽 —— 与公会同族例程 <c>sub_140358A70</c> 的广播是**同一张表、同一形状**
    /// （⇒ 它就是那套 75 格视口表，本仓 <see cref="ViewportTables"/> 已建模）。</item>
    /// <item><b>长度 6 的后两字节不是 0</b>：<c>n18089665</c> 是栈上 <c>int</c>，紧接着的
    /// <c>v38 = BYTE1(n0x6590)</c> 与 <c>n0x6590_1 = n0x6590</c> 正好落在 [4]/[5] ⇒ 帧是
    /// <c>C1 06 14 01 ⟨目标号高字节⟩ ⟨目标号低字节⟩</c>。</item>
    /// <item><b>触发支仍未定案</b>：那条广播在 <c>else</c> 里，而分支值是 <c>if (v7 == 1)</c> 的
    /// <c>v7</c> —— Ghidra 把它标成未初始化的 <c>__int16 r8</c>，本轮没能定住它来自哪个字段
    /// ⇒ <b>本仓不接这个 handler</b>（接了也只能猜分支），构造器先按已证形态就位。</item>
    /// </list>
    /// </summary>
    public static byte[] BuildSkillActionError(int targetIndex) =>
        new byte[] { 0xC1, 0x06, 0x14, 0x01, (byte)(targetIndex >> 8), (byte)targetIndex };

    /// <summary><c>0x4A</c> 的客户端解析偏移（一手：伪码读 <c>[4]</c> 与 <c>[6]</c>）。</summary>
    public const int RageFighterOffsetA = 4;
    public const int RageFighterOffsetB = 6;
}
