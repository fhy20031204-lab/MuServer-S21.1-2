using System.Buffers.Binary;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>Independent byte-layout checks for the 0x30 character-save snapshot.</summary>
internal static class SelfTestCharacterSave
{
    public static void Run()
    {
        byte[] ruudRequest = RuudSaveProtocol.BuildRequest("Wallet", 0x12345678);
        Assert(ruudRequest.Length == 28 && ruudRequest[8] == 0xEA && ruudRequest[9] == 0,
            "Ruud save is the native 28-byte DEVS 0xEA/00 request");
        Assert(GameProtocol.ReadFixedString(ruudRequest.AsSpan(10, 11)) == "Wallet"
               && BinaryPrimitives.ReadInt32LittleEndian(ruudRequest.AsSpan(24, 4)) == 0x12345678,
            "Ruud save carries Name@10 and signed I32 value@24");
        Expect<ArgumentOutOfRangeException>(() => RuudSaveProtocol.BuildRequest("Wallet", (long)RuudSaveProtocol.RuudCap + 1),
            "Ruud save rejects amounts above the native wallet cap");
        VerifyExistingRecordPatches();
        byte[] reply = new byte[CharacterSaveSnapshot.SelectReplySize];
        Fill(reply, 116, 5975, 0x21);   // Inventory records
        WritePatternItemRecords(reply);
        Fill(reply, 6091, 246, 0x42);   // MagicList
        Fill(reply, 6344, 12, 0x63);    // PK
        Fill(reply, 6357, 50, 0x84);    // Quest
        Fill(reply, 6408, 4, 0x95);     // Fruit
        Fill(reply, 6412, 1008, 0xA6);  // EffectList
        Fill(reply, 7456, 1673, 0xB7);  // InventoryCoint, ending before LastGateIndex
        Fill(reply, 12, 11, (byte)'a');
        Fill(reply, 32, 11, (byte)'c');
        reply[44] = 0x53;
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(46, 2), 321);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(56, 4), 123456);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(60, 4), 654321);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6338, 2), 77);
        reply[6340] = 18;
        reply[6341] = 29;
        reply[6342] = 3;
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(9132, 4), 0x12345678);
        reply[9136] = 0xD1;
        reply[9137] = 0xE2;

        CharacterSaveSnapshot snapshot = CharacterSaveSnapshot.Capture(reply);
        ItemSlot[] inventory = InventoryLedger.FromDataServerSelectReply(reply);
        snapshot.CaptureInventoryBaseline(inventory);

        using var tcp = new TcpClient();
        var attributes = new CharacterAttributes
        {
            DBClass = 0x53,
            Level = 444,
            LevelUpPoints = 0x1020304,
            Experience = 0x11223344,
            MapNumber = 0x1234,
            PositionX = 0x45,
            PositionY = 0x56,
            Dir = 0x67,
            ExtInventory = 8,
            ExtWarehouse = 9,
            FruitAddPoint = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(6408, 2)),
            FruitSubPoint = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(6410, 2)),
        };
        for (int i = 0; i < attributes.Base.Length; i++) attributes.Base[i] = 101 * (i + 1);
        for (int i = 0; i < attributes.Derived.Length; i++) attributes.Derived[i] = 11 * (i + 1);

        using var session = new ClientSession(7, tcp)
        {
            Attributes = attributes,
            Inventory = inventory,
            Money = 0x55667788,
        };

        byte[] request = snapshot.BuildRequest(session);
        Assert(request.Length == CharacterSaveSnapshot.SaveRequestSize, "save packet length");
        Assert(request[0] == GameProtocol.DevsMarker && request[5] == GameProtocol.DevsConstant
               && request[6] == 0 && request[8] == 0x30,
            "DEVS 0x30 header");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(1, 4)) == request.Length,
            "DEVS length field");
        Assert(request.AsSpan(12, 11).SequenceEqual(reply.AsSpan(12, 11)), "AccountID preserved");
        Assert(request.AsSpan(23, 11).SequenceEqual(reply.AsSpan(32, 11)), "Name remapped");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(34, 2)) == 444, "live level overlay");
        Assert(request[36] == 0x53, "class overlay");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(40, 4)) == 0x1020304, "point overlay");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(44, 4)) == 0x11223344, "experience overlay");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(48, 4)) == 0x55667788, "money overlay");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(52, 4)) == 101
               && BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(68, 4)) == 505,
            "five base stats overlay");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(72, 4)) == 11
               && BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(100, 4)) == 88,
            "derived stats encoded as int32 for DS numeric SQL REAL conversion");

        Assert(request.AsSpan(104, 5975).SequenceEqual(reply.AsSpan(116, 5975)), "Inventory 25B records retained exactly");
        Assert(request.AsSpan(104 + 12 * 25, 25).SequenceEqual(reply.AsSpan(116 + 12 * 25, 25)),
            "unchanged noncanonical empty record retained exactly");
        Assert(request.AsSpan(6079, 246).SequenceEqual(reply.AsSpan(6091, 246)), "MagicList retained exactly");
        Assert(request.AsSpan(6332, 12).SequenceEqual(reply.AsSpan(6344, 12)), "PK retained exactly");
        Assert(request.AsSpan(6344, 50).SequenceEqual(reply.AsSpan(6357, 50)), "Quest retained exactly");
        Assert(request.AsSpan(6394, 4).SequenceEqual(reply.AsSpan(6408, 4)), "Fruit retained exactly");
        Assert(request.AsSpan(6398, 1008).SequenceEqual(reply.AsSpan(6412, 1008)), "EffectList retained exactly");
        Assert(request.AsSpan(7408, 1673).SequenceEqual(reply.AsSpan(7456, 1673)), "InventoryCoint retained exactly");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(9084, 4)) == 0x12345678,
            "LastGateIndex mapped from GS loader offset");
        Assert(request[9088] == 0xD1 && request[9089] == 0xE2, "GiantMount bytes mapped from GS loader offsets");

        // Existing item durability is the one scalar field with a proved
        // DB-byte inverse. Other record bytes, including the opaque tail,
        // must remain identical.
        inventory[0].Durability += 1;
        byte[] worn = snapshot.BuildRequest(session);
        Assert(worn[104 + 2] == unchecked((byte)(reply[116 + 2] + 1)), "durability patches DB record byte 2");
        Assert(worn.AsSpan(104 + 15, 10).SequenceEqual(reply.AsSpan(116 + 15, 10)), "durability preserves opaque DB tail");

        // Move two original items: their complete source records follow the
        // unique (serial,index) identities without being re-encoded.
        byte[] first = inventory[0].Raw.ToArray();
        byte[] second = inventory[1].Raw.ToArray();
        inventory[0].CopyFrom(second);
        inventory[1].CopyFrom(first);
        byte[] moved = snapshot.BuildRequest(session);
        Assert(moved.AsSpan(104, 25).SequenceEqual(reply.AsSpan(116 + 25, 25)), "swap carries original DB record by identity");
        Assert(moved[104 + 25 + 2] == unchecked((byte)(reply[116 + 2] + 1)), "swapped item retains its durability edit");

        inventory[2].ClearInPlace();
        byte[] cleared = snapshot.BuildRequest(session);
        Assert(cleared[104 + 2 * 25] == 0xFF && cleared[104 + 2 * 25 + 7] == 0x80
               && cleared[104 + 2 * 25 + 9] == 0xF0,
            "cleared slot uses DB empty sentinel");

        var go = new GameObject(session.Id, session);
        CharacterAttributes loadedFruit = CharacterAttributes.FromDataServerSelectReply(reply);
        Assert(loadedFruit.FruitAddPoint == attributes.FruitAddPoint
            && loadedFruit.FruitSubPoint == attributes.FruitSubPoint, "fruit counters load from select reply");
        Assert(go.TrySet("FruitAddPoint", (ushort)0x1234)
            && go.TrySet("FruitSubPoint", (ushort)0xABCD), "Lua fruit counters are writable");
        byte[] fruitSave = snapshot.BuildRequest(session);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(fruitSave.AsSpan(6394, 2)) == 0x1234
            && BinaryPrimitives.ReadUInt16LittleEndian(fruitSave.AsSpan(6396, 2)) == 0xABCD,
            "save uses live fruit counters instead of login snapshot");
        Assert(fruitSave.AsSpan(6398, 1008).SequenceEqual(reply.AsSpan(6412, 1008)),
            "fruit writes preserve adjacent effect blob");
        Assert(go.TrySet("FruitAddPoint", (ushort)0) && go.TrySet("FruitSubPoint", ushort.MaxValue),
            "fruit counters accept native U16 endpoints");
        byte[] fruitBounds = snapshot.BuildRequest(session);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(fruitBounds.AsSpan(6394, 2)) == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(fruitBounds.AsSpan(6396, 2)) == ushort.MaxValue,
            "fruit counter endpoints survive save serialization");
        Assert(go.TrySet("Money", 777L) && session.Money == 777 && attributes.Money == 777,
            "Lua money writes share the saved session value");
        Assert(go.TrySet("X", (short)31) && go.TrySet("Y", (short)32)
            && attributes.PositionX == 31 && attributes.PositionY == 32,
            "Lua position writes share the saved attributes");
        session.QuestState = reply.AsSpan(6357, 50).ToArray();
        go.QuestBitfield[7] ^= 0x55;
        byte[] questSave = snapshot.BuildRequest(session);
        Assert(questSave[6344 + 7] == session.QuestState[7], "live quest state is saved instead of stale source bytes");

        // A genuinely new item gets canonical DB25 bytes. Its modeled
        // extension payload must survive the decoder, while the test does not
        // claim byte identity with the original GameServer serializer.
        ItemSlot added = ItemSlot.CreateCleared();
        added.CopyFrom(inventory[3].Raw);
        added.Serial = 0xA1B2C3D4;
        inventory[3].CopyFrom(added.Raw);
        byte[] addedSave = snapshot.BuildRequest(session);
        byte[] addedRecord = addedSave.AsSpan(104 + 3 * 25, 25).ToArray();
        var addedDecoded = ItemSlot.CreateCleared();
        addedDecoded.CopyFrom(added.Raw);
        Assert(ItemRecordDecoder.DecodeInto(addedDecoded, addedRecord), "new item DB25 record decodes");
        Assert(addedDecoded.Serial == added.Serial && addedDecoded.ItemIndex == added.ItemIndex
               && addedDecoded.Word255 == added.Word255 && addedDecoded.GetByte(259) == added.GetByte(259)
               && addedDecoded.Word272 == added.Word272 && addedDecoded.GetByte(274) == added.GetByte(274)
               && addedDecoded.Dword276 == added.Dword276 && addedDecoded.Word280 == added.Word280,
            "new item modeled DB25 fields roundtrip");

        byte[] oldSlot5 = inventory[5].Raw.ToArray();
        inventory[5].CopyFrom(inventory[3].Raw);
        Expect<NotSupportedException>(() => snapshot.BuildRequest(session), "duplicated new item identity cannot be saved twice");
        inventory[5].CopyFrom(oldSlot5);

        inventory[4].ItemIndex = 0x2700; // valid index range, intentionally unregistered
        inventory[4].Flag226 = 0xAB;     // decoder masks the high nibble for this item
        Expect<NotSupportedException>(() => snapshot.BuildRequest(session), "noninvertible new item field is rejected explicitly");
    }

    private static void VerifyExistingRecordPatches()
    {
        byte[] reply = new byte[CharacterSaveSnapshot.SelectReplySize];
        WritePatternItemRecords(reply);
        // Unregistered item with masked Flag226 upper bits, still kept in its DB row.
        int maskedOffset = InventoryLedger.ReplyItemsOffset + 25;
        reply[maskedOffset] = 0;
        reply[maskedOffset + 7] = 0x80;
        reply[maskedOffset + 9] = 0x31;
        reply[maskedOffset + 8] = 0xC7;
        ItemSlot[] inventory = InventoryLedger.FromDataServerSelectReply(reply);
        var snapshot = CharacterSaveSnapshot.Capture(reply);
        snapshot.CaptureInventoryBaseline(inventory);
        using var client = new TcpClient();
        using var session = new ClientSession(9, client)
        {
            Attributes = new CharacterAttributes(), Inventory = inventory,
        };

        ItemSlot item = inventory[0];
        item.MagicDamageRate = 123;
        item.SetDword(204, 0xABCDEF01);
        item.EquipmentOccupiedFlag ^= 1;
        byte[] derivedOnly = snapshot.BuildRequest(session);
        Assert(derivedOnly.AsSpan(104, 25).SequenceEqual(reply.AsSpan(116, 25)),
            "runtime derivations do not change persisted DB25 bytes or reject saving");

        item.Level = 13;
        item.Flag200 = 1;
        item.Flag201 = 1;
        item.Flag202 = 5;
        item.Flag203 = 0x12;
        item.Flag229 = 1;
        item.Flag230 = 0;
        item.Flag254 = 0x80;
        byte[] upgraded = snapshot.BuildRequest(session);
        byte[] expected = reply.AsSpan(116, 25).ToArray();
        expected[1] = 0xED; // 13 << 3 | skill 0x80 | luck 4 | option low 1
        expected[7] = 0x52; // option high 0x40 | excellent bits 0x12
        expected[9] = 0x0C; // flag254 bit3 + flag229 bit2; flag230 cleared
        Assert(upgraded.AsSpan(104, 25).SequenceEqual(expected),
            "existing item upgrades alter only independently expected DB bit fields");

        inventory[1].Flag226 = 9;
        byte[] masked = snapshot.BuildRequest(session);
        Assert(masked[104 + 25 + 8] == 0xC9,
            "Flag226 low-nibble edit retains the masked original upper nibble");
        Assert(masked.AsSpan(104 + 25, 8).SequenceEqual(reply.AsSpan(maskedOffset, 8))
            && masked.AsSpan(104 + 25 + 9, 16).SequenceEqual(reply.AsSpan(maskedOffset + 9, 16)),
            "masked flag patch preserves the rest of the source record");

        item.Word255 = 0x11223344;
        item.Byte259 = 0x55;
        item.Word272 = 0x6677;
        item.Byte274 = 0x88;
        item.Dword276 = 0x99AABBCC;
        item.Word280 = 0xDDEE;
        byte[] options = snapshot.BuildRequest(session);
        Assert(options.AsSpan(104 + 11, 14).SequenceEqual(new byte[]
            { 0x44, 0x33, 0x22, 0x11, 0x55, 0x77, 0x66, 0x88, 0xCC, 0xBB, 0xAA, 0x99, 0xEE, 0xDD }),
            "all three persistent extension groups serialize at DB25 offsets");
        Assert(options.AsSpan(104 + 3, 4).SequenceEqual(reply.AsSpan(116 + 3, 4)),
            "upgrade does not rewrite the original big-endian serial");

        item.Word255 = 0;
        item.Byte259 = 0;
        Expect<NotSupportedException>(() => snapshot.BuildRequest(session),
            "literal zero option group cannot silently become FF sentinel on reload");
        item.Word255 = uint.MaxValue;
        item.Byte259 = byte.MaxValue;
        item.SetByte(248, reply[116 + 10]);
        item.SetByte(260, byte.MaxValue);
        byte[] switched = snapshot.BuildRequest(session);
        var decoded = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(decoded, switched.AsSpan(104, 25))
            && decoded.GetByte(248) == reply[116 + 10] && decoded.GetByte(260) == byte.MaxValue,
            "option removal and explicit rec260-to-rec248 transition survive reload");

        item.Word272 = 0;
        item.Byte274 = 0;
        Expect<NotSupportedException>(() => snapshot.BuildRequest(session),
            "literal zero secondary option group is rejected instead of normalized to FF");
        item.Word272 = ushort.MaxValue;
        item.Byte274 = byte.MaxValue;
        item.Dword276 = 0;
        item.Word280 = 0;
        byte[] clearedGroup = snapshot.BuildRequest(session);
        Assert(clearedGroup.AsSpan(104 + 19, 6).SequenceEqual(new byte[6]),
            "the third extension group supports the evidenced zero sentinel");

        item.Level = 16;
        Expect<NotSupportedException>(() => snapshot.BuildRequest(session),
            "out-of-domain upgraded level is rejected rather than wrapped to four bits");
    }

    private static void WritePatternItemRecords(byte[] reply)
    {
        for (int i = 0; i < InventoryLedger.SlotCount; i++)
        {
            var record = new byte[25];
            record[0] = 0x1A; // item index 26 is a confirmed registered code
            record[1] = 0x08;
            record[2] = (byte)(20 + (i % 200));
            uint serial = (uint)(i + 1);
            record[3] = (byte)(serial >> 24);
            record[4] = (byte)(serial >> 16);
            record[5] = (byte)(serial >> 8);
            record[6] = (byte)serial;
            record[7] = 0x20;
            record[8] = 0xFF;
            record[9] = 0x02;
            for (int n = 10; n < record.Length; n++) record[n] = (byte)(0x80 + (n + i) % 0x7F);
            record.CopyTo(reply, InventoryLedger.ReplyItemsOffset + i * InventoryLedger.ReplyItemStride);
        }

        byte[] empty = new byte[25];
        empty[0] = 0xFF;
        empty[7] = 0x80;
        empty[9] = 0xF0;
        for (int n = 10; n < empty.Length; n++) empty[n] = (byte)(0x31 + n);
        empty.CopyTo(reply, InventoryLedger.ReplyItemsOffset + 12 * InventoryLedger.ReplyItemStride);
    }

    private static void Fill(byte[] buffer, int offset, int length, byte seed)
    {
        for (int i = 0; i < length; i++)
        {
            buffer[offset + i] = unchecked((byte)(seed + i % 61));
            if (buffer[offset + i] == 0) buffer[offset + i] = seed;
        }
    }

    private static void Assert(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"Character-save self-test failed: {label}");
    }

    private static void Expect<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Character-save self-test failed: {label}");
    }
}
