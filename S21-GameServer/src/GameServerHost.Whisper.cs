using System.Buffers.Binary;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    internal void SendWhisperDirectory(ClientSession session, bool online)
    {
        lock (session.ActionSync)
        {
            if (!session.Authenticated || string.IsNullOrEmpty(session.CharacterName)) return;
            if (_upstreams.TryGetValue("DataServer", out var ds))
                ds.TrySendToUpstream(WhisperProtocol.BuildDirectory(session, online));
        }
    }

    private void ReplayWhisperDirectory(string upstream)
    {
        if (upstream != "DataServer" || _clientListener is null) return;
        foreach (int id in _clientListener.SessionIds)
            if (_clientListener.TryGetSession(id, out var session) && session is not null)
                lock (session.ActionSync)
                    if (!session.IsClosing && session.CanActInGame())
                    {
                        SendWhisperDirectory(session, false);
                        SendWhisperDirectory(session, true);
                    }
    }

    private void HandleWhisper(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!WhisperProtocol.TryRead(frame, out string name, out byte[] text)) return;
        // No sender/recipient nested locks: other player threads can whisper back concurrently.
        string sender;
        lock (session.ActionSync)
        {
            if (ResolveUserObject(session) is { } timerObject) RefreshChatBanTimers(timerObject);
            if (session.IsClosing || !session.CanActInGame() || string.IsNullOrEmpty(session.CharacterName)
                || ResolveUserObject(session) is not { } entity
                || GetGoInt(entity, "ChatLimitTime") != 0 || GetGoInt(entity, "BanChatTime") != 0
                || (GetGoInt(entity, "Penalty") & 2) != 0) return;
            sender = session.CharacterName;
        }
        ClientSession? target = FindChatCharacter(name);
        if (target is not null)
        {
            if (ReferenceEquals(target, session)) return;
            lock (target.ActionSync)
            {
                if (target.IsClosing || !target.CanActInGame() || target.CharacterName != name
                    || ResolveUserObject(target) is not { } entity || ChatProtocol.HasBlocked(entity, sender)) return;
                _ = SendToClientAsync(target, WhisperProtocol.BuildClient(sender, text));
            }
            return;
        }
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame() || session.CharacterName != sender) return;
            if (!_upstreams.TryGetValue("DataServer", out var ds)
                || !ds.TrySendToUpstream(WhisperProtocol.BuildQuery(session, name, text)))
                _ = SendToClientAsync(session, new byte[] { 0xC1, 4, 0x0C, 0 });
        }
    }

    private bool TryHandleWhisperReply(byte[] raw, byte head, byte? sub)
    {
        if (head is not (0x72 or 0x73)) return false;
        // Both DS reply heads carry sub=0 (original constants 0x00720000 / 0x00730000).
        if (raw.Length != 120 || sub != 0)
        { _log.Warn("[Whisper] malformed DS reply"); return true; }
        int id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10));
        if (_clientListener?.TryGetSession(id, out var session) != true || session is null) return true;
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame()
                || session.AccountId != GameProtocol.ReadFixedString(raw.AsSpan(12, 11))
                || session.SessionToken != BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(24))
                || session.CharacterName != GameProtocol.ReadFixedString(raw.AsSpan(32, 11)))
            { _log.Warn($"[Whisper] stale/mismatched DS identity for slot {id}; discarded"); return true; }
            if (head == 0x72)
            {
                if (raw[43] == 0) _ = SendToClientAsync(session, new byte[] { 0xC1, 4, 0x0C, 0 });
                return true; // hit is a receipt, never a second delivery to the sender
            }
            string sender = GameProtocol.ReadFixedString(raw.AsSpan(43, 11));
            if (sender.Length == 0 || ResolveUserObject(session) is not { } entity
                || ChatProtocol.HasBlocked(entity, sender)) return true;
            var text = raw.AsSpan(54, WhisperProtocol.MaxTextBytes);
            int end = text.IndexOf((byte)0);
            if (end >= 0) text = text[..end];
            if (!text.IsEmpty) _ = SendToClientAsync(session, WhisperProtocol.BuildClient(sender, text));
            return true;
        }
    }
}
