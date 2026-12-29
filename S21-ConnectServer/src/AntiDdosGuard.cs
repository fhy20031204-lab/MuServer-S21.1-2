using System.Collections.Concurrent;
using System.Net;

namespace MuServer.ConnectServer;

/// <summary>
/// One per-IP AntiDDos record. Offsets reference the native node layout
/// (0x88 = 136-byte map node, `_功能面对照/impl/CS-AntiDDos取证.md` §一.5):
/// +80 cumulative connection count, +88 HWID string, +120 last tick,
/// +124 strike counter, +128 enabledType.
/// </summary>
internal sealed class PerIpRecord
{
    /// <summary>Serializes state transitions for this IP across admission,
    /// HWID registration, and violation writers.</summary>
    internal object SyncRoot { get; } = new();

    public required IPAddress Address { get; init; }

    /// <summary>Native <c>+80</c> (WORD): cumulative connections, never decayed.</summary>
    public int ConnectionCount { get; set; }

    /// <summary>Native <c>+124</c>: strike counter, no time window.</summary>
    public int Strike { get; set; }

    /// <summary>Native <c>+128</c> enabledType: 0 normal, 1 HWID registered,
    /// 2 manually allowed, 3 soft ban (log only), 4 hard ban (reject).</summary>
    public int Type { get; set; }

    /// <summary>Native <c>+88</c>: first HWID registered for this IP.</summary>
    public string HardwareId { get; set; } = string.Empty;

    /// <summary>Native <c>+120</c>: last accepted-connection tick.</summary>
    public long LastTick { get; set; }

    /// <summary>Where a ban came from (<c>source:line</c>, or the ban file).</summary>
    public string BanSource { get; set; } = string.Empty;

    /// <summary>One-shot flag set by <see cref="AntiDdosGuard.Admit"/>'s GetOrAdd
    /// factory: the native first-sight branch of <c>sub_1400013F0</c> inserts the
    /// record (count = 1) and returns accept WITHOUT running the strike ladder -
    /// running it on the first connection would consume a strike and ban one
    /// connection earlier than the native (6th connect, not 5th).</summary>
    public bool FreshInsert { get; set; }
}

/// <summary>
/// CS-side AntiDDos layer, transcribed from the native pseudo-code
/// (<c>_功能面对照/impl/CS-AntiDDos取证.md</c>):
///
/// <list type="bullet">
/// <item><b>Ban table</b> (<c>qword_14062BBE8</c>, 136-byte nodes, key = IP
/// string). <c>sub_1400013F0</c> is the fnCondition helper: create-on-first-sight
/// with count = 1; <c>type == 4</c> rejects; the hardcoded ladder
/// (count &lt; 5, strike &lt; 5) auto-escalates to type 4. The table is never
/// pruned and never decays in the native build.</item>
/// <item><b>Concurrency table</b> (<c>::Block</c>, 88-byte nodes): current
/// per-IP connection count, incremented on accept and decremented on
/// disconnect - that is the <c>MaxIpConnection</c> gate and it is implemented
/// in <see cref="ConnectServerHost"/> (it already tracks the same numbers).</item>
/// <item><b>Violation writers</b> (<c>sub_140001920</c>): an illegal head/sub or
/// a rate-limit hit writes type 3 (soft: connection closed, next connect
/// allowed); a bad frame header/length or a malformed HWID writes type 4 (hard:
/// rejected at accept from then on).</item>
/// </list>
///
/// <para>Deliberate divergences, all documented in the ini:</para>
/// <list type="bullet">
/// <item>the optional manual ban file - <b>the native has no ban file at all</b>
/// (the "[BannedManualIP]" tag is a runtime detection trace, not a loader); it
/// is an operator extension requested by functional-comparison 15a §G5;</item>
/// <item>type 3 keeps working as the native defines it (records the ban, closes
/// the current connection), which means it never blocks a reconnect - the
/// native asymmetry is preserved on purpose instead of "fixing" it.</item>
/// </list>
/// </summary>
internal sealed class AntiDdosGuard
{
    /// <summary>Native hard ban: rejected in fnCondition.</summary>
    public const int HardBanType = 4;

    /// <summary>Native soft ban: connection closed, reconnect allowed.</summary>
    public const int SoftBanType = 3;

    /// <summary>Native type written when a HWID is registered (skips strike
    /// accounting on the ladder - the cumulative ConnectionCount still
    /// increments, 16 号报告 §六.4).</summary>
    public const int HardwareIdType = 1;

    /// <summary>Native enabledType 2, the GUI "Allow IP" value. Written by
    /// <c>sub_140001B10</c>, which the 0x05 version-check path shares whenever
    /// <c>LauncherWEBZEN_enabledFristConnection = 1</c> (E-13, runtime-pinned
    /// 2026-10-28). On the ladder it behaves like type 1: strike accounting is
    /// skipped, the cumulative count is not.</summary>
    public const int AllowedType = 2;

