using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// <c>GameServerInfo - ChaosMix.dat</c> 的逐键倍率族选择器 —— 每个族 = 一组 <c>Xxx_AL0..AL3</c>，
/// 序号语义是<b>账号等级档位</b>（<c>AL0..AL3</c>：装载器里是四个连续的 <c>GetPrivateProfileIntA</c> 站点，
/// <b>不是</b> <c>sub_1404B5130</c> 的职业展开 —— 本件装载器实测 <b>0</b> 个逐职业循环）。
/// <para>★ 成员顺序 = 槽号升序（= 原版 <c>a1[15948..16322]</c> 的内存次序），90 个族 × 4 档 = 360 站；
/// 另有 14 个单值站不在本枚举内（见 <see cref="ChaosMixInfoTable"/> 的具名属性）。</para>
/// <para>★ <c>1stWingRelic..5thWingRelic</c> 五个族以数字开头，C# 标识符不允许 ⇒ 改写成
/// <c>First/Second/Third/Fourth/FifthWingRelic</c>（键名字面仍由 <see cref="ChaosMixInfoTable.SourceKeys"/> 承载）。</para>
/// </summary>
internal enum ChaosMixRateFamily
{
    ChaosItemMixRate = 0,
    DevilSquareMixRate1 = 1,
    DevilSquareMixRate2 = 2,
    DevilSquareMixRate3 = 3,
    DevilSquareMixRate4 = 4,
    DevilSquareMixRate5 = 5,
    DevilSquareMixRate6 = 6,
    DevilSquareMixRate7 = 7,
    PlusItemLevelMixRate1 = 8,
    PlusItemLevelMixRate2 = 9,
    PlusItemLevelMixRate3 = 10,
    PlusItemLevelMixRate4 = 11,
    PlusItemLevelMixRate5 = 12,
    PlusItemLevelMixRate6 = 13,
    DinorantMixRate = 14,
    FruitMixRate = 15,
    Wing2MixRate = 16,
    BloodCastleMixRate1 = 17,
    BloodCastleMixRate2 = 18,
    BloodCastleMixRate3 = 19,
    BloodCastleMixRate4 = 20,
    BloodCastleMixRate5 = 21,
    BloodCastleMixRate6 = 22,
    BloodCastleMixRate7 = 23,
    BloodCastleMixRate8 = 24,
    Wing1MixRate = 25,
    PetMixRate = 26,
    PieceOfHornMixRate = 27,
    BrokenHornMixRate = 28,
    HornOfFenrirMixRate = 29,
    HornOfFenrirUpgradeMixRate = 30,
    ShieldPotionMixRate1 = 31,
    ShieldPotionMixRate2 = 32,
    ShieldPotionMixRate3 = 33,
    JewelOfHarmonyItemPurityMixRate = 34,
    JewelOfHarmonyItemSmeltMixRate1 = 35,
    JewelOfHarmonyItemSmeltMixRate2 = 36,
    JewelOfHarmonyItemRestoreMixRate = 37,
    Item380MixRate1 = 38,
    Item380MixRate2 = 39,
    IllusionTempleMixRate1 = 40,
    IllusionTempleMixRate2 = 41,
    IllusionTempleMixRate3 = 42,
    IllusionTempleMixRate4 = 43,
    IllusionTempleMixRate5 = 44,
    IllusionTempleMixRate6 = 45,
    FeatherOfCondorMixRate = 46,
    Wing3MixRate = 47,
    Wing3RelicMixRate = 48,
    Wing4MixRate = 49,
    Wing4RelicMixRate = 50,
    Wing5RelicMixRate = 51,
    ArtifactSpiderRate = 52,
    CrystalItemMix = 53,
    SocketItemCreateSeedMixRate = 54,
    SocketItemCreateSeedSphereMixRate = 55,
    SummonScrollMixRate1 = 56,
    SummonScrollMixRate2 = 57,
    SummonScrollMixRate3 = 58,
    LuckyItemRefineMixRate1 = 59,
    LuckyItemRefineMixRate2 = 60,
    MonsterWingMixRate = 61,
    SocketWeaponMixRate = 62,
    PentagramMithrilMixRate = 63,
    PentagramElixirMixRate = 64,
    PentagramJewelMixRate = 65,
    PentagramDecompositeMixRate = 66,
    TrophiesOfBattleMixRate = 67,
    TrophiesOfBattleMixRateAdd = 68,
    AbsoluteArchangelMixRate = 69,
    FirstWingRelic = 70,
    SecondWingRelic = 71,
    ThirdWingRelic = 72,
    FourthWingRelic = 73,
    FifthWingRelic = 74,
    WingCorePurpleType1 = 75,
    AbilityCardOptionType1 = 76,
    AbilityCardOptionType2 = 77,
    AbilityCardOptionType3 = 78,
    AbilityCardOptionType4 = 79,
    AbilityCardOptionType5 = 80,
    AbilityEliteCardBlue = 81,
    AbilityEliteCardGreen = 82,
    AbilityEliteCardPurple = 83,
    AbilitySkillCard = 84,
    AbilityEnhancementStone = 85,
    LegendaryEnhancemetStage = 86,
    LegendaryEnhancemetStageElite = 87,
    LegendaryImperailEnhancemetStage = 88,
    LegendaryImperialEnhancemetStageElite = 89,
}

