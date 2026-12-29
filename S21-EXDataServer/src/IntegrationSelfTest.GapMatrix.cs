using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace MuServer.EXDataServer;

/// <summary>
/// EX-A10 + EX-M01..M08 regression: the 2026-11-03 多季结构对比轮 defects the 总账 §二 lists.
///
/// Socket-level vectors, same shapes the GameServer builds:
///   EX-A10 the 68B A4/02 answer's [14..24] is the LEADER name (the native's Str2, already
///          swapped for the drawn leader on the random leg), never the applicant's name;
///   EX-M01 0xA4/06 flag=0 resolves the party by node+96 (leader name): a member's request
///          answers -1 and touches nothing, a leader's disband answers the member slots with
///          verdict 2 / [8..11] = slot state and leaves the node in place (10A80 unlinks
///          nothing - only FF30's disband leg runs sub_14000EFC0);
///   EX-M02 0xA4/06 flag=1 keeps the F190 roster maintenance: slot clear + count-1 + DELETE
///          PartyRenewalMemberList + count UPDATE + FB90 snapshot;
///   EX-M03 the 0x7C/01 and 0x7C/10 wrapped slots (u32 ≥ SlotCount) answer "Slot Dont Used"
///          instead of throwing out of AsSpan with a negative base offset;
///   EX-M04 name strings round-trip through the GBK codec (ASCII bit-identical);
///   EX-M05 the 0x7C/05 adoption of a block price above int.MaxValue answers the unbilled
///          delivery (Deliver audit row) instead of throwing out of checked(-(int)gross);
///   EX-M06 the 0x65 answer distinguishes "statement failed" (1) from "no result set" (0).
///
/// EX-M07 (slot-keyed task table) is a timing race and EX-M08 (midnight log roll) is a clock
/// event - neither is deterministically benchable in a short run; both carry their judgement
/// in the code comments (atomic pair remove / per-write date check).
/// </summary>
internal static partial class IntegrationSelfTest
{
    public static async Task RunGapMatrixAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken ct = cancellation.Token;
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.GapMatrix", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var repository = new TestRepository();
        // The EX-A08 -2 gate live-probes WZ_GetPartyMatchingWaitList; the default fake row would
        // refuse every create in this section before it starts.
        repository.NoPartyWaitRow = true;
        await using var host = new EXDataServerHost(new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false }, log, repository);
        Task running = host.RunAsync(ct);
        using var first = new TcpClient();
        using var second = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        NetworkStream a = first.GetStream();
        await a.WriteAsync(BuildRegistration(1, 55901, "GapM-A", 23), ct);
        await ReadFrameAsync(a, ct);
        await second.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        NetworkStream b = second.GetStream();
        await b.WriteAsync(BuildRegistration(2, 55902, "GapM-B", 30), ct);
        await ReadFrameAsync(b, ct);

        var parties = State<PartyTable>(host, "_parties");
        var members = State<ConcurrentDictionary<string, OnlineMember>>(host, "_members");
        members["Leader"] = new("Leader", 101, 0, 23);

        // ---- EX-A10: the A4/02 answer [14..24] carries the leader name. ----
        await a.WriteAsync(BuildPartyCreateFrame(101, "Alpha", "recruit", 1, 500, 100, 0, 0, 3), ct);
        _ = await ReadFrameAsync(a, ct); // 216B snapshot
        _ = await ReadFrameAsync(a, ct); // 12B answer
        await b.WriteAsync(BuildPartyJoinFrame(900, "Zeta", "Alpha", 100, 0, memberTail: 0x37), ct);
        byte[] joinNotice = await ReadFrameAsync(a, ct);
        byte[] joinAnswer = await ReadFrameAsync(b, ct);
        Assert(joinNotice.Length == 8 && joinAnswer.Length == 68 &&
               BinaryPrimitives.ReadInt32LittleEndian(joinAnswer.AsSpan(8, 4)) == 0,
            "EX-M the queued join answers 0 and notifies the leader");
        Assert(AnswerName(joinAnswer) == "Alpha",
            "EX-A10 [14..24] is the leader name (native Str2 / v60), not the applicant 'Zeta'");
        await b.WriteAsync(BuildPartyJoinFrame(901, "Zeta2", "Alpha", 999, 0, memberTail: 0x37), ct);
        byte[] refusedAnswer = await ReadFrameAsync(b, ct);
        Assert(refusedAnswer.Length == 68 && BinaryPrimitives.ReadInt32LittleEndian(refusedAnswer.AsSpan(8, 4)) == -3 &&
               AnswerName(refusedAnswer) == "Alpha",
            "EX-A10 the -3 early exit still writes the frame's leader name at [14..24]");

        // ---- EX-M01 part 1: a member's disband request finds no node (node+96 != member). ----
        PartyNode delta = parties.CreateOrGet("Delta");
        delta.Slots[0].ConnSlot = 0;
        delta.Slots[1].Occupied = 1;
        delta.Slots[1].Connected = 1;
        delta.Slots[1].Name = "Other";
        delta.Slots[1].State = 501;
        delta.Slots[1].ConnSlot = 1;
        delta.MemberCount = 2;
        await b.WriteAsync(BuildPartyCancelFrame("Other", flag: 0, echo16: 777), ct);
        byte[] memberDisband = await ReadFrameAsync(b, ct);
        Assert(memberDisband.Length == 16 && memberDisband[3] == 0x06 &&
               BinaryPrimitives.ReadInt32LittleEndian(memberDisband.AsSpan(12, 4)) == -1,
            "EX-M01 a member's 0xA4/06 flag=0 answers -1 (the node walk compares the leader name)");
        Assert(delta.MemberCount == 2 && delta.Slots[1].Occupied == 1,
            "EX-M01 the member's disband attempt leaves the party untouched");
        await AssertQuietAsync(first.Client, "EX-M01 the refused member disband sends nothing to the leader GS", ct);

        // ---- EX-M01 part 2: the leader's disband notifies member slots and keeps the node. ----
        await a.WriteAsync(BuildPartyCancelFrame("Delta", flag: 0, echo16: 501), ct);
        byte[] disbandNotice = await ReadFrameAsync(b, ct);
        byte[] disbandAnswer = await ReadFrameAsync(a, ct);
        Assert(disbandNotice.Length == 16 && disbandNotice[3] == 0x06 &&
               BinaryPrimitives.ReadInt32LittleEndian(disbandNotice.AsSpan(12, 4)) == 2 &&
               BinaryPrimitives.ReadInt32LittleEndian(disbandNotice.AsSpan(8, 4)) == 501,
            "EX-M01 the member slot notice carries verdict 2 and [8..11] = the slot's state (10A80 v29 = lpMem[32])");
        Assert(disbandAnswer.Length == 16 &&
               BinaryPrimitives.ReadInt32LittleEndian(disbandAnswer.AsSpan(12, 4)) == 2 &&
               BinaryPrimitives.ReadInt32LittleEndian(disbandAnswer.AsSpan(8, 4)) == 501,
            "EX-M01 the leader's own answer echoes frame@16 with verdict 2 (no online waiter was notified)");
        Assert(parties.FindByLeader("Delta") is not null,
            "EX-M01 the disband does NOT unlink the party node (10A80 has no sub_14000EFC0)");
        Assert(repository.SqlCalls.Any(call => call.Sql.Contains("WZ_DeletePartyMatchingList", StringComparison.Ordinal)
                && call.Parameters.Any(parameter => parameter.Name == "@leader" && (string)parameter.Value == "Delta")),
            "EX-M01 the recruit row delete runs with the raw request name before the node walk");

        // ---- EX-M02: flag=1 keeps the F190 roster maintenance. ----
        int memberCountUpdates = repository.PartyMemberCountUpdates;
        PartyNode echo = parties.CreateOrGet("Echo");
        echo.Slots[0].ConnSlot = 0;
        echo.Slots[1].Occupied = 1;
        echo.Slots[1].Connected = 1;
        echo.Slots[1].Name = "Pilot";
        echo.Slots[1].State = 601;
        echo.Slots[1].ConnSlot = 1;
        echo.MemberCount = 2;
        await b.WriteAsync(BuildPartyCancelFrame("Pilot", flag: 1, echo16: 601), ct);
        byte[] leaveAnswer = await ReadFrameAsync(b, ct);
        byte[] leaveSnapshot = await ReadFrameAsync(a, ct);
        Assert(leaveAnswer.Length == 16 && leaveAnswer[3] == 0x06 && leaveAnswer[4] == 1 &&
               BinaryPrimitives.ReadInt32LittleEndian(leaveAnswer.AsSpan(12, 4)) == 0,
            "EX-M02 the wait-list leave answers its own session with flag echo@4 and verdict 0 (LABEL_9)");
        Assert(leaveSnapshot.Length == 216 && leaveSnapshot[3] == 0xA4 && leaveSnapshot[4] == 0x11,
            "EX-M02 the FB90 snapshot still goes out after the roster removal");
        Assert(echo.MemberCount == 1 && echo.Slots[1].Occupied == 0 && echo.Slots[1].Name.Length == 0,
            "EX-M02 the F190 slot clear and count-1 ran on the in-memory node");
        Assert(repository.LastDeleteWaitPartyMatching == "Pilot",
            "EX-M02 the wait row delete ran for the leaving member");
        Assert(repository.SqlCalls.Any(call => call.Sql.Contains("DELETE FROM PartyRenewalMemberList", StringComparison.Ordinal)
                && call.Parameters.Any(parameter => parameter.Name == "@name" && (string)parameter.Value == "Pilot")),
            "EX-M02 the roster DELETE (F190 sub_14000F190:41) ran for the leaving member");
        Assert(repository.PartyMemberCountUpdates == memberCountUpdates + 1,
            "EX-M02 WZ_UpdatePartyMatchingMemberCount ran once for the departed member");

        // ---- EX-M04: the name codec round-trips GBK and keeps ASCII bit-identical. ----
        byte[] nameField = new byte[11];
        ExProtocol.WriteFixedString(nameField, "夜袭");
        Assert(nameField[0] != 0x3F && nameField[1] != 0x3F,
            "EX-M04 a non-ASCII name no longer degrades to '?' bytes on the wire");
        Assert(ExProtocol.ReadFixedString(nameField) == "夜袭",
            "EX-M04 the GBK name decodes back to the original string");
        byte[] asciiField = new byte[11];
        ExProtocol.WriteFixedString(asciiField, "Alpha");
        Assert(asciiField[0] == (byte)'A' && asciiField[5] == 0,
            "EX-M04 ASCII names are bit-identical under the GBK codec");

        // ---- EX-M03 + EX-M05: shop fixtures. ----
        State<ShopCache>(host, "_shopCache");
        State<NameCache>(host, "_nameCache").Upsert(new NameCacheEntry("Owner", "acct01", 77, 101, 23, 0));
        // The persisted empty shelf: every 144B record reads display dword 0xFFFFFFFF, i.e. the
        // native "Slot Dont Used" image for every raw slot.
        byte[] items = Enumerable.Repeat((byte)0xFF, ShopNode.DbItemsSize).ToArray();
        repository.SeedShopRow("acct01", "Owner", items);

        // ---- EX-M03: wrapped slots answer "Slot Dont Used" and keep the connection. ----
        byte[] wrappedDelete = ShopC2(48, 0x01);
        ExProtocol.WriteFixedString(wrappedDelete.AsSpan(5, 11), "acct01");
        ExProtocol.WriteFixedString(wrappedDelete.AsSpan(24, 12), "Owner");
        BinaryPrimitives.WriteUInt32LittleEndian(wrappedDelete.AsSpan(40, 4), 0xFFFFFFF0);
        await a.WriteAsync(wrappedDelete, ct);
        byte[] wrappedAnswer = await ReadFrameAsync(a, ct);
        Assert(wrappedAnswer.Length == 48 && wrappedAnswer[44] == ShopVerdicts.SlotNotUsed,
            "EX-M03 a 0x7C/01 slot past the range answers Slot Dont Used instead of dying in AsSpan");

        byte[] wrappedBuyDelete = ShopC2(48, 0x10);
        ExProtocol.WriteFixedString(wrappedBuyDelete.AsSpan(5, 11), "acct01");
        ExProtocol.WriteFixedString(wrappedBuyDelete.AsSpan(16, 11), "Owner");
        BinaryPrimitives.WriteUInt32LittleEndian(wrappedBuyDelete.AsSpan(32, 4), 0xFFFFFFF0);
        await a.WriteAsync(wrappedBuyDelete, ct);
        await AssertQuietAsync(first.Client, "EX-M03 a 0x7C/10 wrapped slot answers nothing (1D630's silent branch)", ct);

        byte[] plainDelete = ShopC2(48, 0x01);
        ExProtocol.WriteFixedString(plainDelete.AsSpan(5, 11), "acct01");
        ExProtocol.WriteFixedString(plainDelete.AsSpan(24, 12), "Owner");
        BinaryPrimitives.WriteUInt32LittleEndian(plainDelete.AsSpan(40, 4), 0);
        await a.WriteAsync(plainDelete, ct);
        byte[] aliveAnswer = await ReadFrameAsync(a, ct);
        Assert(aliveAnswer.Length == 48 && aliveAnswer[44] == ShopVerdicts.SlotNotUsed,
            "EX-M03 the connection survives the wrapped slots and answers the follow-up frame");

        // ---- EX-M05: adopting a block price above int.MaxValue delivers unbilled, no throw. ----
        ShopNode shop = State<ShopCache>(host, "_shopCache").GetOrAdd("Owner", "acct01", 0);
        shop.SellType = 1;
        shop.PayType = 1;
        shop.Status = 1;
        byte[] settleBlock = shop.Blocks[2];
        ShopNode.CreateEmptyBlock().CopyTo(settleBlock, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(settleBlock.AsSpan(0, 4), 5);
        BinaryPrimitives.WriteUInt32LittleEndian(settleBlock.AsSpan(132, 4), 0xFFFFFFF0);
        shop.SlotInUse[5] = true;
        await a.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", targetSlot: 1, shopSlot: 2), ct);
        byte[] adoptionAnswer = await ReadFrameAsync(b, ct);
        Assert(adoptionAnswer.Length == 864 && adoptionAnswer[40] == 0,
            "EX-M05 the overflow-price adoption completes the unbilled delivery instead of throwing out of checked()");
        Assert(repository.WalletLedger.Any(row => row.Kind == "Deliver" && row.ShopSlot == 2) &&
               !repository.WalletLedger.Any(row => row.Kind == "Reserve" && row.ShopSlot == 2),
            "EX-M05 the refused debit leaves a Deliver audit row and no Reserve row");

        // ---- EX-M06: statement failure answers 1, no result set answers 0. ----
        OnlineMember leader = members["Leader"];
        leader.FriendNames[1] = "Member";
        leader.FriendNumbers[1] = 201;
        leader.FriendNames[2] = "Rival";
        leader.FriendNumbers[2] = 301;
        repository.FriendDelResult = 0;
        await SendTunnelAsync(a, BuildNamePairFrame(0x65, 101, "Leader", "Member"), ct);
        byte[] noResultSet = await ReadFrameAsync(a, ct);
        Assert(IsC1Tunnel(noResultSet, 29, 0x65) && Unwrap(noResultSet)[6] == 0,
            "EX-M06 the 0x65 no-result-set shape answers 0 (native SQL_NO_DATA branch)");
        repository.FriendDelResult = -1;
        await SendTunnelAsync(a, BuildNamePairFrame(0x65, 101, "Leader", "Rival"), ct);
        byte[] failedStatement = await ReadFrameAsync(a, ct);
        Assert(IsC1Tunnel(failedStatement, 29, 0x65) && Unwrap(failedStatement)[6] == 1,
            "EX-M06 the 0x65 statement-failure shape answers 1 (native EXEC-failure branch)");
        repository.FriendDelResult = 1;

        cancellation.Cancel();
        await running;
        Console.WriteLine(
            "GAP MATRIX PASSED: A4/02 [14..24] leader name (EX-A10), 0xA4/06 leader-only disband with member notices " +
            "and node retention (EX-M01), F190 roster maintenance on the flag=1 leg (EX-M02), wrapped-shop-slot refuse " +
            "(EX-M03), GBK name codec (EX-M04), overflow-price adoption (EX-M05), 0x65 no-result-set verdict (EX-M06).");
    }

    /// <summary>The 68B A4/02 answer's [14..24] name field as a string.</summary>
    private static string AnswerName(byte[] answer) =>
        ExProtocol.ReadFixedString(answer.AsSpan(14, 11));

    /// <summary>0xA4/06 cancel shape, 20B: flag@4, name@5 (11B), u32@16.</summary>
    private static byte[] BuildPartyCancelFrame(string name, byte flag, uint echo16)
    {
        byte[] frame = GapC1(20, 0xA4, 0x06);
        frame[4] = flag;
        ExProtocol.WriteFixedString(frame.AsSpan(5, 11), name);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(16, 4), echo16);
        return frame;
    }
}
