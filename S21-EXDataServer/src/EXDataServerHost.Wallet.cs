using System.Buffers.Binary;

namespace MuServer.EXDataServer;

/// <summary>
/// EX30-02 wallet authority for personal-shop purchases.
///
/// The native 0x7C/04 handler only READS CashShopData (sub_14001B940:123-215); the debit then
/// travels buyer-GS → RuudShop/CashShop upstream as the 56-byte sub_1402E23F0 message at D6
/// time, and the seller is credited at D5 time through the same upstream. That upstream and
/// its wire form are not part of this rewrite, and a two-legged cross-GS debit leaves the
/// exact "D6 lost in transit" orphan class EX29-02 journals today.
///
/// This rewrite therefore moves both wallet movements into the one place that already owns
/// CashShopData and already serializes the whole settlement: EXDS itself.
///   - 0x7C/04 upgrades the native funds check into a conditional atomic debit at the same
///     point of the sequence (same gate, same verdicts), and records a Reserve ledger row;
///   - 0x7C/05 refunds that debit on every failure path (GS switch rejection, shop/slot
///     miss, sweep timeout, EXDS restart) and credits the seller's net inside the settle
///     gate, recording Settle/Refund rows;
///   - the sweeper and the startup recovery guarantee that a debit never outlives its
///     purchase by more than the reservation timeout.
/// Ledger identity is (ReserveKey, Kind); the buyer is identified by account exactly like
/// the native funds check (request[5..16]).
///
/// EX30-01 closure (this revision) - the three static-visible edges of the 总账 are closed:
///   - Atomicity/idempotency: every funds movement and its ledger row are ONE connection +
///     one transaction (IExDataRepository.ApplyShopWalletMovementAsync) and the ledger
///     carries the UNIQUE (ReserveKey, Kind) index of sql/003, so a Reserve/Settle/Refund
///     row can never exist without its movement and a retry can never double-apply it.
///   - Failure compensation: a refund whose movement fails restores the reservation to
///     memory flagged RefundPending (sweeper retries inside 30s) and writes NO Refund row;
///     a seller credit that fails writes NO Settle row and keeps the reservation
///     SettlePending; a settle adopt that fails leaves a Deliver audit row instead of a
///     silent success. A Deliver row written at settlement time marks goods handed over,
///     so startup recovery credits the seller instead of refunding a buyer who keeps the
///     items.
///   - Sweep concurrency: the sweeper takes the same per-shop gate as 0x7C/04 and 0x7C/05
///     before it claims or releases anything, so a refund can no longer interleave a
///     settlement of the same shop (the native holds lpCriticalSection__0 across both).
/// </summary>
internal sealed partial class EXDataServerHost
{
    private sealed record ShopWalletReservation(
        string ReserveKey,
        string BuyerAccount,
        string SellerAccount,
        string OwnerName,
        int ShopSlot,
        int DisplaySlot,
        byte PayType,
        long GrossPrice,
        long NetPrice,
        DateTimeOffset ReservedUtc,
        bool SettlePending = false,
        bool RefundPending = false,
        /// <summary>
        /// EX-W02: claimed by an in-flight 0x7C/05 settlement. The reservation stays visible to
        /// the sweep (a crash still leaves it identifiable) but must never be refunded while the
        /// settlement owns it; the settlement's own outcome releases the claim.
        /// </summary>
        bool InFlight = false);

    private sealed record ShopWalletPlan(string Column, int DeltaWCoinC, int DeltaWCoinP, int DeltaGoblinPoint);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ShopWalletReservation> _shopWalletReservations =
        new(StringComparer.Ordinal);

    /// <summary>A debit older than this is refunded by the sweeper (matches the GS detached-order TTL).</summary>
    internal static readonly TimeSpan ShopWalletReservationTimeout = TimeSpan.FromMinutes(10);

    private const int ShopWalletSweepPeriodMs = 30_000;

