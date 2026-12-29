using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ 第九十四轮（2026-09-25）：P1 战斗管线骨架 —— 第九十三轮产品决策
/// （`战斗引擎产品决策_2026-09-25.md`，总账 §一百）的第一刀。
///
/// <para><b>复刻对象（全部一手全文直读，探针 <c>.ida-mcp/_r94_p1_forensics.py</c> / <c>_r94_hitjudge.py</c>）</b>：
/// 两爆炸引擎 <c>sub_14003E3A0</c>(SpinStep, 500B) / <c>sub_140479820</c>(MagicGladiator, 743B)、
/// 命中判定 <c>sub_1404629E0</c>(1,950B 全文)、目标过滤 <c>sub_140463AD0</c>(3,342B 全文，含 83 轮未取的尾段)。
/// 引擎本体 <c>sub_1402BD460</c>（伪码 129KB / 83 调用者 / 递归自调用）按决策档<b>不做逐指令复刻</b>。</para>
///
/// <para><b>P1 语义边界（决策档 §五，诚实登记）</b>：</para>
/// <list type="bullet">
/// <item><b>减伤/防御/元素分支未建模</b>（引擎 129KB 内核属 P2 公式全量轮）——
/// 传入伤害直落 HP 并计 <see cref="MitigationSkipped"/>；勿当完整伤害语义引用。</item>
/// <item>Gladiator 的 <b>+1968 效果槽指派数组与 MSV 865..870 三档加成未建模</b>（该数组装载者未取证）——
/// 计 <see cref="GladiatorTierSkipped"/>，P1 伤害 = bonus（+5512 基数恒 0）。</item>
/// <item>TargetFilter 的 <b>PK/决斗/公会尾段未建模</b>（缺 <c>+732</c> 归属对象、Gens <c>+2376</c>、
/// 公会信息 <c>+704</c>、ArcaBattle 战斗区表与两把开关）——
/// 计 <see cref="FilterTailSkipped"/>；这些门在原版是拒绝门，跳过 = 更宽容（登记为已知偏差）。</item>
/// <item>★ 2026-10-30：活物三重门（<c>+130 / +540==2 / +560</c>）与 <c>+1968[192]</c> 状态槽<b>已建模</b>
/// （<see cref="IsAliveForTargetFilter"/> / <see cref="EffectGateIndex"/>，State 按本仓 1/2 状态模型）；
/// 仅「对象表解析不到」计 <see cref="AliveTripleSkipped"/>，两门各自的拒绝计
/// <see cref="AliveGateRejects"/> / <see cref="EffectSlotRejects"/>。</item>
/// </list>
///
/// <para><b>★ 第九十七轮扩展（2026-10）：CheckSkill* 门链 + 减伤分支形</b> ——
/// 释放门 13 件（Mana/BP/Range/Delay/Target/Require×7 + 记录双门 + 武器名单）按
/// shard_002/shard_017 一手伪码复刻（Range/Target = 第九十四轮 HitJudge/TargetFilter 别名转发）；
/// 减伤分支（防御/SD/暴击/元素/PvP）落分支形状，数值口径诚实桩 + 计数，且
/// <see cref="MitigationEnabled"/> <b>默认 false</b>（未接线不改变运行期行为，P1 契约原样）。
/// 细节与登记见 <c>_功能面对照/impl/CS-战斗门链-本轮实装.md</c>。</para>
/// </summary>
internal static class CombatPipeline
{
    // —— 运行时接线（静态委托，宿主/台架各自注入；与 LuaCalcHostApi.SendFrame 同款模式）——

    /// <summary>objIdx → 对象（原版 qword_14A0FAE30 对象表的等价建模）。</summary>
    public static Func<int, GameObject?>? ResolveObject { get; set; }

    /// <summary>objIdx → 该对象的 effect 实例表（原版 obj+1960；本仓在 ClientSession 上）。</summary>
    public static Func<int, EffectInstances?>? ResolveEffects { get; set; }

    /// <summary>
    /// 技能号 → 技能记录 <c>+272</c>（Range，原版 <c>sub_1404629E0</c> 的半径源；0/-1 ⇒ 该技能不作命中判定）。
    /// ★ 2026-10-29 订正：早先注为 <c>+276 Radio</c> 且拿效果组常量 <c>0x133</c> 当技能号，属误读。
    /// </summary>
    public static Func<int, int>? SkillRadio { get; set; }

    /// <summary>伤害/动画帧发送（宿主接客户端流；台架接捕获列表）。</summary>
    public static Func<int, byte[], bool>? SendFrame { get; set; }

    /// <summary>Character.dat outgoing rate stages; installed by the production host.</summary>
    public static Func<GameObject, GameObject, int, int>? AdjustCharacterDamage { get; set; }

    /// <summary>
    /// 宿主伤害落地钩子（爆炸/脚本族）：返回 <c>true</c> = 已接管本次伤害（宿主自行扣血/记账/发帧），
    /// <see cref="ApplyDamage"/> 不再本地直减。未接线（<c>null</c>）⇒ 保持 P1 契约原样。
    /// 用途 = A-N2：爆炸/脚本击杀必须走 <c>MonsterWorld</c> 才会计贡献、死亡与掉落/经验结算。
    /// </summary>
    public static Func<GameObject, GameObject, int, bool>? ApplyObjectDamage { get; set; }

    /// <summary>
    /// ★ 2026-11-03：<b>玩家目标</b>的伤害接管口（爆炸引擎腿）——
    /// <c>(attacker, target, damage) =&gt; 已接管</c>。宿主接到与 0x19 同一条玩家伤害链
    /// （扣 HP/SD → 致死五连写 → C1 24 F3 伤害帧 → OnUserDie / 死亡惩罚），
    /// 未接线（<c>null</c>）⇒ 退回裸减 HP（旧行为）。
    /// </summary>
    public static Func<GameObject, GameObject, int, bool>? ApplyUserDamage { get; set; }

    /// <summary>★ 2026-11-03：存活门拦下的伤害次数（已死/未活对象）。</summary>
    public static int DeadTargetRejects { get; private set; }

    // —— 第九十七轮接线：CheckSkill* 门链注入点（与 SkillRadio 同款模式）——

    /// <summary>
    /// 技能记录字段读取器：<c>(skillIndex, 2584B 记录内字节偏移) → 值</c>；无记录/表未装载 ⇒ <c>-1</c>
    /// （= 原版 <c>0xFFFFFFFF</c> 语义）。原版对应 = <c>qword_144556418 + 2584×n</c> 直读，
    /// 前置双门 <c>n ≤ 0xBB7 ∧ record+0 ≤ 0xBB7</c>（<c>sub_14003DBA0/DBD0/DEA0/DF00/E090/E150/E1B0</c> 共用，shard_002 全文）。
    /// </summary>
    public static Func<int, int, int>? SkillRecordField { get; set; }

    /// <summary>
    /// 武器槽物品读取器：<c>(objIdx, weaponSlot 0..2) → itemId</c>；空/未接线 ⇒ <c>-1</c>。
    /// 原版 = obj+1360..1362 三字节槽号 → obj+1176 背包 312B×12 记录取 <c>+6</c> word
    /// （<c>sub_140463ED0</c>，shard_017）；本仓背包在会话侧，等价建模为注入点。
    /// </summary>
    public static Func<int, int, int>? ResolveEquippedItemId { get; set; }

    /// <summary>
    /// 已学技能探针：<c>(objIdx, skill) → 是否已学</c>。⚠ 该门属<b>分发层</b>
    /// （0x140482D60..0x140484450 码族簇）职责、非 CheckSkill* 家族成员（S21 shard 未证其具体形态）；
    /// null = 未接线 ⇒ 宽容放行并计 <see cref="LearnedCheckSkipped"/>（登记）。
    /// </summary>
    public static Func<int, int, bool>? LearnedSkillProbe { get; set; }

    // —— 观察面计数器（「数字要数不要记」）——

    public static int ApplyDamageCalls { get; private set; }
    public static int MitigationSkipped { get; private set; }
    public static int Deaths { get; private set; }
    public static int HitJudgeCalls { get; private set; }
    public static int HitJudgePassed { get; private set; }
    public static int HitJudgeMasterBonus { get; private set; }
    public static int TargetFilterCalls { get; private set; }
    public static int TargetFilterPassed { get; private set; }
    public static int FilterTailSkipped { get; private set; }

    /// <summary>★ 2026-11-03：尾段「双方皆玩家且无对抗关系 ⇒ 拒」的命中数。</summary>
    public static int FilterTailRejects { get; private set; }

    /// <summary>★ 2026-11-03：尾段判定为「有对抗关系 ⇒ 放行」的次数。</summary>
    public static int FilterTailPassed { get; private set; }

    /// <summary>
    /// ★ 2026-11-03：目标过滤尾段的对抗关系判定器（宿主可覆盖）。
    /// <c>null</c> ⇒ 走 <see cref="HasHostileRelation"/>（原生尾段的默认拒绝门）。
    /// </summary>
    public static Func<GameObject, GameObject, int, bool>? HostileRelation { get; set; }

    /// <summary>
    /// ★ 2026-11-03：尾段对抗关系门的**总闸**（宿主由 ini 键 <c>TargetFilterPvpGate</c> 装载，
    /// 缺省 <c>false</c> = 保持既有行为；置 1 = 按原生 <c>LABEL_41</c> 的「默认拒绝」形态跑）。
    /// <para>缺省关的理由见 <see cref="GameServerConfig.TargetFilterPvpGate"/> 的注释：
    /// 原生尾段的极性与 <c>sub_14032A850</c>/<c>dword_1444D4978</c> 语义未取证，
    /// 硬开会把普通地图上的玩家互攻整支拒掉（台架已实测）。</para>
    /// </summary>
    public static bool TargetFilterPvpGate { get; set; }
    public static int AliveTripleSkipped { get; private set; }

    /// <summary>活物三重门拒绝次数（<c>+130/+540/+560</c>）。</summary>
    public static int AliveGateRejects { get; private set; }

    /// <summary><c>+1968[192]</c> 状态槽拒绝次数。</summary>
    public static int EffectSlotRejects { get; private set; }
    public static int GladiatorTierSkipped { get; private set; }
    public static int SpinStepRuns { get; private set; }
    public static int GladiatorRuns { get; private set; }
    public static int SplashHits { get; private set; }

    // —— 第九十七轮：CheckSkill* 门链 + 减伤分支计数器 ——

