using System.Security.Cryptography;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 数据面审计（<c>--data-audit</c>）—— 把「缺件 = 静默空转」变成「启动即报」。
///
/// <para><b>为什么需要它</b>：本仓的加载器一律「缺件不崩」——
/// <c>ItemSetTypeTable.Load</c> 返空表 ⇒ 支 A 恒跳过；<c>ItemValueTable</c> 返空表 ⇒ 底价层恒空；
/// 宿主最多打一条 Warn。于是**部署面缺一件 ≠ 启动失败**，而是「某个码族少一条判据」，
/// 台架看不出来（<c>SelfTest</c> 从不 <c>new GameServerHost</c>，<c>IntegrationSelfTest</c> 用最小夹具）。</para>
///
/// <para><b>它判三件事</b>：</para>
/// <list type="number">
/// <item><b>找得到吗</b> —— 登记的 <c>ResolveDataPath</c> 配置项逐个解析，落空即 FAIL
/// （并把两个候选路径都打出来 —— 缺件时人第一个问题就是「它到底找过哪儿」）。</item>
/// <item><b>代别对不对</b> —— 与基线字节数比对；另登记了「已知错代」尺寸
/// （S20 的 <c>Item.xml</c> 2,546,931 B、S20 的 <c>CustomJewel.txt</c> 26 B 空配置），命中即报
/// **代别可疑**而不是只报「大小不同」。</item>
/// <item><b>能不能认出是哪件</b> —— 打 sha256 前 12 位 + 行数，便于与包登记值对账。</item>
/// </list>
///
/// <para>★ 基线值 = <b>2026-10-18 对仓内 <c>S21-GameServer/Data/</c> 实测</b>（同源于 S21.1-2 包）。
/// 它们不是「猜的期望值」：每一项都对应一个真实加载器与一个 <c>Path.dat</c> 键。</para>
/// </summary>
internal static class DataAudit
{
    private sealed record Asset(
        string Config,
        string Relative,
        string Purpose,
        long BaselineBytes,
        long[] KnownWrongBytes,
        string Loader,
        string? BaselineSha256 = null);

