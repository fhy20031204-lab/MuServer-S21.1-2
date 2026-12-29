using MoonSharp.Interpreter;
using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private readonly ConcurrentDictionary<ClientSession, long> _normalAttackAt = new();
    private bool _monsterCalcReady;

    /// <summary>★ 零派发钩子接线：被 Lua <c>OnCheckUserTarget</c> 整击作废的「怪→玩家」攻击次数。</summary>
    private long _monsterTargetLuaVetoes;

    /// <summary>★ G-09：三表决议后真的放出去的技能次数。</summary>
    private long _monsterSkillCasts;

    internal long MonsterTargetLuaVetoes => Interlocked.Read(ref _monsterTargetLuaVetoes);
    internal long MonsterSkillCasts => Interlocked.Read(ref _monsterSkillCasts);

    /// <summary>★ G-09：施法决策器（由 Monsters 装载流程挂进 MonsterWorld.SkillCasting）。</summary>
    private MonsterSkillCasting? _monsterSkillCasting;

    internal MonsterSkillCasting? MonsterSkillCasting => _monsterSkillCasting;

    /// <summary>★ G-09：自动机运行器（五张 AI 表接进决策）。</summary>
    private MonsterAiAutomata? _monsterAi;

    internal MonsterAiAutomata? MonsterAi => _monsterAi;

    /// <summary>
    /// ★ R-A02 拆环：<b>本方法进 Lua 门</b>（<c>CallGlobal</c> 走 <c>LuaExecutionGate</c>），
    /// 因此调用方<b>绝不</b>得已持任何会话的 <c>ActionSync</c> —— 锁序
    /// <c>Lua 执行门 → ActionSync</c> 单向，脚本侧 <c>CGItemDropRecv</c> 会反取 <c>ActionSync</c>。
    /// </summary>
    private void PreparePveStats(GameObject entity)
    {
        if (!_monsterCalcReady || _luaInterp is null) { return; }
        DynValue damage = _luaInterp.CallGlobal("CharacterCalcBasicDamage", entity.Index, 0);
        DynValue[] values = damage.Type == DataType.Tuple ? damage.Tuple : [damage];
        if (values.Length >= 2 && values[0].Type == DataType.Number && values[1].Type == DataType.Number)
        {
            entity.TrySet("PhysiDamageMin", values[0].Number); entity.TrySet("PhysiDamageMax", values[1].Number);
        }
        foreach (var (function, property) in new[] {
            ("CharacterCalcBasicAttackRate", "AttackSuccessRate"),
            ("CharacterCalcBasicDefenseSuccessRate", "DefenseSuccessRate"), ("CharacterCalcBasicDefense", "Defense") })
        {
            DynValue result = _luaInterp.CallGlobal(function, entity.Index);
            DynValue first = result.Type == DataType.Tuple ? result.Tuple[0] : result;
            if (first.Type == DataType.Number) { entity.TrySet(property, first.Number); }
        }
    }

    /// <summary>
    /// ★ R-A02 拆环：<b>纯快照</b>变体 —— 全程不调 Lua，可在 <c>ActionSync</c> 内使用。
    /// PVE 统计需由调用方在锁外用 <see cref="PreparePveStats"/> 先刷好。
    /// </summary>
    private MonsterPlayer? CaptureMonsterPlayerSnapshot(ClientSession session)
    {
        if (session.IsClosing || !session.CanActInGame() || _objectTable?.GetUser(session.Id) is not { } entity)
        { return null; }
        int map = GetGoInt(entity, "Map"), x = GetGoInt(entity, "X"), y = GetGoInt(entity, "Y");
        return new(session.Id, session, map, x, y, GetGoInt(entity, "Class"),
            IsAliveForMonsterCombat(entity), PveStats.Capture(entity), MapCollisionTables.IsSafeZone(map, x, y),
            session.Attributes);
    }

    /// <summary>
    /// ★ R-A02 拆环：Lua 统计重算（锁外）→ 会话动作锁内取快照。
    /// <para><b>调用方不得</b>已持 <paramref name="session"/> 的 <c>ActionSync</c>：本方法会经
    /// <see cref="PreparePveStats"/> 进 Lua 门，而脚本侧 <c>CGItemDropRecv</c> 反取 <c>ActionSync</c>
    /// ⇒ 持锁进 Lua 即成 ABBA。需要「先判后写」的调用方改用 <see cref="CaptureMonsterPlayerSnapshot"/>，
    /// 把 Lua 段单独挪到两把锁之间。</para>
    /// </summary>
    private MonsterPlayer? CaptureMonsterPlayer(ClientSession session)
    {
        if (session.IsClosing || !session.CanActInGame() || _objectTable?.GetUser(session.Id) is not { } entity)
        { return null; }
        PreparePveStats(entity);
        lock (session.ActionSync) { return CaptureMonsterPlayerSnapshot(session); }
    }

    internal static bool IsAliveForMonsterCombat(GameObject entity)
        => entity.TryGet("Life", out object? life) && Convert.ToSingle(life) > 0f;

    // Attack eligibility is a separate terrain gate from the entity's alive state.
    // It uses the independently modeled safe-zone bit and movement boundary; absent
    // terrain follows IsWalkable's pass-through behavior, unlike the spawn gate.
    private static bool CanAttackFromTile(int map, int x, int y)
        => MapCollisionTables.CanFightAt(map, x, y);

    private IReadOnlyList<MonsterPlayer> CaptureMonsterPlayers()
    {
        if (_clientListener is null) { return []; }
        var result = new List<MonsterPlayer>();
        foreach (int index in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(index, out ClientSession? session) || session is null) { continue; }
            // ★ R-A02：外层不再持锁 —— CaptureMonsterPlayer 自己会「锁外 Lua → 锁内快照」，
            //   在这里先锁一次只会让它持着锁再进门（ABBA 的那一半）。
            if (CaptureMonsterPlayer(session) is { } player) { result.Add(player); }
        }
        return result;
    }

    // 2026-10-25 统一视口轮：旧 MonsterVisibility（按距离排序 Take(50) 的独立侧表）整体退役。
    // 出现/移除改由 ViewportTables 的 A 数组状态机驱动（宿主 TickViewports 一拍），
    // 收件人与可见性判据与玩家/物品共用同一份成员关系 —— 见本批施工记录。

    /// <summary>
    /// 怪物事件广播（移动/攻击/伤害/死亡）—— 收件人 = 怪物 B 数组（看到它的玩家），
    /// 且每个收件人 A 条目里登记的<b>代别</b>须与事件代别一致（观察者看的是另一代时不发）。
    /// 对应原版 <c>sub_1404B8150</c> 一族的「按数组 B 推送」路径。
    /// </summary>
    private void BroadcastMonster(int index, int generation, byte[] frame, int? also = null)
    {
        if (_clientListener is null) { return; }
        var recipients = new List<int>();
        foreach (int observer in ViewportTables.PlayerObservers(index))
        {
            // 代别门：观察者 A 条目记录的是它客户端实际看到的那一代。
            if (ViewportTables.TryGetMineGeneration(observer, index, out int seen)
                && seen == generation) { recipients.Add(observer); }
        }
        if (also is int owner) { recipients.Add(owner); }
        foreach (int id in recipients)
        {
            if (_clientListener.TryGetSession(id, out ClientSession? session) && session is not null && !session.IsClosing)
            { _ = SendToClientAsync(session, frame); }
        }
    }

    private void HandleNormalMonsterAttack(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 7 || _monsterWorld is null) { return; }
        // ★ R-A02 拆环：CharacterCalc* 一族经 Lua 门，而脚本侧 CGItemDropRecv 反过来取 ActionSync
        //   ⇒「持本锁进 Lua」即成 ABBA。Lua 统计段挪到锁外，锁只罩「读-判-写」尾段。
        if (_objectTable?.GetUser(session.Id) is { } attackerEntity) { PreparePveStats(attackerEntity); }
        lock (session.ActionSync)
        {
            MonsterPlayer? player = CaptureMonsterPlayerSnapshot(session);
            if (player is not { Alive: true }) { return; }
            if (!CanAttackFromTile(player.Map, player.X, player.Y)) { return; }
            int target = BinaryPrimitives.ReadUInt16BigEndian(frame[3..]);
            // 普攻可见性校验走统一 A 数组成员关系（与广播收件人同一份权威）；
            // 迟到旧代攻击由 CombatStats 的代别门拒绝。
            if (!ViewportTables.TryGetMineGeneration(session.Id, target, out int generation)) { return; }
            PveStats? targetStats = _monsterWorld.CombatStats(target, generation);
            GameObject? victim = _objectTable?.GetUser(target);
            if (targetStats?.Type != GameObject.ObjectTypeMonster || victim is null
                || GetGoInt(victim, "Map") != player.Map || !CanAttackFromTile(player.Map,
                    GetGoInt(victim, "X"), GetGoInt(victim, "Y"))) { return; }
            // Native sub_1402CACE0 uses these class constants, not weapon AttackRange.
            int range = player.Class == 2 ? 6 : player.Class == 10 ? 8 : 3;
            if (MonsterWorld.Distance(player.X, player.Y, GetGoInt(victim, "X"), GetGoInt(victim, "Y")) > range) { return; }
            long now = Environment.TickCount64;
            if (_normalAttackAt.TryGetValue(session, out long last) && now - last < _config.NormalAttackIntervalMs) { return; }
            _normalAttackAt[session] = now;
            _objectTable?.GetUser(session.Id)?.TrySet("Dir", frame[6]);
            byte[] action = MonsterProtocol.BuildAction(session.Id, target, frame[6], frame[5]);
            BroadcastMonster(target, generation, action, session.Id);
            int damage = PvePhysicalDamage.Roll(player.Stats, targetStats, Random.Shared);
            damage = ScaleNormalMonsterDamage(player, targetStats, damage);
            MonsterHit hit = _monsterWorld.TryHit(target, generation, player, damage, now);
            if (damage == 0 || hit.Applied)
            {
                BroadcastMonster(target, generation,
                    MonsterProtocol.BuildBasicDamage(target, hit.Damage, hit.Applied ? hit.Life : GetGoInt(victim, "Life"),
                        elementalPattern: GetGoInt(victim, "ElementalPattern")), session.Id);
            }
        }
    }

    /// <summary>
    /// A-N2：爆炸/脚本族对**怪物**的伤害落地 —— 走 <see cref="MonsterWorld.TryHit"/> 记贡献并触发
    /// 死亡/奖励结算，再按普攻同款发伤害帧；对非怪物 / 施法者无会话 / 不在视口 ⇒ 返回 false 交回
    /// <see cref="CombatPipeline.ApplyDamage"/> 原逻辑（玩家目标与旧行为不变）。
    /// </summary>
    private bool TryApplyExplosionMonsterDamage(GameObject attacker, GameObject target, int damage)
    {
        if (_monsterWorld is null || damage <= 0 || attacker.Session is not { } attackerSession)
        {
            return false;
        }

        if (GetGoInt(target, "Type") != GameObject.ObjectTypeMonster)
        {
            return false;
        }

        int map = GetGoInt(target, "Map");
        if (!ViewportTables.TryGetMineGeneration(attacker.Index, target.Index, out int generation)
            || _monsterWorld.CombatStats(target.Index, generation) is null)
        {
            return false;
        }

        MonsterPlayer? player = CaptureMonsterPlayer(attackerSession);
        if (player is not { Alive: true } || player.Map != map)
        {
            return false;
        }

        MonsterHit hit = _monsterWorld.TryHit(target.Index, generation, player, damage, Environment.TickCount64,
            checkRange: false);
        if (!hit.Applied)
        {
            // 已接管（目标已死/门拒）：不再本地直减，避免对尸体二次扣血。
            return true;
        }

        BroadcastMonster(target.Index, generation,
            MonsterProtocol.BuildBasicDamage(target.Index, hit.Damage, hit.Life, GetGoInt(target, "Shield"),
                GetGoInt(target, "ElementalPattern")),
            attackerSession.Id);
        return true;
    }

    private void DispatchMonsterEvents()
    {
        if (_monsterWorld is null) { return; }
        foreach (MonsterEvent message in _monsterWorld.DrainEvents())
        {
            switch (message)
            {
                case MonsterMoved moved:
                    BroadcastMonster(moved.Index, moved.Generation,
                        MovementProtocol.BuildPositionBroadcast(moved.Index, moved.X, moved.Y));
                    break;
                case MonsterAttack attack:
                    ApplyMonsterAttack(attack);
                    break;
                case MonsterSkillCast cast:
                    // ★ G-09：三表（MonsterSkill/Unit/Element）已经把「放不放、放哪支、打谁、冷却多久」
                    //   决策出来了。但**怪物施法的伤害公式与客户端帧族在 S21 伪码里尚未取证**
                    //   （MonsterProtocol 只有普攻的 BuildAction/BuildBasicDamage）⇒ 落血沿用**已证的**
                    //   怪→玩家那一条，并单列计数，不自造一条魔法攻击帧冒充「已复刻」。
                    Interlocked.Increment(ref _monsterSkillCasts);
                    _log.Info($"[MonsterSkill] 怪 {cast.Index} 放技能：unit={cast.UnitIndex}"
                        + $" element={cast.ElementIndex} type={cast.SkillType} → 目标 {cast.Target.Index}"
                        + "（伤害/帧沿用怪→玩家已证路，魔法帧族仍未取证）");
                    ApplyMonsterAttack(new MonsterAttack(cast.Index, cast.Generation, cast.Target, cast.Stats));
                    break;
                case MonsterKilled killed:
                    SettleMonsterDeath(killed);
                    break;
            }
        }
    }

    /// <summary>
    /// 怪→玩家落伤。<b>★ R-A02 锁序拆环后的三段式</b>（模板见
    /// <see cref="GameServerHost.Warehouse"/> 的「锁内校验 → 锁外 Lua → 锁内变更尾」）：
    /// ① 锁外——Lua 统计重算 + OnCheckUserTarget + 掷伤；
    /// ② 锁内——复核后落 Life/五连写（<b>全程不进 Lua</b>）；③ 锁外——<c>OnUserDie</c> 通知。
    /// <para>旧写法把 ①②③ 全罩在 <c>session.ActionSync</c> 里，而脚本侧
    /// <c>CGItemDropRecv</c>（<c>LuaCalcHostApi</c> → <c>HandleItemDrop</c>）是
    /// 「持 Lua 门 → 取 ActionSync」⇒ 与本路的「持 ActionSync → 进门」构成 ABBA 环。</para>
    /// </summary>
    private void ApplyMonsterAttack(MonsterAttack attack)
    {
        if (_clientListener is null || !_clientListener.TryGetSession(attack.Target.Index, out ClientSession? session)
            || session is null || !ReferenceEquals(session, attack.Target.Identity)) { return; }

        // ---- 段①：会话动作锁之外（允许进 Lua 门）----
        if (_objectTable?.GetUser(session.Id) is not { } victim) { return; }
        PreparePveStats(victim);
        MonsterPlayer? target = CaptureMonsterPlayerSnapshot(session);
        MonsterView? source = _monsterWorld?.CaptureViews().FirstOrDefault(v => v.Index == attack.Index && v.Generation == attack.Generation);
        if (target is not { Alive: true } || source is not { Live: true } || source.Map != target.Map
            || !CanAttackFromTile(target.Map, target.X, target.Y)
            || !CanAttackFromTile(source.Map, source.X, source.Y)
            || _monsterWorld?.CombatStats(attack.Index, attack.Generation) is null) { return; }
        GameObject? monster = _objectTable?.GetUser(attack.Index);
        if (monster is null || MonsterWorld.Distance(source.X, source.Y, target.X, target.Y) > GetGoInt(monster, "AttackRange")) { return; }
        // 怪物侧目标可见性门：统一成员关系里「看到我的玩家」才可被选中
        // （对应怪物 B 数组条目；原版怪物 AI 用 +3592 二十槽观察表，未建模，见统一视口施工记录）。
        if (!ViewportTables.IsSeenByPlayer(attack.Index, session.Id)) { return; }
        // ★ 零派发钩子接线（`OnCheckUserTarget`）：引擎 `sub_1402BD460:826` 在**落伤害之前**判
        //   `*((_WORD*)attacker + 64) == 2`（攻击者是怪）⇒ 才派发 `BridgeFunction_OnCheckUserTarget`，
        //   非 0 ⇒ 整个伤害函数 `return 0`（不是「扣 0 点」，是**根本没打**：无伤害帧、无落血、无死亡链）。
        //   ⚠ 实参次序按 `Lua桥接层规格` 的 `(index, targetIndex)` = (怪, 玩家) 传；包装器
        //   `sub_14005CD90` 内部把向量写成 `v7[0]=a3 · v7[1]=a2`（与 `sub_14005CE80` 同形），
        //   静态读看不出 Lua 侧谁先 ⇒ 次序属 EVIDENCE GAP，待 L6 采集或真脚本回抓再钉。
        if (DispatchLuaHook(LuaHook.CheckUserTarget, attack.Index, session.Id) != 0)
        {
            Interlocked.Increment(ref _monsterTargetLuaVetoes);
            _log.Info($"[MonsterAttack] monster {attack.Index} → user {session.Id}: "
                + "被 Lua OnCheckUserTarget 否决 ⇒ 整击作废（原版 return 0 同形，不发任何帧）");
            return;
        }
        int damage = PvePhysicalDamage.Roll(attack.Stats, target.Stats, Random.Shared);
        // OnCheckUserKiller belongs to PvP hostility/PK accounting (sub_1404AC880),
        // not death admission. Determine lethality from current HP under ActionSync.

        // ---- 段②：变更尾（锁内，纯写）----
        bool dieChainApplied;
        int applied, lifeAfter, shieldAfter, elemental;
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame()
                || _objectTable?.GetUser(session.Id) is not { } freshVictim
                || !IsAliveForMonsterCombat(freshVictim))
            { return; }
            int life = GetGoInt(freshVictim, "Life");
            applied = Math.Min(damage, life);
            bool lethalNow = life > 0 && life - applied <= 0;
            freshVictim.TrySet("Life", Math.Max(0, life - applied));
            dieChainApplied = lethalNow;
            if (dieChainApplied) { ApplyDeathState(freshVictim, session); }
            shieldAfter = GetGoInt(freshVictim, "Shield");
            elemental = GetGoInt(freshVictim, "ElementalPattern");
            lifeAfter = Math.Max(0, life - applied);
        }

        // ---- 段③：帧与死亡通知（锁外）----
        BroadcastMonster(attack.Index, attack.Generation, MonsterProtocol.BuildAction(attack.Index, session.Id,
            (byte)GetGoInt(monster, "Dir"), 0x78), session.Id);
        BroadcastMonster(attack.Index, attack.Generation,
            MonsterProtocol.BuildBasicDamage(session.Id, applied, lifeAfter, shieldAfter, elemental), session.Id);
        if (dieChainApplied)
        {
            RaiseUserDie(session, attack.Index);
            BroadcastMonster(attack.Index, attack.Generation, MonsterProtocol.BuildDeath(session.Id, attack.Index), session.Id);
        }
    }

    /// <summary>Native death state writes, called under ActionSync without entering Lua.</summary>
    internal void ApplyDeathState(GameObject victim, ClientSession session)
    {
        GameObjectStorage.TrySetU8(victim, GameObjectProperties.Live, 0);
        victim.TrySet("State", 4u);
        victim.TrySet("RegenTime", (uint)Environment.TickCount);
        victim.TrySet("DieRegen", (byte)1);
        victim.TrySet("PathCount", 0);
        // ⚠ +560 是 Kind.Char 格 ⇒ TryGet 返回**单字符字符串**，旧写法 `teleportValue is byte` 恒 false
        //   （这条腿此前从不执行）。改走同族口径的数值读数，空串 ⇒ 0。
        if (GetGoInt(victim, "Teleport") == 1)
        {
            victim.TrySet("Teleport", (byte)0);
        }

        session.DieRegen = 1;
    }

    /// <summary>★ R-A02：<c>BridgeFunction_OnUserDie</c> —— <b>进 Lua，必须在会话动作锁之外调用</b>。</summary>
    internal void RaiseUserDie(ClientSession session, int killerIndex)
        => _lua.Dispatch(LuaHook.UserDie, session.Id, killerIndex);

    /// <summary>
    /// Apply death state under the action lock, then notify OnUserDie outside it.
    /// OnCheckUserKiller controls native PvP accounting; it cannot veto these writes.
    /// </summary>
    internal bool KillPlayer(GameObject victim, ClientSession session, int killerIndex)
    {
        lock (session.ActionSync) { ApplyDeathState(victim, session); }
        RaiseUserDie(session, killerIndex);
        return true;
    }
}
