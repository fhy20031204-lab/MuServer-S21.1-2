namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// R140 · B6：ItemOption + SetItemOption + ItemDrop 三表。
    /// ItemOption/SetItemOption 已装载且生产消费在位；ItemDrop 装载器落码，
    /// 消费者 <c>sub_140389F20</c> 仍受 G-02 的 30×11 速率表阻塞（只装载，不接线）。
    /// </summary>
    internal void LoadDataPlaneB6(string pathInfoFile)
    {
        string Resolve(string key, string fallback, out string[] tried) =>
            GameServerConfig.ResolvePathInfo(key: key, fallback: fallback,
                pathInfoFile: pathInfoFile, baseDirectory: AppContext.BaseDirectory, tried: out tried);

        ItemOptionTable itemOption = ItemOptionTable.Load(
            Resolve("ItemOption", _config.ItemOptionDataPath, out string[] itemOptionTried), _log);
        ItemOptionTable.Install(itemOption);
        if (itemOption.KeyCount == 0)
        {
            _log.Warn("[ItemOption] ★ 空表 ⇒ 卓越选项目录查询恒空。" +
                $"试过的候选：{string.Join(" | ", itemOptionTried)}");
        }

        SetItemOptionTable setItemOption = SetItemOptionTable.Load(
            Resolve("SetItemOption", _config.SetItemOptionDataPath, out string[] setOptionTried), _log);
        SetItemOptionTable.Install(setItemOption);
        if (setItemOption.Count == 0)
        {
            _log.Warn("[SetItemOption] ★ 空表 ⇒ 套装加成查询恒空。" +
                $"试过的候选：{string.Join(" | ", setOptionTried)}");
        }

        ItemDropSpecialTable itemDrop = ItemDropSpecialTable.Load(
            Resolve("ItemDrop", _config.ItemDropDataPath, out string[] itemDropTried), _log);
        ItemDropSpecialTable.Install(itemDrop);
        if (itemDrop.Count == 0)
        {
            _log.Warn("[ItemDrop] ★ 空表 ⇒ 特殊掉落查询恒空。" +
                $"试过的候选：{string.Join(" | ", itemDropTried)}");
        }

        _log.Info($"[LoaderB6] itemOption={itemOption.TypeCount}/{itemOption.ItemCount}/" +
            $"{itemOption.OptionCount}/{itemOption.KeyCount} setItemOption={setItemOption.Count} " +
            $"itemDrop={itemDrop.Count}");
    }
}
