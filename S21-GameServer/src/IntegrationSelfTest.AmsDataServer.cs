using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunAmsDataServerSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.AmsGsTests", Guid.NewGuid().ToString("N"));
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
            byte[] read = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0xF8, 0);
            Assert(read.Length == 28 && BinaryPrimitives.ReadInt32LittleEndian(read.AsSpan(24, 4)) == slot
                && read.AsSpan(10, 11).SequenceEqual(AmsDataServerProtocol.BuildReadRequest("test", slot).AsSpan(10, 11)),
                "AMS selection produces native account query and slot echo");

            byte[] response = new byte[272]; FillDevs(response, 0xF8, 0, 0);
            BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(12, 4), slot);
            for (int i = 0; i < 255; ++i) response[17 + i] = (byte)(i * 19 + 5);
            byte[] truncated = response[..271];
            BinaryPrimitives.WriteInt32LittleEndian(truncated.AsSpan(1, 4), truncated.Length);
            await fakeDs.SendRawReplyAsync(truncated, cancellation.Token);
            byte[] wrongSlot = (byte[])response.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(wrongSlot.AsSpan(12, 4), slot + 1);
            await fakeDs.SendRawReplyAsync(wrongSlot, cancellation.Token);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "AMS rejects short and wrong-slot replies");
            session.DieRegen = 1; // Native AMS reply/save have no death gate.
            await fakeDs.SendRawReplyAsync(response, cancellation.Token);
            byte[] clientReply = await ReadExactAsync(client.Stream, 261, cancellation.Token);
            Assert(clientReply.AsSpan(0, 4).SequenceEqual(new byte[] { 0xC2, 1, 5, 0xFD })
                && clientReply.Length == 261 && clientReply[4] == 0
                && clientReply.AsSpan(5, 255).SequenceEqual(response.AsSpan(17, 255)) && clientReply[260] == 0,
                "AMS reply projects complete 255-byte data window to native C2 01 05 FD");
            await fakeDs.SendRawReplyAsync(response, cancellation.Token);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "AMS duplicate reply consumes no second pending query");

            byte[] save = new byte[259]; save[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(save.AsSpan(1, 2), 259);
            save[3] = ClientCodeRemap.ToWire(0xFD);
            response.AsSpan(17, 255).CopyTo(save.AsSpan(4));
            await client.SendWireAsync(save, cancellation.Token);
            byte[] write = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0xF8, 1);
            Assert(write.Length == 276 && write.AsSpan(21, 255).SequenceEqual(response.AsSpan(17, 255))
                && write.AsSpan(10, 11).SequenceEqual(read.AsSpan(10, 11)),
                "real long C2 CG FD produces F8/01 preserving every byte and server account identity");
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "AMS save is write-only");
            session.DieRegen = 0;
            Console.WriteLine("INTEGRATION AMS DS PASSED: selection query, reply identity/length/duplicate guards, native long-C2 save");
        }
        finally { cancellation.Cancel(); await hostTask; }
    }
}
