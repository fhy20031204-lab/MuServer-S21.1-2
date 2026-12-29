using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MuServer.Protocol;

namespace MuServer.ChatServer;

internal sealed class ChatServerHost : IAsyncDisposable
{
    // Native admits a new socket while n9999 < 9999 (sub_140016A90.c:14) even though
    // its object table indexes run 0..9999; the two numbers stay separate (CHAT2-F-17).
    private const int MaximumClients = 9999;
    private const int ClientSlotCount = 10000;
    // Native sub_140016A90 hands out connection indexes in [0, 9999]: the
    // recycle pool (sub_14000C8B0, isolation threshold 0x2710 ms) first, then
    // a ring scan of the object table. A monotonic id would drift past the
    // native domain and wrap the 16-bit self index in the 0x02 member list
    // (CHAT2-G-09 / K3-10 / L-01).
    private static readonly TimeSpan SlotReuseIsolation = TimeSpan.FromSeconds(10);
    // Report #31 N-1: the room-dimension view is an O(R log R) lock-internal sort plus
    // 2 clones per room. It is a monitoring view, not a protocol input, so it is
    // regenerated at most this often instead of on every accept/disconnect/join.
    private static readonly TimeSpan RoomSnapshotInterval = TimeSpan.FromSeconds(5);

    private readonly ChatServerOptions options;
    private readonly ServerLog log;
    private readonly ConcurrentDictionary<int, ClientSession> _clients = new();
    private readonly ConcurrentDictionary<long, Task> _clientTasks = new();
    private readonly ConcurrentDictionary<IPAddress, int> _connectionsPerIp = new();
    private readonly PacketInspector _inspector;
    private readonly ChatRoomRegistry _rooms = new();
    private readonly IpAccessManager _ipAccess = new();
    private readonly List<TcpListener> _listeners = new();
    private readonly object _statusSync = new();
    // N-14: guarded only by the status.json write itself (temp write + rename), never
    // by the projection lock that the client path also takes.
    private readonly object _statusWriteSync = new();
    private readonly object _slotSync = new();
    private readonly Dictionary<int, DateTime> _releasedSlots = [];
    private readonly string _runtimeDirectory;
    private UpstreamConnection? _dataServer;
    private UpstreamConnection? _joinServer;
    private long _nextClientTaskId;
    private int _boundPort;
    private string? _statusPath;

    private long _idleTicksSinceStatusWrite;
    // Report #31 A-03: one flag per pump. A single shared flag let whichever pump
    // ticked last overwrite the other's degraded marker, so a dead 10 s sweep or a
    // dead 1 s reap looked like a healthy server.
    private volatile bool _idleStatusDegraded;
    private volatile bool _cleanupStatusDegraded;
    // C7-07: the projection, its timestamp and the dirty flag are read and written by
    // the accept thread, both receive loops and both pumps. They used to live outside
    // any lock, so a concurrent MarkRoomsDirty could be swallowed by a snapshot in
    // flight and rooms[] stayed stale for up to 5 s. All three are guarded by
    // _statusSync now.
    private IReadOnlyList<ChatRoomRegistry.RoomView> _roomSnapshot = [];
    private DateTime _roomSnapshotUtc = DateTime.MinValue;
    private bool _roomsDirty = true;
    private long _statusWriteFailures;
    private DateTime _statusFailureReportedUtc = DateTime.MinValue;

    // 低-8: the connections / ipAccess / rooms tables are the only O(n) parts of
    // status.json. Each segment is serialized once per content version and reused as
    // raw JSON for every other write, and a byte-identical payload skips the disk
    // write entirely. Bumped with Interlocked at every mutation that changes the
    // connections table (add/remove/join/keepalive); IpAccessManager keeps its own.
    private static readonly JsonSerializerOptions StatusJsonOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions StatusFragmentJsonOptions = new();
    private long _connectionsVersion;
    private readonly object _statusCacheSync = new();
    private (long Version, string Json)? _connectionsCache;
    private (long Version, string Json)? _ipAccessCache;
    private (object Snapshot, string Json)? _roomsCache;
    private string? _lastStatusPayload;

    public ChatServerHost(ChatServerOptions options, ServerLog log, string? runtimeDirectory = null)
    {
        this.options = options;
        this.log = log;
        _inspector = new PacketInspector(log);
        // Wired here, not in RunAsync: the registry seam must already be live for any
        // caller (including the gap bench) that exercises a table primitive before the
        // listen loop starts.
        _rooms.NativeInfo = log.Info;
        _rooms.NativeWarn = log.Warn;
        _runtimeDirectory = runtimeDirectory ?? Path.Combine(AppContext.BaseDirectory, "runtime");
    }

    /// <summary>
    /// Test seam for the pump-survival regression (report #29 "monitor pumps without
    /// fallback"): when non-null, the next idle tick throws it before doing any work
    /// and the field resets. Never set in production.
    /// </summary>
    internal volatile Exception? ThrowInNextIdleTickForTest;

    /// <summary>Test seam for the cleanup-pump degradation marker (report #31 A-03).</summary>
    internal volatile Exception? ThrowInNextCleanupTickForTest;

    /// <summary>Test seam for the ip-control orphan regression (C7-11): when non-null,
    /// the next claimed batch throws it before any command is applied.</summary>
    internal volatile Exception? ThrowInNextIpControlForTest;

