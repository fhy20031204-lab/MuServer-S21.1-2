using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace MuServer.GameServer;

/// <summary>
/// GDCreateItemSend (0x14034CF90) / DGCreateItemRecv (0x14034B160) 的托管子集。
/// 请求 80B DEVS 07/00；DS 在 36 写入序列号并把 request[36..] 后移四字节。
/// ★ R192：目的地 235（背包直投）已接（放格 + 22B 外观帧 + 可选 18B 选项帧）；
/// 236/237/254/255 与 obj+4107 五种待接收帧、缪恩/时限变长帧仍未建模。
/// </summary>
internal static class ItemSerialProtocol
{
    /// <summary>帧 +74 的掉落类别（<c>sub_14034CF90</c> 第 22 个实参 → <c>v73</c>）。
    /// ★ 一手取值：怪物普通掉落 = <b>30</b>（<c>sub_1403C1540:1056</c> 的末参）。</summary>
    internal const byte DropTypeMonsterOrdinary = 30;

    /// <summary>07/00 请求 <c>[34..35]</c> = 目的地；<b>235</b> = 背包直投（不进地面槽）。</summary>
    internal const int InventoryDestination = 235;

    internal sealed record Drop(int ItemIndex, int Level, int Skill, int Luck, int Option,
        int Excellent, int Map, int X, int Y, int Owner, byte DropType, int Durability = 0,
        byte SetOption = 0, byte[]? SocketOptions = null, byte SpecialOption = 0xFF,
        int Amount = 0, int Duration = 0, byte JewelOfHarmonyOption = 0, byte ItemOptionEx = 0);

    public static byte[] BuildRequest(ClientSession session, Drop drop, ItemTable items)
    {
        if ((uint)drop.Map > byte.MaxValue || (uint)drop.X > 255 || (uint)drop.Y > 255
            || (uint)drop.ItemIndex > ItemRecordDecoder.ItemIndexMax
            || items.Find((ushort)drop.ItemIndex) is null
            || (uint)drop.Level > 15 || (uint)drop.Skill > 1 || (uint)drop.Luck > 1
            || (uint)drop.Option > 7 || (uint)drop.Excellent > 63
            || (uint)drop.Owner > 0x658F && drop.Owner != -1
            || (uint)drop.Durability > 255 || (drop.SocketOptions is not null && drop.SocketOptions.Length != 5)
            || string.IsNullOrEmpty(session.AccountId))
        { throw new ArgumentException("Invalid ground item serial request"); }
        var frame = GameProtocol.BuildDevsFrame(0x07, 0, new byte[70]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), (ushort)session.Id);
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), session.AccountId);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24), session.SessionToken);
        frame[32] = (byte)drop.X; frame[33] = (byte)drop.Y;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(34), (ushort)drop.Map);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(36), (ushort)drop.ItemIndex);
        frame[38] = (byte)drop.Level;
        frame[39] = drop.Durability > 0 ? (byte)drop.Durability
            : (byte)ItemDurability.ComputeCap(items, drop.ItemIndex, drop.Level,
                drop.Excellent, drop.SetOption, [], null);
        frame[40] = (byte)drop.Skill; frame[41] = (byte)drop.Luck; frame[42] = (byte)drop.Option;
        frame[43] = (byte)drop.Excellent;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(44), (ushort)drop.Owner);
        frame[46] = drop.SetOption; // sub_14034CF90 a13 -> DS IsSetItem
        frame[47] = drop.JewelOfHarmonyOption; // a14 -> DG[51] -> slot+248
        frame[48] = drop.ItemOptionEx; // a15 -> DG[52] -> slot+254
        (drop.SocketOptions ?? ItemSerialOptionGenerator.EmptySocketOptions).CopyTo(frame, 49);
        // sub_14034CF90 a17：特化字节（普通掉落/任务物品 = 0xFF；0x24 满堆换码传源槽 +260）。
        frame[54] = drop.SpecialOption;
        // a18 is an absolute expiry for ordinary items, not a number of seconds.
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(56, 4), drop.Duration);
        // a19 -> DG[64] -> slot+184 (ItemCoint passes its amount).
        // The separate 12B period notice reads a18 / DG[60], not this field.
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(60, 4), drop.Amount);
        frame.AsSpan(64, 3).Fill(0xFF); // a20 == nullptr
        frame[74] = drop.DropType;
        return frame;
    }

    internal static bool IsReply(ReadOnlySpan<byte> reply) => reply.Length == 80
        && UpstreamReplyProtocol.TryReadHeader(reply, out var h)
        && h is { Marker: 0x38, Head: 0x07, SubHead: 0 };

    internal static bool Matches(ReadOnlySpan<byte> request, ReadOnlySpan<byte> reply)
    {
        if (!IsReply(reply) || !request.Slice(10, 13).SequenceEqual(reply.Slice(10, 13))
            || !request.Slice(24, 8).SequenceEqual(reply.Slice(24, 8))) { return false; }
        if (reply[78] == 1)
        { return request.Slice(36, 2).SequenceEqual(reply.Slice(40, 2)); }
        if (reply[78] != 0) { return false; }
        return request.Slice(32, 4).SequenceEqual(reply.Slice(32, 4))
            && request.Slice(36, 19).SequenceEqual(reply.Slice(40, 19))
            && request.Slice(56, 11).SequenceEqual(reply.Slice(60, 11))
            && request.Slice(68, 6).SequenceEqual(reply.Slice(72, 6));
    }

    internal static ItemSlot BuildItem(Drop drop, uint serial, byte durability, ItemTable items)
    {
        // Common ground-item record. Set and socket bytes are direct native outputs;
        // scalar Harmony/expiry metadata is retained; muun/wing-core families still require separate generators.
        var item = ItemSlot.CreateCleared();
        item.ItemIndex = (ushort)drop.ItemIndex; item.Serial = serial;
        // Native DGCreateItemRecv copies a19 only in case 235.
        if (drop.Map == InventoryDestination) item.SetDword(184, unchecked((uint)drop.Amount));
        item.SetUInt16(8, (ushort)drop.Level);
        item.Durability = durability;
        item.Flag200 = (byte)drop.Skill; item.Flag201 = (byte)drop.Luck;
        item.Flag202 = (byte)drop.Option;
        item.Flag203 = (byte)drop.Excellent;
        item.Flag226 = drop.SetOption; // sub_14037A450 a7 = m_SetOption (+226)
        item.SetByte(248, drop.JewelOfHarmonyOption);
        item.Flag254 = drop.ItemOptionEx;
        byte[] socketOptions = drop.SocketOptions ?? ItemSerialOptionGenerator.EmptySocketOptions;
        for (int i = 0; i < 5; i++) { item.SetByte(255 + i, socketOptions[i]); }
        if (drop.ItemIndex is >= 7191 and <= 7194 or >= 7233 and <= 7236)
        { item.SetByte(225, 1); } // sub_14037A450: quest items bypass owner loot lock
        item.SetByte(260, drop.SpecialOption);
        ItemDurability.ApplySlotDerivation(item, items);   // 含选项展开与 +136/+132 计价
        item.Flag230 = drop.Duration != 0 ? (byte)1 : (byte)0;
        item.SetByte(231, item.Flag230);
        item.SetDword(232, unchecked((uint)drop.Duration));
        return item;
    }
}

