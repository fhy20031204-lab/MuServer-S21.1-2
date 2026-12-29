using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using MuServer.Protocol;

namespace MuServer.ChatServer;

internal static class IntegrationSelfTest
{
    public static async Task RunAsync()
    {
        GapRegressionSelfTest.Run();
        VerifyOptionsLoad();
        VerifyRoomAndPacketCore();
        VerifyRoomSweepReleasesGrants();
        VerifyConcurrentRegistry();
        VerifyIpAccessRevocation();
        await VerifyUpstreamBackpressureAsync().ConfigureAwait(false);
        await VerifyUpstreamRegistrationAsync().ConfigureAwait(false);
        await VerifyRateLimitDoesNotBanAsync().ConfigureAwait(false);
        await VerifyControlIpFallbackAdmissionAsync().ConfigureAwait(false);
        await VerifyControlIpGateDenyAllAsync().ConfigureAwait(false);
        await VerifyListenPortTruncatesLikeNativeAsync().ConfigureAwait(false);
        await VerifyReceiveBacklogWaitsLikeNativeAsync().ConfigureAwait(false);
        await VerifyEndToEndHostAsync().ConfigureAwait(false);
        Console.WriteLine(
            "INTEGRATION-TEST PASSED: native client XOR32, DESX C3 ingress, auth-retry session retention, " +
            "zero-based sessions, join-order slots, room, XOR3 chat, empty-message broadcast, native disconnect " +
            "semantics, A2 reinvitation, pending-message delivery, MESSAGE_LOG daily file, upstream registration, " +
            "upstream backpressure queue and half-write continuation, " +
            "two-client end-to-end flow, join-failure ticket consumption, recoverable IP revocation, rate-limit " +
            "non-ban, 10s room-sweep grant release, second-auth session retention, " +
            "over-long chat length forwarded without dropping the sender, C4 authentication leg, " +
            "native [1]/[2] size-error log lines, address-carrying DelClient/DelAccountInfo lines, " +
            "first-packet hex kept off the main LOG, ControlIPActive=0 rewrite deny-all gate (P1-05), " +
            "receive-backlog native wait without disconnect (H-11), ControlIPActive exact-1 matrix (C9-01), listen-port WORD truncation (C9-02).");
    }

