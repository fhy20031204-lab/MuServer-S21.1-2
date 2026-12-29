using System.Buffers.Binary;
using System.Text;
using System.Net;
using MuServer.Protocol;

namespace MuServer.ChatServer;

internal static class ChatProtocol
{
    private static readonly byte[] Xor3Key = [0xFC, 0xCF, 0xAB];
    private static readonly byte[] Xor32Key =
    [
        0xAB, 0x11, 0xCD, 0xFE, 0x18, 0x23, 0xC5, 0xA3,
        0xCA, 0x33, 0xC1, 0xCC, 0x66, 0x67, 0x21, 0xF3,
        0x32, 0x12, 0x15, 0x35, 0x29, 0xFF, 0xFE, 0x1D,
        0x44, 0xEF, 0xCD, 0x41, 0x26, 0x3C, 0x4E, 0x4D,
    ];
    private static readonly Encoding TextEncoding = Encoding.Latin1;

    public static byte[] BuildRegistration(ushort listenPort, byte registrationId, ushort serverCode = 0xFFFD)
    {
        byte[] packet = new byte[0x3A];
        packet[0] = 0xC1;
        packet[1] = 0x3A;
        packet[2] = 0x00;
        packet[3] = registrationId;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), listenPort);
        WriteFixedString(packet.AsSpan(6, 50), "ChatServer");
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(56, 2), serverCode);
        return packet;
    }

    public static bool TryParseRoomCreation(MuPacketFrame frame, out RoomCreationRequest request)
    {
        request = default!;
        byte[] raw = frame.Raw;
        if (frame.Header != MuPacketHeader.ShortPlain || frame.HeadCode != 0xA0 || raw.Length < 32)
        {
            return false;
        }

        request = new RoomCreationRequest(
            ReadFixedString(raw.AsSpan(3, 10)),
            ReadFixedString(raw.AsSpan(13, 10)),
            raw[23],
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(24, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(26, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(28, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(30, 2)));
        return true;
    }

    public static bool TryParseRoomInvitation(MuPacketFrame frame, out RoomInvitationRequest request)
    {
        request = default!;
        byte[] raw = frame.Raw;
        if (frame.Header != MuPacketHeader.ShortPlain || frame.HeadCode != 0xA1 || raw.Length < 21)
        {
            return false;
        }

        request = new RoomInvitationRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(4, 2)),
            ReadFixedString(raw.AsSpan(6, 10)),
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(16, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(18, 2)),
            raw[20]);
        return true;
    }

    /// <summary>
    /// Native upstream dispatch keys on the HEAD byte only (0x140009C70), so a 0x50
    /// authorization packet is accepted in either plain header shape (report C8 N-17).
    /// The old short-header-only check silently dropped a C2-shaped admission, which
    /// would leave the address unauthorized and disconnect the player on connect.
    /// </summary>
    public static bool TryParseIpAuthorization(
        MuPacketFrame frame,
        out IPAddress? address,
        out string source)
    {
        address = null;
        source = string.Empty;
        if (frame.HeadCode != 0x50 || frame.Raw.Length < 19)
        {
            return false;
        }

        // Short (C1): head at [2], body at [3..]. Long (C2): head at [3], body at [4..].
        int bodyOffset = frame.Header switch
        {
            MuPacketHeader.ShortPlain => 3,
            MuPacketHeader.LongPlain => 4,
            _ => -1,
        };
        if (bodyOffset < 0 || frame.Raw.Length < bodyOffset + 16)
        {
            return false;
        }

        string ipText = ReadFixedString(frame.Raw.AsSpan(bodyOffset, 16));
        if (!IPAddress.TryParse(ipText, out address))
        {
            return false;
        }

        source = frame.Raw.Length > bodyOffset + 16
            ? ReadFixedString(frame.Raw.AsSpan(bodyOffset + 16))
            : string.Empty;
        return true;
    }

    /// <summary>TEST/PROBE ONLY: the ChatServer consumes 0x50, it never produces one
    /// (the producer腿 is GS→EXDS). See report C8 N-13.</summary>
    public static byte[] BuildIpAuthorization(IPAddress address, string source)
    {
        byte[] packet = new byte[35];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = 0x50;
        WriteFixedString(packet.AsSpan(3, 16), address.ToString());
        WriteFixedString(packet.AsSpan(19, 16), source);
        return packet;
    }

    public static byte[] BuildAuthenticationResponse(
        bool success,
        AuthenticationGrant authentication,
        AuthenticationGrant? friend,
        ushort playerId,
        ushort serverId,
        byte type)
    {
        byte[] packet = new byte[0x2C];
        packet[0] = 0xC1;
        packet[1] = 0x2C;
        packet[2] = 0xA0;
        packet[3] = success ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), authentication.RoomId);
        WriteFixedString(packet.AsSpan(6, 10), authentication.Name);
        if (friend is not null)
        {
            WriteFixedString(packet.AsSpan(16, 10), friend.Name);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(26, 2), playerId);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(28, 2), serverId);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(32, 4), authentication.Token);
        // MUDevs' native ChatServer leaves the second 32-bit token field at zero,
        // even when it writes the invited character name. EXDataServer only
        // forwards the current character's token at offset 32 to GameServer.
        // Keeping a friend's usable token here is therefore both incompatible
        // with the captured packet and an unnecessary credential disclosure.
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(36, 4), 0);
        packet[40] = type;
        return packet;
    }

    public static byte[] BuildRoomReinvitation(AuthenticationGrant authentication)
    {
        // Recovered MUDevs layout from CSRoomChatMsg: C1 78 A2, one alignment byte,
        // room id, 10-byte name, 32-bit authentication token, then reserved bytes.
        byte[] packet = new byte[0x78];
        packet[0] = 0xC1;
        packet[1] = 0x78;
        packet[2] = 0xA2;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), authentication.RoomId);
        WriteFixedString(packet.AsSpan(6, 10), authentication.Name);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), authentication.Token);
        return packet;
    }

    public static byte[] WrapDataServerResponse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 3 || packet[0] is not (0xC1 or 0xC2))
        {
            throw new InvalidDataException("Only plain C1/C2 packets can be wrapped for DataServer.");
        }

        if (packet[0] == 0xC1)
        {
            byte[] result = new byte[packet.Length + 1];
            result[0] = 0xC1;
            result[1] = checked((byte)result.Length);
            result[2] = 0xE1;
            result[3] = packet[2];
            packet[3..].CopyTo(result.AsSpan(4));
            return result;
        }

        byte[] longResult = new byte[packet.Length + 1];
        longResult[0] = 0xC2;
        longResult[1] = (byte)(longResult.Length >> 8);
        longResult[2] = (byte)longResult.Length;
        longResult[3] = 0xE1;
        longResult[4] = packet[3];
        packet[4..].CopyTo(longResult.AsSpan(5));
        return longResult;
    }

    public static bool TryReadAuthentication(MuPacketFrame frame, out ushort roomId, out uint token) =>
        TryReadAuthentication(frame, out roomId, out token, out _);

    /// <summary>
    /// The structural half of native CSRoomJoinUser (0x14000AC20): a plain C1/C2 frame of
    /// at least 16 bytes whose head is 0x00. Separated from the <c>atoi</c> step because
    /// the native prints the raw ticket text BEFORE parsing it (report #31 A-02).
    /// </summary>
    public static bool IsAuthenticationFrame(MuPacketFrame frame) =>
        frame.Header is MuPacketHeader.ShortPlain or MuPacketHeader.LongPlain &&
        frame.HeadCode == 0x00 &&
        frame.Raw.Length >= 16;

    /// <param name="tokenText">
    /// The 10-byte ticket field after the XOR3 pass, exactly as native CSRoomJoinUser
    /// feeds it to <c>atoi</c> and to both <c>[sAuthIndex:%s]</c> log arguments.
    /// </param>
    public static bool TryReadAuthentication(
        MuPacketFrame frame,
        out ushort roomId,
        out uint token,
        out string tokenText)
    {
        roomId = 0;
        token = 0;
        tokenText = string.Empty;
        // Native CSRoomJoinUser (0x14000AC20) reads the room id at +4 and the
        // token at +6 regardless of the C1/C2 header type, so a C4 frame that
        // reconstructs a C2 (sub_140014870.c:119-121) authenticates as well.
        // Keep the absolute offsets: deriving the base from HeaderSize would
        // shift a C2 frame by one byte (CHAT2-H-04).
        if (!IsAuthenticationFrame(frame))
        {
            return false;
        }

        byte[] tokenBytes = frame.Raw.AsSpan(6, 10).ToArray();
        Xor3(tokenBytes);
        tokenText = ReadFixedString(tokenBytes);
        roomId = BinaryPrimitives.ReadUInt16LittleEndian(frame.Raw.AsSpan(4, 2));
        return uint.TryParse(tokenText, out token);
    }

    public static byte[] BuildAuthenticationRequest(ushort roomId, uint token)
    {
        byte[] packet = new byte[16];
        packet[0] = 0xC1;
        packet[1] = 16;
        packet[2] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), roomId);
        WriteFixedString(packet.AsSpan(6, 10), token.ToString());
        Xor3(packet.AsSpan(6, 10));
        return packet;
    }

    /// <summary>
    /// Native sub_14000A660 reads the declared length from the absolute offset 4 and the
    /// body from offset 5 for EVERY plain header, so a C2-shaped 0x04 frame logs the same
    /// text it forwards (report #31 N-7). Requiring ShortPlain here wrote an empty MSG
    /// block into MESSAGE_LOG for exactly the frames ForwardChatMessage already relays.
    /// </summary>
    public static string ReadChatMessage(MuPacketFrame frame)
    {
        if (frame.Header is not (MuPacketHeader.ShortPlain or MuPacketHeader.LongPlain) ||
            frame.HeadCode != 0x04 ||
            frame.Raw.Length < 5)
        {
            return string.Empty;
        }

        int messageLength = Math.Min(frame.Raw[4], frame.Raw.Length - 5);
        byte[] message = frame.Raw.AsSpan(5, messageLength).ToArray();
        Xor3(message);
        return ReadFixedString(message);
    }

    /// <summary>TEST/PROBE ONLY (report C8 N-13): the server forwards the client's own
    /// encrypted bytes (sub_14000A660 broadcasts the received frame), it never mints a
    /// chat frame - only the benches/probe build one.</summary>
    public static byte[] BuildChatMessage(byte senderIndex, string message)
    {
        byte[] text = TextEncoding.GetBytes(message);
        if (text.Length > 250)
        {
            text = text[..250];
        }

        byte[] packet = new byte[5 + text.Length];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = 0x04;
        packet[3] = senderIndex;
        packet[4] = (byte)text.Length;
        text.CopyTo(packet, 5);
        Xor3(packet.AsSpan(5));
        return packet;
    }

    /// <summary>
    /// Returns null for a frame shorter than 4 bytes: the native writes a1[3] one byte
    /// PAST the declared frame (out of bounds) and broadcasts; the rewrite drops the
    /// frame instead but keeps the connection either way (CHAT2-I-23 residue).
    /// </summary>
    public static byte[]? ForwardChatMessage(MuPacketFrame frame, byte senderIndex)
    {
        // NATIVE-QUIRK(sub_14000A660): the [3] overwrite is unconditional - on a C2/C4
        // chat frame it clobbers the head byte itself; receivers then see an unknown
        // head and drop the frame (connection kept). Faithful on purpose; changing
        // the write to [4] for LongPlain is a semantic enhancement, not alignment.
        // Native sub_14000A660 never validates the declared length byte OR the
        // header shape: it replaces a1[3] with the sender index and broadcasts
        // the received frame (a1, a1[1]) to the whole room, keeping the
        // connection. The previous InvalidDataException dropped the sender
        // whenever the declared length exceeded the remaining bytes
        // (CHAT2-I-23; the reinvite payload is clamped to the real remainder
        // instead) and again on any C2/C4-shaped 0x04 frame (CHAT2-H-05) -
        // a failure direction strictly worse than the native once the H-04 C4
        // authentication leg made such frames reachable. The [3] write stays
        // unconditional: on LongPlain frames [3] is the head byte, exactly the
        // byte the native clobbers.
        if (frame.Header is not (MuPacketHeader.ShortPlain or MuPacketHeader.LongPlain) ||
            frame.HeadCode != 0x04 ||
            frame.Raw.Length < 4)
        {
            return null;
        }

        byte[] packet = frame.Raw.ToArray();
        packet[3] = senderIndex;
        return packet;
    }

    public static byte[] BuildPendingChatMessage(PendingChatMessage pending)
    {
        if (pending.EncryptedPayload.Length > 250)
        {
            throw new InvalidDataException("Pending chat payload exceeds the C1 packet limit.");
        }

        byte[] packet = new byte[5 + pending.EncryptedPayload.Length];
        packet[0] = 0xC1;
        packet[1] = checked((byte)packet.Length);
        packet[2] = 0x04;
        packet[3] = pending.SenderIndex;
        packet[4] = checked((byte)pending.EncryptedPayload.Length);
        pending.EncryptedPayload.CopyTo(packet, 5);
        return packet;
    }

    public static byte[] BuildMemberUpdate(bool joined, ChatRoomMember member)
    {
        byte[] packet = new byte[15];
        packet[0] = 0xC1;
        packet[1] = 15;
        packet[2] = 0x01;
        packet[3] = joined ? (byte)0 : (byte)1;
        packet[4] = member.Index;
        WriteFixedString(packet.AsSpan(5, 10), member.Name);
        return packet;
    }

    public static byte[] BuildMemberList(ushort sessionIndex, IReadOnlyList<ChatRoomMember> members)
    {
        int count = Math.Min(members.Count, 10);
        int length = 8 + (count * 11);
        byte[] packet = new byte[length];
        packet[0] = 0xC2;
        packet[1] = (byte)(length >> 8);
        packet[2] = (byte)length;
        packet[3] = 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        packet[6] = (byte)count;
        for (int index = 0; index < count; index++)
        {
            int offset = 8 + (index * 11);
            packet[offset] = members[index].Index;
            WriteFixedString(packet.AsSpan(offset + 1, 10), members[index].Name);
        }

        return packet;
    }

    public static void Xor3(Span<byte> data)
    {
        for (int index = 0; index < data.Length; index++)
        {
            data[index] ^= Xor3Key[index % Xor3Key.Length];
        }
    }

    /// <summary>
    /// XOR32 client-leg transform. <b>TEST/PROBE ONLY</b>: the server never encrypts
    /// outbound traffic (native sub_140015240 sends plain C1/C2 plus the DESX layer only
    /// for clients that negotiated it), so there is no production caller - it exists to
    /// build the client wire form in the benches and the A/B probe. Its presence here must
    /// NOT be read as "outbound optional encryption implemented" (report C8 N-13).
    /// </summary>
    public static void EncryptClientTransport(Span<byte> packet)
    {
        int headCodeOffset = GetHeadCodeOffset(packet);
        for (int index = headCodeOffset + 1; index < packet.Length; index++)
        {
            packet[index] = (byte)(packet[index] ^ packet[index - 1] ^ Xor32Key[index % Xor32Key.Length]);
        }
    }

    public static void DecryptClientTransport(Span<byte> packet)
    {
        int headCodeOffset = GetHeadCodeOffset(packet);
        for (int index = packet.Length - 1; index > headCodeOffset; index--)
        {
            packet[index] = (byte)(packet[index] ^ packet[index - 1] ^ Xor32Key[index % Xor32Key.Length]);
        }
    }

    public static string ReadFixedString(ReadOnlySpan<byte> data)
    {
        int zero = data.IndexOf((byte)0);
        if (zero >= 0)
        {
            data = data[..zero];
        }

        return TextEncoding.GetString(data);
    }

    private static void WriteFixedString(Span<byte> destination, string value)
    {
        destination.Clear();
        int count = TextEncoding.GetByteCount(value);
        count = Math.Min(count, destination.Length);
        TextEncoding.GetBytes(value.AsSpan(), destination[..count]);
    }

    private static int GetHeadCodeOffset(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 3)
        {
            throw new InvalidDataException("Client packet is shorter than a MU header.");
        }

        return packet[0] switch
        {
            0xC1 or 0xC3 => 2,
            0xC2 or 0xC4 when packet.Length >= 4 => 3,
            _ => throw new InvalidDataException($"Unsupported client packet header 0x{packet[0]:X2}."),
        };
    }
}

internal sealed record RoomCreationRequest(
    string ClientName,
    string FriendName,
    byte Type,
    ushort ClientPlayerId,
    ushort ClientServerId,
    ushort FriendPlayerId,
    ushort FriendServerId);

internal sealed record RoomInvitationRequest(
    ushort RoomId,
    string ClientName,
    ushort ClientPlayerId,
    ushort ClientServerId,
    byte Type);
