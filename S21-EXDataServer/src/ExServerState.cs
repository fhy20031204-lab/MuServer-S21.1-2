using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.EXDataServer;

/// <summary>
/// The 40-byte record of the native name/account cache <c>::i</c> (a
/// <c>std::map&lt;std::string, record&gt;</c> with lowercase keys; node size is 0x68 =
/// 32-byte key + 40-byte value, sub_140002AC0:108).
///
/// Record geometry, all offsets from the value block (sub_140004930 builds it, the
/// 0x71 gate reads it back through sub_140002920):
///   [0..10]  Name      - outer 0x70 frame [32..42] (11-byte strcpy_s at 4930:13)
///   [11..21] Account   - outer 0x70 frame [6..16]  (11-byte strcpy_s at 4930:14)
///   [22..23] unused    - the two strcpy_s calls stop at 21, 4930 leaves 22..23 alone
///   [24..31] Token     - qword from outer 0x70 frame [24..31] (4930:15)
///   [32..33] Serial    - outer 0x70 frame u16@4 (4930:16 LOWORD(v8))
///   [34..35] ServerCode- the inserting connection's own ServerCode (4930:19 WORD1(v8));
///                        this is the word the disconnect sweep matches at node+98
///                        (sub_140002730:30) and the high half of the 0x71 double gate
///                        (sub_140003FC0:143 PAIR32).
///   [36..39] unused    - 4930 never writes HIWORD(v8)/the tail
///
/// The native has no connection slot in this record; <see cref="ConnSlot"/> is rewrite
/// bookkeeping so the disconnect sweep can stay exact when two servers share a code.
/// </summary>
internal sealed record NameCacheEntry(
    string Name,
    string Account,
    ulong Token,
    ushort Serial,
    ushort ServerCode,
    int ConnSlot);

/// <summary>
/// <c>::i</c> - the lowercase-keyed name/account cache (sub_1400021B0 builds the lookup
/// key, sub_140002630 compares it). Three producers insert here: the outer 0x70 handler
/// (sub_140004930), the outer 0x72 handler (which reuses 4930 before feeding the 0x60
/// chain) and the 0x60 PMATCHING path. Four consumers read it: the outer 0x71 gate
/// (sub_140002920 + the ServerCode/serial double compare), both 0x7C/0x02 entries
/// (account resolution), the 0xBF helper families and the disconnect sweep
/// (sub_140002730, which walks the map by ServerCode).
/// </summary>
internal sealed class NameCache
{
    private readonly ConcurrentDictionary<string, NameCacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _entries.Count;

    /// <summary>sub_140002920: lowercased lookup, 1 = found (record copied out), 0 = miss.</summary>
    public bool TryGet(string name, out NameCacheEntry entry)
    {
        entry = default!;
        return name.Length > 0 && _entries.TryGetValue(name, out entry!);
    }

    /// <summary>
    /// sub_140002AC0: insert when the key is absent, otherwise overwrite the value block in
    /// place (2AC0:146-148). Both paths lowercase the key, so the map behaviour is a
    /// case-insensitive upsert - which is what the original relies on when a player
    /// reconnects with a different case.
    /// </summary>
    public void Upsert(NameCacheEntry entry)
    {
        if (entry.Name.Length == 0)
        {
            return;
        }

        _entries[entry.Name] = entry;
    }

    /// <summary>sub_140002DD0: erase by name (the outer 0x71 offline step 2).</summary>
    public bool Remove(string name) => name.Length > 0 && _entries.TryRemove(name, out _);

    /// <summary>
    /// The disconnect sweep (sub_140002730:30) matches the record's ServerCode word at
    /// node+98. A slot whose registration never landed has no code, so it falls back to the
    /// slot stamp - the stricter half of our lifetime model, never looser.
    /// </summary>
    public IReadOnlyList<NameCacheEntry> RemoveByServer(ushort serverCode, int connSlot)
    {
        var removed = new List<NameCacheEntry>();
        foreach (KeyValuePair<string, NameCacheEntry> pair in _entries)
        {
            NameCacheEntry entry = pair.Value;
            bool codeMatch = serverCode != 0 && entry.ServerCode == serverCode;
            bool slotMatch = entry.ConnSlot == connSlot && (serverCode == 0 || entry.ServerCode == 0);
            if (!codeMatch && !slotMatch)
            {
                continue;
            }

            if (_entries.TryRemove(pair.Key, out NameCacheEntry? dropped) && dropped is not null)
            {
                removed.Add(dropped);
            }
        }

        return removed;
    }
}

