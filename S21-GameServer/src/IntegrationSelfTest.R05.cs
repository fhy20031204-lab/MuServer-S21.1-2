using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunR05SubcodeDispatchTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // Inbound frames use the internal-code test helper, which converts to wire via ClientCodeRemap.
            await client.SendAsync([0xC1, 0x04, 0xEB, 0x01], cancellation.Token).ConfigureAwait(false);
            byte[] preAuthGuildReject = await ReadFrameByMarkerAsync(client.Stream, 0xC1, 4, 4, cancellation.Token)
                .ConfigureAwait(false);
            Assert(preAuthGuildReject.AsSpan().SequenceEqual(SeasonEventEntryProtocol.BuildMissingGuildRejectReply()),
                "EB/01 before login reaches the original missing-guild 4-byte rejection");

            // A malformed D1 without frame[3] must leave the stream/session usable.
            await client.SendAsync([0xC1, 0x03, 0xD1], cancellation.Token).ConfigureAwait(false);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token)
                .ConfigureAwait(false);
            Assert(loginReply.Length == 5 && loginReply[4] == JoinAuthProtocol.ResultSuccess,
                "truncated D1 frame does not break the client session");

            // Select a character so the server owns a player object with no guild pointer.
            byte[] select = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            await client.SendAsync(select, cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selectRequest, cancellation.Token).ConfigureAwait(false);
            byte[] selectMarker = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(selectMarker[0] == 0xC3, "character selection reaches InGame before R-05 probes");
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token)
                .ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            await client.SendAsync([0xC1, 0x04, 0xEB, 0x01], cancellation.Token).ConfigureAwait(false);
            byte[] inGameGuildReject = await ReadFrameByMarkerAsync(client.Stream, 0xC1, 4, 4, cancellation.Token)
                .ConfigureAwait(false);
            Assert(inGameGuildReject.AsSpan().SequenceEqual(SeasonEventEntryProtocol.BuildMissingGuildRejectReply()),
                "EB/01 for a logged-in character without guild object returns the original 4-byte rejection");

            await client.SendAsync([0xC1, 0x04, 0xD1, 0x00], cancellation.Token).ConfigureAwait(false);
            byte[] kanturuState = await ReadFrameByMarkerAsync(client.Stream, 0xC1, 12, 12, cancellation.Token)
                .ConfigureAwait(false);
            Assert(kanturuState.AsSpan().SequenceEqual(
                    SeasonEventEntryProtocol.BuildKanturuStateReply(SeasonEventEntryProtocol.KanturuAvailability.Closed)),
                "D1/00 returns the original 12-byte zero-state Kanturu reply");

            // The original D1 join handler is silent in state 0. Unknown D1/EB subcodes remain PacketUnk.
            byte[] probeDrop = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            await client.SendAsync([0xC1, 0x04, 0xD1, 0x01], cancellation.Token).ConfigureAwait(false);
            await client.SendAsync([0xC1, 0x04, 0xD1, 0x02], cancellation.Token).ConfigureAwait(false);
            await client.SendAsync([0xC1, 0x04, 0xEB, 0x00], cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probeReply = await ReadFrameByMarkerAsync(client.Stream, 0xC1,
                (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength, cancellation.Token)
                .ConfigureAwait(false);
            Assert(probeReply.Length == 5 && probeReply[2] == 0xCB && probeReply[4] == 0xCC,
                "D1/01 closed state is silent and D1/02 plus EB/00 are consumed before the next reply");
        }

        cancellation.Cancel();
        try { await hostTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try { await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException) { }
        }

        using var logStream = new FileStream(
            Path.Combine(logDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt"),
            FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var logReader = new StreamReader(logStream);
        string mainLog = logReader.ReadToEnd();
        Assert(mainLog.Contains("[PacketUnk][Head:0xD1][SubHead:2]", StringComparison.Ordinal)
            && mainLog.Contains("[PacketUnk][Head:0xEB][SubHead:0]", StringComparison.Ordinal),
            "unknown R-05 subcodes retain their original PacketUnk log lines");
        Console.WriteLine("INTEGRATION-TEST PASSED (R-05): valid subcodes route, closed defaults reject or stay silent, unknown subcodes log");
    }
}
