namespace MuServer.JoinServer;

/// <summary>
/// One entry of the native ServerManager slot table.
/// <para>
/// Two fields of the native connection object are carried here because the
/// <c>C1 5D 50</c> server-list replay needs them:
/// </para>
/// <code>
/// node +0x40  16-byte dotted-quad IP string  -> IpAddress  (FUN_140008120 @ C:6026-6198)
/// node +0x60  74-byte service data block     -> InfoBlob    (length is always 0x4A)
/// </code>
/// <para>
/// Both are written by <c>FUN_140008120</c>, which the head-0x50 handler calls
/// (C:7414) <b>before</b> it forwards the frame: the native stores the payload on
/// the connection object so that a GameServer which registers later can be served
/// the whole list. The main-side rewrite used to forward only and store nothing,
/// so the N+1-th registrant could never receive the previous N entries' data
/// (report §三.6 / C-11 / C-12 / C-15, defect D-C4).
/// </para>
/// </summary>
internal sealed record RegisteredServer(
    int Slot,
    // Registration frame [3], the value the GameServer declares. Diagnostics only:
    // no gate, lookup or acknowledgement reads it (C-09). Routing keys on ServerCode.
    byte Id,
    ushort ServerCode,
    ushort Port,
    string Name,
    ushort UserCount,
    ushort MaxUsers,
    DateTime RegisteredUtc,
    // Appended 2026-10-24; the eight positional parameters above keep their order.
    // Native node+0x40: the 16-byte dotted-quad string stored by FUN_140008120 and
    // replayed into C1 5D 50 at [3..0x13).
    string IpAddress = "",
    // Native node+0x60: the 74-byte (0x4A) service data block replayed into
    // C1 5D 50 at [0x13..0x5D). Null until the server reports one.
    byte[]? InfoBlob = null);

/// <summary>
/// In-memory mirror of the native ServerManager: 400 fixed slots keyed by
/// connection index; every server is addressed by the u16 "server code"
/// carried in the registration trailer (native slot table
/// DAT_144205048/0ac).
/// <para>
/// The native slot table is <b>fixed length</b> -- 400 entries, i.e. the
/// <c>MaxServers</c> ini key -- and a new inter-server connection is placed by
/// <c>GetFreeServerIndex()</c> (S13 <c>CAcmeServerManager::GetFreeServerIndex</c>,
/// same bound). When that call returns <c>-1</c> the native closes the fresh
/// socket outright: the 401st concurrently connected GameServer never gets to
/// register, it is dropped on arrival. <see cref="TryRegister"/> reproduces
/// exactly that bound: a <b>new</b> slot is refused once
/// <see cref="Capacity"/> entries are live, while overwriting a slot that is
/// already in the table stays legal (the native re-registration path on an
/// already assigned connection index).
/// </para>
/// <para>
/// The table is bounded by <see cref="Capacity"/>; a refused registration
/// leaves the table untouched, and the caller owns closing the connection
/// (that is the native <c>closesocket</c> branch).
/// </para>
/// </summary>
internal sealed class ServerRegistry
{
    /// <summary>
    /// Length of the native service data block (<c>node+0x60</c>), i.e. the payload
    /// half of <c>C1 5D 50</c>: <c>0x5D - 0x13 = 0x4A</c> (C:7138-7206, see
    /// <see cref="JoinProtocol.ServerInfoBlobLength"/>).
    /// </summary>
    public const int InfoBlobLength = 0x5D - 0x13;

    // The slot table and code index are one logical structure. A single lock
    // keeps registration, removal, metadata updates, and lookup linearizable.
    private readonly object _sync = new();
    private readonly Dictionary<int, RegisteredServer> _servers = new();

    // JS26-01 (缺口总账 2026-10-26 §二): the slot key is the MONOTONIC connection id
    // (_nextConnectionId starts at -1 and Interlocked.Increment hands out 0,1,2,...),
    // so "scan slots 0..MaxServers-1" silently stops resolving every server whose
    // connection id reached MaxServers -- after MaxServers cumulative accepts, each
    // newly registered GameServer is invisible to FindByCode, which cascades into
    // rejected 0x03 moves, missing C1 20 30 kicks / C1 28 42 notifications, sweep
    // pushes that never fire and WZ_DISCONNECT_MEMB writing the literal
    // "undefined" into MEMB_STAT. The native never has this problem because its
    // GetFreeServerIndex() hands out REAL slot indexes inside the 400-entry table;
    // this rewrite keeps the connection id as the key, so the by-code resolution
    // must be an INDEX maintained at register/remove time, not a bounded scan.
    // The index keeps the native tie-break: the LOWEST live slot (earliest
    // accepted connection) wins when one code is registered twice.
    private readonly Dictionary<ushort, HashSet<int>> _slotsByCode = new();

