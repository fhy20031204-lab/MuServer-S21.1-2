namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    // One pending image per account/character. All submissions share this gate so an older
    // retry can never be sent after a newer image. Failed images also live in the bounded-cache disk outbox.
    private readonly object _characterSaveSync = new();
    private readonly Dictionary<(string Account, string Name), byte[]> _pendingCharacterSaves = new();
    private readonly Dictionary<(string Account, string Name), byte[]> _pendingRuudSaves = new();

    internal int PendingCharacterSaveCount
    {
        get { lock (_characterSaveSync) return _pendingCharacterSaves.Count; }
    }

    internal int PendingRuudSaveCount
    {
        get { lock (_characterSaveSync) return _pendingRuudSaves.Count; }
    }

    internal ClientSession? ResolveSessionForSaveTest(int id) =>
        _clientListener?.TryGetSession(id, out ClientSession? session) == true ? session : null;

    /// <summary>
    /// Builds from the selected character's preserved image, then overlays modeled state.
    /// True means submitted to the DS socket, never confirmed database persistence (0x30 has no ACK).
    /// </summary>
    internal bool SaveCharacter(ClientSession session, string reason)
    {
        lock (session.ActionSync)
        {
            if (session.State != SessionState.InGame || session.Type != SessionType.Player
                || session.SaveSnapshot is null || session.Attributes is null
                || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName))
                return false;

            lock (_characterSaveSync)
            {
                var key = (session.AccountId, session.CharacterName);
                byte[] frame;
                try
                {
                    frame = session.SaveSnapshot.BuildRequest(session);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or OverflowException or NotSupportedException)
                {
                    _log.Warn($"[CharacterSave] snapshot rejected session={session.Id} reason={reason}: {exception.Message}");
                    return false;
                }

                byte[] ruudFrame;
                try { ruudFrame = RuudSaveProtocol.BuildRequest(session.CharacterName, session.Attributes.RuudMoney); }
                catch (ArgumentOutOfRangeException exception)
                {
                    _log.Warn($"[RuudSave] rejected session={session.Id} reason={reason}: {exception.Message}");
                    return false;
                }

                SubmitPeriodicItemSave(session, key);

                if (!TrySubmitRuudSave(key, ruudFrame))
                {
                    if (_pendingRuudSaves.ContainsKey(key) || _pendingRuudSaves.Count < _options.PendingSaveMemoryLimit)
                        _pendingRuudSaves[key] = ruudFrame;
                    RetainFailedRuudSave(key, ruudFrame);
                    _log.Warn($"[RuudSave] pending session={session.Id} reason={reason}; DS submission failed");
                }

                if (!TrySubmitCharacterSave(key, frame))
                {
                    RetainFailedCharacterSave(key, frame);
                    _log.Warn($"[CharacterSave] pending session={session.Id} reason={reason}; DS submission failed");
                    return false;
                }

                _log.Info($"[CharacterSave] submitted session={session.Id} reason={reason} size={frame.Length}; DB commit unconfirmed (no ACK)");
                // G-20：大师经验/点数/等级/技能块走独立的 DS 0x0D/30（与角色存档同拍；无回包）。
                SubmitMasterSkillTreeSave(session);
                return true;
            }
        }
    }

    private bool TrySubmitCharacterSave((string Account, string Name) key, byte[] frame)
    {
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? upstream)
            || !upstream.TrySendToUpstream(frame))
            return false;
        _pendingCharacterSaves.Remove(key);
        RemoveRetainedCharacterSave(key);
        return true;
    }

    private bool TrySubmitRuudSave((string Account, string Name) key, byte[] frame)
    {
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? upstream)
            || !upstream.TrySendToUpstream(frame))
            return false;
        _pendingRuudSaves.Remove(key);
        RemoveRetainedRuudSave(key);
        return true;
    }

    private void FlushPendingRuudSaves()
    {
        lock (_characterSaveSync)
        {
            LoadRetainedRuudSaves();
            foreach (var pair in _pendingRuudSaves.ToArray())
                if (!TrySubmitRuudSave(pair.Key, pair.Value)) break;
        }
    }

    private void FlushPendingCharacterSaves()
    {
        lock (_characterSaveSync)
        {
            LoadRetainedCharacterSaves();
            foreach (var pair in _pendingCharacterSaves.ToArray())
            {
                if (!TrySubmitCharacterSave(pair.Key, pair.Value)) break;
                _log.Info("[CharacterSave] pending snapshot submitted; DB commit unconfirmed (no ACK)");
            }
        }
    }

    // A failed final save must go out before a fresh read of the same character; otherwise
    // the new session would load stale DB state and later overwrite the retained image.
    internal bool FlushBeforeCharacterSelect(string account, string name)
    {
        lock (_characterSaveSync)
        {
            var key = (account, name);
            if (!FlushPeriodicItemsBeforeSelect(key)) return false;
            LoadRetainedRuudSave(key);
            if (HasRetainedRuudSave(key) && !_pendingRuudSaves.ContainsKey(key))
            {
                _log.Warn("[RuudSave] select refused: retained wallet update is quarantined or queue cache is full");
                return false;
            }
            if (_pendingRuudSaves.TryGetValue(key, out byte[]? ruudFrame)
                && !TrySubmitRuudSave(key, ruudFrame))
            {
                _log.Warn("[RuudSave] select deferred: previous wallet update is still unsubmitted");
                return false;
            }
            if (HasRetainedCharacterSave(key))
            {
                LoadRetainedCharacterSaves();
                if (!_pendingCharacterSaves.ContainsKey(key))
                {
                    _log.Warn("[CharacterSave] select refused: retained image is quarantined or queue cache is full");
                    return false;
                }
            }
            if (!_pendingCharacterSaves.TryGetValue(key, out byte[]? frame)) return true;
            if (TrySubmitCharacterSave(key, frame)) return true;
            _log.Warn("[CharacterSave] select deferred: previous final snapshot is still unsubmitted");
            return false;
        }
    }

    private async Task CharacterSaveLoopAsync(CancellationToken cancellationToken)
    {
        int retryMs = Math.Max(50, _options.CharacterSaveRetryIntervalMs);
        int intervalMs = Math.Max(0, _options.CharacterSaveIntervalMs);
        long nextSave = Environment.TickCount64 + intervalMs;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(
            intervalMs > 0 ? Math.Min(intervalMs, retryMs) : retryMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                FlushPendingCharacterSaves();
                FlushPendingRuudSaves();
                FlushPendingPeriodicItemSaves();
                FlushPendingQuestKillCountSaves();
                FlushPendingQuestKillCountQueries();
                RetryDeathRecoveryReads();
                RetryCharacterExtensionReads();
                ExpireHuntingOpenRequests();
                RetryBattlePassReads();
                ExpireLabyrinthLeagueRequests();
                ExpireCharacterRequests();
                ExpireWarehouseRequests();
                if (intervalMs == 0 || Environment.TickCount64 < nextSave) continue;
                nextSave = Environment.TickCount64 + intervalMs;
                ClientListener? listener = _clientListener;
                if (listener is null) continue;
                foreach (int id in listener.SessionIds)
                    if (listener.TryGetSession(id, out ClientSession? session) && session is not null
                        && !session.IsClosing)
                        SaveCharacter(session, "periodic");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }
}
