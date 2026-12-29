using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// <c>GameServerInfo - Event.dat</c>（32 键 / 102 装载站点 / 99 个 <c>a1</c> 槽 + 3 个进程级全局）的类型化模型。
///
/// <para><b>一手来源</b>：装载器 <c>sub_140453E80</c>（<c>ida_pseudo/GameServer_pseudo/shard_017.json</c>
/// 键 <c>0x140453e80</c>，29,254 字符）；包装 <c>sub_14043C7C0</c>（<c>shard_016.json</c> 键
/// <c>0x14043c7c0</c>，8,683 字符）= <c>EnterCriticalSection</c> → <c>sub_140453E80(a1, "GameServerInfo",
/// ".\\Data\\GameServerInfo - Event.dat")</c> → 约 20 条路径串装载（<c>a1 + 16908</c> 起）→
/// 末段 3 个 <c>EvolutionMonster*</c> 全局读。调用点 = 主编排器 <c>sub_14035DF70</c>
/// （<c>shard_014.json</c> 键 <c>0x14035df70</c>）里的<b>第 6 个</b>装载步
/// （<c>sub_14043B540</c>（Common）之后、<c>sub_14043D440</c>（EventItemBag）之前）。</para>
///
/// <para><b>授权门</b>：装载器 <c>sub_140453E80</c> 实测 <b>0 处</b> <c>sub_1404E2140</c>；
/// 包装里 4 处（gate <c>19/24/44/159</c>）只包住**别的**路径串装载（<c>a1 + 26124/29452/25868</c> 那几条），
/// 3 个 <c>EvolutionMonster*</c> 读点在 gate 之前、<b>无门</b> ⇒ 本件装载恒发生。</para>
///
/// <para><b>部署件</b>：<c>Data\GameServerInfo - Event.dat</c>，2,516 B，
/// sha256 <c>ed9320410371dddc79ac7d0585188c6ca7b776e478cac402c6a4d0dc68c62128</c> ——
/// 与 <c>S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\GameServer\DATA\</c> 及
/// <c>S21\奇迹 S21-1-2\…\MUS2026\SERVER\GameServer\DATA\</c> 两份<b>逐字节全等</b>（实测同 sha256）。
/// 实测 32 个 <c>Key = Value</c>、1 个 <c>[GameServerInfo]</c> 节、82 个 CRLF、<b>无重复键</b>、
/// 全整数、无 <c>0x</c>/八进制写法。</para>
///
/// <para><b>⚠ 接而未消费 → 2026-10-30 首次接上生产消费</b>：本表此前只做到「装载 + 类型化访问口 +
/// 审计登记」。★ <b>本段原写「全伪码库扫槽号 <c>15738..15947</c> 只命中装载器自身与无关字面量」，
/// 这句是错的</b> —— 与 <see cref="ChaosMixInfoTable"/> 同一课：<c>tools/gs_numeric_consumer_evidence.py</c>
/// 把 <c>off_1444C54F0</c> 基址解析成具名全局后，本件槽区共有 <b>182</b> 条引用可查
/// （<c>docs/evidence/numeric-consumers-2026-10-29/config_global_references.tsv</c>）；
/// 原判为否是因为只按<strong>裸偏移字面量</strong>搜，而原版访问这批槽走的是解析后的具名全局
/// （血堡 <c>15857 → dword_1444D4CB4</c>、BossBattle <c>15945 → dword_1444D4E14</c>，
/// 映射式 <c>addr = 0x1444D4AD8 + (slot - 15738) * 4</c> 已两处交叉验证）。
/// ⇒ 现在本表有两条<b>生产</b>消费腿：
/// <list type="bullet">
/// <item><see cref="EventEnableGate"/> —— <c>0x1403D8CE0</c> 八段「读该域自己的 Event 槽决定要不要
///   <c>SetState BLANK</c>」，挂进 <see cref="EventActivityController.Tick"/> 的阶段机（关 ⇒ 恒 Blank，
///   入场给 <see cref="EventEntryReject.SwitchOff"/>）。</item>
/// <item><see cref="EventSwitchListProtocol"/> —— DG <c>0x26</c>（<c>sub_1403423F0</c> 的
///   <c>case 0x26</c> → <c>sub_14035C4C0</c>）把开着的开关逐个推成 <c>C1 08 A7 36 ⟨类型⟩</c>，
///   其中九支的数值来自本表。端到端在 <c>--event-switch-list-test</c>：部署件下客户端真的收到
///   <c>00 08 09 0B 13 15</c> 六帧，且只改件的字节就能让它缩到四帧。</item>
/// <item>★ <b>2026-10-31 G-29 已消费</b> <see cref="BloodCastleMaxUser"/>（槽 15858）：
///   实例服 0x9A 的人数门原生 <c>dword_1444D4CB8</c> 静态 0、无写者，部署件又缺该键
///   ⇒ <c>count &gt;= 0</c> 恒满（code 5）；本仓 <c>HandleInstanceEventEntry</c> 直接读本键，
///   缺键/0 拒绝，件里显式 &gt;0 才放行。</item>
/// <item>★ <b>仍未消费</b>的是本件的其余数值面（<c>*PkCanEnter</c> /
///   <c>CastleSiege*</c> / <c>Crywolf*</c> / <c>IllusionTemple*</c> 等），以及「谁把 DG 0x26 发过来」
///   这一侧的 DS 实装 —— 不得把本表读成「活动数值全面已生效」。</item>
/// </list></para>
///
/// <para><b>对账（部署件 vs 装载站点）</b>：102 站点里只有 <b>32</b> 个键在文件里（29 槽 + 3 全局），
/// <b>70</b> 个槽站点缺键（<c>BloodCastle*</c> / <c>CastleSiege*</c> / <c>ChaosCastle*</c> / <c>Crywolf*</c> /
/// <c>DevilSquare*</c> / <c>DoubleGoer*</c> / <c>IllusionTemple*</c> 等 S21 已裁掉的老活动组）；
/// 文件里<b>没有</b>未被读取的键（32/32 全命中）。缺键 ⇒ 原版第三参 <b>0</b>（99 个槽站点第三参全 0）。</para>
///
/// <para>★ 槽 <c>15753..15856</c>（104 槽）与 <c>15893..15899</c>（7 槽）是<b>空洞</b>：
/// 前者不属本件任一站点，后者属 <c>GameServerInfo - Custom.dat</c> 的 <c>ItemCointValue*</c> 组
/// （装载器 <c>sub_140453A80</c>）。两段都按「非本件」处理，<see cref="Get"/> 越界/空洞返 0。</para>
/// </summary>
internal sealed class EventInfoTable
{
    /// <summary>本件第一个槽号（<c>a1[15738]</c> = <c>MapleLeafSwitch</c>）。</summary>
    public const int FirstSlot = 15738;