    private readonly int _maxSlots;

    public ServerRegistry(int maxSlots) => _maxSlots = maxSlots;

    /// <summary>
    /// Number of slots currently registered (live entries).
    /// </summary>
    public int Count { get { lock (_sync) return _servers.Count; } }

    /// <summary>
    /// Size of the slot table: the native fixed 400-entry array, configurable
    /// through the ini <c>MaxServers</c> key. Registrations beyond this count
    /// are refused -- see <see cref="TryRegister"/>.
    /// </summary>
    public int Capacity => _maxSlots;

    public IReadOnlyCollection<RegisteredServer> Servers
    {
        get { lock (_sync) return _servers.Values.ToArray(); }
    }

    /// <summary>
    /// A fresh 74-byte zero block, the value the Host sends when a slot has not
    /// reported service data yet.
    /// <para>
    /// Deliberately a <b>factory</b>, not a shared singleton: it is handed to
    /// <c>JoinProtocol.BuildServerInfoBroadcast</c> (and to tests) which may keep a
    /// reference, so returning one cached array would let any caller mutate every
    /// future frame.
    /// </para>
    /// </summary>
    public static byte[] CreateEmptyInfoBlob() => new byte[InfoBlobLength];

    /// <summary>
    /// Contract §2.3 spelling of <see cref="CreateEmptyInfoBlob"/>: property
    /// syntax, but still a fresh array per access (same anti-aliasing reason).
    /// </summary>
    public static byte[] EmptyInfoBlob => CreateEmptyInfoBlob();

    public RegisteredServer? FindBySlot(int slot)
    {
        lock (_sync) return _servers.TryGetValue(slot, out RegisteredServer? server) ? server : null;
    }

    /// <summary>
    /// First registered slot whose server code matches, taking the LOWEST live
    /// slot (native C:7804-7828 iterates the slot table from index 0 and takes
    /// the first hit). Resolution goes through the code→slot index maintained by
    /// <see cref="TryRegister"/>/<see cref="Remove"/>, so the answer is
    /// <b>independent of the slot-number domain</b>: the slot key here is the
    /// monotonic connection id, and a bounded <c>0..MaxServers-1</c> scan used to
    /// lose every server whose connection id reached <c>MaxServers</c>
    /// (JS26-01, 缺口总账 2026-10-26 §二). A ConcurrentDictionary's enumeration
    /// order is arbitrary, so resolving an owner by code through
    /// <c>Values.FirstOrDefault</c> could kick or notify a different slot than
    /// the native would whenever one server code is registered twice.
    /// </summary>
    public RegisteredServer? FindByCode(ushort serverCode)
    {
        lock (_sync)
        {
            if (!_slotsByCode.TryGetValue(serverCode, out HashSet<int>? slots) || slots.Count == 0)
                return null;
            int slot = slots.Min();
            return _servers.TryGetValue(slot, out RegisteredServer? server) ? server : null;
        }
    }

    /// <summary>JS26-01 index maintenance: one slot belongs to one code at a time.</summary>
    private void IndexAdd(ushort serverCode, int slot)
    {
        if (!_slotsByCode.TryGetValue(serverCode, out HashSet<int>? slots))
            _slotsByCode[serverCode] = slots = new HashSet<int>();
        slots.Add(slot);
    }

    private void IndexRemove(ushort serverCode, int slot)
    {
        if (_slotsByCode.TryGetValue(serverCode, out HashSet<int>? slots))
        {
            slots.Remove(slot);
            if (slots.Count == 0) _slotsByCode.Remove(serverCode);
        }
    }

    /// <summary>
    /// Registers (or re-registers) one server slot.
    /// <para>
    /// Returns <c>true</c> when the slot is now in the table. Returns
    /// <c>false</c> -- and writes nothing -- when the slot is new and the table
    /// already holds <see cref="Capacity"/> entries: that is the native
    /// <c>GetFreeServerIndex() == -1</c> case, where the socket is closed and
    /// the server never becomes addressable. A slot that is already present is
    /// overwritten and accepted, because re-registration reuses the connection's
    /// own index instead of consuming a new one.
    /// </para>
    /// <para>
    /// Re-registration <b>keeps</b> the slot's <see cref="RegisteredServer.IpAddress"/>
    /// and <see cref="RegisteredServer.InfoBlob"/>: the native re-registration path
    /// reuses the same connection object (<c>node+0x40</c> / <c>node+0x60</c> are not
    /// cleared), so a GameServer that re-sends its registration trailer must not lose
    /// the service data other GameServers are about to be served.
    /// </para>
    /// </summary>
    public bool TryRegister(int slot, byte id, ushort port, string name, ushort serverCode, out RegisteredServer? server,
        string? peerAddress = null)
    {
        lock (_sync)
        {
            _servers.TryGetValue(slot, out RegisteredServer? existing);
            if (existing is null && _servers.Count >= _maxSlots)
            {
                server = null;
                return false;
            }

            server = new RegisteredServer(
                slot, id, serverCode, port, name, 0, 0, DateTime.UtcNow,
                IpAddress: existing?.IpAddress ?? (string.IsNullOrEmpty(peerAddress) ? string.Empty : NormalizeIp(peerAddress)),
                InfoBlob: existing?.InfoBlob);
            _servers[slot] = server;
            if (existing is not null && existing.ServerCode != serverCode)
                IndexRemove(existing.ServerCode, slot);

            IndexAdd(serverCode, slot);
            return true;
        }
    }

