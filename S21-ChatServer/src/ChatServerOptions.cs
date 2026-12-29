namespace MuServer.ChatServer;

internal sealed record ChatServerOptions
{
    // The keys the native loader reads through GetPrivateProfileStringA
    // (sub_140009540.c:37-73), excluding the two license-server keys whose GUI
    // handshake was never reproduced. A missing entry means the value comes from a
    // built-in default rather than from the operator's file (CHAT2-L-04).
    internal static readonly string[] NativeKeys =
    [
        "DataServerAddress", "DataServerPort", "JoinServerAddress", "JoinServerPort",
        "ChatServerPort", "ChatServerPortTCP", "MaxPacketPerSecond", "ControlIPActive",
    ];

    public int ListenPort { get; init; } = 55980;
    public int ChatServerPort { get; init; } = 55906;
    public string DataServerAddress { get; init; } = "127.0.0.1";
    public int DataServerPort { get; init; } = 55960;
    public string JoinServerAddress { get; init; } = "127.0.0.1";
    public int JoinServerPort { get; init; } = 55970;
    // Optional hardening; the native server does not enforce MaxIpConnection.
    public bool EnforceIpConnectionLimit { get; init; }
    public int MaxIpConnection { get; init; } = 20;
    public int MaxPacketPerSecond { get; init; } = 5;
    public bool ControlIpActive { get; init; } = true;
    // C9-01: the native loader keeps the raw DWORD (dword_14039D2C0) and fnCondition
    // (0x140016130) opens the IP-table check only for the EXACT value 1 - every other
    // value (0, 2, -1, a non-numeric read as 0, ...) falls through to CF_REJECT. The
    // old `!= 0` read made 2/-1 behave like 1 once a 0x50 authorization existed. The
    // raw value is kept so the startup warning and status.json can name what the
    // operator actually wrote instead of a collapsed bool.
    public int ControlIpActiveRaw { get; init; } = 1;
    // Report C8 P1-05: the native gate (fnCondition 0x140016130) answers CF_REJECT for
    // EVERY connection while ControlIPActive is 0. That is faithful but operationally
    // brutal, so the old rewrite semantics ("0 = whitelist off, admit everybody") stay
    // reachable through this NON-NATIVE switch. Off by default: a bare
    // ControlIPActive=0 must mean what it meant to the original binary.
    public bool ControlIpDisabledAllowsAll { get; init; }
    // Optional escape hatch, NOT a native key (like EnforceIpConnectionLimit): when the
    // IP table has no entry for an address - normally because the GS/EXDS tail-slot chain
    // failed to deliver a 0x50 admission (EX-04 risk 5) - admit the connection instead of
    // rejecting it. Off by default so strict admission stays the shipped behaviour; the
    // degrade is opt-in and always logged. Write `= 1` to enable (ini non-numeric = 0).
    public bool ControlIpFallbackAllow { get; init; }
    // Report C8 P3-02: native sub_140009540 reads both license keys; the rewrite does not
    // reproduce the license handshake, so they are loaded only to be reported in
    // status.json. Values are kept raw - an operator's typo stays visible.
    public string NewLicenseServer { get; init; } = string.Empty;
    public string EuropeLicenseServer { get; init; } = string.Empty;
    public bool CaptureOnly { get; init; }
    public bool EnableUpstreamConnections { get; init; } = true;
    public byte UpstreamRegistrationId { get; init; } = 1;
    public bool WrapDataServerResponses { get; init; } = true;
    // Report #31 §4.7-b: the shipped default now matches the real original LOG
    // (HH:MM:SS + message + CRLF, no milliseconds and no [INFO]/[WARN] tag). The
    // native format is the truth; the tagged format is the opt-in for local debugging.
    public bool LegacyLogFormat { get; init; } = true;
    public bool EnablePacketLog { get; init; }
    public int MaximumPacketSize { get; init; } = 0x2400;
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public static ChatServerOptions Load(string path)
    {
        const string section = "ChatServerInfo";
        IniDocument ini = IniDocument.Load(path);
        var warnings = new List<string>();
        if (ini.KeyCount == 0)
        {
            warnings.Add($"[INI] no key could be read from {path}; every setting is running on its built-in default");
        }
        else
        {
            foreach (string key in NativeKeys)
            {
                if (!ini.Has(section, key))
                {
                    warnings.Add($"[INI] {path} has no \"{section}:{key}\"; using the built-in default");
                }
            }
        }

        // Report #29: the native loader never clamps - an out-of-range value is used
        // as-is (MaxPacketPerSecond=0 disconnects on the first frame, exactly like
        // the native ++count >= 0 check). Warn instead of silently clamping.
        int maxIpConnection = ini.GetInt32(section, "MaxIpConnection", 20);
        if (maxIpConnection is < 1 or > 10000)
        {
            warnings.Add($"[INI] MaxIpConnection={maxIpConnection} is outside [1, 10000]; using it as-is");
        }

        int maxPacketPerSecond = ini.GetInt32(section, "MaxPacketPerSecond", 5);
        if (maxPacketPerSecond is < 1 or > 10000)
        {
            warnings.Add($"[INI] MaxPacketPerSecond={maxPacketPerSecond} is outside [1, 10000]; using it as-is (0 disconnects on the first frame, like the native)");
        }

        // C9-01: fnCondition (0x140016130) answers CF_REJECT unless the raw DWORD is
        // EXACTLY 1, so the old `!= 0` read let 2/-1 run the whitelist where the
        // original binary denies every connection. A missing key still defaults to 1
        // (gate on), like the native GetPrivateProfileIntA call.
        int controlIpActiveRaw = ini.GetInt32(section, "ControlIPActive", 1);

        int registrationId = ini.GetInt32(section, "UpstreamRegistrationId", 1);
        if (registrationId is < 0 or > 255)
        {
            warnings.Add($"[INI] UpstreamRegistrationId={registrationId} is outside [0, 255]; truncated to its low byte like the native byte store");
        }

        // N-11: the native response builder (sub_14000B740) inserts the 0xE1 return-type
        // byte and bumps the length on BOTH branches, so turning the wrapper off yields a
        // frame one byte shorter than the original. It stays as a debug switch, but a
        // configuration that silently breaks upstream compatibility must say so.
        bool wrapDataServerResponses = ini.GetBoolean(section, "WrapDataServerResponses", true);
        if (!wrapDataServerResponses)
        {
            warnings.Add("[INI] WrapDataServerResponses=0 sends upstream frames without the native 0xE1 byte (non-native; one byte shorter than the original)");
        }

        return new ChatServerOptions
        {
            Warnings = warnings,
            LegacyLogFormat = ini.GetBoolean(section, "LegacyLogFormat", true),
            EnablePacketLog = ini.GetBoolean(section, "EnablePacketLog", false),
            ListenPort = ini.GetInt32(section, "ChatServerPortTCP", 55980),
            ChatServerPort = ini.GetInt32(section, "ChatServerPort", 55906),
            DataServerAddress = ini.Get(section, "DataServerAddress", "127.0.0.1"),
            DataServerPort = ini.GetInt32(section, "DataServerPort", 55960),
            JoinServerAddress = ini.Get(section, "JoinServerAddress", "127.0.0.1"),
            JoinServerPort = ini.GetInt32(section, "JoinServerPort", 55970),
            EnforceIpConnectionLimit = ini.GetBoolean(section, "EnforceIpConnectionLimit", false),
            MaxIpConnection = maxIpConnection,
            MaxPacketPerSecond = maxPacketPerSecond,
            ControlIpActive = controlIpActiveRaw == 1,
            ControlIpActiveRaw = controlIpActiveRaw,
            ControlIpDisabledAllowsAll = ini.GetBoolean(section, "ControlIpDisabledAllowsAll", false),
            ControlIpFallbackAllow = ini.GetBoolean(section, "ControlIPFallbackAllow", false),
            NewLicenseServer = ini.Get(section, "NewLicenseServer", string.Empty),
            EuropeLicenseServer = ini.Get(section, "EuropeLicenseServer", string.Empty),
            CaptureOnly = ini.GetBoolean(section, "CaptureOnly", false),
            EnableUpstreamConnections = ini.GetBoolean(section, "EnableUpstreamConnections", true),
            UpstreamRegistrationId = (byte)(registrationId & 0xFF),
            WrapDataServerResponses = wrapDataServerResponses,
        };
    }
}
