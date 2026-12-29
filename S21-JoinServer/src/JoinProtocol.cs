using System.Buffers.Binary;
using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// Wire layouts recovered from the native JoinServer (Ghidra project
/// JoinServerRecovered, dispatcher FUN_14000a0e9 and handlers
/// FUN_14000a870 / baf0 / c3c0 / c950 / cb60). All offsets are absolute
/// packet offsets including the C1 header byte.
///
/// Field-exact response tails beyond {server, account(s), result} are
/// zero-padded best-effort and marked TODO: they must be diffed against a
/// live A/B capture of the original JoinServer before trusting field
/// semantics downstream. The critical contract (head codes, result codes,
/// SQL side effects, account echo offsets) is taken directly from the
/// recovered code paths.
/// </summary>
internal static class JoinProtocol
{
    public const int AccountLength = 11;
    public const int PasswordLength = 12;
    public const int NameLength = 50;
    public const int SerialNumberLength = 14;
    public const int ExpireDateLength = 20;

    // ---- Result codes (byte [46] of the C1 50 01 login response) ----
    // VERIFIED BY LIVE A/B against the original JoinServer (2026-09-16),
    // account 1111 / memb__pwd '1111' in MEMB_INFO, MD5Encryption=0,
    // BanMacInfo empty, HardwareIdExceptionList holding one canonical id.
    //   success (password matched)                 -> 1
    //   password mismatch / empty / short          -> 0
    //   account not present in MEMB_INFO           -> 2
    //   HWID fails ^[0-9A-F]{8}(-[0-9A-F]{8}){7}$  -> 97 (0x61)
    // NOTE: the native ALSO sends a full 80-byte C1 50 01 frame on the 97
    // path -- it does not silently drop the connection.
    public const byte LoginSuccess = 1;
    public const byte LoginBadPassword = 0;
    public const byte LoginAccountNotFound = 2;
    public const byte LoginHardwareBanned = 0x61;
    /// <summary>
    /// <c>[46] = 3</c> — duplicate login. Reached only from the plaintext branch
    /// (<c>DAT_1402F7E80 == 0</c>, <c>recovered.c:7795-7833</c>): the frame
    /// password matched the state record's <c>+0x48</c> copy and the record still
    /// exists, i.e. the account is online on another server. Native sends this
    /// 80-byte answer first, then pushes <c>C1 20 30</c> to the owning slot found
    /// by comparing <c>(&amp;DAT_1443081cc)[slot]</c> with the record's server code
    /// (<c>C:7804-7828</c>) and returns without touching the record.
    /// <para>
    /// EVIDENCE GAP §九 乙档 7: the same label is jumped to from the MD5 branch
    /// (<c>LAB_14000b86a</c> is shared), but the Ghidra control flow around
    /// <c>C:7791-7800</c> is broken, so whether the digest branch can also reach
    /// result 3 needs a live double-login capture.
    /// </para>
    /// </summary>
    public const byte LoginDuplicate = 3;

    // ---- Response frame heads ----
    // Each value is the immediate the native stores into its frame buffer as a
    // little-endian word, i.e. [0]=0xC1 and [1]=the byte below. For the frames
    // dispatched as sub_140018B50(slot, buf, buf[1]) the head byte doubles as
    // the total length. Verified against the disassembly of every dispatcher
    // case in sub_14000A890; the head-by-head table lives in
    // docs/JoinServer_现状总账_2026-09-16.md section 3.
    public const byte RespHeadRegistrationAck = 0x08; // head 0x00 -> C1 08 00 01 00 00 00 00, 8B (imm 0x010008C1)
    public const byte RespHeadLogin = 0x50;       // head 0x01 -> C1 50 01, 80B (imm 0x50C1)
    public const byte RespHeadDisconnect = 0x28;  // head 0x02 -> C1 28 02, 40B (imm 0x28C1)
    public const byte RespHeadConnectShort = 0x48; // head 0x03 -> C1 48 03, 72B (imm 0x48C1)
    public const byte RespHeadConnect = 0x58;     // head 0x04 -> C1 58 04, 88B (imm 0x58C1)
    public const byte RespHeadAccountLevel = 0x38; // head 0x05 -> C1 38 05, 56B (imm 0x38C1)
    public const byte RespHeadUserCount = 0x40;   // head 0x20 -> C1 0C 40, 12B
    public const byte RespHeadAccountNotify = 0x42; // head 0x30 -> C1 28 42, 40B
    public const byte RespHeadServerInfo = 0x5D;  // head 0x00 / 0x50 -> C1 5D 50, 93B
    /// <summary>
    /// <c>C1 06 41</c> — 6-byte slot-gone frame blast to the remaining slots when
    /// a registered server disconnects (<c>FUN_140017ea0 @ C:17598-17608</c>).
    /// See <see cref="BuildOfflineBroadcast"/>.
    /// </summary>
    public const byte RespHeadOffline = 0x41;
    // NOTE: head 0x40 (restore) reuses RespHeadLogin -- sub_14000D480 stores the
    // same 0x50C1 immediate as the login handler, NOT the connect handler's 0x58C1.

    // ---- head 0x02 (disconnect) status byte at [32] ----
    // sub_14000C3F0 initialises v15 = 1 and only clears it on the failure paths
    // (WZ_StateLoad failed, state/session mismatch, or a repeat inside the 0x7530
    // ms window). The rewrite used to answer 0 unconditionally, which inverted
    // the meaning of every successful disconnect.
    public const byte DisconnectAccepted = 1;
    public const byte DisconnectRejected = 0;
    public const int DisconnectRateLimitMs = 0x7530; // 30000

    // ---- head 0x04 (connect) status byte at [42] ----
    // sub_14000CCD0: n4_1 starts at 1, becomes 4 when WZ_StateLoad fails, the
    // state blob is empty or the ticket does not match, and 2 when the MEMB_INFO
    // or WZ_GetAccountLevel row is missing.
    public const byte ConnectAccepted = 1;
    public const byte ConnectRowMissing = 2;
    public const byte ConnectRejected = 4;

    // ---- head 0x40 (restore) status byte at [46] ----
    public const byte RestoreAccepted = 1;
    public const byte RestoreFailed = 25; // 0x19, taken by every failure path (LABEL_59 / LABEL_60)

    // ---- head 0x03 status byte at [43] ----
    public const byte ConnectShortAccepted = 1;
    public const byte ConnectShortFailed = 0;
    public const byte ConnectShortRateLimited = 55; // 0x37

    /// <summary>
    /// head 0x00 registration (<c>C1 3A 00</c>, 58 bytes).
    /// <para>
    /// <b><paramref name="Id"/> (frame <c>[3]</c>) is a DECLARED value, not a gate
    /// input</b> (C-09): it is stored on <see cref="ServerRegistry.RegisteredServer"/>
    /// for diagnostics and has zero readers — every routing decision keys on
    /// <paramref name="ServerCode"/> (<c>[0x38..0x39]</c>), capacity keys on the
    /// slot table, and the acknowledgement does not echo it. Nothing in this
    /// codebase may start branching on it without new native evidence.
    /// </para>
    /// </summary>
    public readonly record struct RegistrationRequest(byte Id, ushort Port, string Name, ushort ServerCode);

    /// <summary>
    /// head 0x01 request. <paramref name="PasswordBytes"/> carries the raw
    /// NUL-terminated password window exactly as it arrived on the wire; the
    /// native hands the frame pointer straight to the digest routine
    /// (<c>sub_14000B0D0</c> → <c>FUN_140001550</c>, strlen + update, no
    /// transcoding), so anything that re-encodes the window changes the digest.
    /// </summary>
    public readonly record struct LoginRequest(
        ushort SessionIndex,
        string Account,
        string Password,
        string HardwareId,
        bool BlockedFlag,
        ReadOnlyMemory<byte> PasswordBytes = default);

        /// <summary>
    /// head 0x02 request. <c>+4</c> is the client session index (the native echoes
    /// it into the response at [4..5]); it is NOT a server code — the record's
    /// server code comes from the connection's registration slot.
    /// <para>
    /// <paramref name="Flag"/> is request <c>+0x30</c>: when it is exactly 1 the
    /// native skips every gate and answers status 1 without touching the record
    /// or the database (<c>recovered.c:8132</c> — the short-circuit is taken
    /// <b>before</b> the state lookup). <paramref name="Echo"/> is the qword at
    /// <c>+0x18</c>, copied unconditionally into response <c>[24..32)</c>
    /// (<c>C:8128</c>).
    /// </para>
    /// </summary>
    public readonly record struct DisconnectRequest(
        ushort SessionIndex,
        string Account,
        byte Flag,
        ulong Echo = 0,
        ReadOnlyMemory<byte> AccountWindow = default);

