namespace MuServer.GameServer;

/// <summary>
/// S21 AntiHack 实装(2026-09-05)。
/// 逻辑从脱壳 GameServer 反编译还原(伪代码: S21/_s21_re/gs_antihack_core_4.txt):
///   - CheckAllowSendSkill  = 0x1402BBC70: elapsedMs + tDelMs 与职业 BasicDelayTolerance 比较
///   - CheckJuper           = 0x1402BCD80: 跳跃技能白名单 + 目标对象门 + 技能记录 +272 Range
///   - CheckMapMoveDistance = 0x14041CED0: dx/dy 超过 AntihackMoveDistance* 配置判违规
///   - CheckItemEquip       = 0x140390730 的完整门序在 ItemMoveExecutor.PassesTargetSlotGate
///     （0x24 背包/交易窗/仓库→背包三执行器均已调用）；本类保留其复核入口。
/// 配置键与原版 ini 完全一致(GameServerConfig.Antihack*)。
/// </summary>
internal sealed class AntiHackManager
{
    private readonly GameServerConfig _config;
    private readonly ServerLog _log;

    // 原版 a1+6744+8*skillIdx 是每个角色对象自己的表，不能跨角色按技能号共用。
    private readonly System.Collections.Generic.Dictionary<(string Account, string Name, int Skill, ClientSession Session), long> _lastSkillTick = new();

    public AntiHackManager(GameServerConfig config, ServerLog log) { _config = config; _log = log; }

    /// <summary>
    /// ★ 2026-11-03：`AntiSpeedEnable == 0` 时被跳过的技能 CD 门次数（自检/状态面）。
    /// </summary>
    internal int SpeedGateDisabledByConfig { get; private set; }

    /// <summary>
    /// 原版 0x1402BBC70 BasicDelay 门：elapsedMs + tDelMs != -1 且小于职业阈值则拒绝。
    /// sub_14017AE50 返回纳秒；原生差值 / 1,000,000 后加收包队列等待毫秒数 tDel。
    /// Environment.TickCount64 已是毫秒，不能再 / 1000。阈值索引是对象 +180 Class，非地图。
    /// </summary>
    internal bool CheckAllowSendSkill(ClientSession session, int skillIndex, int skillType, int tDelMs)
        => CheckAllowSendSkillAt(session, skillIndex, skillType, tDelMs, Environment.TickCount64);

    internal void ForgetSession(ClientSession session)
    {
        lock (_lastSkillTick)
        {
            foreach (var key in _lastSkillTick.Keys.Where(k => ReferenceEquals(k.Session, session)).ToArray())
            { _lastSkillTick.Remove(key); }
        }
    }

    internal bool CheckAllowSendSkillAt(
        ClientSession session, int skillIndex, int skillType, int tDelMs, long nowMs)
    {
        // ★ 2026-11-03（ini `AntiSpeedEnable` → 槽 `0x1444D4364`）：原生 `sub_1402BBC70` 的**第一句**
        //   就是 `0x1402BBC81 cmp [0x1444D4364], 0` / `0x1402BBC92 je 0x1402BC542`（跳函数尾）——
        //   即**为 0 时整支 CD 门跳过、恒放行**。本仓此前恒执行该门 ⇒ 配 0 也照样拦连发。
        //   缺省 1（部署件也是 1）⇒ 与原行为逐字一致。
        if (_config.AntiSpeedEnable == 0)
        {
            SpeedGateDisabledByConfig++;
            return true;
        }

        // 原版 skillType==3 把表索引归零；LastCast 表属于角色对象，因此复合键包含角色身份。
        int tableSkillIndex = skillType == 3 ? 0 : skillIndex;
        int classIndex = session.SessionClass;
        if ((uint)tableSkillIndex >= 3000 || (uint)classIndex >= 16
            || classIndex >= _config.AntihackBasicDelayToleranceByClass.Length)
            return false;
        int minimumDelayMs = _config.AntihackBasicDelayToleranceByClass[classIndex];
        string account = session.AccountId ?? string.Empty;
        string name = session.CharacterName ?? string.Empty;
        var key = (account, name, tableSkillIndex, session);
        lock (_lastSkillTick)
        {
            _lastSkillTick.TryGetValue(key, out long last);
            long adjusted = nowMs - last + tDelMs;
            if (adjusted != -1 && adjusted < minimumDelayMs)
            {
                if (_config.WriteAntiHackLog)
                    _log.Warn($"[AntiHack][CheckAllowSendSkill][BasicDelay][SkillIndex:{tableSkillIndex}][CalcTime:{adjusted}][skillType:{skillType}][tDel:{tDelMs}] [Account:{account}][Name:{name}]");
                return false;
            }

            // 原版只在 CD 门通过后更新 last tick；拒绝请求不能刷新计时。
            _lastSkillTick[key] = nowMs;
        }
        return true;
    }

