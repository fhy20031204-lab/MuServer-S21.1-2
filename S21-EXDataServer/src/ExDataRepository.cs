using Microsoft.Data.SqlClient;

namespace MuServer.EXDataServer;

/// <summary>
/// Database contract of the native EXDataServer friend family
/// (取证-A §0.4: the native ODBC executor binds the first result-set column and
/// <c>atoi</c>s it, then compares against per-handler constants - so every method
/// here returns that column as an int, never a rows-affected count).
///
/// Return conventions the handlers depend on:
///   -1 = statement failed or the procedure returned no row (native logs
///        "error-L3 ..." and falls through to its result-0 branch);
///   otherwise the procedure's first column, unmodified, so the handler can apply
///   the native mapping (0x63: {0,8}->ok, 0x64: 1/2/other, 0x65: 1 and 5 both ok).
/// </summary>
/// <summary>One T_FriendMail row of the 92-byte 0x71 push (sub_140005480).</summary>
internal sealed record FriendMailSummary(int MemoIndex, string FriendName, string WDate, string Subject, int BRead);

/// <summary>One T_FriendMail row as returned by the 0x72 read (sub_140007230).</summary>
internal sealed record FriendMailContent(int BRead, byte Dir, byte Act, byte[] Photo, string Memo);

internal interface IExDataRepository
{
    /// <summary>
    /// sub_140005360: SELECT GUID, MemoTotal FROM T_FriendMain - BOTH columns; MemoTotal
    /// feeds the roster answer's [17] (复查卷 A N2: reading only the first column left the
    /// byte without a data source). Guid &lt; 0 = no row / statement failed.
    /// </summary>
    Task<(int Guid, byte MemoTotal)> GetUserGuidAsync(string name, CancellationToken cancellationToken);

    Task<IReadOnlyList<(string FriendName, bool Deleted)>> GetFriendListAsync(int guid, CancellationToken cancellationToken);

    Task<bool> UserGuidCreateAsync(string name, CancellationToken cancellationToken);

    Task<int> WaitFriendAddAsync(string name, string friendName, CancellationToken cancellationToken);

    Task<int> WaitFriendDelAsync(string name, string friendName, CancellationToken cancellationToken);

    Task<int> FriendAddAsync(string name, string friendName, CancellationToken cancellationToken);

    Task<int> FriendDelAsync(string name, string friendName, CancellationToken cancellationToken);

    /// <summary>First pending "someone wants to add you" name, for the 0x61 notify; null when none.</summary>
    Task<string?> GetWaitFriendRequesterAsync(int guid, CancellationToken cancellationToken);

    /// <summary>sub_140005480: every T_FriendMail row of the guid (no bRead filter - the native pushes all rows).</summary>
    Task<IReadOnlyList<FriendMailSummary>> GetMailListAsync(int guid, CancellationToken cancellationToken);

    /// <summary>sub_140007230 read side: SELECT bRead, Dir, Act, Photo, Memo; null = no row.</summary>
    Task<FriendMailContent?> ReadMailAsync(int guid, int memoIndex, CancellationToken cancellationToken);

    /// <summary>sub_140007230 write-back: UPDATE T_FriendMail SET bRead = 1.</summary>
    Task MarkMailReadAsync(int guid, int memoIndex, CancellationToken cancellationToken);

    /// <summary>
    /// sub_140005800: WZ_WriteMail + the Photo/Memo UPDATEs. Returns the MemoIndex (>= 0)
    /// on success, or the native negative verdicts: -1 generic fail, -2 (proc 5),
    /// -3 (proc 2/3), -4 invalid name, -6 (proc 6).
    /// </summary>
    Task<int> WriteMailAsync(
        string fromName,
        string toName,
        string subject,
        byte flag64,
        byte flag65,
        byte[] photo,
        string body,
        CancellationToken cancellationToken);

    /// <summary>sub_140006F70: EXEC WZ_DelMail; 1 = deleted, 0 = procedure verdict != 1, -1 = failed.</summary>
    Task<int> DeleteMailAsync(string name, int memoIndex, CancellationToken cancellationToken);

    // ------------------------------------------------------------------
    // Personal shop (0x7C family). Column access in the native is BY NAME
    // (sub_140022730, case-insensitive) and every column is bound as a string that is then
    // atoi'd, so "column missing" (-1) and "column empty" (0) are two distinct sentinels
    // that <see cref="QueryAsync"/> preserves.
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_14001A140:330 / 14001AC90:38 / 14001B660:22 / 14001D630:26 /
    /// <c>SELECT * FROM PersonalShopRenewalList WHERE Account=</c>...
    /// Returns the row's 2880-byte Items blob; null when there is no row.
    /// </summary>
    Task<byte[]?> LoadShopItemsAsync(string account, string name, CancellationToken cancellationToken);

    /// <summary>The same row addressed by the index pair the 0x7C/0x00 request carries.</summary>
    Task<byte[]?> LoadShopItemsByIndexAsync(long characterIndex, long accountIndex, CancellationToken cancellationToken);

    /// <summary>
    /// sub_14001A140:371-382 - <c>INSERT INTO PersonalShopRenewalList
    /// (Account,Name,ShopName,Status,Items,SellType,CharacterIndex,AccountIndex)</c>.
    /// The native hard-codes ShopName = "Sell Item" and Status = 0 on this path.
    /// </summary>
    Task<int> InsertShopRowAsync(
        string account,
        string name,
        string shopName,
        byte[] items,
        long characterIndex,
        long accountIndex,
        CancellationToken cancellationToken);

    /// <summary>sub_14001AC90:341 / 14001D630:319 - <c>UPDATE ... SET Items=? WHERE Account/Name</c>.</summary>
    Task<int> UpdateShopItemsAsync(string account, string name, byte[] items, CancellationToken cancellationToken);

    /// <summary>sub_14001A140:396-435 - <c>UPDATE ... SET Items=? WHERE CharacterIndex/AccountIndex</c>.</summary>
    Task<int> UpdateShopItemsByIndexAsync(long characterIndex, long accountIndex, byte[] items, CancellationToken cancellationToken);

    /// <summary>sub_14001B660:129-138 - <c>UPDATE ... SET ShopName=?,SellType=%d WHERE Account/Name</c>.</summary>
    Task<int> UpdateShopProfileAsync(string account, string name, string shopName, byte sellType, CancellationToken cancellationToken);

    /// <summary>
    /// sub_14001B940:128/175 - <c>SELECT * FROM CashShopData WHERE AccountID='%s'</c>, the three
    /// economy columns as the native reads them (WCoinC / WCoinP / GoblinPoint). Null = no row.
    /// </summary>
    Task<CashShopBalance?> LoadCashShopAsync(string accountId, CancellationToken cancellationToken);

    /// <summary>
    /// EX30-02 wallet authority. Atomically applies the three CashShopData deltas for one
    /// account. A negative delta is a conditional debit: the statement's WHERE keeps every
    /// resulting column &gt;= 0, so an insufficient balance (or a missing row) touches no row
    /// and returns false. Positive deltas are credits; a credit for an account without a row
    /// inserts one (the native DS wallet handlers INSERT zero rows on demand), and each column
    /// clamps at int.MaxValue instead of overflowing. All three deltas are applied in one
    /// statement - callers pass exactly one non-zero delta per personal-shop movement.
    /// </summary>
    Task<bool> AdjustCashShopAsync(
        string accountId,
        int deltaWCoinC,
        int deltaWCoinP,
        int deltaGoblinPoint,
        CancellationToken cancellationToken);

