using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// R197：CG <c>0x7E 01</c> 强化主树加点（原版 <c>sub_14028DD50</c>）的帧层、224B 记录新列与
/// 生产 handler 分支。0x7E 05/07 的被动树测试在 <see cref="SelfTest"/> 既有块，不重复。
/// </summary>
internal static class SelfTestEnhanceSkillMainTree
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("main-tree: " + message);
            }
        }

        // ---- 帧层 ----
        Check(EnhanceSkillMainTreeProtocol.TryParse(
                [0xC1, 7, 0x7E, 0x01, 2, 0xEC, 0x03], out byte group, out ushort skill)
              && group == 2 && skill == 1004,
            "0x7E 01 帧解析 [4]=Group [5..6]=Skill");
        Check(!EnhanceSkillMainTreeProtocol.TryParse([0xC1, 6, 0x7E, 0x01, 0, 0], out _, out _),
            "短帧拒（防御性，原版无长度门）");
        Check(!EnhanceSkillMainTreeProtocol.TryParse([0xC1, 7, 0x7E, 0x05, 0, 0, 0], out _, out _),
            "子码不符拒（01 ≠ 05）");

        byte[] reply = EnhanceSkillMainTreeProtocol.BuildReply(
            1, 90, 2, 10, 3, 0x11223344, 0x55667788);
        Check(reply.Length == 19 && reply[0] == 0xC1 && reply[1] == 0x13
              && reply[2] == 0x7E && reply[3] == 0x01 && reply[4] == 1
              && BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(5, 2)) == 90
              && reply[7] == 2 && reply[8] == 10
              && BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(9, 2)) == 3
              && BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(11, 4)) == 0x11223344
              && BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(15, 4)) == 0x55667788,
            "19B C1 13 7E 01：result/points/group/level/index/两值块");

        byte[] related = EnhanceSkillMainTreeProtocol.BuildRelatedNotify(5, 1075);
        Check(related.Length == 11 && related[0] == 0xC2 && related[1] == 0 && related[2] == 0x0B
              && related[3] == 0xA0 && related[4] == 0x20 && related[5] == 0xFE && related[6] == 0
              && related[7] == 5
              && BinaryPrimitives.ReadUInt16LittleEndian(related.AsSpan(8, 2)) == 1075
              && related[10] == (byte)((-(sbyte)(1075 & 0xFF)) & 7),
            "11B C2 00 0B A0 20 FE 00 + 关联槽/技能/尾字节");

        // ---- 224B 记录新列 + 值块 ----
        var values = new float[GameObjectEnhanceSkillTable.ValueSlotCount];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = i + 1;
        }

        var definition = new GameObjectEnhanceSkillTable.Definition(
            1002, 0, 0, 0, values, index: 3, minLevel: 10, maxLevel: 20);
        var gated = new GameObjectEnhanceSkillTable.Definition(
            1003, 0, 0, 0, values, index: 4, minLevel: 1, maxLevel: 20,
            requireSkills: [724, 0, 0], requireSkillPoints: [10, -1, -1]);
        Check(definition.Index == 3 && definition.MinLevel == 10 && definition.MaxLevel == 20
              && gated.RequireSkills.SequenceEqual([724, 0, 0])
              && gated.RequireSkillPoints.SequenceEqual([10, -1, -1]),
            "224B 记录 +8/+20/+24/+200..223 落到 Definition");
        Check(EnhanceSkillMainTreeProtocol.ValueBits(definition, 1)
                  == BitConverter.SingleToUInt32Bits(1f)
              && EnhanceSkillMainTreeProtocol.ValueBits(definition, 40)
                  == BitConverter.SingleToUInt32Bits(40f)
              && EnhanceSkillMainTreeProtocol.ValueBits(definition, 41) == 0,
            "值块 1-based 1..40；越界补 0");

        VerifyHostBranchesAsync(definition, gated, values, Check).GetAwaiter().GetResult();
        return checks;
    }

    private static async Task VerifyHostBranchesAsync(
        GameObjectEnhanceSkillTable.Definition definition,
        GameObjectEnhanceSkillTable.Definition gated,
        float[] values, Action<bool, string> check)
    {
        const int SessionId = 23002;
        var log = new ServerLog(Path.Combine(Path.GetTempPath(), "MuServer-MainTreeSelfTest"));
        var config = new GameServerConfig { EnhancePassiveEnabled = true };
        var host = new GameServerHost(config, new GameOptions { UseTransportCipher = false }, log);
        await using var listener = new ClientListener(config, log, new HeadCensus(), useTransportCipher: false);
        host.AttachPassiveTestListener(listener);
        host.AttachObjectTableForTest(listener);
        using var tcpListener = new TcpListener(IPAddress.Loopback, 0);
        tcpListener.Start();
        using var client = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)tcpListener.LocalEndpoint).Port, timeout.Token)
            .ConfigureAwait(false);
        using TcpClient accepted = await tcpListener.AcceptTcpClientAsync(timeout.Token).ConfigureAwait(false);
        var session = new ClientSession(SessionId, accepted)
        {
            State = SessionState.InGame,
            Type = SessionType.Player,
            SessionClass = 0,
            UseTransportCipher = false,
            Attributes = new CharacterAttributes
            {
                Level = EnhanceSkillTreeGate.RequiredLevel,
                Class = 0,
                // ★ 2026-11-03：`HandleMainTreeAdd` 现在过原生 `sub_14003DB20` 总门
                //   （EnhanceSkillTree ∧ MasterSkillTree ∧ Level≥400 ∧ ChangeUp≥2 ∧
                //    MasterLevel≥MasterSkillTreeMaxLevel ∧ ChangeUp≥3）。
                //   本夹具原先只给 Level=400 ⇒ 会被门拦下、测试等回包挂死。
                //   补齐真实前置条件（= 三转且大师满级的角色）。
                ChangeUp = EnhanceSkillTreeGate.RequiredChangeUp,
                MasterLevel = 400,
            },
            Skills = new ObjectSkillList(),
        };
        check(listener.InjectSessionForTest(session.Id, session), "注册真实 TCP 回帧会话");

        Func<int, int, int>? savedReader = CombatPipeline.SkillRecordField;
        // 基地 2584B 记录：职业列 1（class 0），其余需求 0；只在本测试生命周期内生效。
        CombatPipeline.SkillRecordField = (_, offset) =>
            offset == ObjectSkillList.RecordClassColumn ? 1 : 0;
        GameObjectEnhanceSkillTable.Load([definition]);
        GameObjectMasterSkillTable.LoadSkillHeaders([(1002, 1002, 7), (1003, 1003, 7), (724, 724, 7)]);
        try
        {
            NetworkStream stream = client.GetStream();
            var attrs = session.Attributes!;
            byte[] Frame(ushort skill) => [0xC1, 7, 0x7E, 0x01, 0, (byte)(skill & 0xFF), (byte)(skill >> 8)];
            byte[] ReadReply(ushort expectedSkill)
            {
                byte[] frame = new byte[EnhanceSkillMainTreeProtocol.ReplyLength];
                stream.ReadExactly(frame);
                check(frame[0] == 0xC1 && frame[1] == 0x13 && frame[2] == 0x7E && frame[3] == 0x01,
                    $"19B 回帧头（skill={expectedSkill}）");
                return frame;
            }
            byte[] ReadSkillList()
            {
                byte[] head = new byte[7];
                stream.ReadExactly(head);
                check(head[0] == 0xC2 && head[3] == 0xA0 && head[4] == 0x20,
                    "82 槽技能表帧头 C2 ?? ?? A0 20");
                int count = head[5];
                check(head[1] == 0 && head[2] == 7 + count * 4,
                    "82 槽技能表长度 = 7 + 4×count");
                byte[] rest = new byte[count * 4];
                stream.ReadExactly(rest);
                return head.Concat(rest).ToArray();
            }

            session.PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u);
            session.EnhancePassivePoints = 5;
            host.HandleMainTreeAdd(session, Frame(1002));
            byte[] poor = ReadReply(1002);
            GameObjectEnhanceSkillSlot[] poorSlots = host.EnhanceSlotsForTest(session);
            check(poor[4] == EnhanceSkillMainTreeProtocol.ResultPointsInsufficient
                  && session.EnhancePassivePoints == 5
                  && (poorSlots.Length == 0
                      || poorSlots[0].SkillIndex == GameObjectEnhanceSkillSlot.Empty),
                "点数 < MinLevel ⇒ 19B result 7，槽与点数不变（原生失败帧其余字段未初始化 ⇒ 本仓清零）");

            session.PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u);
            session.EnhancePassivePoints = 100;
            host.HandleMainTreeAdd(session, Frame(1002));
            byte[] fresh = ReadReply(1002);
            byte[] freshList = ReadSkillList();
            check(freshList[5] == session.Skills!.UsedSlots,
                "新学成功：82 槽技能表 count 与权威表一致");
            GameObjectEnhanceSkillSlot[] enhance = host.EnhanceSlotsForTest(session);
            check(fresh[4] == EnhanceSkillMainTreeProtocol.ResultSuccess
                  && fresh[8] == 10
                  && BinaryPrimitives.ReadUInt16LittleEndian(fresh.AsSpan(9, 2)) == 3
                  && BinaryPrimitives.ReadUInt32LittleEndian(fresh.AsSpan(11, 4))
                      == BitConverter.SingleToUInt32Bits(values[9])
                  && BinaryPrimitives.ReadUInt32LittleEndian(fresh.AsSpan(15, 4))
                      == BitConverter.SingleToUInt32Bits(values[10])
                  && session.EnhancePassivePoints == 90,
                "无槽：新槽 Lv=MinLevel-1=9，回帧 Lv10/Index3/值块 10+11，扣 10 点");
            check(enhance[0].SkillIndex == 1002 && enhance[0].Level == 9
                  && enhance[0].Group == 0
                  && enhance[0].DefinitionMarker == GameObjectEnhanceSkillSlot.DefinitionFree,
                "无槽：120 强化槽第 0 位落 1002/Lv9/Group0/marker=0xFFFF");

            session.PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u);
            host.HandleMainTreeAdd(session, Frame(1002));
            byte[] up = ReadReply(1002);
            _ = ReadSkillList();
            check(up[4] == EnhanceSkillMainTreeProtocol.ResultSuccess && up[8] == 20
                  && session.EnhancePassivePoints == 80
                  && enhance[0].Level == 19,
                "已有槽：等级 = MinLevel + 9 = 19，回帧 Lv20，再扣 10 点");

            session.PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u);
            host.HandleMainTreeAdd(session, Frame(1002));
            byte[] capped = ReadReply(1002);
            check(capped[4] == EnhanceSkillMainTreeProtocol.ResultInvalid
                  && session.EnhancePassivePoints == 80
                  && enhance[0].Level == 19,
                "已有槽 Level+1 ≥ MaxLevel ⇒ result 4，不扣点不改槽");

            // ---- 需求链：RequireSkill1=724 且需 Lv≥10（level+1 ≥ 10）----
            GameObjectEnhanceSkillTable.Load([definition, gated]);
            session.EnhancePassivePoints = 10;
            session.PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u);
            host.HandleMainTreeAdd(session, Frame(1003));
            byte[] missing = ReadReply(1003);
            check(missing[4] == EnhanceSkillMainTreeProtocol.ResultInvalid
                  && session.EnhancePassivePoints == 10,
                "需求技能不在三容器 ⇒ result 4，不扣点");

            check(session.Skills!.TryAdd(724, 9, attrs, CombatPipeline.SkillRecordField),
                "测试夹具：基础技能 724 以 Lv9 落 82 槽");
            session.EnhancePassivePoints = 10;
            session.PassiveCooldownTick = unchecked((uint)Environment.TickCount - 1000u);
            host.HandleMainTreeAdd(session, Frame(1003));
            byte[] relatedFrame = new byte[11];
            stream.ReadExactly(relatedFrame);
            byte[] gatedReply = ReadReply(1003);
            byte[] gatedList = ReadSkillList();
            check(gatedList[5] == 2,
                "需求满足：82 槽技能表含 724 + 1003 两条");
            check(relatedFrame[0] == 0xC2 && relatedFrame[3] == 0xA0 && relatedFrame[7] == 0
                  && BinaryPrimitives.ReadUInt16LittleEndian(relatedFrame.AsSpan(8, 2)) == 1003,
                "需求满足：先发 11B 关联帧，基础槽号 = 0");
            check(gatedReply[4] == EnhanceSkillMainTreeProtocol.ResultSuccess
                  && gatedReply[8] == 1 && session.EnhancePassivePoints == 9
                  && host.EnhanceSlotsForTest(session).Any(slot => slot.SkillIndex == 1003 && slot.Level == 0),
                "需求满足：19B success Lv1、扣 1 点、强化槽 1003/Lv0");

            check(session.Skills.TryGetLevel(1003, out int baseLevel) && baseLevel == 0,
                "RequireSkill1 非 0 ⇒ 同步落基础技能 82 槽（Lv=MinLevel-1=0）");
        }
        finally
        {
            CombatPipeline.SkillRecordField = savedReader;
            GameObjectEnhanceSkillTable.Clear();
            GameObjectMasterSkillTable.Clear();
        }
    }
}
