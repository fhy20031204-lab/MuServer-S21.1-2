namespace MuServer.GameServer;

internal interface IBagRandom { int Next(); }
/// <summary>原版 CRandomManager 使用的完整 32 位抽样入口；其他调用仍可使用历史 int 接口。</summary>
internal interface IBagRandomUInt32 { uint NextUInt32(); }
internal sealed class SharedBagRandom : IBagRandom, IBagRandomUInt32
{
    public static SharedBagRandom Instance { get; } = new();
    public int Next() => Random.Shared.Next();
    public uint NextUInt32() => (uint)Random.Shared.NextInt64(0, (long)uint.MaxValue + 1);
}
internal sealed class ScriptedBagRandom(IEnumerable<int> script, int fallback = 0) : IBagRandom
{
    private readonly Queue<int> _script = new(script);
    public int Next() => _script.Count > 0 ? _script.Dequeue() : fallback;
}

internal sealed record EventBagRolledItem(int ItemIndex, int Level, int Skill, int Luck,
    int Option, int Excellent, int Durability, int SourceSlot);
internal enum EventBagRollStatus { Rolled, NoCandidate, Unrepresentable }
internal sealed record EventBagRollOutcome(EventBagRollStatus Status, EventBagRolledItem? Item, string? Reason);

/// <summary>
/// Classic BagItems selection, grounded in shard_015.json:0x140380da0.
/// Skill/Luck/Option are percentage gates; Option then draws 1..MaxItemOption.
/// Excellent is a COUNT of distinct bits among six, not a probability or a bitmask.
/// The monster wrapper 0x1403818c0 uses DropType 15 and ground Zen on rate failure.
/// Ex/Set/Socket and specialized item generators remain explicit unsupported outcomes.
/// </summary>
internal static class EventItemBagRoll
{
    public const byte MonsterBagDropType = 15;
    public const int MaxRounds = 64; // bounded batch admission; not a native table limit

    public static bool RateGateHits(int rate, int roll) => roll >= 0 && roll % 100 < rate;

    public static bool SupportsClassic(EventItemBag bag, out string? reason)
    {
        reason = bag.HasExtendedConfiguration ? "BagConfigEx requires the extended reward engine"
            : bag.SetItemDropRate != 0 ? "SetItemDropRate generator unavailable"
            : bag.ItemDropType != 0 ? "ItemDropType generator unavailable"
            : bag.ItemDropCount < 0 || bag.ItemDropCount > MaxRounds ? "ItemDropCount outside batch capacity"
            : null;
        return reason is null;
    }

    public static EventBagRollOutcome RollOne(EventItemBag bag, IBagRandom random,
        ItemTable items, int maxItemOption = CustomJewelTable.Option3CapLive)
    {
        if (bag.HasExtendedConfiguration) { return Reject("BagConfigEx requires the extended reward engine"); }
        if (bag.Items.Count == 0) { return new(EventBagRollStatus.NoCandidate, null, "empty BagItems"); }
        int selected = Mod(random.Next(), bag.Items.Count);
        EventItemBagItem item = bag.Items[selected];
        if ((uint)item.ItemTypeIndex > ItemRecordDecoder.ItemIndexMax
            || items.Find((ushort)item.ItemTypeIndex) is not { } definition)
        { return Reject("item missing from Item.xml"); }
        if (bag.ItemDropType != 0 || item.SetOption != 0 || item.SocketOption != 0
            || ItemOptionMaskExemptions.IsRegistered(item.ItemTypeIndex) || definition.ItemGroup == 25)
        { return Reject("set/socket/item-drop-type generator unavailable"); }
        // The native generator handles these item groups through 1402A8280 and
        // group 29 encodes duration in separate bytes. Do not issue an ordinary item instead.
        if (definition.ItemGroup == 29 || item.Excellent != 0 && items.IsMasteryItem((ushort)item.ItemTypeIndex))
        { return Reject("special item option/duration generator unavailable"); }
        if ((uint)item.Durability > 255 || definition.ItemOverlap > 0 && item.Durability == definition.ItemOverlap)
        { return Reject("durability/stack bundle mapping unavailable"); }
        int level = item.MinLevel;
        if (item.MinLevel < item.MaxLevel)
        {
            long span = (long)item.MaxLevel - item.MinLevel + 1;
            if (span > int.MaxValue) { return Reject("invalid level interval"); }
            level += Mod(random.Next(), (int)span);
        }
        if ((uint)level > 15 || (uint)maxItemOption > 7 || maxItemOption == 0)
        { return Reject("level/MaxItemOption outside serial representation"); }
        int skill = item.Skill != 0 && RateGateHits(item.Skill, random.Next()) ? 1 : 0;
        int luck = item.Luck != 0 && RateGateHits(item.Luck, random.Next()) ? 1 : 0;
        int option = item.Option != 0 && RateGateHits(item.Option, random.Next())
            ? Mod(random.Next(), maxItemOption) + 1 : 0;
        int excellent = 0, count = 0, attempts = 0;
        while (count < item.Excellent && count < 6)
        {
            int bit = 1 << Mod(random.Next(), 6);
            if ((excellent & bit) == 0) { excellent |= bit; count++; }
            if (++attempts > 1000) { break; } // native duplicate-draw watchdog
        }
        return new(EventBagRollStatus.Rolled, new(item.ItemTypeIndex, level, skill, luck,
            option, excellent, item.Durability, selected), null);
    }

    private static EventBagRollOutcome Reject(string reason) => new(EventBagRollStatus.Unrepresentable, null, reason);
    internal static int Mod(int value, int divisor) => (int)(((long)value % divisor + divisor) % divisor);
}
