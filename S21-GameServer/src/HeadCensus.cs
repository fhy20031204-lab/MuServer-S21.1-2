using System.Collections.Concurrent;

namespace MuServer.GameServer;

/// <summary>
/// Live census of (head, sub-head) pairs observed on the upstream
/// connections. The native GameServer dispatcher spans 8,555 functions; until
/// a live capture against the original GameServer produces the ground-truth
/// head map, every incoming upstream frame is counted + hex-logged only.
/// </summary>
internal sealed class HeadCensus
{
    private readonly ConcurrentDictionary<int, long> _counts = new();
    private long _totalPackets;
    private long _totalBytes;

    public long TotalPackets => _totalPackets;

    public long TotalBytes => _totalBytes;

    public int DistinctHeads => _counts.Count;

    public void Record(byte head, byte? subHead, int size)
    {
        Interlocked.Increment(ref _totalPackets);
        Interlocked.Add(ref _totalBytes, size);
        _counts.AddOrUpdate(Key(head, subHead), 1, static (_, value) => value + 1);
    }

    public IReadOnlyDictionary<string, long> Snapshot() =>
        _counts.ToDictionary(
            pair => Describe(pair.Key),
            pair => pair.Value,
            StringComparer.Ordinal);

    private static int Key(byte head, byte? subHead) => head << 8 | (subHead ?? 0xFF);

    private static (byte Head, byte? Sub) Unkey(int key) =>
        ((byte)(key >> 8), (key & 0xFF) == 0xFF ? null : (byte?)(key & 0xFF));

    private static string Describe(int key)
    {
        (byte head, byte? sub) = Unkey(key);
        return sub is null ? $"0x{head:X2}/--" : $"0x{head:X2}/0x{sub:X2}";
    }
}