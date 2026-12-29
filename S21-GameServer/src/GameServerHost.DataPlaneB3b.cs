namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>R140 · B3b：ElementalUpdrade（89KB 伪码/六节 88B 混合记录）单独一刀。</summary>
    internal void LoadDataPlaneB3b(string pathInfoFile)
    {
        string path = GameServerConfig.ResolvePathInfo(
            pathInfoFile, "ElementalUpdrade", _config.ElementalUpdradeDataPath,
            AppContext.BaseDirectory, out string[] tried);
        ElementalUpdradeTable table = ElementalUpdradeTable.Load(path, _log);
        ElementalUpdradeTable.Install(table);
        if (table.PentagramMixCount == 0 && table.ErrtelMixCount == 0)
        {
            _log.Warn("[ElementalUpdrade] ★ 空表 ⇒ 元素升级/五角星合成查询恒空。" +
                $"试过的候选：{string.Join(" | ", tried)}");
        }

        _log.Info(
            $"[LoaderB3b] levels={table.LevelCount} pentagramMix={table.PentagramMixCount} " +
            $"errtelMix={table.ErrtelMixCount} errtelInfo={table.ErrtelInfoCount} " +
            $"errtelLevelUp={table.ErrtelLevelUpCount} elementalLevelUp={table.ElementalLevelUpCount} " +
            $"elementalInfo={table.ElementalInfoCount}");
    }
}
