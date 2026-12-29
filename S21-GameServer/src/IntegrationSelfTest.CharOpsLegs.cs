using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// ★ 2026-11-05 G-52 余项：<c>F3 16</c>（改名）/ <c>F3 30</c>（选项存档）两条腿的 socket 级端到端。
    ///
    /// <para>钉的是<b>生产接线</b>，不是构造器：断言顺序刻意做成「先负向后正向」——</para>
    /// <list type="number">
    /// <item>LoggedIn 态发 <c>F3 30</c> ⇒ DS 侧<b>不得</b>出现 0x33（原生门 <c>sess+24 == 3</c>）。</item>
    /// <item>LoggedIn 态发 <c>F3 16</c> ⇒ DS 收到 56B head <c>0x0B</c>（账号/10B 双名/句柄逐格）；DS 回 56B ⇒
    /// 客户端收到 <c>C1 19 A0 37</c> 25B（旧名/新名/结果码）。</item>
    /// <item>选角进 InGame 后发 <c>F3 30</c> ⇒ DS 收到 80B head <c>0x33</c>，且
    /// <c>[72..79]</c> == 选角回包里的 CharacterIndex（本仓 <c>session.CharacterIndex</c> 的唯一生产者）。</item>
    /// </list>
    /// </summary>
    internal static async Task RunCharOpsRenameOptionSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.CharOpsLegs", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            // F3 26 的唯一载荷源；取非对称值 ⇒ 端序/来源抄错都会当场红。
            BattleCoreNotice = 0x01020304,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(600, cancellation.Token).ConfigureAwait(false);
            await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] join = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort slot = BinaryPrimitives.ReadUInt16LittleEndian(join.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(slot, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            // ── ① 负向：LoggedIn 态 F3 30 必须被状态门挡住（原生 sess+24 == 3）──
            var optionFrame = new byte[34];
            optionFrame[0] = 0xC1; optionFrame[1] = 34; optionFrame[2] = 0xF3; optionFrame[3] = 0x30;
            for (int i = 0; i < 20; i++) optionFrame[4 + i] = (byte)(0x30 + i);
            optionFrame[24] = 1; optionFrame[25] = 2; optionFrame[26] = 3; optionFrame[27] = 4;
            optionFrame[28] = 5; optionFrame[29] = 6;
            BinaryPrimitives.WriteUInt32LittleEndian(optionFrame.AsSpan(30, 4), 0x01020304);
            await client.SendAsync(optionFrame, cancellation.Token).ConfigureAwait(false);
            byte[]? premature = await fakeDs.TryReadDevsRequestWithinAsync(
                0x33, 0x00, TimeSpan.FromMilliseconds(500), cancellation.Token).ConfigureAwait(false);
            Assert(premature is null, "F3 30 in LoggedIn must not reach DataServer (native sess+24 == 3 gate)");

            // ── ② 正向：F3 16 改名整链 ──
            var renameFrame = new byte[24];
            renameFrame[0] = 0xC1; renameFrame[1] = 24; renameFrame[2] = 0xF3; renameFrame[3] = 0x16;
            GameProtocol.WriteFixedString(renameFrame.AsSpan(4, 10), "Hero");
            GameProtocol.WriteFixedString(renameFrame.AsSpan(14, 10), "HeroX");
            await client.SendAsync(renameFrame, cancellation.Token).ConfigureAwait(false);

            byte[] rename = await fakeDs.ReadDevsRequestAsync(
                cancellation.Token, expectedHead: CharacterOpsProtocol.DgHeadRename, expectedSub: 0x00).ConfigureAwait(false);
            Assert(rename.Length == 56, $"rename request must be 56B (got {rename.Length})");
            Assert(rename[5] == GameProtocol.DevsConstant && rename[8] == CharacterOpsProtocol.DgHeadRename,
                "rename request is DEVS head 0x0B");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(rename.AsSpan(10, 2)) == slot,
                "rename request carries the client session index");
            Assert(GameProtocol.ReadFixedString(rename.AsSpan(12, 11)) == "test",
                "rename request carries the authenticated account at [12..22]");
            Assert(rename[23] == 0, "rename request keeps [23] zero (native leaves it on stack)");
            Assert(GameProtocol.ReadFixedString(rename.AsSpan(32, 10)) == "Hero"
                   && rename[42] == 0
                   && GameProtocol.ReadFixedString(rename.AsSpan(43, 10)) == "HeroX"
                   && rename[53] == 0,
                $"rename request carries 10B old/new names with explicit NUL (got {Convert.ToHexString(rename.AsSpan(32, 22))})");

            var renameReply = new byte[56];
            FillDevs(renameReply, CharacterOpsProtocol.DgHeadRename, 0x00, 0x00);
            rename.AsSpan(10, 44).CopyTo(renameReply.AsSpan(10));   // 原样回显 [10..53]
            renameReply[54] = 1;                                    // result = 改名成功
            await fakeDs.SendRawReplyAsync(renameReply, cancellation.Token).ConfigureAwait(false);

            byte[] cg = await ReadFrameAsync(client.Stream, 25, cancellation.Token).ConfigureAwait(false);
            Assert(cg[0] == 0xC1 && cg[1] == 0x19 && cg[2] == 0xA0 && cg[3] == 0x37,
                $"rename reply must be C1 19 A0 37 (got {Convert.ToHexString(cg[..4])})");
            Assert(GameProtocol.ReadFixedString(cg.AsSpan(4, 10)) == "Hero"
                   && GameProtocol.ReadFixedString(cg.AsSpan(14, 10)) == "HeroX"
                   && cg[24] == 1,
                "rename reply carries old name / new name / DS result code");

            // ── ③ 选角进 InGame（CharacterIndex=4242 由夹具写入回包 [9144]）──
            await client.SendAsync([0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0],
                cancellation.Token).ConfigureAwait(false);
            byte[] select = await fakeDs.ReadDevsRequestAsync(
                cancellation.Token, expectedHead: CharacterOpsProtocol.DgHeadSelect).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(select, cancellation.Token, characterIndex: 4242,
                configureReply: reply =>
                {
                    // ★ G-52 续刀二：给 F3 E3 一条真「已学」技能 —— MagicList 82 槽先全哨兵，
                    //   槽 0 写 41（DK 的 Twisting Slash：RequireLevel/Energy=0、DK 列=1）。
                    reply.AsSpan(6091, ObjectSkillList.MagicListBytes).Fill(0xFF);
                    reply[6091] = 41;   // low
                    reply[6092] = 1;    // level
                    reply[6093] = 0;    // high
                }).ConfigureAwait(false);
            _ = await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ── ④ 正向：InGame 态 F3 30 → DG 33/00 80B ──
            await client.SendAsync(optionFrame, cancellation.Token).ConfigureAwait(false);
            byte[] option = await fakeDs.ReadDevsRequestAsync(
                cancellation.Token, expectedHead: CharacterOpsProtocol.DgHeadOptionSave, expectedSub: 0x00).ConfigureAwait(false);
            Assert(option.Length == 80, $"option-save request must be 80B (got {option.Length})");
            Assert(option[6] == 0x00 && option[8] == CharacterOpsProtocol.DgHeadOptionSave,
                "option-save request is DEVS head 0x33 sub 0x00");
            Assert(GameProtocol.ReadFixedString(option.AsSpan(12, 11)) == "test",
                "option-save keeps the account at [12..22] and the character name at [23..33]");
            Assert(GameProtocol.ReadFixedString(option.AsSpan(23, 11)) == "Hero",
                "option-save carries the bound character name at [23..33]");
            Assert(option.AsSpan(34, 20).SequenceEqual(optionFrame.AsSpan(4, 20)),
                "SkillKey 20B is the client [4..23] block verbatim");
            Assert(option[54] == 1 && option[55] == 2 && option[56] == 3 && option[57] == 4
                   && option[58] == 5 && option[59] == 6,
                "six option toggles land at [54..59]");
            Assert(option[60] == 0x01 && option[61] == 0x02 && option[62] == 0x03 && option[63] == 0x04,
                $"QWERLevel is written big-endian (native htonl; got {Convert.ToHexString(option.AsSpan(60, 4))})");
            Assert(BinaryPrimitives.ReadInt64LittleEndian(option.AsSpan(72, 8)) == 4242,
                $"CharacterIndex at [72..79] must be the select-reply value 4242 " +
                $"(got {BinaryPrimitives.ReadInt64LittleEndian(option.AsSpan(72, 8))}) — " +
                "this is the only assertion that proves session.CharacterIndex is produced by selection");

            // ── ⑤ F3 E3 → 12B C1 0C 55 94 <physi+enh> <magic+enh>（原生 sub_14041EEA0）──
            ClientSession session = host.ResolveSessionForLinkTest(slot)
                ?? throw new InvalidOperationException("char-ops: selected session missing");
            GameObject entity = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("char-ops: selected entity missing");
            Assert(Convert.ToInt32(ReadProp(entity, "MainSkillSelected")) == 0,
                "fixture must start with MainSkillSelected = 0 (otherwise the first request short-circuits)");
            await client.SendAsync([0xC1, 0x06, 0xF3, CharacterOpsProtocol.CgSubMainSkillSelect, 0x00, 0x29],
                cancellation.Token).ConfigureAwait(false);
            byte[] mainSkill = await ReadFrameAsync(client.Stream, 12, cancellation.Token).ConfigureAwait(false);
            Assert(mainSkill[0] == 0xC1 && mainSkill[1] == 0x0C && mainSkill[2] == 0x55 && mainSkill[3] == 0x94,
                $"F3 E3 reply must be C1 0C 55 94 (got {Convert.ToHexString(mainSkill[..4])})");
            int enhanced = Convert.ToInt32(ReadProp(entity, "EnhancedSkillSpeed"));
            int expectedPhysi = Convert.ToInt32(ReadProp(entity, "PhysiSpeed")) + enhanced;
            int expectedMagic = Convert.ToInt32(ReadProp(entity, "MagicSpeed")) + enhanced;
            Assert(BinaryPrimitives.ReadInt32LittleEndian(mainSkill.AsSpan(4, 4)) == expectedPhysi
                   && BinaryPrimitives.ReadInt32LittleEndian(mainSkill.AsSpan(8, 4)) == expectedMagic,
                $"F3 E3 payload must be EnhancedSkillSpeed + PhysiSpeed/MagicSpeed " +
                $"(expected {expectedPhysi}/{expectedMagic}, got " +
                $"{BinaryPrimitives.ReadInt32LittleEndian(mainSkill.AsSpan(4, 4))}/" +
                $"{BinaryPrimitives.ReadInt32LittleEndian(mainSkill.AsSpan(8, 4))})");
            Assert(Convert.ToInt32(ReadProp(entity, "MainSkillSelected")) == 0x29,
                $"MainSkillSelected must store the RAW request 0x29 (got {ReadProp(entity, "MainSkillSelected")})");
            Assert(Convert.ToInt32(ReadProp(entity, "MainSkillSelectedReqCount")) == 0
                   && !Convert.ToBoolean(ReadProp(entity, "MainSkillSelectedReqCheck"))
                   && Convert.ToUInt32(ReadProp(entity, "MainSkillSelectedTicket")) != 0,
                "F3 E3 must clear 5290/5292 and stamp 5296 with GetTickCount");

            // 同一技能重复选择 ⇒ 原生裸返回（不得再回帧）
            await client.SendAsync([0xC1, 0x06, 0xF3, CharacterOpsProtocol.CgSubMainSkillSelect, 0x00, 0x29],
                cancellation.Token).ConfigureAwait(false);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token,
                "F3 E3 same skill must return without a frame (obj+5288 equality gate)").ConfigureAwait(false);

            // 未学技能 3000（0x0BB8）⇒ sub_140464860 未命中 ⇒ 裸返回、状态不变
            await client.SendAsync([0xC1, 0x06, 0xF3, CharacterOpsProtocol.CgSubMainSkillSelect, 0x0B, 0xB8],
                cancellation.Token).ConfigureAwait(false);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token,
                "F3 E3 unknown skill must be dropped by sub_140464860").ConfigureAwait(false);
            Assert(Convert.ToInt32(ReadProp(entity, "MainSkillSelected")) == 0x29,
                "unknown skill must not overwrite MainSkillSelected");

            // ── ⑤ F3 26 → 8B C1 08 A0 40 <BattleCoreNotice>（原生 sub_14041EC20，InGame 门）──
            await client.SendAsync([0xC1, 0x04, 0xF3, CharacterOpsProtocol.CgSubBattleCoreNotice],
                cancellation.Token).ConfigureAwait(false);
            byte[] battleCore = await ReadFrameAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            Assert(battleCore[0] == 0xC1 && battleCore[1] == 0x08 && battleCore[2] == 0xA0
                   && battleCore[3] == 0x40,
                $"F3 26 reply must be C1 08 A0 40 (got {Convert.ToHexString(battleCore[..4])})");
            Assert(battleCore.AsSpan(4, 4).SequenceEqual(new byte[] { 0x04, 0x03, 0x02, 0x01 }),
                $"F3 26 payload must be the little-endian BattleCoreNotice 0x01020304 " +
                $"(got {Convert.ToHexString(battleCore.AsSpan(4, 4))})");

            // ── ⑥ F3 60 → 5B C1 05 A0 51 01（effect 292 未挂载 ⇒ 哨兵 ⇒ 1）──
            await client.SendAsync([0xC1, 0x04, 0xF3, CharacterOpsProtocol.CgSubEffectRemovalState],
                cancellation.Token).ConfigureAwait(false);
            byte[] effectState = await ReadFrameAsync(client.Stream, 5, cancellation.Token).ConfigureAwait(false);
            Assert(effectState[0] == 0xC1 && effectState[1] == 0x05 && effectState[2] == 0xA0
                   && effectState[3] == 0x51 && effectState[4] == 1,
                $"F3 60 must reply C1 05 A0 51 01 for an unloaded effect 292 " +
                $"(got {Convert.ToHexString(effectState)}) — the sentinel branch is 1, not 0");
        }
        finally
        {
            cancellation.Cancel();
            try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: char-ops legs — F3 16 → DG 0B/00 56B → C1 19 A0 37; " +
            "F3 30 gated in LoggedIn → DG 33/00 80B in InGame with character index 4242; " +
            "F3 26 → C1 08 A0 40 <BattleCoreNotice LE>; F3 60 → C1 05 A0 51 <sentinel=1>; " +
            "F3 E3 → C1 0C 55 94 <physi+enh/magic+enh> with learned-skill gate and equality short-circuit.");
    }
}
