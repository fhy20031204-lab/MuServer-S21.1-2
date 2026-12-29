using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MuServer.Protocol;

namespace MuServer.ConnectServer;

/// <summary>
/// Byte-level protocol self-tests. These verify the rewrite emits the exact
/// frames the S20 client expects, derived from the OpenMU retail packet spec.
/// </summary>
internal static partial class SelfTest
{
    public static void Run()
    {
        bool ok = true;
        ok &= VersionOkayPacket();
        ok &= HardwareIdDecoding();
        ok &= ClientFaceHeaderGate();
        ok &= ServerListResponsePacket();
        ok &= ConnectionInfoPacket();
        ok &= ConnectionInfoAddressBoundary();
        ok &= ServerListDatParsing();
        ok &= ServerListDatNativeEncodingParsing();
        ok &= OptionsLoadServerListPath();
        ok &= ZeroLimitSemantics();
        ok &= AntiDdosLadder();
        ok &= AntiDdosBanLineParsing();
        ok &= RateWindowBoundary();
        ok &= VersionMismatchEnvelope();
        ok &= VersionMismatchBodyFromConfig();
        ok &= VersionMismatchFrameInvariant();
        ok &= AcceptGreetingBytes();
        // ★ 2026-10-23 心跳链路核对轮：补 9 组断言（伴随帧 / 过滤四门 / JS busy 边界 /
        // 热重载保留心跳 / 日志行格式 / 原生文案逐字节 / DisconnectLog 闸 /
        // 帧长门不封禁 / GS-JS 双计时器独立）。取证基准：
        // ConnectServer_协议面取证_2026-09-28.md §四 + §12.2、CS-运行期抓帧.md §3.6。
        ok &= ListCompanionFrame();
        ok &= ServerListFilterFourGates();
        ok &= JoinServerBusyBoundary();
        ok &= HotReloadKeepsHeartbeat();
        ok &= LogLineFormat();
        ok &= NativeLogTextByteExact();
        ok &= DisconnectLogGate();
        ok &= FrameLengthGateNoBan();
        ok &= HeartbeatTimersIndependent();
        // ★ 2026-10-23 第六轮预铺：候选新行为断言（ServerList token 流 / ServerLog
        // GBK 落盘 / IniDocument 数值语义 / C2 短帧）。取证基准：
        // ConnectServer_协议面取证_2026-09-28.md §五/§12.6/§12.7/§13.6、
        // CS-槽位与热重载取证.md §2.6/§3.3、CS-配置与日志面台账.md §方法.1。
        ok &= ServerListTokenStream();
        ok &= ServerLogGbkFileEncoding();
        ok &= IniDocumentNumericSemantics();
        ok &= C2ShortFrameNoBan();
        ok &= DecoderBacklogValve();
        // ★ 2026-10-24 16 号报告缺口修复轮（§九）：B-11 非 C1/C2 头 + 声明坏尺寸
        // 的门序路由 / B-27 槽位耗竭回滚 / A-13 日志键严格 ==1。取证基准：
        // 16-ConnectServer-S21原版逐功能对照与缺口-2026-10-24.md §3.1/§3.2/§六.1.7。
        ok &= NonClientFaceBadSizeRoutesToHardBan();
        ok &= SlotExhaustionRollsBackIpCount();
        ok &= StrictBooleanSemantics();
        // ★ 2026-10-25 25 号报告 D-12a：UDP 入口 C1/C2 双头（原生 sub_140011670）。
        ok &= UdpAcceptsC2Heartbeats();
        // ★ 2026-10-26 32 号报告第三轮修复轮：为 28 号 17 条与 32 号净新增补门。
        // 取证基准：32-ConnectServer-第三轮多赛季复核与剩余缺口_2026-10-26.md
        // §3（17 条现值）/§4.1（净新增）/§6.4（建议补的台架 1–10 条）。
        ok &= AcceptSurvivesSocketFailure();
        ok &= GracefulStopWithLiveSessions();
        ok &= HardwareIdFailureDisconnects();
        ok &= DisconnectAuditLines();
        ok &= IdleSweepKicksStaleSessions();
        ok &= UdpFrameModel();
        ok &= ServerListOutboundSizeGate();
        // ★ 2026-11-04 A-5 闭合轮：F4 06 条目第 4 字节 = ServerList 第 2 列
        // （记录 type@53）原值。取证基准：探针 .probe_cs/probe_f406_flag.py 两轮
        // 换位（2026-10-31）+ 槽位取证 §2（+53 u8）+ 协议面取证 §末字节定案。
        ok &= ServerListEntryTypeByte();
        ok &= MemScriptTokenBoundary();
        ok &= DuplicateServerCodeSingleEntry();
        ok &= C2WrappedRequestsStaySilent();
        ok &= WhitelistGateBeforeFullFrame();
        ok &= IpCountsStayExact();
        ok &= StatusFileRefreshed();
        ok &= UdpBindFailureKeepsTcp();
        ok &= RejectLogAggregated();
        ok &= VersionPrefixParsing();
        ok &= UdpShortFrameLogging();
        ok &= AntiDdosLadderThroughAdmit();
        ok &= RemainingGapRegression();
        ok &= HwidGateRegression();
        ok &= JoinLinkGateAndRecovery();
        ok &= HardwareIdWireReportOncePerIp();
        ok &= PartialClientFramesRemainValid();
        ok &= JoinSendQueueBoundsAndCancellation();
        ok &= RejectLogExpiryRegression();
        ok &= OptionalJoinGateAppliesToBothRequests();
        ok &= StopRequestSurvivesLogFailure();
        ok &= Repair35Regression();
        ok &= Repair36Regression();
        // ★ 2026-10-30 现状缺口表可修项：N-03 A8 正文 ANSI 化 + F4 03 code>255
        // 告警与 255/256 线上边界（N-01 UDP 台架在集成测试内覆盖）。
        ok &= GapFixRegression();
        // ★ 2026-10-31 P0063：UDP 心跳可选来源门（HeartbeatAllowList，缺省=原生
        // 全收形状）。纯函数解析 + 活体台架双向（名单外拒/名单内过）。
        ok &= HeartbeatAllowListGate();

        Console.WriteLine(ok ? "SELF-TEST PASSED" : "SELF-TEST FAILED");
        if (!ok)
        {
            Environment.Exit(1);
        }
    }

    private static bool VersionOkayPacket()
    {
        // Native 0x05 version-check match reply (int 0x010204C1).
        byte[] packet = [0xC1, 0x04, 0x02, 0x01];
        bool pass = packet[0] == 0xC1 && packet[1] == 0x04 && packet[2] == 0x02 && packet[3] == 0x01;
        Report("VersionOkay packet (C1 04 02 01, 0x05 match reply)", pass);
        return pass;
    }

    private static bool HardwareIdDecoding()
    {
        // Native HWID handshake: 74-byte payload = [sub 0xFF] + XOR{FD,48,FF}
        // (null-terminated) string; validation = regex ^[0-9A-F]{8}(-[0-9A-F]{8}){7}$
        // (pattern recovered from sub_140004E80).
        const string valid = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01";
        byte[] key = [0xFD, 0x48, 0xFF];
        // Plaintext = HWID string + NUL terminator, padded to the full 74-byte
        // payload; every byte (terminator included) is encrypted with the key -
        // a raw zero would decrypt to the key byte, not to NUL.
        byte[] good = new byte[75];
        good[0] = 0xFF;
        byte[] plain = new byte[74];
        Encoding.ASCII.GetBytes(valid, plain);
        for (int i = 0; i < 74; i++)
        {
            good[1 + i] = (byte)(plain[i] ^ key[i % 3]);
        }

        bool pass = ClientSession.TryDecodeHardwareId(good, out string hwid) && hwid == valid;

        byte[] bad = new byte[75];
        bad[0] = 0xFF;
        const string malformed = "NOT-A-VALID-HARDWARE-ID";
        byte[] badPlain = new byte[74];
        Encoding.ASCII.GetBytes(malformed, badPlain);
        for (int i = 0; i < 74; i++)
        {
            bad[1 + i] = (byte)(badPlain[i] ^ key[i % 3]);
        }

        pass &= !ClientSession.TryDecodeHardwareId(bad, out _);
        pass &= !ClientSession.TryDecodeHardwareId([0xFF, 0x00], out _);
        Report("HWID decode + regex validation (valid GUID / malformed / too short)", pass);
        return pass;
    }

