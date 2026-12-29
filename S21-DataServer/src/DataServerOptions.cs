namespace MuServer.DataServer;

internal sealed record DataServerOptions
{
    public int ListenPort { get; init; } = 55960;

    /// <summary>
    /// 原生键 <c>DataServerODBC</c>。原版部署的实机配置把该值作为 DSN 名；
    /// 直接连接模式下，本重写也兼容把它作为数据库名的扩展行为。
    /// <see cref="DbUseDsn"/> 区分模式：Load 对未显式设置该键的原版式 ini 选择 DSN，
    /// 而直接构造 options 的代码默认仍为直接连接。
    /// </summary>
    public string OdbcDsn { get; init; } = "MuOnline";

    /// <summary>
    /// 是否走 <c>DSN=&lt;DataServerODBC&gt;</c> 连接串。代码默认 false；Load 在未显式设置此键
    /// 且存在原版 <c>DataServerODBC</c> 时选择 DSN，显式 <c>DbUseDsn=0</c> 则选择直接连接。
    /// </summary>
    public bool DbUseDsn { get; init; }

    /// <summary>DSN 模式下是否显式附加 <c>Database=</c> 覆盖 DSN 自身的默认数据库。</summary>
    public bool DsnDatabaseOverride { get; init; }

    /// <summary>原版 <c>EnableSymbolsOnName</c> 的 GetPrivateProfileInt 缺省是 0（严格字母数字白名单）；
    /// 部署 ini 通常显式写 1。空白/缺键时按原版 0 处理。</summary>
    public bool EnableSymbolsOnName { get; init; }

    public bool UseControlIp { get; init; } = true;

    public string AllowableIpListPath { get; init; } = "AllowableIpList.txt";

    // 删除说明（P2-2 死键收口，U 轮 2026-10-25）：原 BadSyntaxPath / MaxServers 两键删除，理由各自见下。
    //
    // ① BadSyntaxPath（原属性 = "BadSyntax.txt"，零读者）——
    //    原版**没有**这个 ini 键：伪码 `pseudo_get.py --find "BadSyntaxPath"` ⇒ 0 functions；
    //    屏蔽表的真实装载点是启动初始化 sub_14001E890:88 调 sub_14000CDA0，文件名在
    //    sub_14000CDA0:21 硬编码为 "BadSyntax.txt"（`sub_140056FF0(v0, aBadsyntaxTxt)`，装载失败
    //    ⇒ sub_140066CA0 终止进程）。所以"路径可配"在原版根本不存在，留着只是摆设。
    //    该文件本身**仍在使用**：读者是 Handlers\CRenameHandler.cs:44（LoadBlocklist 按
    //    "BadSyntax.txt" / "../dump/BadSyntax.txt" 自带候选表逐行读到 "end"），与本 Options 无关。
    //    处置 = 删除本属性，不接线（接线会把同一份文件的读取点裂成两处）。
    //
    // ② MaxServers（原属性 = 400，零读者）——
    //    原版**没有**这个 ini 键：`pseudo_get.py --find "MaxServers"` ⇒ 0 functions。
    //    服务器槽位是**编译期常量 20**：GameServerSlotTable.cs:24 `SlotCount = 20`，逐条对应
    //    sub_1400291A0（ds_all_functions.c:28449-28645）的 `槽号 < 0x14`（20）判据与两轮扫描。
    //    400 > 20 永远不可能约束它，写成可配反而是"配置能放大到 400 槽"的假承诺。
    //    处置 = 删除本属性（槽表上限以 SlotCount 常量为唯一真值）。

    /// <summary>
    /// 直接连接模式使用的 ODBC 驱动名（ini 键 <c>DbDriver</c>，缺省 <c>SQL Server</c>）。
    /// 这是重写侧可配项；原版 ini 兼容模式走配置的 DSN。
    /// </summary>
    public string DbDriver { get; init; } = Repositories.DbConnectionString.DefaultDriver;

    /// <summary>
    /// Capture-first: the native DataServer spans ~50 SQL tables
    /// (character/warehouse/events/ArcaBattle/BattleCore cross-DB). Until a
    /// live packet census validates each head family, the rewrite parses,
    /// logs and counts everything but performs no DB writes and sends no
    /// application responses (registration echo aside).
    /// </summary>
    public bool CaptureOnly { get; init; } = true;