    /// <summary>本件最后一个槽号（<c>a1[15947]</c> = <c>BossBattleMaxUser</c>，经 <c>result</c> 回写）。</summary>
    public const int LastSlot = 15947;

    /// <summary><c>a1</c> 槽站点数（<b>99</b> = 91 个字面 <c>a1[N]</c> + 7 个「暂存变量再回写」 + 1 个 <c>result</c> 回写槽）。</summary>
    public const int SlotSiteCount = 99;

    /// <summary>进程级全局站点数（包装里 3 个 <c>EvolutionMonster*</c>，不落 <c>a1</c>）。</summary>
    public const int GlobalSiteCount = 3;

    /// <summary>站点总数（<b>102</b> = <see cref="SlotSiteCount"/> + <see cref="GlobalSiteCount"/>）。</summary>
    public const int SiteCount = SlotSiteCount + GlobalSiteCount;

    /// <summary>第一段空洞起点（<c>a1[15753..15856]</c>，104 槽，非本件）。</summary>
    public const int FirstHoleStart = 15753;

    /// <summary>第一段空洞终点。</summary>
    public const int FirstHoleEnd = 15856;

    /// <summary>
    /// <b>槽号 → 键名 → 原版第三参</b> 全表（99 条，按槽号升序）。
    /// <para>★ 顺序即 <c>a1</c> 的 dword 顺序。装载器源码里 <c>a1[15942..15944]</c> 与
    /// <c>a1[15738..15752]</c> 是**倒着**写的（先 Raklion/Tormented/Labyrinth，再 MapleLeaf…），
    /// 本表按槽号排序，不照抄文本次序。</para>
    /// </summary>
    private static readonly SlotSite[] SlotSites =
    [
        new(15738, "MapleLeafSwitch", 0),
        new(15739, "20THAnniversarySwitch", 0),
        new(15740, "MonsterEggSwitch", 0),
        new(15741, "LunarNewYearSwitch", 0),
        new(15742, "MerryChristmasSwitch", 0),
        new(15743, "NewYearSwitch", 0),
        new(15744, "CherryBlossomSwitch", 0),
        new(15745, "ChickenSwitch", 0),
        new(15746, "BlessingBoxSwitch", 0),
        new(15747, "PlayTimeEventSwitch", 0),
        new(15748, "PlayTimeEventMaxRound", 0),
        new(15749, "PlayTimeEventMinLevel", 0),
        new(15750, "PlayTimeEventPlayRoundHour", 0),
        new(15751, "PlayTimeEventPlayMulHour", 0),
        new(15752, "PlayTimeEventRewardType", 0),
        new(15857, "BloodCastleEvent", 0),
        new(15858, "BloodCastleMaxUser", 0),
        new(15859, "CustomMinRemainingTimeToGetReward", 0),
        new(15860, "BloodCastleNeedCloakToOpenInterface", 0),
        new(15861, "BonusManagerSwitch", 0),
        new(15862, "BloodCastleDeleteClassAdvantage", 0),
        new(15863, "DevilSquareDeleteClassAdvantage", 0),
        new(15864, "CastleDeepEvent", 0),
        new(15865, "CastleDeepEventTime", 0),
        new(15866, "CastleSiegeEvent", 0),
        new(15867, "CastleSiegeCycleStartYear", 0),
        new(15868, "CastleSiegeCycleStartMonth", 0),
        new(15869, "CastleSiegeCycleStartDay", 0),
        new(15870, "CastleSiegeSpecificState", 0),
        new(15871, "CastleSiegeStateStartYear", 0),
        new(15872, "CastleSiegeStateStartMonth", 0),
        new(15873, "CastleSiegeStateStartDay", 0),
        new(15874, "CastleSiegeStateStartHour", 0),
        new(15875, "CastleSiegeStateStartMinute", 0),
        new(15876, "CastleSiegeOffensiveWeaponDamage", 0),
        new(15877, "CastleSiegeDefensiveWeaponDamage", 0),
        new(15878, "CastleSiegeDecayAccumulatedTimeValue", 0),
        new(15879, "DisableHelperInCrownRoom", 0),
        new(15880, "MaxDistanceToGetSwitch", 0),
        new(15881, "CastleSiegeLowerAccumulatedTimeValue", 0),
        new(15882, "CastleSiegeMoveDarkHorseinCrown", 0),
        new(15883, "CastleSiegeEnableCrownAssistantGuild", 0),
        new(15884, "CastleSiegeMasterMinLevelToReg", 0),
        new(15885, "CastleSiegeMinMemberToReg", 0),
        new(15886, "CastleSiegeRequireAlliance", 0),
        new(15887, "BloodCastlePkCanEnter", 0),
        new(15888, "DevilSquarePkCanEnter", 0),
        new(15889, "ChaosCastlePkCanEnter", 0),
        new(15890, "DoubleGoerPkCanEnter", 0),
        new(15891, "IllusionTemplePkCanEnter", 0),
        new(15892, "ImperialGuardianPkCanEnter", 0),
        new(15900, "ChaosCastleEvent", 0),
        new(15901, "ChaosCastleMinUser", 0),
        new(15902, "ChaosCastleBlowUserRate", 0),
        new(15903, "ChaosCastleSurvivalEvent", 0),
        new(15904, "ChaosCastleSurvivalMinUser", 0),
        new(15905, "ChaosCastleSurvivalMinLevel", 0),
        new(15906, "ChaosCastleSurvivalBlowUserRate", 0),
        new(15907, "ArcaBattleEvent", 0),
        new(15908, "ArcaBattleGuildMinUser", 0),
        new(15909, "CrywolfEvent", 0),
        new(15910, "CrywolfBenefitSwitch", 0),
        new(15911, "CrywolfBenefitChaosRate", 0),
        new(15912, "CrywolfBenefitMonsterLife", 0),
        new(15913, "CrywolfPenaltySwitch", 0),
        new(15914, "CrywolfPenaltyJewelDrop", 0),
        new(15915, "CrywolfPenaltyExperience", 0),
        new(15916, "DevilSquareEvent", 0),
        new(15917, "DevilSquareMaxUser", 0),
        new(15918, "DoubleGoerEvent", 0),
        new(15919, "DoubleGoerDifficultRate", 0),
        new(15920, "DoubleGoerReqLevel", 0),
        new(15921, "DoubleGoerReqReset", 0),
        new(15922, "DoubleGoerContribute", 0),
        new(15923, "DoubleGoerLevelCaclValue", 0),
        new(15924, "IllusionTempleEvent", 0),
        new(15925, "IllusionTempleMinUser", 0),
        new(15926, "IllusionTempleMinPartyUser", 0),
        new(15927, "IllusionTempleRewardFenrirRate", 0),
        new(15928, "IllusionTempleLeagueEvent", 0),
        new(15929, "IllusionTempleLeagueMinUser", 0),
        new(15930, "IllusionTempleLeagueMinPartyUser", 0),
        new(15931, "ImperialGuardianEvent", 0),
        new(15932, "ImperialGuardianDifficultRate", 0),
        new(15933, "ImperialGuardianReqLevel", 0),
        new(15934, "ImperialGuardianReqReset", 0),
        new(15935, "InvasionManagerSwitch", 0),
        new(15936, "KanturuEvent", 0),
        new(15937, "MossMerchantEvent", 0),
        new(15938, "MossMerchantEventTime", 0),
        new(15939, "RaklionEvent", 0),
        new(15940, "TormentedSquareBattleSwitch", 0),
        new(15941, "TormentedSquareBattleMinUser", 0),
        new(15942, "TormentedSquareSwitch", 0),
        new(15943, "LabyrinthSwitch", 0),
        new(15944, "LabyrinthLeagueSwitch", 0),
        new(15945, "BossBattleEventSwitch", 0),
        new(15946, "BossBattleEventMinLevel", 0),
        new(15947, "BossBattleMaxUser", 0),
    ];

