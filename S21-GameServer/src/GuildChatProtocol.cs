using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// GS 公会聊天的实际 DS wire 形态。原版 GS 的常量 0x00E05000/0x00E05100
/// 在 little endian 帧中分别是 0xE0/0x50 和 0xE0/0x51；S21-DataServer
/// 只对这两个 88B tag 做不透明中继。0xE0/0x38 是 DS 公告持久化路径。
/// </summary>
internal static class GuildChatProtocol
{
    internal const int RelayLength = 88;
    internal const int NoticeLength = 79;
    internal const int RelayTextCapacity = 60;
    internal const int NoticeTextCapacity = 60;

    static GuildChatProtocol() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    internal static byte[] BuildRelay(byte tag, int groupNumber, string sender, ReadOnlySpan<byte> text)
    {
        if (tag is not (0x50 or 0x51) || groupNumber <= 0 || string.IsNullOrEmpty(sender))
            throw new ArgumentOutOfRangeException(nameof(tag), "Invalid guild relay identity/tag");
        byte[] frame = NewFrame(RelayLength, tag);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), groupNumber);
        WriteName(frame.AsSpan(16, 10), sender);
        text[..Math.Min(text.Length, RelayTextCapacity)].CopyTo(frame.AsSpan(27, RelayTextCapacity));
        return frame;
    }

    internal static byte[] BuildNotice(string guildName, ReadOnlySpan<byte> notice)
    {
        if (string.IsNullOrEmpty(guildName)) throw new ArgumentException("Guild name is required", nameof(guildName));
        byte[] frame = NewFrame(NoticeLength, 0x38);
        WriteName(frame.AsSpan(10, 9), guildName);
        notice[..Math.Min(notice.Length, NoticeTextCapacity)].CopyTo(frame.AsSpan(19, NoticeTextCapacity));
        return frame;
    }

    internal static bool TryReadRelay(ReadOnlySpan<byte> frame, out byte tag, out int groupNumber,
        out string sender, out byte[] text)
    {
        tag = 0; groupNumber = 0; sender = string.Empty; text = [];
        if (!TryReadHeader(frame, RelayLength, out tag) || tag is not (0x50 or 0x51)) return false;
        groupNumber = BinaryPrimitives.ReadInt32LittleEndian(frame[12..16]);
        sender = ReadName(frame.Slice(16, 10));
        text = ReadText(frame.Slice(27, RelayTextCapacity));
        return groupNumber > 0 && sender.Length > 0 && text.Length > 0
            && (tag == 0x50 ? text[0] == (byte)'@' && (text.Length < 2 || text[1] != (byte)'@' && text[1] != (byte)'>')
                : text.Length >= 2 && text[0] == (byte)'@' && text[1] == (byte)'@');
    }

    internal static bool TryReadNotice(ReadOnlySpan<byte> frame, out string guildName, out byte[] text)
    {
        guildName = string.Empty; text = [];
        if (!TryReadHeader(frame, NoticeLength, out byte tag) || tag != 0x38) return false;
        guildName = ReadName(frame.Slice(10, 9));
        text = ReadText(frame.Slice(19, NoticeTextCapacity));
        return guildName.Length > 0 && text.Length > 0;
    }

    private static byte[] NewFrame(int length, byte tag)
    {
        var frame = new byte[length];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), length);
        frame[5] = 0xF9; frame[6] = 0; frame[7] = tag; frame[8] = 0xE0;
        return frame;
    }

    private static bool TryReadHeader(ReadOnlySpan<byte> frame, int length, out byte tag)
    {
        tag = 0;
        if (frame.Length != length || frame[0] != 0x38 || frame[5] != 0xF9 || frame[6] != 0
            || frame[8] != 0xE0 || frame[9] != 0
            || BinaryPrimitives.ReadInt32LittleEndian(frame[1..5]) != length) return false;
        tag = frame[7];
        return true;
    }

    private static string ReadName(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        if (end < 0) end = bytes.Length;
        return Encoding.GetEncoding("GBK").GetString(bytes[..end]);
    }

    private static byte[] ReadText(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        if (end < 0) end = bytes.Length;
        return bytes[..end].ToArray();
    }

    private static void WriteName(Span<byte> destination, string name)
    {
        byte[] encoded = Encoding.GetEncoding("GBK").GetBytes(name);
        encoded.AsSpan(0, Math.Min(encoded.Length, destination.Length)).CopyTo(destination);
    }
}
