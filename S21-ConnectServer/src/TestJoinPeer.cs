using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MuServer.Protocol;

namespace MuServer.ConnectServer;

/// <summary>Loopback JS peer that captures frames and can lose/recover its listener.</summary>
internal sealed class TestJoinPeer : IDisposable
{
    private readonly object _sync = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentQueue<byte[]> _frames = new();
    private TcpListener _listener;
    private TcpClient? _activeClient;
    private bool _available = true;
    private readonly Task _run;
    private int _connections;
    public int Port { get; }
    public int Connections => Volatile.Read(ref _connections);
    public byte[][] Frames => _frames.ToArray();
    public void Send(byte[] packet)
    {
        lock (_sync)
        {
            (_activeClient ?? throw new InvalidOperationException("No CS connection")).GetStream().Write(packet);
        }
    }
    public TestJoinPeer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _run = Run();
    }
    public void Pause()
    {
        lock (_sync)
        {
            _available = false;
            _listener.Stop();
            _activeClient?.Dispose();
        }
    }
    public void Resume()
    {
        lock (_sync)
        {
            if (_available || _cts.IsCancellationRequested) return;
            _listener = new TcpListener(IPAddress.Loopback, Port);
            _listener.Start();
            _available = true;
        }
    }
    private async Task Run()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                TcpListener? listener;
                lock (_sync) { listener = _available ? _listener : null; }
                if (listener is null)
                {
                    await Task.Delay(10, _cts.Token).ConfigureAwait(false);
                    continue;
                }
                client = await listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                lock (_sync)
                {
                    if (!_available || !ReferenceEquals(_listener, listener))
                    {
                        client.Dispose();
                        continue;
                    }
                    _activeClient = client;
                }
                Interlocked.Increment(ref _connections);
                var decoder = new MuPacketStreamDecoder(0x1000, skipLeadingGarbage: false, allowDevsFrame: false);
                byte[] bytes = new byte[4096];
                int read;
                while ((read = await client.GetStream().ReadAsync(bytes, _cts.Token).ConfigureAwait(false)) != 0)
                {
                    decoder.Append(bytes.AsSpan(0, read));
                    while (decoder.TryRead(out MuPacketFrame? frame))
                    {
                        if (frame is not null) _frames.Enqueue(frame.Raw.ToArray());
                    }
                }
            }
            catch (Exception error) when (error is OperationCanceledException or IOException or SocketException or ObjectDisposedException or InvalidOperationException)
            {
                if (_cts.IsCancellationRequested) return;
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_activeClient, client)) _activeClient = null;
                }
                client?.Dispose();
            }
        }
    }
    public void Dispose()
    {
        _cts.Cancel();
        Pause();
        _run.GetAwaiter().GetResult();
        _cts.Dispose();
    }
}
