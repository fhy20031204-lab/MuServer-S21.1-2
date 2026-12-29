namespace MuServer.GameServer;

/// <summary>内存态 Quest 运行模型。仅保存脚本声明与本进程事件，未声称具备持久化、客户端发包或物品兑现。</summary>
internal sealed class QuestLuaState
{
    internal static readonly string[] ApiMembers = [
        "AddItemAndEtcQuestList","AddQuestExpNpcTalk","ChkProgQuest","DeleteInvenItem","GetCharClass","GetCheatChangeDay",
        "GetCurrentQuestIndexID_NpcTalk","GetGensInfluence","GetInvenItemFind","GetNpcIndex","GetQuestSwitch","GetQuestTimeLimitState",
        "GetServerType","GetUserLv","IsFreeServer","IsGlobalQuest","IsMasterLevel","IsQuestComplete","IsUsingExtendedWarehouse",
        "Make_QuestIndexIDToEP","SendQuestComplete","SendQuestConfirmBtn","SendQuestItemAndEventList",
        "SendQuestItemUseList","SendQuestProgress","SendQuestReward","SendQuestSwitchList","SetQuestBuff","SetQuestDropItem",
        "SetQuestEventMapClear","SetQuestEventMapDevilPoint","SetQuestEventMapKillPoint","SetQuestGetItem","SetQuestGetZen",
        "SetQuestItemInfo","SetQuestLevelUp","SetQuestMonsterKill","SetQuestNPCTalk","SetQuestNPCTeleportPosInfo","SetQuestProg",
        "SetQuestProgress","SetQuestPVP_Point","SetQuestRewardContribute","SetQuestRewardExp","SetQuestRewardItem","SetQuestRewardRandom",
        "SetQuestRewardZen","SetQuestSkillLearn","SetQuestSwitch","SetQuestTimeLimit","SetQuestUseItemList","SetTutorial","SubQuestZen"
    ];

    internal sealed record Objective(int Ask, int Episode, int QuestId, int MonsterId, int Required, bool PartyShareRequested);
    internal sealed record ItemObjective(int Ask, int Episode, int QuestId, object?[] Args);
    internal sealed record Reward(int Episode, int QuestId, string Kind, object?[] Args);
    internal sealed record OpaqueDefinition(string Name, object?[] Args);
    private sealed class Player
    {
        public required GameObject Identity;
        public Dictionary<int, int> Switches { get; } = new();
        public Dictionary<int, int> ProgressFlags { get; } = new();
        public Dictionary<(int Ask, int Episode, int Quest), int> Progress { get; } = new();
        public Dictionary<(int Ask, int Episode, int Quest, int Monster), int> Kills { get; } = new();
        public Dictionary<(int Ask, int Episode, int Quest, string ItemSpec), int> Items { get; } = new();
        public HashSet<(int Episode, int Quest)> Claimed { get; } = new();
        public HashSet<(int Episode, int Quest)> Claiming { get; } = new();
    }