    private static void VerifyOptionsLoad()
    {
        var defaults = ChatServerOptions.Load(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ini"));
        Assert(defaults.DataServerPort == 55960 && defaults.MaxPacketPerSecond == 5,
            "native config defaults changed (DataServerPort 55960 / MaxPacketPerSecond 5)");

        string directory = Path.Combine(
            Path.GetTempPath(), "MuServer.ChatServer.Options", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "ChatServer.ini");
        File.WriteAllText(
            path,
            "[ChatServerInfo]\nDataserverPort=12345\nMaxPacketPerSecond=7\nControlIPActive=0\n");
        ChatServerOptions loaded = ChatServerOptions.Load(path);
        Assert(loaded.DataServerPort == 12345 && loaded.MaxPacketPerSecond == 7 && !loaded.ControlIpActive,
            "INI section/key lookup must be case-insensitive like GetPrivateProfileIntA");

        // C9-01 matrix at parse level: native fnCondition only opens the admission check
        // for the EXACT value 1; 2/-1 keep the deny-all gate instead of running the
        // whitelist after a 0x50 authorization.
        File.WriteAllText(path, "[ChatServerInfo]\nControlIPActive=1\n");
        Assert(ChatServerOptions.Load(path).ControlIpActive,
            "ControlIPActive=1 must run the native strict gate");
        File.WriteAllText(path, "[ChatServerInfo]\nControlIPActive=2\n");
        Assert(!ChatServerOptions.Load(path).ControlIpActive,
            "ControlIPActive=2 must keep the rewrite deny-all gate, not run the whitelist");
        File.WriteAllText(path, "[ChatServerInfo]\nControlIPActive=-1\n");
        Assert(!ChatServerOptions.Load(path).ControlIpActive,
            "ControlIPActive=-1 must keep the rewrite deny-all gate, not run the whitelist");

        // EX-04 risk 5 escape hatch: opt-in and off by default; only `= 1` turns it on.
        Assert(!defaults.ControlIpFallbackAllow && !loaded.ControlIpFallbackAllow,
            "ControlIPFallbackAllow must default to off (strict admission stays the shipped behaviour)");
        string fallbackPath = Path.Combine(directory, "Fallback.ini");
        File.WriteAllText(fallbackPath, "[ChatServerInfo]\nControlIPFallbackAllow=1\n");
        Assert(ChatServerOptions.Load(fallbackPath).ControlIpFallbackAllow,
            "ControlIPFallbackAllow=1 must be read as enabled (ini non-numeric keys are 0)");
        File.WriteAllText(fallbackPath, "[ChatServerInfo]\nControlIPFallbackAllow=true\n");
        Assert(!ChatServerOptions.Load(fallbackPath).ControlIpFallbackAllow,
            "a non-numeric ControlIPFallbackAllow must stay off, matching the native GetPrivateProfileIntA semantics");
    }

    private static void VerifyRoomAndPacketCore()
    {
        var rooms = new ChatRoomRegistry();
        var created = rooms.CreateRoomWithGrants("Alice", "Bob");
        ushort roomId = created.RoomId;
        AuthenticationGrant alice = created.Client;
        AuthenticationGrant bob = created.Friend;
        Assert((alice.Token & 0xFFFF) == alice.AuthSlot && (bob.Token & 0xFFFF) == bob.AuthSlot,
            "token does not contain the recovered global authentication slot");

        int roomsBeforeRollback = rooms.RoomCount;
        int grantsBeforeRollback = rooms.PendingGrantCount;
        bool rollbackObserved = false;
        try
        {
            rooms.CreateRoomWithGrants("ValidName", string.Empty);
        }
        catch (ArgumentException)
        {
            rollbackObserved = true;
        }

        Assert(rollbackObserved && rooms.RoomCount == roomsBeforeRollback &&
               rooms.PendingGrantCount == grantsBeforeRollback,
            "failed room creation left partial room or ticket state");

        // The recovered RoomInfo assigns the first free room slot when a client actually joins;
        // it does not reuse the global authentication slot or the A0 response type as a member index.
        Assert(rooms.TryJoin(roomId, bob.Token, 102, out JoinResult? first, out JoinFailure firstJoin, out _) &&
               firstJoin == JoinFailure.None,
            "Bob could not authenticate");
        Assert(first is { JoinedMember.Index: 0, ExistingMembers.Count: 0, AllMembers.Count: 1 },
            "first room membership is invalid");
        Assert(rooms.TryJoin(roomId, alice.Token, 101, out JoinResult? second, out JoinFailure secondJoin, out _) &&
               secondJoin == JoinFailure.None,
            "Alice could not authenticate");
        Assert(second is { JoinedMember.Index: 1, ExistingMembers.Count: 1, AllMembers.Count: 2 },
            "room slots were not assigned in join order");
        Assert(!rooms.TryJoin(roomId, bob.Token, 103, out _, out JoinFailure replay, out _) &&
               replay == JoinFailure.UnknownToken,
            "authentication token was reusable");
        Assert(rooms.ActiveGrantCount == 2 && rooms.PendingGrantCount == 0,
            "active authentication slots were released too early");

        var secondRoom = rooms.CreateRoomWithGrants("Carol", "Dave");
        Assert(secondRoom.Client.AuthSlot == 2 && secondRoom.Friend.AuthSlot == 3,
            "active global authentication slots were reused");
        rooms.RemoveRoom(secondRoom.RoomId);

        byte aliceIndex = second!.JoinedMember.Index;
        byte[] chatPacket = ChatProtocol.BuildChatMessage(aliceIndex, "hello");
        var decoder = new MuPacketStreamDecoder();
        decoder.Append(chatPacket);
        Assert(decoder.TryRead(out MuPacketFrame? chatFrame) && chatFrame is not null, "chat frame did not decode");
        Assert(ChatProtocol.ReadChatMessage(chatFrame!) == "hello", "XOR3 chat roundtrip failed");

        byte[] transportAuthentication = ChatProtocol.BuildAuthenticationRequest(0, 68_222_976);
        byte[] plainAuthentication = transportAuthentication.ToArray();
        ChatProtocol.EncryptClientTransport(transportAuthentication);
        Assert(Convert.ToHexString(transportAuthentication) == "C11000FEE6C5CA9ECD300C52FF61EBE4",
            "client XOR32 authentication vector does not match the native capture");
        ChatProtocol.DecryptClientTransport(transportAuthentication);
        Assert(transportAuthentication.SequenceEqual(plainAuthentication),
            "client XOR32 transport roundtrip failed");

        byte[] response = ChatProtocol.BuildAuthenticationResponse(true, alice, bob, 0x120, 1, 0);
        byte[] wrapped = ChatProtocol.WrapDataServerResponse(response);
        Assert(wrapped.Length == 0x2D && wrapped[2] == 0xE1 && wrapped[3] == 0xA0,
            "MUDevs DataServer response wrapper is invalid");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(32, 4)) == alice.Token,
            "authentication token layout is invalid");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(36, 4)) == 0,
            "native A0 compatibility requires the second token field to remain zero");

        VerifyNativeAuthenticationResponses();

        ushort tenNameRoom = rooms.CreateRoom();
        AuthenticationGrant tenName = rooms.Register(tenNameRoom, "ABCDEFGHIJ");
        byte[] tenNameResponse = ChatProtocol.BuildAuthenticationResponse(true, tenName, null, 1, 1, 0);
        Assert(ChatProtocol.ReadFixedString(tenNameResponse.AsSpan(6, 10)) == "ABCDEFGHIJ",
            "10-byte character name was truncated");
        rooms.RemoveRoom(tenNameRoom);

        LeaveResult? bobLeave = rooms.Leave(102, roomId, bob.Token);
        Assert(bobLeave is { LeftMember.Index: 0, RemainingMembers.Count: 1 },
            "room leave state is invalid");
        ReadOnlySpan<byte> encryptedPayload = chatPacket.AsSpan(5, chatPacket[4]);
        Assert(rooms.TryCreateReinvite(roomId, aliceIndex, encryptedPayload, out AuthenticationGrant? firstReinvite) &&
               firstReinvite is not null && firstReinvite.Name == "Bob",
            "missing primary member did not receive a reinvitation grant");
        Assert(!rooms.TryCreateReinvite(roomId, aliceIndex, encryptedPayload, out _),
            "duplicate reinvitation was issued while one was pending");
        AuthenticationGrant? reinvite = firstReinvite;
        AuthenticationGrant reinviteGrant = reinvite!;
        byte[] reinvitePacket = ChatProtocol.BuildRoomReinvitation(reinviteGrant);
        Assert(reinvitePacket.Length == 0x78 && reinvitePacket[2] == 0xA2 &&
               BinaryPrimitives.ReadUInt16LittleEndian(reinvitePacket.AsSpan(4, 2)) == roomId &&
               ChatProtocol.ReadFixedString(reinvitePacket.AsSpan(6, 10)) == "Bob" &&
               BinaryPrimitives.ReadUInt32LittleEndian(reinvitePacket.AsSpan(16, 4)) == reinviteGrant.Token,
            "A2 room reinvitation packet layout is invalid");
        Assert(rooms.TryJoin(
                   roomId, reinviteGrant.Token, 103, out JoinResult? rejoined, out JoinFailure reinviteJoin, out _) &&
               reinviteJoin == JoinFailure.None &&
               rejoined is { JoinedMember.Index: 0, PendingChat: not null },
            "reinvited member could not rejoin with the pending message");
        byte[] pendingPacket = ChatProtocol.BuildPendingChatMessage(rejoined!.PendingChat!);
        Assert(pendingPacket[3] == aliceIndex && pendingPacket.AsSpan(5).SequenceEqual(encryptedPayload),
            "pending chat bytes or original sender index changed during delivery");

        Assert(rooms.Leave(101, roomId, alice.Token) is { RemainingMembers.Count: 1 },
            "Alice leave state is invalid");
        Assert(rooms.Leave(103, roomId, reinviteGrant.Token) is { RemainingMembers.Count: 0 },
            "reinvited Bob leave state is invalid");
        Assert(rooms.ActiveGrantCount == 0, "active authentication slots leaked after departure");

        VerifyJoinFailureModes();
    }

    // Regression: the 10-second empty-room sweep must destroy the dead room's tickets.
    // Otherwise the next room created with the recycled id would accept a token minted
    // for the previous room and could deliver that room's pending chat.
    private static void VerifyRoomSweepReleasesGrants()
    {
        var rooms = new ChatRoomRegistry();
        var created = rooms.CreateRoomWithGrants("SweepAlice", "SweepBob");
        Assert(rooms.RoomCount == 1 && rooms.PendingGrantCount == 2,
            "room-sweep fixture is invalid");

        AgeRoomLastActivity(rooms, created.RoomId, TimeSpan.FromSeconds(11));
        rooms.CleanupExpired();
        Assert(rooms.RoomCount == 0 && rooms.PendingGrantCount == 0,
            "10s room sweep left the dead room's authentication grants behind");

        var recycled = rooms.CreateRoomWithGrants("NextAlice", "NextBob");
        Assert(recycled.RoomId == created.RoomId && rooms.PendingGrantCount == 2,
            "room id was not recycled with fresh grants for the sweep regression test");
        rooms.RemoveRoom(recycled.RoomId);
    }

    private static void VerifyJoinFailureModes()
    {
        var mismatchRooms = new ChatRoomRegistry();
        var roomA = mismatchRooms.CreateRoomWithGrants("MismatchA", "MismatchA2");
        var roomB = mismatchRooms.CreateRoomWithGrants("MismatchB", "MismatchB2");
        int mismatchPending = mismatchRooms.PendingGrantCount;
        Assert(!mismatchRooms.TryJoin(
                   roomB.RoomId, roomA.Client.Token, 201, out _, out JoinFailure mismatch, out _) &&
               mismatch == JoinFailure.UnknownToken,
            "ticket for another room was not rejected as unknown");
        Assert(mismatchRooms.PendingGrantCount == mismatchPending,
            "unknown-token rejection consumed the authentication grant");
        Assert(mismatchRooms.TryJoin(
                   roomA.RoomId, roomA.Client.Token, 202, out _, out JoinFailure mismatchJoin, out _) &&
               mismatchJoin == JoinFailure.None,
            "ticket rejected for a room mismatch could not be used afterwards");
        Assert(!mismatchRooms.TryJoin(
                   roomA.RoomId, 0xDEADBEEF, 203, out _, out JoinFailure random, out _) &&
               random == JoinFailure.UnknownToken &&
               mismatchRooms.PendingGrantCount == mismatchPending - 1,
            "random token rejection changed pending authentication grants");

        var missingRooms = new ChatRoomRegistry();
        var missing = missingRooms.CreateRoomWithGrants("Missing", "MissingFriend");
        int missingPending = missingRooms.PendingGrantCount;
        RemoveRoomStateOnly(missingRooms, missing.RoomId);
        Assert(!missingRooms.TryJoin(
                   missing.RoomId, missing.Client.Token, 210, out _, out JoinFailure gone,
                   out string? goneName) &&
               gone == JoinFailure.RoomMissing && goneName == "Missing",
            "ticket for a destroyed room was not rejected as RoomMissing");
        Assert(missingRooms.PendingGrantCount == missingPending - 1,
            "room-missing rejection did not consume the ticket");
        Assert(!missingRooms.TryJoin(
                   missing.RoomId, missing.Client.Token, 210, out _, out JoinFailure goneRetry, out _) &&
               goneRetry == JoinFailure.UnknownToken,
            "room-missing ticket was reusable");

        var duplicateRooms = new ChatRoomRegistry();
        var duplicate = duplicateRooms.CreateRoomWithGrants("Twin", "Twin");
        Assert(duplicateRooms.TryJoin(
                   duplicate.RoomId, duplicate.Client.Token, 220, out _, out JoinFailure firstTwin, out _) &&
               firstTwin == JoinFailure.None,
            "first duplicate-name ticket could not join");
        Assert(!duplicateRooms.TryJoin(
                   duplicate.RoomId, duplicate.Friend.Token, 221, out _, out JoinFailure duplicateFailure,
                   out string? duplicateName) &&
               duplicateFailure == JoinFailure.DuplicateName && duplicateName == "Twin",
            "duplicate member name was not rejected");
        Assert(!duplicateRooms.TryJoin(
                   duplicate.RoomId, duplicate.Friend.Token, 221, out _, out JoinFailure duplicateRetry, out _) &&
               duplicateRetry == JoinFailure.UnknownToken,
            "duplicate-name rejection did not consume the ticket");

        var casingRooms = new ChatRoomRegistry();
        var casing = casingRooms.CreateRoomWithGrants("Case", "case");
        Assert(casingRooms.TryJoin(casing.RoomId, casing.Client.Token, 230, out _, out _, out _) &&
               casingRooms.TryJoin(casing.RoomId, casing.Friend.Token, 231, out _, out _, out _),
            "case-different names must remain distinct (native strcmp)");

        var fullRooms = new ChatRoomRegistry();
        var full = fullRooms.CreateRoomWithGrants("Full0", "Full1");
        var fullGrants = new List<AuthenticationGrant> { full.Client, full.Friend };
        for (int index = 2; index < ChatRoomRegistry.MaximumMembersPerRoom; index++)
        {
            fullGrants.Add(fullRooms.Register(full.RoomId, $"Full{index}"));
        }

        for (int index = 0; index < fullGrants.Count; index++)
        {
            Assert(fullRooms.TryJoin(
                       full.RoomId, fullGrants[index].Token, 300 + index, out _, out JoinFailure fullJoin, out _) &&
                   fullJoin == JoinFailure.None,
                "member could not fill the chat room");
        }

        AuthenticationGrant overflow = fullRooms.Register(full.RoomId, "Full10");
        Assert(fullRooms.PendingGrantCount == 1,
            "full-room invitation did not create a ticket");
        Assert(!fullRooms.TryJoin(
                   full.RoomId, overflow.Token, 310, out _, out JoinFailure fullFailure,
                   out string? fullName) &&
               fullFailure == JoinFailure.RoomFull && fullName == "Full10",
            "ticket for a full room was not rejected as RoomFull");
        Assert(fullRooms.PendingGrantCount == 0,
            "full-room rejection did not consume the ticket");
        Assert(!fullRooms.TryJoin(
                   full.RoomId, overflow.Token, 310, out _, out JoinFailure fullRetry, out _) &&
               fullRetry == JoinFailure.UnknownToken,
            "full-room ticket was reusable");
    }

    // The 10-second room sweep can drop a room while its 30-second tickets survive.
    private static void RemoveRoomStateOnly(ChatRoomRegistry rooms, ushort roomId)
    {
        var field = typeof(ChatRoomRegistry).GetField(
            "_rooms",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var map = (System.Collections.IDictionary?)field?.GetValue(rooms);
        Assert(map is not null, "chat room state map is unavailable");
        map!.Remove(roomId);
    }

    // Ages the private RoomState.LastActivityUtc so the 10-second empty-room sweep fires.
    private static void AgeRoomLastActivity(ChatRoomRegistry rooms, ushort roomId, TimeSpan age)
    {
        var field = typeof(ChatRoomRegistry).GetField(
            "_rooms",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var map = (System.Collections.IDictionary?)field?.GetValue(rooms);
        Assert(map is not null && map.Contains(roomId), "chat room state is unavailable");
        object? room = map![roomId];
        var property = room?.GetType().GetProperty(
            "LastActivityUtc",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        Assert(property is { CanWrite: true }, "chat room activity timestamp is unavailable");
        property!.SetValue(room, DateTime.UtcNow - age);
    }

    private static void VerifyNativeAuthenticationResponses()
    {
        DateTime expires = DateTime.UtcNow.AddMinutes(1);
        var alice = new AuthenticationGrant(0, 0, "Alice", 0x04110000, expires);
        var bob = new AuthenticationGrant(1, 0, "Bob", 0x05BB0001, expires);

        byte[] aliceResponse = ChatProtocol.WrapDataServerResponse(
            ChatProtocol.BuildAuthenticationResponse(true, alice, bob, 0x0120, 1, 0));
        byte[] bobResponse = ChatProtocol.WrapDataServerResponse(
            ChatProtocol.BuildAuthenticationResponse(true, bob, alice, 0x0121, 1, 1));

        // ⚠ 设计偏离锁（29 号 §4.7④，2026-10-28 活体补证）：下面两条 44B 应答的
        // [42..44] 尾三字节重写固定写 0，而原版放任栈残留（32158 活体实测：空名 A0
        // 的应答尾三字节 = F8 14 00，见 docs/2026-10-28-A0失败帧活体对拍.md）。
        // 不要为「对齐原版」把残留补回 —— 本断言锁的是刻意的确定性清零，不是原生同形。
        const string nativeAliceStable =
            "C12DE1A0010000416C6963650000000000426F6200000000000000200101000000000011040000000000";
        const string nativeBobStable =
            "C12DE1A0010000426F6200000000000000416C69636500000000002101010000000100BB050000000001";
        Assert(Convert.ToHexString(aliceResponse.AsSpan(0, 42)) == nativeAliceStable,
            "Alice E1/A0 response differs from the stable native capture");
        Assert(Convert.ToHexString(bobResponse.AsSpan(0, 42)) == nativeBobStable,
            "Bob E1/A0 response differs from the stable native capture");
        Assert(aliceResponse.AsSpan(42).IndexOfAnyExcept((byte)0) < 0 &&
               bobResponse.AsSpan(42).IndexOfAnyExcept((byte)0) < 0,
            "reserved E1/A0 response bytes must be cleared instead of copying native stack remnants");
    }

    private static void VerifyConcurrentRegistry()
    {
        var rooms = new ChatRoomRegistry();
        var roomIds = new System.Collections.Concurrent.ConcurrentBag<ushort>();
        Parallel.For(0, 100, index =>
        {
            var created = rooms.CreateRoomWithGrants($"A{index}", $"B{index}");
            roomIds.Add(created.RoomId);
        });
        Assert(roomIds.Distinct().Count() == 100, "concurrent room creation produced duplicate ids");
        Assert(rooms.RoomCount == 100 && rooms.PendingGrantCount == 200,
            "concurrent room or grant counts are inconsistent");
    }

    private static void VerifyIpAccessRevocation()
    {
        var access = new IpAccessManager();
        Assert(access.Allow(IPAddress.Loopback, "test"), "fresh IP allowance was ignored");
        Assert(access.IsAllowed(IPAddress.Loopback), "allowed IP was not accepted");
        access.Revoke(IPAddress.Loopback);
        Assert(!access.IsAllowed(IPAddress.Loopback), "revoked IP is still allowed");
        Assert(!access.Allow(IPAddress.Loopback, "Reallow"), "revoked IP was re-allowed");
        Assert(!access.IsAllowed(IPAddress.Loopback), "revoked IP became allowed again");
        Assert(access.Count == 0 && access.Snapshot() is [{ Allowed: false }],
            "revoked IP remained in the access table");
        Assert(access.Allow(IPAddress.Loopback, "operator", manual: true) && access.IsAllowed(IPAddress.Loopback),
            "operator could not recover a revoked address");
        access.Clear();
        IPAddress other = IPAddress.Parse("127.0.0.2");
        Assert(access.Allow(other, "fresh"), "revocation blocked an unrelated address");
        Assert(access.IsAllowed(other) && access.Count == 1,
            "unrelated address was not allowed");
    }

    private static async Task VerifyRateLimitDoesNotBanAsync()
    {
        string logDirectory = Path.Combine(
            Path.GetTempPath(), "MuServer.ChatServer.RateLimit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        // No upstream authorization source, so the admission gate is turned off for this
        // probe. ControlIPActive=false is rewrite deny-all (report C8 P1-05), so the probe
        // needs the non-native "gate off, admit everybody" switch.
        var options = new ChatServerOptions
        {
            ListenPort = 0,
            CaptureOnly = false,
            ControlIpActive = false,
            ControlIpDisabledAllowsAll = true,
            EnableUpstreamConnections = false,
            MaxPacketPerSecond = 2,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new ChatServerHost(
            options, log, Path.Combine(logDirectory, "runtime"));
        Task hostTask = host.RunAsync(cancellation.Token);
        using (var limited = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true })
        {
            await limited.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            await limited.GetStream().WriteAsync(
                new byte[] { 0xC1, 0x03, 0x05, 0xC1, 0x03, 0x05, 0xC1, 0x03, 0x05 },
                cancellation.Token).ConfigureAwait(false);
            byte[] buffer = new byte[1];
            Assert(await limited.GetStream().ReadAsync(buffer, cancellation.Token).ConfigureAwait(false) == 0,
                "packet rate limit did not close the connection");
        }

        using (var probe = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true })
        {
            await probe.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            await probe.GetStream().WriteAsync(
                new byte[] { 0xC1, 0x03, 0x05 }, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);
            bool closed;
            try
            {
                closed = probe.Client.Poll(0, SelectMode.SelectRead) && probe.Client.Available == 0;
            }
            catch (SocketException)
            {
                closed = true;
            }

            Assert(!closed, "packet rate limit banned the source IP (replacement connection closed)");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// EX-04 risk 5 逃生门（<c>ControlIPFallbackAllow</c>）：ControlIPActive=1 且该地址从未收到
    /// <c>C1 23 50</c> 准入授权时，缺省必须**拒绝**（strict 是暴露 0x50 链断掉的那一面）；
    /// <c>=1</c> 才降级放行。两条都跑真 TCP，判据 =「连接是否被立刻关掉」：关 ⇒ 拒绝，2s 无数据且未关 ⇒ 放行。
    /// </summary>
    private static async Task VerifyControlIpFallbackAdmissionAsync()
    {
        string root = Path.Combine(
            Path.GetTempPath(), "MuServer.ChatServer.FallbackAdmission", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        async Task<bool> UnauthorizedConnectSurvivesAsync(bool fallbackAllow, CancellationToken token)
        {
            string logDirectory = Path.Combine(root, fallbackAllow ? "degraded" : "strict");
            Directory.CreateDirectory(logDirectory);
            using var log = new ServerLog(logDirectory);
            var probeOptions = new ChatServerOptions
            {
                ListenPort = 0,
                CaptureOnly = false,
                ControlIpActive = true,
                ControlIpFallbackAllow = fallbackAllow,
                EnableUpstreamConnections = false,
            };

            using var hostCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            await using var host = new ChatServerHost(probeOptions, log, Path.Combine(logDirectory, "runtime"));
            Task hostTask = host.RunAsync(hostCancellation.Token);
            try
            {
                using var probe = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
                await probe.ConnectAsync(IPAddress.Loopback, host.BoundPort, token).ConfigureAwait(false);
                using var readCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                readCancellation.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    var buffer = new byte[1];
                    int read = await probe.GetStream().ReadAsync(buffer, readCancellation.Token).ConfigureAwait(false);
                    return read != 0;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    return true; // 2s 内既没被关也没数据 ⇒ 连接被放行（服务端在等完整帧）
                }
            }
            finally
            {
                hostCancellation.Cancel();
                try
                {
                    await hostTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Assert(!await UnauthorizedConnectSurvivesAsync(false, cancellation.Token).ConfigureAwait(false),
            "an address with no 0x50 record must be rejected while ControlIPFallbackAllow is off");
        Assert(await UnauthorizedConnectSurvivesAsync(true, cancellation.Token).ConfigureAwait(false),
            "ControlIPFallbackAllow=1 must degrade to admitting an address that never received a 0x50");
    }

    /// <summary>
    /// Report C8 P1-05 (native semantics corrected 2026-11-05 by live probe: native
    /// fnCondition short-circuits to CF_ACCEPT when ControlIPActive != 1, i.e. native
    /// would allow everyone). The rewrite keeps deny-all for != 1 as deliberate
    /// hardening - the flag must not read as "switch the whitelist off". Both legs run
    /// over real TCP: deny-all must drop the connection at once, and the opt-in
    /// ControlIpDisabledAllowsAll switch restores the native allow-all shape for lab use.
    /// </summary>
    private static async Task VerifyControlIpGateDenyAllAsync()
    {
        string root = Path.Combine(
            Path.GetTempPath(), "MuServer.ChatServer.GateDenyAll", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        async Task<bool> ConnectSurvivesAsync(bool allowAll, CancellationToken token)
        {
            string logDirectory = Path.Combine(root, allowAll ? "allow-all" : "deny-all");
            Directory.CreateDirectory(logDirectory);
            using var log = new ServerLog(logDirectory);
            var probeOptions = new ChatServerOptions
            {
                ListenPort = 0,
                CaptureOnly = false,
                ControlIpActive = false,
                ControlIpDisabledAllowsAll = allowAll,
                EnableUpstreamConnections = false,
            };

            using var hostCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            await using var host = new ChatServerHost(probeOptions, log, Path.Combine(logDirectory, "runtime"));
            Task hostTask = host.RunAsync(hostCancellation.Token);
            try
            {
                using var probe = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
                await probe.ConnectAsync(IPAddress.Loopback, host.BoundPort, token).ConfigureAwait(false);
                using var readCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                readCancellation.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    // A keepalive frame: with the gate off the native admits nobody, so the
                    // accept path closes the socket and this read returns 0.
                    await probe.GetStream().WriteAsync(new byte[] { 0xC1, 0x03, 0x05 }, token).ConfigureAwait(false);
                    var buffer = new byte[1];
                    int read = await probe.GetStream().ReadAsync(buffer, readCancellation.Token).ConfigureAwait(false);
                    return read != 0;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
                catch (SocketException)
                {
                    return false;
                }
            }
            finally
            {
                hostCancellation.Cancel();
                try
                {
                    await hostTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Assert(!await ConnectSurvivesAsync(false, cancellation.Token).ConfigureAwait(false),
            "ControlIPActive=0 must reject every connection like the native gate (P1-05)");
        Assert(await ConnectSurvivesAsync(true, cancellation.Token).ConfigureAwait(false),
            "ControlIpDisabledAllowsAll=1 must restore the retired admit-all behaviour");
    }

    /// <summary>
    /// C9-02: native stores ChatServerPortTCP in a WORD (word_14039D2B8) and passes the
    /// unsigned short straight into the listener setup, so 70000 binds as 4464 (0x1170).
    /// The rewrite used to hand the raw int to TcpListener and exit 1 with an
    /// ArgumentOutOfRangeException before any status was written.
    /// </summary>
    private static async Task VerifyListenPortTruncatesLikeNativeAsync()
    {
        string logDirectory = Path.Combine(
            Path.GetTempPath(), "MuServer.ChatServer.ListenPortTruncate", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var probeOptions = new ChatServerOptions
        {
            ListenPort = 70000,
            CaptureOnly = false,
            EnableUpstreamConnections = false,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new ChatServerHost(probeOptions, log, Path.Combine(logDirectory, "runtime"));
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            Assert(host.BoundPort == 0x1170,
                $"ChatServerPortTCP=70000 must bind as 4464 (0x1170) like the native WORD store, got {host.BoundPort}");
        }
        finally
        {
            cancellation.Cancel();
            try
            {
                await hostTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // ServerLog rolls by LOCAL date (EnsureWriterUnsafe uses DateTime.Now); dispose
        // first, the writer holds the file open and a plain ReadAllText would collide.
        log.Dispose();
        string logText = File.ReadAllText(Path.Combine(logDirectory, "LOG", $"{DateTime.Now:yyyy-MM-dd}.txt"));
        Assert(logText.Contains("ChatServerPortTCP 70000 outside unsigned short range", StringComparison.Ordinal),
            "the listen-port truncation warning is missing from the main LOG");
    }

    /// <summary>
    /// H-11: the native receive leg (sub_140015A60) re-arms WSARecv with
    /// len = 9216 - backlog and the framer (sub_140014870.c:60-64) WAITS for an
    /// incomplete frame instead of disconnecting, so the original has no
    /// "backlog too large" close at all - TCP backpressure stops a flooding peer.
    /// The rewrite used to throw InvalidDataException past 2x the packet size and
    /// drop the socket. A tiny MaximumPacketSize binds the headroom cap so one
    /// oversized chunk proves the stream survives byte-exact.
    /// </summary>
    private static async Task VerifyReceiveBacklogWaitsLikeNativeAsync()
    {
        string logDirectory = Path.Combine(
            Path.GetTempPath(), "MuServer.ChatServer.Overflow", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var options = new ChatServerOptions
        {
            ListenPort = 0,
            CaptureOnly = false,
            ControlIpActive = false,
            ControlIpDisabledAllowsAll = true,
            EnableUpstreamConnections = false,
            MaximumPacketSize = 16,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using (var host = new ChatServerHost(options, log, Path.Combine(logDirectory, "runtime")))
        {
            Task hostTask = host.RunAsync(cancellation.Token);
            using (var probe = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true })
            {
                await probe.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
                // Four 10-byte frames split across three writes. With the old 2x-overflow
                // path (max=16, cap 32), the second Append (6+30=36 bytes) rejected the
                // backlog and killed the socket; with the headroom cap every byte below
                // must drain as frames, in order, without any size-error line.
                byte[] chunk1 = [0xC1, 0x0A, 0x03, 0x01, 0x02, 0x03];
                byte[] chunk2 =
                [
                    0x04, 0x05, 0x06, 0x07,                                          // completes frame 1 (head 0x03)
                    0xC1, 0x0A, 0x03, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17,      // frame 2 (head 0x03)
                    0xC1, 0x0A, 0x03, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27,      // frame 3 (head 0x03)
                    0xC1, 0x0A, 0x03, 0x31, 0x32, 0x33,                              // frame 4, 6 of 10 bytes
                ];
                byte[] chunk3 = [0x34, 0x35, 0x36, 0x37];                            // completes frame 4
                Stream stream = probe.GetStream();
                await stream.WriteAsync(chunk1, cancellation.Token).ConfigureAwait(false);
                await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
                await stream.WriteAsync(chunk2, cancellation.Token).ConfigureAwait(false);
                await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
                await stream.WriteAsync(chunk3, cancellation.Token).ConfigureAwait(false);

                string mainLogPath = Directory.GetFiles(Path.Combine(logDirectory, "LOG"))[0];
                string mainLog = await ReadLogAsync(mainLogPath).ConfigureAwait(false);
                for (int waited = 0;
                     CountOf(mainLog, "[PacketNormalUnk][Head:3]") < 4 && waited < 50;
                     waited++)
                {
                    await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
                    mainLog = await ReadLogAsync(mainLogPath).ConfigureAwait(false);
                }

                Assert(CountOf(mainLog, "[PacketNormalUnk][Head:3]") == 4,
                    "the flooded receive backlog lost or reordered stream bytes (H-11)");
                Assert(!mainLog.Contains("Protocol size error", StringComparison.Ordinal) &&
                       !mainLog.Contains("Protocol header error", StringComparison.Ordinal),
                    "the headroom-capped receive leg still disconnected a buffered peer (H-11)");
            }

            cancellation.Cancel();
            try
            {
                await hostTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        string finalLog = await ReadLogAsync(Directory.GetFiles(Path.Combine(logDirectory, "LOG"))[0]).ConfigureAwait(false);
        Assert(CountOf(finalLog, "] AddClient (") == 1 && CountOf(finalLog, "] DelClient (") == 1,
            "the backlog leg opened or closed the connection more than once (H-11)");
    }

    private static async Task<string> ReadLogAsync(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static async Task VerifyUpstreamRegistrationAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.ChatServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var receivedPacket = new TaskCompletionSource<MuPacketFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var upstream = new UpstreamConnection(
            "FakeDataServer",
            "127.0.0.1",
            port,
            55980,
            1,
            log,
            (_, frame) =>
            {
                receivedPacket.TrySetResult(frame);
                return ValueTask.CompletedTask;
            });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task upstreamTask = upstream.RunAsync(cancellation.Token);
        using TcpClient accepted = await listener.AcceptTcpClientAsync(cancellation.Token).ConfigureAwait(false);
        byte[] registration = new byte[0x3A];
        await ReadExactlyAsync(accepted.GetStream(), registration, cancellation.Token).ConfigureAwait(false);
        Assert(registration[0] == 0xC1 && registration[1] == 0x3A && registration[2] == 0x00,
            "registration header is invalid");
        Assert(registration[3] == 1, "registration id is invalid");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(registration.AsSpan(4, 2)) == 55980,
            "registration port is invalid");
        Assert(ChatProtocol.ReadFixedString(registration.AsSpan(6, 50)) == "ChatServer",
            "registration name is invalid");
        Assert(registration[56] == 0xFD && registration[57] == 0xFF,
            "registration trailer server code must be 0xFFFD little-endian");

        await accepted.GetStream().WriteAsync(new byte[] { 0xC1, 0x03, 0x50 }, cancellation.Token)
            .ConfigureAwait(false);
        MuPacketFrame callbackFrame = await receivedPacket.Task.WaitAsync(cancellation.Token).ConfigureAwait(false);
        Assert(callbackFrame.HeadCode == 0x50, "upstream receive callback failed");
        cancellation.Cancel();
        listener.Stop();
        try
        {
            await upstreamTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task VerifyUpstreamBackpressureAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Server.ReceiveBufferSize = 4096;
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string logDirectory = Path.Combine(
            Path.GetTempPath(), "MuServer.ChatServer.Backpressure", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        await using var upstream = new UpstreamConnection(
            "SlowDataServer",
            "127.0.0.1",
            port,
            55980,
            1,
            log,
            (_, _) => ValueTask.CompletedTask,
            sendBufferSize: 4096);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Task upstreamTask = upstream.RunAsync(cancellation.Token);
        using TcpClient accepted = await listener.AcceptTcpClientAsync(cancellation.Token).ConfigureAwait(false);
        // Keep both kernel buffers small so the 400KB frame cannot disappear into
        // loopback buffering before the test observes the backlog.
        accepted.Client.ReceiveBufferSize = 4096;
        byte[] registration = new byte[0x3A];
        await ReadExactlyAsync(accepted.GetStream(), registration, cancellation.Token).ConfigureAwait(false);
        Assert(registration[2] == 0x00, "backpressure registration header is invalid");

        byte[] first = new byte[400_000];
        byte[] second = new byte[1024];
        for (int i = 0; i < first.Length; i++)
        {
            first[i] = (byte)(i * 31);
        }

        for (int i = 0; i < second.Length; i++)
        {
            second[i] = (byte)(0xA5 ^ i);
        }

        var stopwatch = Stopwatch.StartNew();
        await upstream.SendAsync(first, cancellation.Token).ConfigureAwait(false);
        await upstream.SendAsync(second, cancellation.Token).ConfigureAwait(false);
        Assert(stopwatch.Elapsed < TimeSpan.FromSeconds(1), "upstream SendAsync blocked on a slow reader");
        await Task.Delay(200, cancellation.Token).ConfigureAwait(false);
        Assert(upstream.PendingSendBytes > 0, "slow upstream did not leave a pending backlog");

        // The old implementation threw after a 5s send timeout and reconnected,
        // dropping the in-flight response. The queued writer has no such timer.
        await Task.Delay(TimeSpan.FromSeconds(5.5), cancellation.Token).ConfigureAwait(false);
        Assert(upstream.Connected, "backpressured upstream disconnected before the queue drained");
        Assert(upstream.PendingSendBytes > 0, "backpressure did not survive the old 5s send timeout");

        byte[] received = new byte[first.Length + second.Length];
        await ReadExactlyAsync(accepted.GetStream(), received, cancellation.Token).ConfigureAwait(false);
        Assert(received.AsSpan(0, first.Length).SequenceEqual(first), "queued upstream bytes were corrupted");
        Assert(received.AsSpan(first.Length).SequenceEqual(second), "upstream queue did not preserve send order");

        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (upstream.PendingSendBytes != 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, cancellation.Token).ConfigureAwait(false);
        }

        Assert(upstream.PendingSendBytes == 0, "upstream pending bytes did not drain");

        bool overflow = false;
        try
        {
            await upstream.SendAsync(new byte[UpstreamConnection.MaximumPendingBytes + 1], cancellation.Token)
                .ConfigureAwait(false);
        }
        catch (IOException)
        {
            overflow = true;
        }

        Assert(overflow, "upstream queue cap did not reject an oversized frame");
        deadline = DateTime.UtcNow.AddSeconds(2);
        while (upstream.Connected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, cancellation.Token).ConfigureAwait(false);
        }

        Assert(!upstream.Connected, "upstream queue overflow did not close the connection");

        cancellation.Cancel();
        listener.Stop();
        try
        {
            await upstreamTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task VerifyEndToEndHostAsync()
    {
        var dataListener = new TcpListener(IPAddress.Loopback, 0);
        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        dataListener.Start();
        joinListener.Start();
        int dataPort = ((IPEndPoint)dataListener.LocalEndpoint).Port;
        int joinPort = ((IPEndPoint)joinListener.LocalEndpoint).Port;
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.ChatServer.E2E", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var options = new ChatServerOptions
        {
            ListenPort = 0,
            DataServerAddress = "127.0.0.1",
            DataServerPort = dataPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = joinPort,
            CaptureOnly = false,
            EnableUpstreamConnections = true,
            UpstreamRegistrationId = 1,
            WrapDataServerResponses = true,
            MaxPacketPerSecond = 100,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        // Report #31 A-13: an injected runtime directory keeps the suite away from the
        // status.json of an installed service.
        string runtimeDirectory = Path.Combine(logDirectory, "runtime");
        await using var host = new ChatServerHost(options, log, runtimeDirectory);
        Task hostTask = host.RunAsync(cancellation.Token);
        using TcpClient data = await dataListener.AcceptTcpClientAsync(cancellation.Token).ConfigureAwait(false);
        using TcpClient join = await joinListener.AcceptTcpClientAsync(cancellation.Token).ConfigureAwait(false);
        byte[] dataRegistration = new byte[0x3A];
        byte[] joinRegistration = new byte[0x3A];
        await ReadExactlyAsync(data.GetStream(), dataRegistration, cancellation.Token).ConfigureAwait(false);
        await ReadExactlyAsync(join.GetStream(), joinRegistration, cancellation.Token).ConfigureAwait(false);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(dataRegistration.AsSpan(4, 2)) == options.ChatServerPort &&
               BinaryPrimitives.ReadUInt16LittleEndian(joinRegistration.AsSpan(4, 2)) == options.ChatServerPort,
            "host upstream registration did not use the native internal ChatServer port");
        Assert(dataRegistration[56] == 0xFD && dataRegistration[57] == 0xFF &&
               joinRegistration[56] == 0xFD && joinRegistration[57] == 0xFF,
            "host upstream registration trailer server code must be 0xFFFD little-endian");
        await data.GetStream().WriteAsync(
            ChatProtocol.BuildIpAuthorization(IPAddress.Loopback, "E2E-Test"), cancellation.Token).ConfigureAwait(false);
        await data.GetStream().WriteAsync(
            BuildRoomInvitationRequest(4999, "Nobody"), cancellation.Token).ConfigureAwait(false);
        // Report C8 N-03: the out-of-range A1 branch (room id >= 5000) answers nothing and
        // must print only GetRoomUserCount's own line - the native range branch returns 0,
        // so BCB0's `if (v2 < 0)` never prints "Max Invitation req".
        await data.GetStream().WriteAsync(
            BuildRoomInvitationRequest(5000, "Nobody"), cancellation.Token).ConfigureAwait(false);

        // Empty-name A0 is still a two-response exchange, including native initialized values.
        await join.GetStream().WriteAsync(BuildRoomCreationRequest("", "Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] emptyA = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] emptyB = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(emptyA.Length == 45 && emptyB.Length == 45 && emptyA[4] == 1 && emptyB[4] == 1 &&
               BinaryPrimitives.ReadUInt32LittleEndian(emptyA.AsSpan(33, 4)) == 0 && emptyA[41] == 0 && emptyB[41] == 1,
            "empty-name request did not return both native A0 frames via EX");

        byte[] createRequest = BuildRoomCreationRequest("Alice", "Bob");
        await join.GetStream().WriteAsync(createRequest, cancellation.Token).ConfigureAwait(false);
        byte[] aliceResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(aliceResponse[2] == 0xE1 && aliceResponse[3] == 0xA0, "first wrapped auth response missing");
        Assert(bobResponse[2] == 0xE1 && bobResponse[3] == 0xA0, "second wrapped auth response missing");
        ushort roomId = BinaryPrimitives.ReadUInt16LittleEndian(aliceResponse.AsSpan(5, 2));
        uint aliceToken = BinaryPrimitives.ReadUInt32LittleEndian(aliceResponse.AsSpan(33, 4));
        uint bobToken = BinaryPrimitives.ReadUInt32LittleEndian(bobResponse.AsSpan(33, 4));

        using var alice = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        using var bob = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await alice.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildAuthenticationRequest(roomId, aliceToken)),
            cancellation.Token).ConfigureAwait(false);
        byte[] aliceList = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(aliceList[0] == 0xC2 && aliceList[3] == 0x02 && aliceList[6] == 1 &&
               BinaryPrimitives.ReadUInt16LittleEndian(aliceList.AsSpan(4, 2)) == 0,
            "first client member list is invalid");

        await bob.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
        await bob.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildAuthenticationRequest(roomId, bobToken)),
            cancellation.Token).ConfigureAwait(false);
        byte[] joined = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobList = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(joined[2] == 0x01 && joined[3] == 0 && joined[4] == 1,
            "member joined notification is invalid");
        Assert(bobList[0] == 0xC2 && bobList[3] == 0x02 && bobList[6] == 2 &&
               BinaryPrimitives.ReadUInt16LittleEndian(bobList.AsSpan(4, 2)) == 1,
            "second client member list is invalid");

        // Room-dimension status view (report #29): the join event writes status, so
        // rooms[] must now show who sits in slot 0/1.
        using (var statusJson = System.Text.Json.JsonDocument.Parse(
                   File.ReadAllText(Path.Combine(runtimeDirectory, "status.json"))))
        {
            System.Text.Json.JsonElement room = statusJson.RootElement.GetProperty("rooms")[0];
            Assert(room.GetProperty("slots")[0].GetString() == "Alice" &&
                   room.GetProperty("slots")[1].GetString() == "Bob",
                "status.json rooms[] does not expose the room membership view");
        }

        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "hello Bob")),
            cancellation.Token).ConfigureAwait(false);
        byte[] aliceChat = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobChat = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(aliceChat) == "hello Bob" && ReadChatText(bobChat) == "hello Bob",
            "chat broadcast did not reach both clients");

        await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
        string messageLogPath = Path.Combine(
            logDirectory, "MESSAGE_LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
        Assert(File.Exists(messageLogPath), "native MESSAGE_LOG daily file was not created");
        string messageLog;
        using (var logStream = new FileStream(
                   messageLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var logReader = new StreamReader(logStream, System.Text.Encoding.Latin1))
        {
            messageLog = await logReader.ReadToEndAsync().ConfigureAwait(false);
        }
        Assert(messageLog.Contains("=================== INIT =================== \r\n"),
            "MESSAGE_LOG INIT block is missing or lacks the native trailing space");
        Assert(messageLog.Contains(
                "[USER_LIST][0:Alice][1:Bob][2:][3:][4:][5:][6:][7:][8:][9:]\r\n"),
            "MESSAGE_LOG USER_LIST does not match the native 10-slot layout");
        Assert(messageLog.Contains("[Name:Alice][Room:0][MSG:hello Bob]\r\n"),
            "MESSAGE_LOG chat line is invalid");
        Assert(messageLog.Contains("=================== END =================== \r\n"),
            "MESSAGE_LOG END block is missing or lacks the native trailing space");
        Assert(messageLog.Split('\n').Where(line => line.Length > 0).All(line => line.Length > 9 &&
                line[2] == ':' && line[5] == ':'),
            "MESSAGE_LOG lines are not prefixed with a local HH:mm:ss timestamp");

        // Native log families (report #29 §4.3, 29/41 native lines were missing and
        // native-line greps could not hit this LOG): the create family from
        // sub_14000B980, its error-L1 empty-name branch, and the A1 invitation
        // failure family from sub_14000BCB0 - including the native's own
        // DSProtocol.cpp file/line debug arguments, reproduced verbatim.
        string familyLog;
        await using (var familyStream = new FileStream(
                   Path.Combine(logDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt"),
                   FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var familyReader = new StreamReader(familyStream))
        {
            familyLog = await familyReader.ReadToEndAsync(cancellation.Token).ConfigureAwait(false);
        }
        Assert(familyLog.Contains("[Create Room][Name:Alice][Friend:Bob][RoomIndex:0]") &&
               familyLog.Contains("[Create Room][Name:Alice][Friend:Bob][RoomIndex:0] Successfully [aAuthIndex:") &&
               familyLog.Contains("][bAuthIndex:"),
            "the native create-room log family is missing from the main LOG");
        Assert(familyLog.Contains("error-L1 : [  ][ Bob ] RoomCreate fail"),
            "the native error-L1 empty-name create line is missing");
        // Report C8 N-02: native GetRoomUserCount returns 0xFFFFFFFF (-1) for a room that
        // was never created, and only a negative feed prints BCB0's Max line - the old
        // rewrite printed an invented -2.
        Assert(familyLog.Contains("[DCRoomInvitationReq] Max Invitation req  [RoomUserCount:-1][RoomNumber:4999] "),
            "the native invitation-failure family is missing from the main LOG");
        // Report C8 N-03: a room id >= 5000 makes GetRoomUserCount return 0 (not a
        // negative code), so the native prints only its own branch line and NO Max line.
        Assert(familyLog.Contains("[RoomManager][GetRoomUserCount][RoomIndex:5000] room out of range.") &&
               !familyLog.Contains("Max Invitation req  [RoomUserCount:0]", StringComparison.Ordinal) &&
               !familyLog.Contains("Max Invitation req  [RoomUserCount:-2]", StringComparison.Ordinal),
            "the out-of-range invitation branch printed an invented Max Invitation line (N-03)");
        Assert(familyLog.Contains("[CSRoomUserStateSend][Name:Alice] State [Room:0][Type:0]") &&
               familyLog.Contains("[CSRoomUserStateSend][Name:Bob] State [Room:0][Type:0]"),
            "the native state-broadcast line is missing");
        Assert(familyLog.Contains("[Name:Alice] [ListName:Alice] [0] UserList ") &&
               familyLog.Contains("[Name:Bob] [ListName:Bob] [1] UserList "),
            "the native per-member UserList lines are missing");

        // Unknown chat head (0x63): the native dispatcher logs [PacketNormalUnk]
        // and keeps the session - disconnecting here was a divergence
        // (2026-09-28 forensics, ledger §六.1). Liveness proof: a chat message
        // sent right after must still round-trip.
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket([0xC1, 0x04, 0x63, 0x00]),
            cancellation.Token).ConfigureAwait(false);
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "still alive")),
            cancellation.Token).ConfigureAwait(false);
        byte[] aliveEcho = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(aliveEcho) == "still alive", "unknown head dropped the session (native keeps it)");
        byte[] alivePeer = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(alivePeer) == "still alive", "liveness chat did not reach the peer");

        // CHAT2-I-23: a declared chat length beyond the frame remainder is
        // forwarded byte-for-byte (native sub_14000A660.c:68-73 broadcasts the
        // received frame) and must not drop the sender; the previous
        // InvalidDataException closed the connection.
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket([0xC1, 0x08, 0x04, 0x00, 0x64, 0xAA, 0xBB, 0xCC]),
            cancellation.Token).ConfigureAwait(false);
        byte[] aliceOversized = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobOversized = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(aliceOversized.Length == 8 && aliceOversized[2] == 0x04 && aliceOversized[4] == 0x64 &&
               bobOversized.Length == 8 && bobOversized[4] == 0x64,
            "over-long declared length was not forwarded with the native layout");
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "after clamp")),
            cancellation.Token).ConfigureAwait(false);
        byte[] afterClamp = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(afterClamp) == "after clamp",
            "over-long declared length dropped the sender (CHAT2-I-23)");
        byte[] bobAfterClamp = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(bobAfterClamp) == "after clamp",
            "post-clamp chat did not reach the peer");

        // CHAT2-H-05: a C4-carried C2 chat frame (head at [3]) forwards with the
        // native unconditional a1[3] overwrite instead of throwing - the H-04 C4
        // authentication leg makes this reachable, and the old throw disconnected
        // the sender on their first C4 chat.
        byte[] c2Chat = new byte[9];
        c2Chat[0] = 0xC2;
        c2Chat[1] = 0;
        c2Chat[2] = 9;
        c2Chat[3] = 0x04;
        c2Chat[4] = 0x00;
        c2Chat[5] = 0x02;
        c2Chat[6] = 0x41;
        c2Chat[7] = 0x42;
        c2Chat[8] = 0x43;
        byte[] c4Chat = ChatDesx.WrapClientFrame(BuildClientWirePacket(c2Chat.ToArray()));
        await alice.GetStream().WriteAsync(c4Chat, cancellation.Token).ConfigureAwait(false);
        byte[] aliceLongChat = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobLongChat = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        // The unwrap reconstructs inner+1 zeroed byte (native pad geometry), so the
        // forwarded frame is 10 bytes with the trailing zero.
        // The unwrap reconstructs inner+1 pad-residue byte; the server-side
        // transport decrypt chain then turns that never-encrypted trailing byte
        // into deterministic junk - assert only the fields the native preserves.
        Assert(aliceLongChat.Length == 10 && aliceLongChat[0] == 0xC2 && aliceLongChat[3] == 0 &&
               aliceLongChat[4] == 0x00 && aliceLongChat[5] == 0x02 && aliceLongChat[6] == 0x41 &&
               aliceLongChat[7] == 0x42 && aliceLongChat[8] == 0x43 &&
               bobLongChat.Length == 10 && bobLongChat[3] == 0 && bobLongChat[6] == 0x41,
            "C4-carried chat frame was not forwarded with the native unconditional [3] overwrite (CHAT2-H-05)");
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "after c4 chat")),
            cancellation.Token).ConfigureAwait(false);
        byte[] afterLongChat = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(afterLongChat) == "after c4 chat",
            "C4-shaped chat frame dropped the sender (CHAT2-H-05)");
        byte[] bobAfterLongChat = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(bobAfterLongChat) == "after c4 chat",
            "post-H05 liveness chat did not reach the peer");

        // C3 ingress: XOR32 first, then the native DESX wrapper. The native
        // receive path reconstructs a C1 frame one byte longer than the inner
        // packet (it keeps one padding byte), so size 14 for an 8-byte message.
        byte[] c3Chat = ChatDesx.WrapClientFrame(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "hello C3")));
        await alice.GetStream().WriteAsync(c3Chat, cancellation.Token).ConfigureAwait(false);
        byte[] aliceC3 = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobC3 = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(aliceC3[0] == 0xC1 && aliceC3[1] == 14 && ReadChatText(aliceC3) == "hello C3",
            "C3 chat echo was not decoded through DESX");
        Assert(ReadChatText(bobC3) == "hello C3", "C3 chat delivery did not reach the peer");

        // 4-byte message => plaintext length 8 => native pad count 0; the
        // reconstructed frame keeps one extra (zeroed) byte.
        byte[] c3ZeroPad = ChatDesx.WrapClientFrame(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "pad0")));
        await alice.GetStream().WriteAsync(c3ZeroPad, cancellation.Token).ConfigureAwait(false);
        byte[] alicePad = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobPad = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(alicePad[0] == 0xC1 && alicePad[1] == 10 &&
               ReadChatText(alicePad) == "pad0" && ReadChatText(bobPad) == "pad0",
            "C3 zero-padding chat was not reconstructed natively");

        // Native A660 broadcasts and logs empty messages too; the rewrite must
        // not drop them via an early return.
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, string.Empty)),
            cancellation.Token).ConfigureAwait(false);
        byte[] aliceEmpty = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobEmpty = await ReadFrameBytesAsync(bob.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(aliceEmpty.Length == 5 && aliceEmpty[2] == 0x04 && aliceEmpty[4] == 0 &&
               bobEmpty.Length == 5 && ReadChatText(aliceEmpty).Length == 0,
            "empty chat message was not broadcast with the native layout");

        bob.Dispose();
        await Task.Delay(100, cancellation.Token).ConfigureAwait(false);

        byte[] wakeBob = ChatProtocol.BuildChatMessage(0, "wake Bob");
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(wakeBob.ToArray()), cancellation.Token).ConfigureAwait(false);
        byte[] reinvite = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(reinvite.Length == 0x79 && reinvite[2] == 0xE1 && reinvite[3] == 0xA2,
            "wrapped A2 reinvitation packet missing");
        await using (var tailStream = new FileStream(
                   Path.Combine(logDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt"),
                   FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var tailReader = new StreamReader(tailStream))
        {
            string tailLog = await tailReader.ReadToEndAsync(cancellation.Token).ConfigureAwait(false);
            Assert(tailLog.Contains("[:FriendName:Bob][AuthIndex:") && tailLog.Contains("] issue a ticket #4"),
                "the native reinvite ticket line (#4, slot 1) is missing");
        }
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(reinvite.AsSpan(5, 2)) == roomId &&
               ChatProtocol.ReadFixedString(reinvite.AsSpan(7, 10)) == "Bob",
            "A2 reinvitation room or name is invalid");
        uint bobReinviteToken = BinaryPrimitives.ReadUInt32LittleEndian(reinvite.AsSpan(17, 4));
        Assert((bobReinviteToken & 0xFFFF) == (bobToken & 0xFFFF),
            "released global authentication slot was not reused for reinvitation");

        byte[] aliceWake = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(aliceWake) == "wake Bob", "single connected member did not receive its broadcast");

        using var bobRejoined = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await bobRejoined.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
        await bobRejoined.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildAuthenticationRequest(roomId, bobReinviteToken)),
            cancellation.Token).ConfigureAwait(false);
        byte[] bobRejoinedUpdate = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobRejoinedList = await ReadFrameBytesAsync(bobRejoined.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] bobPendingChat = await ReadFrameBytesAsync(bobRejoined.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(bobRejoinedUpdate[2] == 0x01 && bobRejoinedUpdate[3] == 0 && bobRejoinedUpdate[4] == 1,
            "reinvited member join notification is invalid");
        Assert(bobRejoinedList[0] == 0xC2 && bobRejoinedList[3] == 0x02 && bobRejoinedList[6] == 2 &&
               BinaryPrimitives.ReadUInt16LittleEndian(bobRejoinedList.AsSpan(4, 2)) == 2,
            "reinvited member list is invalid");
        Assert(ReadChatText(bobPendingChat) == "wake Bob" &&
               bobPendingChat.AsSpan(5).SequenceEqual(wakeBob.AsSpan(5)),
            "pending message was not delivered with its original encrypted bytes");

        // Native AC20 keeps the socket open after a rejected ticket, and A660
        // silently ignores chats from unauthenticated clients. Prove both by
        // retrying the correct ticket on the SAME connection after failures.
        byte[] carolCreation = BuildRoomCreationRequest("Carol", "Dave");
        await data.GetStream().WriteAsync(carolCreation, cancellation.Token).ConfigureAwait(false);
        byte[] carolResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] daveResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(carolResponse[2] == 0xE1 && carolResponse[3] == 0xA0 &&
               daveResponse[2] == 0xE1 && daveResponse[3] == 0xA0,
            "Carol room authentication responses are missing");
        ushort carolRoom = BinaryPrimitives.ReadUInt16LittleEndian(carolResponse.AsSpan(5, 2));
        uint carolToken = BinaryPrimitives.ReadUInt32LittleEndian(carolResponse.AsSpan(33, 4));
        using (var retry = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true })
        {
            await retry.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            await retry.GetStream().WriteAsync(
                BuildClientWirePacket(ChatProtocol.BuildAuthenticationRequest(carolRoom, carolToken ^ 0xFFFF)),
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            await retry.GetStream().WriteAsync(
                BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "pre-auth")),
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            await retry.GetStream().WriteAsync(
                BuildClientWirePacket(ChatProtocol.BuildAuthenticationRequest(carolRoom, carolToken)),
                cancellation.Token).ConfigureAwait(false);
            byte[] carolList = await ReadFrameBytesAsync(retry.GetStream(), cancellation.Token).ConfigureAwait(false);
            Assert(carolList[0] == 0xC2 && carolList[3] == 0x02 && carolList[6] == 1,
                "rejected auth or pre-auth chat closed the native-compatible session");
        }

        // A second 0x00 on an established session is rejected (hardening): the old
        // room membership must not leak into another room's member list, and the
        // session must stay in its original room.
        byte[] erinCreation = BuildRoomCreationRequest("Erin", "Frank");
        await data.GetStream().WriteAsync(erinCreation, cancellation.Token).ConfigureAwait(false);
        byte[] erinResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] frankResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(erinResponse[2] == 0xE1 && erinResponse[3] == 0xA0 &&
               frankResponse[2] == 0xE1 && frankResponse[3] == 0xA0,
            "Erin room authentication responses are missing");
        ushort erinRoom = BinaryPrimitives.ReadUInt16LittleEndian(erinResponse.AsSpan(5, 2));
        uint frankToken = BinaryPrimitives.ReadUInt32LittleEndian(frankResponse.AsSpan(33, 4));
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildAuthenticationRequest(erinRoom, frankToken)),
            cancellation.Token).ConfigureAwait(false);
        await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
        await alice.GetStream().WriteAsync(
            BuildClientWirePacket(ChatProtocol.BuildChatMessage(0, "still room zero")),
            cancellation.Token).ConfigureAwait(false);
        byte[] aliceStillRoom = await ReadFrameBytesAsync(alice.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(aliceStillRoom) == "still room zero",
            "second authentication delivered a member list or re-slotted the established session");
        byte[] bobStillRoom = await ReadFrameBytesAsync(bobRejoined.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(ReadChatText(bobStillRoom) == "still room zero",
            "second authentication detached the session from its original room");

        // CHAT2-H-04: a C4 frame reconstructs a C2 (native sub_140014870.c:119-121)
        // and the join handler reads +4/+6 absolutely, so authentication through
        // the long-header leg must produce a member list.
        byte[] graceCreation = BuildRoomCreationRequest("Grace", "Heidi");
        await data.GetStream().WriteAsync(graceCreation, cancellation.Token).ConfigureAwait(false);
        byte[] graceResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        byte[] heidiResponse = await ReadFrameBytesAsync(data.GetStream(), cancellation.Token).ConfigureAwait(false);
        Assert(graceResponse[2] == 0xE1 && graceResponse[3] == 0xA0 &&
               heidiResponse[2] == 0xE1 && heidiResponse[3] == 0xA0,
            "Grace room authentication responses are missing");
        ushort graceRoom = BinaryPrimitives.ReadUInt16LittleEndian(graceResponse.AsSpan(5, 2));
        uint graceToken = BinaryPrimitives.ReadUInt32LittleEndian(graceResponse.AsSpan(33, 4));
        using (var c4Client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true })
        {
            await c4Client.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            await c4Client.GetStream().WriteAsync(
                ChatDesx.WrapClientFrame(BuildClientWirePacket(BuildLongAuthenticationRequest(graceRoom, graceToken))),
                cancellation.Token).ConfigureAwait(false);
            byte[] graceList = await ReadFrameBytesAsync(c4Client.GetStream(), cancellation.Token).ConfigureAwait(false);
            Assert(graceList[0] == 0xC2 && graceList[3] == 0x02 && graceList[6] == 1,
                "C4 (reconstructed C2) authentication leg produced no member list");
        }

        var hostAccess = (IpAccessManager)typeof(ChatServerHost)
            .GetField("_ipAccess", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(host)!;
        using (var shortFrame = new TcpClient(AddressFamily.InterNetwork))
        {
            await shortFrame.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            await shortFrame.GetStream().WriteAsync(new byte[] { 0xC1, 0x02, 0x00 }, cancellation.Token)
                .ConfigureAwait(false);
            await Task.Delay(150, cancellation.Token).ConfigureAwait(false);
            Assert(!shortFrame.Client.Poll(0, SelectMode.SelectRead) || shortFrame.Client.Available > 0,
                "a size below the native minimum dropped the connection instead of waiting");
        }

        using (var oversized = new TcpClient(AddressFamily.InterNetwork))
        {
            await oversized.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            await oversized.GetStream().WriteAsync(new byte[] { 0xC2, 0x24, 1 }, cancellation.Token).ConfigureAwait(false);
            byte[] eof = new byte[1];
            Assert(await oversized.GetStream().ReadAsync(eof, cancellation.Token).ConfigureAwait(false) == 0,
                "oversized input did not close connection");
            Assert(hostAccess.IsAllowed(IPAddress.Loopback), "size error revoked shared IP");
        }
        await bobRejoined.GetStream().WriteAsync(new byte[] { 0x99, 3, 0 }, cancellation.Token).ConfigureAwait(false);
        byte[] authenticatedEof = new byte[1];
        Assert(await bobRejoined.GetStream().ReadAsync(authenticatedEof, cancellation.Token).ConfigureAwait(false) == 0,
            "authenticated invalid header did not close socket");
        Assert(hostAccess.IsAllowed(IPAddress.Loopback), "authenticated header error revoked shared IP");

        using (var violator = new TcpClient(AddressFamily.InterNetwork))
        {
            await violator.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            await violator.GetStream().WriteAsync(new byte[] { 0x99, 0x03, 0x00 }, cancellation.Token)
                .ConfigureAwait(false);
        }

        await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
        using (var rejected = new TcpClient(AddressFamily.InterNetwork))
        {
            await rejected.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
            byte[] probe = new byte[1];
            int received = await rejected.GetStream().ReadAsync(probe, cancellation.Token).ConfigureAwait(false);
            Assert(received == 0, "revoked IP was able to keep a new connection");
        }

        // Native 0x50 authorization packets cannot restore a permanently
        // revoked address; manual allow is tested by the access-manager regression.
        await data.GetStream().WriteAsync(
            ChatProtocol.BuildIpAuthorization(IPAddress.Loopback, "Reallow"), cancellation.Token)
            .ConfigureAwait(false);
        await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
        using (var stillRejected = new TcpClient(AddressFamily.InterNetwork))
        {
            await stillRejected.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token)
                .ConfigureAwait(false);
            byte[] probe = new byte[1];
            int received = await stillRejected.GetStream().ReadAsync(probe, cancellation.Token)
                .ConfigureAwait(false);
            Assert(received == 0, "revoked IP was re-allowed by a later 0x50 packet");
        }

        alice.Dispose();
        bobRejoined.Dispose();
        cancellation.Cancel();
        dataListener.Stop();
        joinListener.Stop();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        // CHAT2-H-12 / L-09 / F-06: operators grep the native wording, so the oversize and
        // short-size probes above and the members that joined and left must leave those
        // exact lines behind, and the first-packet hex must not sit in the main LOG.
        string mainLogPath = Directory.GetFiles(Path.Combine(logDirectory, "LOG"))[0];
        log.Dispose();
        string mainLog = File.ReadAllText(mainLogPath);
        Assert(mainLog.Contains("[SocketManager] [2] Protocol size error (Index: ", StringComparison.Ordinal) &&
               mainLog.Contains("[SocketManager] [1] Protocol size error (Index: ", StringComparison.Ordinal),
            "size rejections did not emit the native [1]/[2] lines");
        Assert(mainLog.Contains("] DelClient (127.0.0.1)", StringComparison.Ordinal),
            "DelClient lost the native remote-address field");
        Assert(mainLog.Contains("[PacketNormalUnk][Head:63]", StringComparison.Ordinal) &&
               mainLog.Contains("[PacketInfo][0:C1][1:4][2:63]", StringComparison.Ordinal),
            "the native unknown-head pair (bare marker + indexed hex dump) is missing");
        Assert(mainLog.Contains("] DelAccountInfo [AuthIndex:", StringComparison.Ordinal),
            "authenticated departure did not emit the native account line");
        Assert(!mainLog.Contains("[Diag]", StringComparison.Ordinal),
            "first-packet hex leaked into the always-on main LOG");
        // CHAT2-C7-08: the rewrite-only re-auth rejection used to borrow the native
        // "[CSRoomJoinUser][Error]" prefix for content the native never logs, and the
        // reinvite success path duplicated the native issue-a-ticket line.
        Assert(mainLog.Contains("[Join][Error] session already authenticated", StringComparison.Ordinal) &&
               !mainLog.Contains("[CSRoomJoinUser][Error] session already authenticated", StringComparison.Ordinal),
            "the rewrite-only re-auth line still borrows the native CSRoomJoinUser prefix");
        Assert(!mainLog.Contains("[Reinvite] room=", StringComparison.Ordinal),
            "the duplicate reinvite success line is still written to the main LOG");
    }

    private static byte[] BuildRoomCreationRequest(string clientName, string friendName)
    {
        byte[] packet = new byte[32];
        packet[0] = 0xC1;
        packet[1] = 32;
        packet[2] = 0xA0;
        WriteTestName(packet.AsSpan(3, 10), clientName);
        WriteTestName(packet.AsSpan(13, 10), friendName);
        packet[23] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(24, 2), 0x120);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(28, 2), 0x121);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(30, 2), 1);
        return packet;
    }

    private static byte[] BuildClientWirePacket(byte[] packet)
    {
        ChatProtocol.EncryptClientTransport(packet);
        return packet;
    }

    /// <summary>
    /// The native join handler reads room id at +4 and token at +6 regardless
    /// of the C1/C2 header, so the C4 leg uses the long layout (CHAT2-H-04).
    /// </summary>
    private static byte[] BuildLongAuthenticationRequest(ushort roomId, uint token)
    {
        byte[] packet = new byte[16];
        packet[0] = 0xC2;
        packet[1] = 0;
        packet[2] = 16;
        packet[3] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), roomId);
        WriteTestName(packet.AsSpan(6, 10), token.ToString());
        ChatProtocol.Xor3(packet.AsSpan(6, 10));
        return packet;
    }

    private static byte[] BuildRoomInvitationRequest(ushort roomId, string name)
    {
        byte[] packet = new byte[21];
        packet[0] = 0xC1;
        packet[1] = 21;
        packet[2] = 0xA1;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), roomId);
        WriteTestName(packet.AsSpan(6, 10), name);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(16, 2), 0x130);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(18, 2), 1);
        packet[20] = 0x57;
        return packet;
    }

    private static void WriteTestName(Span<byte> destination, string name)
    {
        destination.Clear();
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(name);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    private static string ReadChatText(byte[] packet)
    {
        var decoder = new MuPacketStreamDecoder();
        decoder.Append(packet);
        Assert(decoder.TryRead(out MuPacketFrame? frame) && frame is not null, "broadcast frame did not decode");
        return ChatProtocol.ReadChatMessage(frame!);
    }

    private static async Task<byte[]> ReadFrameBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] firstTwo = new byte[2];
        await ReadExactlyAsync(stream, firstTwo, cancellationToken).ConfigureAwait(false);
        int size;
        int prefixLength;
        byte[] prefix;
        if (firstTwo[0] is 0xC1 or 0xC3)
        {
            size = firstTwo[1];
            prefixLength = 2;
            prefix = firstTwo;
        }
        else if (firstTwo[0] is 0xC2 or 0xC4)
        {
            byte[] third = new byte[1];
            await ReadExactlyAsync(stream, third, cancellationToken).ConfigureAwait(false);
            size = (firstTwo[1] << 8) | third[0];
            prefixLength = 3;
            prefix = [firstTwo[0], firstTwo[1], third[0]];
        }
        else
        {
            throw new InvalidDataException($"Unexpected test frame header 0x{firstTwo[0]:X2}.");
        }

        byte[] packet = new byte[size];
        prefix.CopyTo(packet, 0);
        await ReadExactlyAsync(stream, packet.AsMemory(prefixLength), cancellationToken).ConfigureAwait(false);
        return packet;
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> target, CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < target.Length)
        {
            int count = await stream.ReadAsync(target[offset..], cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                throw new EndOfStreamException();
            }

            offset += count;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Integration test failed: " + message);
        }
    }
}
