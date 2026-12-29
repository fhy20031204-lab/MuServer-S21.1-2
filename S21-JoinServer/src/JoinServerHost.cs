using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MuServer.Protocol;

namespace MuServer.JoinServer;

/// <summary>
/// The inter-server JoinServer.
/// <para>
/// 2026-10-24 gap-fix round (report
/// <c>_功能面对照/16-JoinServer-S21原版逐功能对照与缺口_2026-10-24.md</c>).
/// The changes in this file, in the order §十 of that report prescribes:
/// </para>
/// <list type="number">
/// <item><b>Write-side correctness before opening capture mode</b> — head 0x03's
/// <c>WZ_CONNECT_MEMB.ServerName</c> is the <b>owning</b> server (<c>C:8487-8488</c>),
/// not the target (§三.11); the plaintext login compares the state record's
/// <c>+0x48</c> copy instead of re-reading <c>MEMB_INFO.memb__pwd</c> (§三.12).</item>
/// <item><b>Tear-down and send chains</b> — bounded outbound queue (§三.3),
/// send failure closes the link and runs the disconnect chain (§三.4), the slot
/// remove broadcasts the native 6-byte <c>C1 06 41</c> frame to the surviving
/// slots (§三.5), and a database failure no longer tears the connection down
/// (§三.2, via <see cref="SafeAccountRepository"/>).</item>
/// <item><b><c>C1 5D 50</c> replay chain</b> — audience (only the new registrant),
/// layout (16-byte IP + 74-byte blob) and storage (head 0x50 lands in the
/// connection's slot entry before forwarding) (§三.6).</item>
/// <item><b><c>C1 20 30</c> force-logout chain</b> — head 0x01 result 3 on a
/// duplicate login plus the kick frame to the owning server (§三.13).</item>
/// <item><b>Capture mode</b> — <see cref="JoinServerOptions.CaptureOnly"/> is
/// opt-in: live mode is the production default, and capture mode is a head
/// whitelist plus an offline repository instead of a global "dispatch nothing"
/// switch (§二 P0).</item>
/// </list>
/// </summary>
internal sealed class JoinServerHost : IAsyncDisposable
{
    private readonly JoinServerOptions _options;
    private readonly ServerLog _log;
    private readonly IAccountRepository _repository;
    private readonly ServerRegistry _servers;
    private readonly AccountRegistry _accounts;
    private readonly AllowConnectionManager _connections;
    private readonly HardwareIdExceptionList _hardwareIdExceptions;
    private readonly IpAllowList _ipAllowList;

    private readonly ConcurrentDictionary<int, ServerConnection> _connectionsById = new();
    private readonly ConcurrentDictionary<int, Task> _connectionTasks = new();
    // JS29-AUD-02: one capacity decision shared by BOTH accept loops — the count
    // read and the table insert are the same critical section (see TryAdmitClient).
    private readonly object _admitGate = new();

    /// <summary>
    /// Native slot-table residual for a connection that never registered. The
    /// slot's server code has exactly one writer in the whole binary — the 0x00
    /// registration branch (recovered.c:7111) — and the DelServer teardown resets
    /// it to 0xFFFF (recovered.c:17510-17511). Every state-record write takes the
    /// SENDER SLOT's code unconditionally (recovered.c:8791 on head 0x04,
    /// recovered.c:9298 on head 0x40); the request's +4 word lands in the record's
    /// UserIndex and is never a server code (recovered.c:8790/9296). D-C7-3 核清
    /// (build/d-c7-3-verdict/D-C7-3_核清_2026-10-30.md): the rewrite used to fall
    /// back to the client-controlled session index for unregistered senders, so a
    /// crafted frame could pin a record's identity on an arbitrary server code and
    /// steer the sweep's WZ_DISCONNECT_MEMB at that server. The cold-start initial
    /// slot value is unproven (func_0x140017d50 is outside the dump); 0xFFFF is
    /// the pinned residual and is what this rewrite now writes for unregistered
    /// senders — the sweep treats it as "owning server unknown", exactly like the
    /// native does for a residual-code record.
    /// </summary>
    internal const ushort UnregisteredSlotServerCode = 0xFFFF;
    private readonly object _statusSync = new();
    private readonly JoinCaptureRecorder? _capture;
    private readonly TimeProvider _time;
    private TcpListener? _listener;
    private TcpListener? _connectListener;
    private UdpClient? _udpClient;
    private IPEndPoint? _udpTarget;
    private string? _statusPath;
    private int _nextConnectionId = -1;
    private long _observedFrames;
    private long _suppressedSendFailures;

    // JS27-03: the native heartbeat's u32 is the CSocketManager queue depth
    // (dword_144315710, same global the window title prints as `QueueSize`), NOT
    // the account count. The rewrite dispatches frames inline, so the queue depth
    // here is "frames accepted from a socket but not yet fully dispatched" — the
    // only backlog this architecture has. At rest it is 0, which is exactly the
    // native sample (0 accounts -> all-zero u32).
    private long _pendingDispatch;

    // JS27-04: liveness probes for the UDP heartbeat loop. Same reasoning as the
    // cleanup-loop counters above: the loop must not die silently, and status.json
    // has to prove it is still ticking after a poisoned tick.
    private long _udpLoopTicks;
    private string? _udpLoopLastError;
    private long _udpLastSendUtcTicks;

    // JS26-02 (缺口总账 2026-10-26 §二): liveness probes for the cleanup loop.
    // The loop used to die silently to any non-cancellation exception, which
    // froze status.json and stranded every deferred disconnect. The tick counter
    // and the last-error string are public so a bench (and status.json) can
    // prove the loop is alive after a poisoned tick.
    private long _cleanupLoopTicks;
    private string? _cleanupLoopLastError;

    /// <summary>Times the 1 s cleanup loop entered a tick (liveness probe, JS26-02).</summary>
    public long CleanupLoopTicks => Interlocked.Read(ref _cleanupLoopTicks);

    /// <summary>Last error the cleanup loop absorbed without dying (JS26-02), or null.</summary>
    public string? CleanupLoopLastError => Volatile.Read(ref _cleanupLoopLastError);

    /// <summary>How many times the three CMemScript lists were reloaded at runtime (F-3 probe).</summary>
    public long ListReloadCount => Interlocked.Read(ref _listReloadCount);

    /// <summary>Frames accepted but not yet fully dispatched (JS27-03 QueueSize).</summary>
    public long QueueSize => Interlocked.Read(ref _pendingDispatch);

    /// <summary>Times the UDP heartbeat loop entered a tick (liveness probe, JS27-04).</summary>
    public long UdpLoopTicks => Interlocked.Read(ref _udpLoopTicks);

    /// <summary>Last error the UDP loop absorbed without dying (JS27-04), or null.</summary>
    public string? UdpLoopLastError => Volatile.Read(ref _udpLoopLastError);

