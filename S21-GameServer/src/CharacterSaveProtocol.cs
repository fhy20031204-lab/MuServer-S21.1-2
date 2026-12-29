using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// Evidence: DataServer sub_1400239D0 (ida_pseudo/ds_pseudo/shard_000.json,
/// lines 45-128, 130-214) consumes the 0x30 field offsets; GameServer
/// sub_140405210 (ida_pseudo/GameServer_pseudo/shard_016.json, lines
/// 2774-2794, 2807-2808, 2829-2830, 2934-2938) maps the select reply into
/// session state and inventory.
///
/// Retains the complete DataServer character-select reply and projects its
/// evidenced fields into the 0x30 character-save request layout. Blob fields
/// come from the retained reply; modeled scalar fields are overlaid from the
/// live session.
/// </summary>
internal sealed class CharacterSaveSnapshot
{
    public const int SelectReplySize = MuServer.Protocol.CharacterWireLayout.SelectLength;
    public const int SaveRequestSize = MuServer.Protocol.CharacterWireLayout.SaveLength;

    private readonly byte[] _selectReply;
    private byte[][]? _inventoryBaseline;
    private byte[][]? _inventoryRecordBaseline;

    private CharacterSaveSnapshot(ReadOnlySpan<byte> selectReply)
    {
        _selectReply = selectReply.ToArray();
    }

    /// <summary>Capture a complete DS 0x04 reply (the 9152-byte frame).</summary>
    public static CharacterSaveSnapshot Capture(ReadOnlySpan<byte> selectReply)
    {
        if (selectReply.Length < SelectReplySize)
        {
            throw new ArgumentException($"Select reply must be at least {SelectReplySize} bytes.", nameof(selectReply));
        }

        return new CharacterSaveSnapshot(selectReply[..SelectReplySize]);
    }

    /// <summary>
    /// Remember the fully loaded and derived 312-byte slots and their original
    /// DB records. Existing records retain opaque source bytes; new records use
    /// a canonical inverse of the decoded fields, validated by decode roundtrip.
    /// </summary>
    public void CaptureInventoryBaseline(ItemSlot[] inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (inventory.Length != InventoryLedger.SlotCount)
        {
            throw new ArgumentException($"Inventory must contain {InventoryLedger.SlotCount} slots.", nameof(inventory));
        }

        var baseline = new byte[inventory.Length][];
        var records = new byte[inventory.Length][];
        for (int i = 0; i < inventory.Length; i++)
        {
            baseline[i] = inventory[i].Raw.ToArray();
            records[i] = _selectReply.AsSpan(
                InventoryLedger.ReplyItemsOffset + i * InventoryLedger.ReplyItemStride,
                InventoryLedger.ReplyItemStride).ToArray();
        }

        _inventoryBaseline = baseline;
        _inventoryRecordBaseline = records;
    }

    /// <summary>
    /// Build the DEVS 0x30 request. Existing rows preserve source bytes while
    /// newly-added items use only the verified modeled-field encoding.
    /// </summary>
    public byte[] BuildRequest(ClientSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Attributes is not { } attributes || session.Inventory is not { } inventory)
        {
            throw new InvalidOperationException("A selected character with loaded attributes and inventory is required.");
        }

        if (_inventoryBaseline is null)
        {
            throw new InvalidOperationException("CaptureInventoryBaseline must run after inventory loading and derivation before saving.");
        }

        byte[] inventoryBlob = CharacterSaveInventoryCodec.Encode(inventory, _inventoryBaseline!, _inventoryRecordBaseline!);

        var body = new byte[SaveRequestSize - GameProtocol.DevsHeaderLength];
        Copy(_selectReply, 12, body, 12 - GameProtocol.DevsHeaderLength, 11); // AccountID
        Copy(_selectReply, 32, body, 23 - GameProtocol.DevsHeaderLength, 11); // Name

        WriteU16(body, 34, (ushort)attributes.Level);
        body[36 - GameProtocol.DevsHeaderLength] = attributes.DBClass;
        WriteI32(body, 40, attributes.LevelUpPoints);
        WriteI32(body, 44, unchecked((int)attributes.Experience));
        WriteI32(body, 48, unchecked((int)session.Money));
        for (int i = 0; i < CharacterAttributes.StatCount; i++)
        {
            WriteI32(body, 52 + i * 4, attributes.Base[i]);
        }

