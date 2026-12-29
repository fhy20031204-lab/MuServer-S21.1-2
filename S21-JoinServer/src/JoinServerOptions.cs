using System.Globalization;

namespace MuServer.JoinServer;

/// <summary>
/// One row of the native head-0x03 rate limiter's three parallel tables
/// (<c>DAT_1402f7e68</c> / <c>DAT_1402f7e70</c> / <c>DAT_1402f7e78</c>,
/// <c>recovered.c:8408-8423</c>).
/// <para>
/// The native indexes all three by <c>req[0x35] * 4</c> (a per-request "level"
/// byte) and gates on <c>req[0x34] == 1</c>:
/// </para>
/// <code>
/// count   = record+0xDC      windowStart = record+0xD8 (GetTickCount)
/// elapsed = GetTickCount() - windowStart
/// if (MaxCount &lt;= count &amp;&amp; elapsed &lt; WindowSeconds*1000)  -> status 55,
///                                                           [68..72) = remaining s
/// compensated = (MaxCount &lt;= count) ? 0 : count // accepted past-window path
/// count'  = (elapsed &lt; ResetMilliseconds) ? 0 : compensated + 1
/// windowStart' = GetTickCount()
/// </code>
/// <para>
/// <b>EVIDENCE GAP §九 甲档 6</b>: the real table values were never exported from
/// the dump, so every index defaults to the all-zero row, which — per the
/// arithmetic above — never rate-limits (the 55 branch needs
/// <c>elapsed &lt; 0</c>). That is the honest at-rest behaviour, not a claim that
/// the original does not limit.
/// </para>
/// </summary>
internal readonly record struct ConnectSwitchRateLimit(
    int WindowSeconds,
    int MaxCount,
    int ResetMilliseconds)
{
    public static readonly ConnectSwitchRateLimit Disabled = new(0, 0, 0);

    public int WindowMilliseconds => WindowSeconds * 1000;
}

/// <summary>
/// The 256-entry replacement of the three native limiter tables, keyed by the
/// request byte <c>+0x35</c>.
/// <para>
/// <b>2026-10-24, evidence batch ①</b> (report
/// <c>22-JoinServer-证据缺口补证方案与首批结果-2026-10-24.md</c> §2.2): the three
/// tables are <b>not</b> hard-coded constants — they are <b>ini keys, two levels
/// each</b>, recovered from the loader's string cluster at
/// <c>unpacked_JoinServer.exe 0x22680-0x227e8</c>:
/// </para>
/// <code>
/// MaxSwitchServerTimeCheck_0 / _1  -> DAT_1402f7e68 (window, seconds)
/// MaxSwitchCount_0 / _1            -> DAT_1402f7e70 (max count inside the window)
/// PenaltyTime_0 / _1               -> DAT_1402f7e78 (reset / penalty, milliseconds)
/// </code>
/// <para>
/// The native index is therefore 0 or 1, not 0..255. The compact
/// <c>ConnectSwitchRateLimits</c> spec (<c>index:windowSeconds:maxCount:resetMs</c>)
/// is still accepted and wins over the native keys when it configures a row.
/// </para>
/// </summary>
internal sealed class ConnectSwitchRateTable
{
    private const int Levels = 256;

    private readonly ConnectSwitchRateLimit[] _rows = new ConnectSwitchRateLimit[Levels];
    private readonly bool _anyConfigured;

    public ConnectSwitchRateTable(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return;
        }

