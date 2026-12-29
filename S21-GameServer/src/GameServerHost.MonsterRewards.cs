namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private readonly Dictionary<int, int> _settledMonsterGenerations = [];
    private readonly object _monsterSettlementSync = new();
    private long _monsterKillsSettled;
    private long _monsterExperienceGranted;
    private long _monsterGoldDropped;

    /// <summary>★ G-02：已发出的普通掉落取号请求数（07/00，DropType 30）。落地数另由
    /// <c>[ItemSerial]</c> 日志与地面槽计数观察 —— 请求与落地之间隔着 DS 回程，故分开记。</summary>
    private long _monsterItemDropsRequested;

    internal void SettleMonsterDeath(MonsterKilled killed)
    {
        if (_clientListener is null) { return; }
        if (killed.Generation <= 0 || _monsterWorld?.TryGetGeneration(killed.Index, out int currentGeneration) == true
            && currentGeneration != killed.Generation) { return; }
        lock (_monsterSettlementSync)
        {
            if (_settledMonsterGenerations.GetValueOrDefault(killed.Index) >= killed.Generation) { return; }
            _settledMonsterGenerations[killed.Index] = killed.Generation;
        }
        var eligible = new List<(MonsterContribution Credit, ClientSession Session)>();
        foreach (MonsterContribution credit in killed.Contributions)
        {
            if (!_clientListener.TryGetSession(credit.Player.Index, out ClientSession? session) || session is null
                || !ReferenceEquals(session, credit.Player.Identity) || !session.CanActInGame()
                || session.Attributes is not { } attrs || attrs.MapNumber != killed.Map
                || credit.Damage <= 0
                || credit.Player.CharacterIdentity is { } hitCharacter && !ReferenceEquals(attrs, hitCharacter)
                || Environment.TickCount64 - credit.LastHitMs > 30_000
                || MonsterWorld.Distance(attrs.PositionX, attrs.PositionY, killed.X, killed.Y) > 20) { continue; }
            eligible.Add((credit, session));
        }
        // The native death caller supplies the killing player, not the largest
        // damage contributor. Older injected fixtures have no Killer snapshot.
        ClientSession? ownerSession = null;
        if (killed.Killer is { } killer && _clientListener.TryGetSession(killer.Index, out var liveKiller)
            && liveKiller is { IsClosing: false } && ReferenceEquals(liveKiller, killer.Identity)
            && (killer.CharacterIdentity is null || ReferenceEquals(liveKiller.Attributes, killer.CharacterIdentity)))
        { ownerSession = liveKiller; }
        else if (killed.Killer is null) { ownerSession = eligible.FirstOrDefault().Session; }
        int owner = ownerSession?.Id ?? 0;
        BroadcastMonster(killed.Index, killed.Generation, MonsterProtocol.BuildDeath(killed.Index, owner));
        // 2026-10-25 统一视口轮：死亡收尾按原版死亡路径（0x1403C7150 case 64）的两连 ——
        // ① sub_1404B8150 销毁广播（C1 06 14 01 <idx>，直接推给 B 数组玩家）；
        // ② sub_1404A9810 双向关闭（观察者 A 条目标 3，由他们自己的下一拍 flush 成移除帧；
        //   本体三数组清空）。⚠ BroadcastDestroy 必须在 ViewportClose 之前 —— 关闭会清掉收件人名单。
        if (_objectTable?.GetUser(killed.Index) is { } deadMonster)
        {
            _ = ViewportTables.BroadcastDestroy(killed.Index);
            _ = ViewportTables.ViewportClose(deadMonster, index => _objectTable.GetUser(index));
        }
        if (eligible.Count == 0 || ownerSession is null) { return; }
        if (_lua.Dispatch(LuaHook.MonsterDie, owner, killed.Index) != 0) { return; }
        _luaInterp?.QuestState.RecordMonsterKill(owner, _objectTable?.GetUser(owner), killed.Class);
        Interlocked.Increment(ref _monsterKillsSettled);
        MonsterRewardPlan plan = CalculateMonsterRewardPlan(killed, eligible, ownerSession);
        foreach (ExperienceAward award in plan.Awards) { CommitMonsterExperience(killed, award); }
        long moneySeed = plan.MoneySeed;
        if (_objectTable?.GetUser(owner) is not { } ownerEntity) { return; }
        int ownerParty = GetGoInt(ownerEntity, "PartyNumber");
        int[] questRecipients = (uint)ownerParty <= GameObjectPartyTable.MaxPartyNumber
            ? GameObjectPartyTable.GetMembers(ownerParty)
            : [owner];
        foreach (int recipientId in questRecipients)
        {
            if (_clientListener is null || !_clientListener.TryGetSession(recipientId, out ClientSession? recipient)
                || recipient is null || !ReferenceEquals(recipient, _objectTable.GetUser(recipientId)?.Session)) { continue; }
            bool continueParty;
            lock (recipient.ActionSync)
            {
                if (recipient.IsClosing || !recipient.CanActInGame()
                    || recipient.Attributes is not { } recipientAttrs
                    || ((uint)ownerParty <= GameObjectPartyTable.MaxPartyNumber
                        && (recipientAttrs.MapNumber != killed.Map
                            || MonsterWorld.Distance(recipientAttrs.PositionX, recipientAttrs.PositionY, killed.X, killed.Y) >= 10))
                    || _objectTable.GetUser(recipientId) is not { } recipientEntity
                    || GetGoInt(recipientEntity, "PartyNumber") != ownerParty) { continue; }
                if (!IsQuestDataServerReady(recipient))
                {
                    // The 0x0C/00 load is still pending. Do not mutate local progress
                    // that would be overwritten by the authoritative DS snapshot.
                    continueParty = true;
                }
                else
                {
                    var quest = QuestObjectiveHooks.MonsterKill(QuestObjectiveTable.Current, _itemTable,
                        recipient, recipientEntity, killed.Class, killed.Definition.Name);
                    if (quest.Advanced)
                        _ = SubmitQuestKillCountSave(recipient, "monster-kill");
                    if (quest.KillCountFrame is { } frame) { _ = SendToClientAsync(recipient, frame); }
                    if (quest.Notice is { } notice) { _ = SendToClientAsync(recipient, GmCommandProtocol.BuildNoticeFrame(notice.Format())); }
                    continueParty = quest.ContinueParty;
                }
            }
            if (!continueParty) { break; }
        }

        lock (ownerSession.ActionSync)
        {
            if (ownerSession.IsClosing || !ownerSession.CanActInGame()
                || _objectTable?.GetUser(owner) is not { } entity || !ReferenceEquals(entity.Session, ownerSession)
                || ownerSession.Attributes is not { } ownerAttributes || ownerAttributes.MapNumber != killed.Map
                || killed.Killer?.CharacterIdentity is { } ownerCharacter
                    && !ReferenceEquals(ownerAttributes, ownerCharacter)) { return; }
            // sub_1403C1540:749-757: class bag -> quest item -> ordinary item/gold.
            // Native 1403818C0 has its own loop and DropType 15 (not inventory-bag type 14).
            if (TrySettleEventBagByMonsterClass(ownerSession, entity, killed, unchecked((uint)Environment.TickCount64)))
            { return; }
            var questDrop = QuestObjectiveHooks.TryQuestItemDrop(QuestObjectiveTable.Current, _itemTable, ownerSession, entity,
                killed.Class, killed.Definition.Level, killed.Map, killed.X, killed.Y, Random.Shared.Next(10000), unchecked((uint)Environment.TickCount64));
            if (questDrop is not null)
            {
                if (RequestQuestItemDrop(ownerSession, entity, questDrop, unchecked((uint)Environment.TickCount64)))
                { return; } // native quest-drop success short-circuits the ordinary/gold chain
            }
            // ★ G-02：普通随机掉落。原生 sub_1403C1540 里物品支命中即 return，未命中才落到
            //   LABEL_296 的金币支 ⇒ 两者互斥、物品优先。发不出请求（DS 未连 / 已有在途 07）
            //   时继续走金币，与本仓既有的任务掉落降级口径一致（旧账 D9）。
            if (RequestOrdinaryItemDrop(ownerSession, entity, killed, unchecked((uint)Environment.TickCount64)))
            { return; }
            int moneyRate = killed.Definition.Fields.GetValueOrDefault("MoneyRate");
            if (moneySeed <= 0 || !MonsterRewards.MoneyDropRollSucceeds(
                    moneyRate, Random.Shared.Next(Math.Max(1, moneyRate)))) { return; }
            int account = Math.Clamp(GetGoInt(entity, "AccountLevel"), 0, 3);
            int money = MonsterRewards.GoldAmount(moneySeed, _config.MoneyAmountDropRates[account],
                100L + GetGoInt(entity, "MoneyAmountDropRate"), _monsterRewardMapRates.ForMap(killed.Map).Gold);
            if (money <= 1) { return; } // sub_1403C1540 leaves its sentinel 1 undispatched.
            int slot = GroundFor(killed.Map).TryInsertGold(money, (byte)killed.X, (byte)killed.Y,
                unchecked((uint)Environment.TickCount64), _config.MoneyDropTime);
            if (slot >= 0) { Interlocked.Add(ref _monsterGoldDropped, money); }
            _log.Info($"[MonsterReward] monster={killed.Index}/{killed.Generation} owner={owner} moneySeed={moneySeed} gold={money} groundSlot={slot}");
        }
    }
}
