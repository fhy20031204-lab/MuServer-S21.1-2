using System.Globalization;
using Microsoft.Data.SqlClient;

namespace MuServer.JoinServer;

/// <summary>
/// SqlClient implementation of the recovered JoinServer statements. The
/// native server talks ODBC ("DRIVER=SQL Server;Server=%s;DATABASE=%s;...")
/// through DSN "MuOnline"; we keep the statement text identical and take the
/// endpoint from JoinServerOptions instead.
/// </summary>
internal sealed class SqlAccountRepository : IAccountRepository
{
    private readonly string _connectionString;

    /// <summary>
    /// G13②（2026-11-04，联动台账跨服共用坑②）：<c>DbUser</c> 与 <c>DbPassword</c>
    /// **同时为空** ⇒ Windows 集成认证（Integrated Security=true），而不是拼
    /// 空凭据的 SQL 认证。判据与 DS 侧 <c>DbConnectionString.Integrated</c> 同源：
    /// 发行包各服 ini 都没有 USER/PASS 键，而原版同机真落库（2026-11-03 DS 动态抓包轮；
    /// JS 原版 ODBC 串模板 <c>…UID=%s;PWD=%s;</c> C:16830 同形）⇒ 原版空凭据形态就是集成认证，
    /// 2026-11-04 本机 <c>sqlcmd -S "localhost,1433" -E</c> 实测可读 MuOnline.MEMB_INFO。
    /// 显式给了 UID 或 PWD 之一时仍按 SQL 认证（口令缺失不静默降级）。
    /// </summary>
    internal static string BuildConnectionString(JoinServerOptions options)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = options.DbServer,
            InitialCatalog = options.Database,
            TrustServerCertificate = true,
            ConnectTimeout = 5,
        };
        if (IsIntegratedAuth(options))
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.UserID = options.DbUser;
            builder.Password = options.DbPassword;
        }
        return builder.ConnectionString;
    }

    /// <summary>双空凭据 ⇒ 集成认证（见 <see cref="BuildConnectionString"/>）。</summary>
    internal static bool IsIntegratedAuth(JoinServerOptions options) =>
        string.IsNullOrEmpty(options.DbUser) && string.IsNullOrEmpty(options.DbPassword);

    public SqlAccountRepository(JoinServerOptions options)
    {
        _connectionString = BuildConnectionString(options);
    }

    public async Task<bool> IsHardwareBannedAsync(string hardwareId, CancellationToken cancellationToken)
    {
        const string text = "SELECT Account FROM BanMacInfo WHERE HardwareId=@hwid";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@hwid", hardwareId);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> GetPasswordHashAsync(string account, CancellationToken cancellationToken)
    {
        const string text = "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=@account";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@account", account);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (reader.IsDBNull(0))
        {
            return string.Empty;
        }

        object value = reader.GetValue(0);
        return value switch
        {
            byte[] bytes => Convert.ToHexString(bytes),
            string text2 => text2,
            _ => value.ToString() ?? string.Empty,
        };
    }

    public async Task<AccountRow?> GetAccountRowAsync(string account, CancellationToken cancellationToken)
    {
        const string text =
            "SELECT sno__numb,memb__pwd,bloc_code,memb_guid,memb___id FROM MEMB_INFO WHERE memb___id=@account";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@account", account);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        string serial = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
        object password = reader.IsDBNull(1) ? string.Empty : reader.GetValue(1);
        byte blocCode = reader.IsDBNull(2) ? (byte)0 : Convert.ToByte(reader.GetValue(2));
        int guid = reader.IsDBNull(3) ? 0 : reader.GetInt32(3);
        string accountId = reader.IsDBNull(4) ? account : reader.GetString(4);
        return new AccountRow(
            serial,
            blocCode,
            password switch
            {
                byte[] bytes => Convert.ToHexString(bytes),
                string s => s,
                _ => string.Empty,
            },
            guid,
            accountId);
    }

    public async Task<AccountLevelRow?> GetAccountLevelAsync(string account, CancellationToken cancellationToken)
    {
        const string text = "EXEC WZ_GetAccountLevel @account";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@account", account);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        ushort level = reader.IsDBNull(0) ? (ushort)0xFFFF : Convert.ToUInt16(reader.GetValue(0));
        string expire = reader.IsDBNull(1) ? string.Empty : FormatExpireDate(reader.GetValue(1));
        return new AccountLevelRow(level, expire);
    }

    /// <summary>
    /// Renders the AccountExpireDate column exactly the way the original server
    /// puts it on the wire: <c>yyyy-MM-dd HH:mm:ss</c>, 19 characters.
    /// </summary>
    /// <para>
    /// The column is a SQL datetime. A plain <c>Convert.ToString</c> goes through
    /// the current culture and yields strings such as <c>1900/1/1 0:00:00</c>, which
    /// is what the live A/B caught: the rewrite sent 0x2F ('/') where the original
    /// sent 0x2D ('-') and dropped the zero padding. Both the width and the
    /// separator matter because the field is a fixed 20-byte slot in the response.
    /// </para>
    private static string FormatExpireDate(object? value) => value switch
    {
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        null => string.Empty,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    /// <summary>
    /// <c>SELECT IP,HWID FROM MEMB_STAT WHERE memb___id='%s'</c> — read only by
    /// the head-0x40 restore path (native <c>sub_14000D480</c>), which copies IP
    /// into a 16-byte field and HWID into a 74-byte field of its connect cache
    /// before running the duplicate-hardware check.
    /// </summary>
    public async Task<MembStatRow?> GetMembStatAsync(string account, CancellationToken cancellationToken)
    {
        const string text = "SELECT IP,HWID FROM MEMB_STAT WHERE memb___id=@account";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@account", account);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        string ip = reader.IsDBNull(0)
            ? string.Empty
            : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty;
        string hwid = reader.IsDBNull(1)
            ? string.Empty
            : Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture) ?? string.Empty;
        return new MembStatRow(ip, hwid);
    }

    /// <summary>
    /// <c>SELECT AccountIndex FROM AccountCharacter WHERE Id='%s'</c> (native
    /// <c>C:9283-9284</c>) — the <b>only</b> place in the whole recovered dump that
    /// reads AccountIndex; head 0x04 reuses the value already in the record instead
    /// of querying again (report §七.9, correction of
    /// <c>JoinServerHost.cs:782-784</c>).
    /// <para>
    /// Return contract (JS26-04): the three states are kept APART.
    /// <see cref="AccountIndexState.NoRow"/> means the fetch yielded no row (native
    /// <c>C:9285-9292</c> jumps to the 0x19 (=25) failure response and never builds
    /// a state record). A row whose column is NULL is returned as
    /// <see cref="AccountIndexState.Row"/> with index 0 — the native runs the
    /// column through <c>atoi</c> and <c>atoi("")=0</c>, so the record IS built.
    /// The former revision collapsed both into <c>-1</c>, which made the rewrite
    /// refuse accounts the original accepted.
    /// </para>
    /// </summary>
    public async Task<AccountIndexLookup> GetAccountIndexAsync(string account, CancellationToken cancellationToken)
    {
        const string text = "SELECT AccountIndex FROM AccountCharacter WHERE Id=@account";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@account", account);
        object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        // ExecuteScalar: null = no row at all (SQL_NO_DATA), DBNull.Value = the row
        // exists but the column is NULL. The native folds ONLY the second case
        // through atoi("")=0; the first jumps to the status-25 label. Collapsing
        // the two is exactly the JS26-04 defect.
        return value switch
        {
            null => AccountIndexLookup.NoRow,
            DBNull => AccountIndexLookup.Row(0), // atoi("") = 0 -> the record IS built
            int index => AccountIndexLookup.Row(index),
            _ => AccountIndexLookup.Row(Convert.ToInt32(value, CultureInfo.InvariantCulture)),
        };
    }

    /// <summary>
    /// <c>EXEC WZ_CONNECT_MEMB '%s','%s','%s','%s'</c> — native argument order is
    /// (account, ServerName, IP, HardwareID).
    /// <para>
    /// The stored procedure's parameters are <c>@memb___id</c>, <c>@ServerName</c>,
    /// <c>@IP</c> and <c>@HarwareID</c> (the typo is the original's). The rewrite
    /// used to send <c>@account,@ip,@server,@serial</c>: none of those names
    /// match, so SqlClient fell back to POSITIONAL binding and wrote the server
    /// name into MEMB_STAT.IP, the IP into ServerName and the serial into HWID.
    /// Live A/B caught it — MEMB_STAT.IP held "GameServer".
    /// </para>
    /// </summary>
    public async Task ConnectMemberAsync(
        string account,
        string serverName,
        string ipAddress,
        string hardwareId,
        CancellationToken cancellationToken)
    {
        const string text = "EXEC WZ_CONNECT_MEMB @memb___id,@ServerName,@IP,@HarwareID";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@memb___id", account);
        command.Parameters.AddWithValue("@ServerName", serverName);
        command.Parameters.AddWithValue("@IP", ipAddress);
        command.Parameters.AddWithValue("@HarwareID", hardwareId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Same parameter contract as <see cref="ConnectMemberAsync"/>.</summary>
    public async Task DisconnectMemberAsync(
        string account,
        string serverName,
        string ipAddress,
        string hardwareId,
        CancellationToken cancellationToken)
    {
        const string text = "EXEC WZ_DISCONNECT_MEMB @memb___id,@ServerName,@IP,@HarwareID";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@memb___id", account);
        command.Parameters.AddWithValue("@ServerName", serverName);
        command.Parameters.AddWithValue("@IP", ipAddress);
        command.Parameters.AddWithValue("@HarwareID", hardwareId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetAccountLevelAsync(string account, ushort level, uint expireTime, CancellationToken cancellationToken)
    {
        // The proc's parameters are @Account / @AccountLevel / @AccountExpireTime.
        const string text = "EXEC WZ_SetAccountLevel @Account,@AccountLevel,@AccountExpireTime";
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(text, connection);
        command.Parameters.AddWithValue("@Account", account);
        // ushort has no SqlDbType inference in SqlClient ("The parameter data type
        // of UInt16 is invalid"), so it must land as int — the proc's own type.
        command.Parameters.AddWithValue("@AccountLevel", (int)level);
        // u32 on the wire (request +0x14): keep it unsigned so a value above int.MaxValue / a negative-looking DWORD is not silently changed.
        command.Parameters.AddWithValue("@AccountExpireTime", unchecked((int)expireTime));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