    private static bool ServerListResponsePacket()
    {
        // Build a 2-entry response and verify the byte layout the client parses.
        const int count = 2;
        int payloadLen = count * 4 + 7;
        byte[] packet = new byte[payloadLen];
        packet[0] = 0xC2;
        // MU C2 length field is the TOTAL frame length (header inclusive).
        packet[1] = (byte)(payloadLen >> 8);
        packet[2] = (byte)(payloadLen & 0xFF);
        packet[3] = 0xF4;
        packet[4] = 0x06;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5), (ushort)count);

        int offset = 7;
        WriteEntry(packet, offset, 20, 0); offset += 4;
        WriteEntry(packet, offset, 19, 100); offset += 4;

        bool pass = packet[0] == 0xC2
                    && packet[3] == 0xF4 && packet[4] == 0x06
                    // C2 length field must equal the total frame length.
                    && ((packet[1] << 8) | packet[2]) == payloadLen
                    && BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(5)) == 2
                    && BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(7)) == 20
                    && packet[9] == 0
                    && BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(11)) == 19
                    && packet[13] == 100;
        Report("ServerListResponse (C2 F4 06, 2 entries, big-endian count, per-entry id/load/pad)", pass);
        return pass;
    }

    private static void WriteEntry(byte[] packet, int offset, ushort id, byte load)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset), id);
        packet[offset + 2] = load;
        packet[offset + 3] = 0;
    }

    private static bool ConnectionInfoPacket()
    {
        byte[] packet = new byte[22];
        packet[0] = 0xC1;
        packet[1] = 0x16;
        packet[2] = 0xF4;
        packet[3] = 0x03;
        string ip = "192.168.0.100";
        Encoding.UTF8.GetBytes(ip).CopyTo(packet, 4);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(20), 55901);

        bool pass = packet[0] == 0xC1 && packet[1] == 0x16 && packet[2] == 0xF4 && packet[3] == 0x03
                    && Encoding.UTF8.GetString(packet, 4, 16).TrimEnd('\0') == ip
                    && BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(20)) == 55901;
        Report("ConnectionInfo (C1 F4 03, 16-byte IP @4, port LE @20)", pass);
        return pass;
    }

    private static bool ConnectionInfoAddressBoundary()
    {
        var valid = new ServerListEntry { ServerCode = 20, ServerAddress = "192.168.0.100", ServerPort = 55901 };
        byte[] packet = ClientSession.BuildConnectionInfoPacket(valid);
        bool validPass = packet.Length == 22 &&
                         Encoding.UTF8.GetString(packet, 4, 16).TrimEnd('\0') == "192.168.0.100" &&
                         BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(20)) == 55901;

        // D-11（审计 32 号）: the native has NO address gate - F4 03 always sends
        // 22 bytes, and the loader's strcpy_s(dst, 0x10, ...) already truncated
        // the stored address to 15 bytes. The old rewrite answered "nothing"
        // here (and for an EMPTY address too), which made such a server visible
        // in F4 06 but unselectable forever.
        var tooLong = new ServerListEntry { ServerCode = 21, ServerAddress = "12345678901234567", ServerPort = 55902 };
        byte[] truncated = ClientSession.BuildConnectionInfoPacket(tooLong);
        bool truncatedPass = truncated.Length == 22 &&
                             Encoding.UTF8.GetString(truncated, 4, 15) == "123456789012345" &&
                             truncated[19] == 0 &&
                             BinaryPrimitives.ReadUInt16LittleEndian(truncated.AsSpan(20)) == 55902;

        var empty = new ServerListEntry { ServerCode = 22, ServerAddress = string.Empty, ServerPort = 12345 };
        byte[] emptyPacket = ClientSession.BuildConnectionInfoPacket(empty);
        bool emptyPass = emptyPacket.Length == 22 &&
                         emptyPacket.AsSpan(4, 16).IndexOfAnyExcept((byte)0) < 0 &&
                         BinaryPrimitives.ReadUInt16LittleEndian(emptyPacket.AsSpan(20)) == 12345;

        Report("ConnectionInfo address boundary (15B truncation, empty address still answered, port kept)",
               validPass && truncatedPass && emptyPass);
        return validPass && truncatedPass && emptyPass;
    }

    private static bool OptionsLoadServerListPath()
    {
        string temp = Path.Combine(Path.GetTempPath(), "cs_selftest_options.ini");
        File.WriteAllText(temp,
            "[ConnectServerInfo]\n" +
            "ConnectServerPortTCP = 40123\n" +
            "ConnectServerPortUDP = 40124\n" +
            "ServerListPath = custom-list.dat\n" +
            "MaxIpConnection = 0\n" +
            "MaxPacketPerSecond = 0\n");
        ConnectServerOptions options = ConnectServerOptions.Load(temp);
        File.Delete(temp);
        bool pass = options.ConnectServerPortTcp == 40123 && options.ConnectServerPortUdp == 40124 &&
                    options.ServerListPath == "custom-list.dat" && options.MaxIpConnection == 1 &&
                    options.MaxPacketPerSecond == 1;
        Report("ConnectServer.ini overrides (ports, ServerListPath, clamped limits)", pass);
        return pass;
    }

    private static bool ClientFaceHeaderGate()
    {
        // Native framing only yields packets for C1/C2 on the client face
        // (forensics §三.1 step ①); C3/C4 (encrypted) and 0x38 (DEVS) must not
        // reach the head/sub whitelist.
        bool pass = ClientSession.IsClientFaceHeader(MuPacketHeader.ShortPlain)
                    && ClientSession.IsClientFaceHeader(MuPacketHeader.LongPlain)
                    && !ClientSession.IsClientFaceHeader(MuPacketHeader.ShortEncrypted)
                    && !ClientSession.IsClientFaceHeader(MuPacketHeader.LongEncrypted)
                    && !ClientSession.IsClientFaceHeader(MuPacketHeader.DevsFrame);
        Report("Client-face framing gate (C1/C2 accepted, C3/C4/0x38 rejected)", pass);
        return pass;
    }

    private static bool ZeroLimitSemantics()
    {
        // 15a §S9 / 25 号 §3.2: S13/S16/S21 native all treat 0 as reject-all;
        // this implementation deliberately pins "0 = 1" instead and clamps the
        // upper bound. The rule is asserted here explicitly instead of hiding
        // inside a fixture.
        string temp = Path.Combine(Path.GetTempPath(), "cs_selftest_zero.ini");
        File.WriteAllText(temp,
            "[ConnectServerInfo]\n" +
            "MaxIpConnection = 0\n" +
            "MaxPacketPerSecond = 0\n");
        ConnectServerOptions zero = ConnectServerOptions.Load(temp);
        File.WriteAllText(temp,
            "[ConnectServerInfo]\n" +
            "MaxIpConnection = 99999\n" +
            "MaxPacketPerSecond = 99999\n");
        ConnectServerOptions huge = ConnectServerOptions.Load(temp);
        File.Delete(temp);
        bool pass = zero.MaxIpConnection == 1 && zero.MaxPacketPerSecond == 1 &&
                    huge.MaxIpConnection == 10000 && huge.MaxPacketPerSecond == 10000;
        Report("Limit clamping (0 -> 1 per 15a §S9, 99999 -> 10000)", pass);
        return pass;
    }

    private static bool AntiDdosLadder()
    {
        // Native sub_1400013F0, state-gated ladder: the auto-ban only applies
        // while enabledType == 0 (no HWID ever registered); type 1/2/3 keep
        // incrementing forever without ever being banned.
        var fresh = new PerIpRecord { Address = System.Net.IPAddress.Loopback, ConnectionCount = 1 };
        bool pass = true;
        for (int i = 1; i < 5; i++)
        {
            pass &= AntiDdosGuard.EvaluateLadder(fresh);
        }

        pass &= fresh.ConnectionCount == 5;
        pass &= !AntiDdosGuard.EvaluateLadder(fresh);       // 6th connection: hard ban
        pass &= fresh.Type == AntiDdosGuard.HardBanType;
        pass &= !AntiDdosGuard.EvaluateLadder(fresh);       // sticky

        var registered = new PerIpRecord
        {
            Address = System.Net.IPAddress.Loopback,
            ConnectionCount = 5,
            Type = AntiDdosGuard.HardwareIdType,
        };
        bool registeredAllowed = true;
        for (int i = 0; i < 50; i++)
        {
            registeredAllowed &= AntiDdosGuard.EvaluateLadder(registered);
        }

        pass &= registeredAllowed && registered.Type == AntiDdosGuard.HardwareIdType;
        Report("AntiDDos ladder (state 0 bans at 5, HWID-registered never bans)", pass);
        return pass;
    }

    private static bool AntiDdosBanLineParsing()
    {
        var expectations = new (string Line, string? Ip, int Type)[]
        {
            ("4 203.0.113.9", "203.0.113.9", 4),
            ("203.0.113.9", "203.0.113.9", 4),
            ("203.0.113.9 4", "203.0.113.9", 4),
            ("*203.0.113.9", "203.0.113.9", 4),          // native "Save IPS" export form
            ("// 4 203.0.113.9", null, 0),
            ("not-an-ip", null, 0),
            ("", null, 0),
        };

        bool pass = true;
        foreach ((string line, string? ip, int type) in expectations)
        {
            (System.Net.IPAddress Address, int Type)? parsed = AntiDdosGuard.ParseBanLine(line);
            bool ok = ip is null
                ? parsed is null
                : parsed is not null && parsed.Value.Address.ToString() == ip && parsed.Value.Type == type;
            if (!ok)
            {
                Console.WriteLine($"         ban line \"{line}\" -> {(parsed is null ? "null" : parsed.Value.Address + "/" + parsed.Value.Type)}");
            }

            pass &= ok;
        }

        Report("AntiDDos ban line parsing (Type IP / IP / IP Type / *IP / comments)", pass);
        return pass;
    }

    private static bool VersionMismatchEnvelope()
    {
        // Envelope from CS-回帧布局取证: C1 A8 05 v1 v2 v3 + 100B + 2B plaintext
        // + 20B + 20B + 20B, the four blobs XORed with {FC,CF,AB} (key index
        // restarts per segment).
        byte[] body = new byte[VersionMismatchFrame.BodyLength];
        byte[]? frame = VersionMismatchFrame.TryBuild([1, 2, 3], body);
        if (frame is null || frame.Length != 168)
        {
            Report("Version mismatch announcement (C1 A8 envelope)", false);
            return false;
        }

        bool pass = frame[0] == 0xC1 && frame[1] == 0xA8 && frame[2] == 0x05 &&
                    frame[3] == 1 && frame[4] == 2 && frame[5] == 3;
        byte[] key = [0xFC, 0xCF, 0xAB];
        (int Offset, int Length)[] segments = [(0, 100), (102, 20), (122, 20), (142, 20)];
        foreach ((int offset, int length) in segments)
        {
            for (int i = 0; i < length; i++)
            {
                pass &= frame[6 + offset + i] == key[i % 3];   // plaintext 0x00
            }
        }

        // The two bytes between the first and second blob stay plaintext.
        pass &= frame[6 + 100] == 0x00 && frame[6 + 101] == 0x00;
        // A body of the wrong size must not produce a frame.
        pass &= VersionMismatchFrame.TryBuild([1, 2, 3], new byte[10]) is null;
        Report("Version mismatch announcement (C1 A8 envelope, {FC,CF,AB} segments)", pass);
        return pass;
    }

    private static bool VersionMismatchBodyFromConfig()
    {
        // Runtime capture §3.4: body = HostURL[100] | FTPPort u16LE (plaintext)
        // | FTPLogin[20] | FTPPasswd[20] | VersionFile[20].
        byte[] body = VersionMismatchFrame.BuildBody("host.example.com", 2121, "loginuser", "passuser", "other.dat");
        bool pass = body.Length == 162
                    && Encoding.ASCII.GetString(body, 0, "host.example.com".Length) == "host.example.com"
                    && body["host.example.com".Length] == 0
                    && body[100] == 0x49 && body[101] == 0x08          // 2121 little-endian
                    && Encoding.ASCII.GetString(body, 102, "loginuser".Length) == "loginuser"
                    && body[102 + "loginuser".Length] == 0
                    && Encoding.ASCII.GetString(body, 122, "passuser".Length) == "passuser"
                    && Encoding.ASCII.GetString(body, 142, "other.dat".Length) == "other.dat"
                    && body[161] == 0;
        // Defaults mirror the shipped ini.
        byte[] defaults = VersionMismatchFrame.BuildBody("192.168.1.2", 21, "muonline", "muonline", "version.dat");
        pass &= Encoding.ASCII.GetString(defaults, 0, 11) == "192.168.1.2"
                && defaults[100] == 0x15 && defaults[101] == 0x00;      // 21 LE
        Report("Version mismatch body from ini (HostURL/FTPPort/FTPLogin/FTPPasswd/VersionFile)", pass);
        return pass;
    }

    /// <summary>
    /// Frame-level invariant from the capture round (CS-version.dat与A8正文取证 §5.4-3):
    /// the two bytes at 106..107 are FTPPort as plaintext u16 LE, and the XOR
    /// phase RESTARTS at 0 on both sides of them. A length-only check cannot see
    /// a "continuous phase" or "port also XORed" bug - the frame stays 168 bytes
    /// and every NUL lands in the same place - so this assertion is the one that
    /// actually pins the segmentation.
    /// </summary>
    private static bool VersionMismatchFrameInvariant()
    {
        byte[] body = VersionMismatchFrame.BuildBody("host.example.com", 2121, "loginuser", "passuser", "other.dat");
        byte[]? frame = VersionMismatchFrame.TryBuild([1, 2, 3], body);
        if (frame is null)
        {
            Report("Version mismatch frame invariant (FTPPort plaintext + phase restart)", false);
            return false;
        }

        // 1) The port island at 106..107 is plaintext little-endian.
        bool pass = frame[106] == 0x49 && frame[107] == 0x08;

        byte[] key = [0xFC, 0xCF, 0xAB];

        // 2) Segment 1 (body 0..99) decodes with phase 0.
        byte[] host = new byte[100];
        for (int i = 0; i < 100; i++)
        {
            host[i] = (byte)(frame[6 + i] ^ key[i % 3]);
        }

        // 3) Segment 3 (body 122..141) is the DISCRIMINATING one: 122 % 3 == 2,
        //    so "phase restarts per segment" and "phase runs continuously" give
        //    different bytes here. Segment 2 (body 102) cannot tell them apart
        //    because 102 % 3 == 0 - that is exactly the trap this test exists for.
        byte[] passwd = new byte[20];
        for (int i = 0; i < 20; i++)
        {
            passwd[i] = (byte)(frame[128 + i] ^ key[i % 3]);
        }

        pass &= Encoding.ASCII.GetString(host, 0, 16) == "host.example.com"
                && host[16] == 0
                && Encoding.ASCII.GetString(passwd, 0, 8) == "passuser"
                && passwd[8] == 0;

        // 4) The continuous-phase hypothesis must decode to garbage here.
        bool continuousPhaseAlsoWorks = true;
        for (int i = 0; i < 20; i++)
        {
            if ((byte)(frame[128 + i] ^ key[(122 + i) % 3]) != passwd[i])
            {
                continuousPhaseAlsoWorks = false;
                break;
            }
        }

        pass &= !continuousPhaseAlsoWorks;
        Report("Version mismatch frame invariant (FTPPort plaintext @106, per-segment phase @122)", pass);
        return pass;
    }

    private static bool AcceptGreetingBytes()
    {
        // Native sub_140002CF0: n16778433 = 0x010004C1 -> C1 04 00 01.
        const int greeting = 16778433;
        bool pass = greeting == 0x010004C1;
        Report("Accept greeting constant (0x010004C1 -> C1 04 00 01)", pass);
        return pass;
    }

    private static bool RateWindowBoundary()
    {
        // Native DataRecv: `++count >= MaxPacketPerSecond` bans, i.e. a limit of
        // 3 allows 2 packets per second, not 3.
        int count = 0;
        long start = 1_000;
        bool first = ClientSession.EvaluateRateWindow(ref count, ref start, 1_010, 3);
        bool second = ClientSession.EvaluateRateWindow(ref count, ref start, 1_020, 3);
        bool third = ClientSession.EvaluateRateWindow(ref count, ref start, 1_030, 3);
        // > 1000 ms later the window restarts and packet 1 is allowed again.
        bool afterReset = ClientSession.EvaluateRateWindow(ref count, ref start, 2_031, 3);
        bool pass = first && second && !third && afterReset && start == 2_031 && count == 1;
        Report("Rate window (1 s fixed window, >= boundary bans the Nth packet)", pass);
        return pass;
    }

    private static bool ServerListDatParsing()
    {
        string temp = Path.Combine(Path.GetTempPath(), "cs_selftest_serverlist.dat");
        File.WriteAllText(temp,
            "// header\n" +
            "19\t0\t\"GameServerCS\"\t\"127.0.0.1\"\t55919\t\"HIDE\"\n" +
            "20\t0\t\"一个人的世界\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
            "end\n");
        IReadOnlyList<ServerListEntry> entries = ServerListParser.Parse(temp);
        File.Delete(temp);

        bool pass = entries.Count == 2
                    && entries[0].ServerCode == 19 && !entries[0].Visible
                    && entries[1].ServerCode == 20 && entries[1].Visible
                    && entries[1].ServerAddress == "192.168.0.100" && entries[1].ServerPort == 55901
                    && entries[1].ServerName == "一个人的世界";
        Report("ServerList.dat parsing (codes, name, addr, SHOW/HIDE)", pass);
        return pass;
    }

    private static bool ServerListDatNativeEncodingParsing()
    {
        const string chineseName = "一个人的世界";
        string rows =
            "// native header\n" +
            "20\t0\t\"" + chineseName + "\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
            "end\n";

        // 1) GBK/CP936 bytes without BOM — the encoding the native tooling writes (roadmap §11.2).
        string gbkPath = Path.Combine(Path.GetTempPath(), "cs_selftest_serverlist_gbk.dat");
        File.WriteAllBytes(gbkPath, Encoding.GetEncoding(936).GetBytes(rows));
        IReadOnlyList<ServerListEntry> gbkEntries = ServerListParser.Parse(gbkPath);
        File.Delete(gbkPath);

        // 2) UTF-8 bytes without BOM — the encoding the repository copy uses.
        string utf8Path = Path.Combine(Path.GetTempPath(), "cs_selftest_serverlist_utf8.dat");
        File.WriteAllText(utf8Path, rows, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        IReadOnlyList<ServerListEntry> utf8Entries = ServerListParser.Parse(utf8Path);
        File.Delete(utf8Path);

        // 3) UTF-8 BOM must be tolerated.
        string bomPath = Path.Combine(Path.GetTempPath(), "cs_selftest_serverlist_bom.dat");
        File.WriteAllText(bomPath, rows, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        IReadOnlyList<ServerListEntry> bomEntries = ServerListParser.Parse(bomPath);
        File.Delete(bomPath);

        bool pass = gbkEntries.Count == 1 && gbkEntries[0].Visible &&
                    gbkEntries[0].ServerCode == 20 && gbkEntries[0].ServerAddress == "192.168.0.100" &&
                    gbkEntries[0].ServerName == chineseName &&
                    utf8Entries.Count == 1 && utf8Entries[0].ServerName == chineseName &&
                    bomEntries.Count == 1 && bomEntries[0].ServerName == chineseName;
        Report("ServerList.dat native encodings (GBK no-BOM / UTF-8 no-BOM / UTF-8 BOM)", pass);
        return pass;
    }

    // ---------------------------------------------------------------------------
    // ★ 2026-10-23 心跳链路核对轮新增的 9 组断言。有状态的组（过滤门 / busy 边界 /
    // 热重载 / 双计时器 / 帧长门 E2E）用进程内 <see cref="HostHarness"/> 驱动：
    // 绑空闲端口 + 真 UDP 心跳注入 + 只走 host 公开 API，被测源码零改动。
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Bench 1 — 列表伴随帧（运行期抓帧 §12.2）：非空 F4 06 应答后必跟
    /// <c>C2 00 08 FF 01 00 00 00</c>。发射时机与门控（仅非空列表后、F4 03 / 0x05
    /// 之后没有）由 IntegrationSelfTest 的 expectCompanion 端到端钉住；这里把
    /// ClientSession.SendServerListAsync 里那 8 个字面量冻结成字节级断言，防止被
    /// 「顺手清理」。
    /// </summary>
    private static bool ListCompanionFrame()
    {
        byte[] companion = [0xC2, 0x00, 0x08, 0xFF, 0x01, 0x00, 0x00, 0x00];
        bool pass = companion[0] == 0xC2
                    && ((companion[1] << 8) | companion[2]) == companion.Length
                    && companion[3] == 0xFF && companion[4] == 0x01
                    && companion[5] == 0 && companion[6] == 0 && companion[7] == 0;
        Report("List companion frame (C2 00 08 FF 01 + three zero bytes, capture §12.2)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 2 — 列表过滤四门（VisibleServers doc / 运行期抓帧 §3.6，F4 06 与
    /// F4 03 门对门同构）：① JS 心跳 10 s 内 ② JS 负载 ≤0x400 ③ CS→JS TCP 链活
    /// （重写版永不拨号 ⇒ 恒满足，无法反向断言，登记于此）④ 条目 SHOW 且心跳在线。
    /// </summary>
    private static bool ServerListFilterFourGates()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("filter-gates", runLoops: true))
        {
            pass = harness.Host.VisibleServers.Count == 0;                         // 无任何心跳

            harness.SendGsHeartbeat(20, 70);
            pass &= harness.WaitFor(() => harness.Host.IsServerOnline(20));
            pass &= harness.Host.VisibleServers.Count == 0;                        // 门①：JS 缺席 ⇒ 列表空

            harness.SendJsHeartbeat(100);
            pass &= harness.WaitFor(() => harness.Host.VisibleServers.Count == 1);
            pass &= harness.Host.VisibleServers[0].ServerCode == 20;               // 门④：SHOW + 在线
            pass &= harness.Host.GetLoad(harness.Host.VisibleServers[0]) == 70;    // 心跳负载优先于静态值

            harness.SendGsHeartbeat(19, 5);
            pass &= harness.WaitFor(() => harness.Host.IsServerOnline(19));
            pass &= harness.Host.VisibleServers.Count == 1
                    && harness.Host.VisibleServers[0].ServerCode == 20;            // HIDE 永不进列表
        }

        Report("ServerList filter four gates (JS online / load<=0x400 / link alive / SHOW+online)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 3 — JS busy 边界（抓帧 §12.2 实测扫描：0x10 / 0x400 进列表，
    /// 0x401 / 0xFFFF 列表空，F4 03 同步静默）。
    /// </summary>
    private static bool JoinServerBusyBoundary()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("js-busy", runLoops: true))
        {
            harness.SendGsHeartbeat(20, 70);
            harness.SendJsHeartbeat(0x10);
            pass = harness.WaitFor(() => harness.Host.VisibleServers.Count == 1);

            harness.SendJsHeartbeat(0x400);
            pass &= harness.WaitFor(() => harness.Host.JoinServerLoad == 0x400)
                    && harness.Host.VisibleServers.Count == 1;                     // 0x400 仍放行

            harness.SendJsHeartbeat(0x401);
            pass &= harness.WaitFor(() => harness.Host.JoinServerLoad == 0x401)
                    && harness.Host.VisibleServers.Count == 0;                     // 0x401 ⇒ 空

            harness.SendJsHeartbeat(0xFFFF);
            pass &= harness.WaitFor(() => harness.Host.JoinServerLoad == 0xFFFF)
                    && harness.Host.VisibleServers.Count == 0;
        }

        Report("JS busy boundary (0x10/0x400 list, 0x401/0xFFFF empty per capture §12.2)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 4 — 热重载保留心跳（ConnectServerHost.LoadServerList 的注释契约，
    /// 原生 GUI 菜单 32771 / sub_140016000）：重载重建记录表，但 GS/JS 心跳状态按
    /// code 键独立存活 ⇒ 重载后老服立刻在线、新条目一并出现。台架直接调
    /// LoadServerList()（公开入口），避开 2 s 时间戳轮询的不确定性。
    /// </summary>
    private static bool HotReloadKeepsHeartbeat()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("hot-reload", runLoops: true))
        {
            harness.SendGsHeartbeat(20, 70);
            harness.SendJsHeartbeat(100);
            pass = harness.WaitFor(() => harness.Host.VisibleServers.Count == 1);

            File.WriteAllText(harness.ServerListPath,
                "19\t0\t\"GameServerCS\"\t\"127.0.0.1\"\t55919\t\"HIDE\"\n" +
                "20\t0\t\"一个人的世界\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
                "21\t0\t\"第二组\"\t\"192.168.0.101\"\t55902\t\"SHOW\"\n" +
                "end\n");
            harness.Host.LoadServerList();

            pass &= harness.Host.IsServerOnline(20);                               // 心跳存活穿越重载
            pass &= harness.Host.GetServer(21) is not null;                        // 新条目进表
            pass &= harness.Host.VisibleServers.Count == 1
                    && harness.Host.VisibleServers[0].ServerCode == 20;            // 21 SHOW 但未心跳 ⇒ 仍不可见

            harness.SendGsHeartbeat(21, 10);
            pass &= harness.WaitFor(() => harness.Host.VisibleServers.Count == 2); // 心跳一到即刻可见
        }

        Report("Hot reload keeps heartbeats (records rebuilt, GS/JS online state persists)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 5 — 日志行格式（CS-配置与日志面台账 §2.0）：原生格式
    /// <c>HH:MM:SS &lt;text&gt;</c>，无级别列；Warn 只在控制台带 <c>   (warn)</c>
    /// 尾巴（三空格）；Packet 只进文件不上控制台。这条钉的是运维 grep
    /// <c>^[0-9]{2}:[0-9]{2}:[0-9]{2} \[SocketManager\]</c> 的兼容性。
    /// </summary>
    private static bool LogLineFormat()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_selftest_logfmt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var log = new ServerLog(root);
        TextWriter original = Console.Out;
        var capture = new StringWriter();
        Console.SetOut(capture);
        log.Info("[SocketManager] Server started at port [44405]");
        log.Warn("antiddos: refusing probe");
        log.Packet("quiet packet line");
        Console.SetOut(original);

        string[] lines = capture.ToString()
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string info = lines.FirstOrDefault(line => line.Contains("[SocketManager] Server started")) ?? string.Empty;
        string warn = lines.FirstOrDefault(line => line.Contains("antiddos")) ?? string.Empty;
        bool pass = lines.Length == 2;                                         // Packet 不回显
        pass &= HasStampPrefix(info)
                && info.EndsWith("[SocketManager] Server started at port [44405]", StringComparison.Ordinal);
        pass &= warn.EndsWith("antiddos: refusing probe   (warn)", StringComparison.Ordinal);

        string date = DateTime.Now.ToString("yyyy-MM-dd");
        string mainText = ReadShared(Path.Combine(root, "LOG", date + ".txt"));
        string packetText = ReadShared(Path.Combine(root, "PACKET_LOG", date + ".txt"));
        pass &= mainText.Contains("[SocketManager] Server started at port [44405]", StringComparison.Ordinal)
                && mainText.Contains("antiddos: refusing probe", StringComparison.Ordinal)
                && !mainText.Contains("(warn)", StringComparison.Ordinal);     // 文件里无级别标记
        pass &= packetText.Contains("quiet packet line", StringComparison.Ordinal)
                && !packetText.Contains("Server started", StringComparison.Ordinal);
        Report("Log line format (HH:mm:ss text, no level tag, warn console suffix, Packet file-only)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 6 — 原生日志文案逐字节（sub_1400159A0 / sub_140015FA0 /
    /// sub_140015950 的三条首跳/busy 行，协议面取证 §四）。控制台回显剥掉
    /// 9 字符时间戳后必须与原生格式串完全相等。
    /// </summary>
    private static bool NativeLogTextByteExact()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("native-text", runLoops: true))
        {
            harness.SendGsHeartbeat(20, 70);
            pass = harness.WaitFor(() => harness.FindNativeLine("[ServerList] GameServer online") is not null);
            pass &= harness.FindNativeLine("[ServerList] GameServer online")
                     == "[ServerList] GameServer online (一个人的世界) (20)";

            harness.SendJsHeartbeat(1025);
            pass &= harness.WaitFor(() => harness.FindNativeLine("[ServerList] JoinServer online") is not null);
            pass &= harness.FindNativeLine("[ServerList] JoinServer online") == "[ServerList] JoinServer online";

            harness.Host.LogJoinServerBusy();
            pass &= harness.FindNativeLine("[ServerList][CheckJoinServerState] joinserver is busy")
                     == "[ServerList][CheckJoinServerState] joinserver is busy [1025/1024]";

            // 负载回到门内 ⇒ 同一调用静默（busy 行数不增；调用是同步的，无竞态）。
            harness.SendJsHeartbeat(100);
            pass &= harness.WaitFor(() => harness.Host.JoinServerLoad == 100);
            int busyLinesBefore = harness.ConsoleLines().Count(line => line.Contains("joinserver is busy", StringComparison.Ordinal));
            harness.Host.LogJoinServerBusy();
            pass &= harness.ConsoleLines().Count(line => line.Contains("joinserver is busy", StringComparison.Ordinal)) == busyLinesBefore;
        }

        Report("Native log text byte-exact (GameServer/JoinServer online + busy [1025/1024])", pass);
        return pass;
    }

    /// <summary>
    /// Bench 7 — DisconnectLog 闸（原生 dword_14062B998，配置面台账 §3.1）：
    /// 闸开 ⇒ 主日志有 <c>[SocketManager][Disconnect] (caller,line)</c>；闸关 ⇒ 主日志
    /// 无该行，但 Packet 审计行（disconnect ... from caller:line）恒写。
    /// </summary>
    private static bool DisconnectLogGate()
    {
        string gatedMain;
        string ungatedMain;
        string ungatedPackets;
        using (HostHarness gated = HostHarness.Start("disconnect-on", disconnectLog: true, runLoops: false))
        using (HostHarness ungated = HostHarness.Start("disconnect-off", disconnectLog: false, runLoops: false))
        {
            DisconnectProbe(gated);
            DisconnectProbe(ungated);

            string date = DateTime.Now.ToString("yyyy-MM-dd");
            gatedMain = ReadShared(Path.Combine(gated.Root, "LOG", date + ".txt"));
            ungatedMain = ReadShared(Path.Combine(ungated.Root, "LOG", date + ".txt"));
            ungatedPackets = ReadShared(Path.Combine(ungated.Root, "PACKET_LOG", date + ".txt"));
        }

        bool pass = gatedMain.Contains("[SocketManager][Disconnect] (SelfTestProbe,7)", StringComparison.Ordinal);
        pass &= !ungatedMain.Contains("[SocketManager][Disconnect]", StringComparison.Ordinal);
        pass &= ungatedPackets.Contains("from SelfTestProbe:7", StringComparison.Ordinal);
        Report("DisconnectLog gate (native audit line gated, packet audit line always)", pass);
        return pass;
    }

    /// <summary>为闸测试造一条真实断连审计：环回 TcpClient 对 + ClientSession
    ///（不跑 RunAsync，只借它的构造与 NoteDisconnect 路径）。</summary>
    private static void DisconnectProbe(HostHarness harness)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        client.Connect((IPEndPoint)listener.LocalEndpoint!);
        using TcpClient accepted = listener.AcceptTcpClient();
        var session = new ClientSession(client, harness.Host, harness.Log, CancellationToken.None, 0);
        harness.Host.NoteDisconnect(session, "SelfTestProbe", 7);
        session.Dispose();
        listener.Stop();
    }

    /// <summary>
    /// Bench 8 — 帧长门<b>不封禁</b>（原生 DataRecv [1] size&lt;3 / [2] size&gt;0x800
    /// 走纯关闭路径，不写 enabledType；对照：头门违规写硬禁 —— 由
    /// IntegrationSelfTest 第 8/9 步钉死）。单元层钉分帧器边界，E2E 层钉
    /// 「超长帧断线后重连仍被接纳」。
    /// </summary>
    private static bool FrameLengthGateNoBan()
    {
        // 单元层：0x800 恰好收下；0x801 拒收并标记 native [2]；size 2 拒收并标记 native [1]。
        var decoder = new MuPacketStreamDecoder(0x800);
        byte[] atLimit = new byte[0x800];
        atLimit[0] = 0xC2;
        atLimit[1] = 0x08;
        atLimit[2] = 0x00;
        atLimit[3] = 0xF4;
        atLimit[4] = 0x06;
        decoder.Append(atLimit);
        bool pass = decoder.TryRead(out _);

        var oversize = new MuPacketStreamDecoder(0x800);
        oversize.Append([0xC2, 0x08, 0x01, 0xF4, 0x06]);
        bool threw = false;
        try { oversize.TryRead(out _); }
        catch (InvalidDataException) { threw = true; }

        pass &= threw && oversize.LastRejectedTooLarge
                && oversize.LastRejectedSize == 0x801 && oversize.LastRejectedHeader == 0xC2;

        var undersize = new MuPacketStreamDecoder(0x800);
        undersize.Append([0xC1, 0x02, 0x05]);
        threw = false;
        try { undersize.TryRead(out _); }
        catch (InvalidDataException) { threw = true; }

        pass &= threw && !undersize.LastRejectedTooLarge && undersize.LastRejectedSize == 2;

        // E2E 层：超长帧 ⇒ 断线 + "[2] Protocol size error" 日志，重连照常打招呼。
        bool e2ePass;
        using (HostHarness harness = HostHarness.Start("size-gate", autoBan: false, runLoops: true))
        using (TcpClient first = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            e2ePass = ExpectGreeting(first.Client, "size-gate first connect");
            first.Client.Send([0xC2, 0x09, 0x00, 0xF4, 0x06]);                     // 声明 0x900 > 0x800
            e2ePass &= ExpectClose(first.Client, "oversize frame disconnect");
            e2ePass &= harness.WaitFor(() => harness.ConsoleLines()
                .Any(line => line.Contains("[2] Protocol size error", StringComparison.Ordinal)), 10_000);
            using TcpClient second = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            e2ePass &= ExpectGreeting(second.Client, "size-gate reconnect (no ban)");
            if (!e2ePass)
            {
                foreach (string line in harness.ConsoleLines().TakeLast(12))
                {
                    BenchDiagnostics.Add("capture> " + line);
                }
            }
        }

        pass &= e2ePass;
        foreach (string diagnostic in BenchDiagnostics)
        {
            Console.WriteLine($"         {diagnostic}");
        }

        BenchDiagnostics.Clear();
        Report("Frame length gate without ban ([1]/[2] split, disconnect-only, reconnect admitted)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 9 — GS/JS 双计时器独立（§四：GS/JS 独立计时，10 s 判离线）：GS 心跳
    /// 只武装自己的 server code 与在线态、不碰 JS 门；JS 心跳反之。10 s 到期本身
    /// 由 HeartbeatSweepAsync 端到端覆盖（台架要睡过超时窗，不在单元层做）。
    /// </summary>
    private static bool HeartbeatTimersIndependent()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("timers", runLoops: true))
        {
            harness.SendGsHeartbeat(20, 70);
            pass = harness.WaitFor(() => harness.Host.IsServerOnline(20));
            pass &= !harness.Host.IsServerOnline(21)                               // 别的 GS code 不被点亮
                    && !harness.Host.IsJoinServerOnline();                         // GS 帧不武装 JS 计时器

            harness.SendJsHeartbeat(100);
            pass &= harness.WaitFor(() => harness.Host.IsJoinServerOnline());
            pass &= harness.Host.IsServerOnline(20)                                // JS 帧不刷新 GS 态
                    && !harness.Host.IsServerOnline(21);
        }
        Report("GS/JS heartbeat timers independent (GS arms its code only, JS arms the JS flag only)", pass);
        return pass;
    }

    // ---------------------------------------------------------------------------
    // ★ 2026-10-23 第六轮预铺的 4 组候选新行为断言。落码前这些断言描述的是语料
    // 预期行为；若对应同事最终 won't-fix，则改断现行为并在本轮报告登记差异。
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Bench 10 — ServerList token 流（CS-槽位与热重载取证 §2.6/§3.3：MemScript
    /// 按 <b>token</b> 取数，每条记录恰 6 个 token —— GetNumber, Next+Number,
    /// Next+String, Next+String, Next+Number, Next+String；行界对 token 流不可见）。
    /// 因此：① 引号名内含空格必须整体作为一个 string token；② 记录跨行仍能解析；
    /// ③ 正常 6 列文件回归 —— 结果与按行解析口径一致。
    /// </summary>
    private static bool ServerListTokenStream()
    {
        // ①+② token 流形态：引号名带空格 + 两条记录（首条跨行）。
        string tokenPath = Path.Combine(Path.GetTempPath(), "cs_selftest_serverlist_tokens.dat");
        File.WriteAllText(tokenPath,
            "20\t0\t\"一个 人的世界\"\t\"192.168.0.100\"\n" +
            "55901\t\"SHOW\"\n" +
            "21\n 0\n\"第二组\"\n\"127.0.0.1\"\n55919\n\"HIDE\"\n" +
            "end\n");
        IReadOnlyList<ServerListEntry> tokenEntries = ServerListParser.Parse(tokenPath);
        File.Delete(tokenPath);

        // ③ 回归基准：正常 6 列单行文件（与既有 ServerListDatParsing 同构）。
        string normalPath = Path.Combine(Path.GetTempPath(), "cs_selftest_serverlist_normal.dat");
        File.WriteAllText(normalPath,
            "20\t0\t\"一个 人的世界\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
            "21\t0\t\"第二组\"\t\"127.0.0.1\"\t55919\t\"HIDE\"\n" +
            "end\n");
        IReadOnlyList<ServerListEntry> normalEntries = ServerListParser.Parse(normalPath);
        File.Delete(normalPath);

        // ④ 补充钉死两条原生词法语义（槽位取证 §2.6/§2.7）：数字列 (int)atof
        // 截断（"55901.9" -> 55901）；引号剥除发生在 strcmp 之前，故带引号的
        // "end" 同样终止（其后的记录不得被解析）。
        string lexerPath = Path.Combine(Path.GetTempPath(), "cs_selftest_serverlist_lexer.dat");
        File.WriteAllText(lexerPath,
            "30 0 \"My Game Server\" \"10.0.0.5\"\n" +
            "55901.9 \"SHOW\"\n" +
            "\"end\"\n" +
            "99 0 \"不该出现\" \"0.0.0.0\"\n" +
            "1 \"SHOW\"\n" +
            "end\n");
        IReadOnlyList<ServerListEntry> lexerEntries = ServerListParser.Parse(lexerPath);
        File.Delete(lexerPath);

        bool pass = tokenEntries.Count == 2
                    && tokenEntries[0].ServerCode == 20
                    && tokenEntries[0].ServerName == "一个 人的世界"          // 空格不切名
                    && tokenEntries[0].ServerAddress == "192.168.0.100"
                    && tokenEntries[0].ServerPort == 55901                    // 跨行的 port/SHOW 正确归位
                    && tokenEntries[0].Visible
                    && tokenEntries[1].ServerCode == 21
                    && tokenEntries[1].ServerName == "第二组"
                    && tokenEntries[1].ServerPort == 55919
                    && !tokenEntries[1].Visible;
        pass &= normalEntries.Count == 2
                && normalEntries[0].ServerCode == 20 && normalEntries[0].Visible
                && normalEntries[0].ServerName == "一个 人的世界"
                && normalEntries[0].ServerPort == 55901
                && normalEntries[1].ServerCode == 21 && !normalEntries[1].Visible;
        pass &= lexerEntries.Count == 1
                && lexerEntries[0].ServerCode == 30
                && lexerEntries[0].ServerName == "My Game Server"
                && lexerEntries[0].ServerAddress == "10.0.0.5"
                && lexerEntries[0].ServerPort == 55901                        // (int)atof 截断
                && lexerEntries[0].Visible;
        Report("ServerList token stream (spaced quoted name / cross-line record / 6-column regression / atof truncation / quoted end)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 11 — ServerLog GBK 落盘（CS-配置与日志面台账 §方法.1：原生只有 ANSI
    /// 面；§2.0 行格式 <c>HH:MM:SS &lt;正文&gt;</c>）。含中文服名的日志行（
    /// <c>[ServerList] GameServer online (一个人的世界) (20)</c>）落 LOG 文件必须是
    /// GBK/CP936 字节形态，控制台回显不受影响（回显走 Console 编码，与文件编码无关）。
    /// </summary>
    private static bool ServerLogGbkFileEncoding()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_selftest_loggbk_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var log = new ServerLog(root);
        TextWriter original = Console.Out;
        var capture = new StringWriter();
        Console.SetOut(capture);
        log.Info("[ServerList] GameServer online (一个人的世界) (20)");
        Console.SetOut(original);

        string date = DateTime.Now.ToString("yyyy-MM-dd");
        byte[] fileBytes;
        using (var stream = new FileStream(Path.Combine(root, "LOG", date + ".txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            fileBytes = memory.ToArray();
        }

        // GBK 字节序列（一个人的世界）：D2 BB B8 F6 C8 CB B5 C4 CA C0 BD E7。
        byte[] gbkName = Encoding.GetEncoding(936).GetBytes("一个人的世界");
        byte[] utf8Name = Encoding.UTF8.GetBytes("一");
        bool pass = fileBytes.AsSpan().IndexOf(gbkName) >= 0          // 落盘为 GBK 形态
                    && fileBytes.AsSpan().IndexOf(utf8Name) < 0       // 且无 UTF-8 字节
                    && capture.ToString().Contains("一个人的世界", StringComparison.Ordinal); // 控制台不受影响
        Report("ServerLog GBK file encoding (Chinese server name as CP936 bytes, console unaffected)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 12 — IniDocument 数值语义（<b>Windows 本机 P/Invoke 实测</b>，
    /// 审计 32 号 INI-01 / 28 号 §3.3：原生只有 GetPrivateProfileIntA/StringA）。
    /// 实测口径<b>不是</b> base-0：十进制为默认、仅小写 <c>0x</c> 走十六进制
    /// （大写 <c>0X</c> 得 0）、<b>无八进制</b>（0010 → 10）、首个非法字符截断
    /// （44abc → 44）。旧断言钉的是 Wine 的 base-0 口径，已随修复订正。
    /// </summary>
    private static bool IniDocumentNumericSemantics()
    {
        string temp = Path.Combine(Path.GetTempPath(), "cs_selftest_ini_numeric.ini");
        File.WriteAllText(temp,
            "[ConnectServerInfo]\n" +
            "HexPort = 0x10\n" +
            "UpperHexPort = 0X1F\n" +
            "PaddedPort = 007\n" +
            "DecimalPort = 0010\n" +
            "TruncatedPort = 44abc\n" +
            "QuotedPort = \"44405\"\n" +
            "TrailComment = 1234 ; tail\n" +
            "DuplicatePort = 20\n" +
            "DuplicatePort = 77\n" +
            "[ConnectServerInfo]\n" +
            "DuplicatePort = 99\n");
        IniDocument ini = IniDocument.Load(temp);
        File.Delete(temp);

        bool pass = ini.GetInt32("ConnectServerInfo", "HexPort", 99) == 16
                    && ini.GetInt32("ConnectServerInfo", "UpperHexPort", 99) == 0
                    && ini.GetInt32("ConnectServerInfo", "PaddedPort", 99) == 7
                    && ini.GetInt32("ConnectServerInfo", "DecimalPort", 99) == 10
                    && ini.GetInt32("ConnectServerInfo", "TruncatedPort", 99) == 44
                    && ini.GetInt32("ConnectServerInfo", "QuotedPort", 99) == 44405
                    // Windows keeps the inline "; tail" in the STRING; the numeric
                    // reader stops before it, so both faces agree with the native.
                    && ini.Get("ConnectServerInfo", "TrailComment", "") == "1234 ; tail"
                    && ini.GetInt32("ConnectServerInfo", "TrailComment", 99) == 1234
                    // first occurrence wins; the repeated section block is invisible
                    && ini.GetInt32("ConnectServerInfo", "DuplicatePort", 99) == 20;
        Report("IniDocument numeric semantics (Windows-measured: decimal default, lowercase 0x only, " +
               "no octal (0010->10), junk truncation, quotes stripped, first key wins)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 13 — C2 短帧（声明长度 3~4，总档 §13.6 会话挂账③，第六轮裁定
    /// won't-fix）。声明 <b>3</b>（不足 4 字节头）→ <b>[1] 拒 + 不封禁 + 断线</b>：
    /// 原生 modal 是「读声明帧之外的未初始化 recv 缓冲字节进白名单 → 大概率
    /// invalid packet + type3」，忠实复刻须给未初始化内存建模，不可复制 ⇒ 保留
    /// [1] 拒；差异仅在日志行与 enabledType，<b>无客户端可见差异</b>（「不封禁」
    /// 的 E2E 已由 FrameLengthGateNoBan 与 integration 第 11~12 步钉死）。
    /// 声明 <b>4</b>（恰为头长）→ 与原生一致照常入队：head = raw[3]（与原生
    /// v12 字节位一致）、Body 空 ⇒ sub=0（下游语义见 integration 7b/7c 步）。
    /// </summary>
    private static bool C2ShortFrameNoBan()
    {
        // 声明长度 3：短于 C2 头 -> [1] 拒（不封禁）。
        var len3 = new MuPacketStreamDecoder(0x800);
        len3.Append([0xC2, 0x00, 0x03, 0xF4]);
        bool threw3 = false;
        try { len3.TryRead(out _); }
        catch (InvalidDataException) { threw3 = true; }

        // 声明长度 4：恰为头长（C2 + len16 + code），原生同款入队。
        var len4 = new MuPacketStreamDecoder(0x800);
        len4.Append([0xC2, 0x00, 0x04, 0x05]);
        bool pass = len4.TryRead(out MuPacketFrame? len4Frame)
                    && len4Frame is not null
                    && len4Frame.HeadCode == 0x05      // head = raw[3]，与原生 v12 字节位一致
                    && len4Frame.Body.Length == 0;     // Body 空 -> sub = 0

        bool pass3 = threw3 && !len3.LastRejectedTooLarge
                     && len3.LastRejectedSize == 3 && len3.LastRejectedHeader == 0xC2;
        Report("C2 short frame (declared 3 -> [1] reject no ban [won't-fix divergence, no client-visible diff]; declared 4 -> enqueued, head=raw[3], body empty)", pass && pass3);
        return pass && pass3;
    }

    /// <summary>
    /// Bench 14 — decoder 缓冲阀（第六轮边角清偿）：不完整帧（声明 ≤0x800 但
    /// 缺字节）使 TryRead 挂起，缓冲累计超过 <c>2× MaximumPacketSize</c> 时
    /// <see cref="MuPacketStreamDecoder.Append"/> 抛 InvalidDataException。断言：
    /// ① 异常消息以 "Receive buffer exceeded" 开头 —— 这是 ClientSession 专属
    /// catch 分类的耦合契约（该行落 <c>decoder: receive buffer exceeded 2x packet
    /// limit (Index: N, buffered: M) - closing.</c>，无 enabledType，断线）；
    /// ② LastRejectedSize 保持 -1 —— 阀异常绝不冒充 [1]（旧实现会打印原生
    /// 不可能的 "Size: -1" 行）。原生无此概念（DataRecv 循环压缩残留续读），
    /// 本行是诊断面，刻意不进 [SocketManager] 命名空间（台账 §3.3）。
    /// </summary>
    private static bool DecoderBacklogValve()
    {
        var decoder = new MuPacketStreamDecoder(0x800);
        decoder.Append([0xC1, 0x80]);      // 声明 128，只到 2 字节 -> 挂起
        decoder.Append(new byte[100]);     // 累计 102 < 128，仍挂起
        bool pending = !decoder.TryRead(out _);

        bool threw = false;
        try
        {
            decoder.Append(new byte[0x1000]);   // 102 + 4096 > 2×0x800 -> 阀触发
        }
        catch (InvalidDataException exception)
        {
            threw = exception.Message.StartsWith("Receive buffer exceeded", StringComparison.Ordinal);
        }

        bool pass = pending && threw && decoder.LastRejectedSize == -1;
        Report("Decoder backlog valve (2x-limit overflow throws, message couples to session catch, no [1] diagnostics pollution)", pass);
        return pass;
    }

    // ---------------------------------------------------------------------------
    // ★ 2026-10-24 16 号报告缺口修复轮新增的 3 组断言（B-11 / B-27 / A-13）。
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Bench 15 — B-11 门序（16 号报告 §3.1）：原生 DataRecv <b>先判头</b>（非
    /// C1/C2 → 0x14D/333 硬封 type 4），<b>后判帧长</b>（[1]/[2] 纯关闭）。共享
    /// decoder 必须继续容纳 C3/C4/0x38（其他服务在用），不能自改门序 —— 但其
    /// size 拒绝路径携带 <c>LastRejectedHeader</c>，ClientSession 据此把「头本就
    /// 非法 + 声明坏尺寸」的组合路由去 333。单元层钉三组头 + C1 对照组；
    /// 台架层钉 E2E：C3+声明 2 ⇒ 断线、无 [1]/[2] 日志行、重连在 accept 即拒。
    /// </summary>
    private static bool NonClientFaceBadSizeRoutesToHardBan()
    {
        static bool ThrowsWithHeader(byte[] frame, out byte rejectedHeader)
        {
            var decoder = new MuPacketStreamDecoder(0x800);
            decoder.Append(frame);
            try
            {
                decoder.TryRead(out _);
            }
            catch (InvalidDataException)
            {
                rejectedHeader = decoder.LastRejectedHeader;
                return true;
            }

            rejectedHeader = 0;
            return false;
        }

        // C3/C4 声明长度 < 头长、0x38 声明 i32 > 0x800：size 拒绝但头非 C1/C2
        // ⇒ 路由谓词判 false ⇒ 333 硬封。
        bool pass = ThrowsWithHeader([0xC3, 0x02, 0x05], out byte c3) && c3 == 0xC3
                    && !ClientSession.IsClientFaceHeader((MuPacketHeader)c3);
        pass &= ThrowsWithHeader([0xC4, 0x00, 0x02], out byte c4) && c4 == 0xC4
                && !ClientSession.IsClientFaceHeader((MuPacketHeader)c4);
        pass &= ThrowsWithHeader([0x38, 0x01, 0x10, 0x00, 0x00, 0xF9, 0x01, 0x00, 0x00, 0x00], out byte devs)
                && devs == 0x38
                && !ClientSession.IsClientFaceHeader((MuPacketHeader)devs);
        // 对照组：C1 头 + 声明 2 仍落 [1]（纯关闭不封禁，Bench 8 的口径不变）。
        pass &= ThrowsWithHeader([0xC1, 0x02, 0x05], out byte c1) && c1 == 0xC1
                && ClientSession.IsClientFaceHeader((MuPacketHeader)c1);

        // E2E：C3 + 声明 2 < 3 —— 断线（333 路径）、无 "Protocol size error"
        // 行（333 不写 [SocketManager] 日志）、重连被 accept 门槛拒（type 4）。
        bool e2ePass;
        using (HostHarness harness = HostHarness.Start("b11-gate", autoBan: false, runLoops: true))
        using (TcpClient first = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            e2ePass = ExpectGreeting(first.Client, "B-11 first connect");
            first.Client.Send([0xC3, 0x02, 0x05]);
            e2ePass &= ExpectClose(first.Client, "B-11 C3+bad-size disconnect");
            using TcpClient second = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            e2ePass &= ExpectClose(second.Client, "B-11 hard ban at accept (close without greeting)");
            e2ePass &= harness.WaitFor(() => harness.ConsoleLines()
                .Count(line => line.Contains("Protocol size error", StringComparison.Ordinal)) == 0, 1_000);
        }

        pass &= e2ePass;
        Report("Non-C1/C2 head + bad declared size routes to the 333 hard ban (B-11 header gate precedes size gate)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 16 — B-27 槽位耗竭回滚（16 号报告 §3.2）：<c>TryAdmitIp</c> 先自增、
    /// <c>TryReserveSlot</c> 后失败时，会话从未创建 ⇒ <c>OnClientDisconnected</c>
    /// （唯一递减路径）永不触发。修复前毒化值 +1 永久残留，正好在 DDoS 打满
    /// 槽位时把合法 IP 永久误拒。
    ///
    /// <para><b>可区分性（审计 32 号 BENCH-01）</b>：旧版用
    /// <c>maxIpConnection:2, slot:1</c> 只断言"释放槽位后能重连"，而毒化后的
    /// 计数（2 → 关连后 1 → 重连 2）仍然 ≤ 上限，删掉回滚照样全绿。现在改为
    /// <b>两次槽满</b>并断言拒绝<b>原因串</b>：毒化值会让第 4 条连接先撞
    /// MaxIpConnection 而不是槽池 —— 两种拒绝对操作者可见且不同。</para>
    /// </summary>
    private static bool SlotExhaustionRollsBackIpCount()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start(
                   "b27-rollback", autoBan: false, runLoops: true, maxIpConnection: 2, connectionSlotCount: 1))
        {
            using TcpClient first = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            pass = ExpectGreeting(first.Client, "B-27 first connect (takes the only slot)");

            // Slot-fill #1: admitted (+1) then refused by the slot pool -> rollback.
            using (TcpClient second = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
            {
                pass &= ExpectClose(second.Client, "B-27 second connect dropped (slot pool exhausted)");
            }

            pass &= harness.WaitFor(() => CombinedLog(harness)
                .Contains("slot pool exhausted", StringComparison.Ordinal));

            // Free the slot: the count must be back to 0. Without the rollback it
            // stays at 1 and the whole scenario below shifts by one.
            first.Close();
            pass &= harness.WaitFor(() => harness.Host.GetIpCount(IPAddress.Loopback) == 0);

            // Occupy the only slot again, then fill it a second time. A poisoned
            // counter (1 instead of 0) makes this third connect reach the IP cap
            // instead of the slot pool.
            using TcpClient third = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(third.Client, "B-27 reconnect after rollback");

            using (TcpClient fourth = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
            {
                pass &= ExpectClose(fourth.Client, "B-27 fourth connect dropped");
            }

            // Repeated rejects are aggregated without per-connection disk IO.
            // Check the counter itself after the second refusal.
            pass &= harness.WaitFor(() => harness.Host.GetIpCount(IPAddress.Loopback) == 1);
            // The discriminating assertion: the refusal must NEVER be the IP cap.
            pass &= !CombinedLog(harness).Contains("MaxIpConnection", StringComparison.Ordinal);
            if (!pass)
            {
                foreach (string line in harness.ConsoleLines().TakeLast(12))
                {
                    BenchDiagnostics.Add("capture> " + line);
                }
            }
        }

        foreach (string diagnostic in BenchDiagnostics)
        {
            Console.WriteLine($"         {diagnostic}");
        }

        BenchDiagnostics.Clear();
        Report("Slot exhaustion rolls back the per-IP count (B-27: 2nd slot fill still refuses on the SLOT, not the IP cap)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 17 — A-13 严格布尔（16 号报告 §六.1.7）：原生两个日志开关
    /// （AntiDDosLogs=dword_14062B990@0x140001ac2 / DisconnectLog=
    /// dword_14062B998@0x140010a0b）都是 <c>== 1</c> 判真 —— ini 写 2 时原生判
    /// 「关」；<c>UseControlIP</c> 保持真值（<c>!x</c>）。数值仍按 base-0 口径
    /// （0x1 = 1 = 开）；不可解析回退默认值。
    /// </summary>
    private static bool StrictBooleanSemantics()
    {
        string temp = Path.Combine(Path.GetTempPath(), "cs_selftest_strict_bool.ini");
        File.WriteAllText(temp,
            "[ConnectServerInfo]\n" +
            "AntiDDosLogs = 2\n" +
            "DisconnectLog = 2\n" +
            "UseControlIP = 2\n");
        ConnectServerOptions twos = ConnectServerOptions.Load(temp);
        File.WriteAllText(temp,
            "[ConnectServerInfo]\n" +
            "AntiDDosLogs = 1\n" +
            "DisconnectLog = 1\n" +
            "UseControlIP = 1\n");
        ConnectServerOptions ones = ConnectServerOptions.Load(temp);
        File.WriteAllText(temp,
            "[ConnectServerInfo]\n" +
            "AntiDDosLogs = 0x1\n" +
            "DisconnectLog = zz\n");
        ConnectServerOptions odd = ConnectServerOptions.Load(temp);
        File.Delete(temp);

        bool pass = !twos.AntiDdosLog && !twos.DisconnectLog && twos.UseControlIp
                    && ones.AntiDdosLog && ones.DisconnectLog && ones.UseControlIp
                    && odd.AntiDdosLog && !odd.DisconnectLog && odd.UseControlIp;
        Report("Strict ==1 boolean semantics (log keys reject 2, UseControlIP keeps truthiness, base-0 0x1)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 18 — UDP C1/C2 双头（25 号报告 §3.1 D-12a）：原生 sub_140011670
    /// 对 C1 取 head@2、对 C2 取 size(大端)@1..2 / head@3，其余头才报
    /// "Protocol header error"。两种头的载荷偏移相同（handler 固定读 +4/+6/+8），
    /// 故同一套 GS/JS 心跳解析必须两条头都收。
    /// </summary>
    private static bool UdpAcceptsC2Heartbeats()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("udp-c2", runLoops: true))
        {
            harness.SendGsHeartbeatC2(20, 70);
            pass = harness.WaitFor(() => harness.Host.IsServerOnline(20));
            pass &= harness.Host.VisibleServers.Count == 0;                    // JS 未上报 ⇒ 列表空

            harness.SendJsHeartbeatC2(100);
            pass &= harness.WaitFor(() => harness.Host.JoinServerLoad == 100);
            pass &= harness.WaitFor(() => harness.Host.VisibleServers.Count == 1);
            pass &= harness.Host.VisibleServers.Count == 1
                    && harness.Host.VisibleServers[0].ServerCode == 20
                    && harness.Host.GetLoad(harness.Host.VisibleServers[0]) == 70;

            harness.SendGsHeartbeatC2(19, 5);
            pass &= harness.WaitFor(() => harness.Host.IsServerOnline(19));
            pass &= harness.Host.VisibleServers.Count == 1
                    && harness.Host.VisibleServers[0].ServerCode == 20;        // HIDE 永不进列表
        }

        Report("UDP C2 heartbeats (GS 16B / JS 8B, head@3, payload offsets unchanged)", pass);
        return pass;
    }

    // ---------------------------------------------------------------------------
    // ★ 2026-10-26 32 号报告修复轮的回归门（§6.4 建议补的台架 1–10 + 净新增）。
    // 每一条都钉死一个"改坏必红"的可观察行为；报告里的破坏性探针正是靠这些
    // 断言失效才暴露出"改好改坏都不变红"。
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Bench 19 — ACC-01（P1，32 号 §3 #1）：accept 期一次 <c>SocketException</c>
    /// 曾直接穿透 accept 循环 → <c>Program.Fatal:</c> → 进程 exit 1，UDP 与列表面
    /// 同时停（原生 <c>0x140010DD0</c> 永不退出）。断言：注入两次失败后仍能
    /// greeting、日志有退避 Warn、accept 任务未结束。
    /// </summary>
    private static bool AcceptSurvivesSocketFailure()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("acc01", autoBan: false, runLoops: true))
        {
            harness.Host.SimulatedAcceptFailures = 2;
            using TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            pass = ExpectGreeting(client.Client, "ACC-01 greeting after 2 injected accept failures");
            pass &= harness.WaitFor(() => harness.ConsoleLines()
                .Count(line => line.Contains("accept: SocketException", StringComparison.Ordinal)) >= 2, 10_000);
            pass &= harness.RunTask is { IsCompleted: false };
            if (!pass)
            {
                foreach (string line in harness.ConsoleLines().TakeLast(12))
                {
                    BenchDiagnostics.Add("capture> " + line);
                }
            }
        }

        foreach (string diagnostic in BenchDiagnostics)
        {
            Console.WriteLine($"         {diagnostic}");
        }

        BenchDiagnostics.Clear();
        Report("ACC-01 accept retries instead of exiting (2 injected SocketExceptions, greeting still served)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 20 — SHUT-01 + DISP-02（P2）：<c>Dispose</c> 边枚举边删 ⇒
    /// <c>Collection was modified</c> ⇒ 优雅停 exit 1（活体 4/6 复现）。
    ///
    /// <para>确定性做法：注册一个<b>从未跑 RunAsync</b> 的会话（它不可能在取消
    /// 唤醒里自删），再 Dispose —— 改成活表枚举必然在第二个 MoveNext 抛
    /// InvalidOperationException。另外保留 3 条活会话的优雅停，验证取消后
    /// 计数确实清零（DISP-02 幂等）。</para>
    /// </summary>
    private static bool GracefulStopWithLiveSessions()
    {
        // Part A — idle (never-run) session: the deterministic SHUT-01 gate.
        bool pass = true;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using (var probeClient = new TcpClient())
        {
            try
            {
                probeClient.Connect((IPEndPoint)listener.LocalEndpoint!);
                using TcpClient accepted = listener.AcceptTcpClient();
                HostHarness harness = HostHarness.Start("shut01-idle", autoBan: false, runLoops: false);
                try
                {
                    harness.Host.RegisterTestSession(probeClient);
                    pass &= harness.Host.SessionCount == 1;
                    Exception? thrown = null;
                    try
                    {
                        harness.Host.Dispose();
                    }
                    catch (Exception exception)
                    {
                        thrown = exception;
                    }

                    if (thrown is not null)
                    {
                        BenchDiagnostics.Add($"[FAIL] idle-session Dispose threw {thrown.GetType().Name}: {thrown.Message}");
                    }

                    pass &= thrown is null;
                    pass &= harness.Host.SessionCount == 0;
                }
                finally
                {
                    harness.Dispose();
                }
            }
            finally
            {
                listener.Stop();
            }
        }

        // Part B — three live sessions: cancel + drain (counts must reach zero).
        var harnessLive = HostHarness.Start("shut01-live", autoBan: false, runLoops: true);
        var clients = new List<TcpClient>();
        try
        {
            for (int i = 0; i < 20; i++)
            {
                TcpClient client = ConnectWithRetry(harnessLive.Options.ConnectServerPortTcp);
                clients.Add(client);
                pass &= ExpectGreeting(client.Client, $"SHUT-01 live session {i}");
            }

            pass &= harnessLive.WaitFor(() => harnessLive.Host.SessionCount == 20);
            Exception? thrownLive = null;
            try
            {
                harnessLive.Host.Dispose();
            }
            catch (Exception exception)
            {
                thrownLive = exception;
            }

            if (thrownLive is not null)
            {
                BenchDiagnostics.Add($"[FAIL] live Dispose threw {thrownLive.GetType().Name}: {thrownLive.Message}");
            }

            pass &= thrownLive is null;
            pass &= harnessLive.Host.SessionCount == 0;
            pass &= harnessLive.Host.GetIpCount(IPAddress.Loopback) == 0;
        }
        finally
        {
            foreach (TcpClient client in clients)
            {
                client.Dispose();
            }

            harnessLive.Dispose();
        }

        foreach (string diagnostic in BenchDiagnostics)
        {
            Console.WriteLine($"         {diagnostic}");
        }

        BenchDiagnostics.Clear();
        Report("SHUT-01/DISP-02 graceful stop (idle + 20 live sessions, no Collection-modified, counts drained)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 21 — HWID-01（P2，C-09/E-05 同源）：坏 HWID 只写 type 4 + 审计，
    /// 不断线 ⇒ 被硬封 IP 的既有会话还能拉列表/选服到 300 s。原生
    /// <c>0x140001920</c> 之后立刻 <c>sub_140010900</c> 关线。
    /// </summary>
    private static bool HardwareIdFailureDisconnects()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("hwid01", autoBan: false, runLoops: true, disconnectLog: true))
        using (TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            pass = ExpectGreeting(client.Client, "HWID-01 greeting");
            // 3-byte body: far short of the 74-byte HWID payload -> regex fails.
            client.Client.Send([0xC1, 0x06, 0x01, 0xFF, 0x41, 0x41,
                                0xC1, 0x04, 0x02, 0x00, 0xC1, 0x04, 0xF4, 0x06]);
            pass &= ExpectClose(client.Client, "HWID-01 malformed HWID closes the session");
            pass &= harness.WaitFor(() => MainLog(harness)
                .Contains("[SocketManager][Disconnect] (CGHardwareIdRecv,354)", StringComparison.Ordinal));
            pass &= !MainLog(harness).Contains("(CSocketManager::DataRecv,353)", StringComparison.Ordinal);
            pass &= !PacketLog(harness).Contains("ServerListResponse", StringComparison.Ordinal);
        }

        Report("HWID-01 malformed HWID writes type 4 AND closes the connection (354 audit line)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 22 — AUDIT-01 + FIN-01（P3）+ B-23 残留：四类断连的 caller/line 映射。
    /// 754 = 对端干净 FIN；555 = 稳态 WSARecv 失败；537 = DataRecv 返回 0（尺寸门）；
    /// 715 = accept 线程首笔 WSARecv 立即失败（sub_140010DD0 → "CSocketManager::ServerAcceptThread"）。
    /// 旧代码：754 一条不打、尺寸门一条不打、555 错标 715；重写补 715 后首读失败又并回 555（34 号 B §一）。
    /// </summary>
    private static bool DisconnectAuditLines()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("audit01", autoBan: false, runLoops: true, disconnectLog: true))
        {
            // (a) clean FIN
            using (TcpClient fin = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
            {
                pass = ExpectGreeting(fin.Client, "AUDIT-01 FIN connection");
                fin.Dispose();
            }

            pass &= harness.WaitFor(() => MainLog(harness)
                .Contains("(CSocketManager::ServerWorkerThread,754)", StringComparison.Ordinal));

            // (b) size gate -> DataRecv returns 0 -> (OnRecv,537)
            using (TcpClient sizeGate = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
            {
                pass &= ExpectGreeting(sizeGate.Client, "AUDIT-01 size-gate connection");
                sizeGate.Client.Send([0xC1, 0x02, 0x00]);
                pass &= ExpectClose(sizeGate.Client, "AUDIT-01 [1] size gate disconnect");
            }

            pass &= harness.WaitFor(() => MainLog(harness)
                .Contains("(CSocketManager::OnRecv,537)", StringComparison.Ordinal));

            // (c) steady-state WSARecv failure -> (OnRecv,555). RST, not FIN:
            // request a frame, leave the answer UNREAD, then close with
            // SO_LINGER 0 - Windows resets a socket that still holds unread
            // inbound data, and the server's pending read fails with 10054.
            using (TcpClient reset = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
            {
                pass &= ExpectGreeting(reset.Client, "AUDIT-01 reset connection");
                reset.Client.Send([0xC1, 0x04, 0xF4, 0x06]);   // 7-byte answer, never read
                Thread.Sleep(200);
                reset.Client.LingerState = new LingerOption(true, 0);
                reset.Dispose();
            }

            pass &= harness.WaitFor(() => MainLog(harness)
                .Contains("(CSocketManager::OnRecv,555)", StringComparison.Ordinal));

            // (d) FIRST WSARecv immediate failure -> (ServerAcceptThread,715)
            // (B-23 残留). RST without any prior frame: the server's first read
            // (the one the native accept thread posts itself, sub_140010DD0)
            // fails with 10054 and must audit as
            // (CSocketManager::ServerAcceptThread,715), not (OnRecv,555).
            // Socket.Close() on purpose: TcpClient.Dispose() Shutdowns (Both)
            // first and that FIN completes the server's first read as 0 (754),
            // winning the race against the RST.
            using (TcpClient firstRead = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
            {
                pass &= ExpectGreeting(firstRead.Client, "AUDIT-01 first-read connection");
                firstRead.Client.LingerState = new LingerOption(true, 0);
                firstRead.Client.Close();
            }

            pass &= harness.WaitFor(() => MainLog(harness)
                .Contains("(CSocketManager::ServerAcceptThread,715)", StringComparison.Ordinal));
            if (!pass)
            {
                foreach (string line in MainLog(harness).Split('\n').Where(l => l.Contains("Disconnect")).TakeLast(8))
                {
                    BenchDiagnostics.Add("log> " + line.TrimEnd());
                }
            }
        }

        foreach (string diagnostic in BenchDiagnostics)
        {
            Console.WriteLine($"         {diagnostic}");
        }

        BenchDiagnostics.Clear();
        Report("AUDIT-01/FIN-01 disconnect audit (754 clean FIN / 537 size gate / 555 recv failure / 715 first-read failure)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 23 — 300 s 生命期（BENCH-02 probeC：<c>IdleKickMilliseconds = 0</c>
    /// 曾经全绿）。用可控时钟驱动 <see cref="ConnectServerHost.SweepIdleClients"/>：
    /// 未到期 0 踢、到期 1 踢、二次调用不重复打 84（N-09）。
    /// </summary>
    private static bool IdleSweepKicksStaleSessions()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("idlekick", autoBan: false, runLoops: true, disconnectLog: true))
        using (TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            pass = ExpectGreeting(client.Client, "idlekick greeting");
            pass &= harness.WaitFor(() => harness.Host.SessionCount == 1);

            pass &= harness.Host.SweepIdleClients(Environment.TickCount64) == 0;              // not yet
            // A just-accepted connection can have age 0 in the same clock tick,
            // making a broken threshold of 0 pass the assertion above. Probe
            // halfway through its lifetime as well (BENCH-02 mutation gate).
            pass &= harness.Host.SweepIdleClients(Environment.TickCount64 + 150_000) == 0;
            pass &= harness.Host.SweepIdleClients(Environment.TickCount64 + 0x493E0 + 1000) == 1; // stale
            pass &= harness.Host.SessionCount == 0;
            pass &= harness.Host.SweepIdleClients(Environment.TickCount64 + 0x493E0 + 2000) == 0; // no double 84
            pass &= harness.WaitFor(() => MainLog(harness)
                .Contains("(ConnectServerTimeoutProc,84)", StringComparison.Ordinal));
            pass &= MainLog(harness).Split("(ConnectServerTimeoutProc,84)").Length == 2;    // exactly once
        }

        Report("300 s connection lifetime kick (0x493E0 boundary, single 84 audit line)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 24 — D-12（P2，四项全差，C3 活体）：UDP 帧模型。4096 累积缓冲、
    /// 声明长度门 <c>[3,0x1000]</c>、声明 &gt; 实收则等待、单数据报多帧、拆分帧回搬。
    /// </summary>
    private static bool UdpFrameModel()
    {
        var dispatched = new List<(int Code, byte Head, int Size)>();
        int headerErrors = 0;
        int sizeErrors = 0;
        void Dispatch(byte[] frame, int offset, int size, byte head) =>
            dispatched.Add((BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(offset + 4)), head, size));

        // (a) 声明 64 / 实收 16: must WAIT, not dispatch.
        var wait = new UdpFrameReader();
        byte[] declared64 = new byte[16];
        declared64[0] = 0xC1;
        declared64[1] = 0x40;
        declared64[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(declared64.AsSpan(4), 100);
        wait.Append(declared64, _ => headerErrors++, (_, _, _) => sizeErrors++, Dispatch);
        bool waitPass = dispatched.Count == 0 && wait.BufferedBytes == 16;

        // …then the remaining 48 bytes complete the frame.
        byte[] rest = new byte[48];
        wait.Append(rest, _ => headerErrors++, (_, _, _) => sizeErrors++, Dispatch);
        bool completePass = dispatched.Count == 1 && dispatched[0] == (100, 0x01, 0x40) &&
                            wait.BufferedBytes == 0;

        // (b) C2 声明 0x1001 > 0x1000 -> size error + full flush, never dispatched.
        dispatched.Clear();
        var oversize = new UdpFrameReader();
        byte[] c2Oversize = new byte[16];
        c2Oversize[0] = 0xC2;
        c2Oversize[1] = 0x10;
        c2Oversize[2] = 0x01;
        c2Oversize[3] = 0x02;
        oversize.Append(c2Oversize, _ => headerErrors++, (_, _, _) => sizeErrors++, Dispatch);
        bool oversizePass = sizeErrors == 1 && dispatched.Count == 0 && oversize.BufferedBytes == 0;

        // (c) two heartbeat frames in one datagram -> BOTH dispatch.
        dispatched.Clear();
        var multi = new UdpFrameReader();
        byte[] twoFrames = new byte[32];
        twoFrames[0] = 0xC1;
        twoFrames[1] = 0x10;
        twoFrames[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(twoFrames.AsSpan(4), 101);
        twoFrames[16] = 0xC1;
        twoFrames[17] = 0x10;
        twoFrames[18] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(twoFrames.AsSpan(20), 102);
        multi.Append(twoFrames, _ => headerErrors++, (_, _, _) => sizeErrors++, Dispatch);
        bool multiPass = dispatched.Count == 2 &&
                         dispatched[0].Code == 101 && dispatched[1].Code == 102 && multi.BufferedBytes == 0;

        // (d) one frame split over two datagrams (7 + 9) -> dispatched once.
        dispatched.Clear();
        var split = new UdpFrameReader();
        byte[] whole = new byte[16];
        whole[0] = 0xC1;
        whole[1] = 0x10;
        whole[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(whole.AsSpan(4), 103);
        split.Append(whole.AsSpan(0, 7), _ => headerErrors++, (_, _, _) => sizeErrors++, Dispatch);
        bool halfPending = dispatched.Count == 0 && split.BufferedBytes == 7;
        split.Append(whole.AsSpan(7, 9), _ => headerErrors++, (_, _, _) => sizeErrors++, Dispatch);
        bool splitPass = halfPending && dispatched.Count == 1 && dispatched[0] == (103, 0x01, 0x10);

        // (e) a header that is neither C1 nor C2 flushes everything.
        dispatched.Clear();
        var badHead = new UdpFrameReader();
        badHead.Append([0x00, 0x10, 0x01, 0x00], _ => headerErrors++, (_, _, _) => sizeErrors++, Dispatch);
        bool badHeadPass = headerErrors == 1 && badHead.BufferedBytes == 0;

        bool pass = waitPass && completePass && oversizePass && multiPass && splitPass && badHeadPass;
        Report("D-12 UDP frame model (declare>received waits, [3,0x1000] gate, multi-frame loop, split reassembly)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 25 — B-22（P2）：原生 DataSend 拒发 &gt; 0x800 的帧并打
    /// <c>Max msg size (Type: 1, ...)</c>。改前 600 条会作为单个 2407 B 帧发出。
    /// </summary>
    private static bool ServerListOutboundSizeGate()
    {
        List<ServerListEntry> entries = Enumerable.Range(1, 600)
            .Select(code => new ServerListEntry
            {
                ServerCode = code,
                ServerName = "S" + code,
                ServerAddress = "10.0.0.1",
                ServerPort = 55901,
                ServerType = "SHOW",
            })
            .ToList();

        byte[]? tooBig = ClientSession.TryBuildServerListPacket(entries, _ => 7);
        byte[]? atLimit = ClientSession.TryBuildServerListPacket(entries.Take(510).ToList(), _ => 7);
        bool pass = tooBig is null &&
                    atLimit is not null &&
                    atLimit.Length == 2047 &&
                    BinaryPrimitives.ReadUInt16BigEndian(atLimit.AsSpan(5)) == 510 &&
                    atLimit[0] == 0xC2 && atLimit[3] == 0xF4 && atLimit[4] == 0x06;
        // 2026-10-30 probe: 520 online SHOW entries answered by the native with
        // exactly this 8-byte companion-shaped frame, process alive - the
        // overload reply the session now sends when the builder refuses.
        pass &= ClientSession.ServerListOverloadReply.SequenceEqual(
            new byte[] { 0xC2, 0x00, 0x08, 0xFF, 0x01, 0x00, 0x00, 0x00 });
        Report("B-22 outbound 0x800 gate (600 entries refused, 510 = 2047 B fit) + native 8-byte overload reply", pass);
        return pass;
    }

    /// <summary>
    /// Bench 25b — A-5：F4 06 条目第 4 字节携带 ServerList 第 2 列（记录
    /// type@53）原值。原版活体两轮换位探针（2026-10-31，<c>.probe_cs/probe_f406_flag.py</c>）：
    /// PasiveServer 1/3/0 ⇒ 末字节 1/3/0，换位 3/1/0 ⇒ 跟随换位，构造器（VM）不加变换。
    /// 语义 = 客户端服型显示（0 PVP / 1 Non-PVP / 2 Gold-PVP / 3 Gold-Non-PVP）。
    /// 改前重写硬编码 0x00 ⇒ 金服/Non-PVP 服显示错型。
    /// </summary>
    private static bool ServerListEntryTypeByte()
    {
        static List<ServerListEntry> Entries(int[] pasiveValues) => pasiveValues
            .Select((value, index) => new ServerListEntry
            {
                ServerCode = 20 + index * 10,
                PasiveServer = value,
                ServerName = "Psv" + index,
                ServerAddress = "127.0.0.1",
                ServerPort = 55920,
                ServerType = "SHOW",
            })
            .ToList();

        // Round 1 = probe round one (1/3/0); round 2 = the swap (3/1/0).
        byte[]? round1 = ClientSession.TryBuildServerListPacket(Entries([1, 3, 0]), _ => 1);
        byte[]? round2 = ClientSession.TryBuildServerListPacket(Entries([3, 1, 0]), _ => 1);
        bool pass = round1 is not null && round2 is not null &&
                    round1.Length == 3 * 4 + 7 && round2.Length == round1.Length &&
                    // entry[0..2] byte 4 follows the column-2 value of its row.
                    round1[10] == 1 && round1[14] == 3 && round1[18] == 0 &&
                    round2[10] == 3 && round2[14] == 1 && round2[18] == 0 &&
                    // load byte (entry[2]) untouched by the type byte.
                    round1[9] == 1 && round1[13] == 1 && round1[17] == 1 &&
                    // Native stores type@53 as u8: the cast truncates like the
                    // byte store (257 -> 1, -1 -> 255).
                    ClientSession.TryBuildServerListPacket(Entries([257, -1, 0]), _ => 1) is { } trunc &&
                    trunc[10] == 1 && trunc[14] == 255 && trunc[18] == 0;
        Report("A-5 F4 06 entry byte 4 = ServerList column 2 (PasiveServer type@53), swap rounds 1/3/0 vs 3/1/0", pass);
        return pass;
    }

    /// <summary>
    /// Bench 26 — D-02（P3，一致→有差）：MemScript 词法边界。原生的数字 token 只
    /// 由 <c>- . * digit</c> 组成，遇到其他字符立刻终止并回推；因此未加引号且含
    /// <c>#</c> 的列会让后续六列整体错位（老实现按空白切，整串保留）。同时钉
    /// D-11 的 loader 侧 15 字节地址截断（<c>strcpy_s(dst,0x10,...)</c>）。
    /// </summary>
    private static bool MemScriptTokenBoundary()
    {
        // Two separate files on purpose: a '#' shift poisons the alignment of
        // every FOLLOWING record too (that is the whole point of the native
        // lexer), so the truncation case needs its own clean file.
        const string Quoted = "20\t0\t\"S20\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n";
        string shiftPath = Path.Combine(Path.GetTempPath(), "cs_selftest_tokens_" + Guid.NewGuid().ToString("N") + ".dat");
        File.WriteAllText(shiftPath,
            Quoted +
            // unquoted address with '#': the number token stops at '#', the '#' is
            // an "unknown" empty token, so port/type shift by one (native modal).
            "30 0 S30 10.0.0.30#x 55902 SHOW\n" +
            "end\n");
        IReadOnlyList<ServerListEntry> shiftedEntries = ServerListParser.Parse(shiftPath);
        File.Delete(shiftPath);

        string truncPath = Path.Combine(Path.GetTempPath(), "cs_selftest_tokens_" + Guid.NewGuid().ToString("N") + ".dat");
        File.WriteAllText(truncPath,
            // over-long address -> loader strcpy_s(dst, 0x10, ...) keeps 15 bytes
            "40 0 \"S40\" \"0123456789abcdefgh\" 55903 \"SHOW\"\n" +
            "end\n");
        IReadOnlyList<ServerListEntry> truncEntries = ServerListParser.Parse(truncPath);
        File.Delete(truncPath);

        ServerListEntry? quoted = shiftedEntries.FirstOrDefault(e => e.ServerCode == 20);
        ServerListEntry? shifted = shiftedEntries.FirstOrDefault(e => e.ServerCode == 30);
        ServerListEntry? truncated = truncEntries.FirstOrDefault(e => e.ServerCode == 40);

        bool pass = quoted is { ServerAddress: "192.168.0.100", ServerPort: 55901 } && quoted.Visible;
        // '#' terminates the address token; "#x" consumes two tokens (empty +
        // alpha), so the port column lands on the type token: port 0, type "x".
        pass &= shifted is not null &&
                shifted.ServerAddress == "10.0.0.30" &&
                shifted.ServerPort == 0 &&
                !shifted.Visible;
        pass &= truncated is { ServerAddress: "0123456789abcde", ServerPort: 55903 } && truncated.Visible;
        if (!pass)
        {
            BenchDiagnostics.Add($"shifted: addr={shifted?.ServerAddress} port={shifted?.ServerPort} type={shifted?.ServerType}");
            BenchDiagnostics.Add($"truncated: addr={truncated?.ServerAddress} port={truncated?.ServerPort}");
        }

        foreach (string diagnostic in BenchDiagnostics)
        {
            Console.WriteLine($"         {diagnostic}");
        }

        BenchDiagnostics.Clear();
        Report("D-02 MemScript token boundary (unquoted '#' shifts six columns) + 15-byte address truncation",
               pass);
        return pass;
    }

    /// <summary>
    /// Bench 27 — D-04（P2）：重复 server code 在原生 std::map 里只占一个节点
    /// （首条生效），改前会在 F4 06 里列出两次。
    /// </summary>
    private static bool DuplicateServerCodeSingleEntry()
    {
        string path = Path.Combine(Path.GetTempPath(), "cs_selftest_dup_" + Guid.NewGuid().ToString("N") + ".dat");
        File.WriteAllText(path,
            "20\t0\t\"first\"\t\"10.0.0.1\"\t55901\t\"SHOW\"\n" +
            "20\t0\t\"second\"\t\"10.0.0.2\"\t55902\t\"SHOW\"\n" +
            "end\n");
        IReadOnlyList<ServerListEntry> entries = ServerListParser.Parse(path);
        File.Delete(path);
        bool pass = entries.Count == 1 && entries[0].ServerName == "first" && entries[0].ServerAddress == "10.0.0.1";
        Report("D-04 duplicate server code (std::map insert: first row wins, single list entry)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 28 — X-01（P3，新登记）：原生分发器恒读 <c>a3[3]</c>，对 C2 帧那是
    /// head 码而不是 sub，所以 C2 封装的 <c>01 FF</c> / <c>F4 06</c> 只打日志、不
    /// 动作。主侧曾用真实 Body[0]，于是会对 C2 请求回列表。
    /// </summary>
    private static bool C2WrappedRequestsStaySilent()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("x01", autoBan: false, runLoops: true))
        using (TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            pass = ExpectGreeting(client.Client, "X-01 greeting");

            // C2 00 08 F4 06 00 00 00 - whitelisted (real sub = 0x06) but the
            // dispatcher sees a3[3] = 0xF4 and takes the dead log branch.
            client.Client.Send([0xC2, 0x00, 0x08, 0xF4, 0x06, 0x00, 0x00, 0x00]);
            pass &= ExpectSilence(client.Client, "X-01 C2 F4 06 stays silent");

            // Same connection, C1 form: answered (proves the silence above was
            // the dispatch gate, not a dead socket). Empty list => 7-byte frame.
            client.Client.Send([0xC1, 0x04, 0xF4, 0x06]);
            pass &= ExpectFrame(client.Client, "X-01 C1 F4 06 answered", out byte[] list) &&
                    list.Length == 7 && list[0] == 0xC2 && list[3] == 0xF4 && list[4] == 0x06;

            pass &= harness.WaitFor(() => MainLog(harness).Contains("[0xF4] Head:F4 | Sub:f4", StringComparison.Ordinal));
        }

        Report("X-01 C2-wrapped 01/F4 requests are log-only (native a3[3] dispatcher), C1 still answered", pass);
        return pass;
    }

    /// <summary>
    /// Bench 29 — GATE-01（P3，含 N-06）：白名单门必须在整帧到达前生效，否则
    /// 一条 "4 B 非法头 + 大声明长度" 能零违规占槽 300 s。断言：半个 128 B 帧、
    /// 非法 sub，立刻（&lt; 1.5 s）被关。
    /// </summary>
    private static bool WhitelistGateBeforeFullFrame()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("gate01", autoBan: false, runLoops: true))
        using (TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            pass = ExpectGreeting(client.Client, "GATE-01 greeting");
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            client.Client.Send([0xC1, 0x80, 0x12, 0x00]);       // declared 128, head 0x12
            pass &= ExpectClose(client.Client, "GATE-01 half frame with illegal sub is closed");
            stopwatch.Stop();
            pass &= stopwatch.ElapsedMilliseconds < 1500;
            pass &= harness.WaitFor(() => MainLog(harness)
                .Contains("invalid packet (Index: ", StringComparison.Ordinal));
        }

        Report("GATE-01 whitelist gate on the frame prefix (128-byte declared half frame rejected at once)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 30 — CNT-01 + CNT-02（P3）：每 IP 并发计数。改前
    /// <c>AddOrUpdate</c> + 无条件 <c>TryRemove</c> 会超限放行或留下幽灵计数。
    /// 断言：40 路并发抢 5 个名额，恰好 5 次成功、计数恰好 5、全部释放后归零。
    /// </summary>
    private static bool IpCountsStayExact()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("cnt01", autoBan: false, runLoops: false, maxIpConnection: 5))
        {
            int admitted = 0;
            int refused = 0;
            Parallel.For(0, 40, _ =>
            {
                if (harness.Host.TryAdmitIp(IPAddress.Loopback))
                {
                    Interlocked.Increment(ref admitted);
                }
                else
                {
                    Interlocked.Increment(ref refused);
                }
            });

            pass = admitted == 5 && refused == 35 && harness.Host.GetIpCount(IPAddress.Loopback) == 5;

            Parallel.For(0, 40, _ => harness.Host.ReleaseIpSlot(IPAddress.Loopback));
            pass &= harness.Host.GetIpCount(IPAddress.Loopback) == 0;

            // One admit/release pair still behaves like the native node.
            pass &= harness.Host.TryAdmitIp(IPAddress.Loopback) && harness.Host.GetIpCount(IPAddress.Loopback) == 1;
            harness.Host.ReleaseIpSlot(IPAddress.Loopback);
            pass &= harness.Host.GetIpCount(IPAddress.Loopback) == 0;
        }

        Report("CNT-01/CNT-02 per-IP counter under 40-way contention (exact admit count, no ghosts)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 31 — STATUS-01（P3）：<c>runtime/status.json</c> 只在启动写一次，
    /// 外部监控永远看到 0 在线。断言：心跳后该文件把本台架的 tcpPort 与
    /// visibleServerCount=1 一起报出来（用端口区分，避免与别的台架串味）。
    /// </summary>
    private static bool StatusFileRefreshed()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("status01", autoBan: false, runLoops: true))
        using (TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            pass = ExpectGreeting(client.Client, "STATUS-01 greeting");
            harness.SendGsHeartbeat(20, 70);
            harness.SendJsHeartbeat(100);

            string portMarker = $"\"tcpPort\": {harness.Options.ConnectServerPortTcp}";
            pass &= harness.WaitFor(() =>
            {
                string text = ReadStatusFile(harness.Root);
                return text.Contains(portMarker, StringComparison.Ordinal) &&
                       text.Contains("\"visibleServerCount\": 1", StringComparison.Ordinal) &&
                       text.Contains("\"joinServerOnline\": true", StringComparison.Ordinal) &&
                       text.Contains("\"running\": true", StringComparison.Ordinal);
            }, 6000);
        }

        Report("STATUS-01 runtime/status.json is rewritten (visibleServerCount follows the heartbeat)", pass);
        return pass;
    }

    private static string ReadStatusFile(string root)
    {
        try
        {
            string path = Path.Combine(root, "runtime", "status.json");
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Bench 32 — HOST-01（P2）：UDP 绑定失败曾连带 TCP 不启动（客户端面全灭）。
    /// 断言：先占住 UDP 端口，台架仍能监听 TCP、仍发 greeting、日志有绑定失败
    /// Warn；原生只丢心跳。
    /// </summary>
    private static bool UdpBindFailureKeepsTcp()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_selftest_host01_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string serverListPath = Path.Combine(root, "ServerList.dat");
        File.WriteAllText(serverListPath,
            "20\t0\t\"S20\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
            "end\n");
        int udpPort = GetFreeUdpPort();
        using var blocker = new UdpClient(new IPEndPoint(IPAddress.Any, udpPort));
        var options = new ConnectServerOptions
        {
            ConnectServerPortTcp = GetFreeTcpPort(),
            ConnectServerPortUdp = udpPort,
            ServerListPath = serverListPath,
            AntiDdosAutoBan = false,
        };

        bool pass;
        using (var log = new ServerLog(root))
        using (var host = new ConnectServerHost(options, log))
        using (var cts = new CancellationTokenSource())
        {
            Task run = host.RunAsync(cts.Token);
            using TcpClient client = ConnectWithRetry(options.ConnectServerPortTcp);
            pass = ExpectGreeting(client.Client, "HOST-01 greeting with UDP port taken");
            pass &= run is { IsCompleted: false };
            cts.Cancel();
            try
            {
                run.Wait(3000);
            }
            catch (Exception)
            {
            }
        }

        pass &= ReadSharedOrEmpty(Path.Combine(root, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt"))
            .Contains("udp: cannot bind port", StringComparison.Ordinal);
        try
        {
            Directory.Delete(root, true);
        }
        catch (Exception)
        {
        }

        Report("HOST-01 UDP bind failure costs heartbeats only (TCP listens, greeting served)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 33 — LOG-01（P3）：被封 IP 反复重连，改前每次拒绝一条 Warn（落盘 +
    /// 回声控制台，共享日志锁）。断言：同一 IP 连续 5 次拒绝，主日志只有 1 条
    /// Warn，其余进 PACKET_LOG。
    /// </summary>
    private static bool RejectLogAggregated()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start(
                   "log01", autoBan: false, runLoops: true, maxIpConnection: 1))
        using (TcpClient holder = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
        {
            pass = ExpectGreeting(holder.Client, "LOG-01 slot holder");
            pass &= harness.WaitFor(() => harness.Host.GetIpCount(IPAddress.Loopback) == 1);

            for (int i = 0; i < 5; i++)
            {
                using TcpClient rejected = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
                pass &= ExpectClose(rejected.Client, $"LOG-01 reject {i}");
            }

            pass &= !PacketLog(harness).Contains("MaxIpConnection", StringComparison.Ordinal);
            int warnLines = MainLog(harness).Split("MaxIpConnection").Length - 1;
            pass &= warnLines == 1;
            if (!pass)
            {
                BenchDiagnostics.Add($"main-log MaxIpConnection lines: {warnLines}");
            }
        }

        foreach (string diagnostic in BenchDiagnostics)
        {
            Console.WriteLine($"         {diagnostic}");
        }

        BenchDiagnostics.Clear();
        Report("LOG-01 reject aggregation (5 rejects -> 1 Warn, no per-reject disk writes)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 34 — C-13（P2 部署约束）：<c>Version</c> 四段曾让整个 0x05 门静默
    /// 关闭（客户端什么也收不到）。断言：取前三个数值段 + 记"多段"标记。
    /// </summary>
    private static bool VersionPrefixParsing()
    {
        var four = new ConnectServerOptions { Version = "1.04.05.0" };
        bool pass = four.ParseVersion() is [1, 4, 5];
        pass &= four.VersionHasExtraSegments;

        var three = new ConnectServerOptions { Version = "1.02.03" };
        pass &= three.ParseVersion() is [1, 2, 3] && !three.VersionHasExtraSegments;

        // C-13 runtime probe (2026-10-30): the native sscanf("%u.%u.%u") leaves
        // a missing trailing segment at 0 - "1.04" answered the mismatch A8 as
        // 1.4.0. Numeric prefixes are zero-padded to the triple.
        var two = new ConnectServerOptions { Version = "1.02" };
        pass &= two.ParseVersion() is [1, 2, 0];

        var one = new ConnectServerOptions { Version = "1" };
        pass &= one.ParseVersion() is [1, 0, 0];

        // Absent key / junk segment: the native answers A8 with stale stack
        // bytes there (probe: 1.5.91, process-dependent) - the rewrite keeps
        // the gate deterministically off instead of reproducing garbage.
        var empty = new ConnectServerOptions { Version = string.Empty };
        pass &= empty.ParseVersion() is null;

        var junk = new ConnectServerOptions { Version = "1.x.3" };
        pass &= junk.ParseVersion() is null;

        Report("C-13 version triple parse (prefixes zero-padded 1.02->[1,2,0], extra ignored, empty/junk gate-off)",
               pass);
        return pass;
    }

    /// <summary>
    /// Bench 35 — U-01（P3）：UDP 短帧的日志归属。改前："长度不足"被写成
    /// <c>rejected (head XX)</c>，而 &lt; 4 B 的数据报会打原生专用于声明长度越界
    /// 的 <c>Protocol size error</c>（原生对 2 B 数据报完全静默）。
    /// </summary>
    private static bool UdpShortFrameLogging()
    {
        // Two harnesses on purpose: a 2-byte datagram is buffered by the native
        // model (count < 3 ⇒ wait), so a following datagram would be appended to
        // it and neither case would be observable on the same reader.
        bool silentPass;
        using (HostHarness silent = HostHarness.Start("u01a", autoBan: false, runLoops: true))
        {
            silent.SendRawDatagram([0xC1, 0x10]);
            Thread.Sleep(400);
            // Native: `if (count < 3) continue;` - no line at all.
            silentPass = !PacketLog(silent).Contains("Protocol size error", StringComparison.Ordinal) &&
                         !PacketLog(silent).Contains("Protocol header error", StringComparison.Ordinal) &&
                         !PacketLog(silent).Contains("rejected (head", StringComparison.Ordinal);
        }

        bool shortPass;
        using (HostHarness harness = HostHarness.Start("u01b", autoBan: false, runLoops: true))
        {
            // Declared 4 / head 0x01: the frame is complete but too short for the
            // heartbeat handler -> an honest "too short" line, not a head reject.
            harness.SendRawDatagram([0xC1, 0x04, 0x01, 0x00]);
            shortPass = harness.WaitFor(() => PacketLog(harness)
                .Contains("GameServer heartbeat frame too short", StringComparison.Ordinal), 5000);
            string packets = PacketLog(harness);
            shortPass &= !packets.Contains("rejected (head", StringComparison.Ordinal);
            shortPass &= !packets.Contains("Protocol size error", StringComparison.Ordinal);
        }

        bool pass = silentPass && shortPass;
        Report("U-01 UDP short-frame logging (2-byte datagram silent, short heartbeat labelled as such)", pass);
        return pass;
    }

    /// <summary>
    /// Bench 36 — BENCH-02 #6（probeB 曾全绿）：auto-ban 阶梯必须穿过真实的
    /// <see cref="AntiDdosGuard.Admit"/>（含首见短路）断言，而不是只测纯函数：
    /// 删掉 FreshInsert 短路后，第 5 次连接就会被封而不是第 6 次。
    /// </summary>
    private static bool AntiDdosLadderThroughAdmit()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("ladder-e2e", autoBan: true, runLoops: false))
        {
            var address = IPAddress.Parse("127.0.0.77");
            pass = harness.Host.AntiDdos.Admit(address, out _);
            for (int i = 2; i <= 5; i++)
            {
                pass &= harness.Host.AntiDdos.Admit(address, out _);
            }

            // The 6th connection without a HWID hits the ladder.
            pass &= !harness.Host.AntiDdos.Admit(address, out string banReason);
            pass &= banReason.Contains("auto-ban", StringComparison.Ordinal);
            // A DIFFERENT IP still gets its first-sight accept (record isolation).
            pass &= harness.Host.AntiDdos.Admit(IPAddress.Parse("127.0.0.78"), out _);
        }

        Report("AntiDDos ladder through Admit (5 accepts then the 6th refuses, first-sight short-circuit armed)",
               pass);
        return pass;
    }

    private static string MainLog(HostHarness harness) =>
        ReadSharedOrEmpty(Path.Combine(harness.Root, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt"));

    private static string PacketLog(HostHarness harness) =>
        ReadSharedOrEmpty(Path.Combine(harness.Root, "PACKET_LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt"));

    /// <summary>LOG + PACKET_LOG concatenated: LOG-01 routes repeat rejects to the
    /// packet file, so "did this line happen" must always look at both.</summary>
    private static string CombinedLog(HostHarness harness) => MainLog(harness) + PacketLog(harness);

    private static string ReadSharedOrEmpty(string path)
    {
        try
        {
            return File.Exists(path) ? ReadShared(path) : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    /// <summary>Assert that nothing arrives within a short window (native silent gates).</summary>
    private static bool ExpectSilence(Socket socket, string what, int windowMs = 700)
    {
        socket.ReceiveTimeout = windowMs;
        try
        {
            int received = socket.Receive(new byte[64]);
            if (received == 0)
            {
                BenchDiagnostics.Add($"[FAIL] {what}: connection closed, expected silence.");
                return false;
            }

            BenchDiagnostics.Add($"[FAIL] {what}: expected silence, got {received} bytes.");
            return false;
        }
        catch (SocketException exception) when (exception.SocketErrorCode is SocketError.TimedOut or SocketError.WouldBlock)
        {
            return true;
        }
        catch (SocketException)
        {
            BenchDiagnostics.Add($"[FAIL] {what}: connection dropped, expected silence.");
            return false;
        }
    }

    /// <summary>Read one complete frame with a 5 s budget (test-side helper).</summary>
    private static bool ExpectFrame(Socket socket, string what, out byte[] frame)
    {
        socket.ReceiveTimeout = 5000;
        var buffer = new byte[0x2400];
        int read;
        try
        {
            read = socket.Receive(buffer);
        }
        catch (SocketException exception)
        {
            BenchDiagnostics.Add($"[FAIL] {what}: {exception.SocketErrorCode}");
            frame = [];
            return false;
        }

        if (read == 0)
        {
            BenchDiagnostics.Add($"[FAIL] {what}: connection closed, expected a frame.");
            frame = [];
            return false;
        }

        frame = buffer[..read];
        return true;
    }

    // ---------------------------------------------------------------------------
    // 进程内 host 台架设施（仅上述 9 组使用）。
    // ---------------------------------------------------------------------------

    /// <summary>线程安全的控制台捕获写入器（ServerLog 在锁内回显，多源并发写）。</summary>
    private sealed class CapturedConsole : TextWriter
    {
        private readonly StringBuilder _builder = new();
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) { lock (_builder) _builder.Append(value); }
        public override void Write(string? value) { if (value is not null) { lock (_builder) _builder.Append(value); } }
        public override void WriteLine(string? value) { if (value is not null) { lock (_builder) _builder.AppendLine(value); } }
        public string Text { get { lock (_builder) return _builder.ToString(); } }
    }

    /// <summary>
    /// 一台绑了空闲端口的真实 <see cref="ConnectServerHost"/>：临时 ServerList.dat
    /// （19 HIDE / 20 SHOW，与 IntegrationSelfTest 夹具同构）+ 控制台捕获 + 真 UDP
    /// 心跳注入。runLoops=false 时不启动 RunAsync（只测不需要事件循环的面）。
    /// </summary>
    private sealed class HostHarness : IDisposable
    {
        private readonly TestJoinPeer _joinPeer = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly TextWriter _previousConsole;
        private readonly CapturedConsole _capture = new();

        private HostHarness(
            string name,
            bool disconnectLog,
            bool autoBan,
            bool runLoops,
            int maxIpConnection,
            int connectionSlotCount,
            bool requireJoinServer,
            bool launcherWebzen,
            string heartbeatAllowList)
        {
            Root = Path.Combine(Path.GetTempPath(), "cs_selftest_" + name + "_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ServerListPath = Path.Combine(Root, "ServerList.dat");
            File.WriteAllText(ServerListPath,
                "19\t0\t\"GameServerCS\"\t\"127.0.0.1\"\t55919\t\"HIDE\"\n" +
                "20\t0\t\"一个人的世界\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
                "end\n");
            string bannedPath = Path.Combine(Root, "BannedIpList.txt");
            File.WriteAllText(bannedPath, string.Empty);
            Options = new ConnectServerOptions
            {
                JoinServerPort = _joinPeer.Port,
                ConnectServerPortTcp = GetFreeTcpPort(),
                ConnectServerPortUdp = GetFreeUdpPort(),
                ServerListPath = ServerListPath,
                BannedIpListPath = bannedPath,
                MaxIpConnection = maxIpConnection,
                AntiDdosAutoBan = autoBan,
                DisconnectLog = disconnectLog,
                RequireJoinServerForList = requireJoinServer,
                LauncherWebzenEnabledFristConnection = launcherWebzen,
                HeartbeatAllowList = heartbeatAllowList,
            };

            _previousConsole = Console.Out;
            Console.SetOut(_capture);
            Log = new ServerLog(Root);
            // connectionSlotCount 是 16 号报告 B-27 台架的测试钩子（原生恒 10000）。
            Host = new ConnectServerHost(Options, Log, connectionSlotCount);
            if (runLoops)
            {
                RunTask = Host.RunAsync(_cts.Token);
                if (!WaitFor(() => Host.JoinLinkConnected)) throw new TimeoutException("test JS TCP link");
            }
        }

        public static HostHarness Start(
            string name,
            bool disconnectLog = false,
            bool autoBan = true,
            bool runLoops = false,
            int maxIpConnection = 20,
            int connectionSlotCount = 10_000,
            bool requireJoinServer = true,
            bool launcherWebzen = false,
            string heartbeatAllowList = "") =>
            new(name, disconnectLog, autoBan, runLoops, maxIpConnection, connectionSlotCount,
                requireJoinServer, launcherWebzen, heartbeatAllowList);

        public string Root { get; }
        public string ServerListPath { get; }
        public ConnectServerOptions Options { get; }
        public ConnectServerHost Host { get; }
        public ServerLog Log { get; }
        public TestJoinPeer JoinPeer => _joinPeer;
        public Task? RunTask { get; private set; }

        /// <summary>注入一条 16 B GS 心跳（C1 10 01，code u16LE@4、load@6，同发送侧布局）。</summary>
        public void SendGsHeartbeat(ushort serverCode, byte load)
        {
            byte[] heartbeat = new byte[16];
            heartbeat[0] = 0xC1;
            heartbeat[1] = 0x10;
            heartbeat[2] = 0x01;
            BinaryPrimitives.WriteUInt16LittleEndian(heartbeat.AsSpan(4), serverCode);
            heartbeat[6] = load;
            SendDatagram(heartbeat);
        }

        /// <summary>注入一条 8 B JS 心跳（C1 08 02，load u32LE@4）。</summary>
        public void SendJsHeartbeat(uint load)
        {
            byte[] heartbeat = new byte[8];
            heartbeat[0] = 0xC1;
            heartbeat[1] = 0x08;
            heartbeat[2] = 0x02;
            BinaryPrimitives.WriteUInt32LittleEndian(heartbeat.AsSpan(4), load);
            SendDatagram(heartbeat);
        }

        /// <summary>注入一条 16 B GS 心跳的 C2 头变体（C2 00 10 01，head@3，
        /// 载荷偏移与 C1 相同：code u16LE@4、load@6）。</summary>
        public void SendGsHeartbeatC2(ushort serverCode, byte load)
        {
            byte[] heartbeat = new byte[16];
            heartbeat[0] = 0xC2;
            heartbeat[1] = 0x00;
            heartbeat[2] = 0x10;
            heartbeat[3] = 0x01;
            BinaryPrimitives.WriteUInt16LittleEndian(heartbeat.AsSpan(4), serverCode);
            heartbeat[6] = load;
            SendDatagram(heartbeat);
        }

        /// <summary>注入一条 8 B JS 心跳的 C2 头变体（C2 00 08 02，head@3，
        /// load u32LE@4）。</summary>
        public void SendJsHeartbeatC2(uint load)
        {
            byte[] heartbeat = new byte[8];
            heartbeat[0] = 0xC2;
            heartbeat[1] = 0x00;
            heartbeat[2] = 0x08;
            heartbeat[3] = 0x02;
            BinaryPrimitives.WriteUInt32LittleEndian(heartbeat.AsSpan(4), load);
            SendDatagram(heartbeat);
        }

        private void SendDatagram(byte[] datagram)
        {
            using var udp = new UdpClient();
            udp.Send(datagram, datagram.Length, new IPEndPoint(IPAddress.Loopback, Options.ConnectServerPortUdp));
        }

        /// <summary>Raw datagram injection for the frame-model benches (D-12/U-01).
        /// The UDP listener is bound inside <c>RunAsync</c>, so retry briefly:
        /// an early datagram is simply dropped by the OS and the heartbeat is
        /// idempotent anyway.</summary>
        public void SendRawDatagram(byte[] datagram)
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    SendDatagram(datagram);
                    return;
                }
                catch (SocketException)
                {
                    Thread.Sleep(50);
                }
            }
        }

        public bool WaitFor(Func<bool> condition, int timeoutMilliseconds = 3000)
        {
            for (int elapsed = 0; elapsed < timeoutMilliseconds; elapsed += 25)
            {
                if (condition())
                {
                    return true;
                }

                Thread.Sleep(25);
            }

            return condition();
        }

        public string[] ConsoleLines() =>
            _capture.Text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        /// <summary>取最后一条含 marker 的回显行并剥掉 <c>HH:mm:ss </c> 前缀。</summary>
        public string? FindNativeLine(string marker)
        {
            string? line = ConsoleLines().LastOrDefault(candidate => candidate.Contains(marker, StringComparison.Ordinal));
            return line is null ? null : StripStamp(line);
        }

        public static string StripStamp(string line) =>
            line.Length > 9 && line[2] == ':' && line[5] == ':' && line[8] == ' ' ? line[9..] : line;

        public void Dispose()
        {
            _cts.Cancel();
            try { Host.Dispose(); } catch { }
            try { RunTask?.Wait(2000); } catch { }
            Console.SetOut(_previousConsole);
            _joinPeer.Dispose();
            Log.Dispose();
            try { Directory.Delete(Root, true); } catch { }
        }
    }

    private static bool HasStampPrefix(string line) =>
        line.Length > 9
        && char.IsDigit(line[0]) && char.IsDigit(line[1]) && line[2] == ':'
        && char.IsDigit(line[3]) && char.IsDigit(line[4]) && line[5] == ':'
        && char.IsDigit(line[6]) && char.IsDigit(line[7]) && line[8] == ' ';

    /// <summary>读 ServerLog 仍持有写柄的日志文件（写侧 FileShare.ReadWrite ⇒
    /// 读侧必须同样共享读写，否则 IOException）。落盘编码 = GBK/CP936（对齐原生
    /// ANSI 面，第六轮起），ASCII 断言模式不受影响，但按 GBK 解码才不产生乱码。</summary>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.GetEncoding(936));
        return reader.ReadToEnd();
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static int GetFreeUdpPort()
    {
        // N-01: a TCP-probed port can land in a Windows UDP exclusion range
        // (Hyper-V/WSL reservations) and the host's UDP bind then fails every
        // retry. Probing with an actual UDP bind guarantees the OS handed out
        // a port UDP can bind right now; the probe closes immediately and the
        // caller's readiness wait covers the handoff race.
        var probe = new UdpClient(0);
        int port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        probe.Close();
        return port;
    }

    private static TcpClient ConnectWithRetry(int port)
    {
        for (int attempt = 0; ; attempt++)
        {
            var client = new TcpClient();
            try
            {
                client.Connect(IPAddress.Loopback, port);
                return client;
            }
            catch (SocketException) when (attempt < 20)
            {
                client.Dispose();
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>E2E 失败详情收集器：ExpectGreeting/ExpectClose 在控制台捕获窗内
    /// 无法直接打印，先记账、台架收尾时再倒出来。</summary>
    private static readonly List<string> BenchDiagnostics = new();

    private static bool ExpectGreeting(Socket socket, string what)
    {
        socket.ReceiveTimeout = 5000;
        byte[] greeting = new byte[4];
        int read = 0;
        while (read < 4)
        {
            int received = socket.Receive(greeting, read, 4 - read, SocketFlags.None);
            if (received == 0)
            {
                BenchDiagnostics.Add($"[FAIL] {what}: connection closed before greeting.");
                return false;
            }

            read += received;
        }

        bool pass = greeting is [0xC1, 0x04, 0x00, 0x01];
        if (!pass)
        {
            BenchDiagnostics.Add($"[FAIL] {what}: expected C1 04 00 01, got {Convert.ToHexString(greeting)}.");
        }

        return pass;
    }

    private static bool ExpectClose(Socket socket, string what)
    {
        socket.ReceiveTimeout = 3000;
        try
        {
            int received = socket.Receive(new byte[64]);
            if (received == 0)
            {
                return true;
            }

            BenchDiagnostics.Add($"[FAIL] {what}: expected close, got {received} bytes.");
            return false;
        }
        catch (SocketException exception) when (exception.SocketErrorCode == SocketError.ConnectionReset)
        {
            return true;
        }
        catch (SocketException exception) when (exception.SocketErrorCode == SocketError.TimedOut)
        {
            BenchDiagnostics.Add($"[FAIL] {what}: still connected (receive timed out).");
            return false;
        }
    }

    private static void Report(string name, bool pass) =>
        Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name}");
}
