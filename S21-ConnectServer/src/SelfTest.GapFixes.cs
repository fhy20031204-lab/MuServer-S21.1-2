using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.ConnectServer;

/// <summary>
/// 现状文档缺口表的「已确认可修」三项回归（2026-10-30）：
/// <list type="bullet">
/// <item>N-03：A8 正文五字段按原生 ANSI（CP936）填充，替换掉把中文变 ?? 的
/// ASCII；截断保持字节级「截到 len-1 + NUL」（CS-回帧布局取证：110 个 H ->
/// 99 个 H + NUL，定长缓冲 + 保证 NUL 的有界拷贝）。</item>
/// <item>F4 03 的 code &gt; 255：载入时 rewrite 告警 + 线上 255/256 边界验收
/// （列表 u16 照发、请求单字节永远够不着 256），不改成 u16 请求。</item>
/// <item>N-01（UDP 台架端口）落在 <see cref="IntegrationSelfTest"/>，无法在
/// 纯函数级断言，由集成测试的 udpListening 就绪等待覆盖。</item>
/// </list>
/// </summary>
internal static partial class SelfTest
{
    internal static bool GapFixRegression()
    {
        bool ok = A8AnsiBodyEncoding();
        ok &= F403CodeBeyondByte();
        ok &= NativeOrderAndFtpPortSemantics();
        ok &= HeartbeatAllowListGate();
        return ok;
    }

    /// <summary>
    /// P0063（2026-10-31）：UDP 心跳可选来源门。原生 recvfrom 收包后不消费远端
    /// sockaddr（协议面取证 §四），任何可达主机都能伪造 GS/JS 心跳（负载/在线态）。
    /// HeartbeatAllowList 为重写扩展键：缺省空 = 原生全收形状；配置后名单外数据报
    /// 在进入累积器<b>之前</b>丢弃，只记 PACKET_LOG，主链路零感知。断言三段：
    /// 解析容错（垃圾条目忽略、去重、三种分隔符）、名单外拒（心跳不上账 + 日志行）、
    /// 名单内放行（心跳照常上账）。
    /// </summary>
    private static bool HeartbeatAllowListGate()
    {
        bool pass = true;

        // Part A — 纯函数：分隔符/垃圾条目/去重/缺省全收。
        var options = new ConnectServerOptions { HeartbeatAllowList = "127.0.0.1; 10.0.0.5 , not-an-ip, 127.0.0.1" };
        IPAddress[] parsed = options.ParseHeartbeatAllowList();
        pass &= parsed.Length == 2
            && parsed.Contains(IPAddress.Loopback)
            && parsed.Contains(IPAddress.Parse("10.0.0.5"));
        pass &= options.IsUdpSourceAllowed(IPAddress.Loopback);
        pass &= !options.IsUdpSourceAllowed(IPAddress.Parse("10.9.9.9"));
        pass &= new ConnectServerOptions().IsUdpSourceAllowed(IPAddress.Parse("10.9.9.9"));
        pass &= new ConnectServerOptions { HeartbeatAllowList = ", ; " }.ParseHeartbeatAllowList().Length == 0;

        // Part B — 活体：名单不含环回 ⇒ GS/JS 心跳都不上账，且有丢弃日志。
        using (HostHarness harness = HostHarness.Start("p0063-reject", runLoops: true, heartbeatAllowList: "10.99.0.1"))
        {
            harness.SendGsHeartbeat(20, 70);
            harness.SendJsHeartbeat(100);
            pass &= !harness.WaitFor(() => harness.Host.IsServerOnline(20), 900);
            pass &= harness.Host.JoinServerLoad != 100;
            pass &= harness.WaitFor(() => CombinedLog(harness).Contains("rejected by HeartbeatAllowList", StringComparison.Ordinal), 3000);
        }

        // Part C — 活体：名单含环回 ⇒ 心跳照常上账，且无丢弃日志。
        using (HostHarness harness = HostHarness.Start("p0063-allow", runLoops: true, heartbeatAllowList: "127.0.0.1"))
        {
            harness.SendGsHeartbeat(20, 70);
            pass &= harness.WaitFor(() => harness.Host.IsServerOnline(20), 3000);
            pass &= !CombinedLog(harness).Contains("rejected by HeartbeatAllowList", StringComparison.Ordinal);
        }

        Report("P0063 HeartbeatAllowList (parse tolerance, off-list drop+log, on-list arms heartbeat, empty = native shape)", pass);
        return pass;
    }

