using System.Buffers.Binary;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private bool SendGmAnnouncement(int tag, string sender, string text)
    {
        if (tag == GmCommandProtocol.Tag.GmPost)
        {
            BroadcastAnnouncement(GmCommandProtocol.BuildNoticeFrame($"[{sender}] {text}", 0));
            return true;
        }
        byte[] frame;
        if (tag == GmCommandProtocol.Tag.Notice)
            frame = NoticeProtocol.BuildGlobalNotice((ushort)_config.MapServerGroup, text);
        else if (tag == GmCommandProtocol.Tag.GmGlobalPost && _chatRuntime.GlobalPostType is >= 1 and <= 4)
            frame = NoticeProtocol.BuildGlobalPost((ushort)_config.MapServerGroup, (ushort)_config.ServerCode, _config.ServerName,
                sender, text, (byte)(_chatRuntime.GlobalPostType - 1));
        else return false;
        return _upstreams.TryGetValue("DataServer", out var ds) && ds.TrySendToUpstream(frame);
    }

    private void BroadcastAnnouncement(byte[] frame)
    {
        for (int id = ClientListener.MinSessionSlot; id <= ClientListener.MaxSessionSlot; id++)
        {
            if (_clientListener?.TryGetSession(id, out var recipient) != true || recipient is null) continue;
            lock (recipient.ActionSync)
            {
                if (!recipient.IsClosing && recipient.CanActInGame()) _ = SendToClientAsync(recipient, frame);
            }
        }
    }

    private bool TryHandleAnnouncementReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Marker != 0x38 || header.Head is not (0x20 or 0x21)) return false;
        int minimum = header.Head == 0x20 ? 120 : 164;
        if (raw.Length < minimum || header.SubHead != 0) return true;
        // Native receivers compare the request's server key. The DS broadcasts to all GS nodes.
        if (BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10)) != (ushort)_config.MapServerGroup) return true;
        if (header.Head == 0x20)
        {
            if (raw.Length != 120) return true;
            if (raw[46] != 0) return true; // native case20 explicitly suppresses these modes
            string sender = NoticeProtocol.ReadText(raw.AsSpan(48, 11));
            string text = NoticeProtocol.ReadText(raw.AsSpan(59, 60));
            BroadcastAnnouncement(NoticeProtocol.BuildPostDisplay($"[GM] {sender}: {text}"));
            return true;
        }
        int index = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(156));
        int length = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(160));
        if (length < 0 || length > 2048 || raw.Length != 164 + length) return true;
        // Indexed/localized notices need the native message/argument interpreter; do not
        // reinterpret an indexed notice as attacker-controlled format text.
        if (index != -1)
        {
            _log.Warn($"[Notice] indexed notice {index} requires argument interpretation");
            return true;
        }
        byte[] frame = GmCommandProtocol.BuildNoticeFrame(NoticeProtocol.ReadText(raw.AsSpan(25, 128)), raw[12], raw[13]);
        raw.AsSpan(16, 2).CopyTo(frame.AsSpan(6));
        raw.AsSpan(20, 4).CopyTo(frame.AsSpan(8));
        frame[12] = raw[24];
        BroadcastAnnouncement(frame);
        return true;
    }
}