/// <summary>
/// <c>GameServerInfo - ChaosMix.dat</c>（371 键 / 374 装载站点 / 375 槽含 1 空洞）的类型化模型。
///
/// <para><b>一手来源</b>：装载器 <c>sub_140442E40</c>（<c>ida_pseudo/GameServer_pseudo/shard_016.json</c>
/// 键 <c>0x140442e40</c>，110,322 字符）；包装 <c>sub_14043B0A0</c>（同 shard 键 <c>0x14043b0a0</c>，624 字符）——
/// <c>EnterCriticalSection</c> → <c>sub_140442E40(a1, "GameServerInfo", ".\\Data\\GameServerInfo - ChaosMix.dat")</c>
/// → <c>[ServerInfo] ChaosMix loaded successfully</c>。调用点 = 主编排器 <c>sub_14035DF70</c>
/// （<c>shard_014.json</c> 键 <c>0x14035df70</c>）里的<b>第 2 个</b>装载步
/// （<c>sub_14043AE20</c> 之后、<c>sub_14043B140</c>（Character）之前）。</para>
///
/// <para><b>授权门</b>：装载器与包装里 <c>sub_1404E2140(&amp;unk_14468BC40, N)</c> 实测 <b>0 处</b>
/// ⇒ 本件<b>不挂</b>授权特征表，装载恒发生（与 §二-3 点名的 16 个挂门装载器无关）。</para>
///
/// <para><b>部署件</b>：<c>Data\GameServerInfo - ChaosMix.dat</c>，19,296 B，
/// sha256 <c>1b89ec0f61bd763f4f984ea84bade74ef02e5bd9716ca74d7f52214a50bab603</c> ——
/// 与 <c>S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\GameServer\DATA\</c> 及
/// <c>S21\奇迹 S21-1-2\…\MUS2026\SERVER\GameServer\DATA\</c> 两份<b>逐字节全等</b>（实测同 sha256）。
/// 实测 371 个 <c>Key = Value</c>、1 个 <c>[GameServerInfo]</c> 节、583 个 CRLF、<b>无重复键</b>、
/// 无 <c>0x</c>/八进制写法；值域含负数（<c>ChaosItemMixRate_AL0..3 = -1</c>）。</para>
///
/// <para><b>⚠ 接而未消费（消费点在原生存在，在本仓的业务面不存在）</b>：本表只做到「装载 + 类型化访问口 + 审计登记」。
/// ★ <b>2026-10-29 第六刀订正：本段原写「全伪码库未定位到任何直接读取这批槽号的函数」，这句是错的</b>
/// —— <c>tools/gs_numeric_consumer_evidence.py</c> 把 <c>off_1444C54F0</c> 基址解析成具名全局后，
/// 在**同一批槽号**上抓到 <b>101 条引用 / 61 个不同函数</b>（例如槽 <c>15948</c> → <c>dword_1444D4E20</c>
/// → <c>0x14020f780</c>；槽 <c>15980..15996</c> → <c>0x14020ff60</c>），清单见
/// <c>docs/evidence/numeric-consumers-2026-10-29/config_global_references.tsv</c>。
/// 原判之所以为否，是因为它只按**裸偏移字面量**（<c>63792..65288</c>）搜，而原版访问这批槽走的是
/// <b>解析后的具名全局</b>形态 ⇒ 「搜不到」是工具口径的问题，不是「原版不消费」。
/// ⇒ 真实缺口因此不是「找不到消费点」，而是<b>被消费的那片业务面本仓根本没实装</b>
/// （合成/混沌之牌入口链）。<b>不得</b>把本表读成「合成成功率已生效」。</para></para>
///
/// <para><b>对账（部署件 vs 装载站点）</b>：374 站点中 <b>363</b> 个键在文件里；<b>11</b> 个站点缺键
/// （<c>GarudaFeatherGMOMode</c> · <c>CrystalItemMix_AL0..3</c> · <c>ChaosCardMixSwitch</c> ·
/// <c>ChaosCardMixHeader</c> · <c>LegendaryImperailEnhancemetStage_AL0..3</c>）；
/// 文件里另 <b>8</b> 个键<b>没有任何站点读</b>（<c>CustomMaxChaosMixLevelAllowed_AL0..3</c> 与
/// <c>LegendaryImperailEnhancemetStag_AL0..3</c>）。后者是<b>原版/文件两侧的拼写冲突</b>：
/// 装载器读 <c>…EnhancemetStage_AL0</c>（有 <c>Stage</c>），文件写 <c>…EnhancemetStag_AL0</c>（少一个 <c>e</c>）
/// ⇒ 原版<b>读不到</b>文件里那 4 个 100，恒取第三参 <b>50</b>。本方照原版读（缺键语义），
/// 并在自检里把「文件 100 / 表内 50」这条冲突钉住，不替厂商改文件。</para>
///
/// <para><b><c>GetPrivateProfileIntA</c> 语义</b>：见 <see cref="ParseProfileInt"/>（与
/// <c>SkillInfoTable</c> 同一实现，判据 = 本机 kernel32 实测 40 例）。</para>
/// </summary>
internal sealed class ChaosMixInfoTable
{
    /// <summary>装载器第一个槽号（<c>a1[15948]</c> = <c>ChaosItemMixRate_AL0</c>）。</summary>
    public const int FirstSlot = 15948;

    /// <summary>装载器最后一个槽号（<c>a1[16322]</c> = <c>LegendaryImperialEnhancemetStageElite_AL3</c>，经 <c>result</c> 回写）。</summary>
    public const int LastSlot = 16322;

    /// <summary>站点总数（<b>374</b> = 373 个字面 <c>a1[N]</c> + 1 个 <c>result</c> 回写槽）。</summary>
    public const int SiteCount = 374;

    /// <summary>槽区里唯一的空洞（<c>a1[16239]</c> 无站点）。</summary>
    public const int HoleSlot = 16239;

    /// <summary>账号等级档数（<c>_AL0.._AL3</c>）。</summary>
    public const int AccountLevelCount = 4;

    /// <summary>逐 (族, 档) 展开的站点数（90 族 × 4）。</summary>
    public const int FamilySiteCount = 360;

