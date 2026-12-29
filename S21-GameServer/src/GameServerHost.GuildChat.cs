using System.Collections.Concurrent;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private readonly ConcurrentDictionary<(int Session, long Token), long> _gensFamilyPending = new();

    /// <summary>
    /// Call after the successful 0x04 character select. The actual DS reply stores
    /// CharacterIndex at [9144..9151], then 0x11/02 returns Family at [44].
    /// </summary>
    internal void RequestGensFamily(ClientSession session, ReadOnlySpan<byte> selectReply)
    {
        if (selectReply.Length < MuServer.Protocol.CharacterWireLayout.CharacterIndex + 8
            || session.State != SessionState.InGame || session.CharacterName is not { Length: > 0 }
            || session.AccountId is not { Length: > 0 }) return;
        var key = (session.Id, session.SessionToken);
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame()) return;
            _gensFamilyPending.TryRemove(key, out _); // a fresh character-select supersedes any earlier query for this slot
            if (_objectTable?.GetUser(session.Id) is { } entity)
                entity.TrySet("GensFamily", 0);
        }
        long characterIndex = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(
            selectReply.Slice(MuServer.Protocol.CharacterWireLayout.CharacterIndex, 8));
        if (characterIndex < 0) return;

        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame()) return;
            _gensFamilyPending[key] = characterIndex;
        }
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected
            || !ds.TrySendToUpstream(GensFamilyProtocol.BuildQuery(session.Id, session.AccountId,
                session.SessionToken, session.CharacterName, characterIndex)))
        {
            _gensFamilyPending.TryRemove(key, out _);
            _log.Warn($"[Gens] session={session.Id}: 0x11/02 family query was not sent");
        }
    }

    /// <summary>Clear a pending Gens lookup when the owning client session closes or its slot is retired.</summary>
    internal void ForgetGensFamily(ClientSession session)
    {
        lock (session.ActionSync)
            _gensFamilyPending.TryRemove((session.Id, session.SessionToken), out _);
    }

    /// <summary>Consume trusted DataServer 0x11/02 replies after validating live session identity and query lifecycle.</summary>
    private bool TryHandleGensFamilyReply(byte[] raw)
    {
        if (raw.Length < 9 || raw[0] != 0x38 || raw[5] != 0xF9 || raw[6] != 0x02 || raw[8] != 0x11)
            return false;
        if (!GensFamilyProtocol.TryReadReply(raw, out GensFamilyProtocol.Reply reply))
        {
            _log.Warn($"[Gens] malformed 0x11/02 reply ({raw.Length}B)");
            return true;
        }
        if (_clientListener?.TryGetSession(reply.Session, out ClientSession? session) != true || session is null)
            return true;
        var key = (session.Id, session.SessionToken);
        if (session.SessionToken == 0 || reply.SessionToken != session.SessionToken
            || !string.Equals(session.AccountId, reply.AccountId, StringComparison.Ordinal)
            || !string.Equals(session.CharacterName, reply.CharacterName, StringComparison.Ordinal))
            return true;
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame() || session.SessionToken != reply.SessionToken
                || !string.Equals(session.AccountId, reply.AccountId, StringComparison.Ordinal)
                || !string.Equals(session.CharacterName, reply.CharacterName, StringComparison.Ordinal)
                || !_gensFamilyPending.TryGetValue(key, out _)
                || !_gensFamilyPending.TryRemove(key, out _)
                || _objectTable?.GetUser(session.Id) is not { } entity) return true;
            entity.TrySet("GensFamily", reply.Result == 0 ? reply.Family : 0);
            _log.Info($"[Gens] session={session.Id} family={(reply.Result == 0 ? reply.Family : 0)} result={reply.Result}");
        }
        return true;
    }

    /// <summary>
    /// Called for client chat prefixes @, @@, @&gt; and $. Guild traffic follows the real
    /// S21 DS routes (0x50/0x51 relay and 0x38 notice update); $ stays GS-local.
    /// </summary>
    private void HandleGuildChat(ClientSession session, GameObject issuer, ChatProtocol.Message message)
    {
        if (message.Prefix == '$')
        {
            BroadcastGensChat(session, issuer, message);
            return;
        }

        if (message.Prefix != '@' || !TryGetSessionGuild(session, out GuildEntry? guild) || guild is null)
            return;

        ReadOnlySpan<byte> text = message.Text;
        if (text.Length > 1 && text[1] == (byte)'>')
        {
            ReadOnlySpan<byte> notice = text[2..];
            if (!string.Equals(guild.MasterName, session.CharacterName, StringComparison.Ordinal)
                || notice.Length > 57)
                return;
            byte[] request = GuildChatProtocol.BuildNotice(guild.Name, notice);
            if (!_upstreams.TryGetValue("DataServer", out var noticeDs) || !noticeDs.TrySendToUpstream(request))
                _log.Warn($"[GuildChat] @> submission failed for guild='{guild.Name}'");
            return;
        }

        bool union = text.Length > 1 && text[1] == (byte)'@';
        int groupNumber = union ? guild.Union : guild.Number;
        if (groupNumber <= 0)
            return;
        byte tag = union ? (byte)0x51 : (byte)0x50;
        byte[] frame = GuildChatProtocol.BuildRelay(tag, groupNumber, session.CharacterName!, text);
        if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.TrySendToUpstream(frame))
            _log.Warn($"[GuildChat] {(union ? "@@" : "@")} submission failed for '{session.CharacterName}' group={groupNumber}");
    }

    /// <summary>Consume DS's pure 88B relay replies and 79B persisted guild notice broadcasts.</summary>
    private bool TryHandleGuildChatDataServerReply(byte[] raw)
    {
        if (raw.Length < 10 || raw[0] != 0x38 || raw[5] != 0xF9 || raw[6] != 0 || raw[8] != 0xE0
            || raw[7] is not (0x38 or 0x50 or 0x51)) return false;

        if (raw[7] is 0x50 or 0x51)
        {
            if (!GuildChatProtocol.TryReadRelay(raw, out byte tag, out int groupNumber,
                    out string sender, out byte[] text))
            {
                _log.Warn($"[GuildChat] malformed DS relay tag=0x{raw[7]:X2} length={raw.Length}");
                return true;
            }
            byte[] clientFrame = ChatProtocol.Build(sender, text);
            foreach (int id in _clientListener?.SessionIds.Distinct() ?? [])
            {
                if (!_clientListener!.TryGetSession(id, out ClientSession? recipient) || recipient is null) continue;
                lock (recipient.ActionSync)
                {
                    if (recipient.IsClosing || !recipient.CanActInGame()
                        || _objectTable?.GetUser(id) is not { } target
                        || !IsGuildRelayRecipient(target, tag, groupNumber)
                        || ChatProtocol.HasBlocked(target, sender)) continue;
                    _ = SendToClientAsync(recipient, clientFrame);
                }
            }
            return true;
        }

        if (!GuildChatProtocol.TryReadNotice(raw, out string guildName, out byte[] notice))
        {
            _log.Warn($"[GuildChat] malformed DS notice length={raw.Length}");
            return true;
        }
        if (!Guilds.TryGetGuildByName(guildName, out GuildEntry? guild) || guild is null)
            return true;
        string noticeText = NoticeProtocol.ReadText(notice);
        Guilds.UpdateGuildNotice(guildName, noticeText);
        byte[] noticeFrame = GmCommandProtocol.BuildNoticeFrame(noticeText, 2);
        foreach (int id in _clientListener?.SessionIds.Distinct() ?? [])
        {
            if (!_clientListener!.TryGetSession(id, out ClientSession? recipient) || recipient is null) continue;
            lock (recipient.ActionSync)
            {
                if (recipient.IsClosing || !recipient.CanActInGame()
                    || _objectTable?.GetUser(id) is not { } target
                    || !Guilds.TryGetBinding((ushort)id, out GuildPlayerBinding binding)
                    || binding.GuildNumber != guild.Number) continue;
                _ = SendToClientAsync(recipient, noticeFrame);
            }
        }
        return true;
    }

    private void BroadcastGensChat(ClientSession issuerSession, GameObject issuer, ChatProtocol.Message message)
    {
        int family = GetGoInt(issuer, "GensFamily");
        if (family == 0) return;
        byte[] frame = ChatProtocol.Build(issuerSession.CharacterName!, message.Text);
        foreach (int id in _clientListener?.SessionIds.Distinct() ?? [])
        {
            if (!_clientListener!.TryGetSession(id, out ClientSession? recipient) || recipient is null) continue;
            lock (recipient.ActionSync)
            {
                if (recipient.IsClosing || !recipient.CanActInGame()
                    || _objectTable?.GetUser(id) is not { } target
                    || GetGoInt(target, "GensFamily") != family
                    || ChatProtocol.HasBlocked(target, message.Sender)) continue;
                _ = SendToClientAsync(recipient, frame);
            }
        }
    }

    private bool TryGetSessionGuild(ClientSession session, out GuildEntry? guild)
    {
        guild = null;
        if (session.CharacterName is not { Length: > 0 } characterName
            || session.Id is < 0 or > ushort.MaxValue
            || !Guilds.TryGetBinding((ushort)session.Id, out GuildPlayerBinding binding)
            || !Guilds.TryGetGuildByNumber(binding.GuildNumber, out GuildEntry found)
            || !found.Members.Contains(characterName, StringComparer.Ordinal)) return false;
        guild = found;
        return true;
    }

    private bool IsGuildRelayRecipient(GameObject recipient, byte tag, int groupNumber)
    {
        if (!Guilds.TryGetBinding((ushort)recipient.Index, out GuildPlayerBinding binding)
            || binding.GuildNumber <= 0
            || !Guilds.TryGetGuildByNumber(binding.GuildNumber, out GuildEntry? guild)
            || guild is null) return false;
        return tag == 0x50 ? guild.Number == groupNumber : guild.Union == groupNumber;
    }
}