    /// <summary>
    /// Jump-whitelist from <c>sub_1402BCD80 CheckJuper</c> (<c>0x1402bcd80</c>): the switch admits
    /// <c>0x13..0x18</c>, <c>0x104</c>, <c>0x106..0x109</c>, <c>0x10D</c>, plus
    /// <c>631/651/813/2028/2082</c>. <c>0x105</c> and <c>0x10A..0x10C</c> are <b>not</b> jump skills;
    /// the old <c>0x104..0x109</c> range wrongly admitted <c>0x105</c>.
    /// </summary>
    public static bool IsJumperSkill(int skillIndex) =>
        skillIndex is (>= 0x13 and <= 0x18) or 0x104 or (>= 0x106 and <= 0x109) or 0x10D
            or 631 or 651 or 813 or 2028 or 2082;

    /// <summary>Target-side snapshot used by <see cref="CheckJuper"/> (native obj +352/+354/+358/+252/+540).</summary>
    internal readonly record struct JumperTarget(int Index, int Map, int X, int Y, float Life, int State);

    internal static JumperTarget MakeJumperTarget(
        int index, int map, int x, int y, float life, int state) =>
        new(index, map, x, y, life, state);

    /// <summary>跳跃条件门允许的职业号：<c>((cls-2) &amp; 0xFFF3) == 0 &amp;&amp; cls != 14</c> ⇒ {2, 6, 10}。</summary>
    internal static bool IsJumpConditionClass(int cls) => ((cls - 2) & 0xFFF3) == 0 && cls != 14;

    /// <summary>精灵（class 2）与火枪手（class 10）允许的武器 KindB 集合（原生 <c>_bittest64(0x200000004002)</c> = {1,14,45}）。</summary>
    private static bool IsGunCrusherWeaponKindB(int kindB) => kindB is 1 or 14 or 45;

    /// <summary>
    /// <b>0x10 走路帧是否要过 <c>CheckJuper</c></b>（纯判决，供台架逐条钉）。
    /// <para>原版行为（R166 一手）：分发器 <c>case 16</c> 恒以 <c>a2 = 0</c> 调
    /// <c>sub_14041C0E0</c> ⇒ 每一帧 0x10 都过门块，与 <c>TemporalSkillIndex</c> 无关。
    /// 本仓默认关（<paramref name="walkGateEnabled"/> = false），因为客户端普通走路帧
    /// <c>[8..9]</c> 的填充值还没有真帧取证。</para>
    /// <para>打开后仍需 <paramref name="targetResolved"/>：<c>[8..9]</c> 解析不出真实目标对象 ⇒ 原码
    /// <c>resolve</c> 失败、门内无目标可比 ⇒ 放行（不做无目标检查）。</para>
    /// </summary>
    public static bool ShouldRunJumperGate(
        bool walkGateEnabled, int temporalSkill, bool targetResolved)
    {
        // 跳跃支（+5040 != 0）：老路，恒过门。
        if (temporalSkill != 0)
        {
            return true;
        }

        // 普通走路：只有开关打开且帧里带真实目标时才过门。
        return walkGateEnabled && targetResolved;
    }

