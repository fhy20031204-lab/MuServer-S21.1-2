using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Text;
using System.Diagnostics;
using MuServer.Protocol;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private const int BanChatTimeOffset = 4676;
    private const int BanPostTimeOffset = 4680;
    // CharacterIndex exists in the DS select reply but is not currently modeled on ClientSession.
    // Key by session instance and token so a reused slot cannot inherit the prior character value.
    private readonly ConcurrentDictionary<(int Session, long Token), long> _blockChatCharacterIndexes = new();
    private readonly ConcurrentDictionary<(int Session, long Token), string> _blockChatPending = new();
    private readonly ConcurrentDictionary<(int Session, long Token, int Offset), long> _chatBanDeadlines = new();
    private readonly ConcurrentDictionary<(int Session, long Token), string> _multiPostPending = new();

    /// <summary>
    /// Call from the successful 0x04 select-reply path while raw still refers to the DS reply.
    /// The only confirmed source is i64 CharacterIndex at CharacterWireLayout.CharacterIndex ([9144..9151]).
    /// </summary>
    internal void RememberBlockChatCharacterIndex(ClientSession session, ReadOnlySpan<byte> selectReply)
    {
        if (selectReply.Length < CharacterWireLayout.CharacterIndex + sizeof(long)
            || session.State != SessionState.InGame || session.IsClosing || session.CharacterName is null)
            return;
        ResetChatDataServerCharacterState(session);
        long index = BinaryPrimitives.ReadInt64LittleEndian(selectReply.Slice(CharacterWireLayout.CharacterIndex, 8));
        var key = (session.Id, session.SessionToken);
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame) return;
            if (index == -1) _blockChatCharacterIndexes.TryRemove(key, out _);
            else
            {
                _blockChatCharacterIndexes[key] = index;
                _blockChatPending[key] = session.CharacterName;
            }
        }
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            _blockChatPending.TryRemove(key, out _);
            _log.Warn($"[BlockChat] session {session.Id}: cannot query DS list; DataServer is disconnected");
            return;
        }

        if (index != -1)
        {
            byte[] request = ChatDataServerProtocol.BuildBlockChatReadRequest(session.Id, session.CharacterName, index);
            if (!ds.TrySendToUpstream(request))
            {
                _blockChatPending.TryRemove((session.Id, session.SessionToken), out _);
                _log.Warn($"[BlockChat] session {session.Id}: 0xE9/00 list query was not sent");
            }
        }
        _multiPostPending[(session.Id, session.SessionToken)] = session.CharacterName;
        byte[] multiPostRequest = ChatDataServerProtocol.BuildMultiPostReadRequest(session.Id, session.CharacterName);
        if (!ds.TrySendToUpstream(multiPostRequest))
        {
            _multiPostPending.TryRemove((session.Id, session.SessionToken), out _);
            _log.Warn($"[MultiPost] session {session.Id}: 0xFD/22 list query was not sent");
        }
    }

    /// <summary>
    /// 选角回帧里的 <c>CharacterIndex</c>（唯一已证来源，见 <see cref="RememberBlockChatCharacterIndex"/>）。
    /// <para>★ G-40：凡是要按「角色」取键的腿都必须走这里 —— <c>session.Id</c> 是会话槽号，不是角色索引。</para>
    /// </summary>
    internal bool TryGetSelectedCharacterIndex(ClientSession session, out long characterIndex)
    {
        characterIndex = -1;
        return _blockChatCharacterIndexes.TryGetValue((session.Id, session.SessionToken), out characterIndex)
            && characterIndex >= 0;
    }

    /// <summary>Remove all per-character auxiliary chat state on disconnect before a slot/token can be reused.</summary>
    internal void ForgetChatDataServerState(ClientSession session)
    {
        ResetChatDataServerCharacterState(session);
    }

    private void ResetChatDataServerCharacterState(ClientSession session)
    {
        var key = (session.Id, session.SessionToken);
        _blockChatCharacterIndexes.TryRemove(key, out _);
        _blockChatPending.TryRemove(key, out _);
        _multiPostPending.TryRemove(key, out _);
        _chatBanDeadlines.TryRemove((session.Id, session.SessionToken, BanChatTimeOffset), out _);
        _chatBanDeadlines.TryRemove((session.Id, session.SessionToken, BanPostTimeOffset), out _);
        GameObject? go = _objectTable?.GetUser(session.Id);
        if (go is null || !ReferenceEquals(go.Session, session)) return;
        lock (session.ActionSync)
        {
            go.Shadow(GameObjectProperties.ClientBlockChatShadowOffset).Slice(0, 20 * 13).Clear();
            go.Shadow(GameObjectProperties.MultiPostShadowOffset).Slice(0, 300).Clear();
            go.TrySet("BanChatTime", 0u);
            go.TrySet("BanPostTime", 0u);
            go.TrySet("InAutoPost", false);
        }
    }

    /// <summary>
    /// DS reply hook for FD ban timer pushes and E9 block-list replies. The native ban push contains only a slot id and timer;
    /// it has no account, character name, token or request nonce to validate. We therefore require
    /// the slot to be a live in-game player with a bound character and document that the trusted
    /// DS TCP stream/order is the remaining provenance boundary.
    /// </summary>
    internal bool TryHandleChatDataServerReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head == 0xFD && header.SubHead is 0x08 or 0x09)
        {
            if (!ChatDataServerProtocol.TryParseBanTimerReply(raw, out var reply)
                || _clientListener is null
                || !_clientListener.TryGetSession(reply.Session, out ClientSession? session)
                || session is null
                || session.IsClosing
                || session.State != SessionState.InGame
                || session.CharacterName is null)
            {
                _log.Warn($"[ChatDS] rejected FD/{header.SubHead:X2} timer push: invalid frame or inactive session");
                return true;
            }

            GameObject? go = _objectTable?.GetUser(session.Id);
            if (go is null || !ReferenceEquals(go.Session, session))
            {
                _log.Warn($"[ChatDS] rejected FD/{reply.SubHead:X2} timer push for stale session slot {reply.Session}");
                return true;
            }

            string property = reply.SubHead == 0x08 ? "BanChatTime" : "BanPostTime";
            (int Session, long Token, int Offset) timerKey = (session.Id, session.SessionToken,
                reply.SubHead == 0x08 ? BanChatTimeOffset : BanPostTimeOffset);
            lock (session.ActionSync)
            {
                if (session.IsClosing || session.State != SessionState.InGame || !ReferenceEquals(go.Session, session))
                    return true;
                if (!go.TrySet(property, reply.BanTime <= 0 ? 0u : unchecked((uint)reply.BanTime)))
                {
                    _log.Warn($"[ChatDS] could not apply {property}={reply.BanTime} to session {session.Id}");
                    return true;
                }
                if (reply.BanTime <= 0) _chatBanDeadlines.TryRemove(timerKey, out _);
                else _chatBanDeadlines[timerKey] = Stopwatch.GetTimestamp() + (long)reply.BanTime * Stopwatch.Frequency;
            }

            _log.Info($"[ChatDS] session {session.Id} {property}={reply.BanTime} (FD/{reply.SubHead:X2})");
            return true;
        }

        if (header.Head == 0xE9 && header.SubHead == 0x00)
        {
            if (!ChatDataServerProtocol.TryParseBlockChatReply(raw, out var reply)
                || reply.Session < 0
                || _clientListener is null
                || !_clientListener.TryGetSession(reply.Session, out ClientSession? session)
                || session is null
                || session.IsClosing
                || !session.CanActInGame()
                || session.CharacterName is null
                || !_blockChatCharacterIndexes.ContainsKey((session.Id, session.SessionToken)))
            {
                _log.Warn("[BlockChat] rejected E9/00 list reply: invalid frame, slot or inactive character");
                return true;
            }

            GameObject? go = _objectTable?.GetUser(session.Id);
            if (go is null || !ReferenceEquals(go.Session, session))
            {
                _log.Warn($"[BlockChat] rejected E9/00 list reply for stale slot {reply.Session}");
                return true;
            }

            byte[]? clientList = null;
            Span<byte> slots = go.Shadow(GameObjectProperties.ClientBlockChatShadowOffset).Slice(0, 20 * 13);
            bool matchingPendingRead;
            lock (session.ActionSync)
            {
                matchingPendingRead = !session.IsClosing && session.State == SessionState.InGame
                    && ReferenceEquals(go.Session, session)
                    && _blockChatPending.TryRemove((session.Id, session.SessionToken), out string? requestedName)
                    && string.Equals(requestedName, session.CharacterName, StringComparison.Ordinal);
                if (matchingPendingRead)
                {
                    slots.Clear();
                    var seen = new bool[20];
                    foreach (byte[] row in reply.Rows)
                    {
                        if (row.Length != 12 || row[0] >= 20 || seen[row[0]]) continue;
                        int offset = row[0] * 13;
                        slots[offset] = 1;
                        slots[offset + 1] = row[0];
                        row.AsSpan(1, 11).CopyTo(slots.Slice(offset + 2, 11));
                        seen[row[0]] = true;
                    }
                    clientList = ChatDataServerProtocol.BuildBlockChatClientList(slots, 0, 1);
                }
            }

            if (!matchingPendingRead)
            {
                _log.Warn("[BlockChat] rejected E9/00 list reply: no matching pending read for this character");
                return true;
            }

            if (clientList is not null)
                _ = SendToClientAsync(session, clientList, marker: 0xC2);
            _log.Info($"[BlockChat] session {session.Id}: DS list loaded ({reply.Rows.Count} row(s))");
            return true;
        }

        if (header.Head == 0xFD && header.SubHead == 0x22)
        {
            if (!ChatDataServerProtocol.TryParseMultiPostReply(raw, out var reply)
                || reply.Session < 0
                || _clientListener is null
                || !_clientListener.TryGetSession(reply.Session, out ClientSession? session)
                || session is null
                || session.IsClosing
                || !session.CanActInGame()
                || session.CharacterName is null
                || !_multiPostPending.TryRemove((session.Id, session.SessionToken), out string? requestedName)
                || !string.Equals(requestedName, session.CharacterName, StringComparison.Ordinal))
            {
                _log.Warn("[MultiPost] rejected FD/22 reply: invalid frame, slot or stale character");
                return true;
            }

            GameObject? go = _objectTable?.GetUser(session.Id);
            if (go is null || !ReferenceEquals(go.Session, session))
            {
                _log.Warn($"[MultiPost] rejected FD/22 reply for stale slot {reply.Session}");
                return true;
            }

            byte[] clientReply;
            Span<byte> cachedLists = go.Shadow(GameObjectProperties.MultiPostShadowOffset).Slice(0, 300);
            lock (session.ActionSync)
            {
                for (int i = 0; i < reply.Lists.Length; i++)
                    reply.Lists[i].AsSpan().CopyTo(cachedLists.Slice(i * 60, 60));
                if (!go.TrySet("InAutoPost", reply.Status == 1))
                {
                    _log.Warn($"[MultiPost] could not apply FD/22 status to session {session.Id}");
                    return true;
                }
                clientReply = ChatDataServerProtocol.BuildMultiPostClientReply(reply.Status, cachedLists);
            }

            _ = SendToClientAsync(session, clientReply, marker: 0xC2);
            _log.Info($"[MultiPost] session {session.Id}: FD/22 status=0x{reply.Status:X2} five lists loaded");
            return true;
        }

        return false;
    }

    /// <summary>Client CG 0x6E block add/delete, based on sub_1402CEA40/CEC70/CED80.</summary>
    internal bool TryHandleBlockChatClientFrame(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[0] != 0xC1 || frame[1] != frame.Length || frame[2] != 0x6E
            || frame[3] is not (0x01 or 0x02)) return false;

        if (!session.CanActInGame() || session.CharacterName is null
            || !_blockChatCharacterIndexes.TryGetValue((session.Id, session.SessionToken), out long characterIndex)
            || _blockChatPending.ContainsKey((session.Id, session.SessionToken))
            || _objectTable?.GetUser(session.Id) is not { } go
            || !ReferenceEquals(go.Session, session))
        {
            _log.Warn($"[BlockChat] session {session.Id}: rejected CG 6E/{frame[3]:X2}; character/index unavailable");
            return true;
        }

        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            _log.Warn($"[BlockChat] session {session.Id}: rejected CG 6E/{frame[3]:X2}; DataServer disconnected");
            return true;
        }

        Span<byte> slots = go.Shadow(GameObjectProperties.ClientBlockChatShadowOffset).Slice(0, 20 * 13);
        lock (session.ActionSync)
        {
            if (_blockChatPending.ContainsKey((session.Id, session.SessionToken)))
            {
                _log.Warn($"[BlockChat] session {session.Id}: rejected CG 6E/{frame[3]:X2}; initial list read is pending");
                return true;
            }
            if (frame[3] == 0x01)
            {
                if (frame.Length < 15)
                {
                    _log.Warn($"[BlockChat] session {session.Id}: truncated CG 6E/01 name");
                    return true;
                }
                ReadOnlySpan<byte> blockedName = frame.Slice(4, 11);
                int terminator = blockedName.IndexOf((byte)0);
                if (terminator <= 0)
                {
                    _log.Warn($"[BlockChat] session {session.Id}: malformed CG 6E/01 name");
                    return true;
                }

                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                string candidate = Encoding.GetEncoding("GBK").GetString(blockedName[..terminator]);
                int free = -1;
                for (int i = 0; i < 20; i++)
                {
                    ReadOnlySpan<byte> entry = slots.Slice(i * 13, 13);
                    if (entry[0] == 0) { if (free < 0) free = i; continue; }
                    int nameEnd = entry.Slice(2, 11).IndexOf((byte)0);
                    if (nameEnd < 0) nameEnd = 11;
                    string existing = Encoding.GetEncoding("GBK").GetString(entry.Slice(2, nameEnd));
                    if (string.Equals(candidate, existing, StringComparison.OrdinalIgnoreCase))
                    {
                        _ = SendToClientAsync(session, ChatDataServerProtocol.BuildBlockChatClientList(slots, 0, 0), marker: 0xC2);
                        return true;
                    }
                }
                if (free < 0)
                {
                    _ = SendToClientAsync(session, ChatDataServerProtocol.BuildBlockChatClientList(slots, 0, 0), marker: 0xC2);
                    return true;
                }


                byte[] request = ChatDataServerProtocol.BuildBlockChatInsertRequest(session.CharacterName, (byte)free, blockedName, characterIndex);
                Span<byte> target = slots.Slice(free * 13, 13);
                target.Clear();
                target[0] = 1;
                target[1] = (byte)free;
                blockedName.CopyTo(target[2..]);
                if (!ds.TrySendToUpstream(request))
                {
                    target.Clear();
                    _log.Warn($"[BlockChat] session {session.Id}: 0xE9/01 send failed; local insert rolled back");
                    return true;
                }


                _ = SendToClientAsync(session, ChatDataServerProtocol.BuildBlockChatClientList(slots, 2, 1), marker: 0xC2);
                return true;
            }

            if (frame.Length < 5)
            {
                _log.Warn($"[BlockChat] session {session.Id}: truncated CG 6E/02 index");
                return true;
            }
            byte index = frame[4];
            if (index >= 20)
            {
                _log.Warn($"[BlockChat] session {session.Id}: malformed CG 6E/02 index");
                return true;
            }

            Span<byte> targetDelete = slots.Slice(index * 13, 13);
            byte[] previous = targetDelete.ToArray();
            byte[] deleteRequest = ChatDataServerProtocol.BuildBlockChatDeleteRequest(session.CharacterName, index, characterIndex);
            targetDelete.Clear();
            if (!ds.TrySendToUpstream(deleteRequest))
            {
                previous.CopyTo(targetDelete);
                _log.Warn($"[BlockChat] session {session.Id}: 0xE9/02 send failed; local delete rolled back");
                return true;
            }

            _ = SendToClientAsync(session, ChatDataServerProtocol.BuildBlockChatClientList(slots, 1, 1), marker: 0xC2);
            return true;
        }
    }

    /// <summary>
    /// Expire only DS-originated ban values using the monotonic clock. The native ban command
    /// stores minutes × 60 at +4676/+4680; the GS-side property mirror is seconds remaining.
    /// </summary>
    internal void RefreshChatBanTimers(GameObject go)
    {
        ClientSession? session = go.Session;
        if (session is null) return;
        RefreshOne(BanChatTimeOffset, "BanChatTime");
        RefreshOne(BanPostTimeOffset, "BanPostTime");

        void RefreshOne(int offset, string property)
        {
            (int Session, long Token, int Offset) key = (session.Id, session.SessionToken, offset);
            lock (session.ActionSync)
            {
                if (session.IsClosing || session.State != SessionState.InGame || !ReferenceEquals(go.Session, session)
                    || !_chatBanDeadlines.TryGetValue(key, out long deadline)) return;
                long remainingTicks = deadline - Stopwatch.GetTimestamp();
                if (remainingTicks <= 0)
                {
                    go.TrySet(property, 0u);
                    _chatBanDeadlines.TryRemove(key, out _);
                    return;
                }

                uint seconds = (uint)Math.Ceiling(remainingTicks / (double)Stopwatch.Frequency);
                go.TrySet(property, seconds);
            }
        }
    }

}