    /// <summary>2026-10-30 原生取证第二轮落码项：
    /// D-20 逆序文件按 code 升序输出（map 序，探针 30/29/20 -> 20/29/30）；
    /// C-15 FTPPort 去 clamp（70000 -> 4464、-1 -> 65535、abc -> 0、缺键 -> 21），
    /// A8 构造时做低 16 位截断。</summary>
    private static bool NativeOrderAndFtpPortSemantics()
    {
        bool ordered;
        using (HostHarness harness = HostHarness.Start("d20-maporder", autoBan: false, runLoops: true))
        {
            File.WriteAllText(harness.ServerListPath,
                "30\t0\t\"逆序甲\"\t\"127.0.0.1\"\t55930\t\"SHOW\"\n" +
                "29\t0\t\"逆序乙\"\t\"127.0.0.1\"\t55929\t\"SHOW\"\n" +
                "20\t0\t\"逆序丙\"\t\"127.0.0.1\"\t55920\t\"SHOW\"\n" +
                "end\n");
            harness.Host.LoadServerList();
            harness.WaitFor(() => harness.Host.UdpListening, 4000);
            harness.SendJsHeartbeat(10);
            foreach (ushort code in new ushort[] { 30, 29, 20 })
            {
                harness.SendGsHeartbeat(code, 1);
            }
            harness.WaitFor(() => harness.Host.VisibleServers.Count == 3, 4000);
            ordered = harness.Host.VisibleServers.Select(static s => s.ServerCode).SequenceEqual([20, 29, 30]);
        }

        string root = Path.Combine(Path.GetTempPath(), "cs_c15_" + Guid.NewGuid().ToString("N"));
        bool ftpPortOk;
        try
        {
            Directory.CreateDirectory(root);
            string iniPath = Path.Combine(root, "ConnectServer.ini");
            byte[] body70000 = VersionMismatchFrame.BuildBody("h", 70000, "l", "p", "v");
            byte[] bodyMinus1 = VersionMismatchFrame.BuildBody("h", -1, "l", "p", "v");

            File.WriteAllText(iniPath, "[ConnectServerInfo]\nFTPPort = 70000\n");
            int loaded70000 = ConnectServerOptions.Load(iniPath).FtpPort;
            File.WriteAllText(iniPath, "[ConnectServerInfo]\nFTPPort = -1\n");
            int loadedMinus1 = ConnectServerOptions.Load(iniPath).FtpPort;
            File.WriteAllText(iniPath, "[ConnectServerInfo]\nFTPPort = abc\n");
            int loadedAbc = ConnectServerOptions.Load(iniPath).FtpPort;
            File.WriteAllText(iniPath, "[ConnectServerInfo]\n");
            int loadedAbsent = ConnectServerOptions.Load(iniPath).FtpPort;

            ftpPortOk = loaded70000 == 70000 && loadedMinus1 == -1 && loadedAbc == 0 && loadedAbsent == 21 &&
                        body70000[100] == 0x70 && body70000[101] == 0x11 &&   // 4464 = 70000 & 0xFFFF
                        bodyMinus1[100] == 0xFF && bodyMinus1[101] == 0xFF;   // 65535
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }

        Report("D-20 list order: descending file (30,29,20) answers ascending by code (native map order)", ordered);
        Report("C-15 FTPPort: no clamp, garbage -> 0, absent -> 21, A8 carries low 16 bits (70000 -> 4464)", ftpPortOk);
        return ordered && ftpPortOk;
    }

