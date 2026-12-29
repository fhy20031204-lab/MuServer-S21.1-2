using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MuServer.Protocol;

namespace MuServer.EXDataServer;

/// <summary>
/// One entry of the native 20-slot inbound server table (the record written by the
/// registration frame, main dispatcher sub_140003FC0 case 0). The u16 the native
/// stores at record+108 is what makes a slot special: 0xFFFD marks the ChatServer,
/// and its low byte doubles as the member state byte the friend family pushes
/// (取证-A §0.3 "+872 = 连接表 word@+108", 取证-B §1.4). The registration's [60] byte
/// lands at record+0x6E and rewrites the roster answer's [18] to 0xC8 when it is 1
/// (sub_140008140:154) - the only registration byte with live readers (复查卷 A §2.1).
/// </summary>
internal sealed record GameServerEntry(int Slot, byte Id, ushort Port, string Name, ushort ServerCode, byte Code60)
{
    public byte StateByte => (byte)(ServerCode & 0xFF);
}

/// <summary>
/// Rewrite of the native EXDataServer. Topology (取证-B §4.3/§7.2-11, 取证-E §二 2.2):
/// the server owns ONE inbound TCP listener (55981) and never dials out - the whole
/// binary only has WSAAccept, no connect(). GameServers AND the ChatServer dial INTO
/// it; the ChatServer is recognised by its registration frame carrying u16@0x38 ==
/// 0xFFFD (the native scans the 20 slots for record+108 == 0xFFFD).
///
/// Dispatch (sub_140003FC0): head 0x00 registration (ack C1 04 00 01), 0xE1 - the
/// chat-route tunnel and the ONLY entry of the friend family (including the mail
/// quartet 0x70..0x73). The tunnel unwrapper (sub_140005CD0) hands the inner head to
/// the friend dispatcher sub_140005DB0 as a PARAMETER (case 0x60/0x62..0x66/
/// 0x70..0x74/0xA0/0xA2; there is no inbound 0x61 and no 0x67); on C2 frames the
/// rebuilt buffer's [2] is the low size byte, so dispatching on the returned head is
/// what keeps a mail frame out of the friend handlers (取证-E N1). Outer 0x71/0x72
/// carry the player-offline / player-back flows.
///
/// The five families that used to be logged-only deferrals are all implemented now:
/// 0x17 (party handover), 0x70/0x71/0x72 (name cache + offline + player back),
/// 0x7C (personal shop), 0xA4 (party matching) and 0xBF (mu-helper). They live in
/// EXDataServerHost.Extra.cs / .Shop.cs / .Party.cs; 43 addressable leaves = 42
/// handlers + the 0x71 outer case (docs/EXDataServer_现状总账_2026-10-25.md §二).
///
/// ChatServer answers arrive E1-wrapped on that same inbound connection, so they fall
/// into the friend dispatcher's 0xA0/0xA2 cases naturally; the outbound A0/A1 room
/// frames are the only bare frames this server sends (sub_140023AA0 direct WSASend).
/// Everything else leaving for a GameServer goes through ExProtocol.WrapForGameServer
/// (sub_140005BF0), which inserts the 0xE1 and sends length+1.
/// </summary>
internal sealed partial class EXDataServerHost : IAsyncDisposable
{
    /// <summary>
    /// Hard size of the native inbound slot table: sub_140024430 only ever arms
    /// completion keys below 0x14 and sub_140023AA0 drops any index >= 0x14. Slots are
    /// 0..19 because A0/A1 carry the slot as the routing key the ChatServer echoes
    /// back; a negative id would widen to 0xFFFF/0xFFFE and collide with the 0xFFFD
    /// ChatServer marker.
    /// </summary>
    private const int MaxConnections = 20;

    /// <summary>Native friend-list "removed / offline" state byte (取证-A §2.3).</summary>
    private const byte RemovedState = 0xFF;

    private readonly EXDataServerOptions _options;
    private readonly ServerLog _log;
    private readonly IExDataRepository _repository;
    private readonly ConcurrentDictionary<int, GameServerEntry> _servers = new();
    private readonly ConcurrentDictionary<string, OnlineMember> _members = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, Task> _connectionTasks = new();
    private readonly ServerConnection?[] _slots = new ServerConnection?[MaxConnections];
    private readonly IpAllowList _ipAllowList;
    private readonly ItemDefinitionCatalog _itemDefinitions;
    private readonly object _slotSync = new();
    private readonly object _statusSync = new();
    private TcpListener? _listener;

    private string? _statusPath;

    public EXDataServerHost(EXDataServerOptions options, ServerLog log, IExDataRepository repository)
    {
        _options = options;
        _log = log;
        _repository = repository;
        _ipAllowList = IpAllowList.Load(Path.Combine(AppContext.BaseDirectory, options.AllowableIpListPath));
        _itemDefinitions = ItemDefinitionCatalog.Load(Path.Combine(AppContext.BaseDirectory, options.ItemXmlPath));
        if (_itemDefinitions.Count == 0) { _log.Warn($"[Items] classification table missing or empty: {options.ItemXmlPath}"); }
    }

    public int BoundPort { get; private set; }

    public int UserCount => _members.Count;

    public int ServerCount => _servers.Count;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _listener = new TcpListener(IPAddress.Any, _options.ListenPort);
        _listener.Start(backlog: 128);
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _log.Info($"[SocketManager] Server started at port [{BoundPort}]");