    /// <summary>
    /// 进程级全局站点（3 条，包装 <c>sub_14043C7C0</c> 末段）：<c>EvolutionMonsterEventOnOff</c> →
    /// <c>byte_147122C70</c>（按 <c>!= 0</c> 归一成 0/1）、<c>EvolutionMonsterEventType</c> → int 全局
    /// （<c>&gt; 2</c> 时原版打 <c>[EvoMonRenewal] Init, error</c> 并跳走）、
    /// <c>EvoMonEventItemDropRate</c> → <c>dword_147122C78</c>。
    /// </summary>
    private static readonly GlobalSite[] GlobalSites =
    [
        new("EvolutionMonsterEventOnOff", 0),
        new("EvolutionMonsterEventType", 0),
        new("EvoMonEventItemDropRate", 0),
    ];

    private readonly record struct SlotSite(int Slot, string Key, int Default);

    private readonly record struct GlobalSite(string Key, int Default);

    private readonly int[] _slots = new int[LastSlot - FirstSlot + 1];

    private readonly Dictionary<string, int> _globals = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>本实例实际在文件里读到的站点数（部署件实测 <b>32</b>）。</summary>
    public int LoadedKeyCount { get; private set; }

    /// <summary>落空的站点数（<see cref="SiteCount"/> − <see cref="LoadedKeyCount"/>；部署件实测 <b>70</b>）。</summary>
    public int MissingKeyCount => SiteCount - LoadedKeyCount;

