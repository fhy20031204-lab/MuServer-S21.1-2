namespace MuServer.ConnectServer;

/// <summary>JS ingress: native C1/C2 framing and 3..4096 size gate.
/// Callback commands remain unproven; this reader only validates boundaries.</summary>
internal sealed class JoinLinkFrameReader
{
    private readonly byte[] _buffer = new byte[0x1000];
    private int _count;
    internal int BufferedBytes => _count;

    public void Append(ReadOnlySpan<byte> bytes, Action<byte[], int> dispatch)
    {
        while (!bytes.IsEmpty)
        {
            int copy = Math.Min(bytes.Length, _buffer.Length - _count);
            bytes[..copy].CopyTo(_buffer.AsSpan(_count));
            _count += copy;
            bytes = bytes[copy..];
            int offset = 0;
            while (_count - offset >= 3)
            {
                byte header = _buffer[offset];
                if (header is not (0xC1 or 0xC2))
                    throw new InvalidDataException("[Connection] Protocol header error");
                int size = header == 0xC1 ? _buffer[offset + 1]
                    : (_buffer[offset + 1] << 8) | _buffer[offset + 2];
                if (size < 3 || size > _buffer.Length)
                    throw new InvalidDataException("[Connection] Protocol size error");
                if (size > _count - offset) break;
                // A C2 size-3 frame has no head byte. Avoid native's overread.
                dispatch(_buffer.AsSpan(offset, size).ToArray(), size);
                offset += size;
            }
            if (offset > 0)
            {
                _count -= offset;
                _buffer.AsSpan(offset, _count).CopyTo(_buffer);
            }
        }
    }
}