/// <summary>
/// One node of the personal-shop cache (a <c>std::map&lt;std::string, node&gt;</c> rooted at
/// qword_1400316C0 = off_140031690 + 0x30; node layout from sub_14001CA00:203/289,
/// sub_14001B940:121/244, sub_14001D630:305 and the initialiser sub_140001200:7-25):
///   +64   Status    - status byte, cleared by the 0x7C/02 hit branch (1B660:113)
///   +104  ShopName  - string container
///   +136  20 x 800-byte shop blocks  (this is what 0x7C/0x20 broadcasts)
///   +16136  20 "slot in use" bytes   (set by 0x7C/04 while a purchase is in flight)
///   +16156  pay type byte
///
/// The key is the raw character name - unlike the <c>::i</c> name cache, this map is NOT
/// lowercased (sub_1400021B0 builds the probe string and sub_140002630 compares it byte for
/// byte), so the membership is case sensitive here.
///
/// 800-byte block geometry (取证-C §三 + sub_14001BF50:191-194):
///   +0..3    displayed slot number (0xFFFFFFFF = empty)
///   +4..128  5 items x 25 bytes
///   +132     Value (WCoinC price), +136 JoBValue, +140 JoSValue
///   +144..   5 x 5 pentagram records of 18 bytes
///
/// The DB column <c>PersonalShopRenewalList.Items</c> is 2880 bytes = 20 x 144 and stores the
/// block prefix: [0..3] displayed slot, [4..128] the five items, [132..143] zeroed
/// (sub_14001AC90:329-340).
/// </summary>
internal sealed class ShopNode
{
    public const int SlotCount = 20;
    public const int BlockSize = 800;
    public const int DbSlotSize = 144;
    public const int DbItemsSize = SlotCount * DbSlotSize;
    public const int ItemSize = 25;
    public const uint EmptyDisplaySlot = 0xFFFFFFFF;

    public ShopNode(string name, string account, int connSlot)
    {
        Name = name;
        Account = account;
        ConnSlot = connSlot;
        for (int i = 0; i < SlotCount; i++)
        {
            Blocks[i] = CreateEmptyBlock();
        }
    }

    public string Name { get; }

    public string Account { get; set; }

    public string ShopName { get; set; } = string.Empty;

    public byte SellType { get; set; }

    public byte Status { get; set; }

    public byte PayType { get; set; }

    public int ConnSlot { get; set; }

    public byte[][] Blocks { get; } = new byte[SlotCount][];

    /// <summary>+16136 - "this slot is in a purchase flow" (0x7C/04 sets it, 1/10/5 read it).</summary>
    public bool[] SlotInUse { get; } = new bool[SlotCount];

    /// <summary>
    /// The empty-block template (14001AC90:50-63): first dword 0xFFFFFFFF, the item area
    /// filled with 0xFF, prices zeroed. xmmword_14002BCF0 is 16 x 0xFF in the native (strong
    /// inference from the empty-item predicate at 14001BF50:178), reproduced literally here.
    /// </summary>
    public static byte[] CreateEmptyBlock()
    {
        byte[] block = new byte[BlockSize];
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0, 4), EmptyDisplaySlot);
        block.AsSpan(4, 125).Fill(0xFF);
        return block;
    }

    public uint DisplaySlot(int slot) => BinaryPrimitives.ReadUInt32LittleEndian(Blocks[slot].AsSpan(0, 4));

    public bool IsSlotEmpty(int slot) => DisplaySlot(slot) > SlotCount - 1;

    /// <summary>
    /// The 2880-byte Items blob: 20 blocks of 144 bytes, the prices at 132..143 cleared
    /// (sub_14001AC90:329-340 builds exactly that for an emptied slot).
    /// </summary>
    public byte[] ToDbItems()
    {
        byte[] items = new byte[DbItemsSize];
        for (int i = 0; i < SlotCount; i++)
        {
            Blocks[i].AsSpan(0, DbSlotSize).CopyTo(items.AsSpan(i * DbSlotSize, DbSlotSize));
        }

        return items;
    }

    public void LoadDbItems(ReadOnlySpan<byte> items)
    {
        for (int i = 0; i < SlotCount; i++)
        {
            int source = i * DbSlotSize;
            if (source >= items.Length)
            {
                break;
            }

            items.Slice(source, Math.Min(DbSlotSize, items.Length - source)).CopyTo(Blocks[i].AsSpan(0, DbSlotSize));
        }
    }

    /// <summary>1B660 / 1AC90 / 1A140 slot template reset: empty display slot, 0xFF item area, zero prices.</summary>
    public void ClearSlot(int slot)
    {
        if (slot < 0 || slot >= SlotCount)
        {
            return;
        }

        CreateEmptyBlock().CopyTo(Blocks[slot], 0);
        SlotInUse[slot] = false;
    }
}

