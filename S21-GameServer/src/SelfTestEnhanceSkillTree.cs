using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>R170 台架：强化/被动技能树装载回帧（<c>sub_14028F1A0</c>）的帧层与记录解码。</summary>
internal static class SelfTestEnhanceSkillTree
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("enhance-tree: " + message); }
        }

        // ---- ① 记录解码（原版 v11/v13/v14 三行）----
        Check(EnhanceSkillTreeProtocol.DecodeRecord([0x05, 0x03, 0x00, 0x02])
                == new EnhanceSkillTreeProtocol.Record(5, 3, 2),
            "record {05,03,00,02} ⇒ key 5 / level 3 / group 2");
        Check(EnhanceSkillTreeProtocol.DecodeRecord([0x34, 0x01, 0x02, 0x07])
                == new EnhanceSkillTreeProtocol.Record(0x0234, 1, 7),
            "record key = indexLow | indexHigh<<8 ⇒ 0x0234");
        Check(EnhanceSkillTreeProtocol.DecodeRecord([0xFF, 0xFF, 0xFF, 0xFF]).IsEmpty,
            "record key 0xFFFF ⇒ empty slot");
        Check(EnhanceSkillTreeProtocol.DecodeRecord([0xFF, 0x09, 0x00, 0x04]).IsEmpty,
            "indexLow 0xFF + indexHigh 0 ⇒ native rewrites indexHigh to 0xFF ⇒ key 0xFFFF ⇒ empty");
        Check(EnhanceSkillTreeProtocol.DecodeRecord([0xFF, 0x09, 0x03, 0x04])
                == new EnhanceSkillTreeProtocol.Record(0x03FF, 9, 4),
            "indexLow 0xFF with non-zero indexHigh keeps key 0x03FF");

        // ---- ② 帧识别 ----
        var frame = new byte[EnhanceSkillTreeProtocol.FrameMinLength];
        frame[0] = GameProtocol.DevsMarker;
        frame[6] = EnhanceSkillTreeProtocol.SubEnhanceSkillTree;
        frame[8] = EnhanceSkillTreeProtocol.DgHead;
        Check(EnhanceSkillTreeProtocol.IsEnhanceSkillTreeReply(frame),
            "enhance-tree reply recognised (0x38 / sub 0x31 / head 0x0D)");
        Check(!EnhanceSkillTreeProtocol.IsEnhanceSkillTreeReply(frame.AsSpan(0, 8)),
            "short frame rejected by the identifier check");
        byte[] wrongSub = (byte[])frame.Clone();
        wrongSub[6] = 0x04;
        Check(!EnhanceSkillTreeProtocol.IsEnhanceSkillTreeReply(wrongSub),
            "sub 0x04 (coint reply) is not the enhance-tree chain");
        byte[] wrongHead = (byte[])frame.Clone();
        wrongHead[8] = 0x0F;
        Check(!EnhanceSkillTreeProtocol.IsEnhanceSkillTreeReply(wrongHead),
            "head 0x0F (command-reset / coint) is not the enhance-tree chain");

        // ---- ③ 全帧解析 ----
        BinaryPrimitives.WriteUInt16LittleEndian(
            frame.AsSpan(EnhanceSkillTreeProtocol.OffsetSession, 2), 23001);
        GameProtocol.WriteFixedString(frame.AsSpan(EnhanceSkillTreeProtocol.OffsetAccount, 11), "testacct");
        BinaryPrimitives.WriteInt64LittleEndian(
            frame.AsSpan(EnhanceSkillTreeProtocol.OffsetHandle, 8), 0x1122334455L);
        BinaryPrimitives.WriteInt32LittleEndian(
            frame.AsSpan(EnhanceSkillTreeProtocol.OffsetPoints, 4), 42);
        // 强化槽 0 = 技能 5 / 等级 3 / 组 2；槽 1 = 空；被动槽 0 = 技能 0x0234 / 等级 1 / 组 7
        byte[] enhance0 = [0x05, 0x03, 0x00, 0x02];
        enhance0.CopyTo(frame, EnhanceSkillTreeProtocol.OffsetEnhanceRecords);
        byte[] enhance1 = [0xFF, 0x00, 0x00, 0x00];
        enhance1.CopyTo(frame, EnhanceSkillTreeProtocol.OffsetEnhanceRecords + 4);
        byte[] passive0 = [0x34, 0x01, 0x02, 0x07];
        passive0.CopyTo(frame, EnhanceSkillTreeProtocol.OffsetPassiveRecords);

        Check(EnhanceSkillTreeProtocol.TryParseReply(frame, out EnhanceSkillTreeProtocol.Reply reply)
            && reply.Session == 23001 && reply.Account == "testacct"
            && reply.Handle == 0x1122334455L && reply.Points == 42,
            "enhance-tree header decodes at the native offsets (session/account/handle/points)");
        Check(reply.Enhance.Count == 120 && reply.Passive.Count == 40,
            "record arrays are always 120 / 40 long (empty slots kept)");
        Check(reply.Enhance[0] == new EnhanceSkillTreeProtocol.Record(5, 3, 2)
            && reply.Enhance[1].IsEmpty
            && reply.Enhance[119] == new EnhanceSkillTreeProtocol.Record(0, 0, 0)
            && reply.Passive[0] == new EnhanceSkillTreeProtocol.Record(0x0234, 1, 7),
            "enhance[0]/enhance[1]/enhance[119] and passive[0] decode in place " +
            "(untouched all-zero record ⇒ key 0, which is a real record and NOT an empty slot)");
        Check(!EnhanceSkillTreeProtocol.TryParseReply(frame.AsSpan(0, 0x2AF), out _),
            "one byte short of 0x2B0 is rejected");

        // ---- ④ 槽写器（原版 sub_14045D970 前五字段 + 覆盖门）----
        GameObjectEnhanceSkillSlot written = EnhanceSkillSlotWriter.Write(
            EnhanceSkillSlotWriter.EmptySlot, 0x0234, level: 3, group: 7,
            definitionMarker: GameObjectEnhanceSkillSlot.DefinitionFree, mappedIndex: null, out bool ok);
        Check(ok
            && written.SkillIndex == 0x0234
            && written.Level == 3
            && written.Group == 7
            && written.MatchIndex == 0x0234                 // 原版兜底支：映射号 = 技能号
            && written.DefinitionMarker == GameObjectEnhanceSkillSlot.DefinitionFree,
            "Write fills +12/+8/+14/+10 (fallback = key) and keeps +16 = 0xFFFF on the load path");
        Check(EnhanceSkillSlotWriter.Write(
                EnhanceSkillSlotWriter.EmptySlot, 0x0234, 3, 7,
                GameObjectEnhanceSkillSlot.DefinitionFree, mappedIndex: 0x0100, out _).MatchIndex == 0x0100,
            "explicit mappedIndex overrides the fallback");

        GameObjectEnhanceSkillSlot occupied = written;
        GameObjectEnhanceSkillSlot blockedSlot = EnhanceSkillSlotWriter.Write(
            occupied, 100, 1, 0, GameObjectEnhanceSkillSlot.DefinitionFree, null, out bool blocked);
        Check(!blocked && blockedSlot == occupied,
            "occupied slot + key < 300 ⇒ refused (native `*(u16*)(slot+12) != 0xFFFF && n300 < 300` ⇒ return 0)");
        GameObjectEnhanceSkillSlot overwritten = EnhanceSkillSlotWriter.Write(
            occupied, 300, 1, 0, GameObjectEnhanceSkillSlot.DefinitionFree, null, out bool allowed);
        Check(allowed && overwritten.SkillIndex == 300,
            "occupied slot + key >= 300 ⇒ overwrite allowed");
        _ = EnhanceSkillSlotWriter.Write(
            EnhanceSkillSlotWriter.EmptySlot, 5, 1, 0,
            GameObjectEnhanceSkillSlot.DefinitionFree, null, out bool freeOk);
        Check(freeOk, "free slot accepts any key (no overwrite gate)");

        // ---- ⑤ 装载去重门（原版 #5 GetSkill error）----
        // ★ 原版「已登记」判据 = `marker != 0xFFFF ∨ 残留技能构成有效大师头`。装载路径写进去的槽
        //   marker 恒 0xFFFF、且普通技能不构成大师头 ⇒ **装载槽不参与去重**（原版如此，不是本仓取舍）。
        var tree = new GameObjectEnhanceSkillSlot[EnhanceSkillTreeProtocol.EnhanceRecordCount];
        Array.Fill(tree, EnhanceSkillSlotWriter.EmptySlot);
        tree[0] = written;
        Check(!EnhanceSkillSlotWriter.AlreadyPresent(
                tree, 0x0234, 7, GameObjectMasterSkillTable.IsValidPassiveMasterHeader),
            "load-path slot (marker 0xFFFF + non-master skill) is NOT examined ⇒ duplicate gate stays silent");
        tree[0] = written with { DefinitionMarker = 0 };
        Check(EnhanceSkillSlotWriter.AlreadyPresent(
                tree, 0x0234, 7, GameObjectMasterSkillTable.IsValidPassiveMasterHeader),
            "same skill + group with a non-free marker IS a duplicate");
        Check(!EnhanceSkillSlotWriter.AlreadyPresent(
                tree, 0x0234, 8, GameObjectMasterSkillTable.IsValidPassiveMasterHeader),
            "same skill with a different group is not a duplicate");

        return checks;
    }
}
