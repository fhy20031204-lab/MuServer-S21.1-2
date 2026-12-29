using System.Collections.Concurrent;
using System.Globalization;

namespace MuServer.JoinServer;

/// <summary>
/// <c>AllowableIpList.txt</c> gate for inter-server connections.
/// <para>
/// Native <c>sub_140004110</c> (now <c>FUN_140004110</c>, this dump uses
/// <c>FUN_</c> + lowercase hex) reads CMemScript section 0 into a set and its
/// condition is fail-closed: a missing/empty list rejects every peer.
/// </para>
/// <para>
/// ⚠ 2026-10-24 订正（报告 §7.2 / §六.1）：旧注释引用的
/// "<c>AllowableIpList.txt reloaded</c>" 日志串在整份 20815 行伪码里
/// <b>0 处</b>出现，三张名单的 loader 在 dump 内也<b>0 个调用点</b> ⇒
/// 「原生会 reload 名单」这条结论当时撤回，后续二进制补证已订正（见下）。
/// </para>
/// <para>
/// ⚠ 2026-10-25 二次订正（二进制级复核；首录 = 22-补证档 §2.1，现状总账 §12.1-2b）：上段"0 处出现"只对<b>伪码</b>成立——
/// 脱壳镜像 <c>dump\unpacked_JoinServer.exe</c> 明文含 <c>AllowableIpList.txt reloaded</c> 串
///（同族还有 AllowConectionManagerList / HardwareIdExceptionList 两条 reloaded 串）
/// ⇒ 原版<b>确有</b>热重载路径（触发器落在未恢复的 GUI/WndProc 区，伪码不可见），
/// 「原生会 reload 名单」结论恢复成立。F-3 已通过 Reload 与宿主的文件监听实现
/// headless 等价物；文件事件按配置路径匹配，并在最后一次事件后延迟重载。
/// </para>
/// <para>
/// 另：原生集合的比较器是逐字节字典序（区分大小写，<c>FUN_140004830 @ C:2655-2678</c>），
/// 本实现仍是 <see cref="StringComparer.OrdinalIgnoreCase"/> —— 对纯数字点分 IP
/// 实践等价，含字母的条目才分叉；按 P3 登记为<b>不复刻</b>（报告 §四 A-20）。
/// </para>
/// </summary>
internal sealed class IpAllowList
{
    private readonly object _gate = new();
    private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _allowed.Count;
            }
        }
    }

    /// <summary>
    /// Reason <c>AllowableIpList.txt</c> could not be read (<c>null</c> when it
    /// was read or is absent). Purely diagnostic: the fail-closed rule below is
    /// unchanged, an unreadable list is still an empty list.
    /// </summary>
    public string? ListLoadError { get; private set; }

    public static IpAllowList Load(string path)
    {
        var list = new IpAllowList();
        list.Reload(path);
        return list;
    }

    /// <summary>
    /// F-3 (缺口总账 2026-10-26 §四): headless hot reload. Re-reads the file in
    /// place; the swap is atomic under <see cref="_gate"/>, so a peer racing an
    /// accept either sees the whole old set or the whole new one.
    /// </summary>
    public void Reload(string path)
    {
        AccessListScript script = AccessListScript.Load(path, out string? error);
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (script.TryGetSection(0, out IReadOnlyList<string> section))
        {
            foreach (string address in section)
            {
                if (address.Length > 0)
                {
                    addresses.Add(address);
                }
            }
        }

        lock (_gate)
        {
            _allowed.Clear();
            foreach (string address in addresses)
            {
                _allowed.Add(address);
            }

            ListLoadError = error;
        }
    }

    /// <summary>
    /// Exact, case-insensitive match. Fail-closed: an empty or missing list
    /// denies every address.
    /// </summary>
    public bool IsAllowed(string address)
    {
        lock (_gate)
        {
            return _allowed.Count > 0 && _allowed.Contains(address);
        }
    }
}

