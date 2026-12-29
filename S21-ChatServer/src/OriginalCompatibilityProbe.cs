using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MuServer.ChatServer;

internal static class OriginalCompatibilityProbe
{
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan C3ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly AuthenticationWireVariant[] AuthenticationVariants =
    [
        new("standard-xor3-xor32", 0, true, true),
        new("standard-xor3", 0, true, false),
        new("standard-plain-xor32", 0, false, true),
        new("standard-plain", 0, false, false),
        new("shifted-xor3-xor32", 3, true, true),
        new("shifted-xor3", 3, true, false),
        new("shifted-plain-xor32", 3, false, true),
        new("shifted-plain", 3, false, false),
    ];

    public static async Task<int> RunAsync(string[] args)
    {
        int dataPort = GetInt32Argument(args, "--data-port") ?? 55981;
        int joinPort = GetInt32Argument(args, "--join-port") ?? 55970;
        int targetPort = GetInt32Argument(args, "--target-port") ?? 55980;
        int timeoutSeconds = GetInt32Argument(args, "--timeout-seconds") ?? 90;
        string outputPath = Path.GetFullPath(
            GetStringArgument(args, "--output") ??
            Path.Combine(AppContext.BaseDirectory, "runtime", "original-compatibility-probe.json"));
        string? targetExecutable = GetStringArgument(args, "--target-exe");
        string targetArguments = GetStringArgument(args, "--target-arguments") ?? string.Empty;

        var report = new ProbeReport
        {
            StartedUtc = DateTime.UtcNow,
            DataPort = dataPort,
            JoinPort = joinPort,
            TargetPort = targetPort,
            TargetExecutable = targetExecutable,
            State = "initializing",
        };
        SaveReport(outputPath, report);

        var dataListener = new TcpListener(IPAddress.Loopback, dataPort);
        var joinListener = new TcpListener(IPAddress.Loopback, joinPort);
        Process? targetProcess = null;
        using var overallCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            dataListener.Start();
            joinListener.Start();
            report.State = "listeners-ready";
            SaveReport(outputPath, report);
            Console.WriteLine(
                $"ORIGINAL PROBE READY: EXData={dataPort}, Join={joinPort}, Chat target={targetPort}");

            Task<TcpClient> acceptData = dataListener.AcceptTcpClientAsync(overallCancellation.Token).AsTask();
            Task<TcpClient> acceptJoin = joinListener.AcceptTcpClientAsync(overallCancellation.Token).AsTask();
            if (!string.IsNullOrWhiteSpace(targetExecutable))
            {
                targetProcess = StartTarget(targetExecutable, targetArguments);
                report.TargetProcessId = targetProcess.Id;
                report.State = "target-started";
                SaveReport(outputPath, report);
                Console.WriteLine($"Target started: pid={targetProcess.Id} {targetExecutable}");
            }
            else
            {
                Console.WriteLine("Start the original ChatServer.exe now. The probe is waiting for both upstream connections.");
            }

            using TcpClient data = await acceptData.ConfigureAwait(false);
            using TcpClient join = await acceptJoin.ConfigureAwait(false);
            data.NoDelay = true;
            join.NoDelay = true;
            report.State = "upstreams-connected";
            SaveReport(outputPath, report);

            NetworkStream dataStream = data.GetStream();
            NetworkStream joinStream = join.GetStream();
            byte[] dataRegistration = await ReadFrameWithTimeoutAsync(
                dataStream, overallCancellation.Token).ConfigureAwait(false);
            Capture(report, "data_registration", "target-to-exdata", dataRegistration);
            SaveReport(outputPath, report);
            byte[] joinRegistration = await ReadFrameWithTimeoutAsync(
                joinStream, overallCancellation.Token).ConfigureAwait(false);
            Capture(report, "join_registration", "target-to-join", joinRegistration);
            SaveReport(outputPath, report);

            byte[] authorization = ChatProtocol.BuildIpAuthorization(IPAddress.Loopback, "OriginalProbe");
            await dataStream.WriteAsync(authorization, overallCancellation.Token).ConfigureAwait(false);
            Capture(report, "ip_authorization", "probe-to-target", authorization);

            byte[] roomCreation = BuildRoomCreationRequest("Alice", "Bob");
            await dataStream.WriteAsync(roomCreation, overallCancellation.Token).ConfigureAwait(false);
            Capture(report, "room_creation", "probe-to-target", roomCreation);
            SaveReport(outputPath, report);

            byte[] firstAuthentication = await ReadFrameWithTimeoutAsync(
                dataStream, overallCancellation.Token).ConfigureAwait(false);
            byte[] secondAuthentication = await ReadFrameWithTimeoutAsync(
                dataStream, overallCancellation.Token).ConfigureAwait(false);
            Capture(report, "authentication_response_1", "target-to-exdata", firstAuthentication);
            Capture(report, "authentication_response_2", "target-to-exdata", secondAuthentication);

            AuthenticationTicket firstTicket = ParseAuthenticationTicket(firstAuthentication);
            AuthenticationTicket secondTicket = ParseAuthenticationTicket(secondAuthentication);
            AuthenticationTicket aliceTicket = SelectTicket(firstTicket, secondTicket, "Alice");
            AuthenticationTicket bobTicket = SelectTicket(firstTicket, secondTicket, "Bob");
            report.RoomId = aliceTicket.RoomId;
            report.AliceTokenFingerprint = TicketFingerprint(aliceTicket.Token);
            report.BobTokenFingerprint = TicketFingerprint(bobTicket.Token);
            SaveReport(outputPath, report);

            AuthenticatedClient aliceAuthentication = await DiscoverAuthenticationVariantAsync(
                targetPort,
                aliceTicket,
                report,
                outputPath,
                overallCancellation.Token).ConfigureAwait(false);
            using TcpClient alice = aliceAuthentication.Client;
            byte[] aliceMemberList = aliceAuthentication.MemberList;
            AuthenticationWireVariant authenticationVariant = aliceAuthentication.Variant;
            report.SelectedAuthenticationVariant = authenticationVariant.Name;
            SaveReport(outputPath, report);

            var bob = await ConnectClientAsync(targetPort, overallCancellation.Token).ConfigureAwait(false);
            byte[] bobAuthentication = BuildAuthenticationRequest(bobTicket, authenticationVariant);
            Capture(report, "bob_auth_request", "probe-to-target", bobAuthentication);
            await bob.GetStream().WriteAsync(bobAuthentication, overallCancellation.Token).ConfigureAwait(false);
            byte[] aliceJoinUpdate = await ReadClientFrameAsync(
                alice.GetStream(), authenticationVariant, report, "alice_join_update", overallCancellation.Token)
                .ConfigureAwait(false);
            byte[] bobMemberList = await ReadClientFrameAsync(
                bob.GetStream(), authenticationVariant, report, "bob_member_list", overallCancellation.Token)
                .ConfigureAwait(false);
            SaveReport(outputPath, report);

            byte aliceIndex = TryReadJoinedMemberIndex(aliceMemberList, out byte index) ? index : (byte)0;
            report.AliceMemberIndex = aliceIndex;
            byte[] chat = EncodeClientPacket(
                ChatProtocol.BuildChatMessage(aliceIndex, "hello Bob"), authenticationVariant);
            Capture(report, "alice_chat_request", "probe-to-target", chat);
            await alice.GetStream().WriteAsync(chat, overallCancellation.Token).ConfigureAwait(false);
            byte[] aliceChat = await ReadClientFrameAsync(
                alice.GetStream(), authenticationVariant, report, "alice_chat_echo", overallCancellation.Token)
                .ConfigureAwait(false);
            byte[] bobChat = await ReadClientFrameAsync(
                bob.GetStream(), authenticationVariant, report, "bob_chat_delivery", overallCancellation.Token)
                .ConfigureAwait(false);
            SaveReport(outputPath, report);

            bob.Dispose();
            await Task.Delay(250, overallCancellation.Token).ConfigureAwait(false);
            report.Notes.Add("Original target sends no member-leave notification after an abrupt Bob disconnect.");

            byte[] wakeBob = EncodeClientPacket(
                ChatProtocol.BuildChatMessage(aliceIndex, "wake Bob"), authenticationVariant);
            Capture(report, "alice_wake_request", "probe-to-target", wakeBob);
            await alice.GetStream().WriteAsync(wakeBob, overallCancellation.Token).ConfigureAwait(false);
            byte[] reinvitation = await ReadFrameWithTimeoutAsync(
                dataStream, overallCancellation.Token).ConfigureAwait(false);
            byte[] aliceWakeEcho = await ReadClientFrameAsync(
                alice.GetStream(), authenticationVariant, report, "alice_wake_echo", overallCancellation.Token)
                .ConfigureAwait(false);
            Capture(report, "room_reinvitation", "target-to-exdata", reinvitation);

            AuthenticationTicket reinvitationTicket = ParseReinvitationTicket(reinvitation);
            report.BobReinviteTokenFingerprint = TicketFingerprint(reinvitationTicket.Token);
            SaveReport(outputPath, report);

            using var bobRejoined = await ConnectClientAsync(targetPort, overallCancellation.Token).ConfigureAwait(false);
            byte[] bobRejoinAuthentication = BuildAuthenticationRequest(reinvitationTicket, authenticationVariant);
            Capture(report, "bob_rejoin_auth_request", "probe-to-target", bobRejoinAuthentication);
            await bobRejoined.GetStream().WriteAsync(
                bobRejoinAuthentication, overallCancellation.Token).ConfigureAwait(false);
            byte[] aliceRejoinUpdate = await ReadClientFrameAsync(
                alice.GetStream(), authenticationVariant, report, "alice_rejoin_update", overallCancellation.Token)
                .ConfigureAwait(false);
            byte[] bobRejoinedList = await ReadClientFrameAsync(
                bobRejoined.GetStream(), authenticationVariant, report, "bob_rejoined_member_list",
                overallCancellation.Token).ConfigureAwait(false);
            byte[] bobPendingChat = await ReadClientFrameAsync(
                bobRejoined.GetStream(), authenticationVariant, report, "bob_pending_chat", overallCancellation.Token)
                .ConfigureAwait(false);

            // C3 probe goes last so a 2s read timeout can never desync an earlier step.
            // Native receive math: the C3 body is DESX(plaintext including the C1 length byte)
            // followed by a pad-count byte, then the target reapplies XOR32 over the packet.
            // Client order is XOR32 first, then DESX wrapping.
            byte[] c3Plain = EncodeClientPacket(
                ChatProtocol.BuildChatMessage(aliceIndex, "hello C3"), authenticationVariant);
            byte[] c3Chat = ChatDesx.WrapClientFrame(c3Plain);
            Capture(report, "alice_c3_chat_request", "probe-to-target", c3Chat);
            await alice.GetStream().WriteAsync(c3Chat, overallCancellation.Token).ConfigureAwait(false);
            byte[]? aliceC3Wire = await TryReadFrameWithTimeoutAsync(
                alice.GetStream(), C3ProbeTimeout, overallCancellation.Token).ConfigureAwait(false);
            byte[]? bobC3Wire = await TryReadFrameWithTimeoutAsync(
                bobRejoined.GetStream(), C3ProbeTimeout, overallCancellation.Token).ConfigureAwait(false);
            if (aliceC3Wire is not null && bobC3Wire is not null)
            {
                CaptureClientPacket(
                    report, "alice_c3_chat_echo", aliceC3Wire,
                    DecodeClientPacket(aliceC3Wire, authenticationVariant));
                CaptureClientPacket(
                    report, "bob_c3_chat_delivery", bobC3Wire,
                    DecodeClientPacket(bobC3Wire, authenticationVariant));
            }
            else
            {
                report.Notes.Add(
                    "Target did not answer the C3 DESX chat probe within 2s; C3 support unverified.");
            }

            // DESX len%8==1 live check (总账 §2.1 ⚠): the send-side rounding is
            // ceil(len/8)*8 in BOTH the native (sub_14000F6F0: v7=ceil(a4/8)*8, pad
            // byte written unencrypted after the ciphertext) and the rewrite
            // (ChatDesx.WrapClientFrame: (len+7)&~7). The pseudo-level formula that
            // differs at len%8==1 belongs to the DECRYPT-side wrapper sub_14000F5E0,
            // whose input counts the pad byte; comparing it against the send side was
            // a domain mix-up. These two frames still put plaintext lengths 9 and 17
            // (1 mod 8) on the wire so both servers demonstrate identical accept+echo
            // behaviour on the degenerate length.
            await ProbeDesxLengthOneModEightAsync(
                alice,
                bobRejoined,
                aliceIndex,
                authenticationVariant,
                report,
                outputPath,
                overallCancellation.Token).ConfigureAwait(false);

            // L-15 live round: A0 failure/boundary frames against the real target
            // (总账 §5.1). ③ empty-name is injected directly; ② first-ticket and
            // ④ second-ticket failures are hunted by an A0 flood whose signature
            // depends on the live auth-slot parity (pure A0 moves 2 slots at a
            // time, so only one of the two can fire per parity - the flip attempt
            // via bob disconnect + A2 re-invite is best-effort); the room-full
            // composite (Room=FFFF) is opportunistically hunted up to the cap.
            await ProbeA0FailurePathsAsync(
                alice,
                bobRejoined,
                dataStream,
                aliceIndex,
                authenticationVariant,
                report,
                outputPath,
                overallCancellation.Token).ConfigureAwait(false);

            SaveReport(outputPath, report);
            report.Success = true;
            report.State = "completed";
            report.FinishedUtc = DateTime.UtcNow;
            SaveReport(outputPath, report);
            Console.WriteLine($"ORIGINAL PROBE PASSED: {outputPath}");
            return 0;
        }
        catch (Exception exception)
        {
            report.Success = false;
            report.State = "failed";
            report.Error = exception.ToString();
            report.FinishedUtc = DateTime.UtcNow;
            SaveReport(outputPath, report);
            Console.Error.WriteLine("ORIGINAL PROBE FAILED: " + exception.Message);
            Console.Error.WriteLine("Partial report: " + outputPath);
            return 1;
        }
        finally
        {
            dataListener.Stop();
            joinListener.Stop();
            await StopTargetAsync(targetProcess, report).ConfigureAwait(false);
            report.FinishedUtc ??= DateTime.UtcNow;
            SaveReport(outputPath, report);
            targetProcess?.Dispose();
        }
    }

    /// <summary>
    /// DESX len%8==1 live A/B step (总账 §2.1 ⚠ / §5.1). Sends chat frames whose
    /// wrapped plaintext length is 9 and 17 bytes (1 mod 8 - the length the ledger
    /// flagged for a possible block-count divergence) and captures whatever comes
    /// back. A silent target, a protocol error, or a connection close are all valid
    /// observations here, never probe failures: the original-vs-rewrite verdict is
    /// the pairwise JSON diff of the desx_len9_* / desx_len17_* keys.
    /// </summary>
    private static async Task ProbeDesxLengthOneModEightAsync(
        TcpClient alice,
        TcpClient bobRejoined,
        byte aliceIndex,
        AuthenticationWireVariant variant,
        ProbeReport report,
        string outputPath,
        CancellationToken overallCancellation)
    {
        // Chat frame = C1(1) + size(1) + head(1) + index(1) + textLen(1) + text, so the
        // WrapClientFrame plaintext (frame minus its first byte) is 9 bytes for a
        // 5-char text and 17 bytes for a 13-char text.
        (string Label, string Text)[] cases =
        [
            ("len9", "hello"),
            ("len17", "hello_len17ok"),
        ];

        foreach ((string label, string text) in cases)
        {
            bool alive = await SendDesxProbeFormAsync(
                alice,
                bobRejoined,
                variant,
                report,
                outputPath,
                $"desx_{label}",
                ChatProtocol.BuildChatMessage(aliceIndex, text),
                overallCancellation).ConfigureAwait(false);
            if (!alive)
            {
                report.Notes.Add(
                    "desx_len_probe: target closed the client connection; remaining len%8==1 forms " +
                    "unobservable on this run (same fixed order on both sides).");
                break;
            }
        }

        SaveReport(outputPath, report);
    }

    /// <summary>Send one C3 probe form and capture the target's reaction tolerantly.
    /// Returns false only when the client face was closed by the target.</summary>
    private static async Task<bool> SendDesxProbeFormAsync(
        TcpClient alice,
        TcpClient bobRejoined,
        AuthenticationWireVariant variant,
        ProbeReport report,
        string outputPath,
        string captureKey,
        byte[] plainFrame,
        CancellationToken overallCancellation)
    {
        byte[] frame = ChatDesx.WrapClientFrame(plainFrame);
        Capture(report, captureKey, "probe-to-target", frame);

        Stream aliceStream = alice.GetStream();
        try
        {
            await aliceStream.WriteAsync(frame, overallCancellation).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or ObjectDisposedException or SocketException ||
            (exception is OperationCanceledException && !overallCancellation.IsCancellationRequested))
        {
            report.Notes.Add($"{captureKey}: write failed ({exception.GetType().Name}); client face closed.");
            SaveReport(outputPath, report);
            return false;
        }

        (byte[]? echo, string? echoFailure) = await TryReadClientFrameTolerantAsync(
            aliceStream, C3ProbeTimeout, overallCancellation).ConfigureAwait(false);
        if (echo is not null)
        {
            CaptureClientPacket(report, captureKey + "_echo", echo, DecodeClientPacket(echo, variant));
        }
        else
        {
            report.Notes.Add($"{captureKey}_echo: {echoFailure}");
        }

        bool aliceAlive = echo is not null || echoFailure != "connection-closed-by-target";

        (byte[]? delivery, string? deliveryFailure) = await TryReadClientFrameTolerantAsync(
            bobRejoined.GetStream(), C3ProbeTimeout, overallCancellation).ConfigureAwait(false);
        if (delivery is not null)
        {
            CaptureClientPacket(
                report, captureKey + "_delivery", delivery, DecodeClientPacket(delivery, variant));
        }
        else
        {
            report.Notes.Add($"{captureKey}_delivery: {deliveryFailure}");
        }

        SaveReport(outputPath, report);
        return aliceAlive;
    }

    /// <summary>Tolerant single-frame read for the degenerate-form probe: a timeout, a
    /// target-side close, or a protocol error are all valid observations there, never
    /// probe failures. Returns the frame or the failure reason.</summary>
    private static async Task<(byte[]? Frame, string? Failure)> TryReadClientFrameTolerantAsync(
        Stream stream,
        TimeSpan timeout,
        CancellationToken overallCancellation)
    {
        try
        {
            byte[] frame = await ReadFrameWithTimeoutAsync(stream, timeout, overallCancellation).ConfigureAwait(false);
            return (frame, null);
        }
        catch (EndOfStreamException)
        {
            return (null, "connection-closed-by-target");
        }
        catch (InvalidDataException exception)
        {
            return (null, "protocol-error: " + exception.Message);
        }
        catch (IOException exception)
        {
            return (null, "io-error: " + exception.Message);
        }
        catch (SocketException exception)
        {
            return (null, "socket-error: " + exception.Message);
        }
        catch (OperationCanceledException) when (!overallCancellation.IsCancellationRequested)
        {
            return (null, "timeout");
        }
    }

    /// <summary>
    /// L-15 live round: A0 failure/boundary frames (总账 §5.1, static basis = the
    /// 2026-10-24 A0 取证档). Per sub_14000B980 the two 44-byte responses are sent
    /// unconditionally with Result=(token>=0) per frame, so the reachable live
    /// signatures are: ③ empty-name (Room=0000/Result=1/Ticket=0 both frames),
    /// ② first-ticket failure (frame1 Result=0/Ticket=FFFFFFFF, frame2
    /// Result=1/Ticket=0 - v3 stays zero), ④ second-ticket failure (frame1 keeps
    /// the deleted token, frame2 Result=0/FFFFFFFF), and the room-full composite
    /// (Room=FFFF; tickets are still attempted per the pseudo). Pure A0 floods
    /// move the auth cursor 2 slots at a time (④ even self-sustains by deleting
    /// ticket1), so only one of ②/④ fires per parity; a single flip attempt is
    /// made via bob disconnect + A2 re-invite. Everything is captured
    /// opportunistically with iteration indices in Notes; missing signatures are
    /// an honest observation, not a probe failure.
    /// </summary>
    private static async Task ProbeA0FailurePathsAsync(
        TcpClient alice,
        TcpClient bobRejoined,
        NetworkStream dataStream,
        byte aliceIndex,
        AuthenticationWireVariant variant,
        ProbeReport report,
        string outputPath,
        CancellationToken overallCancellation)
    {
        // ③ empty-name: the outer else branch allocates nothing (v2=v3=v4=0).
        byte[] emptyNameRequest = BuildRoomCreationRequest(string.Empty, string.Empty);
        (byte[]? empty1, byte[]? empty2, string? emptyFailure) = await SendA0ExchangeAsync(
            dataStream, emptyNameRequest, report, outputPath, "a0_empty_name", overallCancellation)
            .ConfigureAwait(false);
        if (emptyFailure is not null)
        {
            report.Notes.Add($"a0_empty_name: {emptyFailure}; skipping the A0 flood.");
            SaveReport(outputPath, report);
            return;
        }

        // Flood phase: pure A0 until a failure signature, the other signature, or
        // the room-full composite appears (cap 6000 ≈ 5000 rooms + slack).
        byte[] request = BuildRoomCreationRequest("Alice", "Bob");
        bool sawFirstTicketFailure = false;
        bool sawSecondTicketFailure = false;
        int firstFailureAt = -1;
        int secondFailureAt = -1;
        int roomFullAt = -1;
        int sent = 0;
        bool floodBroken = false;
        while (sent < 6000 && !(sawFirstTicketFailure && sawSecondTicketFailure && roomFullAt > 0))
        {
            sent++;
            (byte[]? f1, byte[]? f2, string? failure) = await SendA0ExchangeTolerantAsync(
                dataStream, request, overallCancellation).ConfigureAwait(false);
            if (failure is not null)
            {
                report.Notes.Add($"a0_flood: exchange failed at iteration {sent} ({failure}); stopping.");
                floodBroken = true;
                break;
            }

            if (f1 is null || f2 is null)
            {
                continue;
            }

            bool isFirstFailure = IsFirstTicketFailureResponse(f1, f2);
            bool isSecondFailure = IsSecondTicketFailureResponse(f1, f2);
            bool isRoomFull = IsRoomFullResponse(f1);
            if ((isFirstFailure || isSecondFailure) && firstFailureAt < 0)
            {
                firstFailureAt = sent;
                sawFirstTicketFailure = isFirstFailure;
                sawSecondTicketFailure = isSecondFailure;
                Capture(report, "a0_flood_failure_1", "target-to-exdata", f1);
                Capture(report, "a0_flood_failure_2", "target-to-exdata", f2);
                report.Notes.Add(
                    $"a0_flood: failure signature at iteration {sent}: " +
                    (isFirstFailure ? "first-ticket failure (frame1 Result=0)." : "second-ticket failure (frame2 Result=0)."));
                SaveReport(outputPath, report);
            }
            else if ((isFirstFailure || isSecondFailure) && firstFailureAt > 0 && secondFailureAt < 0)
            {
                bool sameKind = isFirstFailure == sawFirstTicketFailure;
                if (!sameKind)
                {
                    secondFailureAt = sent;
                    Capture(report, "a0_flood_failure_other_1", "target-to-exdata", f1);
                    Capture(report, "a0_flood_failure_other_2", "target-to-exdata", f2);
                    report.Notes.Add(
                        $"a0_flood: opposite failure signature at iteration {sent}: " +
                        (isFirstFailure ? "first-ticket failure." : "second-ticket failure."));
                    SaveReport(outputPath, report);
                }
            }

            if (isRoomFull && roomFullAt < 0)
            {
                roomFullAt = sent;
                Capture(report, "a0_flood_room_full_1", "target-to-exdata", f1);
                Capture(report, "a0_flood_room_full_2", "target-to-exdata", f2);
                report.Notes.Add($"a0_flood: Room=FFFF composite captured at iteration {sent}.");
                SaveReport(outputPath, report);
            }

            // Parity-flip attempt: once one failure kind is stuck (the self-sustaining
            // ④ oscillation or the ② dead-end), drop bob's live session and try one
            // A2 re-invite to move the auth cursor by exactly one slot.
            if (firstFailureAt > 0 && secondFailureAt < 0 && sent - Math.Max(firstFailureAt, 1) == 40)
            {
                report.Notes.Add($"a0_flood: parity-flip attempt at iteration {sent} (bob disconnect + wake).");
                bobRejoined.Dispose();
                await Task.Delay(250, overallCancellation).ConfigureAwait(false);
                byte[] wake = EncodeClientPacket(
                    ChatProtocol.BuildChatMessage(aliceIndex, "wake Bob"), variant);
                try
                {
                    await alice.GetStream().WriteAsync(wake, overallCancellation).ConfigureAwait(false);
                }
                catch (Exception exception) when (
                    exception is IOException or ObjectDisposedException or SocketException)
                {
                    report.Notes.Add("a0_flood: wake write failed; alice client face closed.");
                }

                (byte[]? reinvitation, string? wakeFailure) = await TryReadFrameTolerantAsync(
                    dataStream, C3ProbeTimeout, overallCancellation).ConfigureAwait(false);
                if (reinvitation is not null)
                {
                    Capture(report, "a0_parity_wake_reinvitation", "target-to-exdata", reinvitation);
                }
                else
                {
                    report.Notes.Add($"a0_parity_wake_reinvitation: {wakeFailure}");
                }

                SaveReport(outputPath, report);
            }
        }

        report.Notes.Add(
            $"a0_flood summary: sent {sent}{(floodBroken ? " (broken early)" : string.Empty)}, " +
            $"first-failure at {firstFailureAt}, opposite-failure at {secondFailureAt}, room-full at {roomFullAt}.");
        SaveReport(outputPath, report);
    }

    /// <summary>Write one A0 request on the EXDS leg and read the two unconditional
    /// 44-byte responses, capturing both. Throws on timeout - used for the
    /// deterministic empty-name step only.</summary>
    private static async Task<(byte[] First, byte[] Second, string? Failure)> SendA0ExchangeAsync(
        NetworkStream dataStream,
        byte[] request,
        ProbeReport report,
        string outputPath,
        string capturePrefix,
        CancellationToken overallCancellation)
    {
        try
        {
            await dataStream.WriteAsync(request, overallCancellation).ConfigureAwait(false);
            byte[] first = await ReadFrameWithTimeoutAsync(
                dataStream, C3ProbeTimeout, overallCancellation).ConfigureAwait(false);
            byte[] second = await ReadFrameWithTimeoutAsync(
                dataStream, C3ProbeTimeout, overallCancellation).ConfigureAwait(false);
            Capture(report, capturePrefix + "_1", "target-to-exdata", first);
            Capture(report, capturePrefix + "_2", "target-to-exdata", second);
            SaveReport(outputPath, report);
            return (first, second, null);
        }
        catch (Exception exception) when (
            exception is IOException or SocketException ||
            (exception is OperationCanceledException && !overallCancellation.IsCancellationRequested))
        {
            return (null!, null!, exception.GetType().Name);
        }
    }

    /// <summary>Tolerant A0 exchange for the flood: any transport failure becomes a
    /// failure string instead of an exception.</summary>
    private static async Task<(byte[]? First, byte[]? Second, string? Failure)> SendA0ExchangeTolerantAsync(
        NetworkStream dataStream,
        byte[] request,
        CancellationToken overallCancellation)
    {
        try
        {
            await dataStream.WriteAsync(request, overallCancellation).ConfigureAwait(false);
            byte[] first = await ReadFrameWithTimeoutAsync(
                dataStream, C3ProbeTimeout, overallCancellation).ConfigureAwait(false);
            byte[] second = await ReadFrameWithTimeoutAsync(
                dataStream, C3ProbeTimeout, overallCancellation).ConfigureAwait(false);
            return (first, second, null);
        }
        catch (Exception exception) when (
            exception is IOException or EndOfStreamException or InvalidDataException or SocketException ||
            (exception is OperationCanceledException && !overallCancellation.IsCancellationRequested))
        {
            return (null, null, exception.GetType().Name);
        }
    }

    private static async Task<(byte[]? Frame, string? Failure)> TryReadFrameTolerantAsync(
        Stream stream,
        TimeSpan timeout,
        CancellationToken overallCancellation)
    {
        try
        {
            byte[] frame = await ReadFrameWithTimeoutAsync(stream, timeout, overallCancellation).ConfigureAwait(false);
            return (frame, null);
        }
        catch (EndOfStreamException)
        {
            return (null, "connection-closed-by-target");
        }
        catch (InvalidDataException exception)
        {
            return (null, "protocol-error: " + exception.Message);
        }
        catch (IOException exception)
        {
            return (null, "io-error: " + exception.Message);
        }
        catch (SocketException exception)
        {
            return (null, "socket-error: " + exception.Message);
        }
        catch (OperationCanceledException) when (!overallCancellation.IsCancellationRequested)
        {
            return (null, "timeout");
        }
    }

    /// <summary>② first-ticket failure: frame1 Result=0 with the FFFFFFFF token while
    /// frame2 reports the untouched zero token as a success. ⚠ Wire offset: the native
    /// send helper sub_14000B740 inserts an 0xE1 byte after the size field (44→45),
    /// so Result lives at [4], Room at [5..7) and the ticket at [33..37) on the wire;
    /// the rewrite replicates that insert, so both sides need the same shift.</summary>
    private static bool IsFirstTicketFailureResponse(byte[] frame1, byte[] frame2) =>
        frame1.Length >= 37 && frame2.Length >= 37 &&
        ReadResultField(frame1) == 0 && ReadTicketField(frame1) == 0xFFFFFFFFu && ReadResultField(frame2) == 1;

    /// <summary>④ second-ticket failure: frame2 Result=0 with FFFFFFFF while frame1
    /// keeps the (already deleted) first token as a success.</summary>
    private static bool IsSecondTicketFailureResponse(byte[] frame1, byte[] frame2) =>
        frame1.Length >= 37 && frame2.Length >= 37 &&
        ReadResultField(frame1) == 1 && ReadResultField(frame2) == 0 && ReadTicketField(frame2) == 0xFFFFFFFFu;

    /// <summary>Room-full composite: the Room field carries the native -1 (FFFF).</summary>
    private static bool IsRoomFullResponse(byte[] frame1) =>
        frame1.Length >= 7 && frame1[5] == 0xFF && frame1[6] == 0xFF;

    /// <summary>Result byte offset on the wire: 4 when the native 0xE1 insert is
    /// present (the common case for both targets), 3 for a bare 44-byte frame.</summary>
    private static int ReadResultOffset(byte[] frame) =>
        frame.Length > 3 && frame[2] == 0xE1 ? 4 : 3;

    private static int ReadResultField(byte[] frame) => frame[ReadResultOffset(frame)];

    private static uint ReadTicketField(byte[] frame) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(
            frame.AsSpan(ReadResultOffset(frame) + 29, 4));

    private static Process StartTarget(string executable, string arguments)
    {
        string fullPath = Path.GetFullPath(executable);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Probe target executable was not found.", fullPath);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = fullPath,
            Arguments = arguments,
            WorkingDirectory = Path.GetDirectoryName(fullPath)!,
            UseShellExecute = false,
        };
        return Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the probe target.");
    }

    private static async Task StopTargetAsync(Process? process, ProbeReport report)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.CloseMainWindow();
                using var graceful = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    await process.WaitForExitAsync(graceful.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }

            report.TargetExitCode = process.ExitCode;
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static async Task<TcpClient> ConnectClientAsync(int port, CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch (SocketException exception)
            {
                lastError = exception;
                client.Dispose();
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new IOException($"Could not connect to ChatServer on 127.0.0.1:{port}.", lastError);
    }

    private static async Task<AuthenticatedClient> DiscoverAuthenticationVariantAsync(
        int targetPort,
        AuthenticationTicket ticket,
        ProbeReport report,
        string outputPath,
        CancellationToken overallCancellation)
    {
        foreach (AuthenticationWireVariant variant in AuthenticationVariants)
        {
            TcpClient client = await ConnectClientAsync(targetPort, overallCancellation).ConfigureAwait(false);
            byte[] request = BuildAuthenticationRequest(ticket, variant);
            string captureName = "alice_auth_request_" + variant.Name.Replace('-', '_');
            Capture(report, captureName, "probe-to-target", request);
            report.Notes.Add($"Trying client authentication layout: {variant.Name}");
            SaveReport(outputPath, report);
            try
            {
                await client.GetStream().WriteAsync(request, overallCancellation).ConfigureAwait(false);
                byte[] wireMemberList = await ReadFrameWithTimeoutAsync(
                    client.GetStream(), TimeSpan.FromMilliseconds(1500), overallCancellation).ConfigureAwait(false);
                byte[] memberList = DecodeClientPacket(wireMemberList, variant);
                CaptureClientPacket(report, "alice_member_list", wireMemberList, memberList);
                report.Notes.Add($"Accepted client authentication layout: {variant.Name}");
                return new AuthenticatedClient(client, memberList, variant);
            }
            catch (OperationCanceledException) when (!overallCancellation.IsCancellationRequested)
            {
                report.Notes.Add($"No response for client authentication layout: {variant.Name}");
                client.Dispose();
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                report.Notes.Add($"Rejected client authentication layout {variant.Name}: {exception.Message}");
                client.Dispose();
            }

            SaveReport(outputPath, report);
            await Task.Delay(150, overallCancellation).ConfigureAwait(false);
        }

        throw new InvalidDataException("The target rejected every known client authentication layout.");
    }

    private static AuthenticationTicket SelectTicket(
        AuthenticationTicket first,
        AuthenticationTicket second,
        string name)
    {
        if (first.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return first;
        }

        if (second.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return second;
        }

        throw new InvalidDataException($"No authentication response was returned for {name}.");
    }

    private static AuthenticationTicket ParseAuthenticationTicket(byte[] packet)
    {
        byte[] payload = UnwrapE1(packet);
        if (payload.Length < 41 || payload[0] != 0xC1 || payload[2] != 0xA0 || payload[3] == 0)
        {
            throw new InvalidDataException("Target returned an invalid room authentication response.");
        }

        return new AuthenticationTicket(
            BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(4, 2)),
            ChatProtocol.ReadFixedString(payload.AsSpan(6, 10)),
            BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(32, 4)));
    }

    private static AuthenticationTicket ParseReinvitationTicket(byte[] packet)
    {
        byte[] payload = UnwrapE1(packet);
        if (payload.Length < 20 || payload[0] != 0xC1 || payload[2] != 0xA2)
        {
            throw new InvalidDataException("Target returned an invalid room reinvitation response.");
        }

        return new AuthenticationTicket(
            BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(4, 2)),
            ChatProtocol.ReadFixedString(payload.AsSpan(6, 10)),
            BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(16, 4)));
    }

    private static byte[] BuildAuthenticationRequest(
        AuthenticationTicket ticket,
        AuthenticationWireVariant variant)
    {
        int offset = variant.FieldShift;
        byte[] packet = new byte[16 + offset];
        packet[0] = 0xC1;
        packet[1] = checked((byte)packet.Length);
        packet[2] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4 + offset, 2), ticket.RoomId);
        WriteFixedName(packet.AsSpan(6 + offset, 10), ticket.Token.ToString());
        if (variant.EncryptToken)
        {
            ChatProtocol.Xor3(packet.AsSpan(6 + offset, 10));
        }

        if (variant.EncryptPacket)
        {
            ChatProtocol.EncryptClientTransport(packet);
        }

        return packet;
    }

    private static byte[] EncodeClientPacket(byte[] packet, AuthenticationWireVariant variant)
    {
        if (variant.EncryptPacket)
        {
            ChatProtocol.EncryptClientTransport(packet);
        }

        return packet;
    }

    private static byte[] DecodeClientPacket(byte[] packet, AuthenticationWireVariant variant)
    {
        // This native build applies XOR32 only to packets received from chat clients.
        // Its server-to-client member, chat and state packets are already plain on the wire.
        _ = variant;
        return packet;
    }

    private static async Task<byte[]> ReadClientFrameAsync(
        Stream stream,
        AuthenticationWireVariant variant,
        ProbeReport report,
        string captureName,
        CancellationToken cancellationToken)
    {
        byte[] wirePacket = await ReadFrameWithTimeoutAsync(stream, cancellationToken).ConfigureAwait(false);
        byte[] decodedPacket = DecodeClientPacket(wirePacket, variant);
        CaptureClientPacket(report, captureName, wirePacket, decodedPacket);
        return decodedPacket;
    }

    private static void CaptureClientPacket(
        ProbeReport report,
        string name,
        byte[] wirePacket,
        byte[] decodedPacket)
    {
        Capture(report, name + "_wire", "target-to-client", wirePacket);
        Capture(report, name, "target-to-client-decoded", decodedPacket);
    }

    private static byte[] UnwrapE1(byte[] packet)
    {
        if (packet.Length >= 4 && packet[0] == 0xC1 && packet[2] == 0xE1)
        {
            byte[] result = new byte[packet.Length - 1];
            result[0] = 0xC1;
            result[1] = checked((byte)result.Length);
            result[2] = packet[3];
            packet.AsSpan(4).CopyTo(result.AsSpan(3));
            return result;
        }

        if (packet.Length >= 5 && packet[0] == 0xC2 && packet[3] == 0xE1)
        {
            byte[] result = new byte[packet.Length - 1];
            result[0] = 0xC2;
            result[1] = (byte)(result.Length >> 8);
            result[2] = (byte)result.Length;
            result[3] = packet[4];
            packet.AsSpan(5).CopyTo(result.AsSpan(4));
            return result;
        }

        return packet;
    }

    private static bool TryReadJoinedMemberIndex(byte[] memberList, out byte index)
    {
        index = 0;
        if (memberList.Length < 19 || memberList[0] != 0xC2 || memberList[3] != 0x02 || memberList[6] == 0)
        {
            return false;
        }

        index = memberList[8];
        return true;
    }

    private static byte[] BuildRoomCreationRequest(string clientName, string friendName)
    {
        byte[] packet = new byte[32];
        packet[0] = 0xC1;
        packet[1] = checked((byte)packet.Length);
        packet[2] = 0xA0;
        WriteFixedName(packet.AsSpan(3, 10), clientName);
        WriteFixedName(packet.AsSpan(13, 10), friendName);
        packet[23] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(24, 2), 0x120);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(28, 2), 0x121);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(30, 2), 1);
        return packet;
    }

    private static void WriteFixedName(Span<byte> destination, string name)
    {
        destination.Clear();
        byte[] bytes = Encoding.ASCII.GetBytes(name);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    private static async Task<byte[]> ReadFrameWithTimeoutAsync(
        Stream stream,
        CancellationToken overallCancellation)
    {
        return await ReadFrameWithTimeoutAsync(stream, StepTimeout, overallCancellation).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadFrameWithTimeoutAsync(
        Stream stream,
        TimeSpan stepTimeout,
        CancellationToken overallCancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(overallCancellation);
        timeout.CancelAfter(stepTimeout);
        return await ReadFrameBytesAsync(stream, timeout.Token).ConfigureAwait(false);
    }

    private static async Task<byte[]?> TryReadFrameWithTimeoutAsync(
        Stream stream,
        TimeSpan stepTimeout,
        CancellationToken overallCancellation)
    {
        try
        {
            return await ReadFrameWithTimeoutAsync(stream, stepTimeout, overallCancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!overallCancellation.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task<byte[]> ReadFrameBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] firstTwo = new byte[2];
        await ReadExactlyAsync(stream, firstTwo, cancellationToken).ConfigureAwait(false);
        int size;
        int prefixLength;
        byte[] prefix;
        if (firstTwo[0] is 0xC1 or 0xC3)
        {
            size = firstTwo[1];
            prefixLength = 2;
            prefix = firstTwo;
        }
        else if (firstTwo[0] is 0xC2 or 0xC4)
        {
            byte[] third = new byte[1];
            await ReadExactlyAsync(stream, third, cancellationToken).ConfigureAwait(false);
            size = (firstTwo[1] << 8) | third[0];
            prefixLength = 3;
            prefix = [firstTwo[0], firstTwo[1], third[0]];
        }
        else
        {
            throw new InvalidDataException($"Unexpected packet header 0x{firstTwo[0]:X2}.");
        }

        if (size < prefixLength || size > 0x80000)
        {
            throw new InvalidDataException($"Invalid packet size {size}.");
        }

        byte[] packet = new byte[size];
        prefix.CopyTo(packet, 0);
        await ReadExactlyAsync(stream, packet.AsMemory(prefixLength), cancellationToken).ConfigureAwait(false);
        return packet;
    }

    private static async Task ReadExactlyAsync(
        Stream stream,
        Memory<byte> target,
        CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < target.Length)
        {
            int count = await stream.ReadAsync(target[offset..], cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                throw new EndOfStreamException();
            }

            offset += count;
        }
    }

    private static void Capture(ProbeReport report, string name, string direction, byte[] packet)
    {
        int headOffset = packet.Length > 2 && packet[0] is 0xC1 or 0xC3 ? 2 : 3;
        report.Packets[name] = new CapturedPacket
        {
            Direction = direction,
            Length = packet.Length,
            Header = packet.Length > 0 ? $"0x{packet[0]:X2}" : string.Empty,
            HeadCode = packet.Length > headOffset ? $"0x{packet[headOffset]:X2}" : string.Empty,
            BytesHex = Convert.ToHexString(packet),
            CapturedUtc = DateTime.UtcNow,
        };
    }

    /// <summary>
    /// A ticket digest for the report (report #31 A-11): 32-bit tickets are live
    /// credentials for the ticket lifetime, so the probe must not park the raw value
    /// next to the (already redacted) packet captures. Eight hex characters keep two
    /// runs comparable without being replayable.
    /// </summary>
    private static string TicketFingerprint(uint token)
    {
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.ASCII.GetBytes(token.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            digest);
        return Convert.ToHexString(digest[..4]);
    }

    private static void SaveReport(string outputPath, ProbeReport report)
    {
        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = outputPath + ".tmp";
        string json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(temporaryPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporaryPath, outputPath, overwrite: true);
    }

    private static string? GetStringArgument(string[] args, string name)
    {
        for (int index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static int? GetInt32Argument(string[] args, string name) =>
        int.TryParse(GetStringArgument(args, name), out int value) ? value : null;

    private sealed record AuthenticationTicket(ushort RoomId, string Name, uint Token);

    private sealed record AuthenticationWireVariant(
        string Name,
        int FieldShift,
        bool EncryptToken,
        bool EncryptPacket);

    private sealed record AuthenticatedClient(
        TcpClient Client,
        byte[] MemberList,
        AuthenticationWireVariant Variant);

    private sealed class ProbeReport
    {
        public string Schema { get; init; } = "mu-chatserver-original-probe/v1";
        public DateTime StartedUtc { get; init; }
        public DateTime? FinishedUtc { get; set; }
        public string State { get; set; } = string.Empty;
        public bool Success { get; set; }
        public string? Error { get; set; }
        public int DataPort { get; init; }
        public int JoinPort { get; init; }
        public int TargetPort { get; init; }
        public string? TargetExecutable { get; init; }
        public int? TargetProcessId { get; set; }
        public int? TargetExitCode { get; set; }
        public ushort? RoomId { get; set; }
        // Report #31 A-11: these used to be the raw 32-bit tickets, i.e. live
        // credentials parked on disk in a plaintext report, while the packet capturer
        // deliberately redacts them. A short digest still correlates two probe runs
        // without being replayable.
        public string? AliceTokenFingerprint { get; set; }
        public string? BobTokenFingerprint { get; set; }
        public string? BobReinviteTokenFingerprint { get; set; }
        public byte? AliceMemberIndex { get; set; }
        public string? SelectedAuthenticationVariant { get; set; }
        public List<string> Notes { get; } = [];
        public Dictionary<string, CapturedPacket> Packets { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class CapturedPacket
    {
        public string Direction { get; init; } = string.Empty;
        public int Length { get; init; }
        public string Header { get; init; } = string.Empty;
        public string HeadCode { get; init; } = string.Empty;
        public string BytesHex { get; init; } = string.Empty;
        public DateTime CapturedUtc { get; init; }
    }
}
