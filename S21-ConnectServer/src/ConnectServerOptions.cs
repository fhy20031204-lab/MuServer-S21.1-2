using System.Net;

namespace MuServer.ConnectServer;

/// <summary>
/// Runtime configuration for the ConnectServer rewrite. Defaults are inherited
/// from the native MUDevs ConnectServer.ini keys so the rewrite can run as a
/// drop-in replacement without touching the original binary.
/// </summary>
internal sealed record ConnectServerOptions
{
    /// <summary>TCP port the game client / launcher connects to (CS TCP).</summary>
    public int ConnectServerPortTcp { get; init; } = 44405;

    /// <summary>UDP port used for the CS UDP status/heartbeat service.</summary>
    public int ConnectServerPortUdp { get; init; } = 55557;

    /// <summary>
    /// Per-IP concurrent connection cap = native <c>dword_14062BA80</c>
    /// (confirmed by the admission-forensics round: the ini key surface in
    /// .rdata carries <c>MaxIpConnection</c> and the shipped ini ships 20).
    /// NOTE on the "0" semantics: S13, S16 and the S21 native agree that
    /// <c>0 = reject every IP</c> (S13 <c>CIpManager::CheckIpAddress</c>
    /// rejects in both branches) - a trap, see
    /// <c>_功能面对照/impl/CS-准入门取证.md</c> §一.3. This implementation
    /// clamps to <c>[1, 10000]</c>: <b>0 means 1</b> (functional-comparison
    /// 15a §S9), so the gate can never silently close or disappear.
    /// </summary>
    public int MaxIpConnection { get; init; } = 20;

    public int MaxPacketPerSecond { get; init; } = 15;

    /// <summary>Native <c>dword_14062BA7C</c> (strongly inferred to be the
    /// <c>UseControlIP</c> ini key): when false the accept condition callback
    /// returns CF_ACCEPT immediately - the per-IP gate is off, not closed.</summary>
    public bool UseControlIp { get; init; } = true;

    /// <summary>JoinServer TCP endpoint used by the CS readiness/HWID link.</summary>
    public string JoinServerAddress { get; init; } = "127.0.0.1";
    public int JoinServerPort { get; init; } = 55970;

    /// <summary>ODBC name the native CS used; the rewrite does not touch the DB.</summary>
    public string ConnectServerOdbc { get; init; } = "MuOnline";

    /// <summary>Path to the MUDevs ServerList.dat that lists the GameServers.</summary>
    public string ServerListPath { get; init; } = "ServerList.dat";

    /// <summary>
    /// Manual IP ban list for the CS accept gate (functional-comparison 15a
    /// §G5). One record per line: <c>&lt;Type&gt; &lt;IP&gt;</c> (MemScript
    /// order) or a bare <c>&lt;IP&gt;</c> which defaults to the enforcing type
    /// 4. <b>Key name is a naming suggestion</b>: the native loader
    /// (<c>sub_140001920</c>) takes file:line from its MemScript reader, but
    /// the ini key that names the file is not present in the recovered strings.
    /// </summary>
    public string BannedIpListPath { get; init; } = "BannedIpList.txt";

    /// <summary>
    /// Auto-ban ladder (native <c>sub_1400013F0</c>, always on in the native
    /// build): an IP that never registers a HWID is escalated to enabledType 4
    /// and rejected at accept. <b>Timing</b>: the first sight of an IP inserts the
    /// record with count = 1 and accepts without running the ladder, every later
    /// connection increments the cumulative count and (while type == 0) the
    /// strike counter, and the ban fires on the connection where either reaches
    /// 5 - the <b>6th</b> connection, not the 5th. A registered HWID (type 1)
    /// does <b>not</b> exempt the IP: it only skips the strike accounting
    /// (16 号报告 §六.4), so the cumulative count still bans it on the 6th
    /// connection.
    /// Kept as a switch only so an operator can turn it off; the native has no
    /// such key.
    /// </summary>
    public bool AntiDdosAutoBan { get; init; } = true;

    /// <summary>
    /// By default both F4 06 and F4 03 require JS TCP connectivity, a fresh UDP
    /// heartbeat and load &lt;= 0x400. Turning this rewrite-only switch off bypasses
    /// those JS gates for both requests; GS SHOW/heartbeat gates still apply.
    /// </summary>
    public bool RequireJoinServerForList { get; init; } = true;