        /// <summary>
    /// head 0x04 / 0x40 request. <paramref name="SessionIndex"/> is request
    /// <c>+4</c> (client session index, echoed into [4..5]).
    /// <paramref name="Ticket"/> is request <c>+0x20..0x2F</c>: on head 0x04 it is
    /// the 16-byte state stamp head 0x03 handed back, on head 0x40 it is ignored.
    /// <para>
    /// CORRECTION (2026-10-25, first-hand): this struct used to carry an
    /// <c>Identity</c> qword read from request <c>+0x18</c>. Neither native handler
    /// reads such a field. Head 0x04 (<c>JoinServer_recovered.c:8684-8685</c>)
    /// copies request <c>+0x11..+0x1B</c> as the <b>11-byte account echo</b>, so
    /// <c>+0x18..+0x1B</c> is the tail of that string, and <c>+0x1C..+0x1F</c> is
    /// never read at all. Head 0x40 (<c>:9145-9310</c>) reads only <c>+4</c>,
    /// <c>+6</c> and <c>+0xD</c>. The eight bytes that the
    /// <c>C1 20 30</c> / sweep-<c>C1 28 02</c> / 0x04-reply frames carry at
    /// <c>[24..31]</c> / <c>[80..87]</c> come from <b>record <c>+0x40</c></b>, which
    /// the head-0x40 builder fills from <c>SELECT AccountIndex FROM
    /// AccountCharacter</c> (<c>:9286-9295</c>, <c>local_f8 = local_140</c>) — never
    /// from the request. See <see cref="AccountSession.AccountIndex"/>.
    /// </para>
    /// </summary>
    public readonly record struct ConnectRequest(
        ushort SessionIndex,
        string Account,
        string AccountEcho,
        ReadOnlyMemory<byte> Ticket,
        string HardwareId,
        ReadOnlyMemory<byte> AccountWindow = default,
        ReadOnlyMemory<byte> AccountEchoWindow = default);

    /// <summary>
    /// head 0x20 request. The native stores the two words at different slots and
    /// broadcasts them in different positions: <c>req+4 → CurUserCount</c>
    /// (<c>DAT_1443081d8</c>, dispatched to frame [6..7]) and
    /// <c>req+6 → MaxUserCount</c> (<c>DAT_1443081dc</c>, frame [8..9]).
    /// Evidence: dispatcher case 0x20 at
    /// <c>JoinServer_recovered.c:7310-7321</c>, and the capacity gate of head 0x03
    /// at <c>:8404</c> which compares <c>[0x1d8] &lt; [0x1dc]</c> to decide there
    /// is room. Reading <c>+6</c> twice (the previous revision) made the target
    /// server look permanently full and rejected every 0x03 move.
    /// </summary>
    public readonly record struct UserCountUpdate(ushort CurUserCount, ushort MaxUserCount, byte Percent, byte Flag);

