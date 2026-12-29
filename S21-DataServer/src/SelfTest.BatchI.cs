using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批I 台架：0x1A LuckyCoin + 0xEC EventEntryLimit。
/// 钉住两族精确 sub 注册键、0x1A/00·01·02 回帧逐字节布局、
/// 0x1A/30·31 与 0xEC/01 的纯解析偏移（伪码锚：sub_140056580 / sub_1400296E0 / sub_140045170 / sub_140045650）。
/// </summary>
internal static class SelfTestBatchI
{
    public static void Run()
    {
        VerifyLuckyCoinSubHeads();
        VerifyLuckyCoinReadFrames();
        VerifyLuckyCoinWriteRequest();
        VerifyEventEntryLimitSubHeads();
        VerifyEventEntryLimitReadFrame();
        VerifyEventEntryLimitSaveRequest();
    }

    private static void VerifyLuckyCoinSubHeads()
    {
        byte[] subs = { 0x00, 0x01, 0x02, 0x30, 0x31 };
        foreach (byte sub in subs)
        {
            IDataHandler h = new CLuckyCoinHandler(sub, null!, null!, null!);
            Assert(h.Head == 0x1A, $"0x1A/{sub:X2}: Head = 0x1A");
            Assert(h.SubHead is not null && h.SubHead.Value == sub,
                $"0x1A/{sub:X2}: SubHead = 0x{sub:X2}（精确键，不再 head 通配）");
        }
    }

    private static void VerifyLuckyCoinReadFrames()
    {
        byte[] req = new byte[64];
        Array.Fill(req, (byte)0xEE);
        req[10] = 0x11; req[11] = 0x22;                       // [10..11] 回显
        for (int i = 0; i < 7; i++) req[12 + i] = (byte)(0x30 + i);   // [12..18]
        for (int i = 0; i < 4; i++) req[19 + i] = (byte)(0x40 + i);   // [19..22]
        req[23] = 0x99;                                        // 窗口空洞：不得回显
        for (int i = 0; i < 8; i++) req[24 + i] = (byte)(0x50 + i);   // [24..31]

        // ---- 0x1A/00：40B；[32] 仅 INSERT 失败标志；[36..39] 币值 ----
        byte[] f00 = CLuckyCoinHandler.BuildReadFrame(0x00, req, 777, found: true);
        Assert(f00.Length == 40, "0x1A/00: 帧长 40（非旧实现的 56）");
        AssertDevsHeader(f00, 0x1A, 0x00);
        AssertEcho(req, f00);
        Assert(f00[32] == 0 && f00[36] == 0x09 && f00[37] == 0x03 && f00[38] == 0 && f00[39] == 0,
            "0x1A/00: [32]=0（正常）· [36..39]=777 LE");

        byte[] f00Err = CLuckyCoinHandler.BuildReadFrame(0x00, req, 0, found: false, insertFailed: true);
        Assert(f00Err[32] == 1, "0x1A/00: INSERT 失败 ⇒ [32]=1");
        Assert(f00Err[36] == 0, "0x1A/00: INSERT 失败时币值 0");

        // ---- 0x1A/01：40B；[32]=无行标志；[33]=req[32]；[36..39] 币值 ----
        req[32] = 0x61;
        byte[] f01 = CLuckyCoinHandler.BuildReadFrame(0x01, req, 123456, found: true);
        Assert(f01.Length == 40, "0x1A/01: 帧长 40");
        AssertDevsHeader(f01, 0x1A, 0x01);
        AssertEcho(req, f01);
        Assert(f01[32] == 0, "0x1A/01: 有行 ⇒ [32]=0");
        Assert(f01[33] == 0x61, "0x1A/01: [33]=req[32]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f01.AsSpan(36, 4)) == 123456, "0x1A/01: [36..39] 币值");

        byte[] f01No = CLuckyCoinHandler.BuildReadFrame(0x01, req, 0, found: false);
        Assert(f01No[32] == 1, "0x1A/01: 无行 ⇒ [32]=1");
        Assert(f01No[33] == 0x61, "0x1A/01: 无行仍回显 req[32] 到 [33]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f01No.AsSpan(36, 4)) == 0, "0x1A/01: 无行币值 0");

        // ---- 0x1A/02：48B；[32]=无行标志；[36..39]=req[32..35]；[40..43] 币值 ----
        req[32] = 0x61; req[33] = 0x62; req[34] = 0x63; req[35] = 0x64;
        byte[] f02 = CLuckyCoinHandler.BuildReadFrame(0x02, req, 555, found: true);
        Assert(f02.Length == 48, "0x1A/02: 帧长 48");
        AssertDevsHeader(f02, 0x1A, 0x02);
        AssertEcho(req, f02);
        Assert(f02[32] == 0, "0x1A/02: 有行 ⇒ [32]=0");
        Assert(f02[36] == 0x61 && f02[37] == 0x62 && f02[38] == 0x63 && f02[39] == 0x64,
            "0x1A/02: [36..39]=req[32..35] 回带");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f02.AsSpan(40, 4)) == 555, "0x1A/02: [40..43] 币值");

        byte[] f02No = CLuckyCoinHandler.BuildReadFrame(0x02, req, 555, found: false);
        Assert(f02No[32] == 1, "0x1A/02: 无行 ⇒ [32]=1");
        Assert(f02No[36] == 0x61 && f02No[39] == 0x64, "0x1A/02: 无行仍回带 req[32..35]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f02No.AsSpan(40, 4)) == 0, "0x1A/02: 无行币值 0");
    }

    private static void VerifyLuckyCoinWriteRequest()
    {
        byte[] req = new byte[64];
        Array.Fill(req, (byte)0xEE);
        Encoding.ASCII.GetBytes("ACC12345678").CopyTo(req.AsSpan(12));   // 11B @12..22
        req[23] = 0xEE;                                                   // 不在账号窗口
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(24, 4), 0x12345678);

        var parsed = CLuckyCoinHandler.ParseWriteRequest(req);
        Assert(parsed.AccountId == "ACC12345678", "0x1A/30·31: AccountID ASCII 11B@12（req[22] 末字符，req[23] 不进）");
        Assert(parsed.Amount == 0x12345678, "0x1A/30·31: Amount i32@24");

        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(24, 4), -5);
        Assert(CLuckyCoinHandler.ParseWriteRequest(req).Amount == -5, "0x1A/30·31: Amount 按有符号 i32 解析");

