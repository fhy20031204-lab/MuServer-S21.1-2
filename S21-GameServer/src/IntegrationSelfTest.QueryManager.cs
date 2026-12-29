using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// Real upstream and client socket regression for DS 0x28/09 and /0A targeted notifications.
    /// The test exercises the public DS receive entry after a real login/character-select roundtrip.
    /// </summary>
    internal static async Task RunQueryManagerDataServerLinkTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        var exListener = new TcpListener(IPAddress.Loopback, 0); exListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = new FakeExDataServerCapture(exListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());

        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);

        FakeClient? client = null;
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort sessionId, ClientSession session) = await LoginAndSelectAsync(
                host, client, "query_account", "QueryName", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);

            long unhandledBefore = host.UnhandledDataReplies;
            byte[] notify = BuildQueryManagerNotify(QueryManagerDataServerProtocol.Notify, session, result: 1);
            await fakeDs.SendRawReplyAsync(notify, cancellation.Token).ConfigureAwait(false);
            byte[] notifyAck = await ReadExactAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            Assert(notifyAck.AsSpan().SequenceEqual(QueryManagerDataServerProtocol.BuildClientReply(0x09, 1)),
                $"0x28/09 DS push → C1 08 ED 09 + result=1 ({Convert.ToHexString(notifyAck)})");

            byte[] master = BuildQueryManagerNotify(QueryManagerDataServerProtocol.NotifyMaster, session, result: 0);
            await fakeDs.SendRawReplyAsync(master, cancellation.Token).ConfigureAwait(false);
            byte[] masterAck = await ReadExactAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            Assert(masterAck.AsSpan().SequenceEqual(QueryManagerDataServerProtocol.BuildClientReply(0x0A, 0)),
                $"0x28/0A DS push → C1 08 ED 10 + result=0 ({Convert.ToHexString(masterAck)})");
            Assert(host.UnhandledDataReplies == unhandledBefore,
                "0x28/09 and /0A are consumed before the unsupported DataReply census");

            byte[] unknownSub = BuildQueryManagerNotify(0x11, session, result: 0);
            await fakeDs.SendRawReplyAsync(unknownSub, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.UnhandledDataReplies == unhandledBefore + 1, cancellation.Token).ConfigureAwait(false);
            Assert(client.Stream.DataAvailable == false && host.UnhandledDataReplies == unhandledBefore + 1,
                "unknown 0x28 sub remains unsupported and emits no client frame");

            Console.WriteLine("INTEGRATION-TEST PASSED: DS 0x28/09 and /0A targeted notifications validate session identity and return ED/09 + ED/10 client frames over TCP.");
        }
        finally
        {
            if (client is not null) { await client.DisposeAsync().ConfigureAwait(false); }
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    private static byte[] BuildQueryManagerNotify(byte sub, ClientSession session, int result)
    {
        int length = sub == QueryManagerDataServerProtocol.Notify
            ? QueryManagerDataServerProtocol.NotifyFrameLength
            : QueryManagerDataServerProtocol.NotifyMasterFrameLength;
        byte[] frame = new byte[length];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), length);
        frame[5] = GameProtocol.DevsConstant;
        frame[6] = sub;
        frame[8] = QueryManagerDataServerProtocol.Head;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10, 2), checked((ushort)session.Id));
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), session.AccountId ?? string.Empty);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), session.SessionToken);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44, 4), result);
        if (sub == QueryManagerDataServerProtocol.Notify)
        {
            for (int i = 48; i < 57; i++) frame[i] = checked((byte)(0xA0 + i - 48));
        }
        return frame;
    }
}
