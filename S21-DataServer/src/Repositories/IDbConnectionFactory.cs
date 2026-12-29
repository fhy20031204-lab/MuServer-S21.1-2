using System.Data;
using System.Data.Odbc;
using System.Text.RegularExpressions;

namespace MuServer.DataServer.Repositories;

internal interface IDbConnectionFactory
{
    IDbConnection Create();
    string ConnectionString { get; }
    bool IsAvailable { get; }
}

internal sealed class NullDbConnectionFactory : IDbConnectionFactory
{
    public string ConnectionString => "capture-only://no-db";
    public IDbConnection Create() => throw new InvalidOperationException("CaptureOnly=1 — no DB writes in census mode.");
    public bool IsAvailable => false;
}

/// <summary>
/// 连接串组装 / 脱敏（U 轮 2026-10-25，P2-2 落地）。纯函数、无副作用，自测可直接断言。
///
/// <para><b>两条路径</b>：</para>
/// <list type="number">
///   <item><b>DSN 路径</b>：<c>DbUseDsn</c> 且 <c>DataServerODBC</c> 非空 ⇒
///     <c>DSN={..};UID={..};PWD={..};</c>；只有显式 <c>DbDatabase</c> 才附加 Database 覆盖项。</item>
///   <item><b>直接连接路径</b>：<c>DbUseDsn=0</c> ⇒
///     <c>Driver={DbDriver};Server={DbServer};Database={..};UID={..};PWD={..};</c>。</item>
/// </list>
/// <para>直接连接模式是代码选项的默认模式；<see cref="DataServerOptions.Load"/> 对原版式
/// 未写 <c>DbUseDsn</c> 的 ini 采用 DSN 兼容模式。</para>
/// </summary>
internal static class DbConnectionString
{
    /// <summary>无 DSN 路径的缺省 ODBC 驱动名（Windows 自带 SQL Server 驱动；部署机可改 ini <c>DbDriver</c>）。</summary>
    public const string DefaultDriver = "SQL Server";

    /// <summary>PWD=… 整段脱敏（只保留键名）。<c>PWD</c> 必须在串首或 <c>;</c> 之后，避免误伤 <c>OLDPWD=</c> 之类。</summary>
    private static readonly Regex PasswordSegment = new(
        @"(?<=^|;)\s*PWD\s*=[^;]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// 是否使用已配置 DSN。代码直接构造 options 时默认直接连接；Load 会兼容原版式 ini，
    /// 其中 DataServerODBC 是 DSN 名，除非显式写 DbUseDsn=0。
    /// </summary>
    public static bool UsesDsn(DataServerOptions options) =>
        options.DbUseDsn && !string.IsNullOrWhiteSpace(options.OdbcDsn);

    /// <summary>生效的 ODBC 驱动名（<c>DbDriver</c> 空白时回退 <see cref="DefaultDriver"/>）。</summary>
    public static string DriverName(DataServerOptions options) =>
        string.IsNullOrWhiteSpace(options.DbDriver) ? DefaultDriver : options.DbDriver.Trim().Trim('{', '}');

    /// <summary>
    /// UID 与 PWD **都为空** ⇒ 发 <c>Trusted_Connection=yes</c>（Windows 集成认证），而不是
    /// <c>UID=;PWD=;</c>。判据：发行包 <c>MUS2026\SERVER\DataServer\DataServer.ini</c> 只有
    /// <c>DataServerODBC/DataServerPort/Restore*/…Path</c> 族，**没有任何 USER/PASS 键**，而原版 DS 在同机
    /// 能真落库（2026-11-03 动态抓包轮）⇒ 原版的空凭据形态就是集成认证。显式写了 UID 或 PWD 之一时
    /// 仍按 SQL 认证拼串（口令缺失照旧由部署机/环境变量补，不静默降级）。
    /// </summary>
    public static bool Integrated(DataServerOptions options) =>
        string.IsNullOrEmpty(options.DbUser) && string.IsNullOrEmpty(options.DbPassword);

    private static string AuthSegment(DataServerOptions options) =>
        Integrated(options) ? "Trusted_Connection=yes;"
                            : $"UID={options.DbUser};PWD={options.DbPassword};";

    /// <summary>组装实际连接串（两条路径之一 × 两种认证形态）。</summary>
    public static string Build(DataServerOptions options) => UsesDsn(options)
        ? $"DSN={options.OdbcDsn};" + AuthSegment(options) +
          (options.DsnDatabaseOverride ? $"Database={options.Database};" : string.Empty)
        : $"Driver={{{DriverName(options)}}};Server={options.DbServer};Database={options.Database};" +
          AuthSegment(options);

    /// <summary>
    /// 日志/status 用脱敏串：<c>PWD=abc</c> → <c>PWD=***</c>。返回新串，**入参不被修改**
    /// （口令绝不出现在日志里；自测钉死这两点）。
    /// </summary>
    public static string Redact(string connectionString) =>
        string.IsNullOrEmpty(connectionString) ? connectionString : PasswordSegment.Replace(connectionString, "PWD=***");

    /// <summary>探针/启动日志的人类可读描述（不含任何凭据；认证形态要看得出来，别把集成认证报成"空口令"）。</summary>
    public static string Describe(DataServerOptions options) =>
        (UsesDsn(options) ? $"dsn={options.OdbcDsn}"
                          : $"driver={{{DriverName(options)}}} server={options.DbServer} database={options.Database}")
        + (Integrated(options) ? " auth=integrated" : " auth=sql");
}

/// <summary>
/// Live DB connection via ODBC. The selected mode depends on construction/configuration.
/// <list type="bullet">
/// <item>Directly constructed options default to direct driver/server/database connection.</item>
/// <item>Loaded native-style ini defaults to DSN; <c>DbUseDsn=0</c> explicitly selects direct mode.</item>
/// </list>
/// </summary>
internal sealed class SqlConnectionFactory : IDbConnectionFactory
{
    private readonly DataServerOptions _options;
    public SqlConnectionFactory(DataServerOptions options) => _options = options;

    public string ConnectionString => DbConnectionString.Build(_options);

    public bool IsAvailable => true;

    public IDbConnection Create()
    {
        for (int attempt = 0; ; attempt++)
        {
            var conn = new OdbcConnection(ConnectionString)
            { ConnectionTimeout = _options.DbConnectionTimeoutSeconds };
            try
            {
                conn.Open();
                return conn;
            }
            catch (OdbcException error) when (attempt < _options.DbConnectRetryCount && IsTransientConnectFailure(error))
            {
                conn.Dispose();
                Thread.Sleep(100 * (attempt + 1));
            }
            catch
            {
                conn.Dispose();
                throw;
            }
        }
    }

    private static bool IsTransientConnectFailure(OdbcException error) =>
        error.Errors.Cast<OdbcError>().Any(item => item.SQLState.StartsWith("08", StringComparison.Ordinal)
            || item.SQLState is "HYT00" or "HYT01");
}
