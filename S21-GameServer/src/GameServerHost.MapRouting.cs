namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private bool? RouteMapServer(GameObject player, int map, int x, int y)
    {
        if ((uint)map > ushort.MaxValue || !_config.MapServerRoutes.TryGetValue((ushort)map, out ushort code)
            || code == _config.ServerCode) return null;
        if (player.Session is not { } session || (uint)x > byte.MaxValue || (uint)y > byte.MaxValue
            || !_config.MoveTargetServers.TryGetValue(code, out var endpoint)
            || endpoint.Port == 0 || string.IsNullOrWhiteSpace(endpoint.Ip))
        { _log.Warn($"[MapRoute] no valid endpoint/session for map={map} target={code}"); return false; }
        return BeginMapServerMove(session, code, (ushort)map, (byte)x, (byte)y);
    }

    private void TickMapServerMoves()
    {
        if (_clientListener is null) return;
        foreach (int id in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(id, out var session) || session is null) continue;
            bool expired;
            lock (session.ActionSync)
                expired = !session.IsClosing && (session.MapMoveTargetServer.HasValue || session.MapMoveDeparting)
                    && Environment.TickCount64 >= session.MapMoveDeadline;
            // An unanswered JS request might have installed a ticket. Close instead
            // of unfreezing a second writer while that ticket can still be redeemed.
            if (expired)
            { _log.Warn($"[MapRoute] session={id} JS move timeout; closing uncertain transfer"); _clientListener.DropSession(session); }
        }
    }
}
