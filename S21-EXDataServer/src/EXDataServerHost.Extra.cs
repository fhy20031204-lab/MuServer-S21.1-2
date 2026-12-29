using System.Buffers.Binary;
using MuServer.Protocol;

namespace MuServer.EXDataServer;

/// <summary>
/// The outer (non-tunnelled) head families: 0x17, 0x70, 0x71, 0xBF, plus the PMATCHING
/// half of 0x60 and the three disconnect steps the 2026-10-24 batch left as no-ops.
///
/// Every offset below is anchored in the IDA pseudo-code of the native EXDataServer
/// (ida_pseudo/EXDataServer_pseudo, 4,415 functions); the anchors are quoted per branch so
/// the next round can re-check them instead of re-deriving.
///
/// Tables mirrored from the native globals:
///   _nameCache   = ::i        (std::map, lowercase key; the 0x70/0x71/0x72 record store, 40B value)
///   _parties     = ::lpMem    (party list, 5 slots of 44B per node, filled by the 0xA4 family)
///   _waitMatching= the WZ_*PartyMatching* rows (SQL authoritative, this is the routing cache)
///   _shopCache   = qword_1400316C0 (personal-shop cache, filled by 0x7C/0x02)
/// </summary>
internal sealed partial class EXDataServerHost
{
    private readonly NameCache _nameCache = new();
    private readonly ShopCache _shopCache = new();
    private readonly PartyTable _parties = new();
    private readonly WaitMatchingTable _waitMatching = new();

    /// <summary>Verdict bytes of the 0x17/01 handover answer (sub_14000DB40:52/67/83).</summary>
    private const byte HandoverNoParty = 0;
    private const byte HandoverSameServer = 1;
    private const byte HandoverForwarded = 2;

    /// <summary>Verdict bytes of the 0xBF/01 helper-sync answer (sub_14000DCA0:26/49).</summary>
    private const byte HelperSynced = 0;
    private const byte HelperNoParty = 1;
    private const byte HelperForeignParty = 2;

    // ------------------------------------------------------------------
    // Outer 0x70 - name/account record registration (sub_140004930)
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_140004930: four fields of the frame become one 40-byte record of the lowercase-keyed
    /// map <c>::i</c> - Name@32, Account@6, Token@24, Number@4, plus the INSERTING CONNECTION's
    /// own ServerCode (4930:19, not the frame's). The native looks the key up first and
    /// returns without touching anything on a hit (4930:11), so a second 0x70 for a known name
    /// never refreshes the ServerCode - that asymmetry is the whole point of the handler and
    /// the reason the 0x71 gate below can trust the record.
    /// No answer frame, no SQL.
    /// </summary>
    private void HandleNameRegistration(ServerConnection connection, MuPacketFrame frame)
    {
        ExProtocol.NameRegistrationRequest request = ExProtocol.ParseNameRegistration(frame.Raw);
        if (request.Name.Length == 0)
        {
            return;
        }

        if (_nameCache.TryGet(request.Name, out NameCacheEntry existing))
        {
            // 4930:11 - a hit leaves the record untouched (not even the ServerCode).
            _log.Info(
                $"[NameCache] 0x70 hit, record kept name={existing.Name} account={existing.Account} " +
                $"serial={existing.Serial} code={existing.ServerCode}");
            return;
        }

        GameServerEntry server = ResolveServer(connection.Id);
        _nameCache.Upsert(new NameCacheEntry(
            request.Name,
            request.Account,
            request.Token,
            request.Number,
            server.ServerCode,
            connection.Id));
        _log.Info(
            $"[NameCache] 0x70 insert name={request.Name} account={request.Account} " +
            $"number={request.Number} code={server.ServerCode}");
    }

    // ------------------------------------------------------------------
    // Outer 0x71 - single-player offline (sub_140003FC0 case 113)
    // ------------------------------------------------------------------

