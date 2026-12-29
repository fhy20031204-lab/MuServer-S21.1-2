using System.Collections.Concurrent;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record LeagueContext(ClientSession Session, string Account, string Character, int Type, int Group);
    private sealed record LeaguePending(LeagueContext Context, long Deadline);
    private readonly ConcurrentDictionary<(int, long), LeagueContext> _labyrinthLeagueState = new();
    private readonly ConcurrentDictionary<int, LeaguePending> _labyrinthLeaguePending = new();
    private int _labyrinthRankingEcho;

    // Must be supplied by a validated state loader. DS 77/00 also claims rewards;
    // do not invoke it until the corresponding award delivery is implemented.
    internal void RememberLabyrinthLeagueState(ClientSession session, int type, int group)
    {
        lock (session.ActionSync)
        {
            if (!session.CanActInGame() || session.IsClosing || session.AccountId is null || session.CharacterName is null
                || type < 0 || group < 0) return;
            _labyrinthLeagueState[(session.Id, session.SessionToken)] = new(session, session.AccountId, session.CharacterName, type, group);
        }
    }

    private bool TryHandleLabyrinthLeagueClientRequest(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[2] != 0x77 || frame[3] != 0x18) return false;
        if (frame.Length != 4 || frame[0] != 0xC1 || frame[1] != 4) return true;
        lock (session.ActionSync)
        {
            if (!session.CanActInGame() || session.IsClosing || session.Type != SessionType.Player) return true;
            if (!_labyrinthLeagueState.TryGetValue((session.Id, session.SessionToken), out var state)
                || !ReferenceEquals(state.Session, session) || state.Account != session.AccountId || state.Character != session.CharacterName)
            {
                _ = SendToClientAsync(session, LabyrinthLeagueProtocol.BuildClientReply(new(0, true, [], 0), 0, 0));
                return true;
            }
            if (_labyrinthLeaguePending.Values.Any(p => ReferenceEquals(p.Context.Session, session) && p.Deadline > Environment.TickCount64)) return true;
            int echo = Interlocked.Increment(ref _labyrinthRankingEcho);
            _labyrinthLeaguePending[echo] = new(state, Environment.TickCount64 + 15_000);
            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected
                || !ds.TrySendToUpstream(LabyrinthLeagueProtocol.BuildRankingRequest(state.Account, state.Character, echo, state.Type, state.Group)))
                _labyrinthLeaguePending.TryRemove(echo, out _);
        }
        return true;
    }

    private bool TryHandleLabyrinthLeagueDataServerReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0x77 || header.SubHead != 8) return false;
        if (!LabyrinthLeagueProtocol.TryParseRankingReply(raw, out var reply) || reply is null
            || !_labyrinthLeaguePending.TryGetValue(reply.Echo, out var pending)) return true;
        var state = pending.Context; var session = state.Session;
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || pending.Deadline < Environment.TickCount64
                || session.AccountId != state.Account || session.CharacterName != state.Character
                || !_labyrinthLeagueState.TryGetValue((session.Id, session.SessionToken), out var latest) || !ReferenceEquals(latest, state)
                || _clientListener?.TryGetSession(session.Id, out var current) != true || !ReferenceEquals(current, session)) return true;
            if (_labyrinthLeaguePending.TryRemove(reply.Echo, out _))
                _ = SendToClientAsync(session, LabyrinthLeagueProtocol.BuildClientReply(reply, state.Type, state.Group));
        }
        return true;
    }

    private void ForgetLabyrinthLeague(ClientSession session)
    {
        _labyrinthLeagueState.TryRemove((session.Id, session.SessionToken), out _);
        foreach (var item in _labyrinthLeaguePending)
            if (ReferenceEquals(item.Value.Context.Session, session)) _labyrinthLeaguePending.TryRemove(item.Key, out _);
    }

    private void ExpireLabyrinthLeagueRequests()
    {
        foreach (var item in _labyrinthLeaguePending)
            if (item.Value.Deadline < Environment.TickCount64) _labyrinthLeaguePending.TryRemove(item.Key, out _);
    }
}
