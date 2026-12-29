using System.Buffers.Binary;
using MuServer.Protocol;

namespace MuServer.EXDataServer;

/// <summary>
/// The 0xA4 family (party matching), fifteen sub codes (sub_140003FC0:208-359).
///
/// This family is the party-matching BACKEND, not a friend table: every handler lives in
/// PartyMatching.cpp and touches PartyRenewaInfo / T_PartyMatchingRecruitInfo /
/// WZ_*PartyMatching* only (复查卷 C §二 correction of ledger #231).
///
/// State model: <see cref="PartyTable"/> mirrors ::lpMem (the party list the F490/F570/FB90
/// trio walks) and <see cref="WaitMatchingTable"/> mirrors the wait-party rows whose
/// authoritative copy is SQL. Frames go out BARE (sub_140023AA0), never through the 0xE1
/// tunnel - the party family is an outer head.
/// </summary>
internal sealed partial class EXDataServerHost
{
    private long _unknownPartySyncs;
    internal long UnknownPartySyncs => Interlocked.Read(ref _unknownPartySyncs);
    private async ValueTask HandlePartyMatchingFamilyAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        int subOffset = ExProtocol.SubHeadOffset(frame.Raw[0]);
        byte sub = frame.Raw.Length > subOffset ? frame.Raw[subOffset] : (byte)0xFF;
        switch (sub)
        {
            case 0x00:
                await HandlePartyCreateAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x01:
                await HandlePartyListAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x02:
                await HandlePartyJoinAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x03:
                await HandlePartyDetailAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x04:
                await HandlePartyMemberListAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x05:
                await HandlePartyApproveAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x06:
                await HandlePartyCancelAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x07:
                await HandlePartyChangeLeaderAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x11:
                await HandlePartySnapshotRequestAsync(frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x12:
                await HandlePartySyncAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x13:
                await HandlePartyMemberOfflineAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x15:
                await HandlePartyRecruitInfoAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x16:
                await HandlePartyInviteFriendAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x17:
                await HandlePartyFriendInfoAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x18:
                await HandlePartyCharacterForwardAsync(frame, cancellationToken).ConfigureAwait(false);
                break;
            default:
                // The 0xA4 case has no default branch in the native either (FC0:356-357).
                break;
        }
    }

    // ------------------------------------------------------------------
    // 0x00 create (sub_140011FD0)
    // ------------------------------------------------------------------

    /// <summary>
    /// Verdicts (sub_140011FD0:130-139): 0 created, -1 the insert/PartyRenewaInfo write failed,
    /// -2 refused by the gate below (wait row for the member, or the name sits in slot 1..4 of
    /// somebody else's party). A leader re-creating his own party is NOT refused - the native
    /// treats it as a refresh.
    /// </summary>
    private async ValueTask HandlePartyCreateAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyCreateRequest request = ExProtocol.ParsePartyCreate(frame.Raw);
        uint echo = ExProtocol.PartyEcho(frame.Raw);
        if (request.Name.Length == 0)
        {
            await SendBareAsync(connection, ExProtocol.BuildPartyCreateAnswer(echo, -1), cancellationToken).ConfigureAwait(false);
            return;
        }

        // EX-A08 (sub_140011FD0:69-98): -2 ⇔ (a WZ_GetPartyMatchingWaitList row for the MEMBER
        // name exists) OR (sub_14000F490 finds a node holding the name in any of its five slots
        // AND that node's slot 0 - the leader name at +96 - is somebody else). The two legs are
        // ANDed into the native's `v16`, so:
        //   * a leader whose own node exists and who holds no wait row passes — the native
        //     re-creates/refreshes (it re-runs the 13-arg INSERT and E960);
        //   * a non-leader member of an existing party is refused with -2 (slot 0 is not him);
        //   * an applicant sitting in the wait list with no party node is refused with -2 — the
        //     old in-memory recruit cache (_waitMatching, keyed by LEADER) never saw that row.
        IReadOnlyList<IReadOnlyDictionary<string, string>> ownWaitRows = await _repository
            .QueryAsync(
                "EXEC WZ_GetPartyMatchingWaitList @name",
                cancellationToken,
                ("@name", request.Name))
            .ConfigureAwait(false);
        PartyNode? existing = _parties.FindByMember(request.Name);
        if (ownWaitRows.Count > 0 ||
            (existing is not null && !string.Equals(existing.LeaderName, request.Name, StringComparison.OrdinalIgnoreCase)))
        {
            await SendBareAsync(connection, ExProtocol.BuildPartyCreateAnswer(echo, -2), cancellationToken).ConfigureAwait(false);
            return;
        }

        PartyNode party = _parties.CreateOrGet(request.Name);
        party.Slots[0].ConnSlot = connection.Id;
        party.Slots[0].LocalIndex = ResolveServer(connection.Id).StateByte;
        party.Slots[0].State = (int)request.Number;
        party.Slots[0].UserNumber = request.Level;

        // N-4 fix - the native EXEC carries 13 arguments (sub_140014770:107-122), one per DDL
        // parameter of [dbo].[WZ_InsertPartyMatchingList]. The call-site machine code at
        // 0x1400121C8-0x14001222B (S21-EXDataServer/docs/evidence/repair35/party-create-callsite.asm) pins every value source: MinLevel u16@66 / MaxLevel u16@68
        // (both capped at 32000, 14770:36-40), CurMemberCount@73, UsePassWord@72,
        // AcceptType@74, LeaderChannel = ServerCode+1 (Code60=1 servers report 201, 11FD0:65-68),
        // GensType@75, LeaderLevel u16@70, LeaderClass@76 and nEnergyFaryEssentials u16@78
        // (passed as != 0). The previous 5-argument EXEC failed on the real DDL with
        // "expects parameter ... not supplied", so every 0xA4/00 create dropped its row.
        GameServerEntry createServer = ResolveServer(connection.Id);
        int leaderChannel = (createServer.Code60 == 1 ? 200 : createServer.StateByte) + 1;
        int createResult = await _repository
            .ExecuteAsync(
                "EXEC WZ_InsertPartyMatchingList @leaderName, @title, @passWord, @minLevel, @maxLevel, " +
                "@curMemberCount, @usePassWord, @acceptType, @leaderChannel, @gensType, @leaderLevel, @leaderClass, @nEnergyFaryEssentials",
                cancellationToken,
                ("@leaderName", request.Name),
                ("@title", request.Title),
                ("@passWord", request.PassWord),
                ("@minLevel", Math.Min(request.MinLevel, (ushort)32000)),
                ("@maxLevel", Math.Min(request.MaxLevel, (ushort)32000)),
                ("@curMemberCount", (int)request.CurMemberCount),
                ("@usePassWord", (int)request.UsePassWord),
                ("@acceptType", (int)request.AcceptType),
                ("@leaderChannel", leaderChannel),
                ("@gensType", (int)request.GensType),
                ("@leaderLevel", (int)request.Level),
                ("@leaderClass", (int)request.Class),
                ("@nEnergyFaryEssentials", request.EnergyFairyEssentials != 0 ? 1 : 0))
            .ConfigureAwait(false);

        // sub_14000E960:147-186 - the leader's PartyRenewalMemberList row is upserted FIRST
        // (sub_140015D40), then the PartyRenewaInfo row (INSERT when absent, otherwise the
        // CreateDate UPDATE) and the LastUseDateTime stamp. The old code claimed this in the
        // comment but only ran the member row, so every created party was missing its
        // PartyRenewaInfo record and 0xA4/15 (T_PartyMatchingRecruitInfo) / 0xA4/03 kept
        // answering "no row" for a party that in fact existed.
        await UpsertPartyMemberRowAsync(request.Name, request.Level, request.Class, request.Name, cancellationToken)
            .ConfigureAwait(false);
        await WritePartyRenewaInfoAsync(request.Name, cancellationToken).ConfigureAwait(false);

        _waitMatching.Upsert(new WaitMatchingEntry
        {
            LeaderName = request.Name,
            Title = request.Title,
            MemberCount = 1,
        });

