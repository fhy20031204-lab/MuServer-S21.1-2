using System.Buffers.Binary;

namespace MuServer.EXDataServer;

/// <summary>
/// Wire layouts of the outer (non-tunnelled) EXDataServer heads: 0x17, 0x70, 0x7C, 0xA4, 0xBF.
///
/// Two rules apply to every family in this file and they are NOT the friend family's rules:
///  1. Outer frames are sent BARE (sub_140023AA0 → WSASend). Only the friend family
///     (0x60..0x74/0xA0/0xA2) goes through the 0xE1 wrapper (sub_140005BF0). See
///     sub_14000FB90:170 (216-byte 0xA4/0x11 sent through 23AA0) versus sub_1400084D0:48
///     (28-byte 0x62 sent through 5BF0).
///  2. The sub-code byte of an outer frame is at raw[3] for C1 and raw[4] for C2
///     (sub_140003FC0:111 and :361 test `*(byte*)a3 != 0xC1`), but the HANDLER bodies never
///     re-base their offsets: sub_14000DB40 / sub_14000DCA0 read +4/+6/+17/+19 on C1 layout
///     unconditionally. A C2 outer frame is therefore mis-parsed in the original too - that
///     is copied here instead of "fixed", because a GameServer that sends C2 for these heads
///     gets the native answer from the native server.
/// </summary>
internal static partial class ExProtocol
{
    // ------------------------------------------------------------------
    // Outer 0x70 - name/account record registration (sub_140004930)
    // ------------------------------------------------------------------

    /// <summary>
    /// Outer 0x70 and 0x72 both read the cache record out of the same four fields:
    /// Name@32 (11B), Account@6 (11B), Number@4 (u16), Token@24 (qword). 0x70 hands it
    /// straight to sub_140002AC0; 0x72 additionally synthesises the 0x60 frame out of
    /// Number@4 / Name@32 / u16@40.
    /// </summary>
    public readonly record struct NameRegistrationRequest(
        ushort Number,
        string Account,
        ulong Token,
        string Name,
        ushort PortalNumber);

    public static NameRegistrationRequest ParseNameRegistration(ReadOnlySpan<byte> raw) =>
        new(
            ReadU16(raw, 4),
            ReadFixed(raw, 6, 11),
            ReadU64(raw, 24),
            ReadFixed(raw, 32, 11),
            ReadU16(raw, 40));

    // ------------------------------------------------------------------
    // Outer 0x71 - single-player offline (sub_140003FC0 case 113)
    // ------------------------------------------------------------------

    /// <summary>
    /// Outer 0x71 reads Name@17 (10 bytes on the wire - the node stores 11 but the eleventh
    /// byte never travels, 复查卷 0x60 §note 2), the serial at u16@4 and the shop token at
    /// u32@24. The double gate of the native handler is
    /// <code>cache[name] &amp;&amp; cache[name].Serial == u16@4 &amp;&amp; cache[name].ServerCode == record.ServerCode</code>
    /// (sub_140003FC0:142-143 - the PAIR32 makes the ServerCode the HIGH half and the frame
    /// u16 the LOW half, and v75 is the record's [32..35] qword slot).
    /// </summary>
    public readonly record struct PlayerOfflineRequest(ushort Serial, string Name, uint ShopToken);

    public static PlayerOfflineRequest ParsePlayerOffline(ReadOnlySpan<byte> raw) =>
        new(ReadU16(raw, 4), ReadFixed(raw, 17, FriendNameLength), ReadU32(raw, 24));

    // ------------------------------------------------------------------
    // Outer 0x17 - party handover (sub_140003FC0 case 23)
    // ------------------------------------------------------------------

    /// <summary>0x17/00: member name@6 (10B), handover flag@17. No answer frame at all.</summary>
    public readonly record struct PartyHandoverStateRequest(string Name, byte Flag);

