namespace MuServer.GameServer;

/// <summary>S21 CRandomManager sub_1400294C0 bounded uint32 draw (multiply high with rejection).</summary>
internal static class NativeWeightedRandom
{
    internal static int Next(int bound, IBagRandom random)
    {
        if (bound <= 0) { return 0; }
        uint Read() => random is IBagRandomUInt32 fullWidth
            ? fullWidth.NextUInt32() : unchecked((uint)random.Next());
        uint unsignedBound = (uint)bound;
        ulong product = (ulong)Read() * unsignedBound;
        uint low = (uint)product;
        if (low < unsignedBound)
        {
            uint threshold = unchecked(0u - unsignedBound) % unsignedBound;
            while (low < threshold)
            {
                product = (ulong)Read() * unsignedBound;
                low = (uint)product;
            }
        }
        return (int)(product >> 32);
    }
}
