using MoonSharp.Interpreter;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private MonsterRewardMapRates _monsterRewardMapRates = new();

    private sealed record RewardRecipient(ClientSession Session, CharacterAttributes Attributes,
        GameObject Entity, int PartyNumber, GameObjectPartyTable.RewardSnapshot? Party,
        int Level, int EffectiveLevel, int Class, int AccountRate, long ExperiencePercent,
        int PartyBonus, int MapPercent, bool BlockExperience, int ExpRatePercent);
    private sealed record ExperienceAward(RewardRecipient Recipient, int Amount);
    private sealed record MonsterRewardPlan(IReadOnlyList<ExperienceAward> Awards, long MoneySeed);

    private RewardRecipient? CaptureRewardRecipient(ClientSession session, MonsterKilled killed,
        GameObjectPartyTable.RewardSnapshot? party, int maximumDistance, CharacterAttributes? expectedCharacter = null)
    {
        lock (session.ActionSync)
        {
            if (_clientListener is null || session.IsClosing || !session.CanActInGame()
                || !_clientListener.TryGetSession(session.Id, out var current) || !ReferenceEquals(session, current)
                || session.Attributes is not { Level: >= 1 } attrs
                || expectedCharacter is not null && !ReferenceEquals(attrs, expectedCharacter)
                || _objectTable?.GetUser(session.Id) is not { } entity || !ReferenceEquals(entity.Session, session)
                || attrs.MapNumber != killed.Map
                || MonsterWorld.Distance(attrs.PositionX, attrs.PositionY, killed.X, killed.Y) > maximumDistance)
            { return null; }
            int partyNumber = GetGoInt(entity, "PartyNumber");
            if (party is not null && (party.Number != partyNumber || !party.Members.Contains(session.Id)
                || !GameObjectPartyTable.IsCurrentRewardSnapshot(party))) { return null; }
            int account = Math.Clamp(GetGoInt(entity, "AccountLevel"), 0, 3);
            int effectiveLevel = attrs.Level;
            bool master = _config.RewardMasterLevelsEnabled && attrs.Level >= 400 && attrs.ChangeUp >= 2;
            if (master)
            { effectiveLevel += Math.Max(0, attrs.MasterLevel); }
            int Read(int offset) => GameObjectStorage.TryGetI32(entity, offset, out int value) ? value : 0;
            // ★ 经验倍率（CExperienceTable）：原生按大师旗选口径 —— 大师带读 sub_14035D130
            //   （obj+1924 MasterLevel），普通带读 sub_14035D070（obj+184 Level）；两口径共用
            //   Reset(+2320)/MasterReset(+2324) 两对界。表空 ⇒ 100（恒等）。
            int expRatePercent = master
                ? ExperienceRateTable.ForMasterLevel(attrs.MasterLevel, Read(GameObjectProperties.Reset),
                    Read(GameObjectProperties.MasterReset))
                : ExperienceRateTable.ForLevel(attrs.Level, Read(GameObjectProperties.Reset),
                    Read(GameObjectProperties.MasterReset));
            return new(session, attrs, entity, partyNumber, party, attrs.Level, effectiveLevel, (int)attrs.Class,
                (master ? _config.AddMasterExperienceRates : _config.AddExperienceRates)[account],
                master ? 100L + GetGoInt(entity, "MasterExperienceRate") + Read(2568)
                    : (long)_config.PveBaseExperiencePercent + GetGoInt(entity, "ExperienceRate") + Read(2564),
                Read(2576), _monsterRewardMapRates.ForMap(killed.Map).Experience
                    + (killed.Map == 63 ? Read(2572) : 0),
                entity.CheckEffect(31) || entity.CheckEffect(42), expRatePercent);
        }
    }

    private MonsterRewardPlan CalculateMonsterRewardPlan(MonsterKilled killed,
        IReadOnlyList<(MonsterContribution Credit, ClientSession Session)> contributors, ClientSession owner)
    {
        var awards = new List<ExperienceAward>();
        long seed = 0;
        int expLevel = killed.Definition.Fields.GetValueOrDefault("m_MonsterExpLevel");
        GameObjectPartyTable.RewardSnapshot? ownerParty = GameObjectPartyTable.CaptureRewardSnapshot(owner.PartyNumber);

        // sub_1404E5AB0 tests another member's distance to the killing player,
        // while the actual distribution subsequently tests distance to the monster.
        bool nearbyParty = ownerParty is not null && ownerParty.Members.Any(id => id != owner.Id
            && _clientListener!.TryGetSession(id, out var member) && member is { IsClosing: false }
            && member.Attributes is { } ma && owner.Attributes is { } oa
            && ma.MapNumber == oa.MapNumber
            && MonsterWorld.Distance(ma.PositionX, ma.PositionY, oa.PositionX, oa.PositionY) < 10);
        if (expLevel == 0 && nearbyParty)
        {
            var members = new List<RewardRecipient>();
            foreach (int id in ownerParty!.Members)
            {
                if (_clientListener!.TryGetSession(id, out var session) && session is not null
                    && CaptureRewardRecipient(session, killed, ownerParty, 9) is { } recipient)
                { members.Add(recipient); }
            }
            if (members.Count == 0) { return new(awards, 0); }
            int ownerLevel = CaptureRewardRecipient(owner, killed, ownerParty, 20)?.EffectiveLevel ?? 0;
            var pool = PartyExperience.TraditionalPool(killed.Definition.Level, ownerLevel,
                members.Select(m => m.EffectiveLevel).ToArray());
            bool special = PartyExperience.HasSpecialCombination(members.Select(m => m.Class), renewal: false);
            int partyRate = (special ? _config.SpecialPartyExperienceRates : _config.PartyExperienceRates)[members.Count - 1];
            foreach (RewardRecipient member in members)
            {
                int raw = PartyExperience.TraditionalShare(pool.Pool, pool.LevelSum, member.EffectiveLevel,
                    members.Count, partyRate, member.AccountRate,
                    member.ExperiencePercent + (long)member.PartyBonus * (members.Count - 1));
                raw = MonsterRewards.ScaleExperience(raw, 1, member.MapPercent);
                raw = MonsterRewards.ScaleExperience(raw, 1, member.ExpRatePercent);
                int gain = ApplyMonsterExperiencePenalty(killed, member, raw);
                // Native division occurs per member, not once after the sum.
                seed += gain / members.Count;
                awards.Add(new(member, member.BlockExperience ? 0 : gain));
            }
            return new(awards, seed);
        }

        if (expLevel > 0)
        {
            // Renewal groups each party once. A non-party contributor remains an
            // independent damage share, and no master share enters base XP.
            var parties = new SortedDictionary<int, GameObjectPartyTable.RewardSnapshot>();
            foreach (var (credit, session) in contributors)
            {
                var party = GameObjectPartyTable.CaptureRewardSnapshot(session.PartyNumber);
                if (party is null)
                {
                    if (CaptureRewardRecipient(session, killed, null, 20, credit.Player.CharacterIdentity) is not { } solo) { continue; }
                    int raw = MonsterRewards.ScaleExperience(MonsterRewards.BaseExperience(solo.EffectiveLevel,
                        expLevel, credit.Damage, killed.Definition.MaxLife), solo.AccountRate, solo.ExperiencePercent);
                    raw = MonsterRewards.ScaleExperience(raw, 1, solo.MapPercent);
                    raw = MonsterRewards.ScaleExperience(raw, 1, solo.ExpRatePercent);
                    raw = ApplyMonsterExperiencePenalty(killed, solo, raw);
                    seed += raw;
                    awards.Add(new(solo, solo.BlockExperience ? 0 : raw));
                    continue;
                }
                parties[party.Number] = party;
            }
            foreach (var party in parties.Values)
            {
                var members = new List<RewardRecipient>();
                foreach (int id in party.Members)
                {
                    if (_clientListener!.TryGetSession(id, out var member) && member is not null
                        && CaptureRewardRecipient(member, killed, party, 9) is { } recipient) { members.Add(recipient); }
                }
                if (members.Count == 0) { continue; }
                long damage = contributors.Where(c => party.Members.Contains(c.Session.Id))
                    .Sum(c => Math.Min(c.Credit.Damage, (long)killed.Definition.MaxLife));
                bool special = PartyExperience.HasSpecialCombination(members.Select(m => m.Class), renewal: true);
                int rate = _config.PartyExperienceRenewal ? 100
                    : (special ? _config.SpecialPartyExperienceRates : _config.PartyExperienceRates)[members.Count - 1];
                float multiplier = !_config.PartyExperienceRenewal ? 1
                    : (special ? _config.SpecialPartyRenewalExperienceMultipliers
                        : _config.PartyRenewalExperienceMultipliers)[members.Count - 1];
                int highest = members.Max(m => m.EffectiveLevel);
                long levelSum = members.Sum(m => (long)m.EffectiveLevel);
                // sub_1403FBED0 processes non-party contributions first, followed
                // by parties in numeric tree order. Each 3FB380 call resets +216,
                // and only the killing player's member slot can write it.
                seed = 0;
                foreach (RewardRecipient member in members)
                {
                    int basis = MonsterRewards.RenewalPartyExperience(highest, expLevel, damage, killed.Definition.MaxLife,
                        multiplier, _config.PartyCalcExpByTopLevel ? highest : member.EffectiveLevel, levelSum);
                    int raw = MonsterRewards.ScaleExperience(basis, member.AccountRate, rate);
                    raw = MonsterRewards.ScaleExperience(raw, 1,
                        member.ExperiencePercent + (long)member.PartyBonus * (members.Count - 1));
                    raw = MonsterRewards.ScaleExperience(raw, 1, member.MapPercent);
                    // CExperienceTable 的 /100×率/100 是 FB380 的最后一段 ⇒ 必须在 +216 种子留存之前。
                    raw = MonsterRewards.ScaleExperience(raw, 1, member.ExpRatePercent);
                    // sub_1403FB380 saves the designated contributor's pre-award
                    // value; it does not average all members or run the Lua penalty.
                    if (ReferenceEquals(member.Session, owner)) { seed = raw; }
                    awards.Add(new(member, member.BlockExperience ? 0 : raw));
                }
            }
            return new(awards, seed);
        }

        foreach (var (credit, session) in contributors)
        {
            if (CaptureRewardRecipient(session, killed, null, 20, credit.Player.CharacterIdentity) is not { } member) { continue; }
            int raw = PartyExperience.LegacyShare(killed.Definition.Level, member.EffectiveLevel,
                credit.Damage, killed.Definition.MaxLife, member.AccountRate, member.ExperiencePercent);
            raw = MonsterRewards.ScaleExperience(raw, 1, member.MapPercent);
            raw = MonsterRewards.ScaleExperience(raw, 1, member.ExpRatePercent);
            seed += raw; // sub_1403F95B0 writes before the level controller.
            awards.Add(new(member, member.BlockExperience ? 0 : raw));
        }
        return new(awards, seed);
    }

    private int ApplyMonsterExperiencePenalty(MonsterKilled killed, RewardRecipient recipient, int raw)
    {
        // Never enter Lua while holding ActionSync (Lua -> ActionSync is the lock order).
        double penalty = 1;
        if (_luaInterp is not null && _monsterCalcReady)
        {
            DynValue result = _luaInterp.CallGlobal("CharacterExpPenalty", killed.Index, recipient.Session.Id);
            if (result.Type == DataType.Number && double.IsFinite(result.Number)) { penalty = Math.Max(0, result.Number); }
        }
        // Native cvtdq2ps/mulss/cvttss2si uses single precision here.
        return (int)Math.Clamp((double)(float)((float)raw * (float)penalty), 0, int.MaxValue);
    }

    private void CommitMonsterExperience(MonsterKilled killed, ExperienceAward award)
    {
        RewardRecipient target = award.Recipient;
        ClientSession session = target.Session;
        lock (session.ActionSync)
        lock (_partyLifecycleSync)
        {
            if (session.IsClosing || !session.CanActInGame() || !ReferenceEquals(session.Attributes, target.Attributes)
                || !ReferenceEquals(_objectTable?.GetUser(session.Id), target.Entity)
                || _clientListener is null || !_clientListener.TryGetSession(session.Id, out var current)
                || !ReferenceEquals(current, session) || session.PartyNumber != target.PartyNumber
                || target.Party is not null && !GameObjectPartyTable.IsCurrentRewardSnapshot(target.Party)
                || target.Attributes.MapNumber != killed.Map
                || MonsterWorld.Distance(target.Attributes.PositionX, target.Attributes.PositionY, killed.X, killed.Y)
                    > (target.Party is null ? 20 : 9)) { return; }
            // ★ G-20：400 级以上且 ChangeUp ≥ 2 的玩家走**大师经验**（原生 sub_1403FC1B0 第一段）；
            //   开关关闭或不足条件 ⇒ 与原实现一致，普通经验为 0。
            bool masterBranch = _config.RewardMasterLevelsEnabled
                && target.Attributes.Level >= 400 && target.Attributes.ChangeUp >= 2;
            if (masterBranch && award.Amount > 0)
            {
                int masterLevels = AwardMasterExperience(target.Attributes, award.Amount);
                target.Entity.TrySet("MasterLevel", target.Attributes.MasterLevel);
                target.Entity.TrySet("MasterPoint", target.Attributes.MasterPoint);
                target.Entity.TrySet("MasterExperience", target.Attributes.MasterExperience);
                Interlocked.Add(ref _monsterExperienceGranted, award.Amount);
                if (masterLevels > 0)
                {
                    // ★ R177：原生收尾帧 C1 06 7E 03（载荷 = +4372 低字）。此前注释写「该字段未建模 ⇒ 0」，
                    //   但 `+4372` = `EnhanceSkillTreePoint` 早就在属性表里，R170 的 DG `0x0D/0x31` 装载器
                    //   又给了它生产者；本轮补了 `+4372` 的会话镜像 ⇒ 这里发真值。
                    _ = SendToClientAsync(session, MasterSkillTreeProtocol.BuildLevelUpFrame(
                        (ushort)(session.EnhancePassivePoints & 0xFFFF)));
                }

                _ = SendToClientAsync(session, MonsterRewards.BuildExperience(killed.Index, award.Amount));
                return;
            }

            int amount = target.Attributes.Level >= 400 ? 0 : award.Amount;
            var experience = MonsterRewards.ApplyExperienceAndBuildFrame(target.Attributes, killed.Index, amount,
                _config.LevelUpPointsByClass[Math.Clamp(target.Class, 0, 15)]);
            target.Entity.TrySet("NextExperience", MonsterRewards.Threshold(target.Attributes.Level));
            Interlocked.Add(ref _monsterExperienceGranted, amount);
            if (experience.Levels > 0)
            {
                target.Entity.TrySet("Life", GetGoInt(target.Entity, "MaxLife") + GetGoInt(target.Entity, "AddLife"));
                target.Entity.TrySet("Mana", GetGoInt(target.Entity, "MaxMana") + GetGoInt(target.Entity, "AddMana"));
                _ = SendToClientAsync(session, MonsterRewards.BuildLevelUp(target.Entity));
                QuestObjectiveHooks.NotifyLevelUp(session);
            }
            _ = SendToClientAsync(session, experience.Frame);
        }
    }
}
