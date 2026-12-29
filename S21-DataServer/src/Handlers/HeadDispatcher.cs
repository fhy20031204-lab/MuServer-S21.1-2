using System.Collections.Concurrent;

namespace MuServer.DataServer.Handlers;

internal sealed class HeadDispatcher
{
    private readonly ConcurrentDictionary<int, IDataHandler> _handlers = new();
    private readonly ConcurrentQueue<string> _conflicts = new();
    private readonly ServerLog _log;
    private readonly HeadCensus _census;

    public HeadDispatcher(ServerLog log, HeadCensus census)
    {
        _log = log;
        _census = census;
    }

    /// <summary>
    /// 注册一个 handler。
    ///
    /// 键 = (Head, SubHead ?? 0xFF)。**同一个键注册两次时后者会静默顶掉前者**，
    /// 被顶掉的那个从此永不派发 —— 这是本工程真实踩过的坑：
    ///   0x09/-- : CFavoriteWarpHandler 被 CPetItemHandler 顶掉（前者是复制粘贴改漏名字的副本）
    ///   0xE7/-- : CChaosCastleHandler 被 CChaosCastleSurvivalHandler 顶掉（两者除类名外逐字相同）
    /// 因此这里在覆盖发生时显式 WARN 并记账，启动日志即可暴露配置错误。
    /// </summary>
    public void Register(IDataHandler handler)
    {
        int key = Key(handler.Head, handler.SubHead);
        string slot = Describe(handler.Head, handler.SubHead);

        if (_handlers.TryGetValue(key, out IDataHandler? previous) && !ReferenceEquals(previous, handler))
        {
            string conflict = $"{slot}: {previous.Name} 被 {handler.Name} 覆盖";
            _conflicts.Enqueue(conflict);
            _log.Warn($"[Dispatcher] 键冲突 {slot} —— 已注册的 {previous.Name} 将被 {handler.Name} 覆盖，" +
                      "前者从此永不派发；若两者是同一 stub 的副本请删除其一，若是不同功能请改用精确 sub 注册");
        }

        _handlers[key] = handler;
        _log.Info($"[Dispatcher] registered {handler.Name} -> {slot}");
    }

    private static string Describe(byte head, byte? sub) =>
        $"0x{head:X2}/{(sub is null ? "--" : $"0x{sub:X2}")}";

    public async Task DispatchAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken)
    {
        DataProtocol.HeadObservation obs = DataProtocol.Observe(packet.Span);
        _census.Record(obs.Head, obs.SubHead, obs.Size);

        int keyExact = Key(obs.Head, obs.SubHead);
        int keyHeadOnly = Key(obs.Head, null);

        if (_handlers.TryGetValue(keyExact, out IDataHandler? handler) || _handlers.TryGetValue(keyHeadOnly, out handler))
        {
            try
            {
                await handler.HandleAsync(packet, connection, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Warn($"[Dispatcher] handler {handler.Name} threw: {ex.Message}");
            }
            return;
        }

        // capture-only fallback: census + hex; 若命中已知 head 家族则标注功能类名,便于 live 抓包后回填 (head,sub)->feature 映射
        string? known = FeatureCatalog.ClassForHead(obs.Head);
        _log.Info($"[Census] head=0x{obs.Head:X2} sub={(obs.SubHead is null ? "--" : $"0x{obs.SubHead:X2}")} size={obs.Size} conn={connection.Id}{(known is null ? "" : $" feature={known}")} hex={Convert.ToHexString(packet.Span.ToArray()[..Math.Min(128, packet.Length)])}");
    }

    public int RegisteredCount => _handlers.Count;

    // Read the actual registered instances rather than infer constructor arguments from source text.
    public IReadOnlyList<DispatchRegistration> SnapshotRegistrations() => _handlers.Values
        .Select(handler => new DispatchRegistration(handler.Head, handler.SubHead,
            handler.GetType().Name))
        .OrderBy(entry => entry.Head).ThenBy(entry => entry.SubHead)
        .ToArray();

    /// <summary>被静默覆盖掉的注册次数（0 = 注册表自洽）。</summary>
    public int ConflictCount => _conflicts.Count;

    /// <summary>冲突明细，形如 "0xE7/--: CChaosCastle(0xE7/*) 被 CChaosCastleSurvival(0xE7/*) 覆盖"。</summary>
    public IReadOnlyCollection<string> Conflicts => _conflicts;

    /// <summary>该 (head,sub) 是否已有处理器（含 head 级通配用 sub=null 查询）。</summary>
    public bool IsRegistered(byte head, byte? sub) => _handlers.ContainsKey(Key(head, sub));

    private static int Key(byte head, byte? sub) => head << 8 | (sub ?? 0xFF);
}

internal sealed record DispatchRegistration(byte Head, byte? SubHead, string Handler);
