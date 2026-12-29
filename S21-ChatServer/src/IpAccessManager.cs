using System.Net;

namespace MuServer.ChatServer;

/// <param name="UpdatedUtc">Native record creation time; deliberately never rewritten
/// (repeated 0x50 keeps the original insert, CHAT2 round 1).</param>
/// <param name="ConnectCount">Native <c>+96 ConetCnt</c>: accepted connections through
/// this entry, not authorizations issued (CHAT2-G-03).</param>
/// <param name="LastActivityUtc">Native <c>+136 Tick</c>: refreshed by an accepted
/// connection and by a manual allow (CHAT2-G-03/G-06).</param>
internal sealed record IpAccessEntry(
    IPAddress Address,
    string Source,
    DateTime UpdatedUtc,
    bool Allowed = true,
    int AuthorizationCount = 1,
    int ConnectCount = 0,
    DateTime? LastActivityUtc = null);

internal sealed class IpAccessManager
{
    private readonly object _sync = new();
    private readonly Dictionary<IPAddress, IpAccessEntry> _entries = [];

    /// <summary>Monotonic mutation counter (低-8): lets the status projection cache the
    /// serialized ipAccess table and rebuild it only when a mutation actually ran.</summary>
    public long Version => Interlocked.Read(ref _version);

    private long _version;

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Values.Count(entry => entry.Allowed);
            }
        }
    }

    public bool Allow(IPAddress address, string source, bool manual = false)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue(address, out IpAccessEntry? existing))
            {
                // Native's GUI allow writes Status=1 and the Tick field but does not
                // count as an authorization; a 0x50 never restores a revoked entry.
                _entries[address] = existing with
                {
                    AuthorizationCount = existing.AuthorizationCount + (manual ? 0 : 1),
                    Allowed = manual || existing.Allowed,
                    LastActivityUtc = manual ? DateTime.UtcNow : existing.LastActivityUtc,
                };
                Interlocked.Increment(ref _version);
                return manual || existing.Allowed;
            }

            // A manual allow for an address that never produced a 0x50 is ignored, like
            // the native command handler returning 0 on find == end (CHAT2-G-06). Only
            // the 0x50 leg may insert a record.
            if (manual)
            {
                return false;
            }

            _entries[address] = new IpAccessEntry(address, source, DateTime.UtcNow);
            Interlocked.Increment(ref _version);
            return true;
        }
    }

    /// <summary>One more connection admitted through this entry (native accept branch:
    /// <c>++ConetCnt</c> and <c>Tick = GetTickCount()</c>).</summary>
    public void TouchAccepted(IPAddress address)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue(address, out IpAccessEntry? existing))
            {
                _entries[address] = existing with
                {
                    ConnectCount = existing.ConnectCount + 1,
                    LastActivityUtc = DateTime.UtcNow,
                };
                Interlocked.Increment(ref _version);
            }
        }
    }

    public bool IsAllowed(IPAddress address)
    {
        lock (_sync)
        {
            return _entries.TryGetValue(address, out IpAccessEntry? entry) && entry.Allowed;
        }
    }

    public void Revoke(IPAddress address)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue(address, out IpAccessEntry? entry))
            {
                _entries[address] = entry with { Allowed = false };
                Interlocked.Increment(ref _version);
            }
        }
    }

    /// <summary>Native ID 1005 removes the single selected record; it is not a wipe.</summary>
    public bool Remove(IPAddress address)
    {
        lock (_sync)
        {
            if (_entries.Remove(address))
            {
                Interlocked.Increment(ref _version);
                return true;
            }

            return false;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            _entries.Clear();
            Interlocked.Increment(ref _version);
        }
    }

    public IReadOnlyList<IpAccessEntry> Snapshot()
    {
        lock (_sync)
        {
            return _entries.Values.OrderBy(entry => entry.Address.ToString(), StringComparer.Ordinal).ToList();
        }
    }
}