/// <summary>
/// One in-flight create per connection (07 has no request nonce). No auto retry after timeout:
/// a possibly allocated DB serial is abandoned and further creates on that connection are
/// fenced until reconnect (late replies have no nonce). Completed serials are remembered for the
/// lifetime of the connection, so a delayed replay cannot fulfill a later identical request.
/// Bounded bag batches queue behind that single request and are discarded on timeout,
/// cancellation, character replacement, or an unidentifiable failed batch response.
/// All operations use this lock only; caller owns the session action lock when applying state.
/// </summary>
internal sealed class ItemSerialRequests
{
    internal const uint TimeoutMs = 30_000;
    internal sealed record Pending(ClientSession Session, string Character, byte[] Request,
        ItemSerialProtocol.Drop Drop, uint Started, CharacterAttributes? CharacterIdentity);
    private readonly object _sync = new();
    private readonly Dictionary<ClientSession, Pending> _pending = [];
    private readonly Dictionary<ClientSession, Queue<Pending>> _queued = [];
    internal const int BatchCapacity = 64;
    private readonly ConditionalWeakTable<ClientSession, HashSet<uint>> _completed = new();
    private readonly ConditionalWeakTable<ClientSession, object> _uncertain = new();

    internal bool TryBegin(ClientSession session, ItemSerialProtocol.Drop drop, ItemTable items,
        uint now, out Pending? pending)
    {
        pending = null;
        lock (_sync)
        {
            if (_pending.ContainsKey(session) || _queued.ContainsKey(session)
                || _uncertain.TryGetValue(session, out _)) { return false; }
            pending = new(session, session.CharacterName ?? string.Empty,
                ItemSerialProtocol.BuildRequest(session, drop, items), drop, now, session.Attributes);
            _pending.Add(session, pending);
            return true;
        }
    }

    /// <summary>Admit all requests or none. One request stays on the wire; remaining
    /// bag items wait for its verified reply. No retry after an ambiguous timeout.</summary>
    internal bool TryBeginBatch(ClientSession session, IReadOnlyList<ItemSerialProtocol.Drop> drops,
        ItemTable items, uint now, out Pending? pending)
    {
        pending = null;
        if (drops.Count == 0 || drops.Count > BatchCapacity) { return false; }
        // Validate the entire batch before changing any state.
        Pending[] batch = drops.Select(drop => new Pending(session, session.CharacterName ?? string.Empty,
            ItemSerialProtocol.BuildRequest(session, drop, items), drop, now, session.Attributes)).ToArray();
        lock (_sync)
        {
            int waiting = _queued.TryGetValue(session, out var queue) ? queue.Count : 0;
            if (_uncertain.TryGetValue(session, out _)
                || waiting + drops.Count + (_pending.ContainsKey(session) ? 1 : 0) > BatchCapacity)
            { return false; }
            if (queue is null) { _queued[session] = queue = new(); }
            foreach (Pending request in batch) { queue.Enqueue(request); }
            TakeNext(session, now, out pending);
            return true;
        }
    }