    /// <summary>
    /// <b>槽号 → 键名 → 原版第三参</b> 全表（374 条，按槽号升序）。
    /// <para>★ 这是「原版内存布局」的唯一承载：顺序即 <c>a1</c> 的 dword 顺序，不是字典序。</para>
    /// <para>★ 装载器源码里 <c>a1[16147]</c>（<c>Wing3MaxRate</c>）与 <c>a1[16163]</c>（<c>GarudaFeatherGMOMode</c>）
    /// 出现在 <c>a1[16142..16146]</c> 之前 —— 本表按<b>槽号</b>排序，不照抄文本次序。</para>
    /// </summary>
    private static readonly Site[] Sites =
    [
        new(15948, "ChaosItemMixRate_AL0", 0),
        new(15949, "ChaosItemMixRate_AL1", 0),
        new(15950, "ChaosItemMixRate_AL2", 0),
        new(15951, "ChaosItemMixRate_AL3", 0),
        new(15952, "DevilSquareMixRate1_AL0", 0),
        new(15953, "DevilSquareMixRate1_AL1", 0),
        new(15954, "DevilSquareMixRate1_AL2", 0),
        new(15955, "DevilSquareMixRate1_AL3", 0),
        new(15956, "DevilSquareMixRate2_AL0", 0),
        new(15957, "DevilSquareMixRate2_AL1", 0),
        new(15958, "DevilSquareMixRate2_AL2", 0),
        new(15959, "DevilSquareMixRate2_AL3", 0),
        new(15960, "DevilSquareMixRate3_AL0", 0),
        new(15961, "DevilSquareMixRate3_AL1", 0),
        new(15962, "DevilSquareMixRate3_AL2", 0),
        new(15963, "DevilSquareMixRate3_AL3", 0),
        new(15964, "DevilSquareMixRate4_AL0", 0),
        new(15965, "DevilSquareMixRate4_AL1", 0),
        new(15966, "DevilSquareMixRate4_AL2", 0),
        new(15967, "DevilSquareMixRate4_AL3", 0),
        new(15968, "DevilSquareMixRate5_AL0", 0),
        new(15969, "DevilSquareMixRate5_AL1", 0),
        new(15970, "DevilSquareMixRate5_AL2", 0),
        new(15971, "DevilSquareMixRate5_AL3", 0),
        new(15972, "DevilSquareMixRate6_AL0", 0),
        new(15973, "DevilSquareMixRate6_AL1", 0),
        new(15974, "DevilSquareMixRate6_AL2", 0),
        new(15975, "DevilSquareMixRate6_AL3", 0),
        new(15976, "DevilSquareMixRate7_AL0", 0),
        new(15977, "DevilSquareMixRate7_AL1", 0),
        new(15978, "DevilSquareMixRate7_AL2", 0),
        new(15979, "DevilSquareMixRate7_AL3", 0),
        new(15980, "PlusItemLevelMixRate1_AL0", 0),
        new(15981, "PlusItemLevelMixRate1_AL1", 0),
        new(15982, "PlusItemLevelMixRate1_AL2", 0),
        new(15983, "PlusItemLevelMixRate1_AL3", 0),
        new(15984, "PlusItemLevelMixRate2_AL0", 0),
        new(15985, "PlusItemLevelMixRate2_AL1", 0),
        new(15986, "PlusItemLevelMixRate2_AL2", 0),
        new(15987, "PlusItemLevelMixRate2_AL3", 0),
        new(15988, "PlusItemLevelMixRate3_AL0", 0),
        new(15989, "PlusItemLevelMixRate3_AL1", 0),
        new(15990, "PlusItemLevelMixRate3_AL2", 0),
        new(15991, "PlusItemLevelMixRate3_AL3", 0),
        new(15992, "PlusItemLevelMixRate4_AL0", 0),
        new(15993, "PlusItemLevelMixRate4_AL1", 0),
        new(15994, "PlusItemLevelMixRate4_AL2", 0),
        new(15995, "PlusItemLevelMixRate4_AL3", 0),
        new(15996, "PlusItemLevelMixRate5_AL0", 0),
        new(15997, "PlusItemLevelMixRate5_AL1", 0),
        new(15998, "PlusItemLevelMixRate5_AL2", 0),
        new(15999, "PlusItemLevelMixRate5_AL3", 0),
        new(16000, "PlusItemLevelMixRate6_AL0", 0),
        new(16001, "PlusItemLevelMixRate6_AL1", 0),
        new(16002, "PlusItemLevelMixRate6_AL2", 0),
        new(16003, "PlusItemLevelMixRate6_AL3", 0),
        new(16004, "DinorantMixRate_AL0", 0),
        new(16005, "DinorantMixRate_AL1", 0),
        new(16006, "DinorantMixRate_AL2", 0),
        new(16007, "DinorantMixRate_AL3", 0),
        new(16008, "FruitMixRate_AL0", 0),
        new(16009, "FruitMixRate_AL1", 0),
        new(16010, "FruitMixRate_AL2", 0),
        new(16011, "FruitMixRate_AL3", 0),
        new(16012, "Wing2MixRate_AL0", 0),
        new(16013, "Wing2MixRate_AL1", 0),
        new(16014, "Wing2MixRate_AL2", 0),
        new(16015, "Wing2MixRate_AL3", 0),
        new(16016, "Wing2MaxRate", 90),
        new(16017, "BloodCastleMixRate1_AL0", 0),
        new(16018, "BloodCastleMixRate1_AL1", 0),
        new(16019, "BloodCastleMixRate1_AL2", 0),
        new(16020, "BloodCastleMixRate1_AL3", 0),
        new(16021, "BloodCastleMixRate2_AL0", 0),
        new(16022, "BloodCastleMixRate2_AL1", 0),
        new(16023, "BloodCastleMixRate2_AL2", 0),
        new(16024, "BloodCastleMixRate2_AL3", 0),
        new(16025, "BloodCastleMixRate3_AL0", 0),
        new(16026, "BloodCastleMixRate3_AL1", 0),
        new(16027, "BloodCastleMixRate3_AL2", 0),
        new(16028, "BloodCastleMixRate3_AL3", 0),
        new(16029, "BloodCastleMixRate4_AL0", 0),
        new(16030, "BloodCastleMixRate4_AL1", 0),
        new(16031, "BloodCastleMixRate4_AL2", 0),
        new(16032, "BloodCastleMixRate4_AL3", 0),
        new(16033, "BloodCastleMixRate5_AL0", 0),
        new(16034, "BloodCastleMixRate5_AL1", 0),
        new(16035, "BloodCastleMixRate5_AL2", 0),
        new(16036, "BloodCastleMixRate5_AL3", 0),
        new(16037, "BloodCastleMixRate6_AL0", 0),
        new(16038, "BloodCastleMixRate6_AL1", 0),
        new(16039, "BloodCastleMixRate6_AL2", 0),
        new(16040, "BloodCastleMixRate6_AL3", 0),
        new(16041, "BloodCastleMixRate7_AL0", 0),
        new(16042, "BloodCastleMixRate7_AL1", 0),
        new(16043, "BloodCastleMixRate7_AL2", 0),
        new(16044, "BloodCastleMixRate7_AL3", 0),
        new(16045, "BloodCastleMixRate8_AL0", 0),
        new(16046, "BloodCastleMixRate8_AL1", 0),
        new(16047, "BloodCastleMixRate8_AL2", 0),
        new(16048, "BloodCastleMixRate8_AL3", 0),
        new(16049, "Wing1MixRate_AL0", 0),
        new(16050, "Wing1MixRate_AL1", 0),
        new(16051, "Wing1MixRate_AL2", 0),
        new(16052, "Wing1MixRate_AL3", 0),
        new(16053, "Wing1MaxRate", 100),
        new(16054, "PetMixRate_AL0", 0),
        new(16055, "PetMixRate_AL1", 0),
        new(16056, "PetMixRate_AL2", 0),
        new(16057, "PetMixRate_AL3", 0),
        new(16058, "PieceOfHornMixRate_AL0", 0),
        new(16059, "PieceOfHornMixRate_AL1", 0),
        new(16060, "PieceOfHornMixRate_AL2", 0),
        new(16061, "PieceOfHornMixRate_AL3", 0),
        new(16062, "BrokenHornMixRate_AL0", 0),
        new(16063, "BrokenHornMixRate_AL1", 0),
        new(16064, "BrokenHornMixRate_AL2", 0),
        new(16065, "BrokenHornMixRate_AL3", 0),
        new(16066, "HornOfFenrirMixRate_AL0", 0),
        new(16067, "HornOfFenrirMixRate_AL1", 0),
        new(16068, "HornOfFenrirMixRate_AL2", 0),
        new(16069, "HornOfFenrirMixRate_AL3", 0),
        new(16070, "HornOfFenrirUpgradeMixRate_AL0", 0),
        new(16071, "HornOfFenrirUpgradeMixRate_AL1", 0),
        new(16072, "HornOfFenrirUpgradeMixRate_AL2", 0),
        new(16073, "HornOfFenrirUpgradeMixRate_AL3", 0),
        new(16074, "ShieldPotionMixRate1_AL0", 0),
        new(16075, "ShieldPotionMixRate1_AL1", 0),
        new(16076, "ShieldPotionMixRate1_AL2", 0),
        new(16077, "ShieldPotionMixRate1_AL3", 0),
        new(16078, "ShieldPotionMixRate2_AL0", 0),
        new(16079, "ShieldPotionMixRate2_AL1", 0),
        new(16080, "ShieldPotionMixRate2_AL2", 0),
        new(16081, "ShieldPotionMixRate2_AL3", 0),
        new(16082, "ShieldPotionMixRate3_AL0", 0),
        new(16083, "ShieldPotionMixRate3_AL1", 0),
        new(16084, "ShieldPotionMixRate3_AL2", 0),
        new(16085, "ShieldPotionMixRate3_AL3", 0),
        new(16086, "JewelOfHarmonyItemPurityMixRate_AL0", 0),
        new(16087, "JewelOfHarmonyItemPurityMixRate_AL1", 0),
        new(16088, "JewelOfHarmonyItemPurityMixRate_AL2", 0),
        new(16089, "JewelOfHarmonyItemPurityMixRate_AL3", 0),
        new(16090, "JewelOfHarmonyItemSmeltMixRate1_AL0", 0),
        new(16091, "JewelOfHarmonyItemSmeltMixRate1_AL1", 0),
        new(16092, "JewelOfHarmonyItemSmeltMixRate1_AL2", 0),
        new(16093, "JewelOfHarmonyItemSmeltMixRate1_AL3", 0),
        new(16094, "JewelOfHarmonyItemSmeltMixRate2_AL0", 0),
        new(16095, "JewelOfHarmonyItemSmeltMixRate2_AL1", 0),
        new(16096, "JewelOfHarmonyItemSmeltMixRate2_AL2", 0),
        new(16097, "JewelOfHarmonyItemSmeltMixRate2_AL3", 0),
        new(16098, "JewelOfHarmonyItemRestoreMixRate_AL0", 0),
        new(16099, "JewelOfHarmonyItemRestoreMixRate_AL1", 0),
        new(16100, "JewelOfHarmonyItemRestoreMixRate_AL2", 0),
        new(16101, "JewelOfHarmonyItemRestoreMixRate_AL3", 0),
        new(16102, "Item380MixRate1_AL0", 0),
        new(16103, "Item380MixRate1_AL1", 0),
        new(16104, "Item380MixRate1_AL2", 0),
        new(16105, "Item380MixRate1_AL3", 0),
        new(16106, "Item380MixRate2_AL0", 0),
        new(16107, "Item380MixRate2_AL1", 0),
        new(16108, "Item380MixRate2_AL2", 0),
        new(16109, "Item380MixRate2_AL3", 0),
        new(16110, "IllusionTempleMixRate1_AL0", 0),
        new(16111, "IllusionTempleMixRate1_AL1", 0),
        new(16112, "IllusionTempleMixRate1_AL2", 0),
        new(16113, "IllusionTempleMixRate1_AL3", 0),
        new(16114, "IllusionTempleMixRate2_AL0", 0),
        new(16115, "IllusionTempleMixRate2_AL1", 0),
        new(16116, "IllusionTempleMixRate2_AL2", 0),
        new(16117, "IllusionTempleMixRate2_AL3", 0),
        new(16118, "IllusionTempleMixRate3_AL0", 0),
        new(16119, "IllusionTempleMixRate3_AL1", 0),
        new(16120, "IllusionTempleMixRate3_AL2", 0),
        new(16121, "IllusionTempleMixRate3_AL3", 0),
        new(16122, "IllusionTempleMixRate4_AL0", 0),
        new(16123, "IllusionTempleMixRate4_AL1", 0),
        new(16124, "IllusionTempleMixRate4_AL2", 0),
        new(16125, "IllusionTempleMixRate4_AL3", 0),
        new(16126, "IllusionTempleMixRate5_AL0", 0),
        new(16127, "IllusionTempleMixRate5_AL1", 0),
        new(16128, "IllusionTempleMixRate5_AL2", 0),
        new(16129, "IllusionTempleMixRate5_AL3", 0),
        new(16130, "IllusionTempleMixRate6_AL0", 0),
        new(16131, "IllusionTempleMixRate6_AL1", 0),
        new(16132, "IllusionTempleMixRate6_AL2", 0),
        new(16133, "IllusionTempleMixRate6_AL3", 0),
        new(16134, "FeatherOfCondorMixRate_AL0", 0),
        new(16135, "FeatherOfCondorMixRate_AL1", 0),
        new(16136, "FeatherOfCondorMixRate_AL2", 0),
        new(16137, "FeatherOfCondorMixRate_AL3", 0),
        new(16138, "Wing3MixRate_AL0", 0),
        new(16139, "Wing3MixRate_AL1", 0),
        new(16140, "Wing3MixRate_AL2", 0),
        new(16141, "Wing3MixRate_AL3", 0),
        new(16142, "Wing3RelicMixRate_AL0", 0),
        new(16143, "Wing3RelicMixRate_AL1", 0),
        new(16144, "Wing3RelicMixRate_AL2", 0),
        new(16145, "Wing3RelicMixRate_AL3", 0),
        new(16146, "Wing3RelicMaxRate", 24),
        new(16147, "Wing3MaxRate", 40),
        new(16148, "Wing4MixRate_AL0", 0),
        new(16149, "Wing4MixRate_AL1", 0),
        new(16150, "Wing4MixRate_AL2", 0),
        new(16151, "Wing4MixRate_AL3", 0),
        new(16152, "Wing4MaxRate", 40),
        new(16153, "Wing4RelicMixRate_AL0", 0),
        new(16154, "Wing4RelicMixRate_AL1", 0),
        new(16155, "Wing4RelicMixRate_AL2", 0),
        new(16156, "Wing4RelicMixRate_AL3", 0),
        new(16157, "Wing4RelicMaxRate", 24),
        new(16158, "Wing5RelicMixRate_AL0", 0),
        new(16159, "Wing5RelicMixRate_AL1", 0),
        new(16160, "Wing5RelicMixRate_AL2", 0),
        new(16161, "Wing5RelicMixRate_AL3", 0),
        new(16162, "Wing5RelicMaxRate", 24),
        new(16163, "GarudaFeatherGMOMode", 0),
        new(16164, "ArtifactSpiderRate_AL0", 80),
        new(16165, "ArtifactSpiderRate_AL1", 80),
        new(16166, "ArtifactSpiderRate_AL2", 80),
        new(16167, "ArtifactSpiderRate_AL3", 80),
        new(16168, "CrystalItemMix_AL0", 100),
        new(16169, "CrystalItemMix_AL1", 100),
        new(16170, "CrystalItemMix_AL2", 100),
        new(16171, "CrystalItemMix_AL3", 100),
        new(16172, "SocketItemCreateSeedMixRate_AL0", 0),
        new(16173, "SocketItemCreateSeedMixRate_AL1", 0),
        new(16174, "SocketItemCreateSeedMixRate_AL2", 0),
        new(16175, "SocketItemCreateSeedMixRate_AL3", 0),
        new(16176, "SocketItemCreateSeedSphereMixRate_AL0", 0),
        new(16177, "SocketItemCreateSeedSphereMixRate_AL1", 0),
        new(16178, "SocketItemCreateSeedSphereMixRate_AL2", 0),
        new(16179, "SocketItemCreateSeedSphereMixRate_AL3", 0),
        new(16180, "SummonScrollMixRate1_AL0", 0),
        new(16181, "SummonScrollMixRate1_AL1", 0),
        new(16182, "SummonScrollMixRate1_AL2", 0),
        new(16183, "SummonScrollMixRate1_AL3", 0),
        new(16184, "SummonScrollMixRate2_AL0", 0),
        new(16185, "SummonScrollMixRate2_AL1", 0),
        new(16186, "SummonScrollMixRate2_AL2", 0),
        new(16187, "SummonScrollMixRate2_AL3", 0),
        new(16188, "SummonScrollMixRate3_AL0", 0),
        new(16189, "SummonScrollMixRate3_AL1", 0),
        new(16190, "SummonScrollMixRate3_AL2", 0),
        new(16191, "SummonScrollMixRate3_AL3", 0),
        new(16192, "LuckyItemRefineMixRate1_AL0", 0),
        new(16193, "LuckyItemRefineMixRate1_AL1", 0),
        new(16194, "LuckyItemRefineMixRate1_AL2", 0),
        new(16195, "LuckyItemRefineMixRate1_AL3", 0),
        new(16196, "LuckyItemRefineMixRate2_AL0", 0),
        new(16197, "LuckyItemRefineMixRate2_AL1", 0),
        new(16198, "LuckyItemRefineMixRate2_AL2", 0),
        new(16199, "LuckyItemRefineMixRate2_AL3", 0),
        new(16200, "MonsterWingMixRate_AL0", 0),
        new(16201, "MonsterWingMixRate_AL1", 0),
        new(16202, "MonsterWingMixRate_AL2", 0),
        new(16203, "MonsterWingMixRate_AL3", 0),
        new(16204, "SocketWeaponMixRate_AL0", 0),
        new(16205, "SocketWeaponMixRate_AL1", 0),
        new(16206, "SocketWeaponMixRate_AL2", 0),
        new(16207, "SocketWeaponMixRate_AL3", 0),
        new(16208, "PentagramMithrilMixRate_AL0", 0),
        new(16209, "PentagramMithrilMixRate_AL1", 0),
        new(16210, "PentagramMithrilMixRate_AL2", 0),
        new(16211, "PentagramMithrilMixRate_AL3", 0),
        new(16212, "PentagramElixirMixRate_AL0", 0),
        new(16213, "PentagramElixirMixRate_AL1", 0),
        new(16214, "PentagramElixirMixRate_AL2", 0),
        new(16215, "PentagramElixirMixRate_AL3", 0),
        new(16216, "PentagramJewelMixRate_AL0", 0),
        new(16217, "PentagramJewelMixRate_AL1", 0),
        new(16218, "PentagramJewelMixRate_AL2", 0),
        new(16219, "PentagramJewelMixRate_AL3", 0),
        new(16220, "PentagramDecompositeMixRate_AL0", 0),
        new(16221, "PentagramDecompositeMixRate_AL1", 0),
        new(16222, "PentagramDecompositeMixRate_AL2", 0),
        new(16223, "PentagramDecompositeMixRate_AL3", 0),
        new(16224, "TrophiesOfBattleMixRate_AL0", 0),
        new(16225, "TrophiesOfBattleMixRate_AL1", 0),
        new(16226, "TrophiesOfBattleMixRate_AL2", 0),
        new(16227, "TrophiesOfBattleMixRate_AL3", 0),
        new(16228, "TrophiesOfBattleMixRateAdd_AL0", 0),
        new(16229, "TrophiesOfBattleMixRateAdd_AL1", 0),
        new(16230, "TrophiesOfBattleMixRateAdd_AL2", 0),
        new(16231, "TrophiesOfBattleMixRateAdd_AL3", 0),
        new(16232, "AbsoluteArchangelMixRate_AL0", 0),
        new(16233, "AbsoluteArchangelMixRate_AL1", 0),
        new(16234, "AbsoluteArchangelMixRate_AL2", 0),
        new(16235, "AbsoluteArchangelMixRate_AL3", 0),
        new(16236, "ElementConvertionEnabled", 0),
        new(16237, "ElementalItemETCGMODownLevel", 0),
        new(16238, "ChaosMachineEnabledDoubleTalisman", 0),
        new(16240, "ElementalTalismanOfLuckRate", 10),
        new(16241, "ChaosCardMixSwitch", 0),
        new(16242, "ChaosCardMixHeader", 0),
        new(16243, "1stWingRelic_AL0", 100),
        new(16244, "1stWingRelic_AL1", 100),
        new(16245, "1stWingRelic_AL2", 100),
        new(16246, "1stWingRelic_AL3", 100),
        new(16247, "2stWingRelic_AL0", 100),
        new(16248, "2stWingRelic_AL1", 100),
        new(16249, "2stWingRelic_AL2", 100),
        new(16250, "2stWingRelic_AL3", 100),
        new(16251, "3rdWingRelic_AL0", 100),
        new(16252, "3rdWingRelic_AL1", 100),
        new(16253, "3rdWingRelic_AL2", 100),
        new(16254, "3rdWingRelic_AL3", 100),
        new(16255, "4thWingRelic_AL0", 100),
        new(16256, "4thWingRelic_AL1", 100),
        new(16257, "4thWingRelic_AL2", 100),
        new(16258, "4thWingRelic_AL3", 100),
        new(16259, "5thWingRelic_AL0", 100),
        new(16260, "5thWingRelic_AL1", 100),
        new(16261, "5thWingRelic_AL2", 100),
        new(16262, "5thWingRelic_AL3", 100),
        new(16263, "WingCorePurpleType1_AL0", 70),
        new(16264, "WingCorePurpleType1_AL1", 70),
        new(16265, "WingCorePurpleType1_AL2", 70),
        new(16266, "WingCorePurpleType1_AL3", 70),
        new(16267, "AbilityCardOptionType1_AL0", 100),
        new(16268, "AbilityCardOptionType1_AL1", 100),
        new(16269, "AbilityCardOptionType1_AL2", 100),
        new(16270, "AbilityCardOptionType1_AL3", 100),
        new(16271, "AbilityCardOptionType2_AL0", 100),
        new(16272, "AbilityCardOptionType2_AL1", 100),
        new(16273, "AbilityCardOptionType2_AL2", 100),
        new(16274, "AbilityCardOptionType2_AL3", 100),
        new(16275, "AbilityCardOptionType3_AL0", 100),
        new(16276, "AbilityCardOptionType3_AL1", 100),
        new(16277, "AbilityCardOptionType3_AL2", 100),
        new(16278, "AbilityCardOptionType3_AL3", 100),
        new(16279, "AbilityCardOptionType4_AL0", 100),
        new(16280, "AbilityCardOptionType4_AL1", 100),
        new(16281, "AbilityCardOptionType4_AL2", 100),
        new(16282, "AbilityCardOptionType4_AL3", 100),
        new(16283, "AbilityCardOptionType5_AL0", 100),
        new(16284, "AbilityCardOptionType5_AL1", 100),
        new(16285, "AbilityCardOptionType5_AL2", 100),
        new(16286, "AbilityCardOptionType5_AL3", 100),
        new(16287, "AbilityEliteCardBlue_AL0", 100),
        new(16288, "AbilityEliteCardBlue_AL1", 100),
        new(16289, "AbilityEliteCardBlue_AL2", 100),
        new(16290, "AbilityEliteCardBlue_AL3", 100),
        new(16291, "AbilityEliteCardGreen_AL0", 100),
        new(16292, "AbilityEliteCardGreen_AL1", 100),
        new(16293, "AbilityEliteCardGreen_AL2", 100),
        new(16294, "AbilityEliteCardGreen_AL3", 100),
        new(16295, "AbilityEliteCardPurple_AL0", 100),
        new(16296, "AbilityEliteCardPurple_AL1", 100),
        new(16297, "AbilityEliteCardPurple_AL2", 100),
        new(16298, "AbilityEliteCardPurple_AL3", 100),
        new(16299, "AbilitySkillCard_AL0", 100),
        new(16300, "AbilitySkillCard_AL1", 100),
        new(16301, "AbilitySkillCard_AL2", 100),
        new(16302, "AbilitySkillCard_AL3", 100),
        new(16303, "AbilityEnhancementStone_AL0", 100),
        new(16304, "AbilityEnhancementStone_AL1", 100),
        new(16305, "AbilityEnhancementStone_AL2", 100),
        new(16306, "AbilityEnhancementStone_AL3", 100),
        new(16307, "LegendaryEnhancemetStage_AL0", 50),
        new(16308, "LegendaryEnhancemetStage_AL1", 50),
        new(16309, "LegendaryEnhancemetStage_AL2", 50),
        new(16310, "LegendaryEnhancemetStage_AL3", 50),
        new(16311, "LegendaryEnhancemetStageElite_AL0", 60),
        new(16312, "LegendaryEnhancemetStageElite_AL1", 60),
        new(16313, "LegendaryEnhancemetStageElite_AL2", 60),
        new(16314, "LegendaryEnhancemetStageElite_AL3", 60),
        new(16315, "LegendaryImperailEnhancemetStage_AL0", 50),
        new(16316, "LegendaryImperailEnhancemetStage_AL1", 50),
        new(16317, "LegendaryImperailEnhancemetStage_AL2", 50),
        new(16318, "LegendaryImperailEnhancemetStage_AL3", 50),
        new(16319, "LegendaryImperialEnhancemetStageElite_AL0", 60),
        new(16320, "LegendaryImperialEnhancemetStageElite_AL1", 60),
        new(16321, "LegendaryImperialEnhancemetStageElite_AL2", 60),
        new(16322, "LegendaryImperialEnhancemetStageElite_AL3", 60),
    ];