        _statusPath = Path.Combine(AppContext.BaseDirectory, "runtime", "status.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_statusPath)!);
        WriteStatus("running");

        _log.Info(
            $"mode={(_options.CaptureOnly ? "capture-only" : "live")} allow-ip={_ipAllowList.Count} " +
            $"chat-server-slot={ResolveChatServerSlot()} odbc={_options.OdbcDsn}");

        // EX30-01: a debit from a previous process must never outlive its purchase. Recover
        // open reserves before the listener accepts traffic, then keep sweeping live ones.
        try
        {
            await RecoverOpenShopWalletReservesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _log.Warn($"[PersonalShop] wallet recovery failed: {exception.Message}");
        }

        Task walletSweeper = ShopWalletSweeperAsync(cancellationToken);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                TrackClient(client, cancellationToken);
            }
        }
        finally
        {
            _listener.Stop();
            Task[] tasks = _connectionTasks.Values.ToArray();
            lock (_slotSync)
            {
                foreach (ServerConnection? connection in _slots)
                {
                    connection?.Client.Dispose();
                }
            }

            if (tasks.Length > 0)
            {
                try
                {
                    await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is TimeoutException or ArgumentException or OperationCanceledException)
                {
                    _log.Warn($"Timed out waiting for {tasks.Length} connection task(s) to exit.");
                }
            }

            WriteStatus("stopped");
            _log.Info("EXDataServer stopped.");
        }
    }

    private void TrackClient(TcpClient client, CancellationToken cancellationToken)
    {
        ServerConnection connection;
        lock (_slotSync)
        {
            int slot = Array.IndexOf(_slots, null);
            if (slot < 0)
            {
                // The native accept loop simply has no 21st completion key to hand out.
                _log.Warn($"[SocketManager] server table full ({MaxConnections} slots), rejecting {client.Client.RemoteEndPoint}");
                client.Dispose();
                return;
            }

            connection = new ServerConnection(slot, client);
            _slots[slot] = connection;
        }

        // Order matters: register the task first, then chain the removal - when the
        // connection rejects synchronously (IP gate) the continuation still runs after
        // the assignment, so no completed task can leak into the table.
        Task task = HandleConnectionAsync(connection, cancellationToken);
        _connectionTasks[connection.Id] = task;
        _ = task.ContinueWith(
            _ =>
            {
                // EX-M07: the table is keyed by slot id, and the slot can already carry a new
                // connection by the time this continuation runs - a plain TryRemove(id) would
                // then drop the successor's shutdown-wait entry. Remove the exact pair instead.
                _connectionTasks.TryRemove(KeyValuePair.Create(connection.Id, task));
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task HandleConnectionAsync(ServerConnection connection, CancellationToken cancellationToken)
    {
        IPAddress address = connection.RemoteAddress;
        if (_options.UseControlIp && !_ipAllowList.IsAllowed(address.ToString()))
        {
            _log.Warn($"[IP control] rejected unauthorized address {address}");
            CloseSlot(connection);
            return;
        }

        connection.Client.NoDelay = true;
        _log.Info($"[ServerManager][{connection.Id}] AddServer ({connection.RemoteEndPoint})");
        WriteStatus("running");

        var receiveBuffer = new byte[16 * 1024];
        try
        {
            NetworkStream stream = connection.Client.GetStream();
            while (!cancellationToken.IsCancellationRequested)
            {
                int received = await stream.ReadAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (received == 0)
                {
                    return;
                }

                try
                {
                    connection.Decoder.Append(receiveBuffer.AsSpan(0, received));
                    while (connection.Decoder.TryRead(out MuPacketFrame? frame))
                    {
                        if (frame is null)
                        {
                            continue;
                        }

                        _log.Packet(
                            $"conn={connection.Id} endpoint={connection.RemoteEndPoint} " +
                            $"header=0x{(byte)frame.Header:X2} head=0x{frame.HeadCode:X2} size={frame.Size} hex={frame.ToHex(512)}");
                        try
                        {
                            await HandleFrameAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException or Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
                        {
                            _log.Warn($"[Handler] conn={connection.Id} head=0x{frame.HeadCode:X2} {exception.Message}");
                        }
                    }
                }
                catch (InvalidDataException)
                {
                    // 取证-E N5, corrected against the pseudo-code: the shared decoder throws
                    // (without consuming the bytes) on a bad header or length. The native
                    // worker reacts by tearing the connection down - sub_140024430 does
                    // `if (!sub_1400237F0(...)) goto LABEL_22` and LABEL_22 is
                    // sub_140023C70 = closesocket() + slot cleanup. So log the native
                    // "Protocol size error" line and END this connection; keeping it alive
                    // would be looser than the original.
                    MuPacketStreamDecoder decoder = connection.Decoder;
                    _log.Warn(
                        $"[SocketManager] Protocol size error conn={connection.Id} " +
                        $"header=0x{decoder.LastRejectedHeader:X2} size={decoder.LastRejectedSize} head=0x{decoder.LastRejectedHead:X2} " +
                        $"{(decoder.LastRejectedTooLarge ? "[2]" : "[1]")}");
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            _log.Warn($"[Receive] conn={connection.Id} {exception.Message}");
        }
        finally
        {
            // sub_140023C70 closes the socket BEFORE running the sub_140002730 cleanup,
            // so the 0x62 removal pushes aimed at friends on THIS dying connection are
            // dropped by the router instead of being written to a half-closed socket.
            CloseSlot(connection);
            await RemoveServerUsersAsync(connection.Id).ConfigureAwait(false);
            _servers.TryRemove(connection.Id, out _);

            _log.Info($"[ServerManager][{connection.Id}] DelServer");
            WriteStatus("running");
        }
    }

    private void CloseSlot(ServerConnection connection)
    {
        lock (_slotSync)
        {
            if (ReferenceEquals(_slots[connection.Id], connection))
            {
                _slots[connection.Id] = null;
            }
        }

        connection.Client.Dispose();
    }

    private async ValueTask HandleFrameAsync(ServerConnection connection, MuPacketFrame frame, CancellationToken cancellationToken)
    {
        switch (frame.HeadCode)
        {
            case 0x00:
                await HandleRegistrationAsync(connection, frame.Raw, cancellationToken).ConfigureAwait(false);
                break;
            case 0xE1:
                {
                    // sub_140005CD0: the inner head is a parameter, never index [2] of the
                    // rebuilt buffer - on C2 frames that byte is the low size byte and the
                    // frame would be mis-dispatched into a random friend handler.
                    if (ExProtocol.TryUnwrapChatRoute(frame.Raw, out byte innerHead, out byte[] inner))
                    {
                        await HandleFriendFrameAsync(connection, innerHead, inner, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        _log.Info($"[ChatRoute] E1 with non-C1/C2 wrapper from conn={connection.Id} (native silently ignores; see 取证-A §0.1)");
                    }

                    break;
                }
            case 0x17:
                // case 23: 0x17/00 party state bit + broadcast, 0x17/01 the 14-byte handover
                // answer (sub_140003FC0:110-136, handlers sub_14000DB40 / 14000F490+FB90).
                await HandlePartyFamilyAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x70:
                // case 112 → sub_140004930: name/account record registration, no answer, no SQL.
                HandleNameRegistration(connection, frame);
                break;
            case 0x7C:
                // case 124: the seven personal-shop sub codes (sub_14001A140 .. 14001BF50).
                await HandleShopFamilyAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0xA4:
                // case 164: the fifteen party-matching sub codes.
                await HandlePartyMatchingFamilyAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0xBF:
                // case 191: MuHelperPlus register (inline) + helper sync (sub_14000DCA0).
                await HandleMuHelperFamilyAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x71:
                // case 113: "player went offline". Five steps, ALL gated on the name-cache
                // record matching both the frame's serial and the connection's ServerCode
                // (sub_140003FC0:142-143). Failing the gate is the native behaviour, not a
                // skipped cleanup.
                await HandlePlayerOfflineAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x72:
                // case 114: "player is back". The native first runs sub_140004930 (the same
                // registration 0x70 does - that is what makes the 0x71 gate reachable) and then
                // synthesises an 0x60 out of number/name and runs the full ConnectMember chain.
                // Native stack buffer: Number@4, Name@6(10B, taken from the OUTER frame's
                // [32..41]), server byte@16 = the connection record's ServerCode low byte.
                {
                    HandleNameRegistration(connection, frame);
                    byte[] synthetic = new byte[18];
                    synthetic[0] = 0xC1;
                    synthetic[1] = 18;
                    synthetic[2] = 0x60;
                    if (frame.Raw.Length >= 6)
                    {
                        frame.Raw.AsSpan(4, 2).CopyTo(synthetic.AsSpan(4, 2));
                    }

                    if (frame.Raw.Length >= 42)
                    {
                        frame.Raw.AsSpan(32, 10).CopyTo(synthetic.AsSpan(6, 10));
                    }

                    synthetic[16] = ResolveServer(connection.Id).StateByte;
                    _log.Info($"[SubProtocol] outer 0x72 (reconnect) conn={connection.Id} size={frame.Size}");
                    await HandleMemberAsync(connection, synthetic, cancellationToken).ConfigureAwait(false);
                    break;
                }
            default:
                _log.Warn($"[EXDataServerProtocolCore] Packet Unk - [Head:{frame.HeadCode:X2}]");
                break;
        }
    }

    private async Task HandleRegistrationAsync(ServerConnection connection, byte[] raw, CancellationToken cancellationToken)
    {
        // Native case 0 answers with the immediate 0x010004C1 *before* reading the record,
        // so even a truncated registration gets its ack (sub_140003FC0 case 0).
        await SendRawAsync(connection, ExProtocol.BuildRegistrationAck(), cancellationToken).ConfigureAwait(false);

        if (!ExProtocol.TryParseRegistration(raw, out ExProtocol.RegistrationRequest registration))
        {
            _log.Warn($"[ServerManager][{connection.Id}] malformed registration");
            return;
        }

        // 取证-C M1: the native case 0 overwrites by connection index and never checks
        // ServerCode uniqueness, so a duplicate server code is not rejected (台账 #358 改判).
        GameServerEntry entry = new(connection.Id, registration.Id, registration.Port, registration.Name, registration.ServerCode, registration.Code60);
        _servers[connection.Id] = entry;
        if (registration.ServerCode == ExProtocol.ChatServerType)
        {
            _log.Info(
                $"[ServerManager][{connection.Id}] ChatServerInfo ({registration.Name}) ({registration.Port}) " +
                $"(type 0x{registration.ServerCode:X4})");
        }
        else
        {
            _log.Info($"[ServerManager][{connection.Id}] ServerInfo ({registration.Name}) ({registration.Port}) ({registration.ServerCode})");
        }
    }

    // ------------------------------------------------------------------
    // Friend family (inner space, dispatcher sub_140005DB0)
    // ------------------------------------------------------------------

    private async ValueTask HandleFriendFrameAsync(
        ServerConnection connection,
        byte innerHead,
        byte[] inner,
        CancellationToken cancellationToken)
    {
        switch (innerHead)
        {
            case 0x60:
                await HandleMemberAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x62:
                await HandleFriendStateAsync(inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x63:
                await HandleFriendAddAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x64:
                await HandleWaitFriendAddAnswerAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x65:
                await HandleFriendDeleteAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x66:
                await HandleChatRoomCreateAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x74:
                await HandleChatRoomInviteAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0xA0:
                await HandleChatRoomCreateAnswerAsync(inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0xA2:
                await HandleChatRoomReinvitationAsync(inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x70:
                await HandleMailSendAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x71:
                await HandleMailListAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x72:
                await HandleMailReadAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            case 0x73:
                await HandleMailEraseAsync(connection, inner, cancellationToken).ConfigureAwait(false);
                break;
            default:
                // Native default (sub_140005DB0:133) logs at level 1 - error. Mail heads
                // 0x70..0x73 are implemented above, so anything landing here really is
                // unknown to the friend dispatcher.
                _log.Warn($"[FriendServerProtocolCore] Unk Friend Packet :{innerHead:X2} conn={connection.Id} size={inner.Length}");
                break;
        }
    }

    /// <summary>
    /// 0x60 ConnectMember (sub_140007AD0), in the native step order: create/update the
    /// node (sub_140004A10) → load GUID + MemoTotal + the 50-slot friend table
    /// (sub_140005030) → send the C2 roster answer (sub_140008140) → push the pending
    /// 0x61 (sub_140008630) → reset the 0x61 counter and re-point the routing slot →
    /// fan the state out as 0x62 to online friends → push every T_FriendMail row as a
    /// 92-byte 0x71 (sub_140005480). The PMATCHING half (steps on the party-matching
    /// tables, including the only native sender of 0x17/01) waits for the 0xA4 family.
    /// Number comes from the frame u16@4 and the connection index from the dispatcher
    /// slot - not from the registration record (取证-C §五-1).
    /// </summary>
    private async ValueTask HandleMemberAsync(ServerConnection connection, byte[] inner, CancellationToken cancellationToken)
    {
        ExProtocol.MemberRequest member = ExProtocol.ParseMember(inner);
        if (member.Name.Length == 0)
        {
            return;
        }

        GameServerEntry server = ResolveServer(connection.Id);
        OnlineMember node = _members.GetOrAdd(
            member.Name,
            name => new OnlineMember(name, member.Number, connection.Id, server.StateByte));
        node.Number = member.Number;
        node.ConnIndex = connection.Id;
        node.State = server.StateByte;

        // CaptureOnly runs against the offline repository, so this loads nothing - the call
        // stays unguarded on purpose so that CaptureOnly differs from live in exactly one
        // place (the write verdicts), not in which branches are reachable.
        await LoadFriendTableAsync(node, cancellationToken).ConfigureAwait(false);

        await SendFriendListAnswerAsync(node, connection, cancellationToken).ConfigureAwait(false);
        await PushWaitAddNotifyOnConnectAsync(node, connection.Id, cancellationToken).ConfigureAwait(false);

        // sub_140007AD0: a (re)connect resets the "0x61 already pushed" counter and then
        // pushes this member's state to every friend that is online right now.
        node.WaitAddNotified = 0;
        await FanOutToOnlineFriendsAsync(node, node.State, cancellationToken).ConfigureAwait(false);

        _log.Info($"[UserManager] ConnectMember : [Name:{node.Name}] [Number:{node.Number}] [Slot:{connection.Id}]");

        await PushMailRowsAsync(node, node.Number, connection.Id, cancellationToken).ConfigureAwait(false);

        // sub_140007AD0:132-211 - the PMATCHING half: refresh the member's party slot, let the
        // leader touch PartyRenewaInfo, broadcast the 216-byte snapshot and answer a pending
        // 0x17/01 handover. Runs after the friend chain, exactly like the native.
        await RunPartyConnectAsync(node, node.Number, connection.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The C2 roster answer (sub_140008140). One pass over the friend slots 1..Count-1
    /// that both derives each entry's state byte and refreshes the mutual routing
    /// fields: for an ONLINE friend the marker becomes that member's real number, the
    /// state slot becomes the member's state byte, the conn slot becomes the member's
    /// connection - and symmetrically the member's own row for me gets my number,
    /// state and connection (30000-marked rows only get the 0xFF state). The entry's
    /// state byte: deleted marker or "the peer's table does not list me" → 0xFF,
    /// peer chat-veto → 0xFF, peer secondary state -3 → 0xFD, otherwise the peer's
    /// state byte modulo 20.
    /// </summary>
    private async ValueTask SendFriendListAnswerAsync(OnlineMember node, ServerConnection connection, CancellationToken cancellationToken)
    {
        var entries = new List<ExProtocol.FriendListEntry>(Math.Max(0, node.FriendCount - 1));
        for (int slot = 1; slot < node.FriendCount && slot < OnlineMember.FriendSlotCount; slot++)
        {
            string friendName = node.FriendNames[slot];
            byte state;
            OnlineMember? peer = Find(friendName);
            if (peer is null)
            {
                state = 0xFF;
                node.FriendStates[slot] = 0xFF;
            }
            else
            {
                byte baseState;
                if (node.FriendNumbers[slot] == OnlineMember.DeletedSlot)
                {
                    baseState = 0xFF;
                }
                else
                {
                    baseState = (byte)(peer.State % 0x14);
                    node.FriendNumbers[slot] = (short)peer.Number;
                }

                state = !peer.ChatAllowed ? (byte)0xFF : baseState;
                if (peer.SecondaryState == 0xFD)
                {
                    state = 0xFD;
                }

                int peerRow = peer.FindFriendSlot(node.Name, fromZero: false);
                if (peerRow < 0)
                {
                    // 8140:88-98 - the member does not list me, so the entry degrades to
                    // the "removed" byte even though the write-back scan below is skipped.
                    state = 0xFF;
                }
                else
                {
                    if (peer.FriendNumbers[peerRow] == OnlineMember.DeletedSlot)
                    {
                        peer.FriendStates[peerRow] = 0xFF;
                    }
                    else
                    {
                        peer.FriendStates[peerRow] = node.State;
                        peer.FriendNumbers[peerRow] = (short)node.Number;
                    }

                    peer.FriendSlots[peerRow] = connection.Id;
                }

                node.FriendStates[slot] = peer.State;
                node.FriendSlots[slot] = peer.ConnIndex;
            }

            entries.Add(new ExProtocol.FriendListEntry(FixedNameBytes(friendName), state));
        }

        GameServerEntry server = ResolveServer(connection.Id);
        byte serverByte = server.Code60 == 1 ? (byte)0xC8 : server.StateByte;
        byte[] answer = ExProtocol.BuildFriendListAnswer(node.Number, node.Name, node.MemoTotal, serverByte, entries);
        await SendToSlotAsync(connection.Id, answer, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>sub_140008630 as called from sub_140007AD0:67 - the connect-time 0x61.</summary>
    private async ValueTask PushWaitAddNotifyOnConnectAsync(OnlineMember node, int routeSlot, CancellationToken cancellationToken)
    {
        if (node.Guid < 0)
        {
            return;
        }

        string? requester = await _repository
            .GetWaitFriendRequesterAsync(node.Guid, cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrEmpty(requester))
        {
            await SendToSlotAsync(
                routeSlot,
                ExProtocol.BuildWaitAddNotify(node.Number, node.Name, requester!),
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// sub_140005480: every T_FriendMail row of the member's GUID goes out as a 92-byte
    /// 0x71 push - the native query has NO bRead filter, "unread mail fan-out" is really
    /// "all mail rows, each flagged with its own bRead byte". Routed to the member's own
    /// connection when they connected, or to the requesting connection for 0x71.
    /// </summary>
    private async ValueTask PushMailRowsAsync(OnlineMember node, ushort number, int routeSlot, CancellationToken cancellationToken)
    {
        if (node.Guid < 0)
        {
            return;
        }

        IReadOnlyList<FriendMailSummary> rows = await _repository
            .GetMailListAsync(node.Guid, cancellationToken)
            .ConfigureAwait(false);
        foreach (FriendMailSummary row in rows)
        {
            byte[] push = ExProtocol.BuildMailPush(
                number,
                (ushort)row.MemoIndex,
                row.FriendName,
                node.Name,
                Encoding.ASCII.GetBytes(row.WDate),
                Encoding.ASCII.GetBytes(row.Subject),
                (byte)row.BRead);
            await SendToSlotAsync(routeSlot, push, cancellationToken).ConfigureAwait(false);
        }
    }

    private static byte[] FixedNameBytes(string name)
    {
        var bytes = new byte[ExProtocol.FriendNameLength];
        ExProtocol.WriteFixedString(bytes, name);
        return bytes;
    }

    /// <summary>
    /// 0x62 inbound (sub_1400078E0) - state fan-out, two parameters, NEVER answers the
    /// sender (取证-A §4.2). Inbound [16] is a single state byte while the outbound 0x62
    /// has the changer name there; the direction-specific parsers keep them apart.
    /// </summary>
    private async ValueTask HandleFriendStateAsync(byte[] inner, CancellationToken cancellationToken)
    {
        ExProtocol.FriendStateUpdate update = ExProtocol.ParseFriendStateUpdate(inner);
        OnlineMember? node = Find(update.Name);
        if (node is null)
        {
            return;
        }

        // 取证-A §4.2 step 2: the state byte rewrites the node's chat permission and the
        // byte that goes out to every friend.
        byte pushedState;
        switch (update.State)
        {
            case 0:
                node.ChatAllowed = false;
                pushedState = 0xFE; // -2
                break;
            case 2:
                node.SecondaryState = 0xFD; // -3
                pushedState = 0xFD;
                break;
            default:
                node.ChatAllowed = true;
                pushedState = node.State;
                break;
        }

        await FanOutToOnlineFriendsAsync(node, pushedState, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The shared 0x62 fan-out (sub_1400078E0 step 3 and sub_140007AD0's online branch use
    /// the same 28B frame): slot 0 is the member itself so the scan starts at 1, the
    /// reserved 30000 marker and empty slots are skipped, and offline friends are skipped
    /// rather than queued.
    /// </summary>
    private async ValueTask FanOutToOnlineFriendsAsync(OnlineMember node, byte pushedState, CancellationToken cancellationToken)
    {
        for (int slot = 1; slot < OnlineMember.FriendSlotCount; slot++)
        {
            short number = node.FriendNumbers[slot];
            if (number < 0 || number == OnlineMember.DeletedSlot)
            {
                continue;
            }

            OnlineMember? friend = Find(node.FriendNames[slot]);
            if (friend is null)
            {
                continue;
            }

            await SendToSlotAsync(
                friend.ConnIndex,
                ExProtocol.BuildFriendPush(friend.Number, friend.Name, node.Name, pushedState),
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 0x63 friend add (sub_1400060F0, 取证-A §1). Exactly one 28B answer comes back out
    /// of every branch; on success the peer gets the 0x61 notify (only when the DB still
    /// lists a pending request) and an unconditional 0x62 push.
    /// </summary>
    private async ValueTask HandleFriendAddAsync(ServerConnection connection, byte[] inner, CancellationToken cancellationToken)
    {
        ExProtocol.FriendChangeRequest add = ExProtocol.ParseFriendChange(inner);
        _log.Info($"Friend Add req : [Name:{add.Name}] [FriendName:{add.FriendName}]");
        OnlineMember? node = Find(add.Name);
        byte result = 0;
        if (node is not null)
        {
            node.Touch(add.Number, connection.Id);
            if (node.FriendCount > OnlineMember.FriendSlotCount)
            {
                result = 3; // friend list full
            }
            else if (node.HasFriend(add.FriendName))
            {
                result = 4; // already a friend
            }
            else
            {
                result = await WaitFriendAddResultAsync(add.Name, add.FriendName, cancellationToken).ConfigureAwait(false);
            }
        }

        byte peerServerIndex = ExProtocol.UnknownServerIndex;
        if (result == 1)
        {
            peerServerIndex = await PushFriendAddedAsync(node!, add, add.Name, connection.Id, cancellationToken).ConfigureAwait(false);
        }

        // LABEL_52: the answer goes to the dispatcher's slot argument, always, exactly once.
        await SendToSlotAsync(
            connection.Id,
            ExProtocol.BuildFriendResult(0x63, add.Number, result, add.Name, add.FriendName, peerServerIndex),
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<byte> WaitFriendAddResultAsync(
        string name,
        string friendName,
        CancellationToken cancellationToken)
    {
        // CaptureOnly skips the write and reports success: the native binary has no such
        // flag, and ours means "do not touch the DB", NOT "do not answer the GameServer".
        if (_options.CaptureOnly)
        {
            return 1;
        }

        // 取证-A §0.4: the verdict is the first column of the result set, never a
        // rows-affected count. Mapping: {0,8} -> ok, 6 -> 6, 5 -> create the peer's
        // T_FriendMain row and re-run, anything else -> 0.
        int column = await _repository.WaitFriendAddAsync(name, friendName, cancellationToken).ConfigureAwait(false);
        switch (column)
        {
            case 0 or 8:
                return 1;
            case 6:
                return 6;
            case 5:
                // sub_1400060F0:172-178 - a failed WZ_UserGuidCreate jumps to the failure
                // exit (result 0, no log), it does not fall through to the retry.
                if (!await _repository.UserGuidCreateAsync(friendName, cancellationToken).ConfigureAwait(false))
                {
                    return 0;
                }

                // The retry is sub_140004F30(a2=Name, a3=FriendName) and that helper builds
                // "WZ_WaitFriendAdd '%s', '%s'" from (a3, a2) - the SAME (Name, FriendName)
                // order as the first call. The helper swaps, so the call site must not.
                int retry = await _repository.WaitFriendAddAsync(name, friendName, cancellationToken).ConfigureAwait(false);
                return retry switch
                {
                    0 or 8 => (byte)1,
                    6 => (byte)6,
                    5 => (byte)5,
                    _ => (byte)0,
                };
            case < 0:
                _log.Warn($"error-L3 : friend wait add fail [szName:{friendName}] [szFriendName:{name}]");
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>
    /// 取证-A §1.4, the peer-online branch of sub_1400060F0. Returns the value the native
    /// leaves in answer byte 27: the peer's own state (node+872) when the peer already
    /// lists me (mutual - and then the 0x61 notify is deliberately skipped), otherwise
    /// 0xFF ("unknown"), which is what the GameServer maps to -1.
    /// </summary>
    private async ValueTask<byte> PushFriendAddedAsync(
        OnlineMember node,
        ExProtocol.FriendChangeRequest add,
        string requesterName,
        int requesterSlot,
        CancellationToken cancellationToken)
    {
        OnlineMember? peer = Find(add.FriendName);
        byte peerServerIndex = ExProtocol.UnknownServerIndex;
        if (peer is null)
        {
            // 取证-A §1.4: peer offline - only the requester's in-memory list is updated
            // (number 1, slot 0xFFFF, state 255), no frame.
            node.AddFriendSlot(add.FriendName, number: 1, connIndex: 0xFFFF, state: 255);
            return ExProtocol.UnknownServerIndex;
        }

        if (peer.HasFriend(requesterName))
        {
            // sub_1400060F0:203-213 - the "peer already lists me" branch answers with the
            // peer's state byte in [27] and skips the 0x61 notify entirely.
            peerServerIndex = peer.State;
        }
        else if (peer.WaitAddNotified == 0)
        {
            // Not gated by CaptureOnly: the offline repository answers null, so the branch
            // is naturally inert there and CaptureOnly stays a write-side switch only.
            string? requester = await _repository
                .GetWaitFriendRequesterAsync(peer.Guid, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrEmpty(requester))
            {
                // 0x61 has no inbound case - it is pure outbound (sub_140008630).
                await SendToSlotAsync(
                    peer.ConnIndex,
                    ExProtocol.BuildWaitAddNotify(peer.Number, peer.Name, requester!),
                    cancellationToken).ConfigureAwait(false);
                peer.WaitAddNotified++;
            }
        }

        // 0x62 push to the peer: recipient number/name + changer name + the changer's
        // state byte taken from the requester's connection record (+108 low byte).
        await SendToSlotAsync(
            peer.ConnIndex,
            ExProtocol.BuildFriendPush(peer.Number, peer.Name, add.Name, ResolveServer(requesterSlot).StateByte),
            cancellationToken).ConfigureAwait(false);
        node.AddFriendSlot(add.FriendName, peer.Number, peer.ConnIndex, peer.State);
        return peerServerIndex;
    }

    /// <summary>
    /// 0x64 wait-add answer (sub_140007F50 + sub_1400087A0, 取证-A §3). The asymmetry is
    /// deliberate: accepting answers with 28B 0x64, refusing sends NOTHING at all.
    /// </summary>
    private async ValueTask HandleWaitFriendAddAnswerAsync(
        ServerConnection connection,
        byte[] inner,
        CancellationToken cancellationToken)
    {
        ExProtocol.WaitFriendAddAnswer answer = ExProtocol.ParseWaitFriendAddAnswer(inner);
        OnlineMember? node = Find(answer.Name);
        if (node is not null)
        {
            node.Touch(answer.Number, connection.Id);

            // Native decrements "0x61 already pushed" for the answerer before branching
            // (sub_140004EC0 + --node[936]), so a refused request still re-arms the notify.
            node.WaitAddNotified--;
        }

        if (answer.Accept == 0)
        {
            _log.Info($"wait friend add req ret : [Name:{answer.Name}][FriendName:{answer.FriendName}]");
            await WaitFriendDelAsync(answer.Name, answer.FriendName, cancellationToken).ConfigureAwait(false);
            return; // native else-branch contains no sub_140005BF0 at all
        }

        _log.Info($"wait friend add req : [Name:{answer.Name}] [FriendName:{answer.FriendName}]");
        byte result = await FriendAddResultAsync(node, answer, cancellationToken).ConfigureAwait(false);
        if (result == 2)
        {
            await WaitFriendDelAsync(answer.Name, answer.FriendName, cancellationToken).ConfigureAwait(false);
        }

        await SendToSlotAsync(
            connection.Id,
            ExProtocol.BuildFriendResult(0x64, answer.Number, result, answer.Name, answer.FriendName, ExProtocol.UnknownServerIndex),
            cancellationToken).ConfigureAwait(false);

        if (result != 2 && node is not null && node.WaitAddNotified < 0)
        {
            await PushWaitAddNotifyAsync(node, connection.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>sub_1400087A0: WZ_FriendAdd + the acceptor's own friend slot + 0x62 to the peer.</summary>
    private async ValueTask<byte> FriendAddResultAsync(
        OnlineMember? node,
        ExProtocol.WaitFriendAddAnswer answer,
        CancellationToken cancellationToken)
    {
        if (node is null)
        {
            return 0;
        }

        if (node.FriendCount >= 49)
        {
            _log.Warn($"error-L3 : [Name:{node.Name}] Friend MAX [Count:{node.FriendCount}]");
            await WaitFriendDelAsync(answer.Name, answer.FriendName, cancellationToken).ConfigureAwait(false);
            return 3;
        }

        int column = _options.CaptureOnly
            ? 1
            : await _repository.FriendAddAsync(answer.Name, answer.FriendName, cancellationToken).ConfigureAwait(false);
        switch (column)
        {
            case 1:
                break;
            case 2:
                return 2;
            case < 0:
                _log.Warn($"error-L3 : Friend Add fail [szName:{answer.Name}] [szFriendName:{answer.FriendName}]");
                return 0;
            default:
                return 0;
        }

        if (node.FriendCount > OnlineMember.FriendSlotCount)
        {
            _log.Warn($"Msg-L3 : Friend Add member max {node.FriendCount}");
            return 0;
        }

        int target = node.FindFriendSlot(answer.FriendName, fromZero: true);
        if (target >= 0)
        {
            _log.Warn($"Msg-L3 : Friend member [Name:{node.Name}] : [FrindName:{answer.FriendName}]");
            return 0;
        }

        target = node.FirstEmptyFriendSlot();
        if (target < 0)
        {
            _log.Warn($"Msg-L3 : Friend not blank [Name:{node.Name}] : [FrindName:{answer.FriendName}]");
            return 0;
        }

        // sub_1400087A0 step 4: v21 = the peer's number when it is online, else 0.
        OnlineMember? peer = Find(answer.FriendName);
        node.SetFriendSlot(target, answer.FriendName, peer?.Number ?? 0, peer?.ConnIndex ?? 0xFFFF, node.State);
        _log.Info($"[{node.Name}] Frined Member Add ({target}) {answer.FriendName}");

        if (peer is not null)
        {
            await SendToSlotAsync(
                peer.ConnIndex,
                ExProtocol.BuildFriendPush(peer.Number, peer.Name, node.Name, node.State),
                cancellationToken).ConfigureAwait(false);
        }

        return 1;
    }

    private async ValueTask WaitFriendDelAsync(string name, string friendName, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly)
        {
            return;
        }

        // The native only logs on this one (column must be 0 to count as success).
        int column = await _repository.WaitFriendDelAsync(name, friendName, cancellationToken).ConfigureAwait(false);
        if (column != 0)
        {
            _log.Warn($"error-L3 : WZ_WaitFriendDel [szName:{name}] [szFriendName:{friendName}] result:{column}");
        }
    }

    private async ValueTask PushWaitAddNotifyAsync(OnlineMember node, int routeSlot, CancellationToken cancellationToken)
    {
        // Not gated by CaptureOnly - the offline repository returns null, so this branch is
        // inert there without a second switch.
        if (node.Guid < 0)
        {
            return;
        }

        string? requester = await _repository
            .GetWaitFriendRequesterAsync(node.Guid, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(requester))
        {
            return;
        }

        // sub_140008630 targets the slot it is handed; the native 0x64 call site passes the
        // dispatcher slot (= the answerer's own connection), not the node's stored one.
        await SendToSlotAsync(routeSlot, ExProtocol.BuildWaitAddNotify(node.Number, node.Name, requester!), cancellationToken)
            .ConfigureAwait(false);
        node.WaitAddNotified++;
    }

    /// <summary>
    /// 0x65 friend delete (sub_140006990, 取证-A §2). Two frames leave in this order:
    /// the 28B 0x65 answer to the requester (unconditional, whatever the DB said), then a
    /// 28B 0x62 with state 0xFF to the deleted party if that party is online.
    /// </summary>
    private async ValueTask HandleFriendDeleteAsync(ServerConnection connection, byte[] inner, CancellationToken cancellationToken)
    {
        ExProtocol.FriendChangeRequest delete = ExProtocol.ParseFriendChange(inner);
        _log.Info($"friend delete req result : [Name:{delete.Name}] [FriendName:{delete.FriendName}]");
        OnlineMember? node = Find(delete.Name);
        byte result = 0;
        if (node is not null)
        {
            node.Touch(delete.Number, connection.Id);

            // 取证-A §2.2: this scan starts at slot 0, unlike every other friend loop.
            int slot = node.FindFriendSlot(delete.FriendName, fromZero: true);
            if (slot < 0)
            {
                _log.Warn($"Friend Member not found! [FrindName:{delete.FriendName}]");
                // Native leaves the result byte uninitialised here (a stack relic); we write 0.
            }
            else
            {
                node.ClearFriendSlot(slot);
                result = await FriendDelResultAsync(delete.Name, delete.FriendName, cancellationToken).ConfigureAwait(false);
            }
        }

        await SendToSlotAsync(
            connection.Id,
            ExProtocol.BuildFriendResult(0x65, delete.Number, result, delete.Name, delete.FriendName, ExProtocol.UnknownServerIndex),
            cancellationToken).ConfigureAwait(false);

        OnlineMember? peer = Find(delete.FriendName);
        if (peer is not null)
        {
            await SendToSlotAsync(
                peer.ConnIndex,
                ExProtocol.BuildFriendPush(peer.Number, peer.Name, delete.Name, RemovedState),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask<byte> FriendDelResultAsync(string name, string friendName, CancellationToken cancellationToken)
    {
        if (_options.CaptureOnly)
        {
            return 1;
        }

        int column = await _repository.FriendDelAsync(name, friendName, cancellationToken).ConfigureAwait(false);
        switch (column)
        {
            case 1:
                return 1;
            case 5:
                _log.Warn($"WZ_FriendDel fail unknown Friend Del [result:{column}]");
                return 1;
            case < 0:
                // 取证-A §2.2 + §7.4: statement failure writes 1 (the native's log string for
                // this branch even says "success"). EX-M06: "no result set" is no longer folded
                // in here - the repository returns 0 for it, matching the native's SQL_NO_DATA
                // branch (answer 0), so this arm is the EXEC failure only.
                _log.Warn($"error-L3 : WZ_FriendDel fail [szName:{name}] [szFriendName:{friendName}]");
                return 1;
            default:
                // 0 covers a real result 0, a NULL column and the SQL_NO_DATA shape; all three
                // answer 0 in the native (the empty binding atoi's to 0).
                _log.Warn($"WZ_FriendDel fail #2 [result:{column}]");
                return 0;
        }
    }

    // ------------------------------------------------------------------
    // Mail family (sub_1400075A0 / 7170 / 7230 / 6F70, 复查卷 2026-10-24)
    // ------------------------------------------------------------------

    /// <summary>
    /// 0x70 mail send (sub_1400075A0). Exactly two frames can leave: the 24-byte answer
    /// to the sender (always, whatever the DB said) and - only on result 1 - a 92-byte
    /// 0x71 arrival push to the online recipient, dated now, bRead = 2. The native's
    /// result mapping from sub_140005800: memoIndex &gt;= 0 → 1, -6 → 6, -3 → 3, -2 → 2,
    /// anything else (including a body over the 1000-byte cap, which never reaches the
    /// DB at all) → 0.
    /// </summary>
    private async ValueTask HandleMailSendAsync(ServerConnection connection, byte[] inner, CancellationToken cancellationToken)
    {
        ExProtocol.MailSendRequest mail = ExProtocol.ParseMailSend(inner);
        int memoIndex;
        if (mail.BodyLength > 1000)
        {
            memoIndex = -1;
        }
        else if (_options.CaptureOnly)
        {
            // CaptureOnly reports the write verdict as success (same convention as
            // WaitFriendAddResultAsync) but never touches the DB.
            memoIndex = 11;
        }
        else
        {
            memoIndex = await _repository
                .WriteMailAsync(
                    mail.Name,
                    mail.ToName,
                    ExProtocol.ReadFixedString(mail.Subject),
                    mail.Flag64,
                    mail.Flag65,
                    mail.Photo,
                    ExProtocol.ReadFixedString(mail.Body),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        byte result = memoIndex switch
        {
            >= 0 => 1,
            -6 => 6,
            -3 => 3,
            -2 => 2,
            _ => 0,
        };
        _log.Info($"[Name:{mail.Name}] -> [ToName:{mail.ToName}] mail save Result: {result} memoindex:{memoIndex}");

        await SendToSlotAsync(
            connection.Id,
            ExProtocol.BuildMailSendAnswer(mail.Number, mail.Name, result, mail.Echo),
            cancellationToken).ConfigureAwait(false);

        if (result != 1)
        {
            return;
        }

        OnlineMember? peer = Find(mail.ToName);
        if (peer is null)
        {
            return;
        }

        // sub_1400075A0:121-162 - the push reuses the sub_140005480 layout with the
        // current timestamp, the request's Subject block and bRead = 2 ("just arrived").
        string wDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        byte[] push = ExProtocol.BuildMailPush(
            peer.Number,
            (ushort)Math.Max(0, memoIndex),
            mail.Name,
            peer.Name,
            Encoding.ASCII.GetBytes(wDate),
            mail.Subject,
            bRead: 2);
        await SendToSlotAsync(peer.ConnIndex, push, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>0x71 mail list (sub_140007170): find the member by Name@6, then sub_140005480 with the request's Number@4.</summary>
    private async ValueTask HandleMailListAsync(ServerConnection connection, byte[] inner, CancellationToken cancellationToken)
    {
        ushort number = inner.Length > 5 ? BinaryPrimitives.ReadUInt16LittleEndian(inner.AsSpan(4, 2)) : (ushort)0;
        string name = ReadInnerName(inner, 6);
        OnlineMember? node = Find(name);
        if (node is null)
        {
            return; // native: no member, no frames at all
        }

        await PushMailRowsAsync(node, number, connection.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 0x72 mail read (sub_140007230). The member must be online; a missing row still
    /// answers - the native initialises its length/bRead locals to 0, marks the row read
    /// (a no-op UPDATE) and sends a 42-byte zeroed frame.
    /// </summary>
    private async ValueTask HandleMailReadAsync(ServerConnection connection, byte[] inner, CancellationToken cancellationToken)
    {
        ushort number = inner.Length > 5 ? BinaryPrimitives.ReadUInt16LittleEndian(inner.AsSpan(4, 2)) : (ushort)0;
        ushort memoIndex = inner.Length > 7 ? BinaryPrimitives.ReadUInt16LittleEndian(inner.AsSpan(6, 2)) : (ushort)0;
        string name = ReadInnerName(inner, 8);
        OnlineMember? node = Find(name);
        if (node is null)
        {
            return;
        }

        FriendMailContent? content;
        try
        {
            content = node.Guid < 0 || _options.CaptureOnly
                ? null
                : await _repository.ReadMailAsync(node.Guid, memoIndex, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (SqlExDataRepository.IsDatabaseFailure(exception))
        {
            _log.Warn($"[MailRead] SQL failed name={name} memo={memoIndex}: {exception.Message}");
            return;
        }

        int bRead = content?.BRead ?? 0;
        byte[] body = content is null ? Array.Empty<byte>() : Encoding.ASCII.GetBytes(content.Memo);

        // The native truncates the body to 1000 bytes and logs "Mail size error" first.
        if (body.Length > 1000)
        {
            _log.Warn($"error-L2 : [Name:{name}] Mail size error {body.Length}");
            body = body[..1000];
        }

        if (bRead == 0 && !_options.CaptureOnly && node.Guid >= 0)
        {
            await _repository.MarkMailReadAsync(node.Guid, memoIndex, cancellationToken).ConfigureAwait(false);
        }

        byte[] answer = ExProtocol.BuildMailReadAnswer(
            number,
            name,
            memoIndex,
            content?.Photo ?? new byte[20],
            content?.Dir ?? 0,
            content?.Act ?? 0,
            body);
        await SendToSlotAsync(connection.Id, answer, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>0x73 mail erase (sub_140006F70): member must be online; answer is the 18-byte frame on both verdicts.</summary>
    private async ValueTask HandleMailEraseAsync(ServerConnection connection, byte[] inner, CancellationToken cancellationToken)
    {
        ushort number = inner.Length > 5 ? BinaryPrimitives.ReadUInt16LittleEndian(inner.AsSpan(4, 2)) : (ushort)0;
        ushort memoIndex = inner.Length > 7 ? BinaryPrimitives.ReadUInt16LittleEndian(inner.AsSpan(6, 2)) : (ushort)0;
        string name = ReadInnerName(inner, 8);
        OnlineMember? node = Find(name);
        if (node is null)
        {
            return;
        }

        int column = _options.CaptureOnly
            ? 1
            : await _repository.DeleteMailAsync(name, memoIndex, cancellationToken).ConfigureAwait(false);
        if (column != 1)
        {
            _log.Warn($"error-L3 : DelMemo [szName:{name}] [memoIndex:{memoIndex}] Result:{column}");
        }

        await SendToSlotAsync(
            connection.Id,
            ExProtocol.BuildMailEraseAnswer(column == 1 ? (byte)1 : (byte)0, memoIndex, number, name),
            cancellationToken).ConfigureAwait(false);
    }

    private static string ReadInnerName(byte[] inner, int offset)
    {
        int length = Math.Min(ExProtocol.FriendNameLength, Math.Max(0, inner.Length - offset));
        return length > 0 ? ExProtocol.ReadFixedString(inner.AsSpan(offset, length)) : string.Empty;
    }

    // ------------------------------------------------------------------
    // Chat room chain (取证-B §3..§6)
    // ------------------------------------------------------------------

    /// <summary>
    /// 0x66 chat room create (sub_1400065D0). The eight steps of 取证-B §3.1 in order:
    /// ChatServer scan -> requester online -> friendship -> requester veto -> peer online
    /// -> peer veto -> ChatServer scan again -> send the bare A0. The success path sends
    /// NO frame to the GameServer; the answer arrives later through the 0xA0 reassembly.
    /// </summary>
    private async ValueTask HandleChatRoomCreateAsync(
        ServerConnection connection,
        byte[] inner,
        CancellationToken cancellationToken)
    {
        ExProtocol.ChatRoomCreateRequest create = ExProtocol.ParseChatRoomCreate(inner);

        if (ResolveChatServerSlot() < 0)
        {
            _log.Warn("error-L1 : ChatServer not found");
            await SendChatRoomResultAsync(
                connection.Id,
                result: 2,
                create.Number,
                create.Name,
                create.FriendName,
                roomNumber: 0,
                ticket: 0,
                type: 0,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        OnlineMember? node = Find(create.Name);
        if (node is null)
        {
            return; // silent (取证-B §6 "静默分支")
        }

        node.Touch(create.Number, connection.Id);

        if (!await HasFriendAsync(node, create.FriendName, cancellationToken).ConfigureAwait(false))
        {
            _log.Info($"Friend not found. {create.FriendName}");
            await SendChatRoomResultAsync(
                connection.Id,
                result: 0,
                create.Number,
                create.Name,
                create.FriendName,
                roomNumber: 0,
                ticket: 0,
                type: 0,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!node.ChatAllowed)
        {
            return; // silent, native only logs this on the 0xA2 path
        }

        OnlineMember? peer = Find(create.FriendName);
        if (peer is null)
        {
            await SendChatRoomResultAsync(
                connection.Id,
                result: 0,
                create.Number,
                create.Name,
                create.FriendName,
                roomNumber: 0,
                ticket: 0,
                type: 0,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!peer.ChatAllowed)
        {
            return;
        }

        int chatServerSlot = ResolveChatServerSlot();
        if (chatServerSlot < 0)
        {
            _log.Warn("[DCCreateChatRoom] Chat Server Not Found");
            return; // no frame, even though the request was fully valid
        }

        ServerConnection? chatServer = FindSlotConnection(chatServerSlot);
        if (chatServer is null)
        {
            _log.Warn("[DCCreateChatRoom] Chat Server Not Found");
            return;
        }

        // 0x50 admission authorizations for both endpoint IPs BEFORE the A0, on the same
        // socket: with the ChatServer factory default ControlIPActive=1 and no 0x50 producer
        // anywhere in the native stack, the tickets this A0 issues were unusable ("connect
        // then drop", report #29 P0-1). SendRawAsync logs-and-continues on IO failure exactly
        // like the native A0 send, so a dead link loses the 0x50s and the A0 together.
        if (create.SelfIp is not null)
        {
            await SendRawAsync(
                chatServer, ExProtocol.BuildChatServerIpAuthorization(create.SelfIp, "EXDS-A0"), cancellationToken).ConfigureAwait(false);
        }

        if (create.FriendIp is not null)
        {
            await SendRawAsync(
                chatServer, ExProtocol.BuildChatServerIpAuthorization(create.FriendIp, "EXDS-A0"), cancellationToken).ConfigureAwait(false);
        }

        // A0 carries user numbers AND EXDS connection indexes as the routing key the
        // ChatServer echoes back into 0xA0[26..27]/[28..29] - never a server code.
        byte[] request = ExProtocol.BuildChatServerRoomCreate(
            create.Name,
            create.FriendName,
            create.Number,
            (ushort)connection.Id,
            peer.Number,
            (ushort)peer.ConnIndex);
        await SendRawAsync(chatServer, request, cancellationToken).ConfigureAwait(false);
        _log.Info(
            $"chat room create req : [szName:{create.Name}] [usernumber:{create.Number}] [friendnumber:{peer.Number}]");
    }

    /// <summary>
    /// 0x74 room invitation (sub_140006CB0, 取证-B §3.2). The 20B result frame goes back on
    /// every branch; the A1 only when the invited member is online and not chat-vetoed.
    /// </summary>
    private async ValueTask HandleChatRoomInviteAsync(
        ServerConnection connection,
        byte[] inner,
        CancellationToken cancellationToken)
    {
        ExProtocol.ChatRoomInvitationRequest invite = ExProtocol.ParseChatRoomInvitation(inner);
        // sub_140006CB0 looks up req[16..25] - the INVITED member - and nothing else:
        // `while (node+8 name != req[16] ... )` then the single gate node+924 (chat allow).
        // The inviter is never resolved and its online state never gates this branch, so a
        // requester that has left cannot lose the A1 here (that would be a native-divergent
        // Result=0).
        OnlineMember? invited = Find(invite.FriendName);
        byte result;

        if (invited is null)
        {
            _log.Warn($"Msg-L3: friend Invitation req fail: user not connected [FriendName:{invite.FriendName}]");
            result = 0;
        }
        else if (!invited.ChatAllowed)
        {
            _log.Warn(
                $"Msg-L3 : friend Invitation req rejection: [FriendName:{invite.FriendName}] " +
                $"ROOM:{invite.RoomNumber} Server:{invited.ConnIndex}");
            result = 0;
        }
        else
        {
            result = 1;
            _log.Info(
                $"Msg-L3 : friend Invitation req : [Name:{invite.Name}]->[FriendName:{invite.FriendName}] " +
                $"ROOM:{invite.RoomNumber} Server:{invited.ConnIndex} User:{invited.Number}");
            int chatServerSlot = ResolveChatServerSlot();
            ServerConnection? chatServer = chatServerSlot < 0 ? null : FindSlotConnection(chatServerSlot);
            if (chatServer is null)
            {
                // 取证-B §3.2-3: the native logs and still answers Result=1 - the A1 is the
                // only thing lost here.
                _log.Warn("[DGRoomInvitationReq] Chat Server Not Found");
            }
            else
            {
                // 0x50 for the invited endpoint before the A1, same socket and same rationale
                // as the create leg above (report #29 P0-1).
                if (invite.InvitedIp is not null)
                {
                    await SendRawAsync(
                        chatServer, ExProtocol.BuildChatServerIpAuthorization(invite.InvitedIp, "EXDS-A1"), cancellationToken).ConfigureAwait(false);
                }

                // A1: invited member's number + that member's EXDS connection index, type
                // is the native constant 1 (the old 0x57 leaked into the client frame).
                byte[] request = ExProtocol.BuildChatServerRoomInvite(
                    invite.RoomNumber,
                    invite.FriendName,
                    invited.Number,
                    (ushort)invited.ConnIndex,
                    type: 1);
                await SendRawAsync(chatServer, request, cancellationToken).ConfigureAwait(false);
                _log.Info($"chat server friend Invitation req (room:{invite.RoomNumber} / server:{invited.ConnIndex}) usernumber:{invited.Number}");
            }
        }

        await SendToSlotAsync(
            connection.Id,
            ExProtocol.BuildChatRoomInviteResult(result, invite.Number, invite.Name, invite.WindowGuid),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 0xA0 (sub_140008A70): the ChatServer answer is NOT forwarded - the 52B 0x66 result
    /// is rebuilt field by field and routed by p[28..29], the EXDS connection index the
    /// ChatServer echoed from the A0 request (取证-B §5.2, #230 closed).
    /// </summary>
    private async ValueTask HandleChatRoomCreateAnswerAsync(byte[] inner, CancellationToken cancellationToken)
    {
        if (ResolveChatServerSlot() < 0)
        {
            // Native precondition: even with the answer in hand, no ChatServer slot means
            // no frame to the GameServer.
            _log.Warn("[DCCreateChatRoom] Chat Server Not Found");
            return;
        }

        ExProtocol.ChatRoomCreateAnswer answer = ExProtocol.ParseChatRoomCreateAnswer(inner);
        await SendToSlotAsync(
            answer.RouteIndex,
            ExProtocol.BuildChatRoomCreateResult(
                answer.Result,
                answer.Number,
                answer.Name,
                answer.FriendName,
                _options.ChatServerAddress,
                answer.RoomNumber,
                answer.Ticket,
                answer.Type),
            cancellationToken).ConfigureAwait(false);

        OnlineMember? node = Find(answer.Name);
        node?.RecordFriendRoom(answer.FriendName, answer.RoomNumber);
        _log.Info($"chat room create req ret (Name:{answer.Name} / IpAddr:{_options.ChatServerAddress}) Result:{answer.Result}");
    }

    /// <summary>
    /// 0xA2 room re-invitation from the ChatServer (sub_14000A660 -> case 0xA2, 取证-B §5.3):
    /// a 0x66 result with Result=1 / Type=2 and the address filled unconditionally.
    /// The native routes by table[req[4..5]] (room number used as a slot index, 取证-B §8.2
    /// unresolved); the member's own registered slot is the same value in a working setup
    /// and cannot strand the frame, so routing uses the node.
    /// </summary>
    private async ValueTask HandleChatRoomReinvitationAsync(byte[] inner, CancellationToken cancellationToken)
    {
        ExProtocol.ChatRoomReinvitation reinvitation = ExProtocol.ParseChatRoomReinvitation(inner);
        OnlineMember? node = Find(reinvitation.Name);
        if (node is null)
        {
            return;
        }

        if (!node.ChatAllowed)
        {
            _log.Warn($"Msg-L3 : [Name:{node.Name}] chat veto state");
            return;
        }

        await SendToSlotAsync(
            node.ConnIndex,
            ExProtocol.BuildChatRoomCreateResult(
                result: 1,
                node.Number,
                node.Name,
                reinvitation.Name,
                _options.ChatServerAddress,
                reinvitation.RoomNumber,
                reinvitation.Ticket,
                type: 2),
            cancellationToken).ConfigureAwait(false);
        _log.Info($"chat room #2 create req result (Name:{node.Name} / ChatServerAddress:{_options.ChatServerAddress})");
    }

    private async ValueTask SendChatRoomResultAsync(
        int slot,
        byte result,
        ushort number,
        string name,
        string friendName,
        ushort roomNumber,
        uint ticket,
        byte type,
        CancellationToken cancellationToken)
    {
        await SendToSlotAsync(
            slot,
            ExProtocol.BuildChatRoomCreateResult(
                result,
                number,
                name,
                friendName,
                _options.ChatServerAddress,
                roomNumber,
                ticket,
                type),
            cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // Online table (取证-A §0.3)
    // ------------------------------------------------------------------

    /// <summary>
    /// sub_1400065D0 / sub_140006CB0 / sub_140008A70 all re-scan the 20 slots on every use
    /// and take the LOWEST connection record whose registration type (u16@0x38) is 0xFFFD.
    /// A cached slot would go stale when the ChatServer restarts into a different slot, or
    /// when that slot re-registers as an ordinary GameServer.
    /// </summary>
    private int ResolveChatServerSlot()
    {
        int best = -1;
        foreach (KeyValuePair<int, GameServerEntry> pair in _servers)
        {
            if (pair.Value.ServerCode != ExProtocol.ChatServerType)
            {
                continue;
            }

            if (best < 0 || pair.Key < best)
            {
                best = pair.Key;
            }
        }

        return best;
    }

    private OnlineMember? Find(string name) =>
        name.Length > 0 && _members.TryGetValue(name, out OnlineMember? node) ? node : null;

    /// <summary>
    /// 取证-A §3.1 end / 取证-C §五 step 2 (sub_140005030): GUID, MemoTotal and the
    /// 50-slot friend table. Re-runs on every 0x60 (the native reloads per call).
    /// The slot marker the native stores is the PLACEHOLDER 1 (deleted rows get the
    /// reserved 30000) - never the peer's live number; sub_140008140 later rewrites the
    /// marker to the real number for friends that are online. The state bytes start as
    /// 0xFF and are filled by the same roster pass.
    /// </summary>
    private async ValueTask LoadFriendTableAsync(OnlineMember node, CancellationToken cancellationToken)
    {
        (int guid, byte memoTotal) = await _repository.GetUserGuidAsync(node.Name, cancellationToken).ConfigureAwait(false);
        if (guid < 0)
        {
            await _repository.UserGuidCreateAsync(node.Name, cancellationToken).ConfigureAwait(false);
            (guid, memoTotal) = await _repository.GetUserGuidAsync(node.Name, cancellationToken).ConfigureAwait(false);
        }

        if (guid < 0)
        {
            return;
        }

        node.Guid = guid;
        node.MemoTotal = memoTotal;
        IReadOnlyList<(string FriendName, bool Deleted)> friends = await _repository
            .GetFriendListAsync(guid, cancellationToken)
            .ConfigureAwait(false);
        if (friends.Count > OnlineMember.FriendSlotCount - 1)
        {
            _log.Warn($"error-L1 : SQL Max friend (count:{friends.Count})");
        }

        node.ResetFriendTable(node.State);
        for (int i = 0; i < friends.Count && i < OnlineMember.FriendSlotCount - 1; i++)
        {
            (string friendName, bool deleted) = friends[i];
            node.SetFriendSlot(
                i + 1,
                friendName,
                deleted ? OnlineMember.DeletedSlot : 1,
                -1,
                0xFF);
        }

        node.FriendTableLoaded = true;
    }

    /// <summary>
    /// The relationship gate of 0x66. Reads the in-memory table the native checks; when
    /// this member never went through a DB-backed 0x60 (live mode), load the table first
    /// so the gate is the same one, not a second source of truth.
    /// </summary>
    private async ValueTask<bool> HasFriendAsync(OnlineMember node, string friendName, CancellationToken cancellationToken)
    {
        if (!node.FriendTableLoaded)
        {
            await LoadFriendTableAsync(node, cancellationToken).ConfigureAwait(false);
        }

        return node.HasFriend(friendName);
    }

    private GameServerEntry ResolveServer(int slot) =>
        _servers.TryGetValue(slot, out GameServerEntry? entry)
            ? entry
            : new GameServerEntry(slot, 0, 0, string.Empty, 0, 0);

    /// <summary>
    /// Socket teardown = sub_140023C70 → sub_140002730. The native closes the socket FIRST and
    /// then runs four steps in this order for every name record whose ServerCode word matches
    /// the dying connection:
    ///   1. the shop-cache pass (sub_14001B660 with a4 = 1: no UPDATE, no answer, but the
    ///      0x7C/0x20 broadcast still fires);
    ///   2. sub_1400084D0 - friend-visible 0x62 0xFF fan-out + node unlink;
    ///   3. sub_14000F350 → F490/FB90 - clear the member's party slot, then re-broadcast the
    ///      216-byte snapshot through the leader name (the native keeps slot+0 and the member
    ///      name on purpose, which is why the lookup right after it still resolves);
    ///   4. the one unconditional SQL statement, <c>EXEC WZ_DeleteWaitPartyMatchingList</c>.
    /// Steps 1 and 3/4 were documented no-ops before this batch; the friend step (2) was the
    /// only one implemented.
    /// The native never frees its 960-byte user nodes (取证-C §五 risk 2); removing them is our
    /// deliberate, stricter lifetime model.
    /// </summary>
    private async Task RemoveServerUsersAsync(int serverSlot)
    {
        GameServerEntry server = ResolveServer(serverSlot);
        IReadOnlyList<NameCacheEntry> records = _nameCache.RemoveByServer(server.ServerCode, serverSlot);

        // Native 2730 processes all four steps for one name before advancing the map.
        var names = records.Select(static record => record.Name)
            .Concat(_members.Values.Where(node => node.ConnIndex == serverSlot).Select(static node => node.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (string name in names)
        {
            byte[] pseudoRequest = BuildShopPseudoRequest(name, 0);
            await RunShopProfilePassAsync(pseudoRequest, suppressAnswer: true, CancellationToken.None)
                .ConfigureAwait(false);

            // Step 2: friend fan-out + unlink (sub_1400084D0).
            await RemoveMemberAndNotifyFriendsAsync(name, CancellationToken.None).ConfigureAwait(false);

            // Step 3: party slot cleanup + 216-byte re-broadcast (sub_14000F350 / FB90).
            if (await PartySlotDisconnectAsync(name, CancellationToken.None).ConfigureAwait(false))
            {
                PartyNode? leaderParty = _parties.FindByLeader(name);
                if (leaderParty is not null)
                {
                    await BroadcastPartySnapshotAsync(leaderParty, broadcastOnly: false, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                else
                {
                    PartyNode? memberParty = _parties.FindByMember(name);
                    if (memberParty is not null)
                    {
                        await BroadcastPartySnapshotAsync(memberParty, broadcastOnly: false, CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                }
            }

            // Step 4: the one unconditional SQL statement, once per name record (the native runs
            // it inside the same 2730:44 loop that owns steps 1-3).
            await _repository
                .DeleteWaitPartyMatchingAsync(name, CancellationToken.None)
                .ConfigureAwait(false);
            _waitMatching.Remove(name);
        }

        // The native keeps both the shop-cache nodes (keyed by name, not by connection) and any
        // wait-list row of a player that never sent a 0x60 on this connection, so neither table is
        // swept here - only the per-record work above.
    }

    /// <summary>
    /// sub_1400084D0's fan-out half: a 28-byte 0x62 with state 0xFF to every friend whose
    /// marker is a REAL number (marker &gt; 1, and not the 30000 delete placeholder) and whose
    /// conn slot is known. The frame itself is <see cref="ExProtocol.BuildFriendPush"/>.
    /// </summary>
    private async ValueTask NotifyFriendsOfRemovalAsync(OnlineMember node, CancellationToken cancellationToken)
    {
        for (int slot = 1; slot < OnlineMember.FriendSlotCount; slot++)
        {
            short marker = node.FriendNumbers[slot];
            if (marker <= 1 || marker == OnlineMember.DeletedSlot)
            {
                continue;
            }

            int friendSlot = node.FriendSlots[slot];
            if (friendSlot < 0)
            {
                continue;
            }

            await SendToSlotAsync(
                friendSlot,
                ExProtocol.BuildFriendPush((ushort)marker, node.FriendNames[slot], node.Name, RemovedState),
                cancellationToken).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------
    // Outbound
    // ------------------------------------------------------------------

    private ServerConnection? FindSlotConnection(int slot) =>
        slot >= 0 && slot < MaxConnections
            ? _slots[slot]
            : null;

    /// <summary>
    /// Friend-family frame to a GameServer: staging frame in, 0xE1-wrapped bytes out
    /// (sub_140005BF0). A route index that is out of range or whose connection is gone is
    /// dropped silently, exactly like sub_140023AA0 returning without writing - never
    /// broadcast, never resolved by name.
    /// </summary>
    private async ValueTask SendToSlotAsync(int slot, byte[] staging, CancellationToken cancellationToken)
    {
        ServerConnection? target = FindSlotConnection(slot);
        if (target is null)
        {
            _log.Info($"[Send] route slot {slot} has no connection, frame dropped (native sub_140023AA0 behaviour)");
            return;
        }

        await SendWrappedAsync(target, staging, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask SendWrappedAsync(ServerConnection connection, byte[] staging, CancellationToken cancellationToken)
    {
        try
        {
            byte[] wire = ExProtocol.WrapForGameServer(staging);
            await connection.SendAsync(wire, cancellationToken).ConfigureAwait(false);
            _log.Packet($"conn={connection.Id} direction=send wrapped size={wire.Length} hex={Convert.ToHexString(wire)}");
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            _log.Warn($"[Send] conn={connection.Id} {exception.Message}");
        }
    }

    /// <summary>Bare frame straight to the socket (A0/A1 to the ChatServer - no 0xE1).</summary>
    private async ValueTask SendRawAsync(ServerConnection connection, byte[] packet, CancellationToken cancellationToken)
    {
        try
        {
            await connection.SendAsync(packet, cancellationToken).ConfigureAwait(false);
            _log.Packet($"conn={connection.Id} direction=send bare size={packet.Length} hex={Convert.ToHexString(packet)}");
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            _log.Warn($"[Send] conn={connection.Id} {exception.Message}");
        }
    }

    private void WriteStatus(string state)
    {
        if (_statusPath is null)
        {
            return;
        }

        try
        {
            var status = new
            {
                state,
                pid = Environment.ProcessId,
                port = BoundPort,
                captureOnly = _options.CaptureOnly,
                serverCount = _servers.Count,
                userCount = _members.Count,
                chatServerSlot = ResolveChatServerSlot(),
                updatedUtc = DateTime.UtcNow,
            };
            string json = JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true });

            // The local control panel reads this file while we write it, so the swap has to
            // be atomic; UnauthorizedAccessException is what an AV/held handle gives us.
            string temporary = _statusPath + ".tmp";
            lock (_statusSync)
            {
                File.WriteAllText(temporary, json);
                File.Move(temporary, _statusPath, overwrite: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public ValueTask DisposeAsync()
    {
        _listener?.Stop();
        lock (_slotSync)
        {
            foreach (ServerConnection? connection in _slots)
            {
                connection?.Client.Dispose();
            }
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// One node of the native 960-byte online-member table (取证-A §0.3). Slot 0 of every
/// friend array is the member itself, which is why the friend loops start at 1 (0x65 is
/// the documented exception and starts at 0).
/// </summary>
internal sealed class OnlineMember
{
    /// <summary>Native table geometry: 50 name slots, step 11 bytes, u16 marker per slot.</summary>
    public const int FriendSlotCount = 50;

    /// <summary>Reserved marker stored for a deleted (Del==1) friend row - never 0x62-fanned out.</summary>
    public const short DeletedSlot = 30000;

    public OnlineMember(string name, ushort number, int connIndex, byte state)
    {
        Name = name;
        Number = number;
        ConnIndex = connIndex;
        State = state;
        FriendNames = new string[FriendSlotCount];
        Array.Fill(FriendNames, string.Empty);
        FriendNumbers = new short[FriendSlotCount];
        Array.Fill(FriendNumbers, (short)-1);
        FriendSlots = new int[FriendSlotCount];
        Array.Fill(FriendSlots, -1);
        // Native sub_140004A10 leaves slots 1..49 at 0xFF until the roster pass fills them.
        FriendStates = new byte[FriendSlotCount];
        Array.Fill(FriendStates, (byte)0xFF);
        FriendRooms = new ushort[FriendSlotCount];
        FriendNames[0] = name;
        FriendNumbers[0] = (short)number;
        FriendSlots[0] = connIndex;
        FriendStates[0] = state;
        FriendCount = 1;
    }

    public string Name { get; set; }

    /// <summary>node+4 - the character number the GameServer reports in the frame.</summary>
    public ushort Number { get; set; }

    /// <summary>node+6 - the EXDS connection slot that owns this member (the routing key).</summary>
    public int ConnIndex { get; set; }

    /// <summary>node+872 slot 0 - own state byte, low byte of the connection record (+108).</summary>
    public byte State { get; set; }

    /// <summary>node+0 / +932 - T_FriendMain GUID, -1 until loaded.</summary>
    public int Guid { get; set; } = -1;

    /// <summary>node+932 - T_FriendMain MemoTotal (BYTE), feeds the roster answer's [17].</summary>
    public byte MemoTotal { get; set; }

    /// <summary>True once a DB-backed 0x60 filled the friend table.</summary>
    public bool FriendTableLoaded { get; set; }

    /// <summary>node+924 - chat permission; the native sets it when the node is created.</summary>
    public bool ChatAllowed { get; set; } = true;

    /// <summary>node+928 - secondary state (the 0x62 handler stores -3 for state 2).</summary>
    public byte SecondaryState { get; set; }

    /// <summary>node+936 - "0x61 already pushed" counter; can go negative (取证-A §3.2-5).</summary>
    public int WaitAddNotified { get; set; }

    /// <summary>node+670 - number of occupied slots including the member itself.</summary>
    public int FriendCount { get; set; }

    public string[] FriendNames { get; }

    /// <summary>node+570 - -1 = empty, 30000 = deleted, otherwise the peer's number.</summary>
    public short[] FriendNumbers { get; }

    /// <summary>node+772 - the peer's EXDS connection slot, 0xFFFF when offline.</summary>
    public int[] FriendSlots { get; }

    /// <summary>node+872 - per-slot state byte.</summary>
    public byte[] FriendStates { get; }

    /// <summary>node+672 - room number written back by the 0xA0 answer (取证-B §5.2).</summary>
    public ushort[] FriendRooms { get; }

    /// <summary>Refresh the routing fields from a frame that carries number + name (N6).</summary>
    public void Touch(ushort number, int connIndex)
    {
        Number = number;
        ConnIndex = connIndex;
    }

    public bool HasFriend(string friendName) => FindFriendSlot(friendName, fromZero: false) >= 0;

    /// <summary>
    /// Occupied slots only (marker >= 0, which includes the 30000 marker - the native
    /// compares with >= 0 here too). Returns -1 when no slot matches.
    /// </summary>
    public int FindFriendSlot(string friendName, bool fromZero)
    {
        for (int i = fromZero ? 0 : 1; i < FriendSlotCount; i++)
        {
            if (FriendNumbers[i] >= 0 && string.Equals(FriendNames[i], friendName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>First slot whose marker is negative, excluding the self slot (取证-A §0.3).</summary>
    public int FirstEmptyFriendSlot()
    {
        for (int i = 1; i < FriendSlotCount; i++)
        {
            if (FriendNumbers[i] < 0)
            {
                return i;
            }
        }

        return -1;
    }

    public void AddFriendSlot(string friendName, int number, int connIndex, byte state)
    {
        int slot = FirstEmptyFriendSlot();
        if (slot < 0)
        {
            return;
        }

        SetFriendSlot(slot, friendName, number, connIndex, state);
    }

    public void SetFriendSlot(int slot, string friendName, int number, int connIndex, byte state)
    {
        bool wasEmpty = FriendNumbers[slot] < 0;
        FriendNames[slot] = friendName;
        FriendNumbers[slot] = (short)number;
        FriendSlots[slot] = connIndex;
        FriendStates[slot] = state;
        if (wasEmpty && slot > 0)
        {
            FriendCount++;
        }
    }

    /// <summary>
    /// 取证-A §2.2 step 3: only the marker is cleared, the name stays (native too), and
    /// <c>--node[670]</c> is unconditional - 0x65 scans from slot 0, so clearing slot 0
    /// still decrements.
    /// </summary>
    public void ClearFriendSlot(int slot)
    {
        FriendNumbers[slot] = -1;
        FriendCount--;
    }

    public void RecordFriendRoom(string friendName, ushort roomNumber)
    {
        // sub_140008A70 scans from slot 0 (n50 = 0) when it writes the room number back.
        int slot = FindFriendSlot(friendName, fromZero: true);
        if (slot >= 0)
        {
            FriendRooms[slot] = roomNumber;
        }
    }

    /// <summary>
    /// Reload path: drop slots 1..49, keep the self slot 0 (sub_140004A10 shape). The
    /// state bytes start at 0xFF ("offline") - sub_140008140's pass is what fills them
    /// with the live member states, and the conn slots start unknown (-1) for the same
    /// reason.
    /// </summary>
    public void ResetFriendTable(byte ownState)
    {
        Array.Fill(FriendNames, string.Empty);
        Array.Fill(FriendNumbers, (short)-1);
        Array.Fill(FriendSlots, -1);
        Array.Fill(FriendStates, (byte)0xFF);
        Array.Fill(FriendRooms, (ushort)0);
        FriendNames[0] = Name;
        FriendNumbers[0] = (short)Number;
        FriendSlots[0] = ConnIndex;
        FriendStates[0] = ownState;
        State = ownState;
        FriendCount = 1;
    }
}

/// <summary>
/// The native AllowableIpList.txt is a three-line format - an entry count, quoted
/// addresses and an "end" sentinel (dump/AllowableIpList.txt, and VM_READY's START
/// script copies exactly that file next to the server). Plain IP-per-line keeps working,
/// and an EMPTY list still allows everything: both original seasons leave the gate
/// inactive (取证-D), so a default-deny rewrite would be a behaviour change, not a fix.
/// Getting this wrong under the default UseControlIP=true rejects every GameServer and
/// the ChatServer (取证-E N4).
/// </summary>
internal sealed class IpAllowList
{
    private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _allowed.Count;

    public static IpAllowList Load(string path)
    {
        var list = new IpAllowList();
        if (!File.Exists(path))
        {
            return list;
        }

        foreach (string originalLine in File.ReadLines(path))
        {
            string line = originalLine.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            if (line.Equals("end", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            line = line.Trim('"', '\'').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            // The count header is all digits; no address can be, so skipping it is safe.
            if (line.All(char.IsDigit))
            {
                continue;
            }

            list._allowed.Add(line);
        }

        return list;
    }

    public bool IsAllowed(string address) => _allowed.Count == 0 || _allowed.Contains(address);
}

internal sealed class ServerConnection
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public ServerConnection(int id, TcpClient client)
    {
        Id = id;
        Client = client;
        RemoteEndPoint = (IPEndPoint?)client.Client.RemoteEndPoint ?? new IPEndPoint(IPAddress.None, 0);
    }

    /// <summary>The 0..19 slot index; A0/A1 carry it as the ChatServer routing key.</summary>
    public int Id { get; }

    public TcpClient Client { get; }

    public IPEndPoint RemoteEndPoint { get; }

    public IPAddress RemoteAddress => RemoteEndPoint.Address;

    public MuPacketStreamDecoder Decoder { get; } = new(0x8000);

    public async Task SendAsync(byte[] packet, CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            NetworkStream stream = Client.GetStream();
            await stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