internal enum TransitionResult
{
    Added,
    Changed,
    Deleted,
    Rejected,
}

/// <summary>
/// HWID-based concurrent connection limiter (native AllowConectionManager,
/// entries from <c>AllowConectionManagerList.txt</c>).
/// <para>
/// The file is a CMemScript, not a "&lt;hwid&gt; &lt;account&gt; &lt;limit&gt;" table:
/// section 0 holds the global max connections per HWID (native
/// <c>dword_1483257C0</c>, whose only writer in the whole binary is that loader, so a
/// missing file leaves it at 0 and every gated request is refused; the shipped list sets
/// it to 10, and <c>*</c> in that slot means the native <c>-1.0f</c> sentinel = refuse
/// every gated request) and section 1 holds (ServerCode, Type) pairs where
/// 0 = ServerLimit and 1 = FreeServer.
/// <para>
/// ⚠ 2026-10-24 收窄（报告 §7.2）：这个「section 0 / section 1」模型**只对
/// <c>FUN_1400049b0</c> 成立**。<c>FUN_140004110</c>（IP 表）与
/// <c>FUN_140004C40</c>（HWID 例外表）没有段索引概念，是扁平 <c>std::set</c>；
/// 把两段模型外推到那两张表是过度概括。
/// </para>
/// <c>HardwareIdExceptionList.txt</c> supplies HWIDs that count as zero
/// (native <c>sub_140006730</c> short-circuits to 0 for them).
/// </para>
/// <para>
/// Branch-for-branch port of <c>sub_140005070</c>(ADD) / <c>sub_1400060D0</c>(CHANGE) /
/// <c>sub_140005B70</c>(DEL) / <c>sub_140006480</c>(DELS). Three native properties are
/// load-bearing and easy to "fix" by accident: ADD performs <b>no</b> limit check (the
/// caller compares <c>sub_140006730</c> against the max first, and ADD returns void --
/// the limit never travels through it); the per-HWID count is a counter of its own,
/// incremented before the account lookup, so re-adding an account that is already
/// registered raises the count without adding a row; and CHANGE rewrites only the
/// ServerCode of an existing row -- it never inserts and never deletes.
/// </para>
/// <para>
/// Native keys the outer map by the HWID <b>as supplied</b> and uppercases only the
/// account, so the HWID lookups here are ordinal. One lock covers the whole table, as
/// native's single CRITICAL_SECTION does.
/// </para>
/// Head-0x10/0x40/0x03 add/change/delete slots; head 0x02 and the 30-second sweep delete
/// them. Head 0x01/0x04/0x05/0x11/0x20/0x30/0x50 never touch this subsystem.
/// </summary>
internal sealed class AllowConnectionManager
{
    private sealed class HardwareNode
    {
        /// <summary>Native node+0x50. Counts registrations, not account rows.</summary>
        public int ConnectionCount;

        /// <summary>Native inner std::map: uppercased account -&gt; elem+0x60 ServerCode.</summary>
        public readonly Dictionary<string, ushort> Accounts = new(StringComparer.Ordinal);
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, HardwareNode> _byHardwareId = new(StringComparer.Ordinal);
    // JS29-AUD-01: slots the restore path holds between the limit gate and the tail
    // ADD. Native runs the gate and ADD several awaits apart (sub_140006730 vs
    // sub_140005070), so two concurrent restores for one HWID could both pass the
    // gate and both register. A reservation is not a row: it lives only here, is
    // consumed by the same critical section that performs the ADD, and is released
    // when the restore refuses or unwinds. FreeServer targets and exception-list
    // HWIDs never take one (neither is ever capacity-gated -- see TryReserveSlot).
    private readonly Dictionary<string, int> _pendingSlots = new(StringComparer.Ordinal);
    private readonly Dictionary<ushort, int> _serverTypes = new();
    private readonly HardwareIdExceptionList? _exceptions;

