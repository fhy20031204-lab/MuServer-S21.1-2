namespace MuServer.GameServer;

/// <summary>
/// Ground-drop Set/socket option bytes for S21 <c>sub_1403C1540</c> →
/// <c>sub_14034CF90</c> → DS 07. Section 5's requested Set value is encoded using
/// the loaded SetItemType option columns; socket-rate row selection and the five
/// <c>0xFE</c>/<c>0xFF</c> bytes follow the caller and <c>sub_1403A0C60</c>.
/// </summary>
internal static class ItemSerialOptionGenerator
{
    internal const byte DropTypeMapSetItem = 21;
    internal static readonly byte[] EmptySocketOptions = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

    /// <summary>
    /// Select from the independent map Set pool built by <c>sub_140459770</c>:
    /// every linked SetItemType index with a live Item.xml row is inserted with
    /// weight 100, in ascending item index order. Optional exclusions model the
    /// native flag-183 duplicate filter at the caller.
    /// </summary>
    internal static int PickMapSetItem(ItemTable items, ItemSetTypeTable setItemTypes,
        int weightedRoll, IReadOnlySet<int>? excluded = null)
    {
        List<int> candidates = MapSetCandidates(items, setItemTypes, excluded);
        int totalWeight = candidates.Count * 100;
        if (totalWeight == 0) { return -1; }
        int ticket = Mod(weightedRoll, totalWeight);
        return candidates[ticket / 100];
    }

    private static int PickMapSetItemRandom(ItemTable items, ItemSetTypeTable setItemTypes,
        IBagRandom random, IReadOnlySet<int>? excluded)
    {
        List<int> candidates = MapSetCandidates(items, setItemTypes, excluded);
        uint totalWeight = checked((uint)(candidates.Count * 100));
        if (totalWeight == 0) { return -1; }
        uint threshold = unchecked(0u - totalWeight) % totalWeight;
        while (true)
        {
            uint value = random is IBagRandomUInt32 fullWidth
                ? fullWidth.NextUInt32() : unchecked((uint)random.Next());
            ulong product = (ulong)value * totalWeight;
            uint low = (uint)product;
            if (low < threshold) { continue; }
            uint ticket = (uint)(product >> 32);
            return candidates[(int)(ticket / 100)];
        }
    }

    private static List<int> MapSetCandidates(ItemTable items, ItemSetTypeTable setItemTypes,
        IReadOnlySet<int>? excluded)
    {
        var candidates = new List<int>();
        for (int index = 0; index < ItemSetTypeTable.Capacity; index++)
        {
            if (!setItemTypes.IsLinked(index) || excluded?.Contains(index) == true
                || items.Find((ushort)index) is not { } entry || entry.Index > ItemTable.ItemIndexMax)
            { continue; }
            candidates.Add(index);
        }
        return candidates;
    }

    /// <summary>
    /// Map Set early-drop branch <c>sub_1404599C0</c>: select the independent Set
    /// pool item, then roll sections 0..6 at row 2 and emit DS DropType 21.
    /// </summary>
    internal static bool TryGenerateMapSetDrop(ItemTable items, ItemSetTypeTable setItemTypes,
        ItemOptionRateTable rates, IBagRandom random, int map, int x, int y, int owner,
        out ItemSerialProtocol.Drop? drop, IReadOnlySet<int>? excluded = null)
    {
        drop = null;
        int itemIndex = PickMapSetItemRandom(items, setItemTypes, random, excluded);
        if (itemIndex < 0 || items.Find((ushort)itemIndex) is not { } entry) { return false; }

        int rateRow = 2;
        int level = Draw(rates, ItemOptionRateTable.SectionLevel, rateRow, random);
        int skill = Draw(rates, ItemOptionRateTable.SectionSkill, rateRow, random);
        int luck = Draw(rates, ItemOptionRateTable.SectionLuck, rateRow, random);
        int option = Draw(rates, ItemOptionRateTable.SectionJewelOfLife, rateRow, random);
        int excellentCount = Draw(rates, ItemOptionRateTable.SectionExcellent, rateRow, random);
        int setValue = Draw(rates, ItemOptionRateTable.SectionSet, rateRow, random);
        int socketCount = RollMapSetSocketCount(rates, random);

        byte setOption = GenerateMapSetOption(itemIndex, setValue, setItemTypes, random);
        // In the checked-in ItemOptionRate.txt, Section 4 Row 2 is 10000/0/…,
        // so this early Set branch requests zero Excellent options. The native
        // nonzero path additionally calls sub_140246640 and class-specific
        // sub_1402A8280 handlers; those remain an explicit separate boundary.
        int excellent = excellentCount > 0
            ? EventItemBagExRoll.RollExcellentMask(itemIndex, entry, excellentCount, random)
            : 0;
        byte[] sockets = BuildSocketOptions(itemIndex, entry, socketCount);
        drop = new ItemSerialProtocol.Drop(itemIndex, level, skill, luck, option, excellent,
            map, x, y, owner, DropTypeMapSetItem, SetOption: setOption, SocketOptions: sockets);
        return true;
    }

