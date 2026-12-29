using MuServer.Protocol;

namespace MuServer.ChatServer;

internal sealed class PacketInspector(ServerLog log)
{
    public ValueTask InspectAsync(ClientSession session, MuPacketFrame frame)
    {
        switch (frame.HeadCode)
        {
            case 0x00:
                InspectJoin(session, frame);
                break;
            case 0x04:
                InspectChat(session, frame);
                break;
            case 0x05:
                session.LastKeepAliveUtc = DateTime.UtcNow;
                log.Packet($"[KeepAlive] client={session.Id} name={session.RequestedName ?? "?"}");
                break;
            default:
                log.Warn($"[Unknown] client={session.Id} head=0x{frame.HeadCode:X2} size={frame.Size}");
                break;
        }

        return ValueTask.CompletedTask;
    }

    private void InspectJoin(ClientSession session, MuPacketFrame frame)
    {
        byte[] raw = frame.Raw;
        if (raw.Length < 16)
        {
            log.Warn($"[Join] client={session.Id} truncated size={raw.Length}");
            return;
        }

        if (!ChatProtocol.TryReadAuthentication(frame, out ushort room, out uint token))
        {
            log.Warn($"[Join] client={session.Id} invalid authentication token");
            return;
        }

        string authText = token.ToString();
        session.RequestedRoom = room;
        session.RequestedName = "<capture>";
        log.Info($"[Join observed] client={session.Id} room={room} auth=(redacted, len={authText.Length})");
    }

    private void InspectChat(ClientSession session, MuPacketFrame frame)
    {
        byte[] raw = frame.Raw;
        if (raw.Length < 5)
        {
            log.Warn($"[Chat] client={session.Id} truncated size={raw.Length}");
            return;
        }

        string message = ChatProtocol.ReadChatMessage(frame);
        log.Info(
            $"[Chat observed] client={session.Id} room={session.RequestedRoom?.ToString() ?? "?"} " +
            $"name={session.RequestedName ?? "?"} message={message}");
    }

}