    /// <summary>
    /// EX30-01/02 settlement ledger: appends one Reserve/Settle/Refund/Deliver row. The
    /// (ReserveKey, Kind) pair is the idempotency key - duplicate appends of the same pair are a
    /// no-op.
    /// </summary>
    Task RecordShopWalletLedgerAsync(ShopWalletLedgerEntry entry, CancellationToken cancellationToken);

    /// <summary>
    /// EX30-01 atomic wallet movement: applies ONE CashShopData movement and journals its ledger
    /// row on the same connection inside one transaction, so a Reserve/Settle/Refund row can
    /// never exist without its funds movement and the movement can never double-apply (the
    /// (ReserveKey, Kind) pair is pre-checked and backed by the unique index of sql/003).
    /// Kind='Reserve' is a fail-closed conditional debit of <paramref name="walletAccount"/>
    /// (insufficient balance or missing row touches nothing and returns false); every other kind
    /// is a credit that clamps at int.MaxValue and inserts the wallet row on demand. A SQL
    /// failure rolls the whole thing back and returns false with no partial state.
    /// </summary>
    Task<bool> ApplyShopWalletMovementAsync(
        ShopWalletLedgerEntry entry,
        string walletAccount,
        int deltaWCoinC,
        int deltaWCoinP,
        int deltaGoblinPoint,
        CancellationToken cancellationToken);

    /// <summary>
    /// EX30-01 startup recovery: every Reserve row that has neither a Settle nor a Refund row
    /// with the same ReserveKey. These are debits whose purchase flow died with the previous
    /// process; the host refunds them before accepting traffic.
    /// </summary>
    Task<IReadOnlyList<ShopWalletReserve>> LoadOpenShopWalletReservesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// EX-W02: hands one purchase's goods over AND appends its Deliver marker in ONE transaction.
    ///
    /// Before this method existed the three item writes (PentagramJewel / WingCoreItem /
    /// GremoryCase) ran as independent statements and the Deliver row was appended afterwards:
    /// a crash in that window left goods handed over with no marker, so the startup recovery
    /// refunded the buyer and the sale paid out twice (items AND money). Committing the marker
    /// with the goods makes the row a reliable statement about what the buyer holds - either the
    /// whole delivery exists (marker + items) or none of it does, and the open Reserve is then
    /// classified correctly by <see cref="LoadOpenShopWalletReservesAsync"/>.
    ///
    /// Every statement runs on one connection inside one transaction; any failure rolls back and
    /// returns a non-committed outcome, so the caller must not answer success.
    /// </summary>
    Task<ShopDeliveryOutcome> DeliverShopPurchaseAsync(
        ShopDeliveryBatch batch,
        ShopWalletLedgerEntry deliverMarker,
        CancellationToken cancellationToken);

    /// <summary>
    /// sub_14001CA00:314 - <c>SELECT TOP 1 ... FROM PentagramJewel ... ORDER BY [Index] DESC</c>; -1 = no row.
    /// Used after ItemDefinitionCatalog classifies the sold item as group 25.
    /// </summary>
    Task<int> NextPentagramIndexAsync(string account, string name, int type, CancellationToken cancellationToken);

    /// <summary>sub_14001CA00:356-380 - the 19-column PentagramJewel INSERT during settlement.</summary>
    Task<int> InsertPentagramJewelAsync(string account, string name, int type, byte[] record, CancellationToken cancellationToken);

    /// <summary>sub_14001CA00:404 - <c>UPDATE WingCoreItem SET lastCharacterIndex=%I64d WHERE coreSerial=%I64d</c>.</summary>
    Task<int> UpdateWingCoreAsync(long coreSerial, long lastCharacterIndex, CancellationToken cancellationToken);

    /// <summary>sub_140019F30 - <c>EXEC GremoryCaseAddItem</c>; returns (ItemGUID, AuthCode) or null. The two int64 slots pass the caller's own pair through (see the implementation note).</summary>
    Task<(int ItemGuid, int AuthCode)?> AddGremoryCaseItemAsync(
        string account,
        string name,
        long firstInt64,
        long secondInt64,
        byte[] item,
        CancellationToken cancellationToken);

    // ------------------------------------------------------------------
    // Party matching (0xA4 family) + the WZ_DeleteWaitPartyMatchingList cleanup
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_140002730:44 / sub_140003FC0:156 - <c>EXEC WZ_DeleteWaitPartyMatchingList '%s'</c>.
    /// Unconditional on both disconnect paths; an absent row is a no-op.
    /// </summary>
    Task<int> DeleteWaitPartyMatchingAsync(string name, CancellationToken cancellationToken);

    /// <summary>
    /// sub_140007AD0:183 - <c>UPDATE PartyRenewaInfo SET LastUseDateTime=%d, LastUseDate=GETDATE()
    /// WHERE LeaderName='%s'</c>, the only SQL on the 0x60 path and leader-only.
    /// </summary>
    Task<int> TouchPartyRenewaDateAsync(string leaderName, CancellationToken cancellationToken);

    /// <summary>
    /// Generic statement runner that returns rows as column-name → string maps, mirroring the
    /// native executor sub_140022420 + sub_140022730 (columns are addressed by name and every
    /// value is a string until the handler atoi's it). Used by the 0xA4 procedures whose
    /// column sets are documented but whose parameter lists are only partially evidenced.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> QueryAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters);

    /// <summary>EXEC returns its first result column (no row = -1); DML returns rows affected or -1.</summary>
    Task<int> ExecuteAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters);
}

/// <summary>The three economy columns of CashShopData (sub_14001B940:131-144).</summary>
internal sealed record CashShopBalance(int WCoinC, int WCoinP, int GoblinPoint);

/// <summary>One append-only wallet ledger row (EX30-01/02). Kind is Reserve, Settle, or Refund.</summary>
internal sealed record ShopWalletLedgerEntry(
    string Kind,
    string ReserveKey,
    string BuyerAccount,
    string SellerAccount,
    string OwnerName,
    int ShopSlot,
    byte PayType,
    long GrossPrice,
    long NetPrice,
    string Reason);

/// <summary>
/// An open Reserve row returned by <see cref="IExDataRepository.LoadOpenShopWalletReservesAsync"/>.
/// Delivered means a Deliver row marks the goods as handed over: startup recovery must credit
/// the seller instead of refunding the buyer (the buyer keeps both goods and money otherwise).
/// </summary>
internal sealed record ShopWalletReserve(
    string ReserveKey,
    string BuyerAccount,
    string SellerAccount,
    string OwnerName,
    int ShopSlot,
    byte PayType,
    long GrossPrice,
    long NetPrice,
    bool Delivered = false);

/// <summary>
/// One pentagram record of a sold group-25 item together with the jewel slot it occupies
/// (0..4). The slot is what the host stamps into item[15 + JewelIndex] with the assigned
/// [Index], so the GremoryCase image and the shop block keep the native layout.
/// </summary>
internal sealed record ShopDeliveryPentagram(int JewelIndex, byte[] Record);

/// <summary>
/// One 25-byte shop-slot item plus the pentagram records that travel with it
/// (sub_14001CA00:314-380). Records are the raw 18-byte images; each becomes one PentagramJewel
/// row whose [Index] byte is assigned by the repository. <see cref="Item"/> is the SAME array
/// the caller keeps: <see cref="IExDataRepository.DeliverShopPurchaseAsync"/> stamps the
/// assigned indexes into bytes 15..19 of it, exactly like the pre-EX-W02 host loop did.
/// </summary>
internal sealed record ShopDeliveryItem(byte[] Item, IReadOnlyList<ShopDeliveryPentagram> Pentagrams);

