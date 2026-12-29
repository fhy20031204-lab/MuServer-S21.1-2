using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using EX = MuServer.EXDataServer;

internal static class Program
{
    private static int _checks;
    private static readonly HashSet<string> Procedures = new(StringComparer.OrdinalIgnoreCase);
    // G13② (2026-11-05): route through the production builder so an ini with both
    // credentials empty selects Windows integrated authentication, exactly like the host.
    private static string Connection(EX.EXDataServerOptions options, string database) =>
        EX.SqlExDataRepository.BuildConnectionString(options with { Database = database });

    public static async Task<int> Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("Usage: LiveSql37 <repository-root> <deployment-ini> [--crash-replay]"); return 2; }
        string root = Path.GetFullPath(args[0]);
        string iniPath = Path.GetFullPath(args[1]);
        string output = Path.Combine(root, "build/exds-repair37/live-sql");
        Directory.CreateDirectory(output);
        // EX-W02 closure work (2026-11-06): the kill-and-replay harness. The parent spawns
        // phase1, hard-kills it once the pre-crash state is committed, then runs phase2 in a
        // fresh process against the SAME database - the startup recovery the host runs.
        if (args.Any(argument => argument == "--crash-replay")) return await CrashReplayParentAsync(root, iniPath, output);
        int phaseIndex = Array.FindIndex(args, argument => argument == "--crash-phase1" || argument == "--crash-phase2");
        if (phaseIndex >= 0)
        {
            if (phaseIndex + 1 >= args.Length) { Console.Error.WriteLine("Usage: LiveSql37 <root> <ini> --crash-phase1|2 <database>"); return 2; }
            string scratch = args[phaseIndex + 1];
            return args[phaseIndex] == "--crash-phase1"
                ? await CrashPhase1Async(root, iniPath, scratch, output)
                : await CrashPhase2Async(root, iniPath, scratch, output);
        }
        var options = EX.EXDataServerOptions.Load(iniPath);
        string database = "EXDS37_" + Guid.NewGuid().ToString("N");
        bool created = false, passed = false, dropped = false;
        string? errorType = null;
        string version = "unknown";
        var appliedScripts = new List<string>();
        using var master = new SqlConnection(Connection(options, "master"));
        try
        {
            await master.OpenAsync();
            version = Convert.ToString(await Scalar(master, "SELECT SERVERPROPERTY('ProductVersion')"))!;
            await Exec(master, $"CREATE DATABASE [{database}]");
            created = true;
            using var isolated = new SqlConnection(Connection(options, database));
            await isolated.OpenAsync();
            string[] scripts = ["000_exds_base.sql", "001_wait_party_matching_s21.sql", "002_personal_shop_s21.sql", "003_shop_wallet_ledger.sql"];
            foreach (string script in scripts)
            {
                string file = Path.Combine(root, "S21-EXDataServer/sql", script);
                // The optional shop migration is tested when present; the result records every applied script.
                if (!File.Exists(file)) { Console.WriteLine("PENDING " + script); continue; }
                await Apply(isolated, File.ReadAllText(file));
                appliedScripts.Add(script);
            }
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM sys.tables")) >= 16, "baseline dependency tables installed");
            using var log = new EX.ServerLog(Path.Combine(output, "repository"));
            var repository = new EX.SqlExDataRepository(options with { Database = database, CaptureOnly = false }, log);
            var schema = await repository.QueryAsync("SELECT " +
                EX.ExSchemaContract.CountObjects(EX.ExSchemaContract.Tables, "U", "BaseTables") + "," +
                EX.ExSchemaContract.CountObjects(EX.ExSchemaContract.Procedures, "P", "Procedures"), default);
            Check(schema.Count == 1 && schema[0]["BaseTables"] == EX.ExSchemaContract.Tables.Length.ToString()
                && schema[0]["Procedures"] == EX.ExSchemaContract.Procedures.Length.ToString(),
                "production schema-check contract sees every dependency table and procedure");

            // Exercise real SqlClient conversion and SQLFetch/no-row equivalents through production code.
            await Exec(isolated, "CREATE PROCEDURE dbo.ProbeEmpty AS SELECT 1 AS result WHERE 1=0");
            await Exec(isolated, "CREATE PROCEDURE dbo.ProbeBad AS SELECT 'not-a-number' AS result");
            await Exec(isolated, "CREATE PROCEDURE dbo.ProbeOverflow AS SELECT CAST(2147483648 AS bigint) AS result");
            await Exec(isolated, "CREATE PROCEDURE dbo.ProbeCast AS SELECT CAST(1 AS varbinary(4)) AS result");
            Check(await repository.ExecuteAsync("EXEC ProbeEmpty", default) == -1, "R-2 no returned row is failure");
            foreach (string probe in new[] { "ProbeBad", "ProbeOverflow", "ProbeCast" })
                Check(await repository.ExecuteAsync("EXEC " + probe, default) == -1, "R-5 conversion isolated: " + probe);
            Check((await repository.QueryAsync("SELECT 42 AS value", default))[0]["value"] == "42", "repository remains usable after conversion failures");

            await Exec(isolated, "INSERT Character(AccountID,Name,cLevel) VALUES ('acctA','Alpha',300),('acctB','Bravo',301)");
            Check(await repository.UserGuidCreateAsync("Alpha", default) && await repository.UserGuidCreateAsync("Bravo", default), "friend GUID rows created");
            Procedures.Add("WZ_UserGuidCreate");
            Check(await repository.WaitFriendAddAsync("Alpha", "Bravo", default) == 0, "wait-friend insert persisted"); Procedures.Add("WZ_WaitFriendAdd");
            Check(await repository.FriendAddAsync("Bravo", "Alpha", default) == 1, "friend approval persisted"); Procedures.Add("WZ_FriendAdd");
            Check(await repository.WaitFriendDelAsync("Alpha", "Bravo", default) >= 0, "wait-friend delete returned verdict"); Procedures.Add("WZ_WaitFriendDel");
            Check(await repository.FriendDelAsync("Alpha", "Bravo", default) >= 0, "friend delete returned verdict"); Procedures.Add("WZ_FriendDel");
            int memo = await repository.WriteMailAsync("Alpha", "Bravo", "Test", 0, 0, new byte[20], "body", default);
            Check(memo > 10, "mail procedure + photo/body persisted"); Procedures.Add("WZ_WriteMail");
            var recipient = await repository.GetUserGuidAsync("Bravo", default);
            Check((await repository.ReadMailAsync(recipient.Guid, memo, default))?.Memo == "body", "binary mail body round-trip");
            Check(await repository.DeleteMailAsync("Bravo", memo, default) == 1, "mail delete persisted"); Procedures.Add("WZ_DelMail");
            byte[] item = new byte[25];
            Check(await repository.AddGremoryCaseItemAsync("acctA", "Alpha", 1, 2, item, default) is not null, "GremoryCase persisted"); Procedures.Add("GremoryCaseAddItem");

            byte[] shopItems = Enumerable.Repeat((byte)0xFF, 2880).ToArray();
            Check(await repository.InsertShopRowAsync("acctA", "Alpha", "Sell Item", shopItems, 2, 1, default) == 1,
                "personal-shop row INSERT persists the 2880-byte image");
            Check((await repository.LoadShopItemsByIndexAsync(2, 1, default))!.SequenceEqual(shopItems), "personal-shop index-pair SELECT round-trip");
            shopItems[132] = 0x42;
            Check(await repository.UpdateShopItemsAsync("acctA", "Alpha", shopItems, default) == 1
                && (await repository.LoadShopItemsAsync("acctA", "Alpha", default))![132] == 0x42, "personal-shop account/name UPDATE and SELECT");
            shopItems[133] = 0x24;
            Check(await repository.UpdateShopItemsByIndexAsync(2, 1, shopItems, default) == 1
                && (await repository.LoadShopItemsByIndexAsync(2, 1, default))![133] == 0x24, "personal-shop index-pair UPDATE");
            Check(await repository.UpdateShopProfileAsync("acctA", "Alpha", "Shop test", 3, default) == 1, "personal-shop profile UPDATE");
            await Exec(isolated, "INSERT CashShopData(AccountID,WCoinC,WCoinP,GoblinPoint) VALUES ('acctA',100,200,300)");
            Check(await repository.LoadCashShopAsync("acctA", default) is { WCoinC: 100, WCoinP: 200, GoblinPoint: 300 }, "cash balance SELECT reads all three currencies");
            byte[] jewel = new byte[18]; jewel[1] = 7;
            Check(await repository.InsertPentagramJewelAsync("acctA", "Alpha", 0, jewel, default) == 1
                && await repository.NextPentagramIndexAsync("acctA", "Alpha", 0, default) == 7, "pentagram INSERT and descending-index SELECT");
            await Exec(isolated, "INSERT WingCoreItem(coreSerial,lastCharacterIndex) VALUES (123,2)");
            Check(await repository.UpdateWingCoreAsync(123, 3, default) == 1
                && Convert.ToInt64(await Scalar(isolated, "SELECT lastCharacterIndex FROM WingCoreItem WHERE coreSerial=123")) == 3,
                "wing-core ownership UPDATE");

            // sql/003 wallet ledger (EX30-01/EX30-02 + EX-W01): schema contract and the real-DB
            // claim-first arbitration. The bench (IntegrationSelfTest.ShopConcurrency) proves the
            // same contract against the test repository; these checks prove it against live
            // SqlClient locking, where the loser of the claim actually blocks on the unique index.
            Check(Convert.ToInt32(await Scalar(isolated,
                "SELECT COUNT(*) FROM sys.indexes WHERE name='UX_EXDSShopWalletLedger_ReserveKey_Kind' AND object_id=OBJECT_ID('dbo.EXDSShopWalletLedger') AND is_unique=1")) == 1,
                "003 ledger table carries the unique (ReserveKey,Kind) arbitration index");
            var reserve1 = new EX.ShopWalletLedgerEntry("Reserve", "L37-R1", "acctA", "acctB", "Alpha", 3, 1, 40, 40, "live-sql reserve");
            Check(await repository.ApplyShopWalletMovementAsync(reserve1, "acctA", -40, 0, 0, default),
                "wallet reserve claims the ledger first and debits the buyer in one transaction");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctA'")) == 60,
                "the buyer debit moved exactly once");
            Check(await repository.ApplyShopWalletMovementAsync(reserve1, "acctA", -40, 0, 0, default),
                "replaying the same reserve is an idempotent no-op");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctA'")) == 60
                && Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='L37-R1'")) == 1,
                "the unique index arbitrated the replay: one row, funds moved once");
            bool[] parallelClaims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                repository.ApplyShopWalletMovementAsync(reserve1, "acctA", -40, 0, 0, default)));
            Check(parallelClaims.All(static claim => claim)
                && Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctA'")) == 60
                && Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='L37-R1'")) == 1,
                "8 concurrent claims on one reserve key move funds exactly once (EX-W01 live-SQL arbitration)");
            Check(await repository.ApplyShopWalletMovementAsync(
                new EX.ShopWalletLedgerEntry("Reserve", "L37-R2", "acctA", "acctB", "Alpha", 4, 1, 10, 10, "distinct key"), "acctA", -10, 0, 0, default)
                && Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctA'")) == 50,
                "a distinct reserve key still debits");
            Check(!await repository.ApplyShopWalletMovementAsync(
                new EX.ShopWalletLedgerEntry("Reserve", "L37-R3", "acctA", "acctB", "Alpha", 5, 1, 10000, 10000, "insolvent"), "acctA", -10000, 0, 0, default),
                "an insolvent reserve fails closed");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='L37-R3'")) == 0,
                "the failed movement rolled its ledger claim back, so the retry can claim again");
            Check(await repository.ApplyShopWalletMovementAsync(
                new EX.ShopWalletLedgerEntry("Reserve", "L37-R3", "acctA", "acctB", "Alpha", 5, 1, 10, 10, "insolvent retry"), "acctA", -10, 0, 0, default),
                "the rolled-back claim was re-taken and the funds moved");
            await repository.RecordShopWalletLedgerAsync(new EX.ShopWalletLedgerEntry("Refund", "L37-R1", "acctA", "acctB", "Alpha", 3, 1, 40, 40, "refund"), default);
            await repository.RecordShopWalletLedgerAsync(new EX.ShopWalletLedgerEntry("Refund", "L37-R1", "acctA", "acctB", "Alpha", 3, 1, 40, 40, "refund"), default);
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='L37-R1' AND Kind='Refund'")) == 1,
                "ledger journaling collapses duplicate (ReserveKey,Kind) rows to one");
            var openReserves = await repository.LoadOpenShopWalletReservesAsync(default);
            Check(openReserves.Count == 2 && !openReserves.Any(reserve => reserve.ReserveKey == "L37-R1"),
                "recovery loading sees exactly the reserves without a Settle/Refund twin");
            var extension = await repository.QueryAsync("SELECT Type,[Index],Attribute,ItemSection,ItemType,ItemLevel,OptionIndexRank1,OptionLevelRank1,OptionIndexRank2,OptionLevelRank2,OptionIndexRank3,OptionLevelRank3,OptionIndexRank4,OptionLevelRank4,OptionIndexRank5,OptionLevelRank5,MasteryOptionIndex FROM PentagramJewel WHERE Account=@account AND Name=@name AND Type=@type AND [Index]=@index",
                default, ("@account", "acctA"), ("@name", "Alpha"), ("@type", 0), ("@index", 7));
            Check(extension.Count == 1 && extension[0]["Index"] == "7", "C-15 pentagram extension columns exist and retain their values");

            // EX-W02 (2026-11-06): the delivery transaction's real-SQL example shapes. The failure
            // leg poisons the SECOND item's pentagram INSERT with a CHECK constraint, after the
            // first item's rows are already inside the same transaction - so the rollback has
            // something real to undo. The caller-level refund at the end is the exact movement
            // shape EXDataServerHost.RefundShopReservationAsync applies on this failure.
            await Exec(isolated, "INSERT CashShopData(AccountID,WCoinC,WCoinP,GoblinPoint) VALUES ('acctB',0,0,0),('acctF',100,0,0)");
            await Exec(isolated, "INSERT WingCoreItem(coreSerial,lastCharacterIndex) VALUES (777,1)");
            int pentBefore = Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM PentagramJewel"));
            int gremBefore = Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM GremoryCase"));
            var reserveFail = new EX.ShopWalletLedgerEntry("Reserve", "L37-R4", "acctF", "acctB", "Alpha", 6, 1, 40, 40, "deliver-failure reserve");
            Check(await repository.ApplyShopWalletMovementAsync(reserveFail, "acctF", -40, 0, 0, default),
                "the deliver-failure reserve debits its buyer");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctF'")) == 60,
                "the deliver-failure buyer is charged before any goods move");
            await Exec(isolated, "ALTER TABLE PentagramJewel ADD CONSTRAINT CK_L37_DeliverFail CHECK (Attribute < 99)");
            byte[] poison = new byte[18];
            poison[2] = 200;
            var failedDelivery = await repository.DeliverShopPurchaseAsync(
                new EX.ShopDeliveryBatch("acctF", "Alpha", 7, 8,
                    new EX.ShopDeliveryItem[]
                    {
                        new(new byte[25], new[] { new EX.ShopDeliveryPentagram(0, new byte[18]) }),
                        new(new byte[25], new[] { new EX.ShopDeliveryPentagram(1, poison) }),
                    },
                    Array.Empty<long>()),
                new EX.ShopWalletLedgerEntry("Deliver", "L37-R4", "acctF", "acctB", "Alpha", 6, 1, 40, 40, "deliver attempt"),
                default);
            Check(!failedDelivery.Committed, "the poisoned delivery transaction reports Failed (EX-W02)");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM PentagramJewel")) == pentBefore,
                "the first item's committed pentagram row rolled back with the failed delivery");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM GremoryCase")) == gremBefore,
                "the GremoryCase leg carried no rows out of the failed delivery");
            Check(Convert.ToInt32(await Scalar(isolated,
                "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='L37-R4' AND Kind='Deliver'")) == 0,
                "no Deliver marker survives a failed delivery (marker lives in the same transaction)");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctF'")) == 60,
                "the funds stay held while the goods are undelivered");
            Check(await repository.ApplyShopWalletMovementAsync(
                new EX.ShopWalletLedgerEntry("Refund", "L37-R4", "acctF", "acctB", "Alpha", 6, 1, 40, 40, "deliver failed; buyer refunded"),
                "acctF", 40, 0, 0, default),
                "the caller-level refund movement applies after the failed delivery");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctF'")) == 100
                && Convert.ToInt32(await Scalar(isolated,
                    "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='L37-R4' AND Kind='Refund'")) == 1,
                "the failed delivery ends refunded: buyer whole, exactly one Refund row");
            await Exec(isolated, "ALTER TABLE PentagramJewel DROP CONSTRAINT CK_L37_DeliverFail");

            // The committed mirror: a good delivery commits goods and marker together, and the
            // seller settle (SettleWalletCoreAsync's movement shape) closes the reserve for good.
            var reserveOk = new EX.ShopWalletLedgerEntry("Reserve", "L37-R5", "acctF", "acctB", "Alpha", 7, 1, 10, 10, "delivered-then-settled reserve");
            Check(await repository.ApplyShopWalletMovementAsync(reserveOk, "acctF", -10, 0, 0, default),
                "the delivered-then-settled reserve debits its buyer");
            var okDelivery = await repository.DeliverShopPurchaseAsync(
                new EX.ShopDeliveryBatch("acctF", "Alpha", 7, 8,
                    new EX.ShopDeliveryItem[] { new(new byte[25], new[] { new EX.ShopDeliveryPentagram(0, new byte[18]) }) },
                    new long[] { 777 }),
                new EX.ShopWalletLedgerEntry("Deliver", "L37-R5", "acctF", "acctB", "Alpha", 7, 1, 10, 10, "goods handed over"),
                default);
            Check(okDelivery.Committed && okDelivery.PentagramIndexes.Count == 1 && okDelivery.GremoryRows.Count == 1,
                "the good delivery commits its goods and its Deliver marker together");
            Check(Convert.ToInt32(await Scalar(isolated,
                "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='L37-R5' AND Kind='Deliver'")) == 1
                && Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM PentagramJewel")) == pentBefore + 1
                && Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM GremoryCase")) == gremBefore + 1
                && Convert.ToInt64(await Scalar(isolated, "SELECT lastCharacterIndex FROM WingCoreItem WHERE coreSerial=777")) == 8,
                "the committed delivery left exactly its pentagram, gremory and wing-core rows on disk");
            Check(await repository.ApplyShopWalletMovementAsync(
                new EX.ShopWalletLedgerEntry("Settle", "L37-R5", "acctF", "acctB", "Alpha", 7, 1, 10, 10, "settlement completed"),
                "acctB", 10, 0, 0, default)
                && Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctB'")) == 10
                && Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctF'")) == 90,
                "the seller settle credits the seller without touching the buyer again");
            var openAfterDelivery = await repository.LoadOpenShopWalletReservesAsync(default);
            Check(openAfterDelivery.Count == 2 && openAfterDelivery.All(open => open.ReserveKey is "L37-R2" or "L37-R3"),
                "settled and refunded reserves are both closed: only the untouched R2/R3 remain open");

            Check(await Execute(repository, "WZ_InsertPartyMatchingList", "'Alpha','Test','',100,400,1,0,0,23,1,300,3,0") >= 0, "party create with thirteen arguments");
            Check(await Execute(repository, "WZ_InsertWaitPartyMatching", "'Alpha','Bravo',3,301,2,0,1") == 0, "S21 seven-argument applicant insert");
            foreach ((string name, string values) in new (string, string)[]
            {
                ("WZ_GetPartyMatchingList", "1,10"), ("WZ_GetPartyMatchingListCount", ""),
                ("WZ_GetPartyMatchingListJoinAble", "300,3,1,1,10"),
                ("WZ_GetPartyMatchingListJoinAbleTotalCount", "300,3,1"),
                ("WZ_GetPartyMatchingListKeyword", "1,10,'Test'"), ("WZ_GetPartyMatchingRandom", "300,3,1"),
                ("WZ_GetPartyMatchingWaitList", "'Bravo'"), ("WZ_GetPartyMatchingWaitListForLeader", "'Alpha'"),
                ("WZ_GetPartyMatchingWaitMemberInfo", "'Bravo'"), ("WZ_GetPartyMatchingPassWordInfo", "'Alpha'"),
            })
            {
                var rows = await repository.QueryAsync("EXEC " + name + " " + values, default);
                Check(rows.Count > 0, name + " returns seeded result"); Procedures.Add(name);
            }
            await Execute(repository, "WZ_UpdatePartyMatchingMemberCount", "'Alpha',2");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT CurMemberCount FROM T_PartyMatching WHERE PartyLeaderName='Alpha'")) == 2, "member count DML persisted despite no result row");
            await Execute(repository, "WZ_UpdatePartyMatchingList", "'Alpha','Bravo',30,301,3");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT LeaderChannel FROM T_PartyMatching WHERE PartyLeaderName='Bravo'")) == 30, "leader rename persisted");
            await Execute(repository, "WZ_DeleteWaitPartyMatchingList", "'Bravo'");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM T_WaitPartyMatching")) == 0, "wait delete persisted");
            await Execute(repository, "WZ_DeletePartyMatchingList", "'Bravo'");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM T_PartyMatching")) == 0, "party delete persisted");
            Check(Procedures.Count == 24, "all 24 procedure entry points exercised with real SQL");
            foreach (string script in scripts)
            {
                string file = Path.Combine(root, "S21-EXDataServer/sql", script);
                if (File.Exists(file)) await Apply(isolated, File.ReadAllText(file));
            }
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM Character WHERE Name IN ('Alpha','Bravo')")) == 2, "all migrations reapply without losing rows");
            passed = true;
        }
        catch (Exception exception)
        {
            errorType = exception.GetType().Name;
            Console.Error.WriteLine($"SQL37 FAILED: {errorType}: {exception.Message}");
        }
        finally
        {
            if (created)
            {
                // This tool generates and owns the exact identifier; it never drops the configured database.
                try
                {
                    SqlConnection.ClearAllPools();
                    await Exec(master, $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]");
                    dropped = true;
                }
                catch (Exception exception) { Console.Error.WriteLine("Isolated database cleanup failed: " + exception.GetType().Name); }
            }
            File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
            { passed, checks = _checks, procedureCount = Procedures.Count, procedures = Procedures.Order().ToArray(), version,
                isolatedDatabase = database, dropped, appliedScripts, liveDataModified = false, errorType }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine($"SQL37 {(passed ? "PASSED" : "FAILED")}: checks={_checks}, procedures={Procedures.Count}/24, dropped={dropped}");
        return passed && dropped ? 0 : 1;
    }

    private static async Task<int> Execute(EX.SqlExDataRepository repository, string name, string values)
    {
        int result = await repository.ExecuteAsync("EXEC " + name + " " + values, default);
        Procedures.Add(name);
        return result;
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; Console.WriteLine("PASS " + message); }
    private static async Task<object?> Scalar(SqlConnection connection, string sql)
    { using var command = new SqlCommand(sql, connection); return await command.ExecuteScalarAsync(); }
    private static async Task Exec(SqlConnection connection, string sql)
    { using var command = new SqlCommand(sql, connection) { CommandTimeout = 30 }; await command.ExecuteNonQueryAsync(); }
    private static async Task Apply(SqlConnection connection, string script)
    {
        foreach (string batch in Regex.Split(script, @"^\s*GO\s*(?:--[^\r\n]*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await Exec(connection, batch);
    }

    // ---- EX-W02 closure (2026-11-06): the kill-and-replay harness. -------------------------
    // Parent: spawn phase1, wait for the committed pre-crash state, TerminateProcess the whole
    // tree, then run phase2 in a fresh process against the SAME scratch database. Phase2 calls
    // the host's own startup recovery (RecoverOpenShopWalletReservesAsync) - the exact path a
    // killed EXDS takes on restart - and audits the ledger around it.

    private static (string Exe, string DllPrefix) ChildCommand()
    {
        string processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("no host process path for child spawn");
        string fileName = Path.GetFileName(processPath);
        if (fileName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) || fileName.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string dll = Path.Combine(AppContext.BaseDirectory, "MuServer.CrossServer.Tests.dll");
            return (processPath, $"\"{dll}\" ");
        }
        // App-host launch (the disguised MuServer.CrossServer.Tests.exe): the dll is implied.
        return (processPath, string.Empty);
    }

    private static async Task<int> CrashReplayParentAsync(string root, string iniPath, string output)
    {
        string scratch = "EXDS37CR_" + Guid.NewGuid().ToString("N");
        string statePath = Path.Combine(output, "crash-state.json");
        string resultPath = Path.Combine(output, "crash-result.json");
        File.Delete(statePath);
        File.Delete(resultPath);
        var options = EX.EXDataServerOptions.Load(iniPath);
        (string exe, string dllPrefix) = ChildCommand();
        bool passed = false, killed = false, dropped = false;
        string? errorType = null;
        try
        {
            using (Process phase1 = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"{dllPrefix}\"{root}\" \"{iniPath}\" --crash-phase1 {scratch}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!)
            {
                // Drain the pipes WITHOUT awaiting them: awaiting before the kill would deadlock
                // on the child's stdout EOF, and the child does not exit until it is killed.
                Task<string> stdout = phase1.StandardOutput.ReadToEndAsync();
                Task<string> stderr = phase1.StandardError.ReadToEndAsync();
                DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(90);
                while (!File.Exists(statePath) && DateTimeOffset.UtcNow < deadline && !phase1.HasExited)
                {
                    await Task.Delay(200).ConfigureAwait(false);
                }

                if (!File.Exists(statePath))
                {
                    errorType = "Phase1StateMissing";
                    Console.Error.WriteLine($"CRASH REPLAY FAILED: phase1 never committed its state (exited={phase1.HasExited}); log: {Path.Combine(output, "crash-phase1-stdout.log")}");
                }
                else
                {
                    await Task.Delay(500).ConfigureAwait(false); // let the commit's last write settle before the kill
                    if (!phase1.HasExited) phase1.Kill(entireProcessTree: true);
                    await phase1.WaitForExitAsync().ConfigureAwait(false);
                    killed = true;
                    Console.WriteLine($"PHASE1 KILLED (exit={phase1.ExitCode}); pre-crash state: {File.ReadAllText(statePath).Trim()}");
                }

                string phase1Log = Path.Combine(output, "crash-phase1-stdout.log");
                File.WriteAllText(phase1Log, await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false));
            }

            if (killed)
            {
                using Process phase2 = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = $"{dllPrefix}\"{root}\" \"{iniPath}\" --crash-phase2 {scratch}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                })!;
                Task<string> stdout = phase2.StandardOutput.ReadToEndAsync();
                Task<string> stderr = phase2.StandardError.ReadToEndAsync();
                await phase2.WaitForExitAsync().ConfigureAwait(false);
                File.WriteAllText(Path.Combine(output, "crash-phase2-stdout.log"), await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false));
                string phase2Result = Path.Combine(output, "crash-result.json");
                passed = phase2.ExitCode == 0 && File.Exists(phase2Result)
                    && JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(phase2Result).ConfigureAwait(false)).GetProperty("passed").GetBoolean();
                if (!passed)
                {
                    errorType = "Phase2Failed";
                    Console.Error.WriteLine($"CRASH REPLAY FAILED: phase2 exit={phase2.ExitCode}; see crash-phase2-stdout.log");
                }
            }
        }
        catch (Exception exception)
        {
            errorType = exception.GetType().Name;
            Console.Error.WriteLine($"CRASH REPLAY FAILED: {errorType}: {exception.Message}");
        }
        finally
        {
            // The scratch database belongs to this invocation only; never drop a configured database.
            try
            {
                SqlConnection.ClearAllPools();
                using var master = new SqlConnection(Connection(options, "master"));
                await master.OpenAsync().ConfigureAwait(false);
                await Exec(master, $"IF DB_ID('{scratch}') IS NOT NULL ALTER DATABASE [{scratch}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; IF DB_ID('{scratch}') IS NOT NULL DROP DATABASE [{scratch}]");
                dropped = true;
            }
            catch (Exception exception) { Console.Error.WriteLine("Isolated database cleanup failed: " + exception.GetType().Name); }
            File.WriteAllText(Path.Combine(output, "crash-run.json"), JsonSerializer.Serialize(new
            { passed, killed, dropped, checks = _checks, errorType, isolatedDatabase = scratch }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine($"CRASH REPLAY {(passed ? "PASSED" : "FAILED")}: killed={killed}, checks={_checks}, dropped={dropped}");
        return passed && dropped ? 0 : 1;
    }

    private static async Task<int> CrashPhase1Async(string root, string iniPath, string scratch, string output)
    {
        var options = EX.EXDataServerOptions.Load(iniPath) with { Database = scratch, CaptureOnly = false };
        using var master = new SqlConnection(Connection(options, "master"));
        await master.OpenAsync();
        await Exec(master, $"CREATE DATABASE [{scratch}]");
        using var isolated = new SqlConnection(Connection(options, scratch));
        await isolated.OpenAsync();
        foreach (string script in new[] { "000_exds_base.sql", "001_wait_party_matching_s21.sql", "002_personal_shop_s21.sql", "003_shop_wallet_ledger.sql" })
        {
            string file = Path.Combine(root, "S21-EXDataServer/sql", script);
            if (File.Exists(file)) await Apply(isolated, File.ReadAllText(file));
        }

        await Exec(isolated, "INSERT Character(AccountID,Name,cLevel) VALUES ('acctA','Alpha',300),('acctB','Bravo',301)");
        await Exec(isolated, "INSERT CashShopData(AccountID,WCoinC,WCoinP,GoblinPoint) VALUES ('acctA',100,0,0),('acctB',0,0,0)");
        await Exec(isolated, "INSERT WingCoreItem(coreSerial,lastCharacterIndex) VALUES (777,1)");
        using var log = new EX.ServerLog(Path.Combine(output, "crash-phase1"));
        var repository = new EX.SqlExDataRepository(options, log);

        // Two purchases committed, then the process dies before any settlement runs:
        // CR-1 stays undelivered (recovery must refund), CR-2 carries a Deliver marker
        // (recovery must credit the seller instead - the buyer already has the goods).
        if (!await repository.ApplyShopWalletMovementAsync(
                new EX.ShopWalletLedgerEntry("Reserve", "CR-1", "acctA", "acctB", "Alpha", 3, 1, 40, 40, "crash replay: undelivered purchase"),
                "acctA", -40, 0, 0, default))
        {
            throw new InvalidOperationException("CR-1 reserve did not apply");
        }

        if (!await repository.ApplyShopWalletMovementAsync(
                new EX.ShopWalletLedgerEntry("Reserve", "CR-2", "acctA", "acctB", "Alpha", 4, 1, 40, 40, "crash replay: delivered purchase"),
                "acctA", -40, 0, 0, default))
        {
            throw new InvalidOperationException("CR-2 reserve did not apply");
        }

        var delivery = await repository.DeliverShopPurchaseAsync(
            new EX.ShopDeliveryBatch("acctA", "Alpha", 7, 8,
                new EX.ShopDeliveryItem[] { new(new byte[25], new[] { new EX.ShopDeliveryPentagram(0, new byte[18]) }) },
                new long[] { 777 }),
            new EX.ShopWalletLedgerEntry("Deliver", "CR-2", "acctA", "acctB", "Alpha", 4, 1, 40, 40, "goods handed over before the kill"),
            default);
        if (!delivery.Committed) { throw new InvalidOperationException("CR-2 delivery did not commit"); }

        File.WriteAllText(Path.Combine(output, "crash-state.json"), JsonSerializer.Serialize(new
        { database = scratch, buyerAfterCrash = 20, reserves = new[] { "CR-1", "CR-2" }, delivered = "CR-2" }));
        Console.WriteLine("PHASE1 COMMITTED: CR-1 reserved, CR-2 reserved+delivered; waiting for the parent's kill");
        Console.Out.Flush();
        await Task.Delay(120_000).ConfigureAwait(false); // the parent's kill is the expected exit; the timeout is a bounded fallback
        return 42;
    }

    private static async Task<int> CrashPhase2Async(string root, string iniPath, string scratch, string output)
    {
        var options = EX.EXDataServerOptions.Load(iniPath) with { Database = scratch, CaptureOnly = false };
        bool passed = false, dropped = false;
        string? errorType = null;
        try
        {
            using (var isolated = new SqlConnection(Connection(options, scratch)))
            {
                await isolated.OpenAsync();
                Check(Convert.ToInt32(await Scalar(isolated, $"SELECT COUNT(*) FROM sys.databases WHERE name='{scratch}'")) == 1,
                    "the killed process left its committed scratch database behind");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctA'")) == 20,
                    "the two committed reserves survived the kill: buyer holds 100-40-40");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE Kind='Reserve'")) == 2,
                    "exactly the two Reserve rows are on disk after the kill");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='CR-2' AND Kind='Deliver'")) == 1,
                    "the delivered purchase's marker survived the kill");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM PentagramJewel")) == 1
                    && Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM GremoryCase")) == 1
                    && Convert.ToInt64(await Scalar(isolated, "SELECT lastCharacterIndex FROM WingCoreItem WHERE coreSerial=777")) == 8,
                    "the delivered goods survived the kill");
            }

            using var log = new EX.ServerLog(Path.Combine(output, "crash-phase2"));
            var repository = new EX.SqlExDataRepository(options, log);
            var open = await repository.LoadOpenShopWalletReservesAsync(default);
            Check(open.Count == 2 && open.Count(reserve => reserve.Delivered) == 1,
                "startup loading classifies exactly one reserve as delivered (the recovery's refund/settle fork)");

            // The real restart path: the host's own startup recovery, unmodified.
            var host = new EX.EXDataServerHost(options, log, repository);
            await host.RecoverOpenShopWalletReservesAsync(default).ConfigureAwait(false);

            using (var isolated = new SqlConnection(Connection(options, scratch)))
            {
                await isolated.OpenAsync();
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctA'")) == 60,
                    "the undelivered reserve was refunded to the buyer (20 + 40)");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT WCoinC FROM CashShopData WHERE AccountID='acctB'")) == 40,
                    "the delivered purchase settled the seller's net instead (0 + 40)");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='CR-1' AND Kind='Refund'")) == 1,
                    "the recovery journaled exactly one Refund for the undelivered reserve");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM EXDSShopWalletLedger WHERE ReserveKey='CR-2' AND Kind='Settle'")) == 1,
                    "the recovery journaled exactly one Settle for the delivered reserve");
                Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM PentagramJewel")) == 1
                    && Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM GremoryCase")) == 1,
                    "the delivered goods were not rolled back by the recovery");
            }

            var remaining = await repository.LoadOpenShopWalletReservesAsync(default);
            Check(remaining.Count == 0, "no open reserve remains after the startup recovery");
            passed = true;
        }
        catch (Exception exception)
        {
            errorType = exception.GetType().Name;
            Console.Error.WriteLine($"CRASH PHASE2 FAILED: {errorType}: {exception.Message}");
        }
        finally
        {
            try
            {
                SqlConnection.ClearAllPools();
                using var master = new SqlConnection(Connection(options, "master"));
                await master.OpenAsync();
                await Exec(master, $"IF DB_ID('{scratch}') IS NOT NULL ALTER DATABASE [{scratch}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; IF DB_ID('{scratch}') IS NOT NULL DROP DATABASE [{scratch}]");
                dropped = true;
            }
            catch (Exception exception) { Console.Error.WriteLine("Isolated database cleanup failed: " + exception.GetType().Name); }
            File.WriteAllText(Path.Combine(output, "crash-result.json"), JsonSerializer.Serialize(new
            { passed, checks = _checks, dropped, errorType, isolatedDatabase = scratch }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine($"CRASH PHASE2 {(passed ? "PASSED" : "FAILED")}: checks={_checks}, dropped={dropped}");
        return passed && dropped ? 0 : 1;
    }
}
