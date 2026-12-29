namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    internal bool IsCurrentPartySnapshotRecipientForTest(ClientSession session) => IsCurrentPartySession(session);

    internal bool InjectPartySnapshotSessionForTest(ClientSession session) =>
        _clientListener?.InjectSessionForTest(session.Id, session) == true;

    internal void ReleasePartySnapshotSessionForTest(int sessionId) => _clientListener?.ReleaseSlotForTest(sessionId);
}