        // DS sub_1400239D0 converts wire int32 values to SQL REAL numerically.
        for (int i = 0; i < 8; i++)
        {
            WriteI32(body, 72 + i * 4, (int)attributes.Derived[i]);
        }

        inventoryBlob.CopyTo(body.AsSpan(104 - GameProtocol.DevsHeaderLength));

        Copy(_selectReply, 6091, body, 6079 - GameProtocol.DevsHeaderLength, 246); // MagicList
        WriteU16(body, 6326, (ushort)attributes.MapNumber);
        body[6328 - GameProtocol.DevsHeaderLength] = (byte)attributes.PositionX;
        body[6329 - GameProtocol.DevsHeaderLength] = (byte)attributes.PositionY;
        body[6330 - GameProtocol.DevsHeaderLength] = attributes.Dir;
        Copy(_selectReply, 6344, body, 6332 - GameProtocol.DevsHeaderLength, 12); // PK counters/time
        if (session.QuestState is { } quest)
        {
            if (quest.Length != 50)
            {
                throw new InvalidOperationException("QuestState must contain the 50-byte DS quest blob.");
            }

            quest.CopyTo(body.AsSpan(6344 - GameProtocol.DevsHeaderLength, 50));
        }
        else
        {
            Copy(_selectReply, 6357, body, 6344 - GameProtocol.DevsHeaderLength, 50);
        }
        WriteU16(body, 6394, attributes.FruitAddPoint);
        WriteU16(body, 6396, attributes.FruitSubPoint);
        Copy(_selectReply, 6412, body, 6398 - GameProtocol.DevsHeaderLength, 1008); // EffectList
        body[7406 - GameProtocol.DevsHeaderLength] = (byte)attributes.ExtInventory;
        body[7407 - GameProtocol.DevsHeaderLength] = (byte)attributes.ExtWarehouse;
        Copy(_selectReply, MuServer.Protocol.CharacterWireLayout.CoinInventory, body,
            7408 - GameProtocol.DevsHeaderLength, MuServer.Protocol.CharacterWireLayout.CoinInventoryLength);
        Copy(_selectReply, 9132, body, 9084 - GameProtocol.DevsHeaderLength, 4); // LastGateIndex
        body[9088 - GameProtocol.DevsHeaderLength] = _selectReply[9136]; // GiantMountType (GS loader)
        body[9089 - GameProtocol.DevsHeaderLength] = _selectReply[9137]; // GiantMountStatus (GS loader)

        return GameProtocol.BuildDevsFrame(0x30, 0x00, body);
    }

    private static void Copy(byte[] source, int sourceOffset, Span<byte> destination, int destinationOffset, int length) =>
        source.AsSpan(sourceOffset, length).CopyTo(destination.Slice(destinationOffset, length));

    private static void WriteU16(Span<byte> body, int packetOffset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(body.Slice(packetOffset - GameProtocol.DevsHeaderLength, 2), value);

    private static void WriteI32(Span<byte> body, int packetOffset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(packetOffset - GameProtocol.DevsHeaderLength, 4), value);

}

/// <summary>
/// Loss-aware encoder for DS Character.Inventory 25-byte DB records. Existing
/// records retain source bytes except for explicitly changed persistent fields;
/// new records are canonical encodings of decoder-modeled fields and are
/// accepted only when a decode roundtrip preserves those fields.
/// </summary>
internal static class CharacterSaveInventoryCodec
{
    private const int RecordSize = 25;
    private const int DurabilityOffset = 36;

