using System.Buffers.Binary;
using MuServer.Protocol;

namespace MuServer.GameServer;

// Read-only contracts grounded in CGap26Handlers, CQuestWorldHandlers and CWingExchangeHandler.
internal static class CharacterExtensionProtocol
{
    internal static byte[] BuildQuery(byte head, byte sub, ClientSession session, long characterIndex, long readToken)
    {
        int size = (head, sub) switch { (0x18, 7) => 276, (0x10, 0 or 0x80) => 56, (0x90, 0x20) => 56,
            _ => throw new ArgumentOutOfRangeException(nameof(head)) };
        byte[] frame = GameProtocol.BuildDevsFrame(head, sub, new byte[size - 10]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), checked((ushort)session.Id));
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), session.AccountId!);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24), readToken);
        GameProtocol.WriteFixedString(frame.AsSpan(32, 11), session.CharacterName!);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(48), characterIndex);
        return frame;
    }

    internal static bool TryReadIdentity(ReadOnlySpan<byte> raw, byte head, byte sub,
        out int slot, out string account, out long token)
    {
        slot = 0; account = ""; token = 0;
        int expected = (head, sub) switch { (0x18, 7) => 280, (0x10, 0) => 448, (0x10, 0x80) => 48, (0x90, 0x20) => 56, _ => 0 };
        if (expected == 0 || raw.Length != expected || !UpstreamReplyProtocol.TryReadHeader(raw, out var header)
            || header.Marker != 0x38 || header.Head != head || header.SubHead != sub) return false;
        bool guide = head == 0x10 && sub == 0x80;
        slot = BinaryPrimitives.ReadUInt16LittleEndian(raw[(guide ? 32 : 10)..]);
        account = GameProtocol.ReadFixedString(raw.Slice(guide ? 10 : 12, 11));
        token = BinaryPrimitives.ReadInt64LittleEndian(raw[24..]);
        return (head != 0x90 || raw[32] <= 1) && (!guide || raw[34] <= 1);
    }
}