    /// <summary>落空的键名清单（部署件的 70 条，顺序 = 槽号序）。</summary>
    public IReadOnlyList<string> MissingKeys { get; private set; } = Array.Empty<string>();

    /// <summary>原始键名清单（102 条，顺序 = 槽号序，全局站点殿后）。</summary>
    public static IReadOnlyList<string> SourceKeys { get; } =
        SlotSites.Select(site => site.Key).Concat(GlobalSites.Select(site => site.Key)).ToArray();

    /// <summary>当前安装的表；未装载 ⇒ 空表（全槽取原版第三参 0，不抛）。</summary>
    public static EventInfoTable Current { get; private set; } = new EventInfoTable();

    /// <summary>安装/卸载（<c>null</c> ⇒ 空表）。返回安装后的 <see cref="Current"/>。</summary>
    public static EventInfoTable Install(EventInfoTable? table)
    {
        Current = table ?? new EventInfoTable();
        return Current;
    }

    /// <summary>按槽号取原版 dword（越界/空洞 ⇒ 0，不抛）。</summary>
    public int Get(int slot) =>
        slot >= FirstSlot && slot <= LastSlot ? _slots[slot - FirstSlot] : 0;

    /// <summary>按键名取进程级全局站点（非全局键 ⇒ 0，不抛）。</summary>
    public int GetGlobal(string key) => _globals.TryGetValue(key, out int value) ? value : 0;

    // ══════════════════════════════════════════════════════════════════
    //  具名访问口 —— 部署件 32 个键逐条开属性（29 槽 + 3 全局）；
    //  其余 70 个缺键站点只经 <see cref="Get"/>/<see cref="SourceKeys"/> 暴露（值恒为第三参 0）。
    // ══════════════════════════════════════════════════════════════════

    /// <summary><c>MapleLeafSwitch</c> —— 原版槽 <c>a1[15738]</c>，部署件实测 <b>1</b>。</summary>
    public int MapleLeafSwitch => _slots[15738 - FirstSlot];

