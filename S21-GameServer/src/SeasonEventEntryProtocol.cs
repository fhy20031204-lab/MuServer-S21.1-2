using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// Fail-closed response shapes for the R-05 event and guild handlers.
/// </summary>
internal static class SeasonEventEntryProtocol
{
    // Raw DWORD values are preserved exactly as they appear in the original pseudocode.
    private const int KanturuStateReplyHeader = 13700289;
    private const int MissingGuildRejectHeader = 65144001;

    public readonly record struct KanturuAvailability(bool Enabled, bool EntryOpen, byte State)
    {
        public static KanturuAvailability Closed => new(false, false, 0);
        public bool MayEnter => Enabled && EntryOpen;
    }

    public readonly record struct GuildRelationContext(bool GuildObjectPresent)
    {
        public static GuildRelationContext MissingGuild => new(false);
        public bool MayChangeRelation => GuildObjectPresent;
    }

    /// <summary>
    /// Builds the original 12-byte response from sub_1403A8800. The default
    /// closed snapshot emits zeroed status/config fields and cannot report an
    /// active season.
    /// </summary>
    public static byte[] BuildKanturuStateReply(KanturuAvailability availability)
    {
        var frame = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(frame, KanturuStateReplyHeader);
        frame[4] = availability.Enabled ? availability.State : (byte)0;
        // The remaining status/config fields have no source in the current
        // host model. Keep them zero; never synthesize an open/entered state.
        return frame;
    }

    /// <summary>Original missing-guild-object rejection in sub_140367960: DWORD constant, 4 bytes total.</summary>
    public static byte[] BuildMissingGuildRejectReply()
    {
        var frame = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(frame, MissingGuildRejectHeader);
        return frame;
    }
}
