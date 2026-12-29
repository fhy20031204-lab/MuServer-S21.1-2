using System.Collections.Concurrent;
using System.Buffers.Binary;

namespace MuServer.JoinServer;

/// <summary>
/// One entry of the native account state table (<c>sub_140002750</c> looks it up
/// by an FNV-1a hash of the lowercased account, <c>sub_1400029C0</c> writes it,
/// <c>sub_140002DA0</c> removes it).
/// <para>
/// Field map recovered from the writer <c>sub_1400029C0</c>
/// (<c>JoinServer_recovered.c:836-1041</c>, source struct <c>+0x00..+0xB0</c>
/// lands on record <c>+0x30..+0xE0</c>) and the readers:
/// </para>
/// <code>
/// record +0x30  account (11B, lowercased)                       -> Account
/// record +0x38  (not a field) tail of the 11-byte account string.
///               FUN_140002750 copies the +0x30..+0x3F window as two qwords
///               (C:770-772) and every writer hands the same pair straight back
///               (C:8800-8801), so this is string padding, not a value slot. The
///               earlier revision listed it as "AccountIndex" — see the
///               CORRECTION below.
/// record +0x40  AccountIndex from AccountCharacter              -> AccountIndex
///               (writer: head 0x40 does SELECT AccountIndex FROM
///               AccountCharacter and stores it, C:9286-9290 + C:9295
///               `local_f8 = local_140`, snapshot+0x10 -> record+0x40 per C:794.
///               Readers: the C1 20 30 force-logout at [24..31) (C:7825), the
///               sweep-pushed C1 28 02 at [24..31) (FUN_14000dc30, param_4), and
///               the head-0x04 reply at [80..87) (C:8722). A GameServer keeps
///               what it read at reply [24..31) as its session identity and
///               echoes that back on heads 0x02 / 0x03 / 0x05, so these three
///               frames must carry the same number.)
/// record +0x48  password copy                                    -> Password
///               MEMB_INFO.memb__pwd copied into the record by the head-0x40
///               builder (writer <c>C:9226-9234</c>, <c>strncpy_s(...,0x10,
///               ...,0xf)</c>); the plaintext login branch compares the request
///               against THIS copy and never re-reads MEMB_INFO
///               (reader <c>C:7797</c> <c>FUN_14001d642(packet+0x11, &amp;copy)</c>).
/// record +0x58  IP                (MEMB_STAT on the 0x40 path; sweep log labels it IpAddress)
/// record +0x68  hardware id       (the AllowConectionManager HBID key)
/// record +0xB0  (u16 filler)      +0xB2 UserIndex  (login/0x40 request +4)
/// record +0xB4  memb_guid                                        -> MemberGuid
///               MEMB_INFO.memb_guid (<c>atoi</c> on the 0x40 path,
///               <c>C:9236-9242</c>); carried into the 0x02/C1 28 02 replies.
/// record +0xB8  server code of the REGISTERED server that owns the record
/// record +0xBA  move flag        (cleanup predicate, see FUN_140002540)
/// record +0xBC  move tick       (GetTickCount when the flag was raised)
/// record +0xC0  LastServerCode  +0xC2 NextServerCode  +0xC4 Map
/// record +0xC6  Map tail byte   +0xC7 Map tail byte
/// record +0xC8  16-byte state stamp (four GetTickCount-derived dwords written by
///               head 0x03; head 0x04 compares request +0x20 against it)
/// record +0xD8  rate window start  +0xDC rate counter (head 0x03 limiter)
/// record +0xE0  three bytes copied from the 0x03 request at +0x36 / +0x37 / +0x38
///               and echoed by head 0x04 at response [50..52]
/// </code>
/// <para>
/// CORRECTION (<c>16-JoinServer-S21原版逐功能对照与缺口_2026-10-24.md</c> §七.8):
/// the earlier revision of this table claimed to be the "complete" recovery of
/// <c>sub_1400029C0</c> while it silently omitted <c>+0x48</c> (the
/// <c>MEMB_INFO.memb__pwd</c> copy) and <c>+0xB4</c> (<c>memb_guid</c>). Both are
/// now listed above and materialised as <see cref="AccountSession.Password"/> /
/// <see cref="AccountSession.MemberGuid"/>. The omission was the root cause of
/// D-14/D-25 (§三.12): the plaintext login branch could not compare against the
/// record's own copy because the copy did not exist in the model, so it re-queried
/// <c>MEMB_INFO</c> on every login and answered from a different source than the
/// original.
/// </para>
/// <para>
/// CORRECTION (2026-10-25): the same table also claimed <c>+0x38</c> held the
/// AccountIndex and that <c>+0x40</c> was a distinct "identity block" fed from the
/// request's <c>+0x18</c>. Neither is true. <c>+0x40</c> <b>is</b> the AccountIndex
/// (C:9295), no native handler ever takes a qword from <c>+0x18</c> (head 0x04 reads
/// it as the tail of the 11-byte account echo, C:8685), and the model's
/// <c>Identity</c> field was therefore a phantom: records created from the native
/// 18-byte head-0x40 frame carried <c>0</c> there, so the kick and the sweep push
/// sent <c>0</c> where the GameServer expected its account index. The field is
/// removed; every reader of record <c>+0x40</c> now uses
/// <see cref="AccountSession.AccountIndex"/>.
/// </para>
/// <para>
/// IMPORTANT: <see cref="ServerCode"/> is the code of the server that registered
/// the connection, NOT the request's <c>+4</c> word. The previous revision
/// overloaded one field for both, which is why the head-0x30 owner lookup
/// (<c>JoinServerHost.HandleAccountQueryAsync</c>) could never match anything.
/// </para>
/// </summary>
internal sealed record AccountSession(
    string Account,
    ushort ServerCode,
    string IpAddress,
    string HardwareId,
    string SerialNumber,
    byte[] StateStamp,
    DateTime ConnectedUtc,
    DateTime LastUpdateUtc,
    uint UpdateCount,
    int OwnerConnectionId = -1,
    long Generation = 0,
    ushort UserIndex = 0,
    bool MoveFlag = false,
    DateTime MovedUtc = default,
    ushort LastServerCode = 0,
    ushort NextServerCode = 0,
    ushort Map = 0,
    byte MapTail6 = 0,
    byte MapTail7 = 0,
    byte MoveTail36 = 0,
    byte MoveTail37 = 0,
    byte MoveTail38 = 0,
    // Native record+0x40 (NOT +0x38 — see the field map above): the AccountIndex
    // head 0x40 selects from AccountCharacter. Echoed to the GameServer at reply
    // [24..31), and carried by the C1 20 30 kick, the sweep C1 28 02 and the
    // head-0x04 reply [80..87).
    long AccountIndex = 0,
    uint RateWindowStart = 0,
    uint RateCount = 0,
    // --- appended 2026-10-24; every earlier parameter keeps its position so that
    // --- existing call sites (Host, SelfTest, IntegrationSelfTest) still compile.
    // Native record+0x48: the 16-byte copy of MEMB_INFO.memb__pwd taken when head
    // 0x40 built the record (writer C:9226-9234). The plaintext login branch
    // (MD5Encryption=0) compares the request's password against THIS value
    // (reader C:7797) -- it never re-reads MEMB_INFO.
    string Password = "",
    // Native record+0xB4: MEMB_INFO.memb_guid (atoi on the 0x40 path, C:9236-9242).
    int MemberGuid = 0)
{
    /// <summary>True while a 0x40 first-connect owns the key but has not committed it.</summary>
    public bool IsReservation { get; init; }

    // JS26-11 (缺口总账 2026-10-26 §三): AccountSession.IsFresh had zero callers
    // and its 10-minute-idle semantics died with the §0 lifecycle rewrite; removed.
}

