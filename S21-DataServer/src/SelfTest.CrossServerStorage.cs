using System.Buffers.Binary;
using System.Data;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>Warehouse handler integration checks against the scripted DB and loopback DS peer.</summary>
internal static class SelfTestCrossServerStorage
{
    public static async Task RunAsync()
    {
        await VerifyMissingWarehouseInitializationAsync(0).ConfigureAwait(false);
        await VerifyMissingWarehouseInitializationAsync(2).ConfigureAwait(false);
        await VerifyExistingWarehouseReadEchoesRequestIdentityAsync().ConfigureAwait(false);
        await VerifyExtensionReadUsesOneTransactionAsync().ConfigureAwait(false);
        await VerifyInitializationFailureRollsBackAsync().ConfigureAwait(false);
        await VerifyZeroRowInitializationDoesNotAcknowledgeAsync(1).ConfigureAwait(false);
        await VerifyZeroRowInitializationDoesNotAcknowledgeAsync(2).ConfigureAwait(false);
        await VerifySaveIsAtomicAsync().ConfigureAwait(false);
        await VerifySaveFailureRollsBackAsync().ConfigureAwait(false);
        await VerifyMissingSaveRowDoesNotUpdatePasswordAsync().ConfigureAwait(false);
        await VerifyMissingPasswordRowRollsBackStorageAsync().ConfigureAwait(false);
        await VerifyPreCanceledRequestDoesNotTouchDbAsync().ConfigureAwait(false);
    }