    /// <summary><c>20THAnniversarySwitch</c> —— 原版槽 <c>a1[15739]</c>，部署件实测 <b>1</b>。
    /// ★ 键名以数字开头，C# 标识符不允许 ⇒ 属性改写成 <c>Anniversary20THSwitch</c>（键名字面仍由
    /// <see cref="SourceKeys"/> 承载）。</summary>
    public int Anniversary20THSwitch => _slots[15739 - FirstSlot];

    /// <summary><c>MonsterEggSwitch</c> —— 原版槽 <c>a1[15740]</c>，部署件实测 <b>0</b>。</summary>
    public int MonsterEggSwitch => _slots[15740 - FirstSlot];

    /// <summary><c>LunarNewYearSwitch</c> —— 原版槽 <c>a1[15741]</c>，部署件实测 <b>0</b>。</summary>
    public int LunarNewYearSwitch => _slots[15741 - FirstSlot];

    /// <summary><c>MerryChristmasSwitch</c> —— 原版槽 <c>a1[15742]</c>，部署件实测 <b>0</b>。</summary>
    public int MerryChristmasSwitch => _slots[15742 - FirstSlot];

    /// <summary><c>NewYearSwitch</c> —— 原版槽 <c>a1[15743]</c>，部署件实测 <b>0</b>。</summary>
    public int NewYearSwitch => _slots[15743 - FirstSlot];

    /// <summary><c>CherryBlossomSwitch</c> —— 原版槽 <c>a1[15744]</c>，部署件实测 <b>0</b>。</summary>
    public int CherryBlossomSwitch => _slots[15744 - FirstSlot];

    /// <summary><c>ChickenSwitch</c> —— 原版槽 <c>a1[15745]</c>，部署件实测 <b>0</b>。</summary>
    public int ChickenSwitch => _slots[15745 - FirstSlot];

    /// <summary><c>BlessingBoxSwitch</c> —— 原版槽 <c>a1[15746]</c>，部署件实测 <b>0</b>。</summary>
    public int BlessingBoxSwitch => _slots[15746 - FirstSlot];

    /// <summary><c>PlayTimeEventSwitch</c> —— 原版槽 <c>a1[15747]</c>，部署件实测 <b>1</b>。</summary>
    public int PlayTimeEventSwitch => _slots[15747 - FirstSlot];

    /// <summary><c>PlayTimeEventMaxRound</c> —— 原版槽 <c>a1[15748]</c>，部署件实测 <b>10</b>。</summary>
    public int PlayTimeEventMaxRound => _slots[15748 - FirstSlot];

    /// <summary><c>PlayTimeEventMinLevel</c> —— 原版槽 <c>a1[15749]</c>，部署件实测 <b>220</b>。</summary>
    public int PlayTimeEventMinLevel => _slots[15749 - FirstSlot];

    /// <summary><c>PlayTimeEventPlayRoundHour</c> —— 原版槽 <c>a1[15750]</c>，部署件实测 <b>20</b>。</summary>
    public int PlayTimeEventPlayRoundHour => _slots[15750 - FirstSlot];

    /// <summary><c>PlayTimeEventPlayMulHour</c> —— 原版槽 <c>a1[15751]</c>，部署件实测 <b>1</b>。</summary>
    public int PlayTimeEventPlayMulHour => _slots[15751 - FirstSlot];

    /// <summary><c>PlayTimeEventRewardType</c> —— 原版槽 <c>a1[15752]</c>，部署件实测 <b>0</b>。</summary>
    public int PlayTimeEventRewardType => _slots[15752 - FirstSlot];

    /// <summary><c>BonusManagerSwitch</c> —— 原版槽 <c>a1[15861]</c>，部署件实测 <b>1</b>。</summary>
    public int BonusManagerSwitch => _slots[15861 - FirstSlot];

    /// <summary><c>ArcaBattleEvent</c> —— 原版槽 <c>a1[15907]</c>，部署件实测 <b>1</b>。</summary>
    public int ArcaBattleEvent => _slots[15907 - FirstSlot];

    /// <summary><c>ArcaBattleGuildMinUser</c> —— 原版槽 <c>a1[15908]</c>，部署件实测 <b>1</b>。</summary>
    public int ArcaBattleGuildMinUser => _slots[15908 - FirstSlot];

    /// <summary><c>ImperialGuardianEvent</c> —— 原版槽 <c>a1[15931]</c>，部署件实测 <b>1</b>。</summary>
    public int ImperialGuardianEvent => _slots[15931 - FirstSlot];

    /// <summary><c>ImperialGuardianDifficultRate</c> —— 原版槽 <c>a1[15932]</c>，部署件实测 <b>100</b>。</summary>
    public int ImperialGuardianDifficultRate => _slots[15932 - FirstSlot];

