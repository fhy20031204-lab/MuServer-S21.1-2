using System.Security.Cryptography;

namespace MuServer.ChatServer;

/// <param name="ReinviteSlot">
/// The freed room slot the A2 one-shot re-invites (0 or 1). Purely a rewrite-side
/// bookkeeping value: the native keeps the same distinction in two state bytes
/// (room+180/181) and never puts a slot number into the auth row.
/// </param>
/// <param name="SenderIndex">
/// The native auth row's +20 dword: <c>AuthAdd(..., a5)</c> stores the A2 sender's
/// member index, every other mint stores -1, and <c>AuthGet</c> (0x140006370) copies
/// it into its out parameter before clearing the row to -1 (N-08). Both native lines
/// that print it - AC20's "[RoomIndex:%d] room out of range." and 0x140006490's
/// "Auth not used.. Close..%d" - must read THIS field, not the reinvited slot.
/// </param>
internal sealed record AuthenticationGrant(
    ushort AuthSlot,
    ushort RoomId,
    string Name,
    uint Token,
    DateTime ExpiresUtc,
    PendingChatMessage? PendingChat = null,
    byte? ReinviteSlot = null,
    byte? SenderIndex = null);

internal sealed record PendingChatMessage(byte SenderIndex, byte[] EncryptedPayload);

internal sealed record ChatRoomMember(int SessionId, byte Index, string Name);

internal sealed record JoinResult(
    ChatRoomMember JoinedMember,
    IReadOnlyList<ChatRoomMember> ExistingMembers,
    IReadOnlyList<ChatRoomMember> AllMembers,
    PendingChatMessage? PendingChat);

internal sealed record LeaveResult(ChatRoomMember LeftMember, IReadOnlyList<ChatRoomMember> RemainingMembers);

internal enum JoinFailure
{
    None,
    UnknownToken,
    RoomOutOfRange,
    RoomMissing,
    RoomFull,
    DuplicateName,
}

/// <summary>
/// Native A1 distinguishes "already connected" from "no tickets" by return code, and the
/// rewrite used to re-detect it by matching the message text (report #31 A-16). A typed
/// exception keeps the branch stable when a message is reworded.
/// </summary>
internal sealed class MemberAlreadyConnectedException() : InvalidOperationException(
    "Chat room member is already connected.");

/// <summary>Native AuthAdd table full (report #31 A-16: same dispatch problem).</summary>
internal sealed class AuthTableFullException() : InvalidOperationException(
    "All authentication slots are occupied.");

internal sealed class ChatRoomRegistry
{
    public const int MaximumRooms = 5000;
    public const int MaximumMembersPerRoom = 10;
    public const int MaximumAuthenticationGrants = 5000;

    private readonly object _sync = new();
    private readonly Dictionary<ushort, RoomState> _rooms = [];

    // Native table primitives log their own decision branches straight into the
    // server log (sub_140013100/31B0/13460/13610/06010/06490); the registry stays
    // logic-only and pipes the native wording out through these seams so it lands
    // in LOG with the native severities (report #29 log families).
    internal Action<string>? NativeInfo { get; set; }
    internal Action<string>? NativeWarn { get; set; }
    private readonly Dictionary<uint, AuthenticationGrant> _grants = [];
    private readonly HashSet<uint> _activeGrants = [];
    // N-01: tickets the native consumed (auth row state 2) WITHOUT a join - the
    // AC20 "room out of range" branch runs after AuthGet, so the row is already
    // used when AC20 decides to return. They must reject a replay exactly like
    // _activeGrants does, but they are never joined, so they have no Leave() to
    // retire them: the 10s sweep drops them silently when their 30s window ends
    // (native leaks the row forever because 0x140006490 only expires state==1;
    // retiring it keeps the 5000-slot table usable - registered in the ledger).
    private readonly HashSet<uint> _consumedGrants = [];

    public int RoomCount
    {
        get { lock (_sync) return _rooms.Count; }
    }