    /// <summary>Last successful UDP heartbeat send time (JS27-04), or null.</summary>
    public DateTime? UdpLastSendUtc
    {
        get
        {
            long ticks = Interlocked.Read(ref _udpLastSendUtcTicks);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
    }

    private long _listReloadCount;
    private ListReloadWatcher? _listWatcher;
    private readonly object _listReloadSync = new();

    // Report §12.3 P1: a WZ_DISCONNECT_MEMB that fails while a slot is being torn
    // down must not leave the account "online" in MEMB_STAT forever. The state
    // record is unlinked immediately (native DelServer order, and the 0x40
    // gate requires its absence), so the retry lives here instead: one entry
    // per account, replayed by the 1 s cleanup loop until the database
    // acknowledges the disconnect or the account re-connects (a fresh record
    // means WZ_CONNECT_MEMB already ran, so the stale disconnect must be dropped).
    private readonly ConcurrentDictionary<string, DeferredDisconnect> _deferredDisconnects =
        new(StringComparer.Ordinal);

    // 2026-11-05 live A/B: a head-0x01 whose password matched writes MEMB_STAT
    // (ConnectStat 1, ServerName = the owning slot, IP empty) on the native, and the
    // native takes that row back down on the account's 0x02 and again when the owning
    // GameServer connection goes away. The native can do this from its session table
    // because it builds a session record at login — and since D-42 landed
    // (2026-11-06; the 2026-11-05 8-case matrix proved the native 0x01 success
    // builds the record, and the GameServer side landed its 25-branch identity
    // supplement on 2026-11-05), this implementation builds it too via
    // AccountRegistry.TryAddLogin. The claims below are now the safety net for the
    // residual windows where no record can own the row: the login that raced a
    // concurrent 0x40 reservation (TryAddLogin loses the key), and a record removed
    // by a sweep/teardown between the login and the 0x02. One per successful login
    // on a connection, dropped as soon as a session record or an explicit disconnect
    // owns the account. Key = connection id, so a GS that never registers cannot
    // leak rows past its own socket.
    private readonly ConcurrentDictionary<int, ConcurrentDictionary<string, LoginClaim>> _loginClaims =
        new();

    private readonly record struct LoginClaim(string Account, string ServerName, string HardwareId);

    // Report §12.3 P2: the native stores the head-0x50 report (16-byte IP +
    // 74-byte service block) on the connection object regardless of whether the
    // sender ever registered (FUN_140008120 @ C:7414; the DAT_1402f7fd0 map keeps
    // a first-seen entry per key and never updates or clears it). Without this
    // fallback a slot that uploads 0x50 and registers afterwards contributed
    // nothing to the replay. Key = the frame's IP string, first seen wins.
    // AUDIT35 intentionally bounds that native history to 4096 IPs / 5 min.
    // AUDIT35: preserve 0x50 compatibility, but cap client-IP history and never
    // replay expired reports. This is not an authoritative server identity map.
    private readonly ExpiringReportCache _unregisteredInfoBlobs = new();

    public JoinServerHost(
        JoinServerOptions options,
        ServerLog log,
        IAccountRepository repository,
        TimeProvider? timeProvider = null)
    {
        _options = options;
        _log = log;
        // JS27-02: injectable so the bench can prove "adjacent heartbeat ticks are
        // one period apart" without an 11 s wall-clock wait.
        _time = timeProvider ?? TimeProvider.System;
        // The database decorator is installed by Program, but a caller that hands
        // us a raw repository still gets the "a query failure never kills a
        // connection" guarantee, because every handler here treats the
        // repository's failure semantics (null / false / -1) as a protocol answer
        // rather than an exception.
        _repository = repository;
        _servers = new ServerRegistry(options.MaxServers);
        _accounts = new AccountRegistry();
        _hardwareIdExceptions = HardwareIdExceptionList.Load(
            Path.Combine(AppContext.BaseDirectory, options.HardwareIdExceptionListPath));
        // Native dword_1483257C0 starts at zero and the list file is its only writer,
        // so there is no built-in default limit: no file means every gated request fails.
        _connections = new AllowConnectionManager(
            0,
            Path.Combine(AppContext.BaseDirectory, options.AllowConnectionListPath),
            _hardwareIdExceptions);
        _ipAllowList = IpAllowList.Load(Path.Combine(AppContext.BaseDirectory, options.AllowableIpListPath));
        if (options.RecordPackets)
        {
            string outputPath = Path.IsPathRooted(options.CaptureOutputPath)
                ? options.CaptureOutputPath
                : Path.Combine(AppContext.BaseDirectory, options.CaptureOutputPath);
            _capture = new JoinCaptureRecorder(outputPath);
        }
    }

    public int BoundPort { get; private set; }

    /// <summary>
    /// Port the second TCP listener (native <c>ConnectServerPort</c>) actually bound
    /// to, or 0 when it has not started yet. JS27-01.
    /// </summary>
    public int BoundConnectServerPort { get; private set; }

    /// <summary>Frames that reached the dispatcher gate (test/diagnostic counter).</summary>
    public long ObservedFrameCount => Interlocked.Read(ref _observedFrames);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // JS27-05: the native calls listen(sock, 5) (A-3, instruction-level:
        // `if ( listen(...) == -1 )` inside sub_140018400). The backlog is
        // deliberately widened here: this host admits up to MaxConnections and a
        // short SYN burst should not be refused by the kernel. The numeric
        // difference is an explicit relaxation, not an undocumented drift.
        const int ListenBacklog = 128;

        try
        {
            _listener = BindListener(_options.ListenPort, ListenBacklog);
            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _log.Connect($"[SocketManager] Server started at port [{BoundPort}]");

            // JS27-01: the native opens a SECOND TCP listener on ConnectServerPort
            // (A-8, live: two `Server started at port` lines in the same second and
            // two 0.0.0.0 entries on the pid). Both ports run the exact same
            // accept chain: admission gate -> slot reservation -> dispatcher.
            _connectListener = BindListener(_options.ConnectServerPort, ListenBacklog);
            BoundConnectServerPort = ((IPEndPoint)_connectListener.LocalEndpoint).Port;
            _log.Connect($"[SocketManager] Server started at port [{BoundConnectServerPort}]");
        }
        catch (Exception exception)
        {
            // A bind failure is fatal (the native also dies on a listen() error).
            // Stop the first listener so a failed second bind does not leave a
            // half-open process behind.
            _log.Warn($"[SocketManager] listener bind failed: {exception.Message}");
            _listener?.Stop();
            _connectListener?.Stop();
            throw;
        }

        // JS27-04: resolve the heartbeat destination ONCE, at startup, so a bad
        // address/port can never throw inside the loop and kill it silently. The
        // whole block is guarded: a socket/DNS surprise here must not abort startup
        // after both listeners are bound.
        try
        {
            _udpClient = new UdpClient();
            _udpTarget = ResolveUdpTarget();
        }
        catch (Exception exception)
        {
            RecordUdpLoopError($"target setup failed: {exception.Message}");
            _log.Warn($"[SocketManagerUdp] target setup failed: {exception.Message}: heartbeat disabled");
        }
        _statusPath = Path.Combine(AppContext.BaseDirectory, "runtime", "status.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_statusPath)!);
        WriteStatus("running");

        string dispatchHeads = _options.CaptureOnly
            ? string.Join(",", _options.CaptureDispatchHeads.Order().Select(head => head.ToString("X2")))
            : "all";
        _log.Info(
            $"mode={(_options.CaptureOnly ? "capture-only" : "live")} dispatch-heads={dispatchHeads} " +
            $"md5={_options.Md5Encryption} allow-ip={_ipAllowList.Count} " +
            $"hwid-max={_connections.MaxHardwareConnections} hwid-exempt={_hardwareIdExceptions.Count} " +
            $"max-accounts={_options.MaxAccountCount} max-connections={_options.MaxConnections} " +
            $"outbound-cap={_options.MaxPendingOutboundBytes} send-timeout={_options.SendTimeoutMilliseconds}ms " +
            $"odbc={_options.OdbcDsn}");
        // JS26-05 (缺口总账 2026-10-26 §二): native fnCondition is UNCONDITIONAL —
        // the dump has no branch that skips it, so UseControlIP=0 must not widen
        // the admission face. The ini key is still accepted (an operator's original
        // ini carries it) but only feeds this warning; the gate below always runs.
        if (!_options.UseControlIp)
        {
            _log.Warn(
                "[IP control] UseControlIP=0 is accepted for ini compatibility but IGNORED: " +
                "the native fnCondition gate is unconditional (fail-closed on an empty list)");
        }

        if (_ipAllowList.Count == 0)
        {
            _log.Warn("[IP control] AllowableIpList is empty: rejecting every inter-server connection (native fnCondition is fail-closed)");
        }

        // Report A 域 defect D-2: a missing or unreadable list used to be completely
        // silent. Print one line per CMemScript file, unconditionally, so a typo in
        // the ini or in the file name is visible at startup.
        LogListState("AllowableIpList", _options.AllowableIpListPath, _ipAllowList.Count, _ipAllowList.ListLoadError);
        LogListState(
            "AllowConectionManagerList",
            _options.AllowConnectionListPath,
            _connections.ListEntryCount,
            _connections.ListLoadError,
            $"hwid-limit={_connections.MaxHardwareConnections} server-types={_connections.ServerTypeCount}");
        LogListState(
            "HardwareIdExceptionList",
            _options.HardwareIdExceptionListPath,
            _hardwareIdExceptions.Count,
            _hardwareIdExceptions.ListLoadError);

        // Native ini keys recovered from the loader's string cluster (report
        // 22-*.md §2.2): print them so an operator can see what the deployment
        // actually configured.
        _log.Info(
            $"[Config] customer={(_options.CustomerName.Length > 0 ? _options.CustomerName : "(unset)")} " +
            $"customer-hwid={(_options.CustomerHardwareId.Length > 0 ? _options.CustomerHardwareId : "(unset)")} " +
            $"license-eu={_options.EuropeLicenseServer} license-new={_options.NewLicenseServer} " +
            $"cs-tcp={_options.ConnectServerPort} switch-rate-rows={_options.ConnectSwitchRates.AnyConfigured}");

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // JS27-01: the two listeners share every downstream step, so each one is
        // just an accept loop over the same helper. They run concurrently.
        Task[] acceptLoops =
        [
            AcceptLoopAsync(_listener, lifetime.Token),
            AcceptLoopAsync(_connectListener, lifetime.Token),
        ];
        Task[] background =
        [
            CleanupLoopAsync(lifetime.Token),
            UdpStatusLoopAsync(lifetime.Token),
        ];
        StartListReloadWatcher();

        try
        {
            await Task.WhenAll(acceptLoops).ConfigureAwait(false);
        }
        finally
        {
            lifetime.Cancel();
            _listener.Stop();
            _connectListener.Stop();
            foreach (ServerConnection connection in _connectionsById.Values)
            {
                connection.Client.Dispose();
            }

            Task[] tasks = _connectionTasks.Values.ToArray();
            if (tasks.Length > 0)
            {
                try
                {
                    await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    _log.Warn($"Timed out waiting for {tasks.Length} connection task(s) to exit.");
                }
                catch (Exception exception)
                {
                    // JS27-04: a faulted connection task must not turn a graceful
                    // stop into an exception exit; the task already logged its cause.
                    _log.Warn($"Connection task(s) ended with {exception.GetType().Name}: {exception.Message}");
                }
            }

            IReadOnlyList<AccountSession> remainingSessions = _accounts.Drain();
            await CleanupSessionsAsync(remainingSessions, "host stopping", CancellationToken.None)
                .ConfigureAwait(false);
            foreach (RegisteredServer server in _servers.Servers)
            {
                foreach (string decision in _connections.DeleteByServerCode(server.ServerCode))
                {
                    _log.Info(decision);
                }
            }

            try
            {
                await Task.WhenAll(background).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                // JS27-04: a background loop that faulted earlier (UDP heartbeat,
                // cleanup) is reported here instead of being rethrown out of the
                // shutdown path. Both loops absorb their own tick failures, so this
                // catch is the last-resort net rather than the primary contract.
                _log.Warn($"Background loop ended with {exception.GetType().Name}: {exception.Message}");
            }

            WriteStatus("stopped");
            _log.Info("JoinServer stopped.");
        }
    }

    private static TcpListener BindListener(int port, int backlog)
    {
        var listener = new TcpListener(IPAddress.Any, port);
        try
        {
            listener.Start(backlog);
            return listener;
        }
        catch
        {
            listener.Stop();
            throw;
        }
    }

    /// <summary>
    /// One accept loop. JS27-01 split this out of <c>RunAsync</c> so both native
    /// listeners share the same post-accept chain; the pre-JS27 code had it inline
    /// and two copies would have drifted.
    /// </summary>
    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException exception)
            {
                // Native accept thread (recovered.c:17985-17990): every error other
                // than WSAEWOULDBLOCK logs "[SocketManager] WSAAccept() failed with
                // error: %d" and loops. It never lets a transient accept failure kill
                // the listener.
                _log.Warn($"[SocketManager] WSAAccept() failed with error: {(int)exception.SocketErrorCode}");
                try
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            // Native fnCondition @ 0x140019260 runs inside WSAAccept: a peer that
            // is not in AllowableIpList is refused before a connection object is
            // created. Our accept returns first and this gate disposes the fresh
            // socket immediately — the observable equivalent (no slot, no read,
            // no dispatch). Empty/missing list = reject all.
            // JS26-05: the gate is UNCONDITIONAL — the old `_options.UseControlIp &&`
            // short-circuit let an ini key widen the admission face.
            if (!(client.Client.RemoteEndPoint is IPEndPoint remote) ||
                !_ipAllowList.IsAllowed(remote.Address.ToString()))
            {
                _log.Connect($"[IP control] rejected unauthorized address {client.Client.RemoteEndPoint}");
                client.Dispose();
                continue;
            }

            // JS29-AUD-02: capacity check + registration are ONE critical section
            // shared by both accept loops; the read task starts outside the gate.
            if (!TryAdmitClient(client, out ServerConnection? admitted, out string? slotRefusal))
            {
                // Native: no free slot in the 400-entry table -> closesocket.
                _log.Connect($"[SocketManager] closesocket: {slotRefusal}");
                client.Dispose();
                continue;
            }

            StartConnectionTask(admitted!, cancellationToken);
        }
    }

    private void LogListState(string label, string path, int entries, string? error, string? detail = null)
    {
        string full = Path.Combine(AppContext.BaseDirectory, path);
        bool exists = File.Exists(full);
        string suffix = detail is null ? string.Empty : " " + detail;
        _log.Info($"[CMemScript] {label} path=\"{full}\" exists={exists} entries={entries}{suffix}");
        if (error is { Length: > 0 })
        {
            _log.Warn($"[CMemScript] {error}");
        }
    }

    /// <summary>
    /// Native accept-time slot allocation (<c>FUN_1400196ec @ C:17994-18035</c>):
    /// a free slot is picked before a connection object is built, and when the
    /// table is full the fresh socket is closed. Two details are reproduced:
    /// <list type="bullet">
    /// <item>The native first looks for a slot that has been silent for more than
    /// 10 s and borrows it (<c>C:18005-18011</c>). Here only a connection that
    /// never registered and never sent a frame is reclaimed — killing a live
    /// silent peer is a native defect that would drop real GameServers.</item>
    /// <item>Everything else is refused, which is the <c>closesocket</c> branch at
    /// <c>C:18076</c>.</item>
    /// </list>
    /// <para>
    /// JS29-AUD-02 (缺口 2026-10-29 复审核验): the capacity check and the
    /// registration used to be two steps — the old <c>TryReserveSlot</c> only read
    /// the <see cref="_connectionsById"/> count and the actual insert lived in
    /// <see cref="TrackClient"/>, with the OTHER listener's accept in between — so
    /// two concurrent connects on the two ports both passed
    /// <c>MaxConnections=1</c> and both were admitted (peak 2). Decide, borrow
    /// the stale slot and insert now run inside ONE critical section shared by
    /// both accept loops; a borrowed stale entry is unregistered synchronously so
    /// the count the newcomer is measured against is exact. The read task starts
    /// OUTSIDE the gate — its synchronous prefix logs and writes status.json.
    /// </para>
    /// </summary>
    private bool TryAdmitClient(TcpClient client, out ServerConnection? admitted, out string? refusal)
    {
        admitted = null;
        refusal = null;
        lock (_admitGate)
        {
            if (_connectionsById.Count < _options.MaxConnections)
            {
                admitted = TrackClient(client);
                return true;
            }

            ServerConnection? stale = null;
            if (_options.SilentAcceptSlotReclaimSeconds > 0)
            {
                DateTime cutoff = DateTime.UtcNow - TimeSpan.FromSeconds(_options.SilentAcceptSlotReclaimSeconds);
                stale = _connectionsById.Values
                    .Where(candidate => candidate.FramesReceived == 0 &&
                                        candidate.AcceptedUtc < cutoff &&
                                        _servers.FindBySlot(candidate.Id) is null)
                    .OrderBy(candidate => candidate.AcceptedUtc)
                    .FirstOrDefault();
            }

            if (stale is null || !stale.Fault("slot reclaimed by the accept thread (stale silent slot)"))
            {
                refusal = $"no free slot ({_connectionsById.Count}/{_options.MaxConnections})";
                return false;
            }

            // Borrow the slot synchronously: the stale entry leaves the table here
            // (the dying read task's continuation later finds nothing to remove),
            // so the newcomer's insert is measured against the freed capacity.
            _connectionsById.TryRemove(stale.Id, out _);
            _connectionTasks.TryRemove(stale.Id, out _);
            _log.Connect(
                $"[SocketManager] reclaimed stale slot {stale.Id} from {stale.RemoteEndPoint} " +
                $"(silent for more than {_options.SilentAcceptSlotReclaimSeconds} s)");

            admitted = TrackClient(client);
            return true;
        }
    }

    /// <summary>Registration half of the old TrackClient. Caller holds <see cref="_admitGate"/>.</summary>
    private ServerConnection TrackClient(TcpClient client)
    {
        int id = Interlocked.Increment(ref _nextConnectionId);
        var connection = new ServerConnection(
            id,
            client,
            CaptureOutbound,
            _options.MaxPendingOutboundBytes,
            _options.SendTimeoutMilliseconds);
        _connectionsById[id] = connection;
        return connection;
    }

    private void StartConnectionTask(ServerConnection connection, CancellationToken cancellationToken)
    {
        Task task = HandleConnectionAsync(connection, cancellationToken);
        _connectionTasks[connection.Id] = task;
        _ = task.ContinueWith(
            completedTask =>
            {
                _ = completedTask;
                _connectionTasks.TryRemove(connection.Id, out _);
                _connectionsById.TryRemove(connection.Id, out _);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task HandleConnectionAsync(ServerConnection connection, CancellationToken cancellationToken)
    {
        connection.Client.NoDelay = true;
        _log.Connect($"[ObjectManager][{connection.Id}] AddServerConnection ({connection.RemoteEndPoint})");
        WriteStatus("running");

        var receiveBuffer = new byte[8192];
        try
        {
            NetworkStream stream = connection.Client.GetStream();
            while (!cancellationToken.IsCancellationRequested)
            {
                int received = await stream.ReadAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (received == 0)
                {
                    return;
                }

                connection.LastReceiveUtc = DateTime.UtcNow;
                connection.Decoder.Append(receiveBuffer.AsSpan(0, received));
                while (connection.Decoder.TryRead(out MuPacketFrame? frame))
                {
                    if (frame is null)
                    {
                        continue;
                    }

                    // Report §7.2: the native JoinServer has no "zero padding" tolerance
                    // and its inbound whitelist is C1..C4 (FUN_140008ae0 @ C:6492-6496).
                    // The decoder is therefore built with skipLeadingGarbage=false and
                    // allowDevsFrame=false (see ServerConnection).
                    connection.FramesReceived++;
                    CaptureInbound(connection, frame);
                    _log.Packet(
                        $"conn={connection.Id} endpoint={connection.RemoteEndPoint} " +
                        $"header=0x{(byte)frame.Header:X2} head=0x{frame.HeadCode:X2} size={frame.Size} hex={frame.ToHex()}");
                    Interlocked.Increment(ref _observedFrames);

                    // Report §二 P0: capture mode is a head WHITELIST, not a global
                    // "dispatch nothing" switch. Configured heads really run their state
                    // machines; everything else is logged as observed.
                    if (_options.CaptureOnly && !_options.CaptureDispatchHeads.Contains(frame.HeadCode))
                    {
                        _log.Info($"[CaptureOnly] observed head=0x{frame.HeadCode:X2} size={frame.Size}");
                        continue;
                    }

                    Interlocked.Increment(ref _pendingDispatch);
                    try
                    {
                        await HandleFrameAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _pendingDispatch);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (OutboundQueueOverflowException exception)
        {
            // Report §三.3 / B-14: the native closes the socket as soon as its send
            // queue passes the 128 KB mark and runs the disconnect chain.
            _log.Warn($"[Send] conn={connection.Id} outbound queue overflow: {exception.Message}");
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            // Native header rejection: two log lines, then closesocket.
            _log.Warn(
                $"[Receive] conn={connection.Id} header error: {exception.Message} " +
                $"(header=0x{connection.Decoder.LastRejectedHeader:X2} size={connection.Decoder.LastRejectedSize} " +
                $"head=0x{connection.Decoder.LastRejectedHead:X2} tooLarge={connection.Decoder.LastRejectedTooLarge})");
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            _log.Warn($"[Receive] conn={connection.Id} {exception.Message}");
        }
        catch (Exception exception)
        {
            _log.Warn($"[Receive] conn={connection.Id} handler failed: {exception.Message}");
        }
        finally
        {
            await TearDownConnectionAsync(connection).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Native <c>CServerManager::DelServer</c> order (<c>FUN_140017ea0 @ C:17520-17608</c>):
    /// slot log + slot removal, then the slot's account records
    /// (<c>WZ_DISCONNECT_MEMB</c> + state-record removal), then the HWID family
    /// <c>FUN_140006480</c> (DELS), and finally the 6-byte
    /// <c>C1 06 41 &lt;server code&gt;</c> blast to every surviving slot.
    /// <para>
    /// Nothing here can throw: it runs on the way out of a dead connection.
    /// </para>
    /// </summary>
    private async Task TearDownConnectionAsync(ServerConnection connection)
    {
        RegisteredServer? closing = _servers.FindBySlot(connection.Id);
        if (closing is not null)
        {
            _log.Connect(
                $"[ServerManager][{connection.Id}] DelServer (index={closing.Slot}, name={closing.Name}, " +
                $"ip={connection.RemoteEndPoint}, port={closing.Port}, code={closing.ServerCode})");
            _servers.Remove(connection.Id);
        }
        else
        {
            _log.Connect($"[ServerManager][{connection.Id}] DelServer (unregistered)");
        }

        IReadOnlyList<AccountSession> departedSessions = _accounts.RemoveByOwner(connection.Id);
        // The native reads the slot's own name out of the slot table for the
        // WZ_DISCONNECT_MEMB call (C:17549 uses &DAT_144308198 + param_2 * 0x88), and
        // the row is dropped right after this block. Capture it first, otherwise the
        // cleanup would fall back to "undefined" and write that into MEMB_STAT.
        await CleanupSessionsAsync(
            departedSessions,
            "connection closed",
            CancellationToken.None,
            closing?.Name).ConfigureAwait(false);

        // Login-only accounts (0x01 succeeded, never restored, never 0x02'd) have no session
        // record, so CleanupSessionsAsync could not reach them. The native leaves their
        // MEMB_STAT rows at ConnectStat=0 once the owning GameServer socket goes away
        // (measured 2026-11-05), so take them down here. Accounts that a record did own are
        // already handled above and are skipped, as is a slot whose name never resolved
        // (JS26-12: no name to write, so no write).
        if (_loginClaims.TryRemove(connection.Id, out ConcurrentDictionary<string, LoginClaim>? pendingClaims)
            && pendingClaims.Count > 0)
        {
            foreach (LoginClaim claim in pendingClaims.Values)
            {
                if (_accounts.HasRecord(claim.Account)
                    || departedSessions.Any(session => string.Equals(session.Account, claim.Account, StringComparison.Ordinal)))
                {
                    continue;
                }

                long failuresBeforeClaim = DatabaseFailureCount();
                try
                {
                    await _repository.DisconnectMemberAsync(
                        claim.Account,
                        claim.ServerName,
                        string.Empty,
                        claim.HardwareId,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    _log.Warn(
                        $"[AccountInfo] login-claim disconnect on close failed account={claim.Account} "
                        + $"server={claim.ServerName}: {exception.Message}");
                }

                if (DatabaseFailureCount() != failuresBeforeClaim)
                {
                    _deferredDisconnects[claim.Account] = new DeferredDisconnect(
                        claim.Account, claim.ServerName, string.Empty, claim.HardwareId, "login claim on close");
                }
            }
        }

        // Native CServerManager::DelServer clears the hardware table by the slot's
        // server code (sub_140017EA0 -> sub_140006480, the [DELS]/[DELSALL] family),
        // not by connection id -- there is no connection id in that table.
        if (closing is not null)
        {
            foreach (string decision in _connections.DeleteByServerCode(closing.ServerCode))
            {
                _log.Connect(decision);
            }
        }

        // Report §三.5 / B-24: the native unconditionally blasts the slot-gone frame
        // to the remaining slots at the moment the slot is dropped. Without it the
        // peer servers keep a dead entry in their inter-server table forever.
        if (closing is not null && closing.ServerCode != 0)
        {
            await SendToAllAsync(
                JoinProtocol.BuildOfflineBroadcast(closing.ServerCode),
                exceptSlot: connection.Id,
                requireRegisteredCode: true).ConfigureAwait(false);
        }

        connection.Client.Dispose();
        WriteStatus("running");
    }

    private void CaptureInbound(ServerConnection connection, MuPacketFrame frame)
    {
        try
        {
            _capture?.RecordFrame(
                connection.Id,
                connection.RemoteEndPoint.ToString(),
                "inbound",
                frame.Raw,
                handler: $"head-0x{frame.HeadCode:X2}");
        }
        catch (Exception exception)
        {
            _log.Warn($"[Capture] inbound conn={connection.Id} failed: {exception.Message}");
        }
    }

    private void CaptureOutbound(ServerConnection connection, byte[] packet, Exception? error)
    {
        try
        {
            if (error is null)
            {
                _capture?.RecordFrame(
                    connection.Id,
                    connection.RemoteEndPoint.ToString(),
                    "outbound",
                    packet);
            }
            else
            {
                _capture?.RecordError(connection.Id, connection.RemoteEndPoint.ToString(), "outbound", error.Message);
            }
        }
        catch (Exception captureException)
        {
            _log.Warn($"[Capture] outbound conn={connection.Id} failed: {captureException.Message}");
        }
    }

    private async ValueTask HandleFrameAsync(ServerConnection connection, MuPacketFrame frame, CancellationToken cancellationToken)
    {
        switch (frame.HeadCode)
        {
            case 0x00:
                await HandleRegistrationAsync(connection, frame).ConfigureAwait(false);
                break;
            case 0x01:
                // Native GS join frames arrive as C1 78 01...: 0x78 is the SIZE byte (120),
                // the head is 0x01, so they land here. Try the JG 120B layout first
                // (account cipher split across frame[3]/[6..15], password cipher [16..25],
                // XOR key FC/CF/AB), then fall back to the legacy C1..01 login layout.
                if (frame.Raw.Length >= 0x1C && frame.Raw[1] == 0x78 &&
                    JoinProtocol.TryParseJoinFrame(frame.Raw.AsSpan(), out JoinProtocol.LoginRequest joinLogin))
                {
                    _log.Info($"[AccountInfo] conn={connection.Id} JG join frame: clientIndex={joinLogin.SessionIndex} account={joinLogin.Account}");
                    await HandleLoginAsync(connection, frame, joinLogin, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await HandleLoginAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                }
                break;
            case 0x02:
                await HandleDisconnectAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x03:
                await HandleConnectShortAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x04:
                await HandleConnectAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x05:
                await HandleAccountLevelAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x10:
                HandleAllowConnection(connection, frame);
                break;
            case 0x11:
                await HandleSetAccountLevelAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x20:
                await HandleUserCountAsync(connection, frame).ConfigureAwait(false);
                break;
            case 0x30:
                await HandleAccountQueryAsync(connection, frame).ConfigureAwait(false);
                break;
            case 0x40:
                await HandleRestoreAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x50:
                await HandleServerInfoUpdate(connection, frame).ConfigureAwait(false);
                break;
            default:
                // Report §七.2 / §六.2: the dispatcher's unknown branch prints exactly
                // "TEST %X" (recovered.c:7462), shares its arm with head >= 0x51, and
                // neither answers nor closes the connection. The "[Packet Unk] Haad:%X"
                // string lives outside the dispatcher (FUN_14001a5a0 @ C:18524).
                _log.Warn($"TEST {frame.HeadCode:X}");
                break;
        }
    }

    private async ValueTask HandleRegistrationAsync(ServerConnection connection, MuPacketFrame frame)
    {
        // Native sub_14000A890 case 0 emits the 8-byte C1 08 00 01 00 00 00 00
        // acknowledgement as its very FIRST statement -- before it validates
        // anything, before it writes the server table and before the C1 5D 50
        // replay. The GameServer blocks on this frame before it treats its
        // registration as complete, so it has to go out even for a frame we go
        // on to reject.
        await connection.SendAsync(JoinProtocol.BuildRegistrationAck(), CancellationToken.None).ConfigureAwait(false);

        if (!JoinProtocol.TryParseRegistration(frame.Raw.AsSpan(), out JoinProtocol.RegistrationRequest registration))
        {
            _log.Warn($"[ServerManager][{connection.Id}] malformed registration");
            return;
        }

        if (!_servers.TryRegister(
                connection.Id,
                registration.Id,
                registration.Port,
                registration.Name,
                registration.ServerCode,
                out RegisteredServer? registered, connection.RemoteAddress.ToString()))
        {
            // Native slot table is fixed-length (400); S13/S21 raise
            // GetFreeServerIndex() == -1 and close the socket for server 401.
            _log.Warn(
                $"[ServerManager][{connection.Id}] slot table full ({_servers.Count}/{_servers.Capacity}): " +
                "GetFreeServerIndex() == -1, closing connection");
            connection.Client.Dispose();
            return;
        }

        _ = registered;
        _log.Info(
            $"[ServerManager][{connection.Id}] ServerInfo ({registration.Name}) ({registration.Port}) ({registration.ServerCode})");

        // Report §三.6 / C-11 + §六.6: the native replay is N frames to ONE
        // receiver. `FUN_140018b50(&PTR_PTR_1443155e0, param_1, &local_118, uVar15)`
        // at C:7162 passes `param_1` — the connection that just registered — as the
        // destination for every node it walks at C:7119-7187. The pre-2026-10 N×M
        // "broadcast to everybody" reading came from a 2026-09-16 document error.
        await ReplayServerListAsync(connection).ConfigureAwait(false);
    }

    private async ValueTask ReplayServerListAsync(ServerConnection connection)
    {
        HashSet<string> replayedAddresses = new(StringComparer.Ordinal);
        foreach (RegisteredServer server in _servers.Servers)
        {
            // Only a slot that actually uploaded a head-0x50 body has something to
            // replay. The native writes the 93-byte blob exclusively from 0x50
            // (FUN_140008120 is its only writer), so a slot that never sent one
            // contributes NO entry and the native replays nothing for it.
            // The pre-2026-10-26 code synthesised a zero blob for every registered
            // slot; the fake-GS A/B (docs/JoinServer_未取证明细与补全方案, §三 B-4)
            // showed the difference directly: original emitted 0 frames on a clean
            // registration, this build emitted 1 per registered slot.
            if (server.InfoBlob is not { } infoBlob)
            {
                continue;
            }

            string ipAddress = server.IpAddress;
            if (ipAddress.Length == 0)
            {
                // Defensive: a 0x50 body always carries the sender's IP string, so a
                // stored blob implies a non-empty address. Fall back to the peer
                // address rather than replaying a headless entry.
                if (!_connectionsById.TryGetValue(server.Slot, out ServerConnection? owner))
                {
                    continue;
                }

                ipAddress = owner.RemoteAddress.ToString();
            }

            if (!replayedAddresses.Add(ipAddress))
            {
                continue;
            }

            byte[] packet = JoinProtocol.BuildServerInfoBroadcast(ipAddress, infoBlob);
            await connection.SendAsync(packet, CancellationToken.None).ConfigureAwait(false);
        }

        // Report §12.3 P2: slots only exist for registered servers, but the native
        // keeps the head-0x50 report on the connection object regardless of
        // registration — a slot that uploads 0x50 and registers afterwards still
        // contributes its entry. Replay those first-seen reports the slot table
        // does not already cover.
        foreach (KeyValuePair<string, byte[]> entry in _unregisteredInfoBlobs.Snapshot())
        {
            if (replayedAddresses.Contains(entry.Key))
            {
                continue;
            }

            replayedAddresses.Add(entry.Key);
            byte[] packet = JoinProtocol.BuildServerInfoBroadcast(entry.Key, entry.Value);
            await connection.SendAsync(packet, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async ValueTask HandleServerInfoUpdate(ServerConnection connection, MuPacketFrame frame)
    {
        // Native case 0x50 (recovered.c:7413-7457):
        //   1. FUN_140008120(pcVar10, param_3 + 3, param_3 + 0x13) stores the
        //      sender's 16-byte IP string and 74-byte service block into its own
        //      connection object, so later registrations replay it (C:7414);
        //   2. the frame is rebuilt with the C1 5D 50 header and forwarded to every
        //      slot except the sender (C:7415-7453).
        // The pre-2026-10 rewrite only forwarded: the N+1-th server to register never
        // saw the earlier servers' service data (report §三.6, "存储" face).
        if (!JoinProtocol.TryParseServerInfo(frame.Raw.AsSpan(), out string ipAddress, out byte[] infoBlob))
        {
            _log.Warn($"[ServerManager][{connection.Id}] malformed server info update");
            return;
        }

        // First-seen-wins fallback for senders that never registered: the native
        // map (DAT_1402f7fd0) inserts a key once and never updates or clears it.
        // Engineering divergence: eviction/TTL prevent client-IP history growth.
        // Registered slots go through UpdateInfo below. Native FUN_1400084b0 is
        // insert-only keyed by the 16-byte IP, so a repeat 0x50 does not replace
        // the stored block; UpdateInfo keeps that first-seen rule.
        _unregisteredInfoBlobs.TryAdd(ipAddress, infoBlob);

        RegisteredServer? stored = _servers.UpdateInfo(connection.Id, ipAddress, infoBlob);
        if (stored is null)
        {
            _log.Info(
                $"[ServerManager][{connection.Id}] server info update from an unregistered slot " +
                "(kept in the first-seen report map for later replays)");
        }

        // Native case 0x50 (recovered.c:7413-7457) forwards through the 400-slot
        // table, so an unregistered bare connection never receives the frame.
        // JS26-06 (缺口总账 2026-10-26 §三): the forward used to skip the
        // requireRegisteredCode filter (only head 0x20 passed true), which leaked
        // every service report to sockets that never registered.
        await SendToAllAsync(
            JoinProtocol.BuildServerInfoBroadcast(ipAddress, infoBlob),
            exceptSlot: connection.Id,
            requireRegisteredCode: true).ConfigureAwait(false);
    }

    private async ValueTask HandleLoginAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        if (!JoinProtocol.TryParseLogin(frame.Raw.AsSpan(), out JoinProtocol.LoginRequest login))
        {
            _log.Warn($"[AccountInfo] conn={connection.Id} malformed login");
            return;
        }

        await ProcessLoginAsync(connection, login, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>JG C1 78 overload: the frame was already parsed by TryParseJoinFrame.</summary>
    private async ValueTask HandleLoginAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        JoinProtocol.LoginRequest login,
        CancellationToken cancellationToken)
    {
        _ = frame;
        await ProcessLoginAsync(connection, login, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// head 0x01 (native <c>sub_14000B0D0</c>, <c>recovered.c:7469-7943</c>).
    /// <para>
    /// Order of the gates in the native (first-hand disasm 2026-10-31): the state
    /// record lookup, then the <c>[0x76]</c> gate (<c>0x14000b6f1</c>:
    /// <c>cmp byte [r13+76h],0 / jnz</c>) — a set byte jumps to the same target as
    /// "record not found" (<c>0x14000b6eb jz → 0x14000b983 jmp 0x148CB827C</c>, the
    /// normal-login continuation), i.e. the duplicate-login branch below is
    /// <b>skipped</b> and the login is still validated and answered; the AntiDup
    /// charset test; the canonical-HWID regex, whose failure only skips the
    /// <c>BanMacInfo</c> lookup (<c>C:7725</c>, not a 97 answer); then the password
    /// comparison; then the duplicate-login branch, which answers <b>status 3</b>
    /// and pushes <c>C1 20 30</c> to the owning server (<c>C:7798-7833</c>).
    /// The old "the byte silently drops the login" reading
    /// (<c>recovered.c:7791</c>) was a Ghidra artifact rendering that
    /// <c>jmp</c> as <c>FUN_148cb827c(); return;</c>.
    /// </para>
    /// <para>
    /// The plaintext branch (<c>DAT_1402F7E80 == 0</c>) compares the frame window against the
    /// <b>state record's <c>+0x48</c> copy</b> of <c>memb__pwd</c> when a record exists, and only
    /// falls back to a fresh column read when there is none (<c>C:7797</c>; the copy is written by
    /// the 0x40 handler at <c>C:9226-9234</c>). ★ 2026-11-05 live A/B settled it both directions:
    /// record built while the column said 'amon', column then changed to 'newpw' ⇒ native
    /// answered <c>3</c> for 'amon' and <c>0</c> for 'newpw'; with no record the same pair
    /// answered <c>0</c> and <c>1</c>. So report §三.12's reading stands — a database password
    /// change does not break a login that an existing record already vouches for — and a
    /// mid-measurement that appeared to show the opposite was an artifact of re-registering the
    /// same server code, which resets the slot and drops the session.
    /// </para>
    /// <para>
    /// The digest branch (<c>DAT_1402F7E80 != 0</c>) is the opposite and was mis-modelled until
    /// 2026-11-05: <c>C:7837-7846</c> issues its own <c>SELECT memb__pwd FROM MEMB_INFO</c>
    /// inside the branch, so a record never vouches for the password there. Measured by hiding
    /// the MEMB_INFO row after head 0x40 built the record — native answered <c>2</c> in MD5 mode
    /// and <c>3</c> in plaintext mode (<c>tools/js_native_md5_basis_probe.py</c>).
    /// </para>
    /// </summary>
    private async ValueTask ProcessLoginAsync(
        ServerConnection connection,
        JoinProtocol.LoginRequest login,
        CancellationToken cancellationToken)
    {
        string account = JoinProtocol.NormalizeAccount(login.Account);
        byte result;

        // 2026-10-31 first-hand disasm correction (recovered.c:7791 was a Ghidra
        // artifact): the native uses *(char*)(req+0x76) as `cmp byte [r13+76h],0 /
        // jnz` (0x14000b6f1) — a set byte jumps to the SAME target as
        // "record not found" (0x14000b6eb jz → 0x14000b983 jmp 0x148CB827C, the
        // normal-login continuation). So the byte gates ONLY the duplicate-login
        // branch below; the login is still validated and answered, and nothing
        // ever suppresses the reply. On the GameServer side the same byte is an
        // MD5-mode stamp (sub_14041D6A0: frame[118] = (dword_1444D42A8 == 1);
        // that global has 97 reads / 0 writes / .data initial 0, so this build
        // always stamps 0). HonorLoginBlockedFlag=0 ignores the byte entirely
        // (treats it as 0): the duplicate branch then runs for every login.
        bool skipDuplicateBranch = login.BlockedFlag && _options.HonorLoginBlockedFlag;
        if (login.BlockedFlag)
        {
            _log.Info(
                skipDuplicateBranch
                    ? $"[AccountInfo] block byte [0x76]=1 (Account: {account}) duplicate-login branch skipped (native semantics)"
                    : $"[AccountInfo] block byte [0x76]=1 ignored (HonorLoginBlockedFlag=0, Account: {account})");
        }

        AccountSession? record = _accounts.Find(account);

        // Former EVIDENCE GAP §九 乙档 7, closed by the same disasm: "no record →
        // silent return" (C:7790-7794) is the same Ghidra artifact — the native
        // jumps into the normal-login continuation (0x14000b983), matching the
        // 2026-09-16 live A/B that observed a full answer for an unknown account.
        // LoginRequiresStateRecord stays as a compatibility select; the default
        // (0 = keep answering) is the native behaviour.
        if (record is null && _options.LoginRequiresStateRecord)
        {
            _log.Warn($"[AccountInfo] login suppressed (Account: {account}) no state record (LoginRequiresStateRecord=1)");
            return;
        }

        // The wire password window is hashed/compared as raw bytes: the native
        // hands the frame pointer straight to the digest and to strcmp, so any
        // transcode in between changes high-bit passwords (recovered.c:7901).
        ReadOnlyMemory<byte> passwordBytes = login.PasswordBytes;
        if (passwordBytes.Length == 0)
        {
            passwordBytes = Encoding.UTF8.GetBytes(login.Password);
        }

        // The verified basis, kept for the D-42 record build below: the record's
        // +0x48 copy mirrors whatever this branch just compared against (the
        // record's own copy, or the fresh memb__pwd column read).
        string? stored = null;

        if (!JoinProtocol.IsValidAccountCharacters(account))
        {
            _log.Warn($"[AntiDup]warning the [Account:{account}] tries to combine invalid characters");
            result = JoinProtocol.LoginAccountNotFound;
        }
        else if (await HardwareIdRefusesLoginAsync(login.HardwareId, account, cancellationToken).ConfigureAwait(false))
        {
            result = JoinProtocol.LoginHardwareBanned;
        }
        else
        {
            // Comparison basis. Plaintext mode (<c>C:7795-7797</c>) compares the frame
            // window against the state record's copy and only falls back to a fresh
            // column read when there is no record. MD5 mode (<c>C:7837-7846</c>) never
            // looks at the record: its branch issues
            // <c>SELECT memb__pwd FROM MEMB_INFO WHERE memb___id='...'</c> itself, so a
            // record copy cannot become the digest basis there.
            // ★ 2026-11-05 live A/B confirmed the plaintext rule both ways (native vs
            // rewrite, same scratch DB): build the record while memb__pwd = 'amon', then change
            // the column to 'newpw' -> the native answered 3 for 'amon' (compared against the
            // record's copy, and duplicate because it matched) and 0 for 'newpw'; with no record
            // the same two requests answered 0 and 1 (fresh read). A first measurement had looked
            // like the opposite, but that run had opened a second registration on the same
            // server code in between, which resets the slot and drops the session -- see the
            // 取证 note in docs/JoinServer_协议与取证手册.md.
            if (!_options.Md5Encryption && record is { Password.Length: > 0 })
            {
                stored = record.Password;
            }
            else
            {
                stored = await _repository.GetPasswordHashAsync(account, cancellationToken).ConfigureAwait(false);
            }

            if (stored is null)
            {
                result = JoinProtocol.LoginAccountNotFound;
            }
            else if (_options.Md5Encryption)
            {
                result = WzMd5.Verify(passwordBytes.Span, stored, account)
                    ? JoinProtocol.LoginSuccess
                    : JoinProtocol.LoginBadPassword;
            }
            else
            {
                result = PasswordMatches(stored, passwordBytes.Span)
                    ? JoinProtocol.LoginSuccess
                    : JoinProtocol.LoginBadPassword;
            }
        }

        // Report §三.13 / C-40: a verified password for an account that already has
        // a state record means the account is online elsewhere. The native answers
        // status 3 and pushes the kick to the owning server (C:7798-7830) — unless
        // the request's [0x76] byte is set, which skips this branch entirely
        // (0x14000b6f1 jnz; see the gate comment above).
        bool duplicate = result == JoinProtocol.LoginSuccess
            && record is not null
            && !skipDuplicateBranch;
        if (duplicate)
        {
            result = JoinProtocol.LoginDuplicate;
        }

        if (result == JoinProtocol.LoginSuccess)
        {
            // ★ 2026-11-05 live A/B reverses the earlier static reading (and retires the
            // `LoginWritesConnectMemb` switch that was built on it). On a native instance
            // with an empty state table, a 0x01 whose password matched left
            // MEMB_STAT = (ConnectStat 1, ServerName <the owning slot's name>, IP '',
            // ConnectTM now, DisConnectTM NULL, HWID <as reported>) while the GS socket
            // was still open, and a second GS's 0x01 for the same account (answer 3) did
            // not rewrite it. A 0x01 with a wrong password (answer 0) wrote nothing at
            // all. So: the write belongs to the success branch only, and the native
            // passes no client IP here.
            string? serverName = _servers.FindBySlot(connection.Id)?.Name;
            if (serverName is null)
            {
                // JS26-12 (缺口总账 2026-10-26 §三): an unresolvable owning server
                // must not put the literal "undefined" into MEMB_STAT.ServerName —
                // the native reads the name from its slot table and never writes a
                // fallback. Skip the write and say why.
                _log.Account(
                    $"[AccountInfo] login-time WZ_CONNECT_MEMB skipped (Account: {account}) " +
                    $"owning server unknown for connection {connection.Id}");
            }
            else
            {
                await _repository.ConnectMemberAsync(
                    account,
                    serverName,
                    string.Empty,
                    login.HardwareId,
                    cancellationToken).ConfigureAwait(false);
                // The row is now this connection's responsibility: hand it to the
                // 0x02 / connection-close paths (see _loginClaims).
                _loginClaims
                    .GetOrAdd(connection.Id, _ => new ConcurrentDictionary<string, LoginClaim>(StringComparer.Ordinal))
                    [account] = new LoginClaim(account, serverName, login.HardwareId);
                _log.Account($"[AccountInfo] login-time WZ_CONNECT_MEMB (Account: {account})");
            }
        }

        _log.Account(
            $"[AccountInfo] login (Account: {account}, IpAddress: {connection.RemoteAddress}, " +
            $"SessionIndex: {login.SessionIndex}) result={result}");

        // The native builds the success/duplicate answer through the same field set as
        // the 0x40 answer (AccountIndex, credential, bloc_code, memb_guid, AccountLevel,
        // expiry text) — see JoinProtocol.BuildLoginResponse for the two DB mutations
        // that pinned it. Refusal answers leave those windows unwritten.
        long answerAccountIndex = 0;
        string answerCredential = string.Empty;
        byte answerBlocCode = 0;
        uint answerMemberGuid = 0;
        ushort answerLevel = 0;
        string answerExpireDate = string.Empty;
        // Kept at this scope for the D-42 record build below: the record mirrors
        // the same MEMB_INFO row the reply windows were filled from.
        AccountRow? answerRow = null;
        if (result is JoinProtocol.LoginSuccess or JoinProtocol.LoginDuplicate)
        {
            answerRow =
                await _repository.GetAccountRowAsync(account, cancellationToken).ConfigureAwait(false);
            AccountLevelRow? answerLevelRow =
                await _repository.GetAccountLevelAsync(account, cancellationToken).ConfigureAwait(false);
            AccountIndexLookup answerIndex =
                await _repository.GetAccountIndexAsync(account, cancellationToken).ConfigureAwait(false);
            answerAccountIndex = answerIndex.Index;
            if (answerRow is not null)
            {
                // Same selection byte as the restore path: ChangePersonalCode picks
                // memb__pwd, otherwise sno__numb.
                answerCredential = _options.RestoreUsesMembPwd ? answerRow.Password : answerRow.SerialNumber;
                answerBlocCode = answerRow.BlocCode;
                answerMemberGuid = unchecked((uint)answerRow.MemberGuid);
            }

            if (answerLevelRow is not null)
            {
                answerLevel = answerLevelRow.AccountLevel;
                answerExpireDate = answerLevelRow.AccountExpireDate;
            }
        }

        if (result == JoinProtocol.LoginSuccess)
        {
            // ★ D-42 (2026-11-05 8-case matrix, native × rewrite on one scratch DB):
            // the native head-0x01 success creates the state record on the spot.
            // Evidence: the same connection's 0x01 → 0x40 answers 25 (the WZ_StateLoad
            // refusal needs a record the login built), with a 0x02 in between it
            // answers 1 (0x02 removes the record), and a second GameServer's 0x01
            // answers 3 + C1 20 30 (the duplicate branch reads the record,
            // C:7798-7833). This closes the last half-open side of the cross-server
            // decision in 文档/跨服联动缺陷台账_2026-10-26.md §13.8: the GameServer side
            // landed the 25-branch identity supplement on 2026-11-05, so its
            // enter-world 0x40 now takes the native "record exists" refusal without
            // losing the account identity (which the login reply at [24..31] already
            // carries and HandleJoinLoginReply consumes).
            //
            // Field map mirrors the head-0x40 builder (C:9295-9334) with what this
            // path has at hand. Pinned by live capture: +0xB2 = the login frame's
            // [4..5] (head-0x30 probe pushed it back out), +0xB8 = the sender slot's
            // registered code, +0x48 = the verified password basis (matrix case ④'s
            // duplicate match), account = normalized lowercase. The success
            // continuation is Themida-VM'd (0x148CB827C), so +0x40/+0x68/+0xB4 are
            // unpinned for a bare 0x01; they carry the reply's AccountIndex (the
            // identity the GameServer keeps), the request's canonical HWID and the
            // reply's memb_guid — registered as micro-choices in JS-D.json D-42.
            // Insert-if-absent: a concurrent 0x40 reservation keeps the key, and a
            // [0x76]-stamped re-login must not clobber a mid-move hand-off.
            RegisteredServer? owningServer = _servers.FindBySlot(connection.Id);
            AccountSession? loginRecord = _accounts.TryAddLogin(
                account,
                owningServer?.ServerCode ?? UnregisteredSlotServerCode,
                connection.Id,
                login.SessionIndex,
                login.HardwareId,
                answerRow?.SerialNumber ?? string.Empty,
                stored ?? string.Empty,
                answerRow?.MemberGuid ?? 0,
                answerAccountIndex);
            _log.Account(
                loginRecord is not null
                    ? $"[AccountInfo] login state record created (Account: {account}, " +
                      $"ServerCode: {owningServer?.ServerCode ?? UnregisteredSlotServerCode}, " +
                      $"UserIndex: {login.SessionIndex}, AccountIndex: {answerAccountIndex})"
                    : $"[AccountInfo] login state record skipped (Account: {account}) " +
                      "the key is already owned by a concurrent restore");
        }

        // Native sends the 80-byte answer FIRST, then the kick (C:7802 -> C:7828).
        await connection.SendAsync(
            JoinProtocol.BuildLoginResponse(
                login.SessionIndex,
                account,
                result,
                answerAccountIndex,
                answerCredential,
                answerBlocCode,
                answerMemberGuid,
                answerLevel,
                answerExpireDate),
            CancellationToken.None).ConfigureAwait(false);

        if (duplicate && record is not null)
        {
            await PushForceLogoutAsync(connection, record).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Report §三.13 / report §六.4: <c>BuildForceLogout</c> existed but had no
    /// production call site, there was no result 3 and no duplicate-login test, so
    /// the same account could be online on two servers at once. This is that call
    /// site: the kick goes to the slot whose registered code equals the record's
    /// server code (native <c>C:7804-7828</c> compares
    /// <c>(&amp;DAT_1443081cc)[slot]</c> with the record's code and, when no slot
    /// matches, simply returns).
    /// </summary>
    /// <summary>
    /// Resolves the connection that owns a server code the same way the native
    /// does: scan the slot table from index 0 (<c>C:7804-7828</c>) and take the
    /// first slot whose registered code matches. Going through
    /// <see cref="ServerRegistry.FindByCode"/> (slot-ordered) instead of iterating
    /// the connection dictionary keeps the choice deterministic when one code is
    /// registered more than once.
    /// </summary>
    private ServerConnection? FindOwnerConnectionByCode(ushort serverCode)
    {
        RegisteredServer? slot = _servers.FindByCode(serverCode);
        return slot is not null && _connectionsById.TryGetValue(slot.Slot, out ServerConnection? connection)
            ? connection
            : null;
    }

    private async ValueTask PushForceLogoutAsync(ServerConnection requester, AccountSession record)
    {
        _ = requester;
        // The native scan starts at slot 0 and takes the first slot whose registered
        // code equals the record's server code (C:7804-7828). It does NOT exclude the
        // requester: a re-login on the same GameServer legitimately kicks its own
        // session.
        ServerConnection? owner = FindOwnerConnectionByCode(record.ServerCode);
        if (owner is null)
        {
            _log.Account(
                $"[AccountInfo] duplicate login (Account: {record.Account}) but owning server " +
                $"{record.ServerCode} is not connected: no C1 20 30 pushed");
            return;
        }

        // C1 20 30 [24..31] = record +0x40 (C:7825), i.e. the AccountIndex the owning
        // GameServer was handed by this account's 0x01/0x40 reply at [24..31]; the
        // GameServer compares it against the identity it stored before it kicks.
        byte[] kick = JoinProtocol.BuildForceLogout(record.UserIndex, record.Account, (ulong)record.AccountIndex);
        try
        {
            await owner.SendAsync(kick, CancellationToken.None).ConfigureAwait(false);
            _log.Account(
                $"[AccountInfo] duplicate login (Account: {record.Account}) kicked owner server " +
                $"{record.ServerCode} (UserIndex {record.UserIndex})");
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            RecordSendFailure(owner, exception);
        }
    }

    /// <summary>
    /// Whether the reported hardware id blocks this login with result 97.
    /// <para>
    /// 2026-11-05 native A/B reverses the earlier D-JS-9 reading. Against the fully
    /// wired MUPAK JoinServer, with the account and password held constant and only the
    /// hardware id varied: canonical 8x8-hex-with-7-dashes answers 0 (the password
    /// branch), while <c>bad-hwid-shape</c> and a six-group id both answer <c>97</c> —
    /// and <c>BanMacInfo</c> is empty in that database, so no ban row can explain it.
    /// A non-canonical id therefore answers 97 on its own; the shape is not merely a
    /// switch that skips the lookup.
    /// </para>
    /// </summary>
    private async ValueTask<bool> HardwareIdRefusesLoginAsync(
        string hardwareId,
        string account,
        CancellationToken cancellationToken)
    {
        if (!JoinProtocol.IsCanonicalHardwareId(hardwareId))
        {
            _log.Info(
                $"[AccountInfo] hardware id is not canonical, refusing login (Account: {account})");
            return true;
        }

        return await _repository.IsHardwareBannedAsync(hardwareId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Plaintext (<c>MD5Encryption=0</c>) comparison: the native strcmps the
    /// stored password against the frame window byte for byte, so the comparison
    /// must not go through a lossy decode of the wire bytes.
    /// </summary>
    private static bool PasswordMatches(string stored, ReadOnlySpan<byte> provided)
    {
        byte[] storedBytes = Encoding.UTF8.GetBytes(stored);
        int storedLength = Array.IndexOf(storedBytes, (byte)0);
        if (storedLength >= 0)
        {
            storedBytes = storedBytes[..storedLength];
        }

        return provided.SequenceEqual(storedBytes);
    }

    /// <summary>
    /// head 0x02 (native <c>sub_14000C3F0</c>, <c>recovered.c:8124-8234</c>).
    /// <para>
    /// Three fixes from the gap report landed here:
    /// </para>
    /// <list type="number">
    /// <item><b><c>[0x30] == 1</c> is a short-circuit</b> (<c>C:8132</c>): status 1,
    /// no state lookup, no SQL, no record removal — it is the statement before the
    /// record work, not a field that gets parsed and dropped (§三.7 / C-19).</item>
    /// <item><b>The 30 s window is the record's own move flag</b>
    /// (<c>(record+0xBA == 0) || (GetTickCount() - record+0xBC &gt; 29999)</c>,
    /// <c>C:8173-8174</c>), not an independent per-account timestamp dictionary
    /// (§三.8 / C-22).</item>
    /// <item><b>Exactly one answer frame</b>: the requester is the owner, the native
    /// sends one <c>C1 28 02</c> (<c>C:8188</c>) and never pushes a second one
    /// through the cleanup path (§三 D-JS-8).</item>
    /// </list>
    /// </summary>
    private async ValueTask HandleDisconnectAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        if (!JoinProtocol.TryParseDisconnect(frame.Raw.AsSpan(), out JoinProtocol.DisconnectRequest disconnect))
        {
            _log.Warn($"[AccountInfo] conn={connection.Id} malformed disconnect");
            return;
        }

        string account = JoinProtocol.NormalizeAccount(disconnect.Account);

        // Native C:8132: request +0x30 == 1 jumps over every gate and every side
        // effect; the frame's status byte keeps its initial value 1.
        if (disconnect.Flag == 1)
        {
            _log.Info($"[AccountInfo] disconnect short-circuit [0x30]=1 (Account: {account})");
            await connection.SendAsync(
                JoinProtocol.BuildDisconnectResponse(
                    disconnect.SessionIndex,
                    account,
                    JoinProtocol.DisconnectAccepted,
                    disconnect.Echo,
                    disconnect.AccountWindow),
                CancellationToken.None).ConfigureAwait(false);
            return;
        }

        // The record's server code is the code of the server that registered this
        // connection, NOT the request's +4 word (that is the client session index,
        // compared against the record's UserIndex). D-C7-3 (核清 2026-10-30): the
        // fallback value is dead here — the `server is not null` gate below refuses
        // before it is ever read — but it stays in the slot-code namespace so no
        // request field can masquerade as a server code (native: C:8169 compares
        // against the sender slot's code; +4 only feeds the UserIndex compare C:8165).
        RegisteredServer? server = _servers.FindBySlot(connection.Id);
        ushort serverCode = server?.ServerCode ?? UnregisteredSlotServerCode;
        AccountSession? record = _accounts.Find(account);

        byte result = JoinProtocol.DisconnectRejected;
        if (record is not null &&
            record.ServerCode == serverCode &&
            record.UserIndex == disconnect.SessionIndex &&
            _servers.FindBySlot(connection.Id) is not null &&
            AccountRegistry.IsMoveWindowOpen(record, DateTime.UtcNow, _accounts.MovedCleanupWindow))
        {
            result = JoinProtocol.DisconnectAccepted;
        }

        // Native order: WZ_DISCONNECT_MEMB (C:8183) -> send the answer (C:8188) ->
        // FUN_140005B70 DEL (C:8190) -> state record removal (C:8218). The pre-fix
        // rewrite removed the record and released the HWID before answering, so a
        // slow/failed database call could swallow the only answer the GameServer
        // sees (GG-12 #3). A repository failure is logged but never suppresses the
        // protocol answer.
        if (result == JoinProtocol.DisconnectAccepted && record is not null)
        {
            if (server is null)
            {
                // JS26-12: the owning slot could not be resolved, so there is no
                // server name to hand WZ_DISCONNECT_MEMB — the native would read
                // it from its slot table and find nothing to write. Skip the
                // write (and the deferral, which would only replay the same
                // unresolvable name) instead of writing "undefined" into MEMB_STAT.
                _log.Account(
                    $"[AccountInfo] explicit disconnect skipped WZ_DISCONNECT_MEMB (Account: {record.Account}) " +
                    $"owning server unknown for connection {connection.Id}");
            }
            else
            {
                long failuresBefore = DatabaseFailureCount();
                try
                {
                    await _repository.DisconnectMemberAsync(
                        record.Account,
                        server.Name,
                        record.IpAddress,
                        record.HardwareId,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    _log.Warn(
                        $"[AccountInfo] explicit disconnect repository failed account={record.Account} " +
                        $"server={record.ServerCode}: {exception.Message}");
                }

                // Report §12.3 P1: the record is unlinked below regardless, so a failed
                // WZ_DISCONNECT_MEMB would strand the account as "online" in MEMB_STAT.
                // Queue it for the cleanup loop (dropped automatically if the account
                // re-connects before the retry runs).
                if (DatabaseFailureCount() != failuresBefore)
                {
                    _deferredDisconnects[record.Account] = new DeferredDisconnect(
                        record.Account,
                        server.Name,
                        record.IpAddress,
                        record.HardwareId,
                        "explicit disconnect");
                    _log.Account(
                        $"[AccountInfo] disconnect deferred (Account: {record.Account}) " +
                        "WZ_DISCONNECT_MEMB failed during 'explicit disconnect'; " +
                        "the disconnect is replayed by the cleanup loop");
                }
            }
        }
        else if (record is null
            && _loginClaims.TryGetValue(connection.Id, out ConcurrentDictionary<string, LoginClaim>? claims)
            && claims.TryRemove(account, out LoginClaim claim))
        {
            // Residual window only (D-42 landed 2026-11-06): a login whose record was
            // raced away by a concurrent 0x40 reservation or removed by a teardown
            // between the login and this 0x02. The normal login-only path now answers
            // through the record the login built (accept + the row taken down). The
            // native still takes the row down here too (measured: 0x01 then 0x02
            // leaves MEMB_STAT.ConnectStat = 0 with the socket open), so replay the
            // disconnect from the claim. The answer byte is left as the gates
            // computed it: this only repairs the table, not the reply.
            long failuresBefore = DatabaseFailureCount();
            try
            {
                await _repository.DisconnectMemberAsync(
                    claim.Account,
                    claim.ServerName,
                    string.Empty,
                    claim.HardwareId,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _log.Warn(
                    $"[AccountInfo] login-claim disconnect failed account={claim.Account} "
                    + $"server={claim.ServerName}: {exception.Message}");
            }

            if (DatabaseFailureCount() != failuresBefore)
            {
                _deferredDisconnects[claim.Account] = new DeferredDisconnect(
                    claim.Account, claim.ServerName, string.Empty, claim.HardwareId, "login claim");
            }
        }

        await connection.SendAsync(
            JoinProtocol.BuildDisconnectResponse(
                disconnect.SessionIndex, account, result, disconnect.Echo, disconnect.AccountWindow),
            CancellationToken.None).ConfigureAwait(false);

        if (result == JoinProtocol.DisconnectAccepted)
        {
            AccountSession? session = _accounts.RemoveIfMatch(account, serverCode, connection.Id);
            if (session is not null)
            {
                ReleaseHardwareEntry(session);
                _log.Account(
                    $"[AccountInfo] session cleanup reason=explicit disconnect account={session.Account} " +
                    $"server={session.ServerCode} hwid={session.HardwareId}");
            }
        }
    }

    private async ValueTask HandleConnectAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        if (!JoinProtocol.TryParseConnect(frame.Raw.AsSpan(), out JoinProtocol.ConnectRequest connect))
        {
            _log.Warn($"[AccountInfo] conn={connection.Id} malformed connect");
            return;
        }

        await HandleConnectCoreAsync(connection, connect, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Body of head 0x04 only (native <c>sub_14000CCD0</c>) — the post-move
    /// re-authentication a GameServer sends after a head-0x03 transfer.
    /// <para>
    /// Gates taken from <c>recovered.c:8720-8730</c>: <c>WZ_StateLoad</c> must FIND
    /// a record, its move flag (<c>+0xBA</c>) must be set, and request
    /// <c>+0x20..0x2F</c> must equal the record's 16-byte state stamp. There is no
    /// server-code gate and no time window on this head.
    /// </para>
    /// <para>
    /// Native sequence: WZ_StateLoad + gates -> MEMB_INFO(sno__numb,bloc_code) ->
    /// WZ_GetAccountLevel -> the C1 58 04 response -> WZ_CONNECT_MEMB -> state
    /// record rewrite (flag cleared, stamp reset). Status at response <b>+42</b>:
    /// 1 happy path, 2 = MEMB_INFO or WZ_GetAccountLevel row missing (LABEL_27),
    /// 4 = no record / flag clear / stamp mismatch.
    /// </para>
    /// <para>
    /// CORRECTION 2026-10-24 (report §七.9): <c>SELECT AccountIndex FROM
    /// AccountCharacter</c> appears exactly once in the whole native —
    /// <c>C:9284</c>, inside head 0x40. Head 0x04 <b>reuses the record's value</b>;
    /// the rewrite used to run one extra query here.
    /// </para>
    /// </summary>
    private async ValueTask HandleConnectCoreAsync(
        ServerConnection connection,
        JoinProtocol.ConnectRequest connect,
        CancellationToken cancellationToken)
    {
        string account = JoinProtocol.NormalizeAccount(connect.Account);

        // The record's server code is the code of the server that registered this
        // connection, never request +4 (that is the client session index — it only
        // ever lands in the record's UserIndex, recovered.c:8790). D-C7-3 (核清
        // 2026-10-30): native writes the SENDER SLOT's code unconditionally
        // (recovered.c:8791) and this head has no registration gate, so an
        // unregistered sender's record must carry the slot residual
        // (<see cref="UnregisteredSlotServerCode"/>, C:17510-17511) — the old
        // request-field fallback let a crafted frame pin a record's identity on an
        // arbitrary server code.
        RegisteredServer? server = _servers.FindBySlot(connection.Id);
        ushort serverCode = server?.ServerCode ?? UnregisteredSlotServerCode;

        // Native does exactly ONE WZ_StateLoad (C:8720) and reads record +0x40 off
        // that snapshot for the reply's [80..87] (C:8722) before any gate runs, so
        // the answer carries the account index even when the stamp check fails.
        // When no record exists the native never reaches the assignment and the
        // slot keeps its -1 initializer.
        AccountSession? record = _accounts.Find(account);
        ulong replyAccountIndex = record is null
            ? JoinProtocol.NoRecordAccountIndex
            : (ulong)record.AccountIndex;

        // Native C:8721-8722: as soon as WZ_StateLoad finds a record, the reply's
        // [6..17) is re-copied from the record's stored account (11 bytes,
        // NUL-padded) — overwriting the in-place-lowered request window. The
        // request-derived window (case folded, tail after the NUL preserved)
        // therefore only reaches the wire on the no-record refusal; every
        // record-found branch (stamp mismatch, missing rows, success) answers
        // with the record form. Measured live 2026-11-05,
        // tools/js_native_move_window_probe.py.
        ReadOnlyMemory<byte> replyAccountWindow = record is null
            ? connect.AccountWindow
            : JoinProtocol.RecordAccountWindow(record.Account);

        if (!_accounts.TryMatchMoveStamp(account, connect.Ticket.Span))
        {
            // Native status 4 (n4_1 = 4): the same branch covers a failed
            // WZ_StateLoad, a clear move flag and a stamp mismatch. The native
            // returns here BEFORE it touches [43..75], so those bytes stay stale
            // stack -- the rewrite leaves them zero. [80..87] is NOT part of that
            // window: it is written whenever a record was loaded.
            _log.Warn($"[AccountInfo] connect rejected (Account: {account}) no pending move / state stamp mismatch");
            await connection.SendAsync(
                JoinProtocol.BuildConnectResponse(
                    connect.SessionIndex, account, connect.AccountEcho, JoinProtocol.ConnectRejected,
                    string.Empty, 0, 0, string.Empty, seedStateBlob: false, accountIndex: replyAccountIndex,
                    accountWindow: replyAccountWindow, accountEchoWindow: connect.AccountEchoWindow),
                CancellationToken.None).ConfigureAwait(false);
            return;
        }

        AccountRow? row = await _repository.GetAccountRowAsync(account, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            // Native: SQLFetch returns 100 (empty) -> LABEL_27 -> status 2, also
            // before [43..75] is written.
            _log.Warn($"[AccountInfo] connect failed (Account: {account}) MEMB_INFO row missing");
            await connection.SendAsync(
                JoinProtocol.BuildConnectResponse(
                    connect.SessionIndex, account, connect.AccountEcho, JoinProtocol.ConnectRowMissing,
                    string.Empty, 0, 0, string.Empty, seedStateBlob: false, accountIndex: replyAccountIndex,
                    accountWindow: replyAccountWindow, accountEchoWindow: connect.AccountEchoWindow),
                CancellationToken.None).ConfigureAwait(false);
            return;
        }

        AccountLevelRow? level = await _repository.GetAccountLevelAsync(account, cancellationToken).ConfigureAwait(false);
        if (level is null)
        {
            // Native LABEL_27 again: WZ_GetAccountLevel returning no row is also
            // status 2. Here [43..52] HAS been written (bloc_code + the state-blob
            // fields from the record) but the level and expiry have not.
            _log.Warn($"[AccountInfo] connect failed (Account: {account}) WZ_GetAccountLevel returned no row");
            await connection.SendAsync(
                JoinProtocol.BuildConnectResponse(
                    connect.SessionIndex, account, connect.AccountEcho, JoinProtocol.ConnectRowMissing,
                    row.SerialNumber, row.BlocCode, 0, string.Empty, accountIndex: replyAccountIndex,
                    accountWindow: replyAccountWindow, accountEchoWindow: connect.AccountEchoWindow),
                CancellationToken.None).ConfigureAwait(false);
            return;
        }

        await connection.SendAsync(
            JoinProtocol.BuildConnectResponse(
                connect.SessionIndex,
                account,
                connect.AccountEcho,
                JoinProtocol.ConnectAccepted,
                row.SerialNumber,
                row.BlocCode,
                level.AccountLevel,
                level.AccountExpireDate,
                accountWindow: replyAccountWindow,
                accountEchoWindow: connect.AccountEchoWindow,
                lastServerCode: record?.LastServerCode ?? 0xFFFF,
                map: record?.Map ?? 0,
                mapTail6: record?.MapTail6 ?? 0,
                mapTail7: record?.MapTail7 ?? 0,
                moveTail36: record?.MoveTail36 ?? 0,
                moveTail37: record?.MoveTail37 ?? 0,
                moveTail38: record?.MoveTail38 ?? 0,
                accountIndex: replyAccountIndex),
            CancellationToken.None).ConfigureAwait(false);

        // Native sends the response BEFORE the WZ_CONNECT_MEMB write. Argument
        // order is (account, ServerName, IP, HardwareID), and on this head both
        // values come from the state record (they were loaded from MEMB_STAT on
        // the 0x40 path), not from a fresh MEMB_STAT query.
        // JS26-12: an unresolvable owning server means there is no ServerName to
        // write — skip the call instead of writing "undefined" into MEMB_STAT.
        if (server is null)
        {
            _log.Account(
                $"[AccountInfo] connect skipped WZ_CONNECT_MEMB (Account: {account}) " +
                $"owning server unknown for connection {connection.Id}");
        }
        else
        {
            await _repository.ConnectMemberAsync(
                account,
                server.Name,
                // 2026-11-05 live A/B: the native passes whatever MEMB_STAT already holds and
                // never substitutes the GameServer's own socket address (measured: a row with
                // IP '' stays '' through 0x01/0x40/0x02 on the native, while this fallback wrote
                // 127.0.0.1 into the client-IP column that DS/GS read).
                record?.IpAddress ?? string.Empty,
                record?.HardwareId ?? string.Empty,
                cancellationToken).ConfigureAwait(false);
        }

        // Native tail (recovered.c:8790-8827): the record takes the new server
        // code, the account index it already carries, and the move flag plus the
        // 16-byte stamp are reset. No AccountCharacter query on this head (§七.9).
        _accounts.CompleteReconnect(
            account,
            serverCode,
            connect.SessionIndex,
            connection.Id,
            record?.AccountIndex ?? 0,
            record?.IpAddress ?? string.Empty,
            record?.HardwareId ?? string.Empty);

        // Native tail (C:8800-8826) rewrites the record field-for-field from the
        // snapshot it loaded at the top of the handler: record +0x40 is written back
        // as it was read (`local_218 = local_f8`, C:8802). There is nothing here that
        // adopts a value from the request, so the previous revision's attempt to store
        // `connect.Identity` — actually the tail bytes of the 11-byte account echo at
        // +0x18 (C:8685) — into the record was pure corruption of the account index
        // the kick and the sweep push read.

        _log.Account(
            $"[AccountInfo] Account connected (Account: {account}, IpAddress: {connection.RemoteAddress}, " +
            $"GameServerCode: {serverCode})");
    }

    private async ValueTask HandleAccountLevelAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        if (!JoinProtocol.TryParseAccountLevel(frame.Raw.AsSpan(), out string account, out ulong echo))
        {
            return;
        }

        account = JoinProtocol.NormalizeAccount(account);
        // Native FUN_14000D270 runs WZ_StateLoad FIRST and returns without sending
        // anything at all when the account has no state record
        // (recovered.c:8932-8933 and the bare return at 8968-8969).
        AccountSession? record = _accounts.Find(account);
        if (record is null)
        {
            _log.Warn($"[AccountInfo] account-level query ignored, no state record (Account: {account})");
            return;
        }

        AccountLevelRow? level = await _repository.GetAccountLevelAsync(account, cancellationToken).ConfigureAwait(false);
        // [4..5] is an echo of the request word, not a server code -- the native
        // copies it straight through (sub_14000D270 writes v35 = *(WORD*)(req+4)).
        ushort sessionIndex = frame.Raw.AsSpan().Length >= 6
            ? BinaryPrimitives.ReadUInt16LittleEndian(frame.Raw.AsSpan().Slice(4, 2))
            : (ushort)0;
        // Native FUN_14000D270 leaves the level word at 0 when the
        // WZ_GetAccountLevel fetch returns 100 (no row) — recovered.c:8941-8944.
        await connection.SendAsync(
            JoinProtocol.BuildAccountLevelResponse(
                sessionIndex,
                account,
                echo,
                level?.AccountLevel ?? 0,
                level?.AccountExpireDate ?? string.Empty),
            CancellationToken.None).ConfigureAwait(false);
    }

    private void HandleAllowConnection(ServerConnection connection, MuPacketFrame frame)
    {
        // Native dispatcher case 0x10 (recovered.c:7207-7300), full semantics:
        //   1. the ONLY packet field read is the account at [6..16] (C:7259);
        //   2. no state record -> break: no write, no reply, no log (C:7260);
        //   3. hit -> AllowConectionManager CHANGE with four values taken from the
        //      record: HWID (record+0x68), account (record+0x30), server code
        //      (record+0xC0) and last server code (record+0xC2) — C:7261-7262;
        //   4. then the record is rewritten with its whole move/rate block
        //      +0xC0..0xD7 zeroed (C:7290-7298);
        //   5. and NOTHING is ever sent back.
        if (frame.Raw.AsSpan().Length < 0x11)
        {
            return;
        }

        string account = JoinProtocol.NormalizeAccount(JoinProtocol.ReadFixedString(frame.Raw.AsSpan().Slice(6, JoinProtocol.AccountLength)));

        AccountSession? record = _accounts.Find(account);
        if (record is null)
        {
            // Silent no-op, exactly like the native break.
            return;
        }

        _ = connection;
        _log.Info(
            _connections.Change(record.HardwareId, account, record.LastServerCode, record.NextServerCode));

        if (_accounts.ClearMoveState(account) is null)
        {
            _log.Warn($"[AccountInfo] allow-connection state reset failed (Account: {account})");
        }
    }

    private async ValueTask HandleSetAccountLevelAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        _ = connection;
        if (!JoinProtocol.TryParseSetAccountLevel(
                frame.Raw.AsSpan(),
                out string account,
                out ushort level,
                out uint expireTime))
        {
            return;
        }

        account = JoinProtocol.NormalizeAccount(account);
        // Native case 0x11 passes three varargs to WZ_SetAccountLevel: account,
        // level and the AccountExpireTime DWORD at +0x14 (recovered.c:7301-7304).
        await _repository.SetAccountLevelAsync(account, level, expireTime, cancellationToken).ConfigureAwait(false);
        _log.Info($"[AccountInfo] WZ_SetAccountLevel (Account: {account}, Level: {level}, ExpireTime: {expireTime})");
    }

    private async ValueTask HandleUserCountAsync(ServerConnection connection, MuPacketFrame frame)
    {
        if (!JoinProtocol.TryParseUserCount(frame.Raw.AsSpan(), out JoinProtocol.UserCountUpdate update))
        {
            return;
        }

        // req+4 is the current user count, req+6 the maximum (see
        // JoinProtocol.UserCountUpdate). The broadcast identifies the sending
        // server by its SLOT's registered server code, not by a request field:
        // recovered.c:7317-7318 reads (&DAT_1443081cc)[slot*0x44] for [4..5].
        _servers.UpdateUserCount(connection.Id, update.CurUserCount, update.MaxUserCount);
        if (DateTime.UtcNow - connection.LastCountBroadcast < TimeSpan.FromSeconds(6))
        {
            return;
        }

        connection.LastCountBroadcast = DateTime.UtcNow;
        RegisteredServer? self = _servers.FindBySlot(connection.Id);
        byte[] packet = JoinProtocol.BuildUserCountPacket(
            self?.ServerCode ?? 0,
            update.CurUserCount,
            update.MaxUserCount,
            update.Percent,
            update.Flag);
        // Native case 0x20 (recovered.c:7323-7331) walks all 400 slots with
        // `slot code != DAT_1402f7e60` — it does NOT skip the reporter, so the
        // reporting server receives its own count back (report §四人 D-2). The
        // global has no writer anywhere in the dump (report §九 甲档 4), so at rest
        // the filter only drops code 0.
        await SendToAllAsync(packet, exceptSlot: -1, requireRegisteredCode: true).ConfigureAwait(false);
        // ★ 2026-10-17：UDP 走**自己的 8 字节帧**（C1 08 02 + QueueSize u32），
        //   不能复用上面那 12 字节 TCP 广播帧 —— 见 JoinProtocol.BuildUdpStatusPacket。
        // JS27-03：尾部 u32 是队列积压（QueueSize），不是本帧的人数 —— 原版窗口标题
        //   `(QueueSize : %d)` 与帧尾读的是同一个全局 dword_144315710。
        // NOTE: the native's only verified sendto is the WM_TIMER path; this extra
        // refresh right after a 0x20 report is a deliberate availability divergence
        // (same frame, earlier), not an equivalence claim.
        await SendUdpStatusAsync(JoinProtocol.BuildUdpStatusPacket((uint)QueueSize)).ConfigureAwait(false);
    }

    private async ValueTask HandleAccountQueryAsync(ServerConnection connection, MuPacketFrame frame)
    {
        // Native case 0x30: parse the queried account and push a C1 28 42
        // notification to whichever registered server currently owns it.
        _ = connection;
        if (frame.Raw.AsSpan().Length < 0x0E)
        {
            return;
        }

        string account = JoinProtocol.NormalizeAccount(JoinProtocol.ReadFixedString(frame.Raw.AsSpan().Slice(3, JoinProtocol.AccountLength)));
        AccountSession? session = _accounts.Find(account);
        if (session is null)
        {
            _log.Info($"[AccountInfo] query miss (Account: {account})");
            return;
        }

        // The owner is the registered server whose code equals the record's
        // server code — recovered.c:7389-7392 compares
        // (&DAT_1443081cc)[slot*0x44] with the record's own server-code field.
        ServerConnection? owner = FindOwnerConnectionByCode(session.ServerCode);
        if (owner is null)
        {
            _log.Info($"[AccountInfo] query miss (Account: {account}) owning server {session.ServerCode} is not connected");
            return;
        }

        await owner.SendAsync(
            JoinProtocol.BuildAccountNotification(session.UserIndex, account),
            CancellationToken.None).ConfigureAwait(false);
        _log.Info(
            $"[AccountInfo] notified owner server {session.ServerCode} about {account} " +
            $"(UserIndex {session.UserIndex})");
    }

    /// <summary>
    /// head 0x40 — restore / reconnect (native <c>sub_14000D480</c>).
    /// <para>
    /// <b>Not</b> a synonym for head 0x04. It shares only the middle of the
    /// sequence (WZ_StateLoad → MEMB_STAT → MEMB_INFO → WZ_GetAccountLevel →
    /// WZ_CONNECT_MEMB) and differs at both ends: it answers with the
    /// login-shaped <c>C1 50 01</c> frame -- status at <b>[46]</b>, 1 accepted /
    /// 25 failed -- instead of <c>C1 58 04</c>, and it runs extra gates the
    /// connect path has none of (type-aware HWID limit, process-wide account
    /// count cap, <c>bloc_code == 1</c> block, AccountCharacter index echoed
    /// into [24..31], 14-byte credential at [32..45]).
    /// </para>
    /// <para>
    /// 2026-10-24 fixes: a missing <c>AccountCharacter</c> row is now status 25
    /// (§三.10 / D-05); the record captures <c>memb__pwd</c> (+0x48),
    /// <c>memb_guid</c> (+0xB4) and the request's 8-byte identity block (+0x40)
    /// that later frames echo (§三.12).
    /// </para>
    /// </summary>
    private async ValueTask HandleRestoreAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        // Must accept the frame's own head byte (0x40) -- parsing it as a head-0x04
        // request silently rejected every real restore frame.
        if (!JoinProtocol.TryParseRestore(frame.Raw.AsSpan(), out JoinProtocol.ConnectRequest request))
        {
            _log.Warn($"[AccountInfo] conn={connection.Id} malformed restore");
            return;
        }

        string account = JoinProtocol.NormalizeAccount(request.Account);
        string credential = string.Empty;
        RegisteredServer? server = _servers.FindBySlot(connection.Id);

        // JS26-07: the reservation handle is declared up front so the reject
        // helper can roll the claim back BEFORE the refusal goes on the wire —
        // the GameServer must never observe a state record for a first-connect
        // that was refused, and a concurrent claimant can take the key the
        // moment it is released.
        AccountSession? reservation = null;
        AccountSession? committedSession = null;
        MembStatRow? restoreStat = null;
        bool connectMemberAttempted = false;
        bool connectMemberRollbackAttempted = false;
        // JS29-AUD-01: set once TryReserveSlot claims the HWID slot; every
        // non-accepted unwind gives it back in the finally below.
        bool hwidSlotReserved = false;

        async ValueTask RollbackMemberConnectAsync()
        {
            if (!connectMemberAttempted || connectMemberRollbackAttempted || server is null || restoreStat is null)
            {
                return;
            }

            connectMemberRollbackAttempted = true;
            string ipAddress = restoreStat.IpAddress;
            long failuresBeforeRollback = DatabaseFailureCount();
            bool rollbackThrew = false;
            try
            {
                await _repository.DisconnectMemberAsync(
                    account,
                    server.Name,
                    ipAddress,
                    restoreStat.HardwareId,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                rollbackThrew = true;
                _log.Warn($"[AccountInfo] restore rollback WZ_DISCONNECT_MEMB threw (Account: {account}): {exception.Message}");
            }

            if (rollbackThrew || DatabaseFailureCount() != failuresBeforeRollback)
            {
                _deferredDisconnects[account] = new DeferredDisconnect(
                    account,
                    server.Name,
                    ipAddress,
                    restoreStat.HardwareId,
                    "failed first-connect rollback");
                _log.Account(
                    $"[AccountInfo] restore rollback deferred (Account: {account}) " +
                    "WZ_DISCONNECT_MEMB failed; cleanup loop will replay it");
            }
        }

        async ValueTask RejectAsync(string reason)
        {
            await RollbackMemberConnectAsync().ConfigureAwait(false);
            if (reservation is not null)
            {
                _accounts.RemoveIfGeneration(account, reservation.Generation);
                reservation = null;
            }

            _log.Warn($"[AccountInfo] restore rejected (Account: {account}) {reason}");
            await connection.SendAsync(
                JoinProtocol.BuildRestoreResponse(
                    request.SessionIndex,
                    account,
                    0,
                    JoinProtocol.RestoreFailed,
                    credential,
                    accountWindow: request.AccountWindow),
                CancellationToken.None).ConfigureAwait(false);
        }

        // Native step 1: WZ_StateLoad -- sub_140002750 hashes the account with
        // FNV-1a and looks it up in the per-process state map. On THIS head the
        // lookup is inverted: recovered.c:9145-9146 jumps to the FAILURE label
        // (local_12a = 0x19, status 25) as soon as the lookup SUCCEEDS. Head 0x40
        // is therefore the initial connect that CREATES the record (the writer
        // sub_1400029C0 runs at the very end, recovered.c:9334).
        if (_accounts.HasRecord(account))
        {
            await RejectAsync("state record already exists (WZ_StateLoad hit)").ConfigureAwait(false);
            return;
        }

        // The record's server code is the code of the server that registered this
        // connection (never request +4); the reservation below needs it up front.
        // D-C7-3 (核清 2026-10-30): native writes the SENDER SLOT's code
        // unconditionally (recovered.c:9298) — the +4 word is the UserIndex
        // (recovered.c:9296) — and an unregistered slot's code is the 0xFFFF
        // residual (recovered.c:17510-17511), which also keys the allow-list/HWID
        // gate exactly like the native's missing tree node (C:9186-9195). The old
        // request-field fallback let a crafted first-connect pin the record's
        // identity on an arbitrary server code.
        ushort serverCode = server?.ServerCode ?? UnregisteredSlotServerCode;

        // JS26-07 (缺口总账 2026-10-26 §二): "gate on absence" and "write the record"
        // used to be two non-atomic steps with several awaits between them — two
        // concurrent first-connects both passed the gate, both ran WZ_CONNECT_MEMB
        // and the second Login overwrote the first session's identity. The
        // reservation atomically claims the key BEFORE any repository call, so the
        // loser fails immediately with status 25 and the account-count gate (step 4)
        // already counts the in-flight record, exactly like the native map row
        // sub_1400029C0 writes.
        reservation = _accounts.TryReserve(
            account,
            serverCode,
            connection.Id,
            _options.MaxAccountCount,
            out bool stateCapacityReached);
        if (reservation is null)
        {
            await RejectAsync(stateCapacityReached
                ? $"account state count reached the process limit {_options.MaxAccountCount}"
                : "a concurrent first-connect already claimed the state record").ConfigureAwait(false);
            return;
        }

        bool accepted = false;
        try
        {
            // Native step 2: SELECT IP,HWID FROM MEMB_STAT.
            restoreStat = await _repository.GetMembStatAsync(account, cancellationToken).ConfigureAwait(false);
            if (restoreStat is null)
            {
                await RejectAsync("MEMB_STAT row missing").ConfigureAwait(false);
                return;
            }

            // Native step 3: the duplicate-hardware gate. The slot's registered
            // server code selects the type from AllowConectionManagerList section 1
            // (0 = ServerLimit, 1 = FreeServer); type 1 bypasses the limit.
            // JS29-AUD-01: the gate and the tail ADD were several awaits apart, so
            // two concurrent restores for DIFFERENT accounts sharing one HWID both
            // passed the gate and both registered (limit 1, counter 2).
            // TryReserveSlot claims the slot atomically — limit read + pending bump
            // in one critical section, before any further repository call — and
            // every later gate observes the in-flight claim. The tail AddReserved
            // consumes it, and the finally below releases it on any non-accepted
            // unwind; FreeServer targets and exception-list HWIDs never reserve.
            if (!_connections.TryReserveSlot(restoreStat.HardwareId, serverCode, out string? hwidRefusal))
            {
                await RejectAsync(hwidRefusal!).ConfigureAwait(false);
                return;
            }

            hwidSlotReserved = true;

            // Native step 5: the MEMB_INFO row.
            AccountRow? row = await _repository.GetAccountRowAsync(account, cancellationToken).ConfigureAwait(false);
            if (row is null)
            {
                await RejectAsync("MEMB_INFO row missing").ConfigureAwait(false);
                return;
            }

            // Native byte_1402F7E63 selects the 14-byte column copied to response
            // +32: memb__pwd when 1, sno__numb otherwise (C:9209). 2026-11-04 live
            // sampling: that byte is fed by the ChangePersonalCode ini key, so an
            // ini without the rewrite alias now follows it (JoinServerOptions.Load).
            credential = _options.RestoreUsesMembPwd ? row.Password : row.SerialNumber;

            // Native step 6: bloc_code == 1 blocks the account outright. Only this
            // head enforces it -- the connect path has no such gate.
            if (row.BlocCode == 1)
            {
                await RejectAsync("account is blocked (bloc_code=1)").ConfigureAwait(false);
                return;
            }

            // Native step 7: EXEC WZ_GetAccountLevel. A missing row fails the request
            // (status 25), and on the accepted path both AccountLevel and
            // AccountExpireDate are copied into the restore reply at [52..53] / [54..73]
            // (C:9257-9273, response base local_158) — see BuildRestoreResponse.
            AccountLevelRow? level = await _repository.GetAccountLevelAsync(account, cancellationToken).ConfigureAwait(false);
            if (level is null)
            {
                await RejectAsync("WZ_GetAccountLevel returned no row").ConfigureAwait(false);
                return;
            }

            // Native step 8: WZ_CONNECT_MEMB runs BEFORE the response on this head
            // (the connect path sends first and writes afterwards).
            // JS26-12: an unresolvable owning server means there is no ServerName
            // to write — skip the call instead of writing "undefined" into MEMB_STAT.
            if (server is null)
            {
                _log.Account(
                    $"[AccountInfo] restore skipped WZ_CONNECT_MEMB (Account: {account}) " +
                    $"owning server unknown for connection {connection.Id}");
            }
            else
            {
                // Mark before awaiting: a transport error can occur after the SQL
                // procedure committed, so every later refusal/unwind must attempt
                // the compensating disconnect.
                connectMemberAttempted = true;
                await _repository.ConnectMemberAsync(
                    account,
                    server.Name,
                    restoreStat.IpAddress,
                    restoreStat.HardwareId,
                    cancellationToken).ConfigureAwait(false);
            }

            // Native step 9: SELECT AccountIndex FROM AccountCharacter, echoed at
            // [24..31] AND stored in the record at +0x40 (C:9295) — that record field is
            // what the C1 20 30 kick, the sweep C1 28 02 and the head-0x04 reply [80..87]
            // carry. Report §三.10 / D-05: a missing row stops the path here with
            // status 25 and no record. JS26-04 (缺口总账 2026-10-26 §二): a row whose
            // column is NULL is NOT a refusal — the native feeds the column through
            // atoi and atoi("")=0, so the record IS built with index 0. The three
            // states are separated by AccountIndexLookup instead of the old -1 overload.
            AccountIndexLookup lookup =
                await _repository.GetAccountIndexAsync(account, cancellationToken).ConfigureAwait(false);
            if (!lookup.BuildsRecord)
            {
                await RejectAsync(
                    lookup.State == AccountIndexState.NoRow
                        ? "AccountCharacter row missing (SELECT AccountIndex returned no row)"
                        : "SELECT AccountIndex failed (database fault)").ConfigureAwait(false);
                return;
            }

            int accountIndex = lookup.Index;

            committedSession = _accounts.FinalizeReservation(
                reservation!,
                restoreStat.IpAddress,
                restoreStat.HardwareId,
                AccountRegistry.ClearedStateStamp(),
                row.SerialNumber,
                request.SessionIndex,
                accountIndex,
                row.Password,
                row.MemberGuid);
            if (committedSession is null)
            {
                await RejectAsync("the first-connect reservation was released before finalization").ConfigureAwait(false);
                return;
            }

            await connection.SendAsync(
                JoinProtocol.BuildRestoreResponse(
                    request.SessionIndex,
                    account,
                    accountIndex,
                    JoinProtocol.RestoreAccepted,
                    credential,
                    blocCode: row.BlocCode,
                    memberGuid: unchecked((uint)row.MemberGuid),
                    accountLevel: level.AccountLevel,
                    accountExpireDate: level.AccountExpireDate,
                    accountWindow: request.AccountWindow),
                CancellationToken.None).ConfigureAwait(false);

            // Native tail: sub_1400029C0 writes the state entry, then sub_140005070
            // (AllowConectionManager ADD) registers the HWID->account pair.
            // JS29-AUD-01: AddReserved consumes this restore's pending slot in the
            // SAME critical section as the ADD, so a concurrent gate neither sees
            // the slot twice (pending + row) nor loses it during the hand-over.
            string? added = _connections.AddReserved(restoreStat.HardwareId, account, serverCode);
            if (added is not null)
            {
                _log.Info(added);
            }

            _log.Account(
                $"[AccountInfo][restore] Account connected (Account: {account}, " +
                $"IpAddress: {connection.RemoteAddress}, GameServerCode: {request.SessionIndex})");

            accepted = true;
        }
        finally
        {
            // JS26-07: every refusal or unexpected unwind rolls the reservation
            // back, so a failed first-connect cannot wedge the account out of the
            // state table forever. Only the accepted path keeps the key. Rejects
            // already released the claim inside RejectAsync (reservation == null).
            if (!accepted)
            {
                await RollbackMemberConnectAsync().ConfigureAwait(false);
                long generation = committedSession?.Generation ?? reservation?.Generation ?? 0;
                if (generation != 0)
                {
                    _accounts.RemoveIfGeneration(account, generation);
                }

                if (committedSession is not null)
                {
                    ReleaseHardwareEntry(committedSession);
                }
            }

            // JS29-AUD-01: an unaccepted restore gives its pending HWID slot back;
            // the accepted path already consumed it inside the tail AddReserved.
            if (hwidSlotReserved && !accepted)
            {
                _connections.ReleaseSlot(restoreStat!.HardwareId);
            }
        }
    }

    /// <summary>
    /// head 0x03 — the rate-limited cross-server account move (native
    /// <c>sub_14000C710</c>). Answers with <c>C1 48 03</c> (72 bytes, status at
    /// <b>[43]</b>) and only afterwards runs <c>WZ_CONNECT_MEMB</c>.
    /// <para>
    /// Status: 1 accepted, 55 (0x37) rate-limited, 0 rejected. Two 2026-10-24
    /// fixes: <c>WZ_CONNECT_MEMB</c>'s server name is the <b>owning</b> server
    /// (<c>C:8487-8488</c> takes <c>&amp;DAT_144308198 + param_2 * 0x88</c>, the
    /// slot's own name — §三.11), and the limiter is the native three-table
    /// counter window with the remaining seconds in <c>[68..72)</c> (§三.9).
    /// </para>
    /// </summary>
    private async ValueTask HandleConnectShortAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        if (!JoinProtocol.TryParseConnectShort(frame.Raw.AsSpan(), out JoinProtocol.ConnectShortRequest request))
        {
            _log.Warn($"[AccountInfo] conn={connection.Id} malformed connect-short");
            return;
        }

        string account = JoinProtocol.NormalizeAccount(request.Account);

        // The record's server code is always the code of the server that
        // registered this connection (recovered.c:9296-9298 writes the slot's
        // own code into the record); the request's +4 word is the client session
        // index and becomes the record's UserIndex. D-C7-3 (核清 2026-10-30): the
        // fallback is neutralized here by the OwnerConnectionId half of
        // TryValidateMove (AccountRegistry.cs:504) — an unregistered sender can
        // never own a live record — but it stays in the slot-code namespace for
        // uniformity (native compares against the sender slot's code, C:8390).
        RegisteredServer? server = _servers.FindBySlot(connection.Id);
        ushort serverCode = server?.ServerCode ?? UnregisteredSlotServerCode;

        uint tick = unchecked((uint)Environment.TickCount);
        byte[] tickBlock = JoinProtocol.BuildTickStateStamp(tick);

        Task ReplyAsync(byte status, uint retryAfterSeconds = 0) =>
            connection.SendAsync(
                JoinProtocol.BuildConnectShortResponse(
                    request.SessionIndex,
                    account,
                    request.Echo,
                    request.StateBlob.Span,
                    request.Stamp,
                    tickBlock,
                    status,
                    retryAfterSeconds,
                    request.AccountWindow),
                CancellationToken.None);

        // Native gates (recovered.c:8386-8392), all answered with status 0:
        // WZ_StateLoad must find the record, its UserIndex must equal request +4,
        // its server code must be this connection's registered code, and its move
        // flag must be clear.
        if (!_accounts.TryValidateMove(
                account,
                request.SessionIndex,
                serverCode,
                connection.Id,
                out string? gateRejection))
        {
            _log.Warn($"[AccountInfo] connect-short rejected (Account: {account}) {gateRejection}");
            await ReplyAsync(JoinProtocol.ConnectShortFailed).ConfigureAwait(false);
            return;
        }

        // Native: the target server slot must exist and be able to take one more
        // account. The test is STRICT — recovered.c:8403-8404 accepts only
        // `*(int*)(slot+0x70) < *(int*)(slot+0x74)`, i.e. Cur < Max.
        RegisteredServer? target = _servers.FindByCode(request.TargetServerCode);
        if (target is null)
        {
            _log.Warn($"[AccountInfo] connect-short rejected (Account: {account}) unknown server {request.TargetServerCode}");
            await ReplyAsync(JoinProtocol.ConnectShortFailed).ConfigureAwait(false);
            return;
        }

        if (target.UserCount >= target.MaxUsers)
        {
            _log.Warn(
                $"[AccountInfo] connect-short rejected (Account: {account}) server {target.ServerCode} full " +
                $"({target.UserCount}/{target.MaxUsers})");
            await ReplyAsync(JoinProtocol.ConnectShortFailed).ConfigureAwait(false);
            return;
        }

        if (!TryEnterSwitchWindow(account, request, connection, tick, out uint retryAfterSeconds))
        {
            _log.Warn(
                $"[AccountInfo] connect-short rate limited (Account: {account}) " +
                $"level={request.RateLimitIndex} retry in {retryAfterSeconds}s");
            await ReplyAsync(JoinProtocol.ConnectShortRateLimited, retryAfterSeconds).ConfigureAwait(false);
            return;
        }

        // Native transition tree (sub_14000C710), driven by the source and
        // target server types from AllowConectionManagerList section 1:
        //   source free (1) -> target limited (0): capacity-gated ADD
        //   source limited (0) -> target free (1): DEL
        //   every other pair: CHANGE
        // A failed capacity check is the only rejection here (status 0).
        AccountSession? movingRecord = _accounts.Find(account);
        TransitionResult transition = _connections.Transition(
            movingRecord?.HardwareId ?? string.Empty,
            account,
            request.SourceServerCode,
            target.ServerCode,
            out string decision);
        if (transition == TransitionResult.Rejected)
        {
            _log.Warn(decision);
            await ReplyAsync(JoinProtocol.ConnectShortFailed).ConfigureAwait(false);
            return;
        }

        _log.Info(decision);
        connection.LastConnectShortAcceptedUtc = DateTime.UtcNow;

        // Native sends the response BEFORE WZ_CONNECT_MEMB on this head.
        await ReplyAsync(JoinProtocol.ConnectShortAccepted).ConfigureAwait(false);

        AccountSession? shortSession = _accounts.Find(account);
        // Report §三.11 / §六.7: the second argument is the name of the server that
        // OWNS this connection (`&DAT_144308198 + param_2 * 0x88`, C:8487-8488), not
        // the target. Writing the target name corrupted MEMB_STAT on every move.
        // JS26-12: an unresolvable owning server skips the write entirely.
        if (server is null)
        {
            _log.Account(
                $"[AccountInfo] connect-short skipped WZ_CONNECT_MEMB (Account: {account}) " +
                $"owning server unknown for connection {connection.Id}");
        }
        else
        {
            await _repository.ConnectMemberAsync(
                account,
                server.Name,
                shortSession?.IpAddress ?? string.Empty,
                shortSession?.HardwareId ?? string.Empty,
                cancellationToken).ConfigureAwait(false);
        }

        // Native tail (recovered.c:8491-8527): the record takes the target server
        // code, raises the move flag with the current tick, stores the
        // last/next/map triple and replaces its 16-byte state stamp with the same
        // tick block the response carried at [52..67].
        byte[] raw = frame.Raw;
        ushort map = raw.Length >= 0x32 ? BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x30, 2)) : (ushort)0;
        byte mapTail6 = raw.Length > 0x32 ? raw[0x32] : (byte)0;
        byte mapTail7 = raw.Length > 0x33 ? raw[0x33] : (byte)0;
        byte moveTail36 = raw.Length > 0x36 ? raw[0x36] : (byte)0;
        byte moveTail37 = raw.Length > 0x37 ? raw[0x37] : (byte)0;
        byte moveTail38 = raw.Length > 0x38 ? raw[0x38] : (byte)0;
        if (_options.ConnectSwitchRates.AnyConfigured && request.RateLimitFlag == 1 && movingRecord is not null)
        {
            _log.Info(
                $"[AccountInfo] connect-short rate window (Account: {account}) level={request.RateLimitIndex} " +
                $"count={movingRecord.RateCount}");
        }

        if (_accounts.CommitMove(
                account,
                target.ServerCode,
                request.SourceServerCode,
                request.TargetServerCode,
                map,
                mapTail6,
                mapTail7,
                moveTail36,
                moveTail37,
                moveTail38,
                tickBlock,
                // The limiter already wrote these two fields; CommitMove must carry
                // them forward instead of resetting the counter on every accepted
                // move (that would make the native limiter unreachable).
                movingRecord?.RateWindowStart ?? tick,
                movingRecord?.RateCount ?? 0) is null)
        {
            _log.Warn($"[AccountInfo] connect-short state update failed (Account: {account}, TargetServerCode: {target.ServerCode})");
        }

        _log.Info(
            $"[AccountInfo] connect-short accepted (Account: {account}, " +
            $"TargetServerCode: {request.TargetServerCode}, IpAddress: {connection.RemoteAddress})");
    }

    /// <summary>
    /// Native limiter (<c>recovered.c:8405-8423</c>), reproduced statement for
    /// statement over the record's <c>+0xD8</c> window start and <c>+0xDC</c>
    /// counter:
    /// <code>
    /// if (req[0x34] != 1) return accepted;
    /// elapsed = tick - record.windowStart;
    /// row     = table[req[0x35]];
    /// if (row.MaxCount &lt;= count &amp;&amp; elapsed &lt; row.WindowSeconds*1000)
    ///     return limited((row.WindowSeconds*1000 - elapsed)/1000);
    /// compensated = (row.MaxCount &lt;= count) ? 0 : count; // native v14=0 past the window
    /// count' = (elapsed &lt; row.ResetMilliseconds) ? 0 : compensated + 1;
    /// record.windowStart = tick; record.count = count';
    /// </code>
    /// The legacy per-connection millisecond limit is kept for deployments that set
    /// <c>ConnectShortRateLimitMs</c> and configure no table row (report §三.9
    /// notes that this single-value form was never the native shape).
    /// </summary>
    private bool TryEnterSwitchWindow(
        string account,
        JoinProtocol.ConnectShortRequest request,
        ServerConnection connection,
        uint tick,
        out uint retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        if (request.RateLimitFlag != 1)
        {
            return true;
        }

        if (!_options.ConnectSwitchRates.AnyConfigured && _options.ConnectShortRateLimitMs > 0)
        {
            if (connection.LastConnectShortAcceptedUtc != default)
            {
                TimeSpan sinceLastAccept = DateTime.UtcNow - connection.LastConnectShortAcceptedUtc;
                var legacyLimit = TimeSpan.FromMilliseconds(_options.ConnectShortRateLimitMs);
                if (sinceLastAccept < legacyLimit)
                {
                    retryAfterSeconds = (uint)Math.Max(1, (int)Math.Ceiling((legacyLimit - sinceLastAccept).TotalSeconds));
                    return false;
                }
            }
        }

        ConnectSwitchRateLimit row = _options.ConnectSwitchRates[request.RateLimitIndex];
        AccountSession? record = _accounts.Find(account);
        if (record is null)
        {
            return true;
        }

        uint elapsed = tick - record.RateWindowStart;
        uint count = record.RateCount;

        if ((uint)row.MaxCount <= count && elapsed < (uint)row.WindowMilliseconds)
        {
            retryAfterSeconds = ((uint)row.WindowMilliseconds - elapsed) / 1000;
            return false;
        }

        uint compensated = (uint)row.MaxCount <= count ? 0u : count;
        uint nextCount = elapsed < (uint)row.ResetMilliseconds ? 0u : compensated + 1;
        _accounts.Mutate(account, session => session with { RateWindowStart = tick, RateCount = nextCount });
        return true;
    }

    /// <summary>
    /// Fan-out helper. <paramref name="requireRegisteredCode"/> applies the native
    /// <c>slot code != DAT_1402f7e60</c> filter, which at rest (the global is never
    /// written, report §九 甲档 4) only excludes slots whose code is 0.
    /// <para>
    /// A failed send is treated exactly like the native: the socket is closed and
    /// the connection's own teardown chain runs (§三.4 / B-17). Logging and moving
    /// on used to leave zombie slots with their HWID quota and account record
    /// pinned forever.
    /// </para>
    /// </summary>
    private async ValueTask SendToAllAsync(byte[] packet, int exceptSlot = -1, bool requireRegisteredCode = false)
    {
        foreach (ServerConnection connection in _connectionsById.Values.ToArray())
        {
            if (connection.Id == exceptSlot)
            {
                continue;
            }

            if (requireRegisteredCode && (_servers.FindBySlot(connection.Id)?.ServerCode ?? 0) == 0)
            {
                continue;
            }

            try
            {
                await connection.SendAsync(packet, CancellationToken.None).ConfigureAwait(false);
                _log.Packet($"conn={connection.Id} direction=send size={packet.Length} hex={Convert.ToHexString(packet)}");
            }
            catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
            {
                RecordSendFailure(connection, exception);
            }
        }
    }

    private void RecordSendFailure(ServerConnection connection, Exception exception)
    {
        Interlocked.Increment(ref _suppressedSendFailures);
        _log.Warn($"[Send] conn={connection.Id} {exception.Message}; closing the link (native closes on any non-997 send failure)");
        connection.Fault($"send failed: {exception.Message}");
    }

    private async Task CleanupLoopAsync(CancellationToken cancellationToken)
    {
        // Native cleanup runs from WM_TIMER(100), which S13 defines as
        // TIMER_1000 = 100 at 1000 ms (JoinServer.h:5, JoinServer.cpp:105/199);
        // the S21 WndProc's WM_TIMER(100) arm calls sub_140002540 every tick.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                // JS26-02 (缺口总账 2026-10-26 §二): the tick counter is the loop's
                // liveness evidence — it keeps advancing even across poisoned ticks.
                Interlocked.Increment(ref _cleanupLoopTicks);
                try
                {
                    // Native FUN_140002540: the ONLY time-based removal is "move flag
                    // set AND the flag is older than 30 s". An idle player is never
                    // swept.
                    //
                    // Report §四 D-3: the sweep is TWO PHASES now. Phase 1 only enumerates;
                    // the database side effect runs while the record is still in the table,
                    // and the record is unlinked only after that succeeded. Removing first
                    // (the pre-fix shape) meant one dead SQL call destroyed the record AND
                    // its HWID quota with nothing left to retry.
                    IReadOnlyList<AccountSession> candidates = _accounts.EnumerateMovedRecords(_accounts.MovedCleanupWindow);
                    int swept = 0;
                    int deferred = 0;
                    foreach (AccountSession session in candidates)
                    {
                        bool sweptSession;
                        try
                        {
                            sweptSession = await TrySweepSessionAsync(session, cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            // JS26-02: one bad item must not take the batch (or the
                            // loop) down. The record stays and the next tick retries.
                            Volatile.Write(
                                ref _cleanupLoopLastError,
                                $"{DateTime.UtcNow:HH:mm:ss.fff} sweep {exception.GetType().Name}: {exception.Message}");
                            _log.Warn(
                                $"[AccountInfo] sweep tick item failed (Account: {session.Account}, loop alive): " +
                                exception.Message);
                            deferred++;
                            continue;
                        }

                        if (sweptSession)
                        {
                            swept++;
                        }
                        else
                        {
                            deferred++;
                        }
                    }

                    if (swept > 0 || deferred > 0)
                    {
                        _log.Info(
                            $"[AccountInfo] move-flag sweep swept={swept} deferred={deferred} " +
                            "(deferred records stay in the table and are retried on the next 1 s tick)");
                    }

                    // Report §12.3 P1: replay disconnects whose SQL failed while their
                    // state record was already unlinked (slot teardown / explicit 0x02).
                    await RetryDeferredDisconnectsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // JS26-02: the loop body used to catch only
                    // OperationCanceledException, so any non-repository throw
                    // (WriteStatus disk failure, dictionary mutation, disposal races)
                    // silently KILLED the loop: no more sweeps, no deferred replays,
                    // status.json frozen until process exit. The tick now absorbs the
                    // failure, records it for status.json and keeps the process live.
                    string note = $"{DateTime.UtcNow:HH:mm:ss.fff} {exception.GetType().Name}: {exception.Message}";
                    Volatile.Write(ref _cleanupLoopLastError, note);
                    _log.Warn($"[AccountInfo] cleanup loop tick failed (loop stays alive): {note}");
                }

                try
                {
                    WriteStatus("running");
                }
                catch (Exception exception)
                {
                    // JS26-02: a status-file failure is NOT allowed to leave the
                    // tick body either.
                    string note = $"{DateTime.UtcNow:HH:mm:ss.fff} status {exception.GetType().Name}: {exception.Message}";
                    Volatile.Write(ref _cleanupLoopLastError, note);
                    _log.Warn($"[AccountInfo] status write failed (loop stays alive): {note}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// One sweep item, in the native order (<c>FUN_140002540 @ C:620-700</c>):
    /// log <c>[AccountInfo] Account disconnected by clear</c> → <c>WZ_DISCONNECT_MEMB</c>
    /// → unlink the record → hardware-table delete → <c>C1 28 02</c> push to the owner.
    /// <para>
    /// Returns <c>false</c> — leaving the record, its HWID entry and its owner
    /// notification untouched — when the database call failed or when the record was
    /// replaced by a newer generation while the call was in flight. Either way the
    /// hardware counter is decremented exactly once, at most.
    /// </para>
    /// </summary>
    private async Task<bool> TrySweepSessionAsync(AccountSession session, CancellationToken cancellationToken)
    {
        _log.Account(
            $"[AccountInfo] Account disconnected by clear (Account: {session.Account}, " +
            $"IpAddress: {session.IpAddress}, GameServerCode: {session.ServerCode})");

        // JS26-12 (缺口总账 2026-10-26 §三): the owning server could not be
        // resolved, so there is no ServerName to hand WZ_DISCONNECT_MEMB — the
        // native reads the name from its slot table and does not write a fallback
        // (it does not push the frame either). Skip the write, still unlink the
        // expired record and release its hardware entry.
        string? serverName = _servers.FindByCode(session.ServerCode)?.Name;
        if (serverName is null)
        {
            _log.Account(
                $"[AccountInfo] sweep skipped WZ_DISCONNECT_MEMB (Account: {session.Account}) owning server " +
                $"{session.ServerCode} is not connected: no name to write (native does not push either)");
            AccountSession? orphan = _accounts.RemoveIfGeneration(session.Account, session.Generation);
            if (orphan is null)
            {
                _log.Info(
                    $"[AccountInfo] sweep skipped (Account: {session.Account}) " +
                    $"generation {session.Generation} was replaced while the disconnect was in flight");
                return false;
            }

            _log.Account(
                $"[AccountInfo] session cleanup reason=moved-session expired account={orphan.Account} " +
                $"server={orphan.ServerCode} hwid={orphan.HardwareId} (database write skipped: owning server gone)");
            ReleaseHardwareEntry(orphan);
            return true;
        }

        long failuresBefore = DatabaseFailureCount();
        await _repository.DisconnectMemberAsync(
            session.Account,
            serverName,
            session.IpAddress,
            session.HardwareId,
            cancellationToken).ConfigureAwait(false);
        if (DatabaseFailureCount() != failuresBefore)
        {
            _log.Warn(
                $"[AccountInfo] sweep deferred (Account: {session.Account}) WZ_DISCONNECT_MEMB failed; " +
                "the record, its hardware entry and its owner notification are kept for the next tick");
            return false;
        }

        AccountSession? removed = _accounts.RemoveIfGeneration(session.Account, session.Generation);
        if (removed is null)
        {
            _log.Info(
                $"[AccountInfo] sweep skipped (Account: {session.Account}) " +
                $"generation {session.Generation} was replaced while the disconnect was in flight");
            return false;
        }

        _log.Account(
            $"[AccountInfo] session cleanup reason=moved-session expired account={removed.Account} " +
            $"server={removed.ServerCode} hwid={removed.HardwareId}");

        ReleaseHardwareEntry(removed);
        await PushOwnerDisconnectAsync(removed, "moved-session expired", cancellationToken).ConfigureAwait(false);
        return true;
    }

    private long DatabaseFailureCount() =>
        _repository is IDatabaseFailureProbe probe ? probe.FailureCount : 0;

    /// <summary>
    /// Native <c>FUN_140005B70</c> through the sweep's <c>DEL</c> call: drop the
    /// HWID → account row for a record that is being torn down.
    /// </summary>
    private void ReleaseHardwareEntry(AccountSession session)
    {
        string? released = _connections.Delete(session.HardwareId, session.Account, session.ServerCode);
        if (released is not null)
        {
            _log.Info(released);
        }
    }

    /// <summary>
    /// Native <c>FUN_14000dc30</c>: push <c>C1 28 02</c> with status 0 to the
    /// server that owns the record. The native invokes it from the sweep and from
    /// the slot teardown; in this rewrite only the sweep calls it — during a slot
    /// teardown the owning connection is the one being torn down, so the push
    /// would go to a dying socket and is skipped.
    /// </summary>
    private async Task PushOwnerDisconnectAsync(AccountSession session, string reason, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        ServerConnection? owner = FindOwnerConnectionByCode(session.ServerCode);
        if (owner is null)
        {
            return;
        }

        try
        {
            await owner.SendAsync(
                // Sweep push: FUN_14000dc30 takes its [24..31] from record +0x40
                // (param_4), the AccountIndex — there is no request to echo here.
                JoinProtocol.BuildDisconnectResponse(session.UserIndex, session.Account, 0, (ulong)session.AccountIndex),
                CancellationToken.None).ConfigureAwait(false);
            _log.Info(
                $"[AccountInfo] notified owner server {session.ServerCode} about " +
                $"{session.Account} disconnect (reason={reason})");
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            RecordSendFailure(owner, exception);
        }
    }

    private async Task CleanupSessionsAsync(
        IReadOnlyList<AccountSession> sessions,
        string reason,
        CancellationToken cancellationToken,
        string? serverNameOverride = null)
    {
        foreach (AccountSession session in sessions)
        {
            await CleanupSessionAsync(session, reason, cancellationToken, serverNameOverride)
                .ConfigureAwait(false);
        }
    }

    private async Task CleanupSessionAsync(
        AccountSession session,
        string reason,
        CancellationToken cancellationToken,
        string? serverNameOverride = null)
    {
        AccountSession? replacement = _accounts.FindIncludingReservation(session.Account);
        if (replacement is not null && replacement.Generation != session.Generation)
        {
            // The record was re-created (new 0x40/0x01) while this teardown was in
            // flight. Running the HWID release / WZ_DISCONNECT_MEMB for the OLD
            // session would decrement the NEW session's quota and mark it offline.
            _log.Info(
                $"[AccountInfo] stale session cleanup reason={reason} account={session.Account} " +
                $"old-generation={session.Generation} new-generation={replacement.Generation}; " +
                "retaining replacement state");
            return;
        }

        string? released = _connections.Delete(
            session.HardwareId,
            session.Account,
            session.ServerCode);
        if (released is not null)
        {
            _log.Info(released);
        }

        // JS26-12: without a resolvable server name there is nothing to write —
        // skip the WZ_DISCONNECT_MEMB call and the deferral (the replay would only
        // carry the same unresolvable name) instead of writing "undefined" into
        // MEMB_STAT.
        string? serverName = serverNameOverride ?? _servers.FindByCode(session.ServerCode)?.Name;
        if (serverName is null)
        {
            _log.Account(
                $"[AccountInfo] cleanup skipped WZ_DISCONNECT_MEMB reason={reason} account={session.Account} " +
                $"server={session.ServerCode}: owning server not connected (no name to write)");
            _log.Info(
                $"[AccountInfo] session cleanup reason={reason} account={session.Account} " +
                $"server={session.ServerCode} hwid={session.HardwareId}");
            return;
        }

        long failuresBefore = DatabaseFailureCount();
        try
        {
            await _repository.DisconnectMemberAsync(
                session.Account,
                serverName,
                session.IpAddress,
                session.HardwareId,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _log.Warn(
                $"[AccountInfo] cleanup repository failed reason={reason} account={session.Account} " +
                $"server={session.ServerCode} hwid={session.HardwareId}: {exception.Message}");
        }

        // Report §12.3 P1: the state record is already unlinked (native DelServer
        // order, and the 0x40 gate requires its absence), so unlike the sweep the
        // registry cannot hold the retry. A failed WZ_DISCONNECT_MEMB here would
        // leave the account "online" in MEMB_STAT forever — queue the disconnect
        // instead and let the 1 s cleanup loop replay it.
        if (DatabaseFailureCount() != failuresBefore)
        {
            _deferredDisconnects[session.Account] = new DeferredDisconnect(
                session.Account,
                serverName,
                session.IpAddress,
                session.HardwareId,
                reason);
            _log.Account(
                $"[AccountInfo] disconnect deferred (Account: {session.Account}) " +
                $"WZ_DISCONNECT_MEMB failed during '{reason}'; " +
                "the disconnect is replayed by the cleanup loop");
        }

        _log.Account(
            $"[AccountInfo] session cleanup reason={reason} account={session.Account} " +
            $"server={session.ServerCode} hwid={session.HardwareId}");
    }

    /// <summary>
    /// Replays deferred <c>WZ_DISCONNECT_MEMB</c> calls (report §12.3 P1). An
    /// entry is dropped — not retried — when the account has a state record
    /// again: heads 0x40 and 0x01 create records (D-42, 2026-11-06), and their
    /// success paths already ran <c>WZ_CONNECT_MEMB</c>, so replaying the stale
    /// disconnect would mark the fresh session offline. Retry logging is
    /// throttled to the first attempt and then once a minute (every 60th 1 s
    /// tick) so a long outage does not spam LOG_ACCOUNT.
    /// </summary>
    private async Task RetryDeferredDisconnectsAsync(CancellationToken cancellationToken)
    {
        foreach (KeyValuePair<string, DeferredDisconnect> pair in _deferredDisconnects)
        {
            DeferredDisconnect deferred = pair.Value;
            AccountSession? current = _accounts.FindIncludingReservation(deferred.Account);
            if (current?.IsReservation == true)
            {
                // A 0x40 reservation has not yet committed WZ_CONNECT_MEMB. Keep
                // the older disconnect queued until that attempt either commits
                // (at which point it is stale) or rolls back (when it is still
                // needed to clear MEMB_STAT).
                continue;
            }

            if (current is not null)
            {
                if (_deferredDisconnects.TryRemove(pair.Key, out _))
                {
                    _log.Account(
                        $"[AccountInfo] deferred disconnect dropped (Account: {deferred.Account}) " +
                        "the account has a state record again");
                }

                continue;
            }

            long failuresBefore;
            try
            {
                failuresBefore = DatabaseFailureCount();
                await _repository.DisconnectMemberAsync(
                    deferred.Account,
                    deferred.ServerName,
                    deferred.IpAddress,
                    deferred.HardwareId,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // JS26-02: a single poisoned replay must not abort the whole loop
                // tick; the entry stays and the next tick retries it.
                Volatile.Write(
                    ref _cleanupLoopLastError,
                    $"{DateTime.UtcNow:HH:mm:ss.fff} deferred {exception.GetType().Name}: {exception.Message}");
                _log.Warn(
                    $"[AccountInfo] deferred disconnect retry crashed (Account: {deferred.Account}, loop alive): " +
                    exception.Message);
                continue;
            }

            if (DatabaseFailureCount() != failuresBefore)
            {
                deferred.Attempts++;
                if (deferred.Attempts == 1 || deferred.Attempts % 60 == 0)
                {
                    _log.Account(
                        $"[AccountInfo] deferred disconnect retry failed (Account: {deferred.Account}) " +
                        $"attempts={deferred.Attempts}; kept for the next tick");
                }

                continue;
            }

            // Remove only the exact entry this retry served: a concurrent teardown
            // for the same account may have replaced the value while the SQL call
            // was in flight, and that newer entry still deserves its own retry.
            if (((ICollection<KeyValuePair<string, DeferredDisconnect>>)_deferredDisconnects)
                .Remove(new KeyValuePair<string, DeferredDisconnect>(pair.Key, deferred)))
            {
                _log.Account(
                    $"[AccountInfo] deferred disconnect replayed (Account: {deferred.Account}) " +
                    $"reason={deferred.Reason} attempts={deferred.Attempts + 1}");
            }
        }
    }

    private sealed class DeferredDisconnect
    {
        public DeferredDisconnect(string account, string serverName, string ipAddress, string hardwareId, string reason)
        {
            Account = account;
            ServerName = serverName;
            IpAddress = ipAddress;
            HardwareId = hardwareId;
            Reason = reason;
        }

        public string Account { get; }

        public string ServerName { get; }

        public string IpAddress { get; }

        public string HardwareId { get; }

        public string Reason { get; }

        public int Attempts { get; set; }
    }

    /// <summary>
    /// UDP heartbeat to the ConnectServer (native WM_TIMER branch of
    /// <c>sub_140009880</c>: an 8-byte <c>C1 08 02 &lt;QueueSize u32&gt;</c>).
    /// <para>
    /// <b>Target endpoint</b> (JS27-07 #6): <c>ConnectServerAddress</c> :
    /// <c>ConnectServerPortUDP</c> — the <b>UDP</b> key, not the TCP one. A-9
    /// measured the original sending to <c>127.0.0.1:55557</c>, which is exactly
    /// this pair in the shipped ini.
    /// </para>
    /// <para>
    /// <b>Period</b> (JS27-02): 1.000 s, measured on the original (A-9, seven
    /// frames). The timer comes from the injectable <see cref="TimeProvider"/> so
    /// the bench can assert "adjacent ticks ≈ one period" without a wall-clock wait.
    /// </para>
    /// <para>
    /// <b>JS27-04</b>: the old loop only caught <see cref="OperationCanceledException"/>,
    /// so one bad address (FormatException) or port (ArgumentOutOfRangeException)
    /// killed it silently and forever. The target is now resolved once at startup,
    /// every tick is wrapped, and <see cref="UdpLoopTicks"/> /
    /// <see cref="UdpLoopLastError"/> are published in status.json.
    /// </para>
    /// </summary>
    private async Task UdpStatusLoopAsync(CancellationToken cancellationToken)
    {
        TimeSpan period = TimeSpan.FromSeconds(_options.StatusBroadcastSeconds);
        // Deliberately not disposed: a timer callback can race a shutdown, and
        // Release() on a disposed SemaphoreSlim would throw on a pool thread. The
        // semaphore owns no OS handle unless its WaitHandle is requested.
        var tickSignal = new SemaphoreSlim(0);
        using ITimer timer = _time.CreateTimer(
            static state => ((SemaphoreSlim)state!).Release(),
            tickSignal,
            period,
            period);
        try
        {
            while (true)
            {
                await tickSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
                // JS27-04 liveness proof: advances even across poisoned ticks.
                Interlocked.Increment(ref _udpLoopTicks);
                try
                {
                    await SendUdpStatusAsync(JoinProtocol.BuildUdpStatusPacket((uint)QueueSize))
                        .ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    RecordUdpLoopError($"{exception.GetType().Name}: {exception.Message}");
                    _log.Warn($"[SocketManagerUdp] tick failed (loop alive): {exception.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// JS27-04: resolve <c>ConnectServerAddress:ConnectServerPortUDP</c> once at
    /// startup. Returns null (and records the reason for status.json) when the
    /// pair is unusable; the loop keeps ticking instead of dying. Host names are
    /// resolved as well — rejecting "localhost" was our own usability defect, not
    /// a native constraint (the native only needs a numeric sockaddr_in).
    /// </summary>
    private IPEndPoint? ResolveUdpTarget()
    {
        int port = _options.ConnectServerPortUdp;
        if (port is < 1 or > 65535)
        {
            RecordUdpLoopError($"ConnectServerPortUDP={port} is outside 1..65535");
            _log.Warn($"[SocketManagerUdp] ConnectServerPortUDP={port} is outside 1..65535: heartbeat disabled");
            return null;
        }

        string host = _options.ConnectServerAddress.Trim();
        if (host.Length == 0)
        {
            RecordUdpLoopError("ConnectServerAddress is empty");
            _log.Warn("[SocketManagerUdp] ConnectServerAddress is empty: heartbeat disabled");
            return null;
        }

        IPAddress? address;
        if (!IPAddress.TryParse(host, out address))
        {
            try
            {
                IPAddress[] resolved = Dns.GetHostAddresses(host);
                address = resolved.FirstOrDefault(candidate => candidate.AddressFamily == AddressFamily.InterNetwork)
                          ?? resolved.FirstOrDefault();
            }
            catch (Exception exception) when (exception is SocketException or ArgumentException)
            {
                RecordUdpLoopError($"ConnectServerAddress \"{host}\" cannot be resolved: {exception.Message}");
                _log.Warn(
                    $"[SocketManagerUdp] ConnectServerAddress \"{host}\" cannot be resolved: " +
                    $"{exception.Message}: heartbeat disabled");
                return null;
            }
        }

        if (address is null)
        {
            RecordUdpLoopError($"ConnectServerAddress \"{host}\" resolved to no address");
            _log.Warn($"[SocketManagerUdp] ConnectServerAddress \"{host}\" resolved to no address: heartbeat disabled");
            return null;
        }

        // The native fills a sockaddr_in, and the rewrite's UdpClient is IPv4.
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            RecordUdpLoopError($"ConnectServerAddress \"{host}\" resolved to {address} (IPv6 is not supported)");
            _log.Warn(
                $"[SocketManagerUdp] ConnectServerAddress \"{host}\" resolved to {address} " +
                "(IPv6 is not supported): heartbeat disabled");
            return null;
        }

        var target = new IPEndPoint(address, port);
        _log.Info($"[SocketManagerUdp] heartbeat target = {target} period={_options.StatusBroadcastSeconds}s");
        return target;
    }

    private void RecordUdpLoopError(string message) =>
        Volatile.Write(ref _udpLoopLastError, $"{_time.GetUtcNow():HH:mm:ss.fff} {message}");

    private async Task SendUdpStatusAsync(byte[] packet)
    {
        IPEndPoint? target = _udpTarget;
        if (_udpClient is null || target is null)
        {
            return;
        }

        try
        {
            await _udpClient.SendAsync(packet, target).ConfigureAwait(false);
            Interlocked.Exchange(ref _udpLastSendUtcTicks, _time.GetUtcNow().UtcTicks);
            CaptureUdpOutbound(target.ToString(), packet);
            _log.Packet($"udp->{target} hex={Convert.ToHexString(packet)}");
        }
        catch (Exception exception)
        {
            // Deliberately broad (JS27-04): a UDP failure must never kill the
            // heartbeat loop OR the GameServer connection that calls us from the
            // 0x20 path. The reason is recorded for status.json and the log.
            RecordUdpLoopError($"sendto: {exception.Message}");
            CaptureUdpError(target.ToString(), exception);
            _log.Warn($"[SocketManagerUdp] sendto() failed: {exception.Message}");
        }
    }

    private void CaptureUdpOutbound(string endpoint, ReadOnlySpan<byte> packet)
    {
        try
        {
            _capture?.RecordUdp(endpoint, "outbound", packet);
        }
        catch (Exception exception)
        {
            _log.Warn($"[Capture] udp outbound failed: {exception.Message}");
        }
    }

    private void CaptureUdpError(string endpoint, Exception exception)
    {
        try
        {
            _capture?.RecordError(-1, endpoint, "outbound", exception.Message);
        }
        catch (Exception captureException)
        {
            _log.Warn($"[Capture] udp error failed: {captureException.Message}");
        }
    }

    private void WriteStatus(string state)
    {
        if (_statusPath is null)
        {
            return;
        }

        try
        {
            // F-6 (缺口总账 2026-10-26 §四): the headless stand-in for the native
            // GUI's STANDBY/ACTIVE MODE status panel rides in status.json.
            string databaseMode = _repository is IDatabaseFailureProbe probe
                ? probe.DatabaseHealthMode
                : "ACTIVE";
            var status = new
            {
                state,
                pid = Environment.ProcessId,
                port = BoundPort,
                // JS27-01: both native listeners are visible, not just the first.
                connectPort = BoundConnectServerPort,
                captureOnly = _options.CaptureOnly,
                dispatchHeads = _options.CaptureDispatchHeads.Order().Select(head => head.ToString("X2")).ToArray(),
                detailCapturedFrames = Interlocked.Read(ref _observedFrames),
                sendFailures = Interlocked.Read(ref _suppressedSendFailures),
                // JS27-03: the value the UDP heartbeat carries at [4..7].
                queueSize = QueueSize,
                serverCount = _servers.Count,
                accountCount = _accounts.Count,
                connectedAccountCount = _accounts.ConnectedCount,
                maxAccountCount = _options.MaxAccountCount,
                hwidMaxConnections = _connections.MaxHardwareConnections,
                hwidExceptionCount = _hardwareIdExceptions.Count,
                ipAllowListCount = _ipAllowList.Count,
                connections = _connectionsById.Count,
                maxConnections = _options.MaxConnections,
                databaseMode,
                // JS26-02 liveness evidence: the tick counter keeps advancing even
                // across poisoned ticks, and the last absorbed error is surfaced.
                cleanupLoopTicks = Interlocked.Read(ref _cleanupLoopTicks),
                cleanupLoopLastError = Volatile.Read(ref _cleanupLoopLastError),
                // JS27-04 liveness evidence for the UDP heartbeat loop (the
                // cleanup loop's analogue); a misconfigured target is visible here.
                udpLoopTicks = Interlocked.Read(ref _udpLoopTicks),
                udpLoopLastError = Volatile.Read(ref _udpLoopLastError),
                udpLastSendUtc = UdpLastSendUtc,
                udpTarget = _udpTarget?.ToString(),
                listReloads = Interlocked.Read(ref _listReloadCount),
                updatedUtc = _time.GetUtcNow().UtcDateTime,
            };
            string json = JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true });
            lock (_statusSync)
            {
                File.WriteAllText(_statusPath, json);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // JS26-02: a status write must never take the cleanup tick down; the
            // tick's own wrapper records any residual failure.
        }
    }

    /// <summary>
    /// F-3 (缺口总账 2026-10-26 §四): headless stand-in for the native GUI hot
    /// reload (<c>WM_COMMAND 0x8004</c> → the three CMemScript loaders; the
    /// <c>*.txt reloaded</c> strings live in the unpacked image). Reloads the
    /// three lists in place and returns one native-wording log line per list.
    /// </summary>
    public IReadOnlyList<string> ReloadLists()
    {
        var lines = new List<string>();
        lock (_listReloadSync)
        {
            string ipPath = Path.Combine(AppContext.BaseDirectory, _options.AllowableIpListPath);
            _ipAllowList.Reload(ipPath);
            lines.Add(
                $"[CMemScript] AllowableIpList.txt reloaded: entries={_ipAllowList.Count}" +
                (_ipAllowList.ListLoadError is null ? string.Empty : $" ({_ipAllowList.ListLoadError})"));

            string hwidPath = Path.Combine(AppContext.BaseDirectory, _options.HardwareIdExceptionListPath);
            _hardwareIdExceptions.Reload(hwidPath);
            lines.Add(
                $"[CMemScript] HardwareIdExceptionList.txt reloaded: entries={_hardwareIdExceptions.Count}" +
                (_hardwareIdExceptions.ListLoadError is null ? string.Empty : $" ({_hardwareIdExceptions.ListLoadError})"));

            string connectionPath = Path.Combine(AppContext.BaseDirectory, _options.AllowConnectionListPath);
            lines.AddRange(_connections.ReloadLimits(connectionPath));

            Interlocked.Increment(ref _listReloadCount);
            foreach (string line in lines)
            {
                _log.Info(line);
            }
        }

        return lines;
    }

    /// <summary>F-3: watch each configured directory, then reload after the final save event.</summary>
    private void StartListReloadWatcher()
    {
        if (!_options.ListHotReload) return;
        try
        {
            string[] paths =
            [
                Path.Combine(AppContext.BaseDirectory, _options.AllowableIpListPath),
                Path.Combine(AppContext.BaseDirectory, _options.AllowConnectionListPath),
                Path.Combine(AppContext.BaseDirectory, _options.HardwareIdExceptionListPath),
            ];
            _listWatcher = new ListReloadWatcher(paths, () => ReloadLists(),
                error => _log.Warn($"[CMemScript] hot reload error: {error.Message}"));
            _log.Info("[CMemScript] list hot reload armed: " + string.Join(", ", paths));
        }
        catch (Exception exception)
        {
            _log.Warn($"[CMemScript] list hot reload unavailable: {exception.Message}");
        }
    }

    public ValueTask DisposeAsync()
    {
        _listWatcher?.Dispose();
        _listWatcher = null;
        _capture?.Dispose();
        _listener?.Stop();
        _connectListener?.Stop();
        foreach (ServerConnection connection in _connectionsById.Values)
        {
            connection.Client.Dispose();
        }

        _udpClient?.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Raised when one connection's queued outbound bytes pass
/// <see cref="JoinServerOptions.MaxPendingOutboundBytes"/>. Modelled on the native
/// 128 KB send-queue bound, which closes the socket instead of growing without
/// limit (<c>FUN_140018b50 @ C:17832-17857</c>).
/// </summary>
internal sealed class OutboundQueueOverflowException : IOException
{
    public OutboundQueueOverflowException(string message) : base(message)
    {
    }
}

internal sealed class ServerConnection
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Action<ServerConnection, byte[], Exception?>? _captureOutbound;
    private readonly int _maxPendingBytes;
    private readonly int _sendTimeoutMilliseconds;
    private long _pendingBytes;
    private int _faulted;

    public ServerConnection(
        int id,
        TcpClient client,
        Action<ServerConnection, byte[], Exception?>? captureOutbound = null,
        int maxPendingBytes = 0x20000,
        int sendTimeoutMilliseconds = 15000)
    {
        Id = id;
        Client = client;
        _captureOutbound = captureOutbound;
        _maxPendingBytes = maxPendingBytes;
        _sendTimeoutMilliseconds = sendTimeoutMilliseconds;
        RemoteEndPoint = (IPEndPoint?)client.Client.RemoteEndPoint ?? new IPEndPoint(IPAddress.None, 0);
    }

    public int Id { get; }

    public TcpClient Client { get; }

    public IPEndPoint RemoteEndPoint { get; }

    public IPAddress RemoteAddress => RemoteEndPoint.Address;

    /// <summary>
    /// Report §7.2: the native JoinServer inbound whitelist is C1..C4 with no
    /// zero-padding tolerance (<c>FUN_140008ae0 @ C:6492-6496</c> rejects an
    /// illegal first byte outright), and 0x38 is not an accepted header. Both
    /// decoder tolerances are therefore off for this server only.
    /// </summary>
    public MuPacketStreamDecoder Decoder { get; } = new(0x2400, skipLeadingGarbage: false, allowDevsFrame: false);

    public DateTime AcceptedUtc { get; } = DateTime.UtcNow;

    public DateTime LastReceiveUtc { get; set; } = DateTime.UtcNow;

    public long FramesReceived { get; set; }

    public bool IsFaulted => Volatile.Read(ref _faulted) != 0;

    public string? FaultReason { get; private set; }

    /// <summary>Bytes currently queued for this peer (test/diagnostic probe).</summary>
    public long PendingBytes => Interlocked.Read(ref _pendingBytes);

    public DateTime LastCountBroadcast { get; set; }

    /// <summary>
    /// Timestamp of the last accepted head-0x03 request on this connection, used by
    /// the legacy single-value rate limiter. Default (unset) means "never accepted
    /// yet". The native limiter lives on the account record instead — see
    /// <see cref="JoinServerHost"/>.
    /// </summary>
    public DateTime LastConnectShortAcceptedUtc { get; set; }

    /// <summary>
    /// Marks the connection dead and closes its socket, which is what the native
    /// does on any non-WSAEWOULDBLOCK send failure: <c>closesocket</c> plus the
    /// full <c>DelServer</c> chain. Returns false when it was already faulted.
    /// </summary>
    public bool Fault(string reason)
    {
        if (Interlocked.Exchange(ref _faulted, 1) != 0)
        {
            return false;
        }

        FaultReason = reason;
        try
        {
            Client.Dispose();
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
        }

        return true;
    }

    public async Task SendAsync(byte[] packet, CancellationToken cancellationToken)
    {
        if (IsFaulted)
        {
            throw new InvalidOperationException($"connection faulted: {FaultReason}");
        }

        long pending = Interlocked.Add(ref _pendingBytes, packet.Length);
        if (_maxPendingBytes > 0 && pending > _maxPendingBytes)
        {
            Interlocked.Add(ref _pendingBytes, -packet.Length);
            Fault($"outbound queue {pending} > {_maxPendingBytes} bytes");
            throw new OutboundQueueOverflowException(
                $"conn={Id} outbound queue {pending} bytes exceeds {_maxPendingBytes}");
        }

        bool lockTaken = false;
        try
        {
            await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lockTaken = true;

            NetworkStream stream = Client.GetStream();
            if (_sendTimeoutMilliseconds > 0)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(_sendTimeoutMilliseconds);
                try
                {
                    await stream.WriteAsync(packet, timeout.Token).ConfigureAwait(false);
                    await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    Fault($"send timed out after {_sendTimeoutMilliseconds} ms");
                    throw new IOException($"conn={Id} send timed out after {_sendTimeoutMilliseconds} ms");
                }
            }
            else
            {
                await stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            _captureOutbound?.Invoke(this, packet, null);
        }
        catch (Exception exception)
        {
            _captureOutbound?.Invoke(this, packet, exception);
            throw;
        }
        finally
        {
            Interlocked.Add(ref _pendingBytes, -packet.Length);
            if (lockTaken)
            {
                _sendLock.Release();
            }
        }
    }
}