/// <summary>
/// qword_1400316C0 - the personal-shop cache. Written by the 0x7C/02 handler (through the
/// 1DFF0 broadcast path) and read by 0x7C/01, 0x7C/02, 0x7C/04, 0x7C/05, 0x7C/10, 0x7C/20
/// and the disconnect sweep (sub_140002730 step 1).
/// </summary>
internal sealed class ShopCache
{
    private readonly ConcurrentDictionary<string, ShopNode> _entries = new(StringComparer.Ordinal);

    public int Count => _entries.Count;

    public bool TryGet(string name, out ShopNode node)
    {
        node = default!;
        return name.Length > 0 && _entries.TryGetValue(name, out node!);
    }

    public ShopNode GetOrAdd(string name, string account, int connSlot) =>
        _entries.GetOrAdd(name, key => new ShopNode(key, account, connSlot));

    public void Upsert(ShopNode node)
    {
        if (node.Name.Length > 0)
        {
            _entries[node.Name] = node;
        }
    }

    public bool Remove(string name) => name.Length > 0 && _entries.TryRemove(name, out _);

    public IReadOnlyList<ShopNode> Snapshot() => _entries.Values.ToArray();
}

/// <summary>
/// Result bytes of the 0x7C family. The native keeps them in per-sub offsets (the [4] byte of
/// every answer is a CONSTANT sub code, never a verdict - 复查卷 0x7C §0-R4):
///   sub 0x00 -> [26], 0x01 -> [44], 0x02 -> [38], 0x04 -> [28], 0x05/0x20 -> [40], 0x20 error -> [28].
/// </summary>
internal static class ShopVerdicts
{
    // 0x02 cache probe (1B660:109-119)
    public const byte Found = 16;
    public const byte NotFound = 17;
    public const byte RebuildNoRow = 33;
    public const byte InsertDone = 49;

    // 0x00 (1A140:86,347,446)
    public const byte Ok = 0;
    public const byte ModifyNoData = 2;
    public const byte SlotInUse = 3;

    // 0x01 (1AC90:37-47)
    public const byte Deleted = 0;
    public const byte NoRow = 1;
    public const byte SlotNotUsed = 2;
    public const byte SlotOnBuy = 3;

    // 0x04 reject (1B940:73-282)
    public const byte OwnerShopMissing = 1;
    public const byte ShopClosed = 2;
    public const byte SlotOutOfRange = 3;
    /// <summary>Also the "display slot already reserved" verdict: 1B940:75 and 1B940:268 both
    /// load 4, so owner-gone and slot-occupied are indistinguishable on the wire.</summary>
    public const byte OwnerGone = 4;
    public const byte OwnerServerGone = 5;
    public const byte CashRowMissing = 6;
    public const byte WCoinInsufficient = 7;
    public const byte WCoinPInsufficient = 8;
    public const byte WCoinOverflow = 9;
    public const byte WCoinPOverflow = 10;
    public const byte GoblinOverflow = 11;
    public const byte GoblinInsufficient = 15;

    // 0x05 / 0x20 (1CA00:199,481,489; 1BF50:86-131)
    public const byte BuyFailed = 8;
}

