using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace MuServer.GameServer;

/// <summary>
/// Real TCP save-path integration fixture. The GS connects only to loopback stand-ins;
/// this test never opens a database or starts an original server process.
/// </summary>
internal static class CharacterSaveIntegrationTest
{
    private const int PersistentItemSlot = 20;

    public static async Task RunAsync(string? artifactDirectory = null)
    {
        await RunTcpSaveLifecycleAsync(artifactDirectory).ConfigureAwait(false);
        await RunDataServerOfflineTest().ConfigureAwait(false);
    }

    private static async Task RunTcpSaveLifecycleAsync(string? artifactDirectory)
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.CharacterSave", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        using var fakeDs = new FakeDataServer();
        using var fakeJs = new FakeJoinServer();
        using var fakeEx = new FakeUpstream();
        Task dsTask = fakeDs.RunAsync();
        Task jsTask = fakeJs.RunAsync();
        Task exTask = fakeEx.RunAsync();

        int gamePort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "CharacterSaveIntegration",
            ServerCode = 20,
            ServerPort = gamePort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.Port,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJs.Port,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = fakeEx.Port,
            ConnectServerPort = 0,
            CloseGameServerSaveData = true,
            // Keep the production account multiplier at 10 and the normal PVE rate at 100%.
            PveBaseExperiencePercent = 100,
            AddExperienceRates = [10, 10, 10, 10],
            MoneyAmountDropRates = [0, 0, 0, 0],
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 100,
            UseTransportCipher = false,
            CharacterSaveIntervalMs = 2500,
            CharacterSaveRetryIntervalMs = 100,
            PendingSaveDirectory = Path.Combine(logDirectory, "outbox"),
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(250, cancellation.Token).ConfigureAwait(false);

        // A logged-in session with no selected character must never produce 0x30 on close.
        await using (FakeClient unselected = await ConnectClientAsync(gamePort, cancellation.Token).ConfigureAwait(false))
        {
            await AuthenticateAsync(unselected, fakeJs, cancellation.Token).ConfigureAwait(false);
            await unselected.DisposeAsync().ConfigureAwait(false);
        }

        byte[]? unexpected = await fakeDs.TryReadSaveAsync(TimeSpan.FromMilliseconds(250), cancellation.Token)
            .ConfigureAwait(false);
        Assert(unexpected is null, "login-only disconnect must not emit a character-save 0x30 frame");

