using MuServer.Protocol;

namespace MuServer.GameServer;

internal static class SelfTestUpstreamFrames
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("upstream-frames: " + message); }
        }

        // Fixed output vector from S21-EXDataServer ExProtocol.WrapForGameServer:
        // inner C2 00 06 70 01 02 becomes C2 00 07 E1 70 01 02 (length is BE).
        byte[] exdsC2 = Convert.FromHexString("C20007E1700102");
        // DS DEVS frame: total length 12 as signed i32 little-endian at [1..4].
        byte[] dsDevs = Convert.FromHexString("380C000000F921009000AABB");
        byte[][] standardFrames =
        [
            Convert.FromHexString("C1040011"),       // C1 short plain
            Convert.FromHexString("C3040022"),       // C3 short encrypted
            Convert.FromHexString("C200053344"),     // C2 long plain
            Convert.FromHexString("C400055566")      // C4 long encrypted
        ];

        var decoder = new MuPacketStreamDecoder(0x8000);
        var frames = new List<byte[]>();
        decoder.Append(exdsC2.AsSpan(0, 1));
        Check(!decoder.TryRead(out _), "one-byte C2 prefix remains buffered");
        decoder.Append(exdsC2.AsSpan(1, 2));
        Check(!decoder.TryRead(out _), "two-byte C2 size prefix remains buffered");
        decoder.Append(exdsC2.AsSpan(3, 1));
        Check(!decoder.TryRead(out _), "complete C2 header waits for the declared body");
        decoder.Append(exdsC2.AsSpan(4));
        while (decoder.TryRead(out MuPacketFrame? frame))
        {
            if (frame is not null) { frames.Add(frame.Raw); }
        }
        Check(frames.Count == 1 && frames[0].AsSpan().SequenceEqual(exdsC2),
            "fixed EXDS C2/E1 response decodes byte-for-byte");

        // Concatenated DS + all ordinary client framing variants can share the stream parser.
        byte[] batch = dsDevs.Concat(standardFrames.SelectMany(x => x)).ToArray();
        decoder.Append(batch.AsSpan(0, 7));
        while (decoder.TryRead(out MuPacketFrame? frame))
        {
            if (frame is not null) { frames.Add(frame.Raw); }
        }
        Check(frames.Count == 1, "incomplete DEVS prefix does not emit a partial frame");
        decoder.Append(batch.AsSpan(7));
        while (decoder.TryRead(out MuPacketFrame? frame))
        {
            if (frame is not null) { frames.Add(frame.Raw); }
        }
        Check(frames.Count == 6, "DEVS and concatenated C1-C4 frames are all drained");
        Check(frames[1].AsSpan().SequenceEqual(dsDevs)
            && standardFrames.Select((expected, i) => frames[i + 2].AsSpan().SequenceEqual(expected)).All(x => x),
            "DS little-endian 0x38 and ordinary C1-C4 preserve exact bytes");

        var tooSmall = new MuPacketStreamDecoder(32);
        tooSmall.Append(Convert.FromHexString("C20003"));
        bool rejectedSmall = false;
        try { tooSmall.TryRead(out _); }
        catch (InvalidDataException) { rejectedSmall = true; }
        Check(rejectedSmall, "C2 lengths shorter than their four-byte header are rejected");

        var tooLarge = new MuPacketStreamDecoder(16);
        tooLarge.Append(Convert.FromHexString("C20011"));
        bool rejectedLarge = false;
        try { tooLarge.TryRead(out _); }
        catch (InvalidDataException) { rejectedLarge = true; }
        Check(rejectedLarge, "declared packet length above the configured cap is rejected");

        // RunAsync replaces the decoder for every connection attempt. Model that boundary:
        // residue from a disconnected stream must stay with the old instance.
        var disconnected = new MuPacketStreamDecoder(32);
        disconnected.Append(Convert.FromHexString("C20008AA"));
        Check(disconnected.BufferedBytes == 4, "disconnected stream can retain a partial frame");
        var reconnected = new MuPacketStreamDecoder(32);
        reconnected.Append(standardFrames[0]);
        Check(reconnected.BufferedBytes == standardFrames[0].Length
            && reconnected.TryRead(out MuPacketFrame? fresh) && fresh is not null
            && fresh.Raw.AsSpan().SequenceEqual(standardFrames[0])
            && disconnected.BufferedBytes == 4,
            "fresh connection decoder reads only new-stream bytes, not old residue");

        Check(UpstreamReplyProtocol.TryReadHeader(dsDevs, out var dsHeader)
            && dsHeader is { Marker: 0x38, Head: 0x90, SubHead: 0x21 },
            "DS envelope identifies head at byte 8 and subhead at byte 6");
        Check(UpstreamReplyProtocol.TryUnwrapFriend(exdsC2, out byte[] c2Inner)
            && c2Inner.AsSpan().SequenceEqual(Convert.FromHexString("C20006700102")),
            "EXDS C2 unwrap retains BE length and removes only the E1 byte");
        Check(UpstreamReplyProtocol.TryUnwrapFriend(Convert.FromHexString("C105E163AA"), out byte[] c1Inner)
            && c1Inner.AsSpan().SequenceEqual(Convert.FromHexString("C10463AA")),
            "EXDS C1 unwrap updates length and inner head exactly");
        Check(!UpstreamReplyProtocol.TryUnwrapFriend(Convert.FromHexString("C105E063AA"), out _)
            && !UpstreamReplyProtocol.TryUnwrapFriend(Convert.FromHexString("C305E163AA"), out _),
            "other channels and unsupported upstream encrypted wrappers do not enter the friend dispatcher");
        Check(!UpstreamReplyProtocol.TryUnwrapFriend(Convert.FromHexString("C106E163AA"), out _)
            && !UpstreamReplyProtocol.TryUnwrapFriend(Convert.FromHexString("C107E1"), out _)
            && !UpstreamReplyProtocol.TryReadHeader(Convert.FromHexString("380A0000000000000000"), out _),
            "declared size mismatch, missing inner head and wrong DEVS constant are rejected");

        Check(!UpstreamReplyProtocol.TryReadFriendIdentity(Convert.FromHexString("C10673000000"), out _)
            && !UpstreamReplyProtocol.TryReadFriendIdentity(Convert.FromHexString("C1077300000000"), out _),
            "six/seven-byte erase replies cannot read their missing Number@6 word");
        Check(UpstreamReplyProtocol.TryReadFriendIdentity(Convert.FromHexString("C108730000003412"), out ushort eraseSlot)
            && eraseSlot == 0x1234
            && UpstreamReplyProtocol.TryReadFriendIdentity(Convert.FromHexString("C20006603412"), out ushort rosterSlot)
            && rosterSlot == 0x1234,
            "mail erase and wide roster route from their distinct Number offsets");

        return checks;
    }
}
