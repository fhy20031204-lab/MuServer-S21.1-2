using System.Buffers.Binary;

namespace MuServer.EXDataServer;

/// <summary>
/// Wire layouts of the outer head 0xA4 (party matching), fifteen sub codes
/// (sub_140003FC0:208-359). Every frame below is built from the answer constants the handlers
/// load into their stack buffer, so the [0..3] bytes and the [4] sub byte are exact; fields
/// whose landing points the pseudo-code leaves unassigned are zeroed and marked 未证.
///
/// Frame constants (dword → memory bytes, all C2 sizes big-endian):
///   0x00 C1 0C A4 00  12 bytes   create party answer              (sub_140011FD0:83)
///   0x01 C2 03 00 A4 01 768 bytes waiting list page               (sub_140010EE0)
///   0x02 C1 44 A4 02  68 bytes   join result                      (sub_140011620:374-384)
///   0x03 C1 44 A4 03  68 bytes   party detail                     (sub_1400111D0:57)
///   0x04 C2 00 DC A4 04 220 bytes leader member list              (sub_1400114D0:41)
///   0x05 C1 2C A4 05  44 bytes   join approval                    (sub_1400102E0)
///   0x06 C1 10 A4 06  16 bytes   cancel / dismiss                 (sub_140010A80:33-41)
///   0x07 C1 14 A4 07  20 bytes   change leader                    (sub_14000FF30:130)
///   0x08 C1 08 A4 08   8 bytes   "you have a new applicant" push  (sub_140011620:361-369)
///   0x11 C2 00 D8 A4 11 216 bytes member snapshot (broadcast)     (sub_14000FB90:93)
///   0x12 C1 94 A4 12 148 bytes   member sync answer                (dispatcher:241-246)
///   0x13 C1 14 A4 13  20 bytes   member offline / kick notice      (sub_1400122F0:84-97)
///   0x15 C1 44 A4 15  68 bytes   recruit info                      (sub_140012570:41-44)
///   0x16 C1 30 A4 16  48 bytes   friend invite push                (sub_140012AC0:156-157)
///   0x17 C1 0C A4 17  12 bytes   friend-info fill answer           (sub_140012F40:71-76)
///   0x18 C1 2C A4 18  44 bytes   character info forward            (dispatcher:325-355)
/// </summary>
internal static partial class ExProtocol
{
    public const int PartyEntryStride = 123;
    public const int PartyListEntries = 6;

