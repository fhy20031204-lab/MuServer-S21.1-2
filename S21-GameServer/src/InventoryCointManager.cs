namespace MuServer.GameServer;

/// <summary>S21 InventoryCoint stub (new coin type, mirrors S21 strings InventoryCoint / ItemCointValueEnable).</summary>
internal sealed class InventoryCointManager
{
    private readonly GameServerConfig _config;
    private readonly ServerLog _log;
    public InventoryCointManager(GameServerConfig c, ServerLog l) { _config=c; _log=l; }
    public void AddCoint(string account, int amount) {
        if (_config.InventoryCointEnabled) _log.Info($"[InventoryCoint] account={account} +{amount}");
    }
}
