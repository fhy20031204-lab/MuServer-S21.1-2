using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunChatDataServerSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "GameMaster.txt"), "\"test\" \"Hero\" 255\nend\n").ConfigureAwait(false);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync()); _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port, DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            GameMasterDataPath = Path.Combine(directory, "GameMaster.txt"),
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
            ushort slot = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4));
            await fakeJoin.SendReplyAsync(slot, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync([0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0], cancellation.Token).ConfigureAwait(false);
            byte[] select = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(select, cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            byte[] e9Read = await fakeDs.ReadDevsRequestAsync(cancellation.Token, includeChatQueries: true, expectedHead: 0xE9, expectedSub: 0x00).ConfigureAwait(false);
            byte[] fd22Read = await fakeDs.ReadDevsRequestAsync(cancellation.Token, includeChatQueries: true, expectedHead: 0xFD, expectedSub: 0x22).ConfigureAwait(false);
            Assert(e9Read.Length == 40 && e9Read[8] == 0xE9 && e9Read[6] == 0
                && BinaryPrimitives.ReadInt64LittleEndian(e9Read.AsSpan(32)) == 1, "chatds: selection emits E9/00 with select CharacterIndex");
            Assert(fd22Read.Length == 28 && fd22Read[8] == 0xFD && fd22Read[6] == 0x22, "chatds: selection emits FD/22 read request");

            byte[] e9Reply = new byte[40];
            FillDevs(e9Reply, 0xE9, 0, 0);
            BinaryPrimitives.WriteInt32LittleEndian(e9Reply.AsSpan(12), slot);
            e9Reply[27] = 1; e9Reply[28] = 3;
            "Blocked"u8.CopyTo(e9Reply.AsSpan(29));
            await fakeDs.SendRawReplyAsync(e9Reply, cancellation.Token).ConfigureAwait(false);
            byte[] blockList = await ReadExactAsync(client.Stream, 21, cancellation.Token).ConfigureAwait(false);
            Assert(blockList.Length == 21 && blockList[3] == 0x6E && blockList[5] == 0 && blockList[7] == 1
                && blockList[8] == 1 && blockList[9] == 3 && blockList[10] == 'B', "chatds: E9/00 reply projects stored 20x13 list to GC 6E");

            byte[] fdReply = new byte[320];
            FillDevs(fdReply, 0xFD, 0x22, 0);
            BinaryPrimitives.WriteInt32LittleEndian(fdReply.AsSpan(12), slot);
            fdReply[16] = 1; fdReply[17] = 0x5A;
            await fakeDs.SendRawReplyAsync(fdReply, cancellation.Token).ConfigureAwait(false);
            byte[] fdClient = await ReadExactAsync(client.Stream, 307, cancellation.Token).ConfigureAwait(false);
            Assert(fdClient[3] == 0xFD && fdClient[4] == 0x20 && fdClient[5] == 1 && fdClient[7] == 0x5A,
                "chatds: FD/22 reply updates cache/status and emits native FD/20 C2 frame");

            byte[] add = [0xC1, 15, 0x6E, 0x01, (byte)'N', (byte)'e', (byte)'w', 0, 0, 0, 0, 0, 0, 0, 0];
            await client.SendAsync(add, cancellation.Token).ConfigureAwait(false);
            byte[] addReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token, includeChatQueries: true, expectedHead: 0xE9, expectedSub: 0x01).ConfigureAwait(false);
            Assert(addReq.Length == 48 && addReq[8] == 0xE9 && addReq[6] == 1 && addReq[21] == 0
                && addReq[22] == 'N' && BinaryPrimitives.ReadInt64LittleEndian(addReq.AsSpan(40)) == 1,
                "chatds: CG 6E/01 produces native E9/01 insert with index");
            byte[] afterAdd = await ReadExactAsync(client.Stream, 34, cancellation.Token).ConfigureAwait(false);
            Assert(afterAdd[7] == 2 && afterAdd[8] == 1 && afterAdd[10] == 'N'
                && afterAdd[21] == 1 && afterAdd[22] == 3 && afterAdd[23] == 'B', "chatds: add returns GC list with native add-success status");

            await client.SendAsync([0xC1, 5, 0x6E, 0x02, 0], cancellation.Token).ConfigureAwait(false);
            byte[] delReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token, includeChatQueries: true, expectedHead: 0xE9, expectedSub: 0x02).ConfigureAwait(false);
            Assert(delReq.Length == 32 && delReq[8] == 0xE9 && delReq[6] == 2 && delReq[21] == 0,
                "chatds: CG 6E/02 produces native E9/02 delete");
            byte[] afterDelete = await ReadExactAsync(client.Stream, 21, cancellation.Token).ConfigureAwait(false);
            Assert(afterDelete[5] == 1 && afterDelete[7] == 1 && afterDelete[9] == 3,
                "delete result retains the other stored block row");

            ClientSession session = GetLiveClientSession(host, slot);
            GameObject go = host.ResolveUserObject(session)!;
            await fakeDs.SendRawReplyAsync(BuildBanReply(0x08, slot, 37), cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => go.TryGet("BanChatTime", out object? value) && Convert.ToUInt32(value) > 0,
                cancellation.Token).ConfigureAwait(false);
            Assert(go.TryGet("BanChatTime", out object? ban) && Convert.ToUInt32(ban) > 0, "chatds: live-slot FD/08 push writes ban timer");
            await fakeDs.SendRawReplyAsync(BuildBanReply(0x09, slot, 41), cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => go.TryGet("BanPostTime", out object? value) && Convert.ToUInt32(value) > 0,
                cancellation.Token).ConfigureAwait(false);
            Assert(go.TryGet("BanPostTime", out object? postBan) && Convert.ToUInt32(postBan) > 0, "chatds: live-slot FD/09 push writes post timer");
            await fakeDs.SendRawReplyAsync(BuildBanReply(0x08, (ushort)(slot + 1), 99), cancellation.Token).ConfigureAwait(false);
            byte[] shortBan = BuildBanReply(0x08, slot, 12)[..19];
            BinaryPrimitives.WriteInt32LittleEndian(shortBan.AsSpan(1), shortBan.Length);
            await fakeDs.SendRawReplyAsync(shortBan, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(go.TryGet("BanChatTime", out object? afterBad) && Convert.ToUInt32(afterBad) <= 37,
                "chatds: forged slot and truncated FD/08 do not overwrite live timer");
            await client.SendAsync(ChatProtocol.Build("Hero", "blocked by ban"u8), cancellation.Token).ConfigureAwait(false);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "DS ban suppresses real chat input").ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(BuildBanReply(0x08, slot, 1), cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => go.TryGet("BanChatTime", out object? remaining) && Convert.ToUInt32(remaining) == 1,
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(1100, cancellation.Token).ConfigureAwait(false);
            byte[] expiredSpeech = ChatProtocol.Build("Hero", "ban expired"u8);
            await client.SendAsync(expiredSpeech, cancellation.Token).ConfigureAwait(false);
            byte[] expiredEcho = await ReadExactAsync(client.Stream, 137, cancellation.Token).ConfigureAwait(false);
            Assert(expiredEcho.AsSpan().SequenceEqual(expiredSpeech)
                && go.TryGet("BanChatTime", out object? expiredBan) && Convert.ToUInt32(expiredBan) == 0,
                "monotonic ban expiry reopens the real chat path");
            Console.WriteLine("INTEGRATION chat-ds PASSED: E9/FD production socket handlers, CG 6E add/delete, FD timer identity/truncation guards");
        }
        finally { cancellation.Cancel(); await hostTask.ConfigureAwait(false); }
    }

    private static void FillDevs(Span<byte> frame, byte head, byte sub, byte sub2)
    {
        frame.Clear(); frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.Slice(1, 4), frame.Length);
        frame[5] = 0xF9; frame[6] = sub; frame[7] = sub2; frame[8] = head;
    }

    private static byte[] BuildBanReply(byte sub, ushort slot, int seconds)
    {
        byte[] frame = new byte[20]; FillDevs(frame, 0xFD, sub, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), slot);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12), seconds);
        return frame;
    }
}
