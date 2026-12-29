using MuServer.Protocol;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// Consume the two targeted QueryManager notifications from DS. The original GS dispatcher
    /// is sub_1403423F0 case 0x28: sub 0x09 calls sub_140369A00 and sub 0x0A is inline.
    /// Their client replies are C1 08 ED 09/10 with the DS result dword at [4..7].
    /// </summary>
    internal bool TryHandleQueryManagerDataServerReply(ReadOnlySpan<byte> raw)
    {
        if (!QueryManagerDataServerProtocol.TryParse(raw, out var notification)) { return false; }

        ClientListener? listener = _clientListener;
        if (listener is null || !listener.TryGetSession(notification.Session, out ClientSession? session)
            || session is null)
        {
            _log.Warn($"[QueryManager] DS notify sub={notification.Sub:X2} for unknown session={notification.Session}; dropped");
            return true;
        }

        lock (session.ActionSync)
        {
            bool identityMatches = !session.IsClosing
                && session.State == SessionState.InGame
                && string.Equals(session.AccountId, notification.AccountId, StringComparison.Ordinal)
                && notification.SessionToken != -1
                && (notification.SessionToken == -2 || notification.SessionToken == session.SessionToken);
            if (!identityMatches)
            {
                _log.Warn(
                    $"[QueryManager] DS notify sub={notification.Sub:X2} identity mismatch for session={notification.Session}; closing client");
                if (!session.IsClosing) { listener.DropSession(session); }
                return true;
            }

            // Original sub_140369A00 also enqueues its 56B GuildMatching session event when
            // Result==1, and calls sub_140369D40. Those internal queue/session fields (+2136)
            // are not represented in this rewrite; keep the verified client acknowledgement
            // and leave that separate stateful callback explicit rather than fabricating it.
            byte[] clientReply = QueryManagerDataServerProtocol.BuildClientReply(notification.Sub, notification.Result);
            _ = SendToClientAsync(session, clientReply);
            _log.Info(
                $"[QueryManager] DS notify sub={notification.Sub:X2} session={notification.Session} " +
                $"result={notification.Result} → C1 08 ED {(notification.Sub == QueryManagerDataServerProtocol.Notify ? "09" : "10")}");
        }

        return true;
    }
}
