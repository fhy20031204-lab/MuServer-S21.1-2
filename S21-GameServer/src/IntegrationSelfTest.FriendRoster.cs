using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// Exercises the native EXDS C2/BE roster contract through real TCP sockets, using fake
    /// JoinServer/DataServer and a fake EXDS that emits exact 20+11N inner roster replies.
    /// This validates the GS tunnel/parser/client path; it does not claim a live EXDS run.
    /// </summary>
    internal static async Task RunFriendRosterTunnelTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        var exListener = new TcpListener(IPAddress.Loopback, 0);
        exListener.Start(backlog: 1);
        using var fakeEx = new FakeExDataServerCapture(exListener);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] joinRequest = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(joinRequest.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            byte[] selectClient =
            [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selectRequest, cancellation.Token).ConfigureAwait(false);
            byte[] selectFirst = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(selectFirst[0] == 0xC3, "friend roster: character-select reply begins with C3");
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token)
                .ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            long forwardedBefore = host.FriendRepliesForwarded;
            long rejectedBefore = host.FriendRepliesRejected;

            // A real wire 0x50 request normalizes to internal 0xC0 and reaches EXDS as C1 13 E1 60.
            SeedFriendRosterProjection(host, clientIndex, online: 1, channel: 0x55, context: "empty response reset");
            await SendAndCheckRosterRequestAsync(client, fakeEx, clientIndex, cancellation.Token).ConfigureAwait(false);
            byte[] emptyRoster = BuildRosterInner(
                clientIndex, "Hero", mailTotal: 4, server: 0xFF,
                entries: Array.Empty<(string Name, byte State)>());
            await fakeEx.SendSegmentedAsync(WrapRosterReply(emptyRoster), cancellation.Token, 1, 1, 1, 2, 7)
                .ConfigureAwait(false);
            byte[] emptyClientRoster = await ReadC2ClientFrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(emptyClientRoster.AsSpan().SequenceEqual(new byte[] { 0xC2, 0, 7, 0xD3, 4, 0x32, 0 }),
                "friend roster: empty EXDS roster becomes exact C2 00 07 D3 04 32 00");
            AssertFriendRosterProjection(host, clientIndex, expectedOnline: 0, expectedChannel: -1,
                context: "empty FF server sentinel");

            // Fifty entries are a synthetic GS parser/transport stress case (not a claim about
            // EXDS's maximum friend-row count) and make the inner C2 reply 570B (>255).
            // State bytes are copied verbatim,
            // including offline/online and sentinel values (no local renumbering or normalization).
            var fiftyEntries = new List<(string Name, byte State)>(50);
            for (int i = 0; i < 50; i++)
            {
                byte state = i switch { 0 => 0x00, 1 => 0x01, 2 => 0xFE, 3 => 0xFF, _ => (byte)(i % 0x14) };
                fiftyEntries.Add(($"PEER{i:D2}", state));
            }

            SeedFriendRosterProjection(host, clientIndex, online: 1, channel: 0x55, context: "50-row response refresh");
            await SendAndCheckRosterRequestAsync(client, fakeEx, clientIndex, cancellation.Token).ConfigureAwait(false);
            byte[] fiftyRoster = BuildRosterInner(clientIndex, "Hero", mailTotal: 9, server: 0x12, fiftyEntries);
            Assert(fiftyRoster.Length == 570 && fiftyRoster[1] == 0x02 && fiftyRoster[2] == 0x3A,
                "friend roster: 50 entries produce a C2/BE inner frame longer than 255 bytes");
            byte[] fiftyOuter = WrapRosterReply(fiftyRoster);
            Assert(fiftyOuter[0] == 0xC2 && BinaryPrimitives.ReadUInt16BigEndian(fiftyOuter.AsSpan(1, 2)) == 571,
                "friend roster: EXDS E1 wrapper keeps the C2 total length in big-endian");
            await fakeEx.SendSegmentedAsync(fiftyOuter, cancellation.Token, 1, 1, 1, 1, 2, 41, 127)
                .ConfigureAwait(false);
            byte[] fiftyClientRoster = await ReadC2ClientFrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            byte[] expectedFifty = BuildExpectedClientRoster(9, fiftyEntries);
            Assert(fiftyClientRoster.Length == 557 && BinaryPrimitives.ReadUInt16BigEndian(fiftyClientRoster.AsSpan(1, 2)) == 557,
                "friend roster: 50-entry client response uses a valid 557B C2 big-endian length");
            Assert(fiftyClientRoster.AsSpan().SequenceEqual(expectedFifty),
                "friend roster: C2 .. D3 preserves all 50 exact name/state rows including 00/01/FE/FF");
            AssertFriendRosterProjection(host, clientIndex, expectedOnline: 0, expectedChannel: 0x12,
                context: "server channel 0x12");

            // Three complete, well-framed C2 envelopes with wrong identity or inconsistent count/length
            // are rejected without poisoning the next frame on this same upstream connection.
            byte[] wrongName = BuildRosterInner(clientIndex, "OTHER", 3, 0x12, fiftyEntries);
            byte[] wrongSlot = BuildRosterInner(checked((ushort)(clientIndex + 1)), "Hero", 3, 0x12, fiftyEntries);
            byte[] wrongCount = BuildRosterInner(clientIndex, "Hero", 3, 0x12,
                new List<(string Name, byte State)> { ("PEER00", 1) }, declaredCount: 2);
            await fakeEx.SendAsync(WrapRosterReply(wrongName), cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendAsync(WrapRosterReply(wrongSlot), cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendAsync(WrapRosterReply(wrongCount), cancellation.Token).ConfigureAwait(false);

            byte[] goodAfterRejected = BuildRosterInner(clientIndex, "Hero", 9, 0x12, fiftyEntries);
            await fakeEx.SendAsync(WrapRosterReply(goodAfterRejected), cancellation.Token).ConfigureAwait(false);
            byte[] goodAfterRejectedClient = await ReadC2ClientFrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(goodAfterRejectedClient.AsSpan().SequenceEqual(expectedFifty),
                "friend roster: a valid list still reaches the client after wrong name, slot, and count/length");
            Assert(host.FriendRepliesRejected == rejectedBefore + 3,
                "friend roster: wrong character, wrong session slot, and count/length mismatch are rejected");

            // A real client delete request (internal 0xC3 / wire 0x52) goes to EXDS as 0x65.
            byte[] deleteRequest = new byte[13];
            deleteRequest[0] = 0xC1;
            deleteRequest[1] = 13;
            deleteRequest[2] = FriendProtocol.CgFriendDelete;
            Encoding.ASCII.GetBytes("PEER00").CopyTo(deleteRequest, 3);
            await client.SendAsync(deleteRequest, cancellation.Token).ConfigureAwait(false);
            byte[] deleteTunnel = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
            Assert(deleteTunnel.Length == 27 && deleteTunnel[0] == 0xC1 && deleteTunnel[1] == 27
                && deleteTunnel[2] == 0xE1 && deleteTunnel[3] == 0x65
                && Encoding.ASCII.GetString(deleteTunnel, 17, 6) == "PEER00",
                "friend roster: delete of PEER00 reaches EXDS as E1/0x65 with the exact peer name");
            await fakeEx.SendAsync(BuildFriendResultEnvelope(0x65, clientIndex, 1, "Hero", "PEER00", 0xFF),
                cancellation.Token).ConfigureAwait(false);
            byte[] deleteResult = await ReadFrameAsync(client.Stream, 14, cancellation.Token).ConfigureAwait(false);
            Assert(deleteResult[2] == 0x81 && deleteResult[3] == 1,
                "friend roster: EXDS delete result is delivered before the refreshed list request");

            var afterDelete = fiftyEntries.Where(entry => entry.Name != "PEER00").ToList();
            Assert(afterDelete.Count == 49, "friend roster: fake EXDS removes one row before refreshed request");
            SeedFriendRosterProjection(host, clientIndex, online: 1, channel: 0x55, context: "refreshed list reset");
            await SendAndCheckRosterRequestAsync(client, fakeEx, clientIndex, cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendSegmentedAsync(
                WrapRosterReply(BuildRosterInner(clientIndex, "Hero", 8, 0xFF, afterDelete)),
                cancellation.Token, 1, 2, 1, 1, 19, 73).ConfigureAwait(false);
            byte[] refreshedClientRoster = await ReadC2ClientFrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(refreshedClientRoster.AsSpan().SequenceEqual(BuildExpectedClientRoster(8, afterDelete)),
                "friend roster: re-request after deletion returns 49 fresh rows without PEER00");
            AssertFriendRosterProjection(host, clientIndex, expectedOnline: 0, expectedChannel: -1,
                context: "refreshed FF server sentinel");
            Assert(host.FriendRepliesForwarded == forwardedBefore + 5,
                "friend roster: empty, 50-row, post-rejection, delete-result, and refreshed replies are forwarded");
        }

        cancellation.Cancel();
        await hostTask.ConfigureAwait(false);
        Console.WriteLine(
            "INTEGRATION-TEST PASSED: friend roster via fake EXDS TCP — empty and 50-entry BE C2 replies, " +
            "raw status-byte preservation, malformed identity/count rejection, delete-and-refresh, and segmented C2.");
    }

    /// <summary>
    /// Optional cross-service check: launches the caller-supplied EXDS build in a private
    /// temporary directory, keeps JS/DS fake, and verifies its CaptureOnly empty roster reaches
    /// the client as C2 .. D3. No deployment INI, status file, or log path is reused.
    /// </summary>
    internal static async Task RunProductionExDataRosterTestAsync(string exdsDll)
    {
        string sourceDll = Path.GetFullPath(exdsDll);
        if (!File.Exists(sourceDll) || !sourceDll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new FileNotFoundException("Pass the built EXDataServer .dll path to the roster cross-service test.", sourceDll);
        }

        string tempRoot = Path.GetFullPath(Path.GetTempPath());
        string testRoot = Path.GetFullPath(Path.Combine(tempRoot, "MuServer.FriendRoster.EXDS"));
        string tempRootPrefix = testRoot + Path.DirectorySeparatorChar;
        string isolatedDirectory = Path.GetFullPath(Path.Combine(
            testRoot, Guid.NewGuid().ToString("N")));
        if (!isolatedDirectory.StartsWith(tempRootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The isolated EXDS test directory escaped the system temp root.");
        }

        Directory.CreateDirectory(isolatedDirectory);
        Process? exdsProcess = null;
        Task<string>? stdoutTask = null;
        Task<string>? stderrTask = null;
        try
        {
            CopyExDataServerRuntimeFiles(sourceDll, isolatedDirectory);
            int exdsPort = ReservePort();
            string configPath = Path.Combine(isolatedDirectory, "friend-roster-test.ini");
            File.WriteAllText(configPath,
                "[EXDataServerInfo]\r\n" +
                $"EXDataServerPort = {exdsPort}\r\n" +
                "UseControlIP = 0\r\n" +
                "CaptureOnly = 1\r\n" +
                "AllowableIpListPath = friend-roster-no-allowlist.txt\r\n" +
                "DbPassword =\r\n");

            var startInfo = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")
                    ?? (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet",
                        StringComparison.OrdinalIgnoreCase) ? Environment.ProcessPath! : "dotnet"),
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = isolatedDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add(Path.Combine(isolatedDirectory, Path.GetFileName(sourceDll)));
            startInfo.ArgumentList.Add("--config");
            startInfo.ArgumentList.Add(configPath);
            exdsProcess = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (!exdsProcess.Start())
            {
                throw new InvalidOperationException("Failed to start the isolated EXDataServer process.");
            }

            stdoutTask = exdsProcess.StandardOutput.ReadToEndAsync();
            stderrTask = exdsProcess.StandardError.ReadToEndAsync();
            await WaitForIsolatedExDataServerAsync(
                exdsProcess, isolatedDirectory, exdsPort, stdoutTask, stderrTask,
                TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);

            string logDirectory = Path.Combine(isolatedDirectory, "gs-test-logs");
            Directory.CreateDirectory(logDirectory);
            using var log = new ServerLog(logDirectory);
            var joinListener = new TcpListener(IPAddress.Loopback, 0);
            joinListener.Start(backlog: 1);
            var dsListener = new TcpListener(IPAddress.Loopback, 0);
            dsListener.Start(backlog: 1);
            using var fakeJoin = new FakeAuthJoinServer(joinListener);
            using var fakeDs = new FakeDataServer(dsListener);
            _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
            _ = Task.Run(() => fakeDs.AcceptLoopAsync());

            int clientPort = ReservePort();
            var gsConfig = new GameServerConfig
            {
                ServerName = "RosterIntegrationGS",
                ServerCode = 20,
                ServerPort = clientPort,
                DataServerAddress = "127.0.0.1",
                DataServerPort = fakeDs.BoundPort,
                JoinServerAddress = "127.0.0.1",
                JoinServerPort = fakeJoin.BoundPort,
                EXDataServerAddress = "127.0.0.1",
                EXDataServerPort = exdsPort,
            };
            var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await using var host = new GameServerHost(gsConfig, options, log);
            Task hostTask = host.RunAsync(cancellation.Token);
            try
            {
                await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);
                await using var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false);
                await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
                byte[] joinRequest = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
                ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(joinRequest.AsSpan(4, 2));
                await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token)
                    .ConfigureAwait(false);
                await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token)
                    .ConfigureAwait(false);

                byte[] selectClient =
                [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
                await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
                byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
                await fakeDs.SendCharacterSelectAsync(selectRequest, cancellation.Token).ConfigureAwait(false);
                byte[] selectFirst = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
                Assert(selectFirst[0] == 0xC3, "production EXDS roster: character-select reply begins with C3");
                await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token)
                    .ConfigureAwait(false);
                await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

                await client.SendWireAsync(new byte[] { 0xC1, 0x04, 0x50, 0x00 }, cancellation.Token)
                    .ConfigureAwait(false);
                byte[] clientRoster = await ReadC2ClientFrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
                Assert(clientRoster.AsSpan().SequenceEqual(new byte[] { 0xC2, 0, 7, 0xD3, 0, 0x32, 0 }),
                    "production EXDS CaptureOnly empty table returns exact C2 00 07 D3 00 32 00");
                Assert(host.FriendRepliesForwarded == 1,
                    "production EXDS roster: GS accepted and forwarded the one actual EXDS list reply");

                cancellation.Cancel();
                await hostTask.ConfigureAwait(false);
            }
            finally
            {
                cancellation.Cancel();
                try
                {
                    await hostTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            Console.WriteLine(
                "INTEGRATION-TEST PASSED: isolated production EXDataServer CaptureOnly empty roster → GS → C2 D3 client frame.");
        }
        finally
        {
            bool childStopped = exdsProcess is null;
            if (exdsProcess is not null)
            {
                try
                {
                    if (!exdsProcess.HasExited)
                    {
                        exdsProcess.Kill(entireProcessTree: true);
                        await exdsProcess.WaitForExitAsync().ConfigureAwait(false);
                    }
                }
                catch (InvalidOperationException) when (exdsProcess.HasExited)
                {
                }
                finally
                {
                    childStopped = exdsProcess.HasExited;
                    exdsProcess.Dispose();
                }
            }

            if (!childStopped)
            {
                throw new InvalidOperationException(
                    "The isolated EXDataServer process did not exit; its temporary directory was retained for safety.");
            }

            try
            {
                Directory.Delete(isolatedDirectory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void CopyExDataServerRuntimeFiles(string sourceDll, string destinationDirectory)
    {
        string sourceDirectory = Path.GetDirectoryName(sourceDll)
            ?? throw new InvalidOperationException("EXDataServer DLL has no containing directory.");
        string assemblyBaseName = Path.GetFileNameWithoutExtension(sourceDll);
        string expectedDeps = assemblyBaseName + ".deps.json";
        string expectedRuntimeConfig = assemblyBaseName + ".runtimeconfig.json";
        bool foundDeps = false;
        bool foundRuntimeConfig = false;
        foreach (string sourceFile in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(sourceDirectory, sourceFile);
            string fileName = Path.GetFileName(sourceFile);
            string extension = Path.GetExtension(sourceFile);
            bool isManagedOrNativeLibrary = extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".so", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".dylib", StringComparison.OrdinalIgnoreCase);
            bool isDeps = string.Equals(fileName, expectedDeps, StringComparison.OrdinalIgnoreCase);
            bool isRuntimeConfig = string.Equals(fileName, expectedRuntimeConfig, StringComparison.OrdinalIgnoreCase);
            bool isMainAssembly = string.Equals(Path.GetFullPath(sourceFile), sourceDll, StringComparison.OrdinalIgnoreCase);
            if (!isManagedOrNativeLibrary && !isDeps && !isRuntimeConfig && !isMainAssembly)
            {
                continue;
            }

            string destination = Path.GetFullPath(Path.Combine(destinationDirectory, relativePath));
            string destinationRoot = Path.GetFullPath(destinationDirectory);
            string destinationRootPrefix = Path.EndsInDirectorySeparator(destinationRoot)
                ? destinationRoot
                : destinationRoot + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(destinationRootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("A runtime dependency path escaped the isolated EXDS directory.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(sourceFile, destination, overwrite: true);
            foundDeps |= isDeps;
            foundRuntimeConfig |= isRuntimeConfig;
        }

        if (!foundDeps || !foundRuntimeConfig || !File.Exists(Path.Combine(destinationDirectory, Path.GetFileName(sourceDll))))
        {
            throw new FileNotFoundException(
                $"EXDataServer output must include {expectedDeps}, {expectedRuntimeConfig}, and its main assembly.", sourceDll);
        }
    }

    private static async Task WaitForIsolatedExDataServerAsync(
        Process process,
        string isolatedDirectory,
        int expectedPort,
        Task<string> stdoutTask,
        Task<string> stderrTask,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        string statusPath = Path.Combine(isolatedDirectory, "runtime", "status.json");
        while (DateTime.UtcNow < deadline)
        {
            if (process.HasExited)
            {
                string stdout = await stdoutTask.ConfigureAwait(false);
                string stderr = await stderrTask.ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"Isolated EXDataServer exited with {process.ExitCode}. stdout={stdout}\nstderr={stderr}");
            }

            if (File.Exists(statusPath))
            {
                try
                {
                    using JsonDocument status = JsonDocument.Parse(await File.ReadAllTextAsync(statusPath, cancellationToken)
                        .ConfigureAwait(false));
                    JsonElement root = status.RootElement;
                    if (root.TryGetProperty("state", out JsonElement state)
                        && state.GetString() == "running"
                        && root.TryGetProperty("port", out JsonElement port)
                        && port.GetInt32() == expectedPort
                        && root.TryGetProperty("captureOnly", out JsonElement captureOnly)
                        && captureOnly.GetBoolean())
                    {
                        return;
                    }
                }
                catch (JsonException)
                {
                }
                catch (IOException)
                {
                }
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        string tailOut = process.HasExited ? await stdoutTask.ConfigureAwait(false) : "(still running)";
        string tailErr = process.HasExited ? await stderrTask.ConfigureAwait(false) : "(still running)";
        throw new TimeoutException(
            $"Isolated EXDataServer did not publish running status on port {expectedPort}. stdout={tailOut}\nstderr={tailErr}");
    }

    private static async Task SendAndCheckRosterRequestAsync(
        FakeClient client,
        FakeExDataServerCapture fakeEx,
        ushort expectedSlot,
        CancellationToken cancellationToken)
    {
        // Actual client wire code 0x50 is normalized by GS to inner code 0xC0.
        await client.SendWireAsync(new byte[] { 0xC1, 0x04, 0x50, 0x00 }, cancellationToken).ConfigureAwait(false);
        byte[] tunnel = await WaitFriendTunnelFrameAsync(fakeEx, cancellationToken).ConfigureAwait(false);
        Assert(tunnel.Length == 19 && tunnel[0] == 0xC1 && tunnel[1] == 19
            && tunnel[2] == FriendProtocol.ExChannelCode && tunnel[3] == 0x60,
            "friend roster: real wire 0x50 request reaches EXDS as C1 13 E1 60");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(tunnel.AsSpan(5, 2)) == expectedSlot
            && Encoding.ASCII.GetString(tunnel, 7, 4) == "Hero",
            "friend roster: request tunnel carries the selected session and Hero identity");
    }

    private static byte[] BuildRosterInner(
        ushort slot,
        string selfName,
        byte mailTotal,
        byte server,
        IReadOnlyList<(string Name, byte State)> entries,
        byte? declaredCount = null)
    {
        byte[] inner = new byte[20 + 11 * entries.Count];
        inner[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(1, 2), checked((ushort)inner.Length));
        inner[3] = 0x60;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        FriendProtocol.WriteName(inner.AsSpan(6, FriendProtocol.NameLength), selfName);
        inner[16] = declaredCount ?? checked((byte)entries.Count);
        inner[17] = mailTotal;
        inner[18] = server;
        inner[19] = 0xA5;
        for (int i = 0; i < entries.Count; i++)
        {
            int offset = 20 + 11 * i;
            FriendProtocol.WriteName(inner.AsSpan(offset, FriendProtocol.NameLength), entries[i].Name);
            inner[offset + 10] = entries[i].State;
        }

        return inner;
    }

    private static byte[] WrapRosterReply(ReadOnlySpan<byte> inner)
    {
        byte[] outer = new byte[inner.Length + 1];
        outer[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(1, 2), checked((ushort)outer.Length));
        outer[3] = FriendProtocol.ExChannelCode;
        outer[4] = inner[3];
        inner[4..].CopyTo(outer.AsSpan(5));
        return outer;
    }

    private static byte[] BuildExpectedClientRoster(
        byte mailTotal,
        IReadOnlyList<(string Name, byte State)> entries)
    {
        byte[] frame = new byte[7 + 11 * entries.Count];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), checked((ushort)frame.Length));
        frame[3] = 0xD3;
        frame[4] = mailTotal;
        frame[5] = 0x32;
        frame[6] = checked((byte)entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            int offset = 7 + 11 * i;
            FriendProtocol.WriteName(frame.AsSpan(offset, FriendProtocol.NameLength), entries[i].Name);
            frame[offset + 10] = entries[i].State;
        }

        return frame;
    }

    private static async Task<byte[]> ReadC2ClientFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] header = await ReadExactAsync(stream, 3, cancellationToken).ConfigureAwait(false);
        Assert(header[0] == 0xC2, $"friend roster: expected C2 client frame (got {Convert.ToHexString(header)})");
        int length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1, 2));
        Assert(length >= 3, $"friend roster: invalid C2 frame length {length}");
        byte[] frame = new byte[length];
        header.CopyTo(frame, 0);
        byte[] rest = await ReadExactAsync(stream, length - 3, cancellationToken).ConfigureAwait(false);
        rest.CopyTo(frame, 3);
        return frame;
    }

    private static void AssertFriendRosterProjection(
        GameServerHost host,
        ushort slot,
        byte expectedOnline,
        int expectedChannel,
        string context)
    {
        GameObject? user = host.Lua.GetUser(slot);
        Assert(user is not null, $"friend roster: GetUser({slot}) exposes the in-game character ({context})");
        Assert(user!.TryGet("m_FriendServerOnline", out object? online)
            && Convert.ToByte(online) == expectedOnline,
            $"friend roster: m_FriendServerOnline={expectedOnline} after roster reply ({context})");
        Assert(user!.TryGet("m_nServerChannel", out object? channel)
            && Convert.ToInt32(channel) == expectedChannel,
            $"friend roster: m_nServerChannel={expectedChannel} after roster reply ({context})");
    }

    private static void SeedFriendRosterProjection(
        GameServerHost host,
        ushort slot,
        byte online,
        int channel,
        string context)
    {
        GameObject? user = host.Lua.GetUser(slot);
        Assert(user is not null, $"friend roster: GetUser({slot}) exists before reply ({context})");
        Assert(user!.TrySet("m_FriendServerOnline", online),
            $"friend roster: seed m_FriendServerOnline before reply ({context})");
        Assert(user!.TrySet("m_nServerChannel", channel),
            $"friend roster: seed m_nServerChannel before reply ({context})");
    }
}
