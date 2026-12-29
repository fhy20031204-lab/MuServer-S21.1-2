using MuServer.Protocol;

namespace MuServer.ChatServer;

internal static class SelfTest
{
    public static void Run()
    {
        var decoder = new MuPacketStreamDecoder();
        decoder.Append([0xC1, 0x05]);
        Assert(!decoder.TryRead(out _), "partial C1 frame must wait");
        decoder.Append([0x04, 0xAA, 0xBB]);
        Assert(decoder.TryRead(out MuPacketFrame? shortFrame), "C1 frame missing");
        Assert(shortFrame is { HeadCode: 0x04, Size: 5 }, "C1 frame decoded incorrectly");

        decoder.Append([0xC2, 0x00, 0x06, 0x02, 0x10, 0x20]);
        Assert(decoder.TryRead(out MuPacketFrame? longFrame), "C2 frame missing");
        Assert(longFrame is { HeadCode: 0x02, Size: 6 }, "C2 frame decoded incorrectly");

        decoder.Append([0xC3, 0x04, 0x00, 0xAA]);
        Assert(decoder.TryRead(out MuPacketFrame? shortEncrypted) &&
               shortEncrypted is { Header: MuPacketHeader.ShortEncrypted, Size: 4 },
            "C3 frame decoded incorrectly");
        decoder.Append([0xC4, 0x00, 0x05, 0x00, 0xAA]);
        Assert(decoder.TryRead(out MuPacketFrame? longEncrypted) &&
               longEncrypted is { Header: MuPacketHeader.LongEncrypted, Size: 5 },
            "C4 frame decoded incorrectly");

        decoder.Append([0xC1, 0x03, 0x05, 0xC1, 0x03, 0x05]);
        Assert(decoder.TryRead(out _) && decoder.TryRead(out _) && decoder.BufferedBytes == 0,
            "coalesced frames were not split correctly");

        bool invalidRejected = false;
        decoder.Append([0x99, 0x03, 0x00]);
        try
        {
            decoder.TryRead(out _);
        }
        catch (InvalidDataException)
        {
            invalidRejected = true;
        }

        Assert(invalidRejected, "invalid packet header was accepted");

        var strictDecoder = new MuPacketStreamDecoder(skipLeadingGarbage: false);
        strictDecoder.Append([0x00, 0xC1, 0x03, 0x05]);
        bool leadingRejected = false;
        try
        {
            strictDecoder.TryRead(out _);
        }
        catch (InvalidDataException)
        {
            leadingRejected = true;
        }

        Assert(leadingRejected, "strict decoder accepted leading garbage");

        VerifyDesKnownVector();
        VerifyDesxKnownVector();
        VerifyDesxRoundTrip();
        VerifyShortEncryptedRoundTrip();
        VerifyZeroPaddingRoundTrip();
        VerifyLongEncryptedRoundTrip();
        VerifyDesxRejections();
        VerifyChatStreamDecoder();

        Console.WriteLine(
            "SELF-TEST PASSED: C1/C2/C3/C4 framing, split/coalesced TCP data, invalid header, " +
            "DES FIPS vector, DESX whitening, C3/C4 unwrap, chat-server stream decoder " +
            "(short-size wait, native size floors/ceilings, backlog compaction).");
    }

