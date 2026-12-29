using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// <c>GameServerInfo - Custom.dat</c>（94 键 / 4 个装载器 / 102 站点 / 31 槽 + 71 全局）的类型化模型。
///
/// <para><b>一手来源（4 个装载器，全部实测）</b>：</para>
/// <list type="number">
/// <item><b>核心槽装载器</b> <c>sub_140453A80</c>（<c>ida_pseudo/GameServer_pseudo/shard_017.json</c> 键
///   <c>0x140453a80</c>，7,447 字符）→ 写 <b>24</b> 个 <c>a1</c> 槽（<c>18350</c> · <c>15321</c> · <c>15520/15521</c> ·
///   <c>18352..18356</c> · <c>18362..18369</c> · <c>15893..15899</c>）。</item>
/// <item><b>包装 + 7 个补槽</b> <c>sub_14043B850</c>（<c>shard_016.json</c> 键 <c>0x14043b850</c>，14,205 字符）：
///   <c>EnterCriticalSection</c> → <c>sub_140453A80(a1)</c> → 4 个 CustomArena 全局 → <c>sub_14032AFF0()</c> →
///   <c>CustomEventDropSwitch</c> 全局 → <c>sub_140337BC0()</c> → 约 30 条路径串装载 →
///   <c>*(_DWORD *)(a1 + 61600..61624)</c> 共 <b>7</b> 个补槽（= 槽 <c>15400..15406</c>）+
///   3 个 CustomPlasmaStorm 全局 → <c>[ServerInfo] Custom loaded successfully</c>。</item>
/// <item><b>CustomAttack 族装载器</b> <c>sub_14032AFF0</c>（<c>shard_013.json</c> 键 <c>0x14032aff0</c>，10,167 字符）：
///   33 个键 → 33 个进程级全局（<c>byte_148B49370..374</c> / <c>dword_148B49378..3E4</c>），<b>不落 <c>a1</c></b>。</item>
/// <item><b>CustomStore 族装载器</b> <c>sub_140337BC0</c>（<c>shard_014.json</c> 键 <c>0x140337bc0</c>，9,296 字符）：
///   30 个键 → 30 个全局（<c>dword_140BBA0A8..11C</c>）。</item>
/// </list>
///
/// <para><b>调用点 / 次序</b>：主编排器 <c>sub_14035DF70</c>（<c>shard_014.json</c> 键 <c>0x14035df70</c>）里
/// <c>sub_14043B850</c> 是<b>第 12 个</b>装载步（<c>sub_14043E940</c>（Monster）之后、<c>sub_14043ECA0</c> 之前），
/// 而 ChaosMix（第 2 步）与 Event（第 6 步）都在它之前 —— 本仓的装载块即按此相对次序排列。
/// 另一入口 <c>sub_14035F820</c> 的 <c>case 0x800D</c> 也单发调用（控制台命令重载）。</para>
///
/// <para><b>授权门（本件是三个数值件里唯一挂门的）</b>：核心装载器 5 处、包装 23 处 <c>sub_1404E2140(&amp;unk_14468BC40, N)</c>。
/// 落到<b>数值站点</b>的门实测 = <c>45 · 54 · 73 · 75 · 98 · 114 · 167 · 168 · 172 · 177</c>；
/// 其余 18 处只包路径串装载（其它 <c>Custom/*.xml</c> 件），与本表无关。逐站点门号见
/// <see cref="SlotSites"/> / <see cref="GlobalSites"/> 的 <c>LicenseFeature</c> 列与
/// <see cref="LicenseGatedSiteCount"/>。</para>
///
/// <para><b>部署件</b>：<c>Data\GameServerInfo - Custom.dat</c>，4,362 B，
/// sha256 <c>5062f9e145bebfbab6d10d4148a4ee7a9b526bd2bc8c05e59b90622b3b92baf1</c> ——
/// 与 <c>S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\GameServer\DATA\</c> 及
/// <c>S21\奇迹 S21-1-2\…\MUS2026\SERVER\GameServer\DATA\</c> 两份<b>逐字节全等</b>（实测同 sha256）。
/// 实测 94 个 <c>Key = Value</c>、1 个 <c>[GameServerInfo]</c> 节、127 个 CRLF、<b>无重复键</b>、
/// 全整数（含 <c>-1</c>：<c>CustomStoreMapZone</c> / <c>CustomStoreOfflineMapZone</c>）。</para>
///
/// <para><b>⚠ 接而未消费，消费点待接</b>：本表只提供数值面。原版侧可证消费点（全局镜像）：
/// <list type="bullet">
/// <item><c>CustomArenaSwitch/VictimScoreDecrease/KillerScoreIncrease</c> → <c>dword_140B6F214/218/21C</c>，
///   消费方 <c>sub_1404ABC90</c>、<c>sub_1403F3F70</c>。</item>
/// <item><c>CustomEventDropSwitch</c> → <c>dword_140BB8F78</c>，消费方 <c>sub_140334150</c>。</item>
/// <item><c>CustomAttack*</c> → <c>byte_148B49370..</c> / <c>dword_148B49378..</c>，消费方
///   <c>sub_14032BDA0</c>、<c>sub_14032C430</c>、<c>sub_14032DDB0</c>、<c>sub_14032F680</c>、
///   <c>sub_140332390</c>、<c>sub_1404AF910</c>。</item>
/// <item><c>CustomStore*</c> → <c>dword_140BBA0A8..11C</c>，消费方 <c>sub_140338010</c>、<c>sub_140338280</c>、
///   <c>sub_140338840</c>。</item>
/// <item><c>CustomPlasmaStorm*</c> → <c>dword_1444D45AC/B0/B4</c>，消费方 <c>sub_140482B90</c>。</item>
/// </list>
/// 这些消费点属原版挂机/自动攻击/自定义商店运行时，<b>本仓一个都没实现</b> ⇒ 一律按「接而未消费」记，
/// 不得把本表读成「CustomAttack/CustomStore 已生效」。</para>
///
/// <para><b>对账（部署件 vs 装载站点）</b>：102 站点里 <b>68</b> 个键在文件里、<b>34</b> 个缺键；
/// 文件里另 <b>26</b> 个键<b>没有任何装载器读</b>（整族 <c>CustomAttackOffline*</c> 26 键 ——
/// 全伪码库实测 0 命中，连键名串都不存在）。缺键里最要紧的一组是 S21 文件<b>已裁掉</b>的核心组
/// （<c>ConnectResetLimit</c> / <c>RestrictionPerPKLevelEnabled</c> / <c>MaxPkLevelRequiredToLogin</c> /
/// <c>CustomLeavePartyInRelog</c> / <c>CustomDebuffInRelog</c> / <c>CustomNoTwistingInPvP</c> /
/// <c>CustomKeepBuffOnDie</c> / <c>ControlPartyAllowMoveSafeZoneOffattack</c> / <c>Plus15..Plus10BonusPercent</c> /
/// <c>DisableRFWingMix</c> / <c>DisableSUMWingMix</c> / <c>GoldenCherryBlossomRequired</c> / <c>ItemCointValue*</c> /
/// <c>ComboBackSpring*</c> / <c>CycloneMoveSucessRate</c> / <c>TopHitDamage*</c> / <c>LossAccumulatedTimeInDie</c> /
/// <c>CustomPlasmaStorm*</c> / <c>CustomArenaEnablePKEnter</c> / <c>CustomStoreOfflineMinTimeSell</c>）
/// ⇒ 原版读到的全是第三参，其中 <b>非 0</b> 的有 7 个（<c>ControlParty…=1</c>、<c>Plus15..Plus10 = 30/25/20/15/10/5</c>）。</para>
///
/// <para><b>槽布局（稀疏，逐段如实登记）</b>：本件 31 个槽只落在 6 段 ——
/// <c>15321</c>（1）· <c>15400..15406</c>（7，包装的字节偏移写法）· <c>15520..15521</c>（2）·
/// <c>15893..15899</c>（7）· <c>18350</c> + <c>18352..18356</c>（6，<b>18351 是洞</b>，全伪码库无站点）·
/// <c>18362..18369</c>（8）。其余 <c>15322..18349</c> 的槽属<b>别的</b> <c>GameServerInfo - *.dat</c>
/// （Character / Skill / ChaosMix / Event 等）⇒ <b>不</b>逐个列洞；<see cref="Get"/> 对非本件槽一律返 0，
/// 与「洞」同语义（0 是缺键第三参，也是合法读值）。</para>
/// </summary>
internal sealed class CustomInfoTable
{
    /// <summary>本件最小的槽号（<c>a1[15321]</c> = <c>ConnectResetLimit</c>，gate 54）。</summary>
    public const int FirstSlot = 15321;

