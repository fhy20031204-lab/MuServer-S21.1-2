using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MuServer.Protocol;

namespace MuServer.ConnectServer;

/// <summary>
/// One connected client (game client or launcher). Reads MU C1/C2/C3/C4 frames
/// from the TCP stream and dispatches the ConnectServer protocol requests.
/// </summary>
internal sealed class ClientSession : IDisposable
{
    /// <summary>Native outbound gate: <c>DataSend</c> (<c>FUN_140010740</c>)
    /// refuses <c>param_4 &gt; 0x800</c> with
    /// <c>[SocketManager] Max msg size (Type: 1, Index: %d, Size: %d)</c> and
    /// returns 0 (B-22). The rewrite had no such gate, so a 600-entry F4 06 list
    /// went out as a single 2407-byte frame the native can never emit.</summary>
    private const int MaximumOutboundPacketSize = ConnectServerOptions.ProtocolPacketSizeLimit;
    internal const int PartialFrameTimeoutMilliseconds = 5000;
    private long _partialFrameStartedAt;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly ServerLog _log;
    private readonly ConnectServerHost _host;
    private readonly MuPacketStreamDecoder _decoder;
    private readonly CancellationToken _token;
    private readonly byte[] _receiveBuffer = new byte[0x2400];
    private int _packetCountWindow;

    /// <summary>Slot +104: window start tick (native uses GetTickCount).</summary>
    private long _windowStartTicks = Environment.TickCount64;

    /// <summary>0 = live, 1 = disposed. Interlocked so the 300 s sweep thread
    /// and the session thread cannot both run the dispose body (审计 32 号
    /// DISP-02: a plain bool let both pass, double-decrementing the per-IP
    /// count and enqueueing the same slot index twice).</summary>
    private int _disposeFlag;

    /// <summary>0 = the first recv has not completed yet. The native accept
    /// thread posts the first WSARecv itself (sub_140010DD0), so an immediate
    /// failure there is audited as (CSocketManager::ServerAcceptThread,715)
    /// while every later recv belongs to the worker's
    /// (CSocketManager::OnRecv,555) path - B-23 残留.</summary>
    private int _firstRecvDone;

    private long _lastActivityTicks;