    /// <summary>
    /// Report #31 A-12: --self-test only ever exercised the Common decoder, so the
    /// highest-risk parser of this server (ChatPacketStreamDecoder, with its native
    /// 3-byte floor and 9216-byte ceiling) had no unit-level protection at all.
    /// </summary>
    private static void VerifyChatStreamDecoder()
    {
        var decoder = new ChatPacketStreamDecoder(waitOnShortSize: true);
        decoder.Append([0xC1, 0x05]);
        Assert(!decoder.TryRead(out _), "chat decoder must wait for a partial C1 frame");
        decoder.Append([0x04, 0xAA, 0xBB]);
        Assert(decoder.TryRead(out MuPacketFrame? shortFrame) && shortFrame is { HeadCode: 0x04, Size: 5 } &&
               decoder.BufferedBytes == 0, "chat decoder C1 decode failed");

        // Native sub_140014870 gives every header type one shared minimum of 3.
        var shortSize = new ChatPacketStreamDecoder(waitOnShortSize: true);
        shortSize.Append([0xC1, 0x02, 0x05]);
        Assert(!shortSize.TryRead(out _) && shortSize.BufferedBytes == 3,
            "chat decoder did not wait on a below-minimum declared size");
        Assert(shortSize.TryTakeSizeRejection(out byte header, out int size, out byte head, out bool tooLarge) &&
               header == 0xC1 && size == 2 && head == 0x05 && !tooLarge,
            "chat decoder lost the [1] size rejection fields");

        var overLimit = new ChatPacketStreamDecoder(maximumPacketSize: 0x2400);
        overLimit.Append([0xC2, 0x24, 0x01]);
        bool rejected = false;
        try { overLimit.TryRead(out _); } catch (InvalidDataException) { rejected = true; }
        Assert(rejected && overLimit.TryTakeSizeRejection(out _, out int oversized, out _, out bool large) &&
               large && oversized == 0x2401,
            "chat decoder did not apply the 9216-byte ceiling as native [2]");

        // A long header declaring exactly 3 is consumed (native over-read defect).
        var size3 = new ChatPacketStreamDecoder(waitOnShortSize: true);
        size3.Append([0xC2, 0x00, 0x03]);
        Assert(size3.TryRead(out MuPacketFrame? longFrame) && longFrame is { Size: 3, HeaderSize: 4 },
            "chat decoder stalled on a C2 frame declaring size 3");

        // Coalesced input plus a deliberately split frame, then a full backlog drain:
        // this is the path that used to copy the whole buffer twice per frame.
        var stream = new ChatPacketStreamDecoder(waitOnShortSize: true);
        for (int index = 0; index < 500; index++)
        {
            stream.Append([0xC1, 0x03, 0x04]);
        }

        int frames = 0;
        while (stream.TryRead(out _))
        {
            frames++;
        }

        Assert(frames == 500 && stream.BufferedBytes == 0, "chat decoder lost frames in a coalesced burst");
        stream.Append([0xC2, 0x00]);
        stream.Append([0x0A, 0x02, 1, 2, 3, 4, 5, 6, 7, 8]);
        Assert(stream.TryRead(out MuPacketFrame? splitFrame) && splitFrame is { Size: 10, HeadCode: 0x02 },
            "chat decoder could not reassemble a split long frame");
    }

    private static void VerifyDesKnownVector()
    {
        byte[] key = Convert.FromHexString("133457799BBCDFF1");
        byte[] plaintext = Convert.FromHexString("0123456789ABCDEF");
        byte[] expected = Convert.FromHexString("85E813540F0AB405");
        byte[] actual = ChatDesx.DesEncryptBlock(plaintext, key);
        Assert(actual.AsSpan().SequenceEqual(expected), "FIPS DES known vector failed");
    }

    private static void VerifyDesxKnownVector()
    {
        // C = DES_K(P ^ W1) with W2 = 0. The whitening direction is the native
        // one; a round-trip alone cannot distinguish it from the mu_crypto bug.
        byte[] plaintext = Convert.FromHexString("0011223344556677");
        byte[] expected = Convert.FromHexString("923C89D7E3C0CD86");
        byte[] ciphertext = ChatDesx.EncryptBlocks(plaintext);
        Assert(ciphertext.AsSpan().SequenceEqual(expected), "DESX known-answer vector failed");
        Assert(ChatDesx.DecryptBlocks(ciphertext).AsSpan().SequenceEqual(plaintext),
            "DESX known-answer decrypt failed");
    }

