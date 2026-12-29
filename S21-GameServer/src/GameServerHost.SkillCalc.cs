using MoonSharp.Interpreter;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private bool _skillCalcReady;

    /// <summary>支持型公式入口里存在的个数（0..6；<see cref="SkillDamageCalcHost.SupportEntries"/>）。</summary>
    internal int SkillCalcSupportPresent { get; private set; }

    /// <summary>支持型公式里「真调一次不报错、返回全数字」的个数（0..6）—— 可调用性，不等于已应用。</summary>
    internal int SkillCalcSupportCallable { get; private set; }

    /// <summary>
    /// 厂商技能公式脚本（<c>Data/Scripts/LuaCalc/Skill/SkillDamageCalc.lua</c>）是否可用。
    ///
    /// <para>★ 2026-10-30 订正：这段「当前无生产消费者」已过时 —— 0x19 的执行支现在真的调
    /// <c>GetSkillDamageTypeBYClass</c>（本文件 L123）与 <c>SkillDamageProc</c>（<see cref="CombatPipeline"/>）；
    /// 本标志表示「模块装载成功且伤害入口存在」。**支持型公式**（ManaShield/Heal/Greater*/Reflect）本轮起
    /// 在启动期另做一次存在性 + 可调用性探测（见 <see cref="SkillCalcSupportPresent"/>/<see cref="SkillCalcSupportCallable"/>），
    /// 但**应用侧仍未接**（要 effect 引擎）。</para>
    /// </summary>
    internal bool SkillCalcReady => _skillCalcReady;

    /// <summary>
    /// 启动期加载技能公式脚本 —— 与 <c>CharacterCalc</c> 同型：脚本侧无人 <c>murequire</c> 它，
    /// 二进制里只有宿主按名查的全局（<c>SkillDamageProc</c> 等），⇒ 宿主侧加载。
    ///
    /// <para><b>不冒充成功</b>：模块报错或入口全局缺失都只写 WARN，<see cref="SkillCalcReady"/>
    /// 保持 false，让调用方 fail-closed。</para>
    /// </summary>
    private void LoadSkillDamageCalc()
    {
        if (_luaInterp is null)
        {
            return;
        }

        int errorsBefore = _luaInterp.Errors.Count;
        _luaInterp.LoadScriptFile(_luaInterp.Paths.Skill);
        List<string> added = _luaInterp.Errors.Skip(errorsBefore).ToList();
        bool entryPresent = _luaInterp.Underlying.Globals.Get(SkillDamageCalcHost.EntryPoint).Type
            == DataType.Function;

        _skillCalcReady = added.Count == 0 && entryPresent;
        if (_skillCalcReady)
        {
            SkillCalcSupportPresent = SkillDamageCalcHost.CountPresentSupport(_luaInterp);
            SkillCalcSupportCallable = 0;
            foreach (string name in SkillDamageCalcHost.SupportEntries)
            {
                if (SkillDamageCalcHost.TryProbeSupport(_luaInterp, name, out int returns))
                {
                    SkillCalcSupportCallable++;
                }
                else
                {
                    _log.Warn(
                        $"[Lua/SkillDamage] 支持型公式 {name} 存在但**不可调用**" +
                        "（抛异常 / 记错误 / 返回值非全数字）⇒ 该公式不参与运行");
                }
            }

            _log.Info(
                $"[Lua/SkillDamage] {SkillDamageCalcHost.ModuleName} loaded; " +
                $"{SkillDamageCalcHost.EntryPoint} 可调用；支持型公式 存在 {SkillCalcSupportPresent}/" +
                $"{SkillDamageCalcHost.SupportEntries.Length} · 可调用 {SkillCalcSupportCallable}/" +
                $"{SkillDamageCalcHost.SupportEntries.Length}（只探能力，不代应用）");
            return;
        }

        _log.Warn(
            $"[Lua/SkillDamage] {SkillDamageCalcHost.ModuleName} 不可用" +
            $"（entryPresent={entryPresent}, errors={added.Count}）⇒ 技能公式不参与运行：" +
            $"{string.Join(" | ", added.Take(4))}");
    }

    /// <summary>
    /// 0x19 门后执行支 —— 复刻 <c>sub_140483370:L186 → sub_1404653D0 → sub_1404694C0</c> 的默认单目标语义：
    /// 命中判定 → Lua 取伤害型 → 引擎 <c>InitDamage</c> → <c>SkillDamageProc</c> → 角色倍率 →
    /// 落血（怪物走 <see cref="MonsterWorld.TryHit"/> 以便死亡/奖励结算；玩家走 SD→HP + 死亡链）→
    /// <c>C3 09 19</c>（视口）/ <c>C1 24 F3</c>（施法者+目标）/ <c>C1 18 37</c>（目标自己）→ 扣蓝/AG。
    ///
    /// <para><b>未建模边界（诚实登记）</b>：Cursed/Wizard 两型 <c>InitDamage</c>
    /// （<c>sub_1402C8810</c>/<c>sub_1402C7890</c> 中段）未取证 ⇒ <see cref="CombatPipeline.ComputeSkillDamage"/>
    /// 返 0 并计数；AoE 支的 75 槽环扫、技能族 min/max 倍率表（<c>sub_1403B3D80</c>）、
    /// 蓝/AG 回帧 <c>sub_14041FB30</c> 的帧布局均未接。</para>
    /// </summary>
    private void ExecuteSkillAttack(ClientSession session, GameObject caster, GameObject target, int skillIndex)
    {
        try
        {
            ExecuteSkillAttackCore(session, caster, target, skillIndex);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 尾支任何求值异常都不得炸会话线程（与门链同款口径）：记故障 + 静默。
            SkillAttackProtocol.SkillAttackDamageFaults++;
            _log.Warn(
                $"[SkillAttack] session {session.Id}: 0x19 skill={skillIndex} 伤害尾支异常" +
                $"（{exception.GetType().Name}: {exception.Message}" +
                $" @ {string.Join(" <- ", (exception.StackTrace ?? string.Empty).Split('\n').Take(4).Select(l => l.Trim()))}）" +
                "⇒ 放弃本次技能（不落伤害、不发帧）");
        }
    }

    private void ExecuteSkillAttackCore(ClientSession session, GameObject caster, GameObject target, int skillIndex)
    {
        if (_luaInterp is null || !_skillCalcReady)
        {
            SkillAttackProtocol.SkillAttackDamageSkipped++;
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 skill={skillIndex} 公式脚本不可用 ⇒ 不落伤害" +
                "（原版伤害型由 Lua GetSkillDamageTypeBYClass 决定，不猜）");
            return;
        }

        int targetType = GetGoInt(target, "Type");
        int targetState = GetGoInt(target, "State");
        // ★ +560 是 BYTE；且本仓储里 Teleport 可能以字符串形态存在 ⇒ 按原始字节读，
        //   不走 GetGoInt（Convert.ToInt32("") 会抛 FormatException —— 本轮台架实测踩到）。
        int teleport = GameObjectStorage.TryGetU8(target, GameObjectProperties.Teleport, out byte teleportByte)
            ? teleportByte : 0;
        // 原版 sub_1402BD460:L725-760：目标 +128==3 / +130==0 / +540!=2 / +560!=0 ⇒ 拒。
        // ★ 本仓的「在场」状态是 1（登录/选角与刷怪都写 1，死亡写 4），而原生 +540 的在场上态是 2
        //   ⇒ 这里按本仓状态模型接受 1/2；死亡态 4 由下一条与 Live 门排除。属已登记的状态模型差异。
        bool stateAllowed = targetState is 1 or 2;
        if (targetType == GameObject.ObjectTypeNpc
            || !IsAliveForMonsterCombat(target)
            || !stateAllowed
            || teleport != 0)
        {
            SkillAttackProtocol.SkillAttackDamageSkipped++;
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 target={target.Index} 被引擎门拒绝" +
                $"（type={targetType} state={targetState} live/teleport）⇒ 静默（sub_1402BD460:L725-760 同形）");
            return;
        }

        if (!CombatPipeline.HitJudge(caster, skillIndex, GetGoInt(caster, "X"), GetGoInt(caster, "Y"),
                GetGoInt(target, "X"), GetGoInt(target, "Y")))
        {
            SkillAttackProtocol.SkillAttackDamageSkipped++;
            _log.Info($"[SkillAttack] session {session.Id}: 0x19 skill={skillIndex} 未过 HitJudge(sub_1404629E0) ⇒ 静默");
            return;
        }

        DynValue typeValue = _luaInterp.CallGlobal("GetSkillDamageTypeBYClass", caster.Index, skillIndex);
        if (typeValue.Type != DataType.Number)
        {
            SkillAttackProtocol.SkillAttackDamageSkipped++;
            _log.Warn($"[SkillAttack] session {session.Id}: Lua GetSkillDamageTypeBYClass 不可用 ⇒ 静默（不猜伤害型）");
            return;
        }

        int damageType = (int)typeValue.Number;
        int damage = CombatPipeline.ComputeSkillDamage(caster, target, skillIndex, damageType, Random.Shared,
            out int flags);
        if (damage <= 0)
        {
            SkillAttackProtocol.SkillAttackDamageSkipped++;
            _log.Info(
                $"[SkillAttack] session {session.Id}: 0x19 skill={skillIndex} 型={damageType} " +
                "⇒ InitDamage=0（型 0 / 该型未建模 / 未破防）");
            return;
        }

        if (SkillDamageCalcHost.TryCompute(_luaInterp, caster.Index, target.Index, skillIndex, count: 0, combo: 0,
                damage, out double computed) && double.IsFinite(computed))
        {
            damage = (int)Math.Clamp(Math.Truncate(computed), 0, int.MaxValue);
        }
        else
        {
            _log.Warn(
                $"[SkillAttack] session {session.Id}: SkillDamageProc 不可用/返回非法 ⇒ 保留引擎 InitDamage={damage}");
        }

        damage = CombatPipeline.AdjustCharacterDamage?.Invoke(caster, target, damage) ?? damage;
        if (damage <= 0)
        {
            SkillAttackProtocol.SkillAttackDamageSkipped++;
            return;
        }

        long now = Environment.TickCount64;
        int lifeAfter;
        int shieldAfter = 0;
        bool deathChainApplied = false;
        ClientSession? victimSession = null;
        if (targetType == GameObject.ObjectTypeMonster)
        {
            MonsterPlayer? attacker = CaptureMonsterPlayer(session);
            if (attacker is not { Alive: true } || attacker.Map != GetGoInt(target, "Map")
                || !ViewportTables.TryGetMineGeneration(session.Id, target.Index, out int generation)
                || _monsterWorld?.CombatStats(target.Index, generation) is null)
            {
                SkillAttackProtocol.SkillAttackDamageSkipped++;
                _log.Info($"[SkillAttack] session {session.Id}: 0x19 怪物目标 {target.Index} 不在同图/不可见 ⇒ 静默");
                return;
            }

            // 技能已过自身 HitJudge/射程门 ⇒ 不再套普攻近战射程门（checkRange: false）。
            MonsterHit hit = _monsterWorld.TryHit(target.Index, generation, attacker, damage, now, checkRange: false);
            if (!hit.Applied)
            {
                SkillAttackProtocol.SkillAttackDamageSkipped++;
                return;
            }

            lifeAfter = hit.Life;
        }
        else if (targetType == GameObject.ObjectTypeUser)
        {
            if (_clientListener is null || !_clientListener.TryGetSession(target.Index, out victimSession)
                || victimSession is null || ReferenceEquals(victimSession, session))
            {
                SkillAttackProtocol.SkillAttackDamageSkipped++;
                return;
            }

            lock (victimSession.ActionSync)
            {
                ApplyPlayerSkillDamage(target, victimSession, damage, out deathChainApplied);
                // 帧里带的是**剩余** HP/SD（原版 C1 24 F3 的 +20/+24），不是本次伤害量。
                lifeAfter = GetGoIntTolerant(target, "Life");
                shieldAfter = GetGoIntTolerant(target, "Shield");
            }

            if (deathChainApplied)
            {
                // ★ R-A02：OnUserDie 也进 Lua ⇒ 变更尾落地、锁放掉之后再通知脚本。
                RaiseUserDie(victimSession, session.Id);
                // ★ 2026-10-30 第五刀：一手 sub_140414D50 —— PK 死亡惩罚脚本（锁外，同死亡钩子一条规矩）。
                ApplyCharacterDeathPenalty(caster, target, victimSession);
            }
        }
        else
        {
            SkillAttackProtocol.SkillAttackDamageSkipped++;
            return;
        }

        SkillAttackProtocol.SkillAttackDamageApplied++;

        BroadcastSkillFrame(caster.Index,
            SkillSendProtocol.BuildGcSkillAttack(caster.Index, skillIndex, target.Index, 1));
        // 原版 C1 24 F3（sub_1402C4140）：flags@12..13、HP@20..23、SD@24..27，其余字段为 0。
        byte[] damageFrame = SkillSendProtocol.BuildSkillDamageFrame(target.Index, (ushort)flags, lifeAfter, shieldAfter);
        _ = SendToClientAsync(session, damageFrame);
        if (victimSession is not null)
        {
            _ = SendToClientAsync(victimSession, damageFrame);
            // 原版 sub_1402C2B10 把 C1 18 37 只发给受影响对象自己。
            _ = SendToClientAsync(victimSession, SkillSendProtocol.BuildHealthSync(lifeAfter, shieldAfter));
        }

        DeductSkillCost(caster, skillIndex);
    }

    /// <summary>
    /// Native sub_140414D50 builds [killer, victim], then sub_140082420 pushes
    /// a3[1] before a3[0]: Lua receives (victim, killer). The script penalizes
    /// its first object's items/experience/Zen. Native map/event gates and the
    /// +5784 recovery history remain incomplete; see the existing GS ledger.
    /// </summary>
    private void ApplyCharacterDeathPenalty(GameObject killer, GameObject victim, ClientSession victimSession)
    {
        int killerIndex = killer.Index;

        // 原生 sub_140414D50 的第一门：决斗对（双向 +1384 交叉相等）整支跳过 —— 否则决斗致死会被罚。
        if (GetGoInt(killer, "DuelUser") == victim.Index && GetGoInt(victim, "DuelUser") == killerIndex)
        {
            LuaInterpreter.DeathPenaltyDuelSkips++;
            return;
        }

        if (_luaInterp is null)
        {
            LuaInterpreter.DeathPenaltyFailures++;
            return;
        }

        LuaInterpreter.DeathPenaltyCalls++;
        if (!_luaInterp.TryCallCharacterDeathPenalty(victimSession.Id, killerIndex, out double value))
        {
            LuaInterpreter.DeathPenaltyFailures++;
            _log.Warn($"[DeathPenalty] killer={killerIndex} victim={victimSession.Id}: Lua 调用失败 ⇒ fail-closed（不记额度）");
            return;
        }

        if (value <= 0)
        {
            LuaInterpreter.DeathPenaltyZero++;
            return;
        }

        LuaInterpreter.DeathPenaltyNonZero++;
        _log.Info($"[DeathPenalty] killer={killerIndex} victim={victimSession.Id}: 脚本返回 {value}"
            + "（obj+5784 死亡记录环未建模 ⇒ 只记账不外发）");
    }

    /// <summary>
    /// 技能动画帧广播 —— 原版 75 槽视口环；本仓用统一视口的「看到施法者的玩家」。</summary>
    private void BroadcastSkillFrame(int casterIndex, byte[] frame)
    {
        if (_clientListener is null)
        {
            return;
        }

        foreach (int observer in ViewportTables.PlayerObservers(casterIndex).Append(casterIndex).Distinct())
        {
            if (_clientListener.TryGetSession(observer, out ClientSession? recipient)
                && recipient is not null && !recipient.IsClosing)
            {
                _ = SendToClientAsync(recipient, frame);
            }
        }
    }

    /// <summary>SD/HP and death writes are atomic under the caller's ActionSync.
    /// OnUserDie is dispatched after unlocking; OnCheckUserKiller is not a death gate.</summary>
    internal void ApplyPlayerSkillDamage(GameObject victim, ClientSession victimSession, int damage,
        out bool deathChainApplied)
    {
        deathChainApplied = false;
        int shield = Math.Max(0, GetGoInt(victim, "Shield"));
        int absorbed = Math.Min(shield, damage);
        int life = GetGoInt(victim, "Life");
        int hpPart = damage - absorbed;
        bool lethal = life > 0 && life - Math.Min(hpPart, life) <= 0;
        if (absorbed > 0) { victim.TrySet("Shield", shield - absorbed); }
        int applied = Math.Min(hpPart, life);
        victim.TrySet("Life", Math.Max(0, life - applied));
        if (lethal)
        {
            ApplyDeathState(victim, victimSession);
            deathChainApplied = true;
        }
    }

    /// <summary>
    /// 技能释放后的 Mana/AG 扣除 —— 原版 <c>sub_1404653D0:L114-128</c>：
    /// <c>Mana −= (base + MPConsumptionRate) × 记录+264 / 100</c>、<c>AG −= 记录+268 × (base + BPConsumptionRate) / 100</c>。
    /// 与门链同式（<see cref="CombatPipeline.CheckSkillMana"/>/<see cref="CombatPipeline.CheckSkillBp"/>），
    /// 保证「先校验→执行→扣费」的原版顺序。⚠ 蓝/AG 回帧（<c>sub_14041FB30</c>）布局未取证 ⇒ 只落状态不发帧。
    /// </summary>
    private void DeductSkillCost(GameObject caster, int skill)
    {
        int manaCost = CombatPipeline.GetSkillMana(skill);
        if (manaCost > 0)
        {
            float rate = CombatPipeline.ManaRateBaseAssumed + GetGoFloat(caster, "MPConsumptionRate");
            float required = rate * manaCost / CombatPipeline.SkillManaDivisor;
            float mana = GetGoFloat(caster, "Mana");
            caster.TrySet("Mana", Math.Max(0f, mana - required));
        }

        int bpCost = CombatPipeline.GetSkillBp(skill);
        if (bpCost > 0)
        {
            int rate = CombatPipeline.BpRateBaseAssumed + GetGoIntTolerant(caster, "BPConsumptionRate");
            int bp = GetGoIntTolerant(caster, "BP");
            caster.TrySet("BP", Math.Max(0, bp - bpCost * rate / 100));
        }
    }

    /// <summary>
    /// ★ 2026-11-03（高/危报告 <c>CombatPipeline.cs:232</c>）：爆炸引擎（SpinStep / MagicGladiator）
    /// 对**玩家**目标的伤害接管口（<see cref="CombatPipeline.ApplyUserDamage"/>）。
    ///
    /// <para><b>修的是什么</b>：此前爆炸族只对怪物走 <c>TryApplyExplosionMonsterDamage</c>，
    /// 玩家目标直接落 <c>SubtractLife</c> —— 不扣 SD、不写死亡五连、不发 <c>C1 24 F3</c>/<c>C1 18 37</c>
    /// ⇒ 玩家目标 HP 归零却「不死」，且没有回帧（旧季 <c>gObjLifeCheck</c> 的死亡链整条缺席）。</para>
    ///
    /// <para><b>本口做的是「接同一条 0x19 玩家链」</b>：取受害者会话 → 锁内
    /// <see cref="ApplyPlayerSkillDamage"/>（SD 优先扣 → 扣 HP → 致死写死亡五连）→ 锁外
    /// <c>OnUserDie</c> → 与 0x19 同款两张回帧（<c>C1 24 F3</c> 给施法者与被击者、<c>C1 18 37</c> 给被击者）。</para>
    ///
    /// <para><b>返回 false 的情形</b>（交给 <see cref="CombatPipeline"/> 走裸减 HP 兜底）：
    /// 受害者会话查不到（离线/已被回收）、攻击者就是受害者自己（自伤不走 PVP 链）。</para>
    /// </summary>
    private bool TryApplyExplosionPlayerDamage(GameObject attacker, GameObject target, int damage)
    {
        if (_clientListener is null
            || !_clientListener.TryGetSession(target.Index, out ClientSession? victimSession)
            || victimSession is null
            || ReferenceEquals(victimSession, attacker.Session))
        {
            return false;
        }

        ClientSession? attackerSession =
            _clientListener.TryGetSession(attacker.Index, out ClientSession? found) ? found : null;

        // 与0x19同款：锁内原子扣血/死亡态，锁外派发OnUserDie；PK钩子不参与死亡判定。
        bool deathChainApplied;
        int lifeAfter;
        int shieldAfter;
        lock (victimSession.ActionSync)
        {
            ApplyPlayerSkillDamage(target, victimSession, damage, out deathChainApplied);
            lifeAfter = GetGoIntTolerant(target, "Life");
            shieldAfter = GetGoIntTolerant(target, "Shield");
        }

        if (deathChainApplied)
        {
            RaiseUserDie(victimSession, attacker.Index);
            ApplyCharacterDeathPenalty(attacker, target, victimSession);
        }

        // 原版 C1 24 F3（sub_1402C4140）：flags@12..13、HP@20..23、SD@24..27 —— 爆炸族无 flags 源 ⇒ 0。
        byte[] damageFrame = SkillSendProtocol.BuildSkillDamageFrame(target.Index, 0, lifeAfter, shieldAfter);
        _ = SendToClientAsync(victimSession, damageFrame);
        _ = SendToClientAsync(victimSession, SkillSendProtocol.BuildHealthSync(lifeAfter, shieldAfter));
        if (attackerSession is not null && !ReferenceEquals(attackerSession, victimSession))
        {
            _ = SendToClientAsync(attackerSession, damageFrame);
        }

        return true;
    }

    /// <summary>
    /// 属性读 int —— <see cref="GameObjectProperties.Kind.Char"/> 那 18 格（+30 CloseCount / +560 Teleport /
    /// +562 DieRegen …）在 <see cref="GameObject.TryGet"/> 里呈现为**单字符字符串**（复刻
    /// <c>lua_pushlstring(_, 1)</c>），而写侧 <see cref="GameObjectStorage.ToCharByte"/> 存的是**原始字节**：
    /// 字节 1 ⇒ 读回 <c>"\u0001"</c> ⇒ <c>Convert.ToInt32</c> 抛 FormatException。
    /// ★ 2026-11-05 一手订正：上一版把「字符串形态」一律按 0 处理，等于把这 18 格的**所有非零值读成 0**
    ///   —— 表现为 <c>if (obj+560) return;</c>（原生走路瞬移门）与 5 处 <c>CloseCount &gt; 0</c> 门在本仓恒不触发。
    ///   口径与 <c>Viewport.Read</c> / <c>MapMoveEngine.GetNum</c> 两处**早已写对**的同族读数对齐
    ///   （字符串 ⇒ <c>ToCharByte</c> 取首字节；空串 ⇒ 0）。
    /// </summary>
    private static int GetGoIntTolerant(GameObject go, string propertyName)
    {
        if (!go.TryGet(propertyName, out object? value) || value is null)
        {
            return 0;
        }

        if (value is string text)
        {
            return GameObjectStorage.ToCharByte(text);
        }

        try
        {
            return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }

    private static float GetGoFloat(GameObject go, string propertyName)
    {
        if (!go.TryGet(propertyName, out object? value) || value is null)
        {
            return 0f;
        }

        try
        {
            return Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
        {
            return 0f;
        }
    }
}
