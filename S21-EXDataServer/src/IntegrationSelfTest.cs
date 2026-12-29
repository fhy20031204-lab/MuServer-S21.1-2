using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.EXDataServer;

/// <summary>
/// End-to-end bench for the rewritten host topology (取证-B §4.3/§7.2-11, 取证-E §二 2.2):
/// EXDataServer owns ONE listener and never dials out, so the fake ChatServer dials INTO
/// host.BoundPort and registers with the u16@0x38 = 0xFFFD marker - the old reverse model
/// (EXDS bridging out to a ChatServer listener) is what made the bench green while the
/// live chain could not connect at all.
///
/// Frames are built the way a real GameServer builds them (取证-E §五-2): the 0x66 create
/// is a 26-byte inner frame, not the 30-byte fixture that only existed here.
///
/// Assertion order is the test: every step reads exactly the frames the native server
/// would emit, in the native order, and asserts "nothing arrives" where the native
/// branch is silent.
/// </summary>
internal static partial class IntegrationSelfTest
{
    private const ushort AliceNumber = 101;
    private const ushort BobNumber = 102;
    private const ushort CarlNumber = 103;
    private const ushort DaveNumber = 104;
    private const ushort EveNumber = 105;
    // 23 keeps (state % 20) non-zero, so the roster entry state assertion cannot pass
    // on a zeroed buffer by accident (the old value 20 made every entry state 0).
    private const ushort GameServerCode = 23;
    private const ushort GameServer2Code = 30;
    private const ushort MailMemoIndex = 77;
    private const ushort WrittenMemoIndex = 12;
    private const uint MailEcho = 0xAABB_CCDD;
    private const uint Ticket = 0x0010_0007;
    private const uint FriendTicket = 0x0020_0009;
    private const uint WindowGuid = 0xAABB_CCDD;
    private const string ChatServerAddress = "127.0.0.1";

    public static async Task RunAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var repository = new TestRepository();
        var options = new EXDataServerOptions
        {
            ListenPort = 0,
            UseControlIp = false,
            CaptureOnly = false,
            ChatServerAddress = ChatServerAddress,
        };

        await using var host = new EXDataServerHost(options, log, repository);
        Task hostTask = host.RunAsync(cancellation.Token);
        Assert(host.BoundPort > 0, "host bound a port");

        using var gameServer = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await gameServer.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
        NetworkStream gsStream = gameServer.GetStream();

        // 1. GameServer registers and gets the native ack.
        await gsStream.WriteAsync(BuildRegistration(1, 55901, "GameServer", GameServerCode), cancellation.Token).ConfigureAwait(false);
        byte[] gsAck = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(gsAck is [0xC1, 0x04, 0x00, 0x01], "GameServer registration ack C1 04 00 01");

        // 2. The ChatServer dials IN as well (55981 is the only face) and registers with
        //    type 0xFFFD; that registration is the only thing that makes it findable.
        using var chatServer = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await chatServer.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
        NetworkStream chatStream = chatServer.GetStream();
        await chatStream.WriteAsync(BuildRegistration(2, 55980, "ChatServer", ExProtocol.ChatServerType), cancellation.Token).ConfigureAwait(false);
        byte[] chatAck = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(chatAck is [0xC1, 0x04, 0x00, 0x01], "ChatServer registration ack C1 04 00 01");