    public AllowConnectionManager(int defaultLimit, string listPath, HardwareIdExceptionList? exceptions)
    {
        _exceptions = exceptions;
        // Native dword_1483257C0 is zero-initialised and only the loader writes it.
        MaxHardwareConnections = Math.Max(0, defaultLimit);
        ApplyListFile(listPath);
    }

    /// <summary>
    /// Shared loader for the constructor and <see cref="ReloadLimits"/>: reads the
    /// file and rewrites the limit + server-type table under <see cref="_gate"/>.
    /// </summary>
    private void ApplyListFile(string listPath)
    {
        // Report §四 A-14 / A-18 / A-19: the native reads section 0 as an
        // atof-typed number sequence where the LAST value wins, and section 1 as
        // (server code, type) pairs with the key truncated to 16 bits
        // (`(uVar12 & 0xffff)`, C:2800-2839). Reading them through int.TryParse
        // dropped floats, `*` sentinels and anything above 65535.
        AccessListScript script = AccessListScript.Load(listPath, out string? listError);
        int entryCount = script.EntryCount;
        int limit = MaxHardwareConnections;
        bool limitSeen = false;
        if (script.TryGetSectionNumbers(0, out IReadOnlyList<double> limitValues) && limitValues.Count > 0)
        {
            // C:2790 `DAT_1483257c0 = (int)*(float *)(puVar6 + 0x23)` is an unconditional
            // write, so a negative config (including the `*` sentinel, whose native value
            // is -1.0f) lands in the global instead of being filtered out. A negative
            // limit is not a broken setting: `count < limit` then never holds, which is
            // exactly the fail-closed reading the native ships with.
            limit = (int)limitValues[^1];
            limitSeen = true;
        }

        var serverTypes = new Dictionary<ushort, int>();
        if (script.TryGetSectionNumbers(1, out IReadOnlyList<double> typeValues))
        {
            for (int index = 0; index < typeValues.Count; index += 2)
            {
                // A-18: the native map key is `(int)value & 0xffff` — silent wrap,
                // not a rejection.
                ushort serverCode = unchecked((ushort)((int)typeValues[index] & 0xffff));
                // A-19 ③: C:2801 ignores the second FUN_1400166b0() return value, so a
                // lone trailing token is still inserted — with whatever the value slot
                // holds, and the tokenizer zeroes that slot on every call (C:16507) ⇒ 0.
                int type = index + 1 < typeValues.Count ? (int)typeValues[index + 1] : 0;
                serverTypes[serverCode] = type;
            }
        }

        lock (_gate)
        {
            ListLoadError = listError;
            ListEntryCount = entryCount;
            if (limitSeen)
            {
                MaxHardwareConnections = limit;
            }

            _serverTypes.Clear();
            foreach (KeyValuePair<ushort, int> pair in serverTypes)
            {
                _serverTypes[pair.Key] = pair.Value;
            }
        }
    }

    /// <summary>
    /// F-3 (缺口总账 2026-10-26 §四): headless hot reload of the native GUI's
    /// <c>AllowConectionManagerList.txt reloaded</c> path. Re-reads the limit
    /// (section 0) and the server-type table (section 1); the LIVE hardware
    /// table (<c>_byHardwareId</c>, populated by ADD/CHANGE/DEL) is untouched —
    /// exactly like the native, whose reload rewrites only the loader-owned
    /// globals while the runtime connection table keeps its rows. A section the
    /// reloaded file does not carry leaves its current value alone.
    /// </summary>
    public IReadOnlyList<string> ReloadLimits(string listPath)
    {
        ApplyListFile(listPath);
        lock (_gate)
        {
            string detail = ListLoadError is null ? string.Empty : $" ({ListLoadError})";
            return
            [
                $"[CMemScript] AllowConectionManagerList.txt reloaded: entries={ListEntryCount} " +
                $"hwid-limit={MaxHardwareConnections} server-types={_serverTypes.Count}{detail}",
            ];
        }
    }

