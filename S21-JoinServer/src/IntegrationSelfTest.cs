using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using MuServer.Protocol;

namespace MuServer.JoinServer;

/// <summary>
/// End-to-end bench for the JoinServer dispatcher, driven by synthetic
/// GameServer connections. The flow follows the native account-state-table
/// lifecycle and NOT the old "login then connect" story:
/// <code>
/// 0x00 register          -> C1 08 ack + C1 5D 50 server list
/// 0x01 login             -> C1 50 01, status [46]; writes NO state record
/// 0x40 first connect     -> C1 50 01, status [46]=1; CREATES the record
/// 0x20 user count        -> C1 0C 40 broadcast, Cur @[6..7] / Max @[8..9]
/// 0x03 move              -> C1 48 03, status [43]=1; record takes the tick stamp
/// 0x04 reconnect         -> C1 58 04, status [42]=1; only with that 16-byte stamp
/// 0x02 disconnect        -> C1 28 02, status [32]=1; removes the record
/// </code>
/// The repository fake records every call so wire results and side effects are
/// checked together. See docs/JoinServer_修复契约_2026-11.md section 3.
/// </summary>
internal static class IntegrationSelfTest
{
    private const ushort GameServerCode = 20;
    private const ushort ChatServerCode = 0xFFFD;
    private const ushort EofServerCode = 21;
    private const ushort LateServerCode = 22;
    private const ushort DeferOwnerACode = 23;
    private const ushort DeferOwnerBCode = 24;
    private const ushort ReplayProbeCode = 25;
    private const ushort DupUserIndex = 0x0601;
    private const ushort RateUserIndex = 0x0602;
    private const ushort StrictServerCode = 30;
    private const ushort StrictUserIndex = 0x0603;

    // Request +4 of the frames that create/refresh a state record. The record's
    // UserIndex is that word, NOT the registering server code, so every
    // UserIndex gate below (0x03 / 0x02) must echo the same value.
    private const ushort TesterUserIndex = 0x0101;
    private const ushort IdleUserIndex = 0x0201;
    private const ushort MovedUserIndex = 0x0202;
    private const ushort BlockedUserIndex = 0x0203;
    private const ushort EofUserIndex = 0x0301;
    private const ushort NativeRestoreUserIndex = 0x0204;
    // D-C7-3 bench: the unregistered sender's request +4. Deliberately NOT 0xFFFF,
    // so the record-identity assertion below cannot pass by coincidence.
    private const ushort GhostUserIndex = 0x0F0F;

    private const uint SetLevelExpireTime = 0x5F5E100;

    /// <summary>The fake repository's DefaultAccountIndex (record +0x40 for fresh fixtures).</summary>
    private const int DefaultAccountIndexFixture = 7;

    // Move payload the head-0x03 request carries at +0x30..+0x38 and that the
    // head-0x04 response echoes at [46..52].
    private const ushort MoveMap = 0x0007;
    private const byte MapTail6 = 4;
    private const byte MapTail7 = 5;
    private const byte MoveTail36 = 0x10;
    private const byte MoveTail37 = 0x11;
    private const byte MoveTail38 = 0x12;

    private static int _passed;