    /// <summary>Native hardcoded ladder threshold (<c>0x1400013f0</c>: two
    /// <c>&lt; 5</c> comparisons; no config key exists for it).</summary>
    private const int LadderLimit = 5;

    private readonly ConcurrentDictionary<IPAddress, PerIpRecord> _records = new();
    private readonly ServerLog _log;
    private readonly bool _verbose;
    private readonly bool _autoBan;

    private AntiDdosGuard(ServerLog log, bool verbose, bool autoBan)
    {
        _log = log;
        _verbose = verbose;
        _autoBan = autoBan;
    }

    public int Count => _records.Count;

    /// <summary>Parses one ban-file line: <c>Type IP</c>, <c>IP Type</c>, bare
    /// <c>IP</c>, or the native "Save IPS" export form <c>*IP</c>.</summary>
    internal static (IPAddress Address, int Type)? ParseBanLine(string rawLine)
    {
        string line = rawLine.Trim();
        if (line.Length == 0 || line.StartsWith("//") || line.StartsWith(';') || line.StartsWith('#'))
        {
            return null;
        }

        int comment = line.IndexOf("//", StringComparison.Ordinal);
        if (comment >= 0)
        {
            line = line[..comment].Trim();
        }

        if (line.StartsWith('*'))
        {
            line = line[1..].Trim();
        }

        string[] parts = line.Split(
            [' ', '\t', ','],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        int type = HardBanType;
        string ipText = parts[0];
        if (parts.Length >= 2 && int.TryParse(parts[0], out int parsedType))
        {
            type = parsedType;
            ipText = parts[1];
        }
        else if (parts.Length >= 2 && int.TryParse(parts[1], out int trailingType))
        {
            type = trailingType;
        }

        return IPAddress.TryParse(ipText, out IPAddress? address) ? (address, type) : null;
    }

    /// <summary>Creates the guard and folds in the optional operator ban file.</summary>
    public static AntiDdosGuard Load(string path, ServerLog log, bool verbose, bool autoBan)
    {
        var guard = new AntiDdosGuard(log, verbose, autoBan);
        if (!File.Exists(path))
        {
            log.Packet($"antiddos: no ban file at {path} (optional; the native has no ban file either)");
            return guard;
        }

        int lineNumber = 0;
        int loaded = 0;
        foreach (string rawLine in File.ReadLines(path))
        {
            lineNumber++;
            (IPAddress Address, int Type)? parsed = ParseBanLine(rawLine);
            if (parsed is null)
            {
                if (rawLine.Trim().Length > 0 && !rawLine.TrimStart().StartsWith("//"))
                {
                    log.Warn($"antiddos: {path}:{lineNumber} - ignored line: \"{rawLine.Trim()}\"");
                }

                continue;
            }

            guard._records[parsed.Value.Address] = new PerIpRecord
            {
                Address = parsed.Value.Address,
                Type = parsed.Value.Type,
                BanSource = $"{Path.GetFileName(path)}:{lineNumber}",
            };
            loaded++;
        }

        log.Packet($"antiddos: operator ban file loaded: {loaded} entries from {path} " +
                   "(extension: the native CS has no ban file)");
        return guard;
    }

    /// <summary>
    /// fnCondition equivalent (<c>sub_140010c20</c> + <c>sub_1400013f0</c>),
    /// evaluated at accept time before any session object exists.
    /// </summary>
    public bool Admit(IPAddress address, out string reason)
    {
        long now = Environment.TickCount64;
        PerIpRecord record = _records.GetOrAdd(address, static (key, tick) => new PerIpRecord
        {
            Address = key,
            ConnectionCount = 1,
            LastTick = tick,
            FreshInsert = true,
        }, now);

        lock (record.SyncRoot)
        {
            // Native first-sight branch (sub_1400013F0, "v5 == v3"): insert with
            // count = 1, strike = 0 and return accept before any ladder check.
            if (record.FreshInsert)
            {
                record.FreshInsert = false;
                reason = string.Empty;
                return true;
            }

            // type 4 is a hard stop regardless of the ladder switch.
            if (record.Type == HardBanType)
            {
                reason = $"hard ban (type 4, {record.BanSource})";
                return false;
            }

            if (!_autoBan)
            {
                record.ConnectionCount++;
                record.LastTick = now;
                reason = string.Empty;
                return true;
            }

            // Native ladder (identical short-circuit shape):
            //   count < 5 || type != 0 -> if (type != 0 || ++strike < 5) allow++ else ban
            //   count >= 5 && type == 0 -> ban
            if (record.ConnectionCount < LadderLimit || record.Type != 0)
            {
                if (record.Type != 0 || ++record.Strike < LadderLimit)
                {
                    record.ConnectionCount++;
                    record.LastTick = now;
                    reason = string.Empty;
                    return true;
                }
            }

            record.Type = HardBanType;
            record.BanSource = "auto-ban ladder (count>=5, strike>=5)";
            reason = "auto-ban ladder";
            // No native tag here: the native's [AntiDDos][BannedManualIP] line always
            // carries a real MemScript file:line, and the auto-ban ladder has none
            // counterpart (sub_1400013F0 writes the type silently). Inventing
            // "[file:AntiDdosGuard][line:0]" would fake provenance.
            _log.Packet($"antiddos: auto-ban {address} after {record.ConnectionCount} connections " +
                        "without a registered HWID");
            return false;
        }
    }

    /// <summary>
    /// Native <c>sub_140001cb0</c>: the first HWID seen for an IP is stored and
    /// the record becomes type 1. On the ladder that skips strike accounting
    /// (the <c>type != 0</c> short-circuit) - it is NOT an exemption: the
    /// cumulative ConnectionCount keeps incrementing on every connection
    /// (16 号报告 §六.4: 原生 type=1/2 不豁免梯子，只是跳过 strike 计数).
    /// </summary>
    public bool RegisterHardwareId(IPAddress address, string hardwareId)
    {
        bool registered = false;
        if (_records.TryGetValue(address, out PerIpRecord? record))
        {
            lock (record.SyncRoot)
            {
                if (record.Type == 0 && record.HardwareId.Length == 0)
                {
                    record.HardwareId = hardwareId;
                    record.Type = HardwareIdType;
                    registered = true;
                }
            }
        }

        if (registered)
        {
            if (_verbose)
            {
                _log.Info($"[AntiDDos][SetHWIDInfo] HardwareId:{hardwareId} - Ip:{address}");
            }
        }
        else if (_verbose)
        {
            // Native GUI dump line, verbatim (no prefix, no extra tail).
            _log.Packet($"IPAddr:{address} | HWID:{hardwareId} | ConetCnt:" +
                        $"{(_records.TryGetValue(address, out PerIpRecord? seen) ? seen.ConnectionCount : 0)} " +
                        $"| enabledType:{(seen is null ? 0 : seen.Type)} | Tick:{Environment.TickCount64}");
        }

        return registered;
    }

    /// <summary>
    /// Native <c>sub_140001B10</c> (E-13): find the IP record and write
    /// enabledType = 2 unconditionally - the GUI "Allow IP" button and, when
    /// <c>LauncherWEBZEN_enabledFristConnection = 1</c>, every well-shaped 0x05
    /// frame lands here. A missing record is a silent no-op: the native map
    /// lookup falls through to the header node and writes nothing, so the 0x05
    /// path never creates records by itself. Runs before the version
    /// comparison in the native, so both the match and the C1 A8 paths see it.
    /// </summary>
    public void AllowHardwareId(IPAddress address)
    {
        if (!_records.TryGetValue(address, out PerIpRecord? record))
        {
            return;
        }

        lock (record.SyncRoot)
        {
            record.Type = AllowedType;
        }
    }

    /// <summary>
    /// Native <c>sub_140001920</c>: writes the type unconditionally (which can
    /// also downgrade a type-1/2 record) and logs the MemScript origin. The
    /// caller is responsible for closing the offending connection.
    /// </summary>
    public void NoteViolation(IPAddress address, int type, string source, int line)
    {
        PerIpRecord record = _records.GetOrAdd(address, key => new PerIpRecord { Address = key });
        lock (record.SyncRoot)
        {
            record.Type = type;
            record.BanSource = $"{source}:{line}";
        }
        if (_verbose)
        {
            _log.Info($"[AntiDDos][BannedManualIP][Type:{type}][ip:{address}]" +
                      $"[file:{source}][line:{line}]");
        }
    }

    /// <summary>Native GUI dump line (spelling "ConetCnt" is the native one).</summary>
    public void DumpConnection(IPAddress address, string hardwareId, int concurrentCount, long tick)
    {
        if (!_verbose)
        {
            return;
        }

        int type = _records.TryGetValue(address, out PerIpRecord? record) ? record.Type : 0;
        int cumulative = record?.ConnectionCount ?? 0;
        _log.Packet($"IPAddr:{address} | HWID:{hardwareId} | ConetCnt:{cumulative} " +
                    $"| enabledType:{type} | Tick:{tick}");
        _log.Packet($"  (concurrent {concurrentCount})");
    }

    /// <summary>Test hook: current enabledType of the record; -1 when the IP
    /// has no record at all (distinguishes "absent" from a real type 0).</summary>
    internal int PeekEnabledType(IPAddress address) =>
        _records.TryGetValue(address, out PerIpRecord? record) ? record.Type : -1;

    /// <summary>Static for unit tests: the pure fnCondition ladder, so the
    /// auto-ban thresholds can be exercised without sockets or a clock.</summary>
    internal static bool EvaluateLadder(PerIpRecord record)
    {
        if (record.Type == HardBanType)
        {
            return false;
        }

        if (record.ConnectionCount < LadderLimit || record.Type != 0)
        {
            if (record.Type != 0 || ++record.Strike < LadderLimit)
            {
                record.ConnectionCount++;
                return true;
            }
        }

        record.Type = HardBanType;
        return false;
    }
}
