namespace MuServer.ConnectServer;

/// <summary>One connection's pending sends, bounded by bytes (native CConnection
/// has a 512 KiB send buffer). A single async writer owns the stream. Closing a
/// link discards its unsent frames; they never leak into the next connection.</summary>
internal sealed class JoinLinkSendQueue
{
    internal const int DefaultCapacityBytes = 512 * 1024;
    private readonly int _capacityBytes;
    private readonly object _sync = new();
    private readonly Queue<byte[]> _packets = new();
    private readonly SemaphoreSlim _available = new(0);
    private int _pendingBytes;
    private bool _closed;

    public JoinLinkSendQueue(int capacityBytes = DefaultCapacityBytes)
    {
        if (capacityBytes <= 0) throw new ArgumentOutOfRangeException(nameof(capacityBytes));
        _capacityBytes = capacityBytes;
    }

    internal int PendingBytes { get { lock (_sync) return _pendingBytes; } }

    public bool TryEnqueue(byte[] packet)
    {
        lock (_sync)
        {
            if (_closed || packet.Length > _capacityBytes - _pendingBytes) return false;
            _packets.Enqueue(packet);
            _pendingBytes += packet.Length;
            _available.Release();
            return true;
        }
    }

    public async Task RunAsync(Stream stream, CancellationToken token)
    {
        while (true)
        {
            await _available.WaitAsync(token).ConfigureAwait(false);
            byte[] packet;
            lock (_sync)
            {
                if (_closed) return;
                packet = _packets.Dequeue();
            }
            try
            {
                await stream.WriteAsync(packet, token).ConfigureAwait(false);
            }
            finally
            {
                lock (_sync) { _pendingBytes -= packet.Length; }
            }
        }
    }

    public void Close()
    {
        lock (_sync)
        {
            if (_closed) return;
            _closed = true;
            while (_packets.TryDequeue(out byte[]? packet)) _pendingBytes -= packet.Length;
            _available.Release();
        }
    }
}