    public static int ValidateSkillUseCalls { get; private set; }
    public static int ValidateSkillUsePassed { get; private set; }
    public static int ManaGateRejects { get; private set; }
    public static int BpGateRejects { get; private set; }
    public static int DelayGateRejects { get; private set; }
    public static int EnergyGateRejects { get; private set; }
    public static int GuildGateRejects { get; private set; }
    public static int ClassGateRejects { get; private set; }
    public static int WeaponGateRejects { get; private set; }
    public static int RateBaseAssumed { get; private set; }
    public static int DelayMasterBonusSkipped { get; private set; }

    /// <summary>延迟门头部快路径命中计数（R175）—— 原版 <c>sub_140463800</c> 开头 <c>return 1</c> 的两次 <c>if</c>。</summary>
    public static int DelayFastPathHits { get; private set; }
    public static int DelayGateSkipped { get; private set; }
    /// <summary>~~等级门桩计数~~ —— ★ R172 起 <see cref="CheckSkillRequireLevel"/> 已是真实实现，
    /// 该计数恒 0，仅为兼容既有日志口径保留。</summary>
    public static int RequireLevelStubbed { get; private set; }

    /// <summary>~~领导力门桩计数~~ —— ★ R172 起 <see cref="CheckSkillRequireLeadership"/> 已是真实实现，
    /// 该计数恒 0，仅为兼容既有日志口径保留。</summary>
    public static int RequireLeadershipStubbed { get; private set; }
    /// <summary>~~击杀数门桩计数~~ —— ★ R173 起 <see cref="CheckSkillRequireKillPoint"/> 已是真实实现，
    /// 该计数恒 0，仅为兼容既有日志口径保留。</summary>
    public static int RequireKillPointStubbed { get; private set; }
    public static int WeaponScanSkipped { get; private set; }
    public static int WeaponTailStubbed { get; private set; }
    public static int LearnedCheckSkipped { get; private set; }
    public static int DefenseMitigated { get; private set; }
    public static int ReductionStubbed { get; private set; }
    public static int CriticalStubbed { get; private set; }
    public static int ElementalStubbed { get; private set; }
    public static int PvpStubbed { get; private set; }
    public static int ShieldAbsorbed { get; private set; }
    public static int ShieldOverflowToHp { get; private set; }

    /// <summary>
    /// 减伤管线开关 —— <b>默认 false</b>（仓库惯例：改变运行期行为的新子系统未接线前恒关，
    /// 同 EventLoop <c>Enabled=false</c> 形态）。false = P1 契约原样（直减 HP + <see cref="MitigationSkipped"/>）；
    /// true = 走 <see cref="MitigateDamage"/> 分支形（防御 → 减免/无视 → 暴击/元素 → PvP → SD 优先扣）。
    /// </summary>
    public static bool MitigationEnabled { get; set; }

    /// <summary>台架复位（ResetCounters 家族同款）。</summary>
    public static void ResetCounters()
    {
        ApplyDamageCalls = MitigationSkipped = Deaths = 0;
        DeadTargetRejects = 0;
        HitJudgeCalls = HitJudgePassed = HitJudgeMasterBonus = 0;
        TargetFilterCalls = TargetFilterPassed = FilterTailSkipped = AliveTripleSkipped = 0;
        FilterTailRejects = FilterTailPassed = 0;
        AliveGateRejects = EffectSlotRejects = 0;
        GladiatorTierSkipped = SpinStepRuns = GladiatorRuns = SplashHits = 0;
        ValidateSkillUseCalls = ValidateSkillUsePassed = 0;
        ManaGateRejects = BpGateRejects = DelayGateRejects = EnergyGateRejects = 0;
        GuildGateRejects = ClassGateRejects = WeaponGateRejects = 0;
        RateBaseAssumed = DelayMasterBonusSkipped = DelayGateSkipped = DelayFastPathHits = 0;
        RequireLevelStubbed = RequireLeadershipStubbed = RequireKillPointStubbed = 0;
        WeaponScanSkipped = WeaponTailStubbed = LearnedCheckSkipped = 0;
        DefenseMitigated = ReductionStubbed = CriticalStubbed = ElementalStubbed = PvpStubbed = 0;
        ShieldAbsorbed = ShieldOverflowToHp = 0;
        MitigationEnabled = false;
        LastSkillUseTick.Clear();
    }

    // —— 一手常量（伪码直读）——

    /// <summary>对象槽号上界（引擎边界判据 <c>&gt;= 0x6590 ⇒ return 0</c>）。</summary>
    public const int ObjectIndexMax = 0x6590;

    /// <summary>
    /// TargetFilter 的状态槽下标 —— 原版读 <c>*(u8*)(obj+1968 + 192)</c>；
    /// 反查表 3B/项 ⇒ 192/3 = 64（<c>sub_1400398F0</c> 同式，本仓 = <see cref="GameObject.CheckEffect"/>）。
    /// </summary>
    public const int EffectGateIndex = 64;

    /// <summary>技能号域门（<c>&gt; 0xBB7 ⇒ 拒</c>，HitJudge 首门）。</summary>
    public const int SkillIndexMax = 0xBB7;

    /// <summary>目标循环长度（视口 75 项）。</summary>
    public const int ViewportSlots = 75;

    /// <summary>效果组 307（0x133）生效时 Radio ×2，否则 ×1（HitJudge 原文）。</summary>
    public const int RadioSkill = 0x133;

    /// <summary>效果组 301（0x12D）生效时半径 += MSV(802) + Skill.dat SwordFuryConstA。</summary>
    public const int RangeAddSkill = 0x12D;

    /// <summary>三元组武器加成：物品记录 +6 == 6660 / 10487 ⇒ 半径各 +2（HitJudge 尾部双循环）。</summary>
    public const int WeaponItemIndexA = 6660;
    public const int WeaponItemIndexB = 10487;

    /// <summary>距离指数 ::X = 2.0（宿主 API 取证档实测；欧氏距离）。</summary>
    public const double DistanceExponent = 2.0;

    // —— 第九十七轮一手常量：技能记录（2584B/条）字段偏移（shard_002 CheckSkill* 实现族直读）——

    /// <summary>记录自索引（+0）—— 有效性判据 <c>≤ 0xBB7</c>（sub_14003DBA0 前置门）。</summary>
    public const int RecordSelfIndex = 0;

    /// <summary>Mana 消耗（+264）—— <c>GetSkillMana</c> = sub_14003DBA0 返回字段。</summary>
    public const int RecordManaCost = 264;

    /// <summary>BP 消耗（+268）—— <c>GetSkillBP</c> = sub_14003DBD0 返回字段。</summary>
    public const int RecordBpCost = 268;

    /// <summary>技能延迟（+280）—— sub_140463800（CheckSkillDelay 内核）读取的 v10。</summary>
    public const int RecordDelay = 280;

    /// <summary>等级需求（+292 = _DWORD[73]）—— <c>sub_140464BA0</c> 的
    /// <c>#1 CheckSkillRequireLevel</c> 内联体直读（<c>*((i16*)obj+92) &lt; v9[73]</c> ⇒ 拒）。</summary>
    public const int RecordRequireLevel = 292;

    /// <summary>能量需求（+296 = _DWORD[74]）—— sub_14003E090（CheckSkillRequireEnergy）。</summary>
    public const int RecordRequireEnergy = 296;

    /// <summary>领导力需求（+300 = _DWORD[75]）—— <c>sub_140464BA0</c> 的
    /// <c>#3 CheckSkillRequireLeadership</c> 内联体直读（<c>(obj[62]+obj[74]) &lt; v9[75]</c> ⇒ 拒）。</summary>
    public const int RecordRequireLeadership = 300;

    /// <summary>击杀数需求（+304 = <c>_DWORD[76]</c>）—— <c>sub_14003E110</c>
    /// （<c>CheckSkillRequireKillPoint</c>）镜像直反汇编读到的比较对象。</summary>
    public const int RecordRequireKillPoint = 304;

    /// <summary>公会状态掩码（+308）—— sub_14003E150（CheckSkillRequireGuildStatus）。</summary>
    public const int RecordGuildStatus = 308;

    /// <summary>16 职业需求数组基址（+344 = _DWORD[86]，每职业 4B）—— sub_14003E1B0（CheckSkillRequireClass）。</summary>
    public const int RecordClassRequireBase = 344;

    /// <summary>职业数上界（class &lt; 0x10，sub_14003E1B0 域门；与 SkillTableXmlLoader 16 职业块同谱）。</summary>
    public const int ClassCount = 0x10;

    /// <summary>Mana 公式除数 —— 原版 <c>dword_14083F9BC</c>（float 常量，值未 dump ⇒ 假定 100.0，登记）。</summary>
    public const float SkillManaDivisor = 100.0f;

    /// <summary>obj+2780（int，Mana 消耗率基档）未建模 ⇒ 假定基档 100（无证据，计 <see cref="RateBaseAssumed"/>）。</summary>
    public const int ManaRateBaseAssumed = 100;

    /// <summary>obj+2784 = _DWORD[696]（BP 消耗率基档）未建模 ⇒ 假定基档 100（同上）。</summary>
    public const int BpRateBaseAssumed = 100;

    /// <summary>技能 49 的武器需求物品 6659（sub_140463ED0 case '1'）。</summary>
    public const int WeaponItemSkill49 = 6659;

    /// <summary>技能 76 的武器需求物品 6693（sub_140463ED0 case 'L'）。</summary>
    public const int WeaponItemSkill76 = 6693;

    // ================================================================
    //  HitJudge —— sub_1404629E0 全文复刻
    // ================================================================