    private readonly record struct Site(int Slot, string Key, int Default);

    /// <summary>逐族基址（= 该族 <c>_AL0</c> 的槽号；枚举序 = 槽号升序）。</summary>
    private static readonly int[] FamilyBaseSlots =
    [
        15948,
        15952,
        15956,
        15960,
        15964,
        15968,
        15972,
        15976,
        15980,
        15984,
        15988,
        15992,
        15996,
        16000,
        16004,
        16008,
        16012,
        16017,
        16021,
        16025,
        16029,
        16033,
        16037,
        16041,
        16045,
        16049,
        16054,
        16058,
        16062,
        16066,
        16070,
        16074,
        16078,
        16082,
        16086,
        16090,
        16094,
        16098,
        16102,
        16106,
        16110,
        16114,
        16118,
        16122,
        16126,
        16130,
        16134,
        16138,
        16142,
        16148,
        16153,
        16158,
        16164,
        16168,
        16172,
        16176,
        16180,
        16184,
        16188,
        16192,
        16196,
        16200,
        16204,
        16208,
        16212,
        16216,
        16220,
        16224,
        16228,
        16232,
        16243,
        16247,
        16251,
        16255,
        16259,
        16263,
        16267,
        16271,
        16275,
        16279,
        16283,
        16287,
        16291,
        16295,
        16299,
        16303,
        16307,
        16311,
        16315,
        16319,
    ];

