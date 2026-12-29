using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunItemSerialTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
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
            ServerPort = port, DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] login = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort index = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4));
            await fakeJoin.SendReplyAsync(index, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync([0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0],
                cancellation.Token).ConfigureAwait(false);
            byte[] select = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(select, cancellation.Token).ConfigureAwait(false);
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            ClientSession session = GetLiveClientSession(host, index);
            GameObject entity = host.ResolveUserObject(session)!;
            int map = session.MapNumber, x = session.Attributes!.PositionX, y = session.Attributes.PositionY;
            // Find a legal nearby ground tile in the deployed terrain.
            if (!MapCollisionTables.IsItemDropAllowed(map, x, y))
            {
                int legal = Enumerable.Range(0, 256 * 256).First(i => MapCollisionTables.IsItemDropAllowed(map, i % 256, i / 256));
                x = legal % 256; y = legal / 256;
            }
            var quest = new QuestObjectiveHooks.QuestItemDropRequest(7191, 0, 0, 0, 0, 0, map, x, y, 0, 0);
            entity.TrySet("QuestItemDropIndex", 7191);
            Assert(host.RequestQuestItemDrop(session, entity, quest, unchecked((uint)Environment.TickCount64)),
                "item-serial: live GS submits quest item create to DS");
            byte[] request = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(request.Length == 80 && request[8] == 7 && request[74] == 22,
                "item-serial: real DS TCP peer receives native 80B 07 request");
            byte[] reply = SelfTestItemSerial.BuildDsReply(request, 0xA1B2C3D4);
            byte[] wrong = reply.ToArray(); wrong[24]++;
            await fakeDs.SendRawReplyAsync(wrong, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(50, cancellation.Token).ConfigureAwait(false);
            MapGroundItems ground = host.GroundFor(map);
            Assert(!Enumerable.Range(0, 300).Any(i => ground.Record(i).Serial == 0xA1B2C3D4),
                "item-serial: stale token does not create an item");
            await fakeDs.SendRawReplyAsync(reply, cancellation.Token).ConfigureAwait(false);
            int slot = -1;
            for (int tries = 0; tries < 200 && slot < 0; tries++)
            {
                slot = Enumerable.Range(0, 300).FirstOrDefault(i => ground.Record(i).Serial == 0xA1B2C3D4, -1);
                if (slot < 0) { await Task.Delay(10, cancellation.Token).ConfigureAwait(false); }
            }
            Assert(slot >= 0 && ground.Record(slot).ItemIndex == 7191
                && ground.Meta(slot).OwnerIndex == index, "item-serial: DS serial becomes one owned ground quest item");
            await fakeDs.SendRawReplyAsync(reply, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(50, cancellation.Token).ConfigureAwait(false);
            Assert(Enumerable.Range(0, 300).Count(i => ground.Record(i).Serial == 0xA1B2C3D4) == 1,
                "item-serial: duplicate DS response cannot duplicate the ground item");
            ground.Tick(unchecked((uint)Environment.TickCount64)); // landing -> playing
            ground.Tick(ground.Meta(slot).ExpireAtMs + 1);
            Assert(MonsterProtocol.Read(entity, "QuestItemDropIndex") == -1,
                "item-serial: production owner callback clears expired quest item reference");
            Console.WriteLine("INTEGRATION item-serial PASSED: GS -> DS TCP -> owned ground item, stale/replay rejection, owner expiry");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }
}