        // 数值支（反汇编锚：0x30 加币封顶 / 0x31 扣币下溢 0）。
        Assert(CLuckyCoinHandler.ComputeNext(0x30, 100, 5) == 105, "0x1A/30: current+req");
        Assert(CLuckyCoinHandler.ComputeNext(0x30, int.MaxValue - 1, 5) == int.MaxValue,
            "0x1A/30: 超过 int.Max 钳到 int.Max");
        Assert(CLuckyCoinHandler.ComputeNext(0x31, 100, 5) == 95, "0x1A/31: current-req");
        Assert(CLuckyCoinHandler.ComputeNext(0x31, 100, 101) == 0, "0x1A/31: req>current ⇒ 0");
    }

    private static void VerifyEventEntryLimitSubHeads()
    {
        IDataHandler read = new CEventEntryLimitHandler(0x00, null!, null!, null!);
        IDataHandler save = new CEventEntryLimitHandler(0x01, null!, null!, null!);

        Assert(read.Head == 0xEC && read.SubHead is 0x00, "0xEC/00: 精确键 0xEC/00");
        Assert(save.Head == 0xEC && save.SubHead is 0x01, "0xEC/01: 精确键 0xEC/01（写支）");
        Assert(read.SubHead is not null && save.SubHead is not null, "0xEC: 不再有 head 级通配");
    }

    private static void VerifyEventEntryLimitReadFrame()
    {
        byte[] req = new byte[40];
        Array.Fill(req, (byte)0xEE);
        req[10] = 0x77; req[11] = 0x88;                       // 原版未赋值 ⇒ 回帧应为 0
        req[12] = 0x11; req[13] = 0x22; req[14] = 0x33; req[15] = 0x44;
        byte[] entries = { 1, 2, 3, 4, 5, 6, 7, 8 };

        byte[] frame = CEventEntryLimitHandler.BuildReadFrame(req, entries, found: true);
        Assert(frame.Length == 28, "0xEC/00: 帧长 28");
        AssertDevsHeader(frame, 0xEC, 0x00);
        Assert(frame[10] == 0 && frame[11] == 0, "0xEC/00: [10..11] 原版未赋值 ⇒ 0");
        Assert(frame[12] == 0x11 && frame[13] == 0x22 && frame[14] == 0x33 && frame[15] == 0x44,
            "0xEC/00: [12..15]=req[12..15] 回显");
        Assert(frame[16] == 1, "0xEC/00: 有行 ⇒ [16]=1（旧实现写反在 [10]）");
        for (int i = 0; i < 8; i++)
            Assert(frame[17 + i] == (byte)(i + 1), $"0xEC/00: 第 {i} 列 @[{17 + i}]");
        Assert(frame[25] == 0 && frame[26] == 0 && frame[27] == 0, "0xEC/00: [25..27] 尾部 0");

        byte[] noRow = CEventEntryLimitHandler.BuildReadFrame(req, Enumerable.Repeat((byte)0xFF, 8).ToArray(), found: false);
        Assert(noRow[16] == 0, "0xEC/00: 无行 ⇒ [16]=0");
        for (int i = 0; i < 8; i++)
            Assert(noRow[17 + i] == 0xFF, "0xEC/00: 无行八列默认 0xFF");
    }

    private static void VerifyEventEntryLimitSaveRequest()
    {
        byte[] req = new byte[64];
        Array.Fill(req, (byte)0xEE);
        Encoding.ASCII.GetBytes("Name1234567").CopyTo(req.AsSpan(16));   // Name 11B @16..26
        req[27] = 5;                                                       // EventType
        req[28] = 200;                                                     // Count（无符号字节）
        req[29] = 0xEE; req[30] = 0xEE; req[31] = 0xEE;                    // 空洞
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(32, 8), 0x1122334455667788L);

        var parsed = CEventEntryLimitHandler.ParseSaveRequest(req);
        Assert(parsed.Name == "Name1234567", "0xEC/01: Name ASCII 11B@16（req[26] 末字符）");
        Assert(parsed.EventType == 5, "0xEC/01: EventType u8@27");
        Assert(parsed.Count == 200, "0xEC/01: Count u8@28");
        Assert(parsed.CharacterIndex == 0x1122334455667788L, "0xEC/01: CharacterIndex i64@32");

        // EventType 8..255 都会走原版 default（只记日志，不 UPDATE）。
        req[27] = 8;
        Assert(CEventEntryLimitHandler.ParseSaveRequest(req).EventType == 8,
            "0xEC/01: EventType=8 解析保留（写支按未知类型处理）");
    }

    private static void AssertEcho(ReadOnlySpan<byte> req, ReadOnlySpan<byte> frame)
    {
        Assert(frame[10] == req[10] && frame[11] == req[11], "0x1A: [10..11] 回显");
        for (int i = 12; i <= 18; i++) Assert(frame[i] == req[i], $"0x1A: [{i}] 回显");
        for (int i = 19; i <= 22; i++) Assert(frame[i] == req[i], $"0x1A: [{i}] 回显");
        Assert(frame[23] == 0, "0x1A: [23] 原版未赋值 ⇒ 0（req[23] 不回显）");
        for (int i = 24; i <= 31; i++) Assert(frame[i] == req[i], $"0x1A: [{i}] 回显");
    }

    private static void AssertDevsHeader(ReadOnlySpan<byte> frame, byte head, byte sub)
    {
        Assert(frame[0] == 0x38, $"{head:X2}/{sub:X2}: [0]=0x38");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4)) == frame.Length,
            $"{head:X2}/{sub:X2}: [1..4]=帧长 {frame.Length}");
        Assert(frame[5] == 0xF9, $"{head:X2}/{sub:X2}: [5]=0xF9");
        Assert(frame[6] == sub, $"{head:X2}/{sub:X2}: [6]=sub");
        Assert(frame[7] == 0, $"{head:X2}/{sub:X2}: [7]=0");
        Assert(frame[8] == head, $"{head:X2}/{sub:X2}: [8]=head");
        Assert(frame[9] == 0, $"{head:X2}/{sub:X2}: [9]=0");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchI self test failed: " + message);
        }
    }
}