    /// <summary>
    /// The five steps of case 113, ALL gated on one condition (sub_140003FC0:142-143):
    /// <code>
    ///   _nameCache.TryGet(frame[17..27]) &amp;&amp; record.Serial == u16@4
    ///                                       &amp;&amp; record.ServerCode == connRecord.ServerCode
    /// </code>
    /// The native <c>__PAIR32__(word_142235EAC[slot], u16@pkt+4)</c> puts the ServerCode in the
    /// high half and the frame u16 in the low half, and compares that against the record's
    /// [32..35] qword slot - i.e. exactly "record.Serial == frame u16 AND
    /// record.ServerCode == connection ServerCode". Nothing happens when the gate fails; this
    /// is not a missing cleanup, it is the native gate.
    ///
    /// Step order (2730-style, and case 113 repeats it): erase the cache record
    /// (sub_140002DD0) → friend 0x62 0xFF fan-out + node unlink (sub_1400084D0) → party slot
    /// disconnect + 216-byte broadcast (sub_14000F350 / FB90) → the ONE SQL statement
    /// (WZ_DeleteWaitPartyMatchingList) → shop cache pass with a4=1 (sub_14001B660, which
    /// suppresses both the UPDATE and the 40-byte answer).
    ///
    /// Deliberately no answer frame: the 148-byte C1 94 A4 12 buffer case 113 builds is NOT
    /// sent anywhere - it is handed to sub_14001B660 as the pseudo-request (FC0:161-164). The
    /// only frames this case produces are whichever 0x62 / 0x7C20 pushes the steps fan out.
    /// </summary>
    private async ValueTask HandlePlayerOfflineAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PlayerOfflineRequest offline = ExProtocol.ParsePlayerOffline(frame.Raw);
        GameServerEntry server = ResolveServer(connection.Id);
        if (!_nameCache.TryGet(offline.Name, out NameCacheEntry record))
        {
            _log.Info(
                $"[SubProtocol] outer 0x71 name={offline.Name} conn={connection.Id} - no name-cache record, " +
                "native gate cannot pass (FC0:142)");
            return;
        }

        bool serialMatch = record.Serial == offline.Serial;
        bool codeMatch = record.ServerCode == server.ServerCode;
        if (!serialMatch || !codeMatch)
        {
            _log.Info(
                $"[SubProtocol] outer 0x71 name={offline.Name} conn={connection.Id} gate rejected " +
                $"serial={offline.Serial}/{record.Serial} code={server.ServerCode}/{record.ServerCode} (FC0:143)");
            return;
        }

        _log.Info($"[PMATCHING][DisConnectMember] offline name={offline.Name} conn={connection.Id}");

        // Step 1: sub_140002DD0 - erase the name record (the 40-byte value is already copied out).
        _nameCache.Remove(offline.Name);

        // Step 2: sub_1400084D0 - friend-visible removal + user-node unlink.
        await RemoveMemberAndNotifyFriendsAsync(offline.Name, cancellationToken).ConfigureAwait(false);