    public int PendingGrantCount
    {
        get { lock (_sync) return _grants.Count - _activeGrants.Count; }
    }

    public int ActiveGrantCount
    {
        get { lock (_sync) return _activeGrants.Count; }
    }

    /// <summary>
    /// Buffers the native lines a table primitive produces so they can be written
    /// AFTER the registry lock is released (report #31 A-04): every join/leave/create
    /// used to hold the single room mutex across a disk write, and a blocked stdout
    /// behind it froze all rooms. Order between info and warn lines is preserved.
    /// </summary>
    private sealed class LogCollector
    {
        private List<(bool Warn, string Text)>? _lines;

        public void Info(string text) => (_lines ??= []).Add((false, text));

        public void Warn(string text) => (_lines ??= []).Add((true, text));

        public void Flush(ChatRoomRegistry owner)
        {
            if (_lines is null)
            {
                return;
            }

            foreach ((bool warn, string text) in _lines)
            {
                if (warn)
                {
                    owner.NativeWarn?.Invoke(text);
                }
                else
                {
                    owner.NativeInfo?.Invoke(text);
                }
            }
        }
    }

    public void CleanupExpired()
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                CleanupExpiredUnsafe(events, sweepRooms: true);
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    /// <summary>TEST/PROBE ONLY (report C8 N-13): production creates rooms through
    /// <see cref="CreateRoomForUpstream"/> (which carries the native log family).</summary>
    public ushort CreateRoom()
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                return CreateRoomUnsafe(events);
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    /// <summary>TEST/PROBE ONLY (report C8 N-13): the transactional variant the benches use;
    /// production goes through the wire-compatible <see cref="CreateRoomForUpstream"/>.</summary>
    public (ushort RoomId, AuthenticationGrant Client, AuthenticationGrant Friend) CreateRoomWithGrants(
        string clientName,
        string friendName)
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                ushort roomId = CreateRoomUnsafe(events);
                try
                {
                    AuthenticationGrant client = RegisterUnsafe(events, roomId, clientName);
                    AuthenticationGrant friend = RegisterUnsafe(events, roomId, friendName);
                    return (roomId, client, friend);
                }
                catch
                {
                    RemoveRoomUnsafe(events, roomId);
                    throw;
                }
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    // NATIVE-QUIRK(sub_14000B980): empty names still answer success 1/1 with zero
    // tokens, a full room table keeps the -1 index (modeled as 0xFFFF), a failed
    // first ticket leaves the second at its initialized 0/success=1, and a failed
    // second ticket rolls the first back - all native init/rollback quirks.
    // Wire-compatible A0 outcome, including native zero/-1 initialization quirks.
    // Separate from the transactional helper used by local callers.
    // N-19: the three-line native family is emitted HERE, in native order - create
    // line (right after CreateRoom, BEFORE both AuthAdd calls), then the AuthAdd
    // branch lines, then the unconditional Successfully line. The host used to print
    // the create line after the registry had already flushed AuthAdd's warnings.
    public (ushort RoomId, AuthenticationGrant Client, AuthenticationGrant Friend, bool ClientSuccess, bool FriendSuccess)
        CreateRoomForUpstream(string clientName, string friendName)
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                ushort roomId = 0;
                AuthenticationGrant client = new(0, 0, clientName, 0, DateTime.UtcNow);
                AuthenticationGrant friend = new(0, 0, friendName, 0, DateTime.UtcNow);
                bool clientSuccess = true, friendSuccess = true;
                if (clientName.Length > 0 && friendName.Length > 0)
                {
                    try { roomId = CreateRoomUnsafe(events); }
                    catch (InvalidOperationException) { roomId = ushort.MaxValue; }
                    events.Info(
                        $"[Create Room][Name:{clientName}][Friend:{friendName}][RoomIndex:{(roomId == ushort.MaxValue ? -1 : roomId)}]");
                    client = client with { RoomId = roomId };
                    friend = friend with { RoomId = roomId };
                    try
                    {
                        // Native AuthAdd has no room argument, so even room=-1 issues tickets.
                        client = RegisterUnsafe(events, roomId, clientName, requireRoom: false);
                        try { friend = RegisterUnsafe(events, roomId, friendName, requireRoom: false); }
                        catch (InvalidOperationException)
                        {
                            friend = friend with { Token = uint.MaxValue };
                            friendSuccess = false;
                            RemoveGrantUnsafe(client.Token);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        client = client with { Token = uint.MaxValue };
                        clientSuccess = false;
                        // Second AuthAdd was skipped: its initialized token remains 0/success=1.
                    }
                }
                else
                {
                    // Native error-L1 carries the two raw name fields (the empty one
                    // shows as two spaces) and keeps RoomIndex at its 0 initialization.
                    events.Warn($"error-L1 : [ {clientName} ][ {friendName} ] RoomCreate fail");
                }

                // NATIVE-QUIRK(sub_14000B980): the Successfully line is UNCONDITIONAL
                // (failure paths print the raw negative AuthAdd code or the initialized
                // 0). A failed first ticket prints -1; a skipped second ticket prints 0.
                int nativeClientAuth = clientSuccess ? unchecked((int)client.Token) : -1;
                int nativeFriendAuth = !friendSuccess
                    ? (friend.Token == uint.MaxValue ? -1 : 0)
                    : unchecked((int)friend.Token);
                events.Info(
                    $"[Create Room][Name:{clientName}][Friend:{friendName}][RoomIndex:{(roomId == ushort.MaxValue ? -1 : roomId)}] " +
                    $"Successfully [aAuthIndex:{nativeClientAuth}][bAuthIndex:{nativeFriendAuth}]");

                return (roomId, client, friend, clientSuccess, friendSuccess);
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    public AuthenticationGrant Register(ushort roomId, string name)
    {
        // N-07: the empty-name branch must be reachable so the native AuthAdd line
        // ("Name -> Invalid Format ") is printed before the caller's own branch line;
        // the old pre-lock throw skipped RegisterUnsafe entirely and lost that line.
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                return RegisterUnsafe(events, roomId, name);
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    // TEST/PROBE ONLY (report C8 N-13): production destroys rooms through the 10s sweep
    // (RemoveRoomUnsafe via CleanupExpired) and retires tickets through Leave/expiry.
    public void RemoveRoom(ushort roomId)
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                RemoveRoomUnsafe(events, roomId);
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    // TEST/PROBE ONLY (report C8 N-13): production never revokes a ticket by hand - the
    // native AuthDel callers are Leave/AuthAdd-rollback and the 10s sweep.
    public void RevokeGrant(uint token)
    {
        lock (_sync)
        {
            RemoveGrantUnsafe(token);
        }
    }

    public bool TryCreateReinvite(
        ushort roomId,
        byte senderIndex,
        ReadOnlySpan<byte> encryptedPayload,
        out AuthenticationGrant? grant)
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                grant = null;
                if (!_rooms.TryGetValue(roomId, out RoomState? room))
                {
                    return false;
                }

                room.LastActivityUtc = DateTime.UtcNow;
                if (room.Members.Count >= 2)
                {
                    return false;
                }

                // NATIVE-QUIRK(sub_14000A660.c:38-66): slot 1 is probed FIRST whenever
                // its session slot is empty, and a spent one-shot (state 2) blocks the
                // reinvitation instead of falling through to slot 0.
                // Native sub_14000A660.c:38-66 is a two-level check, not a flat
                // slot preference: slot 1 is tried first whenever its session
                // slot is empty, and only a live slot-1 member falls through to
                // slot 0. A spent slot-1 one-shot (state 2) therefore blocks the
                // invitation instead of穿透 to slot 0 (2026-10-25 main-agent
                // review; the old else-if on the state check re-invited slot 0).
                int missingSlot = -1;
                bool slot1Free = !room.Members.Values.Any(member => member.Index == 1);
                if (slot1Free)
                {
                    if (room.PrimaryStates[1] == 1)
                    {
                        missingSlot = 1;
                    }
                }
                else if (!room.Members.Values.Any(member => member.Index == 0) && room.PrimaryStates[0] == 1)
                {
                    missingSlot = 0;
                }

                string? name = missingSlot >= 0 ? room.PrimaryNames[missingSlot] : null;
                if (string.IsNullOrEmpty(name))
                {
                    return false;
                }

                // NATIVE-QUIRK(sub_14000AC20.c:58-64): only a payload of 1..150 bytes
                // (Size-1 <= 149) is parked for the offline member; 0 or >150 parks nothing.
                PendingChatMessage? pendingChat = encryptedPayload.Length is > 0 and <= 150
                    ? new PendingChatMessage(senderIndex, encryptedPayload.ToArray())
                    : null;
                grant = RegisterUnsafe(
                    events,
                    roomId,
                    name,
                    pendingChat,
                    checked((byte)missingSlot),
                    // N-08: the native auth row's +20 dword is the FindByName result,
                    // i.e. the SENDER's member index - not the slot being reinvited.
                    senderIndex: senderIndex);
                room.PrimaryStates[missingSlot] = 2;
                return true;
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    /// <summary>
    /// Mirrors native CSRoomJoinUser (0x14000AC20) + AuthGet (0x140006370) + JoinUser
    /// (0x140013460). The ticket is NOT expired by wall clock here: the native join
    /// path has no <c>GetTickCount</c> at all and only the 10 s sweep (0x140006490)
    /// retires a 30 s ticket, so a ticket in its [30 s, 40 s) window still joins
    /// (report #31 N-5). Sweeping here would also re-introduce the O(5000) scan on
    /// the chat hot path.
    /// </summary>
    public bool TryJoin(
        ushort roomId,
        uint token,
        int sessionId,
        out JoinResult? result,
        out JoinFailure failure,
        out string? rejectedName)
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                result = null;
                failure = JoinFailure.None;
                rejectedName = null;
                // Tickets for another room are rejected as unknown instead of trusting the grant's room (hardening).
                if (!_grants.TryGetValue(token, out AuthenticationGrant? grant) ||
                    _activeGrants.Contains(token) ||
                    _consumedGrants.Contains(token) ||
                    grant.RoomId != roomId)
                {
                    failure = JoinFailure.UnknownToken;
                    return false;
                }

                rejectedName = grant.Name;
                // Native CSRoomJoinUser prints this right after AuthGet succeeds and
                // BEFORE JoinUser runs, so it also precedes the JoinUser < 0 line.
                events.Info(
                    $"[CSRoomJoinUser] Join Successfully [AuthIndex:{token}][Name:{grant.Name}]");
                // NATIVE-QUIRK(sub_14000AC20): the range check reads the packet's room
                // only after AuthGet succeeded, prints the +20 out-parameter in
                // [RoomIndex:%d] (the pending-chat sender feed; -1 for every ordinary
                // ticket), and returns WITHOUT an AuthDel - the row keeps its state.
                // N-01: AuthGet (0x140006370) sets the row to used (state 2) BEFORE
                // AC20 reaches the range check, so the ticket is spent even though it
                // never authorized anything. The old branch returned while the token
                // still looked unused, so the same ticket could be replayed against a
                // legal room id. The row stays in _grants (no AuthDel, as in the
                // native) but is marked consumed.
                if (roomId >= MaximumRooms)
                {
                    _consumedGrants.Add(token);
                    int nativeFeed = grant.SenderIndex is byte feed ? feed : -1;
                    events.Warn(
                        $"[CSRoomJoinUser][RoomIndex:{nativeFeed}] room out of range.");
                    failure = JoinFailure.RoomOutOfRange;
                    return false;
                }

                if (!_rooms.TryGetValue(roomId, out RoomState? room))
                {
                    events.Warn(
                        $"[RoomManager][JoinUser][RoomIndex:{roomId}] the room you are trying to enter is not being used.");
                    RemoveGrantUnsafe(token);
                    failure = JoinFailure.RoomMissing;
                    return false;
                }

                var existing = room.Members.Values.OrderBy(member => member.Index).ToList();
                if (existing.Count >= MaximumMembersPerRoom)
                {
                    // Native sub_140012BD0 prints this line only for the 12th member
                    // (it admits the 11th because the door is `UserCount <= 10`, then
                    // overwrites slot 0 - a defect that is not reproduced). Keeping
                    // the 10-member cap moves the line one admission earlier.
                    events.Warn(
                        $"[RoomInfo][AddUser] UserCount Overflow [{existing.Count}/{MaximumMembersPerRoom}]");
                    RemoveGrantUnsafe(token);
                    failure = JoinFailure.RoomFull;
                    return false;
                }

                if (room.Members.ContainsKey(sessionId) ||
                    existing.Any(member => member.Name.Equals(grant.Name, StringComparison.Ordinal)))
                {
                    events.Warn(
                        $"[RoomInfo][AddUser] SearchUser , User Already Registered [Name:{grant.Name}][Index:{sessionId}]");
                    RemoveGrantUnsafe(token);
                    failure = JoinFailure.DuplicateName;
                    return false;
                }

                HashSet<byte> usedIndices = existing.Select(member => member.Index).ToHashSet();
                byte memberIndex = Enumerable.Range(0, MaximumMembersPerRoom)
                    .Select(value => (byte)value)
                    .First(value => !usedIndices.Contains(value));
                var member = new ChatRoomMember(sessionId, memberIndex, grant.Name);
                room.Members.Add(sessionId, member);
                room.SlotNames[memberIndex] = grant.Name;
                // NATIVE-QUIRK(sub_140012BD0): the Join Successfully line feeds the
                // SESSION id into Slot:%d and the SLOT index into UserCount:%d - the
                // native's argument feeds are swapped against its own labels.
                events.Info(
                    $"[RoomInfo][AddUser] Join Successfully [AuthIndex:{token}][Name:{grant.Name}][Slot:{sessionId}][UserCount:{memberIndex}]");
                _activeGrants.Add(token);
                // NATIVE-QUIRK(0x140012BD0): the primary-name write only happens while
                // the slot state != 1 - a spent one-shot (state 2) never overwrites it.
                // Native AddUser snapshots the two primary names once (state 0 -> 1)
                // and keeps them across slot turnover while the state stays 1.
                if (memberIndex < 2 && room.PrimaryStates[memberIndex] != 1)
                {
                    room.PrimaryNames[memberIndex] = grant.Name;
                    room.PrimaryStates[memberIndex] = 1;
                }

                var all = room.Members.Values.OrderBy(value => value.Index).ToList();
                result = new JoinResult(member, existing, all, grant.PendingChat);
                return true;
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    public LeaveResult? Leave(int sessionId, ushort roomId, uint token)
    {
        var events = new LogCollector();
        try
        {
            lock (_sync)
            {
                _grants.TryGetValue(token, out AuthenticationGrant? grant);
                RemoveGrantUnsafe(token);
                if (roomId >= MaximumRooms)
                {
                    events.Warn($"[RoomManager][LogoutUser][RoomIndex:{roomId}] room out of range.");
                    return null;
                }

                if (!_rooms.TryGetValue(roomId, out RoomState? room))
                {
                    events.Warn($"[RoomManager][LogoutUser][RoomIndex:{roomId}] room not created.");
                    return null;
                }

                if (!room.Members.Remove(sessionId, out ChatRoomMember? member))
                {
                    // NATIVE-QUIRK(sub_140013610): "[Name%s]" has no colon and the line
                    // reads "room Del User." although the member was NOT found.
                    events.Warn(
                        $"[RoomManager][LogoutUser][RoomIndex:{roomId}][Name{grant?.Name ?? string.Empty}] room Del User.");
                    return null;
                }

                var remaining = room.Members.Values.OrderBy(value => value.Index).ToList();
                // Native sub_140012E30 only removes the member; the 10s room sweep
                // (0x140013550) destroys empty rooms later.
                return new LeaveResult(member, remaining);
            }
        }
        finally
        {
            events.Flush(this);
        }
    }

    public IReadOnlyList<ChatRoomMember> GetMembers(ushort roomId)
    {
        lock (_sync)
        {
            return _rooms.TryGetValue(roomId, out RoomState? room)
                ? room.Members.Values.OrderBy(member => member.Index).ToList()
                : [];
        }
    }

    public bool RoomExists(ushort roomId)
    {
        lock (_sync)
        {
            return _rooms.ContainsKey(roomId);
        }
    }

    public IReadOnlyList<string?> GetSlotNames(ushort roomId)
    {
        lock (_sync)
        {
            return _rooms.TryGetValue(roomId, out RoomState? room)
                ? (string?[])room.SlotNames.Clone()
                : new string?[10];
        }
    }

    /// <summary>
    /// Room-dimension view for status.json (report #29: "who is in a room with whom,
    /// which slot holds which name" was only visible in MESSAGE_LOG). Cloned under
    /// the lock; empty rooms (tickets issued, nobody joined yet) appear with empty
    /// slot names. The caller throttles it (report #31 N-1): the sort and the clones
    /// must not run on the accept path.
    /// </summary>
    public sealed record RoomView(ushort RoomId, string?[] SlotNames, byte[] PrimaryStates, DateTime LastActivityUtc);

    public IReadOnlyList<RoomView> SnapshotRooms()
    {
        lock (_sync)
        {
            return _rooms.Values
                .OrderBy(room => room.Id)
                .Select(room => new RoomView(
                    room.Id,
                    (string?[])room.SlotNames.Clone(),
                    (byte[])room.PrimaryStates.Clone(),
                    room.LastActivityUtc))
                .ToList();
        }
    }

    private void CleanupExpiredUnsafe(LogCollector events, bool sweepRooms = false)
    {
        DateTime now = DateTime.UtcNow;
        foreach (AuthenticationGrant expired in _grants
                     .Where(pair => !_activeGrants.Contains(pair.Key) && pair.Value.ExpiresUtc < now)
                     .Select(pair => pair.Value)
                     .ToList())
        {
            // Native sub_140006490 prints name, the +20 feed (-1 when the ticket was
            // never an A2 reinvite) and the FULL token, severity Info - but only for
            // rows it retires from state 1. A ticket spent by AuthGet without a join
            // (N-01, the AC20 out-of-range branch) is state 2 there and prints
            // nothing, so the rewrite retires it silently as well.
            if (!_consumedGrants.Contains(expired.Token))
            {
                int nativeFeed = expired.SenderIndex is byte feed ? feed : -1;
                events.Info(
                    $"[Name:{expired.Name}] Auth not used.. Close..{nativeFeed} (AuthKey:{expired.Token})");
            }

            RemoveGrantUnsafe(expired.Token);
        }

        if (!sweepRooms) return;

        foreach (ushort roomId in _rooms
                     .Where(pair =>
                         pair.Value.Members.Count == 0 &&
                         pair.Value.LastActivityUtc < now.AddSeconds(-10))
                     .Select(pair => pair.Key)
                     .ToList())
        {
            // Native 0x140013550 destroys the empty room; the tickets that still
            // reference it must die with it. Otherwise a recycled room id would
            // accept a token minted for the previous room and deliver its pending
            // chat to the wrong member.
            RemoveRoomUnsafe(events, roomId);
        }
    }

    private ushort CreateRoomUnsafe(LogCollector events)
    {
        for (ushort roomId = 0; roomId < MaximumRooms; roomId++)
        {
            if (!_rooms.ContainsKey(roomId))
            {
                _rooms.Add(roomId, new RoomState(roomId));
                return roomId;
            }
        }

        events.Warn("[RoomManager][CreateRoom] All the rooms are occupied.");
        throw new InvalidOperationException("All chat rooms are occupied.");
    }

    private AuthenticationGrant RegisterUnsafe(
        LogCollector events,
        ushort roomId,
        string name,
        PendingChatMessage? pendingChat = null,
        byte? reinviteSlot = null,
        bool requireRoom = true,
        byte? senderIndex = null)
    {
        // NATIVE-QUIRK(sub_140006010): the empty-name branch is checked FIRST and prints
        // its own line before returning -1; the caller's branch line follows it.
        if (string.IsNullOrEmpty(name))
        {
            events.Warn("[AuthManager][AddUser] Name -> Invalid Format ");
            throw new ArgumentException("A chat client name is required.", nameof(name));
        }

        if (!_rooms.TryGetValue(roomId, out RoomState? room) && requireRoom)
        {
            throw new ArgumentOutOfRangeException(nameof(roomId), "Chat room does not exist.");
        }

        if (_grants.Count >= MaximumAuthenticationGrants)
        {
            events.Warn("[AuthManager][AddUser] All the Auth are occupied.");
            throw new AuthTableFullException();
        }

        if (room is not null && room.Members.Values.Any(member =>
                member.Name.Equals(name, StringComparison.Ordinal)))
        {
            throw new MemberAlreadyConnectedException();
        }

        HashSet<ushort> usedAuthSlots = _grants.Values.Select(grant => grant.AuthSlot).ToHashSet();
        ushort authSlot = Enumerable.Range(0, MaximumAuthenticationGrants)
            .Select(value => (ushort)value)
            .First(value => !usedAuthSlots.Contains(value));

        uint token;
        do
        {
            token = (uint)((RandomNumberGenerator.GetInt32(1000, 2000) * 0x10000) + authSlot);
        }
        while (_grants.ContainsKey(token));

        var grant = new AuthenticationGrant(
            authSlot,
            roomId,
            name,
            token,
            DateTime.UtcNow.AddSeconds(30),
            pendingChat,
            reinviteSlot,
            senderIndex);
        _grants.Add(token, grant);
        return grant;
    }

    private void RemoveGrantUnsafe(uint token)
    {
        // Native AuthDel never resets the room's one-shot A2 state.
        _activeGrants.Remove(token);
        _consumedGrants.Remove(token);
        _grants.Remove(token);
    }

    private void RemoveRoomUnsafe(LogCollector events, ushort roomId)
    {
        // NATIVE-QUIRK(sub_1400131B0): the destroy logs its own outcome on every
        // branch - including the sweep-driven "deleted correctly" Info line.
        if (roomId >= MaximumRooms)
        {
            events.Warn($"[RoomManager][DestroyRoom][RoomIndex:{roomId}] room out of range.");
            return;
        }

        if (!_rooms.ContainsKey(roomId))
        {
            events.Warn($"[RoomManager][DestroyRoom][RoomIndex:{roomId}] room not created.");
            return;
        }

        _rooms.Remove(roomId);
        events.Info($"[RoomManager][DestroyRoom][RoomIndex:{roomId}] room was deleted correctly.");
        foreach (uint token in _grants
                     .Where(pair => pair.Value.RoomId == roomId)
                     .Select(pair => pair.Key)
                     .ToList())
        {
            RemoveGrantUnsafe(token);
        }
    }

    private sealed class RoomState(ushort id)
    {
        public ushort Id { get; } = id;
        public DateTime LastActivityUtc { get; set; } = DateTime.UtcNow;
        public Dictionary<int, ChatRoomMember> Members { get; } = [];
        public string?[] SlotNames { get; } = new string?[10];
        public string?[] PrimaryNames { get; } = new string?[2];
        public byte[] PrimaryStates { get; } = new byte[2];
    }
}
