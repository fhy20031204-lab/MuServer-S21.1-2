using System.Buffers.Binary;

namespace MuServer.EXDataServer;

/// <summary>
/// Focused regression vectors for the EXDS 0x7C repair set. Call Run from the
/// existing EXDS self-test entry point; that shared entry point is owned elsewhere.
/// </summary>
internal static class ShopRepairSelfTest
{
    public static void Run()
    {
        VerifyPurchaseOrderPaddingAndOffsets();
        VerifySettlementSwitchEcho();
        VerifyNativeShopBlockReset();
        VerifyPentagramExtensionLayout();
        VerifyWingCoreExtensionLayout();
    }

    private static void VerifyPurchaseOrderPaddingAndOffsets()
    {
        byte[] raw = new byte[96];
        raw[0] = 0xC2;
        raw[3] = 0x7C;
        raw[4] = 0x04;
        for (int i = 0; i < 4; i++) raw[23 + i] = (byte)(0xA0 + i);
        BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(32, 8), 0x0807060504030201);
        BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(40, 8), 0x1817161514131211);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(60, 4), 7);
        ExProtocol.ShopBuyRequest request = ExProtocol.ParseShopBuy(raw);
        var owner = new NameCacheEntry("Owner", "OwnerAcct", 0, 0x1234, 1, 2);

        byte[] packet = ExProtocol.BuildShopPurchaseOrder(owner, request, requesterSlot: 3);
        Assert(packet.Length == 120 && packet[0] == 0xC2 && packet[3] == 0x7C && packet[4] == 0x05,
            "shop purchase push is C2 7C/05, 120 bytes");
        Assert(packet[58] == 0xA0 && packet[59] == 0xA1 && packet[60] == 0xA2 && packet[61] == 0xA3,
            "purchase push preserves the native overlapping [58] store and raw[23..26]");
        Assert(packet[62] == 0 && packet[63] == 0, "purchase push preserves the native [62..63] gap");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(64, 8)) == 0x0807060504030201,
            "purchase push owner value starts at [64]");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(packet.AsSpan(72, 8)) == 0x1817161514131211,
            "purchase push price starts at [72]");
    }

    private static void VerifySettlementSwitchEcho()
    {
        byte[] raw = new byte[96];
        raw[32] = 3;
        ExProtocol.ShopSettleRequest request = ExProtocol.ParseShopSettle(raw);
        byte[] packet = ExProtocol.BuildShopSettlementAnswer(request, request.Switch, ShopNode.CreateEmptyBlock());
        Assert(packet.Length == 864 && packet[4] == 0x06 && packet[40] == 3,
            "settlement early answer echoes request switch at [40]");
    }

    private static void VerifyNativeShopBlockReset()
    {
        byte[] block = Enumerable.Repeat((byte)0x5A, ShopNode.BlockSize).ToArray();
        EXDataServerHost.ResetShopBlock(block);
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(block) == ShopNode.EmptyDisplaySlot,
            "reset shop block uses the empty display-slot sentinel");
        Assert(block.AsSpan(4, 125).IndexOfAnyExcept((byte)0xFF) < 0,
            "reset shop block fills all five item records with 0xFF");
        Assert(block[144] == 0xFF && block[149] == 0x01 && block[150] == 0x00 && block[161] == 0xFF,
            "reset shop block restores the native pentagram sentinel record");
        Assert(block.AsSpan(600, 12).IndexOfAnyExcept((byte)0) < 0 &&
               block.AsSpan(612, 25).IndexOfAnyExcept((byte)0xFF) < 0,
            "reset shop block restores the native wing-core empty record");
        Assert(block.AsSpan(132, 12).IndexOfAnyExcept((byte)0) < 0,
            "reset shop block clears the three item price dwords");
    }

    private static void VerifyPentagramExtensionLayout()
    {
        string[] columns =
        [
            "Type", "Index", "Attribute", "ItemSection", "ItemType", "ItemLevel",
            "OptionIndexRank1", "OptionLevelRank1", "OptionIndexRank2", "OptionLevelRank2",
            "OptionIndexRank3", "OptionLevelRank3", "OptionIndexRank4", "OptionLevelRank4",
            "OptionIndexRank5", "OptionLevelRank5", "MasteryOptionIndex",
        ];
        var row = columns.Select((column, value) => new KeyValuePair<string, string>(column, value.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        byte[] record = new byte[18];

        EXDataServerHost.WritePentagramExtension(record, row);
        Assert(record[0] == 0 && record[1] == 1 && record[2] == 2 && record[3] == 3,
            "pentagram byte fields retain their native order");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(4, 2)) == 4 && record[6] == 5,
            "pentagram item type is a little-endian word followed by item level");
        Assert(record[7] == 6 && record[16] == 15 && record[17] == 16,
            "pentagram option and mastery bytes occupy [7..17]");
    }

    private static void VerifyWingCoreExtensionLayout()
    {
        byte[] itemInfo = Enumerable.Range(0, 25).Select(value => (byte)value).ToArray();
        var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["coreSerial"] = "123456789",
            ["coreSlot"] = "7",
            ["itemInfoHex"] = Convert.ToHexString(itemInfo),
        };
        byte[] record = new byte[40];

        EXDataServerHost.WriteWingCoreExtension(record, 1, row);
        Assert(BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(0, 8)) == 123456789 &&
               BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(8, 4)) == 7,
            "wing-core serial and slot occupy the first 12 bytes");
        Assert(record.AsSpan(12, 25).SequenceEqual(itemInfo), "wing-core itemInfo is copied byte for byte");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Shop repair self test failed: " + message);
        }
        RegressionChecks.Passed();
    }
}