    public static PartyHandoverStateRequest ParsePartyHandoverState(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 6, FriendNameLength), raw.Length > 17 ? raw[17] : (byte)0);

    /// <summary>0x17/01: echo u16@4, member name@6 (10B), own slot@17, target slot@18 (both must be &lt; 5).</summary>
    public readonly record struct PartyHandoverRequest(ushort Echo, string Name, byte FromSlot, byte ToSlot);

    public static PartyHandoverRequest ParsePartyHandover(ReadOnlySpan<byte> raw) =>
        new(ReadU16(raw, 4), ReadFixed(raw, 6, FriendNameLength),
            raw.Length > 17 ? raw[17] : (byte)0xFF,
            raw.Length > 18 ? raw[18] : (byte)0xFF);

    /// <summary>
    /// 14-byte <c>C1 0E 17 01</c> answer (constant 18288321, sub_14000DB40:22). The native
    /// builder only writes [0..7] and [10..13]: [4] is the verdict, [6..7] the echo,
    /// [10..11] / [12..13] the two halves of v22. [5] and [8..9] are stack residue and are
    /// zeroed here.
    /// </summary>
    public static byte[] BuildPartyHandoverAnswer(byte result, ushort echo, ushort low, ushort high)
    {
        byte[] packet = new byte[14];
        packet[0] = 0xC1;
        packet[1] = 14;
        packet[2] = 0x17;
        packet[3] = 0x01;
        packet[4] = result;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), echo);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(10, 2), low);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(12, 2), high);
        return packet;
    }

    // ------------------------------------------------------------------
    // Outer 0xBF - MuHelperPlus (sub_140003FC0 case 191)
    // ------------------------------------------------------------------

    /// <summary>0xBF/00: echo u32@4, helper name@19 (10B).</summary>
    public readonly record struct MuHelperRegisterRequest(uint Echo, string Name);

    public static MuHelperRegisterRequest ParseMuHelperRegister(ReadOnlySpan<byte> raw) =>
        new(ReadU32(raw, 4), ReadFixed(raw, 19, FriendNameLength));

    /// <summary>
    /// 12-byte <c>C1 0C BF 00</c> answer (constant 12520641). [8] is the verdict: 1 = the
    /// user node exists and is in no party, so the helper registration is accepted;
    /// 0 = "find user NULL" (MuHelperPlus.cpp:32) or "find party != NULL" (MuHelperPlus.cpp:40).
    /// The native leaves [9..11] as stack residue - zeroed here.
    /// </summary>
    public static byte[] BuildMuHelperRegisterAnswer(uint echo, byte result)
    {
        byte[] packet = new byte[12];
        packet[0] = 0xC1;
        packet[1] = 12;
        packet[2] = 0xBF;
        packet[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        packet[8] = result;
        return packet;
    }

    /// <summary>
    /// 0xBF/01 inbound block: echo u32@4, requester name@8, switch@19, level u32@20, and four
    /// 11-byte helper names at +24/+35/+46/+57. The native also echoes [24..67] back verbatim.
    /// </summary>
    public readonly record struct MuHelperSyncRequest(
        uint Echo,
        string Name,
        byte Switch,
        uint Level,
        byte[] Block);

    public static MuHelperSyncRequest ParseMuHelperSync(ReadOnlySpan<byte> raw)
    {
        byte[] block = new byte[44];
        if (raw.Length > 24)
        {
            raw.Slice(24, Math.Min(44, raw.Length - 24)).CopyTo(block);
        }

        return new MuHelperSyncRequest(
            ReadU32(raw, 4),
            ReadFixed(raw, 8, FriendNameLength),
            raw.Length > 19 ? raw[19] : (byte)0,
            ReadU32(raw, 20),
            block);
    }

    /// <summary>Helper names of the 0xBF/01 block: four 11-byte slots, the native skips any name shorter than 3.</summary>
    public static string[] MuHelperNames(ReadOnlySpan<byte> block)
    {
        string[] names = new string[4];
        for (int i = 0; i < names.Length; i++)
        {
            int offset = 11 * i;
            names[i] = offset < block.Length ? ReadFixed(block[offset..], 0, Math.Min(11, block.Length - offset)) : string.Empty;
        }

        return names;
    }

    /// <summary>
    /// 56-byte <c>C1 38 BF 01</c> answer (constant 29309121): [8] is the verdict
    /// (0 = stored, 1 = requester not in a party, 2 = a helper name belongs to another party),
    /// [9..52] echo the request's [24..67] verbatim, [53..55] are stack residue in the native.
    /// </summary>
    public static byte[] BuildMuHelperSyncAnswer(uint echo, byte result, ReadOnlySpan<byte> block)
    {
        byte[] packet = new byte[56];
        packet[0] = 0xC1;
        packet[1] = 56;
        packet[2] = 0xBF;
        packet[3] = 0x01;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        packet[8] = result;
        block[..Math.Min(block.Length, 44)].CopyTo(packet.AsSpan(9));
        return packet;
    }

    // ------------------------------------------------------------------
    // Shared helpers
    // ------------------------------------------------------------------

    private static ulong ReadU64(ReadOnlySpan<byte> source, int offset) =>
        offset + 7 < source.Length ? BinaryPrimitives.ReadUInt64LittleEndian(source.Slice(offset, 8)) : 0ul;

    private static string ReadFixed(ReadOnlySpan<byte> source, int offset, int length)
    {
        if (offset >= source.Length)
        {
            return string.Empty;
        }

        int available = Math.Min(length, source.Length - offset);
        return ReadFixedString(source.Slice(offset, available));
    }
}