    private static void VerifyDesxRoundTrip()
    {
        byte[] plaintext = new byte[32];
        for (int index = 0; index < plaintext.Length; index++)
        {
            plaintext[index] = (byte)((index * 7) + 3);
        }

        byte[] ciphertext = ChatDesx.EncryptBlocks(plaintext);
        Assert(ciphertext.Length == plaintext.Length, "DESX ciphertext length mismatch");
        Assert(!ciphertext.AsSpan().SequenceEqual(plaintext), "DESX did not change the plaintext");
        Assert(ChatDesx.DecryptBlocks(ciphertext).AsSpan().SequenceEqual(plaintext),
            "DESX roundtrip mismatch");
    }

    private static void VerifyShortEncryptedRoundTrip()
    {
        // 14-byte C1 chat: 13 plaintext bytes -> 16 ciphertext bytes + 1 pad byte.
        byte[] frame = new byte[14];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = 0x04;
        frame[3] = 0x07;
        frame[4] = 9;
        for (int index = 0; index < 9; index++)
        {
            frame[5 + index] = (byte)('a' + index);
        }

        byte[] wrapped = ChatDesx.WrapClientFrame(frame);
        Assert(wrapped[0] == 0xC3, "C3 wrap header mismatch");
        Assert(wrapped.Length == 19, "C3 wrapped length mismatch");
        Assert(wrapped[1] == 19, "C3 wrapped size byte mismatch");
        Assert(wrapped[^1] == 3, "C3 pad count mismatch");

        var wire = new MuPacketFrame(
            MuPacketHeader.ShortEncrypted, wrapped.Length, 3, wrapped[2], wrapped);
        MuPacketFrame unwrapped = UnwrapFrame(wire, "C3 unwrap failed");

        Assert(unwrapped.Header == MuPacketHeader.ShortPlain, "C3 unwrap header mismatch");
        Assert(unwrapped.Size == frame.Length + 1, "C3 unwrap size quirk mismatch");
        Assert(unwrapped.HeaderSize == 3, "C3 unwrap header size mismatch");
        Assert(unwrapped.HeadCode == frame[2], "C3 unwrap head code mismatch");
        Assert(unwrapped.Raw.Length == unwrapped.Size, "C3 unwrap raw length mismatch");
        Assert(unwrapped.Raw[0] == 0xC1 && unwrapped.Raw[1] == unwrapped.Size,
            "C3 unwrap length header mismatch");
        Assert(unwrapped.Raw.AsSpan(2, frame.Length - 2).SequenceEqual(frame.AsSpan(2)),
            "C3 unwrap payload mismatch");
    }

    private static void VerifyZeroPaddingRoundTrip()
    {
        // 4-byte chat => 8 plaintext bytes => pad count 0 (no padding). The
        // native copy reads one byte past the decrypted block; the rewrite
        // must keep the frame usable and zero that extra byte.
        byte[] frame = new byte[9];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = 0x04;
        frame[3] = 0x00;
        frame[4] = 4;
        frame[5] = (byte)'a';
        frame[6] = (byte)'b';
        frame[7] = (byte)'c';
        frame[8] = (byte)'d';

        byte[] wrapped = ChatDesx.WrapClientFrame(frame);
        Assert(wrapped[0] == 0xC3 && wrapped.Length == 11 && wrapped[^1] == 0,
            "C3 zero-padding wrap mismatch");

        var wire = new MuPacketFrame(
            MuPacketHeader.ShortEncrypted, wrapped.Length, 3, wrapped[2], wrapped);
        MuPacketFrame unwrapped = UnwrapFrame(wire, "C3 zero-padding unwrap failed");
        Assert(unwrapped.Size == frame.Length + 1 && unwrapped.HeadCode == frame[2],
            "C3 zero-padding reconstructed header mismatch");
        Assert(unwrapped.Raw.AsSpan(2, frame.Length - 2).SequenceEqual(frame.AsSpan(2)),
            "C3 zero-padding payload mismatch");
        Assert(unwrapped.Raw[^1] == 0, "zero-padding extra byte should be zeroed");
    }

