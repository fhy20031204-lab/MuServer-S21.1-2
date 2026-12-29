using System.Text.Json;

namespace MuServer.GameServer;

/// <summary>
/// EX30-01: the automatic consumer for the GS-side purchase recovery journals.
///
/// <see cref="GameServerHost.ShopPurchase"/> journals every purchase whose EXDS decision could
/// not be applied to a live buyer as <c>ShopPurchaseRecovery/purchase-&lt;session&gt;-&lt;token&gt;.json</c>
/// (State = RecoveryRequired). This sweep classifies each journal by the authoritative EXDS
/// decision captured inside it and closes what can be closed:
///
///  - wallet pay types 1/2/3 with a successful D6: EXDS debited the buyer and credited the
///    seller inside its settlement gate (EX30-02), so the journal closes as
///    <c>WalletAuthoritative</c> without any GS-side money movement;
///  - any journal carrying a D4 rejection or a failing D6 verdict closes as
///    <c>RejectedNoDebit</c> - nothing was delivered and nothing is owed;
///  - Zen/Ruud journals with a successful D6 stay <c>ManualReviewRequired</c>: the buyer-side
///    debit lives in the character save, which cannot be safely rewritten from a journal;
///  - journals with no decision yet stay in place until they age out (then
///    <c>ExpiredUndetermined</c>).
///
/// Closure is a file rename (<c>.&lt;State&gt;.json</c>), never a delete, so the drill is
/// idempotent: a second sweep sees only the files the first one left.
/// </summary>
internal sealed partial class GameServerHost
{
    private const string ShopRecoveryDirectory = "ShopPurchaseRecovery";
    private static readonly TimeSpan ShopRecoveryUndecidedTtl = TimeSpan.FromHours(24);
    private const int ShopRecoverySweepPeriodMs = 300_000;

    private sealed record ShopRecoveryJournal(
        string State,
        long SessionId,
        long SessionToken,
        string Account,
        string BuyerName,
        string OwnerName,
        int ShopSlot,
        long Price,
        long NetPrice,
        byte PayType,
        DateTimeOffset RecordedUtc,
        string Reason,
        string D6Hex);

    /// <summary>One line of the reconciler report (and one log line per closed journal).</summary>
    internal sealed record ShopRecoveryOutcome(string File, string State, string Detail);

    /// <summary>
    /// Periodic reconciler loop: an initial sweep at startup, then every five minutes. A sweep
    /// failure must never take the loop down.
    /// </summary>
    private async Task ShopRecoveryLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RunShopRecoverySweepAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _log.Warn($"[ShopRecovery] initial sweep failed: {exception.Message}");
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ShopRecoverySweepPeriodMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await RunShopRecoverySweepAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _log.Warn($"[ShopRecovery] sweep failed: {exception.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Sweep body, exposed for the bench. Returns every classification it made.</summary>
    internal async Task<IReadOnlyList<ShopRecoveryOutcome>> RunShopRecoverySweepAsync(CancellationToken cancellationToken)
    {
        var outcomes = new List<ShopRecoveryOutcome>();
        string directory = Path.Combine(AppContext.BaseDirectory, ShopRecoveryDirectory);
        if (!Directory.Exists(directory))
        {
            return outcomes;
        }

        var serializerOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (string path in Directory.EnumerateFiles(directory, "purchase-*.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (path.Contains(".json.", StringComparison.Ordinal))
            {
                continue; // already classified by a previous sweep (renamed to .<State>.json)
            }

            ShopRecoveryJournal? journal;
            try
            {
                journal = JsonSerializer.Deserialize<ShopRecoveryJournal>(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), serializerOptions);
            }
            catch (Exception exception) when (exception is JsonException or IOException)
            {
                outcomes.Add(new ShopRecoveryOutcome(Path.GetFileName(path), "Unreadable", exception.Message));
                continue;
            }

            if (journal is null)
            {
                outcomes.Add(new ShopRecoveryOutcome(Path.GetFileName(path), "Unreadable", "empty journal"));
                continue;
            }

            (string state, string detail) = ClassifyShopRecoveryJournal(journal);
            outcomes.Add(new ShopRecoveryOutcome(Path.GetFileName(path), state, detail));
            if (state is "PendingExdsDecision" or "Unreadable")
            {
                continue; // leave undecided journals in place for the next sweep
            }

            // Append the state AFTER ".json": the renamed file stays recognizable but is
            // skipped by the ".json." guard above, so the drill is idempotent and nothing
            // is ever deleted.
            string renamed = path + "." + state;
            try
            {
                File.Move(path, renamed, overwrite: true);
            }
            catch (IOException exception)
            {
                _log.Warn($"[ShopRecovery] rename failed for {Path.GetFileName(path)}: {exception.Message}");
                continue;
            }

            _log.Warn($"[ShopRecovery] journal {Path.GetFileName(path)} closed as {state}: {detail}");
        }

        await WriteShopRecoveryReportAsync(directory, outcomes, cancellationToken).ConfigureAwait(false);
        return outcomes;
    }

    private static (string State, string Detail) ClassifyShopRecoveryJournal(ShopRecoveryJournal journal)
    {
        byte[] decision;
        try
        {
            decision = Convert.FromHexString(journal.D6Hex.Length == 0 ? "00" : journal.D6Hex);
        }
        catch (FormatException)
        {
            return ("Unreadable", "D6Hex is not valid hex");
        }

        if (decision.Length == 864)
        {
            byte verdict = decision[40];
            if (verdict != 0)
            {
                return ("RejectedNoDebit", $"D6 verdict {verdict}: EXDS refused the settlement, nothing was delivered");
            }

            return journal.PayType switch
            {
                1 or 2 or 3 => ("WalletAuthoritative",
                    $"D6 success with pay type {journal.PayType}: EXDS debited the buyer and credited the seller inside its settlement gate"),
                0 or 4 => ("ManualReviewRequired",
                    $"D6 success with pay type {journal.PayType}: item was delivered to the buyer's GremoryCase but the "
                    + (journal.PayType == 0 ? "Zen" : "Ruud")
                    + $" debit ({journal.Price}) was withheld - apply it to {journal.Account}/{journal.BuyerName} by hand"),
                _ => ("ManualReviewRequired", $"D6 success with unknown pay type {journal.PayType}"),
            };
        }

        if (decision.Length == 32)
        {
            return ("RejectedNoDebit", $"D4 verdict {decision[28]}: EXDS refused the purchase, nothing was delivered");
        }

        return DateTimeOffset.UtcNow - journal.RecordedUtc > ShopRecoveryUndecidedTtl
            ? ("ExpiredUndetermined", $"no EXDS decision captured for {journal.Reason} after 24h; the wallet ledger is the remaining authority")
            : ("PendingExdsDecision", $"no EXDS decision captured yet ({journal.Reason})");
    }

    private async Task WriteShopRecoveryReportAsync(
        string directory,
        IReadOnlyList<ShopRecoveryOutcome> outcomes,
        CancellationToken cancellationToken)
    {
        if (outcomes.Count == 0)
        {
            return;
        }

        var report = new
        {
            SweepUtc = DateTimeOffset.UtcNow,
            Total = outcomes.Count,
            Counts = outcomes.GroupBy(outcome => outcome.State, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal),
            Entries = outcomes,
        };
        try
        {
            string path = Path.Combine(directory, "reconciler-state.json");
            string temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"[ShopRecovery] report write failed: {exception.Message}");
        }
    }
}
