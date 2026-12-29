namespace MuServer.Protocol;

/// <summary>Bounded IP report history for JS/GS 0x50 replay. Expiry uses a
/// monotonic clock; first-seen reports do not extend their lifetime on repeats.
/// Expired records are removed on access, before any replay snapshot is taken.</summary>
public sealed class ExpiringReportCache
{
    public const int DefaultCapacity = 4096;
    public const long DefaultLifetimeMilliseconds = 300_000;
    private sealed record Entry(string Key, byte[] Value, long SeenAt);
    private readonly object _sync = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _order = new();
    private readonly int _capacity;
    private readonly long _lifetime;
    private readonly Func<long> _clock;

    public ExpiringReportCache(int capacity = DefaultCapacity,
        long lifetimeMilliseconds = DefaultLifetimeMilliseconds, Func<long>? clock = null)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (lifetimeMilliseconds <= 0) throw new ArgumentOutOfRangeException(nameof(lifetimeMilliseconds));
        _capacity = capacity;
        _lifetime = lifetimeMilliseconds;
        _clock = clock ?? (() => Environment.TickCount64);
    }

    public bool TryAdd(string key, byte[] value) => Store(key, value, replace: false);
    public void Set(string key, byte[] value) => Store(key, value, replace: true);

    private bool Store(string key, byte[] value, bool replace)
    {
        lock (_sync)
        {
            long now = _clock();
            Expire(now);
            if (_entries.TryGetValue(key, out LinkedListNode<Entry>? old))
            {
                if (!replace) return false;
                Remove(old);
            }
            while (_entries.Count >= _capacity) Remove(_order.First!);
            _entries.Add(key, _order.AddLast(new Entry(key, (byte[])value.Clone(), now)));
            return true;
        }
    }

    public IReadOnlyDictionary<string, byte[]> Snapshot()
    {
        lock (_sync)
        {
            Expire(_clock());
            return _entries.ToDictionary(pair => pair.Key,
                pair => (byte[])pair.Value.Value.Value.Clone(), StringComparer.Ordinal);
        }
    }

    private void Expire(long now)
    {
        while (_order.First is { } first && now - first.Value.SeenAt >= _lifetime) Remove(first);
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _entries.Remove(node.Value.Key);
        _order.Remove(node);
    }
}
