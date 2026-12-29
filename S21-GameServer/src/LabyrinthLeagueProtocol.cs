using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>GS side of the 0x77/08 Labyrinth League ranking exchange.</summary>
internal static class LabyrinthLeagueProtocol
{
    private static readonly Encoding TextEncoding = CreateEncoding();
    private static Encoding CreateEncoding()
    { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(936); }

    public const byte Head = 0x77;
    public const byte RankingSub = 0x08;
    public const int RequestLength = 44;
    public const int ReplyLength = 192;

    internal sealed record Row(string Name, long Score, ushort Rank, byte Class);
    internal sealed record Reply(int Echo, bool Failed, IReadOnlyList<Row> Rows, byte Element);

    // DS CLabyrinthHandler reads request [32] echo, [36] type, [40] group.
    // The caller supplies already validated account/character identity.
    public static byte[] BuildRankingRequest(string account, string character, int echo, int type, int group)
    {
        var body = new byte[RequestLength - GameProtocol.DevsHeaderLength];
        WriteFixed(body.AsSpan(0, 11), account);
        WriteFixed(body.AsSpan(11, 11), character);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(22, 4), echo);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(26, 4), type);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(30, 4), group);
        return GameProtocol.BuildDevsFrame(Head, RankingSub, body);
    }

    public static bool TryParseRankingReply(ReadOnlySpan<byte> frame, out Reply? reply)
    {
        reply = null;
        if (frame.Length != ReplyLength || frame[0] != GameProtocol.DevsMarker ||
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4)) != ReplyLength ||
            frame[5] != GameProtocol.DevsConstant || frame[6] != RankingSub || frame[8] != Head)
            return false;

        int echo = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(12, 4));
        if (frame[16] > 1) return false;
        bool failed = frame[16] != 0;
        var rows = new List<Row>(5);
        for (int i = 0; i < 5; i++)
        {
            int offset = 24 + i * 32;
            // Name, score, rank, class only. In particular never inspect +10..15 or +27..31.
            var nameBytes = frame.Slice(offset, 10);
            int nul = nameBytes.IndexOf((byte)0);
            if (nul >= 0) nameBytes = nameBytes[..nul];
            string name = TextEncoding.GetString(nameBytes);
            long score = BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(offset + 16, 8));
            ushort rank = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(offset + 24, 2));
            byte cls = frame[offset + 26];
            rows.Add(new Row(name, score, rank, cls));
        }
        reply = new Reply(echo, failed, rows, frame[184]);
        return true;
    }

    /// <summary>Native CGAnsLeagueInfo frame. Each DS 32B row contributes two 11B fields, separated by five zero pad bytes.</summary>
    public static byte[] BuildClientReply(Reply reply, int type, int group)
    {
        var frame = new byte[192];
        frame[0] = 0xC1; frame[1] = 0xC0; frame[2] = Head; frame[3] = 0x18;
        if (reply.Failed) return frame; // native failure arm emits the zero-filled fixed-size client frame
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), group);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8, 2), unchecked((ushort)type));
        // Calendar phase fields [10..19] are initialized by native helpers. No corresponding
        // calendar model exists here, so they remain zero, matching the failed-reply defaults.
        for (int i = 0; i < reply.Rows.Count && i < 5; i++)
        {
            int row = 24 + i * 32;
            WriteFixed(frame.AsSpan(row, 11), reply.Rows[i].Name);
            BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(row + 16, 8), reply.Rows[i].Score);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(row + 24, 2), reply.Rows[i].Rank);
            frame[row + 26] = reply.Rows[i].Class;
        }
        frame[184] = reply.Element;
        return frame;
    }

    private static void WriteFixed(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = TextEncoding.GetBytes(value ?? string.Empty);
        bytes.AsSpan(0, Math.Min(destination.Length - 1, bytes.Length)).CopyTo(destination);
    }
}