/// <summary>
/// In-memory mirror of the native account state table. See
/// <see cref="AccountSession"/> for the recovered field map.
/// <para>
/// Lifecycle (native, corrected 2026-11-05 by the 8-case matrix — the pre-D-42
/// claim "head 0x01 never touches it" was the divergence JS-D.json D-42
/// registered): the record is created by head 0x40 (initial connect,
/// <c>sub_14000D480</c> — which REQUIRES the record to be absent, see
/// <c>recovered.c:9145-9146</c>) <b>and by the head-0x01 success branch</b>
/// (proved behaviourally: 0x01 → 0x40 on one connection answers 25; a second
/// GameServer's 0x01 answers 3 + kick — both need a record the login built;
/// the success continuation is Themida-VM'd, <see cref="TryAddLogin"/> carries
/// the full citation), rewritten by head 0x03 (move, flag raised), rewritten by
/// head 0x04 (reconnect, flag required and cleared) and rewritten by case 0x10.
/// It is removed by head 0x02, by the periodic sweep (move-flagged records
/// only) and when the owning connection closes.
/// </para>
/// </summary>
internal sealed class AccountRegistry
{
    private readonly ConcurrentDictionary<string, AccountSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _reservationGate = new();

    private long _nextGeneration;

    /// <summary>
    /// Native sweep window: <c>FUN_140002540</c> removes a record only when its
    /// move flag (<c>+0xBA</c>) is set AND <c>GetTickCount() - (+0xBC) &gt;= 30000</c>
    /// (<c>recovered.c:636-638</c>). The previous revision removed every record
    /// that had not been touched for 10 minutes, i.e. it logged idle players out
    /// and issued <c>WZ_DISCONNECT_MEMB</c> on the normal path.
    /// </summary>
    public static readonly TimeSpan DefaultMovedCleanupWindow = TimeSpan.FromMilliseconds(30000);

