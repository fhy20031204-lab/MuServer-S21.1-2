using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunChatTestAsync(bool repairMode = false)
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string masters = Path.Combine(directory, "GameMaster.txt");
        await File.WriteAllTextAsync(masters, "\"test\" \"Hero\" 255\nend\n").ConfigureAwait(false);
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
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort, GameMasterDataPath = masters,
            ChatWaitTime = repairMode ? 1000 : 0,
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
            await client.SendAsync([0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0], cancellation.Token).ConfigureAwait(false);
            byte[] select = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(select, cancellation.Token).ConfigureAwait(false);
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            ClientSession session = GetLiveClientSession(host, index);
            GameObject entity = host.ResolveUserObject(session)!;
            byte[] speech = ChatProtocol.Build("Hero", "hello"u8);
            await client.SendAsync(speech, cancellation.Token).ConfigureAwait(false);
            byte[] echoed = await ReadFrameAsync(client.Stream, 137, cancellation.Token).ConfigureAwait(false);
            Assert(echoed.AsSpan().SequenceEqual(speech), "chat: real wire chat reaches handler and native 137B self echo");
            if (repairMode)
            {
                await client.SendAsync(speech, cancellation.Token).ConfigureAwait(false);
                await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "chat flood is suppressed").ConfigureAwait(false);
                await client.SendAsync(ChatProtocol.Build("Hero", "/setmoney Hero 10"u8), cancellation.Token).ConfigureAwait(false);
                await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "native interval gate precedes command dispatch").ConfigureAwait(false);
                await Task.Delay(1100, cancellation.Token).ConfigureAwait(false);
            }
            await client.SendAsync(ChatProtocol.Build("Spoofed", "bad"u8), cancellation.Token).ConfigureAwait(false);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "spoofed chat name is rejected").ConfigureAwait(false);
            entity.TrySet("ChatLimitTime", 1);
            await client.SendAsync(speech, cancellation.Token).ConfigureAwait(false);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "muted character cannot broadcast").ConfigureAwait(false);
            long before = session.Money;
            await client.SendAsync(ChatProtocol.Build("Hero", "/setmoney Hero 10"u8), cancellation.Token).ConfigureAwait(false);
            byte[] money = await ReadExactAsync(client.Stream, QuestProtocol.MoneyUpdateFrameLength, cancellation.Token).ConfigureAwait(false);
            Assert(money.AsSpan().SequenceEqual(QuestProtocol.BuildMoneyUpdateFrame((uint)(before + 10)))
                && session.Money == before + 10, "chat: native command dispatch precedes mute and applies authorized money command");
            entity.TrySet("ChatLimitTime", 0);
            if (repairMode)
            {
                host.Lua.GcNoticeSend(index, 2, "Lua notice");
                byte[] lua = await ReadExactAsync(client.Stream, 27, cancellation.Token).ConfigureAwait(false);
                Assert(lua[2] == 0x0D && lua[3] == 2 && lua[13] == 'L' && host.Lua.DrainOutbound().Count == 0,
                    "Lua notice reaches live socket with native type/body and no stranded queue");
                await client.SendAsync(ChatProtocol.Build("Hero", "/gmpost Hello"u8), cancellation.Token).ConfigureAwait(false);
                byte[] notice = await ReadExactAsync(client.Stream, 29, cancellation.Token).ConfigureAwait(false);
                Assert(notice[2] == 0x0D && notice[3] == 0 && notice[13] == '[', "GM local announcement broadcasts");
                await client.SendAsync(ChatProtocol.Build("Hero", "/notice World"u8), cancellation.Token).ConfigureAwait(false);
                byte[] request = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
                Assert(request[8] == 0x21 && request[25] == 'W', "GM notice enters the DS production link");
                host.OnDataServerFrame("DataServer", request);
                byte[] routed = await ReadExactAsync(client.Stream, 22, cancellation.Token).ConfigureAwait(false);
                Assert(routed[2] == 0x0D && routed[13] == 'W', "DS notice reply broadcasts with native text");
                host.OnDataServerFrame("EXDataServer", request);
                await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "wrong upstream cannot broadcast notices").ConfigureAwait(false);
                byte[] otherGroup = request.ToArray();
                BinaryPrimitives.WriteUInt16LittleEndian(otherGroup.AsSpan(10), (ushort)(config.MapServerGroup + 1));
                host.OnDataServerFrame("DataServer", otherGroup);
                await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "other map-server groups cannot broadcast here").ConfigureAwait(false);
                await client.SendAsync(ChatProtocol.Build("Hero", "/gpost Global"u8), cancellation.Token).ConfigureAwait(false);
                byte[] postRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
                Assert(postRequest[8] == 0x20 && postRequest[48] == 'H' && postRequest[59] == 'G', "global post production sender context");
                host.OnDataServerFrame("DataServer", postRequest);
                byte[] post = await ReadExactAsync(client.Stream, 248, cancellation.Token).ConfigureAwait(false);
                Assert(post[4] == '[' && post[9] == 'H', "global post consumes native display frame");
            }
            Console.WriteLine("INTEGRATION chat PASSED: wire input, self echo, spoof/mute guards, authorized GM command");
        }
        finally { cancellation.Cancel(); await hostTask.ConfigureAwait(false); }
    }
}