    /// <summary>
    /// Number of value tokens the list file contributed (native: the population of
    /// the loader's containers). Diagnostic only — the host prints it in the
    /// <c>[CMemScript] … entries=</c> startup line and the F-3 hot reload keeps it
    /// in step with the reloaded file.
    /// </summary>
    public int ListEntryCount { get; private set; }

    /// <summary>Number of (server code → type) rows section 1 contributed.</summary>
    public int ServerTypeCount
    {
        get
        {
            lock (_gate)
            {
                return _serverTypes.Count;
            }
        }
    }

    /// <summary>Section 0 of the list file (native <c>dword_1483257C0</c>).</summary>
    public int MaxHardwareConnections { get; private set; }

    /// <summary>
    /// Reason <c>AllowConectionManagerList.txt</c> could not be read (<c>null</c>
    /// when it was read, or when it is absent). Diagnostic only: an unreadable list
    /// behaves exactly like a missing one, i.e. section 0 leaves the per-HWID limit
    /// at 0 and every gated request is refused.
    /// <para>
    /// ⚠ 2026-10-24 订正（报告 §7.2）：旧注释称「缺文件 = 原生的合法配置」——
    /// <b>不成立</b>。三条 loader 的 open 失败支都汇入**不返回的抛出尾**
    /// （<c>FUN_140004110 @ C:2310-2322</c> 等）⇒ 原版缺文件是**起不来**；
    /// 主侧降级为空表是**工程决策**，不得再标成「与原版同向」。
    /// </para>
    /// </summary>
    public string? ListLoadError { get; private set; }

    /// <summary>
    /// Server type from section 1: 0 = ServerLimit, 1 = FreeServer. An
    /// unconfigured code is treated as ServerLimit, matching the native's
    /// "not found -&gt; 0" lookup.
    /// <para>
    /// Callers that already hold <see cref="_gate"/> must use
    /// <see cref="ServerTypeNoLock"/>; this overload exists for the historical
    /// external call sites that read the type before entering the table lock.
    /// </para>
    /// </summary>
    public int ServerType(ushort serverCode) => ServerTypeNoLock(serverCode);

    private int ServerTypeNoLock(ushort serverCode) =>
        _serverTypes.TryGetValue(serverCode, out int type) ? type : 0;

    public bool IsHardwareExempt(string hardwareId) => _exceptions?.Contains(hardwareId) == true;

    /// <summary>
    /// Native <c>sub_140006730</c>: the per-HWID counter the limit gate compares against
    /// <c>dword_1483257C0</c>. An HWID on the exception list reads as zero -- it is not
    /// exempted by returning a fixed "allowed", it simply never accumulates. The counter
    /// is not deduplicated by account, which is why <c>ConnectionCount</c> is reported
    /// instead of the row count.
    /// </summary>
    public int CountForLimit(string hardwareId)
    {
        if (IsHardwareExempt(hardwareId))
        {
            return 0;
        }

        lock (_gate)
        {
            return _byHardwareId.TryGetValue(hardwareId, out HardwareNode? node) ? node.ConnectionCount : 0;
        }
    }

    public int ConnectionCount(string hardwareId)
    {
        lock (_gate)
        {
            return _byHardwareId.TryGetValue(hardwareId, out HardwareNode? node) ? node.ConnectionCount : 0;
        }
    }

    public int RegisteredAccounts(string hardwareId)
    {
        lock (_gate)
        {
            return _byHardwareId.TryGetValue(hardwareId, out HardwareNode? node) ? node.Accounts.Count : 0;
        }
    }

    /// <summary>
    /// The caller-side limit gate: native compares <c>sub_140006730(HWID)</c> against
    /// <c>dword_1483257C0</c> before calling ADD, and refuses when the server the request
    /// names is a ServerLimit (type 0, including unconfigured). A FreeServer target is
    /// never capacity-gated. Never mutates the table.
    /// </summary>
    public bool HasRoomFor(string hardwareId, ushort serverCode) =>
        ServerType(serverCode) == 1 || CountForLimit(hardwareId) < MaxHardwareConnections;

