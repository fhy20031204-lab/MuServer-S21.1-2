using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MuServer.Protocol;

namespace MuServer.GameServer;

/// <summary>
/// 会话状态 —— 原版 <c>sess+24</c>(int32),值域 {0,1,2,3}(会话状态机 v2,
/// 见 docs/会话状态机_2026-09-18.md §三)。
/// </summary>
internal enum SessionState
{
    /// <summary>0 = 空槽(原版 gObjDel <c>sub_1404A8540</c> 回收)。</summary>
    Empty = 0,

    /// <summary>1 = 已连接(原版 accept 填充 <c>sub_1404A83F0</c> 写 1),登录帧已投递 JoinServer。</summary>
    Connected = 1,

    /// <summary>2 = 已登录(原版 JG 应答 <c>sub_1403A25B0</c> 写 2);地图切换途中亦回落此态。</summary>
    LoggedIn = 2,

    /// <summary>3 = 游戏中(原版选角回包装载器 <c>sub_140405210</c> 尾部写 3);业务面准入判据。</summary>
    InGame = 3,
}

/// <summary>
/// 会话类型 —— 原版 <c>sess+0x80</c>(u16):1=玩家(装载器 <c>sub_140405210</c> 写)、
/// 6=Bot(MakeBot <c>sub_1402DD330</c> 写)。通用守卫 <c>sub_1404A8D10</c> 以 {1,6} 放行。
/// </summary>
internal enum SessionType
{
    None = 0,

    /// <summary>1 = 正常玩家(选角回包装载完成时由原版置位)。</summary>
    Player = 1,

    /// <summary>6 = 机器人会话(原版 MakeBot 序列:置 3 → 覆写 6)。</summary>
    Bot = 6,
}

/// <summary>
/// 「每秒包数」门的裁决（原生 <c>sub_14048DC70</c> 的两个出口）。
/// </summary>
internal enum PacketRateVerdict
{
    /// <summary>未超限。</summary>
    Allow,

    /// <summary>超限且 <c>MaxPacketPerSecondBannedSwitch != 1</c> ⇒ 原生 <c>return 0</c>，OnRecv关闭连接。</summary>
    Disconnect,

    /// <summary>超限且开关 == 1 ⇒ 原生先清IP验证旗，再由OnRecv关闭连接。</summary>
    Ban,
}

/// <summary>
/// ★ 原生 <c>sub_14048DC70</c> 的每秒包数窗口 —— <b>逐字照抄</b>：
/// <c>if (now - windowStart &gt; 1000) { windowStart = now; count = 0; }
/// v = ++count; if (v &gt;= MaxPacketPerSecond) { 记日志; 开关==1则撤销IP验证; return 0; }</c>。
/// 调用方OnRecv对return 0关闭连接，两个开关分支都会断开。
/// <para>⚠ 两个易读错的点：① 比较是 <c>&gt; 1000</c>（恰 1000ms 不重置）；
/// ② 先自增再判 <c>&gt;=</c> ⇒ 上限 N 的一秒里只有前 N−1 个包通过（部署件 N=1500）。
/// ③ 配置 ≤ 0 视为关闭（原生缺键 0 会「首包即触发」，那是缺省值本身的形态；
/// 本仓按「未配置 = 不限」处理，属已登记偏差）。</para>
/// </summary>
internal struct PacketRateWindow
{
    private long _windowStartMs;
    private int _count;

    /// <summary>本窗口已计包数（诊断用）。</summary>
    internal readonly int Count => _count;

    internal PacketRateVerdict Tick(long nowMs, int limit, bool banned)
    {
        if (_count == 0 || nowMs - _windowStartMs > 1000)
        {
            _windowStartMs = nowMs;
            _count = 0;
        }

        _count++;
        if (limit <= 0 || _count < limit)
        {
            return PacketRateVerdict.Allow;
        }

        return banned ? PacketRateVerdict.Ban : PacketRateVerdict.Disconnect;
    }
}

/// <summary>Native fnCondition/sub_1402B9CA0 connection control. Uses DWORD tick
/// subtraction; JS 0x50 verifies an IP and packet-rate bans revoke that flag.</summary>
internal sealed class ClientIpControl
{
    private sealed class Entry(uint now, bool verified)
    {
        internal uint Count = 1;
        internal uint Last = now;
        internal bool Verified = verified;
    }
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private readonly Func<uint> _clock;
    private uint _lastSweep;
    internal ClientIpControl(Func<uint>? clock = null)
        => _clock = clock ?? (() => unchecked((uint)Environment.TickCount64));
    internal int Count { get { lock (_sync) { return _entries.Count; } } }

    internal bool TryAccept(string ip)
    {
        lock (_sync)
        {
            uint now = _clock();
            if (unchecked(now - _lastSweep) > 0xEA60u)
            {
                // sub_1402BA3C0: unverified age>30s; verified age>2h.
                foreach (string key in _entries.Where(pair => unchecked(now - pair.Value.Last)
                    > (pair.Value.Verified ? 0x6DDD00u : 0x7530u)).Select(pair => pair.Key).ToArray())
                { _entries.Remove(key); }
                _lastSweep = now;
            }
            if (!_entries.TryGetValue(ip, out Entry? entry))
            {
                _entries.Add(ip, new Entry(now, false));
                return true;
            }
            if (entry.Verified)
            {
                entry.Count = unchecked(entry.Count + 1);
                entry.Last = now;
                return true;
            }
            // Unknown IP admits three attempts before its original 15s deadline.
            // Rejection does not refresh age; expiry is handled by the periodic sweep.
            if (unchecked(now - entry.Last) >= 0x3A98u || entry.Count >= 3) { return false; }
            entry.Count++;
            return true;
        }
    }

    internal void Verify(string ip)
    {
        lock (_sync)
        {
            uint now = _clock();
            if (!_entries.TryGetValue(ip, out Entry? entry))
            { _entries.Add(ip, new Entry(now, true)); return; }
            entry.Verified = true;
            entry.Count = unchecked(entry.Count + 1);
            entry.Last = now;
        }
    }

    internal void Revoke(string ip)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue(ip, out Entry? entry)) { entry.Verified = false; }
        }
    }
}

/// <summary>
/// Slice-2: client-facing game port listener.
///
/// GameServer listens on ServerPort (GameServerInfo - Common.dat) for game
/// clients. This slice provides:
///  - accept loop with per-client session tracking (GS/ClientSession.cs twin of
///    the DataServer host pattern),
///  - C1/C2/C3/C4 framing via the shared MuPacketStreamDecoder,
///  - head/sub census accounting for every inbound client frame,
///  - the protocol-version handshake echo (client sends C1 03 01 E6 03 etc.;
///    handlers are later slices — here we only census + log).
///
/// The handler dispatch table (slices 3+) registers into the same
/// HeadDispatcher-style model used by the DataServer rewrite.
/// </summary>
internal sealed class ClientListener : IAsyncDisposable
{
    private readonly GameServerConfig _config;
    private readonly ServerLog _log;
    private readonly HeadCensus _census;
    private readonly ConcurrentDictionary<int, ClientSession> _sessions = new();
    private readonly object _slotSync = new();
    private readonly HashSet<int> _nonPlayerSlots = new();
    private readonly HashSet<int> _pendingSessionSlots = new();
    private TcpListener? _listener;

    /// <summary>
    /// ★ 第一百零三轮修 §四-42 —— 会话槽号上界 = <c>0x658F</c>(25999)。
    /// <para>本仓把「会话号」当「对象槽号」用（原版 <c>对象槽号 == 会话号</c>），
    /// 而所有下游消费门都是<b>槽</b>语义：走路 <see cref="MovementProtocol.MaxSlot"/> ⇒ 超界早退、
    /// <see cref="GameObjectTable.MaxIndex"/> ⇒ 超界回 <c>null</c>（加点重算/视口静默失效）、
    /// 上游帧 <c>(ushort)session.Id</c> ⇒ 65,536 后回绕，回包按 u16 查表全部落 unknown-session。
    /// 原实现 <c>_nextSessionId++</c> 单调递增<b>永不复用</b> ⇒ <b>累计 25,999 次连接后必然耗尽</b>
    /// （长跑必踩，不是理论问题）。现按空闲槽环形复用。</para>
    /// </summary>
    public const int MaxSessionSlot = MovementProtocol.MaxSlot;
    public const int MinSessionSlot = LuaCalcHostApi.ObjectStartUser;
    public const int SessionSlotCount = MaxSessionSlot - MinSessionSlot + 1;

    /// <summary>玩家槽环形扫描起点；原版 sub_140039590/sub_140039600 明确为 [23000,26000)。</summary>
    private int _slotCursor = MinSessionSlot;

    private volatile bool _disposed;

