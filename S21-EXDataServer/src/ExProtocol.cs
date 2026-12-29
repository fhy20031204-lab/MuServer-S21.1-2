using System.Buffers.Binary;
using System.Text;

namespace MuServer.EXDataServer;

/// <summary>
/// Wire layouts of the native EXDataServer, byte-for-byte from the IDA forensics
/// evidence summarized in docs/EXDataServer_现状总账_2026-10-25.md.
///
/// Two frame spaces exist and every offset below is in <b>inner</b> space:
///   inner = [hdr][size][head][fields..]   - what the native handlers read
///   wire  = the bytes on the socket; the friend family rides a 0xE1 tunnel
///           (native sub_140005CD0 in / sub_140005BF0 out), so wire = inner with
///           0xE1 inserted before the head and the length bumped by one.
/// EXDS -> ChatServer (A0/A1) and ChatServer -> EXDS registration are bare frames.
///
/// Main dispatcher sub_140003FC0: 0x00 registration (ack C1 04 00 01; the u16 at
/// inner[0x38] is the server type - 0xFFFD marks the ChatServer), 0xE1 = friend
/// family tunnel. The native server also has real handlers behind the outer
/// 0x17/0x70/0x71/0x72/0x7C/0xA4/0xBF heads and ALL of them are implemented here
/// (ExProtocol.Extra.cs / .Shop.cs / .Party.cs): 43 addressable leaves = 42 handlers
/// plus the outer 0x71 case, 0 logged-only, 0 falling into a default branch.
/// Friend dispatcher sub_140005DB0: 0x60, 0x62..0x66, 0x70..0x74, 0xA0, 0xA2
/// (no 0x61 and no 0x67 inbound - 0x61 is pure outbound). The mail quartet
/// 0x70..0x73 is implemented (复查卷 2026-10-24: sub_1400075A0 / 7170 / 7230 / 6F70).
///
/// The native friend handlers read their fields with <b>no length check at all</b>
/// (取证-A §0.5); a short frame reads stack garbage there, so the parsers below
/// clamp out-of-range reads to zero instead of rejecting the frame - rejecting
/// would drop a request the native server answers.
/// </summary>
internal static partial class ExProtocol
{
    public const int ServerNameLength = 50;

    /// <summary>Native friend-family name fields are 10 bytes, not the 11 of older seasons.</summary>
    public const int FriendNameLength = 10;

    /// <summary>Registration u16@0x38 value that marks the connecting server as the ChatServer.</summary>
    public const ushort ChatServerType = 0xFFFD;

    // ---- GameServer / ChatServer -> EXDataServer registration (head 0x00) ----
    public readonly record struct RegistrationRequest(byte Id, ushort Port, string Name, ushort ServerCode, byte Code60);

