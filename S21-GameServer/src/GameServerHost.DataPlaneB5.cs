namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// R140 · B5：翼属性 + 耳环 + Guardian 两表 + Artifact + 收集 + WingCore + LegendaryItem。
    /// 路径一律走 Path.dat 的 <c>[PathInfo]</c> 键；八表均装载就绪、生产消费缺位（逐表登记）。
    /// </summary>
    internal void LoadDataPlaneB5(string pathInfoFile)
    {
        string Resolve(string key, string fallback, out string[] tried) =>
            GameServerConfig.ResolvePathInfo(key: key, fallback: fallback,
                pathInfoFile: pathInfoFile, baseDirectory: AppContext.BaseDirectory, tried: out tried);

        WingAttributeTable wingAttribute = WingAttributeTable.Load(
            Resolve("WingAttribute", _config.WingAttributeDataPath, out string[] wingAttributeTried), _log);
        WingAttributeTable.Install(wingAttribute);
        if (wingAttribute.MixCount == 0 && wingAttribute.OptionRowCount == 0)
        {
            _log.Warn("[WingAttribute] ★ 空表 ⇒ 翼属性查询恒空。" +
                $"试过的候选：{string.Join(" | ", wingAttributeTried)}");
        }

        EarringSystemTable earring = EarringSystemTable.Load(
            Resolve("EarringSystem", _config.EarringSystemDataPath, out string[] earringTried), _log);
        EarringSystemTable.Install(earring);
        if (earring.OptionCount == 0 && earring.ProbabilityCount == 0)
        {
            _log.Warn("[EarringSystem] ★ 空表 ⇒ 耳环选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", earringTried)}");
        }

        GuardianMixTable guardianMix = GuardianMixTable.Load(
            Resolve("GuardianMix", _config.GuardianMixDataPath, out string[] guardianMixTried), _log);
        GuardianMixTable.Install(guardianMix);
        if (guardianMix.Section0Count == 0 && guardianMix.LevelCount == 0)
        {
            _log.Warn("[GuardianMix] ★ 空表 ⇒ Guardian 合成查询恒空。" +
                $"试过的候选：{string.Join(" | ", guardianMixTried)}");
        }

        GuardianOptionTable guardianOption = GuardianOptionTable.Load(
            Resolve("GuardianOption", _config.GuardianOptionDataPath, out string[] guardianOptionTried), _log);
        GuardianOptionTable.Install(guardianOption);
        if (guardianOption.KnownIndexCount == 0 && guardianOption.IndexRowRecordCount == 0)
        {
            _log.Warn("[GuardianOption] ★ 空表 ⇒ Guardian 选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", guardianOptionTried)}");
        }

        ArtifactSystemTable artifact = ArtifactSystemTable.Load(
            Resolve("ArtifactSystem", _config.ArtifactSystemDataPath, out string[] artifactTried), _log);
        ArtifactSystemTable.Install(artifact);
        if (artifact.GroupCount == 0 && artifact.ItemInfoCount == 0)
        {
            _log.Warn("[ArtifactSystem] ★ 空表 ⇒ Artifact 查询恒空。" +
                $"试过的候选：{string.Join(" | ", artifactTried)}");
        }

        CollectItemCountTable collect = CollectItemCountTable.Load(
            Resolve("CollectItemCount", _config.CollectItemCountDataPath, out string[] collectTried), _log);
        CollectItemCountTable.Install(collect);
        if (collect.Count == 0)
        {
            _log.Warn("[CollectItemCount] ★ 空表 ⇒ 收集计数查询恒空。" +
                $"试过的候选：{string.Join(" | ", collectTried)}");
        }

        WingCoreTable wingCore = WingCoreTable.Load(
            Resolve("WingCore", _config.WingCoreDataPath, out string[] wingCoreTried), _log);
        WingCoreTable.Install(wingCore);
        if (wingCore.MixOptionCount == 0 && wingCore.MixLevelGroupCount == 0)
        {
            _log.Warn("[WingCore] ★ 空表 ⇒ WingCore 查询恒空。" +
                $"试过的候选：{string.Join(" | ", wingCoreTried)}");
        }

        LegendaryItemTable legendary = LegendaryItemTable.Load(
            Resolve("LegendaryItem", _config.LegendaryItemDataPath, out string[] legendaryTried), _log);
        LegendaryItemTable.Install(legendary);
        if (legendary.SetCount == 0 && legendary.WeaponGroupRecordCount == 0)
        {
            _log.Warn("[LegendaryItem] ★ 空表 ⇒ 传奇物品查询恒空。" +
                $"试过的候选：{string.Join(" | ", legendaryTried)}");
        }

        _log.Info(
            $"[LoaderB5] wingAttribute={wingAttribute.MixCount}/{wingAttribute.OptionRowCount} " +
            $"earring={earring.OptionCount}/{earring.BonusCount}/{earring.ExtraCount}/{earring.ProbabilityCount} " +
            $"guardianMix={guardianMix.Section0Count}/{guardianMix.LevelCount}/{guardianMix.Section7RecordCount} " +
            $"guardianOption={guardianOption.KnownIndexCount}/{guardianOption.IndexRowRecordCount}/" +
            $"{guardianOption.TypeRowRecordCount} " +
            $"artifact={artifact.GroupCount}/{artifact.ItemInfoCount}/{artifact.ItemOptionCount}/" +
            $"{artifact.LevelUpCount}/{artifact.GradeUpCount} " +
            $"collect={collect.Count} wingCore={wingCore.MixOptionCount}/{wingCore.CoreCount}/" +
            $"{wingCore.OptionGroupCount} legendary={legendary.SetCount}/{legendary.WeaponGroupRecordCount}/" +
            $"{legendary.ArmorRateCount}");
    }
}
