using System.Security.Cryptography;
using MuServer.Protocol;

namespace MuServer.ChatServer;

/// <summary>
/// Native ChatServer DESX layer used by C3/C4 client frames.
/// Key material is the 24-byte blob built in sub_14000F9C0: W1 || K || W2,
/// where K is a single DES key and W2 is all zeroes.
/// </summary>
internal static class ChatDesx
{
    private static readonly byte[] DesKey = [0x65, 0xF4, 0xAC, 0x3F, 0x71, 0xF2, 0x7B, 0xCE];
    private static readonly byte[] Whitening = [0x0C, 0xB0, 0x66, 0xCC, 0xEF, 0x92, 0x8C, 0x5C];

    internal static byte[] DesEncryptBlock(ReadOnlySpan<byte> block) => DesEncryptBlock(block, DesKey);

    internal static byte[] DesEncryptBlock(ReadOnlySpan<byte> block, ReadOnlySpan<byte> key)
    {
        if (block.Length != 8)
        {
            throw new ArgumentException("DES block must be exactly 8 bytes.", nameof(block));
        }

        using DES des = CreateDes(key);
        return des.EncryptEcb(block, PaddingMode.None);
    }

    internal static byte[] DesDecryptBlock(ReadOnlySpan<byte> block) => DesDecryptBlock(block, DesKey);

    internal static byte[] DesDecryptBlock(ReadOnlySpan<byte> block, ReadOnlySpan<byte> key)
    {
        if (block.Length != 8)
        {
            throw new ArgumentException("DES block must be exactly 8 bytes.", nameof(block));
        }

        using DES des = CreateDes(key);
        return des.DecryptEcb(block, PaddingMode.None);
    }

    public static byte[] EncryptBlocks(ReadOnlySpan<byte> data)
    {
        EnsureBlockMultiple(data.Length, nameof(data));
        if (data.IsEmpty)
        {
            return [];
        }

        // Encrypt context: pre-whiten with W1, post-whiten with W2 = 0.
        byte[] buffer = data.ToArray();
        XorWhitening(buffer);
        using DES des = CreateDes(DesKey);
        return des.EncryptEcb(buffer, PaddingMode.None);
    }

    public static byte[] DecryptBlocks(ReadOnlySpan<byte> data)
    {
        EnsureBlockMultiple(data.Length, nameof(data));
        if (data.IsEmpty)
        {
            return [];
        }

        // Decrypt context swaps the whitening slots: pre-whiten with W2 = 0,
        // post-whiten with W1, hence P = DES_decrypt_K(C) ^ W1.
        using DES des = CreateDes(DesKey);
        byte[] buffer = des.DecryptEcb(data, PaddingMode.None);
        XorWhitening(buffer);
        return buffer;
    }

    /// <summary>
    /// Wraps a plain C1/C2 client frame the way the client transport does:
    /// encrypt frame[1..] (C1) or frame[2..] (C2), pad to 8 bytes, append the
    /// unencrypted pad count, and use the C3/C4 wire header.
    /// </summary>
    public static byte[] WrapClientFrame(ReadOnlySpan<byte> plainFrame)
    {
        if (plainFrame.Length < 2)
        {
            throw new InvalidDataException("Client frame is shorter than a MU header.");
        }

        bool shortHeader = plainFrame[0] == (byte)MuPacketHeader.ShortPlain;
        bool longHeader = plainFrame[0] == (byte)MuPacketHeader.LongPlain;
        if (!shortHeader && !longHeader)
        {
            throw new InvalidDataException($"Unsupported client frame header 0x{plainFrame[0]:X2}.");
        }

        int plaintextOffset = shortHeader ? 1 : 2;
        if (plainFrame.Length <= plaintextOffset)
        {
            throw new InvalidDataException("Client frame has no plaintext body.");
        }

        ReadOnlySpan<byte> plaintext = plainFrame[plaintextOffset..];
        int paddedLength = (plaintext.Length + 7) & ~7;
        int padCount = paddedLength - plaintext.Length;

        byte[] block = new byte[paddedLength];
        plaintext.CopyTo(block);
        // NATIVE-QUIRK(sub_140015240.c:29-46): the inner size byte is overwritten with
        // 0xFF before encryption and the receiver discards it - invisible except in
        // byte-level A/B captures.
        // Native overwrites the inner size byte with 0xFF before encrypting (C1 writes
        // a3[1], C2 writes a3[2]; sub_140015240.c:29-46) and the receiving parser
        // discards it, so the placeholder only matters for byte-level A/B captures
        // (CHAT2-H-15).
        block[0] = 0xFF;
        byte[] ciphertext = EncryptBlocks(block);

        int wireHeaderSize = shortHeader ? 2 : 3;
        int size = wireHeaderSize + paddedLength + 1;
        byte[] result;
        if (shortHeader)
        {
            if (size > byte.MaxValue)
            {
                throw new InvalidDataException($"C3 frame size {size} exceeds the 1-byte size field.");
            }

            result = new byte[size];
            result[0] = (byte)MuPacketHeader.ShortEncrypted;
            result[1] = (byte)size;
        }
        else
        {
            if (size > ushort.MaxValue)
            {
                throw new InvalidDataException($"C4 frame size {size} exceeds the 2-byte size field.");
            }

            result = new byte[size];
            result[0] = (byte)MuPacketHeader.LongEncrypted;
            result[1] = (byte)(size >> 8);
            result[2] = (byte)size;
        }

        ciphertext.CopyTo(result, wireHeaderSize);
        result[^1] = (byte)padCount;
        return result;
    }