    /// <summary>
    /// 原生 <c>sub_1402BC930 CheckConditionForJumper</c>（1,099B，IDA 9.5 伪码见
    /// <c>docs/evidence/gs-s20s21-native-20261101/families/sub_1402BC930.c</c>）——
    /// <c>CheckJuper</c>（<c>sub_1402BCD80</c>）在非 651 支、目标解析之后调用的**第一道门**：
    /// 调用点参数 = <c>(obj, 目标对象, 帧X, 帧Y, TemporalSkill, &amp;dist, &amp;tick)</c>。
    ///
    /// <para>门序（逐行照抄）：同对象拒 → 不同图拒 → 目标 <c>+252 Life==0</c> 或 <c>+540 State!=2</c>
    /// 静默拒 → 算两段距离 → **<c>TemporalSkill != 0</c> 直接放行（后三道只管普通攻击）** →
    /// 职业 ∈ {2,6,10} → 目标距离 / 位置距离 ≤（class 2 ? 6 : 8）→ 武器门
    /// （class 2：KindB==1 ∧ KindA∈{8 弓, 9 弩}；class 10：KindB∈{1,14,45} ∧ KindA==84 魔枪；
    /// class 6：不查武器）。</para>
    ///
    /// <para><b>接线现状</b>：本仓 0x10 只走跳跃支（<c>+5040 != 0</c>），而原生对非零 TemporalSkill
    /// 在本门里第一步就 return 1 ⇒ **生产语义等价**；普通攻击支（<c>+5040 == 0</c>）仍卡在
    /// 0x10 帧 <c>[8..9]</c> 目标槽语义无静态定论（总账 G-33），故本门暂不可达——
    /// 但模型与真值表已按一手伪码落码并锁定（去掉任一门即自检红）。</para>
    /// </summary>
    /// <param name="selfIndex">施法者对象索引（同对象门）。</param>
    /// <param name="selfClass">施法者职业（<c>obj+180</c> u16）。</param>
    /// <param name="selfMap">施法者地图（<c>obj+358</c>）。</param>
    /// <param name="currentX">施法者当前 X（<c>obj+352</c>）。</param>
    /// <param name="currentY">施法者当前 Y（<c>obj+354</c>）。</param>
    /// <param name="target">目标快照（原生解引用 <c>ObjectTable[targetSlot]</c>）。</param>
    /// <param name="frameX">0x10 帧 [3]（原生 a3，u8）。</param>
    /// <param name="frameY">0x10 帧 [5]（原生 a4，u8）。</param>
    /// <param name="temporalSkill">对象 <c>+5040 TemporalSkillIndex</c>（原生 a5）。</param>
    /// <param name="weaponItemIndex">武器槽记录主码（原生 <c>*(i16*)(obj+1176+6)</c>）。</param>
    /// <param name="findItem">物品表查表器（未装载 ⇒ null ⇒ 视作武器不合法）。</param>
    /// <param name="targetDistance">输出：施法者↔目标对象距离（原生 out a6）。</param>
    /// <param name="positionDistance">输出：施法者↔帧位置距离（原生 out a7）。</param>
    /// <param name="reason">拒绝原因（日志用；<c>null</c> = 放行）。</param>
    internal bool CheckConditionForJumper(
        int selfIndex,
        int selfClass,
        int selfMap,
        int currentX,
        int currentY,
        JumperTarget target,
        int frameX,
        int frameY,
        int temporalSkill,
        int weaponItemIndex,
        Func<int, ItemEntry?> findItem,
        out int targetDistance,
        out int positionDistance,
        out string? reason)
    {
        targetDistance = Euclidean(currentX, currentY, target.X, target.Y);
        positionDistance = Euclidean(currentX, currentY, frameX, frameY);
        reason = null;

        if (target.Index == selfIndex)
        {
            reason = "jumper and target is same";
            return RejectCondition(temporalSkill, reason);
        }

        if (target.Map != selfMap)
        {
            reason = "jumper and target not the same map";
            return RejectCondition(temporalSkill, reason);
        }

        // 原生静默拒（无日志）：目标已死或状态不在可跳态。
        if (target.Life == 0f || target.State != 2)
        {
            reason = "target not jumpable";
            return false;
        }

        // ★ 原生：`if (a5 != 0) return 1;` —— 后三道（职业/距离/武器）只对普通攻击生效。
        if (temporalSkill != 0)
        {
            return true;
        }

        if (!IsJumpConditionClass(selfClass))
        {
            reason = "class dont allow for jump in normal Attack";
            return RejectCondition(temporalSkill, reason);
        }

        int limit = selfClass == 2 ? 6 : 8;
        if (targetDistance > limit)
        {
            reason = "target distance is to long";
            return RejectCondition(temporalSkill, reason);
        }

        if (positionDistance > limit)
        {
            reason = "position distance is to long";
            return RejectCondition(temporalSkill, reason);
        }

        ItemEntry? weapon = weaponItemIndex is >= 0 and <= ItemTable.ItemIndexMax
            ? findItem(weaponItemIndex)
            : null;

        if (selfClass == 2)
        {
            if (weapon is not { KindB: 1 } bow || bow.KindA is not (8 or 9))
            {
                reason = "elf dont have bow or crossbow";
                return RejectCondition(temporalSkill, reason);
            }
        }
        else if (selfClass == 10)
        {
            if (weapon is not { KindA: 84 } gun || !IsGunCrusherWeaponKindB(gun.KindB))
            {
                reason = "GunCrusher dont have bow or crossbow";
                return RejectCondition(temporalSkill, reason);
            }
        }

        return true;
    }