    /// <summary>
    /// JS29-AUD-01 (缺口 2026-10-29 复审核验): atomic reservation of one HWID slot
    /// for the head-0x40 restore path. Native compares <c>sub_140006730(HWID)</c>
    /// against <c>dword_1483257C0</c> and runs the tail ADD several awaits later
    /// (<c>JoinServerHost.cs</c> used to check at :1867 and register at :1980), so
    /// two concurrent restores for DIFFERENT accounts sharing one HWID both passed
    /// the gate and both registered — limit 1, counter 2. The reservation claims
    /// the slot <b>before</b> any repository call: the limit read and the pending
    /// bump are one critical section, every later gate observes the in-flight
    /// claim (exactly like the native map row the writer publishes up front), and
    /// the tail ADD consumes the pending slot inside the same critical section
    /// (<see cref="AddReserved"/>).
    /// <para>
    /// Semantics preserved: a FreeServer target is never gated and never reserves
    /// (native ADD silently no-ops for it), an exception-list HWID never
    /// reserves (<c>sub_140006730</c> reads 0 for it, so the gate can never trip),
    /// and an HWID shorter than 4 characters never reserves either (native ADD
    /// silently no-ops on it, so there is no quota a reservation could hold),
    /// while all three still go through the unchanged tail ADD.
    /// </para>
    /// </summary>
    public bool TryReserveSlot(string hardwareId, ushort serverCode, out string? refusal)
    {
        refusal = null;
        lock (_gate)
        {
            if (ServerTypeNoLock(serverCode) == 1 || IsHardwareExempt(hardwareId) || hardwareId.Length < 4)
            {
                return true;
            }

            int reserved = ReservedForLimitNoLock(hardwareId);
            if (reserved >= MaxHardwareConnections)
            {
                refusal = $"hardware id {hardwareId} is at its connection limit ({reserved}/{MaxHardwareConnections})";
                return false;
            }

            _pendingSlots[hardwareId] = _pendingSlots.TryGetValue(hardwareId, out int pending) ? pending + 1 : 1;
            return true;
        }
    }

    /// <summary>Live registrations plus in-flight reservations, under <see cref="_gate"/>.</summary>
    private int ReservedForLimitNoLock(string hardwareId)
    {
        int live = _byHardwareId.TryGetValue(hardwareId, out HardwareNode? node) ? node.ConnectionCount : 0;
        int pending = _pendingSlots.TryGetValue(hardwareId, out int slots) ? slots : 0;
        return IsHardwareExempt(hardwareId) ? 0 : live + pending;
    }

    /// <summary>
    /// Gives up one pending slot reservation: the restore that took it was refused
    /// or unwound before the tail ADD consumed it. Never touches live rows.
    /// </summary>
    public void ReleaseSlot(string hardwareId)
    {
        lock (_gate)
        {
            ReleaseSlotNoLock(hardwareId);
        }
    }

    private void ReleaseSlotNoLock(string hardwareId)
    {
        if (!_pendingSlots.TryGetValue(hardwareId, out int pending))
        {
            return;
        }

        if (pending <= 1)
        {
            _pendingSlots.Remove(hardwareId);
        }
        else
        {
            _pendingSlots[hardwareId] = pending - 1;
        }
    }

    /// <summary>
    /// Diagnostics for the reservation invariant: a restore between the gate and
    /// the tail ADD holds exactly one pending slot here (self-test only).
    /// </summary>
    public int PendingSlotCount(string hardwareId)
    {
        lock (_gate)
        {
            return _pendingSlots.TryGetValue(hardwareId, out int pending) ? pending : 0;
        }
    }

    /// <summary>
    /// Native <c>sub_140005070</c>. Returns the log line, or null when native returns
    /// silently: a FreeServer target, or an HWID shorter than 4 characters. There is deliberately no limit check here -- see the class summary.
    /// </summary>
    public string? Add(string hardwareId, string account, ushort serverCode)
    {
        lock (_gate)
        {
            return AddNoLock(hardwareId, account, serverCode);
        }
    }

