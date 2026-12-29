using System.Buffers.Binary;

namespace MuServer.EXDataServer;

/// <summary>
/// Golden vectors for the layouts indexed by docs/EXDataServer_现状总账_2026-10-25.md.
/// Every frame here is in inner space unless the name says "wire"; the friend
/// family reaches the GameServer only through WrapForGameServer, so the vectors
/// assert the tunnel shape too (a bare inner frame never enters the GameServer's
/// 0xE1 unwrapper and is silently mis-dispatched there).
/// </summary>
internal static class SelfTest
{
    public static void Run()
    {
        VerifyRegistration();
        VerifyChatRouteTunnel();
        VerifyFriendParsers();
        VerifyFriendResultFrames();
        VerifyChatRoomFrames();
        VerifyChatServerBridgePackets();
        VerifyChatServerAnswers();
        SelfTestOuterFamilies.Run();
        Console.WriteLine(
            "SELF-TEST PASSED: registration, E1 tunnel (C1/C2 both directions), friend 0x60/0x62/0x63/0x64/0x65 " +
            "parsers, 28B 0x63/0x64/0x65 answers, 26B 0x61 and 28B 0x62 pushes, 26B 0x66 request, 52B 0x66 result, " +
            "32B 0x74 request + 20B result, bare A0/A1 bridge frames, 0xA0/0xA2 answer parsing; outer families: " +
            "0x17/00+0x17/01 (14B handover answer, verdict@4), 0x70 record fields, 0x71 serial/name/token, " +
            "0xBF/00 12B + 0xBF/01 56B, 0x7C/00 216B (verdict@26) / 0x01 48B (@44) / 0x02 40B (@38) / " +
            "0x04 32B (@28) / 0x05 864B (@40) / 0x10 20B / 0x20 68+N*800 / 0x50 72B, the shop cache block model, " +
            "and the 0xA4 answers 0x00 12B / 0x01 768B (123B entries) / 0x03 68B / 0x04 220B / 0x05 44B / 0x06 16B / " +
            "0x07 20B / 0x11 216B / 0x12 148B / 0x13 20B / 0x15 68B / 0x16 48B / 0x17 12B / 0x18 44B.");
    }

    private static void VerifyRegistration()
    {
        byte[] packet = BuildRegistration(1, 55901, "GameServer", 20);
        Assert(ExProtocol.TryParseRegistration(packet, out ExProtocol.RegistrationRequest registration), "registration parse");
        Assert(registration.Id == 1 && registration.Port == 55901, "registration id/port");
        Assert(registration.Name == "GameServer" && registration.ServerCode == 20, "registration name/code");

        byte[] chatServer = BuildRegistration(2, 55980, "ChatServer", ExProtocol.ChatServerType);
        Assert(
            ExProtocol.TryParseRegistration(chatServer, out ExProtocol.RegistrationRequest type) && type.ServerCode == 0xFFFD,
            "registration type 0xFFFD marks the ChatServer");

        Assert(ExProtocol.BuildRegistrationAck() is [0xC1, 0x04, 0x00, 0x01], "registration ack C1 04 00 01");
    }