    /// <summary>
    /// Outer-frame header. C1 frames carry the size in one byte at [1], the head at [2] and the
    /// sub at [3]; C2 frames carry the big-endian size at [1..2], the head at [3] and the sub at
    /// [4] - exactly the shape of every answer constant in this file (C2 03 00 A4 01,
    /// C2 00 DC A4 04, C2 00 D8 A4 11).
    /// </summary>
    private static byte[] PartyHeader(bool wide, int size, byte sub)
    {
        byte[] packet = new byte[size];
        packet[0] = wide ? (byte)0xC2 : (byte)0xC1;
        if (wide)
        {
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)size);
            packet[3] = 0xA4;
            packet[4] = sub;
        }
        else
        {
            packet[1] = (byte)size;
            packet[2] = 0xA4;
            packet[3] = sub;
        }

        return packet;
    }

    /// <summary>
    /// Request echo: every 0xA4 handler treats the dword at frame[4..7] as the GameServer's
    /// serial and echoes it back (取证-C §二 preamble).
    /// </summary>
    public static uint PartyEcho(ReadOnlySpan<byte> raw) => raw.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(4, 4)) : 0u;

    // ---- 0x00 create party (sub_140011FD0) ----

    /// <summary>
    /// Request fields of sub 0x00, all pinned against sub_140011FD0 + the call-site machine
    /// code at 0x1400121C8-0x14001222B (S21-EXDataServer/docs/evidence/repair35/party-create-callsite.asm): name@[8..17], the variable Title at [19],
    /// PassWord@[60..63] (4 chars + NUL, v27/v28), MinLevel u16@66, MaxLevel u16@68,
    /// LeaderLevel u16@70 (also handed to sub_14000E960), UsePassWord@72, CurMemberCount@73,
    /// AcceptType@74, GensType@75, LeaderClass@76, nEnergyFaryEssentials u16@78.
    /// </summary>
    public readonly record struct PartyCreateRequest(
        string Name,
        string Title,
        string PassWord,
        ushort MinLevel,
        ushort MaxLevel,
        ushort Level,
        byte UsePassWord,
        byte CurMemberCount,
        byte AcceptType,
        byte GensType,
        uint Number = 0,
        byte Class = 0,
        ushort EnergyFairyEssentials = 0);

    public static PartyCreateRequest ParsePartyCreate(ReadOnlySpan<byte> raw) =>
        new(
            ReadFixed(raw, 8, 10),
            ReadFixed(raw, 19, 40),
            ReadFixed(raw, 60, 4),
            ReadU16(raw, 66),
            ReadU16(raw, 68),
            ReadU16(raw, 70),
            raw.Length > 72 ? raw[72] : (byte)0,
            raw.Length > 73 ? raw[73] : (byte)0,
            raw.Length > 74 ? raw[74] : (byte)0,
            raw.Length > 75 ? raw[75] : (byte)0,
            ReadU32(raw, 4),
            // 11FD0:116 - the class byte the create path hands to sub_14000E960 (a8), which is
            // what sub_140015D40 writes into PartyRenewalMemberList.Class.
            raw.Length > 76 ? raw[76] : (byte)0,
            ReadU16(raw, 78));

    /// <summary>12-byte <c>C1 0C A4 00</c>: echo@4, ret i32@8 (0 ok / -1 create failed / -2 already queued).</summary>
    public static byte[] BuildPartyCreateAnswer(uint echo, int result)
    {
        byte[] packet = PartyHeader(false, 12, 0x00);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8, 4), result);
        return packet;
    }

    // ---- 0x01 waiting list page (sub_140010EE0) ----

    /// <summary>
    /// filter type@12 (0 = all, 1 = keyword, 2 = joinable), class@20, gens@21, name@22,
    /// echo@8.
    /// </summary>
    public readonly record struct PartyListRequest(byte Filter, byte CharacterClass, byte GensType, string Name);

    public static PartyListRequest ParsePartyList(ReadOnlySpan<byte> raw) =>
        new(
            raw.Length > 12 ? raw[12] : (byte)0,
            raw.Length > 20 ? raw[20] : (byte)0,
            raw.Length > 21 ? raw[21] : (byte)0,
            ReadFixed(raw, 22, 12));

    /// <summary>One 123-byte entry of the waiting list page, field offsets from the three query helpers.</summary>
    public readonly record struct PartyListEntry(
        string LeaderName,
        string Title,
        byte GensType,
        byte UsePassWord,
        byte CurrentMemberCount,
        ushort MinLevel,
        ushort MaxLevel);

    /// <summary>
    /// 768-byte <c>C2 03 00 A4 01</c> waiting-list page (sub_140010EE0, N-1 comment fix):
    /// echo = request u32@4 lands at [8..11], the entry count (max 6) at [12..15], the request's
    /// page u32@8 at [16..19], the total-page count at [20..23], then six 123-byte entries whose
    /// base is [28] (the "5x128 + 98" copy at 10EE0:114-147 is one 738-byte unrolled block, not
    /// a stride): Title@+0 (41), GensType@+41, UsePassWord@+42, CurMemberCount@+43,
    /// MinLevel@+44, MaxLevel@+46, PartyLeaderName@+48. The tail bytes after the last entry are
    /// not pinned by the pseudo-code and stay zero.
    /// </summary>
    public static byte[] BuildPartyListAnswer(ReadOnlySpan<PartyListEntry> entries, uint echo = 0, uint page = 0, int pageCount = 0)
    {
        byte[] packet = PartyHeader(true, 768, 0x01);
        int count = Math.Min(entries.Length, PartyListEntries);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), echo);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12, 4), count);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), page);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(20, 4), pageCount);
        for (int i = 0; i < count; i++)
        {
            PartyListEntry entry = entries[i];
            int offset = 28 + PartyEntryStride * i;
            WriteFixedString(packet.AsSpan(offset, 41), entry.Title);
            packet[offset + 41] = entry.GensType;
            packet[offset + 42] = entry.UsePassWord;
            packet[offset + 43] = entry.CurrentMemberCount;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset + 44, 2), entry.MinLevel);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset + 46, 2), entry.MaxLevel);
            WriteFixedString(packet.AsSpan(offset + 48, 11), entry.LeaderName);
        }

        return packet;
    }

    // ---- 0x02 join (sub_140011620) ----

    /// <summary>leader Name@15 (10B, 11620:86 - compared against the party node names), own
    /// Name@4 (10B, 11620:87 - the WZ_GetPartyMatchingWaitList member key), u16@23 (the leader
    /// name field's packed number tail), echo@12, level@40, tolerance@52.</summary>
    public readonly record struct PartyJoinRequest(
        string LeaderName,
        string Name,
        ushort MemberNumber,
        ushort Echo,
        int Level,
        int LevelTolerance,
        uint Number = 0,
        byte Type = 0,
        string Password = "");

    public static PartyJoinRequest ParsePartyJoin(ReadOnlySpan<byte> raw) =>
        new(
            ReadFixed(raw, 15, 10),
            ReadFixed(raw, 4, 10),
            ReadU16(raw, 23),
            ReadU16(raw, 12),
            (int)ReadI32(raw, 40),
            (int)ReadI32(raw, 52),
            ReadU32(raw, 32),
            raw.Length > 45 ? raw[45] : (byte)0,
            ReadFixed(raw, 26, 4));

    /// <summary>
    /// 68-byte <c>C1 44 A4 02</c> (sub_140011620:374-384, N-1 comment fix; EX-A07): the request's
    /// u32@32 at [4..7], the verdict i32 at [8..11], the recruit row's <b>UsePassWord</b> column at
    /// [12] (<c>v58 = v4</c>, 11620:381), zero at [13] (<c>v59 = 0</c>) and the resolved leader's
    /// name (10 chars + NUL) at [14..24]; [25..65] are memset-cleared in the native (v61/v62) and
    /// stay zero here. The verdict set the native uses is {0 ok, -1, -2, -3 (refused / password /
    /// level), -4, -5, -7 (party full)}.
    /// <para>EX-A07: <paramref name="usePassWord"/> is the native tri-state of the column, not the
    /// request's type byte - +1/any atoi value when the column exists, -1 when the proc returns a
    /// row without it (sub_140022730's sentinel) and 0 on every path that answers before the
    /// PassWordInfo read (the <c>v4 = 0</c> initial of 11620:78, kept by the -3/-4 refusals and by
    /// the -2 refusal when the read itself failed). GS copies [8..63] verbatim into its EF/02
    /// frame, so the client only sees the right value if this byte is the column.</para>
    /// <para>EX-A10: [14..24] carries <paramref name="request"/>'s <see cref="PartyJoinRequest.LeaderName"/>,
    /// not the applicant's name - the native writes <c>Str2</c> there (11620:376-383, <c>v60 ← Str2</c>)
    /// and the random-draw leg has already replaced <c>Str2</c>/<c>LeaderName</c> with the drawn
    /// leader (11620:190-194, HandlePartyJoinAsync <c>request with { LeaderName = ... }</c>), so
    /// early exits (-3/-4) answer with the frame's original value. GS copies [8..63] into the
    /// client's EF/02, so writing the applicant here made the client show the wrong name.</para>
    /// </summary>
    public static byte[] BuildPartyJoinAnswer(PartyJoinRequest request, int result, int usePassWord)
    {
        byte[] packet = PartyHeader(false, 68, 0x02);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), request.Number);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8, 4), result);
        packet[12] = unchecked((byte)usePassWord);
        WriteFixedString(packet.AsSpan(14, 11), request.LeaderName);
        return packet;
    }

    /// <summary>
    /// 8-byte <c>C1 08 A4 08</c> "an applicant is waiting", addressed to the leader's slot.
    /// <para>EX-A02: the native (sub_140011620:363-372) writes the party node's <b>dword[21]</b>
    /// into <c>[4..7]</c> as a full 32-bit value - <c>Str1 = 144967873; v56 = lpMem[21]</c>, one
    /// 4-byte store - not the u16 name-tail at frame[23]. The GS consumer routes by
    /// <c>I32(raw,4)</c> (<c>ExDataServerOuterProtocol.cs:695</c>), so a u16-only write would
    /// leave [6..7] at zero and, worse, send the wrong number whenever the name tail differs
    /// from the leader's user index.</para>
    /// </summary>
    public static byte[] BuildPartyApplicantNotify(uint leaderNumber)
    {
        byte[] packet = PartyHeader(false, 8, 0x08);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), leaderNumber);
        return packet;
    }

    /// <summary>
    /// 44-byte <c>C1 2C A4 05</c> in the shape sub_1400127D0 (auto-accept) emits: the leader
    /// number at [8..11] comes from the party node (dword[21]) and [12..15] carries the joined
    /// member's number; [16] is the constant 2 the auto-accept leg stamps (the standard leg
    /// echoes frame[12] there), [19..28] the member name and [30..39] stay zero (the native
    /// never writes them on this leg - 0127D0 has no store past v28).
    /// </summary>
    public static byte[] BuildPartyAutoAcceptAnswer(int result, int leaderNumber, int memberNumber, byte sendType, string memberName)
    {
        byte[] packet = PartyHeader(false, 44, 0x05);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4, 4), result);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8, 4), leaderNumber);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12, 4), memberNumber);
        packet[16] = 2;
        packet[17] = sendType;
        WriteFixedString(packet.AsSpan(19, 10), memberName);
        return packet;
    }

    // ---- 0x03 party detail (sub_1400111D0) ----

    /// <summary>leader Name@8 (11B), u16@16, echo@4.</summary>
    public readonly record struct PartyDetailRequest(string LeaderName, ushort Echo);

    public static PartyDetailRequest ParsePartyDetail(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 8, 11), ReadU16(raw, 16));

    /// <summary>
    /// 68-byte <c>C1 44 A4 03</c> party detail (sub_1400111D0:46-117, N-2 fix): the request's
    /// u32@4 at [4..7], the result i32 at [8..11] (-1 default, 0 when the WZ_GetPartyMatchingWaitList
    /// row exists), the in-memory member-table state byte at [12] (0xFF = absent), the wait row's
    /// LeaderName (10 chars) at [13..22], UsePassWord at [24] (v28 ← the PassWordInfo column,
    /// -1 when the column is missing), GensType at [25] (v29 ← the PassWordInfo column, -1 when
    /// missing), the 40-byte Title at [26..65] (only when the PassWordInfo row exists) and the
    /// wait row's JoinType at [67] (v33, -1 when the column is missing). [23] and [66] are
    /// never written by the native and stay zero here.
    /// </summary>
    public static byte[] BuildPartyDetailAnswer(
        string waitLeaderName,
        int result,
        uint echo,
        byte leaderState,
        byte usePassWord,
        byte gensType,
        string title,
        byte joinType)
    {
        byte[] packet = PartyHeader(false, 68, 0x03);
        if (waitLeaderName.Length > 0)
        {
            WriteFixedString(packet.AsSpan(13, 10), waitLeaderName);
        }

        if (title.Length > 0)
        {
            WriteFixedString(packet.AsSpan(26, 40), title);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8, 4), result);
        packet[12] = leaderState;
        packet[24] = usePassWord;
        packet[25] = gensType;
        packet[67] = joinType;
        return packet;
    }

    // ---- 0x04 leader member list (sub_1400114D0) ----

    /// <summary>leader Name@8 (11B).</summary>
    public readonly record struct PartyMemberListRequest(string LeaderName);

    public static PartyMemberListRequest ParsePartyMemberList(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 8, 11));

    /// <summary>
    /// 220-byte <c>C2 00 DC A4 04</c> (sub_1400114D0:37-62, N-3 fix): [8..11] = the request's
    /// u32@4, [12..15] = the row count sub_1400145D0 fetched, [16..19] = 0 (v13), then ten
    /// 20-byte member records (145D0:20-45): MemberName@+0 (11B), Class@+11,
    /// MemberLevel@+12 (i32), JoinType@+16, and [+17..19] stay at the memset zero.
    /// Both the 0x04 handler and the 0x17 borrow leg build this frame from
    /// WZ_GetPartyMatchingWaitListForLeader - the in-memory party slots are never the source.
    /// </summary>
    public static byte[] BuildPartyWaitMemberListAnswer(ReadOnlySpan<PartyWaitMember> members, uint echo)
    {
        byte[] packet = PartyHeader(true, 220, 0x04);
        int count = Math.Min(10, members.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), echo);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12, 4), count);
        for (int i = 0; i < count; i++)
        {
            int offset = 20 + 20 * i;
            WriteFixedString(packet.AsSpan(offset, 11), members[i].Name);
            packet[offset + 11] = members[i].Class;
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(offset + 12, 4), members[i].Level);
            packet[offset + 16] = members[i].JoinType;
        }
        return packet;
    }

    // ---- 0x05 join approval (sub_1400102E0) ----

    /// <summary>One 20-byte wait-member record of sub_1400145D0 (Name/Class/MemberLevel/JoinType).</summary>
    public readonly record struct PartyWaitMember(string Name, byte Class, int Level, byte JoinType);

    /// <summary>
    /// target@26 (10B), name@15 (10B), <b>accept@12 (==1 accepts, 102E0:163-164)</b>,
    /// create flag@13, <b>silent@14</b> (0 = standard leg with the 44B answers;
    /// non-zero = enqueue without sending, 102E0:149/159 + :320-330), u16@23, u32@28.
    /// <para><c>Type</c> is the answer's [16] echo — the native writes the same <c>[12]</c> byte
    /// there (102E0 answer <c>v49 = a2[12]</c>), so it duplicates <c>Accept</c>.</para>
    /// </summary>
    public readonly record struct PartyApproveRequest(
        string Target,
        string Name,
        byte Accept,
        byte Type,
        ushort MemberNumber,
        uint Echo28,
        uint Number = 0,
        byte Flag13 = 0,
        int Level = 0,
        int MemberLevel = 0,
        byte MemberClass = 0,
        bool Silent = false);

    public static PartyApproveRequest ParsePartyApprove(ReadOnlySpan<byte> raw) =>
        new(
            ReadFixed(raw, 26, 10),
            ReadFixed(raw, 15, 10),
            raw.Length > 12 ? raw[12] : (byte)0,
            raw.Length > 12 ? raw[12] : (byte)0,
            ReadU16(raw, 23),
            ReadU32(raw, 28),
            ReadU32(raw, 4),
            raw.Length > 13 ? raw[13] : (byte)0,
            ReadI32(raw, 44),
            // 102E0:230 - sub_14000E960 gets the member level from dword@40 and the class from
            // byte@48; those two are the PartyRenewalMemberList columns (cLevel/Class).
            ReadI32(raw, 40),
            raw.Length > 48 ? raw[48] : (byte)0,
            raw.Length > 14 && raw[14] != 0);

    /// <summary>
    /// 44-byte <c>C1 2C A4 05</c>: echo@4, name@8 (11B), result@20. The same buffer is sent
    /// twice - once to the requester and once to the peer when it is online - and the second
    /// send is marked by the byte at [17] (the native's btSendType).
    /// </summary>
    public static byte[] BuildPartyApproveAnswer(PartyApproveRequest request, int result, byte sendType, int targetNumber = -1)
    {
        byte[] packet = PartyHeader(false, 44, 0x05);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4, 4), result);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), request.Number);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12, 4), targetNumber);
        packet[16] = request.Type;
        packet[17] = sendType;
        packet[18] = request.Flag13;
        WriteFixedString(packet.AsSpan(19, 10), request.Target);
        WriteFixedString(packet.AsSpan(30, 10), request.Name);
        return packet;
    }

    // ---- 0x06 cancel / dismiss (sub_140010A80) ----

    /// <summary>flag@4 (1 = leave the wait list, 0 = disband), name@5 (11B), u32@12, u32@16.</summary>
    public readonly record struct PartyCancelRequest(string Name, byte Flag, uint Echo12, uint Echo16);

    public static PartyCancelRequest ParsePartyCancel(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 5, 11), raw.Length > 4 ? raw[4] : (byte)0, ReadU32(raw, 12), ReadU32(raw, 16));

    /// <summary>
    /// 16-byte <c>C1 10 A4 06</c>: flag echo@8, u32@12 from the request. The native sends one
    /// frame per affected member (the caller's own answer included).
    /// </summary>
    public static byte[] BuildPartyCancelAnswer(PartyCancelRequest request, int result = 0, uint? recipient = null)
    {
        byte[] packet = PartyHeader(false, 16, 0x06);
        packet[4] = request.Flag;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), recipient ?? request.Echo16);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12, 4), result);
        return packet;
    }

    // ---- 0x07 change leader (sub_14000FF30) ----

    /// <summary>Member Name@4 (11B), dword@16, mode byte@20 (sub_140266130 / sub_14000FF30).</summary>
    public readonly record struct PartyChangeLeaderRequest(string MemberName, uint Echo16, byte Mode20);

    public static PartyChangeLeaderRequest ParsePartyChangeLeader(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 4, 11), ReadU32(raw, 16), raw.Length > 20 ? raw[20] : (byte)0);

    /// <summary>
    /// 20-byte <c>C1 14 A4 07</c>: echo@4, member number@8 <b>(i32 = the member's session
    /// number)</b>, result@12, sender byte@16 (0 = requester, 1 = the new leader's slot).
    /// <para>R-1: the native writes the slot's session number (<c>sub_14000FF30:84/138</c>) and
    /// the GS consumer reads <c>*(int*)(a2+8)</c> as a user-table index. <c>PartySlot.UserNumber</c>
    /// is the member's <b>level</b> (min-level SQL), so it must never feed this field.</para>
    /// </summary>
    public static byte[] BuildPartyChangeLeaderAnswer(uint echo, uint memberNumber, byte result, byte sendType)
    {
        byte[] packet = PartyHeader(false, 20, 0x07);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), memberNumber);
        packet[12] = result;
        packet[16] = sendType;
        return packet;
    }

    // ---- 0x11 member snapshot broadcast (sub_14000FB90) ----

    /// <summary>
    /// Test twin of the host's BuildPartySnapshot: the 216-byte 0xA4/11 frame with the
    /// broadcastOnly (empty) form - count 0 and the five member blocks left at the native's
    /// template (FB90:59-92: State/LocalIndex+1 = -1, everything else zero).
    /// </summary>
    public static byte[] BuildPartySnapshotFor(PartyNode party, int recipientIndex, bool empty)
    {
        PartySlot recipient = party.Slots[recipientIndex];
        byte[] packet = PartyHeader(true, 216, 0x11);
        InitializePartySnapshotBlocks(packet);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), empty ? 0u : (uint)party.CountConnected());

        byte[] leader = new byte[FriendNameLength];
        WriteFixedString(leader, party.LeaderName);
        leader.AsSpan(0, 8).CopyTo(packet.AsSpan(12));
        leader.AsSpan(7, 3).CopyTo(packet.AsSpan(19));

        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(24, 4), (uint)party.Serial);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(28, 4), (uint)recipient.State);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(32, 4), (uint)recipientIndex);
        if (!empty)
        {
            FillPartySnapshotBlocks(packet, party, recipient);
        }

        return packet;
    }

    /// <summary>
    /// The five 36-byte member blocks at 36 + 36*i (sub_14000FB90:113-167): +0 Occupied,
    /// +4 "is this the recipient's slot", +8..17 name (8+2), +20 State, +24 LocalIndex+1,
    /// +28 UserNumber, +32 Handover.
    /// </summary>
    internal static void InitializePartySnapshotBlocks(byte[] packet)
    {
        for (int i = 0; i < PartyNode.SlotCount; i++)
            packet.AsSpan(36 + 36 * i + 20, 8).Fill(0xFF);
    }

    internal static void FillPartySnapshotBlocks(byte[] packet, PartyNode party, PartySlot recipient)
    {
        for (int i = 0; i < PartyNode.SlotCount; i++)
        {
            PartySlot slot = party.Slots[i];
            if (slot.Occupied == 0)
            {
                continue;
            }

            int baseOffset = 36 + 36 * i;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(baseOffset, 4), (uint)slot.Occupied);
            BinaryPrimitives.WriteUInt32LittleEndian(
                packet.AsSpan(baseOffset + 4, 4),
                slot.LocalIndex == recipient.LocalIndex ? 1u : 0u);
            byte[] name = new byte[FriendNameLength];
            WriteFixedString(name, slot.Name);
            name.AsSpan(0, 8).CopyTo(packet.AsSpan(baseOffset + 8));
            name.AsSpan(8, 2).CopyTo(packet.AsSpan(baseOffset + 16));
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(baseOffset + 20, 4), (uint)slot.State);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(baseOffset + 24, 4), (uint)(slot.LocalIndex + 1));
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(baseOffset + 28, 4), (uint)slot.UserNumber);
            packet[baseOffset + 32] = slot.Handover;
        }
    }

    // ---- 0x12 member sync (dispatcher:247-312) ----

    /// <summary>
    /// Dispatcher 3FC0:247-309: request[4..7] is the party key; request[8..141]
    /// moves to answer[12..145]. Answer[4] is the recipient and [8] the party key.
    /// </summary>
    public static byte[] BuildPartySyncAnswer(ReadOnlySpan<byte> raw, uint userIndex, uint partyIndex)
    {
        byte[] packet = PartyHeader(false, 148, 0x12);
        if (raw.Length > 8)
        {
            raw.Slice(8, Math.Min(136, raw.Length - 8)).CopyTo(packet.AsSpan(12));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), userIndex);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), partyIndex);
        return packet;
    }

    // ---- 0x13 member offline notice (sub_1400122F0) ----

    /// <summary>target Name@8, self Name@19 (11B), u16@27.</summary>
    public readonly record struct PartyMemberOfflineRequest(string Target, string Name, ushort Echo27);

    public static PartyMemberOfflineRequest ParsePartyMemberOffline(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 8, 11), ReadFixed(raw, 19, 11), ReadU16(raw, 27));

    /// <summary>
    /// 20-byte <c>C1 14 A4 13</c>: echo@4, member number@8, flag@12, sender byte@16
    /// (0 = requester, 1 = target's slot, 2 = target, native values).
    /// </summary>
    public static byte[] BuildPartyMemberOfflineAnswer(uint echo, ushort memberNumber, byte flag, byte sendType)
    {
        byte[] packet = PartyHeader(false, 20, 0x13);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8, 2), memberNumber);
        packet[12] = flag;
        packet[16] = sendType;
        return packet;
    }

    // ---- 0x14 member change / leave notice (sub_14000F7A0) ----

    /// <summary>
    /// 20-byte <c>C1 14 A4 14</c>: member number@4 (i32 = the recipient slot's session number),
    /// type@8, name@9 (11B). Native <c>sub_14000F7A0</c> fans this out to every
    /// <c>Occupied &amp;&amp; Connected</c> slot; the GS consumer converts it to the 16-byte
    /// client frame <c>C1 10 EF 10</c> (immediate <c>284102849 = 0x10EF10C1</c>).
    /// <para>The native call is in the EXDS <c>0xA4/07</c> handler after the branch work and
    /// is sent once for every occupied, connected slot. The frame's [4] is that slot's state,
    /// [8] is request [20] with 11 normalized to 1, and [9..19] is the request member name.</para>
    /// </summary>
    public static byte[] BuildPartyMemberChangeNotify(uint memberNumber, byte type, string name)
    {
        byte[] packet = PartyHeader(false, 20, 0x14);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), memberNumber);
        packet[8] = type;
        WriteFixedString(packet.AsSpan(9, 11), name);
        return packet;
    }

    // ---- 0x15 recruit info (sub_140012570) ----

    /// <summary>Name@4 (11B).</summary>
    public readonly record struct PartyRecruitRequest(string Name);

    public static PartyRecruitRequest ParsePartyRecruit(ReadOnlySpan<byte> raw) => new(ReadFixed(raw, 4, 11));

    /// <summary>
    /// 68-byte <c>C1 44 A4 15</c>: Title@8 (41B), MinLevel@49, MaxLevel@51, UsePassWord@53,
    /// AcceptType@54, ret i32@56 (1 = row found, -1 = no row - the native's success value on
    /// this sub is 1, not 0).
    /// </summary>
    public static byte[] BuildPartyRecruitAnswer(WaitMatchingEntry? entry, uint echo = 0)
    {
        byte[] packet = PartyHeader(false, 68, 0x15);
        if (entry is not null)
        {
            WriteFixedString(packet.AsSpan(12, 40), entry.Title);
            WriteFixedString(packet.AsSpan(53, 5), entry.PassWord);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(58, 2), (ushort)Math.Clamp(entry.MinLevel, 0, ushort.MaxValue));
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(60, 2), (ushort)Math.Clamp(entry.MaxLevel, 0, ushort.MaxValue));
            packet[62] = entry.UsePassWord ? (byte)1 : (byte)0;
            packet[63] = entry.AcceptType;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(64, 2), (ushort)entry.EnergyFairyEssentials);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8, 4), entry is null ? -1 : 1);
        return packet;
    }

    // ---- 0x16 friend invite push (sub_140012AC0) ----

    /// <summary>
    /// 48-byte <c>C1 30 A4 16</c> pushed to the invited friend's GameServer: target name@4
    /// (11B), u32@16 (number), byte@20, u32@24/28/32 from the request's [36]/[40]/[44].
    /// </summary>
    public static byte[] BuildPartyInviteFriendPush(
        string targetName,
        ushort targetNumber,
        byte flag,
        uint value40,
        uint value44,
        uint value48)
    {
        byte[] packet = PartyHeader(false, 48, 0x16);
        WriteFixedString(packet.AsSpan(4, 11), targetName);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(16, 2), targetNumber);
        packet[20] = flag;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(24, 4), value40);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(28, 4), value44);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(32, 4), value48);
        return packet;
    }

    // ---- 0x17 friend-info fill (sub_140012F40) ----

    /// <summary>
    /// 0x17 friend-info fill request (sub_140012F40:29-36): the LEADER name travels at [15..24]
    /// and the MEMBER (the friend asking to join) name at [4..13]; the byte at [36] splits the
    /// legs; u16@12 is the member-name tail the native copies around; u32@28 is the echo of the
    /// borrowed 0xA4/03 answer.
    /// </summary>
    public readonly record struct PartyFriendInfoRequest(string LeaderName, string MemberName, byte Flag16, uint DetailEcho);

    public static PartyFriendInfoRequest ParsePartyFriendInfo(ReadOnlySpan<byte> raw) =>
        new(
            ReadFixed(raw, 15, 10),
            ReadFixed(raw, 4, 10),
            raw.Length > 36 ? raw[36] : (byte)0,
            ReadU32(raw, 28));

    /// <summary>12-byte <c>C1 0C A4 17</c>: the user index at [4..5] and the verdict byte at [8].</summary>
    public static byte[] BuildPartyFriendInfoAnswer(uint userIndex, byte result)
    {
        byte[] packet = PartyHeader(false, 12, 0x17);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), userIndex);
        packet[8] = result;
        return packet;
    }

    // ---- 0x18 character info forward (dispatcher:325-355) ----

    /// <summary>
    /// 44-byte <c>C1 2C A4 18</c>. The native builds it from a fixed constant
    /// (413412545) plus [4] = -1 and then copies the request's [12..40] block verbatim:
    /// name@12 (8B) + u16@20, name@23 (8B) + u16@31, u32@36, byte@40.
    /// </summary>
    public static byte[] BuildPartyCharacterForward(ReadOnlySpan<byte> raw)
    {
        byte[] packet = PartyHeader(false, 44, 0x18);
        packet.AsSpan(4, 4).Fill(0xFF);
        if (raw.Length >= 12) raw.Slice(8, 4).CopyTo(packet.AsSpan(8));
        if (raw.Length > 12)
        {
            raw.Slice(12, Math.Min(29, raw.Length - 12)).CopyTo(packet.AsSpan(12));
        }

        return packet;
    }

    private static int ReadI32(ReadOnlySpan<byte> source, int offset) =>
        offset + 3 < source.Length ? BinaryPrimitives.ReadInt32LittleEndian(source.Slice(offset, 4)) : 0;
}