    /// <summary>
    /// JS29-AUD-01: the restore path's tail ADD — consumes this restore's pending
    /// slot reservation and performs the native ADD in the SAME critical section,
    /// so a concurrent gate can neither see the slot twice (pending + row) nor
    /// lose it (row without pending) while the two hands over. Callers that never
    /// reserved keep the plain <see cref="Add"/> semantics: the release below is a
    /// no-op without a pending slot.
    /// </summary>
    public string? AddReserved(string hardwareId, string account, ushort serverCode)
    {
        lock (_gate)
        {
            ReleaseSlotNoLock(hardwareId);
            return AddNoLock(hardwareId, account, serverCode);
        }
    }

    /// <summary>Caller holds <see cref="_gate"/>. Native <c>sub_140005070</c> semantics.</summary>
    private string? AddNoLock(string hardwareId, string account, ushort serverCode)
    {
        if (ServerTypeNoLock(serverCode) == 1 || hardwareId.Length < 4)
        {
            return null;
        }

        string key = UpperAccount(account);
        if (!_byHardwareId.TryGetValue(hardwareId, out HardwareNode? node))
        {
            _byHardwareId[hardwareId] = node = new HardwareNode();
            node.Accounts[key] = serverCode;
            node.ConnectionCount = 1;
            return $"[AllowConectionManager][ADD][+][HWID:{hardwareId}][ConectionCount:{node.ConnectionCount}][Account:{key}]";
        }

        // Native raises the counter before looking the account up, so a repeated
        // ADD of an already-registered account still grows the count.
        node.ConnectionCount++;
        if (node.Accounts.ContainsKey(key))
        {
            return $"[AllowConectionManager][ADD][=][ERROR INFO != NULL][HWID:{hardwareId}][ConectionCount:{node.ConnectionCount}][Account:{key}]";
        }

        node.Accounts[key] = serverCode;
        return $"[AllowConectionManager][ADD][=][HWID:{hardwareId}][ConectionCount:{node.ConnectionCount}][Account:{key}]";
    }

    /// <summary>
    /// Native <c>sub_1400060D0</c>: rewrites the ServerCode of an existing row and never
    /// inserts, so both not-found cases are reported rather than silently created.
    /// </summary>
    public string Change(string hardwareId, string account, ushort serverCode, ushort lastServerCode)
    {
        string key = UpperAccount(account);
        string tail = $"[HWID:{hardwareId}][Account:{key}][ServerCode:{serverCode}][LastServerCode:{lastServerCode}]";
        lock (_gate)
        {
            if (!_byHardwareId.TryGetValue(hardwareId, out HardwareNode? node))
            {
                return $"[AllowConectionManager][CHANGE][NO][Info]{tail}";
            }

            if (!node.Accounts.TryGetValue(key, out _))
            {
                return $"[AllowConectionManager][CHANGE][NO][Info ACC]{tail}";
            }

            node.Accounts[key] = serverCode;
            return $"[AllowConectionManager][CHANGE][OK]{tail}";
        }
    }

    /// <summary>
    /// Native <c>sub_140005B70</c>. Returns the log line, or null for the same silent
    /// guards as <see cref="Add"/>. The counter drops first; when it falls below one the
    /// whole HWID entry is erased (<c>[DELALL]</c>) instead of removing a single row.
    /// </summary>
    public string? Delete(string hardwareId, string account, ushort serverCode)
    {
        if (ServerType(serverCode) == 1 || hardwareId.Length < 4)
        {
            return null;
        }

        string key = UpperAccount(account);
        lock (_gate)
        {
            if (!_byHardwareId.TryGetValue(hardwareId, out HardwareNode? node))
            {
                return $"[AllowConectionManager][DEL][NO][Info][HWID:{hardwareId}][Account:{key}]";
            }

            node.ConnectionCount--;
            if (node.ConnectionCount < 1)
            {
                _byHardwareId.Remove(hardwareId);
                return $"[AllowConectionManager][DELALL][OK][AccountInfo][HWID:{hardwareId}][ConectionCount:{node.ConnectionCount}][Account:{key}]";
            }

            if (!node.Accounts.Remove(key))
            {
                return $"[AllowConectionManager][DEL][NO][AccountInfo][HWID:{hardwareId}][ConectionCount:{node.ConnectionCount}][Account:{key}]";
            }

            return $"[AllowConectionManager][DEL][OK][AccountInfo][HWID:{hardwareId}][ConectionCount:{node.ConnectionCount}][Account:{key}]";
        }
    }

