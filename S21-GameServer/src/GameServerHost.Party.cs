using System.Collections.Concurrent;
using System.Buffers.Binary;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    // A target can have one outstanding invitation, matching the single pending
    // inviter fields carried by the native session object.
    private sealed record PartyInvite(int InviterId, long InviterToken, long TargetToken);
    // PartyNumber and the five-slot roster form one logical value. All host-side
    // transitions (invite, accept, close) take this gate so two concurrent accepts
    // cannot create competing rosters for the same leader.
    private readonly object _partyLifecycleSync = new();
    private readonly ConcurrentDictionary<int, PartyInvite> _partyInviters = new();
    private int _partyCleanupSubscribed;

    private void HandlePartyRequest(ClientSession inviter, ReadOnlySpan<byte> packet)
    {
        EnsurePartyCleanupSubscription();
        if (!TradePartyProtocol.TryReadBigEndianUInt16(packet, TradePartyProtocol.PartyRequestTargetOffset,
                out ushort targetId) || targetId == inviter.Id) { return; }

        ClientSession? target;
        lock (_partyLifecycleSync)
        {
            if (!IsCurrentPartySession(inviter) || _clientListener is null
                || !_clientListener.TryGetSession(targetId, out target) || target is null
                || !IsCurrentPartySession(target)
                || inviter.Attributes is not { } inviterAttrs || target.Attributes is not { } targetAttrs
                || inviterAttrs.MapNumber != targetAttrs.MapNumber) { return; }

            GameObject? inviterGo = _objectTable?.GetUser(inviter.Id);
            GameObject? targetGo = _objectTable?.GetUser(target.Id);
            if (inviterGo is null || targetGo is null) { return; }
            int partyNumber = GetGoInt(inviterGo, "PartyNumber");
            if (GetGoInt(targetGo, "PartyNumber") >= 0
                || ((uint)partyNumber <= GameObjectPartyTable.MaxPartyNumber
                    && GameObjectPartyTable.GetMembers(partyNumber).Length >= TradePartyProtocol.PartyListMaxMembers)) { return; }

            _partyInviters[target.Id] = new PartyInvite(inviter.Id, inviter.SessionToken, target.SessionToken);
        }
        byte[] request = [TradePartyProtocol.FrameHeadC1, 5, TradePartyProtocol.CgPartyRequest,
            (byte)(inviter.Id >> 8), (byte)inviter.Id];
        _ = SendToClientAsync(target, request);
    }

    private void HandlePartyRequestResult(ClientSession member, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < TradePartyProtocol.PartyTargetFrameMinimumLength
            || !TradePartyProtocol.TryReadBigEndianUInt16(packet, TradePartyProtocol.PartyResultTargetOffset,
                out ushort statedInviter)) { return; }

        ClientSession? inviter = null;
        byte[]? rejectionReply = null;
        bool joined = false;
        int joinedParty = -1;
        lock (_partyLifecycleSync)
        {
            if (!IsCurrentPartySession(member)
                || !_partyInviters.TryGetValue(member.Id, out PartyInvite? invite)
                || statedInviter != invite.InviterId || invite.TargetToken != member.SessionToken
                || _clientListener is null
                || !_clientListener.TryGetSession(invite.InviterId, out inviter)
                || inviter is null || inviter.SessionToken != invite.InviterToken
                || !IsCurrentPartySession(inviter)) { return; }

            if (packet[TradePartyProtocol.PartyResultAcceptOffset] == 0)
            {
                _partyInviters.TryRemove(member.Id, out _);
                // Native 0x41 rejection reports result 1 to the inviter only.
                rejectionReply = TradePartyProtocol.BuildPartyResult(1);
            }
            else
            {
                GameObject? inviterGo = _objectTable?.GetUser(inviter.Id);
                GameObject? memberGo = _objectTable?.GetUser(member.Id);
                if (inviterGo is null || memberGo is null
                    || inviter.Attributes is not { } inviterAttrs || member.Attributes is not { } memberAttrs
                    || inviterAttrs.MapNumber != memberAttrs.MapNumber
                    || GetGoInt(memberGo, "PartyNumber") >= 0) { return; }

                int partyNumber = GetGoInt(inviterGo, "PartyNumber");
                bool created = false;
                if ((uint)partyNumber > GameObjectPartyTable.MaxPartyNumber)
                {
                    if (!GameObjectPartyTable.TryCreate(inviter.Id, out partyNumber)) { return; }
                    created = true;
                }
                if (!GameObjectPartyTable.TryAddMember(partyNumber, member.Id))
                {
                    if (created) { _ = GameObjectPartyTable.RemoveParty(partyNumber); }
                    return;
                }

                // No ActionSync locks here: close callbacks already run under one
                // session's ActionSync, and taking another session lock risks
                // cross-invite deadlock. The lifecycle gate protects this pair.
                inviterGo.TrySet("PartyNumber", partyNumber);
                memberGo.TrySet("PartyNumber", partyNumber);
                inviter.PartyNumber = partyNumber;
                member.PartyNumber = partyNumber;
                _partyInviters.TryRemove(member.Id, out _);
                joined = true;
                joinedParty = partyNumber;
            }
        }
        if (rejectionReply is not null && inviter is not null)
        {
            _ = SendToClientAsync(inviter, rejectionReply);
        }
        else if (joined) { BroadcastPartyRoster(joinedParty); }
    }

    /// <summary>
    /// 0x43 CGPartyDelMemberRecv（wire 0xC3）：名字定位队内槽，非队长只能退出自己；队长可移除队员。
    /// 原版 sub_1404E3420 由 sub_140268890 按 [4..13] 名字回写成员槽号到 [3]，再更新 roster。
    /// </summary>
    private void HandlePartyDeleteMember(ClientSession requester, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < TradePartyProtocol.PartyDeleteFrameMinimumLength
            || !requester.CanActInGame()) { return; }

        string targetName = GameProtocol.ReadFixedString(
            packet.Slice(TradePartyProtocol.PartyDeleteNameOffset, TradePartyProtocol.PartyDeleteNameLength));
        if (string.IsNullOrWhiteSpace(targetName)) { return; }

        ClientSession? target = null;
        int partyNumber;
        int[] remaining;
        lock (_partyLifecycleSync)
        {
            if (!IsCurrentPartySession(requester) || _clientListener is null
                || _objectTable?.GetUser(requester.Id) is not { } requesterGo) { return; }

            partyNumber = GetGoInt(requesterGo, "PartyNumber");
            int[] members = GameObjectPartyTable.GetMembers(partyNumber);
            if (members.Length == 0) { return; }

            foreach (int memberId in members)
            {
                if (!_clientListener.TryGetSession(memberId, out ClientSession? candidate) || candidate is null
                    || !IsCurrentPartySession(candidate)
                    || !string.Equals(candidate.CharacterName, targetName, StringComparison.Ordinal)) { continue; }
                target = candidate;
                break;
            }
            if (target is null || !members.Contains(target.Id)) { return; }

            bool requesterIsLeader = members[0] == requester.Id;
            if (target.Id != requester.Id && !requesterIsLeader) { return; }

            if (!GameObjectPartyTable.TryRemoveMember(partyNumber, target.Id)) { return; }
            _objectTable?.GetUser(target.Id)?.TrySet("PartyNumber", -1);
            target.PartyNumber = -1;
            remaining = GameObjectPartyTable.GetMembers(partyNumber);
            foreach (int memberId in remaining)
            {
                if (_clientListener.TryGetSession(memberId, out ClientSession? survivor) && survivor is not null
                    && IsCurrentPartySession(survivor))
                {
                    _objectTable?.GetUser(memberId)?.TrySet("PartyNumber", partyNumber);
                    survivor.PartyNumber = partyNumber;
                }
            }
        }

        // 0x43 is emitted by native sub_1404E5F40 with a value derived from each
        // recipient's +2140 state; the direct 0x43 handler does not prove a fixed 1.
        // Clear the removed client's roster and refresh the surviving members instead.
        _ = SendToClientAsync(target, TradePartyProtocol.BuildEmptyPartyList());
        if (remaining.Length > 0) { BroadcastPartyRoster(partyNumber); }
        else { SendExPartyFinalLeaderExit(partyNumber, target); }
    }

    /// <summary>以当前有效会话构造原版 C1 len 42 ok count + 44B×N roster，并发给每个队员。</summary>
    private void BroadcastPartyRoster(int partyNumber)
    {
        if (_clientListener is null) { return; }
        List<(ClientSession Session, byte[] Record)> snapshot = [];
        lock (_partyLifecycleSync)
        {
            if (!GameObjectPartyTable.IsParty(partyNumber) || _clientListener is null) { return; }
            int[] members = GameObjectPartyTable.GetMembers(partyNumber);
            for (int slot = 0; slot < members.Length; slot++)
            {
                int memberId = members[slot];
                if (!_clientListener.TryGetSession(memberId, out ClientSession? session) || session is null
                    || !IsCurrentPartySession(session) || string.IsNullOrEmpty(session.CharacterName)
                    || _objectTable?.GetUser(memberId) is not { } go
                    || GetGoInt(go, "PartyNumber") != partyNumber) { continue; }

                byte[] recordBytes = new byte[TradePartyProtocol.PartyListRecordLength];
                Span<byte> record = recordBytes;
                GameProtocol.WriteFixedString(record[..10], session.CharacterName);
                record[10] = (byte)slot;
                BinaryPrimitives.WriteUInt16LittleEndian(record.Slice(12, 2),
                    (ushort)(GetGoInt(go, "MasterLevel") + GetGoInt(go, "Level")));
                BinaryPrimitives.WriteUInt16LittleEndian(record.Slice(14, 2), (ushort)GetGoInt(go, "Map"));
                record[16] = (byte)GetGoInt(go, "X");
                record[17] = (byte)GetGoInt(go, "Y");
                BinaryPrimitives.WriteInt32LittleEndian(record.Slice(20, 4), GetGoInt(go, "Life"));
                BinaryPrimitives.WriteInt32LittleEndian(record.Slice(24, 4), GetGoInt(go, "MaxLife") + GetGoInt(go, "AddLife"));
                int serverChannel = GetGoInt(go, "m_nServerChannel");
                BinaryPrimitives.WriteInt32LittleEndian(record.Slice(28, 4),
                    serverChannel <= 199 ? serverChannel % 20 : serverChannel);
                BinaryPrimitives.WriteInt32LittleEndian(record.Slice(32, 4), GetGoInt(go, "Mana"));
                BinaryPrimitives.WriteInt32LittleEndian(record.Slice(36, 4), GetGoInt(go, "MaxMana") + GetGoInt(go, "AddMana"));
                // Byte 41 comes from an optional native pointer at +4480; that pointer has no producer/model here.
                snapshot.Add((session, recordBytes));
            }
        }

        if (snapshot.Count == 0) { return; }
        byte[] records = new byte[snapshot.Count * TradePartyProtocol.PartyListRecordLength];
        for (int i = 0; i < snapshot.Count; i++)
        {
            snapshot[i].Record.CopyTo(records, i * TradePartyProtocol.PartyListRecordLength);
        }
        byte[] frame = TradePartyProtocol.BuildPartyList(
            1, (byte)snapshot.Count, records);
        foreach ((ClientSession session, _) in snapshot)
        {
            if (IsCurrentPartySession(session))
            {
                _ = SendToClientAsync(session, frame);
            }
        }

        // ★ 2026-10-26 G4：本地球队 roster 变化是 0xA4/07(换队长) / 0xA4/11(快照重播) / 0xA4/12(成员同步)
        //   这三支在 GS 侧的**唯一真实触发点**（原版没有对应的 CG 入口，见 GameServerHost.EXDataServer.cs）。
        SendExPartyRosterRefresh(partyNumber);
    }

    private void EnsurePartyCleanupSubscription()
    {
        if (_clientListener is { } listener && Interlocked.Exchange(ref _partyCleanupSubscribed, 1) == 0)
        {
            listener.SessionClosing += OnPartySessionClosing;
        }
    }

    private void OnPartySessionClosing(ClientSession closing)
    {
        int partyToRefresh = -1;
        bool partyDisbanded = false;
        lock (_partyLifecycleSync)
        {
            foreach (var (targetId, invite) in _partyInviters.ToArray())
            {
                if (targetId == closing.Id && invite.TargetToken == closing.SessionToken
                    || invite.InviterId == closing.Id && invite.InviterToken == closing.SessionToken)
                {
                    _partyInviters.TryRemove(targetId, out _);
                }
            }

            // A reused numeric session id belongs to the new token, so clear only
            // the closing session's property object and roster identity.
            if (_clientListener?.TryGetSession(closing.Id, out ClientSession? current) == true
                && current is not null && !ReferenceEquals(current, closing)) { return; }
            if (!GameObjectPartyTable.TryRemoveMemberFromAnyParty(closing.Id, out int oldParty)) { return; }
            _objectTable?.GetUser(closing.Id)?.TrySet("PartyNumber", -1);
            closing.PartyNumber = -1;
            partyToRefresh = oldParty;
            if (!GameObjectPartyTable.IsParty(oldParty))
            {
                partyDisbanded = true;
            }
            else
            {
                foreach (int memberId in GameObjectPartyTable.GetMembers(oldParty))
                {
                    if (_clientListener?.TryGetSession(memberId, out ClientSession? member) != true || member is null
                        || !IsCurrentPartySession(member)) { continue; }
                    _objectTable?.GetUser(memberId)?.TrySet("PartyNumber", oldParty);
                    member.PartyNumber = oldParty;
                }
            }
        }
        if (partyDisbanded) { SendExPartyFinalLeaderExit(partyToRefresh, closing); }
        else if (partyToRefresh >= 0) { BroadcastPartyRoster(partyToRefresh); }
    }

    private bool IsCurrentPartySession(ClientSession session) =>
        !session.IsClosing && session.CanActInGame()
        && _clientListener?.TryGetSession(session.Id, out ClientSession? current) == true
        && ReferenceEquals(current, session) && current.SessionToken == session.SessionToken;
}