    private readonly int[] _slots = new int[LastSlot - FirstSlot + 1];

    /// <summary>本实例实际在文件里读到的站点数（部署件实测 <b>363</b>）。</summary>
    public int LoadedKeyCount { get; private set; }

    /// <summary>落空的站点数（<see cref="SiteCount"/> − <see cref="LoadedKeyCount"/>；部署件实测 <b>11</b>）。</summary>
    public int MissingKeyCount => SiteCount - LoadedKeyCount;

    /// <summary>落空的键名清单（部署件的 11 条，顺序 = 槽号序）。</summary>
    public IReadOnlyList<string> MissingKeys { get; private set; } = Array.Empty<string>();

    /// <summary>原始键名清单（374 条，顺序 = 槽号序）。</summary>
    public static IReadOnlyList<string> SourceKeys { get; } = Sites.Select(site => site.Key).ToArray();

    /// <summary>部署件里存在、但<b>没有任何装载站点读取</b>的键（8 条，见类注的拼写冲突）。</summary>
    public static IReadOnlyList<string> UnreadFileKeys { get; } =
    [
        "CustomMaxChaosMixLevelAllowed_AL0",
        "CustomMaxChaosMixLevelAllowed_AL1",
        "CustomMaxChaosMixLevelAllowed_AL2",
        "CustomMaxChaosMixLevelAllowed_AL3",
        "LegendaryImperailEnhancemetStag_AL0",
        "LegendaryImperailEnhancemetStag_AL1",
        "LegendaryImperailEnhancemetStag_AL2",
        "LegendaryImperailEnhancemetStag_AL3",
    ];

