using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MuServer.ConnectServer;

/// <summary>
/// Accept loop + server-list state for the ConnectServer rewrite. Listens on
/// the configured TCP port (client/launcher) and UDP port (GS/JS heartbeat
/// ingress - the native direction: servers report in, the CS never replies),
/// parses ServerList.dat once at startup, and answers the MU S20 ConnectServer
/// protocol with the native whitelist gate
/// (0x01 FF HWID / 0x05 version check / 0xF4 03+06 / 0xFE 00 keepalive;
/// everything else is rejected with a disconnect).
/// </summary>
internal sealed partial class ConnectServerHost : IDisposable
{
    private const int HeartbeatTimeoutMs = 10_000;

    /// <summary>Native connection-slot pool: <c>sub_140016E80(&amp;unk_14062BC00, 112, 10000, ...)</c>
    /// — 10,000 slots of 112 bytes.</summary>
    private const int DefaultConnectionSlotCount = 10_000;

    /// <summary>Slot-pool capacity. Fixed 10,000 in production; the optional
    /// constructor parameter exists only so the B-27 bench can force
    /// exhaustion without 10,000 real sockets (the native has no such
    /// knob).</summary>
    private readonly int _connectionSlotCount;

    /// <summary>Native timer 'f' (ConnectServerTimeoutProc): client slots whose
    /// accept tick is older than this are disconnected. 0x493E0 = 300 s.</summary>
    private const long IdleKickMilliseconds = 0x493E0;

    private readonly TcpListener _tcpListener;

    /// <summary>UDP heartbeat socket. Created on first successful bind inside
    /// <see cref="RunAsync"/> - a UDP port conflict must cost the heartbeat
    /// ingress only, never the client face (审计 32 号 HOST-01: the native
    /// accept thread and the UDP thread are independent).</summary>
    private UdpClient? _udpClient;
    private readonly object _udpLock = new();

    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<IPAddress, int> _ipCounts = [];
    private readonly object _ipCountsLock = new();
    private readonly List<ClientSession> _sessions = [];
    private readonly object _sessionsLock = new();
    /// <summary>Immutable snapshot; reload swaps the whole list so readers
    /// never observe a half-cleared table (the native clears then refills its
    /// std::map in place, which is why it needs a reload guard).</summary>
    private volatile IReadOnlyList<ServerListEntry> _servers = [];
    private DateTime _serverListStampUtc;
    private readonly ConcurrentDictionary<ushort, GsHeartbeat> _gsHeartbeats = new();
    private readonly object _heartbeatStateLock = new();
    private readonly ConcurrentQueue<string> _heartbeatLogs = new();
    private int _heartbeatLogWriter;
    private readonly AntiDdosGuard _antiDdos;
    private long _joinServerSeenTick;
    private uint _joinServerLoad;
    private bool _joinServerReportedOnline;
    private readonly ConcurrentDictionary<ushort, bool> _serverReportedOnline = new();
    private readonly ConcurrentQueue<int> _freeSlotIndexes = new();
    private int _slotIndexSeed;
    private readonly List<Task> _backgroundTasks = [];
    private readonly HashSet<Task> _sessionTasks = [];
    private int _disposeStarted;
    private Task? _acceptTask;
    private Task? _udpTask;
    private long _startedAtTicks;
    private bool _stopped;

    /// <summary>Per-IP reject-log aggregation (审计 32 号 LOG-01): a banned IP
    /// reconnecting in a loop used to write one Warn (console + disk) per
    /// attempt. The native writes nothing at all on the accept-side closes;
    /// the rewrite keeps one Warn per IP per window and folds the rest into a
    /// single Packet line.</summary>
    private readonly Dictionary<IPAddress, (long WindowStart, int Count)> _rejectBursts = [];
    private const long RejectLogWindowMs = 10_000;

    /// <summary>Test hook (ACC-01 bench): number of accept attempts that throw a
    /// synthetic <see cref="SocketException"/> before a real accept. Zero in
    /// production.</summary>
    internal int SimulatedAcceptFailures { get; set; }

    internal Action? SessionAdmissionHook { get; set; }

    /// <summary>
    /// Test hook (SHUT-01 bench): registers a session WITHOUT starting its
    /// RunAsync loop. A live session always loses the snapshot race - cancelling
    /// its pending ReadAsync runs the session's own dispose inline on the
    /// disposing thread, so the list is empty by the time Dispose reaches the
    /// loop. An idle session cannot self-remove, which is what makes the
    /// snapshot-vs-live-list behaviour observable deterministically.
    /// </summary>
    internal ClientSession RegisterTestSession(TcpClient client)
    {
        var session = new ClientSession(client, this, Log, CancellationToken.None, RentSlotIndex());
        lock (_sessionsLock)
        {
            _sessions.Add(session);
        }

        return session;
    }

    private sealed record GsHeartbeat(long Tick, byte Load, ushort[] Stats);

    public ConnectServerHost(ConnectServerOptions options, ServerLog log)
        : this(options, log, DefaultConnectionSlotCount)
    {
    }

    internal ConnectServerHost(ConnectServerOptions options, ServerLog log, int connectionSlotCount)
    {
        Options = options;
        Log = log;
        _connectionSlotCount = connectionSlotCount;
        _tcpListener = new TcpListener(IPAddress.Any, options.ConnectServerPortTcp);
        _antiDdos = AntiDdosGuard.Load(
            ResolvePath(options.BannedIpListPath),
            log,
            options.AntiDdosLog,
            options.AntiDdosAutoBan);
        LoadServerList();
    }

    public ConnectServerOptions Options { get; }

    public ServerLog Log { get; }

