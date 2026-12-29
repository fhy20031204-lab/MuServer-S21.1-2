using System.Buffers.Binary;

namespace MuServer.EXDataServer;

/// <summary>
/// Frame-layer goldens for the outer heads this batch implemented: 0x17, 0x70/0x71, 0x7C
/// (seven sub codes), 0xA4 (fifteen sub codes) and 0xBF. Every vector is derived from the
/// native answer constant quoted in the builder's doc comment, so a regression in the constant,
/// the sub byte or the verdict offset turns this file red.
///
/// The assertions deliberately check the byte that carries the VERDICT, not just the header -
/// the whole point of 复查卷 0x7C §0-R4 is that [4] is a constant sub code and the verdict lives
/// somewhere else (0x00 -> [26], 0x01 -> [44], 0x02 -> [38], 0x04 -> [28], 0x05/0x20 -> [40],
/// 0x10 -> [16] is the released slot).
/// </summary>
internal static class SelfTestOuterFamilies
{
    public static void Run()
    {
        VerifySubHeadRule();
        VerifyNameRegistration();
        VerifyPlayerOffline();
        VerifyPartyHandover();
        VerifyMuHelper();
        VerifyShopFrames();
        VerifyShopCacheModel();
        VerifyPartyFrames();
    }

    private static void VerifySubHeadRule()
    {
        // FC0:111 / :177 / :209 / :361 all test `!= 0xC1`, not "is C2/C4".
        Assert(ExProtocol.SubHeadOffset(0xC1) == 3, "C1 sub head at [3]");
        Assert(ExProtocol.SubHeadOffset(0xC2) == 4, "C2 sub head at [4]");
        Assert(ExProtocol.SubHeadOffset(0xC3) == 4, "C3 sub head at [4] (the native only special-cases C1)");
        Assert(ExProtocol.SubHeadOffset(0xC4) == 4, "C4 sub head at [4]");
    }

