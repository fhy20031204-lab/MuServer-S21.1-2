using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>
/// Batch U（U 轮 2026-10-25）：部署配置面 —— 连接串两条路径、口令脱敏、ini 键读写与缺省。
/// <para><b>纯度约定</b>：全部是纯函数 / 字符串 / INI 解析断言，**不建任何真连接**
/// （<see cref="DbConnectionString.Build"/> 只拼串；探针属宿主行为，不在此测）。</para>
/// </summary>
internal static class SelfTestBatchU
{
    public static void Run()
    {
        // ── ① 直接构造 options 的代码默认仍为直接连接 ───────────────────────
        var defaultOptions = new DataServerOptions
        {
            OdbcDsn = "MuOnline",
            DbUser = "sa",
            DbPassword = "",
            Database = "MuOnline",
        };
        Assert(!DbConnectionString.UsesDsn(defaultOptions),
            "Batch U: 直接构造 options 时 DbUseDsn 默认 false");
        Assert(DbConnectionString.Build(defaultOptions)
               == "Driver={SQL Server};Server=127.0.0.1;Database=MuOnline;UID=sa;PWD=;",
            "Batch U: 直接连接串 = Driver={SQL Server};Server=..;Database=..;UID=..;PWD=..;");
        Assert(!DbConnectionString.Build(defaultOptions).Contains("DSN=", StringComparison.Ordinal),
            "Batch U: 缺省串里不得出现 DSN=");

        // ── ①·B UID 与 PWD 皆空 ⇒ 集成认证（发行包 ini 就没有 USER/PASS 键）─────────
        var integrated = defaultOptions with { DbUser = "", DbPassword = "" };
        Assert(DbConnectionString.Integrated(integrated),
            "Batch U: UID/PWD 双空判为集成认证（不能拼出 UID=;PWD=; 去走 SQL 认证）");
        Assert(DbConnectionString.Build(integrated)
               == "Driver={SQL Server};Server=127.0.0.1;Database=MuOnline;Trusted_Connection=yes;",
            "Batch U: 空凭据串 = …;Trusted_Connection=yes;（原版部署形态）");
        Assert(!DbConnectionString.Build(integrated).Contains("UID=", StringComparison.Ordinal),
            "Batch U: 集成认证串里不得再有 UID=/PWD=");
        Assert(DbConnectionString.Describe(integrated).EndsWith(" auth=integrated", StringComparison.Ordinal)
               && DbConnectionString.Describe(defaultOptions).EndsWith(" auth=sql", StringComparison.Ordinal),
            "Batch U: 启动日志要能区分集成/SQL 认证（别把集成认证报成空口令）");
        // 只给 UID 或只给 PWD 之一 ⇒ 仍按 SQL 认证（不静默降级成集成）
        Assert(!DbConnectionString.Integrated(defaultOptions with { DbUser = "", DbPassword = "x" })
               && !DbConnectionString.Integrated(defaultOptions),
            "Batch U: 只缺一半凭据时不判集成认证");
        Assert(DbConnectionString.Build(defaultOptions with { DbUser = "", DbPassword = "x" })
                   .Contains("PWD=x;", StringComparison.Ordinal),
            "Batch U: 只有口令时仍拼 UID=;PWD=x;（空 UID 不触发集成认证）");

        // ── ② DSN 路径及显式数据库覆盖 ───────────────────────────────────────
        var dsnOptions = defaultOptions with { DbUseDsn = true };
        const string legacy = "DSN=MuOnline;UID=sa;PWD=;Database=MuOnline;";
        Assert(DbConnectionString.UsesDsn(dsnOptions), "Batch U: DbUseDsn=1 ⇒ 走 DSN 路径");
        Assert(DbConnectionString.Build(dsnOptions) == "DSN=MuOnline;UID=sa;PWD=;",
            "Batch U: DSN 路径默认不附加 Database 覆盖项");
        var dsnWithExplicitDatabase = dsnOptions with { DsnDatabaseOverride = true };
        Assert(DbConnectionString.Build(dsnWithExplicitDatabase) == legacy,
            "Batch U: 显式 DsnDatabaseOverride 保留旧 DSN+Database 串");
        Assert(new SqlConnectionFactory(dsnWithExplicitDatabase).ConnectionString == legacy,
            "Batch U: SqlConnectionFactory.ConnectionString 也走 DSN 串");
        Assert(!DbConnectionString.Build(dsnOptions).Contains("Driver=", StringComparison.Ordinal),
            "Batch U: DSN 串里不得混入 Driver=");
        Assert(!DbConnectionString.UsesDsn(dsnOptions with { DbUseDsn = false }),
            "Batch U: DbUseDsn=0 时即使 DataServerODBC 有值也不走 DSN");

        // 带口令时仍不止一处语义变化：只在 PWD 段体现。
        var dsnWithPwd = dsnWithExplicitDatabase with { DbPassword = "s3cret" };
        Assert(DbConnectionString.Build(dsnWithPwd) == "DSN=MuOnline;UID=sa;PWD=s3cret;Database=MuOnline;",
            "Batch U: DSN 路径口令原样落在 PWD 段（不改写、不转义）");

        // ── ③ 拼串路径：Driver/Server/Database 齐备且不含 DSN= ───────────────
        var driverOptions = defaultOptions with { DbServer = "10.1.2.3", DbDriver = "SQL Server" };
        string driverString = DbConnectionString.Build(driverOptions);
        Assert(!DbConnectionString.UsesDsn(driverOptions), "Batch U: 缺省形态走拼串路径");
        Assert(driverString == "Driver={SQL Server};Server=10.1.2.3;Database=MuOnline;UID=sa;PWD=;",
            "Batch U: 无 DSN 串 = Driver={..};Server=..;Database=..;UID=..;PWD=..;");
        Assert(driverString.Contains("Driver={SQL Server}", StringComparison.Ordinal), "Batch U: 无 DSN 串含 Driver={SQL Server}");
        Assert(driverString.Contains("Server=10.1.2.3", StringComparison.Ordinal), "Batch U: 无 DSN 串含 Server=DbServer");
        Assert(driverString.Contains("Database=MuOnline", StringComparison.Ordinal), "Batch U: 无 DSN 串含 Database=..");
        Assert(!driverString.Contains("DSN=", StringComparison.Ordinal), "Batch U: 无 DSN 串不含 DSN=");

        var dsnAlias = dsnWithExplicitDatabase with { OdbcDsn = "MU_Test_DSN", Database = "ShardAlias" };
        Assert(DbConnectionString.Build(dsnAlias) == "DSN=MU_Test_DSN;UID=sa;PWD=;Database=ShardAlias;",
            "Batch U: DSN 名与显式数据库别名可以不同");

        // 空白 OdbcDsn（"   "）与空串同向；空 DbDriver 回退缺省驱动名。
        Assert(!DbConnectionString.UsesDsn(dsnOptions with { OdbcDsn = "   " }),
            "Batch U: 空白 DataServerODBC 视为未配置（走无 DSN 路径）");
        Assert(DbConnectionString.DriverName(dsnOptions with { DbDriver = "" }) == "SQL Server",
            "Batch U: DbDriver 为空 ⇒ 缺省 SQL Server");
        Assert(DbConnectionString.DriverName(dsnOptions with { DbDriver = "{ODBC Driver 18 for SQL Server}" })
               == "ODBC Driver 18 for SQL Server",
            "Batch U: DbDriver 自带花括号时不再重复加括号");
        Assert(DbConnectionString.Build(dsnOptions with { OdbcDsn = "", DbDriver = "ODBC Driver 18 for SQL Server" })
               == "Driver={ODBC Driver 18 for SQL Server};Server=127.0.0.1;Database=MuOnline;UID=sa;PWD=;",
            "Batch U: 无 DSN 串按自定义驱动名组装（花括号只出现一层）");

        // ── ③ 口令脱敏：PWD=abc → PWD=***，且原串不被改 ──────────────────────
        string secret = "DSN=MuOnline;UID=sa;PWD=abc;Database=MuOnline;";
        string before = new string(secret.AsSpan());
        string redacted = DbConnectionString.Redact(secret);
        Assert(redacted.Contains("PWD=***", StringComparison.Ordinal), "Batch U: 脱敏后出现 PWD=***");
        Assert(!redacted.Contains("abc", StringComparison.Ordinal), "Batch U: 脱敏后口令字符不得残留");
        Assert(string.Equals(secret, before, StringComparison.Ordinal), "Batch U: 脱敏不改入参（原串逐字未变）");
        Assert(DbConnectionString.Redact("DSN=x;UID=sa;PWD=abc;Database=MuOnline;")
               == "DSN=x;UID=sa;PWD=***;Database=MuOnline;",
            "Batch U: 脱敏只动 PWD 段，其余键值逐字保留");
        Assert(DbConnectionString.Redact("PWD=abc") == "PWD=***", "Batch U: 串首 PWD=abc ⇒ PWD=***");
        Assert(DbConnectionString.Redact("DSN=x;PWD=abc") == "DSN=x;PWD=***",
            "Batch U: 串尾无分号也能整段替换（不会把尾巴吃掉）");
        Assert(DbConnectionString.Redact("capture-only://no-db") == "capture-only://no-db",
            "Batch U: 无 PWD 段的串原样返回（NullDbConnectionFactory 的连接串）");
        Assert(DbConnectionString.Redact("").Length == 0, "Batch U: 空串脱敏不抛");

        // 探针 / 启动日志里的路径描述绝不带凭据。
        Assert(DbConnectionString.Describe(dsnOptions) == "dsn=MuOnline auth=sql",
            "Batch U: DSN 路径描述 = dsn=MuOnline + 认证形态");
        Assert(DbConnectionString.Describe(driverOptions) == "driver={SQL Server} server=10.1.2.3 database=MuOnline auth=sql",
            "Batch U: 无 DSN 路径描述含 driver/server/database");
        Assert(!DbConnectionString.Describe(dsnWithPwd).Contains("s3cret", StringComparison.Ordinal),
            "Batch U: 路径描述不含口令");

        // ── ④ ini 键解析：读到值 + 缺键缺省 ─────────────────────────────────
        string dir = Path.Combine(Path.GetTempPath(), "MuServer.DataServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string iniPath = Path.Combine(dir, "DataServer.ini");
            File.WriteAllText(iniPath, string.Join("\n", new[]
            {
                "[DataServerInfo]",
                "DataServerODBC = ",
                "DbDriver = \"ODBC Driver 18 for SQL Server\"",
                "DbServer = 10.9.8.7",
                "DbDatabase = MuOnline",
                "DbUser = sa",
                "DbPassword = ",
                "CaptureOnly = 0",
                "UseControlIP = 0",
                "ItemDropLimitPath=\"..\\Data\\Item\\ItemDropLimit.xml\"",
                "RestoreDay = 2",
                "RestoreHour = 3",
                "RestoreMinute = 40",
                "",
            }));

            DataServerOptions loaded = DataServerOptions.Load(iniPath);
            Assert(loaded.OdbcDsn.Length == 0, "Batch U: ini 里 DataServerODBC 留空 ⇒ OdbcDsn 为空（走无 DSN 路径）");
            Assert(loaded.DbDriver == "ODBC Driver 18 for SQL Server", "Batch U: DbDriver 读取并剥双引号");
            Assert(loaded.DbServer == "10.9.8.7" && loaded.Database == "MuOnline" && loaded.DbUser == "sa",
                "Batch U: DbServer/DbDatabase/DbUser 读取");
            Assert(loaded.DbPassword.Length == 0, "Batch U: DbPassword 留空 ⇒ 空（部署机填）");
            Assert(!loaded.CaptureOnly, "Batch U: CaptureOnly = 0 读成 false（交付态 = 真写库）");
            Assert(!loaded.UseControlIp, "Batch U: UseControlIP = 0 读成 false（准入控制关闭）");
            Assert(loaded.ItemDropLimitPath == "..\\Data\\Item\\ItemDropLimit.xml",
                "Batch U: ItemDropLimitPath 读取并剥双引号");
            Assert(loaded.RestoreDay == 2 && loaded.RestoreHour == 3 && loaded.RestoreMinute == 40,
                "Batch U: RestoreDay/RestoreHour/RestoreMinute 读取");
            Assert(loaded.RestoreOfflineTimeoutSeconds == ((2 * 24 + 3) * 60 + 40) * 60,
                "Batch U: RestoreOffline 秒数 = ((Hour + Day*24)*60 + Minute)*60");

            // 缺键 ⇒ 原版缺省（CaptureOnly/UseControlIP 走代码默认 true，Restore* = 0，DbDriver = SQL Server）。
            string missingPath = Path.Combine(dir, "absent.ini");
            bool rejectedMissing = false;
            try { DataServerOptions.Load(missingPath); }
            catch (FileNotFoundException error)
            { rejectedMissing = error.FileName == missingPath && error.Message.Contains("DataServer.ini.template"); }
            Assert(rejectedMissing, "DS27-01: missing ini fails explicitly with the template and config path");
            string defaultsPath = Path.Combine(dir, "defaults.ini");
            File.WriteAllText(defaultsPath, "[DataServerInfo]\n");
            DataServerOptions defaults = DataServerOptions.Load(defaultsPath);
            Assert(defaults.RestoreDay == 0 && defaults.RestoreHour == 0 && defaults.RestoreMinute == 0,
                "Batch U: 缺 Restore* 键 ⇒ 0（原版缺省）");
            Assert(defaults.RestoreOfflineTimeoutSeconds == 0, "Batch U: 缺 Restore* 键 ⇒ 过期窗口 0 秒");
            Assert(!loaded.DbUseDsn, "Batch U: DataServerODBC 空白且缺 DbUseDsn ⇒ 代码直接模式");
            Assert(defaults.DbDriver == "SQL Server", "Batch U: 缺 DbDriver 键 ⇒ SQL Server");
            // ★ D-06（2026-11-04）：三个数据文件路径键的缺省串 = **键名本身**（伪码 :21289/21307/21311
            //   把键名当 GetPrivateProfileString 的默认串）⇒ 缺键必然是非法路径 ⇒ 走装载失败链。
            //   旧针钉的是"缺键即启用真实部署文件"，与原版分叉，已按伪码改判。
            Assert(defaults.ItemDropLimitPath == "ItemDropLimitPath",
                "Batch U: 缺 ItemDropLimitPath 键 ⇒ 缺省串=键名（原版非法路径，不是启用部署文件）");
            Assert(defaults.BattlePassPath == "BattlePassPath",
                "Batch U: 缺 BattlePassPath 键 ⇒ 缺省串=键名（D-06）");
            Assert(defaults.MonsterSoulConverterPath == "MonsterSoulConverterPath",
                "Batch U: 缺 MonsterSoulConverterPath 键 ⇒ 缺省串=键名（D-06）");
            Assert(defaults.CaptureOnly && defaults.UseControlIp,
                "Batch U: 缺 CaptureOnly/UseControlIP 键 ⇒ 代码默认 true（保守方向）");

            // 原版式 ini 只有 DataServerODBC 时走 DSN；该值不自动成为 DB 覆盖项。
            string nativePath = Path.Combine(dir, "native.ini");
            File.WriteAllText(nativePath, string.Join("\n", new[]
            {
                "[DataServerInfo]",
                "DataServerODBC = MuNativeDb",
                "DataServerUSER = nativeuser",
                "DataServerPASS = nativepass",
                "",
            }));
            DataServerOptions native = DataServerOptions.Load(nativePath);
            Assert(native.DbUseDsn && native.OdbcDsn == "MuNativeDb",
                "Batch U: native-only ini 将 DataServerODBC 作为 DSN 名");
            Assert(!native.DsnDatabaseOverride && !DbConnectionString.Build(native).Contains("Database=", StringComparison.Ordinal),
                "Batch U: native-only DSN 不附加 Database 覆盖项");
            Assert(native.DbUser == "nativeuser", "Batch U: 缺 DbUser ⇒ 回落 DataServerUSER");
            Assert(native.DbPassword == "nativepass", "Batch U: 缺 DbPassword ⇒ 回落 DataServerPASS");

            string aliasPath = Path.Combine(dir, "dsn-alias.ini");
            File.WriteAllText(aliasPath, "[DataServerInfo]\nDataServerODBC=MU_Test_DSN\nDbDatabase=ShardAlias\n");
            DataServerOptions alias = DataServerOptions.Load(aliasPath);
            Assert(alias.DbUseDsn && alias.DsnDatabaseOverride && alias.Database == "ShardAlias",
                "Batch U: 显式 DbDatabase 设置 DSN 数据库覆盖");
            Assert(DbConnectionString.Build(alias) == "DSN=MU_Test_DSN;UID=sa;PWD=;Database=ShardAlias;",
                "Batch U: Load 支持不同 DSN 名和 DB 名别名");

            string directPath = Path.Combine(dir, "explicit-direct.ini");
            File.WriteAllText(directPath, "[DataServerInfo]\nDataServerODBC=DirectDbAlias\nDbUseDsn=0\n");
            DataServerOptions explicitDirect = DataServerOptions.Load(directPath);
            Assert(!explicitDirect.DbUseDsn && explicitDirect.Database == "DirectDbAlias",
                "Batch U: 显式 DbUseDsn=0 保留直接模式及 DataServerODBC 数据库回落扩展");
            Assert(DbConnectionString.Build(explicitDirect) == "Driver={SQL Server};Server=127.0.0.1;Database=DirectDbAlias;UID=sa;PWD=;",
                "Batch U: explicit-direct ini 生成直接连接串");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // ── ⑤ 交付 ini 自洽（随 exe 那份）：P0-1 关阀 + P0-2 开闸 + 显式键齐全 ──
        string deliveredIni = Path.Combine(AppContext.BaseDirectory, "DataServer.ini");
        if (File.Exists(deliveredIni))
        {
            DataServerOptions delivered = DataServerOptions.Load(deliveredIni);
            Assert(!delivered.CaptureOnly, "Batch U: 交付 ini CaptureOnly = 0（P0-1：不再只解析不落库）");
            Assert(!delivered.UseControlIp, "Batch U: 交付 ini UseControlIP = 0（P0-2：非本机 GS 可连）");
            Assert(delivered.DbDriver == "SQL Server", "Batch U: 交付 ini 显式写 DbDriver = SQL Server");
            Assert(!delivered.DbUseDsn, "Batch U: 模板显式 DbUseDsn=0 选择直接连接模式");
            Assert(delivered.ItemDropLimitPath.Length > 0, "Batch U: 交付 ini 显式写 ItemDropLimitPath");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