    private readonly object _sync = new();
    private readonly Dictionary<(int Ask, int Episode, int Quest), int> _progressDefs = new();
    private readonly List<Objective> _monsterDefs = new();
    private readonly List<ItemObjective> _itemDefs = new();
    private readonly HashSet<string> _itemDefinitionKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Episode, int Quest), List<Reward>> _rewards = new();
    private readonly HashSet<string> _rewardDefinitionKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Player> _players = new();
    private readonly List<OpaqueDefinition> _opaqueDefinitions = new();
    private readonly HashSet<string> _opaqueDefinitionKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _diagnosticKeys = new(StringComparer.Ordinal);
    private readonly List<string> _diagnostics = new();
    private readonly Dictionary<(int Episode, int Quest, int Player), int> _timeLimits = new();
    private readonly Dictionary<int, (GameObject Identity, int NpcClass)> _currentNpcByPlayer = new();
    private readonly List<(int Episode, int Quest)> _npcQuestEntries = new();
    private readonly List<(int Episode, int Quest)> _itemEventQuestEntries = new();

    internal IReadOnlyList<Objective> MonsterObjectives { get { lock (_sync) return _monsterDefs.ToArray(); } }
    internal IReadOnlyList<ItemObjective> ItemObjectives { get { lock (_sync) return _itemDefs.ToArray(); } }
    internal IReadOnlyList<OpaqueDefinition> OpaqueDefinitions { get { lock (_sync) return _opaqueDefinitions.ToArray(); } }
    internal IReadOnlyList<(int Episode, int Quest)> NpcQuestEntries { get { lock (_sync) return _npcQuestEntries.ToArray(); } }
    internal IReadOnlyList<(int Episode, int Quest)> ItemEventQuestEntries { get { lock (_sync) return _itemEventQuestEntries.ToArray(); } }
    internal IReadOnlyList<string> Diagnostics { get { lock (_sync) return _diagnostics.ToArray(); } }
    internal IReadOnlyList<Reward> GetRewards(int ep, int quest) { lock (_sync) return _rewards.TryGetValue((ep, quest), out var rs) ? rs.ToArray() : Array.Empty<Reward>(); }

    internal void SetSwitch(int ep, int questSwitch, int index, GameObject? identity)
    {
        if (identity is null) { Report("SetQuestSwitch", $"no live object at index {index}"); return; }
        lock (_sync)
        {
            var player = GetPlayer(index, identity);
            if (player.Switches.TryGetValue(ep, out int old) && old != questSwitch)
            {
                foreach (var key in player.Progress.Keys.Where(k => k.Episode == ep).ToArray()) player.Progress.Remove(key);
                foreach (var key in player.Kills.Keys.Where(k => k.Episode == ep).ToArray()) player.Kills.Remove(key);
                foreach (var key in player.Items.Keys.Where(k => k.Episode == ep).ToArray()) player.Items.Remove(key);
            }
            player.Switches[ep] = questSwitch;
        }
    }
    internal int? GetSwitch(int ep, int index, GameObject? identity)
    {
        if (identity is null) return null;
        lock (_sync) return GetPlayer(index, identity).Switches.TryGetValue(ep, out int value) ? value : 0;
    }
    internal void DefineProgress(int ask, int ep, int quest)
    { lock (_sync) _progressDefs[(ask, ep, quest)] = quest; }
    internal void SetProgressFlag(int ep, int index, int value, GameObject identity)
    { lock (_sync) GetPlayer(index, identity).ProgressFlags[ep] = value; }
    internal int GetProgressFlag(int ep, int index, GameObject? identity)
    { if (identity is null) return 0; lock (_sync) return GetPlayer(index, identity).ProgressFlags.GetValueOrDefault(ep); }
    internal void AddNpcQuest(int ep, int quest)
    { lock (_sync) { if (!_npcQuestEntries.Contains((ep, quest))) _npcQuestEntries.Add((ep, quest)); } }
    internal void AddItemEventQuest(int ep, int quest)
    { lock (_sync) { if (!_itemEventQuestEntries.Contains((ep, quest))) _itemEventQuestEntries.Add((ep, quest)); } }
    internal void DefineMonsterKill(int ask, int ep, int quest, int monster, int count, object?[]? extraArgs = null)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "kill target must be nonnegative");
        bool party = extraArgs?.Any(x => x is not null && Convert.ToInt32(x) != 0) == true;
        lock (_sync)
        {
            if (!_monsterDefs.Contains(new(ask, ep, quest, monster, count, party))) _monsterDefs.Add(new(ask, ep, quest, monster, count, party));
            if (party) ReportOnce($"party:{ask}:{ep}:{quest}:{monster}", "SetQuestMonsterKill", "PartyPlay/party-share requested; kill credit is deliberately limited to the indexed player until party membership is wired");
        }
    }
    internal void DefineItemCondition(int ask, int ep, int quest, object?[] args)
    {
        lock (_sync)
        {
            if (_itemDefinitionKeys.Add($"{ask}:{ep}:{quest}|{ArgumentKey(args)}")) _itemDefs.Add(new(ask, ep, quest, args));
        }
    }
    internal void DefineReward(int ep, int quest, string kind, object?[] args)
    {
        lock (_sync)
        {
            if (!_rewardDefinitionKeys.Add($"{ep}:{quest}:{kind}|{ArgumentKey(args)}")) return;
            if (!_rewards.TryGetValue((ep, quest), out var list)) _rewards[(ep, quest)] = list = [];
            list.Add(new(ep, quest, kind, args));
        }
    }
    internal void DefineOpaque(string name, object?[] args)
    {
        lock (_sync)
        {
            string key = name + "|" + string.Join("|", args.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture) ?? "nil"));
            if (_opaqueDefinitionKeys.Add(key)) _opaqueDefinitions.Add(new(name, args));
            ReportOnce("opaque:" + name, name, "definition retained in ordered snapshot; evaluation/side effect is not implemented");
        }
    }
    internal void Report(string member, string message) { lock (_sync) _diagnostics.Add($"{member}: {message}"); }
    // 与 Report 同锁：_diagnostics 是普通 List，Lua 侧多条腿（进度/奖励/opaque）可并发进来，
    // 无锁 Add 会丢条目或让内部数组在扩容中被撕裂。
    internal void ReportOnce(string key, string member, string message)
    { lock (_sync) if (_diagnosticKeys.Add(key)) _diagnostics.Add($"{member}: {message}"); }
    internal int GetTimeLimitState(int ep, int quest, int index) { lock (_sync) return _timeLimits.TryGetValue((ep, quest, index), out int v) ? v : 0; }
    internal bool HasProgress(int ask, int ep, int quest) { lock (_sync) return _progressDefs.ContainsKey((ask, ep, quest)); }
    internal bool HasActiveSwitch(int ep, int index, GameObject? identity)
        => GetProgressFlag(ep, index, identity) > 0;

    /// <summary>供 NPC 对话生产入口在调用 Quest Lua 前设置当前对话 NPC 的对象索引。</summary>
    internal void SetCurrentNpc(int playerIndex, GameObject player, int npcClass)
    { lock (_sync) _currentNpcByPlayer[playerIndex] = (player, npcClass); }
    internal void ClearPlayer(int playerIndex, GameObject? expectedIdentity = null)
    {
        lock (_sync)
        {
            if (_players.TryGetValue(playerIndex, out var current)
                && (expectedIdentity is null || ReferenceEquals(expectedIdentity, current.Identity))) _players.Remove(playerIndex);
            if (_currentNpcByPlayer.TryGetValue(playerIndex, out var currentNpc)
                && (expectedIdentity is null || ReferenceEquals(expectedIdentity, currentNpc.Identity)))
                _currentNpcByPlayer.Remove(playerIndex);
        }
    }
    internal int GetCurrentNpcOrThrow(int playerIndex, GameObject? player)
    {
        lock (_sync) return player is not null && _currentNpcByPlayer.TryGetValue(playerIndex, out var current)
            && ReferenceEquals(player, current.Identity) ? current.NpcClass
            : throw new InvalidOperationException($"current talk NPC class is unknown for player {playerIndex}");
    }

    /// <summary>Quest completion projection over registered monster/item conditions. Unconfigured condition families are not presumed complete.</summary>
    internal bool IsEpisodeComplete(int ep, int index, GameObject? identity)
    {
        if (identity is null) return false;
        lock (_sync)
        {
            var p = GetPlayer(index, identity);
            if (!p.Switches.TryGetValue(ep, out int quest)) return false;
            // Any condition family outside this model can be decisive. Fail closed instead of
            // treating a partial monster/item view as completion.
            if (_opaqueDefinitions.Count != 0) return false;
            var monsters = _monsterDefs.Where(x => x.Episode == ep && x.QuestId == quest).ToArray();
            var items = _itemDefs.Where(x => x.Episode == ep && x.QuestId == quest).ToArray();
            if (monsters.Length + items.Length == 0) return false;
            bool killsDone = monsters.All(x => p.Kills.GetValueOrDefault((x.Ask, ep, quest, x.MonsterId)) >= x.Required);
            bool itemsDone = items.All(x => x.Args.Length >= 5 && p.Items.GetValueOrDefault((x.Ask, ep, quest, ItemKey(x))) >= Math.Max(1, ToInt(x.Args[4])));
            return killsDone && itemsDone;
        }
    }

    /// <summary>Production progress event API. The caller supplies the quest token observed from script/protocol.</summary>
    internal void RecordProgress(int index, GameObject? identity, int ask, int ep, int quest, int value = 1)
    {
        if (identity is null) return;
        lock (_sync)
        {
            var p = GetPlayer(index, identity);
            var key = (ask, ep, quest);
            p.Progress[key] = Math.Max(0, p.Progress.GetValueOrDefault(key) + value);
        }
    }
    internal int GetProgress(int index, GameObject? identity, int ask, int ep, int quest)
    { if (identity is null) return 0; lock (_sync) return GetPlayer(index, identity).Progress.GetValueOrDefault((ask, ep, quest)); }

    /// <summary>调用于宿主怪物死亡结算前/后：仅累加目标计数，不派包、不发奖励。</summary>
    internal void RecordMonsterKill(int index, GameObject? identity, int monsterId, int amount = 1)
    {
        if (identity is null || amount <= 0) return;
        lock (_sync)
        {
            var player = GetPlayer(index, identity);
            foreach (var o in _monsterDefs.Where(x => x.MonsterId == monsterId
                && player.Switches.TryGetValue(x.Episode, out int active) && active == x.QuestId))
            {
                var key = (o.Ask, o.Episode, o.QuestId, monsterId);
                player.Kills[key] = Math.Min(o.Required, player.Kills.GetValueOrDefault(key) + amount);
            }
            foreach (var o in _monsterDefs.Where(x => x.MonsterId == monsterId && x.PartyShareRequested
                && player.Switches.TryGetValue(x.Episode, out int active) && active == x.QuestId))
                ReportOnce($"party-event:{index}:{o.Episode}:{o.QuestId}:{monsterId}", "SetQuestMonsterKill", "party kill was not credited to other party members; only this indexed player's event is counted");
        }
    }
    /// <summary>调用于拾取/获得物品后：按已定义的槽位条件记数。类型映射未证实时只保留事件于调用端处理。</summary>
    internal void RecordItemAcquired(int index, GameObject? identity, int itemType, int itemIndex, int level, int skill,
        int count = 1, int option = 0, int excellent = 0)
    {
        if (identity is null || count <= 0) return;
        lock (_sync)
        {
            var p = GetPlayer(index, identity);
            foreach (var d in _itemDefs.Where(x => p.Switches.TryGetValue(x.Episode, out int active) && active == x.QuestId))
            {
                if (d.Args.Length < 5) continue;
                if (ToInt(d.Args[0]) == itemType && ToInt(d.Args[1]) == itemIndex && ToInt(d.Args[2]) == level && ToInt(d.Args[3]) == skill
                    && (d.Args.Length < 6 || ToInt(d.Args[5]) == option)
                    && (d.Args.Length < 7 || (excellent & ToInt(d.Args[6])) == ToInt(d.Args[6])))
                {
                    var key = (d.Ask, d.Episode, d.QuestId, ItemKey(d));
                    p.Items[key] = Math.Min(Math.Max(1, ToInt(d.Args[4])), p.Items.GetValueOrDefault(key) + count);
                }
            }
        }
    }
    /// <summary>Reward claim is committed only when caller's atomic inventory/experience transaction succeeds.</summary>
    internal bool TryCommitReward(int index, GameObject? identity, int ep, int quest, Func<IReadOnlyList<Reward>, bool>? atomicSubmit)
    {
        if (identity is null || atomicSubmit is null) return false;
        Player player;
        Reward[] rewards;
        lock (_sync)
        {
            player = GetPlayer(index, identity);
            if (player.Claimed.Contains((ep, quest)) || !player.Claiming.Add((ep, quest))) return false;
            if (!_rewards.TryGetValue((ep, quest), out var configured) || configured.Count == 0
                || !IsEpisodeComplete(ep, index, identity))
            { player.Claiming.Remove((ep, quest)); return false; }
            rewards = configured.ToArray();
        }
        bool committed;
        try { committed = atomicSubmit(rewards); }
        catch { lock (_sync) player.Claiming.Remove((ep, quest)); throw; }
        lock (_sync)
        {
            player.Claiming.Remove((ep, quest));
            if (committed) player.Claimed.Add((ep, quest));
            return committed;
        }
    }
    private Player GetPlayer(int index, GameObject identity)
    {
        if (!_players.TryGetValue(index, out var p) || !ReferenceEquals(p.Identity, identity))
            _players[index] = p = new Player { Identity = identity };
        return p;
    }
    private static int ToInt(object? x) => x is null ? 0 : Convert.ToInt32(x);
    private static string ItemKey(ItemObjective item)
        => ArgumentKey(item.Args);
    private static string ArgumentKey(IEnumerable<object?> args)
        => string.Join("|", args.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture) ?? "nil"));
}
