using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>Real TCP coverage for selection load, identity rejection, five-slot restore, and kill save.</summary>
    internal static async Task RunQuestKillCountSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "quest-kill-count-" + Guid.NewGuid().ToString("N"));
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
            MoneyAmountDropRates = [0, 0, 0, 0],
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false,
        };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        QuestObjectiveTable oldObjectives = QuestObjectiveTable.Current;
        QuestTable oldQuests = QuestTable.Current;
        QuestRewardTable oldRewards = QuestRewardTable.Current;
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "quest_ds_test", "QuestDsHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);

            byte[] query = await fakeDs.ReadDevsRequestAsync(cancellation.Token, includeChatQueries: true, expectedHead: 0x0C,
                expectedSub: 0x00).ConfigureAwait(false);
            Assert(query.Length == QuestKillCountProtocol.QueryFrameLength
                && query[8] == QuestKillCountProtocol.Head && query[6] == QuestKillCountProtocol.QuerySubHead,
                "quest-kill-count: selection submits fixed 0x0C/00 query over the live DS socket");
            long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(query.AsSpan(48, 8));
            Assert(characterIndex == 1, "quest-kill-count: query uses CharacterIndex from the select reply");
            Assert(!host.IsQuestDataServerReady(session) && session.QuestProgress.CurrentQuestIndex == -1,
                "quest-kill-count: selected character stays behind mutable-progress gate until DS restore");

            // A real client A2 packet while the authoritative read is pending must be inert.
            await client.SendAsync([0xC1, 0x04, QuestProtocol.CgQuestState, 7], cancellation.Token)
                .ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(session.QuestProgress.CurrentQuestIndex == -1,
                "quest-kill-count: A2 before DS reply cannot initialize volatile progress");

            int[] classes = [123, 501, 502, 503, 504];
            int[] counts = [0, 21, 22, 23, 24];
            byte[] wrongAccount = BuildQuestReply(query, 7, classes, counts);
            GameProtocol.WriteFixedString(wrongAccount.AsSpan(12, 11), "another_account");
            await fakeDs.SendRawReplyAsync(wrongAccount, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(75, cancellation.Token).ConfigureAwait(false);
            Assert(!host.IsQuestDataServerReady(session), "quest-kill-count: mismatched account reply is rejected");

            byte[] wrongToken = BuildQuestReply(query, 7, classes, counts);
            BinaryPrimitives.WriteInt64LittleEndian(wrongToken.AsSpan(24, 8),
                BinaryPrimitives.ReadInt64LittleEndian(query.AsSpan(24, 8)) ^ 0x100);
            await fakeDs.SendRawReplyAsync(wrongToken, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(75, cancellation.Token).ConfigureAwait(false);
            Assert(!host.IsQuestDataServerReady(session), "quest-kill-count: mismatched session token reply is rejected");

            byte[] wrongCorrelation = BuildQuestReply(query, 7, classes, counts);
            BinaryPrimitives.WriteInt32LittleEndian(wrongCorrelation.AsSpan(32, 4),
                BinaryPrimitives.ReadInt32LittleEndian(query.AsSpan(32, 4)) + 1);
            await fakeDs.SendRawReplyAsync(wrongCorrelation, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(75, cancellation.Token).ConfigureAwait(false);
            Assert(!host.IsQuestDataServerReady(session), "quest-kill-count: stale selection correlation reply is rejected");

            QuestObjectiveTable.Install(QuestObjectiveTable.Parse(
                [BuildType4QuestObjectiveRow(number: 0, monsterClass: 123, questId: 7, requiredClass: 1)]));
            QuestTable.Install(QuestTable.Parse("<Quest><QuestData Index=\"7\" StartType=\"0\" MonsterClass=\"-1\" "
                + "RequireMinLevel=\"-1\" RequireMaxLevel=\"-1\" RequireMinReset=\"-1\" "
                + "RequireMaxReset=\"-1\" DK=\"1\" /></Quest>"));
            QuestRewardTable.Install(QuestRewardTable.Empty);
            byte[] validReply = BuildQuestReply(query, 7, classes, counts);
            await fakeDs.SendRawReplyAsync(validReply, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.IsQuestDataServerReady(session), cancellation.Token).ConfigureAwait(false);
            Assert(session.QuestProgress.CurrentQuestIndex == 7
                && Enumerable.Range(0, 5).All(i => session.QuestProgress.GetQuestIndex(i) == classes[i]
                    && session.QuestProgress.GetCount(i) == counts[i]),
                "quest-kill-count: independent 88-byte response restores all five persisted pairs");
            Assert(host.ResolveUserObject(session) is { } selectedObject
                && selectedObject.TryGet("LoadQuestKillCount", out object? loadedFlag)
                && Convert.ToInt32(loadedFlag) == 1,
                "quest-kill-count: native GameObject.LoadQuestKillCount projection follows restored state");

            int[] duplicateCounts = [99, 98, 97, 96, 95];
            await fakeDs.SendRawReplyAsync(BuildQuestReply(query, 7, classes, duplicateCounts), cancellation.Token)
                .ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(Enumerable.Range(0, 5).All(i => session.QuestProgress.GetCount(i) == counts[i]),
                "quest-kill-count: duplicate reply cannot overwrite an already restored snapshot");

            GameObject entity = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("quest-kill-count: selected object missing");
            CharacterAttributes attrs = session.Attributes
                ?? throw new InvalidOperationException("quest-kill-count: selected attributes missing");
            const int map = 3;
            const int x = 20;
            const int y = 20;
            attrs.MapNumber = map; attrs.PositionX = x; attrs.PositionY = y;
            session.MapNumber = map;
            Assert(entity.TrySet("Map", (ushort)map) && entity.TrySet("X", (short)x)
                && entity.TrySet("Y", (short)y) && entity.TrySet("PartyNumber", -1),
                "quest-kill-count: fixture object mirrors one eligible solo killer");
            var definition = new MonsterDefinition(123, 10, 100, 0, 10,
                new Dictionary<string, int> { ["MoneyRate"] = 0 }, Name: "QuestKillCountProbe");
            long hitAt = Environment.TickCount64;
            var player = new MonsterPlayer(session.Id, session, map, x, y, attrs.Class, true,
                PveStats.Capture(entity), CharacterIdentity: attrs);
            var death = new MonsterKilled(19990, 1, map, x, y, definition.Class, definition,
                [new MonsterContribution(player, 100, hitAt)], Killer: player);
            host.SettleMonsterDeath(death);

            byte[] save = await fakeDs.ReadDevsRequestAsync(cancellation.Token, expectedHead: 0x0C,
                expectedSub: 0x30).ConfigureAwait(false);
            Assert(save.Length == QuestKillCountProtocol.SaveFrameLength
                && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(60, 4)) == 1
                && Enumerable.Range(1, 4).All(i => BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(60 + i * 4, 4)) == counts[i]),
                "quest-kill-count: real monster settlement submits increment and preserves DS-only slots 1..4");
            Assert(BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(80, 8)) == characterIndex,
                "quest-kill-count: save is keyed by selected CharacterIndex");

            // The restored count now meets the synthetic Type 4 requirement. A2 completion
            // clears the row through the production handler and must submit that updated image.
            await client.SendAsync([0xC1, 0x04, QuestProtocol.CgQuestState, 7], cancellation.Token)
                .ConfigureAwait(false);
            byte[] a2Reply = await ReadFrameByMarkerAsync(client.Stream, 0xC1, 6, 6, cancellation.Token)
                .ConfigureAwait(false);
            Assert(a2Reply.Length == 6 && a2Reply[2] == 0x86 && a2Reply[3] == 7 && a2Reply[4] == 0,
                "quest-kill-count: satisfied A2 request reaches the production completion branch");
            byte[] a2Save = await fakeDs.ReadDevsRequestAsync(cancellation.Token, expectedHead: 0x0C,
                expectedSub: 0x30).ConfigureAwait(false);
            Assert(BinaryPrimitives.ReadInt32LittleEndian(a2Save.AsSpan(36, 4)) == -1
                && BinaryPrimitives.ReadInt32LittleEndian(a2Save.AsSpan(40, 4)) == -1
                && BinaryPrimitives.ReadInt32LittleEndian(a2Save.AsSpan(60, 4)) == 0,
                "quest-kill-count: successful A2 progress clear is saved after the real kill save");
            Console.WriteLine("INTEGRATION quest-kill-count PASSED: query identity, five-slot restore, duplicate rejection, real-kill save");
        }
        finally
        {
            QuestObjectiveTable.Install(oldObjectives);
            QuestTable.Install(oldQuests);
            QuestRewardTable.Install(oldRewards);
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    private static byte[] BuildQuestReply(byte[] query, int questId, int[] monsterClasses, int[] counts)
    {
        var reply = new byte[QuestKillCountProtocol.ReplyFrameLength];
        reply[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
        reply[5] = GameProtocol.DevsConstant;
        reply[6] = QuestKillCountProtocol.QuerySubHead;
        reply[8] = QuestKillCountProtocol.Head;
        query.AsSpan(10, 13).CopyTo(reply.AsSpan(10, 13));
        query.AsSpan(24, 19).CopyTo(reply.AsSpan(24, 19));
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(44, 4), questId);
        for (int i = 0; i < QuestKillCountProtocol.GroupCount; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(48 + i * 4, 4), monsterClasses[i]);
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(68 + i * 4, 4), counts[i]);
        }
        return reply;
    }

    private static string BuildType4QuestObjectiveRow(int number, int monsterClass, int questId, int requiredClass)
    {
        int[] values = new int[QuestObjectiveTable.ColumnCount];
        values[0] = number; values[1] = 4; values[2] = monsterClass; values[3] = 1;
        values[12] = questId; values[13] = 0;
        values[QuestObjectiveTable.ClassColumnBase + 1] = requiredClass;
        return string.Join(' ', values);
    }
}