        _log.Info($"[PMATCHING][CreateParty]Leader:{request.Name} TotalPartyCnt:{_parties.Count} - Success");
        await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);
        await SendBareAsync(
            connection,
            ExProtocol.BuildPartyCreateAnswer(echo, createResult < 0 ? -1 : 0),
            cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x01 waiting list page (sub_140010EE0)
    // ------------------------------------------------------------------

    private async ValueTask HandlePartyListAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyListRequest request = ExProtocol.ParsePartyList(frame.Raw);

        // The native picks one of three query helpers by request type (13A90 all / 13E40 level
        // band / 14210 by name), each of which pages with a fixed size of 6.
        const int pageSize = ExProtocol.PartyListEntries;
        uint page = ReadU32(frame.Raw, 8);
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = request.Filter switch
        {
            >= 2 => await _repository.QueryAsync(
                "EXEC WZ_GetPartyMatchingListJoinAble @level, @class, @gens, @page, @count",
                cancellationToken,
                ("@level", ReadU32(frame.Raw, 16)),
                ("@class", (int)request.CharacterClass),
                ("@gens", (int)request.GensType),
                ("@page", page),
                ("@count", pageSize)).ConfigureAwait(false),
            1 => await _repository.QueryAsync(
                "EXEC WZ_GetPartyMatchingListKeyword @page, @count, @keyword",
                cancellationToken,
                ("@page", page),
                ("@count", pageSize),
                ("@keyword", request.Name)).ConfigureAwait(false),
            _ => await _repository.QueryAsync(
                "EXEC WZ_GetPartyMatchingList @page, @count",
                cancellationToken,
                ("@page", page),
                ("@count", pageSize)).ConfigureAwait(false),
        };

        IReadOnlyList<IReadOnlyDictionary<string, string>> totals = request.Filter <= 1
            ? await _repository.QueryAsync("EXEC WZ_GetPartyMatchingListCount", cancellationToken).ConfigureAwait(false)
            : await _repository.QueryAsync(
                "EXEC WZ_GetPartyMatchingListJoinAbleTotalCount @level, @class, @gens",
                cancellationToken, ("@level", ReadU32(frame.Raw, 16)),
                ("@class", (int)request.CharacterClass), ("@gens", (int)request.GensType)).ConfigureAwait(false);
        int total = totals.Count == 0 ? 0 : ColumnInt(totals[0], request.Filter <= 1 ? "Count" : "nCount");

        var entries = new List<ExProtocol.PartyListEntry>(ExProtocol.PartyListEntries);
        foreach (IReadOnlyDictionary<string, string> row in rows)
        {
            entries.Add(new ExProtocol.PartyListEntry(
                Column(row, "PartyLeaderName"),
                Column(row, "Title"),
                (byte)ColumnInt(row, "GensType"),
                (byte)ColumnInt(row, "UsePassWord"),
                (byte)ColumnInt(row, "CurMemberCount"),
                (ushort)ColumnInt(row, "MinLevel"),
                (ushort)ColumnInt(row, "MaxLevel")));
            if (entries.Count >= ExProtocol.PartyListEntries)
            {
                break;
            }
        }

        await SendBareAsync(
            connection,
            ExProtocol.BuildPartyListAnswer(entries.ToArray(), ExProtocol.PartyEcho(frame.Raw), page, total > 0 ? (total + 5) / 6 : 0),
            cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x02 join (sub_140011620)
    // ------------------------------------------------------------------

    /// <summary>
    /// Refusal order follows sub_140011620 exactly: level gap above the request's tolerance
    /// (-3, :113-157, needs the party node and is skipped without one), requester already in a
    /// party or already holding a wait row (-4, :94-110 + :169-173), then the legs split -
    /// random (Type != 0, :175-280): no candidate → -3 (:183-188), PassWordInfo read, -7 gate,
    /// AcceptType==1 would auto-accept (sub_1400127D0, recorded as pending) and the insert runs
    /// with or without a party node (:278-280); direct (:282-360): PassWordInfo read first,
    /// self-join → -5 (:315-318), PassWordInfo miss or no in-memory party → -2 (:320-323),
    /// -7 gate (:326-330), wrong password answers the untouched v8 initial -1 (:93/:331-336).
    /// The -7 gate counts the WAITING APPLICANTS (sub_1400145D0, hard cap 10), not members.
    /// </summary>
    private async ValueTask HandlePartyJoinAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyJoinRequest request = ExProtocol.ParsePartyJoin(frame.Raw);
        // 11620:75 - v3 = frame[45]; nonzero selects the random leg (:175) else the direct one.
        bool randomLeg = request.Type != 0;

        // 11620:113-157 - the gap gate needs the party node; a join whose frame leader has no
        // node skips it (the random leg re-finds the node after the pick, :198-214).
        // EX-A06: the native compares the raw dword@52 against |lowestLevel - level| and nothing
        // else - no default of 200 for a zero/negative tolerance, no skip when either side is 0,
        // and slot 0 (the leader, always occupied) always takes part in the minimum:
        //   v19 = lpMem[27]; if (lpMem[30] && lpMem[38] < v19) ... ; v22 = |v19 - v17|;
        //   if (v22 > *(DWORD*)(a2+52)) v8 = -3;
        // A tolerance of 0 therefore admits equal levels and refuses every other gap; a
        // negative tolerance refuses even an exact match, exactly as the native does.
        PartyNode? party = _parties.FindByLeader(request.LeaderName);
        if (party is not null)
        {
            int lowestLevel = party.Slots
                .Select((slot, index) => (slot, index))
                .Where(static pair => pair.index == 0 || pair.slot.Occupied != 0)
                .Select(static pair => pair.slot.UserNumber)
                .DefaultIfEmpty(0)
                .Min();
            int tolerance = request.LevelTolerance;
            if (Math.Abs(lowestLevel - request.Level) > tolerance)
            {
                // EX-A07: this refusal precedes the PassWordInfo read, so the native still carries
                // the v4 initial (0) at [12].
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildPartyJoinAnswer(request, -3, 0),
                    cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        // 11620:94-110 + :169-173 - -4 is "the requester is not a valid applicant": already in
        // a party (sub_14000F490) or already holding a wait row. The wait-row probe is
        // WZ_GetPartyMatchingWaitList keyed by the MEMBER name - the leader-keyed recruit cache
        // (_waitMatching) is a different table and must not stand in for it.
        if (_parties.FindByMember(request.Name) is not null)
        {
            // EX-A07: still before any PassWordInfo read, so [12] = the v4 initial 0.
            await SendBareAsync(
                connection,
                ExProtocol.BuildPartyJoinAnswer(request, -4, 0),
                cancellationToken).ConfigureAwait(false);
            return;
        }
        IReadOnlyList<IReadOnlyDictionary<string, string>> ownWaitRows = await _repository
            .QueryAsync(
                "EXEC WZ_GetPartyMatchingWaitList @name",
                cancellationToken,
                ("@name", request.Name))
            .ConfigureAwait(false);
        if (ownWaitRows.Count > 0)
        {
            await SendBareAsync(
                connection,
                ExProtocol.BuildPartyJoinAnswer(request, -4, 0),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        PartyPasswordInfo? recruit;
        if (randomLeg)
        {
            // Random leg (11620:175-280): no candidate refuses with -3 (:183-188). The picked
            // party needs no node - the native still inserts and answers 0 (:278-280), skipping
            // only the leader notice (:362). The DDL picks UsePassWord = 0 rows only, so the
            // password check below never fires on this leg.
            IReadOnlyList<IReadOnlyDictionary<string, string>> random = await _repository.QueryAsync(
                "EXEC WZ_GetPartyMatchingRandom @level, @class, @gens", cancellationToken,
                ("@level", request.Level), ("@class", frame.Raw.Length > 44 ? frame.Raw[44] : 0),
                ("@gens", frame.Raw.Length > 46 ? frame.Raw[46] : 0)).ConfigureAwait(false);
            if (random.Count == 0)
            {
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildPartyJoinAnswer(request, -3, 0),
                    cancellationToken).ConfigureAwait(false);
                return;
            }
            request = request with { LeaderName = Column(random[0], "PartyLeaderName") };
            party = _parties.FindByLeader(request.LeaderName);
            // 11620:215-236 - the PassWordInfo read feeds UsePassWord/AcceptType; a miss leaves
            // the defaults and this leg proceeds (the -2 refusal is direct-leg only).
            recruit = await LoadPartyPasswordInfoAsync(request.LeaderName, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Direct leg (11620:282-360): the PassWordInfo read comes first; its failure sets
            // the v48 flag consumed by the -2 gate below.
            recruit = await LoadPartyPasswordInfoAsync(request.LeaderName, cancellationToken).ConfigureAwait(false);

            // 11620:315-318 - joining one's own party refuses with -5, ahead of the -2 gate.
            if (string.Equals(request.LeaderName, request.Name, StringComparison.Ordinal))
            {
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildPartyJoinAnswer(request, -5, recruit?.UsePassWord ?? 0),
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            // 11620:320-323 - "password info query failed OR no in-memory party" → -2
            // (was -1; the initial v8 is not the no-team verdict). EX-A07: a failed read leaves
            // v4 at 0, while a successful one already carries the column into [12].
            if (recruit is null || party is null)
            {
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildPartyJoinAnswer(request, -2, recruit?.UsePassWord ?? 0),
                    cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        // 11620:238-241 / :326-330 - the -7 gate counts the WAITING APPLICANTS through
        // sub_1400145D0 (WZ_GetPartyMatchingWaitListForLeader, hard cap 10 rows), NOT the
        // party's member count; a party of five never reaches it.
        IReadOnlyList<IReadOnlyDictionary<string, string>> applicants = await _repository
            .QueryAsync(
                "EXEC WZ_GetPartyMatchingWaitListForLeader @leader",
                cancellationToken,
                ("@leader", request.LeaderName))
            .ConfigureAwait(false);
        if (applicants.Count >= 10)
        {
            await SendBareAsync(
                connection,
                ExProtocol.BuildPartyJoinAnswer(request, -7, recruit?.UsePassWord ?? 0),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        // 11620:331-336 - a wrong password falls through to LABEL_105 with the v8 initial, so
        // the answer is -1 (not -3). The native compares the DB PassWord truncated to 4 chars
        // (strncpy_s 5/4) against the frame's [26..29]. The random leg (v3 != 0) never runs this
        // compare - 11620 reads the column there but only uses AcceptType/Title (:216-235).
        // EX-A07: the gate is `v4 == 1`, and v4 is exactly the byte [12] carries here, so this
        // refusal answers with the column value (1) rather than a placeholder.
        if (!randomLeg && recruit is not null && recruit.Value.UsePassWord == 1)
        {
            PartyPasswordInfo info = recruit.Value;
            string storedPassword = info.PassWord.Length <= 4 ? info.PassWord : info.PassWord[..4];
            if (!string.Equals(request.Password, storedPassword, StringComparison.Ordinal))
            {
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildPartyJoinAnswer(request, -1, info.UsePassWord),
                    cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        // EX-A01 (sub_140011620:245-257 / :339-340 → LABEL_64): AcceptType == 1 means the recruit
        // row auto-accepts. Both legs jump to sub_1400127D0 (leader, applicant, number@32,
        // session, level@40, class@44, byte@48) and RETURN - no wait row is inserted and no
        // 0x08 notice is sent. The applicant is added straight away, the party is told, and the
        // snapshot is rebroadcast from inside that call. A refused auto-accept (-1/-2) still
        // answers 68B from the outer LABEL_105, so [12] keeps the column value.
        if (recruit is not null && recruit.Value.AcceptType == 1)
        {
            await AutoAcceptPartyJoinAsync(connection, frame, request, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // N-5 fix (sub_140011620:340-349): the native's EXEC is
        // `WZ_InsertWaitPartyMatching '%s','%s',%d,%d,%d,%d,%d` with the value sources
        // Class = byte@44, MemberLevel = i32@40, MemberDBNumber = i32@36, JoinType = 0 and the
        // trailing byte = req[48] - NOT the recruit row's levels. Both the binary and this
        // rewrite pass 7 arguments while the shipped DDL declares 6
        // (@PartyLeaderName,@MemberName,@Class,@MemberLevel,@MemberDBNumber,@JoinType): the
        // binary is ahead of the script, which is a DDL-version gap, not a rewrite defect.
        await _repository
            .ExecuteAsync(
                "EXEC WZ_InsertWaitPartyMatching @leader, @member, @class, @memberLevel, @memberDbNumber, @joinType, @extra",
                cancellationToken,
                ("@leader", request.LeaderName),
                ("@member", request.Name),
                ("@class", frame.Raw.Length > 44 ? frame.Raw[44] : 0),
                ("@memberLevel", request.Level),
                ("@memberDbNumber", ReadI32(frame.Raw, 36)),
                ("@joinType", 0),
                ("@extra", frame.Raw.Length > 48 ? frame.Raw[48] : 0))
            .ConfigureAwait(false);

        // EX-A02 (sub_140011620:363-372): the 8B applicant notice is gated on the LEADER SLOT's
        // Occupied+Connected pair (`lpMem[19] && lpMem[20]`), carries the slot's dword[21] as a
        // full 32-bit recipient, and an out-of-range leader session makes the native return
        // without even answering the applicant (`if ((unsigned)n0x13 > 0x13) return;`).
        PartySlot? leader = party?.Slots[0];
        if (leader is not null && leader.Occupied != 0 && leader.Connected != 0)
        {
            if (leader.ConnSlot < 0 || leader.ConnSlot >= MaxConnections)
            {
                return;
            }

            await SendBareToSlotAsync(
                leader.ConnSlot,
                ExProtocol.BuildPartyApplicantNotify(unchecked((uint)leader.State)),
                cancellationToken).ConfigureAwait(false);
        }

        await SendBareAsync(
            connection,
            ExProtocol.BuildPartyJoinAnswer(request, 0, recruit?.UsePassWord ?? 0),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// sub_1400127D0 - the AcceptType==1 auto-accept leg of 0xA4/02.
    ///
    /// Decoded order (S21 shard_000.json):
    ///   1. both names empty → return; an applicant without an online node is materialised from
    ///      frame dword@32 with the session's own state byte (:30-38 - the same convenience the
    ///      silent 0xA4/05 leg has);
    ///   2. the party is resolved by LEADER name; when it is absent the native emits ONE 44B
    ///      0xA4/05 to the applicant with result -1, sendType 1 and leader number -1, then
    ///      returns without any snapshot (:59-63/LABEL_10);
    ///   3. otherwise sub_14000E180 runs the real enqueue with level = dword@40, class =
    ///      byte@44 and the helper flag = byte@48 (NOT the 0xA4/05 [44]/[49] pair), and the
    ///      member count is rewritten unless the verdict is -1/-2 (:70-97);
    ///   4. the 44B answer is sent to the LEADER's session first (sendType 0) and to the
    ///      applicant second (sendType 1), both only while the party's helper switch
    ///      (`node+8`) is 0 (:99-113);
    ///   5. the 216B snapshot is always rebroadcast (:115).
    /// </summary>
    private async ValueTask AutoAcceptPartyJoinAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        ExProtocol.PartyJoinRequest request,
        CancellationToken cancellationToken)
    {
        if (request.LeaderName.Length == 0 || request.Name.Length == 0)
        {
            return;
        }

        OnlineMember? applicant = Find(request.Name);
        int memberNumber = applicant?.Number ?? unchecked((int)ReadU32(frame.Raw, 32));
        byte memberState = applicant?.State ?? ResolveServer(connection.Id).StateByte;
        int memberRoute = applicant?.ConnIndex ?? connection.Id;

        PartyNode? party = _parties.FindByLeader(request.LeaderName);
        if (party is null)
        {
            if (memberRoute >= 0 && memberRoute < MaxConnections)
            {
                await SendBareToSlotAsync(
                    memberRoute,
                    ExProtocol.BuildPartyAutoAcceptAnswer(-1, -1, memberNumber, 1, request.Name),
                    cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        int leaderNumber = party.Slots[0].State;
        int verdict = await EnqueuePartyMemberAsync(
            party,
            request.Name,
            memberNumber,
            request.Level,
            frame.Raw.Length > 44 ? frame.Raw[44] : 0,
            memberRoute,
            memberState,
            helperRequested: frame.Raw.Length > 48 && frame.Raw[48] == 1,
            cancellationToken).ConfigureAwait(false);

        if (verdict != -2 && verdict != -1)
        {
            await _repository
                .ExecuteAsync(
                    "EXEC WZ_UpdatePartyMatchingMemberCount @leader, @count",
                    cancellationToken,
                    ("@leader", party.LeaderName),
                    ("@count", party.MemberCount)).ConfigureAwait(false);
        }

        if (party.HelperSwitch == 0)
        {
            int leaderRoute = party.Slots[0].ConnSlot;
            if (leaderRoute >= 0 && leaderRoute < MaxConnections)
            {
                await SendBareToSlotAsync(
                    leaderRoute,
                    ExProtocol.BuildPartyAutoAcceptAnswer(verdict, leaderNumber, memberNumber, 0, request.Name),
                    cancellationToken).ConfigureAwait(false);
            }

            if (memberRoute >= 0 && memberRoute < MaxConnections)
            {
                await SendBareToSlotAsync(
                    memberRoute,
                    ExProtocol.BuildPartyAutoAcceptAnswer(verdict, leaderNumber, memberNumber, 1, request.Name),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x03 party detail (sub_1400111D0)
    // ------------------------------------------------------------------

    /// <summary>
    /// N-2/N-6 fix - the frame is SQL-driven exactly like sub_140011D0:49-113:
    ///   1. <c>EXEC WZ_GetPartyMatchingWaitList '%s'</c> (N-6: the proc had ZERO call points)
    ///      drives the result i32 (-1 default, 0 on a row), the [13..22] LeaderName and the
    ///      [67] JoinType (-1 when the column is missing);
    ///   2. the in-memory user-table state byte (+872) of the wait row's leader drives [12];
    ///   3. <c>EXEC WZ_GetPartyMatchingPassWordInfo '%s'</c> queried with the WAIT ROW's
    ///      LeaderName (111D0:59,89) drives Title@26, UsePassWord@24 and GensType@25 (-1 when
    ///      the column is missing). Reused verbatim by the 0x17 borrow leg (12F40:104-109).
    /// </summary>
    private async ValueTask<byte[]> BuildPartyDetailFrameAsync(
        string queryName,
        uint echo,
        CancellationToken cancellationToken)
    {
        int result = -1;
        string waitLeader = string.Empty;
        int joinType = -1;
        IReadOnlyList<IReadOnlyDictionary<string, string>> waitRows = await _repository
            .QueryAsync("EXEC WZ_GetPartyMatchingWaitList @leader", cancellationToken, ("@leader", queryName))
            .ConfigureAwait(false);
        if (waitRows.Count > 0)
        {
            result = 0;
            waitLeader = Column(waitRows[0], "LeaderName");
            joinType = ColumnIntSentinel(waitRows[0], "JoinType");
        }

        // 111D0:68-87 - the leader state comes from the online user table keyed by the wait
        // row's LeaderName; no row (or no node) leaves 0xFF on the wire.
        byte leaderState = 0xFF;
        if (waitRows.Count > 0 && Find(waitLeader) is { } leaderNode)
        {
            leaderState = leaderNode.State;
        }

        byte usePassWord = 0xFF;
        byte gensType = 0xFF;
        string title = string.Empty;
        IReadOnlyList<IReadOnlyDictionary<string, string>> passwordRows = await _repository
            .QueryAsync(
                "EXEC WZ_GetPartyMatchingPassWordInfo @leader",
                cancellationToken,
                ("@leader", waitLeader))
            .ConfigureAwait(false);
        if (passwordRows.Count > 0)
        {
            title = Column(passwordRows[0], "Title");
            usePassWord = unchecked((byte)ColumnIntSentinel(passwordRows[0], "UsePassWord"));
            gensType = unchecked((byte)ColumnIntSentinel(passwordRows[0], "GensType"));
        }

        return ExProtocol.BuildPartyDetailAnswer(waitLeader, result, echo, leaderState, usePassWord, gensType, title, (byte)joinType);
    }

    private async ValueTask HandlePartyDetailAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyDetailRequest request = ExProtocol.ParsePartyDetail(frame.Raw);
        byte[] answer = await BuildPartyDetailFrameAsync(request.LeaderName, ExProtocol.PartyEcho(frame.Raw), cancellationToken)
            .ConfigureAwait(false);
        await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x04 leader member list (sub_1400114D0)
    // ------------------------------------------------------------------

    private async ValueTask HandlePartyMemberListAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyMemberListRequest request = ExProtocol.ParsePartyMemberList(frame.Raw);
        await SendPartyWaitMemberListAsync(connection.Id, ExProtocol.PartyEcho(frame.Raw), request.LeaderName, cancellationToken)
            .ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x05 join approval (sub_1400102E0)
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_1400102E0 - the 0xA4/05 approval handler, decoded gate by gate.
    ///
    /// <para><b>[12] == 1</b> accepts, <b>[14] != 0</b> is the silent leg (enqueue only, no
    /// answer/snapshot, 102E0:320-358). [13] == 1 without an in-memory party node creates the
    /// party first (sub_14000E960, :223-234) and then continues with the same acceptance
    /// (EX-A05).</para>
    ///
    /// <para>EX-A03 - the accept leg used to skip two of sub_14000E180's gates: a target that
    /// already sits in ANY party must be refused with <b>-4</b> (:40-41) and a party whose five
    /// slots are all occupied with <b>-2</b> (:44-63), not the local -7. Both verdicts still
    /// answer the requester and the target and re-broadcast the snapshot (:305-310).</para>
    ///
    /// <para>EX-A04 - the reject leg answers the requester (result 0, sendType 0), answers the
    /// ONLINE applicant through its own session (sendType 1), deletes the applicant's wait row
    /// and then re-pushes the leader's 0xA4/04 applicant list (:165-204). The old code only did
    /// the delete and the requester answer.</para>
    /// </summary>
    private async ValueTask HandlePartyApproveAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyApproveRequest request = ExProtocol.ParsePartyApprove(frame.Raw);
        // 102E0:78-79 returns without SQL or a reply if either name is empty.
        if (string.IsNullOrEmpty(request.Name) || string.IsNullOrEmpty(request.Target))
        {
            return;
        }

        // 102E0:84-94 - the target's user node is materialised from dword@8 when [14] == 1, and
        // every later leg keys on that node (:104-111/:126-149).
        OnlineMember? target = Find(request.Target);
        if (target is null && request.Silent && frame.Raw.Length >= 12)
        {
            byte state = _servers.TryGetValue(connection.Id, out GameServerEntry? source) ? source.StateByte : (byte)0;
            target = new OnlineMember(request.Target, unchecked((ushort)ReadU32(frame.Raw, 8)), connection.Id, state);
            _members.TryAdd(request.Target, target);
        }

        // The silent leg is a separate native path: it ignores [12], doesn't query or delete the
        // wait row, passes helper=0 to E180, and never sends any answer/snapshot (:320-358).
        if (request.Silent)
        {
            await SilentApproveAsync(connection, frame, request, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 102E0:151-160 + :312-318 - standard leg without an online target node: answer -1 to the
        // requester and still delete the applicant's wait row (the delete sits outside the
        // if/else at :319).
        if (target is null)
        {
            await SendBareAsync(
                connection,
                ExProtocol.BuildPartyApproveAnswer(request, -1, 0),
                cancellationToken).ConfigureAwait(false);
            await _repository.DeleteWaitPartyMatchingAsync(request.Target, cancellationToken).ConfigureAwait(false);
            return;
        }

        int targetNumber = target.Number;
        int targetRoute = target.ConnIndex;
        PartyNode? party = _parties.FindByLeader(request.Name);

        if (request.Accept != 1)
        {
            // :165-204 - reject: requester answer, online-applicant answer, wait-row delete and
            // the borrowed 0xA4/04 re-push (echo frame[4], leader name frame[15..24]).
            await SendBareAsync(
                connection,
                ExProtocol.BuildPartyApproveAnswer(request, 0, 0, targetNumber),
                cancellationToken).ConfigureAwait(false);
            if (party is not null && targetRoute >= 0 && targetRoute < MaxConnections)
            {
                await SendBareToSlotAsync(
                    targetRoute,
                    ExProtocol.BuildPartyApproveAnswer(request, 0, 1, targetNumber),
                    cancellationToken).ConfigureAwait(false);
            }

            await _repository.DeleteWaitPartyMatchingAsync(request.Target, cancellationToken).ConfigureAwait(false);
            await SendPartyWaitMemberListAsync(connection.Id, request.Number, request.Name, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // EX-A05 (:223-234) - flag 13 with no node: sub_14000E960 creates it from the approval
        // frame (state = this session's server byte, number = frame[4], level = frame[40],
        // class = frame[48]) and the acceptance continues below.
        if (party is null && request.Flag13 == 1)
        {
            party = await CreatePartyFromApprovalAsync(connection, frame, request, cancellationToken)
                .ConfigureAwait(false);
        }

        if (party is null)
        {
            // :235-245 - no node and no create flag: answer -1 and RETURN with the wait row left
            // in place (the native does not run the :319 delete on this sub-path).
            await SendBareAsync(
                connection,
                ExProtocol.BuildPartyApproveAnswer(request, -1, 0, targetNumber),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        int memberLevel = request.Level;
        byte memberClass = frame.Raw.Length > 49 ? frame.Raw[49] : (byte)0;
        int useAssignHelper = 0;
        if (memberLevel == 0)
        {
            // Native 102E0 loads these columns only when the approval omits the level
            // (:246-272): Class, MemberLevel and UseAssingHelper of the applicant's wait row.
            var waitRows = await _repository.QueryAsync(
                "EXEC WZ_GetPartyMatchingWaitMemberInfo @name", cancellationToken,
                ("@name", request.Target)).ConfigureAwait(false);
            if (waitRows.Count > 0)
            {
                memberLevel = ColumnIntSentinel(waitRows[0], "MemberLevel");
                memberClass = unchecked((byte)ColumnIntSentinel(waitRows[0], "Class"));
                useAssignHelper = ColumnIntSentinel(waitRows[0], "UseAssingHelper");
            }
        }

        int verdict = await EnqueuePartyMemberAsync(
            party, request.Target, targetNumber, memberLevel, memberClass,
            targetRoute, target.State, helperRequested: useAssignHelper == 1, cancellationToken)
            .ConfigureAwait(false);

        // :295-304 - the member count is rewritten for every verdict except -1/-2.
        if (verdict != -1 && verdict != -2)
        {
            await _repository
                .ExecuteAsync(
                    "EXEC WZ_UpdatePartyMatchingMemberCount @leader, @count",
                    cancellationToken,
                    ("@leader", party.LeaderName),
                    ("@count", party.MemberCount)).ConfigureAwait(false);
        }

        // :305-310 - requester answer, peer answer (sendType 1), then the roster snapshot.
        int acceptedNumber = party.FindSlot(request.Target) is var slot && slot >= 0
            ? party.Slots[slot].State
            : targetNumber;
        await SendBareAsync(
            connection,
            ExProtocol.BuildPartyApproveAnswer(request, verdict, 0, acceptedNumber),
            cancellationToken).ConfigureAwait(false);
        if (targetRoute >= 0 && targetRoute < MaxConnections)
        {
            await SendBareToSlotAsync(
                targetRoute,
                ExProtocol.BuildPartyApproveAnswer(request, verdict, 1, acceptedNumber),
                cancellationToken).ConfigureAwait(false);
        }

        await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);

        // :319 - the ACCEPT leg deletes the applicant's wait row unconditionally after the
        // answers/snapshot, on both the success and the refusal sub-paths. Without it an
        // accepted (or refused-but-full) applicant keeps occupying a -7 wait slot.
        await _repository.DeleteWaitPartyMatchingAsync(request.Target, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 102E0:320-358 - the silent approval leg: sub_14000E180 with the frame's own level@44 and
    /// class@49, helper flag 0, then the unconditional member-count rewrite. No frame leaves the
    /// server on this leg, not even a refusal.
    /// </summary>
    private async ValueTask SilentApproveAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        ExProtocol.PartyApproveRequest request,
        CancellationToken cancellationToken)
    {
        PartyNode? party = _parties.FindByLeader(request.Name);
        if (party is null)
        {
            return;
        }

        OnlineMember? online = Find(request.Target);
        // 102E0:126-149 - v42 is dword@8 (the node materialised by the caller for [14] == 1), and
        // -1 when no node exists at all; the u16 name tail is never the silent leg's number.
        int number = online?.Number ?? (frame.Raw.Length >= 12 ? ReadI32(frame.Raw, 8) : -1);
        int route = online?.ConnIndex ?? -1;
        byte state = online?.State
                     ?? (_servers.TryGetValue(connection.Id, out GameServerEntry? source) ? source.StateByte : (byte)0);

        await EnqueuePartyMemberAsync(
            party,
            request.Target,
            number,
            ReadI32(frame.Raw, 44),
            frame.Raw.Length > 49 ? frame.Raw[49] : 0,
            route,
            state,
            helperRequested: false,
            cancellationToken).ConfigureAwait(false);

        await _repository
            .ExecuteAsync(
                "EXEC WZ_UpdatePartyMatchingMemberCount @leader, @count",
                cancellationToken,
                ("@leader", party.LeaderName),
                ("@count", party.MemberCount)).ConfigureAwait(false);
    }

    /// <summary>
    /// sub_14000E180 - the only path that puts a member into a party node.
    ///
    /// Verdicts (E180:22-63): <b>-1</b> the party node is gone, <b>-4</b> the target already
    /// belongs to any party (<c>sub_14000F490</c>), <b>-2</b> all five slots are occupied, else
    /// <b>0</b> with the slot filled. Side effects on success: slot+0/+4 = 1, slot+8 = the
    /// member number, slot+12 = the member's state byte, slot+16 = the member's session,
    /// slot+20..29 the name, slot+32 the level, slot+37 the handover flag, slot+40 = -1, the
    /// party member count +1 (:85-99) and the PartyRenewalMemberList upsert (:101).
    /// </summary>
    private async ValueTask<int> EnqueuePartyMemberAsync(
        PartyNode party,
        string memberName,
        int memberNumber,
        int level,
        int characterClass,
        int route,
        byte state,
        bool helperRequested,
        CancellationToken cancellationToken)
    {
        if (memberName.Length == 0)
        {
            return -1;
        }

        if (_parties.FindByMember(memberName) is not null)
        {
            return -4;
        }

        int slot = party.FirstFreeSlot();
        if (slot < 0)
        {
            return -2;
        }

        PartySlot member = party.Slots[slot];
        member.Occupied = 1;
        member.Connected = 1;
        member.Name = memberName;
        member.State = memberNumber;
        member.LocalIndex = state;
        member.ConnSlot = route;
        member.UserNumber = level;
        member.Handover = party.HelperSwitch == 1 || helperRequested ? (byte)1 : (byte)0;
        member.WaitFlag = 0;
        member.WaitToken = uint.MaxValue;
        party.MemberCount++;

        await UpsertPartyMemberRowAsync(memberName, level, characterClass, party.LeaderName, cancellationToken)
            .ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// sub_14000E960 called from the approval handler (102E0:223-234) - build the party node and
    /// its PartyRenewaInfo rows WITHOUT the recruit-list INSERT that 0xA4/00 performs, then hand
    /// the node back so the acceptance can continue. a6 of the native call is an uninitialised
    /// stack dword (102E0 <c>v41</c>) and carries nothing the node stores.
    /// </summary>
    private async ValueTask<PartyNode> CreatePartyFromApprovalAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        ExProtocol.PartyApproveRequest request,
        CancellationToken cancellationToken)
    {
        PartyNode party = _parties.CreateOrGet(request.Name);
        party.Slots[0].ConnSlot = connection.Id;
        party.Slots[0].LocalIndex = ResolveServer(connection.Id).StateByte;
        party.Slots[0].State = unchecked((int)request.Number);
        party.Slots[0].UserNumber = request.MemberLevel;
        party.MemberCount = 1;

        await UpsertPartyMemberRowAsync(
            request.Name, request.MemberLevel, request.MemberClass, request.Name, cancellationToken)
            .ConfigureAwait(false);
        await WritePartyRenewaInfoAsync(request.Name, cancellationToken).ConfigureAwait(false);
        _log.Info($"[PMATCHING][CreateParty]Leader:{request.Name} TotalPartyCnt:{_parties.Count} - Success (A4/05 flag13)");
        return party;
    }

    /// <summary>
    /// sub_14000E960:157-186 - the PartyRenewaInfo half: INSERT the row when the leader has none,
    /// otherwise refresh CreateDate/LastUseDate, and finally stamp LastUseDateTime. Called by
    /// 0xA4/00 (through the same E960) and by the 0xA4/05 flag-13 create leg. The 0xA4/03 detail
    /// and 0xA4/15 recruit answers read this table, so a create without it leaves a party the
    /// other subs cannot describe.
    /// </summary>
    private async ValueTask WritePartyRenewaInfoAsync(string leaderName, CancellationToken cancellationToken)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository
            .QueryAsync(
                "SELECT * FROM PartyRenewaInfo WHERE LeaderName=@leader",
                cancellationToken,
                ("@leader", leaderName))
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            await _repository
                .ExecuteAsync(
                    "INSERT INTO PartyRenewaInfo (LeaderName,CreateDate,LastUseDate) VALUES (@leader,GETDATE(),GETDATE())",
                    cancellationToken,
                    ("@leader", leaderName)).ConfigureAwait(false);
        }
        else
        {
            await _repository
                .ExecuteAsync(
                    "UPDATE PartyRenewaInfo SET CreateDate=GETDATE(),LastUseDate=GETDATE() WHERE LeaderName=@leader",
                    cancellationToken,
                    ("@leader", leaderName)).ConfigureAwait(false);
        }

        await _repository.TouchPartyRenewaDateAsync(leaderName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The 0xA4/04 answer body as a reusable sender: sub_1400114D0 is called by its own handler
    /// and borrowed by 0xA4/17 (12F40:104) and by the 0xA4/05 reject leg (102E0:203).
    /// </summary>
    private async ValueTask SendPartyWaitMemberListAsync(
        int route,
        uint echo,
        string leaderName,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository
            .QueryAsync(
                "EXEC WZ_GetPartyMatchingWaitListForLeader @leader",
                cancellationToken,
                ("@leader", leaderName))
            .ConfigureAwait(false);
        var members = rows.Take(10).Select(row => new ExProtocol.PartyWaitMember(
            Column(row, "MemberName"), (byte)ColumnInt(row, "Class"), ColumnInt(row, "MemberLevel"),
            (byte)ColumnInt(row, "JoinType"))).ToArray();
        if (route < 0 || route >= MaxConnections)
        {
            return;
        }

        await SendBareToSlotAsync(route, ExProtocol.BuildPartyWaitMemberListAnswer(members, echo), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// sub_14000F620 - cancel every waiting applicant of one leader: each
    /// WZ_GetPartyMatchingWaitListForLeader row whose member is in the name cache gets their
    /// WZ_DeleteWaitPartyMatchingList plus the 16B C1 10 A4 06 notice ([8..11] = the
    /// applicant's session number, [12..15] = 1); rows of members without a cache entry stay
    /// (F620 LABEL_12). Returns the number of online applicants hit (native stamps
    /// <c>n2 = 1</c> at 10A80:164 right after the lookup, before the conn-bound send gate) -
    /// the 0xA4/06 disband leg turns a positive count into the requester's own verdict of 1.
    /// Called by the 0xA4/07 leader-quit disband leg while the party has at most one member
    /// (FF30:117-118) and by the 0xA4/06 flag-0 leg (10A80:145-179).
    /// </summary>
    private async ValueTask<int> CancelWaitingApplicantsAsync(string leaderName, CancellationToken cancellationToken)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository
            .QueryAsync(
                "EXEC WZ_GetPartyMatchingWaitListForLeader @leader",
                cancellationToken,
                ("@leader", leaderName))
            .ConfigureAwait(false);
        int notified = 0;
        foreach (IReadOnlyDictionary<string, string> row in rows)
        {
            string member = Column(row, "MemberName");
            OnlineMember? online = Find(member);
            if (online is null)
            {
                continue;
            }

            notified++;
            await _repository.DeleteWaitPartyMatchingAsync(member, cancellationToken).ConfigureAwait(false);
            if (online.ConnIndex >= 0 && online.ConnIndex < MaxConnections)
            {
                await SendBareToSlotAsync(
                    online.ConnIndex,
                    ExProtocol.BuildPartyCancelAnswer(
                        new ExProtocol.PartyCancelRequest(string.Empty, 0, 0, 0),
                        result: 1,
                        recipient: unchecked((uint)online.Number)),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        return notified;
    }

    // ------------------------------------------------------------------
    // 0x06 cancel / dismiss (sub_140010A80)
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_140010A80 - the 0xA4/06 two legs (EX-M01/EX-M02).
    /// <para>flag == 1 (10A80:43-63): leave the wait list - WZ_DeleteWaitPartyMatchingList, then
    /// F490 (find the party the requester sits in, leader or member) and, on a hit, the F190
    /// roster removal (slot clear + count-1 + DELETE PartyRenewalMemberList),
    /// WZ_UpdatePartyMatchingMemberCount and the FB90 snapshot; the answer (verdict 0) goes out
    /// last, at LABEL_9. The recruit cache is not touched - entries are keyed by leader.</para>
    /// <para>flag == 0 (10A80:64-179): cancel the recruit listing - WZ_DeletePartyMatchingList
    /// with the raw request name first, then the node walk compares <b>node+96 (LeaderName)</b>
    /// only, so a member's request finds no node and the answer carries -1; the requester must
    /// be the leader. On a hit the answer (verdict 2 once member count &gt; 1, [8..11] = the
    /// member slot's state) also goes to each occupied+connected member slot (the four blocks
    /// at +120/+164/+208/+252 - never the leader slot), the wait rows are walked (145D0) and
    /// every online applicant gets the 16B notice (verdict 1, [8..11] = their number) and the
    /// requester's own verdict becomes 1. The native does not unlink the party node here
    /// (only FF30's disband leg runs sub_14000EFC0), so the node stays.</para>
    /// </summary>
    private async ValueTask HandlePartyCancelAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyCancelRequest request = ExProtocol.ParsePartyCancel(frame.Raw);
        byte[] answer = ExProtocol.BuildPartyCancelAnswer(request);

        if (request.Flag == 1)
        {
            await _repository
                .DeleteWaitPartyMatchingAsync(request.Name, cancellationToken)
                .ConfigureAwait(false);

            PartyNode? waiting = _parties.FindByMember(request.Name);
            if (waiting is not null)
            {
                int slotIndex = waiting.FindSlot(request.Name);
                if (slotIndex >= 0)
                {
                    // F190 - sub_14000F190: count-1, the 44-byte slot clear and the roster
                    // DELETE, then the count UPDATE and the FB90 snapshot (10A80:52-60).
                    waiting.MemberCount = Math.Max(0, waiting.MemberCount - 1);
                    PartySlot leaving = waiting.Slots[slotIndex];
                    await _repository.ExecuteAsync(
                        "DELETE FROM PartyRenewalMemberList WHERE Name=@name",
                        cancellationToken,
                        ("@name", request.Name)).ConfigureAwait(false);
                    leaving.Disconnect();
                    leaving.Occupied = 0;
                    leaving.LocalIndex = -1;
                    leaving.UserNumber = 0;
                    leaving.Name = string.Empty;
                    leaving.Handover = 0;
                    leaving.WaitFlag = 0;
                    leaving.WaitToken = 0;
                    await _repository.ExecuteAsync(
                        "EXEC WZ_UpdatePartyMatchingMemberCount @leader, @count",
                        cancellationToken,
                        ("@leader", waiting.LeaderName),
                        ("@count", waiting.MemberCount)).ConfigureAwait(false);
                    await BroadcastPartySnapshotAsync(waiting, broadcastOnly: false, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _repository
            .ExecuteAsync("EXEC WZ_DeletePartyMatchingList @leader", cancellationToken, ("@leader", request.Name))
            .ConfigureAwait(false);
        _waitMatching.Remove(request.Name);

        PartyNode? party = _parties.FindByLeader(request.Name);
        if (party is null)
        {
            await SendBareAsync(connection, ExProtocol.BuildPartyCancelAnswer(request, result: -1), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        int result = 0;
        if (party.MemberCount > 1)
        {
            result = 2;
            foreach (PartySlot slot in party.Slots.Skip(1))
            {
                if (slot.Occupied == 0 || slot.Connected == 0
                    || slot.ConnSlot < 0 || slot.ConnSlot >= MaxConnections)
                {
                    continue;
                }

                await SendBareToSlotAsync(
                    slot.ConnSlot,
                    ExProtocol.BuildPartyCancelAnswer(request, result: 2, recipient: unchecked((uint)slot.State)),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        int notified = await CancelWaitingApplicantsAsync(request.Name, cancellationToken).ConfigureAwait(false);
        if (notified > 0)
        {
            result = 1;
        }

        await SendBareAsync(connection, ExProtocol.BuildPartyCancelAnswer(request, result: result), cancellationToken)
            .ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x07 change leader (sub_14000FF30)
    // ------------------------------------------------------------------

    private async ValueTask HandlePartyChangeLeaderAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyChangeLeaderRequest request = ExProtocol.ParsePartyChangeLeader(frame.Raw);
        PartyNode? party = _parties.FindByMember(request.MemberName);
        if (party is null)
        {
            _log.Warn("error-L2 : value is null  D:\\GitHub\\MuOnline-MultiVersion\\SourceCode\\eMU\\EXDataServer\\EXDataServer\\PartyMatching.cpp 920");
            return;
        }

        int slot = party.FindSlot(request.MemberName);
        if (slot < 0)
        {
            await SendChangeLeaderNotifyAsync(party, request.Mode20, request.MemberName, cancellationToken).ConfigureAwait(false);
            await SendBareAsync(connection, ExProtocol.BuildPartyChangeLeaderAnswer(
                request.Echo16, uint.MaxValue, 0xFF, 0), cancellationToken).ConfigureAwait(false);
            return;
        }

        string previousLeader = party.LeaderName;

        // N-8 fix, sub_14000FF30:102-118 - the LEADER-QUIT disband leg: when the quitting name
        // is the leader and no member can be promoted (party+60 member count < 2), the native
        // deletes the recruit row, broadcasts the HEADER-ONLY 0xA4/11 (FB90 third argument = 1:
        // member count 0, the five member blocks left at the -1 template) and then removes the party
        // node from the linked list (sub_14000EFC0). This is the only call site in the binary that passes 1.
        // E5F0 tests both occupied and connected on non-leader slots; a stale count
        // alone cannot establish that a successor exists (00E5F0:52-72).
        PartySlot? successor = party.Slots.Skip(1).FirstOrDefault(s => s.Occupied != 0 && s.Connected != 0);
        if (slot == 0 && (party.MemberCount < 2 || successor is null))
        {
            _log.Info($"[PMATCHING][ChangeLeader]Leader: {previousLeader} disbands (no member to promote)");
            await _repository
                .ExecuteAsync("EXEC WZ_DeletePartyMatchingList @leader", cancellationToken, ("@leader", previousLeader))
                .ConfigureAwait(false);
            // FF30:109 = sub_14000EFC0 - the unlink runs with two explicit DELETEs; neither the
            // shipped DDL nor the deployed MUPAK WZ_DeletePartyMatchingList body cascades into
            // these two leader-keyed tables (they only touch T_PartyMatching), so without this
            // the PartyRenewaInfo/PartyRenewalMemberList rows outlive the disband and the
            // native's 30-day cleaner is dead code (no xref) that would never reap them.
            await _repository.ExecuteAsync("DELETE FROM PartyRenewaInfo WHERE LeaderName=@leader",
                cancellationToken, ("@leader", previousLeader)).ConfigureAwait(false);
            await _repository.ExecuteAsync("DELETE FROM PartyRenewalMemberList WHERE LeaderName=@leader",
                cancellationToken, ("@leader", previousLeader)).ConfigureAwait(false);
            _waitMatching.Remove(previousLeader);
            await BroadcastPartySnapshotAsync(party, broadcastOnly: true, cancellationToken).ConfigureAwait(false);
            // FF30:110-115 - the 16-byte C1 10 A4 06 notice to the leader's own connection with
            // [8..11] = the leader slot's state (read BEFORE sub_14000EFC0 clears the slots)
            // and [4..7]/[12..15] zero.
            int leaderState = party.Slots[0].State;
            byte[] disbandNotice = ExProtocol.BuildPartyCancelAnswer(
                new ExProtocol.PartyCancelRequest(string.Empty, 0, 0, 0),
                result: 0,
                recipient: unchecked((uint)leaderState));
            if (party.Slots[0].ConnSlot >= 0)
            {
                await SendBareToSlotAsync(party.Slots[0].ConnSlot, disbandNotice, cancellationToken).ConfigureAwait(false);
            }

            // FF30:117-118 - sub_14000F620 only runs while at most one member remains
            // (count <= 1 || the promote leg); a disband with 2+ members and no successor
            // leaves the wait rows, exactly as the native does.
            if (party.MemberCount <= 1)
            {
                await CancelWaitingApplicantsAsync(previousLeader, cancellationToken).ConfigureAwait(false);
            }

            foreach (PartySlot clear in party.Slots)
            {
                clear.Disconnect();
                clear.Occupied = 0;
                clear.Name = string.Empty;
            }

            _parties.Remove(previousLeader);
            return;
        }

        int departingState = party.Slots[slot].State;
        int departingRoute = party.Slots[slot].ConnSlot;
        if (departingRoute >= 0)
        {
            await SendBareToSlotAsync(departingRoute,
                BuildPartySnapshot(party, party.Slots[slot], slot, empty: true), cancellationToken).ConfigureAwait(false);
        }

        int resultCode = -1;
        if (slot != 0)
        {
            PartySlot departing = party.Slots[slot];
            party.MemberCount = Math.Max(0, party.MemberCount - 1);
            await _repository.ExecuteAsync("DELETE FROM PartyRenewalMemberList WHERE Name=@name",
                cancellationToken, ("@name", departing.Name)).ConfigureAwait(false);
            departing.Disconnect();
            departing.Occupied = 0;
            departing.LocalIndex = -1;
            departing.UserNumber = 0;
            departing.Name = string.Empty;
            departing.Handover = 0;
            departing.WaitFlag = 0;
            departing.WaitToken = 0;
            await _repository.ExecuteAsync(
                "EXEC WZ_UpdatePartyMatchingMemberCount @leader, @count", cancellationToken,
                ("@leader", previousLeader), ("@count", party.MemberCount)).ConfigureAwait(false);
            await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            resultCode = 0;
            // The native leader-departure branch promotes the first occupied, connected
            // successor, then removes the old leader from the party (F9C0/F190/FB90).
            PartySlot departing = party.Slots[0];
            int successorIndex = Array.FindIndex(party.Slots, 1,
                static candidate => candidate.Occupied != 0 && candidate.Connected != 0);
            if (successorIndex >= 0)
            {
                PartySlot successorSlot = party.Slots[successorIndex];
                string newLeader = successorSlot.Name;
                await _repository.ExecuteAsync(
                    "EXEC WZ_UpdatePartyMatchingList @oldLeader, @newLeader, @count, @acceptType, @minLevel",
                    cancellationToken, ("@oldLeader", previousLeader), ("@newLeader", newLeader),
                    ("@count", party.MemberCount - 1), ("@acceptType", 0), ("@minLevel", 0)).ConfigureAwait(false);
                await _repository.ExecuteAsync(
                    "UPDATE PartyRenewaInfo SET LeaderName=@newLeader WHERE LeaderName=@oldLeader",
                    cancellationToken, ("@newLeader", newLeader), ("@oldLeader", previousLeader)).ConfigureAwait(false);
                await _repository.ExecuteAsync("DELETE FROM PartyRenewalMemberList WHERE Name=@name",
                    cancellationToken, ("@name", previousLeader)).ConfigureAwait(false);

                (party.Slots[0], party.Slots[successorIndex]) = (party.Slots[successorIndex], party.Slots[0]);
                PartySlot clearedLeader = party.Slots[successorIndex];
                clearedLeader.Disconnect();
                clearedLeader.Occupied = 0;
                clearedLeader.LocalIndex = -1;
                clearedLeader.UserNumber = 0;
                clearedLeader.Name = string.Empty;
                clearedLeader.Handover = 0;
                clearedLeader.WaitFlag = 0;
                clearedLeader.WaitToken = 0;
                party.MemberCount = Math.Max(0, party.MemberCount - 1);
                _parties.RenameLeader(previousLeader, newLeader);
                await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);
            }
        }

        // F7A0 is called for every resolved 0x07 leg, after roster mutation and before
        // either 0xA4/07 answer. Its five sends are limited to connected occupied slots.
        await SendChangeLeaderNotifyAsync(party, request.Mode20, request.MemberName, cancellationToken).ConfigureAwait(false);

        byte[] answer = ExProtocol.BuildPartyChangeLeaderAnswer(
            request.Echo16, unchecked((uint)departingState), unchecked((byte)resultCode), 0);
        if (request.Echo16 == unchecked((uint)departingState))
        {
            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (request.Mode20 != 11)
            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
        if (departingRoute >= 0)
        {
            byte[] peerAnswer = ExProtocol.BuildPartyChangeLeaderAnswer(
                request.Echo16, unchecked((uint)departingState), unchecked((byte)resultCode), 1);
            await SendBareToSlotAsync(departingRoute, peerAnswer, cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask SendChangeLeaderNotifyAsync(
        PartyNode party, byte mode, string memberName, CancellationToken cancellationToken)
    {
        byte type = mode == 11 ? (byte)1 : mode;
        foreach (PartySlot slot in party.Slots)
        {
            if (slot.Occupied == 0 || slot.Connected == 0 || slot.ConnSlot < 0)
                continue;
            await SendBareToSlotAsync(slot.ConnSlot,
                ExProtocol.BuildPartyMemberChangeNotify(unchecked((uint)slot.State), type, memberName),
                cancellationToken).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------
    // 0x11 member snapshot broadcast (inline, dispatcher:241-246)
    // ------------------------------------------------------------------

    /// <summary>
    /// The 0x11 request carries Name@17 (11B) + u32@24 and never answers the sender: the native
    /// only runs sub_14000FB90(name, 0), which fans the 216-byte snapshot out to every member.
    /// </summary>
    private async ValueTask HandlePartySnapshotRequestAsync(MuPacketFrame frame, CancellationToken cancellationToken)
    {
        string name = ReadRawName(frame.Raw, 4);
        PartyNode? party = _parties.FindByMember(name);
        if (party is null)
        {
            return;
        }

        await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x12 member sync (inline, dispatcher:247-312)
    // ------------------------------------------------------------------

    /// <summary>
    /// The answer is the request shifted four bytes right with [4] and [8] overwritten, and it
    /// goes to the connection that sent the request. The native matches the party by the
    /// leader serial at request[4..7] (dispatcher:212/247) and sends nothing when no party matches.
    /// </summary>
    private async ValueTask HandlePartySyncAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        uint userIndex = ReadU32(frame.Raw, 4);
        PartyNode? party = _parties.Snapshot().FirstOrDefault(candidate => candidate.Serial == (int)userIndex);
        if (party is null)
        {
            Interlocked.Increment(ref _unknownPartySyncs);
            _log.Warn($"[PMATCHING][Sync] unknown party serial={userIndex}; total={Interlocked.Read(ref _unknownPartySyncs)}");
            return;
        }

        foreach (PartySlot slot in party.Slots.Take(Math.Clamp(party.MemberCount, 0, PartyNode.SlotCount)))
        {
            if (slot.Occupied == 0 || slot.Connected == 0) { continue; }
            if (slot.ConnSlot < 0 || slot.ConnSlot >= MaxConnections) { return; }
            await SendBareToSlotAsync(slot.ConnSlot,
                ExProtocol.BuildPartySyncAnswer(frame.Raw, (uint)slot.State, (uint)party.Serial),
                cancellationToken).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------
    // 0x13 member offline / kick notice (sub_1400122F0)
    // ------------------------------------------------------------------

    private async ValueTask HandlePartyMemberOfflineAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyMemberOfflineRequest request = ExProtocol.ParsePartyMemberOffline(frame.Raw);
        PartyNode? party = _parties.FindByMember(request.Name);
        if (party is null)
        {
            _log.Warn("error-L2 : value is null  D:\\GitHub\\MuOnline-MultiVersion\\SourceCode\\eMU\\EXDataServer\\EXDataServer\\PartyMatching.cpp 1934");
            return;
        }

        int targetSlot = party.FindSlot(request.Name);
        if (targetSlot < 0)
        {
            _log.Info($"[PMATCHING] not connected [{request.Target}]");
            return;
        }

        PartySlot target = party.Slots[targetSlot];
        int number = target.State;
        int route = target.ConnSlot;
        byte success = 0;
        if (string.Equals(party.LeaderName, request.Target, StringComparison.OrdinalIgnoreCase)
            && targetSlot > 0 && target.Connected != 0 && target.State >= 0)
        {
            string previous = party.LeaderName;
            await _repository.ExecuteAsync("EXEC WZ_UpdatePartyMatchingList @old, @new, @count, @level, @class",
                cancellationToken, ("@old", previous), ("@new", target.Name), ("@count", party.MemberCount),
                ("@level", target.UserNumber), ("@class", 0)).ConfigureAwait(false);
            await _repository.ExecuteAsync("UPDATE PartyRenewaInfo SET LeaderName=@new WHERE LeaderName=@old",
                cancellationToken, ("@new", target.Name), ("@old", previous)).ConfigureAwait(false);
            await RenamePartyMemberLeaderAsync(target.Name, target.Name, cancellationToken).ConfigureAwait(false);
            (party.Slots[0], party.Slots[targetSlot]) = (party.Slots[targetSlot], party.Slots[0]);
            _parties.RenameLeader(previous, target.Name);
            success = 1;
        }
        await SendBareAsync(connection, ExProtocol.BuildPartyMemberOfflineAnswer(
            ExProtocol.PartyEcho(frame.Raw), unchecked((ushort)number), success, 0), cancellationToken).ConfigureAwait(false);
        if (success != 0)
        {
            await BroadcastPartySnapshotAsync(party, false, cancellationToken).ConfigureAwait(false);
            if (route >= 0 && route != connection.Id)
            {
                await SendBareToSlotAsync(route, ExProtocol.BuildPartyMemberOfflineAnswer(
                    ExProtocol.PartyEcho(frame.Raw), unchecked((ushort)number), success, 2), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // ------------------------------------------------------------------
    // 0x15 recruit info (sub_140012570)
    // ------------------------------------------------------------------

    private async ValueTask HandlePartyRecruitInfoAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyRecruitRequest request = ExProtocol.ParsePartyRecruit(frame.Raw);
        WaitMatchingEntry? entry = _waitMatching.Find(request.Name)
                                   ?? await LoadRecruitInfoAsync(request.Name, cancellationToken).ConfigureAwait(false);

        await SendBareAsync(
            connection,
            ExProtocol.BuildPartyRecruitAnswer(entry, ReadU32(frame.Raw, 16)),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>SELECT * FROM T_PartyMatchingRecruitInfo WHERE Name='%s'</c> (sub_140012570:41), read
    /// back by column name like every other native query.
    /// </summary>
    private async ValueTask<WaitMatchingEntry?> LoadRecruitInfoAsync(string name, CancellationToken cancellationToken)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository
            .QueryAsync("SELECT * FROM T_PartyMatchingRecruitInfo WHERE Name=@name", cancellationToken, ("@name", name))
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return null;
        }

        IReadOnlyDictionary<string, string> row = rows[0];
        var entry = new WaitMatchingEntry
        {
            LeaderName = name,
            Title = Column(row, "Title"),
            UsePassWord = ColumnInt(row, "UsePassWord") != 0,
            PassWord = Column(row, "PassWord"),
            EnergyFairyEssentials = ColumnInt(row, "nEnergyFaryEssentials"),
            AcceptType = (byte)ColumnInt(row, "AcceptType"),
            MinLevel = ColumnInt(row, "MinLevel"),
            MaxLevel = ColumnInt(row, "MaxLevel"),
            MemberCount = ColumnInt(row, "CurMemberCount"),
        };
        _waitMatching.Upsert(entry);
        return entry;
    }

    /// <summary>
    /// One <c>EXEC WZ_GetPartyMatchingPassWordInfo '%s'</c> row: the console byte pair the
    /// 0xA4/02 leg needs (11620:215-236 / :284-314) plus the extended marker.
    /// <see cref="UsePassWord"/> keeps the native tri-state - the raw atoi value when the column
    /// exists, -1 when sub_140022730 cannot find it, and (on the caller's side) 0 when the proc
    /// answered no row at all. That value is the <b>only</b> source of the 68B answer's [12]
    /// (EX-A07, <c>v58 = v4</c> at 11620:381). <see cref="AcceptType"/> keeps the same sentinel
    /// and is compared against the literal 1 (<c>v23 == 1</c>), so -1 never auto-accepts.
    /// </summary>
    private readonly record struct PartyPasswordInfo(string PassWord, int UsePassWord, int AcceptType);

    /// <summary>
    /// <c>EXEC WZ_GetPartyMatchingPassWordInfo '%s'</c> (11620:215/284, 111D0:89), read back by
    /// column name like every other native query. A missing column becomes -1 instead of 0 so
    /// the answer can carry sub_140022730's sentinel verbatim (EX-A07).
    /// </summary>
    private async ValueTask<PartyPasswordInfo?> LoadPartyPasswordInfoAsync(string leader, CancellationToken cancellationToken)
    {
        var rows = await _repository.QueryAsync("EXEC WZ_GetPartyMatchingPassWordInfo @leader", cancellationToken,
            ("@leader", leader)).ConfigureAwait(false);
        if (rows.Count == 0) { return null; }
        var row = rows[0];
        return new PartyPasswordInfo(
            Column(row, "PassWord"),
            ColumnIntSentinel(row, "UsePassWord"),
            ColumnIntSentinel(row, "AcceptType"));
    }

    // ------------------------------------------------------------------
    // 0x16 friend invite (sub_140012AC0)
    // ------------------------------------------------------------------

    private async ValueTask HandlePartyInviteFriendAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        string leaderName = ReadRawName(frame.Raw, 4);
        string friendName = ReadRawName(frame.Raw, 36);

        PartyNode? party = _parties.FindByMember(leaderName);
        if (party is null || friendName.Length == 0 || string.Equals(leaderName, friendName, StringComparison.OrdinalIgnoreCase))
        {
            _log.Info("[GDReqFriendJoinPartyMatching] leader dont have Party / same Person");
            return;
        }

        if (party.MemberCount >= PartyNode.SlotCount)
        {
            _log.Info("[GDReqFriendJoinPartyMatching] Party Member Count Limit");
            await SendBareAsync(
                connection,
                ExProtocol.BuildPartyFriendInfoAnswer(ReadU32(frame.Raw, 28), 2),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        OnlineMember? requester = Find(leaderName);
        if (requester is not null && !requester.HasFriend(friendName))
        {
            _log.Info("[GDReqFriendJoinPartyMatching] not friends..");
            return;
        }

        OnlineMember? friend = Find(friendName);
        if (friend is null || friend.ConnIndex < 0)
        {
            return;
        }

        byte[] push = ExProtocol.BuildPartyInviteFriendPush(
            friendName,
            friend.Number,
            frame.Raw.Length > 36 ? frame.Raw[36] : (byte)0,
            frame.Raw.Length > 44 ? BinaryPrimitives.ReadUInt32LittleEndian(frame.Raw.AsSpan(40, 4)) : 0u,
            frame.Raw.Length > 48 ? BinaryPrimitives.ReadUInt32LittleEndian(frame.Raw.AsSpan(44, 4)) : 0u,
            frame.Raw.Length > 52 ? BinaryPrimitives.ReadUInt32LittleEndian(frame.Raw.AsSpan(48, 4)) : 0u);
        await SendBareToSlotAsync(friend.ConnIndex, push, cancellationToken).ConfigureAwait(false);
        _log.Info($"[GDReqFriendJoinPartyMatching] Req Friend Data .. {leaderName} -> {friendName}");
    }

    // ------------------------------------------------------------------
    // 0x17 friend-info fill (sub_140012F40)
    // ------------------------------------------------------------------

    /// <summary>
    /// flag@36 != 0: answer only the 12-byte 0xA4/0x17 with the target's user index.
    /// flag@36 == 0: WZ_InsertWaitPartyMatching + the borrowed 0xA4/0x04 and 0xA4/0x03 answers
    /// (the native chains 114D0 and 111D0 directly).
    ///
    /// N-3 fix, sub_140012F40 decoded: the party and the online-node lookup both key on the
    /// LEADER name at [15..24]; a missing online node returns silently (12F40:60-70). All three
    /// sends go to the LEADER's GameServer connection (node+6), never back to the requester.
    /// The insert carries Class = byte@37, MemberLevel = i32@40, MemberDBNumber = i32@32,
    /// JoinType = 1 and the trailing 0 (12F40:81-90); the borrowed 0xA4/04 lists the leader's
    /// waiting applicants with the leader's user number as echo (v7[2]); the borrowed 0xA4/03
    /// queries the MEMBER name with the request's u32@28 as echo (12F40:105-109).
    /// </summary>
    private async ValueTask HandlePartyFriendInfoAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyFriendInfoRequest request = ExProtocol.ParsePartyFriendInfo(frame.Raw);
        PartyNode? party = _parties.FindByLeader(request.LeaderName);
        if (party is null)
        {
            _log.Info($"[GDAnsFriendCharacterInfoPartyMatching]({request.LeaderName}) -> ({request.MemberName}) lpParty == NULL  ..");
            return;
        }

        OnlineMember? leader = Find(request.LeaderName);
        if (leader is null)
        {
            // 12F40:60-70 - no online node for the leader: the native returns without any frame.
            return;
        }

        if (request.Flag16 != 0)
        {
            await SendBareToSlotAsync(
                leader.ConnIndex,
                ExProtocol.BuildPartyFriendInfoAnswer(leader.Number, request.Flag16),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await _repository
            .ExecuteAsync(
                "EXEC WZ_InsertWaitPartyMatching @leader, @member, @class, @memberLevel, @memberDbNumber, @joinType, @extra",
                cancellationToken,
                ("@leader", request.LeaderName),
                ("@member", request.MemberName),
                ("@class", frame.Raw.Length > 37 ? frame.Raw[37] : 0),
                ("@memberLevel", ReadI32(frame.Raw, 40)),
                ("@memberDbNumber", ReadI32(frame.Raw, 32)),
                ("@joinType", 1),
                ("@extra", 0))
            .ConfigureAwait(false);

        // Borrowed 0xA4/04 (sub_1400114D0 via 12F40:104): the leader's applicant list.
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository
            .QueryAsync(
                "EXEC WZ_GetPartyMatchingWaitListForLeader @leader",
                cancellationToken,
                ("@leader", request.LeaderName))
            .ConfigureAwait(false);
        var members = rows.Take(10).Select(row => new ExProtocol.PartyWaitMember(
            Column(row, "MemberName"), (byte)ColumnInt(row, "Class"), ColumnInt(row, "MemberLevel"),
            (byte)ColumnInt(row, "JoinType"))).ToArray();
        await SendBareToSlotAsync(
            leader.ConnIndex,
            ExProtocol.BuildPartyWaitMemberListAnswer(members, leader.Number),
            cancellationToken).ConfigureAwait(false);

        // Borrowed 0xA4/03 (sub_1400111D0 via 12F40:109): keyed on the MEMBER name.
        byte[] detail = await BuildPartyDetailFrameAsync(request.MemberName, ReadU32(frame.Raw, 28), cancellationToken)
            .ConfigureAwait(false);
        await SendBareAsync(connection, detail, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x18 character info forward (inline, dispatcher:325-355)
    // ------------------------------------------------------------------

    /// <summary>
    /// The native copies the request into a 44-byte buffer and routes it to the target's
    /// GameServer slot found by name in the user list; no match, no frame.
    /// </summary>
    private async ValueTask HandlePartyCharacterForwardAsync(MuPacketFrame frame, CancellationToken cancellationToken)
    {
        string targetName = ReadRawName(frame.Raw, 12);
        OnlineMember? target = Find(targetName);
        if (target is null || target.ConnIndex < 0)
        {
            return;
        }

        byte[] forwarded = ExProtocol.BuildPartyCharacterForward(frame.Raw);
        // Dispatcher 3FC0:350-353 rewrites the recipient session number on this relay.
        BinaryPrimitives.WriteUInt32LittleEndian(forwarded.AsSpan(4), (uint)target.Number);
        await SendBareToSlotAsync(target.ConnIndex, forwarded, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_140015D40 - the PartyRenewalMemberList upsert. The native probes the row first
    /// (<c>SELECT * FROM PartyRenewalMemberList WHERE Name='%s'</c>) and then either INSERTs
    /// (Name,cLevel,Class,LeaderName) or UPDATEs the same three columns, so a rejoining member
    /// keeps one row per character instead of accumulating duplicates.
    /// Callers: sub_14000E960:147 (party create, leader row) and sub_14000E180:230 (approval,
    /// accepted member row).
    /// </summary>
    private async ValueTask UpsertPartyMemberRowAsync(
        string name,
        int level,
        int characterClass,
        string leaderName,
        CancellationToken cancellationToken)
    {
        if (name.Length == 0)
        {
            return;
        }

        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository
            .QueryAsync(
                "SELECT * FROM PartyRenewalMemberList WHERE Name=@name",
                cancellationToken,
                ("@name", name))
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            await _repository
                .ExecuteAsync(
                    "INSERT INTO PartyRenewalMemberList (Name,cLevel,Class,LeaderName) VALUES (@name, @level, @class, @leader)",
                    cancellationToken,
                    ("@name", name),
                    ("@level", level),
                    ("@class", characterClass),
                    ("@leader", leaderName))
                .ConfigureAwait(false);
            return;
        }

        await _repository
            .ExecuteAsync(
                "UPDATE PartyRenewalMemberList SET LeaderName=@leader, cLevel=@level, Class=@class WHERE Name=@name",
                cancellationToken,
                ("@leader", leaderName),
                ("@level", level),
                ("@class", characterClass),
                ("@name", name))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// sub_140015E30 - the leader hand-over moves the promoted member's row under the new
    /// leader name: <c>UPDATE PartyRenewalMemberList SET LeaderName='%s' WHERE Name='%s'</c>.
    /// The caller (sub_14000E5F0) has already renamed PartyRenewaInfo.
    /// </summary>
    private ValueTask RenamePartyMemberLeaderAsync(string memberName, string newLeader, CancellationToken cancellationToken) =>
        new(_repository.ExecuteAsync(
            "UPDATE PartyRenewalMemberList SET LeaderName=@leader WHERE Name=@name",
            cancellationToken,
            ("@leader", newLeader),
            ("@name", memberName)));

    private static string ReadRawName(ReadOnlySpan<byte> raw, int offset) =>
        offset < raw.Length
            ? ExProtocol.ReadFixedString(raw.Slice(offset, Math.Min(ExProtocol.FriendNameLength, raw.Length - offset)))
            : string.Empty;

    /// <summary>
    /// The native reads every column as a string and atoi's it, so a missing column is -1 while
    /// an empty one is 0 (sub_140022730). Both sentinels are preserved here.
    /// </summary>
    private static int ColumnInt(IReadOnlyDictionary<string, string> row, string name) =>
        row.TryGetValue(name, out string? value) && int.TryParse(value, out int parsed) ? parsed : 0;

    /// <summary>
    /// sub_140022730 strictly: a MISSING column yields -1 (the caller's sentinel), a present
    /// but unparseable value atoi's to 0. Used by the 0xA4/03 builder's UsePassWord/GensType/
    /// JoinType reads (111D0:60-65,103-112).
    /// </summary>
    private static int ColumnIntSentinel(IReadOnlyDictionary<string, string> row, string name) =>
        row.TryGetValue(name, out string? value)
            ? int.TryParse(value, out int parsed) ? parsed : 0
            : -1;

    private static string Column(IReadOnlyDictionary<string, string> row, string name) =>
        row.TryGetValue(name, out string? value) ? value : string.Empty;
}
