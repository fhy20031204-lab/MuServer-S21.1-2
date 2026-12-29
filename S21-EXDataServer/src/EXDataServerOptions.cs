namespace MuServer.EXDataServer;

internal sealed record EXDataServerOptions
{
    /// <summary>
    /// The single listener face (native: 55981). GameServers AND the ChatServer all
    /// dial into this one port; the ChatServer is told apart by its registration
    /// frame (u16@0x38 = 0xFFFD) rather than by a separate port — see
    /// ChatServerAddress below.
    /// 0 stays legal: it means "ask the OS for an ephemeral port", which is how the
    /// integration bench avoids port collisions (取证-E §五 末行 / #368).
    /// </summary>
    public int ListenPort { get; init; } = 55981;

    /// <summary>
    /// 原版键位兼容件 (取证-E §四): the native ini carries EXDataServerODBC, and we
    /// still log it, but nothing connects through ODBC — the real session is built
    /// from DbServer/Database/DbUser/DbPassword with SqlClient.
    /// </summary>
    public string OdbcDsn { get; init; } = "MuOnline";

    /// <summary>
    /// Bridge direction (settled): native and rewritten ChatServer both dial OUT and
    /// connect INTO EXDataServer's listener, registering with ServerCode 0xFFFD —
    /// evidence: ChatServer.ini DataserverPort=55981, ChatProtocol.BuildRegistration
    /// default 0xFFFD, and the native slot scan requiring record+108 == 0xFFFD.
    /// 取证-B §4.3 / §七-11, 取证-E §二 2.2. (The old claim that EXDataServer connects
    /// out to a ChatServer on 55980 was an unevidenced assumption — 取证-E §二 2.2
    /// records the outbound chain as untraced — and is why ChatServerPort was retired.)
    /// <para>
    /// Sole remaining use of this value: it fills the address domain [26..40] of the
    /// 0x66 create-result frame. The native server takes that domain from the global
    /// qword_141FDB8C8, whose WRITER is not in the pseudocode corpus (only two reads)
    /// — 取证-B §8-1 未证事项. So whether the native field is the local machine IP or
    /// the IP the ChatServer self-reported is UNPROVEN, and the main side uses this
    /// config value as a stand-in for it.
    /// </para>
    /// </summary>
    public string ChatServerAddress { get; init; } = "127.0.0.1";

    /// <summary>
    /// Item classification used by personal-shop settlement (0x7C/05), including
    /// pentagram and WingCore persistence.
    /// </summary>
    public string ItemXmlPath { get; init; } = @"Item\item.xml";

    /// <summary>
    /// EX30-02 seller commission for wallet purchases (PayType 1/2/3), in whole percent.
    /// Native EXDS has NO commission key and no CashShopData write: 0x7C/04 only SELECTs the
    /// buyer's balance (<c>sub_14001B940:129-144</c>) and 0x7C/05 only rewrites the shop rows.
    /// The native seller credit lives on the GS (<c>sub_14027C0E0:181-183</c>) and uses
    /// <c>dword_1444D44C8</c> = Common.dat <c>PersonalShopMoneyCommisionRate</c> (deployment
    /// value 1) for SellType 0..4. Because this rewrite moves the wallet credit into EXDS, this
    /// key stands in for that GS rate and must be kept equal to it; the separate
    /// <c>dword_1444D44CC</c> is <c>PersonalShopJewelCommisionRate</c> (jewel-count leg,
    /// <c>sub_1402787C0:457/474</c>) and never reaches EXDS. Default 0 matches the GS image's
    /// static initializer, not the deployed Common.dat value of 1.
    /// </summary>
    public int PersonalShopCommissionRate { get; init; }

    /// <summary>
    /// IP gate for inbound GameServer/ChatServer connections. Note the gate only bites
    /// when the AllowableIpListPath file exists: a missing file yields an empty list,
    /// and an empty list allows every address (原口径, 取证-E §四).
    /// </summary>
    public bool UseControlIp { get; init; } = true;

    /// <summary>
    /// Path (relative to the app directory) of the IP allow list read at startup.
    /// </summary>
    public string AllowableIpListPath { get; init; } = "AllowableIpList.txt";

    /// <summary>
    /// When true: parse, log and run the in-memory state machines, but
    /// perform NO database writes and answer DB-dependent flows with their
    /// failure paths. The ChatServer bridge still operates because it is
    /// pure in-memory routing.
    /// </summary>
    public bool CaptureOnly { get; init; }