    /// <summary>本件最大的槽号（<c>a1[18369]</c> = <c>DisableSUMWingMix</c>）。</summary>
    public const int LastSlot = 18369;

    /// <summary><c>a1</c> 槽站点数（<b>31</b> = 核心 24 + 包装 7）。</summary>
    public const int SlotSiteCount = 31;

    /// <summary>进程级全局站点数（<b>71</b> = Arena 4 + EventDrop 1 + Plasma 3 + Attack 33 + Store 30）。</summary>
    public const int GlobalSiteCount = 71;

    /// <summary>站点总数（<b>102</b> = <see cref="SlotSiteCount"/> + <see cref="GlobalSiteCount"/>）。</summary>
    public const int SiteCount = SlotSiteCount + GlobalSiteCount;

    /// <summary>账号等级档数（<c>_AL0.._AL3</c>，仅 Attack/Store 两族使用）。</summary>
    public const int AccountLevelCount = 4;

    /// <summary>挂授权门的站点数（<b>17</b> 槽站点 + 3 全局 = 20；门号 <c>45/54/73/75/98/114/167/168/172/177</c>）。
    /// <para>另有第 18 个挂门**调用**（<c>ComboBackSpringSwitch</c> 在 gate 98 / 114 各读一次，同键同槽 ⇒ 站点合一）。</para></summary>
    public const int LicenseGatedSiteCount = 20;

