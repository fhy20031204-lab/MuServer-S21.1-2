using MuServer.Protocol;

namespace MuServer.Protocol.Tests;

internal static class Program
{
    public static int Main()
    {
        try
        {
            VerifyFrameShapes();
            VerifyPartialAndCoalescedReads();
            VerifyLongHeaderPartialReads();
            VerifyInvalidSizesAndHeaders();
            VerifyBufferLimitAndEmptyAppend();
            VerifyClientCommandPrefixAvailability();
            Console.WriteLine("PROTOCOL TESTS PASSED");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("PROTOCOL TESTS FAILED: " + exception.Message);
            return 1;
        }
    }

    private static void VerifyClientCommandPrefixAvailability()
    {
        foreach (byte[] prefix in new byte[][] { [0xC1, 4, 0xF4], [0xC2, 0, 5, 0xF4] })
        {
            var decoder = new MuPacketStreamDecoder();
            decoder.Append(prefix);
            Assert(decoder.TryPeekClientFrameCommand(out byte head, out _, out bool subAvailable)
                && head == 0xF4 && !subAvailable, "head available before sub");
            Assert(!decoder.TryPeekClientFrameCommand(out _, out _), "legacy command probe still waits for sub");
            decoder.Append([6]);
            Assert(decoder.TryPeekClientFrameCommand(out head, out byte sub, out subAvailable)
                && head == 0xF4 && sub == 6 && subAvailable, "command completes after fragmented sub");
            Assert(decoder.TryRead(out _), "prefix probing never consumes frame bytes");
        }
    }

    private static void VerifyFrameShapes()
    {
        var decoder = new MuPacketStreamDecoder();
        decoder.Append([0xC1, 0x05, 0x04, 0xAA, 0xBB]);
        Assert(decoder.TryRead(out MuPacketFrame? c1), "C1 frame read");
        MuPacketFrame c1Frame = c1 ?? throw new InvalidOperationException("C1 frame was null");
        Assert(c1Frame.Header == MuPacketHeader.ShortPlain && c1Frame.Size == 5,
            "C1 header/size");
        Assert(c1Frame.HeaderSize == 3 && c1Frame.HeadCode == 0x04 && !c1Frame.IsEncrypted,
            "C1 metadata");
        Assert(c1Frame.Body.Span.SequenceEqual(new byte[] { 0xAA, 0xBB }), "C1 body");

        decoder.Append([0xC3, 0x04, 0x07, 0xCC]);
        Assert(decoder.TryRead(out MuPacketFrame? c3), "C3 frame read");
        Assert(c3 is not null && c3.Header == MuPacketHeader.ShortEncrypted && c3.IsEncrypted,
            "C3 encrypted metadata");

        decoder.Append([0xC2, 0x00, 0x06, 0xF9, 0x02, 0x10]);
        Assert(decoder.TryRead(out MuPacketFrame? c2), "C2 frame read");
        MuPacketFrame c2Frame = c2 ?? throw new InvalidOperationException("C2 frame was null");
        Assert(c2Frame.HeaderSize == 4 && c2Frame.HeadCode == 0xF9 &&
               c2Frame.Body.Span.SequenceEqual(new byte[] { 0x02, 0x10 }), "C2 metadata/body");

        decoder.Append([0xC4, 0x00, 0x05, 0x08, 0x99]);
        Assert(decoder.TryRead(out MuPacketFrame? c4), "C4 frame read");
        Assert(c4 is not null && c4.IsEncrypted && c4.HeaderSize == 4 && c4.HeadCode == 0x08,
            "C4 metadata");
    }

    private static void VerifyPartialAndCoalescedReads()
    {
        var decoder = new MuPacketStreamDecoder();
        decoder.Append([0xC1]);
        Assert(!decoder.TryRead(out _), "partial C1 header waits");
        decoder.Append([0x05, 0x20]);
        Assert(!decoder.TryRead(out _), "partial C1 body waits");
        decoder.Append([0x01, 0x02]);
        Assert(decoder.TryRead(out MuPacketFrame? frame) && frame!.HeadCode == 0x20,
            "completed C1 frame");
        Assert(!decoder.TryRead(out _), "empty after C1");

        decoder.Append([0xC1, 0x03, 0x01, 0xC1, 0x03, 0x02]);
        Assert(decoder.TryRead(out MuPacketFrame? first) && first!.HeadCode == 0x01,
            "first coalesced frame");
        Assert(decoder.TryRead(out MuPacketFrame? second) && second!.HeadCode == 0x02,
            "second coalesced frame");
        Assert(decoder.BufferedBytes == 0, "coalesced buffer drained");
    }

    private static void VerifyLongHeaderPartialReads()
    {
        var decoder = new MuPacketStreamDecoder();
        decoder.Append([0xC2, 0x00]);
        Assert(!decoder.TryRead(out _), "partial C2 length waits");
        decoder.Append([0x06, 0xF9]);
        Assert(!decoder.TryRead(out _), "partial C2 body waits");
        decoder.Append([0x02, 0x10]);
        Assert(decoder.TryRead(out MuPacketFrame? frame) && frame!.Size == 6,
            "completed C2 frame");

        decoder.Append([0xC4, 0x00, 0x05, 0x08]);
        Assert(!decoder.TryRead(out _), "partial C4 body waits");
        decoder.Append([0x99]);
        Assert(decoder.TryRead(out MuPacketFrame? encrypted) && encrypted!.IsEncrypted,
            "completed C4 frame");
    }

    private static void VerifyInvalidSizesAndHeaders()
    {
        AssertThrows<InvalidDataException>(() =>
        {
            var decoder = new MuPacketStreamDecoder();
            decoder.Append([0x99, 0x03, 0x00]);
            decoder.TryRead(out _);
        }, "unsupported header");

        AssertThrows<InvalidDataException>(() =>
        {
            var decoder = new MuPacketStreamDecoder();
            decoder.Append([0xC1, 0x02, 0x00]);
            decoder.TryRead(out _);
        }, "short packet below C1 header");

        AssertThrows<InvalidDataException>(() =>
        {
            var decoder = new MuPacketStreamDecoder();
            decoder.Append([0xC2, 0x00, 0x03]);
            decoder.TryRead(out _);
        }, "short packet below C2 header");

        AssertThrows<InvalidDataException>(() =>
        {
            var decoder = new MuPacketStreamDecoder();
            decoder.Append([0xC1, 0x00, 0x00]);
            decoder.TryRead(out _);
        }, "zero C1 size");

        AssertThrows<InvalidDataException>(() =>
        {
            var decoder = new MuPacketStreamDecoder(8);
            decoder.Append([0xC1, 0x09, 0, 0, 0, 0, 0, 0, 0]);
            decoder.TryRead(out _);
        }, "size above configured maximum");
    }

    private static void VerifyBufferLimitAndEmptyAppend()
    {
        var decoder = new MuPacketStreamDecoder(4);
        decoder.Append([]);
        Assert(decoder.BufferedBytes == 0, "empty append is a no-op");
        decoder.Append([0xC1, 0x04, 0x01]);
        Assert(!decoder.TryRead(out _) && decoder.BufferedBytes == 3,
            "incomplete packet remains buffered");
        AssertThrows<InvalidDataException>(() => decoder.Append([0x00, 0x00, 0x00, 0x00, 0x00, 0x00]),
            "receive buffer limit");

        AssertThrows<ArgumentOutOfRangeException>(() => _ = new MuPacketStreamDecoder(3),
            "minimum decoder size");
    }

    private static void AssertThrows<T>(Action action, string name) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException("missing expected exception: " + name);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