    /// <summary>当前安装的表；未装载 ⇒ 空表（全槽取原版第三参，不抛）。</summary>
    public static ChaosMixInfoTable Current { get; private set; } = new ChaosMixInfoTable();

    /// <summary>安装/卸载（<c>null</c> ⇒ 空表）。返回安装后的 <see cref="Current"/>。</summary>
    public static ChaosMixInfoTable Install(ChaosMixInfoTable? table)
    {
        Current = table ?? new ChaosMixInfoTable();
        return Current;
    }

    /// <summary>按槽号取原版 dword（越界/空洞 ⇒ 0，不抛）。</summary>
    public int Get(int slot) =>
        slot >= FirstSlot && slot <= LastSlot ? _slots[slot - FirstSlot] : 0;

    /// <summary>
    /// 逐族倍率统一入口。<paramref name="accountLevel"/> = <c>AL0..AL3</c>（0..3）；
    /// 越界 ⇒ <c>-1</c>（本仓「无效哨兵」口径，<b>不是</b> 0 —— 0 与 −1 都是合法读值）。
    /// </summary>
    public int RateFor(ChaosMixRateFamily family, int accountLevel)
    {
        int index = (int)family;
        if (index < 0 || index >= FamilyBaseSlots.Length || accountLevel < 0 || accountLevel >= AccountLevelCount)
        {
            return -1;
        }

        return Get(FamilyBaseSlots[index] + accountLevel);
    }

