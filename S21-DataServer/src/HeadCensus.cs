using System.Collections.Concurrent;

namespace MuServer.DataServer;

/// <summary>
/// Live census of observed (head, sub-head) pairs. The native dispatcher
/// jump table is not yet fully mapped (roadmap 17.2), so the first live
/// run against the original GameServer produces the ground-truth head map
/// that the next iteration implements.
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