    public TimeSpan MovedCleanupWindow { get; set; } = DefaultMovedCleanupWindow;

    /// <summary>
    /// The native 30-second gate shared by the head-0x02 disconnect path and the
    /// periodic sweep. Both ask the SAME question of the SAME two record fields —
    /// <c>record+0xBA</c> (move flag) and <c>record+0xBC</c> (the GetTickCount it
    /// was raised at):
    /// <code>
    /// C:8173-8174  if ((flag == 0) || (29999 &lt; (uint)(GetTickCount() - tick))) → run
    /// C:636-638    remove only when the flag is set AND the same difference is &gt;= 30000
    /// </code>
    /// Returns <c>true</c> when the window is <b>open</b>, i.e. when the native
    /// would actually perform the disconnect / removal.
    /// <para>
    /// Closed (<c>false</c>) means: the record carries a pending move
    /// (<see cref="AccountSession.MoveFlag"/>) AND less than one window has elapsed
    /// since <see cref="AccountSession.MovedUtc"/> — that is the native
    /// <c>(flag != 0) &amp;&amp; (diff &lt;= 29999)</c> suppression branch, which exists so
    /// that the source GameServer's late <c>C1 28 02</c> cannot tear down a session
    /// that head 0x03 has just migrated to another GameServer.
    /// </para>
    /// <para>
    /// Boundary is the native one: with <paramref name="window"/> = 30 s the window
    /// opens at an elapsed time of exactly 30000 ms (the native test is the strict
    /// <c>29999 &lt; diff</c>), not one tick later. The previous implementation asked
    /// a self-built <c>_lastDisconnectUtc</c> dictionary instead of these two
    /// record fields, which inverted the answer in both directions (report §三.8 /
    /// C-22 / E-42 / D-C2).
    /// </para>
    /// </summary>
    public static bool IsMoveWindowOpen(AccountSession session, DateTime now, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (!session.MoveFlag)
        {
            return true;
        }

        // native: 29999 < GetTickCount() - (+0xBC)  ⟺  elapsedMs > windowMs - 1
        long elapsedMs = (long)(now - session.MovedUtc).TotalMilliseconds;
        long windowMs = (long)window.TotalMilliseconds;
        return elapsedMs > windowMs - 1;
    }

    public int Count => _sessions.Count;

    /// <summary>
    /// The population native compares against <c>dword_1402F7DB0</c> (head 0x40
    /// step 4): the size of the state table itself. Every entry in this registry
    /// is such a record, so this is <see cref="Count"/>.
    /// </summary>
    public int ConnectedCount => _sessions.Count;

    public IReadOnlyCollection<AccountSession> Sessions => (IReadOnlyCollection<AccountSession>)_sessions.Values;

    public AccountSession? Find(string account) =>
        FindIncludingReservation(account) is { IsReservation: false } session ? session : null;

    /// <summary>Finds a state entry including a pending head-0x40 reservation.</summary>
    public AccountSession? FindIncludingReservation(string account) =>
        _sessions.TryGetValue(JoinProtocol.NormalizeAccount(account), out AccountSession? session) ? session : null;

    /// <summary>
    /// JS26-07 (缺口总账 2026-10-26 §二): head 0x40 is "gate on absence, then
    /// build", but the gate and the write used to be two non-atomic steps with
    /// several awaits between them, so two concurrent first-connects for one
    /// account both passed the gate, both ran WZ_CONNECT_MEMB and the second
    /// <see cref="Login"/> overwrote the first session's identity.
    /// <see cref="TryReserve"/> closes the race: the FIRST caller atomically
    /// occupies the key (CAS insert) before any repository call, and every later
    /// comer fails immediately. The reservation is a real record (a sweep, a
    /// teardown or the account-count gate all see it, exactly like the native
    /// map row sub_1400029C0 writes), and the caller that created it must
    /// either finalise it with <see cref="FinalizeReservation"/> or roll it back with
    /// <see cref="RemoveIfGeneration"/>.
    /// </summary>
    public AccountSession? TryReserve(string account, ushort serverCode, int ownerConnectionId) =>
        TryReserve(account, serverCode, ownerConnectionId, int.MaxValue, out _);