    public int MaxConnections { get; init; } = 128;
    public int RegistrationTimeoutSeconds { get; init; } = 15;
    /// <summary>已注册连接无任何入站字节的超时秒数；0 = 关闭。半开/死连接回收。</summary>
    public int IdleTimeoutSeconds { get; init; } = 1800;
    public int DbConnectionTimeoutSeconds { get; init; } = 15;
    // Only connection establishment is retried; business SQL is never replayed.
    public int DbConnectRetryCount { get; init; }

    public string DbServer { get; init; } = "127.0.0.1";

    public string Database { get; init; } = "MuOnline";

    public string DbUser { get; init; } = "sa";

    /// <summary>
    /// Credential lives in the deployment ini only — never bake one into source.
    /// Empty means "not configured": the ODBC login fails loudly instead of
    /// silently connecting with a stale password carried over from a build machine.
    /// </summary>
    public string DbPassword { get; init; } = string.Empty;

    /// <summary>
    /// ItemDropLimit 配置（原版 ini 键 <c>ItemDropLimitPath</c>，部署真值
    /// <c>"..\Data\Item\ItemDropLimit.xml"</c>）。相对路径按 exe BaseDirectory 解析。
    /// ★ D-06：**ini 缺键**时按原版取"缺省串=键名"（<c>ds_all_functions.c:21307-21308</c> 把
    /// 键名同时作为 <c>GetPrivateProfileString</c> 的第二、三参）⇒ 非法路径 ⇒ 装载失败链，
    /// 不再"缺键即启用本默认值"。属性初始值只代表主侧部署布局（台架直接构造用）。
    /// </summary>
    public string ItemDropLimitPath { get; init; } = "..\\Data\\Item\\ItemDropLimit.xml";

    /// <summary>
    /// 原版兼容开关：无行/NULL/零号沿用 [78]=0；默认关闭，按既有失败封套 [78]=1 拒绝。
    /// 不改变 80B 线协议，不增加 nonce；GS 仍须每会话单 pending，超时不重试。
    /// </summary>
    public bool ItemSerialLegacyZeroReply { get; init; }

    /// <summary>
    /// RestoreOffline 过期窗口（原版 ini <c>[DataServerInfo] RestoreDay/RestoreHour/RestoreMinute</c>，
    /// 读取点伪码 <c>ds_all_functions.c:21282-21285</c>，缺省 0）。
    /// </summary>
    public int RestoreDay { get; init; }

    public int RestoreHour { get; init; }

    public int RestoreMinute { get; init; }

    /// <summary>
    /// 0xFE/01 过期秒数，逐字照抄原版 <c>sub_140063C50</c>：
    /// <c>60 * (RestoreMinute + 60 * (RestoreHour + 24 * RestoreDay))</c>。
    /// </summary>
    public int RestoreOfflineTimeoutSeconds =>
        unchecked(((RestoreHour + RestoreDay * 24) * 60 + RestoreMinute) * 60);

    /// <summary>
    /// MonsterSoulConverter 周任务文件（原版 ini 键 <c>MonsterSoulConverterPath</c>，读取点
    /// <c>ds_all_functions.c:21289-21290</c>、装载 <c>:21298</c>；原版部署真值
    /// <c>..\Data\Item\MonsterSoulConverter\MonsterSoulConversionMissionInfo.txt</c>）。
    /// 相对路径按 exe BaseDirectory 解析。装载失败 ⇒ missionSize=0（任务位保持 -1，原版同向）。
    /// ★ D-06：**ini 缺键**时按原版取缺省串=键名（伪码把键名同时作默认串）⇒ 非法路径 ⇒ 装载失败 ⇒ 禁用，
    /// 不再"缺键即启用本默认值"；我方不复制原版那个会阻断初始化尾段的模态错误框（2026-11-03 实测），
    /// 只禁用 —— 但**不得**把"缺键即启用"当发布默认。属性初始值只代表主侧部署布局（台架直接构造用）。
    /// </summary>
    public string MonsterSoulConverterPath { get; init; } = "..\\Data\\Item\\MonsterSoulConverter\\MonsterSoulConversionMissionInfo.txt";

    /// <summary>原版 ini <c>MonsterSoulConverterDayOfWeekly</c>（1=周日..7=周六；原版部署真值 5=周四（V 轮 F7 订正：tm_wday+1 映射，原版 offsetDays 表无论 bootstrap 星期恒落周四），缺省 0）。</summary>
    public int MonsterSoulConverterDayOfWeekly { get; init; }