    /// <summary>
    /// Native <c>dword_14062B998</c> = the <c>DisconnectLog</c> ini key: when
    /// set to <b>1</b> (strict <c>== 1</c> at 0x140010a0b - a value of 2 is
    /// OFF in the native, 16 号报告 §六.1.7/A-13) every
    /// <c>sub_140010900</c> call emits
    /// <c>[SocketManager][Disconnect] (caller,line)</c>. Shipped inis leave it
    /// unset, so the audit line is off by default - same as the native.
    /// </summary>
    public bool DisconnectLog { get; init; }

    /// <summary>Native <c>VersionFile</c> (shipped default <c>version.dat</c>).
    /// It is the last 20-byte field of the <c>C1 A8</c> announcement body (the
    /// file the launcher should fetch), not the 0x05 comparison source - the
    /// comparison uses the <c>Version</c> triple.</summary>
    public string VersionFile { get; init; } = "version.dat";

    /// <summary>Native <c>HostURL</c> (shipped default <c>192.168.1.2</c>):
    /// first 100 bytes of the <c>C1 A8</c> announcement body - the FTP host the
    /// launcher is told to pull the new client from.</summary>
    public string HostUrl { get; init; } = "192.168.1.2";

    /// <summary>Native <c>FTPPort</c> (shipped default 21): 2 plaintext bytes
    /// (u16 LE) in the middle of the announcement body. The native truncates
    /// to the LOW 16 BITS with no clamping (C-15 probe: 70000 -> 4464, -1 ->
    /// 65535, "abc" -> 0) - this field keeps the parsed int and
    /// <see cref="VersionMismatchFrame.BuildBody"/> performs the truncation.</summary>
    public int FtpPort { get; init; } = 21;

    /// <summary>Native <c>FTPLogin</c> (shipped default <c>muonline</c>).</summary>
    public string FtpLogin { get; init; } = "muonline";

    /// <summary>Native <c>FTPPasswd</c> (shipped default <c>muonline</c>).</summary>
    public string FtpPasswd { get; init; } = "muonline";

    /// <summary>Native <c>dword_14062B990</c>: verbose AntiDDos logging
    /// (<c>[AntiDDos][SetHWIDInfo]</c> / per-connection dump), gated by a
    /// strict <c>== 1</c> compare in the native (0x140001ac2; value 2 = OFF,
    /// 16 号报告 §六.1.7/A-13). The ini key is
    /// <c>AntiDDosLogs</c> (plural - recovered from the native .rdata); the
    /// singular spelling is still accepted so older rewrite inis keep working.
    /// Off by default.</summary>
    public bool AntiDdosLog { get; init; }

    /// <summary>Native <c>LauncherWEBZEN_enabledFristConnection</c> (spelling
    /// incl. the "Frist" typo is the native .rdata one), feeding
    /// <c>dword_14062B994</c>. Runtime-pinned 2026-10-28 (5-run matrix on the
    /// original binary: the dword follows this key 1:1, <c>LauncherSwitch</c>
    /// has no effect, key absent = 0). When 1, every well-shaped 0x05 frame
    /// (raw[1] == 6, before the version comparison) marks the sender's
    /// AntiDDos record allowed (enabledType 2, <c>sub_140001B10</c>) - the
    /// 0x05 counterpart of the GUI "Allow IP" button. Off by default.</summary>
    public bool LauncherWebzenEnabledFristConnection { get; init; }

    /// <summary>
    /// P0063 hardening (rewrite-only): comma/semicolon/space separated source IPs
    /// for the UDP heartbeat face. When the key carries at least one valid address,
    /// datagrams from any other source are dropped at ingress
    /// (<c>ReceiveUdpAsync</c>, before the frame accumulator) with a PACKET_LOG
    /// line - the native <c>recvfrom</c> consumes the sockaddr without ever looking
    /// at it (协议面取证 §四), so the default empty/missing key reproduces the
    /// native accept-all shape. Entries that fail <see cref="IPAddress.TryParse"/>
    /// are ignored so one typo cannot silently disarm every real heartbeat.
    /// </summary>
    public string HeartbeatAllowList { get; init; } = string.Empty;

    private IPAddress[]? _heartbeatAllowList;

