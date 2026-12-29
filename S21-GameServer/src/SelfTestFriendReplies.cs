using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

internal static class SelfTestFriendReplies
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("friend-replies: " + message);
            }
        }

        const ushort slot = 0x1234;
        const string self = "SELF";

        byte[] notify = MakeC1(26, 0x61, slot, self, 6);
        WriteName(notify, 16, "REQUESTER");
        Check(FriendReplyProtocol.TryParse(notify, slot, self, out FriendReply parsed)
            && parsed.Kind == FriendReplyKind.WaitAddNotify
            && parsed.ClientFrames.Count == 1
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(Frame(0xC1, 13, 0x3A, "REQUESTER")),
            "0x61 requester notification becomes the native 13-byte client frame");

        byte[] push = MakeC1(28, 0x62, slot, self, 6);
        WriteName(push, 16, "FRIEND");
        push[26] = 0x21;
        Check(FriendReplyProtocol.TryParse(push, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.FriendStatePush
            && parsed.StateAction?.State == 13
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(Frame(0xC1, 14, 0x33, "FRIEND", 13)),
            "0x62 retains friend-state action and applies the native modulo-20 server mapping");
        push[26] = 0xFF;
        Check(FriendReplyProtocol.TryParse(push, slot, self, out parsed)
            && parsed.StateAction?.State == 0xFF
            && parsed.ClientFrames[0][13] == 0xFF,
            "0x62 keeps native sentinel values above 0xFC");

        foreach ((byte head, FriendReplyKind kind) in new[]
        {
            ((byte)0x63, FriendReplyKind.FriendAddResult),
            ((byte)0x64, FriendReplyKind.WaitAddResult),
        })
        {
            byte[] result = MakeC1(28, head, slot, self, 7);
            result[6] = 2;
            WriteName(result, 17, "PEER");
            result[27] = 0x23;
            byte[] expected = Convert.FromHexString("C10F4A02504545520000000000000F");
            Check(FriendReplyProtocol.TryParse(result, slot, self, out parsed)
                && parsed.Kind == kind
                && parsed.ClientFrames[0].AsSpan().SequenceEqual(expected),
                $"0x{head:X2} rebuilds 0x4A result and normalizes peer server index");
        }

        foreach ((byte head, byte expectedFd, byte expectedFe, byte expectedFf) in new[]
        {
            ((byte)0x63, (byte)0xFD, (byte)0x0E, (byte)0xFF),
            ((byte)0x64, (byte)0x0D, (byte)0x0E, (byte)0xFF),
        })
        {
            byte[] result = MakeC1(28, head, slot, self, 7);
            result[6] = 2;
            WriteName(result, 17, "PEER");
            foreach ((byte source, byte expectedIndex) in new[]
            {
                ((byte)0xFD, expectedFd), ((byte)0xFE, expectedFe), ((byte)0xFF, expectedFf),
            })
            {
                result[27] = source;
                Check(FriendReplyProtocol.TryParse(result, slot, self, out parsed)
                    && parsed.ClientFrames[0][14] == expectedIndex,
                    $"0x{head:X2} server index 0x{source:X2} maps to 0x{expectedIndex:X2}");
            }
        }

        byte[] delete = MakeC1(28, 0x65, slot, self, 7);
        delete[6] = 1;
        WriteName(delete, 17, "PEER");
        byte[] expectedDelete = Convert.FromHexString("C10E810150454552000000000000");
        Check(FriendReplyProtocol.TryParse(delete, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.FriendDeleteResult
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(expectedDelete),
            "0x65 rebuilds delete-result client frame");

        byte[] room = MakeC1(52, 0x66, slot, self, 6);
        room[3] = 1;
        WriteName(room, 16, "PEER");
        Encoding.ASCII.GetBytes("10.20.30.40".AsSpan(), room.AsSpan(26, 15));
        BinaryPrimitives.WriteUInt16LittleEndian(room.AsSpan(42, 2), 0x3412);
        BinaryPrimitives.WriteUInt32LittleEndian(room.AsSpan(44, 4), 0x78563412);
        room[48] = 2;
        byte[] expectedRoom = Convert.FromHexString(
            "C32483" +
            "31302E32302E33302E343000000000" +
            "12341234567802" +
            "5045455200000000000001");
        Check(FriendReplyProtocol.TryParse(room, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.ChatRoomCreateResult
            && parsed.ChatRoom is { Result: 1, FriendName: "PEER", ChatServerAddress: "10.20.30.40", RoomNumber: 0x3412, Ticket: 0x78563412, Type: 2 }
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(expectedRoom),
            "0x66 is rebuilt into the 36-byte C3 client frame with chat context exposed");

        byte[] invite = MakeC1(20, 0x74, slot, self, 6);
        invite[3] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(invite.AsSpan(16, 4), 0x78563412);
        Check(FriendReplyProtocol.TryParse(invite, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.ChatRoomInviteResult
            && parsed.WindowGuid == 0x78563412
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(new byte[] { 0xC1, 8, 0xF7, 1, 0x12, 0x34, 0x56, 0x78 }),
            "0x74 keeps result and WindowGuid in the native 8-byte client frame");

        // ---- roster (0x60) and the mail quartet (sub_14020B880 cases '`'/'p'/'q'/'r'/'s') ----
        byte[] roster = MakeC2(20 + 11 * 2, 0x60, slot, self, 6);
        roster[16] = 2;
        roster[17] = 7;   // MemoTotal
        roster[18] = 0x17;
        WriteName(roster, 20, "AAA");
        roster[30] = 0x03;
        WriteName(roster, 31, "BBB");
        roster[41] = 0xFF;
        byte[] expectedRoster = Convert.FromHexString(
            "C2001DD3073202" +
            "4141410000000000000003" +
            "42424200000000000000FF");
        Check(FriendReplyProtocol.TryParse(roster, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.FriendListResult
            && parsed.Roster is { FriendServerOnline: false, ServerChannel: 0x17 }
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(expectedRoster),
            "0x60 roster becomes the C2 .. D3 client list (MailTotal@4, 0x32@5, count@6, raw 11B entries)");

        byte[] emptyRoster = MakeC2(20, 0x60, slot, self, 6);
        emptyRoster[16] = 0;
        emptyRoster[17] = 0;
        emptyRoster[18] = 0xFF;
        Check(FriendReplyProtocol.TryParse(emptyRoster, slot, self, out parsed)
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(Convert.FromHexString("C20007D3003200"))
            && parsed.Roster is { FriendServerOnline: false, ServerChannel: -1 },
            "empty 0x60 roster emits the seven-byte C2 D3 header and maps server FF to channel -1");

        byte[] fiftyRoster = MakeC2(20 + 11 * 50, 0x60, slot, self, 6);
        fiftyRoster[16] = 50;
        fiftyRoster[17] = 9;
        fiftyRoster[18] = 0xFE;
        byte[] fiftyExpected = new byte[7 + 11 * 50];
        fiftyExpected[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(fiftyExpected.AsSpan(1, 2), (ushort)fiftyExpected.Length);
        fiftyExpected[3] = 0xD3;
        fiftyExpected[4] = 9;
        fiftyExpected[5] = 0x32;
        fiftyExpected[6] = 50;
        for (int i = 0; i < 11 * 50; i++)
        {
            byte entryByte = (byte)(i * 13 + 5);
            fiftyRoster[20 + i] = entryByte;
            fiftyExpected[7 + i] = entryByte;
        }

        Check(FriendReplyProtocol.TryParse(fiftyRoster, slot, self, out parsed)
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(fiftyExpected)
            && parsed.Roster is { FriendServerOnline: false, ServerChannel: 0xFE },
            "50-entry roster preserves all 11-byte rows and the unsigned server channel");

        byte[] mailAnswer = MakeC1(24, 0x70, slot, self, 6);
        mailAnswer[16] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(mailAnswer.AsSpan(20, 4), 0x78563412);
        Check(FriendReplyProtocol.TryParse(mailAnswer, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.MailSendResult
            && parsed.MailSend is { Result: 1, Guid: 0x78563412 }
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(new byte[] { 0xC1, 8, 0x41, 1, 0x12, 0x34, 0x56, 0x78 }),
            "0x70 mail-send answer becomes C1 08 41 with result and guid");

        byte[] webzenAnswer = (byte[])mailAnswer.Clone();
        Encoding.ASCII.GetBytes("webzen\0".AsSpan(), webzenAnswer.AsSpan(6, 7));
        Check(FriendReplyProtocol.TryParse(webzenAnswer, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.MailSendResult
            && parsed.ClientFrames.Count == 0,
            "0x70 with the webzen\\0 magic forwards no client frame (JoinServer mail result is log-only)");

        byte[] mailPush = MakeC2(92, 0x71, slot, self, 18);
        BinaryPrimitives.WriteUInt16LittleEndian(mailPush.AsSpan(6, 2), 0x0B);
        WriteName(mailPush, 8, "SENDER");
        Encoding.ASCII.GetBytes("2026-10-24 01:02:03".AsSpan(), mailPush.AsSpan(28, 19));
        Encoding.ASCII.GetBytes("subject text".AsSpan(), mailPush.AsSpan(58, 12));
        mailPush[90] = 3;
        byte[] expectedPush = new byte[80];
        expectedPush[0] = 0xC3;
        expectedPush[1] = 80;
        expectedPush[2] = 0xC4;
        BinaryPrimitives.WriteUInt16LittleEndian(expectedPush.AsSpan(4, 2), 0x0B);
        WriteName(expectedPush, 6, "SENDER");
        mailPush.AsSpan(28, 62).CopyTo(expectedPush.AsSpan(16, 62));
        expectedPush[78] = 3;
        Check(FriendReplyProtocol.TryParse(mailPush, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.MailListPush
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(expectedPush),
            "0x71 push becomes the 80-byte C3 50 C4 mail row (wDate/Subject blocks relocated)");

        const string readBody = "hello body";
        byte[] mailRead = MakeC2(42 + readBody.Length, 0x72, slot, self, 6);
        BinaryPrimitives.WriteUInt16LittleEndian(mailRead.AsSpan(16, 2), 0x0B);
        BinaryPrimitives.WriteUInt16LittleEndian(mailRead.AsSpan(18, 2), (ushort)readBody.Length);
        for (int i = 0; i < 20; i++)
        {
            mailRead[20 + i] = (byte)(i + 1);
        }

        mailRead[40] = 1;
        mailRead[41] = 2;
        Encoding.ASCII.GetBytes(readBody.AsSpan(), mailRead.AsSpan(42));
        byte[] expectedRead = new byte[30 + readBody.Length];
        expectedRead[0] = 0xC4;
        BinaryPrimitives.WriteUInt16BigEndian(expectedRead.AsSpan(1, 2), (ushort)expectedRead.Length);
        expectedRead[3] = 0xEC;
        BinaryPrimitives.WriteUInt16LittleEndian(expectedRead.AsSpan(4, 2), 0x0B);
        BinaryPrimitives.WriteUInt16LittleEndian(expectedRead.AsSpan(6, 2), (ushort)readBody.Length);
        mailRead.AsSpan(20, 20).CopyTo(expectedRead.AsSpan(8, 20));
        expectedRead[28] = 1;
        expectedRead[29] = 2;
        Encoding.ASCII.GetBytes(readBody.AsSpan(), expectedRead.AsSpan(30));
        Check(FriendReplyProtocol.TryParse(mailRead, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.MailReadResult
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(expectedRead),
            "0x72 read answer becomes the C4 .. EC frame (Photo/Dir/Act/body relocated)");

        byte[] mailErase = MakeC1(18, 0x73, slot, self, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(mailErase.AsSpan(4, 2), 0x0B);   // MemoIndex@4
        BinaryPrimitives.WriteUInt16LittleEndian(mailErase.AsSpan(6, 2), slot);   // session@6 (routing)
        mailErase[3] = 1;
        Check(FriendReplyProtocol.TryParse(mailErase, slot, self, out parsed)
            && parsed.Kind == FriendReplyKind.MailEraseResult
            && parsed.ClientFrames[0].AsSpan().SequenceEqual(new byte[] { 0xC1, 6, 0xA2, 1, 0x0B, 0x00 }),
            "0x73 erase answer becomes C1 06 A2 and routes by the echoed session@6");

        Check(!FriendReplyProtocol.TryParse(notify, (ushort)(slot + 1), self, out _),
            "wrong routed session slot is rejected");
        Check(!FriendReplyProtocol.TryParse(notify, 26000, self, out _),
            "out-of-domain expected session slot is rejected by the parser");
        Check(!FriendReplyProtocol.TryParse(notify, slot, "OTHER", out _),
            "wrong fixed-width self name is rejected");
        Check(!FriendReplyProtocol.TryParse(notify, slot, string.Empty, out _),
            "empty expected self name is rejected by the parser");
        byte[] badLength = (byte[])notify.Clone();
        badLength[1]--;
        Check(!FriendReplyProtocol.TryParse(badLength, slot, self, out _),
            "declared/actual C1 frame length mismatch is rejected");
        Check(!FriendReplyProtocol.TryParse(notify.AsSpan(0, notify.Length - 1), slot, self, out _),
            "truncated known reply is rejected");
        byte[] shortRoster = MakeC2(20, 0x60, slot, self, 6);
        shortRoster[16] = 1; // declares one entry, carries none
        byte[] overCountRoster = MakeC2(20 + 11 * 51, 0x60, slot, self, 6);
        overCountRoster[16] = 51;
        byte[] badRosterLength = (byte[])emptyRoster.Clone();
        badRosterLength[2]--;
        Check(!FriendReplyProtocol.TryParse(MakeC1(16, 0x71, slot, self, 6), slot, self, out _)
            && !FriendReplyProtocol.TryParse(MakeC1(18, 0x60, slot, self, 6), slot, self, out _)
            && !FriendReplyProtocol.TryParse(shortRoster, slot, self, out _)
            && !FriendReplyProtocol.TryParse(overCountRoster, slot, self, out _)
            && !FriendReplyProtocol.TryParse(badRosterLength, slot, self, out _)
            && !FriendReplyProtocol.TryParse(MakeC1(24, 0x70, slot, self, 6).AsSpan(0, 20), slot, self, out _),
            "wrong-width, malformed count, or wrong-length roster/mail frames are rejected");
        byte[] c2 = new byte[] { 0xC2, 0, 8, 0x61, 0, 0, 0, 0 };
        Check(!FriendReplyProtocol.TryParse(c2, slot, self, out _),
            "a C2-wrapped 0x61 is rejected without endian guesswork");
        Check(!FriendReplyProtocol.TryParse(new byte[] { 0xC2, 0, 3 }, slot, self, out _),
            "three-byte C2 frame is rejected before reading the inner head");

        return checks;
    }

    private static byte[] MakeC1(int length, byte head, ushort slot, string self, int nameOffset)
    {
        byte[] frame = new byte[length];
        frame[0] = 0xC1;
        frame[1] = checked((byte)length);
        frame[2] = head;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), slot);
        WriteName(frame, nameOffset, self);
        return frame;
    }

    private static byte[] MakeC2(int length, byte head, ushort slot, string self, int nameOffset)
    {
        byte[] frame = new byte[length];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), checked((ushort)length));
        frame[3] = head;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), slot);
        WriteName(frame, nameOffset, self);
        return frame;
    }

    private static byte[] Frame(byte header, byte length, byte head, string? name, byte extra = 0)
    {
        var frame = new byte[length];
        frame[0] = header;
        frame[1] = length;
        frame[2] = head;
        if (name is not null)
        {
            WriteName(frame, 3, name);
        }

        if (extra != 0)
        {
            frame[^1] = extra;
        }

        return frame;
    }

    private static void WriteName(Span<byte> destination, int offset, string name)
    {
        Span<byte> target = destination.Slice(offset, 10);
        target.Clear();
        Encoding.ASCII.GetBytes(name.AsSpan(), target);
    }
}
