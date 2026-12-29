namespace MuServer.GameServer;

internal sealed record GameServerConfig
{
    public string ServerName { get; init; } = "GameServer";
    public int ServerCode { get; init; } = 20;
    /// <summary>MapServerInfo's group index (native descriptor +12), distinct from ServerCode.</summary>
    public int MapServerGroup { get; init; }
    public int ServerLock { get; init; }
    /// <summary>Native ChatWaitTime, in milliseconds; zero disables the interval gate.</summary>
    public int ChatWaitTime { get; init; }
    public int ServerPort { get; init; } = 55901;
    public string ServerVersion { get; init; } = "1.04.05";
    public string ServerSerial { get; init; } = "";
    public int IsBattleCoreServer { get; init; }
    /// <summary>
    /// Common.dat <c>[GameServerInfo] BattleCoreNotice</c> —— 原生槽 <c>0x1444D42AC</c>
    /// （cfg_disp <c>0xEDBC</c>，装载器 <c>sub_14043FB70</c> 的 <c>*(a1+60860)</c>）。
    /// <para>★ 2026-11-05 G-52：它是 CG <c>F3 26</c> 回帧 <c>C1 08 A0 40</c> 的<b>唯一载荷</b>
    /// （一手 <c>sub_14041EC20</c> 读的就是 <c>dword_1444D42AC</c>）。此前本仓未建模该键
    /// ⇒ 即便接了回帧也只能回 0。</para>
    /// </summary>
    public int BattleCoreNotice { get; init; }
    public bool CashShopEnabled { get; init; }
    public bool DeathExpRecoveryEnabled { get; init; }
    public int BattleCoreType { get; init; }
    public int IsMarketServer { get; init; }
    public int IsArcaWarServer { get; init; }
    public int IsInstanceServer { get; init; }
    public string DataServerAddress { get; init; } = "127.0.0.1";
    public int DataServerPort { get; init; } = 55960;
    public string JoinServerAddress { get; init; } = "127.0.0.1";
    public int JoinServerPort { get; init; } = 55970;

    /// <summary>
    /// ★ 2026-10-25 换服轮：换服目标服表（服码 → IP:端口）。源服 0x03 应答成功后按目标服码
    /// 在此表取 IP/端口，连同 16B tick block 回告客户端（原 <c>sub_1403A2B10</c> 成功支）。
    /// ★ <b>EVIDENCE GAP</b>：原生查 <c>::n26000</c> 服务器链表（节点 +32 服码 / +40 → +18 IP、
    /// +34 端口），该链表的<b>填充者未取证</b> ⇒ 本仓按配置键供值（JS 链路档 §十.2.5 仲裁：
    /// 不要用 JS 的 93B <c>C1 5D 50</c> 里 74B 不透明区反推端口）。
    /// ini 形如 <c>MoveTargetServers=21=10.0.0.5:55901;22=10.0.0.6:55901</c>。
    /// </summary>
    public IReadOnlyDictionary<ushort, (string Ip, ushort Port)> MoveTargetServers { get; init; }
        = new Dictionary<ushort, (string, ushort)>();
    /// <summary>Deployment-owned map → GS code table; unlisted maps stay local.</summary>
    public IReadOnlyDictionary<ushort, ushort> MapServerRoutes { get; init; }
        = new Dictionary<ushort, ushort>();