    /// <summary>
    /// <b>槽号 → 键名 → 原版第三参 → 授权门</b> 全表（31 条，按槽号升序）。
    /// <para>★ 顺序即 <c>a1</c> 的 dword 顺序。装载器文本里 <c>a1[18350]</c> 最先出现、<c>a1[15893..15899]</c>
    /// 在末尾 —— 本表按槽号排序，不照抄文本次序。</para>
    /// <para>★ <c>a1[15400..15406]</c> 在包装里写成 <c>*(_DWORD *)(a1 + 61600..)</c>（字节偏移 / 4 = 槽号）；
    /// <c>ComboBackSpringSwitch</c> 有<b>两个</b>站点（gate 98 与 gate 114）写同一槽同一键 ⇒ 本表合一，
    /// 门号记作 <c>98/114</c> 两条（见 <see cref="ComboBackSpringSwitchLicenseFeatures"/>）。</para>
    /// </summary>
    private static readonly SlotSite[] SlotSites =
    [
        new(15321, "ConnectResetLimit", 0, 54),
        new(15400, "ComboBackSpringSwitch", 0, 98),
        new(15401, "ComboBackSpringDistance", 3, 114),
        new(15402, "CycloneMoveSucessRate", 100, 167),
        new(15403, "TopHitDamageRateUseParty", 1, 168),
        new(15404, "TopHitDamageLastHitMaxSeconds", 30, 168),
        new(15405, "TopHitDamageMaxDistance", 20, 168),
        new(15406, "LossAccumulatedTimeInDie", 0, 168),
        new(15520, "RestrictionPerPKLevelEnabled", 0, 172),
        new(15521, "MaxPkLevelRequiredToLogin", 0, 172),
        new(15893, "CustomSummonCanMovePk", 0, 73),
        new(15894, "GoldenCherryBlossomRequired", 0, 75),
        new(15895, "ItemCointValueItemIndex", 0, 45),
        new(15896, "ItemCointValueEnabledSell", 0, 45),
        new(15897, "ItemCointValueEnabledCreate", 0, 45),
        new(15898, "ItemCointValueMaxCoint", 0, 45),
        new(15899, "ItemCointValueEnableLog", 0, 45),
        new(18350, "AnnounceChaosMix", 0, 0),
        new(18352, "CustomLeavePartyInRelog", 0, 0),
        new(18353, "CustomDebuffInRelog", 0, 0),
        new(18354, "CustomNoTwistingInPvP", 0, 0),
        new(18355, "CustomKeepBuffOnDie", 0, 0),
        new(18356, "ControlPartyAllowMoveSafeZoneOffattack", 1, 0),
        new(18362, "Plus15BonusPercent", 30, 0),
        new(18363, "Plus14BonusPercent", 25, 0),
        new(18364, "Plus13BonusPercent", 20, 0),
        new(18365, "Plus12BonusPercent", 15, 0),
        new(18366, "Plus11BonusPercent", 10, 0),
        new(18367, "Plus10BonusPercent", 5, 0),
        new(18368, "DisableRFWingMix", 0, 0),
        new(18369, "DisableSUMWingMix", 0, 0),
    ];