/// <summary>
/// The goods of one 0x7C/05 settlement, handed to <see cref="IExDataRepository.DeliverShopPurchaseAsync"/>.
/// WingCoreSerials are the ItemGroup 6/KindA 106 items' serials (big-endian at item+3) that must
/// move to <c>request.Value48</c>.
/// </summary>
internal sealed record ShopDeliveryBatch(
    string Account,
    string Name,
    long FirstInt64,
    long SecondInt64,
    IReadOnlyList<ShopDeliveryItem> Items,
    IReadOnlyList<long> WingCoreSerials);

/// <summary>
/// Result of the EX-W02 delivery transaction. Committed = the goods and the Deliver marker are
/// both on disk; PentagramIndexes follows the batch order (one entry per pentagram record, the
/// [Index] byte the row was written with) and GremoryRows follows the item order (the
/// (ItemGuid, AuthCode) pair the 0x50 push carries). A non-committed outcome carries nothing and
/// the caller must treat the settlement as failed.
/// </summary>
internal sealed record ShopDeliveryOutcome(
    bool Committed,
    IReadOnlyList<int> PentagramIndexes,
    IReadOnlyList<(int ItemGuid, int AuthCode)> GremoryRows)
{
    public static ShopDeliveryOutcome Failed { get; } = new(false, [], []);
}

internal sealed class OfflineExDataRepository : IExDataRepository
{
    public Task<(int Guid, byte MemoTotal)> GetUserGuidAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult((-1, (byte)0));