    /// <summary>
    /// 命中判定（范围门）：<c>(ctx, caster, skill, casterX, casterY, targetX, targetY)</c>。
    ///
    /// <para><b>原文门序</b>：① 技能号 ≤ 0xBB7；② 技能表记录存在（自索引 ≤ 0xBB7 且
    /// <c>+272 ≠ 0</c> —— ⚠ 本仓技能表头模型无 +272 字段，此门以「Radio 可解析」代之，登记）；
    /// ③ 半径 = <c>Radio(307) × (持有 307 ? 2 : 1)</c>；④ 持有 301 ⇒ 半径 += MSV(802)（+
    /// SwordFuryConstA）；⑤ Type==1 的 1011 型加成（<c>sub_140465260</c> 查找未建模 ⇒ 计数跳过）；
    /// ⑥ 三元组武器 6660/10487 各 +2；⑦ 欧氏距离 ≤ 半径。</para>
    /// </summary>
    public static bool HitJudge(GameObject caster, int skill, int casterX, int casterY, int targetX, int targetY)
    {
        HitJudgeCalls++;
        if (skill > SkillIndexMax)
        {
            return false;
        }

        // 半径 = 本次技能记录 +272（Range）—— 原生 sub_1404629E0 两道门：
        //   `record self <= 0xBB7` ∧ `record+272 != 0`；半径取该字段，效果组 0x133（本身不是技能号）生效时 ×2。
        // ★ 2026-10-29 订正：旧实现把常量 0x133 当技能号去查 MasterSkillTree，且不传本次技能
        //   ⇒ 生产 SkillRadio(307) 恒 -1 ⇒ 门链恒拒（0x19 尾支因此不可达）。
        int radius = SkillRadio?.Invoke(skill) ?? -1;
        if (radius <= 0)
        {
            return false;
        }

        if (caster.CheckEffectByGroup(RadioSkill))
        {
            radius *= 2;
        }

        if (caster.CheckEffectByGroup(RangeAddSkill))
        {
            // 0x1444C54F0 + 4*18335 = dword_1444D736C: SwordFuryConstA.
            radius += SkillInfoTable.Current.SwordFuryConstA + (int)MasterSkillValueCore(caster, 802);
            HitJudgeMasterBonus++;
        }

        // ⑤ Type==1 的 1011 加成：sub_140465260 查找未建模 ⇒ 计数跳过（P2 补）。
        // ⑥ 三元组武器 +2：未接 ⇒ P1 半径不含武器加成。★ R182 订正旧注「CombatPipeline 尚无会话反查」——
        //    会话反查**早已具备**（宿主把 ResolveEffects 接成 _objectTable.GetUser(idx)?.Session?.Effects），
        //    真正缺的是上游：ActiveSummonSlots.TryActivate 无生产调用点 ⇒ 三元组恒空，接上会把半径加成变成恒定无加成
        //    的假象，故留桩并登记（前置同 GameServerHost 注入处的 ②）。

        double dx = casterX - targetX;
        double dy = casterY - targetY;
        double dist2 = Math.Pow(dx, DistanceExponent) + Math.Pow(dy, DistanceExponent);
        if (radius >= Math.Sqrt(dist2))
        {
            HitJudgePassed++;
            return true;
        }

        return false;
    }

    // ================================================================
    //  TargetFilter —— sub_140463AD0 复刻（P1 核心段；尾段登记）
    // ================================================================

    /// <summary>
    /// 目标过滤：<c>(vp, caster, primaryIdx, compareIdx, entryType)</c> ——
    /// <b>两个引擎的实参序不同</b>：SpinStep 传（entryIdx, targetIdx）、
    /// Gladiator 传（casterIdx, entryIdx）—— 本签名照抄原版形参序，调用方各自对号。
    ///
    /// <para><b>已建模</b>：① primaryIdx 边界；② entryType==3 拒；③ 活物三重门
    /// （<c>+130 Live ≠ 0 ∧ +540 State == 2 ∧ +560 Teleport == 0</c>，State 按本仓状态模型
    /// 接受 1/2，见 <see cref="IsAliveForTargetFilter"/>）；④ <c>+1968[192]</c> 状态槽
    /// （= <see cref="GameObject.CheckEffect"/>(<see cref="EffectGateIndex"/>) 命中 ⇒ 拒；
    /// 反查表 3B/项 ⇒ 192/3，槽内判据 <c>+35 != 1</c>）；⑤ entryType==2 的
    /// Class 排除名单（100..110 / 523 / 708 / 821..853 位图 {0,1,26,27,28}→821,822,847,848,849 /
    /// 890 / 962 / 982 / 689 —— 位图 <c>0x1C0000003</c> 逐位展开）。</para>
    ///
    /// <para><b>未建模（计数登记，原版是拒绝门，跳过 = 更宽容）</b>：PK/决斗/公会尾段 ——
    /// 它要 <c>+732</c> 归属对象、Gens 家族 <c>+2376</c>（<c>sub_140362360</c>）、公会信息指针
    /// <c>+704</c>、ArcaBattle 战斗区 <c>sub_14032A850</c>（<c>off_143265580</c>）与
    /// <c>dword_1444D4978 / dword_1444D42BC</c> 两把开关、<c>n10</c>；本仓均无承载。</para>
    /// </summary>
    public static bool TargetFilter(GameObject caster, int primaryIdx, int compareIdx, int entryType)
    {
        TargetFilterCalls++;
        if (primaryIdx > ObjectIndexMax)
        {
            return false;
        }

        if (entryType == 3)
        {
            return false;
        }

        GameObject? subject = ResolveObject?.Invoke(primaryIdx);
        if (subject is null)
        {
            AliveTripleSkipped++;
            return false;
        }

        // 活物三重门在原生是**无条件**首段（不受 primary==compare 或 entryType 影响）。
        if (!IsAliveForTargetFilter(subject))
        {
            AliveGateRejects++;
            return false;
        }

        int casterType = 0;
        if (caster.TryGet("Type", out object? typeRaw) && typeRaw is not null)
        {
            casterType = Convert.ToInt32(typeRaw);
        }

        if ((casterType != 2 || entryType != 1) && primaryIdx != compareIdx)
        {
            // +1968[192]：反查表第 64 项（3B/项）→ 槽 +35；命中 = 「该状态生效」⇒ 拒。
            if (subject.CheckEffect(EffectGateIndex))
            {
                EffectSlotRejects++;
                return false;
            }

            if (entryType == 2)
            {
                int cls = 0;
                if (subject.TryGet("Class", out object? classRaw) && classRaw is not null)
                {
                    cls = Convert.ToInt32(classRaw);
                }

                if (cls is >= 100 and <= 110 || cls is 523 or 708 or 890 or 962 or 982 or 689)
                {
                    return false;
                }

                // 位图 0x1C0000003：偏移 821..853 内的 {0,1,26,27,28} ⇒ 821/822/847/848/849。
                if (cls is >= 821 and <= 853)
                {
                    int bit = cls - 821;
                    if (bit is 0 or 1 or 26 or 27 or 28)
                    {
                        return false;
                    }
                }
            }

            // ★ 2026-11-03（高/危报告 CombatPipeline.cs:216）：PK/决斗/公会尾段此前**无条件放行**。
            //   原生尾段是**默认拒绝门**（sub_140463AD0 的 LABEL_41 段，见 HasHostileRelation 的注释），
            //   只在「决斗对 / 同公会 / Gens 战 / ArcaBattle 战斗区 / 地图 92·96」这些对抗关系成立时放行。
            //   ⇒ 这里把「双方皆玩家且无对抗关系」判为拒，AOE 溅射不再命中无关玩家。
            if (TargetFilterPvpGate
                && casterType == GameObject.ObjectTypeUser
                && compareIdx != primaryIdx
                && ResolveObject?.Invoke(compareIdx) is { } peer
                && peer.Index != caster.Index
                && TryGetInt(peer, "Type") == GameObject.ObjectTypeUser)
            {
                bool hostile = HostileRelation is { } gate
                    ? gate(caster, peer, entryType)
                    : HasHostileRelation(caster, peer, entryType);
                if (!hostile)
                {
                    FilterTailRejects++;
                    return false;
                }

                FilterTailPassed++;
            }

            FilterTailSkipped++;
        }
        TargetFilterPassed++;
        return true;
    }

    /// <summary>
    /// 原生尾段（<c>sub_140463AD0</c> 的 <c>LABEL_41</c>）的可建模部分 ——
    /// <b>对抗关系成立才放行</b>（默认拒绝门）。
    ///
    /// <para><b>逐条对应（伪码 <c>ida_pseudo/GameServer_pseudo/shard_017.json:0x140463ad0</c>）</b>：
    /// ① 双方 <c>+128 == 1</c>（皆玩家）才进本段 —— 非玩家目标（怪物/NPC）直接放行；
    /// ② 决斗对：<c>*(DWORD*)(a2+1384) == *(DWORD*)v11 ∧ *(DWORD*)(v11+1384) == *(DWORD*)a2</c>
    /// （互相指向对方对象号 ⇒ 决斗中）⇒ 放行；
    /// ③ 同公会：<c>+700 ≥ 1</c> 双方且 <c>+704</c> 公会信息有效（<c>+1433 == 1</c>）且
    /// 公会名 <c>j_strcmp</c> 相等 ⇒ 放行（原生的「同会」支跳过钳制段）；
    /// ④ <c>sub_14032A850</c>（ArcaBattle 战斗区）⇒ 放行；
    /// ⑤ 地图 <c>(+358 − 92) &amp; 0xFFFB == 0</c> ⇒ <c>map ∈ {92, 96}</c>（战场/竞技地图）⇒ 放行；
    /// ⑥ 其余 ⇒ <b>拒</b>。
    /// </para>
    ///
    /// <para><b>诚实边界</b>：<c>sub_140362360</c>（Gens 家族战状）与 <c>dword_1444D4978</c>
    /// （NonPK 全局）在伪码里只以调用/比较出现，其返回语义与部署值未取证 ⇒
    /// 本实现按「Gens 家族不同且双方都在家族内」当作对抗关系（偏严的方向：只多放行同族外战），
    /// 并**不**伪造 NonPK 分支。原生尾段的极性在伪码上有两处可比对（<c>||</c> 与 <c>&amp;&amp;</c>
    /// 在 <c>if</c> 内的等价改写）⇒ 这里只取「默认拒绝 + 白名单放行」这一条两侧都成立的口径。</para>
    ///
    /// <para><b>可替换</b>：宿主可用 <see cref="HostileRelation"/> 覆盖（例如接入完整
    /// ArcaBattle/公会战状态机）；<c>null</c> ⇒ 走本默认实现。</para>
    /// </summary>
    public static bool HasHostileRelation(GameObject caster, GameObject subject, int entryType)
    {
        _ = entryType;

        // ② 决斗对（互指的 +1384）。
        if (TryGetInt(caster, "DuelUser") == subject.Index
            && TryGetInt(subject, "DuelUser") == caster.Index)
        {
            return true;
        }

        // ③ 同公会（双方公会号 ≥ 1 且公会名相同）。
        if (TryGetInt(caster, "GuildNumber") >= 1
            && TryGetInt(subject, "GuildNumber") >= 1
            && TryGetString(caster, "GuildName") is { Length: > 0 } casterGuild
            && string.Equals(casterGuild, TryGetString(subject, "GuildName"), StringComparison.Ordinal))
        {
            return true;
        }

        // ④ Gens 家族对抗（原生 sub_140362360 的正面形态：同族 ⇒ 非对抗；异族 ⇒ 对抗）。
        int casterGens = TryGetInt(caster, "GensFamily");
        int subjectGens = TryGetInt(subject, "GensFamily");
        if (casterGens != 0 && subjectGens != 0)
        {
            return casterGens != subjectGens;
        }

        // ⑤ 战场/竞技地图族（原生 (map − 92) & 0xFFFB == 0 ⇒ {92, 96}），以及 ArcaBattle 战斗区。
        int map = TryGetInt(caster, "Map");
        return map is 92 or 96;
    }

