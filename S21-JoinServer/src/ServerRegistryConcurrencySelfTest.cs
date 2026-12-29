namespace MuServer.JoinServer;

/// <summary>Concurrency regression checks for ServerRegistry's bounded slot/code index.</summary>
internal static class ServerRegistryConcurrencySelfTest
{
    public static void Run()
    {
        int assertions = 0;

        // Concurrent attempts to fill a small registry must never pass the
        // configured bound, even though every caller observes the same count.
        const int capacity = 12;
        var bounded = new ServerRegistry(capacity);
        int accepted = 0;
        Parallel.For(0, 240, slot =>
        {
            if (bounded.TryRegister(slot, 1, 55970, "GS", (ushort)slot, out _))
                Interlocked.Increment(ref accepted);
        });
        Check(accepted == capacity, "concurrent registrations respect capacity", ref assertions);
        Check(bounded.Count == capacity, "bounded registry count", ref assertions);

        // Repeatedly empty and refill same-code buckets from independent slot
        // owners. Once all workers finish, every live slot must be indexed and
        // resolving the code must return the lowest live slot.
        const int slotCount = 8;
        const ushort sharedCode = 77;
        var churn = new ServerRegistry(slotCount);
        for (int slot = 0; slot < slotCount; slot++)
            Check(churn.TryRegister(slot, 1, 55970, "GS", sharedCode, out _), "seed churn slot", ref assertions);

        Parallel.For(0, slotCount, slot =>
        {
            for (int iteration = 0; iteration < 1500; iteration++)
            {
                churn.Remove(slot);
                churn.TryRegister(slot, 1, 55970, "GS", sharedCode, out _);
            }
        });
        for (int slot = 0; slot < slotCount; slot++)
            Check(churn.TryRegister(slot, 1, 55970, "GS", sharedCode, out _), "restore churn slot", ref assertions);
        Check(churn.Count == slotCount, "all churn slots survive", ref assertions);
        Check(churn.FindByCode(sharedCode)?.Slot == 0, "lowest live slot wins", ref assertions);
        for (int slot = 0; slot < slotCount; slot++)
            Check(churn.FindBySlot(slot) is { ServerCode: sharedCode }, $"slot {slot} remains indexed", ref assertions);

        // Race an old count update with removal. Regardless of which operation
        // linearizes first, removal must leave the slot absent.
        var removeRace = new ServerRegistry(1);
        for (int iteration = 0; iteration < 2000; iteration++)
        {
            removeRace.TryRegister(0, 1, 55970, "GS", 9, out _);
            using var start = new Barrier(3);
            Task update = Task.Run(() => { start.SignalAndWait(); removeRace.UpdateUserCount(0, 1, 100); });
            Task remove = Task.Run(() => { start.SignalAndWait(); removeRace.Remove(0); });
            start.SignalAndWait();
            Task.WaitAll(update, remove);
            Check(removeRace.FindBySlot(0) is null, "removed slot is not revived by stale count update", ref assertions);
        }

        Console.WriteLine($"SERVER-REGISTRY CONCURRENCY SELF-TEST PASSED: {assertions} assertions");
    }

    private static void Check(bool condition, string message, ref int assertions)
    {
        if (!condition) throw new InvalidOperationException($"ServerRegistry concurrency self-test failed: {message}");
        assertions++;
    }
}
