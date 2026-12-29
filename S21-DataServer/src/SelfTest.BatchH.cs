using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批H 台架：0x7C 个人商店 + 0xE9 屏蔽名单。
/// <para>钉住：① 两族各三个 sub 的精确注册键（head 级通配已撤除）；
/// ② 0x7C/01 登记物品与 0x7C/02 删除物品的输入偏移；③ 0x7C/02 的 32B 回帧；
/// ④ 0xE9/01 INSERT、0xE9/02 DELETE 的输入偏移；⑤ 两族现有读帧构建器未被破坏。</para>
/// <para>伪码依据：<c>sub_1400296E0</c> case 0x7C/0xE9；<c>sub_14005FFC0</c> ·
/// <c>sub_140060990</c> · <c>sub_140013800</c>。</para>
/// </summary>
internal static class SelfTestBatchH
{
    public static void Run()
    {
        VerifyPersonalShopSubHeads();
        VerifyBlockChatSubHeads();
        VerifyPersonalShopSaveParse();
        VerifyPersonalShopDeleteParseAndFrame();
        VerifyPersonalShopEraseShape();
        VerifyBlockChatInsertParse();
        VerifyBlockChatDeleteParse();
        VerifyReadFrameBuildersIntact();
    }

    private static void VerifyPersonalShopSubHeads()
    {
        IDataHandler read = new CPersonalShopHandler(0x00, null!, null!, null!);
        IDataHandler save = new CPersonalShopHandler(0x01, null!, null!, null!);
        IDataHandler delete = new CPersonalShopHandler(0x02, null!, null!, null!);

        Assert(read.Head == 0x7C && read.SubHead is 0x00,
            "0x7C/00: Head=0x7C · SubHead=0x00（精确键，不再是 null 通配）");
        Assert(save.Head == 0x7C && save.SubHead is 0x01,
            "0x7C/01: Head=0x7C · SubHead=0x01（登记物品精确键）");
        Assert(delete.Head == 0x7C && delete.SubHead is 0x02,
            "0x7C/02: Head=0x7C · SubHead=0x02（删除物品精确键）");
    }

    private static void VerifyBlockChatSubHeads()
    {
        IDataHandler read = new CBlockChatHandler(0x00, null!, null!, null!);
        IDataHandler insert = new CBlockChatHandler(0x01, null!, null!, null!);
        IDataHandler delete = new CBlockChatHandler(0x02, null!, null!, null!);

        Assert(read.Head == 0xE9 && read.SubHead is 0x00,
            "0xE9/00: Head=0xE9 · SubHead=0x00（精确键，不再是 null 通配）");
        Assert(insert.Head == 0xE9 && insert.SubHead is 0x01,
            "0xE9/01: Head=0xE9 · SubHead=0x01（INSERT 精确键）");
        Assert(delete.Head == 0xE9 && delete.SubHead is 0x02,
            "0xE9/02: Head=0xE9 · SubHead=0x02（DELETE 精确键）");
    }

    /// <summary>
    /// 0x7C/01（<c>sub_14005FFC0</c>）：Account@10 · Name@21 · IsModify@36 · Slot i32@40 ·
    /// 槽块 144B@[40..183]。首 dword 同时是 Slot，且 [36] 的 IsModify 不得串进 [40]。
    /// </summary>
    private static void VerifyPersonalShopSaveParse()
    {
        var req = new byte[184];
        Encoding.ASCII.GetBytes("ACC").CopyTo(req, 10);
        Encoding.ASCII.GetBytes("NAME").CopyTo(req, 21);
        req[36] = 1;                                                    // IsModify
        for (int i = 0; i < 144; i++) req[40 + i] = (byte)(0x80 + i);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(40, 4), 7);  // Slot

        CPersonalShopHandler.SaveRequest parsed = CPersonalShopHandler.ParseSaveRequest(req);