        // Step 3: sub_14000F350 + F490/FB90 - clear the party slot, then re-broadcast the party
        // through its leader name (F350 deliberately keeps slot+0 and the member name, which is
        // why the F490 lookup right after it still resolves the party).
        if (await PartySlotDisconnectAsync(offline.Name, cancellationToken).ConfigureAwait(false))
        {
            PartyNode? party = _parties.FindByMember(offline.Name);
            if (party is not null)
            {
                await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);
            }
        }

        // Step 4: the one unconditional SQL statement (FC0:156).
        await _repository
            .DeleteWaitPartyMatchingAsync(offline.Name, cancellationToken)
            .ConfigureAwait(false);
        _waitMatching.Remove(offline.Name);

        // Step 5: sub_14001B660(record, 0xFFFFFFFF, a4=1) - the shop-cache pass with both the
        // UPDATE and the 40-byte answer suppressed (a4 gate at 1B660:125/:129).
        byte[] pseudoRequest = BuildShopPseudoRequest(offline.Name, offline.ShopToken);
        await RunShopProfilePassAsync(pseudoRequest, suppressAnswer: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The 148-byte stack buffer case 113 assembles for sub_14001B660 (FC0:159-163): name at
    /// [32..39], the frame's u32@24 at [39..42], type byte at [93] = 0. The native reuses its
    /// own answer frame as the request, which is why the buffer is 148 bytes although 1B660
    /// reads at most +94.
    /// </summary>
    private static byte[] BuildShopPseudoRequest(string name, uint shopToken)
    {
        byte[] buffer = new byte[148];
        ExProtocol.WriteFixedString(buffer.AsSpan(32, ExProtocol.FriendNameLength), name);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(39, 4), shopToken);
        buffer[93] = 0;
        return buffer;
    }

    // ------------------------------------------------------------------
    // Outer 0x17 - party state / handover (sub_140003FC0 case 23)
    // ------------------------------------------------------------------

    /// <summary>
    /// case 23. Sub-code at raw[3] (C1) / raw[4] (otherwise); anything but 0 and 1 is silent -
    /// there is no default log in the native (FC0:110-136).
    /// </summary>
    private async ValueTask HandlePartyFamilyAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        int subOffset = ExProtocol.SubHeadOffset(frame.Raw[0]);
        byte sub = frame.Raw.Length > subOffset ? frame.Raw[subOffset] : (byte)0xFF;
        switch (sub)
        {
            case 0x00:
                await HandlePartyStateAsync(frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x01:
                await HandlePartyHandoverAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// 0x17/00 (FC0:118-136): resolve the party by the member name at frame[6..15], locate that
    /// member's slot (sub_14000F570), and only when the member is NOT the leader write
    /// slot+37 = (frame[17] != 0) and broadcast the 216-byte snapshot (sub_14000FB90 with the
    /// third parameter 0). A request for the leader itself does nothing at all. No SQL, no
    /// answer frame.
    /// </summary>
    private async ValueTask HandlePartyStateAsync(MuPacketFrame frame, CancellationToken cancellationToken)
    {
        ExProtocol.PartyHandoverStateRequest request = ExProtocol.ParsePartyHandoverState(frame.Raw);
        PartyNode? party = _parties.FindByMember(request.Name);
        if (party is null)
        {
            return;
        }

        int index = party.FindSlot(request.Name);
        if (index < 0)
        {
            return;
        }

        PartySlot slot = party.Slots[index];
        if (string.Equals(slot.Name, party.LeaderName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        slot.Handover = request.Flag != 0 ? (byte)1 : (byte)0;
        await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 0x17/01 (sub_14000DB40). Two slot indexes (frame[17] own, frame[18] target) must both be
    /// below 5, both slots must be occupied+connected, and the target slot's user node must
    /// exist; only then does the handover happen:
    ///   - same ServerCode (slotA+12 == slotB+12)  → verdict 1, answer carries the target's number in [10..11]
    ///   - different ServerCode                    → verdict 2, slotA+38 = 1, slotA+40 = target's number,
    ///                                               and the 14-byte answer goes to the TARGET's slot
    /// Every other path answers verdict 0 to the sender. All four paths send 14 bytes.
    /// </summary>
    private async ValueTask HandlePartyHandoverAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.PartyHandoverRequest request = ExProtocol.ParsePartyHandover(frame.Raw);
        byte[] answer = ExProtocol.BuildPartyHandoverAnswer(HandoverNoParty, request.Echo, 0xFFFF, 0xFFFF);

        if (request.FromSlot >= PartyNode.SlotCount || request.ToSlot >= PartyNode.SlotCount)
        {
            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
            return;
        }

        PartyNode? party = _parties.FindByMember(request.Name);
        if (party is null)
        {
            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
            return;
        }

        PartySlot from = party.Slots[request.FromSlot];
        PartySlot to = party.Slots[request.ToSlot];
        if (from.Occupied == 0 || from.Connected == 0 || to.Occupied == 0 || to.Connected == 0)
        {
            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
            return;
        }

        OnlineMember? target = Find(to.Name);
        if (target is null)
        {
            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (from.LocalIndex == to.LocalIndex)
        {
            answer = ExProtocol.BuildPartyHandoverAnswer(
                HandoverSameServer,
                request.Echo,
                target.Number,
                0xFFFF);
            await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Cross-server handover: stamp the pending pair on the requester's slot (DB40:63-65).
        from.WaitFlag = 1;
        from.WaitToken = target.Number;

        OnlineMember? requester = Find(from.Name);
        if (requester is not null)
        {
            // DB40:58-69: the requesting GS performs the cross-server transfer; the answer goes
            // to the requester's own connection index (v12+6), verdict 2.
            byte[] forwarded = ExProtocol.BuildPartyHandoverAnswer(
                HandoverForwarded,
                requester.Number,
                0xFFFF,
                (ushort)to.LocalIndex);
            await SendBareToSlotAsync(requester.ConnIndex, forwarded, cancellationToken).ConfigureAwait(false);
            return;
        }

        // N-9 fix, DB40:72-74/83 - the requester node lookup failed (v17 = null): the verdict
        // byte stays 0, exactly like every other gated-off leg. The old code forwarded the
        // already-built HandoverForwarded(2) answer here.
        await SendBareAsync(connection, answer, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // Outer 0xBF - MuHelperPlus (sub_140003FC0 case 191)
    // ------------------------------------------------------------------

    private async ValueTask HandleMuHelperFamilyAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        int subOffset = ExProtocol.SubHeadOffset(frame.Raw[0]);
        byte sub = frame.Raw.Length > subOffset ? frame.Raw[subOffset] : (byte)0xFF;
        switch (sub)
        {
            case 0x00:
                await HandleMuHelperRegisterAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x01:
                await HandleMuHelperSyncAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// 0xBF/00 (FC0:371-403): "register this character with MuHelperPlus directly". The verdict
    /// byte of the 12-byte answer is 1 only when the user node exists AND the character is in no
    /// party; both failures log the original <c>error-L2</c> lines with the MuHelperPlus.cpp
    /// source path and line number (32 / 40) the native prints. No SQL: the native handler is
    /// pure in-memory.
    /// </summary>
    private async ValueTask HandleMuHelperRegisterAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.MuHelperRegisterRequest request = ExProtocol.ParseMuHelperRegister(frame.Raw);
        byte result = 0;
        OnlineMember? node = Find(request.Name);
        if (node is null)
        {
            _log.Warn("error-L2 : find user NULL  D:\\GitHub\\MuOnline-MultiVersion\\SourceCode\\eMU\\EXDataServer\\EXDataServer\\MuHelperPlus.cpp 32");
        }
        else if (_parties.FindByMember(request.Name) is not null)
        {
            _log.Warn("error-L2 : find party != NULL  D:\\GitHub\\MuOnline-MultiVersion\\SourceCode\\eMU\\EXDataServer\\EXDataServer\\MuHelperPlus.cpp 40");
        }
        else
        {
            result = 1;
            _log.Info($"[MuHelplerPlus][RegisterDirectly] Add Name:{request.Name}");
        }

        await SendBareAsync(
            connection,
            ExProtocol.BuildMuHelperRegisterAnswer(request.Echo, result),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 0xBF/01 (sub_14000DCA0): sync the four helper character names of a party member.
    /// Verdicts: 1 = the requester is in no party, 2 = one of the four names belongs to a
    /// DIFFERENT party (compared by the party serial at node+64), 0 = stored. On success the
    /// native writes node+8 = frame[19], node+12 = frame[20..23], sets slot+37 = 1 for each
    /// occupied slot and copies frame[24..67] into node+16..+59; it then echoes the same 44
    /// bytes back in [9..52]. No SQL - "MuHelperPlus persistence" is in-memory only.
    /// </summary>
    private async ValueTask HandleMuHelperSyncAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.MuHelperSyncRequest request = ExProtocol.ParseMuHelperSync(frame.Raw);
        PartyNode? party = _parties.FindByLeader(request.Name);
        if (party is null)
        {
            await SendBareAsync(
                connection,
                ExProtocol.BuildMuHelperSyncAnswer(request.Echo, HelperNoParty, request.Block),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string[] helpers = ExProtocol.MuHelperNames(request.Block);
        for (int i = 0; i < helpers.Length; i++)
        {
            if (helpers[i].Length < 3)
            {
                continue;
            }

            PartyNode? helperParty = _parties.FindByMember(helpers[i]);
            if (helperParty is null)
            {
                continue;
            }

            if (helperParty.Serial != party.Serial)
            {
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildMuHelperSyncAnswer(request.Echo, HelperForeignParty, request.Block),
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            // DCA0:52-54 - a helper already in THIS party has its name block cleared before the
            // echo, so the answer shows an empty slot for it.
            request.Block.AsSpan(11 * i, 11).Clear();
        }

        party.HelperSwitch = request.Switch;
        party.HelperLevel = request.Level;
        request.Block.AsSpan(0, 44).CopyTo(party.HelperBlock);
        for (int i = 1; i < PartyNode.SlotCount; i++)
        {
            if (party.Slots[i].Occupied != 0)
            {
                party.Slots[i].Handover = 1;
            }
        }

        await SendBareAsync(
            connection,
            ExProtocol.BuildMuHelperSyncAnswer(request.Echo, HelperSynced, request.Block),
            cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x60 PMATCHING half (sub_140007AD0:132-211)
    // ------------------------------------------------------------------

    /// <summary>
    /// The half of 0x60 the 2026-10-24 batch left out. Runs after the friend/roster/mail chain:
    ///   1. resolve the party by the member name (F490), empty → nothing happens;
    ///   2. locate the member's own 44-byte slot (7AD0:136-161);
    ///   3. refresh slot+12 = the connection's ServerCode (200 when the registration's [60]
    ///      byte is 1, 7AD0:162), slot+16 = connection index, slot+8 = number, slot+4 = 1;
    ///   4. <c>[PMATCHING][ConnectMember]</c> log;
    ///   5. leader only: <c>UPDATE PartyRenewaInfo SET LastUseDateTime/LastUseDate</c> - the only
    ///      SQL on the 0x60 path;
    ///   6. broadcast the 216-byte snapshot (FB90 with the third parameter 0);
    ///   7. slot+38 == 1 (a handover was pending) → send the 14-byte <c>0x17/01</c> to the
    ///      member's own connection with slot+40 in [10..11], then clear slot+38/+40. This is
    ///      the ONLY native sender of 0x17/01 outside the 0x17 handler itself.
    /// </summary>
    private async ValueTask RunPartyConnectAsync(
        OnlineMember node,
        ushort number,
        int routeSlot,
        CancellationToken cancellationToken)
    {
        PartyNode? party = _parties.FindByMember(node.Name);
        if (party is null)
        {
            return;
        }

        int index = party.FindSlot(node.Name);
        if (index < 0)
        {
            return;
        }

        PartySlot slot = party.Slots[index];
        GameServerEntry server = ResolveServer(routeSlot);
        int slotCode = server.Code60 == 1 ? 200 : server.StateByte;
        slot.LocalIndex = slotCode;
        slot.ConnSlot = routeSlot;
        slot.State = number;
        slot.Connected = 1;
        party.MemberCount = party.CountConnected();

        _log.Info($"[PMATCHING][ConnectMember] LeaderName:{party.LeaderName}, ConnectMemberName:{node.Name}");

        if (string.Equals(node.Name, party.LeaderName, StringComparison.OrdinalIgnoreCase))
        {
            await _repository
                .TouchPartyRenewaDateAsync(party.LeaderName, cancellationToken)
                .ConfigureAwait(false);
        }

        await BroadcastPartySnapshotAsync(party, broadcastOnly: false, cancellationToken).ConfigureAwait(false);

        if (slot.WaitFlag == 1)
        {
            ushort pendingNumber = (ushort)slot.WaitToken;
            byte[] handover = ExProtocol.BuildPartyHandoverAnswer(
                HandoverSameServer,
                number,
                pendingNumber,
                0xFFFF);
            await SendBareToSlotAsync(routeSlot, handover, cancellationToken).ConfigureAwait(false);
            slot.WaitFlag = 0;
            slot.WaitToken = 0xFFFF;
        }
    }

    // ------------------------------------------------------------------
    // The 216-byte C2 00 D8 A4 11 party snapshot (sub_14000FB90)
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_14000FB90: one 216-byte snapshot per occupied+connected slot, addressed to that
    /// slot's GameServer connection (slot+16, gated on &lt;= 0x13 at FB90:169).
    ///
    /// Header: [0..3] C2 00 D8 A4, [4] = 0x11, [8..11] member count (forced to 0 when the
    /// native passes a non-zero third parameter or the party has no member), [12..22] leader
    /// name (8+3 bytes), [24..27] party serial, [28..31] the RECIPIENT slot's +8, [32..35] the
    /// recipient slot index. Then five 36-byte member blocks at 36 + 36*i:
    ///   +0 occupied flag, +4 "is this the recipient's ServerCode" boolean, +8..15 name (8B),
    ///   +16..17 name tail (2B), +20 slot+8, +24 slot+12 + 1, +28 slot+32, +32 slot+37 flag.
    ///
    /// N-8 fix: the broadcastOnly form (FB90:107-110 `if (v6) v14 = 0`) leaves the five member
    /// blocks at the native's template instead of filling them - verified bytes of
    /// xmmword_14002BCC0/BCD0 in dump/EXDataServerU.exe: per block [0..19] = 0, [20..27] = -1
    /// (State and LocalIndex+1), [28..35] = 0.
    /// </summary>
    private async ValueTask BroadcastPartySnapshotAsync(
        PartyNode party,
        bool broadcastOnly,
        CancellationToken cancellationToken)
    {
        int count = party.CountConnected();
        for (int i = 0; i < PartyNode.SlotCount; i++)
        {
            PartySlot recipient = party.Slots[i];
            if (recipient.Occupied == 0 || recipient.Connected == 0 || recipient.ConnSlot < 0)
            {
                continue;
            }

            if (recipient.ConnSlot >= MaxConnections)
            {
                continue;
            }

            byte[] packet = BuildPartySnapshot(party, recipient, i, broadcastOnly || count < 1);
            await SendBareToSlotAsync(recipient.ConnSlot, packet, cancellationToken).ConfigureAwait(false);
        }
    }

    private static byte[] BuildPartySnapshot(PartyNode party, PartySlot recipient, int recipientIndex, bool empty)
    {
        byte[] packet = new byte[216];
        ExProtocol.InitializePartySnapshotBlocks(packet);
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), 216);
        packet[3] = 0xA4;
        packet[4] = 0x11;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), empty ? 0u : (uint)party.CountConnected());

        byte[] leader = new byte[ExProtocol.FriendNameLength];
        ExProtocol.WriteFixedString(leader, party.LeaderName);
        leader.AsSpan(0, 8).CopyTo(packet.AsSpan(12));
        leader.AsSpan(7, 3).CopyTo(packet.AsSpan(19));

        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(24, 4), (uint)party.Serial);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(28, 4), (uint)recipient.State);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(32, 4), (uint)recipientIndex);

        if (!empty)
        {
            ExProtocol.FillPartySnapshotBlocks(packet, party, recipient);
        }

        return packet;
    }

    // ------------------------------------------------------------------
    // Disconnect helpers used by RemoveServerUsersAsync
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_1400084D0 core: the friend-visible 0x62 0xFF fan-out plus the user-node unlink.
    /// Split out of the disconnect sweep so the 0x71 offline path and the socket teardown run
    /// the identical code (the native calls the same sub_1400084D0 from both).
    /// </summary>
    private async ValueTask RemoveMemberAndNotifyFriendsAsync(string name, CancellationToken cancellationToken)
    {
        OnlineMember? node = Find(name);
        if (node is null)
        {
            return;
        }

        await NotifyFriendsOfRemovalAsync(node, cancellationToken).ConfigureAwait(false);
        _members.TryRemove(node.Name, out _);
        _log.Info($"[UserManager] DisconnectMember : [Name:{node.Name}] [Slot:{node.ConnIndex}]");
    }

    /// <summary>sub_14000F350: clear the party slot; true when the member was in a party.</summary>
    private ValueTask<bool> PartySlotDisconnectAsync(string name, CancellationToken cancellationToken)
    {
        PartyNode? party = _parties.FindByMember(name);
        if (party is null)
        {
            return ValueTask.FromResult(false);
        }

        int index = party.FindSlot(name);
        if (index < 0)
        {
            return ValueTask.FromResult(false);
        }

        party.Slots[index].Disconnect();
        party.MemberCount = party.Slots.Count(static s => s.Occupied != 0);
        _log.Info(
            $"[PMATCHING][DisConnectMember]LeaderName:{party.LeaderName}, ConnectMemberName:{name}");
        return ValueTask.FromResult(true);
    }

    // ------------------------------------------------------------------
    // Bare sends (sub_140023AA0 - no 0xE1 wrapper, unlike the friend family)
    // ------------------------------------------------------------------

    private async ValueTask SendBareToSlotAsync(int slot, byte[] packet, CancellationToken cancellationToken)
    {
        ServerConnection? target = FindSlotConnection(slot);
        if (target is null)
        {
            _log.Info($"[Send] bare route slot {slot} has no connection, frame dropped (sub_140023AA0)");
            return;
        }

        await SendBareAsync(target, packet, cancellationToken).ConfigureAwait(false);
    }

    private ValueTask SendBareAsync(ServerConnection connection, byte[] packet, CancellationToken cancellationToken) =>
        SendRawAsync(connection, packet, cancellationToken);
}
