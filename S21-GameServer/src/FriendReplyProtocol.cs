using System.Buffers.Binary;

namespace MuServer.GameServer;

internal enum FriendReplyKind
{
    WaitAddNotify,
    FriendStatePush,
    FriendAddResult,
    WaitAddResult,
    FriendDeleteResult,
    ChatRoomCreateResult,
    ChatRoomInviteResult,
    FriendListResult,
    MailSendResult,
    MailListPush,
    MailReadResult,
    MailEraseResult,
}

internal readonly record struct FriendStateAction(byte State);

/// <summary>State written by native roster case '`' to the session's friend-server fields.</summary>
internal readonly record struct FriendRosterContext(bool FriendServerOnline, int ServerChannel);

/// <summary>0x70 mail-send answer context (sub_14020D460): the fee applies when Result is 1 and a client frame went out.</summary>
internal readonly record struct MailSendContext(byte Result, uint Guid);

internal readonly record struct FriendChatRoomContext(
    byte Result,
    string FriendName,
    string ChatServerAddress,
    ushort RoomNumber,
    uint Ticket,
    byte Type);

/// <summary>
/// Decodes the EXDS → GameServer inner friend frames and rebuilds only the client frames
/// observed in GameServer pseudo-code <c>sub_14020B880</c> (C1 and C2 inner shapes; the
/// roster and the mail-read answers are C2). The E1 wrapper is removed by the host before
/// this parser is called.
/// </summary>
internal readonly record struct FriendReply(
    FriendReplyKind Kind,
    ushort Slot,
    string Name,
    IReadOnlyList<byte[]> ClientFrames,
    FriendStateAction? StateAction = null,
    FriendChatRoomContext? ChatRoom = null,
    uint? WindowGuid = null,
    MailSendContext? MailSend = null,
    FriendRosterContext? Roster = null);

internal static class FriendReplyProtocol
{
    private const int NameLength = 10;

    /// <summary>
    /// Parses supported C1/C2 inner replies. Identity is checked against the routed
    /// session: Number@4 (Number@6 for 0x73 - the erase answer carries the session in a
    /// different slot) must be its index and the head-specific recipient name must match
    /// the session name as exactly ten bytes. No unknown or malformed frame is forwarded.
    /// </summary>
    public static bool TryParse(
        ReadOnlySpan<byte> inner,
        ushort expectedSlot,
        string expectedName,
        out FriendReply reply)
    {
        reply = default;
        if (expectedSlot > 0x658F
            || string.IsNullOrEmpty(expectedName)
            || inner.Length < 3
            || (inner[0] != 0xC1 && inner[0] != 0xC2))
        {
            return false;
        }

        bool wide = inner[0] == 0xC2;
        if (wide && inner.Length < 4)
        {
            return false;
        }

        if (wide
            ? BinaryPrimitives.ReadUInt16BigEndian(inner.Slice(1, 2)) != inner.Length
            : inner[1] != inner.Length)
        {
            return false;
        }

        byte head = wide ? inner[3] : inner[2];
        // Width domain: only the roster (0x60), the mail push (0x71) and the mail-read
        // answer (0x72) travel as C2; a C2-wrapped 0x61 or a C1 roster is a malformed
        // frame, not something to reinterpret.
        if (wide != head.IsWideReplyHead())
        {
            return false;
        }

        int expectedLength = head switch
        {
            0x60 => 0, // validated by the entry count below
            0x61 => 26,
            0x62 => 28,
            0x63 or 0x64 or 0x65 => 28,
            0x66 => 52,
            0x70 => 24,
            0x71 => 92,
            0x72 => 0, // validated by the body length below
            0x73 => 18,
            0x74 => 20,
            _ => -1,
        };
        if (expectedLength < 0)
        {
            return false;
        }

        if (expectedLength > 0 && inner.Length != expectedLength)
        {
            return false;
        }

        if (head == 0x60)
        {
            // sub_14020B880 case '`': 20-byte roster header + 11 bytes per entry.
            if (inner.Length < 20 || inner[16] > 50 || inner.Length != 20 + 11 * inner[16])
            {
                return false;
            }
        }

        if (head == 0x72)
        {
            // case 'r': 42-byte header + the declared body length (capped at 1000).
            if (inner.Length < 20)
            {
                return false;
            }

            ushort bodySize = BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(18, 2));
            if (bodySize > 1000 || inner.Length != 42 + bodySize)
            {
                return false;
            }
        }

