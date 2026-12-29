using System.Buffers.Binary;
using System.Collections.Concurrent;
using MuServer.Protocol;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed class DeathRecoveryState(ClientSession session, long characterIndex)
    {
        internal readonly ClientSession Session = session;
        internal readonly string Account = session.AccountId!;
        internal readonly string Character = session.CharacterName!;
        internal readonly long CharacterIndex = characterIndex;
        internal readonly long ReadToken = Interlocked.Increment(ref _extensionReadToken);
        internal bool Sent;
        internal int Attempts;
        internal long LastAttempt;
        internal DeathRecoveryProtocol.Snapshot? Snapshot;
    }
    private readonly ConcurrentDictionary<(int Slot, long Token), DeathRecoveryState> _deathRecovery = new();

    private void RequestDeathRecovery(ClientSession session, ReadOnlySpan<byte> select)
    {
        lock (session.ActionSync)
        {
            if (select.Length < CharacterWireLayout.CharacterIndex + 8 || session.IsClosing
                || session.State != SessionState.InGame || string.IsNullOrEmpty(session.AccountId)
                || string.IsNullOrEmpty(session.CharacterName)) return;
            long index = BinaryPrimitives.ReadInt64LittleEndian(select[CharacterWireLayout.CharacterIndex..]);
            if (index < 0) return;
            var state = new DeathRecoveryState(session, index);
            _deathRecovery[(session.Id, session.SessionToken)] = state;
            SendDeathRecoveryRead(state);
        }
    }

    private void SendDeathRecoveryRead(DeathRecoveryState state)
    {
        var session = state.Session;
        lock (session.ActionSync)
        {
            if (state.Snapshot is not null || state.Attempts >= 4 || session.IsClosing
                || session.State != SessionState.InGame || state.Account != session.AccountId
                || state.Character != session.CharacterName
                || !_deathRecovery.TryGetValue((session.Id, session.SessionToken), out var active) || active != state
                || state.Attempts != 0 && Environment.TickCount64 - state.LastAttempt < 15_000
                || !_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) return;
            state.Attempts++;
            state.LastAttempt = Environment.TickCount64;
            bool previouslySent = state.Sent;
            state.Sent = true;
            if (!ds.TrySendToUpstream(DeathRecoveryProtocol.BuildRead(session, state.CharacterIndex, state.ReadToken)))
                state.Sent = previouslySent;
        }
    }

    private void RetryDeathRecoveryReads()
    {
        foreach (var state in _deathRecovery.Values) SendDeathRecoveryRead(state);
    }

    private void ForgetDeathRecovery(ClientSession session) =>
        _deathRecovery.TryRemove((session.Id, session.SessionToken), out _);

    internal bool TryHandleDeathRecoveryReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0xF2 || header.SubHead != 5) return false;
        if (!DeathRecoveryProtocol.TryRead(raw, out int slot, out string account, out long token, out var snapshot)
            || _clientListener?.TryGetSession(slot, out var found) != true
            || found is null
            || !_deathRecovery.TryGetValue((slot, found.SessionToken), out var state)
            || state.ReadToken != token) return true;
        var session = state.Session;
        lock (session.ActionSync)
        {
            if (!state.Sent || state.Snapshot is not null || session.IsClosing
                || session.State != SessionState.InGame || state.Account != account
                || session.AccountId != state.Account || session.CharacterName != state.Character
                || _clientListener?.TryGetSession(slot, out var current) != true
                || !ReferenceEquals(current, session)) return true;
            state.Snapshot = snapshot;
            // Native 0x140022400 sends C1 04 24 02 when a restored slot has a nonzero expiry.
            if (_config.DeathExpRecoveryEnabled && snapshot is { Flag: 0 }
                && Enumerable.Range(0, 10).Any(i => BinaryPrimitives.ReadInt64LittleEndian(snapshot.RecoveryList.AsSpan(8 + i * 16, 8)) != 0))
                _ = SendToClientAsync(session, new byte[] { 0xC1, 4, 0x24, 2 });
        }
        return true;
    }

    // Copy out so callers cannot mutate the persisted snapshot without a validated recovery operation.
    internal bool TryGetDeathRecovery(ClientSession session, out DeathRecoveryProtocol.Snapshot? snapshot)
    {
        snapshot = null;
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame
                || !_deathRecovery.TryGetValue((session.Id, session.SessionToken), out var state)
                || !ReferenceEquals(session, state.Session) || session.AccountId != state.Account
                || session.CharacterName != state.Character || state.Snapshot is not { } value) return false;
            snapshot = value with { RecoveryList = (byte[])value.RecoveryList.Clone() };
            return true;
        }
    }
}
