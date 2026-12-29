using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// Self-tests for the WZMD5 login branch (comparison ledger gap G1).
/// <para>
/// The MD5 core is cross-checked against <see cref="MD5.HashData(ReadOnlySpan{byte})"/>
/// with the standard IV, including the 55/56/64-byte padding boundaries. The
/// custom-IV golden vectors were re-derived by
/// <c>S21-JoinServer/tools/js_wzmd5_oracle.py</c>, which implements MD5 without
/// using this class and seeds itself from the key table read out of
/// <c>dump/unpacked_JoinServer.exe</c>; that script's standard-IV path is checked
/// against hashlib, so these vectors are not produced by the code under test.
/// The whole-table SHA-256 below pins all 1024 dwords at once -- three spot checks
/// cannot catch a typo in an unexamined group.
/// </para>
/// <para>
/// The main self-test entry point (<c>SelfTest.Run</c>) is owned by another
/// change and is expected to call <see cref="Run"/> separately.
/// </para>
/// </summary>
internal static class WzMd5SelfTest
{
    public static void Run()
    {
        VerifyStandardIvEquivalence();
        VerifyKeyTable();
        VerifyAccountKey();
        VerifyStoredDigestParsing();
        VerifyVerification();
        Console.WriteLine(
            "WZMD5 SELF-TEST PASSED: standard-IV MD5 equivalence (55/56/64 boundaries, UTF-8), " +
            "1024-entry key table, account key derivation, native uppercase-hex parsing, " +
            "per-account WZMD5 verification.");
    }

    private static void VerifyStandardIvEquivalence()
    {
        AssertStandardIv(ReadOnlySpan<byte>.Empty, "empty");
        AssertStandardIv(Encoding.UTF8.GetBytes("abc"), "ASCII abc");
        AssertStandardIv(Encoding.UTF8.GetBytes("password-123456"), "ASCII password");
        AssertStandardIv(BuildBytes(55), "55-byte input");
        AssertStandardIv(BuildBytes(56), "56-byte input");
        AssertStandardIv(BuildBytes(64), "64-byte input");
        AssertStandardIv(Encoding.UTF8.GetBytes("pässwörd-密码"), "UTF-8 input");

        Span<byte> emptyDigest = stackalloc byte[16];
        WzMd5.ComputeDigestWithStandardIv(ReadOnlySpan<byte>.Empty, emptyDigest);
        Assert(
            Convert.ToHexString(emptyDigest) == "D41D8CD98F00B204E9800998ECF8427E",
            "empty input known-answer MD5");
    }

    private static void VerifyKeyTable()
    {
        Assert(WzMd5.KeyTable.Length == 1024, "MD5_KEYVAL has 1024 entries");
        Assert(
            WzMd5.KeyTable[0] == 0xB53E0951 && WzMd5.KeyTable[1] == 0x17115C7A &&
            WzMd5.KeyTable[2] == 0xF065DA08 && WzMd5.KeyTable[3] == 0x89294E3A,
            "MD5_KEYVAL first group (key 0)");
        Assert(
            WzMd5.KeyTable[260] == 0xA525A9CC && WzMd5.KeyTable[261] == 0x0ABD5CBC &&
            WzMd5.KeyTable[262] == 0x0D35DA46 && WzMd5.KeyTable[263] == 0x41B6303E,
            "MD5_KEYVAL group 65 (tester)");
        Assert(
            WzMd5.KeyTable[1020] == 0xB5BD7B84 && WzMd5.KeyTable[1021] == 0xDDDC1406 &&
            WzMd5.KeyTable[1022] == 0xFCE89E3E && WzMd5.KeyTable[1023] == 0x94102459,
            "MD5_KEYVAL last group (key 255)");

        byte[] littleEndian = new byte[WzMd5.KeyTable.Length * 4];
        for (int index = 0; index < WzMd5.KeyTable.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(littleEndian.AsSpan(index * 4, 4), WzMd5.KeyTable[index]);
        }

        Assert(
            Convert.ToHexString(SHA256.HashData(littleEndian)) == KeyTableSha256,
            "MD5_KEYVAL is the native table (unpacked_JoinServer.exe dword_1400220B0, 4096 bytes)");
    }

    // sha256 of the 1024 little-endian dwords at dump/unpacked_JoinServer.exe
    // file offset 0x20AB0; reproduced by tools/js_wzmd5_oracle.py.
    private const string KeyTableSha256 =
        "84B290CAE45541B491DAE7E235D623B7B51B432FAC0D3CB32C1AB4CF44A586B1";

    private static void VerifyAccountKey()
    {
        Assert(WzMd5.AccountKey("1111") == 110, "account key for 1111");
        Assert(WzMd5.AccountKey("tester") == 65, "account key for tester");
        Assert(WzMd5.AccountKey("PlayerOne") == 121, "account key for PlayerOne");
        Assert(
            WzMd5.AccountKey("PLAYERONE") == WzMd5.AccountKey("playerone"),
            "account key uses the normalized lowercase account");
    }