    /// <summary><c>ImperialGuardianReqLevel</c> —— 原版槽 <c>a1[15933]</c>，部署件实测 <b>1000</b>。</summary>
    public int ImperialGuardianReqLevel => _slots[15933 - FirstSlot];

    /// <summary><c>InvasionManagerSwitch</c> —— 原版槽 <c>a1[15935]</c>，部署件实测 <b>1</b>。</summary>
    public int InvasionManagerSwitch => _slots[15935 - FirstSlot];

    /// <summary><c>KanturuEvent</c> —— 原版槽 <c>a1[15936]</c>，部署件实测 <b>1</b>。</summary>
    public int KanturuEvent => _slots[15936 - FirstSlot];

    /// <summary><c>MossMerchantEvent</c> —— 原版槽 <c>a1[15937]</c>，部署件实测 <b>1</b>。</summary>
    public int MossMerchantEvent => _slots[15937 - FirstSlot];

    /// <summary><c>MossMerchantEventTime</c> —— 原版槽 <c>a1[15938]</c>，部署件实测 <b>120</b>。</summary>
    public int MossMerchantEventTime => _slots[15938 - FirstSlot];

    /// <summary><c>RaklionEvent</c> —— 原版槽 <c>a1[15939]</c>，部署件实测 <b>1</b>。</summary>
    public int RaklionEvent => _slots[15939 - FirstSlot];

    /// <summary><c>BossBattleEventSwitch</c> —— 原版槽 <c>a1[15945]</c>，部署件实测 <b>1</b>。</summary>
    public int BossBattleEventSwitch => _slots[15945 - FirstSlot];

    /// <summary><c>BossBattleEventMinLevel</c> —— 原版槽 <c>a1[15946]</c>，部署件实测 <b>800</b>。</summary>
    public int BossBattleEventMinLevel => _slots[15946 - FirstSlot];

    /// <summary><c>BossBattleMaxUser</c> —— 原版槽 <c>a1[15947]</c>，部署件实测 <b>6</b>。</summary>
    public int BossBattleMaxUser => _slots[15947 - FirstSlot];

    /// <summary>
    /// <c>BloodCastleMaxUser</c> —— 原版槽 <c>a1[15858]</c>。★ G-29：实例服 0x9A 的人数门
    /// <c>dword_1444D4CB8</c> 静态 = 0（IDA xrefs 只有 1 处读、无写者），且部署件 Event.dat
    /// **没有这个键** ⇒ 原生 <c>count &gt;= 0</c> 恒真 = 恒满（code 5）。本仓据此把该键接进入场腿：
    /// 缺键/0 ⇒ 拒绝；只有件里显式配置 &gt;0 才允许实例服入场。
    /// </summary>
    public int BloodCastleMaxUser => _slots[15858 - FirstSlot];

    /// <summary><c>EvolutionMonsterEventOnOff</c> —— 包装 <c>sub_14043C7C0</c> 的进程级全局站点（不落 <c>a1</c>），部署件实测 <b>1</b>。</summary>
    public int EvolutionMonsterEventOnOff => GetGlobal("EvolutionMonsterEventOnOff");

    /// <summary><c>EvolutionMonsterEventType</c> —— 包装 <c>sub_14043C7C0</c> 的进程级全局站点（不落 <c>a1</c>），部署件实测 <b>2</b>。</summary>
    public int EvolutionMonsterEventType => GetGlobal("EvolutionMonsterEventType");

    /// <summary><c>EvoMonEventItemDropRate</c> —— 包装 <c>sub_14043C7C0</c> 的进程级全局站点（不落 <c>a1</c>），部署件实测 <b>30</b>。</summary>
    public int EvoMonEventItemDropRate => GetGlobal("EvoMonEventItemDropRate");


    // ══════════════════════════════════════════════════════════════════
    //  装载
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 从部署件装载。文件缺失 / 读取失败 / 解析失败一律 ⇒ 空表 + Warn，<b>不抛</b>
    /// （与 <c>SkillInfoTable.Load</c> 同款降级）。
    /// </summary>
    public static EventInfoTable Load(string path, ServerLog? log, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            error = $"Event.dat 缺失：{path}";
            log?.Warn($"[EventInfoTable] {error} ⇒ 活动开关全取原版第三参 0（全部视为关闭）");
            return new EventInfoTable();
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception)
        {
            error = $"读文件失败：{path}（{exception.GetType().Name}: {exception.Message}）";
            log?.Warn($"[EventInfoTable] {error}");
            return new EventInfoTable();
        }

