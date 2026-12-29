using System.Buffers.Binary;
using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// Golden-vector tests for the recovered JoinServer wire layouts. Vectors are
/// derived from the Ghidra dispatcher paths (FUN_14000a0e9 case table) and
/// the ChatServer upstream-registration capture, which uses the identical
/// C1 3A 00 frame on the same listener.
/// <para>
/// 2026-11 修复轮：断言按 <c>docs\JoinServer_修复契约_2026-11.md</c> 第 2 节重写。
/// 旧台架把缺陷行为写成了断言（下划线进合法账号、C1 0C 40 的 [3..4]/[5..6] 布局、
/// 10 分钟闲置清扫、ValidateTicket 票据族），这些都已按缺陷编号整段替换。
/// </para>
/// </summary>
internal static class SelfTest
{
    /// <summary>Assertions that held; printed at the end of <see cref="Run"/>.</summary>
    private static int _passed;

    public static void Run()
    {
        WzMd5SelfTest.Run();
        AccessListSelfTest.Run();
        VerifyRegistration();
        VerifyLoginVectors();
        VerifyJoinFrameVectors();
        VerifyDisconnectVector();
        VerifyConnectVector();
        VerifyAccountLevelVectors();
        VerifySetAccountLevelExpire();
        VerifyConnectShortVector();
        VerifyConnectResponseStateBlob();
        VerifyRestoreVector();
        VerifyRestoreRequestShapes();
        VerifyRecordIndexEcho();
        VerifyUserCountVector();
        VerifyUserCountBroadcastLayout();
        VerifyNativeGoldenVectors();
        VerifyValidationHelpers();
        VerifyRawPasswordDigest();
        VerifyAccountRegistryLifecycle();
        VerifyServerRegistryCapacity();
        ServerRegistryConcurrencySelfTest.Run();
        AccountConcurrencySelfTest.Run();
        AllowConnectionConcurrencySelfTest.Run();
        ListReloadWatcherSelfTest.Run();
        VerifyMovedRecordCleanup();
        VerifySlotIndexBeyondCapacity();
        VerifyAccountIndexLookup();
        VerifyCaptureEventBound();
        VerifyLogChannels();
        VerifyCrashDumpWrite();
        VerifyConnectionLimitVectors();
        VerifyCaptureTools();
        VerifyDbAuthAndOptions();
        VerifyNativeIniDegradation();
        GapRegressionSelfTest.Run();
        Console.WriteLine(
            "SELF-TEST PASSED: C1/C2 registration parse/build + 8-byte ack, login/disconnect/connect/" +
            "connect-short/restore response layouts, WZMD5 password verification over the raw wire bytes, " +
            "access-list parsing and HWID limit semantics, 0x20 two-field user count, 0x0C 40 broadcast " +
            "layout, 0x11 expire time, AntiDup charset, HWID shape, account state-record lifecycle " +
            "(HasRecord / TryReserve / TryMatchMoveStamp / TryValidateMove / CommitMove / CompleteReconnect / " +
            "CleanupMovedRecords), the server slot-table capacity bound, the JS26-01 code->slot index " +
            "beyond MaxServers, the JS26-03 limiter-field preservation on 0x10, the JS26-04 " +
            "AccountIndexLookup three states, the JS26-08 pinned `*` sentinel, the JS26-09 bounded " +
            "capture document, the F-1 crash dump, the F-2 LOG/LOG_ACCOUNT/LOG_CONNECT channels and the " +
            "JS29-AUD-01 atomic HWID slot reservation, and the G13 integrated-auth/env-override DB config.");
        Console.WriteLine($"SELF-TEST ASSERTIONS: {_passed} passed");
    }

