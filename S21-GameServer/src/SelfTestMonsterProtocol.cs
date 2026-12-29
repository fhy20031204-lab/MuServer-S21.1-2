namespace MuServer.GameServer;

internal static class SelfTestMonsterProtocol
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("monster-protocol: " + message); }
        }

        byte[] frame = MonsterProtocol.BuildDamage(
            target: 0x1234,
            damage: 0x01020304,
            life: 0x11223344,
            shield: 0x55667788,
            a3: 1,
            kind: 0x2345,
            n65000: 0x1234,
            a7: 0x66);
        byte[] expected = Convert.FromHexString(
            "C124F3923400000004030201234512346600000044332211887766550403020134120000");
        Check(frame.AsSpan().SequenceEqual(expected),
            "36-byte native layout, field byte order, duplicate damage, and zeroed stack gaps");

        byte[] clamped = MonsterProtocol.BuildDamage(0, 0, 0, n65000: 65001);
        byte[] expectedClamped = Convert.FromHexString(
            "C124F30000000000000000000000FDE800000000000000000000000000000000E9FD0000");
        Check(clamped.AsSpan().SequenceEqual(expectedClamped),
            "native u16 field caps at 65000 while the trailing i32 keeps the original argument");

        byte[] basic = MonsterProtocol.BuildBasicDamage(
            target: 0x1234, damage: 0x01020304, life: 0x11223344,
            shield: 0x55667788, elementalPattern: 0);
        byte[] expectedBasic = Convert.FromHexString(
            "C124F3123400000004030201000400000000000044332211887766550403020100000000");
        Check(basic.AsSpan().SequenceEqual(expectedBasic),
            "basic physical hit selects kind 4 and fixes a3, n65000, and a7 to zero");

        byte[] elementalPatternTwo = MonsterProtocol.BuildBasicDamage(
            0x1234, 0x01020304, 0x11223344, 0x55667788, elementalPattern: 2);
        byte[] expectedKindZero = Convert.FromHexString(
            "C124F3123400000004030201000000000000000044332211887766550403020100000000");
        Check(elementalPatternTwo.AsSpan().SequenceEqual(expectedKindZero),
            "ElementalPattern 2 keeps native kind at zero");

        byte[] miss = MonsterProtocol.BuildBasicDamage(
            0x1234, 0, 0x11223344, 0x55667788, elementalPattern: 0);
        byte[] expectedMiss = Convert.FromHexString(
            "C124F3123400000000000000000000000000000044332211887766550000000000000000");
        Check(miss.AsSpan().SequenceEqual(expectedMiss),
            "zero-damage miss keeps native kind at zero");

        return checks;
    }
}
