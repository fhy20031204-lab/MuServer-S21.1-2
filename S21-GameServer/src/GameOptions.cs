namespace MuServer.GameServer;

/// <summary>
/// Rewrite-side options (GameServer.ini, section <c>GameServerInfo</c>).
/// <c>CommonConfigPath</c> points at the native <c>GameServerInfo - Common.dat</c>;
/// upstream addresses/ports come from that file unless overridden here.
/// Capture-first security: the skeleton connects to the upstreams but, until a
/// live census validates each head family, sends no registration and performs
/// no game handling (it only observes and counts incoming frames).
/// </summary>
internal sealed record GameOptions
{
    public string CommonConfigPath { get; init; } = "GameServerInfo - Common.dat";

    /// <summary>
    /// When false (CaptureOnly), the outbound upstream connections observe and
    /// census incoming frames but do not send the GameServer registration.
    /// </summary>
    public bool RegisterWithUpstreams { get; init; } = true;

    /// <summary>Outbound TCP Reconnect delay after a dropped upstream link.</summary>
    public int ReconnectDelayMs { get; init; } = 5000;

    /// <summary>
    /// ★ 2026-10-17 刀 1A-2：客户端 ↔ GS 线路密码层开关（默认 **开**，与真客户端一致）。
    /// 关掉只用于台架 —— 台架注入的是明文帧；生产环境关掉会让真客户端第一帧就失步。
    /// </summary>
    public bool UseTransportCipher { get; init; } = true;

    /// <summary>Rewrite policy, not a recovered S21 interval. Zero disables periodic saves.</summary>
    public int CharacterSaveIntervalMs { get; init; }

    public int CharacterSaveRetryIntervalMs { get; init; } = 1000;
    public int CharacterRequestTimeoutMs { get; init; } = 30_000;
    public int PendingSaveMemoryLimit { get; init; } = 1024;
    public int PendingSaveTtlMs { get; init; } = 300_000;
    public string PendingSaveDirectory { get; init; } = "runtime/character-saves";

    public static GameOptions Load(string configPath)
    {
        IniDocument ini = IniDocument.Load(configPath);
        const string section = "GameServerInfo";
        return new GameOptions
        {
            CommonConfigPath = ini.Get(section, "CommonConfigPath", "GameServerInfo - Common.dat"),
            RegisterWithUpstreams = ini.GetBoolean(section, "RegisterWithUpstreams", true),
            ReconnectDelayMs = ini.GetInt32(section, "ReconnectDelayMs", 5000),
            UseTransportCipher = ini.GetBoolean(section, "UseTransportCipher", true),
            CharacterSaveIntervalMs = Math.Max(0, ini.GetInt32(section, "CharacterSaveIntervalMs", 0)),
            CharacterSaveRetryIntervalMs = Math.Max(50, ini.GetInt32(section, "CharacterSaveRetryIntervalMs", 1000)),
            CharacterRequestTimeoutMs = Math.Max(100, ini.GetInt32(section, "CharacterRequestTimeoutMs", 30_000)),
            PendingSaveMemoryLimit = Math.Max(1, ini.GetInt32(section, "PendingSaveMemoryLimit", 1024)),
            PendingSaveTtlMs = Math.Max(1000, ini.GetInt32(section, "PendingSaveTtlMs", 300_000)),
            PendingSaveDirectory = ini.Get(section, "PendingSaveDirectory", "runtime/character-saves"),
        };
    }
}