    /// <summary>N-03：GBK 值逐字节落位 + len-1 截断补 NUL + XOR 后仍可解码
    /// 回原字符串；ASCII 行为不变（既有 ASCII 台架继续成立）。</summary>
    private static bool A8AnsiBodyEncoding()
    {
        Encoding ansi = Encoding.GetEncoding(936);
        bool pass = true;

        // 1) 中文名逐字节落位：6 汉字 = 12 字节，后随 NUL；ASCII 字段不受影响。
        byte[] body = VersionMismatchFrame.BuildBody("一个人的世界", 21, "muonline", "muonline", "version.dat");
        byte[] name = ansi.GetBytes("一个人的世界");
        pass &= body.Length == 162;
        for (int i = 0; i < name.Length; i++)
        {
            pass &= body[i] == name[i];
        }
        pass &= body[name.Length] == 0;
        pass &= body[100] == 0x15 && body[101] == 0x00;   // FTPPort 21 plaintext LE

        // 2) HostURL 超长：60 汉字 = 120 字节 > 99 -> 截 99 字节 + NUL。
        //    99 为奇数：第 50 个汉字被切成首字节 —— 字节级复刻原生有界拷贝。
        byte[] longUrl = ansi.GetBytes(new string('汉', 60));
        byte[] truncated = VersionMismatchFrame.BuildBody(new string('汉', 60), 21, "muonline", "muonline", "version.dat");
        for (int i = 0; i < 99; i++)
        {
            pass &= truncated[i] == longUrl[i];
        }
        pass &= truncated[98] == longUrl[98];             // 切半汉字的首字节
        pass &= truncated[99] == 0;                       // 保证 NUL（取证实测）
        pass &= truncated[100] == 0x15 && truncated[101] == 0x00; // 不越界压端口

        // 3) 恰好 len-1 的 20 B 字段：19 字符全保留 + NUL；20 字符截成 19 + NUL。
        byte[] fit19 = VersionMismatchFrame.BuildBody("h", 21, new string('l', 19), "muonline", "version.dat");
        pass &= fit19[102 + 18] == (byte)'l' && fit19[102 + 19] == 0;
        byte[] fit20 = VersionMismatchFrame.BuildBody("h", 21, new string('l', 20), "muonline", "version.dat");
        pass &= fit20[102 + 18] == (byte)'l' && fit20[102 + 19] == 0;

        // 4) 端到端：A8 帧 XOR 解码第 1 段（key 相位 0 起）还原 GBK 字节，
        //    CP936 解码回原字符串 —— 编码修复不破坏回帧布局取证的分段。
        byte[]? frame = VersionMismatchFrame.TryBuild([1, 2, 3], body);
        if (frame is null)
        {
            Report("N-03 A8 ANSI body (GBK bytes, len-1+NUL truncation, XOR roundtrip)", false);
            return false;
        }

        byte[] key = [0xFC, 0xCF, 0xAB];
        byte[] decoded = new byte[100];
        for (int i = 0; i < 100; i++)
        {
            decoded[i] = (byte)(frame[6 + i] ^ key[i % 3]);
        }
        pass &= ansi.GetString(decoded).TrimEnd('\0') == "一个人的世界";

        Report("N-03 A8 body written as CP936 (GBK roundtrip, 99+NUL byte cut, ASCII unchanged)", pass);
        return pass;
    }