    private static void VerifyChatRouteTunnel()
    {
        // Inbound C1: inner head at wire[3]; inbound C2: inner head at wire[4] and wire[2]
        // is the low size byte - dispatching on wire[2] is what used to route mail frames
        // into random friend handlers.
        byte[] inner = BuildC1Inner(0xC1, 0, [0x62, 0x00, 0x11, 0x22]);
        Assert(ExProtocol.WrapForGameServer(inner) is [0xC1, 0x07, 0xE1, 0x62, 0x00, 0x11, 0x22], "C1 outbound wrap");
        Assert(
            ExProtocol.TryUnwrapChatRoute([0xC1, 0x07, 0xE1, 0x62, 0x00, 0x11, 0x22], out byte c1Head, out byte[] c1Back) &&
            c1Head == 0x62 && c1Back.AsSpan().SequenceEqual(inner.AsSpan()),
            "C1 unwrap round trip (size byte included)");

        // C2 inner frames put the head at [3] (two size bytes), so wrapping must move it to
        // wire[4] and the wire[2] byte becomes the low size byte.
        byte[] wide = [0xC2, 0x00, 0x06, 0x70, 0x01, 0x02];
        byte[] wideWire = ExProtocol.WrapForGameServer(wide);
        Assert(wideWire is [0xC2, 0x00, 0x07, 0xE1, 0x70, 0x01, 0x02], "C2 outbound wrap (head from inner[3])");
        Assert(
            ExProtocol.TryUnwrapChatRoute(wideWire, out byte c2Head, out byte[] c2Back) &&
            c2Head == 0x70 && c2Back.AsSpan().SequenceEqual(wide.AsSpan()),
            "C2 unwrap restores the frame byte for byte, head at [3]");

        Assert(!ExProtocol.TryUnwrapChatRoute([0xC3, 0x05, 0xE1, 0x62, 0x00], out _, out _), "C3 wrapper rejected (native ignores non-C1/C2)");
        Assert(ExProtocol.SubHeadOffset(0xC1) == 3 && ExProtocol.SubHeadOffset(0xC2) == 4, "sub-head offsets");
    }

    private static void VerifyFriendParsers()
    {
        // 0x60 member / 0x63 add / 0x65 delete share Number@4 + Name@6(10B) + FriendName@16(10B).
        byte[] add = BuildC1Inner(0xC1, 0, [0x63, 0x00, 0x07, 0x00], ("Alice", 6), ("Bob", 0x10));
        Assert(add.Length == 0x1A, "friend add inner is 26 bytes");
        ExProtocol.FriendChangeRequest change = ExProtocol.ParseFriendChange(add);
        Assert(change.Number == 7 && change.Name == "Alice" && change.FriendName == "Bob", "friend add fields");

        byte[] member = BuildC1Inner(0xC1, 0, [0x60, 0x00, 0x09, 0x00], ("Alice", 6));
        ExProtocol.MemberRequest parsed = ExProtocol.ParseMember(member);
        Assert(parsed.Number == 9 && parsed.Name == "Alice", "member request fields");

        // 0x62 inbound is name@6 + a single state byte at [16] - a different shape from the
        // outbound 0x62 push, where [16] starts the changer name.
        byte[] state = BuildC1Inner(0xC1, 18, [0x62, 0x00, 0x00, 0x00], ("Alice", 6));
        state[16] = 2;
        ExProtocol.FriendStateUpdate update = ExProtocol.ParseFriendStateUpdate(state);
        Assert(update.Name == "Alice" && update.State == 2, "0x62 inbound state byte at [16]");

        byte[] accept = BuildC1Inner(0xC1, 0, [0x64, 0x01, 0x07, 0x00], ("Alice", 6), ("Bob", 0x10));
        ExProtocol.WaitFriendAddAnswer accepted = ExProtocol.ParseWaitFriendAddAnswer(accept);
        Assert(accepted.Accept == 1 && accepted.Number == 7 && accepted.Name == "Alice" && accepted.FriendName == "Bob", "0x64 accept flag at [3]");

        byte[] refuse = (byte[])accept.Clone();
        refuse[3] = 0;
        Assert(ExProtocol.ParseWaitFriendAddAnswer(refuse).Accept == 0, "0x64 refuse flag reads back as 0");

        // A short frame still parses (the native handlers have no length gate; the earlier
        // >= 0x1A gate dropped frames the native server answers).
        byte[] truncated = [0xC1, 0x08, 0x63, 0x00, 0x05, 0x00, 0x41, 0x6C];
        Assert(ExProtocol.ParseFriendChange(truncated).Number == 5, "short inner frame still yields the in-range fields");
    }