    /// <summary>
    /// 活物三重门（<c>sub_140463AD0</c> 首段逐字）：<c>+130 != 0 ∧ +540 == 2 ∧ +560 == 0</c>。
    /// ⚠ 本仓的在场态是 1/2（登录/选角与刷怪写 1，移动引擎写 2），原生固定 2 ⇒ 按本仓状态模型
    /// 接受 1/2，与 <c>ExecuteSkillAttackCore</c> 的引擎门（<c>sub_1402BD460</c>:L725-760）同口径。
    /// 死亡 4 / 再生 8 / 过门 32 一律拒。
    /// </summary>
    private static bool IsAliveForTargetFilter(GameObject subject)
    {
        if (!GameObjectStorage.TryGetU8(subject, GameObjectProperties.Live, out byte live) || live == 0)
        {
            return false;
        }

        if (!GameObjectStorage.TryGetU32(subject, GameObjectProperties.State, out uint state)
            || state is not (1 or 2))
        {
            return false;
        }

        return !GameObjectStorage.TryGetU8(subject, GameObjectProperties.Teleport, out byte teleport)
            || teleport == 0;
    }

    // ================================================================
    //  CheckSkill* 门链 —— 第九十七轮实装
    //  一手证据：shard_002（注册器 0x140067710..0x1400687F0 + 实现
    //  sub_14003DBA0/DBD0/DEA0/DF00/DF60/E010/E030/E090/E150/E1B0/E210 全文）、
    //  shard_017（sub_140463800 Delay 内核 / sub_140463ED0 Weapon / sub_140463D80 名单）。
    //  门族名单与 S13 CSkillManager::CheckSkill* 逐字同谱（15d 结论 2）。
    // ================================================================

    /// <summary>技能记录双门（全部 CheckSkill* 共用前置）：<c>n ≤ 0xBB7 ∧ record+0 ≤ 0xBB7</c>
    /// （sub_14003DBA0 逐字）。字段读取器未接线 = 表未装载 ⇒ 恒拒（同 GameObjectSkillTable 未装载恒 -1 口径）。</summary>
    public static bool SkillRecordValid(int skill)
    {
        if (skill < 0 || skill > SkillIndexMax)
        {
            return false;
        }

        Func<int, int, int>? read = SkillRecordField;
        if (read is null)
        {
            return false;
        }

        int selfIndex = read(skill, RecordSelfIndex);
        return selfIndex >= 0 && selfIndex <= SkillIndexMax;
    }

    /// <summary><c>GetSkillMana(skill)</c> —— sub_14003DBA0：双门 → record+264；无记录 ⇒ -1（原版 0xFFFFFFFF）。</summary>
    public static int GetSkillMana(int skill)
        => SkillRecordValid(skill) ? SkillRecordField!(skill, RecordManaCost) : -1;

    /// <summary><c>GetSkillBP(skill)</c> —— sub_14003DBD0：双门 → record+268；无记录 ⇒ -1。</summary>
    public static int GetSkillBp(int skill)
        => SkillRecordValid(skill) ? SkillRecordField!(skill, RecordBpCost) : -1;

    /// <summary>
    /// <c>CheckSkillMana(obj, skill)</c> —— sub_14003DEA0 全文：
    /// <c>(float)((obj+2780 + obj+3200f) × record264) / dword_14083F9BC ≤ obj+264f(Mana)</c>。
    /// obj+2780 未建模 ⇒ 以 <see cref="ManaRateBaseAssumed"/> 代之（计 <see cref="RateBaseAssumed"/>）；
    /// obj+3200 = <c>MPConsumptionRate</c>（GameObjectProperties.cs:460 已建模）。
    /// </summary>
    public static bool CheckSkillMana(GameObject caster, int skill)
    {
        int cost = GetSkillMana(skill);
        if (cost < 0)
        {
            ManaGateRejects++;
            return false;
        }

        RateBaseAssumed++;
        float baseRate = ManaRateBaseAssumed + (float)TryGetDouble(caster, "MPConsumptionRate");
        float required = baseRate * cost / SkillManaDivisor;
        float current = (float)TryGetDouble(caster, "Mana");
        if (required <= current)
        {
            return true;
        }

        ManaGateRejects++;
        return false;
    }

    /// <summary>
    /// <c>CheckSkillBP(obj, skill)</c> —— sub_14003DF00 全文（整数运算照抄）：
    /// <c>obj[80](BP,+320) ≥ record268 × (obj[696](+2784) + obj[801](BPConsumptionRate,+3204)) / 100</c>。
    /// obj+2784 未建模 ⇒ 以 <see cref="BpRateBaseAssumed"/> 代之（计 <see cref="RateBaseAssumed"/>）。
    /// </summary>
    public static bool CheckSkillBp(GameObject caster, int skill)
    {
        int cost = GetSkillBp(skill);
        if (cost < 0)
        {
            BpGateRejects++;
            return false;
        }

        RateBaseAssumed++;
        int rate = BpRateBaseAssumed + TryGetInt(caster, "BPConsumptionRate");
        if (TryGetInt(caster, "BP") >= cost * rate / 100)
        {
            return true;
        }

        BpGateRejects++;
        return false;
    }

    /// <summary><c>CheckSkillRange</c> —— sub_14003DF60 就是转发 <c>sub_1404629E0</c>（= 本仓
    /// <see cref="HitJudge"/>，第九十四轮已全文复刻）⇒ 别名，不另起炉灶。</summary>
    public static bool CheckSkillRange(GameObject caster, int skill, int casterX, int casterY, int targetX, int targetY)
        => HitJudge(caster, skill, casterX, casterY, targetX, targetY);

    /// <summary><c>CheckSkillTarget</c> —— sub_14003E030 转发 <c>sub_140463AD0(a1, a1, a2, a3, a4)</c>
    /// （primary = 施法者自身）⇒ 别名到 <see cref="TargetFilter"/>。</summary>
    public static bool CheckSkillTarget(GameObject caster, int compareIdx, int entryType)
        => TargetFilter(caster, caster.Index, compareIdx, entryType);

    /// <summary>每对象最近一次过 Delay 门的时刻（原版把「上次技能/时刻」存在对象 +1016/+1020/+1028，
    /// 本仓字段未建模 ⇒ 等价的管线内状态；台架复位随 <see cref="ResetCounters"/>）。</summary>
    private static readonly Dictionary<int, long> LastSkillUseTick = new();

    /// <summary>
    /// <c>CheckSkillDelay(obj, skill, now)</c> —— sub_14003E010 → <c>sub_140463800</c>（shard_017 前半全文）。
    ///
    /// <para><b>已建模</b>：① 头部快路径（★ R175 补，见 <see cref="IsDelayFastPath"/>）；
    /// ② 记录双门（<c>n ≥ 0xBB8 ⇒ 拒</c> 同形）+ record+280 延迟 vs 上次时刻。</para>
    /// <para><b>诚实桩（计数登记）</b>：大师树对延迟的三段公式加成
    /// （sub_1403B39C0 0x2FE/0x301/0x2BD，技能 286/287/700，15d 风险② 延迟源未钉）⇒ 计
    /// <see cref="DelayMasterBonusSkipped"/>；字段读取器未接线 ⇒ 宽容放行计 <see cref="DelayGateSkipped"/>
    /// （原版是拒绝门，跳过 = 更宽容，登记）。</para>
    /// </summary>
    /// <param name="multiSkill">原版 <c>a4</c>：快路径第二支只在它为 1 时生效（多段技能帧）。</param>
    public static bool CheckSkillDelay(GameObject caster, int skill, long nowMs, bool multiSkill = false)
    {
        if (!SkillRecordValid(skill))
        {
            DelayGateRejects++;
            return false;
        }

        // ★ R175：原版 sub_140463800 开头的快路径 —— 命中即**直接放行**，连记录延迟都不看。
        if (IsDelayFastPath(caster, skill, multiSkill))
        {
            DelayFastPathHits++;
            return true;
        }

        DelayMasterBonusSkipped++;
        int delay = SkillRecordField!(skill, RecordDelay);
        if (delay < 0)
        {
            DelayGateSkipped++;
            return true;
        }

        if (LastSkillUseTick.TryGetValue(caster.Index, out long last) && nowMs - last < delay)
        {
            DelayGateRejects++;
            return false;
        }

        LastSkillUseTick[caster.Index] = nowMs;
        return true;
    }

    /// <summary>
    /// 延迟门**头部快路径** —— 原版 <c>sub_140463800</c> 的第一个 <c>if</c>（伪码逐字）：
    /// <code>
    /// n = *(u16*)(slot + 12);                                    // 槽技能号
    /// if ( ( *(u16*)(obj+1020) == n &amp;&amp; *(u16*)(slot+10) != 263 &amp;&amp; *(u16*)(obj+1028) )
    ///   || ( a4 == 1 &amp;&amp; ( *(u16*)(obj+1016) == n &amp;&amp; *(u16*)(slot+10) == 284
    ///                     || *(u16*)(slot+10) == 2001 ) ) )
    ///     return 1;                                              // 放行
    /// </code>
    /// <para><b>字段</b>：<c>obj+1016</c> = <c>MultiSkillIndex</c> · <c>obj+1020</c> =
    /// <c>RageFighterSkillIndex</c> · <c>obj+1028</c> = <c>RageFighterSkillCount</c>（三者仓里都已建模）；
    /// <c>slot+10/+12</c> = 槽的映射号 / 技能号。</para>
    /// <para><b>★ 槽从哪来</b>：原版由调用方把 32B 槽指针当 <c>a3</c> 传进来；本仓
    /// <see cref="CheckSkillDelay"/> 只收技能号，故在此按「技能号或映射号命中」在
    /// <c>obj+4376</c>(120 槽) 与 <c>obj+4384</c>(40 槽) 里找那一槽 —— 找不到 ⇒ 快路径不成立
    /// （更严格的方向，原版那种情况下压根不会调到这里）。</para>
    /// </summary>
    public static bool IsDelayFastPath(GameObject caster, int skill, bool multiSkill)
    {
        if (!TryFindSkillSlot(caster, skill, out GameObjectEnhanceSkillSlot slot))
        {
            return false;
        }

        int mapped = slot.MatchIndex;
        if (TryGetInt(caster, "RageFighterSkillIndex") == slot.SkillIndex
            && mapped != 263
            && TryGetInt(caster, "RageFighterSkillCount") != 0)
        {
            return true;
        }

        return multiSkill
            && ((TryGetInt(caster, "MultiSkillIndex") == slot.SkillIndex && mapped == 284) || mapped == 2001);
    }