    public static byte[] Encode(ItemSlot[] current, byte[][] baselineSlots, byte[][] baselineRecords)
    {
        if (current.Length != InventoryLedger.SlotCount
            || baselineSlots.Length != current.Length
            || baselineRecords.Length != current.Length)
        {
            throw new InvalidOperationException("Character-save inventory baseline does not match the 239-slot inventory.");
        }

        var output = new byte[current.Length * RecordSize];
        var usedBaseline = new bool[current.Length];
        var addedIdentities = new HashSet<(ushort Index, uint Serial)>();
        for (int destination = 0; destination < current.Length; destination++)
        {
            ItemSlot slot = current[destination];
            if (slot.IsEmpty)
            {
                Span<byte> emptyRecord = output.AsSpan(destination * RecordSize, RecordSize);
                if (slot.Raw.SequenceEqual(baselineSlots[destination]))
                {
                    // Preserve even noncanonical empty rows byte-for-byte.
                    baselineRecords[destination].CopyTo(emptyRecord);
                    usedBaseline[destination] = true;
                }
                else
                {
                    WriteEmptySentinel(emptyRecord);
                }

                continue;
            }

            // Prefer same-slot provenance before searching identities. This
            // makes unchanged snapshots and ordinary durability edits safe
            // even when a synthetic fixture (or legacy data) repeats IDs.
            int source = -1;
            if (!usedBaseline[destination]
                && slot.ItemIndex == BinaryPrimitives.ReadUInt16LittleEndian(baselineSlots[destination].AsSpan(6, 2))
                && slot.Serial == BinaryPrimitives.ReadUInt32LittleEndian(baselineSlots[destination].AsSpan(0, 4)))
            {
                source = destination;
            }
            else
            {
                source = FindBaselineIdentity(slot, baselineSlots, usedBaseline);
            }

            if (source < 0)
            {
                bool existed = baselineSlots.Any(raw =>
                    BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(6, 2)) == slot.ItemIndex
                    && BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4)) == slot.Serial);
                if (existed || !addedIdentities.Add((slot.ItemIndex, slot.Serial)))
                    throw new NotSupportedException($"Inventory slot {destination} reuses an item identity already consumed by another slot.");
                EncodeNewRecord(slot, output.AsSpan(destination * RecordSize, RecordSize), destination);
                continue;
            }
            usedBaseline[source] = true;

            ReadOnlySpan<byte> baseline = baselineSlots[source];
            Span<byte> record = output.AsSpan(destination * RecordSize, RecordSize);
            baselineRecords[source].CopyTo(record);
            PatchExistingRecord(slot, baseline, record, destination);
        }

        return output;
    }

    private static void EncodeNewRecord(ItemSlot slot, Span<byte> record, int destination)
    {
        ushort index = slot.ItemIndex;
        if (index > ItemRecordDecoder.ItemIndexMax)
            throw new NotSupportedException($"New inventory item at slot {destination} has unsupported item index 0x{index:X4}.");
        if (slot.Flag200 > 1 || slot.Flag201 > 1 || slot.Flag202 > 7 || slot.Flag203 > 0x3F
            || slot.Flag254 is not (0 or 0x80) || slot.Flag229 > 1 || slot.Flag230 > 1)
            throw new NotSupportedException($"New inventory item at slot {destination} has flags outside the DB25 encoding domain.");

        float durability = slot.Durability;
        if (!float.IsFinite(durability) || durability < 0 || durability > byte.MaxValue || durability != MathF.Truncate(durability))
            throw new NotSupportedException($"New inventory item at slot {destination} has durability that cannot roundtrip through the DB byte field.");

        // DB25 is a different layout from the 15-byte appearance packet:
        // notably DB serial occupies [3..6], and the option bytes [11..24]
        // carry persistent fields. Build each DB field from Decoder's inverse.
        record.Clear();
        record[0] = (byte)index;
        record[1] = (byte)(((slot.Level & 0xF) << 3)
            | ((slot.Flag200 & 1) << 7)
            | ((slot.Flag201 & 1) << 2)
            | (slot.Flag202 & 3));
        record[2] = (byte)durability;
        BinaryPrimitives.WriteUInt32BigEndian(record.Slice(3, 4), slot.Serial);
        record[7] = (byte)(((index & 0x100) != 0 ? 0x80 : 0)
            | (slot.Flag202 > 3 ? 0x40 : 0)
            | (slot.Flag203 & 0x3F));
        record[8] = slot.Flag226;
        record[9] = (byte)(((index >> 5) & 0xF0)
            | ((slot.Flag254 >> 4) & 8)
            | ((index >> 13) & 1)
            | ((slot.Flag230 & 1) << 1)
            | ((slot.Flag229 & 1) << 2));
        bool takes260 = MuunInfoTable.Current.TakesRec260(
            index, MuunInfoTable.HasLiveOption(index, slot.Raw));
        record[10] = takes260 ? slot.GetByte(260) : slot.GetByte(248);
        BinaryPrimitives.WriteUInt32LittleEndian(record.Slice(11, 4), slot.Word255);
        record[15] = slot.GetByte(259);
        BinaryPrimitives.WriteUInt16LittleEndian(record.Slice(16, 2), slot.Word272);
        record[18] = slot.GetByte(274);
        BinaryPrimitives.WriteUInt32LittleEndian(record.Slice(19, 4), slot.Dword276);
        BinaryPrimitives.WriteUInt16LittleEndian(record.Slice(23, 2), slot.Word280);

        ValidateRecord(slot, record, destination);
    }

    // S21 sub_1403933B0: only these fields are represented in DB25. Damage,
    // defense, m_IsValidItem and other 312B runtime derivations are not saved.
    private static void PatchExistingRecord(ItemSlot slot, ReadOnlySpan<byte> baseline, Span<byte> record, int destination)
    {
        ReadOnlySpan<byte> live = slot.Raw;
        if (Different(baseline, live, 8, 2)) SetBits(record, 1, 0x78, slot.Level << 3);
        if (baseline[200] != live[200]) SetBits(record, 1, 0x80, slot.Flag200 << 7);
        if (baseline[201] != live[201]) SetBits(record, 1, 0x04, slot.Flag201 << 2);
        if (baseline[202] != live[202])
        {
            SetBits(record, 1, 0x03, slot.Flag202);
            SetBits(record, 7, 0x40, slot.Flag202 << 4);
        }
        if (baseline[203] != live[203]) SetBits(record, 7, 0x3F, slot.Flag203);
        if (baseline[229] != live[229]) SetBits(record, 9, 0x04, slot.Flag229 << 2);
        if (baseline[230] != live[230]) SetBits(record, 9, 0x02, slot.Flag230 << 1);
        if (baseline[254] != live[254]) SetBits(record, 9, 0x08, slot.Flag254 >> 4);
        if (Different(baseline, live, DurabilityOffset, 4))
        {
            float value = slot.Durability;
            if (!float.IsFinite(value) || value < 0 || value > byte.MaxValue || value != MathF.Truncate(value))
                throw new NotSupportedException($"Inventory slot {destination} durability is not representable by DB25.");
            record[2] = (byte)value;
        }

        if (baseline[226] != live[226])
        {
            // The decoder can mask off the original upper nibble. Keep those
            // opaque source bits when only the modeled low nibble changed.
            if ((baseline[226] & 0xF0) == (live[226] & 0xF0))
                SetBits(record, 8, 0x0F, slot.Flag226);
            else
                record[8] = slot.Flag226;
        }

        // Each sentinel-normalized group is atomic: all-zero data is not
        // equivalent to a literal all-zero runtime value for the first two.
        if (Different(baseline, live, 255, 5)) live.Slice(255, 5).CopyTo(record.Slice(11, 5));
        if (Different(baseline, live, 272, 3)) live.Slice(272, 3).CopyTo(record.Slice(16, 3));
        if (Different(baseline, live, 276, 6)) live.Slice(276, 6).CopyTo(record.Slice(19, 6));

        bool before260 = MuunInfoTable.Current.TakesRec260(slot.ItemIndex,
            MuunInfoTable.HasLiveOption(slot.ItemIndex, baseline));
        bool after260 = MuunInfoTable.Current.TakesRec260(slot.ItemIndex,
            MuunInfoTable.HasLiveOption(slot.ItemIndex, live));
        if (before260 != after260 || baseline[248] != live[248] || baseline[260] != live[260])
            record[10] = after260 ? live[260] : live[248];

        ValidateRecord(slot, record, destination);
    }

    private static bool Different(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after, int offset, int length) =>
        !before.Slice(offset, length).SequenceEqual(after.Slice(offset, length));

    private static void SetBits(Span<byte> record, int offset, int mask, int value) =>
        record[offset] = (byte)((record[offset] & ~mask) | (value & mask));

    private static void ValidateRecord(ItemSlot slot, ReadOnlySpan<byte> record, int destination)
    {
        var decoded = ItemSlot.CreateCleared();
        if (!ItemRecordDecoder.DecodeInto(decoded, record))
            throw new NotSupportedException($"New inventory item at slot {destination} encoded as an empty DB record.");

        // ★ 生产口径：DS 记录解出来的槽一定再过一遍装载派生（InventoryLedger.DeriveAllSlots →
        //   sub_14037A450），而该派生会按 ItemOption 目录重写 +200/+201/+202。
        //   因此「往返守恒」的对照物是 **解码且派生后**的槽，不是裸解码槽。
        (byte, byte, byte) rawDecoded = (decoded.Flag200, decoded.Flag201, decoded.Flag202);
        ItemDurability.ApplySlotDerivation(decoded, ItemTable.Current);

        var differs = new List<string>();
        void Compare(string name, long before, long after)
        {
            if (before != after) { differs.Add($"{name} {before}→{after}"); }
        }

        Compare(nameof(ItemSlot.ItemIndex), decoded.ItemIndex, slot.ItemIndex);
        Compare(nameof(ItemSlot.Serial), decoded.Serial, slot.Serial);
        Compare(nameof(ItemSlot.Level), decoded.Level, slot.Level);
        Compare(nameof(ItemSlot.Flag200), decoded.Flag200, slot.Flag200);
        Compare(nameof(ItemSlot.Flag201), decoded.Flag201, slot.Flag201);
        Compare(nameof(ItemSlot.Flag202), decoded.Flag202, slot.Flag202);
        Compare(nameof(ItemSlot.Flag203), decoded.Flag203, slot.Flag203);
        Compare(nameof(ItemSlot.Flag226), decoded.Flag226, slot.Flag226);
        Compare(nameof(ItemSlot.Flag229), decoded.Flag229, slot.Flag229);
        Compare(nameof(ItemSlot.Flag230), decoded.Flag230, slot.Flag230);
        Compare(nameof(ItemSlot.Flag254), decoded.Flag254, slot.Flag254);
        Compare("Durability", BitConverter.SingleToInt32Bits(decoded.Durability),
            BitConverter.SingleToInt32Bits(slot.Durability));
        Compare(nameof(ItemSlot.Word255), decoded.Word255, slot.Word255);
        Compare("Byte259", decoded.GetByte(259), slot.GetByte(259));
        Compare(nameof(ItemSlot.Word272), decoded.Word272, slot.Word272);
        Compare("Byte274", decoded.GetByte(274), slot.GetByte(274));
        Compare(nameof(ItemSlot.Dword276), decoded.Dword276, slot.Dword276);
        Compare(nameof(ItemSlot.Word280), decoded.Word280, slot.Word280);
        Compare("Byte248", decoded.GetByte(248), slot.GetByte(248));
        Compare("Byte260", decoded.GetByte(260), slot.GetByte(260));
        if (differs.Count > 0)
        {
            throw new NotSupportedException(
                $"Inventory item at slot {destination} has modeled fields that do not survive DB25 decode/encode: "
                + string.Join(", ", differs)
                + $" (left = decoded+derived, right = live slot; record[1]=0x{record[1]:X2} record[7]=0x{record[7]:X2}"
                + $" ⇒ raw decoded Flag200/201/202 = {rawDecoded.Item1}/{rawDecoded.Item2}/{rawDecoded.Item3}; "
                + "the load-time derivation rewrites those three flags from the ItemOption catalog).");
        }
    }

    private static int FindBaselineIdentity(ItemSlot current, byte[][] baselineSlots, bool[] usedBaseline)
    {
        int found = -1;
        for (int i = 0; i < baselineSlots.Length; i++)
        {
            if (usedBaseline[i]) continue;
            ReadOnlySpan<byte> raw = baselineSlots[i];
            ushort itemIndex = BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(6, 2));
            if (itemIndex == ItemSlot.ItemIndexEmpty) continue;
            uint serial = BinaryPrimitives.ReadUInt32LittleEndian(raw[..4]);
            if (current.ItemIndex != itemIndex || current.Serial != serial) continue;
            if (found >= 0)
            {
                throw new NotSupportedException(
                    $"Inventory item identity (index 0x{itemIndex:X4}, serial 0x{serial:X8}) is ambiguous in the source snapshot.");
            }

            found = i;
        }

        if (found >= 0) usedBaseline[found] = true;
        return found;
    }

    private static void WriteEmptySentinel(Span<byte> record)
    {
        record.Clear();
        record[0] = 0xFF;
        record[7] = 0x80;
        record[9] = 0xF0;
    }
}