    public int BoundPort
    {
        get
        {
            int boundPort = Volatile.Read(ref _boundPort);
            if (boundPort > 0)
            {
                return boundPort;
            }

            return _listeners.Count > 0 ? ((IPEndPoint)_listeners[0].LocalEndpoint).Port : 0;
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationToken lifetimeToken = lifetime.Token;
        // The native server binds only ChatServerPortTCP. ChatServerPort is the
        // internal port advertised to EXData/JoinServer, not a listening socket.
        // C9-02: native stores ChatServerPortTCP in a WORD (word_14039D2B8) and passes
        // that unsigned short into the listener setup, so 70000 binds as 4464; handing
        // the raw int to TcpListener died with ArgumentOutOfRangeException instead.
        ushort nativeListenPort = NativeTruncatePort(log, options.ListenPort, "ChatServerPortTCP");
        var clientListener = new TcpListener(IPAddress.Any, nativeListenPort);
        clientListener.Start(backlog: 5);
        _listeners.Add(clientListener);
        int listenPort = ((IPEndPoint)clientListener.LocalEndpoint).Port;
        log.Info($"[SocketManager] Server started at port [{listenPort}]");

        Volatile.Write(ref _boundPort, listenPort);
        // Report #31 A-13: the runtime directory is a constructor seam so a test run
        // can never overwrite the status.json of an installed service.
        _statusPath = Path.Combine(_runtimeDirectory, "status.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_statusPath)!);
        WriteStatus("running");

        log.Info(
            $"mode={(options.CaptureOnly ? "capture-only" : "service")} " +
            $"max-ip={options.MaxIpConnection} max-pps={options.MaxPacketPerSecond}");
        log.Info(
            $"discovered dependencies: DataServer={options.DataServerAddress}:{options.DataServerPort}, " +
            $"JoinServer={options.JoinServerAddress}:{options.JoinServerPort}, internal-port={options.ChatServerPort}");

        if (options.CaptureOnly)
            log.Warn("CaptureOnly=1: passive capture; chat responses are disabled.");

        // Report C8 P1-05 / C9-01: the native gate (0x140016130) denies every connection
        // unless ControlIPActive is EXACTLY 1. Say it once, loudly, at startup - "reject
        // all" is the opposite of what the old rewrite did with the same ini value.
        if (!options.CaptureOnly && !options.ControlIpActive)
        {
            log.Warn(options.ControlIpDisabledAllowsAll
                ? $"[IP control] ControlIPActive={options.ControlIpActiveRaw} with ControlIpDisabledAllowsAll=1: admission gate OFF, every address is admitted (non-native)"
                : $"[IP control] ControlIPActive={options.ControlIpActiveRaw} is not the native gate value 1: the native admission gate denies EVERY connection; set ControlIPActive=1 to admit 0x50-authorized addresses");
        }

        if (!options.WrapDataServerResponses)
        {
            // N-11: native B740 always inserts the 0xE1 return-type byte; turning this
            // switch off sends bare frames and breaks upstream byte-compatibility.
            log.Warn("[DataServer] WrapDataServerResponses=0: upstream frames are sent without the native 0xE1 byte (non-native, debug only)");
        }

        Task[] backgroundTasks =
        [
            CleanupLoopAsync(lifetimeToken),
            IdleLoopAsync(lifetimeToken),
            .. StartUpstreams(lifetimeToken),
        ];

        try
        {
            var acceptTasks = _listeners
                .ToDictionary(l => l, l => l.AcceptTcpClientAsync(lifetimeToken).AsTask());
            while (!lifetimeToken.IsCancellationRequested)
            {
                Task<TcpClient> completed = await Task.WhenAny(acceptTasks.Values).ConfigureAwait(false);
                TcpListener completedListener = acceptTasks
                    .First(kv => ReferenceEquals(kv.Value, completed)).Key;
                try
                {
                    TcpClient client = await completed.ConfigureAwait(false);
                    TrackClient(client, lifetimeToken);
                }
                catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
                {
                    // A single failed accept (for example WSAECONNRESET on a
                    // half-open connection) must not stop the listener.
                    log.Warn($"[SocketManager] accept failed: {exception.Message}");
                    if (lifetimeToken.IsCancellationRequested)
                    {
                        break;
                    }
                }

                if (lifetimeToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    acceptTasks[completedListener] = completedListener.AcceptTcpClientAsync(lifetimeToken).AsTask();
                }
                catch (Exception exception) when (exception is SocketException or ObjectDisposedException or
                                                   InvalidOperationException)
                {
                    // A stopped listener cannot be re-armed; exit cleanly instead of
                    // letting the accept failure escape RunAsync.
                    log.Warn($"[SocketManager] listener stopped: {exception.Message}");
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested)
        {
        }
        finally
        {
            lifetime.Cancel();
            foreach (TcpListener listener in _listeners)
            {
                try
                {
                    listener.Stop();
                }
                catch (SocketException)
                {
                }
            }

            foreach (ClientSession session in _clients.Values)
            {
                session.Dispose();
            }

            Task[] clientTasks = _clientTasks.Values.ToArray();
            if (clientTasks.Length > 0)
            {
                try
                {
                    await Task.WhenAll(clientTasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    log.Warn($"Timed out waiting for {clientTasks.Length} client task(s) to exit.");
                }
                catch (Exception exception)
                {
                    log.Warn($"One or more client tasks ended with an error: {exception.Message}");
                }
            }

            try
            {
                await Task.WhenAll(backgroundTasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                log.Warn($"One or more background tasks ended with an error: {exception.Message}");
            }

            WriteStatus("stopped");
            log.Info("ChatServer stopped.");
        }
    }

    private void TrackClient(TcpClient client, CancellationToken cancellationToken)
    {
        TrackClientTask(HandleAcceptedClientAsync(client, cancellationToken));
    }

    /// <summary>
    /// Native sub_140016A90 semantics over [0, 9999]: a released slot rejoins
    /// the pool and is preferred again only after the 10s isolation
    /// (sub_14000C8B0 threshold 0x2710, longest-idle first); otherwise the
    /// smallest free slot is taken (the native ring scan over the object
    /// table). Returns -1 only when every slot is live, which the 9999 gate
    /// in the caller already prevents.
    /// </summary>
    // NATIVE-QUIRK(sub_140016A90/sub_14000C8B0): released slots are quarantined for
    // 0x2710 ms before reuse, mirroring the native recycle pool; ids span 0..9999.
    private int AllocateClientSlot()
    {
        lock (_slotSync)
        {
            DateTime now = DateTime.UtcNow;
            for (int slot = 0; slot < ClientSlotCount; slot++)
            {
                if (_clients.ContainsKey(slot))
                {
                    continue;
                }

                if (_releasedSlots.TryGetValue(slot, out DateTime released) &&
                    now - released < SlotReuseIsolation)
                {
                    continue;
                }

                _releasedSlots.Remove(slot);
                return slot;
            }

            // Every free slot is still inside the isolation window: the native
            // ring scan reuses such a slot immediately (it only checks the
            // object-in-use flag), so fall back to the smallest free slot.
            for (int slot = 0; slot < ClientSlotCount; slot++)
            {
                if (!_clients.ContainsKey(slot))
                {
                    _releasedSlots.Remove(slot);
                    return slot;
                }
            }

            return -1;
        }
    }

    private void ReleaseClientSlot(int slot)
    {
        lock (_slotSync)
        {
            _releasedSlots[slot] = DateTime.UtcNow;
        }
    }

    /// <summary>Marks the cached status.json room projection stale (C7-07).</summary>
    private void MarkRoomsDirty()
    {
        lock (_statusSync)
        {
            _roomsDirty = true;
        }
    }

    private void TrackClientTask(Task task)
    {
        long taskId = Interlocked.Increment(ref _nextClientTaskId);
        _clientTasks[taskId] = task;
        _ = ObserveClientTaskAsync(taskId, task);
    }

    private async Task ObserveClientTaskAsync(long taskId, Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            log.Warn($"[ClientTask] unhandled error: {exception}");
        }
        finally
        {
            _clientTasks.TryRemove(taskId, out _);
        }
    }

    private async Task HandleAcceptedClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        IPAddress address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        // NATIVE-QUIRK(fnCondition 0x140016130), corrected 2026-11-05 by live RPM +
        // connect probe against the MUPAK native process (build/chat-l14-20261104):
        // the callback is
        //   result = false;                       // 0 = CF_ACCEPT
        //   if (ControlIPActive == 1) { if (miss || mark==0) return true; }  // 1 = CF_REJECT
        //   return result;
        // i.e. the _BOOL8 return feeds WSAAccept's CF_REJECT(1)/CF_ACCEPT(0) contract.
        // Native semantics: ==1 -> 0x50 whitelist (accept only whitelisted marks,
        // counter++/tick-stamp on accept); !=1 -> the gate short-circuits to CF_ACCEPT
        // and EVERY connection is admitted. The rewrite keeps deny-all for !=1 as a
        // deliberate hardening (a rollback written with the familiar "0" must not
        // become a wide-open chat server); ControlIpDisabledAllowsAll=1 restores the
        // native allow-all shape. The deny path prints nothing native-side, so the
        // startup banner carries the operational warning and the per-connection trace
        // only goes to the opt-in packet surface.
        if (!options.CaptureOnly && !options.ControlIpActive && !options.ControlIpDisabledAllowsAll)
        {
            log.Packet($"[IP control] ControlIPActive={options.ControlIpActiveRaw} denies {address} (rewrite hardening; native would allow-all)");
            client.Dispose();
            return;
        }

        if (options.ControlIpActive && !options.CaptureOnly && !_ipAccess.IsAllowed(address))
        {
            // EX-04 risk 5 escape hatch: an address with no 0x50 admission record usually means
            // the GS/EXDS tail-slot chain failed to deliver one. Strict reject stays the default;
            // ControlIPFallbackAllow=1 degrades to admitting (and says so in the LOG).
            if (!options.ControlIpFallbackAllow)
            {
                log.Warn($"[IP control] rejected unauthorized address {address}");
                client.Dispose();
                return;
            }

            // Legacy LOG is written as Latin1 bytes (ServerLog), so this line must stay
            // pure ASCII: the previous wording carried U+21D2 and CJK and landed in
            // LOG/ as a question-mark run, making the one admission-degrade warning
            // unreadable (report C8 N-04).
            log.Warn(
                $"[IP control] ControlIPFallbackAllow=1 -> degraded admission for unauthorized address {address} " +
                "(no 0x50 admission record)");
        }

        // Native increments ConetCnt / refreshes Tick on the admitting branch of the
        // accept check only (CHAT2-G-03). Report #31: the counter used to be touched
        // BEFORE the two rejection gates below, so status.json showed connections that
        // never entered the object table.
        if (_clients.Count >= MaximumClients)
        {
            log.Warn($"[ObjectManager] client table is full ({MaximumClients}); rejecting {client.Client.RemoteEndPoint}");
            client.Dispose();
            return;
        }

        int ipCount = _connectionsPerIp.AddOrUpdate(address, 1, static (_, count) => count + 1);
        if (options.EnforceIpConnectionLimit && !options.CaptureOnly && ipCount > options.MaxIpConnection)
        {
            log.Warn($"[IP limit] rejected {client.Client.RemoteEndPoint}; count={ipCount}");
            DecrementIp(address);
            client.Dispose();
            return;
        }

        _ipAccess.TouchAccepted(address);

        client.NoDelay = true;
        int id = AllocateClientSlot();
        if (id < 0)
        {
            // Native sub_140016A90 returns -1 and the accept thread closes the
            // socket without an AddClient/DelClient pair.
            log.Warn($"[ObjectManager] no free client slot; rejecting {client.Client.RemoteEndPoint}");
            DecrementIp(address);
            client.Dispose();
            return;
        }

        ClientSession? session = null;
        // Registration, the add log and the status write are all inside this try so
        // that any failure before or during the receive loop runs the cleanup
        // exactly once. A logging/status failure must never leak the client table
        // entry, the per-IP counter or the socket.
        try
        {
            session = new ClientSession(id, client, options.MaximumPacketSize);
            // Native sub_140015240 overflow surface (report #31 A-08).
            session.SendOverflow = (type, size) => log.Warn(
                $"[SocketManager] Max msg size (Type: {type}, Index: {id}, Size: {size})");
            session.SendFailed = ReportClientSendFailure;
            _clients[id] = session;
            Interlocked.Increment(ref _connectionsVersion);
            log.Info($"[ObjectManager][{id}] AddClient ({session.RemoteAddress})");
            WriteStatus("running");

            await ReceiveLoopAsync(session, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException exception)
        {
            log.Warn($"[Receive] client={id} {exception.Message}");
        }
        catch (SocketException exception)
        {
            log.Warn($"[Receive] client={id} socket={exception.SocketErrorCode}");
        }
        catch (SessionCloseException exception)
        {
            log.Warn($"[Connection] client={id} {exception.Message}");
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidDataException)
        {
            // N-09: a receive backlog past 2x the packet size is a decoder-level
            // rejection with no header/size to report. Native sub_140014870 logs a
            // [SocketManager] line on EVERY exit, so this one must not close the
            // socket silently.
            if (session?.Decoder.OverflowRejected == true)
            {
                log.Warn($"[SocketManager] [2] Protocol size error " +
                    $"(Index: {id}, Header: {session.Decoder.OverflowHeader:x}, " +
                    $"Size: {session.Decoder.OverflowBytes}, Head: 0)");
                return;
            }

            // Native sub_140014870 frames the reject as a grep-able SocketManager line,
            // [1] for a size below the minimum and [2] for one above the receive
            // capacity (CHAT2-H-12).
            if (session?.Decoder.TryTakeSizeRejection(
                    out byte badHeader, out int badSize, out byte badHead, out bool tooLarge) == true)
            {
                log.Warn($"[SocketManager] [{(tooLarge ? 2 : 1)}] Protocol size error " +
                    $"(Index: {id}, Header: {badHeader:x}, Size: {badSize}, Head: {badHead:x})");
                return;
            }

            if (session?.Decoder.InvalidHeaderRejected != true)
            {
                return;
            }

            // Report #31 A-01 / the native tail of sub_140014870: the branch depends on
            // the connection state (sess+4). An authenticated session (state >= 2) logs
            // "[SocketManager] Protocol header error (Index, Header)"; an unauthenticated
            // one is NOT logged but has its IP authorization revoked (sub_140004400's
            // "*(BYTE*)(node+140) = 0"), which is what the rewrite already did.
            if (session.RoomMemberIndex is not null)
            {
                log.Warn($"[SocketManager] Protocol header error " +
                    $"(Index: {id}, Header: {session.Decoder.LastInvalidHeader:x})");
                return;
            }

            if (options.ControlIpActive && !options.CaptureOnly)
            {
                _ipAccess.Revoke(address);
                log.Warn($"[IP control] revoked {address} after unauthenticated invalid header");
            }
        }
        finally
        {
            _clients.TryRemove(id, out _);
            Interlocked.Increment(ref _connectionsVersion);
            // Hand the slot to the reuse pool only after the table entry is
            // gone, so no concurrent allocation can observe a half-released
            // connection (native sub_140016EC0 + sub_1400170C0).
            ReleaseClientSlot(id);
            if (session is not null)
            {
                HandleDeparture(session);
            }

            DecrementIp(address);
            client.Dispose();
            // Native sub_140016EC0 prints DelAccountInfo (only when the peer name is
            // non-empty) immediately before DelClient, and both lines carry the
            // inet_ntoa address-only peer string (CHAT2-L-09).
            if (session?.RequestedName is { Length: > 0 } leftName)
            {
                log.Info($"[ObjectManager][{id}] DelAccountInfo [AuthIndex:{session.AuthenticationToken?.ToString() ?? "-1"}][Name:{leftName}]");
            }

            log.Info($"[ObjectManager][{id}] DelClient ({session?.RemoteAddress ?? address})");
            WriteStatus("running");
            session?.Dispose();
        }
    }

    private async Task ReceiveLoopAsync(ClientSession session, CancellationToken cancellationToken)
    {
        byte[] receiveBuffer = new byte[8192];
        NetworkStream stream = session.Client.GetStream();
        bool dumpedRaw = false;
        bool overflowReported = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            // H-11: the native receive leg (sub_140015A60) re-arms WSARecv with
            // len = 9216 - backlog and the framer (sub_140014870) WAITS for an
            // incomplete frame - there is no "backlog too large, disconnect" branch in
            // the original at all. A flooding peer is stopped by the TCP window, not by
            // a decoder exception, because the receive side only ever fills the
            // headroom of the fixed 9216B pending buffer. Cap every read the same way,
            // so the decoder's 2x-size overflow backstop is unreachable from this leg.
            int headroom = options.MaximumPacketSize - session.Decoder.BufferedBytes;
            if (headroom <= 0)
            {
                // Defensive: unreachable in steady state - after a drain the backlog is
                // always an incomplete frame whose declared size is gated to
                // <= MaximumPacketSize, so the backlog stays below the cap. Wait for the
                // drain instead of spinning on a zero-length read.
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                continue;
            }

            int received = await stream
                .ReadAsync(receiveBuffer.AsMemory(0, Math.Min(receiveBuffer.Length, headroom)), cancellationToken)
                .ConfigureAwait(false);
            if (received == 0)
            {
                return;
            }

            if (!dumpedRaw)
            {
                dumpedRaw = true;
                // First-packet hex carries the client name and ticket, so it belongs on the
                // opt-in packet log surface, not the always-on main LOG (CHAT2-F-06).
                // Report #31: the hex string is only built when the surface is enabled.
                if (log.PacketEnabled)
                {
                    log.Packet($"[Diag] client={session.Id} endpoint={session.RemoteEndPoint} raw[{received}]={Convert.ToHexString(receiveBuffer.AsSpan(0, Math.Min(received, 256)))}");
                }
            }

            session.Decoder.Append(receiveBuffer.AsSpan(0, received));
            while (session.Decoder.TryRead(out MuPacketFrame? frame))
            {
                if (frame is null)
                {
                    continue;
                }

                MuPacketFrame wireFrame = frame;
                EnforcePacketRate(session);

                if (frame.Header is MuPacketHeader.ShortEncrypted or MuPacketHeader.LongEncrypted)
                {
                    if (!ChatDesx.TryUnwrap(frame, out MuPacketFrame? unwrapped) || unwrapped is null)
                    {
                        throw new SessionCloseException(
                            $"Invalid encrypted frame header=0x{(byte)frame.Header:X2} size={frame.Size}.");
                    }

                    frame = unwrapped;
                }

                if (frame.Size >= 2048)
                {
                    // Native sub_14000F180 copies into a 2048-byte dispatch
                    // buffer and rejects packets that do not fit; it closes the
                    // socket without banning the source IP.
                    throw new SessionCloseException($"[Connection] Max msg size (Size: {frame.Size})");
                }

                byte[] decodedRaw = frame.Raw.ToArray();
                ChatProtocol.DecryptClientTransport(decodedRaw);
                frame = new MuPacketFrame(
                    frame.Header,
                    frame.Size,
                    frame.HeaderSize,
                    frame.HeadCode,
                    decodedRaw);
                // Report #31: this used to compute two hex strings (up to 18 KB) per
                // frame even with EnablePacketLog=0, because the interpolation ran
                // before ServerLog could drop the line.
                if (log.PacketEnabled)
                {
                    log.Packet(
                        $"client={session.Id} endpoint={session.RemoteEndPoint} " +
                        $"header=0x{(byte)wireFrame.Header:X2} head=0x{frame.HeadCode:X2} " +
                        $"wire-size={wireFrame.Size} size={frame.Size} encrypted={wireFrame.IsEncrypted} " +
                        $"wire={wireFrame.ToHex()} decoded={frame.ToHex()}");
                }

                if (options.CaptureOnly)
                {
                    await _inspector.InspectAsync(session, frame).ConfigureAwait(false);
                }
                else
                {
                    await HandleClientFrameAsync(session, frame, cancellationToken).ConfigureAwait(false);
                }
            }

            // A short declared size keeps the bytes buffered instead of throwing (CHAT2-H-10),
            // so the native reject line has to be emitted on the waiting leg as well.
            if (session.Decoder.TryTakeSizeRejection(
                    out byte badHeader, out int badSize, out byte badHead, out bool tooLarge))
            {
                log.Warn($"[SocketManager] [{(tooLarge ? 2 : 1)}] Protocol size error " +
                    $"(Index: {session.Id}, Header: {badHeader:x}, Size: {badSize}, Head: {badHead:x})");
            }

            // N-09: the backlog-overflow rejection is recorded by the decoder and
            // rethrown from the NEXT Append; it must not leave the socket dropped
            // without a line either.
            if (session.Decoder.OverflowRejected && !overflowReported)
            {
                overflowReported = true;
                log.Warn($"[SocketManager] [2] Protocol size error " +
                    $"(Index: {session.Id}, Header: {session.Decoder.OverflowHeader:x}, " +
                    $"Size: {session.Decoder.OverflowBytes}, Head: 0)");
            }
        }
    }

    private Task[] StartUpstreams(CancellationToken cancellationToken)
    {
        if (!options.EnableUpstreamConnections)
        {
            log.Info("upstream connections disabled by configuration");
            return [];
        }

        _dataServer = new UpstreamConnection(
            "DataServer",
            options.DataServerAddress,
            options.DataServerPort,
            NativeTruncateRegistrationPort(log, options.ChatServerPort),
            options.UpstreamRegistrationId,
            log,
            HandleUpstreamPacketAsync);
        _joinServer = new UpstreamConnection(
            "JoinServer",
            options.JoinServerAddress,
            options.JoinServerPort,
            NativeTruncateRegistrationPort(log, options.ChatServerPort),
            options.UpstreamRegistrationId,
            log,
            HandleUpstreamPacketAsync);
        return
        [
            _dataServer.RunAsync(cancellationToken),
            _joinServer.RunAsync(cancellationToken),
        ];
    }

    /// <summary>
    /// 29 号窄窗②：native 把 ini 里的 int 端口不做校验直接截成 unsigned short
    /// （70000 → 4464）照样起服；此前的 checked 转换会把这类配置变成拒启动。
    /// 与原生同语义截断，超域时补一条告警（加严日志属既有「可接受」类）。
    /// </summary>
    internal static ushort NativeTruncateRegistrationPort(ServerLog log, int port) =>
        NativeTruncatePort(log, port, "ChatServerPort");

    /// <summary>
    /// C9-02：监听端口走同一条原生语义——native loader 把 ChatServerPortTCP 存进
    /// WORD（word_14039D2B8）再以 unsigned short 传入监听初始化（70000 → 4464），
    /// 超域时补一条告警（加严日志属既有「可接受」类）。
    /// </summary>
    internal static ushort NativeTruncatePort(ServerLog log, int port, string keyName)
    {
        if (port > ushort.MaxValue || port < 0)
        {
            log.Warn($"[Connection] {keyName} {port} outside unsigned short range; truncating like the native (0x{port & 0xFFFF:X4}).");
        }

        return unchecked((ushort)port);
    }

    private async Task CleanupLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (true)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                if (ThrowInNextCleanupTickForTest is { } tickFault)
                {
                    ThrowInNextCleanupTickForTest = null;
                    throw tickFault;
                }

                _rooms.CleanupExpired();
                // Report #31 A-03: only this pump may clear its own marker, so a healthy
                // 10s tick cannot hide a degraded 1s pump and vice versa.
                _cleanupStatusDegraded = false;
                MarkRoomsDirty();
                WriteStatus("running");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Report #29 "monitor pumps without fallback": an escaped exception
                // used to fault this task permanently - the 10s room sweep and the
                // 30s ticket expiry died silently while status.json kept saying
                // "running". The pump survives its own bad tick and marks the state;
                // the next good tick restores "running".
                _cleanupStatusDegraded = true;
                log.Warn($"[CleanupLoop] tick failed (state=degraded): {exception.Message}");
                WriteStatus("running");
            }
        }
    }

    private async Task IdleLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (true)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                if (ThrowInNextIdleTickForTest is { } tickFault)
                {
                    ThrowInNextIdleTickForTest = null;
                    throw tickFault;
                }

                ProcessIpControlRequest();
                // Status cadence (report #29 write amplification): the steady-state
                // 1s full-JSON write drops to every 5th tick; a degraded tick still
                // writes immediately, and so does the first good tick after it (the
                // running restore). Accept/disconnect/join events write on their own.
                // Report #31 A-03: the marker is cleared before the write so the
                // synthesized state is "degraded" for exactly one extra tick, and the
                // cleanup pump keeps its own marker across this clear.
                if (_idleStatusDegraded || Interlocked.Increment(ref _idleTicksSinceStatusWrite) >= 5)
                {
                    Interlocked.Exchange(ref _idleTicksSinceStatusWrite, 0);
                    _idleStatusDegraded = false;
                    WriteStatus("running");
                }

                DateTime now = DateTime.UtcNow;
                foreach (ClientSession session in _clients.Values)
                {
                    if (session.PendingChat is PendingChatMessage pending)
                    {
                        session.PendingChat = null;
                        // A slow pending recipient must not delay idle reaping or administrator commands.
                        TrackClientTask(session.SendAsync(
                            ChatProtocol.BuildPendingChatMessage(pending), cancellationToken).AsTask());
                    }

                    if (session.RequestedRoom is null ||
                        now - session.LastKeepAliveUtc <= TimeSpan.FromSeconds(30) ||
                        !session.TryMarkIdleClosed())
                    {
                        continue;
                    }

                    // Native 1s timer 0x1400067C0 removes authenticated clients
                    // whose last 0x05 keepalive is older than 30 seconds.
                    log.Info($"30 second checked. close handle : {session.Id}");
                    session.Dispose();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Same pump-survival contract as the cleanup loop: the 1s idle reap,
                // pending delivery and ip-control.request processing must survive a
                // throwing tick instead of faulting silently (report #29).
                _idleStatusDegraded = true;
                log.Warn($"[IdleLoop] tick failed (state=degraded): {exception.Message}");
                WriteStatus("running");
            }
        }
    }

    private async ValueTask HandleUpstreamPacketAsync(UpstreamConnection upstream, MuPacketFrame frame)
    {
        if (log.PacketEnabled)
        {
            log.Packet(
                $"upstream={upstream.Name} header=0x{(byte)frame.Header:X2} head=0x{frame.HeadCode:X2} " +
                $"size={frame.Size} hex={frame.ToHex()}");
        }
        if (ChatProtocol.TryParseIpAuthorization(frame, out IPAddress? allowedAddress, out string source) &&
            allowedAddress is not null)
        {
            if (_ipAccess.Allow(allowedAddress, source))
            {
                log.Info($"[DataServer] IP re-allowed: {allowedAddress} source={source}");
            }
            else
            {
                log.Warn($"[DataServer] IP re-allow ignored (revoked): {allowedAddress} source={source}");
            }

            return;
        }

        if (options.CaptureOnly)
        {
            log.Info($"[DataServer] capture-only request head=0x{frame.HeadCode:X2}");
            return;
        }

        if (ChatProtocol.TryParseRoomCreation(frame, out RoomCreationRequest creation))
        {
            // The whole native sub_14000B980 log family - the create line, the AuthAdd
            // branch lines and the unconditional Successfully line - is emitted by the
            // registry in native order (N-19); the host only builds the two answers.
            var created = _rooms.CreateRoomForUpstream(creation.ClientName, creation.FriendName);
            MarkRoomsDirty();
            AuthenticationGrant client = created.Client;
            AuthenticationGrant friend = created.Friend;
            byte[] clientResponse = ChatProtocol.BuildAuthenticationResponse(
                created.ClientSuccess, client, friend, creation.ClientPlayerId, creation.ClientServerId, 0);
            byte[] friendResponse = ChatProtocol.BuildAuthenticationResponse(
                created.FriendSuccess, friend, client, creation.FriendPlayerId, creation.FriendServerId, 1);
            // NATIVE-QUIRK(sub_14000B980): both answer frames are attempted even when
            // the first send fails (and even when the creation itself failed).
            // Native B980 calls B740 twice unconditionally; a failed first send
            // must not suppress the second attempt.
            await TrySendDataServerResponseAsync(clientResponse, "CreateRoom client").ConfigureAwait(false);
            await TrySendDataServerResponseAsync(friendResponse, "CreateRoom friend").ConfigureAwait(false);

            return;
        }

        if (ChatProtocol.TryParseRoomInvitation(frame, out RoomInvitationRequest invitation))
        {
            // NATIVE-QUIRK(sub_14000BCB0): the %s %d tails are the native debug args
            // (the DSProtocol.cpp source path and line 157/164/172) reproduced
            // verbatim. The check order is the native one: GetRoomUserCount FIRST (and
            // its own line), then empty name, then already-connected, then no tickets.
            const string NativeSourceFile =
                "D:\\GitHub\\MuOnline-MultiVersion\\SourceCode\\eMU\\ChatServer\\ChatServer\\DSProtocol.cpp";
            // NATIVE-QUIRK(sub_1400133A0): the range branch returns 0 (not a negative
            // code), so BCB0's `if (v2 < 0)` is false and NO "Max Invitation req" line
            // is printed - the old rewrite printed one (report C8 N-03).
            if (invitation.RoomId >= ChatRoomRegistry.MaximumRooms)
            {
                log.Warn($"[RoomManager][GetRoomUserCount][RoomIndex:{invitation.RoomId}] room out of range.");
                return;
            }

            if (!_rooms.RoomExists(invitation.RoomId))
            {
                // NATIVE-QUIRK(sub_1400133A0 + 0x14000BCB0): a missing room returns
                // 0xFFFFFFFF (-1), and only that negative feed prints the Max line.
                log.Warn($"[RoomManager][GetRoomUserCount][RoomIndex:{invitation.RoomId}] Room Not Created ");
                log.Warn(
                    $"[DCRoomInvitationReq] Max Invitation req  [RoomUserCount:-1]" +
                    $"[RoomNumber:{invitation.RoomId}] ");
                return;
            }

            AuthenticationGrant invited;
            try
            {
                invited = _rooms.Register(invitation.RoomId, invitation.ClientName);
            }
            catch (ArgumentOutOfRangeException)
            {
                // The room vanished between the probe above and AuthAdd (10s sweep).
                log.Warn(
                    $"[RoomManager][GetRoomUserCount][RoomIndex:{invitation.RoomId}] Room Not Created ");
                log.Warn(
                    $"[DCRoomInvitationReq] Max Invitation req  [RoomUserCount:-1]" +
                    $"[RoomNumber:{invitation.RoomId}] ");
                return;
            }
            catch (ArgumentException)
            {
                // The registry already printed the native AuthAdd line
                // ("[AuthManager][AddUser] Name -> Invalid Format ", report C8 N-07).
                log.Warn(
                    $"[DCRoomInvitationReq] Room Invitation req [RoomNumber:{invitation.RoomId}] " +
                    $"{NativeSourceFile} 157");
                return;
            }
            catch (MemberAlreadyConnectedException)
            {
                // Report #31 A-16: the native branches on the AuthAdd return code,
                // so the rewrite must not re-identify the case by message text.
                log.Warn($"[DCRoomInvitationReq] : [{invitation.ClientName}] {NativeSourceFile} 164");
                return;
            }
            catch (InvalidOperationException)
            {
                log.Warn($"[DCRoomInvitationReq] There are no tickets. {NativeSourceFile} 172");
                return;
            }

            // Native B740 ignores upstream send failures; keep the ticket until
            // its normal expiry instead of revoking it here.
            await TrySendDataServerResponseAsync(
                ChatProtocol.BuildAuthenticationResponse(
                    true,
                    invited,
                    null,
                    invitation.ClientPlayerId,
                    invitation.ClientServerId,
                    invitation.Type),
                "Invitation").ConfigureAwait(false);
            // NATIVE-QUIRK(sub_14000BCB0): the success line is printed AFTER the answer
            // frame is pushed (B740 runs first, the log line is the function's return).
            log.Info(
                $"[Name:{invited.Name}] Room : {invitation.RoomId} time Room Invitation Req (Ticket:{invited.Token})");

            return;
        }

        if (frame.HeadCode == 0x50)
        {
            log.Warn("[DataServer] malformed IP control packet ignored.");
            return;
        }

        if (frame.HeadCode == 0x00)
        {
            log.Info($"[{upstream.Name}] registration acknowledgement received");
            return;
        }

        log.Warn($"[DataServer] unsupported head=0x{frame.HeadCode:X2}");
    }

    private async ValueTask SendDataServerResponseAsync(byte[] packet)
    {
        if (_dataServer is null)
        {
            throw new IOException("DataServer connection is not configured.");
        }

        byte[] outgoing = options.WrapDataServerResponses
            ? ChatProtocol.WrapDataServerResponse(packet)
            : packet;
        await _dataServer.SendAsync(outgoing, CancellationToken.None).ConfigureAwait(false);
        if (log.PacketEnabled)
        {
            log.Packet($"upstream=DataServer direction=send size={outgoing.Length} hex={Convert.ToHexString(outgoing)}");
        }
    }

    private async ValueTask<bool> TrySendDataServerResponseAsync(byte[] packet, string context)
    {
        try
        {
            await SendDataServerResponseAsync(packet).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is IOException or SocketException or
                                           ObjectDisposedException or OperationCanceledException)
        {
            // Native B740 ignores the send result and leaves the room/ticket
            // state for its normal sweep; do not turn a send failure into a
            // protocol-handler exception.
            log.Warn($"[{context}] response send failed: {exception.Message}");
            return false;
        }
    }

    private async ValueTask HandleClientFrameAsync(
        ClientSession session,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        switch (frame.HeadCode)
        {
            case 0x00:
                await AuthenticateClientAsync(session, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x01:
            case 0x02:
                // Native sub_14000B300 swallows heads 1/2 silently (they are
                // server->client frame types; hard-sent ones are ignored).
                break;
            case 0x04:
                await BroadcastChatAsync(session, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x05:
                if (session.RequestedRoom is not null)
                {
                    session.LastKeepAliveUtc = DateTime.UtcNow;
                    // LastKeepAliveUtc is part of the connections projection (低-8).
                    Interlocked.Increment(ref _connectionsVersion);
                }

                // Report C8 §3.2, wording corrected 2026-10-31 against sub_1400171C0:
                // the native 0x05 refresh is gated on sub_1400171C0 (sess+4 == 2) - the
                // same authenticated-only gate as the 30s reap (0x1400067C0) - so the
                // old "an unauthenticated 0x05 keeps the socket alive" reading was
                // wrong and the room gate here matches the native. The remaining
                // divergence is the tick's initial value: native sessions start at 0,
                // so an authenticated session without an early 0x05 is reaped ~1s
                // after joining, while the rewrite grants a full 30s from session
                // creation (accepted, lenient direction).
                if (log.PacketEnabled)
                {
                    log.Packet($"[KeepAlive] client={session.Id}");
                }

                break;
            default:
                // Native default (which also covers 0x03 - it has no case in
                // sub_14000B300): log the head plus the first 21 bytes and
                // KEEP the session. The previous throw-and-disconnect was a
                // behavior divergence (2026-09-28 forensics, ledger §六.1).
                byte[] dump = frame.Raw.AsSpan(0, Math.Min(21, frame.Raw.Length)).ToArray();
                // Native sub_14000B300 writes a PAIR of warn lines: the bare
                // unknown-head marker and the indexed 21-byte hex dump - both into
                // the main LOG, not the opt-in packet log.
                log.Warn($"[PacketNormalUnk][Head:{frame.HeadCode:X}]");
                log.Warn(string.Concat(
                    "[PacketInfo]",
                    string.Join("", dump.Select((value, index) => $"[{index}:{value:X}]"))));
                break;
        }
    }

    private async ValueTask AuthenticateClientAsync(
        ClientSession session,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        if (session.RequestedRoom is ushort establishedRoom)
        {
            // The native CSRoomJoinUser accepts a second ticket on an established
            // socket and orphans the old room membership (it stays behind and keeps
            // receiving the old room's broadcasts). Reject re-authentication for
            // hardening; the client keeps its original membership and chat.
            log.Warn(
                $"[Join][Error] session already authenticated " +
                $"[RoomNumber:{establishedRoom}] client={session.Id}");
            return;
        }

        if (!ChatProtocol.IsAuthenticationFrame(frame))
        {
            // Native CSRoomJoinUser only logs and keeps the connection open;
            // the client may retry with another ticket on the same socket.
            log.Warn("[CSRoomJoinUser][Error] GetAuthIndex == false [sAuthIndex:][RoomNumber:0]");
            return;
        }

        // Native order (0x14000AC20): print the raw ticket text, atoi it, then AuthGet.
        ChatProtocol.TryReadAuthentication(frame, out ushort roomId, out uint token, out string tokenText);
        log.Info($"[CSRoomJoinUser] Req Join AuthIndex:{tokenText}");
        if (!uint.TryParse(tokenText, out token))
        {
            log.Warn(
                $"[CSRoomJoinUser][Error] GetAuthIndex == false " +
                $"[sAuthIndex:{tokenText}][RoomNumber:{roomId}]");
            return;
        }

        if (!_rooms.TryJoin(
                roomId,
                token,
                session.Id,
                out JoinResult? result,
                out JoinFailure failure,
                out string? rejectedName) ||
            result is null)
        {
            if (failure == JoinFailure.UnknownToken)
            {
                log.Warn(
                    $"[CSRoomJoinUser][Error] GetAuthIndex == false " +
                    $"[sAuthIndex:{tokenText}][RoomNumber:{roomId}]");
            }
            else if (failure == JoinFailure.RoomOutOfRange)
            {
                // The registry already emitted the native line after its AuthGet step;
                // the ticket stays in the table (native AC20 performs no AuthDel here).
            }
            else
            {
                log.Warn(
                    $"[CSRoomJoinUser][Error] gRoomManager.JoinUser < 0 " +
                    $"[Name:{rejectedName ?? string.Empty}][RoomNumber:{roomId}]");
            }

            return;
        }

        session.RequestedRoom = roomId;
        session.RequestedName = result.JoinedMember.Name;
        session.RoomMemberIndex = result.JoinedMember.Index;
        session.AuthenticationToken = token;
        Interlocked.Increment(ref _connectionsVersion);
        MarkRoomsDirty();
        WriteStatus("running");

        // Native sub_14000B150 announces the state broadcast (Type 0 = joined; the
        // leave variant never fires here - abrupt disconnects send no notification,
        // see HandleDeparture) and sub_14000AF70 logs one line per listed member
        // while building the member list (trailing space verbatim).
        log.Info($"[CSRoomUserStateSend][Name:{result.JoinedMember.Name}] State [Room:{roomId}][Type:0]");
        foreach (ChatRoomMember listed in result.AllMembers)
        {
            log.Info($"[Name:{result.JoinedMember.Name}] [ListName:{listed.Name}] [{listed.Index}] UserList ");
        }

        byte[] joined = ChatProtocol.BuildMemberUpdate(joined: true, result.JoinedMember);
        await SendToMembersAsync(result.ExistingMembers, joined, cancellationToken).ConfigureAwait(false);
        byte[] memberList = ChatProtocol.BuildMemberList((ushort)session.Id, result.AllMembers);
        await session.SendAsync(memberList, cancellationToken).ConfigureAwait(false);
        session.PendingChat = result.PendingChat;
    }

    private async ValueTask BroadcastChatAsync(
        ClientSession session,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        if (session.RequestedRoom is not ushort roomId || session.RoomMemberIndex is not byte senderIndex)
        {
            // Native sub_14000A660 returns silently unless the client state is
            // 2 (authenticated); it does not disconnect the socket.
            return;
        }

        if (!_rooms.RoomExists(roomId))
        {
            log.Warn(
                $"[CSRoomChatMsg] room no used (Name:{session.RequestedName ?? string.Empty}) " +
                $"[RoomIndex:{roomId}][Index:{session.Id}]");
            return;
        }

        byte[]? outgoing = ChatProtocol.ForwardChatMessage(frame, senderIndex);
        if (outgoing is null)
        {
            // CHAT2-I-23 residue: the native writes a1[3] one byte past a <4-byte
            // declared frame (out of bounds) and keeps the connection; drop the
            // frame instead of disconnecting the sender.
            log.Info($"[ChatDrop] room={roomId} name={session.RequestedName} undersized chat frame dropped");
            return;
        }

        string message = ChatProtocol.ReadChatMessage(frame);

        // Report #31 A-09: the chat body belongs to MESSAGE_LOG only. The native
        // sub_14000A660 writes all four of its lines through slot 1 (MESSAGE_LOG) and
        // never puts the text into the main LOG, so the extra line here broke both the
        // operator boundary (plaintext outside EnablePacketLog) and any line-by-line
        // comparison with the original LOG.
        // Native sub_14000A660.c:29 reads a1[4] bytes from a1+5 with no bounds
        // check (a 256-byte local buffer); clamp to the real remainder so an
        // over-long declared length is forwarded as-is instead of throwing
        // (CHAT2-I-23). The same clamp feeds the pending-chat boundary.
        int payloadOffset = Math.Min(5, frame.Raw.Length);
        int payloadLength = frame.Raw.Length > 4 ? Math.Min(frame.Raw[4], frame.Raw.Length - 5) : 0;
        AuthenticationGrant? reinvite = null;
        bool reinviteCreated;
        try
        {
            reinviteCreated = _rooms.TryCreateReinvite(
                roomId,
                senderIndex,
                frame.Raw.AsSpan(payloadOffset, payloadLength),
                out reinvite);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            // At the 5000-grant cap (or on a malformed length) the native path
            // fails the reinvitation without dropping the chat; never let it
            // disconnect the sender. N-20: native A660 is SILENT when AuthAdd
            // returns < 0 (no line, no frame, no state change), so the diagnostic
            // goes to the opt-in packet surface instead of the main LOG.
            log.Packet($"[Reinvite] room={roomId} name={session.RequestedName} failed: {exception.Message}");
            reinviteCreated = false;
        }

        if (reinviteCreated && reinvite is not null)
        {
            MarkRoomsDirty();
            // Native sub_14000A660.c:41/55: the two legs have different prefixes -
            // #4 = slot 1 "[:FriendName:...]", #5 = slot 0 "[Name:...]".
            log.Info(reinvite.ReinviteSlot == 1
                ? $"[:FriendName:{reinvite.Name}][AuthIndex:{reinvite.Token}] issue a ticket #4"
                : $"[Name:{reinvite.Name}][AuthIndex:{reinvite.Token}] issue a ticket #5");
            await TrySendDataServerResponseAsync(
                ChatProtocol.BuildRoomReinvitation(reinvite), "Reinvite").ConfigureAwait(false);
        }

        // Preserve the original encrypted message bytes exactly. Decoding above is for logging;
        // forwarding only replaces the server-controlled sender index, matching the recovered server.
        await SendToMembersAsync(_rooms.GetMembers(roomId), outgoing, cancellationToken).ConfigureAwait(false);
        log.Chat(roomId, session.RequestedName ?? string.Empty, _rooms.GetSlotNames(roomId), message);
    }

    private void HandleDeparture(ClientSession session)
    {
        if (session.RequestedRoom is not ushort roomId ||
            session.RoomMemberIndex is null ||
            session.AuthenticationToken is not uint token)
        {
            return;
        }

        LeaveResult? result = _rooms.Leave(session.Id, roomId, token);
        MarkRoomsDirty();
        if (result is null)
        {
            return;
        }

        log.Info($"[Leave] room={roomId} name={result.LeftMember.Name}");
        // NATIVE-QUIRK(0x140016EC0 -> sub_14000B150, dead call): the native DOES
        // call the leave-broadcaster on disconnect, but LogoutUser (sub_140012E30)
        // clears the session index FIRST while FindByName (sub_140012FF0) requires
        // it >= 0 - so the just-removed leaver can never be found again and the
        // broadcast never fires (duplicate names are impossible at join). The
        // next chat message re-invites via A2 instead.
        // The recovered native server removes an abruptly disconnected client without broadcasting
        // a 0x01/type=1 member update. A later chat message triggers the A2 reinvitation path instead.
    }

    private async ValueTask SendToMembersAsync(
        IReadOnlyList<ChatRoomMember> members,
        ReadOnlyMemory<byte> packet,
        CancellationToken cancellationToken)
    {
        // Report #31 N-6: SendAsync only enqueues into the recipient's single-writer
        // queue, so this loop hands every member its own ordered copy and returns without
        // waiting for a stalled socket (the old semaphore path could hold the sender's
        // receive loop for the full 5s send timeout). A failing socket is reported by
        // the recipient's own pump, not here (CHAT2-C7-01).
        var sends = new List<Task>(members.Count);
        foreach (ChatRoomMember member in members)
        {
            if (!_clients.TryGetValue(member.SessionId, out ClientSession? recipient))
            {
                continue;
            }

            sends.Add(recipient.SendAsync(packet, cancellationToken).AsTask());
        }

        if (sends.Count > 0)
        {
            await Task.WhenAll(sends).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Native sub_140015240: a failed WSASend logs the WSA error and closes the
    /// recipient (CHAT2-C7-01). The session's write pump reports here; the receive
    /// loop notices the closed socket and runs the normal departure path.
    /// </summary>
    internal void ReportClientSendFailure(int error) =>
        log.Warn($"[SocketManager] WSASend() failed with error: {error}");

    private void EnforcePacketRate(ClientSession session)
    {
        DateTime now = DateTime.UtcNow;
        if ((now - session.RateWindowStartedUtc).TotalMilliseconds > 1000)
        {
            session.RateWindowStartedUtc = now;
            session.PacketsInWindow = 0;
        }

        session.PacketsInWindow++;
        // NATIVE-QUIRK(sub_140014870): increment-then-compare - the Nth frame of the
        // window is already rejected (>= Max, not > Max), and the window baseline is
        // the accept time, not the first frame.
        // Native sub_140014870 rejects the frame once the counter reaches the
        // configured maximum (not N+1) and then drops the connection.
        if (session.PacketsInWindow >= options.MaxPacketPerSecond)
        {
            log.Warn(
                $"[PacketPerSecond] Max Packet Rechazed " +
                $"PacketCount[{session.PacketsInWindow}/{options.MaxPacketPerSecond}]" +
                $"[AuthIndex:{session.AuthenticationToken?.ToString() ?? "-1"}][Name:{session.RequestedName ?? string.Empty}]");
            throw new SessionCloseException(
                $"Packet rate limit reached ({session.PacketsInWindow}/{options.MaxPacketPerSecond}).");
        }
    }

    private void DecrementIp(IPAddress address)
    {
        int count = _connectionsPerIp.AddOrUpdate(address, 0, static (_, current) => Math.Max(0, current - 1));
        if (count != 0)
        {
            return;
        }

        // Remove the exact (address, 0) pair: a concurrent connection may have
        // incremented the counter between AddOrUpdate and the removal, in which
        // case the live entry must stay.
        ((ICollection<KeyValuePair<IPAddress, int>>)_connectionsPerIp).Remove(
            new KeyValuePair<IPAddress, int>(address, 0));
    }

    // Local administrator contract: atomically rename a completed request into
    // runtime/ip-control.request. Commands: allow <ip>, revoke <ip>, clear <ip>,
    // clear-all. Native's manual verbs only ever act on one record (CHAT2-F-12).
    private void ProcessIpControlRequest()
    {
        if (_statusPath is null) return;
        string path = Path.Combine(Path.GetDirectoryName(_statusPath)!, "ip-control.request");
        if (!File.Exists(path)) return;
        string claimed = path + ".processing";
        bool processed = false;
        try
        {
            File.Move(path, claimed, overwrite: true);
            if (ThrowInNextIpControlForTest is { } injectedFault)
            {
                ThrowInNextIpControlForTest = null;
                throw injectedFault;
            }

            foreach (string line in File.ReadAllLines(claimed))
            {
                // N-15: one bad line (an IP literal that trips the parser, a half-written
                // command) used to abort the whole batch, and because a failed batch is
                // renamed back for the next tick, every later command stayed unapplied
                // forever. Each line is now isolated: a bad one is reported and skipped.
                try
                {
                    ApplyIpControlLine(line);
                }
                catch (Exception exception)
                {
                    log.Warn("[IP control] line skipped (" + line + "): " + exception.Message);
                }
            }

            processed = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Warn("[IP control] request failed: " + exception.Message);
        }
        finally
        {
            // C7-11: the claimed batch must never be left behind. A processed batch is
            // deleted; a failed one is renamed back so the next tick retries it instead
            // of silently dropping the operator's commands.
            try
            {
                if (File.Exists(claimed))
                {
                    if (processed)
                    {
                        File.Delete(claimed);
                    }
                    else
                    {
                        File.Move(claimed, path, overwrite: true);
                        log.Warn("[IP control] unprocessed request restored for the next tick");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                log.Warn($"[IP control] claimed request left at {claimed}: {exception.Message}");
            }
        }
    }

    private void ApplyIpControlLine(string line)
    {
        string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1 && parts[0].Equals("clear-all", StringComparison.OrdinalIgnoreCase))
        {
            int records = _ipAccess.Snapshot().Count;
            _ipAccess.Clear();
            log.Info($"[IP control] manual clear-all removed {records} record(s)");
        }
        else if (parts.Length == 1 && parts[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            log.Warn("[IP control] `clear` needs an address (clear <ip>); use `clear-all` to wipe the table");
        }
        else if (parts.Length == 2 && IPAddress.TryParse(parts[1], out IPAddress? address))
        {
            if (parts[0].Equals("allow", StringComparison.OrdinalIgnoreCase))
            {
                if (!_ipAccess.Allow(address, "manual", manual: true))
                {
                    log.Warn($"[IP control] manual allow ignored, no record for {address}");
                }
                else
                {
                    log.Info("[IP control] manual " + line);
                }
            }
            else if (parts[0].Equals("revoke", StringComparison.OrdinalIgnoreCase))
            {
                _ipAccess.Revoke(address);
                log.Info("[IP control] manual " + line);
            }
            else if (parts[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                log.Info(_ipAccess.Remove(address)
                    ? "[IP control] manual " + line
                    : $"[IP control] manual clear ignored, no record for {address}");
            }
            else { log.Warn("[IP control] unknown command: " + line); }
        }
        else log.Warn("[IP control] invalid command: " + line);
    }

    /// <summary>
    /// 低-8: the three O(n) segments (connections / ipAccess / rooms) are serialized
    /// once per content version and spliced in as raw JSON; the scalar skeleton is
    /// written through <see cref="Utf8JsonWriter"/> so every string stays properly
    /// escaped. The payload is built with a sentinel updatedUtc, so a byte-identical
    /// payload (idle patrol ticks, unchanged projections) skips the disk write and
    /// the file's updatedUtc keeps naming the last content change.
    /// </summary>
    private void WriteStatus(string state)
    {
        if (_statusPath is null)
        {
            return;
        }

        bool idleDegraded = _idleStatusDegraded;
        bool cleanupDegraded = _cleanupStatusDegraded;
        string synthesized = state == "stopped"
            ? "stopped"
            : idleDegraded || cleanupDegraded ? "degraded" : "running";
        DateTime now = DateTime.UtcNow;
        try
        {
            IReadOnlyList<ChatRoomRegistry.RoomView> rooms;
            // Report #31 N-1: the room view is a monitoring projection, not a protocol
            // input. Regenerating it (O(R log R) sort + two clones per room under the
            // room lock) on every accept put the cost on the accept path; it now
            // refreshes when the room set actually changed, or at most every 5 s.
            // The dirty flag is cleared under the same lock MarkRoomsDirty takes, so a
            // change recorded concurrently cannot be lost (C7-07).
            lock (_statusSync)
            {
                if (_roomsDirty || now - _roomSnapshotUtc >= RoomSnapshotInterval)
                {
                    _roomSnapshot = _rooms.SnapshotRooms();
                    _roomSnapshotUtc = now;
                    _roomsDirty = false;
                }

                rooms = _roomSnapshot;
            }

            string payload = BuildStatusPayload(synthesized, idleDegraded, cleanupDegraded, rooms);
            lock (_statusWriteSync)
            {
                // 低-8: the patrol wrote the full document every 5th tick and every
                // connect/disconnect event rewrote both full tables even when nothing
                // had changed. A byte-identical payload now leaves the file untouched.
                if (payload == _lastStatusPayload)
                {
                    return;
                }

                // The sentinel needle carries the property name, so the replacement
                // must re-emit it around the real timestamp value.
                string json = payload.Replace(
                    StatusTimestampSentinel,
                    $"\"updatedUtc\": {JsonSerializer.Serialize(now, StatusFragmentJsonOptions)}",
                    StringComparison.Ordinal);
                // Report C8 N-14: the serialization and the two file operations used to run
                // under _statusSync - the same object MarkRoomsDirty takes on every accept,
                // join and disconnect - so a slow disk (or an AV scanner) serialized the whole
                // client path behind it. Only the projection refresh stays under _statusSync;
                // the document is built and written lock-free, and a dedicated (short) write
                // lock keeps two concurrent writers from tearing the temp file.
                // Write-then-rename so a control-panel reader never observes a
                // truncated status document.
                string temporaryPath = _statusPath + ".tmp";
                File.WriteAllText(temporaryPath, json);
                File.Move(temporaryPath, _statusPath, overwrite: true);
                _lastStatusPayload = payload;
            }
        }
        catch (Exception exception)
        {
            // Best-effort status for the control panel; a full disk, a locked file
            // or a vanished runtime directory must never affect a client session.
            // Report #31 N-14: it must not stay invisible either - a control panel
            // reading a stale document while nothing is logged is the worst case.
            long failures = Interlocked.Increment(ref _statusWriteFailures);
            if (now - _statusFailureReportedUtc >= TimeSpan.FromMinutes(1))
            {
                _statusFailureReportedUtc = now;
                log.Warn(
                    $"[status] write failed ({failures} time(s), last {exception.GetType().Name}: " +
                    $"{exception.Message}); the control panel keeps reading the previous snapshot");
            }
        }
    }

    /// <summary>The sentinel doubles as the property+value needle, so no client-supplied
    /// name or endpoint can ever contain the replaced text.</summary>
    private const string StatusTimestampSentinel = "\"updatedUtc\": \"0001-01-01T00:00:00Z-STATUS-SENTINEL\"";

    private string BuildStatusPayload(
        string synthesized,
        bool idleDegraded,
        bool cleanupDegraded,
        IReadOnlyList<ChatRoomRegistry.RoomView> rooms)
    {
        string connectionsJson = CachedConnectionsJson();
        string ipAccessJson = CachedIpAccessJson();
        string roomsJson = CachedRoomsJson(rooms);
        var buffer = new ArrayBufferWriter<byte>(
            4096 + connectionsJson.Length + ipAccessJson.Length + roomsJson.Length);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("state", synthesized);
            writer.WriteStartObject("degradedPumps");
            writer.WriteBoolean("idle", idleDegraded);
            writer.WriteBoolean("cleanup", cleanupDegraded);
            writer.WriteEndObject();
            writer.WriteNumber("pid", Environment.ProcessId);
            writer.WriteNumber("port", BoundPort);
            writer.WriteNumber("clients", _clients.Count);
            writer.WriteNumber("clientTasks", _clientTasks.Count);
            writer.WritePropertyName("connections");
            writer.WriteRawValue(connectionsJson);
            writer.WriteBoolean("captureOnly", options.CaptureOnly);
            writer.WritePropertyName("serviceWarning");
            if (options.CaptureOnly)
            {
                writer.WriteStringValue("Passive capture: chat responses disabled");
            }
            else
            {
                writer.WriteNullValue();
            }

            writer.WritePropertyName("ipAccess");
            writer.WriteRawValue(ipAccessJson);
            writer.WriteBoolean("upstreamEnabled", options.EnableUpstreamConnections);
            writer.WriteBoolean("dataServerConnected", _dataServer?.Connected ?? false);
            writer.WriteBoolean("joinServerConnected", _joinServer?.Connected ?? false);
            writer.WriteNumber("allowedIpCount", _ipAccess.Count);
            writer.WriteNumber("roomCount", _rooms.RoomCount);
            writer.WriteNumber("pendingGrantCount", _rooms.PendingGrantCount);
            writer.WriteNumber("activeGrantCount", _rooms.ActiveGrantCount);
            // P1-05: the admission gate's own state, so a control panel can see the
            // native "deny every connection" condition instead of inferring it from
            // an empty ipAccess[] table.
            writer.WriteBoolean("controlIpActive", options.ControlIpActive);
            writer.WriteNumber("controlIpActiveRaw", options.ControlIpActiveRaw);
            writer.WriteBoolean("controlIpDisabledAllowsAll", options.ControlIpDisabledAllowsAll);
            // P3-02 / N-11: keys the native loader reads and the rewrite only
            // reports (license handshake is not reproduced; the wrap switch is a
            // non-native debug surface).
            writer.WriteStartObject("licenseKeys");
            writer.WriteString("newLicenseServer", options.NewLicenseServer);
            writer.WriteString("europeLicenseServer", options.EuropeLicenseServer);
            writer.WriteEndObject();
            writer.WriteBoolean("wrapDataServerResponses", options.WrapDataServerResponses);
            // Room-dimension view (report #29): who is in which room, which of the
            // 10 slots holds which name - previously only reconstructible from
            // MESSAGE_LOG.
            writer.WritePropertyName("rooms");
            writer.WriteRawValue(roomsJson);
            writer.WriteNumber("statusWriteFailures", Interlocked.Read(ref _statusWriteFailures));
            writer.WriteString("updatedUtc", "0001-01-01T00:00:00Z-STATUS-SENTINEL");
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private string CachedConnectionsJson()
    {
        long version = Interlocked.Read(ref _connectionsVersion);
        lock (_statusCacheSync)
        {
            if (_connectionsCache is { } hit && hit.Version == version)
            {
                return hit.Json;
            }
        }

        string json = JsonSerializer.Serialize(
            _clients.Values.Select(session => new
            {
                session.Id,
                address = session.RemoteAddress.ToString(),
                session.RemoteEndPoint,
                session.RequestedName,
                session.RequestedRoom,
                session.RoomMemberIndex,
                session.LastKeepAliveUtc,
            }).ToArray(),
            StatusFragmentJsonOptions);
        // Only cache when no mutation raced the enumeration; the raced build is still
        // used for THIS payload (a ConcurrentDictionary enumeration is consistent),
        // and the bump that raced it forces the next write to rebuild.
        if (Interlocked.Read(ref _connectionsVersion) == version)
        {
            lock (_statusCacheSync)
            {
                _connectionsCache = (version, json);
            }
        }

        return json;
    }

    private string CachedIpAccessJson()
    {
        long version = _ipAccess.Version;
        lock (_statusCacheSync)
        {
            if (_ipAccessCache is { } hit && hit.Version == version)
            {
                return hit.Json;
            }
        }

        string json = JsonSerializer.Serialize(
            _ipAccess.Snapshot().Select(entry => new
            {
                address = entry.Address.ToString(),
                entry.Source,
                entry.UpdatedUtc,
                entry.Allowed,
                entry.AuthorizationCount,
                entry.ConnectCount,
                entry.LastActivityUtc,
            }).ToArray(),
            StatusFragmentJsonOptions);
        if (_ipAccess.Version == version)
        {
            lock (_statusCacheSync)
            {
                _ipAccessCache = (version, json);
            }
        }

        return json;
    }

    private string CachedRoomsJson(IReadOnlyList<ChatRoomRegistry.RoomView> rooms)
    {
        lock (_statusCacheSync)
        {
            if (_roomsCache is { } hit && ReferenceEquals(hit.Snapshot, rooms))
            {
                return hit.Json;
            }
        }

        string json = JsonSerializer.Serialize(
            rooms.Select(room => new
            {
                roomId = room.RoomId,
                slots = room.SlotNames,
                primaryStates = room.PrimaryStates,
                lastActivityUtc = room.LastActivityUtc,
            }).ToArray(),
            StatusFragmentJsonOptions);
        // RoomView lists are immutable snapshots replaced wholesale on re-projection,
        // so the list identity is the version key.
        lock (_statusCacheSync)
        {
            _roomsCache = (rooms, json);
        }

        return json;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (TcpListener listener in _listeners)
        {
            try
            {
                listener.Stop();
            }
            catch (SocketException)
            {
            }
        }

        foreach (ClientSession session in _clients.Values)
        {
            session.Dispose();
        }

        if (_dataServer is not null)
        {
            await _dataServer.DisposeAsync().ConfigureAwait(false);
        }

        if (_joinServer is not null)
        {
            await _joinServer.DisposeAsync().ConfigureAwait(false);
        }
    }
}
