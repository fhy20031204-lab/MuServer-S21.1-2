using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>Protocol/state round-trip assertions for the production 0x0C QuestKillCount path.</summary>
internal static class SelfTestQuestKillCount
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("quest-kill-count: " + message);
        }

        const int sessionId = 0x1234;
        const long token = 0x0102030405060708;
        const long characterIndex = 0x1122334455667788;
        const int correlationId = 0x10293847;
        byte[] query = QuestKillCountProtocol.BuildQueryRequest(
            sessionId, "Acct001", token, characterIndex, correlationId);
        Check(query.Length == QuestKillCountProtocol.QueryFrameLength
            && query[0] == 0x38 && BinaryPrimitives.ReadInt32LittleEndian(query.AsSpan(1, 4)) == query.Length
            && query[5] == 0xF9 && query[6] == 0 && query[8] == 0x0C,
            "query is a 56B DEVS 0x0C/00 frame");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(query.AsSpan(10, 2)) == sessionId
            && GameProtocol.ReadFixedString(query.AsSpan(12, 11)) == "Acct001"
            && BinaryPrimitives.ReadInt64LittleEndian(query.AsSpan(24, 8)) == token
            && BinaryPrimitives.ReadInt32LittleEndian(query.AsSpan(32, 4)) == correlationId
            && BinaryPrimitives.ReadInt64LittleEndian(query.AsSpan(48, 8)) == characterIndex,
            "query carries the S21 echo identity and DS CharacterIndex at their observed offsets");

        byte[] replyFrame = GameProtocol.BuildDevsFrame(0x0C, 0x00,
            new byte[QuestKillCountProtocol.ReplyFrameLength - 10]);
        query.AsSpan(10, 13).CopyTo(replyFrame.AsSpan(10));
        query.AsSpan(24, 19).CopyTo(replyFrame.AsSpan(24));
        const int questIndex = 27;
        BinaryPrimitives.WriteInt32LittleEndian(replyFrame.AsSpan(44, 4), questIndex);
        int[] monsters = [101, 202, 303, 404, 505];
        int[] kills = [7, 8, 9, 10, 11];
        for (int i = 0; i < QuestKillCountProtocol.GroupCount; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(replyFrame.AsSpan(48 + i * 4, 4), monsters[i]);
            BinaryPrimitives.WriteInt32LittleEndian(replyFrame.AsSpan(68 + i * 4, 4), kills[i]);
        }
        Check(QuestKillCountProtocol.TryParseReply(replyFrame, out QuestKillCountProtocol.Reply reply),
            "valid fixed 88B DS reply parses");
        Check(reply.SessionId == sessionId && reply.AccountId == "Acct001" && reply.SessionToken == token
            && reply.CorrelationId == correlationId && reply.QuestIndex == questIndex,
            "reply retains echoed session/account/token/correlation and QuestIndex");
        Check(reply.MonsterClasses.SequenceEqual(monsters) && reply.KillCounts.SequenceEqual(kills),
            "reply decodes all five MonsterClass/KillCount pairs");

        var progress = new QuestProgressTable();
        Check(progress.TryRestoreFromDataServer(reply.QuestIndex, reply.MonsterClasses, reply.KillCounts),
            "five-pair DS snapshot restores");
        Check(progress.CurrentQuestIndex == questIndex
            && Enumerable.Range(0, QuestKillCountProtocol.GroupCount)
                .All(i => progress.GetQuestIndex(i) == monsters[i] && progress.GetCount(i) == kills[i]),
            "all five groups, including slots 3/4, survive restore");

        byte[] save = QuestKillCountProtocol.BuildSaveRequest("Hero", characterIndex, progress);
        Check(save.Length == QuestKillCountProtocol.SaveFrameLength && save[0] == 0x38
            && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(1, 4)) == save.Length
            && save[5] == 0xF9 && save[6] == 0x30 && save[8] == 0x0C,
            "save is the DS writer's fixed 88B 0x0C/30 frame");
        Check(GameProtocol.ReadFixedString(save.AsSpan(23, 11)) == "Hero"
            && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(36, 4)) == questIndex
            && BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(80, 8)) == characterIndex,
            "save uses Name@23, QuestIndex@36 and CharacterIndex@80");
        Check(Enumerable.Range(0, QuestKillCountProtocol.GroupCount).All(i =>
                BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(40 + i * 4, 4)) == monsters[i]
                && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(60 + i * 4, 4)) == kills[i]),
            "save emits all five persisted pairs without truncation");
        Check(!QuestKillCountProtocol.TryParseReply(replyFrame.AsSpan(0, replyFrame.Length - 1), out _),
            "truncated DS reply is rejected");
        return checks;
    }
}