    /// <summary>
    /// Native <c>sub_140006480</c>, reached from <c>CServerManager::DelServer</c> when a
    /// GameServer slot dies: walks every HWID and drops the rows registered on that
    /// server code, erasing the entry once its counter is exhausted.
    /// </summary>
    public IReadOnlyList<string> DeleteByServerCode(ushort serverCode)
    {
        List<string> decisions = new();
        lock (_gate)
        {
            foreach (KeyValuePair<string, HardwareNode> entry in _byHardwareId.ToList())
            {
                HardwareNode node = entry.Value;
                foreach (string key in node.Accounts.Where(pair => pair.Value == serverCode).Select(pair => pair.Key).ToList())
                {
                    node.Accounts.Remove(key);
                    node.ConnectionCount--;
                    decisions.Add($"[AllowConectionManager][DELS][OK][AccountInfo][HWID:{entry.Key}][ConectionCount:{node.ConnectionCount}][Account:{key}]");
                }

                if (node.ConnectionCount <= 0)
                {
                    _byHardwareId.Remove(entry.Key);
                    decisions.Add($"[AllowConectionManager][DELSALL][OK][AccountInfo][HWID:{entry.Key}][ConectionCount:{node.ConnectionCount}]");
                }
            }
        }

        return decisions;
    }

    /// <summary>
    /// Connect-short decision tree (native <c>sub_14000C710</c>), keyed by the type of
    /// the source and the target server:
    /// <c>0/0</c> and <c>1/1</c> CHANGE, <c>0/1</c> DEL (naming the source code),
    /// <c>1/0</c> a capacity-gated ADD whose failure is the native status-0 answer.
    /// </summary>
    public TransitionResult Transition(
        string hardwareId,
        string account,
        ushort sourceServerCode,
        ushort targetServerCode,
        out string decision)
    {
        int sourceType = ServerType(sourceServerCode);
        int targetType = ServerType(targetServerCode);
        if (sourceType != 0)
        {
            if (sourceType != 1 || targetType != 0)
            {
                decision = Change(hardwareId, account, targetServerCode, sourceServerCode);
                return TransitionResult.Changed;
            }

            // JS29-AUD-01 sibling: this is the only capacity-gated branch, and the
            // gate and the ADD used to be two critical sections — two concurrent
            // FreeServer→ServerLimit transitions could both pass and both bump the
            // counter. One critical section closes it without changing any
            // observable decision or log line.
            lock (_gate)
            {
                int reserved = ReservedForLimitNoLock(hardwareId);
                if (reserved >= MaxHardwareConnections)
                {
                    decision = $"[AllowConectionManager][ADD][=][HWID:{hardwareId}][ConectionCount:{reserved}][Account:{UpperAccount(account)}] limit gate closed";
                    return TransitionResult.Rejected;
                }

                decision = AddNoLock(hardwareId, account, targetServerCode) ?? string.Empty;
                return TransitionResult.Added;
            }
        }

        if (targetType != 1)
        {
            decision = Change(hardwareId, account, targetServerCode, sourceServerCode);
            return TransitionResult.Changed;
        }

        decision = Delete(hardwareId, account, sourceServerCode) ?? string.Empty;
        return TransitionResult.Deleted;
    }

    private static string UpperAccount(string account) => account.ToUpperInvariant();
}