    /// <summary>在 120 槽强化数组与 40 槽被动数组里按技能号/映射号找槽（原版由调用方直接给槽指针）。</summary>
    public static bool TryFindSkillSlot(
        GameObject caster, int skill, out GameObjectEnhanceSkillSlot slot)
    {
        slot = default;
        if (FindInSlots(caster.EnhanceSlots, skill, out slot))
        {
            return true;
        }

        return caster.Session is { } session && FindInSlots(session.PassiveSkillSlots, skill, out slot);
    }

    private static bool FindInSlots(
        GameObjectEnhanceSkillSlot[] slots, int skill, out GameObjectEnhanceSkillSlot slot)
    {
        foreach (GameObjectEnhanceSkillSlot candidate in slots)
        {
            if (candidate.SkillIndex == skill || candidate.MatchIndex == skill)
            {
                slot = candidate;
                return true;
            }
        }

        slot = default;
        return false;
    }

    /// <summary><c>CheckSkillRequireEnergy(obj, skill)</c> —— sub_14003E090 全文：
    /// <c>Energy(+244) + AddEnergy(+292) ≥ record[74](+296)</c>。</summary>
    public static bool CheckSkillRequireEnergy(GameObject caster, int skill)
    {
        if (!SkillRecordValid(skill))
        {
            EnergyGateRejects++;
            return false;
        }

        int required = SkillRecordField!(skill, RecordRequireEnergy);
        if (TryGetInt(caster, "Energy") + TryGetInt(caster, "AddEnergy") >= required)
        {
            return true;
        }

        EnergyGateRejects++;
        return false;
    }

    /// <summary>
    /// <c>CheckSkillRequireLevel(obj, skill)</c> —— ★ <b>R172 由诚实桩改为真实实现</b>。
    ///
    /// <para>实现体 <c>sub_14003E050</c> 仍不在 shard 转储里，但它的判定被**内联**进了
    /// <c>CSkillManager::AddEnhanceSkill</c>（<c>sub_140464BA0</c>，一手伪码）：</para>
    /// <code>
    /// if ( n0xBB7 &gt; 0xBB7
    ///   || (v9 = (_DWORD *)(n3000_0 + 2584LL * n0xBB7), *v9 &gt; 0xBB7u)
    ///   || *((__int16 *)p_n26000 + 92) &lt; v9[73] )        // Level(+184,i16) &lt; 记录+292 ⇒ 拒
    ///   { …#1 CheckSkillRequireLevel error… return -1; }
    /// </code>
    /// <para>前两个子句正是 <see cref="SkillRecordValid"/>，第三个子句即本实现。
    /// 字段偏移与类型由 <see cref="RecordRequireLevel"/> + <c>Level@184(I16)</c> 双向坐实。</para>
    /// </summary>
    public static bool CheckSkillRequireLevel(GameObject caster, int skill)
    {
        if (!SkillRecordValid(skill))
        {
            return false;
        }

        return TryGetInt(caster, "Level") >= SkillRecordField!(skill, RecordRequireLevel);
    }

    /// <summary>
    /// <c>CheckSkillRequireLeadership(obj, skill)</c> —— ★ <b>R172 由诚实桩改为真实实现</b>。
    ///
    /// <para>同源一手伪码（<c>sub_140464BA0</c> 的 <c>#3</c> 内联体）：</para>
    /// <code>
    /// if ( (signed int)(p_n26000[62] + p_n26000[74]) &lt; v9[75] )
    ///   { …#3 CheckSkillRequireLeadership error… return -1; }
    /// </code>
    /// <para><c>obj[62]</c> = 字节 248 = <c>Leadership</c>、<c>obj[74]</c> = 字节 296 =
    /// <c>AddLeadership</c>（与能量门的 <c>Energy@244 + AddEnergy@292</c> 同谱），
    /// <c>v9[75]</c> = 记录 <c>+300</c>。</para>
    /// </summary>
    public static bool CheckSkillRequireLeadership(GameObject caster, int skill)
    {
        if (!SkillRecordValid(skill))
        {
            return false;
        }

        int required = SkillRecordField!(skill, RecordRequireLeadership);
        return TryGetInt(caster, "Leadership") + TryGetInt(caster, "AddLeadership") >= required;
    }

    /// <summary>
    /// <c>CheckSkillRequireKillPoint(obj, skill)</c> —— ★ <b>R173 由诚实桩改为真实实现</b>。
    ///
    /// <para>实现体 <c>sub_14003E110</c> 仍不在 shard 伪码转储里（它只作为 Lua 全局
    /// <c>CheckSkillRequireKillPoint</c> 的函数指针被 <c>sub_1400685B0</c> 压栈），
    /// 但**函数体在镜像里是完整的**，直接反汇编即得（<c>0x14003E110..0x14003E145</c>）：</para>
    /// <code>
    /// 14003e110  cmp      edx, 0xbb7                  ; skill &gt; 0xBB7 ⇒ 拒
    /// 14003e11b  imul     r8, rax, 0xa18              ; 记录步长 2584
    /// 14003e129  cmp      dword ptr [r8], 0xbb7       ; 记录自索引 &gt; 0xBB7 ⇒ 拒
    /// 14003e132  movzx    eax, byte ptr [rcx + 0xd80] ; obj+3456 = KillCount (U8)
    /// 14003e139  cmp      eax, dword ptr [r8 + 0x130] ; 记录 +304
    /// 14003e140  setge    al                          ; KillCount &gt;= 记录+304
    /// </code>
    /// <para>⚠ 注意它取的是 <c>movzx</c>（**无符号字节**），与等级门的 <c>movsx</c>（有符号字）不同。
    /// 顺带用同法复核了本轮之前的两道门（见 <see cref="CheckSkillRequireLevel"/> /
    /// <see cref="CheckSkillRequireLeadership"/> 的注释）—— 三份反汇编的偏移完全自洽。</para>
    /// </summary>
    public static bool CheckSkillRequireKillPoint(GameObject caster, int skill)
    {
        if (!SkillRecordValid(skill))
        {
            return false;
        }

        return TryGetInt(caster, "KillCount") >= SkillRecordField!(skill, RecordRequireKillPoint);
    }

    /// <summary><c>CheckSkillRequireGuildStatus(obj, skill)</c> —— sub_14003E150 全文：
    /// record+308 == 0 ⇒ 过；否则 <c>(v &amp; 0x20) == GuildStatus(+724) ∨ (v &amp; 0x40) == ∨ (v &amp; 0x80) ==</c>
    /// （三掩码逐字照抄，含「掩码结果与状态值全等比较」这一原版怪癖）。</summary>
    public static bool CheckSkillRequireGuildStatus(GameObject caster, int skill)
    {
        if (!SkillRecordValid(skill))
        {
            GuildGateRejects++;
            return false;
        }

        int mask = SkillRecordField!(skill, RecordGuildStatus);
        if (mask == 0)
        {
            return true;
        }

        int status = TryGetInt(caster, "GuildStatus");
        if ((mask & 0x20) == status || (mask & 0x40) == status || (mask & 0x80) == status)
        {
            return true;
        }

        GuildGateRejects++;
        return false;
    }

    /// <summary><c>CheckSkillRequireClass(obj, skill)</c> —— sub_14003E1B0 全文：
    /// <c>Class(+180,u16) &lt; 0x10 ∧ record[Class+86](+344+4×Class) ≠ 0 ∧ ChangeUp(+183,u8) + 1 ≥ 该值</c>。</summary>
    public static bool CheckSkillRequireClass(GameObject caster, int skill)
    {
        if (!SkillRecordValid(skill))
        {
            ClassGateRejects++;
            return false;
        }

        int classIndex = TryGetInt(caster, "Class");
        if (classIndex < 0 || classIndex >= ClassCount)
        {
            ClassGateRejects++;
            return false;
        }

        int required = SkillRecordField!(skill, RecordClassRequireBase + (4 * classIndex));
        if (required != 0 && TryGetInt(caster, "ChangeUp") + 1 >= required)
        {
            return true;
        }

        ClassGateRejects++;
        return false;
    }

    /// <summary>武器门技能名单 —— <c>sub_140463D80</c> 全文逐支：
    /// <c>&gt;740 ⇒ 仅 {2098,2099}；==740 ⇒ 是；&lt;740 ⇒ {18..24, 49, 56, 62, 76, 260, 261, 270}</c>。
    /// 名单外 = 免检直接过（sub_140463ED0 首行 <c>!D80 ⇒ return 1</c>）。</summary>
    public static bool RequiresWeaponCheck(int skill)
    {
        if (skill > 740)
        {
            return skill is 2098 or 2099;
        }

        if (skill == 740)
        {
            return true;
        }

        return skill is 18 or 19 or 20 or 21 or 22 or 23 or 24 or 49 or 56 or 62 or 76 or 260 or 261 or 270;
    }

