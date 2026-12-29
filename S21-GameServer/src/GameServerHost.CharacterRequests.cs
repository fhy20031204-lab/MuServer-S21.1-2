using System.Collections.Concurrent;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record PendingCharacterRequest(ClientSession Session, byte Head, long Deadline);
    private readonly ConcurrentDictionary<int, PendingCharacterRequest> _characterRequests = new();

    private bool SendCharacterRequest(ClientSession session, UpstreamConnection upstream, byte[] frame)
    {
        if (_characterRequests.TryGetValue(session.Id, out var stale) && !ReferenceEquals(stale.Session, session))
            ((ICollection<KeyValuePair<int, PendingCharacterRequest>>)_characterRequests).Remove(new(session.Id, stale));
        var pending = new PendingCharacterRequest(session, frame[8],
            Environment.TickCount64 + _options.CharacterRequestTimeoutMs);
        if (!_characterRequests.TryAdd(session.Id, pending))
        {
            _log.Warn($"[CharOps] session={session.Id}: previous character request still pending");
            return false;
        }
        if (upstream.TrySendToUpstream(frame)) return true;
        _characterRequests.TryRemove(session.Id, out _);
        _log.Warn($"[CharOps] session={session.Id}: send failed; closing uncertain transaction without retry");
        _clientListener?.DropSession(session);
        return false;
    }

    private void CompleteCharacterRequest(ClientSession session, byte head)
    {
        if (_characterRequests.TryGetValue(session.Id, out var pending)
            && ReferenceEquals(pending.Session, session) && pending.Head == head)
            ((ICollection<KeyValuePair<int, PendingCharacterRequest>>)_characterRequests)
                .Remove(new(session.Id, pending));
    }

    private void ExpireCharacterRequests()
    {
        foreach (var pair in _characterRequests)
        {
            if (!pair.Value.Session.IsClosing && Environment.TickCount64 < pair.Value.Deadline) continue;
            if (!((ICollection<KeyValuePair<int, PendingCharacterRequest>>)_characterRequests).Remove(pair)) continue;
            _log.Warn($"[CharOps] session={pair.Key} head={pair.Value.Head:X2}: reply timeout; closing without retry");
            _clientListener?.DropSession(pair.Value.Session);
        }
    }
}
