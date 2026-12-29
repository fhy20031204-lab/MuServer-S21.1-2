using System.Buffers.Binary;
using System.Data.Odbc;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DS = MuServer.DataServer;

// ── 故障矩阵两支（总账 §三「故障矩阵」：断连 / 掉电；死锁互推支另列）────────────────────────────
//
// 设计要点（.tmp_r151/fault_matrix_recon.md + 本文件注释为准）：
//   · 只起 **重写侧**（不需要原版对拍：这两支钉的是我方行为性质，不是与原版逐字节同形）。
//   · 复用 Main 的台架件：RESTORE 一份 MuOnline.BAK 到 MuDsAB_* 私库、rewrite.ini 模板、
//     Peer（connect/register/send/read）、Start/WaitPort/FreePort、cleanup（ Owned 进程整树杀 + 库 DROP）。
//   · 断连（--fault-disconnect）三支：
//       ① 半帧中途硬关闭 —— 只发 20B（5B 头 + 15B 体）就 Dispose ⇒ 不得派发、零 SQL 副作用；
//       ② 半帧断连后服务仍可用 —— 新连接注册 + 0x18/07 查询回正确 WCoinP；
//       ③ 整帧发出后立即断连 —— 零回帧写腿（0x18/34 三条 INSERT）应照常落库（派发不因断连而取消）。
//   · 掉电（--fault-kill）判别器（确定性注入，不靠 kill 时机碰运气）：
//       0xF2/02 Save 是单事务（UPDATE WeeklyPurchases → DELETE Item → 逐条 INSERT → Commit）。
//       持锁连接先占 MonsterSoulConverterItem 的 X 锁 ⇒ handler 的 **DELETE 被阻塞**而
//       **UPDATE 已在未提交事务里** ⇒ 确认 sys.dm_exec_requests 阻塞后 Kill 整个进程 ⇒
//       判据①：UPDATE 必须随事务回滚（CurrentlyPurchases 还是夹具基值；若变成请求值 ⇒ 写腿
//       不是单事务 = 真缺陷，与 D-2/D-3 的「单事务」声明直接矛盾）；
//       判据②：新端口重启 rewrite 后注册 + 0x18/07 查询正常 ⇒ 掉电后服务可恢复。
//       ⚠ 本判别器不覆盖「同事务前段语句已应用后被回滚」的更强形状——f2-02 的 DELETE 排在
//         UPDATE 之后 ⇒ 持锁挡 DELETE 天然把 kill 窗口放在「UPDATE 已应用未提交」处，这正是要的形状。
//   · 0x18/07（CCashShopSingleCurrencyQuery，回 280B、[276..279]=WCoinP）只作「服务存活」探针。
//   · 与在跑 MUPAK 的共存：端口全部 FreePort；1235 许可证有复用检查；写入只落在 MuDsAB_* 私库。
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static partial class Program
{
    private static string FaultPhase = "";

    public static async Task<int> RunFaultTests(string root, string pack, string mode)
    {
        string id = Guid.NewGuid().ToString("N");
        RewriteDatabase = "MuDsAB_" + id[..16];
        Output = Path.Combine(root, "build", "ds-native-ab", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + id[..6] + "_fault-" + mode);
        Directory.CreateDirectory(Output);
        Options = DS.DataServerOptions.Load(Path.Combine(root, "S21-DataServer/src/DataServer.ini"));
        var results = new List<object>();
        int result = 1;
        FaultPhase = "restore rewrite scratch database";
        try
        {
            await RestoreScratchDatabaseAsync(pack, RewriteDatabase);
            FaultPhase = "start package local license service (shared)";
            if (IsListening(1235)) Console.WriteLine("LICENSE SHARED (already listening on 1235)");
            else
            {
                string license = Path.Combine(Output, "MuDevsLicEmulator.exe");
                File.Copy(Path.Combine(pack, "MUS2026/SERVER/MuDevsLicEmulator.exe"), license);
                Process licenseProcess = Start(license, Output);
                await WaitPort(1235, licenseProcess);
                Console.WriteLine("LICENSE READY pid=" + licenseProcess.Id);
            }
            FaultPhase = "start rewrite DataServer";
            (Process rewrite, int port) = await StartRewriteAsync(root);
            Console.WriteLine($"REWRITE READY pid={rewrite.Id} port={port}");

            result = mode switch
            {
                "kill" => await RunFaultKillAsync(root, rewrite, port, RewriteDatabase, results),
                "deadlock" => await RunFaultDeadlockAsync(root, rewrite, port, RewriteDatabase, results),
                _ => await RunFaultDisconnectAsync(port, RewriteDatabase, results),
            };
        }
        catch (Exception error)
        {
            // Never emit provider messages or process command lines with credentials.
            string code = error is OdbcException odbc ? string.Join(",", odbc.Errors.Cast<OdbcError>().Select(e => e.SQLState + "/" + e.NativeError)) : "n/a";
            Console.Error.WriteLine($"FAULT TEST FAILED phase={FaultPhase}; type={error.GetType().Name}; SQLSTATE/native={code}");
            results.Add(new { name = mode, passed = false, phase = FaultPhase, errorType = error.GetType().Name, providerCodes = code });
        }
        finally
        {
            foreach (Process process in Owned.AsEnumerable().Reverse())
            {
                try { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
                finally { process.Dispose(); }
            }
            try
            {
                if (!Regex.IsMatch(RewriteDatabase, "^MuDsAB_[0-9a-f]{16}$")) throw new InvalidOperationException("Scratch database name guard failed.");
                using var master = Open("master");
                if (await Scalar(master, $"SELECT DB_ID({Sql(RewriteDatabase)})") is not null and not DBNull)
                    await Execute(master, $"ALTER DATABASE [{RewriteDatabase}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{RewriteDatabase}]");
                if (await Scalar(master, $"SELECT DB_ID({Sql(RewriteDatabase)})") is not null and not DBNull)
                    throw new InvalidOperationException("Scratch database cleanup verification failed.");
                Console.WriteLine("CLEANUP VERIFIED database=" + RewriteDatabase);
            }
            catch (Exception error)
            {
                result = 1;
                results.Add(new { name = "cleanup", passed = false, errorType = error.GetType().Name });
                Console.Error.WriteLine("CLEANUP FAILED database: " + error.GetType().Name);
            }
            await File.WriteAllTextAsync(Path.Combine(Output, "results.json"), JsonSerializer.Serialize(new { mode, passed = result == 0 && results.Count > 0, results }, JsonOptions));
            Console.WriteLine("EVIDENCE " + Output);
        }
        return result;
    }

    private static async Task RestoreScratchDatabaseAsync(string pack, string targetDatabase)
    {
        using var master = Open("master");
        string backup = Path.Combine(pack, "MUS2026/DB/MuOnline.BAK");
        using var files = master.CreateCommand();
        files.CommandTimeout = 30;
        files.CommandText = $"RESTORE FILELISTONLY FROM DISK={Sql(backup)}";
        var moves = new List<string>();
        using (var reader = await files.ExecuteReaderAsync())
        {
            int n = 0;
            while (await reader.ReadAsync())
            {
                string logical = reader.GetString(reader.GetOrdinal("LogicalName"));
                string type = reader.GetString(reader.GetOrdinal("Type"));
                string extension = type == "L" ? ".ldf" : n == 0 ? ".mdf" : ".ndf";
                string target = Path.Combine(pack, "WWNMP/SQL/MSSQL/Data", targetDatabase + "_" + n++ + extension);
                moves.Add($"MOVE {Sql(logical)} TO {Sql(target)}");
            }
        }
        if (moves.Count == 0) throw new InvalidOperationException("Backup has no database files.");
        if (await Scalar(master, $"SELECT DB_ID({Sql(targetDatabase)})") is not null and not DBNull)
            throw new InvalidOperationException("Scratch database unexpectedly exists.");
        await Execute(master, $"RESTORE DATABASE [{targetDatabase}] FROM DISK={Sql(backup)} WITH {string.Join(",", moves)}, RECOVERY");
        using var db = Open(targetDatabase);
        long tables = Convert.ToInt64(await Scalar(db, "SELECT COUNT_BIG(*) FROM sys.tables"));
        Console.WriteLine($"RESTORE VERIFIED tables={tables} database={targetDatabase}");
    }

    private static async Task<(Process Process, int Port)> StartRewriteAsync(string root)
    {
        int port = FreePort();
        string iniPath = Path.Combine(Output, "rewrite-" + Guid.NewGuid().ToString("N")[..8] + ".ini");
        string template = await File.ReadAllTextAsync(Path.Combine(root, "S21-DataServer/src/DataServer.ini.template"));
        template = SetIni(template, "DataServerPort", port.ToString());
        template = SetIni(template, "DbDatabase", RewriteDatabase);
        template = SetIni(template, "DataServerODBC", RewriteDatabase);
        template = SetIni(template, "DbUser", Options.DbUser);
        template = SetIni(template, "DbPassword", Options.DbPassword);
        template = SetIni(template, "DbServer", Options.DbServer);
        template = SetIni(template, "UseControlIP", "0");
        await File.WriteAllTextAsync(iniPath, template);
        string rewriteDll = typeof(DS.DataServerOptions).Assembly.Location;
        Process rewrite = Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet/dotnet.exe"),
            Path.GetDirectoryName(rewriteDll)!, rewriteDll, "--config", iniPath);
        await WaitPort(port, rewrite);
        return (rewrite, port);
    }

    // ---- 请求构造（布局出处：Program.Cases.cs 的 18-34 / f2-02 例与 src 自检 0x18/07）────
    /// <summary>0x18/34 周期道具 upsert（零回帧）：count u8@23，条目 8B 步长从 [24]（serial i32 · time i32）。</summary>
    private static byte[] PeriodicFaultRequest(params (int Serial, int Time)[] items)
    {
        byte[] f = Frame(0x18, 0x34, 24 + 8 * items.Length);
        for (int i = 10; i < f.Length; i++) f[i] = (byte)(0x20 + i % 8);   // 先铺图案，再写 count 与条目
        f[23] = (byte)items.Length;
        for (int i = 0; i < items.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(24 + 8 * i), items[i].Serial);
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(28 + 8 * i), items[i].Time);
        }
        return f;
    }

    /// <summary>0xF2/02 灵魂转换器购买落盘（零回帧，112B 单条目）：值 i32@32、count u16@36、键 i64@40、条目 64B 从 [48]。</summary>
    private static byte[] SoulFaultRequest(long characterIndex, int purchases)
    {
        byte[] f = Frame(0xF2, 2, 112);
        Text(f, 10, "FaultKillA"); Text(f, 21, "FaultKillN");
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(32), purchases);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(36, 2), 1);
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(40), characterIndex);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(48), 1);          // Level
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(52), 6560);       // ItemIndex
        f[56] = 0;                                                          // Slot
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(60), 1);          // Serial
        for (int i = 0; i < 32; i++) f[64 + i] = 0x11;                     // MissionInfo 探针
        f[96] = 0;                                                          // State
        BinaryPrimitives.WriteInt64LittleEndian(f.AsSpan(104), 1700000000); // Expire
        return f;
    }

    /// <summary>0x18/07 单币查询（回 280B、[276..279]=WCoinP）：账号 @12 NUL 结尾（ASCII 即可，handler 按 GBK 读）。</summary>
    private static byte[] SingleCurrencyRequest(string account)
    {
        byte[] f = Frame(0x18, 0x07, 276);
        Encoding.ASCII.GetBytes(account).CopyTo(f, 12);
        f[12 + account.Length] = 0;
        return f;
    }

    private static async Task<bool> AliveCheckAsync(int port, ushort code, string evidenceFile, List<object> results, string name)
    {
        using var peer = await Peer.Connect(port, CancellationToken.None);
        peer.ReadTimeout = TimeSpan.FromSeconds(10);
        await peer.Register(code, CancellationToken.None);
        await peer.Send(SingleCurrencyRequest("FaultAcct"), CancellationToken.None);
        byte[] frame = await peer.Read(CancellationToken.None);
        await File.WriteAllBytesAsync(Path.Combine(Output, evidenceFile), frame);
        int coin = frame.Length >= 280 ? BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(276, 4)) : -1;
        bool ok = frame.Length == 280 && frame[8] == 0x18 && frame[6] == 0x07 && coin == 123456;
        results.Add(new { name, passed = ok, detail = $"len={frame.Length} head={frame[8]:X2}/{frame[6]:X2} coin={coin} (expect 280/0x18/07/123456)" });
        return ok;
    }

    private static async Task<int> RunFaultDisconnectAsync(int port, string database, List<object> results)
    {
        const int halfBase = 910000, fullBase = 920000;
        FaultPhase = "fault-disconnect fixture";
        string halfFilter = $"ItemSerial IN ({halfBase + 1},{halfBase + 2},{halfBase + 3})";
        string fullFilter = $"ItemSerial IN ({fullBase + 1},{fullBase + 2},{fullBase + 3})";
        using (var db = Open(database))
        {
            await Execute(db, $"DELETE FROM dbo.CashShopPeriodicItem WHERE {halfFilter} OR {fullFilter}");
            await Execute(db, "IF NOT EXISTS (SELECT 1 FROM dbo.CashShopData WHERE AccountID='FaultAcct') " +
                              "INSERT INTO dbo.CashShopData(AccountID,WCoinP) VALUES('FaultAcct',123456) " +
                              "ELSE UPDATE dbo.CashShopData SET WCoinP=123456 WHERE AccountID='FaultAcct'");
        }

        // ① 半帧中途硬关闭 ⇒ 不得派发、零 SQL 副作用。
        FaultPhase = "fault-disconnect half-frame leg";
        using (var peer = await Peer.Connect(port, CancellationToken.None))
        {
            await peer.Register(210, CancellationToken.None);
            byte[] full = PeriodicFaultRequest((halfBase + 1, 4000), (halfBase + 2, 5000), (halfBase + 3, 6000));
            byte[] partial = full[..20];   // 5B 头 + 15B 体（第一条目中段）
            await File.WriteAllBytesAsync(Path.Combine(Output, "fault-disconnect-half-request.bin"), partial);
            await peer.Send(partial, CancellationToken.None);
        }
        await Task.Delay(2000);
        int halfRows;
        using (var db = Open(database))
            halfRows = Convert.ToInt32(await Scalar(db, $"SELECT COUNT_BIG(*) FROM dbo.CashShopPeriodicItem WHERE {halfFilter}"));
        results.Add(new { name = "fault-disconnect-half", passed = halfRows == 0, rows = halfRows, expected = 0 });

        // ② 半帧断连后服务仍可用。
        bool aliveOk = await AliveCheckAsync(port, 212, "fault-disconnect-alive-frame.bin", results, "fault-disconnect-alive");

        // ③ 整帧发出后立即断连：零回帧写腿照常落库（派发不因断连而取消）。
        FaultPhase = "fault-disconnect complete-frame leg";
        using (var peer = await Peer.Connect(port, CancellationToken.None))
        {
            await peer.Register(214, CancellationToken.None);
            byte[] full = PeriodicFaultRequest((fullBase + 1, 4000), (fullBase + 2, 5000), (fullBase + 3, 6000));
            await File.WriteAllBytesAsync(Path.Combine(Output, "fault-disconnect-full-request.bin"), full);
            await peer.Send(full, CancellationToken.None);
        }
        await Task.Delay(2500);
        int fullRows = 0, timeMatches = 0;
        using (var db = Open(database))
        {
            fullRows = Convert.ToInt32(await Scalar(db, $"SELECT COUNT_BIG(*) FROM dbo.CashShopPeriodicItem WHERE {fullFilter}"));
            if (fullRows == 3)
                timeMatches = Convert.ToInt32(await Scalar(db,
                    $"SELECT COUNT_BIG(*) FROM dbo.CashShopPeriodicItem WHERE (ItemSerial={fullBase + 1} AND Time=4000) OR (ItemSerial={fullBase + 2} AND Time=5000) OR (ItemSerial={fullBase + 3} AND Time=6000)"));
        }
        bool completeOk = fullRows == 3 && timeMatches == 3;
        results.Add(new { name = "fault-disconnect-complete", passed = completeOk, rows = fullRows, timesMatched = timeMatches, expected = "3 rows with exact times" });

        bool passed = halfRows == 0 && aliveOk && completeOk;
        Console.WriteLine($"FAULT DISCONNECT {(passed ? "VERIFIED" : "FAILED")} half_rows={halfRows} alive={aliveOk} complete_rows={fullRows} times={timeMatches}/3");
        return passed ? 0 : 1;
    }

    private static async Task<int> RunFaultKillAsync(string root, Process rewrite, int port, string database, List<object> results)
    {
        const long characterIndex = 777001;
        const int purchasesBase = 3, purchasesNew = 77;
        FaultPhase = "fault-kill fixture";
        using (var db = Open(database))
        {
            await Execute(db, $"DELETE FROM dbo.MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex={characterIndex}");
            await Execute(db, $"DELETE FROM dbo.MonsterSoulConverterItem WHERE CharacterIndex={characterIndex}");
            await Execute(db, $"INSERT INTO dbo.MonsterSoulConverterWeeklyPurchases(Account,Name,CurrentlyPurchases,CharacterIndex) VALUES('FaultKillA','FaultKillN',{purchasesBase},{characterIndex})");
            await Execute(db, "INSERT INTO dbo.MonsterSoulConverterItem(Account,Name,MonsterSoulLevel,MonsterSoulItemIndex,MonsterSoulSlot," +
                              "MonsterSoulSerial,MonsterSoulMissionInfo,MonsterMissionState,ExpireTime,CharacterIndex) " +
                              $"VALUES('FaultKillA','FaultKillN',1,6560,0,1,0x{new string('1', 64)},0,1700000000,{characterIndex})");
            await Execute(db, "IF NOT EXISTS (SELECT 1 FROM dbo.CashShopData WHERE AccountID='FaultAcct') " +
                              "INSERT INTO dbo.CashShopData(AccountID,WCoinP) VALUES('FaultAcct',123456) " +
                              "ELSE UPDATE dbo.CashShopData SET WCoinP=123456 WHERE AccountID='FaultAcct'");
        }

        bool blocked = false;
        FaultPhase = "fault-kill hold-lock + send + blocked detection";
        using (var holder = Open(database))
        {
            // 持锁挡住 handler 的第二条语句（DELETE Item）⇒ 第一条 UPDATE 留在未提交事务里。
            await Execute(holder, "BEGIN TRANSACTION");
            await Execute(holder, $"UPDATE dbo.MonsterSoulConverterItem SET MonsterMissionState=MonsterMissionState WHERE CharacterIndex={characterIndex}");
            using (var peer = await Peer.Connect(port, CancellationToken.None))
            {
                await peer.Register(216, CancellationToken.None);
                byte[] request = SoulFaultRequest(characterIndex, purchasesNew);
                await File.WriteAllBytesAsync(Path.Combine(Output, "fault-kill-request.bin"), request);
                await peer.Send(request, CancellationToken.None);
                using var master = Open("master");
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed < TimeSpan.FromSeconds(20))
                {
                    // ⚠ 这套 LiteSQL 的 sys.dm_exec_requests 没有 host_process_id 列 ⇒ 经 dm_exec_sessions JOIN（首轮实测踩到）。
                    object? value = await Scalar(master, $"SELECT COUNT(*) FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON r.session_id=s.session_id WHERE r.blocking_session_id<>0 AND s.host_process_id={rewrite.Id}");
                    if (Convert.ToInt32(value) > 0) { blocked = true; break; }
                    await Task.Delay(250);
                }
                if (!blocked)
                    throw new InvalidOperationException("handler 未进入阻塞态（持锁注入未生效或写腿未按声明次序执行）——先修夹具，不做无判别力的 kill。");
                // 确认阻塞后杀进程：掉电注入 = 写事务进行中进程死亡（UPDATE 已应用、未提交）。
                rewrite.Kill(entireProcessTree: true);
                await rewrite.WaitForExitAsync();
            }
            await Execute(holder, "ROLLBACK TRANSACTION");
        }
        Console.WriteLine("FAULT KILL process killed while SQL blocked; waiting for orphaned session teardown...");
        FaultPhase = "fault-kill rollback assertions";

        // 等被杀进程的孤儿会话被 SQL Server 清理（否则下面的干净读会被它的 X 锁挡住/读到未回滚值）。
        using (var master = Open("master"))
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(15))
            {
                object? remaining = await Scalar(master, $"SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE host_process_id={rewrite.Id}");
                if (Convert.ToInt32(remaining) == 0) break;
                await Task.Delay(250);
            }
        }

        // 判据①：UPDATE 必须随事务整体回滚 —— purchases 还是基值；变成请求值 ⇒ 写腿不是单事务（真缺陷）。
        int purchasesAfter, itemsAfter;
        using (var db = Open(database))
        {
            purchasesAfter = Convert.ToInt32(await Scalar(db, $"SELECT CurrentlyPurchases FROM dbo.MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex={characterIndex}"));
            itemsAfter = Convert.ToInt32(await Scalar(db, $"SELECT COUNT_BIG(*) FROM dbo.MonsterSoulConverterItem WHERE CharacterIndex={characterIndex}"));
        }
        bool rollbackOk = purchasesAfter == purchasesBase;
        bool itemsOk = itemsAfter == 1;
        results.Add(new { name = "fault-kill-rollback", passed = rollbackOk && itemsOk,
            purchasesAfter, itemsAfter, expected = $"purchases={purchasesBase}（UPDATE 未提交必须回滚） items=1（夹具行原样）" });

        // 判据②：重启腿 —— 新端口新 ini 再起一个 rewrite，注册 + 0x18/07 查询正常回帧。
        FaultPhase = "fault-kill restart leg";
        (Process restart, int restartPort) = await StartRewriteAsync(root);
        Console.WriteLine($"REWRITE RESTARTED pid={restart.Id} port={restartPort}");
        bool restartOk = await AliveCheckAsync(restartPort, 218, "fault-kill-restart-frame.bin", results, "fault-kill-restart");

        bool passed = blocked && rollbackOk && itemsOk && restartOk;
        Console.WriteLine($"FAULT KILL {(passed ? "VERIFIED" : "FAILED")} blocked={blocked} purchases_rolled_back={rollbackOk} (after={purchasesAfter}, base={purchasesBase}, requested={purchasesNew}) items_rolled_back={itemsOk} (after={itemsAfter}) restart={restartOk}");
        return passed ? 0 : 1;
    }

    // ── 死锁互推支（--fault-deadlock，2026-11-02）────────────────────────────
    // 总账 §三「故障/并发」原先记的是「死锁互推未做」。这一支做**确定性**互推，不靠两条请求
    // 恰好同时发的运气：`0xF2/02 Save` 的单事务次序是 UPDATE WeeklyPurchases(A) → DELETE Item(B)
    // → INSERT Item(B)，于是
    //   ① 持锁连接 H 先占 B 的行锁并把事务挂着；
    //   ② peer 发 0xF2/02 ⇒ DS 会话拿到 A 的 X 锁，随后**卡在 B**（此刻 A 已被 DS 持有）；
    //   ③ H 反过来 UPDATE A ⇒ 两条会话互相等待对方**已持有**的资源 ⇒ 成环 ⇒ 1205。
    // 判据三条缺一不可：
    //   ① **成环**（不是「H 还挂着」这一件事）：dm_exec_requests 里必须出现
    //      r1.blocking_session_id = r2.session_id 且 r2.blocking_session_id = r1.session_id 的一对行；
    //      没有这条环证，「超时」与「死锁」在结果上长得一样，就会把慢阻塞误判成死锁。
    //   ② **终态成对（原子性）**：purchases 与 Item 行必须一起变或一起不变 ——
    //      「A=请求值 ∧ Item.Level=1(DS 的条目)」= DS 提交；「A=基值 ∧ Item.Level=999(夹具行)」= DS 整事务回滚。
    //      出现一单一双 ⇒ 写腿根本不是单事务，与 D-2/D-3 的「单事务」声明直接矛盾 = 真缺陷，当场红。
    //   ③ **服务存活**：解结后另起连接注册 + 0x18/07 查询回 280B/WCoinP=123456
    //      ⇒ 死锁不会把 DS 的派发循环或连接池打死。
    // ⚠ victim 由 SQL Server 按回滚代价选，**两条都可能**；本支因此钉的是「成环 + 成对 + 存活」，
    //   不把某一侧当 victim 写进期望（那会把引擎策略当成契约，下次换个规格就假红）。
    private static async Task<int> RunFaultDeadlockAsync(string root, Process rewrite, int port, string database, List<object> results)
    {
        const long characterIndex = 777101;
        const int purchasesBase = 5, purchasesNew = 88;
        FaultPhase = "fault-deadlock fixture";
        using (var db = Open(database))
        {
            await Execute(db, $"DELETE FROM dbo.MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex={characterIndex}");
            await Execute(db, $"DELETE FROM dbo.MonsterSoulConverterItem WHERE CharacterIndex={characterIndex}");
            await Execute(db, "INSERT INTO dbo.MonsterSoulConverterWeeklyPurchases(Account,Name,CurrentlyPurchases,CharacterIndex) " +
                $"VALUES('FaultKillA','FaultKillN',{purchasesBase},{characterIndex})");
            // 夹具条目 Level=999，而请求条目 Level=1 ⇒ 只数行数判不出「谁替换了谁」，必须读值。
            await Execute(db, "INSERT INTO dbo.MonsterSoulConverterItem(Account,Name,MonsterSoulLevel,MonsterSoulItemIndex,MonsterSoulSlot," +
                "MonsterSoulSerial,MonsterSoulMissionInfo,MonsterMissionState,ExpireTime,CharacterIndex) " +
                $"VALUES('FaultKillA','FaultKillN',999,6560,0,1,0x{new string('2', 64)},0,1700000000,{characterIndex})");
            await Execute(db, "IF NOT EXISTS (SELECT 1 FROM dbo.CashShopData WHERE AccountID='FaultAcct') " +
                "INSERT INTO dbo.CashShopData(AccountID,WCoinP) VALUES('FaultAcct',123456) " +
                "ELSE UPDATE dbo.CashShopData SET WCoinP=123456 WHERE AccountID='FaultAcct'");
        }

        bool dsBlocked = false;
        bool cycleObserved = false;
        bool holderThrew1205 = false;
        string holderError = "none";
        int? deadlockDelta = null;
        FaultPhase = "fault-deadlock build the cycle";
        using (var holder = Open(database))
        {
            // ① H 占住 B（Item 行）—— 这条语句自己就成功了，锁留在未提交事务里。
            await Execute(holder, "BEGIN TRANSACTION");
            await Execute(holder, $"UPDATE dbo.MonsterSoulConverterItem SET MonsterMissionState=MonsterMissionState WHERE CharacterIndex={characterIndex}");

            // ② DS 请求：拿到 A 之后卡在 B 上。
            using var peer = await Peer.Connect(port, CancellationToken.None);
            await peer.Register(219, CancellationToken.None);
            await peer.Send(SoulFaultRequest(characterIndex, purchasesNew), CancellationToken.None);
            using var master = Open("master");
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(20) && !dsBlocked)
            {
                // 确认 DS 会话已经**持有 A、卡在 B**：它必须正在被 H 挡着（blocking_session_id<>0）。
                // 这一步不成立就不算「互推的前半截」，直接判夹具失效，不做无判别力的死锁演示。
                object? held = await Scalar(master,
                    $"SELECT COUNT(*) FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON r.session_id=s.session_id " +
                    $"WHERE r.blocking_session_id<>0 AND s.host_process_id={rewrite.Id}");
                dsBlocked = Convert.ToInt32(held) > 0;
                if (!dsBlocked) await Task.Delay(200);
            }
            if (!dsBlocked)
                throw new InvalidOperationException("fault-deadlock: DS 会话没有停在「已拿 A、等 B」的位置（写腿次序或持锁注入没生效）——先修夹具，不做无判别力的死锁演示。");

            // ③ H 反手要 A ⇒ 成环。这条必须**不等完**就去采环，否则解结太快会采不到。
            // ⚠ 三条「死锁发生」的见证，取其一即成立（都要落进 results.json）：
            //   · 环证 cycleObserved：dm_exec_requests 里抓到双向 blocking 对（要抢 5s 检测窗口，会漏）；
            //   · 事后证 deadlockDelta：`system_health` 的 `xml_deadlock_report` 增量 —— 不看时机，最稳；
            //   · 错误码证 holderThrew1205：1205 的定义就是「死锁 victim」，**超时不会给出这个码**
            //     （超时是 HYT00/-2），所以它单独成立时不是放宽判据。
            int? deadlockEventsBefore = await DeadlockReportCount(master);
            using var reverse = holder.CreateCommand();
            reverse.CommandTimeout = 90;
            reverse.CommandText = $"UPDATE dbo.MonsterSoulConverterWeeklyPurchases SET CurrentlyPurchases=CurrentlyPurchases WHERE CharacterIndex={characterIndex}";
            Task<int> reverseTask = reverse.ExecuteNonQueryAsync();
            var cycleWatch = Stopwatch.StartNew();
            while (cycleWatch.Elapsed < TimeSpan.FromSeconds(20) && !cycleObserved)
            {
                object? ring = await Scalar(master,
                    "SELECT COUNT(*) FROM sys.dm_exec_requests r1 JOIN sys.dm_exec_requests r2 " +
                    "ON r1.blocking_session_id=r2.session_id AND r2.blocking_session_id=r1.session_id");
                cycleObserved = Convert.ToInt32(ring) > 0;
                if (!cycleObserved) await Task.Delay(100);
            }
            try
            {
                await reverseTask;
            }
            catch (OdbcException error)
            {
                OdbcError first = error.Errors[0];
                holderThrew1205 = first.NativeError == 1205;
                holderError = $"{first.SQLState}/{first.NativeError}";
            }
            FaultPhase = "fault-deadlock teardown";
            int? deadlockEventsAfter = await DeadlockReportCount(master);
            deadlockDelta = deadlockEventsBefore is not null && deadlockEventsAfter is not null
                ? deadlockEventsAfter.Value - deadlockEventsBefore.Value : null;
            try { await Execute(holder, "IF @@TRANCOUNT>0 ROLLBACK TRANSACTION"); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // H 被选 victim 时事务已自动回滚，这里再 ROLLBACK 只是空转；不影响判别。
                holderError = holderError == "none" ? "rollback:" + error.GetType().Name : holderError;
            }
        }

        // 等 DS 侧那条会话把 SQL 跑完/回滚干净（否则下面的终态读数会读到中间态）。
        FaultPhase = "fault-deadlock wait for DS session drain";
        using (var master = Open("master"))
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(20))
            {
                object? pending = await Scalar(master,
                    $"SELECT COUNT(*) FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON r.session_id=s.session_id " +
                    $"WHERE s.host_process_id={rewrite.Id} AND r.status<>'sleeping'");
                if (Convert.ToInt32(pending) == 0) break;
                await Task.Delay(200);
            }
        }

        // 判据②：终态必须成对。
        FaultPhase = "fault-deadlock terminal pair assertion";
        int purchasesAfter, levelAfter, itemCount;
        using (var db = Open(database))
        {
            purchasesAfter = Convert.ToInt32(await Scalar(db, $"SELECT CurrentlyPurchases FROM dbo.MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex={characterIndex}"));
            levelAfter = Convert.ToInt32(await Scalar(db, $"SELECT MAX(MonsterSoulLevel) FROM dbo.MonsterSoulConverterItem WHERE CharacterIndex={characterIndex}"));
            itemCount = Convert.ToInt32(await Scalar(db, $"SELECT COUNT_BIG(*) FROM dbo.MonsterSoulConverterItem WHERE CharacterIndex={characterIndex}"));
        }
        bool committed = purchasesAfter == purchasesNew && levelAfter == 1 && itemCount == 1;
        bool rolledBack = purchasesAfter == purchasesBase && levelAfter == 999 && itemCount == 1;
        bool paired = committed || rolledBack;
        results.Add(new
        {
            name = "fault-deadlock-terminal-pair",
            passed = paired,
            purchasesAfter,
            levelAfter,
            itemCount,
            outcome = committed ? "DS committed" : rolledBack ? "DS rolled back" : "SPLIT WRITE (写腿非单事务)",
            expected = $"either purchases={purchasesNew}∧level=1 或 purchases={purchasesBase}∧level=999（行数为 1 两种都成立，故必须读值）"
        });

        // 判据①：死锁发生。三条见证取其一即成立（见上面的注释），全部落进 results.json。
        bool deadlockWitnessed = cycleObserved || holderThrew1205 || (deadlockDelta ?? 0) >= 1;
        results.Add(new
        {
            name = "fault-deadlock-occurred",
            passed = deadlockWitnessed,
            dsBlocked,
            cycleObserved,
            deadlockDelta,
            holderWasVictim = holderThrew1205,
            holderError,
            detail = "1205 的定义就是死锁 victim（超时给的是 HYT00/-2，不会撞码）；deadlockDelta 取 system_health 的 xml_deadlock_report 增量，不看抢窗口时机。victim 可以是任一侧（引擎按回滚代价选），不把某一侧当期望写死"
        });

        // 判据③：死锁解结后服务仍可用（新连接、新注册）。
        FaultPhase = "fault-deadlock alive probe";
        bool aliveOk = await AliveCheckAsync(port, 220, "fault-deadlock-alive-frame.bin", results, "fault-deadlock-alive");

        bool passed = deadlockWitnessed && paired && aliveOk;
        Console.WriteLine($"FAULT DEADLOCK {(passed ? "VERIFIED" : "FAILED")} cycle={cycleObserved} deadlock_delta={deadlockDelta?.ToString() ?? "n/a"} holder_victim={holderThrew1205} holder_error={holderError} purchases_after={purchasesAfter} level_after={levelAfter} paired={paired} ({(committed ? "committed" : rolledBack ? "rolled_back" : "SPLIT")}) alive={aliveOk}");
        return passed ? 0 : 1;
    }

    /// <summary>
    /// 取 <c>system_health</c> 会话 ring buffer 里近 120 秒的 <c>xml_deadlock_report</c> 条数。
    /// 这是**事后**见证，不靠抢 5 秒的死锁检测窗口 ⇒ 本支用它兜住「环已解结、dm_exec_requests 采不到」的情形。
    /// 该 XE 会话在本机不可用/无权限时返回 null（不参与判据，另两条见证仍在）。
    /// </summary>
    private static async Task<int?> DeadlockReportCount(OdbcConnection master)
    {
        try
        {
            object? v = await Scalar(master,
                "SELECT COUNT(*) FROM (SELECT CAST(xet.target_data AS XML) AS td " +
                "FROM sys.dm_xe_session_targets xet JOIN sys.dm_xe_sessions xe ON xe.address=xet.event_address " +
                "WHERE xe.name='system_health' AND xet.target_name='ring_buffer') s " +
                "CROSS APPLY s.td.nodes('//RingBufferTarget/event[@name=\"xml_deadlock_report\"]') AS e(x) " +
                "WHERE e.x.value('(@timestamp)[1]','datetime2') > DATEADD(second,-120,SYSUTCDATETIME())");
            return v is null or DBNull ? null : Convert.ToInt32(v);
        }
        catch (Exception error) when (error is not OperationCanceledException) { return null; }
    }
}
