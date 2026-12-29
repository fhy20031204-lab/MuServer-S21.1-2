using System.Collections.Concurrent;
using MuServer.Protocol;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed class QuestKillCountSessionState(
        ClientSession session, string accountId, string characterName, long characterIndex, int correlationId)
    {
        internal ClientSession Session { get; } = session;
        internal string AccountId { get; } = accountId;
        internal string CharacterName { get; } = characterName;
        internal long CharacterIndex { get; } = characterIndex;
        internal int CorrelationId { get; } = correlationId;
        internal bool Loaded { get; set; }
        internal bool QuerySent { get; set; }
        internal int QueryAttemptCount { get; set; }
        internal long LastQuerySentTick { get; set; }
    }

    private readonly ConcurrentDictionary<(int Session, long Token), QuestKillCountSessionState> _questKillCountSessions = new();
    private readonly ConcurrentDictionary<long, (string CharacterName, byte[] Frame)> _pendingQuestKillCountSaves = new();
    private readonly object _questKillCountSaveSync = new();
    private int _questKillCountCorrelation;
    private const int QuestKillCountQueryRetryIntervalMs = 15_000;
    private const int QuestKillCountQueryMaxAttempts = 4;

    /// <summary>
    /// Call after a successful DS character-select reply has bound the account/name and entered InGame.
    /// The only confirmed CharacterIndex source is the select reply [9144..9151].
    /// </summary>
    internal void RememberQuestDataServerState(ClientSession session, ReadOnlySpan<byte> selectReply)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (selectReply.Length < CharacterWireLayout.CharacterIndex + sizeof(long)
            || session.State != SessionState.InGame || session.IsClosing
            || string.IsNullOrWhiteSpace(session.AccountId) || string.IsNullOrWhiteSpace(session.CharacterName))
        {
            return;
        }

        long characterIndex = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(
            selectReply.Slice(CharacterWireLayout.CharacterIndex, sizeof(long)));
        var key = (session.Id, session.SessionToken);
        QuestKillCountSessionState state;
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame) return;
            session.QuestProgress.ClearAll();
            if (ResolveUserObject(session) is { } selectedObject)
                selectedObject.TrySet("LoadQuestKillCount", false);
            state = new QuestKillCountSessionState(session, session.AccountId, session.CharacterName,
                characterIndex, Interlocked.Increment(ref _questKillCountCorrelation));
            _questKillCountSessions[key] = state;
        }

        if (characterIndex == -1)
        {
            _log.Warn($"[QuestKillCount] session={session.Id}: DS select returned CharacterIndex=-1; load/save disabled");
            return;
        }

        // A retained unsent save for this character must be ordered before this read.
        FlushPendingQuestKillCountSaves();
        TrySendQuestKillCountQuery(state);
    }

    /// <summary>Consumes a DS 0x0C/00 reply only when it matches the exact selected session/account/token/request.</summary>
    internal bool TryHandleQuestKillCountReply(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 9 || frame[0] != 0x38 || frame[8] != QuestKillCountProtocol.Head
            || frame[6] != QuestKillCountProtocol.QuerySubHead)
        {
            return false;
        }

        if (!QuestKillCountProtocol.TryParseReply(frame, out QuestKillCountProtocol.Reply reply))
        {
            _log.Warn($"[QuestKillCount] malformed DS 0x0C/00 reply size={frame.Length}; ignored");
            return true;
        }

        var key = (Session: (int)reply.SessionId, Token: reply.SessionToken);
        if (!_questKillCountSessions.TryGetValue(key, out QuestKillCountSessionState? state)
            || state.CorrelationId != reply.CorrelationId)
        {
            _log.Warn($"[QuestKillCount] stale/unmatched DS reply session={reply.SessionId} corr={reply.CorrelationId}; ignored");
            return true;
        }

        ClientSession session = state.Session;
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame
                || !ReferenceEquals(session, state.Session)
                || !string.Equals(session.AccountId, state.AccountId, StringComparison.Ordinal)
                || !string.Equals(session.CharacterName, state.CharacterName, StringComparison.Ordinal)
                || !string.Equals(reply.AccountId, state.AccountId, StringComparison.Ordinal)
                || !state.QuerySent)
            {
                _log.Warn($"[QuestKillCount] reply identity changed for session={session.Id}; ignored");
                return true;
            }
            if (state.Loaded)
            {
                _log.Warn($"[QuestKillCount] duplicate DS reply session={session.Id} corr={reply.CorrelationId}; ignored");
                return true;
            }
            if (!session.QuestProgress.TryRestoreFromDataServer(reply.QuestIndex, reply.MonsterClasses, reply.KillCounts))
            {
                _log.Warn($"[QuestKillCount] DS reply did not contain all five groups session={session.Id}; ignored");
                return true;
            }

            state.Loaded = true;
            state.QuerySent = true;
            if (ResolveUserObject(session) is { } selectedObject)
                selectedObject.TrySet("LoadQuestKillCount", true);
            _log.Info($"[QuestKillCount] loaded session={session.Id} character={state.CharacterName} " +
                $"CharacterIndex={state.CharacterIndex} QuestIndex={reply.QuestIndex} " +
                $"groups={QuestKillCountProtocol.GroupCount}; query correlation={reply.CorrelationId}");
        }
        return true;
    }

    /// <summary>Quest mutation gate: no accepted quest or kill progress may change until DS state is restored.</summary>
    internal bool IsQuestDataServerReady(ClientSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosing || session.State != SessionState.InGame) return false;
        // Synthetic/non-selected fixtures have no DS selection state and retain their
        // pre-existing behavior. Real selected sessions always install a state before
        // becoming eligible for mutable quest progress.
        if (!_questKillCountSessions.TryGetValue((session.Id, session.SessionToken), out QuestKillCountSessionState? state))
            return true;
        return ReferenceEquals(state.Session, session) && state.Loaded
            && string.Equals(state.AccountId, session.AccountId, StringComparison.Ordinal)
            && string.Equals(state.CharacterName, session.CharacterName, StringComparison.Ordinal);
    }

    /// <summary>
    /// Save current progress after a real quest progress mutation. DS 0x0C/30 has no ACK,
    /// so true means socket submission only, not database commit.
    /// </summary>
    internal bool SubmitQuestKillCountSave(ClientSession session, string reason, bool allowClosing = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (session.ActionSync)
        {
            if ((!allowClosing && (session.IsClosing || session.State != SessionState.InGame)) || session.CharacterName is null
                || !_questKillCountSessions.TryGetValue((session.Id, session.SessionToken), out QuestKillCountSessionState? state)
                || !ReferenceEquals(state.Session, session) || !state.Loaded
                || !string.Equals(session.CharacterName, state.CharacterName, StringComparison.Ordinal)
                || !string.Equals(session.AccountId, state.AccountId, StringComparison.Ordinal))
            {
                return false;
            }

            byte[] frame = QuestKillCountProtocol.BuildSaveRequest(state.CharacterName, state.CharacterIndex,
                session.QuestProgress);
            lock (_questKillCountSaveSync)
            {
                if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds)
                    || ds is null || !ds.TrySendToUpstream(frame))
                {
                    _pendingQuestKillCountSaves[state.CharacterIndex] = (state.CharacterName, frame);
                    _log.Warn($"[QuestKillCount] pending save session={session.Id} reason={reason} " +
                        $"CharacterIndex={state.CharacterIndex}; DS submission failed");
                    return false;
                }

                _pendingQuestKillCountSaves.TryRemove(state.CharacterIndex, out _);
                _log.Info($"[QuestKillCount] submitted save session={session.Id} reason={reason} " +
                    $"CharacterIndex={state.CharacterIndex} QuestIndex={session.QuestProgress.CurrentQuestIndex} " +
                    $"size={frame.Length}; DB commit unconfirmed (no ACK)");
                return true;
            }
        }
    }

    /// <summary>Resend only frames that were never accepted by the DS socket; submitted writes have no ACK.</summary>
    internal void FlushPendingQuestKillCountSaves()
    {
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected) return;
        lock (_questKillCountSaveSync)
        {
            foreach (var pair in _pendingQuestKillCountSaves.ToArray())
            {
                if (!ds.TrySendToUpstream(pair.Value.Frame)) break;
                if (_pendingQuestKillCountSaves.TryRemove(pair.Key, out _))
                {
                    _log.Info($"[QuestKillCount] pending save submitted CharacterIndex={pair.Key} " +
                        $"Name={pair.Value.CharacterName}; DB commit unconfirmed (no ACK)");
                }
            }
        }
    }

    /// <summary>
    /// Retry never-submitted selection reads after DS reconnect, and retry an unanswered
    /// idempotent read at a bounded interval. The protocol has no query ACK, so a submitted
    /// write is not treated as database confirmation.
    /// </summary>
    internal void FlushPendingQuestKillCountQueries()
    {
        foreach (QuestKillCountSessionState state in _questKillCountSessions.Values)
        {
            if (state.Loaded || state.Session.IsClosing
                || state.QueryAttemptCount >= QuestKillCountQueryMaxAttempts
                || state.QuerySent && Environment.TickCount64 - state.LastQuerySentTick < QuestKillCountQueryRetryIntervalMs)
                continue;
            TrySendQuestKillCountQuery(state);
        }
    }

    internal void ForgetQuestDataServerState(ClientSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        // SessionClosing is raised after IsClosing becomes true. Submit the final
        // known image before dropping its identity; the DS write still has no ACK.
        _ = SubmitQuestKillCountSave(session, "disconnect", allowClosing: true);
        _questKillCountSessions.TryRemove((session.Id, session.SessionToken), out _);
    }

    private bool TrySendQuestKillCountQuery(QuestKillCountSessionState state)
    {
        ClientSession session = state.Session;
        lock (session.ActionSync)
        {
            if (state.Loaded || state.CharacterIndex == -1 || session.IsClosing
                || session.State != SessionState.InGame
                || state.QueryAttemptCount >= QuestKillCountQueryMaxAttempts
                || state.QuerySent && Environment.TickCount64 - state.LastQuerySentTick < QuestKillCountQueryRetryIntervalMs
                || !string.Equals(session.AccountId, state.AccountId, StringComparison.Ordinal)
                || !string.Equals(session.CharacterName, state.CharacterName, StringComparison.Ordinal))
            {
                return false;
            }

            if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null)
            {
                _log.Warn($"[QuestKillCount] query not submitted session={session.Id} " +
                    $"CharacterIndex={state.CharacterIndex}; DS unavailable");
                return false;
            }

            byte[] query = QuestKillCountProtocol.BuildQueryRequest(
                session.Id, state.AccountId, session.SessionToken, state.CharacterIndex, state.CorrelationId);
            lock (_questKillCountSaveSync)
            {
                // A retained write for this same character must enter the socket before
                // its read. This is the strongest ordering available because 0x0C/30 has
                // no ACK; if the write cannot be submitted, keep the read pending too.
                if (_pendingQuestKillCountSaves.TryGetValue(state.CharacterIndex,
                    out (string CharacterName, byte[] Frame) pending))
                {
                    if (!ds.TrySendToUpstream(pending.Frame))
                    {
                        _log.Warn($"[QuestKillCount] query held session={session.Id}: prior save still pending " +
                            $"CharacterIndex={state.CharacterIndex}");
                        return false;
                    }
                    _pendingQuestKillCountSaves.TryRemove(state.CharacterIndex, out _);
                    _log.Info($"[QuestKillCount] prior pending save submitted CharacterIndex={state.CharacterIndex}; " +
                        "DB commit unconfirmed (no ACK)");
                }

                if (!ds.TrySendToUpstream(query))
                {
                    _log.Warn($"[QuestKillCount] query not submitted session={session.Id} " +
                        $"CharacterIndex={state.CharacterIndex}; DS socket rejected frame");
                    return false;
                }

                state.QuerySent = true;
                state.QueryAttemptCount++;
                state.LastQuerySentTick = Environment.TickCount64;
                _log.Info($"[QuestKillCount] submitted query session={session.Id} account={state.AccountId} " +
                    $"CharacterIndex={state.CharacterIndex} corr={state.CorrelationId}");
                return true;
            }
        }
    }
}
