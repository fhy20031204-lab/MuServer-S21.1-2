using System.Buffers.Binary;
using MuServer.Protocol;

namespace MuServer.GameServer;

/// <summary>
/// GS↔DS wire contract for QuestKillCount. The DS 0x0C/00 handler reads the
/// CharacterIndex at [48..55] and echoes [10..22]/[24..42] into its fixed 88B
/// reply; the S21 GS DG receiver then checks session@10, account@12, and the
/// session token@24 before applying QuestIndex@44 plus all five MC/KC pairs.
/// The rewrite puts a private selection-generation nonce at [32..35]; DS echoes
/// that reserved range, while the native receiver itself does not inspect it.
/// The DS 0x0C/30 writer consumes the 88B save form and deliberately has no ACK.
/// </summary>
internal static class QuestKillCountProtocol
{
    internal const byte Head = 0x0C;
    internal const byte QuerySubHead = 0x00;
    internal const byte SaveSubHead = 0x30;
    internal const int GroupCount = 5;
    internal const int QueryFrameLength = 56;
    internal const int SaveFrameLength = 88;
    internal const int ReplyFrameLength = 88;

    internal readonly record struct Reply(
        ushort SessionId,
        string AccountId,
        long SessionToken,
        int CorrelationId,
        int QuestIndex,
        int[] MonsterClasses,
        int[] KillCounts);

    /// <summary>
    /// Build a DS query. The prefix fields are correlation data echoed verbatim
    /// by CQuestHandler; the database key is CharacterIndex@48.
    /// </summary>
    internal static byte[] BuildQueryRequest(
        int sessionId, string accountId, long sessionToken, long characterIndex, int correlationId)
    {
        if ((uint)sessionId > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(sessionId));
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        byte[] frame = GameProtocol.BuildDevsFrame(Head, QuerySubHead, new byte[QueryFrameLength - 10]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10, 2), (ushort)sessionId);
        GameProtocol.WriteFixedString(frame.AsSpan(12, 11), accountId);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), sessionToken);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(32, 4), correlationId);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(48, 8), characterIndex);
        return frame;
    }

    /// <summary>Parse the DS 0x0C/00 fixed 88B response and its echoed correlation fields.</summary>
    internal static bool TryParseReply(ReadOnlySpan<byte> frame, out Reply reply)
    {
        reply = default;
        if (frame.Length != ReplyFrameLength || frame[0] != 0x38
            || BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4)) != ReplyFrameLength
            || frame[5] != 0xF9 || frame[6] != QuerySubHead || frame[8] != Head)
        {
            return false;
        }

        var monsterClasses = new int[GroupCount];
        var killCounts = new int[GroupCount];
        for (int i = 0; i < GroupCount; i++)
        {
            monsterClasses[i] = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(48 + i * 4, 4));
            killCounts[i] = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(68 + i * 4, 4));
        }

        reply = new Reply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(10, 2)),
            GameProtocol.ReadFixedString(frame.Slice(12, 11)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(24, 8)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(32, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(44, 4)),
            monsterClasses,
            killCounts);
        return true;
    }

    /// <summary>
    /// Build the DS 0x0C/30 save frame. All five persisted pairs are emitted;
    /// this prevents overwriting DS-only slots 3/4 with fabricated defaults.
    /// </summary>
    internal static byte[] BuildSaveRequest(
        string characterName,
        long characterIndex,
        QuestProgressTable progress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(characterName);
        ArgumentNullException.ThrowIfNull(progress);

        byte[] frame = GameProtocol.BuildDevsFrame(Head, SaveSubHead, new byte[SaveFrameLength - 10]);
        GameProtocol.WriteFixedString(frame.AsSpan(23, 11), characterName);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(36, 4), progress.CurrentQuestIndex);
        for (int i = 0; i < GroupCount; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(40 + i * 4, 4), progress.GetQuestIndex(i));
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(60 + i * 4, 4), progress.GetCount(i));
        }
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(80, 8), characterIndex);
        return frame;
    }
}