    private static readonly System.Text.RegularExpressions.Regex s_hwidRegex =
        new("^[0-9A-F]{8}(-[0-9A-F]{8}){7}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Validated HWID of this client (native keeps it on the
    /// connection record and echoes it in every log line).</summary>
    public string Hwid { get; private set; } = string.Empty;

    /// <summary>Last accepted-frame time (native slot tick, idle-kick input).</summary>
    internal long LastActivityTicks => Interlocked.CompareExchange(ref _lastActivityTicks, 0, 0);

    /// <summary>Slot +88: set once at accept by <c>sub_140002CF0</c> and used by
    /// timer 'f' (ConnectServerTimeoutProc, 0x493E0 ms) as an absolute
    /// connection lifetime, not an idle timer.</summary>
    public long ConnectTicks { get; }

    public ClientSession(
        TcpClient client,
        ConnectServerHost host,
        ServerLog log,
        CancellationToken token,
        int index)
    {
        Index = index;
        _client = client;
        _stream = client.GetStream();
        _host = host;
        _log = log;
        _token = token;
        _decoder = new MuPacketStreamDecoder(
            ConnectServerOptions.ProtocolPacketSizeLimit,
            // The native DataRecv has no resync: a first byte that is neither
            // C1 nor C2 is a protocol error (enabledType 4), not padding to
            // skip over (伪码 sub_140010280 line 0x14D).
            skipLeadingGarbage: false);
        Address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        Interlocked.Exchange(ref _lastActivityTicks, Environment.TickCount64);
        ConnectTicks = Environment.TickCount64;
    }

    public IPAddress Address { get; }

    /// <summary>Native connection-slot index (printed by every DataRecv line).</summary>
    public int Index { get; }

    /// <summary>True once the session is closed (read by the frame loop so a
    /// violation stops consuming the rest of the receive buffer, DISP-01).</summary>
    public bool IsDisposed => Volatile.Read(ref _disposeFlag) != 0;

    internal int SimulatedSendFailures { get; set; }

    /// <summary>Native slot +32 holds the literal "none" until a HWID is
    /// registered, and every log line echoes it verbatim.</summary>
    private string HwidOrNone => Hwid.Length == 0 ? "none" : Hwid;

    public async Task RunAsync()
    {
        // Native sub_140002CF0 (called from the accept thread) sends a 4-byte
        // greeting right after the slot is initialised: n16778433 = 0x010004C1
        // -> C1 04 00 01. The 2026-09-28 round deleted it as an "invented"
        // frame; the accept-thread pseudo-code shows the opposite, so it is
        // restored here (see CS-槽位与热重载取证 §一.1).
        await WriteAsync([0xC1, 0x04, 0x00, 0x01]).ConfigureAwait(false);

        try
        {
            while (!_token.IsCancellationRequested && !IsDisposed)
            {
                int read;
                using (var readDeadline = CancellationTokenSource.CreateLinkedTokenSource(_token))
                {
                    if (_partialFrameStartedAt != 0)
                    {
                        long remaining = PartialFrameTimeoutMilliseconds - (Environment.TickCount64 - _partialFrameStartedAt);
                        if (remaining <= 0)
                        {
                            _log.Packet($"decoder: incomplete client frame timed out (Index: {Index}); closing without ban");
                            return;
                        }
                        readDeadline.CancelAfter((int)remaining);
                    }
                    try
                    {
                        read = await _stream.ReadAsync(_receiveBuffer, readDeadline.Token).ConfigureAwait(false);
                        Volatile.Write(ref _firstRecvDone, 1);
                    }
                    catch (OperationCanceledException) when (!_token.IsCancellationRequested)
                    {
                        _log.Packet($"decoder: incomplete client frame timed out (Index: {Index}); closing without ban");
                        return;
                    }
                }
                if (read == 0)
                {
                    // Native ServerWorkerThread: a 0-byte completion is the clean
                    // FIN path -> sub_140010900(..., "CSocketManager::ServerWorkerThread", 754).
                    // The rewrite used to break out silently, so the most common
                    // disconnect shape (launcher takes the list and leaves) wrote
                    // neither the LOG nor the PACKET_LOG line (审计 32 号 FIN-01).
                    _host.NoteDisconnect(this, "CSocketManager::ServerWorkerThread", 754);
                    break;
                }

                // 注意：客户端外层包裹（(b+0xC0)^0xDB）只用于 **GS 连接**；
                // CS 与客户端的会话是明文 C1/C2（实测：原版 CS 收 c1 04 00 01 / c1 04 f4 06，
                // 客户端在 CS 阶段不认包裹字节），故此处不做变换。

                // Native DataRecv entry check (sub_140010280, line 0x12D = 301):
                // fewer than 3 buffered bytes (leftover + this recv) can never
                // start a frame - enabledType 4 and close.
                if (read + _decoder.BufferedBytes < 3)
                {
                    _host.NoteViolation(Address, AntiDdosGuard.HardBanType, "CSocketManager::DataRecv", 301);
                    _host.NoteDisconnect(this, "CSocketManager::DataRecv", 301);
                    return;
                }

                _decoder.Append(_receiveBuffer.AsSpan(0, read));
                if (!await ProcessBufferedFramesAsync().ConfigureAwait(false))
                {
                    return;
                }
                if (_decoder.BufferedBytes == 0) _partialFrameStartedAt = 0;
                else if (_partialFrameStartedAt == 0) _partialFrameStartedAt = Environment.TickCount64;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException exception)
        {
            // Native steady-state recv failure (0x140011050 -> sub_140010900):
            // "[SocketManager] WSARecv() failed with error: %d" then
            // (CSocketManager::OnRecv, 555). The rewrite used to label the same
            // path with the accept-thread's 715 (审计 32 号 AUDIT-01).
            int code = (exception.InnerException as SocketException)?.ErrorCode ?? 0;
            _log.Info($"[SocketManager] WSARecv() failed with error: {code}");
            // B-23 残留 (34 号 B §一): the accept thread's own first WSARecv
            // (sub_140010DD0, posted right after the slot is initialised) fails
            // immediately -> sub_140010900(..., "CSocketManager::ServerAcceptThread",
            // 715). Only later, worker-posted recvs audit as (OnRecv,555).
            if (Interlocked.Exchange(ref _firstRecvDone, 1) == 0)
            {
                _host.NoteDisconnect(this, "CSocketManager::ServerAcceptThread", 715);
            }
            else
            {
                _host.NoteDisconnect(this, "CSocketManager::OnRecv", 555);
            }
        }
        catch (InvalidDataException exception) when (
            exception.Message.StartsWith("Unsupported MU packet header", StringComparison.Ordinal))
        {
            // Decoder refused the first byte (garbage, not C1..C4/0x38). Native
            // DataRecv (line 0x14D = 333): enabledType 4 (hard ban) and close,
            // with no [SocketManager] log line (sub_140001920 only).
            _host.NoteViolation(Address, AntiDdosGuard.HardBanType, "CSocketManager::DataRecv", 333);
            _host.NoteDisconnect(this, "CSocketManager::DataRecv", 333);
        }
        catch (InvalidDataException exception) when (
            exception.Message.StartsWith("Receive buffer exceeded", StringComparison.Ordinal))
        {
            // Our decoder's backlog valve (MuPacketStreamDecoder.Append throws
            // once the buffer holds more than 2x MaximumPacketSize). Reachable:
            // an incomplete frame (declared <= 0x800, e.g. "C1 80" with only
            // 125 of its 127 payload bytes received) keeps TryRead pending,
            // then one 0x2400-byte recv overflows the buffer before any frame
            // completes. The native has
            // no such concept (its DataRecv loop just compacts the leftover and
            // keeps reading), so this must NOT fall into the [1]/[2] size-error
            // branch below: LastRejectedSize is still -1 there and would print
            // a native-impossible "Size: -1" line. No enabledType either (no
            // native analog) - diagnostic line only, then the close via
            // finally. Deliberately NOT in the [SocketManager] namespace
            // (台账 §3.3: invented lines must not squat native tags).
            _log.Info($"decoder: receive buffer exceeded 2x packet limit " +
                      $"(Index: {Index}, buffered: {_decoder.BufferedBytes}) - closing.");
        }
        catch (InvalidDataException)
        {
            // Defensive: the frame loop below already applies the native gate
            // order ([header] -> [1]/[2] size -> whitelist -> rate), so a size
            // rejection can only surface here if the decoder is driven outside
            // that loop. Route it exactly like the loop does.
            LogSizeError(_decoder.LastRejectedHeader, _decoder.LastRejectedSize,
                         _decoder.LastRejectedHead, _decoder.LastRejectedTooLarge);
            _host.NoteDisconnect(this, "CSocketManager::OnRecv", 537);
        }
        catch (Exception exception)
        {
            _log.Warn($"Client {Address}: session error: {exception.Message}");
        }
        finally
        {
            Dispose();
        }
    }

    /// <summary>
    /// The native DataRecv frame loop (<c>0x140010280</c>), in the native gate
    /// order. Returns <c>false</c> when the connection has been closed and the
    /// rest of the buffer must not be consumed (DISP-01: a single TCP segment
    /// carrying N violations used to write N enabledType records, the last one
    /// overwriting the first, while the native returns after the first).
    /// </summary>
    private async Task<bool> ProcessBufferedFramesAsync()
    {
        while (true)
        {
            if (IsDisposed)
            {
                return false;
            }

            if (_decoder.BufferedBytes < 3)
            {
                return true;
            }

            // Native: header not C1/C2 -> "invalid" enabledType 4 at 0x14D (333).
            // Checked on the PREFIX, before the frame is complete - that is what
            // closes a "38 10 00 00" (DEVS header declaring 16 bytes) or a
            // "C1 80 12" (illegal sub, 128 bytes declared) immediately instead of
            // letting it hold a slot for the full 300 s (审计 32 号 GATE-01/N-06).
            if (!_decoder.HasClientFacePrefix)
            {
                _host.NoteViolation(Address, AntiDdosGuard.HardBanType, "CSocketManager::DataRecv", 333);
                _host.NoteDisconnect(this, "CSocketManager::DataRecv", 333);
                Dispose();
                return false;
            }

            if (!_decoder.TryPeekClientFrameSize(out int declaredSize))
            {
                return true;
            }

            // Native [1]/[2] size gate: log the size-error line and close, with
            // NO enabledType and NO [SocketManager] ban. The worker then sees
            // DataRecv return 0 and writes (CSocketManager::OnRecv, 537) - the
            // audit line the rewrite never emitted (AUDIT-01).
            if (declaredSize < 3 || declaredSize > ConnectServerOptions.ProtocolPacketSizeLimit)
            {
                LogSizeError(
                    _decoder.PrefixHeader,
                    declaredSize,
                    _decoder.PrefixHeader == (byte)MuPacketHeader.ShortPlain
                        ? _decoder.PrefixHeadByte(2)
                        : _decoder.PrefixHeadByte(3),
                    declaredSize > ConnectServerOptions.ProtocolPacketSizeLimit);
                _host.NoteDisconnect(this, "CSocketManager::OnRecv", 537);
                Dispose();
                return false;
            }

            if (!_decoder.TryPeekClientFrameCommand(out byte headCode, out byte subCode, out bool subAvailable))
            {
                // The head itself is not buffered yet.
                return true;
            }

            if (!subAvailable && headCode is (0x01 or 0xF4 or 0xFE))
            {
                // Only commands whose whitelist decision needs a sub byte wait.
                // Native case 05 ignores sub; default rejects from head alone.
                return true;
            }

            // Native DataRecv whitelist gate (forensics §三.1): only these frames
            // pass; everything else is logged as invalid and the connection is
            // closed. 0x01 requires sub 0xFF, 0xF4 requires sub 3/6, 0xFE sub 0.
            if (!IsWhitelisted(headCode, subCode))
            {
                _log.Info($"[SocketManager] invalid packet (Index: {Index}, " +
                          $"Header: {headCode:x},subhead: {subCode:x})");
                // Native CSocketManager::DataRecv:353 - an illegal head/sub pair is
                // a protocol error and writes enabledType 3 (soft ban: this
                // connection dies, a reconnect is allowed).
                _host.NoteViolation(Address, AntiDdosGuard.SoftBanType, "CSocketManager::DataRecv", 353);
                _host.NoteDisconnect(this, "CSocketManager::DataRecv", 353);
                Dispose();
                return false;
            }

            if (_decoder.BufferedBytes < declaredSize)
            {
                return true;
            }

            if (!CheckRateLimit())
            {
                // Native DataRecv:368 - rate-limit hit writes enabledType 3 and
                // closes via sub_140001920 only: no [SocketManager] log line on
                // this path (unlike the whitelist reject above).
                _host.NoteViolation(Address, AntiDdosGuard.SoftBanType, "CSocketManager::DataRecv", 368);
                _host.NoteDisconnect(this, "CSocketManager::DataRecv", 368);
                Dispose();
                return false;
            }

            if (!_decoder.TryRead(out MuPacketFrame? frame) || frame is null)
            {
                return true;
            }

            _partialFrameStartedAt = 0;

            await HandleFrameAsync(frame).ConfigureAwait(false);
        }
    }

    private static bool IsWhitelisted(byte code, byte subCode) => code switch
    {
        0x01 => subCode == 0xFF,
        0x05 => true,
        0xF4 => subCode is 0x03 or 0x06,
        0xFE => subCode == 0x00,
        _ => false,
    };

    /// <summary>
    /// Native "Protocol size error" line. [1] = declared &lt; 3, [2] = declared
    /// &gt; 0x800; [2] has two spaces after the closing parenthesis, [1] one
    /// (byte-exact from the pseudo-code format strings).
    /// </summary>
    private void LogSizeError(byte header, int size, byte head, bool tooLarge)
    {
        string which = tooLarge ? "[2]" : "[1]";
        string padding = tooLarge ? "  " : " ";
        _log.Info($"[SocketManager] {which} Protocol size error (Index: {Index}, " +
                  $"Header: {header:x}, Size: {size}, " +
                  $"Head: {head:x}){padding}[ipaddrs:{Address}][HWID:{HwidOrNone}]");
    }

    private async Task HandleFrameAsync(MuPacketFrame frame)
    {
        Interlocked.Exchange(ref _lastActivityTicks, Environment.TickCount64);

        byte code = frame.HeadCode;
        byte subCode = frame.Body.Length > 0 ? frame.Body.Span[0] : (byte)0;

        // X-01: the native dispatcher (0x1400047c0) always reads a3[3], which is
        // the SUB byte only for C1. A C2 frame puts the HEAD code there, so every
        // C2-wrapped 0x01/0xF4 falls through to the log-only branches. The
        // rewrite used the real body byte and therefore answered C2 01 FF (HWID
        // registration) / C2 F4 03 / C2 F4 06, which the native never does.
        bool shortPlain = frame.Header == MuPacketHeader.ShortPlain;
        byte dispatcherSub = frame.Raw.Length > 3 ? frame.Raw[3] : (byte)0;

        _log.Packet($"C<- {Address}: {frame.Header} {code:X2} / {subCode:X2} size={frame.Size}");

        switch (code)
        {
            case 0x01:
                // HWID handshake: 74-byte payload XOR {FD,48,FF}; the digest
                // check and outbound registration are native-only (custom
                // hash not recovered) - logged, no client-visible response
                // either way.
                if (!shortPlain)
                {
                    // Native dead branch: "[0xF3] Head:%X | Sub:%X - [ipaddr:%s][HWID:%s]"
                    // (one space after the dash here, unlike [DefPack]).
                    _log.Info($"[0xF3] Head:1 | Sub:{dispatcherSub:x} - [ipaddr:{Address}][HWID:{HwidOrNone}]");
                    return;
                }

                LogHardwareId(frame);
                break;
            case 0x05:
                // Version check: match -> C1 04 02 01; mismatch (raw[1] == 6
                // only) -> C1 A8 announcement built from the five ini fields
                // (body recovered by runtime capture, forensics §12.3). When
                // LauncherWEBZEN_enabledFristConnection = 1, a well-shaped
                // 0x05 also marks the sender's AntiDDos record allowed (E-13).
                await HandleVersionCheckAsync(frame).ConfigureAwait(false);
                break;
            case 0xF4:
                if (!shortPlain)
                {
                    // Native dead branch: "[0xF4] Head:%X | Sub:%X - [ipaddr:%s][HWID:%s]"
                    _log.Info($"[0xF4] Head:F4 | Sub:{dispatcherSub:x} - [ipaddr:{Address}][HWID:{HwidOrNone}]");
                    return;
                }

                // The native dispatcher's "[0xF4] Head:.. | Sub:.." branch is
                // DEAD: DataRecv already rejects every sub other than 3/6, so a
                // valid F4 request is never logged with that tag. Keep the
                // request visible only in the packet log.
                if (subCode == 0x06)
                {
                    await SendServerListAsync().ConfigureAwait(false);
                }
                else
                {
                    await SendConnectionInfoAsync(frame).ConfigureAwait(false);
                }

                break;
            case 0xFE:
                // Keepalive/probe: native counts it for rate limiting and logs
                // "[DefPack] Head:%X | Sub:%X -  [ipaddr:%s][HWID:%s]" (the two
                // spaces after the dash are the native's); never answered.
                _log.Info($"[DefPack] Head:FE | Sub:{dispatcherSub:x} -  [ipaddr:{Address}][HWID:{HwidOrNone}]");
                break;
        }
    }

    private void LogHardwareId(MuPacketFrame frame)
    {
        ReadOnlySpan<byte> payload = frame.Body.Span;
        // Payload after [head][sub]: 74 bytes XOR-decrypted with the 3-byte
        // key {FD,48,FF}; the native "digest check" (sub_140005110) turned out
        // to be a std::regex match against `^[0-9A-F]{8}(-[0-9A-F]{8}){7}$`
        // (pattern found in sub_140004E80) - a 64-hex-digit hardware
        // fingerprint in GUID-style groups.
        if (TryDecodeHardwareId(payload, out string? hwid))
        {
            Hwid = hwid;
            _log.Packet($"C<- {Address}: HWID accepted: {hwid}.");
            _host.OnHardwareIdRegistered(this);
            return;
        }

        // Native failure path logs the handler name (sub_140001920 ...
        // "CGHardwareIdRecv", line 0x162) and writes enabledType 4.
        _log.Packet($"C<- {Address}: CGHardwareIdRecv - malformed HWID frame ({payload.Length} bytes).");
        _host.NoteViolation(Address, AntiDdosGuard.HardBanType, "CGHardwareIdRecv", 354);
        // 7th native disconnect point: business validation (HWID) failure
        // also goes through sub_140010900 with its own caller/line.
        _host.NoteDisconnect(this, "CGHardwareIdRecv", 354);
        // HWID-01: the native closes the connection right there (sub_140001920
        // is followed by sub_140010900). Without the Dispose the offending
        // session kept answering F4 06/F4 03 for up to 300 s even though its IP
        // was already hard-banned for new connections.
        Dispose();
    }

    /// <summary>Static for unit tests: decrypt + regex-validate an HWID frame
    /// payload ([sub][74 encrypted bytes]).</summary>
    internal static bool TryDecodeHardwareId(ReadOnlySpan<byte> payload, out string hwid)
    {
        hwid = string.Empty;
        const int PayloadLength = 74;
        if (payload.Length < 1 + PayloadLength)
        {
            return false;
        }

        byte[] key = [0xFD, 0x48, 0xFF];
        var chars = new byte[PayloadLength];
        for (int i = 0; i < PayloadLength; i++)
        {
            chars[i] = (byte)(payload[1 + i] ^ key[i % 3]);
        }

        int end = Array.IndexOf(chars, (byte)0);
        if (end < 0)
        {
            end = PayloadLength;
        }

        hwid = Encoding.ASCII.GetString(chars, 0, end);
        return s_hwidRegex.IsMatch(hwid);
    }

    private async Task HandleVersionCheckAsync(MuPacketFrame frame)
    {
        byte[] raw = frame.Raw;
        if (raw[1] == 6 && _host.Options.LauncherWebzenEnabledFristConnection)
        {
            // E-13 / FUN_140001B10: the native marks the sender's AntiDDos
            // record allowed (enabledType 2) before anything else about the
            // frame - independent of the version compare and of whether a
            // Version key is configured at all; raw[1] != 6 shapes never
            // reach it. Missing record = silent no-op there.
            _host.AllowHardwareId(Address);
        }

        int[]? version = _host.Options.ParseVersion();
        if (version is null)
        {
            _log.Packet($"C<- {Address}: version check ignored (Version not configured).");
            return;
        }

        // Native sub_140004B90: only frames whose raw[1] == 6 are answered
        // (the C1 06 05 v1 v2 v3 shape); every other length returns silently.
        // The version triple is compared at raw[3..5] - the raw frame start,
        // independent of the header type (伪码 final truth).
        bool matches = raw[1] == 6 &&
                       raw[3] == version[0] &&
                       raw[4] == version[1] &&
                       raw[5] == version[2];
        if (matches)
        {
            _log.Packet($"C<- {Address}: version check {version[0]}.{version[1]}.{version[2]} ok.");
            await WriteAsync([0xC1, 0x04, 0x02, 0x01]).ConfigureAwait(false);
            return;
        }

        if (raw[1] != 6)
        {
            // Native sub_140004B90 wraps the WHOLE compare/answer body inside
            // `if (a1[1] == 6)` and then just `return`: a 0x05 frame of any
            // other shape (a C1 whose declared length is not 6, or any C2 -
            // its raw[1] is the length HIGH byte, always 0 for sane frames)
            // is answered with NOTHING, not with the A8 notice. Without this
            // gate a C2 00 04 05 garbage frame pulled a 168-byte announcement
            // out of us (第六轮边角清偿，伪码一手订正).
            return;
        }

        string clientVersion = raw.Length > 5
            ? $"{raw[3]}.{raw[4]}.{raw[5]}"
            : "(short frame)";
        // Body source order: an explicit hex capture wins, otherwise the five
        // ini fields the native actually fills it with (HostURL / FTPPort /
        // FTPLogin / FTPPasswd / VersionFile - runtime capture §3.4).
        byte[] body162 = _host.Options.ParseVersionMismatchBody()
                         ?? VersionMismatchFrame.BuildBody(
                             _host.Options.HostUrl,
                             _host.Options.FtpPort,
                             _host.Options.FtpLogin,
                             _host.Options.FtpPasswd,
                             _host.Options.VersionFile);
        byte[]? notice = VersionMismatchFrame.TryBuild(version, body162);
        if (notice is null)
        {
            _log.Warn($"version-gate: mismatch {clientVersion} != " +
                      $"{version[0]}.{version[1]}.{version[2]} - C1 A8 not sent (body unusable).");
            return;
        }

        await WriteAsync(notice).ConfigureAwait(false);
        _log.Packet($"C-> {Address}: version mismatch notice (C1 A8, {notice.Length} bytes) " +
                    $"for client {clientVersion}.");
    }

    /// <summary>
    /// Static for unit tests: the native client face frames only C1/C2
    /// (forensics §三.1 step ①). C3/C4 are the encrypted variants used on other
    /// links, 0x38 is the DEVS frame - none of them may reach the code
    /// whitelist, otherwise an encrypted 0x05 would pass as a version check.
    /// </summary>
    internal static bool IsClientFaceHeader(MuPacketHeader header) =>
        header is MuPacketHeader.ShortPlain or MuPacketHeader.LongPlain;

    private bool CheckRateLimit()
    {
        // Native DataRecv (0x140010280): fixed 1 s window per slot -
        //   if (now - slot[+104] > 0x3E8) { slot[+100] = 0; slot[+104] = now; }
        //   if (++slot[+100] >= MaxPacketPerSecond) -> ban type 3 + close
        // Note the comparison is ">=", so the Nth packet in a window already
        // trips the gate (the previous ">" allowed one extra packet).
        return EvaluateRateWindow(
            ref _packetCountWindow,
            ref _windowStartTicks,
            Environment.TickCount64,
            _host.Options.MaxPacketPerSecond);
    }

    /// <summary>Static for unit tests: the native 1-second sliding-start
    /// window, including its <c>&gt;=</c> boundary.</summary>
    internal static bool EvaluateRateWindow(ref int count, ref long windowStart, long now, int maximum)
    {
        if (now - windowStart > 1000)
        {
            windowStart = now;
            count = 0;
        }

        count++;
        return count < maximum;
    }

    /// <summary>
    /// Builds the F4 06 answer. Returns null when the frame would exceed the
    /// native 0x800 outbound gate (B-22) - <c>DataSend</c> refuses that frame in
    /// the native, so sending it would be a frame the original can never emit.
    /// 510 entries is the largest list that still fits (7 + 4n &lt;= 0x800).
    /// </summary>
    internal static byte[]? TryBuildServerListPacket(
        IReadOnlyList<ServerListEntry> servers,
        Func<ServerListEntry, byte> loadSelector)
    {
        int count = servers.Count;
        int payloadLen = count * 4 + 7; // C2 header(4) + code/sub(2) + ushort count(2) + entries*4
        if (payloadLen > MaximumOutboundPacketSize)
        {
            return null;
        }

        byte[] packet = new byte[payloadLen];
        packet[0] = 0xC2;
        // MU C2 length field is the TOTAL frame length (header inclusive), not
        // the body length. The client decoder sizes the frame from this field.
        packet[1] = (byte)(payloadLen >> 8);
        packet[2] = (byte)(payloadLen & 0xFF);
        packet[3] = 0xF4;
        packet[4] = 0x06;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5), (ushort)count);

        int offset = 7;
        foreach (ServerListEntry entry in servers)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset), (ushort)entry.ServerCode);
            packet[offset + 2] = loadSelector(entry);
            // A-5 (2026-10-31 swap probe, .probe_cs/probe_f406_flag.py): entry
            // byte 4 carries the record's type@53 - the ServerList.dat column 2
            // value (u8, 槽位取证 §2) - verbatim; PasiveServer 1/3/0 answered
            // 1/3/0 and the swapped 3/1/0 round followed. It is the client's
            // server-type display byte (0 PVP / 1 Non-PVP / 2 Gold-PVP /
            // 3 Gold-Non-PVP), not padding.
            packet[offset + 3] = (byte)entry.PasiveServer;
            offset += 4;
        }

        return packet;
    }

    /// <summary>Static for unit tests: the native >510-entry answer captured by
    /// the 2026-10-30 probe - with 520 online SHOW servers the VM'd list builder
    /// never emits a list; the client receives exactly these 8 bytes (the
    /// companion shape, no F4 06 head, count field absent) and the process
    /// stays alive.</summary>
    internal static readonly byte[] ServerListOverloadReply =
        [0xC2, 0x00, 0x08, 0xFF, 0x01, 0x00, 0x00, 0x00];

    private async Task SendServerListAsync()
    {
        // Native: the same sub_140015950 check gates the list, so a busy
        // JoinServer logs the same line here as it does for F4 03.
        _host.LogJoinServerBusy();
        IReadOnlyList<ServerListEntry> servers = _host.VisibleServers;
        int count = servers.Count;
        byte[]? packet = TryBuildServerListPacket(servers, _host.GetLoad);
        if (packet is null)
        {
            // B-22 + 2026-10-30 probe: a >510-entry list can never leave the
            // native as a list - its builder aborts and the client gets the
            // bare 8-byte C2 00 08 FF 01 frame (no F4 06 head, no count, no
            // second companion). Emit exactly that instead of silence; the
            // Warn stays a rewrite-only line (the native builder logs nothing).
            _log.Warn($"F4 06 list of {count} servers needs {count * 4 + 7} bytes - over the native " +
                      $"0x800 outbound gate (max 510 entries); answering the native 8-byte " +
                      $"C2 00 08 FF 01 overload frame.");
            await WriteAsync(ServerListOverloadReply).ConfigureAwait(false);
            return;
        }

        await WriteAsync(packet).ConfigureAwait(false);
        _log.Packet($"C-> {Address}: ServerListResponse (C2 F4 06) count={count}.");

        if (count > 0)
        {
            // Runtime capture: a non-empty F4 06 answer is always followed by
            // C2 00 08 FF 01 00 00 00 (head 0xFF sub 0x01, three zero bytes).
            // It is absent for an empty list and after F4 03 / 0x05, so it is a
            // list companion rather than a generic ack. Purpose unproven (the
            // constructor lives in .themida); emitted because the native does.
            await WriteAsync([0xC2, 0x00, 0x08, 0xFF, 0x01, 0x00, 0x00, 0x00]).ConfigureAwait(false);
            _log.Packet($"C-> {Address}: list companion (C2 FF 01).");
        }
    }

    private async Task SendConnectionInfoAsync(MuPacketFrame frame)
    {
        // Native F4 03 gates (forensics §三.3), all evaluated before answering:
        // JS online with load <= 0x400, target server SHOW-visible AND online
        // via heartbeat. Unknown/failed gate -> the native drops silently.
        ushort serverId = frame.Body.Span.Length >= 2 ? frame.Body.Span[1] : (ushort)0;
        ServerListEntry? entry = _host.GetServer(serverId);
        _host.LogJoinServerBusy();
        bool joinServerOnline = _host.IsJoinServerOnline();
        uint joinServerLoad = _host.JoinServerLoad;
        if (entry is null || !entry.Visible ||
            !_host.IsServerOnline(serverId) ||
            !_host.JoinServerAllowsClientRequests)
        {
            _log.Packet(
                $"F4 03 withheld for server {serverId} " +
                $"(found={entry is not null} visible={entry?.Visible} serverOnline={_host.IsServerOnline(serverId)} " +
                $"jsOnline={joinServerOnline} jsLoad={joinServerLoad}).");
            return;
        }

        // D-11: the native has NO address gate (0x1400047c0.c:124-129 only checks
        // the SHOW/online flags at record +0x34/+0x36 and then sends 22 bytes).
        // The rewrite refused whenever the 16-byte address window was empty, so a
        // server with an empty address was visible in F4 06 but unselectable
        // forever - and the log blamed a length overflow that never happened.
        byte[] packet = BuildConnectionInfoPacket(entry);
        await WriteAsync(packet).ConfigureAwait(false);
        string target = entry.ServerAddress.Length == 0
            ? $"(empty address):{entry.ServerPort}"
            : $"{entry.ServerAddress}:{entry.ServerPort}";
        _log.Packet($"C-> {Address}: ConnectionInfo (C1 F4 03) -> {target}.");
    }

    /// <summary>
    /// C1 16 F4 03 + address[16] + port(u16 LE), 22 bytes total. The native
    /// copies the record's 16-byte address field verbatim (loader
    /// <c>strcpy_s(dst, 0x10, ...)</c> ⇒ at most 15 chars + NUL) and never
    /// refuses; an empty address yields 16 zero bytes followed by the port.
    /// </summary>
    internal static byte[] BuildConnectionInfoPacket(ServerListEntry entry)
    {
        byte[] packet = new byte[22];
        packet[0] = 0xC1;
        packet[1] = 0x16; // 22
        packet[2] = 0xF4;
        packet[3] = 0x03;

        // The native response reserves exactly 16 bytes for the address (15
        // chars + NUL, the loader's strcpy_s bound); anything longer is cut.
        byte[] addressBytes = Encoding.UTF8.GetBytes(entry.ServerAddress);
        int copy = Math.Min(addressBytes.Length, 15);
        addressBytes.AsSpan(0, copy).CopyTo(packet.AsSpan(4));
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(20), (ushort)entry.ServerPort);
        return packet;
    }

    internal async Task WriteAsync(byte[] packet)
    {
        // B-22: native DataSend gate (0x140010740): "param_4 > 0x800" logs
        // "[SocketManager] Max msg size (Type: 1, Index: %d, Size: %d)" and
        // returns 0 without sending.
        if (packet.Length > MaximumOutboundPacketSize)
        {
            _log.Info($"[SocketManager] Max msg size (Type: 1, Index: {Index}, Size: {packet.Length})");
            return;
        }

        try
        {
            if (SimulatedSendFailures > 0)
            {
                SimulatedSendFailures--;
                throw new IOException("injected send failure", new SocketException((int)SocketError.ConnectionReset));
            }
            // CS 侧明文直发（包裹层只在 GS 连接上用，见 ReadAsync 处注释）
            await _stream.WriteAsync(packet, 0, packet.Length, _token).ConfigureAwait(false);
            await _stream.FlushAsync(_token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
            Dispose();
        }
        catch (ObjectDisposedException) when (IsDisposed)
        {
        }
        catch (Exception exception) when (exception is IOException or SocketException)
        {
            // Native DataSend: WSASend failure (other than IO_PENDING) closes
            // with source line 480. Type 1 oversize only logs and returns;
            // Type 2/450 belongs to its extra pending-send queue. This rewrite
            // awaits each write and therefore has no such accumulating queue.
            if (TryDispose())
            {
                int code = exception is SocketException socket ? socket.ErrorCode
                    : (exception.InnerException as SocketException)?.ErrorCode ?? 0;
                _log.Info($"[SocketManager] WSASend() failed with error: {code}");
                _host.NoteDisconnect(this, "CSocketManager::DataSend", 480);
            }
        }
        catch (Exception)
        {
            Dispose();
        }
    }

    /// <summary>
    /// Atomic one-shot close (DISP-02). Returns true only for the caller that
    /// actually performed the close, so side effects that must happen once
    /// (the per-IP decrement, the 84 audit line) can be gated on it.
    /// </summary>
    public bool TryDispose()
    {
        if (Interlocked.Exchange(ref _disposeFlag, 1) != 0)
        {
            return false;
        }

        try
        {
            _stream.Dispose();
        }
        catch (Exception)
        {
        }

        try
        {
            _client.Dispose();
        }
        catch (Exception)
        {
        }

        _host.OnClientDisconnected(this);
        return true;
    }

    public void Dispose() => TryDispose();
}
