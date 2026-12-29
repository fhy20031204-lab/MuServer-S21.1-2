using System.Net.Sockets;
using System.Threading.Channels;
using MuServer.Protocol;

namespace MuServer.ChatServer;

internal sealed class UpstreamConnection(
    string name,
    string host,
    int port,
    ushort chatListenPort,
    byte registrationId,
    ServerLog log,
    Func<UpstreamConnection, MuPacketFrame, ValueTask> packetHandler,
    // Test-only hook: a tiny send buffer makes loopback backpressure deterministic.
    int sendBufferSize = 0) : IAsyncDisposable
{
    internal const int MaximumPendingBytes = 0x80000;
    private const int WsaTimedOut = 10060;
    private const int WsaConnectionReset = 10054;
    private readonly object _stateSync = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private TcpClient? _client;
    private NetworkStream? _stream;
    private OutboundPump? _pump;
    private bool _connected;
    private bool _disposed;
    private bool _failureIntroLogged;

    public string Name { get; } = name;
    public bool Connected => Volatile.Read(ref _connected);

    internal int PendingSendBytes
    {
        get
        {
            OutboundPump? pump;
            lock (_stateSync)
            {
                pump = _pump;
            }

            return pump?.PendingBytes ?? 0;
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // Linking the owned source makes DisposeAsync stop the reconnect loop even
        // when the caller's lifetime token is never cancelled.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _disposeCts.Token);
        CancellationToken token = linked.Token;
        while (!token.IsCancellationRequested)
        {
            TcpClient? client = null;
            NetworkStream? stream = null;
            OutboundPump? pump = null;
            try
            {
                client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
                if (sendBufferSize > 0)
                {
                    client.Client.SendBufferSize = sendBufferSize;
                }

                lock (_stateSync)
                {
                    _client = client;
                }

                await client.ConnectAsync(host, port, token).ConfigureAwait(false);
                stream = client.GetStream();
                pump = new OutboundPump(client.Client, log);
                lock (_stateSync)
                {
                    _stream = stream;
                    _pump = pump;
                }

                Volatile.Write(ref _connected, true);
                _failureIntroLogged = false;
                log.Info($"[{Name}] connected to {host}:{port}");
                pump.Start();
                await SendAsync(ChatProtocol.BuildRegistration(chatListenPort, registrationId), token)
                    .ConfigureAwait(false);
                log.Info($"[{Name}] registration sent (id={registrationId}, chat-port={chatListenPort})");
                await ReceiveLoopAsync(stream, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                log.Warn($"[Connection] recv() failed with error: {WsaTimedOut}");
            }
            catch (SocketException exception)
            {
                // Native sub_140009AB0. The original LOG of a real deployment is 99.98%
                // this single line (5,075 x "connect() failed with error: 10061"), so the
                // error code - the only thing that tells an operator "EXDS is not up" -
                // must survive. The native line carries no link name; the one-shot intro
                // below is the local disambiguator (report #31 A-07).
                ReportLinkFailure(exception, connectPhase: true);
            }
            catch (LinkClosedException)
            {
                // Native recv() == 0: no error line, the link is simply closed.
                ReportLinkFailure(null, connectPhase: false);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or
                                               ObjectDisposedException)
            {
                ReportLinkFailure(exception, connectPhase: false);
            }
            finally
            {
                Volatile.Write(ref _connected, false);
                lock (_stateSync)
                {
                    if (ReferenceEquals(_stream, stream))
                    {
                        _stream = null;
                    }

                    if (ReferenceEquals(_client, client))
                    {
                        _client = null;
                    }

                    if (ReferenceEquals(_pump, pump))
                    {
                        _pump = null;
                    }
                }

                pump?.RequestStop();
                stream?.Dispose();
                client?.Dispose();
                if (pump is not null)
                {
                    await pump.WaitForStopAsync().ConfigureAwait(false);
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OutboundPump? pump;
        TcpClient? client;
        lock (_stateSync)
        {
            pump = _pump;
            client = _client;
        }

        if (pump is null)
        {
            throw new IOException($"{Name} is not connected.");
        }

        // The native send path copies the frame into the object-owned pending
        // buffer only when the socket would block; owning the bytes here also
        // keeps callers free to reuse their arrays.
        byte[] copy = packet.ToArray();
        if (!pump.TryEnqueue(copy, out int pendingAfter, out bool overflow))
        {
            if (!overflow)
            {
                throw new IOException($"{Name} is not connected.");
            }

            // NATIVE-QUIRK(0x140009FF0): the overflow Type byte is judged by whether
            // bytes were already pending BEFORE this frame (1) or not (2), matching
            // the native queue-state branch - not by any size threshold.
            int pendingBefore = pendingAfter - copy.Length;
            int type = pendingBefore > 0 ? 1 : 2;
            log.Warn($"[Connection] Max msg size (Type: {type}, Size: {pendingAfter})");
            pump.RequestStop();
            // 29 号窄窗①：溢出处置只 Dispose 与该 pump 同代的 client。此前在
            // RequestStop 之后二次读 _client，若链路恰好断开重连，读到的是新链
            // 并把它误杀（receive loop 的 finally 有 ReferenceEquals 同代守卫，
            // 这里之前没有）。TcpClient.Dispose 幂等，旧链被 finally 先行处置亦无害。
            client?.Dispose();
            throw new IOException($"{Name} send queue exceeded {MaximumPendingBytes} bytes.");
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Native wording first (sub_140009AB0 / sub_140009C70), because the error code is the
    /// only diagnostic the original LOG ever carried. The link name is emitted once per
    /// outage so a two-link server stays diagnosable without prefixing every retry line.
    /// </summary>
    private void ReportLinkFailure(Exception? exception, bool connectPhase)
    {
        if (!_failureIntroLogged)
        {
            _failureIntroLogged = true;
            log.Info($"[{Name}] link to {host}:{port} is down; retrying every 10 seconds");
        }

        if (exception is SocketException socketException)
        {
            log.Warn(connectPhase
                ? $"[Connection] connect() failed with error: {socketException.NativeErrorCode}"
                : $"[Connection] recv() failed with error: {socketException.NativeErrorCode}");
            return;
        }

        if (exception is null)
        {
            return;
        }

        log.Warn($"[{Name}] {exception.Message}; reconnecting in 10 seconds");
    }

    private async Task ReceiveLoopAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var decoder = new ChatPacketStreamDecoder(maximumPacketSize: 0x80000);
        byte[] receiveBuffer = new byte[8192];
        while (!cancellationToken.IsCancellationRequested)
        {
            // H-11 (upstream leg): native sub_140009C70 recv()s into
            // 0x80000 - backlog, so the upstream receive backlog never overflows its
            // fixed buffer either. Cap the read to the decoder headroom like the
            // client leg does (sub_140015A60); wire-declared long-header sizes are
            // <= 0xFFFF, so the waiting branch below is defensive only.
            int headroom = 0x80000 - decoder.BufferedBytes;
            if (headroom <= 0)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                continue;
            }

            int received;
            try
            {
                received = await stream.ReadAsync(
                    receiveBuffer.AsMemory(0, Math.Min(receiveBuffer.Length, headroom)),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Native sub_140009C70: "[Connection] recv() failed with error: %d" then
                // the link is torn down.
                log.Warn($"[Connection] recv() failed with error: {exception.NativeErrorCode}");
                throw;
            }
            catch (IOException exception) when (!cancellationToken.IsCancellationRequested)
            {
                log.Warn($"[Connection] recv() failed with error: {WsaConnectionReset}");
                throw new IOException(exception.Message, exception);
            }

            if (received == 0)
            {
                throw new LinkClosedException();
            }

            decoder.Append(receiveBuffer.AsSpan(0, received));
            MuPacketFrame? frame = null;

            // Native logs "[Connection] Protocol size error (Header, Size, Head)" and then
            // drops the upstream link (sub_140009C70.c:55-65); keep that grep surface
            // before the throw tears the connection down (CHAT2-H-12).
            bool TryReadNext()
            {
                try
                {
                    return decoder.TryRead(out frame);
                }
                catch (InvalidDataException)
                {
                    if (decoder.TryTakeSizeRejection(out byte badHeader, out int badSize, out byte badHead, out _))
                    {
                        log.Warn($"[Connection] Protocol size error " +
                            $"(Header: {badHeader:x}, Size: {badSize}, Head: {badHead:x})");
                    }
                    else if (decoder.InvalidHeaderRejected)
                    {
                        // Native sub_140009C70: "[Connection] Protocol header error (Header: %x)".
                        log.Warn($"[Connection] Protocol header error (Header: {decoder.LastInvalidHeader:x})");
                    }

                    throw;
                }
            }

            while (TryReadNext())
            {
                if (frame is not null)
                {
                    try
                    {
                        await packetHandler(this, frame).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        log.Warn(
                            $"[{Name}] packet handler rejected head=0x{frame.HeadCode:X2}: {exception.Message}");
                    }
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_stateSync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Volatile.Write(ref _connected, false);
        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        NetworkStream? stream;
        TcpClient? client;
        OutboundPump? pump;
        lock (_stateSync)
        {
            stream = _stream;
            client = _client;
            pump = _pump;
            _stream = null;
            _client = null;
            _pump = null;
        }

        pump?.RequestStop();
        stream?.Dispose();
        client?.Dispose();
        if (pump is not null)
        {
            await pump.WaitForStopAsync().ConfigureAwait(false);
        }

        _disposeCts.Dispose();
    }

    private sealed class OutboundPump
    {
        private readonly Socket _socket;
        private readonly ServerLog _log;
        private readonly object _sync = new();
        private readonly Channel<byte[]> _queue = Channel.CreateUnbounded<byte[]>(
            new UnboundedChannelOptions { SingleReader = true });
        private readonly CancellationTokenSource _stopCts = new();
        private Task _task = Task.CompletedTask;
        private int _pendingBytes;
        private int _failureReported;
        private bool _stopped;

        public OutboundPump(Socket socket, ServerLog log)
        {
            _socket = socket;
            _log = log;
        }

        public int PendingBytes
        {
            get
            {
                lock (_sync)
                {
                    return _pendingBytes;
                }
            }
        }

        public void Start()
        {
            _task = PumpAsync();
        }

        public bool TryEnqueue(byte[] packet, out int pendingAfter, out bool overflow)
        {
            lock (_sync)
            {
                pendingAfter = _pendingBytes + packet.Length;
                if (_stopped)
                {
                    overflow = false;
                    return false;
                }

                overflow = pendingAfter > MaximumPendingBytes;
                if (overflow)
                {
                    return false;
                }

                if (!_queue.Writer.TryWrite(packet))
                {
                    return false;
                }

                _pendingBytes = pendingAfter;
                return true;
            }
        }

        private async Task PumpAsync()
        {
            try
            {
                await foreach (byte[] packet in _queue.Reader.ReadAllAsync(_stopCts.Token).ConfigureAwait(false))
                {
                    int offset = 0;
                    while (offset < packet.Length)
                    {
                        int sent = await _socket
                            .SendAsync(packet.AsMemory(offset), SocketFlags.None, _stopCts.Token)
                            .ConfigureAwait(false);
                        if (sent <= 0)
                        {
                            throw new IOException("socket send returned zero bytes");
                        }

                        offset += sent;
                        lock (_sync)
                        {
                            _pendingBytes -= sent;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (_stopCts.IsCancellationRequested)
            {
            }
            catch (Exception exception) when (exception is SocketException or IOException or ObjectDisposedException)
            {
                if (_stopCts.IsCancellationRequested)
                {
                    return;
                }

                ReportFailure(exception);
            }
            catch (Exception exception)
            {
                if (!_stopCts.IsCancellationRequested)
                {
                    ReportFailure(exception);
                }
            }
        }

        private void ReportFailure(Exception exception)
        {
            if (Interlocked.Exchange(ref _failureReported, 1) != 0)
            {
                return;
            }

            int error = exception is SocketException socketException ? socketException.NativeErrorCode : 0;
            _log.Warn($"[Connection] send() failed with error: {error}");
            try
            {
                _socket.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void RequestStop()
        {
            lock (_sync)
            {
                if (_stopped)
                {
                    return;
                }

                _stopped = true;
            }

            _queue.Writer.TryComplete();
            try
            {
                _stopCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public async Task WaitForStopAsync()
        {
            try
            {
                await _task.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }
    }
}

/// <summary>Native recv() == 0: the peer closed the link without an error code.</summary>
internal sealed class LinkClosedException() : IOException("Remote endpoint closed the connection.");