    /// <summary>
    /// Reconstructs the native C1/C2 dispatch frame from a C3/C4 frame, exactly
    /// like sub_140014870 + sub_14000F5E0. The native code copies one extra
    /// decrypted padding byte past the logical payload; that quirk is preserved.
    /// </summary>
    public static bool TryUnwrap(MuPacketFrame frame, out MuPacketFrame? plainFrame)
    {
        plainFrame = null;
        bool shortEncrypted = frame.Header == MuPacketHeader.ShortEncrypted;
        if (!shortEncrypted && frame.Header != MuPacketHeader.LongEncrypted)
        {
            return false;
        }

        byte[] raw = frame.Raw;
        int wireHeaderSize = shortEncrypted ? 2 : 3;
        int bodyLength = frame.Size - wireHeaderSize;
        if (bodyLength < 2 || raw.Length < wireHeaderSize + bodyLength)
        {
            return false;
        }

        // sub_14000F5E0 rounds (bodyLength - 1) up to a DES block boundary.
        if ((bodyLength - 1) % 8 != 0)
        {
            return false;
        }

        int padCount = raw[wireHeaderSize + bodyLength - 1];
        if (padCount > 7)
        {
            return false;
        }

        int decryptedLength = bodyLength - padCount;
        if (decryptedLength <= 0)
        {
            return false;
        }

        int headerSize = shortEncrypted ? 3 : 4;
        int newSize = shortEncrypted ? decryptedLength + 1 : decryptedLength + 2;
        if (newSize < headerSize || newSize >= 2048)
        {
            // sub_14000F180 rejects frames outside 1..2047 bytes.
            return false;
        }

        byte[] plaintext = DecryptBlocks(raw.AsSpan(wireHeaderSize, bodyLength - 1));
        byte[] reconstructed = new byte[newSize];
        if (shortEncrypted)
        {
            reconstructed[0] = (byte)MuPacketHeader.ShortPlain;
            reconstructed[1] = (byte)newSize;
        }
        else
        {
            reconstructed[0] = (byte)MuPacketHeader.LongPlain;
            reconstructed[1] = (byte)(newSize >> 8);
            reconstructed[2] = (byte)newSize;
        }

        // plaintext[0] is the original C1 length byte (or C2 size low byte) and
        // is overwritten by the reconstructed header; payload starts at [1].
        // NATIVE-QUIRK(sub_14000F5E0): the reconstructed frame carries one extra byte
        // past the declared length; the native copies stale buffer memory there, the
        // rewrite emits a deterministic zero instead.
        // With padCount 0 the native copy reaches one byte past the decrypted
        // block (stale buffer memory); the rewrite emits zero there instead.
        int copyOffset = headerSize - 1;
        int copyLength = Math.Min(newSize - copyOffset, plaintext.Length - 1);
        plaintext.AsSpan(1, copyLength).CopyTo(reconstructed.AsSpan(copyOffset));

        MuPacketHeader plainHeader = shortEncrypted ? MuPacketHeader.ShortPlain : MuPacketHeader.LongPlain;
        plainFrame = new MuPacketFrame(
            plainHeader,
            newSize,
            headerSize,
            reconstructed[headerSize - 1],
            reconstructed);
        return true;
    }

    private static DES CreateDes(ReadOnlySpan<byte> key)
    {
        if (key.Length != 8)
        {
            throw new ArgumentException("DES key must be exactly 8 bytes.", nameof(key));
        }

        DES des = DES.Create();
        des.Key = key.ToArray();
        des.Mode = CipherMode.ECB;
        des.Padding = PaddingMode.None;
        return des;
    }

    private static void EnsureBlockMultiple(int length, string paramName)
    {
        if ((length & 7) != 0)
        {
            throw new ArgumentException("DESX data length must be a multiple of 8 bytes.", paramName);
        }
    }

    private static void XorWhitening(Span<byte> data)
    {
        for (int index = 0; index < data.Length; index++)
        {
            data[index] ^= Whitening[index & 7];
        }
    }
}
