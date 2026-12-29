namespace MuServer.GameServer;

/// <summary>
/// Serializes CG55 create requests per slot. The native reply has no nonce, so an outstanding old
/// request must keep the slot closed across session replacement until its reply can be discarded.
/// </summary>
internal sealed class GuildCreatePendingTracker
{
    private readonly object _sync = new();
    private readonly Dictionary<int, Pending> _pending = new();

    internal sealed record Pending(ClientSession Owner, string AccountId, string CharacterName, string GuildName);

    internal bool TryBegin(int slot, ClientSession owner, string accountId, string characterName, string guildName)
    {
        lock (_sync)
        {
            if (_pending.ContainsKey(slot)) return false;
            _pending.Add(slot, new Pending(owner, accountId, characterName, guildName));
            return true;
        }
    }

    internal bool TryTakeMatched(int slot, ClientSession? current, string accountId, string characterName,
        string replyCharacterName, string replyGuildName)
    {
        lock (_sync)
        {
            if (!_pending.TryGetValue(slot, out Pending? pending)) return false;
            // The native wire reply has no nonce.  A nonmatching reply cannot
            // retire the old transaction: it may belong to an unrelated request.
            if (!string.Equals(replyCharacterName, pending.CharacterName, StringComparison.Ordinal)
                || !string.Equals(replyGuildName, pending.GuildName, StringComparison.Ordinal)) return false;
            _pending.Remove(slot);
            // Retire a matched stale transaction, but never deliver it to a new
            // session reusing the same slot/account/character/guild tuple.
            return current is not null && ReferenceEquals(pending.Owner, current)
                && string.Equals(accountId, pending.AccountId, StringComparison.Ordinal)
                && string.Equals(characterName, pending.CharacterName, StringComparison.Ordinal);
        }
    }
}
