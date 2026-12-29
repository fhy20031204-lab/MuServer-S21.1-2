using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// Synthetic death-event boundary vectors over real selected TCP sessions. Party roster
    /// membership is deliberately injected here; invite/combat has its own end-to-end test.
    /// </summary>
    internal static async Task RunPartyExperienceBoundariesTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "party-boundaries-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            EnableMonsterSimulation = false,
            AddExperienceRates = [10, 10, 10, 10],
            PveBaseExperiencePercent = 100,
            MoneyAmountDropRates = [100, 100, 100, 100],
            PartyExperienceRenewal = false,
            PartyExperienceRates = [100, 100, 100, 100, 100],
            SpecialPartyExperienceRates = [100, 100, 100, 100, 100],
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 200,
            UseTransportCipher = false,
        };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await using var host = new GameServerHost(config, options, log);
        MapCollisionTables.Clear();
        GameObjectPartyTable.Clear();
        Task hostTask = host.RunAsync(cancellation.Token);
        var clients = new List<FakeClient>();
        var sessions = new List<ClientSession>(5);
        var objects = new List<GameObject>(5);
        const int map = 3;
        const int monsterIndex = 19997;
        const int monsterLevel = 10;
        const int maxLife = 100;
        int generation = 0;
        int rewardX = 0;
        int rewardY = 0;
        MapGroundItems? ground = null;
        var definition = new MonsterDefinition(65534, monsterLevel, maxLife, 0, 10,
            new Dictionary<string, int> { ["MoneyRate"] = 0 }, Name: "PartyExperienceBoundaryProbe");

        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            string[] accounts = ["party_bound_0", "party_bound_1", "party_bound_2", "party_bound_3", "party_bound_4"];
            string[] names = ["PBound0", "PBound1", "PBound2", "PBound3", "PBound4"];
            for (int i = 0; i < 5; i++)
            {
                FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
                clients.Add(client);
                (_, ClientSession session) = await LoginAndSelectAsync(host, client, accounts[i], names[i],
                    fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
                sessions.Add(session);
                objects.Add(host.ResolveUserObject(session)
                    ?? throw new InvalidOperationException($"party-boundaries: missing GameObject for {names[i]}"));
            }
            Assert(sessions.Select(session => session.Id).Distinct().Count() == 5,
                "party-boundaries: five real TCP logins own five distinct live sessions");

            // Use the same legal item-drop tile for the five players and the synthetic monster.
            // Account rate index zero is explicit; all fake-selected characters are normalized
            // to the hand-calculation vector Level=10, XP=0.
            int legalTile = Enumerable.Range(0, 65_536)
                .First(index => index % 256 <= 245
                    && MapCollisionTables.IsItemDropAllowed(map, index % 256, index / 256));
            rewardX = legalTile % 256;
            rewardY = legalTile / 256;
            ground = host.GroundFor(map);
            for (int i = 0; i < 5; i++)
            {
                ClientSession session = sessions[i];
                CharacterAttributes attrs = session.Attributes!;
                attrs.MapNumber = map;
                attrs.PositionX = rewardX;
                attrs.PositionY = rewardY;
                attrs.Level = monsterLevel;
                attrs.Experience = 0;
                attrs.LevelUpPoints = 0;
                session.MapNumber = map;
                Assert(objects[i].TrySet("Map", (ushort)map)
                    && objects[i].TrySet("X", (short)rewardX)
                    && objects[i].TrySet("Y", (short)rewardY)
                    && objects[i].TrySet("Level", (ushort)monsterLevel)
                    && objects[i].TrySet("AccountLevel", 0),
                    $"party-boundaries: {names[i]} object mirrors the controlled map, position, level, and account rate");
            }
            AssignParty(0, 1, 2, 3, 4);

            int GoldCount() => Enumerable.Range(0, MapGroundItems.SlotCount).Count(slot =>
                ground!.Meta(slot).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(slot).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            int[] GoldAmounts() => Enumerable.Range(0, MapGroundItems.SlotCount)
                .Where(slot => ground!.Meta(slot).LiveGive == GroundItemMeta.LiveGiveAlive
                    && ground.Record(slot).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex)
                .Select(slot => (int)ground!.Record(slot).GetSingle(136)).ToArray();

            MonsterPlayer SnapshotPlayer(int index, object? sessionIdentity = null,
                CharacterAttributes? characterIdentity = null)
            {
                ClientSession session = sessions[index];
                CharacterAttributes attrs = session.Attributes!;
                return new MonsterPlayer(session.Id, sessionIdentity ?? session,
                    attrs.MapNumber, attrs.PositionX, attrs.PositionY, attrs.Class,
                    Alive: true, Stats: PveStats.Capture(objects[index]),
                    CharacterIdentity: characterIdentity ?? attrs);
            }

            MonsterKilled SyntheticDeath(int killerIndex, IReadOnlyList<(int Player, long Damage)> credits,
                int? badSessionIdentity = null, int? oldCharacterIdentity = null)
            {
                int eventGeneration = ++generation;
                long now = Environment.TickCount64;
                var contributions = new List<MonsterContribution>(credits.Count);
                foreach ((int playerIndex, long damage) in credits)
                {
                    MonsterPlayer player = badSessionIdentity == playerIndex
                        ? SnapshotPlayer(playerIndex, new object())
                        : oldCharacterIdentity == playerIndex
                            ? SnapshotPlayer(playerIndex, characterIdentity: new CharacterAttributes())
                            : SnapshotPlayer(playerIndex);
                    contributions.Add(new(player, damage, now));
                }
                return new MonsterKilled(monsterIndex, eventGeneration, map, rewardX, rewardY,
                    definition.Class, definition, contributions,
                    Killer: SnapshotPlayer(killerIndex));
            }

            void AssertExperience(IReadOnlyList<long> expected, string label)
            {
                Assert(expected.Count == sessions.Count, $"{label}: expected vector has five entries");
                for (int i = 0; i < sessions.Count; i++)
                {
                    CharacterAttributes attrs = sessions[i].Attributes
                        ?? throw new InvalidOperationException($"{label}: member {i} has no character attributes");
                    int expectedLevel = i == 4 && expected[i] == 0 && attrs.Level == 400 ? 400 : monsterLevel;
                    Assert(attrs.Level == expectedLevel && attrs.Experience == expected[i],
                        $"{label}: member {i} expected XP {expected[i]} at the configured level");
                }
            }

            void ResetExperience()
            {
                for (int i = 0; i < sessions.Count; i++)
                {
                    CharacterAttributes attrs = sessions[i].Attributes
                        ?? throw new InvalidOperationException($"party-boundaries: member {i} has no character attributes during reset");
                    attrs.Level = monsterLevel;
                    attrs.Experience = 0;
                    attrs.LevelUpPoints = 0;
                    attrs.MapNumber = map;
                    attrs.PositionX = rewardX;
                    attrs.PositionY = rewardY;
                    sessionMirror(i, "Level", (ushort)monsterLevel);
                    sessionMirror(i, "Map", (ushort)map);
                    sessionMirror(i, "X", (short)rewardX);
                    sessionMirror(i, "Y", (short)rewardY);
                    sessionMirror(i, "Life", 100f);
                }

                void sessionMirror(int index, string property, object value)
                    => Assert(objects[index].TrySet(property, value), $"party-boundaries: reset mirrored {property} for member {index}");
            }

            void AssignParty(params int[] memberIndices)
            {
                GameObjectPartyTable.Clear();
                for (int i = 0; i < sessions.Count; i++)
                {
                    sessions[i].PartyNumber = -1;
                    Assert(objects[i].TrySet("PartyNumber", -1),
                        $"party-boundaries: clear old party number for member {i}");
                }
                if (memberIndices.Length == 0) { return; }
                Assert(GameObjectPartyTable.TryCreate(sessions[memberIndices[0]].Id, out int party),
                    "party-boundaries: allocate the requested injected roster");
                for (int at = 1; at < memberIndices.Length; at++)
                {
                    Assert(GameObjectPartyTable.TryAddMember(party, sessions[memberIndices[at]].Id),
                        $"party-boundaries: add requested member {memberIndices[at]}");
                }
                foreach (int index in memberIndices)
                {
                    sessions[index].PartyNumber = party;
                    Assert(objects[index].TrySet("PartyNumber", party),
                        $"party-boundaries: sync session/object party number for member {index}");
                }
            }

            Assert(GoldCount() == 0, "party-boundaries: fixture starts without ground gold");
            // Hand vector: Level=10 and monster.Level=10 give v38=10*(10+25)/3=116;
            // v109=116+116/4=145. Five level-10 members sum to 50. Each share is
            // 145*account10*partyRate100*count5*memberLevel10/50/100 = 1,450.
            // Native seed accumulation divides each member's 1,450 by 5 then sums = 1,450.
            MonsterKilled fiveMemberDeath = SyntheticDeath(0,
                Enumerable.Range(0, 5).Select(index => (index, 50L)).ToArray());
            host.SettleMonsterDeath(fiveMemberDeath);
            AssertExperience([1450, 1450, 1450, 1450, 1450], "five-member same-map traditional party");
            Assert(GoldCount() == 1 && GoldAmounts().SequenceEqual([1450]),
                "party-boundaries: five-member party seed independently produces one 1,450 gold drop at 100% rates");

            Parallel.For(0, 8, _ => host.SettleMonsterDeath(fiveMemberDeath));
            AssertExperience([1450, 1450, 1450, 1450, 1450], "concurrent replay of one monster generation");
            Assert(GoldCount() == 1 && GoldAmounts().SequenceEqual([1450]),
                "party-boundaries: same-generation concurrent replays cannot duplicate gold");

            ResetExperience();
            sessions[4].Attributes!.PositionX = rewardX + 10;
            Assert(objects[4].TrySet("X", (short)(rewardX + 10)),
                "party-boundaries: place one roster member exactly ten tiles from the monster");
            host.SettleMonsterDeath(SyntheticDeath(0,
                Enumerable.Range(0, 5).Select(index => (index, 50L)).ToArray()));
            AssertExperience([1450, 1450, 1450, 1450, 0], "member at monster distance ten");
            Assert(GoldCount() == 2 && GoldAmounts().Order().SequenceEqual([1448, 1450]),
                "party-boundaries: four recipients each get 1,450; four integer seed shares 362 yield 1,448 gold");

            ResetExperience();
            sessions[4].Attributes!.MapNumber = 4;
            sessions[4].MapNumber = 4;
            Assert(objects[4].TrySet("Map", (ushort)4), "party-boundaries: move one roster member to another map");
            host.SettleMonsterDeath(SyntheticDeath(0,
                Enumerable.Range(0, 5).Select(index => (index, 50L)).ToArray()));
            AssertExperience([1450, 1450, 1450, 1450, 0], "member on another map");
            Assert(GoldCount() == 3 && GoldAmounts().Order().SequenceEqual([1448, 1448, 1450]),
                "party-boundaries: the other-map member is excluded from four-member XP and money-seed division");

            ResetExperience();
            sessions[4].Attributes!.Derived[CharacterAttributes.DerivedLife] = 100;
            Assert(objects[4].TrySet("Life", 0f)
                   && objects[4].TryGet("Life", out object? zeroLife) && Convert.ToSingle(zeroLife) == 0,
                "party-boundaries: set and read the in-game member's live Life value as zero");
            host.SettleMonsterDeath(SyntheticDeath(0,
                Enumerable.Range(0, 5).Select(index => (index, 50L)).ToArray()));
            AssertExperience([1450, 1450, 1450, 1450, 1450], "zero-Life same-map party member");
            Assert(GoldCount() == 4 && GoldAmounts().Order().SequenceEqual([1448, 1448, 1450, 1450]),
                "party-boundaries: a same-map member with Life zero remains in the five-member divisor and receives its award");

            ResetExperience();
            sessions[4].Attributes!.Level = 400;
            Assert(objects[4].TrySet("Level", (ushort)400), "party-boundaries: make the fifth roster member base-level capped");
            host.SettleMonsterDeath(SyntheticDeath(0,
                Enumerable.Range(0, 5).Select(index => (index, 50L)).ToArray()));
            AssertExperience([4, 4, 4, 4, 0], "level-400 member remains in the denominator");
            Assert(sessions[4].Attributes!.LevelUpPoints == 0,
                "party-boundaries: capped member receives neither base XP nor level-up points");
            Assert(GoldCount() == 5 && GoldAmounts().Order().SequenceEqual([35, 1448, 1448, 1450, 1450]),
                "party-boundaries: capped member's raw177/5 contributes35 gold while four low members'4/5 truncates to0");

            ResetExperience();
            // Two rosters: the killer is member 2 in the two-person roster, while player 0
            // in the other roster contributes the largest individual damage (99). Only the
            // killer's roster participates in the legacy party reward.
            GameObjectPartyTable.Clear();
            foreach (int i in Enumerable.Range(0, 5))
            {
                sessions[i].PartyNumber = -1;
                Assert(objects[i].TrySet("PartyNumber", -1), "party-boundaries: clear before two-roster ownership vector");
            }
            Assert(GameObjectPartyTable.TryCreate(sessions[1].Id, out int killerParty)
                   && GameObjectPartyTable.TryAddMember(killerParty, sessions[2].Id),
                "party-boundaries: create killer party containing players 1 and 2");
            Assert(GameObjectPartyTable.TryCreate(sessions[0].Id, out int damageParty)
                   && GameObjectPartyTable.TryAddMember(damageParty, sessions[3].Id)
                   && GameObjectPartyTable.TryAddMember(damageParty, sessions[4].Id),
                "party-boundaries: create separate three-player high-contribution party");
            foreach (int i in new[] { 1, 2 })
            {
                sessions[i].PartyNumber = killerParty;
                Assert(objects[i].TrySet("PartyNumber", killerParty), "party-boundaries: sync killer-party member");
            }
            foreach (int i in new[] { 0, 3, 4 })
            {
                sessions[i].PartyNumber = damageParty;
                Assert(objects[i].TrySet("PartyNumber", damageParty), "party-boundaries: sync high-damage-party member");
            }
            host.SettleMonsterDeath(SyntheticDeath(2,
                [(0, 99L), (1, 50L), (2, 1L), (3, 60L), (4, 50L)]));
            AssertExperience([0, 1450, 1450, 0, 0], "final killer party differs from highest-damage party");
            Assert(GoldCount() == 6 && GoldAmounts().Order().SequenceEqual([35, 1448, 1448, 1450, 1450, 1450]),
                "party-boundaries: only the killer's two-person party contributes its 1,450 gold seed");

            ResetExperience();
            AssignParty(0, 1, 2, 3, 4);
            int goldBeforeStale = GoldCount();
            host.SettleMonsterDeath(SyntheticDeath(0, [(0, 50L)], badSessionIdentity: 0));
            AssertExperience([0, 0, 0, 0, 0], "contribution from a stale session identity");
            Assert(GoldCount() == goldBeforeStale,
                "party-boundaries: a contribution whose session identity is stale cannot award XP or seed gold");
            host.SettleMonsterDeath(SyntheticDeath(0, [(0, 50L)], oldCharacterIdentity: 0));
            AssertExperience([0, 0, 0, 0, 0], "contribution from a stale character-attributes identity");
            Assert(GoldCount() == goldBeforeStale,
                "party-boundaries: an old character-attributes snapshot cannot award XP or seed gold");

            Console.WriteLine("INTEGRATION party-experience-boundaries PASSED: five-member hand vector, replay, distance/map/life/cap gates, killer-party ownership, stale identities");
        }
        finally
        {
            foreach (FakeClient client in clients)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
            GameObjectPartyTable.Clear();
            MapCollisionTables.Clear();
        }
    }
}
