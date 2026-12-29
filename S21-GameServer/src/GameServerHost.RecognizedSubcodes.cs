namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private bool TryHandleRecognizedSubcode(ClientSession session, ReadOnlySpan<byte> frame)
    {
        // A missing subcode is a malformed frame, not the valid D1/00 query.
        if (frame.Length < 4) { return false; }
        if (frame[2] == SwallowedPacketProtocol.CgUnkPacketLogD1)
        {
            switch (SwallowedPacketProtocol.RouteD1(frame[3]))
            {
                case SwallowedPacketProtocol.D1Route.KanturuStateQuery:
                    // 1403A8800 has no player gate. Until Kanturu has a live
                    // controller, its actual host state is disabled (state 0).
                    _ = SendToClientAsync(session, SeasonEventEntryProtocol.BuildKanturuStateReply(
                        SeasonEventEntryProtocol.KanturuAvailability.Closed));
                    return true;
                case SwallowedPacketProtocol.D1Route.KanturuBattleUserJoin:
                    // 1403A88D0 at state 0 only records BossMapMove Error. It
                    // neither registers a member nor emits a success response.
                    if (session.CanActInGame())
                    { _log.Info($"[KANTURU][BossMapMove] Error - State(0) session={session.Id}; controller unavailable"); }
                    return true;
            }
        }
        if (frame[2] == SwallowedPacketProtocol.CgUnkPacketLogEB
            && SwallowedPacketProtocol.RouteEb(frame[3]) != SwallowedPacketProtocol.EbRoute.Unknown)
        {
            // 140367960 is the guild alliance relation request. Its first gate
            // includes the guild object pointer at +704. No guild object is
            // hydrated by this host yet; do not infer one from GuildNumber.
            _ = SendToClientAsync(session, SeasonEventEntryProtocol.BuildMissingGuildRejectReply());
            return true;
        }
        return false;
    }
}
