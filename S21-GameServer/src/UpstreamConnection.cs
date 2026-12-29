using System.Net;
using System.Net.Sockets;
using MuServer.Protocol;

namespace MuServer.GameServer;

/// <summary>
/// Outbound upstream connection (GameServer is the connector to
/// DataServer/JoinServer/EXDataServer). Capture-first: connect, optionally
/// send the evidenced <c>C1 3A 00</c> registration, then decode + census every
/// incoming frame and reconnect on drop. Direction is intentionally the
/// inverse of the DataServer/JoinServer/EXDataServer listeners.
/// </summary>
internal sealed class UpstreamConnection : IAsyncDisposable
{
    private readonly string _name;
    private readonly string _address;
    private readonly int _port;
    private readonly bool _sendRegistration;
    private readonly GameServerConfig _config;
    private readonly ServerLog _log;
    private readonly HeadCensus _census;
    private readonly int _reconnectDelayMs;
    private byte _upstreamRegistrationId;
    private TcpClient? _client;
    // ★ 2026-09-24 第七十九轮修 §四-25：去掉 readonly —— 解码器必须**每次重连重建**。
    //   原先它是只读字段、重连 while 内从不重建 ⇒ 旧连接的**半帧字节会前缀进新连接的流**
    //   （对照 ClientListener 每会话新建解码器，那才是正确写法）。
    //   ⚠ MuPacketStreamDecoder 没有 Reset/Clear（只有 Append/TryRead/BufferedBytes），
    //   而它在 Common/Protocol 是**六服共用件** ⇒ 不动它，改为在本服侧重建。
    private MuPacketStreamDecoder _decoder = new(0x8000);

    /// <summary>
    /// ★ 第一百零二轮修 §四-40④：发送锁 —— <see cref="SendToUpstream"/> 从**每个会话各自的接收线程**
    /// 被调（JG 登录 / DG 角色帧族），与重连环的注册帧并发写同一条 TCP 流。
    /// NetworkStream.Write 不保证原子（大载荷 / 缓冲满时会多次 syscall）⇒ 并发裸写可帧交错，
    /// 交错帧对上游即坏帧。注册帧走同一扇门（连接建立的瞬间恰是最早的并发窗口）。
    /// </summary>
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    public UpstreamConnection(
        string name,
        string address,
        int port,
        bool sendRegistration,
        GameServerConfig config,
        ServerLog log,
        HeadCensus census,
        int reconnectDelayMs)
    {
        _name = name;
        _address = address;
        _port = port;
        _sendRegistration = sendRegistration;
        _config = config;
        _log = log;
        _census = census;
        _reconnectDelayMs = reconnectDelayMs;
    }

    public string Name => _name;

    public bool Connected => _client?.Connected == true;

    /// <summary>
    /// Raised for every inbound frame from this upstream, after census accounting.
    /// Slice-2 tail uses it on the JoinServer link to route login replies back to the client.
    /// </summary>
    public event Action<string, byte[]>? FrameReceived;
    internal event Action<string>? ConnectionEstablished;

    /// <summary>Fire-and-forget upstream send (join frames, count updates, ...). No-op when disconnected.</summary>
    public void SendToUpstream(byte[] payload) => TrySendToUpstream(payload);