    /// <summary>
    /// 进程级全局站点（71 条，顺序 = 加载器执行序：包装 8 → Attack 33 → Store 30）。
    /// <para>★ 这些键<b>不落 <c>a1</c></b>，原版写的是模块级全局（见类注的消费点清单）。</para>
    /// </summary>
    private static readonly GlobalSite[] GlobalSites =
    [
        new("CustomArenaSwitch", 0, 0),
        new("CustomArenaVictimScoreDecrease", 0, 0),
        new("CustomArenaKillerScoreIncrease", 0, 0),
        new("CustomArenaEnablePKEnter", 0, 0),
        new("CustomEventDropSwitch", 0, 0),
        new("CustomPlasmaStormEffectTime", 3, 177),
        new("CustomPlasmaStormEffectNumber", 56, 177),
        new("CustomPlasmaStormDecreaseDurabilityInAttack", 1, 177),
        new("CustomAttackSwitch", 0, 0),
        new("CustomAttackEnable_AL0", 0, 0),
        new("CustomAttackEnable_AL1", 0, 0),
        new("CustomAttackEnable_AL2", 0, 0),
        new("CustomAttackEnable_AL3", 0, 0),
        new("CustomAttackRequireLevel_AL0", 0, 0),
        new("CustomAttackRequireLevel_AL1", 0, 0),
        new("CustomAttackRequireLevel_AL2", 0, 0),
        new("CustomAttackRequireLevel_AL3", 0, 0),
        new("CustomAttackRequireReset_AL0", 0, 0),
        new("CustomAttackRequireReset_AL1", 0, 0),
        new("CustomAttackRequireReset_AL2", 0, 0),
        new("CustomAttackRequireReset_AL3", 0, 0),
        new("CustomAttackRequireMoney_AL0", 0, 0),
        new("CustomAttackRequireMoney_AL1", 0, 0),
        new("CustomAttackRequireMoney_AL2", 0, 0),
        new("CustomAttackRequireMoney_AL3", 0, 0),
        new("CustomAttackMaxUsingTime_AL0", 0, 0),
        new("CustomAttackMaxUsingTime_AL1", 0, 0),
        new("CustomAttackMaxUsingTime_AL2", 0, 0),
        new("CustomAttackMaxUsingTime_AL3", 0, 0),
        new("CustomAttackGPGain_AL0", 0, 0),
        new("CustomAttackGPGain_AL1", 0, 0),
        new("CustomAttackGPGain_AL2", 0, 0),
        new("CustomAttackGPGain_AL3", 0, 0),
        new("CustomAttackNoPickJewell_AL0", 1, 0),
        new("CustomAttackNoPickJewell_AL1", 1, 0),
        new("CustomAttackNoPickJewell_AL2", 1, 0),
        new("CustomAttackNoPickJewell_AL3", 1, 0),
        new("CustomAttackDisablePick_AL0", 1, 0),
        new("CustomAttackDisablePick_AL1", 1, 0),
        new("CustomAttackDisablePick_AL2", 1, 0),
        new("CustomAttackDisablePick_AL3", 1, 0),
        new("CustomStoreSwitch", 0, 0),
        new("CustomStoreMapZone", 0, 0),
        new("CustomStoreEnable_AL0", 0, 0),
        new("CustomStoreEnable_AL1", 0, 0),
        new("CustomStoreEnable_AL2", 0, 0),
        new("CustomStoreEnable_AL3", 0, 0),
        new("CustomStoreRequireLevel_AL0", 0, 0),
        new("CustomStoreRequireLevel_AL1", 0, 0),
        new("CustomStoreRequireLevel_AL2", 0, 0),
        new("CustomStoreRequireLevel_AL3", 0, 0),
        new("CustomStoreRequireReset_AL0", 0, 0),
        new("CustomStoreRequireReset_AL1", 0, 0),
        new("CustomStoreRequireReset_AL2", 0, 0),
        new("CustomStoreRequireReset_AL3", 0, 0),
        new("CustomStoreOfflineSwitch", 0, 0),
        new("CustomStoreOfflineGPGain", 0, 0),
        new("CustomStoreOfflineMapZone", 0, 0),
        new("CustomStoreOfflineEnable_AL0", 0, 0),
        new("CustomStoreOfflineEnable_AL1", 0, 0),
        new("CustomStoreOfflineEnable_AL2", 0, 0),
        new("CustomStoreOfflineEnable_AL3", 0, 0),
        new("CustomStoreOfflineRequireLevel_AL0", 0, 0),
        new("CustomStoreOfflineRequireLevel_AL1", 0, 0),
        new("CustomStoreOfflineRequireLevel_AL2", 0, 0),
        new("CustomStoreOfflineRequireLevel_AL3", 0, 0),
        new("CustomStoreOfflineRequireReset_AL0", 0, 0),
        new("CustomStoreOfflineRequireReset_AL1", 0, 0),
        new("CustomStoreOfflineRequireReset_AL2", 0, 0),
        new("CustomStoreOfflineRequireReset_AL3", 0, 0),
        new("CustomStoreOfflineMinTimeSell", 0, 0),
    ];

