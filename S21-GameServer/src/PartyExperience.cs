using System.Numerics;

namespace MuServer.GameServer;

/// <summary>Pure S21 reward arithmetic. Inputs are snapshots; no character is changed here.</summary>
internal static class PartyExperience
{
    // sub_1403FA570 has seven combinations; renewal sub_1403FB380 adds four.
    private static readonly int[][] TraditionalCombinations =
    [ [0, 1, 2], [3, 4, 5], [4, 5, 6], [0, 2, 7], [0, 3, 8], [1, 5, 9], [1, 11, 12] ];
    private static readonly int[][] RenewalCombinations =
    [ [10, 8, 7], [13, 3, 2], [14, 7, 8], [15, 13, 6] ];

    public static bool HasSpecialCombination(IEnumerable<int> classes, bool renewal)
    {
        var present = classes.ToHashSet();
        return TraditionalCombinations.Any(c => c.All(present.Contains))
            || renewal && RenewalCombinations.Any(c => c.All(present.Contains));
    }

    /// <summary>sub_1403F95B0 legacy pool before damage/account/rate multipliers.</summary>
    public static long LegacyPool(int monsterLevel, int playerLevel)
    {
        long level = Math.Max(0, monsterLevel);
        long value = level * (level + 25) / 3;
        if (level + 10 < playerLevel) { value = value * (level + 10) / playerLevel; }
        if (level >= 65) { value += level / 4 * (level - 64); }
        value = Math.Max(0, value);
        return value + value / 4;
    }

    /// <summary>sub_1403FA570: low members gain 200 in the denominator only.</summary>
    public static (long Pool, long LevelSum) TraditionalPool(int monsterLevel, int ownerLevel,
        IReadOnlyList<int> effectiveLevels)
    {
        if (effectiveLevels.Count == 0) { return (0, 0); }
        int highest = effectiveLevels.Max();
        long sum = effectiveLevels.Sum(l => (long)l + (l + 200 < highest ? 200 : 0));
        if (sum <= 0) { return (0, 0); }
        long level = Math.Max(0, monsterLevel);
        long value = level * (level + 25) / 3;
        long average = sum / effectiveLevels.Count;
        if (level + 10 < average) { value = value * (level + 10) / average; }
        if (level >= 65)
        {
            value += effectiveLevels.Count == 1 ? level / 4 * (level - 64) : 200 - ownerLevel / 5;
        }
        value = Math.Max(0, value);
        return (value + value / 4, sum);
    }

    public static int TraditionalShare(long pool, long levelSum, int memberLevel, int count,
        int partyRate, int accountRate, long experiencePercent)
    {
        if (levelSum <= 0 || memberLevel <= 0 || count <= 0) { return 0; }
        // Preserve the two native integer division boundaries, including /100
        // before applying the per-character experience percentage.
        BigInteger value = (BigInteger)Math.Max(0, pool) * Math.Max(0, accountRate)
            * Math.Max(0, partyRate) * count * memberLevel / levelSum / 100;
        return (int)BigInteger.Min(value * Math.Max(0, experiencePercent) / 100, int.MaxValue);
    }

    public static int LegacyShare(int monsterLevel, int playerLevel, long damage, float maxLife,
        int accountRate, long experiencePercent)
    {
        if (damage <= 0 || !float.IsFinite(maxLife) || maxLife < 1) { return 0; }
        BigInteger value = (BigInteger)LegacyPool(monsterLevel, playerLevel)
            * Math.Max(0, accountRate) * Math.Min(damage, (long)maxLife) / (long)maxLife;
        return (int)BigInteger.Min(value * Math.Max(0, experiencePercent) / 100, int.MaxValue);
    }
}