    private static void VerifyFriendResultFrames()
    {
        byte[] result = ExProtocol.BuildFriendResult(0x63, 7, 1, "Alice", "Bob", ExProtocol.UnknownServerIndex);
        Assert(result.Length == 28 && result[0] == 0xC1 && result[1] == 28 && result[2] == 0x63, "28B friend answer header");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(result.AsSpan(4, 2)) == 7, "answer echoes Number@4");
        Assert(result[6] == 1, "answer Result@6");
        Assert(ExProtocol.ReadFixedString(result.AsSpan(7, 10)) == "Alice", "answer Name@7");
        Assert(ExProtocol.ReadFixedString(result.AsSpan(17, 10)) == "Bob", "answer FriendName@17");
        Assert(result[27] == 0xFF, "answer peer server index@27 = 0xFF when unknown (the GameServer maps it to -1)");
        byte[] known = ExProtocol.BuildFriendResult(0x63, 7, 1, "Alice", "Bob", 4);
        Assert(known[27] == 4, "answer [27] carries the peer server index when known");

        byte[] wire = ExProtocol.WrapForGameServer(result);
        Assert(wire.Length == 29 && wire[1] == 29 && wire[2] == 0xE1 && wire[3] == 0x63, "answer reaches the GameServer as C1 1D E1 63");

