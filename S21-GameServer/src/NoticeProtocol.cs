using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

internal static class NoticeProtocol
{
    static NoticeProtocol()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        TextEncoding = Encoding.GetEncoding(936);
    }
    internal static readonly Encoding TextEncoding;

    internal static byte[] EncodeText(string text, int maxBytes)
    {
        int nul = text.IndexOf('\0');
        if (nul >= 0) text = text[..nul];
        var buffer = new byte[maxBytes];
        TextEncoding.GetEncoder().Convert(text.AsSpan(), buffer, true, out _, out int used, out _);
        return buffer[..used];
    }

    // sub_140319C30 case22; text@25, index=-1 means a literal notice.
    internal static byte[] BuildGlobalNotice(ushort server, string text)
    {
        byte[] frame = Envelope(0x21, 164);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), server);
        EncodeText(text, 127).CopyTo(frame, 25);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(156), -1);
        return frame;
    }

    // sub_14034D700. All fields are supplied by the host, never by a CG payload.
    //
    // ★ 2026-11-03 R205 逐指令重解（`0x14034D700` 全文 33 条，帧基 = [rsp+0x20]）：
    //   [0x20]=0x38 · [0x21]=0x78(dword) · [0x25]=0xF9 · [0x26]=0x00200000(dword ⇒ [6]=sub=0/[8]=head=0x20)
    //   [0x2A]=cx(arg1 低16) · [0x2C]=word[0x1444D4260](服码) · [0x2E..0x3D]=两段 16B 服名 · [0x4E]=dl(arg2)
    //   [0x4F]=byte[rsp+0xd0]（= 第 5 实参 a5，**不是常量**）· [0x50]=8B[r8] + [0x57]=4B[r8+7] ⇒ 名字 11B@0x30
    //   [0x5B]/[0x6B]/[0x7B]/[0x87] = [r9]/[r9+0x10]/[r9+0x20]/[r9+0x2c] 四段 16B（含重叠）⇒ 文本 60B@0x3B
    //   收尾 call 0x1404CA2E0(..., frame, 0x78)。
    // ⇒ 名字 11B、文本 60B、服名 32B、[0x2F] = 形参。旧实现写 10B/55B/31B 且把 [0x2F] 钉成 1，
    //   与**本文件自己的入站读器**（`TryHandleAnnouncementReply`：名字 `[48..58]` 11B、文本 `[59..118]` 60B）
    //   以及 R8 §20.1 的定案都不一致 —— 那是真字节缺陷，本轮按一手反汇编订正。
    internal static byte[] BuildGlobalPost(
        ushort group, ushort serverCode, string serverName, string sender, string text, byte mode,
        byte trailing = 1)
    {
        byte[] frame = Envelope(0x20, 120);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), group);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(12), serverCode);
        EncodeText(serverName, 32).CopyTo(frame, 14);   // [0x0E..0x2D] 两段 16B
        frame[46] = mode;                               // [0x2E] = arg2 低字节
        frame[47] = trailing;                           // [0x2F] = 第 5 实参（反外挂处置支传 0）
        EncodeText(sender, 11).CopyTo(frame, 48);       // [0x30..0x3A] 名字 11B
        EncodeText(text, 60).CopyTo(frame, 59);         // [0x3B..0x76] 文本 60B
        return frame;
    }

    private static byte[] Envelope(byte head, int length)
    {
        byte[] frame = new byte[length];
        frame[0] = 0x38; frame[5] = 0xF9; frame[8] = head;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1), length);
        return frame;
    }

    internal static byte[] BuildPostDisplay(string text)
    {
        var frame = new byte[248];
        // Literal native sub_1404216A0 header, independent of the ordinary chat frame.
        BinaryPrimitives.WriteInt32LittleEndian(frame, -459212607);
        EncodeText(text, 239).CopyTo(frame, 4);
        return frame;
    }

    internal static string ReadText(ReadOnlySpan<byte> text)
    {
        int nul = text.IndexOf((byte)0);
        return TextEncoding.GetString(nul < 0 ? text : text[..nul]);
    }
}
