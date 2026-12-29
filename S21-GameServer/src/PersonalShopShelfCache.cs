using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>14027B780/14027CF80: owner → twenty sparse 800-byte shelf slots.</summary>
internal sealed class PersonalShopShelfCache
{
    // D8 represents the ordinary shop node rebuilt through sub_140275040, whose
    // constructor writes node+136 = 0. The direct-Bot U6 state is not serialized
    // in D8, so only this ordinary route is known from a D8 snapshot.
    private sealed record Shelf(string Owner, string Title, bool Open, byte PayType,
        bool DirectBotRoute, bool RouteKnown, byte[]?[] Slots);
    private readonly Dictionary<string, Shelf> _shelves = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>
    /// 机器人商店卖家名单（sub_1402787C0 的 node+136 分流标志重写侧供源）：原版由 MuHelper
    /// 机器人开店时置位且不序列化进 D8；重写侧无机器人系统，由配置名单补齐。
    /// </summary>
    private HashSet<string> _botSellers = new(StringComparer.Ordinal);

    internal void SetBotSellers(IEnumerable<string> names)
    {
        lock (_gate) _botSellers = new HashSet<string>(names, StringComparer.Ordinal);
    }

    internal void Clear() { lock (_gate) _shelves.Clear(); }

    /// <summary>
    /// ★ G-42：扫描该卖家<b>已开张</b>摊位（20 架 × 5 件）里的同 Serial 命中数。
    /// <para>对应原版 <c>sub_1404AED80</c> 的 <c>personalShop@sess+5192 (20×5×312B)</c> 段，
    /// 门 = <c>sess+3976==1</c>；本仓的等价状态源是 EXDS D8 快照里解析出的 <c>Open</c> 旗与
    /// 20 个 800B 架记录（25B 物品记录已含 Serial/ItemIndex，够查重）。</para>
    /// <para>⚠ 只扫<b>本人</b>摊位；不得拿他人架或客户端帧顶替（原版也是扫本人会话容器）。</para>
    /// </summary>
    internal int CountSerial(string owner, uint serial)
    {
        if (serial == 0 || string.IsNullOrEmpty(owner))
        {
            return 0;
        }

        lock (_gate)
        {
            if (!_shelves.TryGetValue(owner, out Shelf? shelf) || !shelf.Open)
            {
                return 0;
            }

            int hits = 0;
            foreach (byte[]? record in shelf.Slots)
            {
                if (record is null)
                {
                    continue;
                }

                for (int item = 0; item < 5; item++)
                {
                    ReadOnlySpan<byte> src = record.AsSpan(4 + (25 * item), 25);
                    if (ItemRecordDecoder.IsEmptyRecord(src)
                        || ItemRecordDecoder.DecodeItemIndex(src) > DuplicateItemGuard.ItemIndexMax)
                    {
                        continue;
                    }

                    var slot = ItemSlot.CreateCleared();
                    ItemRecordDecoder.DecodeInto(slot, src);
                    if (slot.Serial != 0 && slot.Serial == serial)
                    {
                        hits++;
                    }
                }
            }

            return hits;
        }
    }

    /// <summary>Returns a copied native 800B slot for a later server-side stale-state check.</summary>
    internal bool TryGetRecord(string owner, int slot, out byte[] record)
    {
        record = [];
        if ((uint)slot >= 20) return false;
        lock (_gate)
        {
            if (!_shelves.TryGetValue(owner, out Shelf? shelf) || shelf.Slots[slot] is not byte[] stored)
                return false;
            record = stored.ToArray();
            return true;
        }
    }

    /// <summary>Atomically hide a purchased slot only when it still matches the captured D5 block.</summary>
    internal bool ConsumeSlot(string owner, int slot, ReadOnlySpan<byte> expectedBlock)
    {
        if ((uint)slot >= 20 || expectedBlock.Length != 800) return false;
        lock (_gate)
        {
            if (!_shelves.TryGetValue(owner, out Shelf? shelf)
                || shelf.Slots[slot] is not byte[] current
                || !current.AsSpan().SequenceEqual(expectedBlock)) return false;
            var slots = (byte[]?[])shelf.Slots.Clone();
            slots[slot] = null;
            _shelves[owner] = shelf with { Slots = slots };
            return true;
        }
    }

