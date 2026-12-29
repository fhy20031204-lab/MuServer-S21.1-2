using System.Buffers.Binary;

namespace MuServer.GameServer;

internal static class LabyrinthLeagueProtocolTests
{
    internal static void Run()
    {
        byte[] request = LabyrinthLeagueProtocol.BuildRankingRequest("acct", "hero", 0x11223344, 5, 7);
        Require(request.Length == 44 && request[8] == 0x77 && request[6] == 0x08, "request envelope");
        Require(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(32, 4)) == 0x11223344, "echo offset");
        Require(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(36, 4)) == 5, "type offset");
        Require(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(40, 4)) == 7, "group offset");

        byte[] reply = new byte[192];
        reply[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), 192);
        reply[5] = 0xF9; reply[6] = 0x08; reply[8] = 0x77;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(12, 4), 0x55667711);
        reply[16] = 0;
        "A"u8.CopyTo(reply.AsSpan(24));
        BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(40, 8), -1234567890123L);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(48, 2), 2);
        reply[50] = 9; reply[184] = 3;
        // Poison every undocumented padding byte; parsing must ignore all of it.
        for (int i = 34; i < 40; i++) reply[i] = 0xCC;
        for (int i = 51; i < 56; i++) reply[i] = 0xDD;
        Require(LabyrinthLeagueProtocol.TryParseRankingReply(reply, out var parsed), "reply accepted");
        Require(parsed!.Echo == 0x55667711 && !parsed.Failed && parsed.Rows.Count == 5, "reply metadata");
        Require(parsed.Rows[0].Name == "A" && parsed.Rows[0].Score == -1234567890123L && parsed.Rows[0].Rank == 2 && parsed.Rows[0].Class == 9, "row fields");
        Require(parsed.Element == 3, "element offset");
        byte[] client = LabyrinthLeagueProtocol.BuildClientReply(parsed, type: 5, group: 7);
        Require(client.Length == 192 && client[0] == 0xC1 && client[1] == 0xC0 && client[2] == 0x77 && client[3] == 0x18, "client envelope");
        Require(BinaryPrimitives.ReadInt32LittleEndian(client.AsSpan(4, 4)) == 7 &&
            BinaryPrimitives.ReadUInt16LittleEndian(client.AsSpan(8, 2)) == 5, "client context fields");
        Require(client[24] == (byte)'A' && BinaryPrimitives.ReadInt64LittleEndian(client.AsSpan(40, 8)) == -1234567890123L &&
            BinaryPrimitives.ReadUInt16LittleEndian(client.AsSpan(48, 2)) == 2 && client[50] == 9, "typed client row halves");
        Require(client.AsSpan(35, 5).ToArray().All(static value => value == 0), "client padding zeroed");
        reply[16] = 1;
        Require(LabyrinthLeagueProtocol.TryParseRankingReply(reply, out var failed) && LabyrinthLeagueProtocol.BuildClientReply(failed!, 5, 7).AsSpan(4).ToArray().All(b => b == 0), "failure arm does not expose row data");
        Require(!LabyrinthLeagueProtocol.TryParseRankingReply(reply.AsSpan(0, 191), out _), "short reply rejected");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("LabyrinthLeagueProtocol: " + message);
    }
}
