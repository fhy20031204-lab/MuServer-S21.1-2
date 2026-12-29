using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace MuServer.EXDataServer;

/// <summary>
/// EX-A01..EX-A08 regression: the party-matching defects the 2026-11-02/11-03 总账 §二 lists.
///
/// Every vector drives the rewrite over real TCP sockets with the same frames the GameServer
/// builds (`ExDataServerOuterProtocol.BuildPartyCreate/Join/Approve` shapes), so the assertions
/// cover handler order, recipient routing, verdict values and the SQL side effects instead of
/// the protocol builders alone:
///   EX-A01 A4/02 with AcceptType==1 enqueues immediately (no wait row, no 0x08 notice) and
///          answers leader + applicant with the 44B auto-accept form;
///   EX-A02 the 8B A4/08 push carries the party node's dword[21] (leader number) - the frame's
///          name-tail u16 must never be used;
///   EX-A03 the accept leg refuses a target that already sits in any party (-4) and a full party
///          (-2), and still answers both sides + re-broadcasts;
///   EX-A04 the reject leg answers the online applicant (sendType 1) and re-pushes A4/04;
///   EX-A05 A4/05 flag13 creates the party from the approval frame before enqueueing;
///   EX-A06 the level gate compares the raw dword@52 (no 200 fallback, no zero skip);
///   EX-A07 the 68B A4/02 answer's [12] is the UsePassWord column tri-state (1 / -1 → 0xFF / 0
///          before-or-without the read), not the request's type byte@45;
///   EX-A08 the 0xA4/00 -2 gate is "wait row for the member" OR "node holds the name outside
///          slot 0", so a leader's re-create refreshes instead of being refused.
/// </summary>
internal static partial class IntegrationSelfTest
{
    public static async Task RunPartyRepairAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken ct = cancellation.Token;
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.PartyRepair", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var repository = new TestRepository();
        repository.NoPartyWaitRow = true;
        await using var host = new EXDataServerHost(new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false }, log, repository);
        Task running = host.RunAsync(ct);
        using var first = new TcpClient();
        using var second = new TcpClient();

        await first.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        NetworkStream a = first.GetStream();
        await a.WriteAsync(BuildRegistration(1, 55901, "Party-A", 23), ct);
        await ReadFrameAsync(a, ct);
        await second.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        NetworkStream b = second.GetStream();
        await b.WriteAsync(BuildRegistration(2, 55902, "Party-B", 30), ct);
        await ReadFrameAsync(b, ct);

        var parties = State<PartyTable>(host, "_parties");
        var members = State<ConcurrentDictionary<string, OnlineMember>>(host, "_members");
        members["Leader"] = new("Leader", 101, 0, 23);
        members["Member"] = new("Member", 201, 1, 30);
        members["Other"] = new("Other", 301, 1, 30);
        members["Fresh"] = new("Fresh", 401, 1, 30);

        // ---- party creation (0xA4/00). The native answers 216B snapshot first, then 12B. ----
        await a.WriteAsync(BuildPartyCreateFrame(101, "Alpha", "recruit", 1, 500, 100, 0, 0, 3), ct);
        byte[] alphaSnapshot = await ReadFrameAsync(a, ct);
        byte[] alphaAnswer = await ReadFrameAsync(a, ct);
        Assert(alphaSnapshot.Length == 216 && alphaSnapshot[3] == 0xA4 && alphaSnapshot[4] == 0x11,
            "EX-A0x create broadcasts the 216B member snapshot");
        Assert(alphaAnswer.Length == 12 && alphaAnswer[2] == 0xA4 && alphaAnswer[3] == 0x00 &&
               BinaryPrimitives.ReadInt32LittleEndian(alphaAnswer.AsSpan(8, 4)) == 0,
            "EX-A0x create answers 0 and creates the node");
        Assert(repository.PartyRenewaInserts == 1,
            "EX-A0x create writes the PartyRenewaInfo row the 0xA4/03/0x15 readers depend on (sub_14000E960:167-181)");

        PartyNode alpha = parties.FindByLeader("Alpha") ?? throw new InvalidOperationException("party Alpha was not created");
        Assert(alpha.MemberCount == 1 && alpha.Slots[0].State == 101,
            "EX-A0x the created node stores frame[4] as the leader number (native E960 dword[21])");

        // ---- EX-A06: the level gate uses the raw tolerance dword@52. ----
        await b.WriteAsync(BuildPartyJoinFrame(900, "Zeta", "Alpha", 101, 0, memberTail: 0x37), ct);
        byte[] tolerant = await ReadFrameAsync(b, ct);
        Assert(tolerant.Length == 68 && tolerant[3] == 0x02 &&
               BinaryPrimitives.ReadInt32LittleEndian(tolerant.AsSpan(8, 4)) == -3,
            "EX-A06 |100-101| > tolerance 0 refuses with -3 (the 200 fallback used to let it through)");

        await b.WriteAsync(BuildPartyJoinFrame(900, "Zeta", "Alpha", 100, -1, memberTail: 0x37), ct);
        byte[] negative = await ReadFrameAsync(b, ct);
        Assert(negative.Length == 68 && BinaryPrimitives.ReadInt32LittleEndian(negative.AsSpan(8, 4)) == -3,
            "EX-A06 a negative tolerance refuses even an exact level match (0 > -1)");

        // ---- EX-A06 positive + EX-A02: equal levels pass, and the 0x08 push carries node dword[21]. ----
        await b.WriteAsync(BuildPartyJoinFrame(900, "Zeta", "Alpha", 100, 0, memberTail: 0x37), ct);
        byte[] applicantNotice = await ReadFrameAsync(a, ct);
        byte[] joinAnswer = await ReadFrameAsync(b, ct);
        Assert(joinAnswer.Length == 68 && BinaryPrimitives.ReadInt32LittleEndian(joinAnswer.AsSpan(8, 4)) == 0,
            "EX-A06 |100-100| = 0 passes tolerance 0 and queues the applicant");
        Assert(applicantNotice.Length == 8 && applicantNotice[2] == 0xA4 && applicantNotice[3] == 0x08,
            "EX-A02 the applicant notice is the 8B C1 08 A4 08 push");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(applicantNotice.AsSpan(4, 4)) == 101,
            "EX-A02 [4..7] is the party node's leader number (101), not the frame name-tail u16 0x0237");
        Assert(repository.WaitPartyInsertCalls == 1,
            "EX-A01/A06 the queued applicant runs WZ_InsertWaitPartyMatching exactly once");

        // ---- EX-A07: the 68B answer's [12] is the recruit row's UsePassWord column. ----
        // Native layout (sub_140011620:374-384): [4..7] = frame u32@32, [8..11] = verdict,
        // [12] = v58 = v4 = the UsePassWord column, [13] = 0, [14..24] = the leader name. The
        // rewrite used to stamp the request's type byte@45 there, and GS copies [8..63] verbatim
        // into its EF/02 frame, so the client saw a byte that had nothing to do with the row.
        Assert(tolerant[12] == 0,
            "EX-A07 a refusal emitted BEFORE the PassWordInfo read carries the v4 initial 0 at [12] (-3 level gate)");
        repository.PartyUsePassWord = "1";
        repository.PartyPassWord = "1234";
        await b.WriteAsync(BuildPartyJoinFrame(902, "Probe1", "Alpha", 100, 0, memberTail: 0x37, password: "1234"), ct);
        byte[] probeNotice = await ReadFrameAsync(a, ct);
        byte[] columnAnswer = await ReadFrameAsync(b, ct);
        Assert(probeNotice.Length == 8 && BinaryPrimitives.ReadInt32LittleEndian(columnAnswer.AsSpan(8, 4)) == 0,
            "EX-A07 the password-matched join still queues and answers 0");
        Assert(columnAnswer.Length == 68 && columnAnswer[12] == 1,
            "EX-A07 [12] = the UsePassWord column value 1 (v58 = v4), never the request's type byte@45");

        await b.WriteAsync(BuildPartyJoinFrame(903, "Probe2", "Alpha", 100, 0, memberTail: 0x37, password: "zzzz"), ct);
        byte[] wrongPasswordAnswer = await ReadFrameAsync(b, ct);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(wrongPasswordAnswer.AsSpan(8, 4)) == -1 && wrongPasswordAnswer[12] == 1,
            "EX-A07 the wrong-password refusal is emitted AFTER the read, so its [12] keeps the column value 1");
        repository.PartyPassWord = string.Empty;

        repository.PartyUsePassWordColumnMissing = true;
        await b.WriteAsync(BuildPartyJoinFrame(904, "Probe3", "Alpha", 100, 0, memberTail: 0x37, password: "zzzz"), ct);
        _ = await ReadFrameAsync(a, ct);
        byte[] missingColumnAnswer = await ReadFrameAsync(b, ct);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(missingColumnAnswer.AsSpan(8, 4)) == 0 && missingColumnAnswer[12] == 0xFF,
            "EX-A07 a row without the UsePassWord column answers [12] = 0xFF (sub_140022730's -1), and -1 != 1 skips the password gate");
        repository.PartyUsePassWordColumnMissing = false;

        repository.MissingPartyPasswordInfo = true;
        await b.WriteAsync(BuildPartyJoinFrame(905, "Probe4", "Alpha", 100, 0, memberTail: 0x37), ct);
        byte[] failedReadAnswer = await ReadFrameAsync(b, ct);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(failedReadAnswer.AsSpan(8, 4)) == -2 && failedReadAnswer[12] == 0,
            "EX-A07 a failed PassWordInfo read refuses -2 and keeps [12] at the v4 initial 0");
        repository.MissingPartyPasswordInfo = false;
        repository.PartyUsePassWord = "1";

        // ---- EX-A01: AcceptType == 1 auto-accepts instead of queueing. ----
        repository.PartyAcceptType = "1";
        int waitInserts = repository.WaitPartyInsertCalls;
        await b.WriteAsync(BuildPartyJoinFrame(901, "Gamma", "Alpha", 100, 0, memberTail: 0x37, characterClass: 7), ct);
        byte[] leaderAuto = await ReadFrameAsync(a, ct);
        byte[] applicantAuto = await ReadFrameAsync(b, ct);
        byte[] leaderAutoSnapshot = await ReadFrameAsync(a, ct);
        byte[] applicantAutoSnapshot = await ReadFrameAsync(b, ct);
        Assert(leaderAuto.Length == 44 && leaderAuto[3] == 0x05 && leaderAuto[16] == 2 && leaderAuto[17] == 0,
            "EX-A01 auto-accept answers the LEADER with the 44B A4/05, [16]=2 and sendType 0");
        Assert(applicantAuto.Length == 44 && applicantAuto[16] == 2 && applicantAuto[17] == 1,
            "EX-A01 the applicant answer is the same 44B frame marked sendType 1");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(applicantAuto.AsSpan(4, 4)) == 0 &&
               BinaryPrimitives.ReadInt32LittleEndian(applicantAuto.AsSpan(8, 4)) == 101 &&
               BinaryPrimitives.ReadInt32LittleEndian(applicantAuto.AsSpan(12, 4)) == 901,
            "EX-A01 the auto-accept frame carries verdict 0, the node leader number and the applicant number");
        Assert(leaderAutoSnapshot.Length == 216 && applicantAutoSnapshot.Length == 216 &&
               BinaryPrimitives.ReadUInt32LittleEndian(leaderAutoSnapshot.AsSpan(8, 4)) == 2,
            "EX-A01 auto-accept re-broadcasts the 216B snapshot with the new member counted");
        Assert(repository.WaitPartyInsertCalls == waitInserts,
            "EX-A01 the auto-accept leg never inserts a wait row (native returns before 11620:341)");
        Assert(alpha.MemberCount == 2 && alpha.Slots[1].Name == "Gamma" && alpha.Slots[1].UserNumber == 100,
            "EX-A01 the applicant enters the first free slot with level@40 (not the A4/05 [44] field)");
        PartyNode alphaAfter = parties.FindByLeader("Alpha") ?? throw new InvalidOperationException("party Alpha was not created");
        Assert(alphaAfter.Slots[1].Connected == 1 && alphaAfter.Slots[1].State == 901,
            "EX-A01 the slot keeps the applicant's number and connected flag");
        repository.PartyAcceptType = "0";

        // ---- EX-A03: full party -> -2, already-in-a-party -> -4, both answered to both sides. ----
        await a.WriteAsync(BuildPartyCreateFrame(501, "Delta", "full", 1, 500, 77, 0, 0, 2), ct);
        _ = await ReadFrameAsync(a, ct); // snapshot
        _ = await ReadFrameAsync(a, ct); // 12B answer
        PartyNode delta = parties.FindByLeader("Delta")!;
        for (int slot = 1; slot < PartyNode.SlotCount; slot++)
        {
            delta.Slots[slot].Occupied = 1;
            delta.Slots[slot].Connected = 1;
            delta.Slots[slot].Name = "Filled" + slot;
            delta.Slots[slot].State = 700 + slot;
            delta.Slots[slot].UserNumber = 70 + slot;
        }

        delta.MemberCount = PartyNode.SlotCount;
        await a.WriteAsync(BuildPartyApproveFrame(501, "Delta", "Member", accept: 1, flag13: 0, silent: 0, level: 0, memberLevel: 60), ct);
        byte[] fullRequester = await ReadFrameAsync(a, ct);
        byte[] fullTarget = await ReadFrameAsync(b, ct);
        byte[] fullSnapshotA = await ReadFrameAsync(a, ct);
        Assert(fullRequester.Length == 44 && BinaryPrimitives.ReadInt32LittleEndian(fullRequester.AsSpan(4, 4)) == -2,
            "EX-A03 a full party answers -2 (native sub_14000E180:44-63), not the old -7");
        Assert(fullTarget.Length == 44 && fullTarget[17] == 1 &&
               BinaryPrimitives.ReadInt32LittleEndian(fullTarget.AsSpan(4, 4)) == -2,
            "EX-A03 the refusal also reaches the applicant with sendType 1");
        Assert(fullSnapshotA.Length == 216,
            "EX-A03 the refusal still re-broadcasts the roster snapshot to the leader slot");
        await AssertQuietAsync(second.Client, "EX-A03 the seeded filler slots have no route, so the applicant GS is quiet", ct);
        Assert(delta.MemberCount == PartyNode.SlotCount && delta.Slots[0].Name == "Delta",
            "EX-A03 the refused enqueue leaves the slots untouched");

        delta.Slots[2].Occupied = 0;
        delta.Slots[2].Connected = 0;
        delta.Slots[2].Name = string.Empty;
        delta.MemberCount = PartyNode.SlotCount - 1;
        await a.WriteAsync(BuildPartyApproveFrame(501, "Delta", "Other", accept: 1, flag13: 0, silent: 0, level: 0, memberLevel: 60), ct);
        byte[] acceptedRequester = await ReadFrameAsync(a, ct);
        byte[] acceptedTarget = await ReadFrameAsync(b, ct);
        byte[] acceptedSnapshotA = await ReadFrameAsync(a, ct);
        byte[] acceptedSnapshotB = await ReadFrameAsync(b, ct);
        Assert(acceptedRequester.Length == 44 && BinaryPrimitives.ReadInt32LittleEndian(acceptedRequester.AsSpan(4, 4)) == 0,
            "EX-A03 a free slot accepts with verdict 0");
        Assert(acceptedTarget.Length == 44 && acceptedTarget[17] == 1,
            "EX-A03 the accepted target receives its own 44B answer");
        Assert(acceptedSnapshotA.Length == 216 && acceptedSnapshotB.Length == 216 &&
               delta.FindSlot("Other") >= 0,
            "EX-A03 the accepted member lands in a slot and the snapshot reaches both servers");
        Assert(await WaitUntilAsync(() => repository.LastDeleteWaitPartyMatching == "Other", ct),
            "EX-A03 the accept leg deletes the applicant's wait row after the answers (102E0:319)");
        Assert(repository.SqlCalls.Any(call => call.Sql.Contains("PartyRenewalMemberList", StringComparison.Ordinal)
                && call.Parameters.Any(parameter => parameter.Name == "@name" && (string)parameter.Value == "Other")
                && call.Parameters.Any(parameter => parameter.Name == "@class" && Convert.ToInt32(parameter.Value) == 3)),
            "EX-A03 the accepted member's class comes from frame[49] (native 102E0:248), never from [48]");

        // "Other" now belongs to Delta; accepting it into Alpha must refuse with -4.
        await a.WriteAsync(BuildPartyApproveFrame(101, "Alpha", "Other", accept: 1, flag13: 0, silent: 0, level: 0, memberLevel: 60), ct);
        byte[] duplicateRequester = await ReadFrameAsync(a, ct);
        byte[] duplicateTarget = await ReadFrameAsync(b, ct);
        byte[] duplicateSnapshotA = await ReadFrameAsync(a, ct);
        byte[] duplicateSnapshotB = await ReadFrameAsync(b, ct);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(duplicateRequester.AsSpan(4, 4)) == -4,
            "EX-A03 a target already in ANY party is refused with -4 (sub_14000E180:40-41)");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(duplicateTarget.AsSpan(4, 4)) == -4 &&
               duplicateSnapshotA.Length == 216 && duplicateSnapshotB.Length == 216,
            "EX-A03 the -4 verdict reaches both sides with the snapshot and adds no second slot");
        Assert(alpha.FindSlot("Other") < 0,
            "EX-A03 the refused target never occupies a second party's slot");

        // ---- EX-A04: reject leg answers the applicant and re-pushes A4/04. ----
        int deletes = repository.DeleteWaitPartyMatchingCalls;
        await a.WriteAsync(BuildPartyApproveFrame(501, "Delta", "Member", accept: 0, flag13: 0, silent: 0, level: 0, memberLevel: 0), ct);
        byte[] rejectRequester = await ReadFrameAsync(a, ct);
        byte[] rejectTarget = await ReadFrameAsync(b, ct);
        byte[] rejectList = await ReadFrameAsync(a, ct);
        Assert(rejectRequester.Length == 44 && BinaryPrimitives.ReadInt32LittleEndian(rejectRequester.AsSpan(4, 4)) == 0 &&
               rejectRequester[17] == 0,
            "EX-A04 the requester gets the 44B refusal with verdict 0 and sendType 0");
        Assert(rejectTarget.Length == 44 && rejectTarget[17] == 1,
            "EX-A04 the online applicant gets the same frame with sendType 1 (102E0:186-189)");
        Assert(rejectList.Length == 220 && rejectList[3] == 0xA4 && rejectList[4] == 0x04,
            "EX-A04 the leader then receives the rebuilt 220B A4/04 applicant list (102E0:203)");
        // The accept legs delete *after* their answers, so the counter may still be moving here;
