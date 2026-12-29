using System.Buffers.Binary;

namespace MuServer.EXDataServer;

/// <summary>
/// Wire layouts of the outer head 0x7C (personal shop / PersonalStore renewal), seven sub
/// codes: 0x00, 0x01, 0x02, 0x04, 0x05, 0x10, 0x20 (sub_140003FC0:176-207). Anything else is a
/// silent return in the native (:204).
///
/// Three facts drive every builder below and each has an anchor:
///  1. The sub code is at raw[3] for C1 and raw[4] otherwise (:177-181). The handlers still
///     read the C1 layout, so a C2 request is mis-parsed in the original too.
///  2. Every C2 length is BIG endian - [1] = high, [2] = low. Evidence: the 0x7C/0x20 builder
///     writes <c>BYTE1(v[0]) = BYTE1(n68); BYTE2(v[0]) = n68</c> (sub_14001DFF0, tail) and the
///     three independent size constants 0xD8 / 0xDC / 0x300 all decode correctly only that way.
///     (取证-C printed "C2 D8 00 7C"; that byte order is wrong - the constant 0x7CD800C2 lays
///     out as C2 00 D8 7C.)
///  3. The byte at [4] of every answer is the CONSTANT sub code, never a verdict. The verdict
///     lives at a per-sub offset (see <see cref="ShopVerdicts"/>).
/// </summary>
internal static partial class ExProtocol
{
    // ---- answer constants (frame header + constant sub byte) ----

    /// <summary>0x7C/0x00 - 216-byte register-item answer (14001A140:80).</summary>
    public static byte[] BuildShopRegisterAnswerPrefix() => ShopHeader(216, 0x00);

    /// <summary>0x7C/0x01 - 48-byte delete-item answer (14001AC90:30).</summary>
    public static byte[] BuildShopDeleteAnswerPrefix() => ShopHeader(48, 0x01);

    /// <summary>0x7C/0x02 - 40-byte shop profile answer (14001B660:26).</summary>
    public static byte[] BuildShopProfileAnswerPrefix() => ShopHeader(40, 0x02);

    /// <summary>0x7C/0x04 context reject - 32-byte answer (14001B940:65).</summary>
    public static byte[] BuildShopBuyRejectPrefix() => ShopHeader(32, 0x04);

    /// <summary>0x7C/0x05 and 0x7C/0x06 share the 864-byte body (14001B940:245, 14001CA00:118).</summary>
    public static byte[] BuildShopPurchaseAnswerPrefix() => ShopHeader(864, 0x06);

    /// <summary>0x7C/0x10 - 20-byte "slot released" broadcast (14001D630:328).</summary>
    public static byte[] BuildShopSlotReleasedPrefix() => ShopHeader(20, 0x10);

    /// <summary>0x7C/0x20 - 68-byte header + N x 800 (sub_14001DFF0 tail).</summary>
    public static byte[] BuildShopBroadcastPrefix(int bodyLength) => ShopHeader(68 + bodyLength, 0x20);

    /// <summary>0x7C/0x50 - 72-byte GremoryCase item push (sub_140019F30:37).</summary>
    public static byte[] BuildGremoryCasePrefix() => ShopHeader(72, 0x50);

