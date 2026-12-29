using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunGuildChatSocketTestAsync()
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
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            GameMasterDataPath = masters, ChatWaitTime = 0,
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
            // Character entry queues the native E0/E9 union-list query before user chat.
            byte[] unionListQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, includeChatQueries: true).ConfigureAwait(false);
            Assert(unionListQuery.Length == 40 && unionListQuery[8] == 0xE9,
                "character entry's existing 0xE9/00 block-list query is drained before chat production assertions");

            ClientSession session = GetLiveClientSession(host, index);
            byte[]? gensQuery = null;
            for (int i = 0; i < 4 && gensQuery is null; i++)
            {
                byte[] queued = await fakeDs.ReadDevsRequestAsync(cancellation.Token, includeChatQueries: true).ConfigureAwait(false);
                if (queued.Length == GensFamilyProtocol.FrameLength && queued[6] == 0x02 && queued[8] == 0x11)
                    gensQuery = queued;
            }
            Assert(gensQuery is not null && BinaryPrimitives.ReadInt64LittleEndian(gensQuery.AsSpan(48, 8)) == 1
                && BinaryPrimitives.ReadInt64LittleEndian(gensQuery.AsSpan(24, 8)) == session.SessionToken,
                "successful character select loads Family using its DS CharacterIndex and current session token");
            byte[] gensReply = new byte[GensFamilyProtocol.FrameLength];
            gensReply[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(gensReply.AsSpan(1, 4), gensReply.Length);
            gensReply[5] = 0xF9; gensReply[6] = 0x02; gensReply[8] = 0x11;
            gensQuery!.AsSpan(10, 13).CopyTo(gensReply.AsSpan(10, 13));
            gensQuery.AsSpan(24, 19).CopyTo(gensReply.AsSpan(24, 19));
            gensReply[43] = 0; gensReply[44] = 2;
            host.OnDataServerFrame("DataServer", gensReply);

            GameObject entity = host.ResolveUserObject(session)!;
            Assert(entity.TryGet("GensFamily", out object? familyValue) && familyValue is int family && family == 2,
                "Family is populated from a valid DS 0x11/02 reply, without test-only GameObject injection");
            byte[] gens = ChatProtocol.Build("Hero", "$family"u8);
            await client.SendAsync(gens, cancellation.Token).ConfigureAwait(false);
            byte[] gensEcho = await ReadFrameAsync(client.Stream, ChatProtocol.FrameLength, cancellation.Token).ConfigureAwait(false);
            Assert(gensEcho.AsSpan().SequenceEqual(gens), "$ chat scans same-family recipients and echoes exactly once to the real sender session");

            var guild = new GuildEntry { Number = 321, Union = 321, Name = "GuildA", MasterName = "Hero", Members = ["Hero"] };
            host.Guilds.UpsertGuild(guild);
            host.Guilds.Enabled = true;
            host.Guilds.BindPlayer(index, guild.Number);
            byte[] guildInput = ChatProtocol.Build("Hero", "@guild"u8);
            await client.SendAsync(guildInput, cancellation.Token).ConfigureAwait(false);
            byte[] guildRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            byte[] expectedGuildRequest = GuildChatProtocol.BuildRelay(0x50, guild.Number, "Hero", "@guild"u8);
            Assert(guildRequest.AsSpan().SequenceEqual(expectedGuildRequest),
                $"real client @ input submits the exact DS 0xE0/0x50 relay and does not locally echo early (got {Convert.ToHexString(guildRequest)} expected {Convert.ToHexString(expectedGuildRequest)})");
            host.OnDataServerFrame("DataServer", guildRequest);
            byte[] guildEcho = await ReadFrameAsync(client.Stream, ChatProtocol.FrameLength, cancellation.Token).ConfigureAwait(false);
            Assert(guildEcho.AsSpan().SequenceEqual(guildInput), "DS @ relay return reaches the guild member including origin once");

            byte[] unionInput = ChatProtocol.Build("Hero", "@@union"u8);
            await client.SendAsync(unionInput, cancellation.Token).ConfigureAwait(false);
            byte[] unionRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(unionRequest.AsSpan().SequenceEqual(GuildChatProtocol.BuildRelay(0x51, guild.Union, "Hero", "@@union"u8)),
                "real client @@ input submits the DS 0xE0/0x51 union relay");
            host.OnDataServerFrame("DataServer", unionRequest);
            byte[] unionEcho = await ReadFrameAsync(client.Stream, ChatProtocol.FrameLength, cancellation.Token).ConfigureAwait(false);
            Assert(unionEcho.AsSpan().SequenceEqual(unionInput), "DS @@ relay return reaches the matching union member");

            byte[] noticeInput = ChatProtocol.Build("Hero", "@>Notice"u8);
            await client.SendAsync(noticeInput, cancellation.Token).ConfigureAwait(false);
            byte[] noticeRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(noticeRequest.AsSpan().SequenceEqual(GuildChatProtocol.BuildNotice(guild.Name, "Notice"u8)),
                "guild master @> submits the DS 0xE0/0x38 79B Guild Notice update");
            host.OnDataServerFrame("DataServer", noticeRequest);
            byte[] noticeEcho = await ReadFrameAsync(client.Stream, 23, cancellation.Token).ConfigureAwait(false);
            Assert(noticeEcho[0] == 0xC1 && noticeEcho[1] == 23 && noticeEcho[2] == 0x0D
                && noticeEcho[3] == 2 && noticeEcho.AsSpan(13, 6).SequenceEqual("Notice"u8)
                && guild.Notice == "Notice", "native DS guild notice updates cache and delivers type2 0D notification");

            guild.MasterName = "Other";
            await client.SendAsync(ChatProtocol.Build("Hero", "@>denied"u8), cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(ChatProtocol.Build("Hero", "@after-denial"u8), cancellation.Token).ConfigureAwait(false);
            byte[] afterDenial = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(afterDenial[7] == 0x50 && afterDenial[27] == '@',
                "non-master notice never enters DS; following normal guild message remains ordered");
            host.OnDataServerFrame("DataServer", afterDenial);
            _ = await ReadExactAsync(client.Stream, 137, cancellation.Token).ConfigureAwait(false);
            guild.MasterName = "Hero";

            Console.WriteLine("INTEGRATION guild-chat-socket PASSED: real client $ / @ / @@ / @> production, DS returns, one sender echo");
        }
        finally { cancellation.Cancel(); await hostTask.ConfigureAwait(false); }
    }
}
