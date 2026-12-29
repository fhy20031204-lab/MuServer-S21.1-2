using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record PeriodicItemRead(ClientSession Session, string Account, string Character,
        ItemSlot[] Inventory, long Token, long Deadline, Dictionary<int, uint> Items);
    private readonly ConcurrentDictionary<ClientSession, PeriodicItemRead> _periodicItemReads = new();

    // Native sub_1402E2210: ordinary periodic inventory uses CashShopPeriodicItem (18/05),
    // independently of MuunPeriodItem (27/01). Padding is normalized to zero.
    private void RequestPeriodicItemTimes(ClientSession session)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame || session.Inventory is not { } inventory
                || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName))
            { _periodicItemReads.TryRemove(session, out _); return; }
            var items = new Dictionary<int, uint>();
            for (int i = 0; i < Math.Min(inventory.Length, InventoryLedger.SlotCount); i++)
                if (inventory[i].ItemIndex <= ItemRecordDecoder.ItemIndexMax
                    && inventory[i].Flag230 != 0 && inventory[i].Raw[231] == 0)
                    items.Add(i, inventory[i].Serial);
            if (items.Count == 0) { _periodicItemReads.TryRemove(session, out _); return; }
            var pending = new PeriodicItemRead(session, session.AccountId, session.CharacterName, inventory,
                Interlocked.Increment(ref _extensionReadToken), Environment.TickCount64 + 15_000, items);
            _periodicItemReads[session] = pending;
            byte[] query = GameProtocol.BuildDevsFrame(0x18, 5, new byte[30 + items.Count * 8]);
            BinaryPrimitives.WriteUInt16LittleEndian(query.AsSpan(10), checked((ushort)session.Id));
            GameProtocol.WriteFixedString(query.AsSpan(12, 11), pending.Account);
            BinaryPrimitives.WriteInt64LittleEndian(query.AsSpan(24), pending.Token);
            query[32] = checked((byte)items.Count);
            int row = 40;
            foreach ((int slot, uint serial) in items)
            {
                query[row] = (byte)slot;
                BinaryPrimitives.WriteUInt32LittleEndian(query.AsSpan(row + 4), serial);
                row += 8;
            }
            // Keep pending after a failed send/partial SQL reply; retry unresolved rows on the host tick.
            if (_upstreams.TryGetValue("DataServer", out var ds) && ds.Connected)
                _ = ds.TrySendToUpstream(query);
        }
    }

    // Native sub_1402E1D90: only an unchanged serial in an unresolved periodic slot may be populated.
    private bool TryHandlePeriodicItemReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0x18 || header.SubHead != 5) return false;
        if (header.Marker != 0x38 || raw.Length < 40 || raw[32] > InventoryLedger.SlotCount
            || raw.Length != 40 + raw[32] * 12) return true;
        int id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10));
        if (_clientListener?.TryGetSession(id, out var session) != true || session is null) return true;
        lock (session.ActionSync)
        {
            if (!_periodicItemReads.TryGetValue(session, out var pending) || session.IsClosing
                || session.State != SessionState.InGame || pending.Deadline < Environment.TickCount64
                || !ReferenceEquals(session.Inventory, pending.Inventory)
                || session.AccountId != pending.Account || session.CharacterName != pending.Character
                || GameProtocol.ReadFixedString(raw.AsSpan(12, 11)) != pending.Account
                || BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(24)) != pending.Token) return true;
            // Validate the entire envelope before changing any slot. DS may return a valid partial batch.
            var seen = new HashSet<int>();
            for (int row = 40; row < raw.Length; row += 12)
            {
                int slot = raw[row];
                uint serial = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(row + 4));
                if (!seen.Add(slot) || !pending.Items.TryGetValue(slot, out uint expected) || expected != serial)
                    return true;
            }
            for (int row = 40; row < raw.Length; row += 12)
            {
                int slot = raw[row];
                ItemSlot item = pending.Inventory[slot];
                if (item.ItemIndex > ItemRecordDecoder.ItemIndexMax || item.Serial != pending.Items[slot]
                    || item.Flag230 == 0 || item.Raw[231] != 0) continue;
                uint expiry = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(row + 8));
                item.SetByte(231, 1);
                item.SetDword(232, expiry);
                pending.Items.Remove(slot);
                _ = SendToClientAsync(session, ItemFamilyProtocol.BuildExtraNotify(item.ItemIndex, (byte)slot, expiry));
            }
            if (pending.Items.Count == 0) _periodicItemReads.TryRemove(session, out _);
        }
        return true;
    }

    private void TickPeriodicItemReads()
    {
        long now = Environment.TickCount64;
        foreach ((ClientSession session, PeriodicItemRead pending) in _periodicItemReads)
        {
            if (pending.Deadline > now) continue;
            lock (session.ActionSync)
            {
                if (!_periodicItemReads.TryGetValue(session, out var current) || !ReferenceEquals(current, pending)) continue;
                if (session.IsClosing || !ReferenceEquals(session.Inventory, pending.Inventory)
                    || session.AccountId != pending.Account || session.CharacterName != pending.Character)
                    _periodicItemReads.TryRemove(session, out _);
                else RequestPeriodicItemTimes(session);
            }
        }
    }

    private void ForgetPeriodicItems(ClientSession session) => _periodicItemReads.TryRemove(session, out _);
    private readonly Dictionary<(string Account, string Name, uint Serial), byte[]> _pendingPeriodicItemSaves = new();
    internal int PendingPeriodicItemSaveCount { get { lock (_characterSaveSync) return _pendingPeriodicItemSaves.Count; } }

    // Native sub_1402E2580: DEVS 18/34, count@23, (serial,time) rows@24. No ACK.
    internal static byte[]? BuildPeriodicItemSave(ClientSession session)
    {
        var items = new List<ItemSlot>();
        if (session.Inventory is { } inventory)
            for (int i = 0; i < Math.Min(inventory.Length, InventoryLedger.SlotCount); i++)
                if (inventory[i].ItemIndex <= ItemRecordDecoder.ItemIndexMax
                    && inventory[i].Flag230 != 0 && inventory[i].Raw[231] != 0)
                    items.Add(inventory[i]);
        if (items.Count == 0) return null;
        byte[] frame = GameProtocol.BuildDevsFrame(0x18, 0x34, new byte[14 + items.Count * 8]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), checked((ushort)session.Id));
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), session.AccountId!);
        frame[23] = checked((byte)items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(24 + i * 8), items[i].Serial);
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(28 + i * 8), items[i].GetDword(232));
        }
        return frame;
    }

    // All save/outbox operations use _characterSaveSync; newer values replace older values per serial.
    private bool TrySubmitPeriodicItemSave((string Account, string Name) key, byte[] frame)
    {
        if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.TrySendToUpstream(frame)) return false;
        for (int row = 24; row < frame.Length; row += 8)
        {
            var itemKey = (key.Account, key.Name, BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(row)));
            _pendingPeriodicItemSaves.Remove(itemKey);
            RemoveRetainedPeriodicItemSave(itemKey);
        }
        return true;
    }

    private void SubmitPeriodicItemSave(ClientSession session, (string Account, string Name) key)
    {
        byte[]? frame = BuildPeriodicItemSave(session);
        if (frame is null) return;
        if (!TrySubmitPeriodicItemSave(key, frame))
        {
            RetainFailedPeriodicItemSave(key, frame);
            _log.Warn($"[PeriodicItemSave] pending session={session.Id} rows={frame[23]}; DS submission failed");
        }
    }

    private void FlushPendingPeriodicItemSaves()
    {
        lock (_characterSaveSync)
        {
            LoadRetainedPeriodicItemSaves();
            foreach (var pair in _pendingPeriodicItemSaves.ToArray())
                if (!TrySubmitPeriodicItemSave((pair.Key.Account, pair.Key.Name), pair.Value)) break;
        }
    }

    private bool FlushPeriodicItemsBeforeSelect((string Account, string Name) key)
    {
        if (HasQuarantinedPeriodicItemSave(key))
        { _log.Warn("[PeriodicItemSave] select refused: retained expiry requires reconciliation"); return false; }
        LoadRetainedPeriodicItemSaves(key);
        if (HasQuarantinedPeriodicItemSave(key)) return false;
        foreach (var pair in _pendingPeriodicItemSaves.Where(p => p.Key.Account == key.Account && p.Key.Name == key.Name).ToArray())
            if (!TrySubmitPeriodicItemSave(key, pair.Value)) return false;
        // A full memory cache must not silently bypass this character's unsubmitted disk entries.
        return !HasRetainedPeriodicItemSave(key);
    }

}
