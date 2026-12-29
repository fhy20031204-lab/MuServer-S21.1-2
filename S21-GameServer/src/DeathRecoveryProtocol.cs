using System.Buffers.Binary;
using MuServer.Protocol;

namespace MuServer.GameServer;

// Contract: DS CMonsterSoulConverterHandler.DeathExpRead. Sub 06 is write-only.
internal static class DeathRecoveryProtocol
{
    internal sealed record Snapshot(byte Flag, int FreeUses, long LastUse, byte[] RecoveryList);

    internal static byte[] BuildRead(ClientSession session, long characterIndex, long readToken)
    {
        byte[] frame = GameProtocol.BuildDevsFrame(0xF2, 5, new byte[46]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), checked((ushort)session.Id));
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), session.AccountId!);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24), readToken);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(48), characterIndex);
        return frame;
    }

    internal static bool TryRead(ReadOnlySpan<byte> raw, out int slot, out string account,
        out long token, out Snapshot? snapshot)
    {
        slot = 0; account = ""; token = 0; snapshot = null;
        if (!UpstreamReplyProtocol.TryReadHeader(raw, out var header) || header.Marker != 0x38
            || header.Head != 0xF2 || header.SubHead != 5 || raw.Length != 208 || raw[32] > 1) return false;
        slot = BinaryPrimitives.ReadUInt16LittleEndian(raw[10..]);
        account = GameProtocol.ReadFixedString(raw.Slice(12, 11));
        token = BinaryPrimitives.ReadInt64LittleEndian(raw[24..]);
        // The native no-row flag leaves numeric fields undefined: never consume them.
        snapshot = raw[32] == 1 ? new(1, 0, 0, new byte[160])
            : new(0, BinaryPrimitives.ReadInt32LittleEndian(raw[36..]),
                BinaryPrimitives.ReadInt64LittleEndian(raw[40..]), raw.Slice(48, 160).ToArray());
        return true;
    }
}