    /// <summary>Bench hook (BENCH-02): the guard that backs the accept gate, so
    /// the ladder can be exercised end to end through <see cref="AntiDdosGuard.Admit"/>
    /// (including its first-sight short-circuit) without real sockets.</summary>
    internal AntiDdosGuard AntiDdos => _antiDdos;

    /// <summary>Bench hook (N-01): whether the UDP heartbeat ingress is bound
    /// right now - the same value runtime/status.json reports as
    /// <c>udpListening</c>. Test rigs wait on this before injecting
    /// heartbeats so a lost bind race fails loudly instead of as a false
    /// heartbeat-assertion failure.</summary>
    internal bool UdpListening
    {
        get { lock (_udpLock) { return _udpClient is not null; } }
    }

    /// <summary>
    /// Servers the F4 06 list may contain. The runtime capture proves F4 06 is
    /// **gate-for-gate identical to F4 03** (`_功能面对照/impl/CS-运行期抓帧.md`
    /// §3.6, incl. a 0x10 / 0x400 / 0x401 / 0xFFFF load sweep):
    /// <list type="number">
    /// <item>JoinServer heartbeat within 10 s - otherwise the list is EMPTY even
    /// when every GameServer is heartbeating (native quirk: JS down ⇒ the client
    /// sees no servers at all);</item>
    /// <item>JoinServer load &lt;= 0x400 - 0x400 lists, 0x401 lists nothing;</item>
    /// <item>the CS→JoinServer TCP link is alive (<c>::s != -1</c>), maintained by JoinLinkLoopAsync;</item>
    /// <item>entry is SHOW **and** heartbeat-online.</item>
    /// </list>
    /// </summary>
    public IReadOnlyList<ServerListEntry> VisibleServers
    {
        get
        {
            if (!JoinServerAllowsClientRequests)
            {
                return [];
            }

            // D-20 probe (2026-10-30): a ServerList written in REVERSE order
            // (30, 29, 20) answers F4 06 as 20, 29, 30 - the native walks its
            // code-keyed std::map, so the list is ascending by server code,
            // never file order. Sort the filtered snapshot the same way.
            return _servers
                .Where(s => s.Visible && IsServerOnline((ushort)s.ServerCode))
                .OrderBy(static s => s.ServerCode)
                .ToList();
        }
    }

    internal bool JoinServerAllowsClientRequests =>
        !Options.RequireJoinServerForList || (IsJoinServerOnline() && JoinServerLoad <= 0x400);

    public void LoadServerList()
    {
        string path = ResolveServerListPath();
        if (!File.Exists(path))
        {
            // Native sub_140016000 keeps the previous table when the file
            // cannot be opened (the map is only cleared AFTER a successful
            // Load, 槽位取证 §2.5) - it never wipes the list on failure.
            Log.Warn($"[{Path.GetFileName(path)}] Could not open file - keeping previous table");
            _serverListStampUtc = DateTime.MinValue;
            return;
        }

        IReadOnlyList<ServerListEntry> parsed;
        try
        {
            parsed = ServerListParser.Parse(path);
        }
        catch (IOException exception)
        {
            // Transient read error (file mid-rewrite): keep the old table and
            // let the 2 s poll retry (the stamp is deliberately not updated).
            Log.Warn($"[{Path.GetFileName(path)}] Could not read file ({exception.Message}) - keeping previous table");
            return;
        }

        // Reload keeps the live heartbeat state: the native reload rebuilds its
        // record map from scratch (online flags reset, repopulated by the next
        // heartbeat, <=1 s), while the heartbeat dictionary here is keyed by
        // server code and independent of the file, so entries that survive the
        // reload stay online. Observable difference is bounded by one heartbeat
        // interval and only in the "just reloaded" window.
        _servers = parsed;
        _serverListStampUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

        // 审计 32 号 D-13/N-03: the native rebuilds its record map, so a code
        // that disappeared from the file also disappears from the online map -
        // it can never print a ghost "GameServer offline (<code>)" line later.
        // Prune both heartbeat maps against the new table.
        HashSet<ushort> liveCodes = parsed.Select(static entry => (ushort)entry.ServerCode).ToHashSet();
        lock (_heartbeatStateLock)
        {
            foreach (ushort code in _gsHeartbeats.Keys)
            {
                if (!liveCodes.Contains(code))
                {
                    _gsHeartbeats.TryRemove(code, out _);
                }
            }

            foreach (ushort code in _serverReportedOnline.Keys)
            {
                if (!liveCodes.Contains(code))
                {
                    _serverReportedOnline.TryRemove(code, out _);
                }
            }
        }

        // Native sub_140016000 logs exactly this one line (sub_1400118A0 format).
        Log.Info("[ServerList] ServerList loaded successfully");
        Log.Packet($"[ServerList] {parsed.Count} entries from {path} " +
                   $"({parsed.Count(static s => s.Visible)} SHOW).");
        foreach (ServerListEntry entry in parsed)
        {
            Log.Packet($"  code={entry.ServerCode} name=\"{entry.ServerName}\" " +
                       $"addr={entry.ServerAddress}:{entry.ServerPort} type={entry.ServerType}");
        }

        // F4 03 的 code > 255（现状文档缺口表）：原生请求形状 C1 06 F4 03 <id>
        // 只携带一个 id 字节，u16 列表 code 的高位字节永远够不着 - 列得见、选不中。
        // 原生继承限制，不改成 u16 请求；但必须在载入时让运维看见这笔账。
        List<int> beyondByte = parsed
            .Where(static server => server.ServerCode > 0xFF)
            .Select(static server => server.ServerCode)
            .ToList();
        if (beyondByte.Count > 0)
        {
            Log.Warn($"rewrite: {beyondByte.Count} ServerList entr{(beyondByte.Count == 1 ? "y" : "ies")} carry code > 255 " +
                     $"({string.Join(", ", beyondByte.Take(8))}{(beyondByte.Count > 8 ? ", ..." : "")}) - " +
                     "F4 03 requests address one id byte only (native request shape), so these servers are " +
                     "listable but never selectable; renumber to <= 255 to make them joinable.");
        }

        MarkStatusDirty();
    }