    internal bool TryBeginNext(ClientSession session, uint now, out Pending? pending)
    {
        lock (_sync) { return TakeNext(session, now, out pending); }
    }

    /// <summary>
    /// 原子受理一整批、且要求该会话当前<b>没有</b>在途/排队/不确定的取号请求。
    /// 与 <see cref="TryBeginBatch"/> 的区别：后者允许排队到既有在途请求之后；本入口要求调用方
    /// 自己负责把第一批送上线（发送失败要能整体回退，不接受「先扣状态、后由回程续发」）。
    /// </summary>
    internal bool TryBeginExclusiveBatch(ClientSession session, IReadOnlyList<ItemSerialProtocol.Drop> drops,
        ItemTable items, uint now, out Pending? pending)
    {
        pending = null;
        if (drops.Count == 0 || drops.Count > BatchCapacity) { return false; }
        Pending[] batch = drops.Select(drop => new Pending(session, session.CharacterName ?? string.Empty,
            ItemSerialProtocol.BuildRequest(session, drop, items), drop, now, session.Attributes)).ToArray();
        lock (_sync)
        {
            if (_pending.ContainsKey(session) || _queued.ContainsKey(session)
                || _uncertain.TryGetValue(session, out _)) { return false; }
            if (batch.Length > 1)
            {
                var queue = new Queue<Pending>(batch.Length - 1);
                for (int i = 1; i < batch.Length; i++) { queue.Enqueue(batch[i]); }
                _queued[session] = queue;
            }
            pending = batch[0];
            _pending.Add(session, pending);
            return true;
        }
    }

    /// <summary>该会话是否已有在途/排队/不确定的取号请求（诊断与入口预检用）。</summary>
    internal bool HasOutstanding(ClientSession session)
    {
        lock (_sync)
        {
            return _pending.ContainsKey(session) || _queued.ContainsKey(session)
                || _uncertain.TryGetValue(session, out _);
        }
    }

    private bool TakeNext(ClientSession session, uint now, out Pending? pending)
    {
        pending = null;
        if (_pending.ContainsKey(session) || _uncertain.TryGetValue(session, out _)
            || !_queued.TryGetValue(session, out var queue)) { return false; }
        Pending next = queue.Dequeue();
        if (queue.Count == 0) { _queued.Remove(session); }
        if (next.Character != session.CharacterName || !ReferenceEquals(next.CharacterIdentity, session.Attributes))
        { _queued.Remove(session); return false; }
        pending = next with { Started = now };
        _pending.Add(session, pending);
        return true;
    }

    internal bool TryComplete(ClientSession session, ReadOnlySpan<byte> reply, uint now,
        out Pending? pending, out uint serial)
    {
        pending = null; serial = 0;
        lock (_sync)
        {
            if (!_pending.TryGetValue(session, out var found)) { return false; }
            if (now - found.Started >= TimeoutMs)
            {
                _pending.Remove(session); _queued.Remove(session); _uncertain.GetOrCreateValue(session);
                return false;
            }
            if (found.Character != session.CharacterName || !ReferenceEquals(found.CharacterIdentity, session.Attributes)
                || !ItemSerialProtocol.Matches(found.Request, reply)) { return false; }
            uint received = BinaryPrimitives.ReadUInt32LittleEndian(reply.Slice(36, 4));
            if (reply[78] == 0 && received != 0
                && _completed.GetOrCreateValue(session).Contains(received)) { return false; }
            _pending.Remove(session);
            pending = found;
            if (reply[78] == 0 && received != 0)
            { _completed.GetOrCreateValue(session).Add(received); serial = received; }
            else if (_queued.Remove(session)
                || found.Drop.DropType is EventItemBagRoll.MonsterBagDropType
                    or EventItemBagExRoll.MonsterBagExDropType)
            {
                // Failure replies have no unique serial. Do not let a replayed
                // failure consume another identical item in the batch.
                _uncertain.GetOrCreateValue(session);
            }
            return true;
        }
    }

    internal void Cancel(ClientSession session)
    {
        lock (_sync)
        {
            _queued.Remove(session);
            if (_pending.Remove(session)) { _uncertain.GetOrCreateValue(session); }
        }
    }
    internal void Expire(uint now)
    {
        lock (_sync)
        {
            foreach (var pair in _pending.ToArray())
            {
                if (now - pair.Value.Started >= TimeoutMs)
                { _pending.Remove(pair.Key); _queued.Remove(pair.Key); _uncertain.GetOrCreateValue(pair.Key); }
            }
        }
    }
}