    public int MonsterSoulConverterHour { get; init; }

    public int MonsterSoulConverterMinute { get; init; }

    /// <summary>原版 ini <c>ImperialGuardianRenewalDayOfWeekly/Hour/Minute</c>（:21302-21310；部署真值 5/9/30，缺省 0）。</summary>
    public int ImperialGuardianRenewalDayOfWeekly { get; init; }

    public int ImperialGuardianRenewalHour { get; init; }

    public int ImperialGuardianRenewalMinute { get; init; }

    /// <summary>
    /// BattlePass 排期文件（原版 ini 键 <c>BattlePassPath</c>，读取 <c>:21311-21312</c>、装载 <c>:21313</c>；
    /// 部署真值 <c>..\Data\Event\BattlePass\BattlePass.xml</c>）。相对路径先按原样、再回退
    /// <c>BaseDirectory\Data\Event\BattlePass\&lt;文件名&gt;</c>（主侧部署布局）。
    /// ★ D-06：**ini 缺键**时按原版取缺省串=键名 ⇒ 装载失败 ⇒ 按既有致命链退出（原版 <c>sub_1400106d0</c> 同向），
    /// 不再"缺键即启用本默认值"。属性初始值只代表主侧部署布局（台架直接构造用）。
    /// </summary>
    public string BattlePassPath { get; init; } = "..\\Data\\Event\\BattlePass\\BattlePass.xml";