    public Task<IReadOnlyList<(string, bool)>> GetFriendListAsync(int guid, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<(string, bool)>>(Array.Empty<(string, bool)>());

    public Task<bool> UserGuidCreateAsync(string name, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<int> WaitFriendAddAsync(string name, string friendName, CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<int> WaitFriendDelAsync(string name, string friendName, CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<int> FriendAddAsync(string name, string friendName, CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<int> FriendDelAsync(string name, string friendName, CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<string?> GetWaitFriendRequesterAsync(int guid, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<FriendMailSummary>> GetMailListAsync(int guid, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FriendMailSummary>>(Array.Empty<FriendMailSummary>());

    public Task<FriendMailContent?> ReadMailAsync(int guid, int memoIndex, CancellationToken cancellationToken) =>
        Task.FromResult<FriendMailContent?>(null);

    public Task MarkMailReadAsync(int guid, int memoIndex, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<int> WriteMailAsync(
        string fromName,
        string toName,
        string subject,
        byte flag64,
        byte flag65,
        byte[] photo,
        string body,
        CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<int> DeleteMailAsync(string name, int memoIndex, CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<byte[]?> LoadShopItemsAsync(string account, string name, CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>(null);

    public Task<byte[]?> LoadShopItemsByIndexAsync(long characterIndex, long accountIndex, CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>(null);

    public Task<int> InsertShopRowAsync(
        string account,
        string name,
        string shopName,
        byte[] items,
        long characterIndex,
        long accountIndex,
        CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<int> UpdateShopItemsAsync(string account, string name, byte[] items, CancellationToken cancellationToken) =>
        Task.FromResult(-1);

    public Task<int> UpdateShopItemsByIndexAsync(long characterIndex, long accountIndex, byte[] items, CancellationToken cancellationToken) =>
        Task.FromResult(-1);

    public Task<int> UpdateShopProfileAsync(string account, string name, string shopName, byte sellType, CancellationToken cancellationToken) =>
        Task.FromResult(-1);

    public Task<CashShopBalance?> LoadCashShopAsync(string accountId, CancellationToken cancellationToken) =>
        Task.FromResult<CashShopBalance?>(null);

    public Task<bool> AdjustCashShopAsync(
        string accountId,
        int deltaWCoinC,
        int deltaWCoinP,
        int deltaGoblinPoint,
        CancellationToken cancellationToken) => Task.FromResult(false);

    public Task RecordShopWalletLedgerAsync(ShopWalletLedgerEntry entry, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<bool> ApplyShopWalletMovementAsync(
        ShopWalletLedgerEntry entry,
        string walletAccount,
        int deltaWCoinC,
        int deltaWCoinP,
        int deltaGoblinPoint,
        CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<IReadOnlyList<ShopWalletReserve>> LoadOpenShopWalletReservesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ShopWalletReserve>>(Array.Empty<ShopWalletReserve>());

    /// <summary>Capture mode performs no writes: the settle leg must treat this as a failed delivery.</summary>
    public Task<ShopDeliveryOutcome> DeliverShopPurchaseAsync(
        ShopDeliveryBatch batch,
        ShopWalletLedgerEntry deliverMarker,
        CancellationToken cancellationToken) => Task.FromResult(ShopDeliveryOutcome.Failed);

    public Task<int> NextPentagramIndexAsync(string account, string name, int type, CancellationToken cancellationToken) =>
        Task.FromResult(-1);

    public Task<int> InsertPentagramJewelAsync(string account, string name, int type, byte[] record, CancellationToken cancellationToken) =>
        Task.FromResult(-1);

    public Task<int> UpdateWingCoreAsync(long coreSerial, long lastCharacterIndex, CancellationToken cancellationToken) =>
        Task.FromResult(-1);

    public Task<(int ItemGuid, int AuthCode)?> AddGremoryCaseItemAsync(
        string account,
        string name,
        long firstInt64,
        long secondInt64,
        byte[] item,
        CancellationToken cancellationToken) => Task.FromResult<(int, int)?>(null);

    public Task<int> DeleteWaitPartyMatchingAsync(string name, CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<int> TouchPartyRenewaDateAsync(string leaderName, CancellationToken cancellationToken) => Task.FromResult(-1);

    public Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> QueryAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters) =>
        Task.FromResult<IReadOnlyList<IReadOnlyDictionary<string, string>>>(Array.Empty<IReadOnlyDictionary<string, string>>());

    public Task<int> ExecuteAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters) => Task.FromResult(-1);
}

internal sealed class SqlExDataRepository : IExDataRepository
{
    private readonly string _connectionString;
    private readonly ServerLog? _log;

    public SqlExDataRepository(EXDataServerOptions options, ServerLog? log = null)
    {
        _log = log;
        _connectionString = BuildConnectionString(options);
    }

    /// <summary>
    /// G13② (跨服台账共用坑②, 2026-11-05; criteria mirrors DS <c>DbConnectionString.Integrated</c>
    /// and JS <c>SqlAccountRepository.BuildConnectionString</c>): an EMPTY user AND an empty
    /// password select Windows integrated authentication instead of assembling an empty
    /// <c>UID=;PWD=;</c> SQL-auth login (which the native release-package inis never carried —
    /// their connection templates still read <c>…UID=%s;PWD=%s;</c> but the shipped inis omit
    /// both keys, so the native empty-credential shape IS integrated auth; on this machine
    /// <c>sqlcmd -S "localhost,1433" -E</c> reads MuOnline). Giving either credential
    /// explicitly keeps SQL authentication — a missing password never silently downgrades.
    /// </summary>
    internal static string BuildConnectionString(EXDataServerOptions options)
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

    /// <summary>Both credentials empty ⇒ integrated authentication (see <see cref="BuildConnectionString"/>).</summary>
    internal static bool IsIntegratedAuth(EXDataServerOptions options) =>
        string.IsNullOrEmpty(options.DbUser) && string.IsNullOrEmpty(options.DbPassword);

    public async Task<(int Guid, byte MemoTotal)> GetUserGuidAsync(string name, CancellationToken cancellationToken)
    {
        const string text = "SELECT GUID, MemoTotal FROM T_FriendMain where Name=@name";
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@name", name);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return (-1, 0);
            }

            // sub_140005360 binds BOTH columns; the byte cast mirrors node+932 being a BYTE.
            int guid = reader.IsDBNull(0) ? -1 : Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
            byte memoTotal = reader.IsDBNull(1) ? (byte)0 : (byte)Convert.ToInt32(reader.GetValue(1), System.Globalization.CultureInfo.InvariantCulture);
            return (guid, memoTotal);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return (-1, 0);
        }
    }

    public async Task<IReadOnlyList<(string, bool)>> GetFriendListAsync(int guid, CancellationToken cancellationToken)
    {
        // N-12 fix: OpenAsync was outside the try, so a failed connect escaped into the host's
        // frame-level catch-all and the request's roster answer was never sent. The native
        // executor fails soft (default values, the answer still goes out).
        const string text = "SELECT FriendGuid, FriendName, Del FROM T_FriendList where GUID=@guid";
        var result = new List<(string, bool)>();
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@guid", guid);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                string friendName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                bool deleted = !reader.IsDBNull(2) && Convert.ToInt32(reader.GetValue(2)) != 0;
                result.Add((friendName, deleted));
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
        }

        return result;
    }

    public async Task<bool> UserGuidCreateAsync(string name, CancellationToken cancellationToken)
    {
        // Native: "WZ_UserGuidCreate '%s'" - the return column is ignored, only the
        // side effect (creating the T_FriendMain row) is used before retrying the add.
        // N-12 fix: OpenAsync now sits inside the try like the rest of the statement.
        const string text = "EXEC WZ_UserGuidCreate @name";
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@name", name);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
            }

            return true;
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return false;
        }
    }

    public Task<int> WaitFriendAddAsync(string name, string friendName, CancellationToken cancellationToken) =>
        ExecuteProcedureAsync("WZ_WaitFriendAdd", name, friendName, cancellationToken);

    public Task<int> WaitFriendDelAsync(string name, string friendName, CancellationToken cancellationToken) =>
        ExecuteProcedureAsync("WZ_WaitFriendDel", name, friendName, cancellationToken);

    public Task<int> FriendAddAsync(string name, string friendName, CancellationToken cancellationToken) =>
        ExecuteProcedureAsync("WZ_FriendAdd", name, friendName, cancellationToken);

    public Task<int> FriendDelAsync(string name, string friendName, CancellationToken cancellationToken) =>
        ExecuteFriendDelScalarAsync("EXEC WZ_FriendDel @name, @friend", cancellationToken, ("@name", name), ("@friend", friendName));

    public async Task<string?> GetWaitFriendRequesterAsync(int guid, CancellationToken cancellationToken)
    {
        // N-12 fix: OpenAsync inside the try - a connect failure returns null (the native's
        // "no pending requester" default) instead of skipping the 0x61 notify frame.
        const string text = "SELECT FriendName FROM T_WaitFriend where GUID=@guid";
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@guid", guid);
            object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return value is null or DBNull ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return null;
        }
    }

    public async Task<IReadOnlyList<FriendMailSummary>> GetMailListAsync(int guid, CancellationToken cancellationToken)
    {
        // N-12 fix: OpenAsync inside the try - a connect failure returns the empty roster and
        // the 0x72/roster answer still goes out with MemoTotal 0, like the native.
        const string text = "SELECT MemoIndex, FriendName, wDate, Subject, bRead FROM T_FriendMail where GUID=@guid";
        var result = new List<FriendMailSummary>();
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@guid", guid);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                result.Add(new FriendMailSummary(
                    reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture),
                    reader.IsDBNull(1) ? string.Empty : Convert.ToString(reader.GetValue(1), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                    reader.IsDBNull(2) ? string.Empty : Convert.ToString(reader.GetValue(2), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                    reader.IsDBNull(3) ? string.Empty : Convert.ToString(reader.GetValue(3), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                    reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4), System.Globalization.CultureInfo.InvariantCulture)));
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
        }

        return result;
    }

    public async Task<FriendMailContent?> ReadMailAsync(int guid, int memoIndex, CancellationToken cancellationToken)
    {
        const string text = "SELECT bRead, Dir, Act, Photo, Memo FROM T_FriendMail where MemoIndex=@memoIndex AND GUID=@guid";
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@memoIndex", memoIndex);
            command.Parameters.AddWithValue("@guid", guid);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            byte[] photo = new byte[20];
            if (!reader.IsDBNull(3))
            {
                int available = (int)Math.Min(20, reader.GetBytes(3, 0, null, 0, 0));
                if (available > 0)
                {
                    reader.GetBytes(3, 0, photo, 0, available);
                }
            }

            return new FriendMailContent(
                reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(1) ? (byte)0 : (byte)Convert.ToInt32(reader.GetValue(1), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(2) ? (byte)0 : (byte)Convert.ToInt32(reader.GetValue(2), System.Globalization.CultureInfo.InvariantCulture),
                photo,
                reader.IsDBNull(4) ? string.Empty : ReadMailBody(reader.GetValue(4)));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            throw;
        }
    }

    public async Task MarkMailReadAsync(int guid, int memoIndex, CancellationToken cancellationToken)
    {
        const string text = "UPDATE T_FriendMail SET bRead = 1 where MemoIndex=@memoIndex AND GUID=@guid";
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@memoIndex", memoIndex);
            command.Parameters.AddWithValue("@guid", guid);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
        }
    }

    public async Task<int> WriteMailAsync(
        string fromName,
        string toName,
        string subject,
        byte flag64,
        byte flag65,
        byte[] photo,
        string body,
        CancellationToken cancellationToken)
    {
        // sub_140005800: a name that fails the length gate aborts before the EXEC (verdict -4).
        if (string.IsNullOrEmpty(fromName) || string.IsNullOrEmpty(toName) || string.IsNullOrEmpty(subject))
        {
            return -4;
        }

        int memoIndex;
        int toGuid;
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(
                "EXEC WZ_WriteMail @from, @to, @subject, @flag64, @flag65",
                connection);
            command.Parameters.AddWithValue("@from", fromName);
            command.Parameters.AddWithValue("@to", toName);
            command.Parameters.AddWithValue("@subject", subject);
            command.Parameters.AddWithValue("@flag64", (int)flag64);
            command.Parameters.AddWithValue("@flag65", (int)flag65);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return -1;
            }

            // 复查卷 B: the FIRST column is MemoIndex (>10 counts as success), the SECOND
            // is the recipient GUID - the old claim "first column is the GUID" would write
            // the mail onto whatever row carries that number.
            memoIndex = reader.IsDBNull(0) ? -1 : Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
            toGuid = reader.IsDBNull(1) ? -1 : Convert.ToInt32(reader.GetValue(1), System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }

        if (memoIndex <= 10)
        {
            return memoIndex switch
            {
                2 or 3 => -3,
                5 => -2,
                6 => -6,
                _ => -1,
            };
        }

        if (toGuid < 0)
        {
            return -1;
        }

        try
        {
            await using (var photoCommand = new SqlCommand(
                "UPDATE T_FriendMail SET Photo=@photo where MemoIndex=@memoIndex AND GUID=@guid",
                connection))
            {
                photoCommand.Parameters.AddWithValue("@photo", photo);
                photoCommand.Parameters.AddWithValue("@memoIndex", memoIndex);
                photoCommand.Parameters.AddWithValue("@guid", toGuid);
                await photoCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var memoCommand = new SqlCommand(
                "UPDATE T_FriendMail SET Memo=@memo where MemoIndex=@memoIndex AND GUID=@guid",
                connection))
            {
                // T_FriendMail.Memo is varbinary(1000), as in the supplied MuOnline DDL.
                // Native binds SQL_C_BINARY; a string parameter instead asks SQL Server
                // to implicitly convert nvarchar to varbinary and fails after WZ_WriteMail.
                byte[] memoBytes = System.Text.Encoding.ASCII.GetBytes(body);
                memoCommand.Parameters.Add("@memo", System.Data.SqlDbType.VarBinary, 1000).Value =
                    memoBytes.AsSpan(0, Math.Min(1000, memoBytes.Length)).ToArray();
                memoCommand.Parameters.AddWithValue("@memoIndex", memoIndex);
                memoCommand.Parameters.AddWithValue("@guid", toGuid);
                await memoCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }

        return memoIndex;
    }

    public async Task<int> DeleteMailAsync(string name, int memoIndex, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand("EXEC WZ_DelMail @name, @memoIndex", connection);
            command.Parameters.AddWithValue("@name", name);
            command.Parameters.AddWithValue("@memoIndex", memoIndex);
            object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return scalar is null or DBNull ? -1 : Convert.ToInt32(scalar, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }
    }

    // ------------------------------------------------------------------
    // Personal shop (0x7C)
    // ------------------------------------------------------------------

    public async Task<byte[]?> LoadShopItemsAsync(string account, string name, CancellationToken cancellationToken)
    {
        const string text = "SELECT Items FROM PersonalShopRenewalList WHERE Account=@account AND Name=@name";
        return await LoadShopBlobAsync(text, cancellationToken, ("@account", account), ("@name", name)).ConfigureAwait(false);
    }

    public async Task<byte[]?> LoadShopItemsByIndexAsync(long characterIndex, long accountIndex, CancellationToken cancellationToken)
    {
        const string text = "SELECT Items FROM PersonalShopRenewalList WHERE CharacterIndex=@characterIndex AND AccountIndex=@accountIndex";
        return await LoadShopBlobAsync(
            text,
            cancellationToken,
            ("@characterIndex", characterIndex),
            ("@accountIndex", accountIndex)).ConfigureAwait(false);
    }

    public Task<int> InsertShopRowAsync(
        string account,
        string name,
        string shopName,
        byte[] items,
        long characterIndex,
        long accountIndex,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            "INSERT INTO PersonalShopRenewalList (Account,Name,ShopName,Status,Items,SellType,CharacterIndex,AccountIndex) " +
            "VALUES (@account,@name,@shopName,0,@items,0,@characterIndex,@accountIndex)",
            cancellationToken,
            ("@account", account),
            ("@name", name),
            ("@shopName", shopName),
            ("@items", PadShopItems(items)),
            ("@characterIndex", characterIndex),
            ("@accountIndex", accountIndex));

    public Task<int> UpdateShopItemsAsync(string account, string name, byte[] items, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "UPDATE PersonalShopRenewalList SET Items=@items WHERE Account=@account AND Name=@name",
            cancellationToken,
            ("@items", PadShopItems(items)),
            ("@account", account),
            ("@name", name));

    public Task<int> UpdateShopItemsByIndexAsync(long characterIndex, long accountIndex, byte[] items, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "UPDATE PersonalShopRenewalList SET Items=@items WHERE CharacterIndex=@characterIndex AND AccountIndex=@accountIndex",
            cancellationToken,
            ("@items", PadShopItems(items)),
            ("@characterIndex", characterIndex),
            ("@accountIndex", accountIndex));

    public Task<int> UpdateShopProfileAsync(string account, string name, string shopName, byte sellType, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "UPDATE PersonalShopRenewalList SET ShopName=@shopName, SellType=@sellType WHERE Account=@account AND Name=@name",
            cancellationToken,
            ("@shopName", shopName),
            ("@sellType", (int)sellType),
            ("@account", account),
            ("@name", name));

    public async Task<CashShopBalance?> LoadCashShopAsync(string accountId, CancellationToken cancellationToken)
    {
        const string text = "SELECT WCoinC, WCoinP, GoblinPoint FROM CashShopData WHERE AccountID=@accountId";
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@accountId", accountId);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return new CashShopBalance(
                ReadColumnInt(reader, 0),
                ReadColumnInt(reader, 1),
                ReadColumnInt(reader, 2));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return null;
        }
    }

    public async Task<bool> AdjustCashShopAsync(
        string accountId,
        int deltaWCoinC,
        int deltaWCoinP,
        int deltaGoblinPoint,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            // A movement with any negative delta is a debit; all-non-negative is a credit.
            bool debit = deltaWCoinC < 0 || deltaWCoinP < 0 || deltaGoblinPoint < 0;
            return await ApplyCashShopDeltaAsync(
                connection, transaction: null, accountId, debit,
                deltaWCoinC, deltaWCoinP, deltaGoblinPoint, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return false;
        }
    }

    public async Task<bool> ApplyShopWalletMovementAsync(
        ShopWalletLedgerEntry entry,
        string walletAccount,
        int deltaWCoinC,
        int deltaWCoinP,
        int deltaGoblinPoint,
        CancellationToken cancellationToken)
    {
        // EX30-01: the funds movement and its ledger row share ONE connection + transaction.
        // Either both commit or neither does, so a Settle/Refund row can never exist without the
        // matching seller/buyer movement and a crash mid-way leaves no half-applied state.
        //
        // EX-W01 (2026-11-02): the ledger row is the CLAIM and it is written FIRST. The previous
        // order - probe, move funds, conditional INSERT ... WHERE NOT EXISTS - let two
        // transactions both pass the probe (neither had committed a row yet), both move funds,
        // and then the loser's conditional INSERT silently produced zero rows while the code
        // still committed: the balance moved twice with one ledger row. A plain INSERT makes the
        // UNIQUE (ReserveKey, Kind) index of sql/003 the arbiter: the loser blocks until the
        // winner commits and then gets 2601/2627, which is exactly "already applied". If the
        // movement itself fails the claim rolls back with it, so the retry can claim again.
        bool debit = string.Equals(entry.Kind, "Reserve", System.StringComparison.Ordinal);
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqlTransaction transaction = (SqlTransaction)await connection
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                using var claim = new SqlCommand(WalletLedgerClaimText, connection, transaction);
                BindWalletLedgerParameters(claim, entry);
                await claim.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (SqlException duplicate) when (IsUniqueViolation(duplicate))
            {
                // Another transaction already committed this exact movement: the funds moved
                // there, so this call is an idempotent no-op.
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }

            if (!await ApplyCashShopDeltaAsync(
                    connection, transaction, walletAccount, debit,
                    deltaWCoinC, deltaWCoinP, deltaGoblinPoint, cancellationToken).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return false;
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return false;
        }
    }

    /// <summary>SQL Server duplicate-key violations: 2627 = constraint, 2601 = unique index.</summary>
    private static bool IsUniqueViolation(SqlException exception) =>
        exception.Number is 2601 or 2627;

    /// <summary>
    /// EX-W01: the plain (non-conditional) ledger INSERT. The WHERE NOT EXISTS variant could not
    /// arbitrate between two open transactions - the unique index can, by raising a duplicate.
    /// </summary>
    private const string WalletLedgerClaimText =
        "INSERT INTO EXDSShopWalletLedger (Kind, ReserveKey, BuyerAccount, SellerAccount, OwnerName, ShopSlot, PayType, GrossPrice, NetPrice, Reason) " +
        "VALUES (@kind, @reserveKey, @buyerAccount, @sellerAccount, @ownerName, @shopSlot, @payType, @gross, @net, @reason)";

    private const string WalletLedgerInsertText =
        "INSERT INTO EXDSShopWalletLedger (Kind, ReserveKey, BuyerAccount, SellerAccount, OwnerName, ShopSlot, PayType, GrossPrice, NetPrice, Reason) " +
        "SELECT @kind, @reserveKey, @buyerAccount, @sellerAccount, @ownerName, @shopSlot, @payType, @gross, @net, @reason " +
        "WHERE NOT EXISTS (SELECT 1 FROM EXDSShopWalletLedger WHERE ReserveKey=@reserveKey AND Kind=@kind)";

    private static void BindWalletLedgerParameters(SqlCommand command, ShopWalletLedgerEntry entry)
    {
        command.Parameters.AddWithValue("@kind", entry.Kind);
        command.Parameters.AddWithValue("@reserveKey", entry.ReserveKey);
        command.Parameters.AddWithValue("@buyerAccount", entry.BuyerAccount);
        command.Parameters.AddWithValue("@sellerAccount", entry.SellerAccount);
        command.Parameters.AddWithValue("@ownerName", entry.OwnerName);
        command.Parameters.AddWithValue("@shopSlot", entry.ShopSlot);
        command.Parameters.AddWithValue("@payType", (int)entry.PayType);
        command.Parameters.AddWithValue("@gross", entry.GrossPrice);
        command.Parameters.AddWithValue("@net", entry.NetPrice);
        command.Parameters.AddWithValue("@reason", entry.Reason ?? string.Empty);
    }

    /// <summary>
    /// One CashShopData movement (the conditional debit of EX30-02 / the clamped credit that
    /// inserts a zero row on demand). Runs inside <paramref name="transaction"/> when the caller
    /// needs funds + ledger atomicity; the movement is the single source of truth for the SQL
    /// shape used by both <see cref="AdjustCashShopAsync"/> and <see cref="ApplyShopWalletMovementAsync"/>.
    /// </summary>
    private static async Task<bool> ApplyCashShopDeltaAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string accountId,
        bool debit,
        int deltaWCoinC,
        int deltaWCoinP,
        int deltaGoblinPoint,
        CancellationToken cancellationToken)
    {
        // The arithmetic runs in bigint: `WCoinC + @dc` in plain int overflows INSIDE the
        // expression (verified against the live MuOnline), turning an intended clamp or
        // exclusion into error 8115/8152.
        string text = debit
            ? "UPDATE CashShopData SET WCoinC = WCoinC + @dc, WCoinP = WCoinP + @dp, GoblinPoint = GoblinPoint + @dg " +
              "WHERE AccountID=@accountId AND WCoinC + CAST(@dc AS bigint) >= 0 AND WCoinP + CAST(@dp AS bigint) >= 0 " +
              "AND GoblinPoint + CAST(@dg AS bigint) >= 0"
            : "UPDATE CashShopData SET " +
              "WCoinC = CASE WHEN WCoinC + CAST(@dc AS bigint) > 2147483647 THEN 2147483647 ELSE WCoinC + @dc END, " +
              "WCoinP = CASE WHEN WCoinP + CAST(@dp AS bigint) > 2147483647 THEN 2147483647 ELSE WCoinP + @dp END, " +
              "GoblinPoint = CASE WHEN GoblinPoint + CAST(@dg AS bigint) > 2147483647 THEN 2147483647 ELSE GoblinPoint + @dg END " +
              "WHERE AccountID=@accountId";
        await using var command = new SqlCommand(text, connection, transaction);
        command.Parameters.AddWithValue("@accountId", accountId);
        command.Parameters.AddWithValue("@dc", deltaWCoinC);
        command.Parameters.AddWithValue("@dp", deltaWCoinP);
        command.Parameters.AddWithValue("@dg", deltaGoblinPoint);
        int rows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (rows > 0)
        {
            return true;
        }

        if (debit)
        {
            // A debit that touched no row means "no row" or "insufficient funds" - both fail closed.
            return false;
        }

        // The native DS wallet handlers INSERT a zero row on demand (DataServer_recovered.c
        // 14446/16156); mirror that for credits when the account has no CashShopData row yet.
        const string insertText =
            "INSERT INTO CashShopData (AccountID, WCoinC, WCoinP, GoblinPoint) VALUES (@accountId, @ic, @ip, @ig)";
        await using var insert = new SqlCommand(insertText, connection, transaction);
        insert.Parameters.AddWithValue("@accountId", accountId);
        insert.Parameters.AddWithValue("@ic", Math.Min(deltaWCoinC, int.MaxValue));
        insert.Parameters.AddWithValue("@ip", Math.Min(deltaWCoinP, int.MaxValue));
        insert.Parameters.AddWithValue("@ig", Math.Min(deltaGoblinPoint, int.MaxValue));
        return await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task RecordShopWalletLedgerAsync(ShopWalletLedgerEntry entry, CancellationToken cancellationToken)
    {
        // (ReserveKey, Kind) is the idempotency key. EX-W01: this is a plain INSERT whose
        // duplicate-key violation means the row is already there - exactly the intended no-op -
        // instead of the old INSERT ... WHERE NOT EXISTS, which two connections could both pass.
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(WalletLedgerClaimText, connection);
            BindWalletLedgerParameters(command, entry);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException duplicate) when (IsUniqueViolation(duplicate))
        {
            // Already journaled; nothing to append.
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
        }
    }

    public async Task<IReadOnlyList<ShopWalletReserve>> LoadOpenShopWalletReservesAsync(CancellationToken cancellationToken)
    {
        // Delivered = a Deliver row marks the goods handed over: startup recovery credits the
        // seller instead of refunding a buyer who already keeps the purchase.
        const string text =
            "SELECT r.ReserveKey, r.BuyerAccount, r.SellerAccount, r.OwnerName, r.ShopSlot, r.PayType, r.GrossPrice, r.NetPrice, " +
            "CASE WHEN EXISTS (SELECT 1 FROM EXDSShopWalletLedger d WHERE d.ReserveKey=r.ReserveKey AND d.Kind='Deliver') THEN 1 ELSE 0 END " +
            "FROM EXDSShopWalletLedger r WHERE r.Kind='Reserve' AND NOT EXISTS " +
            "(SELECT 1 FROM EXDSShopWalletLedger x WHERE x.ReserveKey=r.ReserveKey AND x.Kind IN ('Settle','Refund'))";
        var result = new List<ShopWalletReserve>();
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                result.Add(new ShopWalletReserve(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    ReadColumnInt(reader, 4),
                    (byte)ReadColumnInt(reader, 5),
                    reader.IsDBNull(6) ? 0 : reader.GetInt64(6),
                    reader.IsDBNull(7) ? 0 : reader.GetInt64(7),
                    ReadColumnInt(reader, 8) != 0));
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
        }

        return result;
    }

    public async Task<int> NextPentagramIndexAsync(string account, string name, int type, CancellationToken cancellationToken)
    {
        const string text =
            "SELECT TOP 1 [Index] FROM PentagramJewel WHERE Account=@account AND Name=@name AND Type=@type ORDER BY [Index] DESC";
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            command.Parameters.AddWithValue("@account", account);
            command.Parameters.AddWithValue("@name", name);
            command.Parameters.AddWithValue("@type", type);
            object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return scalar is null or DBNull ? -1 : Convert.ToInt32(scalar, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }
    }

    public async Task<int> InsertPentagramJewelAsync(string account, string name, int type, byte[] record, CancellationToken cancellationToken)
    {
        // Native 18-byte image: Type/Index/Attribute/ItemSection at 0..3,
        // u16 ItemType at 4, ItemLevel at 6, five rank pairs at 7..16, Mastery at 17.
        byte[] padded = new byte[18];
        record.AsSpan(0, Math.Min(18, record.Length)).CopyTo(padded);
        // One binder for both the single-row path and the EX-W02 delivery transaction, so the
        // 19 columns can never drift apart.
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(PentagramJewelInsertText, connection);
            BindPentagramParameters(command, account, name, padded);
            return Math.Max(0, await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }
    }

    public Task<int> UpdateWingCoreAsync(long coreSerial, long lastCharacterIndex, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "UPDATE WingCoreItem SET lastCharacterIndex=@lastCharacterIndex WHERE coreSerial=@coreSerial",
            cancellationToken,
            ("@lastCharacterIndex", lastCharacterIndex),
            ("@coreSerial", coreSerial));

    /// <summary>
    /// EX-W02 - the settle leg's goods and its Deliver marker in ONE transaction (see
    /// <see cref="IExDataRepository.DeliverShopPurchaseAsync"/>). Order inside the transaction:
    /// pentagram rows (index assigned per item, then incremented, exactly like 1CA00:314-380),
    /// WingCoreItem moves (1CA00:404), one GremoryCase row per item (1CA00:409-414), then the
    /// Deliver marker. Any failure rolls everything back and returns
    /// <see cref="ShopDeliveryOutcome.Failed"/>, so the caller can never answer a settlement
    /// whose marker is missing.
    /// </summary>
    public async Task<ShopDeliveryOutcome> DeliverShopPurchaseAsync(
        ShopDeliveryBatch batch,
        ShopWalletLedgerEntry deliverMarker,
        CancellationToken cancellationToken)
    {
        var indexes = new List<int>();
        var gremory = new List<(int ItemGuid, int AuthCode)>();
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using SqlTransaction transaction = (SqlTransaction)await connection
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            foreach (ShopDeliveryItem delivery in batch.Items)
            {
                int next = 0;
                bool probed = false;
                foreach (ShopDeliveryPentagram pentagram in delivery.Pentagrams)
                {
                    if (!probed)
                    {
                        next = Math.Max(0, await ReadPentagramTopIndexAsync(
                            connection, transaction, batch.Account, batch.Name, cancellationToken).ConfigureAwait(false));
                        probed = true;
                    }
                    else
                    {
                        next++;
                    }

                    byte[] padded = new byte[18];
                    byte[] source = pentagram.Record;
                    source.AsSpan(0, Math.Min(18, source.Length)).CopyTo(padded);
                    padded[1] = (byte)next;
                    await using (var insert = new SqlCommand(PentagramJewelInsertText, connection, transaction))
                    {
                        BindPentagramParameters(insert, batch.Account, batch.Name, padded);
                        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }

                    // 1CA00:340-352 - the record and the item's [15 + jewel] byte both carry the
                    // assigned index; the caller keeps this very array.
                    int jewelByte = 15 + pentagram.JewelIndex;
                    if (jewelByte < delivery.Item.Length)
                    {
                        delivery.Item[jewelByte] = (byte)next;
                    }

                    indexes.Add(next);
                }
            }

            foreach (long serial in batch.WingCoreSerials)
            {
                await using var update = new SqlCommand(
                    "UPDATE WingCoreItem SET lastCharacterIndex=@lastCharacterIndex WHERE coreSerial=@coreSerial",
                    connection, transaction);
                update.Parameters.AddWithValue("@lastCharacterIndex", batch.SecondInt64);
                update.Parameters.AddWithValue("@coreSerial", serial);
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            foreach (ShopDeliveryItem delivery in batch.Items)
            {
                await using var add = new SqlCommand(GremoryCaseAddText, connection, transaction);
                BindGremoryCaseParameters(add, batch.Account, batch.Name, batch.FirstInt64, batch.SecondInt64, delivery.Item);
                await using SqlDataReader reader = await add.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                gremory.Add(await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? (ReadColumnInt(reader, 0), ReadColumnInt(reader, 1))
                    : (0, 0));
            }

            await using (var marker = new SqlCommand(WalletLedgerClaimText, connection, transaction))
            {
                BindWalletLedgerParameters(marker, deliverMarker);
                try
                {
                    await marker.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (SqlException duplicate) when (IsUniqueViolation(duplicate))
                {
                    // The marker was already committed by an earlier attempt; the goods were then
                    // rolled back with that attempt, so this transaction is the one that delivers.
                }
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new ShopDeliveryOutcome(true, indexes, gremory);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] delivery transaction rolled back: {exception.GetType().Name}: {exception.Message}");
            return ShopDeliveryOutcome.Failed;
        }
    }

    private const string PentagramJewelInsertText =
        "INSERT INTO PentagramJewel (Account,Name,Type,[Index],Attribute,ItemSection,ItemType,ItemLevel," +
        "OptionIndexRank1,OptionLevelRank1,OptionIndexRank2,OptionLevelRank2,OptionIndexRank3,OptionLevelRank3," +
        "OptionIndexRank4,OptionLevelRank4,OptionIndexRank5,OptionLevelRank5,MasteryOptionIndex) VALUES (" +
        "@account,@name,@type,@index,@attribute,@itemSection,@itemType,@itemLevel," +
        "@oi1,@ol1,@oi2,@ol2,@oi3,@ol3,@oi4,@ol4,@oi5,@ol5,@mastery)";

    private const string GremoryCaseAddText =
        "EXEC GremoryCaseAddItem @account, @name, @firstInt64, @secondInt64, @caseType, @source, @itemKey, @flags, @item, @created, @expires";

    private static void BindPentagramParameters(SqlCommand command, string account, string name, byte[] padded)
    {
        command.Parameters.AddWithValue("@account", account);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@type", (int)padded[0]);
        command.Parameters.AddWithValue("@index", (int)padded[1]);
        command.Parameters.AddWithValue("@attribute", (int)padded[2]);
        command.Parameters.AddWithValue("@itemSection", (int)padded[3]);
        command.Parameters.AddWithValue("@itemType", (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(padded.AsSpan(4, 2)));
        command.Parameters.AddWithValue("@itemLevel", (int)padded[6]);
        command.Parameters.AddWithValue("@oi1", (int)padded[7]);
        command.Parameters.AddWithValue("@ol1", (int)padded[8]);
        command.Parameters.AddWithValue("@oi2", (int)padded[9]);
        command.Parameters.AddWithValue("@ol2", (int)padded[10]);
        command.Parameters.AddWithValue("@oi3", (int)padded[11]);
        command.Parameters.AddWithValue("@ol3", (int)padded[12]);
        command.Parameters.AddWithValue("@oi4", (int)padded[13]);
        command.Parameters.AddWithValue("@ol4", (int)padded[14]);
        command.Parameters.AddWithValue("@oi5", (int)padded[15]);
        command.Parameters.AddWithValue("@ol5", (int)padded[16]);
        command.Parameters.AddWithValue("@mastery", (int)padded[17]);
    }

    private static void BindGremoryCaseParameters(
        SqlCommand command, string account, string name, long firstInt64, long secondInt64, byte[] item)
    {
        command.Parameters.AddWithValue("@account", account);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@firstInt64", firstInt64);
        command.Parameters.AddWithValue("@secondInt64", secondInt64);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        command.Parameters.AddWithValue("@caseType", 4);
        command.Parameters.AddWithValue("@source", 0);
        command.Parameters.AddWithValue("@itemKey", ItemDefinitionCatalog.ItemKey(item));
        command.Parameters.AddWithValue("@flags", 0);
        command.Parameters.AddWithValue("@created", now);
        command.Parameters.AddWithValue("@expires", now + 604800);
        command.Parameters.Add("@item", System.Data.SqlDbType.VarBinary, 25).Value = item;
    }

    private static async Task<int> ReadPentagramTopIndexAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string account,
        string name,
        CancellationToken cancellationToken)
    {
        const string text =
            "SELECT TOP 1 [Index] FROM PentagramJewel WHERE Account=@account AND Name=@name AND Type=@type ORDER BY [Index] DESC";
        await using var command = new SqlCommand(text, connection, transaction);
        command.Parameters.AddWithValue("@account", account);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@type", 0);
        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar is null or DBNull ? -1 : Convert.ToInt32(scalar, System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<(int ItemGuid, int AuthCode)?> AddGremoryCaseItemAsync(
        string account,
        string name,
        long firstInt64,
        long secondInt64,
        byte[] item,
        CancellationToken cancellationToken)
    {
        // N-11 closed against the pseudo + machine code: the native EXEC is
        // EXEC GremoryCaseAddItem '%s','%s',%I64d,%I64d,4,0,%d,0,?,%I64d,%I64d
        // (sub_140019F30:43-55) with StorageType = 4, RewardSource = 0 and ItemPeriodicTime = 0
        // as LITERAL constants - matching this rewrite. The two %I64d slots come straight from
        // the caller: request i64@40 / i64@48 on the 0x7C/05 settle leg (1CA00:409-414) and the
        // shop-node +32/+40 qwords on the 0x7C/20 bot leg (1BF50:239-244); the two timestamps
        // are time64(NULL) and time64(NULL) + 604800 (1CA00:291-293). The shipped DDL names
        // slots 3/4 @AccountIndex/@CharacterIndex, but the binary forwards the caller's pair
        // verbatim, so the parameters keep neutral names here and the DDL-version gap is a
        // reference-script issue, not a rewrite defect.
        const string text = GremoryCaseAddText;
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            BindGremoryCaseParameters(command, account, name, firstInt64, secondInt64, item);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return (ReadColumnInt(reader, 0), ReadColumnInt(reader, 1));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return null;
        }
    }

    // ------------------------------------------------------------------
    // Party matching (0xA4) + the disconnect cleanup statement
    // ------------------------------------------------------------------

    public Task<int> DeleteWaitPartyMatchingAsync(string name, CancellationToken cancellationToken) =>
        ExecuteAsync("EXEC WZ_DeleteWaitPartyMatchingList @name", cancellationToken, ("@name", name));

    public Task<int> TouchPartyRenewaDateAsync(string leaderName, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "UPDATE PartyRenewaInfo SET LastUseDateTime=@now, LastUseDate=GETDATE() WHERE LeaderName=@leaderName",
            cancellationToken,
            ("@now", (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            ("@leaderName", leaderName));

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> QueryAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        var rows = new List<IReadOnlyDictionary<string, string>>();
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            foreach ((string name, object parameterValue) in parameters)
            {
                command.Parameters.AddWithValue(name, parameterValue);
            }
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    row[reader.GetName(i)] = reader.IsDBNull(i)
                        ? "0"
                        : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                }

                rows.Add(row);
            }
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
        }

        return rows;
    }

    public async Task<int> ExecuteAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            foreach ((string name, object parameterValue) in parameters)
            {
                command.Parameters.AddWithValue(name, parameterValue);
            }
            if (text.AsSpan().TrimStart().StartsWith("EXEC", StringComparison.OrdinalIgnoreCase))
            {
                // SET NOCOUNT ON makes ExecuteNonQuery return -1 on successful procedures.
                // Native callers use the first returned scalar, not the rows-affected count.
                object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                return ReadProcedureResult(value);
            }
            return Math.Max(0, await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }
    }

