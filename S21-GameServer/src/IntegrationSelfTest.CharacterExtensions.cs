using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunCharacterExtensionSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.ExtensionTests", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync();
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync()); _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        int port = ReservePort();
        var config = new GameServerConfig
        {
            CashShopEnabled = true, DeathExpRecoveryEnabled = true,
            ServerPort = port, DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(500, cancellation.Token);
            await using var client = await ConnectClientAsync(port, cancellation.Token);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token);
            byte[] login = await fakeJoin.ReadJoinFrameAsync(cancellation.Token);
            ushort slot = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4));
            ClientSession session = host.ResolveSessionForLinkTest(slot) ?? throw new InvalidOperationException("AMS test session missing");
            await fakeJoin.SendReplyAsync(slot, JoinAuthProtocol.ResultSuccess, cancellation.Token);
            _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token);
            await client.SendAsync([0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0], cancellation.Token);
            byte[] select = await fakeDs.ReadDevsRequestAsync(cancellation.Token);
            await fakeDs.SendCharacterSelectAsync(select, cancellation.Token);
            _ = await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token);
            // ★ F-4：OnCharacterEntry 现在真的派发 ⇒ Welcome.lua 的 3 条 0x0D 公告进入下行流。
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            byte[] deathQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0xF2, 5);
            byte[] coinQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x18, 7);
            byte[] questQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x10, 0);
            byte[] guideQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x10, 0x80);
            byte[] wingQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x90, 0x20);
            byte[] huntingQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0xBC, 0x12);
            Assert(deathQuery.Length == 56 && coinQuery.Length == 276 && questQuery.Length == 56 && wingQuery.Length == 56,
                "selection emits all four native read contracts");
            Assert(coinQuery.AsSpan(12, 11).SequenceEqual(questQuery.AsSpan(12, 11))
                && questQuery.AsSpan(32, 11).SequenceEqual(wingQuery.AsSpan(32, 11)), "queries use server identity");

            byte[] coin = new byte[280]; FillDevs(coin, 0x18, 7, 0);
            coinQuery.AsSpan(10, 13).CopyTo(coin.AsSpan(10));
            coinQuery.AsSpan(24, 252).CopyTo(coin.AsSpan(24));
            BinaryPrimitives.WriteInt32LittleEndian(coin.AsSpan(276), 9998949);
            byte[] wrong = (byte[])coin.Clone(); wrong[12] ^= 1;
            host.OnDataServerFrame("DataServer", wrong);
            Assert(host.GetCashShopWCoinP(session) is null, "cash reply rejects account mismatch");
            wrong = (byte[])coin.Clone(); wrong[24] ^= 1;
            host.OnDataServerFrame("DataServer", wrong);
            Assert(host.GetCashShopWCoinP(session) is null, "cash reply rejects stale request token");
            host.OnDataServerFrame("JoinServer", coin);
            Assert(host.GetCashShopWCoinP(session) is null, "DS reply rejects another upstream");
            host.OnDataServerFrame("DataServer", coin[..279]);
            Assert(host.GetCashShopWCoinP(session) is null, "cash reply rejects truncated frame");
            await fakeDs.SendRawReplyAsync(coin, cancellation.Token);
            await WaitUntilAsync(() => host.GetCashShopWCoinP(session).HasValue, cancellation.Token);
            Assert(host.GetCashShopWCoinP(session) == 9998949, "280B cash reply consumes WCoinP at 276");
            BinaryPrimitives.WriteInt32LittleEndian(coin.AsSpan(276), -1);
            host.OnDataServerFrame("DataServer", coin);
            Assert(host.GetCashShopWCoinP(session) == 9998949, "duplicate cannot overwrite loaded currency");

            byte[] quest = new byte[448]; FillDevs(quest, 0x10, 0, 0);
            questQuery.AsSpan(10, 33).CopyTo(quest.AsSpan(10));
            for (int i = 0; i < 400; i++) quest[43 + i] = (byte)(i * 17 + 7);
            wrong = (byte[])quest.Clone(); wrong[32] ^= 1;
            host.OnDataServerFrame("DataServer", wrong);
            Assert(host.GetQuestWorld(session) is null, "quest reply rejects character mismatch");
            await fakeDs.SendRawReplyAsync(quest, cancellation.Token);
            await WaitUntilAsync(() => host.GetQuestWorld(session) is not null, cancellation.Token);
            byte[] loaded = host.GetQuestWorld(session)!;
            Assert(loaded.AsSpan().SequenceEqual(quest.AsSpan(43, 400)), "quest world restores all 400 bytes from 43");
            loaded[0] ^= 1;
            Assert(host.GetQuestWorld(session)![0] == quest[43], "quest getter isolates persisted buffer");

            byte[] wing = new byte[56]; FillDevs(wing, 0x90, 0x20, 0);
            wingQuery.AsSpan(10, 13).CopyTo(wing.AsSpan(10));
            wingQuery.AsSpan(24, 8).CopyTo(wing.AsSpan(24));
            for (int i = 0; i < 5; i++) BinaryPrimitives.WriteInt32LittleEndian(wing.AsSpan(36 + i * 4), 10 + i);
            await fakeDs.SendRawReplyAsync(wing, cancellation.Token);
            await WaitUntilAsync(() => host.GetWingExchange(session) is not null, cancellation.Token);
            Assert(host.GetWingExchange(session) is { Found: true, HeaderId: 10, GainOptionCount: 11,
                ItemIndex: 12, SelectedItemId: 13, OptionId: 14 }, "wing reply consumes five integers after flag");

            byte[] death = new byte[208]; FillDevs(death, 0xF2, 5, 0);
            deathQuery.AsSpan(10, 13).CopyTo(death.AsSpan(10));
            deathQuery.AsSpan(24, 8).CopyTo(death.AsSpan(24));
            BinaryPrimitives.WriteInt32LittleEndian(death.AsSpan(36), 3);
            BinaryPrimitives.WriteInt64LittleEndian(death.AsSpan(40), 1720000000);
            for (int i = 0; i < 160; i++) death[48 + i] = (byte)(i + 1);
            wrong = (byte[])death.Clone(); wrong[24] ^= 1;
            host.OnDataServerFrame("DataServer", wrong);
            Assert(!host.TryGetDeathRecovery(session, out _), "death recovery rejects stale request");
            await fakeDs.SendRawReplyAsync(death, cancellation.Token);
            await WaitUntilAsync(() => host.TryGetDeathRecovery(session, out _), cancellation.Token);
            Assert(host.TryGetDeathRecovery(session, out var snapshot) && snapshot is { Flag: 0, FreeUses: 3, LastUse: 1720000000 }
                && snapshot.RecoveryList.AsSpan().SequenceEqual(death.AsSpan(48, 160)), "death recovery loads complete 160B list");
            snapshot!.RecoveryList[0] = 0;
            Assert(host.TryGetDeathRecovery(session, out var copy) && copy!.RecoveryList[0] == 1, "death snapshot is isolated");
            death[32] = 1;
            Assert(DeathRecoveryProtocol.TryRead(death, out _, out _, out _, out var empty)
                && empty is { FreeUses: 0, LastUse: 0 } && empty.RecoveryList.All(b => b == 0), "no-row ignores undefined counters");
            death[32] = 2;
            Assert(!DeathRecoveryProtocol.TryRead(death, out _, out _, out _, out _), "invalid death result rejected");
            byte[] deathNotice = await ReadBusinessFrameAsync(client.Stream, 0x24, 2, cancellation.Token);
            Assert(deathNotice.AsSpan().SequenceEqual(new byte[] { 0xC1, 4, 0x24, 2 }), "native death recovery availability notice reaches client");

            byte[] guide = new byte[48]; FillDevs(guide, 0x10, 0x80, 0);
            guideQuery.AsSpan(12, 11).CopyTo(guide.AsSpan(10));
            guideQuery.AsSpan(24, 8).CopyTo(guide.AsSpan(24));
            guideQuery.AsSpan(10, 2).CopyTo(guide.AsSpan(32));
            BinaryPrimitives.WriteInt32LittleEndian(guide.AsSpan(36), 77);
            BinaryPrimitives.WriteInt32LittleEndian(guide.AsSpan(40), 2);
            BinaryPrimitives.WriteInt32LittleEndian(guide.AsSpan(44), 6);
            await fakeDs.SendRawReplyAsync(guide, cancellation.Token);
            byte[] guideClient = await ReadBusinessFrameAsync(client.Stream, 0xF6, 0x50, cancellation.Token);
            Assert(guideClient.AsSpan().SequenceEqual(new byte[] { 0xC1, 8, 0xF6, 0x50, 77, 0, 6, 2 }), "QuestGuide DS read reaches native client status frame");

            byte[] hunting = new byte[20]; FillDevs(hunting, 0xBC, 0x12, 0);
            hunting[10] = 1; huntingQuery.AsSpan(32, 4).CopyTo(hunting.AsSpan(12)); hunting[16] = 7;
            await fakeDs.SendRawReplyAsync(hunting, cancellation.Token);
            await WaitUntilAsync(() => host.ResolveUserObject(session)?.TryGet("m_btHuntingRecordInfoUserOpen", out var v) == true && Convert.ToInt32(v) == 7, cancellation.Token);
            byte[] guardian = new byte[32]; FillDevs(guardian, 0xF3, 0, 0);
            BinaryPrimitives.WriteInt32LittleEndian(guardian.AsSpan(24), 4); guardian[28] = 3;
            await fakeDs.SendRawReplyAsync(guardian, cancellation.Token);
            await WaitUntilAsync(() => host.ImperialGuardianMainAttribute == 4, cancellation.Token);

            await client.SendAsync(new byte[] { 0xC1, 4, 0xD2, 1 }, cancellation.Token);
            byte[] pointQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x18, 0);
            Assert(pointQuery.Length == 32, "native cash point client trigger sends 32B DS request");
            byte[] points = new byte[64]; FillDevs(points, 0x18, 0, 0);
            pointQuery.AsSpan(10, 13).CopyTo(points.AsSpan(10)); pointQuery.AsSpan(24, 8).CopyTo(points.AsSpan(24));
            BinaryPrimitives.WriteInt64LittleEndian(points.AsSpan(40), 1234567);
            BinaryPrimitives.WriteInt64LittleEndian(points.AsSpan(48), 9998949);
            BinaryPrimitives.WriteInt64LittleEndian(points.AsSpan(56), 37);
            await fakeDs.SendRawReplyAsync(points, cancellation.Token);
            byte[] pointsClient = await ReadBusinessFrameAsync(client.Stream, 0xD2, 1, cancellation.Token);
            Assert(pointsClient[2] == 0xD2 && pointsClient[3] == 1 && pointsClient[4] == 0
                && BinaryPrimitives.ReadDoubleLittleEndian(pointsClient.AsSpan(5)) == 1234567d
                && BinaryPrimitives.ReadDoubleLittleEndian(pointsClient.AsSpan(13)) == 9998949d
                && BinaryPrimitives.ReadDoubleLittleEndian(pointsClient.AsSpan(21)) == 37d, "cash point DS reply returns three native doubles to actual client");

            byte[] season = new byte[40]; FillDevs(season, 0x90, 2, 0);
            BinaryPrimitives.WriteInt32LittleEndian(season.AsSpan(10), 1234);
            await fakeDs.SendRawReplyAsync(season, cancellation.Token);
            byte[] passQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x90, 0);
            Assert(BinaryPrimitives.ReadInt32LittleEndian(passQuery.AsSpan(44)) == 1234, "BattlePass request uses authoritative season ID");
            byte[] pass = new byte[92]; FillDevs(pass, 0x90, 0, 0);
            passQuery.AsSpan(10, 13).CopyTo(pass.AsSpan(10)); passQuery.AsSpan(24, 8).CopyTo(pass.AsSpan(24));
            BinaryPrimitives.WriteInt32LittleEndian(pass.AsSpan(36), 1234);
            BinaryPrimitives.WriteInt32LittleEndian(pass.AsSpan(68), 1);
            BinaryPrimitives.WriteInt32LittleEndian(pass.AsSpan(72), 8);
            BinaryPrimitives.WriteInt32LittleEndian(pass.AsSpan(76), 1);
            BinaryPrimitives.WriteInt32LittleEndian(pass.AsSpan(80), 123);
            BinaryPrimitives.WriteInt32LittleEndian(pass.AsSpan(84), 2);
            byte[] badPass = (byte[])pass.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(badPass.AsSpan(68), 999);
            host.OnDataServerFrame("DataServer", badPass);
            badPass = (byte[])pass.Clone(); badPass[24] ^= 1;
            BinaryPrimitives.WriteInt32LittleEndian(badPass.AsSpan(72), 99);
            host.OnDataServerFrame("DataServer", badPass);
            await fakeDs.SendRawReplyAsync(pass, cancellation.Token);
            await Task.Delay(40, cancellation.Token);
            badPass = (byte[])pass.Clone(); BinaryPrimitives.WriteInt32LittleEndian(badPass.AsSpan(80), 9999);
            host.OnDataServerFrame("DataServer", badPass);
            await client.SendAsync(new byte[] { 0xC1, 4, 0x4D, 0x38 }, cancellation.Token);
            byte[] missions = await ReadBusinessFrameAsync(client.Stream, 0x24, 0x30, cancellation.Token);
            Assert(missions[3] == 0x24 && missions[4] == 0x30 && missions[6] == 1 && missions[7] == 8
                && missions[8] == 1 && missions[9] == 2 && BinaryPrimitives.ReadInt32LittleEndian(missions.AsSpan(11)) == 123,
                "BattlePass loaded daily mission reaches native client list through production CG entry");

            await client.SendAsync(new byte[] { 0xC1, 4, 0x77, 0x18 }, cancellation.Token);
            byte[] missingLeague = await ReadBusinessFrameAsync(client.Stream, 0x77, 0x18, cancellation.Token);
            Assert(missingLeague.Length == 192 && missingLeague.AsSpan(4).ToArray().All(b => b == 0),
                "league without authoritative group returns explicit native failure frame");
            // Fixture installs already-authoritative state; production 77/00 reward-bearing
            // state initialization is deliberately not bypassed or claimed by this test.
            host.RememberLabyrinthLeagueState(session, 5, 7);
            await client.SendAsync(new byte[] { 0xC1, 4, 0x77, 0x18 }, cancellation.Token);
            byte[] leagueQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x77, 8);
            Assert(leagueQuery.Length == 44 && BinaryPrimitives.ReadInt32LittleEndian(leagueQuery.AsSpan(36)) == 5
                && BinaryPrimitives.ReadInt32LittleEndian(leagueQuery.AsSpan(40)) == 7, "native league client trigger uses trusted type/group");
            byte[] ranking = new byte[192]; FillDevs(ranking, 0x77, 8, 0);
            leagueQuery.AsSpan(32, 4).CopyTo(ranking.AsSpan(12));
            ranking[17] = 0xEE; ranking[21] = 0xEE; ranking[24] = (byte)'A';
            BinaryPrimitives.WriteInt64LittleEndian(ranking.AsSpan(40), 8800);
            BinaryPrimitives.WriteUInt16LittleEndian(ranking.AsSpan(48), 1); ranking[50] = 2;
            ranking[51] = 0xEE; ranking[55] = 0xEE; ranking[184] = 4;
            byte[] badRank = (byte[])ranking.Clone(); badRank[12] ^= 1;
            host.OnDataServerFrame("DataServer", badRank);
            await fakeDs.SendRawReplyAsync(ranking, cancellation.Token);
            byte[] ranksClient = await ReadBusinessFrameAsync(client.Stream, 0x77, 0x18, cancellation.Token);
            Assert(ranksClient.Length == 192 && BinaryPrimitives.ReadInt32LittleEndian(ranksClient.AsSpan(4)) == 7
                && ranksClient[24] == (byte)'A' && BinaryPrimitives.ReadInt64LittleEndian(ranksClient.AsSpan(40)) == 8800
                && ranksClient[50] == 2 && ranksClient[184] == 4 && ranksClient.AsSpan(51, 5).ToArray().All(b => b == 0),
                "league reply projects typed metadata and strips poisoned padding");
            session.CharacterName = "Different";
            Assert(host.GetCashShopWCoinP(session) is null && host.GetQuestWorld(session) is null
                && host.GetWingExchange(session) is null && !host.TryGetDeathRecovery(session, out _), "character rebind hides old snapshots");
            Console.WriteLine("INTEGRATION CHARACTER EXTENSIONS PASSED: selection reads, cash balance/QuestGuide/death/BattlePass client paths, hunting field, weekly state and conditional league ranking");
        }
        finally { cancellation.Cancel(); await hostTask; }
    }
}
