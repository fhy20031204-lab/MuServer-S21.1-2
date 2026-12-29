namespace MuServer.GameServer;

internal static class SelfTestDynamicMapOccupancy
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("dynamic-map-occupancy: " + message); }
        }

        DynamicMapOccupancy.ClearForTest();
        try
        {
            var first = new GameObject(4, null);
            var second = new GameObject(4, null); // Simulates same-slot replacement with a distinct instance.
            Check(DynamicMapOccupancy.TryCommitPathReservation(first, 0, 10, 11, () => true)
                && DynamicMapOccupancy.IsOccupied(0, 10, 11), "accepted path owns its bit-2 reservation");
            Check(DynamicMapOccupancy.TryCommitPathReservation(second, 0, 10, 11, () => true),
                "same-cell reservation is retained without inventing a rejection rule");
            Check(DynamicMapOccupancy.Release(first) && DynamicMapOccupancy.IsOccupied(0, 10, 11),
                "one owner release preserves another same-cell owner");

            Check(DynamicMapOccupancy.TryCommitPathReservation(second, 0, 20, 21, () => false)
                == false && DynamicMapOccupancy.IsOccupied(0, 10, 11)
                && !DynamicMapOccupancy.IsOccupied(0, 20, 21), "failed commit rolls back the prior reservation");
            Check(!DynamicMapOccupancy.TryCommitPathReservation(second, 0, 256, 0, () => true),
                "invalid byte coordinate cannot publish a reservation");
            Check(DynamicMapOccupancy.Release(second) && !DynamicMapOccupancy.IsOccupied(0, 10, 11),
                "last current owner clears its reservation");
            Check(!DynamicMapOccupancy.Release(first), "late release of old instance cannot clear a replacement reservation");
        }
        finally { DynamicMapOccupancy.ClearForTest(); }
        return checks;
    }
}
