namespace MuServer.GameServer;

/// <summary>
/// Runtime MapClass bit-2 occupancy ledger for the player walk-path reservation observed in
/// S21 sub_14041CED0. This stays separate from immutable .att terrain bytes (&amp;4/&amp;8).
/// </summary>
internal static class DynamicMapOccupancy
{
    private readonly record struct Cell(int Map, int X, int Y);

    private static readonly object Sync = new();
    private static readonly Dictionary<GameObject, Cell> ByOwner = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Cell, HashSet<GameObject>> ByCell = [];

    /// <summary>
    /// Atomically replaces this exact object's reservation and commits its associated position
    /// fields. Same-cell reservations are retained as a set because the native &amp;2 bit is not a
    /// rejection gate and the source does not establish an exclusive same-cell rule.
    /// </summary>
    public static bool TryCommitPathReservation(GameObject owner, int map, int x, int y, Func<bool> commit)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(commit);
        if ((uint)map >= MapCollisionTables.MapSlotCount || (uint)x > byte.MaxValue || (uint)y > byte.MaxValue)
        {
            return false;
        }

        lock (Sync)
        {
            bool hadPrevious = ByOwner.TryGetValue(owner, out Cell previous);
            var next = new Cell(map, x, y);
            if (hadPrevious && previous == next)
            {
                return commit();
            }

            if (hadPrevious) { Remove(previous, owner); }
            Add(next, owner);
            ByOwner[owner] = next;
            try
            {
                if (commit()) { return true; }
            }
            catch
            {
                Restore(hadPrevious, previous, next, owner);
                throw;
            }

            Restore(hadPrevious, previous, next, owner);
            return false;
        }
    }

    /// <summary>Releases only the reservation held by this object instance; stale slot owners cannot clear a replacement.</summary>
    public static bool Release(GameObject owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (Sync)
        {
            if (!ByOwner.Remove(owner, out Cell cell)) { return false; }
            Remove(cell, owner);
            return true;
        }
    }

    /// <summary>Read-only diagnostic/test view of native bit-2 occupancy semantics.</summary>
    public static bool IsOccupied(int map, int x, int y)
    {
        lock (Sync) { return ByCell.TryGetValue(new Cell(map, x, y), out HashSet<GameObject>? owners) && owners.Count != 0; }
    }

    internal static bool HasReservation(GameObject owner)
    {
        lock (Sync) { return ByOwner.ContainsKey(owner); }
    }

    internal static void ClearForTest()
    {
        lock (Sync) { ByOwner.Clear(); ByCell.Clear(); }
    }

    private static void Restore(bool hadPrevious, Cell previous, Cell next, GameObject owner)
    {
        Remove(next, owner);
        if (hadPrevious)
        {
            Add(previous, owner);
            ByOwner[owner] = previous;
        }
        else
        {
            ByOwner.Remove(owner);
        }
    }

    private static void Add(Cell cell, GameObject owner)
    {
        if (!ByCell.TryGetValue(cell, out HashSet<GameObject>? owners))
        {
            owners = new HashSet<GameObject>(ReferenceEqualityComparer.Instance);
            ByCell.Add(cell, owners);
        }
        owners.Add(owner);
    }

    private static void Remove(Cell cell, GameObject owner)
    {
        if (ByCell.TryGetValue(cell, out HashSet<GameObject>? owners))
        {
            owners.Remove(owner);
            if (owners.Count == 0) { ByCell.Remove(cell); }
        }
    }
}
