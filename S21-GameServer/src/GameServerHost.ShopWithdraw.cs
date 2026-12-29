using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record ShopWithdrawalItem(int Slot, byte[] ItemInfo, ushort ItemId);

    private sealed class ShopWithdrawalFlow
    {
        public required ClientSession Session { get; init; }
        public required long SessionToken { get; init; }
        public required string Account { get; init; }
        public required string CharacterName { get; init; }
        public required long AccountIndex { get; init; }
        public required long CharacterIndex { get; init; }
        public required int ShopSlot { get; init; }
        public required List<ShopWithdrawalItem> Items { get; init; }
        public required Action<bool, string?> Completed { get; init; }
        public required string RecoveryPath { get; init; }
        public readonly List<ShopWithdrawalAck> Acks = [];
        public int NextItem;
        public int CompletionCalled;
        public bool TimeoutLogged;
    }

    private sealed record ShopWithdrawalAck(
        int Slot,
        uint Echo,
        string State,
        string? Reason,
        string RequestHex,
        string? ReplyHex);

    private sealed record PendingShopWithdrawalItem(
        ShopWithdrawalFlow Flow,
        ShopWithdrawalItem Item,
        uint Echo,
        byte[] Request);

    private sealed record ShopWithdrawalRecovery(
        string State,
        int SessionId,
        long SessionToken,
        string Account,
        string CharacterName,
        long AccountIndex,
        long CharacterIndex,
        int ShopSlot,
        DateTimeOffset UpdatedAtUtc,
    string? Reason,
        ShopWithdrawalAck[] Items);

    private readonly ConcurrentDictionary<int, ShopWithdrawalFlow> _shopWithdrawalFlows = new();
    private readonly ConcurrentDictionary<uint, PendingShopWithdrawalItem> _shopWithdrawalReplies = new();
    private long _shopWithdrawalEcho;

    /// <summary>
    /// D2 already removed the shop row when this is called. Persist a journal before each
    /// DataServer write, issue one E5/03 item at a time, and complete only after every 80B
    /// response confirms the matching item. Unknown writes remain pending and are never retried.
    /// </summary>
    private void StartShopWithdrawalDelivery(
        ClientSession session,
        byte[] shelfBlock,
        Action<bool, string?> completion)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(shelfBlock);
        ArgumentNullException.ThrowIfNull(completion);

        if (shelfBlock.Length != 800 || string.IsNullOrWhiteSpace(session.AccountId)
            || string.IsNullOrWhiteSpace(session.CharacterName) || session.JoinAccountIndex < 0
            || !TryGetSelectedShopCharacterIndex(session, out long characterIndex))
        {
            completion(false, "withdrawal identity or 800-byte cached shelf record is invalid");
            return;
        }

        int shopSlot = BinaryPrimitives.ReadInt32LittleEndian(shelfBlock);
        if ((uint)shopSlot >= 20)
        {
            completion(false, "withdrawal record has an invalid shop slot");
            return;
        }

        var items = new List<ShopWithdrawalItem>(5);
        for (int i = 0; i < 5; i++)
        {
            ReadOnlySpan<byte> item = shelfBlock.AsSpan(4 + 25 * i, 25);
            if (ItemRecordDecoder.IsEmptyRecord(item)) continue;
            ushort itemId = ItemRecordDecoder.DecodeItemIndex(item);
            if (itemId > ItemRecordDecoder.ItemIndexMax)
            {
                completion(false, $"withdrawal record item {i} has an invalid item ID");
                return;
            }
            items.Add(new(i, item.ToArray(), itemId));
        }

        if (items.Count == 0)
        {
            // D2 cannot normally be built for an empty slot. Treat an empty record as a
            // completed no-op instead of inventing a Gremory write.
            completion(true, null);
            return;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string recoveryDirectory = Path.Combine(AppContext.BaseDirectory, "ShopWithdrawalRecovery");
        string recoveryPath = Path.Combine(recoveryDirectory,
            $"withdraw-{session.Id}-{Interlocked.Read(ref _shopWithdrawalEcho) + 1}-{Guid.NewGuid():N}.json");
        var flow = new ShopWithdrawalFlow
        {
            Session = session,
            SessionToken = session.SessionToken,
            Account = session.AccountId!,
            CharacterName = session.CharacterName!,
            AccountIndex = session.JoinAccountIndex,
            CharacterIndex = characterIndex,
            ShopSlot = shopSlot,
            Items = items,
            Completed = completion,
            RecoveryPath = recoveryPath,
        };

        if (!_shopWithdrawalFlows.TryAdd(session.Id, flow))
        {
            completion(false, "another withdrawal delivery is already active for this session");
            return;
        }

        try
        {
            Directory.CreateDirectory(recoveryDirectory);
            PersistShopWithdrawal(flow, "Preparing", null);
        }
        catch (Exception ex)
        {
            _shopWithdrawalFlows.TryRemove(new KeyValuePair<int, ShopWithdrawalFlow>(session.Id, flow));
            _log.Warn($"[ShopWithdraw] cannot create recovery journal for session {session.Id}: {ex.Message}");
            completion(false, "recovery journal could not be written; no Gremory item was submitted");
            return;
        }

        SendNextShopWithdrawalItem(flow);
    }

    private bool TryHandleShopWithdrawalDataServerReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header is not { Marker: 0x38, Head: 0xE5, SubHead: 0x03 } || raw.Length != 80) return false;
        uint echo = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(12, 4));
        if (!_shopWithdrawalReplies.TryRemove(echo, out PendingShopWithdrawalItem? pending)) return false;

        ShopWithdrawalFlow flow = pending.Flow;
        string? error = ValidateShopWithdrawalReply(raw, pending);
        flow.Acks.Add(new(
            pending.Item.Slot,
            echo,
            error is null ? "Acknowledged" : "Rejected",
            error,
            Convert.ToHexString(pending.Request),
            Convert.ToHexString(raw)));

        try
        {
            PersistShopWithdrawal(flow, error is null ? "InProgress" : "ExplicitFailure", error);
        }
        catch (Exception ex)
        {
            string journalError = $"DataServer replied, but recovery journal update failed: {ex.Message}";
            _log.Warn($"[ShopWithdraw] {journalError}; session={flow.Session.Id} echo={echo}");
            FinishShopWithdrawal(flow, false, journalError);
            return true;
        }

        if (error is not null)
        {
            _log.Warn($"[ShopWithdraw] DS E5/03 rejected slot={pending.Item.Slot} echo={echo}: {error}");
            FinishShopWithdrawal(flow, false, error);
            return true;
        }

        // The DS acknowledgement proves this item exists in Gremory. Deliver its
        // historical client notice before completing the withdrawal (or submitting the
        // next item), so the client UI reflects each durable insertion.
        try
        {
            byte[] notice = PersonalShopProtocol.BuildShopGremoryAddNotice(
                raw[24], raw[25], raw[26], raw.AsSpan(27, 25),
                BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(56, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(72, 4)));
            if (notice.Length != 52)
            {
                string noticeError = "DataServer success could not be represented as a native Gremory notice";
                _log.Warn($"[ShopWithdraw] {noticeError}; session={flow.Session.Id} echo={echo}");
                FinishShopWithdrawal(flow, false, noticeError);
                return true;
            }

            if (_clientListener is not null
                && _clientListener.TryGetSession(flow.Session.Id, out ClientSession? current)
                && current is not null && ReferenceEquals(current, flow.Session)
                && current.SessionToken == flow.SessionToken && !current.IsClosing
                && current.JoinAccountIndex == flow.AccountIndex
                && string.Equals(current.AccountId, flow.Account, StringComparison.Ordinal)
                && string.Equals(current.CharacterName, flow.CharacterName, StringComparison.Ordinal))
            {
                _ = SendToClientAsync(current, notice);
            }
        }
        catch (Exception ex)
        {
            // Keep the confirmed item and its reply in the recovery journal. We must not
            // mark the whole withdrawal successful if the client notice could not be built.
            string noticeError = $"Gremory item was stored, but its client notice could not be forwarded: {ex.Message}";
            _log.Warn($"[ShopWithdraw] {noticeError}; session={flow.Session.Id} echo={echo}");
            FinishShopWithdrawal(flow, false, noticeError);
            return true;
        }

        flow.NextItem++;
        if (flow.NextItem == flow.Items.Count)
        {
            PersistCompletedShopWithdrawal(flow);
            FinishShopWithdrawal(flow, true, null);
            return true;
        }

        SendNextShopWithdrawalItem(flow);
        return true;
    }

    private void SendNextShopWithdrawalItem(ShopWithdrawalFlow flow)
    {
        if (Volatile.Read(ref flow.CompletionCalled) != 0) return;
        if (flow.NextItem >= flow.Items.Count)
        {
            FinishShopWithdrawal(flow, true, null);
            return;
        }

        uint echo = NextShopWithdrawalEcho();
        ShopWithdrawalItem item = flow.Items[flow.NextItem];
        byte[] request = BuildShopWithdrawalAddItemRequest(
            echo, flow.Account, flow.CharacterName, item.ItemInfo, item.ItemId,
            flow.AccountIndex, flow.CharacterIndex, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var pending = new PendingShopWithdrawalItem(flow, item, echo, request);
        if (!_shopWithdrawalReplies.TryAdd(echo, pending))
        {
            FinishShopWithdrawal(flow, false, "unable to reserve a unique DataServer echo");
            return;
        }

        flow.Acks.Add(new(item.Slot, echo, "SubmittedUnknown", null, Convert.ToHexString(request), null));
        try
        {
            PersistShopWithdrawal(flow, "WriteInFlight", null);
        }
        catch (Exception ex)
        {
            _shopWithdrawalReplies.TryRemove(echo, out _);
            flow.Acks[^1] = flow.Acks[^1] with { State = "NotSubmitted", Reason = ex.Message };
            _log.Warn($"[ShopWithdraw] cannot journal before DS write; session={flow.Session.Id}: {ex.Message}");
            FinishShopWithdrawal(flow, false, "recovery journal could not be written; item was not submitted");
            return;
        }

        UpstreamConnection? dataServer = _upstreams.TryGetValue("DataServer", out UpstreamConnection? upstream)
            ? upstream : null;
        if (!TrySubmitDataServerFrame(dataServer, request))
        {
            _shopWithdrawalReplies.TryRemove(echo, out _);
            flow.Acks[^1] = flow.Acks[^1] with { State = "NotSubmitted", Reason = "DataServer is disconnected" };
            try { PersistShopWithdrawal(flow, "SubmitFailed", "DataServer is disconnected"); }
            catch (Exception ex) { _log.Warn($"[ShopWithdraw] submit-failure journal failed: {ex.Message}"); }
            FinishShopWithdrawal(flow, false, "DataServer is disconnected; item was not submitted");
            return;
        }

        _log.Info($"[ShopWithdraw] submitted E5/03 session={flow.Session.Id} slot={item.Slot} item={item.ItemId} echo={echo}");
        _ = WatchShopWithdrawalReplyAsync(pending);
    }

    private async Task WatchShopWithdrawalReplyAsync(PendingShopWithdrawalItem pending)
    {
        await Task.Delay(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        if (!_shopWithdrawalReplies.TryGetValue(pending.Echo, out PendingShopWithdrawalItem? current)
            || !ReferenceEquals(current, pending)) return;

        ShopWithdrawalFlow flow = pending.Flow;
        if (!flow.TimeoutLogged)
        {
            flow.TimeoutLogged = true;
            const string message = "DataServer E5/03 reply timed out; write outcome is unknown and was not retried";
            try { PersistShopWithdrawal(flow, "OutcomeUnknown", message); }
            catch (Exception ex) { _log.Warn($"[ShopWithdraw] timeout journal failed: {ex.Message}"); }
            _log.Warn($"[ShopWithdraw] {message}; session={flow.Session.Id} slot={pending.Item.Slot} echo={pending.Echo}");
        }
        // Keep the echo and flow registered. A late response can still safely complete the
        // delivery, while a restart/retry must never blindly duplicate this uncertain write.
    }

    private void PersistCompletedShopWithdrawal(ShopWithdrawalFlow flow)
    {
        try
        {
            PersistShopWithdrawal(flow, "Delivered", null);
        }
        catch (Exception ex)
        {
            // Every item has an affirmative DS ACK, so no write is uncertain. Still refuse
            // the client ACK when the requested local audit receipt cannot be persisted.
            _log.Warn($"[ShopWithdraw] all DS ACKs arrived but receipt write failed; session={flow.Session.Id}: {ex.Message}");
            FinishShopWithdrawal(flow, false, "all items reached Gremory, but the delivery receipt could not be saved");
            return;
        }
    }

    private void PersistShopWithdrawal(ShopWithdrawalFlow flow, string state, string? reason)
    {
        var record = new ShopWithdrawalRecovery(
            state,
            flow.Session.Id,
            flow.SessionToken,
            flow.Account,
            flow.CharacterName,
            flow.AccountIndex,
            flow.CharacterIndex,
            flow.ShopSlot,
            DateTimeOffset.UtcNow,
            reason,
            flow.Acks.ToArray());
        string json = JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true });
        string temporary = flow.RecoveryPath + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, flow.RecoveryPath, overwrite: true);
    }

    private void FinishShopWithdrawal(ShopWithdrawalFlow flow, bool success, string? reason)
    {
        if (Interlocked.Exchange(ref flow.CompletionCalled, 1) != 0) return;
        if (success)
        {
            _shopWithdrawalFlows.TryRemove(new KeyValuePair<int, ShopWithdrawalFlow>(flow.Session.Id, flow));
        }
        else
        {
            // D2 may be replayed while the shop-delete pending entry is retained for
            // recovery. Keep this session fence after partial/uncertain delivery so the
            // same item is never blindly submitted to Gremory a second time.
            try { PersistShopWithdrawal(flow, "RecoveryRequired", reason); }
            catch (Exception ex) { _log.Warn($"[ShopWithdraw] recovery-fence journal update failed: {ex.Message}"); }
        }
        try { flow.Completed(success, reason); }
        catch (Exception ex) { _log.Warn($"[ShopWithdraw] completion callback failed: {ex.Message}"); }
    }

    private uint NextShopWithdrawalEcho()
    {
        while (true)
        {
            uint echo = unchecked((uint)Interlocked.Increment(ref _shopWithdrawalEcho));
            if (echo != 0 && !_shopWithdrawalReplies.ContainsKey(echo)) return echo;
        }
    }

    internal static byte[] BuildShopWithdrawalAddItemRequest(
        uint echo,
        string account,
        string characterName,
        ReadOnlySpan<byte> itemInfo,
        ushort itemId,
        long accountIndex,
        long characterIndex,
        long receiveTime)
    {
        if (echo == 0 || string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(characterName)
            || itemInfo.Length != 25 || accountIndex < 0 || characterIndex < 0)
            throw new ArgumentException("Invalid shop-withdrawal Gremory request fields.");

        byte[] request = new byte[120];
        request[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1, 4), request.Length);
        request[5] = 0xF9;
        request[6] = 0x03;
        request[8] = 0xE5;
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(12, 4), echo);
        GameProtocol.WriteFixedString(request.AsSpan(16, 11), account);
        GameProtocol.WriteFixedString(request.AsSpan(27, 11), characterName);
        request[38] = 0; // Do not mint a new item serial for a returned shop item.
        request[40] = 4; // Gremory storage type used by native personal-shop withdrawals.
        request[41] = 0; // RewardSource=0, matching sub_140019F30.
        itemInfo.CopyTo(request.AsSpan(43, 25));
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(68, 2), itemId);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(72, 4), 0);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(88, 8), receiveTime);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(96, 8), checked(receiveTime + 604800));
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(104, 8), accountIndex);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(112, 8), characterIndex);
        return request;
    }

    private static string? ValidateShopWithdrawalReply(
        ReadOnlySpan<byte> reply,
        PendingShopWithdrawalItem pending)
    {
        if (reply.Length != 80 || reply[0] != 0x38 || reply[5] != 0xF9 || reply[6] != 0x03 || reply[8] != 0xE5
            || BinaryPrimitives.ReadUInt32LittleEndian(reply.Slice(12, 4)) != pending.Echo)
            return "reply envelope or echo does not match the submitted item";
        if (reply[16] != 0) return $"DataServer reported E5/03 failure code {reply[16]}";
        if (reply[17] != 0 || reply[24] != 4 || reply[25] != 0
            || !reply.Slice(27, 25).SequenceEqual(pending.Item.ItemInfo)
            || BinaryPrimitives.ReadInt32LittleEndian(reply.Slice(52, 4)) != 0
            || BinaryPrimitives.ReadInt32LittleEndian(reply.Slice(56, 4)) < 0)
            return "success reply does not echo the requested Gremory item/storage fields";
        return null;
    }
}
