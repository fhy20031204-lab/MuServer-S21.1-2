namespace MuServer.DataServer;

/// <summary>
/// S21 DataServer QuestWindows storage stub. Real S21 persists to QuestWindows table
/// and enforces per-account daily window. This stub logs and keeps in-memory for capture-only fallback.
/// </summary>
internal sealed class QuestWindowsStore
{
    private readonly ServerLog _log;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _store = new();
    public QuestWindowsStore(ServerLog log) { _log = log; }
    public void Save(string account, string payload) {
        _store[account] = payload;
        _log.Info($"[QuestWindows][Save] account={account} len={payload.Length}");
    }
    public bool TryGet(string account, out object v) => _store.TryGetValue(account, out v!);
}
