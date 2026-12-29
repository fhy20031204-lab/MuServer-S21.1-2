namespace MuServer.GameServer;

internal static class SelfTestOrdinaryDropOptions
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        { checks++; if (!condition) { throw new InvalidOperationException("ordinary-drop-options: " + message); } }
        var item380 = Item380TypeTable.Parse("0 22 2 * 1 15\n0 22 3 40 4 *\nend\n");
        Check(item380.Count == 1 && item380.TryGet(22, out var linked)
            && linked.OptionIndex1 == 3 && linked.OptionIndex2 == 4
            && linked.OptionValue1 == 40 && linked.OptionValue2 == -1,
            "380 table preserves the native column permutation, wildcard and last-row-wins semantics");
        var items = ItemTable.Parse("<ItemList><Section Index='0'>" +
            "<Item Index='0' Drop='1' Level='75'/>" +
            "<Item Index='22' Drop='1' Level='75'/>" +
            "<Item Index='26' Drop='1' Level='75'/>" +
            "</Section><Section Index='12'><Item Index='0' Drop='1' Level='75'/></Section></ItemList>");
        var pool = ItemDropPool.Build(items, item380);
        Check(pool.RegisteredCount(75) == 4 && pool.Candidates(75).SequenceEqual(new[] { 0, 22, 6144 }),
            "common pool excludes socket-linked item 26 but keeps 380 and special-family items");
        Check(pool.ExcellentCandidates(75).SequenceEqual(new[] { 0 }) && pool.Pick(75, 99, excellent: true) == 0,
            "excellent pool independently excludes 380, socket-linked and index>=6144 items");
        Check(pool.Pick(75, 2, socketMap: true) == 26,
            "socket-enabled map keeps registered candidates that the common path excludes");
        Check(pool.Pick(75, 2, excellent: true, socketMap: true) == 0,
            "excellent candidate filtering takes precedence over socket-map bypass");
        Check(pool.Pick(100, 0, excellent: true) == -1 && pool.Pick(75, 0, excellent: true) == 0,
            "the level-25 bucket is distinct from the monster's unadjusted bucket");
        string deployed = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "380 Items - Setting", "380ItemType.txt");
        var shipped = Item380TypeTable.Load(deployed, null);
        Check(shipped.Count > 20 && shipped.IsRegistered(22), "S21 380 exclusion data must ship with the executable");
        var draws = new UIntRandom(0, uint.MaxValue, 1);
        Check(NativeWeightedRandom.Next(10, draws) == 9 && draws.Calls == 2,
            "native bounded draw rejects low product below threshold instead of applying modulo");
        Check(NativeWeightedRandom.Next(10, draws) == 0 && draws.Calls == 3,
            "native multiply-high uses the full uint32 range");
        return checks;
    }

    private sealed class UIntRandom(params uint[] values) : IBagRandom, IBagRandomUInt32
    {
        internal int Calls { get; private set; }
        public int Next() => unchecked((int)NextUInt32());
        public uint NextUInt32() => Calls < values.Length ? values[Calls++]
            : throw new InvalidOperationException("weighted random script exhausted");
    }
}