        // 0x73 echoes the session number at [6..7]; every other head carries it at [4..5].
        ushort slot = BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(head == 0x73 ? 6 : 4, 2));
        int nameOffset = head switch
        {
            0x63 or 0x64 or 0x65 => 7,
            0x71 => 18,  // the mail push carries the sender at [8..17], the recipient at [18..27]
            0x73 => 8,
            _ => 6,
        };
        Span<byte> expectedNameBytes = stackalloc byte[NameLength];
        WriteFixedName(expectedNameBytes, expectedName);
        // The "webzen\0" mail result carries the JoinServer magic in the name domain
        // ([6..12]), so the name identity gate cannot apply to it (native D460 routes
        // purely by the session u16@4).
        bool webzenMailResult = head == 0x70 && inner.Slice(6, 7).SequenceEqual("webzen\0"u8);
        if (slot != expectedSlot
            || (!webzenMailResult && !inner.Slice(nameOffset, NameLength).SequenceEqual(expectedNameBytes)))
        {
            return false;
        }

        string name = expectedName ?? string.Empty;
        switch (head)
        {
            case 0x61:
            {
                // sub_14020B880 case 'a': C1 0D 3A + requester[10].
                byte[] client = new byte[13];
                client[0] = 0xC1;
                client[1] = 13;
                client[2] = 0x3A;
                inner.Slice(16, NameLength).CopyTo(client.AsSpan(3));
                reply = new FriendReply(FriendReplyKind.WaitAddNotify, slot, name, [client]);
                return true;
            }
            case 0x62:
            {
                // sub_14020B880 case 'b': the pushed state is mapped to a server index.
                byte state = NormalizeServerIndex(inner[26]);
                byte[] client = new byte[14];
                client[0] = 0xC1;
                client[1] = 14;
                client[2] = 0x33;
                inner.Slice(16, NameLength).CopyTo(client.AsSpan(3));
                client[13] = state;
                reply = new FriendReply(
                    FriendReplyKind.FriendStatePush,
                    slot,
                    name,
                    [client],
                    new FriendStateAction(state));
                return true;
            }
            case 0x63:
            case 0x64:
            {
                // Both native branches emit C1 0F 4A + result + friend[10] + server index.
                byte[] client = new byte[15];
                client[0] = 0xC1;
                client[1] = 15;
                client[2] = 0x4A;
                client[3] = inner[6];
                inner.Slice(17, NameLength).CopyTo(client.AsSpan(4));
                client[14] = NormalizeResultServerIndex(inner[27], head);
                reply = new FriendReply(
                    head == 0x63 ? FriendReplyKind.FriendAddResult : FriendReplyKind.WaitAddResult,
                    slot,
                    name,
                    [client]);
                return true;
            }
            case 0x65:
            {
                // sub_14020B880 case 'e': C1 0E 81 + result + friend[10].
                byte[] client = new byte[14];
                client[0] = 0xC1;
                client[1] = 14;
                client[2] = 0x81;
                client[3] = inner[6];
                inner.Slice(17, NameLength).CopyTo(client.AsSpan(4));
                reply = new FriendReply(FriendReplyKind.FriendDeleteResult, slot, name, [client]);
                return true;
            }
            case 0x66:
            {
                // Native case 'f' rebuilds a 36-byte C3 frame by field, not by forwarding
                // EXDS's 52-byte C1 result. Stack layout in sub_14020B880 is:
                // C3 24 83 | address[15] | room[2] | ticket[4] | type | friend[10] | result.
                byte[] client = new byte[36];
                client[0] = 0xC3;
                client[1] = 36;
                client[2] = 0x83;
                inner.Slice(26, 15).CopyTo(client.AsSpan(3));
                inner.Slice(42, 2).CopyTo(client.AsSpan(18));
                inner.Slice(44, 4).CopyTo(client.AsSpan(20));
                client[24] = inner[48];
                inner.Slice(16, NameLength).CopyTo(client.AsSpan(25));
                client[35] = inner[3];
                var context = new FriendChatRoomContext(
                    inner[3],
                    ReadFixedName(inner.Slice(16, NameLength)),
                    ReadFixedName(inner.Slice(26, 15)),
                    BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(42, 2)),
                    BinaryPrimitives.ReadUInt32LittleEndian(inner.Slice(44, 4)),
                    inner[48]);
                reply = new FriendReply(
                    FriendReplyKind.ChatRoomCreateResult,
                    slot,
                    name,
                    [client],
                    ChatRoom: context);
                return true;
            }
            case 0x60:
            {
                // sub_14020B880 case '`': the EXDS roster becomes the client's C2 .. D3
                // friend list - MailTotal@4, the constant 0x32@5, count@6, then the raw
                // 11-byte entries (name[10] + state).
                byte entryCount = inner[16];
                byte[] client = new byte[7 + 11 * entryCount];
                client[0] = 0xC2;
                BinaryPrimitives.WriteUInt16BigEndian(client.AsSpan(1, 2), (ushort)client.Length);
                client[3] = 0xD3;
                client[4] = inner[17];
                client[5] = 0x32;
                client[6] = entryCount;
                inner.Slice(20, 11 * entryCount).CopyTo(client.AsSpan(7));
                // Native writes online=0 at object+5264 and maps roster server@18 FF to -1;
                // every other server byte is zero-extended into object+5268.
                int serverChannel = inner[18] == 0xFF ? -1 : inner[18];
                reply = new FriendReply(
                    FriendReplyKind.FriendListResult,
                    slot,
                    name,
                    [client],
                    Roster: new FriendRosterContext(FriendServerOnline: false, ServerChannel: serverChannel));
                return true;
            }
            case 0x70:
            {
                // sub_14020D460 via case 'p'. A frame whose [6..12] is the "webzen\0"
                // magic is a JoinServer mail result: logged only - no client frame, no fee.
                byte result = inner[16];
                uint guid = BinaryPrimitives.ReadUInt32LittleEndian(inner.Slice(20, 4));
                byte[]? client = null;
                if (!webzenMailResult)
                {
                    client = new byte[8];
                    client[0] = 0xC1;
                    client[1] = 8;
                    client[2] = 0x41;
                    client[3] = result;
                    BinaryPrimitives.WriteUInt32LittleEndian(client.AsSpan(4, 4), guid);
                }

                reply = new FriendReply(
                    FriendReplyKind.MailSendResult,
                    slot,
                    name,
                    client is null ? Array.Empty<byte[]>() : [client],
                    MailSend: new MailSendContext(result, guid));
                return true;
            }
            case 0x71:
            {
                // case 'q': each 92-byte EXDS push becomes one 80-byte C3 50 C4 mail row.
                byte[] client = new byte[80];
                client[0] = 0xC3;
                client[1] = 80;
                client[2] = 0xC4;
                BinaryPrimitives.WriteUInt16LittleEndian(client.AsSpan(4, 2), BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(6, 2)));
                inner.Slice(8, NameLength).CopyTo(client.AsSpan(6));
                inner.Slice(28, 30).CopyTo(client.AsSpan(16));
                inner.Slice(58, 32).CopyTo(client.AsSpan(46));
                client[78] = inner[90];
                reply = new FriendReply(FriendReplyKind.MailListPush, slot, name, [client]);
                return true;
            }
            case 0x72:
            {
                // case 'r': the 42+body EXDS read answer becomes a C4 .. EC frame of
                // 30+body bytes with Photo/Dir/Act relocated.
                ushort size = BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(18, 2));
                byte[] client = new byte[30 + size];
                client[0] = 0xC4;
                BinaryPrimitives.WriteUInt16BigEndian(client.AsSpan(1, 2), (ushort)client.Length);
                client[3] = 0xEC;
                BinaryPrimitives.WriteUInt16LittleEndian(client.AsSpan(4, 2), BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(16, 2)));
                BinaryPrimitives.WriteUInt16LittleEndian(client.AsSpan(6, 2), size);
                inner.Slice(20, 20).CopyTo(client.AsSpan(8));
                client[28] = inner[40];
                client[29] = inner[41];
                if (size > 0)
                {
                    inner.Slice(42, size).CopyTo(client.AsSpan(30));
                }

                reply = new FriendReply(FriendReplyKind.MailReadResult, slot, name, [client]);
                return true;
            }
            case 0x73:
            {
                // case 's': C1 06 A2 + result + MemoIndex (the answer's [6..7] number is
                // the routing key and was already checked above).
                byte[] client = new byte[6];
                client[0] = 0xC1;
                client[1] = 6;
                client[2] = 0xA2;
                client[3] = inner[3];
                BinaryPrimitives.WriteUInt16LittleEndian(client.AsSpan(4, 2), BinaryPrimitives.ReadUInt16LittleEndian(inner.Slice(4, 2)));
                reply = new FriendReply(FriendReplyKind.MailEraseResult, slot, name, [client]);
                return true;
            }
            case 0x74:
            {
                // Native case 't': C1 08 F7 + result + low four bytes of WindowGuid.
                byte[] client = new byte[8];
                client[0] = 0xC1;
                client[1] = 8;
                client[2] = 0xF7;
                client[3] = inner[3];
                inner.Slice(16, 4).CopyTo(client.AsSpan(4));
                uint windowGuid = BinaryPrimitives.ReadUInt32LittleEndian(inner.Slice(16, 4));
                reply = new FriendReply(
                    FriendReplyKind.ChatRoomInviteResult,
                    slot,
                    name,
                    [client],
                    WindowGuid: windowGuid);
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>Heads whose inner frame is C2 on the wire (roster, mail push, mail read).</summary>
    internal static bool IsWideReplyHead(this byte head) => head is 0x60 or 0x71 or 0x72;

    private static byte NormalizeServerIndex(byte value) => value > 0xFC ? value : (byte)(value % 0x14);

    private static byte NormalizeResultServerIndex(byte value, byte head) => head switch
    {
        // sub_14020B880 case 'c' preserves 0xFD and 0xFF via its native bit-test,
        // while case 'd' preserves only 0xFF. Keep the distinct branches explicit.
        0x63 when value is 0xFD or 0xFF => value,
        0x64 when value == 0xFF => value,
        _ => (byte)(value % 0x14),
    };

    private static void WriteFixedName(Span<byte> destination, string? name)
    {
        destination.Clear();
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        int count = Math.Min(destination.Length, name.Length);
        for (int i = 0; i < count; i++)
        {
            destination[i] = name[i] <= byte.MaxValue ? (byte)name[i] : (byte)'?';
        }
    }

    private static string ReadFixedName(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.IndexOf((byte)0);
        if (length < 0)
        {
            length = bytes.Length;
        }

        return System.Text.Encoding.ASCII.GetString(bytes[..length]);
    }
}