    private static async Task VerifyExistingWarehouseReadEchoesRequestIdentityAsync()
    {
        var table = new DataTable();
        table.Columns.Add("Items", typeof(byte[]));
        table.Columns.Add("Money", typeof(int));
        table.Columns.Add("pw", typeof(short));
        var items = Enumerable.Repeat((byte)0xA5, 6000).ToArray();
        table.Rows.Add(items, 321, (short)17);
        var db = new CrossServerTestDb(_ => table);
        byte[] request = BuildReadRequest(0, 0x1122334455667788);
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        SessionStore.Track(peer.Connection.Id, new SessionCtx("OtherAccount", 0x7766554433221100, "Other", 0));
        try
        {
            var handler = new WarehouseHandler(0x00, log, db, new DataServerOptions { CaptureOnly = false });
            await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);
            byte[] response = await peer.ReadAsync(6040, CancellationToken.None).ConfigureAwait(false);
            Check(BinaryPrimitives.ReadInt64LittleEndian(response.AsSpan(24, 8)) == 0x1122334455667788,
                "successful read echoes request AccountIndex even when SessionStore has another account");
            Check(response.AsSpan(32, 6000).SequenceEqual(items) &&
                BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(6032, 4)) == 321 &&
                BinaryPrimitives.ReadInt16LittleEndian(response.AsSpan(6036, 2)) == 17,
                "successful main warehouse read returns the selected row contents");
            Check(db.Calls.Count == 2 && db.Calls.All(call => call.InTransaction) &&
                db.TransactionsCommitted == 1 && db.TransactionsRolledBack == 0,
                "main warehouse probe and content read share one committed transaction");
        }
        finally { SessionStore.Drop(peer.Connection.Id); }
    }

    private static async Task VerifyExtensionReadUsesOneTransactionAsync()
    {
        var extItems = new DataTable();
        extItems.Columns.Add("Items", typeof(byte[]));
        extItems.Columns.Add("Money", typeof(int));
        extItems.Rows.Add(Enumerable.Repeat((byte)0xC3, 6000).ToArray(), 987);
        var pwTable = new DataTable();
        pwTable.Columns.Add("pw", typeof(short));
        pwTable.Rows.Add((short)23);
        var accountTable = EmptyAccountTable();
        accountTable.Rows.Add("StorageAcct");
        var db = new CrossServerTestDb(call => call.Sql.Contains("SELECT AccountID", StringComparison.Ordinal)
            ? accountTable
            : call.Sql.Contains("SELECT Items, Money FROM ExtWarehouse", StringComparison.Ordinal)
                ? extItems
                : call.Sql.Contains("SELECT pw FROM warehouse", StringComparison.Ordinal)
                    ? pwTable
                    : throw new InvalidOperationException($"unexpected SQL {call.Sql}"));
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x00, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(BuildReadRequest(4, unchecked((long)0x8877665544332211)), peer.Connection, CancellationToken.None)
            .ConfigureAwait(false);
        byte[] response = await peer.ReadAsync(6040, CancellationToken.None).ConfigureAwait(false);

        Check(db.Calls.Count == 3 && db.Calls.All(call => call.InTransaction),
            "extension existence probe, item/money select, and primary password select share one transaction");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 1 && db.TransactionsRolledBack == 0,
            "extension read commits its coherent snapshot after both tables are read");
        Check(response.AsSpan(32, 6000).SequenceEqual((byte[])extItems.Rows[0][0]) &&
            BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(6032, 4)) == 987 &&
            BinaryPrimitives.ReadInt16LittleEndian(response.AsSpan(6036, 2)) == 23,
            "extension contents and main warehouse password are returned together");
    }

    private static async Task VerifyInitializationFailureRollsBackAsync()
    {
        int nonQueries = 0;
        var db = new CrossServerTestDb(call =>
        {
            if (call.Kind == "reader") return EmptyAccountTable();
            if (call.Kind == "nonquery" && ++nonQueries == 2)
                throw new InvalidOperationException("scripted item initialization failure");
            if (call.Kind == "nonquery") return 1;
            throw new InvalidOperationException($"unexpected command {call.Kind}");
        });
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x00, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(BuildReadRequest(0, 8), peer.Connection, CancellationToken.None).ConfigureAwait(false);

        Check(!peer.Client.GetStream().DataAvailable, "failed initialization sends no success acknowledgment");
        Check(db.Calls.Count == 3 && db.Calls.All(call => call.InTransaction),
            "probe, insert, and failed initialization share one transaction");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 0 && db.TransactionsRolledBack == 1,
            "failed item initialization rolls back the inserted warehouse row");
    }

    private static async Task VerifyZeroRowInitializationDoesNotAcknowledgeAsync(int zeroStatement)
    {
        int nonQueries = 0;
        var db = new CrossServerTestDb(call =>
        {
            if (call.Kind == "reader") return EmptyAccountTable();
            if (call.Kind == "nonquery") return ++nonQueries == zeroStatement ? 0 : 1;
            throw new InvalidOperationException($"unexpected command {call.Kind}");
        });
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x00, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(BuildReadRequest(0, 11), peer.Connection, CancellationToken.None).ConfigureAwait(false);

        Check(!peer.Client.GetStream().DataAvailable, $"zero-row initialization statement {zeroStatement} sends no acknowledgment");
        Check(db.Calls.Count == zeroStatement + 1 && db.Calls.All(call => call.InTransaction),
            "initialization stops after a zero-row result, within the same transaction");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 0 && db.TransactionsRolledBack == 1,
            "zero-row insert or Items initialization rolls back without committing");
    }

    private static async Task VerifyMissingWarehouseInitializationAsync(int number)
    {
        var db = new CrossServerTestDb(call => call.Kind switch
        {
            "reader" => EmptyAccountTable(),
            // -1 is a valid provider result when affected-row counts are unavailable.
            "nonquery" => -1,
            _ => throw new InvalidOperationException($"unexpected command {call.Kind}")
        });
        byte[] request = BuildReadRequest(number, 0x1122334455667788);
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x00, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);

        byte[] ack = await peer.ReadAsync(32, CancellationToken.None).ConfigureAwait(false);
        string targetTable = number == 0 ? "warehouse" : "ExtWarehouse";
        Check(db.Calls.Count == 3, "missing row probe, insert, and item initialization all execute");
        Check(db.Calls.All(call => call.InTransaction), "row probe and both initialization statements share a transaction");
        Check(db.Calls[0].Sql.Contains($"FROM {targetTable}", StringComparison.Ordinal) &&
            Convert.ToInt64(db.Calls[0].Values[0]) == 0x1122334455667788,
            "existence probe selects the requested account index and warehouse family");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 1 && db.TransactionsRolledBack == 0,
            "initialized warehouse row commits before acknowledgment");
        Check(db.Calls[1].Sql.StartsWith($"INSERT INTO {targetTable}", StringComparison.Ordinal) &&
            db.Calls[2].Sql.StartsWith($"UPDATE {targetTable} SET Items=", StringComparison.Ordinal),
            "main or extension row is initialized in place");
        Check(ack[6] == 1 && ack[8] == 5 && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(1, 4)) == 32,
            "new-row response remains the native 32B 0x05/01 acknowledgment");
    }

    private static async Task VerifySaveIsAtomicAsync()
    {
        var db = new CrossServerTestDb(call => call.Kind == "nonquery"
            ? -1
            : throw new InvalidOperationException($"unexpected command {call.Kind}"));
        byte[] request = BuildSaveRequest(number: 3, accountIndex: 0x0102030405060708);
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x30, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(request, peer.Connection, CancellationToken.None).ConfigureAwait(false);

        Check(!peer.Client.GetStream().DataAvailable, "warehouse save remains write-only");
        Check(db.Calls.Count == 2 && db.Calls.All(call => call.InTransaction),
            "extension item/money update and main warehouse password update share one transaction");
        Check(db.Calls[0].Sql.StartsWith("UPDATE ExtWarehouse", StringComparison.Ordinal) &&
            db.Calls[1].Sql.StartsWith("UPDATE warehouse SET pw=", StringComparison.Ordinal),
            "extension storage identity and native main-password side update are preserved");
        Check(Convert.ToInt64(db.Calls[0].Values[2]) == 0x0102030405060708 &&
            Convert.ToInt32(db.Calls[0].Values[3]) == 3 &&
            Convert.ToInt64(db.Calls[1].Values[1]) == 0x0102030405060708,
            "both writes use request AccountIndex and extension Number");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 1 && db.TransactionsRolledBack == 0,
            "successful save commits both related updates");
    }

    private static async Task VerifySaveFailureRollsBackAsync()
    {
        int nonQueries = 0;
        var db = new CrossServerTestDb(call =>
        {
            if (call.Kind != "nonquery") throw new InvalidOperationException($"unexpected command {call.Kind}");
            if (++nonQueries == 2) throw new InvalidOperationException("scripted password update failure");
            return 1;
        });
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x30, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(BuildSaveRequest(number: 0, accountIndex: 9), peer.Connection, CancellationToken.None)
            .ConfigureAwait(false);

        Check(!peer.Client.GetStream().DataAvailable, "failed warehouse save remains write-only");
        Check(db.Calls.Count == 2 && db.Calls.All(call => call.InTransaction),
            "both main warehouse writes ran inside the same transaction");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 0 && db.TransactionsRolledBack == 1,
            "failure in the second update rolls back the first update");
    }

    private static async Task VerifyMissingSaveRowDoesNotUpdatePasswordAsync()
    {
        var db = new CrossServerTestDb(_ => 0);
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x30, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(BuildSaveRequest(number: 2, accountIndex: 9), peer.Connection, CancellationToken.None)
            .ConfigureAwait(false);

        Check(db.Calls.Count == 1 && db.Calls[0].Sql.StartsWith("UPDATE ExtWarehouse", StringComparison.Ordinal),
            "zero-row extension save skips the unrelated main warehouse password update");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 0 && db.TransactionsRolledBack == 1,
            "zero-row storage save rolls back rather than committing a password-only change");
        Check(!peer.Client.GetStream().DataAvailable, "zero-row save remains write-only");
    }

    private static async Task VerifyMissingPasswordRowRollsBackStorageAsync()
    {
        int writes = 0;
        var db = new CrossServerTestDb(call => call.Kind == "nonquery"
            ? ++writes == 1 ? 1 : 0
            : throw new InvalidOperationException($"unexpected command {call.Kind}"));
        using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        using var log = NewLog();
        var handler = new WarehouseHandler(0x30, log, db, new DataServerOptions { CaptureOnly = false });
        await handler.HandleAsync(BuildSaveRequest(number: 3, accountIndex: 99), peer.Connection, CancellationToken.None)
            .ConfigureAwait(false);

        Check(db.Calls.Count == 2 && db.Calls.All(call => call.InTransaction),
            "extension Items/Money and primary password update both execute transactionally");
        Check(db.TransactionsBegun == 1 && db.TransactionsCommitted == 0 && db.TransactionsRolledBack == 1,
            "missing primary warehouse row rolls back the extension storage write");
        Check(!peer.Client.GetStream().DataAvailable, "missing password row leaves the native write-only path silent");
    }

    private static async Task VerifyPreCanceledRequestDoesNotTouchDbAsync()
    {
        foreach (byte sub in new byte[] { 0x00, 0x30, 0x40 })
        {
            var db = new CrossServerTestDb(_ => throw new InvalidOperationException("pre-canceled request reached DB"));
            using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            using var log = NewLog();
            var handler = new WarehouseHandler(sub, log, db, new DataServerOptions { CaptureOnly = false });
            byte[] request = sub == 0x30 ? BuildSaveRequest(0, 9) : BuildReadRequest(0, 9);
            bool canceled = false;
            try
            {
                await handler.HandleAsync(request, peer.Connection, new CancellationToken(canceled: true)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { canceled = true; }
            Check(canceled && db.Calls.Count == 0 && db.OpenCount == 0,
                $"pre-canceled warehouse sub=0x{sub:X2} exits before opening the database");
        }
    }

    private static byte[] BuildReadRequest(int number, long accountIndex)
    {
        var request = new byte[40];
        request[6] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(24, 4), number);
        System.Text.Encoding.ASCII.GetBytes("StorageAcct").CopyTo(request, 12);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(32, 8), accountIndex);
        return request;
    }

    private static byte[] BuildSaveRequest(int number, long accountIndex)
    {
        var request = new byte[6048];
        request[6] = 0x30;
        for (int i = 0; i < 6000; i++) request[23 + i] = (byte)(i * 17);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(6024, 4), 7654321);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(6028, 4), 1234);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(6032, 4), number);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(6040, 8), accountIndex);
        return request;
    }

    private static DataTable EmptyAccountTable()
    {
        var table = new DataTable();
        table.Columns.Add("AccountID", typeof(string));
        return table;
    }

    private static ServerLog NewLog() => new(Path.Combine(Path.GetTempPath(), "MuServer-StorageSelfTest"));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Cross-server storage self-test failed: " + message);
    }
}
