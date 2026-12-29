using System.Buffers.Binary;

namespace MuServer.GameServer;

internal static class SelfTestNotices
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool condition, string why)
        { count++; if (!condition) throw new InvalidOperationException("notice: " + why); }
        // Literal bytes recovered from sub_1403EB490, NOT from the production builder.
        Check(GmCommandProtocol.BuildNoticeFrame("OK").AsSpan().SequenceEqual(new byte[]
            { 0xC1, 19, 0x0D, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)'O', (byte)'K', 0, 0, 0, 0 }),
            "native body@13 and three zero tail bytes");
        byte[] longText = GmCommandProtocol.BuildNoticeFrame(new string('a', 400));
        Check(longText.Length == 255 && longText[1] == 255 && longText[251] == 0,
            "C1 text cannot wrap the one-byte length");
        byte[] chinese = GmCommandProtocol.BuildNoticeFrame(new string('中', 400));
        Check(chinese.Length == 255 && chinese[251] == 0 && chinese[250] != 0,
            "GB2312 truncation preserves a complete character");
        Check(NoticeProtocol.EncodeText("a\0hidden", 50).AsSpan().SequenceEqual("a"u8), "NUL terminates text");
        Check(ChatProtocol.CanSendAt(1000, 0, 1000) && !ChatProtocol.CanSendAt(999, 0, 1000),
            "ChatWaitTime exact boundary");
        Check(ChatProtocol.CanSendAt(4, uint.MaxValue - 5, 10)
            && !ChatProtocol.CanSendAt(3, uint.MaxValue - 5, 10), "uint tick wrap");
        Check(ChatProtocol.CanSendAt(1, 1, 0), "zero wait disables gate");
        byte[] global = NoticeProtocol.BuildGlobalNotice(21, "HELLO");
        Check(global.Length == 164 && global[8] == 0x21 && global[10] == 21
            && global[25] == 'H' && BinaryPrimitives.ReadInt32LittleEndian(global.AsSpan(156)) == -1,
            "native literal notice identity/text/index");
        byte[] post = NoticeProtocol.BuildGlobalPost(2, 21, "World", "Hero", "hello", 0);
        Check(post.Length == 120 && post[8] == 0x20 && post[46] == 0 && post[47] == 1
            && post[10] == 2 && post[12] == 21 && post[48] == 'H' && post[59] == 'h', "native group and server are distinct");

        // ★ 2026-11-03 R205：120B 0x20/0x00 按 `sub_14034D700` 逐指令重解后的**窗宽**钉死 ——
        //   名字 11B@[0x30]、文本 60B@[0x3B]、服名 32B@[0x0E]、[0x2F] = 第 5 实参。
        //   旧实现写 10B/55B/31B 且把 [0x2F] 钉成常量 1；本组断言让任何回退当场红。
        byte[] wide = NoticeProtocol.BuildGlobalPost(
            2, 21, new string('S', 40), new string('N', 20), new string('T', 80), 0, trailing: 0);
        Check(wide[46] == 0 && wide[47] == 0, "0x2F is the fifth argument, not a constant");
        Check(wide[14] == 'S' && wide[45] == 'S',
            "server name window is 32B at 0x0E..0x2D");
        byte[] shortName = NoticeProtocol.BuildGlobalPost(2, 21, "Srv", "Hero", "x", 0);
        Check(shortName[14] == 'S' && shortName[16] == 'v' && shortName[17] == 0 && shortName[46] == 0,
            "short server name NUL-terminates before 0x2E");
        Check(wide[48] == 'N' && wide[58] == 'N',
            "sender window is 11B at 0x30..0x3A");
        Check(shortName[48] == 'H' && shortName[51] == 'o' && shortName[52] == 0,
            "short sender NUL-terminates before 0x3B");
        Check(wide[59] == 'T' && wide[118] == 'T',
            "text window is 60B at 0x3B..0x76");
        Check(shortName[59] == 'x' && shortName[60] == 0,
            "short text NUL-terminates before 0x77");
        // DS 中继只回显 [10..114] ⇒ 文本前 56B 必然在回显窗内（末 4B 由 DS 侧取证，见联动台账）。
        Check(wide.AsSpan(59, 114 - 59 + 1).ToArray().All(b => b == (byte)'T'),
            "text prefix 56B survives the DS echo window [10..114]");
        return count;
    }
}