        foreach (string raw in spec.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = raw.Split(':');
            if (parts.Length != 4 ||
                !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ||
                index < 0 || index >= Levels ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int windowSeconds) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxCount) ||
                !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int resetMilliseconds))
            {
                continue;
            }

            _rows[index] = new ConnectSwitchRateLimit(
                Math.Max(0, windowSeconds),
                Math.Max(0, maxCount),
                Math.Max(0, resetMilliseconds));
            _anyConfigured = true;
        }
    }

    private ConnectSwitchRateTable(ConnectSwitchRateLimit[] rows, bool anyConfigured)
    {
        _rows = rows;
        _anyConfigured = anyConfigured;
    }

    /// <summary>
    /// Builds the table from the six native ini keys
    /// (<c>MaxSwitchServerTimeCheck_N</c> / <c>MaxSwitchCount_N</c> / <c>PenaltyTime_N</c>,
    /// N ∈ {0,1}). Any key that is absent leaves its column at 0, which — per the
    /// native arithmetic — never trips the limit.
    /// <para>
    /// <b>Unit mapping is pinned by a live A/B on 2026-11-05</b> (native answers head 0x03
    /// with status 55 and a remaining-seconds field; the same ini on the rewrite answered the
    /// same 55 but reported 28 where the native reported 4998). In
    /// <c>sub_14000C710</c> the three globals sit at <c>DAT_1402f7e68/70/78</c> and are used
    /// as: 55-gate <c>elapsed &lt; PenaltyTime[level] * 1000</c> (so <b>PenaltyTime is in
    /// seconds</b> and IS the retry window), threshold <c>MaxSwitchCount[level] &lt;= count</c>,
    /// and the reset test <c>elapsed &lt; MaxSwitchServerTimeCheck[level]</c> compared against
    /// a raw tick difference (so <b>MaxSwitchServerTimeCheck is already milliseconds</b>).
    /// The earlier revision had those two keys swapped.
    /// </para>
    /// </summary>
    public static ConnectSwitchRateTable FromNativeKeys(Func<string, int> getInt)
    {
        ArgumentNullException.ThrowIfNull(getInt);
        var rows = new ConnectSwitchRateLimit[Levels];
        bool any = false;
        for (int level = 0; level < 2; level++)
        {
            int windowSeconds = Math.Max(0, getInt($"PenaltyTime_{level}"));
            int maxCount = Math.Max(0, getInt($"MaxSwitchCount_{level}"));
            int resetMilliseconds = Math.Max(0, getInt($"MaxSwitchServerTimeCheck_{level}"));
            if (windowSeconds == 0 && maxCount == 0 && resetMilliseconds == 0)
            {
                continue;
            }

            rows[level] = new ConnectSwitchRateLimit(windowSeconds, maxCount, resetMilliseconds);
            any = true;
        }

        return new ConnectSwitchRateTable(rows, any);
    }

    /// <summary>
    /// Overlays <paramref name="overrideTable"/> rows on top of this table: the
    /// compact <c>ConnectSwitchRateLimits</c> spec has the last word when it
    /// configures a level.
    /// </summary>
    public ConnectSwitchRateTable WithOverrides(ConnectSwitchRateTable overrideTable)
    {
        ArgumentNullException.ThrowIfNull(overrideTable);
        if (!overrideTable.AnyConfigured)
        {
            return this;
        }

        var rows = (ConnectSwitchRateLimit[])_rows.Clone();
        bool any = _anyConfigured;
        for (int index = 0; index < Levels; index++)
        {
            if (overrideTable._rows[index] != ConnectSwitchRateLimit.Disabled)
            {
                rows[index] = overrideTable._rows[index];
                any = true;
            }
        }

        return new ConnectSwitchRateTable(rows, any);
    }

    /// <summary>True when the ini configured at least one row.</summary>
    public bool AnyConfigured => _anyConfigured;

    public ConnectSwitchRateLimit this[byte index] => _rows[index];

    /// <summary>
    /// Result of evaluating one gated request.
    /// </summary>
    /// <param name="Limited">True = answer status 55.</param>
    /// <param name="RemainingSeconds">Value for response <c>[68..72)</c> on the 55 branch.</param>
    /// <param name="NextCount">Counter value the record must store.</param>
    /// <param name="NextWindowStart">Window-start tick the record must store.</param>
    public readonly record struct Decision(bool Limited, uint RemainingSeconds, uint NextCount, uint NextWindowStart);
}

internal sealed record JoinServerOptions
{
    public int ListenPort { get; init; } = 55970;

    public string OdbcDsn { get; init; } = "MuOnline";

    public string ConnectServerAddress { get; init; } = "127.0.0.1";

    public int ConnectServerPortUdp { get; init; } = 55557;

    public bool Md5Encryption { get; init; }

