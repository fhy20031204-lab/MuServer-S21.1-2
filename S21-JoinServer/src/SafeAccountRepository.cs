using System.ComponentModel;
using Microsoft.Data.SqlClient;

namespace MuServer.JoinServer;

/// <summary>
/// Tells a caller whether a repository call has <b>silently failed</b>. The
/// decorator swallows database faults by design (report §三.2 / A-35: the session
/// must survive), so a caller that has to make a decision on the outcome — the
/// move-flag sweep, which must keep the record when
/// <c>WZ_DISCONNECT_MEMB</c> failed (report §四 D-3) — samples this counter
/// before and after the call instead of catching an exception that never comes.
/// </summary>
internal interface IDatabaseFailureProbe
{
    /// <summary>Total number of swallowed failures since start-up.</summary>
    long FailureCount { get; }

    /// <summary>
    /// F-6 (缺口总账 2026-10-26 §四) headless stand-in for the native GUI's
    /// <c>STANDBY/ACTIVE MODE</c> status panel: STANDBY while the most recent
    /// episode ended in a swallowed failure, ACTIVE once a call succeeded again.
    /// The value is mirrored into <c>runtime/status.json</c> so an operator on a
    /// headless box reads the same two states the original painted on its dialog.
    /// </summary>
    string DatabaseHealthMode { get; }
}

/// <summary>
/// Failure-isolating decorator over <see cref="IAccountRepository"/>: the native
/// <c>QueryManager</c> contract, applied to the managed rewrite.
/// <para>
/// WHY THIS TYPE EXISTS (report A-35, §三.2 / §六.5 — the mechanism was corrected
/// there, not the severity):
/// </para>
/// <para>
/// The native wraps every statement in <c>FUN_140016ea0</c> and only reports a
/// failure code to its caller (<c>C:16793-16867</c>; the per-SQLSTATE reconnect
/// retry is <c>C:16961-16970</c>). A failing query therefore never unwinds the
/// session: the connection object, the account's state record and the slot table
/// entry all survive a database hiccup.
/// </para>
/// <para>
/// The main-side rewrite had all 17 repository call sites naked
/// <c>await</c>s inside the per-connection receive loop. <see cref="SqlException"/>
/// is not in the typed catch list at <c>JoinServerHost.cs:250</c>, so it fell into
/// the catch-all at <c>:254</c> ("handler failed") — and the <c>finally</c> at
/// <c>:258-279</c> then unconditionally tore the connection down:
/// <c>_accounts.RemoveByOwner</c> + <c>CleanupSessionsAsync</c> +
/// <c>DeleteByServerCode</c> + <c>_servers.Remove</c> + <c>Dispose</c>. One database
/// blip = the whole GameServer's online state scattered: every one of its accounts
/// logged out, its hardware quota freed, its slot in the server table removed.
/// </para>
/// <para>
/// So the conversion is: business/DB failures are translated back into the native
/// failure semantics here (<c>bool -> false</c>, <c>string?/row? -> null</c>,
/// <c>int -> -1</c>, <c>void -> return</c>), and the Host is free to treat a failed
/// query as "no answer from the database" instead of as a protocol-level fault.
/// The failure is logged once, in the native <c>QueryManager</c> wording, and
/// counted for the bench.
/// </para>
/// <para>
/// Swallowed types are exactly the ones the Host cannot react to meaningfully:
/// <see cref="SqlException"/>,
/// <see cref="InvalidOperationException"/>,
/// <see cref="TimeoutException"/>,
/// <see cref="Win32Exception"/> (the base of <c>SocketException</c>),
/// <see cref="IOException"/>. Everything else — notably
/// <see cref="OperationCanceledException"/>, which is shutdown, not a DB fault —
/// keeps propagating.
/// </para>
/// </summary>
internal sealed class SafeAccountRepository : IAccountRepository, IDatabaseFailureProbe
{
    /// <summary>
    /// The statement each member runs, kept here so a swallowed failure can be
    /// logged with the SQL that produced it (the native <c>QueryManager</c> log line
    /// carries the statement text). Text is identical to
    /// <see cref="SqlAccountRepository"/>'s.
    /// </summary>
    private static readonly Dictionary<string, string> StatementText = new(StringComparer.Ordinal)
    {
        [nameof(IsHardwareBannedAsync)] = "SELECT Account FROM BanMacInfo WHERE HardwareId=@hwid",
        [nameof(GetPasswordHashAsync)] = "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=@account",
        [nameof(GetAccountRowAsync)] = "SELECT sno__numb,memb__pwd,bloc_code,memb_guid,memb___id FROM MEMB_INFO WHERE memb___id=@account",
        [nameof(GetAccountLevelAsync)] = "EXEC WZ_GetAccountLevel @account",
        [nameof(GetMembStatAsync)] = "SELECT IP,HWID FROM MEMB_STAT WHERE memb___id=@account",
        [nameof(GetAccountIndexAsync)] = "SELECT AccountIndex FROM AccountCharacter WHERE Id=@account",
        [nameof(ConnectMemberAsync)] = "EXEC WZ_CONNECT_MEMB @memb___id,@ServerName,@IP,@HarwareID",
        [nameof(DisconnectMemberAsync)] = "EXEC WZ_DISCONNECT_MEMB @memb___id,@ServerName,@IP,@HarwareID",
        [nameof(SetAccountLevelAsync)] = "EXEC WZ_SetAccountLevel @Account,@AccountLevel,@AccountExpireTime",
    };

