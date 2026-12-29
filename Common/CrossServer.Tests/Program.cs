using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using DS = MuServer.DataServer;
using GS = MuServer.GameServer;
using EX = MuServer.EXDataServer;
using CS = MuServer.ConnectServer;
using MuServer.Protocol;

namespace MuServer.CrossServer.Tests;

internal static partial class Program
{
    private static readonly int[] Derived = [300, 600, 150, 500, 42, 100, 55, 400];
    private static readonly byte[] Coins = Enumerable.Range(0, 1673).Select(i => (byte)(i * 17 + 3)).ToArray();

    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "--gs-chat-repair")
            {
                string output = Path.GetFullPath(args.Length > 1 ? args[1] : "build/gs-chat-repair");
                Directory.CreateDirectory(output);
                await CheckNoticeRelay(output);
                await CheckChatPersistence(output);
                Console.WriteLine("GS CHAT CROSS-SERVER REGRESSION PASSED");
                return 0;
            }
            if (args.Length > 0 && args[0] == "--exds35")
            {
                string output = Path.GetFullPath(args.Length > 1 ? args[1] : "build/exds-repair35/cross-server");
                Directory.CreateDirectory(output);
                await CheckPartyContract(output);
                CheckShopShelfContract();
                await GS.IntegrationSelfTest.RunExPartyMatchingTunnelTestAsync();
                await GS.IntegrationSelfTest.RunExPartyMatchingTunnelTestAsync(returningFromMapMove: true);
                Console.WriteLine("EXDS35 CROSS-SERVER REGRESSION PASSED");
                return 0;
            }
            if (args.Length > 0 && args[0] == "--ds") return await RunDs(args[1], int.Parse(args[2]));
            if (args.Length > 1 && args[0] == "--ds-live-0f2") return await RunDsLive0F2(args[1]);
            if (args.Length > 0 && args[0] == "--gs") return await RunGs(args[1], int.Parse(args[2]), int.Parse(args[3]));
            // ★ R243：定向入口 —— 只跑「真 GS + 真 DS 双进程」一段（pentagram 跨服用例的宿主）。
            //   全量入口（无旗标）仍在末尾跑同一段；此旗标只为了让单用例能独立复跑/定位。
            if (args.Length > 0 && args[0] == "--real")
            {
                string realRoot = Path.GetFullPath(args.Length > 1 ? args[1] : Path.Combine("build", "xsv-real"));
                Directory.CreateDirectory(realRoot);
                await CheckRealProcesses(realRoot);
                Console.WriteLine("REAL-PROCESS CROSS-SERVER PASSED");
                return 0;
            }
            if (args.Length > 0 && args[0] == "--gs-followup")
            {
                string output = Path.GetFullPath(args.Length > 1 ? args[1] : "build/gs-followup-tests");
                Directory.CreateDirectory(output);
                await CheckGsFollowup(output);
                Console.WriteLine("GS FOLLOWUP REGRESSION PASSED");
                return 0;
            }
            if (args.Length > 0 && args[0] == "--cs35")
            {
                string output = Path.GetFullPath(args.Length > 1 ? args[1] : "build/cs-repair35/cross-server");
                Directory.CreateDirectory(output);
                await CheckConnectServer34(output);
                Console.WriteLine("CS35 CROSS-SERVER REGRESSION PASSED");
                return 0;
            }
            string root = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("build", "xsv-evidence"));
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "result.json"), "{\"passed\":false,\"status\":\"running\"}");
            await CheckPartyContract(root);
            await CheckConnectLink(root);
            await CheckConnectServer34(root);
            await CheckSaveOutbox(root);
            await CheckSendOwnership();
            await CheckGuildContract(root);
            await CheckRequestDiscipline(root);
            await CheckGsFollowup(root);
            await CheckRealProcesses(root);
            File.WriteAllText(Path.Combine(root, "result.json"), JsonSerializer.Serialize(new
            {
                passed = true, processes = new[] { "GameServerHost", "DataServerHost" },
                database = "isolated SQLite via production ODBC handlers; SQL Server procedures excluded",
                checks = new[] { "XSV-01", "XSV-02", "XSV-06", "XSV-09(partial)", "XSV-10", "XSV-11", "XSV-14", "XSV-15(partial)", "XSV-16", "XSV-18", "XSV-19", "XSV-20", "XSV-26", "XSV-27", "XSV-28" }
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("CROSS-SERVER TEST PASSED: actual GS + DS processes, eight SQL REAL values, Ruud, full coin blob, tail; GS -> EXDS party sync; CS TCP fail-closed/reconnect.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private sealed class SqliteFactory(string file) : DS.Repositories.IDbConnectionFactory
    {
        public string ConnectionString => $"Driver={{SQLite3 ODBC Driver}};Database={file};Timeout=5000;StepAPI=1;";
        public bool IsAvailable => true;
        public IDbConnection Create()
        {
            var connection = new OdbcConnection(ConnectionString);
            connection.Open();
            Exec(connection, "ATTACH DATABASE ':memory:' AS INFORMATION_SCHEMA");
            Exec(connection, "CREATE TABLE INFORMATION_SCHEMA.COLUMNS (TABLE_NAME TEXT, COLUMN_NAME TEXT)");
            Exec(connection, "INSERT INTO INFORMATION_SCHEMA.COLUMNS VALUES ('Character','InventoryCoint')");
            return connection;
        }
    }

    private static void Exec(OdbcConnection connection, string sql)
    { using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery(); }

    private static void Seed(string root)
    {
        using var connection = (OdbcConnection)new SqliteFactory(Path.Combine(root, "character.sqlite")).Create();
        string[] integers = ["cLevel", "Class", "LevelUpPoint", "Experience", "Strength", "Dexterity", "Vitality", "Energy", "Leadership", "Money", "MapNumber", "MapPosX", "MapPosY", "MapDir", "PkCount", "PkLevel", "PkTime", "FruitAddPoint", "FruitSubPoint", "ExtInventory", "LastGateIndex", "GiantMountType", "GiantMountStatus", "CtlCode", "RuudMoney", "GiftNewbiesStatus", "CharacterIndex"];
        string[] blobs = ["Inventory", "MagicList", "Quest", "EffectList", "InventoryCoint"];
        string[] reals = ["Life", "MaxLife", "Mana", "MaxMana", "BP", "MaxBP", "Shield", "MaxShield"];
        Exec(connection, "CREATE TABLE Character (AccountID TEXT, Name TEXT," +
            string.Join(',', integers.Select(n => n + " INTEGER DEFAULT 0").Concat(blobs.Select(n => n + " varbinary(8000)")).Concat(reals.Select(n => n + " REAL DEFAULT 0"))) + ")");
        Exec(connection, "CREATE TABLE AccountCharacter (Id TEXT,GameIDC TEXT,ExtWarehouse INTEGER)");
        Exec(connection, "INSERT INTO AccountCharacter VALUES ('test','Hero',0)");
        Exec(connection, "INSERT INTO Character (AccountID,Name,cLevel,Class,Money,Strength,Dexterity,Vitality,Energy,Life,MaxLife,Mana,MaxMana,BP,MaxBP,Shield,MaxShield,RuudMoney,LastGateIndex,GiantMountType,GiantMountStatus,CharacterIndex) VALUES ('test','Hero',380,16,1000,100,100,100,100,1,2,3,4,5,6,7,8,123456,305419896,5,1,123)");
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Character SET Inventory=?,MagicList=?,Quest=?,EffectList=?,InventoryCoint=?";
        foreach (byte[] blob in new[] { Enumerable.Repeat((byte)255, 5975).ToArray(), new byte[246], new byte[50], new byte[1008], Coins })
            command.Parameters.Add(new OdbcParameter("?", OdbcType.VarBinary) { Value = blob });
        command.ExecuteNonQuery();

        // ★ R243 pentagram 跨服用例：真 DS CPentagramSystemHandler 0x00 读支按列名 stricmp 取这 19 列。
        //   行值与 GS 侧 SelfTestPentagramStatApply 的合成缓存行同源（Index0: rank 半字节 5 / level 3 /
        //   复合键 ItemSection=12,ItemType=221 → 6365 / R1(idx1,lvl2) + R2(idx2,lvl0)；Index1: rank 1 /
        //   level 0 / R1(idx1,lvl0)）；未插的 Rank3..5/Mastery 列走 DEFAULT 255 = DS 缺列语义的 NULL→0xFF。
        //   第三行 Type=1（按账号全域）供 mode1 查询落缓存槽 5（聚合只读 mode0 那张，本行只验读链）。
        Exec(connection, "CREATE TABLE PentagramJewel (Account TEXT, Name TEXT, Type INTEGER DEFAULT 0, [Index] INTEGER DEFAULT 255," +
            "Attribute INTEGER DEFAULT 0, ItemSection INTEGER DEFAULT 0, ItemType INTEGER DEFAULT 0, ItemLevel INTEGER DEFAULT 0," +
            "OptionIndexRank1 INTEGER DEFAULT 255, OptionLevelRank1 INTEGER DEFAULT 255, OptionIndexRank2 INTEGER DEFAULT 255, OptionLevelRank2 INTEGER DEFAULT 255," +
            "OptionIndexRank3 INTEGER DEFAULT 255, OptionLevelRank3 INTEGER DEFAULT 255, OptionIndexRank4 INTEGER DEFAULT 255, OptionLevelRank4 INTEGER DEFAULT 255," +
            "OptionIndexRank5 INTEGER DEFAULT 255, OptionLevelRank5 INTEGER DEFAULT 255, MasteryOptionIndex INTEGER DEFAULT 255)");
        Exec(connection, "INSERT INTO PentagramJewel (Account,Name,Type,[Index],Attribute,ItemSection,ItemType,ItemLevel,OptionIndexRank1,OptionLevelRank1,OptionIndexRank2,OptionLevelRank2) VALUES ('test','Hero',0,0,81,12,221,3,1,2,2,0)");
        Exec(connection, "INSERT INTO PentagramJewel (Account,Name,Type,[Index],Attribute,ItemSection,ItemType,ItemLevel,OptionIndexRank1,OptionLevelRank1) VALUES ('test','Hero',0,1,17,12,221,0,1,0)");
        Exec(connection, "INSERT INTO PentagramJewel (Account,Name,Type,[Index],Attribute,ItemSection,ItemType,ItemLevel,OptionIndexRank1,OptionLevelRank1) VALUES ('test','Hero',1,5,81,12,221,2,1,0)");
    }

    private static async Task<int> RunDs(string root, int port)
    {
        using var log = new DS.ServerLog(Path.Combine(root, "ds"));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await using var host = new DS.DataServerHost(new DS.DataServerOptions
        { ListenPort = port, CaptureOnly = false, UseControlIp = false }, log, new SqliteFactory(Path.Combine(root, "character.sqlite")));
        await host.RunAsync(cts.Token);
        return 0;
    }

    private static async Task<int> RunGs(string root, int dsPort, int gsPort)
    {
        using var log = new GS.ServerLog(Path.Combine(root, "gs"));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await using var host = new GS.GameServerHost(new GS.GameServerConfig
        {
            ServerName = "CrossServerRegression", ServerCode = 20, ServerPort = gsPort,
            DataServerAddress = "127.0.0.1", DataServerPort = dsPort,
            JoinServerPort = 0, EXDataServerPort = 0, ConnectServerPort = 0
        }, new GS.GameOptions { UseTransportCipher = false, ReconnectDelayMs = 100, CharacterSaveRetryIntervalMs = 100 }, log);
        Task run = host.RunAsync(cts.Token);
        GS.ClientSession? session = null;
        await Until(() => (session = host.ResolveSessionForSaveTest(GS.ClientListener.MinSessionSlot)) is not null, cts.Token);
        // Authentication is bootstrapped explicitly. The select, load, snapshot,
        // and save use production GS/DS paths over a real inter-process socket.
        session!.AccountId = "test"; session.Authenticated = true; session.State = GS.SessionState.LoggedIn;
        await Task.Delay(300, cts.Token);
        byte[] select = [0xC1, 12, 0xF3, 3, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
        host.OnClientFrameReceived(session, global::ClientCodeRemap.ToWireFrame(select));
        await Until(() => session.State == GS.SessionState.InGame && session.SaveSnapshot is not null, cts.Token);
        Check(session.Attributes!.RuudMoney == 123456, "actual DS Ruud -> GS attributes");
        var route = typeof(GS.GameServerHost).GetMethod("HandleExOuterReply", BindingFlags.NonPublic | BindingFlags.Instance)!;
        byte[] shop = EX.ExProtocol.BuildShopRegisterAnswer(new EX.ExProtocol.ShopRegisterRequest
            { Account = "test", Name = "Hero", Echo = (ushort)session.Id }, 1);
        Check((bool)route.Invoke(host, [shop])!, "EXDS Account=test routes to GS CharacterName=Hero");
        shop[5] = (byte)'z';
        Check(!(bool)route.Invoke(host, [shop])!, "a reused session index cannot bypass the shop account gate");
        for (int i = 0; i < Derived.Length; i++) session.Attributes.Derived[i] = Derived[i];
        Check(host.SaveCharacter(session, "cross-server-regression"), "actual GS save socket submission");
        File.WriteAllText(Path.Combine(root, "gs-saved"), "submitted");

        // ★ R243 pentagram 跨服用例（真 DS 在环）：GS 选角尾部 0x23/00 双查询 → 真 DS
        //   CPentagramSystemHandler 按 PentagramJewel SQL 行回帧 → GS 缓存回写 → 聚合 pass#8/#9 落桶。
        //   本块钉「SQL 列名组装 → 18B 记录 → GS 缓存 → 聚合」这条假 DS 台架证不了的接缝；
        //   聚合两张 XML 表与 ItemTable 是本地配置，按自检同法合成安装（保存/还原，不污染 save 面 ——
        //   save 已在上面提交过）。槽236 +255..259 的生产写者仍未接线（总账 G-43 开放项）⇒
        //   台架直接置数模拟「已装五芒星+两颗元素宝石」，与原生装好后的槽面同形。
        GS.PentagramOptionTable savedPentOptions = GS.PentagramOptionTable.Current;
        GS.PentagramJewelOptionTable savedJewelOptions = GS.PentagramJewelOptionTable.Current;
        GS.ItemTable savedItems = GS.ItemTable.Current;
        try
        {
            GS.PentagramOptionTable.Install(GS.PentagramOptionTable.Parse(
                "<PentagramOption><OptionList>" +
                "<Pentagram Type=\"12\" Index=\"200\" OptionNum1=\"1\" OptionNum2=\"2\" OptionNum3=\"0\" OptionNum4=\"0\" OptionNum5=\"0\" OptionNum6=\"0\" OptionNum7=\"0\"/>" +
                "</OptionList><OptionSetting>" +
                "<Errtel OptionNum=\"1\" Value=\"30\" Type1=\"0\" Rank1=\"1\" Level1=\"0\" Type2=\"1\" Rank2=\"1\" Level2=\"0\" Type3=\"-1\" Rank3=\"-1\" Level3=\"-1\" Type4=\"-1\" Rank4=\"-1\" Level4=\"-1\" Type5=\"-1\" Rank5=\"-1\" Level5=\"-1\"/>" +
                "<Errtel OptionNum=\"2\" Value=\"10\" Type1=\"0\" Rank1=\"5\" Level1=\"3\" Type2=\"-1\" Rank2=\"-1\" Level2=\"-1\" Type3=\"-1\" Rank3=\"-1\" Level3=\"-1\" Type4=\"-1\" Rank4=\"-1\" Level4=\"-1\" Type5=\"-1\" Rank5=\"-1\" Level5=\"-1\"/>" +
                "</OptionSetting></PentagramOption>"));
            GS.PentagramJewelOptionTable.Install(GS.PentagramJewelOptionTable.Parse(
                "<PentagramJewelOption>" +
                "<JewelInfo Index=\"0\" ItemIndex=\"6365\" RankNumber=\"1\" RankOption=\"1\" RankOptionRate=\"10000\" Value0=\"30\" Value1=\"33\" Value2=\"38\" Value3=\"45\" Value4=\"54\" Value5=\"65\" Value6=\"78\" Value7=\"93\" Value8=\"113\" Value9=\"138\" Value10=\"168\"/>" +
                "<JewelInfo Index=\"10\" ItemIndex=\"6365\" RankNumber=\"2\" RankOption=\"2\" RankOptionRate=\"2000\" Value0=\"226\" Value1=\"242\" Value2=\"258\" Value3=\"274\" Value4=\"290\" Value5=\"306\" Value6=\"337\" Value7=\"368\" Value8=\"399\" Value9=\"430\" Value10=\"461\"/>" +
                "</PentagramJewelOption>"));
            GS.ItemTable.Install(GS.ItemTable.Parse(
                "<ItemList><Section Index=\"12\">" +
                "<Item Index=\"200\" ItemGroup=\"25\" KindA=\"1\" KindB=\"1\" Level=\"1\" Width=\"1\" Height=\"1\" Durability=\"100\" Name=\"PentagramMain\"/>" +
                "<Item Index=\"221\" ItemGroup=\"25\" KindA=\"1\" KindB=\"1\" Level=\"1\" Width=\"1\" Height=\"1\" Durability=\"100\" Name=\"PentagramAlt\"/>" +
                "</Section></ItemList>"));

            // mode0 缓存槽 0/1 与 mode1 缓存槽 5 必须由真 DS 的 SQL 回帧覆盖（0xFF 哨兵被写穿）。
            await Until(() => session.PentagramJewelOptions0 is not null
                && session.PentagramJewelOptions0[0 * 18 + 1] == 0
                && session.PentagramJewelOptions0[1 * 18 + 1] == 1, cts.Token).ConfigureAwait(false);
            await Until(() => session.PentagramJewelOptions1 is not null
                && session.PentagramJewelOptions1[5 * 18 + 1] == 5, cts.Token).ConfigureAwait(false);

            // SQL 列组装逐字节核对：列名 stricmp → 18B 记录（Type/Index/Attribute/ItemSection/
            // ItemType u16/ItemLevel/OptIdx·Lvl R1..R5/Mastery；SQL 没插的列 = DEFAULT 255）。
            byte[] sqlRow0 = session.PentagramJewelOptions0.AsSpan(0, 18).ToArray();
            Check(sqlRow0[0] == 0 && sqlRow0[1] == 0 && sqlRow0[2] == 81 && sqlRow0[3] == 12
                && BinaryPrimitives.ReadUInt16LittleEndian(sqlRow0.AsSpan(4, 2)) == 221 && sqlRow0[6] == 3
                && sqlRow0[7] == 1 && sqlRow0[8] == 2 && sqlRow0[9] == 2 && sqlRow0[10] == 0
                && sqlRow0[11] == 255 && sqlRow0[16] == 255 && sqlRow0[17] == 255,
                "SQL PentagramJewel row0 must land as the exact 18B cache record");
            byte[] mode1Row = session.PentagramJewelOptions1.AsSpan(5 * 18, 18).ToArray();
            Check(mode1Row[0] == 1 && mode1Row[1] == 5 && mode1Row[2] == 81 && mode1Row[3] == 12,
                "SQL Type=1 row must reach the mode1 cache (per-account read leg)");

            // 装备面置数（生产写链未接，登记缺口）→ 重算 → 聚合桶断言。
            var go = host.ResolveUserObject(session)!;
            session.Inventory![236].ItemIndex = 6344;
            session.Inventory[236].EquipmentOccupiedFlag = 1;
            session.Inventory[236].SetByte(255, 0);
            session.Inventory[236].SetByte(256, 1);
            GS.CharacterRecalc.Recalculate(session.Attributes!, session.Inventory, go: go);
            int b2808 = 0, b2872 = 0;
            Check(GS.GameObjectStorage.TryGetI32(go, 2804, out int b2804) && b2804 == 40
                && GS.GameObjectStorage.TryGetI32(go, 2808, out b2808) && b2808 == 30,
                $"pass#8 over real-DS cache: option1 double-bucket 2804=30+10 / 2808=30 (got {b2804}/{b2808})");
            Check(GS.GameObjectStorage.TryGetI32(go, 2848, out int b2848) && b2848 == 68
                && GS.GameObjectStorage.TryGetI32(go, 2872, out b2872) && b2872 == 226,
                $"pass#9 over real-DS cache: 2848=38+30 / 2872=226 (got {b2848}/{b2872})");
        }
        finally
        {
            GS.PentagramOptionTable.Install(savedPentOptions);
            GS.PentagramJewelOptionTable.Install(savedJewelOptions);
            GS.ItemTable.Install(savedItems);
        }

        // Keep the live context until the parent has checked the database.
        await Until(() => File.Exists(Path.Combine(root, "finish")), cts.Token);
        cts.Cancel(); await run;
        return 0;
    }

    private static Process StartChild(string root, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        Process process = Process.Start(start)!;
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (process) File.AppendAllText(Path.Combine(root, args[0][2..] + "-process.log"), e.Data + "\n"); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (process) File.AppendAllText(Path.Combine(root, args[0][2..] + "-process.log"), e.Data + "\n"); };
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        return process;
    }

    private static async Task CheckRealProcesses(string evidence)
    {
        string root = Path.Combine(Path.GetTempPath(), "MuCrossServer-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(Path.Combine(evidence, "process-workspace.txt"), root);
        Directory.CreateDirectory(root); Seed(root);
        int dsPort = FreePort(), gsPort = FreePort();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using Process ds = StartChild(root, "--ds", root, dsPort.ToString());
        using Process gs = StartChild(root, "--gs", root, dsPort.ToString(), gsPort.ToString());
        try
        {
            using var client = new TcpClient();
            await Until(async () => { try { await client.ConnectAsync(IPAddress.Loopback, gsPort); return true; } catch (SocketException) { return false; } }, cts.Token);
            // Drain client downlinks; the server emits the complete select sequence.
            Task drain = Task.Run(async () => { byte[] bytes = new byte[32768]; try { while (await client.GetStream().ReadAsync(bytes, cts.Token) != 0) { } } catch (Exception) when (cts.IsCancellationRequested) { } });
            await Until(() => { Check(!gs.HasExited, "GS process remains alive; see gs-process.log"); return File.Exists(Path.Combine(root, "gs-saved")); }, cts.Token);
            using var database = (OdbcConnection)new SqliteFactory(Path.Combine(root, "character.sqlite")).Create();
            await Until(() =>
            {
                using var query = database.CreateCommand(); query.CommandText = "SELECT Life FROM Character";
                return Convert.ToSingle(query.ExecuteScalar()) == 300;
            }, cts.Token);

            using var command = database.CreateCommand();
            command.CommandText = "SELECT Life,MaxLife,Mana,MaxMana,BP,MaxBP,Shield,MaxShield,InventoryCoint,LastGateIndex FROM Character";
            using var reader = command.ExecuteReader(); Check(reader.Read(), "persisted character exists");
            for (int i = 0; i < 8; i++) Check(Convert.ToSingle(reader[i]) == Derived[i], $"SQL derived[{i}]={Derived[i]}");
            byte[] savedCoins = reader[8] is byte[] binary ? binary : Convert.FromHexString(((string)reader[8]).AsSpan(2, ((string)reader[8]).Length - 3));
            Check(savedCoins.AsSpan().SequenceEqual(Coins), "all 1673 coin bytes survive select -> GS -> save -> database");
            Check(Convert.ToInt32(reader[9]) == 305419896, "LastGate survives without corrupting coin tail");
            File.WriteAllText(Path.Combine(root, "finish"), "ok");
            await gs.WaitForExitAsync(cts.Token); Check(gs.ExitCode == 0, "GS child exit code");
            cts.Cancel(); try { await drain; } catch (IOException) { }
        }
        finally
        {
            cts.Cancel(); if (!gs.HasExited) gs.Kill(true); if (!ds.HasExited) ds.Kill(true);
            await Task.WhenAll(gs.WaitForExitAsync(), ds.WaitForExitAsync());
        }
    }

    private static async Task CheckPartyContract(string root)
    {
        using var log = new EX.ServerLog(Path.Combine(root, "ex"));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using var host = new EX.EXDataServerHost(new EX.EXDataServerOptions
        { ListenPort = 0, CaptureOnly = false, UseControlIp = false }, log, new EX.OfflineExDataRepository());
        Task run = host.RunAsync(cts.Token);
        using var client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, host.BoundPort, cts.Token);
        try
        {
            // The actual EXDS party table is seeded; the wire producer is the actual GS builder.
            var table = (EX.PartyTable)typeof(EX.EXDataServerHost).GetField("_parties", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(host)!;
            EX.PartyNode party = table.CreateOrGet("Hero");
            party.Serial = 0x11223344; party.Slots[0].ConnSlot = 0; party.Slots[0].State = 23000;
            // Independent native fixture: key@4, deliberately different value@8.
            // A GS+EXDS pair that both use the erroneous offset 8 must fail this case.
            byte[] nativeSync = new byte[144];
            nativeSync[0] = 0xC1; nativeSync[1] = 144; nativeSync[2] = 0xA4; nativeSync[3] = 0x12;
            BinaryPrimitives.WriteInt32LittleEndian(nativeSync.AsSpan(4), 0x11223344);
            BinaryPrimitives.WriteInt32LittleEndian(nativeSync.AsSpan(8), 0x55667788);
            await client.GetStream().WriteAsync(nativeSync, cts.Token);
            byte[] nativeAnswer = await ReadFrame(client.GetStream(), cts.Token);
            Check(BinaryPrimitives.ReadInt32LittleEndian(nativeAnswer.AsSpan(8)) == 0x11223344
                && BinaryPrimitives.ReadInt32LittleEndian(nativeAnswer.AsSpan(12)) == 0x55667788,
                "native literal sync keys on request[4], copies request[8] to answer[12]");
            byte[] snapshot = new byte[216]; for (int i = 36; i < 216; i++) snapshot[i] = (byte)i;
            byte[] frame = GS.ExDataServerOuterProtocol.BuildPartySync((uint)party.Serial, snapshot);
            await client.GetStream().WriteAsync(frame, cts.Token);
            byte[] answer = await ReadFrame(client.GetStream(), cts.Token);
            Check(answer[2] == 0xA4 && answer[3] == 0x12 && BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(8, 4)) == party.Serial,
                "actual GS builder reaches actual EXDS serial lookup");
            Check(host.UnknownPartySyncs == 0, "valid sync is not silently rejected");
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), -1);
            await client.GetStream().WriteAsync(frame, cts.Token);
            await Until(() => host.UnknownPartySyncs == 1, cts.Token);
            bool rejected = false; try { GS.ExDataServerOuterProtocol.BuildPartySync(1, []); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "no zero-filled sync when member snapshot is absent");
        }
        finally { cts.Cancel(); await run; }
    }

    private static async Task CheckConnectLink(string root)
    {
        var js = new TcpListener(IPAddress.Loopback, 0); js.Start(); int jsPort = ((IPEndPoint)js.LocalEndpoint).Port;
        string list = Path.Combine(root, "ServerList.dat"); File.WriteAllText(list, "20 0 \"GS\" \"127.0.0.1\" 55901 \"SHOW\"\nend\n");
        using var log = new CS.ServerLog(Path.Combine(root, "cs"));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        int udpPort = FreePort();
        using var host = new CS.ConnectServerHost(new CS.ConnectServerOptions { ConnectServerPortTcp = FreePort(), ConnectServerPortUdp = udpPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = jsPort, ServerListPath = list }, log);
        Task run = host.RunAsync(cts.Token);
        try
        {
            using var peer = await js.AcceptTcpClientAsync(cts.Token);
            await Until(() => host.JoinLinkConnected, cts.Token);
            using var udp = new UdpClient();
            await udp.SendAsync(new byte[] { 0xC1, 8, 2, 0, 0, 0, 0, 0 }, new IPEndPoint(IPAddress.Loopback, udpPort), cts.Token);
            await udp.SendAsync(new byte[] { 0xC1, 16, 1, 0, 20, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, new IPEndPoint(IPAddress.Loopback, udpPort), cts.Token);
            await Until(() => host.VisibleServers.Count == 1, cts.Token);
            using (var launcher = new TcpClient())
            {
                await launcher.ConnectAsync(IPAddress.Loopback, host.Options.ConnectServerPortTcp, cts.Token);
                byte[] hello = new byte[4]; await launcher.GetStream().ReadExactlyAsync(hello, cts.Token);
                string hwid = string.Join('-', Enumerable.Repeat("1234ABCD", 8));
                byte[] hardware = new byte[78]; hardware[0] = 0xC1; hardware[1] = 78; hardware[2] = 1; hardware[3] = 0xFF;
                byte[] key = [0xFD, 0x48, 0xFF];
                for (int i = 0; i < 74; i++) hardware[4 + i] = (byte)((i < hwid.Length ? hwid[i] : 0) ^ key[i % 3]);
                await launcher.GetStream().WriteAsync(hardware, cts.Token);
                byte[] report = await ReadFrame(peer.GetStream(), cts.Token);
                Check(report.Length == 93 && report[2] == 0x50
                    && System.Text.Encoding.ASCII.GetString(report, 19, hwid.Length) == hwid,
                    "CS HWID handshake produces a real 93-byte JS service report");
            }
            js.Stop(); peer.Dispose(); await Until(() => !host.JoinLinkConnected, cts.Token);
            Check(host.VisibleServers.Count == 0, "fresh UDP heartbeat cannot bypass a disconnected JS TCP link");
            js = new TcpListener(IPAddress.Loopback, jsPort); js.Start();
            using var reconnected = await js.AcceptTcpClientAsync(cts.Token);
            await Until(() => host.VisibleServers.Count == 1, cts.Token);
        }
        finally { cts.Cancel(); js.Stop(); await run; }
    }

    private static async Task<byte[]> ReadFrame(NetworkStream stream, CancellationToken token)
    {
        byte[] header = new byte[2]; await stream.ReadExactlyAsync(header, token);
        int length = header[1]; byte[] frame = new byte[length]; header.CopyTo(frame, 0);
        await stream.ReadExactlyAsync(frame.AsMemory(2), token); return frame;
    }
    private static async Task CheckSaveOutbox(string root)
    {
        string directory = Path.Combine(root, "outbox-" + Guid.NewGuid().ToString("N"));
        var options = new GS.GameOptions { PendingSaveDirectory = directory, PendingSaveMemoryLimit = 1, PendingSaveTtlMs = 1000 };
        using var log = new GS.ServerLog(Path.Combine(root, "outbox-log"));
        MethodInfo retain = typeof(GS.GameServerHost).GetMethod("RetainFailedCharacterSave", BindingFlags.NonPublic | BindingFlags.Instance)!;
        MethodInfo flush = typeof(GS.GameServerHost).GetMethod("FlushPendingCharacterSaves", BindingFlags.NonPublic | BindingFlags.Instance)!;
        byte[] frame = new byte[CharacterWireLayout.SaveLength]; frame[8] = 0x30;
        await using (var first = new GS.GameServerHost(new GS.GameServerConfig { ServerCode = 20 }, options, log))
        {
            retain.Invoke(first, [("test", "A"), frame]); retain.Invoke(first, [("test", "B"), frame]);
            Check(first.PendingCharacterSaveCount == 1, "failed save cache stays within configured memory cap");
            Check(Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories).Length == 2, "overflow saves remain durable");
        }
        await using var recovered = new GS.GameServerHost(new GS.GameServerConfig { ServerCode = 20 }, options, log);
        flush.Invoke(recovered, null);
        Check(recovered.PendingCharacterSaveCount == 0 && Directory.GetFiles(directory, "*.expired", SearchOption.AllDirectories).Length == 2,
            "previous-process saves survive but cannot replay over another GS's newer character");
        retain.Invoke(recovered, [("test", "A"), frame]);
        retain.Invoke(recovered, [("test", "B"), frame]);
        foreach (string path in Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories))
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            json["CreatedUtc"] = DateTime.UtcNow.AddHours(-1); File.WriteAllText(path, json.ToJsonString());
        }
        flush.Invoke(recovered, null);
        Check(recovered.PendingCharacterSaveCount == 0 && Directory.GetFiles(directory, "*.expired", SearchOption.AllDirectories).Length == 2,
            "TTL quarantines old images without discarding the only copy");
        var select = typeof(GS.GameServerHost).GetMethod("FlushBeforeCharacterSelect", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Check(!(bool)select.Invoke(recovered, ["test", "A"])!, "quarantined image blocks stale character selection");
    }

    private static async Task CheckSendOwnership()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        using var readClient = new TcpClient();
        await readClient.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var writeClient = await listener.AcceptTcpClientAsync(); listener.Stop();
        var connection = new DS.ServerConnection(0, writeClient);
        byte[] source = Enumerable.Repeat((byte)0xAC, 34).ToArray();
        // 调用方自钉与实参相同的一对（[6]=sub、[8]=head）：2026-10-30 起 SendFrameAsDevsAsync
        // 会把覆盖前的 [6]/[8] 与实参对撞（VerifyFrame 防「手工钉头被实参覆盖」），0xAC 满填
        // 会被判「钉被覆盖」⇒ 钉完再取 before，34 字节变异检测覆盖不变。
        source[6] = 0x00; source[8] = 0xE0;
        byte[] before = source.ToArray();
        await connection.SendFrameAsDevsAsync(source, 0xE0, 0, CancellationToken.None, 0x31);
        byte[] wire = new byte[34]; await readClient.GetStream().ReadExactlyAsync(wire);
        Check(source.AsSpan().SequenceEqual(before), "DS send owns its buffer and never mutates a shared broadcast input");
        Check(wire[7] == 0x31 && wire[8] == 0xE0, "DS send still encodes the requested tag");
    }

    private static async Task CheckGuildContract(string root)
    {
        var registry = new MuServer.JoinServer.ServerRegistry(2);
        Check(registry.TryRegister(0, 0, 55901, "GS", 20, out var server, "192.0.2.10")
            && server!.IpAddress == "192.0.2.10" && server.Port == 55901,
            "JS registration records remote IP and advertised service port without requiring 0x50");
        using var log = new GS.ServerLog(Path.Combine(root, "guild-log"));
        await using var host = new GS.GameServerHost(new GS.GameServerConfig(), new GS.GameOptions
            { PendingSaveDirectory = Path.Combine(root, "guild-outbox") }, log);
        var guild = new DS.Handlers.GuildRecord { Number = 101, Name = "Guild123", Master = "Master" };
        byte[] snapshot = DS.Handlers.GuildFrames.BuildGuildSnapshotFrame(guild, "",
            [("Master", (byte)128, (ushort)300)]);
        host.OnDataServerFrame("DataServer", snapshot);
        Check(host.Guilds.Enabled && host.Guilds.TryGetGuildByNumber(101, out _), "real DS snapshot enables GS projection");
        host.Guilds.TryGetGuildByNumber(101, out var projected);
        Check(projected.MemberServerCodes["Master"] == 300, "full u16 member server code retained");
        byte[] add = GS.GuildDataServerProtocol.BuildMemberAddRequest(23001, "Guild123", "Applicant");
        Check(add[7] == 0x32 && add[8] == 0xE0 && BinaryPrimitives.ReadUInt16BigEndian(add.AsSpan(30, 2)) == 23001,
            "GS member-add builder uses real DS request geometry");
        host.OnDataServerFrame("DataServer", DS.Handlers.GuildFrames.BuildAddMemberFrame(add, 1, 301));
        Check(projected.Members.Contains("Applicant") && projected.MemberServerCodes["Applicant"] == 301,
            "real DS add result reaches GS member projection");
        host.OnDataServerFrame("DataServer", DS.Handlers.GuildFrames.BuildAddMemberFrame(
            GS.GuildDataServerProtocol.BuildMemberAddRequest(23001, "Guild123", "Rejected"), 4, 301));
        Check(!projected.Members.Contains("Rejected"), "failed member-add never creates local membership");
        byte[] delete = new byte[32];
        System.Text.Encoding.ASCII.GetBytes("Guild123").CopyTo(delete, 12);
        System.Text.Encoding.ASCII.GetBytes("Applicant").CopyTo(delete, 21);
        host.OnDataServerFrame("DataServer", DS.Handlers.GuildFrames.BuildDeleteMemberFrame(delete, 1));
        Check(!projected.Members.Contains("Applicant"), "real DS member-delete reaches GS");
        host.Guilds.BindPlayer(23000, 101);
        host.OnDataServerFrame("DataServer", DS.Handlers.GuildFrames.BuildDeleteFrame(delete, 1));
        Check(!host.Guilds.TryGetGuildByNumber(101, out _) && !host.Guilds.TryGetBinding(23000, out _),
            "DS disband removes GS guild and stale bindings");
        Check(host.UnhandledDataReplies == 0, "guild 31/32/33 replies do not fall through unhandled");
    }

    private static async Task CheckRequestDiscipline(string root)
    {
        // 12s 原是 GS 秒级启动时代的预算；GS 现在启动要串行加载 81 个 Lua 计算模块
        // （本机实测 ~12s，叠加同机真实服务时更紧）⇒ 预算改为 90s。场景断言本身是
        // CharacterRequestTimeoutMs=200 的请求纪律，与宿主启动速度无关，放宽不弱化任何断言。
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var dsLog = new DS.ServerLog(Path.Combine(root, "timeout-ds"));
        await using var ds = new DS.DataServerHost(new DS.DataServerOptions
            { ListenPort = 0, CaptureOnly = true, UseControlIp = false }, dsLog);
        Task dsRun = ds.RunAsync(cts.Token);
        using var gsLog = new GS.ServerLog(Path.Combine(root, "timeout-gs"));
        int port = FreePort();
        await using var gs = new GS.GameServerHost(new GS.GameServerConfig
        { ServerPort = port, DataServerPort = ds.BoundPort, JoinServerPort = 1, EXDataServerPort = 1, ConnectServerPort = 0 },
            new GS.GameOptions { UseTransportCipher = false, ReconnectDelayMs = 100, CharacterRequestTimeoutMs = 200,
                CharacterSaveRetryIntervalMs = 50, PendingSaveDirectory = Path.Combine(root, "timeout-outbox") }, gsLog);
        Task gsRun = gs.RunAsync(cts.Token);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            GS.ClientSession? session = null;
            await Until(() => (session = gs.ResolveSessionForSaveTest(GS.ClientListener.MinSessionSlot)) is not null, cts.Token);
            var links = (System.Collections.Concurrent.ConcurrentDictionary<string, GS.UpstreamConnection>)typeof(GS.GameServerHost)
                .GetField("_upstreams", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(gs)!;
            await Until(() => links.TryGetValue("DataServer", out var link) && link.Connected, cts.Token);
            session!.AccountId = "timeout"; session.Authenticated = true; session.State = GS.SessionState.LoggedIn;
            gs.OnClientFrameReceived(session, global::ClientCodeRemap.ToWireFrame(new byte[] { 0xC1, 4, 0xF3, 0 }));
            await Until(() => session.IsClosing, cts.Token);
            Check(session.IsClosing, "a real DS which receives but never answers cannot strand character selection");
            using var second = new TcpClient(); await second.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            GS.ClientSession? login = null;
            await Until(() =>
            {
                login = gs.SessionIdsForLinkTest().Select(gs.ResolveSessionForLinkTest).FirstOrDefault(s => s is not null && !ReferenceEquals(s, session));
                return login is not null;
            }, cts.Token);
            byte[] frame = new byte[60]; frame[0] = 0xC1; frame[1] = 60; frame[2] = 0x4D; frame[3] = 3;
            byte[] key = [0xFC, 0xCF, 0xAB];
            for (int i = 0; i < 10; i++) { frame[4 + i] = key[i % 3]; frame[14 + i] = key[i % 3]; }
            frame[4] ^= (byte)'x';
            gs.OnClientFrameReceived(login!, frame);
            await Until(() => login!.IsClosing, cts.Token);
            Check(login!.IsClosing, "JoinServer unavailable closes the login session");
        }
        finally { cts.Cancel(); await Task.WhenAll(gsRun, dsRun); }
    }
    private static int FreePort() { var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port; }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static Task Until(Func<bool> condition, CancellationToken token) => Until(() => Task.FromResult(condition()), token);
    private static async Task Until(Func<Task<bool>> condition, CancellationToken token) { while (!await condition()) await Task.Delay(25, token); }
}
