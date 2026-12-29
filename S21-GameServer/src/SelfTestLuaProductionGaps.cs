using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>Socket-level checks for Lua FE ingress, notice/send packet egress and a guarded production hook.</summary>
internal static class SelfTestLuaProductionGaps
{
    internal static async Task<int> RunAsync()
    {
        string logPath = Path.Combine(Path.GetTempPath(), "gs_lua_production_" + Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(logPath);
        var config = new GameServerConfig { ServerName = "LuaProductionGaps", ServerCode = 20 };
        var options = new GameOptions { UseTransportCipher = false };
        await using var host = new GameServerHost(config, options, log);
        var listener = new ClientListener(config, log, new HeadCensus(), useTransportCipher: false);

        var tcpListener = new TcpListener(IPAddress.Loopback, 0);
        tcpListener.Start();
        using var client = new TcpClient();
        Task connect = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)tcpListener.LocalEndpoint).Port);
        TcpClient serverClient = await tcpListener.AcceptTcpClientAsync().ConfigureAwait(false);
        await connect.ConfigureAwait(false);
        tcpListener.Stop();

        var session = new ClientSession(23001, serverClient)
        {
            State = SessionState.InGame,
            Type = SessionType.Player,
            Attributes = new CharacterAttributes(),
            UseTransportCipher = false,
        };
        if (!listener.InjectSessionForTest(session.Id, session))
            throw new InvalidOperationException("lua production: could not install socket session");

        host.Lua.PacketSend = host.CreateLuaPacketSender(listener);
        host.Lua.NoticeSend = host.CreateLuaNoticeSender(listener);

        int entryCalls = 0;
        host.Lua.RegisterHandler(LuaHook.CharacterEntry, args =>
        {
            if (args.Length != 1 || Convert.ToInt32(args.Span[0]) != session.Id)
                throw new InvalidOperationException("lua production: CharacterEntry args mismatch");
            entryCalls++;
            return 0;
        });
        session.State = SessionState.LoggedIn;
        _ = host.DispatchCharacterEntryHook(session);
        session.State = SessionState.InGame;
        _ = host.DispatchCharacterEntryHook(session);
        if (entryCalls != 1 || host.LuaHookDispatchCount(LuaHook.CharacterEntry) != 1)
            throw new InvalidOperationException("lua production: failed entry must not dispatch and success dispatches once");

        int packetCalls = 0;
        host.Lua.RegisterHandler(LuaHook.PacketRecv, args =>
        {
            if (args.Length != 3 || Convert.ToInt32(args.Span[0]) != session.Id
                || Convert.ToInt32(args.Span[1]) != 0x1234
                || args.Span[2] is not LuaPacket packet || !packet.ToArray().AsSpan().SequenceEqual(new byte[] { 0xA5, 0x5A }))
                throw new InvalidOperationException("lua production: FE packet hook args mismatch");
            packetCalls++;
            return 0;
        });
        byte[] inbound = [0xC2, 0x00, 0x08, 0xFE, 0x12, 0x34, 0xA5, 0x5A];
        if (!ScriptPacketChannel.TryParse(inbound, out ScriptPacketRequest request))
            throw new InvalidOperationException("lua production: valid C2/FE packet rejected");
        _ = host.Lua.OnScriptPacketReceived(session.Id, session.Id, request);
        if (ScriptPacketChannel.TryParse(inbound.AsSpan(0, 5), out _ ) || packetCalls != 1)
            throw new InvalidOperationException("lua production: malformed FE packet dispatched or valid packet duplicated");

        var packetOut = new LuaPacket();
        packetOut.WriteByte(0xA5);
        packetOut.WriteByte(0x5A);
        host.Lua.SendPacket(session.Id, 0x1234, packetOut);
        byte[] expectedSend = [0xC2, 0x00, 0x08, 0xFE, 0x12, 0x34, 0xA5, 0x5A];
        using var socketTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        byte[] actualSend = await ReadExactAsync(client.GetStream(), expectedSend.Length, socketTimeout.Token).ConfigureAwait(false);
        if (!actualSend.AsSpan().SequenceEqual(expectedSend))
            throw new InvalidOperationException($"lua production: SendPacket wire mismatch ({Convert.ToHexString(actualSend)})");

        host.Lua.GcNoticeSend(session.Id, 1, "socket notice");
        byte[] expectedNotice = LuaBridgeHost.BuildNoticePayload(1, "socket notice");
        byte[] actualNotice = await ReadExactAsync(client.GetStream(), expectedNotice.Length, socketTimeout.Token).ConfigureAwait(false);
        if (!actualNotice.AsSpan().SequenceEqual(expectedNotice))
            throw new InvalidOperationException("lua production: GCNoticeSend did not reach the client socket");

        bool badHeadRejected = false, oversizedRejected = false;
        try { _ = LuaBridgeHost.BuildSendPacketFrame(0x10000, [0x01]); }
        catch (ArgumentOutOfRangeException) { badHeadRejected = true; }
        try { _ = LuaBridgeHost.BuildSendPacketFrame(0x1234, new byte[ushort.MaxValue - 5]); }
        catch (ArgumentOutOfRangeException) { oversizedRejected = true; }
        if (!badHeadRejected || !oversizedRejected)
            throw new InvalidOperationException("lua production: invalid SendPacket head/length was not rejected");

        await listener.DisposeAsync().ConfigureAwait(false);
        return 4;
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int length, CancellationToken cancellationToken)
    {
        var bytes = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int read = await stream.ReadAsync(bytes.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("lua production: socket closed before full frame");
            offset += read;
        }
        return bytes;
    }
}