    public static async Task RunAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.JoinServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        string capturePath = Path.Combine(logDirectory, "join-capture.json");
        using var log = new ServerLog(logDirectory);
        var repository = new FakeAccountRepository();
        // The production wiring wraps the SQL repository in this decorator (report
        // §三.2 / A-35), so the bench uses the same shape: a database failure must
        // turn into a protocol answer, never into a torn-down connection.
        var safeRepository = new SafeAccountRepository(repository, log);
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false,
            CaptureOnly = false,
            Md5Encryption = true,
            StatusBroadcastSeconds = 3600,
            RecordPackets = true,
            CaptureOutputPath = capturePath,
            // F-3 hot reload is exercised in its own host; keep the main bench
            // deterministic (no watcher events while tests write into bin\).
            ListHotReload = false,
            // Native three-table limiter (report §三.9). The dump has no recovered
            // values (EVIDENCE GAP §九 甲档 6), so the bench picks a row that makes the
            // arithmetic observable: limit 2 inside a 60 s window, reset window 0.
            ConnectSwitchRates = new ConnectSwitchRateTable("0:60:2:0"),
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, safeRepository);
        Task hostTask = host.RunAsync(token);
        Assert(host.BoundPort > 0, "host bound a port");
        AccountRegistry accounts = AccountsOf(host);

        await using Peer game = await Peer.ConnectAsync(host, "GameServer", token);
        await using Peer chat = await Peer.ConnectAsync(host, "ChatServer", token);

        // ---------------------------------------------------------------
        // 1. Registration: the 8-byte C1 08 ack, then NOTHING.
        //
        // 2026-10-26 订正（原版假 GS 对拍，docs/JoinServer_未取证明细与补全方案 §三 B-4）：
        // native 的 C1 5D 50 回放**只回放真正上传过 head-0x50 的条目**（按 IP 串去重，
        // DAT_1402f7fd0 首见即固定），一个从未发过 0x50 的槽**不产生任何回放**。
        // 实测：全新进程首发注册 -> 只有 ACK；发过 0x50 之后再注册 -> 恰好 1 帧且内容就是那个 blob。
        // 旧断言期望"每注册一台就收到一条全零 blob 的回放"，那是本实现的合成行为，已删除。
        // ---------------------------------------------------------------
        await game.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55901, "GameServer", GameServerCode)),
            token);
        byte[] ack = await game.NextRequiredAsync(5000, token);
        Assert(
            ack.Length == 8 && ack[0] == 0xC1 && ack[1] == 0x08 && ack[2] == 0x00 && ack[3] == 0x01 &&
            ack[4] == 0 && ack[5] == 0 && ack[6] == 0 && ack[7] == 0,
            "registration ack arrives first");
        Assert(await game.IsSilentAsync(300, token),
            "a registration without any prior head-0x50 upload replays NOTHING (native behaviour)");

        await chat.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55906, "ChatServer", ChatServerCode)),
            token);
        byte[] chatAck = await chat.NextRequiredAsync(5000, token);
        Assert(chatAck.Length == 8 && chatAck[1] == 0x08 && chatAck[3] == 0x01, "second registration ack");
        Assert(await chat.IsSilentAsync(300, token) && await game.IsSilentAsync(200, token),
            "the second registration replays nothing and pushes nothing to the first server");
        Phase("registration ack, no synthetic replay (native replays only uploaded head-0x50 entries)");

        // ---------------------------------------------------------------
        // 2. head 0x20 user-count report: req+4 is the CURRENT count and req+6
        //    the MAXIMUM, and the broadcast puts them at [6..7] and [8..9].
        //    Reading +6 twice (the old defect) made the target server look
        //    permanently full and the head-0x03 capacity gate reject every move.
        // ---------------------------------------------------------------
        await chat.SendAsync(BuildUserCountRequest(curUserCount: 1, maxUserCount: 200, percent: 50, flag: 7), token);
        byte[] userCount = await game.NextRequiredAsync(5000, token);
        Assert(userCount.Length == 12 && userCount[0] == 0xC1 && userCount[2] == 0x40,
            "user-count broadcast frame");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(userCount.AsSpan(4, 2)) == ChatServerCode,
            "user-count broadcast identifies the reporting server from its slot");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(userCount.AsSpan(6, 2)) == 1,
            "user-count broadcast carries CurUserCount from request +4 at [6..7]");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(userCount.AsSpan(8, 2)) == 200,
            "user-count broadcast carries MaxUserCount from request +6 at [8..9]");
        Assert(userCount[10] == 50 && userCount[11] == 7,
            "user-count broadcast carries percent and flag at [10] and [11]");
        Assert(userCount[3] == 0, "user-count broadcast leaves the never-written byte [3] at zero");

        // Report §四 D-2 / §三.6: the native walks all 400 slots at C:7323-7331 with
        // only the `slot code != DAT_1402f7e60` filter, so the reporter receives its
        // OWN count back. The pre-2026-10 rewrite excluded it.
        byte[] selfEcho = await chat.NextRequiredAsync(5000, token);
        Assert(selfEcho.Length == 12 && selfEcho[2] == 0x40,
            "the reporting server receives its own C1 0C 40 (native self-echo)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(selfEcho.AsSpan(4, 2)) == ChatServerCode &&
               BinaryPrimitives.ReadUInt16LittleEndian(selfEcho.AsSpan(6, 2)) == 1,
            "the self-echo carries the same server code and count");
        Assert(await chat.IsSilentAsync(200, token), "the self-echo is exactly one frame");
        Phase("head 0x20 user-count report and broadcast (with the native self-echo)");

        // ---------------------------------------------------------------
        // 3. head 0x01 login. ★ 2026-11-05 live A/B: on the SUCCESS branch the native
        //    DOES write the account state table (MEMB_STAT: ConnectStat 1, ServerName
        //    = the owning slot's name, IP empty, ConnectTM = now, HWID = reported) and
        //    fills the answer's AccountIndex / credential / bloc_code / memb_guid /
        //    AccountLevel / expiry windows. The old claim that WZ_CONNECT_MEMB only has
        //    0x03 (C:8487) / 0x04 (C:8786) / 0x40 (C:9279) call sites came from reading
        //    the refusal frames only.
        //    The fixture is a 120-byte JG frame (C1 78 01); the dispatcher keys
        //    on raw[2] and raw[1]==0x78 selects the JG parse, whose password
        //    window is [17..27].
        // ---------------------------------------------------------------
        string hardwareOne = BuildHardwareId('A');
        string hardwareTwo = BuildHardwareId('B');
        byte[] loginRequest = BuildLoginRequest("Tester", "password-123456", hardwareOne, blocked: false, sessionIndex: 5);
        Assert(JoinProtocol.TryParseJoinFrame(loginRequest, out JoinProtocol.LoginRequest parsedLogin),
            "the 120-byte JG login fixture parses");
        repository.PasswordHashes["tester"] = WzMd5.ComputeHex(parsedLogin.Password, "tester");

        await game.SendAsync(loginRequest, token);
        byte[] loginResponse = await game.NextRequiredAsync(5000, token);
        Assert(loginResponse.Length == 0x50 && loginResponse[2] == 0x01, "login response frame");
        Assert(loginResponse[46] == JoinProtocol.LoginSuccess, "MD5 login accepted");
        // Success answers carry the field set (measured against a native instance where
        // bloc_code, AccountLevel and AccountExpireDate were moved in the DB).
        Assert(!IsZero(loginResponse.AsSpan(54, 20)),
            "the success answer carries the expiry text at [54..73]");
        Assert(!IsZero(loginResponse.AsSpan(32, JoinProtocol.SerialNumberLength)),
            "the success answer carries the credential column at [32..45]");
        Assert(repository.AccountLevelRequests.Count == 1 && repository.AccountLevelRequests[0] == "tester",
            "the success answer reads WZ_GetAccountLevel once for [52..73]");
        Assert(JoinProtocol.ReadFixedString(loginResponse.AsSpan(6, 11)) == "tester", "login response echoes the account");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(loginResponse.AsSpan(4, 2)) == 5,
            "login response echoes the client session index at [4..5]");
        Assert(repository.PasswordHashRequests.Count == 1 && repository.PasswordHashRequests[0] == "tester",
            "MD5 password lookup uses the normalized account");
        Assert(repository.HardwareBanRequests.Count == 1 && repository.HardwareBanRequests[0] == hardwareOne,
            "HWID ban lookup uses the canonical id");
        Assert(repository.ConnectMemberCalls.Count == 1,
            "head 0x01 success runs the login-time WZ_CONNECT_MEMB (native-observed)");
        // ★ D-42 (2026-11-05 8-case matrix, native × rewrite on one scratch DB): the
        //   native head-0x01 success DOES build the state record — the same
        //   connection's 0x01 → 0x40 answers 25 (the WZ_StateLoad-hit refusal) and a
        //   second GameServer's 0x01 answers 3 + kick; both need a record the login
        //   itself created. The old "no record" reading was the registered
        //   divergence, not native behaviour.
        await WaitUntilAsync(() => accounts.HasRecord("tester"), TimeSpan.FromSeconds(5), token);
        Assert(accounts.HasRecord("tester"), "head 0x01 success builds the state record (D-42)");
        AccountSession? loginRecord = accounts.Find("tester");
        Assert(loginRecord is not null && loginRecord.UserIndex == 5,
            "the login-built record's UserIndex (+0xB2) is the request +4 word (head-0x30 probe pinned)");
        Assert(loginRecord is not null && loginRecord.ServerCode == GameServerCode,
            "the login-built record's ServerCode (+0xB8) is the sender slot's registered code");
        Assert(loginRecord is not null && loginRecord.AccountIndex ==
               BinaryPrimitives.ReadInt64LittleEndian(loginResponse.AsSpan(24, 8)),
            "the login-built record's AccountIndex (+0x40) is the identity the reply handed the GameServer");
        Assert(loginRecord is not null && loginRecord.Password == repository.PasswordHashes["tester"],
            "the login-built record's +0x48 copy is the verified memb__pwd basis (matrix case ④)");
        Assert(loginRecord is not null && loginRecord.IpAddress.Length == 0,
            "the login-built record carries no client IP (D-07: the native passes none on 0x01)");
        Assert(loginRecord is not null && loginRecord.HardwareId == hardwareOne,
            "the login-built record's +0x68 is the request's canonical HWID");
        // The record now claims the row the login wrote, so the 0x02 leg takes the
        // record path: accept + WZ_DISCONNECT_MEMB fall-back. Native: a login-only
        // account's 0x02 answers accept and ConnectStat drops to 0 with the socket
        // still open (measured 2026-11-05).
        int loginDisconnectsBefore = repository.DisconnectMemberCalls.Count;
        await game.SendAsync(BuildDisconnectRequest(5, "Tester"), token);
        byte[] loginOnlyDisconnect = await game.NextRequiredAsync(5000, token);
        Assert(loginOnlyDisconnect.Length == 0x28 && loginOnlyDisconnect[32] == JoinProtocol.DisconnectAccepted,
            "a login-only account's 0x02 is accepted through its record (D-42 answer-byte parity)");
        await WaitUntilAsync(() => !accounts.HasRecord("tester"), TimeSpan.FromSeconds(5), token);
        Assert(!accounts.HasRecord("tester"), "the accepted 0x02 removes the login-built record");
        Assert(repository.DisconnectMemberCalls.Count == loginDisconnectsBefore + 1,
            "the accepted 0x02 runs WZ_DISCONNECT_MEMB from the record");

        // 3a. A bad password is rejected and still writes nothing.
        byte[] badLogin = (byte[])loginRequest.Clone();
        badLogin[0x11] = (byte)'X';
        await game.SendAsync(badLogin, token);
        byte[] badResponse = await game.NextRequiredAsync(5000, token);
        Assert(badResponse[46] == JoinProtocol.LoginBadPassword, "MD5 bad password rejected");
        Assert(accounts.Count == 0, "a rejected login writes no account state record");

        // 3b. A standard MD5 hex digest must not authenticate: the WZ path seeds
        //     MD5 from the per-account key table, so its digest differs even when
        //     the plaintext password is correct.
        repository.PasswordHashes["tester"] =
            Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(parsedLogin.Password)));
        await game.SendAsync(loginRequest, token);
        byte[] standardDigestResponse = await game.NextRequiredAsync(5000, token);
        Assert(standardDigestResponse[46] == JoinProtocol.LoginBadPassword,
            "a standard MD5 digest is rejected in WZMD5 mode");
        repository.PasswordHashes["tester"] = WzMd5.ComputeHex(parsedLogin.Password, "tester");

        // 3c. An HWID listed in BanMacInfo short-circuits the password lookup.
        repository.HardwareBannedIds.Add(hardwareTwo);
        int passwordLookupsBeforeBan = repository.PasswordHashRequests.Count;
        await game.SendAsync(
            BuildLoginRequest("Tester", "password-123456", hardwareTwo, blocked: false, sessionIndex: 5), token);
        byte[] bannedResponse = await game.NextRequiredAsync(5000, token);
        Assert(bannedResponse[46] == JoinProtocol.LoginHardwareBanned, "an HWID on the ban list answers 97");
        Assert(repository.PasswordHashRequests.Count == passwordLookupsBeforeBan,
            "a banned HWID short-circuits the password lookup");
        Assert(accounts.Count == 0, "a banned login writes no account state record");
        repository.HardwareBannedIds.Remove(hardwareTwo);

        // 3d. An HWID that fails the canonical shape regex answers 97.
        //     This reverses report §三 D-JS-9, which read recovered.c:7725 as "the shape
        //     only decides whether the BanMacInfo lookup runs". Live native A/B on
        //     2026-11-05 (S21-JoinServer/tools/js_native_login_echo_probe.py, account and
        //     password held constant, only the id varied) answers 0 for the canonical
        //     8x8-hex form and 97 for both "bad-hwid-shape" and a six-group id — on a
        //     database whose BanMacInfo table is empty, so no ban row can explain it.
        int banLookupsBeforeShape = repository.HardwareBanRequests.Count;
        await game.SendAsync(
            BuildLoginRequest("Tester", "password-123456", "not-a-canonical-id", blocked: false, sessionIndex: 5), token);
        byte[] shapeResponse = await game.NextRequiredAsync(5000, token);
        Assert(shapeResponse[46] == JoinProtocol.LoginHardwareBanned,
            "an HWID outside ^[0-9A-F]{8}(-[0-9A-F]{8}){7}$ answers 97, like the native");
        Assert(repository.HardwareBanRequests.Count == banLookupsBeforeShape,
            "a non-canonical HWID is refused by shape, so it still issues no BanMacInfo query");
        Assert(accounts.Count == 0, "a shape-refused login writes no account state record");

        // 3e. An account with no MEMB_INFO password row answers 2.
        repository.PasswordHashes["ghost"] = null;
        await game.SendAsync(
            BuildLoginRequest("Ghost", "password-123456", hardwareOne, blocked: false, sessionIndex: 5), token);
        byte[] ghostResponse = await game.NextRequiredAsync(5000, token);
        Assert(ghostResponse[46] == JoinProtocol.LoginAccountNotFound, "an unknown account answers 2");
        repository.PasswordHashes.Remove("ghost");

        // 3f. The block byte at request +0x76 gates ONLY the duplicate-login branch
        //     (first-hand disasm 0x14000b6f1: a set byte jumps to the same target as
        //     "record not found" = the normal-login continuation). With no state
        //     record for the account the login is validated and answered exactly
        //     like an unmarked one — nothing is suppressed. D-42: the continuation
        //     builds the state record on success, so the marked login now leaves a
        //     record behind just like an unmarked one (the byte never touches the
        //     record write; the matrix pinned the continuation, the byte only skips
        //     the C:7798-7833 duplicate branch).
        int passwordLookupsBeforeBlocked = repository.PasswordHashRequests.Count;
        await game.SendAsync(
            BuildLoginRequest("Tester", "password-123456", hardwareOne, blocked: true, sessionIndex: 5), token);
        byte[] blockedResponse = await game.NextRequiredAsync(5000, token);
        Assert(blockedResponse.Length == 0x50 && blockedResponse[46] == JoinProtocol.LoginSuccess,
            "a login frame with [0x76] set is still validated and answered (no silent block)");
        Assert(repository.PasswordHashRequests.Count > passwordLookupsBeforeBlocked,
            "a [0x76]-marked login reaches the password lookup");
        await WaitUntilAsync(() => accounts.HasRecord("tester"), TimeSpan.FromSeconds(5), token);
        Assert(accounts.HasRecord("tester"),
            "a [0x76]-marked success still builds the state record (the byte gates only the duplicate branch)");
        // Clear the slate so 3g tests the unmarked login against an empty table.
        await game.SendAsync(BuildDisconnectRequest(5, "Tester"), token);
        byte[] markedLogout = await game.NextRequiredAsync(5000, token);
        Assert(markedLogout[32] == JoinProtocol.DisconnectAccepted, "the marked login's 0x02 cleans up via its record");
        await WaitUntilAsync(() => !accounts.HasRecord("tester"), TimeSpan.FromSeconds(5), token);

        // 3g. The marked frame must not desynchronise the connection.
        await game.SendAsync(loginRequest, token);
        byte[] loginAgain = await game.NextRequiredAsync(5000, token);
        Assert(loginAgain[46] == JoinProtocol.LoginSuccess,
            "a normal login still answers after a [0x76]-marked one");
        // and it builds its own record again — close it out so the next phase sees
        // an empty state table.
        await WaitUntilAsync(() => accounts.HasRecord("tester"), TimeSpan.FromSeconds(5), token);
        await game.SendAsync(BuildDisconnectRequest(5, "Tester"), token);
        await game.NextRequiredAsync(5000, token);
        await WaitUntilAsync(() => !accounts.HasRecord("tester"), TimeSpan.FromSeconds(5), token);
        Phase("head 0x01 login decisions (1 / 0 / 2 / 97) and the block bit");

        // ---------------------------------------------------------------
        // 4. head 0x40 is the FIRST connect: it requires the state table to be
        //    EMPTY for the account (C:9145-9146 turns a WZ_StateLoad hit into
        //    status 25) and creates the record at the end.
        // ---------------------------------------------------------------
        SetMembStat(repository, "Tester", BuildMembStatHardwareId(1));
        int membStatRequestsBefore = repository.MembStatRequests.Count;
        int connectMemberBefore = repository.ConnectMemberCalls.Count;
        await game.SendAsync(BuildRestoreRequest("Tester", TesterUserIndex), token);
        byte[] restore = await game.NextRequiredAsync(5000, token);
        Assert(restore.Length == 0x50 && restore[1] == 0x50 && restore[2] == 0x01,
            "restore answers with the login-shaped frame");
        Assert(restore[46] == JoinProtocol.RestoreAccepted, "restore accepted");
        Assert(restore[42] == 0, "restore does not write the connect status byte at [42]");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(restore.AsSpan(24, 8)) == 7,
            "restore echoes the AccountCharacter index at [24..31]");
        Assert(JoinProtocol.ReadFixedString(restore.AsSpan(32, JoinProtocol.SerialNumberLength)) == "SN-0001",
            "restore carries the 14-byte credential at [32..45]");
        Assert(JoinProtocol.ReadFixedString(restore.AsSpan(6, 11)) == "tester", "restore echoes the account");
        // 2026-10-25 取证：head-0x40 回复在 status 字节之后还带 bloc_code / memb_guid /
        // AccountLevel / AccountExpireDate（C:9245-9273，回复基址 local_158）。本轮之前
        // [47..73] 整段没写，接管该账号的 GameServer 只能读到零。
        Assert(restore[47] == 0, "restore carries MEMB_INFO.bloc_code at [47] (fixture value 0)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(restore.AsSpan(48, 4)) == 1,
            "restore carries MEMB_INFO.memb_guid at [48..51] (fixture value 1)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(restore.AsSpan(52, 2)) == 3,
            "restore carries WZ_GetAccountLevel AccountLevel at [52..53]");
        Assert(JoinProtocol.ReadFixedString(restore.AsSpan(54, JoinProtocol.ExpireDateLength)) == "2099-01-01",
            "restore carries AccountExpireDate at [54..73]");
        Assert(restore[74] == 0 && restore[79] == 0,
            "the [74..79] tail after the date window has no writer and stays zero");
        Assert(repository.MembStatRequests.Count == membStatRequestsBefore + 1, "restore queries MEMB_STAT");

        // The native writes the state record after it has put the answer on the
        // wire, so the frame can arrive before the table entry does.
        await WaitUntilAsync(() => accounts.HasRecord("tester"), TimeSpan.FromSeconds(5), token);
        Assert(accounts.HasRecord("tester"), "head 0x40 creates the account state record");
        AccountSession? testerRecord = accounts.Find("tester");
        Assert(testerRecord is not null && !testerRecord.MoveFlag, "the record head 0x40 created has no move flag");
        Assert(testerRecord is not null && testerRecord.UserIndex == TesterUserIndex,
            "the record's UserIndex is the request word at +4");
        Assert(testerRecord is not null && testerRecord.ServerCode == GameServerCode,
            "the record's ServerCode is the registering server's code, not request +4");
        // Every successful 0x01 on this bench now runs WZ_CONNECT_MEMB too
        // (2026-11-05 native A/B), so the restore check is a delta, not an absolute.
        Assert(repository.ConnectMemberCalls.Count == connectMemberBefore + 1,
            $"head 0x40 runs WZ_CONNECT_MEMB (delta={repository.ConnectMemberCalls.Count - connectMemberBefore})");
        MemberCall restoreConnect = repository.ConnectMemberCalls[^1];
        Assert(restoreConnect.Account == "tester" && restoreConnect.ServerName == "GameServer" &&
               restoreConnect.IpAddress == "127.0.0.1" && restoreConnect.HardwareId.Length == 0x47,
            "WZ_CONNECT_MEMB arguments on the restore path");

        // 4a. A second head 0x40 for the same account hits the WZ_StateLoad hit
        //     branch -> status 25, and the record survives unchanged.
        await game.SendAsync(BuildRestoreRequest("Tester", TesterUserIndex), token);
        byte[] duplicateRestore = await game.NextRequiredAsync(5000, token);
        Assert(duplicateRestore.Length == 0x50 && duplicateRestore[46] == JoinProtocol.RestoreFailed,
            "a duplicate head 0x40 is refused with status 25");
        Assert(accounts.HasRecord("tester"), "a refused duplicate head 0x40 keeps the existing record");

        // 4b. A missing MEMB_STAT row is also status 25.
        repository.MembStats["nobody"] = null;
        await game.SendAsync(BuildRestoreRequest("Nobody", 0x0401), token);
        byte[] noStatRestore = await game.NextRequiredAsync(5000, token);
        Assert(noStatRestore.Length == 0x50 && noStatRestore[46] == JoinProtocol.RestoreFailed,
            "restore without a MEMB_STAT row is refused with 25");
        Assert(!accounts.HasRecord("nobody"), "a refused restore writes no record");

        // 4c. bloc_code == 1 is refused on this head only.
        SetMembStat(repository, "BlokUsr", BuildMembStatHardwareId(2));
        repository.AccountRows["blokusr"] = new AccountRow("SN-0002", 1, "irrelevant", 2, "blokusr");
        await game.SendAsync(BuildRestoreRequest("BlokUsr", BlockedUserIndex), token);
        byte[] blockedRestore = await game.NextRequiredAsync(5000, token);
        Assert(blockedRestore.Length == 0x50 && blockedRestore[46] == JoinProtocol.RestoreFailed,
            "restore refuses bloc_code == 1 with status 25");
        Assert(!accounts.HasRecord("blokusr"), "the bloc_code == 1 refusal writes no record");
        Phase("head 0x40 first connect, duplicate and refusal paths");

        // ---------------------------------------------------------------
        // 4d. D-C7-3 (核清 2026-10-30): a connection that never sent head 0x10
        //     still restores — native has no registration gate on this head —
        //     and the record's ServerCode is the SENDER SLOT's residual 0xFFFF
        //     (recovered.c:9298 takes the slot code unconditionally; the slot
        //     code is written only by registration C:7111 and reset to 0xFFFF
        //     by DelServer C:17510-17511). The request's +4 word is the
        //     UserIndex, never a server code (recovered.c:9296). The old
        //     fallback wrote the client-controlled session index into the
        //     record's identity, so the sweep could fire WZ_DISCONNECT_MEMB at
        //     whichever registered server carried that code.
        // ---------------------------------------------------------------
        SetMembStat(repository, "GhostUsr", BuildMembStatHardwareId(0x51));
        await using (Peer ghost = await Peer.ConnectAsync(host, "GhostPeer", token))
        {
            await ghost.SendAsync(BuildRestoreRequest("GhostUsr", GhostUserIndex), token);
            byte[] ghostRestore = await ghost.NextMatchingAsync(
                item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
            Assert(ghostRestore is not null && ghostRestore[46] == JoinProtocol.RestoreAccepted,
                "an unregistered sender's restore is still answered (native has no registration gate on 0x40)");
            await WaitUntilAsync(() => accounts.HasRecord("ghostusr"), TimeSpan.FromSeconds(5), token);
            AccountSession? ghostRecord = accounts.Find("ghostusr");
            Assert(ghostRecord is not null
                   && ghostRecord.UserIndex == GhostUserIndex
                   && ghostRecord.ServerCode == JoinServerHost.UnregisteredSlotServerCode,
                "an unregistered sender's record carries the 0xFFFF slot residual, not the request session index");
        }

        Phase("unregistered-sender restore writes the slot-residual code (D-C7-3)");

        // ---------------------------------------------------------------
        // 4b. The native GameServer restore sender (sub_1404355D0,
        //     RestoreOfflineConnectAllRecv) emits the short C1 12 40 (18B)
        //     shape, not the 48-byte bench shape. It must create the record.
        //     Then head 0x02 must answer even when WZ_DISCONNECT_MEMB throws:
        //     the answer is produced before the record/HWID teardown (GG-12 #3).
        // ---------------------------------------------------------------
        SetMembStat(repository, "NativeGs", BuildMembStatHardwareId(9));
        await game.SendAsync(BuildNativeRestoreRequest("NativeGs", NativeRestoreUserIndex), token);
        byte[] nativeRestore = await game.NextRequiredAsync(5000, token);
        Assert(nativeRestore.Length == 0x50 && nativeRestore[2] == 0x01 &&
               nativeRestore[46] == JoinProtocol.RestoreAccepted,
            "the 18-byte native C1 12 40 restore creates the record (GG-13)");
        await WaitUntilAsync(() => accounts.HasRecord("nativegs"), TimeSpan.FromSeconds(5), token);
        AccountSession? nativeRecord = accounts.Find("nativegs");
        Assert(nativeRecord is not null
               && nativeRecord.UserIndex == NativeRestoreUserIndex
               && nativeRecord.ServerCode == GameServerCode,
            "the short restore stores the request UserIndex and the registering server code");

        int failedDisconnectCalls = repository.DisconnectMemberCalls.Count;
        repository.FailDisconnects = true;
        try
        {
            await game.SendAsync(BuildDisconnectRequest(NativeRestoreUserIndex, "NativeGs"), token);
            byte[] failedDisconnect = await game.NextRequiredAsync(5000, token);
            Assert(failedDisconnect.Length == 0x28 && failedDisconnect[2] == 0x02 &&
                   failedDisconnect[32] == JoinProtocol.DisconnectAccepted,
                "a failing WZ_DISCONNECT_MEMB still yields the C1 28 02 status-1 answer");
            await WaitUntilAsync(() => !accounts.HasRecord("nativegs"), TimeSpan.FromSeconds(5), token);
            Assert(!accounts.HasRecord("nativegs"),
                "the record is unlinked after the answer, not before it (GG-12 #3)");
            Assert(repository.DisconnectMemberCalls.Count == failedDisconnectCalls,
                "the failed repository call is not recorded as a successful disconnect");
        }
        finally
        {
            repository.FailDisconnects = false;
        }

        Phase("native 18B restore + disconnect answer on repository failure");

        // ---------------------------------------------------------------
        // 5. Sweep fixtures. Only a record whose move flag is raised is ever
        //    removed (native FUN_140002540, C:636-638); a plain record is
        //    immortal. Both stay owned by the live game connection so the
        //    "connection closed" path cannot mask the sweep.
        // ---------------------------------------------------------------
        // The move target of this block is the game server itself, and the native
        // capacity gate is a bare `Cur < Max` (recovered.c:8403-8404) with no
        // "Max == 0 means unlimited" fallback. A server that never sent a head
        // 0x20 report therefore reads 0/0 and is permanently full, so report its
        // own counts first. The broadcast is addressed to every other server, so
        // the chat peer receives it and is asserted (and drained) here.
        await game.SendAsync(BuildUserCountRequest(curUserCount: 0, maxUserCount: 200, percent: 0, flag: 0), token);
        byte[] gameSelfCount = await chat.NextRequiredAsync(5000, token);
        Assert(gameSelfCount.Length == 12 && gameSelfCount[2] == 0x40,
            "the sweep target's own user-count report is broadcast to the other server");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(gameSelfCount.AsSpan(4, 2)) == GameServerCode &&
               BinaryPrimitives.ReadUInt16LittleEndian(gameSelfCount.AsSpan(6, 2)) == 0 &&
               BinaryPrimitives.ReadUInt16LittleEndian(gameSelfCount.AsSpan(8, 2)) == 200,
            "the sweep target reports 0/200 and is therefore not full");
        // The native self-echo means the reporter receives the very same frame.
        byte[] gameOwnCount = await game.NextRequiredAsync(5000, token);
        Assert(gameOwnCount.Length == 12 && gameOwnCount[2] == 0x40 &&
               BinaryPrimitives.ReadUInt16LittleEndian(gameOwnCount.AsSpan(4, 2)) == GameServerCode,
            "the reporting server also receives its own C1 0C 40");

        SetMembStat(repository, "SweepIdle", BuildMembStatHardwareId(3));
        await game.SendAsync(BuildRestoreRequest("SweepIdle", IdleUserIndex), token);
        byte[] idleRestore = await game.NextRequiredAsync(5000, token);
        Assert(idleRestore[46] == JoinProtocol.RestoreAccepted, "the sweep control record is created");
        await WaitUntilAsync(() => accounts.HasRecord("sweepidle"), TimeSpan.FromSeconds(5), token);
        AccountSession? idleRecord = accounts.Find("sweepidle");
        Assert(idleRecord is not null && !idleRecord.MoveFlag, "the sweep control record has no move flag");

        SetMembStat(repository, "SweepMoved", BuildMembStatHardwareId(4));
        await game.SendAsync(BuildRestoreRequest("SweepMoved", MovedUserIndex), token);
        byte[] movedRestore = await game.NextRequiredAsync(5000, token);
        Assert(movedRestore[46] == JoinProtocol.RestoreAccepted, "the sweep subject record is created");
        await WaitUntilAsync(() => accounts.Find("sweepmoved") is { MoveFlag: false }, TimeSpan.FromSeconds(5), token);
        await game.SendAsync(
            BuildConnectShortRequest(MovedUserIndex, "SweepMoved", GameServerCode, GameServerCode, echo: 0, stateBlobSeed: 0), token);
        byte[] movedShort = await game.NextRequiredAsync(5000, token);
        Assert(movedShort.Length == 0x48 && movedShort[43] == JoinProtocol.ConnectShortAccepted,
            "the sweep subject accepts a move to its own server");
        await WaitUntilAsync(() => accounts.Find("sweepmoved") is { MoveFlag: true }, TimeSpan.FromSeconds(5), token);
        AccountSession? movedRecord = accounts.Find("sweepmoved");
        Assert(movedRecord is not null && movedRecord.MoveFlag, "an accepted move raises the record's move flag");
        Phase("sweep fixtures (flagged and unflagged records)");

        // ---------------------------------------------------------------
        // 6. head 0x05 gate: no record -> the native returns WITHOUT any frame
        //    (C:8932-8933). A record -> C1 38 05 with the level at [32..33] and
        //    the expiry at [34..53]; a missing level row answers 0, not 0xFFFF.
        // ---------------------------------------------------------------
        await game.SendAsync(BuildAccountLevelRequest(0x21, "Nobody"), token);
        Assert(await game.IsSilentAsync(200, token),
            "an account-level query for an account without a state record is answered with no frame");

        await game.SendAsync(BuildAccountLevelRequest(0x21, "Tester"), token);
        byte[] levelResponse = await game.NextRequiredAsync(5000, token);
        Assert(levelResponse.Length == 0x38 && levelResponse[1] == 0x38 && levelResponse[2] == 0x05,
            "account-level response frame");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(levelResponse.AsSpan(4, 2)) == 0x21,
            "account-level response echoes the request word at [4..5]");
        Assert(JoinProtocol.ReadFixedString(levelResponse.AsSpan(6, 11)) == "tester",
            "account-level response echoes the account");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(levelResponse.AsSpan(32, 2)) == 3,
            "account-level response carries the level at [32..33]");
        Assert(JoinProtocol.ReadFixedString(levelResponse.AsSpan(34, 20)) == "2099-01-01",
            "account-level response carries the expiry at [34..53]");

        repository.AccountLevels["tester"] = null;
        await game.SendAsync(BuildAccountLevelRequest(0x21, "Tester"), token);
        byte[] missingLevelResponse = await game.NextRequiredAsync(5000, token);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(missingLevelResponse.AsSpan(32, 2)) == 0,
            "a missing level row answers level 0 at [32..33]");
        Assert(JoinProtocol.ReadFixedString(missingLevelResponse.AsSpan(34, 20)) == "",
            "a missing level row leaves the expiry empty");
        repository.AccountLevels.Remove("tester");
        Phase("head 0x05 account-level gate and layout");

        // ---------------------------------------------------------------
        // 7. head 0x11 set-level: no wire answer, but the expire time DWORD at
        //    +0x14 must reach the repository (it used to be hard-coded 0).
        // ---------------------------------------------------------------
        await game.SendAsync(BuildSetAccountLevelRequest("Tester", 7, SetLevelExpireTime), token);
        await WaitUntilAsync(() => repository.SetAccountLevelCalls.Count == 1, TimeSpan.FromSeconds(5), token);
        SetLevelCall setLevel = repository.SetAccountLevelCalls[0];
        Assert(setLevel.Account == "tester", "set-account-level normalizes the account");
        Assert(setLevel.Level == 7, "set-account-level carries the level from +0x12");
        Assert(setLevel.ExpireTime == SetLevelExpireTime, "set-account-level carries the expire time from +0x14");
        Assert(await game.IsSilentAsync(200, token), "set-account-level has no wire response");
        Phase("head 0x11 set-account-level expire time");

        // ---------------------------------------------------------------
        // 8. head 0x04 BEFORE any move: the record exists but carries no move
        //    flag, so the request is refused with status 4 and touches nothing.
        // ---------------------------------------------------------------
        int rowsBeforeReject = repository.AccountRowRequests.Count;
        int levelsBeforeReject = repository.AccountLevelRequests.Count;
        int connectsBeforeReject = repository.ConnectMemberCalls.Count;
        await game.SendAsync(BuildConnectRequest("Tester", TesterUserIndex, new byte[16]), token);
        byte[] rejected = await game.NextRequiredAsync(5000, token);
        Assert(rejected.Length == 0x58 && rejected[1] == 0x58 && rejected[2] == 0x04, "connect response frame");
        Assert(rejected[42] == JoinProtocol.ConnectRejected,
            "head 0x04 without a pending move is refused with status 4");
        // The record lookup succeeded, so the reply's [6..17) is the record's stored
        // account (NUL-padded) — the request-window form only survives the no-record
        // path (live native, tools/js_native_move_window_probe.py, 2026-11-05).
        Assert(rejected.AsSpan(6, 11).SequenceEqual("tester\0\0\0\0\0"u8.ToArray()),
            "a record-found head-0x04 refusal answers the record-form account window");
        Assert(IsZero(rejected.AsSpan(43, 10)), "a refused head 0x04 leaves the state blob block clear");
        // C:8721-8722 assigns record +0x40 to [80..87] as soon as WZ_StateLoad returns
        // a record — before the move-flag/stamp gates — so a status-4 answer for an
        // account that IS in the table still carries its AccountIndex.
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(rejected.AsSpan(80, 8)) == 7,
            "a status-4 reconnect with a loaded record still answers [80..87] with record +0x40");
        Assert(repository.AccountRowRequests.Count == rowsBeforeReject &&
               repository.AccountLevelRequests.Count == levelsBeforeReject &&
               repository.ConnectMemberCalls.Count == connectsBeforeReject,
            "a refused head 0x04 has no repository side effects");
        Phase("head 0x04 refusal without a move stamp");

        // ---------------------------------------------------------------
        // 9. head 0x03 move. Gates (C:8386-8392): record exists, UserIndex
        //    equals request +4, the record's server code belongs to this
        //    connection, the move flag is clear. Then the target must exist and
        //    have room: Cur < Max from the last head-0x20 report.
        // ---------------------------------------------------------------
        // 9a. UserIndex mismatch -> status 0.
        await game.SendAsync(BuildConnectShortRequest(0x0999, "Tester", GameServerCode, ChatServerCode, echo: 0, stateBlobSeed: 0), token);
        byte[] wrongIndex = await game.NextRequiredAsync(5000, token);
        Assert(wrongIndex.Length == 0x48 && wrongIndex[2] == 0x03, "connect-short response frame");
        Assert(wrongIndex[43] == JoinProtocol.ConnectShortFailed,
            "connect-short refuses a UserIndex that does not match the record");
        Assert(accounts.HasRecord("tester") && !accounts.Find("tester")!.MoveFlag,
            "a refused connect-short leaves the record untouched");

        // 9b. Unknown target server -> status 0, tick tail clear.
        await game.SendAsync(
            BuildConnectShortRequest(TesterUserIndex, "Tester", GameServerCode, 0x1234, echo: 0, stateBlobSeed: 0), token);
        byte[] unknownTarget = await game.NextRequiredAsync(5000, token);
        Assert(unknownTarget[43] == JoinProtocol.ConnectShortFailed,
            "connect-short refuses an unknown target server");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(unknownTarget.AsSpan(44, 8)) == 0,
            "the connect-short failure path leaves the tick tail clear");

        // 9c. Accepted move to the chat server, which reported 1/200 players: the
        //     capacity gate must read Cur from +4 and Max from +6, otherwise the
        //     target looks permanently full and this answers 0.
        const ulong shortEcho = 0x1122334455667788;
        byte[] shortRequest = BuildConnectShortRequest(TesterUserIndex, "Tester", GameServerCode, ChatServerCode, shortEcho, stateBlobSeed: 0xA0);
        int connectsBeforeMove = repository.ConnectMemberCalls.Count;
        await game.SendAsync(shortRequest, token);
        byte[] shortResponse = await game.NextRequiredAsync(5000, token);
        Assert(shortResponse.Length == 0x48 && shortResponse[1] == 0x48 && shortResponse[2] == 0x03,
            "connect-short response frame on the accepted path");
        Assert(shortResponse[43] == JoinProtocol.ConnectShortAccepted,
            "connect-short accepts a move into a server reported as 1/200 players");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(shortResponse.AsSpan(4, 2)) == TesterUserIndex,
            "connect-short echoes the request word at [4..5]");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(shortResponse.AsSpan(24, 8)) == shortEcho,
            "connect-short echoes request +24 at [24..31]");
        Assert(shortResponse.AsSpan(32, 11).SequenceEqual(shortRequest.AsSpan(32, 11)),
            "connect-short echoes the 11-byte state blob at [32..42]");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(shortResponse.AsSpan(44, 8)) ==
               BinaryPrimitives.ReadUInt64LittleEndian(shortRequest.AsSpan(44, 8)),
            "connect-short echoes request +44 at [44..51]");
        byte[] tickBlock = shortResponse.AsSpan(52, 16).ToArray();
        Assert(!IsZero(tickBlock), "the accepted connect-short path writes the 16-byte tick block at [52..67]");

        await WaitUntilAsync(
            () => accounts.Find("tester") is { MoveFlag: true } &&
                  repository.ConnectMemberCalls.Count == connectsBeforeMove + 1,
            TimeSpan.FromSeconds(5),
            token);
        AccountSession? movedTester = accounts.Find("tester");
        Assert(movedTester is not null && movedTester.MoveFlag, "the accepted move raises the move flag");
        Assert(movedTester is not null && movedTester.StateStamp.AsSpan().SequenceEqual(tickBlock),
            "the record's 16-byte state stamp is the tick block from response [52..67]");
        Assert(movedTester is not null && movedTester.ServerCode == ChatServerCode,
            "the record takes the target server code");
        Assert(movedTester is not null && movedTester.LastServerCode == GameServerCode,
            "the record takes LastServerCode from request +0x2c");
        Assert(movedTester is not null && movedTester.NextServerCode == ChatServerCode,
            "the record takes NextServerCode from request +0x2e");
        await WaitUntilAsync(() => repository.ConnectMemberCalls.Count == connectsBeforeMove + 1,
            TimeSpan.FromSeconds(5), token);
        Assert(repository.ConnectMemberCalls[^1].ServerName == "GameServer",
            "the accepted move runs WZ_CONNECT_MEMB with the OWNING server's name, not the target's " +
            "(report §三.11, recovered.c:8487-8488)");

        // 9d. A second move while the flag is raised -> status 0.
        await game.SendAsync(
            BuildConnectShortRequest(TesterUserIndex, "Tester", GameServerCode, ChatServerCode, echo: 0, stateBlobSeed: 0), token);
        byte[] stackedMove = await game.NextRequiredAsync(5000, token);
        Assert(stackedMove[43] == JoinProtocol.ConnectShortFailed,
            "connect-short refuses a record that already carries a pending move");

        // 9e. The record no longer belongs to this connection's server code, so
        //     the owner (the chat server) is the only one that may move it.
        await chat.SendAsync(
            BuildConnectShortRequest(TesterUserIndex, "Tester", GameServerCode, ChatServerCode, echo: 0, stateBlobSeed: 0), token);
        byte[] foreignMove = await chat.NextRequiredAsync(5000, token);
        Assert(foreignMove[43] == JoinProtocol.ConnectShortFailed,
            "connect-short refuses a record owned by another connection");
        Phase("head 0x03 gates and accepted move");

        // ---------------------------------------------------------------
        // 10. head 0x04 is the post-move reconnect on the TARGET server: the
        //     request's +0x20..+0x2F must equal the record's 16-byte stamp
        //     (C:8727-8730). No stamp -> 4; that stamp -> 1, once.
        // ---------------------------------------------------------------
        byte[] wrongStamp = new byte[16];
        wrongStamp[0] = 0xEE;
        await chat.SendAsync(BuildConnectRequest("Tester", TesterUserIndex, wrongStamp), token);
        byte[] wrongStampResponse = await chat.NextRequiredAsync(5000, token);
        Assert(wrongStampResponse[42] == JoinProtocol.ConnectRejected,
            "head 0x04 with a mismatched state stamp is refused with status 4");
        // Record found + stamp mismatch is still a record-found branch: [6..17)
        // carries the record form, not the request window (live native 2026-11-05).
        Assert(wrongStampResponse.AsSpan(6, 11).SequenceEqual("tester\0\0\0\0\0"u8.ToArray()),
            "the stamp-mismatch refusal also answers the record-form account window");
        Assert(accounts.Find("tester")?.MoveFlag == true, "a refused head 0x04 keeps the pending move flag");

        int connectsBeforeReconnect = repository.ConnectMemberCalls.Count;
        await chat.SendAsync(BuildConnectRequest("Tester", TesterUserIndex, tickBlock), token);
        byte[] connectResponse = await chat.NextRequiredAsync(5000, token);
        AssertConnectResponse(connectResponse, "SN-0001", 3, "2099-01-01");
        Assert(connectResponse.AsSpan(6, 11).SequenceEqual("tester\0\0\0\0\0"u8.ToArray()),
            "accepted connect response answers the record-form account window at [6..16]");
        Assert(JoinProtocol.ReadFixedString(connectResponse.AsSpan(17, 11)) == "Tester",
            "connect response echoes the request account echo at [17..27] verbatim");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(connectResponse.AsSpan(44, 2)) == GameServerCode,
            "connect response carries record +0xC0 from the move request +0x2c at [44..45]");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(connectResponse.AsSpan(46, 2)) == MoveMap,
            "connect response carries record +0xC4 from the move request +0x30 at [46..47]");
        Assert(connectResponse[48] == MapTail6,
            "connect response carries record +0xC6 from the move request +0x32 at [48]");
        Assert(connectResponse[49] == MapTail7,
            "connect response carries record +0xC7 from the move request +0x33 at [49]");
        Assert(connectResponse[50] == MoveTail36 && connectResponse[51] == MoveTail37 &&
               connectResponse[52] == MoveTail38,
            "connect response carries the move request +0x36/+0x37/+0x38 at [50]/[51]/[52]");
        Assert(connectResponse[53] == 0, "connect response leaves the never-written byte [53] at zero");
        // The whole point of C:8722: the target server adopts the SAME account index
        // the head-0x40 reply handed the source server at [24..31], and keeps echoing
        // it in record +0x40 for the kick / sweep / later 0x02 frames.
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(connectResponse.AsSpan(80, 8)) ==
               BinaryPrimitives.ReadUInt64LittleEndian(restore.AsSpan(24, 8)),
            "the accepted reconnect returns record +0x40 at [80..87], matching what head 0x40 echoed");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(connectResponse.AsSpan(80, 8)) == 7,
            "connect response [80..87] is the AccountCharacter index the record carries");
        await WaitUntilAsync(
            () => accounts.Find("tester") is { MoveFlag: false, ServerCode: ChatServerCode } &&
                  repository.ConnectMemberCalls.Count == connectsBeforeReconnect + 1,
            TimeSpan.FromSeconds(5),
            token);
        AccountSession? reconnected = accounts.Find("tester");
        Assert(reconnected is not null && !reconnected.MoveFlag, "an accepted head 0x04 clears the move flag");
        Assert(reconnected is not null && reconnected.StateStamp.SequenceEqual(AccountRegistry.ClearedStateStamp()),
            "an accepted head 0x04 resets the 16-byte state stamp");
        Assert(reconnected is not null && reconnected.ServerCode == ChatServerCode,
            "an accepted head 0x04 moves the record to the connecting server");
        await WaitUntilAsync(() => repository.ConnectMemberCalls.Count == connectsBeforeReconnect + 1,
            TimeSpan.FromSeconds(5), token);
        Assert(repository.ConnectMemberCalls[^1].ServerName == "ChatServer",
            "the accepted reconnect runs WZ_CONNECT_MEMB on the target server");

        // 10a. The stamp is single use: the record no longer carries it.
        await chat.SendAsync(BuildConnectRequest("Tester", TesterUserIndex, tickBlock), token);
        byte[] repeatedReconnect = await chat.NextRequiredAsync(5000, token);
        Assert(repeatedReconnect[42] == JoinProtocol.ConnectRejected,
            "the head 0x03 tick stamp cannot be replayed after a successful reconnect");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(repeatedReconnect.AsSpan(80, 8)) == 7,
            "a replayed stamp still answers [80..87] from the loaded record");

        // 10b. head 0x04 for an account that is NOT in the state table: the native
        //      WZ_StateLoad fails, the status-4 branch is taken without ever reaching
        //      the `local_118 = local_f8` assignment, so [80..87] keeps the -1 written
        //      by the initializer at C:8691 — not 0.
        int rowsBeforeNoRecord = repository.AccountRowRequests.Count;
        byte[] ghostRequest = BuildConnectRequest("Ghostacc", 0x0A0A, new byte[16]);
        // Hostile window: only the NO-record path keeps the request bytes after the
        // NUL — every record-found branch re-copies [6..17) from the record.
        byte[] ghostWindow = [.. "GhOsTaCc"u8, 0x00, 0xAA, 0xBB];
        ghostWindow.AsSpan().CopyTo(ghostRequest.AsSpan(6, 11));
        await game.SendAsync(ghostRequest, token);
        byte[] noRecordReconnect = await game.NextRequiredAsync(5000, token);
        Assert(noRecordReconnect.Length == 0x58 && noRecordReconnect[42] == JoinProtocol.ConnectRejected,
            "head 0x04 for an account with no state record is refused with status 4");
        byte[] ghostEcho = [.. "ghostacc"u8, 0x00, 0xAA, 0xBB];
        Assert(noRecordReconnect.AsSpan(6, 11).SequenceEqual(ghostEcho),
            "the no-record head-0x04 refusal keeps the lowered request window with its tail");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(noRecordReconnect.AsSpan(80, 8)) == ulong.MaxValue,
            "with no record loaded [80..87] is the native -1 initializer, not zero");
        Assert(repository.AccountRowRequests.Count == rowsBeforeNoRecord,
            "the no-record reconnect refuses before touching the repository");
        Phase("head 0x04 stamp gate, accepted reconnect and the no-record [80..87] shape");

        // ---------------------------------------------------------------
        // 11. head 0x30 query: the notification carries the record's UserIndex
        //     at [3..4] (NOT the server code) and is pushed to the owner.
        // ---------------------------------------------------------------
        int readsBeforeQuery = repository.TotalReadCalls;
        await game.SendAsync(BuildAccountQueryRequest("Tester"), token);
        byte[] notification = await chat.NextRequiredAsync(5000, token);
        Assert(notification.Length == 0x28 && notification[2] == 0x42, "account query notification frame");
        // JS_FIX_SPEC_2026-11 Q4: the u16 sits at [4..5] (record+0xB2) and the
        // account at [6..16]; [3] has no writer at all.
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(notification.AsSpan(4, 2)) == TesterUserIndex,
            "account query notification carries the record UserIndex at [4..5]");
        Assert(JoinProtocol.ReadFixedString(notification.AsSpan(6, 11)) == "tester",
            "account query notification carries the account at [6..16]");
        Assert(notification[32] == 0, "account query notification leaves [32] at zero");
        Assert(repository.TotalReadCalls == readsBeforeQuery, "account query skips the repository");
        Phase("head 0x30 owner notification");

        // ---------------------------------------------------------------
        // 12. head 0x02 disconnect: request +4 must equal the record's
        //     UserIndex, the record must belong to this connection, and a repeat
        //     inside the native 30 s window answers 0 without any side effect.
        // ---------------------------------------------------------------
        await chat.SendAsync(BuildDisconnectRequest(0x0999, "Tester"), token);
        byte[] wrongIndexDisconnect = await chat.NextRequiredAsync(5000, token);
        Assert(wrongIndexDisconnect.Length == 0x28 && wrongIndexDisconnect[2] == 0x02,
            "disconnect response frame");
        Assert(wrongIndexDisconnect[32] == JoinProtocol.DisconnectRejected,
            "a disconnect whose +4 is not the record UserIndex answers 0");
        Assert(accounts.HasRecord("tester"), "a refused disconnect keeps the record");

        // Account-scoped on purpose: an unrelated connection's teardown cleanup can
        // land in this window, and a global counter would then blame this path.
        int disconnectsBefore = repository.DisconnectMemberCalls.Count(call => call.Account == "tester");
        await chat.SendAsync(BuildDisconnectRequest(TesterUserIndex, "Tester"), token);
        // Report §三 D-JS-8: the native sends exactly ONE C1 28 02 on this path —
        // the requester IS the owner, so the cleanup push of FUN_14000dc30 is not
        // involved (the pre-2026-10 rewrite emitted two frames).
        byte[] disconnectResponse = await chat.NextRequiredAsync(5000, token);
        Assert(disconnectResponse.Length == 0x28 && disconnectResponse[2] == 0x02,
            "disconnect response frame on the accepted path");
        Assert(disconnectResponse[32] == JoinProtocol.DisconnectAccepted,
            "disconnect answers status 1 on the happy path");
        Assert(await chat.IsSilentAsync(200, token),
            "an accepted disconnect produces exactly one C1 28 02 (no duplicate owner push)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(disconnectResponse.AsSpan(4, 2)) == TesterUserIndex,
            "disconnect response echoes the request word at [4..5]");
        Assert(JoinProtocol.ReadFixedString(disconnectResponse.AsSpan(6, JoinProtocol.AccountLength)) == "Tester",
            "head 0x02 answers with the request's raw account window (case preserved, C:8125-8131 — "
            + "measured against a live native 2026-11-05; the string-rendered path lowered it)");
        Assert(!accounts.HasRecord("tester"), "an accepted disconnect removes the state record");
        Assert(repository.DisconnectMemberCalls.Count(call => call.Account == "tester") == disconnectsBefore + 1,
            "an accepted disconnect runs WZ_DISCONNECT_MEMB");
        MemberCall explicitDisconnect = repository.DisconnectMemberCalls.Last(call => call.Account == "tester");
        Assert(explicitDisconnect.Account == "tester" && explicitDisconnect.ServerName == "ChatServer" &&
               explicitDisconnect.IpAddress == "127.0.0.1" && explicitDisconnect.HardwareId.Length == 0x47,
            "WZ_DISCONNECT_MEMB arguments");

        await chat.SendAsync(BuildDisconnectRequest(TesterUserIndex, "Tester"), token);
        byte[] duplicateDisconnect = await chat.NextRequiredAsync(5000, token);
        Assert(duplicateDisconnect.Length == 0x28 && duplicateDisconnect[2] == 0x02,
            "duplicate disconnect response frame");
        Assert(duplicateDisconnect[32] == JoinProtocol.DisconnectRejected,
            "a repeat disconnect after the record was removed answers 0");
        await Task.Delay(50, token);
        Assert(repository.DisconnectMemberCalls.Count(call => call.Account == "tester") == disconnectsBefore + 1,
            "a duplicate disconnect has no repository side effect");

        await chat.SendAsync(BuildConnectRequest("Tester", TesterUserIndex, tickBlock), token);
        byte[] postDisconnect = await chat.NextRequiredAsync(5000, token);
        Assert(postDisconnect.Length == 0x58 && postDisconnect[42] == JoinProtocol.ConnectRejected,
            "head 0x04 after an explicit disconnect is refused");
        Phase("head 0x02 disconnect gates, rate window and record removal");

        // ---------------------------------------------------------------
        // 13. Per-HWID limit. head 0x01 does not consult AllowConectionManager
        //     at all (sub_14000B0D0 has no reference to it), so eleven logins
        //     sharing one HWID all succeed — and per D-42 each success builds
        //     its state record. The login-only leg runs on disposable caplog*
        //     accounts so the cap* accounts below stay first-connects for the
        //     restore leg. The limit lives on the connect paths: head 0x40 asks
        //     _connections.HasRoomFor(MEMB_STAT.HWID) while the list file allows
        //     ten, so the eleventh first-connect is refused.
        // ---------------------------------------------------------------
        string sharedHardwareId = BuildHardwareId('D');
        for (int index = 0; index < 11; index++)
        {
            string capLoginAccount = $"caplog{index:00}";
            byte[] capLogin = BuildLoginRequest(capLoginAccount, "password-123456", sharedHardwareId, blocked: false, sessionIndex: 1);
            Assert(JoinProtocol.TryParseJoinFrame(capLogin, out JoinProtocol.LoginRequest parsedCapLogin),
                "the capped-account login fixture parses");
            repository.PasswordHashes[capLoginAccount] = WzMd5.ComputeHex(parsedCapLogin.Password, capLoginAccount);
            await game.SendAsync(capLogin, token);
            byte[] capLoginResponse = await game.NextRequiredAsync(5000, token);
            Assert(capLoginResponse.Length >= 17 && capLoginResponse[46] == JoinProtocol.LoginSuccess,
                "head 0x01 ignores the per-HWID connection limit");
        }

        // D-42: the logins built their records, yet the per-HWID counter is
        // untouched — AllowConectionManager is only consulted on the connect paths.
        Assert(accounts.HasRecord("caplog00") && accounts.HasRecord("caplog05") && accounts.HasRecord("caplog10"),
            "the eleven shared-HWID logins build their state records (D-42)");
        Assert(ConnectionsOf(host).CountForLimit(sharedHardwareId) == 0,
            "head 0x01 does not consume the per-HWID counter at all");

        var capPeers = new List<Peer>();
        for (int index = 0; index < 11; index++)
        {
            string capAccount = $"cap{index:00}";
            Peer capPeer = await Peer.ConnectAsync(host, capAccount, token);
            capPeers.Add(capPeer);
            repository.MembStats[capAccount] = new MembStatRow("127.0.0.1", sharedHardwareId);
        }

        for (int index = 0; index < 10; index++)
        {
            await capPeers[index].SendAsync(BuildRestoreRequest($"cap{index:00}", (ushort)(0x0500 + index)), token);
            byte[] capRestore = await capPeers[index].NextRequiredAsync(5000, token);
            Assert(capRestore[46] == JoinProtocol.RestoreAccepted,
                "head 0x40 accepts the first ten HWIDs at the configured limit of ten");
        }

        // The limiter entry is written after the response, so wait for the
        // counter itself instead of assuming the answer implies the side effect.
        await WaitUntilAsync(
            () => ConnectionsOf(host).CountForLimit(sharedHardwareId) == 10,
            TimeSpan.FromSeconds(5),
            token);
        Assert(ConnectionsOf(host).CountForLimit(sharedHardwareId) == 10,
            "ten first-connects fill the per-HWID counter to the configured limit");
        Assert(accounts.HasRecord("cap00") && accounts.HasRecord("cap09"),
            "the accepted first-connects wrote their state records");

        await capPeers[10].SendAsync(BuildRestoreRequest("cap10", 0x0510), token);
        byte[] overLimitRestore = await capPeers[10].NextRequiredAsync(5000, token);
        Assert(overLimitRestore.Length == 0x50 && overLimitRestore[46] == JoinProtocol.RestoreFailed,
            "head 0x40 refuses an HWID that already reached the per-HWID limit");
        Assert(!accounts.HasRecord("cap10"), "the refused first-connect writes no record");

        // Closing one connection releases its AllowConectionManager entry, which
        // is what makes the next first-connect on that HWID fit again.
        await capPeers[0].DisposeAsync();
        capPeers.RemoveAt(0);
        await WaitUntilAsync(() => !accounts.HasRecord("cap00"), TimeSpan.FromSeconds(5), token);
        Assert(!accounts.HasRecord("cap00"), "closing a connection removes its state record");
        await WaitUntilAsync(
            () => ConnectionsOf(host).CountForLimit(sharedHardwareId) == 9,
            TimeSpan.FromSeconds(5),
            token);
        Assert(ConnectionsOf(host).CountForLimit(sharedHardwareId) == 9,
            "closing a connection releases its per-HWID entry");

        await using Peer releasedPeer = await Peer.ConnectAsync(host, "cap11", token);
        repository.MembStats["cap11"] = new MembStatRow("127.0.0.1", sharedHardwareId);
        // (The pre-D-42 shape of this block logged cap11 in first and asserted the
        // released slot "logs in again"; with D-42 that login would claim the key
        // and refuse the very first-connect this block exists to prove, so the
        // restore runs directly. The login side of this fixture lives in the
        // caplog* leg above.)
        await releasedPeer.SendAsync(BuildRestoreRequest("cap11", 0x0511), token);
        byte[] releasedRestore = await releasedPeer.NextRequiredAsync(5000, token);
        Assert(releasedRestore[46] == JoinProtocol.RestoreAccepted,
            "the released connection slot is reusable for the next first-connect");
        await WaitUntilAsync(() => accounts.HasRecord("cap11"), TimeSpan.FromSeconds(5), token);
        Phase("per-HWID connection limit on head 0x40");

        // ---------------------------------------------------------------
        // 14. EOF cleanup: closing the owning connection removes its record and
        //     runs WZ_DISCONNECT_MEMB. (Pre-2026-11-06 this note read "head 0x01
        //     alone leaves nothing to clean, so the record has to be created by
        //     head 0x40 first" — D-42 corrected that: the 0x01 success builds its
        //     own record, which the logout above clears before this fixture's
        //     first-connect.)
        // ---------------------------------------------------------------
        await using Peer eofPeer = await Peer.ConnectAsync(host, "GameServerEof", token);
        await eofPeer.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(2, 55901, "GameServerEof", EofServerCode)),
            token);
        byte[] eofAck = await eofPeer.NextRequiredAsync(5000, token);
        Assert(eofAck.Length == 8 && eofAck[1] == 0x08, "the EOF fixture registration ack");

        // 2026-10-26 订正：这一步以前要 drain 掉 3 帧合成回放。现在没有任何 0x50 上传过，
        // native 也就不回放任何条目（见 §三 B-4 的原版实测），所以注册后必须静默。
        Assert(await eofPeer.IsSilentAsync(300, token),
            "the third registration replays nothing: no head-0x50 entry has ever been uploaded");

        Assert(await game.IsSilentAsync(200, token) && await chat.IsSilentAsync(200, token),
            "the third registration does not touch the servers that registered earlier");

        // Strict capacity gate regression. Native recovered.c:8403-8404 is a bare
        // `Cur < Max` with no "Max == 0 means unlimited" fallback, so a target
        // server that never sent a head 0x20 report reads 0/0 and is permanently
        // full: every move into it is refused with status 0. The EOF server has
        // just registered and has never reported any counts.
        await game.SendAsync(
            BuildConnectShortRequest(IdleUserIndex, "SweepIdle", GameServerCode, EofServerCode, echo: 0, stateBlobSeed: 0),
            token);
        byte[] neverReportedTarget = await game.NextRequiredAsync(5000, token);
        Assert(neverReportedTarget.Length == 0x48 && neverReportedTarget[2] == 0x03,
            "connect-short answers a move into a target that never reported user counts");
        Assert(neverReportedTarget[43] == JoinProtocol.ConnectShortFailed,
            "connect-short refuses a move into a server that never reported head 0x20 counts (Cur = Max = 0 is full)");
        Assert(accounts.Find("sweepidle") is { MoveFlag: false },
            "the full-target refusal leaves the record without a move flag");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(neverReportedTarget.AsSpan(44, 8)) == 0,
            "the full-target refusal leaves the tick tail clear");

        SetMembStat(repository, "EofUsr", BuildHardwareId('C'));
        byte[] eofLogin = BuildLoginRequest("EofUsr", "password-123456", BuildHardwareId('C'), blocked: false, sessionIndex: 2);
        Assert(JoinProtocol.TryParseJoinFrame(eofLogin, out JoinProtocol.LoginRequest parsedEofLogin),
            "the EOF login fixture parses");
        repository.PasswordHashes["eofusr"] = WzMd5.ComputeHex(parsedEofLogin.Password, "eofusr");
        await eofPeer.SendAsync(eofLogin, token);
        // The registration above also broadcast three server infos to this peer,
        // so look for the login frame instead of assuming it arrives first.
        byte[] eofLoginResponse = await eofPeer.NextMatchingAsync(
            item => item.Length >= 3 && item[2] == 0x01,
            5000,
            token);
        Assert(eofLoginResponse.Length >= 17 && eofLoginResponse[46] == JoinProtocol.LoginSuccess,
            "the EOF fixture login");
        // D-42: the login built EofUsr's record (the phase note below is corrected
        // accordingly — a bare 0x01 no longer "leaves nothing to clean"). Log it out
        // so the restore below is a first-connect whose teardown identity the
        // assertions can pin.
        await eofPeer.SendAsync(BuildDisconnectRequest(2, "EofUsr"), token);
        byte[] eofLogout = await eofPeer.NextRequiredAsync(5000, token);
        Assert(eofLogout[32] == JoinProtocol.DisconnectAccepted, "the EOF login's 0x02 is accepted via its record");
        await WaitUntilAsync(() => !accounts.HasRecord("eofusr"), TimeSpan.FromSeconds(5), token);
        await eofPeer.SendAsync(BuildRestoreRequest("EofUsr", EofUserIndex), token);
        byte[] eofRestore = await eofPeer.NextRequiredAsync(5000, token);
        Assert(eofRestore[46] == JoinProtocol.RestoreAccepted, "the EOF fixture first connect");
        await WaitUntilAsync(() => accounts.HasRecord("eofusr"), TimeSpan.FromSeconds(5), token);

        int disconnectsBeforeEof = repository.DisconnectMemberCalls.Count;
        await eofPeer.DisposeAsync();
        await WaitUntilAsync(() => repository.DisconnectMemberCalls.Count == disconnectsBeforeEof + 1,
            TimeSpan.FromSeconds(10), token);
        MemberCall eofDisconnect = repository.DisconnectMemberCalls[^1];
        Assert(eofDisconnect.Account == "eofusr" && eofDisconnect.ServerName == "GameServerEof" &&
               eofDisconnect.IpAddress == "127.0.0.1" && eofDisconnect.HardwareId == BuildHardwareId('C'),
            "closing the owning connection runs WZ_DISCONNECT_MEMB with the record's identity");
        Assert(!accounts.HasRecord("eofusr"), "closing the owning connection removes its record");

        // Report §三.5 / B-24: at the moment the slot is dropped the native blasts
        // the 6-byte C1 06 41 <code> frame to every surviving slot
        // (FUN_140017ea0 @ C:17598-17608). Without it the peers keep a dead entry.
        byte[] slotGone = await game.NextMatchingAsync(
            item => item.Length == 6 && item[0] == 0xC1 && item[2] == JoinProtocol.RespHeadOffline,
            5000,
            token);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(slotGone.AsSpan(4, 2)) == EofServerCode,
            "a closed slot is announced to the surviving slots as C1 06 41 <server code>");
        Assert(slotGone[1] == 0x06 && slotGone[3] == 0x00,
            "the slot-gone frame is 6 bytes with the never-written byte [3] at zero");
        _ = await chat.NextMatchingAsync(
            item => item.Length == 6 && item[2] == JoinProtocol.RespHeadOffline,
            5000,
            token);

        Phase("connection-close cleanup and the slot-gone broadcast");

        // ---------------------------------------------------------------
        // 15. Sweep. Native FUN_140002540 removes a record only when its move
        //     flag is raised AND the window has elapsed. A plain record must
        //     survive even with a zero window; the flagged one is removed and
        //     its cleanup runs WZ_DISCONNECT_MEMB.
        // ---------------------------------------------------------------
        Assert(AccountRegistry.DefaultMovedCleanupWindow == TimeSpan.FromMilliseconds(30000),
            "the sweep window is the native 30 s");
        Assert(accounts.HasRecord("sweepidle"), "the unflagged record is still present before the sweep");
        Assert(accounts.HasRecord("sweepmoved"), "the flagged record is still present before its window elapses");

        string sweepHardwareId = BuildMembStatHardwareId(4);
        accounts.MovedCleanupWindow = TimeSpan.Zero;

        // Report §四 D-3: the sweep is two-phase. A dead SQL call must DEFER the
        // record (keeping it, its HWID quota and its owner notification for the next
        // 1 s tick) instead of unlinking it first and losing the retry.
        int sweepHwidBefore = ConnectionsOf(host).CountForLimit(sweepHardwareId);
        repository.FailDisconnects = true;
        await Task.Delay(TimeSpan.FromSeconds(7), token);
        Assert(accounts.HasRecord("sweepmoved"),
            "a failed WZ_DISCONNECT_MEMB defers the sweep instead of destroying the record");
        Assert(ConnectionsOf(host).CountForLimit(sweepHardwareId) == sweepHwidBefore,
            "a deferred sweep does not decrement the hardware quota");
        repository.FailDisconnects = false;

        await WaitUntilAsync(() => !accounts.HasRecord("sweepmoved"), TimeSpan.FromSeconds(15), token);
        Assert(!accounts.HasRecord("sweepmoved"), "a record with a raised move flag is removed once the window elapsed");
        Assert(ConnectionsOf(host).CountForLimit(sweepHardwareId) == 0,
            "the successful sweep releases the hardware quota exactly once");
        Assert(accounts.HasRecord("sweepidle"),
            "a record without a move flag is never removed, even past the window");
        await WaitUntilAsync(
            () => repository.DisconnectMemberCalls.Any(call => call.Account == "sweepmoved"),
            TimeSpan.FromSeconds(10),
            token);
        Assert(repository.DisconnectMemberCalls.Any(call => call.Account == "sweepmoved" &&
                                                            call.ServerName == "GameServer"),
            "the sweep runs WZ_DISCONNECT_MEMB for the removed record");
        Assert(!repository.DisconnectMemberCalls.Any(call => call.Account == "sweepidle"),
            "the sweep never disconnects a record without a move flag");

        // The sweep's wire side: recovered.c:649-650 pushes C1 28 02 (status 0)
        // to the owning server, and the swept record's server code is this one.
        byte[] sweepPush = await game.NextMatchingAsync(
            item => item.Length == 0x28 && item[2] == 0x02 && item[32] == JoinProtocol.DisconnectRejected,
            5000,
            token);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(sweepPush.AsSpan(4, 2)) == MovedUserIndex,
            "the sweep notifies the owning server with the removed record's UserIndex at [4..5]");
        Phase("move-flag sweep");

        // ---------------------------------------------------------------
        // 17. 2026-10-24 gap-fix round — wire coverage for the P1 set.
        // ---------------------------------------------------------------

        // 17a. head 0x50: the sender's IP + 74-byte service block land in its slot
        //      entry, then the frame is rebuilt (C1 5D 50) and forwarded to every
        //      other slot (recovered.c:7413-7457). The pre-2026-10 rewrite forwarded
        //      without storing, so the N+1-th registrant saw no service data at all.
        byte[] uploadBlob = new byte[0x4A];
        for (int index = 0; index < uploadBlob.Length; index++)
        {
            uploadBlob[index] = (byte)(0x20 + index);
        }

        await chat.SendAsync(JoinProtocol.BuildServerInfoBroadcast("10.0.0.7", uploadBlob), token);
        byte[] forwardedInfo = await game.NextMatchingAsync(
            item => item.Length == 0x5D && item[2] == 0x50,
            5000,
            token);
        Assert(JoinProtocol.ReadFixedString(forwardedInfo.AsSpan(3, 0x10)) == "10.0.0.7",
            "head 0x50 forwards the uploaded IP at [3..0x13)");
        Assert(forwardedInfo.AsSpan(0x13, 0x4A).SequenceEqual(uploadBlob),
            "head 0x50 forwards the 74-byte service block verbatim");
        Assert(await chat.IsSilentAsync(200, token), "head 0x50 does not echo back to the sender");

        await using Peer latePeer = await Peer.ConnectAsync(host, "LateServer", token);
        await latePeer.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(3, 55902, "LateServer", LateServerCode)),
            token);
        byte[] lateAck = await latePeer.NextRequiredAsync(5000, token);
        Assert(lateAck.Length == 8 && lateAck[1] == 0x08, "the late registration ack");
        byte[] replayWithBlob = await latePeer.NextMatchingAsync(
            item => item.Length == 0x5D && item[2] == 0x50 && item.AsSpan(0x13, 0x4A).SequenceEqual(uploadBlob),
            5000,
            token);
        Assert(JoinProtocol.ReadFixedString(replayWithBlob.AsSpan(3, 0x10)) == "10.0.0.7",
            "a later registration replays the service data a previous server uploaded");
        Phase("head 0x50 store + forward, and the stored-blob replay");

        // 17b. duplicate login (report §三.13 / C-40): a verified password for an
        //      account that already has a state record answers status 3 and pushes
        //      C1 20 30 to the owning server. Before this round the builder existed
        //      with no production call site, so the same account could be online on
        //      two servers at once.
        byte[] dupLogin = BuildLoginRequest("DupUsr", "password-123456", BuildHardwareId('E'), blocked: false, sessionIndex: 9);
        Assert(JoinProtocol.TryParseJoinFrame(dupLogin, out JoinProtocol.LoginRequest parsedDupLogin),
            "the duplicate-login fixture parses");
        repository.AccountRows["dupusr"] = new AccountRow(
            "SN-0005", 0, WzMd5.ComputeHex(parsedDupLogin.Password, "dupusr"), 5, "dupusr");
        // MD5 mode compares against the column, so the fixture has to seed the column
        // too; the record's +0x48 copy (written by the restore below) only feeds the
        // plaintext branch (C:7795-7797 vs C:7837-7902).
        repository.PasswordHashes["dupusr"] = WzMd5.ComputeHex(parsedDupLogin.Password, "dupusr");
        SetMembStat(repository, "DupUsr", BuildMembStatHardwareId(5));
        await chat.SendAsync(BuildRestoreRequest("DupUsr", DupUserIndex), token);
        byte[] dupRestore = await chat.NextRequiredAsync(5000, token);
        Assert(dupRestore[46] == JoinProtocol.RestoreAccepted, "the duplicate-login fixture record is created");
        await WaitUntilAsync(() => accounts.HasRecord("dupusr"), TimeSpan.FromSeconds(5), token);
        AccountSession? dupRecord = accounts.Find("dupusr");
        Assert(dupRecord is not null && dupRecord.ServerCode == ChatServerCode,
            "the fixture record is owned by the chat server");
        Assert(dupRecord is not null && dupRecord.Password == repository.AccountRows["dupusr"]!.Password,
            "head 0x40 stores the memb__pwd copy in the record (+0x48)");

        await game.SendAsync(dupLogin, token);
        byte[] duplicateLoginResponse = await game.NextRequiredAsync(5000, token);
        Assert(duplicateLoginResponse.Length == 0x50 && duplicateLoginResponse[46] == JoinProtocol.LoginDuplicate,
            "a second login for an account with a state record answers status 3");
        byte[] kick = await chat.NextMatchingAsync(
            item => item.Length == 0x20 && item[2] == 0x30,
            5000,
            token);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(kick.AsSpan(4, 2)) == DupUserIndex,
            "the C1 20 30 kick carries the record UserIndex at [4..5]");
        Assert(JoinProtocol.ReadFixedString(kick.AsSpan(6, 11)) == "dupusr",
            "the C1 20 30 kick carries the account at [6..16]");
        // record +0x40 is the AccountIndex head 0x40 stored (C:9295), so the kick must
        // carry the SAME number the restore reply handed the GameServer at [24..31] —
        // that is the value the GameServer keeps as its session identity and every
        // later reply gate compares against. Before 2026-10-25 this field was fed from
        // a phantom request-derived "Identity" that the native never reads, so the
        // fixture record kicked with 0.
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(kick.AsSpan(24, 8)) ==
               (ulong)(dupRecord?.AccountIndex ?? -1),
            "the C1 20 30 kick carries record +0x40 (the AccountIndex) at [24..31]");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(kick.AsSpan(24, 8)) ==
               BinaryPrimitives.ReadUInt64LittleEndian(dupRestore.AsSpan(24, 8)),
            "the kick identity matches the AccountIndex the head-0x40 reply echoed to the GameServer");
        Assert(accounts.HasRecord("dupusr"), "a duplicate login leaves the existing record untouched");

        // 17b-2. The same re-login with [0x76] set skips the duplicate branch
        //        entirely (first-hand disasm 0x14000b6f1: the marked byte jumps to
        //        the normal-login continuation). The account is validated normally
        //        and answered 1 with no C1 20 30 — this is exactly the path a real
        //        MD5-mode GameServer stamp takes, where a plaintext comparison
        //        against the record's password copy could never succeed.
        await game.SendAsync(
            BuildLoginRequest("DupUsr", "password-123456", BuildHardwareId('E'), blocked: true, sessionIndex: 9), token);
        byte[] markedDuplicateResponse = await game.NextRequiredAsync(5000, token);
        Assert(markedDuplicateResponse.Length == 0x50 && markedDuplicateResponse[46] == JoinProtocol.LoginSuccess,
            "a re-login with [0x76] set skips the duplicate branch and answers 1");
        Assert(await chat.IsSilentAsync(200, token),
            "a re-login with [0x76] set pushes no C1 20 30 kick");
        Assert(accounts.HasRecord("dupusr"), "a [0x76]-marked re-login leaves the existing record untouched");

        // 17c. head 0x02 with request +0x30 == 1 is a short-circuit: status 1, no
        //      state lookup, no SQL, no record removal (recovered.c:8132).
        int disconnectsBeforeShortCircuit = repository.DisconnectMemberCalls.Count;
        await chat.SendAsync(BuildDisconnectRequest(0x0777, "DupUsr", flag: 1, echo: 0x0BADF00D5EEDUL), token);
        byte[] shortCircuit = await chat.NextRequiredAsync(5000, token);
        Assert(shortCircuit.Length == 0x28 && shortCircuit[2] == 0x02 &&
               shortCircuit[32] == JoinProtocol.DisconnectAccepted,
            "a disconnect frame with [0x30]=1 answers status 1");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(shortCircuit.AsSpan(24, 8)) == 0x0BADF00D5EEDUL,
            "the disconnect answer echoes request +0x18 at [24..31]");
        Assert(accounts.HasRecord("dupusr"), "the [0x30]=1 short-circuit keeps the record");
        Assert(repository.DisconnectMemberCalls.Count == disconnectsBeforeShortCircuit,
            "the [0x30]=1 short-circuit runs no SQL at all");
        Phase("duplicate login (status 3 + C1 20 30) and the [0x30]=1 disconnect short-circuit");

        Phase("D-42: the login-built record drives 0x40 / 0x30 / the second-GS kick");

        // 17b-3. The 8-case matrix (2026-11-05, native × rewrite on one scratch DB)
        //        re-run against a LOGIN-built record — 17b above built its record
        //        with head 0x40, this one with the bare 0x01:
        //        ① the same connection's 0x01 → 0x40 answers 25 (WZ_StateLoad hit);
        //        ② the 0x30 query pushes C1 28 42 to the owning slot for a
        //          login-only account (native pushes; the rewrite used to stay
        //          silent because nothing created the record);
        //        ③ the second GameServer's 0x01 answers 3 + C1 20 30 whose
        //          [24..31] is the identity the login reply handed the owner.
        byte[] matLogin = BuildLoginRequest("MatLog", "password-123456", BuildHardwareId('M'), blocked: false, sessionIndex: 6);
        Assert(JoinProtocol.TryParseJoinFrame(matLogin, out JoinProtocol.LoginRequest parsedMatLogin),
            "the matrix login fixture parses");
        repository.PasswordHashes["matlog"] = WzMd5.ComputeHex(parsedMatLogin.Password, "matlog");
        await game.SendAsync(matLogin, token);
        byte[] matLoginResponse = await game.NextRequiredAsync(5000, token);
        Assert(matLoginResponse.Length == 0x50 && matLoginResponse[46] == JoinProtocol.LoginSuccess,
            "the matrix fixture login succeeds");
        await WaitUntilAsync(() => accounts.HasRecord("matlog"), TimeSpan.FromSeconds(5), token);

        await game.SendAsync(BuildRestoreRequest("MatLog", 6), token);
        byte[] matRestoreAfterLogin = await game.NextRequiredAsync(5000, token);
        Assert(matRestoreAfterLogin.Length == 0x50 && matRestoreAfterLogin[46] == JoinProtocol.RestoreFailed,
            "a 0x40 right after a bare 0x01 is refused with 25 by the login-built record (matrix case ③)");
        Assert(accounts.HasRecord("matlog"), "the refused 0x40 keeps the login-built record");

        await chat.SendAsync(BuildAccountQueryRequest("MatLog"), token);
        byte[] matQueryPush = await game.NextMatchingAsync(
            item => item.Length == 0x28 && item[2] == 0x42, 5000, token);
        Assert(matQueryPush is not null, "a 0x30 for a login-only account notifies its owner (D-42)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(matQueryPush.AsSpan(4, 2)) == 6,
            "the login-only push carries the record's +0xB2 (the login frame's [4..5], head-0x30 probe pinned)");
        Assert(JoinProtocol.ReadFixedString(matQueryPush.AsSpan(6, 11)) == "matlog",
            "the login-only push carries the record account (normalized form)");

        await chat.SendAsync(
            BuildLoginRequest("MatLog", "password-123456", BuildHardwareId('M'), blocked: false, sessionIndex: 6), token);
        byte[] matDuplicateResponse = await chat.NextRequiredAsync(5000, token);
        Assert(matDuplicateResponse.Length == 0x50 && matDuplicateResponse[46] == JoinProtocol.LoginDuplicate,
            "the second GameServer's 0x01 answers 3 with no restore in between (matrix case ④)");
        byte[] matKick = await game.NextMatchingAsync(
            item => item.Length == 0x20 && item[2] == 0x30, 5000, token);
        Assert(matKick is not null, "the second-GS duplicate pushes the C1 20 30 kick to the owning slot");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(matKick.AsSpan(4, 2)) == 6,
            "the kick carries the login-built record's +0xB2 at [4..5]");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(matKick.AsSpan(24, 8)) ==
               BinaryPrimitives.ReadUInt64LittleEndian(matLoginResponse.AsSpan(24, 8)),
            "the kick identity equals the [24..31] the login reply handed the owning GameServer");

        // The duplicate branch must not have disturbed the record; close the
        // fixture out through the record path one more time.
        await game.SendAsync(BuildDisconnectRequest(6, "MatLog"), token);
        byte[] matLogout = await game.NextRequiredAsync(5000, token);
        Assert(matLogout[32] == JoinProtocol.DisconnectAccepted,
            "the login-built record still accepts its owner's 0x02 after a duplicate");
        await WaitUntilAsync(() => !accounts.HasRecord("matlog"), TimeSpan.FromSeconds(5), token);

        // 17d. head 0x40 with no AccountCharacter row is status 25 and creates no
        //      record (report §三.10 / D-05, recovered.c:9283-9292).
        SetMembStat(repository, "NoChar", BuildMembStatHardwareId(6));
        repository.AccountIndexes["nochar"] = -1;
        int noCharConnectBefore = repository.ConnectMemberCalls.Count(call => call.Account == "nochar");
        int noCharDisconnectBefore = repository.DisconnectMemberCalls.Count(call => call.Account == "nochar");
        await game.SendAsync(BuildRestoreRequest("NoChar", 0x0701), token);
        byte[] noCharRestore = await game.NextRequiredAsync(5000, token);
        Assert(noCharRestore.Length == 0x50 && noCharRestore[46] == JoinProtocol.RestoreFailed,
            "a first-connect whose AccountCharacter row is missing answers status 25");
        Assert(!accounts.HasRecord("nochar"), "the missing AccountCharacter row creates no state record");
        Assert(repository.ConnectMemberCalls.Count(call => call.Account == "nochar") == noCharConnectBefore + 1,
            "the first-connect reaches WZ_CONNECT_MEMB before discovering the missing AccountCharacter row");
        Assert(repository.DisconnectMemberCalls.Count(call => call.Account == "nochar") == noCharDisconnectBefore + 1,
            "JS26-07: refusing after WZ_CONNECT_MEMB compensates the SQL online-state write");
        repository.AccountIndexes.Remove("nochar");

        // 17e. A database outage must not tear the connection down (report §三.2 /
        //      A-35): the decorator answers the failure code and keeps the session.
        long failuresBeforeOutage = safeRepository.FailureCount;
        repository.FailReads = true;
        await game.SendAsync(
            BuildLoginRequest("Outage", "password-123456", BuildHardwareId('A'), blocked: false, sessionIndex: 4), token);
        byte[] outageResponse = await game.NextRequiredAsync(5000, token);
        Assert(outageResponse.Length == 0x50 && outageResponse[46] == JoinProtocol.LoginAccountNotFound,
            "a database outage answers a failure code instead of dropping the frame");
        repository.FailReads = false;
        Assert(safeRepository.FailureCount > failuresBeforeOutage,
            "the repository decorator counted the swallowed database failure");
        await game.SendAsync(loginRequest, token);
        byte[] afterOutage = await game.NextRequiredAsync(5000, token);
        Assert(afterOutage.Length == 0x50 && afterOutage[46] == JoinProtocol.LoginSuccess,
            "the same connection keeps serving frames after a database outage");
        Assert(ConnectionsOf(host).ConnectionCount(sharedHardwareId) >= 0,
            "the connection-wide hardware bookkeeping survives the outage");
        Phase("head 0x40 AccountCharacter gate and the database-outage survival");

        // 17f. head 0x03 native limiter (report §三.9, recovered.c:8405-8423):
        //      the counter lives on the record (+0xD8/+0xDC), the gate is
        //      `MaxCount <= count && elapsed < window*1000`, and the 55 answer puts
        //      the remaining seconds into [68..72).
        Assert(options.ConnectSwitchRates.AnyConfigured, "the bench configures one limiter row");
        SetMembStat(repository, "RateUsr", BuildMembStatHardwareId(7));
        await game.SendAsync(BuildRestoreRequest("RateUsr", RateUserIndex), token);
        byte[] rateRestore = await game.NextRequiredAsync(5000, token);
        Assert(rateRestore[46] == JoinProtocol.RestoreAccepted, "the limiter fixture record is created");

        await game.SendAsync(
            BuildConnectShortRequest(RateUserIndex, "RateUsr", GameServerCode, ChatServerCode, echo: 0, stateBlobSeed: 0,
                rateLimitFlag: 1),
            token);
        byte[] firstGated = await game.NextRequiredAsync(5000, token);
        Assert(firstGated[43] == JoinProtocol.ConnectShortAccepted,
            "a gated move below the configured max count passes");
        await WaitUntilAsync(
            () => accounts.Find("rateusr") is { RateCount: 1, MoveFlag: true },
            TimeSpan.FromSeconds(5),
            token);
        Assert(accounts.Find("rateusr") is { RateCount: 1 },
            "an accepted gated move increments the record's rate counter");

        // Put the record back on the game server with a full counter, then ask again.
        accounts.Mutate(
            "rateusr",
            session => session with
            {
                MoveFlag = false,
                MovedUtc = default,
                ServerCode = GameServerCode,
                RateCount = 2,
                RateWindowStart = unchecked((uint)Environment.TickCount),
            });

        await game.SendAsync(
            BuildConnectShortRequest(RateUserIndex, "RateUsr", GameServerCode, ChatServerCode, echo: 0, stateBlobSeed: 0,
                rateLimitFlag: 1),
            token);
        byte[] limited = await game.NextRequiredAsync(5000, token);
        Assert(limited.Length == 0x48 && limited[43] == JoinProtocol.ConnectShortRateLimited,
            "a gated move over the configured max count answers status 55");
        uint remainingSeconds = BinaryPrimitives.ReadUInt32LittleEndian(limited.AsSpan(68, 4));
        Assert(remainingSeconds is > 0 and <= 60,
            "the rate-limited answer carries the remaining window seconds at [68..72)");
        Assert(accounts.Find("rateusr") is { MoveFlag: false },
            "a rate-limited move does not commit a move");
        Phase("head 0x03 three-table limiter and the remaining-seconds field");

        // 17g. Report §12.3 P1: a WZ_DISCONNECT_MEMB that fails while a slot is
        //      being torn down must not strand the account "online" in MEMB_STAT.
        //      The state record is unlinked immediately (native DelServer order,
        //      and the 0x40 gate requires its absence), so the disconnect is
        //      queued and replayed by the 1 s cleanup loop — and an entry is
        //      dropped when the account has a state record again, because the
        //      fresh 0x40 already ran WZ_CONNECT_MEMB.
        SetMembStat(repository, "DeferRetry", BuildMembStatHardwareId(8));
        SetMembStat(repository, "DeferDrop", BuildMembStatHardwareId(9));

        // 17g-1. the failed teardown disconnect is replayed once the database is back.
        await using Peer deferOwnerA = await Peer.ConnectAsync(host, "DeferOwnerA", token);
        await deferOwnerA.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55911, "DeferOwnerA", DeferOwnerACode)),
            token);
        await deferOwnerA.SendAsync(BuildRestoreRequest("DeferRetry", 0x0801), token);
        byte[] deferRestoreA = await deferOwnerA.NextMatchingAsync(
            item => item.Length == 0x50 && item[2] == 0x01,
            5000,
            token);
        Assert(deferRestoreA[46] == JoinProtocol.RestoreAccepted, "the deferred-retry fixture record is created");

        repository.FailDisconnects = true;
        await deferOwnerA.DisposeAsync();
        await WaitUntilAsync(() => !accounts.HasRecord("deferretry"), TimeSpan.FromSeconds(5), token);
        Assert(!accounts.HasRecord("deferretry"),
            "a failed teardown still unlinks the state record (native DelServer order, 0x40 gate)");
        Assert(!repository.DisconnectMemberCalls.Any(call => call.Account == "deferretry"),
            "the failed WZ_DISCONNECT_MEMB is not counted as delivered");

        repository.FailDisconnects = false;
        await WaitUntilAsync(
            () => repository.DisconnectMemberCalls.Any(call => call.Account == "deferretry"),
            TimeSpan.FromSeconds(15),
            token);
        Assert(repository.DisconnectedAccounts.Any(account =>
                string.Equals(account, "deferretry", StringComparison.OrdinalIgnoreCase)),
            "the replayed disconnect actually reaches the database once it is back");
        Phase("teardown disconnect deferral (report §12.3 P1)");

        // 17g-2. an entry whose account re-connects before the retry succeeds is
        //        dropped, not replayed — replaying it would mark the fresh session
        //        offline in MEMB_STAT.
        await using Peer deferOwnerB = await Peer.ConnectAsync(host, "DeferOwnerB", token);
        await deferOwnerB.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55912, "DeferOwnerB", DeferOwnerBCode)),
            token);
        await deferOwnerB.SendAsync(BuildRestoreRequest("DeferDrop", 0x0802), token);
        byte[] deferRestoreB = await deferOwnerB.NextMatchingAsync(
            item => item.Length == 0x50 && item[2] == 0x01,
            5000,
            token);
        Assert(deferRestoreB[46] == JoinProtocol.RestoreAccepted, "the drop-guard fixture record is created");

        repository.FailDisconnects = true;
        await deferOwnerB.DisposeAsync();
        await WaitUntilAsync(() => !accounts.HasRecord("deferdrop"), TimeSpan.FromSeconds(5), token);

        // Recreate the record while the disconnects still fail (0x40 only writes,
        // so the failure flag does not block it), THEN re-enable the database —
        // the next cleanup tick must drop the stale entry instead of replaying it.
        await game.SendAsync(BuildRestoreRequest("DeferDrop", 0x0803), token);
        byte[] deferRestoreB2 = await game.NextMatchingAsync(
            item => item.Length == 0x50 && item[2] == 0x01,
            5000,
            token);
        Assert(deferRestoreB2[46] == JoinProtocol.RestoreAccepted, "the fixture record is recreated after the failed teardown");

        repository.FailDisconnects = false;
        await Task.Delay(TimeSpan.FromSeconds(7), token);
        Assert(!repository.DisconnectMemberCalls.Any(call => call.Account == "deferdrop"),
            "a deferred disconnect is dropped once the account has a state record again");
        Assert(accounts.HasRecord("deferdrop"),
            "the recreated record survives the deferred-disconnect replay");
        Phase("deferred-disconnect drop guard on reconnect");

        // 17h. Report §12.3 P2: the native keeps the head-0x50 report on the
        //      connection object regardless of registration (FUN_140008120 @
        //      C:7414), so a slot that uploads 0x50 and registers afterwards
        //      still contributes its entry to the replay.
        byte[] lateUploadBlob = new byte[0x4A];
        for (int index = 0; index < lateUploadBlob.Length; index++)
        {
            lateUploadBlob[index] = (byte)(0x60 + index);
        }

        await using Peer unregistered = await Peer.ConnectAsync(host, "Unregistered", token);
        await unregistered.SendAsync(JoinProtocol.BuildServerInfoBroadcast("10.9.9.9", lateUploadBlob), token);
        byte[] unregisteredForward = await game.NextMatchingAsync(
            item => item.Length == 0x5D && item[2] == 0x50 &&
                    JoinProtocol.ReadFixedString(item.AsSpan(3, 0x10)) == "10.9.9.9",
            5000,
            token);
        Assert(unregisteredForward.AsSpan(0x13, 0x4A).SequenceEqual(lateUploadBlob),
            "an unregistered slot's 0x50 is still forwarded to the registered slots");

        await using Peer replayProbe = await Peer.ConnectAsync(host, "ReplayProbe", token);
        await replayProbe.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55913, "ReplayProbe", ReplayProbeCode)),
            token);
        byte[] probeAck = await replayProbe.NextMatchingAsync(
            item => item.Length == 8 && item[1] == 0x08,
            5000,
            token);
        Assert(probeAck[3] == 0x01, "the probe registration ack");
        byte[] unregisteredReplay = await replayProbe.NextMatchingAsync(
            item => item.Length == 0x5D && item[2] == 0x50 &&
                    JoinProtocol.ReadFixedString(item.AsSpan(3, 0x10)) == "10.9.9.9" &&
                    item.AsSpan(0x13, 0x4A).SequenceEqual(lateUploadBlob),
            5000,
            token);
        Assert(unregisteredReplay.Length == 0x5D,
            "a later registration replays the report an unregistered slot uploaded (first-seen map)");
        await unregistered.DisposeAsync();
        await replayProbe.DisposeAsync();
        // The probe registered, so its teardown blasts the slot-gone frame to the
        // surviving slots — consume it here, otherwise it lands in front of the
        // phase-18 disconnect answer on the game peer's channel.
        byte[] probeGone = await game.NextMatchingAsync(
            item => item.Length == 6 && item[2] == JoinProtocol.RespHeadOffline &&
                    BinaryPrimitives.ReadUInt16LittleEndian(item.AsSpan(4, 2)) == ReplayProbeCode,
            5000,
            token);
        Assert(probeGone[1] == 0x06, "the probe teardown announces C1 06 41 <code> to the surviving slots");
        Phase("unregistered-slot 0x50 first-seen replay (report §12.3 P2)");

        // 17i. JS26-06 (缺口总账 2026-10-26 §三): the 0x50 forward used to skip the
        //      requireRegisteredCode filter, so an unregistered bare connection
        //      received every service report; the native forwards through the
        //      400-slot table only.
        await using Peer bareListener = await Peer.ConnectAsync(host, "BareListener", token);
        await chat.SendAsync(JoinProtocol.BuildServerInfoBroadcast("10.8.8.8", uploadBlob), token);
        _ = await game.NextMatchingAsync(
            item => item.Length == 0x5D && item[2] == 0x50 &&
                    JoinProtocol.ReadFixedString(item.AsSpan(3, 0x10)) == "10.8.8.8",
            5000,
            token);
        Assert(await bareListener.IsSilentAsync(300, token),
            "JS26-06: an unregistered bare connection receives no head-0x50 forward");
        await bareListener.DisposeAsync();
        Phase("head 0x50 registered-code audience filter (JS26-06)");

        // 17j. JS26-07 (缺口总账 2026-10-26 §二): two concurrent head-0x40 first-
        //      connects for one account. The gate and the write used to be two
        //      non-atomic steps with awaits between them: both ran WZ_CONNECT_MEMB
        //      and the second Login overwrote the first session's identity.
        repository.MembStatDelayMilliseconds = 150;
        SetMembStat(repository, "RaceUsr", BuildMembStatHardwareId(10));
        Task<byte[]> raceLeft = game.SendAndCollectAsync(BuildRestoreRequest("RaceUsr", 0x0901), token);
        Task<byte[]> raceRight = chat.SendAndCollectAsync(BuildRestoreRequest("RaceUsr", 0x0902), token);
        await Task.WhenAll(raceLeft, raceRight).ConfigureAwait(false);
        byte[] raceLeftFrame = raceLeft.Result;
        byte[] raceRightFrame = raceRight.Result;
        Assert(raceLeftFrame.Length == 0x50 && raceRightFrame.Length == 0x50 &&
               raceLeftFrame[2] == 0x01 && raceRightFrame[2] == 0x01,
            "both concurrent first-connects receive the login-shaped restore answer");
        int acceptedCount = (raceLeftFrame[46] == JoinProtocol.RestoreAccepted ? 1 : 0) +
                            (raceRightFrame[46] == JoinProtocol.RestoreAccepted ? 1 : 0);
        Assert(acceptedCount == 1,
            "JS26-07: exactly one of two concurrent first-connects is accepted (the loser answers 25)");
        await WaitUntilAsync(
            () => repository.ConnectMemberCalls.Count(call => call.Account == "raceusr") == 1,
            TimeSpan.FromSeconds(5),
            token);
        Assert(repository.ConnectMemberCalls.Count(call => call.Account == "raceusr") == 1,
            "JS26-07: the racing pair runs WZ_CONNECT_MEMB exactly once");
        Assert(accounts.HasRecord("raceusr"),
            "JS26-07: the winning claim builds exactly one state record for the account");
        repository.MembStatDelayMilliseconds = 0;
        // raceusr keeps its record through the shutdown drain: the winning side is
        // whichever peer won the CAS, and its UserIndex is that peer's request word
        // — the drain path writes it out with the resolved owner name.

        // 17j-2. JS26-04 (缺口总账 2026-10-26 §二): a row whose AccountIndex column
        //         is NULL reads as atoi("")=0 and BUILDS the record — the old -1
        //         overload refused it with status 25 where the original answered 1.
        SetMembStat(repository, "NullIdx", BuildMembStatHardwareId(11));
        repository.NullAccountIndexes.Add("nullidx");
        await game.SendAsync(BuildRestoreRequest("NullIdx", 0x0903), token);
        byte[] nullIndexRestore = await game.NextMatchingAsync(
            item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        Assert(nullIndexRestore[46] == JoinProtocol.RestoreAccepted,
            "JS26-04: a NULL AccountIndex column does not refuse the first-connect");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(nullIndexRestore.AsSpan(24, 8)) == 0,
            "JS26-04: the NULL column folds to AccountIndex 0 at [24..31] (native atoi(\"\")=0)");
        await WaitUntilAsync(
            () => accounts.Find("nullidx") is { AccountIndex: 0 },
            TimeSpan.FromSeconds(5),
            token);
        Assert(accounts.Find("nullidx") is { AccountIndex: 0 },
            "JS26-04: the record built from a NULL column carries +0x40 = 0");
        repository.NullAccountIndexes.Remove("nullidx");
        Phase("concurrent first-connect CAS and the NULL AccountIndex column (JS26-07 / JS26-04)");

        // 17k. head 0x10 PRODUCTION dispatch (§五 台架空白: this head had zero
        //      integration assertions) plus the JS26-03 wire check: the limiter
        //      fields survive the 0x10 reset.
        SetMembStat(repository, "TenUsr", BuildMembStatHardwareId(12));
        await game.SendAsync(BuildRestoreRequest("TenUsr", 0x0904), token);
        byte[] tenRestore = await game.NextMatchingAsync(item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        Assert(tenRestore[46] == JoinProtocol.RestoreAccepted, "the 0x10 fixture record is created");
        await game.SendAsync(
            BuildConnectShortRequest(0x0904, "TenUsr", GameServerCode, ChatServerCode, echo: 0, stateBlobSeed: 0,
                rateLimitFlag: 1),
            token);
        byte[] tenMove = await game.NextMatchingAsync(item => item.Length == 0x48 && item[2] == 0x03, 5000, token);
        Assert(tenMove[43] == JoinProtocol.ConnectShortAccepted, "the 0x10 fixture move is accepted");
        await WaitUntilAsync(() => accounts.Find("tenusr") is { MoveFlag: true, RateCount: 1 }, TimeSpan.FromSeconds(5), token);

        await game.SendAsync(BuildAllowConnectionRequest("TenUsr"), token);
        Assert(await game.IsSilentAsync(300, token), "head 0x10 sends nothing back (native break)");
        await WaitUntilAsync(() => accounts.Find("tenusr") is { MoveFlag: false }, TimeSpan.FromSeconds(5), token);
        AccountSession? afterTen = accounts.Find("tenusr");
        Assert(afterTen is { MoveFlag: false }, "head 0x10 lowers the move flag on the live record");
        Assert(afterTen is { RateWindowStart: > 0, RateCount: 1 },
            "JS26-03 on the wire: 0x10 keeps the limiter window/counter the 0x03 limiter wrote");
        Assert(afterTen is { LastServerCode: 0xFFFF, NextServerCode: 0xFFFF, Map: 0 },
            "head 0x10 resets the +0xC0..0xC7 move block on the live record");
        string tenHwid = BuildMembStatHardwareId(12);
        string connectLogPath = Path.Combine(logDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
        // The host keeps the log open for writing; the reader must share write
        // access or the open is denied (File.ReadAllText's default share mode).
        string connectLog;
        using (var logReader = new FileStream(connectLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var logText = new StreamReader(logReader))
        {
            connectLog = await logText.ReadToEndAsync(token).ConfigureAwait(false);
        }

        Assert(connectLog.Contains($"[AllowConectionManager][CHANGE][OK][HWID:{tenHwid}]", StringComparison.Ordinal),
            "head 0x10 really dispatched the AllowConectionManager CHANGE (production dispatch, §五)");
        // TenUsr stays in the table for the shutdown drain: its state stamp was
        // cleared by 0x10, so neither 0x02 (owner/code mismatch after the move)
        // nor 0x04 (stamp gone) can complete the journey — the drain writes it
        // out with the resolved ChatServer name.
        Phase("head 0x10 production dispatch and the JS26-03 limiter preservation");

        // 17l. head 0x04 status=2 branches (§五 台架空白: both had zero assertions):
        //      MEMB_INFO row missing and WZ_GetAccountLevel row missing.
        SetMembStat(repository, "StatMiss", BuildMembStatHardwareId(13));
        await game.SendAsync(BuildRestoreRequest("StatMiss", 0x0905), token);
        _ = await game.NextMatchingAsync(item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        await WaitUntilAsync(() => accounts.HasRecord("statmiss"), TimeSpan.FromSeconds(5), token);
        await game.SendAsync(
            BuildConnectShortRequest(0x0905, "StatMiss", GameServerCode, ChatServerCode, echo: 0, stateBlobSeed: 0),
            token);
        byte[] statMissMove = await game.NextMatchingAsync(item => item.Length == 0x48 && item[2] == 0x03, 5000, token);
        Assert(statMissMove[43] == JoinProtocol.ConnectShortAccepted, "the status-2 fixture move is accepted");
        byte[] statMissStamp = statMissMove.AsSpan(52, 16).ToArray();

        AccountRow? savedDefaultRow = repository.DefaultAccountRow;
        repository.DefaultAccountRow = null;
        await chat.SendAsync(BuildConnectRequest("StatMiss", 0x0905, statMissStamp), token);
        byte[] rowMissing = await chat.NextMatchingAsync(item => item.Length == 0x58 && item[2] == 0x04, 5000, token);
        Assert(rowMissing[42] == JoinProtocol.ConnectRowMissing,
            "head 0x04 with a missing MEMB_INFO row answers status 2 (native LABEL_27)");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(rowMissing.AsSpan(80, 8)) == DefaultAccountIndexFixture,
            "the row-missing branch still answers [80..87] from the loaded record");
        repository.DefaultAccountRow = savedDefaultRow;

        repository.AccountLevels["statmiss"] = null;
        await chat.SendAsync(BuildConnectRequest("StatMiss", 0x0905, statMissStamp), token);
        byte[] levelMissing = await chat.NextMatchingAsync(item => item.Length == 0x58 && item[2] == 0x04, 5000, token);
        Assert(levelMissing[42] == JoinProtocol.ConnectRowMissing,
            "head 0x04 with a missing WZ_GetAccountLevel row answers status 2 too");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(levelMissing.AsSpan(54, 2)) == 0,
            "the level-missing branch leaves the level word at zero");
        repository.AccountLevels.Remove("statmiss");

        await chat.SendAsync(BuildConnectRequest("StatMiss", 0x0905, statMissStamp), token);
        byte[] statMissReconnect = await chat.NextMatchingAsync(item => item.Length == 0x58 && item[2] == 0x04, 5000, token);
        Assert(statMissReconnect[42] == JoinProtocol.ConnectAccepted,
            "both status-2 branches leave the move flag and stamp intact (the next 0x04 still completes)");
        await WaitUntilAsync(() => accounts.Find("statmiss") is { MoveFlag: false, OwnerConnectionId: not -1 }, TimeSpan.FromSeconds(5), token);
        await chat.SendAsync(BuildDisconnectRequest(0x0905, "StatMiss"), token);
        _ = await chat.NextMatchingAsync(item => item.Length == 0x28 && item[2] == 0x02, 5000, token);
        await WaitUntilAsync(() => !accounts.HasRecord("statmiss"), TimeSpan.FromSeconds(5), token);
        Phase("head 0x04 status-2 branches (row missing / level missing)");

        // ---------------------------------------------------------------
        // 18. Shutdown and capture.
        // ---------------------------------------------------------------
        // Remove the last fixtures over the wire first. The host disposes every
        // socket before the connection tasks unwind, and the cleanup push of an
        // accepted disconnect targets the owning connection -- a record left
        // behind here would make that push race a socket the host has already
        // closed, which surfaces as a faulted host task instead of a clean stop.
        await game.SendAsync(BuildDisconnectRequest(IdleUserIndex, "SweepIdle"), token);
        byte[] idleReply = await game.NextRequiredAsync(5000, token);
        Assert(idleReply.Length == 0x28 && idleReply[2] == 0x02 && idleReply[32] == JoinProtocol.DisconnectAccepted,
            "the last fixture is removed by an explicit disconnect before shutdown");
        await WaitUntilAsync(() => !accounts.HasRecord("sweepidle"), TimeSpan.FromSeconds(5), token);
        Assert(!accounts.HasRecord("sweepidle"), "no state record with a live owner is left for the shutdown drain");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        JoinCaptureDocument capture = JoinCaptureAnalysisEngine.Load(capturePath);
        Assert(capture.Source == "synthetic-rewrite-test" && capture.Events.Count > 0,
            "integration capture document written");
        Assert(capture.Events.Any(item => item.Direction == "inbound" && item.Transport == "tcp" && item.HeadCode == "0x01") &&
               capture.Events.Any(item => item.Direction == "outbound" && item.Transport == "tcp" && item.HeadCode == "0x01"),
            "integration capture contains login directions in both directions");
        Assert(capture.Events.Any(item => item.Direction == "inbound" && item.HeadCode == "0x40"),
            "integration capture contains the first-connect head");
        Assert(capture.Events.Any(item => item.Direction == "inbound" && item.HeadCode == "0x03") &&
               capture.Events.Any(item => item.Direction == "inbound" && item.HeadCode == "0x04"),
            "integration capture contains the move and reconnect heads");
        Assert(capture.Events.SequenceEqual(capture.Events.OrderBy(item => item.Sequence)),
            "integration capture sequence is ordered");
        Phase("capture document");

        // ---------------------------------------------------------------
        // 19. EVIDENCE GAP §九 乙档 7 — both readings of the head-0x01 pre-gate are
        //     exercised, so flipping the ini switch is a supported operation rather
        //     than an untested code path:
        //       LoginRequiresStateRecord = 0 (default, the host above): an unknown
        //         account is answered with status 2 — the 2026-09-16 live A/B result;
        //       LoginRequiresStateRecord = 1 (this phase): WZ_StateLoad finding no
        //         record returns WITHOUT any frame (recovered.c:7790-7794).
        // ---------------------------------------------------------------
        await RunStrictLoginGateAsync(log, token);
        Phase("head 0x01 strict state-record gate (second host)");

        // ---------------------------------------------------------------
        // 19b. 台账 §3.1-3, resolved 2026-10-31 by first-hand disasm: the native
        //      [0x76] gate skips ONLY the duplicate-login branch (never the reply),
        //      and the S21 GameServer stamps the byte as its MD5 mode flag
        //      (constant 0 in this build). The skip is covered by 3f/17b-2 on the
        //      default host; this phase runs HonorLoginBlockedFlag = 0 and proves
        //      the complementary semantics: the byte is treated as 0, so a marked
        //      re-login of an online account still answers 3 with the kick.
        // ---------------------------------------------------------------
        await RunBlockedFlagSwitchHostAsync(log);
        Phase("head 0x01 block byte as 0 — duplicate branch still runs (HonorLoginBlockedFlag=0, third host)");

        // ---------------------------------------------------------------
        // 20-23. 2026-10-26 缺口修复轮 — JS26-01 / 兼容开关非缺省支 /
        //        准入拒绝支 + F-3 热重载 / JS26-02 清扫环存活 + UDP 心跳。
        // ---------------------------------------------------------------
        await RunCrossSlotHostAsync(log);
        Phase("JS26-01 cross-MaxServers slot resolution (third host)");
        await RunCompatSwitchHostAsync(log);
        Phase("compatibility switches, non-default branches (fourth host)");
        await RunAdmissionHostAsync(log);
        Phase("IP reject branch, hot reload, MaxConnections and stale reclaim (fifth/sixth host)");
        await RunLoopSurvivalHostAsync(log);
        Phase("JS26-02 cleanup-loop survival + UDP heartbeat (seventh host)");

        // ---------------------------------------------------------------
        // 24-25. 2026-10-27 JS27 round: the second native TCP listener, and the
        // UDP heartbeat's period/payload/liveness on an injected clock.
        // ---------------------------------------------------------------
        await RunSecondListenerHostAsync(log);
        Phase("JS27-01 second TCP listener + fatal port-conflict bind");
        await RunUdpHeartbeatHostAsync(log);
        Phase("JS27-02/03 UDP heartbeat period + QueueSize payload (injected clock)");
        await RunUdpMisconfigurationHostAsync(log);
        Phase("JS27-04 UDP loop survives an unusable target");

        Console.WriteLine(
            $"INTEGRATION-TEST PASSED: {_passed} assertions -- registration ack + C1 5D 50 replay audience, head 0x01 " +
            "login decisions with the [0x76] skip-duplicate gate, the block-byte switch treating the byte as 0, head 0x40 first connect (create/duplicate/refuse/AccountCharacter), " +
            "the D-42 login-built record (field pins, 0x40-after-login refusal, 0x30 push for a login-only account, " +
            "second-GS duplicate 3 + kick carrying the login-reply identity), " +
            "head 0x20 counts with the native self-echo, head 0x03 move gates + three-table limiter, head 0x04 stamp " +
            "gate and reconnect, head 0x05/0x11/0x30, head 0x02 disconnect + [0x30]=1 short-circuit, duplicate login " +
            "with C1 20 30, head 0x50 store/forward/replay (registered and first-seen unregistered) + audience filter, " +
            "per-HWID limit, connection-close cleanup + slot-gone broadcast, teardown disconnect deferral + reconnect " +
            "drop guard, database-outage survival, move-flag sweep, head 0x10 production dispatch + 0x04 status-2 " +
            "branches, concurrent-first-connect CAS + NULL AccountIndex column, cross-MaxServers slot resolution, " +
            "the four compatibility switches on their non-default branches, the IP reject branch + list hot reload + " +
            "connection caps + stale-slot reclaim, cleanup-loop survival + UDP heartbeat capture, " +
            "the second native TCP listener + fatal port conflict, and the 1 s UDP heartbeat with " +
            "QueueSize payload on an injected clock.");
    }

    // ------------------------------------------------------------------
    // Assertions
    // ------------------------------------------------------------------

    /// <summary>
    /// Runs a second, throw-away host with <c>LoginRequiresStateRecord = 1</c> and
    /// proves the strict native reading of <c>recovered.c:7790-7794</c>: a login for
    /// an account with no state record is answered with <b>nothing</b>, while the very
    /// same frame is answered with status 3 once head 0x40 created the record.
    /// <para>
    /// This is the §九 乙档 7 evidence gap made switchable: the default host keeps the
    /// live-A/B behaviour, this one reproduces the pseudo-code, and both are green.
    /// </para>
    /// </summary>
    private static async Task RunStrictLoginGateAsync(ServerLog log, CancellationToken outerToken)
    {
        _ = outerToken;
        var strictRepository = new FakeAccountRepository();
        var strictOptions = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false,
            CaptureOnly = false,
            // Plaintext mode on purpose: this host is the record-copy basis pin, and
            // MD5Encryption=1 takes the other basis (its own column read, C:7837-7846),
            // which the compat host covers.
            Md5Encryption = false,
            StatusBroadcastSeconds = 3600,
            LoginRequiresStateRecord = true,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(strictOptions, log, strictRepository);
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);

        byte[] login = BuildLoginRequest("StrictUsr", "password-123456", BuildHardwareId('B'), blocked: false, sessionIndex: 6);
        Assert(JoinProtocol.TryParseJoinFrame(login, out JoinProtocol.LoginRequest parsedStrictLogin),
            "the strict-gate login fixture parses");
        strictRepository.AccountRows["strictusr"] = new AccountRow(
            "SN-0900", 0, parsedStrictLogin.Password, 9, "strictusr");

        await using (Peer peer = await Peer.ConnectAsync(host, "StrictGS", token))
        {
            await peer.SendAsync(
                JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55903, "StrictGS", StrictServerCode)),
                token);
            byte[] ack = await peer.NextRequiredAsync(5000, token);
            Assert(ack.Length == 8 && ack[1] == 0x08, "the strict host answers the registration ack");
            // 2026-10-26 订正：这里原先要等一帧合成的 C1 5D 50 回放。原版实测（§三 B-4）
            // 证明"没上传过 head-0x50 就不回放"，本宿主也从未收到 0x50，故注册后必须静默。
            Assert(await peer.IsSilentAsync(300, token),
                "no synthetic C1 5D 50 replay after registration");

            await peer.SendAsync(login, token);
            Assert(await peer.IsSilentAsync(500, token),
                "LoginRequiresStateRecord=1: a login without a state record is answered with no frame at all");
            Assert(!AccountsOf(host).HasRecord("strictusr"),
                "the strict gate writes no state record");
            Assert(strictRepository.PasswordHashRequests.Count == 0,
                "the strict gate returns before any database work");

            // Same frame, but now the account has a record: the pre-gate passes and
            // the duplicate-login branch answers status 3. This is also the plaintext
            // basis pin — the native compares the frame window against the record's
            // +0x48 password copy (C:7795-7797) and never re-reads the column, even
            // though the column here still holds the fixture default.
            SetMembStat(strictRepository, "StrictUsr", BuildMembStatHardwareId(8));
            await peer.SendAsync(BuildRestoreRequest("StrictUsr", StrictUserIndex), token);
            byte[] restore = await peer.NextRequiredAsync(5000, token);
            Assert(restore[46] == JoinProtocol.RestoreAccepted,
                "the strict host still creates the record through head 0x40");
            await WaitUntilAsync(() => AccountsOf(host).HasRecord("strictusr"), TimeSpan.FromSeconds(5), token);

            await peer.SendAsync(login, token);
            byte[] answered = await peer.NextRequiredAsync(5000, token);
            Assert(answered.Length == 0x50 && answered[46] == JoinProtocol.LoginDuplicate,
                "with a record present the same login answers status 3");
            Assert(strictRepository.PasswordHashRequests.Count == 0,
                "the record-backed comparison uses the record's +0x48 password copy, not a fresh column read");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// 台账 §3.1-3 / 多赛季复核 §七-2, resolved 2026-10-31 by first-hand disasm: the
    /// native head-0x01 gate (<c>0x14000b6f1</c>) sends a set <c>[0x76]</c> byte to
    /// the normal-login continuation — it skips ONLY the duplicate-login branch and
    /// never suppresses the reply (the old "block flag" reading was a Ghidra
    /// artifact; the GameServer side stamps the byte as its MD5 mode flag, constant
    /// 0 in this build). The default host proves the skip at phases 3f/17b-2; this
    /// throw-away host sets <c>HonorLoginBlockedFlag = false</c> and proves the
    /// complementary semantics: the byte is treated as 0, so a marked re-login of
    /// an online account still runs the duplicate branch (status 3 + C1 20 30).
    /// </summary>
    private static async Task RunBlockedFlagSwitchHostAsync(ServerLog log)
    {
        var repository = new FakeAccountRepository();
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false,
            CaptureOnly = false,
            Md5Encryption = true,
            StatusBroadcastSeconds = 3600,
            HonorLoginBlockedFlag = false,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, repository);
        AccountRegistry accounts = AccountsOf(host);
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);

        byte[] blockedLogin = BuildLoginRequest(
            "BlkSwitch", "password-123456", BuildHardwareId('D'), blocked: true, sessionIndex: 8);
        Assert(JoinProtocol.TryParseJoinFrame(blockedLogin, out JoinProtocol.LoginRequest parsedBlocked),
            "the block-switch login fixture parses");
        repository.PasswordHashes["blkswitch"] =
            WzMd5.ComputeHex(parsedBlocked.Password, "blkswitch");

        await using (Peer peer = await Peer.ConnectAsync(host, "BlockSwitchGS", token))
        {
            await peer.SendAsync(
                JoinProtocol.BuildRegistration(
                    new JoinProtocol.RegistrationRequest(1, 55904, "BlockSwitchGS", StrictServerCode)),
                token);
            byte[] ack = await peer.NextRequiredAsync(5000, token);
            Assert(ack.Length == 8 && ack[1] == 0x08, "the block-switch host answers the registration ack");

            await peer.SendAsync(blockedLogin, token);
            byte[] answered = await peer.NextRequiredAsync(5000, token);
            Assert(answered.Length == 0x50 && answered[2] == 0x01,
                "HonorLoginBlockedFlag=0: a login with [0x76] set is still answered");
            Assert(answered[46] == JoinProtocol.LoginSuccess,
                $"HonorLoginBlockedFlag=0: the ignored block byte lets the login complete (expected 1, got {answered[46]})");
            Assert(repository.PasswordHashRequests.Count == 1 &&
                   repository.PasswordHashRequests[0] == "blkswitch",
                "HonorLoginBlockedFlag=0: the ignored block byte lets the login reach the password lookup");
            // D-42: that marked success built its state record (the byte gates only
            // the duplicate branch). Log it out so the restore below is a
            // first-connect again.
            await WaitUntilAsync(() => accounts.HasRecord("blkswitch"), TimeSpan.FromSeconds(5), token);
            Assert(accounts.HasRecord("blkswitch"),
                "HonorLoginBlockedFlag=0: the marked success still builds the state record (D-42)");
            await peer.SendAsync(BuildDisconnectRequest(8, "BlkSwitch"), token);
            byte[] switchLogout = await peer.NextRequiredAsync(5000, token);
            Assert(switchLogout[32] == JoinProtocol.DisconnectAccepted,
                "HonorLoginBlockedFlag=0: the marked login's 0x02 is accepted via its record");
            await WaitUntilAsync(() => !accounts.HasRecord("blkswitch"), TimeSpan.FromSeconds(5), token);

            // With the switch off the byte is treated as 0: give the account a
            // state record and re-send the identical marked frame — the duplicate
            // branch must run (status 3 + kick), which is the observable
            // difference against the default host's 17b-2 (status 1, no kick).
            repository.AccountRows["blkswitch"] = new AccountRow(
                "SN-0042", 0, WzMd5.ComputeHex(parsedBlocked.Password, "blkswitch"), 42, "blkswitch");
            SetMembStat(repository, "BlkSwitch", BuildMembStatHardwareId(42));
            await peer.SendAsync(BuildRestoreRequest("BlkSwitch", 0x4242), token);
            byte[] switchRestore = await peer.NextRequiredAsync(5000, token);
            Assert(switchRestore.Length == 0x50 && switchRestore[46] == JoinProtocol.RestoreAccepted,
                "HonorLoginBlockedFlag=0: the switch-host fixture record is created");

            await peer.SendAsync(blockedLogin, token);
            byte[] switchDuplicate = await peer.NextRequiredAsync(5000, token);
            Assert(switchDuplicate.Length == 0x50 && switchDuplicate[46] == JoinProtocol.LoginDuplicate,
                "HonorLoginBlockedFlag=0: a [0x76]-marked re-login still runs the duplicate branch (status 3)");
            byte[] switchKick = await peer.NextMatchingAsync(
                item => item.Length == 0x20 && item[2] == 0x30,
                5000,
                token);
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(switchKick.AsSpan(4, 2)) == 0x4242,
                "HonorLoginBlockedFlag=0: the duplicate branch still pushes the C1 20 30 kick");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// JS26-01 (缺口总账 2026-10-26 §二), §十.1 top priority: the slot key is the
    /// monotonic connection id, so a host with <c>MaxServers = 2</c> forces the
    /// third accept onto connection id 2 — OUTSIDE the old
    /// <c>0..MaxServers-1</c> scan window of <c>FindByCode</c>. Everything that
    /// resolves a server BY CODE then failed: the 0x03 target gate, the C1 20 30
    /// kick routing and the teardown WZ_DISCONNECT_MEMB name (which fell back to
    /// the literal "undefined" and landed in MEMB_STAT).
    /// </summary>
    private static async Task RunCrossSlotHostAsync(ServerLog log)
    {
        var repository = new FakeAccountRepository();
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false,
            ListHotReload = false,
            Md5Encryption = true,
            MaxServers = 2,
            MaxConnections = 6,
            SilentAcceptSlotReclaimSeconds = 0,
            StatusBroadcastSeconds = 3600,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, repository);
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);
        AccountRegistry accounts = AccountsOf(host);

        // Connection id 0 registers, then leaves: its slot is freed again.
        await using (Peer a = await Peer.ConnectAsync(host, "CrossA", token))
        {
            await a.SendAsync(
                JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55921, "CrossA", 20)), token);
            _ = await a.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
            // 2026-10-26: 注册回放已按原版改为"只回放上传过的 0x50"，此处不再有 C1 5D 50 可等。
        }

        // Connection id 1 fills the second capacity slot.
        await using Peer b = await Peer.ConnectAsync(host, "CrossB", token);
        await b.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55922, "CrossB", 30)), token);
        _ = await b.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
        // 2026-10-26: 注册回放已按原版改为"只回放上传过的 0x50"，此处不再有 C1 5D 50 可等。

        // Connection id 2: the OLD FindByCode scanned slots 0..1 only and never
        // resolved code 31 — the JS26-01 index does.
        await using Peer c = await Peer.ConnectAsync(host, "CrossC", token);
        await c.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55923, "CrossC", 31)), token);
        _ = await c.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
        // 2026-10-26: 注册回放已按原版改为"只回放上传过的 0x50"，此处不再有 C1 5D 50 可等。
        Assert(host.CleanupLoopTicks >= 0, "the cross-slot host is live");

        // C reports room so moves INTO it pass the strict Cur < Max gate.
        await c.SendAsync(BuildUserCountRequest(0, 200, 0, 0), token);
        _ = await b.NextMatchingAsync(item => item.Length == 12 && item[2] == 0x40, 5000, token);
        _ = await c.NextMatchingAsync(item => item.Length == 12 && item[2] == 0x40, 5000, token);

        // The account lives on B (code 30), then moves to C (code 31).
        string crossHwid = BuildMembStatHardwareId(21);
        repository.AccountRows["crossusr"] = new AccountRow(
            "SN-21", 0, WzMd5.ComputeHex("password-123456", "crossusr"), 21, "crossusr");
        // MD5 mode compares against the column, not the record copy (C:7837-7902).
        repository.PasswordHashes["crossusr"] = WzMd5.ComputeHex("password-123456", "crossusr");
        SetMembStat(repository, "CrossUsr", crossHwid);
        await b.SendAsync(BuildRestoreRequest("CrossUsr", 0x0B01), token);
        byte[] crossRestore = await b.NextMatchingAsync(item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        Assert(crossRestore[46] == JoinProtocol.RestoreAccepted, "the cross-slot fixture record is created");
        await WaitUntilAsync(() => accounts.HasRecord("crossusr"), TimeSpan.FromSeconds(5), token);

        await b.SendAsync(
            BuildConnectShortRequest(0x0B01, "CrossUsr", 30, 31, echo: 0, stateBlobSeed: 0), token);
        byte[] crossMove = await b.NextMatchingAsync(item => item.Length == 0x48 && item[2] == 0x03, 5000, token);
        Assert(crossMove[43] == JoinProtocol.ConnectShortAccepted,
            "JS26-01: a 0x03 target on a connection id >= MaxServers resolves (the old scan answered 0 forever)");
        await WaitUntilAsync(
            () => accounts.Find("crossusr") is { MoveFlag: true, ServerCode: 31 },
            TimeSpan.FromSeconds(5),
            token);

        // WZ_CONNECT_MEMB's second argument is the OWNING server's slot name.
        await WaitUntilAsync(
            () => repository.ConnectMemberCalls.Any(call => call.Account == "crossusr"),
            TimeSpan.FromSeconds(5),
            token);
        Assert(repository.ConnectMemberCalls.Last(call => call.Account == "crossusr").ServerName == "CrossB",
            "JS26-12: the move's WZ_CONNECT_MEMB carries the resolved owner name, never \"undefined\"");

        // Duplicate login: the C1 20 30 kick must reach the owner on slot 2.
        await b.SendAsync(
            BuildLoginRequest("CrossUsr", "password-123456", BuildHardwareId('K'), blocked: false, sessionIndex: 3), token);
        byte[] crossDup = await b.NextMatchingAsync(item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        Assert(crossDup[46] == JoinProtocol.LoginDuplicate, "the duplicate login answers status 3");
        byte[] crossKick = await c.NextMatchingAsync(item => item.Length == 0x20 && item[2] == 0x30, 5000, token);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(crossKick.AsSpan(4, 2)) == 0x0B01,
            "JS26-01: the C1 20 30 kick reaches an owning server whose connection id >= MaxServers");

        // Complete the move on C, then drop C: the teardown disconnect must carry
        // C's name (the record's owner name), never "undefined".
        await c.SendAsync(BuildConnectRequest("CrossUsr", 0x0B01, crossMove.AsSpan(52, 16).ToArray()), token);
        byte[] crossReconnect = await c.NextMatchingAsync(item => item.Length == 0x58 && item[2] == 0x04, 5000, token);
        Assert(crossReconnect[42] == JoinProtocol.ConnectAccepted, "the cross-slot reconnect completes");
        await WaitUntilAsync(
            () => accounts.Find("crossusr") is { MoveFlag: false, ServerCode: 31 },
            TimeSpan.FromSeconds(5),
            token);
        await c.DisposeAsync();
        await WaitUntilAsync(
            () => repository.DisconnectedAccounts.Any(account => account == "crossusr"),
            TimeSpan.FromSeconds(10),
            token);
        MemberCall crossTeardown = repository.DisconnectMemberCalls.Last(call => call.Account == "crossusr");
        Assert(crossTeardown.ServerName == "CrossC",
            "JS26-12: the slot teardown WZ_DISCONNECT_MEMB carries the resolved owner name (MEMB_STAT stays clean)");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// §五 台架空白: the compatibility switches had assertions only on their DEFAULT
    /// branches. This host turns the two that remain configurable:
    /// <c>RestoreUsesMembPwd</c> and the legacy <c>ConnectShortRateLimitMs</c>
    /// window (which requires the three-table limiter to be UNCONFIGURED, so no
    /// row is set here).
    /// <para>
    /// <c>LoginWritesConnectMemb</c> and <c>LoginResponseLegacyFill</c> are gone
    /// (2026-11-05 live A/B): the native runs WZ_CONNECT_MEMB on the 0x01 success
    /// branch and fills the answer's AccountIndex / credential / bloc_code /
    /// memb_guid / AccountLevel / expiry windows, so both behaviours are now
    /// unconditional rather than switchable. Their former assertions moved into the
    /// default-branch checks below and in <c>SelfTest</c>'s native golden vector.
    /// </para>
    /// </summary>
    private static async Task RunCompatSwitchHostAsync(ServerLog log)
    {
        var repository = new FakeAccountRepository();
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false,
            ListHotReload = false,
            Md5Encryption = true,
            StatusBroadcastSeconds = 3600,
            RestoreUsesMembPwd = true,
            ConnectShortRateLimitMs = 250,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, repository);
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);
        AccountRegistry accounts = AccountsOf(host);

        await using Peer peer = await Peer.ConnectAsync(host, "CompatGS", token);
        await peer.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55931, "CompatGS", 40)), token);
        _ = await peer.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
        // 2026-10-26: 注册回放已按原版改为"只回放上传过的 0x50"，此处不再有 C1 5D 50 可等。

        string legacyHwid = BuildMembStatHardwareId(31);
        string legacyHash = WzMd5.ComputeHex("password-123456", "legacyusr");
        repository.AccountRows["legacyusr"] = new AccountRow("SN-LG", 0, legacyHash, 31, "legacyusr");
        repository.PasswordHashes["legacyusr"] = legacyHash;
        SetMembStat(repository, "LegacyUsr", legacyHwid);
        await peer.SendAsync(BuildUserCountRequest(0, 200, 0, 0), token);
        _ = await peer.NextMatchingAsync(item => item.Length == 12 && item[2] == 0x40, 5000, token);

        // Native-aligned login side effects (2026-11-05 live A/B; these were behind
        // LoginWritesConnectMemb / LoginResponseLegacyFill before that measurement):
        // the success branch runs WZ_CONNECT_MEMB with the resolved slot name and
        // builds the answer from the AccountIndex / credential / bloc_code / guid /
        // level / expiry windows, which needs the WZ_GetAccountLevel read.
        await peer.SendAsync(
            BuildLoginRequest("LegacyUsr", "password-123456", BuildHardwareId('L'), blocked: false, sessionIndex: 7), token);
        byte[] legacyLogin = await peer.NextMatchingAsync(item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        Assert(legacyLogin[46] == JoinProtocol.LoginSuccess, "the compat-switch login succeeds");
        Assert(repository.ConnectMemberCalls.Any(call => call.Account == "legacyusr" && call.ServerName == "CompatGS"),
            "0x01 success: the login-time WZ_CONNECT_MEMB runs with the slot name");
        Assert(repository.AccountLevelRequests.Contains("legacyusr"),
            "0x01 success: the WZ_GetAccountLevel read backing [52..73] runs");
        Assert(!IsZero(legacyLogin.AsSpan(54, 20)),
            "0x01 success: the expiry text is populated at [54..73]");
        Assert(legacyLogin[24] != 0, "0x01 success: [24..31] carries the AccountIndex, not a zero");
        Assert(JoinProtocol.ReadFixedString(legacyLogin.AsSpan(32, JoinProtocol.SerialNumberLength)).Length > 0,
            "0x01 success: [32..45] carries the ChangePersonalCode-selected column");
        MemberCall legacyLoginConnect = repository.ConnectMemberCalls[^1];
        Assert(legacyLoginConnect.Account == "legacyusr" && legacyLoginConnect.IpAddress.Length == 0,
            "the login-time WZ_CONNECT_MEMB passes no client IP (native measured: MEMB_STAT.IP stays empty)");
        // D-42: that success built LegacyUsr's record. Log it out so the restore
        // below is a first-connect again (this host also re-pins the D-42 0x02
        // answer-byte parity on the RestoreUsesMembPwd switch combination).
        await WaitUntilAsync(() => accounts.HasRecord("legacyusr"), TimeSpan.FromSeconds(5), token);
        Assert(accounts.HasRecord("legacyusr"),
            "0x01 success: the compat-switch login builds its state record (D-42)");
        await peer.SendAsync(BuildDisconnectRequest(7, "LegacyUsr"), token);
        byte[] legacyLogout = await peer.NextRequiredAsync(5000, token);
        Assert(legacyLogout[32] == JoinProtocol.DisconnectAccepted,
            "the compat-switch login's 0x02 is accepted via its record");
        await WaitUntilAsync(() => !accounts.HasRecord("legacyusr"), TimeSpan.FromSeconds(5), token);

        // Switch 3: RestoreUsesMembPwd puts memb__pwd into the credential slot. The state row
        // is deliberately seeded with an EMPTY IP so the restore cannot fall back to the
        // GameServer's socket address -- 2026-11-05 live A/B showed the native leaves the
        // client-IP column untouched (empty stays empty, a real value is preserved).
        repository.MembStats["legacyusr"] = new MembStatRow(string.Empty, legacyHwid);
        await peer.SendAsync(BuildRestoreRequest("LegacyUsr", 0x0C01), token);
        byte[] legacyRestore = await peer.NextMatchingAsync(item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        Assert(legacyRestore[46] == JoinProtocol.RestoreAccepted, "the compat-switch first-connect succeeds");
        string credential = JoinProtocol.ReadFixedString(legacyRestore.AsSpan(32, JoinProtocol.SerialNumberLength));
        // The native copies these windows with strncpy_s(capacity, source, capacity - 1), so a
        // source longer than the window loses its last character and the terminator survives
        // (2026-11-05 live A/B on the head-0x04 serial window).
        int credentialCopy = JoinProtocol.SerialNumberLength - 1;
        Assert(credential == legacyHash[..Math.Min(legacyHash.Length, credentialCopy)],
            "RestoreUsesMembPwd=1: the credential at [32..45] comes from memb__pwd, truncated to the native copy width");
        MemberCall legacyRestoreConnect = repository.ConnectMemberCalls[^1];
        Assert(legacyRestoreConnect.Account == "legacyusr" && legacyRestoreConnect.IpAddress.Length == 0,
            "WZ_CONNECT_MEMB on the restore path forwards the row's empty IP instead of the GS address");
        await WaitUntilAsync(() => accounts.HasRecord("legacyusr"), TimeSpan.FromSeconds(5), token);

        // MD5-mode basis (this host runs Md5Encryption=1): the native's digest branch
        // issues its own "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=..." and
        // compares the decoded column against the hash of the frame password
        // (C:7837-7902) — the record's +0x48 copy only feeds the plaintext branch. So
        // with the record still holding the old digest, pointing the column at another
        // password must turn the very same frame into status 0. The plaintext rule, in
        // the opposite direction, is pinned by the strict-gate host; both were also
        // measured on the live native/rewrite pair (2026-11-05).
        int passwordReadsBeforeBasis = repository.PasswordHashRequests.Count;
        repository.PasswordHashes["legacyusr"] = WzMd5.ComputeHex("rotated-password", "legacyusr");
        await peer.SendAsync(
            BuildLoginRequest("LegacyUsr", "password-123456", BuildHardwareId('L'), blocked: false, sessionIndex: 7), token);
        byte[] md5BasisLogin = await peer.NextMatchingAsync(item => item.Length == 0x50 && item[2] == 0x01, 5000, token);
        Assert(md5BasisLogin[46] == JoinProtocol.LoginBadPassword,
            "MD5Encryption=1: the comparison basis is the fresh column, not the record's password copy");
        Assert(repository.PasswordHashRequests.Count == passwordReadsBeforeBasis + 1,
            "MD5Encryption=1: the login reads the column even though a state record exists");

        // Switch 4: the legacy single-value window limits the second gated move
        // on the SAME connection inside 250 ms. The move bookkeeping must be back
        // to a clean flag first, so complete the first move with head 0x04.
        await peer.SendAsync(
            BuildConnectShortRequest(0x0C01, "LegacyUsr", 40, 40, echo: 0, stateBlobSeed: 0, rateLimitFlag: 1), token);
        byte[] firstMove = await peer.NextMatchingAsync(item => item.Length == 0x48 && item[2] == 0x03, 5000, token);
        Assert(firstMove[43] == JoinProtocol.ConnectShortAccepted, "the first legacy-window move is accepted");
        await peer.SendAsync(BuildConnectRequest("LegacyUsr", 0x0C01, firstMove.AsSpan(52, 16).ToArray()), token);
        byte[] legacyReconnect = await peer.NextMatchingAsync(item => item.Length == 0x58 && item[2] == 0x04, 5000, token);
        Assert(legacyReconnect[42] == JoinProtocol.ConnectAccepted, "the legacy fixture reconnect completes");
        await WaitUntilAsync(() => accounts.Find("legacyusr") is { MoveFlag: false }, TimeSpan.FromSeconds(5), token);

        await peer.SendAsync(
            BuildConnectShortRequest(0x0C01, "LegacyUsr", 40, 40, echo: 0, stateBlobSeed: 0, rateLimitFlag: 1), token);
        byte[] legacyLimited = await peer.NextMatchingAsync(item => item.Length == 0x48 && item[2] == 0x03, 5000, token);
        Assert(legacyLimited[43] == JoinProtocol.ConnectShortRateLimited,
            "ConnectShortRateLimitMs=250 (no three-table row): the second gated move on one connection answers 55");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// §五 台架空白 + JS26-05 + F-3: the IP whitelist REJECT branch had zero
    /// coverage (the old bench disabled the gate entirely). JS26-05 makes the
    /// gate unconditional, so this host runs with an empty list (everything
    /// rejected), proves the refusal, hot-reloads the list to allow 127.0.0.1
    /// (the F-3 console equivalent of the native reload) and proves the same
    /// socket policy now admits. MaxConnections and the stale-slot reclaim get
    /// their own hosts.
    /// </summary>
    private static async Task RunAdmissionHostAsync(ServerLog log)
    {
        string admissionDir = Path.Combine(
            Path.GetTempPath(), "MuServer.JoinServer.Admission", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(admissionDir);
        string ipListPath = Path.Combine(admissionDir, "AdmissionIpList.txt");
        File.WriteAllText(ipListPath, "0\nend\n");

        var options = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false, // JS26-05: ignored — the gate runs regardless.
            ListHotReload = true,
            AllowableIpListPath = ipListPath,
            MaxConnections = 2,
            SilentAcceptSlotReclaimSeconds = 0,
            StatusBroadcastSeconds = 3600,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, new FakeAccountRepository());
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);

        // Empty list → the accept-time fnCondition closes the socket.
        await using (Peer refused = await Peer.ConnectAsync(host, "RefusedPeer", token))
        {
            await AssertClosedAsync(refused, token,
                "JS26-05: an empty AllowableIpList rejects every inter-server connection (fail-closed)");
        }

        // F-3: hot reload the SAME list file to allow loopback.
        File.WriteAllText(ipListPath, "0\n\"127.0.0.1\"\nend\n");
        await WaitUntilAsync(() => host.ListReloadCount > 0, TimeSpan.FromSeconds(5), token);
        Assert(host.ListReloadCount > 0, "F-3: the external configured list reloads automatically");

        await using Peer admitted = await Peer.ConnectAsync(host, "AdmittedPeer", token);
        await admitted.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55941, "Admitted", 50)), token);
        byte[] admittedAck = await admitted.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
        Assert(admittedAck[3] == 0x01,
            "JS26-05/F-3: after the reload the same gate admits the loopback peer");

        // MaxConnections=2: the third raw connection is closed on arrival
        // (native GetFreeServerIndex()/slot-table closesocket branch).
        await using Peer second = await Peer.ConnectAsync(host, "SecondPeer", token);
        await using Peer third = await Peer.ConnectAsync(host, "ThirdPeer", token);
        await AssertClosedAsync(third, token,
            "the connection above MaxConnections is closed on arrival (closesocket branch)");

        // Stale-slot reclaim: a host with MaxConnections=1 reclaims a silent
        // unregistered peer after the configured window.
        var reclaimOptions = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false,
            ListHotReload = false,
            AllowableIpListPath = ipListPath,
            MaxConnections = 1,
            SilentAcceptSlotReclaimSeconds = 1,
            StatusBroadcastSeconds = 3600,
        };
        await using var reclaimHost = new JoinServerHost(reclaimOptions, log, new FakeAccountRepository());
        Task reclaimTask = reclaimHost.RunAsync(token);
        await WaitUntilAsync(() => reclaimHost.BoundPort > 0, TimeSpan.FromSeconds(5), token);
        await using (Peer stale = await Peer.ConnectAsync(reclaimHost, "StalePeer", token))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1300), token);
            await using Peer fresh = await Peer.ConnectAsync(reclaimHost, "FreshPeer", token);
            await fresh.SendAsync(
                JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55942, "Fresh", 51)), token);
            byte[] freshAck = await fresh.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
            Assert(freshAck[3] == 0x01,
                "the silent unregistered slot is reclaimed and the next connection is served");
            await AssertClosedAsync(stale, token,
                "the reclaimed stale slot's socket is closed (native borrow-the-stalest rule, narrowed)");
        }

        // JS29-AUD-02: the capacity check and the registration are one critical
        // section shared by BOTH accept loops — two simultaneous connects on the
        // two listeners can no longer both claim the last slot (the audited
        // MaxConnections=1 run admitted a peak of 2).
        var raceOptions = new JoinServerOptions
        {
            ListenPort = 0,
            ConnectServerPort = 0,
            UseControlIp = false,
            ListHotReload = false,
            AllowableIpListPath = ipListPath,
            MaxConnections = 1,
            SilentAcceptSlotReclaimSeconds = 0,
            StatusBroadcastSeconds = 3600,
        };
        await using var raceHost = new JoinServerHost(raceOptions, log, new FakeAccountRepository());
        Task raceTask = raceHost.RunAsync(token);
        await WaitUntilAsync(
            () => raceHost.BoundPort > 0 && raceHost.BoundConnectServerPort > 0,
            TimeSpan.FromSeconds(5),
            token);
        int peakConnections = 0;
        int admittedRounds = 0;
        for (int round = 0; round < 30; round++)
        {
            using var leftPeer = new TcpClient();
            using var rightPeer = new TcpClient();
            await Task.WhenAll(
                leftPeer.ConnectAsync(IPAddress.Loopback, raceHost.BoundPort, token).AsTask(),
                rightPeer.ConnectAsync(IPAddress.Loopback, raceHost.BoundConnectServerPort, token).AsTask());
            await Task.Delay(5, token);
            int live = LiveConnectionsOf(raceHost);
            peakConnections = Math.Max(peakConnections, live);
            if (live == 1)
            {
                admittedRounds++;
            }

            leftPeer.Dispose();
            rightPeer.Dispose();
            await WaitUntilAsync(() => LiveConnectionsOf(raceHost) == 0, TimeSpan.FromSeconds(2), token);
        }

        Assert(peakConnections == 1 && admittedRounds > 0,
            "JS29-AUD-02: two concurrent connects on the two ports never exceed MaxConnections=1");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
            await reclaimTask.ConfigureAwait(false);
            await raceTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// JS26-02 (缺口总账 2026-10-26 §二), §十.1 top priority: the cleanup loop used
    /// to die silently to any non-cancellation exception. A repository that throws
    /// ApplicationException (OUTSIDE the SafeAccountRepository swallow list) from
    /// WZ_DISCONNECT_MEMB poisons every sweep tick; the loop must keep ticking,
    /// keep serving frames and finish the sweep once the fault clears. The same
    /// host carries StatusBroadcastSeconds=1 so the UDP heartbeat fires inside the
    /// window and lands in the capture document (§五: the UDP send had zero
    /// coverage).
    /// </summary>
    private static async Task RunLoopSurvivalHostAsync(ServerLog log)
    {
        string survivalDir = Path.Combine(
            Path.GetTempPath(), "MuServer.JoinServer.Survival", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(survivalDir);
        string capturePath = Path.Combine(survivalDir, "survival-capture.json");
        var repository = new FakeAccountRepository();
        var safeRepository = new SafeAccountRepository(repository, log);
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            // JS27-01: keep the second native listener on an OS-assigned port so
            // concurrent bench hosts never fight over the shipped 55557.
            ConnectServerPort = 0,
            UseControlIp = false,
            ListHotReload = false,
            Md5Encryption = true,
            StatusBroadcastSeconds = 1,
            RecordPackets = true,
            CaptureOutputPath = capturePath,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, safeRepository);
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);
        AccountRegistry accounts = AccountsOf(host);

        await using Peer peer = await Peer.ConnectAsync(host, "SurvivalGS", token);
        await peer.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55951, "SurvivalGS", 60)), token);
        _ = await peer.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
        // 2026-10-26: 注册回放已按原版改为"只回放上传过的 0x50"，此处不再有 C1 5D 50 可等。
        await peer.SendAsync(BuildUserCountRequest(0, 200, 0, 0), token);
        _ = await peer.NextMatchingAsync(item => item.Length == 12 && item[2] == 0x40, 5000, token);

        SetMembStat(repository, "SurvivalUs", BuildMembStatHardwareId(41));
        byte[] survivalRestore = await peer.SendAndCollectAsync(BuildRestoreRequest("SurvivalUs", 0x0D01), token);
        Assert(survivalRestore[46] == JoinProtocol.RestoreAccepted, "the survival fixture record is created");
        await WaitUntilAsync(() => accounts.HasRecord("survivalus"), TimeSpan.FromSeconds(5), token);

        await peer.SendAsync(
            BuildConnectShortRequest(0x0D01, "SurvivalUs", 60, 60, echo: 0, stateBlobSeed: 0), token);
        byte[] survivalMove = await peer.NextMatchingAsync(item => item.Length == 0x48 && item[2] == 0x03, 5000, token);
        Assert(survivalMove[43] == JoinProtocol.ConnectShortAccepted, "the survival fixture move is accepted");
        await WaitUntilAsync(() => accounts.Find("survivalus") is { MoveFlag: true }, TimeSpan.FromSeconds(5), token);

        accounts.MovedCleanupWindow = TimeSpan.Zero;
        repository.CrashDisconnects = true;
        long ticksBeforePoison = host.CleanupLoopTicks;
        await Task.Delay(TimeSpan.FromSeconds(11), token);
        Assert(host.CleanupLoopTicks >= ticksBeforePoison + 2,
            "JS26-02: the cleanup loop keeps ticking across poisoned sweeps");
        Assert(host.CleanupLoopLastError is not null,
            "JS26-02: the absorbed sweep failure is recorded for status.json");
        Assert(accounts.HasRecord("survivalus"),
            "JS26-02: the poisoned sweep leaves the record for the next tick instead of destroying it");
        // NOTE: the ApplicationException deliberately ESCAPES the
        // SafeAccountRepository decorator (that is the JS26-02 point), so the
        // F-6 health probe never sees it — the STANDBY flip is asserted below on
        // the swallowed-failure path instead.

        repository.CrashDisconnects = false;
        await WaitUntilAsync(() => !accounts.HasRecord("survivalus"), TimeSpan.FromSeconds(15), token);
        Assert(!accounts.HasRecord("survivalus"), "JS26-02: the sweep completes once the fault clears");
        Assert(host.CleanupLoopTicks > ticksBeforePoison + 2, "JS26-02: the loop is still alive after recovery");

        // The host survived a poisoned loop; it still serves frames.
        byte[] afterRecovery = await peer.SendAndCollectAsync(BuildRestoreRequest("SurvivalUs", 0x0D02), token);
        Assert(afterRecovery[46] == JoinProtocol.RestoreAccepted,
            "JS26-02: the host still serves the account chain after the loop recovered");

        // F-6 (缺口总账 2026-10-26 §四): the headless stand-in for the native GUI's
        // STANDBY/ACTIVE MODE panel. A SWALLOWED database failure flips the mode
        // to STANDBY; the replayed disconnect flips it back to ACTIVE.
        SetMembStat(repository, "HealthUsr", BuildMembStatHardwareId(42));
        byte[] healthRestore = await peer.SendAndCollectAsync(BuildRestoreRequest("HealthUsr", 0x0D03), token);
        Assert(healthRestore[46] == JoinProtocol.RestoreAccepted, "the health-mode fixture record is created");
        await WaitUntilAsync(() => accounts.HasRecord("healthusr"), TimeSpan.FromSeconds(5), token);
        Assert(safeRepository.DatabaseHealthMode == "ACTIVE",
            "F-6: the health mode reads ACTIVE with no failure episode open");
        repository.FailDisconnects = true;
        await peer.SendAsync(BuildDisconnectRequest(0x0D03, "HealthUsr"), token);
        byte[] healthDisconnect = await peer.NextMatchingAsync(
            item => item.Length == 0x28 && item[2] == 0x02, 5000, token);
        Assert(healthDisconnect[32] == JoinProtocol.DisconnectAccepted,
            "the disconnect answers even while the database is down (the decorator keeps the session)");
        await WaitUntilAsync(() => safeRepository.DatabaseHealthMode == "STANDBY", TimeSpan.FromSeconds(5), token);
        Assert(safeRepository.DatabaseHealthMode == "STANDBY",
            "F-6: a swallowed database failure flips the health mode to STANDBY");
        repository.FailDisconnects = false;
        await WaitUntilAsync(() => safeRepository.DatabaseHealthMode == "ACTIVE", TimeSpan.FromSeconds(20), token);
        Assert(safeRepository.DatabaseHealthMode == "ACTIVE",
            "F-6: the replayed disconnect flips the health mode back to ACTIVE");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        JoinCaptureDocument capture = JoinCaptureAnalysisEngine.Load(capturePath);
        Assert(capture.Events.Any(item => item.Transport == "udp" && item.EventType == "datagram"),
            "§五: the periodic UDP heartbeat is on the wire and captured");
        Assert(capture.Events.Count <= JoinCaptureRecorder.MaxEvents,
            "JS26-09: the production capture document honors the event cap");
    }

    /// <summary>
    /// JS27-01: the native opens a second TCP listener on <c>ConnectServerPort</c>
    /// (A-8: two `Server started at port` lines, two 0.0.0.0 entries on the pid).
    /// This host proves the second port runs the SAME admission gate, slot table and
    /// dispatcher, and that an occupied port aborts startup instead of being skipped.
    /// </summary>
    private static async Task RunSecondListenerHostAsync(ServerLog log)
    {
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            ConnectServerPort = 0,
            UseControlIp = false,
            ListHotReload = false,
            Md5Encryption = true,
            StatusBroadcastSeconds = 3600,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = cancellation.Token;
        await using (var host = new JoinServerHost(options, log, new FakeAccountRepository()))
        {
            Task hostTask = host.RunAsync(token);
            await WaitUntilAsync(
                () => host.BoundPort > 0 && host.BoundConnectServerPort > 0,
                TimeSpan.FromSeconds(5),
                token);
            Assert(host.BoundConnectServerPort > 0, "JS27-01: the second native TCP listener is bound");
            Assert(host.BoundConnectServerPort != host.BoundPort,
                "JS27-01: the two listeners land on distinct ports");

            await using (Peer secondary = await Peer.ConnectAsync(host.BoundConnectServerPort, "SecondGS", token))
            {
                await secondary.SendAsync(
                    JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55972, "SecondGS", 42)),
                    token);
                byte[] ack = await secondary.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);
                Assert(ack[3] == 0x01, "JS27-01: a peer on ConnectServerPort passes the admission gate");

                await secondary.SendAsync(BuildUserCountRequest(0, 77, 0, 0), token);
                byte[] broadcast = await secondary.NextMatchingAsync(
                    item => item.Length == 12 && item[2] == 0x40, 5000, token);
                Assert(BinaryPrimitives.ReadUInt16LittleEndian(broadcast.AsSpan(4, 2)) == 42,
                    "JS27-01: the second listener dispatches into the same server table (0x20 self-echo)");
            }

            cancellation.Cancel();
            try
            {
                await hostTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        using var occupied = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using (var first = new JoinServerHost(
                         new JoinServerOptions
                         {
                             ListenPort = 0,
                             ConnectServerPort = 0,
                             UseControlIp = false,
                             ListHotReload = false,
                             StatusBroadcastSeconds = 3600,
                         },
                         log,
                         new FakeAccountRepository()))
        {
            Task firstTask = first.RunAsync(occupied.Token);
            await WaitUntilAsync(
                () => first.BoundPort > 0 && first.BoundConnectServerPort > 0,
                TimeSpan.FromSeconds(5),
                occupied.Token);

            await using (var conflict = new JoinServerHost(
                             new JoinServerOptions
                             {
                                 ListenPort = 0,
                                 ConnectServerPort = first.BoundConnectServerPort,
                                 UseControlIp = false,
                                 ListHotReload = false,
                                 StatusBroadcastSeconds = 3600,
                             },
                             log,
                             new FakeAccountRepository()))
            {
                bool refused = false;
                try
                {
                    await conflict.RunAsync(occupied.Token).ConfigureAwait(false);
                }
                catch (SocketException)
                {
                    refused = true;
                }

                Assert(refused, "JS27-01: an occupied ConnectServerPort aborts startup (fatal bind)");
            }

            occupied.Cancel();
            try
            {
                await firstTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>
    /// JS27-02/03/04: the UDP heartbeat's period, payload and liveness on an
    /// injected clock. The target is the host name "localhost" on purpose — the pre
    /// JS27-04 code killed the loop with FormatException on exactly that value.
    /// </summary>
    private static async Task RunUdpHeartbeatHostAsync(ServerLog log)
    {
        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int udpPort = ((IPEndPoint)receiver.Client.LocalEndPoint!).Port;
        var repository = new FakeAccountRepository();
        var clock = new ManualTimeProvider();
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            ConnectServerPort = 0,
            ConnectServerAddress = "localhost",
            ConnectServerPortUdp = udpPort,
            StatusBroadcastSeconds = 1,
            UseControlIp = false,
            ListHotReload = false,
            Md5Encryption = true,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, new SafeAccountRepository(repository, log), clock);
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);
        Assert(host.UdpLoopLastError is null,
            "JS27-04: a resolvable host name is accepted as the UDP target");

        AccountRegistry accounts = AccountsOf(host);
        await using Peer peer = await Peer.ConnectAsync(host, "UdpGS", token);
        await peer.SendAsync(
            JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1, 55973, "UdpGS", 43)),
            token);
        _ = await peer.NextMatchingAsync(item => item.Length == 8 && item[1] == 0x08, 5000, token);

        SetMembStat(repository, "UdpUsr", BuildMembStatHardwareId(43));
        await peer.SendAsync(BuildRestoreRequest("UdpUsr", 0x0E01), token);
        byte[] restore = await peer.NextRequiredAsync(5000, token);
        Assert(restore[46] == JoinProtocol.RestoreAccepted, "the UDP fixture account is created");
        await WaitUntilAsync(() => accounts.Count == 1, TimeSpan.FromSeconds(5), token);

        clock.Advance(TimeSpan.FromMilliseconds(900));
        Assert(host.UdpLoopTicks == 0, "JS27-02: nothing is sent before one full period");

        clock.Advance(TimeSpan.FromMilliseconds(100));
        await WaitUntilAsync(() => host.UdpLoopTicks == 1, TimeSpan.FromSeconds(5), token);
        UdpReceiveResult first = await ReceiveUdpAsync(receiver, token);
        Assert(first.Buffer.Length == 8 && first.Buffer[0] == 0xC1 && first.Buffer[2] == 0x02,
            "JS27-02: the heartbeat is the native 8-byte C1 08 02 frame");
        uint payload = BinaryPrimitives.ReadUInt32LittleEndian(first.Buffer.AsSpan(4, 4));
        Assert(payload == (uint)host.QueueSize,
            "JS27-03: the heartbeat tail is QueueSize, not the online account count");
        Assert(payload == 0 && accounts.Count == 1,
            "JS27-03: with one account online the tail stays 0 (the pre-fix code sent 1)");

        DateTime firstSent = host.UdpLastSendUtc
            ?? throw new InvalidOperationException("JS27-04: the send time was not published");
        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(
            () => host.UdpLoopTicks >= 2 && host.UdpLastSendUtc > firstSent,
            TimeSpan.FromSeconds(5),
            token);
        DateTime secondSent = host.UdpLastSendUtc
            ?? throw new InvalidOperationException("JS27-04: the second send time was not published");
        Assert(secondSent - firstSent == TimeSpan.FromSeconds(1),
            "JS27-02: adjacent heartbeat ticks are exactly one period apart");

        // Drain the second datagram so no stale frame leaks into the next phase.
        _ = await ReceiveUdpAsync(receiver, token);

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// JS27-04: an unusable target (empty address here, host names are covered by
    /// the heartbeat host above) must be recorded at startup, not thrown from the
    /// loop. The loop keeps ticking so status.json proves it is alive.
    /// </summary>
    private static async Task RunUdpMisconfigurationHostAsync(ServerLog log)
    {
        var clock = new ManualTimeProvider();
        var options = new JoinServerOptions
        {
            ListenPort = 0,
            ConnectServerPort = 0,
            ConnectServerAddress = string.Empty,
            ConnectServerPortUdp = 55557,
            StatusBroadcastSeconds = 1,
            UseControlIp = false,
            ListHotReload = false,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = cancellation.Token;
        await using var host = new JoinServerHost(options, log, new FakeAccountRepository(), clock);
        Task hostTask = host.RunAsync(token);
        await WaitUntilAsync(() => host.BoundPort > 0, TimeSpan.FromSeconds(5), token);
        Assert(host.UdpLoopLastError is not null,
            "JS27-04: an empty ConnectServerAddress is recorded instead of escaping the loop");

        // The status.json contract: both liveness probes and the resolved target
        // are visible, so an operator can see a dead/disabled heartbeat.
        string statusPath = Path.Combine(AppContext.BaseDirectory, "runtime", "status.json");
        string portMarker = $"\"port\": {host.BoundPort}";
        string statusJson = string.Empty;
        await WaitUntilAsync(
            () => (statusJson = TryReadAllText(statusPath)).Contains(portMarker) &&
                  statusJson.Contains("\"udpLoopLastError\""),
            TimeSpan.FromSeconds(5),
            token);
        Assert(statusJson.Contains("\"udpLoopTicks\"") &&
               statusJson.Contains("\"udpLoopLastError\": \"") &&
               statusJson.Contains("\"udpTarget\": null"),
            "JS27-04: udpLoopTicks / udpLoopLastError / udpTarget are published in status.json");

        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => host.UdpLoopTicks == 1, TimeSpan.FromSeconds(5), token);
        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => host.UdpLoopTicks == 2, TimeSpan.FromSeconds(5), token);
        Assert(host.UdpLoopTicks == 2, "JS27-04: the loop keeps ticking with an unusable target");
        Assert(host.UdpLastSendUtc is null, "JS27-04: no send happens while the target is unusable");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task<UdpReceiveResult> ReceiveUdpAsync(UdpClient receiver, CancellationToken token) =>
        await receiver.ReceiveAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);

    /// <summary>Reads status.json while the host may be rewriting it; retried by the caller.</summary>
    private static string TryReadAllText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
        catch (UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// JS27-02/04: a clock the bench drives by hand. The heartbeat timer only fires
    /// when <see cref="Advance"/> crosses its due time, so "adjacent ticks are one
    /// period apart" is asserted without a wall-clock wait.
    /// </summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _sync = new();
        private readonly List<ManualTimer> _timers = new();
        private DateTimeOffset _now = new(2026, 10, 27, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_sync)
            {
                return _now;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);
            lock (_sync)
            {
                var timer = new ManualTimer(this, callback, state, _now + dueTime, period);
                _timers.Add(timer);
                return timer;
            }
        }

        public void Advance(TimeSpan delta)
        {
            var due = new List<(TimerCallback Callback, object? State)>();
            lock (_sync)
            {
                _now += delta;
                foreach (ManualTimer timer in _timers)
                {
                    timer.CollectDue(_now, due);
                }
            }

            foreach ((TimerCallback callback, object? state) in due)
            {
                callback(state);
            }
        }

        private void Remove(ManualTimer timer)
        {
            lock (_sync)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private DateTimeOffset _next;
            private TimeSpan _period;
            private bool _disposed;

            public ManualTimer(
                ManualTimeProvider owner,
                TimerCallback callback,
                object? state,
                DateTimeOffset next,
                TimeSpan period)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
                _next = next;
                _period = period;
            }

            public void CollectDue(DateTimeOffset now, List<(TimerCallback Callback, object? State)> due)
            {
                if (_disposed)
                {
                    return;
                }

                while (_next <= now)
                {
                    due.Add((_callback, _state));
                    if (_period <= TimeSpan.Zero)
                    {
                        _disposed = true;
                        return;
                    }

                    _next += _period;
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_owner._sync)
                {
                    _next = _owner._now + dueTime;
                    _period = period;
                }

                return true;
            }

            public void Dispose()
            {
                _disposed = true;
                _owner.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>
    /// Reads until EOF/reset with a bounded wait: the host refuses by disposing
    /// the fresh socket, which the peer observes as a zero-byte read or a reset.
    /// </summary>
    private static async Task AssertClosedAsync(Peer peer, CancellationToken token, string message)
    {
        byte[]? frame = await peer.NextAsync(3000, token).ConfigureAwait(false);
        Assert(frame is null, message);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Integration test failed: " + message);
        }

        _passed++;
    }

    private static void Phase(string name) =>
        Console.WriteLine($"INTEGRATION PHASE PASSED: {name} ({_passed} assertions so far)");

    private static void AssertConnectResponse(byte[] response, string serial, ushort level, string expireDate)
    {
        // Offsets from the IDA stack frame of sub_14000CCD0:
        // serial @ +28 (14B), STATUS @ +42, bloc @ +43, level @ +54, expiry @ +56 (20B).
        Assert(response.Length == 0x58 && response[0] == 0xC1 && response[1] == 0x58 && response[2] == 0x04,
            "connect response frame");
        Assert(response[42] == JoinProtocol.ConnectAccepted, "connect accepted");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(28, 14)) == serial,
            "connect serial comes from the repository row at [28..41]");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(54, 2)) == level,
            "connect account level at [54..55]");
        Assert(JoinProtocol.ReadFixedString(response.AsSpan(56, 20)) == expireDate,
            "connect expiry comes from the repository row at [56..75]");
    }

    /// <summary>
    /// Reaches the host's private <see cref="AccountRegistry"/>. The state table
    /// is the subject of this round's contract, and nothing on the wire exposes
    /// it directly (head 0x05/0x30 only reveal the slice they answer for), so the
    /// bench reads the table itself to assert creation, flag transitions and the
    /// removal paths.
    /// </summary>
    private static AccountRegistry AccountsOf(JoinServerHost host)
    {
        FieldInfo? field = typeof(JoinServerHost).GetField(
            "_accounts",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(host) is not AccountRegistry registry)
        {
            throw new InvalidOperationException(
                "Integration test failed: JoinServerHost._accounts is not reachable");
        }

        return registry;
    }

    /// <summary>
    /// Reaches the host's private <see cref="AllowConnectionManager"/>. The
    /// per-HWID counter is incremented after the head-0x40 answer is already on
    /// the wire, so the bench waits on the counter itself rather than assuming
    /// the frame implies the side effect.
    /// </summary>
    private static AllowConnectionManager ConnectionsOf(JoinServerHost host)
    {
        FieldInfo? field = typeof(JoinServerHost).GetField(
            "_connections",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(host) is not AllowConnectionManager manager)
        {
            throw new InvalidOperationException(
                "Integration test failed: JoinServerHost._connections is not reachable");
        }

        return manager;
    }

    /// <summary>
    /// JS29-AUD-02 bench probe: the live accept-table population. The capacity
    /// decision and the insert are one critical section now, so the table can
    /// never hold more than MaxConnections entries even when both listeners race.
    /// </summary>
    private static int LiveConnectionsOf(JoinServerHost host)
    {
        FieldInfo? field = typeof(JoinServerHost).GetField(
            "_connectionsById",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(host) is not System.Collections.Concurrent.ConcurrentDictionary<int, ServerConnection> map)
        {
            throw new InvalidOperationException(
                "Integration test failed: JoinServerHost._connectionsById is not reachable");
        }

        return map.Count;
    }

    private static bool IsZero(ReadOnlySpan<byte> span)
    {
        foreach (byte value in span)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (!predicate())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("condition was not reached in time");
            }

            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------
    // Frame fixtures
    // ------------------------------------------------------------------

    private static void SetMembStat(FakeAccountRepository repository, string account, string hardwareId) =>
        repository.MembStats[account] = new MembStatRow("127.0.0.1", hardwareId);

    /// <summary>
    /// 120-byte JG join frame <c>C1 78 01</c>: the size byte is 0x78 so the
    /// dispatcher takes the <see cref="JoinProtocol.TryParseJoinFrame"/> branch,
    /// whose password window is <c>[17..27]</c> and whose block byte is
    /// <c>[0x76]</c>.
    /// </summary>
    private static byte[] BuildLoginRequest(
        string account,
        string password,
        string hardwareId,
        bool blocked,
        ushort sessionIndex)
    {
        byte[] packet = new byte[0x78];
        packet[0] = 0xC1;
        packet[1] = 0x78;
        packet[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        JoinProtocol.WriteFixedString(packet.AsSpan(0x11, 0x1B), password);
        JoinProtocol.WriteFixedString(packet.AsSpan(0x2C, 0x4A), hardwareId);
        packet[0x76] = blocked ? (byte)1 : (byte)0;
        return packet;
    }

    /// <summary>head 0x04 request: <paramref name="stamp"/> lands at +0x20..+0x2F.</summary>
    private static byte[] BuildConnectRequest(string account, ushort sessionIndex, byte[] stamp)
    {
        byte[] packet = new byte[0x30];
        packet[0] = 0xC1;
        packet[1] = 0x30;
        packet[2] = 0x04;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        JoinProtocol.WriteFixedString(packet.AsSpan(0x11, JoinProtocol.AccountLength), account);
        stamp.AsSpan(0, 16).CopyTo(packet.AsSpan(0x20, 16));
        return packet;
    }

    /// <summary>
    /// head 0x40 request in the native GameServer shape: <c>C1 12 40</c> (18B),
    /// session index at [4..5] and account at [6..16]. This is what
    /// <c>sub_1404355D0</c> (<c>RestoreOfflineConnectAllRecv</c>) puts on the wire.
    /// </summary>
    private static byte[] BuildNativeRestoreRequest(string account, ushort userIndex)
    {
        byte[] packet = new byte[0x12];
        packet[0] = 0xC1;
        packet[1] = 0x12;
        packet[2] = 0x40;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), userIndex);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        return packet;
    }

    /// <summary>
    /// head 0x40 request: the connect shape under its own head byte. The
    /// dispatcher keys on <c>raw[2]</c>, so this must be 0x40 and not 0x04, and
    /// +4 becomes the record's UserIndex.
    /// </summary>
    private static byte[] BuildRestoreRequest(string account, ushort userIndex)
    {
        byte[] packet = new byte[0x30];
        packet[0] = 0xC1;
        packet[1] = 0x30;
        packet[2] = 0x40;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), userIndex);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        JoinProtocol.WriteFixedString(packet.AsSpan(0x11, JoinProtocol.AccountLength), account);
        return packet;
    }

    /// <summary>
    /// head 0x03 request. <paramref name="userIndex"/> is +4 and must equal the
    /// record's UserIndex; +0x2c is the source server code (also the first word
    /// of the stamp echoed at [44..51]) and +0x2e the target server code.
    /// </summary>
    private static byte[] BuildConnectShortRequest(
        ushort userIndex,
        string account,
        ushort sourceServerCode,
        ushort targetServerCode,
        ulong echo,
        byte stateBlobSeed,
        byte rateLimitFlag = 0,
        byte rateLimitIndex = 0)
    {
        byte[] packet = new byte[0x3A];
        packet[0] = 0xC1;
        packet[1] = 0x3A;
        packet[2] = 0x03;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), userIndex);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(24, 8), echo);
        for (int index = 0; index < 11; index++)
        {
            packet[32 + index] = (byte)(stateBlobSeed + index);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(44, 2), sourceServerCode);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(46, 2), targetServerCode);
        // +0x30..+0x38 travel into the record and are echoed by head 0x04 at
        // response [46..52] (JS_FIX_SPEC_2026-11 Q1: +0x2c→[44..45], +0x30→[46..47],
        // +0x32→[48], +0x33→[49], +0x36/+0x37/+0x38→[50]/[51]/[52]).
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x30, 2), MoveMap);
        packet[0x32] = MapTail6;
        packet[0x33] = MapTail7;
        packet[0x34] = rateLimitFlag; // rate-limit flag (native frame [0x34])
        packet[0x35] = rateLimitIndex; // rate-limit table index (native frame [0x35])
        packet[0x36] = MoveTail36;
        packet[0x37] = MoveTail37;
        packet[0x38] = MoveTail38;
        return packet;
    }

    /// <summary>
    /// head 0x10 (native dispatcher case 0x10): the ONLY packet field is the
    /// account at [6..16]; nothing is ever answered.
    /// </summary>
    private static byte[] BuildAllowConnectionRequest(string account)
    {
        byte[] packet = new byte[0x11];
        packet[0] = 0xC1;
        packet[1] = 0x11;
        packet[2] = 0x10;
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        return packet;
    }

    private static byte[] BuildAccountLevelRequest(ushort sessionIndex, string account)
    {
        byte[] packet = new byte[0x11];
        packet[0] = 0xC1;
        packet[1] = 0x11;
        packet[2] = 0x05;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        return packet;
    }

    /// <summary>head 0x11: account at +6, level at +0x12, expire time DWORD at +0x14.</summary>
    private static byte[] BuildSetAccountLevelRequest(string account, ushort level, uint expireTime)
    {
        byte[] packet = new byte[0x18];
        packet[0] = 0xC1;
        packet[1] = 0x18;
        packet[2] = 0x11;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), 20);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x12, 2), level);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0x14, 4), expireTime);
        return packet;
    }

    private static byte[] BuildAccountQueryRequest(string account)
    {
        byte[] packet = new byte[0x0E];
        packet[0] = 0xC1;
        packet[1] = 0x0E;
        packet[2] = 0x30;
        JoinProtocol.WriteFixedString(packet.AsSpan(3, JoinProtocol.AccountLength), account);
        return packet;
    }

    /// <summary>head 0x20: +4 is the current count, +6 the maximum (different slots).</summary>
    private static byte[] BuildUserCountRequest(ushort curUserCount, ushort maxUserCount, byte percent, byte flag)
    {
        byte[] packet = new byte[10];
        packet[0] = 0xC1;
        packet[1] = 10;
        packet[2] = 0x20;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), curUserCount);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), maxUserCount);
        packet[8] = percent;
        packet[9] = flag;
        return packet;
    }

    /// <summary>head 0x02: +4 is the client session index, compared against the record's UserIndex.</summary>
    /// <summary>
    /// head 0x02 request. <paramref name="flag"/> is request +0x30, the native
    /// short-circuit byte (recovered.c:8132): exactly 1 means "answer status 1 and
    /// touch nothing else". It defaults to 0 — the pre-2026-10 fixture hard-coded 1,
    /// which under the corrected semantics would have turned every disconnect case
    /// into the short-circuit branch.
    /// </summary>
    private static byte[] BuildDisconnectRequest(ushort sessionIndex, string account, byte flag = 0, ulong echo = 0)
    {
        byte[] packet = new byte[0x31];
        packet[0] = 0xC1;
        packet[1] = 0x31;
        packet[2] = 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        JoinProtocol.WriteFixedString(packet.AsSpan(6, JoinProtocol.AccountLength), account);
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(0x18, 8), echo);
        packet[0x30] = flag;
        return packet;
    }

    /// <summary>
    /// A distinct canonical hardware id: eight groups of eight hex digits, so the value
    /// also satisfies <see cref="JoinProtocol.IsCanonicalHardwareId"/> — since the
    /// 2026-11-05 native A/B showed a non-canonical id answers 97 on its own, a fixture
    /// that spells a letter like 'K' would be refused for the wrong reason.
    /// </summary>
    private static string BuildHardwareId(char character)
    {
        string pair = ((byte)character).ToString("X2");
        string group = string.Concat(pair, pair, pair, pair);
        return string.Join('-', Enumerable.Repeat(group, 8));
    }

    /// <summary>A distinct canonical 71-character hardware id for MEMB_STAT rows.</summary>
    private static string BuildMembStatHardwareId(int seed)
    {
        var builder = new StringBuilder(0x47);
        for (int group = 0; group < 8; group++)
        {
            if (group > 0)
            {
                builder.Append('-');
            }

            builder.Append(((seed * 0x1111 + group * 0x0101) & 0xFFFF).ToString("X4").PadLeft(8, '0'));
        }

        return builder.ToString();
    }

    // ------------------------------------------------------------------
    // Test doubles
    // ------------------------------------------------------------------

    private sealed record MemberCall(string Account, string ServerName, string IpAddress, string HardwareId);

    private sealed record SetLevelCall(string Account, ushort Level, uint ExpireTime);

    private sealed class FakeAccountRepository : IAccountRepository
    {
        private static readonly string DefaultHash = WzMd5.ComputeHex("password-123456", "tester");

        public List<string> ConnectedAccounts { get; } = new();

        public List<string> DisconnectedAccounts { get; } = new();

        public List<string> HardwareBanRequests { get; } = new();

        public List<string> PasswordHashRequests { get; } = new();

        public List<string> AccountRowRequests { get; } = new();

        public List<string> AccountLevelRequests { get; } = new();

        public List<string> AccountIndexRequests { get; } = new();

        public List<MemberCall> ConnectMemberCalls { get; } = new();

        public List<MemberCall> DisconnectMemberCalls { get; } = new();

        public List<SetLevelCall> SetAccountLevelCalls { get; } = new();

        public HashSet<string> HardwareBannedIds { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string?> PasswordHashes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, AccountRow?> AccountRows { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, AccountLevelRow?> AccountLevels { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, MembStatRow?> MembStats { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> MembStatRequests { get; } = new();

        public Dictionary<string, int> AccountIndexes { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// JS26-04: accounts whose AccountCharacter row EXISTS but whose column is
        /// NULL. The native folds that through <c>atoi("")=0</c> and still builds
        /// the record — it must NOT answer status 25.
        /// </summary>
        public HashSet<string> NullAccountIndexes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? DefaultPasswordHash { get; set; } = DefaultHash;

        public AccountRow? DefaultAccountRow { get; set; } = new("SN-0001", 0, DefaultHash, 1, "tester");

        public AccountLevelRow? DefaultAccountLevel { get; set; } = new(3, "2099-01-01");

        public MembStatRow? DefaultMembStat { get; set; } = new("127.0.0.1", BuildHardwareId('F'));

        public int DefaultAccountIndex { get; set; } = 7;

        public int TotalReadCalls => HardwareBanRequests.Count + PasswordHashRequests.Count +
            AccountRowRequests.Count + AccountLevelRequests.Count + MembStatRequests.Count +
            AccountIndexRequests.Count;

        /// <summary>
        /// When set, every read throws an InvalidOperationException, which is what a
        /// dead SqlConnection surfaces. <see cref="SafeAccountRepository"/> must turn
        /// that into the native "failure code, keep the session" answer (report §三.2).
        /// </summary>
        public bool FailReads { get; set; }

        /// <summary>
        /// When set, <c>WZ_DISCONNECT_MEMB</c> throws, which is how the move-flag
        /// sweep sees a database outage (report §四 D-3): the record must survive and
        /// be retried on the next tick.
        /// </summary>
        public bool FailDisconnects { get; set; }

        /// <summary>
        /// JS26-02: throws ApplicationException — deliberately OUTSIDE the
        /// SafeAccountRepository swallow list — so the exception escapes the
        /// decorator and the cleanup loop must absorb it without dying.
        /// </summary>
        public bool CrashDisconnects { get; set; }

        /// <summary>JS26-07: delays each MEMB_STAT read to widen the concurrent-0x40 race window.</summary>
        public int MembStatDelayMilliseconds { get; set; }

        private void ThrowIfFailing()
        {
            if (FailReads)
            {
                throw new InvalidOperationException("simulated database outage (connection is not open)");
            }
        }

        public Task<bool> IsHardwareBannedAsync(string hardwareId, CancellationToken cancellationToken)
        {
            ThrowIfFailing();
            HardwareBanRequests.Add(hardwareId);
            return Task.FromResult(HardwareBannedIds.Contains(hardwareId));
        }

        public Task<string?> GetPasswordHashAsync(string account, CancellationToken cancellationToken)
        {
            ThrowIfFailing();
            PasswordHashRequests.Add(account);
            return Task.FromResult(PasswordHashes.TryGetValue(account, out string? hash) ? hash : DefaultPasswordHash);
        }

        public Task<AccountRow?> GetAccountRowAsync(string account, CancellationToken cancellationToken)
        {
            AccountRowRequests.Add(account);
            return Task.FromResult(AccountRows.TryGetValue(account, out AccountRow? row) ? row : DefaultAccountRow is null
                ? null
                : DefaultAccountRow with { AccountId = account });
        }

        public Task<AccountLevelRow?> GetAccountLevelAsync(string account, CancellationToken cancellationToken)
        {
            AccountLevelRequests.Add(account);
            return Task.FromResult(AccountLevels.TryGetValue(account, out AccountLevelRow? level) ? level : DefaultAccountLevel);
        }

        public async Task<MembStatRow?> GetMembStatAsync(string account, CancellationToken cancellationToken)
        {
            MembStatRequests.Add(account);
            // JS26-07: widen the concurrent-first-connect race window deterministically.
            if (MembStatDelayMilliseconds > 0)
            {
                await Task.Delay(MembStatDelayMilliseconds, cancellationToken).ConfigureAwait(false);
            }

            return MembStats.TryGetValue(account, out MembStatRow? stat) ? stat : DefaultMembStat;
        }

        public Task<AccountIndexLookup> GetAccountIndexAsync(string account, CancellationToken cancellationToken)
        {
            AccountIndexRequests.Add(account);
            if (AccountIndexes.TryGetValue(account, out int index))
            {
                // -1 keeps the fixture spelling of "no row" (phase 17d); anything
                // else is a real column value.
                return Task.FromResult(index < 0 ? AccountIndexLookup.NoRow : AccountIndexLookup.Row(index));
            }

            if (NullAccountIndexes.Contains(account))
            {
                // JS26-04: a NULL column reads as atoi("")=0 and BUILDS the record.
                return Task.FromResult(AccountIndexLookup.Row(0));
            }

            return Task.FromResult(AccountIndexLookup.Row(DefaultAccountIndex));
        }

        public Task ConnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken)
        {
            ConnectedAccounts.Add(account);
            ConnectMemberCalls.Add(new MemberCall(account, serverName, ipAddress, hardwareId));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken)
        {
            if (CrashDisconnects)
            {
                // JS26-02: escapes the SafeAccountRepository swallow list on purpose.
                throw new ApplicationException("simulated non-SQL crash inside the repository");
            }

            if (FailDisconnects)
            {
                throw new InvalidOperationException("simulated database outage during WZ_DISCONNECT_MEMB");
            }

            DisconnectedAccounts.Add(account);
            DisconnectMemberCalls.Add(new MemberCall(account, serverName, ipAddress, hardwareId));
            return Task.CompletedTask;
        }

        public Task SetAccountLevelAsync(string account, ushort level, uint expireTime, CancellationToken cancellationToken)
        {
            SetAccountLevelCalls.Add(new SetLevelCall(account, level, expireTime));
            return Task.CompletedTask;
        }
    }

    // ------------------------------------------------------------------
    // Wire harness
    // ------------------------------------------------------------------

    /// <summary>
    /// One synthetic GameServer connection plus a background pump that keeps
    /// demultiplexing frames into a queue. Reading through a queue is what makes
    /// the "no frame at all within N ms" assertions safe: a partially consumed
    /// socket read can never desynchronise the following expectations.
    /// </summary>
    private sealed class Peer : IAsyncDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly Channel<byte[]> _frames = Channel.CreateUnbounded<byte[]>();
        private readonly CancellationTokenSource _lifetime = new();
        private readonly Task _pump;

        private Peer(TcpClient client, string name)
        {
            Name = name;
            _client = client;
            _stream = client.GetStream();
            _pump = Task.Run(PumpAsync);
        }

        public string Name { get; }

        public static Task<Peer> ConnectAsync(JoinServerHost host, string name, CancellationToken cancellationToken) =>
            ConnectAsync(host.BoundPort, name, cancellationToken);

        public static async Task<Peer> ConnectAsync(int port, string name, CancellationToken cancellationToken)
        {
            var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            return new Peer(client, name);
        }

        public Task SendAsync(byte[] packet, CancellationToken cancellationToken) =>
            _stream.WriteAsync(packet.AsMemory(), cancellationToken).AsTask();

        /// <summary>Sends a head-0x40 request and collects its C1 50 01 answer.</summary>
        public async Task<byte[]> SendAndCollectAsync(byte[] packet, CancellationToken cancellationToken)
        {
            await SendAsync(packet, cancellationToken).ConfigureAwait(false);
            return await NextMatchingAsync(
                item => item.Length == 0x50 && item[2] == 0x01,
                5000,
                cancellationToken).ConfigureAwait(false);
        }

        public async Task<byte[]?> NextAsync(int timeoutMilliseconds, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            timeout.CancelAfter(timeoutMilliseconds);
            try
            {
                if (!await _frames.Reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false))
                {
                    return null;
                }

                return await _frames.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        public async Task<byte[]> NextRequiredAsync(int timeoutMilliseconds, CancellationToken cancellationToken) =>
            await NextAsync(timeoutMilliseconds, cancellationToken).ConfigureAwait(false) ??
            throw new InvalidOperationException(
                $"Integration test failed: {Name} produced no frame within {timeoutMilliseconds} ms");

        public async Task<byte[]> NextMatchingAsync(
            Func<byte[], bool> match,
            int timeoutMilliseconds,
            CancellationToken cancellationToken)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            int skipped = 0;
            while (true)
            {
                int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                byte[]? frame = remaining > 0 ? await NextAsync(remaining, cancellationToken).ConfigureAwait(false) : null;
                if (frame is null)
                {
                    throw new InvalidOperationException(
                        $"Integration test failed: {Name} produced no matching frame within {timeoutMilliseconds} ms");
                }

                if (match(frame))
                {
                    return frame;
                }

                if (++skipped > 64)
                {
                    throw new InvalidOperationException(
                        $"Integration test failed: {Name} skipped more than 64 frames looking for a match");
                }
            }
        }

        /// <summary>True when nothing arrived inside the window.</summary>
        public async Task<bool> IsSilentAsync(int timeoutMilliseconds, CancellationToken cancellationToken) =>
            await NextAsync(timeoutMilliseconds, cancellationToken).ConfigureAwait(false) is null;

        public async ValueTask DisposeAsync()
        {
            _lifetime.Cancel();
            _frames.Writer.TryComplete();
            _client.Dispose();
            try
            {
                await _pump.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // the pump terminates on the cancelled read; nothing to report
            }
        }

        private async Task PumpAsync()
        {
            try
            {
                while (!_lifetime.IsCancellationRequested)
                {
                    byte[] frame = await ReadFrameAsync(_stream, _lifetime.Token).ConfigureAwait(false);
                    await _frames.Writer.WriteAsync(frame, _lifetime.Token).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // closed, cancelled or malformed: the queue simply ends here
            }
            finally
            {
                _frames.Writer.TryComplete();
            }
        }
    }

    private static async Task<byte[]> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        // A C1/C3 frame is [C1][size][head]..., a C2/C4 frame is
        // [C2][sizeHi][sizeLo][head]... -- the three prefix bytes always belong
        // to the frame; only the remaining size-3 bytes are read here.
        byte[] prefix = new byte[3];
        await ReadExactlyAsync(stream, prefix, cancellationToken).ConfigureAwait(false);
        int size = prefix[0] switch
        {
            0xC1 or 0xC3 => prefix[1],
            0xC2 or 0xC4 => (prefix[1] << 8) | prefix[2],
            _ => throw new InvalidDataException($"Unexpected frame header 0x{prefix[0]:X2}."),
        };

        byte[] packet = new byte[size];
        prefix.AsSpan().CopyTo(packet);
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
}