    internal static IReadOnlyDictionary<ushort, ushort> ParseMapServerRoutes(string raw)
    {
        var routes = new Dictionary<ushort, ushort>();
        foreach (string entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] pair = entry.Split('=', StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || !ushort.TryParse(pair[0], out ushort map)
                || !ushort.TryParse(pair[1], out ushort code) || !routes.TryAdd(map, code))
                throw new InvalidDataException($"Invalid/duplicate MapServerRoutes entry: {entry}");
        }
        return routes;
    }

    internal void ValidateMapRoutes()
    {
        if (MapServerGroup is < 0 or > 19)
            throw new InvalidDataException("MapServerGroup must match the native MapServerInfo group index (0..19)");
        foreach (var route in MapServerRoutes)
        {
            if (route.Value == ServerCode) continue;
            if (!MoveTargetServers.TryGetValue(route.Value, out var endpoint) || endpoint.Port == 0
                || !System.Net.IPAddress.TryParse(endpoint.Ip, out var ip)
                || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                throw new InvalidDataException($"MapServerRoutes map {route.Key} references GS {route.Value} without a valid IPv4 MoveTargetServers endpoint");
        }
    }

    /// <summary>
    /// ★ 换服接管鉴权票据（21B，hex 42 字符）—— 内码 <c>0xB1</c> 帧 <c>[0x30..0x44]</c> 与本值
    /// 整体比对（原 <c>sub_14041CC00</c> 对全局 <c>DAT_1444D428C/4290/4292/429A</c> 四段比对，
    /// 窗口连续、跳过置 0 的 <c>+0x4291</c>）。原生票据 = <c>ServerVersion</c> 派生 5B
    /// （版本串的 [0][2][3][5][6] 位 → 全局 428C/4290）+ 数据段静态 16B（<c>DAT_1444D4292</c> +
    /// <c>s_FUPBKgZj</c>）—— <b>后 16B 原生值未取证</b>（静态数据段，需真机抓帧），
    /// 故不做 ServerVersion 自动派生，整串显式配置。<b>空（缺省）= 不校验</b>
    /// （宽松模式；登记为与原版差异：原生恒严格比对，不符回 <c>C1 05 90 00 06</c>）。
    /// </summary>
    public byte[]? JoinMoveAuthTicket { get; init; }
    public string ConnectServerAddress { get; init; } = "127.0.0.1";

    /// <summary>ConnectServer 的 <b>UDP</b> 端口（不是 TCP 44405）—— 原版键名沿用，见
    /// <see cref="GameServerHost.ConnectServerHeartbeatLoopAsync"/> 的取证段。</summary>
    public int ConnectServerPort { get; init; } = 55557;

    /// <summary>
    /// ConnectServer UDP 心跳周期（ms）。★ <b>周期本身是本实现自订值，原版未取证</b>：
    /// 伪码库里只有 JS 侧 <c>SetTimer(hWnd, 0x65, 0x3E8)</c>（1 s）被取到，
    /// GS 侧 <c>sub_14035F820</c> 的 <c>SetTimer</c> 不在库里。
    /// <para>唯一有证据的约束是<b>上界</b>：CS 的在线窗 = <c>0x2710 ms</c>（10 s，见
    /// <c>ConnectServerHost.IsServerOnline</c>）⇒ 周期必须 &lt; 10 s，否则服务器列表会闪离线。
    /// 取 5000（半个窗口余量），并做成 ini 可调以便台架压到毫秒级。</para>
    /// </summary>
    public int ConnectServerHeartbeatMs { get; init; } = 5000;
    public string EXDataServerAddress { get; init; } = "127.0.0.1";
    public int EXDataServerPort { get; init; } = 55981;
    /// <summary>
    /// Server-owned replacement for the native feature-table lookup id 169
    /// (14027A210 -> 1404E2140). Its value becomes the personal-shop SellType bit.
    /// The native table constructor 1404E21C0 initializes all entries to zero;
    /// deployment supplies an enabled value because the feature-table loader is untraced.
    /// </summary>
    public bool PersonalShopFeature169 { get; init; }
    /// <summary>
    /// Seller payout percentage deduction — native <c>PersonalShopMoneyCommisionRate</c>
    /// (S21 reference Common.dat = 1). The invented <c>PersonalShopTaxRate</c> key is
    /// still accepted as a fallback for older deployments.
    /// </summary>
    public int PersonalShopMoneyCommisionRate { get; init; }
    /// <summary>
    /// Jewel-priced sale deduction — native <c>PersonalShopJewelCommisionRate</c>
    /// (S21 reference Common.dat = 3). Jewel purchases are still rejected, so this
    /// value is carried for the settlement branch once it is wired.
    /// </summary>
    public int PersonalShopJewelCommisionRate { get; init; }
    /// <summary>
    /// 机器人商店注册表（sub_1402787C0 的 node+136 分流标志重写侧模型）：逗号/分号分隔的
    /// 卖家角色名清单。名单内的卖家，其 D8 货架快照会标为 Bot 路由，CG/05 购买改发
    /// 208B 0x7C/20 上行（EXDS sub_14001BF50 链），而非普通 U4/04。原版该标志由
    /// MuHelper 机器人开店时置位，不序列化进 D8；重写侧无机器人系统，故由配置供源。
    /// </summary>
    public string PersonalShopBotSellerNames { get; init; } = string.Empty;
    /// <summary>
    /// 原生 Common.dat <c>MasterSkillTreePoint</c>（= <c>dword_1444D497C</c>，每大师等级点数）。
    /// 消费点 = <c>/setmasterlvl</c> 的点数算式（命令总开关仍受 E1 三锁约束）。
    /// </summary>
    public int MasterSkillTreePoint { get; init; } = 1;
    /// <summary>
    /// 原生 Common.dat <c>MasterSkillTreeMaxLevel</c>（= <c>dword_1444D4980</c>，大师等级上限基数；
    /// 运行期上限 = 本值 + 命令配置的 CapBonus）。参考端 400。
    /// </summary>
    public int MasterSkillTreeMaxLevel { get; init; } = 400;
    /// <summary>
    /// 原生 Common.dat <c>PlusStatPoint</c>（= <c>dword_1444D4734</c>，槽位见 <c>gs_key_gates.tsv</c>
    /// 的 <c>cfg_disp 0x0F244</c>）。★ 2026-11-03 R206 定名：它同时是**任务奖励 <c>Type 4</c> 的 LP 乘数**
    /// （原生 <c>sub_14042B990</c>：<c>v46 = dword_1444D4734 * max(Level-220, 0)</c>）——
    /// 此前总账把它记成「来源未定的运行期全局」，实际就是本键。参考部署件 <c>Common.dat:344 = 1</c>。
    /// </summary>
    public int PlusStatPoint { get; init; } = 1;
    // Common.dat; sub_14044FB10 defaults all these numeric keys to zero.
    public int[] MaxStatPoints { get; init; } = new int[4];
    public int FruitAddPointMin { get; init; }
    public int FruitAddPointMax { get; init; }
    public int FruitSubPointMin { get; init; }
    public int FruitSubPointMax { get; init; }
    public int[] FruitAddSuccessRates { get; init; } = new int[4];
    public int[] FruitSubSuccessRates { get; init; } = new int[4];
    /// <summary>原生 <c>dword_1444D4374</c>（Common.dat <c>PersonalCodeCheck</c>）：仓库密码设置/解除的个人码门。
    /// =0 ⇒ <c>sub_1404A9040</c> 无条件放行（原生缺省）；=1 ⇒ 与账号个人码（对象 <c>+153</c>）比较。
    /// ★ G-38④ 订正：比较已按原生建模，**不再**「开即拒」。</summary>
    public bool PersonalCodeCheck { get; init; }
    /// <summary>原生 <c>dword_1444D4378</c>（同一 <c>GameServerInfo</c> 段的 <c>PersonalCodeChange</c>，
    /// 与 <c>PersonalCodeCheck</c> 相邻读取，一手 <c>sub_14044FB10</c>：<c>a1+61060</c> / <c>a1+61064</c>）。
    /// =1 ⇒ 个人码只比**前 4 字节**（<c>sub_1404A9040</c> 的前缀支）。
    /// ⚠ 本包 505 键表里没有这个键 ⇒ 原生按缺省 0 走全长截断支；本仓同样缺省 0，不伪造键值。</summary>
    public int PersonalCodeChange { get; init; }
    /// <summary>原生 <c>dword_1444D4A7C</c>（Common.dat <c>EventInventorySwitch</c>，装载器
    /// <c>sub_14044FB10</c> 的 <c>a1+62860</c> = 槽 <c>15715</c>）。
    /// ★ 它是 <see cref="EventSwitchListProtocol"/> 那十三帧的<b>主开关</b>：为 0 时一帧都不发。
    /// 部署件 <c>Common.dat:566</c> = <b>1</b>。</summary>
    public int EventInventorySwitch { get; init; }
    /// <summary>原生 <c>dword_1444D4AAC</c>（Common.dat <c>BombHuntSwitch</c>，<c>a1+62908</c> = 槽 <c>15727</c>）
    /// ⇒ 活动清单类型 <c>0x08</c>。部署件 <c>Common.dat:585</c> = <b>1</b>。</summary>
    public int BombHuntSwitch { get; init; }
    /// <summary>原生 <c>dword_1444D4AA8</c>（Common.dat <c>JewelBingoSwitch</c>，<c>a1+62904</c> = 槽 <c>15726</c>）
    /// ⇒ 类型 <c>0x09</c>。部署件 <c>Common.dat:590</c> = <b>1</b>。</summary>
    public int JewelBingoSwitch { get; init; }
    /// <summary>原生 <c>dword_1444D4AB0</c>（Common.dat <c>BallsAndCowsSwitch</c>，<c>a1+62912</c> = 槽 <c>15728</c>）
    /// ⇒ 类型 <c>0x0B</c>。部署件 <c>Common.dat:595</c> = <b>1</b>。</summary>
    public int BallsAndCowsSwitch { get; init; }
    public int MaxWorkerThread { get; init; } = 8;
    public bool WriteChatLog { get; init; }
    public string LanguageDataPath { get; init; } = "..\\Data\\Lang\\English.xml";
    public string GameMasterDataPath { get; init; } = "..\\Data\\Util\\GameMaster.txt";
    public string CommandConfigPath { get; init; } = "..\\Data\\GameServerInfo - Command.dat";

    /// <summary>
    /// ★ G-29：本次 <see cref="Load"/> 实际读的那份 ini 路径。
    /// <para>存在配置对象上而不是让各调用方各自转述 —— <c>[EventLoop]</c> / <c>[EventActivity]</c>
    /// 这些<b>非</b> <c>[GameServerInfo]</c> 段要由宿主二次读同一个文件，路径必须由装载器原样带出来；
    /// 让宿主自己拼一份「大概是这个路径」就会读到另一份件。</para>
    /// </summary>
    public string SourceConfigPath { get; init; } = string.Empty;
    public bool WriteProtocolDebug { get; init; }
    public int MaxPacketPerSecond { get; init; }

    /// <summary>
    /// 原生 <c>sub_14048DC70</c> 超限后的处置开关（Common.dat 同名键）：<c>1</c> 撤销IP验证，
    /// 其它值保留验证；两支均return 0，由sub_14048EAA0关闭连接。缺键 ⇒ 0。
    /// </summary>
    public int MaxPacketPerSecondBannedSwitch { get; init; }
    /// <summary>Native fnCondition: only integer1 enables the per-IP connection counter.</summary>
    public bool UseControlIp { get; init; }

    /// <summary>
    /// 交易总开关 —— 原生 ini <c>TradeSwitch</c>（Common.dat），槽 <c>0x1444D44C0</c>。
    /// <para>★ 2026-11-03：读者 1 处，是 <c>sub_1404E8D00</c>（CG 0x36 交易请求 handler）的**第一句**：
    /// <c>cmp dword [0x1444D44C0], 0</c> / <c>jne</c> / <c>jmp 函数尾</c> ⇒ 0 时整支早退、不回帧。
    /// 缺省 <c>1</c>（部署件值也是 1）。</para>
    /// </summary>
    public int TradeSwitch { get; init; } = 1;

    /// <summary>
    /// 个人商店总开关 —— 原生 ini <c>PersonalShopSwitch</c>，槽 <c>0x1444D44C4</c>。
    /// <para>★ 2026-11-03：读者 4 处（<c>0x140279937</c> / <c>0x140279E64</c> / <c>0x14027A27A</c> /
    /// <c>0x140338543</c>），全是**各支 handler 函数开头**的
    /// <c>cmp dword [0x1444D44C4], 0</c> / <c>je 退出</c>。缺省 <c>1</c>（部署件值也是 1）。</para>
    /// </summary>
    public int PersonalShopSwitch { get; init; } = 1;

    /// <summary>
    /// 决斗总开关 —— 原生 ini <c>DuelSwitch</c>，槽 <c>0x1444D44DC</c>（读者 1 处 = 决斗请求处理器 <c>sub_140350C10</c> 的**函数首部门** <c>0x140350C18</c>）。
    /// <para>本仓尚无决斗协议实现（只有 <see cref="CharacterDamageRates"/> 的决斗伤害倍率支）
    /// ⇒ 键按部署对齐但**无消费者**，登记，不按键名造行为。缺省 1。</para>
    /// </summary>
    public int DuelSwitch { get; init; } = 1;

    /// <summary>
    /// 建会总开关 —— 原生 ini <c>GuildCreateSwitch</c>，槽 <c>0x1444D44F0</c>
    /// （读者 1 处：建会 handler 的 `0x14045C7DD cmp [..],0` / `jne 继续`；0 时发语言串 590 后中止）。
    /// 缺省 1（部署件值也是 1）。
    /// </summary>
    public int GuildCreateSwitch { get; init; } = 1;

    /// <summary>
    /// 退会/解散总开关 —— 原生 ini <c>GuildDeleteSwitch</c>，槽 <c>0x1444D44F4</c>
    /// （读者 1 处：`sub_140365390` 的 `0x14036541A cmp [..],0` / `je 发帧`；0 时直接回
    /// <c>C1 04 B1 00</c>）。缺省 1（部署件值也是 1）。
    /// </summary>
    public int GuildDeleteSwitch { get; init; } = 1;

    /// <summary>
    /// 反加速（技能 CD）总开关 —— 原生 ini <c>AntiSpeedEnable</c>，槽 <c>0x1444D4364</c>。
    /// <para>★ 2026-11-03：读者 1 处 = <c>sub_1402BBC70</c>（= <see cref="AntiHackManager.CheckAllowSendSkillAt"/>
    /// 对应的原生 CheckAllowSendSkill）的**第一句**：<c>0x1402BBC81 cmp [0x1444D4364], 0</c> /
    /// <c>0x1402BBC92 je 0x1402BC542</c>（直接跳函数尾）⇒ <b>0 时整支 CD 门跳过、恒放行</b>。
    /// 缺省 <c>1</c>（部署件值也是 1）。</para>
    /// </summary>
    public int AntiSpeedEnable { get; init; } = 1;

    /// <summary>
    /// 检测到作弊后**自动封号** —— 原生 ini <c>AutoBanCheat</c>，槽 <c>0x1444D4380</c>。
    /// <para>★ 2026-11-03：读者 1 处 = <c>0x1402BC2AC</c>：<c>cmp [0x1444D4380], 1</c> 命中 ⇒
    /// <c>call 0x14031C950</c>（封号，与 <c>AntihackBanCharacter</c> 同一支）；未命中 ⇒ 只发公告不封。
    /// 缺省 <c>0</c>（部署件值也是 0）。</para>
    /// </summary>
    public int AutoBanCheat { get; init; }

    /// <summary>
    /// 建会最低**角色等级** —— 原生 ini <c>GuildCreateMinLevel</c>，槽 <c>0x1444D44F8</c>。
    /// <para>★ 2026-11-03：读者 2 处，其中 `0x14045C959` 在建会 handler 里：
    /// <c>movsx eax, word [rbx+0xB8]</c>（等级）→ <c>cmp eax, [0x1444D44F8]</c> / <c>jl 拒绝支</c>
    /// （取语言串 246）。缺键时原生 GetPrivateProfileInt 缺省 = 0（= 不设门槛）⇒ 本仓缺省 0；
    /// 部署件配的是 **100**。</para>
    /// </summary>
    public int GuildCreateMinLevel { get; init; }

    /// <summary>
    /// 建会最低**转生次数** —— 原生 ini <c>GuildCreateMinReset</c>，槽 <c>0x1444D44FC</c>
    /// （`0x14045C967 cmp [rbx+0x910], [0x1444D44FC]` / `jl 拒绝支`；`+0x910` = 本仓
    /// <see cref="GameObjectProperties.Reset"/>）。缺省 0（部署件未配）。
    /// </summary>
    public int GuildCreateMinReset { get; init; }

    /// <summary>
    /// 特殊反外挂总开关 —— 原生 ini <c>SpecialAntihackEnabled</c>，槽 <c>0x1444D4388</c>。
    /// <para>★ 2026-11-03：3 读者（`0x1402BC0BA` / `0x1402BC16A` / `0x1402BC219`，三支按手法分类）。
    /// 每支门序 = <c>违规计数门槛</c> → <c>cmp [0x1444D4388],1</c> → <c>段数 ≥ ToleranceValue*</c>
    /// → 记录(<c>0x1403AA500</c>)；未命中一律跳 <c>0x1402BC2C8</c>。
    /// 缺省 0（部署件 0）。</para>
    /// </summary>
    public int SpecialAntihackEnabled { get; init; }

    /// <summary>
    /// 检测到作弊时是否**全局播报** —— 原生 ini <c>SendGlobalPostInCheatDetection</c>，槽 <c>0x1444D4384</c>。
    /// <para>★ 2026-11-03：3 读者（每支检测链末尾）。命中 ⇒ 取 <c>[0x14329D040]</c> 的低 16 位 + 文本
    /// <c>0x1406A71E8</c> → <c>call 0x14034D700</c>（**120B DEVS <c>0x20/0x00</c> 公告帧**）。
    /// 即本仓「本地广播公告」在原生是第二处播报触发点。缺省 0（部署件 0）。</para>
    /// </summary>
    public int SendGlobalPostInCheatDetection { get; init; }

    /// <summary>手法容限：链式驱动 —— 原生 ini <c>ToleranceValueChainDriver</c>，槽 <c>0x1444D438C</c>。</summary>
    public int ToleranceValueChainDriver { get; init; }

    /// <summary>手法容限：野兽上挑 —— <c>ToleranceValueBeastUppercut</c>，槽 <c>0x1444D4390</c>。</summary>
    public int ToleranceValueBeastUppercut { get; init; }

    /// <summary>手法容限：龙斩 —— <c>ToleranceValueDragonSlayer</c>，槽 <c>0x1444D4394</c>。</summary>
    public int ToleranceValueDragonSlayer { get; init; }

    /// <summary>手法容限：暗黑侧 —— <c>ToleranceValueDarkSide</c>，槽 <c>0x1444D4398</c>（读者 0）。</summary>
    public int ToleranceValueDarkSide { get; init; }

    /// <summary>
    /// 大师技能树总开关 —— 原生 ini <c>MasterSkillTree</c>，槽 <c>0x1444D4970</c>（读者 **68** 处，
    /// 其中 2 处是函数首部门）。部署值 = 1。判定见 <see cref="EnhanceSkillTreeGate"/>。
    /// </summary>
    public int MasterSkillTree { get; init; } = 1;

    /// <summary>
    /// 强化技能树总开关 —— 原生 ini <c>EnhanceSkillTree</c>，槽 <c>0x1444D4984</c>（读者 **20** 处）。
    /// 部署值 = 1。与 <see cref="MasterSkillTree"/> 一起作为 <see cref="EnhanceSkillTreeGate"/> 的前两道门。
    /// </summary>
    public int EnhanceSkillTree { get; init; } = 1;

    /// <summary>
    /// 原生 Common.dat <c>AllowUseMasterLevelInMoveAfterReset</c>（槽 <c>0x1444D52AC</c>，读者 6 处；
    /// 传送等级窗的那两处 = <c>0x14001DCD8</c> 强制相加 / <c>0x14001DCE4</c> 条件相加）。
    /// ★ 2026-11-03 R206 定名：<see cref="TeleportProtocol.ForceMasterLevelAdd"/> 此前注释写
    /// 「原版静态 0、写者未定位」—— 实际就是本键，参考部署件 <c>Common.dat:742 = 0</c>。
    /// </summary>
    public int AllowUseMasterLevelInMoveAfterReset { get; init; }

    public int ServerMaxUserNumber { get; init; } = 2500;
    public bool WriteAntiHackLog { get; init; }
    public int AntihackGlobalAnnounceCheater { get; init; }
    public int AntihackDisconnectCharacter { get; init; }
    public int AntihackBanCharacter { get; init; }
    public int AntihackBanHardwareId { get; init; }
    public int AntihackOnMoveDistanceX { get; init; } = 15;
    public int AntihackOnMoveDistanceY { get; init; } = 15;
    public int AntihackMoveDistanceOnWalk { get; init; } = 3;
    public int AntihackMoveDistanceOnWalkTolerance { get; init; } = 2;

    /// <summary>
    /// <b>0x10 普通走路是否也走 <c>CheckJuper</c></b>（重写策略开关，默认 <c>false</c>）。
    /// <para>★ 一手证据（R166）：分发器 <c>sub_1404162C0</c> 的 <c>case 16</c> 调
    /// <c>sub_14041C0E0(frame, 0, idx)</c>（<c>.ida-mcp/_gs_4162c0.txt:67</c>，<b>a2 恒 0</b>）⇒ 原版对
    /// 每一帧 0x10 都过门块，与 <c>+5040 TemporalSkillIndex</c> 无关；门内
    /// <c>sub_1402BCD80(…, *(u16*)(frame+8), frame[6]|frame[4]&lt;&lt;8, &amp;x, &amp;y)</c> 即「目标槽 = 帧
    /// <c>[8..9]</c>」。</para>
    /// <para>本仓默认关的理由：<b>客户端普通走路时 [8..9] 到底填什么</b>仍无真帧取证（静态只能证明「原版会读它」）。
    /// 打开后：仅当 <c>[8..9]</c> 能解析成**真实目标对象**才过门 ⇒ 行为与原版在「有目标」的帧上一一对齐。</para>
    /// </summary>
    public bool AntihackWalkJumperGate { get; init; }

    /// <summary>
    /// <b>目标过滤尾段的对抗关系门</b>（重写侧策略开关，缺省 <c>0</c> = 保持既有行为）。
    /// <para>原生 <c>sub_140463AD0</c> 的 <c>LABEL_41</c> 段在伪码里读作「两个玩家之间没有
    /// 决斗 / 同公会 / Gens / ArcaBattle 战斗区 / 地图 92·96 的对抗关系时返回 0」—— 即**默认拒绝门**；
    /// 本仓此前无条件放行（<c>FilterTailSkipped++</c>）。</para>
    /// <para>★ <b>为什么缺省关</b>：该段的比较极性在伪码上有两处等价改写
    /// （<c>if (A || B …)</c> ↔ <c>if (!(A &amp;&amp; B …))</c>），而
    /// <c>sub_14032A850</c>（ArcaBattle 区）与 <c>dword_1444D4978</c>（NonPK）的返回语义/部署值未取证；
    /// 若按「默认拒绝」口径硬开，普通地图上的玩家互相技能攻击会被整支拒掉
    /// （台架 <c>RunSkillAttackSocketTestAsync</c> 实测踩到）。⇒ 实现完整保留
    /// （<see cref="CombatPipeline.HasHostileRelation"/>，可自检），由部署方显式置 <c>1</c> 启用。
    /// </para>
    /// </summary>
    public bool TargetFilterPvpGate { get; init; }

    /// <summary>0x10 位置帧 X 轴距离门（<c>dword_1444D43BC</c>，键 <c>AntihackOnTeleportDistanceX</c>）。</summary>
    public int AntihackOnTeleportDistanceX { get; init; } = 200;

    /// <summary>0x10 位置帧 Y 轴距离门（<c>dword_1444D43C0</c>，键 <c>AntihackOnTeleportDistanceY</c>）。</summary>
    public int AntihackOnTeleportDistanceY { get; init; } = 200;
    /// <summary>Common.dat [GameServerInfo] 的 {职业前缀}AntihackBasicDelayTolerance（毫秒）。
    /// 原生 sub_14044FB10 装载 16 项，缺省 100；sub_1402BBC70 按对象 +180 Class 索引。</summary>
    public int[] AntihackBasicDelayToleranceByClass { get; init; } = Enumerable.Repeat(100, 16).ToArray();
    public bool CustomDebuffInRelog { get; init; }
    public bool CustomKeepBuffOnDie { get; init; }
    public bool CustomLeavePartyInRelog { get; init; }
    public bool CustomNoTwistingInPvP { get; init; }
    public string QuestWindowsPath { get; init; } = "..\\Data\\Custom\\QuestWindows.xml";
    public string CustomJewelPath { get; init; } = "..\\Data\\Custom\\CustomJewel.txt";
    public string CharacterCreationLimitPath { get; init; } = "..\\Data\\Character\\CharacterCreationLimit.xml";

    /// <summary>物品表（544B/项的宽高列）—— 原版配置键链
    /// <c>GameServerInfo - Path.dat [PathInfo] Item=Item\item.xml</c>；
    /// 重写版按部署布局（exe 在 SERVER\GameServer、数据在 SERVER\Data）取同款相对路径。</summary>
    public string ItemDataPath { get; init; } = "..\\Data\\Item\\Item.xml";
    public string MonsterDataPath { get; init; } = "..\\Data\\Monster\\Monster.xml";
    public string MonsterSetBaseDataPath { get; init; } = "..\\Data\\Monster\\MonsterSetBase\\000 - Lorencia.xml";
    public int MonsterSetBaseMap { get; init; }
    public string MonsterSetBaseDataDirectory { get; init; } = "..\\Data\\Monster\\MonsterSetBase";
    public string MonsterSetBaseMaps { get; init; } = MonsterSpawnDirectory.AllMaps;
    // ★ 怪物数据面（P0）：Path.dat 键 MonsterManager / EliteMonster / BackSpining /
    //   MonsterSkillElement / MonsterSkillUnit / MonsterSkill / MonsterAIAutomata … MonsterAIUnit。
    //   兜底值与 Path.dat 的 [PathInfo] 相对路径逐字同形。
    public string MonsterManagerDataPath { get; init; } = "..\\Data\\Monster\\MonsterManager.txt";
    public string EliteMonsterDataPath { get; init; } = "..\\Data\\Monster\\EliteMonster.txt";
    public string BackSpiningDataPath { get; init; } = "..\\Data\\Monster\\BackSpining.txt";
    public string MonsterSkillDataPath { get; init; } = "..\\Data\\Monster\\Skill\\MonsterSkill.txt";
    public string MonsterSkillUnitDataPath { get; init; } = "..\\Data\\Monster\\Skill\\MonsterSkillUnit.txt";
    public string MonsterSkillElementDataPath { get; init; } = "..\\Data\\Monster\\Skill\\MonsterSkillElement.txt";
    public string MonsterAIAutomataDataPath { get; init; } = "..\\Data\\Monster\\AI\\MonsterAIAutomata.txt";
    public string MonsterAIElementDataPath { get; init; } = "..\\Data\\Monster\\AI\\MonsterAIElement.txt";
    public string MonsterAIGroupDataPath { get; init; } = "..\\Data\\Monster\\AI\\MonsterAIGroup.txt";
    public string MonsterAIRuleDataPath { get; init; } = "..\\Data\\Monster\\AI\\MonsterAIRule.txt";
    public string MonsterAIUnitDataPath { get; init; } = "..\\Data\\Monster\\AI\\MonsterAIUnit.txt";

    /// <summary>★ 2026-11-01：坎图鲁阶段刷怪表（原版装载器 <c>sub_1403A9090</c>，10 B 记录 / 200 槽）。
    /// 原版路径键 = <c>[PathInfo] KanturuMonsterSetBase</c>
    /// = <c>Monster\MonsterSetBase\KanturuMonsterSetBase.txt</c>；编排器 <c>sub_14043E940</c> 在
    /// MonsterManager 之后装载。</summary>
    public string KanturuMonsterSetBaseDataPath { get; init; } =
        "..\\Data\\Monster\\MonsterSetBase\\KanturuMonsterSetBase.txt";
    public bool EnableMonsterSimulation { get; init; } = true;
    // Managed pacing until the native player attack scheduler is fully reconstructed.
    public int NormalAttackIntervalMs { get; init; } = 300;
    public int[] AddExperienceRates { get; init; } = [10, 10, 10, 10];
    public int[] MoneyAmountDropRates { get; init; } = [50, 50, 50, 50];
    public int MoneyDropTime { get; init; } = 30;

    /// <summary>★ G-02：<c>ItemDropRate_AL0..3</c>（原生 <c>sub_14044FB10</c> 读
    /// <c>Common.dat [GameServerInfo]</c> → 配置槽 <c>a1+61824..61836</c> → 全局
    /// <c>dword_1444D4670[AccountLevel]</c>，<b>缺键默认 0</b>；S21 一键端实测四档全 40）。
    /// <para>⚠ 初值取 <b>0</b> 而不是同族 <see cref="MoneyAmountDropRates"/> 那样的 S21 实值 ——
    /// 原生 <c>sub_1403C1540</c> 里<b>物品支命中即 return、金币支拿不到</b>，故一个非零初值会让
    /// 所有既有的怪物死亡台架（金币/经验向量）静默改判。0 既是原生缺键默认、也让台架按需显式开启。</para></summary>
    public int[] ItemDropRates { get; init; } = [0, 0, 0, 0];

    /// <summary>★ G-02：地面物品停留秒数 = 原生 <c>dword_1444D466C</c>（<c>Common.dat</c> 键
    /// <c>ItemDropTime</c>，配置槽 <c>a1+61820</c>，缺键默认 0；S21 实测 30）。
    /// 消费点 <c>sub_14034B160</c> 的地面落地支：到期 = <c>1000 ×</c> 本值、
    /// 归属解锁 = <c>500 ×</c> 本值 —— 与 <see cref="MapGroundItems.TryInsert"/> 的两个窗口同形。</summary>
    public int ItemDropTime { get; init; } = 30;

    /// <summary>★ 磨损腿配置倍率三键 = 原生 <c>dword_1444D469C / 46A4 / 46A8</c>
    /// （<c>Common.dat [GameServerInfo]</c> 的 <c>Wing/Pendant/RingDurabilityRate</c>，
    /// 装载器 <c>sub_14044FB10</c> 配置槽 <c>a1+61868 / +61876 / +61880</c>，
    /// <c>GetPrivateProfileIntA</c> 第三参 = <b>0</b>）。
    /// <para>消费形态 = 磨损上限 <c>obj列 × (564 × 本值 / 100) / 100</c>
    /// （<c>sub_14037EAB0/EBC0/ECD0</c>），本仓由 <see cref="ItemWearFlow"/> 逐式复刻。
    /// 2026-11-01 R144 live 只读实测三值 = 100（= 部署件 <c>GameServerInfo - Common.dat</c> 的字面值），
    /// 故夹具初值取 100、装载缺键取原生 0（与 <see cref="AddExperienceRates"/> 同一处置口径）。
    /// ⚠ 原生缺键 = 0 ⇒ 上限恒 0 ⇒ 每 10 s 扣一点耐久，属「配置件缺失即毁装备」的真实原生行为，不掩盖。</para></summary>
    public int WingDurabilityRate { get; init; } = 100;
    /// <summary>磨损腿配置倍率（<c>PendantDurabilityRate</c>，9 号槽）—— 见 <see cref="WingDurabilityRate"/>。</summary>
    public int PendantDurabilityRate { get; init; } = 100;
    /// <summary>磨损腿配置倍率（<c>RingDurabilityRate</c>，10..11 号槽）—— 见 <see cref="WingDurabilityRate"/>。</summary>
    public int RingDurabilityRate { get; init; } = 100;
    /// <summary>Common.dat / sub_14044FB10: maximum additional option, native default 4.</summary>
    public int MaxItemOption { get; init; } = CustomJewelTable.Option3CapLive;
    public int PveBaseExperiencePercent { get; init; } = 100;
    // S21 Common.dat supplied values. Native missing-key defaults are zero;
    // Load below preserves those defaults. Programmatic fixtures can set a table.
    public int[] PartyExperienceRates { get; init; } = [100, 202, 303, 404, 505];
    public int[] SpecialPartyExperienceRates { get; init; } = [100, 200, 305, 406, 507];
    // Native spelling: PartyRenewelExpBonus. This controls renewal bonus tables,
    // not the legacy/renewal dispatcher (which reads monster MonsterExpLevel).
    public bool PartyExperienceRenewal { get; init; } = true;
    public bool PartyCalcExpByTopLevel { get; init; }
    public bool RewardMasterLevelsEnabled { get; init; } = true;
    public int[] AddMasterExperienceRates { get; init; } = [20, 20, 20, 20];
    public float[] PartyRenewalExperienceMultipliers { get; init; } = [1f, 1.3f, 1.6f, 1.9f, 3.2f];
    public float[] SpecialPartyRenewalExperienceMultipliers { get; init; } = [1.5f, 2.5f, 4.7f, 5.5f, 6.4f];
    public string MapManagerDataPath { get; init; } = "..\\Data\\MapManager.txt";
    public int[] LevelUpPointsByClass { get; init; } = [5,5,5,7,7,5,7,7,5,5,5,5,5,5,5,5];

    /// <summary>★ 价值覆盖表（原版 <c>qword_14321BBE0</c> 挂链族）—— 配置键链
    /// <c>GameServerInfo - Path.dat [PathInfo] ItemValue=Item\ItemValue.txt</c>（124 轮键面一手）；
    /// 装载器 <c>sub_1403A1780</c>（串自报 [ItemValue][Load]）；0x34 修理计价的基准价覆盖源
    /// （125 轮实装刀）。</summary>
    /// <summary>LuckySystem.xml（原版 <c>sub_1403AB6A0</c> 的 LuckyListItem 源；仓库存入禁存门）。</summary>
    public string LuckySystemDataPath { get; init; } =
        "..\\Data\\Item\\Lucky Item - Settings\\LuckySystem.xml";

    public string ItemValueDataPath { get; init; } = "..\\Data\\Item\\ItemValue.txt";

    /// <summary>★ 经验倍率表（原版 <c>CExperienceTable</c>，装载器 <c>sub_14035CCB0</c>）——
    /// 件 = <c>Data/Util/ExperienceTable.txt</c>（9 列，<c>*</c> = -1 通配）。
    /// 取率口 = <c>sub_14035D070</c>（等级带）/<c>sub_14035D130</c>（大师带），
    /// 消费在四条经验支的最后一段 <c>/100 × 率 /100</c>。空表 ⇒ 恒 100（不乘）。</summary>
    public string ExperienceTableDataPath { get; init; } = "..\\Data\\Util\\ExperienceTable.txt";

    /// <summary>★ G-29 实例服 0x9A 入场档位表（<c>sub_140209D60</c> 的数据源）：
    /// <c>Data/Event/EventMapEntryInfoManager.xml</c>。</summary>
    public string EventMapEntryInfoDataPath { get; init; } = "..\\Data\\Event\\EventMapEntryInfoManager.xml";

    /// <summary>★ G-29 排期数据生产者（2026-11-02）：血堡件的原生路径键 = <c>[PathInfo] BloodCastle</c>
    /// （<c>GameServerInfo - Path.dat</c> 第 77 行实测 <c>Event\\BloodCastle.dat</c>）⇒ 本仓走
    /// <see cref="ResolvePathInfo"/> 同一个键，此属性只是键缺失时的兜底候选。</summary>
    public string BloodCastleDataPath { get; init; } = "..\\Data\\Event\\BloodCastle.dat";

    /// <summary>★ G-29 BossBattle 件面（2026-11-02 R172）：原生路径键 = <c>[PathInfo] BossBattleEvent</c>
    /// （<c>GameServerInfo - Path.dat</c> 第 123 行实测 <c>Event\\BossBattleEvent.xml</c>）。
    /// <para>该族是部署件 <c>Event.dat</c> 八个开关里<b>唯一真有值</b>的（<c>BossBattleEventSwitch = 1</c>），
    /// 而它的时刻 / Boss / 任务三张表全在这个件里 ⇒ 缺件就等于「出厂唯一允许开的活动没有数据面」。</para></summary>
    public string BossBattleEventDataPath { get; init; } = "..\\Data\\Event\\BossBattleEvent.xml";

    /// <summary>★ G-34 NPC 商店：原版 PathInfo 键 <c>ShopManager=ShopManager.txt</c>
    /// （装载器 <c>sub_14045CCF0</c>；列 Index/MonsterClass/Map/X/Y，<c>*</c>=通配）。</summary>
    public string ShopManagerDataPath { get; init; } = "..\\Data\\ShopManager.txt";

    /// <summary>★ G-34 NPC 商店：原版 PathInfo 键 <c>Shop=Shop</c> 的目录（<c>NNN - *.xml</c>，
    /// 枚举 <c>sub_14045D0C0</c> / 解析 <c>sub_140459FA0</c>）。</summary>
    public string ShopDataPath { get; init; } = "..\\Data\\Shop";

    /// <summary>★ G-02 普通掉落的选项权重表 —— 原版路径键 <c>[PathInfo] ItemOptionRate</c>
    /// （S21 Path.dat 实测 <c>Item\ItemOptionRate.txt</c>；装载器 <c>sub_14039EF40</c>）。</summary>
    public string Item380TypeDataPath { get; init; } = "..\\Data\\Item\\380 Items - Setting\\380ItemType.txt";

    public string ItemOptionRateDataPath { get; init; } = "..\\Data\\Item\\ItemOptionRate.txt";

    /// <summary>380 项选项定义（原版 <c>sub_1402B7D70</c>；10×40B：Index/Name/Value）。</summary>
    public string Item380OptionDataPath { get; init; } = "..\\Data\\Item\\380 Items - Setting\\380ItemOption.txt";

    /// <summary>翼选项表（原版 <c>sub_140246FE0</c>，7 列 MemScript）。</summary>
    public string ItemOptionWingDataPath { get; init; } = "..\\Data\\Item\\ItemOptionWing.txt";

    /// <summary>拆分/换码映射（原版 <c>sub_1403A0EE0</c>，Index/Level/CreateItemIndex/MultiSplit）。</summary>
    public string ItemStackDataPath { get; init; } = "..\\Data\\Item\\ItemStack.xml";

    /// <summary>时限延长标记（原版 <c>sub_140274AC0</c>，512×N 位图）。</summary>
    public string PeriodExtendableItemDataPath { get; init; } = "..\\Data\\Item\\PeriodExtendableItem.txt";

    /// <summary>戒指耐久递减（原版 <c>sub_1404378B0</c>，11264×9B）。</summary>
    public string RingDurabilityDecreaseDataPath { get; init; } = "..\\Data\\Item\\RingDurabilityDecrease.xml";

    /// <summary>Socket 物品类型（原版 <c>sub_14048D0A0</c>，11264 成对槽）。</summary>
    public string SocketItemTypeDataPath { get; init; } = "..\\Data\\Item\\Socket - Settings\\SocketItemType.xml";

    /// <summary>Socket 物品选项（原版 <c>sub_14048AA90</c>，三段各 50 槽）。</summary>
    public string SocketItemOptionDataPath { get; init; } = "..\\Data\\Item\\Socket - Settings\\SocketItemOption.xml";

    /// <summary>Muun 选项表（原版 <c>sub_1403E4D50</c>，200 组×60B）。</summary>
    public string MuunOptionDataPath { get; init; } = "..\\Data\\Item\\Muun - Settings\\MuunOption.xml";

    /// <summary>Muun 追加选项（原版 <c>sub_1403E63E0</c>，20 类型×40B）。</summary>
    public string MuunAddOptionDataPath { get; init; } = "..\\Data\\Item\\Muun - Settings\\MuunAddOption.xml";

    /// <summary>Muun 兑换（原版 <c>sub_1403E6CB0</c>，四节 MemScript）。</summary>
    public string MuunExchangeDataPath { get; init; } = "..\\Data\\Item\\Muun - Settings\\MuunExchange.txt";

    /// <summary>怪物灵魂转换（原版 <c>sub_1402A9520</c>，节 0 购买数 + 节 1 物品映射）。</summary>
    public string MonsterSoulConverterDataPath { get; init; } =
        "..\\Data\\Item\\MonsterSoulConverter\\MonsterSoulConversion.txt";

    /// <summary>怪物灵魂任务（原版 <c>sub_1402A9800</c>，按 Section 分段；依赖转换表条目数）。</summary>
    public string MonsterSoulConverterMissionDataPath { get; init; } =
        "..\\Data\\Item\\MonsterSoulConverter\\MonsterSoulConversionMissionInfo.txt";

    /// <summary>翅膀兑换（原版 <c>sub_1404C2690</c>，三段动态表）。</summary>
    public string WingExchangeDataPath { get; init; } = "..\\Data\\Item\\WingExchange.xml";

    /// <summary>哥布林合成开关（原版 <c>sub_14020DBC0</c> 只读 Enabled）。</summary>
    public string GoblinCombinationDataPath { get; init; } =
        "..\\Data\\Item\\GoblinCombination - Settings\\GoblinCombination.xml";

    /// <summary>Harmony 宝石类型（原版 <c>sub_1403A2180</c>，1000×8B）。</summary>
    public string JewelOfHarmonyTypeDataPath { get; init; } =
        "..\\Data\\Item\\JewelOfHarmony - Settings\\JewelOfHarmonyType.txt";

    /// <summary>Harmony 精炼选项（原版 <c>sub_1402472C0</c>，四节 46 行）。</summary>
    public string HarmonyRefinementDataPath { get; init; } =
        "..\\Data\\Item\\JewelOfHarmony - Settings\\HarmonyRefinementOption.xml";

    /// <summary>五角星选项（原版 <c>sub_14040E8F0</c>，Pentagram/Errtel 两表）。</summary>
    public string PentagramOptionDataPath { get; init; } =
        "..\\Data\\Item\\Pentagram - Settings\\PentagramOption.xml";

    /// <summary>五角星宝石选项（原版 <c>sub_14040F4A0</c>，vector&lt;64B&gt;）。</summary>
    public string PentagramJewelOptionDataPath { get; init; } =
        "..\\Data\\Item\\Pentagram - Settings\\PentagramJewelOption.xml";

    /// <summary>五角星宝石合成率（原版 <c>sub_14040FBA0</c>，map 键 Index）。</summary>
    public string PentagramJewelMixRateDataPath { get; init; } =
        "..\\Data\\Item\\Pentagram - Settings\\PentagramJewelMixRate.txt";

    /// <summary>元素精炼混合率（原版 <c>sub_1402FB440</c>，四容器 27 行）。</summary>
    public string ElementalItemRefinemenMixRateDataPath { get; init; } =
        "..\\Data\\Item\\ElementalItemRefinemen - Settings\\ElementalItemRefinemenMixRate.xml";

    /// <summary>Errtel 精通（原版 <c>sub_140207ED0</c>，Rate/Option 两表）。</summary>
    public string ErrtelMasteryDataPath { get; init; } =
        "..\\Data\\Item\\Pentagram - Settings\\ErrtelMastery.xml";

    /// <summary>元素升级（原版 <c>sub_1401FEC80</c>，Level0..15 + 六节 88B 混合记录）。</summary>
    public string ElementalUpdradeDataPath { get; init; } =
        "..\\Data\\Item\\ElementalItemRefinemen - Settings\\ElementalUpgrade.xml";

    /// <summary>特殊 GradeOption 生成表 —— S21 Path.dat 的 <c>[PathInfo] ItemGradeOption=Item\ItemGradeOption.xml</c>。</summary>
    public string ItemGradeOptionDataPath { get; init; } = "..\\Data\\Item\\ItemGradeOption.xml";

    /// <summary>分解系统（原版 <c>sub_140243790</c>，44B/条向量）。</summary>
    public string ItemDecompositionDataPath { get; init; } =
        "..\\Data\\Item\\ItemDecomposition - Settings\\ItemDecomposition.xml";

    /// <summary>大师选项（原版 <c>sub_1402A53D0</c>，Option/BonusOption/Drop 三向量）。</summary>
    public string MasteryItemOptionDataPath { get; init; } =
        "..\\Data\\Item\\Mastery - Settings\\MasteryOption.xml";

    /// <summary>大师选项概率（原版 <c>sub_1402A6010</c>，map 键 Type+(Section&lt;&lt;9)）。</summary>
    public string MasteryItemOptionRateDataPath { get; init; } =
        "..\\Data\\Item\\Mastery - Settings\\MasteryOptionRate.xml";

    /// <summary>大师洗练选项（原版 <c>sub_1402A6A20</c>，Armor/Shield/Weapon 三向量）。</summary>
    public string MasteryChangeItemOptionDataPath { get; init; } =
        "..\\Data\\Item\\Mastery - Settings\\MasteryChangeOption.xml";

    /// <summary>大师合成（原版 <c>sub_1401CB210</c>，Material/Mix/RandomResult 四容器）。</summary>
    public string MasteryItemMixDataPath { get; init; } =
        "..\\Data\\Item\\Mastery - Settings\\MasteryItemMix.xml";

    /// <summary>Socket 系统合成七节标量（原版 <c>sub_14048FDA0</c>，含 20 级数组）。</summary>
    public string SocketSystemCombinationMixDataPath { get; init; } =
        "..\\Data\\Item\\SocketSystemCombination - Settings\\SocketSystemCombinationMix.xml";

    /// <summary>Socket 系统组合升级四容器（原版 <c>sub_1404910F0</c>）。</summary>
    public string SocketSystemCombinationUpgradeDataPath { get; init; } =
        "..\\Data\\Item\\SocketSystemCombination - Settings\\SocketSystemCombinationMixUpgrade.xml";

    /// <summary>装备 Buff 表（原版 <c>sub_140244D30</c>，map 键 Type+(Section&lt;&lt;9)）。</summary>
    public string ItemEquipmentDataPath { get; init; } = "..\\Data\\Item\\ItemEquipment.xml";

    /// <summary>翼属性（原版 <c>sub_1404BB1E0</c>，四段 MemScript）。</summary>
    public string WingAttributeDataPath { get; init; } = "..\\Data\\Item\\WingAttribute.txt";

    /// <summary>耳环系统（原版 <c>sub_1402865E0</c>，五段 MemScript；键 EarringSystem）。</summary>
    public string EarringSystemDataPath { get; init; } = "..\\Data\\Item\\EarringItemOption.txt";

    /// <summary>Guardian 合成（原版 <c>sub_140220240</c>，八段 MemScript）。</summary>
    public string GuardianMixDataPath { get; init; } = "..\\Data\\Item\\Guardian - Settings\\GuardianMix.txt";

    /// <summary>Guardian 选项（原版 <c>sub_1402212E0</c>，五段 MemScript）。</summary>
    public string GuardianOptionDataPath { get; init; } =
        "..\\Data\\Item\\Guardian - Settings\\GuardianOption.txt";

    /// <summary>Artifact 系统（原版 <c>sub_14019BAE0</c>，七节 XML）。</summary>
    public string ArtifactSystemDataPath { get; init; } =
        "..\\Data\\Item\\ArtifactSystem - Settings\\ArtifactSystem.xml";

    /// <summary>收集物品计数（原版 <c>sub_1401BC370</c>，键 IType+(ISection&lt;&lt;9)）。</summary>
    public string CollectItemCountDataPath { get; init; } = "..\\Data\\Item\\CollectItemCount.xml";

    /// <summary>WingCore（原版 <c>sub_1404BD1D0</c>，四节 XML）。</summary>
    public string WingCoreDataPath { get; init; } = "..\\Data\\Item\\WingCore.xml";

    /// <summary>LegendaryItem（原版 <c>sub_140023F50</c>，六节 XML）。</summary>
    public string LegendaryItemDataPath { get; init; } = "..\\Data\\Item\\LegendaryItem.xml";

    /// <summary>卓越选项目录（原版 <c>sub_14039CE70</c>，11264 键 × 16 Type 槽）。</summary>
    public string ItemOptionDataPath { get; init; } =
        "..\\Data\\Item\\ItemOption - Settings\\ItemOption.xml";

    /// <summary>套装加成（原版 <c>sub_140456BF0</c>，1000 行 × 324B）。</summary>
    public string SetItemOptionDataPath { get; init; } =
        "..\\Data\\Item\\SetItem - Settings\\SetItemOption.xml";

    /// <summary>★ 原版路径键 = <c>[PathInfo] ItemDrop</c>（装载器 <c>sub_140388E20</c>，72B/条、
    /// 最多 3,000 条；消费者 <c>sub_140389F20</c> 仍受 G-02 的 30×11 速率表阻塞）。</summary>
    public string ItemDropDataPath { get; init; } = "..\\Data\\Item\\ItemDrop.xml";

    /// <summary>★ 原版路径键 = <c>[PathInfo] SetItemType</c>（<c>CSetItemType::Load</c> = <c>sub_140459030</c>）。</summary>
    public string SetItemTypeDataPath { get; init; } = "..\\Data\\Item\\SetItem - Settings\\SetItemType.xml";

    /// <summary>★ 原版路径键 = <c>[PathInfo] ItemToolTipLevel</c>（PathInfo 槽 <c>+14088</c>；
    /// 装载器 <c>sub_14032B4C0</c>，驱动者 = 数据面编排器 <c>sub_14043B850</c>）。
    /// <para>★ <b>GS 零读者</b>：容器 <c>qword_1492C33E8</c> 在全镜像内只有 ctor + 本装载器两条引用
    /// ⇒ 只装载不消费（疑客户端显示表）。</para></summary>
    public string ItemToolTipLevelDataPath { get; init; } = "..\\Data\\Item\\ItemToolTipLevel.xml";

    /// <summary>★ 原版路径键 = <c>[PathInfo] ArchangelUpgrade</c>（PathInfo 槽 <c>+44300</c>；
    /// 装载器 <c>sub_1401977A0</c>，驱动者 = 数据面编排器 <c>sub_14043B0A0</c>）。
    /// <para>消费者 = <c>sub_1402F2260</c>（0x86/0x87 AbsoluteArchangel）—— 依赖尚未建模的
    /// 32 槽 × 312B 合成窗（<c>sess+1248</c>）⇒ 本仓先落装载器/表类，合成链另记。</para></summary>
    public string ArchangelUpgradeDataPath { get; init; } =
        "..\\Data\\Item\\ArchangelUpgrade - Setting\\ArchangelUpgradeMix.xml";

    /// <summary>muun 表（原版 <c>dword_149FDF2E8</c>，56B/条 × 11264）—— 原版配置键
    /// <c>[PathInfo] MuunInfo</c>（S21 Path.dat 实测 <c>Item\Muun - Settings\MuunInfo.xml</c>；
    /// 装载器 <c>sub_1403E5870</c>；第一百零六轮 rec[260] 五触发建模随刀入库）。</summary>
    public string MuunInfoDataPath { get; init; } = "..\\Data\\Item\\Muun - Settings\\MuunInfo.xml";

    /// <summary>Effect 表（原版 <c>CEffectManager</c> 的 500×108B 表）—— 数据源
    /// <c>Data/Effect.txt</c>；live RPM 实测 395 行占用 / 108 行绑定，与该文件剔
    /// <c>//</c>·空行·尾部 <c>end</c> 后逐位相等（总账 §31.4）。</summary>
    public string EffectDataPath { get; init; } = "..\\Data\\Effect.txt";

    /// <summary>采矿表（原版装载器 <c>sub_1403BD0D0</c>）—— <c>Data/Mining.txt</c>，9 列 × 36B；
    /// <c>*</c> ⇒ -1（MemScript 单字符 token 取常量 <c>dword_14083FA28 = -1.0f</c>，一手直读）。
    /// 消费 = CG 0x4C/00 的 <c>(Index, Stage)</c> 查表；本仓当前只接装载层，处理器仍开。</summary>
    public string MiningDataPath { get; init; } = "..\\Data\\Mining.txt";

    /// <summary>技能定义表（原版 <c>CItemManager</c> 侧的 <c>Skill.xml</c> 装载器 <c>sub_140460550</c>）——
    /// 写大师表 <c>qword_144556418</c> 的**记录头 408 B**（<c>+0</c> 自索引 / <c>+276</c> Radio /
    /// <c>+340</c> SkillUseType / 16 个职业标志）。
    /// ★ <b>必须先于 <see cref="MasterSkillTreeDataPath"/></b> 装载，否则原版形态是「技能树全空」。</summary>
    public string SkillDataPath { get; init; } = "..\\Data\\Skill\\Skill.xml";

    /// <summary>大师技能树（原版 <c>sub_1403B2C50</c>）—— 写大师表的 **16 个职业块**
    /// （<c>记录 + 408 + 136×Class</c>）。</summary>
    public string MasterSkillTreeDataPath { get; init; } = "..\\Data\\Skill\\MasterSkillTree.xml";

    /// <summary>公式表（原版 <c>qword_148AAF2B0</c>，40 B/条）—— 大师技能树职业块**值块**的数据源：
    /// <c>ExtValue</c> 索引 <c>//SkillTree</c> 段（type 3），按等级 1..20 求值。
    /// ★ 与 <see cref="SkillDataPath"/> / <see cref="MasterSkillTreeDataPath"/> 同族，必须成组就位。</summary>
    public string FormulaDataPath { get; init; } = "..\\Data\\Skill\\Formula.txt";

    /// <summary>强化技能表（原版 <c>qword_147122940</c>）—— 访问器 <c>sub_14028B6F0</c>，
    /// 三层 vector 索引 <c>[Class][Skill][Group]</c>，记录 224 B（值块 = 40 × float，等级 1..40）。
    /// <para>★ <b>2026-11-01 布局订正</b>：原版路径键 = <c>[PathInfo] EnhanceSkillTree</c>
    /// = <c>Skill\EnhanceSkillTree\EnhanceSkillTree.xml</c>（<b>子目录</b>，与被动/MagicField 两件同目录）。
    /// 本仓原先默认值指向<b>扁平</b> <c>Skill\EnhanceSkillTree.xml</c> —— 那份是 <b>S20.1-1 代</b>的件
    /// （自印头 <c>Version: S20.1-1 / Update: Sep/24/2024</c>，639,207 B /
    /// sha256 <c>7086ce37…</c>），与同包的 S21.1-2 子目录件（639,211 B /
    /// sha256 <c>0baf9619…</c>）在<b>两行</b> <c>&lt;Skill&gt;</c> 的 <c>RequireSkill3</c> 上不同：
    /// 扁平件 <c>Index=53/63</c> 的第三前置分别写 <c>1167</c>/<c>1171</c>，
    /// S21 子目录件写 <c>1171</c>/<c>1169</c> ⇒ 装扁平件会让这两条强化链的<b>前置技能门</b>指向错技能。
    /// 本条默认值改为按键面布局（子目录），与 <see cref="EnhanceSkillTreePassiveDataPath"/> /
    /// <see cref="MagicFieldDataPath"/> 三件一致。</para></summary>
    public string EnhanceSkillTreeDataPath { get; init; } = "..\\Data\\Skill\\EnhanceSkillTree\\EnhanceSkillTree.xml";

    /// <summary>强化被动表（原版 <c>qword_147122AC0</c>）—— 装载器 <c>sub_140289840</c>、
    /// 访问器 <c>sub_14028B790</c>，三层 vector <c>[Class][Group][vector&lt;404B&gt;]</c>，
    /// 两个公式段值块同用公式表 type 3（等级 1..40）。
    /// ★ 原版路径键 = <c>[PathInfo] EnhanceSkillTreePassive</c>（编排器 <c>sub_140440320</c>）。</summary>
    public string EnhanceSkillTreePassiveDataPath { get; init; } = "..\\Data\\Skill\\EnhanceSkillTree\\EnhanceSkillTreePassive.xml";

    /// <summary>MagicField 表（原版 <c>xmmword_147122C40/C50</c> 直索引缓冲）——
    /// 装载器 <c>sub_14028A6E0</c>；Field 20 B/条 Type 直索引（CooldownSec 装载期 ×1000），
    /// Effect 60 B/条 ID 直索引。
    /// ★ 原版路径键 = <c>[PathInfo] EnhanceSkillTreeMagicField</c>。</summary>
    public string MagicFieldDataPath { get; init; } = "..\\Data\\Skill\\EnhanceSkillTree\\EnhanceSkillTreeMagicField.xml";

    /// <summary>强化被动树（CG 0x7E 05/07）特性开关 —— 原版 <c>dword_1444D4984</c>。
    /// ★ 静态 IDB 值 0、运行期装填（§十八 Option3Cap 同款教训在案）⇒ 本配置默认开；
    /// 原版该值的运行期来源（哪根 INI 键/开关）未取证，登记在总账 §五十七。</summary>
    /// <summary>Gate 表（原版 <c>dword_140BD4E88</c>，1000×56B 直索引）——
    /// 原版路径键 = <c>[PathInfo] Gate</c>（<c>[ServerInfo] Move loaded successfully</c> 块四件之首）。</summary>
    public string GateDataPath { get; init; } = "..\\Data\\Move\\Gate.xml";

    /// <summary>Move 列表（原版 <c>dword_14433BC34</c>，100×72B）——
    /// 原版路径键 = <c>[PathInfo] Move</c>（MemScript 词法，<c>*</c> ⇒ −1）。</summary>
    public string MoveDataPath { get; init; } = "..\\Data\\Move\\Move.txt";

    /// <summary>地图属性表（第五十轮，原版 245×40B 记录区）——
    /// 原版由 <c>sub_1402504A0</c> 装载（XML 根 <c>MapAttribute</c>，<c>MapNumber &gt; 0xF4</c> 拒）；
    /// 编排器 <c>sub_14043E590</c> 先装它再循环读 Terrain。★ Terrain 目录无独立配置键：
    /// 原版从自身基准目录拼 <c>Terrain\%s</c>，本模型从 MapAttribute.xml 落点推导 <c>..\Terrain</c>（同布局镜像）。</summary>
    public string MapAttributeDataPath { get; init; } = "..\\Data\\Move\\MapAttribute.xml";

    /// <summary>★ 第一百零七轮：原版 <c>GameServerInfo - Path.dat</c> 的部署件（<c>[PathInfo]</c> 段）。
    /// 该文件与 <see cref="IniDocument"/> <b>同格式</b>（<c>[Section]</c> + <c>Key=Value</c>）⇒ 直接复用其解析。
    /// 原版 GS 的配置目录 = <c>GameServer\DATA\</c>；本仓按部署布局镜像到 <c>Data\</c> 下。</summary>
    public string PathInfoDataPath { get; init; } = "..\\Data\\GameServerInfo - Path.dat";

    internal LuaScriptPaths ResolveLuaScripts(string baseDirectory)
    {
        string? pathInfo = ResolveDataPath(PathInfoDataPath, baseDirectory, out _);
        return LuaScriptPaths.Load(pathInfo ?? PathInfoDataPath,
            Path.Combine(baseDirectory, "Data", "Scripts"));
    }

    /// <summary>★ 数值面第一族：<c>GameServerInfo - Skill.dat</c> 的部署件（251 键 / 装载器 187 站点 /
    /// 展开 263 槽 —— 技能公式常数族）。
    /// <para><b>原版硬编码路径的等价物</b>：调用点 <c>sub_14043F1B0</c>（<c>shard_016.json</c>）里是
    /// <c>sub_140454CB0(a1, "GameServerInfo", ".\\Data\\GameServerInfo - Skill.dat")</c> ——
    /// 该字面量<b>写死在代码里</b>，不走 <c>GameServerInfo - Path.dat</c> 的 <c>[PathInfo]</c> 键
    /// （与 Skill.xml / Formula.txt 那批走 Path.dat 的表不同）。
    /// ⇒ 本属性与 <see cref="PathInfoDataPath"/> 同款默认布局，同样按
    /// <see cref="ResolveDataPath"/> 的两候选序解析（配置原样 → 二进制同侧 <c>Data\…</c> 尾段）。</para>
    /// <para>⚠ 装载器语义：<c>[GameServerInfo]</c> 节、键名大小写不敏感、值走
    /// <c>GetPrivateProfileIntA</c>（小写 <c>0x/0b/0o</c> 前缀、无前导零八进制、32 位回绕），
    /// <b>缺键 ⇒ 0</b>（原版第三参）—— 缺键<b>不是</b>「未装载」哨兵。</para></summary>
    public string SkillInfoDataPath { get; init; } = "..\\Data\\GameServerInfo - Skill.dat";

    /// <summary>★ 数值面第二族：<c>GameServerInfo - Character.dat</c> 的部署件（键面记法 785 原始键行 = 783 键 + 2 注释行 /
    /// 装载器 491 整型站点 + 7 字符串站点 / 展开 1203 槽 —— PvP/PvM 逐职业倍率、伤害常数、恢复率）。
    /// <para><b>原版硬编码路径的等价物</b>：调用点 <c>sub_14043B140</c>（<c>shard_016.json</c> 键
    /// <c>0x14043b140</c>）里是
    /// <c>sub_140446410(a1, "GameServerInfo", ".\\Data\\GameServerInfo - Character.dat")</c> ——
    /// 该字面量<b>写死在代码里</b>，不走 <c>GameServerInfo - Path.dat</c> 的 <c>[PathInfo]</c> 键。
    /// 主装载序 <c>sub_14035DF70</c>（<c>shard_014.json</c> 键 <c>0x14035df70</c>）把它排在第 <b>3</b> 位，
    /// <c>Skill.dat</c>（<c>sub_14043F1B0</c>）排第 <b>16</b> 位 ⇒ 本件<b>先于</b> <c>Skill.dat</c> 就位。
    /// ⇒ 本属性与 <see cref="SkillInfoDataPath"/> 同款默认布局，同样按
    /// <see cref="ResolveDataPath"/> 的两候选序解析（配置原样 → 二进制同侧 <c>Data\…</c> 尾段）。</para>
    /// <para>⚠ 装载器语义：<c>[GameServerInfo]</c> 节、键名大小写不敏感、整型走
    /// <c>GetPrivateProfileIntA</c>（第三参几乎全 0）、7 个浮点站点走
    /// <c>GetPrivateProfileStringA</c> + <c>atof</c>；逐职业键是<b>职业前缀</b>拼法
    /// （<c>sub_14017B850</c> = <c>std::string::insert(0, …)</c>）。
    /// <b>缺键 ⇒ 原版第三参</b>（整型 0/1、恢复率 <c>"1.0"</c>、Nova 三族 <c>"1.0"</c> 截断后的 1）
    /// —— 缺键<b>不是</b>「未装载」哨兵。</para></summary>
    public string CharacterInfoDataPath { get; init; } = "..\\Data\\GameServerInfo - Character.dat";

    /// <summary>Quest 定义表（原版 <c>unk_144340C78</c>，<b>92 B/条</b>）——
    /// 原版路径键 = <c>[PathInfo] Quest</c>（S21 实测 = <c>Quest\Quest.xml</c>）。
    /// ⚠ 此值 = 键缺失/解析落空时的<b>回退</b>；正常走 <see cref="PathInfoDataPath"/>。</summary>
    public string QuestDataPath { get; init; } = "..\\Data\\Quest\\Quest.xml";

    /// <summary>Quest 需求表（原版 <c>unk_14434C038</c>，<b>124 B/条</b>）——
    /// 原版路径键 = <c>[PathInfo] QuestObjective</c>（S21 实测 = <c>Quest\QuestObjective.txt</c>）。</summary>
    public string QuestObjectiveDataPath { get; init; } = "..\\Data\\Quest\\QuestObjective.txt";

    /// <summary>Quest 奖励表（原版 <c>sub_14042AA60</c> 装载的 <b>116 B/条</b>记录，
    /// 消费方 <c>sub_14042B990</c>）—— 原版路径键 = <c>[PathInfo] QuestReward</c>
    /// （S21 实测 = <c>Quest\QuestReward.xml</c>；⚠ 编排器槽位对位仍属推定，见取证档 §5.2）。</summary>
    public string QuestRewardDataPath { get; init; } = "..\\Data\\Quest\\QuestReward.xml";

    /// <summary>★ P0 活动发奖统一出口（2026-10-31）：EventItemBagManager.txt（Manager 登记面）——
    /// 原版编排器 <c>sub_14043D440</c> 先调 <c>sub_140388970(managerPath)</c> 装它（MemScript），
    /// 原版路径键 = <c>[PathInfo] EventItemBagManager</c>（S21 Path.dat 第 131 行 = <c>EventItemBagManager.txt</c>）。
    /// ⚠ 此值 = 键缺失/解析落空时的<b>回退</b>；正常走 <see cref="PathInfoDataPath"/>。</summary>
    public string EventItemBagManagerDataPath { get; init; } = "..\\Data\\EventItemBagManager.txt";

    /// <summary>★ P0：EventItemBag 目录（424 份单袋 XML）—— 原版路径键 = <c>[PathInfo] EventItemBag</c>
    /// （S21 Path.dat 第 132 行 = <c>EventItemBag\\</c>，注意<b>值是目录</b>）。
    /// ⚠ 目录判定不能用 <see cref="ResolveDataPath"/>（只判 <c>File.Exists</c>）⇒
    /// 用 <see cref="ResolvePathInfoDirectory"/>（<c>Directory.Exists</c> 判定）。</summary>
    public string EventItemBagDataDirectory { get; init; } = "..\\Data\\EventItemBag";

    /// <summary>★ 数值面第二族：<c>GameServerInfo - ChaosMix.dat</c> 的部署件（371 键 / 374 装载站点 /
    /// 375 槽含 1 空洞 —— 合成倍率族）。
    /// <para><b>原版硬编码路径的等价物</b>：包装 <c>sub_14043B0A0</c>（<c>shard_016.json</c> 键
    /// <c>0x14043b0a0</c>）里 <c>sub_140442E40(a1, "GameServerInfo", ".\\Data\\GameServerInfo - ChaosMix.dat")</c>
    /// —— 字面量写死在代码里，<b>不走</b> <c>GameServerInfo - Path.dat</c> 的 <c>[PathInfo]</c> 键。</para>
    /// <para>⚠ 装载器对 <c>sub_1404E2140(&amp;unk_14468BC40, N)</c> 实测 <b>0 处</b> ⇒ 本件不挂授权门。</para></summary>
    public string ChaosMixInfoDataPath { get; init; } = "..\\Data\\GameServerInfo - ChaosMix.dat";

    /// <summary>★ 数值面第二族：<c>GameServerInfo - Custom.dat</c> 的部署件（94 键 / 4 个装载器 /
    /// 102 站点 —— Custom 运营开关）。
    /// <para><b>原版硬编码路径的等价物</b>：<c>sub_140453A80</c>（<c>shard_017.json</c> 键 <c>0x140453a80</c>）、
    /// <c>sub_14043B850</c>（<c>shard_016.json</c> 键 <c>0x14043b850</c>）、<c>sub_14032AFF0</c>（<c>shard_013.json</c>）、
    /// <c>sub_140337BC0</c>（<c>shard_014.json</c>）四处共用同一个字面量
    /// <c>".\\Data\\GameServerInfo - Custom.dat"</c>。</para>
    /// <para>⚠ 本件是三个数值件里<b>唯一挂授权门</b>的：门号 <c>45/54/73/75/98/114/167/168/172/177</c>，
    /// 本仓只登记不执行（见缺口登记 §二-3：授权态未定前不复刻门态）。</para></summary>
    public string CustomInfoDataPath { get; init; } = "..\\Data\\GameServerInfo - Custom.dat";

    /// <summary>★ 数值面第二族：<c>GameServerInfo - Event.dat</c> 的部署件（32 键 / 102 站点 —— 活动开关）。
    /// <para><b>原版硬编码路径的等价物</b>：包装 <c>sub_14043C7C0</c>（<c>shard_016.json</c> 键 <c>0x14043c7c0</c>）里
    /// <c>sub_140453E80(a1, "GameServerInfo", ".\\Data\\GameServerInfo - Event.dat")</c>。</para>
    /// <para>⚠ 装载器实测 0 处授权门；包装的 4 处门只包其它路径串装载 ⇒ 本件装载恒发生。</para></summary>
    public string EventInfoDataPath { get; init; } = "..\\Data\\GameServerInfo - Event.dat";

    public bool EnhancePassiveEnabled { get; init; } = true;

    public bool InventoryCointEnabled { get; init; }
    /// <summary>★ <b>自造整数键</b>（原生 GS 无对应物）：原版的 `HWIDEventEntryLimit` 是 `[PathInfo]` <b>路径键</b> —— `sub_140440320` 把它写进路径槽 `+0x670C`，缺省串 `HWIDEventEntryLimit.txt`；该槽全镜像 disp32 扫描只有写入侧一条引用 ⇒ <b>零读者</b>，且两棵部署树下都没有该数据件。本属性只为部署兼容保留，<b>恒无消费者</b>，不要按它接功能（判据见总账 G-45 A④）。</summary>
    public int HWIDEventEntryLimit { get; init; } = 1;
    public bool CloseGameServerSaveData { get; init; } = true;

    /// <summary>
    /// 把配置里的 Data 相对路径解析为<b>真正读得到的那一个</b>；全部落空 ⇒ <b>null</b>（连同试过的候选清单）。
    ///
    /// <para>★ 候选<b>顺序即语义，勿调换</b>：
    /// ① 配置值<b>原样</b> —— 忠实原版部署布局（exe 在 <c>SERVER\GameServer</c>、数据在 <c>SERVER\Data</c>，
    ///    默认键 <c>..\Data\…</c> 是相对<b>工作目录</b>成立的）；
    /// ② <c>baseDirectory</c> + 从配置值里截出的 <c>Data\…</c> <b>尾段</b>（子目录一并保留，
    ///    故 <c>Data\Effect.txt</c> 与 <c>Data\Custom\CustomJewel.txt</c> 同一个函数都能解）——
    ///    即 csproj 以 <c>Link</c> + <c>PreserveNewest</c> 从 <c>$(ProjectDir)Data\…</c> 拷进输出目录的部署件。
    ///    配置值里没有 <c>\Data\</c> 段时（台架常注入临时绝对路径）退化为「取文件名挂到 <c>Data\</c> 下」。</para>
    ///
    /// <para>⇒ 没有候选②时，「在 checkout 里直接 <c>dotnet …GameServer.Rewrite.dll</c>」这条路
    /// <b>必然</b>读到空表（①会解析到仓库之外），而台架又各自注入临时路径 ⇒
    /// <b>默认装载路径从来没有被测过</b>（总账 §三十八.2 立账，§三十九 收口 Effect 侧）。</para>
    /// </summary>
    public static string? ResolveDataPath(string configured, string baseDirectory, out string[] tried)
    {
        ArgumentException.ThrowIfNullOrEmpty(configured, nameof(configured));
        string[] candidates =
        [
            configured,
            Path.Combine(baseDirectory, DataTail(configured)),
        ];
        tried = candidates;
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>从配置路径里截出 <c>Data\…</c> 尾段（分隔符归一）；
    /// 无该段时（台架常注入临时绝对路径）退化为挂在 <c>Data\</c> 下 —— ★ 前缀不能丢，
    /// 丢了就退成「二进制同侧的裸文件名」，第二十七轮第一版就栽在这里（自检与集成 ⑭ 同时红）。
    ///
    /// <para>⚠ <b>退化支会丢子目录</b>（第二十八轮集成用例 18 踩过，总账 §41.5①）：无 <c>Data\</c> 段时
    /// 候选② = <c>Data\&lt;文件名&gt;</c> ⇒ 对<b>放在子目录里的部署件</b>（如 <c>Data\Item\Item.xml</c>）
    /// 永远解不中，两候选全落空 ⇒ 静默退化成空表。⇒ 台架若要验「回落到部署件」这条，
    /// 注入的路径<b>必须自带 <c>Data\…\</c> 这段子目录尾段</b>（本轮写成 <c>&lt;temp&gt;\absent\Data\Item\Item.xml</c>：
    /// 尾段完整、而 <c>absent</c> 目录刻意不建 ⇒ 候选① 恒缺，回落才确定发生）。</para>
    /// </summary>
    /// <summary>
    /// ★ 第一百零七轮：按原版 <c>Path.dat</c> 的 <c>[PathInfo]</c> 键解析数据文件路径。
    ///
    /// <para><b>原版语义（一手 <c>sub_14043EE40</c>）</b>：<c>strcpy(前缀) + strcat(a1[偏移])</c> ——
    /// 即 <c>..\Data\&lt;键值&gt;</c>。本仓把键值挂到 <c>Data\</c> 下，复用
    /// <see cref="ResolveDataPath"/> 的候选序（配置原样 → 二进制同侧 <c>Data\…</c> 尾段）。
    /// 键缺失或文件落空 ⇒ 回退 <paramref name="fallback"/>。</para>
    /// </summary>
    /// <param name="pathInfoFile">已解析到的 <c>Path.dat</c> 路径（可能不存在）。</param>
    /// <param name="key"><c>[PathInfo]</c> 键名（如 <c>Quest</c>）。</param>
    /// <param name="fallback">回退路径（通常是本仓默认的 <c>..\Data\…</c> 字面量）。</param>
    public static string ResolvePathInfo(
        string pathInfoFile, string key, string fallback, string baseDirectory, out string[] tried)
    {
        if (File.Exists(pathInfoFile))
        {
            string relative = IniDocument.Load(pathInfoFile).Get("PathInfo", key, string.Empty);
            if (!string.IsNullOrWhiteSpace(relative))
            {
                string combined = "..\\Data\\" + relative;
                string? resolved = ResolveDataPath(combined, baseDirectory, out string[] fromPathInfo);
                if (resolved is not null)
                {
                    tried = fromPathInfo;
                    return resolved;
                }
            }
        }

        return ResolveDataPath(fallback, baseDirectory, out tried) ?? fallback;
    }

    /// <summary>
    /// ★ P0 活动发奖统一出口：按原版 <c>Path.dat</c> 的 <c>[PathInfo]</c> 键解析<b>目录</b>。
    ///
    /// <para><b>为什么不能复用 <see cref="ResolvePathInfo"/></b>：它用 <c>File.Exists</c> 判定，
    /// 对目录键（S21 <c>EventItemBag\\</c>）恒落空 ⇒ 静默退化成空目录。
    /// 本方法把同一套候选序（键值 / 回退 → 原样 + <c>baseDirectory</c> 的 <c>Data\…</c> 尾段）
    /// 逐条 <c>Directory.Exists</c> 判定；全落空 ⇒ 返回 <paramref name="fallback"/>（调用侧再打日志）。</para>
    /// </summary>
    /// <param name="pathInfoFile">已解析到的 <c>Path.dat</c> 路径（可能不存在）。</param>
    /// <param name="key"><c>[PathInfo]</c> 键名（P0 用 <c>EventItemBag</c>）。</param>
    /// <param name="fallback">回退目录（本仓默认 <c>..\Data\EventItemBag</c>，无尾分隔符）。</param>
    public static string ResolvePathInfoDirectory(
        string pathInfoFile, string key, string fallback, string baseDirectory, out string[] tried)
    {
        var candidates = new List<string>();
        if (File.Exists(pathInfoFile))
        {
            string relative = IniDocument.Load(pathInfoFile).Get("PathInfo", key, string.Empty);
            if (!string.IsNullOrWhiteSpace(relative))
            {
                string combined = "..\\Data\\" + relative;
                candidates.Add(combined);
                candidates.Add(Path.Combine(baseDirectory, DataTail(combined)));
            }
        }

        candidates.Add(fallback);
        candidates.Add(Path.Combine(baseDirectory, DataTail(fallback)));
        tried = candidates.ToArray();
        foreach (string candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return fallback;
    }

    private static string DataTail(string configured)
    {
        char sep = Path.DirectorySeparatorChar;
        string normalized = configured.Replace('/', sep).Replace('\\', sep);
        string marker = sep + "Data" + sep;
        int at = normalized.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            return normalized[(at + 1)..];
        }

        return "Data" + sep + Path.GetFileName(normalized);
    }

    /// <summary>
    /// ★ 换服轮：解析 <c>MoveTargetServers</c> —— <c>code=ip:port</c> 以分号分隔；
    /// 空串返回空表；条目格式错（缺端口 / 服码超 u16）整条丢弃（部署期在日志可见）。
    /// </summary>
    private static IReadOnlyDictionary<ushort, (string Ip, ushort Port)> ParseMoveTargetServers(string raw)
    {
        var table = new Dictionary<ushort, (string, ushort)>();
        foreach (string entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = entry.IndexOf('=');
            int colon = entry.LastIndexOf(':');
            if (eq <= 0 || colon <= eq + 1 || colon == entry.Length - 1
                || !ushort.TryParse(entry[..eq], out ushort code)
                || !ushort.TryParse(entry[(colon + 1)..], out ushort port))
            {
                continue;
            }

            table[code] = (entry[(eq + 1)..colon], port);
        }

        return table;
    }

    /// <summary>★ 换服轮：42 位 hex → 21B 票据；空串/长度不符/非 hex 返回 null（= 不校验）。</summary>
    private static byte[]? ParseTicketHex(string raw)
    {
        raw = raw.Trim();
        return raw.Length == 42 && TryHex(raw, out byte[]? ticket) ? ticket : null;
    }

    private static bool TryHex(string raw, out byte[]? ticket)
    {
        var bytes = new byte[raw.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
        {
            if (!byte.TryParse(raw.AsSpan(i * 2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte value))
            {
                ticket = null;
                return false;
            }

            bytes[i] = value;
        }

        ticket = bytes;
        return true;
    }

    public static GameServerConfig Load(string configPath)
    {
        IniDocument ini = IniDocument.Load(configPath);
        const string section = "GameServerInfo";        return new GameServerConfig
        {
            ServerName = ini.Get(section, "ServerName", "GameServer"),
            ServerCode = ini.GetInt32(section, "ServerCode", 20),
            MapServerGroup = ini.GetInt32(section, "MapServerGroup", 0),
            ServerLock = ini.GetInt32(section, "ServerLock", 0),
            ChatWaitTime = Math.Max(0, ini.GetInt32(section, "ChatWaitTime", 0)),
            ServerPort = ini.GetInt32(section, "ServerPort", 55901),
            ServerVersion = ini.Get(section, "ServerVersion", "1.04.05"),
            ServerSerial = ini.Get(section, "ServerSerial", ""),
            IsBattleCoreServer = ini.GetInt32(section, "IsBattleCoreServer", 0),
            BattleCoreNotice = ini.GetInt32(section, "BattleCoreNotice", 0),
            CashShopEnabled = ini.GetInt32(section, "CashShopSwitch", 0) != 0,
            DeathExpRecoveryEnabled = ini.GetInt32(section, "DeathPenaltyEXPRecoverySwitch", 0) != 0,
            BattleCoreType = ini.GetInt32(section, "BattleCoreType", 0),
            IsMarketServer = ini.GetInt32(section, "IsMarketServer", 0),
            IsArcaWarServer = ini.GetInt32(section, "IsArcaWarServer", 0),
            IsInstanceServer = ini.GetInt32(section, "IsInstanceServer", 0),
            DataServerAddress = ini.Get(section, "DataServerAddress", "127.0.0.1"),
            DataServerPort = ini.GetInt32(section, "DataServerPort", 55960),
            JoinServerAddress = ini.Get(section, "JoinServerAddress", "127.0.0.1"),
            JoinServerPort = ini.GetInt32(section, "JoinServerPort", 55970),
            MoveTargetServers = ParseMoveTargetServers(ini.Get(section, "MoveTargetServers", "")),
            MapServerRoutes = ParseMapServerRoutes(ini.Get(section, "MapServerRoutes", "")),
            JoinMoveAuthTicket = ParseTicketHex(ini.Get(section, "JoinMoveAuthTicket", "")),
            ConnectServerAddress = ini.Get(section, "ConnectServerAddress", "127.0.0.1"),
            ConnectServerPort = ini.GetInt32(section, "ConnectServerPort", 55557),
            ConnectServerHeartbeatMs = ini.GetInt32(section, "ConnectServerHeartbeatMs", 5000),
            EXDataServerAddress = ini.Get(section, "EXDataServerAddress", "127.0.0.1"),
            EXDataServerPort = ini.GetInt32(section, "EXDataServerPort", 55981),
            PersonalShopFeature169 = ini.GetInt32(section, "PersonalShopFeature169", 0) != 0,
            // ★ R2：原生键优先；PersonalShopTaxRate 仅为旧部署兼容回退。
            PersonalShopMoneyCommisionRate = Math.Clamp(ini.GetInt32(section, "PersonalShopMoneyCommisionRate",
                ini.GetInt32(section, "PersonalShopTaxRate", 0)), 0, 100),
            PersonalShopJewelCommisionRate = Math.Clamp(ini.GetInt32(section, "PersonalShopJewelCommisionRate", 0), 0, 100),
            PersonalShopBotSellerNames = ini.Get(section, "PersonalShopBotSellerNames", string.Empty),
            MasterSkillTreePoint = Math.Max(0, ini.GetInt32(section, "MasterSkillTreePoint", 1)),
            MasterSkillTreeMaxLevel = Math.Max(0, ini.GetInt32(section, "MasterSkillTreeMaxLevel", 400)),
            // ★ 2026-11-03 R206：`PlusStatPoint`（原生 dword_1444D4734）—— 任务奖励 Type 4 的 LP 乘数。
            PlusStatPoint = Math.Max(0, ini.GetInt32(section, "PlusStatPoint", 1)),
            MaxStatPoints = Enumerable.Range(0, 4).Select(i => ini.GetInt32(section, $"MaxStatPoint_AL{i}", 0)).ToArray(),
            FruitAddPointMin = ini.GetInt32(section, "FruitAddPointMin", 0),
            FruitAddPointMax = ini.GetInt32(section, "FruitAddPointMax", 0),
            FruitSubPointMin = ini.GetInt32(section, "FruitSubPointMin", 0),
            FruitSubPointMax = ini.GetInt32(section, "FruitSubPointMax", 0),
            FruitAddSuccessRates = Enumerable.Range(0, 4).Select(i => ini.GetInt32(section, $"FruitAddPointSuccessRate_AL{i}", 0)).ToArray(),
            FruitSubSuccessRates = Enumerable.Range(0, 4).Select(i => ini.GetInt32(section, $"FruitSubPointSuccessRate_AL{i}", 0)).ToArray(),
            // ★ G-36/G-38④：原生 sub_14044FB10 相邻读两键 —— a1+61060 = PersonalCodeCheck、
            //   a1+61064 = PersonalCodeChange；后者 =1 把个人码比较退化成 4 字节前缀（sub_1404A9040）。
            //   本包 505 键表只有前者 ⇒ PersonalCodeChange 按原生缺省 0（全长截断支），不伪造。
            PersonalCodeCheck = ini.GetInt32(section, "PersonalCodeCheck", 0) != 0,
            PersonalCodeChange = ini.GetInt32(section, "PersonalCodeChange", 0),
            // ★ 活动清单推送的四把 Common 侧开关（原生 sub_14044FB10 的 a1+62860/+62908/+62904/+62912
            //   = 槽 15715/15727/15726/15728）。第三参全 0 ⇒ 缺键即关，与 EventSwitchListProtocol 的
            //   「主开关 0 ⇒ 一帧都不发」同判据；部署件四键均为 1。
            EventInventorySwitch = ini.GetInt32(section, "EventInventorySwitch", 0),
            BombHuntSwitch = ini.GetInt32(section, "BombHuntSwitch", 0),
            JewelBingoSwitch = ini.GetInt32(section, "JewelBingoSwitch", 0),
            BallsAndCowsSwitch = ini.GetInt32(section, "BallsAndCowsSwitch", 0),
            MaxWorkerThread = ini.GetInt32(section, "MaxWorkerThread", 8),
            WriteChatLog = ini.GetBoolean(section, "WriteChatLog", false),
            LanguageDataPath = ini.Get(section, "LanguageDataPath", "..\\Data\\Lang\\English.xml"),
            GameMasterDataPath = ini.Get(section, "GameMasterDataPath", "..\\Data\\Util\\GameMaster.txt"),
            CommandConfigPath = ini.Get(section, "CommandConfigPath", "..\\Data\\GameServerInfo - Command.dat"),
            SourceConfigPath = configPath,
            PathInfoDataPath = ini.Get(section, "PathInfoDataPath", "..\\Data\\GameServerInfo - Path.dat"),
            WriteProtocolDebug = ini.GetBoolean(section, "WriteProtocolDebug", false),
            MaxPacketPerSecond = ini.GetInt32(section, "MaxPacketPerSecond", 0),
            MaxPacketPerSecondBannedSwitch = ini.GetInt32(section, "MaxPacketPerSecondBannedSwitch", 0),
            UseControlIp = ini.GetInt32(section, "UseControlIP", 0) == 1,
            // ★ 2026-11-03：三个"写了不生效"的开关按部署对齐接出（槽位见属性注释）。
            TradeSwitch = ini.GetInt32(section, "TradeSwitch", 1),
            PersonalShopSwitch = ini.GetInt32(section, "PersonalShopSwitch", 1),
            DuelSwitch = ini.GetInt32(section, "DuelSwitch", 1),
            GuildCreateSwitch = ini.GetInt32(section, "GuildCreateSwitch", 1),
            GuildDeleteSwitch = ini.GetInt32(section, "GuildDeleteSwitch", 1),
            AntiSpeedEnable = ini.GetInt32(section, "AntiSpeedEnable", 1),
            AutoBanCheat = ini.GetInt32(section, "AutoBanCheat", 0),
            GuildCreateMinLevel = ini.GetInt32(section, "GuildCreateMinLevel", 0),
            GuildCreateMinReset = ini.GetInt32(section, "GuildCreateMinReset", 0),
            SpecialAntihackEnabled = ini.GetInt32(section, "SpecialAntihackEnabled", 0),
            SendGlobalPostInCheatDetection = ini.GetInt32(section, "SendGlobalPostInCheatDetection", 0),
            ToleranceValueChainDriver = ini.GetInt32(section, "ToleranceValueChainDriver", 0),
            ToleranceValueBeastUppercut = ini.GetInt32(section, "ToleranceValueBeastUppercut", 0),
            ToleranceValueDragonSlayer = ini.GetInt32(section, "ToleranceValueDragonSlayer", 0),
            ToleranceValueDarkSide = ini.GetInt32(section, "ToleranceValueDarkSide", 0),
            MasterSkillTree = ini.GetInt32(section, "MasterSkillTree", 1),
            EnhanceSkillTree = ini.GetInt32(section, "EnhanceSkillTree", 1),
            // ★ 2026-11-03 R206：`AllowUseMasterLevelInMoveAfterReset`（原生 dword_1444D52AC）——
            //   传送等级窗的「强制把大师级加进等级」开关；部署件 = 0。
            AllowUseMasterLevelInMoveAfterReset =
                ini.GetInt32(section, "AllowUseMasterLevelInMoveAfterReset", 0),
            ServerMaxUserNumber = ini.GetInt32(section, "ServerMaxUserNumber", 2500),
            WriteAntiHackLog = ini.GetBoolean(section, "WriteAntiHackLog", false),
            AntihackGlobalAnnounceCheater = ini.GetInt32(section, "AntihackGlobalAnnounceCheater", 0),
            AntihackDisconnectCharacter = ini.GetInt32(section, "AntihackDisconnectCharacter", 0),
            AntihackBanCharacter = ini.GetInt32(section, "AntihackBanCharacter", 0),
            AntihackBanHardwareId = ini.GetInt32(section, "AntihackBanHardwareId", 0),
            AntihackOnMoveDistanceX = ini.GetInt32(section, "AntihackOnMoveDistanceX", 15),
            AntihackOnMoveDistanceY = ini.GetInt32(section, "AntihackOnMoveDistanceY", 15),
            AntihackMoveDistanceOnWalk = ini.GetInt32(section, "AntihackMoveDistanceOnWalk", 3),
            AntihackMoveDistanceOnWalkTolerance = ini.GetInt32(section, "AntihackMoveDistanceOnWalkTolerance", 2),
            AntihackOnTeleportDistanceX = ini.GetInt32(section, "AntihackOnTeleportDistanceX", 200),
            AntihackWalkJumperGate = ini.GetInt32("GameServerInfo", "AntihackWalkJumperGate", 0) != 0,
            // ★ 2026-11-03：目标过滤尾段对抗关系门（缺省 1 = 原生默认拒绝门）。
            TargetFilterPvpGate = ini.GetInt32(section, "TargetFilterPvpGate", 0) != 0,
            AntihackOnTeleportDistanceY = ini.GetInt32(section, "AntihackOnTeleportDistanceY", 200),
            // sub_1404B5130 的 Class 0..15 前缀；原生不把这些值按地图索引，也不缩放单位。
            AntihackBasicDelayToleranceByClass = new[] { "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL", "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS" }
                .Select(prefix => ini.GetInt32(section, prefix + "AntihackBasicDelayTolerance", 100)).ToArray(),
            CustomDebuffInRelog = ini.GetBoolean(section, "CustomDebuffInRelog", false),
            CustomKeepBuffOnDie = ini.GetBoolean(section, "CustomKeepBuffOnDie", false),
            CustomLeavePartyInRelog = ini.GetBoolean(section, "CustomLeavePartyInRelog", false),
            CustomNoTwistingInPvP = ini.GetBoolean(section, "CustomNoTwistingInPvP", false),
            QuestWindowsPath = ini.Get(section, "QuestWindowsPath", "..\\Data\\Custom\\QuestWindows.xml"),
            EventItemBagManagerDataPath = ini.Get(section, "EventItemBagManagerDataPath", "..\\Data\\EventItemBagManager.txt"),
            EventItemBagDataDirectory = ini.Get(section, "EventItemBagDataDirectory", "..\\Data\\EventItemBag"),
            ChaosMixInfoDataPath = ini.Get(section, "ChaosMixInfoDataPath", "..\\Data\\GameServerInfo - ChaosMix.dat"),
            CustomInfoDataPath = ini.Get(section, "CustomInfoDataPath", "..\\Data\\GameServerInfo - Custom.dat"),
            EventInfoDataPath = ini.Get(section, "EventInfoDataPath", "..\\Data\\GameServerInfo - Event.dat"),
            CustomJewelPath = ini.Get(section, "CustomJewelPath", "..\\Data\\Custom\\CustomJewel.txt"),
            CharacterCreationLimitPath = ini.Get(section, "CharacterCreationLimitPath", "..\\Data\\Character\\CharacterCreationLimit.xml"),
            ItemDataPath = ini.Get(section, "ItemDataPath", "..\\Data\\Item\\Item.xml"),
            MonsterDataPath = ini.Get(section, "MonsterDataPath", "..\\Data\\Monster\\Monster.xml"),
            MonsterSetBaseDataPath = ini.Get(section, "MonsterSetBaseDataPath", "..\\Data\\Monster\\MonsterSetBase\\000 - Lorencia.xml"),
            MonsterSetBaseMap = ini.GetInt32(section, "MonsterSetBaseMap", 0),
            MonsterSetBaseDataDirectory = ini.Get(section, "MonsterSetBaseDataDirectory", "..\\Data\\Monster\\MonsterSetBase"),
            KanturuMonsterSetBaseDataPath = ini.Get(section, "KanturuMonsterSetBaseDataPath",
                "..\\Data\\Monster\\MonsterSetBase\\KanturuMonsterSetBase.txt"),
            // Existing single-file deployments retain their explicit source until the
            // operator supplies a map whitelist/directory. Fresh defaults use every
            // shipped map file ("all" = directory scan; explicit lists remain supported).
            MonsterSetBaseMaps = ini.Get(section, "MonsterSetBaseMaps",
                ini.Get(section, "MonsterSetBaseDataDirectory", "").Length == 0
                    && ini.Get(section, "MonsterSetBaseDataPath", "").Length != 0 ? "" : MonsterSpawnDirectory.AllMaps),
            EnableMonsterSimulation = ini.GetBoolean(section, "EnableMonsterSimulation", true),
            NormalAttackIntervalMs = Math.Clamp(ini.GetInt32(section, "NormalAttackIntervalMs", 300), 100, 10_000),
            // ★ 2026-10-27：缺省值对齐原生 sub_14044FB10 —— 该函数对
            //   AddExperienceRate_AL0..3 / MoneyAmountDropRate_AL0..3 / AddMasterExperienceRate_AL0..3
            //   三类键的 GetPrivateProfileIntA 第三参**全部是 0**（伪码 shard_017 亲取）。
            //   此前我方写成 10 / 50，等于「缺件时凭空多给 10% 经验、50% 金币」，
            //   恰好掩盖了 Common.dat 缺失这一根因（A-N4）。
            AddExperienceRates = Enumerable.Range(0, 4).Select(i => Math.Max(0, ini.GetInt32(section, $"AddExperienceRate_AL{i}", 0))).ToArray(),
            MoneyAmountDropRates = Enumerable.Range(0, 4).Select(i => Math.Max(0, ini.GetInt32(section, $"MoneyAmountDropRate_AL{i}", 0))).ToArray(),
            MoneyDropTime = Math.Clamp(ini.GetInt32(section, "MoneyDropTime", 30), 1, 3600),
            // ★ G-02：与上两行同源同判据 —— 原生 sub_14044FB10 对 ItemDropRate_AL0..3 的
            //   GetPrivateProfileIntA 第三参也是 0（shard_017:870-887 亲取）。
            ItemDropRates = Enumerable.Range(0, 4).Select(i => Math.Max(0, ini.GetInt32(section, $"ItemDropRate_AL{i}", 0))).ToArray(),
            ItemDropTime = Math.Clamp(ini.GetInt32(section, "ItemDropTime", 30), 1, 3600),
            // ★ 磨损腿配置倍率三键：原生 sub_14044FB10 的 GetPrivateProfileIntA 第三参 = 0
            //   （配置槽 a1+61868/+61876/+61880），负值按 0 收（同 AddExperienceRates 的 Math.Max 口径）。
            WingDurabilityRate = Math.Max(0, ini.GetInt32(section, "WingDurabilityRate", 0)),
            PendantDurabilityRate = Math.Max(0, ini.GetInt32(section, "PendantDurabilityRate", 0)),
            RingDurabilityRate = Math.Max(0, ini.GetInt32(section, "RingDurabilityRate", 0)),
            MaxItemOption = Math.Clamp(ini.GetInt32(section, "MaxItemOption", 4), 1, 7),
            PveBaseExperiencePercent = Math.Max(0, ini.GetInt32(section, "PveBaseExperiencePercent", 100)),
            PartyExperienceRates = Enumerable.Range(1, 5).Select(i => Math.Max(0,
                ini.GetInt32(section, $"PartyGeneralExperience{i}", 0))).ToArray(),
            SpecialPartyExperienceRates = Enumerable.Range(1, 5).Select(i => Math.Max(0,
                ini.GetInt32(section, $"PartySpecialExperience{i}", 0))).ToArray(),
            PartyExperienceRenewal = ini.GetBoolean(section, "PartyRenewelExpBonus", false),
            PartyCalcExpByTopLevel = ini.GetBoolean(section, "PartyCalcExpByTopLevel", false),
            RewardMasterLevelsEnabled = ini.GetBoolean(section, "MasterSkillTree", true),
            AddMasterExperienceRates = Enumerable.Range(0, 4).Select(i => Math.Max(0,
                ini.GetInt32(section, $"AddMasterExperienceRate_AL{i}", 0))).ToArray(),
            PartyRenewalExperienceMultipliers = Enumerable.Range(1, 5).Select(i => ReadRewardMultiplier(
                ini.Get(section, $"PartyGeneralRenewalExperiencie{i}", "1.0"))).ToArray(),
            SpecialPartyRenewalExperienceMultipliers = Enumerable.Range(1, 5).Select(i => ReadRewardMultiplier(
                ini.Get(section, $"PartySpecialRenewalExperiencie{i}", "1.0"))).ToArray(),
            MapManagerDataPath = ini.Get(section, "MapManagerDataPath", "..\\Data\\MapManager.txt"),
            LevelUpPointsByClass = new[] { "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL", "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS" }
                .Select((name, i) => Math.Clamp(ini.GetInt32(section, name + "LevelUpPoint", i is 3 or 4 or 6 or 7 ? 7 : 5), 0, 1000)).ToArray(),
            ItemValueDataPath = ini.Get(section, "ItemValueDataPath", "..\\Data\\Item\\ItemValue.txt"),
            ExperienceTableDataPath = ini.Get(section, "ExperienceTableDataPath", "..\\Data\\Util\\ExperienceTable.txt"),
            EventMapEntryInfoDataPath = ini.Get(section, "EventMapEntryInfoDataPath",
                "..\\Data\\Event\\EventMapEntryInfoManager.xml"),
            BloodCastleDataPath = ini.Get(section, "BloodCastleDataPath",
                "..\\Data\\Event\\BloodCastle.dat"),
            BossBattleEventDataPath = ini.Get(section, "BossBattleEventDataPath",
                "..\\Data\\Event\\BossBattleEvent.xml"),
            LuckySystemDataPath = ini.Get(section, "LuckySystemDataPath",
                "..\\Data\\Item\\Lucky Item - Settings\\LuckySystem.xml"),
            ShopManagerDataPath = ini.Get(section, "ShopManagerDataPath", "..\\Data\\ShopManager.txt"),
            ShopDataPath = ini.Get(section, "ShopDataPath", "..\\Data\\Shop"),
            Item380TypeDataPath = ini.Get(section, "Item380TypeDataPath", "..\\Data\\Item\\380 Items - Setting\\380ItemType.txt"),
            ItemOptionRateDataPath = ini.Get(section, "ItemOptionRateDataPath", "..\\Data\\Item\\ItemOptionRate.txt"),
            ItemGradeOptionDataPath = ini.Get(section, "ItemGradeOptionDataPath", "..\\Data\\Item\\ItemGradeOption.xml"),
            ItemDecompositionDataPath = ini.Get(section, "ItemDecompositionDataPath",
                "..\\Data\\Item\\ItemDecomposition - Settings\\ItemDecomposition.xml"),
            MasteryItemOptionDataPath = ini.Get(section, "MasteryItemOptionDataPath",
                "..\\Data\\Item\\Mastery - Settings\\MasteryOption.xml"),
            MasteryItemOptionRateDataPath = ini.Get(section, "MasteryItemOptionRateDataPath",
                "..\\Data\\Item\\Mastery - Settings\\MasteryOptionRate.xml"),
            MasteryChangeItemOptionDataPath = ini.Get(section, "MasteryChangeItemOptionDataPath",
                "..\\Data\\Item\\Mastery - Settings\\MasteryChangeOption.xml"),
            MasteryItemMixDataPath = ini.Get(section, "MasteryItemMixDataPath",
                "..\\Data\\Item\\Mastery - Settings\\MasteryItemMix.xml"),
            SocketSystemCombinationMixDataPath = ini.Get(section, "SocketSystemCombinationMixDataPath",
                "..\\Data\\Item\\SocketSystemCombination - Settings\\SocketSystemCombinationMix.xml"),
            SocketSystemCombinationUpgradeDataPath = ini.Get(section, "SocketSystemCombinationUpgradeDataPath",
                "..\\Data\\Item\\SocketSystemCombination - Settings\\SocketSystemCombinationMixUpgrade.xml"),
            ItemEquipmentDataPath = ini.Get(section, "ItemEquipmentDataPath", "..\\Data\\Item\\ItemEquipment.xml"),
            WingAttributeDataPath = ini.Get(section, "WingAttributeDataPath", "..\\Data\\Item\\WingAttribute.txt"),
            EarringSystemDataPath = ini.Get(section, "EarringSystemDataPath", "..\\Data\\Item\\EarringItemOption.txt"),
            GuardianMixDataPath = ini.Get(section, "GuardianMixDataPath",
                "..\\Data\\Item\\Guardian - Settings\\GuardianMix.txt"),
            GuardianOptionDataPath = ini.Get(section, "GuardianOptionDataPath",
                "..\\Data\\Item\\Guardian - Settings\\GuardianOption.txt"),
            ArtifactSystemDataPath = ini.Get(section, "ArtifactSystemDataPath",
                "..\\Data\\Item\\ArtifactSystem - Settings\\ArtifactSystem.xml"),
            CollectItemCountDataPath = ini.Get(section, "CollectItemCountDataPath",
                "..\\Data\\Item\\CollectItemCount.xml"),
            WingCoreDataPath = ini.Get(section, "WingCoreDataPath", "..\\Data\\Item\\WingCore.xml"),
            LegendaryItemDataPath = ini.Get(section, "LegendaryItemDataPath", "..\\Data\\Item\\LegendaryItem.xml"),
            ItemOptionDataPath = ini.Get(section, "ItemOptionDataPath",
                "..\\Data\\Item\\ItemOption - Settings\\ItemOption.xml"),
            SetItemOptionDataPath = ini.Get(section, "SetItemOptionDataPath",
                "..\\Data\\Item\\SetItem - Settings\\SetItemOption.xml"),
            ItemDropDataPath = ini.Get(section, "ItemDropDataPath", "..\\Data\\Item\\ItemDrop.xml"),
            SetItemTypeDataPath = ini.Get(section, "SetItemTypeDataPath", "..\\Data\\Item\\SetItem - Settings\\SetItemType.xml"),
            ItemToolTipLevelDataPath = ini.Get(section, "ItemToolTipLevelDataPath", "..\\Data\\Item\\ItemToolTipLevel.xml"),
            ArchangelUpgradeDataPath = ini.Get(section, "ArchangelUpgradeDataPath",
                "..\\Data\\Item\\ArchangelUpgrade - Setting\\ArchangelUpgradeMix.xml"),
            MuunInfoDataPath = ini.Get(section, "MuunInfoDataPath", "..\\Data\\Item\\Muun - Settings\\MuunInfo.xml"),
            EffectDataPath = ini.Get(section, "EffectDataPath", "..\\Data\\Effect.txt"),
            MiningDataPath = ini.Get(section, "MiningDataPath", "..\\Data\\Mining.txt"),
            SkillDataPath = ini.Get(section, "SkillDataPath", "..\\Data\\Skill\\Skill.xml"),
            MasterSkillTreeDataPath = ini.Get(section, "MasterSkillTreeDataPath", "..\\Data\\Skill\\MasterSkillTree.xml"),
            FormulaDataPath = ini.Get(section, "FormulaDataPath", "..\\Data\\Skill\\Formula.txt"),
            EnhanceSkillTreeDataPath = ini.Get(section, "EnhanceSkillTreeDataPath", "..\\Data\\Skill\\EnhanceSkillTree\\EnhanceSkillTree.xml"),
            EnhanceSkillTreePassiveDataPath = ini.Get(section, "EnhanceSkillTreePassiveDataPath", "..\\Data\\Skill\\EnhanceSkillTree\\EnhanceSkillTreePassive.xml"),
            MagicFieldDataPath = ini.Get(section, "MagicFieldDataPath", "..\\Data\\Skill\\EnhanceSkillTree\\EnhanceSkillTreeMagicField.xml"),
            GateDataPath = ini.Get(section, "GateDataPath", "..\\Data\\Move\\Gate.xml"),
            MoveDataPath = ini.Get(section, "MoveDataPath", "..\\Data\\Move\\Move.txt"),
            MapAttributeDataPath = ini.Get(section, "MapAttributeDataPath", "..\\Data\\Move\\MapAttribute.xml"),
            // ★ 数值面第二族（Character.dat）。⚠ 锚点说明：本文件同族的 SkillInfoDataPath 在 HEAD 上
            //   **只有属性默认值、没有 ini 映射行**（全仓 grep 仅属性/消费点三处），故无法「插在
            //   SkillInfoDataPath = ini.Get(...) 之后」；这里挂在同一段路径映射的末尾，
            //   缺键默认值与属性默认值逐字一致（ini 里没有该键时行为不变）。
            CharacterInfoDataPath = ini.Get(section, "CharacterInfoDataPath", "..\\Data\\GameServerInfo - Character.dat"),
            EnhancePassiveEnabled = ini.GetBoolean(section, "EnhancePassiveEnabled", true),
            InventoryCointEnabled = ini.GetBoolean(section, "InventoryCointEnabled", false),
            HWIDEventEntryLimit = ini.GetInt32(section, "HWIDEventEntryLimit", 1),
            CloseGameServerSaveData = ini.GetBoolean(section, "CloseGameServerSaveData", true),
        };
    }

    private static float ReadRewardMultiplier(string text)
        => float.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)
            ? Math.Max(0, value) : 0;
}







