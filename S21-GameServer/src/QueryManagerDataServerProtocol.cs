using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// DataServer 0x28/09 and 0x28/0A notifications to a GameServer.
/// Evidence: GS <c>ida_pseudo/GameServer_pseudo/shard_014.json</c>,
/// <c>sub_1403423F0</c> case 0x28 (sub 0x09 → <c>sub_140369A00</c>; sub 0x0A inline),
/// and DS <c>S21-DataServer/src/Handlers/CQueryManagerHandler.cs</c>.
/// </summary>
internal static class QueryManagerDataServerProtocol
{
    internal const byte Head = 0x28;
    internal const byte Notify = 0x09;
    internal const byte NotifyMaster = 0x0A;
    internal const int NotifyFrameLength = 64;
    internal const int NotifyMasterFrameLength = 48;
    internal const int ClientReplyLength = 8;

    internal readonly record struct Notification(byte Sub, ushort Session, string AccountId,
        long SessionToken, int Result);

    internal static bool TryParse(ReadOnlySpan<byte> frame, out Notification notification)
    {
        notification = default;
        if (frame.Length < GameProtocol.DevsHeaderLength || frame[0] != 0x38
            || BinaryPrimitives.ReadInt32LittleEndian(frame[1..5]) != frame.Length
            || frame[5] != GameProtocol.DevsConstant || frame[7] != 0 || frame[8] != Head
            || frame[9] != 0 || frame[6] is not (Notify or NotifyMaster))
        {
            return false;
        }

        int expectedLength = frame[6] == Notify ? NotifyFrameLength : NotifyMasterFrameLength;
        if (frame.Length != expectedLength) { return false; }

        string account = GameProtocol.ReadFixedString(frame.Slice(12, 11));
        if (account.Length == 0) { return false; }

        notification = new Notification(
            frame[6],
            BinaryPrimitives.ReadUInt16LittleEndian(frame[10..12]),
            account,
            BinaryPrimitives.ReadInt64LittleEndian(frame[24..32]),
            BinaryPrimitives.ReadInt32LittleEndian(frame[44..48]));
        return true;
    }

    /// <summary>sub_140369A00 emits C1 08 ED 09 + result@4; dispatcher sub 0x0A emits C1 08 ED 10 + result@4.</summary>
    internal static byte[] BuildClientReply(byte sub, int result)
    {
        byte replySub = sub switch
        {
            Notify => 0x09,
            NotifyMaster => 0x10,
            _ => throw new ArgumentOutOfRangeException(nameof(sub)),
        };

        byte[] frame = [0xC1, ClientReplyLength, 0xED, replySub, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), result);
        return frame;
    }
}