    /// <summary>Parsed <see cref="HeartbeatAllowList"/>; empty = gate disabled.</summary>
    public IPAddress[] ParseHeartbeatAllowList()
    {
        if (_heartbeatAllowList is not null)
        {
            return _heartbeatAllowList;
        }

        _heartbeatAllowList = HeartbeatAllowList
            .Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => IPAddress.TryParse(entry, out IPAddress? address) ? address : null)
            .OfType<IPAddress>()
            .Distinct()
            .ToArray();
        return _heartbeatAllowList;
    }

    /// <summary>True when the source may arm heartbeats: gate disabled (native
    /// shape) or the address is listed.</summary>
    public bool IsUdpSourceAllowed(IPAddress address)
    {
        IPAddress[] allowList = ParseHeartbeatAllowList();
        return allowList.Length == 0 || allowList.Contains(address);
    }

    // 审计 32 号 CAP-01: the old "CaptureOnly" key was removed. It promised a
    // staged-rollout switch but no protocol path ever read it (only the ini
    // parser and one status.json field); the native has no equivalent concept.
    // A staged deployment is achieved by listening on different ports, which
    // needs no cooperation from the protocol layer.

    /// <summary>Native frame-length gate upper bound: a C1/C2 frame declaring
    /// <c>size &lt; 3 || size &gt; 0x800</c> logs the <c>[1]/[2] Protocol size
    /// error</c> line and closes the connection with <b>no</b> enabledType
    /// (pure close). The type-4 writes live on the two OTHER DataRecv gates:
    /// <c>:301</c> is the entry "buffered bytes &lt; 3" check and <c>:333</c>
    /// the "header not C1/C2" check (16 号报告 §六.3.1 - this summary
    /// previously misattributed the hard ban to the size gate).</summary>
    public const int ProtocolPacketSizeLimit = 0x800;
    // Retained as a diagnostic setting for existing configurations. It cannot
    // loosen or tighten either native protocol gate.
    public int MaximumPacketSize { get; init; } = ProtocolPacketSizeLimit;

    /// <summary>
    /// Configured client version triple ("1.02.03") for the 0x05 version
    /// check. Empty/unparseable (the default) means the check logs instead
    /// of answering: the native mismatch announcement carries runtime-only
    /// content (forensics §六), so no frame is invented for it.
    /// </summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>
    /// Optional 162-byte plaintext body for the <c>C1 A8</c> version-mismatch
    /// announcement, as hex. The envelope is fully recovered
    /// (<c>_功能面对照/impl/CS-回帧布局取证.md</c>): C1 A8 05 ver[3], then a
    /// 100-byte and three 20-byte segments XORed with <c>{FC,CF,AB}</c>, with
    /// two plaintext bytes between the first and second segment. Only the body
    /// is unknown - the native copies it from runtime-initialised globals
    /// (<c>0x14062B9C8..0x14062BA74</c>, a .data BSS-tail stretch with no file
    /// backing that loads as zero; the earlier "static 0xFF" reading was an
    /// offset=RVA misread into the .themida ciphertext, 16 号报告 §七.⑬).
    /// Supply the bytes captured from a live server to reproduce the native
    /// frame 1:1; when empty the check only logs, no frame is invented.
    /// </summary>
    public string VersionMismatchBodyHex { get; init; } = string.Empty;

    private int[]? _parsedVersion;

    private byte[]? _mismatchBody;

    /// <summary>Parsed announcement body (exactly 162 bytes) or null.</summary>
    public byte[]? ParseVersionMismatchBody()
    {
        if (_mismatchBody is not null)
        {
            return _mismatchBody.Length == VersionMismatchFrame.BodyLength ? _mismatchBody : null;
        }

        string hex = VersionMismatchBodyHex.Trim();
        if (hex.Length == 0)
        {
            _mismatchBody = [];
            return null;
        }

        try
        {
            _mismatchBody = Convert.FromHexString(hex.Replace(" ", string.Empty).Replace("-", string.Empty));
        }
        catch (FormatException)
        {
            _mismatchBody = [];
        }

        return _mismatchBody.Length == VersionMismatchFrame.BodyLength ? _mismatchBody : null;
    }

    /// <summary>Parsed version triple, or null when unset/unparseable.</summary>
    public int[]? ParseVersion()
    {
        if (_parsedVersion is not null)
        {
            return _parsedVersion.Length == 3 ? _parsedVersion : null;
        }

        // 审计 32 号 C-13 + 2026-10-30 runtime probe: the native parses this
        // key with sscanf("%u.%u.%u") on every 0x05 dispatch. "1.04" answered
        // the mismatch A8 as 1.4.0 (missing trailing segment compares as 0),
        // "1.02.03.99" as 1.2.3 (extra segments ignored). Numeric prefixes
        // shorter than three are therefore zero-padded; a junk segment or an
        // absent key still disarms the gate - the native compares (and echoes)
        // stale stack bytes there (probe: 1.5.91, unstable across processes),
        // which the rewrite refuses to reproduce deterministically.
        string[] parts = Version.Split('.');
        var parsed = new List<int>(3);
        foreach (string part in parts)
        {
            if (parsed.Count == 3)
            {
                break;
            }

            if (!int.TryParse(part.Trim(), out int value) || value is < 0 or > 255)
            {
                // A non-numeric segment means the key is unusable: the 0x05
                // compare is against three raw bytes, not a free-form string.
                _parsedVersion = [];
                return null;
            }

            parsed.Add(value);
        }

        if (parsed.Count == 0)
        {
            _parsedVersion = [];
            return null;
        }

        while (parsed.Count < 3)
        {
            parsed.Add(0);
        }

        if (parts.Length > 3)
        {
            VersionHasExtraSegments = true;
        }

        _parsedVersion = [.. parsed];
        return _parsedVersion;
    }

    /// <summary>True when <see cref="Version"/> carried more than three segments
    /// (e.g. "1.04.05.0"). Only meaningful after <see cref="ParseVersion"/>.</summary>
    public bool VersionHasExtraSegments { get; private set; }

    public static ConnectServerOptions Load(string path)
    {
        const string section = "ConnectServerInfo";
        IniDocument ini = IniDocument.Load(path);
        return new ConnectServerOptions
        {
            // HOST-01: an out-of-range port let the IPEndPoint/UdpClient
            // constructor throw inside the host constructor, which used to abort
            // the whole process (exit 1) before any listener existed.
            ConnectServerPortTcp = Math.Clamp(ini.GetInt32(section, "ConnectServerPortTCP", 44405), 1, 65535),
            ConnectServerPortUdp = Math.Clamp(ini.GetInt32(section, "ConnectServerPortUDP", 55557), 1, 65535),
            MaxIpConnection = Math.Clamp(ini.GetInt32(section, "MaxIpConnection", 20), 1, 10000),
            MaxPacketPerSecond = Math.Clamp(ini.GetInt32(section, "MaxPacketPerSecond", 15), 1, 10000),
            UseControlIp = ini.GetBoolean(section, "UseControlIP", true),
            JoinServerAddress = ini.Get(section, "JoinServerAddress", "127.0.0.1"),
            JoinServerPort = Math.Clamp(ini.GetInt32(section, "JoinServerPort", 55970), 1, 65535),
            ConnectServerOdbc = ini.Get(section, "ConnectServerODBC", "MuOnline"),
            ServerListPath = ini.Get(section, "ServerListPath", "ServerList.dat"),
            BannedIpListPath = ini.Get(section, "BannedIpListPath", "BannedIpList.txt"),
            AntiDdosAutoBan = ini.GetBoolean(section, "AntiDdosAutoBan", true),
            RequireJoinServerForList = ini.GetBoolean(section, "RequireJoinServerForList", true),
            // A-13: the two native log switches compare == 1 (value 2 = OFF);
            // UseControlIP above keeps its truthiness compare on purpose.
            DisconnectLog = ini.GetStrictBoolean(section, "DisconnectLog", false),
            VersionFile = ini.Get(section, "VersionFile", "version.dat"),
            HostUrl = ini.Get(section, "HostURL", "192.168.1.2"),
            // C-15 probe (2026-10-30): the native keeps FTPPort atoi-style and
            // the A8 builder copies the LOW 16 BITS of that dword - "70000"
            // answers 4464 (0x1170), "-1" answers 65535 (0xFFFF), "abc"
            // answers 0. No clamp and no fallback-on-garbage; the shipped
            // default 21 applies only when the key is absent.
            FtpPort = IniDocument.TryParseNativeInteger(ini.Get(section, "FTPPort", "21"), out int ftpPort)
                ? ftpPort
                : 0,
            FtpLogin = ini.Get(section, "FTPLogin", "muonline"),
            FtpPasswd = ini.Get(section, "FTPPasswd", "muonline"),
            AntiDdosLog = ini.GetStrictBoolean(
                section,
                "AntiDDosLogs",
                ini.GetStrictBoolean(section, "AntiDdosLog", false)),
            // dword_14062B994 compares == 1 in the native (FUN_140004b90), so
            // the strict parse applies here too (value 2 = OFF) - same family
            // as AntiDDosLogs.
            LauncherWebzenEnabledFristConnection = ini.GetStrictBoolean(
                section, "LauncherWEBZEN_enabledFristConnection", false),
            HeartbeatAllowList = ini.Get(section, "HeartbeatAllowList", string.Empty),
            MaximumPacketSize = ProtocolPacketSizeLimit,
            Version = ini.Get(section, "Version", string.Empty),
            VersionMismatchBodyHex = ini.Get(section, "VersionMismatchBodyHex", string.Empty),
        };
    }
}
