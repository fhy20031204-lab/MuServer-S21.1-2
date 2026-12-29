using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>Verified DataServer Gens query/reply (head 0x11, sub 0x02), including the returned Family field.</summary>
internal static class GensFamilyProtocol
{
    internal const int FrameLength = 56;

    internal readonly record struct Reply(ushort Session, string AccountId, long SessionToken, string CharacterName,
        byte Result, byte Family, long Rank, long Contribution);

    internal static byte[] BuildQuery(int session, string accountId, long sessionToken,
        string characterName, long characterIndex)
    {
        if (session is < 0 or > ushort.MaxValue || characterIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(session));
        byte[] frame = new byte[FrameLength];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), FrameLength);
        frame[5] = 0xF9; frame[6] = 0x02; frame[8] = 0x11;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10, 2), (ushort)session);
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), accountId);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), sessionToken);
        GameProtocol.WriteFixedString(frame.AsSpan(32, 11), characterName);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(48, 8), characterIndex);
        return frame;
    }

    internal static bool TryReadReply(ReadOnlySpan<byte> frame, out Reply reply)
    {
        reply = default;
        if (frame.Length != FrameLength || frame[0] != 0x38
            || BinaryPrimitives.ReadInt32LittleEndian(frame[1..5]) != FrameLength
            || frame[5] != 0xF9 || frame[6] != 0x02 || frame[8] != 0x11 || frame[9] != 0
            || frame[43] > 1) return false;
        reply = new Reply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame[10..12]),
            GameProtocol.ReadFixedString(frame.Slice(12, 11)),
            BinaryPrimitives.ReadInt64LittleEndian(frame[24..32]),
            GameProtocol.ReadFixedString(frame.Slice(32, 11)),
            frame[43], frame[44],
            BinaryPrimitives.ReadInt32LittleEndian(frame[48..52]),
            BinaryPrimitives.ReadInt32LittleEndian(frame[52..56]));
        return reply.AccountId.Length > 0 && reply.CharacterName.Length > 0;
    }
}