    private async Task<byte[]?> LoadShopBlobAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            foreach ((string name, object parameterValue) in parameters)
            {
                command.Parameters.AddWithValue(name, parameterValue);
            }
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            // The native binds the column as SQL_C_BINARY / SQL_VARBINARY with a fixed 2880
            // byte buffer (14001A140:371-382), so an absent or short column reads as a zero
            // filled buffer rather than a failure.
            var items = new byte[ShopNode.DbItemsSize];
            if (!reader.IsDBNull(0))
            {
                int available = (int)Math.Min(ShopNode.DbItemsSize, reader.GetBytes(0, 0, null, 0, 0));
                if (available > 0)
                {
                    reader.GetBytes(0, 0, items, 0, available);
                }
            }

            return items;
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return null;
        }
    }

    private static byte[] PadShopItems(byte[] items)
    {
        if (items.Length == ShopNode.DbItemsSize)
        {
            return items;
        }

        var padded = new byte[ShopNode.DbItemsSize];
        items.AsSpan(0, Math.Min(items.Length, ShopNode.DbItemsSize)).CopyTo(padded);
        return padded;
    }

    private static int ReadColumnInt(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? 0
            : Convert.ToInt32(reader.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);

    private static string ReadMailBody(object value)
    {
        if (value is not byte[] bytes)
            return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        int length = Math.Min(bytes.Length, 1000);
        int terminator = Array.IndexOf(bytes, (byte)0, 0, length);
        return System.Text.Encoding.ASCII.GetString(bytes, 0, terminator < 0 ? length : terminator);
    }

    // sub_140014770: SQLFetch == SQL_NO_DATA and execution failure both return -1.
    // A database NULL is a returned column, represented as an empty string by the native
    // binding and read as zero. Keep it distinct from ExecuteScalar's null (no row).
    internal static int ReadProcedureResult(object? value) => value switch
    {
        null => -1,
        DBNull => 0,
        _ => Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture),
    };

    internal static bool IsDatabaseFailure(Exception exception) =>
        exception is SqlException or InvalidOperationException or FormatException or OverflowException or InvalidCastException;

    private Task<int> ExecuteProcedureAsync(string procedure, string name, string friendName, CancellationToken cancellationToken) =>
        ExecuteScalarIntAsync($"EXEC {procedure} @name, @friend", cancellationToken, ("@name", name), ("@friend", friendName));

    /// <summary>
    /// EX-M06: sub_140006990 splits "the statement itself failed" (answer 1) from "the
    /// statement ran but returned no result set" (SQLFetch SQL_NO_DATA → answer 0). The shared
    /// scalar reader folds both into -1, which forked the 0x65 answer on the no-result-set
    /// shape, so WZ_FriendDel gets its own: -1 = exception only, 0 = no row or a NULL first
    /// column (the native atoi's the empty binding to 0), else the first column.
    /// </summary>
    private async Task<int> ExecuteFriendDelScalarAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            foreach ((string name, object parameterValue) in parameters)
            {
                command.Parameters.AddWithValue(name, parameterValue);
            }

            object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return value is null or DBNull ? 0 : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }
    }

    /// <summary>
    /// Reads the first column of the first row as an int; -1 when the statement fails or
    /// returns no row. ExecuteNonQuery is deliberately not used: these procedures return a
    /// result set (and run with SET NOCOUNT ON), so rows-affected is -1 even on success.
    /// </summary>
    private async Task<int> ExecuteScalarIntAsync(
        string text,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(text, connection);
            foreach ((string name, object parameterValue) in parameters)
            {
                command.Parameters.AddWithValue(name, parameterValue);
            }
            object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return value is null or DBNull ? -1 : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            _log?.Warn($"[SQL] {exception.GetType().Name}: {exception.Message}");
            return -1;
        }
    }
}