    /// <summary>
    /// <b>JS26-10 曾判「零消费者配置键」；2026-11-04 活体采样翻案：</b>
    /// 原版 <c>ChangePersonalCode</c> ini 值落 <c>DAT_1402f7e63</c>（runA=1/runC=6 双轮归因唯一，
    /// <c>.ida-mcp/_js_ini_probe1/</c>），而 <c>C:9209</c> 的 restore 凭证选列读的就是这个字节
    /// （<c>==1 ⇒ memb__pwd</c>，否则 sno__numb）——20 个原生键里没有独立的"RestoreUsesMembPwd"键。
    /// 主侧经 <c>RestoreUsesMembPwd</c> 的缺省回落承接同一语义（见该属性注释）。
    /// </summary>
    public bool ChangePersonalCode { get; init; } = true;

    /// <summary>
    /// Native CMemScript gate for inter-server connections. JS26-05（缺口总账
    /// 2026-10-26 §二）：原版 <c>fnCondition</c> 对该门<b>无条件生效</b>，本布尔被读入后
    /// 仅用于启动横幅与告警 —— 置 0 <b>不会</b>绕过 AllowableIpList 门（fail-closed）。
    /// </summary>
    public bool UseControlIp { get; init; } = true;

    public string AllowableIpListPath { get; init; } = "AllowableIpList.txt";

    public string AllowConnectionListPath { get; init; } = "AllowConectionManagerList.txt";

    public string HardwareIdExceptionListPath { get; init; } = "HardwareIdExceptionList.txt";

    /// <summary>
    /// Size of the inter-server slot table (ini key <c>MaxServers</c> in the
    /// <c>[JoinServerInfo]</c> section).
    /// <para>
    /// REPORT §7.2 (narrowed 2026-10-24): the native 400-slot bound is enforced in
    /// the <b>accept thread, before a connection object is built</b>
    /// (<c>FUN_1400196ec @ C:17994-18035</c> picks a free slot, <c>C:18076</c>
    /// calls <c>closesocket</c> when none is left), not at registration time.
    /// <see cref="JoinServerHost"/> therefore applies it twice: as the accept-time
    /// connection cap (<see cref="MaxConnections"/>) and, as a belt-and-braces
    /// approximation, in <see cref="ServerRegistry.TryRegister"/>.
    /// </para>
    /// </summary>
    public int MaxServers { get; init; } = 400;

    /// <summary>
    /// Hard cap on concurrently accepted TCP connections (native slot table
    /// width; the 401st <c>WSAAccept</c> result is <c>closesocket</c>-ed at
    /// <c>C:18076</c>). Defaults to <see cref="MaxServers"/>.
    /// </summary>
    public int MaxConnections { get; init; } = 400;

    /// <summary>
    /// Native "borrow the stalest slot" rule (<c>C:18005-18011</c>): when every
    /// slot is taken, the accept thread may reclaim a slot whose socket has been
    /// silent for more than 10 s. Only <b>unregistered, never-spoken</b>
    /// connections are reclaimed here — the native happily kills a live silent
    /// peer, which is not worth reproducing.
    /// </summary>
    public int SilentAcceptSlotReclaimSeconds { get; init; } = 10;

    /// <summary>
    /// Reason the ini file exists but could not be read (<c>null</c> when it was
    /// read normally or is absent). Copied from
    /// <see cref="IniDocument.LoadError"/>; the remaining options are the
    /// parser defaults, so startup must continue and only log a warning --
    /// <c>Program.Main</c> is expected to fold this into the same warning path
    /// it uses for a missing ini, before it writes <c>runtime/status.json</c>.
    /// </summary>
    public string? ConfigLoadError { get; init; }

    /// <summary>
    /// Process-wide live-session cap checked by the head-0x40 restore path
    /// (native <c>dword_1402F7DB0</c>, status 25 when
    /// <c>AccountCount &gt;= limit</c>). The protected binary has no write
    /// reference for that global and the ini exposes no key; a live read of the
    /// original process returned <b>9999</b>, which is the default here.
    /// </summary>
    public int MaxAccountCount { get; init; } = 9999;

    /// <summary>
    /// Native <c>byte_1402F7E63</c>: when set, the head-0x40 14-byte field at
    /// response <c>[32..45]</c> comes from <c>memb__pwd</c>; otherwise from
    /// <c>sno__numb</c>. <b>2026-11-04 活体采样订正供值键：</b>该字节的 ini 来源是
    /// <c>ChangePersonalCode</c>（runA=1/runC=6 双轮归因唯一），20 个原生键里没有
    /// 独立的 "RestoreUsesMembPwd" 键——本属性是主侧自造别名，故缺省回落改为跟随
    /// 原生键（发行包 ChangePersonalCode=1 ⇒ memb__pwd，与原版发行形态一致）。
    /// 显式写 RestoreUsesMembPwd=0/1 仍覆盖（运维面保留）。
    /// </summary>
    public bool RestoreUsesMembPwd { get; init; }