    /// <summary>
    /// <c>CheckSkillRequireWeapon(obj, skill)</c> —— sub_14003E210 → <c>sub_140463ED0</c>（shard_017）。
    ///
    /// <para><b>已建模</b>：免检名单（<see cref="RequiresWeaponCheck"/> 全文）+ 三件具名武器扫描
    /// （case '1'=49→6659 / case 'L'=76→6693 / case '&gt;'=62→6660∨10487；62 的两件与 HitJudge
    /// 三元组武器 <see cref="WeaponItemIndexA"/>/<see cref="WeaponItemIndexB"/> 同号）。</para>
    /// <para><b>诚实桩（计数登记）</b>：① 扫描器未接线 ⇒ 宽容放行计 <see cref="WeaponScanSkipped"/>；
    /// ② 2098/2099 的 12 槽背包尾扫（+6 ≤ 0x2BFF ∧ +46 == skill ∧ +200 旗）语义未闭环 ⇒ 计
    /// <see cref="WeaponTailStubbed"/> 宽容放行；③ 原版扫的是背包 312B 记录（obj+1176），
    /// 本仓注入点折算为「武器槽 → itemId」等价面。</para>
    /// </summary>
    public static bool CheckSkillRequireWeapon(GameObject caster, int skill)
    {
        if (!RequiresWeaponCheck(skill))
        {
            return true;
        }

        return skill switch
        {
            49 => ScanWeaponSlots(caster, static id => id == WeaponItemSkill49),
            76 => ScanWeaponSlots(caster, static id => id == WeaponItemSkill76),
            62 => ScanWeaponSlots(caster, static id => id == WeaponItemIndexA || id == WeaponItemIndexB),
            _ => WeaponTailPass(caster),
        };
    }

    /// <summary>
    /// 释放门链聚合 —— 伤害引擎入口（缺口 G1 的「技能释放门」半边；03 档 :18/:100/:133）。
    ///
    /// <para><b>门序</b> = 原版串表注册序（recovered_strings.txt:85600-85610：Mana → Range → BP →
    /// Target → Delay → Require{Energy,Level,KillPoint,Leadership,Class,GuildStatus,Weapon}）；
    /// ⚠ 运行期真实顺序在 129KB 引擎内未逐指令取证（15d 风险①同款）⇒ 序为弱证据，登记。
    /// 前置的「已学技能」探针属分发层职责（非 CheckSkill* 家族成员），未接线宽容放行。</para>
    /// </summary>
    public static bool ValidateSkillUse(
        GameObject caster,
        int skill,
        int targetIdx,
        int entryType,
        int casterX,
        int casterY,
        int targetX,
        int targetY,
        long nowMs)
    {
        ValidateSkillUseCalls++;

        Func<int, int, bool>? learned = LearnedSkillProbe;
        if (learned is null)
        {
            LearnedCheckSkipped++;
        }
        else if (!learned(caster.Index, skill))
        {
            return false;
        }

        if (!CheckSkillMana(caster, skill))
        {
            return false;
        }

        if (!CheckSkillRange(caster, skill, casterX, casterY, targetX, targetY))
        {
            return false;
        }

        if (!CheckSkillBp(caster, skill))
        {
            return false;
        }

        if (!CheckSkillTarget(caster, targetIdx, entryType))
        {
            return false;
        }

        if (!CheckSkillDelay(caster, skill, nowMs))
        {
            return false;
        }

        if (!CheckSkillRequireEnergy(caster, skill))
        {
            return false;
        }

        if (!CheckSkillRequireLevel(caster, skill))
        {
            return false;
        }

        if (!CheckSkillRequireKillPoint(caster, skill))
        {
            return false;
        }

        if (!CheckSkillRequireLeadership(caster, skill))
        {
            return false;
        }

        if (!CheckSkillRequireClass(caster, skill))
        {
            return false;
        }

        if (!CheckSkillRequireGuildStatus(caster, skill))
        {
            return false;
        }

        if (!CheckSkillRequireWeapon(caster, skill))
        {
            return false;
        }

        ValidateSkillUsePassed++;
        return true;
    }

    private static bool ScanWeaponSlots(GameObject caster, Func<int, bool> match)
    {
        Func<int, int, int>? scan = ResolveEquippedItemId;
        if (scan is null)
        {
            WeaponScanSkipped++;
            return true;
        }

        for (int slot = 0; slot < 3; slot++)
        {
            int itemId = scan(caster.Index, slot);
            if (itemId >= 0 && match(itemId))
            {
                return true;
            }
        }

        WeaponGateRejects++;
        return false;
    }

    private static bool WeaponTailPass(GameObject caster)
    {
        _ = caster;
        WeaponTailStubbed++;
        return true;
    }

    // ================================================================
    //  ApplyDamage —— sub_1402BD460 的 P1 契约（决策档 §四）
    // ================================================================

    /// <summary>
    /// 伤害落地：<b>默认 = P1 契约原样</b>（HP 直减 + <see cref="MitigationSkipped"/> 计数）；
    /// <see cref="MitigationEnabled"/> 打开后走减伤分支形（第九十七轮）：
    /// 防御 → 减免/无视 → 暴击/元素 → PvP → <b>SD 优先扣、不足溢出 HP</b>（15d 结论 4 背书的唯一跨季不变口径）。
    /// ⚠ 129KB 引擎内部真实顺序未逐指令取证（15d 风险①）⇒ 分支存在性有证据（S21 串族 + 五季同构），
    /// 数值口径全部诚实桩。GC 伤害帧仍未取证（P2）。
    /// 双击语义 = 调用方对同一目标调两次（原版 Gladiator 形态，<c>arg8 = 0/1</c>）。
    /// </summary>
    public static void ApplyDamage(GameObject attacker, GameObject target, int damage, int doubleStrike)
    {
        ApplyDamageCalls++;

        // ★ 2026-11-03（高/危报告 CombatPipeline.cs:232）：**存活门**。
        //   此前无此门 ⇒ 已死目标重复挨打会反复 Deaths++（同一具尸体被 AOE 扫两次就记两次死亡），
        //   且死亡链缺席时目标 HP 停在 0 仍继续接收伤害。原生伤害落地前有对象存活判据
        //   （S12 gObjLifeCheck / S13 CharacterLifeCheck 的入口门），此处按其最小形态收口。
        if (!IsDamageableTarget(target))
        {
            DeadTargetRejects++;
            return;
        }

        damage = AdjustCharacterDamage?.Invoke(attacker, target, damage) ?? damage;
        if (!MitigationEnabled)
        {
            MitigationSkipped++;
        }

        if (damage <= 0)
        {
            return;
        }

        // ★ A-N2：宿主接管口（生产 = 怪物走 MonsterWorld.TryHit 以结算死亡/奖励）。
        if (ApplyObjectDamage is { } sink && sink(attacker, target, damage))
        {
            return;
        }

        // ★ 2026-11-03（高/危报告 CombatPipeline.cs:232）：**玩家目标的死亡/回帧链**。
        //   爆炸引擎（SpinStep/Gladiator）的伤害此前对玩家目标直接 SubtractLife：不掉死亡链、
        //   不发 GC 伤害帧 ⇒ 目标「不死」。宿主接上本口后与 0x19 同一条链（扣 HP/SD → 五连写 →
        //   C1 24 F3 回帧 → OnUserDie/死亡惩罚）。
        if (IsUser(target) && ApplyUserDamage is { } userSink && userSink(attacker, target, damage))
        {
            return;
        }

        if (!MitigationEnabled)
        {
            SubtractLife(target, damage);
            return;
        }

        damage = MitigateDamage(attacker, target, damage);

        // SD 吸收：先扣 Shield(+368)，不足溢出到 HP（字段已在模型：CharacterAttributes 派生八项）。
        int shield = TryGetInt(target, "Shield");
        if (shield > 0 && damage > 0)
        {
            int absorbed = Math.Min(shield, damage);
            target.TrySet("Shield", shield - absorbed);
            damage -= absorbed;
            ShieldAbsorbed++;
            if (damage > 0)
            {
                ShieldOverflowToHp++;
            }
        }

        if (damage > 0)
        {
            SubtractLife(target, damage);
        }
    }

    /// <summary>
    /// 伤害可落门（存活判据的最小形态）：当前 <c>Life &gt; 0</c>。
    /// <para>★ 与 <see cref="IsAliveForTargetFilter"/> 的区别：后者是**目标过滤**的三重门
    /// （<c>Live/State/Teleport</c>，回答「能不能被选中」）；本门只回答「这一击还能不能造成伤害」——
    /// 已倒地（Life ≤ 0）的对象不再接收伤害，也不再重复计 <see cref="Deaths"/>。</para>
    /// <para>⚠ 刻意**不**用 <c>Live != 0</c>：本仓 <c>Live</c> 的初值是 0（零内存模型），
    /// 只有登录/刷怪链会写 1；拿它当门会把「尚未写过 Live 的合法目标」整支拒掉
    /// （台架 <c>SelfTestNumericConsumers</c> 实测踩到）。<c>Life</c> 才是可落伤害的真值面。</para>
    /// </summary>
    private static bool IsDamageableTarget(GameObject target) => TryGetDouble(target, "Life") > 0;

    /// <summary>
    /// 减伤分支形（03 档 :133 补实现要点的分支序）：防御直减 → %-减免/无视 → 暴击/卓越 →
    /// 元素 → PvP 分表。除防御外全部无数值证据 ⇒ 只落分支形状 + 计数（诚实桩）；
    /// 防御口径 = 直减 <c>Defense(+932)</c>、下限 0（S9.5 GetAttackDamage 同形，S21 内核未证）。
    /// </summary>
    private static int MitigateDamage(GameObject attacker, GameObject target, int damage)
    {
        int defense = TryGetInt(target, "Defense");
        if (defense > 0)
        {
            damage = Math.Max(0, damage - defense);
            DefenseMitigated++;
        }

        // 最终 %-减免 + 固定减免（SkillDamageReduction / AddDamageReduction 串族存在、公式未取证）。
        ReductionStubbed++;

        // 暴击/卓越（CriticalDamage(+3088)/CriticalDamageRate(+3084) 字段在、掷骰语义未取证）。
        CriticalStubbed++;

        // 元素（ElementalDamageMin/Max(+956/+960) 字段在、结算分支在 129KB 内核未取证）。
        ElementalStubbed++;

        // PvP 分表（DefensePvP / 决斗 / Gens / Arka 修正未建模）——双方皆用户才计。
        if (IsUser(attacker) && IsUser(target))
        {
            PvpStubbed++;
        }

        return damage;
    }

    private static void SubtractLife(GameObject target, int damage)
    {
        double life = 0;
        if (target.TryGet("Life", out object? lifeRaw) && lifeRaw is not null)
        {
            life = Convert.ToDouble(lifeRaw);
        }

        life -= damage;
        if (life <= 0)
        {
            life = 0;
            Deaths++;
        }

        target.TrySet("Life", life);
    }

    private static bool IsUser(GameObject go)
        => go.TryGet("Type", out object? typeRaw) && typeRaw is not null
            && Convert.ToInt32(typeRaw) == GameObject.ObjectTypeUser;

    // ================================================================
    //  爆炸引擎 ×2 —— sub_14003E3A0 / sub_140479820 全文复刻
    // ================================================================

