namespace MuServer.GameServer;

internal static class SelfTestPartyExperience
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("party-experience: " + message); }
        }

        // Independent arithmetic vectors from sub_1403FA570 (not golden values
        // generated with the calculator under test).
        var two = PartyExperience.TraditionalPool(10, 10, [10, 10]);
        Check(two == (145, 20), "two players: 10*35/3=116, plus 116/4=29");
        Check(PartyExperience.TraditionalShare(145, 20, 10, 2, 100, 10, 100) == 1450,
            "equal two-member configured 100 percent: 10*145*200*10/20/100=1450");
        Check(PartyExperience.TraditionalShare(145, 20, 10, 2, 202, 10, 100) == 2929,
            "S21 packaged two-person 202 rate gives 2929 per member");
        Check(PartyExperience.TraditionalShare(145, 20, 10, 2, 100, 20, 150) == 4350,
            "account multiplier and 150-percent runtime rate apply independently");
        var five = PartyExperience.TraditionalPool(10, 10, [10, 10, 10, 10, 10]);
        Check(five == (145, 50)
            && PartyExperience.TraditionalShare(145, 50, 10, 5, 505, 10, 100) == 7322,
            "five-person packaged 505 rate preserves native integer truncation");
        var gap = PartyExperience.TraditionalPool(10, 300, [10, 300]);
        Check(gap == (11, 510), "level gap >200: denominator510, average255,116*20/255=9,+9/4=11");
        Check(PartyExperience.TraditionalShare(gap.Pool, gap.LevelSum, 10, 2, 100, 10, 100) == 4
            && PartyExperience.TraditionalShare(gap.Pool, gap.LevelSum, 300, 2, 100, 10, 100) == 129,
            "level-gap shares use actual numerator levels rather than adjusted denominator levels");
        Check(PartyExperience.TraditionalPool(65, 100, [100, 100]).Pool == 2052,
            "level65 party: 1950*75/100=1462,+180=1642,+410=2052");
        Check(PartyExperience.HasSpecialCombination([0, 1, 2], false)
            && !PartyExperience.HasSpecialCombination([0, 0, 1, 1, 1], false),
            "class presence rather than distinct-member count selects a traditional combination");
        Check(!PartyExperience.HasSpecialCombination([10, 8, 7], false)
            && PartyExperience.HasSpecialCombination([10, 8, 7], true),
            "renewal-only combinations cannot enter the traditional branch");
        Check(PartyExperience.LegacyShare(10, 10, 50, 100, 10, 100) == 725,
            "non-party damage50/100 gets half of the independent legacy pool");
        Check(PartyExperience.TraditionalShare(long.MaxValue, 1, 65535, 5, int.MaxValue, int.MaxValue, long.MaxValue)
                == int.MaxValue, "configuration products cannot overflow reward arithmetic");
        Check(MonsterRewards.GoldAmount(101, 50, 150, 50) == 37,
            "gold truncates101*50/100=50 then *150/100=75 then *50/100=37");

        FormulaTable? previous = FormulaTable.Current;
        try
        {
            FormulaTable.Install(FormulaTable.Load(Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt"),
                null, out _));
            Check(MonsterRewards.BaseExperience(50, 80, 500, 1000) == 379,
                "renewal solo: 750+(750*.2/500)*30=759; damage half gives379 after truncation");
            Check(MonsterRewards.RenewalPartyExperience(50, 80, 500, 1000, 1.3f, 50, 100) == 246,
                "renewal two players: truncate759/2=379, truncate379*1.3*50/100=246");
            Check(MonsterRewards.RenewalPartyExperience(50, 80, 500, 1000, 3.2f, 50, 250) == 242,
                "renewal five players: truncate379*3.2/5=242");
            Check(MonsterRewards.RenewalPartyExperience(50, 80, 500, 1000, 6.4f, 50, 250) == 485,
                "renewal special five players: truncate379*6.4/5=485");
            Check(MonsterRewards.RenewalPartyExperience(100, 80, 1000, 1000, 1.3f, 50, 150) == 514
                && MonsterRewards.RenewalPartyExperience(100, 80, 1000, 1000, 1.3f, 100, 150) == 1029,
                "renewal unequal levels: pool1188, 1.3*50/150 or1.3*100/150, truncating per member");
            var boundary = new CharacterAttributes { Level = 399, Experience = MonsterRewards.Threshold(399) - 1 };
            Check(MonsterRewards.ApplyExperience(boundary, 1000, 5) == 1 && boundary.Level == 400
                && boundary.Experience == MonsterRewards.Threshold(399) && boundary.LevelUpPoints == 5,
                "399-to400 caps at the old level's next threshold without master spillover");
            Check(MonsterRewards.ApplyExperience(boundary, 1000, 5) == 0 && boundary.LevelUpPoints == 5,
                "capped base level cannot grant another upgrade or points");
        }
        finally { FormulaTable.Install(previous); }
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.PartyRewardRates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string configFile = Path.Combine(directory, "Common.dat");
        File.WriteAllText(configFile, "[GameServerInfo]\nPartyGeneralExperience2=202\nPartySpecialExperience3=305\n"
            + "PartyRenewelExpBonus=1\nPartyGeneralRenewalExperiencie2=1.3\nPartySpecialRenewalExperiencie3=4.7\n"
            + "PartyCalcExpByTopLevel=1\nMasterSkillTree=1\nAddMasterExperienceRate_AL2=20\n");
        GameServerConfig loaded = GameServerConfig.Load(configFile);
        Check(loaded.PartyExperienceRates.SequenceEqual([0, 202, 0, 0, 0])
            && loaded.SpecialPartyExperienceRates.SequenceEqual([0, 0, 305, 0, 0])
            && loaded.PartyExperienceRenewal && loaded.PartyCalcExpByTopLevel
            && loaded.RewardMasterLevelsEnabled && loaded.AddMasterExperienceRates[2] == 20,
            "native config spellings and missing-key integer defaults are consumed");
        Check(loaded.PartyRenewalExperienceMultipliers.SequenceEqual([1f, 1.3f, 1f, 1f, 1f])
            && loaded.SpecialPartyRenewalExperienceMultipliers.SequenceEqual([1f, 1f, 4.7f, 1f, 1f]),
            "renewal floats parse invariantly and preserve missing-key1.0 defaults");
        string mapFile = Path.Combine(directory, "MapManager.txt");
        File.WriteAllText(mapFile, "// native 16-column rows\n0 * 12 50 100 1000 0 0 75 1 1 1 1 1 0 1\n"
            + "1 * 12 * 100 1000 0 0 * 1 1 1 1 1 0 1\nend\n");
        MonsterRewardMapRates mapRates = MonsterRewardMapRates.Load(mapFile);
        // ★ G-02：同一张 16 列表的 [4]ItemDropRate/[5]Exc/[6]Set/[7]Socket 四列一并断言
        //   （原生 sub_1403C1540 按 17*map 步长读 +16/+20/+24/+28，与既有 [3]/[8] 同源）。
        Check(mapRates.ForMap(0) == new MonsterRewardMapRates.Rates(50, 75, 100, 1000, 0, 0)
            && mapRates.ForMap(1) == new MonsterRewardMapRates.Rates(100, 100, 100, 1000, 0, 0)
            && mapRates.ForMap(2) == new MonsterRewardMapRates.Rates(100, 100, 100, 0, 0, 0),
            "MapManager columns3/8 and absent or wildcard defaults");
        GameObjectPartyTable.Clear();
        try
        {
            GameObjectPartyTable.TryCreate(20000, out int party);
            GameObjectPartyTable.TryAddMember(party, 20001);
            var snapshot = GameObjectPartyTable.CaptureRewardSnapshot(party)!;
            Check(GameObjectPartyTable.IsCurrentRewardSnapshot(snapshot), "fresh roster snapshot is valid");
            GameObjectPartyTable.TryRemoveMember(party, 20001);
            GameObjectPartyTable.TryAddMember(party, 20001);
            Check(!GameObjectPartyTable.IsCurrentRewardSnapshot(snapshot), "leave/rejoin invalidates even identical numeric members");
            var replaced = GameObjectPartyTable.CaptureRewardSnapshot(party)!;
            GameObjectPartyTable.RemoveParty(party);
            GameObjectPartyTable.TryCreate(20000, out int reused);
            Check(reused == party && !GameObjectPartyTable.IsCurrentRewardSnapshot(replaced),
                "reusing a party number cannot validate an old reward snapshot");
        }
        finally { GameObjectPartyTable.Clear(); }
        return checks;
    }
}