    public static bool TryParseRegistration(ReadOnlySpan<byte> packet, out RegistrationRequest registration)
    {
        registration = default;
        // C-05 (台账 JS-C): the native registration handler reads its fields at fixed
        // offsets ([3], [4..5], [6..6+NameLength), [0x38..0x39]) and never inspects the
        // declared length beyond what the frame reader already enforced, so a declared
        // length ABOVE 0x3A is still a valid registration. Requiring exact equality
        // rejected longer frames the native accepts; the buffer floor below keeps the
        // fixed-offset reads in bounds.
        if (packet.Length < 0x3A || packet[0] != 0xC1 || packet[1] < 0x3A || packet[2] != 0x00)
        {
            return false;
        }

        registration = new RegistrationRequest(
            packet[3],
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, NameLength)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(0x38, 2)));
        return true;
    }

    public static byte[] BuildRegistration(RegistrationRequest registration)
    {
        byte[] packet = new byte[0x3A];
        packet[0] = 0xC1;
        packet[1] = 0x3A;
        packet[2] = 0x00;
        packet[3] = registration.Id;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), registration.Port);
        WriteFixedString(packet.AsSpan(6, NameLength), registration.Name);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x38, 2), registration.ServerCode);
        return packet;
    }

    /// <summary>
    /// <c>C1 08 00 01 00 00 00 00</c> — the 8-byte acknowledgement the native
    /// dispatcher sends back to the server that just registered.
    /// <para>
    /// Evidence: <c>sub_14000A890</c> case 0 begins with
    /// <c>n16779457 = 16779457;</c> followed by
    /// <c>sub_140018B50(&amp;qword_1443155E0, slot, &amp;n16779457, 8)</c>. The immediate
    /// 16779457 is <c>0x010008C1</c>, which little-endian is exactly the byte
    /// string below. The ack is emitted <b>before</b> the server table is written
    /// and before the <c>C1 5D 50</c> server-list broadcast.
    /// </para>
    /// <para>
    /// The GameServer blocks on this frame before it treats registration as
    /// complete, so omitting it stalls the upstream handshake.
    /// </para>
    /// </summary>
    public static byte[] BuildRegistrationAck() =>
        [0xC1, RespHeadRegistrationAck, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00];

    public static bool TryParseLogin(ReadOnlySpan<byte> packet, out LoginRequest login)
    {
        login = default;
        if (packet.Length < 0x30 || packet[0] != 0xC1 || packet[2] != 0x01)
        {
            return false;
        }

        ReadOnlySpan<byte> passwordWindow = packet.Slice(0x11, 0x1B);
        login = new LoginRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, AccountLength)),
            ReadFixedString(passwordWindow),
            packet.Length >= 0x2C + 0x4A
                ? ReadFixedString(packet.Slice(0x2C, 0x4A))
                : string.Empty,
            packet.Length > 0x76 && packet[0x76] != 0,
            ReadFixedBytes(passwordWindow, passwordWindow.Length));
        return true;
    }

    /// <summary>
    /// JG join frame (C1 78 01, 120B) sent by the native GameServer on client login:
    /// frame[1]=0x78 is the SIZE byte (120), frame[2]=0x01 is the head; the frame carries
    /// PLAINTEXT fields — account@6(10B, NUL-terminated @16), password@17(10B, NUL @27),
    /// client session index@4(2B), hardware-id string@0x2C(44), MD5 flag@118. The GS side
    /// already de-obfuscated the client bytes (XOR FC/CF/AB per field); the native JS login
    /// handler (sub_14000B0D0) reads account via strlen(frame+6) with no further decoding.
    /// Evidence: GS sub_14041D6A0 pack sequence + JS sub_14000B0D0 field reads — 2026-09-15.
    /// Parses into the same LoginRequest shape so the existing login pipeline handles it.
    /// </summary>
    public static bool TryParseJoinFrame(ReadOnlySpan<byte> packet, out LoginRequest login)
    {
        login = default;
        if (packet.Length < 0x1C || packet[0] != 0xC1 || packet[1] != 0x78 || packet[2] != 0x01)
        {
            return false;
        }

        // password window runs to the HWID area start (MD5 mode carries a 32-char
        // hash; plaintext mode is NUL-terminated by the [27] terminator — native
        // sub_14000B0D0 strcmps frame+17 with no fixed window)
        ReadOnlySpan<byte> passwordWindow = packet.Slice(17, Math.Min(27, packet.Length - 17));
        login = new LoginRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, 11)),
            ReadFixedString(passwordWindow),
            packet.Length >= 0x2C + 74
                ? ReadFixedString(packet.Slice(0x2C, 74))
                : string.Empty,
            // Native sub_14000B0D0 reads the block byte at *(char*)(req+0x76) for
            // EVERY frame shape and returns without answering when it is set. The
            // 120-byte JG frame carries that byte inside the frame, so hard-coding
            // false here let a blocked account walk the whole login path.
            packet.Length > 0x76 && packet[0x76] != 0,
            ReadFixedBytes(passwordWindow, passwordWindow.Length));
        return true;
    }

    /// <summary>
    /// C1 50 01 — 80-byte login response.
    /// Layout VERIFIED BY LIVE A/B against the original JoinServer (2026-09-16).
    /// The native send call is <c>sub_140018B50(slot, &amp;frame, frame[1])</c>, i.e. the
    /// frame is self-describing: byte [1] is simultaneously the head discriminator
    /// and the total length (0x50 = 80).
    /// <para>
    /// <b>Which bytes the native actually writes.</b> sub_14000B0D0 stores into the
    /// 80-byte buffer at exactly six places and nowhere else:
    /// <code>
    /// +0..1  (2B)  WORD  0x50C1   head + length
    /// +2     (1B)  BYTE  1
    /// +4..5  (2B)  WORD  *(req+4) session index, little-endian
    /// +6..13 (8B)  movsd          from req+6
    /// +13..16(4B)  DWORD          from req+7  (the pair covers the 11B account)
    /// +46    (1B)  BYTE  result code
    /// </code>
    /// Every other byte -- 3, 17-45 and 47-79 -- is <b>never written</b>. What the
    /// original puts on the wire there is stale stack: the frame occupies a reused
    /// stack slot, so it typically still holds the WZ_StateLoad buffer and the
    /// previous response. That is why live captures show plausible-looking values
    /// in those slots (an account string at +32, an expiry date at +54, 0x01 at
    /// +24 and +48, and even a stack address such as <c>c6 80 fa 7f</c> at +74)
    /// that change between runs and are <b>not</b> protocol fields.
    /// </para>
    /// <para>
    /// This rewrite populates the two uncontested fields ([46] result, and on
    /// success the expiry date at [54..73]) plus the values observed consistently
    /// enough to be safe for downstream consumers ([24]=1, [32..42]=account,
    /// [48]=1), and leaves the genuinely uninitialised bytes at zero. A byte-exact
    /// match for the stale-stack bytes is neither achievable nor meaningful.
    /// </para>
    /// <para>
    /// RE-CONFIRMED 2026-11 against the recovered dump (<c>recovered.c:7594-7940</c>,
    /// see <c>_三季逐函数对比/build/gap_js/JS_FIX_SPEC_2026-11.md</c> Q3): the ONLY
    /// written bytes are <c>[0..2]</c>, <c>[4..5]</c> (request +4), <c>[6..16]</c>
    /// (the account echoed from the request) and <c>[46]</c>. Everything else —
    /// including <c>[24]</c>, <c>[32..42]</c>, <c>[48]</c> and <c>[54..73]</c> — is
    /// stale stack in the native.
    /// </para>
    /// <para>
    /// <b>2026-11-05 live A/B reversed the 2026-10-24 report §7.2 Q3 reading.</b> Q3
    /// claimed the native writes only <c>[46]</c> here and leaves <c>[24]</c>,
    /// <c>[32..45]</c>, <c>[48]</c> and <c>[54..73]</c> as stale stack, so this frame
    /// zeroed them and put the real content behind <c>LoginResponseLegacyFill</c>.
    /// Harvesting the native's <i>success</i> answer (head 0x01 with a matching
    /// password) shows those windows are protocol fields, and two DB mutations name
    /// their sources: <c>bloc_code</c> 0→3 moves <c>[47]</c>, <c>AccountLevel</c> 0→4
    /// moves <c>[52..53]</c>, <c>AccountExpireDate</c> moves the formatted text at
    /// <c>[54..73]</c>, and <c>[32..45]</c> carries <c>sno__numb</c> (blank-padded)
    /// when <c>ChangePersonalCode=0</c> but the password column when <c>=1</c> — the
    /// same credential-selection rule and the same window as the 0x40 success answer.
    /// <c>[24..31]</c> carries the AccountIndex. The refusal answers (0/2/97) leave
    /// every one of those windows unwritten on the native (measured: residue), so they
    /// stay zero here; that also retires <c>LoginResponseLegacyFill</c>, which filled
    /// them with constants and with the account instead of the credential.
    /// </para>
    /// </summary>
    public static byte[] BuildLoginResponse(
        ushort serverCode,
        string account,
        byte result,
        long accountIndex = 0,
        string credential = "",
        byte blocCode = 0,
        uint memberGuid = 0,
        ushort accountLevel = 0,
        string accountExpireDate = "")
    {
        byte[] packet = new byte[0x50];
        packet[0] = 0xC1;
        packet[1] = RespHeadLogin;
        packet[2] = 0x01;

        string normalized = NormalizeAccount(account);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), serverCode);

        WriteFixedString(packet.AsSpan(6, AccountLength), normalized);

        packet[46] = result;

        if (result is LoginSuccess or LoginDuplicate)
        {
            BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(24, 8), accountIndex);
            WriteFixedString(packet.AsSpan(32, SerialNumberLength), credential);
            packet[47] = blocCode;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(48, 4), memberGuid);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(52, 2), accountLevel);
            WriteFixedString(packet.AsSpan(54, ExpireDateLength), accountExpireDate);
        }

        return packet;
    }

    public static bool TryParseDisconnect(ReadOnlySpan<byte> packet, out DisconnectRequest disconnect)
    {
        disconnect = default;
        if (packet.Length < 0x31 || packet[0] != 0xC1 || packet[2] != 0x02)
        {
            return false;
        }

        disconnect = new DisconnectRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, AccountLength)),
            packet[0x30],
            packet.Length >= 0x20 ? BinaryPrimitives.ReadUInt64LittleEndian(packet.Slice(0x18, 8)) : 0UL,
            packet.Slice(6, AccountLength).ToArray());
        return true;
    }

    /// <summary>
    /// C1 28 02 — 40-byte disconnect response (sub_14000C3F0 immediate 10433 =
    /// 0x28C1, buffer dispatched as <c>sub_140018B50(slot, &amp;frame, 40)</c>).
    /// <para>
    /// The native buffer is the 40-byte stack slot based at <c>n10433</c>
    /// (rbp-0xD0); the field offsets below are computed from the IDA frame:
    /// <code>
    /// n10433  rbp-0xD0  -&gt; +0    head word 0x28C1
    /// n2      rbp-0xCE  -&gt; +2    constant 2
    /// v13     rbp-0xCC  -&gt; +4    request word at +4
    /// v14     rbp-0xCA  -&gt; +6    26-byte region filled from the request
    /// v15     rbp-0xB0  -&gt; +32   status byte: 1 on the normal path, 0 on failure
    /// local_1c0         -&gt; +24   *(qword*)(req+0x18), copied unconditionally
    ///                            (recovered.c:8128, the statement before the
    ///                            [0x30] short-circuit gate)
    /// </code>
    /// NOTE: the status byte sits at <b>+32</b>, not +0x31. The previous revision
    /// wrote to packet[0x31] on a 40-byte buffer, which threw
    /// IndexOutOfRangeException at runtime.
    /// </para>
    /// <para>
    /// <paramref name="echoOrIdentity"/> feeds <c>[24..32)</c>. The 0x02 handler
    /// passes the request's own <c>+0x18</c> (that is where the GameServer keeps the
    /// account index it was handed by the 0x01/0x40 reply); the session-sweep push
    /// (<c>FUN_14000dc30</c>) has no request to echo and passes record <c>+0x40</c>,
    /// which is <see cref="AccountSession.AccountIndex"/> — see C:9290-9295.
    /// </para>
    /// </summary>
    /// <para>
    /// <paramref name="accountWindow"/> is the request's raw 11-byte account window.
    /// Head 0x02 answers with a raw copy of it (<c>C:8125-8131</c>), so the sender's
    /// case and the bytes after its NUL survive; pass it whenever the answer belongs
    /// to a request. The session-sweep push has no request to echo and keeps using
    /// <paramref name="account"/> (the record's normalized name).
    /// </para>
    /// </summary>
    public static byte[] BuildDisconnectResponse(
        ushort userIndex,
        string account,
        byte result,
        ulong echoOrIdentity = 0,
        ReadOnlyMemory<byte> accountWindow = default)
    {
        byte[] packet = new byte[0x28];
        packet[0] = 0xC1;
        packet[1] = RespHeadDisconnect;
        packet[2] = 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), userIndex);
        if (accountWindow.Length >= AccountLength)
        {
            WriteAccountWindow(packet.AsSpan(6, AccountLength), accountWindow.Span, lowercaseAccount: false);
        }
        else
        {
            WriteFixedString(packet.AsSpan(6, AccountLength), account);
        }

        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(24, 8), echoOrIdentity);
        packet[32] = result;
        return packet;
    }

    public static bool TryParseConnect(ReadOnlySpan<byte> packet, out ConnectRequest connect) =>
        TryParseConnect(packet, 0x04, out connect);

    /// <summary>
    /// head 0x40 restore. The native <b>GameServer</b> sender
    /// (<c>sub_1404355D0</c>, <c>RestoreOfflineConnectAllRecv</c>) emits the short
    /// 18-byte shape <c>C1 12 40</c>: <c>[4..5]</c> = session index and
    /// <c>[6..16]</c> = account. The native handler <c>sub_14000D480</c> reads only
    /// <c>+4</c>, <c>+6</c> and <c>+0xD</c>, so the 48-byte head-0x04 shape (kept
    /// for the bench and for callers that still send the wide form) is optional
    /// data on this head, not a requirement.
    /// <para>
    /// The 2026-10-25 fix: requiring <c>&gt;= 0x30</c> here dropped every real
    /// GS restore frame, so the state record was never created.
    /// </para>
    /// </summary>
    public static bool TryParseRestore(ReadOnlySpan<byte> packet, out ConnectRequest connect)
    {
        connect = default;
        if (packet.Length < 0x12 || packet[0] != 0xC1 || packet[2] != 0x40)
        {
            return false;
        }

        // The short frame ends at +0x11; the account echo (0x11) and ticket (0x20)
        // only exist on the wide shape and stay empty on the native GameServer frame.
        byte[] ticket = packet.Length >= 0x30 ? packet.Slice(0x20, 16).ToArray() : [];
        connect = new ConnectRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, AccountLength)),
            packet.Length >= 0x1C ? ReadFixedString(packet.Slice(0x11, AccountLength)) : string.Empty,
            ticket,
            HardwareId: string.Empty,
            AccountWindow: packet.Slice(6, AccountLength).ToArray());
        return true;
    }

    private static bool TryParseConnect(ReadOnlySpan<byte> packet, byte expectedHead, out ConnectRequest connect)
    {
        connect = default;
        if (packet.Length < 0x30 || packet[0] != 0xC1 || packet[2] != expectedHead)
        {
            return false;
        }

        // sub_14000CCD0 (head 0x04) reads exactly these offsets from the request:
        // +4 (u16 session index), +6 (account, 11B, uppercased in place),
        // +0x11 (account echo, 11B — so +0x18..+0x1B are string bytes, not an
        // identity), +0x20..+0x2F (the 16-byte state stamp compared against record
        // +0xC8..+0xD7). It reads no qword at +0x18 and no HWID: that field only
        // exists on the head-0x01 login frame at +0x2C. See the head-0x01 evidence
        // in TryParseLogin.
        byte[] ticket = packet.Slice(0x20, 16).ToArray();
        connect = new ConnectRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, AccountLength)),
            ReadFixedString(packet.Slice(0x11, AccountLength)),
            ticket,
            HardwareId: string.Empty,
            AccountWindow: packet.Slice(6, AccountLength).ToArray(),
            AccountEchoWindow: packet.Slice(0x11, AccountLength).ToArray());
        return true;
    }

    /// <summary>
    /// Value the native leaves at head-0x04 response <c>[80..87]</c> when
    /// <c>WZ_StateLoad</c> found no record: the stack slot keeps its <c>-1</c>
    /// initializer (<c>JoinServer_recovered.c:8691</c>) because the assignment
    /// <c>local_118 = local_f8</c> (<c>:8722</c>) sits inside the "record loaded"
    /// branch. A GameServer that stores this as its session identity then answers
    /// every later reply gate with <c>-1</c>, which is the native behaviour on a
    /// rejected reconnect.
    /// </summary>
    public const ulong NoRecordAccountIndex = ulong.MaxValue;

    /// <summary>
    /// C1 58 04 / C1 58 40 — 88-byte connect response, built by sub_14000CCD0
    /// (head 0x04) after <c>WZ_StateLoad</c> + MEMB_INFO + WZ_GetAccountLevel.
    /// <para>
    /// Offsets are derived from the IDA stack frame of sub_14000CCD0, whose
    /// response buffer is based at <c>n22721</c> (rbp+0):
    /// <code>
    /// +0    (2B)  n22721        head word 0x58C1
    /// +2    (1B)  n4            constant 4
    /// +4    (2B)  v31           request word at +4 (session index)
    /// +6    (11B) v32           account
    /// +17   (11B) v33           account echo
    /// +28   (14B) Destination   sno__numb serial, strncpy_s(0xE, src, 0xD)
    /// +42   (1B)  n4_1          STATUS: 1 default, 2 = MEMB_INFO/WZ_GetAccountLevel
    ///                           row missing (LABEL_27), 4 = state-blob mismatch
    /// +43   (1B)  v38           bloc_code (atoi; -1 when the column is absent)
    /// +44   (2B)  v39           u16 from the state blob (0xFFFF default)
    /// +46   (4B)  v40           u32 from the state blob (0xFFFFFFFF default)
    /// +50   (2B)  v41           u16 from the state blob (0xFF default)
    /// +52   (1B)  v42           u8  from the state blob (0 default)
    /// +54   (2B)  v43           AccountLevel from WZ_GetAccountLevel (atoi, -1 default)
    /// +56   (20B) Destination_1 AccountExpireDate, strncpy_s(0x14, src, 0x13)
    /// +76   (4B)  —             no writer (alignment hole after the 20-byte date)
    /// +80   (8B)  v48           **record +0x40 = the AccountIndex** selected by head
    ///                           0x40 from AccountCharacter and echoed back here
    /// </code>
    /// CORRECTION (2026-09-16): the earlier revision placed the status byte at
    /// +28 and the serial at +40, which shifted every field after the account
    /// echo by two bytes. The status byte is at <b>+42</b>.
    /// </para>
    /// <para>
    /// CORRECTION (2026-10-25): <c>[80..87]</c> was missing entirely, so a
    /// GameServer taking over an account adopted account index <c>0</c> instead of
    /// the record's own. It then sent <c>0</c> as its identity in every later head
    /// (0x02 / 0x03 / 0x05), and JoinServer's own <c>C1 20 30</c> and sweep
    /// <c>C1 28 02</c> pushes — which carry the same record field — stopped matching
    /// what the GameServer holds. The source is <c>C:8722</c>
    /// (<c>local_118 = local_f8</c>, and <c>local_f8</c> is record <c>+0x40</c>
    /// because <c>FUN_140002750</c> maps snapshot <c>+0x10</c> → record <c>+0x40</c>,
    /// <c>:794</c>); the field's writer is <c>C:9290-9295</c>.
    /// </para>
    /// </summary>
    public static byte[] BuildConnectResponse(
        ushort sessionIndex,
        string account,
        string accountEcho,
        byte result,
        string serialNumber,
        byte blocCode,
        ushort accountLevel,
        string accountExpireDate,
        bool seedStateBlob = true,
        ushort lastServerCode = 0xFFFF,
        ushort map = 0,
        byte mapTail6 = 0,
        byte mapTail7 = 0,
        byte moveTail36 = 0,
        byte moveTail37 = 0,
        byte moveTail38 = 0,
        ulong accountIndex = NoRecordAccountIndex,
        ReadOnlyMemory<byte> accountWindow = default,
        ReadOnlyMemory<byte> accountEchoWindow = default)
    {
        byte[] packet = new byte[0x58];
        packet[0] = 0xC1;
        packet[1] = RespHeadConnect;
        packet[2] = 0x04;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        if (accountWindow.Length >= AccountLength)
        {
            // Head 0x04 normalises the account at request +6 in place and copies the
            // whole 11 bytes, so the tail after the NUL survives (live native frame
            // 2026-11-05).
            WriteAccountWindow(packet.AsSpan(6, AccountLength), accountWindow.Span, lowercaseAccount: true);
        }
        else
        {
            WriteFixedString(packet.AsSpan(6, AccountLength), account);
        }

        if (accountEchoWindow.Length >= AccountLength)
        {
            // The second window is copied from request +0x11, which no handler
            // normalises: the sender's own case comes back (live native frame).
            WriteAccountWindow(packet.AsSpan(17, AccountLength), accountEchoWindow.Span, lowercaseAccount: false);
        }
        else
        {
            WriteFixedString(packet.AsSpan(17, AccountLength), accountEcho);
        }

        WriteFixedString(packet.AsSpan(28, SerialNumberLength), serialNumber);
        packet[42] = result;

        // The native only writes bloc_code and the state-blob fields once it has
        // got past the MEMB_INFO lookup. On the early reject paths (status 4, and
        // the status 2 raised by a missing MEMB_INFO row) it returns before
        // touching [43..52], so those bytes stay stale stack -- live A/B showed
        // them holding fragments of the previous HWID. seedStateBlob = false keeps
        // them at zero instead, which is the deterministic choice.
        if (seedStateBlob)
        {
            packet[43] = blocCode;
            // Recovered.c:8755-8761 writes NINE bytes here, and the sources are
            // state-record fields, not constants:
            //   [44..45] record+0xC0  (0x03 request +0x2c)
            //   [46..47] record+0xC4  (0x03 request +0x30)  <- +0xC2 is skipped
            //   [48]     record+0xC6  (0x03 request +0x32)
            //   [49]     record+0xC7  (0x03 request +0x33)
            //   [50]     record+0xE0  (0x03 request +0x36)
            //   [51]     record+0xE1  (0x03 request +0x37)
            //   [52]     record+0xE2  (0x03 request +0x38)
            // [53] has no writer at all (stale stack) -> 0 here.
            // The previous revision wrote 0xFFFF/0xFFFFFFFF placeholders, so a
            // server that had just taken over an account never learned the
            // transfer's last/next server, map or move flags.
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(44, 2), lastServerCode);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(46, 2), map);
            packet[48] = mapTail6;
            packet[49] = mapTail7;
            packet[50] = moveTail36;
            packet[51] = moveTail37;
            packet[52] = moveTail38;
        }

        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(54, 2), accountLevel);
        WriteFixedString(packet.AsSpan(56, ExpireDateLength), accountExpireDate);
        // [80..87] = record +0x40. Independent of seedStateBlob: the native assigns
        // it as soon as WZ_StateLoad returns a record, including on the status-4
        // (stamp mismatch) and status-2 (row missing) paths, and leaves -1 only when
        // no record exists at all.
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(0x50, 8), accountIndex);
        return packet;
    }

    /// <summary>
    /// <c>C1 50 01</c> — 80-byte restore response, built by <c>sub_14000D480</c>
    /// (dispatcher case 0x40). It reuses the login frame shape, NOT the connect
    /// frame: the handler stores the immediate 20673 (<c>0x50C1</c>) and the
    /// status byte at <c>[46]</c>.
    /// <para>
    /// Buffer base <c>local_158</c>: the response is exactly the 80-byte window
    /// <c>-0x158..-0x109</c> (the record save struct starts right after it at
    /// <c>local_108</c>), so each field offset is <c>0x158 - offset_of_var</c>:
    /// <code>
    /// +0    (2B)  local_158  head word 0x50C1  (imm 20673)             C:9091
    /// +2    (1B)  local_156  constant 1                                 C:9092
    /// +4    (2B)  local_154  request word at +4 (session index, echoed)  C:9093
    /// +6    (11B) local_152  account, uppercased in place                C:9110-9111
    /// +24   (8B)  local_140  AccountIndex from AccountCharacter           C:9286-9290
    /// +32   (14B) local_138  memb__pwd / sno__numb (byte_1402F7E63)       C:9214-9224
    /// +46   (1B)  local_12a  status: 1 accepted / 25 (0x19) failed        C:9112
    /// +47   (1B)  local_129  MEMB_INFO.bloc_code, -1 when the column is absent  C:9245-9251
    /// +48   (4B)  local_128  MEMB_INFO.memb_guid, -1 when absent          C:9236-9242
    /// +52   (2B)  local_124  WZ_GetAccountLevel AccountLevel, 0xFFFF absent C:9257-9263
    /// +54   (20B) local_122  AccountExpireDate, strncpy_s(0x14, src, 0x13)  C:9266-9273
    /// </code>
    /// Everything else is never written by the native and stays zero here.
    /// <para>
    /// CORRECTION (2026-10-25): <c>[47..73]</c> was missing, and the head comment of
    /// the handler claimed "the level itself is not carried by the restore frame".
    /// It is — bloc_code, memb_guid, AccountLevel and AccountExpireDate are all read
    /// before the single send at <c>C:9293</c>, so a GameServer that had just been
    /// given the record read zeros across the whole window.
    /// </para>
    /// <para>
    /// On the reject paths the native branches to the send with those slots still
    /// uninitialised (stale stack). The rewrite passes zeros, matching the policy
    /// used for every other never-written window in this file.
    /// </para>
    /// </summary>
    public static byte[] BuildRestoreResponse(
        ushort sessionIndex,
        string account,
        long accountIndex,
        byte status,
        string credential = "",
        byte blocCode = 0,
        uint memberGuid = 0,
        ushort accountLevel = 0,
        string accountExpireDate = "",
        ReadOnlyMemory<byte> accountWindow = default)
    {
        byte[] packet = new byte[0x50];
        packet[0] = 0xC1;
        packet[1] = RespHeadLogin;
        packet[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        if (accountWindow.Length >= AccountLength)
        {
            // The restore handler normalises the account in place and then copies the
            // window raw, so the tail after the NUL reaches the GameServer too
            // (live native frame, 2026-11-05).
            WriteAccountWindow(packet.AsSpan(6, AccountLength), accountWindow.Span, lowercaseAccount: true);
        }
        else
        {
            WriteFixedString(packet.AsSpan(6, AccountLength), NormalizeAccount(account));
        }
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(24, 8), accountIndex);
        // Native Destination is at frame +32 (sub_14000D480 stack frame: n20673
        // at rbp+0, Destination at rbp+0x20). It holds the 14-byte column chosen
        // by byte_1402F7E63 -- memb__pwd when 1, sno__numb otherwise.
        WriteFixedString(packet.AsSpan(32, SerialNumberLength), credential);
        packet[46] = status;
        packet[47] = blocCode;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(48, 4), memberGuid);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(52, 2), accountLevel);
        WriteFixedString(packet.AsSpan(54, ExpireDateLength), accountExpireDate);
        return packet;
    }

    public readonly record struct ConnectShortRequest(
        ushort SessionIndex,
        string Account,
        ulong Echo,
        ReadOnlyMemory<byte> StateBlob,
        ulong Stamp,
        ushort SourceServerCode,
        ushort TargetServerCode,
        byte RateLimitFlag,
        byte RateLimitIndex,
        ReadOnlyMemory<byte> AccountWindow = default);

    /// <summary>
    /// head 0x03 request (native <c>sub_14000C710</c> gate side, <c>C:8405-8423</c>).
    /// <para>
    /// ⚠ The same bytes are read three ways <b>on purpose</b>, do not "fix" this:
    /// <c>[44..51]</c> is the 8-byte stamp the accepted response echoes verbatim
    /// into response <c>[44..51]</c>, while its low half doubles as the
    /// <c>[44..45]</c> source-server-code / <c>[46..47]</c> target-server-code pair
    /// the gates compare. The native response writes request <c>+44</c> back as
    /// one qword and those two u16 halves are exactly the server codes, so the
    /// three views agree by construction — replacing the overlapping reads with
    /// separate fields would break the byte-exact echo.
    /// </para>
    /// </summary>
    public static bool TryParseConnectShort(ReadOnlySpan<byte> packet, out ConnectShortRequest request)
    {
        request = default;
        if (packet.Length < 0x36 || packet[0] != 0xC1 || packet[2] != 0x03)
        {
            return false;
        }

        request = new ConnectShortRequest(
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            ReadFixedString(packet.Slice(6, AccountLength)),
            BinaryPrimitives.ReadUInt64LittleEndian(packet.Slice(24, 8)),
            packet.Slice(32, 11).ToArray(),
            BinaryPrimitives.ReadUInt64LittleEndian(packet.Slice(44, 8)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(44, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(46, 2)),
            packet[52],
            packet[53],
            packet.Slice(6, AccountLength).ToArray());
        return true;
    }

    /// <summary>
    /// <c>C1 48 03</c> — 72-byte response built by <c>sub_14000C710</c>
    /// (dispatcher case 0x03). Buffer base <c>n18625</c> (rbp-0xD0):
    /// <code>
    /// +0    (2B)  n18625    head word 0x48C1  (imm 18625)
    /// +2    (1B)  n3        constant 3
    /// +4    (2B)  v31       request word at +4 (session index, echoed)
    /// +6    (11B) v32[0..]  account, from the request
    /// +24   (8B)  v32[9]    *(qword*)(req+24), echoed verbatim
    /// +32   (11B) v33       *(qword*)(req+32) + *(dword*)(req+39) -- state blob echo
    /// +43   (1B)  n55       status: 1 accepted / 55 (0x37) rate-limited / 0 failed
    /// +44   (8B)  v35       *(qword*)(req+44) on success
    /// +52   (4B)  v35+8     GetTickCount()
    /// +56   (4B)  v35+12    GetTickCount() % 0x2710
    /// +60   (4B)  v36       GetTickCount() % 0x309
    /// +64   (4B)  v36+4     GetTickCount() % 0x22CF
    /// +68   (4B)  local_1c4 remaining seconds on the 55 branch only
    ///                       (recovered.c:8413: (window*1000 - elapsed)/1000)
    /// </code>
    /// The tick-derived tail at [44..67] is written only on the accepted path
    /// (native LABEL_54); on the failure paths those bytes are stale stack and
    /// are left at zero here, matching the policy used for the login response.
    /// <c>[68..72)</c> is written only by the rate-limited branch.
    /// </summary>
    public static byte[] BuildConnectShortResponse(
        ushort sessionIndex,
        string account,
        ulong echo,
        ReadOnlySpan<byte> stateBlob,
        ulong stamp,
        ReadOnlySpan<byte> tickBlock,
        byte status,
        uint retryAfterSeconds = 0,
        ReadOnlyMemory<byte> accountWindow = default)
    {
        byte[] packet = new byte[0x48];
        packet[0] = 0xC1;
        packet[1] = RespHeadConnectShort;
        packet[2] = 0x03;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        if (accountWindow.Length >= AccountLength)
        {
            // Head 0x03 normalises nothing: the live native answered the hostile
            // window back byte for byte, case included (2026-11-05).
            WriteAccountWindow(packet.AsSpan(6, AccountLength), accountWindow.Span, lowercaseAccount: false);
        }
        else
        {
            WriteFixedString(packet.AsSpan(6, AccountLength), account);
        }
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(24, 8), echo);
        stateBlob[..Math.Min(stateBlob.Length, 11)].CopyTo(packet.AsSpan(32, 11));
        packet[43] = status;

        if (status == ConnectShortAccepted)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(44, 8), stamp);
            tickBlock[..Math.Min(tickBlock.Length, 16)].CopyTo(packet.AsSpan(52, 16));
        }
        else if (status == ConnectShortRateLimited)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(68, 4), retryAfterSeconds);
        }

        return packet;
    }

    /// <summary>
    /// The 16-byte tick block head 0x03 writes both into its response at
    /// <c>[52..67]</c> and into the state record at <c>+0xC8</c>
    /// (<c>recovered.c:8477-8483</c> build it, <c>:8495-8496</c> store it,
    /// <c>:8523-8526</c> write it into the record). Head 0x04 later compares the
    /// request's <c>+0x20..+0x2F</c> against it, so the two must be byte-identical.
    /// </summary>
    public static byte[] BuildTickStateStamp(uint tick)
    {
        byte[] stamp = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(stamp.AsSpan(0, 4), tick);
        BinaryPrimitives.WriteUInt32LittleEndian(stamp.AsSpan(4, 4), tick % 0x2710);
        BinaryPrimitives.WriteUInt32LittleEndian(stamp.AsSpan(8, 4), tick % 0x309);
        BinaryPrimitives.WriteUInt32LittleEndian(stamp.AsSpan(12, 4), tick % 0x22CF);
        return stamp;
    }

    public static bool TryParseAccountLevel(ReadOnlySpan<byte> packet, out string account, out ulong echo)
    {
        account = string.Empty;
        echo = 0;
        if (packet.Length < 0x11 || packet[0] != 0xC1 || packet[2] != 0x05)
        {
            return false;
        }

        account = ReadFixedString(packet.Slice(6, AccountLength));
        // sub_14000D270 copies *(qword*)(req+24) straight into the response's
        // [24..31]; carry it through so the echo survives the round trip.
        echo = packet.Length >= 32 ? BinaryPrimitives.ReadUInt64LittleEndian(packet.Slice(24, 8)) : 0;
        return true;
    }

    /// <summary>
    /// <c>C1 38 05</c> — 56-byte account-level response, built by
    /// <c>sub_14000D270</c> (dispatcher case 0x05). Offsets come from that
    /// function's IDA stack frame, whose response buffer is based at
    /// <c>n14529</c> (rbp-0x20):
    /// <code>
    /// +0    (2B)  n14529     head word 0x38C1  (imm 14529)
    /// +2    (1B)  n5         constant 5
    /// +4    (2B)  v35        request word at +4 (session index, echoed)
    /// +6    (11B) v36[0..]   account, from the request
    /// +24   (8B)  v36[9]     *(qword*)(req+24), echoed verbatim
    /// +32   (2B)  v37        AccountLevel from WZ_GetAccountLevel (0xFFFF when
    ///                        the column is absent, 0 when the fetch failed)
    /// +34   (20B) Destination AccountExpireDate, strncpy_s(0x14, src, 0x13)
    /// </code>
    /// CORRECTION (2026-09-16): the earlier revision emitted <c>C1 3C</c> / 60
    /// bytes with serverCode at +3, account at +5, level at +16 and expiry at
    /// +18. That was wrong on the length and on all four offsets, and writing
    /// serverCode to +3 also clobbered the session index at [4..5], which would
    /// make an upstream route the reply to the wrong session.
    /// </summary>
    public static byte[] BuildAccountLevelResponse(
        ushort sessionIndex,
        string account,
        ulong echo,
        ushort accountLevel,
        string accountExpireDate)
    {
        byte[] packet = new byte[0x38];
        packet[0] = 0xC1;
        packet[1] = RespHeadAccountLevel;
        packet[2] = 0x05;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionIndex);
        WriteFixedString(packet.AsSpan(6, AccountLength), account);
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(24, 8), echo);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(32, 2), accountLevel);
        WriteFixedString(packet.AsSpan(34, ExpireDateLength), accountExpireDate);
        return packet;
    }

    public static bool TryParseSetAccountLevel(
        ReadOnlySpan<byte> packet,
        out string account,
        out ushort level,
        out uint expireTime)
    {
        account = string.Empty;
        level = 0;
        expireTime = 0;
        if (packet.Length < 0x18 || packet[0] != 0xC1 || packet[2] != 0x11)
        {
            return false;
        }

        account = ReadFixedString(packet.Slice(6, AccountLength));
        level = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(0x12, 2));
        // Native case 0x11 reads three varargs for
        // "EXEC WZ_SetAccountLevel '%s','%d','%d'": the account at +6, the level at
        // +0x12 and an AccountExpireTime DWORD at +0x14 (recovered.c:7301-7304).
        // The rewrite used to stop after the level and pass a constant 0, which
        // overwrote the expiry column with 0 on every level change.
        expireTime = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(0x14, 4));
        return true;
    }

    /// <summary>
    /// head 0x20 request. <c>+4</c> is the current user count and <c>+6</c> the
    /// maximum (see <see cref="UserCountUpdate"/>); <c>+8</c> and <c>+9</c> are
    /// the two flag bytes the native stores in the slot table and echoes in the
    /// <c>C1 0C 40</c> broadcast.
    /// </summary>
    public static bool TryParseUserCount(ReadOnlySpan<byte> packet, out UserCountUpdate update)
    {
        update = default;
        if (packet.Length < 0x0A || packet[0] != 0xC1 || packet[2] != 0x20)
        {
            return false;
        }

        update = new UserCountUpdate(
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(6, 2)),
            packet.Length > 8 ? packet[8] : (byte)0,
            packet.Length > 9 ? packet[9] : (byte)0);
        return true;
    }

    /// <summary>
    /// C1 0C 40: the 12-byte user-count sync the native server broadcasts to
    /// every other registered server (dispatcher case 0x20, >= 6 s rate limit).
    /// <para>
    /// Byte map taken from <c>JoinServer_recovered.c:7317-7322</c>:
    /// <code>
    /// [0..2]  C1 0C 40
    /// [3]     never written by the native; measured as a constant 01 (JS27-08) -> 0 here
    /// [4..5]  server code of the REGISTERING slot  ((&amp;DAT_1443081cc)[slot*0x44])
    /// [6..7]  CurUserCount                        (DAT_1443081d8 = req+4)
    /// [8..9]  MaxUserCount                        (DAT_1443081dc = req+6)
    /// [10]    req+8   [11] req+9
    /// </code>
    /// <para>
    /// ⚠ <b>JS27-08（2026-10-27）</b>：A/B 实测原版该字节<b>恒为 <c>01</c></b>
    /// （服码 19/20 两个发送方各测一次），与"stale stack"读法不矛盾 —— 栈残值恰好稳定。
    /// 按项目"确定性填值"规矩**不改码**，仍发 <c>0</c>；
    /// <b>若真 GameServer 读 <c>[3]</c>，必须改为 <c>01</c></b>。
    /// 同类"never written"句另见 <see cref="BuildAccountNotification"/>、
    /// <see cref="BuildForceLogout"/>、<see cref="BuildOfflineBroadcast"/>，那些字节未实测，保持 0。
    /// </para>
    /// The previous revision wrote userCount at [3..4] and serverCode at [5..6],
    /// i.e. every receiver read the wrong server and the wrong counts.
    /// </para>
    /// </summary>
    public static byte[] BuildUserCountPacket(
        ushort serverCode,
        ushort curUserCount,
        ushort maxUserCount,
        byte percent,
        byte flag)
    {
        byte[] packet = new byte[12];
        packet[0] = 0xC1;
        packet[1] = 0x0C;
        packet[2] = 0x40;
        // [3]: the live native emits a constant 0x01 here (JS27-08 measured it, and the
        // 2026-11-05 native suite re-measured it over seven frames across five server
        // codes). Two candidate sources were falsified on the native: it is not the
        // registration's declared id (Id 1 vs 154 both gave 01) and not the reporter's
        // percent/flag (varying them moved only [10]/[11]). It is still unnamed, and
        // neither our GameServer's parser nor any captured consumer reads it, so the
        // JS27-08 decision stands: keep the deterministic zero, change only if a real
        // GameServer is shown to read this byte.
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), serverCode);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), curUserCount);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8, 2), maxUserCount);
        packet[10] = percent;
        packet[11] = flag;
        return packet;
    }

    /// <summary>
    /// 发给 ConnectServer 的 <b>8 字节 UDP 心跳</b>
    /// <c>C1 08 02 &lt;stale&gt; &lt;QueueSize u32&gt;</c>。
    ///
    /// <para><b>取证 ①（S21 伪码 + IDA 静态，2026-10-27 复核）</b>
    /// （<c>.ida-mcp/_js_140009880.c</c>，WndProc 的 <c>WM_TIMER(wParam=100)</c> 分支；
    /// IDA 库 <c>ida_db/s21/unpacked_JoinServer.exe.i64</c> 确认
    /// <c>dword_144315710</c> 的**直接交叉引用全库只有两个读点**（<c>0x140009975</c>/
    /// <c>0x140009B19</c>，都在本 WndProc 内），它是 CSocketManager 内嵌队列对象
    /// <c>0x1443156F0</c> 的 <c>+0x20</c> 成员；同型队列的入队例程
    /// <c>sub_140017700</c> 正是在 <c>+0x20</c> 做 <c>++</c> ⇒ 该 dword =
    /// <b>队列元素个数</b>，与 <c>[SocketManager] ServerQueue</c> 同型。</para>
    /// <code>
    /// v21 = dword_144315710;              // 与窗口标题 (QueueSize : %d) 同一个全局
    /// left_high = HIBYTE(Rect.left);      // 上一条 UI 绘制代码的 RECT 残留，非字段
    /// *(_WORD *)v23 = 2241;               // 0x08C1 ⇒ [0]=0xC1 [1]=0x08（帧长 8）
    /// v23[2] = 2;                         // head = 0x02（JS 心跳）
    /// v23[3] = left_high;                 // 残留 ⇒ 我方发 0
    /// *((_DWORD *)v23 + 1) = v21;         // [4..7] = QueueSize
    /// len += 8; sendto(...)
    /// </code>
    ///
    /// <para><b>取证 ②（A-9 实机抓包，2026-10-26）</b>：<c>127.0.0.1:55557</c> 收 7 帧，
    /// 帧长恒 8、<c>[2]=02</c>、<c>[3]=00</c>、<c>[4..7]=00 00 00 00</c>（0 人在线），
    /// 相邻间隔 ≈ <b>1.000 s</b>。</para>
    ///
    /// <para><b>取证 ③（三个老季源码同向）</b>：S13
    /// <c>Util.h</c> <c>SDHP_JOIN_SERVER_LIVE_SEND { header; DWORD QueueSize }</c> +
    /// <c>Util.cpp:62-72 GetQueueSize()</c> + <c>JoinServer.cpp:200 TIMER_1000</c>；
    /// S12 <c>Sprotocol.cpp:452-466</c>（<c>RQueue</c> + <c>Sleep(1000)</c>）。</para>
    ///
    /// <para>⚠★ <b>这条之前是错的</b>：旧实现把 TCP 广播帧 <see cref="BuildUserCountPacket"/>
    /// （<c>C1 0C 40 …</c>，12 B）当 UDP 心跳发，后来又改成发<b>在线账号数</b>
    /// （<c>_accounts.Count</c> / 0x20 的 <c>CurUserCount</c>）—— 两者都不是原版语义。</para>
    ///
    /// <para>⚠ <b>JS27-03 诚实边界</b>：原版 <c>dword_144315710</c> **直接 xref 只有读点**
    /// （写路径是 `[对象+0x20]` 指针形式；喂给该全局实例的入队调用者不在已恢复函数内），
    /// 且 A-9 采样时 0 人在线 ⇒
    /// <b><c>QueueSize &gt; 0</c> 的取值从未被直接观测</b>。
    /// "语义 = 队列积压"由 IDA 的对象布局（队列 +0x20 计数）、窗口标题、
    /// S13 <c>GetQueueSize()</c> 与 S12 <c>RQueue</c> 四源同向推得，
    /// 不是 S21 运行期实测。本实现的取值 = <c>JoinServerHost.QueueSize</c>
    /// （已 accept 但尚未派发完的帧数；本架构同步派发，静息为 0，与实测全零帧一致）。</para>
    /// </summary>
    public static byte[] BuildUdpStatusPacket(uint queueSize)
    {
        byte[] packet = new byte[8];
        packet[0] = 0xC1;
        packet[1] = 0x08;      // 帧长 8
        packet[2] = 0x02;      // head：JS 心跳
        packet[3] = 0x00;      // 原版是 RECT 残留字节，不是协议字段
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), queueSize);
        return packet;
    }

    /// <summary>
    /// C1 28 42: directed 40-byte notification pushed to the server that owns an
    /// account (dispatcher case 0x30, <c>recovered.c:7396-7402</c>). Byte map:
    /// <code>
    /// [0..2]  C1 28 42
    /// [3]     never written (stale stack) -> 0 here
    /// [4..5]  state record UserIndex (record+0xB2)
    /// [6..16] account, copied from the record
    /// [32]    0
    /// </code>
    /// <para>
    /// JS27-08 口径：<c>[3]</c> 的实测值 <c>01</c> 只来自 <c>C1 0C 40</c>；本帧未实测，
    /// 按栈残值确定性发 <c>0</c>。若真 GameServer 读 <c>[3]</c>，与本帧一起复核。
    /// </para>
    /// The previous revision put a server code at [3..4] and the account at [5];
    /// both offsets were wrong. The owning server is resolved separately by
    /// comparing its registered code with record+0xB8 — that value never appears
    /// in this frame.
    /// </summary>
    public static byte[] BuildAccountNotification(ushort userIndex, string account)
    {
        byte[] packet = new byte[0x28];
        packet[0] = 0xC1;
        packet[1] = 0x28;
        packet[2] = 0x42;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), userIndex);
        WriteFixedString(packet.AsSpan(6, AccountLength), account);
        packet[32] = 0;
        return packet;
    }

    /// <summary>
    /// C1 20 30: 32-byte kick/force-logout notification the native sends to the
    /// owning server when a duplicate login must be evicted (0x01 result 3 path,
    /// <c>recovered.c:7802-7830</c>). Byte map (<c>7816-7828</c>, frame length 0x20):
    /// <code>
    /// [0..2]  C1 20 30
    /// [3]     never written (stale stack) -> 0 here
    /// [4..5]  state record UserIndex = snapshot+0x82 = record+0xB2
    /// [6..16] account, 11 bytes = record+0x30 (`char[11]`: 10 chars + NUL)
    /// [17..23] never written (stale stack) -> 0 here
    /// [24..31] record+0x40 = AccountIndex = snapshot+0x10
    /// </code>
    /// <para>
    /// <b>IDA byte-level verification (2026-10-29, <c>unpacked_JoinServer.exe.i64</c>).</b>
    /// <c>FUN_14000b0d0</c> builds this frame with the stack array at <c>rbp+0x250</c>
    /// and the record snapshot at <c>rbp+0xF0</c> (the <c>lea rdx</c> fed to
    /// <c>FUN_140002750</c> at <c>0x14000B6DD</c>, which copies 184 bytes from
    /// <c>record+0x30</c>). The stores are exactly:
    /// <code>
    /// 14000B8FA  mov word [fr+0], 0x20C1
    /// 14000B903  mov byte [fr+2], 0x30
    /// 14000B90A  movzx eax, [snapshot+0x82]      ; record+0xB2 UserIndex
    /// 14000B911  mov word [fr+4], ax
    /// 14000B918  movsd xmm0, [snapshot+0]        ; 8 bytes
    /// 14000B920  movsd [fr+6], xmm0
    /// 14000B928  mov eax, [snapshot+7]           ; 4 bytes
    /// 14000B92E  mov dword [fr+0xD], eax
    /// 14000B934  mov [fr+0x18], rcx              ; rcx = [snapshot+0x10] AccountIndex
    /// </code>
    /// The last two account stores <b>overlap at <c>[13]</c></b>: 8 bytes at +6 plus
    /// 4 bytes at +0xD cover <c>[6..16]</c>, i.e. one 11-byte source region — the
    /// fixed <c>char[11]</c> account at <c>record+0x30</c>, whose 11th byte is the
    /// NUL terminator. <see cref="WriteFixedString"/> over <c>[6..16]</c> with
    /// <see cref="AccountLength"/> therefore reproduces this frame <b>byte for
    /// byte</b>; the "native copies 3 extra record segments" reading in the
    /// 2026-10-29 review was an artefact of parsing the overlapping stores as
    /// independent fields. Net difference: zero.
    /// </para>
    /// <para>
    /// JS27-08 口径：<c>[3]</c> 与 <c>[17..23]</c> 原生**确实无写者**（上表 store 列表
    /// 之外没有任何写入），线上值是栈残值；我方确定性发 <c>0</c>。若真 GameServer
    /// 读这些字节并期望非 0，再按 L6 实测改。
    /// </para>
    /// <para>
    /// CORRECTION (2026-10-25): the third parameter was called <c>identity</c> and
    /// callers fed it a request-derived value that no native handler produces, so a
    /// record created by the native 18-byte head-0x40 frame kicked with <c>0</c>
    /// while the GameServer compared against the AccountIndex its own 0x40/0x01
    /// reply had given it at <c>[24..31]</c>. Pass
    /// <see cref="AccountSession.AccountIndex"/>.
    /// </para>
    /// </summary>
    public static byte[] BuildForceLogout(ushort userIndex, string account, ulong accountIndex = 0)
    {
        byte[] packet = new byte[0x20];
        packet[0] = 0xC1;
        packet[1] = 0x20;
        packet[2] = 0x30;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), userIndex);
        WriteFixedString(packet.AsSpan(6, AccountLength), account);
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(24, 8), accountIndex);
        return packet;
    }

    /// <summary>
    /// Length of the service-data area the <c>C1 5D 50</c> frame carries at
    /// <c>[0x13..0x5D)</c> — native <c>node+0x60</c>, the same 74 bytes a
    /// GameServer uploads with head 0x50.
    /// </summary>
    public const int ServerInfoBlobLength = 0x5D - 0x13;

    /// <summary>
    /// Length of the point-dotted IP string slot of the <c>C1 5D 50</c> frame
    /// (<c>[3..0x13)</c>) — native <c>node+0x40</c>, a 16-byte <c>std::string</c>
    /// buffer that <c>FUN_140008120</c> fills from the head-0x50 upload.
    /// </summary>
    public const int ServerInfoIpLength = 0x13 - 0x03;

    /// <summary>
    /// <c>C1 5D 50</c> — 93-byte server-info replay (native dispatcher case 0x00,
    /// <c>recovered.c:7115-7162</c>).
    /// <para>
    /// <b>Layout</b> — the buffer is <c>local_118</c>: <c>[0]=0xC1 [1]=0x5D [2]=0x50</c>,
    /// then <c>[3..0x13)</c> is the sender's <b>16-byte dotted IP string</b>
    /// (<c>uStack_115/uStack_111/uStack_110/uStack_10e/uStack_10d/uStack_108</c>,
    /// loaded from the connection object's <c>+0x40</c> std::string), and
    /// <c>[0x13..0x5D)</c> is a straight 74-byte copy of that object's <c>+0x60</c>
    /// service-data block (<c>uStack_105 .. uStack_bf</c>,
    /// <c>recovered.c:7139-7161</c>).
    /// </para>
    /// <para>
    /// ⚠ Replaces the pre-2026-10 revision, which packed a u16 server code at [3],
    /// a port at [5], the server name twice at [11] and [35], and the user counts at
    /// [59]/[63] — four fields the native never writes into this frame at all.
    /// </para>
    /// </summary>
    public static byte[] BuildServerInfoBroadcast(string ipAddress, ReadOnlySpan<byte> infoBlob)
    {
        byte[] packet = new byte[0x5D];
        packet[0] = 0xC1;
        packet[1] = RespHeadServerInfo;
        packet[2] = 0x50;
        WriteFixedString(packet.AsSpan(3, ServerInfoIpLength), ipAddress);
        infoBlob[..Math.Min(infoBlob.Length, ServerInfoBlobLength)]
            .CopyTo(packet.AsSpan(0x13, ServerInfoBlobLength));
        return packet;
    }

    /// <summary>
    /// head 0x50 request (native dispatcher case 0x50, <c>recovered.c:7414</c>):
    /// <c>FUN_140008120(pcVar10, param_3 + 3, param_3 + 0x13)</c> stores the
    /// caller's IP string (<c>[3..0x13)</c>) and 74-byte service block
    /// (<c>[0x13..0x5D)</c>) into its own connection object, so later
    /// registrations can replay it. The rewrite validates the head byte and the
    /// 93-byte length before it forwards.
    /// </summary>
    public static bool TryParseServerInfo(ReadOnlySpan<byte> packet, out string ipAddress, out byte[] infoBlob)
    {
        ipAddress = string.Empty;
        infoBlob = Array.Empty<byte>();
        if (packet.Length < 0x5D || packet[0] != 0xC1 || packet[2] != 0x50)
        {
            return false;
        }

        ipAddress = ReadFixedString(packet.Slice(3, ServerInfoIpLength));
        infoBlob = packet.Slice(0x13, ServerInfoBlobLength).ToArray();
        return true;
    }

    /// <summary>
    /// <c>C1 06 41 00 SS SS</c> — the 6-byte "this server slot went away" frame the
    /// native <c>CServerManager::DelServer</c> blasts to every remaining slot
    /// (<c>FUN_140017ea0 @ recovered.c:17598-17608</c>):
    /// <code>
    /// local_68 = 0x6C1   -> [0]=0xC1 [1]=0x06 (length)
    /// local_66 = 0x41    -> [2]=0x41 (head)
    /// local_64 = uVar2   -> [4..5] = the server code of the slot that died
    /// </code>
    /// <c>[3]</c> is the alignment hole of <c>local_64</c> and is never written
    /// (stale stack in the native) — emitted as 0 here.
    /// <para>
    /// JS27-08 口径：<c>[3]</c> 的实测值 <c>01</c> 只来自 <c>C1 0C 40</c>；本帧未实测，
    /// 保持 0。若真 GameServer 读 <c>[3]</c>，与 <see cref="BuildUserCountPacket"/> 一并复核。
    /// </para>
    /// <para>
    /// The native send condition also filters <c>slot+0x62 != DAT_1402f7e60</c>;
    /// that global has <b>no writer anywhere in the dump</b> (§九 甲档 4), so it
    /// reads 0 at rest and the filter only skips slots whose code is 0. The
    /// caller applies that condition.
    /// </para>
    /// </summary>
    public static byte[] BuildOfflineBroadcast(ushort serverCode)
    {
        byte[] packet = new byte[6];
        packet[0] = 0xC1;
        packet[1] = 0x06;
        packet[2] = 0x41;
        packet[3] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), serverCode);
        return packet;
    }

    public static string ReadFixedString(ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        if (length < 0)
        {
            length = source.Length;
        }

        return Encoding.ASCII.GetString(source[..length]);
    }

    /// <summary>
    /// Raw NUL-terminated byte window, with no transcoding. The native passes the
    /// frame pointer straight to <c>FUN_140001550</c>, which runs
    /// <c>strlen</c> + <c>MD5::update</c> over the original bytes
    /// (<c>recovered.c:135/142</c>, call site <c>:7901</c>). Decoding through
    /// <see cref="ReadFixedString"/> first turned every <c>0x80-0xFF</c> byte into
    /// <c>'?'</c> and produced a different digest, so a high-bit password could
    /// never authenticate. Use this anywhere the bytes feed WZMD5 or the plaintext
    /// comparison.
    /// </summary>
    public static ReadOnlyMemory<byte> ReadFixedBytes(ReadOnlySpan<byte> source, int maxLength)
    {
        ReadOnlySpan<byte> window = source[..Math.Min(Math.Max(maxLength, 0), source.Length)];
        int length = window.IndexOf((byte)0);
        if (length < 0)
        {
            length = window.Length;
        }

        return window[..length].ToArray();
    }

    /// <summary>
    /// Mirrors the native's raw account-window copy: the handlers memcpy the
    /// request's 11 bytes (head 0x02 does it at <c>C:8125-8131</c>, before its
    /// <c>[0x30]</c> gate) instead of re-rendering the parsed string, so the sender's
    /// case and any bytes sitting after the NUL come back verbatim. Heads that
    /// normalise the account in place first (0x01 at <c>C:7602-7621</c>, and the 0x40
    /// handler, both measured against a live native on 2026-11-05) lowercase only up to
    /// that NUL — bytes past it are not part of the string and stay untouched.
    /// </summary>
    public static void WriteAccountWindow(Span<byte> destination, ReadOnlySpan<byte> window, bool lowercaseAccount)
    {
        destination.Clear();
        int copy = Math.Min(destination.Length, window.Length);
        bool inAccount = true;
        for (int i = 0; i < copy; i++)
        {
            byte value = window[i];
            if (value == 0)
            {
                inAccount = false;
            }
            else if (inAccount && lowercaseAccount && value is >= (byte)'A' and <= (byte)'Z')
            {
                value += 0x20;
            }

            destination[i] = value;
        }
    }

    /// <summary>
    /// The record-form 11-byte window: ASCII lower-case account + NUL padding.
    /// Head 0x04 re-copies its reply's [6..17) from the state record's stored
    /// account once the record lookup succeeds (C:8721-8722 assigns
    /// <c>local_162/uStack_15b</c> from the WZ_StateLoad output after the
    /// in-place request lowering), so the request window's bytes after the NUL
    /// survive only the no-record refusal. Measured live 2026-11-05
    /// (tools/js_native_move_window_probe.py): success and stamp-mismatch
    /// refusals answer 'jsabot'+5x00 while the no-record refusal keeps
    /// 'jsabot'+AA BB CC DD. Heads 0x01/0x02/0x03/0x40 never re-copy, so they
    /// keep the request-derived windows.
    /// </summary>
    public static byte[] RecordAccountWindow(string account)
    {
        byte[] window = new byte[AccountLength];
        byte[] source = Encoding.ASCII.GetBytes(account);
        source.AsSpan(0, Math.Min(source.Length, AccountLength - 1)).CopyTo(window);
        return window;
    }

    public static void WriteFixedString(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        // Every native copy behind these windows is strncpy_s(dst, src, capacity - 1):
        // the final byte stays the NUL terminator, so an over-long source loses its last
        // character rather than running into the next field. Measured 2026-11-05 against a
        // live JoinServer — with MEMB_INFO.sno__numb as a blank-padded CHAR(14), the native
        // leaves the head-0x04 serial window's last byte 00 while a full 14-byte copy filled
        // it with a space.
        int copy = Math.Max(0, Math.Min(bytes.Length, destination.Length - 1));
        bytes.AsSpan(0, copy).CopyTo(destination);
    }

    /// <summary>
    /// The native login handler lowercases the account through the C locale
    /// and zero-pads it to 11 bytes before any validation.
    /// </summary>
    public static string NormalizeAccount(string account) => account.ToLowerInvariant();

    /// <summary>
    /// AntiDup charset gate (native <c>sub_14000B0D0</c> login path,
    /// <c>recovered.c:7630-7643</c>): <c>0x20</c>, <c>0x22</c> and <c>0x27</c> are
    /// rejected immediately, then the bitmask <c>0x7fffffe03ff</c> admits
    /// <c>0-9</c> and <c>A-Z</c>, plus <c>a-z</c> through a second test. Nothing
    /// else passes — the previous revision also admitted <c>_ - . @</c>, so
    /// accounts the original refused could complete a login here. S13 agrees
    /// (<c>Util.cpp:82-101</c> CheckTextSyntax).
    /// </summary>
    public static bool IsValidAccountCharacters(string account)
    {
        foreach (char character in account)
        {
            // Explicit first: these three are the bytes the native rejects before
            // it even consults the mask (space, double quote, single quote).
            if (character is ' ' or '"' or '\'')
            {
                return false;
            }

            bool allowed = character is (>= '0' and <= '9') or (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Hardware-id shape enforced by the native regex
    /// <c>^[0-9A-F]{8}(-[0-9A-F]{8}){7}$</c> (sub_14000E620, a std::regex match),
    /// which gates the BanMacInfo lookup in head 0x01. Uppercase hex only —
    /// the character class is explicitly <c>[0-9A-F]</c>, not case-insensitive.
    /// </summary>
    public static bool IsCanonicalHardwareId(string hardwareId)
    {
        if (hardwareId.Length != 0x47)
        {
            return false;
        }

        for (int index = 0; index < hardwareId.Length; index++)
        {
            bool separator = index % 9 == 8;
            char character = hardwareId[index];
            if (separator)
            {
                if (character != '-')
                {
                    return false;
                }
            }
            else if (!Uri.IsHexDigit(character) || char.IsLower(character))
            {
                return false;
            }
        }

        return true;
    }
}