        byte[] push = ExProtocol.BuildFriendPush(11, "Bob", "Alice", 0xFF);
        Assert(push.Length == 28 && push[2] == 0x62, "28B 0x62 push");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(push.AsSpan(4, 2)) == 11, "push recipient Number@4");
        Assert(ExProtocol.ReadFixedString(push.AsSpan(6, 10)) == "Bob", "push recipient name@6");
        Assert(ExProtocol.ReadFixedString(push.AsSpan(0x10, 10)) == "Alice", "push changer name@16");
        Assert(push[26] == 0xFF, "push state byte@26 (0xFF = removed from list)");

        byte[] notify = ExProtocol.BuildWaitAddNotify(11, "Bob", "Alice");
        Assert(notify.Length == 26 && notify[2] == 0x61, "26B 0x61 wait-add notify");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(notify.AsSpan(4, 2)) == 11, "notify Number@4");
        Assert(ExProtocol.ReadFixedString(notify.AsSpan(6, 10)) == "Bob", "notify own name@6");
        Assert(ExProtocol.ReadFixedString(notify.AsSpan(0x10, 10)) == "Alice", "notify requester@16");
    }

    private static void VerifyChatRoomFrames()
    {
        // The rewritten GameServer (FriendProtocol.BuildFriendOption) emits a 26-byte inner
        // 0x66; the old >= 0x1E gate rejected every one of them.
        byte[] create = BuildC1Inner(0xC1, 0, [0x66, 0x00, 0x65, 0x00], ("Alice", 6), ("Bob", 0x10));
        Assert(create.Length == 26, "0x66 inner is 26 bytes");
        ExProtocol.ChatRoomCreateRequest parsed = ExProtocol.ParseChatRoomCreate(create);
        Assert(parsed.Number == 0x65 && parsed.Name == "Alice" && parsed.FriendName == "Bob", "0x66 Number@4 is the session slot");
        Assert(parsed.SelfIp is null && parsed.FriendIp is null, "native 26-byte 0x66 parses with no IP cells (nothing to authorize)");

        // This-stack extension (report #29 P0-1): trailing 16B IP cells self@26 / friend@42.
        byte[] extendedCreate = new byte[58];
        create.CopyTo(extendedCreate, 0);
        extendedCreate[1] = 58;
        ExProtocol.WriteFixedString(extendedCreate.AsSpan(26, 16), "192.0.2.10");
        ExProtocol.WriteFixedString(extendedCreate.AsSpan(42, 16), "192.0.2.20");
        ExProtocol.ChatRoomCreateRequest extended = ExProtocol.ParseChatRoomCreate(extendedCreate);
        Assert(
            extended.SelfIp?.ToString() == "192.0.2.10" && extended.FriendIp?.ToString() == "192.0.2.20",
            "58-byte 0x66 parses both trailing IP cells");
        byte[] selfOnly = new byte[42];
        create.CopyTo(selfOnly, 0);
        selfOnly[1] = 42;
        ExProtocol.WriteFixedString(selfOnly.AsSpan(26, 16), "192.0.2.10");
        ExProtocol.ChatRoomCreateRequest halfParsed = ExProtocol.ParseChatRoomCreate(selfOnly);
        Assert(halfParsed.SelfIp?.ToString() == "192.0.2.10" && halfParsed.FriendIp is null,
            "a zeroed/absent friend cell parses as null (that endpoint gets no 0x50)");

        byte[] result = ExProtocol.BuildChatRoomCreateResult(1, 0x65, "Alice", "Bob", "127.0.0.1", 7, 0x11223344, 0);
        Assert(result.Length == 52 && result[2] == 0x66 && result[3] == 1, "52B 0x66 result, Result@3=1");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(result.AsSpan(4, 2)) == 0x65, "result Number@4");
        Assert(ExProtocol.ReadFixedString(result.AsSpan(6, 10)) == "Alice", "result Name@6");
        Assert(ExProtocol.ReadFixedString(result.AsSpan(0x10, 10)) == "Bob", "result FriendName@16");
        Assert(ExProtocol.ReadFixedString(result.AsSpan(0x1A, 16)) == "127.0.0.1", "result ChatServerAddress@26..40 (15 bytes, filled only when Result=1)");
        Assert(result[0x29] == 0, "address field really ends at [40]; [41] stays zero (the native builder never writes it)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(result.AsSpan(0x2A, 2)) == 7, "result RoomNumber@0x2A");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(0x2C, 4)) == 0x11223344, "result Ticket@0x2C");
        Assert(result[0x30] == 0, "result Type@0x30");

        // Result != 1 must zero the whole tail even when the caller supplies values: passing
        // zeros here would prove nothing.
        byte[] noChatServer = ExProtocol.BuildChatRoomCreateResult(2, 0x65, "Alice", "Bob", "127.0.0.1", 9, 0x0BADF00D, 2);
        Assert(noChatServer[3] == 2, "Result=2 (no ChatServer registered) is written through");
        Assert(noChatServer[0x1A] == 0, "Result != 1 leaves the ChatServer address field zero");
        Assert(
            BinaryPrimitives.ReadUInt16LittleEndian(noChatServer.AsSpan(0x2A, 2)) == 0 &&
            BinaryPrimitives.ReadUInt32LittleEndian(noChatServer.AsSpan(0x2C, 4)) == 0 &&
            noChatServer[0x30] == 0,
            "Result != 1 leaves room / ticket / type zero");

        byte[] wire = ExProtocol.WrapForGameServer(result);
        Assert(wire.Length == 53 && wire[1] == 53 && wire[2] == 0xE1 && wire[3] == 0x66, "0x66 result reaches the GameServer as C1 35 E1 66");

        byte[] invite = BuildC1Inner(0xC1, 32, [0x74, 0x00, 0x65, 0x00], ("Alice", 6), ("Bob", 0x10));
        BinaryPrimitives.WriteUInt16LittleEndian(invite.AsSpan(0x1A, 2), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(invite.AsSpan(0x1C, 4), 0xAABBCCDD);
        Assert(invite.Length == 32, "0x74 inner is 32 bytes");
        ExProtocol.ChatRoomInvitationRequest invitation = ExProtocol.ParseChatRoomInvitation(invite);
        Assert(invitation.Number == 0x65 && invitation.RoomNumber == 7, "0x74 Number@4 and RoomNumber@0x1A");
        Assert(invitation.WindowGuid == 0xAABBCCDD, "0x74 WindowGuid@0x1C was being dropped");
        Assert(invitation.InvitedIp is null, "native 32-byte 0x74 parses with no invited IP cell");

        byte[] extendedInvite = new byte[48];
        invite.CopyTo(extendedInvite, 0);
        extendedInvite[1] = 48;
        ExProtocol.WriteFixedString(extendedInvite.AsSpan(32, 16), "192.0.2.20");
        ExProtocol.ChatRoomInvitationRequest extendedInvitation = ExProtocol.ParseChatRoomInvitation(extendedInvite);
        Assert(extendedInvitation.InvitedIp?.ToString() == "192.0.2.20" && extendedInvitation.RoomNumber == 7,
            "48-byte 0x74 parses the trailing invited IP cell without disturbing native fields");

        byte[] inviteResult = ExProtocol.BuildChatRoomInviteResult(1, 0x65, "Alice", 0xAABBCCDD);
        Assert(inviteResult.Length == 20 && inviteResult[2] == 0x74 && inviteResult[3] == 1, "20B 0x74 result");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(inviteResult.AsSpan(16, 4)) == 0xAABBCCDD, "0x74 result echoes WindowGuid@16");
        byte[] inviteWire = ExProtocol.WrapForGameServer(inviteResult);
        Assert(inviteWire.Length == 21 && inviteWire[2] == 0xE1 && inviteWire[3] == 0x74, "0x74 result wire C1 15 E1 74");
    }

    private static void VerifyChatServerBridgePackets()
    {
        // A0/A1 are bare inner frames - no 0xE1 wrapper (native sub_140023AA0 direct send).
        byte[] a0 = ExProtocol.BuildChatServerRoomCreate("Alice", "Bob", 0x65, 3, 0x66, 4);
        Assert(a0.Length == 32 && a0[0] == 0xC1 && a0[1] == 32 && a0[2] == 0xA0, "A0 header");
        Assert(ExProtocol.ReadFixedString(a0.AsSpan(3, 10)) == "Alice", "A0 name@3");
        Assert(ExProtocol.ReadFixedString(a0.AsSpan(13, 10)) == "Bob", "A0 friend@13");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(a0.AsSpan(24, 2)) == 0x65, "A0 name user number@24");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(a0.AsSpan(26, 2)) == 3, "A0 name EXDS connection index@26 (routing, not a server code)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(a0.AsSpan(28, 2)) == 0x66, "A0 friend user number@28");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(a0.AsSpan(30, 2)) == 4, "A0 friend EXDS connection index@30");
        Assert(a0[23] == 0, "A0[23] left zero (uninitialised in the native builder)");

        byte[] a1 = ExProtocol.BuildChatServerRoomInvite(7, "Bob", 0x66, 4, 1);
        Assert(a1.Length == 22 && a1[0] == 0xC1 && a1[1] == 22 && a1[2] == 0xA1, "A1 is 22 bytes like the native frame");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(a1.AsSpan(4, 2)) == 7, "A1 room@4");
        Assert(ExProtocol.ReadFixedString(a1.AsSpan(6, 10)) == "Bob", "A1 invited name@6");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(a1.AsSpan(16, 2)) == 0x66, "A1 invited user number@16");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(a1.AsSpan(18, 2)) == 4, "A1 invited connection index@18");
        Assert(a1[20] == 1, "A1 type is 1 (the native constant; 0x57 leaked into the client frame)");

        // 0x50 admission authorization (report #29 P0-1 producer): 35B bare C1 23 50, byte
        // layout as the ChatServer's TryParseIpAuthorization reads it (IP@3..18, source@19..34).
        byte[] authorize = ExProtocol.BuildChatServerIpAuthorization(System.Net.IPAddress.Parse("192.0.2.10"), "EXDS-A0");
        Assert(authorize.Length == 35 && authorize[0] == 0xC1 && authorize[1] == 0x23 && authorize[2] == 0x50, "0x50 is a bare 35-byte C1 23 50");
        Assert(ExProtocol.ReadFixedString(authorize.AsSpan(3, 16)) == "192.0.2.10", "0x50 IP@3..18 (NUL padded, 16B cell)");
        Assert(ExProtocol.ReadFixedString(authorize.AsSpan(19, 16)) == "EXDS-A0", "0x50 source label@19..34");
        Assert(authorize[34] == 0, "0x50 tail padding stays zero");
    }

    private static void VerifyChatServerAnswers()
    {
        byte[] answer = new byte[44];
        answer[0] = 0xC1;
        answer[1] = 44;
        answer[2] = 0xA0;
        answer[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(answer.AsSpan(4, 2), 7);
        ExProtocol.WriteFixedString(answer.AsSpan(6, 10), "Alice");
        ExProtocol.WriteFixedString(answer.AsSpan(16, 10), "Bob");
        BinaryPrimitives.WriteUInt16LittleEndian(answer.AsSpan(26, 2), 0x65);
        BinaryPrimitives.WriteUInt16LittleEndian(answer.AsSpan(28, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(answer.AsSpan(32, 4), 0x00100001);
        answer[40] = 1;

        // The ChatServer wraps its answer (sub_14000B740); EXDS unwraps then rebuilds.
        byte[] wrapped = ExProtocol.WrapForGameServer(answer);
        Assert(ExProtocol.TryUnwrapChatRoute(wrapped, out byte head, out byte[] inner) && head == 0xA0, "0xA0 answer arrives through the tunnel");
        ExProtocol.ChatRoomCreateAnswer parsed = ExProtocol.ParseChatRoomCreateAnswer(inner);
        Assert(parsed.Result == 1 && parsed.RoomNumber == 7, "0xA0 Result@3 / RoomNumber@4");
        Assert(parsed.Name == "Alice" && parsed.FriendName == "Bob", "0xA0 names at 6 / 16");
        Assert(parsed.Number == 0x65, "0xA0 user number@26 -> result frame Number@4");
        Assert(parsed.RouteIndex == 3, "0xA0 routing index@28 is the GameServer slot, not a name lookup");
        Assert(parsed.Ticket == 0x00100001 && parsed.Type == 1, "0xA0 Ticket@32 / Type@40");

        byte[] reinvite = new byte[120];
        reinvite[0] = 0xC1;
        reinvite[1] = 120;
        reinvite[2] = 0xA2;
        BinaryPrimitives.WriteUInt16LittleEndian(reinvite.AsSpan(4, 2), 7);
        ExProtocol.WriteFixedString(reinvite.AsSpan(6, 10), "Bob");
        BinaryPrimitives.WriteUInt32LittleEndian(reinvite.AsSpan(16, 4), 0x00100002);
        ExProtocol.ChatRoomReinvitation second = ExProtocol.ParseChatRoomReinvitation(reinvite);
        Assert(second.RoomNumber == 7 && second.Name == "Bob" && second.Ticket == 0x00100002, "0xA2 room/name/ticket");
    }

    private static byte[] BuildRegistration(byte id, ushort port, string name, ushort serverCode)
    {
        byte[] packet = new byte[0x3A];
        packet[0] = 0xC1;
        packet[1] = 0x3A;
        packet[2] = 0x00;
        packet[3] = id;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), port);
        ExProtocol.WriteFixedString(packet.AsSpan(6, ExProtocol.ServerNameLength), name);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x38, 2), serverCode);
        return packet;
    }

    /// <summary>Builds a C1-shaped inner frame ([C1][len][head][fields]). C2 frames put the
    /// head at [3] and use two size bytes, so they need their own literal (see the C2 vector).</summary>
    private static byte[] BuildC1Inner(
        byte header,
        int minimumLength,
        byte[] headAndFiller,
        params (string Value, int Offset)[] names)
    {
        int length = Math.Max(2 + headAndFiller.Length, minimumLength);
        foreach ((string _, int offset) in names)
        {
            length = Math.Max(length, offset + ExProtocol.FriendNameLength);
        }

        byte[] inner = new byte[length];
        inner[0] = header;
        inner[1] = (byte)length;
        headAndFiller.AsSpan().CopyTo(inner.AsSpan(2));
        foreach ((string value, int offset) in names)
        {
            ExProtocol.WriteFixedString(inner.AsSpan(offset, ExProtocol.FriendNameLength), value);
        }

        return inner;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }
        RegressionChecks.Passed();
    }
}