    /// <summary>每秒包数超限：关闭会话且不撤销IP验证的次数（开关 != 1）。</summary>
    public long PacketRateStops { get; private set; }

    /// <summary>每秒包数超限：撤销IP验证并关闭会话的次数（开关 == 1）。</summary>
    public long PacketRateBans { get; private set; }

    /// <summary>★ 刀 1A-2：线路密码层开关（生产 true；台架注入明文帧时 false）。</summary>
    private readonly bool _useTransportCipher;

    public ClientListener(GameServerConfig config, ServerLog log, HeadCensus census, bool useTransportCipher = true,
        ClientIpControl? ipControl = null)
    {
        _config = config;
        _log = log;
        _census = census;
        _useTransportCipher = useTransportCipher;
        IpControl = ipControl ?? new ClientIpControl();
    }

    public int SessionCount => _sessions.Count;

    internal ClientIpControl IpControl { get; }

    /// <summary>被 IP 准入拒掉的连接数（自检/状态面）。</summary>
    internal int IpRejected { get; private set; }

    /// <summary>
    /// 当前存活会话的槽号快照（第五十五轮）—— <b>视口人口扫描的候选集</b>。
    /// <para>★ 原版 <c>gObjViewportListCreate</c> 扫<b>全部 26,000 槽</b>；本仓只扫活会话。
    /// 这是刻意的收窄（本重写版未建模怪物/NPC 系统，20,000+ 怪物槽不存在），
    /// <b>已登记</b>（见 <c>视口子系统取证</c> §六 与总账 §67.4）。</para>
    /// </summary>
    public IReadOnlyList<int> SessionIds => _sessions.Keys.ToArray();

    /// <summary>Look up a live client session by its index (the id echoed in the JG frame).</summary>
    public bool TryGetSession(int sessionId, out ClientSession? session)
    {
        return _sessions.TryGetValue(sessionId, out session);
    }

    /// <summary>
    /// ★ 仅供自检：把一个会话直接登记到槽上（绕过 TCP 接入）。
    /// <para>存在理由：<see cref="GameObjectTable"/> 的缓存语义（同槽同身份）与
    /// 「槽回收失效」都必须被<b>正面验证</b>，而它们此前只靠「空槽返回 null」间接论证。
    /// 生产路径从不调用本方法。</para>
    /// </summary>
    internal bool InjectSessionForTest(int sessionId, ClientSession session)
    {
        return RegisterSession(sessionId, session);
    }

    private bool RegisterSession(int index, ClientSession session)
    {
        lock (_slotSync)
        {
            if (_nonPlayerSlots.Contains(index)) { return false; }
            bool added = _sessions.TryAdd(index, session);
            if (added) { _pendingSessionSlots.Remove(index); }
            return added;
        }
    }

    internal bool TryReserveNonPlayerSlot(int index)
    {
        lock (_slotSync)
        {
            return !_sessions.ContainsKey(index) && !_pendingSessionSlots.Contains(index)
                && _nonPlayerSlots.Add(index);
        }
    }

    internal void ReleaseNonPlayerSlot(int index)
    {
        lock (_slotSync) { _nonPlayerSlots.Remove(index); }
    }

    /// <summary>
    /// ★ 仅供自检：模拟一次槽回收（走与断链<b>完全相同</b>的失效路径）。
    /// </summary>
    internal void ReleaseSlotForTest(int sessionId)
    {
        if (_sessions.TryGetValue(sessionId, out ClientSession? session) && session is not null)
        {
            ReleaseSlot(session);   // ★ 第一百零三轮：与断链同一条出口（原先这里是另一套语义）
            return;
        }

        // 表内已无该槽 ⇒ 仍发一次失效事件：自检用它验证 Forget 幂等，语义与旧版一致。
        SessionSlotReleased?.Invoke(sessionId);
    }

    /// <summary>
    /// Drop a client without sending a frame. Native <c>JGConnectAccountRecv</c> closes the
    /// socket when the JoinServer result is 25; the receive loop then tears the session down.
    /// </summary>
    public void DropSession(ClientSession session)
    {
        _log.Info($"[ClientListener] session {session.Id} dropped by auth result");

        // ★ 第一百零三轮修 §四-41③：原先这里只置 Empty + Dispose，<b>不摘表</b> ⇒
        //   ① 接收循环下一次 ReadAsync 抛 ObjectDisposedException（不在其 catch 过滤器内）
        //      ⇒ 逃逸成未观察异常；
        //   ② 该循环的 finally 仍执行 ⇒ SessionSlotReleased <b>双发</b>；
        //   ③ Empty 态会话残留在表内 ⇒ TryGetSession 会把一个已死会话当活会话（TOCTOU）。
        //   现与断链共用 <see cref="ReleaseSlot"/> 这一条出口，摘除是 CAS ⇒ 事件恰好一次。
        ReleaseSlot(session);
    }

    /// <summary>
    /// ★ <b>唯一的槽回收出口</b>（第一百零三轮，§四-41③ + §四-42 的共同前置）：
    /// 最终存档快照 → CAS 摘除 → 置 <see cref="SessionState.Empty"/> → 发一次失效事件 → Dispose。
    /// <para>★ <b>为什么必须是 CAS（按值摘除）</b>：会话号自本起<b>可复用</b>，
    /// 无条件 <c>TryRemove(id)</c> 会把<b>新占用者</b>从表里踢掉 ——
    /// 老会话的收尾与新会话的接入本来就并发（accept 线程不等老线程死透），这是复用方案唯一
    /// 真正危险的一点。摘不掉 ⇒ 说明别人已经收过（或槽已易主）⇒ <b>不得</b>再发失效事件，
    /// 否则会把新占用者的对象包装器/视口一起清掉。</para>
    /// <para><see cref="ClientSession.Dispose"/> 在 CAS 之外无条件执行：
    /// <c>TcpClient.Dispose</c>/<c>SemaphoreSlim.Dispose</c> 都幂等，
    /// 而「半途拆链」那条路径上必须保证 socket 一定被关掉（唤醒另一端）。</para>
    /// </summary>
    private void ReleaseSlot(ClientSession session)
    {
        // ★ F-4：Lua OnCharacterClose 的前哨必须在 ActionSync 之外（锁序见事件注释）。
        //   只在「本会话仍是表内现役对象」时发；CAS 保证并发 DropSession / 读循环 finally 下恰好一次。
        if (_sessions.TryGetValue(session.Id, out ClientSession? live)
            && ReferenceEquals(live, session)
            && Interlocked.CompareExchange(ref session.CloseHookRaised, 1, 0) == 0)
        {
            try
            {
                SessionClosingEarly?.Invoke(session);
            }
            catch (Exception exception)
            {
                // 与下面 SessionClosing 的兜底同形：钩子失败不得阻断回收本身。
                _log.Warn($"[ClientListener] early close hook failed for session {session.Id}: {exception.Message}");
            }
        }

        lock (session.ActionSync)
        {
            if (_sessions.TryGetValue(session.Id, out ClientSession? current)
                && ReferenceEquals(current, session) && !session.IsClosing)
            {
                session.IsClosing = true;
                try
                {
                    SessionClosing?.Invoke(session);
                }
                catch (Exception exception)
                {
                    _log.Warn($"[CharacterSave] final snapshot failed for session {session.Id}: {exception.Message}");
                }
                bool removed = _sessions.TryRemove(new KeyValuePair<int, ClientSession>(session.Id, session));
                if (removed)
                {
                    session.State = SessionState.Empty;
                    SessionSlotReleased?.Invoke(session.Id);
                    _log.Info($"[ClientListener] session {session.Id} slot released (total {_sessions.Count})");
                }
            }
        }

        session.Dispose();
    }

