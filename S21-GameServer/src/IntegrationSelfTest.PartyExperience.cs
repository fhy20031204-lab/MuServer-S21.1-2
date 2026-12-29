using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunPartyExperienceTestAsync(bool renewal = false)
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string data = Path.Combine(directory, "Data");
        string move = Path.Combine(data, "Move");
        string terrain = Path.Combine(data, "Terrain");
        string monster = Path.Combine(data, "Monster");
        Directory.CreateDirectory(move);
        Directory.CreateDirectory(terrain);
        Directory.CreateDirectory(monster);

        // The host still runs its normal spawn, viewport, player-packet, death-event,
        // and reward paths. Only the fixture data is tiny and deterministic.
        await File.WriteAllTextAsync(Path.Combine(move, "MapAttribute.xml"),
            "<MapAttribute><Map MapNumber=\"0\" FileName=\"party-flat.att\" /></MapAttribute>")
            .ConfigureAwait(false);
        byte[] flatTerrain = new byte[3 + 256 * 256];
        flatTerrain[1] = byte.MaxValue;
        flatTerrain[2] = byte.MaxValue;
        await File.WriteAllBytesAsync(Path.Combine(terrain, "party-flat.att"), flatTerrain).ConfigureAwait(false);

        const int monsterClass = 555;
        const int monsterX = 10;
        const int monsterY = 10;
        const int playerX = 10;
        const int playerY = 11;
        string monsterPath = Path.Combine(monster, "Monster.xml");
        string spawnPath = Path.Combine(monster, "MonsterSetBase.xml");
        // Deliberately omit MonsterExpLevel. The test vector uses native monster
        // Level=1 for the legacy party formula and does not silently fall back to
        // the solo BaseExperience formula.
        string expLevelAttribute = renewal ? "MonsterExpLevel=\"1\" " : string.Empty;
        await File.WriteAllTextAsync(monsterPath,
            $"<MonsterList><Monster Index=\"{monsterClass}\" Name=\"PartyProbe\" Level=\"1\" {expLevelAttribute}" +
            "MaxLife=\"1\" MaxMana=\"0\" RegenTime=\"60\" DamageMin=\"0\" DamageMax=\"0\" " +
            "Defense=\"0\" AttackRate=\"0\" DefenseRate=\"0\" AttackRange=\"1\" " +
            "ViewRange=\"5\" MoveSpeed=\"1000\" AttackSpeed=\"1000\" MoneyRate=\"1\" /></MonsterList>")
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(spawnPath,
            $"<MonsterSetBase><SPOT><Config Class=\"{monsterClass}\" Range=\"0\" " +
            $"BeginPosX=\"{monsterX}\" BeginPosY=\"{monsterY}\" EndPosX=\"{monsterX}\" " +
            $"EndPosY=\"{monsterY}\" Direction=\"0\" Quantity=\"1\" Element=\"0\" " +
            "RewpawnTime=\"60000\" /></SPOT></MonsterSetBase>")
            .ConfigureAwait(false);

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
            MapAttributeDataPath = Path.Combine(move, "MapAttribute.xml"),
            MonsterDataPath = monsterPath,
            MonsterSetBaseDataPath = spawnPath,
            MonsterSetBaseMap = 0,
            MonsterSetBaseMaps = string.Empty,
            EnableMonsterSimulation = true,
            AddExperienceRates = [1, 1, 1, 1],
            PveBaseExperiencePercent = 100,
            MoneyAmountDropRates = [100, 100, 100, 100],
            PartyExperienceRenewal = renewal,
            PartyExperienceRates = [100, 100, 100, 100, 100],
            SpecialPartyExperienceRates = [100, 100, 100, 100, 100],
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        MapCollisionTables.Clear();
        Task hostTask = host.RunAsync(cancellation.Token);
        FakeClient? leaderClient = null;
        FakeClient? memberClient = null;
        FakeClient? rereadClient = null;
        GameObjectPartyTable.Clear();
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            leaderClient = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort leaderIndex, ClientSession leaderSession) = await LoginAndSelectAsync(
                host, leaderClient, "party_exp_lead", "PExpLead", fakeJoin, fakeDs, cancellation.Token)
                .ConfigureAwait(false);
            memberClient = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort memberIndex, ClientSession memberSession) = await LoginAndSelectAsync(
                host, memberClient, "party_exp_mem", "PExpMember", fakeJoin, fakeDs, cancellation.Token)
                .ConfigureAwait(false);
            Assert(leaderIndex != memberIndex, "party-experience: two real TCP logins own different live slots");

            byte[] invite =
            [
                0xC1, 0x06, TradePartyProtocol.CgPartyRequest,
                (byte)(memberIndex >> 8), (byte)memberIndex, 0,
            ];
            await leaderClient.SendAsync(invite, cancellation.Token).ConfigureAwait(false);
            byte[] invitePrompt = await ReadPartyExperienceFrameAsync(memberClient.Stream,
                TradePartyProtocol.CgPartyRequest, cancellation.Token).ConfigureAwait(false);
            Assert(invitePrompt.Length == 5
                && BinaryPrimitives.ReadUInt16BigEndian(invitePrompt.AsSpan(3, 2)) == leaderIndex,
                "party-experience: inviter's real wire request reaches the invited live client");
            byte[] accept =
            [
                0xC1, 0x07, TradePartyProtocol.CgPartyRequestResult, 1,
                (byte)(leaderIndex >> 8), (byte)leaderIndex, 0,
            ];
            await memberClient.SendAsync(accept, cancellation.Token).ConfigureAwait(false);

            GameObject leader = host.ResolveUserObject(leaderSession)
                ?? throw new InvalidOperationException("party-experience: leader GameObject is missing");
            GameObject member = host.ResolveUserObject(memberSession)
                ?? throw new InvalidOperationException("party-experience: member GameObject is missing");
            int partyNumber = await WaitForPartyNumberAsync(leader, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => ReadPartyNumber(member) == partyNumber
                    && GameObjectPartyTable.GetMembers(partyNumber).SequenceEqual([leaderIndex, memberIndex]),
                cancellation.Token).ConfigureAwait(false);
            _ = await ReadPartyExperienceFrameAsync(leaderClient.Stream, TradePartyProtocol.ReplyPartyList,
                cancellation.Token).ConfigureAwait(false);
            _ = await ReadPartyExperienceFrameAsync(memberClient.Stream, TradePartyProtocol.ReplyPartyList,
                cancellation.Token).ConfigureAwait(false);

            // Both members are co-located on a deliberately flat, non-safe test map.
            // The invited member never sends an attack packet in this test.
            int expectedGain = renewal ? 9 : 10;
            foreach ((ClientSession session, GameObject entity) in new[]
                { (leaderSession, leader), (memberSession, member) })
            {
                CharacterAttributes attrs = session.Attributes!;
                attrs.MapNumber = 0;
                attrs.PositionX = playerX;
                attrs.PositionY = playerY;
                attrs.Level = 1;
                attrs.Experience = MonsterRewards.Threshold(1) - expectedGain;
                attrs.LevelUpPoints = 0;
                Array.Fill(attrs.Base, 100);
                session.MapNumber = 0;
                Assert(entity.TrySet("Map", (ushort)0) && entity.TrySet("X", (short)playerX)
                    && entity.TrySet("Y", (short)playerY) && entity.TrySet("Level", (ushort)1)
                    && entity.TrySet("AccountLevel", 0) && entity.TrySet("Life", 100f)
                    && entity.TrySet("MaxLife", 100f),
                    "party-experience: both live objects share the controlled map, level, account-rate index, and positive combat life");
                Assert(GameServerHost.IsAliveForMonsterCombat(entity),
                    "party-experience: seeded character life passes the production combat-alive gate");
            }

            Assert(leader.TrySet("AttackSuccessRate", 100_000)
                && leader.TrySet("PhysiDamageMin", 500) && leader.TrySet("PhysiDamageMax", 500),
                "party-experience: attacker has fixed damage and a hit rate above the zero-avoid test monster");
            Assert(host.ActiveMonsterWorldObjects == 1,
                "party-experience: the configured ordinary monster has spawned through the production world");
            (int monsterIndex, int generation) = await WaitForVisiblePartyExperienceMonsterAsync(
                host, leaderIndex, memberIndex, cancellation.Token).ConfigureAwait(false);
            Assert(ViewportTables.TryGetMineGeneration(memberIndex, monsterIndex, out int memberGeneration)
                && memberGeneration == generation,
                "party-experience: both players see the same spawned monster generation before combat");

            var ground = host.GroundFor(0);
            int GoldCount() => Enumerable.Range(0, MapGroundItems.SlotCount).Count(slot =>
                ground.Meta(slot).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(slot).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            int goldBefore = GoldCount();
            Task<byte[]> leaderXpTask = ReadPartyExperienceAwardAsync(leaderClient.Stream, cancellation.Token);
            Task<byte[]> memberXpTask = ReadPartyExperienceAwardAsync(memberClient.Stream, cancellation.Token);
            byte[] normalAttack =
            [0xC1, 0x07, MonsterProtocol.AttackCode, (byte)(monsterIndex >> 8), (byte)monsterIndex, 0, 0];
            await leaderClient.SendAsync(normalAttack, cancellation.Token).ConfigureAwait(false);
            byte[][] awards = await Task.WhenAll(leaderXpTask, memberXpTask).ConfigureAwait(false);

            // Independent hand vectors: legacy Level=1 gives v38=8 and v109=10;
            // account rate 1, two equal-level members, and party rate 100 produce
            // 1*10*(100*2)*(1/2)/100=10 XP apiece. Renewal's configured formula
            // gives Formula0=15; Formula4=15*1.3*(1/2)=9.75, truncated to 9.
            // Neither vector calls the production party calculator for its expected value.
            AssertPartyExperienceAward(awards[0], monsterIndex, expectedGain,
                $"party-experience: leader's ordinary attack awards hand-calculated {expectedGain} XP ({(renewal ? "renewal" : "legacy")})");
            AssertPartyExperienceAward(awards[1], monsterIndex, expectedGain,
                $"party-experience: non-attacking member receives {expectedGain} XP ({(renewal ? "renewal" : "legacy")})");
            Assert(leaderSession.Attributes!.Experience == MonsterRewards.Threshold(1)
                    && memberSession.Attributes!.Experience == MonsterRewards.Threshold(1)
                    && leaderSession.Attributes.Level == 2 && memberSession.Attributes.Level == 2,
                "party-experience: both level-1 members cross the independently selected level threshold");
            Assert(leaderSession.Attributes!.LevelUpPoints == 5 && memberSession.Attributes!.LevelUpPoints == 5,
                "party-experience: both level-up paths add the configured class-1 five points once");
            // 帧序依赖（2026-10-30 定案）：原生结算就是「死亡广播 → 经验帧 → 任务/掉落 → 金币袋」，
            // 金币袋落在经验帧**之后**（本仓同序，`GameServerHost.MonsterRewards.cs:61` 先 commit 经验、
            // :102+ 才走掉落）。台架以「读到 0x9C 帧」为同步点 ⇒ 必须给结算线程留有限等待，
            // 否则判的是帧到达时刻的地面快照，不是掉落链有没有产出。控制实验：把本轮新加的
            // CExperienceTable 倍率段整段摘掉，本判据仍以「实得 0」三连红 ⇒ 与倍率刀无关。
            int goldDeadline = 0;
            while (GoldCount() < goldBefore + 1 && goldDeadline++ < 300)
            {
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            }

            Assert(GoldCount() == goldBefore + 1,
                "party-experience: the production death path independently places one public gold bag" +
                $"（等待 {(goldDeadline * 10)} ms 后实得 {GoldCount()}，金袋起点 {goldBefore}，期望 {goldBefore + 1}）");
            int goldSlot = Enumerable.Range(0, MapGroundItems.SlotCount).Single(slot =>
                ground.Meta(slot).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(slot).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            Assert(ground.Record(goldSlot).GetSingle(136) == expectedGain,
                $"party-experience: the independently settled gold bag amount is {expectedGain}");

            var contributionPlayer = new MonsterPlayer(leaderIndex, leaderSession, 0, monsterX, monsterY,
                leaderSession.Attributes.Class, true, PveStats.Capture(leader));
            var replay = new MonsterKilled(monsterIndex, generation, 0, monsterX, monsterY,
                monsterClass, new MonsterDefinition(monsterClass, 1, 1, 0, 60,
                    new Dictionary<string, int> { ["MoneyRate"] = 1 }, Name: "PartyProbe"),
                [new MonsterContribution(contributionPlayer, 1, Environment.TickCount64)]);
            host.SettleMonsterDeath(replay);
            byte[]?[] replayProbes = await Task.WhenAll(
                ProbePartyExperienceAwardAsync(leaderClient.Stream, TimeSpan.FromMilliseconds(350), cancellation.Token),
                ProbePartyExperienceAwardAsync(memberClient.Stream, TimeSpan.FromMilliseconds(350), cancellation.Token))
                .ConfigureAwait(false);
            Assert(replayProbes.All(frame => frame is null)
                && leaderSession.Attributes!.Experience == MonsterRewards.Threshold(1)
                && memberSession.Attributes!.Experience == MonsterRewards.Threshold(1)
                && leaderSession.Attributes!.LevelUpPoints == 5 && memberSession.Attributes!.LevelUpPoints == 5
                && GoldCount() == goldBefore + 1,
                "party-experience: replaying the settled monster generation cannot duplicate XP, level points, frames, or gold");

            // Save is triggered by the real disconnect callback. This fixture writes
            // the captured 0x30 level fields into a readback select image so a new TCP
            // login/select proves those values survive a separate session.
            await leaderClient.DisposeAsync().ConfigureAwait(false);
            leaderClient = null;
            await WaitUntilAsync(() => leaderSession.State == SessionState.Empty, cancellation.Token)
                .ConfigureAwait(false);
            // ★ 2026-10-30 夹具订正：击杀链上现在还会发 DS 任务计数查询（`SubmitQuestKillCountSave`），
            //   裸读会把它当成断线存档读回来（帧长远不足 9092 ⇒ 三条字段判据全歪）。
            //   存档 = DS head 0x30（`GameServerHost.SaveOutbox.cs:153` 同款指认）⇒ 按 head 定向取，
            //   无关帧由夹具 deferred 留给后续读者。
            byte[]? saveFrame = await fakeDs.TryReadDevsRequestWithinAsync(0x30, null,
                TimeSpan.FromSeconds(10), cancellation.Token).ConfigureAwait(false);
            byte[] save = saveFrame ?? Array.Empty<byte>();
            Assert(save.Length == CharacterSaveSnapshot.SaveRequestSize
                && BinaryPrimitives.ReadUInt16LittleEndian(save.AsSpan(34, 2)) == 2
                && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(40, 4)) == 5
                && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(44, 4)) == MonsterRewards.Threshold(1),
                "party-experience: disconnect 0x30 stores the awarded level, points, and XP"
                + (save.Length == CharacterSaveSnapshot.SaveRequestSize
                    ? $"（len={save.Length} level={BinaryPrimitives.ReadUInt16LittleEndian(save.AsSpan(34, 2))}"
                      + $" points={BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(40, 4))}"
                      + $" xp={BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(44, 4))}"
                      + $" 期望 level=2 points=5 xp={MonsterRewards.Threshold(1)}）"
                    : $"（没取到 9092B 存档帧，实得 len={save.Length}"
                      + (save.Length > 8 ? $" head=0x{save[8]:X2} sub=0x{save[6]:X2}" : string.Empty) + "）"));

            rereadClient = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            await rereadClient.SendWireAsync(BuildClientLogin("party_exp_lead", "pw"), cancellation.Token)
                .ConfigureAwait(false);
            byte[] joinFrame = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort rereadIndex = BinaryPrimitives.ReadUInt16LittleEndian(joinFrame.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(rereadIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token,
                "party_exp_lead").ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(rereadClient.Stream,
                JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess,
                "party-experience: a new TCP login is accepted before the readback selection");
            byte[] select = new byte[12];
            select[0] = 0xC1; select[1] = 0x0C; select[2] = 0xF3; select[3] = CharacterOpsProtocol.CgSubInfo;
            GameProtocol.WriteFixedString(select.AsSpan(4, 8), "PExpLead");
            await rereadClient.SendAsync(select, cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token, false, 0x04, 0x00)
                .ConfigureAwait(false);
            byte[] readback = BuildPartyExperienceReadbackReply(selectRequest, save, "PExpLead");
            await fakeDs.SendRawReplyAsync(readback, cancellation.Token).ConfigureAwait(false);
            byte[] selected = await ReadPartyExperienceFrameByPredicateAsync(rereadClient.Stream,
                frame => frame[0] == 0xC3 && frame.Length == CharacterOpsProtocol.CgSelectReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(selected.Length == CharacterOpsProtocol.CgSelectReplyLength,
                "party-experience: readback DS image completes a new character-select response");
            // ★ F-4：OnCharacterEntry 现在真的派发 ⇒ Welcome.lua 的 3 条 0x0D 公告进入下行流。
            await DrainCharacterEntryNoticesAsync(rereadClient.Stream, cancellation.Token).ConfigureAwait(false);
            ClientSession rereadSession = GetLiveClientSession(host, rereadIndex);
            Assert(rereadSession.Attributes is { Level: 2, Experience: var restoredExperience, LevelUpPoints: 5 }
                && restoredExperience == MonsterRewards.Threshold(1),
                "party-experience: a new selection restores the awarded level, XP, and upgrade points");

            Console.WriteLine($"INTEGRATION party-experience ({(renewal ? "renewal" : "legacy")}) PASSED: real party invite/accept, ordinary attack/death, hand-calculated XP for both members, gold, replay, and save/relogin");
        }
        finally
        {
            if (leaderClient is not null) { await leaderClient.DisposeAsync().ConfigureAwait(false); }
            if (memberClient is not null) { await memberClient.DisposeAsync().ConfigureAwait(false); }
            if (rereadClient is not null) { await rereadClient.DisposeAsync().ConfigureAwait(false); }
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
            GameObjectPartyTable.Clear();
            MapCollisionTables.Clear();
        }
    }

    private static async Task<(int Index, int Generation)> WaitForVisiblePartyExperienceMonsterAsync(
        GameServerHost host, int leaderIndex, int memberIndex, CancellationToken cancellationToken)
    {
        int foundIndex = -1, foundGeneration = 0;
        await WaitUntilAsync(() =>
        {
            // The shared viewport also contains player objects, and their
            // generations are not a reliable discriminator. Select the live
            // monster from the host's authoritative world, then require both
            // clients to have that exact generation in their viewport.
            foreach (MonsterView view in host.CaptureMonsterViewsForTest())
            {
                if (view.Live && view.Map == 0
                    && ViewportTables.TryGetMineGeneration(leaderIndex, view.Index, out int leaderGeneration)
                    && ViewportTables.TryGetMineGeneration(memberIndex, view.Index, out int memberGeneration)
                    && leaderGeneration == view.Generation && memberGeneration == view.Generation)
                {
                    foundIndex = view.Index;
                    foundGeneration = view.Generation;
                    return true;
                }
            }
            return false;
        }, cancellationToken).ConfigureAwait(false);
        return (foundIndex, foundGeneration);
    }

    private static async Task<byte[]> ReadPartyExperienceFrameAsync(
        NetworkStream stream, byte head, CancellationToken cancellationToken)
    {
        while (true)
        {
            byte[] frame = await ReadAnyPartyExperienceFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (frame[0] == 0xC1 && frame.Length >= 3 && frame[2] == head) { return frame; }
        }
    }

    private static async Task<byte[]> ReadPartyExperienceAwardAsync(
        NetworkStream stream, CancellationToken cancellationToken)
    {
        while (true)
        {
            byte[] frame = await ReadAnyPartyExperienceFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (frame[0] == 0xC3 && frame.Length >= 13 && frame[2] == 0x9C) { return frame; }
        }
    }

    private static async Task<byte[]?> ProbePartyExperienceAwardAsync(
        NetworkStream stream, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try { return await ReadPartyExperienceAwardAsync(stream, linked.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
    }

    private static async Task<byte[]> ReadAnyPartyExperienceFrameAsync(
        NetworkStream stream, CancellationToken cancellationToken)
    {
        byte marker = (await ReadExactAsync(stream, 1, cancellationToken).ConfigureAwait(false))[0];
        if (marker is 0xC1 or 0xC3)
        {
            int length = (await ReadExactAsync(stream, 1, cancellationToken).ConfigureAwait(false))[0];
            if (length < 2) { throw new IOException($"invalid short client frame 0x{marker:X2}/{length}"); }
            byte[] frame = new byte[length];
            frame[0] = marker; frame[1] = (byte)length;
            (await ReadExactAsync(stream, length - 2, cancellationToken).ConfigureAwait(false)).CopyTo(frame, 2);
            return frame;
        }
        if (marker is 0xC2 or 0xC4)
        {
            byte[] header = await ReadExactAsync(stream, 2, cancellationToken).ConfigureAwait(false);
            int length = BinaryPrimitives.ReadUInt16BigEndian(header);
            if (length < 3) { throw new IOException($"invalid short client frame 0x{marker:X2}/{length}"); }
            byte[] frame = new byte[length];
            frame[0] = marker; header.CopyTo(frame, 1);
            (await ReadExactAsync(stream, length - 3, cancellationToken).ConfigureAwait(false)).CopyTo(frame, 3);
            return frame;
        }
        throw new IOException($"unexpected client frame marker 0x{marker:X2}");
    }

    private static async Task<byte[]> ReadPartyExperienceFrameByPredicateAsync(
        NetworkStream stream, Func<byte[], bool> predicate, CancellationToken cancellationToken)
    {
        while (true)
        {
            byte[] frame = await ReadAnyPartyExperienceFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (predicate(frame)) { return frame; }
        }
    }

    private static byte[] BuildPartyExperienceReadbackReply(byte[] selectRequest, byte[] save, string name)
    {
        var reply = new byte[CharacterSaveSnapshot.SelectReplySize];
        reply[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
        reply[5] = GameProtocol.DevsConstant;
        reply[6] = CharacterOpsProtocol.DgSub;
        reply[8] = CharacterOpsProtocol.DgHeadSelect;
        selectRequest.AsSpan(CharacterListProtocol.DgOffsetSession, 2)
            .CopyTo(reply.AsSpan(CharacterListProtocol.DgOffsetSession, 2));
        selectRequest.AsSpan(CharacterListProtocol.DgOffsetAccount, 11)
            .CopyTo(reply.AsSpan(CharacterListProtocol.DgOffsetAccount, 11));
        selectRequest.AsSpan(CharacterListProtocol.DgOffsetHandle, 8)
            .CopyTo(reply.AsSpan(CharacterListProtocol.DgOffsetHandle, 8));
        GameProtocol.WriteFixedString(reply.AsSpan(32, 11), name);
        reply[43] = 1;
        reply[44] = save[36];
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(46, 2),
            BinaryPrimitives.ReadUInt16LittleEndian(save.AsSpan(34, 2)));
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(52, 4),
            BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(40, 4)));
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(56, 4),
            BinaryPrimitives.ReadUInt32LittleEndian(save.AsSpan(44, 4)));
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(60, 4),
            BinaryPrimitives.ReadUInt32LittleEndian(save.AsSpan(48, 4)));
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6338, 2),
            BinaryPrimitives.ReadUInt16LittleEndian(save.AsSpan(6326, 2)));
        reply[6340] = save[6328];
        reply[6341] = save[6329];
        reply[6342] = save[6330];
        reply[6356] = 4;
        BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(9140, 8), 1);
        for (int slot = 0; slot < InventoryLedger.SlotCount; slot++)
        {
            int offset = InventoryLedger.ReplyItemsOffset + slot * InventoryLedger.ReplyItemStride;
            reply[offset] = 0xFF;
            reply[offset + 7] = 0x80;
            reply[offset + 9] = 0xF0;
        }
        return reply;
    }

    private static void AssertPartyExperienceAward(byte[] frame, int monster, long amount, string message)
        => Assert(frame.Length == 20 && frame[0] == 0xC3 && frame[1] == 20 && frame[2] == 0x9C
            && BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(3, 2)) == monster
            && BinaryPrimitives.ReadInt64BigEndian(frame.AsSpan(5, 8)) == amount, message);
}
