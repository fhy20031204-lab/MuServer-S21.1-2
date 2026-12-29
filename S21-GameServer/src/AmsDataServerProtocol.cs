using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>AMS account settings, from native GS 347EB0 / 41F4F0 / 3423F0 and DS 247C0.</summary>
internal static class AmsDataServerProtocol
{
    internal const int DataLength = 255;

    internal static byte[] BuildReadRequest(string account, int slot)
    {
        byte[] frame = CreateFrame(0, 28);
        GameProtocol.WriteFixedString(frame.AsSpan(10, 11), account);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(24, 4), slot);
        return frame;
    }

    internal static byte[] BuildSaveRequest(string account, ReadOnlySpan<byte> data)
    {
        if (data.Length != DataLength) throw new ArgumentException("AMS data must be 255 bytes", nameof(data));
        byte[] frame = CreateFrame(1, 276);
        GameProtocol.WriteFixedString(frame.AsSpan(10, 11), account);
        data.CopyTo(frame.AsSpan(21, DataLength));
        return frame;
    }

    internal static bool TryReadReply(ReadOnlySpan<byte> raw, out int slot, out byte[] clientFrame)
    {
        slot = -1;
        clientFrame = [];
        if (raw.Length != 272 || !UpstreamReplyProtocol.TryReadHeader(raw, out var header)
            || header.Marker != 0x38 || header.Head != 0xF8 || header.SubHead != 0 || raw[7] != 0)
            return false;
        slot = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(12, 4));
        // Native DWORD -50003518 = C2 01 05 FD; flag@4, 255 bytes@5, zero tail@260.
        clientFrame = new byte[261];
        clientFrame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(clientFrame.AsSpan(1, 2), 261);
        clientFrame[3] = 0xFD;
        raw.Slice(16, 256).CopyTo(clientFrame.AsSpan(4, 256));
        return true;
    }

    private static byte[] CreateFrame(byte sub, int length)
    {
        byte[] frame = new byte[length];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), length);
        frame[5] = 0xF9; frame[6] = sub; frame[8] = 0xF8;
        return frame;
    }
}
