using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using MuServer.Protocol;

namespace MuServer.ChatServer;

internal sealed class ClientSession : IDisposable
{
    /// <summary>Native sub_140015240 rejects a frame of 9216 bytes or more before touching the socket.</summary>
    internal const int MaximumFrameSize = 9216;

    internal const int MaximumQueuedSendBytes = 0x40000;

    private readonly Channel<byte[]> _sendQueue = Channel.CreateUnbounded<byte[]>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _sendCts = new();
    private readonly Task _sendPump;
    private int _idleClosed;
    private int _queuedSendBytes;
    private int _overflowReported;
    private int _disposed;

    public ClientSession(int id, TcpClient client, int maximumPacketSize)
    {
        Id = id;
        Client = client;
        Decoder = new ChatPacketStreamDecoder(maximumPacketSize, waitOnShortSize: true);
        RemoteAddress = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        RemoteEndPoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        // Report #31 A-05: the native keeps ONE pending buffer per socket and a single
        // writer, so frames leave in submission order. A semaphore around WriteAsync
        // only mutually excludes - it does not order - and let a pending-chat delivery
        // overtake a newer broadcast. The queue below is that single writer.
        _sendPump = PumpAsync();
    }

    public int Id { get; }

    public TcpClient Client { get; }

    public ChatPacketStreamDecoder Decoder { get; }

    public PendingChatMessage? PendingChat { get; set; }

    public IPAddress RemoteAddress { get; }

    public string RemoteEndPoint { get; }

    public DateTime RateWindowStartedUtc { get; set; } = DateTime.UtcNow;

    public int PacketsInWindow { get; set; }

    public DateTime LastKeepAliveUtc { get; set; } = DateTime.UtcNow;

    public ushort? RequestedRoom { get; set; }

    public string? RequestedName { get; set; }

    public byte? RoomMemberIndex { get; set; }

    public uint? AuthenticationToken { get; set; }

    // TEST/PROBE ONLY (report C8 N-13): no production reader - the benches assert the
    // session state through these two properties.
    public bool Disposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>The native overflow branch closed this socket (Types 1 and 2).</summary>
    public bool Faulted => Volatile.Read(ref _overflowReported) != 0;

    /// <summary>
    /// Native sub_140015240 overflow surface: <c>[SocketManager] Max msg size (Type: 1|2|4,
    /// Index: %d, Size: %d)</c>. Type 4 = the frame itself is 9216 B or more (logged, frame
    /// dropped, socket KEPT); Type 1 = the encrypted envelope grew past 9216 B; Type 2 = the
    /// pending queue would exceed 0x40000 B (both close the socket afterwards). The host
    /// wires this to the main LOG; the session never logs on its own.
    /// </summary>
    internal Action<int, int>? SendOverflow { get; set; }

    /// <summary>
    /// Native sub_140015240 WSASend failure surface:
    /// <c>[SocketManager] WSASend() failed with error: %d</c> right before the
    /// recipient is closed. Carries the WSA error code; the host wires it to the
    /// main LOG, the session never logs on its own (CHAT2-C7-01).
    /// </summary>
    internal Action<int>? SendFailed { get; set; }

    public bool TryMarkIdleClosed() => Interlocked.Exchange(ref _idleClosed, 1) == 0;

    /// <summary>
    /// Queues one frame for the single writer pump. Returns as soon as the bytes are owned
    /// by the session, so a slow recipient can no longer stall the sender's receive loop
    /// (report #31 N-6) while the per-session order stays exactly the submission order.
    /// </summary>
    public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0)
        {
            return ValueTask.CompletedTask;
        }

        if (packet.Length >= MaximumFrameSize)
        {
            // Native logs Type 4 and keeps the connection: the frame is dropped only.
            ReportOverflow(4, packet.Length);
            return ValueTask.CompletedTask;
        }

        int pendingAfter = Interlocked.Add(ref _queuedSendBytes, packet.Length);
        if (pendingAfter > MaximumQueuedSendBytes)
        {
            Interlocked.Add(ref _queuedSendBytes, -packet.Length);
            // Native closes the socket once the pending buffer would pass 0x40000.
            ReportOverflow(2, pendingAfter);
            return ValueTask.CompletedTask;
        }

        if (!_sendQueue.Writer.TryWrite(packet.ToArray()))
        {
            Interlocked.Add(ref _queuedSendBytes, -packet.Length);
        }

        return ValueTask.CompletedTask;
    }

    private void ReportOverflow(int type, int size)
    {
        SendOverflow?.Invoke(type, size);
        // Types 1 and 2 close the socket; 4 drops the frame and keeps it (native branch).
        if (type != 4)
        {
            TryFault();
        }
    }

    private void TryFault()
    {
        if (Interlocked.Exchange(ref _overflowReported, 1) != 0)
        {
            return;
        }

        _sendQueue.Writer.TryComplete();
        try
        {
            _sendCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            Client.Client.Shutdown(SocketShutdown.Both);
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            await foreach (byte[] packet in _sendQueue.Reader.ReadAllAsync(_sendCts.Token).ConfigureAwait(false))
            {
                // NetworkStream.WriteAsync completes only after the whole buffer has been
                // accepted by the transport, so the byte accounting is released in one step.
                await Client.GetStream().WriteAsync(packet, _sendCts.Token).ConfigureAwait(false);
                Interlocked.Add(ref _queuedSendBytes, -packet.Length);
            }
        }
        catch (OperationCanceledException) when (_sendCts.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
            // Native sub_140015240 logs WSASend()'s WSA error and closes the
            // recipient. A normal teardown cancels the pump and flags the session
            // first, so only real write failures reach the seam; a bare
            // ObjectDisposedException (socket gone underneath the pump) has no WSA
            // code to report (CHAT2-C7-01).
            if (exception is not ObjectDisposedException &&
                !_sendCts.IsCancellationRequested &&
                Volatile.Read(ref _disposed) == 0)
            {
                SendFailed?.Invoke(GetSocketError(exception));
            }

            TryShutdown();
        }
        finally
        {
            while (_sendQueue.Reader.TryRead(out byte[]? leftover))
            {
                Interlocked.Add(ref _queuedSendBytes, -leftover.Length);
            }
        }
    }

    private static int GetSocketError(Exception exception) => exception switch
    {
        SocketException socketException => socketException.NativeErrorCode,
        { InnerException: SocketException inner } => inner.NativeErrorCode,
        _ => 0,
    };

    private void TryShutdown()
    {
        try
        {
            Client.Client.Shutdown(SocketShutdown.Both);
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _sendQueue.Writer.TryComplete();
        try
        {
            _sendCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        Client.Dispose();
        // The pump owns no unmanaged state; it observes the cancellation on its next
        // read and drains the accounting in its finally block.
        _ = _sendPump;
    }
}
