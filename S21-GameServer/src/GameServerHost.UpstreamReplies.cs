namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// Submit a fire-and-forget DataServer frame and preserve the transport's actual
    /// submission result for callers such as the Lua warehouse penalty hook.  The
    /// 0x05/0x40 request has no DataServer acknowledgement, so this is a socket result,
    /// not a persistence result.
    /// </summary>
    internal static bool TrySubmitDataServerFrame(UpstreamConnection? upstream, byte[] frame)
        => upstream is { Connected: true } && upstream.TrySendToUpstream(frame);

    private long _friendRepliesForwarded;
    private long _friendRepliesRejected;
    private long _unhandledDataReplies;
    internal long UnhandledDataReplies => Interlocked.Read(ref _unhandledDataReplies);
    /// <summary>
    /// EXDS reply-built client frames accepted for dispatch (derived money notifications are
    /// intentionally excluded); socket delivery has no acknowledgement here.
    /// </summary>
    internal long FriendRepliesForwarded => Interlocked.Read(ref _friendRepliesForwarded);
    internal long FriendRepliesRejected => Interlocked.Read(ref _friendRepliesRejected);

    internal void OnEXDataServerFrame(string upstreamName, byte[] raw)
    {
        if (!string.Equals(upstreamName, "EXDataServer", StringComparison.Ordinal)
            || !UpstreamReplyProtocol.TryReadHeader(raw, out var header))
        {
            RejectFriendReply("invalid source or envelope", raw.Length);
            return;
        }
        // Registration acknowledgements are upstream control frames, not client replies.
        if (header is { Marker: 0xC1, Head: 0x00 } && raw.Length == 4)
        {
            _log.Info($"[EXDataReply] registration result={raw[3]}");
            if (raw[3] == 1) { RestoreExPresence(); }
            return;
        }
        if (header.Head is 0x17 or 0x7C or 0xA4 or 0xBF)
        {
            if (!HandleExOuterReply(raw)) { _log.Warn($"[EXDataReply] rejected bare frame head=0x{header.Head:X2} size={raw.Length}"); }
            return;
        }
        if (!UpstreamReplyProtocol.TryUnwrapFriend(raw, out byte[] inner) || inner.Length < 6)
        {
            RejectFriendReply("unsupported channel or short identity", raw.Length);
            return;
        }
        // The erase answer (sub_14020B880 case 's') echoes the session number at [6..7]
        // - every other head carries it at [4..5].
        if (!UpstreamReplyProtocol.TryReadFriendIdentity(inner, out ushort index))
        {
            RejectFriendReply("short or invalid routing identity", raw.Length);
            return;
        }
        if (_clientListener is null || !_clientListener.TryGetSession(index, out ClientSession? session)
            || session is null)
        {
            RejectFriendReply($"unknown session={index}", raw.Length);
            return;
        }
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame() || string.IsNullOrEmpty(session.CharacterName)
                || !FriendReplyProtocol.TryParse(inner, (ushort)session.Id, session.CharacterName, out var reply))
            {
                RejectFriendReply($"unsupported payload or mismatched character for session={index}", raw.Length);
                return;
            }
            if (reply.Roster is { } roster && _objectTable?.GetUser(session.Id) is { } entity)
            {
                // sub_14020B880 case '`': reset m_FriendServerOnline and retain the raw
                // server byte as m_nServerChannel (FF is the signed sentinel -1).
                entity.TrySet("m_FriendServerOnline", (byte)(roster.FriendServerOnline ? 1 : 0));
                entity.TrySet("m_nServerChannel", roster.ServerChannel);
            }
            bool chargeMail = reply.Kind == FriendReplyKind.MailSendResult
                && reply.MailSend is { Result: 1 }
                && reply.ClientFrames.Count > 0
                && session.Money >= FriendProtocol.MailSendFee;

            foreach (byte[] _ in reply.ClientFrames)
            {
                Interlocked.Increment(ref _friendRepliesForwarded);
            }

            if (chargeMail)
            {
                // Native D460 queues C1 08 41 first, then deducts Money@+216 and calls
                // sub_14041FAD0. Serialize both frames so the 22-byte currency refresh can
                // never overtake the success result. The counter above counts only frames
                // built from the EXDS reply, not this derived notification.
                long before = session.Money;
                long after = before - FriendProtocol.MailSendFee;
                session.Money = after;
                if (session.Attributes is { } attributes)
                {
                    attributes.Money = after;
                }

                ResolveUserObject(session)?.TrySet("Money", after);
                _log.Info(
                    $"[EXDataReply] [{session.CharacterName}] (Mail) Pay Money : {before} - " +
                    $"{FriendProtocol.MailSendFee} = {after}");

                byte[][] orderedFrames = reply.ClientFrames
                    .Append(QuestProtocol.BuildMoneyUpdateFrame((uint)after))
                    .ToArray();
                SendToClientInOrder(session, orderedFrames);
            }
            else
            {
                foreach (byte[] frame in reply.ClientFrames)
                {
                    _ = SendToClientAsync(session, frame);
                }
            }
        }
    }

    private void RejectFriendReply(string reason, int length)
    {
        Interlocked.Increment(ref _friendRepliesRejected);
        _log.Warn($"[EXDataReply] ignored {length}B: {reason}");
    }
}