    private static void VerifyRegistration()
    {
        byte[] packet = JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55901, "GameServer", 20));
        Assert(packet.Length == 0x3A, "registration length");
        Assert(packet[0] == 0xC1 && packet[1] == 0x3A && packet[2] == 0x00, "registration header");
        Assert(packet[3] == 1, "registration id");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4, 2)) == 55901, "registration port");
        Assert(JoinProtocol.ReadFixedString(packet.AsSpan(6, 50)) == "GameServer", "registration name");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(0x38, 2)) == 20, "registration server code");

        Assert(JoinProtocol.TryParseRegistration(packet, out JoinProtocol.RegistrationRequest parsed), "registration parse");
        Assert(parsed.Id == 1, "registration roundtrip id");
        Assert(parsed.Port == 55901, "registration roundtrip port");
        Assert(parsed.Name == "GameServer", "registration roundtrip name");
        Assert(parsed.ServerCode == 20, "registration roundtrip server code");

        // ChatServer-style sentinel registration (server code 0xFFFD) must parse too.
        byte[] sentinel = JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55906, "ChatServer", 0xFFFD));
        Assert(sentinel[0x38] == 0xFD && sentinel[0x39] == 0xFF, "chat server sentinel bytes");
        Assert(JoinProtocol.TryParseRegistration(sentinel, out JoinProtocol.RegistrationRequest chat), "chat server sentinel parse");
        Assert(chat.ServerCode == 0xFFFD, "chat server sentinel server code");

        // C-05 (台账 JS-C): a declared length ABOVE 0x3A still registers, because the
        // native handler reads its fields at fixed offsets and never rejects the tail.
        byte[] longer = new byte[0x3C];
        JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55907, "LongGS", 21))
            .CopyTo(longer, 0);
        longer[1] = 0x3C;
        Assert(JoinProtocol.TryParseRegistration(longer, out JoinProtocol.RegistrationRequest longParsed),
            "a registration whose declared length exceeds 0x3A still parses");
        Assert(longParsed.Name == "LongGS" && longParsed.ServerCode == 21,
            "the long registration keeps the fixed-offset fields");
        Assert(!JoinProtocol.TryParseRegistration(new byte[0x30], out _),
            "a registration shorter than 0x3A is still refused");

        // The native answers every registration with C1 08 00 01 00 00 00 00
        // before it writes the server table (sub_14000A890 case 0, immediate
        // 16779457 = 0x010008C1). The GameServer waits on this frame.
        byte[] ack = JoinProtocol.BuildRegistrationAck();
        Assert(
            ack.Length == 8 && ack[0] == 0xC1 && ack[1] == 0x08 && ack[2] == 0x00 && ack[3] == 0x01 &&
            ack[4] == 0 && ack[5] == 0 && ack[6] == 0 && ack[7] == 0,
            "registration ack bytes");

        // C1 5D 50 layout per the 2026-10-24 fix (report §三.6, recovered.c:7115-7162):
        // [3..0x13) is the 16-byte dotted IP string, [0x13..0x5D) is the 74-byte
        // service-data block. The old fixture asserted a u16 server code at [3],
        // a port at [5] and a user count at [59] — four fields the native never
        // writes into this frame.
        byte[] blob = ServerRegistry.CreateEmptyInfoBlob();
        for (int index = 0; index < blob.Length; index++)
        {
            blob[index] = (byte)(0x40 + index);
        }

        byte[] broadcast = JoinProtocol.BuildServerInfoBroadcast("127.0.0.1", blob);
        Assert(broadcast.Length == 0x5D && broadcast[0] == 0xC1 && broadcast[1] == 0x5D && broadcast[2] == 0x50,
            "server info replay header");
        Assert(JoinProtocol.ReadFixedString(broadcast.AsSpan(3, 0x10)) == "127.0.0.1",
            "server info replay carries the dotted IP at [3..0x13)");
        Assert(broadcast.AsSpan(0x13, 0x4A).SequenceEqual(blob),
            "server info replay copies the 74-byte service block at [0x13..0x5D)");
        Assert(JoinProtocol.TryParseServerInfo(broadcast, out string parsedIp, out byte[] parsedBlob),
            "server info replay round-trips through the head-0x50 parser");
        Assert(parsedIp == "127.0.0.1" && parsedBlob.AsSpan().SequenceEqual(blob),
            "server info replay round-trip payload");

        // Native golden vectors (2026-11-05): three C1 5D 50 frames the running MUPAK
        // JoinServer replayed to a fresh registration, captured verbatim over raw TCP by
        // S21-JoinServer/tools/js_native_login_echo_probe.py. Rebuilding each one from the
        // IP + 74-byte block the parser reads out must reproduce the frame byte for byte —
        // that is the first live-native pin on this layout, not just a decompiler reading.
        string[] nativeReplays =
        [
            "C15D503132372E302E302E310000000000000030313233414243442D34353637454630312D32333435363738392D41424344454630312D32333435363738392D41424344454630312D32333435363738392D4142434445463031000000",
            "C15D503139322E3136382E302E31303000000030423931423035312D44464346463742302D43373642384430442D42383731454144302D36393734364536352D30303030303031302D31373842464246462D3745463833323042000000",
            "C15D503139322E3136382E312E31303000000030423931423035312D44464346463742302D43373642384430442D42383731454144302D36393734364536352D30303030303031302D31373842464246462D3745463833323042000000",
        ];
        foreach (string hex in nativeReplays)
        {
            byte[] captured = Convert.FromHexString(hex);
            Assert(JoinProtocol.TryParseServerInfo(captured, out string goldenIp, out byte[] goldenBlob),
                "native replay parses: " + hex[..16]);
            byte[] rebuilt = JoinProtocol.BuildServerInfoBroadcast(goldenIp, goldenBlob);
            Assert(rebuilt.SequenceEqual(captured),
                "builder reproduces the native replay byte for byte: " + goldenIp);
        }

        // C1 06 41 — the 6-byte slot-gone frame (recovered.c:17598-17608).
        byte[] offline = JoinProtocol.BuildOfflineBroadcast(20);
        Assert(offline.Length == 6 && offline[0] == 0xC1 && offline[1] == 0x06 && offline[2] == 0x41 &&
               offline[3] == 0x00 && BinaryPrimitives.ReadUInt16LittleEndian(offline.AsSpan(4, 2)) == 20,
            "slot-gone broadcast bytes");
    }

    private static void VerifyLoginVectors()
    {
        byte[] request = new byte[0x78];
        request[0] = 0xC1;
        request[1] = 0x78;
        request[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4, 2), 20);
        WriteString(request.AsSpan(6, 11), "PlayerOne");
        WriteString(request.AsSpan(0x11, 27), "secret");
        WriteString(request.AsSpan(0x2C, 74), "01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF");
        request[0x76] = 0;
        Assert(JoinProtocol.TryParseLogin(request, out JoinProtocol.LoginRequest login), "login parse");
        // +4 是客户端会话号，不是服码：记录里的服码只来自注册槽表。
        Assert(SessionIndexOf(login) == 20, "login session index @4");
        Assert(login.Account == "PlayerOne", "login account @6");
        Assert(login.Password == "secret", "login password @17");
        Assert(!login.BlockedFlag, "login blocked flag clear");
        // 口令窗口必须原样留给 WZMD5：走 ASCII 解码会把 0x80-0xFF 变成 '?'。
        Assert(login.PasswordBytes.Span.SequenceEqual("secret"u8), "login carries the raw password window");

        request[0x76] = 1;
        Assert(JoinProtocol.TryParseLogin(request, out JoinProtocol.LoginRequest blocked), "blocked login parse");
        Assert(blocked.BlockedFlag, "login blocked flag set from +0x76");
        request[0x76] = 0;

        // Layout VERIFIED BY LIVE A/B (2026-09-16): the original JoinServer answers a
        // full 80-byte C1 50 01 frame in every case, with [46] = 1 success / 0 bad
        // password / 2 account-not-found / 97 HWID failure.
        byte[] response = JoinProtocol.BuildLoginResponse(20, "playerone", JoinProtocol.LoginSuccess);
        Assert(response.Length == 0x50 && response[0] == 0xC1 && response[1] == 0x50 && response[2] == 0x01,
            "login response header");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(4, 2)) == 20, "login response session idx @4");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(6, 11)) == "playerone", "login response account @6");
        Assert(response[46] == 1, "login response result code @46 (1 = success)");

        // 2026-11-05 live A/B (native head 0x01, scratch DB, four tiers harvested): the
        // SUCCESS answer is built from the same windows as the 0x40 answer, and two DB
        // mutations prove the source — bloc_code 0→3 moved [47], AccountLevel 0→4 moved
        // [52..53], AccountExpireDate moved the text at [54..73], [32..45] followed the
        // ChangePersonalCode column pick, and [24..31] carries the AccountIndex. The
        // earlier "native writes only [0..2]/[4..5]/[6..16]/[46]" reading came from
        // refusal frames, where those windows really are stale stack.
        byte[] success = JoinProtocol.BuildLoginResponse(
            20, "jsabot", JoinProtocol.LoginSuccess,
            accountIndex: 1, credential: "amon", blocCode: 3, memberGuid: 1,
            accountLevel: 4, accountExpireDate: "2031-05-06 07:08:00");
        Assert(success[24] == 1 && IsZero(success.AsSpan(25, 7)), "login success [24..31] = AccountIndex");
        Assert(JoinProtocol.ReadFixedString(success.AsSpan(32, 14)) == "amon", "login success [32..45] = credential");
        Assert(success[47] == 3, "login success [47] = bloc_code");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(success.AsSpan(48, 4)) == 1, "login success [48..51] = memb_guid");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(success.AsSpan(52, 2)) == 4, "login success [52..53] = AccountLevel");
        Assert(JoinProtocol.ReadFixedString(success.AsSpan(54, 20)) == "2031-05-06 07:08:00",
            "login success [54..73] = AccountExpireDate text");

        // Native golden vector, captured 2026-11-05 from a real JoinServer.exe (scratch
        // DB, ChangePersonalCode=1). Bytes [17..20] and [74..79] are that process's stale
        // stack, and [3] is 06 in every native answer here — both are registered
        // divergences from our deterministic zeros, so the pin compares the written
        // window [4..73] except those two spots.
        byte[] native = Convert.FromHexString(
            "C150010614006A7361626F740000000000FB3D06000000000100000000000000616D6F6E000000000000000000000103010000000400323033312D30352D30362030373A30383A303000C6D8FB7F0000");
        Assert(native.Length == 0x50, "native login success golden vector length");
        for (int index = 4; index < 74; index++)
        {
            // [17..20] is that process's stale stack (and [21..23] sits in the same
            // unwritten gap); everything else in [4..73] is a field we now reproduce.
            if (index is >= 17 and <= 23)
            {
                continue;
            }

            Assert(success[index] == native[index], $"native golden vector written window matches @ {index}");
        }

        Assert(success[3] == 0 && native[3] == 0x06, "our [3] stays clear while the native answers 06");
        Assert(IsZero(success.AsSpan(17, 7)), "our unwritten gap [17..23] stays zero");
        Assert(IsZero(success.AsSpan(74, 6)), "our [74..79] stays zero where the native leaves stack pointers");

        byte[] badPassword = JoinProtocol.BuildLoginResponse(20, "playerone", JoinProtocol.LoginBadPassword);
        Assert(badPassword[46] == 0, "bad password result code @46 (0 = mismatch)");
        Assert(badPassword[24] == 0 && badPassword[48] == 0 && IsZero(badPassword.AsSpan(54, 20)),
            "the refusal frame leaves the success-only windows at zero (native: stale stack)");
        byte[] banned = JoinProtocol.BuildLoginResponse(20, "playerone", JoinProtocol.LoginHardwareBanned);
        Assert(banned[46] == 0x61, "hardware ban result code @46 (97)");
        byte[] notFound = JoinProtocol.BuildLoginResponse(20, "playerone", JoinProtocol.LoginAccountNotFound);
        Assert(notFound[46] == 2, "account not found result code @46 (2)");
        byte[] duplicate = JoinProtocol.BuildLoginResponse(
            20, "jsabot", JoinProtocol.LoginDuplicate,
            accountIndex: 1, credential: "amon", blocCode: 3, memberGuid: 1,
            accountLevel: 4, accountExpireDate: "1900-01-01 00:00:00");
        Assert(duplicate[46] == 3, "duplicate login result code @46 (3)");
        // The measured native 3-answer carried the same field set as the 1-answer.
        Assert(duplicate[24] == 1 && duplicate[47] == 3 && duplicate[52] == 4,
            "the duplicate answer carries the success field set too");
        Assert(JoinProtocol.ReadFixedString(duplicate.AsSpan(54, 20)) == "1900-01-01 00:00:00",
            "the duplicate answer carries the expiry text too");

        // 2026-11-05 live A/B (head-0x04 reply): the native copies these windows with
        // strncpy_s(capacity, source, capacity - 1), so the last byte stays the NUL
        // terminator even when the column is blank-padded to the full width.
        byte[] serialWindow = new byte[20];
        JoinProtocol.WriteFixedString(serialWindow.AsSpan(2, JoinProtocol.SerialNumberLength), new string(' ', 14));
        Assert(serialWindow[2] == 0x20 && serialWindow[2 + JoinProtocol.SerialNumberLength - 1] == 0,
            "a full-width blank-padded serial keeps the window terminator at NUL");
        Assert(IsZero(serialWindow.AsSpan(2 + JoinProtocol.SerialNumberLength, 2)),
            "the terminator write cannot spill past the window");

        byte[] forceLogout = JoinProtocol.BuildForceLogout(20, "playerone");
        Assert(forceLogout.Length == 0x20 && forceLogout[2] == 0x30, "force logout packet");
        // C1 28 42 把记录 +0xB2 的 UserIndex 写在 [4..5]、账号写在 [6..16]
        // (recovered.c:7397-7401: local_204=reader+0x82==record+0xB2，local_202 起是账号)。
        // 契约第 1 节写 [3..4]/[5..15]，与伪码逐字节差 1；此处按伪码取证断言。
        byte[] notification = JoinProtocol.BuildAccountNotification(0x0102, "playerone");
        Assert(notification.Length == 0x28 && notification[2] == 0x42, "account notification packet");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(notification.AsSpan(4, 2)) == 0x0102,
            "account notification [4..5] = record UserIndex");
        Assert(JoinProtocol.ReadFixedString(notification.AsSpan(6, JoinProtocol.AccountLength)) == "playerone",
            "account notification account starts at [6]");
    }

    private static void VerifyJoinFrameVectors()
    {
        // JG join frame (C1 78 01, 120B): native GS pack layout — plaintext account@6,
        // password@17, client session index@4, HWID string@0x2C, MD5 flag@118.
        // Evidence: GS sub_14041D6A0 pack sequence + JS sub_14000B0D0 strlen(frame+6) read.
        byte[] join = new byte[JoinAuthProtocolFrameLength];
        join[0] = 0xC1;
        join[1] = 0x78;
        join[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(join.AsSpan(4, 2), 23001);
        WriteString(join.AsSpan(6, 10), "PlayerOne");
        WriteString(join.AsSpan(0x11, 10), "secret");
        WriteString(join.AsSpan(0x2C, 74), "01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF");

        Assert(JoinProtocol.TryParseJoinFrame(join, out JoinProtocol.LoginRequest jg), "join frame parse");
        Assert(SessionIndexOf(jg) == 23001, "join frame client session index");
        Assert(jg.Account == "PlayerOne", "join frame account");
        Assert(jg.Password == "secret", "join frame password");
        Assert(jg.HardwareId.StartsWith("01234567"), "join frame hwid");

        // 契约第 2 节第 6 条（纯解析层）：[0x76] 是 GS 的 MD5 模式戳（本构建恒 0），
        // 非零在宿主侧＝跳过重复登录支的门（0x14000b6f1），解析层只如实暴露置位与否。
        Assert(!jg.BlockedFlag, "join frame 0x76=0 is not blocked");
        join[0x76] = 1;
        Assert(JoinProtocol.TryParseJoinFrame(join, out JoinProtocol.LoginRequest blockedJoin), "blocked join frame parse");
        Assert(blockedJoin.BlockedFlag, "join frame 0x76=1 raises the blocked flag");
        join[0x76] = 0;

        // short frame must be rejected by both parsers (no fallback confusion)
        byte[] shortFrame = new byte[0x1B];
        shortFrame[0] = 0xC1;
        shortFrame[1] = 0x78;
        shortFrame[2] = 0x01;
        Assert(!JoinProtocol.TryParseJoinFrame(shortFrame, out _), "join frame too short");
    }

    private const int JoinAuthProtocolFrameLength = 120;

    private static void VerifyDisconnectVector()
    {
        byte[] request = new byte[0x31];
        request[0] = 0xC1;
        request[1] = 0x31;
        request[2] = 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4, 2), 20);
        WriteString(request.AsSpan(6, 11), "PlayerOne");
        request[0x30] = 1;
        Assert(JoinProtocol.TryParseDisconnect(request, out JoinProtocol.DisconnectRequest disconnect), "disconnect parse");
        Assert(disconnect.SessionIndex == 20, "disconnect session index @4");
        Assert(disconnect.Account == "PlayerOne", "disconnect account @6");
        Assert(disconnect.Flag == 1, "disconnect flag @0x30");

        // Layout from the IDA stack frame of sub_14000C3F0 (buffer based at n10433,
        // rbp-0xD0): head word at +0, constant 2 at +2, request word at +4, the
        // 26-byte request mirror at +6, and the status byte (v15, rbp-0xB0) at +32.
        byte[] response = JoinProtocol.BuildDisconnectResponse(20, "playerone", 1);
        Assert(response.Length == 0x28 && response[0] == 0xC1 && response[1] == 0x28 && response[2] == 0x02,
            "disconnect response header");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(4, 2)) == 20, "disconnect response session idx @4");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(6, 11)) == "playerone", "disconnect response account @6");
        Assert(response[32] == 1, "disconnect result offset @32");
        Assert(JoinProtocol.BuildDisconnectResponse(20, "playerone", 0)[32] == 0, "disconnect failure flag @32");

        // The native fills this answer from raw request bytes (recovered.c:8125-8131,
        // executed before the [0x30] gate), so the sender's case and any bytes after
        // its NUL come back untouched — measured against a live native on 2026-11-05,
        // where the request's "JsAbOt\0\xaa\xbb\xcc\xdd" echoed whole while the
        // string-rendered path lowered it and dropped the tail.
        byte[] rawWindow = [.. "MixEdOne"u8, 0, 0xAA, 0xBB];
        Assert(JoinProtocol.TryParseDisconnect(request, out JoinProtocol.DisconnectRequest windowed)
               && windowed.AccountWindow.Span.SequenceEqual(request.AsSpan(6, JoinProtocol.AccountLength)),
            "disconnect parse keeps the request's raw account window");
        byte[] echoed = JoinProtocol.BuildDisconnectResponse(20, "mixedone", 1, 0, rawWindow);
        Assert(echoed.AsSpan(6, JoinProtocol.AccountLength).SequenceEqual(rawWindow),
            "head 0x02 echoes the request account window verbatim (case and post-NUL tail preserved)");

        byte[] restoredWindow = JoinProtocol.BuildRestoreResponse(
            9, "MixEdOne", 1, JoinProtocol.RestoreAccepted, accountWindow: rawWindow);
        Assert(restoredWindow.AsSpan(6, 8).SequenceEqual("mixedone"u8)
               && restoredWindow[14] == 0 && restoredWindow[15] == 0xAA && restoredWindow[16] == 0xBB,
            "head 0x40 lowercases the account part but keeps the raw tail (live native frame, 2026-11-05)");
    }

    private static void VerifyConnectVector()
    {
        byte[] request = new byte[0x30];
        request[0] = 0xC1;
        request[1] = 0x30;
        request[2] = 0x04;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4, 2), 20);
        WriteString(request.AsSpan(6, 11), "PlayerOne");
        WriteString(request.AsSpan(0x11, 11), "PlayerOne");
        request.AsSpan(0x20, 16).Fill(0xAB);
        Assert(JoinProtocol.TryParseConnect(request, out JoinProtocol.ConnectRequest connect), "connect parse");
        Assert(connect.SessionIndex == 20, "connect session index @4");
        Assert(connect.Account == "PlayerOne", "connect account @6");
        Assert(connect.AccountEcho == "PlayerOne", "connect account echo @17");
        Assert(connect.Ticket.Length == 16, "connect ticket is the 16-byte stamp window");
        Assert(connect.Ticket.Span[0] == 0xAB, "connect ticket comes from +0x20");
        // head 0x04 never reads the HWID: that field only exists on the login frame.
        Assert(connect.HardwareId.Length == 0, "connect request carries no hwid");

        // Offsets from the IDA stack frame of sub_14000CCD0 (response buffer based
        // at n22721): serial @ +28 (14B), STATUS @ +42, bloc @ +43, level @ +54,
        // expire date @ +56 (20B).
        byte[] response = JoinProtocol.BuildConnectResponse(20, "playerone", "playerone", 1, "S123456789012", 0, 5, "2026-12-31");
        Assert(response.Length == 0x58 && response[0] == 0xC1 && response[1] == 0x58 && response[2] == 0x04,
            "connect response header");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(4, 2)) == 20, "connect response session idx @4");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(6, 11)) == "playerone", "connect response account @6");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(17, 11)) == "playerone", "connect response echo @17");

        // Live native (2026-11-05) splits the two windows by PROVENANCE, not by name:
        // [6..16] comes from the request account the handler lowercases in place, so
        // the case goes but the bytes after the NUL stay; [17..27] is copied from
        // request +0x11, which nothing normalises, so it comes back untouched.
        byte[] connectWindow = [.. "MixEdOne"u8, 0, 0xAA, 0xBB];
        byte[] connectEchoWindow = [.. "OtHerCas"u8, 0, 0xCC, 0xDD];
        byte[] windowed = JoinProtocol.BuildConnectResponse(
            20, "mixedone", "othercase", JoinProtocol.ConnectRejected, string.Empty, 0, 0, string.Empty,
            seedStateBlob: false, accountWindow: connectWindow, accountEchoWindow: connectEchoWindow);
        Assert(windowed.AsSpan(6, 8).SequenceEqual("mixedone"u8)
               && windowed[14] == 0 && windowed[15] == 0xAA && windowed[16] == 0xBB,
            "head 0x04 lowers the account part of [6..16] but keeps the raw tail");
        Assert(windowed.AsSpan(17, 11).SequenceEqual(connectEchoWindow),
            "head 0x04 echoes request +0x11 verbatim at [17..27]");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(28, 14)) == "S123456789012", "connect serial offset @28");
        Assert(response[42] == 1, "connect result offset @42");
        Assert(response[43] == 0, "connect bloc offset @43");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(54, 2)) == 5, "connect account level offset @54");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(56, 20)) == "2026-12-31", "connect expire date offset @56");
    }

    private static void VerifyAccountLevelVectors()
    {
        byte[] levelRequest = new byte[0x24];
        levelRequest[0] = 0xC1;
        levelRequest[1] = 0x24;
        levelRequest[2] = 0x05;
        BinaryPrimitives.WriteUInt16LittleEndian(levelRequest.AsSpan(4, 2), 20);
        WriteString(levelRequest.AsSpan(6, JoinProtocol.AccountLength), "PlayerOne");
        BinaryPrimitives.WriteUInt64LittleEndian(levelRequest.AsSpan(24, 8), 0x1122334455667788);
        Assert(JoinProtocol.TryParseAccountLevel(levelRequest, out string levelAccount, out ulong levelEcho),
            "account-level request parse");
        Assert(levelAccount == "PlayerOne", "account-level request account @6");
        Assert(levelEcho == 0x1122334455667788, "account-level request echo @24");

        // C1 38 05, 56 bytes -- level at [32], expiry at [34..53], echo at [24..31].
        byte[] levelResponse = JoinProtocol.BuildAccountLevelResponse(20, "playerone", 0x1122334455667788, 7, "2099-01-01");
        Assert(levelResponse.Length == 0x38 && levelResponse[1] == 0x38 && levelResponse[2] == 0x05,
            "account-level response header");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(levelResponse.AsSpan(4, 2)) == 20,
            "account-level response session idx @4");
        Assert(JoinProtocol.ReadFixedString(levelResponse.AsSpan(6, JoinProtocol.AccountLength)) == "playerone",
            "account-level response account @6");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(levelResponse.AsSpan(24, 8)) == 0x1122334455667788,
            "account-level response echo @24");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(levelResponse.AsSpan(32, 2)) == 7,
            "account-level response level @32");
        Assert(JoinProtocol.ReadFixedString(levelResponse.AsSpan(34, JoinProtocol.ExpireDateLength)) == "2099-01-01",
            "account-level response expiry @34");
        // [3] must stay clear: writing a server code there used to clobber the
        // session index at [4..5], which would misroute the reply upstream.
        Assert(levelResponse[3] == 0, "account-level response keeps [3] clear");

        // 库无行时原生回 0（旧断言写的是 0xFFFF，那是「列缺失」的 bloc_code 语义，不是等级）。
        byte[] missingRow = JoinProtocol.BuildAccountLevelResponse(20, "playerone", 0, 0, "");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(missingRow.AsSpan(32, 2)) == 0,
            "a missing level row reports level 0 at [32..33]");
    }

    /// <summary>
    /// 契约第 2 节第 3 条（缺陷：0x11 只取等级、有效期被常量 0 覆盖，导致每次改等级
    /// 都把 AccountExpireTime 清零）。原生 case 0x11 读三个 varargs：账号 +6、
    /// 等级 +0x12、有效期 +0x14（recovered.c:7301-7304），长度门因此是 0x18。
    /// </summary>
    private static void VerifySetAccountLevelExpire()
    {
        byte[] request = new byte[0x18];
        request[0] = 0xC1;
        request[1] = 0x18;
        request[2] = 0x11;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4, 2), 20);
        WriteString(request.AsSpan(6, JoinProtocol.AccountLength), "PlayerOne");
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(0x12, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(0x14, 4), 0x5F5E100);

        Assert(JoinProtocol.TryParseSetAccountLevel(request, out string account, out ushort level, out uint expireTime),
            "set-account-level parse");
        Assert(account == "PlayerOne", "set-account-level account @6");
        Assert(level == 3, "set-account-level level @0x12");
        Assert(expireTime == 0x5F5E100, "set-account-level expire time @0x14");

        // 0x14 字节的老帧连 ×0x12 的等级都在，但 +0x14 的 DWORD 越界 → 必须整帧拒。
        byte[] shortFrame = request[..0x14].ToArray();
        Assert(!JoinProtocol.TryParseSetAccountLevel(shortFrame, out _, out _, out _),
            "a set-account-level frame shorter than 0x18 is refused");
    }

    private static void VerifyConnectShortVector()
    {
        byte[] request = new byte[0x3A];
        request[0] = 0xC1;
        request[1] = 0x3A;
        request[2] = 0x03;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4, 2), 41);
        WriteString(request.AsSpan(6, JoinProtocol.AccountLength), "PlayerOne");
        BinaryPrimitives.WriteUInt64LittleEndian(request.AsSpan(24, 8), 0x00A1B2C3D4E5F607);
        request[32] = 0xDE;
        request[33] = 0xAD;
        // [46..47] is read twice by the native -- once as part of the qword at
        // +44 and once as the target server code -- so the fixture has to keep
        // both readings consistent.
        BinaryPrimitives.WriteUInt64LittleEndian(request.AsSpan(44, 8), 0x0203040500160708);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(46, 2), 22);
        request[52] = 1; // 0x34
        request[53] = 2; // 0x35

        Assert(JoinProtocol.TryParseConnectShort(request, out JoinProtocol.ConnectShortRequest parsed),
            "connect-short request parse");
        Assert(parsed.SessionIndex == 41, "connect-short session index @4");
        Assert(parsed.Account == "PlayerOne", "connect-short account @6");
        Assert(parsed.Echo == 0x00A1B2C3D4E5F607, "connect-short echo @24");
        Assert(parsed.Stamp == 0x0203040500160708, "connect-short stamp @44");
        Assert(parsed.SourceServerCode == 0x0708, "connect-short source server code @0x2C");
        Assert(parsed.TargetServerCode == 22, "connect-short target server code @0x2E");
        Assert(parsed.RateLimitFlag == 1, "connect-short rate limit flag @0x34");
        Assert(parsed.RateLimitIndex == 2, "connect-short rate limit index @0x35");
        Assert(parsed.StateBlob.Span[0] == 0xDE, "connect-short state blob first byte");
        Assert(parsed.StateBlob.Span[1] == 0xAD, "connect-short state blob second byte");

        // GetTickCount 派生的 16 字节块：既进响应 [52..67]，也进记录 +0xC8
        //（recovered.c:8477-8483 组块、:8523-8526 写响应）。
        byte[] tickBlock = JoinProtocol.BuildTickStateStamp(0x01020304);
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(tickBlock.AsSpan(0, 4)) == 0x01020304, "tick block [0..3] = tick");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(tickBlock.AsSpan(4, 4)) == 0x01020304 % 0x2710,
            "tick block [4..7] = tick % 0x2710");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(tickBlock.AsSpan(8, 4)) == 0x01020304 % 0x309,
            "tick block [8..11] = tick % 0x309");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(tickBlock.AsSpan(12, 4)) == 0x01020304 % 0x22CF,
            "tick block [12..15] = tick % 0x22CF");

        // C1 48 03, 72 bytes -- status at [43], not [42] or [46].
        byte[] accepted = JoinProtocol.BuildConnectShortResponse(
            41, "playerone", 0x00A1B2C3D4E5F607, [0xDE, 0xAD], 0x0203040500160708, tickBlock, JoinProtocol.ConnectShortAccepted);
        Assert(accepted.Length == 0x48 && accepted[1] == 0x48 && accepted[2] == 0x03, "connect-short response header");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(accepted.AsSpan(4, 2)) == 41, "connect-short response session idx @4");
        Assert(JoinProtocol.ReadFixedString(accepted.AsSpan(6, JoinProtocol.AccountLength)) == "playerone",
            "connect-short response account @6");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(accepted.AsSpan(24, 8)) == 0x00A1B2C3D4E5F607,
            "connect-short response echo @24");
        Assert(accepted[32] == 0xDE && accepted[33] == 0xAD, "connect-short response state blob @32");
        Assert(accepted[43] == JoinProtocol.ConnectShortAccepted, "connect-short status @43");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(accepted.AsSpan(44, 8)) == 0x0203040500160708,
            "connect-short stamp echo @44");
        Assert(accepted.AsSpan(52, 16).SequenceEqual(tickBlock), "connect-short accepted path writes the tick block @52..67");

        // The tick-derived tail at [44..67] is written only on the accepted path.
        byte[] limited = JoinProtocol.BuildConnectShortResponse(
            41, "playerone", 0, [], 0, [], JoinProtocol.ConnectShortRateLimited);
        Assert(limited[43] == JoinProtocol.ConnectShortRateLimited, "connect-short rate-limited status @43");
        Assert(limited.AsSpan(44, 24).SequenceEqual(new byte[24]),
            "connect-short rate-limited path leaves the [44..67] tail clear");

        // Head 0x03 normalises nothing: the live native answered the hostile window
        // back byte for byte (2026-11-05), so the reply is a raw copy of request
        // [6..16] rather than the handler's lowercased lookup key.
        byte[] moveWindow = [.. "MixEdOne"u8, 0, 0xAA, 0xBB];
        byte[] echoedMove = JoinProtocol.BuildConnectShortResponse(
            41, "mixedone", 0, [], 0, [], 0, accountWindow: moveWindow);
        Assert(echoedMove.AsSpan(6, JoinProtocol.AccountLength).SequenceEqual(moveWindow),
            "head 0x03 echoes the request account window verbatim (case + post-NUL tail)");
    }

    /// <summary>
    /// 契约第 2 节第 4 条（缺陷：0x04 响应 [44..52] 曾写 0xFFFF/0xFFFFFFFF 占位，
    /// 刚被接管的服永远学不到转移的 last/map/尾部标志）。逐字节取证见
    /// recovered.c:8755-8761 与 build\gap_js\JS_FIX_SPEC_2026-11.md：
    /// <code>
    /// [44..45] record+0xC0  (0x03 帧 +0x2C)
    /// [46..47] record+0xC4  (0x03 帧 +0x30)  ← +0xC2 被跳过
    /// [48]     record+0xC6  (+0x32)
    /// [49]     record+0xC7  (+0x33)
    /// [50]     record+0xE0  (+0x36)
    /// [51]     record+0xE1  (+0x37)
    /// [52]     record+0xE2  (+0x38)
    /// [53]     无写者（栈残留，此处恒 0）
    /// </code>
    /// 契约第 2 节第 4 条把 [46..47] 记作 next、[48..49] 记作 map、[50]/[51] 记作 tail6/7，
    /// 与上面两处取证差两字节；按契约第 4 节「以取证文件为准」，此处断言取证结论。
    /// </summary>
    private static void VerifyConnectResponseStateBlob()
    {
        byte[] seeded = JoinProtocol.BuildConnectResponse(
            9, "playerone", "playerone", 1, "SN", 0xA5, 3, "2099-01-01",
            seedStateBlob: true,
            lastServerCode: 0x0102,
            map: 0x0304,
            mapTail6: 0x05,
            mapTail7: 0x06,
            moveTail36: 0x07,
            moveTail37: 0x08,
            moveTail38: 0x09);

        Assert(BinaryPrimitives.ReadUInt16LittleEndian(seeded.AsSpan(44, 2)) == 0x0102,
            "connect response [44..45] = record +0xC0 last server code");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(seeded.AsSpan(46, 2)) == 0x0304,
            "connect response [46..47] = record +0xC4 map word");
        Assert(seeded[48] == 0x05, "connect response [48] = record +0xC6 map tail");
        Assert(seeded[49] == 0x06, "connect response [49] = record +0xC7 map tail");
        Assert(seeded[50] == 0x07, "connect response [50] = record +0xE0 move tail");
        Assert(seeded[51] == 0x08, "connect response [51] = record +0xE1 move tail");
        Assert(seeded[52] == 0x09, "connect response [52] = record +0xE2 move tail");
        Assert(seeded[53] == 0, "connect response [53] has no writer and stays clear");
        Assert(seeded[43] == 0xA5, "connect response [43] = bloc code");

        byte[] unseeded = JoinProtocol.BuildConnectResponse(
            9, "playerone", "playerone", 1, "SN", 0xA5, 3, "2099-01-01",
            seedStateBlob: false,
            lastServerCode: 0x0102,
            map: 0x0304,
            mapTail6: 0x05,
            mapTail7: 0x06,
            moveTail36: 0x07,
            moveTail37: 0x08,
            moveTail38: 0x09);
        Assert(unseeded.AsSpan(43, 10).SequenceEqual(new byte[10]), "seedStateBlob:false leaves [43..52] clear");
        Assert(unseeded[42] == 1, "seedStateBlob:false still writes the status byte @42");
    }

    private static void VerifyRestoreVector()
    {
        // head 0x40 reuses the LOGIN frame shape: sub_14000D480 stores the same
        // 0x50C1 immediate as the login handler, not the connect handler's 0x58C1.
        byte[] accepted = JoinProtocol.BuildRestoreResponse(9, "PlayerOne", 4242, JoinProtocol.RestoreAccepted, "SN-0001");
        Assert(accepted.Length == 0x50 && accepted[1] == 0x50 && accepted[2] == 0x01, "restore response header");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(accepted.AsSpan(4, 2)) == 9, "restore response session idx @4");
        Assert(JoinProtocol.ReadFixedString(accepted.AsSpan(6, JoinProtocol.AccountLength)) == "playerone",
            "restore response account @6");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(accepted.AsSpan(24, 8)) == 4242, "restore account index @24");
        Assert(JoinProtocol.ReadFixedString(accepted.AsSpan(32, JoinProtocol.SerialNumberLength)) == "SN-0001",
            "restore credential @32");
        Assert(accepted[46] == JoinProtocol.RestoreAccepted, "restore status @46");

        byte[] failed = JoinProtocol.BuildRestoreResponse(9, "playerone", 0, JoinProtocol.RestoreFailed);
        Assert(failed.Length == 0x50, "restore failure length");
        Assert(failed[46] == 25, "restore failure status is 25 at [46]");
        Assert(failed[24] == 0 && failed[25] == 0, "restore failure leaves the account index clear");

        // The two heads must not collapse into one another: the connect frame is
        // 88 bytes with its status at [42], the restore frame 80 bytes with the
        // status at [46] and nothing at [42].
        byte[] connect = JoinProtocol.BuildConnectResponse(9, "playerone", "playerone", 1, "SN", 0, 3, "2099-01-01");
        Assert(connect.Length == 0x58, "connect frame length stays 88");
        Assert(connect[1] == 0x58 && connect[2] == 0x04, "connect frame head stays C1 58 04");
        Assert(connect[42] == 1, "connect status sits at [42]");
        Assert(accepted[42] == 0, "restore frame has no status at [42]");
    }

    /// <summary>
    /// The native GameServer restore sender <c>sub_1404355D0</c>
    /// (<c>RestoreOfflineConnectAllRecv</c>) emits <c>C1 12 40</c> — 18 bytes,
    /// session index at [4..5] and account at [6..16]. The old
    /// <c>&gt;= 0x30</c> gate rejected it, so no state record was ever created.
    /// The wide 48-byte shape stays accepted for the bench and older callers.
    /// </summary>
    private static void VerifyRestoreRequestShapes()
    {
        var native = new byte[0x12];
        native[0] = 0xC1;
        native[1] = 0x12;
        native[2] = 0x40;
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(4, 2), 0x0102);
        JoinProtocol.WriteFixedString(native.AsSpan(6, JoinProtocol.AccountLength), "NativeGs");

        Assert(JoinProtocol.TryParseRestore(native, out JoinProtocol.ConnectRequest shortRequest),
            "the native C1 12 40 (18B) restore request parses");
        Assert(shortRequest.SessionIndex == 0x0102 && shortRequest.Account == "NativeGs",
            "short restore: [4..5]=session index, [6..16]=account");
        Assert(shortRequest.AccountEcho.Length == 0 && shortRequest.Ticket.Length == 0,
            "short restore leaves the wide-only echo/ticket fields empty");

        Assert(!JoinProtocol.TryParseRestore(native.AsSpan(0, 0x11), out _),
            "a 17-byte restore is truncated and refused");
        Assert(!JoinProtocol.TryParseRestore(new byte[0x12], out _),
            "a zeroed frame fails the C1/0x40 head gate");

        var wide = new byte[0x30];
        wide[0] = 0xC1;
        wide[1] = 0x30;
        wide[2] = 0x40;
        BinaryPrimitives.WriteUInt16LittleEndian(wide.AsSpan(4, 2), 0x0203);
        JoinProtocol.WriteFixedString(wide.AsSpan(6, JoinProtocol.AccountLength), "WideGs");
        JoinProtocol.WriteFixedString(wide.AsSpan(0x11, JoinProtocol.AccountLength), "WideGs");
        BinaryPrimitives.WriteUInt64LittleEndian(wide.AsSpan(0x18, 8), 0xAABBCCDDUL);
        // Deliberate garbage past the echo window: request +0x1C..+0x1F is read by no
        // native handler, so it must not reach any parsed field.
        wide[0x1C] = 0x5A;
        wide[0x1D] = 0x5B;
        wide.AsSpan(0x20, 16).Fill(0x5A);

        Assert(JoinProtocol.TryParseRestore(wide, out JoinProtocol.ConnectRequest wideRequest),
            "the 48-byte restore shape remains accepted");
        Assert(wideRequest.SessionIndex == 0x0203 && wideRequest.Account == "WideGs" &&
               wideRequest.AccountEcho == "WideGs",
            "wide restore keeps the account and the 11-byte account echo (request +0x11..+0x1B)");
        // Head 0x04 copies request +0x11..+0x1B as the echo (C:8684-8685), so
        // +0x18..+0x1B are string bytes and +0x1C..+0x1F belong to no field: the old
        // ConnectRequest.Identity that read a qword at +0x18 was a phantom (2026-10-25).
        Assert(wideRequest.Ticket.Span.SequenceEqual(wide.AsSpan(0x20, 16)),
            "wide restore keeps the 16-byte ticket window and does not extend left");
    }

    /// <summary>
    /// 2026-10-25 取证轮：account state record 的 <c>+0x40</c> 就是 head 0x40 从
    /// <c>SELECT AccountIndex FROM AccountCharacter</c> 存进去的那 8 字节
    /// （<c>JoinServer_recovered.c:9286-9295</c>，<c>local_f8 = local_140</c>），
    /// 它在 wire 上一共有三个读者：
    /// head-0x04 回复 <c>[80..87]</c>（C:8722）、<c>C1 20 30</c> 强踢 <c>[24..31]</c>（C:7825）、
    /// 清扫推的 <c>C1 28 02</c> <c>[24..31]</c>（FUN_14000dc30）。
    /// head-0x40 回复还额外带 bloc_code / memb_guid / AccountLevel / AccountExpireDate
    /// 于 <c>[47..73]</c>（C:9245-9273）—— 本轮之前整段缺失。
    /// </summary>
    private static void VerifyRecordIndexEcho()
    {
        byte[] accepted = JoinProtocol.BuildConnectResponse(
            41, "tester", "Tester", JoinProtocol.ConnectAccepted, "SN-0001", 3, 12, "2099-01-01",
            accountIndex: 0x7766554433221100);
        Assert(accepted.Length == 0x58, "the connect response stays 88 bytes");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(accepted.AsSpan(80, 8)) == 0x7766554433221100UL,
            "connect response [80..87] carries record +0x40 (the AccountIndex)");
        Assert(accepted[76] == 0 && accepted[77] == 0 && accepted[78] == 0 && accepted[79] == 0,
            "the [76..79] hole between the 20-byte date and [80] has no writer and stays zero");

        byte[] defaulted = JoinProtocol.BuildConnectResponse(
            41, "tester", "Tester", JoinProtocol.ConnectRejected, string.Empty, 0, 0, string.Empty,
            seedStateBlob: false);
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(defaulted.AsSpan(80, 8)) == ulong.MaxValue,
            "a connect response built without a record keeps the native -1 initializer at [80..87]");
        Assert(defaulted[42] == JoinProtocol.ConnectRejected && defaulted[43] == 0 && defaulted[44] == 0,
            "the seedStateBlob=false shape still leaves [43..52] zeroed");

        byte[] kick = JoinProtocol.BuildForceLogout(700, "tester", 0x0BADF00D);
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(kick.AsSpan(24, 8)) == 0x0BADF00DUL,
            "the C1 20 30 kick carries record +0x40 at [24..31]");

        byte[] restore = JoinProtocol.BuildRestoreResponse(
            41, "tester", 0x7766554433221100, JoinProtocol.RestoreAccepted, "pwd-or-serial",
            blocCode: 3, memberGuid: 0xAABBCCDD, accountLevel: 250, accountExpireDate: "2099-01-01 00:00:00");
        Assert(restore.Length == 0x50, "the restore response stays 80 bytes");
        Assert(restore[46] == JoinProtocol.RestoreAccepted, "restore response [46] is the status");
        Assert(restore[47] == 3, "restore response [47] carries MEMB_INFO.bloc_code (C:9245-9251)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(restore.AsSpan(48, 4)) == 0xAABBCCDD,
            "restore response [48..51] carries MEMB_INFO.memb_guid (C:9236-9242)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(restore.AsSpan(52, 2)) == 250,
            "restore response [52..53] carries WZ_GetAccountLevel AccountLevel (C:9257-9263)");
        Assert(JoinProtocol.ReadFixedString(restore.AsSpan(54, JoinProtocol.ExpireDateLength)) == "2099-01-01 00:00:00",
            "restore response [54..73] carries AccountExpireDate (C:9266-9273)");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(restore.AsSpan(24, 8)) == 0x7766554433221100UL,
            "restore response [24..31] still carries the AccountIndex that lands in record +0x40");

        byte[] restoreReject = JoinProtocol.BuildRestoreResponse(41, "tester", 0, JoinProtocol.RestoreFailed);
        Assert(restoreReject[47] == 0 && restoreReject[48] == 0 && restoreReject[52] == 0
               && restoreReject[54] == 0 && restoreReject[73] == 0,
            "a restore reject leaves the [47..73] window at zeros instead of inventing sentinels");
    }

    private static void VerifyUserCountVector()
    {
        // 契约第 2 节第 1 条（缺陷：0x20 把 req+6 读了两遍）。原生 7310/7311：
        // req+4 → CurUserCount、req+6 → MaxUserCount，两个不同槽位。
        byte[] update = new byte[10];
        update[0] = 0xC1;
        update[1] = 0x0A;
        update[2] = 0x20;
        BinaryPrimitives.WriteUInt16LittleEndian(update.AsSpan(4, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(update.AsSpan(6, 2), 200);
        update[8] = 50;
        update[9] = 7;
        Assert(JoinProtocol.TryParseUserCount(update, out JoinProtocol.UserCountUpdate parsed), "user count parse");
        Assert(parsed.CurUserCount == 1, "user count +4 = CurUserCount");
        Assert(parsed.MaxUserCount == 200, "user count +6 = MaxUserCount");
        Assert(parsed.Percent == 50, "user count +8 = percent");
        Assert(parsed.Flag == 7, "user count +9 = flag");
        // 回归桩：两个字段必须能在同一帧里取到不同值（读 +6 两遍的实现做不到）。
        Assert(parsed.CurUserCount != parsed.MaxUserCount, "Cur and Max come from different request slots");

        // ★ 2026-10-17：发给 ConnectServer 的 8B UDP 心跳（原版 sub_140009880，head 0x02）。
        //   旧实现把 12B / 0x40 的 **TCP 广播帧**当 UDP 发 ⇒ CS 每拍都判 head 40 丢弃。
        //   2026-10-27（JS27-03）：帧尾 u32 = QueueSize（队列积压），不是在线账号数 ——
        //   IDA 侧确认该全局是 CSocketManager 内嵌队列对象的 +0x20 元素计数。
        byte[] udp = JoinProtocol.BuildUdpStatusPacket(1234);
        Assert(udp.Length == 8 && udp[0] == 0xC1 && udp[1] == 0x08, "udp status header C1 08");
        Assert(udp[2] == 0x02, "udp status head = 0x02 (JoinServer heartbeat, not 0x40)");
        Assert(udp[3] == 0x00, "udp status [3] = 0 (native writes a reused RECT byte there)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(udp.AsSpan(4, 4)) == 1234, "udp status QueueSize @4 LE");
        Assert(JoinProtocol.BuildUdpStatusPacket(0).AsSpan(4, 4).SequenceEqual(new byte[4]), "udp status zero queue");
    }

    /// <summary>
    /// 契约第 2 节第 2 条（缺陷：C1 0C 40 曾写成 [3..4]=count、[5..6]=服码，
    /// 于是每个接收方都读错服号和人数）。原生 7317-7321：
    /// [4..5]=注册槽的服码、[6..7]=Cur、[8..9]=Max、[10]=req+8、[11]=req+9，
    /// [3] 原版恒写 01（JS27-08 + 2026-11-05 真机复测），语义未名 ⇒ 我方保持 0。
    /// </summary>
    private static void VerifyUserCountBroadcastLayout()
    {
        byte[] packet = JoinProtocol.BuildUserCountPacket(20, 1, 200, 50, 7);
        Assert(packet.Length == 12, "user count broadcast length");
        Assert(packet[0] == 0xC1 && packet[1] == 0x0C && packet[2] == 0x40, "user count broadcast header");
        // JS27-08: the native's [3] was measured as a constant 01; we keep the
        // deterministic 0 (stale stack, not a protocol field). Change only if a
        // real GameServer reads this byte. Re-measured on the live native 2026-11-05
        // (seven C1 0C 40 frames, five server codes) and two candidate sources were
        // falsified there: not the registration's declared Id (1 vs 154 both -> 01),
        // not the reporter's percent/flag (varying them moved only [10]/[11]).
        Assert(packet[3] == 0, "user count broadcast [3] stays clear");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4, 2)) == 20, "user count broadcast [4..5] = server code");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(6, 2)) == 1, "user count broadcast [6..7] = CurUserCount");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(8, 2)) == 200, "user count broadcast [8..9] = MaxUserCount");
        Assert(packet[10] == 50, "user count broadcast [10] = percent");
        Assert(packet[11] == 7, "user count broadcast [11] = flag");
    }

    /// <summary>
    /// Golden frames captured off the live MUPAK JoinServer (2026-11-05,
    /// S21-JoinServer/tools/js_native_login_echo_probe.py --suite). They pin two things
    /// the ledgers had only ever derived from pseudocode: which offsets the native
    /// actually places the user numbers into, and what it answers on the head-0x02
    /// [0x30]==1 short-circuit. Bytes the native leaves unstable or unwritten are masked
    /// explicitly, one range at a time — never the whole frame.
    /// </summary>
    private static void VerifyNativeGoldenVectors()
    {
        // C1 0C 40 — the same slot (server code 233) reported three different loads.
        byte[][] countFrames =
        [
            [0xC1, 0x0C, 0x40, 0x01, 0xE9, 0x00, 0x07, 0x00, 0x2C, 0x01, 0x00, 0x00],
            [0xC1, 0x0C, 0x40, 0x01, 0xE9, 0x00, 0x0B, 0x00, 0x90, 0x01, 0x05, 0x07],
            [0xC1, 0x0C, 0x40, 0x01, 0xE9, 0x00, 0x63, 0x00, 0xFF, 0xFF, 0xFF, 0x01],
        ];
        (ushort Cur, ushort Max, byte Percent, byte Flag)[] reports =
        [
            (7, 300, 0, 0),
            (11, 400, 5, 7),
            (99, ushort.MaxValue, 255, 1),
        ];
        for (int index = 0; index < countFrames.Length; index++)
        {
            byte[] native = countFrames[index];
            (ushort cur, ushort max, byte percent, byte flag) = reports[index];
            byte[] ours = JoinProtocol.BuildUserCountPacket(233, cur, max, percent, flag);
            Assert(ours.Length == native.Length, "native user-count frame length matches");
            // [3] is the native's unnamed constant 01 (JS27-08; re-measured live, and
            // falsified as both an echo of the registration id and of percent/flag).
            // Ours stays 0 — the documented divergence, asserted rather than assumed.
            Assert(ours[3] == 0 && native[3] == 0x01, "user-count [3] is the known native constant");
            Assert(ours.AsSpan(4).SequenceEqual(native.AsSpan(4)),
                $"user-count [4..12) reproduces the native frame byte for byte (cur={cur} max={max})");
        }

        // C1 28 02 — head 0x02 with [0x30]==1 for an account the database does not have.
        // The native answered 40B carrying result 1: the short-circuit branch is real and
        // runs no SQL. Across four captures [3] held 0x48, [17] flipped between 0x00 and
        // 0x67, and [33..39] flipped between seven 0xFF and seven 0x00 — all three are
        // residue the rewrite zeroes, so they are masked individually.
        byte[] nativeDisconnect =
        [
            0xC1, 0x28, 0x02, 0x48, 0x34, 0x12,
            0x6A, 0x73, 0x7A, 0x7A, 0x61, 0x62, 0x73, 0x65, 0x6E, 0x74, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, 0x00,
            0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
        ];
        byte[] oursDisconnect = JoinProtocol.BuildDisconnectResponse(
            0x1234, "jszzabsent", 1, 0x0011223344556677UL);
        Assert(oursDisconnect.Length == nativeDisconnect.Length, "native disconnect reply length matches");
        Assert(oursDisconnect[2] == 0x02 && nativeDisconnect[2] == 0x02, "disconnect reply keeps head 0x02");
        Assert(nativeDisconnect[32] == 1 && oursDisconnect[32] == 1,
            "head 0x02 [0x30]==1 answers result 1 on the native — the short-circuit branch is real");
        Assert(oursDisconnect.AsSpan(4, 2).SequenceEqual(nativeDisconnect.AsSpan(4, 2)),
            "disconnect reply echoes the request UserIndex at [4..6)");
        Assert(oursDisconnect.AsSpan(6, 11).SequenceEqual(nativeDisconnect.AsSpan(6, 11)),
            "disconnect reply carries the 11-byte account at [6..17)");
        Assert(oursDisconnect.AsSpan(18, 6).SequenceEqual(nativeDisconnect.AsSpan(18, 6)),
            "disconnect reply [18..24) is zero on both sides");
        Assert(oursDisconnect.AsSpan(24, 8).SequenceEqual(nativeDisconnect.AsSpan(24, 8)),
            "disconnect reply echoes the request stamp at [24..32)");

        // C1 28 42 — head 0x30 account-query notification, captured live on the
        // isolated native (2026-11-05, tools/js_native_account_query_probe.py):
        // the owner slot (registered code == record's server code) receives one
        // 40B frame with the login-request UserIndex at [4..6) and the record's
        // lower-case account at [6..17) — even when the query window carried
        // 'JsAbOt'+NUL+AA BB CC, so the notification cites the record, not the
        // raw query bytes. The 0x30 case has no writer for [17..32) (recovered.c
        // 7334-7403: only local_208/local_206/local_204/uStack_1fb/local_1e8 are
        // stored); [24..32) held the constant residue 0x20..0 across two runs,
        // two server-code pairs and two session indexes. The rewrite zeroes it —
        // the standing 原生栈残值确定性清零 policy, asserted rather than assumed.
        byte[] nativeAccountNotification =
        [
            0xC1, 0x28, 0x42, 0x00, 0x34, 0x12,
            0x6A, 0x73, 0x61, 0x62, 0x6F, 0x74, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x20, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        byte[] oursAccountNotification = JoinProtocol.BuildAccountNotification(0x1234, "jsabot");
        Assert(oursAccountNotification.Length == nativeAccountNotification.Length,
            "native account-notification length matches");
        Assert(nativeAccountNotification[2] == 0x42 && oursAccountNotification[2] == 0x42,
            "account notification keeps head 0x42");
        Assert(oursAccountNotification.AsSpan(4, 2).SequenceEqual(nativeAccountNotification.AsSpan(4, 2)),
            "account notification carries the login-request UserIndex at [4..6)");
        Assert(oursAccountNotification.AsSpan(6, 11).SequenceEqual(nativeAccountNotification.AsSpan(6, 11)),
            "account notification carries the record's 11-byte account at [6..17)");
        Assert(nativeAccountNotification.AsSpan(17, 7).ToArray().All(b => b == 0),
            "native account-notification [17..24) was zero in the capture");
        Assert(nativeAccountNotification[24] == 0x20 && nativeAccountNotification.AsSpan(25, 7).ToArray().All(b => b == 0),
            "native account-notification [24..32) is the known stack residue");
        Assert(oursAccountNotification.AsSpan(17, 15).ToArray().All(b => b == 0),
            "rewrite zeroes the native's [17..32) residue in the account notification");
        Assert(oursAccountNotification.AsSpan(32).ToArray().All(b => b == 0) &&
               nativeAccountNotification.AsSpan(32).ToArray().All(b => b == 0),
            "account notification [32..40) is zero on both sides");

        // C1 58 04 — head 0x04 SUCCESS, captured live with a hostile request window
        // ('JsAbOt'+NUL+AA BB CC DD at [6..17) and [17..28)) after a real 0x03
        // ticket (tools/js_native_move_window_probe.py, 2026-11-05). The success
        // branch answers [6..17) with the RECORD's account ('jsabot'+5x00 — the
        // request window's tail is gone; C:8721-8722 re-copies from the record),
        // while [17..28) stays the raw request window. Residues the rewrite
        // zeroes: [3]=0x41, [53]=0x03, [76..80)=0x1879 — each asserted rather
        // than assumed. Inputs mirror the capture: sno__numb as a blank-padded
        // CHAR(14) ("0"+12 spaces), bloc 0, level 0, expiry "2031-05-06 07:08:00",
        // record tails 0, last-server-code 0x14, [80..88) AccountIndex 1.
        byte[] nativeConnectSuccess =
        [
            0xC1, 0x58, 0x04, 0x41, 0x34, 0x12,
            0x6A, 0x73, 0x61, 0x62, 0x6F, 0x74, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x4A, 0x73, 0x41, 0x62, 0x4F, 0x74, 0x00, 0xAA, 0xBB, 0xCC, 0xDD,
            0x30, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x00,
            0x01, 0x00,
            0x14, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x03, 0x00, 0x00,
            0x32, 0x30, 0x33, 0x31, 0x2D, 0x30, 0x35, 0x2D, 0x30, 0x36, 0x20, 0x30, 0x37, 0x3A, 0x30, 0x38, 0x3A, 0x30, 0x30, 0x00,
            0x79, 0x18, 0x00, 0x00,
            0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        byte[] hostileEcho = [.. "JsAbOt"u8, 0x00, 0xAA, 0xBB, 0xCC, 0xDD];
        byte[] oursConnectSuccess = JoinProtocol.BuildConnectResponse(
            0x1234, "jsabot", "jsabot", JoinProtocol.ConnectAccepted,
            "0            ", 0, 0, "2031-05-06 07:08:00",
            accountWindow: JoinProtocol.RecordAccountWindow("jsabot"),
            accountEchoWindow: hostileEcho,
            lastServerCode: 0x14,
            accountIndex: 1);
        Assert(oursConnectSuccess.Length == nativeConnectSuccess.Length,
            "native connect-success length matches");
        Assert(oursConnectSuccess.AsSpan(6, 11).SequenceEqual(nativeConnectSuccess.AsSpan(6, 11)),
            "connect success [6..17) is the record form on both sides (request tail gone)");
        Assert(oursConnectSuccess.AsSpan(17, 11).SequenceEqual(nativeConnectSuccess.AsSpan(17, 11)),
            "connect success [17..28) keeps the raw request echo window");
        Assert(oursConnectSuccess.AsSpan(28, 14).SequenceEqual(nativeConnectSuccess.AsSpan(28, 14)),
            "connect success carries the blank-padded credential column at [28..42)");
        Assert(oursConnectSuccess[42] == 1 && nativeConnectSuccess[42] == 1,
            "connect success answers 1 on both sides");
        Assert(oursConnectSuccess.AsSpan(44, 8).SequenceEqual(nativeConnectSuccess.AsSpan(44, 8)),
            "connect success [44..52) reproduces the record state blob");
        Assert(nativeConnectSuccess[3] == 0x41 && oursConnectSuccess[3] == 0,
            "connect success [3] is native residue the rewrite zeroes");
        Assert(nativeConnectSuccess[53] == 0x03 && oursConnectSuccess[53] == 0,
            "connect success [53] is native residue the rewrite zeroes");
        Assert(nativeConnectSuccess[76] == 0x79 && nativeConnectSuccess[77] == 0x18 &&
               oursConnectSuccess[76] == 0 && oursConnectSuccess[77] == 0,
            "connect success [76..80) is native residue (0x1879) the rewrite zeroes");
        Assert(oursConnectSuccess.AsSpan(80, 8).SequenceEqual(nativeConnectSuccess.AsSpan(80, 8)),
            "connect success [80..88) is the AccountIndex on both sides");
    }

    private static void VerifyValidationHelpers()
    {
        // 契约第 2 节第 5 条（缺陷：旧实现还放 _ - . @ 四个字符，
        // 于是原版必拒的账号在这里能登录成功）。原生 7630-7643：0x20/0x22/0x27
        // 显式先拒，其余只放 0-9 A-Z a-z。
        Assert(JoinProtocol.IsValidAccountCharacters("abc123"), "digit+lower account accepted");
        Assert(JoinProtocol.IsValidAccountCharacters("ABC"), "uppercase account accepted");
        Assert(JoinProtocol.IsValidAccountCharacters("Zz09"), "mixed-case account accepted");
        Assert(!JoinProtocol.IsValidAccountCharacters("abc123_XYZ"), "underscore rejected");
        Assert(!JoinProtocol.IsValidAccountCharacters("a.b"), "dot rejected");
        Assert(!JoinProtocol.IsValidAccountCharacters("a@b"), "at-sign rejected");
        Assert(!JoinProtocol.IsValidAccountCharacters("a-b"), "dash rejected");
        Assert(!JoinProtocol.IsValidAccountCharacters("a b"), "space rejected");
        Assert(!JoinProtocol.IsValidAccountCharacters("a\"b"), "double quote rejected");
        Assert(!JoinProtocol.IsValidAccountCharacters("a'b"), "single quote rejected");
        Assert(!JoinProtocol.IsValidAccountCharacters("abc;123"), "semicolon rejected");
        Assert(JoinProtocol.NormalizeAccount("PLAYER") == "player", "account lowercase");

        Assert(JoinProtocol.IsCanonicalHardwareId(
            "01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF"),
            "canonical hwid accepted");
        Assert(!JoinProtocol.IsCanonicalHardwareId("0123456"), "short hwid rejected");
        Assert(!JoinProtocol.IsCanonicalHardwareId(
            "0123456z-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF"),
            "non-hex hwid rejected");
    }

    /// <summary>
    /// 契约第 2 节第 10 条（缺陷：登录路径把口令窗口解码成字符串再哈希，
    /// 0x80-0xFF 被替换成 '?'，高位置位口令永远认证不过）。原生把帧指针直接喂给
    /// MD5::update（recovered.c:135/142，调用点 :7901），不做任何转码。
    /// </summary>
    private static void VerifyRawPasswordDigest()
    {
        byte[] raw = [0x70, 0xE4];
        string rawDigest = WzMd5.ComputeHex(raw, "tester");
        Assert(WzMd5.Verify(raw, rawDigest, "tester"), "raw wire bytes verify against their own digest");

        string degraded = WzMd5.ComputeHex(Encoding.ASCII.GetString(raw), "tester");
        Assert(degraded != rawDigest, "the ASCII-degraded digest differs from the raw-byte digest");
        Assert(!WzMd5.Verify(raw, degraded, "tester"), "an ASCII-degraded digest does not authenticate the raw bytes");

        // 既有断言不能松：string 重载内部转 UTF-8，纯 ASCII 口令必须仍然自洽。
        Assert(WzMd5.Verify("secret", WzMd5.ComputeHex("secret", "tester"), "tester"),
            "the string overload still round-trips an ASCII password");
    }

    /// <summary>
    /// 契约第 1 节：<c>ValidateTicket</c> / <c>TicketExpiry</c> / <c>SessionExpiry</c> 已删除，
    /// 整族断言按状态表的真实生命周期重写：
    /// <list type="bullet">
    /// <item>0x40 建记录（记录必须不存在）、0x01 成功支也建（D-42，insert-if-absent）；</item>
    /// <item>0x04 门 = 记录存在 + 换服标志置位 + 16 字节 stamp 相等，无服码门、无时限；</item>
    /// <item>0x03 门 = 记录存在 + UserIndex 相等 + 服码属本连接 + 换服标志为 0；</item>
    /// <item>0x04 之后记录带 <c>FF FF FF FF 00*12</c> 的 stamp。</item>
    /// </list>
    /// </summary>
    private static void VerifyAccountRegistryLifecycle()
    {
        var registry = new AccountRegistry();
        Assert(registry.Count == 0, "a fresh registry is empty");
        Assert(!registry.HasRecord("playerone"), "0x40 gate: the record must not exist yet");

        // D-42: the head-0x01 success builds its own record, insert-if-absent.
        AccountSession? loginBuilt = registry.TryAddLogin(
            "LoginOnly", 21, ownerConnectionId: 9, userIndex: 0x0304, "hw-login", "SN-LG",
            "column-value", memberGuid: 5, accountIndex: 42);
        Assert(loginBuilt is not null, "TryAddLogin inserts when the key is free");
        Assert(loginBuilt!.UserIndex == 0x0304 && loginBuilt.ServerCode == 21,
            "the login-built record carries the login frame's +4 as +0xB2 and the slot code as +0xB8");
        Assert(loginBuilt.Password == "column-value" && loginBuilt.AccountIndex == 42 && loginBuilt.MemberGuid == 5,
            "the login-built record mirrors the verified password basis (+0x48) and the reply identity windows");
        Assert(loginBuilt.IpAddress.Length == 0 && loginBuilt.HardwareId == "hw-login",
            "the login-built record has no client IP (D-07) and keeps the request HWID (+0x68)");
        Assert(loginBuilt.LastServerCode == 0xFFFF && loginBuilt.NextServerCode == 0xFFFF && !loginBuilt.MoveFlag,
            "the login-built record starts with the 0x40-shaped move-block sentinels");
        Assert(registry.TryAddLogin("LOGINONLY", 22, 10, 1, "x", "", "", 0, 0) is null,
            "TryAddLogin never upserts: the existing key wins (no mid-move clobber)");
        Assert(registry.Find("loginonly")!.ServerCode == 21,
            "the first record's identity survives the losing second insert");
        registry.Remove("loginonly");

        byte[] restoreStamp = new byte[16];
        AccountSession created = registry.Login(
            "PlayerOne", 20, "127.0.0.1", "hw", restoreStamp, ownerConnectionId: 7, userIndex: 0x0102);
        Assert(created.MoveFlag == false, "a 0x40 restore record carries no move flag");
        Assert(created.ServerCode == 20, "the record keeps the registering server code");
        Assert(created.UserIndex == 0x0102, "the record keeps the request +4 UserIndex");
        Assert(registry.HasRecord("PLAYERONE"), "the record lookup is case-insensitive");
        Assert(registry.ConnectedCount == 1, "the state table holds exactly one record");

        // 0x04 gate: a record with a clear move flag never matches a stamp.
        Assert(!registry.TryMatchMoveStamp("playerone", restoreStamp), "0x04 is refused while the move flag is clear");

        // 0x03 gates.
        Assert(!registry.TryValidateMove("playerone", 0x0203, 20, 7, out string? indexRejection),
            "0x03 refuses a UserIndex mismatch");
        Assert(indexRejection is not null, "0x03 reports why the UserIndex gate failed");
        Assert(!registry.TryValidateMove("playerone", 0x0102, 21, 7, out _),
            "0x03 refuses a record that belongs to another server code");
        Assert(!registry.TryValidateMove("playerone", 0x0102, 20, 8, out _),
            "0x03 refuses a record owned by another connection");
        Assert(!registry.TryValidateMove("nobody", 0x0102, 20, 7, out _), "0x03 refuses a missing record");
        Assert(registry.TryValidateMove("playerone", 0x0102, 20, 7, out string? noRejection),
            "0x03 accepts the owning connection");
        Assert(noRejection is null, "an accepted 0x03 reports no rejection reason");

        // 0x03 commit.
        byte[] tickBlock = JoinProtocol.BuildTickStateStamp(0x00112233);
        AccountSession? committed = registry.CommitMove("playerone", 21, 20, 21, 3, 4, 5, 6, 7, 8, tickBlock, 0x10, 2);
        Assert(committed is not null, "0x03 commit returns the rewritten record");
        AccountSession moved = committed!;
        Assert(moved.MoveFlag, "0x03 raises the move flag");
        Assert(moved.ServerCode == 21, "0x03 moves the record to the target server code");
        Assert(moved.StateStamp.SequenceEqual(tickBlock), "0x03 stores the tick block as the state stamp");
        Assert(moved.LastServerCode == 20, "0x03 stores the source server code at +0xC0");
        Assert(moved.NextServerCode == 21, "0x03 stores the target server code at +0xC2");
        Assert(moved.Map == 3, "0x03 stores the map word at +0xC4");
        Assert(moved.MapTail6 == 4 && moved.MapTail7 == 5, "0x03 stores the map tail at +0xC6/+0xC7");
        Assert(moved.MoveTail36 == 6 && moved.MoveTail37 == 7 && moved.MoveTail38 == 8,
            "0x03 stores the move tail from request +0x36..+0x38");
        Assert(moved.RateWindowStart == 0x10 && moved.RateCount == 2, "0x03 stores the rate window and counter");
        Assert(moved.OwnerConnectionId == 7, "0x03 keeps the source owner until head 0x04 rewrites it");
        Assert(registry.RemoveByOwner(7).Count == 0,
            "a pending move is not removed when its source connection closes");
        Assert(registry.HasRecord("playerone"), "the pending move survives the source close");

        // A committed move can no longer be validated as a fresh 0x03.
        Assert(!registry.TryValidateMove("playerone", 0x0102, 21, 7, out _),
            "0x03 refuses a record that already carries a pending move");

        // 0x04 stamp gate.
        Assert(!registry.TryMatchMoveStamp("playerone", new byte[16]), "0x04 refuses a stamp that does not match");
        Assert(registry.TryMatchMoveStamp("playerone", tickBlock), "0x04 accepts the 0x03 tick block handed back");

        AccountSession? reconnectResult = registry.CompleteReconnect("playerone", 22, 0x0203, 9, 4242, "10.0.0.9", "hw2");
        Assert(reconnectResult is not null, "0x04 commit returns the rewritten record");
        AccountSession reconnected = reconnectResult!;
        Assert(!reconnected.MoveFlag, "0x04 clears the move flag");
        Assert(reconnected.ServerCode == 22, "0x04 takes the new server code");
        Assert(reconnected.UserIndex == 0x0203, "0x04 rewrites the UserIndex from request +4");
        Assert(reconnected.OwnerConnectionId == 9, "0x04 takes the new owning connection");
        Assert(reconnected.AccountIndex == 4242, "0x04 takes the AccountIndex from AccountCharacter");
        Assert(reconnected.IpAddress == "10.0.0.9", "0x04 takes the new IP");
        Assert(reconnected.HardwareId == "hw2", "0x04 takes the new HWID");
        Assert(reconnected.StateStamp.Length == 16, "the post-reconnect stamp is 16 bytes");
        // C:8795-8796 (`uStack_70 = 0; local_68 = 0;`) zeroes the WHOLE +0xC8..+0xD7
        // stamp window. The FF FF FF FF belongs to the *previous* qword, +0xC0..+0xC7,
        // i.e. LastServerCode/NextServerCode = 0xFFFF (C:8794). The old bench asserted
        // FF FF FF FF inside the stamp, which was the defect written as an expectation.
        Assert(reconnected.StateStamp.All(value => value == 0),
            "the post-reconnect stamp is sixteen zero bytes (record +0xC8..+0xD7)");
        Assert(reconnected.LastServerCode == 0xFFFF && reconnected.NextServerCode == 0xFFFF,
            "0x04 resets record +0xC0/+0xC2 to 0xFFFF (C:8794)");
        Assert(reconnected.Map == 0 && reconnected.MapTail6 == 0 && reconnected.MapTail7 == 0,
            "0x04 resets +0xC4..+0xC7 to zero");
        Assert(reconnected.MoveTail36 == 0xFF && reconnected.MoveTail37 == 0 &&
               reconnected.MoveTail38 == 0xFF,
            "0x04 resets the +0xE0..+0xE2 move tails to FF 00 FF (C:8797-8799)");
        Assert(reconnected.StateStamp.SequenceEqual(AccountRegistry.ClearedStateStamp()),
            "ClearedStateStamp matches the post-reconnect stamp");
        Assert(!registry.TryMatchMoveStamp("playerone", tickBlock), "a completed reconnect can no longer be replayed");
        // A ticket of sixteen zeros must not match the cleared stamp while the move
        // flag is clear — and, unlike the old FF-prefixed value, it must not match a
        // freshly raised flag either unless head 0x03 actually wrote it.
        Assert(!registry.TryMatchMoveStamp("playerone", new byte[16]),
            "an all-zero ticket does not satisfy the post-reconnect gate");

        // Login is an upsert (native sub_1400029C0), not an insert.
        AccountSession again = registry.Login(
            "playerone", 20, "127.0.0.1", "hw", new byte[16], ownerConnectionId: 11, userIndex: 1);
        Assert(again.Generation != reconnected.Generation, "a new login bumps the generation");
        Assert(registry.Count == 1, "login upserts instead of adding a second record");
        Assert(again.MoveFlag == false, "the upserted record starts with a clear move flag");
        // C:9301-9306: head 0x40 creates the record with the same reset values.
        Assert(again.LastServerCode == 0xFFFF && again.NextServerCode == 0xFFFF,
            "the 0x40-created record starts at +0xC0/+0xC2 = 0xFFFF (C:9301)");
        Assert(again.MoveTail36 == 0xFF && again.MoveTail37 == 0 && again.MoveTail38 == 0xFF,
            "the 0x40-created record starts the move tails at FF 00 FF (C:9305-9306)");

        Assert(registry.Remove("PLAYERONE") is not null, "remove drops the record");
        Assert(registry.Count == 0, "the table is empty after the remove");
        Assert(registry.Remove("playerone") is null, "removed session stays absent");
    }

    /// <summary>
    /// 契约第 2 节第 8 条（缺陷：ServerRegistry 没有上限，第 401 个服照样注册成功；
    /// 原生 <c>GetFreeServerIndex() == -1</c> 直接关连接）。
    /// </summary>
    private static void VerifyServerRegistryCapacity()
    {
        var registry = new ServerRegistry(1);
        Assert(registry.Capacity == 1, "server registry capacity follows the constructor");
        Assert(registry.TryRegister(0, 1, 55901, "first", 20, out RegisteredServer? first), "the first slot fits");
        Assert(first is not null && first.ServerCode == 20, "the first registration is recorded");
        Assert(!registry.TryRegister(1, 2, 55902, "second", 21, out RegisteredServer? second),
            "a new slot is refused once the table is at capacity");
        Assert(second is null, "a refused registration yields no server");
        Assert(registry.Count == 1, "a refused registration leaves the table untouched");
        Assert(registry.TryRegister(0, 1, 55901, "first-again", 20, out _),
            "re-registering an already present slot stays legal");
        Assert(registry.Count == 1, "re-registration does not consume a new slot");
    }

    /// <summary>
    /// 契约第 2 节第 9 条（缺陷：清扫曾把「10 分钟没动静」的记录全删并踢人；
    /// 原生 FUN_140002540 只删「换服标志置位且 ≥30s」的记录，recovered.c:636-638）。
    /// </summary>
    private static void VerifyMovedRecordCleanup()
    {
        var registry = new AccountRegistry();
        registry.Login("keeper", 20, "127.0.0.1", "hw", new byte[16], ownerConnectionId: 7, userIndex: 1);

        // 极端化窗口：即便窗口为 0，没有换服标志的记录也不许清。
        registry.MovedCleanupWindow = TimeSpan.Zero;
        Assert(registry.CleanupExpired() == 0, "a record without the move flag is never swept");
        Assert(registry.Count == 1, "the unswept record stays in the table");
        Assert(registry.CleanupExpiredSessions().Count == 0, "CleanupExpiredSessions agrees with CleanupExpired");
        Assert(AccountRegistry.DefaultMovedCleanupWindow == TimeSpan.FromMilliseconds(30000),
            "the native sweep window is 30 s");

        byte[] tickBlock = JoinProtocol.BuildTickStateStamp(5678);
        Assert(registry.CommitMove("keeper", 21, 20, 21, 3, 4, 5, 6, 7, 8, tickBlock, 0, 0) is not null,
            "the move commit succeeds");
        Assert(registry.CleanupExpired() == 1, "a record whose move flag is set past the window is swept");
        Assert(registry.Count == 0, "the swept record is gone");

        // 窗口内的记录不许被清：换服还没完成时被清掉就等于把玩家踢下线。
        var slow = new AccountRegistry();
        slow.Login("penging", 20, "127.0.0.1", "hw", new byte[16], ownerConnectionId: 7, userIndex: 1);
        slow.CommitMove("penging", 21, 20, 21, 3, 4, 5, 6, 7, 8, tickBlock, 0, 0);
        Assert(slow.CleanupExpired() == 0, "a move flag inside the 30 s window is not swept");
        Assert(slow.Find("penging")!.MoveFlag, "the pending move survives the sweep");

        // owner 过滤：per-slot 清扫只能动自己名下那条。
        slow.MovedCleanupWindow = TimeSpan.Zero;
        Assert(slow.CleanupMovedRecords(ownerConnectionId: 8).Count == 0, "the owner filter skips foreign records");
        Assert(slow.CleanupMovedRecords(ownerConnectionId: 7).Count == 1, "the owner filter sweeps its own record");

        // 0x10 CHANGE cancels the hand-off: the move flag drops and the source
        // connection can clean the record on its way out again.
        // JS26-03 (缺口总账 2026-10-26 §二): the rate limiter fields (+0xD8/+0xDC)
        // live OUTSIDE the +0xC0..0xD7 block case 0x10 zeroes and MUST survive —
        // the previous revision cleared them, which fail-opened the limiter.
        var cancelled = new AccountRegistry();
        cancelled.Login("cancelmove", 20, "127.0.0.1", "hw", new byte[16], ownerConnectionId: 7, userIndex: 1);
        cancelled.CommitMove("cancelmove", 21, 20, 21, 3, 4, 5, 6, 7, 8, tickBlock, rateWindowStart: 0x11223344, rateCount: 2);
        Assert(cancelled.RemoveByOwner(7).Count == 0,
            "the move flag protects the record while the hand-off is pending");
        Assert(cancelled.ClearMoveState("cancelmove") is not null, "0x10 clears the move flag");
        AccountSession? afterCancel = cancelled.Find("cancelmove");
        Assert(afterCancel is { MoveFlag: false }, "after 0x10 the move flag is lowered (expected reset)");
        Assert(afterCancel is { RateWindowStart: 0x11223344, RateCount: 2 },
            "JS26-03: 0x10 keeps the limiter window start and counter intact");
        Assert(afterCancel is { LastServerCode: 0xFFFF, NextServerCode: 0xFFFF },
            "0x10 still resets the +0xC0..0xC7 move block to FF FF FF FF");
        Assert(afterCancel is { Map: 0, MapTail6: 0, MapTail7: 0 },
            "0x10 still resets the +0xC4..0xC7 map fields");
        Assert(cancelled.RemoveByOwner(7).Count == 1,
            "after 0x10 the source connection can remove the record again");

        // Report §四 D-3: the sweep is two-phase so a failed SQL call can defer the
        // record. Phase 1 must be read-only, phase 2 must lose the race against a
        // newer generation instead of deleting a fresh session.
        var twoPhase = new AccountRegistry();
        twoPhase.Login("ratchet", 20, "127.0.0.1", "hw", new byte[16], ownerConnectionId: 9, userIndex: 1);
        twoPhase.CommitMove("ratchet", 21, 20, 21, 3, 4, 5, 6, 7, 8, tickBlock, 0, 0);
        twoPhase.MovedCleanupWindow = TimeSpan.Zero;

        IReadOnlyList<AccountSession> candidates = twoPhase.EnumerateMovedRecords(twoPhase.MovedCleanupWindow);
        Assert(candidates.Count == 1 && candidates[0].Account == "ratchet",
            "phase 1 enumerates the due record");
        Assert(twoPhase.Count == 1, "phase 1 does not touch the table");
        Assert(!AccountRegistry.IsMoveWindowOpen(candidates[0], DateTime.UtcNow, TimeSpan.FromSeconds(30)),
            "the enumerated record is still inside the native 30 s window for the disconnect gate");

        Assert(twoPhase.RemoveIfGeneration("ratchet", candidates[0].Generation + 1) is null,
            "phase 2 refuses a stale generation");
        Assert(twoPhase.Count == 1, "a refused phase 2 leaves the record in place");
        AccountSession? removedByGeneration = twoPhase.RemoveIfGeneration("ratchet", candidates[0].Generation);
        Assert(removedByGeneration is not null && removedByGeneration.Account == "ratchet",
            "phase 2 removes the exact generation it was handed");
        Assert(twoPhase.Count == 0, "phase 2 unlinks the record");
    }

    /// <summary>
    /// JS26-01 (缺口总账 2026-10-26 §二): the slot key is the monotonic connection
    /// id, so code resolution must work for slots OUTSIDE the 0..MaxServers-1
    /// window — the bounded scan used to make every server whose connection id
    /// reached <c>MaxServers</c> unresolvable (rejected 0x03 targets, missing
    /// kicks, "undefined" server names).
    /// </summary>
    private static void VerifySlotIndexBeyondCapacity()
    {
        var registry = new ServerRegistry(2);
        // Connection ids 0 and 1 (the first two accepts) fill the table.
        Assert(registry.TryRegister(0, 1, 55901, "A", 20, out _), "slot 0 registers");
        Assert(registry.TryRegister(1, 2, 55902, "B", 30, out _), "slot 1 registers");
        Assert(!registry.TryRegister(2, 3, 55903, "C", 40, out _),
            "the capacity bound still refuses the 3rd concurrent server (native GetFreeServerIndex() == -1)");

        // A departs (teardown removes slot 0); the NEXT accept takes connection
        // id 2 — which is OUTSIDE the old 0..MaxServers-1 scan window.
        Assert(registry.Remove(0), "slot 0 removal succeeds");
        Assert(registry.TryRegister(2, 3, 55903, "C", 40, out RegisteredServer? c),
            "the connection-id-2 slot registers once capacity allows");
        Assert(c is not null && c.Slot == 2, "the registered slot keeps its connection id");
        Assert(registry.FindByCode(40)?.Slot == 2,
            "JS26-01: a code on a slot >= MaxServers resolves through the index");
        Assert(registry.FindByCode(30)?.Slot == 1, "codes on in-window slots still resolve");

        // The lowest-slot tie-break of the native scan is preserved.
        Assert(registry.TryRegister(2, 3, 55903, "C2", 30, out _),
            "re-registering slot 2 with a second code-30 is legal");
        Assert(registry.FindByCode(30)?.Slot == 1,
            "when one code is registered twice the LOWEST slot wins (native scan order)");

        // Overwriting a slot with a different code releases the old index entry.
        Assert(registry.TryRegister(1, 2, 55902, "B2", 31, out _), "slot 1 re-registers with a new code");
        Assert(registry.FindByCode(30)?.Slot == 2, "the old code's index entry moved to the surviving slot");
        Assert(registry.FindByCode(31)?.Slot == 1, "the new code resolves to the overwritten slot");

        // Removal keeps the index in step.
        Assert(registry.Remove(2), "slot 2 removal succeeds");
        Assert(registry.FindByCode(40) is null, "the removed slot's overwritten code no longer resolves");
        Assert(registry.FindByCode(30) is null, "the removed slot's last code no longer resolves");
        Assert(registry.FindByCode(31)?.Slot == 1, "the surviving entry still resolves after an unrelated removal");
        Assert(registry.Remove(0) == false, "removing an absent slot reports failure");
    }

    /// <summary>
    /// JS26-04 (缺口总账 2026-10-26 §二): the three-state AccountIndexLookup. The
    /// native folds a NULL column through <c>atoi("")=0</c> and BUILDS the record;
    /// only a missing row (and a failed query) answer status 25.
    /// </summary>
    private static void VerifyAccountIndexLookup()
    {
        Assert(AccountIndexLookup.Row(0).BuildsRecord, "a NULL column folded to Row(0) builds the record (atoi(\"\")=0)");
        Assert(AccountIndexLookup.Row(42).BuildsRecord && AccountIndexLookup.Row(42).Index == 42,
            "a real column value rides through unchanged");
        Assert(!AccountIndexLookup.NoRow.BuildsRecord, "a missing row does not build a record (status 25)");
        Assert(!AccountIndexLookup.QueryFailed.BuildsRecord, "a failed query does not build a record (status 25)");

        // The sentinel is the取证 native constant now, still pinned read-only (JS26-08).
        Assert(AccessListScript.SentinelValue == -1.0,
            "JS26-08 + 2026-11-05 IDA: the `*` sentinel is dword_14002602C = -1.0f, pinned and not a writable static");
    }

    /// <summary>
    /// JS26-09 (缺口总账 2026-10-26 §三): the capture document is bounded — the
    /// newest events survive, the sequence stays monotonic and the file keeps
    /// loading through the offline tools.
    /// </summary>
    private static void VerifyCaptureEventBound()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.JoinServer.CaptureBound", Guid.NewGuid().ToString("N"));
        string capturePath = Path.Combine(directory, "bounded.json");
        using (var recorder = new JoinCaptureRecorder(capturePath, maxEvents: 8))
        {
            for (int index = 0; index < 40; index++)
            {
                recorder.RecordError(1, "endpoint", "outbound", $"event-{index}");
            }
        }

        JoinCaptureDocument document = JoinCaptureAnalysisEngine.Load(capturePath);
        Assert(document.Events.Count <= 8, "JS26-09: the capture document never exceeds its event cap");
        Assert(document.Events[^1].Sequence == 40, "JS26-09: the newest event is always retained");
        Assert(document.Events[^1].Sequence - document.Events[0].Sequence < 8,
            "JS26-09: the retained window is contiguous (no gaps inside the cap)");
        Assert(document.Events[0].Sequence > 1, "JS26-09: the oldest events were trimmed, not the newest");
    }

    /// <summary>
    /// F-2 (缺口总账 2026-10-26 §四): the three native log channels LOG /
    /// LOG_ACCOUNT / LOG_CONNECT exist as files and receive their own classes of
    /// lines; PACKET_LOG stays on the wire-dump channel.
    /// </summary>
    private static void VerifyLogChannels()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.JoinServer.LogChannels", Guid.NewGuid().ToString("N"));
        using (var log = new ServerLog(directory))
        {
            log.Info("main-line");
            log.Warn("warn-line");
            log.Account("[AccountInfo] account-line");
            log.Connect("[ObjectManager] connect-line");
            log.Packet("packet-line");
        }

        string date = DateTime.Now.ToString("yyyy-MM-dd");
        string main = File.ReadAllText(Path.Combine(directory, "LOG", date + ".txt"));
        string account = File.ReadAllText(Path.Combine(directory, "LOG_ACCOUNT", date + ".txt"));
        string connect = File.ReadAllText(Path.Combine(directory, "LOG_CONNECT", date + ".txt"));
        string packet = File.ReadAllText(Path.Combine(directory, "PACKET_LOG", date + ".txt"));
        Assert(main.Contains("main-line", StringComparison.Ordinal) && main.Contains("warn-line", StringComparison.Ordinal),
            "F-2: LOG keeps the server-event lines");
        Assert(account.Contains("[ACCOUNT] [AccountInfo] account-line", StringComparison.Ordinal),
            "F-2: LOG_ACCOUNT receives the account-lifecycle channel");
        Assert(connect.Contains("[CONNECT] [ObjectManager] connect-line", StringComparison.Ordinal),
            "F-2: LOG_CONNECT receives the connection-lifecycle channel");
        Assert(!account.Contains("packet-line", StringComparison.Ordinal) &&
               !connect.Contains("packet-line", StringComparison.Ordinal) &&
               packet.Contains("packet-line", StringComparison.Ordinal),
            "F-2: PACKET_LOG stays the only wire channel and the others stay clean");
    }

    /// <summary>
    /// F-1 (缺口总账 2026-10-26 §四): the crash-dump facility mirrors the native
    /// sub_14000CCF0 type and produces a non-empty .dmp on demand.
    /// </summary>
    private static void VerifyCrashDumpWrite()
    {
        Assert(CrashDump.NativeDumpType == 0x50,
            "F-1: the dump type stays MiniDumpScanMemory | MiniDumpWithIndirectlyReferencedMemory (0x50)");
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = Path.Combine(Path.GetTempPath(), "MuServer.JoinServer.Dumps", Guid.NewGuid().ToString("N"));
        string? dumpPath = CrashDump.TryWrite(directory);
        Assert(dumpPath is not null && File.Exists(dumpPath), "F-1: a crash dump is written on demand");
        Assert(new FileInfo(dumpPath!).Length > 0, "F-1: the dump file is not empty");
    }

    private static void VerifyConnectionLimitVectors()
    {
        // A missing list leaves dword_1483257C0 at the native zero, so the gate is
        // closed from the start -- while ADD still records, because ADD has no limit.
        string absent = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var manager = new AllowConnectionManager(0, absent, null);
        Assert(manager.MaxHardwareConnections == 0, "a missing list leaves the limit at zero");
        Assert(!manager.HasRoomFor("HW-LIM", 20), "a zero limit closes the gate immediately");
        Assert(manager.Add("HW-LIM", "one", 20) is not null && manager.Add("HW-LIM", "two", 20) is not null,
            "ADD records even when the gate is closed -- only the caller refuses");
        Assert(manager.CountForLimit("HW-LIM") == 2, "the counter follows registrations");
        Assert(manager.ConnectionCount("hw-lim") == 0, "the HWID key is case-sensitive, as native's std::map");
        Assert(manager.Change("hw-lim", "one", 21, 20).Contains("[CHANGE][NO][Info]", StringComparison.Ordinal),
            "a differently cased HWID is a different entry");
        Assert(manager.Delete("HW-LIM", "one", 20)!.Contains("[DEL][OK][AccountInfo]", StringComparison.Ordinal),
            "DEL removes the matching row");
        Assert(manager.CountForLimit("HW-LIM") == 1 && manager.RegisteredAccounts("HW-LIM") == 1,
            "DEL decrements the counter once");
        Assert(manager.Delete("HW-LIM", "two", 20)!.Contains("[DELALL][OK]", StringComparison.Ordinal),
            "the decrement that reaches zero erases the whole entry");
        Assert(manager.Delete("HW-LIM", "ghost", 20)!.Contains("[DEL][NO][Info]", StringComparison.Ordinal),
            "DEL after the erase reports the missing entry");
        Assert(manager.ConnectionCount("HW-LIM") == 0, "an erased entry reads as zero");
        Assert(manager.Add("HW-DUP", "same", 20) is not null &&
               manager.Add("HW-DUP", "SAME", 20) is not null &&
               manager.CountForLimit("HW-DUP") == 2 && manager.RegisteredAccounts("HW-DUP") == 1,
            "the account key is upper-cased, so a repeat raises the count without a row");

        var concurrent = new AllowConnectionManager(1, absent, null);
        int accepted = 0;
        Parallel.For(0, 32, index =>
        {
            if (concurrent.Add("HW-MT", "account" + index, 20) is not null)
            {
                Interlocked.Increment(ref accepted);
            }
        });

        Assert(accepted == 32 && concurrent.CountForLimit("HW-MT") == 32 &&
               concurrent.RegisteredAccounts("HW-MT") == 32,
            "one lock over the table keeps counter and rows consistent under contention");
    }

    private static void VerifyCaptureTools()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.JoinServer.Capture", Guid.NewGuid().ToString("N"));
        string capturePath = Path.Combine(directory, "capture.json");
        byte[] restore = new byte[24];
        restore[0] = 0xC1;
        restore[1] = (byte)restore.Length;
        restore[2] = 0x40;
        BinaryPrimitives.WriteUInt16LittleEndian(restore.AsSpan(4, 2), 20);
        WriteString(restore.AsSpan(6, JoinProtocol.AccountLength), "restore");
        restore[17] = 0xAA;
        byte[] allow = new byte[20];
        allow[0] = 0xC1;
        allow[1] = (byte)allow.Length;
        allow[2] = 0x10;
        BinaryPrimitives.WriteUInt16LittleEndian(allow.AsSpan(4, 2), 20);
        WriteString(allow.AsSpan(6, JoinProtocol.AccountLength), "restore");
        allow[17] = 0xBB;

        using (var recorder = new JoinCaptureRecorder(capturePath))
        {
            recorder.RecordFrame(4, "127.0.0.1:55970", "inbound", restore);
            recorder.RecordFrame(4, "127.0.0.1:55970", "inbound", allow);
            recorder.RecordFrame(4, "127.0.0.1:55970", "outbound", JoinProtocol.BuildLoginResponse(20, "restore", 0));
            recorder.RecordUdp("127.0.0.1:55557", "outbound", JoinProtocol.BuildUserCountPacket(20, 1, 1, 0, 0));
        }

        JoinCaptureDocument document = JoinCaptureAnalysisEngine.Load(capturePath);
        Assert(document.Events.Count == 4, "capture event count");
        Assert(document.Events[0].Sequence == 1 && document.Events[1].Sequence == 2 &&
               document.Events[0].ConnectionSequence == 1 && document.Events[1].ConnectionSequence == 2,
            "capture sequence ordering");
        Assert(document.Events[3].Transport == "udp" && document.Events[3].EventType == "datagram", "udp capture metadata");

        JoinCaptureAnalysis analysis = JoinCaptureAnalysisEngine.Analyze(document);
        JoinCapturePacket restoreAnalysis = analysis.Packets[0].Packet;
        Assert(restoreAnalysis.Classification == "restore-inbound" && restoreAnalysis.ServerCode == 20 &&
               restoreAnalysis.Account == "restore" && restoreAnalysis.UnknownRanges.Count == 1 &&
               restoreAnalysis.UnknownRanges[0].Offset == 17 &&
               restoreAnalysis.UnknownRanges[0].Hex.StartsWith("AA", StringComparison.Ordinal),
            "restore analysis known and unknown ranges");
        JoinCapturePacket allowAnalysis = analysis.Packets[1].Packet;
        Assert(allowAnalysis.Classification == "allow-connection-inbound" && allowAnalysis.Account == "restore" &&
               allowAnalysis.UnknownRanges.Count == 1 &&
               allowAnalysis.UnknownRanges[0].Hex.StartsWith("BB", StringComparison.Ordinal),
            "allow analysis does not infer action");

        JoinCaptureAnalysis rightAnalysis = JoinCaptureAnalysisEngine.Analyze(document);
        JoinCaptureDiff identical = JoinCaptureDiffEngine.Diff(document, document);
        Assert(identical.Events.Count == 0 && rightAnalysis.Matrix.Count >= 3, "capture diff and matrix");

        byte[] restoreVariant = restore[..23].ToArray();
        restoreVariant[2] = 0x41;
        BinaryPrimitives.WriteUInt16LittleEndian(restoreVariant.AsSpan(4, 2), 21);
        WriteString(restoreVariant.AsSpan(6, JoinProtocol.AccountLength), "restor2");
        JoinCaptureDocument rightDocument = new()
        {
            Source = "original-ab-sample",
            Events = document.Events.Select((captureEvent, index) => index == 0
                ? captureEvent with
                {
                    Header = "0xC1",
                    DeclaredSize = restoreVariant.Length,
                    ActualSize = restoreVariant.Length,
                    HeadCode = "0x41",
                    RawHex = Convert.ToHexString(restoreVariant),
                    Account = "restor2",
                    ServerCode = 21,
                }
                : index == 1
                    ? captureEvent with { Result = "changed-result" }
                    : captureEvent).ToList(),
        };
        JoinCaptureDiff changed = JoinCaptureDiffEngine.Diff(document, rightDocument);
        Assert(changed.Events.Count == 2, "capture diff reports changed events");
        JoinCaptureEventDiff rawDifference = changed.Events[0];
        Assert(rawDifference.Difference == "raw-bytes" &&
               rawDifference.ByteOffsets.Contains(2) &&
               rawDifference.ByteOffsets.Contains(4) &&
               rawDifference.ByteOffsets.Contains(12) &&
               rawDifference.ByteOffsets.Contains(23) &&
               rawDifference.MetadataDifferences.Contains("declaredSize") &&
               rawDifference.MetadataDifferences.Contains("actualSize") &&
               rawDifference.MetadataDifferences.Contains("headCode") &&
               rawDifference.MetadataDifferences.Contains("account") &&
               rawDifference.MetadataDifferences.Contains("serverCode"),
            "capture diff reports length head server account offsets");
        Assert(changed.Events[1].Difference == "event-metadata" &&
               changed.Events[1].ByteOffsets.Count == 0 &&
               changed.Events[1].MetadataDifferences.SequenceEqual(["result"]),
            "capture diff reports metadata-only change");

        JoinReplayResult replay = JoinCaptureReplayEngine.Replay(document);
        Assert(replay.FrameCount == 2 && replay.EncryptedFrameCount == 0 && replay.InvalidEventCount == 0,
            "wire replay frame count");

        string streamPath = Path.Combine(directory, "stream.json");
        using (var recorder = new JoinCaptureRecorder(streamPath))
        {
            recorder.RecordFrame(7, "endpoint", "inbound", [0xC2, 0x00]);
            recorder.RecordFrame(7, "endpoint", "inbound", [0x05, 0x50, 0xAA]);
            recorder.RecordFrame(7, "endpoint", "inbound", [0xC4, 0x00, 0x05]);
            recorder.RecordFrame(7, "endpoint", "inbound", [0x51, 0xBB]);
        }
        JoinReplayResult streamReplay = JoinCaptureReplayEngine.Replay(JoinCaptureAnalysisEngine.Load(streamPath));
        Assert(streamReplay.FrameCount == 2 && streamReplay.Frames[0].Header == "0xC2" &&
               streamReplay.Frames[1].Header == "0xC4" && streamReplay.Frames[1].ConnectionId == 7 &&
               streamReplay.Frames[1].ConnectionSequence == 4 && streamReplay.EncryptedFrameCount == 1 &&
               streamReplay.InvalidEventCount == 0,
            "C2 C4 replay preserves cross-event stream framing");

        byte[] longRestore = new byte[25];
        longRestore[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(longRestore.AsSpan(1, 2), (ushort)longRestore.Length);
        longRestore[3] = 0x40;
        BinaryPrimitives.WriteUInt16LittleEndian(longRestore.AsSpan(5, 2), 22);
        WriteString(longRestore.AsSpan(7, JoinProtocol.AccountLength), "longrest");
        longRestore[18] = 0xCC;
        JoinCapturePacket longAnalysis = JoinCaptureAnalysisEngine.AnalyzePacket(longRestore);
        Assert(longAnalysis.ServerCode == 22 && longAnalysis.Account == "longrest" &&
               longAnalysis.UnknownRanges.Count == 1 && longAnalysis.UnknownRanges[0].Offset == 18,
            "C2 analysis uses long-header offsets");

        byte[] encryptedRestore = [0xC4, 0x00, 0x14, 0x40, 0xAA, 0xBB, 0xCC];
        JoinCapturePacket encryptedAnalysis = JoinCaptureAnalysisEngine.AnalyzePacket(encryptedRestore);
        Assert(encryptedAnalysis.IsEncrypted && encryptedAnalysis.Account is null &&
               encryptedAnalysis.ServerCode is null && encryptedAnalysis.Classification == "encrypted-wire",
            "C4 analysis does not infer encrypted fields");

        JoinCaptureDocument invalidHexDocument = new()
        {
            Events =
            [
                new JoinCaptureEvent
                {
                    Sequence = 1,
                    ConnectionId = 8,
                    Direction = "inbound",
                    Transport = "tcp",
                    EventType = "wire",
                    RawHex = "GG",
                },
            ],
        };
        JoinCaptureAnalysis invalidHexAnalysis = JoinCaptureAnalysisEngine.Analyze(invalidHexDocument);
        Assert(invalidHexAnalysis.Packets.Count == 1 && invalidHexAnalysis.Packets[0].Packet.Classification == "invalid-hex",
            "malformed capture invalid hex analysis");
        JoinReplayResult invalidHexReplay = JoinCaptureReplayEngine.Replay(invalidHexDocument);
        Assert(invalidHexReplay.InvalidEventCount == 1 && invalidHexReplay.Errors.Count == 1,
            "malformed capture invalid hex replay");

        JoinCaptureDocument invalidDiffLeft = new()
        {
            Events =
            [
                new JoinCaptureEvent
                {
                    Sequence = 1,
                    ConnectionId = 8,
                    Direction = "inbound",
                    Transport = "tcp",
                    EventType = "wire",
                    RawHex = "GG",
                },
            ],
        };
        JoinCaptureDocument invalidDiffRight = new()
        {
            Events =
            [
                invalidDiffLeft.Events[0] with { RawHex = "G" },
            ],
        };
        JoinCaptureDiff invalidDiff = JoinCaptureDiffEngine.Diff(invalidDiffLeft, invalidDiffRight);
        Assert(invalidDiff.Events.Count == 1 && invalidDiff.Events[0].Difference == "invalid-hex" &&
               invalidDiff.Events[0].ByteOffsets.Count == 0,
            "malformed capture diff is explicit");

        JoinCapturePacket shortAnalysis = JoinCaptureAnalysisEngine.AnalyzePacket([0xC1, 0x03, 0x40]);
        Assert(shortAnalysis.LengthMatches && shortAnalysis.Account is null && shortAnalysis.ServerCode is null,
            "short packet metadata is incomplete");

        JoinCaptureDocument incompleteDocument = new()
        {
            Events =
            [
                new JoinCaptureEvent
                {
                    Sequence = 1,
                    ConnectionId = 9,
                    Direction = "inbound",
                    Transport = "tcp",
                    EventType = "wire",
                    RawHex = "C10540",
                },
            ],
        };
        JoinReplayResult incompleteReplay = JoinCaptureReplayEngine.Replay(incompleteDocument);
        Assert(incompleteReplay.FrameCount == 0 && incompleteReplay.InvalidEventCount == 1 &&
               incompleteReplay.Errors.Single().Contains("stream ended", StringComparison.Ordinal),
            "incomplete stream replay is reported");
    }

    /// <summary>
    /// Reads the <c>+4</c> client session index off a request record. The contract
    /// renames <c>LoginRequest.ServerCode</c> to <c>SessionIndex</c>; the record in
    /// <c>JoinProtocol.cs</c> may still carry the old name while that rename lands,
    /// so the suite reads whichever property exists instead of pinning the order.
    /// </summary>
    private static ushort SessionIndexOf<T>(T request) where T : struct
    {
        object boxed = request;
        object? value = typeof(T).GetProperty("SessionIndex")?.GetValue(boxed)
            ?? typeof(T).GetProperty("ServerCode")?.GetValue(boxed);
        Assert(value is not null, "the request record exposes its session index member");
        return (ushort)value!;
    }

    /// <summary>
    /// G11/G13（2026-11-04 联动台账跨服共用坑①②）：
    /// ① 双空凭据 ⇒ 连接串走 Windows 集成认证（原版发行包形态），给任一凭据仍走 SQL 认证；
    /// ② MUJS_DB_* 环境变量优先于 ini（口令不 Trim），ini 缺省端点 = localhost,1433；
    /// ③ restore 凭证选列缺省回落到原生键 ChangePersonalCode（活体采样钉死的供值键）。
    /// 用 TEMP 里的临时 ini，环境变量用完即还原。
    /// </summary>
    private static void VerifyDbAuthAndOptions()
    {
        var integrated = new JoinServerOptions();
        string integratedCs = SqlAccountRepository.BuildConnectionString(integrated);
        Assert(SqlAccountRepository.IsIntegratedAuth(integrated), "empty user+password selects integrated auth");
        Assert(integratedCs.Contains("Integrated Security=True", StringComparison.OrdinalIgnoreCase),
            "the integrated-auth connection string carries Integrated Security=True");
        Assert(!integratedCs.Contains("User ID=", StringComparison.OrdinalIgnoreCase),
            "the integrated-auth connection string carries no UID");

        var sqlAuth = new JoinServerOptions { DbUser = "sa", DbPassword = "secret" };
        string sqlCs = SqlAccountRepository.BuildConnectionString(sqlAuth);
        Assert(!SqlAccountRepository.IsIntegratedAuth(sqlAuth), "any explicit credential keeps SQL auth");
        Assert(sqlCs.Contains("User ID=sa", StringComparison.OrdinalIgnoreCase)
               && !sqlCs.Contains("Integrated Security", StringComparison.OrdinalIgnoreCase),
            "the SQL-auth connection string carries the UID and no integrated flag");

        string path = Path.Combine(Path.GetTempPath(), "js-selftest-options-g13.ini");
        string originalServer = Environment.GetEnvironmentVariable("MUJS_DB_SERVER") ?? string.Empty;
        string originalPassword = Environment.GetEnvironmentVariable("MUJS_DB_PASSWORD") ?? string.Empty;
        try
        {
            File.WriteAllText(path,
                "[JoinServerInfo]\r\nChangePersonalCode = 1\r\nDbDatabase = MuOnlineTest\r\n");
            var nativeShape = JoinServerOptions.Load(path);
            Assert(nativeShape.DbServer == "localhost,1433",
                "a native-shaped ini defaults DbServer to localhost,1433 (G13①)");
            Assert(nativeShape.DbUser.Length == 0 && nativeShape.DbPassword.Length == 0,
                "a native-shaped ini yields empty credentials (integrated auth path)");
            Assert(nativeShape.RestoreUsesMembPwd,
                "no rewrite alias + ChangePersonalCode=1 falls back to the native memb__pwd branch");

            File.WriteAllText(path,
                "[JoinServerInfo]\r\nRestoreUsesMembPwd = 0\r\nChangePersonalCode = 1\r\nDbServer = 10.1.1.1,1433\r\n");
            var explicitAlias = JoinServerOptions.Load(path);
            Assert(!explicitAlias.RestoreUsesMembPwd,
                "an explicit RestoreUsesMembPwd=0 overrides the ChangePersonalCode fallback");

            Environment.SetEnvironmentVariable("MUJS_DB_SERVER", "env-host,1444");
            Environment.SetEnvironmentVariable("MUJS_DB_PASSWORD", "  env-secret  ");
            File.WriteAllText(path, "[JoinServerInfo]\r\nDbServer = ini-host,1433\r\nDbPassword = ini-secret\r\n");
            var envWins = JoinServerOptions.Load(path);
            Assert(envWins.DbServer == "env-host,1444", "MUJS_DB_SERVER overrides the ini endpoint");
            Assert(envWins.DbPassword == "  env-secret  ",
                "MUJS_DB_PASSWORD overrides the ini password and is not trimmed");
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUJS_DB_SERVER",
                originalServer.Length > 0 ? originalServer : null);
            Environment.SetEnvironmentVariable("MUJS_DB_PASSWORD",
                originalPassword.Length > 0 ? originalPassword : null);
            File.Delete(path);
        }
    }

    /// <summary>
    /// 原生 ini 数值键的非法值降级（2026-11-05 runB 活体采样钉死：
    /// `build/js_native_inivalid/` + `.ida-mcp/_js_ini_probe1/_js_live_sample_44184.json`）。
    /// 原版 reader 是 atoi 口径——非数字⇒0、"3.7"⇒3、负数原样、>2³² 回绕低 32 位、
    /// 字节宽字段截低字节；缺键才用调用方缺省。`int.TryParse` 对这四种形态全拒 ⇒
    /// 原生镜像键必须走 `GetInt32Native`，否则畸形配置会让限流/凭证选列与原版分叉。
    /// </summary>
    private static void VerifyNativeIniDegradation()
    {
        Assert(IniDocument.NativeAtoi("abc") == 0, "native ini: non-numeric degrades to 0");
        Assert(IniDocument.NativeAtoi("3.7") == 3, "native ini: prefix digits win (\"3.7\" -> 3)");
        Assert(IniDocument.NativeAtoi(" -5") == -5, "native ini: negatives are kept raw");
        Assert(IniDocument.NativeAtoi("99999999999") == 1215752191,
            "native ini: overflow wraps to the low 32 bits (runB measured 1215752191)");
        Assert(IniDocument.NativeAtoi("-7") == -7, "native ini: negative parses before byte truncation");
        Assert(IniDocument.NativeAtoi("42x") == 42, "native ini: stops at the first non-digit");
        Assert(IniDocument.NativeAtoi("") == 0 && IniDocument.NativeAtoi("   ") == 0,
            "native ini: empty/blank values are 0");

        string path = Path.Combine(Path.GetTempPath(), "js-selftest-native-ini.ini");
        try
        {
            File.WriteAllText(path,
                "[JoinServerInfo]\r\nMD5Encryption = abc\r\nChangePersonalCode = -7\r\n" +
                "RecordPackets = 3.7\r\nMaxSwitchCount_0 = 3.7\r\nPenaltyTime_0 = 30\r\n" +
                "MaxSwitchServerTimeCheck_0 = abc\r\nJoinServerPort = 55979x\r\n");
            var options = JoinServerOptions.Load(path);
            Assert(!options.Md5Encryption,
                "MD5Encryption=abc degrades to 0 (off) like the native (runB)");
            Assert(options.ChangePersonalCode,
                "ChangePersonalCode=-7 keeps the native raw value: byte 0xF9 is nonzero (runB measured 249)");
            Assert(options.RecordPackets,
                "RecordPackets=3.7 reads atoi 3 (nonzero, on) instead of the TryParse fallback");
            Assert(options.ConnectSwitchRates.AnyConfigured,
                "the limiter row with PenaltyTime_0=30 survives the malformed sibling keys");
            Assert(options.ConnectSwitchRates[0] == new ConnectSwitchRateLimit(30, 3, 0),
                "MaxSwitchCount_0=3.7 reads atoi 3 and MaxSwitchServerTimeCheck_0=abc reads 0 (runB)");
            Assert(options.ListenPort == 55979,
                "JoinServerPort=55979x reads atoi 55979 instead of falling back");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WriteString(Span<byte> destination, string value)
    {
        JoinProtocol.WriteFixedString(destination, value);
    }

    private static bool IsZero(ReadOnlySpan<byte> span)
    {
        foreach (byte value in span)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }

        _passed++;
    }
}