    private string ResolveServerListPath() => ResolvePath(Options.ServerListPath);

    private static string ResolvePath(string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);

    public ServerListEntry? GetServer(ushort serverId) =>
        _servers.FirstOrDefault(s => s.ServerCode == serverId);

    /// <summary>Native heartbeat direction: GS/JS report in over UDP, the CS
    /// never answers. A server counts as online for 10s after its last
    /// heartbeat (native timer '0x64' health check, 0x2710 ms).</summary>
    public bool IsServerOnline(ushort serverId) =>
        _gsHeartbeats.TryGetValue(serverId, out GsHeartbeat? heartbeat) &&
        Environment.TickCount64 - heartbeat.Tick <= HeartbeatTimeoutMs;

    public bool IsJoinServerOnline() =>
        JoinLinkConnected && Interlocked.CompareExchange(ref _joinServerSeenTick, 0, 0) != 0 &&
        Environment.TickCount64 - Interlocked.CompareExchange(ref _joinServerSeenTick, 0, 0) <= HeartbeatTimeoutMs;

    public uint JoinServerLoad => Interlocked.CompareExchange(ref _joinServerLoad, 0, 0);

    /// <summary>Heartbeat load byte for the list frame; falls back to the
    /// static ServerList.dat value while no heartbeat has been seen.</summary>
    public byte GetLoad(ServerListEntry entry) =>
        _gsHeartbeats.TryGetValue((ushort)entry.ServerCode, out GsHeartbeat? heartbeat) &&
        Environment.TickCount64 - heartbeat.Tick <= HeartbeatTimeoutMs
            ? heartbeat.Load
            : entry.LoadPercentage;

    public async Task RunAsync(CancellationToken externalToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalToken, _cts.Token);
        CancellationToken token = linked.Token;

        _startedAtTicks = Environment.TickCount64;
        _tcpListener.Start(Options.MaxIpConnection * 4);
        Log.Info($"[SocketManager] Server started at port [{Options.ConnectServerPortTcp}]");
        LogVersionGate();

        // UDP first bind is attempted synchronously (so a healthy deployment has
        // the ingress armed before the first client arrives) but a failure is
        // NOT fatal: the background task keeps retrying every 5 s (HOST-01).
        _udpTask = Supervise("udp-heartbeat", token, () => ReceiveUdpAsync(token));

        _backgroundTasks.Add(Supervise("idle-sweep", token, () => IdleSweepAsync(token)));
        _backgroundTasks.Add(Supervise("heartbeat-sweep", token, () => HeartbeatSweepAsync(token)));
        _backgroundTasks.Add(Supervise("serverlist-watch", token, () => WatchServerListAsync(token)));
        _backgroundTasks.Add(Supervise("status-writer", token, () => StatusWriterAsync(token)));
        _backgroundTasks.Add(Supervise("join-link", token, () => JoinLinkLoopAsync(token)));

        WriteRuntimeStatus();