        EventInfoTable table = Parse(text);
        if (table.LoadedKeyCount == 0)
        {
            error = $"未解析出任一键：{path}";
            log?.Warn($"[EventInfoTable] {error}");
        }
        else
        {
            log?.Info($"[EventInfoTable] 已加载 {path}：{table.LoadedKeyCount}/{SiteCount} 站点" +
                (table.MissingKeyCount > 0 ? $"（缺键 {table.MissingKeyCount} 个，取第三参 0）" : string.Empty));
        }

        return table;
    }

    /// <summary>按原文解析（不做 IO）。逐站点按 <see cref="SlotSite.Default"/> 兜底。</summary>
    public static EventInfoTable Parse(string text)
    {
        var table = new EventInfoTable();
        var values = ProfileFile.Read(text);
        var missing = new List<string>();
        int loaded = 0;

        foreach (SlotSite site in SlotSites)
        {
            if (values.TryGet(site.Key, out string? raw))
            {
                table._slots[site.Slot - FirstSlot] = ParseProfileInt(raw, site.Default);
                loaded++;
            }
            else
            {
                table._slots[site.Slot - FirstSlot] = site.Default;
                missing.Add(site.Key);
            }
        }

        foreach (GlobalSite site in GlobalSites)
        {
            if (values.TryGet(site.Key, out string? raw))
            {
                table._globals[site.Key] = ParseProfileInt(raw, site.Default);
                loaded++;
            }
            else
            {
                table._globals[site.Key] = site.Default;
                missing.Add(site.Key);
            }
        }

        table.LoadedKeyCount = loaded;
        table.MissingKeys = missing;
        return table;
    }

    /// <summary>
    /// <b><c>GetPrivateProfileIntA</c> 的等价数值解析</b>（判据 = 本机 kernel32 实测 40 例，
    /// 夹具 <c>%TEMP%\lb_probe_ascii\final.ini</c>）。
    ///
    /// <para><b>与 <c>int.TryParse</c> 不等价的六个反例</b>（实测值 vs TryParse 值）：</para>
    /// <code>
    /// 值          GetPrivateProfileIntA   int.TryParse
    /// "0x1f"      31                     ✗false → 0
    /// "010"       10（十进制！非八进制）   10
    /// "12abc"     12                     ✗false → 0
    /// "9999999999" 1410065407（mod 2^32）  ✗false → 0
    /// "+7"        7                      7
    /// ""          ← 返回第三参（缺键语义）  ✗false → 0
    /// </code>
    ///
    /// <para><b>实测文法（逐条）</b>：</para>
    /// <list type="number">
    /// <item>先<b>去首尾空白</b>；去完是空串 ⇒ 返回 <paramref name="fallback"/>（第三参）。
    ///   ★ 注意与「有值但无数字」不同：<c>"abc"</c> ⇒ <b>0</b>（不是第三参）。</item>
    /// <item>可选 <b>前导 <c>+</c> / <c>-</c></b>（<c>"+7"</c> ⇒ 7、<c>"-5"</c> ⇒ −5）；
    ///   单独一个 <c>+</c>/<c>-</c> ⇒ 0。符号后<b>不允许空白</b>（<c>"+  5"</c> ⇒ 0）。</item>
    /// <item>进制前缀<b>只认小写</b>：<c>0x</c> ⇒ 16 进制、<c>0b</c> ⇒ 2 进制、<c>0o</c> ⇒ 8 进制。
    ///   <b><c>0X</c>/<c>0B</c>/<c>0O</c> 大写一律不认</b>（<c>"0X1f"</c> ⇒ 0，因为当十进制读到 <c>'0'</c>
    ///   就停在 <c>'X'</c>）。<c>"0x"</c> 空前缀 ⇒ 0。</item>
    /// <item><b>没有 C 风格的「前导 0 = 八进制」</b>：<c>"010"</c> ⇒ <b>10</b>（不是 8）、
    ///   <c>"00"</c> ⇒ 0。⇒ 这就是「它<b>不是</b> <c>strtol(base 0)</c>」的直接反证。</item>
    /// <item>逐位累加，<b>遇到第一个非该进制的字符即停</b>（<c>"12abc"</c> ⇒ 12、<c>"0x1G"</c> ⇒ 1、
    ///   <c>"12.9"</c> ⇒ 12、<c>"1_000"</c> ⇒ 1、<c>"45 67"</c> ⇒ 45）。</item>
    /// <item>累加器是 <b>32 位无符号、溢出即回绕</b>，最后按 <c>int32</c> 解释：
    ///   <c>"2147483648"</c> ⇒ −2147483648、<c>"4294967295"</c> ⇒ −1、
    ///   <c>"9999999999"</c> ⇒ 1410065407、<c>"99999999999999999999"</c> ⇒ 1661992959；
    ///   负号在<b>回绕后</b>取补：<c>"-4294967291"</c> ⇒ 5。</item>
    /// </list>
    ///
    /// <para>⇒ 结论：<b>吃 <c>0x</c> 前缀（仅小写）</b>，但<b>不吃</b>前导零八进制、<b>不做</b>
    /// <c>errno</c> 溢出报错。<c>int.TryParse</c> 三条全不满足 ⇒ 本仓自己实现。</para>
    /// </summary>
    private static int ParseProfileInt(string? raw, int fallback)
    {
        if (raw is null)
        {
            return fallback;
        }

        int start = 0;
        int end = raw.Length;
        while (start < end && char.IsWhiteSpace(raw[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(raw[end - 1]))
        {
            end--;
        }

        if (start == end)
        {
            return fallback;
        }

        bool negative = false;
        if (raw[start] is '+' or '-')
        {
            negative = raw[start] == '-';
            start++;
            if (start == end)
            {
                return 0;
            }
        }

        int radix = 10;
        if (end - start >= 2 && raw[start] == '0')
        {
            radix = raw[start + 1] switch
            {
                'x' => 16,
                'b' => 2,
                'o' => 8,
                _ => 10,
            };
            if (radix != 10)
            {
                start += 2;
            }
        }

        uint accumulator = 0;
        for (int index = start; index < end; index++)
        {
            int digit = raw[index] switch
            {
                >= '0' and <= '9' => raw[index] - '0',
                >= 'a' and <= 'f' => raw[index] - 'a' + 10,
                >= 'A' and <= 'F' => raw[index] - 'A' + 10,
                _ => -1,
            };
            if (digit < 0 || digit >= radix)
            {
                break;
            }

            accumulator = unchecked(accumulator * (uint)radix + (uint)digit);
        }

        if (negative)
        {
            accumulator = unchecked(0u - accumulator);
        }

        return unchecked((int)accumulator);
    }

    // ══════════════════════════════════════════════════════════════════
    //  INI 取值 —— 复刻 Win32 profile 读取的三条实测判据
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// <c>[GameServerInfo]</c> 节的最小解析器（本件只有一个节）。
    ///
    /// <para><b>三条实测判据</b>（本机 kernel32 实测，夹具同上）：</para>
    /// <list type="number">
    /// <item>节名与键名都<b>去首尾空白后大小写不敏感</b>比较
    ///   （<c>[ gameserverinfo ]</c> 与 <c>k</c>/<c>K</c> 都命中）。</item>
    /// <item>同键重复 ⇒ <b>先出现的胜</b>（<c>k=9</c> 后跟 <c>k=10</c> ⇒ 9）。</item>
    /// <item>同名节重复出现 ⇒ <b>只读第一段</b>（第一段之后的同名节整段不看）。</item>
    /// <item><c>;</c> 与 <c>#</c> 开头的行都是注释；行内 <c>;</c> 不特殊处理（值侧交给数值解析截断）。</item>
    /// </list>
    /// </summary>
    private sealed class ProfileFile
    {
        /// <summary>节名（原版调用点的第一实参字面量，<c>shard_017.json</c> 键 <c>0x140454cb0</c>）。</summary>
        private const string Section = "GameServerInfo";

        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public static ProfileFile Read(string text)
        {
            var file = new ProfileFile();
            bool inSection = false;
            bool sectionClosed = false;

            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line[0] is ';' or '#')
                {
                    continue;
                }

                if (line[0] == '[')
                {
                    int close = line.IndexOf(']');
                    if (close > 0)
                    {
                        string name = line[1..close].Trim();
                        if (!sectionClosed)
                        {
                            inSection = string.Equals(name, Section, StringComparison.OrdinalIgnoreCase);
                            sectionClosed = inSection;
                        }
                        else
                        {
                            inSection = false;
                        }
                    }

                    continue;
                }

                if (!inSection)
                {
                    continue;
                }

                int separator = line.IndexOf('=');
                if (separator < 1)
                {
                    continue;
                }

                string key = line[..separator].Trim();
                if (key.Length == 0)
                {
                    continue;
                }

                // 先出现的胜（Win32 实测口径）。
                file._values.TryAdd(key, line[(separator + 1)..]);
            }

            return file;
        }

        public bool TryGet(string key, out string? value) => _values.TryGetValue(key, out value);
    }
}
