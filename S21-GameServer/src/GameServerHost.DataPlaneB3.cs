namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// R140 · B3：Harmony 两表 + Pentagram 三表 + ElementalMixRate + ErrtelMastery。
    /// 路径一律走 Path.dat 的 <c>[PathInfo]</c> 键；七表均装载就绪、生产消费缺位（逐表登记）。
    /// </summary>
    internal void LoadDataPlaneB3(string pathInfoFile)
    {
        string Resolve(string key, string fallback, out string[] tried) =>
            GameServerConfig.ResolvePathInfo(key: key, fallback: fallback,
                pathInfoFile: pathInfoFile, baseDirectory: AppContext.BaseDirectory, tried: out tried);

        JewelOfHarmonyTypeTable harmonyTypes = JewelOfHarmonyTypeTable.Load(
            Resolve("JewelOfHarmonyType", _config.JewelOfHarmonyTypeDataPath, out string[] harmonyTypeTried), _log);
        JewelOfHarmonyTypeTable.Install(harmonyTypes);
        if (harmonyTypes.Count == 0)
        {
            _log.Warn("[JewelOfHarmonyType] ★ 空表 ⇒ Harmony 精炼等级门查询恒空。" +
                $"试过的候选：{string.Join(" | ", harmonyTypeTried)}");
        }

        HarmonyRefinementTable harmonyRefinement = HarmonyRefinementTable.Load(
            Resolve("HarmonyRefinement", _config.HarmonyRefinementDataPath, out string[] harmonyTried), _log);
        HarmonyRefinementTable.Install(harmonyRefinement);
        if (harmonyRefinement.Count == 0)
        {
            _log.Warn("[HarmonyRefinement] ★ 空表 ⇒ Harmony 精炼选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", harmonyTried)}");
        }

        PentagramOptionTable pentagramOption = PentagramOptionTable.Load(
            Resolve("PentagramOption", _config.PentagramOptionDataPath, out string[] pentagramTried), _log);
        PentagramOptionTable.Install(pentagramOption);
        if (pentagramOption.PentagramCount == 0 && pentagramOption.ErrtelCount == 0)
        {
            _log.Warn("[PentagramOption] ★ 空表 ⇒ 五角星/Errtel 选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", pentagramTried)}");
        }

        PentagramJewelOptionTable jewelOption = PentagramJewelOptionTable.Load(
            Resolve("PentagramJewelOption", _config.PentagramJewelOptionDataPath,
                out string[] jewelOptionTried), _log);
        PentagramJewelOptionTable.Install(jewelOption);
        if (jewelOption.Count == 0)
        {
            _log.Warn("[PentagramJewelOption] ★ 空表 ⇒ 宝石选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", jewelOptionTried)}");
        }

        PentagramJewelMixRateTable jewelMixRate = PentagramJewelMixRateTable.Load(
            Resolve("PentagramJewelMixRate", _config.PentagramJewelMixRateDataPath,
                out string[] jewelMixTried), _log);
        PentagramJewelMixRateTable.Install(jewelMixRate);
        if (jewelMixRate.Count == 0)
        {
            _log.Warn("[PentagramJewelMixRate] ★ 空表 ⇒ 宝石合成率查询恒空。" +
                $"试过的候选：{string.Join(" | ", jewelMixTried)}");
        }

        ElementalItemRefinemenMixRateTable elemental = ElementalItemRefinemenMixRateTable.Load(
            Resolve("ElementalItemRefinemenMixRate", _config.ElementalItemRefinemenMixRateDataPath,
                out string[] elementalTried), _log);
        ElementalItemRefinemenMixRateTable.Install(elemental);
        if (elemental.RankCount == 0 && elemental.LevelCount == 0)
        {
            _log.Warn("[ElementalItemRefinemenMixRate] ★ 空表 ⇒ 元素精炼查询恒空。" +
                $"试过的候选：{string.Join(" | ", elementalTried)}");
        }

        ErrtelMasteryTable errtel = ErrtelMasteryTable.Load(
            Resolve("ErrtelMastery", _config.ErrtelMasteryDataPath, out string[] errtelTried), _log);
        ErrtelMasteryTable.Install(errtel);
        if (errtel.RateCount == 0 && errtel.OptionCount == 0)
        {
            _log.Warn("[ErrtelMastery] ★ 空表 ⇒ Errtel 精通查询恒空。" +
                $"试过的候选：{string.Join(" | ", errtelTried)}");
        }

        _log.Info(
            $"[LoaderB3] harmonyType={harmonyTypes.Count} harmonyRefinement={harmonyRefinement.Count} " +
            $"pentagram={pentagramOption.PentagramCount}/{pentagramOption.ErrtelCount} " +
            $"jewelOption={jewelOption.Count} jewelMixRate={jewelMixRate.Count} " +
            $"elementalMix={elemental.RankCount}/{elemental.LevelCount}/{elemental.SpecialCount}/{elemental.ErrtelCount} " +
            $"errtel={errtel.RateCount}/{errtel.OptionCount}");
    }
}