    /// <summary>部署件里存在、但<b>没有任何装载器读取</b>的键（26 条，整族 <c>CustomAttackOffline*</c>）。</summary>
    public static IReadOnlyList<string> UnreadFileKeys { get; } =
    [
        "CustomAttackOfflineSwitch",
        "CustomAttackOfflineGPGain",
        "CustomAttackOfflineEnable_AL0",
        "CustomAttackOfflineEnable_AL1",
        "CustomAttackOfflineEnable_AL2",
        "CustomAttackOfflineEnable_AL3",
        "CustomAttackOfflineRequireLevel_AL0",
        "CustomAttackOfflineRequireLevel_AL1",
        "CustomAttackOfflineRequireLevel_AL2",
        "CustomAttackOfflineRequireLevel_AL3",
        "CustomAttackOfflineRequireReset_AL0",
        "CustomAttackOfflineRequireReset_AL1",
        "CustomAttackOfflineRequireReset_AL2",
        "CustomAttackOfflineRequireReset_AL3",
        "CustomAttackOfflineRequireMoney_AL0",
        "CustomAttackOfflineRequireMoney_AL1",
        "CustomAttackOfflineRequireMoney_AL2",
        "CustomAttackOfflineRequireMoney_AL3",
        "CustomAttackOfflineMaxUsingTime_AL0",
        "CustomAttackOfflineMaxUsingTime_AL1",
        "CustomAttackOfflineMaxUsingTime_AL2",
        "CustomAttackOfflineMaxUsingTime_AL3",
        "CustomAttackOfflinePotDelay_AL0",
        "CustomAttackOfflinePotDelay_AL1",
        "CustomAttackOfflinePotDelay_AL2",
        "CustomAttackOfflinePotDelay_AL3",
    ];

    /// <summary><c>ComboBackSpringSwitch</c> 的两条授权门（gate 98 与 gate 114 各读一次同一键）。</summary>
    public static IReadOnlyList<int> ComboBackSpringSwitchLicenseFeatures { get; } = [98, 114];

    private readonly record struct SlotSite(int Slot, string Key, int Default, int LicenseFeature);

    private readonly record struct GlobalSite(string Key, int Default, int LicenseFeature);

    private readonly int[] _slots = new int[LastSlot - FirstSlot + 1];

    private readonly Dictionary<string, int> _globals = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>本实例实际在文件里读到的站点数（部署件实测 <b>68</b>）。</summary>
    public int LoadedKeyCount { get; private set; }

    /// <summary>落空的站点数（<see cref="SiteCount"/> − <see cref="LoadedKeyCount"/>；部署件实测 <b>34</b>）。</summary>
    public int MissingKeyCount => SiteCount - LoadedKeyCount;

    /// <summary>落空的键名清单（部署件的 34 条，顺序 = 槽号序后接全局序）。</summary>
    public IReadOnlyList<string> MissingKeys { get; private set; } = Array.Empty<string>();

    /// <summary>原始键名清单（102 条，顺序 = 槽号序后接全局序）。</summary>
    public static IReadOnlyList<string> SourceKeys { get; } =
        SlotSites.Select(site => site.Key).Concat(GlobalSites.Select(site => site.Key)).ToArray();

    /// <summary>当前安装的表；未装载 ⇒ 空表（全站点取原版第三参，不抛）。</summary>
    public static CustomInfoTable Current { get; private set; } = new CustomInfoTable();

    /// <summary>安装/卸载（<c>null</c> ⇒ 空表）。返回安装后的 <see cref="Current"/>。</summary>
    public static CustomInfoTable Install(CustomInfoTable? table)
    {
        Current = table ?? new CustomInfoTable();
        return Current;
    }

    /// <summary>按槽号取原版 dword（越界 ⇒ 0，不抛）。</summary>
    public int Get(int slot) =>
        slot >= FirstSlot && slot <= LastSlot ? _slots[slot - FirstSlot] : 0;

    /// <summary>按键名取进程级全局站点（非全局键 ⇒ 0，不抛）。</summary>
    public int GetGlobal(string key) => _globals.TryGetValue(key, out int value) ? value : 0;

    /// <summary>按槽号取原版授权门号（0 = 无门；非本件槽 ⇒ -1）。</summary>
    public int LicenseFeatureFor(int slot)
    {
        foreach (SlotSite site in SlotSites)
        {
            if (site.Slot == slot)
            {
                return site.LicenseFeature;
            }
        }

        return -1;
    }