    private static byte[] ShopHeader(int size, byte sub)
    {
        byte[] packet = new byte[size];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)size);
        packet[3] = 0x7C;
        packet[4] = sub;
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x00 - register / modify a shop slot (sub_14001A140)
    // ------------------------------------------------------------------

    /// <summary>
    /// Inbound fields of sub 0x00 (14001A140:62-78,300-370): Account@5 (11B), Name@16 (11B),
    /// AccountIndex@32 (i64), CharacterIndex@40 (i64), u16@48 (echoed), IsModify@72,
    /// the 144-byte slot record @76, then four unparsed blocks that are only echoed.
    /// </summary>
    public sealed class ShopRegisterRequest
    {
        public string Account { get; init; } = string.Empty;

        public string Name { get; init; } = string.Empty;

        public long AccountIndex { get; init; }

        public long CharacterIndex { get; init; }

        public ushort Echo { get; init; }

        public byte IsModify { get; init; }

        public byte[] Record { get; init; } = [];

        public byte[] Tail1 { get; init; } = [];

        public uint Tail2 { get; init; }

        public byte[] Tail3 { get; init; } = [];

        public uint Tail4 { get; init; }

        public uint SlotNumber => Record.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(Record.AsSpan(0, 4)) : uint.MaxValue;
    }

    public static ShopRegisterRequest ParseShopRegister(ReadOnlySpan<byte> raw) =>
        new()
        {
            Account = ReadFixed(raw, 5, 11),
            Name = ReadFixed(raw, 16, 11),
            AccountIndex = ReadI64(raw, 32),
            CharacterIndex = ReadI64(raw, 40),
            Echo = ReadU16(raw, 48),
            IsModify = raw.Length > 72 ? raw[72] : (byte)0,
            Record = Slice(raw, 76, 144),
            Tail1 = Slice(raw, 220, 16),
            Tail2 = ReadU32(raw, 236),
            Tail3 = Slice(raw, 240, 16),
            Tail4 = ReadU32(raw, 256),
        };

    /// <summary>
    /// 216-byte answer: [4] = 0 constant, Account@5, AccountIndex@16, echo@24, verdict@26,
    /// IsModify@27, the 144-byte slot record @28, then the four echoed tails. The native never
    /// writes [212..215] and still sends 216 bytes (14001A140:449); rewrite uses the established FF sentinel.
    /// </summary>
    public static byte[] BuildShopRegisterAnswer(ShopRegisterRequest request, byte verdict)
    {
        byte[] packet = BuildShopRegisterAnswerPrefix();
        ExProtocol.WriteFixedString(packet.AsSpan(5, 11), request.Account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), request.AccountIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(24, 2), request.Echo);
        packet[26] = verdict;
        packet[27] = request.IsModify;
        CopyInto(packet, 28, request.Record, 144);
        CopyInto(packet, 172, request.Tail1, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(188, 4), request.Tail2);
        CopyInto(packet, 192, request.Tail3, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(208, 4), request.Tail4);
        packet.AsSpan(212, 4).Fill(0xFF);
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x01 - delete one item from a slot (sub_14001AC90)
    // ------------------------------------------------------------------

    /// <summary>Account@5 (11B), raw@16 (8B), Name@24 (12B), u16@36, slot index@40.</summary>
    public readonly record struct ShopDeleteRequest(
        string Account,
        byte[] Echo8,
        string Name,
        ushort Echo16,
        uint Slot);

    public static ShopDeleteRequest ParseShopDelete(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 5, 11), Slice(raw, 16, 8), ReadFixed(raw, 24, 12), ReadU16(raw, 36), ReadU32(raw, 40));

    /// <summary>
    /// 48-byte answer: [4] = 1 constant, Account@5, echo8@16, echo16@36, slot@40, verdict@44.
    /// [24..35] and [38..39]/[45..47] are stack residue in the native (14001AC90:356,362).
    /// </summary>
    public static byte[] BuildShopDeleteAnswer(ShopDeleteRequest request, byte verdict)
    {
        byte[] packet = BuildShopDeleteAnswerPrefix();
        ExProtocol.WriteFixedString(packet.AsSpan(5, 11), request.Account);
        CopyInto(packet, 16, request.Echo8, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(36, 2), request.Echo16);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(40, 4), request.Slot);
        packet[44] = verdict;
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x02 - shop profile: name / sell type / pay type (sub_14001B660)
    // ------------------------------------------------------------------

    /// <summary>
    /// Account@5 (11B), 8 raw bytes@16, 8 raw bytes@24, Name@32 (11B), u32@44,
    /// ShopName@48 (45 chars, SQL_NTS), branch code@93, SellType@94.
    /// </summary>
    public sealed class ShopProfileRequest
    {
        public string Account { get; init; } = string.Empty;

        public byte[] Raw16 { get; init; } = [];

        public byte[] Raw24 { get; init; } = [];

        public string Name { get; init; } = string.Empty;

        public uint Echo { get; init; }

        public string ShopName { get; init; } = string.Empty;

        public byte Branch { get; init; }

        public byte SellType { get; init; }
    }

    public static ShopProfileRequest ParseShopProfile(ReadOnlySpan<byte> raw) =>
        new()
        {
            Account = ReadFixed(raw, 5, 11),
            Raw16 = Slice(raw, 16, 8),
            Raw24 = Slice(raw, 24, 8),
            Name = ReadFixed(raw, 32, 11),
            Echo = ReadU32(raw, 44),
            ShopName = ReadFixed(raw, 48, 45),
            Branch = raw.Length > 93 ? raw[93] : (byte)0xFF,
            SellType = raw.Length > 94 ? raw[94] : (byte)0,
        };

    /// <summary>
    /// 40-byte answer: [4] = 2 constant, [5..31] echo the request's [5..31],
    /// [32..35] = request u32@44, [36] = branch echo, [37] = SellType, [38] = verdict.
    /// The native leaves [39] unwritten (14001B660:26-40,142).
    /// </summary>
    public static byte[] BuildShopProfileAnswer(byte[] raw, byte verdict)
    {
        byte[] packet = BuildShopProfileAnswerPrefix();
        int copy = Math.Min(27, raw.Length - 5);
        if (copy > 0)
        {
            raw.AsSpan(5, copy).CopyTo(packet.AsSpan(5));
        }

        if (raw.Length >= 48)
        {
            raw.AsSpan(44, 4).CopyTo(packet.AsSpan(32));
        }

        packet[36] = raw.Length > 93 ? raw[93] : (byte)0;
        packet[37] = raw.Length > 94 ? raw[94] : (byte)0;
        packet[38] = verdict;
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x04 - buyer purchase validation (sub_14001B940)
    // ------------------------------------------------------------------

    /// <summary>
    /// Account@5 (11B), raw@16 (8B), u32@23, u32@28, i64@32, i64@40, owner Name@48,
    /// shop slot index@60, i64@64, raw@72 (16B).
    /// </summary>
    public sealed class ShopBuyRequest
    {
        public string Account { get; init; } = string.Empty;

        public byte[] Raw16 { get; init; } = [];

        public byte[] Raw23 { get; init; } = [];

        public uint Echo28 { get; init; }

        public long Value32 { get; init; }

        public long Value40 { get; init; }

        public string OwnerName { get; init; } = string.Empty;

        public int SlotIndex { get; init; }

        public long Value64 { get; init; }

        public byte[] Raw72 { get; init; } = [];
    }

    public static ShopBuyRequest ParseShopBuy(ReadOnlySpan<byte> raw) =>
        new()
        {
            Account = ReadFixed(raw, 5, 11),
            Raw16 = Slice(raw, 16, 8),
            Raw23 = Slice(raw, 23, 4),
            Echo28 = ReadU32(raw, 28),
            Value32 = ReadI64(raw, 32),
            Value40 = ReadI64(raw, 40),
            OwnerName = ReadFixed(raw, 48, 12),
            SlotIndex = (int)ReadU32(raw, 60),
            Value64 = ReadI64(raw, 64),
            Raw72 = Slice(raw, 72, 16),
        };

    /// <summary>32-byte reject answer: [4] = 4 constant, Account@5, i64@16, u32@24, verdict@28.</summary>
    public static byte[] BuildShopBuyReject(ShopBuyRequest request, byte verdict)
    {
        byte[] packet = BuildShopBuyRejectPrefix();
        ExProtocol.WriteFixedString(packet.AsSpan(5, 11), request.Account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), request.Value32);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(24, 4), request.Echo28);
        packet[28] = verdict;
        return packet;
    }

    /// <summary>
    /// 120-byte purchase order forwarded to the OWNER's GameServer connection
    /// (14001B940:245-266). The sub byte is 0x05 although the request was 0x04. [116..119] are
    /// never written by the native and still sent - zeroed here.
    /// </summary>
    public static byte[] BuildShopPurchaseOrder(
        NameCacheEntry owner,
        ShopBuyRequest request,
        int requesterSlot)
    {
        byte[] packet = ShopHeader(120, 0x05);
        byte[] ownerBytes = new byte[40];
        ExProtocol.WriteFixedString(ownerBytes.AsSpan(0, 11), owner.Name);
        ExProtocol.WriteFixedString(ownerBytes.AsSpan(11, 11), owner.Account);

        ownerBytes.AsSpan(11, 19).CopyTo(packet.AsSpan(5));
        ownerBytes.AsSpan(0, 11).CopyTo(packet.AsSpan(24));
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(36, 2), owner.Serial);
        ExProtocol.WriteFixedString(packet.AsSpan(40, 11), request.Account);
        CopyInto(packet, 51, request.Raw16, 8);
        // Native 1B940:254-257 deliberately overlaps request[23] at output[58], then
        // leaves [62..63] unwritten before the two qwords. This is not a packed layout.
        CopyInto(packet, 58, request.Raw23, 4);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(64, 8), request.Value32);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(72, 8), request.Value40);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(80, 4), request.Echo28);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(84, 4), requesterSlot);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(88, 4), request.SlotIndex);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(92, 8), request.Value64);
        CopyInto(packet, 100, request.Raw72, 16);
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x05 - cross-server purchase settlement (sub_14001CA00)
    // ------------------------------------------------------------------

    /// <summary>
    /// Buyer Account@5 (11B), buyer Name@16 (11B), u32@28, switch@32, i64@40, i64@48,
    /// owner Account@56 (11B), owner Name@67 (11B), target connection@84, shop slot@88.
    /// </summary>
    public sealed class ShopSettleRequest
    {
        public string Account { get; init; } = string.Empty;

        public string Name { get; init; } = string.Empty;

        public uint Echo28 { get; init; }

        public byte Switch { get; init; }

        public long Value40 { get; init; }

        public long Value48 { get; init; }

        public string OwnerAccount { get; init; } = string.Empty;

        public string OwnerName { get; init; } = string.Empty;

        public int TargetSlot { get; init; }

        public int ShopSlot { get; init; }
    }

    public static ShopSettleRequest ParseShopSettle(ReadOnlySpan<byte> raw) =>
        new()
        {
            Account = ReadFixed(raw, 5, 11),
            Name = ReadFixed(raw, 16, 11),
            Echo28 = ReadU32(raw, 28),
            Switch = raw.Length > 32 ? raw[32] : (byte)0,
            Value40 = ReadI64(raw, 40),
            Value48 = ReadI64(raw, 48),
            OwnerAccount = ReadFixed(raw, 56, 11),
            OwnerName = ReadFixed(raw, 67, 11),
            TargetSlot = (int)ReadU32(raw, 84),
            ShopSlot = (int)ReadU32(raw, 88),
        };

    /// <summary>
    /// 864-byte answer = 64-byte header + one 800-byte shop block (14001CA00:118-204).
    /// [4] = 6 constant, [40] = verdict byte, [64..863] = the block.
    /// </summary>
    public static byte[] BuildShopSettlementAnswer(ShopSettleRequest request, byte verdict, ReadOnlySpan<byte> block)
    {
        byte[] packet = BuildShopPurchaseAnswerPrefix();
        ExProtocol.WriteFixedString(packet.AsSpan(5, 11), request.Account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), request.Value40);
        ExProtocol.WriteFixedString(packet.AsSpan(24, 11), request.Name);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(36, 4), request.Echo28);
        packet[40] = verdict;
        ExProtocol.WriteFixedString(packet.AsSpan(41, 11), request.OwnerAccount);
        ExProtocol.WriteFixedString(packet.AsSpan(52, 11), request.OwnerName);
        if (block.Length > 0)
        {
            block[..Math.Min(ShopNode.BlockSize, block.Length)].CopyTo(packet.AsSpan(64));
        }

        return packet;
    }

    /// <summary>
    /// 72-byte <c>0x7C/0x50</c> GremoryCase item push (sub_140019F30:37-79):
    /// [8..11] = request u32@28, [16..17] = 4, [18] = ItemGUID byte, [19..43] = the 25-byte
    /// item, [48..51] = AuthCode, [56..63] = now, [64..71] = now + 604800.
    /// </summary>
    public static byte[] BuildGremoryCasePush(uint echo28, int itemGuid, ReadOnlySpan<byte> item, int authCode)
    {
        byte[] packet = BuildGremoryCasePrefix();
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), echo28);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(16, 2), 4);
        packet[18] = (byte)itemGuid;
        item[..Math.Min(25, item.Length)].CopyTo(packet.AsSpan(19));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(48, 4), authCode);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(56, 8), now);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(64, 8), now + 604800);
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x10 - buyer deletes a settled item (sub_14001D630)
    // ------------------------------------------------------------------

    /// <summary>Account@5 (11B), Name@16 (11B), u32@23 (echoed over the name tail), slot index@32.</summary>
    public readonly record struct ShopBuyDeleteRequest(string Account, string Name, uint Echo23, uint Slot);

    public static ShopBuyDeleteRequest ParseShopBuyDelete(ReadOnlySpan<byte> raw) =>
        new(ReadFixed(raw, 5, 11), ReadFixed(raw, 16, 11), ReadU32(raw, 23), ReadU32(raw, 32));

    /// <summary>
    /// 20-byte broadcast: [4] = 0x10 constant, Name@5 (11B), the released display slot@16.
    /// The native loops all 20 connections and sends it to each valid one (14001D630:333-342).
    /// </summary>
    public static byte[] BuildShopSlotReleased(string name, uint releasedSlot)
    {
        byte[] packet = BuildShopSlotReleasedPrefix();
        ExProtocol.WriteFixedString(packet.AsSpan(5, 11), name);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), releasedSlot);
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x20 - MuHelper bot buys the whole shelf (sub_14001BF50)
    // ------------------------------------------------------------------

    /// <summary>
    /// Buyer Account@5, buyer Name@16, u32@28, i64@32, seller Name@48, pay type@59,
    /// then the 144-byte slot record @60 (its +132 dword is the price).
    /// </summary>
    public sealed class ShopBotBuyRequest
    {
        public string Account { get; init; } = string.Empty;

        public string Name { get; init; } = string.Empty;

        public uint Echo28 { get; init; }

        public long Value32 { get; init; }

        public long Value40 { get; init; }

        public string SellerName { get; init; } = string.Empty;

        public byte PayType { get; init; }

        public byte[] Record { get; init; } = [];

        public uint Price => Record.Length >= 136 ? BinaryPrimitives.ReadUInt32LittleEndian(Record.AsSpan(132, 4)) : 0u;
    }

    public static ShopBotBuyRequest ParseShopBotBuy(ReadOnlySpan<byte> raw) =>
        new()
        {
            Account = ReadFixed(raw, 5, 11),
            Name = ReadFixed(raw, 16, 11),
            Echo28 = ReadU32(raw, 28),
            Value32 = ReadI64(raw, 32),
            Value40 = ReadI64(raw, 40),
            SellerName = ReadFixed(raw, 48, 11),
            PayType = raw.Length > 59 ? raw[59] : (byte)0,
            Record = Slice(raw, 60, 144),
        };

    /// <summary>
    /// 32-byte failure answer - the native reuses the 0x04 frame here, so the sub byte is 4
    /// although the request was 0x20 (14001BF50:66-72).
    /// </summary>
    public static byte[] BuildShopBotBuyReject(ShopBotBuyRequest request, byte verdict)
    {
        byte[] packet = BuildShopBuyRejectPrefix();
        ExProtocol.WriteFixedString(packet.AsSpan(5, 11), request.Account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), request.Value32);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(24, 4), request.Echo28);
        packet[28] = verdict;
        return packet;
    }

    /// <summary>
    /// 864-byte success answer (14001BF50:149-170,277-290): [4] = 6 constant, [40] = 0,
    /// [41..51] the literal <c>"_System_"</c>, the 144-byte record at [64..207]; the remaining
    /// 656 bytes are stack residue in the native and stay zero here.
    /// </summary>
    public static byte[] BuildShopBotBuyAnswer(ShopBotBuyRequest request, byte[] record)
    {
        byte[] packet = BuildShopPurchaseAnswerPrefix();
        ExProtocol.WriteFixedString(packet.AsSpan(5, 11), request.Account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), request.Value32);
        ExProtocol.WriteFixedString(packet.AsSpan(24, 11), request.Name);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(36, 4), request.Echo28);
        packet[40] = 0;
        ExProtocol.WriteFixedString(packet.AsSpan(41, 11), "_System_");
        ExProtocol.WriteFixedString(packet.AsSpan(52, 11), request.SellerName);
        CopyInto(packet, 64, record, 144);
        return packet;
    }

    // ------------------------------------------------------------------
    // 0x7C/0x20 full-shop broadcast body (sub_14001DFF0 tail)
    // ------------------------------------------------------------------

    /// <summary>
    /// The 0x7C/0x20 broadcast: 68-byte header + one 800-byte block per non-empty slot.
    /// The native walks the 20 blocks and includes the ones whose first dword is &lt;= 0x13.
    /// Header geometry (sub_14001DFF0:136-153, N-1): [5] = branch, [6..15] = the name (the
    /// native clears [6..13] and the HIWORD of v98[0] = [14..15] before the variable-length
    /// name memcpy, so a 10-character name owns [14..15] as its 9th/10th characters),
    /// title@17 (node+104), status@62 and pay type@63. Machine code 14001E185 writes to
    /// rbp+281 with header base rbp+270; 14001E195/14001E1A2 write rbp+2AE/2AF.
    /// These stores settle the ambiguous HIBYTE(_OWORD) pseudocode; pay type is not byte 49.
    /// </summary>
    public static byte[] BuildShopBroadcast(ShopNode node, IReadOnlyList<int> slots, byte branch = 1)
    {
        int count = branch == 1 ? slots.Count : 0;
        byte[] packet = BuildShopBroadcastPrefix(ShopNode.BlockSize * count);
        packet[5] = branch;
        // 1DFF0:139-141 clear [6..15] first; the fixed-10 write reproduces the clear + the
        // variable-length memcpy (name tail [14..15] stays name, never status/paytype).
        WriteFixedString(packet.AsSpan(6, 10), node.Name);
        WriteFixedString(packet.AsSpan(17, 45), node.ShopName);
        packet[63] = node.PayType;
        packet[62] = node.Status;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(64, 4), count);
        for (int i = 0; i < count; i++)
        {
            node.Blocks[slots[i]].AsSpan(0, ShopNode.BlockSize).CopyTo(packet.AsSpan(68 + ShopNode.BlockSize * i));
        }

        return packet;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static long ReadI64(ReadOnlySpan<byte> source, int offset) =>
        offset + 7 < source.Length ? BinaryPrimitives.ReadInt64LittleEndian(source.Slice(offset, 8)) : 0L;

    private static byte[] Slice(ReadOnlySpan<byte> source, int offset, int length)
    {
        byte[] block = new byte[length];
        if (offset < source.Length)
        {
            source.Slice(offset, Math.Min(length, source.Length - offset)).CopyTo(block);
        }

        return block;
    }

    private static void CopyInto(byte[] destination, int offset, ReadOnlySpan<byte> source, int length)
    {
        int copy = Math.Min(length, source.Length);
        if (copy > 0 && offset + copy <= destination.Length)
        {
            source[..copy].CopyTo(destination.AsSpan(offset));
        }
    }
}