    /// <summary>
    /// Atomically claims both the account key and one slot in the process-wide
    /// state-table capacity. The lock covers the count check and key insertion;
    /// otherwise concurrent reservations for different accounts can all observe
    /// the same last free slot.
    /// </summary>
    public AccountSession? TryReserve(
        string account,
        ushort serverCode,
        int ownerConnectionId,
        int maxCount,
        out bool capacityReached)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        var session = new AccountSession(
            key,
            serverCode,
            string.Empty,
            string.Empty,
            "reserved",
            ClearedStateStamp(),
            DateTime.UtcNow,
            DateTime.UtcNow,
            0,
            ownerConnectionId,
            Interlocked.Increment(ref _nextGeneration))
        {
            IsReservation = true,
        };
        lock (_reservationGate)
        {
            capacityReached = false;
            if (_sessions.ContainsKey(key))
            {
                return null;
            }

            if (_sessions.Count >= Math.Max(0, maxCount))
            {
                capacityReached = true;
                return null;
            }

            return _sessions.TryAdd(key, session) ? session : null;
        }
    }

    /// <summary>
    /// Native <c>sub_1400029C0</c> insert branch: creates the record, or refreshes
    /// it when the account already has one (the native writer is an upsert).
    /// <para>
    /// Test/setup upsert only. The production head-0x40 path uses
    /// <see cref="TryReserve"/> and <see cref="FinalizeReservation"/> so that a
    /// stale request cannot recreate a row removed while awaiting SQL.
    /// </para>
    /// <para>
    /// <paramref name="password"/> / <paramref name="memberGuid"/> are the two
    /// fields head 0x40 has to carry over from its own MEMB_INFO row:
    /// <c>record+0x48</c> (the password copy the plaintext login branch compares
    /// against, <c>C:7797</c>) and <c>record+0xB4</c> (<c>memb_guid</c>). They are
    /// trailing optional parameters so old call sites keep working.
    /// </para>
    /// </summary>
    public AccountSession Login(
        string account,
        ushort serverCode,
        string ipAddress,
        string hardwareId,
        byte[] stateStamp,
        string serialNumber = "undefined",
        int ownerConnectionId = -1,
        ushort userIndex = 0,
        long accountIndex = 0,
        string password = "",
        int memberGuid = 0)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        var session = new AccountSession(
            key,
            serverCode,
            ipAddress,
            hardwareId,
            serialNumber,
            stateStamp,
            DateTime.UtcNow,
            DateTime.UtcNow,
            1,
            ownerConnectionId,
            Interlocked.Increment(ref _nextGeneration),
            userIndex,
            MoveFlag: false,
            MovedUtc: default,
            // Head 0x40 creates the record with the move bookkeeping already reset to
            // the native sentinels: C:9301 writes +0xC0..+0xC7 = FF FF FF FF 00 00 00 00
            // (LastServerCode = NextServerCode = 0xFFFF, Map and its two tails = 0) and
            // C:9305-9306 writes +0xE0/+0xE2 = 0xFF with +0xE1 = 0.
            LastServerCode: 0xFFFF,
            NextServerCode: 0xFFFF,
            MoveTail36: 0xFF,
            MoveTail38: 0xFF,
            AccountIndex: accountIndex,
            Password: password ?? string.Empty,
            MemberGuid: memberGuid);
        _sessions[key] = session;
        return session;
    }

    /// <summary>
    /// Head 0x01 success (D-42): insert the login-built state record, but only
    /// when the key is still free.
    /// <para>
    /// The native builds the record on the spot when a login password matches —
    /// the 8-case matrix (2026-11-05, native × rewrite on one scratch DB) proved
    /// it two ways: the same connection's 0x01 → 0x40 sequence answers 25 (the
    /// "WZ_StateLoad hit" refusal needs a record the login created), and a second
    /// GameServer's 0x01 for the same account answers 3 and pushes the kick
    /// (C:7798-7833 reads the record). The success continuation itself is
    /// Themida-VM'd (<c>0x148CB827C</c>), so the write is fixed by behaviour, not
    /// by a static read.
    /// </para>
    /// <para>
    /// Insert-if-absent, not upsert: a concurrent 0x40 reservation owns the key
    /// in that window, and a <c>[0x76]</c>-stamped re-login must not clobber a
    /// mid-move record's hand-off state. The field choices mirror the head-0x40
    /// builder (<c>C:9295-9334</c>) with what the login path has at hand — the
    /// unpinned micro-choices (the VM hides +0x40/+0x68/+0xB4 for a bare 0x01)
    /// are registered in JS-D.json D-42.
    /// </para>
    /// </summary>
    /// <param name="serverCode">The sender slot's registered code, never the
    /// request's +4 word (same rule as head 0x40, C:9298).</param>
    /// <param name="userIndex">The login request's +4 session index — record
    /// +0xB2. Pinned by the head-0x30 live probe, which pushed the login frame's
    /// [4..5] back out of the record.</param>
    /// <param name="hardwareId">The login request's canonical HWID — record
    /// +0x68, the AllowConectionManager key.</param>
    /// <param name="serialNumber">The MEMB_INFO sno__numb the reply carried the
    /// serial window from (mirrors head 0x40's <c>row.SerialNumber</c>).</param>
    /// <param name="password">The value the password branch just verified
    /// against — record +0x48. Pinned by the duplicate branch's plaintext
    /// compare: the second login's match against the first login's password
    /// (matrix case ④) requires a non-empty copy.</param>
    /// <param name="memberGuid">The MEMB_INFO memb_guid the reply carried at
    /// [48..51] — record +0xB4 (mirrors head 0x40's <c>row.MemberGuid</c>).</param>
    /// <param name="accountIndex">The AccountIndex the reply handed the
    /// GameServer at [24..31] — record +0x40, so the C1 20 30 kick and the
    /// sweep C1 28 02 carry the same identity the owning server already keeps.</param>
    public AccountSession? TryAddLogin(
        string account,
        ushort serverCode,
        int ownerConnectionId,
        ushort userIndex,
        string hardwareId,
        string serialNumber,
        string password,
        int memberGuid,
        long accountIndex)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        var session = new AccountSession(
            key,
            serverCode,
            // D-07: the native passes no client IP on this head; the row it writes
            // keeps whatever MEMB_STAT already held (empty on the pure-login path).
            string.Empty,
            hardwareId,
            serialNumber,
            ClearedStateStamp(),
            DateTime.UtcNow,
            DateTime.UtcNow,
            1,
            ownerConnectionId,
            Interlocked.Increment(ref _nextGeneration),
            userIndex,
            MoveFlag: false,
            MovedUtc: default,
            // The head-0x40 builder's sentinels (C:9301-9306): the move bookkeeping
            // starts reset and the limiter block starts empty.
            LastServerCode: 0xFFFF,
            NextServerCode: 0xFFFF,
            MoveTail36: 0xFF,
            MoveTail38: 0xFF,
            AccountIndex: accountIndex,
            Password: password ?? string.Empty,
            MemberGuid: memberGuid);
        return _sessions.TryAdd(key, session) ? session : null;
    }

    /// <summary>
    /// Publishes the populated state only while the caller still owns the exact
    /// reservation generation. Connection teardown or any other remover may have
    /// released it while repository work was awaited; in that case this returns
    /// null instead of resurrecting an account after its owner went away.
    /// </summary>
    public AccountSession? FinalizeReservation(
        AccountSession reservation,
        string ipAddress,
        string hardwareId,
        byte[] stateStamp,
        string serialNumber,
        ushort userIndex,
        long accountIndex,
        string password,
        int memberGuid)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        if (!reservation.IsReservation)
        {
            return null;
        }

        string key = JoinProtocol.NormalizeAccount(reservation.Account);
        DateTime now = DateTime.UtcNow;
        AccountSession finalized = reservation with
        {
            IpAddress = ipAddress,
            HardwareId = hardwareId,
            SerialNumber = serialNumber,
            StateStamp = stateStamp,
            ConnectedUtc = now,
            LastUpdateUtc = now,
            UpdateCount = 1,
            UserIndex = userIndex,
            MoveFlag = false,
            MovedUtc = default,
            LastServerCode = 0xFFFF,
            NextServerCode = 0xFFFF,
            Map = 0,
            MapTail6 = 0,
            MapTail7 = 0,
            MoveTail36 = 0xFF,
            MoveTail37 = 0,
            MoveTail38 = 0xFF,
            AccountIndex = accountIndex,
            RateWindowStart = 0,
            RateCount = 0,
            Password = password ?? string.Empty,
            MemberGuid = memberGuid,
            IsReservation = false,
        };

        return _sessions.TryUpdate(key, finalized, reservation) ? finalized : null;
    }

    /// <summary>
    /// Atomic generic rewrite of one record: <paramref name="transform"/> receives
    /// the current snapshot and returns the value to publish; the publish is a
    /// compare-and-swap retry loop, so a
    /// concurrent <see cref="Login"/>/<see cref="CommitMove"/> never loses an
    /// update silently.
    /// <para>
    /// This is the carrier the native record gives for free: heads 0x02 / 0x03 /
    /// 0x04 all read-modify-write <c>record+0xBA..0xE7</c> in place. Returns
    /// <c>null</c> when no record exists (the caller decides whether that is a
    /// failure).
    /// </para>
    /// </summary>
    public AccountSession? Mutate(string account, Func<AccountSession, AccountSession> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);

        string key = JoinProtocol.NormalizeAccount(account);
        while (_sessions.TryGetValue(key, out AccountSession? session))
        {
            AccountSession updated = transform(session);
            if (updated is null)
            {
                return null;
            }

            if (_sessions.TryUpdate(key, updated, session))
            {
                return updated;
            }
        }

        return null;
    }

    /// <summary>
    /// Head 0x40 / case 0x10 gate: the native handler fails with status 25 as soon
    /// as <c>WZ_StateLoad</c> FINDS an entry (<c>recovered.c:9145-9146</c> jumps to
    /// the failure label when the lookup succeeds). Returns false when a record
    /// already exists.
    /// </summary>
    // A reservation claims the native map key immediately even though normal
    // account handlers must not treat its placeholder fields as a live session.
    public bool HasRecord(string account) => FindIncludingReservation(account) is not null;

    /// <summary>
    /// Head 0x04 gate: <c>recovered.c:8727-8730</c> requires the move flag to be
    /// set AND request <c>+0x20..+0x2F</c> to equal the record's 16-byte state
    /// stamp. There is no server-code gate and no time window on this path.
    /// </summary>
    public bool TryMatchMoveStamp(string account, ReadOnlySpan<byte> stamp)
    {
        AccountSession? session = Find(account);
        if (session is null || !session.MoveFlag)
        {
            return false;
        }

        return session.StateStamp.Length == stamp.Length &&
               session.StateStamp.AsSpan().SequenceEqual(stamp);
    }

    /// <summary>
    /// JS26-11 (缺口总账 2026-10-26 §三): <c>AccountRegistry.Touch</c> (both
    /// overloads) had zero callers and its <c>UpdateCount</c> semantics died with
    /// the §0 lifecycle rewrite; removed. CAS-style rewrites go through
    /// <see cref="Mutate"/>.
    /// </summary>
    /// <summary>
    /// Head 0x03 gates (<c>recovered.c:8386-8392</c>): the record must exist,
    /// its UserIndex must equal request <c>+4</c>, its server code must equal the
    /// code of the server that owns this connection, and its move flag must be
    /// clear. Read-only — the native runs the capacity/rate/transition steps
    /// before it writes the record back, so the commit is a separate call.
    /// </summary>
    public bool TryValidateMove(
        string account,
        ushort expectedUserIndex,
        ushort expectedServerCode,
        int ownerConnectionId,
        out string? rejection)
    {
        AccountSession? session = Find(account);
        if (session is null)
        {
            rejection = "no state record";
            return false;
        }

        if (session.UserIndex != expectedUserIndex)
        {
            rejection = $"state record UserIndex {session.UserIndex} != request {expectedUserIndex}";
            return false;
        }

        if (session.ServerCode != expectedServerCode ||
            (ownerConnectionId >= 0 && session.OwnerConnectionId != ownerConnectionId))
        {
            rejection = $"state record server code {session.ServerCode} is not owned by this connection";
            return false;
        }

        if (session.MoveFlag)
        {
            rejection = "state record already carries a pending move";
            return false;
        }

        rejection = null;
        return true;
    }

    /// <summary>
    /// Head 0x03 tail (<c>recovered.c:8491-8527</c>): the record keeps its account
    /// and identity, takes the target server code, raises the move flag with the
    /// current tick, stores the last/next/map triple from the request and replaces
    /// the 16-byte state stamp with the tick block it also puts in the response.
    /// </summary>
    public AccountSession? CommitMove(
        string account,
        ushort targetServerCode,
        ushort lastServerCode,
        ushort nextServerCode,
        ushort map,
        byte mapTail6,
        byte mapTail7,
        byte moveTail36,
        byte moveTail37,
        byte moveTail38,
        byte[] stateStamp,
        uint rateWindowStart,
        uint rateCount)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        while (_sessions.TryGetValue(key, out AccountSession? session))
        {
            DateTime now = DateTime.UtcNow;
            AccountSession updated = session with
            {
                ServerCode = targetServerCode,
                LastUpdateUtc = now,
                UpdateCount = session.UpdateCount + 1,
                MoveFlag = true,
                MovedUtc = now,
                LastServerCode = lastServerCode,
                NextServerCode = nextServerCode,
                Map = map,
                MapTail6 = mapTail6,
                MapTail7 = mapTail7,
                MoveTail36 = moveTail36,
                MoveTail37 = moveTail37,
                MoveTail38 = moveTail38,
                StateStamp = stateStamp,
                RateWindowStart = rateWindowStart,
                RateCount = rateCount,
            };
            if (_sessions.TryUpdate(key, updated, session))
            {
                return updated;
            }
        }

        return null;
    }

    /// <summary>
    /// Case 0x10 tail (<c>recovered.c:7290-7298</c>): the record keeps its
    /// identity while the move block <c>+0xC0..0xD7</c> is reset to
    /// <c>0xFFFFFFFF 00000000 …</c>. Nothing is sent back to the caller.
    /// <para>
    /// JS26-03 (缺口总账 2026-10-26 §二): the rate limiter's window/counter live
    /// at <c>+0xD8..0xE7</c>, i.e. OUTSIDE the block case 0x10 zeroes — the
    /// previous revision cleared <c>RateWindowStart/RateCount</c> here despite
    /// its own comment claiming the tail survives, which fail-opened the limiter
    /// (every 0x10 reset the switch counter) and detached it from the CommitMove
    /// carry-forward. This method therefore keeps the two limiter fields
    /// untouched; the move flag (+0xBA, outside the block too) is still lowered
    /// because that is what makes the record cleanable by the source connection
    /// again (the native 0x10 semantics the benches pin).
    /// </para>
    /// </summary>
    public AccountSession? ClearMoveState(string account)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        while (_sessions.TryGetValue(key, out AccountSession? session))
        {
            AccountSession updated = session with
            {
                LastUpdateUtc = DateTime.UtcNow,
                UpdateCount = session.UpdateCount + 1,
                MoveFlag = false,
                MovedUtc = default,
                LastServerCode = 0xFFFF,
                NextServerCode = 0xFFFF,
                Map = 0,
                MapTail6 = 0,
                MapTail7 = 0,
                StateStamp = ClearedStateStamp(),
                // JS26-03: RateWindowStart / RateCount (+0xD8/+0xDC) are the
                // head-0x03 limiter's memory and are deliberately NOT reset here.
            };
            if (_sessions.TryUpdate(key, updated, session))
            {
                return updated;
            }
        }

        return null;
    }

    /// <summary>
    /// Head 0x04 tail (<c>recovered.c:8790-8827</c>): the record keeps its
    /// identity, takes the new server code, and the move flag plus the 16-byte
    /// stamp are reset to the native post-connect values
    /// (<c>0xFFFFFFFF 00000000 00000000 00000000</c>).
    /// </summary>
    public AccountSession? CompleteReconnect(
        string account,
        ushort serverCode,
        ushort userIndex,
        int ownerConnectionId,
        long accountIndex,
        string ipAddress,
        string hardwareId)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        while (_sessions.TryGetValue(key, out AccountSession? session))
        {
            AccountSession updated = session with
            {
                ServerCode = serverCode,
                UserIndex = userIndex,
                OwnerConnectionId = ownerConnectionId,
                AccountIndex = accountIndex,
                IpAddress = ipAddress,
                HardwareId = hardwareId,
                LastUpdateUtc = DateTime.UtcNow,
                UpdateCount = session.UpdateCount + 1,
                MoveFlag = false,
                MovedUtc = default,
                LastServerCode = 0xFFFF,
                NextServerCode = 0xFFFF,
                Map = 0,
                MapTail6 = 0,
                MapTail7 = 0,
                // C:8797-8799: the three move-tail bytes at +0xE0/+0xE1/+0xE2 reset to
                // FF 00 FF, not to zeros. Head 0x04 echoes them at reply [50]/[51]/[52]
                // and the GameServer stores them as its own move bookkeeping.
                MoveTail36 = 0xFF,
                MoveTail37 = 0,
                MoveTail38 = 0xFF,
                StateStamp = ClearedStateStamp(),
            };
            if (_sessions.TryUpdate(key, updated, session))
            {
                return updated;
            }
        }

        return null;
    }

    /// <summary>
    /// The 16-byte state stamp (<c>+0xC8..+0xD7</c>) a record carries after head 0x04
    /// rewrote it — and the value head 0x40 creates it with.
    /// <para>
    /// Both writers zero the whole stamp window: the connect tail does
    /// <c>uStack_70 = 0; local_68 = 0;</c> (<c>recovered.c:8795-8796</c>) and the
    /// restore builder <c>uStack_70 = 0; local_68 = 0; uStack_60 = 0;</c>
    /// (<c>:9302-9304</c>). The <c>0xFFFFFFFF</c> that follows belongs to
    /// <c>+0xC0..+0xC7</c> — <c>LastServerCode</c> and <c>NextServerCode</c>, both
    /// 0xFFFF — not to the stamp. The earlier revision mixed the two windows up and
    /// wrote FF FF FF FF into <c>+0xC8..+0xCB</c>, so a record read back through head
    /// 0x10 or a later 0x04 reply reported the previous transfer's server codes as
    /// live.
    /// </para>
    /// </summary>
    public static byte[] ClearedStateStamp() => new byte[16];

    public AccountSession? Remove(string account)
    {
        _sessions.TryRemove(JoinProtocol.NormalizeAccount(account), out AccountSession? session);
        return session;
    }

    public AccountSession? RemoveIfMatch(string account, ushort serverCode, int ownerConnectionId)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        if (!_sessions.TryGetValue(key, out AccountSession? session) ||
            session.ServerCode != serverCode || session.OwnerConnectionId != ownerConnectionId ||
            !_sessions.TryRemove(new KeyValuePair<string, AccountSession>(key, session)))
        {
            return null;
        }

        return session;
    }

    /// <summary>
    /// Drop the records a closing connection still owns. A record whose move flag
    /// is raised is <b>mid-hand-off</b> (0x03 committed, 0x04 not yet received):
    /// the source GameServer's socket often closes inside that window, and the
    /// native DelServer path must not destroy the account the target is about to
    /// claim. The 30 s sweep (or the target's 0x04) is the only remover of a
    /// pending move; a 0x10 CHANGE clears the flag and makes the record reachable
    /// here again.
    /// </summary>
    public IReadOnlyList<AccountSession> RemoveByOwner(int ownerConnectionId)
    {
        var removed = new List<AccountSession>();
        foreach (KeyValuePair<string, AccountSession> pair in _sessions)
        {
            if (pair.Value.OwnerConnectionId == ownerConnectionId &&
                !pair.Value.MoveFlag &&
                _sessions.TryRemove(new KeyValuePair<string, AccountSession>(pair.Key, pair.Value)))
            {
                removed.Add(pair.Value);
            }
        }

        return removed;
    }

    public IReadOnlyList<AccountSession> Drain()
    {
        var removed = new List<AccountSession>();
        foreach (KeyValuePair<string, AccountSession> pair in _sessions)
        {
            if (_sessions.TryRemove(new KeyValuePair<string, AccountSession>(pair.Key, pair.Value)))
            {
                removed.Add(pair.Value);
            }
        }

        return removed;
    }

    /// <summary>
    /// <b>Phase 1 of the sweep</b> — enumerate the records whose move flag is raised
    /// and whose window elapsed, <b>without touching the table</b>.
    /// <para>
    /// Native <c>FUN_140002540</c> (<c>recovered.c:620-700</c>) runs
    /// <c>[AccountInfo] Account disconnected by clear</c> →
    /// <c>WZ_DISCONNECT_MEMB</c> → unlink the record. Removing the record first (the
    /// pre-2026-10-24 shape, report §四 D-3) meant a failed database call lost the
    /// record <b>and</b> its HWID quota with nothing left to retry.
    /// </para>
    /// <para>
    /// <paramref name="ownerConnectionId"/> restricts the sweep to one slot, which
    /// the native expresses through its per-slot walk.
    /// </para>
    /// </summary>
    public IReadOnlyList<AccountSession> EnumerateMovedRecords(TimeSpan window, int? ownerConnectionId = null)
    {
        var expired = new List<AccountSession>();
        DateTime now = DateTime.UtcNow;
        foreach (KeyValuePair<string, AccountSession> pair in _sessions)
        {
            AccountSession session = pair.Value;
            // Same predicate the head-0x02 path uses (<see cref="IsMoveWindowOpen"/>),
            // because the native sweep and the native disconnect gate read the very
            // same two fields (C:636-638 vs C:8173-8174). NOTE the guard on
            // MoveFlag: IsMoveWindowOpen() answers "may a disconnect proceed", which
            // is TRUE for a record that never moved -- the sweep must only take
            // records that are actually mid-move and past the window.
            if (!session.MoveFlag ||
                !IsMoveWindowOpen(session, now, window) ||
                (ownerConnectionId.HasValue && session.OwnerConnectionId != ownerConnectionId.Value))
            {
                continue;
            }

            expired.Add(session);
        }

        return expired;
    }

    /// <summary>
    /// <b>Phase 2 of the sweep</b> — remove the record only if it is still the exact
    /// generation that phase 1 handed out. A re-login or a concurrent
    /// <c>0x04</c> bumps <see cref="AccountSession.Generation"/>, so the stale sweep
    /// simply loses the race instead of deleting a fresh session.
    /// <para>
    /// Returning <c>null</c> means "someone else owns it now": the caller must not
    /// run the disconnect side effects (no second HWID decrement).
    /// </para>
    /// </summary>
    public AccountSession? RemoveIfGeneration(string account, long generation)
    {
        string key = JoinProtocol.NormalizeAccount(account);
        while (_sessions.TryGetValue(key, out AccountSession? session))
        {
            if (session.Generation != generation)
            {
                return null;
            }

            if (_sessions.TryRemove(new KeyValuePair<string, AccountSession>(key, session)))
            {
                return session with { MoveFlag = false };
            }
        }

        return null;
    }

    /// <summary>
    /// Remove-then-return convenience used by the benches and by callers that do not
    /// run side effects: it performs both sweep phases back to back. The host uses
    /// <see cref="EnumerateMovedRecords"/> + <see cref="RemoveIfGeneration"/> instead,
    /// so a failed database call keeps the record for the next tick.
    /// </summary>
    public IReadOnlyList<AccountSession> CleanupMovedRecords(int? ownerConnectionId = null)
    {
        var removed = new List<AccountSession>();
        foreach (AccountSession session in EnumerateMovedRecords(MovedCleanupWindow, ownerConnectionId))
        {
            if (RemoveIfGeneration(session.Account, session.Generation) is { } gone)
            {
                removed.Add(gone);
            }
        }

        return removed;
    }

    /// <summary>
    /// Historical name kept for the self-test/集成台架; it now performs the native
    /// move-flag sweep instead of a blanket 10-minute idle sweep.
    /// </summary>
    public IReadOnlyList<AccountSession> CleanupExpiredSessions() => CleanupMovedRecords();

    public int CleanupExpired() => CleanupExpiredSessions().Count;
}