    /// <summary>按全局键名取原版授权门号（0 = 无门；非全局键 ⇒ -1）。</summary>
    public int GlobalLicenseFeatureFor(string key)
    {
        foreach (GlobalSite site in GlobalSites)
        {
            if (string.Equals(site.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return site.LicenseFeature;
            }
        }

        return -1;
    }

    // ══════════════════════════════════════════════════════════════════
    //  逐档族（AL0..AL3）—— 原版 4 个独立站点，不是 sub_1404B5130 的职业展开
    // ══════════════════════════════════════════════════════════════════

    /// <summary><c>CustomAttackEnable_AL{level}</c>。越界 ⇒ <c>-1</c>（0/1 都是合法读值）。</summary>
    public int AttackEnable(int level) => Family("CustomAttackEnable_AL", level);

    /// <summary><c>CustomAttackRequireLevel_AL{level}</c>。</summary>
    public int AttackRequireLevel(int level) => Family("CustomAttackRequireLevel_AL", level);

    /// <summary><c>CustomAttackRequireReset_AL{level}</c>。</summary>
    public int AttackRequireReset(int level) => Family("CustomAttackRequireReset_AL", level);

    /// <summary><c>CustomAttackRequireMoney_AL{level}</c>。</summary>
    public int AttackRequireMoney(int level) => Family("CustomAttackRequireMoney_AL", level);

    /// <summary><c>CustomAttackMaxUsingTime_AL{level}</c>（分钟；部署件全 60）。</summary>
    public int AttackMaxUsingTime(int level) => Family("CustomAttackMaxUsingTime_AL", level);

    /// <summary><c>CustomAttackGPGain_AL{level}</c>。</summary>
    public int AttackGpGain(int level) => Family("CustomAttackGPGain_AL", level);

    /// <summary><c>CustomAttackNoPickJewell_AL{level}</c>（第三参 1）。</summary>
    public int AttackNoPickJewell(int level) => Family("CustomAttackNoPickJewell_AL", level);

    /// <summary><c>CustomAttackDisablePick_AL{level}</c>（第三参 1）。</summary>
    public int AttackDisablePick(int level) => Family("CustomAttackDisablePick_AL", level);

    /// <summary><c>CustomStoreEnable_AL{level}</c>。</summary>
    public int StoreEnable(int level) => Family("CustomStoreEnable_AL", level);

    /// <summary><c>CustomStoreRequireLevel_AL{level}</c>。</summary>
    public int StoreRequireLevel(int level) => Family("CustomStoreRequireLevel_AL", level);

    /// <summary><c>CustomStoreRequireReset_AL{level}</c>。</summary>
    public int StoreRequireReset(int level) => Family("CustomStoreRequireReset_AL", level);

    /// <summary><c>CustomStoreOfflineEnable_AL{level}</c>。</summary>
    public int StoreOfflineEnable(int level) => Family("CustomStoreOfflineEnable_AL", level);

    /// <summary><c>CustomStoreOfflineRequireLevel_AL{level}</c>。</summary>
    public int StoreOfflineRequireLevel(int level) => Family("CustomStoreOfflineRequireLevel_AL", level);

    /// <summary><c>CustomStoreOfflineRequireReset_AL{level}</c>。</summary>
    public int StoreOfflineRequireReset(int level) => Family("CustomStoreOfflineRequireReset_AL", level);

    private int Family(string prefix, int level)
    {
        if (level < 0 || level >= AccountLevelCount)
        {
            return -1;
        }

        return GetGlobal(prefix + level);
    }

    // ══════════════════════════════════════════════════════════════════
    //  具名访问口 —— 31 个槽站点逐条开属性；71 个全局站点里单值 9 个开属性，
    //  其余 62 个经上列 14 个逐档族 + <see cref="GetGlobal"/> 暴露
    // ══════════════════════════════════════════════════════════════════

    /// <summary><c>ConnectResetLimit</c> —— 原版槽 <c>a1[15321]</c>（授权门 <c>54</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int ConnectResetLimit => _slots[15321 - FirstSlot];

    /// <summary><c>ComboBackSpringSwitch</c> —— 原版槽 <c>a1[15400]</c>（授权门 <c>98</c> 与 <c>114</c> 各读一次，同键同槽）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int ComboBackSpringSwitch => _slots[15400 - FirstSlot];

    /// <summary><c>ComboBackSpringDistance</c> —— 原版槽 <c>a1[15401]</c>（授权门 <c>114</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>3</b>。</summary>
    public int ComboBackSpringDistance => _slots[15401 - FirstSlot];

    /// <summary><c>CycloneMoveSucessRate</c> —— 原版槽 <c>a1[15402]</c>（授权门 <c>167</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>100</b>。</summary>
    public int CycloneMoveSucessRate => _slots[15402 - FirstSlot];

    /// <summary><c>TopHitDamageRateUseParty</c> —— 原版槽 <c>a1[15403]</c>（授权门 <c>168</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>1</b>。</summary>
    public int TopHitDamageRateUseParty => _slots[15403 - FirstSlot];

    /// <summary><c>TopHitDamageLastHitMaxSeconds</c> —— 原版槽 <c>a1[15404]</c>（授权门 <c>168</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>30</b>。</summary>
    public int TopHitDamageLastHitMaxSeconds => _slots[15404 - FirstSlot];

    /// <summary><c>TopHitDamageMaxDistance</c> —— 原版槽 <c>a1[15405]</c>（授权门 <c>168</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>20</b>。</summary>
    public int TopHitDamageMaxDistance => _slots[15405 - FirstSlot];

    /// <summary><c>LossAccumulatedTimeInDie</c> —— 原版槽 <c>a1[15406]</c>（授权门 <c>168</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int LossAccumulatedTimeInDie => _slots[15406 - FirstSlot];

    /// <summary><c>RestrictionPerPKLevelEnabled</c> —— 原版槽 <c>a1[15520]</c>（授权门 <c>172</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int RestrictionPerPKLevelEnabled => _slots[15520 - FirstSlot];

    /// <summary><c>MaxPkLevelRequiredToLogin</c> —— 原版槽 <c>a1[15521]</c>（授权门 <c>172</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int MaxPkLevelRequiredToLogin => _slots[15521 - FirstSlot];

    /// <summary><c>CustomSummonCanMovePk</c> —— 原版槽 <c>a1[15893]</c>（授权门 <c>73</c>）；部署件实测 <b>1</b>。</summary>
    public int CustomSummonCanMovePk => _slots[15893 - FirstSlot];

    /// <summary><c>GoldenCherryBlossomRequired</c> —— 原版槽 <c>a1[15894]</c>（授权门 <c>75</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int GoldenCherryBlossomRequired => _slots[15894 - FirstSlot];

    /// <summary><c>ItemCointValueItemIndex</c> —— 原版槽 <c>a1[15895]</c>（授权门 <c>45</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int ItemCointValueItemIndex => _slots[15895 - FirstSlot];

    /// <summary><c>ItemCointValueEnabledSell</c> —— 原版槽 <c>a1[15896]</c>（授权门 <c>45</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int ItemCointValueEnabledSell => _slots[15896 - FirstSlot];

    /// <summary><c>ItemCointValueEnabledCreate</c> —— 原版槽 <c>a1[15897]</c>（授权门 <c>45</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int ItemCointValueEnabledCreate => _slots[15897 - FirstSlot];

    /// <summary><c>ItemCointValueMaxCoint</c> —— 原版槽 <c>a1[15898]</c>（授权门 <c>45</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int ItemCointValueMaxCoint => _slots[15898 - FirstSlot];

    /// <summary><c>ItemCointValueEnableLog</c> —— 原版槽 <c>a1[15899]</c>（授权门 <c>45</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int ItemCointValueEnableLog => _slots[15899 - FirstSlot];

    /// <summary><c>AnnounceChaosMix</c> —— 原版槽 <c>a1[18350]</c>（无授权门）；部署件实测 <b>1</b>。</summary>
    public int AnnounceChaosMix => _slots[18350 - FirstSlot];

    /// <summary><c>CustomLeavePartyInRelog</c> —— 原版槽 <c>a1[18352]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int CustomLeavePartyInRelog => _slots[18352 - FirstSlot];

    /// <summary><c>CustomDebuffInRelog</c> —— 原版槽 <c>a1[18353]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int CustomDebuffInRelog => _slots[18353 - FirstSlot];

    /// <summary><c>CustomNoTwistingInPvP</c> —— 原版槽 <c>a1[18354]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int CustomNoTwistingInPvP => _slots[18354 - FirstSlot];

    /// <summary><c>CustomKeepBuffOnDie</c> —— 原版槽 <c>a1[18355]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int CustomKeepBuffOnDie => _slots[18355 - FirstSlot];

    /// <summary><c>ControlPartyAllowMoveSafeZoneOffattack</c> —— 原版槽 <c>a1[18356]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>1</b>。</summary>
    public int ControlPartyAllowMoveSafeZoneOffattack => _slots[18356 - FirstSlot];

    /// <summary><c>Plus15BonusPercent</c> —— 原版槽 <c>a1[18362]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>30</b>。</summary>
    public int Plus15BonusPercent => _slots[18362 - FirstSlot];

    /// <summary><c>Plus14BonusPercent</c> —— 原版槽 <c>a1[18363]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>25</b>。</summary>
    public int Plus14BonusPercent => _slots[18363 - FirstSlot];

    /// <summary><c>Plus13BonusPercent</c> —— 原版槽 <c>a1[18364]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>20</b>。</summary>
    public int Plus13BonusPercent => _slots[18364 - FirstSlot];

    /// <summary><c>Plus12BonusPercent</c> —— 原版槽 <c>a1[18365]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>15</b>。</summary>
    public int Plus12BonusPercent => _slots[18365 - FirstSlot];

    /// <summary><c>Plus11BonusPercent</c> —— 原版槽 <c>a1[18366]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>10</b>。</summary>
    public int Plus11BonusPercent => _slots[18366 - FirstSlot];

    /// <summary><c>Plus10BonusPercent</c> —— 原版槽 <c>a1[18367]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>5</b>。</summary>
    public int Plus10BonusPercent => _slots[18367 - FirstSlot];

    /// <summary><c>DisableRFWingMix</c> —— 原版槽 <c>a1[18368]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int DisableRFWingMix => _slots[18368 - FirstSlot];

    /// <summary><c>DisableSUMWingMix</c> —— 原版槽 <c>a1[18369]</c>（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int DisableSUMWingMix => _slots[18369 - FirstSlot];

    /// <summary><c>CustomArenaSwitch</c> —— 进程级全局站点（无授权门）；部署件实测 <b>1</b>。</summary>
    public int CustomArenaSwitch => GetGlobal("CustomArenaSwitch");

    /// <summary><c>CustomArenaVictimScoreDecrease</c> —— 进程级全局站点（无授权门）；部署件实测 <b>0</b>。</summary>
    public int CustomArenaVictimScoreDecrease => GetGlobal("CustomArenaVictimScoreDecrease");

    /// <summary><c>CustomArenaKillerScoreIncrease</c> —— 进程级全局站点（无授权门）；部署件实测 <b>100</b>。</summary>
    public int CustomArenaKillerScoreIncrease => GetGlobal("CustomArenaKillerScoreIncrease");

    /// <summary><c>CustomArenaEnablePKEnter</c> —— 进程级全局站点（无授权门）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>0</b>。</summary>
    public int CustomArenaEnablePKEnter => GetGlobal("CustomArenaEnablePKEnter");

    /// <summary><c>CustomEventDropSwitch</c> —— 进程级全局站点（无授权门）；部署件实测 <b>1</b>。</summary>
    public int CustomEventDropSwitch => GetGlobal("CustomEventDropSwitch");

    /// <summary><c>CustomPlasmaStormEffectTime</c> —— 进程级全局站点（授权门 <c>177</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>3</b>。</summary>
    public int CustomPlasmaStormEffectTime => GetGlobal("CustomPlasmaStormEffectTime");

    /// <summary><c>CustomPlasmaStormEffectNumber</c> —— 进程级全局站点（授权门 <c>177</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>56</b>。</summary>
    public int CustomPlasmaStormEffectNumber => GetGlobal("CustomPlasmaStormEffectNumber");

    /// <summary><c>CustomPlasmaStormDecreaseDurabilityInAttack</c> —— 进程级全局站点（授权门 <c>177</c>）；★ 部署件<b>无此键</b> ⇒ 取原版第三参 <b>1</b>。</summary>
    public int CustomPlasmaStormDecreaseDurabilityInAttack => GetGlobal("CustomPlasmaStormDecreaseDurabilityInAttack");


    // ══════════════════════════════════════════════════════════════════
    //  装载
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 从部署件装载。文件缺失 / 读取失败 / 解析失败一律 ⇒ 空表 + Warn，<b>不抛</b>
    /// （与 <c>SkillInfoTable.Load</c> 同款降级）。
    /// <para>⚠ 本类<b>不复制</b>原版的授权门分支：门号只作为元数据（<see cref="LicenseFeatureFor"/>）暴露。
    /// 理由 = 我方「认哪个授权态」尚未定（缺口登记 §二-3）⇒ 复刻门态等于替运营拍板，故只登记不执行。</para>
    /// </summary>
    public static CustomInfoTable Load(string path, ServerLog? log, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            error = $"Custom.dat 缺失：{path}";
            log?.Warn($"[CustomInfoTable] {error} ⇒ 全站点取原版第三参，Custom 运营开关静默空转");
            return new CustomInfoTable();
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception)
        {
            error = $"读文件失败：{path}（{exception.GetType().Name}: {exception.Message}）";
            log?.Warn($"[CustomInfoTable] {error}");
            return new CustomInfoTable();
        }

        CustomInfoTable table = Parse(text);
        if (table.LoadedKeyCount == 0)
        {
            error = $"未解析出任一键：{path}";
            log?.Warn($"[CustomInfoTable] {error}");
        }
        else
        {
            log?.Info($"[CustomInfoTable] 已加载 {path}：{table.LoadedKeyCount}/{SiteCount} 站点" +
                (table.MissingKeyCount > 0 ? $"（缺键 {table.MissingKeyCount} 个，取第三参）" : string.Empty));
        }

        return table;
    }

    /// <summary>按原文解析（不做 IO）。逐站点按 <see cref="SlotSite.Default"/> 兜底。</summary>
    public static CustomInfoTable Parse(string text)
    {
        var table = new CustomInfoTable();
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