    /// <summary>
    /// Stores the head-0x50 service report on the slot (native <c>FUN_140008120</c>
    /// @ C:6026-6198, called from the 0x50 branch at C:7414 <b>before</b> the frame
    /// is forwarded). Returns the updated entry, or <c>null</c> when the slot is not
    /// in the table.
    /// <para>
    /// <paramref name="infoBlob"/> is copied into a buffer of exactly
    /// <see cref="InfoBlobLength"/> (0x4A) bytes: shorter input is zero-padded,
    /// longer input is truncated. The native block is a fixed-size member of the
    /// connection object, so there is no variable-length variant to model.
    /// </para>
    /// <para>
    /// <paramref name="ipAddress"/> is the dotted-quad string the native keeps in
    /// <c>node+0x40</c>. A caller without a fresh address (a 0x50 that carries no
    /// address) passes the previous value or <c>null</c>, and the stored one is
    /// kept rather than blanked.
    /// </para>
    /// <para>
    /// First report wins: native <c>FUN_1400084b0</c> looks the 16-byte IP key up
    /// and only inserts when absent; a repeat 0x50 leaves the stored block
    /// unchanged. The slot model keeps the same first-seen rule. (A changed IP
    /// would create a second native map node; a slot can only carry one, recorded
    /// as an accepted difference.)
    /// </para>
    /// </summary>
    public RegisteredServer? UpdateInfo(int slot, string ipAddress, ReadOnlySpan<byte> infoBlob)
    {
        lock (_sync)
        {
            if (!_servers.TryGetValue(slot, out RegisteredServer? session)) return null;
            if (session.InfoBlob is not null) return session;
            byte[] blob = new byte[InfoBlobLength];
            int count = Math.Min(infoBlob.Length, InfoBlobLength);
            if (count > 0)
            {
                infoBlob[..count].CopyTo(blob);
            }

            RegisteredServer updated = session with
            {
                IpAddress = string.IsNullOrEmpty(ipAddress) ? session.IpAddress : NormalizeIp(ipAddress),
                InfoBlob = blob,
            };

            _servers[slot] = updated;
            return updated;
        }
    }

    /// <summary>
    /// Native <c>[3..0x13)</c> is a 16-byte C string: at most 15 characters plus the
    /// terminator, so anything longer cannot have come from <c>inet_ntoa</c> and is
    /// truncated to keep the replay inside its slot.
    /// </summary>
    private static string NormalizeIp(string ipAddress) =>
        ipAddress.Length <= IpAddressMaxCharacters ? ipAddress : ipAddress[..IpAddressMaxCharacters];

    /// <summary>Native <c>[3..0x13)</c> slot width: 16 bytes, 15 characters + NUL.</summary>
    public const int IpAddressMaxCharacters = 0x13 - 0x03 - 1;

    /// <summary>
    /// Updates a slot's user counts when the slot is still registered. The
    /// lookup and replacement share the registry lock with removal, so an
    /// update that started before removal cannot write the removed entry back.
    /// </summary>
    public void UpdateUserCount(int slot, ushort userCount, ushort maxUsers)
    {
        lock (_sync)
        {
            if (_servers.TryGetValue(slot, out RegisteredServer? server))
                _servers[slot] = server with { UserCount = userCount, MaxUsers = maxUsers };
        }
    }

    public bool Remove(int slot)
    {
        // JS26-01: capture the code BEFORE unlinking so the code→slot index can
        // drop the entry; a stale index entry would keep FindByCode returning a
        // dead slot's data (the index lookup re-verifies against _servers, but
        // the code key would linger).
        lock (_sync)
        {
            if (!_servers.Remove(slot, out RegisteredServer? removed)) return false;
            IndexRemove(removed.ServerCode, slot);
            return true;
        }
    }
}