/// <summary>
/// One member slot of a party node (44 bytes in the native, five per party at
/// node+76 + 44*i; slot 0 is the leader).
///
/// Field map from sub_14000FB90 (the 216-byte snapshot builder) and sub_14000F350 (the
/// disconnect step):
///   +0  Occupied   - dword. FB90:99's Occupied+Connected pair is the RECIPIENT-loop gate
///                    (who gets a snapshot); the member-block fill inside the same builder
///                    (FB90:113-167, five "if (*(lpMem + 19/30/41/52/63))") checks Occupied
///                    only - an occupied but disconnected member still travels as a block.
///   +4  Connected  - dword, the other half of the FB90:99 recipient gate; cleared to 0 on
///                    disconnect (F350:25)
///   +8  State      - dword, set to -2 (0xFFFFFFFE) on disconnect (F350:23)
///   +12 LocalIndex - dword compared against the user node's index in the 0x17/01 handover
///   +16 ConnSlot   - dword, the GameServer slot frames for this member are routed to
///                    (FB90:106 reads it, gated on &lt;= 0x13), set to -1 on disconnect
///   +20 Name       - 11 bytes (strcmp'd by 0x17/00 at slot+20 vs the leader name)
///   +37 Handover   - byte written by 0x17/00 from frame [17]
///   +38 WaitFlag   - byte set by 0x17/01 when the target has a pending handover
///   +40 WaitToken  - dword stored by 0x17/01 (the target's serial)
/// </summary>
internal sealed class PartySlot
{
    public int Occupied { get; set; }

    public int Connected { get; set; }

    public int State { get; set; }

    public int LocalIndex { get; set; }

    public int ConnSlot { get; set; } = -1;

    public string Name { get; set; } = string.Empty;

    public int UserNumber { get; set; }

    public byte Handover { get; set; }

    public byte WaitFlag { get; set; }

    public uint WaitToken { get; set; }

    public void Disconnect()
    {
        State = -2;
        Connected = 0;
        ConnSlot = -1;
    }
}

/// <summary>
/// One party node of the native list rooted at <c>::lpMem</c> (the list F490 walks, node
/// stride 44 on the slot arrays):
///   +60 MemberCount, +64 Serial, +96 LeaderName (11 bytes) - the fields sub_14000FB90 and
///   sub_14000E960 read/write.
/// </summary>
internal sealed class PartyNode
{
    public const int SlotCount = 5;

    public PartyNode(string leaderName, int serial)
    {
        LeaderName = leaderName;
        Serial = serial;
        for (int i = 0; i < SlotCount; i++)
        {
            Slots[i] = new PartySlot();
        }

        Slots[0].Occupied = 1;
        Slots[0].Connected = 1;
        Slots[0].Name = leaderName;
    }

    public string LeaderName { get; set; }

    public int Serial { get; set; }

    public int MemberCount { get; set; } = 1;

    /// <summary>node+8 - written by 0xBF/01 from frame [19] (sub_14000DCA0:58).</summary>
    public byte HelperSwitch { get; set; }

    /// <summary>node+12 - written by 0xBF/01 from frame [20..23] (sub_14000DCA0:59).</summary>
    public uint HelperLevel { get; set; }

    /// <summary>node+16..+59 - the 44-byte helper block 0xBF/01 copies verbatim (sub_14000DCA0:68-75).</summary>
    public byte[] HelperBlock { get; } = new byte[44];

    public PartySlot[] Slots { get; } = new PartySlot[SlotCount];

    public int CountConnected() => Slots.Count(static s => s.Occupied != 0 && s.Connected != 0);

