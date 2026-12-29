namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// R140 · B1：主编排器 50 槽中的 7 个数据面装载器（Socket 对 + 380 选项 + 翼选项 +
    /// 拆分映射 + 时限标记 + 戒指耐久）。路径一律走 Path.dat 的 <c>[PathInfo]</c> 键，
    /// 键缺失/文件落空 ⇒ <see cref="GameServerConfig.ResolvePathInfo"/> 回退配置默认值，装载器再按原生缺省降级。
    /// </summary>
    internal void LoadDataPlaneB1(string pathInfoFile)
    {
        string Resolve(string key, string fallback, out string[] tried) =>
            GameServerConfig.ResolvePathInfo(key: key, fallback: fallback,
                pathInfoFile: pathInfoFile, baseDirectory: AppContext.BaseDirectory, tried: out tried);

        SocketItemTypeTable socketTypes = SocketItemTypeTable.Load(
            Resolve("SocketItemType", _config.SocketItemTypeDataPath, out string[] socketTypeTried), _log);
        SocketItemTypeTable.Install(socketTypes);
        if (!socketTypes.IsLoaded)
        {
            _log.Warn("[SocketItemType] ★ 未装载 ⇒ 回退运行期快照（231 码）+ 容量常量 3。" +
                $"试过的候选：{string.Join(" | ", socketTypeTried)}");
        }

        _itemGradeOptions = ItemGradeOptionTable.Load(
            Resolve("ItemGradeOption", _config.ItemGradeOptionDataPath, out string[] gradeTried), _log);
        ItemGradeOptionTable.Install(_itemGradeOptions);

        SocketItemOptionTable socketOptions = SocketItemOptionTable.Load(
            Resolve("SocketItemOption", _config.SocketItemOptionDataPath, out string[] socketOptionTried), _log);
        SocketItemOptionTable.Install(socketOptions);
        if (socketOptions.OptionCount == 0 && socketOptions.BonusCount == 0 && socketOptions.SpecialCount == 0)
        {
            _log.Warn("[SocketItemOption] ★ 空表 ⇒ socket 选项值/奖励/特殊三段查询恒空。" +
                $"试过的候选：{string.Join(" | ", socketOptionTried)}");
        }

        Item380OptionTable item380Options = Item380OptionTable.Load(
            Resolve("380ItemOption", _config.Item380OptionDataPath, out string[] item380Tried), _log);
        Item380OptionTable.Install(item380Options);
        if (item380Options.Count == 0)
        {
            _log.Warn("[380ItemOption] ★ 空表 ⇒ 380 项选项定义无名/无默认值。" +
                $"试过的候选：{string.Join(" | ", item380Tried)}");
        }

        ItemOptionWingTable wingOptions = ItemOptionWingTable.Load(
            Resolve("ItemOptionWing", _config.ItemOptionWingDataPath, out string[] wingTried), _log);
        ItemOptionWingTable.Install(wingOptions);
        if (wingOptions.Count == 0)
        {
            _log.Warn("[ItemOptionWing] ★ 空表 ⇒ 翼选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", wingTried)}");
        }

        ItemStackTable itemStacks = ItemStackTable.Load(
            Resolve("ItemStack", _config.ItemStackDataPath, out string[] stackTried), _log);
        ItemStackTable.Install(itemStacks);
        if (itemStacks.Count == 0)
        {
            _log.Warn("[ItemStack] ★ 空表 ⇒ 拆分/换码映射查询恒空。" +
                $"试过的候选：{string.Join(" | ", stackTried)}");
        }

        PeriodExtendableItemTable periodExtendable = PeriodExtendableItemTable.Load(
            Resolve("PeriodExtendableItem", _config.PeriodExtendableItemDataPath, out string[] periodTried), _log);
        PeriodExtendableItemTable.Install(periodExtendable);
        if (periodExtendable.Count == 0)
        {
            _log.Warn("[PeriodExtendableItem] ★ 空表 ⇒ 时限合并标记恒 false。" +
                $"试过的候选：{string.Join(" | ", periodTried)}");
        }

        RingDurabilityDecreaseTable ringDecrease = RingDurabilityDecreaseTable.Load(
            Resolve("RingDurabilityDecrease", _config.RingDurabilityDecreaseDataPath, out string[] ringTried), _log);
        RingDurabilityDecreaseTable.Install(ringDecrease);
        if (ringDecrease.Count == 0)
        {
            // 部署件当前为空表（仅注释行），0 条是原生事实，不按缺件告警。
            _log.Info($"[RingDurabilityDecrease] 0 条（部署件空表，原生 fact）；试过：{string.Join(" | ", ringTried)}");
        }

        _log.Info(
            $"[LoaderB1] socketType={socketTypes.Count} socketOption={socketOptions.OptionCount}/" +
            $"{socketOptions.BonusCount}/{socketOptions.SpecialCount} 380Option={item380Options.Count} " +
            $"wingOption={wingOptions.Count} stack={itemStacks.Count} periodExtendable={periodExtendable.Count} " +
            $"ringDecrease={ringDecrease.Count}");
    }
}
