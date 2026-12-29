using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批J 台架：0xFE RestoreOffline 三支 + 序列号失败策略 + 死注册清理。
/// 证据：分发器 <c>sub_1400296E0</c> case 0xFE（ds_decomp offset 214101）与 <c>sub_140063C50</c>。
/// </summary>
internal static class SelfTestBatchJ
{
    public static void Run()
    {
        VerifyRestoreOfflineTimeoutFormula();
        VerifyRestoreOfflineKeysAndFrame();
        VerifySerialDbFailurePolicy();
        VerifyDispatcherRegistration();
    }

    /// <summary>
    /// 0xFE/01 过期秒数 = ((RestoreHour + RestoreDay*24)*60 + RestoreMinute)*60
    /// （伪码 <c>sub_140063C50</c> 首句 DATEADD 实参；ini 读取点 ds_all_functions.c:21282-21285，缺省 0）。
    /// </summary>
    private static void VerifyRestoreOfflineTimeoutFormula()
    {
        Assert(new DataServerOptions().RestoreOfflineTimeoutSeconds == 0,
            "0xFE/01: 三键缺省 0 ⇒ 0 秒");
        Assert(new DataServerOptions { RestoreDay = 1 }.RestoreOfflineTimeoutSeconds == 86400,
            "0xFE/01: RestoreDay=1 ⇒ 86400");
        Assert(new DataServerOptions { RestoreHour = 1, RestoreMinute = 30 }.RestoreOfflineTimeoutSeconds == 5400,
            "0xFE/01: Hour=1 Minute=30 ⇒ 5400");
        Assert(new DataServerOptions { RestoreDay = 2, RestoreHour = 3, RestoreMinute = 4 }.RestoreOfflineTimeoutSeconds == 183840,
            "0xFE/01: Day=2 Hour=3 Minute=4 ⇒ (3+48)*60+4=3064 分 ⇒ 183840 秒");

        // ini 实际读取（键名/节名逐字来自伪码）。
        string dir = Path.Combine(Path.GetTempPath(), "MuServer.DataServer.BatchJ", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string iniPath = Path.Combine(dir, "DataServer.ini");
        try
        {
            File.WriteAllText(iniPath,
                "[DataServerInfo]\r\nRestoreDay = 1\r\nRestoreHour = 2\r\nRestoreMinute = 3\r\n",
                Encoding.ASCII);
            DataServerOptions loaded = DataServerOptions.Load(iniPath);
            Assert(loaded.RestoreDay == 1 && loaded.RestoreHour == 2 && loaded.RestoreMinute == 3,
                "0xFE/01: DataServerOptions.Load 读取 RestoreDay/RestoreHour/RestoreMinute");
            Assert(loaded.RestoreOfflineTimeoutSeconds == (26 * 60 + 3) * 60,
                "0xFE/01: ini Day=1 Hour=2 Minute=3 ⇒ 93780 秒");

            File.WriteAllText(iniPath, "[DataServerInfo]\r\nDataServerPort = 55960\r\n", Encoding.ASCII);
            DataServerOptions absent = DataServerOptions.Load(iniPath);
            Assert(absent.RestoreDay == 0 && absent.RestoreHour == 0 && absent.RestoreMinute == 0
                   && absent.RestoreOfflineTimeoutSeconds == 0,
                "0xFE/01: ini 缺三键 ⇒ 0（原版缺省）");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// 0xFE 三支的精确键 + 回帧布局（12B 头 + 23B 行：Account[11] Name[11] Type[1]）+
    /// Status 列过滤语义（atoi(Status)==0 ⇒ 跳过）。
    /// </summary>
    private static void VerifyRestoreOfflineKeysAndFrame()
    {
        var upsert = new CLoginNotifyHandler(0xFE, 0x00, null!, null!, null!);
        var list = new CRestoreOfflineListHandler(null!, null!, null!);
        var delete = new CLoginNotifyHandler(0xFE, 0x02, null!, null!, null!);

        Assert(upsert.Head == 0xFE && upsert.SubHead is 0x00, "0xFE/00: upsert 精确键");
        Assert(list.Head == 0xFE && list.SubHead is 0x01, "0xFE/01: 列表下发的精确键（sub_140063C50）");
        Assert(delete.Head == 0xFE && delete.SubHead is 0x02, "0xFE/02: delete 精确键");

        Assert(CRestoreOfflineListHandler.IncludeRowForStatus(null), "0xFE/01: Status 列缺失 ⇒ 行保留");
        Assert(!CRestoreOfflineListHandler.IncludeRowForStatus(0), "0xFE/01: Status=0 ⇒ 行跳过（原版 atoi==0）");
        Assert(CRestoreOfflineListHandler.IncludeRowForStatus(1), "0xFE/01: Status=1 ⇒ 行保留");

        var rows = new List<CRestoreOfflineListHandler.RestoreRow>
        {
            new("acct01", "name01", 1),
            new("ABCDEFGHIJKLMNOP", "name02", 0xFF),
        };
        byte[] frame = CRestoreOfflineListHandler.BuildFrame(rows, 0, rows.Count);

        Assert(frame.Length == 12 + 23 * 2, "0xFE/01: 帧长 = 12 + 23×N");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x01 && frame[8] == 0xFE,
            "0xFE/01: 头 38 / F9 / sub 01 / head FE（原版 DWORD 0x00FE0001）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == frame.Length,
            "0xFE/01: [1..4] = 总长");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(10, 2)) == 2,
            "0xFE/01: [10..11] = 行数 u16");
        Assert(Encoding.ASCII.GetString(frame, 12, 6) == "acct01" && frame[18] == 0,
            "0xFE/01: 行 0 Account[0..10]，短值 NUL 补齐");
        Assert(Encoding.ASCII.GetString(frame, 23, 6) == "name01" && frame[29] == 0,
            "0xFE/01: 行 0 Name[11..21]");
        Assert(frame[34] == 1, "0xFE/01: 行 0 Type@[22]");
        Assert(Encoding.ASCII.GetString(frame, 35, 10) == "ABCDEFGHIJ" && frame[45] == 0,
            "0xFE/01: Account 超长按 strncpy_s 截 10 字符 + NUL");
        Assert(frame[46] == (byte)'n' && frame[57] == 0xFF,
            "0xFE/01: 行 1 起点 12+23=35，Type 0xFF（Type 列缺失时的原版 -1）");
    }