        // Select a real character through CG -> JS/DS and retain several nonzero opaque regions.
        await using (FakeClient client = await ConnectClientAsync(gamePort, cancellation.Token).ConfigureAwait(false))
        {
            ushort sessionId = await AuthenticateAsync(client, fakeJs, cancellation.Token).ConfigureAwait(false);
            byte[] selectFrame = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            await client.SendAsync(selectFrame, cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest = await fakeDs.ReadRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(selectRequest.Length == CharacterOpsProtocol.DgSelectRequestLength,
                "the real client selection must reach fake DS as a 48-byte DEVS select request");
            byte[] selectedImage = BuildSelectReply(selectRequest, "Hero", includePersistentItem: true,
                seedPartyReward: true);
            fakeDs.SeedRuudBalance("Hero", 500);
            fakeDs.ApplyRuudBalance(selectedImage, "Hero");
            await fakeDs.SendAsync(selectedImage, cancellation.Token).ConfigureAwait(false);
            byte[] selectReply = await ReadC3FrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(selectReply.Length == CharacterOpsProtocol.CgSelectReplyLength && selectReply[2] == 0xA0,
                "fake DS select reply must complete the real client-facing selection round trip");
            // ★ F-4：OnCharacterEntry 现在真的派发 ⇒ Welcome.lua 的 3 条 0x0D 公告排进下行流。
            await DrainEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            ClientSession session = await WaitForSelectedSessionAsync(host, sessionId, cancellation.Token)
                .ConfigureAwait(false);
            Assert(session.SaveSnapshot is not null, "successful select must retain the complete DS image for future saves");
            byte[] baselineRequest = session.SaveSnapshot!.BuildRequest(session);
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(baselineRequest.AsSpan(6394, 2)) == 11
                && BinaryPrimitives.ReadUInt16LittleEndian(baselineRequest.AsSpan(6396, 2)) == 5,
                "initial save preserves both loaded fruit counters");

            // Create a one-member effective roster only for this persistence fixture. This
            // exercises the production party-number eligibility/fallback and reward-to-save
            // chain, while the actual login/select/save/relogin transport remains TCP. This
            // one-member roster intentionally uses the legacy fallback and does not assert
            // two-player party division; invite/combat is covered separately.
            GameObject entity = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("selected Hero must have a live GameObject wrapper");

            // ★ 2026-11-04 选角装载器尾段两条落码的**直接读回**断言（一手 sub_140405210）：
            //   ① CtlCode(4) → obj 516/520/524 —— CtlCode=4 时派生 (Authority 1, Code 0, Penalty 0)，
            //      影子缓冲默认全 0 ⇒ Authority==1 只能来自「真的写了」，不是恰好等于默认值。
            //   ② DS [6408]/[6410] → obj 192/194 —— 此前全仓零写者 ⇒ 升级帧 +16/+20 恒 0。
            Assert(GameObjectStorage.TryGetU32(entity, 516, out uint liveAuthority) && liveAuthority == 1
                    && GameObjectStorage.TryGetU32(entity, 520, out uint liveAuthorityCode) && liveAuthorityCode == 0
                    && GameObjectStorage.TryGetU32(entity, 524, out uint livePenalty) && livePenalty == 0,
                "select loader must project CtlCode into obj 516/520/524 (Authority=1 proves the write ran; unwritten shadow would read 0)");
            Assert(GameObjectStorage.TryGetU16(entity, 192, out ushort fruitAdd) && fruitAdd == 11
                    && GameObjectStorage.TryGetU16(entity, 194, out ushort fruitSub) && fruitSub == 5,
                "select loader must seed obj 192/194 from DS [6408]/[6410] — otherwise the level-up frame's fruit slots stay 0 forever");
            byte[] liveLevelUp = MonsterRewards.BuildLevelUp(entity);
            Assert(liveLevelUp[16] == 11 && liveLevelUp[17] == 0
                    && liveLevelUp[20] == 5 && liveLevelUp[21] == 0,
                "升级帧 +16/+20 必须读到刚装载的果实点（端到端：DS 回包 → obj → 出站帧）");
            // ★ 2026-11-04 R206 同一装载器再往后的**四格**（一手 sub_140405210 行 2793/2794 坐骑两字节
            //   ← DS[9136]/[9137]，行 2815/2816 两个常量 MaxRegenTime=4000 / MoveSpeed=400）。
            //   判据不是「值好看」而是「消费者在等」：保存链早已回搬 DS[9136]/[9137]（本文件 136/137 行），
            //   实体却从未拿到 ⇒ 外观帧记录 [64] 的坐骑位恒 0、复活门恒 1000ms、走路步进恒回落 250ms。
            //   夹具把这两字节写成 0xB8 / 0xC9（0xC9 的 bit0=1 ⇒ Kind.Bool 存 1）。
            Assert(GameObjectStorage.TryGetU8(entity, 5504, out byte mountType) && mountType == 0xB8
                    && GameObjectStorage.TryGetU8(entity, 5505, out byte mountStatus) && mountStatus == 1,
                "select loader must seed obj 5504/5505 from DS [9136]/[9137] — the save path already round-trips these two bytes, the entity never received them");
            var appearRecord = new byte[ViewportTables.PlayerAppearRecordBase];
            ViewportTables.WritePlayerAppearRecord(appearRecord, entity);
            Assert(appearRecord[64] == 0xB8,
                $"外观记录 [64] = (5504 & 0x3F)|(5505 << 7)|(4660 & 1) = 0x38|0x80 = 0xB8（未装载 ⇒ 恒 0；实得 0x{appearRecord[64]:X2}）");
            Assert(GameObjectStorage.TryGetU32(entity, 572, out uint maxRegen) && maxRegen == 4000
                    && GameObjectStorage.TryGetI16(entity, 978, out short moveSpeed) && moveSpeed == 400,
                "select loader must apply its two load-time constants (MaxRegenTime 4000 / MoveSpeed 400) — the respawn gate reads +572 and the walk cadence reads +978");
            // ★ 2026-11-05 G-49：同一装载器的行 2809..2811 —— obj+332/336 ← DefaultClassInfo[12*Class] 的
            //   第 10/11 个 dword（F32 位模式原样搬）。夹具 reply[44]=0x10 ⇒ Class=1（Dark Knight），
            //   部署件该行 = 3.0 / 1.0；**邻列 8/9 = 2.0 / 0.5** ⇒ 把 [10] 写成 [9] 会立刻翻红（变异已复验）。
            _ = GameObjectStorage.TryGetF32(entity, 332, out float vitToLife);
            _ = GameObjectStorage.TryGetF32(entity, 336, out float eneToMana);
            Assert(vitToLife == 3f && eneToMana == 1f,
                $"select loader must seed obj 332/336 = DefaultClassInfo 第10/11列（Class=1 ⇒ 3.0/1.0；邻列是 2.0/0.5）—— 实得 {vitToLife}/{eneToMana}");
            // ★ 2026-11-04 R208：任务资格门（`GameServerHost.cs:2879` TryResolveQuestRecord）读的是实体上的
            //   MasterLevel(+1924 ← DS[48] u16) 与 Reset(+2320 ← DS[7428] i32)，此前**全仓零写者** ⇒
            //   任何角色一进游戏都被按「0 转 / 0 大师」裁决。夹具给 12 与 3（都是非零 ⇒ 断言真承重）。
            // ★ 两支**分开断言**，因为变异复验证明它们承重程度不同：删掉两条 TrySet 后
            //   Reset 立刻掉回 0，而 MasterLevel 仍是 12 ⇒ 该场景里别处（MasterSkillTree/RewardPlan）
            //   已在写 obj+1924 ⇒ 本刀的 MasterLevel 支是「装载期就该有」的补全，Reset 支才是真缺口。
            _ = GameObjectStorage.TryGetI32(entity, 2320, out int loadedReset);
            Assert(loadedReset == 3,
                $"select loader must seed obj 2320 = Reset（任务资格门 `GameServerHost.cs:2879` 读实体这一格，此前全仓零写者）—— 实得 {loadedReset}（夹具 3）");
            _ = GameObjectStorage.TryGetI32(entity, 1924, out int loadedMasterLevel);
            Assert(loadedMasterLevel == 12,
                $"select loader must seed obj 1924 = MasterLevel ← DS[48]（一手行 472）—— 实得 {loadedMasterLevel}（夹具 12）");
            // ★ 2026-11-04 R209「带伤上线」支的**负向**断言：夹具把 DS[84..115] 写成 500..507（Life≠0），
            //   ⇒ 原生那段 `if (obj+252 == 0.0)` 不成立 ⇒ State 必须停在 1、DieRegen 必须停在 0。
            //   这条的价值在「不误伤」：判据一旦写反，健康角色一上线就被冻住不能行动
            //   （`ClientListener.cs:1103` 的 DieRegen==0 门），而那会是比原缺陷更糟的回归。
            _ = GameObjectStorage.TryGetU32(entity, 540, out uint arrivedState);
            _ = GameObjectStorage.TryGetU8(entity, 562, out byte arrivedDieRegen);
            Assert(arrivedState == 1 && arrivedDieRegen == 0,
                $"healthy character (DS[84]=500) must NOT enter the native dying state at load —— 实得 State={arrivedState} DieRegen={arrivedDieRegen}");
            Assert(session.Attributes!.Level == 10 && session.Attributes.Experience == 17_550
                   && session.Attributes.LevelUpPoints == 100,
                "the reward fixture starts from its explicit level-10, 17,550-XP, 100-point DS vector");
            Assert(GameObjectPartyTable.TryCreate(session.Id, out int rewardParty),
                "the reward fixture must allocate a test-injected one-member roster");
            session.PartyNumber = rewardParty;
            Assert(entity.TrySet("PartyNumber", rewardParty) && entity.TrySet("AccountLevel", 0),
                "the live GameObject must share the injected party number and explicit account-rate index 0");
            // Missing m_MonsterExpLevel reads as zero: the restored legacy level-10 pool is
            // 145, so account rate 10 at PVE percent 100 yields 1,450 XP.
            var monsterDefinition = new MonsterDefinition(65534, 10, 100, 0, 10,
                new Dictionary<string, int> { ["MoneyRate"] = 0 },
                Name: "RewardSaveProbe");
            var contributor = new MonsterPlayer(session.Id, session, session.Attributes.MapNumber,
                session.Attributes.PositionX, session.Attributes.PositionY, session.Attributes.Class,
                Alive: true, Stats: PveStats.Capture(entity));
            var death = new MonsterKilled(19998, 1, session.Attributes.MapNumber,
                session.Attributes.PositionX, session.Attributes.PositionY, monsterDefinition.Class,
                monsterDefinition, [new MonsterContribution(contributor, 100, Environment.TickCount64)]);
            host.SettleMonsterDeath(death);
            Assert(session.Attributes.Level == 11 && session.Attributes.Experience == 19_000
                   && session.Attributes.LevelUpPoints == 105,
                "production SettleMonsterDeath must grant 1,450 XP (145 * rate 10), cross level-10 threshold 19,000, and add 5 points");
            byte[] rewardFrames = await ReadExactAsync(client.Stream, 52 + 20, cancellation.Token)
                .ConfigureAwait(false);
            Assert(rewardFrames[0] == 0xC1 && rewardFrames[1] == 52
                   && rewardFrames[2] == 0xA0 && rewardFrames[3] == 6
                   && rewardFrames[52] == 0xC3 && rewardFrames[53] == 20
                   && rewardFrames[54] == 0x9C
                   && BinaryPrimitives.ReadInt64BigEndian(rewardFrames.AsSpan(57, 8)) == 1450,
                "the production level-up and experience frames must deliver the expected level and 1,450 XP before later client replies");
            Assert(GameObjectPartyTable.TryRemoveMember(rewardParty, session.Id),
                "the one-member reward roster must be removed after the reward is settled");
            session.PartyNumber = -1;
            Assert(entity.TrySet("PartyNumber", -1), "the save/relogin phase must not retain test party injection");

            // Exercise the real client handlers so the snapshot sees modeled state written through
            // the game TCP path: F3/06 raises Strength. Position changes use the live model.
            await client.SendAsync([0xC1, 0x05, 0xF3, AddPointProtocol.SubAddPoint, CharacterAttributes.StatStrength],
                cancellation.Token).ConfigureAwait(false);
            byte[] addPointReply = await ReadExactAsync(client.Stream,
                CharacterRecalc.RecalcNotifyLength + AddPointProtocol.ReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(addPointReply[2] == 0x55 && addPointReply[CharacterRecalc.RecalcNotifyLength + 2] == 0xA0,
                "real F3/06 input must apply a modeled stat change and return recalc plus add-point frames");
            session.Attributes!.PositionX = 11;
            session.Attributes.PositionY = 17;
            session.Attributes.MapNumber = 3;
            session.Attributes.Dir = 5;
            Assert(session.Attributes!.Base[CharacterAttributes.StatStrength] == 101
                   && session.Attributes.PositionX == 11 && session.Attributes.PositionY == 17,
                "CG F3/06 and live session state must update the modeled stat and coordinates");

            ItemSlot liveItem = session.Inventory![PersistentItemSlot];
            AssertItemFields(liveItem,
                level: 1, flag200: 0, flag201: 0, flag202: 0, flag203: 0x20,
                flag226: 0xA5, flag229: 0, flag230: 0, flag254: 0,
                word255: 0x40302010, byte259: 0x50, word272: 0x7060,
                byte274: 0x80, dword276: 0x04030201, word280: 0x0605,
                label: "the fake DS DB25 row must decode into the expected live ItemSlot before mutation");

            // Mutate only fields whose DB25 inverse is supported. The expected
            // record below is calculated from the DB25 bit layout independently
            // of CharacterSaveSnapshot.BuildRequest.
            liveItem.Level = 5;
            liveItem.Flag200 = 1;
            liveItem.Flag201 = 1;
            liveItem.Flag202 = 5;
            liveItem.Flag203 = 0x12;
            liveItem.Flag226 = 0x5A;
            liveItem.Flag229 = 1;
            liveItem.Flag230 = 1;
            liveItem.Flag254 = 0x80;
            liveItem.Word255 = 0xA1B2C3D4;
            liveItem.Byte259 = 0xE5;
            liveItem.Word272 = 0xF607;
            liveItem.Byte274 = 0x18;
            liveItem.Dword276 = 0x293A4B5C;
            liveItem.Word280 = 0x6D7E;

            byte[] initialDb25 = CreatePersistentDb25Record();
            byte[] expectedDb25 = CreateExpectedMutatedDb25Record(initialDb25);

            // Money has no client mutation handler yet; set the modeled session value just as
            // an in-process gameplay system would. Save transport is still observed over real TCP.
            session.Money = 0x12345678;
            session.Attributes.Money = 0x12345678;
            session.Attributes.RuudMoney = 0x12345678;
            Assert(entity.TrySet("FruitAddPoint", (ushort)17) && entity.TrySet("FruitSubPoint", (ushort)9),
                "runtime fruit mutation uses the production object setters");

            byte[] expectedPeriodic = session.SaveSnapshot!.BuildRequest(session);
            byte[] periodic = await ReadPeriodicSaveReflectingMutationAsync(fakeDs, expectedPeriodic,
                cancellation.Token).ConfigureAwait(false);
            byte[] periodicRuud = await fakeDs.ReadRuudSaveAsync(cancellation.Token).ConfigureAwait(false);
            AssertRuudSave(periodicRuud, "Hero", 0x12345678,
                "periodic Ruud persistence must use the native 0xEA SQL update");
            Assert(periodic.SequenceEqual(expectedPeriodic),
                "periodic save must submit the live modeled money/stat/map/position plus the retained opaque image");
            AssertOpaqueBlobsPreserved(selectedImage, periodic);
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(periodic.AsSpan(6394, 2)) == 17
                && BinaryPrimitives.ReadUInt16LittleEndian(periodic.AsSpan(6396, 2)) == 9,
                "periodic TCP save contains runtime fruit values rather than initial 11/5");
            AssertDb25Patch(selectedImage, periodic, initialDb25, expectedDb25);
            Assert(BinaryPrimitives.ReadInt32LittleEndian(periodic.AsSpan(52, 4)) == 101,
                "saved Strength must reflect the modified modeled attribute");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(periodic.AsSpan(48, 4)) == 0x12345678,
                "saved Money must reflect the modified modeled value");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(periodic.AsSpan(34, 2)) == 11
                   && BinaryPrimitives.ReadInt32LittleEndian(periodic.AsSpan(40, 4)) == 104
                   && BinaryPrimitives.ReadInt32LittleEndian(periodic.AsSpan(44, 4)) == 19_000,
                "periodic 0x30 must persist the production reward's level, post-add-point balance, and XP");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(periodic.AsSpan(6326, 2)) == 3
                   && periodic[6328] == 11 && periodic[6329] == 17 && periodic[6330] == 5,
                "saved map/coordinates/direction must reflect the modified modeled state");
            if (artifactDirectory is not null)
            {
                await WriteArtifactsAsync(artifactDirectory, selectedImage, baselineRequest, periodic)
                    .ConfigureAwait(false);
            }

            // Change live state once more and close the actual client socket. SessionClosing must
            // submit the final image synchronously before the session slot is released.
            session.Attributes.PositionX = 12;
            session.Attributes.PositionY = 18;
            byte[] expectedClose = session.SaveSnapshot.BuildRequest(session);
            await client.DisposeAsync().ConfigureAwait(false);
            byte[] closeSave = await fakeDs.ReadSaveAsync(cancellation.Token).ConfigureAwait(false);
            byte[] closeRuud = await fakeDs.ReadRuudSaveAsync(cancellation.Token).ConfigureAwait(false);
            AssertRuudSave(closeRuud, "Hero", 0x12345678,
                "disconnect must submit the live Ruud amount through 0xEA");
            Assert(closeSave.SequenceEqual(expectedClose), "client disconnect must submit the final snapshot before releasing the session");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(closeSave.AsSpan(52, 4)) == 101
                   && closeSave[6328] == 12 && closeSave[6329] == 18,
                "disconnect save must include the last live property and position values");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(closeSave.AsSpan(34, 2)) == 11
                   && BinaryPrimitives.ReadInt32LittleEndian(closeSave.AsSpan(40, 4)) == 104
                   && BinaryPrimitives.ReadInt32LittleEndian(closeSave.AsSpan(44, 4)) == 19_000,
                "disconnect 0x30 must persist the production reward's level, post-add-point balance, and XP");
            AssertOpaqueBlobsPreserved(selectedImage, closeSave);
            AssertDb25Patch(selectedImage, closeSave, initialDb25, expectedDb25);

            // Read the just-submitted save back through a new TCP login/select round trip. The fake
            // DS mirrors the captured 0x30 fields into a new 9152B select reply as a tiny DB model.
            await using (FakeClient rereadClient = await ConnectClientAsync(gamePort, cancellation.Token).ConfigureAwait(false))
            {
                ushort rereadSessionId = await AuthenticateAsync(rereadClient, fakeJs, cancellation.Token).ConfigureAwait(false);
                await rereadClient.SendAsync(selectFrame, cancellation.Token).ConfigureAwait(false);
                byte[] rereadRequest = await fakeDs.ReadRequestAsync(cancellation.Token).ConfigureAwait(false);
                byte[] rereadImage = await fakeDs.BuildReadbackReplyAsync(rereadRequest, closeSave, "Hero", cancellation.Token)
                    .ConfigureAwait(false);
                byte[] rereadCg = await ReadC3FrameAsync(rereadClient.Stream, cancellation.Token).ConfigureAwait(false);
                Assert(rereadCg.Length == CharacterOpsProtocol.CgSelectReplyLength,
                    "relogin after save must complete the client-facing character-select round trip");
                await DrainEntryNoticesAsync(rereadClient.Stream, cancellation.Token).ConfigureAwait(false);
                ClientSession rereadSession = await WaitForSelectedSessionAsync(host, rereadSessionId, cancellation.Token)
                    .ConfigureAwait(false);
                Assert(rereadSession.Attributes!.Base[CharacterAttributes.StatStrength] == 101
                       && rereadSession.Money == 0x12345678
                       && rereadSession.Attributes.PositionX == 12 && rereadSession.Attributes.PositionY == 18,
                    "a new selection must reload saved Strength, Money, and coordinates from the fake DS image");
                Assert(rereadSession.Attributes.RuudMoney == 0x12345678,
                    "relogin must read Ruud from the fake DS 0xEA balance model, independently of 0x30 coin bytes");
                Assert(rereadSession.Attributes.Level == 11
                       && rereadSession.Attributes.Experience == 19_000
                       && rereadSession.Attributes.LevelUpPoints == 104,
                    "a new TCP selection must reload the production reward's saved level, XP, and post-add-point balance from the fake DS");
                byte[] rereadProjection = rereadSession.SaveSnapshot!.BuildRequest(rereadSession);
                Assert(rereadProjection.SequenceEqual(closeSave),
                    "reloaded model plus opaque image must project back to the exact previously submitted save frame");
                AssertOpaqueBlobsPreserved(rereadImage, rereadProjection);
                AssertItemFields(rereadSession.Inventory![PersistentItemSlot],
                    level: 5, flag200: 1, flag201: 1, flag202: 5, flag203: 0x12,
                    flag226: 0x5A, flag229: 1, flag230: 1, flag254: 0x80,
                    word255: 0xA1B2C3D4, byte259: 0xE5, word272: 0xF607,
                    byte274: 0x18, dword276: 0x293A4B5C, word280: 0x6D7E,
                    label: "a new TCP select must decode the patched DB25 fields back into ItemSlot values");
                AssertDb25Patch(rereadImage, rereadProjection, expectedDb25, expectedDb25);
            }
        }

        // ★ 2026-11-04 R217：把 R209「带伤上线」那条**正向**支抬到 socket 级。
        //   原生装载器 `sub_140405210` 行 3046..3051：`if (*(float*)(obj+252) == 0.0) { State(+540)=4;
        //   DieRegen(+562)=1; RegenTime(+568)=GetTickCount(); }`。负向（Life≠0 ⇒ 不得进死亡态）本文件
        //   162 行早就钉着，正向一直只有单元级判据 ⇒ 总账 G-49／§四 登记的「未闭合验收边界」就是它。
        //   ★ 用**第三个真 TCP 会话**、且排在周期存档比对之后 —— 不动前两支角色的向量，免得把
        //   `expectedPeriodic` 那份手工金标拖进新的时序里（本文件 :240 那条已登记为时序面债）。
        await using FakeClient dyingClient = await ConnectClientAsync(gamePort, cancellation.Token).ConfigureAwait(false);
        ushort dyingSessionId = await AuthenticateAsync(dyingClient, fakeJs, cancellation.Token).ConfigureAwait(false);
        byte[] dyingSelect = [0xC1, 0x0C, 0xF3, 0x03, (byte)'D', (byte)'e', (byte)'a', (byte)'d', 0, 0, 0, 0];
        await dyingClient.SendAsync(dyingSelect, cancellation.Token).ConfigureAwait(false);
        byte[] dyingRequest = await fakeDs.ReadRequestAsync(cancellation.Token).ConfigureAwait(false);
        byte[] dyingImage = BuildSelectReply(dyingRequest, "Dead");
        // 夹具默认把 [84..115] 写成 500..507（int），原生那一格是 **f32** ⇒ 必须整四字节清零才等于 `== 0.0`。
        BinaryPrimitives.WriteInt32LittleEndian(dyingImage.AsSpan(84, 4), 0);
        await fakeDs.SendAsync(dyingImage, cancellation.Token).ConfigureAwait(false);
        _ = await ReadC3FrameAsync(dyingClient.Stream, cancellation.Token).ConfigureAwait(false);
        ClientSession dyingSession = await WaitForSelectedSessionAsync(host, dyingSessionId, cancellation.Token)
            .ConfigureAwait(false);
        GameObject dyingEntity = host.ResolveUserObject(dyingSession)
            ?? throw new InvalidOperationException("selected Dead must have a live GameObject wrapper");
        _ = GameObjectStorage.TryGetU32(dyingEntity, 540, out uint arrivesDeadState);
        _ = GameObjectStorage.TryGetU8(dyingEntity, 562, out byte arrivesDeadRegen);
        _ = GameObjectStorage.TryGetU32(dyingEntity, 568, out uint arrivesDeadTime);
        Assert(arrivesDeadState == 4 && arrivesDeadRegen == 1,
            $"Life==0 must land the character in the native dying state at load (State=4 / DieRegen=1) —— 实得 State={arrivesDeadState} DieRegen={arrivesDeadRegen}");
        int regenSkew = unchecked((int)arrivesDeadTime) - Environment.TickCount;
        Assert(regenSkew is > -15_000 and < 15_000,
            $"RegenTime must be stamped at load (native GetTickCount), not left at the loader default —— 实得 {arrivesDeadTime}，与本端 tick 差 {regenSkew}ms");
        // ★ 这条不是「顺手多写一行」：复活支的两个入参在这一支里必须同时到位，否则带伤上线会把人冻死 ——
        //   MaxRegenTime(+572) 由 R206 装载、RegenTime 由本支写 ⇒ 环闭合的判据在此。
        _ = GameObjectStorage.TryGetU32(dyingEntity, 572, out uint dyingMaxRegen);
        Assert(dyingMaxRegen == 4000,
            $"the dying branch is only safe because MaxRegenTime(+572)=4000 was loaded first —— 实得 {dyingMaxRegen}");

        // Select another character, then stop the host while the client is still connected.
        // The final DS frame count must increase during RunAsync's stop/dispose path.
        await using FakeClient shutdownClient = await ConnectClientAsync(gamePort, cancellation.Token).ConfigureAwait(false);
        ushort shutdownSessionId = await AuthenticateAsync(shutdownClient, fakeJs, cancellation.Token).ConfigureAwait(false);
        byte[] shutdownSelect = [0xC1, 0x0C, 0xF3, 0x03, (byte)'M', (byte)'a', (byte)'g', (byte)'e', 0, 0, 0, 0];
        await shutdownClient.SendAsync(shutdownSelect, cancellation.Token).ConfigureAwait(false);
        byte[] shutdownRequest = await fakeDs.ReadRequestAsync(cancellation.Token).ConfigureAwait(false);
        byte[] shutdownImage = BuildSelectReply(shutdownRequest, "Mage");
        await fakeDs.SendAsync(shutdownImage, cancellation.Token).ConfigureAwait(false);
        _ = await ReadC3FrameAsync(shutdownClient.Stream, cancellation.Token).ConfigureAwait(false);
        ClientSession shutdownSession = await WaitForSelectedSessionAsync(host, shutdownSessionId, cancellation.Token)
            .ConfigureAwait(false);
        shutdownSession.Attributes!.PositionX = 21;
        shutdownSession.Attributes.PositionY = 22;
        byte[] expectedShutdown = shutdownSession.SaveSnapshot!.BuildRequest(shutdownSession);

        int savesBeforeShutdown = fakeDs.SaveCount;
        await cancellation.CancelAsync().ConfigureAwait(false);
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        using (var drainDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            while (!fakeDs.SavedFrames.Any(frame => frame.SequenceEqual(expectedShutdown)))
                await Task.Delay(10, drainDeadline.Token).ConfigureAwait(false);
        }
        Assert(fakeDs.SaveCount > savesBeforeShutdown,
            "host shutdown must submit a final 0x30 snapshot while its selected client is still connected");
        Assert(fakeDs.SavedFrames.Any(frame => frame.SequenceEqual(expectedShutdown)),
            "the shutdown save must contain the selected character's final modeled state and retained image");
        AssertOpaqueBlobsPreserved(shutdownImage, expectedShutdown);

        await StopFixtureAsync(new[] { dsTask, jsTask, exTask }).ConfigureAwait(false);
        Console.WriteLine("INTEGRATION-TEST PASSED: character-save TCP lifecycle — periodic, disconnect, and shutdown 0x30 submissions preserve opaque DS blobs; unselected clients emit no save.");
    }

    /// <summary>
    /// 取「本用例变更之后」的第一份周期存档帧。
    /// <para>★ 2026-10-29 G-37 轮抓出的**用例竞态**（非本轮引入）：<c>CharacterSaveIntervalMs = 2500</c>
    /// 的第一拍可能落在改 Money / 发加点包之前（整套件复跑实测：选角 +29 ms 就发了一次周期存档），
    /// 于是单帧比对拿到的是变更前的旧快照 ⇒ 整套件偶发红、单跑 <c>--save-test</c> 恒绿。
    /// 判据本意是「周期存档反映**发送时刻**的活态」⇒ 跳过变更前的帧，取第一份与期望一致者；
    /// 连续三份都对不上才交回调用点判失败（那才是真回归）。</para>
    /// </summary>
    private static async Task<byte[]> ReadPeriodicSaveReflectingMutationAsync(FakeDataServer fakeDs,
        byte[] expected, CancellationToken cancellationToken)
    {
        byte[] frame = await fakeDs.ReadSaveAsync(cancellationToken).ConfigureAwait(false);
        for (int attempt = 0; attempt < 2 && !frame.SequenceEqual(expected); attempt++)
        {
            frame = await fakeDs.ReadSaveAsync(cancellationToken).ConfigureAwait(false);
        }
        return frame;
    }

    private static async Task RunDataServerOfflineTest()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.CharacterSave", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var config = new GameServerConfig { DataServerPort = 1, ConnectServerPort = 0 };
        var options = new GameOptions
        {
            UseTransportCipher = false, RegisterWithUpstreams = false,
            PendingSaveDirectory = Path.Combine(logDirectory, "outbox"), PendingSaveMemoryLimit = 1,
        };
        using var tcp = new TcpClient();
        await using var host = new GameServerHost(config, options, log);
        using var sessionClient = new TcpClient();
        var session = new ClientSession(1, sessionClient)
        {
            AccountId = "offline",
            CharacterName = "OfflineHero",
            State = SessionState.InGame,
            Type = SessionType.Player,
            Attributes = new CharacterAttributes(),
            Inventory = EmptyInventory(),
            Money = 77,
        };
        byte[] selectedImage = BuildSelectReply(new byte[CharacterOpsProtocol.DgSelectRequestLength], "OfflineHero");
        session.SaveSnapshot = CharacterSaveSnapshot.Capture(selectedImage);
        InventoryLedger.DeriveAllSlots(session.Inventory, ItemTable.Empty);
        session.SaveSnapshot.CaptureInventoryBaseline(session.Inventory);

        bool submitted = host.SaveCharacter(session, "integration-offline");
        Assert(!submitted, "without a connected DataServer, SaveCharacter must not report submission success");
        Assert(host.PendingCharacterSaveCount == 1,
            "without a connected DataServer, the latest snapshot must remain pending for retry");
        Assert(host.PendingRuudSaveCount == 1,
            "without a connected DataServer, the dedicated Ruud update must remain pending for retry");
        session.Attributes.RuudMoney = 700;
        Assert(!host.SaveCharacter(session, "integration-offline-latest"),
            "a second disconnected save remains unsubmitted while replacing the first Ruud update");
        Assert(host.PendingRuudSaveCount == 1,
            "same-key latest Ruud update replaces the older value without growing the bounded memory queue");
        string[] ruudOutboxFiles = Directory.Exists(options.PendingSaveDirectory)
            ? Directory.GetFiles(options.PendingSaveDirectory, "*.json", SearchOption.AllDirectories)
                .Where(path => path.Contains(Path.DirectorySeparatorChar + "ruud" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToArray()
            : Array.Empty<string>();
        Assert(ruudOutboxFiles.Length == 1,
            "the failed Ruud update must be written to its separate durable outbox, not overwrite the 0x30 snapshot");
        using (JsonDocument outbox = JsonDocument.Parse(File.ReadAllBytes(ruudOutboxFiles[0])))
        {
            byte[] frame = outbox.RootElement.GetProperty("Frame").GetBytesFromBase64();
            AssertRuudSave(frame, "OfflineHero", 700, "durable outbox must contain the latest same-key Ruud update");
        }
        Assert(!host.FlushBeforeCharacterSelect("offline", "OfflineHero"),
            "same-process retry keeps selection blocked while DataServer submission remains unavailable");
        Assert(Directory.GetFiles(options.PendingSaveDirectory, "*.expired", SearchOption.AllDirectories).Length == 0,
            "same-process retry must keep its owner lease active rather than quarantine its own pending update");
        await using (var nextProcess = new GameServerHost(config, options, log))
        {
            Assert(!nextProcess.FlushBeforeCharacterSelect("offline", "OfflineHero"),
                "a previous-process Ruud update is quarantined and blocks selection instead of replaying stale absolute balance");
        }
        Assert(File.Exists(ruudOutboxFiles[0] + ".expired") && !File.Exists(ruudOutboxFiles[0]),
            "cross-process Ruud update is preserved as expired evidence for reconciliation");
        Console.WriteLine("INTEGRATION-TEST PASSED: Ruud outbox enforces latest value, bounded memory, same-process retry, and previous-process quarantine.");
    }

    private static async Task<ushort> AuthenticateAsync(FakeClient client, FakeJoinServer fakeJs, CancellationToken token)
    {
        await client.SendWireAsync(BuildClientLogin("test", "pw"), token).ConfigureAwait(false);
        byte[] join = await fakeJs.ReadJoinFrameAsync(token).ConfigureAwait(false);
        ushort session = BinaryPrimitives.ReadUInt16LittleEndian(join.AsSpan(4, 2));
        await fakeJs.SendReplyAsync(session, token).ConfigureAwait(false);
        byte[] reply = await ReadExactAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, token).ConfigureAwait(false);
        Assert(reply.Length == JoinAuthProtocol.ClientReplySizeByte && reply[4] == JoinAuthProtocol.ResultSuccess,
            "fake JS must accept the TCP client login");
        return session;
    }

    private static async Task<ClientSession> WaitForSelectedSessionAsync(GameServerHost host, int sessionId, CancellationToken token)
    {
        for (int i = 0; i < 200; i++)
        {
            ClientSession? session = host.ResolveSessionForSaveTest(sessionId);
            if (session is { State: SessionState.InGame, SaveSnapshot: not null }) return session;
            await Task.Delay(10, token).ConfigureAwait(false);
        }

        throw new TimeoutException($"session {sessionId} did not finish character selection");
    }

    private static byte[] BuildSelectReply(byte[] request, string name, bool includePersistentItem = false,
        bool seedPartyReward = false)
    {
        var reply = new byte[CharacterSaveSnapshot.SelectReplySize];
        reply[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
        reply[5] = GameProtocol.DevsConstant;
        reply[6] = CharacterOpsProtocol.DgSub;
        reply[8] = CharacterOpsProtocol.DgHeadSelect;
        request.AsSpan(10, 2).CopyTo(reply.AsSpan(10, 2));
        request.AsSpan(12, 11).CopyTo(reply.AsSpan(12, 11));
        request.AsSpan(24, 8).CopyTo(reply.AsSpan(24, 8));

        GameProtocol.WriteFixedString(reply.AsSpan(32, 11), name);
        reply[43] = 1;
        reply[44] = 0x10;
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(46, 2), 380);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(48, 2), 12);
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(52, 4), 10);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(56, 4), 123456);
        BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(60, 4), 100000);
        if (seedPartyReward)
        {
            // DS vector: Level 10, XP 17,550 (1,450 below Threshold(10)=19,000), points 100.
            // The legacy award reaches level 11 and leaves cumulative XP at 19,000.
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(46, 2), 10);
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(52, 4), 100);
            BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(56, 4), 17_550);
        }
        for (int i = 0; i < 5; i++) BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(64 + i * 4, 4), 100 + i);
        for (int i = 0; i < 8; i++) BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(84 + i * 4, 4), 500 + i);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6338, 2), 3);
        reply[6340] = 0;
        reply[6341] = 0;
        reply[6342] = 0;
        reply[6356] = 4;
        BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(9140, 8), 1);

        // Deterministic nonzero opaque payloads in every currently mapped blob region.
        FillOpaque(reply, 6091, 246, 0x21);
        FillOpaque(reply, 6344, 12, 0x42);
        FillOpaque(reply, 6357, 50, 0x63);
        FillOpaque(reply, 6408, 4, 0x74);
        FillOpaque(reply, 6412, 1008, 0x85);
        FillOpaque(reply, 7456, 1673, 0x96);
        FillOpaque(reply, 9132, 4, 0xA7);
        // ★ 2026-11-04：果实已用加/减点（原生 obj+192/+194 ← DS [6408]/[6410]，小端 u16）。
        //   ⚠ 必须排在上面那段 FillOpaque **之后** —— `FillOpaque(reply, 6408, 4, 0x74)` 会整块盖掉 6408..6411，
        //   写在前面等于没写（本刀第一次就踩了这个）。取非零值 ⇒ 保存回帧那条
        //   「Fruit retained exactly」从「搬 0」升级成真判据。
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6408, 2), 11);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6410, 2), 5);
        reply[9136] = 0xB8;
        reply[9137] = 0xC9;
        // ★ 2026-11-04 R208：转生次数（原生 obj+2320 ← DS[7428]，i32）。取**非零**值才承重 ——
        //   任务资格门 `GameServerHost.cs:2879` 读的是实体上的 Reset，未装载时读 0 与「装载了但值就是 0」
        //   不可分辨（同 Authority 那一格的教训）。夹具上方 FillOpaque 覆盖 7456 起，本格落在空档里。
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(7428, 4), 3);

        // Empty DB item records use the same sentinel as the production decoder.
        for (int i = 0; i < InventoryLedger.SlotCount; i++)
        {
            int offset = InventoryLedger.ReplyItemsOffset + i * InventoryLedger.ReplyItemStride;
            reply[offset] = 0xFF;
            reply[offset + 7] = 0x80;
            reply[offset + 9] = 0xF0;
        }

        if (includePersistentItem)
        {
            byte[] itemRecord = CreatePersistentDb25Record();
            itemRecord.CopyTo(reply, InventoryLedger.ReplyItemsOffset + PersistentItemSlot * InventoryLedger.ReplyItemStride);
        }

        return reply;
    }

    private static byte[] CreatePersistentDb25Record()
    {
        // Item 0x001A is a registered decoder entry. Keep this as a concrete
        // valid DB25 row with a unique serial and a fully populated option tail.
        return
        [
            0x1A, 0x08, 37, 0x01, 0x02, 0x03, 0x04, 0x20, 0xA5, 0x00,
            0xD3, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80,
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06,
        ];
    }

    private static byte[] CreateExpectedMutatedDb25Record(byte[] original)
    {
        byte[] expected = original.ToArray();
        expected[1] = 0xAD; // Level 5, Flag200=1, Flag201=1, Flag202 low bits=1.
        expected[7] = 0x52; // Flag202 high bit plus Flag203=0x12.
        expected[8] = 0x5A; // Flag226.
        expected[9] = 0x0E; // Flag254=0x80, Flag229=1, Flag230=1.
        BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(11, 4), 0xA1B2C3D4);
        expected[15] = 0xE5;
        BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(16, 2), 0xF607);
        expected[18] = 0x18;
        BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(19, 4), 0x293A4B5C);
        BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(23, 2), 0x6D7E);
        return expected;
    }

    private static void AssertDb25Patch(byte[] selectReply, byte[] save, byte[] original, byte[] expectedRecord)
    {
        int replyOffset = InventoryLedger.ReplyItemsOffset + PersistentItemSlot * InventoryLedger.ReplyItemStride;
        int saveOffset = 104 + PersistentItemSlot * 25;
        byte[] actualRecord = save.AsSpan(saveOffset, 25).ToArray();
        Assert(actualRecord.SequenceEqual(expectedRecord),
            "the changed DB25 row must equal independently calculated bytes, not a second builder projection");
        Assert(actualRecord[0] == original[0] && actualRecord[2] == original[2]
               && actualRecord.AsSpan(3, 4).SequenceEqual(original.AsSpan(3, 4))
               && actualRecord[10] == original[10],
            "unmodified DB25 index, durability, serial, and extension selector bytes must remain exact");

        byte[] changedMask = [1, 7, 8, 9, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24];
        for (int i = 0; i < InventoryLedger.SlotCount; i++)
        {
            if (i == PersistentItemSlot) continue;
            int sourceOffset = InventoryLedger.ReplyItemsOffset + i * InventoryLedger.ReplyItemStride;
            int targetOffset = 104 + i * 25;
            Assert(selectReply.AsSpan(sourceOffset, 25).SequenceEqual(save.AsSpan(targetOffset, 25)),
                $"unrelated DB25 row {i} must remain byte-identical");
        }

        for (int i = 0; i < 25; i++)
        {
            if (Array.IndexOf(changedMask, (byte)i) >= 0) continue;
            Assert(actualRecord[i] == original[i], $"unrelated DB25 byte {i} must remain unchanged");
        }

        Assert(save.AsSpan(104, PersistentItemSlot * 25).SequenceEqual(
                   selectReply.AsSpan(InventoryLedger.ReplyItemsOffset, PersistentItemSlot * 25))
               && save.AsSpan(saveOffset + 25,
                   InventoryLedger.SlotCount * 25 - (PersistentItemSlot + 1) * 25).SequenceEqual(selectReply.AsSpan(replyOffset + 25,
                   InventoryLedger.SlotCount * 25 - (PersistentItemSlot + 1) * 25)),
            "the database item patch must leave every other record in the inventory blob untouched");
    }

    private static void AssertItemFields(
        ItemSlot item,
        ushort level,
        byte flag200,
        byte flag201,
        byte flag202,
        byte flag203,
        byte flag226,
        byte flag229,
        byte flag230,
        byte flag254,
        uint word255,
        byte byte259,
        ushort word272,
        byte byte274,
        uint dword276,
        ushort word280,
        string label)
    {
        Assert(item.ItemIndex == 0x001A && item.Serial == 0x01020304
               && item.Level == level && item.Flag200 == flag200 && item.Flag201 == flag201
               && item.Flag202 == flag202 && item.Flag203 == flag203 && item.Flag226 == flag226
               && item.Flag229 == flag229 && item.Flag230 == flag230 && item.Flag254 == flag254
               && item.Word255 == word255 && item.Byte259 == byte259 && item.Word272 == word272
               && item.Byte274 == byte274 && item.Dword276 == dword276 && item.Word280 == word280,
            label);
    }

    private static ItemSlot[] EmptyInventory()
    {
        byte[] emptyReply = new byte[CharacterSaveSnapshot.SelectReplySize];
        for (int i = 0; i < InventoryLedger.SlotCount; i++)
        {
            int offset = InventoryLedger.ReplyItemsOffset + i * InventoryLedger.ReplyItemStride;
            emptyReply[offset] = 0xFF;
            emptyReply[offset + 7] = 0x80;
            emptyReply[offset + 9] = 0xF0;
        }
        return InventoryLedger.FromDataServerSelectReply(emptyReply);
    }

    private static void AssertOpaqueBlobsPreserved(byte[] selectReply, byte[] save)
    {
        Assert(save.Length == CharacterSaveSnapshot.SaveRequestSize && save[0] == GameProtocol.DevsMarker
               && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(1, 4)) == save.Length
               && save[5] == GameProtocol.DevsConstant && save[6] == 0 && save[8] == 0x30,
            $"saved data must be a complete {CharacterSaveSnapshot.SaveRequestSize}-byte DEVS 0x30 request"
               + "（= 原版 GS sub_14034D990 的 Size 字面量 9092）");
        int itemReplyOffset = InventoryLedger.ReplyItemsOffset + PersistentItemSlot * InventoryLedger.ReplyItemStride;
        int itemSaveOffset = 104 + PersistentItemSlot * 25;
        AssertMapped(selectReply, InventoryLedger.ReplyItemsOffset, save, 104,
            PersistentItemSlot * InventoryLedger.ReplyItemStride, "inventory rows before the modeled item");
        AssertMapped(selectReply, itemReplyOffset + 25, save, itemSaveOffset + 25,
            (InventoryLedger.SlotCount - PersistentItemSlot - 1) * InventoryLedger.ReplyItemStride,
            "inventory rows after the modeled item");
        AssertMapped(selectReply, 6091, save, 6079, 246, "magic list blob");
        AssertMapped(selectReply, 6344, save, 6332, 12, "PK blob");
        AssertMapped(selectReply, 6357, save, 6344, 50, "quest blob");
        AssertMapped(selectReply, 6412, save, 6398, 1008, "effect blob");
        AssertMapped(selectReply, 7456, save, 7408, 1673, "feature-45 coin blob");
        AssertMapped(selectReply, 9132, save, 9084, 4, "last-gate blob");
        Assert(save[9088] == selectReply[9136] && save[9089] == selectReply[9137],
            "mount bytes must survive the select-to-save round trip");
    }

    private static void AssertMapped(byte[] source, int sourceOffset, byte[] target, int targetOffset, int length, string label) =>
        Assert(source.AsSpan(sourceOffset, length).SequenceEqual(target.AsSpan(targetOffset, length)),
            $"unknown {label} must be copied byte-for-byte from the selected DS image");

    private static void FillOpaque(byte[] buffer, int offset, int length, byte seed)
    {
        for (int i = 0; i < length; i++) buffer[offset + i] = (byte)(seed + i % 53);
    }

    private static byte[] BuildClientLogin(string account, string password)
    {
        var frame = new byte[60];
        frame[0] = 0xC1;
        frame[1] = 60;
        frame[2] = 0x4D;
        frame[3] = 0x03;
        WriteObfuscated(frame.AsSpan(4, 10), account);
        WriteObfuscated(frame.AsSpan(14, 10), password);
        // ★ 2026-11-03（高/危报告 JoinAuthProtocol.cs:90）：登录帧现在要过「客户端版本 / 序列号」门
        //   （原生 sub_14041D6A0 的 +38 起 5B / +43 起 16B）。台架帧按缺省配置填版本串；
        //   序列号缺省为空 ⇒ 只校版本。真客户端发同一段字段。
        GameServerConfig defaults = new();
        byte[] version = Encoding.ASCII.GetBytes(defaults.ServerVersion);
        version.AsSpan(0, Math.Min(JoinAuthProtocol.ClientVersionLength, version.Length))
            .CopyTo(frame.AsSpan(JoinAuthProtocol.ClientVersionOffset, JoinAuthProtocol.ClientVersionLength));
        return frame;
    }

    private static void WriteObfuscated(Span<byte> target, string value)
    {
        byte[] key = [0xFC, 0xCF, 0xAB];
        for (int i = 0; i < target.Length; i++)
            target[i] = (byte)((i < value.Length ? (byte)value[i] : 0) ^ key[i % key.Length]);
    }

    private static int ReservePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<FakeClient> ConnectClientAsync(int port, CancellationToken token)
    {
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync(IPAddress.Loopback, port, token).ConfigureAwait(false);
        // ★ 2026-11-04 G-51 轮：与 IntegrationSelfTest.ConnectClientAsync 同口径 ——
        //   先消费 GS accept 后立即下发的 17B hello，否则后续按帧读取整体错开。
        _ = await ReadExactAsync(tcp.GetStream(), 17, token).ConfigureAwait(false);
        return new FakeClient(tcp);
    }

    /// <summary>
    /// ★ F-4 台架夹具：消费 OnCharacterEntry 的 3 条 <c>GCNoticeSend</c>（C1 ⟨len⟩ 0D）。
    /// <para>条数依据 = 仓库内 <c>Welcome.lua</c> 的 3 行公告（主 SelfTest 也钉了「恰好 3 次」）；
    /// 本用例随后的 <c>ReadExactAsync(52+20)</c> 不能被通知帧插队。</para>
    /// </summary>
    private static async Task DrainEntryNoticesAsync(NetworkStream stream, CancellationToken token)
    {
        for (int index = 0; index < 3; index++)
        {
            byte[] head = await ReadExactAsync(stream, 2, token).ConfigureAwait(false);
            Assert(head[0] == 0xC1 && head[1] >= 3,
                $"OnCharacterEntry 通知帧头应为 C1 ⟨len≥3⟩（实得 {head[0]:X2} {head[1]:X2}）");
            byte[] body = await ReadExactAsync(stream, head[1] - 2, token).ConfigureAwait(false);
            Assert(body[0] == 0x0D, $"OnCharacterEntry 通知子码应为 0x0D（实得 {body[0]:X2}）");
        }
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int length, CancellationToken token)
    {
        byte[] buffer = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset), token).ConfigureAwait(false);
            if (read == 0) throw new IOException("client stream ended before the expected frame completed");
            offset += read;
        }
        return buffer;
    }

    private static async Task<byte[]> ReadC3FrameAsync(NetworkStream stream, CancellationToken token)
    {
        byte[] header = await ReadExactAsync(stream, 2, token).ConfigureAwait(false);
        if (header[0] != 0xC3) throw new IOException($"expected a C3 frame, got marker 0x{header[0]:X2}");
        int length = header[1];
        byte[] result = new byte[length];
        header.CopyTo(result, 0);
        byte[] remainder = await ReadExactAsync(stream, length - 2, token).ConfigureAwait(false);
        remainder.CopyTo(result, 2);
        return result;
    }

    private static async Task StopFixtureAsync(IEnumerable<Task> tasks)
    {
        foreach (Task task in tasks)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
        }
    }

    private static void AssertRuudSave(byte[] frame, string character, int amount, string message)
    {
        Assert(frame.Length == RuudSaveProtocol.RequestLength && frame[0] == GameProtocol.DevsMarker
               && frame[6] == 0 && frame[8] == 0xEA && frame[9] == 0
               && GameProtocol.ReadFixedString(frame.AsSpan(10, 11)) == character
               && BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(24, 4)) == amount, message);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Character-save integration test failed: " + message);
    }

    private static async Task WriteArtifactsAsync(string directory, byte[] selectBefore, byte[] saveBefore, byte[] saveAfter)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(Path.Combine(directory, "select-before.bin"), selectBefore).ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(directory, "save-before.bin"), saveBefore).ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(directory, "save-after.bin"), saveAfter).ConfigureAwait(false);
        var manifest = new
        {
            source = "fake loopback DataServer / integration fixture; contains no production database data or credentials",
            account = "test",
            character = "Hero",
            selectReplyBytes = selectBefore.Length,
            saveRequestBytes = saveAfter.Length,
            files = new[] { "select-before.bin", "save-before.bin", "save-after.bin" },
        };
        await File.WriteAllTextAsync(Path.Combine(directory, "manifest.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true })).ConfigureAwait(false);
    }

    private sealed class FakeClient : IAsyncDisposable
    {
        private readonly TcpClient _client;
        public FakeClient(TcpClient client) => _client = client;
        public NetworkStream Stream => _client.GetStream();
        public Task SendWireAsync(byte[] frame, CancellationToken token) => Stream.WriteAsync(frame, token).AsTask();
        public Task SendAsync(byte[] internalFrame, CancellationToken token) =>
            SendWireAsync(ClientCodeRemap.ToWireFrame(internalFrame), token);
        public ValueTask DisposeAsync() { _client.Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class FakeJoinServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Channel<byte[]> _joins = Channel.CreateUnbounded<byte[]>();
        private TcpClient? _client;
        private readonly List<byte> _buffer = new();
        private readonly SemaphoreSlim _bufferLock = new(1, 1);

        public FakeJoinServer() => _listener.Start(1);
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task RunAsync()
        {
            try
            {
                _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _client.NoDelay = true;
                NetworkStream stream = _client.GetStream();
                var readBuffer = new byte[2048];
                while (true)
                {
                    int read = await stream.ReadAsync(readBuffer).ConfigureAwait(false);
                    if (read == 0) break;
                    await _bufferLock.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        _buffer.AddRange(readBuffer.AsSpan(0, read).ToArray());
                        while (TryTakeC1Frame(out byte[] frame))
                            if (frame.Length > 2 && frame[2] == JoinAuthProtocol.JoinHead)
                                await _joins.Writer.WriteAsync(frame).ConfigureAwait(false);
                    }
                    finally { _bufferLock.Release(); }
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException) { }
        }

        public Task<byte[]> ReadJoinFrameAsync(CancellationToken token) => _joins.Reader.ReadAsync(token).AsTask();

        public async Task SendReplyAsync(ushort sessionId, CancellationToken token)
        {
            TcpClient client = _client ?? throw new IOException("fake JS has not accepted the GameServer connection");
            var reply = new byte[JoinAuthProtocol.JoinReplyLength];
            reply[0] = 0xC1;
            reply[1] = JoinAuthProtocol.JoinReplySizeByte;
            reply[2] = JoinAuthProtocol.JoinHead;
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(JoinAuthProtocol.JoinReplySessionOffset, 2), sessionId);
            Encoding.ASCII.GetBytes("test").CopyTo(reply.AsSpan(JoinAuthProtocol.JoinReplyAccountOffset));
            reply[JoinAuthProtocol.JoinReplyResultOffset] = JoinAuthProtocol.ResultSuccess;
            await client.GetStream().WriteAsync(reply, token).ConfigureAwait(false);
        }

        private bool TryTakeC1Frame(out byte[] frame)
        {
            frame = Array.Empty<byte>();
            int start = _buffer.IndexOf(0xC1);
            if (start < 0) { _buffer.Clear(); return false; }
            if (start > 0) _buffer.RemoveRange(0, start);
            if (_buffer.Count < 2) return false;
            int length = _buffer[1];
            if (length < 3 || _buffer.Count < length) return false;
            frame = _buffer.GetRange(0, length).ToArray();
            _buffer.RemoveRange(0, length);
            return true;
        }

        public void Dispose() { _client?.Dispose(); _listener.Stop(); _bufferLock.Dispose(); }
    }

    private sealed class FakeDataServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Channel<byte[]> _requests = Channel.CreateUnbounded<byte[]>();
        private readonly Channel<byte[]> _saves = Channel.CreateUnbounded<byte[]>();
        private readonly Channel<byte[]> _ruudSaves = Channel.CreateUnbounded<byte[]>();
        private readonly Dictionary<string, uint> _ruudBalances = new(StringComparer.Ordinal);
        private readonly List<byte> _buffer = new();
        private readonly SemaphoreSlim _bufferLock = new(1, 1);
        private readonly List<byte[]> _savedFrames = new();
        private TcpClient? _client;

        public FakeDataServer() => _listener.Start(1);
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int SaveCount { get { lock (_savedFrames) return _savedFrames.Count; } }
        public IReadOnlyList<byte[]> SavedFrames { get { lock (_savedFrames) return _savedFrames.ToArray(); } }

        public async Task RunAsync()
        {
            try
            {
                _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _client.NoDelay = true;
                NetworkStream stream = _client.GetStream();
                var readBuffer = new byte[8192];
                while (true)
                {
                    int read = await stream.ReadAsync(readBuffer).ConfigureAwait(false);
                    if (read == 0) break;
                    await _bufferLock.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        _buffer.AddRange(readBuffer.AsSpan(0, read).ToArray());
                        while (TryTakeDevsFrame(out byte[] frame))
                        {
                            if (frame[8] is 0x70 or 0x71) continue; // directory notifications have no reply
                            if (frame[8] == 0x0C && frame[6] == 0)
                            {
                                byte[] questReply = new byte[88];
                                frame.AsSpan(0, 10).CopyTo(questReply);
                                BinaryPrimitives.WriteInt32LittleEndian(questReply.AsSpan(1, 4), 88);
                                frame.AsSpan(10, 13).CopyTo(questReply.AsSpan(10));
                                frame.AsSpan(24, 19).CopyTo(questReply.AsSpan(24));
                                for (int i = 44; i < 68; i += 4)
                                    BinaryPrimitives.WriteInt32LittleEndian(questReply.AsSpan(i, 4), -1);
                                await stream.WriteAsync(questReply).ConfigureAwait(false);
                                continue;
                            }
                            if (frame[8] == 0x0C && frame[6] == 0x30) continue; // separate quest persistence fixture
                            if (frame[8] == 0xF8 && frame[6] == 0) continue; // AMS has its own fixture
                            // G-20：大师技能树 0x0D/00 读与 0x0D/30 存档有独立 socket 夹具（--master-skill-test），
                            // 本夹具不参与，直接丢弃以免混入 _requests/_saves 队列。
                            if (frame[8] == 0x0D) continue;
                            if ((frame[8], frame[6]) is (0x18, 7) or (0x18, 5) or (0x10, 0 or 0x80) or (0x90, 0x20)
                                or (0xF2, 5) or (0xF2, 0x01) or (0xBC, 0x12))
                                continue; // read-only extensions have an independent socket fixture
                            // ★ 2026-11-05 R242：0x18/05 普通周期物品重登查询（G-56①，IntegrationSelfTest.PeriodicItems
                            //   有独立夹具）只在「恢复出的背包带周期件」时发 —— 本夹具 relogin 轮恰好触发 ⇒
                            //   不丢弃会排进 _requests、让下一轮 select 的 ReadRequestAsync 读到它（实测 round3 超时）。
                            if ((frame[8] == 0xE9 && frame[6] == 0)
                                || (frame[8] == 0xFD && frame[6] == 0x22)
                                || (frame[8] == 0x11 && frame[6] == 2)) continue; // auxiliary select queries have separate protocol fixtures
                            // ★ 2026-11-05 G-43 前置链：选角回程尾部按原生 sub_140413100 双发 0x23/00
                            //   五角宝石查询（mode0+mode1），有独立 socket 夹具（--pentagram-test）；
                            //   本夹具不参与 ⇒ 丢弃，否则会混进 _requests 队列、让下一轮 select 的
                            //   ReadRequestAsync 读到 0x23 而不是选角请求（实测 relogin 读帧超时）。
                            if (frame[8] == 0x23 && frame[6] == 0) continue;
                            if (frame[8] == 0x30)
                            {
                                lock (_savedFrames) _savedFrames.Add(frame);
                                await _saves.Writer.WriteAsync(frame).ConfigureAwait(false);
                            }
                            else if (frame[8] == 0xEA && frame[6] == 0)
                            {
                                string name = GameProtocol.ReadFixedString(frame.AsSpan(10, 11));
                                uint amount = checked((uint)BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(24, 4)));
                                lock (_ruudBalances) _ruudBalances[name] = amount;
                                await _ruudSaves.Writer.WriteAsync(frame).ConfigureAwait(false);
                            }
                            else
                            {
                                await _requests.Writer.WriteAsync(frame).ConfigureAwait(false);
                            }
                        }
                    }
                    finally { _bufferLock.Release(); }
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException) { }
        }

        public Task<byte[]> ReadRequestAsync(CancellationToken token) => _requests.Reader.ReadAsync(token).AsTask();
        public Task<byte[]> ReadSaveAsync(CancellationToken token) => _saves.Reader.ReadAsync(token).AsTask();
        public Task<byte[]> ReadRuudSaveAsync(CancellationToken token) => _ruudSaves.Reader.ReadAsync(token).AsTask();
        public void SeedRuudBalance(string character, uint amount) { lock (_ruudBalances) _ruudBalances[character] = amount; }
        public void ApplyRuudBalance(byte[] selectReply, string character)
        {
            lock (_ruudBalances)
                if (_ruudBalances.TryGetValue(character, out uint amount))
                    BinaryPrimitives.WriteUInt32LittleEndian(selectReply.AsSpan(MuServer.Protocol.CharacterWireLayout.Ruud, 4), amount);
        }

        public async Task<byte[]?> TryReadSaveAsync(TimeSpan timeout, CancellationToken token)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
            linked.CancelAfter(timeout);
            try { return await _saves.Reader.ReadAsync(linked.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        }

        public async Task SendAsync(byte[] reply, CancellationToken token)
        {
            TcpClient client = _client ?? throw new IOException("fake DS has not accepted the GameServer connection");
            await client.GetStream().WriteAsync(reply, token).ConfigureAwait(false);
        }

        public async Task<byte[]> BuildReadbackReplyAsync(
            byte[] selectRequest, byte[] savedFrame, string characterName, CancellationToken token)
        {
            var reply = BuildSelectReply(selectRequest, characterName,
                includePersistentItem: string.Equals(characterName, "Hero", StringComparison.Ordinal));
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(46, 2),
                BinaryPrimitives.ReadUInt16LittleEndian(savedFrame.AsSpan(34, 2)));
            reply[44] = savedFrame[36];
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(52, 4),
                BinaryPrimitives.ReadInt32LittleEndian(savedFrame.AsSpan(40, 4)));
            BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(56, 4),
                BinaryPrimitives.ReadUInt32LittleEndian(savedFrame.AsSpan(44, 4)));
            BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(60, 4),
                BinaryPrimitives.ReadUInt32LittleEndian(savedFrame.AsSpan(48, 4)));
            for (int i = 0; i < CharacterAttributes.StatCount; i++)
                BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(64 + i * 4, 4),
                    BinaryPrimitives.ReadInt32LittleEndian(savedFrame.AsSpan(52 + i * 4, 4)));
            for (int i = 0; i < 8; i++)
            {
                int value = BinaryPrimitives.ReadInt32LittleEndian(savedFrame.AsSpan(72 + i * 4, 4));
                BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(84 + i * 4, 4), (int)value);
            }

            Copy(savedFrame, 104, reply, InventoryLedger.ReplyItemsOffset,
                InventoryLedger.SlotCount * InventoryLedger.ReplyItemStride);
            Copy(savedFrame, 6079, reply, 6091, 246);
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6338, 2),
                BinaryPrimitives.ReadUInt16LittleEndian(savedFrame.AsSpan(6326, 2)));
            reply[6340] = savedFrame[6328];
            reply[6341] = savedFrame[6329];
            reply[6342] = savedFrame[6330];
            Copy(savedFrame, 6332, reply, 6344, 12);
            Copy(savedFrame, 6344, reply, 6357, 50);
            Copy(savedFrame, 6394, reply, 6408, 4);
            Copy(savedFrame, 6398, reply, 6412, 1008);
            reply[7420] = savedFrame[7406];
            reply[7421] = savedFrame[7407];
            Copy(savedFrame, 7408, reply, 7456, 1673);
            Copy(savedFrame, 9084, reply, 9132, 4);
            reply[9136] = savedFrame[9088];
            reply[9137] = savedFrame[9089];
            ApplyRuudBalance(reply, characterName);

            await SendAsync(reply, token).ConfigureAwait(false);
            return reply;
        }

        private static void Copy(byte[] source, int sourceOffset, byte[] target, int targetOffset, int count) =>
            source.AsSpan(sourceOffset, count).CopyTo(target.AsSpan(targetOffset, count));

        private bool TryTakeDevsFrame(out byte[] frame)
        {
            frame = Array.Empty<byte>();
            while (_buffer.Count > 0)
            {
                if (_buffer[0] == 0xC1)
                {
                    if (_buffer.Count < 2) return false;
                    int registrationLength = _buffer[1];
                    if (_buffer.Count < registrationLength) return false;
                    _buffer.RemoveRange(0, registrationLength);
                    continue;
                }

                if (_buffer[0] != GameProtocol.DevsMarker)
                {
                    _buffer.RemoveAt(0);
                    continue;
                }

                if (_buffer.Count < GameProtocol.DevsHeaderLength) return false;
                int length = BinaryPrimitives.ReadInt32LittleEndian(CollectionsMarshal.AsSpan(_buffer).Slice(1, 4));
                if (length < GameProtocol.DevsHeaderLength || length > 1_000_000)
                {
                    _buffer.RemoveAt(0);
                    continue;
                }
                if (_buffer.Count < length) return false;
                frame = _buffer.GetRange(0, length).ToArray();
                _buffer.RemoveRange(0, length);
                return true;
            }
            return false;
        }

        public void Dispose() { _client?.Dispose(); _listener.Stop(); _bufferLock.Dispose(); }
    }

    private sealed class FakeUpstream : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private TcpClient? _client;
        public FakeUpstream() => _listener.Start(1);
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public async Task RunAsync()
        {
            try
            {
                _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                await _client.GetStream().CopyToAsync(Stream.Null).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException) { }
        }
        public void Dispose() { _client?.Dispose(); _listener.Stop(); }
    }
}
