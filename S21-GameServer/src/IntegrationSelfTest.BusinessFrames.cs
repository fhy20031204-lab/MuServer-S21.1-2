using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    // Read exact full frames so viewport traffic cannot be mistaken for payload bytes,
    // and coalesced business replies stay in the stream for the next assertion.
    private static async Task<byte[]> ReadBusinessFrameAsync(NetworkStream stream, byte head, byte sub, CancellationToken token)
    {
        while (true)
        {
            byte[] prefix = await ReadExactAsync(stream, 2, token);
            bool wide = prefix[0] is 0xC2 or 0xC4;
            if (!wide && prefix[0] is not (0xC1 or 0xC3)) throw new IOException("Invalid client frame marker");
            int size = wide ? prefix[1] * 256 + (await ReadExactAsync(stream, 1, token))[0] : prefix[1];
            int headerSize = wide ? 3 : 2;
            if (size < headerSize + 1) throw new IOException("Invalid client frame length");
            byte[] frame = new byte[size]; prefix.CopyTo(frame, 0);
            if (wide) frame[2] = (byte)size;
            (await ReadExactAsync(stream, size - headerSize, token)).CopyTo(frame, headerSize);
            if (frame[headerSize] == head && size > headerSize + 1 && frame[headerSize + 1] == sub) return frame;
        }
    }
}
