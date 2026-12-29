using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>Destructive integration test isolated to a fresh, uniquely named scratch database.</summary>
internal static class SelfTestLiveSqlGap26
{
    public static async Task RunAsync(DataServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string suffix = Guid.NewGuid().ToString("N");
        string database = "MuDsRepair_" + suffix;
        bool created = false;
        bool banTablesAvailable = true;   // 源库若无封禁两张表则置 false（见克隆段的降级注释）
                string phase = "create scratch database";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var adminOptions = options with { Database = "master", CaptureOnly = false };
        try
        {
            using (var admin = (OdbcConnection)new SqlConnectionFactory(adminOptions).Create())
            using (var command = admin.CreateCommand())
            {
                EnsureCurrentDatabase(admin, "master");
                command.CommandText = $"CREATE DATABASE [{database}]";
                command.CommandTimeout = 15;
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
                created = true;
            }

            var scratchOptions = options with { Database = database, CaptureOnly = false };
            using (var scratch = (OdbcConnection)new SqlConnectionFactory(scratchOptions).Create())
            {
                EnsureCurrentDatabase(scratch, database);
                foreach (string table in new[] { "CashShopData", "MuRummyCard", "warehouse", "QuestKillCount", "GameServerInfo", "SNSData", "HelperData", "ArtifactSystem", "EnhanceSkillTree", "MasterSkillTree", "FavoriteWarpList", "MonsterSoulConverterItem", "MonsterSoulConverterWeeklyPurchases", "Guild", "GuildMember", "Character" })
                {
                    phase = $"clone source schema/constraints/indexes for {table}";
                    await LiveSqlSchemaClone.CloneAsync(scratch, options.Database, table, deadline.Token).ConfigureAwait(false);
                    Console.WriteLine($"SCHEMA CLONE VERIFIED table={table}");
                }
                // 封禁两张表**按源库有无降级**：本机 MuOnline 自 2026-09-05 起就没有它们
                // （历史日志原样是 `对象名 'BanChatInfo' 无效` / 42S02-208），而仓库里没有可当
                // 「原版 DDL」的建表脚本 ⇒ 拒绝自造表结构冒充原版。源库有就顺带克隆并跑正向断言。
                foreach (string table in new[] { "BanChatInfo", "BanPostInfo" })
                {
                    try
                    {
                        await LiveSqlSchemaClone.CloneAsync(scratch, options.Database, table, deadline.Token).ConfigureAwait(false);
                        Console.WriteLine($"SCHEMA CLONE VERIFIED table={table}");
                    }
                    catch (InvalidOperationException)
                    {
                        banTablesAvailable = false;
                        Console.WriteLine($"SCHEMA CLONE SKIPPED table={table}（源库 {options.Database} 无此表；"
                                          + "封禁推送只跑「缺表即跳过且不吞另一支」那半边）");
                        break;
                    }
                }
                phase = "apply original S21 DeathExpRecovery migration";
                await LiveSqlSchemaClone.ApplyDeathExpRecoveryAsync(scratch, deadline.Token).ConfigureAwait(false);
                // Idempotency: the deployment script must be safe to run twice.
                await LiveSqlSchemaClone.ApplyDeathExpRecoveryAsync(scratch, deadline.Token).ConfigureAwait(false);
                Console.WriteLine("SCHEMA MIGRATION VERIFIED table=DeathExpRecovery (idempotent)");
                phase = "seed scratch fixtures";
                await SeedAsync(scratch, banTablesAvailable).ConfigureAwait(false);
                phase = "verify ODBC transaction rollback";
                VerifyRollback(scratch);
            }

            using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.LiveSqlGap26", database));
            var factory = new ScratchDbConnectionFactory(scratchOptions, database);
            phase = "execute production 0x18/07 handler";
            await VerifyCurrencyQueryAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "execute production 0x12/31 handler";
            await VerifyRummyUpdateAsync(0x31, log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "execute production 0x12/34 handler";
            await VerifyRummyUpdateAsync(0x34, log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "execute production warehouse save transaction with injected failure";
            await VerifyWarehouseSaveRollbackAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "execute production 0x0C/30 quest save transaction with injected failure";
            await VerifyQuestKillCountSaveRollbackAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "execute production 0xF2 DeathExpRecovery write/read";
            await VerifyDeathExpRecoveryAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "measure 0x07 serial allocation under concurrency";
            await VerifySerialAllocationAsync(log, factory, scratchOptions, options, deadline.Token).ConfigureAwait(false);
            phase = "verify 0x07 serial fail-closed under connection/lock-timeout pressure";
            await VerifySerialPressureAsync(log, factory, scratchOptions, options, deadline.Token).ConfigureAwait(false);
            phase = "measure 0x07 serial single-row X-lock throughput";
            await VerifySerialThroughputAsync(log, factory, scratchOptions, options, deadline.Token).ConfigureAwait(false);
            phase = "verify 0xFD/08·09 ban push over live SQL with injected missing table";
            await VerifyBanPushAsync(log, factory, scratchOptions, banTablesAvailable, deadline.Token).ConfigureAwait(false);
            phase = "verify SqlTemplate PType.Blob branches on live SQL";
            await VerifySqlTemplateBlobBranchesAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "verify PBlob skill-tree handlers on live SQL";
            await VerifyPBlobHandlersAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "verify D-2/D-3 rollback under injected CHECK failure";
            await VerifyRollbackInjectionAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "verify D-1 BanChat/BanPost on reconstructed minimal schema";
            await VerifyBanTablesOnReconstructedSchemaAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
            phase = "verify guild registry publishes 0x28 browse tail dword on live SQL";
            await VerifyGuildTailDwordAsync(log, factory, deadline.Token).ConfigureAwait(false);
            phase = "verify guild member level is re-read at join time (P1 cache staleness)";
            await VerifyGuildMemberLevelFreshnessAsync(log, factory, deadline.Token).ConfigureAwait(false);
        phase = "verify 0x04 coin-column read / aux-leg isolation / 0x10 52·54 failure frames on live SQL";
        await VerifySelectAndPlayTimeLegsAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
        phase = "measure 0x0F/04 concurrent WCoinP deduction boundary (V-06)";
        await VerifyCashShopDeductRaceAsync(log, factory, scratchOptions, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Do not echo raw ODBC exception text: providers may include connection details.
            string codes = ex is OdbcException odbc
                ? string.Join(",", odbc.Errors.Cast<OdbcError>().Select(error => $"{error.SQLState}/{error.NativeError}")) : "n/a";
            // 驱动文本按上面的 SQLSTATE 出，不回显原文；但我方自己的断言文本不含凭据，
            // 必须可见 —— 否则失败只剩一个 HRESULT，排障要整轮重跑（2026-10-31 实测踩过）。
            string own = OwnFailureDetail(ex);
            string schemaStage = string.Join(",", new[] { "ReadTableMetadataAsync", "ReadColumnsAsync", "ReadIndexesAsync", "ReadChecksAsync", "ReadCatalogCountsAsync", "CloneAsync" }
                .Where(name => ex.StackTrace?.Contains(name, StringComparison.Ordinal) == true));
            throw new InvalidOperationException($"ISOLATED SQL TEST FAILED at phase '{phase}' for scratch database {database} (created={created}); provider error type={ex.GetType().Name}, HRESULT=0x{ex.HResult:X8}, SQLSTATE/native={codes}, schemaStage={schemaStage}{own}; credentials and raw provider text omitted.");
        }
        finally
        {
            if (created)
            {
                if (database != "MuDsRepair_" + suffix || suffix.Length != 32 || suffix.Any(ch => !Uri.IsHexDigit(ch)))
                    throw new InvalidOperationException("Refusing cleanup: scratch DB name guard failed.");
                using var admin = (OdbcConnection)new SqlConnectionFactory(adminOptions).Create();
                EnsureCurrentDatabase(admin, "master");
                using var cleanup = admin.CreateCommand();
                cleanup.CommandText = $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]";
                cleanup.CommandTimeout = 15;
                try { await cleanup.ExecuteNonQueryAsync().ConfigureAwait(false); }
                catch (Exception ex)
                { throw new InvalidOperationException($"Scratch database cleanup failed for {database}; provider error type={ex.GetType().Name}, HRESULT=0x{ex.HResult:X8}; credentials and raw provider text omitted."); }
                using var verify = admin.CreateCommand();
                verify.CommandTimeout = 15;
                verify.CommandText = "SELECT DB_ID(?)";
                verify.Parameters.Add("@database", OdbcType.VarChar, 128).Value = database;
                object? remainingId = await verify.ExecuteScalarAsync().ConfigureAwait(false);
                if (remainingId is not null and not DBNull)
                    throw new InvalidOperationException($"Scratch database cleanup verification failed for {database}: DB_ID still exists.");
                Console.WriteLine($"CLEANUP VERIFIED database={database}");
            }
        }
        Console.WriteLine($"ISOLATED SQL TEST PASSED database={database}; source database used for metadata only");
    }

    /// <summary>
    /// 沿 InnerException 链挑出**我方**的断言文本（跳过驱动与包装层，驱动原文可能带连接信息）。
    /// </summary>
    private static string OwnFailureDetail(Exception ex)
    {
        var parts = new List<string>();
        for (Exception? e = ex; e is not null && parts.Count < 3; e = e.InnerException)
        {
            if (e is OdbcException or AggregateException) continue;
            if (!string.IsNullOrWhiteSpace(e.Message)) parts.Add(e.Message);
        }
        return parts.Count == 0 ? string.Empty : " own-detail=" + string.Join(" <- ", parts);
    }

    private static async Task VerifyCurrencyQueryAsync(ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        byte[] req = new byte[CCashShopSingleCurrencyQueryHandler.RequestMinLength];
        req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[6] = 0x07; req[8] = 0x18;
        Encoding.GetEncoding("GBK").GetBytes("账号甲").CopyTo(req, 12);
        using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
        await new CCashShopSingleCurrencyQueryHandler(log, db, options).HandleAsync(req, peer.Connection, ct).ConfigureAwait(false);
        byte[] frame = await peer.ReadAsync(CCashShopSingleCurrencyQueryHandler.FrameSize, ct).ConfigureAwait(false);
        if (BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(276, 4)) != 123456)
            throw new InvalidOperationException("0x18/07 did not return the seeded WCoinP value.");
        using var verify = (OdbcConnection)db.Create();
        using var cmd = verify.CreateCommand(); cmd.CommandTimeout = 15; cmd.CommandText = "SELECT WCoinP FROM dbo.CashShopData WHERE AccountID=?";
        cmd.Parameters.Add("@p1", OdbcType.VarChar, 11).Value = "账号甲";
        object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        if (Convert.ToInt32(value) != 123456) throw new InvalidOperationException("0x18/07 changed the private fixture row.");
    }

    // ── V-06（2026-11-04）：0x0F/04 的并发扣币边界 ──────────────────────────────
    // 原版 `sub_14004f1a0` 是「SELECT 取值 → 判够不够 → UPDATE 写回」三步，不开事务也不加锁提示 ⇒
    // 两个并发请求同时读同一行时，后写的那条会覆盖前一条的扣减（lost update）。在位实现逐句同构
    // ⇒ 这是**接受的原版行为边界**，不是待修缺陷。这条台架把该边界钉住并量化：
    //   · 两支都必须回 40B 且 `[32]=0`（两支都"成功"正是竞态的表征，谁都不报错）；
    //   · 终态只允许「起始 − 一次」(丢一次扣减) 或「起始 − 两次」(恰好串行) ⇒ 出现第三种值就是真回归；
    //   · 丢扣减的轮数只记录、不硬断言（不写"必须 ≥1"，否则就成了随调度抖动的脆针）。
    // 将来若改成原子扣减（`UPDATE … SET WCoinP=WCoinP-? WHERE WCoinP>=?`），本条的终态分布会变 ⇒
    // 那时必须连同总账 §四「与原版同形」的裁定一起改，而不是悄悄换语义。
    private static async Task VerifyCashShopDeductRaceAsync(ServerLog log, IDbConnectionFactory db,
        DataServerOptions options, CancellationToken ct)
    {
        const string account = "DS27RACE";
        const int start = 1000, want = 400, rounds = 6;
        var gbk = Encoding.GetEncoding("GBK");

        static byte[] BuildRequest(string account, int want, Encoding gbk)
        {
            byte[] req = new byte[48];
            req[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
            req[5] = 0xF9; req[6] = 0x04; req[8] = 0x0F;
            gbk.GetBytes(account).CopyTo(req, 12);
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(44, 4), want);
            return req;
        }

        int lost = 0;
        for (int round = 0; round < rounds; round++)
        {
            using (var prep = (OdbcConnection)db.Create())
            using (var cmd = prep.CreateCommand())
            {
                cmd.CommandTimeout = 15;
                cmd.CommandText = "DELETE FROM dbo.CashShopData WHERE AccountID=?;" +
                    " INSERT INTO dbo.CashShopData(AccountID,WCoinP) VALUES(?,?)";
                cmd.Parameters.Add("@a1", OdbcType.VarChar, 11).Value = account;
                cmd.Parameters.Add("@a2", OdbcType.VarChar, 11).Value = account;
                cmd.Parameters.Add("@p", OdbcType.Int).Value = start;
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using var first = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
            using var second = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
            byte[] req = BuildRequest(account, want, gbk);
            var handler = new CCashShopPointHandler(log, db, options);
            await Task.WhenAll(handler.HandleAsync(req, first.Connection, ct),
                handler.HandleAsync(req, second.Connection, ct)).ConfigureAwait(false);
            foreach (var peer in new[] { first, second })
            {
                byte[] frame = await peer.ReadAsync(40, ct).ConfigureAwait(false);
                if (frame[32] != 0)
                    throw new InvalidOperationException(
                        $"0x0F/04 并发第 {round} 轮有支回了 status={frame[32]}（期望两支都回 0）");
            }

            int after;
            using (var verify = (OdbcConnection)db.Create())
            using (var cmd = verify.CreateCommand())
            {
                cmd.CommandTimeout = 15;
                cmd.CommandText = "SELECT WCoinP FROM dbo.CashShopData WHERE AccountID=?";
                cmd.Parameters.Add("@a", OdbcType.VarChar, 11).Value = account;
                after = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
            }
            if (after == start - want) lost++;
            else if (after != start - 2 * want)
                throw new InvalidOperationException(
                    $"0x0F/04 并发第 {round} 轮终态 {after}：既不是丢一次扣减({start - want})也不是串行({start - 2 * want})");
        }
        log.Info($"[LiveSql] 0x0F/04 并发扣币 {rounds} 轮：丢一次扣减 {lost} 轮 / 串行 {rounds - lost} 轮" +
                 "（三步非原子 ⇒ 与原版同形，记入总账 §四 接受的原版行为边界）");
    }

    private static async Task VerifyRummyUpdateAsync(byte sub, ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        byte sequence = sub == 0x31 ? (byte)7 : (byte)8;
        byte slot = sub == 0x31 ? (byte)4 : (byte)9;
        byte status = sub == 0x31 ? (byte)5 : (byte)6;
        byte reqSequence = sub == 0x31 ? sequence : status;
        byte reqStatus = sub == 0x31 ? status : sequence;
        byte[] req = new byte[35]; req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[6] = sub; req[8] = 0x12; Encoding.GetEncoding("GBK").GetBytes("测试员").CopyTo(req, 21);
        req[32] = slot; req[33] = reqStatus; req[34] = reqSequence;
        using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
        await new CMuRummyCardUpdateHandler(sub, log, db, options).HandleAsync(req, peer.Connection, ct).ConfigureAwait(false);
        if (peer.Client.Available != 0) throw new InvalidOperationException($"0x12/{sub:X2} unexpectedly acknowledged the write.");
        using var verify = (OdbcConnection)db.Create();
        using var cmd = verify.CreateCommand(); cmd.CommandTimeout = 15; cmd.CommandText = "SELECT Slot,Status,Sequence FROM dbo.MuRummyCard WHERE Name=? AND Sequence=?";
        cmd.Parameters.Add("@name", OdbcType.VarChar, 10).Value = "测试员"; cmd.Parameters.Add("@seq", OdbcType.TinyInt).Value = sequence;
        using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        if (!await reader.ReadAsync().ConfigureAwait(false) || Convert.ToByte(reader.GetValue(0)) != slot
            || Convert.ToByte(reader.GetValue(1)) != status || Convert.ToByte(reader.GetValue(2)) != sequence)
            throw new InvalidOperationException($"0x12/{sub:X2} did not persist the expected Slot/Status/Sequence tuple.");
    }

    private static async Task VerifyQuestKillCountSaveRollbackAsync(ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        const long characterIndex = 270043;
        const string name = "DS27QK";

        static byte[] BuildRequest(int questIndex, int killCount1)
        {
            byte[] req = new byte[88];
            req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
            req[5] = 0xF9; req[6] = 0x30; req[8] = 0x0C;
            Encoding.GetEncoding("GBK").GetBytes(name).CopyTo(req, 23);
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(36, 4), questIndex);
            for (int i = 0; i < 5; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(40 + i * 4, 4), 21 + i);
                BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(60 + i * 4, 4), i == 0 ? killCount1 : 102 + i);
            }
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(80, 8), characterIndex);
            return req;
        }

        async Task SeedAsync(int questIndex, int killCount1)
        {
            using var conn = (OdbcConnection)db.Create();
            using (var del = conn.CreateCommand())
            {
                del.CommandTimeout = 15;
                del.CommandText = "DELETE FROM dbo.QuestKillCount WHERE CharacterIndex=?";
                del.Parameters.Add("@c", OdbcType.BigInt).Value = characterIndex;
                await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using var ins = conn.CreateCommand();
            ins.CommandTimeout = 15;
            ins.CommandText = "INSERT INTO dbo.QuestKillCount (Name,QuestIndex,MonsterClass1,KillCount1,MonsterClass2,KillCount2,MonsterClass3,KillCount3,MonsterClass4,KillCount4,MonsterClass5,KillCount5,CharacterIndex) " +
                              "VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)";
            ins.Parameters.Add("@n", OdbcType.VarChar, 10).Value = name;
            ins.Parameters.Add("@q", OdbcType.Int).Value = questIndex;
            for (int i = 0; i < 5; i++)
            {
                ins.Parameters.Add($"@m{i}", OdbcType.Int).Value = 21 + i;
                ins.Parameters.Add($"@k{i}", OdbcType.Int).Value = i == 0 ? killCount1 : 102 + i;
            }
            ins.Parameters.Add("@c", OdbcType.BigInt).Value = characterIndex;
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        async Task<(int QuestIndex, int KillCount1)> ReadAsync()
        {
            using var conn = (OdbcConnection)db.Create();
            using var cmd = conn.CreateCommand();
            cmd.CommandTimeout = 15;
            cmd.CommandText = "SELECT QuestIndex,KillCount1 FROM dbo.QuestKillCount WHERE CharacterIndex=?";
            cmd.Parameters.Add("@c", OdbcType.BigInt).Value = characterIndex;
            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                throw new InvalidOperationException("QuestKillCount fixture row disappeared.");
            return (Convert.ToInt32(reader.GetValue(0)), Convert.ToInt32(reader.GetValue(1)));
        }

        var handler = new CQuestKillCountSaveHandler(log, db, options);
        await SeedAsync(1, 1).ConfigureAwait(false);
        using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
            await handler.HandleAsync(BuildRequest(42, 101), peer.Connection, ct).ConfigureAwait(false);
        var success = await ReadAsync().ConfigureAwait(false);
        if (success != (42, 101))
            throw new InvalidOperationException("Production 0x0C/30 handler did not persist the successful control write.");

        await SeedAsync(1, 1).ConfigureAwait(false);
        using (var conn = (OdbcConnection)db.Create())
        using (var trigger = conn.CreateCommand())
        {
            trigger.CommandTimeout = 15;
            trigger.CommandText = "CREATE TRIGGER dbo.ds27_fail_questkill ON dbo.QuestKillCount AFTER UPDATE AS BEGIN SET NOCOUNT ON; THROW 51027, 'DS27 isolated failure injection', 1; END";
            await trigger.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        try
        {
            using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
            await handler.HandleAsync(BuildRequest(99, 999), peer.Connection, ct).ConfigureAwait(false);
        }
        finally
        {
            using var conn = (OdbcConnection)db.Create();
            using var drop = conn.CreateCommand();
            drop.CommandTimeout = 15;
            drop.CommandText = "IF OBJECT_ID('dbo.ds27_fail_questkill','TR') IS NOT NULL DROP TRIGGER dbo.ds27_fail_questkill";
            await drop.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        var rolledBack = await ReadAsync().ConfigureAwait(false);
        if (rolledBack != (1, 1))
            throw new InvalidOperationException("Production 0x0C/30 save did not roll back after the injected UPDATE failure.");
    }

    private static async Task VerifyDeathExpRecoveryAsync(ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        const long characterIndex = 270044;

        static byte[] BuildWrite(int cnt, long lastTime, byte fill)
        {
            byte[] req = new byte[232];
            req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
            req[5] = 0xF9; req[6] = 0x06; req[8] = 0xF2;
            Encoding.GetEncoding("GBK").GetBytes("DS27DR").CopyTo(req, 12);
            Encoding.GetEncoding("GBK").GetBytes("DS27DR").CopyTo(req, 32);
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(48, 8), characterIndex);
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(56, 4), cnt);
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(64, 8), lastTime);
            Array.Fill(req, fill, 72, 160);
            return req;
        }

        static byte[] BuildRead()
        {
            byte[] req = new byte[56];
            req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
            req[5] = 0xF9; req[6] = 0x05; req[8] = 0xF2;
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(48, 8), characterIndex);
            return req;
        }

        var handler = new CMonsterSoulConverterHandler(log, db, options);
        using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
            await handler.HandleAsync(BuildWrite(3, 1700000000, 0x00), peer.Connection, ct).ConfigureAwait(false);
        using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
            await handler.HandleAsync(BuildWrite(4, 1700000001, 0x41), peer.Connection, ct).ConfigureAwait(false);

        byte[] frame;
        using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
        {
            await handler.HandleAsync(BuildRead(), peer.Connection, ct).ConfigureAwait(false);
            frame = await peer.ReadAsync(208, ct).ConfigureAwait(false);
        }
        if (frame[6] != 0x05 || frame[8] != 0xF2 || frame[32] != 0)
            throw new InvalidOperationException("Production 0xF2/0x05 did not return the existing row marker.");
        if (BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(36, 4)) != 4
            || BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(40, 8)) != 1700000001)
            throw new InvalidOperationException("Production 0xF2/0x05 returned stale cnt/lastTime.");
        for (int i = 0; i < 160; i++)
            if (frame[48 + i] != 0x41)
                throw new InvalidOperationException("Production 0xF2 RecoveryList did not round-trip as raw 160-byte binary.");
    }

    private static async Task SeedAsync(OdbcConnection connection, bool banTablesAvailable)
    {
        using (var c = connection.CreateCommand())
        {
            c.CommandTimeout = 15;
            c.CommandText = "INSERT INTO dbo.CashShopData(AccountID,WCoinP) VALUES(?,?)";
            c.Parameters.Add("@a", OdbcType.VarChar, 11).Value = "账号甲";
            c.Parameters.Add("@w", OdbcType.Int).Value = 123456;
            await c.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        foreach (byte seq in new byte[] { 7, 8 })
        {
            using var c = connection.CreateCommand(); c.CommandTimeout = 15; c.CommandText = "INSERT INTO dbo.MuRummyCard(Name,Slot,Status,Sequence) VALUES(?,?,?,?)";
            c.Parameters.Add("@n", OdbcType.VarChar, 10).Value = "测试员";
            c.Parameters.Add("@s", OdbcType.TinyInt).Value = (byte)1;
            c.Parameters.Add("@st", OdbcType.TinyInt).Value = (byte)2;
            c.Parameters.Add("@q", OdbcType.TinyInt).Value = seq;
            await c.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        // 0xFD/08·09 封禁推送用例的夹具：两张表各一行（BanPostInfo 那行留着证明
        // 「BanChatInfo 坏掉时另一支仍发得出」）；账号/角色名走 GBK，顺带覆盖中文名的封禁帧。
        if (!banTablesAvailable) return;   // 源库没这两张表 ⇒ 不建、不灌（正向断言随之跳过）
        foreach (string table in new[] { "BanChatInfo", "BanPostInfo" })
        {
            using var c = connection.CreateCommand();
            c.CommandTimeout = 15;
            c.CommandText = $"INSERT INTO dbo.{table}(Account,Name,BanTime) VALUES(?,?,?)";
            c.Parameters.Add("@a", OdbcType.VarChar, 10).Value = BanAccount;
            c.Parameters.Add("@n", OdbcType.VarChar, 10).Value = BanName;
            c.Parameters.Add("@b", OdbcType.Int).Value = BanTimeValue;
            await c.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private static void VerifyRollback(OdbcConnection connection)
    {
        using var tx = connection.BeginTransaction();
        using (var write = connection.CreateCommand())
        {
            write.Transaction = tx; write.CommandTimeout = 15; write.CommandText = "UPDATE dbo.CashShopData SET WCoinP=999999 WHERE AccountID=?";
            write.Parameters.Add("@a", OdbcType.VarChar, 11).Value = "账号甲"; write.ExecuteNonQuery();
        }
        tx.Rollback();
        using var read = connection.CreateCommand(); read.CommandTimeout = 15; read.CommandText = "SELECT WCoinP FROM dbo.CashShopData WHERE AccountID=?";
        read.Parameters.Add("@a", OdbcType.VarChar, 11).Value = "账号甲";
        if (Convert.ToInt32(read.ExecuteScalar()) != 123456) throw new InvalidOperationException("ODBC transaction rollback did not restore the private fixture value.");
    }

    private static async Task VerifyWarehouseSaveRollbackAsync(ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        const long accountIndex = 270042;
        byte[] originalItems = Enumerable.Repeat((byte)0xA5, 6000).ToArray();
        using (var seed = (OdbcConnection)db.Create())
        using (var cmd = seed.CreateCommand())
        {
            cmd.CommandTimeout = 15;
            cmd.CommandText = "INSERT INTO dbo.warehouse(AccountID,Items,Money,EndUseDate,DbVersion,pw,AccountIndex) VALUES(?,?,?,GETDATE(),3,?,?)";
            cmd.Parameters.Add("@a", OdbcType.VarChar, 10).Value = "DS27TX";
            cmd.Parameters.Add("@i", OdbcType.VarBinary, 6000).Value = originalItems;
            cmd.Parameters.Add("@m", OdbcType.Int).Value = 41;
            cmd.Parameters.Add("@p", OdbcType.SmallInt).Value = (short)7;
            cmd.Parameters.Add("@k", OdbcType.BigInt).Value = accountIndex;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        byte[] req = new byte[6048]; req[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[6] = 0x30; req[8] = 0x05;
        Encoding.GetEncoding("GBK").GetBytes("DS27TX").CopyTo(req, 12);
        Enumerable.Repeat((byte)0x3C, 6000).ToArray().CopyTo(req, 23);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(6024, 4), 999);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(6028, 4), 19);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(6032, 4), 0);
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(6040, 8), accountIndex);
        var handler = new WarehouseHandler(0x30, log, db, options);
        await InvokeWarehouseSaveAsync(handler, req, ct).ConfigureAwait(false);
        var success = await ReadWarehouseAsync(db, accountIndex, ct).ConfigureAwait(false);
        if (!success.Items.SequenceEqual(Enumerable.Repeat((byte)0x3C, 6000)) || success.Money != 999 || success.Pw != 19)
            throw new InvalidOperationException("Production WarehouseHandler successful control save did not update Items/Money/pw.");

        using (var reset = (OdbcConnection)db.Create()) using (var cmd = reset.CreateCommand())
        {
            cmd.CommandTimeout = 15; cmd.CommandText = "UPDATE dbo.warehouse SET Items=?,Money=41,pw=7 WHERE AccountIndex=?";
            cmd.Parameters.Add("@i", OdbcType.VarBinary, 6000).Value = originalItems;
            cmd.Parameters.Add("@k", OdbcType.BigInt).Value = accountIndex;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        using (var inject = (OdbcConnection)db.Create())
        using (var cmd = inject.CreateCommand())
        {
            cmd.CommandTimeout = 15;
            cmd.CommandText = "CREATE TRIGGER dbo.ds27_fail_warehouse_pw ON dbo.warehouse AFTER UPDATE AS BEGIN SET NOCOUNT ON; IF UPDATE(pw) THROW 51027, 'DS27 isolated failure injection', 1; END";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        // Prove the failpoint is specifically the second, pw-only statement. The trigger permits
        // the first Items/Money update and throws only when that later UPDATE reaches it.
        await InvokeWarehouseSaveAsync(handler, req, ct).ConfigureAwait(false);
        var rolledBack = await ReadWarehouseAsync(db, accountIndex, ct).ConfigureAwait(false);
        if (!rolledBack.Items.SequenceEqual(originalItems) || rolledBack.Money != 41 || rolledBack.Pw != 7)
            throw new InvalidOperationException("Production WarehouseHandler save did not roll back its first update after the injected second-statement failure.");
    }

    private static async Task InvokeWarehouseSaveAsync(WarehouseHandler handler, byte[] req, CancellationToken ct)
    {
        using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
        await handler.HandleAsync(req, peer.Connection, ct).ConfigureAwait(false);
    }

    private static async Task<(byte[] Items, int Money, int Pw)> ReadWarehouseAsync(IDbConnectionFactory db, long accountIndex, CancellationToken ct)
    {
        using var verify = (OdbcConnection)db.Create(); using var read = verify.CreateCommand();
        read.CommandTimeout = 15; read.CommandText = "SELECT Items,Money,pw FROM dbo.warehouse WHERE AccountIndex=?";
        read.Parameters.Add("@k", OdbcType.BigInt).Value = accountIndex;
        using var result = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await result.ReadAsync(ct).ConfigureAwait(false)) throw new InvalidOperationException("Warehouse fixture row disappeared.");
        return ((byte[])result.GetValue(0), Convert.ToInt32(result.GetValue(1)), Convert.ToInt32(result.GetValue(2)));
    }

    // ── 0x07 取号并发（总账 §三「跨服/并发契约」里唯一可实测的那一半）──────────
    //
    // 判据来自**原过程体本身**：过程 DDL 不在仓库里 ⇒ 运行时从源库读 OBJECT_DEFINITION 原文，
    // 再 CREATE 进隔离库 —— 拒绝手写代替品，否则测的是我自己的过程而不是原版的。原文形状：
    //   begin transaction
    //       update GameServerInfo set @ItemSerial = ItemCount = ItemCount+1   -- ★ 无 WHERE
    //       if (@@error <> 0) rollback transaction / select -1
    //       else commit transaction / select @ItemSerial
    // ⇒ 不重号由**行锁 + 显式事务**保证（不是由 DS 保证），且全表一行 ⇒ 所有取号串行在这一个键上，
    //   这同时是池化/吞吐上限的实测点。失败支的 -1 原版不判（`sub_140022D60:16` 直接 atoi 取值），
    //   本实现同形 ⇒ 这里只断言它没被触发。
    private const int SerialCalls = 16;
    private const int SerialBase = 500000;

    // ── 0xFD/08·09 封禁推送（真 SQL 层）──────────────────────────────────────────
    // 本轮把这条支的出站键从 0x04/00 改回 0xFD/sub（`SendFrameAsDevsAsync` 就地重写帧头，
    // 手工钉的 [6]/[8] 被实参覆盖）。它按 OdbcCommand 强绑 ⇒ 脚本化自检进不去，
    // 所以只在 --isolated-db-test 里验；同时验「一表坏不得吃掉另一表那帧」（原版是两条独立 if）。
    private const string BanAccount = "账号甲";
    private const string BanName = "封禁者";
    private const string BanNameMissing = "无名角色";
    private const int BanTimeValue = 1777777;
    private const string BanChatVisible = "BanChatInfo";
    private const string BanChatHidden = "MuDsRepair_hidden_BanChatInfo";

    private static async Task VerifyBanPushAsync(ServerLog log, IDbConnectionFactory db,
        DataServerOptions scratchOptions, bool banTablesAvailable, CancellationToken ct)
    {
        byte[] req = BuildBanRequest(BanName);
        var handler = new CCharacterSelectHandler(log, db, scratchOptions);

        if (banTablesAvailable)
        {
            // ① 两张表都有行 ⇒ 各发一帧：键 0xFD/08、0xFD/09，BanTime 在 [12..15]，[10..11] 原样回显。
            using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
            {
                using var conn = db.Create();
                await handler.SendBanFrame(conn, BanChatVisible, 0x08, req, peer.Connection, ct).ConfigureAwait(false);
                ExpectBanFrame(await peer.ReadAsync(20, ct).ConfigureAwait(false), 0x08, req, "both-rows");
                await handler.SendBanFrame(conn, "BanPostInfo", 0x09, req, peer.Connection, ct).ConfigureAwait(false);
                ExpectBanFrame(await peer.ReadAsync(20, ct).ConfigureAwait(false), 0x09, req, "both-rows");
            }

            // ② 有表无行 ⇒ 安静（原版把「无行」与「执行失败」折成同一条不发帧但继续的支）。
            using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
            {
                using var conn = db.Create();
                await handler.SendBanFrame(conn, BanChatVisible, 0x08, BuildBanRequest(BanNameMissing), peer.Connection, ct)
                    .ConfigureAwait(false);
                if (peer.Client.GetStream().DataAvailable)
                    throw new InvalidOperationException("BAN PUSH NO-ROW: 无封禁行却外发了 0xFD/08。");
            }

            // ③ 故障注入：把 BanChatInfo 整表改名 ⇒ 本支「无帧 + 不抛」，
            //    且 BanPostInfo 那帧**照发** —— 这正是本轮改掉「两支共用一个 try」后的回归点。
            await SetBanChatTableHiddenAsync(db, hide: true, ct).ConfigureAwait(false);
            try
            {
                using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
                using var conn = db.Create();
                await handler.SendBanFrame(conn, BanChatVisible, 0x08, req, peer.Connection, ct).ConfigureAwait(false);
                if (peer.Client.GetStream().DataAvailable)
                    throw new InvalidOperationException("BAN PUSH INJECTED: BanChatInfo 已改名却仍外发帧。");
                await handler.SendBanFrame(conn, "BanPostInfo", 0x09, req, peer.Connection, ct).ConfigureAwait(false);
                ExpectBanFrame(await peer.ReadAsync(20, ct).ConfigureAwait(false), 0x09, req, "missing-table-isolation");
            }
            finally
            {
                await SetBanChatTableHiddenAsync(db, hide: false, ct).ConfigureAwait(false);
            }

            // ④ 复原后 0x08 又发得出来 ⇒ 上面那次的安静确实是「本支跳过」，不是连接被打坏。
            using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
            {
                using var conn = db.Create();
                await handler.SendBanFrame(conn, BanChatVisible, 0x08, req, peer.Connection, ct).ConfigureAwait(false);
                ExpectBanFrame(await peer.ReadAsync(20, ct).ConfigureAwait(false), 0x08, req, "restored");
            }

            log.Info("BAN PUSH VERIFIED 0xFD/08·09 = 20B（BanTime@[12..15]、[10..11] 回显）；"
                     + "无行=安静；缺表=本支跳过且另一支照发；复原=再发得出");
            return;
        }

        // ⑤ 本机态（源库无这两张表）也要钉住本轮真正的缺陷：**缺表必须本支跳过、不许抛、
        //    也不许吃掉另一支**。旧写法两支共用一个 try ⇒ 第一条 208 就把第二条一起吞进 catch。
        using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
        {
            using var conn = db.Create();
            await handler.SendBanFrame(conn, BanChatVisible, 0x08, req, peer.Connection, ct).ConfigureAwait(false);
            await handler.SendBanFrame(conn, "BanPostInfo", 0x09, req, peer.Connection, ct).ConfigureAwait(false);
            if (peer.Client.GetStream().DataAvailable)
                throw new InvalidOperationException("BAN PUSH MISSING-TABLES: 两张封禁表都不在库里却外发了帧。");
        }
        log.Info("BAN PUSH VERIFIED (本机态) 缺表=两支各自跳过、无异常外抛、无帧外送；"
                 + "正向帧布局（0xFD/08·09 = 20B、BanTime@[12..15]）待源库有表时自动启用");
    }

    private static byte[] BuildBanRequest(string name)
    {
        Handlers.GbkInit.Ensure();
        var gbk = System.Text.Encoding.GetEncoding("GBK");
        var req = new byte[53];
        req[10] = 0x2B;
        req[11] = 0x07;
        gbk.GetBytes(BanAccount).CopyTo(req, 12);   // [12..22] 账号（11B 定长，GBK）
        gbk.GetBytes(name).CopyTo(req, 32);         // [32..42] 角色名
        return req;
    }

    private static void ExpectBanFrame(byte[] frame, byte sub, byte[] req, string stage)
    {
        if (frame.Length != 20 || frame[0] != 0x38 || frame[5] != 0xF9)
            throw new InvalidOperationException($"BAN PUSH {stage}: 帧长/标记不对（len={frame.Length} [0]={frame[0]:X2} [5]={frame[5]:X2}）。");
        if (System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) != 20)
            throw new InvalidOperationException($"BAN PUSH {stage}: [1..4] 帧长字段不是 20。");
        if (frame[8] != 0xFD || frame[6] != sub)
            throw new InvalidOperationException(
                $"BAN PUSH {stage}: 出站键是 0x{frame[8]:X2}/0x{frame[6]:X2}，应为 0xFD/0x{sub:X2}"
                + "（本轮修的就是它被实参覆盖成 0x04/0x00）。");
        if (frame[10] != req[10] || frame[11] != req[11])
            throw new InvalidOperationException($"BAN PUSH {stage}: [10..11] 未按请求回显。");
        if (System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12, 4)) != BanTimeValue)
            throw new InvalidOperationException($"BAN PUSH {stage}: [12..15] 不是夹具写入的 BanTime={BanTimeValue}。");
    }

    private static async Task SetBanChatTableHiddenAsync(IDbConnectionFactory db, bool hide, CancellationToken ct)
    {
        string from = hide ? BanChatVisible : BanChatHidden;
        string to = hide ? BanChatHidden : BanChatVisible;
        using var conn = (OdbcConnection)db.Create();
        using (var cmd = (OdbcCommand)conn.CreateCommand())
        {
            cmd.CommandTimeout = 30;
            cmd.CommandText = "EXEC sp_rename ?, ?";
            cmd.Parameters.Add(new OdbcParameter("@f", OdbcType.VarChar) { Value = "dbo." + from });
            cmd.Parameters.Add(new OdbcParameter("@t", OdbcType.VarChar) { Value = to });
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        using var verify = (OdbcCommand)conn.CreateCommand();
        verify.CommandTimeout = 15;
        verify.CommandText = "SELECT OBJECT_ID(?)";
        verify.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = "dbo." + to });
        if (await verify.ExecuteScalarAsync(ct).ConfigureAwait(false) is null or DBNull)
            throw new InvalidOperationException($"BAN PUSH 故障注入复原失败：dbo.{to} 不存在。");
    }

    private static async Task VerifySerialAllocationAsync(ServerLog log, IDbConnectionFactory db,
        DataServerOptions scratchOptions, DataServerOptions sourceOptions, CancellationToken ct)
    {
        await CloneItemSerialProcAsync(db, sourceOptions, ct).ConfigureAwait(false);
        await SeedSerialCounterAsync(db, SerialBase, ct).ConfigureAwait(false);

        // 掉率闸门关掉（装载缺文件 ⇒ Enabled=false）：本用例只测取号链本身，闸门另有内存判据。
        var dropLimit = ItemDropLimitTable.Load(
            Path.Combine(Path.GetTempPath(), "DataServer.LiveSqlGap26", "absent-ItemDropLimit.xml"));
        if (dropLimit.Enabled) throw new InvalidOperationException("取号并发用例要求掉率闸门未启用。");

        var calls = new Task<byte[]>[SerialCalls];
        for (int i = 0; i < SerialCalls; i++)
        {
            int ordinal = i;
            calls[i] = Task.Run(async () =>
            {
                using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
                await new CItemSerialHandler(log, db, scratchOptions, dropLimit)
                    .HandleAsync(BuildSerialRequest(ordinal), peer.Connection, ct).ConfigureAwait(false);
                return await peer.ReadAsync(CItemSerialHandler.FrameSize, ct).ConfigureAwait(false);
            }, ct);
        }
        byte[][] frames = await Task.WhenAll(calls).ConfigureAwait(false);

        var serials = new List<int>(SerialCalls);
        foreach (byte[] frame in frames)
        {
            if (frame.Length != CItemSerialHandler.FrameSize || frame[0] != 0x38 || frame[8] != 0x07 || frame[6] != 0x00)
                throw new InvalidOperationException("0x07 并发用例收到非预期帧头。");
            // [78]=1 的两种成因：闸门拦截，或 DB 异常支 —— 都说明没真正跑到 EXEC 取号支。
            if (frame[78] != 0)
                throw new InvalidOperationException("0x07 并发用例落到拦截帧 ([78]=1)；取号链没走到 EXEC 支。");
            int serial = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(36, 4));
            if (serial == -1)
                throw new InvalidOperationException("WZ_GetItemSerial 走了 @@error 支返回 -1（原版与本实现都不判这个值，见本用例注释）。");
            serials.Add(serial);
        }

        if (serials.Distinct().Count() != SerialCalls)
            throw new InvalidOperationException($"0x07 并发取号出现重号：{string.Join(',', serials)}");
        IEnumerable<int> ordered = serials.OrderBy(v => v);
        if (!ordered.SequenceEqual(Enumerable.Range(SerialBase + 1, SerialCalls)))
            throw new InvalidOperationException(
                $"0x07 并发取号不是 base+1..base+{SerialCalls} 的连续区间：{string.Join(',', ordered)}");

        using (var verify = (OdbcConnection)db.Create())
        using (var cmd = verify.CreateCommand())
        {
            cmd.CommandTimeout = 15;
            cmd.CommandText = "SELECT ItemCount FROM dbo.GameServerInfo";
            int final = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
            if (final != SerialBase + SerialCalls)
                throw new InvalidOperationException(
                    $"GameServerInfo.ItemCount 终态 {final}，应为 {SerialBase + SerialCalls}（号已发出而计数没跟上 ⇒ 事务边界不符原过程语义）。");
        }

        Console.WriteLine($"SERIAL CONCURRENCY VERIFIED calls={SerialCalls} distinct={serials.Distinct().Count()} " +
                          $"range={SerialBase + 1}..{SerialBase + SerialCalls} counter={SerialBase + SerialCalls}");
    }

    // ── 0x07 取号在连接获取失败/行锁等待超时下的行为（总账 §三·二「并发与故障注入」欠账）──
    //
    // ODBC 路径没有 .NET 托管连接池（每条 Create() 都是真连接），「池耗尽」在本栈的真实形态是
    // ①连接获取抛异常、②语句在行锁上等待超时。两支的真库实测形状：
    //   支① 连接获取抛真 OdbcException ⇒ 落 CItemSerialHandler 的 catch ⇒ [78]=1 拦截帧（fail-closed）；
    //   支② 锁等待超时（SET LOCK_TIMEOUT 注入，会话级、不改 handler 代码）的形状**随驱动而变**
    //        （2026-10-31 在同一台机、同一份库、同一份代码上两种都实测到）：legacy `{SQL Server}` 不把
    //        服务端 1222 上抛 ⇒ 原过程 `if @@error<>0 rollback / select -1` 生效 ⇒ 成功帧 serial=-1；
    //        `ODBC Driver 17` 把 1222+「语句已终止」以 OdbcException 上抛 ⇒ fail-closed [78]=1。
    //        两支都不发真号、都不推进计数器 ⇒ 判据取「没发出真号 + 计数器不动」这一不变量，两种形状都放行。
    // 两支都断言：进程不死、计数器不动；支③解除注入后取号链立刻恢复连续发号。
    // ⚠ 本 phase 原先把支②钉成「必然是 serial=-1」一种，换驱动就当场假红（账面写 14 phase PASSED 的
    //   那次用的正是 legacy 驱动）；给 GS 的 -1 号如何处置是上游语义（原版 atoi 同样不判）。
    private const int SerialPressureBase = 600000;
    private const int SerialPressureCalls = 4;
    private const int SerialLockTimeoutMs = 1500;

    private static async Task VerifySerialPressureAsync(ServerLog log, IDbConnectionFactory db,
        DataServerOptions scratchOptions, DataServerOptions sourceOptions, CancellationToken ct)
    {
        await CloneItemSerialProcAsync(db, sourceOptions, ct).ConfigureAwait(false);
        await SeedSerialCounterAsync(db, SerialPressureBase, ct).ConfigureAwait(false);
        var dropLimit = ItemDropLimitTable.Load(
            Path.Combine(Path.GetTempPath(), "DataServer.LiveSqlGap26", "absent-ItemDropLimit.xml"));
        if (dropLimit.Enabled) throw new InvalidOperationException("取号压力用例要求掉率闸门未启用。");

        // 支①：连接获取失败（工厂前 1 次 Create() 抛真 OdbcException）⇒ [78]=1，计数器不动。
        var createFailFactory = new CreateFailConnectionFactory(db, failuresLeft: 1);
        using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
        {
            await new CItemSerialHandler(log, createFailFactory, scratchOptions, dropLimit)
                .HandleAsync(BuildSerialRequest(0), peer.Connection, ct).ConfigureAwait(false);
            byte[] frame = await peer.ReadAsync(CItemSerialHandler.FrameSize, ct).ConfigureAwait(false);
            AssertBlockedFrame(frame, "连接获取失败支");
        }
        if (await ReadSerialCounterAsync(db, ct).ConfigureAwait(false) != SerialPressureBase)
            throw new InvalidOperationException("连接获取失败支消耗了 GameServerInfo.ItemCount（fail-closed 不成立）。");

        // 支②：行锁等待超时。持锁连接先占 X 锁不提交；被测连接经 SET LOCK_TIMEOUT 注入。
        var lockTimeoutFactory = new LockTimeoutConnectionFactory(db, SerialLockTimeoutMs);
        int nativeMinusOne = 0, failClosed = 0;
        using (var holder = (OdbcConnection)db.Create())
        {
            using (var hold = holder.CreateCommand())
            {
                hold.CommandTimeout = 15;
                hold.CommandText = "BEGIN TRANSACTION; UPDATE dbo.GameServerInfo SET ItemCount = ItemCount WHERE Number = 1";
                await hold.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var calls = new Task<byte[]>[SerialPressureCalls];
            for (int i = 0; i < SerialPressureCalls; i++)
            {
                int ordinal = 10 + i;
                calls[i] = Task.Run(async () =>
                {
                    using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
                    await new CItemSerialHandler(log, lockTimeoutFactory, scratchOptions, dropLimit)
                        .HandleAsync(BuildSerialRequest(ordinal), peer.Connection, ct).ConfigureAwait(false);
                    return await peer.ReadAsync(CItemSerialHandler.FrameSize, ct).ConfigureAwait(false);
                }, ct);
            }
            byte[][] blocked = await Task.WhenAll(calls).ConfigureAwait(false);
            foreach (byte[] frame in blocked)
            {
                // 锁等待超时支有两种**都合法**的形状，差别在 ODBC 驱动把服务端 1222 当不当 SQL_ERROR 上抛：
                //   legacy `{SQL Server}` 驱动：不上抛 ⇒ 原过程的 `if @@error<>0 rollback / select -1` 生效
                //     ⇒ 与原版同形的「成功帧 serial=-1、[78]=0」；
                //   `ODBC Driver 17 for SQL Server`：1222 + 「语句已终止」直接以 OdbcException 上抛
                //     ⇒ 落 CItemSerialHandler 的 catch ⇒ fail-closed 拦截帧「[78]=1、serial=0」（§四 登记的有意更严）。
                // 真缺陷只有一种：锁没放却**发了一个真号**（或计数器被推进）。
                if (frame.Length != CItemSerialHandler.FrameSize || frame[0] != 0x38 || frame[8] != 0x07 || frame[6] != 0x00)
                    throw new InvalidOperationException("0x07 压力用例（锁超时支）收到非预期帧头。");
                int timedOutSerial = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(36, 4));
                if (frame[78] == 0 && timedOutSerial == -1) nativeMinusOne++;
                else if (frame[78] == 1 && timedOutSerial == 0) failClosed++;
                else
                    throw new InvalidOperationException(
                        $"0x07 压力用例（锁超时支）在持锁未放时发了号或落了第三种形状：[78]={frame[78]} serial={timedOutSerial}");
            }
            // 持锁未放 ⇒ 计数器读数必须还是基值（READ UNCOMMITTED 免得验证连接自己被 X 锁挡住）。
            if (await ReadSerialCounterAsync(db, ct, dirty: true).ConfigureAwait(false) != SerialPressureBase)
                throw new InvalidOperationException("锁超时支消耗了 GameServerInfo.ItemCount（fail-closed 不成立）。");

            using (var rollback = holder.CreateCommand())
            {
                rollback.CommandTimeout = 15;
                rollback.CommandText = "ROLLBACK TRANSACTION";
                await rollback.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        // 支③：解除注入后链路健康 —— 同一（带 LOCK_TIMEOUT 注入的）工厂立刻连续发号。
        int next = -1;
        using (var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false))
        {
            await new CItemSerialHandler(log, lockTimeoutFactory, scratchOptions, dropLimit)
                .HandleAsync(BuildSerialRequest(20), peer.Connection, ct).ConfigureAwait(false);
            byte[] frame = await peer.ReadAsync(CItemSerialHandler.FrameSize, ct).ConfigureAwait(false);
            if (frame[78] != 0) throw new InvalidOperationException("解除锁后取号仍被拦截（链路未恢复）。");
            next = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(36, 4));
        }
        int final = await ReadSerialCounterAsync(db, ct).ConfigureAwait(false);
        if (next != SerialPressureBase + 1 || final != SerialPressureBase + 1)
            throw new InvalidOperationException($"解锁后取号不连续：serial={next} counter={final}，应为 {SerialPressureBase + 1}");

        Console.WriteLine($"SERIAL PRESSURE VERIFIED create-fail=1 lock-timeout={SerialLockTimeoutMs}ms " +
                          $"blocked={SerialPressureCalls} (原过程自吞 serial=-1: {nativeMinusOne} / fail-closed [78]=1: {failClosed}) " +
                          $"counter_unmoved={SerialPressureBase} post={final}");
    }

    // ── 0x07 单行 X 锁吞吐标定（总账 §三「故障矩阵：单行 X 锁吞吐未标定」）──
    //
    // 与 phase 7（16 并发正确性）不同：这里要的是**标定值**——固定 worker 数在固定时长内对同一行
    // GameServerInfo.ItemCount 连续取号，产出 req/s 与延迟分位数。8 worker 足以打满单行 X 锁
    // （所有取号在这一个键上串行），4/16 档如需再补。判据沿用 phase 7/8 的教训按帧形状分桶，
    // 不钉单一形状；两条不变量与 phase 7/8 同根：①计数器增量 == 成功帧数（耗号未回帧 / 回帧未耗号都算破）；
    // ②成功号不重号。failClosed/nativeMinusOne/exception 三桶**不计入**成功，若它们耗了号不变量①会当场红。
    // ★ 2026-11-01 首跑教训（测的就是台架自己）：把 10s 截止 token 直接传进 HandleAsync/ReadAsync，
    //   取消会落在原过程 UPDATE 与 SELECT 之间 ⇒ OdbcException HY008（操作已取消）被 handler catch
    //   ⇒ 回 fail-closed 帧但**号已耗**（首跑 counter_delta=31400 vs ok=31394，差 6 = 取消边界未分类帧）。
    //   该形状本身不是缺陷：DS 侧只有关停才会取消，客户端此时拿不到号与原版「socket 中途掉」同形；
    //   但它让「计数器增量 == 成功数」在取消边界不可判定 ⇒ 工作循环改为**迭代间检查截止、调用内传套件级
    //   ct（整个 suite 期间不会取消）**，在飞调用全部跑完并分类后再算不变量，测量窗口只长一次调用（≈几 ms）。
    private const int SerialThroughputBase = 700000;
    private const int SerialThroughputWorkers = 8;
    private static readonly TimeSpan SerialThroughputDuration = TimeSpan.FromSeconds(10);

    private static async Task VerifySerialThroughputAsync(ServerLog log, IDbConnectionFactory db,
        DataServerOptions scratchOptions, DataServerOptions sourceOptions, CancellationToken ct)
    {
        await CloneItemSerialProcAsync(db, sourceOptions, ct).ConfigureAwait(false);
        await SeedSerialCounterAsync(db, SerialThroughputBase, ct).ConfigureAwait(false);
        var dropLimit = ItemDropLimitTable.Load(
            Path.Combine(Path.GetTempPath(), "DataServer.LiveSqlGap26", "absent-ItemDropLimit.xml"));
        if (dropLimit.Enabled) throw new InvalidOperationException("取号吞吐用例要求掉率闸门未启用。");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(SerialThroughputDuration);
        long ok = 0, nativeMinusOne = 0, failClosed = 0, exceptions = 0;
        var latencyMs = new System.Collections.Concurrent.ConcurrentBag<double>();
        var serials = new System.Collections.Concurrent.ConcurrentBag<int>();
        var total = System.Diagnostics.Stopwatch.StartNew();
        var workers = new Task[SerialThroughputWorkers];
        for (int w = 0; w < SerialThroughputWorkers; w++)
        {
            int workerId = w;
            workers[w] = Task.Run(async () =>
            {
                using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
                var handler = new CItemSerialHandler(log, db, scratchOptions, dropLimit);
                while (!deadline.Token.IsCancellationRequested && !ct.IsCancellationRequested)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        // 调用内传套件级 ct 而非截止 token：见上方首跑教训（取消边界会让耗号不可判定）。
                        await handler.HandleAsync(BuildSerialRequest(workerId), peer.Connection, ct).ConfigureAwait(false);
                        byte[] frame = await peer.ReadAsync(CItemSerialHandler.FrameSize, ct).ConfigureAwait(false);
                        sw.Stop();
                        if (frame.Length != CItemSerialHandler.FrameSize || frame[0] != 0x38 || frame[8] != 0x07 || frame[6] != 0x00)
                            throw new InvalidOperationException("0x07 吞吐用例收到非预期帧头。");
                        int serial = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(36, 4));
                        if (frame[78] == 0 && serial == -1) Interlocked.Increment(ref nativeMinusOne);
                        else if (frame[78] == 1 && serial == 0) Interlocked.Increment(ref failClosed);
                        else { Interlocked.Increment(ref ok); serials.Add(serial); }
                        latencyMs.Add(sw.Elapsed.TotalMilliseconds);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref exceptions);
                        // 单次异常不当场失败：不变量①兜住「耗了号却没回帧」的真缺陷；
                        // 持续性故障靠 50ms 节流防日志刷屏，终态计数对不上照样红。
                        Console.WriteLine($"SERIAL THROUGHPUT worker={workerId} exception type={ex.GetType().Name}");
                        await Task.Delay(50).ConfigureAwait(false);
                    }
                }
            }, ct);
        }
        await Task.WhenAll(workers).ConfigureAwait(false);
        total.Stop();

        List<double> sorted = latencyMs.ToList();
        sorted.Sort();
        double Pick(double q) => sorted.Count == 0 ? double.NaN : sorted[Math.Min(sorted.Count - 1, (int)Math.Round(sorted.Count * q))];
        double p50 = Pick(0.50), p95 = Pick(0.95), max = sorted.Count == 0 ? double.NaN : sorted[^1];
        int finalCount = await ReadSerialCounterAsync(db, ct).ConfigureAwait(false);
        int counterDelta = finalCount - SerialThroughputBase;
        List<int> okSerials = serials.ToList();
        if (counterDelta != ok)
            throw new InvalidOperationException(
                $"0x07 吞吐用例不变量①破：计数器增量 {counterDelta} != 成功帧数 {ok}（耗号未回帧或回帧未耗号）。base={SerialThroughputBase} final={finalCount}");
        if (okSerials.Distinct().Count() != okSerials.Count || okSerials.Count != (int)ok)
            throw new InvalidOperationException($"0x07 吞吐用例不变量②破：成功号重号或对不上（serials={okSerials.Count} ok={ok}）。");
        double rps = ok / Math.Max(total.Elapsed.TotalSeconds, 0.001);
        Console.WriteLine($"SERIAL THROUGHPUT VERIFIED workers={SerialThroughputWorkers} duration={total.Elapsed.TotalSeconds:0.0}s " +
                          $"ok={ok} req/s={rps:F1} p50={p50:F2}ms p95={p95:F2}ms max={max:F2}ms " +
                          $"shapes(nativeMinusOne={nativeMinusOne} failClosed={failClosed} exceptions={exceptions}) " +
                          $"counter_delta={counterDelta} base={SerialThroughputBase}");
    }

    private static void AssertBlockedFrame(byte[] frame, string leg)
    {
        if (frame.Length != CItemSerialHandler.FrameSize || frame[0] != 0x38 || frame[8] != 0x07 || frame[6] != 0x00)
            throw new InvalidOperationException($"0x07 压力用例（{leg}）收到非预期帧头。");
        if (frame[78] != 1)
            throw new InvalidOperationException($"0x07 压力用例（{leg}）没有落到 fail-closed 拦截帧 ([78]=1)。");
    }

    /// <summary>从源库取原过程原文（拒绝自造替代品）并在隔离库重建；供并发与压力两支共用。</summary>
    private static async Task CloneItemSerialProcAsync(IDbConnectionFactory db, DataServerOptions sourceOptions, CancellationToken ct)
    {
        string body;
        using (var source = (OdbcConnection)new SqlConnectionFactory(sourceOptions with { CaptureOnly = false }).Create())
        using (var cmd = source.CreateCommand())
        {
            cmd.CommandTimeout = 15;
            cmd.CommandText = "SELECT OBJECT_DEFINITION(OBJECT_ID('dbo.WZ_GetItemSerial'))";
            body = Convert.ToString(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))
                ?? throw new InvalidOperationException("源库取不到 WZ_GetItemSerial 定义；拒绝用自造过程代替原版取号语义。");
        }
        if (!body.Contains("WZ_GetItemSerial", StringComparison.OrdinalIgnoreCase)
            || !body.Replace("\r", string.Empty).Replace("\n", string.Empty).Replace(" ", string.Empty)
                    .Contains("ItemCount=ItemCount+1", StringComparison.Ordinal))
            throw new InvalidOperationException("源库的 WZ_GetItemSerial 不是预期的自增过程，用例拒绝继续。");

        using (var scratch = (OdbcConnection)db.Create())
        {
            using (var drop = scratch.CreateCommand())
            {
                drop.CommandTimeout = 15;
                drop.CommandText = "IF OBJECT_ID('dbo.WZ_GetItemSerial','P') IS NOT NULL DROP PROCEDURE dbo.WZ_GetItemSerial";
                await drop.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using (var create = scratch.CreateCommand())
            {
                create.CommandTimeout = 15;
                create.CommandText = body;
                await create.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task SeedSerialCounterAsync(IDbConnectionFactory db, int baseValue, CancellationToken ct)
    {
        using (var scratch = (OdbcConnection)db.Create())
        using (var seed = scratch.CreateCommand())
        {
            seed.CommandTimeout = 15;
            seed.CommandText = "DELETE FROM dbo.GameServerInfo; INSERT INTO dbo.GameServerInfo(Number,ItemCount,ZenCount,AceItemCount) VALUES(1,?,0,0)";
            seed.Parameters.Add("@i", OdbcType.Int).Value = baseValue;
            await seed.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<int> ReadSerialCounterAsync(IDbConnectionFactory db, CancellationToken ct, bool dirty = false)
    {
        using var verify = (OdbcConnection)db.Create();
        using var cmd = verify.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = dirty
            ? "SELECT ItemCount FROM dbo.GameServerInfo WITH (NOLOCK)"
            : "SELECT ItemCount FROM dbo.GameServerInfo";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    /// <summary>前 <paramref name="failuresLeft"/> 次 Create() 抛真 OdbcException，之后透传（支①注入器）。</summary>
    private sealed class CreateFailConnectionFactory(IDbConnectionFactory inner, int failuresLeft) : IDbConnectionFactory
    {
        private int _left = failuresLeft;
        public string ConnectionString => inner.ConnectionString;
        public bool IsAvailable => inner.IsAvailable;
        public IDbConnection Create()
        {
            if (Interlocked.Decrement(ref _left) >= 0)
                throw CreateRealOdbcFailure();
            return inner.Create();
        }
    }

    /// <summary>造一个**真** OdbcException（OdbcException 没有公开 message 构造器）：连一个必然拒连的
    /// 环回端口取原生异常（08S01 形状）；万一端口真有人听，Open 的任何失败仍是 OdbcException。</summary>
    private static OdbcException CreateRealOdbcFailure()
    {
        try
        {
            using var bad = new OdbcConnection("Driver={SQL Server};Server=127.0.0.1,1;Database=master;UID=x;PWD=x;")
            { ConnectionTimeout = 3 };
            bad.Open();
        }
        catch (OdbcException captured)
        {
            return captured;
        }
        throw new InvalidOperationException("连接失败注入器未能产生真 OdbcException（127.0.0.1:1 应拒绝连接）。");
    }

    /// <summary>每条交出去的连接先 SET LOCK_TIMEOUT（支②注入器）；handler 代码零改动。</summary>
    private sealed class LockTimeoutConnectionFactory(IDbConnectionFactory inner, int lockTimeoutMs) : IDbConnectionFactory
    {
        public string ConnectionString => inner.ConnectionString;
        public bool IsAvailable => inner.IsAvailable;
        public IDbConnection Create()
        {
            var connection = (OdbcConnection)inner.Create();
            try
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandTimeout = 15;
                cmd.CommandText = $"SET LOCK_TIMEOUT {lockTimeoutMs}";
                cmd.ExecuteNonQuery();
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }

    /// <summary>非宠物类 Index（避开 6660/6661/10487..10490/10496），使本用例不牵进 T_PetItem_Info 支。</summary>
    private static byte[] BuildSerialRequest(int ordinal)
    {
        byte[] req = new byte[CItemSerialHandler.FrameSize];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x00;
        req[8] = 0x07;
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(36, 2), (ushort)(100 + ordinal));   // Index = u16@36
        req[38] = 1;                                                                            // Level
        req[74] = 0;                                                                            // DropType
        return req;
    }

    private static void EnsureCurrentDatabase(OdbcConnection connection, string expected)
    {
        using var command = connection.CreateCommand();
        command.CommandTimeout = 15;
        command.CommandText = "SELECT DB_NAME()";
        string? actual = Convert.ToString(command.ExecuteScalar());
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Database identity guard failed (expected={expected}, actual={actual ?? "<null>"}); refusing SQL fixture operation.");
    }

    // ── 真库绑定型：SqlTemplateHandler 的 PType.Blob 三条活支 ────────────────
    // D-5 的根因是 OdbcType.VarChar + byte[] 在真库上整条腿静默不执行；X36 只钉绑定型，
    // 这里用克隆自源库的真实列型（SNSData.Data binary(256) / HelperData.Data binary(512) /
    // ArtifactSystem.ItemInfo varbinary(25)）跑 INSERT+UPDATE 并逐字节读回（含 0x00/0x80/0xFF）。
    private static async Task VerifySqlTemplateBlobBranchesAsync(
        ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        using CrossServerTestPeer peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
        var sns = new SqlTemplateHandler(0x4E, null, "LiveSql(0x4E/SNSData)", null, null,
            SqlTemplateRegistry.SNSDataProbe, SqlTemplateRegistry.SNSDataNoRow, SqlTemplateRegistry.SNSDataRow,
            log, db, options);
        var helper = new SqlSubTemplateHandler(0x17, 0x30, "LiveSql(0x17/30 HelperData)",
            SqlTemplateRegistry.HelperDataProbe, SqlTemplateRegistry.HelperDataNoRow, SqlTemplateRegistry.HelperDataRow,
            log, db, options);
        var artifact = new SqlSubTemplateHandler(0x75, 0x03, "LiveSql(0x75/03 ArtifactInsert)",
            SqlTemplateRegistry.ArtifactInsert, log, db, options);

        byte[] p1 = Pattern(256, 0x11), p2 = Pattern(256, 0x22);
        byte[] h1 = Pattern(512, 0x33), h2 = Pattern(512, 0x44);
        byte[] a1 = Pattern(25, 0x55);

        await sns.HandleAsync(SnsFrame(p1), peer.Connection, ct).ConfigureAwait(false);
        CheckBytes(await ReadBlobAsync(db, "SELECT Data FROM SNSData WHERE Name=?", cmd =>
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = "BlobSNS" }), ct),
            p1, "0x4E SNSData INSERT");
        await sns.HandleAsync(SnsFrame(p2), peer.Connection, ct).ConfigureAwait(false);
        CheckBytes(await ReadBlobAsync(db, "SELECT Data FROM SNSData WHERE Name=?", cmd =>
            cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = "BlobSNS" }), ct),
            p2, "0x4E SNSData UPDATE");

        await helper.HandleAsync(HelperFrame(h1), peer.Connection, ct).ConfigureAwait(false);
        CheckBytes(await ReadBlobAsync(db, "SELECT Data FROM HelperData WHERE CharacterIndex=?", cmd =>
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = 77001L }), ct),
            h1, "0x17/30 HelperData INSERT");
        await helper.HandleAsync(HelperFrame(h2), peer.Connection, ct).ConfigureAwait(false);
        CheckBytes(await ReadBlobAsync(db, "SELECT Data FROM HelperData WHERE CharacterIndex=?", cmd =>
            cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = 77001L }), ct),
            h2, "0x17/30 HelperData UPDATE");

        await artifact.HandleAsync(ArtifactFrame(a1), peer.Connection, ct).ConfigureAwait(false);
        CheckBytes(await ReadBlobAsync(db,
            "SELECT ItemInfo FROM ArtifactSystem WHERE CharacterIndex=? AND Slot=? AND GroupIndex=?", cmd =>
            {
                cmd.Parameters.Add(new OdbcParameter("@ci", OdbcType.BigInt) { Value = 88001L });
                cmd.Parameters.Add(new OdbcParameter("@slot", OdbcType.Int) { Value = 2 });
                cmd.Parameters.Add(new OdbcParameter("@group", OdbcType.Int) { Value = 1 });
            }, ct),
            a1, "0x75/03 Artifact ItemInfo");

        Console.WriteLine("LIVE SQL BLOB VERIFIED: 0x4E INSERT/UPDATE, 0x17/30 INSERT/UPDATE, 0x75/03 INSERT (byte-exact incl. 0x00/0x80/0xFF)");
    }

    private static byte[] Pattern(int len, int seed)
    {
        var b = new byte[len];
        for (int i = 0; i < len; i++) b[i] = (byte)(seed + i * 7);
        if (len >= 3) { b[0] = 0x00; b[1] = 0x80; b[2] = 0xFF; }
        return b;
    }

    private static byte[] Frame(byte head, byte sub, int len)
    {
        var f = new byte[len];
        f[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1, 4), len);
        f[5] = 0xF9; f[6] = sub; f[8] = head;
        return f;
    }

    private static byte[] SnsFrame(byte[] data)
    {
        byte[] f = Frame(0x4E, 0, 34 + 256);
        Encoding.ASCII.GetBytes("BlobSNS").CopyTo(f, 23);
        data.CopyTo(f, 34);
        return f;
    }

    private static byte[] HelperFrame(byte[] data)
    {
        byte[] f = Frame(0x17, 0x30, 560);
        Encoding.ASCII.GetBytes("BlobHelper").CopyTo(f, 23);
        data.CopyTo(f, 34);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(552, 8), 77001);
        return f;
    }

    private static byte[] ArtifactFrame(byte[] itemInfo)
    {
        byte[] f = Frame(0x75, 0x03, 96);
        Encoding.ASCII.GetBytes("acct").CopyTo(f, 12);
        Encoding.ASCII.GetBytes("BlobArt").CopyTo(f, 23);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(40, 8), 88001);
        f[48] = 1; f[49] = 2; f[50] = 3; f[51] = 4;
        itemInfo.CopyTo(f, 52);
        return f;
    }

    private static async Task<byte[]> ReadBlobAsync(
        IDbConnectionFactory db, string sql, Action<OdbcCommand> bind, CancellationToken ct)
    {
        using IDbConnection conn = db.Create();
        using var cmd = (OdbcCommand)conn.CreateCommand();
        cmd.CommandText = sql;
        bind(cmd);
        using var reader = (OdbcDataReader)await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false) || reader.IsDBNull(0))
            throw new InvalidOperationException($"blob row missing: {sql}");
        return (byte[])reader.GetValue(0);
    }

    /// <summary>
    /// 公会内存表的**等级投影腿**在真 SQL 上端到端跑一遍，并接到生产帧构造（2026-10-31 D3 收口）。
    ///
    /// <para>判据 = 一手伪码 <c>FUN_14004A0D0</c>（公会记录 <c>+0x84</c> 的唯一写点）：
    /// <c>+0x84 = 前 80 名成员 (cLevel + MasterLevel) 之和 ÷ 成员数</c>，向零截断；
    /// <c>FUN_140049F00</c> 取不到行时<b>不累加</b> ⇒ 该成员记 0；0 名成员 ⇒ 0。</para>
    ///
    /// <para>★ 取值必须走 <c>Character.cLevel</c>（int）而不是 <c>GuildMember.G_Level</c>（tinyint）：
    /// 夹具把三名成员的 <c>G_Level</c> 全写成 <b>99</b> ⇒ 若实现误读 <c>G_Level</c>，均值会是 99
    /// 而不是本例的 <b>101</b>，当场红。（真库里 <c>cLevel</c> 最高 500，<c>byte</c> 存不下。）</para>
    ///
    /// <para>夹具三名成员：M1 <c>cLevel=100</c> + <c>MasterLevel=5</c> ⇒ 105；M2 <c>cLevel=200</c> 无大师行 ⇒ 200；
    /// M3 <b>无 Character 行</b> ⇒ 0。合计 305 ÷ 3 = 101（305/3=101.67 截断）。另建一个零成员公会 ⇒ 0。</para>
    /// </summary>
    private static async Task VerifyGuildTailDwordAsync(ServerLog log, IDbConnectionFactory db, CancellationToken ct)
    {
        const string guild = "DS27GUIL";      // Guild.G_Name = varchar(8)
        const string empty = "DS27EMP";
        string[] members = ["DS27M1", "DS27M2", "DS27M3"];

        using (var conn = (OdbcConnection)db.Create())
        {
            async Task Exec(string sql, params object?[] args)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandTimeout = 15;
                cmd.CommandText = sql;
                foreach (object? value in args) cmd.Parameters.Add(new OdbcParameter { Value = value ?? DBNull.Value });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await Exec("DELETE FROM dbo.GuildMember WHERE G_Name IN (?,?)", guild, empty).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.Guild WHERE G_Name IN (?,?)", guild, empty).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.MasterSkillTree WHERE Name=?", members[0]).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.Character WHERE Name IN (?,?,?)", members).ConfigureAwait(false);

            await Exec("INSERT INTO dbo.Character (AccountID,Name,cLevel) VALUES (?,?,?)", "DS27ACC", members[0], 100).ConfigureAwait(false);
            await Exec("INSERT INTO dbo.Character (AccountID,Name,cLevel) VALUES (?,?,?)", "DS27ACC", members[1], 200).ConfigureAwait(false);
            await Exec("INSERT INTO dbo.MasterSkillTree (Name,MasterLevel) VALUES (?,?)", members[0], 5).ConfigureAwait(false);
            // Guild.Number 是 IDENTITY（本轮实测）⇒ 不写显式值，由自增赋号；投影取值不依赖它。
            // G_Notice 可空 ⇒ 故意不写，顺带覆盖装载腿的 NULL 读路径（Str() → 空串）。
            await Exec("INSERT INTO dbo.Guild (G_Name,G_Mark,G_Score,G_Master,G_Type,G_Rival,G_Union,MemberCount) " +
                       "VALUES (?,?,?,?,?,?,?,?)", guild, new byte[32], 10, members[0], 0, 0, 0, members.Length).ConfigureAwait(false);
            await Exec("INSERT INTO dbo.Guild (G_Name,G_Mark,G_Score,G_Master,G_Type,G_Rival,G_Union,MemberCount) " +
                       "VALUES (?,?,?,?,?,?,?,?)", empty, new byte[32], 10, members[0], 0, 0, 0, 0).ConfigureAwait(false);
            foreach (string member in members)
                await Exec("INSERT INTO dbo.GuildMember (Name,G_Name,G_Level,G_Status) VALUES (?,?,?,?)", member, guild, 99, 0).ConfigureAwait(false);
        }

        var registry = new GuildRegistry();
        await registry.EnsureLoadedAsync(db, log, ct).ConfigureAwait(false);
        if (!registry.Loaded)
            throw new InvalidOperationException($"guild tail-dword: 真库装载未成功（LastError={registry.LastError}）");

        const uint expected = 101u;   // (100+5 + 200 + 0) / 3 = 305/3 → 向零截断 101
        if (!CQueryManagerHandler.GuildExtraDword.TryGetValue(guild, out uint tail) || tail != expected)
            throw new InvalidOperationException($"guild tail-dword: {guild} 期望 +0x84={expected}（cLevel 路径），实得 {tail}；"
                                              + "读到 99 ⇒ 说明错用了 GuildMember.G_Level（tinyint）");
        if (!CQueryManagerHandler.GuildExtraDword.TryGetValue(empty, out uint zero) || zero != 0u)
            throw new InvalidOperationException($"guild tail-dword: 零成员公会 {empty} 期望 0，实得 {zero}");

        byte[] recA = new byte[CQueryManagerHandler.RecASize];
        Encoding.GetEncoding("GBK").GetBytes(guild).CopyTo(recA, CQueryManagerHandler.RA_Name3);
        byte[] row = CQueryManagerHandler.BuildBrowseRow(recA);
        uint inFrame = BinaryPrimitives.ReadUInt32LittleEndian(row.AsSpan(224));
        if (inFrame != expected)
            throw new InvalidOperationException($"guild tail-dword: 生产 0xE4 行 [224..227] 期望 {expected}，实得 {inFrame}");

        Console.WriteLine($"GUILD TAIL-DWORD VERIFIED guild={guild} tail={tail}（(105+200+0)/3 截断；G_Level=99 夹具若误用得 99）" +
                          $" empty={zero} frame[224..227]={inFrame}");

        CQueryManagerHandler.GuildExtraDword.TryRemove(guild, out _);
        CQueryManagerHandler.GuildExtraDword.TryRemove(empty, out _);
    }

    /// <summary>
    /// ★ 2026-11-02 新增：把 P1「公会等级缓存时效」缺陷钉成真库回归例。
    ///
    /// <para><b>被钉的原版语义</b>：<c>FUN_140049F00</c>（S20 <c>sub_140049340</c>）在**每次加入成员**时
    /// 当场 <c>SELECT cLevel FROM Character</c> + <c>SELECT MasterLevel FROM MasterSkillTree</c>，
    /// 不是用启动期的快照。旧实现把装载期读到的两张表当缓存、命中即返回 ⇒
    /// 「DS 启动（100 级）→ 角色升到 200 → 首次入会」算出来的均值仍是 100，
    /// 误差经 <c>0x28</c> 浏览行 `[224..227]` 发给 GS。</para>
    ///
    /// <para><b>三步判据</b>：① 装载后把库里 <c>cLevel</c> 100→200，再入会 ⇒ 成员槽 <c>LevelSum</c> 必须是 200
    /// （拿到 100 就是缓存未失效，当场红）；② 该值经生产帧构造 `<see cref="CQueryManagerHandler.BuildBrowseRow"/>`
    /// 落到行 `[224..227]`；③ 退会 → 库里再改 300 → 重新入会 ⇒ 必须是 300（覆盖「退会重入」这一支）。
    /// 另加一条**不动**的反证：既无 <c>Character</c> 行也无 <c>MasterSkillTree</c> 行的成员 ⇒ 0
    /// （原版「取不到行不累加」），防止有人把「无条件重查」写成「查不到就抛」。</para>
    /// </summary>
    private static async Task VerifyGuildMemberLevelFreshnessAsync(
        ServerLog log, IDbConnectionFactory db, CancellationToken ct)
    {
        const string guild = "DS27FRG";       // Guild.G_Name = varchar(8)
        const string member = "DS27F1";
        const string ghost = "DS27F2";        // 无 Character / MasterSkillTree 行

        using (var conn = (OdbcConnection)db.Create())
        {
            async Task Exec(string sql, params object?[] args)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandTimeout = 15;
                cmd.CommandText = sql;
                foreach (object? value in args) cmd.Parameters.Add(new OdbcParameter { Value = value ?? DBNull.Value });
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await Exec("DELETE FROM dbo.GuildMember WHERE G_Name=?", guild).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.Guild WHERE G_Name=?", guild).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.MasterSkillTree WHERE Name=?", member).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.Character WHERE Name IN (?,?)", member, ghost).ConfigureAwait(false);
            // 启动期库态：成员 100 级、无大师行 ⇒ 装载期投影 100。
            await Exec("INSERT INTO dbo.Character (AccountID,Name,cLevel) VALUES (?,?,?)", "DS27ACC", member, 100)
                .ConfigureAwait(false);
            await Exec("INSERT INTO dbo.Guild (G_Name,G_Mark,G_Score,G_Master,G_Type,G_Rival,G_Union,MemberCount) " +
                       "VALUES (?,?,?,?,?,?,?,?)", guild, new byte[32], 10, member, 0, 0, 0, 0).ConfigureAwait(false);
        }

        var registry = new GuildRegistry();
        await registry.EnsureLoadedAsync(db, log, ct).ConfigureAwait(false);
        if (!registry.Loaded)
            throw new InvalidOperationException($"guild freshness: 真库装载未成功（LastError={registry.LastError}）");

        async Task SetLevelAsync(string name, int level)
        {
            using var conn = (OdbcConnection)db.Create();
            using var cmd = conn.CreateCommand();
            cmd.CommandTimeout = 15;
            cmd.CommandText = "UPDATE dbo.Character SET cLevel=? WHERE Name=?";
            cmd.Parameters.Add(new OdbcParameter { Value = level });
            cmd.Parameters.Add(new OdbcParameter { Value = name });
            if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                throw new InvalidOperationException($"guild freshness: 升级夹具没命中行（{name}={level}）");
        }

        byte[] recA = new byte[CQueryManagerHandler.RecASize];
        Encoding.GetEncoding("GBK").GetBytes(guild).CopyTo(recA, CQueryManagerHandler.RA_Name3);

        async Task<uint> JoinAndReadTailAsync(int expected, string phase)
        {
            var record = new GuildMemberRecord { Name = member, GuildName = guild, Level = 99, Status = 0 };
            await registry.LoadMemberLevelAsync(db, record, ct).ConfigureAwait(false);
            if (record.LevelSum != expected)
                throw new InvalidOperationException($"guild freshness[{phase}]: 成员槽 LevelSum 期望 {expected}，实得 {record.LevelSum}；"
                                                   + "实得装载期快照 ⇒ 缓存又参与了入会取值（P1 时效缺陷回归）");
            if (!registry.AddMember(guild, record))
                throw new InvalidOperationException($"guild freshness[{phase}]: AddMember 被容量门拒绝");
            uint inFrame = BinaryPrimitives.ReadUInt32LittleEndian(
                CQueryManagerHandler.BuildBrowseRow(recA).AsSpan(224));
            if (inFrame != (uint)expected)
                throw new InvalidOperationException($"guild freshness[{phase}]: 0xE4 行 [224..227] 期望 {expected}，实得 {inFrame}");
            return inFrame;
        }

        // ① 启动后升级（100→200）再入会 ⇒ 必须拿 200。
        await SetLevelAsync(member, 200).ConfigureAwait(false);
        uint first = await JoinAndReadTailAsync(200, "启动后升级再入会").ConfigureAwait(false);

        // ② 退会 → 再升到 300 → 重新入会 ⇒ 必须拿 300（覆盖「退会重入」）。
        registry.RemoveMember(member);
        await SetLevelAsync(member, 300).ConfigureAwait(false);
        uint second = await JoinAndReadTailAsync(300, "退会重入").ConfigureAwait(false);

        // ③ 反证：两表都无行的成员 ⇒ 0，且不得抛。
        var missing = new GuildMemberRecord { Name = ghost, GuildName = guild, Level = 99, Status = 0 };
        await registry.LoadMemberLevelAsync(db, missing, ct).ConfigureAwait(false);
        if (missing.LevelSum != 0)
            throw new InvalidOperationException($"guild freshness[缺行]: 两表无行应记 0，实得 {missing.LevelSum}");

        Console.WriteLine($"GUILD MEMBER LEVEL FRESHNESS VERIFIED guild={guild} 100→200 入会={first} 退会重入(300)={second} 缺行=0"
                          + "（旧实现会停在装载期快照 100/100）");

        CQueryManagerHandler.GuildExtraDword.TryRemove(guild, out _);
    }

    private static void CheckBytes(byte[] actual, byte[] expected, string label)
    {
        if (!actual.AsSpan().SequenceEqual(expected))
            throw new InvalidOperationException($"{label}: blob bytes differ (len {actual.Length} vs {expected.Length})");
    }

    private static async Task VerifyPBlobHandlersAsync(
        ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        using CrossServerTestPeer peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
        var enhanceWrite = new CEnhanceSkillTreeHandler(0x60, log, db, options);
        var enhanceRead = new CEnhanceSkillTreeHandler(0x31, log, db, options);
        var masterWrite = new CMasterSkillTreeD0Handler(0x30, log, db, options);
        var masterRead = new CMasterSkillTreeD0Handler(0x00, log, db, options);

        byte[] e1 = Pattern(480, 0x61), ep1 = Pattern(160, 0x71);
        byte[] e2 = Pattern(480, 0x62), ep2 = Pattern(160, 0x72);
        await enhanceWrite.HandleAsync(EnhanceWriteFrame(e1, ep1), peer.Connection, ct).ConfigureAwait(false);
        await enhanceRead.HandleAsync(EnhanceReadFrame(), peer.Connection, ct).ConfigureAwait(false);
        byte[] er = await peer.ReadAsync(688, ct).ConfigureAwait(false);
        CheckBytes(er.AsSpan(48, 480).ToArray(), e1, "0x0D/0x31 EnhanceSkill INSERT");
        CheckBytes(er.AsSpan(528, 160).ToArray(), ep1, "0x0D/0x31 EnhanceSkillPassive INSERT");
        await enhanceWrite.HandleAsync(EnhanceWriteFrame(e2, ep2), peer.Connection, ct).ConfigureAwait(false);
        await enhanceRead.HandleAsync(EnhanceReadFrame(), peer.Connection, ct).ConfigureAwait(false);
        er = await peer.ReadAsync(688, ct).ConfigureAwait(false);
        CheckBytes(er.AsSpan(48, 480).ToArray(), e2, "0x0D/0x31 EnhanceSkill UPDATE");
        CheckBytes(er.AsSpan(528, 160).ToArray(), ep2, "0x0D/0x31 EnhanceSkillPassive UPDATE");

        byte[] m1 = Pattern(360, 0x81), m2 = Pattern(360, 0x82);
        await masterWrite.HandleAsync(MasterWriteFrame(m1), peer.Connection, ct).ConfigureAwait(false);
        await masterRead.HandleAsync(MasterReadFrame(), peer.Connection, ct).ConfigureAwait(false);
        byte[] mr = await peer.ReadAsync(424, ct).ConfigureAwait(false);
        CheckBytes(mr.AsSpan(64, 360).ToArray(), m1, "0x0D/0x00 MasterSkill INSERT");
        await masterWrite.HandleAsync(MasterWriteFrame(m2), peer.Connection, ct).ConfigureAwait(false);
        await masterRead.HandleAsync(MasterReadFrame(), peer.Connection, ct).ConfigureAwait(false);
        mr = await peer.ReadAsync(424, ct).ConfigureAwait(false);
        CheckBytes(mr.AsSpan(64, 360).ToArray(), m2, "0x0D/0x00 MasterSkill UPDATE");

        Console.WriteLine("LIVE SQL PBLOB VERIFIED: 0x0D/0x60→0x31 (480+160) and 0x0D/0x30→0x00 (360) INSERT/UPDATE byte-exact");
    }

    private static byte[] EnhanceWriteFrame(byte[] skill, byte[] passive)
    {
        byte[] f = Frame(0x0D, 0x60, 688);
        Encoding.ASCII.GetBytes("EnhTest").CopyTo(f, 23);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(36, 4), 1234);
        skill.CopyTo(f, 40);
        passive.CopyTo(f, 520);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(680, 8), 66001);
        return f;
    }

    private static byte[] EnhanceReadFrame()
    {
        byte[] f = Frame(0x0D, 0x31, 688);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48, 8), 66001);
        return f;
    }

    private static byte[] MasterWriteFrame(byte[] skill)
    {
        byte[] f = Frame(0x0D, 0x30, 424);
        Encoding.ASCII.GetBytes("MstTest").CopyTo(f, 23);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(36, 4), 10);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(40, 4), 20);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48, 8), 300);
        skill.CopyTo(f, 56);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(416, 8), 66002);
        return f;
    }

    private static byte[] MasterReadFrame()
    {
        byte[] f = Frame(0x0D, 0x00, 424);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(48, 8), 66002);
        return f;
    }

    private static async Task VerifyRollbackInjectionAsync(
        ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        using CrossServerTestPeer peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
        using (OdbcConnection conn = (OdbcConnection)db.Create())
        {
            Exec(conn, "INSERT INTO FavoriteWarpList (Name,WarpSlot,WarpIndex,CharacterIndex) VALUES ('OldWarp1',10,1,55001),('OldWarp2',11,2,55001)");
            Exec(conn, "ALTER TABLE FavoriteWarpList ADD CONSTRAINT CK_Live_WarpSlot CHECK (WarpSlot < 1000)");
            Exec(conn, "INSERT INTO MonsterSoulConverterWeeklyPurchases (Account,Name,CurrentlyPurchases,CharacterIndex) VALUES ('acct','OldSoul',99,55002)");
            Exec(conn, "INSERT INTO MonsterSoulConverterItem (Account,Name,MonsterSoulLevel,MonsterSoulItemIndex,MonsterSoulSlot,MonsterSoulSerial,MonsterSoulMissionInfo,MonsterMissionState,ExpireTime,CharacterIndex) VALUES ('acct','OldSoul',1,1,5,1,0x00,1,0,55002),('acct','OldSoul',2,2,6,2,0x80,2,0,55002)");
            Exec(conn, "ALTER TABLE MonsterSoulConverterItem ADD CONSTRAINT CK_Live_MonsterSoulLevel CHECK (MonsterSoulLevel < 1000)");
        }

        var warp = new CFavoriteWarpSaveHandler(log, db, options);
        await warp.HandleAsync(WarpRollbackFrame(), peer.Connection, ct).ConfigureAwait(false);
        using (OdbcConnection conn = (OdbcConnection)db.Create())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*),MIN(WarpSlot),MAX(WarpSlot) FROM FavoriteWarpList WHERE CharacterIndex=55001";
            using var r = cmd.ExecuteReader();
            r.Read();
            long n = Convert.ToInt64(r.GetValue(0));
            int min = Convert.ToInt32(r.GetValue(1)), max = Convert.ToInt32(r.GetValue(2));
            if (n != 2 || min != 10 || max != 11)
                throw new InvalidOperationException($"0xF0/01 rollback failed: count={n} slots={min}..{max}");
        }

        var soul = new CMonsterSoulConverterHandler(log, db, options);
        await soul.HandleAsync(SoulRollbackFrame(), peer.Connection, ct).ConfigureAwait(false);
        using (OdbcConnection conn = (OdbcConnection)db.Create())
        {
            using var items = conn.CreateCommand();
            items.CommandText = "SELECT COUNT(*) FROM MonsterSoulConverterItem WHERE CharacterIndex=55002";
            long n = Convert.ToInt64(items.ExecuteScalar());
            using var purchases = conn.CreateCommand();
            purchases.CommandText = "SELECT CurrentlyPurchases FROM MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex=55002";
            object? p = purchases.ExecuteScalar();
            int cur = p is null or DBNull ? int.MinValue : Convert.ToInt32(p);
            if (n != 2 || cur != 99)
                throw new InvalidOperationException($"0xF2/02 rollback failed: items={n} purchases={cur}");
        }

        Console.WriteLine("LIVE SQL ROLLBACK VERIFIED: 0xF0/01 DELETE+INSERT and 0xF2/02 UPDATE+DELETE+INSERT all-or-nothing under injected CHECK failure");
    }

    private static void Exec(OdbcConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 30;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static byte[] WarpRollbackFrame()
    {
        byte[] f = Frame(0xF0, 0x01, 48);
        Encoding.ASCII.GetBytes("WarpTest").CopyTo(f, 10);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(24, 4), 2);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(32, 8), 55001);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(40, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(42, 2), 100);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(44, 2), 9999);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(46, 2), 200);
        return f;
    }

    private static byte[] SoulRollbackFrame()
    {
        byte[] f = Frame(0xF2, 0x02, 176);
        Encoding.ASCII.GetBytes("acct").CopyTo(f, 10);
        Encoding.ASCII.GetBytes("SoulTest").CopyTo(f, 21);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(32, 4), 7);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(36, 2), 2);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(40, 8), 55002);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(48, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(52, 4), 10);
        f[56] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(60, 4), 100);
        for (int i = 0; i < 32; i++) f[64 + i] = (byte)(i == 0 ? 0x00 : i == 1 ? 0x80 : i == 2 ? 0xFF : 0x41);
        f[96] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(104, 8), 0);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(112, 4), 9999);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(116, 4), 11);
        f[120] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(124, 4), 101);
        for (int i = 0; i < 32; i++) f[128 + i] = (byte)(0x50 + i);
        f[160] = 2;
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(168, 8), 0);
        return f;
    }

    // D-1 的真库腿：源库没有 BanChatInfo/BanPostInfo，发行包 SQL 脚本也没有这两张表的 DDL。
    // 脱壳件内嵌 SQL 能确定「表名 + 三列 + 类型」：
    //   SELECT/INSERT/UPDATE 只引用 Account / Name / BanTime；Account/Name 走 '%s'，
    //   BanTime 走 %d（DataServer_named.c:23665-23763）；帧偏移 [10]/[21]/[36] 同为 C 串/i32。
    // 下面这个 schema **只是测试夹具**：三列类型按上述证据取 varchar(10)/varchar(10)/int，
    // 不声称是原版 DDL（长度/可空/索引/约束无法从二进制恢复），也不进入任何部署脚本。
    private static async Task VerifyBanTablesOnReconstructedSchemaAsync(
        ServerLog log, IDbConnectionFactory db, DataServerOptions options, CancellationToken ct)
    {
        using CrossServerTestPeer peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
        using (OdbcConnection conn = (OdbcConnection)db.Create())
        {
            Exec(conn, "CREATE TABLE BanChatInfo (Account varchar(10) NOT NULL, Name varchar(10) NOT NULL, BanTime int NOT NULL)");
            Exec(conn, "CREATE TABLE BanPostInfo (Account varchar(10) NOT NULL, Name varchar(10) NOT NULL, BanTime int NOT NULL)");
        }

        var chat = new CBanChatPostHandler(0x08, log, db, options);
        var post = new CBanChatPostHandler(0x09, log, db, options);
        await VerifyBanTableAsync(chat, 0x08, "BanChatInfo", peer.Connection, db, ct).ConfigureAwait(false);
        await VerifyBanTableAsync(post, 0x09, "BanPostInfo", peer.Connection, db, ct).ConfigureAwait(false);
        Console.WriteLine("LIVE SQL BAN VERIFIED: 0xFD/08·09 INSERT/UPDATE/DELETE-zero/DELETE-type1 on reconstructed minimal schema Account/Name/BanTime (not original DDL)");
    }

    private static async Task VerifyBanTableAsync(
        CBanChatPostHandler handler, byte sub, string table, ServerConnection connection,
        IDbConnectionFactory db, CancellationToken ct)
    {
        await handler.HandleAsync(BanFrame(sub, 0, 1234), connection, ct).ConfigureAwait(false);
        CheckBanRow(db, table, 1234);
        await handler.HandleAsync(BanFrame(sub, 0, 5678), connection, ct).ConfigureAwait(false);
        CheckBanRow(db, table, 5678);
        await handler.HandleAsync(BanFrame(sub, 0, 0), connection, ct).ConfigureAwait(false);
        CheckBanRow(db, table, null);
        await handler.HandleAsync(BanFrame(sub, 0, 1), connection, ct).ConfigureAwait(false);
        await handler.HandleAsync(BanFrame(sub, 1, 0), connection, ct).ConfigureAwait(false);
        CheckBanRow(db, table, null);
    }

    private static byte[] BanFrame(byte sub, byte type, int banTime)
    {
        byte[] f = Frame(0xFD, sub, 48);
        Encoding.ASCII.GetBytes("acct").CopyTo(f, 10);
        Encoding.ASCII.GetBytes("BanTest").CopyTo(f, 21);
        f[32] = type;
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(36, 4), banTime);
        return f;
    }

    private static void CheckBanRow(IDbConnectionFactory db, string table, int? expected)
    {
        using OdbcConnection conn = (OdbcConnection)db.Create();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT Account,Name,BanTime FROM {table} WHERE Name=?";
        cmd.Parameters.Add(new OdbcParameter("@n", OdbcType.VarChar) { Value = "BanTest" });
        using var r = cmd.ExecuteReader();
        bool has = r.Read();
        if (expected is null)
        {
            if (has) throw new InvalidOperationException($"{table}: expected no row after DELETE");
            return;
        }
        if (!has) throw new InvalidOperationException($"{table}: row missing after INSERT/UPDATE");
        string acct = Convert.ToString(r.GetValue(0)) ?? "";
        int actual = Convert.ToInt32(r.GetValue(2));
        if (actual != expected.Value || acct != "acct")
            throw new InvalidOperationException($"{table}: expected BanTime={expected.Value} Account=acct, got {actual}/{acct}");
    }

    /// <summary>
    /// 选角与 PlayTime 的真库腿验收（2026-11-04 修复轮的§3.1 残余，全部走真 ODBC）：
    /// <list type="number">
    ///   <item><b>D-01</b>：给 <c>Character.InventoryCoint</c> 建列并填 1673×<c>0x11</c> ⇒
    ///     （图案含 <c>0x00</c>/<c>0x80</c>/<c>0xFF</c> 三种边界值，不只有纯 <c>0x11</c>）⇒
    ///     9152B 回帧的 <c>[7456..9129)</c> 必须<b>逐字节等于列内容</b>；随后<b>删列</b>再打一次 ⇒
    ///     该窗口保持全 0（门关档）。这两支合起来才叫"读写一致的门控"，缺任一都不算闭。</item>
    ///   <item><b>D-02</b>：把 <c>MasterSkillTree</c> 整表改名 ⇒ 主行仍 <c>found=1</c>、
    ///     <c>[48..49]</c> 留 0，而<b>尾腿 <c>GameIDC</c> 仍被写</b>（旧实现这里整条辅助链被外层 catch 吃掉）。</item>
    ///   <item><b>D-08</b>：把 <c>PlayTimeEvent</c> 整表改名 ⇒ <c>0x10/52</c> 仍回 56B 且 <c>[36]=1</c>、
    ///     <c>0x10/54</c> 仍回 40B 且 <c>[36]=1</c>（旧实现异常腿一帧不发，GS 一直等）。</item>
    /// </list>
    /// 未在此闭的：GS→DS 的「选角→保存→重启」三段回环需要真 GS，仍挂 V-05。
    /// </summary>
    private static async Task VerifySelectAndPlayTimeLegsAsync(ServerLog log, IDbConnectionFactory db,
        DataServerOptions options, CancellationToken ct)
    {
        const string account = "DS29SEL";
        const string hero = "DS29HERO";
        const long masterIndex = 629001;      // MasterSkillTree 的 PK 列（CharacterIndex）专用夹具值
        const string hiddenMaster = "MuDsRepair_hidden_MasterSkillTree";
        const string hiddenPlayTime = "MuDsRepair_hidden_PlayTimeEvent";
        byte[] coin = new byte[MuServer.Protocol.CharacterWireLayout.CoinInventoryLength];
        // 图案必须含 0x00/0x80/0xFF：总账 D-01 闭门条件点名的三种边界值。
        // 只用纯 0x11 时，「按首个 0x00 截断」「符号扩展把 0x80/0xFF 变成 FF」这类错都会看不出来。
        for (int i = 0; i < coin.Length; i++)
            coin[i] = (byte)(i % 7 switch
            {
                0 => 0x00,
                1 => 0x80,
                2 => 0xFF,
                _ => 0x10 + i % 0xE0,
            });

        static void PutStr(byte[] buffer, int offset, string text) =>
            System.Text.Encoding.ASCII.GetBytes(text).AsSpan(0, Math.Min(10, text.Length)).CopyTo(buffer.AsSpan(offset));

        var selectRequest = new byte[44];
        selectRequest[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(selectRequest.AsSpan(1, 4), 44);
        selectRequest[5] = 0xF9; selectRequest[6] = 0; selectRequest[8] = 0x04;
        PutStr(selectRequest, 12, account);
        PutStr(selectRequest, 32, hero);

        var playTimeRequest = new byte[56];
        playTimeRequest[0] = 0x38;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(playTimeRequest.AsSpan(1, 4), 56);
        playTimeRequest[5] = 0xF9; playTimeRequest[6] = 0; playTimeRequest[8] = 0x10;

        using (var conn = (OdbcConnection)db.Create())
        {
            async Task Exec(string sql, params object?[] args)
            {
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandTimeout = 15;
                    cmd.CommandText = sql;
                    foreach (object? value in args) cmd.Parameters.Add(new OdbcParameter { Value = value ?? DBNull.Value });
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new InvalidOperationException($"SELECT/PT fixture exec failed: {sql} :: {ex.Message}");
                }
            }

            async Task<string> ScalarText(string sql)
            {
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandTimeout = 15;
                    cmd.CommandText = sql;
                    object? v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                    return v is null || v is DBNull ? string.Empty : Convert.ToString(v) ?? string.Empty;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new InvalidOperationException($"SELECT/PT fixture scalar failed: {sql} :: {ex.Message}");
                }
            }

            async Task<byte[]> SelectAsync()
            {
                using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
                await new CCharacterSelectHandler(log, db, options)
                    .HandleAsync(selectRequest, peer.Connection, ct).ConfigureAwait(false);
                byte[] frame = await peer.ReadAsync(MuServer.Protocol.CharacterWireLayout.SelectLength, ct)
                    .ConfigureAwait(false);
                // Ban 尾帧只在全新账号无封禁行时不发；这里夹具账号是新建的，若真发了也已被 ReadAsync(9152) 之前的
                // 主帧消化，无需再读。
                return frame;
            }

            async Task<byte[]> PlayTimeAsync(byte sub, int expectedLength)
            {
                using var peer = await CrossServerTestPeer.OpenAsync(ct).ConfigureAwait(false);
                await new CPlayTimeEventHandler(sub, log, db, options)
                    .HandleAsync(playTimeRequest, peer.Connection, ct).ConfigureAwait(false);
                return await peer.ReadAsync(expectedLength, ct).ConfigureAwait(false);
            }

            // ── 夹具 ───────────────────────────────────────────────────────────
            // 本轮实测：schema clone **不带** AccountCharacter（清单里没有它），
            // 而选角的 ExtWarehouse/GameIDC 两条腿都要用 ⇒ 按发行列型最小重建，
            // 不能让这两条腿因为表缺席而被跳过（那正是 D-02 要证的"坏腿不吃后腿"）。
            await Exec("IF OBJECT_ID('dbo.AccountCharacter','U') IS NULL CREATE TABLE dbo.AccountCharacter (" +
                       "Id varchar(10) NOT NULL PRIMARY KEY, GameIDC varchar(10) NULL, ExtWarehouse tinyint NULL)")
                .ConfigureAwait(false);
            await Exec("IF COL_LENGTH('dbo.Character','InventoryCoint') IS NULL " +
                       $"ALTER TABLE dbo.Character ADD InventoryCoint varbinary({coin.Length}) NULL").ConfigureAwait(false);
            await Exec("DELETE FROM dbo.Character WHERE Name=?", hero).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.AccountCharacter WHERE Id=?", account).ConfigureAwait(false);
            await Exec("INSERT INTO dbo.AccountCharacter (Id) VALUES (?)", account).ConfigureAwait(false);
            await Exec("INSERT INTO dbo.Character (AccountID,Name,cLevel) VALUES (?,?,?)", account, hero, 123)
                .ConfigureAwait(false);
            await Exec("UPDATE dbo.Character SET InventoryCoint=? WHERE Name=?", coin, hero).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.MasterSkillTree WHERE Name=? OR CharacterIndex=?", hero, masterIndex)
                .ConfigureAwait(false);
            // 本轮实测：MasterSkillTree 的**主键是 CharacterIndex**（NOT NULL、无默认），
            // 发行备份里已有一行 CharacterIndex=-1 ⇒ 只写 (Name,MasterLevel) 会撞 PK。
            await Exec("INSERT INTO dbo.MasterSkillTree (Name,MasterLevel,CharacterIndex) VALUES (?,?,?)",
                hero, 5, masterIndex).ConfigureAwait(false);

            // ── ① D-01 门开：列内容逐字节进帧 ─────────────────────────────────
            byte[] open = await SelectAsync().ConfigureAwait(false);
            if (open[43] != 1)
                throw new InvalidOperationException($"COINT OPEN: 主行没找到（[43]={open[43]}），夹具失效，后面的窗口断言无意义。");
            // 注：async 方法里不能有名 Span 局部 ⇒ 用数组切片（拷贝一份 1673B 无所谓，判据不变）。
            byte[] openWindow = open[MuServer.Protocol.CharacterWireLayout.CoinInventory
                                     ..(MuServer.Protocol.CharacterWireLayout.CoinInventory + coin.Length)];
            if (!openWindow.SequenceEqual(coin))
                throw new InvalidOperationException(
                    $"COINT OPEN: [7456..9129) 与列内容不一致（首处差异 index={DiffIndex(openWindow, coin)}，" +
                    $"帧内前三字节={openWindow[0]:X2} {openWindow[1]:X2} {openWindow[2]:X2}，期望 11 11 11）。");
            if (System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(open.AsSpan(48, 2)) != 5)
                throw new InvalidOperationException("LEG: MasterLevel 未落 [48..49]（夹具 MasterSkillTree 行存在时应为 5）。");
            if (!string.Equals(await ScalarText($"SELECT GameIDC FROM dbo.AccountCharacter WHERE Id='{account}'")
                    .ConfigureAwait(false), hero, StringComparison.Ordinal))
                throw new InvalidOperationException("LEG: GameIDC 尾腿没写（选角成功后原版必写角色名）。");

            // ── ② D-02 前腿坏：MasterSkillTree 整表改名 ───────────────────────
            await Exec("IF OBJECT_ID('dbo.MasterSkillTree','U') IS NOT NULL " +
                       $"EXEC sp_rename 'dbo.MasterSkillTree','{hiddenMaster}'").ConfigureAwait(false);
            await Exec("UPDATE dbo.AccountCharacter SET GameIDC='' WHERE Id=?", account).ConfigureAwait(false);
            try
            {
                byte[] degraded = await SelectAsync().ConfigureAwait(false);
                if (degraded[43] != 1)
                    throw new InvalidOperationException(
                        $"LEG ISOLATION: 辅助腿失败把主行判定也带坏了（[43]={degraded[43]}，期望仍为 1）。");
                if (System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(degraded.AsSpan(48, 2)) != 0)
                    throw new InvalidOperationException("LEG ISOLATION: MasterLevel 坏腿却仍有非零值。");
                string gameIdc = await ScalarText($"SELECT GameIDC FROM dbo.AccountCharacter WHERE Id='{account}'")
                    .ConfigureAwait(false);
                if (!string.Equals(gameIdc, hero, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"LEG ISOLATION: GameIDC 尾腿被前腿异常吃掉（读到 \"{gameIdc}\"，期望 \"{hero}\"）。");
            }
            finally
            {
                await Exec($"IF OBJECT_ID('dbo.{hiddenMaster}','U') IS NOT NULL " +
                           $"EXEC sp_rename 'dbo.{hiddenMaster}','MasterSkillTree'").ConfigureAwait(false);
            }

            // ── ③ D-08 PlayTime 异常腿仍回帧 ──────────────────────────────────
            await Exec("IF OBJECT_ID('dbo.PlayTimeEvent','U') IS NOT NULL " +
                       $"EXEC sp_rename 'dbo.PlayTimeEvent','{hiddenPlayTime}'").ConfigureAwait(false);
            try
            {
                byte[] frame52 = await PlayTimeAsync(0x52, 56).ConfigureAwait(false);
                // DEVS 头是 [6]=sub / [8]=head（本轮实测：断言写成 [7] 会把对的帧判成错）。
                if (frame52[6] != 0x52 || frame52[8] != 0x10 || frame52.Length != 56 || frame52[36] != 1)
                    throw new InvalidOperationException(
                        $"PLAYTIME 52: 库坏时未回\"查无\"56B 帧（[6]={frame52[6]:X2} [8]={frame52[8]:X2} " +
                        $"len={frame52.Length} [36]={frame52[36]}，期望 52/10/56/1）。");
                byte[] frame54 = await PlayTimeAsync(0x54, 40).ConfigureAwait(false);
                if (frame54[6] != 0x54 || frame54[8] != 0x10 || frame54.Length != 40 || frame54[36] != 1)
                    throw new InvalidOperationException(
                        $"PLAYTIME 54: 库坏时未回 40B 状态帧（[6]={frame54[6]:X2} [8]={frame54[8]:X2} " +
                        $"len={frame54.Length} [36]={frame54[36]}，期望 54/10/40/1）。");
            }
            finally
            {
                await Exec($"IF OBJECT_ID('dbo.{hiddenPlayTime}','U') IS NOT NULL " +
                           $"EXEC sp_rename 'dbo.{hiddenPlayTime}','PlayTimeEvent'").ConfigureAwait(false);
            }

            // ── ④ D-01 门关：删列后同一窗口必须保持 0（且不得抛）──────────────
            await Exec("IF COL_LENGTH('dbo.Character','InventoryCoint') IS NOT NULL " +
                       "ALTER TABLE dbo.Character DROP COLUMN InventoryCoint").ConfigureAwait(false);
            byte[] closed = await SelectAsync().ConfigureAwait(false);
            if (closed[43] != 1)
                throw new InvalidOperationException($"COINT CLOSED: 删列后主行应仍找到（[43]={closed[43]}）。");
            int nonzero = closed.AsSpan(MuServer.Protocol.CharacterWireLayout.CoinInventory, coin.Length)
                .IndexOfAnyExcept((byte)0);
            if (nonzero >= 0)
                throw new InvalidOperationException($"COINT CLOSED: 门关档窗口出现非零（偏移 +{nonzero}）。");

            await Exec("DELETE FROM dbo.MasterSkillTree WHERE Name=?", hero).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.Character WHERE Name=?", hero).ConfigureAwait(false);
            await Exec("DELETE FROM dbo.AccountCharacter WHERE Id=?", account).ConfigureAwait(false);
        }

        Console.WriteLine($"SELECT/PLAYTIME LEGS VERIFIED coinOpen=1673/1673 closed=zero masterLegFaultIsolated=true " +
                          "playTime52=56B/36=1 playTime54=40B/36=1（真 ODBC，异常腿仍回帧）");
    }

    /// <summary>两段等长区的首个差异下标（日志用）。</summary>
    private static int DiffIndex(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i]) return i;
        return a.Length == b.Length ? -1 : Math.Min(a.Length, b.Length);
    }

    private sealed class ScratchDbConnectionFactory(DataServerOptions options, string expectedDatabase) : IDbConnectionFactory
    {
        private readonly SqlConnectionFactory _inner = new(options);
        public string ConnectionString => _inner.ConnectionString;
        public bool IsAvailable => _inner.IsAvailable;

        public IDbConnection Create()
        {
            IDbConnection connection = _inner.Create();
            try
            {
                using var command = (OdbcCommand)connection.CreateCommand();
                command.CommandTimeout = 15;
                command.CommandText = "SELECT DB_NAME()";
                string? actual = Convert.ToString(command.ExecuteScalar());
                if (!string.Equals(actual, expectedDatabase, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Scratch database identity guard failed; refusing handler SQL.");
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }
}
