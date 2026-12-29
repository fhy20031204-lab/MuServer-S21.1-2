using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static Task RunGuildChatProtocolTestAsync()
    {
        foreach (byte tag in new byte[] { 0x50, 0x51 })
        {
            byte[] relayText = Encoding.ASCII.GetBytes(tag == 0x50 ? "@hello cross server" : "@@hello cross server");
            byte[] relay = GuildChatProtocol.BuildRelay(tag, 0x12345678, "PlayerA", relayText);
            Assert(relay.Length == 88 && relay[0] == 0x38
                && BinaryPrimitives.ReadInt32LittleEndian(relay.AsSpan(1, 4)) == 88
                && relay[5] == 0xF9 && relay[6] == 0 && relay[7] == tag && relay[8] == 0xE0,
                $"guild chat tag {tag:X2} uses DS 0xE0 envelope and 88B length");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(relay.AsSpan(12, 4)) == 0x12345678
                && GuildChatProtocol.TryReadRelay(relay, out byte parsedTag, out int group,
                    out string sender, out byte[] parsedText)
                && parsedTag == tag && group == 0x12345678 && sender == "PlayerA"
                && parsedText.SequenceEqual(relayText), $"guild chat tag {tag:X2} round trips opaque relay fields");
            Assert(!GuildChatProtocol.TryReadRelay(relay.AsSpan(0, relay.Length - 1), out _, out _, out _, out _),
                $"guild chat tag {tag:X2} rejects short DS reply");
        }

        byte[] noticeText = Encoding.ASCII.GetBytes("Guild announcement");
        byte[] notice = GuildChatProtocol.BuildNotice("GuildA", noticeText);
        Assert(notice.Length == 79 && notice[7] == 0x38
            && GuildChatProtocol.TryReadNotice(notice, out string guildName, out byte[] parsedNotice)
            && guildName == "GuildA" && parsedNotice.SequenceEqual(noticeText),
            "guild @> announcement uses the actual 79B DS Guild Notice route");
        notice[7] = 0x60;
        Assert(!GuildChatProtocol.TryReadRelay(notice, out _, out _, out _, out _)
            && !GuildChatProtocol.TryReadNotice(notice, out _, out _),
            "unsupported legacy 0x60 tag is never treated as a DS chat route");

        byte[] gens = GensFamilyProtocol.BuildQuery(23000, "test", 0x0102030405060708, "Hero", 0x1122334455667788);
        Assert(gens.Length == 56 && gens[6] == 0x02 && gens[8] == 0x11
            && BinaryPrimitives.ReadUInt16LittleEndian(gens.AsSpan(10, 2)) == 23000
            && BinaryPrimitives.ReadInt64LittleEndian(gens.AsSpan(24, 8)) == 0x0102030405060708
            && BinaryPrimitives.ReadInt64LittleEndian(gens.AsSpan(48, 8)) == 0x1122334455667788,
            "GensFamily load uses actual DS 0x11/02 query and CharacterIndex field");
        byte[] gensReply = new byte[56];
        gens.CopyTo(gensReply, 0); gensReply[43] = 0; gensReply[44] = 2;
        Assert(GensFamilyProtocol.TryReadReply(gensReply, out GensFamilyProtocol.Reply parsedGens)
            && parsedGens.Session == 23000 && parsedGens.AccountId == "test"
            && parsedGens.SessionToken == 0x0102030405060708 && parsedGens.CharacterName == "Hero"
            && parsedGens.Family == 2,
            "GensFamily loader parses only successful 56B 0x11/02 reply identity and Family");
        Console.WriteLine("INTEGRATION guild-chat PASSED: DS 0x50/0x51 88B relays, 0x38 notice, malformed frames rejected");
        return Task.CompletedTask;
    }
}