    /// <summary>
    /// 序列号失败策略（审计 P3-5 选项 b）：DB 异常 ⇒ 回 80B 拦截帧 [78]=1；
    /// serial==0 不拦截（原版回 0，只 WARN）。
    /// </summary>
    private static void VerifySerialDbFailurePolicy()
    {
        Assert(CItemSerialHandler.ShouldBlockOnDbFailure(new InvalidOperationException("db down")),
            "0x07: DB 异常 ⇒ 拦截");
        Assert(!CItemSerialHandler.ShouldBlockOnDbFailure(null),
            "0x07: 无异常 ⇒ 不拦截（serial==0 走原版回 0）");

        byte[] req = new byte[CItemSerialHandler.FrameSize];
        req[36] = 0x34;
        req[37] = 0x12;

        byte[] blocked = CItemSerialHandler.BuildFrame(req, 0, blocked: true);
        Assert(blocked.Length == 80, "0x07: 拦截帧定长 80B");
        Assert(blocked[0] == 0x38 && blocked[5] == 0xF9 && blocked[6] == 0x00 && blocked[8] == 0x07,
            "0x07: 拦截帧头 38 / F9 / sub 00 / head 07");
        Assert(blocked[78] == 1, "0x07: 拦截帧 [78]=1（GS 不建物品）");
        Assert(blocked[40] == 0x34 && blocked[41] == 0x12, "0x07: 拦截帧 [40..41] = Index（原版同址）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(blocked.AsSpan(36, 4)) == 0,
            "0x07: 拦截帧不写 serial（[36..39]=0）");

        byte[] normal = CItemSerialHandler.BuildFrame(req, 0x01020304, blocked: false);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(normal.AsSpan(36, 4)) == 0x01020304 && normal[78] == 0,
            "0x07: 正常帧 serial@[36..39] 且 [78]=0");
    }

    /// <summary>
    /// 真实注册表：0xFE 三支精确键 + head 级兜底共存；0x13/0x13 死注册已删，0x0F/0x13 仍由
    /// CCashShopMultiPointHandler 承担。
    /// </summary>
    private static void VerifyDispatcherRegistration()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MuServer.DataServer.BatchJ", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        ServerLog? log = null;
        DataServerHost? host = null;
        try
        {
            log = new ServerLog(dir);
            var options = new DataServerOptions { CaptureOnly = true, UseControlIp = false };
            host = CreateHostQuietly(options, log);

            Assert(host.IsHandlerRegistered(0xFE, 0x00), "注册表: 0xFE/00 在位（RestoreOffline upsert）");
            Assert(host.IsHandlerRegistered(0xFE, 0x01), "注册表: 0xFE/01 在位（RestoreOffline 列表）");
            Assert(host.IsHandlerRegistered(0xFE, 0x02), "注册表: 0xFE/02 在位（RestoreOffline delete）");
            Assert(host.IsHandlerRegistered(0xFE, null), "注册表: 0xFE head 级 CGenericStubHandler 兜底保留");

            Assert(host.IsHandlerRegistered(0x0F, 0x13), "注册表: 0x0F/13 仍在位");
            Assert(!host.IsHandlerRegistered(0x13, 0x13), "注册表: 0x13/13 死注册已移除");
            Assert(!host.IsHandlerRegistered(0x13, null), "注册表: 0x13 head 级不存在（原版无 head 0x13）");
            Assert(host.DispatcherConflictCount == 0, "注册表: conflicts=0");

            var multi = new CCashShopMultiPointHandler(null!, null!, null!);
            Assert(multi.Head == 0x0F && multi.SubHead is 0x13,
                "0x0F/13 由 CCashShopMultiPointHandler 承担");
        }
        finally
        {
            if (host is not null) host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            log?.Dispose();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// DataServerHost 构造会逐条 echo "[Dispatcher] registered ..."（约 500 行），台架期间静音，
    /// 避免把 --self-test 的输出冲掉；构造完成后立即恢复。
    /// </summary>
    private static DataServerHost CreateHostQuietly(DataServerOptions options, ServerLog log)
    {
        TextWriter original = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            return new DataServerHost(options, log);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchJ self test failed: " + message);
        }
    }
}
