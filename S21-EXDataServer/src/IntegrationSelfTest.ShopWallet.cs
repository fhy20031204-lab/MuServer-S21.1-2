using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.EXDataServer;

/// <summary>
/// EX30-01/EX30-02 bench: the wallet authority moves (reserve-time debit, settle-time seller
/// credit, refunds on every failure path, sweep and startup recovery) driven through real
/// client TCP sockets and the host dispatcher, with the in-memory wallet model of the bench
/// repository standing in for CashShopData.
/// </summary>
internal static partial class IntegrationSelfTest
{
    public static async Task RunShopWalletAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken ct = cancellation.Token;
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.ShopWallet", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(logDirectory);
        var repository = new TestRepository();
        repository.SeedWallet("buyer", 100, 60, 40);
        repository.SeedWallet("acct01", 5, 7, 9);
        await using var host = new EXDataServerHost(
            new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false, PersonalShopCommissionRate = 0 },
            log, repository);
        Task running = host.RunAsync(ct);
        try
        {
            using var ownerClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            using var buyerClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await ownerClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
            await buyerClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
            NetworkStream ownerStream = ownerClient.GetStream();
            NetworkStream buyerStream = buyerClient.GetStream();
            await ownerStream.WriteAsync(BuildRegistration(1, 55901, "Shop-Owner", 23), ct);
            await ReadFrameAsync(ownerStream, ct);
            await buyerStream.WriteAsync(BuildRegistration(2, 55902, "Shop-Buyer", 30), ct);
            await ReadFrameAsync(buyerStream, ct);

            ShopCache shops = State<ShopCache>(host, "_shopCache");
            State<NameCache>(host, "_nameCache").Upsert(new NameCacheEntry("Owner", "acct01", 77, 101, 23, 0));
            ShopNode shop = shops.GetOrAdd("Owner", "acct01", 0);
            shop.Status = 1;
            shop.PayType = 2; // WCoinP

            // ---- 1. Reserve-time debit: the WCoinP wallet is charged at 0x7C/04, before the
            //         purchase order is forwarded, exactly where the native funds check sits. ----
            ArmShelf(shop, price: 50);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            byte[] purchaseOrder = await ReadFrameAsync(ownerStream, ct);
            Assert(purchaseOrder.Length == 120 && purchaseOrder[4] == 0x05,
                "EX30-02 wallet: funded cash purchase forwards the 120-byte purchase order");
            Assert(shop.SlotInUse[5], "EX30-02 wallet: display slot reserved after the debit");
            Assert(repository.Wallets["buyer"].WCoinP == 10 && repository.Wallets["acct01"].WCoinP == 7,
                "EX30-02 wallet: buyer WCoinP debited at reserve time, seller not yet credited");
            Assert(repository.WalletLedger.Count(e => e.Kind == "Reserve") == 1,
                "EX30-02 wallet: the debit is journalled as exactly one Reserve row");
            string reserveKey = repository.WalletLedger.Last(e => e.Kind == "Reserve").ReserveKey;

            // ---- 2. Settlement credit: the seller's net is credited inside the settle gate;
            //         buyer is not touched again. ----
            await ownerStream.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", 1, 2), ct);
            byte[] settlement = await ReadFrameAsync(buyerStream, ct);
            Assert(settlement.Length == 864 && settlement[40] == 0,
                "EX30-02 wallet: successful settlement answers 864 bytes with verdict 0");
            Assert(repository.Wallets["buyer"].WCoinP == 10 && repository.Wallets["acct01"].WCoinP == 57,
                "EX30-02 wallet: seller credited the zero-commission net exactly once, buyer untouched");
            Assert(repository.WalletLedger.Count(e => e.ReserveKey == reserveKey && e.Kind == "Settle") == 1,
                "EX30-02 wallet: settlement closes the reserve with one Settle row");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(shop.Blocks[2].AsSpan(0, 4)) >= 20,
                "EX30-02 wallet: the sold block is reset after the settlement");

            // ---- 3. Insufficient funds: the conditional debit refuses and no order is forwarded. ----
            ArmShelf(shop, price: 61);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            byte[] insufficient = await ReadFrameAsync(buyerStream, ct);
            Assert(insufficient.Length == 32 && insufficient[28] == ShopVerdicts.WCoinPInsufficient,
                "EX30-02 wallet: insufficient balance returns the native WCoinP verdict");
            Assert(repository.Wallets["buyer"].WCoinP == 10
                && repository.Wallets["acct01"].WCoinP == 57
                && repository.WalletLedger.Count(e => e.Kind == "Reserve") == 1,
                "EX30-02 wallet: refused debit touches no wallet and writes no Reserve row");
            await AssertQuietAsync(ownerClient.Client, "EX30-02 wallet: unfunded buy forwards no purchase order", ct);

            // ---- 4. Overflow: funds + price past int.MaxValue returns the native overflow
            //         verdict before any wallet statement. ----
            ArmShelf(shop, price: 0x7FFFFFFF);
            repository.SeedWallet("buyer", 2_000_000_000, 0, 0);
            shop.PayType = 1; // WCoinC
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            byte[] overflow = await ReadFrameAsync(buyerStream, ct);
            Assert(overflow.Length == 32 && overflow[28] == ShopVerdicts.WCoinOverflow,
                "EX30-02 wallet: int.MaxValue overflow keeps the native WCoinC overflow verdict");
            Assert(repository.Wallets["buyer"].WCoinC == 2_000_000_000,
                "EX30-02 wallet: overflow check debits nothing");

            // ---- 5. Seller rejection refund: the debit from a funded 0x7C/04 comes back when
            //         the owner's GS answers the settlement with a switch failure. ----
            repository.SeedWallet("buyer", 1000, 0, 0); // back under the overflow ceiling
            shop.SlotInUse[5] = false; // scenario 1's successful settle keeps the native reservation bit
            ArmShelf(shop, price: 50);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            _ = await ReadFrameAsync(ownerStream, ct);
            Assert(repository.Wallets["buyer"].WCoinC == 950,
                "EX30-02 wallet: funded purchase debits WCoinC at reserve time");
            byte[] reject = ShopC2(96, 0x05);
            ExProtocol.WriteFixedString(reject.AsSpan(5, 11), "buyer");
            ExProtocol.WriteFixedString(reject.AsSpan(16, 11), "BuyerChar");
            ExProtocol.WriteFixedString(reject.AsSpan(67, 11), "Owner");
            reject[32] = 5;
            BinaryPrimitives.WriteInt32LittleEndian(reject.AsSpan(84, 4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(reject.AsSpan(88, 4), 2);
            await ownerStream.WriteAsync(reject, ct);
            byte[] echo = await ReadFrameAsync(buyerStream, ct);
            Assert(echo.Length == 864 && echo[40] == 5,
                "EX30-02 wallet: switch failure echoes the switch verdict like the native");
            Assert(repository.Wallets["buyer"].WCoinC == 1000,
                "EX30-02 wallet: a rejected purchase is refunded in full");
            Assert(repository.WalletLedger.Count(e => e.Kind == "Refund"
                    && e.Reason.Contains("switch=5", StringComparison.Ordinal)) == 1,
                "EX30-02 wallet: the refund is journalled with the seller rejection reason");
            Assert(!shop.SlotInUse[5], "EX30-02 wallet: refund frees the display slot reservation");

            // ---- 6. Sweep: a reservation that never settles is refunded when it expires and
            //         the slot becomes purchasable again. ----
            ArmShelf(shop, price: 20);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            _ = await ReadFrameAsync(ownerStream, ct);
            Assert(repository.Wallets["buyer"].WCoinC == 980,
                "EX30-02 wallet: sweep scenario purchase debited at reserve time");
            int refunded = await host.SweepExpiredShopWalletReservesAsync(
                DateTimeOffset.UtcNow + EXDataServerHost.ShopWalletReservationTimeout * 2, ct);
            Assert(refunded == 1 && repository.Wallets["buyer"].WCoinC == 1000 && !shop.SlotInUse[5],
                "EX30-02 wallet: the sweep refunds the timed-out reservation and frees the slot");

            // ---- 7. Startup recovery: an open Reserve row from a dead process is refunded
            //         before the listener accepts traffic. ----
            repository.StartupOpenReserves =
            [
                new ShopWalletReserve("Rstartup0001", "buyer", "acct01", "Owner", 3, 1, 300, 300),
            ];
            repository.SeedWallet("buyer", 0, 0, 0);
            using var recoveryCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using var recoveryHost = new EXDataServerHost(
                new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false }, log, repository);
            Task recoveryTask = recoveryHost.RunAsync(recoveryCts.Token);
            bool recovered = false;
            for (int i = 0; i < 100 && !recovered; i++)
            {
                await Task.Delay(50, ct);
                recovered = repository.Wallets["buyer"].WCoinC == 300
                    && repository.WalletLedger.Any(e => e.ReserveKey == "Rstartup0001" && e.Kind == "Refund");
            }

            Assert(recovered,
                "EX30-01 wallet: startup recovery refunds the open reserve and journalls the Refund row");
            Assert(recoveryHost.BoundPort > 0, "EX30-01 wallet: recovery host bound before refund");
            await recoveryCts.CancelAsync();
            try { await recoveryTask; } catch (OperationCanceledException) { }
        }
        finally
        {
            await cancellation.CancelAsync();
            try { await running; } catch (OperationCanceledException) { }
        }

        Console.WriteLine("[EXDataServerShopWalletIntegrationSelfTest] PASS — reserve debit, settle credit, refuse, overflow, refund, sweep, startup recovery");
    }

    /// <summary>
    /// EX30-01/EX30-02 closure bench: nonzero-commission net credit, refund/settle movement
    /// failure compensation (no Refund/Settle row without its funds movement, sweep retries),
    /// the Deliver marker versus startup recovery, the adopt-failure audit row, and the
    /// sweep/settle serialization on the per-shop gate.
    /// </summary>
    public static async Task RunShopWalletCompensationAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        CancellationToken ct = cancellation.Token;
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.ShopWalletComp", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(logDirectory);
        var repository = new TestRepository();
        repository.SeedWallet("buyer", 1000, 0, 0);
        repository.SeedWallet("acct01", 5, 7, 9);
        await using var host = new EXDataServerHost(
            new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false, PersonalShopCommissionRate = 10 },
            log, repository);

        // Native operand order (sub_14027C0E0:181-183): (float)(100-rate) * (float)price first,
        // then / 100.0f and truncate. The old 64-bit-first shape is off by one at 2^24+1 and by
        // sixteen at 123456789/10%. These two vectors pin the float order, not just the percent.
        Assert(EXDataServerHost.CalculateShopNetWallet(16_777_217, 1) == 16_609_444,
            "EX30-02 commission: net follows the native float operand order at 2^24+1 (16609444)");
        Assert(EXDataServerHost.CalculateShopNetWallet(123_456_789, 10) == 111_111_120,
            "EX30-02 commission: large-price net follows the native float operand order (111111120)");
        Task running = host.RunAsync(ct);
        try
        {
            using var ownerClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            using var buyerClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await ownerClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
            await buyerClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
            NetworkStream ownerStream = ownerClient.GetStream();
            NetworkStream buyerStream = buyerClient.GetStream();
            await ownerStream.WriteAsync(BuildRegistration(1, 55901, "Shop-Owner", 23), ct);
            await ReadFrameAsync(ownerStream, ct);
            await buyerStream.WriteAsync(BuildRegistration(2, 55902, "Shop-Buyer", 30), ct);
            await ReadFrameAsync(buyerStream, ct);

            ShopCache shops = State<ShopCache>(host, "_shopCache");
            State<NameCache>(host, "_nameCache").Upsert(new NameCacheEntry("Owner", "acct01", 77, 101, 23, 0));
            ShopNode shop = shops.GetOrAdd("Owner", "acct01", 0);
            shop.Status = 1;
            shop.PayType = 1; // WCoinC

            // ---- 1. EX30-02: a 10% commission pays the seller the NET (90 of 100) while the
            //         buyer pays the gross, and the Settle row journals both. ----
            ArmShelf(shop, price: 100);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            _ = await ReadFrameAsync(ownerStream, ct);
            Assert(repository.Wallets["buyer"].WCoinC == 900,
                "EX30-02 commission: the buyer is debited the gross at reserve time");
            string reserveKey = repository.WalletLedger.Last(e => e.Kind == "Reserve").ReserveKey;
            await ownerStream.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", 1, 2), ct);
            byte[] settlement = await ReadFrameAsync(buyerStream, ct);
            Assert(settlement.Length == 864 && settlement[40] == 0,
                "EX30-02 commission: the settlement answers the native success frame");
            Assert(repository.Wallets["buyer"].WCoinC == 900 && repository.Wallets["acct01"].WCoinC == 95,
                "EX30-02 commission: the seller is credited the 90 net exactly once, the buyer is not touched again");
            ShopWalletLedgerEntry settleRow = repository.WalletLedger.Last(e => e.ReserveKey == reserveKey && e.Kind == "Settle");
            Assert(settleRow.GrossPrice == 100 && settleRow.NetPrice == 90,
                "EX30-02 commission: the Settle row journals gross 100 and net 90");
            Assert(repository.WalletLedger.Count(e => e.ReserveKey == reserveKey) == 3,
                "EX30-01 atomicity: a completed purchase journals exactly Reserve + Deliver + Settle");

            // ---- 2. Refund movement failure: no Refund row without the credit-back, the slot
            //         stays reserved, and the sweep retries until the movement commits. ----
            shop.SlotInUse[5] = false; // vector 1's settle keeps the native reservation bit
            repository.FailWalletRefund = true;
            ArmShelf(shop, price: 30);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            _ = await ReadFrameAsync(ownerStream, ct);
            Assert(repository.Wallets["buyer"].WCoinC == 870,
                "EX30-01 compensation: the vector 2 purchase debits the buyer");
            string refundKey = repository.WalletLedger.Last(e => e.Kind == "Reserve").ReserveKey;
            byte[] reject = ShopC2(96, 0x05);
            ExProtocol.WriteFixedString(reject.AsSpan(5, 11), "buyer");
            ExProtocol.WriteFixedString(reject.AsSpan(16, 11), "BuyerChar");
            ExProtocol.WriteFixedString(reject.AsSpan(67, 11), "Owner");
            reject[32] = 5;
            BinaryPrimitives.WriteInt32LittleEndian(reject.AsSpan(84, 4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(reject.AsSpan(88, 4), 2);
            await ownerStream.WriteAsync(reject, ct);
            byte[] echo = await ReadFrameAsync(buyerStream, ct);
            Assert(echo.Length == 864 && echo[40] == 5,
                "EX30-01 compensation: the switch failure echoes the native verdict unchanged");
            Assert(repository.Wallets["buyer"].WCoinC == 870 && shop.SlotInUse[5],
                "EX30-01 compensation: a failed refund keeps the money held and the slot reserved");
            Assert(repository.WalletLedger.Count(e => e.ReserveKey == refundKey && e.Kind == "Refund") == 0,
                "EX30-01 atomicity: no Refund row exists without its credit movement");
            repository.FailWalletRefund = false;
            int resolved = await host.SweepExpiredShopWalletReservesAsync(
                DateTimeOffset.UtcNow + EXDataServerHost.ShopWalletReservationTimeout * 2, ct);
            Assert(resolved == 1 && repository.Wallets["buyer"].WCoinC == 900 && !shop.SlotInUse[5],
                "EX30-01 compensation: the sweep retry completes the refund and frees the slot");
            Assert(repository.WalletLedger.Count(e => e.ReserveKey == refundKey && e.Kind == "Refund") == 1,
                "EX30-01 atomicity: the retried refund journals exactly one Refund row");

            // ---- 3. Settle movement failure: the goods delivery is marked (Deliver), the seller
            //         is NOT credited, no Settle row exists, and the sweep retries the credit. ----
            shop.SlotInUse[5] = false;
            repository.FailWalletSettle = true;
            ArmShelf(shop, price: 20);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            _ = await ReadFrameAsync(ownerStream, ct);
            Assert(repository.Wallets["buyer"].WCoinC == 880,
                "EX30-01 compensation: the vector 3 purchase debits the buyer");
            string settleKey = repository.WalletLedger.Last(e => e.Kind == "Reserve").ReserveKey;
            await ownerStream.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", 1, 2), ct);
            byte[] settleAnswer = await ReadFrameAsync(buyerStream, ct);
            Assert(settleAnswer.Length == 864 && settleAnswer[40] == 0,
                "EX30-01 compensation: the settlement still answers the native success frame");
            Assert(repository.Wallets["acct01"].WCoinC == 95 && repository.Wallets["buyer"].WCoinC == 880,
                "EX30-01 compensation: the failed settle credited nobody");
            Assert(repository.WalletLedger.Count(e => e.ReserveKey == settleKey && e.Kind == "Settle") == 0,
                "EX30-01 atomicity: no Settle row exists without its seller credit");
            Assert(repository.WalletLedger.Any(e => e.ReserveKey == settleKey && e.Kind == "Deliver"),
                "EX30-01 compensation: the delivery is marked so startup recovery never refunds the buyer");
            repository.FailWalletSettle = false;
            resolved = await host.SweepExpiredShopWalletReservesAsync(DateTimeOffset.UtcNow, ct);
            Assert(resolved == 1 && repository.Wallets["acct01"].WCoinC == 113 && repository.Wallets["buyer"].WCoinC == 880,
                "EX30-01 compensation: the sweep retry credits the seller's 18 net and leaves the buyer alone");
            Assert(repository.WalletLedger.Count(e => e.ReserveKey == settleKey && e.Kind == "Refund") == 0,
                "EX30-01 compensation: a settle-pending reserve is retried, never refunded");

            // ---- 4. Adopt failure: a settle whose re-debit fails leaves the Deliver audit row
            //         instead of a silent unbilled delivery; the native success frame stands. ----
            shop.SlotInUse[5] = false;
            repository.FailWalletReserve = true;
            ArmShelf(shop, price: 40);
            shop.SlotInUse[5] = true; // reserved without a wallet reservation, like a restarted EXDS
            int ledgerRowsBefore = repository.WalletLedger.Count;
            await ownerStream.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", 1, 2), ct);
            byte[] adoptAnswer = await ReadFrameAsync(buyerStream, ct);
            Assert(adoptAnswer.Length == 864 && adoptAnswer[40] == 0,
                "EX30-01 compensation: the adopt-failure settlement still answers the native frame");
            Assert(repository.WalletLedger.Skip(ledgerRowsBefore).All(e => e.Kind == "Deliver")
                && repository.WalletLedger.Count - ledgerRowsBefore == 1,
                "EX30-01 compensation: the failed adopt leaves only the Deliver audit row");
            repository.FailWalletReserve = false;

            // ---- 5. Startup recovery of a delivered purchase: the buyer is NOT refunded (the
            //         goods were handed over); the seller's net is credited instead. ----
            var recoveryRepository = new TestRepository();
            recoveryRepository.StartupOpenReserves =
            [
                new ShopWalletReserve("Rdeliv0001", "buyer", "acct01", "Owner", 3, 1, 300, 270, Delivered: true),
            ];
            recoveryRepository.SeedWallet("buyer", 0, 0, 0);
            recoveryRepository.SeedWallet("acct01", 5, 7, 9);
            using var recoveryCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using var recoveryHost = new EXDataServerHost(
                new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false }, log, recoveryRepository);
            Task recoveryTask = recoveryHost.RunAsync(recoveryCts.Token);
            bool recovered = false;
            for (int i = 0; i < 100 && !recovered; i++)
            {
                await Task.Delay(50, ct);
                recovered = recoveryRepository.Wallets["acct01"].WCoinC == 275
                    && recoveryRepository.WalletLedger.Any(e => e.ReserveKey == "Rdeliv0001" && e.Kind == "Settle");
            }

            Assert(recovered,
                "EX30-01 recovery: a delivered reserve settles the seller's net at restart");
            Assert(recoveryRepository.Wallets["buyer"].WCoinC == 0
                && recoveryRepository.WalletLedger.Count(e => e.ReserveKey == "Rdeliv0001" && e.Kind == "Refund") == 0,
                "EX30-01 recovery: a delivered reserve is never refunded to the buyer");
            await recoveryCts.CancelAsync();
            try { await recoveryTask; } catch (OperationCanceledException) { }

            // ---- 6. EX30-01 scan concurrency: the sweep waits for the shop's gate; a settlement
            //         that completes inside the gate wins the claim and the sweep refunds nothing. ----
            shop.SlotInUse[5] = false;
            ArmShelf(shop, price: 25);
            await buyerStream.WriteAsync(BuildShopBuy("buyer", "Owner", 2), ct);
            _ = await ReadFrameAsync(ownerStream, ct);
            Assert(repository.Wallets["buyer"].WCoinC == 855,
                "EX30-01 scan race: the vector 6 purchase debits the buyer");
            string raceKey = repository.WalletLedger.Last(e => e.Kind == "Reserve").ReserveKey;

            // Park the settlement inside the gate: one group-25 item plus one pentagram record
            // makes the delivery loop reach its persistence await (EX29-01 fixture).
            ReserveSettleSlot(shop);
            BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(132, 4), 25);
            var parked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            repository.SettlePersistenceBarrier = async () =>
            {
                parked.TrySetResult();
                await release.Task.ConfigureAwait(false);
            };
            await ownerStream.WriteAsync(BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", 1, 2), ct);
            Assert(await CompletesWithinAsync(parked.Task, ct),
                "EX30-01 scan race: the settlement parks inside the shop's gate");

            Task<int> sweep = host.SweepExpiredShopWalletReservesAsync(
                DateTimeOffset.UtcNow + EXDataServerHost.ShopWalletReservationTimeout * 2, ct);
            await Task.Delay(300, ct);
            Assert(await WaitUntilAsync(() => sweep.IsCompleted, ct)
                && repository.WalletLedger.Count(e => e.ReserveKey == raceKey && e.Kind == "Refund") == 0
                && repository.Wallets["buyer"].WCoinC == 855,
                "EX30-01/EX-W02 scan race: a settlement that already claimed the reserve is skipped by the sweep (no refund)");

            release.TrySetResult();
            byte[] racePush = await ReadFrameAsync(buyerStream, ct);
            byte[] raceAnswer = await ReadFrameAsync(buyerStream, ct);
            Assert(racePush.Length == 72 && racePush[4] == 0x50 && raceAnswer.Length == 864 && raceAnswer[40] == 0,
                "EX30-01 scan race: the parked settlement completes with one delivery and the success frame");
            await sweep.WaitAsync(ct);
            Assert(repository.Wallets["buyer"].WCoinC == 855
                && repository.WalletLedger.Count(e => e.ReserveKey == raceKey && e.Kind == "Refund") == 0
                && repository.WalletLedger.Count(e => e.ReserveKey == raceKey && e.Kind == "Settle") == 1,
                "EX30-01 scan race: the settlement wins the claim and the sweep refunds nothing");
        }
        finally
        {
            await cancellation.CancelAsync();
            try { await running; } catch (OperationCanceledException) { }
        }

        Console.WriteLine("[EXDataServerShopWalletCompensationSelfTest] PASS — net commission, refund/settle failure compensation, deliver marker recovery, adopt audit, sweep/settle gate race");
    }

    /// <summary>Arms display slot 5 of the shop with the given wallet price.</summary>
    private static void ArmShelf(ShopNode shop, uint price)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(0, 4), 5);
        BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(132, 4), price);
    }

    /// <summary>0x7C/04 buyer request: account@5, owner name@48, slot index@60.</summary>
    private static byte[] BuildShopBuy(string account, string ownerName, int slot)
    {
        byte[] frame = ShopC2(96, 0x04);
        ExProtocol.WriteFixedString(frame.AsSpan(5, 11), account);
        ExProtocol.WriteFixedString(frame.AsSpan(48, 12), ownerName);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(60, 4), slot);
        return frame;
    }
}