    /// <summary>
    /// <b>Capture mode, opt-in (report §二 P0).</b>
    /// <para>
    /// <c>false</c> (production default) = every head is dispatched and
    /// <see cref="Program"/> installs the configured SQL repository. This is the
    /// only mode in which the account chain (0x01 → 0x40 → 0x20 → 0x03/0x04) is
    /// reachable, and it is now the default so a shipped ini can log players in.
    /// </para>
    /// <para>
    /// <c>true</c> = capture/debug mode: no database reads or writes
    /// (<see cref="Program"/> installs <see cref="OfflineAccountRepository"/>)
    /// and only the heads listed in <see cref="CaptureDispatchHeads"/> are
    /// dispatched; every other head is logged as observed. Use it for packet
    /// capture, never for a live service.
    /// </para>
    /// </summary>
    public bool CaptureOnly { get; init; }

    /// <summary>
    /// Heads dispatched while <see cref="CaptureOnly"/> is on (ini key
    /// <c>DispatchHeadsWhileCaptureOnly</c>, hex list, default <c>00,05,20</c>).
    /// Head 0x00 is always dispatched regardless: without the registration frame
    /// there is no server table and no observable behaviour at all.
    /// </summary>
    public HashSet<byte> CaptureDispatchHeads { get; init; } = DefaultCaptureDispatchHeads();

    /// <summary>
    /// Strict native reading of the head-0x01 pre-gate: <c>recovered.c:7790-7794</c>
    /// returns <b>without answering</b> when <c>WZ_StateLoad</c> finds no state
    /// record (<b>EVIDENCE GAP §九 乙档 7 / §六</b>). The 2026-09-16 live A/B against
    /// the original observed a full 80-byte answer for an unknown account, which
    /// contradicts that read, so the default keeps answering (result 2) and this
    /// switch lets a future capture settle it.
    /// <para>
    /// 2026-10-24: both branches are now covered by a bench
    /// (<c>IntegrationSelfTest</c> phase 18 runs a second host with this switch on and
    /// asserts silence), so flipping it is a one-line ini change, not a code change.
    /// </para>
    /// </summary>
    public bool LoginRequiresStateRecord { get; init; }

    /// <summary>
    /// Whether the head-0x01 request byte <c>[0x76]</c> (= the frame's <c>[118]</c>)
    /// is honoured with its native meaning. Default <c>true</c>.
    /// <para>
    /// Native semantics (first-hand disasm 2026-10-31, <c>0x14000b6f1</c>):
    /// <c>cmp byte [r13+76h],0 / jnz</c> — when the byte is set the handler jumps to
    /// the same target as "record not found" (<c>0x14000b6eb</c> → <c>0x14000b983</c>
    /// → <c>jmp 0x148CB827C</c>, the normal-login continuation): the
    /// duplicate-login / force-logout branch is skipped and the login is still
    /// validated and answered. The old "native = silent block" reading
    /// (<c>recovered.c:7791</c>) was a Ghidra artifact rendering that jump as
    /// <c>FUN_148cb827c(); return;</c>.
    /// </para>
    /// <para>
    /// The GameServer side writes the same byte as an MD5-mode stamp
    /// (<c>sub_14041D6A0</c>: <c>frame[118] = (dword_1444D42A8 == 1)</c>; that
    /// global has 97 reads / 0 writes / .data initial 0, so this build always
    /// stamps 0). With the byte set only the duplicate branch is skipped. The
    /// earlier rationale for it — that an MD5 deployment would run the duplicate
    /// branch's <i>plaintext</i> compare against the record's password copy and
    /// therefore could never match — is void: the digest branch re-reads
    /// <c>memb__pwd</c> itself (<c>C:7837-7846</c>, live-proven 2026-11-05) and does
    /// match, so this byte is nothing but the "don't take over an online session"
    /// switch. The two sides stay consistent; the former "open evidence §3.1-3"
    /// conflict is resolved.
    /// </para>
    /// <para>
    /// <c>HonorLoginBlockedFlag = 0</c> ignores the byte (treats it as 0): the
    /// duplicate-login branch runs for every login. Under either setting the
    /// login is always answered — no value of this switch suppresses a reply.
    /// </para>
    /// </summary>
    public bool HonorLoginBlockedFlag { get; init; } = true;

