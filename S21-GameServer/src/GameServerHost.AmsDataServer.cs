using System.Collections.Concurrent;
using System.Buffers.Binary;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private readonly ConcurrentDictionary<int, (ClientSession Session, string Account, string Character)> _amsPending = new();

    private void RequestAmsData(ClientSession session)
    {
        lock (session.ActionSync)
        {
            if (session.State != SessionState.InGame || session.IsClosing || string.IsNullOrEmpty(session.AccountId)
                || string.IsNullOrEmpty(session.CharacterName)) return;
            _amsPending[session.Id] = (session, session.AccountId, session.CharacterName);
            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected
                || !ds.TrySendToUpstream(AmsDataServerProtocol.BuildReadRequest(session.AccountId, session.Id)))
            {
                _amsPending.TryRemove(session.Id, out _);
                _log.Warn($"[AMS] session {session.Id}: read was not submitted");
            }
        }
    }

    private void ForgetAmsData(ClientSession session)
    {
        lock (session.ActionSync)
        {
            if (_amsPending.TryGetValue(session.Id, out var pending) && ReferenceEquals(pending.Session, session))
                _amsPending.TryRemove(session.Id, out _);
        }
    }

    private bool TryHandleAmsDataReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0xF8 || header.SubHead != 0) return false;
        if (!AmsDataServerProtocol.TryReadReply(raw, out int slot, out byte[] clientFrame)
            || !_amsPending.TryGetValue(slot, out var pending)) return true;
        ClientSession session = pending.Session;
        lock (session.ActionSync)
        {
            if (session.State != SessionState.InGame || session.IsClosing || session.AccountId != pending.Account
                || session.CharacterName != pending.Character
                || _clientListener?.TryGetSession(slot, out var current) != true
                || !ReferenceEquals(current, session)) return true;
            if (_amsPending.TryRemove(slot, out _)) _ = SendToClientAsync(session, clientFrame);
        }
        return true;
    }

    // Native CG 0xFD is a long C2 frame: head@3 and 255-byte blob@4. Handle before
    // the existing short-frame remapper (which always reads head@2).
    private bool TryHandleAmsDataClient(ClientSession session, ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 4 || raw[0] != 0xC2 || ClientCodeRemap.Normalize(raw[3]) != 0xFD) return false;
        if (raw.Length != 259 || BinaryPrimitives.ReadUInt16BigEndian(raw.Slice(1, 2)) != raw.Length) return true;
        lock (session.ActionSync)
        {
            if (session.State != SessionState.InGame || session.IsClosing
                || (session.Type != SessionType.Player && session.Type != SessionType.Bot)
                || session.ClosePendingSign > 0 || session.ClosingGuard
                || session.MapMoveDeparting || session.MapMoveTargetServer.HasValue
                || string.IsNullOrEmpty(session.AccountId)) return true;
            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected
                || !ds.TrySendToUpstream(AmsDataServerProtocol.BuildSaveRequest(session.AccountId, raw.Slice(4, 255))))
                _log.Warn($"[AMS] session {session.Id}: save was not submitted");
        }
        return true;
    }
}