    public static DataServerOptions Load(string configPath)
    {
        // A missing deployment file must never silently switch live traffic to capture-only
        // or enable the loopback-only allow list (DS27-01).
        if (!File.Exists(configPath))
            throw new FileNotFoundException(
                $"DataServer configuration file is missing: {System.IO.Path.GetFullPath(configPath)}. " +
                "Copy DataServer.ini.template to DataServer.ini and configure it, or pass --config <path>.", configPath);
        IniDocument ini = IniDocument.Load(configPath);
        const string section = "DataServerInfo";
        // 原版部署 ini 的字符串值带双引号（GetPrivateProfileString 剥引号；主侧 IniDocument 不剥，
        // 路径必须显式 Trim，否则 "…\bin\Debug\net8.0\"..\Data\..."" 形如带引号的非法路径）。
        static string Path(string raw) => raw.Trim().Trim('"');
        static string NonEmpty(string raw, string fallback) => string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim();
        int Bounded(string key, int fallback, int minimum, int maximum)
        {
            string raw = ini.Get(section, key, fallback.ToString());
            if (!int.TryParse(raw, out int value) || value < minimum || value > maximum)
                throw new ArgumentException($"{key} must be an integer in [{minimum}, {maximum}].");
            return value;
        }
        // 原版式 ini 通常只有 DataServerODBC；将它保留为 DSN 名。显式 DbUseDsn=0
        // 的部署配置走直接模式，并兼容把 DataServerODBC 当作数据库名的重写侧扩展。
        // S12 档把端口放在 [SETTINGS]；S21 档在 [DataServerInfo]。两档都读，越界在监听前显式报错。
        int listenPort = ini.GetInt32(section, "DataServerPort",
            ini.GetInt32("SETTINGS", "DataServerPort", 55960));
        if (listenPort is < 1 or > 65535)
            throw new ArgumentException($"DataServerPort must be an integer in [1, 65535] (got {listenPort}).");
        string nativeOdbc = ini.Get(section, "DataServerODBC", string.Empty).Trim();
        string databaseFallback = nativeOdbc.Length > 0 ? nativeOdbc : "MuOnline";
        string dbDatabase = ini.Get(section, "DbDatabase", string.Empty).Trim();
        // ★ D-06（2026-11-04）：三个数据文件路径键的"缺省串"按原版逐字取**键名本身**
        //   （:21289/21307/21311 三处 GetPrivateProfileString 的第二参=第三参）。
        //   旧写法把默认指向真实部署文件 ⇒ 缺键即启用，与原版"缺键⇒非法路径⇒装载失败"分叉。
        string missionPath = Path(ini.Get(section, "MonsterSoulConverterPath", "MonsterSoulConverterPath"));
        string battlePassPath = Path(ini.Get(section, "BattlePassPath", "BattlePassPath"));
        string itemDropLimitPath = Path(ini.Get(section, "ItemDropLimitPath", "ItemDropLimitPath"));

        // ★ 2026-11-02：部署侧环境变量覆盖（P2「配置口令」）。
        // `DataServer.ini.template` 第 3 行早就承诺「DbPassword 恒空；口令走环境变量或部署机填写」，
        // 但代码此前**没有任何** Environment.GetEnvironmentVariable —— 属文档与代码不一致，按代码优先补实现。
        // 优先级：环境变量 > ini > 缺省。口令**不 Trim**（尾随空格可能是口令的一部分），其余三项 Trim。
        static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? string.Empty;
        string dbServerValue = NonEmpty(Env("MUDS_DB_SERVER"), ini.Get(section, "DbServer", "127.0.0.1"));
        string dbUserValue = NonEmpty(Env("MUDS_DB_USER"),
            ini.Get(section, "DbUser", NonEmpty(ini.Get(section, "DataServerUSER", string.Empty), "sa")));
        string dbPasswordValue = Env("MUDS_DB_PASSWORD").Length > 0
            ? Env("MUDS_DB_PASSWORD")
            : ini.Get(section, "DbPassword", ini.Get(section, "DataServerPASS", string.Empty));
        string dbNameValue = NonEmpty(Env("MUDS_DB_DATABASE"),
            dbDatabase.Length > 0 ? dbDatabase : databaseFallback);

        return new DataServerOptions
        {
            ListenPort = listenPort,
            AllowableIpListPath = Path(ini.Get(section, "AllowableIpListPath", "AllowableIpList.txt")),
            OdbcDsn = nativeOdbc,
            DbUseDsn = ini.GetBoolean(section, "DbUseDsn", nativeOdbc.Length > 0),
            DsnDatabaseOverride = dbDatabase.Length > 0,
            EnableSymbolsOnName = ini.GetBoolean(section, "EnableSymbolsOnName", false),
            UseControlIp = ini.GetBoolean(section, "UseControlIP", true),
            CaptureOnly = ini.GetBoolean(section, "CaptureOnly", true),
            MaxConnections = Bounded("MaxConnections", 128, 1, 4096),
            RegistrationTimeoutSeconds = Bounded("RegistrationTimeoutSeconds", 15, 1, 300),
            IdleTimeoutSeconds = Bounded("IdleTimeoutSeconds", 1800, 0, 86400),
            DbConnectionTimeoutSeconds = Bounded("DbConnectionTimeoutSeconds", 15, 1, 120),
            DbConnectRetryCount = Bounded("DbConnectRetryCount", 0, 0, 3),
            DbServer = dbServerValue,
            // DbDriver 可能带引号（原版 ini 的字符串值风格），单独 trim 引号；空白 ⇒ 缺省 SQL Server。
            DbDriver = ini.Get(section, "DbDriver", Repositories.DbConnectionString.DefaultDriver).Trim().Trim('"'),
            // Database fallback is used by the direct-connection extension. In DSN mode,
            // it is appended only when DbDatabase was explicitly supplied.
            Database = dbNameValue,
            DbUser = dbUserValue,
            DbPassword = dbPasswordValue,
            ItemDropLimitPath = itemDropLimitPath,
            ItemSerialLegacyZeroReply = ini.GetBoolean(section, "ItemSerialLegacyZeroReply", false),
            RestoreDay = ini.GetInt32(section, "RestoreDay", 0),
            RestoreHour = ini.GetInt32(section, "RestoreHour", 0),
            RestoreMinute = ini.GetInt32(section, "RestoreMinute", 0),
            MonsterSoulConverterPath = missionPath,
            MonsterSoulConverterDayOfWeekly = ini.GetInt32(section, "MonsterSoulConverterDayOfWeekly", 0),
            MonsterSoulConverterHour = ini.GetInt32(section, "MonsterSoulConverterHour", 0),
            MonsterSoulConverterMinute = ini.GetInt32(section, "MonsterSoulConverterMinute", 0),
            ImperialGuardianRenewalDayOfWeekly = ini.GetInt32(section, "ImperialGuardianRenewalDayOfWeekly", 0),
            ImperialGuardianRenewalHour = ini.GetInt32(section, "ImperialGuardianRenewalHour", 0),
            ImperialGuardianRenewalMinute = ini.GetInt32(section, "ImperialGuardianRenewalMinute", 0),
            BattlePassPath = battlePassPath,
        };
    }
}