    /// <summary>
    /// Caller reads <c>unk_142C43CC4 + 136 * itemIndex * 4</c>, which is item-table
    /// dword <c>+316</c>; loader <c>sub_14038AB20</c> writes Item.xml <c>TwoHand</c>
    /// to <c>v48[79]</c> (+316), defaulting it to zero. S21 passes
    /// <c>(TwoHand != 0) + 3</c> to section 6.
    /// </summary>
    internal static int SocketRateRow(ItemEntry entry) => entry.TwoHand != 0 ? 4 : 3;

    internal static int RollSocketCount(ItemOptionRateTable rates, ItemEntry entry, int roll) =>
        rates.Roll(ItemOptionRateTable.SectionSocket, SocketRateRow(entry), roll);

    /// <summary><c>sub_1404599C0</c> uses section 6 row 2 directly, independent of TwoHand.</summary>
    internal static int RollMapSetSocketCount(ItemOptionRateTable rates, IBagRandom random) =>
        rates.HasRow(ItemOptionRateTable.SectionSocket, 2)
            ? rates.Roll(ItemOptionRateTable.SectionSocket, 2, random.Next()) : -1;

    /// <summary>Section 5 weighted output is the requested set value, before native option encoding.</summary>
    internal static int RollSetValue(ItemOptionRateTable rates, int row, int roll) =>
        rates.Roll(ItemOptionRateTable.SectionSet, row, roll);

    /// <summary>
    /// Port the caller's set-option packing after <c>sub_1404596C0/700</c>.
    /// Loader <c>sub_140459030</c> stores the authoritative n3_11 values in
    /// <see cref="ItemSetTypeTable"/> (<c>Index</c> and <c>OptionIndex0..2</c>).
    /// </summary>
    internal static byte GenerateSetOption(int itemIndex, int requestedSetValue,
        ItemSetTypeTable setItemTypes, IBagRandom random)
    {
        if ((uint)itemIndex > ItemTable.ItemIndexMax || requestedSetValue == 0
            || !setItemTypes.TryGet(itemIndex, out int option0, out int option1, out int option2))
        { return 0; }

        return PackSetOption(itemIndex, requestedSetValue,
            new SetItemOptionMetadata(itemIndex, option0, option1, option2), random);
    }

    /// <summary>Map Set helper's distinct <c>sub_1404599C0</c> Set byte loop.</summary>
    internal static byte GenerateMapSetOption(int itemIndex, int setValue,
        ItemSetTypeTable setItemTypes, IBagRandom random)
    {
        if (setValue == 0 || !setItemTypes.TryGet(itemIndex,
                out int option0, out int option1, out int option2)) { return 0; }

        int selected = 2; // native n2 = 2
        bool hasOption0 = option0 > 0;
        int candidate = hasOption0 ? 1 : 0; // native n2_5 = (OptionIndex0 > 0)
        if (option1 > 0)
        {
            if (hasOption0 && Mod(random.Next(), 3) != 0) { selected = candidate; }
            candidate = selected;
        }
        if (option2 > 0)
        {
            if (candidate == 0) { candidate = 3; }
            else if (Mod(random.Next(), 3) == 0) { candidate = 3; }
        }

        int packed = candidate == 3 ? 4 * (setValue + 4)
            : candidate == 0 ? 0 : (4 * setValue) | candidate;
        if ((uint)packed > byte.MaxValue) { throw new InvalidDataException("Map Set option exceeds a13 byte"); }
        return (byte)packed;
    }