    private static void VerifyStoredDigestParsing()
    {
        Span<byte> digest = stackalloc byte[16];

        Assert(
            WzMd5.TryParseStoredDigest("0123456789ABCDEF0123456789ABCDEF", digest),
            "32 uppercase hex characters parse");
        Assert(
            digest.SequenceEqual(PaddedDigest("0123456789ABCDEF0123456789ABCDEF")),
            "32 uppercase hex characters decode in order");

        Assert(WzMd5.TryParseStoredDigest("0123", digest), "short stored digest parses");
        Assert(digest.SequenceEqual(PaddedDigest("0123")), "short stored digest zero-fills the remainder");

        Assert(WzMd5.TryParseStoredDigest("01234", digest), "odd-length stored digest parses");
        Assert(
            digest.SequenceEqual(PaddedDigest("01234")),
            "odd-length stored digest keeps the high nibble of the last byte");

        Assert(
            WzMd5.TryParseStoredDigest("0123\0FFFF", digest),
            "NUL terminates the stored digest");
        Assert(
            digest.SequenceEqual(PaddedDigest("0123")),
            "characters after NUL are ignored");

        Assert(
            WzMd5.TryParseStoredDigest("0123456789ABCDEF0123456789ABCDEF0000", digest),
            "overlong stored digest parses");
        Assert(
            digest.SequenceEqual(PaddedDigest("0123456789ABCDEF0123456789ABCDEF")),
            "overlong stored digest stops after 16 bytes");

        // The native decoder has no lowercase branch: 'a'..'f' are >= 'A', so
        // they decode as 42..47 instead of 10..15. Those values spill across
        // both nibbles (0xC0 | 0x2D = 0xED), which is asserted explicitly to
        // keep the case-sensitive behaviour from being "fixed" later.
        Assert(WzMd5.TryParseStoredDigest("abcdef", digest), "lowercase stored digest uses native arithmetic");
        Assert(
            digest.SequenceEqual(PaddedDigest("ABEDEF")),
            "lowercase letters decode through c - 'A' + 10 and spill across nibbles");

        Assert(!WzMd5.TryParseStoredDigest("", digest), "empty stored digest returns false");
        Assert(digest.SequenceEqual(new byte[16]), "empty stored digest leaves zero bytes");
        Assert(!WzMd5.TryParseStoredDigest(null, digest), "null stored digest returns false");
        Assert(digest.SequenceEqual(new byte[16]), "null stored digest leaves zero bytes");
    }

    private static void VerifyVerification()
    {
        const string password = "password-123456";
        string valid = WzMd5.ComputeHex(password, "tester");
        Assert(valid == "D48703DD41766790812C58AB61661779", "WZMD5 golden vector for tester");
        Assert(WzMd5.Verify(password, valid, "tester"), "matching password accepted");
        Assert(WzMd5.Verify(password, valid, "Tester"), "verification normalizes the account");
        Assert(!WzMd5.Verify("password-123457", valid, "tester"), "wrong password rejected");
        Assert(!WzMd5.Verify(password, valid, "other"), "different account key rejected");
        Assert(
            !WzMd5.Verify(password, valid.ToLowerInvariant(), "tester"),
            "lowercase stored digest rejected (native has no case folding)");

        string standard = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(password)));
        Assert(standard == "2CC461D9DB309CDE8D76E4813A5313E3", "standard MD5 known-answer vector");
        Assert(
            !WzMd5.Verify(password, standard, "tester"),
            "standard MD5 digest rejected in WZMD5 mode");

        Assert(!WzMd5.Verify(password, "not-a-valid-hash", "tester"), "malformed stored value rejected");
        Assert(!WzMd5.Verify(password, "", "tester"), "empty stored value rejected");
        Assert(!WzMd5.Verify(password, null, "tester"), "null stored value rejected");

        const string simplePassword = "1111";
        string simpleHash = WzMd5.ComputeHex(simplePassword, "1111");
        Assert(simpleHash == "223117F560D2F62F8DDAB8D731D89A01", "WZMD5 golden vector for 1111");
        Assert(WzMd5.Verify(simplePassword, simpleHash, "1111"), "1111 golden vector verifies");

        string playerHash = WzMd5.ComputeHex("secret", "PlayerOne");
        Assert(playerHash == "96C9EE5932BA5C587F0AD8E475108771", "WZMD5 golden vector for PlayerOne");
        Assert(WzMd5.Verify("secret", playerHash, "playerone"), "PlayerOne golden vector verifies");
    }

    private static void AssertStandardIv(ReadOnlySpan<byte> input, string label)
    {
        Span<byte> actual = stackalloc byte[16];
        WzMd5.ComputeDigestWithStandardIv(input, actual);
        byte[] expected = MD5.HashData(input);
        Assert(actual.SequenceEqual(expected), $"standard-IV MD5 equivalence for {label}");
    }

    private static byte[] BuildBytes(int length)
    {
        byte[] data = new byte[length];
        for (int index = 0; index < length; index++)
        {
            data[index] = (byte)((index * 37) + 11);
        }

        return data;
    }

    /// <summary>Hex prefix in a zero-filled 16-byte digest, matching native zero-fill.</summary>
    private static byte[] PaddedDigest(string hex) => Convert.FromHexString(hex.PadRight(32, '0'));

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("WZMD5 self test failed: " + message);
        }
    }
}
