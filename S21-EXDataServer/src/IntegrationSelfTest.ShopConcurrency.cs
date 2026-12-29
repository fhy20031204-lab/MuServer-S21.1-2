using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.EXDataServer;

/// <summary>
/// EX29-01 regression: the per-shop serial boundary of the 0x7C family.
///
/// The defect (docs/EXDataServer_现状总账_2026-10-25.md §二, EX29-01): every inbound connection
/// runs its own async processing task (EXDataServerHost.HandleConnectionAsync), and
/// HandleShopSettleAsync tested the shared ShopNode.SlotInUse / block display slot, then awaited
/// three persistence statements and reset the same 800-byte block - with no exclusion and no
/// atomic claim. Two GS connections could therefore pass the occupancy test while the first one
/// was parked in SQL: duplicate PentagramJewel rows, duplicate WingCoreItem updates, duplicate
/// GremoryCase deliveries, duplicate 0x50 pushes, two 864-byte success answers and two resets of
/// the same block.
///
/// The bench drives that scenario over real sockets with a controlled repository barrier, so the
/// window is deterministic: settlement #1 parks inside persistence on connection A, connections B
/// and C then send their own 0x7C/05 for the same owner/slot and a 0x7C/04 reservation for that
/// same block, and the barrier is released only afterwards. One handler instance per connection
/// means those three requests must come from three sockets - which is exactly how two different
/// GameServers reach the same EXDataServer.
/// </summary>
internal static partial class IntegrationSelfTest
{
    /// <summary>Runs the EX29-01 race, failure-recovery and withdraw/rebuild-recovery vectors.</summary>
    public static async Task RunShopSettlementConcurrencyAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken ct = cancellation.Token;
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.ShopConcurrency", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var repository = new TestRepository();
        // EX30-02: the reserve-time wallet debit needs real CashShopData rows for buyer and seller.
        repository.SeedWallet("buyer", 5000, 4000, 3000);
        repository.SeedWallet("acct01", 5000, 4000, 3000);
        await using var host = new EXDataServerHost(new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false }, log, repository);
        Task running = host.RunAsync(ct);
        try
        {
            // Accept order fixes the connection slots: A = 0 (owner's GS), B = 1 (the settlement's
            // answer target), C = 2 (the second GS that races the same shop).
            using var firstClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            using var secondClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            using var thirdClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await firstClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
            NetworkStream first = firstClient.GetStream();
            await first.WriteAsync(BuildRegistration(1, 55901, "Shop-Owner-GS", 23), ct);
            await ReadFrameAsync(first, ct);
            await secondClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
            NetworkStream second = secondClient.GetStream();
            await second.WriteAsync(BuildRegistration(2, 55902, "Shop-Buyer-GS", 30), ct);
            await ReadFrameAsync(second, ct);
            await thirdClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
            NetworkStream third = thirdClient.GetStream();
            await third.WriteAsync(BuildRegistration(3, 55903, "Shop-Other-GS", 31), ct);
            await ReadFrameAsync(third, ct);

            ShopCache shops = State<ShopCache>(host, "_shopCache");
            ShopGateTable gates = State<ShopGateTable>(host, "_shopGates");
            State<NameCache>(host, "_nameCache").Upsert(new NameCacheEntry("Owner", "acct01", 77, 101, 23, 0));
            ShopNode shop = shops.GetOrAdd("Owner", "acct01", 0);
            shop.ShopName = "Concurrency";
            shop.SellType = 1;
            shop.PayType = 1;
            shop.Status = 1;

            // Vector 1 - the defect itself: two GS connections settle the same owner/slot while the
            // first one is parked in SQL.
            await ProbeConcurrentSettlementAsync(
                repository, shop, gates, first, second, third, "EX29-01 concurrent settlement", ct);
            Assert(repository.JewelWrites == 1 && repository.GremoryCaseCalls == 1,
                "EX29-01 the racing pair persists the sold item exactly once (PentagramJewel 1, GremoryCase 1)");

            // Vector 2 - failure recovery: a persistence statement throws inside the boundary, the
            // lock must be released so the next request settles normally.
            ReserveSettleSlot(shop);
            repository.ThrowOnPentagramWrite = true;
            await first.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", 1, 2), ct);
            await AssertQuietAsync(secondClient.Client,
                "EX29-01 a failed persistence statement aborts the settlement without an answer", ct);
            Assert(await WaitUntilAsync(() => !gates.Contains("Owner"), ct),
                "EX29-01 the shop boundary is released after a failed settlement (no leaked gate)");
            repository.ThrowOnPentagramWrite = false;
            int gremoryAfterFailure = repository.GremoryCaseCalls;
            await first.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", 1, 2), ct);
            byte[] retryPush = await ReadFrameAsync(second, ct);
            byte[] retryAnswer = await ReadFrameAsync(second, ct);
            Assert(retryPush.Length == 72 && retryAnswer.Length == 864 &&
                   retryAnswer[4] == 0x06 && retryAnswer[40] == 0,
                "EX29-01 the settlement after a failed one completes with one delivery and the 864-byte success");
            Assert(repository.GremoryCaseCalls == gremoryAfterFailure + 1,
                "EX29-01 the request after a failed settlement still delivers exactly one GremoryCase item");

            // Vector 3 - withdraw retires the gate; a shop rebuilt under the same name serializes again.
            var persisted = Enumerable.Repeat((byte)0xFF, ShopNode.DbItemsSize).ToArray();
            BinaryPrimitives.WriteUInt32LittleEndian(persisted.AsSpan(0, 4), 0);
            PutItem(persisted, 0, 11);
            repository.SeedShopRow("acct01", "Owner", persisted);
            shop.Status = 0;
            byte[] delete = ShopC2(48, 0x01);
            ExProtocol.WriteFixedString(delete.AsSpan(5, 11), "acct01");
            ExProtocol.WriteFixedString(delete.AsSpan(24, 12), "Owner");
            BinaryPrimitives.WriteUInt32LittleEndian(delete.AsSpan(40, 4), 0);
            await first.WriteAsync(delete, ct);
            byte[] deleteAnswer = await ReadFrameAsync(first, ct);
            Assert(deleteAnswer.Length == 48 && deleteAnswer[44] == ShopVerdicts.Deleted,
                "EX29-01 the withdraw branch still answers its native verdict");
            Assert(await WaitUntilAsync(() => !gates.Contains("Owner"), ct),
                "EX29-01 a successful withdraw retires the shop's gate instead of leaking it");

            await first.WriteAsync(BuildShopProfile("acct01", "Owner", "Rebuilt", 1, 2), ct);
            byte[] rebuildAnswer = await ReadFrameAsync(first, ct);
            byte[] rebuiltShelfFirst = await ReadFrameAsync(first, ct);
            byte[] rebuiltShelfSecond = await ReadFrameAsync(second, ct);
            byte[] rebuiltShelfThird = await ReadFrameAsync(third, ct);
            Assert(rebuildAnswer.Length == 40 && rebuildAnswer[38] == 32 &&
                   rebuiltShelfFirst.Length >= 68 && rebuiltShelfSecond.Length >= 68 && rebuiltShelfThird.Length >= 68,
                "EX29-01 the rebuilt shop answers branch 1 and broadcasts its shelf to every server");
            await ProbeConcurrentSettlementAsync(
                repository, shop, gates, first, second, third, "EX29-01 rebuilt shop settlement", ct);

            cancellation.Cancel();
            await running.ConfigureAwait(false);
            Console.WriteLine(
                "SHOP CONCURRENCY REGRESSION PASSED: one settlement per shop/slot under a three-socket race, " +
                "single item delivery, single reset, failure recovery, withdraw and rebuild recovery.");
        }
        finally
        {
            cancellation.Cancel();
            await running.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// One EX29-01 race: settlement #1 on <paramref name="firstStream"/> parks inside persistence,
    /// then a 0x7C/04 reservation request and a second 0x7C/05 for the same owner/slot arrive on the
    /// two other sockets, and only then the barrier is released. Every artefact the native produces
    /// exactly once is asserted once; the second settlement must be refused without touching the item
    /// tables, and the reservation request must observe the already reset block.
    /// </summary>
    private static async Task ProbeConcurrentSettlementAsync(
        TestRepository repository,
        ShopNode shop,
        ShopGateTable gates,
        NetworkStream firstStream,
        NetworkStream answerStream,
        NetworkStream thirdStream,
        string stage,
        CancellationToken cancellationToken)
    {
        ReserveSettleSlot(shop);
        long resetsBefore = EXDataServerHost.ResetShopBlockCalls;
        int jewelsBefore = repository.JewelWrites;
        int gremoryBefore = repository.GremoryCaseCalls;

        var parked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        repository.SettlePersistenceBarrier = async () =>
        {
            parked.TrySetResult();
            await release.Task.ConfigureAwait(false);
        };

        byte[] settle = BuildShopSettle("buyer", "BuyerChar", "acct01", shop.Name, targetSlot: 1, shopSlot: 2);
        await firstStream.WriteAsync(settle, cancellationToken);
        Assert(await CompletesWithinAsync(parked.Task, cancellationToken),
            $"{stage}: the first settlement reaches its persistence await");
        Assert(gates.RentalsFor(shop.Name) == 1,
            $"{stage}: the shop's gate is held by exactly the parked settlement");

        byte[] buy = ShopC2(96, 0x04);
        ExProtocol.WriteFixedString(buy.AsSpan(5, 11), "acct02");
        ExProtocol.WriteFixedString(buy.AsSpan(48, 12), shop.Name);
        BinaryPrimitives.WriteInt32LittleEndian(buy.AsSpan(60, 4), 2);
        await thirdStream.WriteAsync(buy, cancellationToken);
        await answerStream.WriteAsync(settle, cancellationToken);
        Assert(await WaitUntilAsync(() => gates.RentalsFor(shop.Name) == 3, cancellationToken),
            $"{stage}: the second settlement and the reservation request queue on the same per-shop gate");
        await AssertQuietAsync(answerStream.Socket,
            $"{stage}: the settlement answer stream stays silent while the first settlement is parked in SQL", cancellationToken);
        await AssertQuietAsync(thirdStream.Socket,
            $"{stage}: the reservation request cannot overtake the parked settlement", cancellationToken);

        release.TrySetResult();

        var answers = new List<byte[]>(3);
        for (int index = 0; index < 3; index++)
        {
            answers.Add(await ReadFrameAsync(answerStream, cancellationToken));
        }

        byte[] buyReject = await ReadFrameAsync(thirdStream, cancellationToken);
        int deliveries = answers.Count(static frame => frame.Length == 72 && frame[4] == 0x50);
        int successes = answers.Count(static frame => frame.Length == 864 && frame[40] == 0);
        int refusals = answers.Count(static frame => frame.Length == 864 && frame[40] == ShopVerdicts.BuyFailed);

        Assert(deliveries == 1 && successes == 1 && refusals == 1,
            $"{stage}: exactly one delivery, one success answer and one refused settlement (got {deliveries}/{successes}/{refusals})");
        Assert(buyReject.Length == 32 && buyReject[4] == 0x04 && buyReject[28] == ShopVerdicts.SlotOutOfRange,
            $"{stage}: the reservation request runs after the reset (verdict 3), not concurrently with it (verdict 4)");
        Assert(repository.JewelWrites == jewelsBefore + 1 && repository.GremoryCaseCalls == gremoryBefore + 1,
            $"{stage}: the sold item is persisted once (PentagramJewel 1, GremoryCase 1)");
        Assert(EXDataServerHost.ResetShopBlockCalls == resetsBefore + 1,
            $"{stage}: the reset helper runs exactly once for the shop/slot");
        Assert(shop.SlotInUse[5],
            $"{stage}: the native reservation bit survives the settlement (the reset never clears it)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(shop.Blocks[2].AsSpan(0, 4)) == ShopNode.EmptyDisplaySlot &&
               shop.Blocks[2].AsSpan(4, 125).IndexOfAnyExcept((byte)0xFF) < 0 &&
               shop.Blocks[2][144] == 0xFF && shop.Blocks[2][149] == 0x01,
            $"{stage}: the block ends in the native empty image, so it was reset after the answer was built");
        Assert(await WaitUntilAsync(() => !gates.Contains(shop.Name), cancellationToken),
            $"{stage}: the gate is dropped once its queue drains");
    }

    /// <summary>
    /// Puts block index 2 back into the state 0x7C/04 leaves behind: display slot 5 reserved in the
    /// SlotInUse bitmap plus one group-25 item with a single pentagram record, so one settlement owns
    /// exactly one jewel write, one GremoryCase delivery and one 0x50 push.
    /// </summary>
    private static void ReserveSettleSlot(ShopNode shop)
    {
        byte[] block = shop.Blocks[2];
        ShopNode.CreateEmptyBlock().CopyTo(block, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0, 4), 5);
        block.AsSpan(144, 450).Fill(0xFF);
        block.AsSpan(144, 18).Clear();
        block[145] = 1;
        PutItem(block, 0, 6344);
        shop.SlotInUse[5] = true;
    }

    private static async Task<bool> CompletesWithinAsync(Task task, CancellationToken cancellationToken)
    {
        Task delay = Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
        Task finished = await Task.WhenAny(task, delay).ConfigureAwait(false);
        return ReferenceEquals(finished, task);
    }
}