    /// <summary>Only reports socket submission; DEVS saves have no database acknowledgement.</summary>
    public bool TrySendToUpstream(byte[] payload)
    {
        TcpClient? client = _client;
        if (client?.Connected != true)
        {
            _log.Warn($"[{_name}] send skipped: not connected ({payload.Length} bytes)");
            return false;
        }

        try
        {
            if (!_sendGate.Wait(TimeSpan.FromSeconds(5)))
            {
                _log.Warn($"[{_name}] send timed out waiting for the sender gate");
                return false;
            }
            try
            {
                NetworkStream stream = client.GetStream();
                stream.WriteTimeout = 5000;
                stream.Write(payload, 0, payload.Length);
            }
            finally
            {
                _sendGate.Release();
            }

            _log.Packet($"[{_name}] tx {payload.Length}B hex={Convert.ToHexString(payload)}");
            return true;
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
            _log.Warn($"[{_name}] send failed: {exception.Message}");
            return false;
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // ★ 第七十九轮：每次连接尝试都从**空**解码器起（理由见字段注释）。
                _decoder = new MuPacketStreamDecoder(0x8000);
                var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
                _client = client;
                await client.ConnectAsync(_address, _port, cancellationToken).ConfigureAwait(false);
                _log.Info($"[{_name}] Connected to {_address}:{_port}");
                SendRegistrationIfEnabled(client);
                ConnectionEstablished?.Invoke(_name);
                await ReceiveLoopAsync(client, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            // ★ 2026-09-24 第七十九轮修 §四-25：过滤器原先只接 IOException / SocketException，
            //   而解帧器抛的是 **InvalidDataException**（Common/Protocol 的 MuPacketStreamDecoder
            //   三处：缓冲超限 / 不支持的头 / packetSize < headerSize）⇒ 不被捕获 ⇒ 逃出本 while
            //   ⇒ **该路上游永久不再重连**；且 GameServerHost 关机侧的过滤器同样不接它
            //   ⇒ 从 finally 抛出、最终 Fatal 退出。
            //   ⚠ 这条与 §四-6（客户端侧「坏流该不该杀会话」）**不同**：那边判据缺口未补、仍待与原版对账；
            //   这边是「**重连环不该被一个解码异常终结**」，与本文件既有的加固意图一致，无需对账即可修。
            // ★ 2026-10-31 接入健壮性轮：DisposeAsync 并发释放时 ConnectAsync/ReceiveLoopAsync 会抛
            //   ObjectDisposedException，原先不被接住 ⇒ 逃出 while，重连环被终结（同文件
            //   SendToUpstream :106 的过滤器早已含它，此处是对称补齐）。
            catch (Exception exception) when (exception is IOException or SocketException or InvalidDataException or ObjectDisposedException)
            {
                _log.Warn($"[{_name}] connection error ({exception.GetType().Name}): {exception.Message}");
            }

            _client?.Dispose();
            _client = null;

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(_reconnectDelayMs, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void SendRegistrationIfEnabled(TcpClient client)
    {
        if (!_sendRegistration)
        {
            return;
        }

        try
        {
            byte[] registration = GameProtocol.BuildRegistration(
                new GameProtocol.RegistrationFrame(
                    (byte)(0x01 + (byte)(_upstreamRegistrationId++ & 0x0F)),
                    (ushort)_config.ServerPort,
                    _config.ServerName,
                    (ushort)_config.ServerCode));
            // ★ 第一百零二轮修 §四-40④：注册帧与并发 SendToUpstream 走同一扇发送门。
            _sendGate.Wait();
            try
            {
                client.GetStream().Write(registration, 0, registration.Length);
            }
            finally
            {
                _sendGate.Release();
            }

            _log.Info($"[{_name}] registration sent (C1 3A 00, code={_config.ServerCode}, port={_config.ServerPort})");
        }
        catch (IOException exception)
        {
            _log.Warn($"[{_name}] registration send failed: {exception.Message}");
        }
    }

    private async Task ReceiveLoopAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var buffer = new byte[32 * 1024];
        NetworkStream stream = client.GetStream();
        while (!cancellationToken.IsCancellationRequested)
        {
            int received = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (received == 0)
            {
                _log.Warn($"[{_name}] upstream closed the connection");
                return;
            }

            _decoder.Append(buffer.AsSpan(0, received));
            while (_decoder.TryRead(out MuPacketFrame? frame))
            {
                if (frame is null)
                {
                    continue;
                }

                byte[] raw = frame.Raw;
                _log.Packet($"[{_name}] header=0x{(byte)frame.Header:X2} head=0x{frame.HeadCode:X2} size={frame.Size} hex={frame.ToHex(512)}");
                GameProtocol.HeadObservation observation = GameProtocol.Observe(raw);
                _census.Record(observation.Head, observation.SubHead, observation.Size);
                _log.Info(
                    $"[{_name}][Census] head=0x{observation.Head:X2} " +
                    $"sub={(observation.SubHead is null ? "--" : $"0x{observation.SubHead:X2}")} " +
                    $"size={observation.Size}");

                try
                {
                    FrameReceived?.Invoke(_name, raw);
                }
                catch (Exception exception)
                {
                    // 边界：一条坏帧只能作废这一帧，不能打死读循环 —— 原先的类型过滤器放过了
                    // IndexOutOfRangeException / ArgumentException，while 直接退出且不再重连。
                    _log.Warn(
                        $"[{_name}] frame handler failed ({exception.GetType().Name}): {exception.Message}");
                }
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        _client = null;
        return ValueTask.CompletedTask;
    }
}