    /// <summary>
    /// PayType → CashShopData column, identical to the native funds read at 1B940:131-144.
    /// EX-M05: a block price above int.MaxValue can never fit the int wallet columns - the
    /// native walks its 64-bit overflow compare to the overflow verdicts (1B940's 9/10/11)
    /// instead of charging, so this returns null (refused) rather than throwing out of the
    /// frame filter. Callers turn the null into the overflow verdict while the price that
    /// caused it is still at hand (0x7C/04) or into the adopt-failed recovery (0x7C/05).
    /// </summary>
    private static ShopWalletPlan? ShopWalletPlanFor(byte payType, long gross) =>
        gross > int.MaxValue
            ? null
            : payType switch
            {
                1 => new ShopWalletPlan("WCoinC", checked(-(int)gross), 0, 0),
                2 => new ShopWalletPlan("WCoinP", 0, checked(-(int)gross), 0),
                3 => new ShopWalletPlan("GoblinPoint", 0, 0, checked(-(int)gross)),
                _ => null,
            };

    /// <summary>
    /// Seller net for wallet purchases: the same single-precision shape as the native GS seller
    /// credit (<c>sub_14027C0E0:181-183</c>, global <c>dword_1444D44C8</c> = Common.dat
    /// <c>PersonalShopMoneyCommisionRate</c>, deployment value 1). Native EXDS itself applies no
    /// commission and never writes CashShopData; this rate is the rewrite's relocated GS money
    /// rate, not an EXDS-native key. The operands are multiplied as floats BEFORE the division,
    /// exactly like the native code; multiplying in 64-bit first (the old shape) rounds
    /// differently above 2^24 (e.g. gross 16777217 at 1%: native 16609444, old shape 16609445).
    /// </summary>
    internal static long CalculateShopNetWallet(long gross, int taxRate)
    {
        int tax = Math.Clamp(taxRate, 0, 100);
        float net = (float)(100 - tax) * gross / 100.0f;
        return Math.Clamp((long)net, 0, int.MaxValue);
    }

    private static ShopWalletLedgerEntry BuildLedgerEntry(string kind, ShopWalletReservation reservation, string reason) =>
        new(kind, reservation.ReserveKey, reservation.BuyerAccount, reservation.SellerAccount,
            reservation.OwnerName, reservation.ShopSlot, reservation.PayType,
            reservation.GrossPrice, reservation.NetPrice, reason);

    /// <summary>
    /// 0x7C/04 tail: atomically debits the buyer and registers the reservation. Returns null
    /// when the wallet refuses (no row, insufficient funds, or SQL failure) - the caller sends
    /// the native insufficient verdict. No exceptions are expected; SQL failures are absorbed
    /// by the repository.
    /// EX30-01: the debit and its Reserve row are one transaction, and the reservation only
    /// enters memory once the funds actually moved - a SQL failure leaves neither.
    /// </summary>
    private async ValueTask<ShopWalletReservation?> DebitBuyerForShopPurchaseAsync(
        ShopNode ownerShop,
        ExProtocol.ShopBuyRequest request,
        uint price,
        CancellationToken cancellationToken)
    {
        ShopWalletPlan? plan = ShopWalletPlanFor(ownerShop.PayType, price);
        if (plan is null)
        {
            return null;
        }

        long net = CalculateShopNetWallet(price, _options.PersonalShopCommissionRate);
        var reservation = new ShopWalletReservation(
            "R" + Guid.NewGuid().ToString("N"),
            request.Account,
            ownerShop.Account,
            ownerShop.Name,
            request.SlotIndex,
            unchecked((int)ownerShop.DisplaySlot(request.SlotIndex)),
            ownerShop.PayType,
            price,
            net,
            DateTimeOffset.UtcNow);
        bool debited = await _repository
            .ApplyShopWalletMovementAsync(
                BuildLedgerEntry("Reserve", reservation, "purchase reserved"),
                reservation.BuyerAccount,
                plan.DeltaWCoinC, plan.DeltaWCoinP, plan.DeltaGoblinPoint,
                cancellationToken)
            .ConfigureAwait(false);
        if (!debited)
        {
            return null;
        }

        _shopWalletReservations[reservation.ReserveKey] = reservation;
        _log.Info($"[PersonalShop] wallet debit reserved account={reservation.BuyerAccount} owner={reservation.OwnerName} " +
                  $"slot={reservation.ShopSlot} column={plan.Column} gross={reservation.GrossPrice} net={reservation.NetPrice}");
        return reservation;
    }

