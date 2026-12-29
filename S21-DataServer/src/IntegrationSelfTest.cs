using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>
/// End-to-end test with a fake GameServer: registration is parsed into the
/// server table; a stream of unknown heads is captured, hex-logged and
/// counted by the census; status.json reflects the live state.
///
/// <para><b>2026-10-25（P2-4）新增 DEVS 推送路径覆盖</b>：第 1 步的注册帧是 legacy
/// <c>C1 3A 00</c>（<see cref="DataProtocol.TryParseRegistration"/> 的 58B echo 支），
/// 走不到 <see cref="RegistrationHandler"/> 的 DEVS 支 —— 于是「16B ACK + 0xF2/0xF3/0x90 三连推送」
/// 这条真正的生产路径在台架上是**盲区**。本文件第 4 步补一条 0x38 DEVS 注册，
/// 不连真库（<see cref="NullDbConnectionFactory"/>，由 host 的 <c>CaptureOnly=true</c> 选入）、
/// 不连真网（127.0.0.1 回环），断言 ACK 先发 16B、随后三帧按原版顺序到达且帧头自洽。</para>
/// </summary>
internal static class IntegrationSelfTest
{
    public static async Task RunAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.DataServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var options = new DataServerOptions
        {
            ListenPort = 0,
            UseControlIp = false,
            CaptureOnly = true,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new DataServerHost(options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        Assert(host.BoundPort > 0, "host bound a port");

        // 0. 注册表自洽：不得有被静默覆盖的键（2026-09-12 曾有两处：0x09/-- 与 0xE7/--）
        Assert(host.DispatcherConflictCount == 0, "dispatcher registration table is conflict-free");
        foreach ((byte head, byte sub) in new (byte, byte)[] { (0x12, 0x31), (0x12, 0x34), (0x17, 0x33), (0x18, 0x07) })
            Assert(host.IsHandlerRegistered(head, sub), $"native request {head:X2}/{sub:X2} has an exact handler");
        Assert(host.IsHandlerRegistered(0xFF, null),
            "0xFF head 计数桩在位（GAP-2：原版 case 0xFF 的 qword_1401B6550 只剩这一个可观测面）");
        Assert(host.IsHandlerRegistered(0x09, null), "0x09 head 级仍在（CPetItem）");
        // 0xE7 自 2026-09-14 起改为精确 sub 注册（head 级占位 CChaosCastleSurvival 撤下，
        // 现由 CBattleCore 00/01 · CEventInventory 02 · CBattleCoreE7 03..07 · E7Broadcast 08 分担）。
        // 护栏两半都要钉：九个 sub 一个不能少，且 head 级必须**不在**——
        // head 级一旦回来就会静默吞掉全部精确 sub，正是 2026-09-12 那次覆盖事故的复发形态。
        Assert(!host.IsHandlerRegistered(0xE7, null), "0xE7 head 级占位不得回来（会静默吞掉精确 sub）");
        for (byte sub = 0; sub <= 0x08; sub++)
            Assert(host.IsHandlerRegistered(0xE7, sub), $"0xE7 精确 sub 0x{sub:X2} 在位");
        Assert(host.IsHandlerRegistered(0x80, 0x00) && host.IsHandlerRegistered(0x80, 0x1C),
            "攻城战族 25 个 sub 精确注册在位");
        Assert(host.IsHandlerRegistered(0x30, null), "角色存档在位");
        Assert(host.IsHandlerRegistered(0xFD, 0x59) && host.IsHandlerRegistered(0xFD, 0x60),
            "QuestWindows 读侧(0x59) + 写侧 UPSERT(0x60) 均在位");

        using var gameServer = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await gameServer.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
        NetworkStream stream = gameServer.GetStream();

        // 1. Registration lands in the server table.
        byte[] registration = new byte[0x3A];
        registration[0] = 0xC1;
        registration[1] = 0x3A;
        registration[2] = 0x00;
        registration[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(registration.AsSpan(4, 2), 55901);
        DataProtocol.WriteFixedString(registration.AsSpan(6, 50), "GameServer");
        BinaryPrimitives.WriteUInt16LittleEndian(registration.AsSpan(0x38, 2), 20);
        await stream.WriteAsync(registration, cancellation.Token).ConfigureAwait(false);
        await WaitUntilAsync(() => host.ServerCount == 1, "registration stored", cancellation.Token).ConfigureAwait(false);
        Assert(host.ServerCount == 1, "registration stored");

        // 2. A burst of mixed heads (including a coalesced write and a
        //    split frame) is fully captured by the census.
        byte[] head0E = new byte[32];
        head0E[0] = 0xC1;
        head0E[1] = 32;
        head0E[2] = 0x0E;
        head0E[3] = 0x00;
        byte[] head05 = new byte[12];
        head05[0] = 0xC1;
        head05[1] = 12;
        head05[2] = 0x05;
        head05[3] = 0x30;
        byte[] longFrame = new byte[0x120 + 3];
        longFrame[0] = 0xC2;
        longFrame[1] = 0x01;
        longFrame[2] = 0x23;
        longFrame[3] = 0xF9;
        longFrame[4] = 0x02;

        byte[] coalesced = new byte[head0E.Length + head05.Length];
        head0E.CopyTo(coalesced, 0);
        head05.CopyTo(coalesced, head0E.Length);
        await stream.WriteAsync(coalesced, cancellation.Token).ConfigureAwait(false);
        await stream.WriteAsync(longFrame.AsMemory(0, 100), cancellation.Token).ConfigureAwait(false);
        await stream.WriteAsync(longFrame.AsMemory(100), cancellation.Token).ConfigureAwait(false);
        await WaitUntilAsync(() => host.Census.TotalPackets >= 4, "all four frames dispatched", cancellation.Token).ConfigureAwait(false);

        Assert(host.Census.TotalPackets == 4, "census captured all frames (incl. registration)");
        IReadOnlyDictionary<string, long> snapshot = host.Census.Snapshot();
        Assert(snapshot.ContainsKey("0x00/0x01"), "census registration head (sub = id byte)");
        Assert(snapshot.ContainsKey("0x0E/0x00"), "census head 0x0E");
        Assert(snapshot.ContainsKey("0x05/0x30"), "census head 0x05 sub 0x30");
        Assert(snapshot.ContainsKey("0xF9/0x02"), "census long C2 frame head at offset 3");

        // 2b. GAP-2 活派发：head 0xFF 的 sub∈{FE,FF} 计数、其余 sub 静默、两者都不回帧。
        //     只判"计数涨"，不断言"没收到回帧"（GS 侧流里可能还有前面步骤的载荷）。
        long counterBaseline = host.UnknownHeadCounter;
        byte[] unknownHead = new byte[12];
        unknownHead[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(unknownHead.AsSpan(1, 4), unknownHead.Length);
        unknownHead[5] = 0xF9;
        unknownHead[6] = 0xFE;
        unknownHead[8] = 0xFF;
        await stream.WriteAsync(unknownHead, cancellation.Token).ConfigureAwait(false);
        await WaitUntilAsync(() => host.UnknownHeadCounter > counterBaseline, "0xFF/FE reached the counter stub", cancellation.Token).ConfigureAwait(false);
        Assert(host.UnknownHeadCounter - counterBaseline == 1, "0xFF/FE increments the native counter exactly once");
        unknownHead[6] = 0x01;
        await stream.WriteAsync(unknownHead, cancellation.Token).ConfigureAwait(false);
        await WaitUntilAsync(() => host.Census.TotalPackets >= 6, "0xFF/01 dispatched", cancellation.Token).ConfigureAwait(false);
        Assert(host.UnknownHeadCounter - counterBaseline == 1,
            "0xFF/01 is dispatched but not counted (native returns 1 without incrementing)");

        // 3. status.json is live.
        string statusPath = Path.Combine(AppContext.BaseDirectory, "runtime", "status.json");
        await WaitUntilAsync(() => StatusMatches(statusPath, host.BoundPort),
            "live status belongs to this host", cancellation.Token).ConfigureAwait(false);

        // 4. DEVS 注册支（生产路径）的推送序列覆盖（P2-4，2026-10-25）。
        int devsPushFrames = await AssertDevsPushPathAsync(host, log, logDirectory, cancellation.Token).ConfigureAwait(false);

        gameServer.Close();
        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine($"devs-push-coverage={devsPushFrames} frames " +
                          "(ACK 16B + 0xF2/00 112B + 0xF3/00 32B + 0x90/02 40B) — " +
                          "RegistrationHandler DEVS 支已覆盖（0x05/01 与 0xF8/3A 属别的请求链，见 P2-1 取证）");
        Console.WriteLine(
            "INTEGRATION-TEST PASSED: registration table (conflict-free), coalesced/split frame " +
            "capture, per-head census accounting, live status contract.");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string description, CancellationToken ct)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            ct.ThrowIfCancellationRequested();
            Assert(elapsed.Elapsed < TimeSpan.FromSeconds(5), "timed out waiting for " + description);
            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }

    private static bool StatusMatches(string path, int port)
    {
        try
        {
            using var status = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root = status.RootElement;
            return root.GetProperty("pid").GetInt32() == Environment.ProcessId
                && root.GetProperty("port").GetInt32() == port
                && root.GetProperty("state").GetString() == "running"
                && root.GetProperty("captureOnly").GetBoolean();
        }
        catch (IOException) { return false; }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>
    /// P2-4（2026-10-25）：走真实生产支的 DEVS 注册推送断言。
    ///
    /// <para><b>做法</b>：第二条 GS 连接（127.0.0.1 回环，不连真网）发一条 ≥68B / <c>[0]=0x38</c> /
    /// name 用 GBK / <c>[64..65]=ServerCode</c> 的注册帧 → 经 host 的分发器进入
    /// <see cref="RegistrationHandler"/> 的 DEVS 支 → 从 GS 侧读出 200B 逐帧断言。
    /// DB 侧由 host 的 <c>CaptureOnly=true</c> 选中的 <see cref="NullDbConnectionFactory"/> 承担
    /// （<c>Create()</c> 抛异常 → 三帧各自 catch 回退到原版 fresh-init 值），所以本用例**不连真库**。</para>
    ///
    /// <para><b>断言</b>：ACK 是**先发的 16B**（[10]=1、[12..15]=ItemCount）；随后顺序恰为
    /// 0xF2/0x00(112B) → 0xF3/0x00(32B) → 0x90/0x02(40B)；每帧 [0]=0x38、[1..4]=len、[5]=0xF9、[8]=head。
    /// 另用 <see cref="RegistrationPushFrames.BuildPushSequenceAsync"/> 断言「生产支写的就是这个 List」。</para>
    ///
    /// <returns>实际断言的帧数（1 个 ACK + 3 个推送 = 4）。</returns>
    /// </summary>
    private static async Task<int> AssertDevsPushPathAsync(DataServerHost host, ServerLog log,
                                                           string logDirectory, CancellationToken cancellationToken)
    {
        // (a) 序列本身：生产支与台架共用的唯一真源，断言形状与顺序。
        var absentSchedule = new BattlePassSchedule(Path.Combine(logDirectory, "absent-BattlePass.xml"));
        (List<byte[]> sequence, BattlePassState battlePass) = await RegistrationPushFrames
            .BuildPushSequenceAsync(new NullDbConnectionFactory(), log, absentSchedule, cancellationToken)
            .ConfigureAwait(false);
        Assert(sequence.Count == 3, $"推送序列应为 3 帧（0xF2/0xF3/0x90），实为 {sequence.Count}");
        AssertFrameShape(sequence[0], 112, 0xF2, 0x00, "序列[0] 0xF2/00 MonsterSoulConverter");
        AssertFrameShape(sequence[1], 32, 0xF3, 0x00, "序列[1] 0xF3/00 ImperialGuardianRenewal");
        AssertFrameShape(sequence[2], 40, 0x90, 0x02, "序列[2] 0x90/02 BattlePass（注册场景事件号=0）");
        Assert(battlePass.EventNumber == 0, $"注册场景 BattlePass 事件号应为 0，实为 {battlePass.EventNumber}");

        // (b) 真线上顺序：第二条 GS 连接 → DEVS 注册 → 读回 200B。
        using var devsGs = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await devsGs.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellationToken).ConfigureAwait(false);
        NetworkStream devsStream = devsGs.GetStream();

        // ≥68B、[0]=0x38、name@[14..64) 用 GBK、[64..65]=ServerCode —— 与原版 sub_14001F010 的读取位一致。
        byte[] devsRegistration = BuildDevsRegistration(55902, "神罚二区", 20, 0);
        Assert(devsRegistration.Length >= 68 && devsRegistration[0] == 0x38, "DEVS 注册帧形状自洽(≥68B/0x38)");
        await devsStream.WriteAsync(devsRegistration, cancellationToken).ConfigureAwait(false);

        int expected = 16 + 112 + 32 + 40;   // ACK + 三连推送，长度全部是原版定值
        byte[] wire = await ReadExactlyAsync(devsStream, expected, cancellationToken).ConfigureAwait(false);
        Assert(host.ServerCount == 2, $"DEVS 注册应进入在线表（第二条连接 ⇒ 2），实为 {host.ServerCount}");

        int offset = 0;
        byte[] ack = TakeFrame(wire, ref offset, 16, 0x00, 0x00, "ACK（必须先发）");
        Assert(ack[10] == 1, $"ACK [10] 应为 1（原版 v21=1），实为 0x{ack[10]:X2}");
        int itemCount = BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(12, 4));
        Assert(itemCount == 0, $"ACK [12..15]=ItemCount；CaptureOnly/NullDb 下原版 fresh-init 值应为 0，实为 {itemCount}");

        TakeFrame(wire, ref offset, 112, 0xF2, 0x00, "0xF2/00 MonsterSoulConverter 周任务");
        TakeFrame(wire, ref offset, 32, 0xF3, 0x00, "0xF3/00 ImperialGuardianRenewal 周信息");
        TakeFrame(wire, ref offset, 40, 0x90, 0x02, "0x90/02 BattlePass 状态");
        Assert(offset == wire.Length, $"帧序列总长应为 {wire.Length}，实际消耗 {offset}");

        return 4;   // ACK + 0xF2 + 0xF3 + 0x90
    }

    /// <summary>构造 DEVS 注册帧（68B）：[12..13]=Port、[14..63]=Name(GBK,≤50B)、[64..65]=ServerCode、[66..67]=Extra。</summary>
    private static byte[] BuildDevsRegistration(ushort port, string name, ushort serverCode, ushort extra)
    {
        var frame = new byte[68];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = 0xF9; frame[6] = 0x00; frame[8] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(12, 2), port);
        DataProtocol.WriteFixedString(frame.AsSpan(14, DataProtocol.ServerNameLength), name);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(64, 2), serverCode);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(66, 2), extra);
        return frame;
    }

    /// <summary>从 wire 缓冲切出下一帧并按 DEVS 帧模型（[0]=0x38 [1..4]=len [5]=0xF9 [6]=sub [8]=head）断言。</summary>
    private static byte[] TakeFrame(byte[] wire, ref int offset, int expectedLength, byte expectedHead, byte expectedSub,
                                    string label)
    {
        Assert(offset + expectedLength <= wire.Length, $"{label}: 缓冲不足（offset={offset} 需 {expectedLength}B）");
        var frame = new byte[expectedLength];
        Array.Copy(wire, offset, frame, 0, expectedLength);
        offset += expectedLength;
        AssertFrameShape(frame, expectedLength, expectedHead, expectedSub, label);
        return frame;
    }

    private static void AssertFrameShape(byte[] frame, int expectedLength, byte expectedHead, byte expectedSub, string label)
    {
        Assert(frame.Length == expectedLength, $"{label}: 长度应为 {expectedLength}，实为 {frame.Length}");
        Assert(frame[0] == 0x38, $"{label}: [0] 应为 0x38，实为 0x{frame[0]:X2}");
        int declared = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4));
        Assert(declared == expectedLength, $"{label}: [1..4] 长度字段应为 {expectedLength}，实为 {declared}");
        Assert(frame[5] == 0xF9, $"{label}: [5] 应为 0xF9，实为 0x{frame[5]:X2}");
        Assert(frame[6] == expectedSub, $"{label}: [6]=sub 应为 0x{expectedSub:X2}，实为 0x{frame[6]:X2}");
        Assert(frame[8] == expectedHead, $"{label}: [8]=head 应为 0x{expectedHead:X2}，实为 0x{frame[8]:X2}");
    }

    /// <summary>从流里读满 <paramref name="count"/> 字节（回环 5s 死线；读不满即判失败，不静默放过）。</summary>
    private static async Task<byte[]> ReadExactlyAsync(NetworkStream stream, int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        int filled = 0;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (filled < count)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(filled), deadline.Token).ConfigureAwait(false);
                if (read <= 0)
                {
                    throw new InvalidOperationException(
                        $"Integration test failed: DEVS 推送流提前关闭（{filled}/{count}B）");
                }
                filled += read;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"Integration test failed: DEVS 推送 {count}B 未在 5s 内到齐（已收 {filled}B）");
        }
        return buffer;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Integration test failed: " + message);
        }
    }
}
