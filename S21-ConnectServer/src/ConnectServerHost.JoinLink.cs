using System.Net.Sockets;
using System.Text;

namespace MuServer.ConnectServer;

internal sealed partial class ConnectServerHost
{
    private readonly object _joinLinkSync = new();
    private TcpClient? _joinLink;
    private JoinLinkSendQueue? _joinSendQueue;
    private int _joinLinkConnected;
    internal bool JoinLinkConnected => Volatile.Read(ref _joinLinkConnected) != 0;

    // Engineering backoff, not a claim about the native VM timer. Retry forever
    // with a bounded delay so an absent JS can recover without restarting CS.
    internal static int JoinRetryDelayMilliseconds(int consecutiveFailures) =>
        (int)Math.Min(30_000L, 1000L << Math.Clamp(consecutiveFailures - 1, 0, 5));

    internal static int NextJoinFailureCount(int previousFailures, long connectedMilliseconds) =>
        connectedMilliseconds >= HeartbeatTimeoutMs ? 1 : Math.Min(previousFailures + 1, 32);

    private async Task JoinLinkLoopAsync(CancellationToken token)
    {
        int failures = 0;
        int suppressedFailures = 0;
        long lastWarning = 0;
        while (!token.IsCancellationRequested)
        {
            using var client = new TcpClient { NoDelay = true };
            long connectedAt = 0;
            try
            {
                await client.ConnectAsync(Options.JoinServerAddress, Options.JoinServerPort, token).ConfigureAwait(false);
                connectedAt = Environment.TickCount64;
                if (suppressedFailures > 0)
                    Log.Packet($"[Connection] {suppressedFailures} further JoinServer connection failures suppressed before TCP connection");
                suppressedFailures = 0;
                Log.Info("[Connection] JoinServer TCP connected");
                await RunConnectedJoinLinkAsync(client, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
            {
                if (token.IsCancellationRequested) return;
                long now = Environment.TickCount64;
                if (lastWarning == 0 || now - lastWarning >= 60_000)
                {
                    Log.Warn($"[Connection] JoinServer TCP unavailable: {error.GetType().Name}" +
                        (suppressedFailures == 0 ? string.Empty : $" ({suppressedFailures} further failures suppressed)"));
                    suppressedFailures = 0;
                    lastWarning = now;
                }
                else suppressedFailures++;
            }
            if (token.IsCancellationRequested) return;
            long connectedMilliseconds = connectedAt == 0 ? 0 : Environment.TickCount64 - connectedAt;
            failures = NextJoinFailureCount(failures, connectedMilliseconds);
            if (connectedMilliseconds >= HeartbeatTimeoutMs) lastWarning = 0;
            try { await Task.Delay(JoinRetryDelayMilliseconds(failures), token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        }
    }

    private async Task RunConnectedJoinLinkAsync(TcpClient client, CancellationToken token)
    {
        var queue = new JoinLinkSendQueue();
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(token);
        NetworkStream stream = client.GetStream();
        Task sender = Task.CompletedTask;
        Task reader = Task.CompletedTask;
        try
        {
            lock (_joinLinkSync)
            {
                _joinLink = client;
                _joinSendQueue = queue;
                Volatile.Write(ref _joinLinkConnected, 1);
            }
            MarkStatusDirty();
            RefreshHeartbeatStates();
            sender = queue.RunAsync(stream, connected.Token);
            reader = ReadJoinLinkAsync(stream, connected.Token);
            Task ended = await Task.WhenAny(sender, reader).ConfigureAwait(false);
            await ended.ConfigureAwait(false);
        }
        finally
        {
            lock (_joinLinkSync)
            {
                Volatile.Write(ref _joinLinkConnected, 0);
                _joinSendQueue = null;
                _joinLink = null;
            }
            MarkStatusDirty();
            queue.Close();
            connected.Cancel();
            client.Dispose();
            try { await Task.WhenAll(sender, reader).ConfigureAwait(false); }
            catch (Exception error) when (error is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
            RefreshHeartbeatStates();
        }
    }

    private async Task ReadJoinLinkAsync(Stream stream, CancellationToken token)
    {
        var frames = new JoinLinkFrameReader();
        byte[] buffer = new byte[4096];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
                frames.Append(buffer.AsSpan(0, read), (frame, size) =>
                    // Native verdict (2026-10-30 static round): the JS link's
                    // frame callback slot (off_1400230E0+0x100020) holds
                    // sub_14000E880 = nullsub - the native frames, size-gates
                    // and DISCARDS every legal JS->CS frame. Same here: log
                    // and drop, no dispatch.
                    Log.Packet($"[Connection] JS frame received (Header: {frame[0]:x}, Size: {size}); native callback is nullsub - dropped"));
        }
        catch (InvalidDataException error)
        {
            // Returning ends the connected task and clears the TCP gate.
            Log.Warn(error.Message);
        }
    }

    private void ForwardHardwareId(ClientSession session)
    {
        byte[] packet = new byte[93];
        packet[0] = 0xC1; packet[1] = 93; packet[2] = 0x50;
        byte[] address = Encoding.ASCII.GetBytes(session.Address.ToString());
        if (address.Length > 15) return; // listener is IPv4-only
        address.CopyTo(packet, 3);
        Encoding.ASCII.GetBytes(session.Hwid.AsSpan(), packet.AsSpan(19, 74));
        TcpClient? overflowed = null;
        lock (_joinLinkSync)
        {
            if (_joinLink is null || _joinSendQueue is null || !JoinLinkConnected) return;
            if (!_joinSendQueue.TryEnqueue(packet))
            {
                Volatile.Write(ref _joinLinkConnected, 0);
                _joinSendQueue.Close();
                overflowed = _joinLink;
            }
        }
        if (overflowed is not null)
        {
            // No network IO under the lock or on the normal HWID receive path.
            overflowed.Dispose();
            MarkStatusDirty();
            RefreshHeartbeatStates();
            Log.Warn($"[Connection] Max msg size (Type: 2, Capacity: {JoinLinkSendQueue.DefaultCapacityBytes}); JoinServer link closed");
        }
    }
}
