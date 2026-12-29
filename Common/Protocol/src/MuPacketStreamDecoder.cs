namespace MuServer.Protocol;

/// <summary>
/// Splits a TCP byte stream into MU C1/C2/C3/C4 frames. It deliberately does
/// not decrypt C3/C4; decryption belongs to the version-specific crypto layer.
/// </summary>
public sealed class MuPacketStreamDecoder
{
    private readonly List<byte> _buffer = [];
    private readonly int _maximumPacketSize;
    private readonly bool _skipLeadingGarbage;
    private readonly bool _allowDevsFrame;

    /// <summary>
    /// <paramref name="skipLeadingGarbage"/> = <c>false</c> makes a leading byte that
    /// is not a valid MU header a hard rejection instead of padding to skip; the
    /// native JoinServer does exactly that (<c>FUN_140008ae0 @ C:6492-6496</c>
    /// treats an illegal first byte as a header error and closes the connection).
    /// <paramref name="allowDevsFrame"/> = <c>false</c> removes the 0x38 DEVS header
    /// from the accepted set — the JoinServer inbound whitelist is C1..C4 only.
    /// Both default to the historical permissive behaviour for the other servers.
    /// </summary>
    public MuPacketStreamDecoder(
        int maximumPacketSize = 0x2400,
        bool skipLeadingGarbage = true,
        bool allowDevsFrame = true)
    {
        if (maximumPacketSize < 4)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumPacketSize));
        }

        _maximumPacketSize = maximumPacketSize;
        _skipLeadingGarbage = skipLeadingGarbage;
        _allowDevsFrame = allowDevsFrame;
    }

    public int BufferedBytes => _buffer.Count;

    /// <summary>
    /// True when the buffered prefix starts with a client-face header (C1/C2).
    /// The native DataRecv reads the head byte BEFORE the whole frame has
    /// arrived (伪码 <c>0x140010280</c>: header → size gate → whitelist →
    /// <c>if (size &gt; buffered) break;</c>), so a caller that wants the same
    /// gate order must be able to look at a partial frame.
    /// </summary>
    public bool HasClientFacePrefix =>
        _buffer.Count > 0 && _buffer[0] is (byte)MuPacketHeader.ShortPlain or (byte)MuPacketHeader.LongPlain;

    /// <summary>The first buffered byte (0 when empty) - the header whose
    /// rejection the caller has to log.</summary>
    public byte PrefixHeader => _buffer.Count > 0 ? _buffer[0] : (byte)0;

    /// <summary>
    /// Partial-frame probe #1: the declared frame length, as soon as the length
    /// bytes themselves have arrived (C1: 2 bytes, C2: 3 bytes). Returns false
    /// when the buffer is too short to tell, or when the first byte is not a
    /// client-face header (the caller handles that case first).
    /// </summary>
    public bool TryPeekClientFrameSize(out int packetSize)
    {
        packetSize = 0;
        if (_buffer.Count < 3 || !HasClientFacePrefix)
        {
            return false;
        }

        packetSize = _buffer[0] == (byte)MuPacketHeader.ShortPlain
            ? _buffer[1]
            : (_buffer[1] << 8) | _buffer[2];
        return true;
    }

    /// <summary>
    /// Partial-frame probe #2: head + sub of a client-face frame, as soon as
    /// those bytes have arrived (C1: 4 bytes, C2: 5 bytes). Mirrors the native
    /// head/sub extraction (<c>v9[2]/v9[3]</c> for C1, <c>v9[3]/v9[4]</c> for C2).
    ///
    /// <para>A header-only frame (declared size == header size, e.g.
    /// <c>C2 00 04 FE</c>) HAS no sub byte. The native reads one byte past the
    /// frame there; the deterministic equivalent is "empty body ⇒ sub 0", which
    /// is exactly what <see cref="MuPacketFrame"/> reports once the frame is
    /// parsed.</para>
    /// </summary>
    public bool TryPeekClientFrameCommand(out byte headCode, out byte subCode)
    {
        return TryPeekClientFrameCommand(out headCode, out subCode, out bool subAvailable) && subAvailable;
    }

    /// <summary>Separates no head, head only, and a complete command prefix.
    /// A caller may reject an unknown head without waiting for a sub byte,
    /// while keeping legitimate TCP fragments buffered. For a declared
    /// header-only frame the deterministic empty-body sub value remains zero.</summary>
    public bool TryPeekClientFrameCommand(out byte headCode, out byte subCode, out bool subAvailable)
    {
        headCode = 0;
        subCode = 0;
        subAvailable = false;
        if (_buffer.Count < 3 || !HasClientFacePrefix)
        {
            return false;
        }

        bool shortPlain = _buffer[0] == (byte)MuPacketHeader.ShortPlain;
        int headerSize = shortPlain ? 3 : 4;
        int packetSize = shortPlain ? _buffer[1] : (_buffer[1] << 8) | _buffer[2];
        if (_buffer.Count < headerSize)
        {
            return false;
        }

        headCode = _buffer[headerSize - 1];
        if (packetSize <= headerSize)
        {
            subAvailable = true;
            return true;
        }

        if (_buffer.Count < headerSize + 1)
        {
            return true;
        }

        subCode = _buffer[headerSize];
        subAvailable = true;
        return true;
    }

    /// <summary>
    /// The head byte the NATIVE would print in a rejection line: it always reads
    /// <c>v9[2]</c> for C1 and <c>v9[3]</c> for C2 (<c>0x140010280.c:76-77</c>).
    /// Taking <c>_buffer[2]</c> unconditionally made a C2 frame report its
    /// length low byte as the head (审计 32 号 N-05). Zero when not buffered.
    /// </summary>
    public byte PrefixHeadByte(int index) =>
        _buffer.Count > index ? _buffer[index] : (byte)0;

    /// <summary>
    /// Diagnostics for the last rejected frame, so a caller can log the native
    /// "Protocol size error (Index, Header, Size, Head)" line without parsing
    /// exception text. -1 means "nothing rejected yet".
    /// </summary>
    public int LastRejectedSize { get; private set; } = -1;

    public byte LastRejectedHeader { get; private set; }

    public byte LastRejectedHead { get; private set; }

    /// <summary>True when the rejection was "too large" (native [2]), false
    /// when it was "too small" (native [1]).</summary>
    public bool LastRejectedTooLarge { get; private set; }

    public void Append(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        _buffer.AddRange(bytes.ToArray());
        if (_buffer.Count > _maximumPacketSize * 2)
        {
            throw new InvalidDataException($"Receive buffer exceeded {_maximumPacketSize * 2} bytes.");
        }
    }

    /// <summary>True for the header bytes this decoder accepts (0x38 only when allowed).</summary>
    private bool IsHeaderByte(byte value) =>
        value is 0xC1 or 0xC2 or 0xC3 or 0xC4 || (_allowDevsFrame && value == 0x38);

    public bool TryRead(out MuPacketFrame? frame)
    {
        frame = null;
        if (_buffer.Count < 2)
        {
            return false;
        }

        // 跳过有效帧头之前的填充字节(原版协议含零填充);
        // 仅当缓冲中存在有效帧头时跳过,否则保留原有抛错语义(纯垃圾仍报 InvalidDataException)
        if (_skipLeadingGarbage && !IsHeaderByte(_buffer[0]))
        {
            int valid = _buffer.FindIndex(IsHeaderByte);
            if (valid > 0)
            {
                _buffer.RemoveRange(0, valid);
            }
        }
        if (_buffer.Count < 2)
        {
            return false;
        }

        MuPacketHeader header = (MuPacketHeader)_buffer[0];
        int headerSize;
        int packetSize;
        switch (header)
        {
            case MuPacketHeader.ShortPlain:
            case MuPacketHeader.ShortEncrypted:
                headerSize = 3;
                packetSize = _buffer[1];
                break;
            case MuPacketHeader.LongPlain:
            case MuPacketHeader.LongEncrypted:
                if (_buffer.Count < 3)
                {
                    return false;
                }

                headerSize = 4;
                packetSize = (_buffer[1] << 8) | _buffer[2];
                break;
            case MuPacketHeader.DevsFrame:
                if (!_allowDevsFrame)
                {
                    throw new InvalidDataException($"Unsupported MU packet header 0x{_buffer[0]:X2}.");
                }

                // DEVS 帧(2026-09-05 抓包+反编译): [0]=0x38 [1..4]=len(i32 LE,含头) [5]=F9 [6]=sub [8]=head
                if (_buffer.Count < 10)
                {
                    return false;
                }
                headerSize = 10;
                packetSize = BitConverter.ToInt32(_buffer.GetRange(1, 4).ToArray(), 0);
                break;
            default:
                throw new InvalidDataException($"Unsupported MU packet header 0x{_buffer[0]:X2}.");
        }

        if (packetSize < headerSize || packetSize > _maximumPacketSize)
        {
            LastRejectedSize = packetSize;
            LastRejectedHeader = (byte)header;
            LastRejectedTooLarge = packetSize > _maximumPacketSize;
            // Native head offsets: v9[2] for C1, v9[3] for C2 (0x140010280.c:76-77).
            // Reading _buffer[2] for both made C2 report its length low byte.
            // The DEVS frame carries its head at [8] (see the layout note above).
            int headIndex = header == MuPacketHeader.DevsFrame ? 8 : headerSize - 1;
            LastRejectedHead = _buffer.Count > headIndex ? _buffer[headIndex] : (byte)0;
            throw new InvalidDataException(
                $"Invalid MU packet size {packetSize} for header 0x{(byte)header:X2}.");
        }

        if (_buffer.Count < packetSize)
        {
            return false;
        }

        byte[] raw = _buffer.GetRange(0, packetSize).ToArray();
        _buffer.RemoveRange(0, packetSize);
        frame = MuPacketFrame.Parse(raw);
        return true;
    }
}
