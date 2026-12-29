namespace MuServer.GameServer;

internal static class SelfTestPartyRewards
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("party-rewards: " + message); }
        }

        GameObjectPartyTable.Clear();
        try
        {
            Check(GameObjectPartyTable.TryCreate(17, out int party) && party == 0,
                "new party takes the first available party number and starts with its leader");
            Check(GameObjectPartyTable.IsParty(party)
                && GameObjectPartyTable.GetMemberIndex(party, 0) == 17,
                "leader is an active member in slot zero");
            Check(GameObjectPartyTable.TryAddMember(party, 23)
                && GameObjectPartyTable.TryAddMember(party, 29)
                && !GameObjectPartyTable.TryAddMember(party, 23),
                "new members append to the roster while duplicate joins are rejected");
            Check(GameObjectPartyTable.GetMembers(party).SequenceEqual([17, 23, 29]),
                "ordered member snapshot follows the native five-slot enumeration");
            Check(GameObjectPartyTable.TryRemoveMember(party, 23)
                && GameObjectPartyTable.GetMembers(party).SequenceEqual([17, 29]),
                "removing a member compacts slots without changing remaining order");
            Check(GameObjectPartyTable.TryRemoveMember(party, 17)
                && GameObjectPartyTable.TryRemoveMember(party, 29)
                && !GameObjectPartyTable.IsParty(party),
                "removing the final member releases the party entry");

            Check(GameObjectPartyTable.TryCreate(101, out int concurrentParty),
                "concurrent roster test creates a fresh leader party");
            int successfulJoins = 0;
            Parallel.For(200, 220, candidate =>
            {
                if (GameObjectPartyTable.TryAddMember(concurrentParty, candidate))
                {
                    Interlocked.Increment(ref successfulJoins);
                }
            });
            int[] concurrentMembers = GameObjectPartyTable.GetMembers(concurrentParty);
            Check(successfulJoins == TradePartyProtocol.PartyListMaxMembers - 1
                && concurrentMembers.Length == TradePartyProtocol.PartyListMaxMembers
                && concurrentMembers[0] == 101 && concurrentMembers.Distinct().Count() == concurrentMembers.Length,
                "parallel joins serialize against the same five-slot roster without duplicates or overflow");
            return checks;
        }
        finally
        {
            GameObjectPartyTable.Clear();
        }
    }
}
