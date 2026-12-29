using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// Proven 0x7C service-side frames. The client 0x7C case values and EXDS subcodes
/// are separate namespaces; builders here always write a C2 envelope with subcode
/// at [4].
/// </summary>
internal static partial class PersonalShopProtocol
{
    internal static bool TryBuildRegisterClientReply(ReadOnlySpan<byte> reply, out byte[] frame)
    {
        frame = [];
        if (reply.Length != 216 || reply[26] != 0) return false;
        ReadOnlySpan<byte> record = reply.Slice(28, 144);
        int slot = BinaryPrimitives.ReadInt32LittleEndian(record);
        if ((uint)slot >= 20) return false;
        int count = 0;
        ReadOnlySpan<byte> firstItem = default;
        for (int i = 0; i < 5; i++)
        {
            ReadOnlySpan<byte> item = record.Slice(4 + 25 * i, 25);
            if (ItemRecordDecoder.IsEmptyRecord(item)) continue;
            if (firstItem.IsEmpty) firstItem = item;
            count++;
        }
        if (count == 0 || firstItem.IsEmpty) return false;

        // Native C4/24 is 36B including its three-byte transport envelope.
        // SendToClientAsync accepts the canonical C1 representation, whose header
        // is two bytes; every native field therefore moves back by one byte.
        frame = new byte[35];
        frame[0] = 0xC1; frame[1] = 35; frame[2] = 0x7C;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(3, 2), 264);
        frame[5] = reply[27];
        frame[6] = (byte)slot;
        frame[7] = (byte)count;
        ItemSlot first = ItemSlot.CreateCleared();
        ItemRecordDecoder.DecodeInto(first, firstItem);
        first.EncodeAppearance15().CopyTo(frame.AsSpan(8, 15));
        record.Slice(132, 12).CopyTo(frame.AsSpan(23, 12));
        return true;
    }

    internal static byte[] BuildDeleteClientReply(ReadOnlySpan<byte> reply, bool deliverySucceeded)
    {
        if (reply.Length != 48) return [];
        // Native C4/0B → canonical C1: sub 9, four reserved bytes,
        // result byte, and the original 0..19 slot.
        byte[] frame = new byte[10];
        frame[0] = 0xC1; frame[1] = 10; frame[2] = 0x7C; frame[3] = 9;
        frame[8] = reply[44] == 0 && deliverySucceeded ? (byte)1 : (byte)0;
        frame[9] = reply[40] <= 19 ? reply[40] : (byte)0xFF;
        return frame;
    }

    internal static byte[] BuildProfileClientReply(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 40) return [];
        // Native C4/0B → canonical C1: sub 0x0A, four reserved bytes,
        // result byte, and branch echo.
        byte[] frame = new byte[10];
        frame[0] = 0xC1; frame[1] = 10; frame[2] = 0x7C; frame[3] = 0x0A;
        frame[8] = 1;
        frame[9] = reply[36];
        return frame;
    }

    /// <summary>
    /// Native CGremoryCase add notification emitted after DS E5/03 confirms an item.
    /// The 80-byte DEVS reply fields are projected to the proven C1 34 4F 01 client shape.
    /// </summary>
    internal static byte[] BuildShopGremoryAddNotice(byte storage, byte source, int guid,
        ReadOnlySpan<byte> itemInfo, int authCode, long expiry)
    {
        if (storage != 4 || source != 0 || guid < 0 || itemInfo.Length != 25
            || authCode < 0 || expiry < 0) return [];
        byte[] frame = new byte[52];
        frame[0] = 0xC1; frame[1] = 52; frame[2] = 0x4F; frame[3] = 0x01;
        frame[4] = storage;
        frame[5] = source;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), guid);
        ItemSlot item = ItemSlot.CreateCleared();
        if (!ItemRecordDecoder.DecodeInto(item, itemInfo)) return [];
        item.EncodeAppearance15().CopyTo(frame.AsSpan(12, 15));
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(28, 4), authCode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(32, 4), unchecked((int)expiry));
        return frame;
    }

    internal static bool TryBuildProfileForEvent(
        string account,
        string name,
        long accountIndex,
        long characterIndex,
        uint session,
        string title,
        byte branch,
        byte sellType,
        out byte[] packet)
    {
        packet = [];
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(name)
            || accountIndex < 0 || characterIndex < 0 || branch > 2 || sellType > 4)
            return false;
        // EX30-02: sellType is the shop's pay type (0 Zen, 1 WCoinC, 2 WCoinP, 3 GoblinPoint,
        // 4 Ruud) - the native seller credit switch in sub_14027C0E0 enumerates exactly these.
        packet = C2(96, 0x02);
        GameProtocol.WriteFixedString(packet.AsSpan(5, 11), account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), accountIndex);
        GameProtocol.WriteFixedString(packet.AsSpan(32, 11), name);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(44, 4), session);
        GameProtocol.WriteFixedString(packet.AsSpan(48, 45), title);
        packet[93] = branch;
        packet[94] = sellType;
        return true;
    }

    internal static bool TryBuildProfile(
        string account,
        string name,
        long accountIndex,
        long characterIndex,
        uint session,
        ReadOnlySpan<byte> client,
        byte sellType,
        out byte[] packet,
        out string reason)
    {
        packet = [];
        reason = "";
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(name)
            || accountIndex < 0 || characterIndex < 0 || client.Length < 66 || client[9] > 2
            || sellType > 4)
        {
            reason = $"authenticated identity/profile invalid (accountPresent={!string.IsNullOrWhiteSpace(account)}, " +
                $"namePresent={!string.IsNullOrWhiteSpace(name)}, accountIndex={accountIndex}, characterIndex={characterIndex}, " +
                $"clientLength={client.Length}, branch={(client.Length > 9 ? client[9] : byte.MaxValue)}, sellType={sellType})";
            return false;
        }
        packet = C2(96, 0x02);
        GameProtocol.WriteFixedString(packet.AsSpan(5, 11), account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), accountIndex);
        // The native request echoes this opaque qword; GS has no authoritative
        // session+16 field, so leave it zero instead of copying a client value.
        GameProtocol.WriteFixedString(packet.AsSpan(32, 11), name);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(44, 4), session);
        client.Slice(21, 45).CopyTo(packet.AsSpan(48, 45));
        packet[93] = client[9];
        packet[94] = sellType;
        return true;
    }

    internal static bool TryBuildRegister(
        string account,
        string name,
        long accountIndex,
        long characterIndex,
        ushort session,
        ItemSlot[]? inventory,
        ItemTable itemTable,
        ReadOnlySpan<byte> client,
        out byte[] packet,
        out string reason)
    {
        packet = [];
        reason = "";
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(name)
            || accountIndex < 0 || characterIndex < 0 || inventory is null)
        {
            reason = "authenticated account and selected-character identity are not ready";
            return false;
        }
        // sub_1402798D0 reads slot@5, item indexes @19+4*i, inventory types
        // @39+4*i, and three price dwords @7/11/15.
        if (client.Length < 59)
        {
            reason = "CG/08 request is shorter than the native five-item descriptor";
            return false;
        }
        int shopSlot = client[5];
        if (shopSlot >= 20)
        {
            reason = "shop slot is outside the native 20-slot table";
            return false;
        }

        var items = new byte[5][];
        var sourceSlots = new HashSet<int>();
        int itemCount = 0;
        for (int i = 0; i < 5; i++)
        {
            int sourceSlot = BinaryPrimitives.ReadInt32LittleEndian(client.Slice(19 + 4 * i, 4));
            int inventoryType = BinaryPrimitives.ReadInt32LittleEndian(client.Slice(39 + 4 * i, 4));
            if (sourceSlot == -2) { continue; }
            // sub_140275540 accepts the 12..203 normal inventory range. Type 32
            // addresses the separate Muun array, which this GS session does not model.
            if (sourceSlot is < 12 or > 203 || inventoryType != 0 || sourceSlot >= inventory.Length)
            {
                reason = $"item {i} references an unsupported or out-of-range inventory source";
                return false;
            }
            if (!sourceSlots.Add(sourceSlot))
            {
                reason = "two shop entries reference the same inventory source";
                return false;
            }
            ItemSlot source = inventory[sourceSlot];
            if (source.ItemIndex < 0 || source.ItemIndex > 0x2BFF
                || itemTable.Find((ushort)source.ItemIndex) is not ItemEntry definition
                || !definition.IsTradeable)
            {
                reason = $"item {i} is empty, undefined, or not tradeable";
                return false;
            }
            items[i] = ItemRecordEncoder.Encode(source);
            itemCount++;
        }
        if (itemCount == 0)
        {
            reason = "native register path requires at least one eligible item";
            return false;
        }

        packet = C2(264, 0x00);
        GameProtocol.WriteFixedString(packet.AsSpan(5, 11), account);
        GameProtocol.WriteFixedString(packet.AsSpan(16, 11), name);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(32, 8), accountIndex);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(40, 8), characterIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(48, 2), session);
        packet[72] = client[27];

        Span<byte> record = packet.AsSpan(76, 144);
        BinaryPrimitives.WriteInt32LittleEndian(record, shopSlot);
        for (int i = 0; i < 5; i++)
        {
            if (items[i] is not null) items[i].CopyTo(record.Slice(4 + 25 * i, 25));
            else record.Slice(4 + 25 * i, 25).Fill(0xFF);
        }
        for (int i = 0; i < 3; i++)
        {
            uint price = BinaryPrimitives.ReadUInt32LittleEndian(client.Slice(7 + 4 * i, 4));
            if (price > int.MaxValue)
            {
                packet = [];
                reason = "price exceeds the native signed-dword range";
                return false;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(record.Slice(132 + 4 * i, 4), price);
        }
        // The native GS response handler needs the original slot and inventory-type
        // vectors to remove exactly the accepted source items after EXDS confirms.
        // These are validated routing descriptors, not client identity/economy data.
        client.Slice(19, 20).CopyTo(packet.AsSpan(220, 20));
        client.Slice(39, 20).CopyTo(packet.AsSpan(240, 20));
        return true;
    }

    internal static bool TryBuildDelete(
        string account,
        string name,
        long accountIndex,
        long characterIndex,
        ushort session,
        ReadOnlySpan<byte> client,
        ReadOnlySpan<byte> cachedRecord,
        out byte[] packet,
        out string reason)
    {
        packet = [];
        reason = "";
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(name)
            || accountIndex < 0 || characterIndex < 0 || client.Length < 25 || cachedRecord.Length != 800)
        {
            reason = "authenticated identity, selected-character identity, or cached owner slot is missing";
            return false;
        }
        int shopSlot = client[20];
        if (shopSlot >= 20 || BinaryPrimitives.ReadInt32LittleEndian(cachedRecord) != shopSlot)
        {
            reason = "client slot does not identify the cached owner slot";
            return false;
        }
        int count = 0;
        for (int i = 0; i < 5; i++)
            if (!ItemRecordDecoder.IsEmptyRecord(cachedRecord.Slice(4 + 25 * i, 25))) count++;
        if (count == 0) { reason = "cached shop slot has no items"; return false; }

        // sub_140279DE0 validates all three client price dwords and the item count
        // against the owner's live slot before producing this C2/01 request.
        for (int i = 0; i < 3; i++)
        {
            uint supplied = BinaryPrimitives.ReadUInt32LittleEndian(client.Slice(7 + 4 * i, 4));
            uint cached = BinaryPrimitives.ReadUInt32LittleEndian(cachedRecord.Slice(132 + 4 * i, 4));
            if (supplied != cached)
            {
                reason = "client price snapshot does not match the cached owner slot";
                return false;
            }
        }
        int suppliedCount = BinaryPrimitives.ReadInt32LittleEndian(client.Slice(21, 4));
        if (suppliedCount != count)
        {
            reason = $"client item count does not match the cached owner slot (client={suppliedCount}, cached={count})";
            return false;
        }

        packet = C2(48, 0x01);
        GameProtocol.WriteFixedString(packet.AsSpan(5, 11), account);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(16, 8), accountIndex);
        GameProtocol.WriteFixedString(packet.AsSpan(24, 12), name);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(36, 2), session);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(40, 4), (uint)shopSlot);
        return true;
    }

    private static byte[] C2(int length, byte sub)
    {
        byte[] packet = new byte[length];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)length);
        packet[3] = 0x7C;
        packet[4] = sub;
        return packet;
    }
}