    // SQL connectivity (native: ODBC DSN "MuOnline"). G13① (跨服台账共用坑①, 2026-11-04,
    // mirrored from JoinServerOptions): the default endpoint is "localhost,1433", NOT
    // "127.0.0.1" — on this machine a 127.0.0.1 integrated-auth login fails with
    // "untrusted domain" while "localhost,1433" goes straight through (2026-11-05
    // sqlcmd -S "localhost,1433" -E probe), and the deployment ODBC DSN "MuOnline"
    // itself points at localhost,1433.
    public string DbServer { get; init; } = "localhost,1433";

    public string Database { get; init; } = "MuOnline";

    /// <summary>
    /// G13②: empty by default so that an ini without USER/PASS keys (the native
    /// release-package shape) yields Windows integrated authentication together
    /// with an empty <see cref="DbPassword"/> — see
    /// <see cref="SqlExDataRepository.BuildConnectionString"/>. Any explicit user
    /// keeps SQL authentication.
    /// </summary>
    public string DbUser { get; init; } = string.Empty;

    /// <summary>
    /// Credential lives in the deployment ini only — never bake one into source.
    /// Empty means "not configured": the ODBC login fails loudly instead of
    /// silently connecting with a stale password carried over from a build machine.
    /// </summary>
    public string DbPassword { get; init; } = string.Empty;

    public static EXDataServerOptions Load(string configPath)
    {
        if (!File.Exists(configPath))
        {
            throw new FileNotFoundException(
                "EXDataServer configuration is missing. Copy EXDataServer.ini.template and configure SQL, or explicitly use --capture-only 1 for diagnostics.", configPath);
        }

        IniDocument ini = IniDocument.Load(configPath);
        const string section = "EXDataServerInfo";
        int listenPort = ini.GetInt32(section, "EXDataServerPort", 55981);

        // #368: reject out-of-range ports here instead of letting TcpListener blow up
        // later (ArgumentOutOfRangeException for negatives, SocketException for
        // >65535 — both "dead on boot" with nothing but a stack trace in the log).
        // Chosen behaviour is a throw, not a silent clamp to 55981, because a typo'd
        // port that quietly reverts to the default would split the farm: the
        // GameServers and ChatServer dial 55981 from their own inis, so the operator
        // would get a listening-but-misrouted server instead of an error.
        // 0 MUST stay legal — the integration bench uses ListenPort = 0 to bind an
        // ephemeral port (IntegrationSelfTest.cs), so clamping to 1..65535 kills it.
        if (listenPort < 0 || listenPort > ushort.MaxValue)
        {
            throw new InvalidDataException(
                $"[{section}] EXDataServerPort={listenPort} is invalid: use 0 for an ephemeral port, or 1..{ushort.MaxValue}.");
        }

        return new EXDataServerOptions
        {
            ListenPort = listenPort,
            OdbcDsn = ini.Get(section, "EXDataServerODBC", "MuOnline"),
            ChatServerAddress = ini.Get(section, "ChatServerAddress", "127.0.0.1"),
            ItemXmlPath = ini.Get(section, "ItemXMLPath", @"Item\item.xml"),
            PersonalShopCommissionRate = Math.Clamp(ini.GetInt32(section, "PersonalShopCommissionRate", 0), 0, 100),
            UseControlIp = ini.GetBoolean(section, "UseControlIP", true),
            AllowableIpListPath = ini.Get(section, "AllowableIpListPath", "AllowableIpList.txt"),
            CaptureOnly = ini.GetBoolean(section, "CaptureOnly", false),
            DbServer = Override("MUES_DB_SERVER", ini.Get(section, "DbServer", "localhost,1433")),
            Database = Override("MUES_DB_DATABASE", ini.Get(section, "DbDatabase", "MuOnline")),
            DbUser = Override("MUES_DB_USER", ini.Get(section, "DbUser", string.Empty)),
            DbPassword = Override("MUES_DB_PASSWORD", ini.Get(section, "DbPassword", string.Empty), keepEmpty: false),
        };
    }

    /// <summary>
    /// Deployment override (跨服台账 G11): the tracked ini must never carry a real credential, so a
    /// deployment may inject it through the environment instead. Priority: environment &gt; ini &gt;
    /// default. An EMPTY environment value counts as "not set" for the password (an empty password
    /// is never a deliberate override) and as a real override for the rest.
    /// </summary>
    private static string Override(string variable, string iniValue, bool keepEmpty = true)
    {
        string? value = Environment.GetEnvironmentVariable(variable);
        if (value is null || (value.Length == 0 && !keepEmpty))
        {
            return iniValue;
        }

        return value;
    }
}