    /// <summary>sub_14000F570: the slot whose name matches, -1 when the member is absent.</summary>
    public int FindSlot(string name)
    {
        for (int i = 0; i < SlotCount; i++)
        {
            if (Slots[i].Occupied != 0 && string.Equals(Slots[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>First free slot for a joiner; -1 when the party is full (5 slots).</summary>
    public int FirstFreeSlot()
    {
        for (int i = 0; i < SlotCount; i++)
        {
            if (Slots[i].Occupied == 0)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// <c>::lpMem</c> - the party list. sub_14000F490 finds a party by ANY member name (that is
/// why 0x17/00 can be addressed by a non-leader), sub_14000FB90 resolves the leader name to
/// broadcast, sub_14000F350 clears a member's slot on disconnect.
/// </summary>
internal sealed class PartyTable
{
    private readonly object _sync = new();
    private readonly Dictionary<string, PartyNode> _parties = new(StringComparer.OrdinalIgnoreCase);
    private int _nextSerial = 1;

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _parties.Count;
            }
        }
    }

    /// <summary>sub_14000F490: resolve a party by any member name, null when absent.</summary>
    public PartyNode? FindByMember(string name)
    {
        if (name.Length == 0)
        {
            return null;
        }

        lock (_sync)
        {
            foreach (PartyNode party in _parties.Values)
            {
                if (party.FindSlot(name) >= 0)
                {
                    return party;
                }
            }
        }

        return null;
    }

    /// <summary>sub_14000FB90: resolve strictly by leader name (the broadcast entry).</summary>
    public PartyNode? FindByLeader(string leaderName)
    {
        if (leaderName.Length == 0)
        {
            return null;
        }

        lock (_sync)
        {
            return _parties.TryGetValue(leaderName, out PartyNode? party) ? party : null;
        }
    }

    /// <summary>sub_14000E960: create a party, or report the existing one (native re-uses the row).</summary>
    public PartyNode CreateOrGet(string leaderName)
    {
        lock (_sync)
        {
            if (_parties.TryGetValue(leaderName, out PartyNode? existing))
            {
                return existing;
            }

            var party = new PartyNode(leaderName, _nextSerial++);
            _parties[leaderName] = party;
            return party;
        }
    }

    public bool Add(string leaderName, PartyNode party)
    {
        lock (_sync)
        {
            if (_parties.ContainsKey(leaderName))
            {
                return false;
            }

            _parties[leaderName] = party;
            return true;
        }
    }

    public bool Remove(string leaderName)
    {
        lock (_sync)
        {
            return leaderName.Length > 0 && _parties.Remove(leaderName);
        }
    }

    /// <summary>Change leader: the native rewrites the row's LeaderName (sub_14000E5F0).</summary>
    public void RenameLeader(string oldLeader, string newLeader)
    {
        lock (_sync)
        {
            if (!_parties.Remove(oldLeader, out PartyNode? party))
            {
                return;
            }

            party.LeaderName = newLeader;
            _parties[newLeader] = party;
        }
    }

    /// <summary>Snapshot of the parties whose slots a teardown has to walk.</summary>
    public IReadOnlyList<PartyNode> Snapshot()
    {
        lock (_sync)
        {
            return _parties.Values.ToArray();
        }
    }
}

/// <summary>
/// One row of the wait-party-matching list: what WZ_InsertWaitPartyMatching stores and what
/// WZ_GetPartyMatchingPassWordInfo / WZ_GetPartyMatchingWaitMemberInfo read back
/// (PartyRenewaInfo + T_PartyMatchingRecruitInfo in SQL, 取证-C §二).
/// </summary>
internal sealed class WaitMatchingEntry
{
    public string LeaderName { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public byte AcceptType { get; set; }

    public bool UsePassWord { get; set; }

    public string PassWord { get; set; } = string.Empty;

    public int EnergyFairyEssentials { get; set; }

    public int MinLevel { get; set; }

    public int MaxLevel { get; set; }

    public int JoinType { get; set; }

    public int GensType { get; set; }

    public int MemberCount { get; set; }

    public DateTime CreateDateUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// The wait-party-matching state. In the native this is a SQL-backed table
/// (WZ_GetPartyMatchingWaitList / WZ_InsertWaitPartyMatching / WZ_DeleteWaitPartyMatchingList)
/// plus the in-process pairing the 0xA4 family keeps; the rewrite keeps the authoritative
/// copy in SQL (<see cref="IExDataRepository"/>) and this cache mirrors it for the routing
/// decisions the handlers take before/without a round trip.
/// </summary>
internal sealed class WaitMatchingTable
{
    private readonly object _sync = new();
    private readonly Dictionary<string, WaitMatchingEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public WaitMatchingEntry? Find(string leaderName)
    {
        if (leaderName.Length == 0)
        {
            return null;
        }

        lock (_sync)
        {
            return _entries.TryGetValue(leaderName, out WaitMatchingEntry? entry) ? entry : null;
        }
    }

    public void Upsert(WaitMatchingEntry entry)
    {
        if (entry.LeaderName.Length == 0)
        {
            return;
        }

        lock (_sync)
        {
            _entries[entry.LeaderName] = entry;
        }
    }

    public bool Remove(string leaderName)
    {
        lock (_sync)
        {
            return leaderName.Length > 0 && _entries.Remove(leaderName);
        }
    }

    public IReadOnlyList<WaitMatchingEntry> Snapshot()
    {
        lock (_sync)
        {
            return _entries.Values.ToArray();
        }
    }
}