        _acceptTask = AcceptLoopAsync(token);
        try
        {
            await _acceptTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            // ACC-01: the accept loop itself is the last line of defence - if it
            // ever escapes, the host reports it instead of letting Program.cs
            // turn the whole process into "Fatal: ... exit 1".
            Log.Warn("accept loop ended with an unexpected error: " + exception);
        }
        finally
        {
            linked.Cancel();
            Log.Info("rewrite: stopped");
        }
    }

    /// <summary>
    /// Background-loop supervisor (审计 32 号 RELOAD-01): the native runs each
    /// timer as an OS timer that can never "die". A fire-and-forget
    /// <c>Task</c> here used to fault silently on an unexpected exception, so a
    /// single unhandled error permanently disabled hot reload / the 300 s kick /
    /// the status writer with no trace. Every loop now writes its fault to the
    /// log and keeps running.
    /// </summary>
    internal async Task Supervise(string name, CancellationToken token, Func<Task> loop)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await loop().ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                Log.Warn($"background task '{name}' failed, restarting: {exception.Message}");
                try
                {
                    await Task.Delay(1000, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Functional-comparison 15a §G8: the S21 native pseudo-code has zero
    /// "Version"/"Serial" hits, so the carrier of the native version gate was
    /// never recovered. Until it is, an unconfigured <c>Version</c> key must be
    /// visibly "gate off" rather than silently passing or failing.
    /// </summary>
    private void LogVersionGate()
    {
        int[]? version = Options.ParseVersion();
        if (version is null)
        {
            Log.Info("version-gate: Version key not configured - 0x05 checks are logged only, " +
                     "never answered (gate OFF; native carrier not recovered, 15a §G8).");
            return;
        }

        Log.Info($"version-gate: 0x05 gate armed: {version[0]}.{version[1]}.{version[2]} " +
                 "(match -> C1 04 02 01; mismatch -> log only).");
        if (Options.VersionHasExtraSegments)
        {
            // 审计 32 号 C-13: the old parser rejected "1.04.05.0" outright and
            // silently disarmed the whole gate. The native side never parsed
            // this key (carrier not recovered), so the only defensible rule is
            // "use the recovered three-byte compare" + an explicit warning.
            Log.Warn($"version-gate: Version '{Options.Version}' has more than three segments - " +
                     "comparing the first three (" + $"{version[0]}.{version[1]}.{version[2]}); " +
                     "check the client's C1 06 05 triple.");
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                if (SimulatedAcceptFailures > 0)
                {
                    SimulatedAcceptFailures--;
                    throw new SocketException((int)SocketError.ConnectionAborted);
                }

                client = await _tcpListener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                // ACC-01: the native accept thread (0x140010DD0) never exits on a
                // failed WSAAccept - it closes whatever it got and loops. A single
                // SocketException used to escape this loop, reach Program.cs and
                // kill the process (exit 1), taking the UDP ingress and the server
                // list down with it.
                if (token.IsCancellationRequested)
                {
                    break;
                }

                Log.Warn($"accept: {exception.GetType().Name} ({Describe(exception)}) - retrying");
                try
                {
                    await Task.Delay(200, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            // ACC-02: the token can be cancelled between the accept completing
            // and Task.Run - and Task.Run(token) silently drops the delegate when
            // the token is already cancelled, leaving a session that is in
            // _sessions, holds a slot and an IP count, but never runs (no
            // greeting, no Dispose). Re-check before registering it.
            if (token.IsCancellationRequested)
            {
                client.Dispose();
                break;
            }

            try
            {
                Admit(client, token);
            }
            catch (Exception exception)
            {
                // Session construction can fail (socket already reset). The
                // native closes that one connection and keeps accepting.
                Log.Warn($"accept: dropping connection: {exception.GetType().Name} ({exception.Message})");
                client.Dispose();
            }
        }
    }

    private static string Describe(Exception exception) =>
        exception is SocketException socket ? socket.SocketErrorCode.ToString() : exception.Message;

    /// <summary>All the per-connection admission work that used to sit inline in
    /// the accept loop (kept in one method so a throw cannot escape the loop).</summary>
    private void Admit(TcpClient client, CancellationToken token)
    {
        IPAddress address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;

        // Native order inside fnCondition: the AntiDDos per-IP record is
        // created/laddered first (sub_1400013F0), then the "::Block"
        // concurrency count is compared with MaxIpConnection. The
        // concurrency gate is skipped when UseControlIP is off, exactly like
        // the native CF_ACCEPT short-circuit - but the ban table stays armed
        // either way (the native would disable bans together with the gate;
        // that shape is deliberately not copied).
        if (!_antiDdos.Admit(address, out string banReason))
        {
            LogRejected(address, $"antiddos: refusing {address}: {banReason}");
            client.Dispose();
            return;
        }

        if (Options.UseControlIp && !TryAdmitIp(address))
        {
            LogRejected(address, $"accept: refusing {address}: MaxIpConnection ({Options.MaxIpConnection}) reached");
            client.Dispose();
            return;
        }

        if (!TryReserveSlot())
        {
            // Native accept thread: when neither a reusable (disconnected
            // >10 s) slot nor a free slot exists after a full 10,000-slot
            // scan, it just closesocket()s the new connection - no kick,
            // no reply.
            // B-27 (16 号报告 §3.2): TryAdmitIp already incremented this
            // IP's count, but no session is created, so OnClientDisconnected
            // (the only other decrement path) never fires. Without the
            // rollback every slot-exhausted connect permanently poisons the
            // counter - the native decrements its "::Block" node on every
            // accept-thread close (sub_14000DF50 from sub_140010DD0).
            if (Options.UseControlIp)
            {
                ReleaseIpSlot(address);
            }

            LogRejected(address, $"accept: slot pool exhausted ({_connectionSlotCount}); dropping {address}");
            client.Dispose();
            return;
        }

        ClientSession? session = null;
        int index = RentSlotIndex();
        bool registered = false;
        try
        {
            SessionAdmissionHook?.Invoke();
            lock (_sessionsLock)
            {
                // Serialize registration with the shutdown snapshot. Cancellation
                // after accept must not add an orphan after Dispose drained it.
                if (Volatile.Read(ref _disposeStarted) != 0 || token.IsCancellationRequested)
                {
                    return;
                }

                session = new ClientSession(client, this, Log, token, index);
                _sessions.Add(session);
                registered = true;
                Task task = Task.Run(() => session.RunAsync(), CancellationToken.None);
                _sessionTasks.Add(task);
                _ = task.ContinueWith(completed =>
                {
                    // Observe faults even if the session's own error logging fails.
                    _ = completed.Exception;
                    lock (_sessionsLock) { _sessionTasks.Remove(completed); }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        finally
        {
            if (!registered)
            {
                _freeSlotIndexes.Enqueue(index);
                if (Options.UseControlIp) { ReleaseIpSlot(address); }
                client.Dispose();
            }
        }

        MarkStatusDirty();
    }

    /// <summary>
    /// LOG-01: one Warn per IP per 10 s window. Further rejects are counted in
    /// memory and summarized on the next window, avoiding per-reject disk IO.
    /// The native writes no line at all on these paths, so any reduction here
    /// moves us closer to it, never further.
    /// </summary>
    private void LogRejected(IPAddress address, string message)
    {
        long now = Environment.TickCount64;
        string? summary = null;
        bool warn = false;
        lock (_rejectBursts)
        {
            if (!_rejectBursts.TryGetValue(address, out (long WindowStart, int Count) burst))
            {
                _rejectBursts[address] = (now, 1);
                warn = true;
            }
            else if (now - burst.WindowStart > RejectLogWindowMs)
            {
                if (burst.Count > 1)
                {
                    summary = $"accept: {address}: {burst.Count - 1} further rejects suppressed in the " +
                              $"previous {RejectLogWindowMs / 1000}s window";
                }

                _rejectBursts[address] = (now, 1);
                warn = true;
            }
            else _rejectBursts[address] = (burst.WindowStart, burst.Count + 1);
            // Count repeats in memory. Emitting one Packet line per reject
            // merely moves the disk flood to another file (LOG-01).
        }
        if (summary is not null) Log.Packet(summary);
        if (warn) Log.Warn(message);
    }

    /// <summary>
    /// Reserves one of the native 10,000 connection slots. The native accept
    /// thread first looks for a disconnected slot idle for more than 10 s (and
    /// takes the oldest one), then for any free slot, and gives up only when a
    /// full 10,000-slot scan finds neither. Sessions are removed from
    /// <c>_sessions</c> the moment they disconnect, so "free slot" is simply
    /// <c>Count &lt; 10000</c> here.
    /// </summary>
    private bool TryReserveSlot()
    {
        lock (_sessionsLock)
        {
            return _sessions.Count < _connectionSlotCount;
        }
    }

    /// <summary>
    /// Native <c>::Block</c> concurrency node, incremented at accept. Both the
    /// increment and the rollback live in ONE critical section (审计 32 号
    /// CNT-01/CNT-02): with <c>ConcurrentDictionary.AddOrUpdate</c> a
    /// concurrent accept could observe the intermediate <c>0</c> and have its
    /// key removed by the rollback, and the old <c>current - 1</c> rollback
    /// could resurrect a stale value or eat a genuine decrement.
    /// </summary>
    internal bool TryAdmitIp(IPAddress address)
    {
        lock (_ipCountsLock)
        {
            _ipCounts.TryGetValue(address, out int current);
            if (current + 1 > Options.MaxIpConnection)
            {
                return false;
            }

            _ipCounts[address] = current + 1;
            return true;
        }
    }

    /// <summary>Decrements the per-IP concurrency count ("::Block" node,
    /// native <c>sub_14000DF50</c>): the entry is erased once the last live
    /// connection drains, same as the native frees the map node.</summary>
    internal void ReleaseIpSlot(IPAddress address)
    {
        lock (_ipCountsLock)
        {
            if (!_ipCounts.TryGetValue(address, out int current))
            {
                // Already released (double dispose): nothing to do. The native
                // never decrements below the map node it removes.
                return;
            }

            if (current <= 1)
            {
                _ipCounts.Remove(address);
            }
            else
            {
                _ipCounts[address] = current - 1;
            }
        }
    }

    /// <summary>Current per-IP concurrency value (0 when absent). Bench hook for
    /// CNT-01/CNT-02 and for the F4 03 audit tail.</summary>
    internal int GetIpCount(IPAddress address)
    {
        lock (_ipCountsLock)
        {
            return _ipCounts.TryGetValue(address, out int value) ? value : 0;
        }
    }

    /// <summary>Live session count (bench hook).</summary>
    internal int SessionCount
    {
        get
        {
            lock (_sessionsLock)
            {
                return _sessions.Count;
            }
        }
    }

    /// <summary>
    /// ServerList.dat hot reload. The native trigger is GUI menu command 32771
    /// (<c>sub_140016000</c>), which re-parses the file and rebuilds the server
    /// map. The rewrite is headless, so the equivalent trigger is "file
    /// timestamp changed", polled every 2 s - a FileSystemWatcher would add
    /// handle lifetime and duplicate-event edge cases for a file that changes
    /// once in a while.
    /// </summary>
    private async Task WatchServerListAsync(CancellationToken token)
    {
        string path = ResolveServerListPath();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            DateTime stamp;
            try
            {
                stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch (IOException)
            {
                continue;
            }

            if (stamp == _serverListStampUtc)
            {
                continue;
            }

            Log.Info($"rewrite: ServerList.dat changed on disk, reloading ({path})");
            LoadServerList();
        }
    }

    /// <summary>
    /// UDP heartbeat ingress, transcribed from the native <c>sub_140011670</c>
    /// (审计 32 号 D-12): a 4096-byte accumulation buffer, datagrams appended at
    /// the current fill level, a declared-length gate of <c>[3, 0x1000]</c>,
    /// "declared &gt; received ⇒ wait for the next datagram", a frame LOOP per
    /// datagram, and a leftover compaction at the end.
    ///
    /// <para>Before this rewrite the code treated every datagram as exactly one
    /// frame at offset 0: a 32-byte datagram carrying two heartbeats only armed
    /// the first, a heartbeat split over two datagrams never armed anything, and
    /// a frame declaring more bytes than it carried was dispatched anyway.</para>
    /// </summary>
    private async Task ReceiveUdpAsync(CancellationToken token)
    {
        var reader = new UdpFrameReader();
        while (!token.IsCancellationRequested)
        {
            UdpClient? client = await EnsureUdpClientAsync(token).ConfigureAwait(false);
            if (client is null)
            {
                continue;
            }

            UdpReceiveResult result;
            try
            {
                result = await client.ReceiveAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                continue;
            }
            catch (Exception exception)
            {
                // Native: "[SocketManagerUdp] recvfrom() failed with error: %d"
                // followed by a full buffer flush.
                Log.Packet($"[SocketManagerUdp] recvfrom() failed with error: {Describe(exception)}");
                reader.Reset();
                continue;
            }

            // P0063 rewrite-only source gate (ConnectServer_现状与功能对照 §三):
            // the native recvfrom never consumes the remote sockaddr, so any host
            // that can reach the port can forge GS/JS heartbeats. HeartbeatAllowList
            // (default empty = the native accept-all shape) drops unlisted sources
            // before they touch the accumulator.
            if (!Options.IsUdpSourceAllowed(result.RemoteEndPoint.Address))
            {
                Log.Packet($"[SocketManagerUdp] heartbeat source {result.RemoteEndPoint.Address} rejected by HeartbeatAllowList");
                continue;
            }

            reader.Append(result.Buffer, OnUdpHeaderError, OnUdpSizeError, DispatchUdpFrame,
                () => Log.Packet("[SocketManagerUdp] recvfrom() failed with error: 10040"));
        }
    }

    private void OnUdpHeaderError(byte header) =>
        Log.Packet($"[SocketManagerUdp] Protocol header error (Header: {header:x})");

    private void OnUdpSizeError(byte header, int size, byte head) =>
        Log.Packet($"[SocketManagerUdp] Protocol size error (Header: {header:x}, Size: {size}, Head: {head:x})");

    /// <summary>
    /// Native <c>sub_140016900</c>: head 0x01 = GameServer heartbeat (server code
    /// u16@4, load byte@6, 4x u16 stats@8..15), head 0x02 = JoinServer heartbeat
    /// (load dword@4). Ingress only - the native CS never replies on this port.
    /// Payload offsets are relative to the FRAME start and identical for C1/C2.
    /// </summary>
    private void DispatchUdpFrame(byte[] frame, int offset, int size, byte head)
    {
        switch (head)
        {
            case 0x01:
            {
                // The native handler reads +14 unconditionally; a frame shorter
                // than 16 B would read into the next frame (native over-read,
                // B-17/B-18 class). Reject instead of over-reading.
                if (size < 16)
                {
                    Log.Packet($"[SocketManagerUdp] GameServer heartbeat frame too short (size: {size}) - ignored");
                    return;
                }

                ushort serverCode = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(offset + 4));
                byte load = frame[offset + 6];
                ushort[] stats = Enumerable.Range(0, 4)
                    .Select(i => BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(offset + 8 + (2 * i))))
                    .ToArray();
                lock (_heartbeatStateLock)
                {
                    _gsHeartbeats[serverCode] = new GsHeartbeat(Environment.TickCount64, load, stats);
                    _serverReportedOnline.TryAdd(serverCode, false);
                }
                RefreshHeartbeatStates();

                break;
            }

            case 0x02:
            {
                if (size < 8)
                {
                    Log.Packet($"[SocketManagerUdp] JoinServer heartbeat frame too short (size: {size}) - ignored");
                    return;
                }

                lock (_heartbeatStateLock)
                {
                    Volatile.Write(ref _joinServerLoad, BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(offset + 4)));
                    Interlocked.Exchange(ref _joinServerSeenTick, Environment.TickCount64);
                }
                RefreshHeartbeatStates();

                break;
            }

            default:
                // Neither 0x01 nor 0x02: sub_140016900 returns without a trace.
                break;
        }
    }

    /// <summary>
    /// Creates and binds the UDP socket on demand. A bind failure (port held by
    /// the native CS or a second rewrite instance) is logged and retried every
    /// 5 s; the TCP client face is unaffected (HOST-01).
    /// </summary>
    private async Task<UdpClient?> EnsureUdpClientAsync(CancellationToken token)
    {
        lock (_udpLock)
        {
            if (_udpClient is not null)
            {
                return _udpClient;
            }
        }

        UdpClient candidate;
        try
        {
            candidate = new UdpClient(Options.ConnectServerPortUdp);
        }
        catch (Exception exception)
        {
            Log.Warn($"udp: cannot bind port {Options.ConnectServerPortUdp} " +
                     $"({Describe(exception)}) - heartbeat ingress stays down, TCP client face unaffected; " +
                     "retrying in 5 s");
            try
            {
                await Task.Delay(5000, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            return null;
        }

        lock (_udpLock)
        {
            if (_udpClient is null)
            {
                if (Volatile.Read(ref _disposeStarted) != 0 || token.IsCancellationRequested)
                {
                    candidate.Dispose();
                    return null;
                }
                _udpClient = candidate;
                MarkStatusDirty();
                Log.Info($"rewrite: UDP heartbeat listener on :{Options.ConnectServerPortUdp}");
                return candidate;
            }
        }

        candidate.Dispose();
        return _udpClient;
    }

    /// <summary>Slot index for log parity (native prints Index in DataRecv
    /// lines). Reuses freed indices the way the native slot pool does.</summary>
    private int RentSlotIndex()
    {
        if (_freeSlotIndexes.TryDequeue(out int reused))
        {
            return reused;
        }

        return Interlocked.Increment(ref _slotIndexSeed) - 1;
    }

    /// <summary>Record name for a server code (native record +2), or the code
    /// itself when the entry vanished after a hot reload.</summary>
    private string GetServerName(ushort serverCode) =>
        GetServer(serverCode)?.ServerName ?? serverCode.ToString();

    /// <summary>
    /// Native <c>sub_140010900</c> audit line:
    /// <c>[SocketManager][Disconnect] (%s,%d)</c> where %s is the caller name and
    /// %d its source line, gated by <c>dword_14062B998</c> (= the <c>DisconnectLog</c>
    /// ini key, `_功能面对照/impl/CS-配置与日志面台账.md` §3.1).
    /// </summary>
    private void LogDisconnect(ClientSession session, string source, int line)
    {
        if (Options.DisconnectLog)
        {
            Log.Info($"[SocketManager][Disconnect] ({source},{line})");
        }

        Log.Packet($"disconnect {session.Address} (idx {session.Index}, hwid {session.Hwid}) from {source}:{line}");
    }

    /// <summary>
    /// Native timer 0x64 health check (<c>sub_140016510</c>): a server that has
    /// not sent a heartbeat for 10 s is reported offline exactly once, and the
    /// JoinServer gets the same treatment.
    /// </summary>
    private async Task HeartbeatSweepAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            RefreshHeartbeatStates();
            PruneRejectedLogs(Environment.TickCount64);
        }
    }

    /// <summary>Reconciles reported online state with current heartbeat ages
    /// and the JoinServer TCP link. All comparisons and transition logs share
    /// one lock. Transition messages are queued in that order and written by
    /// one caller outside the state lock; slow IO never holds up UDP state.</summary>
    internal void RefreshHeartbeatStates()
    {
        lock (_heartbeatStateLock)
        {
            foreach (ushort serverCode in _serverReportedOnline.Keys)
            {
                bool online = IsServerOnline(serverCode);
                bool wasOnline = _serverReportedOnline[serverCode];
                if (online == wasOnline)
                {
                    continue;
                }

                _serverReportedOnline[serverCode] = online;
                MarkStatusDirty();
                string state = online ? "online" : "offline";
                _heartbeatLogs.Enqueue($"[ServerList] GameServer {state} ({GetServerName(serverCode)}) ({serverCode})");
            }

            bool joinServerOnline = IsJoinServerOnline();
            if (_joinServerReportedOnline != joinServerOnline)
            {
                _joinServerReportedOnline = joinServerOnline;
                MarkStatusDirty();
                _heartbeatLogs.Enqueue($"[ServerList] JoinServer {(joinServerOnline ? "online" : "offline")}");
            }
        }
        do
        {
            if (Interlocked.CompareExchange(ref _heartbeatLogWriter, 1, 0) != 0) return;
            try
            {
                while (_heartbeatLogs.TryDequeue(out string? message)) Log.Info(message);
            }
            finally { Volatile.Write(ref _heartbeatLogWriter, 0); }
        } while (!_heartbeatLogs.IsEmpty);
    }

    /// <summary>Expires reject aggregation entries after their full window.</summary>
    internal void PruneRejectedLogs(long nowTicks)
    {
        List<string> summaries = [];
        lock (_rejectBursts)
        {
            foreach (IPAddress address in _rejectBursts
                         .Where(pair => nowTicks - pair.Value.WindowStart > RejectLogWindowMs)
                         .Select(static pair => pair.Key)
                         .ToArray())
            {
                (long WindowStart, int Count) burst = _rejectBursts[address];
                if (burst.Count > 1)
                {
                    summaries.Add($"accept: {address}: {burst.Count - 1} further rejects suppressed in the " +
                                  $"previous {RejectLogWindowMs / 1000}s window");
                }

                _rejectBursts.Remove(address);
            }
        }
        foreach (string summary in summaries) Log.Packet(summary);
    }

    internal int RejectLogEntryCount
    {
        get { lock (_rejectBursts) { return _rejectBursts.Count; } }
    }

    private async Task IdleSweepAsync(CancellationToken token)
    {
        // Native timer 'f' (ConnectServerTimeoutProc): every sweep disconnects
        // client slots whose accept tick (+88, written once by sub_140002CF0)
        // is older than 0x493E0 ms. This is an absolute connection lifetime,
        // not an idle timer - the native never refreshes +88 while connected.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            SweepIdleClients(Environment.TickCount64);
        }
    }

    /// <summary>
    /// One 300 s-lifetime pass. Split out of <see cref="IdleSweepAsync"/> so the
    /// bench can drive the clock instead of waiting 5 minutes (审计 32 号
    /// BENCH-02 probeC: deleting the threshold used to leave the suite green).
    /// </summary>
    internal int SweepIdleClients(long nowTicks)
    {
        ClientSession[] stale;
        lock (_sessionsLock)
        {
            stale = _sessions
                .Where(s => nowTicks - s.ConnectTicks > IdleKickMilliseconds)
                .ToArray();
        }

        int kicked = 0;
        foreach (ClientSession session in stale)
        {
            // N-09: only the thread that actually wins the dispose race writes
            // the audit line - a session that disconnected naturally between the
            // snapshot and the loop used to print a phantom 84 line.
            if (!session.TryDispose())
            {
                continue;
            }

            // Native: sub_140010900 called from ConnectServerTimeoutProc:84,
            // which writes "[SocketManager][Disconnect] (%s,%d)" when DisconnectLog=1.
            LogDisconnect(session, "ConnectServerTimeoutProc", 84);
            kicked++;
        }

        if (kicked > 0)
        {
            MarkStatusDirty();
        }

        return kicked;
    }

    // ---------------------------------------------------------------------
    // runtime/status.json (rewrite-only operational surface, 审计 32 号
    // STATUS-01). The old code wrote it exactly once at startup, so it always
    // reported visibleServerCount:0 and could never reflect a heartbeat, a
    // reload, or a stop.
    // ---------------------------------------------------------------------

    private int _statusDirty = 1;
    private readonly object _statusLock = new();

    internal void MarkStatusDirty() => Interlocked.Exchange(ref _statusDirty, 1);

    private async Task StatusWriterAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        long lastWrite = 0;
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            long now = Environment.TickCount64;
            if (Interlocked.Exchange(ref _statusDirty, 0) == 0 && now - lastWrite < 2000)
            {
                continue;
            }

            WriteRuntimeStatus();
            lastWrite = now;
        }
    }

    private void WriteRuntimeStatus()
    {
        lock (_statusLock)
        {
            try
            {
                string runtimeDir = Path.Combine(Log.BaseDirectory, "runtime");
                Directory.CreateDirectory(runtimeDir);
                IReadOnlyList<ServerListEntry> visible = VisibleServers;
                bool udpListening;
                lock (_udpLock)
                {
                    udpListening = _udpClient is not null;
                }
                var status = new
                {
                    running = !_stopped,
                    pid = Environment.ProcessId,
                    tcpPort = Options.ConnectServerPortTcp,
                    udpPort = Options.ConnectServerPortUdp,
                    udpListening,
                    visibleServerCount = visible.Count,
                    visibleServerCodes = visible.Select(static entry => entry.ServerCode).ToArray(),
                    joinServerOnline = IsJoinServerOnline(),
                    joinServerLoad = JoinServerLoad,
                    liveSessions = SessionCount,
                    tracks = _serverReportedOnline.Count,
                    startedAt = _startedAtTicks == 0
                        ? null
                        : DateTime.UtcNow.AddMilliseconds(_startedAtTicks - Environment.TickCount64).ToString("O"),
                    updatedAt = DateTime.UtcNow.ToString("O"),
                    stoppedAt = _stopped ? DateTime.UtcNow.ToString("O") : null,
                };
                string statusPath = Path.Combine(runtimeDir, "status.json");
                string temporaryPath = statusPath + ".tmp";
                File.WriteAllText(
                    temporaryPath,
                    JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));
                File.Move(temporaryPath, statusPath, overwrite: true);
            }
            catch (Exception exception)
            {
                Log.Warn($"WriteRuntimeStatus failed: {exception.Message}");
            }
        }
    }

    /// <summary>
    /// Called once per session when the <c>0x01 FF</c> handshake validated a
    /// HWID. Native counterpart: <c>sub_140001CB0</c> writes the HWID into the
    /// slot and its per-IP record, fires the outbound registration frame
    /// (<c>C1 5D 50 + IP[16] + HWID[74]</c>) over the dialed CS→JoinServer TCP
    /// link and logs <c>[AntiDDos][SetHWIDInfo]</c> under
    /// <c>dword_14062B990</c>. The dial target is the <b>local JoinServer</b>:
    /// both shipped inis carry <c>JoinServerAddress = 127.0.0.1</c> /
    /// <c>JoinServerPort = 55970</c>, identical to our own JS listen port (the
    /// earlier "MuDevs licensing chain" guess is disproved, 16 号报告 §八.1).
    /// Forwarded through the live TCP link; a disconnected link closes the server-list gate.
    /// </summary>
    public void OnHardwareIdRegistered(ClientSession session)
    {
        int connectionCount = GetIpCount(session.Address);
        if (_antiDdos.RegisterHardwareId(session.Address, session.Hwid))
        {
            ForwardHardwareId(session);
        }
        _antiDdos.DumpConnection(session.Address, session.Hwid, connectionCount, Environment.TickCount64);
    }

    /// <summary>
    /// Native <c>sub_140015950</c>: the JoinServer readiness check shared by
    /// F4 03 and F4 06. Emits <c>[ServerList][CheckJoinServerState] joinserver is
    /// busy [%d/%d]</c> when the heartbeat is alive but the load exceeds 0x400;
    /// a missing heartbeat is silent (the caller just withholds/empties).
    /// </summary>
    public void LogJoinServerBusy()
    {
        if (!Options.RequireJoinServerForList || !IsJoinServerOnline())
        {
            return;
        }

        uint load = JoinServerLoad;
        if (load > 0x400)
        {
            Log.Info($"[ServerList][CheckJoinServerState] joinserver is busy [{load}/1024]");
        }
    }

    /// <summary>Bridge for <see cref="ClientSession"/>: emits the native
    /// disconnect audit line for a protocol violation.</summary>
    public void NoteDisconnect(ClientSession session, string source, int line) =>
        LogDisconnect(session, source, line);

    /// <summary>
    /// Native <c>sub_140001920</c>: writes enabledType 3 (soft) or 4 (hard) plus
    /// the MemScript origin into the per-IP record. Callers close the offending
    /// connection themselves - the native does the same (<c>sub_140010900</c>).
    /// </summary>
    public void NoteViolation(IPAddress address, int type, string source, int line) =>
        _antiDdos.NoteViolation(address, type, source, line);

    /// <summary>
    /// Native <c>sub_140001B10</c> (E-13): enabledType 2 on the sender's
    /// per-IP record - shared by the GUI "Allow IP" handler and the 0x05
    /// version-check path when <c>LauncherWEBZEN_enabledFristConnection = 1</c>.
    /// Missing record = no-op (the native map find never inserts).
    /// </summary>
    public void AllowHardwareId(IPAddress address) =>
        _antiDdos.AllowHardwareId(address);

    public void OnClientDisconnected(ClientSession session)
    {
        lock (_sessionsLock)
        {
            _sessions.Remove(session);
        }

        _freeSlotIndexes.Enqueue(session.Index);

        if (Options.UseControlIp)
        {
            ReleaseIpSlot(session.Address);
        }

        MarkStatusDirty();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            return;
        }
        try
        {
            _cts.Cancel();
        }
        catch (Exception)
        {
        }

        try
        {
            _tcpListener.Stop();
        }
        catch (Exception)
        {
        }

        UdpClient? udp;
        lock (_udpLock)
        {
            udp = _udpClient;
            _udpClient = null;
        }

        try
        {
            udp?.Close();
        }
        catch (Exception)
        {
        }

        // SHUT-01: enumerate a SNAPSHOT. ClientSession.Dispose calls back into
        // OnClientDisconnected -> _sessions.Remove, and the lock is re-entrant on
        // this thread, so iterating the live list threw
        // "Collection was modified" on the second step of every graceful stop
        // (measured 4/6 runs => exit 1).
        ClientSession[] snapshot;
        lock (_sessionsLock)
        {
            snapshot = _sessions.ToArray();
        }

        foreach (ClientSession session in snapshot)
        {
            session.TryDispose();
        }

        // RELOAD-01: make sure no background loop outlives the host. They all
        // honour the token, so a bounded wait is enough.
        try
        {
            Task[] sessions;
            lock (_sessionsLock) { sessions = _sessionTasks.ToArray(); }
            Task.WaitAll([.. _backgroundTasks, .. sessions, _acceptTask ?? Task.CompletedTask, _udpTask ?? Task.CompletedTask], 3000);
        }
        catch (Exception)
        {
        }

        _stopped = true;
        WriteRuntimeStatus();
    }
}
