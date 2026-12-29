using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// Protocol facts used by the GS consumers for the DataServer chat auxiliary frames.
/// Layouts are taken from CCharacterSelectHandler.SendBanFrame and the 0xE9/
/// CMultiPostList handlers; unknown client-side projections are deliberately not
/// synthesized here.
/// </summary>
internal static class ChatDataServerProtocol
{
    internal readonly record struct BanTimerReply(byte SubHead, ushort Session, int BanTime);
    internal readonly record struct BlockChatReply(int Session, IReadOnlyList<byte[]> Rows);
    internal readonly record struct MultiPostReply(int Session, byte Status, byte[][] Lists);

    /// <summary>FD/08 and FD/09 are exact 20-byte DEVS pushes: slot@10, signed BanTime@12.</summary>
    internal static bool TryParseBanTimerReply(ReadOnlySpan<byte> frame, out BanTimerReply reply)
    {
        reply = default;
        if (frame.Length != 20 || frame[0] != 0x38
            || BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4)) != 20
            || frame[5] != 0xF9 || frame[8] != 0xFD || frame[7] != 0
            || frame[6] is not (0x08 or 0x09))
            return false;

        reply = new BanTimerReply(
            frame[6],
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(10, 2)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(12, 4)));
        return true;
    }

    /// <summary>Build the verified DS 0xE9/00 query; CharacterIndex is the DS select reply [9140..9147].</summary>
    internal static byte[] BuildBlockChatReadRequest(int session, string characterName, long characterIndex)
    {
        byte[] frame = new byte[40];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9;
        frame[6] = 0x00;
        frame[8] = 0xE9;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), session);
        GameProtocol.WriteFixedString(frame.AsSpan(16, 11), characterName);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(32, 8), characterIndex);
        return frame;
    }

    /// <summary>Build the confirmed 0xE9/01 insert request (48B).</summary>
    internal static byte[] BuildBlockChatInsertRequest(string characterName, byte index, ReadOnlySpan<byte> blockedName11, long characterIndex)
    {
        byte[] frame = BuildDevsFrame(0xE9, 0x01, 48);
        GameProtocol.WriteFixedString(frame.AsSpan(10, 11), characterName);
        frame[21] = index;
        blockedName11[..Math.Min(11, blockedName11.Length)].CopyTo(frame.AsSpan(22, 11));
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(40, 8), characterIndex);
        return frame;
    }

    /// <summary>Build the confirmed 0xE9/02 delete request (32B).</summary>
    internal static byte[] BuildBlockChatDeleteRequest(string characterName, byte index, long characterIndex)
    {
        byte[] frame = BuildDevsFrame(0xE9, 0x02, 32);
        GameProtocol.WriteFixedString(frame.AsSpan(10, 11), characterName);
        frame[21] = index;
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), characterIndex);
        return frame;
    }

    private static byte[] BuildDevsFrame(byte head, byte sub, int length)
    {
        byte[] frame = new byte[length];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), length);
        frame[5] = 0xF9;
        frame[6] = sub;
        frame[8] = head;
        return frame;
    }

    /// <summary>Build native feature-46 FD/22 MultiPostList read (28B, slot@12, character name@16).</summary>
    internal static byte[] BuildMultiPostReadRequest(int session, string characterName)
    {
        byte[] frame = BuildDevsFrame(0xFD, 0x22, 28);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), session);
        GameProtocol.WriteFixedString(frame.AsSpan(16, 11), characterName);
        return frame;
    }

    /// <summary>Native sub_140317070 C2 01 33 FD 20 frame: status + 300B cached list payload.</summary>
    internal static byte[] BuildMultiPostClientReply(byte status, ReadOnlySpan<byte> lists)
    {
        if (lists.Length < 300) throw new ArgumentException("MultiPostList payload must be 300 bytes", nameof(lists));
        byte[] frame = new byte[307];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), (ushort)frame.Length);
        frame[3] = 0xFD;
        frame[4] = 0x20;
        frame[5] = status;
        frame[6] = 0;
        lists[..300].CopyTo(frame.AsSpan(7, 300));
        return frame;
    }

    /// <summary>Parse the DS 0xE9/00 28+12n row reply, enforcing the native 20-row limit.</summary>
    internal static bool TryParseBlockChatReply(ReadOnlySpan<byte> frame, out BlockChatReply reply)
    {
        reply = default;
        if (frame.Length < 28 || frame[0] != 0x38 || frame[5] != 0xF9
            || frame[6] != 0 || frame[7] != 0 || frame[8] != 0xE9 || frame[9] != 0
            || BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4)) != frame.Length)
            return false;

        int count = frame[27];
        if (count > 20 || frame.Length != 28 + count * 12)
            return false;

        var rows = new byte[count][];
        for (int i = 0; i < count; i++)
            rows[i] = frame.Slice(28 + i * 12, 12).ToArray();

        reply = new BlockChatReply(
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(12, 4)), rows);
        return true;
    }

    /// <summary>Build the native 6E list projection: C2 length-BE, sub/sub2/count, then 13B rows.</summary>
    internal static byte[] BuildBlockChatClientList(ReadOnlySpan<byte> slots, byte sub, byte sub2)
    {
        if (slots.Length < 20 * 13) throw new ArgumentException("block-chat slot buffer must be 260 bytes", nameof(slots));
        int count = 0;
        for (int i = 0; i < 20; i++) if (slots[i * 13] != 0) count++;
        byte[] frame = new byte[8 + count * 13];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), (ushort)frame.Length);
        frame[3] = 0x6E;
        frame[4] = 0;
        frame[5] = sub;
        frame[6] = sub2;
        frame[7] = (byte)count;
        int dst = 8;
        for (int i = 0; i < 20; i++)
        {
            ReadOnlySpan<byte> row = slots.Slice(i * 13, 13);
            if (row[0] == 0) continue;
            row.CopyTo(frame.AsSpan(dst, 13));
            dst += 13;
        }
        return frame;
    }

    /// <summary>Parse the verified 320-byte FD/22 read response without guessing its client projection.</summary>
    internal static bool TryParseMultiPostReply(ReadOnlySpan<byte> frame, out MultiPostReply reply)
    {
        reply = default;
        if (frame.Length != 320 || frame[0] != 0x38 || frame[5] != 0xF9
            || frame[6] != 0x22 || frame[7] != 0 || frame[8] != 0xFD || frame[9] != 0
            || BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4)) != 320)
            return false;

        var lists = new byte[5][];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = frame.Slice(17 + i * 60, 60).ToArray();

        reply = new MultiPostReply(
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(12, 4)), frame[16], lists);
        return true;
    }
}
