using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>Native 14041B9E0 → DS 72/00 → GS 14034CB20/14034CD10 → 14041F720.</summary>
internal static class WhisperProtocol
{
    internal const int MaxTextBytes = 59;

    internal static bool TryRead(ReadOnlySpan<byte> frame, out string target, out byte[] text)
    {
        target = string.Empty; text = [];
        if (frame.Length is < 14 or > 73 || frame[0] != 0xC1
            || frame[1] != frame.Length || frame[2] != 2) return false;
        target = GameProtocol.ReadFixedString(frame.Slice(3, 10));
        var bytes = frame.Slice(13, Math.Min(MaxTextBytes, frame.Length - 13));
        int end = bytes.IndexOf((byte)0);
        if (end >= 0) bytes = bytes[..end];
        text = bytes.ToArray();
        return target.Length != 0 && text.Length != 0;
    }

    internal static byte[] BuildClient(string sender, ReadOnlySpan<byte> text)
    {
        int size = Math.Min(MaxTextBytes, text.Length);
        var frame = new byte[14 + size];
        frame[0] = 0xC1; frame[1] = (byte)frame.Length; frame[2] = 2;
        GameProtocol.WriteFixedString(frame.AsSpan(3, 10), sender);
        text[..size].CopyTo(frame.AsSpan(13));
        return frame;
    }

    internal static byte[] BuildDirectory(ClientSession session, bool online)
    {
        byte[] frame = Identity(session, online ? (byte)0x70 : (byte)0x71, online ? 44 : 34);
        GameProtocol.WriteFixedString(frame.AsSpan(online ? 32 : 23, 11), session.CharacterName ?? "");
        return frame;
    }

    internal static byte[] BuildQuery(ClientSession session, string target, ReadOnlySpan<byte> text)
    {
        byte[] frame = Identity(session, 0x72, 120);
        GameProtocol.WriteFixedString(frame.AsSpan(32, 11), session.CharacterName ?? "");
        GameProtocol.WriteFixedString(frame.AsSpan(43, 11), target);
        text[..Math.Min(MaxTextBytes, text.Length)].CopyTo(frame.AsSpan(54));
        return frame;
    }

    private static byte[] Identity(ClientSession session, byte head, int length)
    {
        byte[] frame = GameProtocol.BuildDevsFrame(head, 0, new byte[length - GameProtocol.DevsHeaderLength]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), checked((ushort)session.Id));
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), session.AccountId ?? "");
        if (length >= 32) BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24), session.SessionToken);
        return frame;
    }
}