    private bool RejectCondition(int temporalSkill, string reason)
    {
        if (_config.WriteAntiHackLog && _log is not null)
        {
            _log.Warn($"[AntiHack][CheckConditionForJumper][Type:{temporalSkill}] error {reason}");
        }
        return false;
    }

    /// <summary>
    /// Native <c>sub_1402BCD80 CheckJuper</c> for the jump branch (<c>obj+5040 != 0</c>), called from
    /// <c>sub_14041C0E0</c> (CG 0x10) before coordinates are written.
    ///
    /// <para>门序（照抄伪码）：原地不动拒 → 非 651 需合法目标槽（1..0x658F）+ 目标对象
    /// （非本人 / 同图 / <c>+252 Life != 0</c> / <c>+540 State == 2</c>）→ 包内技能号必须在跳类白名单
    /// → 必须等于 <c>obj+5040</c> → 技能记录自身 &lt;= 0xBB7 → 欧氏距离 &lt;= 技能记录 <c>+272 Range</c>
    /// → 非 651 时 <c>obj+5032</c>（施法时目标）只能是 -1 或等于包内目标槽。</para>
    /// <para>651 支不看目标对象，只按欧氏距离对 Range 判定（原生 <c>TemporalSkillIndex==651</c> 分支）。</para>
    /// <para>普通走路（<c>obj+5040 == 0</c>）在原生仍会进本函数做目标/距离门，但 S21 客户端的普通
    /// 0x10 目标槽取值无静态定论（见 MovementProtocol 偏差②）⇒ 生产只在 jump 支调用本函数。</para>
    /// </summary>
    /// <param name="selfIndex">施法者对象索引（同目标门）。</param>
    /// <param name="selfMap">施法者地图（同图门）。</param>
    /// <param name="currentX">施法者当前 X（<c>obj+352</c>）。</param>
    /// <param name="currentY">施法者当前 Y（<c>obj+354</c>）。</param>
    /// <param name="frameX">0x10 帧 [3]。</param>
    /// <param name="frameY">0x10 帧 [5]。</param>
    /// <param name="frameSkill">0x10 帧 [4]&lt;&lt;8|[6]。</param>
    /// <param name="targetSlot">0x10 帧 [8..9]（u16 LE）。</param>
    /// <param name="temporalSkill">对象 <c>+5040 TemporalSkillIndex</c>。</param>
    /// <param name="castTargetSlot">对象 <c>+5032 SkillTargetIndex</c>（施法时写入，-1 = 无）。</param>
    /// <param name="resolveTarget">目标槽 → 目标快照；查无 ⇒ null。</param>
    /// <param name="readSkillField">2584B 技能记录字段读器（未装载 ⇒ -1）。</param>
    internal bool CheckJuper(
        int selfIndex,
        int selfMap,
        int currentX,
        int currentY,
        int frameX,
        int frameY,
        int frameSkill,
        int targetSlot,
        int temporalSkill,
        int castTargetSlot,
        Func<int, JumperTarget?> resolveTarget,
        Func<int, int, int> readSkillField)
    {
        if (currentX == frameX && currentY == frameY)
        {
            RejectJuper(temporalSkill, targetSlot, "same position");
            return false;
        }

        int distance;
        if (temporalSkill == 651)
        {
            distance = Euclidean(currentX, currentY, frameX, frameY);
        }
        else
        {
            if ((uint)(targetSlot - 1) > 0x658E)
            {
                RejectJuper(temporalSkill, targetSlot, "target invalid");
                return false;
            }

            JumperTarget? target = resolveTarget(targetSlot);
            if (target is not { } resolved)
            {
                RejectJuper(temporalSkill, targetSlot, "target missing");
                return false;
            }

            if (resolved.Index == selfIndex)
            {
                RejectJuper(temporalSkill, targetSlot, "jumper and target same");
                return false;
            }

            if (resolved.Map != selfMap)
            {
                RejectJuper(temporalSkill, targetSlot, "not same map");
                return false;
            }

            if (resolved.Life == 0f || resolved.State != 2)
            {
                RejectJuper(temporalSkill, targetSlot, "target not jumpable");
                return false;
            }

            distance = Euclidean(currentX, currentY, frameX, frameY);
        }

        if (!IsJumperSkill(frameSkill))
        {
            RejectJuper(temporalSkill, targetSlot, $"skill {frameSkill} not valid for jump");
            return false;
        }

        if (temporalSkill != frameSkill)
        {
            RejectJuper(temporalSkill, targetSlot, $"invalid skill index for jumper {temporalSkill}/{frameSkill}");
            return false;
        }

        if (frameSkill > 0xBB7 || readSkillField(frameSkill, 0) > 0xBB7)
        {
            RejectJuper(temporalSkill, targetSlot, "skill information wrong");
            return false;
        }

        int range = readSkillField(frameSkill, 272);
        if (distance > range)
        {
            RejectJuper(temporalSkill, targetSlot, $"position distance too long {distance}/{range}");
            return false;
        }

        if (temporalSkill != 651
            && castTargetSlot != -1
            && ((uint)castTargetSlot > 0x658F || castTargetSlot != targetSlot))
        {
            RejectJuper(temporalSkill, targetSlot,
                $"skill target wrong {castTargetSlot}/{targetSlot}");
            return false;
        }

        return true;
    }