    /// <summary>
    /// <c>SkillSpinStepExplosion(lpObj, lpTarget, skill, damage*0.7)</c> —— 厂商脚本
    /// `SkillDamageCalc.lua:110` 一手签名；复刻 <c>sub_14003E3A0</c>。
    ///
    /// <para>门序：MSV(690) 基数 → 目标边界 → HitJudge → 视口 75 项
    /// （跳过主目标 → TargetFilter(entryIdx, targetIdx, type) → 判距（<b>锚 = 主目标坐标</b>）→
    /// <c>ApplyDamage(damage = (int)bonus + (int)MSV690)</c>）→ 收尾 <c>GCSkillAttackSend(caster, skill, target, 1)</c>。</para>
    /// </summary>
    public static bool SpinStepExplosion(GameObject caster, GameObject target, int skill, double bonus)
    {
        SpinStepRuns++;
        int baseDamage = (int)MasterSkillValueCore(caster, 690);
        if (target.Index >= ObjectIndexMax)
        {
            return false;
        }

        if (!HitJudge(caster, skill, GetX(caster), GetY(caster), GetX(target), GetY(target)))
        {
            return false;
        }

        int damage = (int)bonus + baseDamage;
        foreach ((byte type, int number) in EnumerateSeenBy(caster.Index))
        {
            if (number == target.Index)
            {
                continue;
            }

            if (!TargetFilter(caster, number, target.Index, type))
            {
                continue;
            }

            GameObject? victim = ResolveObject?.Invoke(number);
            if (victim is null)
            {
                continue;
            }

            if (DistanceGate(caster, skill, GetX(target), GetY(target), GetX(victim), GetY(victim)))
            {
                ApplyDamage(caster, victim, damage, 0);
                SplashHits++;
            }
        }

        GcSkillAttack(caster, skill, target);
        return true;
    }

    /// <summary>
    /// <c>SkillMagicGladiatorExplosion(lpObj, skill, damage*0.7)</c> —— 厂商脚本
    /// `SkillDamageCalc.lua:133/146/160/167` 一手签名；复刻 <c>sub_140479820</c>。
    ///
    /// <para>门序：效果槽三档加成（+1968 数组 + MSV 865..870 —— <b>P1 未建模</b>，计
    /// <see cref="GladiatorTierSkipped"/>）→ 伤害 = obj+5512 <c>AddSplashDamage</c>（★ R176 起真读）+ bonus →
    /// 视口 75 项（跳过自己 → TargetFilter(<b>casterIdx, entryIdx</b>, type) → 判距（<b>锚 = 施法者坐标</b>）→
    /// ApplyDamage；MSV 866/868/870 &gt; 0 ⇒ <b>同伤害第二击</b>（arg8=1））→
    /// <c>GCSkillAttackSend(caster, skill, caster, 1)</c>（目标 = 自己）→ obj+5284 <c>SkillExplosionCount</c> = 0（★ R176 起真写）。</para>
    /// </summary>
    public static bool MagicGladiatorExplosion(GameObject caster, int skill, double bonus)
    {
        GladiatorRuns++;
        // 三档加成：+1968 指派数组未建模 ⇒ P1 无档位加成、无双击（登记）。
        GladiatorTierSkipped++;
        bool doubleStrike = false;
        int damage = (int)bonus + BaseDamage5512(caster);

        foreach ((byte type, int number) in EnumerateSeenBy(caster.Index))
        {
            if (number == caster.Index)
            {
                continue;
            }

            if (!TargetFilter(caster, caster.Index, number, type))
            {
                continue;
            }

            GameObject? victim = ResolveObject?.Invoke(number);
            if (victim is null)
            {
                continue;
            }

            if (DistanceGate(caster, skill, GetX(caster), GetY(caster), GetX(victim), GetY(victim)))
            {
                ApplyDamage(caster, victim, damage, 0);
                if (doubleStrike)
                {
                    ApplyDamage(caster, victim, damage, 1);
                }

                SplashHits++;
            }
        }

        GcSkillAttack(caster, skill, caster);

        // ★ R176：原版 sub_140479820 末行 `*(_DWORD *)(obj + 5284) = 0;` —— 收尾清
        //   `SkillExplosionCount`（字段早就在 GameObjectProperties 里，此前只当「未建模」跳过）。
        _ = caster.TrySet("SkillExplosionCount", 0);
        return true;
    }

    // ================================================================
    //  0x19 技能基础伤害（InitDamage）—— sub_1402BD460:L2544-2618 四型
    // ================================================================

    /// <summary>CSkill 伤害下限/上限（记录 <c>+20/+24</c>；本仓 Skill.xml 只有单个 <c>Damage</c> ⇒ 两槽同值）。</summary>
    public const int RecordDamageMin = 20;

    /// <summary>CSkill 伤害上限（见 <see cref="RecordDamageMin"/>）。</summary>
    public const int RecordDamageMax = 24;

    // Define.lua:207-212 的技能伤害型。
    public const int SkillDamageNone = 0;
    public const int SkillDamageFenrir = 1;
    public const int SkillDamageCursed = 2;
    public const int SkillDamageWizard = 3;
    public const int SkillDamagePhysi = 4;

    /// <summary>Fenrir 除数槽基址（<c>{Class}PlasmaStormDamageConstA</c>，16 职业 × 4 连续槽）。</summary>
    public const int FenrirDivisorSlotBase = 16840;

    /// <summary>Character.dat 当前表；Fenrir 的 16×4 除数与配置常量从此读取（宿主接线）。</summary>
    public static CharacterInfoTable? Configuration { get; set; }

    /// <summary>
    /// ★ G-06 Wizard「诺娃」（CSkill 号 40）的本职业三常数槽基址 ——
    /// 原生 <c>sub_1402C7890</c> 读 <c>dword_1444D5A4C/1444D5A8C/1444D5ACC[Class]</c>
    /// （三个 16 项 int 数组，地址差恰为 0x40 = 16×4 ⇒ 逐职业一项），
    /// 对应 Character.dat 的 <c>{Class}NovaDamageConstA/B/C</c>（槽 16727/16743/16759 起，逐职业 +1）。
    /// </summary>
    public const int WizardNovaSlotBaseA = 16727;
    public const int WizardNovaSlotBaseB = 16743;
    public const int WizardNovaSlotBaseC = 16759;

    /// <summary>原生 <c>*(WORD*)(CSkill+10) == 40</c> 这一支才走「诺娃」公式（<c>sub_1402C7890:L164</c>）。</summary>
    public const int WizardNovaSkillNumber = 40;

    public static int SkillDamageFenrirComputes { get; private set; }
    public static int SkillDamageCursedComputes { get; private set; }
    public static int SkillDamageWizardComputes { get; private set; }
    public static int SkillDamagePhysiComputes { get; private set; }
    public static int SkillDamageUnmodeledTypes { get; private set; }
    /// <summary>原生 <c>"[GetAttackDamageWizard] Nova Damage Const C is 0"</c> 那条 <c>return 0</c> 支的计数。</summary>
    public static int SkillDamageWizardNovaDivisorZero { get; private set; }

