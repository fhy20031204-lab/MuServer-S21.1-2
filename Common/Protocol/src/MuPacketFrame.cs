namespace MuServer.Protocol;

public sealed record MuPacketFrame(
    MuPacketHeader Header,
    int Size,
    int HeaderSize,
    byte HeadCode,
    byte[] Raw)
{
    public bool IsEncrypted => Header is MuPacketHeader.ShortEncrypted or MuPacketHeader.LongEncrypted;

    public ReadOnlyMemory<byte> Body => Raw.AsMemory(HeaderSize);

    public string ToHex(int maximumBytes = 256)
    {
        int count = Math.Min(Raw.Length, maximumBytes);
        string value = Convert.ToHexString(Raw.AsSpan(0, count));
        return Raw.Length > count ? value + $"...(+{Raw.Length - count} bytes)" : value;
    }

    internal static MuPacketFrame Parse(byte[] raw)
    {
        MuPacketHeader header = (MuPacketHeader)raw[0];
        // DEVS 帧(0x38): 头 8B,head 在偏移 7(即 raw[7]=帧[8]);C1/C3 头 3B;C2/C4 头 4B
        if (header == MuPacketHeader.DevsFrame)
        {
            return new MuPacketFrame(header, raw.Length, 10, raw[8], raw);
        }
        int headerSize = header is MuPacketHeader.ShortPlain or MuPacketHeader.ShortEncrypted ? 3 : 4;
        return new MuPacketFrame(header, raw.Length, headerSize, raw[headerSize - 1], raw);
    }
}