    private readonly IAccountRepository _inner;
    private readonly ServerLog _log;

    private long _failureCount;
    private int _episodeFailures;
    private int _lastFailureQueries;
    private string _lastFailureMember = string.Empty;

    public SafeAccountRepository(IAccountRepository inner, ServerLog log)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Total number of swallowed repository failures since construction.</summary>
    public long FailureCount => Interlocked.Read(ref _failureCount);

    /// <summary>Number of repository calls swallowed since the last success.</summary>
    public int EpisodeFailures => Volatile.Read(ref _episodeFailures);

    /// <inheritdoc />
    public string DatabaseHealthMode => EpisodeFailures > 0 ? "STANDBY" : "ACTIVE";

    /// <summary>
    /// Size of the most recent failure episode: how many repository calls were
    /// swallowed before one of them succeeded again. The bench uses it to assert
    /// that a single database blip costs exactly the calls that were in flight, and
    /// that the session/connection teardown did NOT run (report A-35 verify).
    /// </summary>
    public int LastFailureQueries => Volatile.Read(ref _lastFailureQueries);

    /// <summary>Name of the member that failed last (diagnostics only).</summary>
    public string LastFailureMember => Volatile.Read(ref _lastFailureMember);

    public async Task<bool> IsHardwareBannedAsync(string hardwareId, CancellationToken cancellationToken)
    {
        try
        {
            bool result = await _inner.IsHardwareBannedAsync(hardwareId, cancellationToken).ConfigureAwait(false);
            OnSuccess();
            return result;
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(IsHardwareBannedAsync), exception);
            return false;
        }
    }

    public async Task<string?> GetPasswordHashAsync(string account, CancellationToken cancellationToken)
    {
        try
        {
            string? result = await _inner.GetPasswordHashAsync(account, cancellationToken).ConfigureAwait(false);
            OnSuccess();
            return result;
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(GetPasswordHashAsync), exception);
            return null;
        }
    }

    public async Task<AccountRow?> GetAccountRowAsync(string account, CancellationToken cancellationToken)
    {
        try
        {
            AccountRow? result = await _inner.GetAccountRowAsync(account, cancellationToken).ConfigureAwait(false);
            OnSuccess();
            return result;
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(GetAccountRowAsync), exception);
            return null;
        }
    }

    public async Task<AccountLevelRow?> GetAccountLevelAsync(string account, CancellationToken cancellationToken)
    {
        try
        {
            AccountLevelRow? result = await _inner.GetAccountLevelAsync(account, cancellationToken).ConfigureAwait(false);
            OnSuccess();
            return result;
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(GetAccountLevelAsync), exception);
            return null;
        }
    }

    public async Task<MembStatRow?> GetMembStatAsync(string account, CancellationToken cancellationToken)
    {
        try
        {
            MembStatRow? result = await _inner.GetMembStatAsync(account, cancellationToken).ConfigureAwait(false);
            OnSuccess();
            return result;
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(GetMembStatAsync), exception);
            return null;
        }
    }

    /// <summary>
    /// The query-failure state rides in <see cref="AccountIndexState.QueryFailed"/>,
    /// which head 0x40 treats exactly like <see cref="AccountIndexState.NoRow"/>
    /// (status 25, no record) — the distinction is for this log line only.
    /// JS26-04: a NULL column is NOT a failure and no longer lands here; it comes
    /// back from the inner repository as a real <c>Row(0)</c>.
    /// </summary>
    public async Task<AccountIndexLookup> GetAccountIndexAsync(string account, CancellationToken cancellationToken)
    {
        try
        {
            AccountIndexLookup result = await _inner.GetAccountIndexAsync(account, cancellationToken).ConfigureAwait(false);
            OnSuccess();
            return result;
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(GetAccountIndexAsync), exception);
            return AccountIndexLookup.QueryFailed;
        }
    }

    public async Task ConnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken)
    {
        try
        {
            await _inner.ConnectMemberAsync(account, serverName, ipAddress, hardwareId, cancellationToken).ConfigureAwait(false);
            OnSuccess();
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(ConnectMemberAsync), exception);
        }
    }

    public async Task DisconnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken)
    {
        try
        {
            await _inner.DisconnectMemberAsync(account, serverName, ipAddress, hardwareId, cancellationToken).ConfigureAwait(false);
            OnSuccess();
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(DisconnectMemberAsync), exception);
        }
    }

    public async Task SetAccountLevelAsync(string account, ushort level, uint expireTime, CancellationToken cancellationToken)
    {
        try
        {
            await _inner.SetAccountLevelAsync(account, level, expireTime, cancellationToken).ConfigureAwait(false);
            OnSuccess();
        }
        catch (Exception exception) when (IsSwallowed(exception))
        {
            OnFailure(nameof(SetAccountLevelAsync), exception);
        }
    }

    /// <summary>
    /// The five types the Host cannot act on. Everything else — cancellation above
    /// all — is a real fault and keeps unwinding.
    /// </summary>
    private static bool IsSwallowed(Exception exception) =>
        exception is SqlException
            or InvalidOperationException
            or TimeoutException
            or Win32Exception
            or IOException;

    private void OnSuccess() => Volatile.Write(ref _episodeFailures, 0);

    private void OnFailure(string member, Exception exception)
    {
        Interlocked.Increment(ref _failureCount);
        int episode = Interlocked.Increment(ref _episodeFailures);
        Volatile.Write(ref _lastFailureQueries, episode);
        Volatile.Write(ref _lastFailureMember, member);

        // Native QueryManager wording: the statement and the failure reason on one line.
        string detail = exception is SqlException sql && sql.Errors.Count > 0
            ? $" State={sql.Errors[0].State}"
            : string.Empty;
        string statement = StatementText.TryGetValue(member, out string? text) ? $" sql={text}" : string.Empty;

        try
        {
            _log.Warn($"[QueryManager] {member} failed: {exception.GetType().Name}: {exception.Message}{detail}{statement}");

            // F-6 (缺口总账 2026-10-26 §四): the native walks the ODBC diagnostic
            // area with SQLGetDiagRec and paints every record (the GUI panel being
            // the other half of that gap). The managed equivalent of the diag
            // record walk is SqlException.ErrorsCollection — emit one line per
            // record (SQL Server state / native error / message), so
            // a headless operator sees the same per-record detail. Cap at 8 to
            // keep a burst from flooding LOG_ACCOUNT.
            if (exception is SqlException sqlException)
            {
                int emitted = 0;
                foreach (SqlError error in sqlException.Errors.Cast<SqlError>())
                {
                    if (emitted++ >= 8)
                    {
                        _log.Warn($"[QueryManager] diag[{emitted}..] truncated ({sqlException.Errors.Count} records total)");
                        break;
                    }

                    _log.Warn(
                        $"[QueryManager] diag[{emitted - 1}] state={error.State} native={error.Number} " +
                        $"severity={error.Class} line={error.LineNumber} {error.Message}".TrimEnd());
                }
            }
        }
        catch (Exception)
        {
            // Logging a swallowed failure must never become a second failure.
        }
    }
}