    private void RejectJuper(int temporalSkill, int targetSlot, string reason)
    {
        if (_config.WriteAntiHackLog && _log is not null)
        {
            _log.Warn(
                $"[AntiHack][CheckJuper][Type:{temporalSkill}] {reason} [Target:{targetSlot}]");
        }
    }

    private static int Euclidean(int ax, int ay, int bx, int by)
    {
        double dx = ax - bx;
        double dy = ay - by;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 原版 <c>0x14041CED0</c> 走路门①：<c>dx = X - pkt[3]</c>、<c>dy = Y - pkt[4]</c>，
    /// 任一轴 <c>|d| &gt; dword_1444D43AC</c> ⇒ 拒。<c>43AC</c> 与加载器 <c>sub_14044FB10</c>
    /// 的 <c>*(a1+61116)</c> 同槽 ⇒ = <c>AntihackOnMoveDistanceX</c>（<b>双轴同用 X 键</b>，原生如此）。
    /// </summary>
    public bool CheckMapMoveDistance(string account, string name, int dx, int dy)
    {
        int limit = _config.AntihackOnMoveDistanceX;
        if (dx < -limit || dx > limit || dy < -limit || dy > limit)
        {
            if (_config.WriteAntiHackLog)
                _log.Warn($"[AntiHack] Map Move Distance over config tiles, User Name : {name}({account})");
            return false;
        }
        return true;
    }

    public void AnnounceCheater(string account, string hwid, string reason)
    {
        if (_config.AntihackGlobalAnnounceCheater != 0) _log.Info($"[AntiHack] Cheater {account} HID={hwid} reason={reason}");
        if (_config.AntihackDisconnectCharacter != 0) _log.Info($"[AntiHack] Disconnect {account}");
        if (_config.AntihackBanHardwareId != 0) _log.Info($"[AntiHack] Ban HID {hwid}");
    }

    /// <summary>
    /// ★ 高/中危报告 —— 2026-11-03（原登记 <c>AntiHackManager.cs:103</c>）：
    /// <b>四个处置开关此前只写日志</b> —— <c>AntihackGlobalAnnounceCheater</c>(105) /
    /// <c>AntihackDisconnectCharacter</c>(106) / <c>AntihackBanHardwareId</c>(107) 只调 <c>_log.Info</c>，
    /// <c>AntihackBanCharacter</c> 连日志都没有 ⇒ <c>GameServerConfig.cs:44-47</c> 载入的四键
    /// <b>不产生任何广播 / 断线 / 封号 / 拉黑副作用</b>，等同死配置。
    ///
    /// <para><b>★★ 2026-11-03 更正（本轮实测推翻旧结论，必读）</b>：旧账写「三个槽在 <c>.text</c>
    /// 双向都空 ⇒ 读者只在 Themida 段」—— <b>那是扫描假阴性</b>。用 capstone 线性解码重建镜像
    /// （<c>.text</c> 1,346,232 条 + <c>.themida</c> 3,677,135 条）后，三键<b>各有 1 处 .text 读者</b>，
    /// 且集中在同一个函数里：</para>
    /// <code>
    /// 0x1404B055B  cmp dword [0x1444D439C], 1   → 公告（节流表 [r13+r8*4+0x44D6768]，语言串 922，call 0x14034D700）
    /// 0x1404B05D8  cmp dword [0x1444D43A4], 1   → call 0x14031C950(obj,…,1)   封号
    /// 0x1404B05F8  cmp dword [0x1444D43A8], 1   → call 0x140322750(obj,…)      第四键（本仓未建模）
    /// 0x1404B0613  cmp dword [0x1444D43A0], 1   → 写日志 0x1404B48B0 + call [IAT 0x140515260]  断链
    /// </code>
    /// <para>⇒ ① 四键<b>原生确实被执行</b>，此前「只能由重写侧编策略」的判断作废；
    /// ② 原生判定是 <c>== 1</c> 的<b>精确比较</b>（本类原写 <c>!= 0</c>，本轮按二进制订正）；
    /// ③ 存在第四键 <c>0x1444D43A8</c>（= <c>AntihackBanHardwareId</c> 家族），本仓已按 <c>BanHardwareId</c> 接入。</para>
    /// <para><b>仍未取证</b>：<c>0x14034D700</c> 的帧形（公告走本仓既有公告帧构造器，可能不同形）、
    /// <c>0x1444D43A8</c> 与 ini 四键的<b>准确对应关系</b>（按槽位顺序推断）、节流表 <c>0x44D6768</c> 的取值域。</para>
    /// </summary>
    /// <param name="session">触发违规的会话（断线 / 身份来源）。</param>
    /// <param name="reason">违规原因（日志与公告正文）。</param>
    internal void AnnounceCheater(ClientSession session, string reason)
    {
        string account = session.AccountId ?? string.Empty;
        string name = session.CharacterName ?? string.Empty;
        string hwid = session.HardwareId ?? string.Empty;

        // ★ 2026-11-03 按二进制订正：原生是 `cmp dword [slot], 1 / jne` 的**精确 == 1**，
        //   不是「非 0 即开」。写 2 在原版里等于关 —— 这里对齐。
        bool announce = _config.AntihackGlobalAnnounceCheater == 1;
        bool disconnect = _config.AntihackDisconnectCharacter == 1;
        bool banAccount = _config.AntihackBanCharacter == 1;
        bool banHwid = _config.AntihackBanHardwareId == 1;

        // ★ 2026-11-03（ini `SendGlobalPostInCheatDetection` → 槽 `0x1444D4384`）：原生在**第二处**
        //   播报触发点（检测链末尾 `0x1402BC118` / `0x1402BC1C8` / `0x1402BC277`）用这枚键决定
        //   要不要发那条 120B DEVS `0x20/0x00` 公告帧。本仓没有上行公告面 ⇒ 复用同一处置出口的
        //   「本地广播」作为等价副作用（已在文档登记为形态差异）。
        //   缺省 0（部署件 0）⇒ 无行为变化。
        if (_config.SendGlobalPostInCheatDetection == 1 && !announce)
        {
            announce = true;
            _log?.Info("[AntiHack][SendGlobalPostInCheatDetection] 命中 ⇒ 并入播报处置（原生 :0x1402BC118 第二触发点）");
        }

        // ★ 2026-11-03（ini `AutoBanCheat` → 槽 `0x1444D4380`）：原生在 `0x1402BC2AC` 另有**第二处**
        //   触发点 —— `cmp [0x1444D4380], 1` 命中即 `call 0x14031C950`（与 AntihackBanCharacter 同一支
        //   封号函数），未命中则只发公告。即「自动封禁」是独立于 BanCharacter 的一枚门。
        //   这里把它并进同一处置出口；缺省 0（部署件也是 0）⇒ 无行为变化。
        if (_config.AutoBanCheat == 1 && !banAccount)
        {
            banAccount = true;
            _log?.Info("[AntiHack][AutoBanCheat] 命中 ⇒ 并入封号处置（原生 :0x1402BC2AC 第二触发点）");
        }

        _log?.Warn($"[AntiHack][Disposition][Account:{account}][Name:{name}][HWID:{hwid}][Reason:{reason}]"
            + $"[Announce:{(announce ? 1 : 0)}][Disconnect:{(disconnect ? 1 : 0)}]"
            + $"[BanAccount:{(banAccount ? 1 : 0)}][BanHwid:{(banHwid ? 1 : 0)}]");

        if (!announce && !disconnect && !banAccount && !banHwid)
        {
            return;
        }

        if (Disposition is not { } disposition)
        {
            // 宿主未接线（自检 / 装载期）⇒ 只留痕，不假装已处置。
            _log?.Warn("[AntiHack][Disposition] 未接线：处置开关已开但没有消费者");
            return;
        }

        disposition(new AntiHackViolation(
            session, account, name, hwid, reason, announce, disconnect, banAccount, banHwid));
    }

    /// <summary>
    /// 处置出口 —— 宿主接线点（<see cref="GameServerHost"/> 构造时赋
    /// <c>OnAntiHackViolation</c>）。<c>null</c> ⇒ 只落日志。
    /// </summary>
    internal Action<AntiHackViolation>? Disposition { get; set; }
}

/// <summary>
/// 一次反外挂违规的处置请求 —— <see cref="AntiHackManager.AnnounceCheater(ClientSession, string)"/>
/// 与宿主之间的契约。四个布尔位直接对应 ini 的四个 <c>Antihack*</c> 键（非 0 即置位）。
/// </summary>
internal readonly record struct AntiHackViolation(
    ClientSession Session,
    string Account,
    string Name,
    string HardwareId,
    string Reason,
    bool Announce,
    bool Disconnect,
    bool BanAccount,
    bool BanHardwareId);