    /// <summary>F4 03 的 code &gt; 255：进程内载入 254..257 四个 SHOW 心跳服，
    /// 断言 载入告警 / F4 06 u16 照发（FF 00 与 00 01）/ 线上 F4 03 单字节
    /// id=0xFF 解析 255 回 22 B、把 256 编成 u16 LE（00 01）仍静默 —— 256 不可达。</summary>
    private static bool F403CodeBeyondByte()
    {
        bool warned;
        bool listed;
        bool selected255;
        bool unreachable256;

        using (HostHarness harness = HostHarness.Start("f403-code255", autoBan: false, runLoops: true))
        {
            File.WriteAllText(harness.ServerListPath,
                "254\t0\t\"边界甲\"\t\"192.168.0.254\"\t55901\t\"SHOW\"\n" +
                "255\t0\t\"边界乙\"\t\"192.168.0.255\"\t55902\t\"SHOW\"\n" +
                "256\t0\t\"越界服\"\t\"192.168.1.0\"\t55903\t\"SHOW\"\n" +
                "257\t0\t\"越界乙\"\t\"192.168.1.1\"\t55904\t\"SHOW\"\n" +
                "end\n");
            harness.Host.LoadServerList();

            // 心跳注前先等 UDP 入口绑定完成（N-01 同款守卫）：对未绑定端口的
            // 环回 UDP 发送不抛错、数据报静默丢弃，不等会把断言变成假失败。
            harness.WaitFor(() => harness.Host.UdpListening, 4000);

            harness.SendJsHeartbeat(10);
            foreach (ushort code in new ushort[] { 254, 255, 256, 257 })
            {
                harness.SendGsHeartbeat(code, 10);
            }
            harness.WaitFor(() => harness.Host.VisibleServers.Count == 4, 4000);
            int visibleCount = harness.Host.VisibleServers.Count;

            // 1) 载入告警：rewrite 诊断行，不占原生标签。
            warned = MainLog(harness).Contains("carry code > 255") &&
                     MainLog(harness).Contains("listable but never selectable");

            // 2) F4 06 列表 u16 照发：FF 00（255）与 00 01（256）同帧。
            byte[]? list = ClientSession.TryBuildServerListPacket(harness.Host.VisibleServers, harness.Host.GetLoad);
            listed = visibleCount == 4 && list is not null &&
                     BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(5)) == 4 &&
                     BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(7)) == 254 &&
                     BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(11)) == 255 &&
                     BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(15)) == 256 &&
                     BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(19)) == 257 &&
                     list[13] == 10 && list[17] == 10;

            // 3) 线上边界：id 字节 0xFF 命中 255；「u16 LE 0x0100」形状
            //    （00 01）仍按单字节 id=0 解析 -> code 0 不存在 -> 静默。
            using TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            Socket socket = client.Client;
            selected255 = ExpectGreeting(socket, "code>255 accept");
            if (selected255)
            {
                socket.Send([0xC1, 0x04, 0xF4, 0x06]);
                byte[] wireList = ReceiveFrameTimeout(socket, 3000);
                byte[] companion = ReceiveFrameTimeout(socket, 3000);
                listed &= wireList.Length == 4 * 4 + 7 && companion.SequenceEqual(
                    new byte[] { 0xC2, 0x00, 0x08, 0xFF, 0x01, 0x00, 0x00, 0x00 });

                socket.Send([0xC1, 0x06, 0xF4, 0x03, 0xFF, 0x00]);
                byte[] info = ReceiveFrameTimeout(socket, 3000);
                selected255 = info.Length == 22 && info[0] == 0xC1 && info[2] == 0xF4 && info[3] == 0x03 &&
                              Encoding.ASCII.GetString(info, 4, 16).TrimEnd('\0') == "192.168.0.255" &&
                              BinaryPrimitives.ReadUInt16LittleEndian(info.AsSpan(20)) == 55902;

                socket.Send([0xC1, 0x06, 0xF4, 0x03, 0x00, 0x01]); // 256 as u16 LE: unreachable
                unreachable256 = IsSilent(socket, 800);
            }
            else
            {
                unreachable256 = false;
            }
        }

        Report("F4 03 code>255: load-time rewrite warning", warned);
        Report("F4 03 code>255: list keeps u16 codes (FF 00 / 00 01) with heartbeat loads", listed);
        Report("F4 03 code>255: id byte 0xFF selects 255 (22 B info)", selected255);
        Report("F4 03 code>255: 256 shaped as u16 LE stays silent (single-byte request, native limit)", unreachable256);
        return warned && listed && selected255 && unreachable256;
    }

    /// <summary>定长读一帧（超时抛 IOException 的本地助手；失败即台架失败）。</summary>
    private static byte[] ReceiveFrameTimeout(Socket socket, int timeoutMilliseconds)
    {
        socket.ReceiveTimeout = timeoutMilliseconds;
        byte[] header = new byte[3];
        int read = 0;
        while (read < 3)
        {
            int n = socket.Receive(header, read, 3 - read, SocketFlags.None);
            if (n == 0)
            {
                throw new IOException("socket closed while waiting for a frame header");
            }

            read += n;
        }

        int size = header[0] == 0xC1 || header[0] == 0xC3 ? header[1] : (header[1] << 8) | header[2];
        byte[] frame = new byte[size];
        header.CopyTo(frame, 0);
        int got = 0;
        while (got < size - 3)
        {
            int n = socket.Receive(frame, 3 + got, size - 3 - got, SocketFlags.None);
            if (n == 0)
            {
                throw new IOException("socket closed while waiting for a frame body");
            }

            got += n;
        }

        return frame;
    }

    private static bool IsSilent(Socket socket, int timeoutMilliseconds)
    {
        socket.ReceiveTimeout = timeoutMilliseconds;
        try
        {
            socket.Receive(new byte[64]);
            return false;
        }
        catch (SocketException exception) when (exception.SocketErrorCode == SocketError.TimedOut)
        {
            return true;
        }
    }
}
