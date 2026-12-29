using MuServer.Protocol;

namespace MuServer.ChatServer;

/// <summary>
/// Splits a TCP byte stream into MU C1/C2/C3/C4 frames. It deliberately does
/// not decrypt C3/C4; decryption belongs to the version-specific crypto layer.
/// </summary>
internal sealed class ChatPacketStreamDecoder
{
    // Report #31 N-4: a byte[] plus a read offset instead of List<byte> with
    // GetRange/RemoveRange per frame, which copied the whole backlog twice for
    // every packet (O(n^2) on coalesced input).
    private byte[] _buffer;
    private int _start;
    private int _end;
    private readonly int _maximumPacketSize;
    private readonly bool _waitOnShortSize;
    public bool InvalidHeaderRejected { get; private set; }

    /// <summary>The header byte that triggered <see cref="InvalidHeaderRejected"/>.</summary>
    public byte LastInvalidHeader { get; private set; }

    public ChatPacketStreamDecoder(int maximumPacketSize = 0x2400, bool waitOnShortSize = false)
    {
        if (maximumPacketSize < 4)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumPacketSize));
        }

        _maximumPacketSize = maximumPacketSize;
        _waitOnShortSize = waitOnShortSize;
        _buffer = new byte[Math.Min(Math.Max(maximumPacketSize, 0x1000), 0x10000)];
    }

    /// <summary>TEST/PROBE ONLY (report C8 N-13): diagnostics for the framing benches.</summary>
    public int BufferedBytes => _end - _start;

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

    private bool _sizeErrorPending;

    /// <summary>
    /// N-09: set when <see cref="Append"/> refuses a chunk because the backlog would
    /// pass 2x the packet size. The native receive path logs a [SocketManager] line on
    /// every exit; this rejection had no header/size of its own, so the host used to
    /// close the socket without a word. The first buffered header byte and the total
    /// byte count stand in for the native Header/Size fields.
    /// </summary>
    public bool OverflowRejected { get; private set; }

    public byte OverflowHeader { get; private set; }

    public int OverflowBytes { get; private set; }

    /// <summary>
    /// Hands the last recorded size rejection to the caller once, so the waiting leg
    /// and the throwing leg cannot both report it (CHAT2-H-12). The caller owns the
    /// wording because native logs the client leg as <c>[SocketManager] [1]/[2]</c> and
    /// the upstream leg as <c>[Connection] Protocol size error</c>. Native re-scans the
    /// residual buffer and repeats the line on every arriving chunk; one line per
    /// recorded rejection is the intentional difference.
    /// </summary>
    public bool TryTakeSizeRejection(out byte header, out int size, out byte head, out bool tooLarge)
    {
        header = LastRejectedHeader;
        size = LastRejectedSize;
        head = LastRejectedHead;
        tooLarge = LastRejectedTooLarge;
        if (!_sizeErrorPending)
        {
            return false;
        }

        _sizeErrorPending = false;
        return true;
    }

    public void Append(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        int buffered = _end - _start;
        if (buffered + bytes.Length > _maximumPacketSize * 2)
        {
            OverflowRejected = true;
            OverflowHeader = buffered > 0 ? _buffer[_start] : (byte)0;
            OverflowBytes = buffered + bytes.Length;
            throw new InvalidDataException($"Receive buffer exceeded {_maximumPacketSize * 2} bytes.");
        }

        EnsureCapacity(buffered + bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(_end));
        _end += bytes.Length;
    }

    /// <param name="totalNeeded">Backlog plus the incoming chunk, i.e. the byte count
    /// the buffer must be able to hold starting at offset 0.</param>
    private void EnsureCapacity(int totalNeeded)
    {
        int buffered = _end - _start;
        if (_start == 0 && totalNeeded <= _buffer.Length)
        {
            return;
        }

        if (buffered > 0 && totalNeeded <= _buffer.Length)
        {
            // Compact in place: the backlog moves to offset 0 and the tail window is
            // reused, so a steady stream never reallocates.
            Buffer.BlockCopy(_buffer, _start, _buffer, 0, buffered);
            _start = 0;
            _end = buffered;
            return;
        }

        int capacity = _buffer.Length;
        while (capacity < totalNeeded)
        {
            capacity *= 2;
        }

        byte[] grown = new byte[capacity];
        Buffer.BlockCopy(_buffer, _start, grown, 0, buffered);
        _buffer = grown;
        _start = 0;
        _end = buffered;
    }

    public bool TryRead(out MuPacketFrame? frame)
    {
        frame = null;
        int buffered = _end - _start;
        if (buffered < 2)
        {
            return false;
        }

        MuPacketHeader header = (MuPacketHeader)_buffer[_start];
        int headerSize;
        int packetSize;
        switch (header)
        {
            case MuPacketHeader.ShortPlain:
            case MuPacketHeader.ShortEncrypted:
                headerSize = 3;
                packetSize = _buffer[_start + 1];
                break;
            case MuPacketHeader.LongPlain:
            case MuPacketHeader.LongEncrypted:
                if (buffered < 3)
                {
                    return false;
                }

                headerSize = 4;
                packetSize = (_buffer[_start + 1] << 8) | _buffer[_start + 2];
                break;
            default:
                InvalidHeaderRejected = true;
                LastInvalidHeader = _buffer[_start];
                throw new InvalidDataException($"Unsupported MU packet header 0x{_buffer[_start]:X2}.");
        }

        // Native sub_140014870.c:40 applies one shared minimum of 3 to every
        // header type: size < 3 logs "[1] Protocol size error" and keeps the
        // bytes buffered, while a long header declaring exactly 3 is consumed
        // and dispatched as-is (native over-read defect, CHAT2-H-10). Waiting
        // for headerSize (4) here used to stall the receive pipeline forever.
        if (packetSize < 3 || packetSize > _maximumPacketSize)
        {
            LastRejectedSize = packetSize;
            LastRejectedHeader = (byte)header;
            LastRejectedTooLarge = packetSize > _maximumPacketSize;
            // NATIVE-QUIRK(sub_140014870): the "Protocol size error" line's Head field
            // reads scan-buffer +3 for BOTH header types. For a long header that is the
            // byte AFTER the size field (which size<3 frames do not even carry); reading
            // _buffer[start+2] here reported the size low byte instead (29 号窄窗③).
            // The +3 byte may not have arrived yet while the frame waits buffered; a
            // deterministic zero stands in for the native's stale fixed-buffer byte.
            bool longHeader = header is MuPacketHeader.LongPlain or MuPacketHeader.LongEncrypted;
            int headOffset = longHeader ? _start + 3 : _start + 2;
            LastRejectedHead = buffered > headOffset - _start ? _buffer[headOffset] : (byte)0;
            _sizeErrorPending = true;
            // Native size<minimum leaves the bytes buffered and waits.
            if (_waitOnShortSize && packetSize < 3) return false;
            throw new InvalidDataException(
                $"Invalid MU packet size {packetSize} for header 0x{(byte)header:X2}.");
        }

        if (buffered < packetSize)
        {
            return false;
        }

        byte[] raw = _buffer.AsSpan(_start, packetSize).ToArray();
        _start += packetSize;
        if (_start == _end)
        {
            _start = 0;
            _end = 0;
        }

        // A long header with size 3 has no head byte inside the frame (native
        // reads one byte past it); the transport layer rejects such a frame
        // before dispatch, so a zero placeholder is safe here.
        byte headCode = packetSize >= headerSize ? raw[headerSize - 1] : (byte)0;
        frame = new MuPacketFrame(header, packetSize, headerSize, headCode, raw);
        return true;
    }
}