    /// <summary>Pure packing core mirroring the caller's three-option loop.</summary>
    internal static byte PackSetOption(int itemIndex, int requestedSetValue,
        SetItemOptionMetadata? metadata, IBagRandom random)
    {
        if ((uint)itemIndex > ItemTable.ItemIndexMax || requestedSetValue == 0
            || metadata is not SetItemOptionMetadata row || row.Index != itemIndex)
        { return 0; }

        int selectedOption = 0;
        int[] optionValues = [row.Option0, row.Option1, row.Option2];
        for (int i = 0; i < optionValues.Length; i++)
        {
            if (optionValues[i] <= 0) { continue; }
            if (selectedOption == 0 || Mod(random.Next(), 3) == 0)
            { selectedOption = i + 1; }
        }

        int packed = selectedOption == 3
            ? 4 * (requestedSetValue + 4)
            : selectedOption == 0 ? 0 : (4 * requestedSetValue) | selectedOption;
        if ((uint)packed > byte.MaxValue) { throw new InvalidDataException("Set option output exceeds native a13 byte"); }
        return (byte)packed;
    }

    /// <summary>
    /// Encode <c>sub_1403A0C60</c>: eligible registered items use the paired socket
    /// capacity (<c>dword_144561B1C[2*itemIndex]</c>; the captured S21 registered
    /// entries carry 3); unregistered ItemGroup 25 items cap at five. The native
    /// output starts as five FF bytes and changes the first selected count to FE.
    /// </summary>
    internal static byte[] BuildSocketOptions(int itemIndex, ItemEntry entry, int socketCount)
    {
        byte[] output = (byte[])EmptySocketOptions.Clone();
        if ((uint)itemIndex >= ItemTable.Capacity || entry.Index != itemIndex
            || socketCount <= 0 || socketCount == byte.MaxValue)
        { return output; }

        bool registered = ItemOptionMaskExemptions.IsRegistered(itemIndex);
        if (!registered && entry.ItemGroup != ItemTable.PentagramItemGroup) { return output; }

        int maximum = registered
            ? SocketItemTypeTable.Current.MaxSocketOr(itemIndex, RegisteredSocketCapacity)
            : output.Length;
        int count = Math.Min(socketCount, maximum);
        Array.Fill(output, (byte)0xFE, 0, count);
        return output;
    }

    /// <summary>Build the final Set byte and five socket bytes after native table lookups.</summary>
    internal static GeneratedOptions Generate(ItemOptionRateTable rates, int rateRow,
        int itemIndex, ItemEntry entry, ItemSetTypeTable setItemTypes,
        IBagRandom random, int setRoll, int socketRoll)
    {
        int requestedSetValue = RollSetValue(rates, rateRow, setRoll);
        int socketCount = RollSocketCount(rates, entry, socketRoll);
        return new GeneratedOptions(
            GenerateSetOption(itemIndex, requestedSetValue, setItemTypes, random),
            BuildSocketOptions(itemIndex, entry, socketCount));
    }

    private const int RegisteredSocketCapacity = 3;

    internal readonly record struct SetItemOptionMetadata(int Index, int Option0, int Option1, int Option2);
    internal readonly record struct GeneratedOptions(byte SetOption, byte[] SocketOptions);

    private static int Mod(int value, int divisor) => ((value % divisor) + divisor) % divisor;

    private static int Draw(ItemOptionRateTable rates, int section, int row, IBagRandom random) =>
        rates.HasRow(section, row) ? rates.Roll(section, row, random) : 0;
}
