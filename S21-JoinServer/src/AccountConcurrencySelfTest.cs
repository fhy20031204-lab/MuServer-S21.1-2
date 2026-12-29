namespace MuServer.JoinServer;

/// <summary>Regression checks for atomic account-key and state-table reservations.</summary>
internal static class AccountConcurrencySelfTest
{
    public static int Run()
    {
        var registry = new AccountRegistry();
        int assertions = 0;
        const int contenders = 64;
        AccountSession?[] results = new AccountSession?[contenders];
        bool[] capacity = new bool[contenders];

        Parallel.For(0, contenders, i =>
        {
            results[i] = registry.TryReserve(
                $"account-{i}",
                1,
                i,
                maxCount: 1,
                out capacity[i]);
        });

        if (results.Count(session => session is not null) != 1 || registry.ConnectedCount != 1)
        {
            throw new InvalidOperationException("Concurrent distinct-account reservations exceeded or underfilled a one-record capacity.");
        }
        assertions++;

        if (capacity.Count(value => value) != contenders - 1)
        {
            throw new InvalidOperationException("Concurrent capacity refusals did not report the full state table.");
        }
        assertions++;

        AccountSession winner = results.Single(session => session is not null)!;
        if (!winner.IsReservation)
        {
            throw new InvalidOperationException("A pending first-connect was not identified as a reservation.");
        }
        assertions++;

        if (!registry.HasRecord(winner.Account) || registry.Find(winner.Account) is not null ||
            registry.FindIncludingReservation(winner.Account) is not { IsReservation: true })
        {
            throw new InvalidOperationException("A pending reservation was not hidden from normal account lookups while retaining its key claim.");
        }
        assertions++;

        if (registry.TryReserve(winner.Account, 1, 100, maxCount: 1, out bool duplicateAtCapacity) is not null || duplicateAtCapacity)
        {
            throw new InvalidOperationException("An existing account reservation was misreported as a capacity refusal.");
        }
        assertions++;

        AccountSession? next = registry.TryReserve("next", 1, 101, maxCount: 2, out bool nextCapacity);
        if (next is null || nextCapacity)
        {
            throw new InvalidOperationException("The registry did not admit an account below the configured capacity.");
        }
        assertions++;

        AccountSession? finalizedNext = registry.FinalizeReservation(
            next,
            "127.0.0.1",
            "hw",
            AccountRegistry.ClearedStateStamp(),
            "serial",
            1,
            0,
            "password",
            0);
        if (finalizedNext is null || finalizedNext.IsReservation || registry.Find("next") is null)
        {
            throw new InvalidOperationException("Finalized account state remained marked as an in-flight reservation.");
        }
        assertions++;

        var teardownRace = new AccountRegistry();
        AccountSession? staleReservation = teardownRace.TryReserve("gone", 1, 7, 1, out bool staleAtCapacity);
        if (staleReservation is null || staleAtCapacity ||
            teardownRace.RemoveIfGeneration("gone", staleReservation.Generation) is null)
        {
            throw new InvalidOperationException("The teardown-race fixture could not reserve and remove its account.");
        }
        assertions++;

        if (teardownRace.FinalizeReservation(
                staleReservation,
                "127.0.0.1",
                "hw",
                AccountRegistry.ClearedStateStamp(),
                "serial",
                1,
                0,
                "password",
                0) is not null || teardownRace.HasRecord("gone"))
        {
            throw new InvalidOperationException("Finalization resurrected an account whose reservation had been removed.");
        }
        assertions++;

        Console.WriteLine($"ACCOUNT-CONCURRENCY SELF-TEST PASSED: {assertions} assertions");
        return assertions;
    }
}