    private static void VerifyNameRegistration()
    {
        // Outer 0x70: Name@32(11), Account@6(11), Number@4, Token@24, PortalNumber@40.
        byte[] frame = new byte[64];
        frame[0] = 0xC1;
        frame[1] = 64;
        frame[2] = 0x70;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), 0x1234);
        WriteAscii(frame, 6, "acct01");
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(24, 8), 0x1122_3344_5566_7788ul);
        WriteAscii(frame, 32, "Alice");
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(40, 2), 0x00AB);

        ExProtocol.NameRegistrationRequest request = ExProtocol.ParseNameRegistration(frame);
        Assert(request.Name == "Alice" && request.Account == "acct01", "0x70 name@32 / account@6");
        Assert(request.Number == 0x1234 && request.PortalNumber == 0x00AB, "0x70 number@4 / portal@40");
        Assert(request.Token == 0x1122_3344_5566_7788ul, "0x70 token@24");
    }

    private static void VerifyPlayerOffline()
    {
        // Outer 0x71: serial@4, Name@17(10), shop token@24.
        byte[] frame = new byte[40];
        frame[0] = 0xC1;
        frame[1] = 40;
        frame[2] = 0x71;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), 0xBEEF);
        WriteAscii(frame, 17, "Alice");
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(24, 4), 0x0A0B_0C0D);

        ExProtocol.PlayerOfflineRequest request = ExProtocol.ParsePlayerOffline(frame);
        Assert(request.Serial == 0xBEEF, "0x71 serial@4 (the low half of the native PAIR32 gate)");
        Assert(request.Name == "Alice", "0x71 name@17");
        Assert(request.ShopToken == 0x0A0B_0C0D, "0x71 shop token@24");
    }

    private static void VerifyPartyHandover()
    {
        // 0x17/00: name@6, flag@17 - no answer frame at all.
        byte[] state = new byte[24];
        state[0] = 0xC1;
        state[1] = 24;
        state[2] = 0x17;
        state[3] = 0x00;
        WriteAscii(state, 6, "Bob");
        state[17] = 1;
        ExProtocol.PartyHandoverStateRequest parsedState = ExProtocol.ParsePartyHandoverState(state);
        Assert(parsedState.Name == "Bob" && parsedState.Flag == 1, "0x17/00 name@6 flag@17");

        // 0x17/01: echo@4, name@6, slots@17/@18.
        byte[] handover = new byte[24];
        handover[0] = 0xC1;
        handover[1] = 24;
        handover[2] = 0x17;
        handover[3] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(handover.AsSpan(4, 2), 55);
        WriteAscii(handover, 6, "Carol");
        handover[17] = 0;
        handover[18] = 2;
        ExProtocol.PartyHandoverRequest parsed = ExProtocol.ParsePartyHandover(handover);
        Assert(parsed.Echo == 55 && parsed.Name == "Carol" && parsed.FromSlot == 0 && parsed.ToSlot == 2, "0x17/01 fields");

        // The 14-byte answer: C1 0E 17 01, verdict@4, echo@6, low@10, high@12.
        byte[] answer = ExProtocol.BuildPartyHandoverAnswer(2, 55, 0xFFFF, 3);
        Assert(answer.Length == 14, "0x17/01 answer is 14 bytes");
        Assert(StartsWith(answer, [0xC1, 0x0E, 0x17, 0x01]), "0x17/01 answer header C1 0E 17 01 (constant 18288321)");
        Assert(answer[4] == 2, "0x17/01 verdict at [4] - NOT [8]");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(answer.AsSpan(6, 2)) == 55, "0x17/01 echo at [6..7]");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(answer.AsSpan(10, 2)) == 0xFFFF, "0x17/01 low word at [10..11]");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(answer.AsSpan(12, 2)) == 3, "0x17/01 high word at [12..13]");
    }

    private static void VerifyMuHelper()
    {
        // 0xBF/00: echo u32@4, name@19.
        byte[] register = new byte[40];
        register[0] = 0xC1;
        register[1] = 40;
        register[2] = 0xBF;
        register[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(register.AsSpan(4, 4), 0xAABB_CCDD);
        WriteAscii(register, 19, "Alice");
        ExProtocol.MuHelperRegisterRequest parsedRegister = ExProtocol.ParseMuHelperRegister(register);
        Assert(parsedRegister.Echo == 0xAABB_CCDD && parsedRegister.Name == "Alice", "0xBF/00 echo@4 name@19");

        byte[] answer = ExProtocol.BuildMuHelperRegisterAnswer(0xAABB_CCDD, 1);
        Assert(answer.Length == 12, "0xBF/00 answer is 12 bytes");
        Assert(StartsWith(answer, [0xC1, 0x0C, 0xBF, 0x00]), "0xBF/00 answer header C1 0C BF 00 (constant 12520641)");
        Assert(answer[8] == 1, "0xBF/00 verdict at [8]");
        Assert(answer[9] == 0 && answer[10] == 0 && answer[11] == 0, "0xBF/00 tail zeroed (native stack residue)");

        // 0xBF/01: four 11-byte helper names at +24/+35/+46/+57, echoed into [9..52].
        byte[] sync = new byte[80];
        sync[0] = 0xC1;
        sync[1] = 80;
        sync[2] = 0xBF;
        sync[3] = 0x01;
        BinaryPrimitives.WriteUInt32LittleEndian(sync.AsSpan(4, 4), 0x0102_0304);
        WriteAscii(sync, 8, "Leader");
        sync[19] = 1;
        WriteAscii(sync, 24, "Helper01");
        WriteAscii(sync, 35, "Helper02");
        ExProtocol.MuHelperSyncRequest parsedSync = ExProtocol.ParseMuHelperSync(sync);
        Assert(parsedSync.Echo == 0x0102_0304 && parsedSync.Name == "Leader" && parsedSync.Switch == 1, "0xBF/01 fields");
        string[] helpers = ExProtocol.MuHelperNames(parsedSync.Block);
        Assert(helpers[0] == "Helper01" && helpers[1] == "Helper02" && helpers[2].Length == 0, "0xBF/01 helper names at 11-byte stride");

        byte[] syncAnswer = ExProtocol.BuildMuHelperSyncAnswer(0x0102_0304, 0, parsedSync.Block);
        Assert(syncAnswer.Length == 56, "0xBF/01 answer is 56 bytes");
        Assert(StartsWith(syncAnswer, [0xC1, 0x38, 0xBF, 0x01]), "0xBF/01 answer header C1 38 BF 01 (constant 29309121)");
        Assert(syncAnswer[8] == 0, "0xBF/01 verdict at [8]");
        Assert(ExProtocol.ReadFixedString(syncAnswer.AsSpan(9, 11)) == "Helper01", "0xBF/01 echoes the helper block at [9]");
    }

    private static void VerifyShopFrames()
    {
        // ---- 0x7C/0x00 register (216 bytes, verdict at [26]) ----
        byte[] register = new byte[260];
        register[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(register.AsSpan(1, 2), 260);
        register[3] = 0x7C;
        register[4] = 0x00;
        WriteAscii(register, 5, "acct01");
        WriteAscii(register, 16, "Alice");
        BinaryPrimitives.WriteInt64LittleEndian(register.AsSpan(32, 8), 9001);
        BinaryPrimitives.WriteInt64LittleEndian(register.AsSpan(40, 8), 9101);
        BinaryPrimitives.WriteUInt16LittleEndian(register.AsSpan(48, 2), 7);
        register[72] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(register.AsSpan(76, 4), 3);

        ExProtocol.ShopRegisterRequest parsedRegister = ExProtocol.ParseShopRegister(register);
        Assert(parsedRegister.Account == "acct01" && parsedRegister.Name == "Alice", "0x7C/00 account@5 name@16");
        Assert(parsedRegister.AccountIndex == 9001 && parsedRegister.CharacterIndex == 9101, "0x7C/00 index pair@32/@40");
        Assert(parsedRegister.Echo == 7 && parsedRegister.IsModify == 1, "0x7C/00 echo@48 isModify@72");
        Assert(parsedRegister.SlotNumber == 3, "0x7C/00 display slot = first dword of the record@76");

        byte[] registerAnswer = ExProtocol.BuildShopRegisterAnswer(parsedRegister, ShopVerdicts.SlotInUse);
        Assert(registerAnswer.Length == 216, "0x7C/00 answer is 216 bytes");
        Assert(registerAnswer[0] == 0xC2 && registerAnswer[1] == 0x00 && registerAnswer[2] == 0xD8 && registerAnswer[3] == 0x7C,
            "0x7C/00 answer header C2 00 D8 7C (constant 0x7CD800C2, big-endian size)");
        Assert(registerAnswer[4] == 0x00, "0x7C/00 [4] is the constant sub code, not the verdict");
        Assert(registerAnswer[26] == ShopVerdicts.SlotInUse, "0x7C/00 verdict at [26]");
        Assert(registerAnswer[27] == 1, "0x7C/00 IsModify echoed at [27]");
        Assert(ExProtocol.ReadFixedString(registerAnswer.AsSpan(5, 11)) == "acct01", "0x7C/00 answer account@5");

        // ---- 0x7C/0x01 delete item (48 bytes, verdict at [44]) ----
        byte[] delete = new byte[48];
        delete[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(delete.AsSpan(1, 2), 48);
        delete[3] = 0x7C;
        delete[4] = 0x01;
        WriteAscii(delete, 5, "acct01");
        WriteAscii(delete, 24, "Alice");
        BinaryPrimitives.WriteUInt16LittleEndian(delete.AsSpan(36, 2), 0x1111);
        BinaryPrimitives.WriteUInt32LittleEndian(delete.AsSpan(40, 4), 5);
        ExProtocol.ShopDeleteRequest parsedDelete = ExProtocol.ParseShopDelete(delete);
        Assert(parsedDelete.Account == "acct01" && parsedDelete.Name == "Alice" && parsedDelete.Slot == 5, "0x7C/01 fields");

        byte[] deleteAnswer = ExProtocol.BuildShopDeleteAnswer(parsedDelete, ShopVerdicts.SlotOnBuy);
        Assert(deleteAnswer.Length == 48, "0x7C/01 answer is 48 bytes");
        Assert(StartsWith(deleteAnswer, [0xC2, 0x00, 0x30, 0x7C, 0x01]), "0x7C/01 answer header C2 00 30 7C 01 (constant 0x7C3000C2)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(deleteAnswer.AsSpan(36, 2)) == 0x1111, "0x7C/01 echoes u16@36");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(deleteAnswer.AsSpan(40, 4)) == 5, "0x7C/01 echoes slot@40");
        Assert(deleteAnswer[44] == ShopVerdicts.SlotOnBuy, "0x7C/01 verdict at [44]");

        // ---- 0x7C/0x02 profile (40 bytes, verdict at [38]) ----
        byte[] profile = new byte[96];
        profile[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(1, 2), 96);
        profile[3] = 0x7C;
        profile[4] = 0x02;
        WriteAscii(profile, 5, "acct01");
        WriteAscii(profile, 32, "Alice");
        BinaryPrimitives.WriteUInt32LittleEndian(profile.AsSpan(44, 4), 0x1234_5678);
        WriteAscii(profile, 48, "Sell Item");
        profile[93] = 0;
        profile[94] = 2;

        ExProtocol.ShopProfileRequest parsedProfile = ExProtocol.ParseShopProfile(profile);
        Assert(parsedProfile.Name == "Alice" && parsedProfile.ShopName == "Sell Item", "0x7C/02 name@32 shopName@48");
        Assert(parsedProfile.Branch == 0 && parsedProfile.SellType == 2, "0x7C/02 branch@93 sellType@94");

        byte[] profileAnswer = ExProtocol.BuildShopProfileAnswer(profile, ShopVerdicts.NotFound);
        Assert(profileAnswer.Length == 40, "0x7C/02 answer is 40 bytes");
        Assert(StartsWith(profileAnswer, [0xC2, 0x00, 0x28, 0x7C, 0x02]), "0x7C/02 answer header C2 00 28 7C 02 (constant 0x7C2800C2)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(profileAnswer.AsSpan(32, 4)) == 0x1234_5678, "0x7C/02 echoes u32@44 into [32]");
        Assert(profileAnswer[36] == 0 && profileAnswer[37] == 2, "0x7C/02 branch@36 sellType@37");
        Assert(profileAnswer[38] == ShopVerdicts.NotFound, "0x7C/02 verdict at [38]");

        // ---- 0x7C/0x04 buy reject (32 bytes, verdict at [28]) ----
        byte[] buy = new byte[96];
        buy[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(buy.AsSpan(1, 2), 96);
        buy[3] = 0x7C;
        buy[4] = 0x04;
        WriteAscii(buy, 5, "buyer");
        BinaryPrimitives.WriteUInt32LittleEndian(buy.AsSpan(28, 4), 0x0A0B_0C0D);
        BinaryPrimitives.WriteInt64LittleEndian(buy.AsSpan(32, 8), 0x1111);
        BinaryPrimitives.WriteInt64LittleEndian(buy.AsSpan(40, 8), 0x2222);
        WriteAscii(buy, 48, "Alice");
        BinaryPrimitives.WriteUInt32LittleEndian(buy.AsSpan(60, 4), 4);
        WriteAscii(buy, 72, "tail72");

        ExProtocol.ShopBuyRequest parsedBuy = ExProtocol.ParseShopBuy(buy);
        Assert(parsedBuy.Account == "buyer" && parsedBuy.OwnerName == "Alice", "0x7C/04 account@5 owner@48");
        Assert(parsedBuy.SlotIndex == 4 && parsedBuy.Echo28 == 0x0A0B_0C0D, "0x7C/04 slot@60 echo@28");

        byte[] reject = ExProtocol.BuildShopBuyReject(parsedBuy, ShopVerdicts.WCoinInsufficient);
        Assert(reject.Length == 32, "0x7C/04 reject is 32 bytes");
        Assert(StartsWith(reject, [0xC2, 0x00, 0x20, 0x7C, 0x04]), "0x7C/04 reject header C2 00 20 7C 04 (constant 0x7C2000C2)");
        Assert(reject[28] == ShopVerdicts.WCoinInsufficient, "0x7C/04 verdict at [28]");

        // ---- 0x7C/0x05 settlement (864 bytes, verdict at [40]) ----
        byte[] settle = new byte[128];
        settle[0] = 0xC1;
        settle[1] = 128;
        settle[2] = 0x7C;
        settle[3] = 0x05;
        WriteAscii(settle, 5, "buyer");
        WriteAscii(settle, 16, "BuyerName");
        BinaryPrimitives.WriteUInt32LittleEndian(settle.AsSpan(28, 4), 0x0F0F);
        BinaryPrimitives.WriteInt64LittleEndian(settle.AsSpan(40, 8), 77);
        BinaryPrimitives.WriteInt64LittleEndian(settle.AsSpan(48, 8), 88);
        WriteAscii(settle, 56, "ownAcct");
        WriteAscii(settle, 67, "OwnerName");
        BinaryPrimitives.WriteUInt32LittleEndian(settle.AsSpan(84, 4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(settle.AsSpan(88, 4), 6);

        ExProtocol.ShopSettleRequest parsedSettle = ExProtocol.ParseShopSettle(settle);
        Assert(parsedSettle.Account == "buyer" && parsedSettle.OwnerName == "OwnerName", "0x7C/05 buyer@5 owner@67");
        Assert(parsedSettle.TargetSlot == 2 && parsedSettle.ShopSlot == 6, "0x7C/05 target slot@84 shop slot@88");

        byte[] block = ShopNode.CreateEmptyBlock();
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0, 4), 6);
        byte[] settlement = ExProtocol.BuildShopSettlementAnswer(parsedSettle, 0, block);
        Assert(settlement.Length == 864, "0x7C/05 answer is 864 bytes");
        Assert(settlement[0] == 0xC2 && settlement[1] == 0x03 && settlement[2] == 0x60 && settlement[3] == 0x7C && settlement[4] == 0x06,
            "0x7C/05 answer header C2 03 60 7C 06 (constant 0x7C6003C2, sub byte 6)");
        Assert(settlement[40] == 0, "0x7C/05 verdict at [40]");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(settlement.AsSpan(64, 4)) == 6, "0x7C/05 block copied at [64]");

        // ---- 0x7C/0x10 slot released (20 bytes) ----
        byte[] released = ExProtocol.BuildShopSlotReleased("Alice", 6);
        Assert(released.Length == 20, "0x7C/0x10 broadcast is 20 bytes");
        Assert(StartsWith(released, [0xC2, 0x00, 0x14, 0x7C, 0x10]), "0x7C/0x10 header C2 00 14 7C 10 (constant 0x7C1400C2)");
        Assert(ExProtocol.ReadFixedString(released.AsSpan(5, 11)) == "Alice", "0x7C/0x10 name@5");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(released.AsSpan(16, 4)) == 6, "0x7C/0x10 released slot@16");

        // ---- 0x7C/0x50 GremoryCase push (72 bytes) ----
        byte[] item = new byte[25];
        item[0] = 0x11;
        byte[] push = ExProtocol.BuildGremoryCasePush(0x0F0F, 3, item, 4242);
        Assert(push.Length == 72, "0x7C/0x50 push is 72 bytes");
        Assert(StartsWith(push, [0xC2, 0x00, 0x48, 0x7C, 0x50]), "0x7C/0x50 header C2 00 48 7C 50 (constant 0x7C4800C2)");
        Assert(push[18] == 3, "0x7C/0x50 ItemGUID at [18]");
        Assert(push[19] == 0x11, "0x7C/0x50 item block at [19]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(push.AsSpan(48, 4)) == 4242, "0x7C/0x50 AuthCode at [48]");
    }

    private static void VerifyShopCacheModel()
    {
        // The empty-block template: display slot 0xFFFFFFFF, 125 bytes of 0xFF, zero prices.
        byte[] empty = ShopNode.CreateEmptyBlock();
        Assert(empty.Length == ShopNode.BlockSize, "shop block is 800 bytes");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(empty.AsSpan(0, 4)) == 0xFFFFFFFF, "empty block display slot = 0xFFFFFFFF");
        Assert(empty.AsSpan(4, 125).ToArray().All(static b => b == 0xFF), "empty block item area is 0xFF x 125");
        Assert(empty.AsSpan(132, 12).ToArray().All(static b => b == 0), "empty block prices zeroed");

        var node = new ShopNode("Alice", "acct01", 1);
        Assert(node.IsSlotEmpty(0), "a fresh node's slots are empty");
        BinaryPrimitives.WriteUInt32LittleEndian(node.Blocks[2].AsSpan(0, 4), 2);
        Assert(!node.IsSlotEmpty(2) && node.DisplaySlot(2) == 2, "a written display slot is no longer empty");

        // Items blob is 20 x 144 and only carries the block prefix.
        byte[] items = node.ToDbItems();
        Assert(items.Length == 2880, "PersonalShopRenewalList.Items is 2880 bytes");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(items.AsSpan(2 * ShopNode.DbSlotSize, 4)) == 2, "toDbItems keeps the display slot at 144-byte stride");

        node.ClearSlot(2);
        Assert(node.IsSlotEmpty(2), "ClearSlot restores the empty template");

        // Broadcast body: 68-byte header + one 800-byte block per non-empty slot.
        node.Blocks[1].AsSpan(0, 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(node.Blocks[1].AsSpan(0, 4), 1);
        node.Status = 7;
        node.PayType = 3;
        node.Account = "acct01";
        node.ShopName = "Shop Title";
        byte[] broadcast = ExProtocol.BuildShopBroadcast(node, [1]);
        Assert(broadcast.Length == 68 + ShopNode.BlockSize, "0x7C/0x20 broadcast = 68 + N x 800");
        Assert(broadcast[3] == 0x7C && broadcast[4] == 0x20, "0x7C/0x20 header");
        Assert(ExProtocol.ReadFixedString(broadcast.AsSpan(6, 8)) == "Alice", "0x7C/0x20 name@6");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(broadcast.AsSpan(64, 4)) == 1, "0x7C/0x20 block count at [64]");
        // N-13/N-1 regression, offsets from sub_14001DFF0:151-153 (BYTE14(v98[3]) / HIBYTE(v98[3])):
        // Machine stores 14001E185/195/1A2 settle title@17, status@62, paytype@63.
        Assert(broadcast[62] == 7, "0x7C/0x20 status at [62] (BYTE14(v98[3]) <- node+64)");
        Assert(broadcast[63] == 3, "0x7C/0x20 pay type at [63] (machine store 14001E1A2)");
        Assert(ExProtocol.ReadFixedString(broadcast.AsSpan(17, 45)) == node.ShopName, "0x7C/0x20 title at [17..61], not Account");
        // A 10-character name owns [14..15] as its 9th/10th characters - never status/paytype.
        var longNode = new ShopNode("ABCDEFGHIJ", "acct01", 1);
        byte[] longBroadcast = ExProtocol.BuildShopBroadcast(longNode, [], branch: 0);
        Assert(ExProtocol.ReadFixedString(longBroadcast.AsSpan(6, 10)) == "ABCDEFGHIJ", "0x7C/0x20 10-char name fills [6..15]");
        Assert(longBroadcast[14] == (byte)'I' && longBroadcast[15] == (byte)'J', "0x7C/0x20 name tail [14..15] stays name");
        Assert(longBroadcast[62] == 0 && longBroadcast[63] == 0, "0x7C/0x20 closed empty node has status/paytype zero at [62]/[63]");
    }

    private static void VerifyPartyFrames()
    {
        // ---- 0x00 create (12 bytes: echo@4, ret@8) ----
        byte[] createAnswer = ExProtocol.BuildPartyCreateAnswer(0x1234_5678, -2);
        Assert(createAnswer.Length == 12, "0xA4/00 answer is 12 bytes");
        Assert(StartsWith(createAnswer, [0xC1, 0x0C, 0xA4, 0x00]), "0xA4/00 header C1 0C A4 00");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(createAnswer.AsSpan(4, 4)) == 0x1234_5678, "0xA4/00 echo@4");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(createAnswer.AsSpan(8, 4)) == -2, "0xA4/00 ret@8");

        // ---- 0x01 list (768 bytes, 123-byte entries) ----
        ExProtocol.PartyListEntry[] entries =
        [
            new("Leader1", "Recruit", 1, 0, 2, 100, 400),
        ];
        byte[] list = ExProtocol.BuildPartyListAnswer(entries);
        Assert(list.Length == 768, "0xA4/01 answer is 768 bytes");
        Assert(list[0] == 0xC2 && list[1] == 0x03 && list[2] == 0x00 && list[3] == 0xA4 && list[4] == 0x01,
            "0xA4/01 header C2 03 00 A4 01 (big-endian size)");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(list.AsSpan(12, 4)) == 1, "0xA4/01 entry count at [5]");
        Assert(ExProtocol.ReadFixedString(list.AsSpan(28, 41)) == "Recruit", "0xA4/01 entry Title at entry+0");
        Assert(list[28 + 41] == 1 && list[28 + 42] == 0 && list[28 + 43] == 2, "0xA4/01 GensType/UsePassWord/CurMemberCount");
        Assert(ExProtocol.ReadFixedString(list.AsSpan(28 + 48, 11)) == "Leader1", "0xA4/01 PartyLeaderName at entry+48");
        Assert(ExProtocol.PartyEntryStride == 123, "the query helpers step the entry at 123 bytes (140014210:36)");

        // ---- 0x03 detail (68 bytes) ----
        // N-13/N-2 regression, offsets from sub_1400111D0:46-117: UsePassWord@24, GensType@25,
        // Title@26 (40B), JoinType@67 - the pre-fix build swapped [24]/[25] and never wrote [67].
        byte[] detail = ExProtocol.BuildPartyDetailAnswer(
            "Leader1", 0, 0x1234, 0x40, usePassWord: 1, gensType: 2, title: "Recruit", joinType: 3);
        Assert(detail.Length == 68 && StartsWith(detail, [0xC1, 0x44, 0xA4, 0x03]), "0xA4/03 header C1 44 A4 03");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(detail.AsSpan(4, 4)) == 0x1234, "0xA4/03 echo@4");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(detail.AsSpan(8, 4)) == 0, "0xA4/03 ret@8 (0 = wait-list row found)");
        Assert(detail[12] == 0x40, "0xA4/03 leader state@12");
        Assert(ExProtocol.ReadFixedString(detail.AsSpan(13, 10)) == "Leader1", "0xA4/03 wait-row leader name@13");
        Assert(detail[24] == 1 && detail[25] == 2, "0xA4/03 UsePassWord@24 / GensType@25 (native order, N-2)");
        Assert(ExProtocol.ReadFixedString(detail.AsSpan(26, 40)) == "Recruit", "0xA4/03 Title@26");
        Assert(detail[67] == 3, "0xA4/03 JoinType@67 (v33 <- the wait-list column)");
        byte[] emptyDetail = ExProtocol.BuildPartyDetailAnswer(string.Empty, -1, 0, 0xFF, 0xFF, 0xFF, string.Empty, 0xFF);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(emptyDetail.AsSpan(8, 4)) == -1, "0xA4/03 ret -1 when no party");
        Assert(emptyDetail[24] == 0xFF && emptyDetail[25] == 0xFF && emptyDetail[67] == 0xFF,
            "0xA4/03 missing columns stay at the native -1 sentinel");

        // ---- 0x04 leader member list (220 bytes = 5 header + 10 x 20) ----
        // N-13/N-3 regression: the 0xA4/04 block is the sub_1400145D0 record
        // (Name@+0 11B, Class@+11, MemberLevel@+12 i32, JoinType@+16, [+17..19] = 0) built from
        // WZ_GetPartyMatchingWaitListForLeader - the deleted in-memory builder wrote
        // UserNumber@+16 and flags at +17/+18 instead.
        byte[] memberList = ExProtocol.BuildPartyWaitMemberListAnswer(
            [new ExProtocol.PartyWaitMember("Member1", 3, 321, 1), new ExProtocol.PartyWaitMember("Applicant", 1, 88, 0)],
            echo: 0x5A5A);
        Assert(memberList.Length == 220 && StartsWith(memberList, [0xC2, 0x00, 0xDC, 0xA4, 0x04]), "0xA4/04 header C2 00 DC A4 04");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(memberList.AsSpan(8, 4)) == 0x5A5A, "0xA4/04 echo@8 (request u32@4)");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(memberList.AsSpan(12, 4)) == 2, "0xA4/04 row count@12");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(memberList.AsSpan(16, 4)) == 0, "0xA4/04 [16..19] stays zero (v13)");
        Assert(ExProtocol.ReadFixedString(memberList.AsSpan(20, 11)) == "Member1", "0xA4/04 record 0 name@+0");
        Assert(memberList[20 + 11] == 3, "0xA4/04 record 0 Class@+11");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(memberList.AsSpan(20 + 12, 4)) == 321, "0xA4/04 record 0 MemberLevel@+12");
        Assert(memberList[20 + 16] == 1, "0xA4/04 record 0 JoinType@+16");
        Assert(memberList.AsSpan(20 + 17, 3).ToArray().All(static b => b == 0), "0xA4/04 record tail [+17..19] stays zero");
        Assert(ExProtocol.ReadFixedString(memberList.AsSpan(40, 11)) == "Applicant", "0xA4/04 record 1 at 20 + 20");

        // ---- 0x05 approval (44 bytes, verdict@20) ----
        var approve = new ExProtocol.PartyApproveRequest("Member1", "Leader1", 1, 0, 9, 0x0102);
        byte[] approveAnswer = ExProtocol.BuildPartyApproveAnswer(approve, 0, 1);
        Assert(approveAnswer.Length == 44 && StartsWith(approveAnswer, [0xC1, 0x2C, 0xA4, 0x05]), "0xA4/05 header C1 2C A4 05");
        Assert(approveAnswer[17] == 1, "0xA4/05 send type at [17]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(approveAnswer.AsSpan(4, 4)) == 0, "0xA4/05 verdict at [4]");

        // ---- 0x06 cancel (16 bytes) ----
        var cancel = new ExProtocol.PartyCancelRequest("Leader1", 1, 0x0A0B, 0x0C0D);
        byte[] cancelAnswer = ExProtocol.BuildPartyCancelAnswer(cancel);
        Assert(cancelAnswer.Length == 16 && StartsWith(cancelAnswer, [0xC1, 0x10, 0xA4, 0x06]), "0xA4/06 header C1 10 A4 06");
        Assert(cancelAnswer[4] == 1 && BinaryPrimitives.ReadUInt32LittleEndian(cancelAnswer.AsSpan(8, 4)) == 0x0C0D, "0xA4/06 flag@4 number@8");

        // ---- 0x07 change leader (20 bytes) ----
        byte[] leaderRequest = new byte[24];
        leaderRequest[0] = 0xC1; leaderRequest[1] = 24; leaderRequest[2] = 0xA4; leaderRequest[3] = 0x07;
        ExProtocol.WriteFixedString(leaderRequest.AsSpan(4, 11), "Member1");
        BinaryPrimitives.WriteUInt32LittleEndian(leaderRequest.AsSpan(16, 4), 0x12345678);
        leaderRequest[20] = 11;
        ExProtocol.PartyChangeLeaderRequest parsedLeaderRequest = ExProtocol.ParsePartyChangeLeader(leaderRequest);
        Assert(parsedLeaderRequest.MemberName == "Member1" && parsedLeaderRequest.Echo16 == 0x12345678
            && parsedLeaderRequest.Mode20 == 11,
            "0xA4/07 request reads Name@4, dword@16 and mode byte@20 (sub_140266130 builder)");

        // ---- 0x07 change leader answer (20 bytes) ----
        byte[] leaderAnswer = ExProtocol.BuildPartyChangeLeaderAnswer(5, 0x00010002u, 0, 1);
        Assert(leaderAnswer.Length == 20 && StartsWith(leaderAnswer, [0xC1, 0x14, 0xA4, 0x07]), "0xA4/07 header C1 14 A4 07");
        Assert(leaderAnswer[16] == 1, "0xA4/07 send type at [16]");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(leaderAnswer.AsSpan(8, 4)) == 0x00010002u,
            "0xA4/07 member number@8 is written as i32 (R-1: session number, not u16 level)");

        // ---- 0x14 member change / leave notice (20 bytes; shape pinned, producer owned by GS-EX-02) ----
        byte[] memberChange = ExProtocol.BuildPartyMemberChangeNotify(0x00010002u, 1, "Leaver");
        Assert(memberChange.Length == 20 && StartsWith(memberChange, [0xC1, 0x14, 0xA4, 0x14]),
            "0xA4/14 header C1 14 A4 14");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(memberChange.AsSpan(4, 4)) == 0x00010002u,
            "0xA4/14 member number@4 is i32 (recipient slot session number)");
        Assert(memberChange[8] == 1 && ExProtocol.ReadFixedString(memberChange.AsSpan(9, 11)) == "Leaver",
            "0xA4/14 type@8 + 11B name@9");

        // ---- 0x11 member snapshot (216 bytes) ----
        var party = new PartyNode("Leader1", 7);
        party.Slots[1].Occupied = 1;
        party.Slots[1].Connected = 1;
        party.Slots[1].Name = "Member1";
        party.Slots[1].UserNumber = 42;
        byte[] snapshot = ExProtocol.BuildPartySnapshotFor(party, 0, empty: false);
        Assert(snapshot.Length == 216, "0xA4/11 snapshot is 216 bytes");
        Assert(snapshot[0] == 0xC2 && snapshot[1] == 0x00 && snapshot[2] == 0xD8 && snapshot[3] == 0xA4 && snapshot[4] == 0x11,
            "0xA4/11 header C2 00 D8 A4 11 (constant 0xA4D800C2)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(snapshot.AsSpan(8, 4)) == 2, "0xA4/11 member count at [8]");
        Assert(ExProtocol.ReadFixedString(snapshot.AsSpan(12, 11)) == "Leader1", "0xA4/11 leader name at [12]");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(snapshot.AsSpan(24, 4)) == 7, "0xA4/11 party serial at [24]");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(snapshot.AsSpan(36, 4)) == 1, "0xA4/11 member 0 occupied flag at 36");
        Assert(ExProtocol.ReadFixedString(snapshot.AsSpan(36 + 36 + 8, 11)) == "Member1", "0xA4/11 member 1 name at 36 + 36 + 8");

        // N-13/N-8 regression: the broadcastOnly form (FB90 third argument = 1) sends member
        // count 0 and leaves the five member blocks at the native template - verified bytes of
        // xmmword_14002BCC0/BCD0 in dump/EXDataServerU.exe: per block [0..19] = 0, [20..27] =
        // 0xFF (State/LocalIndex+1 = -1), [28..35] = 0.
        byte[] emptySnapshot = ExProtocol.BuildPartySnapshotFor(party, 0, empty: true);
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(emptySnapshot.AsSpan(8, 4)) == 0, "0xA4/11 broadcastOnly member count is 0");
        Assert(ExProtocol.ReadFixedString(emptySnapshot.AsSpan(12, 11)) == "Leader1", "0xA4/11 broadcastOnly keeps the leader name");
        for (int i = 0; i < PartyNode.SlotCount; i++)
        {
            int baseOffset = 36 + 36 * i;
            Assert(emptySnapshot.AsSpan(baseOffset, 20).ToArray().All(static b => b == 0),
                $"0xA4/11 broadcastOnly block {i} [0..19] stays zero");
            Assert(emptySnapshot.AsSpan(baseOffset + 20, 8).ToArray().All(static b => b == 0xFF),
                $"0xA4/11 broadcastOnly block {i} State/LocalIndex+1 stay -1");
            Assert(emptySnapshot.AsSpan(baseOffset + 28, 8).ToArray().All(static b => b == 0),
                $"0xA4/11 broadcastOnly block {i} [28..35] stays zero");
        }

        // ---- 0x12 sync (148 bytes: request shifted four bytes right) ----
        byte[] syncRequest = new byte[160];
        for (int i = 0; i < syncRequest.Length; i++)
        {
            syncRequest[i] = (byte)i;
        }

        byte[] syncAnswer = ExProtocol.BuildPartySyncAnswer(syncRequest, 0x0A0B, 0x0C0D);
        Assert(syncAnswer.Length == 148 && StartsWith(syncAnswer, [0xC1, 0x94, 0xA4, 0x12]), "0xA4/12 header C1 94 A4 12");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(syncAnswer.AsSpan(4, 4)) == 0x0A0B, "0xA4/12 [4] overwritten with the user index");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(syncAnswer.AsSpan(8, 4)) == 0x0C0D, "0xA4/12 [8] overwritten with the party index");
        Assert(syncAnswer[12] == syncRequest[8], "0xA4/12 body holds the request shifted by four bytes (answer[i] = request[i - 4])");

        // ---- 0x13 / 0x15 / 0x16 / 0x17 / 0x18 ----
        byte[] offlineAnswer = ExProtocol.BuildPartyMemberOfflineAnswer(7, 42, 0, 2);
        Assert(offlineAnswer.Length == 20 && StartsWith(offlineAnswer, [0xC1, 0x14, 0xA4, 0x13]), "0xA4/13 header C1 14 A4 13");
        Assert(offlineAnswer[16] == 2, "0xA4/13 send type at [16]");

        var wait = new WaitMatchingEntry { LeaderName = "Leader1", Title = "Recruit", MinLevel = 100, MaxLevel = 400, MemberCount = 2 };
        byte[] recruit = ExProtocol.BuildPartyRecruitAnswer(wait);
        Assert(recruit.Length == 68 && StartsWith(recruit, [0xC1, 0x44, 0xA4, 0x15]), "0xA4/15 header C1 44 A4 15");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(recruit.AsSpan(8, 4)) == 1, "0xA4/15 ret is 1 on success (not 0)");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(ExProtocol.BuildPartyRecruitAnswer(null).AsSpan(8, 4)) == -1, "0xA4/15 ret -1 without a row");

        byte[] invite = ExProtocol.BuildPartyInviteFriendPush("Member1", 42, 1, 10, 20, 30);
        Assert(invite.Length == 48 && StartsWith(invite, [0xC1, 0x30, 0xA4, 0x16]), "0xA4/16 header C1 30 A4 16");
        Assert(ExProtocol.ReadFixedString(invite.AsSpan(4, 11)) == "Member1", "0xA4/16 target name@4");

        byte[] friendInfo = ExProtocol.BuildPartyFriendInfoAnswer(42, 2);
        Assert(friendInfo.Length == 12 && StartsWith(friendInfo, [0xC1, 0x0C, 0xA4, 0x17]), "0xA4/17 header C1 0C A4 17");
        Assert(friendInfo[8] == 2, "0xA4/17 verdict at [8]");

        byte[] forwardSource = new byte[48];
        WriteAscii(forwardSource, 12, "Target12");
        byte[] forward = ExProtocol.BuildPartyCharacterForward(forwardSource);
        Assert(forward.Length == 44 && StartsWith(forward, [0xC1, 0x2C, 0xA4, 0x18]), "0xA4/18 header C1 2C A4 18");
        Assert(forward.AsSpan(4, 4).ToArray().All(static b => b == 0xFF), "0xA4/18 [4..7] = -1 as the native constant does");
        Assert(ExProtocol.ReadFixedString(forward.AsSpan(12, 8)) == "Target12", "0xA4/18 copies the request block from [12]");
    }

    /// <summary>
    /// Prefix comparison: `x is [..]` in a list pattern would demand the exact frame length, and
    /// these frames are longer than their header, so the header check has to be a prefix test.
    /// </summary>
    private static bool StartsWith(byte[] packet, params byte[] prefix) =>
        packet.Length >= prefix.Length && packet.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static void WriteAscii(byte[] target, int offset, string value)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, target.Length - offset)).CopyTo(target.AsSpan(offset));
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"SELF-TEST FAILED: {message}");
        }
        RegressionChecks.Passed();
    }
}
