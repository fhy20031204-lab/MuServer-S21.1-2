namespace MuServer.ConnectServer;

/// <summary>
/// UDP heartbeat frame model, transcribed from the native <c>sub_140011670</c>
/// (审计 32 号 D-12). The native receive thread does NOT treat one datagram as
/// one frame; it keeps a 4096-byte accumulation buffer
/// (<c>buf[4096]</c>, fill level in <c>dword[+1034]</c>) and:
///
/// <list type="number">
/// <item><c>recvfrom(s, &amp;buf[count], 4096 - count, ...)</c> - datagrams are
/// APPENDED at the current fill level;</item>
/// <item><c>if (count &lt; 3) continue;</c></item>
/// <item>frame loop: read the head byte, derive the declared size
/// (C1: <c>v9[1]</c>, C2: <c>v9[2] | v9[1]&lt;&lt;8</c>) and the head code
/// (C1: <c>v9[2]</c>, C2: <c>v9[3]</c>);</item>
/// <item>header that is neither C1 nor C2 ⇒ <c>Protocol header error</c> + full
/// flush;</item>
/// <item><c>if (size - 3 &gt; 0xFFD)</c> (i.e. outside <c>[3, 0x1000]</c>) ⇒
/// <c>Protocol size error</c> + full flush;</item>
/// <item><c>if (size &gt; count) break;</c> - "declared more than received" means
/// WAIT for the next datagram, not "dispatch a short frame";</item>
/// <item>dispatch the frame, <c>count -= size</c>, continue while data
/// remains;</item>
/// <item>leftover compaction: <c>memcpy(buf, &amp;buf[offset], count)</c>.</item>
/// </list>
///
/// <para>The old rewrite read one frame at offset 0 of each datagram: a 32-byte
/// datagram with two heartbeats only armed the first server, a heartbeat split
/// over two datagrams never armed anything, and a frame declaring more bytes
/// than it carried was dispatched anyway.</para>
///
/// <para>Deliberate hardening: the native reads the head byte even when it has
/// not arrived yet (over-read into stale buffer content). Here an unavailable
/// head byte is reported as 0, which dispatches nothing - same observable
/// result without reading past the received data.</para>
/// </summary>
internal sealed class UdpFrameReader
{
    /// <summary>Native accumulation buffer size (<c>v2[v3]</c> with
    /// <c>4096 - v3</c> as the recv size).</summary>
    internal const int BufferSize = 0x1000;

    private readonly byte[] _buffer = new byte[BufferSize];
    private int _count;

    internal int BufferedBytes => _count;

    /// <summary>Native flush: <c>memset(buf, 0, 0x1000); count = 0;</c>.</summary>
    internal void Reset()
    {
        _count = 0;
        Array.Clear(_buffer);
    }

    /// <summary>
    /// Appends one datagram and runs the native frame loop over the whole
    /// buffer. <paramref name="headerError"/> / <paramref name="sizeError"/>
    /// receive the native log arguments; <paramref name="dispatch"/> gets
    /// (buffer, frameOffset, frameSize, headCode).
    /// </summary>
    internal void Append(
        ReadOnlySpan<byte> datagram,
        Action<byte> headerError,
        Action<byte, int, byte> sizeError,
        Action<byte[], int, int, byte> dispatch,
        Action? receiveOverflow = null)
    {
        if (datagram.IsEmpty)
        {
            return;
        }

        int room = BufferSize - _count;
        if (room <= 0)
        {
            // Unreachable in practice (the loop always compacts), but the native
            // recvfrom would be handed a zero-length buffer here.
            Reset();
            room = BufferSize;
        }

        if (datagram.Length > room)
        {
            // Native recvfrom fails with WSAEMSGSIZE and flushes the buffer;
            // a truncated prefix must never be dispatched as a heartbeat.
            Reset();
            receiveOverflow?.Invoke();
            return;
        }

        datagram.CopyTo(_buffer.AsSpan(_count));
        _count += datagram.Length;

        if (_count < 3)
        {
            return;
        }

        int offset = 0;
        while (true)
        {
            if (_count < 3)
            {
                break;
            }

            byte header = _buffer[offset];
            int size;
            byte head;
            if (header == 0xC1)
            {
                size = _buffer[offset + 1];
                head = _buffer[offset + 2];
            }
            else if (header == 0xC2)
            {
                size = (_buffer[offset + 1] << 8) | _buffer[offset + 2];
                head = _count >= 4 ? _buffer[offset + 3] : (byte)0;
            }
            else
            {
                headerError(header);
                Reset();
                return;
            }

            if (size < 3 || size > BufferSize)
            {
                sizeError(header, size, head);
                Reset();
                return;
            }

            if (size > _count)
            {
                // Declared more than received: wait for the next datagram.
                break;
            }

            dispatch(_buffer, offset, size, head);

            _count -= size;
            if (_count <= 0)
            {
                _count = 0;
                return;
            }

            offset += size;
        }

        if (offset > 0 && _count <= BufferSize - offset)
        {
            Buffer.BlockCopy(_buffer, offset, _buffer, 0, _count);
        }
    }
}