    public bool RecordPackets { get; init; }

    public string CaptureOutputPath { get; init; } = Path.Combine("runtime", "join-capture.json");

    // SQL connectivity (the original resolves these through the ODBC DSN).
    // G13①（2026-11-04，联动台账跨服共用坑①）：缺省端点用 localhost,1433 而不是
    // 127.0.0.1 —— 多实例机器上两者可能不是同一个实例（DS 侧同机实测 127.0.0.1 报
    // 28000/18456|18452 且目标实例错误日志无记录，localhost,1433 直通）。部署前先
    // `sqlcmd -S "<同一串>" -E -Q "SELECT @@VERSION"` 核对打到哪个实例。
    public string DbServer { get; init; } = "localhost,1433";

    public string Database { get; init; } = "MuOnline";

    /// <summary>
    /// 缺省**空**（G13②：双空 ⇒ 集成认证，即原版发行包形态——原版 ini 没有
    /// USER/PASS 键照常真落库）。旧缺省 "sa" 会在既无用户又无口令的 ini 上拼出
    /// "sa+空口令" 的必败 SQL 认证；要 SQL 认证就显式写 DbUser/DbPassword（或
    /// 原生键 JoinServerUSER/JoinServerPASS，或环境变量 MUJS_DB_USER/MUJS_DB_PASSWORD）。
    /// </summary>
    public string DbUser { get; init; } = string.Empty;

    /// <summary>
    /// Credential lives in the deployment ini only — never bake one into source.
    /// Empty means "not configured": the ODBC login fails loudly instead of
    /// silently connecting with a stale password carried over from a build machine.
    /// <para>
    /// 2026-10-24（证据批次①）：原生 ini 的用户名/口令键是 <c>JoinServerUSER</c> /
    /// <c>JoinServerPASS</c>（串表 <c>0x22410</c> / <c>0x22448</c>），不是 <c>DbUser/DbPassword</c>。
    /// 运维直接把原版 ini 搬过来时，旧实现会读到空口令 ⇒ 现在这两个原生键作为回落。
    /// </para>
    /// </summary>
    public string DbPassword { get; init; } = string.Empty;

    /// <summary>
    /// Native ini key <c>CustomerName</c> (string cluster <c>0x222f0</c>). Only feeds
    /// the startup banner (the neighbouring strings are <c>www.MuDevs.com</c>,
    /// <c>PREMIUM</c>, <c>FREE</c>); kept so an operator's ini is fully readable.
    /// <para>JS26-10：横幅键，无行为消费者，勿当"已实装面"引用。</para>
    /// </summary>
    public string CustomerName { get; init; } = string.Empty;

    /// <summary>
    /// Native ini key <c>CustomerHardwareId</c> (<c>0x22328</c>). Banner only.
    /// <para>JS26-10：横幅键，无行为消费者，勿当"已实装面"引用。</para>
    /// </summary>
    public string CustomerHardwareId { get; init; } = string.Empty;

    /// <summary>
    /// Native ini key <c>EuropeLicenseServer</c> (<c>0x22600</c>). The licence server
    /// choice has no recovered consumer in this dump — it is carried so the key is
    /// not silently dropped (report §九 甲档 1).
    /// <para>JS26-10：横幅键，无行为消费者，勿当"已实装面"引用。</para>
    /// </summary>
    public bool EuropeLicenseServer { get; init; }

    /// <summary>
    /// Native ini key <c>NewLicenseServer</c> (<c>0x22640</c>); see above.
    /// <para>JS26-10：横幅键，无行为消费者，勿当"已实装面"引用。</para>
    /// </summary>
    public bool NewLicenseServer { get; init; }