    /// <summary>
    /// 取一个空闲会话槽（★ 第一百零三轮修 §四-42）。从 <see cref="_slotCursor"/> 起在
    /// <c>[MinSessionSlot, MaxSessionSlot]</c> 上环形扫，预留后才创建会话；扫满一圈返回 <c>null</c>。
    /// <para>⚠ 只在 accept 循环（单线程）内调用 ⇒ 分配者唯一，故「扫到空位」与「占位」之间
    /// 没有来自<b>其他分配者</b>的竞争；与回收方的竞争由 <see cref="ReleaseSlot"/> 的 CAS 承担
    /// （回收方可能在我们扫到之后、占位之前把同槽摘掉 —— 那只让我们更晚看到它，不会双占：
    /// 占位用 <c>TryAdd</c>，失败即视为该槽仍被占，继续扫）。</para>
    /// </summary>
    private int? AllocateSessionSlot()
    {
        lock (_slotSync)
        {
            for (int scanned = 0; scanned < SessionSlotCount; ++scanned)
            {
                int candidate = _slotCursor;
                _slotCursor = candidate >= MaxSessionSlot ? MinSessionSlot : candidate + 1;
                if (!_sessions.ContainsKey(candidate) && !_nonPlayerSlots.Contains(candidate)
                    && _pendingSessionSlots.Add(candidate))
                {
                    return candidate;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// ★ 仅供自检：走 accept 循环那条<b>同一个</b>分配器（不在自检里复制一份判据）。
    /// <para>存在理由：§四-42 的判决是「槽号可复用 ∧ 永不越出 <c>[MinSessionSlot,MaxSessionSlot]</c> ∧ 域满返 null」，
    /// 而分配点只跑在 accept 线程里 —— 没有这个缝就只能真起 TCP 监听去撞它
    /// （集成台架那条「分段验优先」的既有教训）。生产路径从不调用本方法。</para>
    /// </summary>
    internal int? AllocateSessionSlotForTest() => AllocateSessionSlot();

    public event Action<ClientSession, ReadOnlyMemory<byte>>? FrameReceived;

    /// <summary>
    /// ★ 会话槽被回收（断链 / 认证失败丢弃）。
    /// <para>存在的理由：<see cref="GameObjectTable"/> 在 per-slot 上缓存了 Lua 侧对象包装器，
    /// 复刻原版 <c>luaL_ref</c> 的「同槽同身份」语义。槽一旦回收，缓存必须同步失效，
    /// 否则下一个占用该槽的会话会拿到**上一个会话的包装器**（指向已 Dispose 的会话）。</para>
    /// </summary>
    public event Action<int>? SessionSlotReleased;

    /// <summary>Runs once, before state/cache/slot disposal, including orderly host shutdown.</summary>
    internal event Action<ClientSession>? SessionClosing;

    /// <summary>
    /// ★ <b>F-4：会话关闭的「锁外前哨」</b> —— 在 <see cref="ReleaseSlot"/> 取得
    /// <see cref="ClientSession.ActionSync"/> <b>之前</b>触发一次（由
    /// <see cref="ClientSession.CloseHookRaised"/> 的 CAS 保证恰好一次）。
    ///
    /// <para><b>为什么不复用 <see cref="SessionClosing"/></b>：后者的全部订阅者都在
    /// <see cref="ClientSession.ActionSync"/> <b>持有期间</b>被调用。而
    /// <see cref="ClientSession.ActionSync"/> 的锁序不变式是
    /// <c>Lua 执行门 → ActionSync</c>，且明写「<b>持本锁的代码段内绝不进 Lua</b>」。
    /// Lua 的 <c>OnCharacterClose</c> 若挂在 <see cref="SessionClosing"/> 上，就是
    /// 「持 ActionSync 等 Lua 门」，与脚本侧 <c>InjectItemDrop</c> 的「持 Lua 门等 ActionSync」
    /// 构成 ABBA。故本事件必须在锁外。</para>
    ///
    /// <para><b>状态时机</b>：此时 <see cref="ClientSession.State"/> 仍是
    /// <see cref="SessionState.InGame"/>（置 <see cref="SessionState.Empty"/> 在后面的锁内）
    /// ⇒ 脚本的 <c>GetUser(index)</c> 仍能取到对象，语义贴近原版
    /// <c>sub_1403F2950</c>「钩子 → DelCharacterInfo → 清名字」的顺序。生产订阅者 =
    /// <see cref="GameServerHost.DispatchCharacterCloseHook"/>（只对 InGame 派发）。</para>
    /// </summary>
    internal event Action<ClientSession>? SessionClosingEarly;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _listener = new TcpListener(IPAddress.Any, _config.ServerPort);
        _listener.Start(128);
        _log.Info($"[ClientListener] listening on port {_config.ServerPort} (max users {_config.ServerMaxUserNumber})");

        while (!cancellationToken.IsCancellationRequested && !_disposed)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (_disposed && exception is (ObjectDisposedException or InvalidOperationException))
            {
                break;
            }
            // ★ 第一百零二轮修 §四-41①：瞬时 accept 异常不得打死监听 —— Windows 下对端在 accept
            // 完成前 RST（端口扫描器的 connect-then-reset 标准行为）会让挂起的 accept 以
            // SocketException 完成；原先 catch 只接 OCE ⇒ 循环死亡且异常落入无人观察的 clientTask，
            // **进程活着、端口不再收人、零日志**。原版监听循环对瞬时 accept 错误是 continue。
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                if (_disposed) break;
                _log.Warn($"[ClientListener] accept failed ({exception.GetType().Name}): {exception.Message}");
                continue;
            }

            if (_disposed)
            {
                client.Dispose();
                break;
            }

            // fnCondition returns CF_REJECT=1 when the native counter denies the IP.
            // This is connection control, not the DS/JS allow-list file.
            if (_config.UseControlIp)
            {
                string? remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString();
                if (remote is null || !IpControl.TryAccept(remote))
                {
                    IpRejected++;
                    _log.Warn($"[ClientListener] IP connection control rejected {remote} (total {IpRejected})");
                    client.Dispose();
                    continue;
                }
            }

            if (_sessions.Count >= _config.ServerMaxUserNumber)
            {
                _log.Warn($"[ClientListener] max users reached ({_config.ServerMaxUserNumber}), dropping {client.Client.RemoteEndPoint}");
                client.Dispose();
                continue;
            }

            // ★ 第一百零二轮修 §四-41①：accept 与首次 socket 配置之间连接也可能已被对端 RST 掉 ——
            //   这一步炸了同样只作废这一个连接，不打死循环。
            try
            {
                client.NoDelay = true;
            }
            catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
            {
                _log.Warn($"[ClientListener] socket died before setup: {exception.Message}");
                client.Dispose();
                continue;
            }

            // ★ 第一百零三轮修 §四-42：会话号取自**空闲槽环形复用**，且受槽域硬门约束。
            //   原 _nextSessionId++ 单调递增不复用 ⇒ 累计 25,999 次连接后必然超出所有下游消费门。
            int? slot = AllocateSessionSlot();
            if (slot is null)
            {
                _log.Warn(
                    $"[ClientListener] no free session slot in [{MinSessionSlot},{MaxSessionSlot}] (live={_sessions.Count}) " +
                    $"⇒ dropping {client.Client.RemoteEndPoint}");
                client.Dispose();
                continue;
            }

            int sessionId = slot.Value;
            var session = new ClientSession(sessionId, client) { UseTransportCipher = _useTransportCipher };
            if (!RegisterSession(sessionId, session))
            {
                session.Dispose();
                lock (_slotSync) { _pendingSessionSlots.Remove(sessionId); }
                continue;
            }
            _log.Info($"[ClientListener] session {sessionId} connected from {client.Client.RemoteEndPoint} (total {_sessions.Count})");
            // ★ 原版 GS 在 accept 后**立即**下发首帧（实测抓帧，明文 17B）：
            //     C1 11 22 00 01 00 59 00 00 00 00 D9 "10405"
            //   末 5 字节是 ASCII 版本号 1.04.05；客户端在收到它之前不显示账号/密码登录框。
            _ = SendServerHelloAsync(session, cancellationToken);
            _ = Task.Run(() => ReceiveLoopAsync(session, cancellationToken), cancellationToken);
        }
    }

    /// <summary>原版 GS accept 后立即下发的首帧（实测抓帧）：末 5 字节为 ASCII "10405"。</summary>
    private static readonly byte[] ServerHelloFrame =
    [
        0xC1, 0x11, 0x22, 0x00, 0x01, 0x00, 0x59, 0x00, 0x00, 0x00, 0x00, 0xD9,
        0x31, 0x30, 0x34, 0x30, 0x35,
    ];

    private async Task SendServerHelloAsync(ClientSession session, CancellationToken cancellationToken)
    {
        try
        {
            await session.SendAsync(ServerHelloFrame, cancellationToken, 0xC1).ConfigureAwait(false);
            _log.Info($"[ClientListener] session {session.Id} hello sent (17B C1 11 .. \"10405\")");
        }
        catch (Exception exception)
        {
            _log.Warn($"[ClientListener] session {session.Id} hello send failed: {exception.Message}");
        }
    }

    private async Task ReceiveLoopAsync(ClientSession session, CancellationToken cancellationToken)
    {
        var buffer = new byte[32 * 1024];
        var decoder = new MuPacketStreamDecoder(0x8000);
        try
        {
            NetworkStream stream = session.Client.GetStream();
            while (!cancellationToken.IsCancellationRequested && session.Client.Connected)
            {
                int received = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (received == 0)
                {
                    break;
                }

                decoder.Append(_useTransportCipher
                    ? TransportCipher.DecodeOuter(buffer.AsSpan(0, received))
                    : buffer.AsSpan(0, received));
                while (decoder.TryRead(out MuPacketFrame? frame))
                {
                    if (frame is null)
                    {
                        continue;
                    }

                    // ★ 原生 sub_14048DC70：分帧后、解密前先过每秒包数门（缺键 0 = 不限）。
                    PacketRateVerdict rate = session.PacketRate.Tick(
                        Environment.TickCount64, _config.MaxPacketPerSecond,
                        _config.MaxPacketPerSecondBannedSwitch == 1);
                    if (rate != PacketRateVerdict.Allow)
                    {
                        if (rate == PacketRateVerdict.Ban)
                        {
                            PacketRateBans++;
                            if ((session.Client.Client.RemoteEndPoint as IPEndPoint)?.Address is { } bannedIp)
                            { IpControl.Revoke(bannedIp.ToString()); }
                        }
                        else
                        {
                            PacketRateStops++;
                        }

                        _log.Warn($"[PacketPerSecond] Max Packet Rechazed PacketCount[{session.PacketRate.Count}/{_config.MaxPacketPerSecond}]"
                            + $"[Account:{session.AccountId}][Name:{session.CharacterName}][IP:{session.Client.Client.RemoteEndPoint}]"
                            + (rate == PacketRateVerdict.Ban ? " ⇒ revoke IP verification and close" : " ⇒ close"));
                        // Native sub_14048EAA0 closes the socket when DataRecv returns0.
                        // Breaking only this inner decoder loop resumes socket reads.
                        return;
                    }

                    // ★ 刀 1A-2：分帧后的明文帧再解一层 —— C1/C2 走上行 XOR32 链（登录帧跳过），
                    //   C3/C4 拆 DESX 信封。输出统一为 C1 形态，下游按内码判。
                    byte[] raw = _useTransportCipher
                        ? session.Cipher.DecodeInboundFrame(frame.Raw)
                        : frame.Raw;
                    GameProtocol.HeadObservation observation = GameProtocol.Observe(raw);
                    _census.Record(observation.Head, observation.SubHead, observation.Size);
                    _log.Packet($"[Client:{session.Id}] header=0x{(byte)frame.Header:X2} head=0x{observation.Head:X2} sub={(observation.SubHead is null ? "--" : $"0x{observation.SubHead:X2}")} size={observation.Size}");
                    FrameReceived?.Invoke(session, raw);
                }
            }
        }
        // ★ 第一百零三轮修 §四-41③：半途拆链（DropSession）会先关掉 socket，本循环随后炸的
        //   就是 ObjectDisposedException —— 原先过滤器不接它 ⇒ 逃逸成未观察异常。
        // ★ 高/中危报告 —— 2026-11-03（本行原登记为 ClientListener.cs:326）：过滤器还漏了
        //   InvalidDataException —— MuPacketStreamDecoder 对「非法帧头 / 声明长度越界 /
        //   缓冲超限」三种垃圾输入就是抛它（Common/Protocol/src/MuPacketStreamDecoder.cs:163/217/229/242）。
        //   原实现下外部发两个垃圾字节即可让收包循环以未观察异常结束、零协议日志（会话仍被 finally 摘除）。
        //   旧季坏帧是「记日志 + 干净断链」（S12 giocp.cpp:506、S13 SocketManager.cpp:286）⇒ 此处照旧季处理。
        catch (InvalidDataException exception)
        {
            _log.Warn($"[ClientListener] session {session.Id} 协议帧非法，按旧季口径记档后断链："
                + $"header=0x{decoder.PrefixHeader:X2} size={decoder.LastRejectedSize} "
                + $"rejectedHead=0x{decoder.LastRejectedHead:X2} ({exception.Message})");
        }
        catch (Exception exception) when (exception is IOException or SocketException
            or OperationCanceledException or ObjectDisposedException)
        {
            // client dropped or shutdown — normal path, logged at info below
        }
        // ★ 2026-10-30（0x1E 腿抓出的静默类）：分发器抛的**业务异常**落进不了上面的过滤器 ⇒ 循环直接退出，
        //   症状只有「掉线 + 存档」两行、无栈可查。这里照原样再抛（对外行为不变：同样是拆这一条会话），
        //   只多留一条 WARN —— 静默死循环不是原生语义（原生是整进程炸），留痕是本仓的最低要求。
        catch (Exception exception)
        {
            _log.Warn($"[ClientListener] session {session.Id} 接收循环被未预期异常打断（照常拆会话）：{exception}");
            throw;
        }
        finally
        {
            // ★ 第一百零三轮：与 DropSession 共用同一条摘除出口（CAS ⇒ 失效事件恰好一次）。
            ReleaseSlot(session);
        }
    }

    public async Task BroadcastToClientsAsync(byte[] frame, CancellationToken cancellationToken)
    {
        foreach (ClientSession session in _sessions.Values)
        {
            try
            {
                await session.SendAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            // ★ 2026-10-31 接入健壮性轮：会话 DisposeAsync 与广播并发时 SendAsync 会抛
            //   ObjectDisposedException，原先不被过滤器接住 ⇒ 中断整轮广播，其余会话收不到本帧。
            //   与 UpstreamConnection.RunAsync（同日补）同一条加固意图。
            catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
            {
                _log.Warn($"[ClientListener] broadcast to session {session.Id} failed: {exception.Message}");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _listener?.Stop();
        foreach (ClientSession session in _sessions.Values)
        {
            ReleaseSlot(session);
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }
}

/// <summary>
/// One connected game client. Slice-2 tracks socket + lifecycle only;
/// account/character binding joins in slice-3 (JoinServer auth handshake).
/// </summary>
internal sealed class ClientSession : IDisposable
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    /// ★ 2026-10-17 刀 1A-2：本会话的线路密码层（收发双向）。
    /// 原版客户端从第 0 字节起就是仿射态（`5A/58/59` 前导），C3/C4 再套 DESX 信封，
    /// 上行 C1/C2 还有 XOR32 链 —— 不接这一层，真机第一帧就失步（见 TransportCipher 类注释）。
    /// </summary>
    internal TransportCipher Cipher { get; } = new();

    /// <summary>★ 刀 1A-2：本会话是否走线路密码层（与 ClientListener 的开关一致）。</summary>
    internal bool UseTransportCipher { get; init; } = true;

    /// <summary>
    /// ★ 第一百零三轮修 §四-40⑥ —— <b>会话动作锁</b>：护住「改会话业务状态」的尾段
    /// （背包 <see cref="Inventory"/> / 网格 <see cref="Grid"/> / 三元组 <see cref="SummonRefs"/> /
    /// 地面落地）。
    ///
    /// <para><b>为什么需要它</b>：原版所有业务在一条主循环线程里跑，天然串行；重写版同一会话的状态
    /// 有两条写入线程 —— ① 该会话自己的接收线程，② <b>别的</b>线程上正在执行的 Lua 脚本
    /// （<c>CGItemDropRecv</c> 经 <c>LuaCalcHostApi.InjectItemDrop</c> 直调 <c>HandleItemDrop</c>，
    /// 第一百零二轮起 Lua 全入口已过 <c>LuaExecutionGate</c>，但门只保证「同时只有一段脚本在跑」，
    /// <b>不</b>保证「脚本动的会话」与「该会话自己的帧处理」不重叠）
    /// ⇒ 网格重复释放 / 账实失配。</para>
    ///
    /// <para><b>★ 锁序不变式（本锁能成立的前提，改代码前必读）</b>：
    /// <c>Lua 执行门 → 本锁 → MapGroundItems 实例锁</c>，单向。
    /// <b>持本锁的代码段内绝不进 Lua</b> —— 否则「Lua 线程持门等本锁 ∧ 会话线程持本锁等门」即成环
    /// （<c>HandleItemDrop</c> 的 <c>OnItemDropHook</c> 正因如此留在锁外，本方法只锁它的尾段）。
    /// <c>_sendLock</c> 与 <c>_groundSync</c> 都在本锁内层且都不反向要本锁。</para>
    ///
    /// <para>⚠ <b>本次只接掉落路</b>：0x22 拾取 / 0x26 使用 / 0x24 移动三条同样改这些状态的路径
    /// <b>尚未上本锁</b> ⇒ ⑥ 的「注入掉落 ⇄ 同会话其他动作」那一半仍开，登记见代码地图 §四-40⑥。</para>
    /// </summary>
    internal readonly object ActionSync = new();

    internal bool IsClosing { get; set; }

    /// <summary>
    /// ★ F-4（Lua <c>OnCharacterClose</c> 接线）：<see cref="ClientListener.SessionClosingEarly"/>
    /// 的<b>一次性闩</b>（0 = 未发，1 = 已发）。
    /// <para>该事件在 <see cref="ActionSync"/> <b>之外</b>触发，而 <see cref="ClientListener.ReleaseSlot"/>
    /// 可能被「读循环 finally」与 <c>DropSession</c> 并发调用 ⇒ 必须用 CAS 保证恰好一次。</para>
    /// </summary>
    internal int CloseHookRaised;

    internal CharacterSaveSnapshot? SaveSnapshot { get; set; }
    internal byte[]? QuestState { get; set; }

    /// <summary>★ 第八轮：每对象技能表（原生 <c>obj+1000</c> 的 82 槽 × 32 B CSkill 数组）。
    /// 由 DS 选角回包的 MagicList（<c>sub_140405210:2878..2894</c> 逐槽 AddSkill）装载；
    /// 消费点 = 0x1E 持续技能攻击的「会不会这一招」门（原生 <c>sub_140464860</c> 查不到即整支静默）。</summary>
    internal ObjectSkillList? Skills { get; set; }

    /// <summary>每秒包数窗口（原生 <c>sess+4040/+4044</c>）。</summary>
    internal PacketRateWindow PacketRate;

    public ClientSession(int id, TcpClient client)
    {
        Id = id;
        Client = client;
        ConnectedAtUtc = DateTime.UtcNow;
        SessionToken = (long)((ulong)id << 32 | (uint)Environment.TickCount64);
    }

    public int Id { get; }
    public TcpClient Client { get; }
    public DateTime ConnectedAtUtc { get; }

    /// <summary>
    /// 会话级不透明令牌 —— 对应原版会话对象 <c>+8</c>（登录成功时从 JoinServer 应答
    /// <c>+24</c> 抄入）。GS 把它填进 DG 请求的 <c>[24..31]</c>，DataServer 原样回显，
    /// GS 再据此核对回包属于哪个会话。原版该字段在 JS 应答里其实是栈残留（见 JS 总账 8.1），
    /// 只要 GS↔DS 两侧一致即可，取值本身无语义。
    /// </summary>
    public long SessionToken { get; }

    /// <summary>★ 活动开关清单（<c>A7/36</c>）是否已在本会话推过 ——
    /// 对应原生 gObj 的 dword <c>+321</c>（字节 <c>+1284</c>）：
    /// <c>sub_14035C4C0</c> 的 <c>if ( !v4[321] ) { v4[321] = 1; … }</c> ⇒ 每会话只推一次。
    /// 本仓把它放在会话对象上（随连接销毁 = 与原生同生命周期），<b>不</b>去写裸对象偏移。</summary>
    internal bool EventSwitchListPushed { get; set; }

    public string? AccountId { get; set; }
    public string? CharacterName { get; set; }
    internal int AccountLevel { get; set; }
    internal string AccountExpireDate { get; set; } = string.Empty;
    /// <summary>★ G-38④：账号个人码 —— 原生会话对象 <c>+153..+166</c> 的 14 字节 NUL 槽
    /// （写点是 <c>strncpy_s(dst, 0xE, …)</c> ⇒ 至多 13 字节）。原生的写点只有 Lua 侧两处
    /// （<c>sub_14003F840</c> / <c>sub_14010E800</c>）与断线清零（<c>sub_1404A8540</c>：
    /// <c>+153/+161/+165</c> 归零），**没有任何 DS/DEVS 装载点** ⇒ 本重写的生产者仍是 EVIDENCE GAP，
    /// 缺省空串。⚠ 空存量在原生判据下是**放行**（<c>min(10, strlen(存))</c> 截断后 <c>n=0</c>），
    /// 不是「未设码即拒」。</summary>
    internal string PersonalCode { get; set; } = string.Empty;

    /// <summary>
    /// MonsterSoul 兑换器 F2/01 回包状态 —— 原版角色入场发 48B 查询，DS 回
    /// <c>20 + 64×N</c>（<c>purchases@12 / count@16 / entries@20</c>）。原生把条目灌进
    /// 会话/对象侧缓存；本仓先落到会话，客户端 UI 支路仍缺。
    /// </summary>
    internal bool MonsterSoulConverterLoaded { get; set; }
    internal int MonsterSoulConverterPurchases { get; set; }
    internal byte[] MonsterSoulConverterEntries { get; set; } = [];

    /// <summary>
    /// ★ 2026-11-05 五角宝石选项缓存 A/B（原生 obj+2408 / obj+2416，两张 250×18B，
    /// 见 <see cref="PentagramJewelLinkProtocol"/>）：DS <c>0x23/00</c> 回帧按 mode 分张回填
    /// （G-43 #8/#9 的数据源）。空槽哨兵 = 槽位字节 0xFF（登记差异①：原生 malloc 裸分配、
    /// 判未初始化堆；本仓显式预填）。选角回程尾部发起装载时重建。
    /// </summary>
    internal byte[]? PentagramJewelOptions0 { get; set; }
    internal byte[]? PentagramJewelOptions1 { get; set; }

    internal long AccountExpireUnixTime { get; set; }
    internal long JoinLevelQueryAt { get; set; }
    internal long JoinLevelNextCheck { get; set; }
    internal bool AccountLevelLoaded { get; set; }
    // Party lifecycle has its own gate. Readers under ActionSync must see a whole
    // native dword, rather than a partially written four-byte shadow buffer.
    private int _partyNumber = -1;
    internal int PartyNumber
    {
        get => Volatile.Read(ref _partyNumber);
        set => Volatile.Write(ref _partyNumber, value);
    }

    /// <summary>
    /// 本连接已处理的操作帧计数 —— 对应原版会话对象 <c>+84</c>（建角应答帧 <c>[44]</c> 回显它）。
    /// </summary>
    public int FrameCount { get; set; }

    /// <summary>Login attempts on this connection — mirrors the native per-connection counter <c>*(v3+29)</c>.</summary>
    public int LoginAttempts { get; set; }

    /// <summary>Set once the JoinServer accepted the credentials for this connection.</summary>
    public bool Authenticated { get; set; }

    /// <summary>
    /// 语言 / 文案下标 —— 对应原版会话对象 <c>+3776</c>（<c>GameObjectProperties.cs:552</c>
    /// 的 <c>LanguageType</c> 同址）。唯一写者 = CG <c>F3 E6</c>（原生
    /// <c>sub_14041EFD0</c>，无回帧）；消费者 = 列表回包帧② 的欢迎文案
    /// （<c>CharacterListProtocol.BuildWelcomeNotice</c>，原生走
    /// <c>sub_1403BBE00(&amp;off_14421A090, lang, 581)</c>）。
    /// </summary>
    public byte LanguageType { get; set; }

    /// <summary>
    /// ★ R191：原生 <c>obj+5696</c> 的「**角色还原事务对象在途旗**」的托管等价位
    /// （一手 <c>sub_140395E60:173-193</c>：<c>v9 = *(QWORD*)(obj+5696); if (!v9) ⇒ 拒;
    /// 进 <c>v9+32</c> 临界区后 <c>if (*(BYTE*)v9 == 1) ⇒ 拒</c>）。
    ///
    /// <para><b>为什么是独立一位</b>：R165 曾用「JS <c>C1 12 40</c> 账号上报待回计数」顶替本门 ——
    /// 那是进世界扩展时序的待回计数（2026-11-06 已随 D-42 收尾整体撤除），与原版的还原事务对象
    /// 不是一回事；R191 按原生判据换成这一位（默认 <c>false</c> = 「对象存在且旗为 0」），门因此
    /// 回到原生的位置。</para>
    ///
    /// <para>⚠ 仍未建模的部分：那个 72 B 事务对象本身（构造于 <c>sub_1403B8790</c>、源表 <c>a3+600</c>，
    /// 见手册 §五之补二）以及它<b>何时被置 1</b>（角色还原事务的生命周期）。在两者落地之前，
    /// 本位置只作「无在途还原事务」的默认值，**不伪造在任何真实流程里被置 1**。</para>
    /// </summary>
    internal bool RestoreTransactionInFlight { get; set; }

    /// <summary>
    /// ★ 2026-10-25 换服轮：JoinServer 账号身份（<b>AccountIndex</b>，= JS 记录 <c>+0x40</c>）——
    /// 对应原版会话对象 <c>obj+8</c>。原版只在 <b>0x04 重连应答</b>采纳（<c>sub_1403A2F40</c>
    /// 的 <c>*(qword*)(obj+8) = *(qword*)(reply+80)</c>）。本仓还在已匹配的 0x40 restore 成功应答采纳 [24..31]（JS BuildRestoreResponse 的 AccountIndex）；普通登录不采纳该窗口。
    /// 此后的 0x02/0x03/0x05 请求 <c>+24</c>、强踢/清扫推送的对拍都读它。
    /// <c>-1</c> = 未采纳（原生 <c>obj+8 == -1</c> 时各校验跳过身份栏）。
    /// </summary>
    internal long JoinAccountIndex { get; set; } = -1;

    /// <summary>
    /// ★ 2026-11-05 <c>F3/30</c> 前置：选角回包里 DS 分配的 <b>CharacterIndex</b>
    /// （9152B 回包 <c>[9144..9151]</c>），对应原版 <c>obj+16</c>。
    /// <para>原版 <c>sub_14041EC70</c> 把它写进选项存档帧 <c>[72..79]</c>；本仓此前只在方法内
    /// 就地读、不留会话级副本 ⇒ 客户端进图后发 0x30 时取不到角色键。值 <c>-1</c> = 未选角/被 DS 判无效。</para>
    /// </summary>
    internal long CharacterIndex { get; set; } = -1;

    /// <summary>
    /// ★ 换服鉴权在途计数 —— 原版会话 <c>+0x1C</c>：<c>sub_14041CC00</c>（0xB1）发 0x04 前判
    /// 非零即静默（防重发），发后置 1；<c>sub_1403A2F40</c>（0x04 应答）先递减，递减前为 0
    /// ⇒ 未发起过就收到了应答 ⇒ CloseClient。
    /// </summary>
    internal int MapMoveAuthWindow { get; set; }

    /// <summary>★ 换服鉴权尝试计数 —— 原版会话 <c>+0x1D</c>；0x04 失败应答超 2 次时客户端结果码改 8。</summary>
    internal int MapMoveAuthAttempts { get; set; }

    /// <summary>
    /// ★ 换服鉴权已发标志 —— 原版会话 <c>+0xD69</c>（0xB1 handler 置 1；走路 handler 与
    /// 0x04 应答处理都以它为门）。为 0 时收到 0x04 应答 ⇒ CloseClient（原 <c>sub_1403A2F40</c> line 0x11D）。
    /// </summary>
    internal bool MapMoveAuthSent { get; set; }

    /// <summary>
    /// ★ 换服离场标志 —— 原版会话 <c>+0xD68</c>（源服 0x03 应答成功支置 1 + <c>+0xD6C</c> 记 tick）。
    /// 置位后本会话即将迁出：拆除路径照发 0x02（JS 侧 30s move 窗口会拒绝、记录保留给目标服 0x04）。
    /// </summary>
    internal bool MapMoveDeparting { get; set; }
    internal ushort? MapMoveTargetServer { get; set; }
    internal long MapMoveDeadline { get; set; }
    internal (ushort Map, byte X, byte Y)? MapMoveArrival { get; set; }
    internal string? MapMoveCharacterName { get; set; }

    /// <summary>
    /// 角色属性（选中角色后由 DS 选角回包装载）—— 对应原版会话对象的属性区。
    /// 洗点 / 加点链路都读写它。未选角时为 <c>null</c>。
    /// </summary>
    public CharacterAttributes? Attributes { get; set; }

    /// <summary>
    /// 金币 —— 对应原版 <c>sess+216</c>（qword；691 条属性表 <c>Money@216 I64</c>）。
    /// 原版装载器 <c>sub_140405210</c>（第 344 行）从 DS 选角回包 <c>*(u32*)(raw + 60)</c> 装载。
    /// ★ 2026-11-01 R143：原码洗点判扣的「额度」= <c>*((_QWORD*)p+27)</c> = 字节 <c>+216</c> ⇒ **就是本槽**；
    ///   此前本仓另设的同址影子 <c>AvailableQuota</c> 已删（同址双记账 ⇒ 金币永不减）。
    /// 封顶 2,000,000,000 在<b>每个</b>改动点实施（原版各写点各自判顶）。
    /// ★ 2026-10-31 修 A16：setter 同步写 <see cref="Attributes"/>.Money —— 原版只有 sess+216
    /// 一份真值，本仓拆成两份后商店/金币袋只写其中一份，回帧读另一份会读到旧值。
    /// </summary>
    public long Money
    {
        get => _money;
        set
        {
            _money = value;
            if (Attributes is { } attributes)
            {
                attributes.Money = value;
            }
        }
    }

    private long _money;

    /// <summary>
    /// 背包账本 —— 原版 <c>sess+1176</c> 起 **239 槽 × 312B**。
    /// 由选角回程从 DS 9152B 回包装载（原版装载器 <c>sub_140405210</c>）。
    /// 未选角时为 <c>null</c>。见 <see cref="InventoryLedger"/> 与
    /// <c>docs/背包槽312B权威布局_2026-09-18.md</c>。
    /// </summary>
    public ItemSlot[]? Inventory { get; set; }

    /// <summary>
    /// 收藏传送点表 —— 原版 <c>obj+4352</c> 指向的<b>5 槽 × 4B</b>（<c>{门号, 传送点行号}</c>，
    /// 空槽 = −1）。写者是 <c>0x59/04</c>（<see cref="FavoriteWarpProtocol"/>）；本仓按会话持有，
    /// 与对象同寿命（原版是对象上的一次性分配，空指针才打错误串 —— 本仓不会为 null）。
    /// </summary>
    public FavoriteWarpProtocol.FavoriteWarpList FavoriteWarpList { get; } = new();

    /// <summary>
    /// 最近一次成功算出的<b>支持型技能记录</b>（原版效果表 <c>obj+1960</c> 那一行的已知三项）。
    /// ★ 只存储、<b>不应用</b> —— 伤害侧/属性侧/帧侧都还没接，口径见 <see cref="SupportSkillBuff"/>。
    /// </summary>
    public SupportSkillBuff? ActiveSupportBuff { get; set; }

    /// <summary>
    /// ★ 四件前置② —— 激活物品三元组（原版 <c>+1348..+1363</c>：三组 itemID + 来源背包槽号 + 组号）。
    /// 扣背包槽时<b>第一件事</b>是三组引用比对（原版 <c>sub_140391CB0</c> 开头）。
    /// ⚠ 偏移绑对象：同段偏移在 CBossFightSystem / PersonalShopReqDB 上是别的字段，
    /// 本属性只表达会话视角 —— 见 <c>docs/会话引用三元组_1360_取证_2026-09-20.md</c> §二。
    /// </summary>
    public ActiveSummonSlots SummonRefs { get; } = new();

    /// <summary>
    /// ★ 会话 effect 实例数组 —— 原版 <c>*(sess+1960)</c>（56 槽 × 40B）与
    /// <c>*(sess+1968)</c>（500 项 × 3B 反查表）。CG <c>BF 20</c> 效果开关路（归宿④）的
    /// 挂载/摘除点。⚠ 原版这两个数组由<b>外部对象持有、会话初始化时拷指针</b>
    /// （<c>sub_1403B7EF0</c>），托管版改为每会话新建 ⇒ 跨连接存活语义有差异，
    /// 见 <see cref="EffectInstances"/> 类文档差异①。
    /// </summary>
    public EffectInstances Effects { get; } = new();

    /// <summary>
    /// ★ <c>sess+358</c>(u16)玩家地图号 —— 0x23 落地选 <see cref="MapGroundItems"/> 桶的键。
    /// 原版装载器 <c>sub_140405210</c>（第 475 行）从 DS 回包 <c>[6338..6339]</c> 装载。
    /// 存于 <see cref="CharacterAttributes.MapNumber"/>，由选角回程写者收口。
    /// </summary>
    public int MapNumber
    {
        get => Attributes?.MapNumber ?? CharacterAttributes.MapNumberUnknown;
        set
        {
            if (Attributes is not null)
            {
                Attributes.MapNumber = value;
            }
        }
    }

    /// <summary>
    /// ★ 背包网格(原版 <c>sess+1184</c> 指针 → 8 列占用字节数组,0xFF=空)。
    /// ⚠ 装载期网格重建(DS 回包已有物品如何占格)<b>未取证</b> ⇒ 当前装载后全空,
    /// 与背包账本可能不一致 —— 0x22 入包接线前的强制前置(入包网格取证档 §五)。
    /// </summary>
    public InventoryGrid Grid { get; } = new();

    /// <summary>★ 扩展等级(原版 <c>sess+2000</c>,BYTE;行数映射 8/12/16/20/24)。
    /// 原版装载器 <c>sub_140405210</c>（第 2235 行）从 DS 回包 <c>raw[7420]</c> (ExtInventory) 装载。</summary>
    public int InventoryLevel { get; set; }

    /// <summary>
    /// ★ 第一百零七轮续六：任务进度表（原版 <c>sess+1904</c> 指针指向的 8 B/条数组，
    /// 索引 = 124 B 需求记录的 <c>Number</c> 列）—— 三处消费者见 <see cref="QuestProgressTable"/> 类注释。
    /// </summary>
    public QuestProgressTable QuestProgress { get; } = new();

    // ================================================================
    //  会话状态机 v2 骨架(2026-09-18)—— 对齐原版生命周期字段,
    //  差距登记见 docs/会话状态机_2026-09-18.md §六。
    // ================================================================

    /// <summary>会话状态 —— 原版 <c>+24</c>。转换:accept→Connected、JG 登录成功→LoggedIn、
    /// 选角回包装载→InGame、回收→Empty(接线在 <see cref="GameServerHost"/>)。</summary>
    public SessionState State { get; set; } = SessionState.Connected;

    /// <summary>会话类型 —— 原版 <c>+0x80</c>(1=玩家/6=Bot);选角装载完成时置 <see cref="SessionType.Player"/>。</summary>
    public SessionType Type { get; set; } = SessionType.None;

    /// <summary>地图切换待处理计数 —— 原版 <c>+28</c>(byte;JG MoveAuth 递减,0 下溢即断链)。</summary>
    public byte MapPendingCount { get; set; }

    /// <summary>关链前置符号 —— 原版 <c>+30</c>(有符号字节;五重门第 ④ 关要求 ≤0)。</summary>
    public sbyte ClosePendingSign { get; set; }

    /// <summary>功能位闸 —— 原版 <c>+76</c>(dword 位标志族,配合全局开关 dword_1444D4738/4858)。</summary>
    public uint FeatureFlags { get; set; }

    /// <summary>角色名已绑定 —— 原版 <c>+142</c>(0 = 尚未绑定;选角成功置位)。</summary>
    public bool CharNameBound { get; set; }

    /// <summary>CharacterGameCloseSet 触发标志 —— 原版 <c>+2236</c>。</summary>
    public bool CloseSetFlag { get; set; }

    /// <summary>
    /// 关链倒计时判据 —— 原生 <c>gObjSecondProc</c>（<c>sub_1404AF910:150..156</c>）：
    /// <c>ClosingGuard == 1</c> 且 <c>GetTickCount() - CloseTick &gt; 0x7530</c>（30s）即 CloseClient。
    /// 32 位无符号差值，回绕按原版。
    /// </summary>
    public static bool IsCloseTimeout(uint nowMs, uint closeTickMs) =>
        unchecked(nowMs - closeTickMs) > 30_000u;

    /// <summary>退出中防重入 —— 原版 <c>+3432</c>(byte;五重门第 ⑤ 关要求 ==0)。</summary>
    public bool ClosingGuard { get; set; }

    /// <summary>关链时间戳 —— 原版 <c>+3436</c>(GetTickCount)。</summary>
    public uint CloseTick { get; set; }

    /// <summary>
    /// 死亡待复活标记 —— 原版 <c>+562</c>(char；属性表名 <c>DieRegen</c>，见
    /// <see cref="GameObjectProperties"/>)。<c>0x22</c> 的第一道业务门：
    /// 非 0 ⇒ 拒拾取并发 22 B 拒帧（<c>sub_140395E60</c> #1，S21 新增）。
    /// ★ 2026-10-27（A-N1/A-N3）：**写者已接** —— <c>GameServerHost.ApplyMonsterAttack</c> 的玩家死亡支
    /// 按原版 <c>sub_140409170:993-1005</c> 五连写时同步置 1（原版 <c>obj+562</c> 是唯一存储，我方拆成
    /// 「GameObject 影子 + 本属性」两份 ⇒ 必须同写，否则两边各读各的）。
    /// 复活支尚未建模 ⇒ 目前只置位不清位，见缺口 A-N1③。
    /// </summary>
    public byte DieRegen { get; set; }

    /// <summary>
    /// Interface 状态字 —— 原版 <c>+1164</c>(u32)。<c>&amp;3</c> = use，<c>((u16)&gt;&gt;6)</c> = type，
    /// type 的放行值是 <b>3</b>。<c>0x22</c> 第二道业务门（S21 新增）：
    /// 见 <see cref="ItemGetGuards"/>。⚠ 位段语义仅由日志串
    /// <c>[ItemGet][Reject] … Interface.use=%d Interface.type=%d</c> 反推，未做结构体取证。
    /// ★ 2026-10-27：<b>写者已接</b> —— 交易五码按原版三段式写 type=1
    /// （<c>word &amp; 0xFFFFFFFC | 1</c> → <c>&amp; 0xFFFF003F | 0x40</c> → <c>&amp; 0xFFFFFFC3 | state&lt;&lt;2</c>）；
    /// 仓库/合成容器的 type 6/7 仍无写者（0x81/82/83 未建模）。
    /// </summary>
    public uint InterfaceWord { get; set; }

    /// <summary>
    /// 决斗观战者标记 —— 原版 <c>sub_14034FC50(player)</c> 的判定结果（查一张全局观战槽表）。
    /// <c>0x22</c> 第三道业务门（S21 新增）：观战者不得拾取，发 22 B 拒帧。
    /// 本版无决斗/观战子系统 ⇒ 恒 false，登记为缺口（见取证档 §六）。
    /// </summary>
    public bool IsDuelSpectator { get; set; }

    // ================================================================
    //  交易窗状态族（原版 +792 / +1164 / +1208 / +1212 / +2208）
    //  ★ 2026-10-27：0x36/37/3A/3C/3D 实装轮建。字段与原版偏移一一对应，
    //    并经 GameObjectStorage 镜像暴露给属性表（TargetTradeNumber/TradeMoney/TradeOk/TradeOkTime）。
    // ================================================================

    /// <summary>
    /// 交易伙伴索引 —— 原版 <c>+792</c>（属性表 <c>TargetTradeNumber</c>）。<c>-1</c> = 无交易。
    /// 一手：<c>sub_1404E8D00</c> 成功支对自己与对方各写一次伙伴索引；
    /// <c>sub_1404EB2B0</c> 收尾写 <c>-1</c>。
    /// </summary>
    internal int TradePartnerIndex { get; set; } = -1;

    /// <summary>
    /// 本方交易金额 —— 原版 <c>+1208</c>（属性表 <c>TradeMoney</c>）。
    /// 0x3A 设定时<b>先从钱包扣除</b>（<c>sub_14041FAD0(money - amount)</c>）；
    /// 成交时加到对方钱包；取消/掉线时退回本方。
    /// </summary>
    internal uint TradeMoneyAmount { get; set; }

    /// <summary>
    /// 本方确认位 —— 原版 <c>+1212</c>（属性表 <c>TradeOk</c>）。
    /// 0x3C 置位/清位；金额变更与取消时清零。
    /// </summary>
    internal bool TradeOk { get; set; }

    /// <summary>
    /// 交易状态时间戳 —— 原版 <c>+2208</c>（属性表 <c>TradeOkTime</c>，GetTickCount 基准）。
    /// 0x3C 的 <c>GetTickCount() - TradeOkTime &gt;= 6000</c> 是成交确认门。
    /// </summary>
    internal uint TradeTime { get; set; }

    /// <summary>
    /// 最后一次心跳活跃 tick —— 原版 <c>+92</c>(ConnectTickCount，u32/GetTickCount 基准；
    /// <c>sub_14041BF40</c> 心跳 handler 末尾 <c>v4[23] = GetTickCount()</c> 写)。
    /// ★ 第一百轮补：原版写的是对象表槽（Time_0[slot]），本重写版记在会话上 —— 消费者（活跃踢出循环，
    /// 如有）未来接线时以本字段为源。
    /// </summary>
    public uint LastLiveTickMs { get; set; }

    /// <summary>
    /// 物品族 0x26 Use 受理帧 <c>[4..7]</c>/<c>[16..19]</c> 的源字段 —— 原版 <c>sess+0xFC</c>(f32，
    /// 原版取 <c>(int)*((float *)sess + 63)</c> 截断后写帧)。
    /// 本重写版尚未建模该会话字段，恒 0；保留是为了让帧布局与原版对齐（见 <see cref="ItemFamilyProtocol.BuildUseAccept"/>）。
    /// </summary>
    public float SessFloat0xFC { get; set; }

    /// <summary>
    /// 物品族 0x26 Use 受理帧 <c>[12..15]</c>/<c>[20..23]</c> 的源字段 —— 原版 <c>sess+0x170</c>(i32)。
    /// 同上，本重写版尚未建模，恒 0。
    /// </summary>
    public int SessInt0x170 { get; set; }

    // ================================================================
    //  强化被动树状态族（第四十五轮）—— 原版会话对象 +180/+4372/+4384/+4392/+4394/+4396。
    // ================================================================

    /// <summary>职业号 —— 原版 <c>+180</c>(u16)（0x7E 05 的 Class 源）。
    /// 原版装载器 <c>sub_140405210</c>（第 334 行）从 DS 选角回包 <c>raw[44] >> 4</c> 装载。</summary>
    public ushort SessionClass { get; set; }

    /// <summary>被动树可用点数池 —— 原版 <c>+4372</c>(i32；0x7E 05 成功路径 <c>-= cost</c>)。
    /// 取证证实：原版由 <c>sub_14028F1A0</c> 从 DG 报文 <c>0x0D 0x31</c> (<c>raw+44</c>) 异步装载，
    /// 不在 0x04 选角回包内。选角期间保持 0，待 0x0D 0x31 报文处理路径建立后写入。</summary>
    public int EnhancePassivePoints { get; set; }

    /// <summary>强化/被动树「已装载」一次性门 —— 原版 <c>obj+4368</c>（<c>p_n26000[1092]</c>）。
    /// <para><c>sub_14028F1A0</c> 置 1 后，<b>后续同帧一律直接返回</b>（点数不刷新、槽不重载）。</para></summary>
    public bool EnhanceSkillTreeLoaded { get; set; }

    /// <summary>
    /// 被动技能槽 —— 原版 <c>*(+4384)</c>：<b>40 槽 × 32B</b>（<c>sub_140465340</c> 上界 40，
    /// 与 <c>+4376</c> 的 120 槽强化数组是两个数组）。
    /// 初始化为标记 <c>0xFFFF</c>（与 <see cref="GameObject"/> 的槽同款）。
    /// </summary>
    public GameObjectEnhanceSkillSlot[] PassiveSkillSlots { get; } =
        Enumerable.Repeat(0, EnhanceSkillPassiveProtocol.PassiveSlotCount)
            .Select(static _ => new GameObjectEnhanceSkillSlot(
                GameObjectEnhanceSkillSlot.Empty,
                GameObjectEnhanceSkillSlot.Empty,
                GameObjectEnhanceSkillSlot.Empty,
                0,
                GameObjectEnhanceSkillSlot.DefinitionFree))
            .ToArray();

    /// <summary>0x7E 05 成功后的待确认旗 —— 原版 <c>+4392</c>（仅四个特殊技能会置位；07 清）。</summary>
    public bool PassivePendingFlag { get; set; }

    /// <summary>待确认技能号 —— 原版 <c>+4394</c>(u16)。</summary>
    public ushort PassivePendingSkill { get; set; }

    /// <summary>0x7E 05 的 200ms 节流基准 —— 原版 <c>+4396</c>(GetTickCount)。</summary>
    public uint PassiveCooldownTick { get; set; }

    /// <summary>
    /// 业务面准入 —— 复刻原版共享守卫助手 <c>sub_1404A8D10</c> 的五重门
    /// (会话号边界第 ① 关由会话表存在性保证,此处实现 ②③④⑤):
    /// <code>
    /// idx &lt;= 0x658F  &amp;&amp;  *(int*)(sess+24) == 3   &amp;&amp;  (u16)(sess+0x80) ∈ {1,6}
    ///                &amp;&amp;  (sbyte)(sess+30) &lt;= 0    &amp;&amp;  *(byte*)(sess+3432) == 0
    /// </code>
    /// </summary>
    public bool CanActInGame() =>
        State == SessionState.InGame
        && (Type == SessionType.Player || Type == SessionType.Bot)
        && ClosePendingSign <= 0
        && !ClosingGuard && !MapMoveDeparting && !MapMoveTargetServer.HasValue
        // ★ 2026-10-27（A-N1⑤）：死亡门。原版 CanActInGame（sub_1404A8D10）的五道门里本就没有死亡项，
        //   但原版各业务 handler 另有一层 DieRegen 判定；我方此前两层都没有 ⇒ 死者可继续走路、继续拾取。
        //   这里按「死者不可行动」收口：DieRegen != 0 ⇒ 不可行动，直到复活支清位（复活尚未建模）。
        && DieRegen == 0;

    // ---- 公会簇状态（2026-09-29 公会簇二批建模；原版偏移语义见 GuildProtocol 类注释）----

    /// <summary>原版 +700：公会对象句柄。本重写版尚无公会对象生命周期（由 DS '0x38' 回包置位）
    /// ⇒ 恒 null —— 世界同态：无人有公会。</summary>
    public object? GuildHandle { get; set; }

    /// <summary>原版 +1164：公会状态字（高 10 位 = 状态类 0x100 入会待定 / 0x140 会长提问 /
    /// 0x380 联盟战；低 2 位 = 忙标志）。本重写版无公会 ⇒ 恒 0。</summary>
    public int GuildStateWord { get; set; }

    /// <summary>原版 +1368 bit0：允许入会邀请旗（★ 2026-10-27：0x36 交易请求也查同一位
    /// —— <c>sub_1404E8D00</c> 的 <c>(*(DWORD*)(target+1368) &amp; 1) == 0 ⇒ 拒</c>，
    /// 故本属性同时是「接受请求」总开关）。⚠ 默认 true 系未证假设 —— 原版值来自角色
    /// DB，需 DS schema 或 L6 佐证（公会簇二批挂账，见取证档）。</summary>
    public bool AcceptGuildRequests { get; set; } = true;

    /// <summary>★ 刀 1B：硬件 ID（原版 <c>sess+3778</c>，由 <c>F3 FF</c> 上报写入；登录前置 <c>+3852</c>）。</summary>
    public string? HardwareId { get; set; }

    /// <summary>
    /// 下行一帧。
    /// <paramref name="marker"/>：<c>0xC1</c>（缺省）= 裸 C1；<c>0xC3/0xC4</c> = 取 <c>frame[2..]</c>
    /// 套 DESX 信封再发（个人商店族 0x7C 的客户端下行就是这个形态，见 `gs_frame_sweep.tsv` 的
    /// <c>C4 00 46 7C</c> 一族）。入参恒为 **C1 形态**（[2]=head、[3]=sub）。
    /// ★ 2026-10-27：<b>marker 缺省时按帧首字节自推断</b> —— <c>frame[0] ∈ {C3,C4}</c> 且调用方
    /// 未显式指定标记 ⇒ 用 <c>frame[0]</c>。原先全仓 C3 帧（0x22 Get / 0x24 Move / 角色选角 /
    /// 交易通知）都走缺省 C1 ⇒ 生产线路把 C3 帧原样发出、客户端按 DESX 解会失败；本轮收口。
    /// 显式 marker（如 0x7C 的 C4）优先，不被推断覆盖。
    /// </summary>
    public async Task SendAsync(byte[] frame, CancellationToken cancellationToken, byte marker = 0xC1)
    {
        byte wireMarker = ResolveWireMarker(frame, marker);
        // ★ 高/中危报告 —— 2026-11-03（原登记 ClientListener.cs:689）：Dispose 与在途 SendAsync 的竞态。
        //   会话拆链（ReleaseSlot → Dispose）与另一线程的广播/回帧并发时，原先 WaitAsync 会在
        //   _sendLock.Dispose() 之后抛 ObjectDisposedException，或 finally 的 Release 抛 ODE 并
        //   覆盖原始异常。旧季 CloseClient/Disconnect 在临界区内同步完成发送与拆链（S12 giocp.cpp:693、
        //   S13 SocketManager.cpp:418-528），没有这个窗口。此处两侧都收口：已拆会话静默丢弃，
        //   信号量已释放时不再上抛。
        if (Volatile.Read(ref _sendLockClosed) != 0)
        {
            return;
        }

        try
        {
            await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            // ★ 刀 1A-2：下行编码（C1/C2 只过仿射；C3/C4 先套信封）—— 计数器在锁内递增。
            byte[] wire = UseTransportCipher ? Cipher.EncodeOutboundFrame(frame, wireMarker) : frame;
            NetworkStream stream = Client.GetStream();
            await stream.WriteAsync(wire, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                _sendLock.Release();
            }
            catch (ObjectDisposedException)
            {
                // 拆链已释放信号量：本次发送的收尾不得盖掉调用方原始异常。
            }
        }
    }

    /// <summary>下行标记推断：显式 C3/C4 优先；否则帧首字节是 C3/C4 ⇒ 跟帧首。</summary>
    internal static byte ResolveWireMarker(ReadOnlySpan<byte> frame, byte marker) =>
        marker == 0xC1 && frame.Length >= 1 && frame[0] is 0xC3 or 0xC4 ? frame[0] : marker;

    /// <summary>0 = 信号量可用；1 = 已拆链（Dispose 已接管）。</summary>
    private int _sendLockClosed;

    public void Dispose()
    {
        // ★ 高/中危报告 —— 2026-11-03（原登记 ClientListener.cs:689）：
        //   先关 socket 唤醒在途 WriteAsync，再**排在在途发送之后**释放信号量（旧季在同一临界区
        //   内同步完成发送与拆链）。1s 上界只为防「信号量永久被占」把 Dispose 拖死；超时后照样释放，
        //   迟到者的 Release 由 SendAsync 的 try/catch 吞掉。
        Client.Dispose();
        if (Interlocked.Exchange(ref _sendLockClosed, 1) != 0)
        {
            return;
        }

        try
        {
            _sendLock.Wait(TimeSpan.FromSeconds(1));
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        _sendLock.Dispose();
    }
}