    /// <summary>数据配置项登记表（包含首批怪物数据部署件）。</summary>
    private static readonly Asset[] Assets =
    {
        new("MonsterDataPath", @"Monster\Monster.xml", "S21 怪物定义（部署副本修正 XML 格式）", 708_830, Array.Empty<long>(), "MonsterSpawnData"),
        new("MonsterSetBaseDataPath", @"Monster\MonsterSetBase\000 - Lorencia.xml", "首批 Lorencia 普通怪/NPC 刷点", 6_728, Array.Empty<long>(), "MonsterWorld"),
        new("CustomJewelPath", @"Custom\CustomJewel.txt", "0x26 Use 宝石兜底链", 3_369, new long[] { 26 }, "CustomJewelTable"),
        new("CharacterCreationLimitPath", @"Character\CharacterCreationLimit.xml", "建角上限（列表回帧 [11]）", 121, Array.Empty<long>(), "CharacterCreationLimitTable"),
        new("ItemDataPath", @"Item\Item.xml", "544B 物品表（0x22 宽高 / BF20 ItemGroup）", 2_804_045, new long[] { 2_546_931 }, "ItemTable"),
        new("ItemGradeOptionDataPath", @"Item\ItemGradeOption.xml", "特殊 GradeOption 生成器（OptionList + RateList）", 9_854, Array.Empty<long>(), "ItemGradeOptionTable",
            "96f800b45e730cc0a245da32b58317b48133471ab3726a31aabd9f22036985a9"),
        new("Item380TypeDataPath", @"Item\380 Items - Setting\380ItemType.txt", "380 装备族卓越/掉落门表", 2_374, Array.Empty<long>(), "Item380TypeTable",
            "ec3eaf3d1cccf520d932e43ead8ead02f80716e243e2b18c6375653a592ff0be"),
        new("ItemValueDataPath", @"Item\ItemValue.txt", "每项价值覆盖表（挂链底价层）", 16_106, Array.Empty<long>(), "ItemValueTable"),
        new("ItemDropDataPath", @"Item\ItemDrop.xml", "特殊掉落 72B 表（装载器已落；消费者待 G-02 30×11 速率表）", 56_207, Array.Empty<long>(), "ItemDropSpecialTable",
            "045b4c9ace747613fa7c70f15a7823555430c5cbb9271977c338480fab41066b"),
        new("SetItemTypeDataPath", @"Item\SetItem - Settings\SetItemType.xml", "套装类型（+32 调整链 支A）", 120_329, Array.Empty<long>(), "ItemSetTypeTable"),
        new("MuunInfoDataPath", @"Item\Muun - Settings\MuunInfo.xml", "muun 表（rec[260] 五触发）", 55_380, Array.Empty<long>(), "MuunInfoTable"),
        new("EffectDataPath", @"Effect.txt", "BF20 归宿④ 效果开关", 53_908, Array.Empty<long>(), "EffectTable"),
        new("SkillDataPath", @"Skill\Skill.xml", "技能基础表", 498_417, Array.Empty<long>(), "SkillTableXmlLoader"),
        new("MasterSkillTreeDataPath", @"Skill\MasterSkillTree.xml", "大师技能树", 184_346, Array.Empty<long>(), "SkillTableXmlLoader"),
        new("FormulaDataPath", @"Skill\Formula.txt", "公式表", 39_336, Array.Empty<long>(), "FormulaTable"),
        new("EnhanceSkillTreeDataPath", @"Skill\EnhanceSkillTree\EnhanceSkillTree.xml", "强化技能树（Path.dat 键面布局：子目录件）", 639_211, new long[] { 639_207 }, "EnhanceSkillTreeXmlLoader"),
        new("EnhanceSkillTreePassiveDataPath", @"Skill\EnhanceSkillTree\EnhanceSkillTreePassive.xml", "被动技能树", 39_275, Array.Empty<long>(), "EnhanceSkillTreePassiveXmlLoader"),
        new("MagicFieldDataPath", @"Skill\EnhanceSkillTree\EnhanceSkillTreeMagicField.xml", "魔法场表", 1_345, Array.Empty<long>(), "MagicFieldXmlLoader"),
        new("GateDataPath", @"Move\Gate.xml", "传送门表", 105_370, Array.Empty<long>(), "TeleportTables"),
        new("MoveDataPath", @"Move\Move.txt", "移动速度表", 9_588, Array.Empty<long>(), "MapMoveEngine"),
        new("MapAttributeDataPath", @"Move\MapAttribute.xml", "地图属性/碰撞位图", 10_804, Array.Empty<long>(), "MapCollisionTables"),
        new("PathInfoDataPath", @"GameServerInfo - Path.dat", "装载器编排器键表", 13_437, Array.Empty<long>(), "GameServerConfig"),
        // ★ 数值面第一族（Lane B）：Skill.dat 公式常数族。装载器 sub_140454CB0，
        //   路径字面量写死在代码里（不走 [PathInfo] 键）⇒ 独立配置项 SkillInfoDataPath。
        new("SkillInfoDataPath", @"GameServerInfo - Skill.dat", "Skill.dat 公式常数族（ManaShield/Greater*/Heal/Defense/FireSlash…）", 15_023, Array.Empty<long>(), "SkillInfoTable"),
        // ★ 数值面第二族（Lane B）：Character.dat 逐职业倍率/伤害常数族。装载器 sub_140446410，
        //   路径字面量写死在代码里（不走 [PathInfo] 键）⇒ 独立配置项 CharacterInfoDataPath。
        new("CharacterInfoDataPath", @"GameServerInfo - Character.dat",
            "Character.dat PvP/PvM 逐职业倍率与伤害常数族（sub_140446410，1203 站点）", 26_243,
            Array.Empty<long>(), "CharacterInfoTable"),
        new("EventItemBagManagerDataPath", @"EventItemBagManager.txt", "P0 活动发奖统一出口（Manager 登记面）", 36_219, Array.Empty<long>(), "EventItemBagTable"),
        // ★ 2026-11-01：怪物数据面两个遗留解析器（缺口登记 §九「仍未做」第 11 项）。
        new("KanturuMonsterSetBaseDataPath", @"Monster\MonsterSetBase\KanturuMonsterSetBase.txt",
            "坎图鲁阶段刷怪表（sub_1403A9090，10 B 记录 / 200 槽 / 段号 0）", 4_496,
            Array.Empty<long>(), "KanturuStageSpawnTable"),
        // ★ 数值面第二族（2026-11-02）：三件 `GameServerInfo - *.dat`，装载器均把路径字面量写死在代码里
        //   （不走 [PathInfo] 键）⇒ 各自独立配置项。三件都是「装而未消费」：只登记装载与字节基线。
        new("ChaosMixInfoDataPath", @"GameServerInfo - ChaosMix.dat",
            "合成倍率族（sub_140442E40，374 站点 / 371 键）", 19_296, Array.Empty<long>(), "ChaosMixInfoTable"),
        new("CustomInfoDataPath", @"GameServerInfo - Custom.dat",
            "Custom 运营开关（4 个装载器 / 102 站点 / 94 键）", 4_362, Array.Empty<long>(), "CustomInfoTable"),
        new("EventInfoDataPath", @"GameServerInfo - Event.dat",
            "活动开关（sub_140453E80，102 站点 / 32 键）", 2_516, Array.Empty<long>(), "EventInfoTable"),
    };