    /// <summary>
    /// Native ini key <c>ConnectServerPort</c> (<c>0x22548</c>) — the <b>second TCP
    /// listener</b> (JS27-01), as opposed to <c>ConnectServerPortUdp</c>.
    /// <para>
    /// 原版实跑（未取证册 A-8，2026-10-26 18:43）：LOG 同秒两行
    /// <c>Server started at port [55970]</c> / <c>[55557]</c>，同一 pid 上两条
    /// <c>0.0.0.0</c> 监听，两个端口都走同一个 <c>sub_140018400(port)</c> 例程。
    /// 因此本键与 <see cref="ListenPort"/> 完全同权：同一条准入门、同一个槽位表、
    /// 同一套派发。0 = 让 OS 分配临时端口（与原版对 <c>bind(…, 0)</c> 同义）。
    /// </para>
    /// </summary>
    public int ConnectServerPort { get; init; } = 55557;

    /// <summary>
    /// F-3（缺口总账 2026-10-26 §四）：三张 CMemScript 名单的 headless 热重载开关
    /// （ini 键 <c>ListHotReload</c>）。原版热重载触发器在 GUI/WndProc 区；headless
    /// 等价物 = FileSystemWatcher 监听三个名单的实际目录（最后一次事件后 500 ms 防抖），原地重载并打
    /// <c>*.txt reloaded</c> 行。0 = 只在启动时装载（可调 <c>ReloadLists()</c>）。
    /// </summary>
    public bool ListHotReload { get; init; } = true;

    /// <summary>
    /// UDP 心跳周期（秒）。
    /// <para>
    /// ⚠ <b>2026-10-24 二次订正</b>（证据批次①，`22-JoinServer-证据缺口补证方案与首批结果-2026-10-24.md` §2.1）：
    /// 总账 §六.2/§八.1 曾据"伪码 dump 里 <c>sendto/SetTimer</c> 0 命中"判定<b>原版没有 UDP 栈</b>。
    /// 脱壳镜像的**导入表**否掉了该结论：<c>ws2_32!sendto</c> 与 <c>user32!SetTimer</c> 都在，
    /// 但 <c>recvfrom</c>/<c>WSASendTo</c> 不在 ⇒ 更可能是「<b>只发不收</b>」的 UDP 心跳。
    /// </para>
    /// <para>
    /// ★ <b>2026-10-27 订正（JS27-02）</b>：周期已由原版实跑坐实 —— 在
    /// <c>127.0.0.1:55557</c> 收 UDP 抓 7 帧，相邻间隔 <b>≈ 1.000 s</b>
    /// （未取证册 A-9）；S21 伪码的
    /// <c>sub_140009880</c> 也把发送放在 <c>WM_TIMER(wParam=100)</c> 分支。
    /// 旧缺省 5 s 是我方按 ConnectServer 在线窗 <c>0x2710 ms</c> 的一半拍的，
    /// 会让对端把 JS 判成慢/掉线 ⇒ 缺省改为 <b>1</b>。
    /// </para>
    /// </summary>
    public int StatusBroadcastSeconds { get; init; } = 1;

    /// <summary>
    /// Legacy single-window head-0x03 rate limit in milliseconds; kept for
    /// deployments that tuned it. Applied only when
    /// <see cref="ConnectSwitchRateLimits"/> configured no row at all: the native
    /// limiter is the three-table form (see
    /// <see cref="ConnectSwitchRateLimit"/>), not a per-connection window, and the
    /// 2026-10-24 fix replaced the single value with it.
    /// 0 = disabled.
    /// </summary>
    public int ConnectShortRateLimitMs { get; init; }

    /// <summary>
    /// The three-table replacement of the native limiter
    /// (<c>DAT_1402f7e68/70/78</c>), built from the native ini keys
    /// <c>MaxSwitchServerTimeCheck_0/1</c>, <c>MaxSwitchCount_0/1</c> and
    /// <c>PenaltyTime_0/1</c>; the compact <c>ConnectSwitchRateLimits</c> spec can
    /// override individual rows.
    /// </summary>
    public ConnectSwitchRateTable ConnectSwitchRates { get; init; } = new(null);

    /// <summary>
    /// Outbound back-pressure bound, in bytes, for one connection. The native
    /// closes the socket and runs the full disconnect chain once its send queue
    /// passes the 128 KB mark (<c>FUN_140018b50 @ C:17832-17857</c>); this rewrite
    /// used to have no bound at all, so a peer that stopped reading could freeze
    /// its read loop and every account it owned (report §三.3 / B-14).
    /// </summary>
    public int MaxPendingOutboundBytes { get; init; } = 0x20000;