    public static bool TryParseRegistration(ReadOnlySpan<byte> packet, out RegistrationRequest registration)
    {
        registration = default;
        if (packet.Length < 0x3A || packet[0] != 0xC1 || packet[2] != 0x00)
        {
            return false;
        }

        // [60] -> record+0x6E (复查卷 A §2.1): the ONLY registration byte with live
        // readers - the list frame's [18] (0xC8 override) and 7AD0's PMATCHING 200.
        // [4..5]/[58..59] land in record fields nothing ever reads, so they stay unread.
        registration = new RegistrationRequest(
            packet[3],
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, ServerNameLength)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(0x38, 2)),
            packet.Length > 60 ? packet[60] : (byte)0);
        return true;
    }

    /// <summary>Registration ack: the native case 0 returns the immediate 0x010004C1.</summary>
    public static byte[] BuildRegistrationAck() => [0xC1, 0x04, 0x00, 0x01];

    // ---- 0xE1 tunnel ----

    /// <summary>
    /// Inbound unwrap (native sub_140005CD0): C1 carries the inner head at [3] and the
    /// payload from [4], C2 at [4] / [5]. The inner head is returned because the rebuilt
    /// frame's [2] is the low size byte on C2 frames - dispatching on it (the old shape of
    /// this call) routed mail frames into random friend handlers.
    /// </summary>
    public static bool TryUnwrapChatRoute(ReadOnlySpan<byte> wire, out byte innerHead, out byte[] inner)
    {
        innerHead = 0;
        inner = [];
        bool wide = wire.Length > 0 && wire[0] == 0xC2;
        if (wire.Length < (wide ? 5 : 4) || (!wide && (wire.Length == 0 || wire[0] != 0xC1)))
        {
            return false;
        }

        if (!wide)
        {
            innerHead = wire[3];
            inner = new byte[wire.Length - 1];
            inner[0] = wire[0];
            inner[1] = (byte)(wire.Length - 1);
            inner[2] = innerHead;
            wire[4..].CopyTo(inner.AsSpan(3));
            return true;
        }

        innerHead = wire[4];
        int size = wire.Length - 1;
        inner = new byte[size];
        inner[0] = wire[0];
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(1, 2), (ushort)size);
        inner[3] = innerHead;
        wire[5..].CopyTo(inner.AsSpan(4));
        return true;
    }

    /// <summary>
    /// Outbound wrap (native sub_140005BF0): inserts 0xE1 before the head and sends
    /// length+1. Every frame this server pushes to a GameServer over the friend family
    /// must pass through here, or the GameServer's tunnel unwrapper never runs.
    /// </summary>
    public static byte[] WrapForGameServer(ReadOnlySpan<byte> inner)
    {
        int wireLength = inner.Length + 1;
        if (inner[0] == 0xC2)
        {
            byte[] wire = new byte[wireLength];
            wire[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(wire.AsSpan(1, 2), (ushort)wireLength);
            wire[3] = 0xE1;
            wire[4] = inner[3];
            inner[4..].CopyTo(wire.AsSpan(5));
            return wire;
        }

        byte[] ack = new byte[wireLength];
        ack[0] = 0xC1;
        ack[1] = (byte)wireLength;
        ack[2] = 0xE1;
        ack[3] = inner[2];
        inner[3..].CopyTo(ack.AsSpan(4));
        return ack;
    }

    // ---- Friend family inbound frames (inner space) ----

    /// <summary>0x60 ConnectMember: Number@4, Name@6(10B). Native handler also loads the friend list.</summary>
    public readonly record struct MemberRequest(ushort Number, string Name);

    public static MemberRequest ParseMember(ReadOnlySpan<byte> inner) =>
        new(ReadU16(inner, 4), ReadName(inner, 6));

    /// <summary>
    /// 0x62 inbound is NOT the mirror of the 0x62 push: it carries one name and a state
    /// byte at [16], which is the first byte of the changer name on the outbound shape
    /// (取证-A §4.1). Direction-specific parsing, keep them apart.
    /// </summary>
    public readonly record struct FriendStateUpdate(string Name, byte State);

    public static FriendStateUpdate ParseFriendStateUpdate(ReadOnlySpan<byte> inner) =>
        new(ReadName(inner, 6), inner.Length > 16 ? inner[16] : (byte)0);

    /// <summary>0x63 friend add / 0x65 friend delete share this shape: Number@4, Name@6, FriendName@16.</summary>
    public readonly record struct FriendChangeRequest(ushort Number, string Name, string FriendName);

    public static FriendChangeRequest ParseFriendChange(ReadOnlySpan<byte> inner) =>
        new(ReadU16(inner, 4), ReadName(inner, 6), ReadName(inner, 0x10));

    /// <summary>0x64 wait-add answer: [3] is the accept flag (0 = refuse, and the native handler then sends no frame at all).</summary>
    public readonly record struct WaitFriendAddAnswer(byte Accept, ushort Number, string Name, string FriendName);

    public static WaitFriendAddAnswer ParseWaitFriendAddAnswer(ReadOnlySpan<byte> inner) =>
        new(inner.Length > 3 ? inner[3] : (byte)0, ReadU16(inner, 4), ReadName(inner, 6), ReadName(inner, 0x10));

    /// <summary>
    /// 0x66 chat room create: Number@4, Name@6, FriendName@16. The native frame ends at [25];
    /// there is no field at 0x1A/0x1C. ★ This-stack extension: the GameServer may append two
    /// 16-byte IP cells (SelfIp@26, FriendIp@42) so this server can issue 0x50 admission
    /// authorizations to the ChatServer before the A0 (native stack has no 0x50 producer at
    /// all - report #29 P0-1); absent cells parse as null and nothing is sent.
    /// </summary>
    public readonly record struct ChatRoomCreateRequest(
        ushort Number,
        string Name,
        string FriendName,
        System.Net.IPAddress? SelfIp,
        System.Net.IPAddress? FriendIp);

    public static ChatRoomCreateRequest ParseChatRoomCreate(ReadOnlySpan<byte> inner) =>
        new(ReadU16(inner, 4), ReadName(inner, 6), ReadName(inner, 0x10), ReadIpCell(inner, 26), ReadIpCell(inner, 42));

    /// <summary>
    /// 0x74 invitation: Number@4, Name@6, FriendName@16, RoomNumber@0x1A, WindowGuid@0x1C
    /// (native frame ends at [31]). ★ This-stack extension: InvitedIp@32 (16B cell), same
    /// purpose as <see cref="ChatRoomCreateRequest.SelfIp"/>.
    /// </summary>
    public readonly record struct ChatRoomInvitationRequest(
        ushort Number,
        string Name,
        string FriendName,
        ushort RoomNumber,
        uint WindowGuid,
        System.Net.IPAddress? InvitedIp);

    public static ChatRoomInvitationRequest ParseChatRoomInvitation(ReadOnlySpan<byte> inner) =>
        new(ReadU16(inner, 4), ReadName(inner, 6), ReadName(inner, 0x10), ReadU16(inner, 0x1A), ReadU32(inner, 0x1C), ReadIpCell(inner, 32));

    // ---- Friend family outbound frames (inner space; wrap them before sending) ----

    /// <summary>
    /// 28-byte answer shared by 0x63 / 0x64 / 0x65: Number@4 (echo), Result@6,
    /// Name@7(10B), FriendName@17(10B), peer server index@27. The native handlers
    /// emit it from every exit. [27] is not padding: the GameServer reads it as the
    /// friend's server index (0xFF = unknown, otherwise taken modulo 20), so a zero
    /// there claims "that friend is on server 0".
    /// </summary>
    public static byte[] BuildFriendResult(
        byte head,
        ushort echoNumber,
        byte result,
        string name,
        string friendName,
        byte peerServerIndex)
    {
        byte[] packet = new byte[28];
        packet[0] = 0xC1;
        packet[1] = 28;
        packet[2] = head;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), echoNumber);
        packet[6] = result;
        WriteFixedString(packet.AsSpan(7, FriendNameLength), name);
        WriteFixedString(packet.AsSpan(17, FriendNameLength), friendName);
        packet[27] = peerServerIndex;
        return packet;
    }

    /// <summary>Native "unknown peer server" value for the 0x63/0x64/0x65 answer byte 27.</summary>
    public const byte UnknownServerIndex = 0xFF;

    /// <summary>
    /// 28-byte 0x62 friend-list change push: recipient Number@4, recipient Name@6(10B),
    /// changer Name@16(10B), changer state@26. 0xFF on delete, the member state otherwise.
    /// </summary>
    public static byte[] BuildFriendPush(ushort recipientNumber, string recipientName, string changedName, byte state)
    {
        byte[] packet = new byte[28];
        packet[0] = 0xC1;
        packet[1] = 28;
        packet[2] = 0x62;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), recipientNumber);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), recipientName);
        WriteFixedString(packet.AsSpan(0x10, FriendNameLength), changedName);
        packet[26] = state;
        return packet;
    }

    /// <summary>26-byte 0x61 "someone is waiting to add you": Number@4, own Name@6, requester@16 (from T_WaitFriend).</summary>
    public static byte[] BuildWaitAddNotify(ushort number, string name, string requesterName)
    {
        byte[] packet = new byte[26];
        packet[0] = 0xC1;
        packet[1] = 26;
        packet[2] = 0x61;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), name);
        WriteFixedString(packet.AsSpan(0x10, FriendNameLength), requesterName);
        return packet;
    }

    // ---- 0x60 roster answer (sub_140008140) and the mail family (sub_140005480 /
    // 75A0 / 7230 / 6F70), all byte-for-byte from the 2026-10-24 pseudocode round ----

    /// <summary>
    /// One roster entry of the C2 0x60 friend-list answer: 10-byte name + state byte.
    /// </summary>
    public readonly record struct FriendListEntry(byte[] Name, byte State);

    /// <summary>
    /// C2 friend-list answer (sub_140008140): 20-byte header + 11 bytes per friend.
    /// [1..2] total length big-endian, [3]=0x60, Number@4, Name@6(10B), Count@16,
    /// MemoTotal@17 (node+932), Server@18 (0xC8 when the registration's [60] byte is 1,
    /// otherwise the ServerCode low byte), [19] uninitialised in the native builder.
    /// </summary>
    public static byte[] BuildFriendListAnswer(
        ushort number,
        string name,
        byte memoTotal,
        byte serverByte,
        IReadOnlyList<FriendListEntry> entries)
    {
        byte[] packet = new byte[20 + 11 * entries.Count];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)packet.Length);
        packet[3] = 0x60;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), name);
        packet[16] = (byte)entries.Count;
        packet[17] = memoTotal;
        packet[18] = serverByte;
        for (int i = 0; i < entries.Count; i++)
        {
            FriendListEntry entry = entries[i];
            entry.Name.AsSpan(0, FriendNameLength).CopyTo(packet.AsSpan(20 + 11 * i, FriendNameLength));
            packet[30 + 11 * i] = entry.State;
        }

        return packet;
    }

    /// <summary>
    /// 92-byte C2 0x71 unread/arrival mail push (sub_140005480 and the online branch of
    /// sub_1400075A0): Number@4, MemoIndex@6, FriendName@8(10B, the sender), recipient
    /// Name@18(10B), wDate@28(30B), Subject@58(32B), bRead@90, [91] uninitialised.
    /// </summary>
    public static byte[] BuildMailPush(
        ushort number,
        ushort memoIndex,
        string friendName,
        string recipientName,
        ReadOnlySpan<byte> wDate,
        ReadOnlySpan<byte> subject,
        byte bRead)
    {
        byte[] packet = new byte[92];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), 92);
        packet[3] = 0x71;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), memoIndex);
        WriteFixedString(packet.AsSpan(8, FriendNameLength), friendName);
        WriteFixedString(packet.AsSpan(18, FriendNameLength), recipientName);
        CopyFixed(packet.AsSpan(28, 30), wDate);
        CopyFixed(packet.AsSpan(58, 32), subject);
        packet[90] = bRead;
        return packet;
    }

    /// <summary>
    /// 24-byte C1 0x70 mail-send answer (sub_1400075A0): Number@4, Name@6(10B),
    /// Result@16, u32@20 echoing the request's [8..11]. [3]/[17..19] stay zero (the
    /// native builder leaves them as stack residue).
    /// </summary>
    public static byte[] BuildMailSendAnswer(ushort number, string name, byte result, uint echo)
    {
        byte[] packet = new byte[24];
        packet[0] = 0xC1;
        packet[1] = 24;
        packet[2] = 0x70;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), name);
        packet[16] = result;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(20, 4), echo);
        return packet;
    }

    /// <summary>
    /// Variable-length C2 0x72 mail-read answer (sub_140007230): total = 42 + body,
    /// Number@4, Name@6(10B), MemoIndex@16, body length@18, Photo@20(20B), Dir@40,
    /// Act@41, body@42.
    /// </summary>
    public static byte[] BuildMailReadAnswer(
        ushort number,
        string name,
        ushort memoIndex,
        ReadOnlySpan<byte> photo,
        byte dir,
        byte act,
        ReadOnlySpan<byte> body)
    {
        int bodyLength = Math.Min(body.Length, 1000);
        byte[] packet = new byte[42 + bodyLength];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)packet.Length);
        packet[3] = 0x72;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), name);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(16, 2), memoIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(18, 2), (ushort)bodyLength);
        CopyFixed(packet.AsSpan(20, 20), photo);
        packet[40] = dir;
        packet[41] = act;
        if (bodyLength > 0)
        {
            body[..bodyLength].CopyTo(packet.AsSpan(42));
        }

        return packet;
    }

    /// <summary>
    /// 18-byte C1 0x73 mail-erase answer (sub_140006F70): Result@3, MemoIndex@4,
    /// Number@6, Name@8(10B).
    /// </summary>
    public static byte[] BuildMailEraseAnswer(byte result, ushort memoIndex, ushort number, string name)
    {
        byte[] packet = new byte[18];
        packet[0] = 0xC1;
        packet[1] = 18;
        packet[2] = 0x73;
        packet[3] = result;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), memoIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), number);
        WriteFixedString(packet.AsSpan(8, FriendNameLength), name);
        return packet;
    }

    /// <summary>0x70 mail send (inner): Name@12(10B), ToName@22(10B), Subject@32(32B), flags@64/@65, body length@66, Photo@68(20B), body@88.</summary>
    public readonly record struct MailSendRequest(
        ushort Number,
        string Name,
        string ToName,
        byte[] Subject,
        byte Flag64,
        byte Flag65,
        ushort BodyLength,
        byte[] Photo,
        byte[] Body,
        uint Echo);

    public static MailSendRequest ParseMailSend(ReadOnlySpan<byte> inner)
    {
        ushort bodyLength = ReadU16(inner, 66);

        byte[] body = new byte[Math.Min(bodyLength, Math.Max(0, inner.Length - 88))];
        if (body.Length > 0)
        {
            inner.Slice(88, body.Length).CopyTo(body);
        }

        return new MailSendRequest(
            ReadU16(inner, 4),
            ReadName(inner, 12),
            ReadName(inner, 22),
            ReadBlock(inner, 32, 32),
            inner.Length > 64 ? inner[64] : (byte)0,
            inner.Length > 65 ? inner[65] : (byte)0,
            bodyLength,
            ReadBlock(inner, 68, 20),
            body,
            ReadU32(inner, 8));
    }

    private static byte[] ReadBlock(ReadOnlySpan<byte> source, int offset, int length)
    {
        var block = new byte[length];
        if (offset < source.Length)
        {
            source.Slice(offset, Math.Min(length, source.Length - offset)).CopyTo(block);
        }

        return block;
    }

    private static void CopyFixed(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        destination.Clear();
        source[..Math.Min(source.Length, destination.Length)].CopyTo(destination);
    }


    /// <summary>
    /// 52-byte 0x66 chat-room result: Result@3 (0 = not friends / peer offline,
    /// 1 = ok, 2 = no ChatServer registered), Number@4, Name@6(10B), FriendName@16(10B),
    /// ChatServer address@26..40 (15 bytes written, [41] stays zero; only on Result 1),
    /// RoomNumber@42, Ticket@44(u32), Type@48 (0 = owner, 1 = friend, 2 = re-invitation).
    /// </summary>
    public static byte[] BuildChatRoomCreateResult(
        byte result,
        ushort number,
        string name,
        string friendName,
        string chatServerAddress,
        ushort roomNumber,
        uint ticket,
        byte type)
    {
        byte[] packet = new byte[52];
        packet[0] = 0xC1;
        packet[1] = 52;
        packet[2] = 0x66;
        packet[3] = result;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), name);
        WriteFixedString(packet.AsSpan(0x10, FriendNameLength), friendName);
        if (result == 1)
        {
            WriteFixedString(packet.AsSpan(0x1A, 15), chatServerAddress);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x2A, 2), roomNumber);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0x2C, 4), ticket);
            packet[0x30] = type;
        }

        return packet;
    }

    /// <summary>20-byte 0x74 invitation result: Result@3, Number@4, initiator Name@6(10B), WindowGuid@16(u32, echoed).</summary>
    public static byte[] BuildChatRoomInviteResult(byte result, ushort number, string name, uint windowGuid)
    {
        byte[] packet = new byte[20];
        packet[0] = 0xC1;
        packet[1] = 20;
        packet[2] = 0x74;
        packet[3] = result;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), name);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), windowGuid);
        return packet;
    }

    // ---- ChatServer answer frames (arrive 0xE1-wrapped, parsed in inner space) ----

    /// <summary>
    /// 44-byte 0xA0 room-create answer from the ChatServer. The native 0xA0 handler
    /// (sub_140008A70) does not forward it: it rebuilds the 52-byte 0x66 result and
    /// routes it by RouteIndex, which is the GameServer slot echoed from the A0 request.
    /// </summary>
    public readonly record struct ChatRoomCreateAnswer(
        byte Result,
        ushort RoomNumber,
        string Name,
        string FriendName,
        ushort Number,
        ushort RouteIndex,
        uint Ticket,
        byte Type);

    public static ChatRoomCreateAnswer ParseChatRoomCreateAnswer(ReadOnlySpan<byte> inner) =>
        new(
            inner.Length > 3 ? inner[3] : (byte)0,
            ReadU16(inner, 4),
            ReadName(inner, 6),
            ReadName(inner, 0x10),
            ReadU16(inner, 26),
            ReadU16(inner, 28),
            ReadU32(inner, 32),
            inner.Length > 40 ? inner[40] : (byte)0);

    /// <summary>120-byte 0xA2 re-invitation: RoomNumber@4 (also the native routing index), Name@6, Ticket@16.</summary>
    public readonly record struct ChatRoomReinvitation(ushort RoomNumber, string Name, uint Ticket);

    public static ChatRoomReinvitation ParseChatRoomReinvitation(ReadOnlySpan<byte> inner) =>
        new(ReadU16(inner, 4), ReadName(inner, 6), ReadU32(inner, 16));

    // ---- EXDataServer -> ChatServer (bare inner frames, never 0xE1-wrapped) ----

    /// <summary>
    /// 32-byte A0 room create. The four u16s are user numbers and EXDS connection
    /// indexes, not server codes - the ChatServer echoes [26..27] / [30..31] back as the
    /// routing index of its answer, so a wrong value here strands the reply.
    /// [23] is uninitialised in the native builder; both sides ignore it.
    /// </summary>
    public static byte[] BuildChatServerRoomCreate(
        string name,
        string friendName,
        ushort nameUserNumber,
        ushort nameConnectionIndex,
        ushort friendUserNumber,
        ushort friendConnectionIndex)
    {
        byte[] packet = new byte[32];
        packet[0] = 0xC1;
        packet[1] = 32;
        packet[2] = 0xA0;
        WriteFixedString(packet.AsSpan(3, FriendNameLength), name);
        WriteFixedString(packet.AsSpan(13, FriendNameLength), friendName);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(24, 2), nameUserNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(26, 2), nameConnectionIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(28, 2), friendUserNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(30, 2), friendConnectionIndex);
        return packet;
    }

    /// <summary>22-byte A1 room invitation: RoomNumber@4, invited Name@6, invited user number@16, its connection index@18, Type@20 (native sends 1).</summary>
    public static byte[] BuildChatServerRoomInvite(ushort roomNumber, string invitedName, ushort invitedUserNumber, ushort invitedConnectionIndex, byte type)
    {
        byte[] packet = new byte[22];
        packet[0] = 0xC1;
        packet[1] = 22;
        packet[2] = 0xA1;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), roomNumber);
        WriteFixedString(packet.AsSpan(6, FriendNameLength), invitedName);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(16, 2), invitedUserNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(18, 2), invitedConnectionIndex);
        packet[20] = type;
        return packet;
    }

    /// <summary>
    /// Sub-head position of a top-level frame. The native test is <c>*(byte*)a3 == 0xC1 ? a3+3 : a3+4</c>
    /// (sub_140003FC0:111 for 0x17, :361 for 0xBF, :177 for 0x7C, :209 for 0xA4) - it is a
    /// comparison against C1, not an enumeration of the wide headers, so every non-C1 header
    /// (including 0xC3) takes offset 4.
    /// </summary>
    public static int SubHeadOffset(byte headerByte) => headerByte == 0xC1 ? 3 : 4;

    /// <summary>
    /// 35-byte 0x50 IP admission authorization (EXDataServer -> ChatServer, bare frame, never
    /// 0xE1-wrapped): IP@3..18 (16B) and source label@19..34 (16B), NUL padded ASCII - byte
    /// layout exactly as the ChatServer's TryParseIpAuthorization reads it. ★ No function in the
    /// native EXDS/JoinServer/GameServer ever builds this frame (report #29 P0-1): with the
    /// ChatServer factory default ControlIPActive=1 players were "connected then dropped". This
    /// server sends it right before the A0/A1 room frames so the tickets it issues are usable.
    /// </summary>
    public static byte[] BuildChatServerIpAuthorization(System.Net.IPAddress address, string source)
    {
        byte[] packet = new byte[35];
        packet[0] = 0xC1;
        packet[1] = 35;
        packet[2] = 0x50;
        WriteFixedString(packet.AsSpan(3, 16), address.ToString());
        WriteFixedString(packet.AsSpan(19, 16), source);
        return packet;
    }

    // EX-M04: names travel the wire the way the GS stack carries them - the system ANSI
    // codepage (GBK on the deployments this rewrite serves), not ASCII. The old seasons move
    // the bytes raw (strncpy/strcmp byte-transparent); decoding them as ASCII turned every
    // non-ASCII character into '?' and broke roster lookups, find-friend and SQL name matches
    // end to end. ASCII names are bit-identical under GBK, so this only changes the non-ASCII
    // names it was meant to fix.
    private static readonly Encoding NameEncoding = CreateNameEncoding();

    private static Encoding CreateNameEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding("GBK");
    }

    public static string ReadFixedString(ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        if (length < 0)
        {
            length = source.Length;
        }

        return NameEncoding.GetString(source[..length]);
    }

    public static void WriteFixedString(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = NameEncoding.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    private static ushort ReadU16(ReadOnlySpan<byte> inner, int offset) =>
        offset + 1 < inner.Length ? BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(offset, 2)) : (ushort)0;

    private static uint ReadU32(ReadOnlySpan<byte> inner, int offset) =>
        offset + 3 < inner.Length ? BinaryPrimitives.ReadUInt32LittleEndian(inner.Slice(offset, 4)) : 0u;

    private static string ReadName(ReadOnlySpan<byte> inner, int offset) =>
        offset < inner.Length
            ? ReadFixedString(inner.Slice(offset, Math.Min(FriendNameLength, inner.Length - offset)))
            : string.Empty;

    /// <summary>
    /// Reads one this-stack-extension 16B IP cell at <paramref name="offset"/> (NUL padded ASCII).
    /// Native 0x66/0x74 frames end before the cell, and cells may be zero (unknown/offline) -
    /// both parse as null, in which case no 0x50 is issued for that endpoint.
    /// </summary>
    private static System.Net.IPAddress? ReadIpCell(ReadOnlySpan<byte> inner, int offset)
    {
        if (offset + 16 > inner.Length)
        {
            return null;
        }

        string text = ReadFixedString(inner.Slice(offset, 16));
        return text.Length > 0 && System.Net.IPAddress.TryParse(text, out System.Net.IPAddress? address)
            ? address
            : null;
    }
}
