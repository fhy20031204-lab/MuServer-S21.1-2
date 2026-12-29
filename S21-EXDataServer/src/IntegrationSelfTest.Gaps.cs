using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;

namespace MuServer.EXDataServer;

internal static partial class IntegrationSelfTest
{
    // Seed recovered in-memory structures; requests and responses still cross real TCP sockets.
    private static T State<T>(EXDataServerHost host, string name) =>
        (T)typeof(EXDataServerHost).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;

    public static async Task RunGapRegressionAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cancellation.Token;
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.Gaps", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var repository = new TestRepository();
        await using var host = new EXDataServerHost(new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false }, log, repository);
        Task running = host.RunAsync(ct);
        using var first = new TcpClient();
        using var second = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        NetworkStream a = first.GetStream();
        await a.WriteAsync(BuildRegistration(1, 55901, "Gap-A", 23), ct);
        await ReadFrameAsync(a, ct);
        await second.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        NetworkStream b = second.GetStream();
        await b.WriteAsync(BuildRegistration(2, 55902, "Gap-B", 30), ct);
        await ReadFrameAsync(b, ct);

        var parties = State<PartyTable>(host, "_parties");
        var members = State<ConcurrentDictionary<string, OnlineMember>>(host, "_members");
        var shops = State<ShopCache>(host, "_shopCache");
        var waiting = State<WaitMatchingTable>(host, "_waitMatching");
        members["Alice"] = new("Alice", 101, 0, 23) { Guid = 7001 };
        members["Bob"] = new("Bob", 102, 1, 30) { Guid = 7002 };
        PartyNode party = parties.CreateOrGet("Alice");
        party.MemberCount = 2;
        party.Slots[0].ConnSlot = 0; party.Slots[0].State = 101; party.Slots[0].LocalIndex = 23;
        party.Slots[0].UserNumber = 400;
        party.Slots[1].Occupied = party.Slots[1].Connected = 1;
        party.Slots[1].Name = "Bob"; party.Slots[1].ConnSlot = 1; party.Slots[1].State = 102;
        party.Slots[1].LocalIndex = 30; party.Slots[1].UserNumber = 300;

        // D-9: requester's GS receives verdict 2, the target GS remains quiet.
        await a.WriteAsync(BuildPartyHandover(101, "Alice", 0, 1), ct);
        byte[] handover = await ReadFrameAsync(a, ct);
        Assert(handover[4] == 2 && ReadU16(handover, 6) == 101 && ReadU16(handover, 12) == 30, "D-9 cross-server answer routes back to requester");
        await AssertQuietAsync(second.Client, "D-9 no answer to target GS", ct);

        // D-5 / D-14: snapshot names start at 4; sync pairs on [4] and fans out per member.
        byte[] snapshotRequest = GapC1(18, 0xA4, 0x11);
        ExProtocol.WriteFixedString(snapshotRequest.AsSpan(4, 10), "Alice");
        await a.WriteAsync(snapshotRequest, ct);
        Assert((await ReadFrameAsync(a, ct)).Length == 216 && (await ReadFrameAsync(b, ct)).Length == 216, "D-14 snapshot request name@4");
        byte[] sync = GapC1(144, 0xA4, 0x12);
        BinaryPrimitives.WriteInt32LittleEndian(sync.AsSpan(4, 4), party.Serial);
        sync[12] = 0x91; sync[139] = 0xA7;
        await a.WriteAsync(sync, ct);
        byte[] syncA = await ReadFrameAsync(a, ct), syncB = await ReadFrameAsync(b, ct);
        Assert(ReadU32(syncA, 4) == 101 && ReadU32(syncB, 4) == 102, "D-5 sync routes by each member number");
        Assert(syncA[16] == 0x91 && syncA[143] == 0xA7, "D-5 sync payload moves right four bytes");

        // D-20: helper synchronization stamps member slots, leaving leader untouched.
        byte[] helper = GapC1(68, 0xBF, 1);
        ExProtocol.WriteFixedString(helper.AsSpan(8, 10), "Alice");
        await a.WriteAsync(helper, ct);
        await ReadFrameAsync(a, ct);
        Assert(party.Slots[0].Handover == 0 && party.Slots[1].Handover == 1, "D-20 helper excludes leader slot");

        // D-17: 0x17/00 for a NON-leader member stamps slot+37 from frame[17] and rebroadcasts;
        // the leader itself never reaches this branch, so asking for Alice stays silent.
        byte[] state = GapC1(20, 0x17, 0x00);
        ExProtocol.WriteFixedString(state.AsSpan(6, 10), "Bob");
        state[17] = 1;
        await a.WriteAsync(state, ct);
        Assert((await ReadFrameAsync(a, ct)).Length == 216 && (await ReadFrameAsync(b, ct)).Length == 216, "D-17 0x17/00 rebroadcasts to both members");
        Assert(party.Slots[1].Handover == 1, "D-17 0x17/00 stamps the member slot");
        ExProtocol.WriteFixedString(state.AsSpan(6, 10), "Alice");
        await a.WriteAsync(state, ct);
        await AssertQuietAsync(second.Client, "D-17 0x17/00 for the leader stays silent", ct);
        await AssertQuietAsync(first.Client, "D-17 0x17/00 leader path sends nothing to the sender either", ct);

        // D-8 / D-11: a single-player offline event rebroadcasts and clears wait state.
        await a.WriteAsync(BuildNameRegistration(101, "acct01", 77, "Alice"), ct);
        waiting.Upsert(new() { LeaderName = "Alice", Title = "stale" });
        await a.WriteAsync(BuildPlayerOffline(101, "Alice", 0), ct);
        byte[] offlineSnapshot = await ReadFrameAsync(b, ct);
        Assert(offlineSnapshot.Length == 216 && ReadU32(offlineSnapshot, 8) == 1, "D-8 offline sends updated party snapshot");
        // The 216B snapshot leaves the host before the SQL delete + cache erase of step 4, so the
        // assertion polls instead of racing the handler's continuation.
        Assert(
            await WaitUntilAsync(() => waiting.Find("Alice") is null, ct),
            "D-11 offline erases wait cache");

        // D-6: modifying a nonexistent row must not create one; fresh slots use FF.
        byte[] registration = BuildShopRegister("acct01", "Alice", 9001, 9101);
        registration[72] = 1;
        await a.WriteAsync(registration, ct);
        Assert((await ReadFrameAsync(a, ct))[26] == 2 && repository.InsertShopRowCalls == 0, "D-6 missing modify returns 2 without INSERT");
        registration[72] = 0;
        await a.WriteAsync(registration, ct);
        byte[] registered = await ReadFrameAsync(a, ct);
        Assert(registered.AsSpan(212, 4).ToArray().All(x => x == 0xFF), "D-6 answer tail is -1");
        Assert(repository.LastShopItems!.AsSpan(144).ToArray().All(x => x == 0xFF), "D-6 uninitialized DB slots are FF");

        // D-13: verdict 33 must not issue UPDATE.
        int updates = repository.UpdateShopProfileCalls;
        await a.WriteAsync(BuildShopProfile("acct02", "Missing", "shop", 1, 0), ct);
        Assert((await ReadFrameAsync(a, ct))[38] == 33 && repository.UpdateShopProfileCalls == updates, "D-13 verdict 33 skips profile UPDATE");

        // D-4: branch 0 broadcasts exactly 68 bytes even when no shop block is populated.
        ShopNode shop = shops.GetOrAdd("Alice", "acct01", 0);
        await a.WriteAsync(BuildShopProfile("acct01", "Alice", "shop", 0, 0), ct);
        Assert((await ReadFrameAsync(a, ct)).Length == 40, "shop profile answer precedes broadcast");
        byte[] emptyA = await ReadFrameAsync(a, ct), emptyB = await ReadFrameAsync(b, ct);
        Assert(emptyA.Length == 68 && emptyB.Length == 68 && emptyA[5] == 0 && ReadU32(emptyA, 64) == 0, "D-4 empty branch broadcasts header to both servers");
        await a.WriteAsync(BuildShopProfile("acct01", "Alice", "Open title", 1, 3), ct);
        Assert((await ReadFrameAsync(a, ct))[38] == 32, "native profile branch 1 rebuilds a persisted shelf");
        byte[] openA = await ReadFrameAsync(a, ct), openB = await ReadFrameAsync(b, ct);
        Assert(shop.Status == 1 && shop.PayType == 3 && openA[62] == 1 && openB[63] == 3
            && ExProtocol.ReadFixedString(openA.AsSpan(17, 45)) == "Open title",
            "production shop open sets active state and broadcasts title/pay type at native GS offsets");

        // M-3: still run the index-pair SELECT, even for an empty account. The result
        // depends on row/slot/IsModify, not a pre-SQL account-name shortcut.
        int insertsBefore = repository.InsertShopRowCalls;
        byte[] badSlot = BuildShopRegister("acct01", "Alice", 9001, 9101);
        badSlot[72] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(badSlot.AsSpan(76, 4), 999);
        await a.WriteAsync(badSlot, ct);
        byte[] badSlotAnswer = await ReadFrameAsync(a, ct);
        Assert(badSlotAnswer.Length == 216 && badSlotAnswer[26] == 0, "N-7 out-of-range slot still answers 216 bytes verdict 0");
        Assert(repository.InsertShopRowCalls == insertsBefore, "N-7 out-of-range slot skips the INSERT");
        byte[] noAccount = BuildShopRegister(string.Empty, "Alice", 9001, 9101);
        noAccount[72] = 0;
        await a.WriteAsync(noAccount, ct);
        byte[] noAccountAnswer = await ReadFrameAsync(a, ct);
        Assert(noAccountAnswer.Length == 216 && noAccountAnswer[26] == ShopVerdicts.SlotInUse,
            "M-3 empty account reaches index-keyed row and reports occupied slot");
        repository.ForceNoShopRow = true;
        noAccount[72] = 1;
        await a.WriteAsync(noAccount, ct);
        Assert((await ReadFrameAsync(a, ct))[26] == 2,
            "M-3 empty account with missing row and IsModify=1 returns native verdict 2");
        repository.ForceNoShopRow = false;

        // N-10: the 0x7C/01 clear keeps the three padding bytes at +129..+131 (1AC90:329-340 has
        // no store there), keeps the display dword at -1 and zeroes only the prices.
        var clearedRow = new byte[ShopNode.DbItemsSize];
        for (int i = 0; i < ShopNode.SlotCount; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(clearedRow.AsSpan(i * ShopNode.DbSlotSize, 4), i == 0 ? 5u : ShopNode.EmptyDisplaySlot);
            clearedRow.AsSpan(i * ShopNode.DbSlotSize + 4, 125).Fill(0xFF);
        }

        clearedRow[129] = 0xAA;
        clearedRow[130] = 0xBB;
        clearedRow[131] = 0xCC;
        repository.SeedShopRow("acct09", "Cleared", clearedRow);
        byte[] delete = GapC1(44, 0x7C, 1);
        ExProtocol.WriteFixedString(delete.AsSpan(5, 11), "acct09");
        ExProtocol.WriteFixedString(delete.AsSpan(24, 12), "Cleared");
        await a.WriteAsync(delete, ct);
        byte[] deleteAnswer = await ReadFrameAsync(a, ct);
        Assert(deleteAnswer.Length == 48 && deleteAnswer[44] == 0, "N-10 delete answers 48 bytes verdict 0");
        byte[] stored = repository.LastShopItems!;
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(stored.AsSpan(0, 4)) == ShopNode.EmptyDisplaySlot, "N-10 cleared display dword is -1");
        Assert(stored.AsSpan(4, 125).ToArray().All(static x => x == 0xFF), "N-10 cleared item area is FF");
        Assert(stored[129] == 0xAA && stored[130] == 0xBB && stored[131] == 0xCC, "N-10 [129..131] keeps the stored bytes");
        Assert(stored.AsSpan(132, 12).ToArray().All(static x => x == 0), "N-10 prices zeroed");

        // N-6: the 0xA4/03 detail is SQL-driven again (WZ_GetPartyMatchingWaitList had zero
        // call points); UsePassWord/GensType land at [24]/[25] and JoinType at [67] (N-2).
        byte[] detailRequest = GapC1(20, 0xA4, 3);
        ExProtocol.WriteFixedString(detailRequest.AsSpan(8, 11), "Leader1");
        BinaryPrimitives.WriteUInt16LittleEndian(detailRequest.AsSpan(16, 2), 0x0321);
        await a.WriteAsync(detailRequest, ct);
        byte[] detailAnswer = await ReadFrameAsync(a, ct);
        Assert(detailAnswer.Length == 68 && detailAnswer[2] == 0xA4 && detailAnswer[3] == 3, "N-6 0xA4/03 answers 68 bytes");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(detailAnswer.AsSpan(8, 4)) == 0, "N-6 0xA4/03 result 0 = wait-list row found");
        Assert(ExProtocol.ReadFixedString(detailAnswer.AsSpan(13, 10)) == "Leader1", "N-6 0xA4/03 leader name comes from the wait row");
        Assert(detailAnswer[12] == 0xFF, "N-6 0xA4/03 leader state 0xFF while the node is offline");
        Assert(detailAnswer[24] == 1 && detailAnswer[25] == 3, "N-6 0xA4/03 UsePassWord@24 / GensType@25 (native order)");
        Assert(ExProtocol.ReadFixedString(detailAnswer.AsSpan(26, 40)) == "Recruit", "N-6 0xA4/03 Title@26 from PassWordInfo");
        Assert(detailAnswer[67] == 2, "N-6 0xA4/03 JoinType@67 from the wait-list row");

        // N-3: the 0xA4/17 borrow leg builds the 0xA4/04 block from
        // WZ_GetPartyMatchingWaitListForLeader (never the in-memory slots) and routes both
        // borrowed frames to the LEADER's GameServer connection (12F40:104-109).
        members["Alice"] = new("Alice", 101, 0, 23) { Guid = 7001 };
        byte[] friendInfo = GapC1(44, 0xA4, 0x17);
        ExProtocol.WriteFixedString(friendInfo.AsSpan(4, 10), "Buddy");
        ExProtocol.WriteFixedString(friendInfo.AsSpan(15, 10), "Alice");
        BinaryPrimitives.WriteUInt32LittleEndian(friendInfo.AsSpan(28, 4), 0x0777);
        await b.WriteAsync(friendInfo, ct);
        byte[] borrowedWaitList = await ReadFrameAsync(a, ct);
        Assert(borrowedWaitList.Length == 220 && borrowedWaitList[3] == 0xA4 && borrowedWaitList[4] == 4,
            "N-3 borrow leg sends the 0xA4/04 wait list to the leader's GS");
        Assert(ReadU32(borrowedWaitList, 8) == 101, "N-3 borrowed 0xA4/04 echo is the leader's user number");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(borrowedWaitList.AsSpan(12, 4)) == 1, "N-3 borrowed 0xA4/04 row count from the procedure");
        Assert(ExProtocol.ReadFixedString(borrowedWaitList.AsSpan(20, 11)) == "Applicant", "N-3 borrowed 0xA4/04 name@+0");
        Assert(borrowedWaitList[20 + 11] == 3 && BinaryPrimitives.ReadInt32LittleEndian(borrowedWaitList.AsSpan(20 + 12, 4)) == 321,
            "N-3 borrowed 0xA4/04 Class@+11 / MemberLevel@+12");
        byte[] borrowedDetail = await ReadFrameAsync(b, ct);
        Assert(borrowedDetail.Length == 68 && borrowedDetail[2] == 0xA4 && borrowedDetail[3] == 3,
            "N-3 borrow leg sends the 0xA4/03 detail keyed on the member name");
        Assert(ReadU32(borrowedDetail, 4) == 0x0777, "N-3 borrowed 0xA4/03 echo is the request u32@28");
        Assert(repository.Statements.Any(static t => t.Contains("WZ_InsertWaitPartyMatching", StringComparison.Ordinal)),
            "N-3 borrow leg runs the wait-list INSERT");

        repository.MissingWaitRow = true;
        await a.WriteAsync(detailRequest, ct);
        await ReadFrameAsync(a, ct);
        var passwordQuery = repository.SqlCalls.Last(c => c.Sql.Contains("WZ_GetPartyMatchingPassWordInfo"));
        Assert((string)passwordQuery.Parameters.Single().Value == string.Empty,
            "M-4 no wait row queries empty leader, never falls back to requester");
        repository.MissingWaitRow = false;

        members["Alice"] = new("Alice", 101, -1, 23);
        int insertBeforeDisconnectedLeader = repository.SqlCalls.Count(c => c.Sql.Contains("WZ_InsertWaitPartyMatching"));
        await b.WriteAsync(friendInfo, ct);
        Assert((await ReadFrameAsync(b, ct)).Length == 68,
            "M-7 disconnected leader node still allows requester detail reply");
        Assert(repository.SqlCalls.Count(c => c.Sql.Contains("WZ_InsertWaitPartyMatching")) == insertBeforeDisconnectedLeader + 1,
            "M-7 negative leader connection does not skip wait INSERT");
        members["Alice"] = new("Alice", 101, 0, 23);

        byte[] relay = GapC1(44, 0xA4, 0x18);
        BinaryPrimitives.WriteInt32LittleEndian(relay.AsSpan(4), 9999);
        BinaryPrimitives.WriteInt32LittleEndian(relay.AsSpan(8), 1);
        ExProtocol.WriteFixedString(relay.AsSpan(12, 10), "Bob");
        await a.WriteAsync(relay, ct);
        byte[] forwardedRelay = await ReadFrameAsync(b, ct);
        Assert(ReadU32(forwardedRelay, 4) == 102 && ReadU32(forwardedRelay, 8) == 1,
            "E-6 EXDS rewrites target session and preserves request discriminator");

        // D-12 / D-21: block index 2 has display slot 5; reserve and retain display slot 5.
        // The D-8 offline event erased Alice's name record, so seed it again the way the 0x70
        // handler would on a reconnect (same account/number/ServerCode as the first insert).
        State<NameCache>(host, "_nameCache").Upsert(new NameCacheEntry("Alice", "acct01", 77, 101, 23, 0));
        shop.Status = 1; shop.PayType = 3;
        // EX30-02: the funds check above the reserve is now followed by a real conditional
        // debit, so the Goblin wallet needs a row for the funded second buy to forward.
        repository.SeedWallet("buyer", 5000, 4000, 3000);
        BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(0, 4), 5);
        BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(132, 4), 4000);
        byte[] buy = GapC1(96, 0x7C, 4);
        ExProtocol.WriteFixedString(buy.AsSpan(5, 11), "buyer");
        ExProtocol.WriteFixedString(buy.AsSpan(48, 11), "Alice");
        BinaryPrimitives.WriteInt32LittleEndian(buy.AsSpan(60, 4), 2);
        await b.WriteAsync(buy, ct);
        Assert((await ReadFrameAsync(b, ct))[28] == 15, "D-12 paytype3 checks Goblin funds");
        BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(132, 4), 100);
        await b.WriteAsync(buy, ct);
        Assert((await ReadFrameAsync(a, ct)).Length == 120 && shop.SlotInUse[5] && !shop.SlotInUse[2], "D-12 reserves display index and sends owner order");
        await b.WriteAsync(buy, ct);
        Assert((await ReadFrameAsync(b, ct))[28] == 4, "D-12 occupied slot returns verdict4");
        byte[] settle = GapC1(96, 0x7C, 5);
        ExProtocol.WriteFixedString(settle.AsSpan(5, 11), "buyer");
        ExProtocol.WriteFixedString(settle.AsSpan(16, 11), "Bob");
        ExProtocol.WriteFixedString(settle.AsSpan(67, 11), "Alice");
        BinaryPrimitives.WriteInt32LittleEndian(settle.AsSpan(84, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(settle.AsSpan(88, 4), 2);
        // Group25 item 6344, one jewel record, plus group6/KindA106 wing 6324.
        PutItem(shop.Blocks[2], 0, 6344);
        shop.Blocks[2].AsSpan(144, 450).Fill(0xFF);
        shop.Blocks[2].AsSpan(144, 18).Clear(); shop.Blocks[2][145] = 7;
        PutItem(shop.Blocks[2], 1, 6324);
        await a.WriteAsync(settle, ct);
        Assert((await ReadFrameAsync(b, ct)).Length == 72 && (await ReadFrameAsync(b, ct)).Length == 72, "D-18 item deliveries produce two Gremory pushes");
        Assert((await ReadFrameAsync(b, ct)).Length == 864 && shop.SlotInUse[5], "D-21 settlement retains reservation");
        Assert(repository.JewelWrites == 1 && repository.WingWrites == 1, "D-18 classification reaches jewel and wing persistence");

        // D-7 / D-19: rejected mail never writes SQL; read failure is silent and leaves socket alive.
        members["Alice"] = new("Alice", 101, 0, 23) { Guid = 7001 };
        int writes = repository.WriteMailCalls;
        await SendTunnelAsync(a, BuildMailSendInner(101, "Alice", "Bob", "oversize", new string('x', 1001)), ct);
        byte[] rejectedMail = Unwrap(await ReadFrameAsync(a, ct));
        Assert(rejectedMail.Length == 24 && repository.WriteMailCalls == writes, "D-7 oversized mail skips repository");
        repository.FailMailRead = true;
        await SendTunnelAsync(b, BuildMailIndexInner(0x72, 102, "Bob", 77), ct);
        await AssertQuietAsync(second.Client, "D-19 DB failure emits no empty mail", ct);
        await b.WriteAsync(BuildRegistration(2, 55902, "Gap-B", 30), ct);
        Assert((await ReadFrameAsync(b, ct)).Length == 4, "D-16 SQL read failure keeps connection alive");

        // D-17: the other half of the 0x71 gate - same serial, foreign ServerCode. The record says
        // 23 (Gap-A), this frame arrives on Gap-B's socket (30), so nothing may happen at all.
        waiting.Upsert(new() { LeaderName = "Alice", Title = "still-here" });
        await b.WriteAsync(BuildPlayerOffline(101, "Alice", 0), ct);
        await AssertQuietAsync(second.Client, "D-17 0x71 ServerCode leg answers nothing", ct);
        Assert(waiting.Find("Alice") is not null, "D-17 0x71 ServerCode leg leaves the wait cache alone");

        // D-17: roster byte [18] flips to 0xC8 once the registration carried [60] == 1.
        // "Zed" has no friends in the fixture, so the answer is a header-only roster and no
        // connect-time push can desynchronise the read.
        var servers = State<ConcurrentDictionary<int, GameServerEntry>>(host, "_servers");
        servers[0] = servers[0] with { Code60 = 1 };
        members["Zed"] = new("Zed", 103, 0, 23);
        await SendTunnelAsync(a, BuildMemberFrame(103, "Zed"), ct);
        byte[] zedRoster = Unwrap(await ReadFrameAsync(a, ct));
        Assert(zedRoster.Length == 20 && zedRoster[18] == 0xC8, "D-17 roster [18] honours Code60=1");
        servers[0] = servers[0] with { Code60 = 0 };

        // Native call-site 121CC + stack stores 121D0..222B pin all thirteen values.
        servers[0] = servers[0] with { Code60 = 1 };
        byte[] create = GapC1(80, 0xA4, 0);
        ExProtocol.WriteFixedString(create.AsSpan(8, 10), "NewLeader");
        ExProtocol.WriteFixedString(create.AsSpan(19, 40), "native-stack");
        create[72] = 1; create[73] = 4; create[74] = 2; create[75] = 3; create[76] = 7;
        BinaryPrimitives.WriteUInt16LittleEndian(create.AsSpan(78), 9);
        // EX-A08: 11FD0:69-98 now probes WZ_GetPartyMatchingWaitList with the member name before
        // it creates, so the fixture's blanket recruit row has to be off for NewLeader - a real
        // player with no wait row is exactly the case this vector pins.
        repository.NoPartyWaitRow = true;
        await a.WriteAsync(create, ct);
        await ReadFrameAsync(a, ct); await ReadFrameAsync(a, ct);
        repository.NoPartyWaitRow = false;
        var createCall = repository.SqlCalls.Last(c => c.Sql.Contains("WZ_InsertPartyMatchingList"));
        Assert(createCall.Parameters.Length == 13
            && (int)createCall.Parameters.Single(p => p.Name == "@leaderChannel").Value == 201,
            "M-2 Code60=1 emits channel 201; creation has thirteen SQL arguments");
        servers[0] = servers[0] with { Code60 = 0 };

        // M-6: member count two with no connected successor is still a disband.
        PartyNode stranded = parties.CreateOrGet("Stranded");
        stranded.MemberCount = 2;
        stranded.Slots[0].ConnSlot = 0; stranded.Slots[0].State = 901;
        stranded.Slots[1].Occupied = 1; stranded.Slots[1].Connected = 0;
        stranded.Slots[1].Name = "Offline"; stranded.Slots[1].ConnSlot = -1;
        byte[] quit = GapC1(24, 0xA4, 7);
        ExProtocol.WriteFixedString(quit.AsSpan(4, 11), "Stranded");
        await a.WriteAsync(quit, ct);
        Assert((await ReadFrameAsync(a, ct)).Length == 216, "M-6 stranded leader gets empty snapshot");
        Assert((await ReadFrameAsync(a, ct)).Length == 16
            && await WaitUntilAsync(() => parties.FindByLeader("Stranded") is null, ct),
            "M-6 no eligible successor removes party despite stale count two");

        // 2026-10-31 对照检查修复轮 - §四.2: the direct leg of sub_140011620 in native order.
        // With no wait row (MissingWaitRow) the self-join refuses -5 ahead of the -2 gate, the
        // leaderless join refuses -2 (was -1), an empty random pick refuses -3, and a requester
        // holding a wait row refuses -4 via WZ_GetPartyMatchingWaitList keyed by the member.
        repository.MissingWaitRow = true;
        byte[] selfJoin = GapC1(56, 0xA4, 2);
        ExProtocol.WriteFixedString(selfJoin.AsSpan(15, 10), "Selfish");
        ExProtocol.WriteFixedString(selfJoin.AsSpan(4, 10), "Selfish");
        BinaryPrimitives.WriteInt32LittleEndian(selfJoin.AsSpan(40, 4), 100);
        await a.WriteAsync(selfJoin, ct);
        byte[] selfJoinAnswer = await ReadFrameAsync(a, ct);
        Assert(selfJoinAnswer.Length == 68 && BinaryPrimitives.ReadInt32LittleEndian(selfJoinAnswer.AsSpan(8, 4)) == -5,
            "§四.2 self-join refuses -5 ahead of the -2 gate (11620:315-318)");

        byte[] noTeamJoin = GapC1(56, 0xA4, 2);
        ExProtocol.WriteFixedString(noTeamJoin.AsSpan(15, 10), "Nobody");
        ExProtocol.WriteFixedString(noTeamJoin.AsSpan(4, 10), "Joiner");
        BinaryPrimitives.WriteInt32LittleEndian(noTeamJoin.AsSpan(40, 4), 100);
        await a.WriteAsync(noTeamJoin, ct);
        byte[] noTeamAnswer = await ReadFrameAsync(a, ct);
        Assert(noTeamAnswer.Length == 68 && BinaryPrimitives.ReadInt32LittleEndian(noTeamAnswer.AsSpan(8, 4)) == -2,
            "§四.2 leaderless join refuses -2 (11620:320-323), not the v8 initial -1");

        byte[] randomJoin = GapC1(56, 0xA4, 2);
        randomJoin[45] = 1;
        ExProtocol.WriteFixedString(randomJoin.AsSpan(4, 10), "Joiner");
        BinaryPrimitives.WriteInt32LittleEndian(randomJoin.AsSpan(40, 4), 100);
        await a.WriteAsync(randomJoin, ct);
        byte[] randomAnswer = await ReadFrameAsync(a, ct);
        Assert(randomAnswer.Length == 68 && BinaryPrimitives.ReadInt32LittleEndian(randomAnswer.AsSpan(8, 4)) == -3,
            "§四.2 a random pick without a candidate refuses -3 (11620:183-188)");
        repository.MissingWaitRow = false;

        byte[] waitingJoin = GapC1(56, 0xA4, 2);
        ExProtocol.WriteFixedString(waitingJoin.AsSpan(15, 10), "Nobody");
        ExProtocol.WriteFixedString(waitingJoin.AsSpan(4, 10), "Joiner");
        BinaryPrimitives.WriteInt32LittleEndian(waitingJoin.AsSpan(40, 4), 100);
        await a.WriteAsync(waitingJoin, ct);
        byte[] waitingAnswer = await ReadFrameAsync(a, ct);
        Assert(waitingAnswer.Length == 68 && BinaryPrimitives.ReadInt32LittleEndian(waitingAnswer.AsSpan(8, 4)) == -4,
            "§四.2 a requester holding a wait row refuses -4 (11620:94-110/:169-173)");

        // §四.3 - the leader-quit disband at count <= 1 runs the two sub_14000EFC0 DELETEs and
        // the sub_14000F620 sweep: the connected applicant loses the wait row and gets the 16B
        // C1 10 A4 06 cancel ([8..11] = their session, [12..15] = 1).
        PartyNode soloParty = parties.CreateOrGet("SoloQuit");
        soloParty.MemberCount = 1;
        soloParty.Slots[0].ConnSlot = 0;
        soloParty.Slots[0].State = 931;
        members["Applicant"] = new OnlineMember("Applicant", 932, 0, 30);
        int renewaDeletesBefore = repository.SqlCalls.Count(c => c.Sql.Contains("DELETE FROM PartyRenewaInfo", StringComparison.Ordinal));
        int memberListDeletesBefore = repository.SqlCalls.Count(c => c.Sql.Contains("DELETE FROM PartyRenewalMemberList WHERE LeaderName", StringComparison.Ordinal));
        int sweepDeletesBefore = repository.DeleteWaitPartyMatchingCalls;
        byte[] soloQuit = GapC1(24, 0xA4, 7);
        ExProtocol.WriteFixedString(soloQuit.AsSpan(4, 11), "SoloQuit");
        BinaryPrimitives.WriteUInt32LittleEndian(soloQuit.AsSpan(16, 4), 0x0777);
        await a.WriteAsync(soloQuit, ct);
        Assert((await ReadFrameAsync(a, ct)).Length == 216, "§四.3 solo disband opens with the empty snapshot");
        byte[] soloNotice = await ReadFrameAsync(a, ct);
        Assert(soloNotice.Length == 16 && soloNotice[3] == 0x06 && ReadU32(soloNotice, 8) == 931,
            "§四.3 the leader keeps the 16B C1 10 A4 06 disband notice (FF30:110-115)");
        byte[] applicantNotice = await ReadFrameAsync(a, ct);
        Assert(applicantNotice.Length == 16 && applicantNotice[3] == 0x06 && ReadU32(applicantNotice, 8) == 932
            && ReadU32(applicantNotice, 12) == 1,
            "§四.3 the connected applicant gets the F620 16B cancel (number@8, result dword 1)");
        Assert(repository.SqlCalls.Count(c => c.Sql.Contains("DELETE FROM PartyRenewaInfo", StringComparison.Ordinal)) == renewaDeletesBefore + 1
            && repository.SqlCalls.Count(c => c.Sql.Contains("DELETE FROM PartyRenewalMemberList WHERE LeaderName", StringComparison.Ordinal)) == memberListDeletesBefore + 1,
            "§四.3 the disband runs both EFC0 leader-keyed DELETEs (FF30:109)");
        Assert(repository.DeleteWaitPartyMatchingCalls == sweepDeletesBefore + 1
            && repository.LastDeleteWaitPartyMatching == "Applicant"
            && await WaitUntilAsync(() => parties.FindByLeader("SoloQuit") is null, ct),
            "§四.3 the F620 sweep deleted the waiting applicant's row and the party is gone");

        // M-9: v46 is a pointer to the request, not a ShopNode. Its qwords +32/+40
        // must reach GremoryCase even when both values differ from zero.
        byte[] bot = new byte[208]; bot[0] = 0xC2; bot[2] = 208; bot[3] = 0x7C; bot[4] = 0x20;
        ExProtocol.WriteFixedString(bot.AsSpan(5, 11), "buyer");
        ExProtocol.WriteFixedString(bot.AsSpan(16, 11), "Bob");
        BinaryPrimitives.WriteInt64LittleEndian(bot.AsSpan(32), 0x102030405);
        BinaryPrimitives.WriteInt64LittleEndian(bot.AsSpan(40), 0x60708090A);
        bot.AsSpan(64, 125).Fill(0xFF);
        byte[] botRecord = new byte[144]; botRecord.AsSpan(4, 125).Fill(0xFF);
        PutItem(botRecord, 0, 10); botRecord.CopyTo(bot.AsSpan(60));
        await b.WriteAsync(bot, ct);
        Assert((await ReadFrameAsync(b, ct)).Length == 72 && (await ReadFrameAsync(b, ct)).Length == 864,
            "M-9 bot delivery produces Gremory push and final answer");
        Assert(repository.LastGremoryFirstInt64 == 0x102030405 && repository.LastGremorySecondInt64 == 0x60708090A,
            "M-9 bot delivery preserves both request identity qwords");

        PartyNode approvalParty = parties.CreateOrGet("Approval");
        approvalParty.Slots[0].ConnSlot = 0; approvalParty.Slots[0].State = 911;
        members["Waiter"] = new("Waiter", 912, 1, 30);
        byte[] emptyNameApproval = GapC1(52, 0xA4, 5); emptyNameApproval[12] = 1;
        await a.WriteAsync(emptyNameApproval, ct);
        await AssertQuietAsync(first.Client, "R-13 empty name exits without requester frame", ct);
        await AssertQuietAsync(second.Client, "R-13 empty name exits without peer frame", ct);

        // R-14: only the named leader key resolves this handler. A request naming an
        // existing non-leader must not fall back to the member-to-party lookup.
        PartyNode r14Party = parties.CreateOrGet("R14Leader");
        r14Party.Slots[0].ConnSlot = 0; r14Party.Slots[0].State = 910;
        r14Party.Slots[1].Occupied = r14Party.Slots[1].Connected = 1;
        r14Party.Slots[1].Name = "R14Member"; r14Party.Slots[1].ConnSlot = 1; r14Party.Slots[1].State = 909;
        byte[] memberNamedApproval = GapC1(52, 0xA4, 5); memberNamedApproval[12] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(memberNamedApproval.AsSpan(4), 909);
        BinaryPrimitives.WriteInt32LittleEndian(memberNamedApproval.AsSpan(40), 25);
        ExProtocol.WriteFixedString(memberNamedApproval.AsSpan(15, 10), "R14Member");
        ExProtocol.WriteFixedString(memberNamedApproval.AsSpan(26, 10), "Intruder");
        await a.WriteAsync(memberNamedApproval, ct);
        byte[] memberNamedAnswer = await ReadFrameAsync(a, ct);
        Assert(memberNamedAnswer.Length == 44 && ReadU32(memberNamedAnswer, 4) == 0xFFFFFFFF
            && r14Party.Slots[2].Occupied == 0,
            "R-14 member-name lookup returns missing-party result without adding the applicant");

        byte[] approve = GapC1(52, 0xA4, 5); approve[12] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(approve.AsSpan(4), 911);
        ExProtocol.WriteFixedString(approve.AsSpan(15, 10), "Approval");
        ExProtocol.WriteFixedString(approve.AsSpan(26, 10), "Waiter");
        await a.WriteAsync(approve, ct);
        byte[] requesterApproval = await ReadFrameAsync(a, ct);
        byte[] peerApproval = await ReadFrameAsync(b, ct);
        byte[] snapshotA = await ReadFrameAsync(a, ct);
        byte[] snapshotB = await ReadFrameAsync(b, ct);
        Assert(requesterApproval.Length == 44 && requesterApproval[17] == 0
            && peerApproval.Length == 44 && peerApproval[17] == 1
            && snapshotA.Length == 216 && snapshotB.Length == 216,
            "R-15 SQL-backed approval orders requester, peer, then both roster snapshots");
        Assert(ReadU32(peerApproval, 12) == 912 && approvalParty.Slots[1].UserNumber == 321
            && approvalParty.Slots[1].Handover == 1,
            "N-6 approval uses wait-row level/helper and addresses actual target session");
        Assert(repository.SqlCalls.Any(c => c.Sql.Contains("WZ_GetPartyMatchingWaitMemberInfo")
            && (string)c.Parameters.Single().Value == "Waiter"),
            "N-6 real wait-member procedure call is keyed by applicant name");
        Assert(repository.LastDeleteWaitPartyMatching == "Waiter",
            "§四.1 the accept leg deletes the applicant's wait row after the answers/snapshot (102E0:318)");

        // R-9: the native silent leg ignores [12], skips wait-row lookup/deletion, forces
        // helper=0, and sends neither answers nor snapshots (102E0:320-330).
        PartyNode silentParty = parties.CreateOrGet("SilentLead");
        silentParty.Slots[0].ConnSlot = 0; silentParty.Slots[0].State = 913;
        members["Quiet"] = new("Quiet", 914, 1, 30);
        byte[] silentApprove = GapC1(52, 0xA4, 5);
        silentApprove[12] = 0; silentApprove[14] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(silentApprove.AsSpan(4), 913);
        ExProtocol.WriteFixedString(silentApprove.AsSpan(15, 10), "SilentLead");
        ExProtocol.WriteFixedString(silentApprove.AsSpan(26, 10), "Quiet");
        int waitInfoCallsBeforeSilent = repository.SqlCalls.Count(c =>
            c.Sql.Contains("WZ_GetPartyMatchingWaitMemberInfo", StringComparison.Ordinal));
        await a.WriteAsync(silentApprove, ct);
        Assert(await WaitUntilAsync(() => parties.FindByMember("Quiet") is not null, ct),
            "R-9 silent approval enqueues despite [12]==0");
        Assert(silentParty.Slots[1].Handover == 0
            && repository.SqlCalls.Count(c => c.Sql.Contains("WZ_GetPartyMatchingWaitMemberInfo", StringComparison.Ordinal)) == waitInfoCallsBeforeSilent
            && repository.LastDeleteWaitPartyMatching != "Quiet",
            "R-9 silent leg skips wait-row lookup/deletion and forces helper=0");
        await AssertQuietAsync(first.Client, "R-9 silent approval sends no requester answer", ct);
        await AssertQuietAsync(second.Client, "R-9 silent approval sends no peer answer or snapshot", ct);

        // E180 still applies the party-wide helper flag and persists the new
        // member even when the explicit per-applicant helper argument is zero.
        silentParty.HelperSwitch = 1;
        byte[] silentUnregistered = (byte[])silentApprove.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(silentUnregistered.AsSpan(8), 1234);
        ExProtocol.WriteFixedString(silentUnregistered.AsSpan(26, 10), "NewQuiet");
        await a.WriteAsync(silentUnregistered, ct);
        Assert(await WaitUntilAsync(() => silentParty.FindSlot("NewQuiet") >= 0
                && repository.SqlCalls.Any(c => c.Sql.Contains("INSERT INTO PartyRenewalMemberList")
                    && c.Parameters.Any(p => p.Name == "@name" && (string)p.Value == "NewQuiet")), ct),
            "R-9 silent applicant reaches native member-row persistence");
        PartySlot silentNew = silentParty.Slots[silentParty.FindSlot("NewQuiet")];
        Assert(silentNew.State == 1234 && silentNew.Handover == 1,
            "R-9 silent offline applicant uses dword@8 and party helper overrides helper argument zero");
        await a.WriteAsync(silentUnregistered, ct);
        await AssertQuietAsync(first.Client, "R-9 repeated silent applicant stays quiet", ct);
        Assert(silentParty.Slots.Count(s => s.Occupied != 0 && s.Name == "NewQuiet") == 1,
            "R-9 repeated silent applicant cannot allocate a duplicate party slot");

        // XSV-46: the accept key is [12]; [12]==0 with [14]==0 takes the reject leg.
        // EX-A04 (2026-11-02): the native reject leg only runs while the applicant has an ONLINE
        // node (102E0:151-160 gates both legs on v14); with one, the requester answer, the peer
        // answer (sendType 1) and the borrowed 0xA4/04 re-push (:165-204) all fire. An offline
        // applicant instead takes the untouched v46 = -1 branch (:312-318), asserted right after.
        PartyNode rejectParty = parties.CreateOrGet("RejectLead");
        rejectParty.Slots[0].ConnSlot = 0; rejectParty.Slots[0].State = 915;
        members["Nope"] = new("Nope", 917, 1, 30);
        byte[] rejectApprove = GapC1(52, 0xA4, 5);
        BinaryPrimitives.WriteInt32LittleEndian(rejectApprove.AsSpan(4), 915);
        ExProtocol.WriteFixedString(rejectApprove.AsSpan(15, 10), "RejectLead");
        ExProtocol.WriteFixedString(rejectApprove.AsSpan(26, 10), "Nope");
        await a.WriteAsync(rejectApprove, ct);
        byte[] rejectAnswer = await ReadFrameAsync(a, ct);
        byte[] rejectPeer = await ReadFrameAsync(b, ct);
        byte[] rejectList = await ReadFrameAsync(a, ct);
        Assert(rejectAnswer.Length == 44 && rejectAnswer[2] == 0xA4 && rejectAnswer[3] == 5
            && ReadU32(rejectAnswer, 4) == 0,
            "XSV-46 accept key is [12]: [12]==0 takes the reject leg");
        Assert(rejectPeer.Length == 44 && rejectPeer[17] == 1 && ReadU32(rejectPeer, 4) == 0,
            "EX-A04 the online applicant receives the same 44B refusal with sendType 1");
        Assert(rejectList.Length == 220 && rejectList[3] == 0xA4 && rejectList[4] == 0x04,
            "EX-A04 the reject leg re-pushes the leader's A4/04 applicant list (102E0:203)");
        Assert(repository.LastDeleteWaitPartyMatching == "Nope",
            "XSV-46 reject leg deletes the wait row");

        byte[] offlineReject = GapC1(52, 0xA4, 5);
        BinaryPrimitives.WriteInt32LittleEndian(offlineReject.AsSpan(4), 915);
        ExProtocol.WriteFixedString(offlineReject.AsSpan(15, 10), "RejectLead");
        ExProtocol.WriteFixedString(offlineReject.AsSpan(26, 10), "Ghost");
        await a.WriteAsync(offlineReject, ct);
        byte[] offlineAnswer = await ReadFrameAsync(a, ct);
        Assert(offlineAnswer.Length == 44 && ReadU32(offlineAnswer, 4) == 0xFFFFFFFF,
            "EX-A04 an offline applicant hits the native's untouched v46 = -1 branch (102E0:312-318)");
        await AssertQuietAsync(second.Client, "EX-A04 the offline reject sends no peer answer and no A4/04", ct);

        // R-10: a non-leader name is the native member-departure leg, not a promotion request.
        PartyNode r1Party = parties.CreateOrGet("R1Leader");
        r1Party.MemberCount = 2;
        r1Party.Slots[0].ConnSlot = 0; r1Party.Slots[0].State = 201;
        r1Party.Slots[0].LocalIndex = 23; r1Party.Slots[0].UserNumber = 401;
        r1Party.Slots[1].Occupied = r1Party.Slots[1].Connected = 1;
        r1Party.Slots[1].Name = "R1Member"; r1Party.Slots[1].ConnSlot = 1; r1Party.Slots[1].State = 202;
        r1Party.Slots[1].LocalIndex = 30; r1Party.Slots[1].UserNumber = 301;
        byte[] memberLeave = GapC1(24, 0xA4, 0x07);
        ExProtocol.WriteFixedString(memberLeave.AsSpan(4, 11), "R1Member");
        BinaryPrimitives.WriteUInt32LittleEndian(memberLeave.AsSpan(16, 4), 0x1234);
        await b.WriteAsync(memberLeave, ct);
        byte[] emptyLeaveSnapshot = await ReadFrameAsync(b, ct);
        byte[] remainingSnapshotA = await ReadFrameAsync(a, ct);
        byte[] changedA = await ReadFrameAsync(a, ct);
        byte[] ownerAnswer = await ReadFrameAsync(b, ct);
        byte[] peerAnswer = await ReadFrameAsync(b, ct);
        Assert(emptyLeaveSnapshot.Length == 216 && ReadU32(emptyLeaveSnapshot, 8) == 0
            && remainingSnapshotA.Length == 216 && ReadU32(remainingSnapshotA, 8) == 1,
            "R-10 member departure sends empty leaver snapshot then the remaining roster");
        Assert(changedA[2] == 0xA4 && changedA[3] == 0x14 && ReadU32(changedA, 4) == 201
            && ExProtocol.ReadFixedString(changedA.AsSpan(9, 11)) == "R1Member",
            "C-10 member-change notification is produced for connected occupied slots");
        Assert(ownerAnswer.Length == 20 && ownerAnswer[2] == 0xA4 && ownerAnswer[3] == 0x07
            && ownerAnswer[16] == 0 && ReadU32(ownerAnswer, 4) == 0x1234 && ReadU32(ownerAnswer, 8) == 202
            && ownerAnswer[12] == 0xFF && peerAnswer[16] == 1 && peerAnswer[12] == 0xFF,
            "R-10 ordinary member departure returns State and result=-1 on both reply legs");
        Assert(r1Party.Slots[1].Occupied == 0 && r1Party.MemberCount == 1,
            "R-10 non-leader departure clears its member slot");

        PartyNode promoteParty = parties.CreateOrGet("QuitLeader");
        promoteParty.MemberCount = 2;
        promoteParty.Slots[0].ConnSlot = 0; promoteParty.Slots[0].State = 203;
        promoteParty.Slots[0].UserNumber = 403;
        promoteParty.Slots[1].Occupied = promoteParty.Slots[1].Connected = 1;
        promoteParty.Slots[1].Name = "Successor"; promoteParty.Slots[1].ConnSlot = 1;
        promoteParty.Slots[1].State = 204; promoteParty.Slots[1].UserNumber = 304;
        byte[] leaderQuit = GapC1(24, 0xA4, 0x07);
        ExProtocol.WriteFixedString(leaderQuit.AsSpan(4, 11), "QuitLeader");
        BinaryPrimitives.WriteUInt32LittleEndian(leaderQuit.AsSpan(16, 4), 0x658F);
        await a.WriteAsync(leaderQuit, ct);
        byte[] oldLeaderEmpty = await ReadFrameAsync(a, ct);
        byte[] promotedRoster = await ReadFrameAsync(b, ct);
        byte[] promoteNotice = await ReadFrameAsync(b, ct);
        byte[] promoteRequesterAnswer = await ReadFrameAsync(a, ct);
        byte[] promotePeerAnswer = await ReadFrameAsync(a, ct);
        Assert(oldLeaderEmpty.Length == 216 && ReadU32(oldLeaderEmpty, 8) == 0
            && promotedRoster.Length == 216 && ReadU32(promotedRoster, 8) == 1,
            "R-10 leader departure orders empty old-leader roster before promoted roster");
        Assert(promoteNotice[2] == 0xA4 && promoteNotice[3] == 0x14
            && ReadU32(promoteNotice, 4) == 204 && ExProtocol.ReadFixedString(promoteNotice.AsSpan(9, 11)) == "QuitLeader",
            "C-10 promotion sends 0xA4/14 after updating the live roster");
        Assert(promoteRequesterAnswer.Length == 20 && ReadU32(promoteRequesterAnswer, 8) == 203
            && promoteRequesterAnswer[12] == 0 && promotePeerAnswer[16] == 1
            && ReadU32(promotePeerAnswer, 8) == 203 && promotePeerAnswer[12] == 0,
            "R-1 leader departure answer carries the pre-clear session State, never level");
        Assert(promoteParty.LeaderName == "Successor" && promoteParty.Slots[0].State == 204
            && promoteParty.Slots[0].UserNumber == 304 && promoteParty.Slots[1].Occupied == 0
            && promoteParty.MemberCount == 1,
            "R-10 promotion installs the connected successor and removes the departing leader");

        cancellation.Cancel();
        await running;
        Console.WriteLine("GAP-REGRESSION PASSED: two-GS TCP routing, sync/snapshot, offline cleanup, shop reservation/settlement, classified item persistence, mail rejection and SQL failure isolation.");
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 200; attempt++)
        {
            if (condition())
            {
                return true;
            }

            try
            {
                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return condition();
            }
        }

        return condition();
    }

    private static byte[] GapC1(int length, byte head, byte sub)
    {
        byte[] frame = new byte[length]; frame[0] = 0xC1; frame[1] = (byte)length; frame[2] = head; frame[3] = sub; return frame;
    }
    private static void PutItem(byte[] block, int index, int key)
    {
        int offset = 4 + 25 * index;
        block.AsSpan(offset, 25).Clear();
        block[offset] = (byte)key;
        block[offset + 7] = (byte)((key & 256) >> 1);
        block[offset + 9] = (byte)(((key >> 5) & 0xF0) | ((key >> 13) & 1));
    }
}