        Assert(parsed.Account == "ACC", "0x7C/01: Account@10");
        Assert(parsed.Name == "NAME", "0x7C/01: Name@21");
        Assert(parsed.IsModify == 1, "0x7C/01: IsModify u8@36");
        Assert(parsed.Slot == 7, "0x7C/01: Slot i32@40（不是 u8@36）");
        Assert(parsed.ItemBlock.Length == 144, "0x7C/01: 槽块 144B");
        Assert(parsed.ItemBlock[0] == 7 && parsed.ItemBlock[1] == 0 && parsed.ItemBlock[4] == 0x84
               && parsed.ItemBlock[143] == unchecked((byte)(0x80 + 143)),
            "0x7C/01: 槽块自 [40] 起 144B（首 dword = Slot，[4] 起为物品字节）");
    }

    /// <summary>
    /// 0x7C/02（<c>sub_140060990</c>）：Account@10 · Name@21 · Slot u8@36；
    /// 回帧 32B：[10..20] 回显 / [24..27] 回显 / [28] 结果码 / [29] Slot 回显。
    /// </summary>
    private static void VerifyPersonalShopDeleteParseAndFrame()
    {
        var req = new byte[40];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x40 + i);
        req[36] = 9;

        CPersonalShopHandler.DeleteRequest parsed = CPersonalShopHandler.ParseDeleteRequest(req);
        Assert(parsed.Account == Encoding.ASCII.GetString(req, 10, 11), "0x7C/02: Account@10");
        Assert(parsed.Name == Encoding.ASCII.GetString(req, 21, 11), "0x7C/02: Name@21");
        Assert(parsed.Slot == 9, "0x7C/02: Slot u8@36");

        byte[] frame = CPersonalShopHandler.BuildDeleteFrame(req, 0);
        Assert(frame.Length == 32, "0x7C/02: 回帧定长 32B");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x02 && frame[8] == 0x7C,
            "0x7C/02: 头 38 / F9 / sub 02 / head 7C");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 32, "0x7C/02: [1..4] = 32");
        Assert(frame.AsSpan(10, 11).SequenceEqual(req.AsSpan(10, 11)), "0x7C/02: [10..20] = 请求 [10..20] 回显");
        Assert(frame.AsSpan(24, 4).SequenceEqual(req.AsSpan(32, 4)), "0x7C/02: [24..27] = 请求 [32..35] 回显");
        Assert(frame[28] == 0, "0x7C/02: [28] 结果码 0 = 成功");
        Assert(frame[29] == 9, "0x7C/02: [29] = 请求 [36]（Slot）");
        Assert(frame.AsSpan(21, 3).IndexOfAnyExcept((byte)0) < 0, "0x7C/02: [21..23] 原版未写 ⇒ 0");
        Assert(frame.AsSpan(30, 2).IndexOfAnyExcept((byte)0) < 0, "0x7C/02: [30..31] 原版未写 ⇒ 0");

        Assert(CPersonalShopHandler.BuildDeleteFrame(req, 1)[28] == 1, "0x7C/02: 结果码 1 = 无行/SELECT 失败");
        Assert(CPersonalShopHandler.BuildDeleteFrame(req, 2)[28] == 2, "0x7C/02: 结果码 2 = 槽未使用");
    }

    /// <summary>
    /// 0x7C/02 抹槽的逐字节形状（判据 = 2026-11-01 NativeAB <c>7c-02</c>/<c>7c-02b</c> 真库对拍：
    /// 原版把 144B 槽抹成「前 129 字节 0xFF + 末 12 字节 0x00」，中间 [129..131] 一个字节都不碰）。
    /// 旧实现整槽填 0xFF ⇒ 末 15 字节与原版不等，对拍当场红 ⇒ 这里同时钉住「不得整槽 0xFF」。
    /// </summary>
    private static void VerifyPersonalShopEraseShape()
    {
        const int slot = 3;
        const int slotSize = 144;
        var blob = new byte[2880];
        for (int i = 0; i < blob.Length; i++) blob[i] = (byte)(i * 7 + 1);   // 非 0xFF、非 0 的填充
        byte[] keep = blob.AsSpan(slot * slotSize + 129, 3).ToArray();
        byte[] before = (byte[])blob.Clone();

        CPersonalShopHandler.EraseSlot(blob, slot);

        Assert(blob.AsSpan(slot * slotSize, 129).IndexOfAnyExcept((byte)0xFF) < 0,
            "0x7C/02: 抹槽前 129 字节必须全 0xFF");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(slot * slotSize, 4)) == 0xFFFFFFFF,
            "0x7C/02: 首 dword 随之变成 -1（= 槽未使用）");
        Assert(blob.AsSpan(slot * slotSize + 129, 3).SequenceEqual(keep),
            "0x7C/02: [129..131] 三个字节原版不碰");
        Assert(blob.AsSpan(slot * slotSize + 132, 12).IndexOfAnyExcept((byte)0) < 0,
            "0x7C/02: 末 12 字节原版清 0");
        Assert(blob.AsSpan(slot * slotSize, slotSize).IndexOfAnyExcept((byte)0xFF) >= 0,
            "0x7C/02: 不得整槽填 0xFF（旧实现形状，真库 A/B 判出与原版不等）");
        bool outsideUntouched = true;
        for (int i = 0; i < blob.Length; i++)
            if (i < slot * slotSize || i >= (slot + 1) * slotSize) outsideUntouched &= blob[i] == before[i];
        Assert(outsideUntouched, "0x7C/02: 只能动被抹的那一个槽");
    }

    /// <summary>
    /// 0xE9/01（case 内联）：Name@10 · BlockIndex u8@21 · BlockName@22（18B）· CharacterIndex i64@40。
    /// </summary>
    private static void VerifyBlockChatInsertParse()
    {
        const long ci = 0x1122334455667788L;
        var req = new byte[48];
        Encoding.ASCII.GetBytes("BLOCKER01").CopyTo(req, 10);
        req[21] = 13;
        Encoding.ASCII.GetBytes("123456789012345678").CopyTo(req, 22);   // 18B 无 NUL
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(40, 8), ci);

        CBlockChatHandler.InsertRequest parsed = CBlockChatHandler.ParseInsertRequest(req);
        Assert(parsed.Name == "BLOCKER01", "0xE9/01: Name@10");
        Assert(parsed.BlockIndex == 13, "0xE9/01: BlockIndex u8@21");
        Assert(parsed.BlockName == "123456789012345678", "0xE9/01: BlockName@22 上限 18B");
        Assert(parsed.CharacterIndex == ci, "0xE9/01: CharacterIndex i64@40");
    }

    /// <summary>0xE9/02（case 内联）：BlockIndex u8@21 · CharacterIndex i64@24（不是 @40）。</summary>
    private static void VerifyBlockChatDeleteParse()
    {
        const long ci = 0x0102030405060708L;
        var req = new byte[32];
        req[21] = 77;
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(24, 8), ci);

        CBlockChatHandler.DeleteRequest parsed = CBlockChatHandler.ParseDeleteRequest(req);
        Assert(parsed.BlockIndex == 77, "0xE9/02: BlockIndex u8@21");
        Assert(parsed.CharacterIndex == ci, "0xE9/02: CharacterIndex i64@24");
    }

    /// <summary>现有读帧构建器回归：0xE9 28B+12n 与 0x7C 2968B 模板不得被本批改动破坏。</summary>
    private static void VerifyReadFrameBuildersIntact()
    {
        byte[] chat = CBlockChatHandler.BuildFrame(Array.Empty<byte[]>(), new byte[16]);
        Assert(chat.Length == 28, "0xE9/00: 空行回帧 28B");
        Assert(chat[0] == 0x38 && chat[5] == 0xF9 && chat[6] == 0x00 && chat[8] == 0xE9,
            "0xE9/00: 头 38 / F9 / sub 00 / head E9");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(chat.AsSpan(1, 4)) == 28 && chat[27] == 0,
            "0xE9/00: [1..4]=28 · 计数 [27]=0");

        byte[] shop = CPersonalShopHandler.BuildFrame(false, string.Empty, -1, null, new byte[56]);
        Assert(shop.Length == 2968, "0x7C/00: 无行回帧定长 2968B");
        Assert(shop[0] == 0x38 && shop[5] == 0xF9 && shop[8] == 0x7C && shop[36] == 0 && shop[82] == 0xFF,
            "0x7C/00: 头 38 / F9 / head 7C · 无行 [36]=0 · [82]=0xFF");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(shop.AsSpan(1, 4)) == 2968,
            "0x7C/00: [1..4]=2968");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchH self test failed: " + message);
        }
    }
}
