using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批E 台架：0x05/0x30 仓库写支。
/// 钉住 <see cref="WarehouseHandler.ParseSaveRequest"/> 的逐项偏移，以及 0x05 三个 sub
/// （00 读 / 30 写 / 40 罚金）的精确注册键 —— head 级通配已撤除。
/// </summary>
internal static class SelfTestBatchE
{
    public static void Run()
    {
        VerifyWarehouseSaveRequestOffsets();
        VerifyWarehouseSubHeads();
    }

    private static void VerifyWarehouseSaveRequestOffsets()
    {
        byte[] req = new byte[6048];
        Array.Fill(req, (byte)0xEE);
        req[22] = 0xAA;                                    // 不得进入 Items
        req[23] = 0x11;                                    // Items 首字节
        req[6022] = 0x22;                                  // Items 末字节
        req[6023] = 0xBB;                                  // 6023 是空洞，不得进入 Items
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(6024, 4), 123456789);   // Money
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(6028, 4), 0x12345678);  // pw
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(6032, 4), 7);           // Number
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(6040, 8), 0x1122334455667788L); // AccountIndex

        WarehouseHandler.SaveRequest parsed = WarehouseHandler.ParseSaveRequest(req);

        Assert(parsed.Items.Length == 6000, "0x05/30: Items = 6000B");
        Assert(parsed.Items[0] == 0x11, "0x05/30: Items 首字节 = req[23]");
        Assert(parsed.Items[1] == 0xEE, "0x05/30: Items 第 2 字节 = req[24]（起点恰为 23）");
        Assert(parsed.Items[5998] == 0xEE, "0x05/30: Items 倒数第 2 字节 = req[6021]");
        Assert(parsed.Items[5999] == 0x22, "0x05/30: Items 末字节 = req[6022]");
        Assert(Array.IndexOf(parsed.Items, (byte)0xAA) < 0 && Array.IndexOf(parsed.Items, (byte)0xBB) < 0,
            "0x05/30: req[22] 与 req[6023] 不进 Items");
        Assert(parsed.Money == 123456789, "0x05/30: Money i32@6024");
        Assert(parsed.Pw == 0x12345678, "0x05/30: pw i32@6028");
        Assert(parsed.Number == 7, "0x05/30: Number i32@6032");
        Assert(parsed.AccountIndex == 0x1122334455667788L, "0x05/30: AccountIndex i64@6040");

        // 纯函数：Items 必须是拷贝，解析后改请求不得回写。
        req[23] = 0x99;
        Assert(parsed.Items[0] == 0x11, "0x05/30: Items 为拷贝（解析后改 req 不影响结果）");
    }

    private static void VerifyWarehouseSubHeads()
    {
        IDataHandler read = new WarehouseHandler(0x00, null!, null!, null!);
        IDataHandler save = new WarehouseHandler(0x30, null!, null!, null!);
        IDataHandler penalty = new WarehouseHandler(0x40, null!, null!, null!);

        Assert(read.Head == 0x05, "0x05/00: Head = 0x05");
        Assert(read.SubHead is 0x00, "0x05/00: SubHead = 0x00（精确键，不再是 null 通配）");
        Assert(save.Head == 0x05, "0x05/30: Head = 0x05");
        Assert(save.SubHead is 0x30, "0x05/30: SubHead = 0x30（写支已注册精确键）");
        Assert(penalty.Head == 0x05, "0x05/40: Head = 0x05");
        Assert(penalty.SubHead is 0x40, "0x05/40: SubHead = 0x40（罚金支保留精确键）");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchE self test failed: " + message);
        }
    }
}