    // ══════════════════════════════════════════════════════════════════
    //  具名访问口 —— 14 个单值站点，逐条 = 装载器 <c>a1[槽号]</c> 一字不差
    //  （90 族 × 4 档经 <see cref="RateFor"/> 暴露，不重复开 360 个属性）
    // ══════════════════════════════════════════════════════════════════

    /// <summary><c>Wing2MaxRate</c> —— 原版槽 <c>a1[16016]</c>。</summary>
    public int Wing2MaxRate => _slots[16016 - FirstSlot];

    /// <summary><c>Wing1MaxRate</c> —— 原版槽 <c>a1[16053]</c>。</summary>
    public int Wing1MaxRate => _slots[16053 - FirstSlot];

    /// <summary><c>Wing3RelicMaxRate</c> —— 原版槽 <c>a1[16146]</c>。</summary>
    public int Wing3RelicMaxRate => _slots[16146 - FirstSlot];

    /// <summary><c>Wing3MaxRate</c> —— 原版槽 <c>a1[16147]</c>。</summary>
    public int Wing3MaxRate => _slots[16147 - FirstSlot];

    /// <summary><c>Wing4MaxRate</c> —— 原版槽 <c>a1[16152]</c>。</summary>
    public int Wing4MaxRate => _slots[16152 - FirstSlot];