    /// <summary>
    /// Refunds every open reservation of (buyer account, owner, shop slot). Called on the
    /// 0x7C/05 short-circuit and hard-failure paths - the seller GS rejected the order, so
    /// the items stay on the shelf and the buyer keeps the money. The caller already holds
    /// the shop's gate, so the slot release cannot interleave another settlement.
    /// </summary>
    private async ValueTask RefundOpenShopReservationsAsync(
        string buyerAccount,
        string ownerName,
        int shopSlot,
        string reason,
        CancellationToken cancellationToken)
    {
        foreach (ShopWalletReservation reservation in _shopWalletReservations.Values)
        {
            if (!string.Equals(reservation.BuyerAccount, buyerAccount, StringComparison.Ordinal)
                || !string.Equals(reservation.OwnerName, ownerName, StringComparison.Ordinal)
                || reservation.ShopSlot != shopSlot)
            {
                continue;
            }

            await RefundShopReservationAsync(reservation, reason, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Claims the reservation and applies the credit-back + Refund row as ONE transaction.
    /// Caller contract: whoever releases the shop's SlotInUse bit must already hold that shop's
    /// gate (the sweep acquires it; the 0x7C/05 paths run inside their own lease). The atomic
    /// claim makes the refund single-shot against a concurrent settlement (the EX29-01 probe
    /// settles the same slot twice on purpose) and against a second sweep.
    /// Returns false only when the movement could not be applied (SQL failure): the reservation
    /// goes back into memory flagged <see cref="ShopWalletReservation.RefundPending"/> so the
    /// 30s sweep retries it, the slot stays reserved (money not back, goods not re-sellable),
    /// and NO Refund row was written - the atomic movement+row guarantee keeps the reserve
    /// classified as open for the startup recovery.
    /// </summary>
    private async ValueTask<bool> RefundShopReservationAsync(
        ShopWalletReservation reservation,
        string reason,
        CancellationToken cancellationToken)
    {
        if (!_shopWalletReservations.TryRemove(reservation.ReserveKey, out _))
        {
            return true; // already settled or refunded elsewhere; nothing left to retry
        }

        ShopWalletPlan? plan = ShopWalletPlanFor(reservation.PayType, reservation.GrossPrice);
        bool refunded;
        if (plan is null)
        {
            // Defensive: live reservations always carry PayType 1..3 (DebitBuyer refuses the
            // rest), so this only guards DB-shaped data. Nothing to credit back - journal only.
            await _repository
                .RecordShopWalletLedgerAsync(BuildLedgerEntry("Refund", reservation, reason), cancellationToken)
                .ConfigureAwait(false);
            refunded = true;
        }
        else
        {
            refunded = await _repository
                .ApplyShopWalletMovementAsync(
                    BuildLedgerEntry("Refund", reservation, reason),
                    reservation.BuyerAccount,
                    -plan.DeltaWCoinC, -plan.DeltaWCoinP, -plan.DeltaGoblinPoint,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (!refunded)
        {
            _shopWalletReservations[reservation.ReserveKey] = reservation with { RefundPending = true, InFlight = false };
            _log.Warn($"[PersonalShop] wallet refund FAILED account={reservation.BuyerAccount} reserveKey={reservation.ReserveKey} " +
                      $"gross={reservation.GrossPrice}; reservation kept for the sweep retry, no Refund row written");
            return false;
        }

        ReleaseShopReservationSlot(reservation);
        _log.Warn($"[PersonalShop] wallet debit refunded account={reservation.BuyerAccount} owner={reservation.OwnerName} " +
                  $"slot={reservation.ShopSlot} gross={reservation.GrossPrice} reason={reason}");
        return true;
    }

    /// <summary>
    /// The sweep must free the SlotInUse reservation so the shelf becomes purchasable again.
    /// Only ever called while the caller holds the shop's gate.
    /// </summary>
    private void ReleaseShopReservationSlot(ShopWalletReservation reservation)
    {
        if (reservation.DisplaySlot < 0 || reservation.DisplaySlot >= ShopNode.SlotCount)
        {
            return;
        }

        if (_shopCache.TryGet(reservation.OwnerName, out ShopNode shop))
        {
            shop.SlotInUse[reservation.DisplaySlot] = false;
        }
    }


    /// <summary>
    /// The settle movement proper: credits the seller's NET and journals the Settle row in ONE
    /// transaction, so a Settle row can never exist without the matching seller credit (and the
    /// repository's (ReserveKey, Kind) pre-check keeps a retry from double-crediting).
    /// </summary>
    private async ValueTask<bool> SettleWalletCoreAsync(ShopWalletReservation reservation, CancellationToken cancellationToken)
    {
        ShopWalletPlan? creditPlan = ShopWalletPlanFor(reservation.PayType, reservation.NetPrice);
        if (creditPlan is null || reservation.NetPrice <= 0)
        {
            // Nothing to move (full commission or a non-wallet shape); journal the settlement.
            await _repository
                .RecordShopWalletLedgerAsync(BuildLedgerEntry("Settle", reservation, "settlement completed"), cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        return await _repository
            .ApplyShopWalletMovementAsync(
                BuildLedgerEntry("Settle", reservation, "settlement completed"),
                reservation.SellerAccount,
                -creditPlan.DeltaWCoinC, -creditPlan.DeltaWCoinP, -creditPlan.DeltaGoblinPoint,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Internal sweep body, timestamp-injectable for the bench. Returns the count of
    /// reservations this pass resolved (refunds and settle retries).
    /// EX30-01: settle-pending reservations retry their outstanding credit first - the sale
    /// already completed, so no refund and no shop gate are involved. Expired (or refund-
    /// failed) reservations take the shop's gate BEFORE anything is claimed or released, so
    /// the SlotInUse release can never interleave a settlement of the same shop.
    /// </summary>
    internal async Task<int> SweepExpiredShopWalletReservesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        int resolved = 0;
        foreach (ShopWalletReservation reservation in _shopWalletReservations.Values)
        {
            if (reservation.InFlight)
            {
                // EX-W02: a settlement already claimed it; it owns the outcome.
                continue;
            }

            if (reservation.SettlePending)
            {
                if (!_shopWalletReservations.TryRemove(reservation.ReserveKey, out _))
                {
                    continue; // claimed elsewhere; the next tick sees the fresh state
                }

                if (await SettleWalletCoreAsync(reservation, cancellationToken).ConfigureAwait(false))
                {
                    resolved++;
                    continue;
                }

                _shopWalletReservations[reservation.ReserveKey] = reservation;
                continue;
            }

            if (!reservation.RefundPending && now - reservation.ReservedUtc <= ShopWalletReservationTimeout)
            {
                continue;
            }

            using (ShopGateLease gate = await _shopGates
                       .AcquireAsync(reservation.OwnerName, cancellationToken).ConfigureAwait(false))
            {
                if (await RefundShopReservationAsync(
                        reservation,
                        reservation.RefundPending
                            ? "retrying a refund whose first movement failed"
                            : "settlement never arrived within the reservation timeout",
                        cancellationToken).ConfigureAwait(false))
                {
                    resolved++;
                }
            }
        }

        return resolved;
    }

    private async Task ShopWalletSweeperAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ShopWalletSweepPeriodMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await SweepExpiredShopWalletReservesAsync(DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _log.Warn($"[PersonalShop] wallet sweep failed: {exception.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// EX30-01 startup recovery: every Reserve row left open by a previous process is a buyer
    /// debit whose purchase flow died with it. Runs before the listener accepts traffic, when
    /// the shop cache is still empty and no gate can be contended. Rows carrying a Deliver
    /// marker had their goods handed over: the seller's net is credited instead (refunding
    /// would pay the buyer twice - goods AND money). Every movement is one transaction with
    /// its ledger row; a failure keeps the row open and the next startup retries.
    /// </summary>
    internal async Task RecoverOpenShopWalletReservesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ShopWalletReserve> open = await _repository
            .LoadOpenShopWalletReservesAsync(cancellationToken)
            .ConfigureAwait(false);
        if (open.Count == 0)
        {
            return;
        }

        _log.Warn($"[PersonalShop] startup recovery found {open.Count} open wallet reservation(s); recovering");
        foreach (ShopWalletReserve reserve in open)
        {
            if (reserve.Delivered)
            {
                ShopWalletPlan? creditPlan = ShopWalletPlanFor(reserve.PayType, reserve.NetPrice);
                bool settled;
                if (creditPlan is not null && reserve.NetPrice > 0)
                {
                    settled = await _repository
                        .ApplyShopWalletMovementAsync(
                            new ShopWalletLedgerEntry(
                                "Settle", reserve.ReserveKey, reserve.BuyerAccount, reserve.SellerAccount,
                                reserve.OwnerName, reserve.ShopSlot, reserve.PayType, reserve.GrossPrice, reserve.NetPrice,
                                "EXDS restart completed a delivered purchase"),
                            reserve.SellerAccount,
                            -creditPlan.DeltaWCoinC, -creditPlan.DeltaWCoinP, -creditPlan.DeltaGoblinPoint,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await _repository
                        .RecordShopWalletLedgerAsync(
                            new ShopWalletLedgerEntry(
                                "Settle", reserve.ReserveKey, reserve.BuyerAccount, reserve.SellerAccount,
                                reserve.OwnerName, reserve.ShopSlot, reserve.PayType, reserve.GrossPrice, reserve.NetPrice,
                                "EXDS restart completed a delivered purchase"),
                            cancellationToken)
                        .ConfigureAwait(false);
                    settled = true;
                }

                if (!settled)
                {
                    _log.Warn($"[PersonalShop] startup settle FAILED seller={reserve.SellerAccount} reserveKey={reserve.ReserveKey}; row kept open");
                    continue;
                }

                _log.Warn($"[PersonalShop] startup settle applied seller={reserve.SellerAccount} owner={reserve.OwnerName} " +
                          $"net={reserve.NetPrice} reserveKey={reserve.ReserveKey}");
                continue;
            }

            ShopWalletPlan? plan = ShopWalletPlanFor(reserve.PayType, reserve.GrossPrice);
            bool refunded;
            if (plan is not null)
            {
                refunded = await _repository
                    .ApplyShopWalletMovementAsync(
                        new ShopWalletLedgerEntry(
                            "Refund", reserve.ReserveKey, reserve.BuyerAccount, reserve.SellerAccount,
                            reserve.OwnerName, reserve.ShopSlot, reserve.PayType, reserve.GrossPrice, reserve.NetPrice,
                            "EXDS restart refunded an unfinished purchase"),
                        reserve.BuyerAccount,
                        -plan.DeltaWCoinC, -plan.DeltaWCoinP, -plan.DeltaGoblinPoint,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await _repository
                    .RecordShopWalletLedgerAsync(
                        new ShopWalletLedgerEntry(
                            "Refund", reserve.ReserveKey, reserve.BuyerAccount, reserve.SellerAccount,
                            reserve.OwnerName, reserve.ShopSlot, reserve.PayType, reserve.GrossPrice, reserve.NetPrice,
                            "EXDS restart refunded an unfinished purchase"),
                        cancellationToken)
                    .ConfigureAwait(false);
                refunded = true;
            }

            if (!refunded)
            {
                _log.Warn($"[PersonalShop] startup refund FAILED account={reserve.BuyerAccount} reserveKey={reserve.ReserveKey}; row kept open");
                continue;
            }

            _log.Warn($"[PersonalShop] startup refund applied account={reserve.BuyerAccount} owner={reserve.OwnerName} " +
                      $"gross={reserve.GrossPrice} reserveKey={reserve.ReserveKey}");
        }
    }
}
