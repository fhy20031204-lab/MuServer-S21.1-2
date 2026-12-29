namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// R140 · B2：Muun 三表 + MonsterSoul 两表 + WingExchange + GoblinCombination。
    /// 路径一律走 Path.dat 的 <c>[PathInfo]</c> 键；MonsterSoulMission 依赖转换表条目数（原版先装 37 再装 38）。
    /// </summary>
    internal void LoadDataPlaneB2(string pathInfoFile)
    {
        string Resolve(string key, string fallback, out string[] tried) =>
            GameServerConfig.ResolvePathInfo(key: key, fallback: fallback,
                pathInfoFile: pathInfoFile, baseDirectory: AppContext.BaseDirectory, tried: out tried);

        MuunOptionTable muunOption = MuunOptionTable.Load(
            Resolve("MuunOption", _config.MuunOptionDataPath, out string[] muunOptionTried), _log);
        MuunOptionTable.Install(muunOption);
        if (muunOption.RowCount == 0)
        {
            _log.Warn("[MuunOption] ★ 空表 ⇒ Muun 选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", muunOptionTried)}");
        }

        MuunAddOptionTable muunAddOption = MuunAddOptionTable.Load(
            Resolve("MuunAddOption", _config.MuunAddOptionDataPath, out string[] muunAddTried), _log);
        MuunAddOptionTable.Install(muunAddOption);
        if (muunAddOption.RowCount == 0)
        {
            _log.Warn("[MuunAddOption] ★ 空表 ⇒ Muun 追加选项查询恒空。" +
                $"试过的候选：{string.Join(" | ", muunAddTried)}");
        }

        MuunExchangeTable muunExchange = MuunExchangeTable.Load(
            Resolve("MuunExchange", _config.MuunExchangeDataPath, out string[] muunExchangeTried), _log);
        MuunExchangeTable.Install(muunExchange);
        if (muunExchange.RankRows.Count == 0 && muunExchange.BagRows.Count == 0)
        {
            _log.Warn("[MuunExchange] ★ 空表 ⇒ Muun 兑换/进化查询恒空。" +
                $"试过的候选：{string.Join(" | ", muunExchangeTried)}");
        }

        MonsterSoulConverterTable soulConverter = MonsterSoulConverterTable.Load(
            Resolve("MonsterSoulConverter", _config.MonsterSoulConverterDataPath,
                out string[] soulConverterTried), _log);
        MonsterSoulConverterTable.Install(soulConverter);
        if (soulConverter.Count == 0)
        {
            _log.Warn("[MonsterSoulConverter] ★ 空表 ⇒ 灵魂转换 itemCode 映射恒空；任务表将按原版 0 条目直接停止。" +
                $"试过的候选：{string.Join(" | ", soulConverterTried)}");
        }

        MonsterSoulConverterMissionTable soulMission = MonsterSoulConverterMissionTable.Load(
            Resolve("MonsterSoulConverterMission", _config.MonsterSoulConverterMissionDataPath,
                out string[] soulMissionTried),
            soulConverter.Count, _log);
        MonsterSoulConverterMissionTable.Install(soulMission);
        if (soulMission.RowCount == 0)
        {
            _log.Warn("[MonsterSoulConverterMission] ★ 空表 ⇒ 灵魂任务查询恒空（原版节号 > 转换表条目数时静默停止）。" +
                $"试过的候选：{string.Join(" | ", soulMissionTried)}");
        }

        WingExchangeTable wingExchange = WingExchangeTable.Load(
            Resolve("WingExchange", _config.WingExchangeDataPath, out string[] wingExchangeTried), _log);
        WingExchangeTable.Install(wingExchange);
        if (wingExchange.HeaderCount == 0)
        {
            _log.Warn("[WingExchange] ★ 空表 ⇒ 翅膀兑换配方查询恒空。" +
                $"试过的候选：{string.Join(" | ", wingExchangeTried)}");
        }

        GoblinCombinationTable goblin = GoblinCombinationTable.Load(
            Resolve("GoblinCombination", _config.GoblinCombinationDataPath,
                out string[] goblinTried), _log);
        GoblinCombinationTable.Install(goblin);
        if (!goblin.Enabled)
        {
            _log.Info($"[GoblinCombination] Enabled=0（原生只读根开关）；试过：{string.Join(" | ", goblinTried)}");
        }

        _log.Info(
            $"[LoaderB2] muunOption={muunOption.RowCount}/{muunOption.GroupCount}group " +
            $"muunAdd={muunAddOption.RowCount}/{muunAddOption.TypeCount}type " +
            $"muunExchange={muunExchange.RankRows.Count}/{muunExchange.SelectionRows.Count}/{muunExchange.BagRows.Count} " +
            $"soulConverter={soulConverter.Count}(purchases={soulConverter.NumberOfPurchases}) " +
            $"soulMission={soulMission.SectionCount}sec/{soulMission.RowCount}row " +
            $"wingExchange={wingExchange.HeaderCount}/{wingExchange.ItemCount}/{wingExchange.OptionCount} " +
            $"goblinEnabled={goblin.Enabled}");
    }
}