    /// <summary>
    /// Per-send timeout; exceeding it is treated exactly like a native non-997
    /// send failure: the socket is closed and the disconnect chain runs.
    /// </summary>
    public int SendTimeoutMilliseconds { get; init; } = 15000;

    public static HashSet<byte> DefaultCaptureDispatchHeads() => [0x00, 0x05, 0x20];

    public static HashSet<byte> ParseHeadList(string? value)
    {
        HashSet<byte> heads = DefaultCaptureDispatchHeads();
        if (string.IsNullOrWhiteSpace(value))
        {
            return heads;
        }

        var parsed = new HashSet<byte>();
        foreach (string raw in value.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string token = raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? raw[2..] : raw;
            if (byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte head))
            {
                parsed.Add(head);
            }
        }

        // Registration can never be filtered out: it is the frame that creates the
        // server table the rest of the dispatcher addresses.
        parsed.Add(0x00);
        return parsed.Count > 0 ? parsed : heads;
    }

    public static JoinServerOptions Load(string configPath)
    {
        IniDocument ini = IniDocument.Load(configPath);
        const string section = "JoinServerInfo";
        int maxServers = Math.Clamp(ini.GetInt32(section, "MaxServers", 400), 1, 4000);
        // JS27-04: a port key outside 0..65535 used to reach IPEndPoint/TcpListener
        // and kill the listener (or the UDP loop) at runtime. Clamp at the boundary,
        // same style as MaxServers; 0 keeps its native meaning (OS-assigned).
        static int Port(IniDocument document, string key, int fallback) =>
            Math.Clamp(document.GetInt32Native(section, key, fallback), 0, 65535);
        // G11/G13（2026-11-04）：部署侧环境变量覆盖，照 DS 的 MUDS_DB_* 形状（MUES_DB_* 为 EXDS）。
        // 优先级：环境变量 > ini > 缺省；空串不算覆盖。口令不 Trim（尾随空格可能是口令的一部分），
        // 其余三项 Trim。口令不落 ini（G11 明文口令债）的部署用 MUJS_DB_PASSWORD 供值。
        static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? string.Empty;
        static string NonEmpty(string preferred, string fallback) => preferred.Length > 0 ? preferred : fallback;
        string dbServerValue = NonEmpty(Env("MUJS_DB_SERVER").Trim(), ini.Get(section, "DbServer", "localhost,1433"));
        string dbUserValue = NonEmpty(Env("MUJS_DB_USER").Trim(),
            ini.Get(section, "DbUser", ini.Get(section, "JoinServerUSER", string.Empty)));
        string dbPasswordValue = Env("MUJS_DB_PASSWORD").Length > 0
            ? Env("MUJS_DB_PASSWORD")
            : ini.Get(section, "DbPassword", ini.Get(section, "JoinServerPASS", string.Empty));
        string dbNameValue = NonEmpty(Env("MUJS_DB_DATABASE").Trim(),
            ini.Get(section, "DbDatabase", ini.Get(section, "JoinServerODBC", "MuOnline")));
        return new JoinServerOptions
        {
            ConfigLoadError = ini.LoadError,
            ListenPort = Port(ini, "JoinServerPort", 55970),
            OdbcDsn = ini.Get(section, "JoinServerODBC", "MuOnline"),
            ConnectServerAddress = ini.Get(section, "ConnectServerAddress", "127.0.0.1"),
            ConnectServerPortUdp = Port(ini, "ConnectServerPortUDP", 55557),
            Md5Encryption = ini.GetInt32Native(section, "MD5Encryption", 0) != 0,
            // Byte-width native field (DAT_1402f7e63): runB 2026-11-05 measured "-7"
            // landing as 0xF9, so the on/off test is the low byte of the native atoi.
            ChangePersonalCode = (ini.GetInt32Native(section, "ChangePersonalCode", 1) & 0xFF) != 0,
            UseControlIp = ini.GetBoolean(section, "UseControlIP", true),
            ListHotReload = ini.GetBoolean(section, "ListHotReload", true),
            AllowableIpListPath = ini.Get(section, "AllowableIpList", "AllowableIpList.txt"),
            AllowConnectionListPath = ini.Get(section, "AllowConectionManagerList", "AllowConectionManagerList.txt"),
            HardwareIdExceptionListPath = ini.Get(section, "HardwareIdExceptionList", "HardwareIdExceptionList.txt"),
            // Native slot table is 400 entries; the 1..4000 clamp only guards
            // against a nonsense ini value (0 would reject every server).
            MaxServers = maxServers,
            MaxConnections = Math.Max(1, ini.GetInt32(section, "MaxConnections", maxServers)),
            SilentAcceptSlotReclaimSeconds = Math.Max(0, ini.GetInt32(section, "SilentAcceptSlotReclaimSeconds", 10)),
            MaxAccountCount = Math.Max(0, ini.GetInt32(section, "MaxAccountCount", 9999)),
            // Native credential-pick byte is ChangePersonalCode→DAT_1402f7e63 (C:9209,
            // live-proven 2026-11-04): fall back to it when the rewrite alias is absent.
            RestoreUsesMembPwd = ini.GetBoolean(section, "RestoreUsesMembPwd",
                (ini.GetInt32Native(section, "ChangePersonalCode", 1) & 0xFF) != 0),
            CaptureOnly = ini.GetBoolean(section, "CaptureOnly", false),
            CaptureDispatchHeads = ParseHeadList(ini.Get(section, "DispatchHeadsWhileCaptureOnly", "00,05,20")),
            LoginRequiresStateRecord = ini.GetBoolean(section, "LoginRequiresStateRecord", false),
            HonorLoginBlockedFlag = ini.GetBoolean(section, "HonorLoginBlockedFlag", true),
            RecordPackets = ini.GetInt32Native(section, "RecordPackets", 0) != 0,
            CaptureOutputPath = ini.Get(section, "CaptureOutputPath", Path.Combine("runtime", "join-capture.json")),
            DbServer = dbServerValue,
            // JS27-06: the native JoinServerODBC key is the DATABASE name
            // (DRIVER=SQL Server;Server=%s;DATABASE=%s;UID=%s;PWD=%s; at C:16830,
            // A-10), not a DSN — and no shipped season uses an ODBC DSN. An
            // operator's original ini therefore only carries JoinServerODBC, so
            // fall back exactly like DbUser/DbPassword below.
            Database = dbNameValue,
            // Native keys first (report 22-*.md §2.2): an operator's original ini only
            // has JoinServerUSER / JoinServerPASS. Empty default ⇒ integrated auth
            // (SqlAccountRepository.BuildConnectionString), the native shipped shape.
            DbUser = dbUserValue,
            DbPassword = dbPasswordValue,
            CustomerName = ini.Get(section, "CustomerName", string.Empty),
            CustomerHardwareId = ini.Get(section, "CustomerHardwareId", string.Empty),
            EuropeLicenseServer = ini.GetBoolean(section, "EuropeLicenseServer", false),
            NewLicenseServer = ini.GetBoolean(section, "NewLicenseServer", false),
            ConnectServerPort = Port(ini, "ConnectServerPort", 55557),
            StatusBroadcastSeconds = Math.Clamp(ini.GetInt32(section, "StatusBroadcastSeconds", 1), 1, 3600),
            ConnectShortRateLimitMs = Math.Max(0, ini.GetInt32(section, "ConnectShortRateLimitMs", 0)),
            // The native limiter reads its three tables from six ini keys
            // (MaxSwitchServerTimeCheck_N / MaxSwitchCount_N / PenaltyTime_N, N ∈ {0,1});
            // the compact spec stays as an override for experiments.
            ConnectSwitchRates = ConnectSwitchRateTable
                .FromNativeKeys(key => ini.GetInt32Native(section, key, 0))
                .WithOverrides(new ConnectSwitchRateTable(ini.Get(section, "ConnectSwitchRateLimits", string.Empty))),
            MaxPendingOutboundBytes = Math.Max(4096, ini.GetInt32(section, "MaxPendingOutboundBytes", 0x20000)),
            SendTimeoutMilliseconds = Math.Max(0, ini.GetInt32(section, "SendTimeoutMilliseconds", 15000)),
        };
    }
}