    /// <summary><c>Wing4RelicMaxRate</c> —— 原版槽 <c>a1[16157]</c>。</summary>
    public int Wing4RelicMaxRate => _slots[16157 - FirstSlot];

    /// <summary><c>Wing5RelicMaxRate</c> —— 原版槽 <c>a1[16162]</c>。</summary>
    public int Wing5RelicMaxRate => _slots[16162 - FirstSlot];

    /// <summary><c>GarudaFeatherGMOMode</c> —— 原版槽 <c>a1[16163]</c>。 ★ 部署件<b>无此键</b> ⇒ 取原版第三参。</summary>
    public int GarudaFeatherGMOMode => _slots[16163 - FirstSlot];

    /// <summary><c>ElementConvertionEnabled</c> —— 原版槽 <c>a1[16236]</c>。</summary>
    public int ElementConvertionEnabled => _slots[16236 - FirstSlot];

    /// <summary><c>ElementalItemETCGMODownLevel</c> —— 原版槽 <c>a1[16237]</c>。</summary>
    public int ElementalItemETCGMODownLevel => _slots[16237 - FirstSlot];

    /// <summary><c>ChaosMachineEnabledDoubleTalisman</c> —— 原版槽 <c>a1[16238]</c>。</summary>
    public int ChaosMachineEnabledDoubleTalisman => _slots[16238 - FirstSlot];

    /// <summary><c>ElementalTalismanOfLuckRate</c> —— 原版槽 <c>a1[16240]</c>。</summary>
    public int ElementalTalismanOfLuckRate => _slots[16240 - FirstSlot];

    /// <summary><c>ChaosCardMixSwitch</c> —— 原版槽 <c>a1[16241]</c>。 ★ 部署件<b>无此键</b> ⇒ 取原版第三参。</summary>
    public int ChaosCardMixSwitch => _slots[16241 - FirstSlot];

    /// <summary><c>ChaosCardMixHeader</c> —— 原版槽 <c>a1[16242]</c>。 ★ 部署件<b>无此键</b> ⇒ 取原版第三参。</summary>
    public int ChaosCardMixHeader => _slots[16242 - FirstSlot];


    // ══════════════════════════════════════════════════════════════════
    //  装载
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 从部署件装载。文件缺失 / 读取失败 / 解析失败一律 ⇒ 空表 + Warn，<b>不抛</b>
    /// （与 <c>SkillInfoTable.Load</c> 同款降级）。
    /// </summary>
    public static ChaosMixInfoTable Load(string path, ServerLog? log, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            error = $"ChaosMix.dat 缺失：{path}";
            log?.Warn($"[ChaosMixInfoTable] {error} ⇒ 全槽取原版第三参（多数为 0），合成倍率族静默空转");
            return new ChaosMixInfoTable();
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception)
        {
            error = $"读文件失败：{path}（{exception.GetType().Name}: {exception.Message}）";
            log?.Warn($"[ChaosMixInfoTable] {error}");
            return new ChaosMixInfoTable();
        }

        ChaosMixInfoTable table = Parse(text);
        if (table.LoadedKeyCount == 0)
        {
            error = $"未解析出任一键：{path}";
            log?.Warn($"[ChaosMixInfoTable] {error}");
        }
        else
        {
            log?.Info($"[ChaosMixInfoTable] 已加载 {path}：{table.LoadedKeyCount}/{SiteCount} 站点" +
                (table.MissingKeyCount > 0 ? $"（落空 {table.MissingKeyCount}）" : string.Empty));
        }

        return table;
    }

    /// <summary>按原文解析（不做 IO）。逐站点按 <see cref="Site.Default"/> 兜底。</summary>
    public static ChaosMixInfoTable Parse(string text)
    {
        var table = new ChaosMixInfoTable();
        var values = ProfileFile.Read(text);
        var missing = new List<string>();
        int loaded = 0;

        foreach (Site site in Sites)
        {
            if (values.TryGet(site.Key, out string? raw))
            {
                table._slots[site.Slot - FirstSlot] = ParseProfileInt(raw, site.Default);
                loaded++;
            }
            else
            {
                // 缺键 ⇒ 原版第三参（GetPrivateProfileIntA 的 def）。
                table._slots[site.Slot - FirstSlot] = site.Default;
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
