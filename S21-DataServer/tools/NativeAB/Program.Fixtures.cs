using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Text.Json;

internal static partial class Program
{
    private static int _originalPid;
    private static async Task VerifyNativeSqlBinding(NativeCase item, string side, CancellationToken ct)
    {
        if (side != "original" || item.Head is 0x17 or 0xE0) return;
        // Native workers may create their SQL connection only after GS registration.
        using var master = Open("master");
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (started.Elapsed < TimeSpan.FromSeconds(3))
        {
            int bound = Convert.ToInt32(await Scalar(master,
                $"SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE host_process_id={_originalPid} AND login_name={Sql(NativeUser)} AND database_id=DB_ID({Sql(Database)})", ct));
            if (bound > 0) return;
            await Task.Delay(100, ct);
        }
        throw new InvalidOperationException("Original scratch SQL binding is not verified.");
    }

    private static async Task VerifySqlFixtures(IReadOnlyList<NativeCase> cases)
    {
        foreach (var item in cases)
        {
            foreach (string side in new[] { "original", "rewrite" })
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    string evidence = Path.Combine(Output, item.Id, side); Directory.CreateDirectory(evidence);
                    await PrepareCase(item, evidence, timeout.Token);
                    Results.Add(new { name = item.Id, side, phase = "fixture-test", passed = true });
                    Console.WriteLine($"FIXTURE MATCH {item.Id}/{side}");
                }
                catch (Exception error)
                {
                    string? codes = error is OdbcException odbc
                        ? string.Join(",", odbc.Errors.Cast<OdbcError>().Select(e => e.SQLState + "/" + e.NativeError)) : null;
                    Results.Add(new { name = item.Id, side, phase = "fixture-test", passed = false, errorType = error.GetType().Name, providerCodes = codes });
                    Console.WriteLine($"FIXTURE FAIL {item.Id}/{side} {error.GetType().Name} {codes}");
                }
                await SaveResults();
            }
        }
    }

    private static string CaseDatabase(string side) => side switch
    {
        "original" => Database,
        "rewrite" => RewriteDatabase,
        _ => throw new ArgumentException("Unknown fixture side.")
    };

    // These mutations are legal only in the newly restored MuDsAB_<guid> scratch database.
    private static async Task PrepareCase(NativeCase item, string evidence, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string targetDatabase = CaseDatabase(Path.GetFileName(evidence));
        if (!System.Text.RegularExpressions.Regex.IsMatch(targetDatabase, "^MuDsAB_[0-9a-f]{16}$"))
            throw new InvalidOperationException("Scratch fixture database name guard failed.");
        using var db = Open(targetDatabase);
        if (!string.Equals(Convert.ToString(await Scalar(db, "SELECT DB_NAME()", ct)), targetDatabase, StringComparison.Ordinal))
            throw new InvalidOperationException("Fixture connection points outside the scratch database.");
        string sql = BuildFixtureSql(item);
        await File.WriteAllTextAsync(Path.Combine(evidence, "fixture.sql"), FixtureSchemaRepair + "\nGO\n" + sql, ct);
        // A separate batch is required: INSERT column binding must happen after a prior missing-Class fixture is restored.
        await Execute(db, FixtureSchemaRepair, ct);
        // 0x7C 的夹具表要先留个话：发行备份里有这张表 ⇒ 对拍打在原厂 schema 上；没有 ⇒ 靠下面的
        // 夹具补建，两侧同表同列仍可比较，但账面必须写「非原厂 DDL」。计数在修复之后、夹具之前取。
        object? tableBefore = item.Id.StartsWith("7c-", StringComparison.Ordinal)
            ? await Scalar(db, "SELECT COUNT(*) FROM sys.tables WHERE name='PersonalShopRenewalList'", ct)
            : item.Id.StartsWith("11-04-", StringComparison.Ordinal) || item.Id.StartsWith("11-30-", StringComparison.Ordinal)
                ? await Scalar(db, "SELECT COUNT(*) FROM sys.tables WHERE name='Gens_Reward'", ct)
                : item.Id.StartsWith("ee-", StringComparison.Ordinal)
                    ? await Scalar(db, BloodCastleProbe, ct)     // ★ `T_MU2003_EVENT` 在不在 + 发行备份里到底有没有 `T_BLOOD_CASTLE`（0xEE/06 抬不抬的前置问题）
                    : item.Id.StartsWith("ec-", StringComparison.Ordinal)
                        ? await Scalar(db, EntryColumnProbe, ct)     // ★ 记的是 `Entry%` **列数**（7 还是 8）
                        : item.Id.StartsWith("75-", StringComparison.Ordinal)
                            ? await Scalar(db, "SELECT COUNT(*) FROM sys.tables WHERE name='ArtifactSystem'", ct)
                            : item.Id.StartsWith("18-34-", StringComparison.Ordinal)
                                ? await Scalar(db, "SELECT COUNT(*) FROM sys.tables WHERE name='CashShopPeriodicItem'", ct)
                                : item.Id.StartsWith("27-02-", StringComparison.Ordinal)
                                    ? await Scalar(db, "SELECT COUNT(*) FROM sys.tables WHERE name='MuunPeriodItem'", ct)
                                    : item.Id.StartsWith("80-", StringComparison.Ordinal) || item.Id.StartsWith("81-", StringComparison.Ordinal)
                                        || item.Id.StartsWith("82-", StringComparison.Ordinal)
                                            ? await Scalar(db, SiegeProbe, ct)   // ★ 两张攻城表 + 两支 SP 在不在
                                            : item.Id.StartsWith("0f-03-", StringComparison.Ordinal)
                                                ? await Scalar(db, RenamePointsProbe, ct)   // ★ 币表/币列/改名 SP 三件齐不齐
                                                : null;
        // `ee-06-missing` 的前提是「本轮库里确实没有 `T_BLOOD_CASTLE`」。同族的 `ee-06-norow`/`ee-06-row`
        // 带建表守卫，会把这张表造进同一个库 ⇒ 这条前提必须**当场断言**，不能靠目录顺序碰运气
        // （前提塌了，这一支就在静默测另一件事 —— 台架里「假绿」最常见的一类成因）。
        if (item.Id == "ee-06-missing" && tableBefore is string bloodProbe
            && bloodProbe.EndsWith("BLOOD=1", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "ee-06-missing: T_BLOOD_CASTLE already exists in this round's database, so the no-table leg is not testing what it claims.");
        await Execute(db, sql, ct);
        object? verification = item.State is not null ? await item.State(item, db, ct)
            : item.Id.StartsWith("77-", StringComparison.Ordinal) && item.Id != "77-08-failure"
                ? await Scalar(db, "SELECT COUNT(*) FROM dbo.T_LabyrinthLeague WHERE LeagueType=0 AND LeagueGroup=1", ct)
                : item.Id.StartsWith("e9-", StringComparison.Ordinal) && item.Id != "e9-00-failure"
                    ? await Scalar(db, "SELECT COUNT(*) FROM dbo.BlockChat WHERE CharacterIndex=9270027", ct)
                    : item.Id == "18-07" ? await Scalar(db, "SELECT WCoinP FROM dbo.CashShopData WHERE AccountID='DSAB27'", ct)
                    : null;
        await File.WriteAllTextAsync(Path.Combine(evidence, "fixture.json"), JsonSerializer.Serialize(new { item.Id, database = targetDatabase, tableBefore, verification }, JsonOptions), ct);
        // 前置态由用例自己声明（旧代码在这里硬接 DeleteState 的形状，是「删角专用」的第二处接线）。
        if (item.State is not null && !item.Initial!(item, verification))
            throw new InvalidOperationException($"Fixture initial state verification failed for {item.Id}.");
        if (item.Id.StartsWith("77-", StringComparison.Ordinal) && item.Id != "77-08-failure"
            && Convert.ToInt32(verification) != (item.Id == "77-08-five" ? 5 : 2)
            || item.Id == "18-07" && Convert.ToInt32(verification) != 7654321
            || item.Id.StartsWith("e9-", StringComparison.Ordinal) && item.Id != "e9-00-failure" && Convert.ToInt32(verification) != int.Parse(item.Id.Split('-')[2]))
            throw new InvalidOperationException("Fixture row verification failed.");
    }

    private const string FixtureSchemaRepair = "SET NOCOUNT ON; SET XACT_ABORT ON;\n" +
            "IF OBJECT_ID('dbo.NativeAB_MissingLeague') IS NOT NULL EXEC sp_rename 'dbo.NativeAB_MissingLeague','T_LabyrinthLeague';\n" +
            "IF OBJECT_ID('dbo.NativeAB_MissingBlockChat') IS NOT NULL EXEC sp_rename 'dbo.NativeAB_MissingBlockChat','BlockChat';\n" +
            "IF OBJECT_ID('dbo.NativeAB_MissingEventInventory') IS NOT NULL EXEC sp_rename 'dbo.NativeAB_MissingEventInventory','EventInventory';\n" +
            "IF OBJECT_ID('dbo.NativeAB_MissingWarehouse') IS NOT NULL EXEC sp_rename 'dbo.NativeAB_MissingWarehouse','warehouse';\n" +
            "IF COL_LENGTH('dbo.T_LabyrinthLeague','NativeAB_Class') IS NOT NULL EXEC sp_rename 'dbo.T_LabyrinthLeague.NativeAB_Class','Class','COLUMN';\n";

    private static string BuildFixtureSql(NativeCase item)
    {
        string sql = "SET NOCOUNT ON; SET XACT_ABORT ON;\n";
        if (item.Id == "05-00")
        {
            string blob = Convert.ToHexString(Enumerable.Range(0, 6000).Select(i => (byte)(i * 7)).ToArray());
            sql += "DELETE FROM dbo.warehouse WHERE AccountID='DSAB27';\n" +
                "INSERT INTO dbo.warehouse(AccountID,Items,Money,EndUseDate,DbVersion,pw,AccountIndex) " +
                $"VALUES('DSAB27',0x{blob},123456,'2026-10-29',3,4321,9270027);\n";
        }
        else if (item.Id == "18-07")
            sql += "DELETE FROM dbo.CashShopData WHERE AccountID='DSAB27'; INSERT INTO dbo.CashShopData(AccountID,WCoinP) VALUES('DSAB27',7654321);\n";
        else if (item.Id == "0c-00")
            sql += "DELETE FROM dbo.QuestKillCount WHERE CharacterIndex=9270027;\n";
        // 10-52/10-54（2026-11-04 新增，钉总账 D-08 的原版对拍档）：
        //   原版 `sub_140061560`(0x52) 与 `sub_140061870`(0x54) 都是 `SELECT * FROM PlayTimeEvent
        //   WHERE CharacterIndex=%I64d`，且**发帧腿在 exec 判定之外** ⇒ 有行/无行/库坏三条都必须回帧。
        //   发行备份里没有这张表 ⇒ 按原版按列名取数的形状最小重建（列名必须逐字相同：
        //   原版是 SQLGetCol(列名) 而非序号，缺列走各自的哨兵）。
        else if (item.Id is "10-52-row" or "10-54-claim")
        {
            sql += "IF OBJECT_ID('dbo.PlayTimeEvent','U') IS NULL CREATE TABLE dbo.PlayTimeEvent(" +
                   "CharacterIndex bigint NOT NULL PRIMARY KEY, roundPlay int NULL, roundComplete int NULL," +
                   "accumulateTime bigint NULL, rewardState int NULL);\n" +
                   "DELETE FROM dbo.PlayTimeEvent WHERE CharacterIndex=9270027;\n" +
                   "INSERT INTO dbo.PlayTimeEvent(CharacterIndex,roundPlay,roundComplete,accumulateTime,rewardState)" +
                   " VALUES(9270027,3,1,7,1);\n";
            if (item.Id == "10-52-row")
                sql += "DELETE FROM dbo.PlayTimeEvent WHERE CharacterIndex=9270028;\n";
        }
        else if (item.Id.StartsWith("77-", StringComparison.Ordinal))
        {
            sql += "DELETE FROM dbo.T_LabyrinthLeague; DELETE FROM dbo.T_LabyrinthLeagueState;\n" +
                "INSERT INTO dbo.T_LabyrinthLeague(Account,Name,Class,LeagueType,LeagueGroup,LeagueScore,LastPlayDate,CharacterIndex) " +
                "VALUES('DSAB27','Alice',2,0,1,900,'2026-10-29',9270027),('DSAB27','Bob',1,0,1,800,'2026-10-29',9270028);\n" +
                $"INSERT INTO dbo.T_LabyrinthLeagueState(LeagueElement) VALUES({(item.Id == "77-08-negative" ? -2 : 7)});\n";
            // 77-08-five：把排行填到 TOP 5 上限 —— 专门用来测「行首标记到底是按行数还是常量」，
            // 以及未使用行的字段到底是谁写的（2026-11-01 两行/零行两支里行首都是 F9/F9/F9/FF/FF，
            // 分界与行数无关 ⇒ 必须有一个第三样本才能定规则）。
            if (item.Id == "77-08-five")
                sql += "INSERT INTO dbo.T_LabyrinthLeague(Account,Name,Class,LeagueType,LeagueGroup,LeagueScore,LastPlayDate,CharacterIndex) " +
                    "VALUES('DSAB27','Carol',3,0,1,700,'2026-10-29',9270029)," +
                    "('DSAB27','Dave',4,0,1,600,'2026-10-29',9270030)," +
                    "('DSAB27','Eve',5,0,1,500,'2026-10-29',9270031);\n";
            if (item.Id == "77-08-missing-class") sql += "EXEC sp_rename 'dbo.T_LabyrinthLeague.Class','NativeAB_Class','COLUMN';\n";
            if (item.Id == "77-08-failure") sql += "EXEC sp_rename 'dbo.T_LabyrinthLeague','NativeAB_MissingLeague';\n";
        }
        else if (item.Id.StartsWith("e9-", StringComparison.Ordinal))
        {
            sql += "DELETE FROM dbo.BlockChat WHERE CharacterIndex=9270027;\n";
            if (item.Id == "e9-00-failure") sql += "EXEC sp_rename 'dbo.BlockChat','NativeAB_MissingBlockChat';\n";
            else
                for (int i = 0; i < int.Parse(item.Id.Split('-')[2]); i++)
                    sql += $"INSERT INTO dbo.BlockChat(Name,BlockIndex,BlockName,CharacterIndex) VALUES('ABDelAA',{i},'Blocked{i}',9270027);\n";
        }
        else if (item.Id == "22-00")
            // 777001 走「有行」支（dur=42），777002 走「无行 ⇒ INSERT(serial,0) 且 dur=0」支。
            // 两侧都在准备阶段清空整表，所以任一侧执行时 INSERT 上去的行不会成为另一侧的输入。
            sql += "DELETE FROM dbo.LuckyItem;\n" +
                "INSERT INTO dbo.LuckyItem (ItemSerial,DurabilitySmall) VALUES (777001,42);\n";
        else if (item.Id == "07-00")
            // 只是把两侧状态归一：清空计数表与宠物补行候选。
            // ⚠ 不要把 ItemCount 当成「可钉死的号基数」—— 2026-10-30 实测：钉成 700000 后两侧仍都回 1，
            //   说明备份恢复库里的 WZ_GetItemSerial 不读这一列（与线上 MuOnline 那份不同实现）。
            sql += "DELETE FROM dbo.GameServerInfo;\n" +
                "INSERT INTO dbo.GameServerInfo(Number,ItemCount,ZenCount,AceItemCount) VALUES(1,700000,0,0);\n" +
                "IF OBJECT_ID('dbo.ItemDropLimit','U') IS NOT NULL DELETE FROM dbo.ItemDropLimit;\n" +
                "IF OBJECT_ID('dbo.T_PetItem_Info','U') IS NOT NULL DELETE FROM dbo.T_PetItem_Info WHERE ItemSerial BETWEEN 700001 AND 700010;\n";
        else if (item.Id.StartsWith("4b-", StringComparison.Ordinal))
        {
            // AccountCharacter.AccountIndex 是 IDENTITY ⇒ 必须开 IDENTITY_INSERT 才能钉死 9270027。
            // 快照只比 result 与帧形，不需要真物品：Inventory 给全零 blob ⇒ 239 格 code 全 0，一条记录都不发。
            //   4b-no-row        连 AccountCharacter 都不建 ⇒ 首条 SELECT 无行 ⇒ result=1
            //   4b-char-missing  有账号行、无 Character 行 ⇒ builder1 查无此行 ⇒ result=2
            //   4b-ghost-tables  账号/角色都在，只把 EventInventory 与 warehouse 改名
            //                    ⇒ 2026-10-30 实测两侧都 result=0（原版 builder 吞 SQL 错误、照发成功帧）
            sql += "DELETE FROM dbo.AccountCharacter WHERE Id='DSAB27' OR AccountIndex=9270027;\n" +
                "DELETE FROM dbo.Character WHERE CharacterIndex=9270027 OR Name='ABSnapAA';\n";
            if (item.Id != "4b-no-row")
            {
                sql += "SET IDENTITY_INSERT dbo.AccountCharacter ON;\n" +
                    "INSERT INTO dbo.AccountCharacter(AccountIndex,Id,ExtClass,ExtWarehouse," +
                    string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
                    string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) + ") " +
                    "VALUES(9270027,'DSAB27',0,0,'ABSnapAA'," + string.Join(',', Enumerable.Repeat("''", 9)) + "," +
                    "9270027," + string.Join(',', Enumerable.Repeat("-1", 9)) + ");\n" +
                    "SET IDENTITY_INSERT dbo.AccountCharacter OFF;\n";
                if (item.Id == "4b-ghost-tables")
                    sql += "SET IDENTITY_INSERT dbo.Character ON;\n" +
                        "INSERT INTO dbo.Character(AccountID,Name,CharacterIndex,FruitAddPoint,FruitSubPoint,ResetCount," +
                        "MasterResetCount,ExtInventory,LastGateIndex,GiantMountType,GiantMountStatus,Inventory) " +
                        $"VALUES('DSAB27','ABSnapAA',9270027,0,0,0,0,0,0,0,0,0x{new string('0', 239 * 25 * 2)});\n" +
                        "SET IDENTITY_INSERT dbo.Character OFF;\n" +
                        "EXEC sp_rename 'dbo.EventInventory','NativeAB_MissingEventInventory';\n" +
                        "EXEC sp_rename 'dbo.warehouse','NativeAB_MissingWarehouse';\n";
            }
        }
        else if (item.Id == "01-empty")
        {
            // 列表支的「零记录」配套：账号行在、十个 GameID 全空、索引全 -1 ⇒ 原版与重写版都应只发 48B 头。
            // ⚠ 必须保留 AccountCharacter 这一行：`0x01` 的第一步是「无行就补行」，删掉整行会先触发 INSERT，
            //   量到的就不是「零记录」而是「补行后零记录」了（两支都会补，但补出来的 AccountIndex 由 IDENTITY 给，
            //   帧里 [24..31] 是请求回显、不受影响，可是 GameID1 会落上账号名 ⇒ 与 04/01-one 的读法串味）。
            sql += $"DELETE FROM dbo.AccountCharacter WHERE Id={Sql(FixtureAccount)} OR AccountIndex={SelectCharacterIndex};\n" +
                $"DELETE FROM dbo.Character WHERE CharacterIndex={SelectCharacterIndex} OR Name={Sql(SelectCharacter)};\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter ON;\n" +
                "INSERT INTO dbo.AccountCharacter(AccountIndex,Id,ExtClass,ExtWarehouse,GameIDC," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) + ") " +
                $"VALUES({SelectCharacterIndex},{Sql(FixtureAccount)},0,0,''," +
                string.Join(',', Enumerable.Repeat("''", 10)) + "," + string.Join(',', Enumerable.Repeat("-1", 10)) + ");\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter OFF;\n";
        }
        else if (item.Id.StartsWith("30-", StringComparison.Ordinal) || item.Id.StartsWith("31-", StringComparison.Ordinal))
        {
            // `0x30` 存档写腿（原版 `sub_1400239D0`，无回包）⇒ 判据只能落在**落库终态**上。
            // 前置行的每一列都与请求携带的新值不同 ⇒ 「没写」「写错列」「写错偏移」都过不去。
            sql += $"DELETE FROM dbo.Character WHERE Name={Sql(SaveCharacter)} OR CharacterIndex={SaveCharacterIndex};\n" +
                $"DELETE FROM dbo.AccountCharacter WHERE Id={Sql(FixtureAccount)};\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter ON;\n" +
                "INSERT INTO dbo.AccountCharacter(AccountIndex,Id,ExtClass,ExtWarehouse," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) + ") " +
                $"VALUES({SaveCharacterIndex},{Sql(FixtureAccount)},0,{SaveSeeded.ExtWarehouse}," +
                string.Join(',', Enumerable.Repeat("''", 10)) + "," + string.Join(',', Enumerable.Repeat("-1", 10)) + ");\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter OFF;\n" +
                "SET IDENTITY_INSERT dbo.Character ON;\n" +
                "INSERT INTO dbo.Character(AccountID,Name,CharacterIndex,cLevel,Class,LevelUpPoint,Experience," +
                "Money,Strength,Dexterity,Vitality,Energy,Leadership,MapNumber,PkLevel,ExtInventory,LastGateIndex," +
                "GiantMountType,GiantMountStatus,FruitAddPoint,FruitSubPoint,ResetCount,MasterResetCount,Inventory) " +
                $"VALUES({Sql(FixtureAccount)},{Sql(SaveCharacter)},{SaveCharacterIndex},{SaveSeeded.CLevel}," +
                $"{SaveSeeded.Class},{SaveSeeded.LevelUpPoint},{SaveSeeded.Experience},{SaveSeeded.Money}," +
                $"{SaveSeeded.Strength},{SaveSeeded.Dexterity},{SaveSeeded.Vitality},{SaveSeeded.Energy}," +
                $"{SaveSeeded.Leadership},{SaveSeeded.MapNumber},{SaveSeeded.PkLevel},{SaveSeeded.ExtInventory}," +
                $"{SaveSeeded.LastGate},0,{SaveSeeded.GiantStatus},0,0,0,0,0x{new string('0', 5975 * 2)});\n" +
                "SET IDENTITY_INSERT dbo.Character OFF;\n";
        }
        else if (item.Id.StartsWith("34-", StringComparison.Ordinal))
        {
            // `0x34` 宠物存档（无回包）：一支「已在库」的 UPDATE 腿 + 一支「不在库」的 INSERT 腿。
            //   前置行 level/exp 与请求逐列不同 ⇒ 没写 / 写错列 / 写错偏移都在终态上亮；
            //   两行合起来把 `SELECT … WHERE ItemSerial` 的 EXISTS 判定也钉住。
            sql += $"DELETE FROM dbo.T_PetItem_Info WHERE ItemSerial IN ({PetSerialKeep},{PetSerialNew});\n" +
                $"INSERT INTO dbo.T_PetItem_Info(ItemSerial,Pet_Level,Pet_Exp) VALUES({PetSerialKeep},{PetSeeded[0].Level},{PetSeeded[0].Exp});\n";
        }
        else if (item.Id.StartsWith("33-", StringComparison.Ordinal))
        {
            // `0x33` OptionData upsert 的 UPDATE 腿：前置行 9 列全与请求不同
            //   （SkillKey 全 `0x11`、其余 1..8）⇒ 少写一列 / 写错列 / 只 INSERT 不 UPDATE 都会亮。
            string seededSkillKey = new string('1', 40);   // 20B × 0x11 的 hex
            sql += $"DELETE FROM dbo.OptionData WHERE CharacterIndex={OptionCharIndex};\n" +
                "INSERT INTO dbo.OptionData(Name,SkillKey,GameOption,Qkey,Wkey,Ekey,ChatWindow,Rkey,QWERLevel,ChangeSkin,CharacterIndex) " +
                $"VALUES({Sql(OptionSeeded.Name)},0x{seededSkillKey},{OptionSeeded.GameOption},{OptionSeeded.Qkey},{OptionSeeded.Wkey},{OptionSeeded.Ekey}," +
                $"{OptionSeeded.ChatWindow},{OptionSeeded.Rkey},{OptionSeeded.Qwer},{OptionSeeded.Skin},{OptionCharIndex});\n";
        }
        else if (item.Id == "4c-00")
        {
            // 十槽全填可辨识值：名字 AA1..AA10、索引连号。原版 sub_14001A750 先 SELECT * 再按列名
            // 逐槽取快照，最后才逐槽 UPDATE ⇒ 夹具必须是「一次写完的满档」，否则恒等支与交换支分不开。
            sql += $"DELETE FROM dbo.AccountCharacter WHERE Id={Sql(FixtureAccount)} OR AccountIndex=9270027;\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter ON;\n" +
                "INSERT INTO dbo.AccountCharacter(AccountIndex,Id,ExtClass,ExtWarehouse," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) + ") " +
                $"VALUES(9270027,{Sql(FixtureAccount)},0,0," +
                string.Join(',', FixtureNames.Select(Sql)) + "," + string.Join(',', FixtureIndices) + ");\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter OFF;\n";
        }
        else if (item.Id == "f0-01")
            // 只留两条「同一 CharacterIndex、不同 Name/槽位」的旧行：原版 DELETE 的键是
            // `WHERE CharacterIndex=%I64d`（不含 Name），所以这两条必须一并消失。
            sql += $"DELETE FROM dbo.FavoriteWarpList WHERE CharacterIndex={FixtureWarpIndex};\n" +
                string.Concat(WarpStale.Select(r =>
                    $"INSERT INTO dbo.FavoriteWarpList(Name,WarpSlot,WarpIndex,CharacterIndex) " +
                    $"VALUES({Sql(r.name)},{r.slot},{r.warp},{FixtureWarpIndex});\n"));
        else if (item.Id == "f2-02")
            // 前置态：计数=99（必须被 UPDATE 成 7）+ 同 CharacterIndex 的一条旧条目（必须被 DELETE 带走）。
            // 旧条目的 mission 是 4 字节 0x01020304 ⇒ 若写入侧漏发条目，终态会退回这条而不是探针行。
            sql += $"DELETE FROM dbo.MonsterSoulConverterItem WHERE CharacterIndex={FixtureSoulIndex};\n" +
                $"DELETE FROM dbo.MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex={FixtureSoulIndex};\n" +
                "INSERT INTO dbo.MonsterSoulConverterWeeklyPurchases(Account,Name,CurrentlyPurchases,CharacterIndex) " +
                $"VALUES('ABMSell','ABMSell',{SoulPurchasesBefore},{FixtureSoulIndex});\n" +
                "INSERT INTO dbo.MonsterSoulConverterItem(Account,Name,MonsterSoulLevel,MonsterSoulItemIndex," +
                "MonsterSoulSlot,MonsterSoulSerial,MonsterSoulMissionInfo,MonsterMissionState,ExpireTime,CharacterIndex) " +
                $"VALUES('ABMSOld','ABMSOld',{SoulStale.level},{SoulStale.itemIndex},{SoulStale.slot}," +
                $"{SoulStale.serial},0x{SoulStale.missionHex},{SoulStale.state},{SoulStale.expire},{FixtureSoulIndex});\n";
        else if (item.Id.StartsWith("0f-04-", StringComparison.Ordinal))
        {
            // 三条 0x0F/04 支的夹具：enough/short 给同一份 WCoinP=1000，norow 刻意不插行
            // （ISNULL 哨兵 -999 让「无行」在终态里也是个可比较的值，而不是「读不到」）。
            sql += $"DELETE FROM dbo.CashShopData WHERE AccountID={Sql(FixtureAccount)};\n";
            if (!item.Id.EndsWith("norow", StringComparison.Ordinal))
                sql += $"INSERT INTO dbo.CashShopData(AccountID,WCoinP) VALUES({Sql(FixtureAccount)},{CoinFixtureValue});\n";
        }
        else if (item.Id.StartsWith("18-01-", StringComparison.Ordinal))
        {
            // 0x18/01 读三币 + 数一次 `CashShopInventory(InventoryType=83)`。三列各给不同的值：
            // 原版是 `SELECT *` 后**按列名**取、我方是显式三列**按列序**取 ⇒ 换列序/漏列都当场红。
            // 84 那一行是诱饵 ⇒ 过滤条件写错（漏 InventoryType 或写成不过滤）时 count 就不再等于 2。
            // `norow` 支刻意不插 CashShopData 行 ⇒ 两支都不得自动建行（原版这条没有 INSERT 支）。
            sql += $"DELETE FROM dbo.CashShopData WHERE AccountID={Sql(FixtureAccount)};\n" +
                $"DELETE FROM dbo.CashShopInventory WHERE AccountID={Sql(FixtureAccount)};\n";
            if (item.Id == "18-01-row")
                sql += "INSERT INTO dbo.CashShopData(AccountID,WCoinC,WCoinP,GoblinPoint) " +
                    $"VALUES({Sql(FixtureAccount)},{PointCFixtureValue},{CoinFixtureValue},{GoblinFixtureValue});\n" +
                    // ⚠ `BaseItemCode` 是 IDENTITY 列（`is_identity=1`）⇒ 点名写它会 23000/544，必须让自增填。
                    "INSERT INTO dbo.CashShopInventory(AccountID,InventoryType) VALUES " +
                    $"({Sql(FixtureAccount)},83),({Sql(FixtureAccount)},83),({Sql(FixtureAccount)},84);\n";
        }
        else if (item.Id.StartsWith("e5-", StringComparison.Ordinal))
        {
            // 空库存 ⇒ SP 的「从 0 起找第一个空闲 ItemGUID」恒给 0 ⇒ [26] 可比。
            // ⚠ AuthCode 是 `ROUND((2000000000-2)*RAND()+1,0)` ⇒ 两侧永不相等，该位（帧 [56..59]）已在用例里出窗，
            //   终态也不核这一列。表与 SP 都在发行备份里（原厂对象，不是夹具补建）。
            sql += $"DELETE FROM dbo.GremoryCase WHERE AccountIndex={GremoryAccountIndex} " +
                $"OR CharacterIndex={GremoryCharacterIndex};\n";
        }
        else if (item.Id.StartsWith("24-", StringComparison.Ordinal))
        {
            // `SNSData(Name varchar(10) NOT NULL, Data binary(256) NULL)` —— 原厂表（发行备份里就在，当前 0 行）。
            // 数据取 `00 01 … FF` 这 256 字节指纹：每个字节值恰好出现一次 ⇒ 截断、符号扩展、列错位、
            // 按 C 串处理（首个 0x00 就会把内容截光）全都当场红。`norow` 支刻意不插行 ⇒ 打的是原版那条
            // `memset(…,255,0x100)` 的无行写点（不是残值 ⇒ 256 个 0xFF 必须逐字节比）。
            sql += "DELETE FROM dbo.SNSData WHERE Name=" + Sql(SnsName) + ";\n";
            if (item.Id == "24-row")
            {
                var hex = new System.Text.StringBuilder(2 + 512);
                hex.Append("0x");
                for (int i = 0; i < 256; i++) hex.Append(((byte)i).ToString("X2"));
                sql += "INSERT INTO dbo.SNSData(Name,Data) VALUES(" + Sql(SnsName) + "," + hex + ");\n";
            }
        }
        else if (item.Id.StartsWith("75-11-", StringComparison.Ordinal))
        {
            // `AbilityEnhancementCore(Account varchar(10), Name varchar(10), CharacterIndex bigint,
            //  Inventory varbinary(5975))` —— 原厂表（发行备份里就在）。原版读腿是 `sub_140005780` 里的字面量
            //  `SELECT * FROM AbilityEnhancementCore WHERE CharacterIndex=?`，绑定实参 = `req[48..55]`。
            // blob 取 `(i & 0xFF)` 的 3710 字节序列：每 256 位一轮 ⇒ 偏移错、长度截、把 0x00 当串尾全都当场红。
            // `norow` 支刻意不插行 ⇒ 打的是原版"无行 ⇒ [56]=1 且 blob 保持 memset 的 0xFF"那条真写点。
            sql += $"DELETE FROM dbo.AbilityEnhancementCore WHERE CharacterIndex={ArtifactCharacterIndex};\n";
            if (item.Id == "75-11-row")
            {
                var hex = new System.Text.StringBuilder(2 + ArtifactBlobSize * 2);
                hex.Append("0x");
                for (int i = 0; i < ArtifactBlobSize; i++) hex.Append(((byte)(i & 0xFF)).ToString("X2"));
                sql += "INSERT INTO dbo.AbilityEnhancementCore(Account,Name,CharacterIndex,Inventory) VALUES("
                    + Sql(FixtureAccount) + "," + Sql(GensCharacter) + "," + ArtifactCharacterIndex + "," + hex + ");\n";
            }
        }
        else if (GuildFixtureFor(item.Id) is (string abGuild, string abMaster))
        {
            // ★ 公会族五支例（`e0-30/31/32/37/38`）共用这一条**纯清场**夹具：建会一律交给前置帧
            //   （或 `e0-30` 自己就是被测建会帧）。夹具绝不 INSERT 同一支公会 —— 否则前置帧的
            //   `WZ_GuildCreate` 撞 `PK_Guild`（`sql-events.xml` 里 error 2627 点名）⇒ SP 腿失败 ⇒
            //   两侧一致回 0，一条假绿/假红就这么来的（2026-11-04 实测）。
            //   三支 DELETE 各自的理由：① `G_Name=` 清掉上一轮残留的公会行（PK_Guild）；
            //   ② `Name=会长` 清掉前置帧 SP 里那条 `INSERT GuildMember` 的撞键风险（PK_GuildMember）；
            //   ③ `Name=入会成员` 保证入会/删员两支的起点都是"该成员不在任何会里"。
            sql += "DELETE FROM dbo.GuildMember WHERE G_Name=" + Sql(abGuild) +
                " OR Name IN (" + Sql(abMaster) + "," + Sql(abGuild + "M") + ");\n" +
                "DELETE FROM dbo.Guild WHERE G_Name=" + Sql(abGuild) + ";\n";
        }
        else if (item.Id.StartsWith("11-", StringComparison.Ordinal))
        {
            // 角色行必须一起建：WZ_GetCharacterGensInfo 要按 CharacterIndex 取角色，缺角色时两侧都会落空支。
            sql += $"DELETE FROM dbo.Gens_Rank WHERE CharacterIndex={FixtureGensIndex};\n" +
                $"DELETE FROM dbo.Character WHERE CharacterIndex={FixtureGensIndex} OR Name={Sql(GensCharacter)};\n" +
                "SET IDENTITY_INSERT dbo.Character ON;\n" +
                "INSERT INTO dbo.Character(AccountID,Name,CharacterIndex,FruitAddPoint,FruitSubPoint,ResetCount," +
                "MasterResetCount,ExtInventory,LastGateIndex,GiantMountType,GiantMountStatus) " +
                $"VALUES({Sql(FixtureAccount)},{Sql(GensCharacter)},{FixtureGensIndex},0,0,0,0,0,0,0,0);\n" +
                "SET IDENTITY_INSERT dbo.Character OFF;\n";
            // Gens_Reward 的建表守卫只在**发行备份里没有这张表**时生效（是否触发由 fixture.json 的 tableBefore 记录）：
            // 列按原版 `INSERT INTO Gens_Reward (Name,Rank,Status,CharacterIndex)` 的原文对齐，两侧同表同列仍可比较，
            // 但这种情况下账面不得称「原厂 DDL」。
            sql += "IF OBJECT_ID('dbo.Gens_Reward','U') IS NULL CREATE TABLE dbo.Gens_Reward(" +
                "[Name] varchar(10) NULL,[Rank] int NULL,[Status] int NULL,[CharacterIndex] bigint NULL);\n" +
                $"DELETE FROM dbo.Gens_Reward WHERE CharacterIndex={FixtureGensIndex};\n";
            if (item.Id is "11-00-row" or "11-01-row" or "11-01-notify" or "11-03-same" or "11-03-changed")
                sql += $"INSERT INTO dbo.Gens_Rank(Name,Family,Contribution,CharacterIndex) " +
                    $"VALUES({Sql(GensCharacter)},{GensFamily},{GensRowContribution},{FixtureGensIndex});\n";
            if (item.Id is "11-04-row" or "11-30-update")
                sql += "INSERT INTO dbo.Gens_Reward(Name,Rank,Status,CharacterIndex) " +
                    $"VALUES({Sql(GensCharacter)},{GensRewardRankSeeded},{GensRewardStatusBefore},{FixtureGensIndex});\n";
        }
        else if (item.Id.StartsWith("0b-", StringComparison.Ordinal))
        {
            // 改名要**两个已在盘的角色**：一个当被改的（9270027），一个当「新名已被占」的碰撞靶（9270028）。
            // 只建一个的话 `0b-taken` 就退化成普通成功支 —— 那是假绿，不是对拍。
            sql += $"DELETE FROM dbo.Character WHERE CharacterIndex IN ({FixtureGensIndex},{FixtureGensIndex + 1}) " +
                $"OR Name IN ({Sql(RenameOld)},{Sql(RenameTaken)},{Sql(RenameFresh)},{Sql(RenameGhost)});\n" +
                "SET IDENTITY_INSERT dbo.Character ON;\n" +
                "INSERT INTO dbo.Character(AccountID,Name,CharacterIndex,FruitAddPoint,FruitSubPoint,ResetCount," +
                "MasterResetCount,ExtInventory,LastGateIndex,GiantMountType,GiantMountStatus) " +
                $"VALUES({Sql(FixtureAccount)},{Sql(RenameOld)},{FixtureGensIndex},0,0,0,0,0,0,0,0),\n" +
                $"       ({Sql(FixtureAccount)},{Sql(RenameTaken)},{FixtureGensIndex + 1},0,0,0,0,0,0,0,0);\n" +
                "SET IDENTITY_INSERT dbo.Character OFF;\n";
        }
        else if (item.Id.StartsWith("0f-03-", StringComparison.Ordinal))
        {
            // 0x0F/03 = 改名 + 扣两币 ⇒ 夹具要**同时**备齐两币（P=1000/C=500）与两个在盘角色
            // （被改的 + 「新名已被占」的碰撞靶）。⚠ 这里的 DELETE 必须连 RenameFresh 一起删：
            // `0f-03-ok` 是**真的会改名**的一条腿（不像 0x0B 那条传错实参），上一支留下的
            // ABRenCC 不删干净，下一支的「新名没被占」前提就是假的。
            // `norow` 支刻意不插 CashShopData 行 ⇒ 两币在终态里都读成 -999 哨兵。
            sql += $"DELETE FROM dbo.Character WHERE CharacterIndex IN ({FixtureGensIndex},{FixtureGensIndex + 1}) " +
                $"OR Name IN ({Sql(RenameOld)},{Sql(RenameTaken)},{Sql(RenameFresh)},{Sql(RenameGhost)});\n" +
                "SET IDENTITY_INSERT dbo.Character ON;\n" +
                "INSERT INTO dbo.Character(AccountID,Name,CharacterIndex,FruitAddPoint,FruitSubPoint,ResetCount," +
                "MasterResetCount,ExtInventory,LastGateIndex,GiantMountType,GiantMountStatus) " +
                $"VALUES({Sql(FixtureAccount)},{Sql(RenameOld)},{FixtureGensIndex},0,0,0,0,0,0,0,0),\n" +
                $"       ({Sql(FixtureAccount)},{Sql(RenameTaken)},{FixtureGensIndex + 1},0,0,0,0,0,0,0,0);\n" +
                "SET IDENTITY_INSERT dbo.Character OFF;\n" +
                $"DELETE FROM dbo.CashShopData WHERE AccountID={Sql(FixtureAccount)};\n";
            if (!item.Id.EndsWith("norow", StringComparison.Ordinal))
                sql += "INSERT INTO dbo.CashShopData(AccountID,WCoinP,WCoinC) VALUES("
                    + Sql(FixtureAccount) + $",{CoinFixtureValue},{PointCFixtureValue});\n";
        }
        else if (item.Id.StartsWith("75-", StringComparison.Ordinal))
        {
            // 建表守卫只在**发行备份里没有这张表**时生效（由 fixture.json 的 tableBefore 记录）；
            // 列/PK 逐一对齐线上 MuOnline 脚本（PK = CharacterIndex + Slot ⇒ 预置行的槽位必须互不相同）。
            sql += "IF OBJECT_ID('dbo.ArtifactSystem','U') IS NULL CREATE TABLE dbo.ArtifactSystem(" +
                "[Account] varchar(10) NULL,[Name] varchar(10) NULL,[GroupIndex] int NULL,[Slot] int NOT NULL," +
                "[ArtifactLevel] int NULL,[ArtifactColor] int NULL,[ItemInfo] varbinary(25) NULL," +
                "[CharacterIndex] bigint NOT NULL, PRIMARY KEY(CharacterIndex, Slot));\n" +
                $"DELETE FROM dbo.ArtifactSystem WHERE CharacterIndex={FixtureGensIndex};\n";
            foreach (var r in ArtifactSeededRows())
                sql += "INSERT INTO dbo.ArtifactSystem(Account,Name,GroupIndex,Slot,ArtifactLevel,ArtifactColor,ItemInfo,CharacterIndex) VALUES("
                    + Sql(FixtureAccount) + "," + Sql(ArtifactName) + "," + r.group + "," + r.slot + ","
                    + r.level + "," + r.color + ",0x" + r.blob + "," + FixtureGensIndex + ");\n";
        }
        else if (item.Id.StartsWith("ec-", StringComparison.Ordinal))
        {
            // 建表守卫只在**发行备份里没有这张表**时生效（`tableBefore` 记录是否触发）；
            // 列按线上 MuOnline 脚本对齐（七根 Entry% + TimeReg + Name + CharacterIndex，PK=CharacterIndex）。
            sql += "IF OBJECT_ID('dbo.EventEntryLimit','U') IS NULL CREATE TABLE dbo.EventEntryLimit(" +
                "[Name] varchar(10) NOT NULL,[EntryBloodCastle] int NULL,[EntryChaosCastle] int NULL," +
                "[EntryDevilSquare] int NULL,[EntryDoubleGoer] int NULL,[EntryImperialGuardian] int NULL," +
                "[EntryIllusionTemple] int NULL,[TimeReg] bigint NULL,[EntryBattleBoss] int NULL," +
                "[CharacterIndex] bigint NOT NULL PRIMARY KEY);\n" +
                $"DELETE FROM dbo.EventEntryLimit WHERE CharacterIndex={FixtureGensIndex};\n";
            if (item.Id is "ec-00-row" or "ec-01-update" or "ec-01-unk")
                sql += "INSERT INTO dbo.EventEntryLimit(Name," + string.Join(',', EntryColumnNames) + ",TimeReg,CharacterIndex) " +
                    $"VALUES({Sql(EntryName)},1,2,3,4,5,6,7,0,{FixtureGensIndex});\n";
        }
        else if (item.Id.StartsWith("ee-06-", StringComparison.Ordinal))
        {
            // 0xEE/06 血堡石。★ 2026-11-01 实测：发行备份恢复出来的库里**没有** `T_BLOOD_CASTLE`
            //   （`fixture.json` 的 `tableBefore` 给 `BLOOD=0`），线上 MuOnline 脚本也只有 `RankingBloodCastle`
            //   ⇒ 本部署的真实路径就是「表不存在」那一支（`ee-06-missing`：夹具一字节都不建，也**不能**碰这张
            //   不存在的表，否则 `SET XACT_ABORT` 下整段夹具直接失败）。另两支要用夹具建表 ⇒ 列按 handler
            //   实际用到的 `AccountID`/`StoneCount` 给，账面**不得称原厂 DDL**（与 `Gens_Reward` 同一口径）。
            if (item.Id != "ee-06-missing")
                sql += "IF OBJECT_ID('dbo.T_BLOOD_CASTLE','U') IS NULL CREATE TABLE dbo.T_BLOOD_CASTLE("
                    + "[AccountID] varchar(10) NOT NULL PRIMARY KEY,[StoneCount] int NULL);\n"
                    + "DELETE FROM dbo.T_BLOOD_CASTLE WHERE AccountID=" + Sql(ChipsAccount) + ";\n";
            if (item.Id == "ee-06-row")
                sql += "INSERT INTO dbo.T_BLOOD_CASTLE(AccountID,StoneCount) VALUES("
                    + Sql(ChipsAccount) + "," + BloodSeeded + ");\n";
        }
        else if (item.Id.StartsWith("ee-", StringComparison.Ordinal))
        {
            // 建表守卫只在**发行备份里没有这张表**时生效（由 fixture.json 的 tableBefore 记录）：
            // 列名/类型/宽度逐一对齐线上 MuOnline 脚本，两侧同表同列 ⇒ 帧与终态比较仍成立，
            // 但这种情况下账面不得称「原厂 DDL」。
            sql += "IF OBJECT_ID('dbo.T_MU2003_EVENT','U') IS NULL CREATE TABLE dbo.T_MU2003_EVENT(" +
                "[AccountID] varchar(50) NOT NULL PRIMARY KEY,[EventChips] smallint NOT NULL DEFAULT 0," +
                "[MuttoIndex] int NOT NULL DEFAULT 0,[MuttoNumber] int NOT NULL DEFAULT 0," +
                "[Check_Code] char(1) NOT NULL DEFAULT '0');\n" +
                $"DELETE FROM dbo.T_MU2003_EVENT WHERE AccountID={Sql(ChipsAccount)};\n";
            if (item.Id != "ee-01-norow")
                sql += "INSERT INTO dbo.T_MU2003_EVENT(AccountID,EventChips,MuttoIndex,MuttoNumber,Check_Code) VALUES("
                    + Sql(ChipsAccount) + "," + ChipsSeeded + ",0,7,"
                    + Sql(item.Id == "ee-01-check" ? "1" : "0") + ");\n";
        }
        else if (item.Id.StartsWith("18-34-", StringComparison.Ordinal) || item.Id.StartsWith("27-02-", StringComparison.Ordinal))
        {
            // 两张表同构（ItemSerial int PK + Time int NULL）。建表守卫只在**发行备份里没有这张表**时生效
            // （由 fixture.json 的 tableBefore 记录）；序列号刻意用一整段自有的，便于逐例清场。
            string table = item.Id.StartsWith("18-", StringComparison.Ordinal) ? "CashShopPeriodicItem" : "MuunPeriodItem";
            sql += $"IF OBJECT_ID('dbo.{table}','U') IS NULL CREATE TABLE dbo.{table}" +
                "([ItemSerial] int NOT NULL PRIMARY KEY,[Time] int NULL);\n" +
                $"DELETE FROM dbo.{table} WHERE ItemSerial IN ({PeriodSerial1},{PeriodSerial2},{PeriodSerial3});\n" +
                // 预置「已存在」那条走 UPDATE 支；时间刻意与三条下发值都不同，否则混进终态看不出来。
                $"INSERT INTO dbo.{table}(ItemSerial,Time) VALUES({PeriodSerial1},{PeriodicTimeSeeded});\n";
        }
        else if (item.Id.StartsWith("7c-", StringComparison.Ordinal))
        {
            // 建表守卫只在**发行备份里没有这张表**时生效（是否触发由 fixture.json 的 tableBefore 记录）：
            // 列名/类型/宽度按在线 MuOnline 实测逐一对齐，两侧同一份 schema ⇒ 帧体与终态比较仍然成立，
            // 但这种情况下账面不得称「原厂 DDL」。
            sql += "IF OBJECT_ID('dbo.PersonalShopRenewalList','U') IS NULL CREATE TABLE dbo.PersonalShopRenewalList(" +
                "[Account] varchar(10) NULL,[Name] varchar(10) NULL,[ShopName] varchar(45) NULL,[Status] int NULL," +
                "[Items] varbinary(2880) NULL,[SellType] int NULL,[CharacterIndex] bigint NOT NULL," +
                "[AccountIndex] bigint NOT NULL);\n" +
                $"DELETE FROM dbo.PersonalShopRenewalList WHERE CharacterIndex={FixtureShopIndex};\n" +
                "INSERT INTO dbo.PersonalShopRenewalList(Account,Name,ShopName,Status,Items,SellType,CharacterIndex,AccountIndex) " +
                $"VALUES({Sql(ShopAccount)},{Sql(ShopCharacter)},{Sql(ShopLabel)},{ShopStatusValue}," +
                $"0x{Convert.ToHexString(ShopBlob())},0,{FixtureShopIndex},{FixtureShopIndex});\n";
        }
        else if (item.Id.StartsWith("80-", StringComparison.Ordinal) || item.Id.StartsWith("81-", StringComparison.Ordinal)
                 || item.Id.StartsWith("82-", StringComparison.Ordinal))
        {
            // 攻城读族（0x80/00 总信息 · 0x82 NPC 列表 · 0x81 两者合体）。两张表 + 两支 SP 按探针定夺，
            // **不写建表守卫**：这套夹具的成立前提是「打在原厂 schema 上」，缺件就让例直接红，不静默兜。
            // 两个自有组号先各清一次 ⇒ 六条例共用同一个库时与目录顺序无关。
            sql += "DELETE FROM dbo.MuCastle_NPC WHERE MAP_SVR_GROUP IN (" + SiegeGroup + "," + SiegeGroupFresh + ");\n" +
                   "DELETE FROM dbo.MuCastle_DATA WHERE MAP_SVR_GROUP IN (" + SiegeGroup + "," + SiegeGroupFresh + ");\n";
            if (item.Id is "80-00-row" or "81-00-row" or "80-06-tax")
                sql += "INSERT INTO dbo.MuCastle_DATA(MAP_SVR_GROUP,SIEGE_START_DATE,SIEGE_END_DATE," +
                    "SIEGE_GUILDLIST_SETTED,SIEGE_ENDED,CASTLE_OCCUPY,OWNER_GUILD,MONEY," +
                    "TAX_RATE_CHAOS,TAX_RATE_STORE,TAX_HUNT_ZONE) VALUES(" + SiegeGroup + "," + SiegeStartDate + "," + SiegeEndDate +
                    ",1,0,1," + Sql(SiegeOwnerGuild) + "," + SiegeMoneySql + "," + SiegeTaxChaos + "," + SiegeTaxStore +
                    "," + SiegeTaxHunt + ");\n";
            if (item.Id is "82-00-rows" or "81-00-row")
                foreach (var r in SiegeNpcRows)
                    sql += "INSERT INTO dbo.MuCastle_NPC(MAP_SVR_GROUP,NPC_NUMBER,NPC_INDEX,NPC_DF_LEVEL,NPC_RG_LEVEL," +
                        "NPC_MAXHP,NPC_HP,NPC_X,NPC_Y,NPC_DIR,NPC_CREATEDATE) VALUES(" + SiegeGroup + "," + r.Number + ","
                        + r.Index + "," + r.Df + "," + r.Rg + "," + r.MaxHp + "," + r.Hp + "," + r.X + "," + r.Y + ","
                        + r.Dir + ",'2026-01-02 00:00:00');\n";
        }
        else if (item.Id.StartsWith("02-", StringComparison.Ordinal))
        {
            // 建角三支要的是一个**十个槽全空、角色行确实不存在**的账号档：
            // 没有门禁的实现会走成功支（建 Character + 占 GameID1），与原版 result=0 的支当场分家。
            string[] createSlotNames = Enumerable.Range(0, 10).Select(_ => Sql("")).ToArray();
            string[] createSlotIndices = Enumerable.Range(0, 10).Select(_ => "-1").ToArray();
            sql += $"DELETE FROM dbo.AccountCharacter WHERE Id={Sql(FixtureAccount)} OR AccountIndex={SelectCharacterIndex};\n" +
                $"DELETE FROM dbo.Character WHERE CharacterIndex={SelectCharacterIndex} OR Name={Sql(CreateCharacter)};\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter ON;\n" +
                "INSERT INTO dbo.AccountCharacter(AccountIndex,Id,ExtClass,ExtWarehouse," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) + ") " +
                $"VALUES({SelectCharacterIndex},{Sql(FixtureAccount)},0,0," +
                string.Join(',', createSlotNames) + "," + string.Join(',', createSlotIndices) + ");\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter OFF;\n";
        }
        else if (item.Id.StartsWith("04-", StringComparison.Ordinal) || item.Id == "01-one")
        {
            // 0x04 选角：一个**真实可命中**的角色 + 一个 `GameIDC` 为空的账号档。
            // ★2026-11-02：`01-one`（角色列表）复用**同一份**夹具 ⇒ 账号槽 0 有名字且有 Character 行 ⇒
            //   列表支应发 1 条 96B 记录；配套的 `01-empty` 把十槽清空 ⇒ 发 0 条。两支成对才分得出
            //   「按槽位发记录」和「把十槽全发一遍、空槽留零」。
            // 名字槽 NUL 收尾，禁字节补在 NUL **之后** ⇒ 「库里有没有这个角色」与
            // 「门禁有没有放行」两件事被拆开：没有门禁的实现照样会 SELECT 命中并回写 GameIDC。
            string[] selectSlotNames = Enumerable.Range(0, 10)
                .Select(i => Sql(i == 0 ? SelectCharacter : "")).ToArray();
            string[] selectSlotIndices = Enumerable.Range(0, 10)
                .Select(i => i == 0 ? SelectCharacterIndex.ToString() : "-1").ToArray();
            sql += $"DELETE FROM dbo.AccountCharacter WHERE Id={Sql(FixtureAccount)} OR AccountIndex={SelectCharacterIndex};\n" +
                $"DELETE FROM dbo.Character WHERE CharacterIndex={SelectCharacterIndex} OR Name={Sql(SelectCharacter)};\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter ON;\n" +
                "INSERT INTO dbo.AccountCharacter(AccountIndex,Id,ExtClass,ExtWarehouse,GameIDC," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) + ") " +
                $"VALUES({SelectCharacterIndex},{Sql(FixtureAccount)},0,0,''," +
                string.Join(',', selectSlotNames) + "," + string.Join(',', selectSlotIndices) + ");\n" +
                "SET IDENTITY_INSERT dbo.AccountCharacter OFF;\n" +
                "SET IDENTITY_INSERT dbo.Character ON;\n" +
                // `InventoryCoint` 不喂：本发行库的 Character **没有这一列**（试过，SQL 207/42S22），
                //   而且 BatchS 早已断言原版把它列在「读而不入回帧」四列里 ⇒ [7456..9128] 天生不是列数据。
                "INSERT INTO dbo.Character(AccountID,Name,cLevel,Class,CharacterIndex,FruitAddPoint,FruitSubPoint," +
                "ResetCount,MasterResetCount,ExtInventory,LastGateIndex,GiantMountType,GiantMountStatus,Inventory) " +
                $"VALUES({Sql(FixtureAccount)},{Sql(SelectCharacter)},100,0,{SelectCharacterIndex},0,0,0,0,0,0,0,0," +
                $"0x{new string('0', 239 * 25 * 2)});\n" +
                "SET IDENTITY_INSERT dbo.Character OFF;\n";
        }
        else if (item.DatabaseState)
        {
            sql += "DELETE FROM dbo.Character WHERE Name='ABDelAA' OR CharacterIndex=9270027; DELETE FROM dbo.AccountCharacter WHERE Id='DSAB27';\n" +
                "SET IDENTITY_INSERT dbo.Character ON;\n" +
                "INSERT INTO dbo.Character(AccountID,Name,CharacterIndex,FruitAddPoint,FruitSubPoint,ResetCount,MasterResetCount,ExtInventory,LastGateIndex,GiantMountType,GiantMountStatus) " +
                "VALUES('DSAB27','ABDelAA',9270027,0,0,0,0,0,0,0,0); SET IDENTITY_INSERT dbo.Character OFF;\n";
            string[] names = item.Id == "03-hole1"
                ? ["ABDelAA", "", "ABKeepCC", "", "", "", "", "", "", ""]
                : ["ABDelAA", "ABKeepBB", "", "ABKeepDD", "", "", "", "", "", ""];
            sql += "INSERT INTO dbo.AccountCharacter(Id,ExtClass,ExtWarehouse," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
                string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) + ") VALUES('DSAB27',0,0," +
                string.Join(',', names.Select(Sql)) + "," + string.Join(',', names.Select((n, i) => n.Length == 0 ? "-1" : (9270027 + i).ToString())) + ");\n";
        }
        return sql;
    }

    private sealed record DeleteState(string?[] names, long[] indices, int charactersRemaining);

    /// <summary>
    /// 一个账号的十组 (GameID, CharacterIndex_) 槽位对 —— 通用「账号档终态」读数，
    /// 不是删角专用：`0x03` 用它校验搬移后的空洞，`0x4C` 用它校验重排结果。
    /// JSON 键保持小写，与 <see cref="DeleteState"/> 及既有 results.json 口径一致。
    /// </summary>
    private sealed record AccountSlots(string?[] names, long[] indices);

    private const string FixtureAccount = "DSAB27";

    /// <summary>0x04 选角家族用的「库里真实存在」的角色名与索引，以及主帧里**可比**的窗口宽度。</summary>
    private const string SelectCharacter = "ABSelAA";
    private const long SelectCharacterIndex = 9270027;
    private const int SelectWindowEnd = 44;

    /// <summary>0x02 建角族用的「库里尚不存在」的新角色名（三支只差名字槽里那一个禁字节）。</summary>
    private const string CreateCharacter = "ABNewAA";

    /// <summary>读回该名字在 <c>Character</c> 表里的行数——被门禁挡下时必须恒为 0。</summary>
    private static async Task<object?> ReadCreatedCharacterCount(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = $"SELECT COUNT_BIG(*) FROM dbo.Character WHERE Name={Sql(CreateCharacter)}";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct) ?? 0);
    }

    private static bool CreatedNone(object? state) => Convert.ToInt32(state) == 0;
    private static bool CreatedNone(string? json) =>
        json is not null && Convert.ToInt32(JsonSerializer.Deserialize<int?>(json) ?? -1) == 0;

    /// <summary>建角**成功支**的终态：该名字恰好一行（门禁/参数错都会留在 0 行）。</summary>
    private static bool CreatedOne(object? state) => Convert.ToInt32(state) == 1;
    private static bool CreatedOne(string? json) =>
        json is not null && Convert.ToInt32(JsonSerializer.Deserialize<int?>(json) ?? -1) == 1;

    /// <summary>
    /// 0x10/54 的终态读腿：`PlayTimeEvent.rewardState`。
    /// 判据 = 伪码 `sub_140061870` 的第三条腿（`roundComplete!=0` 且 `rewardState!=0` ⇒ 发帧前先
    /// `UPDATE PlayTimeEvent SET rewardState=0`），且原版**不判这条 UPDATE 的返回值** ⇒
    /// 「回了 0 却没写回」与「写回了却没回 0」两侧任一不对称都会在这里亮。表缺失时读 -9（判失败）。
    /// </summary>
    private static async Task<object?> ReadPlayTimeReward(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT ISNULL((SELECT rewardState FROM dbo.PlayTimeEvent WHERE CharacterIndex=9270027),-9)";
        object? v = await cmd.ExecuteScalarAsync(ct);
        return v is null || v is DBNull ? -9 : Convert.ToInt32(v);
    }

    private static bool PlayTimeReward(object? state, int expect) =>
        state is not null && Convert.ToInt32(state) == expect;

    private static bool PlayTimeRewardJson(string? json) =>
        json is not null && Convert.ToInt32(JsonSerializer.Deserialize<int?>(json) ?? -9) == 0;

    /// <summary>
    /// 建角成功支的槽位判据：前置 = 十槽全空，终态 = `CreateCharacter` 恰好占一槽。
    /// 用整份十槽做 State ⇒ 两侧「落在第几槽」不一致时 `stateEqual` 自己会红，
    /// 不需要额外断言（这正是 `02-created` 全 suite 轮要打出来看的那件事）。
    /// </summary>
    private static bool CreatedSlotsEmpty(object? state) =>
        state is AccountSlots empty &&
        empty.names.All(n => string.IsNullOrEmpty(n)) &&
        empty.indices.All(ix => ix <= 0);

    private static bool CreatedSlotsFilled(string? json)
    {
        if (json is null) return false;
        AccountSlots? slots = JsonSerializer.Deserialize<AccountSlots>(json);
        return slots is not null
               && slots.names.Count(n => n == CreateCharacter) == 1
               && slots.indices.Count(ix => ix > 0) == 1;
    }

    /// <summary>读 <c>AccountCharacter.GameIDC</c>（成功支唯一会被写的列）——选角族共用。</summary>
    private static async Task<object?> ReadSelectGameIdc(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = $"SELECT ISNULL(GameIDC,'<NULL>') FROM dbo.AccountCharacter WHERE Id={Sql(FixtureAccount)}";
        object? v = await cmd.ExecuteScalarAsync(ct);
        return v is null or DBNull ? "<NULL>" : v.ToString();
    }

    /// <summary>前置态与「被拒支」的终态：GameIDC 仍为空串（主 SELECT 与其尾链一条都没跑）。</summary>
    private static bool GameIdcEmpty(object? state) => state as string == "";
    private static bool GameIdcEmpty(string? json) => json is not null && JsonSerializer.Deserialize<string?>(json) == "";
    private static bool GameIdcNamed(string? json, string name) =>
        json is not null && JsonSerializer.Deserialize<string?>(json) == name;
    private static readonly string[] FixtureNames =
        ["AA1", "AA2", "AA3", "AA4", "AA5", "AA6", "AA7", "AA8", "AA9", "AA10"];
    private static readonly long[] FixtureIndices =
        [9270027, 9270028, 9270029, 9270030, 9270031, 9270032, 9270033, 9270034, 9270035, 9270036];
    // 0x4C 请求：目标槽 d 取源槽 ReorderSource[d]；>=10 走原版的 `SET GameID=NULL,CharacterIndex_=-1` 支。
    private static readonly byte[] ReorderSource = [1, 0, 2, 3, 4, 5, 6, 7, 9, 10];
    private static readonly string?[] ReorderNames =
        ["AA2", "AA1", "AA3", "AA4", "AA5", "AA6", "AA7", "AA8", "AA10", null];
    private static readonly long[] ReorderIndices =
        [9270028, 9270027, 9270029, 9270030, 9270031, 9270032, 9270033, 9270034, 9270036, -1];

    private static bool SameSlots(object? state, string?[] expectedNames, long[] expectedIndices) =>
        state is AccountSlots slots && slots.names.Length == 10 && slots.indices.Length == 10
            && expectedNames.SequenceEqual(slots.names) && expectedIndices.SequenceEqual(slots.indices);

    private static bool SlotsMatch(string? json, string?[] expectedNames, long[] expectedIndices) =>
        json is not null && SameSlots(JsonSerializer.Deserialize<AccountSlots>(json), expectedNames, expectedIndices);

    // ---------- `0x30` 角色存档（零回帧写腿）的终态 ----------

    /// <summary>存档链专用的角色名（与 `04-*`/`01-*` 的 `ABSelAA` 分开，避免跨例串味）。</summary>
    private const string SaveCharacter = "ABSaveA";

    /// <summary>存档例的角色索引（与 `04-*` 的 9270027 错开，两支不共享行）。</summary>
    private const long SaveCharacterIndex = 9270099;

    /// <summary>
    /// 夹具前置值。与 <see cref="SaveSent"/> **逐列不同**，所以「发了但没写库」「写到错的列」
    /// 都必然在终态上亮出来；`InvBytes` 两边同为 5975（长度不是判别量），判别靠 <see cref="SaveSent"/>
    /// 的 `InvFirst` —— 库存 blob 的头四字节由请求 [104..107] 原样带入，夹具里是全零。
    /// </summary>
    private static readonly SaveTail SaveSeeded = new(50, 0, 11, 22, 33, 44, 55, 66, 77, 88,
        99, 110, 1, 111, 1, 5975, 0, 0);

    /// <summary>请求帧携带的新值 = 本例预期的写腿终态。</summary>
    private static readonly SaveTail SaveSent = new(123, 2, 4001, 440001, 48000001, 52000001, 56000001,
        60000001, 64000001, 68000001, 711, 633601, 3, 908401, 2, 5975, 0x01020304, 3);

    /// <summary>
    /// 写腿终态取 16 列，**刻意跨越整帧**：头部 i16/i32 块（cLevel/Class/LevelUpPoint/Experience/Money/
    /// 四维+Leadership）、中段（MapNumber@6326、PkLevel@6336）、尾块（ExtInventory@7406、LastGate@9084、
    /// GiantMountStatus@9089），再加 `Inventory` 的字节数（@104 起 5975B blob）与
    /// `AccountCharacter.ExtWarehouse`（@7407 ⇒ 第二条 UPDATE）。
    /// 这样任何一处偏移错位都会亮 —— 本仓在这条腿上出过两次真错（Strength 48↔52、Money 68↔48），
    /// 都是「单看某一列像对的」的形态。
    /// </summary>
    private sealed record SaveTail(int CLevel, int Class, int LevelUpPoint, int Experience, int Money,
        int Strength, int Dexterity, int Vitality, int Energy, int Leadership,
        int MapNumber, int PkLevel, int ExtInventory, int LastGate, int GiantStatus,
        int InvBytes, int InvFirst, int ExtWarehouse);

    /// <summary>读 `ABSaveA` 的落库终态；行不在 ⇒ 全列 -999999（既不会等于夹具前置值，也不会等于发送值）。</summary>
    private static async Task<SaveTail> ReadCharacterSave(OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand();
        // ★ 2026-11-02（30-save 首跑判出）：`Class` 在发行库里是 **tinyint**，
        //   `ISNULL(Class,-999999)` 会先做 tinyint 转换 ⇒ 真 ODBC 抛 22003「数据类型 tinyint 的算术溢出，
        //   值 = -999999」，整个 `30-save` 在 prepare 阶段两侧同时失败（此前该例从未进过真库轮 ⇒ 没人发现）。
        //   凡 **非 int** 的列在 `ISNULL(列, 哨兵)` 里都必须先 CAST 成 int；同表其余列实测都是 int。
        cmd.CommandText = "SELECT ISNULL(cLevel,-999999),ISNULL(CAST(Class AS int),-999999),ISNULL(LevelUpPoint,-999999)," +
            "ISNULL(Experience,-999999),ISNULL(Money,-999999),ISNULL(Strength,-999999),ISNULL(Dexterity,-999999)," +
            "ISNULL(Vitality,-999999),ISNULL(Energy,-999999),ISNULL(Leadership,-999999),ISNULL(MapNumber,-999999)," +
            "ISNULL(PkLevel,-999999),ISNULL(ExtInventory,-999999),ISNULL(LastGateIndex,-999999)," +
            "ISNULL(GiantMountStatus,-999999),ISNULL(DATALENGTH(Inventory),-999999)," +
            "ISNULL(CAST(SUBSTRING(Inventory,1,4) AS int),-999999) " +
            $"FROM dbo.Character WHERE Name={Sql(SaveCharacter)};";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return new SaveTail(-999999, -999999, -999999, -999999, -999999,
            -999999, -999999, -999999, -999999, -999999, -999999, -999999, -999999, -999999, -999999,
            -999999, -999999, -999999);
        int[] v = Enumerable.Range(0, 17).Select(i => Convert.ToInt32(reader[i])).ToArray();
        using var second = db.CreateCommand();
        second.CommandText = $"SELECT ISNULL(ExtWarehouse,-999999) FROM dbo.AccountCharacter WHERE Id={Sql(FixtureAccount)};";
        using var r2 = await second.ExecuteReaderAsync(ct);
        int ext = await r2.ReadAsync(ct) ? Convert.ToInt32(r2[0]) : -999999;
        return new SaveTail(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11],
            v[12], v[13], v[14], v[15], v[16], ext);
    }

    // ── 0x34 宠物存档（`34-pet-save`）与 0x33 OptionData（`33-option-save`）的终态读写 ────────
    private sealed record PetRow(int Serial, int Level, int Exp);
    private const int PetSerialKeep = 700101;
    private const int PetSerialNew = 700102;
    private static readonly PetRow[] PetSeeded = [new(PetSerialKeep, 3, 30)];
    private static readonly PetRow[] PetSent = [new(PetSerialKeep, 9, 90), new(PetSerialNew, 5, 50)];

    private static async Task<List<PetRow>> ReadPetRows(OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT ItemSerial,CAST(Pet_Level AS int),Pet_Exp FROM dbo.T_PetItem_Info " +
            $"WHERE ItemSerial IN ({PetSerialKeep},{PetSerialNew}) ORDER BY ItemSerial;";
        var rows = new List<PetRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new PetRow(Convert.ToInt32(reader[0]), Convert.ToInt32(reader[1]), Convert.ToInt32(reader[2])));
        return rows;
    }

    private static bool PetRowsMatch(string? json, PetRow[] want) =>
        json is not null && JsonSerializer.Deserialize<List<PetRow>>(json) is { } got && got.SequenceEqual(want);

    private sealed record OptionRow(string Name, string SkillKeyHex, int GameOption, int Qkey, int Wkey,
        int Ekey, int ChatWindow, int Rkey, int Qwer, int Skin);
    private const long OptionCharIndex = 9270101;
    private static readonly OptionRow OptionSeeded = new("ABOptA", new string('1', 40), 1, 2, 3, 4, 5, 6, 7, 8);
    private static readonly OptionRow OptionSent = new("ABOptA",
        string.Concat(Enumerable.Range(0xA0, 20).Select(b => b.ToString("X2"))), 11, 12, 13, 14, 15, 16, 1234, 17);

    private static async Task<OptionRow?> ReadOptionRow(OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Name,CONVERT(varchar(40),SkillKey,2),CAST(GameOption AS int),CAST(Qkey AS int)," +
            "CAST(Wkey AS int),CAST(Ekey AS int),CAST(ChatWindow AS int),CAST(Rkey AS int),QWERLevel,CAST(ChangeSkin AS int) " +
            "FROM dbo.OptionData WHERE CharacterIndex=" + OptionCharIndex + ";";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new OptionRow(Convert.ToString(reader[0]) ?? "", Convert.ToString(reader[1]) ?? "",
            Convert.ToInt32(reader[2]), Convert.ToInt32(reader[3]), Convert.ToInt32(reader[4]), Convert.ToInt32(reader[5]),
            Convert.ToInt32(reader[6]), Convert.ToInt32(reader[7]), Convert.ToInt32(reader[8]), Convert.ToInt32(reader[9]));
    }

    private static bool OptionMatches(string? json, OptionRow want) =>
        json is not null && JsonSerializer.Deserialize<OptionRow>(json)?.Equals(want) == true;

    private static bool SameSave(object? state, SaveTail want) => state is SaveTail got && got.Equals(want);    private static bool SaveJsonMatches(string? json, SaveTail want) =>
        json is not null && SameSave(JsonSerializer.Deserialize<SaveTail>(json), want);

    /// <summary>
    /// FavoriteWarpList 的一行（0xF0/01 收藏点整表替换写侧的终态单元）。
    /// 读侧按 (WarpSlot,WarpIndex,Name) 排序，数组字面量就按同序写 ⇒ 跨侧字符串相等才是真比较。
    /// </summary>
    private sealed record WarpRow(string name, int slot, int warp);

    private const long FixtureWarpIndex = 9270027;
    // 夹具先埋两条旧行：名字与写入集不同、槽位取大值。
    // ⇒ 「DELETE 没执行/按 Name 而非 CharacterIndex 删」会留下 ABWarpZ 两行，终态当场不符。
    private static readonly WarpRow[] WarpStale = [new("ABWarpZ", 91, 91), new("ABWarpZ", 92, 92)];
    private static readonly WarpRow[] WarpEntries = [new("ABWarpA", 1, 11), new("ABWarpA", 2, 12), new("ABWarpA", 3, 13)];

    private static bool WarpRowsMatch(object? state, WarpRow[] expected) =>
        state is List<WarpRow> rows && expected.SequenceEqual(rows);

    private static object? WarpRowsFrom(string json) => JsonSerializer.Deserialize<List<WarpRow>>(json);

    private static async Task<object?> ReadFavoriteWarpState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT Name,WarpSlot,WarpIndex FROM dbo.FavoriteWarpList WHERE CharacterIndex="
            + FixtureWarpIndex + " ORDER BY WarpSlot,WarpIndex,Name";
        var rows = new List<WarpRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new WarpRow(reader.GetString(0), Convert.ToInt32(reader.GetValue(1)), Convert.ToInt32(reader.GetValue(2))));
        return rows;
    }

    /// <summary>
    /// 0xF2/02 灵魂转换器购买终态 = 周购买计数 + 条目行。
    /// `MonsterSoulMissionInfo` 是 varbinary(32) ⇒ 读回字节后转 hex 入状态：
    /// 只要某一侧把这段当文本绑，0x00 截断或代码页改写都会直接变成字符串不等，不会被「看起来一样」吞掉。
    /// Account/Name 列是 nchar(20)（定宽补空格）—— 两侧同表同列，补位不是可比信息 ⇒ TrimEnd 掉，
    /// 但内容差异（少写字节、写错名）仍然看得见。
    /// </summary>
    private sealed record SoulItemRow(string account, string name, int level, int itemIndex, int slot, int serial,
        string missionHex, int state, long expire);
    private sealed record SoulState(int purchases, SoulItemRow[] items);
    private sealed record SoulEntry(int level, int itemIndex, int slot, int serial, byte[] mission, int state, long expire);

    private const long FixtureSoulIndex = 9270041;
    private const int SoulPurchasesBefore = 99;
    private const int SoulPurchasesAfter = 7;

    // 32B 任务位探针：0x00（文本绑会截断）、0x80/0xFF（代码页会改写）、0x27（原版其余字段是 '%s' 拼接，
    // 这段却走参数绑定 —— 单引号在里面必须原样存活）。
    private static byte[] SoulMissionProbe(int lead)
    {
        byte[] b = new byte[32];
        b[0] = (byte)lead; b[1] = 0x00; b[2] = 0x42; b[3] = 0x80; b[4] = 0xFF; b[5] = 0x27;
        for (int i = 6; i < 32; i++) b[i] = (byte)(lead + i);
        return b;
    }

    private static readonly SoulEntry[] SoulWrite =
    [
        new(4, 120, 2, 550001, SoulMissionProbe(0x41), 1, 1765000000),
        new(9, 121, 0, 550002, SoulMissionProbe(0x61), 3, 1765999999),
    ];
    // 夹具旧行：同一 CharacterIndex 下一条必须被 DELETE 带走。
    private static readonly SoulItemRow SoulStale = new("ABMSOld", "ABMSOld", 1, 1, 1, 1, "01020304", 1, 1);
    private static readonly SoulItemRow[] SoulStaleRow = [SoulStale];

    private static string SoulText(object value) => value is null or DBNull
        ? "<null>" : Convert.ToString(value)!.TrimEnd();

    private static string SoulHex(object value) => value switch
    {
        null or DBNull => "<null>",
        byte[] bytes => Convert.ToHexString(bytes),
        // 驱动若把 varbinary 当字符串交回来，原样带上可见前缀 —— 不静默转换，让差异暴露成状态不等。
        string text => "TEXT:" + text,
        _ => "OTHER:" + Convert.ToString(value),
    };

    private static SoulItemRow ReadSoulRow(IDataRecord r) => new(SoulText(r.GetValue(0)), SoulText(r.GetValue(1)),
        Convert.ToInt32(r.GetValue(2)), Convert.ToInt32(r.GetValue(3)), Convert.ToInt32(r.GetValue(4)),
        Convert.ToInt32(r.GetValue(5)), SoulHex(r.GetValue(6)), Convert.ToInt32(r.GetValue(7)),
        Convert.ToInt64(r.GetValue(8)));

    private static async Task<object?> ReadSoulState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        object? purchases = await Scalar(db,
            "SELECT CurrentlyPurchases FROM dbo.MonsterSoulConverterWeeklyPurchases WHERE CharacterIndex="
            + FixtureSoulIndex, ct);
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT Account,Name,MonsterSoulLevel,MonsterSoulItemIndex,MonsterSoulSlot,MonsterSoulSerial," +
            "MonsterSoulMissionInfo,MonsterMissionState,ExpireTime FROM dbo.MonsterSoulConverterItem WHERE CharacterIndex="
            + FixtureSoulIndex + " ORDER BY MonsterSoulLevel,MonsterSoulItemIndex";
        var rows = new List<SoulItemRow>();
        using (var reader = await cmd.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) rows.Add(ReadSoulRow(reader));
        // 无行时把计数原样报出来（0 行 ⇒ int.MinValue 之外的真实值也必须看得见）。
        int count = purchases is null or DBNull ? int.MinValue : Convert.ToInt32(purchases);
        return new SoulState(count, rows.ToArray());
    }

    private static bool SoulRowsMatch(object? state, SoulItemRow[] expected, int expectedPurchases) =>
        state is SoulState s && s.purchases == expectedPurchases && expected.SequenceEqual(s.items);

    /// <summary>写入集 → 期望行：账号/角色名取自请求 [10..20]/[21..31]，任务位按原版语义应为原始 32 字节的 hex。</summary>
    private static SoulItemRow[] SoulExpectedRows(SoulEntry[] written) =>
        written.Select(e => new SoulItemRow("ABMSellA", "ABMSellN", e.level, e.itemIndex, e.slot, e.serial,
            Convert.ToHexString(e.mission), e.state, e.expire)).ToArray();

    private static bool SoulStateMatches(string json, SoulEntry[] written, int expectedPurchases) =>
        SoulRowsMatch(JsonSerializer.Deserialize<SoulState>(json), SoulExpectedRows(written), expectedPurchases);

    /// <summary>
    /// 读账号十槽。列序 = GameID1..10 然后 CharacterIndex_1..10；NULL 记为 null，与原版
    /// `UPDATE ... SET GameID%d=NULL` 之后的落库形态对齐（原版把取不到的列当空串/-1，见 18781-18783、18804）。
    /// </summary>
    private static async Task<AccountSlots> ReadAccountSlots(OdbcConnection db, string account, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT " + string.Join(',', Enumerable.Range(1, 10).Select(i => "GameID" + i)) + "," +
            string.Join(',', Enumerable.Range(1, 10).Select(i => "CharacterIndex_" + i)) +
            $" FROM dbo.AccountCharacter WHERE Id={Sql(account)}";
        var names = new string?[10]; var indices = new long[10];
        using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) throw new InvalidOperationException("Fixture account row is absent.");
            for (int i = 0; i < 10; i++)
            { names[i] = reader.IsDBNull(i) ? null : reader.GetString(i); indices[i] = Convert.ToInt64(reader.GetValue(10 + i)); }
            if (await reader.ReadAsync(ct)) throw new InvalidOperationException("Fixture account row is duplicated.");
        }
        return new AccountSlots(names, indices);
    }

    // ---- 0x7C 个人商店族（读 / 登记物品 / 删除物品）的夹具与终态读数 ----
    // ---- 0x0F/04 WCoinP 扣减的终态读数 ----
    private const int CoinFixtureValue = 1000;      // 夹具的 WCoinP
    private const int GoblinFixtureValue = 333;     // 夹具的 GoblinPoint（与两币互不相同 ⇒ 三列错位当场红）
    private const int CoinCountFixture = 2;         // 夹具里 InventoryType=83 的行数（另插一行 84 当诱饵）
    private const int CoinNoRowSentinel = -999;     // 「无行」在终态里的可比较形态

    private static async Task<object?> ReadCoinState(NativeCase item, OdbcConnection db, CancellationToken ct) =>
        await Scalar(db, "SELECT ISNULL((SELECT WCoinP FROM dbo.CashShopData WHERE AccountID="
            + Sql(FixtureAccount) + ")," + CoinNoRowSentinel + ")", ct);

    private static int CoinFrom(string? json) =>
        json is null ? int.MinValue : JsonSerializer.Deserialize<int>(json);

    /// <summary>0xE0/32 的终态读数：把被入会成员的 `G_Name|G_Level|G_Status` 三元组拼成一个串
    /// （无行 ⇒ `|NONE|`）。用它同时钉住「`G_Level=1`、`G_Status=0` 是原版的字面量」这条一手判据。</summary>
    private static async Task<object?> ReadGuildMemberState(NativeCase item, OdbcConnection db, CancellationToken ct) =>
        await Scalar(db, "SELECT ISNULL((SELECT CONCAT('|', G_Name, '|', G_Level, '|', G_Status, '|')" +
            " FROM dbo.GuildMember WHERE Name=" + Sql(GuildJoinMember) + "), '|NONE|')", ct);

    // ---- 公会族（0xE0 建会/删会/入会/积分/公告）的例形常量与共用夹具/终态 ----
    //   命名纪律：每例一支**自己的**公会（缓存跨例存活 ⇒ 撞名会让后一例的建会支收到 result=3），
    //   会长名 = 公会名 + `K`，被入会成员名 = 公会名 + `M`。`G_Name` 列宽 varchar(8) ⇒ 前缀只用 6 字符。
    private const string GuildCreateName = "ABGD30";        // e0-30 被测建会帧自己建的公会
    private const string GuildCreateMaster = "ABGD30K";
    private const string GuildDeleteName = "ABGD31";        // e0-31 由前置帧建、被测量删掉
    private const string GuildDeleteMaster = "ABGD31K";
    private const string GuildScoreName = "ABGD37";         // e0-37 写积分
    private const string GuildScoreMaster = "ABGD37K";
    private const string GuildNoticeName = "ABGD38";        // e0-38 写公告
    private const string GuildNoticeMaster = "ABGD38K";
    private const int GuildCreateType = 3;                   // 建会帧 req[64] ⇒ G_Type 与帧[70] 回显
    private const int GuildScoreValue = 4242;                 // e0-37 写入的 G_Score（req[20..23]）
    private const string GuildNoticeText = "ABG38NOT";        // 公告正文 8 字符，NUL 之后还留一串 'T' 当探针
    private const string GuildNoticeHex = "41424733384e4f54"; // = ASCII(GuildNoticeText) 的 hex ⇒ e0-38 的判据
    /// <summary>建会帧 req[30..61] 的会徽填充（`0x20+i`）⇒ 库里 `G_Mark` 应当逐字节等于这 32 字节。
    /// 小写 hex：与 `CONVERT(varchar, varbinary, 2)` 同形，判决处仍按忽略大小写比较。</summary>
    private static readonly string GuildMarkHex = string.Concat(
        Enumerable.Range(30, 32).Select(i => ((byte)(0x20 + i)).ToString("x2")));

    /// <summary>例 id → 本例独占的公会名与会长名。非公会族例返回 null ⇒ 不走这条夹具分支。</summary>
    private static (string? Guild, string? Master) GuildFixtureFor(string id) => id switch
    {
        "e0-30-create" => (GuildCreateName, GuildCreateMaster),
        "e0-31-delete" => (GuildDeleteName, GuildDeleteMaster),
        "e0-32-join" => (GuildFixtureName, GuildMasterName),
        "e0-37-score" => (GuildScoreName, GuildScoreMaster),
        "e0-38-notice" => (GuildNoticeName, GuildNoticeMaster),
        _ => (null, null),
    };

    /// <summary>公会族的共用终态读数：一条串里同时给出「公会行的六个字段」与「会长那行成员的状态」，
    /// 缺行用 `G=NONE;` / `M=NONE;` 表态（⇒「删干净」与「没建成」两种成因一眼可分，也钉住零写入支）。
    /// <para>字段序 = `G=名,会长,积分,类型,公告hex,会徽hex;M=名,等级,状态;`。公告与会徽走 hex 而不是原文：
    /// 这两个字段正是「绑定长度」类缺陷的落点（截断、补零、把 0x00 当串尾、按 varchar 重编码）——
    /// 原文读数会把 `NUL + 尾巴` 与 `只有正文` 显示成同一个串，hex 不会。</para></summary>
    private static async Task<object?> ReadGuildState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        (string? guild, string? master) = GuildFixtureFor(item.Id);
        if (guild is null || master is null)
            throw new InvalidOperationException($"{item.Id}: ReadGuildState needs a guild fixture mapping.");
        return await Scalar(db,
            "SELECT ISNULL((SELECT CONCAT('G=', G_Name, ',', G_Master, ',', G_Score, ',', G_Type, ',', "
              + "CONVERT(varchar(120), CAST(ISNULL(G_Notice, '') AS varbinary(60)), 2), ',', "
              + "CONVERT(varchar(64), ISNULL(G_Mark, CONVERT(varbinary(32), '')), 2), ';')"
              + " FROM dbo.Guild WHERE G_Name=" + Sql(guild) + "), 'G=NONE;')"
              + " + ISNULL((SELECT CONCAT('M=', Name, ',', G_Level, ',', G_Status, ';')"
              + " FROM dbo.GuildMember WHERE Name=" + Sql(master) + "), 'M=NONE;')", ct);
    }

    // ---- 0x11/00 Gens 信息的夹具与终态 ----
    private const long FixtureGensIndex = 9270027;
    private const long GremoryAccountIndex = 4242001;         // 0xE5/03 夹具用的账号序号（与角色序号一起当 DELETE 的键）
    private const long GremoryCharacterIndex = 9270041;       // 0xE5/03 夹具用的角色序号（避开 9270027/28 那两族）
    private const string SnsName = "ABSNS01";                  // 0x24 夹具的 SNSData 键（列宽 varchar(10)）
    private const int ArtifactReplyLen = 3768;                 // 0x75/11 读回帧长（原版字面 0xEB8）
    private const int ArtifactBlobSize = 3710;                 // 原版 memset/取数的字节数（0xE7E）
    private const long ArtifactCharacterIndex = 9270051;       // 读腿夹具的角色序号（绑定实参 = req[48..55]）
    private const string GuildFixtureName = "ABGD32";          // 0xE0/32 夹具的公会名（列宽 varchar(8)）
    private const string GuildMasterName = "ABGD32K";         // 该公会的会长（`Guild.G_Master` 同名 ⇒ 落槽 0）
    private const string GuildJoinMember = "ABGD32M";         // 0xE0/32 的被入会成员名（全 suite 唯一 ⇒ 离线记录必 miss）
    private const string GensCharacter = "ABGensAA";
    private const int GensFamily = 1;
    private const int GensRowContribution = 500;

    private sealed record GensRow(string name, int family, int contribution);

    private static async Task<object?> ReadGensState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT Name,Family,ISNULL(Contribution,-1) FROM dbo.Gens_Rank WHERE CharacterIndex="
            + FixtureGensIndex + " ORDER BY Family,Name";
        var rows = new List<GensRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new GensRow(ShopText(reader.GetValue(0)), Convert.ToInt32(reader.GetValue(1)), Convert.ToInt32(reader.GetValue(2))));
        return rows;
    }

    private static bool GensRowsMatch(object? state, GensRow[] expected) =>
        state is List<GensRow> rows && expected.SequenceEqual(rows);

    private static bool GensJsonMatches(string? json, GensRow[] expected) =>
        json is not null && GensRowsMatch(JsonSerializer.Deserialize<List<GensRow>>(json), expected);

    /// <summary>
    /// Gens 终态的**值**判据刻意放在帧里（[48..51] Rank / [52..55] Contribution），库里只钉
    /// 「行数 + 键」—— 因为 `WZ_GetCharacterGensInfo` 自己就可能重排 Contribution/Rank，
    /// 把它当不变量会造出假红；两侧跑的是同一份过程，帧比较才是真判据。
    /// </summary>
    private static bool GensKeyMatches(object? state, int expectedRows) =>
        state is List<GensRow> rows && rows.Count == expectedRows
            && (expectedRows != 1 || (rows[0].name == GensCharacter && rows[0].family == GensFamily));

    private static bool GensKeyJsonMatches(string? json, int expectedRows) =>
        json is not null && GensKeyMatches(JsonSerializer.Deserialize<List<GensRow>>(json), expectedRows);

    // ---- 0x11/01·03·04·30 用的常量与 Gens_Reward 终态（2026-11-01 新增）----
    // 一个成员的家族 ⇒ WZ_GetCharacterGensInfo 给的 Rank；0x11/03 的「名次变没变」两条支全靠它。
    private const int GensRankSeeded = 1;
    private const int GensContributionAfter = 900;
    private const int GensRewardRankSeeded = 3;     // 夹具行的 Rank（update 支不得被改写 ⇒ 与请求里的值刻意不同）
    private const int GensRewardRankSent = 5;       // 0x11/30 请求 [36..39] 下发的 Rank（只在 INSERT 支落库）
    private const int GensRewardStatusBefore = 2;
    private const int GensRewardStatus = 7;

    private sealed record RewardRow(string name, int rank, int status);

    private static async Task<object?> ReadRewardState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT Name,ISNULL(Rank,-1),ISNULL(Status,-1) FROM dbo.Gens_Reward WHERE CharacterIndex="
            + FixtureGensIndex + " ORDER BY Name";
        var rows = new List<RewardRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new RewardRow(ShopText(reader.GetValue(0)), Convert.ToInt32(reader.GetValue(1)), Convert.ToInt32(reader.GetValue(2))));
        return rows;
    }

    private static bool RewardKeyMatches(object? state, int expectedRows) =>
        state is List<RewardRow> rows && rows.Count == expectedRows
            && (expectedRows != 1 || rows[0].name == GensCharacter);

    private static bool RewardKeyJsonMatches(string? json, int expectedRows) =>
        json is not null && RewardKeyMatches(JsonSerializer.Deserialize<List<RewardRow>>(json), expectedRows);

    /// <summary>
    /// 0x11/30 的终态判据：两支都必须只剩一行，且 <c>Rank</c> 的取值把支分开——
    /// 有行支走 UPDATE（只改 Status，Rank 仍是夹具的 <see cref="GensRewardRankSeeded"/>），
    /// 无行支走 INSERT（Rank 取请求里的 <see cref="GensRewardRankSent"/>）。
    /// 两支的 Status 同为 7 ⇒ 若把 Rank 判成一样，就等于把「走错支」判绿，所以 Rank 是这条例的鉴别子。
    /// </summary>
    private static bool RewardSavedMatches(string? json, bool hadRow)
    {
        if (json is null) return false;
        var expected = new RewardRow(GensCharacter, hadRow ? GensRewardRankSeeded : GensRewardRankSent, GensRewardStatus);
        return RewardRowsMatch(JsonSerializer.Deserialize<List<RewardRow>>(json), expected);
    }

    private static bool RewardRowsMatch(List<RewardRow>? rows, RewardRow expected) =>
        rows is not null && rows.Count == 1 && rows[0] == expected;

    // ---- 0x0B 改名的夹具与终态（2026-11-01 新增）----
    // 三个名字必须是**互不相同的 ASCII 字母数字**（`EnableSymbolsOnName=false` 时非字母数字会被在位实现先挡掉），
    // RenameSpaced 是**故意**带空格的那一支 —— 它测的就是「原版在拼 SQL 之前拒绝」这条腿。
    private const string RenameOld = "ABRenAA";
    private const string RenameTaken = "ABRenBB";
    private const string RenameFresh = "ABRenCC";
    private const string RenameGhost = "ABRenDD";
    private const string RenameSpaced = "AB RenC";

    private static async Task<object?> ReadRenameState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT Name FROM dbo.Character WHERE CharacterIndex IN ("
            + FixtureGensIndex + "," + (FixtureGensIndex + 1) + ") ORDER BY CharacterIndex";
        var names = new List<string>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) names.Add(ShopText(reader.GetValue(0)));
        return names;
    }

    private static bool RenameNames(object? state, string first, string second) =>
        state is List<string> names && names.Count == 2 && names[0] == first && names[1] == second;

    private static bool RenameJsonNames(string? json, string first, string second) =>
        json is not null && RenameNames(JsonSerializer.Deserialize<List<string>>(json), first, second);

    // ---- 0x0F/03 改名 + 扣两币的夹具与终态（2026-11-01 新增）----
    // 这一支的判据是**两条腿一起**的：帧里的状态位 + 库里的「两币余额」与「两个在盘角色名」。
    // 单看帧会漏掉「原版只把 SP 返回码 ==1 当不扣币」这条形状，单看库会漏掉回帧形状。
    private const int PointCFixtureValue = 500;     // 夹具的 WCoinC（与 P=1000 互不相同 ⇒ 两列错位当场红）

    /// <summary>
    /// `0x0F/03` 族的 schema 探针：这一支两条腿都靠原厂对象 ⇒ 一次问清「`CashShopData` 在不在、
    /// 两根币列齐不齐、`WZ_RenameCharacter` 过程在不在」。任一为 0 就是夹具产物而不是原版行为，
    /// 账面必须据此改写（与 `ee-06`/`80-`/`81-` 同一口径）。
    /// </summary>
    private const string RenamePointsProbe =
        "SELECT CONCAT('SHOPTABLE=', (SELECT COUNT(*) FROM sys.tables WHERE name='CashShopData'), " +
        "' COINS=', (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.CashShopData') " +
        "AND name IN ('WCoinP','WCoinC')), " +
        "' SP=', (SELECT COUNT(*) FROM sys.procedures WHERE name='WZ_RenameCharacter'))";

    private sealed record RenamePointsState(int CoinP, int CoinC, List<string> Names);

    private static async Task<object?> ReadRenamePointsState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        int coinP = CoinNoRowSentinel, coinC = CoinNoRowSentinel;
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandTimeout = 15;
            cmd.CommandText = "SELECT ISNULL((SELECT WCoinP FROM dbo.CashShopData WHERE AccountID="
                + Sql(FixtureAccount) + ")," + CoinNoRowSentinel + "), "
                + "ISNULL((SELECT WCoinC FROM dbo.CashShopData WHERE AccountID="
                + Sql(FixtureAccount) + ")," + CoinNoRowSentinel + ")";
            using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                coinP = Convert.ToInt32(reader.GetValue(0));
                coinC = Convert.ToInt32(reader.GetValue(1));
            }
        }
        var names = new List<string>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandTimeout = 15;
            cmd.CommandText = "SELECT Name FROM dbo.Character WHERE CharacterIndex IN ("
                + FixtureGensIndex + "," + (FixtureGensIndex + 1) + ") ORDER BY CharacterIndex";
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) names.Add(ShopText(reader.GetValue(0)));
        }
        return new RenamePointsState(coinP, coinC, names);
    }

    private static bool RenamePointsMatches(object? state, int coinP, int coinC, string first, string second) =>
        state is RenamePointsState s && s.CoinP == coinP && s.CoinC == coinC
            && s.Names.Count == 2 && s.Names[0] == first && s.Names[1] == second;

    private static bool RenamePointsJsonMatches(string? json, int coinP, int coinC, string first, string second) =>
        json is not null
        && RenamePointsMatches(JsonSerializer.Deserialize<RenamePointsState>(json), coinP, coinC, first, second);

    // ---- 0xEC 活动入场限次的夹具与终态（2026-11-01 新增）----
    // 七列写 1..7 各不相同 ⇒ 「按列名取值」只要错一列就当场红（旧实现正是「只读 5 列、偏移全错」）。
    private const string EntryName = "ABEntryA";
    private static readonly int[] EntrySeeded = [1, 2, 3, 4, 5, 6, 7];
    private static readonly string[] EntryColumnNames =
    [
        "EntryBloodCastle", "EntryChaosCastle", "EntryDevilSquare", "EntryDoubleGoer",
        "EntryImperialGuardian", "EntryIllusionTemple", "EntryBattleBoss",
    ];

    /// <summary>读回那七列（无行 ⇒ 空表）。第八列 `EntryMazeOfDimensions` 由 <see cref="EntryColumnProbe"/> 单独记账。</summary>
    private static async Task<object?> ReadEntryState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT " + string.Join(',', EntryColumnNames) + " FROM dbo.EventEntryLimit "
            + "WHERE CharacterIndex=" + FixtureGensIndex;
        var values = new List<int>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            for (int i = 0; i < EntryColumnNames.Length; i++)
                values.Add(reader.IsDBNull(i) ? -1 : Convert.ToInt32(reader.GetValue(i)));
        return values;
    }

    /// <summary>发行备份里 `EventEntryLimit` 到底有几根 `Entry%` 列（7 = 线上脚本形状，8 = 带 MazeOfDimensions）。</summary>
    private const string EntryColumnProbe =
        "SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.EventEntryLimit') AND name LIKE 'Entry%'";

    /// <summary>
    /// `0xEE` 族的 schema 探针：一次同时回答「`T_MU2003_EVENT` 在不在」与「发行备份里到底有没有 `T_BLOOD_CASTLE`」。
    /// 后者是 `0xEE/06`（血堡石）抬不抬进对拍的前置问题 —— 线上 MuOnline 脚本只有 `RankingBloodCastle`，
    /// 若 `.BAK` 恢复出来的库里也没这张表，抬上去只会两侧一起走「表不存在」的错误路径 = 空转。
    /// </summary>
    private const string BloodCastleProbe =
        "SELECT CONCAT('EVENT=', (SELECT COUNT(*) FROM sys.tables WHERE name='T_MU2003_EVENT'), " +
        "' BLOOD=', (SELECT COUNT(*) FROM sys.tables WHERE name='T_BLOOD_CASTLE'))";

    private static bool EntryValuesMatch(object? state, int[] expected) =>
        state is List<int> values && values.SequenceEqual(expected);

    private static bool EntryJsonMatches(string? json, int[] expected) =>
        json is not null && EntryValuesMatch(JsonSerializer.Deserialize<List<int>>(json), expected);

    // ---- 0x75/01 神器整表替换的夹具与终态（2026-11-01 新增）----
    private const string ArtifactName = "ABArtfAA";

    /// <summary>25B 神器 blob：每条都含 0x00/0xFF/0x80/0x27 四种"文本绑定必出事"的字节，且逐条不同。</summary>
    private static byte[] ArtifactBlob(int index)
    {
        var b = new byte[25];
        for (int i = 0; i < b.Length; i++) b[i] = (byte)(0x30 + index * 7 + i * 3);
        b[0] = 0x00; b[5] = 0xFF; b[11] = 0x80; b[17] = 0x27;
        return b;
    }

    private sealed record ArtifactRow(int slot, int group, int level, int color, string blob);

    private static ArtifactRow ArtifactRowAt(int slot, int group, int level, int color, int blobIndex) =>
        new(slot, group, level, color, Convert.ToHexString(ArtifactBlob(blobIndex)));

    /// <summary>预置的三行（slot 0/1/2，PK 是 CharacterIndex+Slot ⇒ 槽位必须互不相同）。</summary>
    private static ArtifactRow[] ArtifactSeededRows() => new[]
    {
        ArtifactRowAt(0, 1, 7, 1, 0), ArtifactRowAt(1, 1, 7, 2, 1), ArtifactRowAt(2, 2, 7, 3, 2),
    };

    private static async Task<object?> ReadArtifactState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT Slot, ISNULL(GroupIndex,-1), ISNULL(ArtifactLevel,-1), ISNULL(ArtifactColor,-1), "
            + "ItemInfo FROM dbo.ArtifactSystem WHERE CharacterIndex="
            + FixtureGensIndex + " ORDER BY Slot";
        var rows = new List<ArtifactRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new ArtifactRow(Convert.ToInt32(reader.GetValue(0)), Convert.ToInt32(reader.GetValue(1)),
                Convert.ToInt32(reader.GetValue(2)), Convert.ToInt32(reader.GetValue(3)),
                reader.GetValue(4) is byte[] blob ? Convert.ToHexString(blob) : ""));
        return rows;
    }

    private static bool ArtifactMatches(object? state, ArtifactRow[] expected) =>
        state is List<ArtifactRow> rows && rows.SequenceEqual(expected);

    private static bool ArtifactJsonMatches(string? json, ArtifactRow[] expected) =>
        json is not null && ArtifactMatches(JsonSerializer.Deserialize<List<ArtifactRow>>(json), expected);

    // ---- 0x18/34 与 0x27/02 周期道具 upsert 的夹具与终态（2026-11-01 新增）----
    // 一整段自有的序列号：既当探针数据，也让每例能把自己的行清干净（两张表同构，可复用同一批号）。
    private const int PeriodSerial1 = 9271001;     // 预置已存在 ⇒ 走 UPDATE 支
    private const int PeriodSerial2 = 9271002;     // 没有 ⇒ 走 INSERT 支
    private const int PeriodSerial3 = 9271003;     // 没有 ⇒ 第二条 INSERT（验 8B 步长）
    private const int PeriodicTimeSeeded = 1000;   // 与三条下发的 time 都不同

    // ---- 0x80/0x81/0x82 攻城读族的夹具与探针（2026-11-01 新增）----
    // 两张表：`MuCastle_DATA`（PK = MAP_SVR_GROUP）· `MuCastle_NPC`（**没有任何索引** ⇒ 行序 = 插入序，
    // 两侧同一段夹具 INSERT 才有可比性）。用两个自有组号，互不串味：`SiegeGroup` 有城堡行 + 2 条 NPC 行；
    // `SiegeGroupFresh` 两支都清空，专门量 `WZ_CS_GetCastleTotalInfo` 的「无行即自建」支（SP 体内 IF NOT EXISTS
    // ⇒ INSERT 今天那行 + `FIRST_CREATE=1` ⇒ 这一支**永远有行**，所谓「无行」在原版不存在）。
    private const int SiegeGroup = 97;
    private const int SiegeGroupFresh = 98;
    private const string SiegeOwnerGuild = "ABSiegeA";                  // 8 字节宽、全 ASCII ⇒ GBK 编码不会变 '?'
    private const string SiegeStartDate = "'2026-03-04 00:00:00'";      // 固定日期 ⇒ 帧里 6 个 DATEPART 字节是确定值
    private const string SiegeEndDate = "'2026-03-18 00:00:00'";
    public const int SiegeSYear = 2026, SiegeSMonth = 3, SiegeSDay = 4, SiegeEYear = 2026, SiegeEMonth = 3, SiegeEDay = 18;
    public const int SiegeTaxChaos = 10, SiegeTaxStore = 20, SiegeTaxHunt = 30;
    // MONEY 故意带小数：`money` 的原生存法是「放大 10000 的 i64」(1234567800)，而本实现走
    // `Convert.ToInt64(decimal)` ⇒ 截断成 123456 ⇒ 帧里这 8 字节是**两种读法的判别位**，一跑就判得出。
    public const string SiegeMoneySql = "123456.78";
    public const long SiegeMoneyRaw = 1234567800, SiegeMoneyTruncated = 123456;
    // 两条 NPC 行：九个字段两两不同 ⇒ 任何一列错位/步长错都当场红
    public readonly record struct SiegeNpc(int Number, int Index, int Df, int Rg, int MaxHp, int Hp, int X, int Y, int Dir)
    {
        /// <summary>按 0x82/0x81 的 28B 记录布局读回（`off` = 记录起点：0x82 是 28，0x81 是 72+28i）。</summary>
        public bool Matches(byte[] f, int off) =>
            System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(off, 4)) == Number
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(off + 4, 4)) == Index
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(off + 8, 4)) == Df
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(off + 12, 4)) == Rg
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(off + 16, 4)) == MaxHp
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(off + 20, 4)) == Hp
            && f[off + 24] == X && f[off + 25] == Y && f[off + 26] == Dir;
    }

    public static readonly SiegeNpc[] SiegeNpcRows =
        [new(11, 22, 33, 44, 555, 444, 5, 6, 7), new(12, 23, 34, 45, 666, 555, 8, 9, 10)];

    /// <summary>攻城读族的 schema 探针：两张表 + 两支 SP 到底在不在发行备份里（`1234` 之外还分得出缺哪一件）。</summary>
    private const string SiegeProbe =
        "SELECT CONCAT('DATA=', (SELECT COUNT(*) FROM sys.tables WHERE name='MuCastle_DATA'), " +
        "' NPC=', (SELECT COUNT(*) FROM sys.tables WHERE name='MuCastle_NPC'), " +
        "' SP=', (SELECT COUNT(*) FROM sys.procedures WHERE name IN ('WZ_CS_GetCastleTotalInfo','WZ_CS_GetCastleNpcInfo')))";

    /// <summary>读「自建支」那个组（98）在 `MuCastle_DATA` 里的行数 ⇒ `*-first` 两支用它钉 SP 真的插了一行。</summary>
    private static async Task<object?> ReadSiegeFreshRow(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT COUNT(*) FROM dbo.MuCastle_DATA WHERE MAP_SVR_GROUP=" + SiegeGroupFresh;
        using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new List<int> { Convert.ToInt32(reader.GetValue(0)) };
    }


    private sealed record PeriodRow(int serial, int time);

    /// <summary>按表名读回那三根序列号的行（`Time` NULL ⇒ -1，与原版 atoi 空串同值）。</summary>
    private static async Task<object?> ReadPeriodicState(string table, NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT ItemSerial, ISNULL(Time,-1) FROM dbo." + table + " WHERE ItemSerial IN ("
            + PeriodSerial1 + "," + PeriodSerial2 + "," + PeriodSerial3 + ") ORDER BY ItemSerial";
        var rows = new List<PeriodRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new PeriodRow(Convert.ToInt32(reader.GetValue(0)), Convert.ToInt32(reader.GetValue(1))));
        return rows;
    }

    private static bool PeriodicMatches(object? state, (int Serial, int Time)[] expected) =>
        state is List<PeriodRow> rows
            && rows.Count == expected.Length
            && expected.All(e => rows.Any(r => r.serial == e.Serial && r.time == e.Time));

    private static bool PeriodicJsonMatches(string? json, (int Serial, int Time)[] expected) =>
        json is not null && PeriodicMatches(JsonSerializer.Deserialize<List<PeriodRow>>(json), expected);

    /// <summary>把预期终态序列化成 capture 用的同一种 JSON（零回帧例的反证登记表要的是字符串）。</summary>
    private static string PeriodicJson((int Serial, int Time)[] rows) =>
        JsonSerializer.Serialize(rows.Select(r => new PeriodRow(r.Serial, r.Time)).ToList());

    /// <summary>造一个与 <see cref="ReadPeriodicState"/> 同形状的状态，用来反证判据本身分不分得开。</summary>
    private static object PeriodicRows((int Serial, int Time)[] rows) =>
        rows.Select(r => new PeriodRow(r.Serial, r.Time)).ToList();

    private const long FixtureShopIndex = 9270027;
    private const string ShopAccount = FixtureAccount;

    // ---- 0xEE 事件筹码的夹具与终态（2026-11-01 新增）----
    private const string ChipsAccount = FixtureAccount;
    private const int ChipsSeeded = 5;
    /// <summary>
    /// `ee-01-norow` 的期望终态行数 = **1**。★ 这是实测值不是推断：先前按线上 `MuOnline Create Script.sql`
    /// 的 DDL（除 AccountID 外全 NOT NULL 且无默认值）判断「原版那条只写 AccountID 的 INSERT 必然失败 ⇒ 0 行」，
    /// 真跑（`20261101-023239_6def8d`）两侧都落成了 1 行、`EventChips=0`、`Check_Code='0'`
    /// ⇒ **发行备份里这张表的列带默认值，与线上脚本那份 DDL 不一致**（又一条「备份 schema ≠ 脚本 schema」，
    /// 与 `07-00` 的 `WZ_GetItemSerial` 同性质）。账面按实测走，不按脚本走。
    /// </summary>
    private const int ChipsNoRowTerminal = 1;

    private sealed record ChipsRow(int chips, string code);

    private static async Task<object?> ReadChipsState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT EventChips, LTRIM(RTRIM(Check_Code)) FROM dbo.T_MU2003_EVENT "
            + "WHERE AccountID=" + Sql(ChipsAccount) + " ORDER BY AccountID";
        var rows = new List<ChipsRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new ChipsRow(Convert.ToInt32(reader.GetValue(0)), Convert.ToString(reader.GetValue(1)) ?? ""));
        return rows;
    }

    private static int ChipsRowCount(object? state) => state is List<ChipsRow> rows ? rows.Count : -1;

    private static int ChipsJsonCount(string? json) =>
        json is null ? -1 : ChipsRowCount(JsonSerializer.Deserialize<List<ChipsRow>>(json));

    private static bool ChipsRowMatches(object? state, int chips, string code) =>
        state is List<ChipsRow> rows && rows.Count == 1 && rows[0] == new ChipsRow(chips, code);

    private static bool ChipsJsonMatches(string? json, int chips, string code) =>
        json is not null && ChipsRowMatches(JsonSerializer.Deserialize<List<ChipsRow>>(json), chips, code);

    // ---- 0xEE/06 血堡石（表 `T_BLOOD_CASTLE`，2026-11-01 新增）----
    private const int BloodSeeded = 3;

    /// <summary>读血堡石计数。**只在表存在的两支里用**（`ee-06-missing` 不声明 State ⇒ 不碰这张不存在的表）。</summary>
    private static async Task<object?> ReadBloodState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT ISNULL(StoneCount,-1) FROM dbo.T_BLOOD_CASTLE WHERE AccountID="
            + Sql(ChipsAccount) + " ORDER BY AccountID";
        var values = new List<int>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) values.Add(Convert.ToInt32(reader.GetValue(0)));
        return values;
    }

    private const string ShopCharacter = "ABSellAA";
    private const string ShopLabel = "AB Shop";
    private const int ShopStatusValue = 3;
    private const int ShopSlotCount = 20;
    private const int ShopSlotSize = 144;
    private const int ShopBlobSize = ShopSlotCount * ShopSlotSize;   // 2880
    private const int ShopWrittenSlot = 5;   // 0x7C/01 写入的槽
    private const int ShopClearedSlot = 3;   // 0x7C/02 抹掉的槽
    private const int ShopClearedSlot2 = 12; // 0x7C/02b 抹掉另一个槽（证明抹除形状不是「恰好落在槽 3」）
    // 原版抹一个槽的逐字节形状（本轮 7c-02 首跑判出，生产件同名常量 = CPersonalShopHandler.EraseSlot）：
    // 前 129 字节 0xFF、[129..131] 三个字节不碰、末 12 字节清 0。
    private const int ShopEraseFill = 129;
    private const int ShopEraseZeroOffset = 132;
    private const int ShopEraseZeroLength = 12;

    /// <summary>
    /// 2880B 槽区夹具：每槽首 dword = 槽号（原版按它判「槽位已用」= `0..19`），其余字节按 `s*7+i` 递增
    /// ⇒ 二十个槽合起来必然覆盖 0x00/0x27/0x80/0xFF 这些「按文本绑就会出事」的值。
    /// </summary>
    private static byte[] ShopBlob()
    {
        var b = new byte[ShopBlobSize];
        for (int s = 0; s < ShopSlotCount; s++)
        {
            int o = s * ShopSlotSize;
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o, 4), s);
            for (int i = 4; i < ShopSlotSize; i++) b[o + i] = (byte)(s * 7 + i);
        }
        return b;
    }

    /// <summary>0x7C/01 请求里的 144B 槽块（首 dword 就是 Slot —— 原版二者同起点）。</summary>
    private static byte[] ShopWriteBlock(int slot)
    {
        var b = new byte[ShopSlotSize];
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(0, 4), slot);
        for (int i = 4; i < ShopSlotSize; i++) b[i] = (byte)(0xA0 + i);
        return b;
    }

    /// <summary>按「抹掉某槽 / 写入某槽」算出期望槽区 hex —— 三条 0x7C 例共用一个真值来源。</summary>
    private static string ShopBlobHex(int? clearedSlot = null, int? writtenSlot = null)
    {
        byte[] b = ShopBlob();
        if (clearedSlot is int c)
        {
            b.AsSpan(c * ShopSlotSize, ShopEraseFill).Fill(0xFF);
            Array.Clear(b, c * ShopSlotSize + ShopEraseZeroOffset, ShopEraseZeroLength);
        }
        if (writtenSlot is int w) Array.Copy(ShopWriteBlock(w), 0, b, w * ShopSlotSize, ShopSlotSize);
        return Convert.ToHexString(b);
    }

    private sealed record ShopRow(string account, string name, string shopName, int status, string itemsHex);

    private static string ShopText(object value) =>
        value is null or DBNull ? "<null>" : Convert.ToString(value)!.TrimEnd();

    private static string ShopHex(object value) => value switch
    {
        null or DBNull => "<null>",
        byte[] bytes => Convert.ToHexString(bytes),
        // 驱动若把 varbinary 当字符串交回来，原样带前缀 —— 不静默转换，让差异暴露成状态不等。
        string text => "TEXT:" + text,
        _ => "OTHER:" + Convert.ToString(value),
    };

    private static async Task<object?> ReadShopState(NativeCase item, OdbcConnection db, CancellationToken ct)
    {
        using var cmd = db.CreateCommand(); cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT Account,Name,ISNULL(ShopName,''),ISNULL(Status,-1),Items" +
            " FROM dbo.PersonalShopRenewalList WHERE CharacterIndex=" + FixtureShopIndex + " ORDER BY Account,Name";
        var rows = new List<ShopRow>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new ShopRow(ShopText(reader.GetValue(0)), ShopText(reader.GetValue(1)),
                ShopText(reader.GetValue(2)), Convert.ToInt32(reader.GetValue(3)), ShopHex(reader.GetValue(4))));
        return rows;
    }

    private static bool ShopRowsMatch(object? state, string expectedBlobHex) =>
        state is List<ShopRow> rows && rows.Count == 1
            && rows[0] == new ShopRow(ShopAccount, ShopCharacter, ShopLabel, ShopStatusValue, expectedBlobHex);

    private static bool ShopJsonMatches(string? json, string expectedBlobHex) =>
        json is not null && ShopRowsMatch(JsonSerializer.Deserialize<List<ShopRow>>(json), expectedBlobHex);

    private static string ShopRowJson(string blobHex) =>
        JsonSerializer.Serialize(new List<ShopRow> { new(ShopAccount, ShopCharacter, ShopLabel, ShopStatusValue, blobHex) });

    private static async Task<DeleteState> ReadDeleteState(OdbcConnection db, CancellationToken ct)
    {
        AccountSlots slots = await ReadAccountSlots(db, FixtureAccount, ct);
        int remaining = Convert.ToInt32(await Scalar(db,
            $"SELECT COUNT(*) FROM dbo.Character WHERE AccountID={Sql(FixtureAccount)} AND Name='ABDelAA'", ct));
        return new DeleteState(slots.names, slots.indices, remaining);
    }

    private static async Task<string?> CaptureCaseState(NativeCase item, string side, CancellationToken ct)
    {
        if (item.State is null) return null;
        using var db = Open(CaseDatabase(side));
        return JsonSerializer.Serialize(await item.State(item, db, ct));
    }

    private static bool ValidateDeleteState(NativeCase item, string? json)
    {
        if (json is null) return false;
        var state = JsonSerializer.Deserialize<DeleteState>(json);
        if (state is null || state.names.Length != 10 || state.indices.Length != 10 || state.charactersRemaining != 0) return false;
        for (int i = 0; i < 10; i++)
        {
            string? expected = i == 9 ? null : item.Id == "03-hole2" && i == 0 ? "ABKeepBB" : "";
            long index = item.Id == "03-hole2" && i == 0 ? 9270028 : -1;
            if (state.names[i] != expected || state.indices[i] != index) return false;
        }
        return true;
    }
}