    public static int Run(string? commonConfigPath)
    {
        string baseDirectory = AppContext.BaseDirectory;
        string configPath = commonConfigPath ?? Path.Combine(baseDirectory, "GameServerInfo - Common.dat");
        GameServerConfig config = File.Exists(configPath)
            ? GameServerConfig.Load(configPath)
            : new GameServerConfig();

        Console.WriteLine("数据面审计（--data-audit）");
        Console.WriteLine($"  部署根 = {baseDirectory}");
        Console.WriteLine($"  配置文件 = {configPath}{(File.Exists(configPath) ? "" : "（不存在 ⇒ 用默认值）")}");
        Console.WriteLine();
        Console.WriteLine($"  {"配置项",-36} {"解析到",-14} {"字节",10}  {"sha256[:12]",-12} {"行",7}  判据");
        Console.WriteLine(new string('-', 132));

        int ok = 0;
        var failures = new List<string>();
        foreach (Asset asset in Assets)
        {
            string configured = ReadConfigured(config, asset.Config);
            string? resolved;
            string[] tried;
            if (asset.Config == "Item380TypeDataPath"
                && GameServerConfig.ResolveDataPath(config.PathInfoDataPath, baseDirectory, out _) is { } pathInfoFile)
            {
                // Host loads this one through [PathInfo] key 380ItemType before its configured fallback.
                string fromPathInfo = GameServerConfig.ResolvePathInfo(
                    pathInfoFile, "380ItemType", configured, baseDirectory, out tried);
                resolved = File.Exists(fromPathInfo) ? fromPathInfo : null;
            }
            else
            {
                resolved = GameServerConfig.ResolveDataPath(configured, baseDirectory, out tried);
            }
            if (resolved is null)
            {
                Console.WriteLine($"  {asset.Config,-36} {"✗ 未找到",-14} {"-",10}  {"-",-12} {"-",7}  FAIL（{asset.Purpose} / {asset.Loader}）");
                foreach (string candidate in tried)
                {
                    Console.WriteLine($"        试过：{candidate}");
                }

                failures.Add($"{asset.Relative}（{asset.Config}）落空 —— {asset.Purpose} 将静默空转");
                continue;
            }

            var info = new FileInfo(resolved);
            string fullSha = Sha256(resolved);
            string sha = fullSha.Length >= 12 ? fullSha[..12] : fullSha;
            long lines = CountLines(resolved);
            string verdict = "OK";
            bool suspect = false;
            if (info.Length != asset.BaselineBytes)
            {
                if (Array.IndexOf(asset.KnownWrongBytes, info.Length) >= 0)
                {
                    verdict = "★ 代别可疑（已知错代尺寸）";
                    suspect = true;
                }
                else
                {
                    verdict = $"⚠ 与基线差 {info.Length - asset.BaselineBytes:+#;-#;0} B";
                }
            }

            if (asset.BaselineSha256 is not null
                && !string.Equals(fullSha, asset.BaselineSha256, StringComparison.OrdinalIgnoreCase))
            {
                verdict = "✗ SHA-256 与 S21 基线不符";
                suspect = true;
            }

            if (suspect)
            {
                failures.Add($"{asset.Relative} 尺寸 {info.Length} 命中「已知错代」—— 会静默改判 {asset.Purpose}");
            }
            else
            {
                ok++;
            }

            Console.WriteLine($"  {asset.Config,-36} {Path.GetFileName(resolved),-14} {info.Length,10}  {sha,-12} {lines,7}  {verdict}");
        }

        Console.WriteLine();
        Console.WriteLine($"合计：{Assets.Length} 项 · OK {ok} · 问题 {failures.Count}");
        if (failures.Count == 0)
        {
            Console.WriteLine($"DATA-AUDIT PASSED —— {Assets.Length} 个配置项全部解析到，且无已知错代件。");
            return 0;
        }

        foreach (string failure in failures)
        {
            Console.WriteLine("  ⛔ " + failure);
        }

        Console.WriteLine("DATA-AUDIT FAILED —— 「缺件不崩」的加载器会把这些变成静默空转，不是启动失败。");
        return 1;
    }