    /// <summary>Restore a slot reserved by D5 when the preceding U7 uplink cannot be queued.</summary>
    internal bool RestoreSlot(string owner, int slot, ReadOnlySpan<byte> block)
    {
        if ((uint)slot >= 20 || block.Length != 800) return false;
        lock (_gate)
        {
            if (!_shelves.TryGetValue(owner, out Shelf? shelf)) return false;
            if (shelf.Slots[slot] is byte[] present) return present.AsSpan().SequenceEqual(block);
            var slots = (byte[]?[])shelf.Slots.Clone();
            slots[slot] = block.ToArray();
            _shelves[owner] = shelf with { Slots = slots };
            return true;
        }
    }

    internal bool TryGetShelfInfo(string owner, out bool open, out byte payType)
    {
        lock (_gate)
        {
            if (_shelves.TryGetValue(owner, out Shelf? shelf))
            {
                open = shelf.Open;
                payType = shelf.PayType;
                return true;
            }
        }
        open = false;
        payType = 0;
        return false;
    }

    internal bool TryGetShelfInfo(string owner, out bool open, out byte payType, out bool directBotRoute)
    {
        lock (_gate)
        {
            if (_shelves.TryGetValue(owner, out Shelf? shelf) && shelf.RouteKnown)
            {
                open = shelf.Open;
                payType = shelf.PayType;
                directBotRoute = shelf.DirectBotRoute;
                return true;
            }
        }
        open = false;
        payType = 0;
        directBotRoute = false;
        return false;
    }

    internal bool TryGetTitle(string owner, out string title)
    {
        lock (_gate)
        {
            if (_shelves.TryGetValue(owner, out Shelf? shelf))
            {
                title = shelf.Title;
                return true;
            }
        }
        title = string.Empty;
        return false;
    }

