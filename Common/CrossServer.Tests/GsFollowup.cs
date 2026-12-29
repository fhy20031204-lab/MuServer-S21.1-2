using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DS = MuServer.DataServer;
using GS = MuServer.GameServer;
using EX = MuServer.EXDataServer;
using JS = MuServer.JoinServer;

namespace MuServer.CrossServer.Tests;

internal static partial class Program
{
    private static async Task CheckGsFollowup(string root)
    {
        CheckShopShelfContract();
        var routes = GS.GameServerConfig.ParseMapServerRoutes("1=21;2=20");
        Check(routes[1] == 21 && routes[2] == 20, "deployment route table preserves explicit map ownership");
        bool duplicateRejected = false, missingRejected = false;
        try { GS.GameServerConfig.ParseMapServerRoutes("1=21;1=22"); } catch (InvalidDataException) { duplicateRejected = true; }
        try { new GS.GameServerConfig { MapServerRoutes = routes }.ValidateMapRoutes(); }
        catch (InvalidDataException) { missingRejected = true; }
        Check(duplicateRejected && missingRejected, "ambiguous ownership and missing endpoint fail before serving clients");
        await CheckAccountLevelContract(root);
        await CheckWhisperRelay(root);
    }

    private static void CheckShopShelfContract()
    {
        var node = new EX.ShopNode("LongHeroAB", "privateAcc", 0)
        { ShopName = "Items for sale", Status = 1, PayType = 2 };
        foreach (int slot in new[] { 2, 7 })
        {
            BinaryPrimitives.WriteInt32LittleEndian(node.Blocks[slot], slot);
            node.Blocks[slot].AsSpan(4, 25).Clear();
            BinaryPrimitives.WriteInt32LittleEndian(node.Blocks[slot].AsSpan(132), 123 + slot);
        }
        byte[] broadcast = EX.ExProtocol.BuildShopBroadcast(node, [7, 2]);
        Check(GS.GameProtocol.ReadFixedString(broadcast.AsSpan(6, 11)) == node.Name,
            "EXDS full 10-byte owner is not overwritten by state/type");
        Check(broadcast[62] == 1 && broadcast[63] == 2
            && GS.GameProtocol.ReadFixedString(broadcast.AsSpan(17, 45)) == node.ShopName,
            "EXDS state/type/title match GS native offsets");
        var cache = new GS.PersonalShopShelfCache();
        Check(cache.Apply(broadcast, 0x20), "EXDS production broadcast accepted by GS shelf cache");
        byte[] shelf = cache.BuildShelf(node.Name, "Viewer", new byte[] { 1, 2, 3, 4 });
        Check(shelf.Length == 69 + 2 * 29 && shelf[64] == 1
            && BinaryPrimitives.ReadInt32LittleEndian(shelf.AsSpan(65)) == 2
            && shelf[69] == 2 && shelf[98] == 7 && shelf[70] == 1,
            "sparse shelf sorts by slot and builds only 29-byte client item projections");
        Check(BinaryPrimitives.ReadInt32LittleEndian(shelf.AsSpan(86)) == 125
            && !Encoding.ASCII.GetString(shelf).Contains(node.Account), "price survives; no account leaked to client");
        Check(cache.Apply(EX.ExProtocol.BuildShopSlotReleased(node.Name, 2), 0x10), "native release accepted");
        shelf = cache.BuildShelf(node.Name, "Viewer", []);
        Check(shelf.Length == 98 && shelf[69] == 7, "release removes only the designated slot");
        Check(!cache.Apply(EX.ExProtocol.BuildShopSlotReleased(node.Name, 20), 0x10)
            && cache.BuildShelf(node.Name, "Viewer", []).Length == 98, "invalid release preserves other slots");
        byte[] invalid = EX.ExProtocol.BuildShopBroadcast(node, [7, 2]);
        BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(68 + 800), 7);
        Check(!cache.Apply(invalid, 0x20) && cache.BuildShelf(node.Name, "Viewer", []).Length == 98,
            "duplicate slots reject the full update atomically");
        byte[] owners = cache.BuildOwners("Viewer").Single();
        Check(owners.Length == 70 && GS.GameProtocol.ReadFixedString(owners.AsSpan(14, 11)) == node.Name,
            "client owner-list has native 56-byte owner/title projection");
        Check(cache.BuildOwners(node.Name).Single().Length == 14, "owner is excluded from their own market list");
        node.Status = 0;
        Check(cache.Apply(EX.ExProtocol.BuildShopBroadcast(node, [], 0), 0x20)
            && cache.BuildOwners("Viewer").Single().Length == 14, "closed shop is hidden without leaking stale shelf");
        Console.WriteLine("PASS GS shelf: real EXDS builder, sparse slots, title/state, client projection, atomic rejection");
    }

    private static async Task CheckAccountLevelContract(string root)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        using var log = new GS.ServerLog(Path.Combine(root, "account-level-gs"));
        int port = FreePort();
        await using var host = new GS.GameServerHost(new GS.GameServerConfig
        { ServerPort = port, JoinServerPort = ((IPEndPoint)listener.LocalEndpoint).Port,
            DataServerPort = 1, EXDataServerPort = 1, ConnectServerPort = 0 },
            new GS.GameOptions { UseTransportCipher = false, ReconnectDelayMs = 100 }, log);
        Task run = host.RunAsync(cts.Token);
        using var client = new TcpClient();
        try
        {
            using TcpClient js = await listener.AcceptTcpClientAsync(cts.Token);
            Check((await ReadC1(js.GetStream(), cts.Token)).Length == 58, "level fixture captures real GS registration");
            await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            GS.ClientSession? session = null;
            await Until(() => (session = host.ResolveSessionForSaveTest(GS.ClientListener.MinSessionSlot)) is not null, cts.Token);
            session!.AccountId = "tieracc"; session.Authenticated = true; session.Type = GS.SessionType.Player;
            session.State = GS.SessionState.InGame; session.CharacterName = "TierHero";
            host.SendAccountLevelQuery(session);
            byte[] request;
            do { request = await ReadC1(js.GetStream(), cts.Token); } while (request[2] != 5);
            Check(request.Length == 32 && BinaryPrimitives.ReadInt64LittleEndian(request.AsSpan(24)) == session.SessionToken,
                "GS sends 32B account-level query with per-connection opaque echo");
            byte[] reply = JS.JoinProtocol.BuildAccountLevelResponse((ushort)session.Id, "tieracc",
                (ulong)session.SessionToken, 3, "2099-01-01 00:00:00");
            byte[] stale = (byte[])reply.Clone(); stale[24] ^= 1;
            await js.GetStream().WriteAsync(stale, cts.Token);
            await js.GetStream().WriteAsync(reply, cts.Token);
            await Until(() => session.AccountLevel == 3, cts.Token);
            Check(session.JoinLevelQueryAt == 0 && session.AccountExpireUnixTime > 0
                && Convert.ToInt32(host.ResolveUserObject(session)!.TryGet("AccountLevel", out var tier) ? tier : null) == 3,
                "real JS builder updates tier/expiry read by GS runtime and stale echo cannot consume pending");
            host.SendAccountLevelQuery(session);
            do { request = await ReadC1(js.GetStream(), cts.Token); } while (request[2] != 5);
            reply = JS.JoinProtocol.BuildAccountLevelResponse((ushort)session.Id, "tieracc", (ulong)session.SessionToken, ushort.MaxValue, "");
            await js.GetStream().WriteAsync(reply, cts.Token);
            await Until(() => session.JoinLevelQueryAt == 0, cts.Token);
            Check(session.AccountLevel == 3, "missing-column sentinel cannot grant tier 65535");
            session.MapMoveTargetServer = 21; session.MapMoveDeadline = Environment.TickCount64 - 1;
            Check(!session.CanActInGame(), "pending transfer freezes player actions");
            await Until(() => session.IsClosing, cts.Token);
            Check(session.IsClosing, "unanswered/uncertain JS move expires and closes the source session");
            Console.WriteLine("PASS GS account level: actual GS socket, real JS builder, expiry/runtime mirror, stale echo, missing sentinel");
        }
        finally { listener.Stop(); cts.Cancel(); await run; }
    }

    private static async Task CheckWhisperRelay(string root)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var dsLog = new DS.ServerLog(Path.Combine(root, "whisper-ds"));
        await using var ds = new DS.DataServerHost(new DS.DataServerOptions
            { ListenPort = 0, CaptureOnly = false, UseControlIp = false }, dsLog,
            new SqliteFactory(Path.Combine(root, "whisper.sqlite")));
        Task dsRun = ds.RunAsync(cts.Token);
        using var gsLog = new GS.ServerLog(Path.Combine(root, "whisper-gs"));
        int firstPort = FreePort(), secondPort = FreePort();
        GS.GameServerConfig Config(int port, int code) => new()
        { ServerCode = code, ServerPort = port, DataServerPort = ds.BoundPort, JoinServerPort = 1,
            EXDataServerPort = 1, ConnectServerPort = 0 };
        var options = new GS.GameOptions { UseTransportCipher = false, ReconnectDelayMs = 100,
            PendingSaveDirectory = Path.Combine(root, "whisper-outbox") };
        await using var first = new GS.GameServerHost(Config(firstPort, 20), options, gsLog);
        await using var second = new GS.GameServerHost(Config(secondPort, 21), options, gsLog);
        Task firstRun = first.RunAsync(cts.Token), secondRun = second.RunAsync(cts.Token);
        using var senderClient = new TcpClient(); using var targetClient = new TcpClient(); using var localClient = new TcpClient();
        try
        {
            await senderClient.ConnectAsync(IPAddress.Loopback, firstPort, cts.Token);
            await targetClient.ConnectAsync(IPAddress.Loopback, secondPort, cts.Token);
            GS.ClientSession? sender = null, target = null;
            await Until(() => (sender = first.ResolveSessionForSaveTest(GS.ClientListener.MinSessionSlot)) is not null
                && (target = second.ResolveSessionForSaveTest(GS.ClientListener.MinSessionSlot)) is not null, cts.Token);
            static void Bootstrap(GS.ClientSession session, string account, string name)
            {
                session.AccountId = account; session.CharacterName = name; session.Authenticated = true;
                session.Type = GS.SessionType.Player; session.State = GS.SessionState.InGame;
                // Isolate a chat-only fixture from periodic monster/viewport packets.
                session.MapNumber = ushort.MaxValue;
                session.Attributes = new GS.CharacterAttributes { MapNumber = ushort.MaxValue };
            }
            Bootstrap(sender!, "senderacc", "Sender"); Bootstrap(target!, "targetacc", "Target");
            await Until(() =>
            {
                first.SendWhisperDirectory(sender!, true); second.SendWhisperDirectory(target!, true);
                return DS.Handlers.COfflineDataMapHandler.OfflineMap.ContainsKey("Target")
                    && DS.Handlers.COfflineDataMapHandler.OfflineMap.ContainsKey("Sender");
            }, cts.Token);
            byte[] message = GS.WhisperProtocol.BuildClient("Target", "cross-server"u8);
            await senderClient.GetStream().WriteAsync(global::ClientCodeRemap.ToWireFrame(message), cts.Token);
            byte[] received = await ReadC1(targetClient.GetStream(), cts.Token);
            Check(received.AsSpan().SequenceEqual(GS.WhisperProtocol.BuildClient("Sender", "cross-server"u8)),
                "GS20 actual client -> DS72 directory -> DS73 directed to GS21 -> actual target client");
            Check(first.UnhandledDataReplies == 1 && second.UnhandledDataReplies == 1,
                "whisper replies are consumed on both GS links");
            // Same numeric slot on two GS must route by the DS server code and opaque identity.
            Check(sender!.Id == target!.Id, "relay fixture exercises identical per-GS session indexes");
            byte[] directed = GS.GameProtocol.BuildDevsFrame(0x73, 0x00, new byte[110]);
            BinaryPrimitives.WriteUInt16LittleEndian(directed.AsSpan(10), (ushort)target.Id);
            GS.GameProtocol.WriteFixedString(directed.AsSpan(12, 11), target.AccountId!);
            BinaryPrimitives.WriteInt64LittleEndian(directed.AsSpan(24), target.SessionToken + 1);
            GS.GameProtocol.WriteFixedString(directed.AsSpan(32, 11), "Target");
            GS.GameProtocol.WriteFixedString(directed.AsSpan(43, 11), "Sender");
            "stale"u8.CopyTo(directed.AsSpan(54));
            second.OnDataServerFrame("DataServer", directed);
            BinaryPrimitives.WriteInt64LittleEndian(directed.AsSpan(24), target.SessionToken);
            static void BlockSender(GS.GameObject player, bool enabled)
            {
                var entry = player.Shadow(GS.GmCommandHandlers.BlockedChatListOffset);
                GS.GameProtocol.WriteFixedString(entry[..11], "Sender"); entry[11] = enabled ? (byte)1 : (byte)0;
            }
            BlockSender(second.ResolveUserObject(target)!, true);
            second.OnDataServerFrame("DataServer", directed);
            BlockSender(second.ResolveUserObject(target)!, false);
            first.ResolveUserObject(sender)!.TrySet("ChatLimitTime", 1);
            first.OnClientFrameReceived(sender, global::ClientCodeRemap.ToWireFrame(message));
            first.ResolveUserObject(sender)!.TrySet("ChatLimitTime", 0);
            await senderClient.GetStream().WriteAsync(global::ClientCodeRemap.ToWireFrame(
                GS.WhisperProtocol.BuildClient("Target", "after-guards"u8)), cts.Token);
            received = await ReadC1(targetClient.GetStream(), cts.Token);
            Check(received.AsSpan().SequenceEqual(GS.WhisperProtocol.BuildClient("Sender", "after-guards"u8)),
                "stale identity, blocked sender and muted source emit no message before the next valid delivery");
            await senderClient.GetStream().WriteAsync(global::ClientCodeRemap.ToWireFrame(
                GS.WhisperProtocol.BuildClient("Missing", "hello"u8)), cts.Token);
            received = await ReadC1(senderClient.GetStream(), cts.Token);
            Check(received.AsSpan().SequenceEqual(new byte[] { 0xC1, 4, 0x0C, 0 }), "directory miss returns native failure");
            await localClient.ConnectAsync(IPAddress.Loopback, firstPort, cts.Token);
            GS.ClientSession? local = null;
            await Until(() => (local = first.SessionIdsForLinkTest().Select(first.ResolveSessionForLinkTest)
                .FirstOrDefault(s => s is not null && s.Id != sender.Id)) is not null, cts.Token);
            Bootstrap(local!, "localacc", "Local");
            await senderClient.GetStream().WriteAsync(global::ClientCodeRemap.ToWireFrame(
                GS.WhisperProtocol.BuildClient("Local", "same-server"u8)), cts.Token);
            received = await ReadC1(localClient.GetStream(), cts.Token);
            Check(received.AsSpan().SequenceEqual(GS.WhisperProtocol.BuildClient("Sender", "same-server"u8)),
                "same-GS delivery uses native whisper frame");
            targetClient.Dispose();
            await Until(() => !DS.Handlers.COfflineDataMapHandler.OfflineMap.ContainsKey("Target"), cts.Token);
            Console.WriteLine("PASS GS whisper: two real GS hosts and real DS, same slot, remote/local, miss, disconnect directory removal");
        }
        finally { cts.Cancel(); await Task.WhenAll(firstRun, secondRun, dsRun); }
    }

    private static async Task<byte[]> ReadC1(NetworkStream stream, CancellationToken token)
    {
        var header = new byte[2]; await stream.ReadExactlyAsync(header, token);
        if (header[0] != 0xC1 || header[1] < 3) throw new InvalidDataException($"expected C1 test frame, got {Convert.ToHexString(header)}");
        var packet = new byte[header[1]]; header.CopyTo(packet, 0);
        await stream.ReadExactlyAsync(packet.AsMemory(2), token); return packet;
    }
}