        // 3. 0x60 ConnectMember now runs the FULL native chain (sub_140007AD0): roster
        //    answer (sub_140008140) -> connect-time 0x61 -> 0x62 fan-out to online
        //    friends -> T_FriendMail push (sub_140005480). Alice arrives first: her
        //    roster lists Bob (offline -> state 0xFF) and nothing else leaves. Bob's
        //    connect then produces four frames in order: roster (Alice online ->
        //    state 23%20=3), the 0x62 push to Alice, and one 92B mail push for the
        //    row the fixture gave Bob's GUID.
        await SendTunnelAsync(gsStream, BuildMemberFrame(AliceNumber, "Alice"), cancellation.Token).ConfigureAwait(false);
        byte[] aliceRosterWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(aliceRosterWire, 32, 0x60), "0x60 answers with the C2 00 20 E1 60 roster frame (31B inner + tunnel byte)");
        byte[] aliceRoster = Unwrap(aliceRosterWire);
        Assert(aliceRoster.Length == 31 && aliceRoster[3] == 0x60, "roster inner is 20B header + 1 entry");
        Assert(ReadU16(aliceRoster, 4) == AliceNumber && ReadName(aliceRoster, 6) == "Alice", "roster Number@4 / Name@6");
        Assert(aliceRoster[16] == 1, "roster entry count@16");
        Assert(aliceRoster[17] == 5, "roster MemoTotal@17 comes from the SECOND column of SELECT GUID, MemoTotal");
        Assert(aliceRoster[18] == (byte)GameServerCode, "roster server byte@18 = registration ServerCode low byte (Code60 != 1)");
        Assert(ReadName(aliceRoster, 20) == "Bob" && aliceRoster[30] == 0xFF, "offline friend entry = name + state 0xFF");
        await AssertQuietAsync(gameServer.Client, "Alice's connect fan-out and mail push stay silent (no friend online, no mail rows)", cancellation.Token).ConfigureAwait(false);

        await SendTunnelAsync(gsStream, BuildMemberFrame(BobNumber, "Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] bobRosterWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(bobRosterWire, 32, 0x60), "Bob's 0x60 also answers with the roster frame first");
        byte[] bobRoster = Unwrap(bobRosterWire);
        Assert(ReadName(bobRoster, 20) == "Alice", "Bob's roster carries Alice");
        Assert(
            bobRoster[30] == GameServerCode % 20,
            $"online friend entry state@entry[10] = member state % 20 ({GameServerCode} % 20) - Alice lists Bob so the state survives");

        byte[] onlinePush = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(onlinePush, 29, 0x62), "0x60 fans the newcomer's state out as C1 1D E1 62 to the online friend");
        byte[] onlineInner = Unwrap(onlinePush);
        Assert(
            ReadU16(onlineInner, 4) == AliceNumber && ReadName(onlineInner, 6) == "Alice" &&
            ReadName(onlineInner, 0x10) == "Bob" && onlineInner[26] == GameServerCode,
            "0x62 fan-out carries the friend as recipient, the newcomer as changer and the state byte");

        byte[] bobMailPush = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(bobMailPush, 93, 0x71), "the T_FriendMail fan-out reaches Bob as C2 00 5C E1 71 (92B inner)");
        byte[] bobMailInner = Unwrap(bobMailPush);
        Assert(ReadU16(bobMailInner, 4) == BobNumber && ReadU16(bobMailInner, 6) == MailMemoIndex, "mail push Number@4 / MemoIndex@6");
        Assert(ReadName(bobMailInner, 8) == "Alice" && ReadName(bobMailInner, 0x12) == "Bob", "mail push FriendName@8 (sender) / recipient@18");
        Assert(bobMailInner[90] == 0, "mail push bRead@90 straight from the row");
        await AssertQuietAsync(gameServer.Client, "Bob's connect chain ends after roster + 0x62 + the single mail row", cancellation.Token).ConfigureAwait(false);

        await SendTunnelAsync(gsStream, BuildMemberFrame(CarlNumber, "Carl"), cancellation.Token).ConfigureAwait(false);
        byte[] carlRosterWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(carlRosterWire, 21, 0x60), "Carl's empty friend table still answers the 20-byte roster header");
        byte[] carlRoster = Unwrap(carlRosterWire);
        Assert(carlRoster[16] == 0 && carlRoster[17] == 0, "empty table -> count 0 / MemoTotal 0");
        await AssertQuietAsync(gameServer.Client, "a member with an empty friend table fans out nothing", cancellation.Token).ConfigureAwait(false);

        await SendTunnelAsync(gsStream, BuildMemberFrame(DaveNumber, "Dave"), cancellation.Token).ConfigureAwait(false);
        byte[] daveRosterWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(daveRosterWire, 21, 0x60), "Dave (no T_FriendMain GUID at all) still gets the roster - sub_140007AD0 ignores the load verdict");
        await AssertQuietAsync(gameServer.Client, "Dave's connect sends nothing beyond the roster", cancellation.Token).ConfigureAwait(false);

        // 4. 0x63 friend add, success path with the target online (取证-A §1.4/§1.5).
        //    Three frames leave in native order: the 0x61 notify for Carl, the 0x62 push
        //    for Carl, then the unconditional 0x63 answer for Alice.
        int waitFriendAddsBefore = repository.WaitFriendAddCalls;
        await SendTunnelAsync(gsStream, BuildNamePairFrame(0x63, AliceNumber, "Alice", "Carl"), cancellation.Token).ConfigureAwait(false);

        byte[] waitAddNotify = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(waitAddNotify, 27, 0x61), "0x61 notify reaches the GameServer as C1 1B E1 61");
        byte[] notifyInner = Unwrap(waitAddNotify);
        Assert(notifyInner.Length == 26 && notifyInner[2] == 0x61, "0x61 staging frame is 26 bytes");
        Assert(ReadU16(notifyInner, 4) == CarlNumber, "0x61 recipient Number@4");
        Assert(ReadName(notifyInner, 6) == "Carl", "0x61 recipient Name@6");
        Assert(ReadName(notifyInner, 0x10) == "Alice", "0x61 requester@16 comes from T_WaitFriend");

        byte[] addPush = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(addPush, 29, 0x62), "0x62 push reaches the GameServer as C1 1D E1 62");
        byte[] pushInner = Unwrap(addPush);
        Assert(ReadU16(pushInner, 4) == CarlNumber && ReadName(pushInner, 6) == "Carl", "0x62 recipient number/name");
        Assert(ReadName(pushInner, 0x10) == "Alice", "0x62 changer name@16");
        Assert(pushInner[26] == GameServerCode, "0x62 state byte@26 = the requester's connection state (low byte of the registration u16@0x38)");

        byte[] addResult = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(addResult, 29, 0x63), "0x63 answer reaches the GameServer as C1 1D E1 63");
        byte[] addInner = Unwrap(addResult);
        Assert(addInner.Length == 28 && addInner[2] == 0x63, "0x63 staging frame is 28 bytes");
        Assert(ReadU16(addInner, 4) == AliceNumber, "0x63 echoes the request Number@4");
        Assert(addInner[6] == 1, "0x63 Result@6 = 1 (WZ_WaitFriendAdd column 8 maps to success)");
        Assert(ReadName(addInner, 7) == "Alice" && ReadName(addInner, 17) == "Carl", "0x63 Name@7 / FriendName@17");
        Assert(addInner[27] == 0xFF, "0x63 answer [27] = 0xFF (native fills the peer server index only when the peer already lists me; we always report unknown)");
        Assert(repository.WaitFriendAddCalls == waitFriendAddsBefore + 1, "0x63 ran WZ_WaitFriendAdd exactly once");

        // 4b. 0x64 wait-add answer. Accepting is the real commit point (sub_1400087A0:
        //     WZ_FriendAdd + own slot + 0x62 to the peer), then the 28B answer; refusing
        //     writes the queue cleanup but sends NO frame at all - the asymmetry the
        //     GameServer's timeout logic depends on (取证-A §3.2-3). Dave is used as the
        //     acceptor because his table does not already contain Alice (a duplicate would
        //     take the native "Friend member" failure path) and he has no T_FriendMain GUID,
        //     so the 0x61 re-notify branch is deterministically silent.
        await SendTunnelAsync(gsStream, BuildWaitAddAnswerFrame(1, DaveNumber, "Dave", "Alice"), cancellation.Token).ConfigureAwait(false);
        byte[] acceptPush = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(acceptPush, 29, 0x62), "0x64 accept pushes 0x62 to the requester first");
        byte[] acceptPushInner = Unwrap(acceptPush);
        Assert(
            ReadU16(acceptPushInner, 4) == AliceNumber && ReadName(acceptPushInner, 6) == "Alice" && ReadName(acceptPushInner, 0x10) == "Dave",
            "0x64 accept push carries the requester as recipient and the acceptor as changer");
        byte[] acceptAnswer = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(acceptAnswer, 29, 0x64), "0x64 accept answers as C1 1D E1 64");
        byte[] acceptInner = Unwrap(acceptAnswer);
        Assert(acceptInner[6] == 1, "0x64 Result@6 = 1 (WZ_FriendAdd column 1)");
        Assert(ReadU16(acceptInner, 4) == DaveNumber && ReadName(acceptInner, 7) == "Dave", "0x64 echoes the acceptor Number@4 / Name@7");
        Assert(acceptInner[27] == 0xFF, "0x64 answer [27] = 0xFF");
        await AssertQuietAsync(gameServer.Client, "the accept path stops after the 0x62 + 0x64 pair (no T_FriendMain GUID, so no 0x61)", cancellation.Token).ConfigureAwait(false);

        int waitFriendDelsBefore = repository.WaitFriendDelCalls;
        await SendTunnelAsync(gsStream, BuildWaitAddAnswerFrame(0, CarlNumber, "Carl", "Alice"), cancellation.Token).ConfigureAwait(false);
        await AssertQuietAsync(gameServer.Client, "a refused 0x64 sends nothing at all (native else-branch has no send)", cancellation.Token).ConfigureAwait(false);
        Assert(repository.WaitFriendDelCalls == waitFriendDelsBefore + 1, "the refused 0x64 still clears the wait queue via WZ_WaitFriendDel");

        // 5. 0x66 chat room create. Real GS shape = 26-byte inner (FriendProtocol
        //    .BuildFriendOption); the 8-step gate chain passes and ONLY the bare A0 goes
        //    out - the GameServer must get nothing until the ChatServer answers.
        await SendTunnelAsync(gsStream, BuildNamePairFrame(0x66, AliceNumber, "Alice", "Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] a0 = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(a0.Length == 32 && a0[0] == 0xC1 && a0[1] == 32 && a0[2] == 0xA0, "ChatServer receives a bare 32-byte A0 (no 0xE1)");
        Assert(ReadName(a0, 3) == "Alice" && ReadName(a0, 13) == "Bob", "A0 name@3 / friend@13");
        Assert(ReadU16(a0, 24) == AliceNumber, "A0 initiator user number@24 = request [4..5]");
        Assert(ReadU16(a0, 26) == 0, "A0 initiator EXDS connection index@26 = the GS slot (routing key, not a server code)");
        Assert(ReadU16(a0, 28) == BobNumber && ReadU16(a0, 30) == 0, "A0 peer user number@28 / connection index@30 from the online node");
        Assert(a0[23] == 0, "A0[23] stays zero (uninitialised in the native builder)");
        await AssertQuietAsync(gameServer.Client, "0x66 success sends NO immediate result frame to the GameServer", cancellation.Token).ConfigureAwait(false);

        // 6. The ChatServer's 0xA0 answer arrives E1-wrapped on its own inbound connection;
        //    the host must REBUILD the 52-byte 0x66 result and route it by [28..29]
        //    (取证-B §5.2), never forward the A0 (the GS dispatcher has no 0xA0 case).
        byte[] answerInner = new byte[44];
        answerInner[0] = 0xC1;
        answerInner[1] = 44;
        answerInner[2] = 0xA0;
        answerInner[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(answerInner.AsSpan(4, 2), 7);
        ExProtocol.WriteFixedString(answerInner.AsSpan(6, 10), "Alice");
        ExProtocol.WriteFixedString(answerInner.AsSpan(16, 10), "Bob");
        BinaryPrimitives.WriteUInt16LittleEndian(answerInner.AsSpan(26, 2), AliceNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(answerInner.AsSpan(28, 2), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(answerInner.AsSpan(32, 4), Ticket);
        answerInner[40] = 0;
        await chatStream.WriteAsync(WrapForTunnel(answerInner), cancellation.Token).ConfigureAwait(false);

        byte[] createResult = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(createResult, 53, 0x66), "0x66 result reaches the GameServer as C1 35 E1 66 (53 bytes)");
        byte[] createInner = Unwrap(createResult);
        Assert(createInner.Length == 52 && createInner[2] == 0x66, "0x66 result staging frame is 52 bytes");
        Assert(createInner[3] == 1, "result Result@3 taken from A0 [3]");
        Assert(ReadU16(createInner, 4) == AliceNumber, "result Number@4 = A0 [26..27]");
        Assert(ReadName(createInner, 6) == "Alice", "result Name@6");
        Assert(ReadName(createInner, 0x10) == "Bob", "result FriendName@16");
        Assert(ExProtocol.ReadFixedString(createInner.AsSpan(0x1A, 16)) == ChatServerAddress, "result ChatServerAddress@26..40 (filled only when Result=1)");
        Assert(ReadU16(createInner, 0x2A) == 7, "result RoomNumber@42 = A0 [4..5]");
        Assert(ReadU32(createInner, 0x2C) == Ticket, "result Ticket@44 = A0 [32..35]");
        Assert(createInner[0x30] == 0, "result Type@48 = A0 [40]");

        // 6b. The native ChatServer answers BOTH parties (sub_14000B980 sends two 0xA0
        //     frames). The second one carries the friend's view: names swapped, Type=1,
        //     a different room/ticket. Asserting those values proves the rebuild really
        //     reads the answer instead of re-emitting the request (which would be
        //     indistinguishable in the first frame because the values coincide).
        byte[] friendAnswer = new byte[44];
        friendAnswer[0] = 0xC1;
        friendAnswer[1] = 44;
        friendAnswer[2] = 0xA0;
        friendAnswer[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(friendAnswer.AsSpan(4, 2), 9);
        ExProtocol.WriteFixedString(friendAnswer.AsSpan(6, 10), "Bob");
        ExProtocol.WriteFixedString(friendAnswer.AsSpan(16, 10), "Alice");
        BinaryPrimitives.WriteUInt16LittleEndian(friendAnswer.AsSpan(26, 2), BobNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(friendAnswer.AsSpan(28, 2), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(friendAnswer.AsSpan(32, 4), FriendTicket);
        friendAnswer[40] = 1;
        await chatStream.WriteAsync(WrapForTunnel(friendAnswer), cancellation.Token).ConfigureAwait(false);

        byte[] friendResult = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(friendResult, 53, 0x66), "the second 0xA0 answer also rebuilds a C1 35 E1 66");
        byte[] friendInner = Unwrap(friendResult);
        Assert(ReadName(friendInner, 6) == "Bob" && ReadName(friendInner, 0x10) == "Alice", "rebuild takes Name/FriendName from the answer, not the request");
        Assert(ReadU16(friendInner, 4) == BobNumber, "rebuild Number@4 = answer [26..27]");
        Assert(ReadU16(friendInner, 0x2A) == 9, "rebuild RoomNumber@42 = answer [4..5]");
        Assert(ReadU32(friendInner, 0x2C) == FriendTicket, "rebuild Ticket@44 = answer [32..35]");
        Assert(friendInner[0x30] == 1, "rebuild Type@48 = answer [40] (1 = the friend's view)");

        // 6c. Relationship gate: Dave is online but not in Alice's friend table, so the
        //     native answers Result=0 and never touches the ChatServer (取证-B §3.1 step 3).
        await SendTunnelAsync(gsStream, BuildNamePairFrame(0x66, AliceNumber, "Alice", "Dave"), cancellation.Token).ConfigureAwait(false);
        byte[] gated = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(gated, 53, 0x66), "a non-friend 0x66 still answers as C1 35 E1 66");
        byte[] gatedInner = Unwrap(gated);
        Assert(gatedInner[3] == 0, "non-friend 0x66 answers Result@3 = 0");
        Assert(ReadName(gatedInner, 0x10) == "Dave", "non-friend 0x66 carries the requested FriendName");
        Assert(
            ExProtocol.ReadFixedString(gatedInner.AsSpan(0x1A, 15)).Length == 0 && ReadU16(gatedInner, 0x2A) == 0 && ReadU32(gatedInner, 0x2C) == 0,
            "Result != 1 leaves the address / room / ticket fields zero");
        await AssertQuietAsync(chatServer.Client, "the gated 0x66 never reaches the ChatServer", cancellation.Token).ConfigureAwait(false);

        // 6d. This-stack extension (report #29 P0-1): a 0x66 whose inner frame carries two
        //     trailing 16-byte IP cells (self@26, friend@42 - the rewritten GS appends them
        //     so the ChatServer's ControlIPActive=1 admission gate can be fed) must produce
        //     TWO 0x50 authorizations on the ChatServer socket BEFORE the bare A0, on the
        //     same link. The A0 is left unanswered: EXDS keeps no outstanding-A0 state, so
        //     later steps are unaffected.
        byte[] extendedCreate = BuildNamePairFrame(0x66, AliceNumber, "Alice", "Bob");
        Array.Resize(ref extendedCreate, 58);
        extendedCreate[1] = 58;
        ExProtocol.WriteFixedString(extendedCreate.AsSpan(26, 16), "192.0.2.10");
        ExProtocol.WriteFixedString(extendedCreate.AsSpan(42, 16), "192.0.2.20");
        await SendTunnelAsync(gsStream, extendedCreate, cancellation.Token).ConfigureAwait(false);
        byte[] allowSelf = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(allowSelf.Length == 35 && allowSelf[0] == 0xC1 && allowSelf[1] == 0x23 && allowSelf[2] == 0x50,
            "0x50 authorization for the requester is a bare 35-byte C1 23 50");
        Assert(ExProtocol.ReadFixedString(allowSelf.AsSpan(3, 16)) == "192.0.2.10", "0x50 requester IP@3..18");
        Assert(ExProtocol.ReadFixedString(allowSelf.AsSpan(19, 16)) == "EXDS-A0", "0x50 source@19..34 names the create leg");
        byte[] allowFriend = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(allowFriend.Length == 35 && allowFriend[2] == 0x50 &&
               ExProtocol.ReadFixedString(allowFriend.AsSpan(3, 16)) == "192.0.2.20",
            "0x50 authorization for the friend follows, same shape");
        byte[] extendedA0 = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(extendedA0.Length == 32 && extendedA0[2] == 0xA0, "the A0 itself still follows the two 0x50 frames");
        await AssertQuietAsync(gameServer.Client, "extended 0x66 success still sends nothing to the GameServer", cancellation.Token).ConfigureAwait(false);

        // 7. 0x74 invitation: bare 22-byte A1 out, and the 20-byte result frame back to the
        //    requester on every branch (the client's invitation window waits for it).
        byte[] inviteInner = new byte[32];
        inviteInner[0] = 0xC1;
        inviteInner[1] = 32;
        inviteInner[2] = 0x74;
        BinaryPrimitives.WriteUInt16LittleEndian(inviteInner.AsSpan(4, 2), AliceNumber);
        ExProtocol.WriteFixedString(inviteInner.AsSpan(6, 10), "Alice");
        ExProtocol.WriteFixedString(inviteInner.AsSpan(16, 10), "Bob");
        BinaryPrimitives.WriteUInt16LittleEndian(inviteInner.AsSpan(0x1A, 2), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(inviteInner.AsSpan(0x1C, 4), WindowGuid);
        await gsStream.WriteAsync(WrapForTunnel(inviteInner), cancellation.Token).ConfigureAwait(false);

        byte[] a1 = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(a1.Length == 22 && a1[1] == 22 && a1[2] == 0xA1, "ChatServer receives a bare 22-byte A1");
        Assert(ReadU16(a1, 4) == 7, "A1 room@4 = request [26..27]");
        Assert(ReadName(a1, 6) == "Bob", "A1 invited name@6");
        Assert(ReadU16(a1, 16) == BobNumber, "A1 invited user number@16 from the online node");
        Assert(ReadU16(a1, 18) == 0, "A1 invited EXDS connection index@18 (the GS slot the answer routes back to)");
        Assert(a1[20] == 1, "A1 type byte@20 = the native constant 1 (was 0x57, which leaked into the client frame)");

        byte[] inviteResult = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(inviteResult, 21, 0x74), "0x74 result reaches the GameServer as C1 15 E1 74 (21 bytes)");
        byte[] inviteResultInner = Unwrap(inviteResult);
        Assert(inviteResultInner.Length == 20, "0x74 result staging frame is 20 bytes");
        Assert(inviteResultInner[3] == 1, "0x74 Result@3 = 1 (invited member online and not chat-vetoed)");
        Assert(ReadU16(inviteResultInner, 4) == AliceNumber, "0x74 Number@4 = request [4..5]");
        Assert(ReadName(inviteResultInner, 6) == "Alice", "0x74 initiator name@6");
        Assert(ReadU32(inviteResultInner, 16) == WindowGuid, "0x74 WindowGuid@16 echo (the GS keys its client reply on it)");

        // 7b. Same extension on the invite leg: invitedIp cell@32 (16B) → one 0x50
        //     ("EXDS-A1") before the bare A1. The 20-byte 0x74 result still goes back
        //     on every branch.
        byte[] extendedInvite = new byte[48];
        Array.Copy(inviteInner, extendedInvite, 32);
        extendedInvite[1] = 48;
        ExProtocol.WriteFixedString(extendedInvite.AsSpan(32, 16), "192.0.2.20");
        await gsStream.WriteAsync(WrapForTunnel(extendedInvite), cancellation.Token).ConfigureAwait(false);
        byte[] allowInvited = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(allowInvited.Length == 35 && allowInvited[2] == 0x50 &&
               ExProtocol.ReadFixedString(allowInvited.AsSpan(3, 16)) == "192.0.2.20" &&
               ExProtocol.ReadFixedString(allowInvited.AsSpan(19, 16)) == "EXDS-A1",
            "0x50 authorization for the invited member precedes the A1 and names the invite leg");
        byte[] extendedA1 = await ReadFrameAsync(chatStream, cancellation.Token).ConfigureAwait(false);
        Assert(extendedA1.Length == 22 && extendedA1[2] == 0xA1 && ReadName(extendedA1, 6) == "Bob",
            "the A1 itself still follows the 0x50, same 22-byte shape");
        byte[] extendedInviteResult = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(extendedInviteResult, 21, 0x74), "extended 0x74 still answers as C1 15 E1 74");

        // 8. 0x65 friend delete: the 28-byte answer goes out whatever the DB says, then the
        //    0x62 push with state 0xFF to the deleted party (取证-A §2.3 - both frames,
        //    unconditionally, in this order).
        await SendTunnelAsync(gsStream, BuildNamePairFrame(0x65, AliceNumber, "Alice", "Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] deleteResult = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(deleteResult, 29, 0x65), "0x65 answer reaches the GameServer as C1 1D E1 65");
        byte[] deleteInner = Unwrap(deleteResult);
        Assert(ReadU16(deleteInner, 4) == AliceNumber, "0x65 echoes Number@4");
        Assert(deleteInner[6] == 1, "0x65 Result@6 = 1 (WZ_FriendDel column 1)");
        Assert(ReadName(deleteInner, 7) == "Alice" && ReadName(deleteInner, 17) == "Bob", "0x65 Name@7 / FriendName@17");
        Assert(deleteInner[27] == 0xFF, "0x65 answer peer server index@27 = 0xFF");

        byte[] deletePush = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(deletePush, 29, 0x62), "0x62 removal push follows the 0x65 answer");
        byte[] deletePushInner = Unwrap(deletePush);
        Assert(ReadU16(deletePushInner, 4) == BobNumber && ReadName(deletePushInner, 6) == "Bob", "0x62 recipient = the deleted member");
        Assert(ReadName(deletePushInner, 0x10) == "Alice" && deletePushInner[26] == 0xFF, "0x62 changer name@16 + state 0xFF (removed)");

        // 9. Negative path / N1 regression: a C2-wrapped mail frame (0x70) whose rebuilt
        //    inner puts 0x63 in [2] - the low size byte. Dispatching on [2] (the old bug)
        //    ran the friend-add branch and wrote the DB. Now the head comes from the
        //    unwrapper's return value, so the frame lands in the MAIL handler: its name
        //    fields are deliberately empty, WZ_WriteMail must not run, and the 24B answer
        //    carries result 0.
        byte[] mailInner = new byte[99];
        mailInner[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(mailInner.AsSpan(1, 2), (ushort)mailInner.Length);
        mailInner[3] = 0x70;
        Assert(mailInner[2] == 0x63, "fixture really puts the friend-add head value in inner[2] (the N1 trap)");
        ExProtocol.WriteFixedString(mailInner.AsSpan(6, 10), "Mallory");
        ExProtocol.WriteFixedString(mailInner.AsSpan(16, 10), "Bob");
        await gsStream.WriteAsync(WrapForTunnel(mailInner), cancellation.Token).ConfigureAwait(false);
        byte[] trapAnswer = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(trapAnswer, 25, 0x70), "the trapped C2 frame answers as C1 19 E1 70 - the mail branch, not friend-add");
        byte[] trapInner = Unwrap(trapAnswer);
        Assert(trapInner.Length == 24 && trapInner[16] == 0, "mail answer result@16 = 0 (empty name/to fields never reach WZ_WriteMail)");
        await AssertQuietAsync(chatServer.Client, "C2 mail frame sends nothing to the ChatServer", cancellation.Token).ConfigureAwait(false);
        Assert(repository.WaitFriendAddCalls == waitFriendAddsBefore + 1, "C2 mail frame did not run WZ_WaitFriendAdd");
        Assert(repository.WriteMailCalls == 1, "exactly one WZ_WriteMail ran - and it was the real 0x70 below, not the trap");

        // 9b. Duplicate add: the "already in my list" pre-check answers Result=4 and does
        //     not touch WZ_WaitFriendAdd at all.
        await SendTunnelAsync(gsStream, BuildNamePairFrame(0x63, AliceNumber, "Alice", "Carl"), cancellation.Token).ConfigureAwait(false);
        byte[] duplicate = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(duplicate, 29, 0x63), "the duplicate add still answers exactly one C1 1D E1 63");
        byte[] duplicateInner = Unwrap(duplicate);
        Assert(duplicateInner[6] == 4, "Result@6 = 4 (already a friend)");
        Assert(duplicateInner[27] == 0xFF, "the Result=4 exit carries [27] = 0xFF too");
        Assert(repository.WaitFriendAddCalls == waitFriendAddsBefore + 1, "the duplicate add did not run WZ_WaitFriendAdd again");

        // 9c. Mail chain, real GameServer frame layouts (sub_14020D130). Alice writes to
        //     Bob (online): the 24B answer comes back first, then the 92B arrival push
        //     with bRead = 2 and the request's Subject block.
        const string mailSubject = "quarterly report";
        const string mailBody = "see attachment";
        byte[] sendInner = BuildMailSendInner(AliceNumber, "Alice", "Bob", mailSubject, mailBody);
        await SendTunnelAsync(gsStream, sendInner, cancellation.Token).ConfigureAwait(false);

        byte[] sendAnswerWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(sendAnswerWire, 25, 0x70), "mail send answers as C1 19 E1 70 (24B inner)");
        byte[] sendAnswer = Unwrap(sendAnswerWire);
        Assert(ReadU16(sendAnswer, 4) == AliceNumber && ReadName(sendAnswer, 6) == "Alice", "mail answer Number@4 / Name@6");
        Assert(sendAnswer[16] == 1, "mail answer Result@16 = 1 (MemoIndex verdict)");
        Assert(ReadU32(sendAnswer, 20) == MailEcho, "mail answer echoes the request's u32@8 at [20..23]");
        Assert(repository.WriteMailCalls == 2 && repository.LastWriteFrom == "Alice" && repository.LastWriteTo == "Bob", "WZ_WriteMail ran with the frame's Name@12 / ToName@22");

        byte[] arrivalWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(arrivalWire, 93, 0x71), "the online recipient gets the arrival push as C2 00 5C E1 71");
        byte[] arrival = Unwrap(arrivalWire);
        Assert(
            ReadU16(arrival, 4) == BobNumber && ReadU16(arrival, 6) == WrittenMemoIndex &&
            ReadName(arrival, 8) == "Alice" && ReadName(arrival, 0x12) == "Bob",
            "arrival push Number@4 (recipient) / MemoIndex@6 / FriendName@8 (sender) / recipient@18");
        Assert(ExProtocol.ReadFixedString(arrival.AsSpan(58, 16)).StartsWith(mailSubject[..14], StringComparison.Ordinal), "arrival push carries the request's Subject block@58");
        Assert(arrival[90] == 2, "arrival push bRead@90 = 2 (just arrived)");
        await AssertQuietAsync(gameServer.Client, "the mail-send chain stops after answer + arrival push", cancellation.Token).ConfigureAwait(false);

        // 9d. 0x71 mail list from Bob: every row (no bRead filter) in table order.
        await SendTunnelAsync(gsStream, BuildMailListInner(BobNumber, "Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] listOne = Unwrap(await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false));
        Assert(listOne.Length == 92 && listOne[3] == 0x71 && ReadU16(listOne, 4) == BobNumber, "mail list push 1/2 echoes the requester number");
        Assert(ReadU16(listOne, 6) == MailMemoIndex && ReadName(listOne, 8) == "Alice" && listOne[90] == 0, "row 77 first, still unread");
        byte[] listTwo = Unwrap(await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false));
        Assert(ReadU16(listTwo, 6) == WrittenMemoIndex && listTwo[90] == 2, "row 12 (just written) second with bRead 2");

        // 9e. 0x72 mail read of memo 77: 42 + body-length answer, Photo/Dir/Act from the row,
        //     and the bRead write-back fires exactly once.
        await SendTunnelAsync(gsStream, BuildMailIndexInner(0x72, BobNumber, "Bob", MailMemoIndex), cancellation.Token).ConfigureAwait(false);
        byte[] readWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(readWire, 42 + mailBody.Length + 1, 0x72), "mail read answers as C2 .. E1 72 with 42 + body bytes");
        byte[] readAnswer = Unwrap(readWire);
        Assert(ReadU16(readAnswer, 4) == BobNumber && ReadName(readAnswer, 6) == "Bob", "mail read Number@4 / Name@6");
        Assert(ReadU16(readAnswer, 16) == MailMemoIndex && ReadU16(readAnswer, 18) == mailBody.Length, "mail read MemoIndex@16 / body length@18");
        Assert(readAnswer[40] == 1 && readAnswer[41] == 2, "mail read Dir@40 / Act@41 from the row");
        Assert(ExProtocol.ReadFixedString(readAnswer.AsSpan(42, mailBody.Length)) == mailBody, "mail read body@42");
        Assert(repository.MarkMailReadCalls == 1, "the unread row got its bRead = 1 write-back");

        // 9f. 0x73 mail erase of memo 77: 18B answer, result 1, index and number echoed.
        await SendTunnelAsync(gsStream, BuildMailIndexInner(0x73, BobNumber, "Bob", MailMemoIndex), cancellation.Token).ConfigureAwait(false);
        byte[] eraseWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(eraseWire, 19, 0x73), "mail erase answers as C1 13 E1 73 (18B inner)");
        byte[] eraseAnswer = Unwrap(eraseWire);
        Assert(eraseAnswer[3] == 1, "mail erase Result@3 = 1");
        Assert(ReadU16(eraseAnswer, 4) == MailMemoIndex && ReadU16(eraseAnswer, 6) == BobNumber && ReadName(eraseAnswer, 8) == "Bob", "mail erase MemoIndex@4 / Number@6 / Name@8");
        await AssertQuietAsync(gameServer.Client, "the erase chain is answer-only", cancellation.Token).ConfigureAwait(false);

        // 9g. Disconnect fan-out (P0-7, sub_140023C70 -> sub_140002730 -> sub_1400084D0):
        //     Eve registers on a SECOND GameServer connection, connects with Alice as her
        //     only friend (roster entry 0xFF - Alice does not list Eve - but the routing
        //     fields still get refreshed), her state fans out to Alice, and closing the
        //     socket pushes the 0x62 state-0xFF removal to Alice's slot on server one.
        using var gameServer2 = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await gameServer2.ConnectAsync(IPAddress.Loopback, host.BoundPort, cancellation.Token).ConfigureAwait(false);
        NetworkStream gs2Stream = gameServer2.GetStream();
        await gs2Stream.WriteAsync(BuildRegistration(3, 55902, "GameServer2", GameServer2Code), cancellation.Token).ConfigureAwait(false);
        byte[] gs2Ack = await ReadFrameAsync(gs2Stream, cancellation.Token).ConfigureAwait(false);
        Assert(gs2Ack is [0xC1, 0x04, 0x00, 0x01], "GameServer2 registration ack C1 04 00 01");

        await SendTunnelAsync(gs2Stream, BuildMemberFrame(EveNumber, "Eve"), cancellation.Token).ConfigureAwait(false);
        byte[] eveRosterWire = await ReadFrameAsync(gs2Stream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC2Tunnel(eveRosterWire, 32, 0x60), "Eve gets her roster on her own server's connection");
        byte[] eveRoster = Unwrap(eveRosterWire);
        Assert(ReadName(eveRoster, 20) == "Alice" && eveRoster[30] == 0xFF, "Eve's roster shows Alice as 0xFF - Alice's table does not list Eve");

        byte[] eveStatePush = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(eveStatePush, 29, 0x62), "Eve going online pushes her state to Alice on server one");
        byte[] eveStateInner = Unwrap(eveStatePush);
        Assert(ReadU16(eveStateInner, 4) == AliceNumber && ReadName(eveStateInner, 0x10) == "Eve" && eveStateInner[26] == (byte)GameServer2Code, "Eve's 0x62 carries her own server's state byte");

        gameServer2.Close();
        byte[] eveRemoval = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(eveRemoval, 29, 0x62), "closing server two's socket pushes the 0x62 removal (sub_1400084D0)");
        byte[] eveRemovalInner = Unwrap(eveRemoval);
        Assert(
            ReadU16(eveRemovalInner, 4) == AliceNumber && ReadName(eveRemovalInner, 6) == "Alice" &&
            ReadName(eveRemovalInner, 0x10) == "Eve" && eveRemovalInner[26] == 0xFF,
            "the removal push carries the friend as recipient, the gone member as changer and state 0xFF");


        // 9h. Outer families (2026-10-25 batch): 0x70 record registration, the 0x71 double gate,
        //     0xBF MuHelperPlus, 0x17 handover, 0xA4/0x00 + 0x15 + 0x04 and two 0x7C branches.
        //     These heads are BARE (no 0xE1), so every frame below is read and asserted unwrapped.
        await gsStream.WriteAsync(BuildNameRegistration(AliceNumber, "acct01", 0x0123_4567_89AB_CDEFul, "Alice"), cancellation.Token).ConfigureAwait(false);
        await AssertQuietAsync(gameServer.Client, "0x70 registers a name record without answering (sub_140004930)", cancellation.Token).ConfigureAwait(false);

        // A second 0x70 for the same name must NOT refresh the record (4930:11 returns on a hit).
        await gsStream.WriteAsync(BuildNameRegistration(0x7777, "other", 0ul, "Alice"), cancellation.Token).ConfigureAwait(false);
        await AssertQuietAsync(gameServer.Client, "the second 0x70 for a known name is a no-op", cancellation.Token).ConfigureAwait(false);

        // 0x71 with the wrong serial fails the gate: nothing at all leaves (FC0:142-143).
        await gsStream.WriteAsync(BuildPlayerOffline(0x7777, "Alice", 0u), cancellation.Token).ConfigureAwait(false);
        await AssertQuietAsync(gameServer.Client, "0x71 with a mismatching serial fails the native double gate", cancellation.Token).ConfigureAwait(false);

        // 0x71 with the right serial runs the cleanup: the record is erased, Alice's node is
        // unlinked and the 0x62 removal reaches Bob, her only online friend.
        int waitListDeletesBefore = repository.DeleteWaitPartyMatchingCalls;
        await gsStream.WriteAsync(BuildPlayerOffline(AliceNumber, "Alice", 0u), cancellation.Token).ConfigureAwait(false);
        byte[] offlinePushWire = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(IsC1Tunnel(offlinePushWire, 29, 0x62), "0x71 step 2 fans the removal out as C1 1D E1 62 (sub_1400084D0)");
        byte[] offlinePush = Unwrap(offlinePushWire);
        // Alice's table lost Bob in the 0x65 delete above, so Carl is her only remaining friend
        // with a real marker - exactly the three-part gate sub_1400084D0 applies.
        Assert(
            ReadU16(offlinePush, 4) == CarlNumber && ReadName(offlinePush, 6) == "Carl" &&
            ReadName(offlinePush, 0x10) == "Alice" && offlinePush[26] == 0xFF,
            "the 0x71 removal push carries Carl as recipient, Alice as changer, state 0xFF");
        await AssertQuietAsync(gameServer.Client, "the 0x71 chain ends after the friend push (no answer frame)", cancellation.Token).ConfigureAwait(false);
        Assert(
            repository.DeleteWaitPartyMatchingCalls == waitListDeletesBefore + 1,
            "0x71 step 4 ran EXEC WZ_DeleteWaitPartyMatchingList");

        // 0xBF/00 for Bob: the user node exists and he is in no party, so the verdict is 1.
        await gsStream.WriteAsync(BuildMuHelperRegister(0x0A0B_0C0D, "Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] helperRegister = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(helperRegister.Length == 12 && helperRegister[2] == 0xBF && helperRegister[3] == 0x00, "0xBF/00 answers 12 bytes bare");
        Assert(ReadU32(helperRegister, 4) == 0x0A0B_0C0D, "0xBF/00 echoes u32@4");
        Assert(helperRegister[8] == 1, "0xBF/00 verdict 1 - user exists, in no party");

        // 0x17/01 with no party behind the name answers the 14-byte verdict 0 frame.
        await gsStream.WriteAsync(BuildPartyHandover(0x0102, "Bob", 0, 1), cancellation.Token).ConfigureAwait(false);
        byte[] handover = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(handover.Length == 14 && handover[2] == 0x17 && handover[3] == 0x01, "0x17/01 answers 14 bytes bare");
        Assert(handover[4] == 0, "0x17/01 verdict 0 when the leader has no party");
        Assert(ReadU16(handover, 6) == 0x0102, "0x17/01 echoes the serial at [6..7]");

        // 0xA4/00 create for Bob: the 216-byte member snapshot goes out first, then the 12-byte
        // answer with ret 0 (sub_140011FD0). Both are bare.
        // EX-A08: the native gate (11FD0:69-98) probes WZ_GetPartyMatchingWaitList with the
        // MEMBER name before it creates anything, so the fixture's blanket recruit row has to be
        // off for this vector - Bob holds no wait row, which is exactly what lets the create pass.
        repository.NoPartyWaitRow = true;
        int partyListInsertsBefore = repository.ExecuteCalls;
        await gsStream.WriteAsync(BuildPartyCreate("Bob", "Recruit"), cancellation.Token).ConfigureAwait(false);
        byte[] snapshot = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(snapshot.Length == 216 && snapshot[3] == 0xA4 && snapshot[4] == 0x11, "0xA4/00 broadcasts the 216B C2 00 D8 A4 11 snapshot");
        Assert(ExProtocol.ReadFixedString(snapshot.AsSpan(12, 11)) == "Bob", "the snapshot names Bob as leader");
        Assert(ReadU32(snapshot, 8) == 1, "the snapshot reports one connected member");
        byte[] createAnswer = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(createAnswer.Length == 12 && createAnswer[2] == 0xA4 && createAnswer[3] == 0x00, "0xA4/00 answers 12 bytes bare");
        Assert(BitConverter.ToInt32(createAnswer, 8) == 0, "0xA4/00 ret 0 - party created");
        Assert(repository.ExecuteCalls > partyListInsertsBefore, "0xA4/00 ran the PartyRenewaInfo insert");
        repository.NoPartyWaitRow = false;

        // 0xA4/15 recruit info: the wait list entry created above satisfies the query, and the
        // native's success value on this sub is 1, not 0.
        await gsStream.WriteAsync(BuildPartyRecruit("Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] recruit = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(recruit.Length == 68 && recruit[2] == 0xA4 && recruit[3] == 0x15, "0xA4/15 answers 68 bytes bare");
        Assert(BitConverter.ToInt32(recruit, 8) == 1, "0xA4/15 ret 1 when the recruit row exists");

        // 0xA4/04 leader member list: 220 bytes with Bob in slot 0.
        await gsStream.WriteAsync(BuildPartyMemberList("Bob"), cancellation.Token).ConfigureAwait(false);
        byte[] memberList = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(memberList.Length == 220 && memberList[3] == 0xA4 && memberList[4] == 0x04, "0xA4/04 answers 220 bytes bare");
        Assert(ExProtocol.ReadFixedString(memberList.AsSpan(20, 11)) == "Applicant", "0xA4/04 slot 0 carries the SQL applicant");

        // 0x7C/02 branch 0 on a name with no cache node reports 17 in the 40-byte answer.
        await gsStream.WriteAsync(BuildShopProfile("acct01", "Bob", "Sell Item", 0, 0), cancellation.Token).ConfigureAwait(false);
        byte[] profileAnswer = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(profileAnswer.Length == 40 && profileAnswer[3] == 0x7C && profileAnswer[4] == 0x02, "0x7C/02 answers 40 bytes bare");
        Assert(profileAnswer[38] == 17, "0x7C/02 verdict 17 (cache miss) at [38], not at [4]");

        // 0x7C/00 register: no PersonalShopRenewalList row yet, so the fixture records an INSERT
        // and the 216-byte answer comes back with verdict 0.
        await gsStream.WriteAsync(BuildShopRegister("acct01", "Bob", 9001, 9101), cancellation.Token).ConfigureAwait(false);
        byte[] registerAnswer = await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        Assert(registerAnswer.Length == 216 && registerAnswer[3] == 0x7C && registerAnswer[4] == 0x00, "0x7C/00 answers 216 bytes bare");
        Assert(registerAnswer[26] == 0, "0x7C/00 verdict 0 - inserted");
        Assert(repository.InsertShopRowCalls == 1, "0x7C/00 inserted the shop row");


        // 10. N5 guard (must stay last - the native tears the connection down): the shared
        //     decoder throws InvalidDataException and does NOT consume the offending bytes.
        //     sub_140024430 does `if (!sub_1400237F0(...)) goto LABEL_22` and LABEL_22 is
        //     sub_140023C70 = closesocket(), so the native reaction to a bad length is to
        //     DROP the connection after logging "[SocketManager] Protocol size error".
        //     Catching inside the TryRead loop instead would spin on the same bytes forever.
        await gsStream.WriteAsync(new byte[] { 0xC1, 0x02, 0x00 }, cancellation.Token).ConfigureAwait(false);
        bool connectionEnded = false;
        try
        {
            await ReadFrameAsync(gsStream, cancellation.Token).ConfigureAwait(false);
        }
        catch (EndOfStreamException)
        {
            connectionEnded = true;
        }

        Assert(connectionEnded, "a bad frame length ends the connection, matching the native closesocket() path");

        gameServer.Close();
        chatServer.Close();
        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        string logText = ReadLog(logDirectory);
        Assert(logText.Contains("[UserManager] ConnectMember : [Name:Alice]", StringComparison.Ordinal), "0x60 registered Alice in the online table");
        Assert(
            logText.Contains("mail save Result: 0 memoindex:-4", StringComparison.Ordinal),
            "the trapped C2 mail frame took the mail branch and its empty names failed the write gate");
        Assert(
            logText.Contains("[UserManager] DisconnectMember : [Name:Eve]", StringComparison.Ordinal),
            "tearing down server two removed Eve from the online table");
        Assert(
            logText.Contains("[SocketManager] Protocol size error conn=0", StringComparison.Ordinal),
            "the malformed length was reported with the native Protocol size error line");

        VerifyAllowListFormat(logDirectory);

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: single-listener topology with the ChatServer dialing in (registration type " +
            "0xFFFD + ack), 0x60 ConnectMember answering the C2 roster (sub_140008140: count/MemoTotal/server byte, " +
            "per-entry states incl. the 'peer does not list me' 0xFF) + its 0x62 fan-out + the 92B T_FriendMail push " +
            "(sub_140005480), 0x63 add -> 0x61 + 0x62 + C1 1D E1 63, duplicate add -> Result=4, " +
            "0x64 accept -> 0x62 + C1 1D E1 64 while refuse sends nothing, 0x66 create -> bare 32B A0 with " +
            "connection-index routing and no early GS frame, non-friend 0x66 -> Result=0 with the ChatServer untouched, " +
            "both 0xA0 answers reassembled into C1 35 E1 66 (53B, names/room/ticket/type taken from the answer), " +
            "0x74 invite -> bare 22B A1 + C1 15 E1 74 with no inviter gate, 0x65 delete -> C1 1D E1 65 + 0x62 removal " +
            "push, the C2 mail trap answering from the mail branch without touching WZ_WaitFriendAdd, the full mail " +
            "chain (D130-shaped 0x70 send -> 24B answer + bRead=2 arrival push, 0x71 list -> every row, 0x72 read -> " +
            "42+body frame + bRead write-back, 0x73 erase -> 18B answer), the outer families " +
            "(0x70 name registration with the second-call no-op, the 0x71 serial+ServerCode double gate " +
            "answering nothing when it fails and running the four-step cleanup + WZ_DeleteWaitPartyMatchingList " +
            "when it passes, 0xBF/00 -> 12B verdict 1, 0x17/01 -> 14B verdict 0 without a party, 0xA4/00 create -> " +
            "216B snapshot + 12B ret 0, 0xA4/15 recruit info -> 68B ret 1, 0xA4/04 member list -> 220B, 0x7C/02 " +
            "cache miss -> 40B verdict 17 at [38], 0x7C/00 register -> INSERT + 216B verdict 0 at [26]), a second " +
            "server's socket teardown pushing the 0x62 0xFF removal to the surviving friend (sub_1400084D0), a " +
            "rejected frame closing the connection like the native closesocket() path, and the three-line original " +
            "AllowableIpList.txt format parsed.");
    }

    /// <summary>
    /// 取证-E N4: the shipped original file is "0 / \"127.0.0.1\" / end" and VM_READY's
    /// START script copies it next to the server. Parsing it as bare IPs used to fill the
    /// list with "0" and "end", which flipped the default UseControlIP=true gate into
    /// rejecting every GameServer and the ChatServer.
    /// </summary>
    private static void VerifyAllowListFormat(string directory)
    {
        string path = Path.Combine(directory, "AllowableIpList.txt");
        File.WriteAllText(path, "0\r\n\"127.0.0.1\"\r\n\"10.0.0.9\"\r\nend\r\n");
        IpAllowList original = IpAllowList.Load(path);
        Assert(original.Count == 2, "three-line original format keeps only the quoted addresses");
        Assert(original.IsAllowed("127.0.0.1"), "127.0.0.1 allowed");
        Assert(original.IsAllowed("10.0.0.9"), "second quoted address allowed");
        Assert(!original.IsAllowed("10.0.0.1"), "unlisted address rejected once the list is non-empty");

        string emptyPath = Path.Combine(directory, "AllowableEmpty.txt");
        File.WriteAllText(emptyPath, "0\r\nend\r\n");
        Assert(IpAllowList.Load(emptyPath).IsAllowed("8.8.8.8"), "empty list still allows everything (取证-D: the gate is inactive by default)");

        string plainPath = Path.Combine(directory, "AllowablePlain.txt");
        File.WriteAllText(plainPath, "; comment\r\n192.168.0.7\r\n\r\n");
        Assert(IpAllowList.Load(plainPath).IsAllowed("192.168.0.7"), "bare IP-per-line format still supported");
    }

    private static string ReadLog(string baseDirectory)
    {
        string path = Path.Combine(baseDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static byte[] BuildRegistration(byte id, ushort port, string name, ushort serverCode)
    {
        byte[] packet = new byte[0x3A];
        packet[0] = 0xC1;
        packet[1] = 0x3A;
        packet[2] = 0x00;
        packet[3] = id;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), port);
        ExProtocol.WriteFixedString(packet.AsSpan(6, ExProtocol.ServerNameLength), name);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x38, 2), serverCode);
        return packet;
    }

    /// <summary>0x60 ConnectMember: 18-byte inner (FriendProtocol.BuildFriendList) = Number@4, Name@6, flag@16.</summary>
    private static byte[] BuildMemberFrame(ushort number, string name)
    {
        byte[] inner = new byte[18];
        inner[0] = 0xC1;
        inner[1] = 18;
        inner[2] = 0x60;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), number);
        ExProtocol.WriteFixedString(inner.AsSpan(6, 10), name);
        inner[16] = 1;
        return inner;
    }

    /// <summary>
    /// 0x63 / 0x65 / 0x66 request: 26-byte inner = Number@4, Name@6(10B), FriendName@16(10B).
    /// ★ The real GameServer sends exactly 26 bytes here - the old 30-byte fixture only
    /// existed in this bench (取证-E §五-2).
    /// </summary>
    private static byte[] BuildNamePairFrame(byte head, ushort number, string name, string friendName)
    {
        byte[] inner = new byte[26];
        inner[0] = 0xC1;
        inner[1] = 26;
        inner[2] = head;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), number);
        ExProtocol.WriteFixedString(inner.AsSpan(6, 10), name);
        ExProtocol.WriteFixedString(inner.AsSpan(0x10, 10), friendName);
        return inner;
    }

    /// <summary>0x64 wait-add answer: 26-byte inner = Accept@3, Number@4, Name@6(10B), FriendName@16(10B).</summary>
    private static byte[] BuildWaitAddAnswerFrame(byte accept, ushort number, string name, string friendName)
    {
        byte[] inner = BuildNamePairFrame(0x64, number, name, friendName);
        inner[3] = accept;
        return inner;
    }

    /// <summary>
    /// 0x70 mail send in the REAL GameServer layout (sub_14020D130): C2, BE total
    /// (88 + body), session u16@4, echo u32@8, Name@12, ToName@22, Subject@32(32B),
    /// flags@64/65, body length@66, Photo@68(20B), body@88.
    /// </summary>
    private static byte[] BuildMailSendInner(ushort slot, string from, string to, string subject, string body)
    {
        byte[] inner = new byte[88 + body.Length];
        inner[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(1, 2), (ushort)inner.Length);
        inner[3] = 0x70;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        BinaryPrimitives.WriteUInt32LittleEndian(inner.AsSpan(8, 4), MailEcho);
        ExProtocol.WriteFixedString(inner.AsSpan(12, 10), from);
        ExProtocol.WriteFixedString(inner.AsSpan(22, 10), to);
        Encoding.ASCII.GetBytes(subject).AsSpan(0, Math.Min(subject.Length, 32)).CopyTo(inner.AsSpan(32));
        inner[64] = 1;
        inner[65] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(66, 2), (ushort)body.Length);
        for (int i = 0; i < 20; i++)
        {
            inner[68 + i] = (byte)(i + 1);
        }

        Encoding.ASCII.GetBytes(body).CopyTo(inner.AsSpan(88));
        return inner;
    }

    /// <summary>0x71 mail list request: C1 10 71, Number@4, Name@6.</summary>
    private static byte[] BuildMailListInner(ushort slot, string name)
    {
        byte[] inner = new byte[16];
        inner[0] = 0xC1;
        inner[1] = 16;
        inner[2] = 0x71;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        ExProtocol.WriteFixedString(inner.AsSpan(6, 10), name);
        return inner;
    }

    /// <summary>0x72 read / 0x73 erase request: C1 12 &lt;head&gt;, Number@4, MemoIndex@6, Name@8.</summary>
    private static byte[] BuildMailIndexInner(byte head, ushort slot, string name, ushort memoIndex)
    {
        byte[] inner = new byte[18];
        inner[0] = 0xC1;
        inner[1] = 18;
        inner[2] = head;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(6, 2), memoIndex);
        ExProtocol.WriteFixedString(inner.AsSpan(8, 10), name);
        return inner;
    }

    private static async Task SendTunnelAsync(NetworkStream stream, byte[] inner, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(WrapForTunnel(inner), cancellationToken).ConfigureAwait(false);
    }

    // ---- outer-family fixtures (BARE frames: these heads never ride the 0xE1 tunnel) ----

    /// <summary>Outer 0x70: Name@32, Account@6, Number@4, Token@24.</summary>
    private static byte[] BuildNameRegistration(ushort number, string account, ulong token, string name)
    {
        byte[] frame = new byte[64];
        frame[0] = 0xC1;
        frame[1] = 64;
        frame[2] = 0x70;
        frame[3] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), number);
        ExProtocol.WriteFixedString(frame.AsSpan(6, 11), account);
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(24, 8), token);
        ExProtocol.WriteFixedString(frame.AsSpan(32, 11), name);
        return frame;
    }

    /// <summary>Outer 0x71: serial@4, Name@17, shop token@24.</summary>
    private static byte[] BuildPlayerOffline(ushort serial, string name, uint shopToken)
    {
        byte[] frame = new byte[40];
        frame[0] = 0xC1;
        frame[1] = 40;
        frame[2] = 0x71;
        frame[3] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), serial);
        ExProtocol.WriteFixedString(frame.AsSpan(17, 10), name);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(24, 4), shopToken);
        return frame;
    }

    /// <summary>Outer 0xBF/00: echo@4, always-zero u16@16/17, name@19.</summary>
    private static byte[] BuildMuHelperRegister(uint echo, string name)
    {
        byte[] frame = new byte[36];
        frame[0] = 0xC1;
        frame[1] = 36;
        frame[2] = 0xBF;
        frame[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), echo);
        ExProtocol.WriteFixedString(frame.AsSpan(19, 10), name);
        return frame;
    }

    /// <summary>Outer 0x17/01: echo@4, name@6, own slot@17, target slot@18.</summary>
    private static byte[] BuildPartyHandover(ushort echo, string name, byte fromSlot, byte toSlot)
    {
        byte[] frame = new byte[24];
        frame[0] = 0xC1;
        frame[1] = 24;
        frame[2] = 0x17;
        frame[3] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), echo);
        ExProtocol.WriteFixedString(frame.AsSpan(6, 10), name);
        frame[17] = fromSlot;
        frame[18] = toSlot;
        return frame;
    }

    /// <summary>Outer 0xA4/00: name@8 (8 bytes), u16@16, Title@19, u32@60.</summary>
    private static byte[] BuildPartyCreate(string name, string title)
    {
        byte[] frame = new byte[64];
        frame[0] = 0xC1;
        frame[1] = 64;
        frame[2] = 0xA4;
        frame[3] = 0x00;
        ExProtocol.WriteFixedString(frame.AsSpan(8, 8), name);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(16, 2), 1);
        ExProtocol.WriteFixedString(frame.AsSpan(19, 41), title);
        return frame;
    }

    /// <summary>Outer 0xA4/15: leader name@4.</summary>
    private static byte[] BuildPartyRecruit(string name)
    {
        byte[] frame = new byte[24];
        frame[0] = 0xC1;
        frame[1] = 24;
        frame[2] = 0xA4;
        frame[3] = 0x15;
        ExProtocol.WriteFixedString(frame.AsSpan(4, 11), name);
        return frame;
    }

    /// <summary>Outer 0xA4/04: leader name@8.</summary>
    private static byte[] BuildPartyMemberList(string name)
    {
        byte[] frame = new byte[32];
        frame[0] = 0xC1;
        frame[1] = 32;
        frame[2] = 0xA4;
        frame[3] = 0x04;
        ExProtocol.WriteFixedString(frame.AsSpan(8, 11), name);
        return frame;
    }

    /// <summary>Outer 0x7C/02: account@5, name@32, u32@44, ShopName@48, branch@93, SellType@94.</summary>
    private static byte[] BuildShopProfile(string account, string name, string shopName, byte branch, byte sellType)
    {
        byte[] frame = new byte[96];
        frame[0] = 0xC1;
        frame[1] = 96;
        frame[2] = 0x7C;
        frame[3] = 0x02;
        ExProtocol.WriteFixedString(frame.AsSpan(5, 11), account);
        ExProtocol.WriteFixedString(frame.AsSpan(32, 11), name);
        ExProtocol.WriteFixedString(frame.AsSpan(48, 45), shopName);
        frame[93] = branch;
        frame[94] = sellType;
        return frame;
    }

    /// <summary>
    /// Outer 0x7C/00: account@5, name@16, AccountIndex@32, CharacterIndex@40, record@76.
    /// 260 bytes exceeds a C1 frame's single size byte, so the native shape is C2 - which is
    /// also why the handler reads the sub code at [4] and the account at [5].
    /// </summary>
    private static byte[] BuildShopRegister(string account, string name, long accountIndex, long characterIndex)
    {
        byte[] frame = new byte[260];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), 260);
        frame[3] = 0x7C;
        frame[4] = 0x00;
        ExProtocol.WriteFixedString(frame.AsSpan(5, 11), account);
        ExProtocol.WriteFixedString(frame.AsSpan(16, 11), name);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(32, 8), accountIndex);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(40, 8), characterIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(48, 2), 1);
        return frame;
    }

    /// <summary>
    /// Local copy of the GameServer-side tunnel wrapper (sub_14020B700 == the native
    /// sub_140005BF0). Deliberately NOT ExProtocol.WrapForGameServer: the bench must not
    /// build its fixtures with the frame layer it is checking.
    /// </summary>
    private static byte[] WrapForTunnel(ReadOnlySpan<byte> inner)
    {
        int wireLength = inner.Length + 1;
        byte[] wire = new byte[wireLength];
        if (inner[0] == 0xC2)
        {
            wire[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(wire.AsSpan(1, 2), (ushort)wireLength);
            wire[3] = 0xE1;
            wire[4] = inner[3];
            inner[4..].CopyTo(wire.AsSpan(5));
            return wire;
        }

        wire[0] = 0xC1;
        wire[1] = (byte)wireLength;
        wire[2] = 0xE1;
        wire[3] = inner[2];
        inner[3..].CopyTo(wire.AsSpan(4));
        return wire;
    }

    /// <summary>Inverse of WrapForTunnel for assertions (the host parses in inner space).</summary>
    private static byte[] Unwrap(byte[] wire)
    {
        if (wire[0] == 0xC2)
        {
            byte[] inner = new byte[wire.Length - 1];
            inner[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(1, 2), (ushort)inner.Length);
            inner[3] = wire[4];
            wire[5..].CopyTo(inner.AsSpan(4));
            return inner;
        }

        byte[] shortInner = new byte[wire.Length - 1];
        shortInner[0] = 0xC1;
        shortInner[1] = (byte)shortInner.Length;
        shortInner[2] = wire[3];
        wire[4..].CopyTo(shortInner.AsSpan(3));
        return shortInner;
    }

    private static string ReadName(ReadOnlySpan<byte> frame, int offset) =>
        ExProtocol.ReadFixedString(frame.Slice(offset, 10));

    private static ushort ReadU16(ReadOnlySpan<byte> frame, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(offset, 2));

    private static uint ReadU32(ReadOnlySpan<byte> frame, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(offset, 4));

    /// <summary>
    /// C1 wire shape of a friend-family frame: [C1][len][E1][inner head], total len bytes.
    /// (A list pattern cannot be used here - it also pins the array length to 4.)
    /// </summary>
    private static bool IsC1Tunnel(byte[] wire, int length, byte innerHead) =>
        wire.Length == length && wire[0] == 0xC1 && wire[1] == length && wire[2] == 0xE1 && wire[3] == innerHead;

    /// <summary>C2 wire shape of a friend-family frame: [C2][len BE][E1][inner head], total len bytes.</summary>
    private static bool IsC2Tunnel(byte[] wire, int length, byte innerHead) =>
        wire.Length == length && wire[0] == 0xC2 &&
        BinaryPrimitives.ReadUInt16BigEndian(wire.AsSpan(1, 2)) == length &&
        wire[3] == 0xE1 && wire[4] == innerHead;

    /// <summary>
    /// The assertion for the branches where the native server stays silent: nothing may be
    /// pending on the socket after the round trip that produced the previous frame. Done
    /// with Socket.Available instead of a timed read - cancelling a live NetworkStream read
    /// can abort the socket and would corrupt the rest of the run.
    /// </summary>
    private static async Task AssertQuietAsync(Socket socket, string what, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(400), cancellationToken).ConfigureAwait(false);
        Assert(socket.Available == 0, what);
    }

    private static async Task<byte[]> ReadFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        // C1/C3 frames carry [hdr][size][head] = a 3-byte prefix; C2/C4 carry
        // a 4-byte prefix (see roadmap 15.3 pitfall #1).
        byte[] prefix = new byte[3];
        await ReadExactlyAsync(stream, prefix, cancellationToken).ConfigureAwait(false);
        int size = prefix[0] switch
        {
            0xC1 or 0xC3 => prefix[1],
            0xC2 or 0xC4 => (prefix[1] << 8) | prefix[2],
            _ => throw new InvalidDataException($"Unexpected frame header 0x{prefix[0]:X2}."),
        };

        byte[] packet = new byte[size];
        prefix.AsSpan(0, 3).CopyTo(packet);
        await ReadExactlyAsync(stream, packet.AsMemory(3), cancellationToken).ConfigureAwait(false);
        return packet;
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> target, CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < target.Length)
        {
            int read = await stream.ReadAsync(target[offset..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException();
            }

            offset += read;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Integration test failed: " + message);
        }
        RegressionChecks.Passed();
    }

    /// <summary>
    /// Test-only repository (NOT OfflineExDataRepository): the friend gate of 0x66 and the
    /// result-column mapping of 0x63/0x65 need real verdicts. Column values are the ones
    /// the native stored procedures return on success - WZ_WaitFriendAdd uses {0,8}, not 1.
    /// WZ_WaitFriendAdd/WZ_WaitFriendDel maintain a pending-set so the 0x61 notify only
    /// appears once a request exists (mirroring T_WaitFriend rows).
    /// </summary>
    private sealed class TestRepository : IExDataRepository
    {
        public int WaitFriendAddCalls;
        public int WaitFriendDelCalls;
        public int WriteMailCalls;
        public int MarkMailReadCalls;
        public string? LastWriteFrom;
        public string? LastWriteTo;
        public bool FailMailRead;
        public int JewelWrites;
        public int WingWrites;
        public bool FailJewelWrite;
        public bool FailWingWrite;

        /// <summary>
        /// EX29-01 barrier: awaited by the FIRST <see cref="InsertPentagramJewelAsync"/> after the
        /// settlement snapshot, then cleared. The bench arms it, waits for the threat to park, and
        /// only then releases it - so the window is deterministic rather than a race.
        /// </summary>
        public Func<Task>? SettlePersistenceBarrier;

        /// <summary>EX29-01 failure injection: the jewel INSERT throws inside the critical section.</summary>
        public bool ThrowOnPentagramWrite;
        public int NextPentagramIndexValue;
        public int PentagramBackfillQueries;
        public int WingCoreBackfillQueries;
        public IReadOnlyDictionary<string, string>? PentagramBackfillRow;
        public IReadOnlyDictionary<string, string>? WingCoreBackfillRow;
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Statements = new();

        private const int AliceGuid = 7001;
        private const int BobGuid = 7002;
        private const int CarlGuid = 7003;
        private const int EveGuid = 7005;

        private readonly List<(string From, string To)> _pendingWaitAdds = [];
        private readonly List<FriendMailSummary> _bobMail = [new(MailMemoIndex, "Alice", "2026-10-24 11:22:33", "hello subject", 0)];

        public Task<(int Guid, byte MemoTotal)> GetUserGuidAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult(name switch
            {
                "Alice" => (AliceGuid, (byte)5),
                "Bob" => (BobGuid, (byte)0),
                "Carl" => (CarlGuid, (byte)0),
                "Eve" => (EveGuid, (byte)0),
                _ => (-1, (byte)0),
            });

        public Task<IReadOnlyList<(string FriendName, bool Deleted)>> GetFriendListAsync(int guid, CancellationToken cancellationToken)
        {
            // Alice's list is exactly [Bob, not deleted] so the 0x66 relationship gate has a
            // real DB-backed reason to pass; Eve lists Alice so the disconnect fan-out has
            // a friend whose routing fields get refreshed by the roster pass.
            (string FriendName, bool Deleted)[] list = guid switch
            {
                AliceGuid => [("Bob", false)],
                BobGuid => [("Alice", false)],
                EveGuid => [("Alice", false)],
                _ => [],
            };
            return Task.FromResult<IReadOnlyList<(string, bool)>>(list);
        }

        public Task<bool> UserGuidCreateAsync(string name, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<int> WaitFriendAddAsync(string name, string friendName, CancellationToken cancellationToken)
        {
            WaitFriendAddCalls++;
            _pendingWaitAdds.Add((name, friendName));
            return Task.FromResult(8);
        }

        public Task<int> WaitFriendDelAsync(string name, string friendName, CancellationToken cancellationToken)
        {
            WaitFriendDelCalls++;
            _pendingWaitAdds.RemoveAll(pair => pair.From == name && pair.To == friendName);
            return Task.FromResult(0);
        }

        public Task<int> FriendAddAsync(string name, string friendName, CancellationToken cancellationToken) => Task.FromResult(1);

        /// <summary>EX-M06 bench: what WZ_FriendDel yields - 1 (column), 0 (no result set) or -1 (statement failure).</summary>
        public int FriendDelResult = 1;

        public Task<int> FriendDelAsync(string name, string friendName, CancellationToken cancellationToken) => Task.FromResult(FriendDelResult);

        public Task<string?> GetWaitFriendRequesterAsync(int guid, CancellationToken cancellationToken)
        {
            string? name = guid switch
            {
                AliceGuid => "Alice",
                BobGuid => "Bob",
                CarlGuid => "Carl",
                EveGuid => "Eve",
                _ => null,
            };

            (string From, string To) match = _pendingWaitAdds.FirstOrDefault(pair => pair.To == name);
            return Task.FromResult(match.To is null ? null : match.From);
        }

        public Task<IReadOnlyList<FriendMailSummary>> GetMailListAsync(int guid, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FriendMailSummary>>(
                guid == BobGuid ? _bobMail.ToArray() : Array.Empty<FriendMailSummary>());

        public Task<FriendMailContent?> ReadMailAsync(int guid, int memoIndex, CancellationToken cancellationToken)
        {
            if (FailMailRead) { throw new InvalidOperationException("injected SQL read failure"); }
            if (guid != BobGuid || memoIndex != MailMemoIndex)
            {
                return Task.FromResult<FriendMailContent?>(null);
            }

            byte[] photo = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
            return Task.FromResult<FriendMailContent?>(new FriendMailContent(0, 1, 2, photo, "see attachment"));
        }

        public Task MarkMailReadAsync(int guid, int memoIndex, CancellationToken cancellationToken)
        {
            MarkMailReadCalls++;
            return Task.CompletedTask;
        }

        public Task<int> WriteMailAsync(
            string fromName,
            string toName,
            string subject,
            byte flag64,
            byte flag65,
            byte[] photo,
            string body,
            CancellationToken cancellationToken)
        {
            WriteMailCalls++;
            if (string.IsNullOrEmpty(fromName) || string.IsNullOrEmpty(toName) || string.IsNullOrEmpty(subject))
            {
                return Task.FromResult(-4);
            }

            LastWriteFrom = fromName;
            LastWriteTo = toName;
            if (toName == "Bob")
            {
                _bobMail.Add(new FriendMailSummary(WrittenMemoIndex, fromName, "2026-10-24 12:00:00", subject, 2));
            }

            return Task.FromResult((int)WrittenMemoIndex);
        }

        public Task<int> DeleteMailAsync(string name, int memoIndex, CancellationToken cancellationToken)
        {
            if (name == "Bob" && memoIndex == MailMemoIndex)
            {
                _bobMail.RemoveAll(row => row.MemoIndex == memoIndex);
                return Task.FromResult(1);
            }

            return Task.FromResult(0);
        }

        // ---- 0x7C / 0xA4 fixtures ----

        public int InsertShopRowCalls;
        public int UpdateShopItemsCalls;
        public int UpdateShopProfileCalls;
        public int DeleteWaitPartyMatchingCalls;
        public int TouchPartyRenewaDateCalls;
        public int GremoryCaseCalls;
        public int QueryCalls;
        public int ExecuteCalls;
        public string? LastDeleteWaitPartyMatching;
        public string? LastTouchPartyRenewa;
        public long LastGremoryFirstInt64;
        public long LastGremorySecondInt64;
        public bool MissingWaitRow;
        /// <summary>EX-A01/A06 bench: force the "own wait row" probe (WZ_GetPartyMatchingWaitList) empty.</summary>
        public bool NoPartyWaitRow;
        /// <summary>EX-A0x bench: AcceptType column of WZ_GetPartyMatchingPassWordInfo (native default 0).</summary>
        public string PartyAcceptType = "0";
        /// <summary>EX-A0x bench: UsePassWord/PassWord columns of the same proc.</summary>
        public string PartyUsePassWord = "1";
        public string PartyPassWord = string.Empty;
        /// <summary>
        /// EX-A07 bench: answer the PassWordInfo row WITHOUT the UsePassWord column, i.e. what
        /// sub_140022730 returns -1 for. That -1 is the value the 68B 0xA4/02 answer carries at [12].
        /// </summary>
        public bool PartyUsePassWordColumnMissing;
        /// <summary>EX-A07 bench: answer WZ_GetPartyMatchingPassWordInfo with no rows (the read failed).</summary>
        public bool MissingPartyPasswordInfo;
        /// <summary>EX-A0x bench: WZ_GetPartyMatchingWaitListForLeader result set (one applicant row by default).</summary>
        public List<IReadOnlyDictionary<string, string>> PartyLeaderWaitRows =
        [
            new Dictionary<string, string> { ["MemberName"] = "Applicant", ["Class"] = "3", ["MemberLevel"] = "321", ["JoinType"] = "1" },
        ];
        public int WaitPartyInsertCalls;
        public int PartyMemberCountUpdates;
        public int PartyRenewaInserts;
        public int PartyRenewaUpdates;
        public System.Collections.Concurrent.ConcurrentQueue<(string Sql, (string Name, object Value)[] Parameters)> SqlCalls { get; } = new();
        public byte[]? LastShopItems;

        private readonly Dictionary<string, byte[]> _shopRows = new(StringComparer.Ordinal);
        private readonly Dictionary<string, byte[]> _shopRowsByIndex = new(StringComparer.Ordinal);

        /// <summary>Seed one PersonalShopRenewalList row (Items = 20 x 144).</summary>
        public void SeedShopRow(string account, string name, byte[] items)
        {
            _shopRows[$"{account}\u0000{name}"] = items;
        }

        public Task<byte[]?> LoadShopItemsAsync(string account, string name, CancellationToken cancellationToken) =>
            Task.FromResult(_shopRows.TryGetValue($"{account}\u0000{name}", out byte[]? items) ? items : null);

        public bool ForceNoShopRow;

        public Task<byte[]?> LoadShopItemsByIndexAsync(long characterIndex, long accountIndex, CancellationToken cancellationToken) =>
            Task.FromResult(!ForceNoShopRow && _shopRowsByIndex.TryGetValue($"{characterIndex}\u0000{accountIndex}", out byte[]? items) ? items : null);

        public Task<int> InsertShopRowAsync(
            string account,
            string name,
            string shopName,
            byte[] items,
            long characterIndex,
            long accountIndex,
            CancellationToken cancellationToken)
        {
            InsertShopRowCalls++;
            _shopRows[$"{account}\u0000{name}"] = items;
            _shopRowsByIndex[$"{characterIndex}\u0000{accountIndex}"] = items;
            LastShopItems = items;
            return Task.FromResult(1);
        }

        public Task<int> UpdateShopItemsAsync(string account, string name, byte[] items, CancellationToken cancellationToken)
        {
            UpdateShopItemsCalls++;
            _shopRows[$"{account}\u0000{name}"] = items;
            LastShopItems = items;
            return Task.FromResult(1);
        }

        public Task<int> UpdateShopItemsByIndexAsync(long characterIndex, long accountIndex, byte[] items, CancellationToken cancellationToken)
        {
            UpdateShopItemsCalls++;
            _shopRowsByIndex[$"{characterIndex}\u0000{accountIndex}"] = items;
            LastShopItems = items;
            return Task.FromResult(1);
        }

        public Task<int> UpdateShopProfileAsync(string account, string name, string shopName, byte sellType, CancellationToken cancellationToken)
        {
            UpdateShopProfileCalls++;
            return Task.FromResult(1);
        }

        public Task<CashShopBalance?> LoadCashShopAsync(string accountId, CancellationToken cancellationToken)
        {
            CashShopBalance? balance = Wallets.TryGetValue(accountId, out CashShopBalance? found) ? found : null;
            return Task.FromResult(accountId.Length == 0 ? null : balance ?? new CashShopBalance(5000, 4000, 3000));
        }

        // ---- EX30-01/02 wallet bench: real in-memory balances so the conditional debit,
        // credit clamp and refund semantics are observable end-to-end. ----

        public readonly Dictionary<string, CashShopBalance> Wallets = new(StringComparer.Ordinal);
        public int WalletAdjustCalls;
        public int WalletDebitRefusals;
        public readonly List<ShopWalletLedgerEntry> WalletLedger = [];
        public bool FailWalletAdjust = false;
        public IReadOnlyList<ShopWalletReserve> StartupOpenReserves = [];

        public void SeedWallet(string account, int wcoinC, int wcoinP, int goblinPoint) =>
            Wallets[account] = new CashShopBalance(wcoinC, wcoinP, goblinPoint);

        public Task<bool> AdjustCashShopAsync(
            string accountId,
            int deltaWCoinC,
            int deltaWCoinP,
            int deltaGoblinPoint,
            CancellationToken cancellationToken)
        {
            WalletAdjustCalls++;
            if (FailWalletAdjust)
            {
                return Task.FromResult(false);
            }

            if (!Wallets.TryGetValue(accountId, out CashShopBalance? balance))
            {
                if (deltaWCoinC < 0 || deltaWCoinP < 0 || deltaGoblinPoint < 0)
                {
                    WalletDebitRefusals++;
                    return Task.FromResult(false); // debit without a row fails closed, like the SQL statement
                }

                balance = new CashShopBalance(0, 0, 0);
            }

            long c = (long)balance.WCoinC + deltaWCoinC;
            long p = (long)balance.WCoinP + deltaWCoinP;
            long g = (long)balance.GoblinPoint + deltaGoblinPoint;
            if (c < 0 || p < 0 || g < 0)
            {
                WalletDebitRefusals++;
                return Task.FromResult(false);
            }

            Wallets[accountId] = new CashShopBalance(
                (int)Math.Min(c, int.MaxValue), (int)Math.Min(p, int.MaxValue), (int)Math.Min(g, int.MaxValue));
            return Task.FromResult(true);
        }

        public Task RecordShopWalletLedgerAsync(ShopWalletLedgerEntry entry, CancellationToken cancellationToken)
        {
            WalletLedger.Add(entry);
            return Task.CompletedTask;
        }

        /// <summary>EX30-01 failure injection, per movement kind (SQL down for that statement).</summary>
        public bool FailWalletReserve;
        public bool FailWalletRefund;
        public bool FailWalletSettle;

        public Task<bool> ApplyShopWalletMovementAsync(
            ShopWalletLedgerEntry entry,
            string walletAccount,
            int deltaWCoinC,
            int deltaWCoinP,
            int deltaGoblinPoint,
            CancellationToken cancellationToken)
        {
            bool failed = entry.Kind switch
            {
                "Reserve" => FailWalletReserve,
                "Refund" => FailWalletRefund,
                "Settle" => FailWalletSettle,
                _ => false,
            };
            if (failed)
            {
                return Task.FromResult(false);
            }

            // (ReserveKey, Kind) already applied: idempotent no-op, like the SQL pre-check.
            if (WalletLedger.Any(row => row.ReserveKey == entry.ReserveKey && row.Kind == entry.Kind))
            {
                return Task.FromResult(true);
            }

            // The movement + row commit together: no path below adds the row without moving
            // funds, so a bench observation of "row exists" always implies "funds moved".
            bool debit = entry.Kind == "Reserve";
            if (!Wallets.TryGetValue(walletAccount, out CashShopBalance? balance))
            {
                if (debit)
                {
                    WalletDebitRefusals++;
                    return Task.FromResult(false); // debit without a row fails closed, like the SQL statement
                }

                balance = new CashShopBalance(0, 0, 0);
            }

            long c = (long)balance.WCoinC + deltaWCoinC;
            long p = (long)balance.WCoinP + deltaWCoinP;
            long g = (long)balance.GoblinPoint + deltaGoblinPoint;
            if (debit && (c < 0 || p < 0 || g < 0))
            {
                WalletDebitRefusals++;
                return Task.FromResult(false); // insufficient funds fail closed, like the conditional UPDATE
            }

            Wallets[walletAccount] = new CashShopBalance(
                (int)Math.Min(c, int.MaxValue), (int)Math.Min(p, int.MaxValue), (int)Math.Min(g, int.MaxValue));
            WalletLedger.Add(entry);
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<ShopWalletReserve>> LoadOpenShopWalletReservesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(StartupOpenReserves);

        /// <summary>
        /// EX-W02 bench twin of the single delivery transaction: the goods and the Deliver marker
        /// are one unit. <see cref="SettlePersistenceBarrier"/> parks inside the FIRST pentagram
        /// write (inside whatever exclusion the caller holds, exactly like the single-statement
        /// path), and any injected failure fails the whole batch - no counters for items that
        /// "did not commit" and no Deliver row.
        /// </summary>
        public Task<ShopDeliveryOutcome> DeliverShopPurchaseAsync(
            ShopDeliveryBatch batch,
            ShopWalletLedgerEntry deliverMarker,
            CancellationToken cancellationToken)
        {
            Func<Task>? barrier = SettlePersistenceBarrier;
            if (barrier is not null)
            {
                SettlePersistenceBarrier = null;
                return AwaitBarrierThenDeliverAsync(barrier, batch, deliverMarker);
            }

            return Task.FromResult(DeliverBatchCore(batch, deliverMarker));
        }

        private async Task<ShopDeliveryOutcome> AwaitBarrierThenDeliverAsync(
            Func<Task> barrier, ShopDeliveryBatch batch, ShopWalletLedgerEntry deliverMarker)
        {
            await barrier().ConfigureAwait(false);
            return DeliverBatchCore(batch, deliverMarker);
        }

        private ShopDeliveryOutcome DeliverBatchCore(ShopDeliveryBatch batch, ShopWalletLedgerEntry deliverMarker)
        {
            var indexes = new List<int>();
            var gremory = new List<(int ItemGuid, int AuthCode)>();
            foreach (ShopDeliveryItem delivery in batch.Items)
            {
                int next = 0;
                bool probed = false;
                foreach (ShopDeliveryPentagram pentagram in delivery.Pentagrams)
                {
                    if (ThrowOnPentagramWrite)
                    {
                        throw new InvalidOperationException("injected settlement persistence failure");
                    }

                    if (!probed)
                    {
                        next = Math.Max(0, NextPentagramIndexValue);
                        probed = true;
                    }
                    else
                    {
                        next++;
                    }

                    if (FailJewelWrite)
                    {
                        return ShopDeliveryOutcome.Failed;
                    }

                    JewelWrites++;
                    delivery.Item[15 + pentagram.JewelIndex] = (byte)next;
                    indexes.Add(next);
                }
            }

            if (FailWingWrite)
            {
                return ShopDeliveryOutcome.Failed;
            }

            WingWrites += batch.WingCoreSerials.Count;
            foreach (ShopDeliveryItem delivery in batch.Items)
            {
                GremoryCaseCalls++;
                LastGremoryFirstInt64 = batch.FirstInt64;
                LastGremorySecondInt64 = batch.SecondInt64;
                _ = delivery;
                gremory.Add((GremoryCaseCalls, 4242));
            }

            WalletLedger.Add(deliverMarker);
            return new ShopDeliveryOutcome(true, indexes, gremory);
        }

        public Task<int> NextPentagramIndexAsync(string account, string name, int type, CancellationToken cancellationToken) =>
            Task.FromResult(NextPentagramIndexValue);

        public Task<int> InsertPentagramJewelAsync(string account, string name, int type, byte[] record, CancellationToken cancellationToken)
        {
            JewelWrites++;

            // EX29-01 controlled barrier: the first settlement that reaches persistence parks here
            // (inside whatever mutual exclusion it holds) until the bench releases it, which is what
            // makes "two GS connections are inside the same shop/slot at once" reproducible instead
            // of a timing accident.
            Func<Task>? barrier = SettlePersistenceBarrier;
            if (barrier is not null)
            {
                SettlePersistenceBarrier = null;
                return AwaitBarrierThenFinishAsync(barrier);
            }

            if (ThrowOnPentagramWrite)
            {
                throw new InvalidOperationException("injected settlement persistence failure");
            }

            return Task.FromResult(FailJewelWrite ? -1 : 1);
        }

        private async Task<int> AwaitBarrierThenFinishAsync(Func<Task> barrier)
        {
            await barrier().ConfigureAwait(false);
            if (ThrowOnPentagramWrite)
            {
                throw new InvalidOperationException("injected settlement persistence failure");
            }

            return FailJewelWrite ? -1 : 1;
        }

        public Task<int> UpdateWingCoreAsync(long coreSerial, long lastCharacterIndex, CancellationToken cancellationToken)
        {
            WingWrites++;
            return Task.FromResult(FailWingWrite ? -1 : 1);
        }

        public Task<(int ItemGuid, int AuthCode)?> AddGremoryCaseItemAsync(
            string account,
            string name,
            long firstInt64,
            long secondInt64,
            byte[] item,
            CancellationToken cancellationToken)
        {
            GremoryCaseCalls++;
            LastGremoryFirstInt64 = firstInt64;
            LastGremorySecondInt64 = secondInt64;
            return Task.FromResult<(int, int)?>((GremoryCaseCalls, 4242));
        }

        public Task<int> DeleteWaitPartyMatchingAsync(string name, CancellationToken cancellationToken)
        {
            DeleteWaitPartyMatchingCalls++;
            LastDeleteWaitPartyMatching = name;
            return Task.FromResult(1);
        }

        public Task<int> TouchPartyRenewaDateAsync(string leaderName, CancellationToken cancellationToken)
        {
            TouchPartyRenewaDateCalls++;
            LastTouchPartyRenewa = leaderName;
            return Task.FromResult(1);
        }

        public Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> QueryAsync(
            string text,
            CancellationToken cancellationToken,
            params (string Name, object Value)[] parameters)
        {
            QueryCalls++;
            Statements.Enqueue(text);
            SqlCalls.Enqueue((text, parameters));
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows = Array.Empty<IReadOnlyDictionary<string, string>>();
            if (text.Contains("WZ_GetPartyMatchingWaitListForLeader", StringComparison.Ordinal))
            {
                rows = PartyLeaderWaitRows;
            }
            if (text.Contains("WZ_GetPartyMatchingWaitList", StringComparison.Ordinal) &&
                !text.Contains("ForLeader", StringComparison.Ordinal))
            {
                // N-6: the wait-list lookup that drives the 0xA4/03 detail (111D0:49-67).
                rows = MissingWaitRow || NoPartyWaitRow ? [] : [new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["LeaderName"] = "Leader1",
                    ["JoinType"] = "2",
                }];
            }
            if (text.Contains("WZ_GetPartyMatchingPassWordInfo", StringComparison.Ordinal))
            {
                // 111D0:89-113 - Title/UsePassWord/GensType of the recruit row.
                Dictionary<string, string> passwordRow = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["Title"] = "Recruit",
                    ["GensType"] = "3",
                    ["PassWord"] = PartyPassWord,
                    ["AcceptType"] = PartyAcceptType,
                };
                if (!PartyUsePassWordColumnMissing)
                {
                    passwordRow["UsePassWord"] = PartyUsePassWord;
                }

                rows = MissingPartyPasswordInfo ? [] : [passwordRow];
            }
            if (text.Contains("WZ_GetPartyMatchingWaitMemberInfo", StringComparison.Ordinal))
                rows = [new Dictionary<string, string> { ["Class"] = "3", ["MemberLevel"] = "321", ["UseAssingHelper"] = "1" }];
            if (text.Contains("WZ_GetPartyMatchingList", StringComparison.Ordinal) &&
                !text.Contains("Count", StringComparison.Ordinal))
            {
                rows =
                [
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["PartyLeaderName"] = "Leader1",
                        ["Title"] = "Recruit",
                        ["GensType"] = "1",
                        ["UsePassWord"] = "0",
                        ["CurMemberCount"] = "2",
                        ["MinLevel"] = "100",
                        ["MaxLevel"] = "400",
                    },
                ];
            }
            if (text.Contains("FROM PentagramJewel", StringComparison.Ordinal))
            {
                PentagramBackfillQueries++;
                rows = PentagramBackfillRow is null ? [] : [PentagramBackfillRow];
            }
            if (text.Contains("FROM WingCoreItem", StringComparison.Ordinal))
            {
                WingCoreBackfillQueries++;
                rows = WingCoreBackfillRow is null ? [] : [WingCoreBackfillRow];
            }

            return Task.FromResult(rows);
        }

        public Task<int> ExecuteAsync(
            string text,
            CancellationToken cancellationToken,
            params (string Name, object Value)[] parameters)
        {
            ExecuteCalls++;
            Statements.Enqueue(text);
            SqlCalls.Enqueue((text, parameters));
            if (text.Contains("WZ_InsertWaitPartyMatching", StringComparison.Ordinal))
            {
                WaitPartyInsertCalls++;
            }

            if (text.Contains("WZ_UpdatePartyMatchingMemberCount", StringComparison.Ordinal))
            {
                PartyMemberCountUpdates++;
            }

            if (text.Contains("INSERT INTO PartyRenewaInfo", StringComparison.Ordinal))
            {
                PartyRenewaInserts++;
            }

            if (text.Contains("UPDATE PartyRenewaInfo SET CreateDate", StringComparison.Ordinal))
            {
                PartyRenewaUpdates++;
            }

            return Task.FromResult(1);
        }
    }
}
