using System.Collections.Concurrent;

namespace MuServer.EXDataServer;

/// <summary>
/// EX29-01 - the per-shop asynchronous serial boundary the native gets for free from
/// <c>lpCriticalSection__0</c> inside sub_14001CA00.
///
/// Native semantics (ida_pseudo/EXDataServer_pseudo/shard_000.json, key 0x14001ca00, function
/// pseudo line numbers): line 145 <c>EnterCriticalSection(&amp;lpCriticalSection__0)</c>, the
/// status test and the 800-byte item snapshot happen inside it, 468 calls the reset helper
/// sub_1400171D0 on the same cache block, 484 builds the 864-byte answer and 485 is the FIRST
/// place the lock is left (so the <c>LeaveCriticalSection</c> sits on the exit paths of the
/// frame send as well). The rewrite cannot use a monitor here because the body awaits SQL
/// three times (PentagramJewel / WingCoreItem / GremoryCase), so the boundary is an async
/// mutex: one <see cref="SemaphoreSlim"/>(1,1) per shop node.
///
/// Scope is ONE SHOP, not the whole server: the native object protects the single cache node
/// (the 20 x 800-byte blocks at +136, the SlotInUse bytes at +16136 and the status/title bytes),
/// so two different shops must not block each other. Every branch that reads or writes those
/// bytes goes through the same lease:
///   0x7C/00 register (1A140), 0x7C/01 delete-item (1AC90), 0x7C/02 profile (1B660, including
///   the two synthetic callers - outer 0x71 offline and the disconnect sweep), 0x7C/04 buy
///   (1B940: the SlotInUse reservation), 0x7C/05 settle (1CA00), 0x7C/10 slot release (1D630),
///   0x7C/20 bot purchase (1BF50) and the 0x7C/20 shelf broadcast that reads the blocks. The bot
///   frame carries its own 144-byte record instead of a cached block, so it is keyed by the seller
///   at [48] - the same cache key - which puts it in that shop's domain anyway.
/// Copying the block instead of sharing the domain is NOT equivalent: a copy taken before the
/// settle would still be reset twice, and the reservation bitmap and the block would stop
/// agreeing with each other.
///
/// Key: the raw owner character name with <see cref="StringComparer.Ordinal"/>, i.e. exactly the
/// key of <see cref="ShopCache"/> (sub_1400021B0/2630 compare that map's key byte for byte, so
/// "Owner" and "owner" are two distinct nodes). The gate must cover the same object the cache
/// resolves, therefore it follows the shop cache and not the case-insensitive name cache
/// (<see cref="NameCache"/>).
///
/// Lifetime: a gate exists only while somebody holds or waits on it. The last release drops it
/// from the dictionary and disposes the semaphore exactly once, so an idle shop costs no entry
/// and no handle; a delete (0x7C/01 success) retires the key explicitly so a rebuilt shop of the
/// same name starts from a fresh gate. Rentals are counted under a lock, which is what makes
/// "remove + dispose" safe: the semaphore can only be disposed when no holder and no waiter
/// exists, and a request that is cancelled while waiting gives its rental back before it throws.
/// </summary>
internal sealed partial class EXDataServerHost
{
    /// <summary>qword_1400316C0's critical section, one gate per shop cache key.</summary>
    private readonly ShopGateTable _shopGates = new();
}

/// <summary>One per-shop gate: the semaphore plus its rental bookkeeping (guarded by <see cref="ShopGateTable"/>).</summary>
internal sealed class ShopGate
{
    public ShopGate(string key) => Key = key;

    public string Key { get; }

    public SemaphoreSlim Semaphore { get; } = new(1, 1);

    /// <summary>Holders + waiters. Guarded by the table's lock, never read outside it.</summary>
    public int Rentals;
}

/// <summary>
/// The <see cref="ShopGate"/> dictionary. See the partial-class documentation above for the
/// native anchor and the covered entries.
/// </summary>
internal sealed class ShopGateTable
{
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, ShopGate> _gates = new(StringComparer.Ordinal);

    /// <summary>Live gates (held or awaited). Test/diagnostic surface for EX29-01.</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _gates.Count;
            }
        }
    }

    /// <summary>True while the key has a gate (i.e. somebody holds or awaits it).</summary>
    public bool Contains(string key)
    {
        lock (_sync)
        {
            return _gates.ContainsKey(key);
        }
    }

    /// <summary>Current rental count of the key; 0 when the key has no gate. Test surface.</summary>
    public int RentalsFor(string key)
    {
        lock (_sync)
        {
            return _gates.TryGetValue(key, out ShopGate? gate) ? gate.Rentals : 0;
        }
    }

    /// <summary>
    /// Enter the shop's critical section. The returned lease MUST be disposed on every exit path
    /// (success, failure and cancellation) - that is what lets the next request in.
    /// </summary>
    public async ValueTask<ShopGateLease> AcquireAsync(string key, CancellationToken cancellationToken)
    {
        ShopGate gate = Rent(key);
        try
        {
            await gate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Cancelled (or faulted) while waiting: give the rental back so the key can be
            // dropped once the current holder leaves - otherwise a cancelled waiter would keep
            // the entry alive forever and the "release allows the next request" property would
            // regress into a leak.
            Return(gate);
            throw;
        }

        return new ShopGateLease(this, gate);
    }

    /// <summary>
    /// Drop the key's gate on shop delete/withdraw (0x7C/01 success). When a request is still in
    /// flight the entry stays mapped - the last holder removes it on release - so retiring can
    /// never split one shop across two semaphores.
    /// </summary>
    public bool Retire(string key)
    {
        SemaphoreSlim? dispose = null;
        bool found;
        lock (_sync)
        {
            found = _gates.TryGetValue(key, out ShopGate? gate);
            if (found && gate!.Rentals <= 0 && _gates.TryRemove(new KeyValuePair<string, ShopGate>(key, gate)))
            {
                dispose = gate.Semaphore;
            }
        }

        dispose?.Dispose();
        return found;
    }

    internal void Release(ShopGate gate)
    {
        gate.Semaphore.Release();
        Return(gate);
    }

    private ShopGate Rent(string key)
    {
        lock (_sync)
        {
            ShopGate gate = _gates.GetOrAdd(key, static name => new ShopGate(name));
            gate.Rentals++;
            return gate;
        }
    }

    private void Return(ShopGate gate)
    {
        SemaphoreSlim? dispose = null;
        lock (_sync)
        {
            if (gate.Rentals > 0)
            {
                gate.Rentals--;
            }

            if (gate.Rentals == 0 && _gates.TryRemove(new KeyValuePair<string, ShopGate>(gate.Key, gate)))
            {
                // No holder, no waiter: safe to dispose. When the key was already retired and a
                // rebuilt shop installed a NEW gate under the same name, the pair-based remove
                // above does not match and nothing is disposed twice.
                dispose = gate.Semaphore;
            }
        }

        dispose?.Dispose();
    }
}

/// <summary>One entry into a shop's critical section; disposing it releases the gate.</summary>
internal sealed class ShopGateLease : IDisposable
{
    private ShopGateTable? _table;
    private ShopGate? _gate;

    public ShopGateLease(ShopGateTable table, ShopGate gate)
    {
        _table = table;
        _gate = gate;
    }

    /// <summary>True until the lease is disposed (diagnostics only).</summary>
    public bool Held => _gate is not null;

    public void Dispose()
    {
        ShopGateTable? table = Interlocked.Exchange(ref _table, null);
        ShopGate? gate = Interlocked.Exchange(ref _gate, null);
        if (table is null || gate is null)
        {
            return;
        }

        table.Release(gate);
    }
}
