namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>Attach only the real listener dependency for direct handler integration tests.</summary>
    internal void AttachPassiveTestListener(ClientListener listener) => _clientListener = listener;
    internal void AttachObjectTableForTest(ClientListener listener) => _objectTable = new GameObjectTable(listener);
}