// poll instead of snapshotting a racing baseline.
        Assert(await WaitUntilAsync(
                () => repository.LastDeleteWaitPartyMatching == "Member"
                      && repository.DeleteWaitPartyMatchingCalls >= deletes + 1, ct),
            "EX-A04 the reject leg deletes exactly the applicant's wait row");

        // ---- EX-A05: flag13 creates the missing party from the approval frame. ----
        int renewaBeforeEpsilon = repository.PartyRenewaInserts;
        await a.WriteAsync(BuildPartyApproveFrame(555, "Epsilon", "Fresh", accept: 1, flag13: 1, silent: 0, level: 0, memberLevel: 66), ct);
        byte[] createRequester = await ReadFrameAsync(a, ct);
        byte[] createTarget = await ReadFrameAsync(b, ct);
        byte[] createSnapshotA = await ReadFrameAsync(a, ct);
        byte[] createSnapshotB = await ReadFrameAsync(b, ct);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(createRequester.AsSpan(4, 4)) == 0,
            "EX-A05 flag13 builds the missing party and then accepts (verdict 0)");
        Assert(createTarget.Length == 44 && createTarget[17] == 1,
            "EX-A05 the accepted member is answered on its own session");
        Assert(createSnapshotA.Length == 216 && createSnapshotB.Length == 216,
            "EX-A05 the created party broadcasts its snapshot");
        PartyNode? epsilon = parties.FindByLeader("Epsilon");
        Assert(epsilon is not null && epsilon.MemberCount == 2 && epsilon.Slots[0].State == 555,
            "EX-A05 the temporary node stores frame[4] as the leader number like sub_14000E960");
        Assert(repository.PartyRenewaInserts == renewaBeforeEpsilon + 1,
            "EX-A05 the create leg writes the PartyRenewaInfo row too");
        Assert(repository.WaitPartyInsertCalls == waitInserts,
            "EX-A05 the accepted member never adds a wait row");

        // ---- silent leg (0xA4/05 [14] != 0) still enqueues without any frame. ----
        int framesBeforeSilent = repository.PartyMemberCountUpdates;
        await a.WriteAsync(BuildPartyApproveFrame(555, "Epsilon", "Silent", accept: 1, flag13: 0, silent: 1, level: 0, memberLevel: 66), ct);
        Assert(await WaitUntilAsync(() => repository.PartyMemberCountUpdates > framesBeforeSilent, ct),
            "EX-A05/silent the silent approval still runs the member-count statement");
        await AssertQuietAsync(second.Client, "EX-A05/silent the silent leg sends nothing to the member GS", ct);
        await AssertQuietAsync(first.Client, "EX-A05/silent the silent leg sends nothing to the leader GS", ct);

        // ---- EX-A08: the 0xA4/00 -2 gate is (wait row) OR (node holds the name outside slot 0). ----
        // sub_140011FD0:69-98 ANDs two probes: v13 = "WZ_GetPartyMatchingWaitList <member> has no
        // row" and (F490's node missing OR its +96 slot-0 name == the member). -2 fires when that
        // AND is false. The rewrite used to refuse on `FindByMember != null || recruit-cache hit`,
        // which refused a leader's own refresh and let a queued applicant create a second party.
        int partiesBeforeRefresh = parties.Count;
        await a.WriteAsync(BuildPartyCreateFrame(771, "Refresh", "refresh", 1, 500, 100, 0, 0, 5), ct);
        byte[] refreshSnapshot1 = await ReadFrameAsync(a, ct);
        byte[] refreshAnswer1 = await ReadFrameAsync(a, ct);
        await a.WriteAsync(BuildPartyCreateFrame(772, "Refresh", "refresh", 1, 500, 100, 0, 0, 5), ct);
        byte[] refreshSnapshot2 = await ReadFrameAsync(a, ct);
        byte[] refreshAnswer2 = await ReadFrameAsync(a, ct);
        Assert(refreshSnapshot1.Length == 216 && refreshSnapshot2.Length == 216 &&
               BinaryPrimitives.ReadInt32LittleEndian(refreshAnswer1.AsSpan(8, 4)) == 0 &&
               BinaryPrimitives.ReadInt32LittleEndian(refreshAnswer2.AsSpan(8, 4)) == 0 &&
               BinaryPrimitives.ReadUInt32LittleEndian(refreshAnswer2.AsSpan(4, 4)) == 772,
            "EX-A08 a leader re-creating his own party is a refresh (11FD0:86-98: node+96 == self), not a -2");
        Assert(parties.Count == partiesBeforeRefresh + 1,
            "EX-A08 the refresh reuses the existing node instead of allocating a second one");

        await a.WriteAsync(BuildPartyCreateFrame(773, "Gamma", "g", 1, 500, 100, 0, 0, 6), ct);
        byte[] memberCreate = await ReadFrameAsync(a, ct);
        Assert(memberCreate.Length == 12 && BinaryPrimitives.ReadInt32LittleEndian(memberCreate.AsSpan(8, 4)) == -2,
            "EX-A08 a member holding slot 1..4 of somebody else's party is refused with -2 (node+96 != self)");

        repository.NoPartyWaitRow = false;
        await a.WriteAsync(BuildPartyCreateFrame(774, "Queued", "q", 1, 500, 100, 0, 0, 7), ct);
        byte[] queuedCreate = await ReadFrameAsync(a, ct);
        Assert(queuedCreate.Length == 12 && BinaryPrimitives.ReadInt32LittleEndian(queuedCreate.AsSpan(8, 4)) == -2,
            "EX-A08 a live WZ_GetPartyMatchingWaitList row for the member refuses the create with -2 before any write");
        repository.NoPartyWaitRow = true;
        Assert(parties.FindByLeader("Queued") is null,
            "EX-A08 the refused create allocates no party node");

        cancellation.Cancel();
        await running;
        Console.WriteLine(
            "PARTY REPAIR REGRESSION PASSED: auto-accept (EX-A01), A4/08 node number (EX-A02), approval gates -4/-2 (EX-A03), " +
            "reject re-push (EX-A04), flag13 temporary create (EX-A05), raw level tolerance (EX-A06), " +
            "A4/02 [12] = UsePassWord tri-state (EX-A07), A4/00 -2 gate = wait row | node slot-0 (EX-A08).");
    }

    /// <summary>0xA4/00 create shape, 84B: name@8, title@19, password@60, levels@66/68/70, flags@72-76.</summary>
    private static byte[] BuildPartyCreateFrame(
        ushort number, string name, string title, ushort minLevel, ushort maxLevel, ushort level,
        byte usePassWord, byte acceptType, byte characterClass)
    {
        byte[] frame = GapC1(84, 0xA4, 0x00);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), number);
        ExProtocol.WriteFixedString(frame.AsSpan(8, 10), name);
        ExProtocol.WriteFixedString(frame.AsSpan(19, 40), title);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(66, 2), minLevel);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(68, 2), maxLevel);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(70, 2), level);
        frame[72] = usePassWord;
        frame[73] = 1;
        frame[74] = acceptType;
        frame[75] = 0;
        frame[76] = characterClass;
        return frame;
    }

    /// <summary>
    /// 0xA4/02 join shape, 56B (GS <c>BuildPartyJoin</c>): own name@4, leader name@15 (its
    /// u16 tail at [23] is what the old A4/08 code mistook for the leader number), password@26
    /// (4 chars, 11620:333 reads frame[26..29]), number@32, level@40, class@44, type@45,
    /// tolerance dword@52.
    /// </summary>
    private static byte[] BuildPartyJoinFrame(
        ushort ownNumber, string ownName, string leaderName, int level, int tolerance,
        byte type = 0, byte memberTail = 0, byte characterClass = 0, string password = "")
    {
        byte[] frame = GapC1(56, 0xA4, 0x02);
        ExProtocol.WriteFixedString(frame.AsSpan(4, 10), ownName);
        ExProtocol.WriteFixedString(frame.AsSpan(15, 10), leaderName);
        frame[23] = memberTail;
        frame[24] = 0x02;
        ExProtocol.WriteFixedString(frame.AsSpan(26, 4), password);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(32, 4), ownNumber);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(36, 4), 9001);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(40, 4), level);
        frame[44] = characterClass;
        frame[45] = type;
        frame[46] = 0;
        frame[48] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(52, 4), tolerance);
        return frame;
    }

    /// <summary>
    /// 0xA4/05 approval shape, 52B (GS <c>BuildPartyApprove</c>): number@4, accept@12,
    /// flag13@13, silent@14, leader name@15, target name@26, level@40, memberLevel@44,
    /// class@48/@49.
    /// </summary>
    private static byte[] BuildPartyApproveFrame(
        ushort number, string leaderName, string targetName, byte accept, byte flag13, byte silent,
        int level, int memberLevel)
    {
        byte[] frame = GapC1(52, 0xA4, 0x05);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), number);
        frame[12] = accept;
        frame[13] = flag13;
        frame[14] = silent;
        ExProtocol.WriteFixedString(frame.AsSpan(15, 10), leaderName);
        ExProtocol.WriteFixedString(frame.AsSpan(26, 10), targetName);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(40, 4), level);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(44, 4), memberLevel);
        // Historical/native GS shape (BuildPartyApprove before GS-EX16): class at [48], [49] = 0.
        // GS now writes class to both [48] and [49] (GS-EX16), but this frame keeps the divergent
        // bytes so the bench still proves EX-A03 reads [49] (native 102E0:248), not [48].
        frame[48] = 0;
        frame[49] = 3;
        return frame;
    }
}