    internal bool ApplyRegisterReply(string owner, ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 216 || reply[26] != 0) return reply.Length == 216;
        ReadOnlySpan<byte> record = reply.Slice(28, 144);
        int slot = BinaryPrimitives.ReadInt32LittleEndian(record);
        if ((uint)slot >= 20) return false;
        lock (_gate)
        {
            if (!_shelves.TryGetValue(owner, out Shelf? shelf))
                shelf = new(owner, string.Empty, Open: false, PayType: 0,
                    DirectBotRoute: false, RouteKnown: true, Slots: new byte[]?[20]);
            var slots = (byte[]?[])shelf.Slots.Clone();
            var copy = new byte[800];
            record.CopyTo(copy);
            slots[slot] = copy;
            _shelves[owner] = shelf with { Slots = slots };
        }
        return true;
    }

    internal bool ApplyDeleteReply(string owner, int slot, ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 48 || (uint)slot >= 20) return false;
        if (reply[44] != 0) return true;
        lock (_gate)
        {
            if (_shelves.TryGetValue(owner, out Shelf? shelf))
            {
                var slots = (byte[]?[])shelf.Slots.Clone();
                slots[slot] = null;
                _shelves[owner] = shelf with { Slots = slots };
            }
        }
        return true;
    }

    /// <summary>Commit a delete only if the live cache still contains the captured slot image.</summary>
    internal bool ApplyDeleteReply(string owner, int slot, ReadOnlySpan<byte> expectedBlock,
        ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 48 || expectedBlock.Length != 800 || (uint)slot >= 20) return false;
        if (reply[44] != 0) return true;
        lock (_gate)
        {
            if (!_shelves.TryGetValue(owner, out Shelf? shelf)
                || shelf.Slots[slot] is not byte[] current
                || !current.AsSpan().SequenceEqual(expectedBlock)) return false;
            var slots = (byte[]?[])shelf.Slots.Clone();
            slots[slot] = null;
            _shelves[owner] = shelf with { Slots = slots };
            return true;
        }
    }

    internal bool Apply(ReadOnlySpan<byte> raw, byte sub)
    {
        if (sub == 0x10)
        {
            if (raw.Length != 20) return false;
            string owner = GameProtocol.ReadFixedString(raw.Slice(5, 11));
            int slot = BinaryPrimitives.ReadInt32LittleEndian(raw[16..]);
            if ((uint)slot >= 20) return false;
            lock (_gate)
            {
                if (_shelves.TryGetValue(owner, out var shelf))
                {
                    var slots = (byte[]?[])shelf.Slots.Clone(); slots[slot] = null;
                    _shelves[owner] = shelf with { Slots = slots };
                }
            }
            return true;
        }
        if (sub != 0x20 || raw.Length < 68) return false;
        int count = BinaryPrimitives.ReadInt32LittleEndian(raw[64..]);
        if ((uint)count > 20 || raw.Length != 68 + count * 800 || raw[5] != 1 && count != 0) return false;
        string name = GameProtocol.ReadFixedString(raw.Slice(6, 10));
        if (name.Length == 0) return false;
        var records = new byte[]?[20];
        for (int i = 0; i < count; i++)
        {
            var record = raw.Slice(68 + 800 * i, 800);
            int slot = BinaryPrimitives.ReadInt32LittleEndian(record);
            if ((uint)slot >= 20 || records[slot] is not null) return false;
            records[slot] = record.ToArray();
        }
        lock (_gate)
        {
            if (raw[5] != 1 && _shelves.TryGetValue(name, out var previous)) records = previous.Slots;
            _shelves[name] = new(name, GameProtocol.ReadFixedString(raw.Slice(17, 45)), raw[62] == 1,
                raw[63], DirectBotRoute: _botSellers.Contains(name), RouteKnown: true, Slots: records);
        }
        return true;
    }

    /// <summary>C4 native 70B + N×29 records, returned in the host's C1-shaped representation.</summary>
    internal byte[] BuildShelf(string owner, string viewer, ReadOnlySpan<byte> echo)
    {
        Shelf? shelf;
        lock (_gate) _shelves.TryGetValue(owner, out shelf);
        bool visible = shelf is { Open: true } && shelf.Owner != viewer;
        var slots = visible ? shelf!.Slots.Where(r => r is not null).ToArray() : [];
        var frame = new byte[69 + 29 * slots.Length];
        frame[0] = 0xC1; frame[1] = (byte)Math.Min(255, frame.Length); frame[2] = 0x7C; frame[3] = 2;
        echo[..Math.Min(4, echo.Length)].CopyTo(frame.AsSpan(4));
        frame[64] = visible ? (byte)1 : shelf is { Open: false } ? (byte)5 : (byte)2;
        if (!visible) return frame;
        GameProtocol.WriteFixedString(frame.AsSpan(8, 11), shelf!.Owner);
        GameProtocol.WriteFixedString(frame.AsSpan(19, 45), shelf.Title);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(65), slots.Length);
        for (int i = 0; i < slots.Length; i++)
        {
            byte[] record = slots[i]!;
            var row = frame.AsSpan(69 + 29 * i, 29);
            row[0] = record[0];
            for (int item = 0; item < 5; item++)
                if (!ItemRecordDecoder.IsEmptyRecord(record.AsSpan(4 + 25 * item, 25))
                    && ItemRecordDecoder.DecodeItemIndex(record.AsSpan(4 + 25 * item, 25)) <= ItemTable.ItemIndexMax) row[1]++;
            var first = ItemSlot.CreateCleared();
            ItemRecordDecoder.DecodeInto(first, record.AsSpan(4, 25));
            first.EncodeAppearance15().CopyTo(row[2..]);
            record.AsSpan(132, 12).CopyTo(row[17..]);
        }
        return frame;
    }

    /// <summary>140275F50: native 15B + N×56 owner/title entries; no account field.</summary>
    internal IReadOnlyList<byte[]> BuildOwners(string viewer)
    {
        Shelf[] shelves;
        lock (_gate) shelves = _shelves.Values.Where(s => s.Open && s.Owner != viewer)
            .OrderBy(s => s.Owner, StringComparer.Ordinal).ToArray();
        var frames = new List<byte[]>();
        const int pageSize = 144;
        for (int offset = 0; offset < shelves.Length || offset == 0; offset += pageSize)
        {
            int count = Math.Min(pageSize, shelves.Length - offset);
            var frame = new byte[14 + count * 56];
            frame[0] = 0xC1; frame[1] = (byte)Math.Min(255, frame.Length); frame[2] = 0x7C;
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8), count);
            frame[12] = (byte)(offset / pageSize); frame[13] = offset + count < shelves.Length ? (byte)1 : (byte)0;
            for (int i = 0; i < count; i++)
            {
                GameProtocol.WriteFixedString(frame.AsSpan(14 + i * 56, 11), shelves[offset + i].Owner);
                GameProtocol.WriteFixedString(frame.AsSpan(25 + i * 56, 45), shelves[offset + i].Title);
            }
            frames.Add(frame);
        }
        return frames;
    }
}