    /// <summary>
    /// <c>InitDamage</c> —— 复刻引擎四型分派（<c>sub_1402BD460:L2544-2618</c>）：
    /// <list type="bullet">
    /// <item><b>1 Fenrir</b>（<c>sub_1402C8E90</c>）：<c>min + rand()%span + Σ(属性 ÷ 本职业除数)</c>，
    /// 尾段会心/卓越/PvP 附加，最后减防御。</item>
    /// <item><b>2 Cursed</b>（<c>sub_1402C8810</c>）：
    /// <c>min = 记录+20 + p[208]{CurseDamageMin}</c>、<c>max = 记录+24 + p[209]{CurseDamageMax}</c>，
    /// 两支再加同一个 <c>v17 = p[692] + p[766]{SkillDamageBonus} + 技能族项</c>。</item>
    /// <item><b>3 Wizard</b>（<c>sub_1402C7890</c>）：常规支 <c>min/max = 记录+20/+24 + p[206/207]{MagicDamageMin/Max}</c>；
    /// CSkill 号 40「诺娃」支另加 <c>base = (力+加力)/C + 诺娃层数×A×B</c>，
    /// 且本职业除数 C 为 0 时原生直接 <c>return 0</c>。</item>
    /// <item><b>4 Physi</b>（<c>sub_1402C6BA0</c> 骨架）：以本仓已证的物理掷点
    /// （<see cref="PvePhysicalDamage.Roll"/>，含防御）为基础 —— 原生 min/max + 精通 opt 链未建模；
    /// 会心/卓越/PvP 附加同尾段，防御不重复减。</item>
    /// </list>
    /// <para>⚠ <b>两支共同的未建模项</b>（按 0，不伪造）：技能族 min/max 调整
    /// <c>sub_1403B3D80</c> 与 <c>sub_14028B930</c>/<c>sub_14028C160</c>、
    /// BonusManager 的 <c>sub_1403E9030</c> 七支（id 1/8/5/12/7/14/22）、<c>p[692]</c>（字节 2768 未登记）、
    /// <c>p[848]</c> 起的多条件加成 —— 全部属 G-08「BonusManager 效果倍率」，见总账。
    /// Wizard 打怪物时原生还会用 <c>sub_1402C6550</c> 重算防御项 <c>a6</c>，本仓仍按普通防御减。</para>
    /// <paramref name="flags"/> 出参 = 引擎 <c>v428</c>：3 = 会心段、2 = 卓越段（进 <c>C1 24 F3</c> [12..13]）。
    /// </summary>
    public static int ComputeSkillDamage(GameObject caster, GameObject target, int skill, int damageType,
        Random random, out int flags)
    {
        flags = 0;
        int min = Math.Max(0, ReadRecordField(skill, RecordDamageMin));
        int max = Math.Max(min, ReadRecordField(skill, RecordDamageMax));
        int term = 0;
        int damage;
        bool defenseAlreadySubtracted = false;

        switch (damageType)
        {
            case SkillDamageFenrir:
                SkillDamageFenrirComputes++;
                term = FenrirStatTerm(caster);
                damage = min + random.Next(Math.Max(1, max - min)) + term;
                break;

            case SkillDamageCursed:
            {
                // 原生 sub_1402C8810:L98-120 —— 项加在两支上 ⇒ 等价于「掷完再补」，
                // 但 span 要用**加完之后**的上下界（CurseDamageMin≠CurseDamageMax 时与记录 span 不同）。
                SkillDamageCursedComputes++;
                int lo = min + TryGetInt(caster, "CurseDamageMin");
                int hi = max + TryGetInt(caster, "CurseDamageMax");
                damage = RollBetween(lo, hi, random) + TryGetInt(caster, "SkillDamageBonus");
                // 尾段基准 = 原生「最终 max」（含同一项）；项已折进 damage ⇒ term 置 0。
                term = 0;
                max = hi + TryGetInt(caster, "SkillDamageBonus");
                break;
            }

            case SkillDamageWizard:
            {
                // 原生 sub_1402C7890:L161-190：常规支 min/max = 记录+20/+24 + 魔法攻上下；
                // CSkill 号 40 走「诺娃」——再叠 base = (力+加力)/除数C + 诺娃层数×A×B，
                // 且除数 C == 0 时原生打日志后裸 return 0。
                SkillDamageWizardComputes++;
                int magicMin = TryGetInt(caster, "MagicDamageMin");
                int baseTerm = 0;
                if (skill == WizardNovaSkillNumber)
                {
                    // ★ 三常数按哪个职业取下标：原生 `*(WORD*)(a3+128) != 1`（目标不是玩家）用**施法者**
                    //   的 Class（:L171-174），目标是玩家时改用**受击者**的 Class（:L181-186 的 v15）
                    //   —— 同一支两套常数，别当成一个。
                    int novaCls = IsUser(target) ? TryGetInt(target, "Class") : TryGetInt(caster, "Class");
                    int divisor = NovaConst(novaCls, WizardNovaSlotBaseC);
                    if (divisor == 0)
                    {
                        // 原生同样裸 return 0（"[GetAttackDamageWizard] Nova Damage Const C is 0, Class: %d"）。
                        SkillDamageWizardNovaDivisorZero++;
                        return 0;
                    }
                    baseTerm = (TryGetInt(caster, "Strength") + TryGetInt(caster, "AddStrength")) / divisor
                        + TryGetInt(caster, "SkillNovaCount") * NovaConst(novaCls, WizardNovaSlotBaseA)
                        * NovaConst(novaCls, WizardNovaSlotBaseB);
                }
                int lo = min + magicMin + baseTerm;
                int hi = max + TryGetInt(caster, "MagicDamageMax") + baseTerm;
                damage = RollBetween(lo, hi, random);
                // 尾段基准 = 原生「最终 max」；项已折进 damage ⇒ term 置 0。
                term = 0;
                max = hi;
                break;
            }

            case SkillDamagePhysi:
                SkillDamagePhysiComputes++;
                damage = PvePhysicalDamage.Roll(PveStats.Capture(caster), PveStats.Capture(target), random);
                defenseAlreadySubtracted = true;
                max = damage;
                break;

            case SkillDamageNone:
                // 型 0 = 调用方第 7 参；0x19 各支恒传 0（反汇编 mov [rsp+0x30], 0）⇒ 0 伤害。
                return 0;

            default:
                SkillDamageUnmodeledTypes++;
                return 0;
        }

        // 会心：`(p[637] + p[771]) − 目标[778] > rand()%100` ⇒ 旗 = 3（p[637]/[638] 未建模按 0）。
        if ((float)TryGetDouble(caster, "CriticalDamageRate") - TryGetInt(target, "ResistCriticalDamageRate")
            > random.Next(100))
        {
            flags = 3;
            damage = defenseAlreadySubtracted
                ? damage + TryGetInt(caster, "CriticalDamage")
                : term + max + TryGetInt(caster, "CriticalDamage");
        }

        // 卓越：`(p[639] + p[773]) − 目标[779] > rand()%100` ⇒ 旗 = 2。
        if ((float)TryGetDouble(caster, "ExcellentDamageRate") - TryGetInt(target, "ResistExcellentDamageRate")
            > random.Next(100))
        {
            flags = 2;
            int basis = defenseAlreadySubtracted ? damage : term + max;
            damage = TryGetInt(caster, "ExcellentDamage") + 120 * basis / 100;
        }

        // 双方皆玩家 ⇒ += p[804]（DamagePvP）。
        if (IsUser(caster) && IsUser(target))
        {
            damage += TryGetInt(caster, "DamagePvP");
        }

        // MSV 870 > 0 ⇒ += MSV 869（Physi L665-666，档位加伤）。
        if (MasterSkillValueCore(caster, 870) > 0)
        {
            damage += (int)MasterSkillValueCore(caster, 869);
        }

        if (!defenseAlreadySubtracted)
        {
            damage -= TryGetInt(target, "Defense");
        }

        return Math.Max(0, damage);
    }

    private static int ReadRecordField(int skill, int offset)
        => SkillRecordField is { } read ? read(skill, offset) : -1;

    /// <summary>
    /// 原生 <c>sub_1402C8810:L295-301</c> / <c>sub_1402C7890</c> 同形的上下界掷点：
    /// <c>if (span &lt; 1) span = 1;</c> 然后 <c>lo + rand % span</c>。
    /// </summary>
    private static int RollBetween(int lo, int hi, Random random)
        => lo + random.Next(Math.Max(1, hi - lo));

    /// <summary>
    /// 「诺娃」三常数之一：<c>Character.dat</c> 的 <c>{Class}NovaDamageConst⟨A/B/C⟩</c>
    /// （<paramref name="slotBase"/> + <paramref name="classIndex"/>）。
    /// <para>原生下标是 <c>*(WORD*)(对象+180)</c> 的 Class；打玩家时用的是<b>受击者</b>的职业，
    /// 见 <see cref="ComputeSkillDamage"/> 的 Wizard 支。表未接线或职业号越界 ⇒ 0，
    /// 与 <see cref="FenrirStatTerm"/> 的处置一致（不伪造常数）。</para>
    /// </summary>
    private static int NovaConst(int classIndex, int slotBase)
    {
        if (Configuration is not { } table)
        {
            return 0;
        }

        return (uint)classIndex >= CharacterInfoTable.ClassCount ? 0 : table.Get(slotBase + classIndex);
    }

    /// <summary>Fenrir 属性项：力/敏/体/能 ÷ 本职业 4 除数（<c>{Class}PlasmaStormDamageConstA..D</c>）。</summary>
    private static int FenrirStatTerm(GameObject caster)
    {
        if (Configuration is not { } table)
        {
            return 0;
        }

        int cls = TryGetInt(caster, "Class");
        if ((uint)cls >= CharacterInfoTable.ClassCount)
        {
            return 0;
        }

        int slot = FenrirDivisorSlotBase + 4 * cls;
        int Divide(int stat, int divisor) => divisor > 0 ? stat / divisor : 0;
        return Divide(TryGetInt(caster, "Strength"), table.Get(slot))
            + Divide(TryGetInt(caster, "Dexterity"), table.Get(slot + 1))
            + Divide(TryGetInt(caster, "Vitality"), table.Get(slot + 2))
            + Divide(TryGetInt(caster, "Energy"), table.Get(slot + 3));
    }

    // ================================================================
    //  内部件
    // ================================================================

    /// <summary>判距 —— 复用 Lua 的技能自身 Radio + SwordFuryConstB + 1009 加成（<c>sub_140462BF0</c>），
    /// 83 轮「已实装」判决的复用点）；<b>锚点由调用方给</b>（SpinStep = 主目标 / Gladiator = 施法者）。</summary>
    private static bool DistanceGate(GameObject caster, int skill, int anchorX, int anchorY, int x, int y)
    {
        HitJudgeCalls++;
        if (skill > SkillIndexMax)
        {
            return false;
        }

        if (LuaCalcHostApi.CheckSkillRadioCore(caster, skill, anchorX, anchorY, x, y))
        {
            HitJudgePassed++;
            return true;
        }

        return false;
    }

    /// <summary>收尾动画广播 —— <c>sub_140484800</c>（构帧 <c>C3 09 19</c>，与本仓
    /// <c>SkillSendProtocol.BuildGcSkillAttack</c> 同帧；55 轮 GCSkillAttackSend 的引擎侧复用点）。</summary>
    private static void GcSkillAttack(GameObject caster, int skill, GameObject target)
    {
        byte[] frame = SkillSendProtocol.BuildGcSkillAttack(caster.Index, skill, target.Index, 1);
        if (caster.TryGet("Type", out object? typeRaw) && typeRaw is not null
            && Convert.ToInt32(typeRaw) == GameObject.ObjectTypeUser)
        {
            SendFrame?.Invoke(caster.Index, frame);
        }

        ViewportTables.BroadcastSeenBy(caster.Index, frame);
    }

    /// <summary>施法者 SeenBy（obj+1120 = VpPlayer2）枚举 —— 爆炸目标集。</summary>
    private static IEnumerable<(byte Type, int Number)> EnumerateSeenBy(int ownerIndex)
    {
        return ViewportTables.GetSeenByEntries(ownerIndex);
    }

    private static int GetX(GameObject go) => TryGetInt(go, "X");

    private static int GetY(GameObject go) => TryGetInt(go, "Y");

    /// <summary>
    /// <c>obj+5512</c> 伤害基数 —— ★ R176 起真读 <c>AddSplashDamage</c>（原以为「未建模」，
    /// 其实 <c>GameObjectProperties</c> 里早有定名）。
    /// <para>一手证据：<c>sub_140479820</c> 伪码第 77 行
    /// <c>n715827882 = *(_DWORD *)(p_n0x658F + 5512) + a4;</c> —— 伤害 = 本字段 + 脚本给的 bonus。</para>
    /// </summary>
    private static int BaseDamage5512(GameObject go) => TryGetInt(go, "AddSplashDamage");

    private static int TryGetInt(GameObject go, string property)
    {
        if (go.TryGet(property, out object? raw) && raw is not null)
        {
            try
            {
                return Convert.ToInt32(raw);
            }
            catch (FormatException)
            {
            }
            catch (InvalidCastException)
            {
            }
        }

        return 0;
    }

    private static string? TryGetString(GameObject go, string property)
        => go.TryGet(property, out object? raw) && raw is not null ? raw as string : null;

    private static double TryGetDouble(GameObject go, string property)
    {
        if (go.TryGet(property, out object? raw) && raw is not null)
        {
            try
            {
                return Convert.ToDouble(raw);
            }
            catch (FormatException)
            {
            }
            catch (InvalidCastException)
            {
            }
        }

        return 0;
    }

    private static double MasterSkillValueCore(GameObject go, int skillIndex)
        => LuaCalcHostApi.MasterSkillValueCore(go, skillIndex);
}
