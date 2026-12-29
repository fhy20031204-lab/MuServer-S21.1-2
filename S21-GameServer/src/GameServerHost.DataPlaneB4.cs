namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// R140 · B4：分解 + 大师四表 + Socket 组合两表 + 装备 Buff 表。
    /// 路径一律走 Path.dat 的 <c>[PathInfo]</c> 键；八表均装载就绪、生产消费缺位（逐表登记）。
    /// </summary>
    internal void LoadDataPlaneB4(string pathInfoFile)
    {
        string Resolve(string key, string fallback, out string[] tried) =>
            GameServerConfig.ResolvePathInfo(key: key, fallback: fallback,
                pathInfoFile: pathInfoFile, baseDirectory: AppContext.BaseDirectory, tried: out tried);

        ItemDecompositionTable decomposition = ItemDecompositionTable.Load(
            Resolve("ItemDecomposition", _config.ItemDecompositionDataPath, out string[] decompositionTried), _log);
        ItemDecompositionTable.Install(decomposition);
        if (decomposition.Count == 0)
        {
            _log.Warn("[ItemDecomposition] ★ 空表 ⇒ 分解查询恒空。" +
                $"试过的候选：{string.Join(" | ", decompositionTried)}");
        }

        MasteryItemOptionTable masteryOption = MasteryItemOptionTable.Load(
            Resolve("MasteryItemOption", _config.MasteryItemOptionDataPath, out string[] masteryOptionTried), _log);
        MasteryItemOptionTable.Install(masteryOption);
        if (masteryOption.OptionCount == 0 && masteryOption.OptionDropCount == 0)
        {
            _log.Warn("[MasteryItemOption] ★ 空表 ⇒ 大师选项/掉落查询恒空。" +
                $"试过的候选：{string.Join(" | ", masteryOptionTried)}");
        }

        MasteryItemOptionRateTable masteryRate = MasteryItemOptionRateTable.Load(
            Resolve("MasteryItemOptionRate", _config.MasteryItemOptionRateDataPath,
                out string[] masteryRateTried), _log);
        MasteryItemOptionRateTable.Install(masteryRate);
        if (masteryRate.ItemCount == 0)
        {
            _log.Warn("[MasteryItemOptionRate] ★ 空表 ⇒ 大师选项概率查询恒空。" +
                $"试过的候选：{string.Join(" | ", masteryRateTried)}");
        }

        MasteryChangeItemOptionTable changeOption = MasteryChangeItemOptionTable.Load(
            Resolve("MasteryChangeItemOption", _config.MasteryChangeItemOptionDataPath,
                out string[] changeTried), _log);
        MasteryChangeItemOptionTable.Install(changeOption);
        if (changeOption.ArmorCount == 0 && changeOption.ShieldCount == 0 && changeOption.WeaponCount == 0)
        {
            _log.Warn("[MasteryChangeItemOption] ★ 空表 ⇒ 大师洗练选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", changeTried)}");
        }

        MasteryItemMixTable masteryMix = MasteryItemMixTable.Load(
            Resolve("MasteryItemMix", _config.MasteryItemMixDataPath, out string[] mixTried), _log);
        MasteryItemMixTable.Install(masteryMix);
        if (masteryMix.MixCount == 0)
        {
            _log.Warn("[MasteryItemMix] ★ 空表 ⇒ 大师合成查询恒空。" +
                $"试过的候选：{string.Join(" | ", mixTried)}");
        }

        SocketSystemCombinationMixTable socketMix = SocketSystemCombinationMixTable.Load(
            Resolve("SocketSystemCombinationMix", _config.SocketSystemCombinationMixDataPath,
                out string[] socketMixTried), _log);
        SocketSystemCombinationMixTable.Install(socketMix);
        if (socketMix.SocketUpgrade.MixRate == 0 && socketMix.LevelCount == 0)
        {
            _log.Warn("[SocketSystemCombinationMix] ★ 空表 ⇒ Socket 合成标量/等级查询恒空。" +
                $"试过的候选：{string.Join(" | ", socketMixTried)}");
        }

        SocketSystemCombinationUpgradeTable socketUpgrade = SocketSystemCombinationUpgradeTable.Load(
            Resolve("SocketSystemCombinationUpgrade", _config.SocketSystemCombinationUpgradeDataPath,
                out string[] socketUpgradeTried), _log);
        SocketSystemCombinationUpgradeTable.Install(socketUpgrade);
        if (socketUpgrade.MaterialCount == 0 && socketUpgrade.ResultCount == 0)
        {
            _log.Warn("[SocketSystemCombinationUpgrade] ★ 空表 ⇒ Socket 升级材料/结果查询恒空。" +
                $"试过的候选：{string.Join(" | ", socketUpgradeTried)}");
        }

        ItemEquipmentTable equipment = ItemEquipmentTable.Load(
            Resolve("ItemEquipment", _config.ItemEquipmentDataPath, out string[] equipmentTried), _log);
        ItemEquipmentTable.Install(equipment);
        if (equipment.Count == 0)
        {
            _log.Warn("[ItemEquipment] ★ 空表 ⇒ 装备 Buff 查询恒空。" +
                $"试过的候选：{string.Join(" | ", equipmentTried)}");
        }

        _log.Info(
            $"[LoaderB4] decomposition={decomposition.Count} masteryOption={masteryOption.OptionCount}/" +
            $"{masteryOption.BonusOptionCount}/{masteryOption.OptionDropCount} " +
            $"masteryRate={masteryRate.ItemCount}/{masteryRate.OptionCount} " +
            $"changeOption={changeOption.ArmorCount}/{changeOption.ShieldCount}/{changeOption.WeaponCount} " +
            $"masteryMix={masteryMix.MaterialCount}/{masteryMix.MixCount}/{masteryMix.RandomResultCount} " +
            $"socketMixLevels={socketMix.LevelCount} " +
            $"socketUpgrade={socketUpgrade.MaterialCount}/{socketUpgrade.RequirementKeyCount}/" +
            $"{socketUpgrade.ResultCount}/{socketUpgrade.FailCount} equipment={equipment.Count}");
    }
}
