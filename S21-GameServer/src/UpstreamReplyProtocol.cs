using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>Reply framing only; each upstream retains its own explicit business dispatcher.</summary>
internal static class UpstreamReplyProtocol
{
    public readonly record struct Header(byte Marker, byte Head, byte? SubHead);

    public static bool TryReadHeader(ReadOnlySpan<byte> frame, out Header header)
    {
        header = default;
        if (frame.Length < 3) { return false; }
        int headOffset;
        switch (frame[0])
        {
            case 0x38:
                if (frame.Length < GameProtocol.DevsHeaderLength || frame[5] != GameProtocol.DevsConstant
                    || BinaryPrimitives.ReadInt32LittleEndian(frame[1..5]) != frame.Length) { return false; }
                header = new(frame[0], frame[8], frame[6]);
                return true;
            case 0xC1:
            case 0xC3:
                if (frame[1] != frame.Length) { return false; }
                headOffset = 2;
                break;
            case 0xC2:
            case 0xC4:
                if (frame.Length < 4 || BinaryPrimitives.ReadUInt16BigEndian(frame[1..3]) != frame.Length)
                { return false; }
                headOffset = 3;
                break;
            default:
                return false;
        }
        header = new(frame[0], frame[headOffset], frame.Length > headOffset + 1 ? frame[headOffset + 1] : null);
        return true;
    }

    /// <summary>
    /// EXDS sub_140005BF0 / GS sub_14020B700 companion: remove the E1 channel byte.
    /// EXDS outbound C2 lengths are BE (ExProtocol.WrapForGameServer); no byte-order guessing.
    /// </summary>
    public static bool TryUnwrapFriend(ReadOnlySpan<byte> outer, out byte[] inner)
    {
        inner = [];
        if (!TryReadHeader(outer, out Header header) || header.Head != FriendProtocol.ExChannelCode)
        { return false; }
        int channelOffset = header.Marker switch { 0xC1 => 2, 0xC2 => 3, _ => -1 };
        if (channelOffset < 0 || outer.Length < channelOffset + 2) { return false; }
        inner = new byte[outer.Length - 1];
        outer[..channelOffset].CopyTo(inner);
        outer[(channelOffset + 1)..].CopyTo(inner.AsSpan(channelOffset));
        if (channelOffset == 2) { inner[1] = (byte)inner.Length; }
        else { BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(1, 2), (ushort)inner.Length); }
        return true;
    }

    /// <summary>Mail erase (73) routes by Number@6; all other friend replies use Number@4.</summary>
    public static bool TryReadFriendIdentity(ReadOnlySpan<byte> inner, out ushort slot)
    {
        slot = 0;
        if (!TryReadHeader(inner, out Header header) || header.Marker is not (0xC1 or 0xC2))
        { return false; }
        int offset = header.Head == 0x73 ? 6 : 4;
        if (inner.Length < offset + sizeof(ushort)) { return false; }
        slot = BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(offset, sizeof(ushort)));
        return true;
    }
}