    private static string ReadConfigured(GameServerConfig config, string property) => property switch
    {
        "MonsterDataPath" => config.MonsterDataPath,
        "MonsterSetBaseDataPath" => config.MonsterSetBaseDataPath,
        "CustomJewelPath" => config.CustomJewelPath,
        "CharacterCreationLimitPath" => config.CharacterCreationLimitPath,
        "ItemDataPath" => config.ItemDataPath,
        "ItemGradeOptionDataPath" => config.ItemGradeOptionDataPath,
        "Item380TypeDataPath" => config.Item380TypeDataPath,
        "ItemValueDataPath" => config.ItemValueDataPath,
        "ItemDropDataPath" => config.ItemDropDataPath,
        "SetItemTypeDataPath" => config.SetItemTypeDataPath,
        "MuunInfoDataPath" => config.MuunInfoDataPath,
        "EffectDataPath" => config.EffectDataPath,
        "SkillDataPath" => config.SkillDataPath,
        "MasterSkillTreeDataPath" => config.MasterSkillTreeDataPath,
        "FormulaDataPath" => config.FormulaDataPath,
        "EnhanceSkillTreeDataPath" => config.EnhanceSkillTreeDataPath,
        "EnhanceSkillTreePassiveDataPath" => config.EnhanceSkillTreePassiveDataPath,
        "MagicFieldDataPath" => config.MagicFieldDataPath,
        "GateDataPath" => config.GateDataPath,
        "MoveDataPath" => config.MoveDataPath,
        "MapAttributeDataPath" => config.MapAttributeDataPath,
        "PathInfoDataPath" => config.PathInfoDataPath,
        "SkillInfoDataPath" => config.SkillInfoDataPath,
        "CharacterInfoDataPath" => config.CharacterInfoDataPath,
        "EventItemBagManagerDataPath" => config.EventItemBagManagerDataPath,
        "KanturuMonsterSetBaseDataPath" => config.KanturuMonsterSetBaseDataPath,
        "ChaosMixInfoDataPath" => config.ChaosMixInfoDataPath,
        "CustomInfoDataPath" => config.CustomInfoDataPath,
        "EventInfoDataPath" => config.EventInfoDataPath,
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "未登记的配置项"),
    };

    private static string Sha256(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            byte[] hash = SHA256.HashData(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
        catch (IOException)
        {
            return "-";
        }
    }

    private static long CountLines(string path)
    {
        // 只对文本件数行（.att 是二进制）
        if (path.EndsWith(".att", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        try
        {
            long lines = 0;
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            while (reader.ReadLine() is not null)
            {
                lines++;
            }

            return lines;
        }
        catch (IOException)
        {
            return -1;
        }
    }
}
