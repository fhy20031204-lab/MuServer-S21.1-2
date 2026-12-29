namespace MuServer.JoinServer;

/// <summary>
/// Database contract of the native JoinServer. Every member mirrors one
/// recovered SQL statement (see function_string_map of JoinServerRecovered):
/// the exact statement text is kept so behaviour can be diffed against the
/// original with SQL profiling.
/// </summary>
internal interface IAccountRepository
{
    Task<bool> IsHardwareBannedAsync(string hardwareId, CancellationToken cancellationToken);

    Task<string?> GetPasswordHashAsync(string account, CancellationToken cancellationToken);

    Task<AccountRow?> GetAccountRowAsync(string account, CancellationToken cancellationToken);

    Task<AccountLevelRow?> GetAccountLevelAsync(string account, CancellationToken cancellationToken);

    /// <summary>
    /// <c>SELECT IP,HWID FROM MEMB_STAT WHERE memb___id='%s'</c> — only the
    /// head-0x40 restore path reads it, to recover the address and hardware id
    /// recorded by the previous session.
    /// </summary>
    Task<MembStatRow?> GetMembStatAsync(string account, CancellationToken cancellationToken);

    /// <summary>
    /// <c>SELECT AccountIndex FROM AccountCharacter WHERE Id='%s'</c> — the single
    /// AccountIndex read in the native (head 0x40, <c>C:9283-9284</c>; report §七.9).
    /// <para>
    /// <b>Return contract (JS26-04):</b> <see cref="AccountIndexState.NoRow"/> =
    /// "AccountCharacter has no row" and <see cref="AccountIndexState.QueryFailed"/>
    /// = "the query failed" (through <see cref="SafeAccountRepository"/>). Both make
    /// head 0x40 answer status 25 and not create a state record
    /// (<c>C:9285-9292</c>); see report §三.10 / D-05 and defect D-JS-5. A row whose
    /// column is NULL comes back as <see cref="AccountIndexState.Row"/> with index 0
    /// — the native <c>atoi("")=0</c> reading, which DOES build the record.
    /// </para>
    /// </summary>
    Task<AccountIndexLookup> GetAccountIndexAsync(string account, CancellationToken cancellationToken);

    /// <summary>
    /// Argument order mirrors the native call site and the proc's own parameter
    /// list: (account, ServerName, IP, HardwareID). Getting this wrong silently
    /// transposes columns in MEMB_STAT.
    /// </summary>
    Task ConnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken);

    Task DisconnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken);

    Task SetAccountLevelAsync(string account, ushort level, uint expireTime, CancellationToken cancellationToken);
}

/// <summary>
/// One <c>MEMB_INFO</c> row as head 0x40 reads it
/// (<c>SELECT sno__numb,memb__pwd,bloc_code,memb_guid,memb___id</c>).
/// <para>
/// Head 0x40 has to carry all of these into the account state record it builds:
/// <see cref="SerialNumber"/> -> <c>record+0x30</c>-side serial,
/// <see cref="Password"/> -> <c>record+0x48</c> (the copy the plaintext login
/// branch later compares against, writer <c>C:9226-9234</c> / reader
/// <c>C:7797</c>), <see cref="MemberGuid"/> -> <c>record+0xB4</c>
/// (<c>memb_guid</c>, read by <c>atoi</c> on the same path, <c>C:9236-9242</c>),
/// <see cref="BlocCode"/> -> the <c>bloc_code==1</c> rejection.
/// </para>
/// </summary>
/// <summary>
/// Three-state outcome of <c>SELECT AccountIndex FROM AccountCharacter</c>
/// (JS26-04, 缺口总账 2026-10-26 §二).
/// <para>
/// The old <c>int</c> contract overloaded "no row" and "row exists but the
/// column is NULL" into one <c>-1</c>, and head 0x40 refused BOTH with status 25.
/// The native does not: <c>C:9283-9295</c> feeds the column through
/// <c>atoi</c>, and <c>atoi("")</c> is <c>0</c> — a NULL column therefore still
/// builds the record (with +0x40 = 0), while a MISSING row jumps to the 0x19
/// (=25) failure label and builds nothing (<c>C:9285-9292</c>). Collapsing the
/// two cases split the same account into two behaviours: the rewrite answered
/// <c>[46]=25</c> where the original answered 1 and created the record.
/// </para>
/// </summary>
internal enum AccountIndexState
{
    /// <summary>A row was fetched; <see cref="AccountIndexLookup.Index"/> is the column value (NULL already folded to 0).</summary>
    Row,

    /// <summary>SQLFetch returned SQL_NO_DATA: AccountCharacter has no row for the account.</summary>
    NoRow,

    /// <summary>The query itself failed (SafeAccountRepository); the call site treats it like <see cref="NoRow"/> but the log differs.</summary>
    QueryFailed,
}

/// <summary>Carries one <see cref="AccountIndexState"/> plus the folded column value.</summary>
internal readonly record struct AccountIndexLookup(AccountIndexState State, int Index)
{
    public static AccountIndexLookup Row(int index) => new(AccountIndexState.Row, index);

    public static AccountIndexLookup NoRow => new(AccountIndexState.NoRow, 0);

    public static AccountIndexLookup QueryFailed => new(AccountIndexState.QueryFailed, 0);

    /// <summary>
    /// False only when the native would NOT have built the record: no row, or a
    /// failed query. A row whose column is NULL builds the record with index 0
    /// (native <c>atoi("")=0</c>) — that is the JS26-04 fix.
    /// </summary>
    public bool BuildsRecord => State == AccountIndexState.Row;
}

internal sealed record AccountRow(
    string SerialNumber,
    byte BlocCode,
    /// <summary><c>MEMB_INFO.memb__pwd</c> — lands in the record at <c>+0x48</c>.</summary>
    string Password,
    /// <summary><c>MEMB_INFO.memb_guid</c> — lands in the record at <c>+0xB4</c>.</summary>
    int MemberGuid,
    string AccountId);

internal sealed record AccountLevelRow(ushort AccountLevel, string AccountExpireDate);

internal sealed record MembStatRow(string IpAddress, string HardwareId);

internal sealed class OfflineAccountRepository : IAccountRepository
{
    public Task<bool> IsHardwareBannedAsync(string hardwareId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<string?> GetPasswordHashAsync(string account, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<AccountRow?> GetAccountRowAsync(string account, CancellationToken cancellationToken) => Task.FromResult<AccountRow?>(null);

    public Task<AccountLevelRow?> GetAccountLevelAsync(string account, CancellationToken cancellationToken) => Task.FromResult<AccountLevelRow?>(null);

    public Task<MembStatRow?> GetMembStatAsync(string account, CancellationToken cancellationToken) => Task.FromResult<MembStatRow?>(null);

    public Task<AccountIndexLookup> GetAccountIndexAsync(string account, CancellationToken cancellationToken) =>
        Task.FromResult(AccountIndexLookup.NoRow);

    public Task ConnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SetAccountLevelAsync(string account, ushort level, uint expireTime, CancellationToken cancellationToken) => Task.CompletedTask;
}