    private static void VerifyLongEncryptedRoundTrip()
    {
        // 30-byte C2: 28 plaintext bytes -> 32 ciphertext bytes + 1 pad byte.
        byte[] frame = new byte[30];
        frame[0] = 0xC2;
        frame[1] = 0;
        frame[2] = (byte)frame.Length;
        frame[3] = 0x02;
        for (int index = 4; index < frame.Length; index++)
        {
            frame[index] = (byte)(0x40 + index);
        }

        byte[] wrapped = ChatDesx.WrapClientFrame(frame);
        Assert(wrapped[0] == 0xC4, "C4 wrap header mismatch");
        Assert(wrapped.Length == 36, "C4 wrapped length mismatch");
        Assert(wrapped[1] == 0 && wrapped[2] == 36, "C4 wrapped size bytes mismatch");
        Assert(wrapped[^1] == 4, "C4 pad count mismatch");

        var wire = new MuPacketFrame(
            MuPacketHeader.LongEncrypted, wrapped.Length, 4, wrapped[3], wrapped);
        MuPacketFrame unwrapped = UnwrapFrame(wire, "C4 unwrap failed");

        Assert(unwrapped.Header == MuPacketHeader.LongPlain, "C4 unwrap header mismatch");
        Assert(unwrapped.Size == frame.Length + 1, "C4 unwrap size quirk mismatch");
        Assert(unwrapped.HeaderSize == 4, "C4 unwrap header size mismatch");
        Assert(unwrapped.HeadCode == frame[3], "C4 unwrap head code mismatch");
        Assert(unwrapped.Raw.Length == unwrapped.Size, "C4 unwrap raw length mismatch");
        Assert(unwrapped.Raw[0] == 0xC2 && unwrapped.Raw[1] == 0 && unwrapped.Raw[2] == unwrapped.Size,
            "C4 unwrap length header mismatch");
        Assert(unwrapped.Raw.AsSpan(3, frame.Length - 3).SequenceEqual(frame.AsSpan(3)),
            "C4 unwrap payload mismatch");
    }

    private static void VerifyDesxRejections()
    {
        byte[] plain = new byte[14];
        plain[0] = 0xC1;
        plain[1] = (byte)plain.Length;
        plain[2] = 0x04;
        var plainFrame = new MuPacketFrame(MuPacketHeader.ShortPlain, plain.Length, 3, plain[2], plain);
        Assert(!ChatDesx.TryUnwrap(plainFrame, out _), "plain C1 frame was treated as encrypted");

        bool nonBlockRejected = false;
        try
        {
            ChatDesx.EncryptBlocks(new byte[7]);
        }
        catch (ArgumentException)
        {
            nonBlockRejected = true;
        }

        Assert(nonBlockRejected, "non-multiple-of-8 EncryptBlocks input was accepted");

        // C4 size 2052 => reconstructed size 2051, which native sub_14000F180 rejects.
        byte[] oversized = new byte[2052];
        oversized[0] = 0xC4;
        oversized[1] = 0x08;
        oversized[2] = 0x04;
        var oversizedFrame = new MuPacketFrame(
            MuPacketHeader.LongEncrypted, oversized.Length, 4, oversized[3], oversized);
        Assert(!ChatDesx.TryUnwrap(oversizedFrame, out _),
            "oversized reconstructed frame was accepted");
    }

    private static MuPacketFrame UnwrapFrame(MuPacketFrame frame, string message)
    {
        if (!ChatDesx.TryUnwrap(frame, out MuPacketFrame? unwrapped) || unwrapped is null)
        {
            throw new InvalidOperationException("Self-test failed: " + message);
        }

        return unwrapped;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self-test failed: " + message);
        }
    }
}
