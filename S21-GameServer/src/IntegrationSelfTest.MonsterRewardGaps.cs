using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunMonsterRewardGapsTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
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
            ServerPort = port, DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            EnableMonsterSimulation = false, MoneyAmountDropRates = [100, 100, 100, 100],
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "gold_test", "GoldHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            GameObject entity = host.ResolveUserObject(session)!;
            CharacterAttributes attrs = session.Attributes!;
            int map = attrs.MapNumber;
            int legal = Enumerable.Range(0, 65536).First(i => MapCollisionTables.IsItemDropAllowed(map, i % 256, i / 256));
            attrs.PositionX = legal % 256; attrs.PositionY = legal / 256;
            MapGroundItems ground = host.GroundFor(map);
            int GoldCount() => Enumerable.Range(0, MapGroundItems.SlotCount).Count(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(i).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            var definition = new MonsterDefinition(65534, 100, 100, 0, 10,
                new Dictionary<string, int> { ["MoneyRate"] = 0 });
            MonsterKilled Death(int generation, object? identity = null, long damage = 100)
            {
                var player = new MonsterPlayer(session.Id, identity ?? session, map, attrs.PositionX, attrs.PositionY,
                    0, true, PveStats.Capture(entity));
                return new MonsterKilled(19999, generation, map, attrs.PositionX, attrs.PositionY,
                    definition.Class, definition, [new(player, damage, Environment.TickCount64)]);
            }
            attrs.Level = 100;
            attrs.Experience = 0;
            Assert(GameObjectPartyTable.TryCreate(session.Id, out int rewardParty),
                "reward-gaps: contributor belongs to a real roster");
            entity.TrySet("PartyNumber", rewardParty);
            int initial = GoldCount();
            host.SettleMonsterDeath(Death(1));
            Assert(GoldCount() == initial + 1, "reward-gaps: a party contributor still creates public gold");
            Assert(attrs.Experience == 63320,
                "reward-gaps: a solitary party member follows native legacy contribution XP, pool6332*account10");
            host.SettleMonsterDeath(Death(1));
            Assert(GoldCount() == initial + 1, "reward-gaps: replayed death generation cannot duplicate gold");

            entity.TrySet("PartyNumber", -1);
            GameObjectPartyTable.RemoveParty(rewardParty);
            attrs.Level = 400;
            attrs.Experience = 0;
            host.SettleMonsterDeath(Death(2));
            Assert(GoldCount() == initial + 2 && attrs.Experience == 0 && attrs.Level == 400,
                "reward-gaps: capped base-level contributor drops gold without base experience mutation");

            host.SettleMonsterDeath(Death(3, identity: new object()));
            Assert(GoldCount() == initial + 2, "reward-gaps: stale contributor session identity cannot generate gold");
            host.SettleMonsterDeath(Death(4, damage: 0));
            Assert(GoldCount() == initial + 2, "reward-gaps: zero damage cannot seed gold");

            // ★ 经验倍率表（CExperienceTable）生产腿：同一条 legacy 贡献算式，只换倍率 ⇒ 增量线性可预测。
            //   基线 = pool 6332 × account 10 = 63320（上面已钉），倍率 50 ⇒ 6332*10*50/100 = 31660，
            //   倍率 100 ⇒ 逐位回到基线（证明这段是「乘了再除」的恒等支，不是新加的分支）。
            IReadOnlyList<ExperienceRateTable.Row> savedRateRows = ExperienceRateTable.Rows;
            try
            {
                attrs.Level = 100;
                Assert(GameObjectPartyTable.TryCreate(session.Id, out int rateParty),
                    "reward-gaps: 倍率腿重新建一个真实 roster（前面已 RemoveParty 过）");
                entity.TrySet("PartyNumber", rateParty);
                ExperienceRateTable.Install([
                    new(ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 50),
                ]);
                attrs.Experience = 0;
                host.SettleMonsterDeath(Death(5));
                Assert(attrs.Experience == 31660,
                    "reward-gaps: ★ 倍率表 50 ⇒ 经验减半（6332×10 再 ×50/100 = 31660；实得 " + attrs.Experience + "）");
                ExperienceRateTable.Install([
                    new(ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 100),
                ]);
                attrs.Experience = 0;
                host.SettleMonsterDeath(Death(6));
                Assert(attrs.Experience == 63320,
                    "reward-gaps: 倍率表 100 ⇒ 与未接线时的基线逐位相等（恒等支，无副作用）");

                // 大师口径的选路：Level ≥ 400 ∧ ChangeUp ≥ 2 ∧ 开关开 ⇒ 取 sub_14035D130（MasterLevel 界）。
                ExperienceRateTable.Install([
                    new(ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 0, 0,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 250),
                    new(ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 1, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                        ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 75),
                ]);
                attrs.Level = 400;
                attrs.MasterLevel = 1;
                attrs.ChangeUp = 2;
                attrs.Experience = 0;
                int masterHitsBefore = ExperienceRateTable.MasterHits;
                host.SettleMonsterDeath(Death(7));
                Assert(ExperienceRateTable.MasterHits == masterHitsBefore + 1
                        && attrs.Experience == 0 && attrs.Level == 400,
                    "reward-gaps: ★ 大师施放旗把取率口换到 MasterLevel 界（sub_14035D130），" +
                    "且 400 级封顶后普通经验不入库（原生同款）");
            }
            finally
            {
                ExperienceRateTable.Install(savedRateRows);
                attrs.ChangeUp = 0;
                attrs.MasterLevel = 0;
            }

            Console.WriteLine("INTEGRATION reward-gaps PASSED: party/capped gold, replay, stale identity, " +
                "zero contribution, ★ CExperienceTable 生产腿（50% 减半 · 100% 恒等 · 大师口径选路）");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// ★ G-02：怪物<b>普通随机掉落</b>的端到端 —— <c>SettleMonsterDeath</c> 从候选池抽一件、
    /// 发 80B <c>07/00</c>（<b>DropType 30</b>）、DS 回程落成<b>恰好一件</b>有归属的地面物品，
    /// 且物品支命中后<b>金币支不再产出</b>（原生 <c>sub_1403C1540</c> 在 <c>sub_14034CF90</c> 之后即 <c>return</c>，
    /// 未命中才落到 <c>LABEL_296</c> 金币支）。
    /// </summary>
    internal static async Task RunOrdinaryItemDropTestAsync(bool forceExcellent = false, bool forceSet = false, bool forceSocket = false)
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        int port = ReservePort();
        string mapRatesFile = Path.Combine(directory, "MapManager.txt");
        File.WriteAllLines(mapRatesFile, Enumerable.Range(0, 245).Select(map =>
            $"{map} 0 0 100 100 {(forceExcellent ? 1_000_000 : 0)} {(forceSet ? 1_000_000 : 0)} {(forceSocket ? 1 : 0)} 100 0 0 0 0 0 0 0"));
        string pathInfoSource = GameServerConfig.ResolveDataPath(new GameServerConfig().PathInfoDataPath,
            AppContext.BaseDirectory, out _) ?? throw new InvalidOperationException("Missing deployed PathInfo");
        string pathInfoFixture = Path.Combine(directory, "PathInfo.dat");
        string pathInfoText = System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(pathInfoSource), @"(?im)^MapManager=.*$", "MapManager=");
        // Lua keys are relative to PathInfo's own directory, unlike ordinary data keys.
        // Keep their original targets when moving this fixture into a temporary directory.
        var pathInfoIni = IniDocument.Load(pathInfoSource);
        foreach (string luaKey in new[] { "LuaDefine", "LuaDefineQuest", "LuaScript", "LuaSkill", "LuaCharacter", "LuaScriptParce" })
        {
            string relative = pathInfoIni.Get("PathInfo", luaKey, string.Empty).Replace('\\', '/').TrimStart('/');
            if (relative.Length == 0) { continue; }
            string absolute = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(pathInfoSource))!, relative));
            pathInfoText = System.Text.RegularExpressions.Regex.Replace(pathInfoText,
                "(?im)^" + luaKey + "=.*$", _ => luaKey + "=" + absolute);
        }
        File.WriteAllText(pathInfoFixture, pathInfoText);
        // ItemDropRates=[100,…] 且怪物 ItemRate=100 ⇒ 阈值 100、除数 100 ⇒ rand()%100 恒 < 100，
        // 掉落<b>必然</b>触发（把随机门变成确定门，才能断言帧面）。
        var config = new GameServerConfig
        {
            ServerPort = port, DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            EnableMonsterSimulation = false, MoneyAmountDropRates = [100, 100, 100, 100],
            ItemDropRates = [100, 100, 100, 100], MapManagerDataPath = mapRatesFile, PathInfoDataPath = pathInfoFixture,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            Assert(host.DropPoolForTest.TotalRegistered > 0,
                "item-drop: the deployed Item.xml Drop/Level columns build a non-empty candidate pool");
            await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "drop_test", "DropHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            GameObject entity = host.ResolveUserObject(session)!;
            CharacterAttributes attrs = session.Attributes!;
            int map = attrs.MapNumber;
            int legal = Enumerable.Range(0, 65536).First(i => MapCollisionTables.IsItemDropAllowed(map, i % 256, i / 256));
            attrs.PositionX = legal % 256; attrs.PositionY = legal / 256;
            MapGroundItems ground = host.GroundFor(map);
            int GoldCount() => Enumerable.Range(0, MapGroundItems.SlotCount).Count(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(i).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            int monsterLevel = forceSocket ? 137 : 100;
            if (forceSocket)
            {
                int ticket = Enumerable.Range(0, 100).First(roll =>
                    host.DropPoolForTest.Pick(monsterLevel, roll, socketMap: true) == 26);
                host.OrdinaryItemDropRandom = new ScriptedBagRandom([0, 0, ticket, 0], fallback: 1);
            }
            var definition = new MonsterDefinition(65534, monsterLevel, 100, 0, 10,
                new Dictionary<string, int> { ["MoneyRate"] = 0, ["ItemRate"] = 100 });
            MonsterKilled Death(int generation)
            {
                var player = new MonsterPlayer(session.Id, session, map, attrs.PositionX, attrs.PositionY,
                    0, true, PveStats.Capture(entity));
                return new MonsterKilled(19998, generation, map, attrs.PositionX, attrs.PositionY,
                    definition.Class, definition, [new(player, 100, Environment.TickCount64)]);
            }
            attrs.Level = 100;
            attrs.Experience = 0;
            Assert(GameObjectPartyTable.TryCreate(session.Id, out int dropParty),
                "item-drop: contributor belongs to a real roster");
            entity.TrySet("PartyNumber", dropParty);

            int initialGold = GoldCount();
            host.SettleMonsterDeath(Death(1));
            byte[] request = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(request.Length == 80 && request[8] == 7 && request[0] == 0x38,
                $"item-drop: monster death submits a native 80B 07/00 create (head={request[8]}, len={request.Length}, " +
                $"hex={Convert.ToHexString(request.AsSpan(0, Math.Min(24, request.Length)))})");
            Assert(request[74] == (forceSet ? ItemSerialOptionGenerator.DropTypeMapSetItem : ItemSerialProtocol.DropTypeMonsterOrdinary),
                $"item-drop: DropType is 30 per sub_1403C1540:1056, got {request[74]}");
            int itemIndex = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(36, 2));
            int owner = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(44, 2));
            Assert(forceSet || forceSocket || (forceExcellent ? host.DropPoolForTest.ExcellentCandidates(monsterLevel - 25)
                : host.DropPoolForTest.Candidates(monsterLevel)).Contains(itemIndex),
                $"item-drop: drawn code {itemIndex} comes from the level-{monsterLevel} candidate bucket");
            Assert(owner == session.Id && request[32] == (byte)attrs.PositionX && request[33] == (byte)attrs.PositionY
                && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(34, 2)) == map,
                "item-drop: the request carries the monster tile and the killer as loot owner");
            // 部署的 ItemOptionRate.txt 第 0 节 Common 行 = 7000/1500/1000/500 ⇒ 只可能 +0..+3；
            // 第 1 节 = 9400/600、第 2 节 = 9600/400 ⇒ 技能/幸运只有 0/1；第 3 节 JoL 前四列非零 ⇒ 0..3。
            Assert(request[38] <= 3 && request[40] <= 1 && request[41] <= 1 && request[42] <= 3,
                $"item-drop: option rolls stay inside the deployed Common rows (lvl={request[38]} skill={request[40]} luck={request[41]} opt={request[42]})");
            if (forceSocket)
            {
                Assert(itemIndex == 26 && request[49] == 0xFE && request.AsSpan(50, 4).ToArray().All(value => value == 0xFF),
                    "socket map bypasses common exclusion and one-hand row3 encodes one empty socket");
            }
            if (forceSet)
            {
                Assert(request[46] > 0, "map Set drop uses independent SetItemType candidate and encoded Set byte");
            }
            if (forceExcellent)
            {
                int count = System.Numerics.BitOperations.PopCount((uint)request[43]);
                Assert(count is 1 or 2 && itemIndex < 6144 && request[38] == 0,
                    "excellent map gate selects level-25 equipment pool and row1 produces one or two distinct excellent bits");
            }
            else
            {
                Assert(request[43] == 0, "common row0 requests no excellent options");
            }
            if (itemIndex >= 0x1800)
            {
                Assert(request[38] == 0, "item-drop: codes >= 0x1800 are forced to level 0");
            }

            byte[] reply = SelfTestItemSerial.BuildDsReply(request, 0x0BADF00D);
            await fakeDs.SendRawReplyAsync(reply, cancellation.Token).ConfigureAwait(false);
            int slot = -1;
            for (int tries = 0; tries < 200 && slot < 0; tries++)
            {
                slot = Enumerable.Range(0, MapGroundItems.SlotCount)
                    .FirstOrDefault(i => ground.Record(i).Serial == 0x0BADF00D, -1);
                if (slot < 0) { await Task.Delay(10, cancellation.Token).ConfigureAwait(false); }
            }
            Assert(slot >= 0 && ground.Record(slot).ItemIndex == itemIndex
                && ground.Meta(slot).OwnerIndex == session.Id,
                "item-drop: the DS serial becomes exactly one owned ground item");
            Assert(Enumerable.Range(0, MapGroundItems.SlotCount)
                    .Count(i => ground.Record(i).Serial == 0x0BADF00D) == 1,
                "item-drop: one create yields one ground item");
            Assert(ground.Record(slot).Flag203 == request[43]
                && (ground.Record(slot).EncodeAppearance15()[3] & 63) == request[43],
                "item-drop: request excellent byte survives DS reply, ground slot and client appearance");
            Assert(GoldCount() == initialGold,
                "item-drop: a landed item pre-empts the gold branch (native returns after sub_14034CF90)");
            // 停留/归属两窗 = 1000x 与 500x 同一个 ItemDropTime（sub_14034B160 的 v91/v92）。
            Assert(ground.Meta(slot).ExpireAtMs - ground.Meta(slot).LootUnlockAtMs == 500u * (uint)config.ItemDropTime,
                $"item-drop: ground windows follow ItemDropTime={config.ItemDropTime}, not the assumption-level 60s");

            Assert(ground.Record(slot).Raw.Slice(255, 5).SequenceEqual(request.AsSpan(49, 5)),
                "socket options survive DS reply into the ground record");
            Assert(ground.Record(slot).Flag226 == request[46], "Set byte survives request/reply/ground record");
            if (forceSet)
            {
                Console.WriteLine("INTEGRATION map-set-drop PASSED: million-rate gate, independent pool, row2, DropType21, Set byte landing");
                return;
            }
            // 第二次击杀：上一笔已完成 ⇒ 允许再发一笔（链路可重复）。
            long requested = host.MonsterItemDropsRequested;
            Assert(requested == 1, $"item-drop: exactly one create was requested so far (got {requested})");
            host.SettleMonsterDeath(Death(2));
            byte[] second = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(second.Length == 80 && second[74] == ItemSerialProtocol.DropTypeMonsterOrdinary
                && host.MonsterItemDropsRequested == 2,
                "item-drop: a later kill issues its own create once the previous one completed");

            // 在途未回 ⇒ 每会话单飞门（07 无 nonce）吞掉这一笔，并回落到金币支。
            host.SettleMonsterDeath(Death(3));
            await Task.Delay(150, cancellation.Token).ConfigureAwait(false);
            Assert(host.MonsterItemDropsRequested == 2,
                "item-drop: a second kill while a create is in flight cannot open another one");
            Assert(GoldCount() == initialGold + 1,
                "item-drop: a throttled ordinary drop falls through to the gold branch");
            Console.WriteLine($"INTEGRATION item-drop (excellent={forceExcellent},socket={forceSocket}) PASSED: pool draw, 07/00 DropType 30, owned ground landing, gold pre-emption, single-flight throttle");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 0x19 技能攻击端到端（socket）：两名真登录玩家，A 打 B。断言全链 —— 门链过 →
    /// <c>InitDamage</c>（Physi 掷点）→ Lua <c>SkillDamageProc</c> → 角色率链 → SD/HP 落点 →
    /// <c>C3 09 19</c> / <c>C1 24 F3</c> / <c>C1 18 37</c> → Mana 扣除。
    /// 技能记录用台架注入（<see cref="CombatPipeline.SkillRecordField"/>/<c>SkillRadio</c>），
    /// 不依赖具体 Skill.xml 行；技能号取 2999（脚本三表都不命中 ⇒ <c>SkillDamageProc</c> 原样返回 InitDamage）。
    /// </summary>
    internal static async Task RunSkillAttackSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "skill-attack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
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
            EnableMonsterSimulation = false,
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        Func<int, int, int>? savedRecord = CombatPipeline.SkillRecordField;
        Func<int, int>? savedRadio = CombatPipeline.SkillRadio;
        try
        {
            await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
            await using FakeClient attacker = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            await using FakeClient target = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession attackerSession) = await LoginAndSelectAsync(host, attacker, "skill_atk", "SkillHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession targetSession) = await LoginAndSelectAsync(host, target, "skill_tgt", "SkillPeer",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            GameObject attackerObject = host.ResolveUserObject(attackerSession)
                ?? throw new InvalidOperationException("skill-attack: attacker object missing");
            GameObject targetObject = host.ResolveUserObject(targetSession)
                ?? throw new InvalidOperationException("skill-attack: target object missing");

            const int map = 3, ax = 20, ay = 20, tx = 21, ty = 20;
            void Place(ClientSession session, GameObject go, int x, int y)
            {
                session.Attributes!.MapNumber = map;
                session.Attributes.PositionX = x; session.Attributes.PositionY = y;
                session.MapNumber = map;
                go.TrySet("Type", 1);
                go.TrySet("Map", (ushort)map); go.TrySet("X", (short)x); go.TrySet("Y", (short)y);
            }
            Place(attackerSession, attackerObject, ax, ay);
            Place(targetSession, targetObject, tx, ty);
            attackerObject.TrySet("Life", 1000f);
            attackerObject.TrySet("Mana", 100f);
            attackerObject.TrySet("PhysiDamageMin", 100);
            attackerObject.TrySet("PhysiDamageMax", 120);
            targetObject.TrySet("Life", 1000f);
            targetObject.TrySet("Shield", 0);

            // 台架技能记录：自索引有效、Mana 10、Range 5（HitJudge 半径）、DK 职业位 = 1。
            CombatPipeline.SkillRecordField = (_, offset) => offset switch
            {
                0 => 1,
                264 => 10,
                272 => 5,
                344 + 4 * 1 => 1,
                _ => 0,
            };
            CombatPipeline.SkillRadio = _ => 5;
            SkillAttackProtocol.ResetCounters();

            const int skill = 2999;
            byte[] cg =
            [
                0xC1, 0x07, SkillAttackProtocol.CgSkillAttack,
                (byte)(targetSession.Id >> 8), (byte)(skill >> 8), (byte)targetSession.Id, (byte)(skill & 0xFF),
            ];
            await attacker.SendAsync(cg, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);
            Assert(SkillAttackProtocol.SkillAttackFramesParsed == 1,
                "skill-attack: 0x19 必须进入 HandleSkillAttack" +
                $"（parsed={SkillAttackProtocol.SkillAttackFramesParsed}, " +
                $"gatePassed={SkillAttackProtocol.SkillAttackGatePassed}, " +
                $"gateRejected={SkillAttackProtocol.SkillAttackGateRejected}, " +
                $"applied={SkillAttackProtocol.SkillAttackDamageApplied}, " +
                $"skipped={SkillAttackProtocol.SkillAttackDamageSkipped}, state={attackerSession.State}）");

            byte[][] attackerFrames = await ReadFramesAsync(attacker.Stream, cancellation.Token,
                (0xC3, 0x09, 0x19, 9), (0xC1, 0x24, 0xF3, 36)).ConfigureAwait(false);
            byte[] anim = attackerFrames[0];
            byte[] dmgAttacker = attackerFrames[1];
            Assert(anim[2] == SkillAttackProtocol.CgSkillAttack
                && ((anim[4] << 8) | anim[3]) == attackerSession.Id
                && ((anim[6] << 8) | anim[5]) == skill
                && (anim[7] & 0x7F) == (targetSession.Id >> 8) && anim[8] == (byte)targetSession.Id,
                $"skill-attack: C3 09 19 动画帧（施法者 {attackerSession.Id}/技能 {skill}/目标 {targetSession.Id}）");

            byte[][] targetFrames = await ReadFramesAsync(target.Stream, cancellation.Token,
                (0xC1, 0x24, 0xF3, 36), (0xC1, 0x18, 0x37, 24)).ConfigureAwait(false);
            byte[] dmgTarget = targetFrames[0];
            byte[] sync = targetFrames[1];
            Assert(dmgAttacker.AsSpan().SequenceEqual(dmgTarget),
                "skill-attack: C1 24 F3 对施法者与目标逐字节一致");
            Assert(dmgAttacker[2] == 0xF3 && ((dmgAttacker[3] << 8) | dmgAttacker[4]) == targetSession.Id,
                "skill-attack: C1 24 F3 目标 idx 高/低");
            int lifeAfter = BinaryPrimitives.ReadInt32LittleEndian(dmgAttacker.AsSpan(20));
            Assert(lifeAfter is > 0 and < 1000, $"skill-attack: 目标 HP 实际下降（1000 → {lifeAfter}）");
            Assert(Convert.ToInt32(ReadProp(targetObject, "Life")) == lifeAfter,
                "skill-attack: 帧内 HP == 权威对象 HP");
            Assert(sync[3] == 0xFF
                && BinaryPrimitives.ReadInt32LittleEndian(sync.AsSpan(4)) == lifeAfter
                && BinaryPrimitives.ReadInt32LittleEndian(sync.AsSpan(16)) == lifeAfter,
                "skill-attack: C1 18 37 HP 同步与伤害帧一致（发给目标自己）");

            Assert(SkillAttackProtocol.SkillAttackGatePassed == 1
                && SkillAttackProtocol.SkillAttackDamageApplied == 1
                && SkillAttackProtocol.SkillAttackDamageSkipped == 0,
                "skill-attack: 门链过 1 次、伤害落地 1 次、跳过 0 次" +
                $"（gate={SkillAttackProtocol.SkillAttackGatePassed}, " +
                $"applied={SkillAttackProtocol.SkillAttackDamageApplied}, " +
                $"skipped={SkillAttackProtocol.SkillAttackDamageSkipped}）");
            Assert(Math.Abs(Convert.ToSingle(ReadProp(attackerObject, "Mana")) - 90f) < 0.01f,
                $"skill-attack: Mana 100−10=90（实得 {ReadProp(attackerObject, "Mana")}）");
            // ═════════════════════════════════════════════════════════════
            // ★ 2026-10-30 G-06 接线：0x1E（持续技能攻击）与 0x4A（狂战士）
            //   旧状态：0x1E 连 case 都没有（走 default「未取证」），0x4A 只打一条日志连技能号都没解。
            // ═════════════════════════════════════════════════════════════
            // ① 帧层先把两个「拆在两处的技能号」钉死 —— 三个码三种读法，抄错字段全族错位：
            //    0x1B = 大端连续 [3..4] · 0x1E = [7]<<8 | [12] · 0x4A = [4]<<8 | [6]
            Assert(SkillAttackProtocol.TryParseDurationSkillAttack(
                        new byte[] { 0xC1, 0x0D, 0x1E, 0, 0, 0, 0, 0x0F, 0, 0, 0, 0, 0xF3 }, out int dur1e)
                    && dur1e == 0x0FF3,
                $"0x1E 技能号 = pkt[7]<<8 | pkt[12]（sub_140483860 L61）⇒ [7]=0x0F [12]=0xF3 应解出 0x0FF3=4083，实得 {dur1e}");
            Assert(SkillAttackProtocol.TryParseRageFighterSkillAttack(
                        new byte[] { 0xC1, 0x07, 0x4A, 0, 0x12, 0, 0x34 }, out int rage4a)
                    && rage4a == 0x1234,
                $"0x4A 技能号 = pkt[4]<<8 | pkt[6]（sub_140483CF0 L27）⇒ [4]=0x12 [6]=0x34 应解出 0x1234，实得 {rage4a}");
            Assert(!SkillAttackProtocol.TryParseDurationSkillAttack(
                        new byte[] { 0xC1, 0x0C, 0x1E, 0, 0, 0, 0, 0x0F, 0, 0, 0, 0 }, out _),
                "0x1E 帧长 12 摸不到 [12] ⇒ 必须拒（不猜低字节）");
            Assert(!SkillAttackProtocol.TryParseRageFighterSkillAttack(
                        new byte[] { 0xC1, 0x06, 0x4A, 0, 0x12, 0 }, out _),
                "0x4A 帧长 6 摸不到 [6] ⇒ 必须拒");

            // ② 短帧走真 socket：必须被解析门拒，且**不炸**宿主分发线程
            SkillAttackProtocol.SkillAttackParseFailures = 0;
            await attacker.SendAsync([0xC1, 0x0C, SkillAttackProtocol.CgDurationSkillAttack,
                0, 0, 0, 0, 0x0F, 0, 0, 0, 0], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(SkillAttackProtocol.SkillAttackParseFailures == 1
                    && SkillAttackProtocol.DurationFramesParsed == 0,
                $"0x1E 短帧 ⇒ 只涨 ParseFailures、不涨 DurationFramesParsed（实得 " +
                $"parseFail={SkillAttackProtocol.SkillAttackParseFailures}, parsed={SkillAttackProtocol.DurationFramesParsed}）");

            // ③ 合法帧：必须**被分发进新 handler**（parsed 涨 1），且必须落在原生可证的出口之一
            //    （原生前缀门拒 / 技能表查不到而静默 / 停在未建模数据件）
            //    ——三者都算「走完了原生可证的那一段」
            int stalledBefore = SkillAttackProtocol.DurationStalledOnModel;
            int rejectedBefore = SkillAttackProtocol.DurationGateRejected;
            int unknownBefore = SkillAttackProtocol.DurationSkillUnknown;
            int knownBefore = SkillAttackProtocol.DurationSkillKnown;
            await attacker.SendAsync([0xC1, 0x0D, SkillAttackProtocol.CgDurationSkillAttack,
                0, 0, 0, 0, 0x00, 0, 0, 0, 0, 0x28], cancellation.Token).ConfigureAwait(false);
            await attacker.SendAsync([0xC1, 0x07, SkillAttackProtocol.CgRageFighterSkillAttack,
                0, 0x00, 0, 0x28], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(400, cancellation.Token).ConfigureAwait(false);
            Assert(SkillAttackProtocol.DurationFramesParsed == 1
                    && SkillAttackProtocol.RageFighterFramesParsed == 1,
                "两条码都必须真的被分发进 handler（帧解析计数各涨 1）——" +
                $"实得 0x1E={SkillAttackProtocol.DurationFramesParsed} 0x4A={SkillAttackProtocol.RageFighterFramesParsed}；" +
                "0x1E 此前根本没有 case ⇒ 这一条就是对『未接线』的反证");
            // 每条码都必须<strong>恰好落在一个</strong>原生口径的出口上：前缀门拒 / 技能表落空静默 /
            // 停在未建模数据件。0x1E 走哪一条取决于施法者脚下那格是不是安全区（原生第 4 条）与
            // 技能表里有没有这一招（第八轮起可数据驱动），三条都是原生行为，
            // 但「一个都没走到」或「走重复了」就说明 handler 有洞 ⇒ 用等式而不是「至少一次」。
            // ★ 口径注：DurationSkillKnown 与 DurationStalledOnModel 同涨（命中后停在下一格），
            //   所以它不额外进和；分区是 gateRejected ⊎ unknown ⊎ stalled。
            Assert(SkillAttackProtocol.DurationStalledOnModel - stalledBefore
                        + SkillAttackProtocol.DurationGateRejected - rejectedBefore
                        + SkillAttackProtocol.DurationSkillUnknown - unknownBefore
                    == 1,
                $"0x1E 必须恰好落一个出口（gateRejected={SkillAttackProtocol.DurationGateRejected}, " +
                $"stalled={SkillAttackProtocol.DurationStalledOnModel}, " +
                $"skillUnknown={SkillAttackProtocol.DurationSkillUnknown}, " +
                $"skillKnown={SkillAttackProtocol.DurationSkillKnown - knownBefore}）");
            Assert(SkillAttackProtocol.RageFighterStalledOnModel
                        + SkillAttackProtocol.RageFighterGateRejected
                    == SkillAttackProtocol.RageFighterFramesParsed,
                $"0x4A 每个解析成功的帧都必须恰好落一个出口（stalled={SkillAttackProtocol.RageFighterStalledOnModel}, " +
                $"gateRejected={SkillAttackProtocol.RageFighterGateRejected}, parsed={SkillAttackProtocol.RageFighterFramesParsed}）");
            // ═════════════════════════════════════════════════════════════
            // ★ 2026-10-30 0x1B 技能取消：第三参是 **Effect Index**（+288），不是时长。
            //   第五刀起这一步真的按 sub_140353530 摘效果。
            // ═════════════════════════════════════════════════════════════
            Assert(SkillAttackProtocol.TryParseSkillCancel(
                        new byte[] { 0xC1, 0x05, 0x1B, 0x0F, 0xF3 }, out int cancelRaw)
                    && cancelRaw == 0x0FF3,
                $"0x1B 技能号 = pkt[4] | (pkt[3] << 8)（sub_140483C60 L13）⇒ [3]=0x0F [4]=0xF3 应解出 0x0FF3，实得 {cancelRaw}");

            Assert(SkillAttackProtocol.ResolveCancelEffectIndex(40,
                        (s, o) => o == SkillAttackProtocol.SkillRecordIdOffset ? 40 : 12345) == 12345u,
                "记录自号合法 ⇒ 时长取 +288 原值（12345 这种 > 0xBB7 的值也照取 —— 原生不判它）");
            Assert(SkillAttackProtocol.ResolveCancelEffectIndex(40,
                        (s, o) => o == SkillAttackProtocol.SkillRecordIdOffset ? 0x0BB7 : 7) == 7u,
                "自号 = 0xBB7（边界）⇒ 仍然有效");
            Assert(SkillAttackProtocol.ResolveCancelEffectIndex(40,
                        (s, o) => o == SkillAttackProtocol.SkillRecordIdOffset ? 0x0BB8 : 7)
                    == SkillAttackProtocol.EffectIndexSentinel,
                "自号 = 0xBB8 ⇒ 这条记录不是该技能号的 ⇒ 哨兵（旧实现判的是 +288，这条会红）");
            // 0x1B 的 12 位字段能编码到 0x0FFF，但 ≥0x0BB8 一律无效 —— 上面那条解析金标就是 0x0FF3=4083，
            // 它在这条判据下必须取哨兵（别把「能解出来」误当「有效」）。
            Assert(SkillAttackProtocol.ResolveCancelEffectIndex(0x0FF3, (s, o) => 1)
                    == SkillAttackProtocol.EffectIndexSentinel,
                "0x0FF3=4083 ≥ 0x0BB8 ⇒ 即使记录表完好也取哨兵");
            Assert(SkillAttackProtocol.ResolveCancelEffectIndex(3000, (s, o) => 0)
                    == SkillAttackProtocol.EffectIndexSentinel
                    && SkillAttackProtocol.ResolveCancelEffectIndex(-1, (s, o) => 0)
                    == SkillAttackProtocol.EffectIndexSentinel,
                "技能号 ≥3000 或负数 ⇒ 哨兵（(uint) 比较，负数不会被漏掉）");
            Assert(SkillAttackProtocol.ResolveCancelEffectIndex(10, null) == SkillAttackProtocol.EffectIndexSentinel,
                "本仓没有技能记录表 ⇒ 哨兵（fail-closed 同形：原生那条表恒在）");

            // 真 socket：0x1B 必须分发进新 handler，且恰好落一个出口；Effect Index = 0（台架记录 +288 默认 0）
            // ⇒ 先在施法者身上挂 effect 0，摘除腿必须真的把它摘掉。
            Assert(attackerObject.TryAddEffect(0, 0, 1, 1, 2, 3, 4, 5, 6),
                "0x1B: 夹具 effect 0 挂到施法者对象上");
            Assert(attackerObject.CheckEffect(0), "0x1B: 挂上后 CheckEffect(0) = true");
            int cancelStalledBefore = SkillAttackProtocol.CancelEffectLegReached;
            int cancelRejectedBefore = SkillAttackProtocol.CancelGateRejected;
            int cancelSentinelBefore = SkillAttackProtocol.CancelSentinelEffectIndexes;
            int cancelRemovedBefore = SkillAttackProtocol.CancelEffectsRemoved;
            int cancelMissingBefore = SkillAttackProtocol.CancelEffectNotPresent;
            int cancelFramesSkippedBefore = SkillAttackProtocol.CancelEffectFramesSkipped;
            await attacker.SendAsync([0xC1, 0x05, SkillAttackProtocol.CgSkillCancel, 0x00, 0x28],
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(SkillAttackProtocol.CancelFramesParsed == 1,
                $"0x1B 必须进入 HandleSkillCancel（parsed={SkillAttackProtocol.CancelFramesParsed}）");
            Assert(SkillAttackProtocol.CancelEffectLegReached - cancelStalledBefore
                        + SkillAttackProtocol.CancelGateRejected - cancelRejectedBefore == 1,
                "0x1B 必须恰好落一个出口 —— " +
                $"effectLeg={SkillAttackProtocol.CancelEffectLegReached} rejected={SkillAttackProtocol.CancelGateRejected}");
            Assert(SkillAttackProtocol.CancelSentinelEffectIndexes == cancelSentinelBefore,
                "台架注入的记录自号 = 1 ⇒ 不该取到 Index 哨兵，实得 " + SkillAttackProtocol.CancelSentinelEffectIndexes);
            Assert(SkillAttackProtocol.CancelEffectsRemoved - cancelRemovedBefore == 1
                    && SkillAttackProtocol.CancelEffectNotPresent == cancelMissingBefore
                    && !attackerObject.CheckEffect(0),
                "★ 0x1B 摘除腿必须真的生效：effect 0 从对象上消失、removed +1、notPresent 不变 —— " +
                $"removed={SkillAttackProtocol.CancelEffectsRemoved} missing={SkillAttackProtocol.CancelEffectNotPresent} " +
                $"check={attackerObject.CheckEffect(0)}");
            Assert(SkillAttackProtocol.CancelEffectFramesSkipped - cancelFramesSkippedBefore == 1,
                "781 行 per-class Buff 帧仍未建模 ⇒ 只摘不发明（差额记账）");

            // 门序反证：+30 CloseCount > 0 ⇒ 必须在**本 handler** 的前缀门被拒（不进「取时长」那一步）。
            //    ⚠ 别用 obj+128=2 来做这条：那个字段同时喂会话五重门（CanActInGame），
            //    帧会先被外面挡掉、根本到不了 handler —— 实测过一次（parsed 停在 1、prefix 0）。
            attackerObject.TrySet("CloseCount", "1");   // 该列在本仓是字符串形态（SelfTest 同款）
            await attacker.SendAsync([0xC1, 0x05, SkillAttackProtocol.CgSkillCancel, 0x00, 0x29],
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(SkillAttackProtocol.CancelFramesParsed == 2
                    && SkillAttackProtocol.CancelGateRejected - cancelRejectedBefore == 1,
                "0x1B obj+30 CloseCount > 0 ⇒ 前缀门拒（parsed/prefix 实得 " +
                $"{SkillAttackProtocol.CancelFramesParsed}/{SkillAttackProtocol.CancelGateRejected}）");
            attackerObject.TrySet("CloseCount", "0");

            // ═════════════════════════════════════════════════════════════
            // ★ 2026-10-30 0x59 子码族：/03 = PlayGuide 确认（sub_1404160F0，25 行）
            //   两个字段 4064/4066 本仓早有、此前零读写；开关由 PlayGuide XML 置位（部署树无该件 ⇒ 关）。
            // ═════════════════════════════════════════════════════════════
            PlayGuideProtocol.ResetCounters();
            PlayGuideProtocol.Enabled = false;
            attackerObject.TrySet("PlayGuideLevel", (ushort)3);
            attackerObject.TrySet("PlayGuideCheck", false);
            await attacker.SendAsync([0xC1, 0x06, SkillAttackProtocol.CgSkillActionError,
                PlayGuideProtocol.SubGuideConfirm, 0x03, 0x00], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(PlayGuideProtocol.FramesParsed == 1 && PlayGuideProtocol.ConfirmParsed == 1
                    && PlayGuideProtocol.ConfirmIgnored == 1 && PlayGuideProtocol.ConfirmApplied == 0,
                "0x59/03 开关关 ⇒ 帧要进 handler、等级要解析出来，但一个字都不写（原生同形）——" +
                $"实得 frames={PlayGuideProtocol.FramesParsed} parsed={PlayGuideProtocol.ConfirmParsed} " +
                $"ignored={PlayGuideProtocol.ConfirmIgnored} applied={PlayGuideProtocol.ConfirmApplied}");
            Assert(!(attackerObject.TryGet("PlayGuideCheck", out object? guideBefore) && guideBefore is true),
                "0x59/03 开关关 ⇒ PlayGuideCheck(+4066) 必须还是假（不许「先写好再说」）");

            PlayGuideProtocol.Enabled = true;
            await attacker.SendAsync([0xC1, 0x06, SkillAttackProtocol.CgSkillActionError,
                PlayGuideProtocol.SubGuideConfirm, 0x03, 0x00], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(PlayGuideProtocol.ConfirmApplied == 1
                    && attackerObject.TryGet("PlayGuideCheck", out object? guideAfter) && guideAfter is true,
                "0x59/03 开关开 + 回显等级 == PlayGuideLevel(3) ⇒ 必须把 +4066 置 1（本仓这对字段的第一次生产写）");

            await attacker.SendAsync([0xC1, 0x06, SkillAttackProtocol.CgSkillActionError,
                PlayGuideProtocol.SubGuideConfirm, 0x04, 0x00], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(PlayGuideProtocol.ConfirmApplied == 1 && PlayGuideProtocol.ConfirmIgnored == 2,
                "0x59/03 回显等级 4 ≠ obj+4064(3) ⇒ 不许再写（原生是等号判据，不是 ≥）——" +
                $"实得 applied={PlayGuideProtocol.ConfirmApplied} ignored={PlayGuideProtocol.ConfirmIgnored}");

            await attacker.SendAsync([0xC1, 0x05, SkillAttackProtocol.CgSkillActionError, 0x09, 0x00],
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(PlayGuideProtocol.UnknownSubCodes == 1,
                "0x59/09 不在原生三支里 ⇒ 走 [PackUnk] 那一格，实得 " + PlayGuideProtocol.UnknownSubCodes);

            PlayGuideProtocol.Enabled = false;

            // ═════════════════════════════════════════════════════════════
            // ★ 2026-10-30 0x59/04 收藏传送点（sub_1403041C0）：请求侧全接，回程 DS 帧未拆
            // ═════════════════════════════════════════════════════════════
            FavoriteWarpProtocol.ResetCounters();
            var list = attackerSession.FavoriteWarpList;
            int applied = FavoriteWarpProtocol.Apply(list,
                [10, 11, 10], [1, 2, 3], out int invalidRows);
            Assert(applied == 2 && invalidRows == 0
                    && list.Gates[0] == 10 && list.Warps[0] == 1
                    && list.Gates[1] == 11 && list.Warps[1] == 2
                    && list.Gates[2] == -1,
                "收藏表：第三条与第一条**同门号** ⇒ 去重跳过（原生按 gate 或 warp 任一相同即跳），" +
                $"实得 applied={applied} invalid={invalidRows} 表={string.Join(",", list.Gates)}/{string.Join(",", list.Warps)}");
            int dupByWarp = FavoriteWarpProtocol.Apply(list, [20, 21], [4, 4], out _);
            Assert(dupByWarp == 1 && list.Gates[1] == -1,
                "收藏表：第二条与第一条**同传送点行号** ⇒ 同样跳过，实得 " + dupByWarp);
            int badRow = FavoriteWarpProtocol.Apply(list, [30], [100], out int invalid2);
            Assert(badRow == 0 && invalid2 == 1 && list.IsEmpty,
                $"收藏表：行号 100 ≥ 0x64 ⇒ 无效（Gate Not Have Info），实得 applied={badRow} invalid={invalid2}");

            // 真 socket：2 条合法 ⇒ 落 2 条、停在 DS 帧；6 条 ⇒ 整包不落（表保持上一次）
            FavoriteWarpProtocol.ResetCounters();
            byte[] twoWarps =
            [
                0xC1, 0x10, SkillAttackProtocol.CgSkillActionError, FavoriteWarpProtocol.SubFavoriteWarpList,
                0x02, 0x00, 0x00, 0x00,          // count = 2
                0x0A, 0x00, 0x01, 0x00,          // (gate 10, warp 1)
                0x0B, 0x00, 0x02, 0x00,          // (gate 11, warp 2)
            ];
            await attacker.SendAsync(twoWarps, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(FavoriteWarpProtocol.FramesParsed == 1 && FavoriteWarpProtocol.EntriesApplied == 2
                    && FavoriteWarpProtocol.StalledOnModel == 1
                    && list.Gates[0] == 10 && list.Warps[1] == 2,
                "0x59/04 两条合法 ⇒ 落 2 条并停在 DS 保存帧 —— " +
                $"frames={FavoriteWarpProtocol.FramesParsed} applied={FavoriteWarpProtocol.EntriesApplied} " +
                $"stalled={FavoriteWarpProtocol.StalledOnModel}");

            byte[] sixWarps =
            [
                0xC1, 0x1C, SkillAttackProtocol.CgSkillActionError, FavoriteWarpProtocol.SubFavoriteWarpList,
                0x06, 0x00, 0x00, 0x00,
                0x01, 0x00, 0x01, 0x00, 0x02, 0x00, 0x02, 0x00, 0x03, 0x00, 0x03, 0x00,
                0x04, 0x00, 0x04, 0x00, 0x05, 0x00, 0x05, 0x00,
            ];
            await attacker.SendAsync(sixWarps, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(FavoriteWarpProtocol.CountOverLimit == 1
                    && FavoriteWarpProtocol.EntriesApplied == 2
                    && list.Gates[0] == 10,
                "0x59/04 计数 6 > 5 ⇒ 整包不落（表仍是上一次的 10/1），实得 overLimit=" +
                $"{FavoriteWarpProtocol.CountOverLimit} applied={FavoriteWarpProtocol.EntriesApplied}");

            // 一条无效行 + 一条合法 ⇒ 只落合法的那条
            FavoriteWarpProtocol.ResetCounters();
            byte[] mixedWarps =
            [
                0xC1, 0x10, SkillAttackProtocol.CgSkillActionError, FavoriteWarpProtocol.SubFavoriteWarpList,
                0x02, 0x00, 0x00, 0x00,
                0x14, 0x00, 0x64, 0x00,          // (gate 20, warp 100) ← 行号越界
                0x15, 0x00, 0x05, 0x00,          // (gate 21, warp 5)
            ];
            await attacker.SendAsync(mixedWarps, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(FavoriteWarpProtocol.InvalidGates == 1 && FavoriteWarpProtocol.EntriesApplied == 1
                    && list.Gates[1] == 21 && list.Gates[0] == -1,
                "0x59/04 第 0 条行号越界 ⇒ 跳过并记账；第 1 条落进**第 1 槽**（原生按下标写，不找空槽）—— " +
                $"实得 invalid={FavoriteWarpProtocol.InvalidGates} applied={FavoriteWarpProtocol.EntriesApplied} " +
                $"表={string.Join(",", list.Gates)}");

            // ═════════════════════════════════════════════════════════════
            // ★ 2026-10-30 支持型公式数值金标：SkillManaShield（脚本 :318-352）
            //   10 + Dex/50 + En/200（封顶 50），再乘「目标职业率/100」（本脚本 17 个职业全是 100），
            //   时长 = 60 + En/40。master 三档本仓无大师技能 ⇒ 0。
            // ═════════════════════════════════════════════════════════════
            Assert(host.SkillCalcReady && host.SkillCalcSupportCallable == SkillDamageCalcHost.SupportEntries.Length,
                $"支持型公式得先可用（ready={host.SkillCalcReady}, callable={host.SkillCalcSupportCallable}）");

            attackerObject.TrySet("Dexterity", 1000);
            attackerObject.TrySet("AddDexterity", 0);
            attackerObject.TrySet("Energy", 400);
            attackerObject.TrySet("AddEnergy", 0);
            Assert(SkillDamageCalcHost.TryComputeSupport(host.LuaInterp!, "SkillManaShield",
                        (int)attackerSession.Id, (int)attackerSession.Id, 0, 0, out double[] shield)
                    && shield.Length == 3,
                $"ManaShield 应返回 3 个数，实得 {shield.Length}");
            Assert(Math.Abs(shield[0] - 32.0) < 1e-6 && Math.Abs(shield[1]) < 1e-6
                    && Math.Abs(shield[2] - 70.0) < 1e-6,
                $"ManaShield(Dex=1000, En=400)：value1=10+20+2=32、value2=0、count=60+10=70 —— " +
                $"实得 {shield[0]}/{shield[1]}/{shield[2]}");

            attackerObject.TrySet("Dexterity", 10000);
            attackerObject.TrySet("Energy", 4000);
            Assert(SkillDamageCalcHost.TryComputeSupport(host.LuaInterp!, "SkillManaShield",
                        (int)attackerSession.Id, (int)attackerSession.Id, 0, 0, out double[] capped)
                    && Math.Abs(capped[0] - 50.0) < 1e-6 && Math.Abs(capped[2] - 160.0) < 1e-6,
                $"ManaShield(Dex=10000, En=4000)：rate 封顶 50、count=60+100=160 —— " +
                $"实得 {capped[0]}/{capped[2]}（若 rate 超过 50 说明 MAX_RATE 被当成缩放而不是封顶）");

            // 目标不可解析 ⇒ 脚本自己早退 `return 0, 0, 0`（原样透传，不改判）
            Assert(SkillDamageCalcHost.TryComputeSupport(host.LuaInterp!, "SkillManaShield",
                        (int)attackerSession.Id, 25999, 0, 0, out double[] noTarget)
                    && noTarget.Length == 3 && noTarget[0] == 0 && noTarget[2] == 0,
                "ManaShield 目标 25999（空槽）⇒ 脚本早退 0/0/0，宿主不得替它算");

            // ═════════════════════════════════════════════════════════════
            // ★ 2026-10-30 0x19 支持型分支：施放 ⇒ 会话上出现脚本算出的记录，且**不掉血**。
            //   记录只存不应用（effect 引擎缺）；这条钉的是「门 → 分派 → 公式 → 记录 → 扣蓝」这一整段。
            // ═════════════════════════════════════════════════════════════
            // 恢复 GameServerHost 初始化时安装的生产 reader。Mana Shield 的 Skill.xml 行
            // 是 Index=16 / Mana=70 / RequireEnergy=408 / DW=1；分派键是 CSkill.skillIndex=16，
            // 不是把 Skill.xml Effect=4 误当成 Record+10。
            CombatPipeline.SkillRecordField = savedRecord;
            Assert(savedRecord == (Func<int, int, int>)GameObjectSkillRecordTable.ReadField
                   && savedRecord!(16, CombatPipeline.RecordSelfIndex) == 16
                   && savedRecord!(16, CombatPipeline.RecordManaCost) == 70
                   && savedRecord(16, CombatPipeline.RecordRequireEnergy) == 408,
                "support regression uses GameServerHost's real Skill.xml reader and Mana Shield row");
            CombatPipeline.SkillRadio = _ => 5;
            SupportSkillBuffs.ResetCounters();
            attackerSession.ActiveSupportBuff = null;
            // The shared fake character-select reply defaults to BK (DBClass=0x10), but the
            // production Mana Shield row is DW-only. Model a legitimate DW character for this cast.
            attackerSession.Attributes!.DBClass = 0;
            attackerSession.Attributes.Class = 0;
            attackerObject.TrySet("DBClass", 0);
            attackerObject.TrySet("Class", 0);
            attackerSession.Attributes!.Level = 100;
            attackerObject.TrySet("Level", 100);
            attackerObject.TrySet("Dexterity", 1000);
            attackerObject.TrySet("Energy", 500);
            // Mana Shield's real Skill.xml row costs 22 BP. CheckSkillBP uses obj+320 BP,
            // so the socket fixture must provide a valid BP pool as well as Mana/Energy.
            attackerObject.TrySet("BP", 100);
            float manaBeforeSupport = Convert.ToSingle(ReadProp(attackerObject, "Mana"));
            int lifeBeforeSupport = Convert.ToInt32(ReadProp(attackerObject, "Life"));

            byte[] supportCast =
            [
                0xC1, 0x07, SkillAttackProtocol.CgSkillAttack,
                (byte)(attackerSession.Id >> 8), 0x00, (byte)attackerSession.Id, 0x10,   // 技能 16 = 0x0010
            ];
            await attacker.SendAsync(supportCast, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);

            Assert(SupportSkillBuffs.Recognized == 1 && SupportSkillBuffs.Applied == 1
                    && SupportSkillBuffs.ComputeFailed == 0,
                "0x19 效果号 16 应识别为支持型并算出数值 —— " +
                $"实得 recognized={SupportSkillBuffs.Recognized} applied={SupportSkillBuffs.Applied} " +
                $"failed={SupportSkillBuffs.ComputeFailed}");
            Assert(attackerSession.ActiveSupportBuff is { } supportBuff
                    && supportBuff.SkillIndex == 16 && supportBuff.LuaName == "SkillManaShield"
                    && Math.Abs(supportBuff.Value1 - 32.5) < 1e-6
                    && Math.Abs(supportBuff.Count - 72.5) < 1e-6,
                "支持型记录应为 技能索引16 / SkillManaShield / v1=32.5 / count=72.5 —— " +
                $"实得 {attackerSession.ActiveSupportBuff?.SkillIndex}/{attackerSession.ActiveSupportBuff?.LuaName}/" +
                $"{attackerSession.ActiveSupportBuff?.Value1}/{attackerSession.ActiveSupportBuff?.Count}");
            Assert(Convert.ToInt32(ReadProp(attackerObject, "Life")) == lifeBeforeSupport,
                "支持型技能**不得**走伤害支（自己不该掉血）—— " +
                $"Life {lifeBeforeSupport} → {ReadProp(attackerObject, "Life")}");
            Assert(Math.Abs(Convert.ToSingle(ReadProp(attackerObject, "Mana")) - (manaBeforeSupport - 70f)) < 0.01f,
                $"支持型技能按真实 Skill.xml 行扣 Mana=70 —— 实得 {ReadProp(attackerObject, "Mana")}（前 {manaBeforeSupport}）");

            // ★ 2026-10-30 第五刀：自施法的 effect 应用腿（sub_140469CC0 的实参序 + sub_140353530）。
            int supportEffectIndex = savedRecord!(16, SkillAttackProtocol.SkillRecordEffectIndexOffset);
            Assert(supportEffectIndex is >= 0 and <= 0x1F3,
                $"Skill.xml 的 16 号行 +288 必须是合法 Effect Index（实得 {supportEffectIndex}）");
            Assert(SupportSkillBuffs.EffectApplied == 1
                    && attackerObject.CheckEffect(supportEffectIndex),
                "★ 自施法支持技能必须把 effect 真写进对象表（obj+1968/1960）—— " +
                $"applied={SupportSkillBuffs.EffectApplied} check={attackerObject.CheckEffect(supportEffectIndex)}");

            // ★ 非自施法 ⇒ 应用门（+704 公会信息 / +732 归属 / 决斗链）未建模 ⇒ 绝不往别人身上加。
            attackerObject.TrySet("Mana", 100f);
            int supportEffectAppliedBefore = SupportSkillBuffs.EffectApplied;
            byte[] supportOnOther =
            [
                0xC1, 0x07, SkillAttackProtocol.CgSkillAttack,
                (byte)(targetSession.Id >> 8), 0x00, (byte)targetSession.Id, 0x10,
            ];
            await attacker.SendAsync(supportOnOther, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);
            Assert(SupportSkillBuffs.Recognized == 2 && SupportSkillBuffs.Applied == 2
                    && SupportSkillBuffs.EffectApplySkippedNonSelf == 1
                    && SupportSkillBuffs.EffectApplied == supportEffectAppliedBefore
                    && !targetObject.CheckEffect(supportEffectIndex),
                "★ 支持技能打别人时必须停在应用门前（不把 effect 加到目标身上）—— " +
                $"recognized={SupportSkillBuffs.Recognized} applied={SupportSkillBuffs.Applied} " +
                $"nonSelf={SupportSkillBuffs.EffectApplySkippedNonSelf} " +
                $"effectApplied={SupportSkillBuffs.EffectApplied} targetCheck={targetObject.CheckEffect(supportEffectIndex)}");

            // ★ 2026-10-30 第五刀：玩家击杀玩家 ⇒ Lua CharacterDeathPenalty(死者, 击杀者) 真的被调用。
            //   S21 脚本三把惩罚开关（drop/exp/zen）全 0 ⇒ 返回 0；这条钉「被调用 + 实参序 + fail-closed」。
            //   ⚠ 此处前面的支持型支把 reader 恢复成了生产表，而 2999 在生产表里没有行 ⇒ 释放门链会卡 Mana；
            //     致命一击这一段重新注入台架记录（与首次伤害腿同一形），打完由 finally 还原。
            //     施法者已被支持型支改成 DW（DBClass=0）⇒ 职业位必须覆盖 class 0（344）而不只是 BK（348）。
            CombatPipeline.SkillRecordField = (_, offset) => offset switch
            {
                0 => 1,
                264 => 10,
                272 => 5,
                344 => 1,
                344 + 4 * 1 => 1,
                _ => 0,
            };
            CombatPipeline.SkillRadio = _ => 5;
            // 支持型支把施法者改成 DW 了；致命一击要回到 BK 的物理伤害腿（型 3 对 DW 恒 0）。
            attackerSession.Attributes!.DBClass = 0x10;
            attackerSession.Attributes.Class = 1;
            attackerObject.TrySet("DBClass", 0x10);
            attackerObject.TrySet("Class", 1);
            // Capture the actual arguments at the production Lua boundary, then call
            // the original script to preserve its actual result and side effects.
            int penaltyVictim = -1, penaltyKiller = -1;
            var penaltyGlobals = host.LuaInterp!.Underlying.Globals;
            var originalPenalty = penaltyGlobals.Get("CharacterDeathPenalty");
            host.Lua.Gate.Run(() =>
            {
                penaltyGlobals.Set("CharacterDeathPenalty", MoonSharp.Interpreter.DynValue.NewCallback((_, args) =>
                {
                    penaltyVictim = (int)args[0].Number;
                    penaltyKiller = (int)args[1].Number;
                    return host.LuaInterp.Underlying.Call(originalPenalty, args[0], args[1]);
                }));
                return true;
            });
            LuaInterpreter.ResetDeathPenaltyCounters();
            targetObject.TrySet("Life", 1f);
            targetObject.TrySet("Shield", 0);
            attackerObject.TrySet("Mana", 100f);
            attackerObject.TrySet("BP", 100);
            attackerObject.TrySet("Energy", 500);
            byte[] lethalCast =
            [
                0xC1, 0x07, SkillAttackProtocol.CgSkillAttack,
                (byte)(targetSession.Id >> 8), (byte)(skill >> 8), (byte)targetSession.Id, (byte)(skill & 0xFF),
            ];
            await attacker.SendAsync(lethalCast, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            Assert(LuaInterpreter.DeathPenaltyCalls == 1 && LuaInterpreter.DeathPenaltyFailures == 0
                    && LuaInterpreter.DeathPenaltyZero == 1 && LuaInterpreter.DeathPenaltyNonZero == 0,
                "★ PK 死亡必须调用 CharacterDeathPenalty(死者, 击杀者)：S21 脚本三开关全 0 ⇒ 返回 0、零失败 —— " +
                $"calls={LuaInterpreter.DeathPenaltyCalls} zero={LuaInterpreter.DeathPenaltyZero} " +
                $"nonzero={LuaInterpreter.DeathPenaltyNonZero} failed={LuaInterpreter.DeathPenaltyFailures}");
            Assert(Convert.ToInt32(ReadProp(targetObject, "Life")) <= 0
                    && Convert.ToInt32(ReadProp(targetObject, "State")) == 4,
                "PK 死亡链必须真的落地（Life ≤ 0 / State=4）—— " +
                $"life={ReadProp(targetObject, "Life")} state={ReadProp(targetObject, "State")}");

            Assert(penaltyVictim == targetSession.Id && penaltyKiller == attackerSession.Id,
                $"death penalty Lua arguments must be (victim,killer), got ({penaltyVictim},{penaltyKiller})");
            host.Lua.Gate.Run(() => { penaltyGlobals.Set("CharacterDeathPenalty", originalPenalty); return true; });

            // ★ 决斗门反证（原生 sub_140414D50 第一门）：双向 +1384 交叉相等 ⇒ 不调脚本。
            targetObject.TrySet("Life", 1000f);
            targetObject.TrySet("State", 1u);
            targetObject.TrySet("Live", 1);
            targetObject.TrySet("DieRegen", (byte)0);
            targetSession.DieRegen = 0;
            targetObject.TrySet("DuelUser", attackerSession.Id);
            attackerObject.TrySet("DuelUser", targetSession.Id);
            LuaInterpreter.ResetDeathPenaltyCounters();
            targetObject.TrySet("Life", 1f);
            attackerObject.TrySet("Mana", 100f);
            await attacker.SendAsync(lethalCast, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            Assert(LuaInterpreter.DeathPenaltyCalls == 0 && LuaInterpreter.DeathPenaltyDuelSkips == 1
                    && Convert.ToInt32(ReadProp(targetObject, "Life")) <= 0,
                "★ 决斗对致死必须在原生第一门被跳过（不进 CharacterDeathPenalty）—— " +
                $"calls={LuaInterpreter.DeathPenaltyCalls} duelSkips={LuaInterpreter.DeathPenaltyDuelSkips} " +
                $"life={ReadProp(targetObject, "Life")}");
            attackerObject.TrySet("DuelUser", -1);
            targetObject.TrySet("DuelUser", -1);

            Console.WriteLine("INTEGRATION skill-attack PASSED: gate chain → Physi InitDamage → SD/HP land → C3 09 19 / C1 24 F3 / C1 18 37 → mana cost → 0x1E/0x4A 已分发（帧层 + 六门 + 差额计数）→ 0x1B Effect Index 口径 + sub_140353530 摘除腿真生效 → 支持型自施法落 effect / 非自施法不落 → PK 死亡调 CharacterDeathPenalty → 0x59/03 PlayGuide 确认");
        }
        finally
        {
            CombatPipeline.SkillRecordField = savedRecord;
            CombatPipeline.SkillRadio = savedRadio;
            SkillAttackProtocol.ResetCounters();
            PlayGuideProtocol.ResetCounters();
            PlayGuideProtocol.Enabled = false;
            FavoriteWarpProtocol.ResetCounters();
            SupportSkillBuffs.ResetCounters();
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// G-20 大师经验端到端：选角发 DS <c>0x0D/00</c> → 回包灌入 MasterLevel/Point/Experience →
    /// 击杀结算走大师支并跨阈值升级（<c>C1 06 7E 03</c> 帧）→ 存档时 <c>0x0D/30</c> 回写同一批字段
    /// 与**原始 360B 技能块**（本仓未建模技能槽 ⇒ 必须原样透传，不得清零）。
    /// </summary>
    internal static async Task RunMasterSkillTreeSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "master-skill-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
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
            EnableMonsterSimulation = false,
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "master_test", "MasterHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);

            // ---- ① 选角发出 DS 0x0D/00（424B，CharacterIndex@48）----
            byte[] query = await fakeDs.ReadDevsRequestAsync(cancellation.Token,
                expectedHead: MasterSkillTreeProtocol.Head,
                expectedSub: MasterSkillTreeProtocol.ReadSubHead).ConfigureAwait(false);
            Assert(query.Length == MasterSkillTreeProtocol.FrameLength && query[8] == 0x0D && query[6] == 0x00,
                "master: select sends DS 0x0D/00 424B");
            long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(query.AsSpan(48, 8));
            Assert(characterIndex == 1, "master: query is keyed by CharacterIndex from the select reply");

            // ---- ② 回包灌入：ML=5 / MP=7 / EXP=1234 / blob 全 0xFF ----
            byte[] reply = new byte[MasterSkillTreeProtocol.FrameLength];
            reply[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), MasterSkillTreeProtocol.FrameLength);
            reply[5] = 0xF9; reply[6] = 0x00; reply[8] = 0x0D;
            query.AsSpan(10, 33).CopyTo(reply.AsSpan(10)); // DS 回显 [10..42]
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(44, 4), 5);
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(48, 4), 7);
            BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(56, 8), 1234);
            reply.AsSpan(64, 360).Fill(0xFF);
            await fakeDs.SendRawReplyAsync(reply, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.IsMasterSkillTreeLoaded(session), cancellation.Token).ConfigureAwait(false);

            CharacterAttributes attrs = session.Attributes
                ?? throw new InvalidOperationException("master: attributes missing");
            Assert(attrs.MasterLevel == 5 && attrs.MasterPoint == 7 && attrs.MasterExperience == 1234,
                $"master: 0x0D/00 三值灌入属性（实得 {attrs.MasterLevel}/{attrs.MasterPoint}/{attrs.MasterExperience}）");
            GameObject entity = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("master: selected object missing");
            Assert(Convert.ToInt32(ReadProp(entity, "MasterLevel")) == 5
                && Convert.ToInt32(ReadProp(entity, "MasterPoint")) == 7
                && Convert.ToInt64(ReadProp(entity, "MasterExperience")) == 1234,
                "master: GameObject +1924/+1928/+1932 与属性同步");

            // ---- ③ 击杀一条大师经验：把经验压到阈值 −1，结算必升 1 级 ----
            const int map = 3, x = 20, y = 20;
            attrs.Level = 400;
            attrs.ChangeUp = 2;
            attrs.MapNumber = map; attrs.PositionX = x; attrs.PositionY = y;
            session.MapNumber = map;
            Assert(entity.TrySet("Map", (ushort)map) && entity.TrySet("X", (short)x) && entity.TrySet("Y", (short)y),
                "master: fixture object mirrors the killer tile");
            long threshold = MonsterRewards.MasterThreshold(attrs.MasterLevel);
            attrs.MasterExperience = threshold - 1;
            var definition = new MonsterDefinition(1999, 10, 100, 0, 10,
                new Dictionary<string, int> { ["m_MonsterExpLevel"] = 10 }, Name: "MasterExpProbe");
            long hitAt = Environment.TickCount64;
            var player = new MonsterPlayer(session.Id, session, map, x, y, attrs.Class, true,
                PveStats.Capture(entity), CharacterIdentity: attrs);
            var death = new MonsterKilled(19991, 1, map, x, y, definition.Class, definition,
                [new MonsterContribution(player, 100, hitAt)], Killer: player);
            host.SettleMonsterDeath(death);
            await WaitUntilAsync(() => attrs.MasterLevel == 6, cancellation.Token).ConfigureAwait(false);
            Assert(attrs.MasterLevel == 6 && attrs.MasterPoint == 8,
                $"master: 跨阈值后升 1 级、点数 +1（实得 ML={attrs.MasterLevel} MP={attrs.MasterPoint}）");
            Assert(Convert.ToInt32(ReadProp(entity, "MasterLevel")) == 6,
                "master: 升级后 GameObject 镜像同步");
            byte[][] levelFrames = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC1, 0x06, 0x7E, 6)).ConfigureAwait(false);
            Assert(levelFrames[0][3] == 0x03, "master: 升级帧 C1 06 7E 03 到达客户端");

            // ---- ④ 存档：角色 0x30 之后跟大师 0x0D/30，字段与原始技能块一致 ----
            Assert(host.SaveCharacter(session, "master-test"), "master: character save submitted");
            byte[] charSave = await fakeDs.ReadDevsRequestAsync(cancellation.Token,
                expectedHead: 0x30, expectedSub: 0x00).ConfigureAwait(false);
            Assert(charSave[8] == 0x30, "master: character save frame precedes the master frame");
            byte[] save = await fakeDs.ReadDevsRequestAsync(cancellation.Token,
                expectedHead: MasterSkillTreeProtocol.Head,
                expectedSub: MasterSkillTreeProtocol.SaveSubHead).ConfigureAwait(false);
            Assert(save.Length == MasterSkillTreeProtocol.FrameLength && save[8] == 0x0D && save[6] == 0x30,
                "master: follow-up DS 0x0D/30 424B");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(36, 4)) == 6
                && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(40, 4)) == 8
                && BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(48, 8)) == attrs.MasterExperience,
                "master: 0x0D/30 写入 ML/MP/EXP（与内存一致）");
            Assert(BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(416, 8)) == characterIndex
                && GameProtocol.ReadFixedString(save.AsSpan(23, 13)) == "MasterHero",
                "master: 0x0D/30 CharacterIndex@416 + Name@23");
            Assert(save.AsSpan(56, 360).ToArray().All(v => v == 0xFF),
                "master: 未建模的技能块原样回写（全 0xFF，不清零/不伪造）");
            Console.WriteLine("INTEGRATION master-skill PASSED: 0x0D/00 load → master exp level-up frame → 0x0D/30 save echo");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A-N2 端到端：爆炸/脚本族伤害（<see cref="CombatPipeline.ApplyDamage"/>）对**真怪物世界**的落地 ——
    /// 生产宿主经 <c>CombatPipeline.ApplyObjectDamage</c> 把它交给 <see cref="MonsterWorld.TryHit"/>，
    /// 死亡因此产生 <c>MonsterKilled</c> 并走奖励结算。断言 = 击杀后玩家经验增加
    /// （旧路径只把怪物 HP 扣到 0，不结算）。
    /// </summary>
    internal static async Task RunExplosionKillSettlementTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "explosion-kill-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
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
            EnableMonsterSimulation = true,
            MoneyAmountDropRates = [100, 100, 100, 100],
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(1500, cancellation.Token).ConfigureAwait(false);
            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "boom_test", "BoomHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            CharacterAttributes attrs = session.Attributes
                ?? throw new InvalidOperationException("explosion-kill: attributes missing");
            GameObject entity = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("explosion-kill: selected object missing");

            // 选一只「普通怪、非安全区、等级 ≥ 10」的目标，保证 1 级玩家击杀后有正经验。
            GameObject? monster = null;
            MonsterView? chosen = null;
            foreach (MonsterView view in host.CaptureMonsterViewsForTest())
            {
                if (!view.Live || MapCollisionTables.IsSafeZone(view.Map, view.X, view.Y)) { continue; }
                if (host.ResolveObjectForTest(view.Index) is not { } candidate) { continue; }
                if (!candidate.TryGet("Type", out object? typeRaw) || typeRaw is null
                    || Convert.ToInt32(typeRaw) != GameObject.ObjectTypeMonster) { continue; }
                if (!candidate.TryGet("Level", out object? levelRaw) || levelRaw is null
                    || Convert.ToInt32(levelRaw) < 10) { continue; }
                monster = candidate;
                chosen = view;
                break;
            }
            Assert(monster is not null && chosen is not null,
                "explosion-kill: 怪物世界已装载且有可选普通怪（非安全区/等级≥10）");
            GameObject targetMonster = monster!;
            MonsterView targetView = chosen!;

            attrs.Level = 1;
            attrs.Experience = 0;
            attrs.MapNumber = targetView.Map;
            attrs.PositionX = targetView.X;
            attrs.PositionY = targetView.Y;
            session.MapNumber = targetView.Map;
            Assert(entity.TrySet("Life", 1000f)
                && entity.TrySet("Map", (ushort)targetView.Map)
                && entity.TrySet("X", (short)targetView.X)
                && entity.TrySet("Y", (short)targetView.Y),
                "explosion-kill: 玩家站到目标怪同格");
            await WaitUntilAsync(() => ViewportTables.TryGetMineGeneration(session.Id, targetView.Index, out _),
                cancellation.Token).ConfigureAwait(false);

            CombatPipeline.ApplyDamage(entity, targetMonster, 1_000_000, 0);
            await WaitUntilAsync(() => attrs.Experience > 0, cancellation.Token).ConfigureAwait(false);
            Assert(attrs.Experience > 0,
                "explosion-kill: 爆炸/脚本族击杀经 MonsterWorld 结算经验（旧路径不结算）");
            Assert(!host.CaptureMonsterViewsForTest().Any(v => v.Index == targetView.Index && v.Live),
                "explosion-kill: 目标怪已进入死亡/再生流程");
            Console.WriteLine("INTEGRATION explosion-kill PASSED: ApplyDamage → MonsterWorld.TryHit → MonsterKilled settlement");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// G-34 端到端：真怪物世界里的商店 NPC → CG 0x30 开店三连帧 → CG 0x32 买（ack+21B 回执+金币帧，
    /// 扣钱/入包）→ CG 0x33 卖（C1 08 30 01、入账/清槽）。失败面另断言「未开店时买只回 5B ack」。
    /// </summary>
    internal static async Task RunNpcShopSocketTestAsync()
    {
        VerifyNpcShopNavigationFrames();
        await VerifyNpcShopCastleTaxAsync().ConfigureAwait(false);
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "npc-shop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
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
            EnableMonsterSimulation = true,
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(1500, cancellation.Token).ConfigureAwait(false);
            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "shop_test", "ShopHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            CharacterAttributes attrs = session.Attributes!;

            // ---- XSV-63: entry emits native F2/01 48B and consumes 20+64N reply ----
            byte[] soulQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token,
                expectedHead: 0xF2, expectedSub: 0x01).ConfigureAwait(false);
            Assert(soulQuery.Length == 48 && soulQuery[0] == 0x38 && soulQuery[5] == 0xF9
                && soulQuery[6] == 0x01 && soulQuery[8] == 0xF2
                && BinaryPrimitives.ReadUInt16LittleEndian(soulQuery.AsSpan(10, 2)) == session.Id
                && GameProtocol.ReadFixedString(soulQuery.AsSpan(12, 11)) == "shop_test"
                && GameProtocol.ReadFixedString(soulQuery.AsSpan(23, 11)) == "ShopHero"
                && BinaryPrimitives.ReadInt64LittleEndian(soulQuery.AsSpan(40, 8)) >= 0,
                "monster-soul: character entry sends native 48B F2/01 query");
            byte[] soulReply = new byte[20 + 2 * 64];
            soulReply[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(soulReply.AsSpan(1, 4), soulReply.Length);
            soulReply[5] = 0xF9; soulReply[6] = 0x01; soulReply[8] = 0xF2;
            BinaryPrimitives.WriteUInt16LittleEndian(soulReply.AsSpan(10, 2), (ushort)session.Id);
            BinaryPrimitives.WriteInt32LittleEndian(soulReply.AsSpan(12, 4), 7);
            BinaryPrimitives.WriteUInt16LittleEndian(soulReply.AsSpan(16, 2), 2);
            for (int i = 0; i < 128; i++) { soulReply[20 + i] = (byte)i; }
            await fakeDs.SendRawReplyAsync(soulReply, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => session.MonsterSoulConverterLoaded, cancellation.Token).ConfigureAwait(false);
            Assert(session.MonsterSoulConverterPurchases == 7
                && session.MonsterSoulConverterEntries.Length == 128
                && session.MonsterSoulConverterEntries[127] == 127,
                "monster-soul: F2/01 reply stores purchases and 64B entries");
            GameObject entity = host.ResolveUserObject(session)!;

            // ---- 找一只映射到商店的 NPC（ShopManager 命中）----
            GameObject? npc = null;
            MonsterView? chosen = null;
            ShopTable.Shop? chosenShop = null;
            int shopIndex = -1;
            foreach (MonsterView view in host.CaptureMonsterViewsForTest())
            {
                if (!view.Live) { continue; }
                if (host.ResolveObjectForTest(view.Index) is not { } candidate) { continue; }
                if (!candidate.TryGet("Type", out object? typeRaw) || typeRaw is null
                    || Convert.ToInt32(typeRaw) != GameObject.ObjectTypeNpc) { continue; }
                if (!candidate.TryGet("Class", out object? classRaw) || classRaw is null) { continue; }
                int resolved = host.ShopTableForTest!.ResolveShopIndex(Convert.ToInt32(classRaw), view.Map,
                    view.X, view.Y);
                if (resolved >= 0)
                {
                    if (!host.ShopTableForTest.TryGetShop(resolved, out ShopTable.Shop multiTabShop)
                        || !multiTabShop.Tabs.ContainsKey(2) || multiTabShop.Tabs[2].Count == 0) { continue; }
                    // 只挑「tab 1 里存在售价 ≥3 的商品」的店（多数装备在本包 Item.xml 无 Value ⇒ 价 0）。
                    bool priced = false;
                    for (int pos = 0; pos < ShopTable.SlotsPerTab; pos++)
                    {
                        if (host.NpcShopItemPriceForTest(resolved, 1, pos) >= 3) { priced = true; break; }
                    }

                    if (!priced) { continue; }
                    npc = candidate;
                    chosen = view;
                    chosenShop = multiTabShop;
                    shopIndex = resolved;
                    break;
                }
            }
            Assert(npc is not null && chosen is not null && shopIndex >= 0,
                "npc-shop: 世界里存在可开店的商店 NPC");
            MonsterView targetView = chosen!;

            attrs.MapNumber = targetView.Map;
            attrs.PositionX = targetView.X;
            attrs.PositionY = targetView.Y;
            session.MapNumber = targetView.Map;
            session.Money = 2_000_000_000;
            Assert(entity.TrySet("Life", 1000f) && entity.TrySet("Map", (ushort)targetView.Map)
                && entity.TrySet("X", (short)targetView.X) && entity.TrySet("Y", (short)targetView.Y),
                "npc-shop: 玩家站到 NPC 同格");

            // ---- 0x80/17 城堡税中继：税率 5%，本会话不属于城主战盟 ----
            var taxBody = new byte[36];
            BinaryPrimitives.WriteUInt16LittleEndian(taxBody.AsSpan(0, 2), (ushort)config.MapServerGroup);
            BinaryPrimitives.WriteUInt32LittleEndian(taxBody.AsSpan(10, 4), 5);
            host.OnDataServerFrame("DataServer", GameProtocol.BuildDevsFrame(0x80, 0x17, taxBody));
            Assert(host.CastleTaxForTest.Rate == 5, "npc-shop: DG 0x80/17 把城堡税率置 5%");

            // ---- ① 0x30 开店：C3 0C B2 + C2 31 商品表 + C1 06 53 07 02 ----
            await client.SendAsync([0xC1, 0x05, 0x30, (byte)(targetView.Index >> 8), (byte)targetView.Index],
                cancellation.Token).ConfigureAwait(false);
            var reader = new StreamFrames(client.Stream);
            List<byte[]> openFrames = await ReadFramesUntilAsync(reader, cancellation.Token,
                f => f.Length == 12 && f[0] == 0xC3 && f[2] == 0xB2,
                f => f.Length == 6 && f[0] == 0xC1 && f[2] == 0x53,
                f => f[0] == 0xC2 && f.Length > 7 && f[3] == 0x31).ConfigureAwait(false);
            byte[]? openAck = openFrames.FirstOrDefault(f => f.Length == 12 && f[0] == 0xC3 && f[2] == 0xB2);
            byte[]? taxFrame = openFrames.FirstOrDefault(f => f.Length == 6 && f[0] == 0xC1 && f[2] == 0x53);
            byte[]? listFrame = openFrames.FirstOrDefault(f => f[0] == 0xC2 && f.Length > 7 && f[3] == 0x31);
            Assert(openAck is not null && openAck[1] == 0x0C, "npc-shop: 开店 ① C3 0C B2 12B");
            Assert(taxFrame is not null && taxFrame[3] == 0x07 && taxFrame[4] == 0x02 && taxFrame[5] == 5,
                "npc-shop: 开店 ③ C1 06 53 07 02 ⟨税率=0x80/17 的 5⟩");
            Assert(listFrame is not null && listFrame[4] == 0x00 && listFrame[6] == 1 && listFrame[5] > 0,
                $"npc-shop: 开店 ② C2 31 00 ⟨件数⟩ ⟨tab=1⟩（件数={listFrame?[5]}）");

            // ---- ①-a 0x29 切页：错误 tab / 跨图不得改变已开的 tab，正确 tab 只回商品表 ----
            async Task AssertNoShopListAsync(string label)
            {
                await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
                List<byte[]> observed = reader.DrainAvailableFrames();
                Assert(!observed.Any(unexpected => unexpected[0] == 0xC2
                        && unexpected.Length >= 4 && unexpected[3] == 0x31),
                    $"npc-shop: {label} 不发送 C2/31 商品表");
            }

            byte[] changeTab2 = [0xC1, 7, WarehouseProtocol.ClientNpcTabChange, 0,
                (byte)(targetView.Index >> 8), (byte)targetView.Index, 2];
            byte[] invalidTab = changeTab2.ToArray(); invalidTab[6] = 0x7F;
            await client.SendAsync(invalidTab, cancellation.Token).ConfigureAwait(false);
            await AssertNoShopListAsync("不存在的 tab") .ConfigureAwait(false);
            Assert(host.NpcShopStateForTest(session) == (shopIndex, 1),
                "npc-shop: 不存在的 tab 保留当前 tab=1");

            int originalMap = session.MapNumber;
            session.MapNumber = originalMap == 0 ? 1 : 0;
            await client.SendAsync(changeTab2, cancellation.Token).ConfigureAwait(false);
            await AssertNoShopListAsync("跨图切页") .ConfigureAwait(false);
            Assert(host.NpcShopStateForTest(session) == (shopIndex, 1),
                "npc-shop: 跨图请求不改变当前 tab");
            session.MapNumber = originalMap;

            // 0x82 belongs to warehouse close. It must not be mistaken for NPC shop close 0x31.
            await client.SendAsync([0xC1, 0x03, WarehouseProtocol.ClientClose], cancellation.Token)
                .ConfigureAwait(false);
            await AssertNoShopListAsync("仓库关闭码 0x82") .ConfigureAwait(false);
            Assert(host.NpcShopStateForTest(session) == (shopIndex, 1),
                "npc-shop: 仓库关闭码 0x82 不关闭 NPC 商店会话");

            await client.SendAsync(changeTab2, cancellation.Token).ConfigureAwait(false);
            List<byte[]> tab2Frames = await ReadFramesUntilAsync(reader, cancellation.Token,
                f => f.Length > 7 && f[0] == 0xC2 && f[3] == 0x31 && f[6] == 2).ConfigureAwait(false);
            byte[]? tab2List = tab2Frames.FirstOrDefault(f => f.Length > 7 && f[0] == 0xC2 && f[3] == 0x31);
            int firstTab2Position = Array.FindIndex(chosenShop!.Tabs[2].Slots,
                item => item is not null);
            byte[]? expectedTab2Appearance = firstTab2Position >= 0
                ? host.NpcShopItemAppearanceForTest(shopIndex, 2, firstTab2Position) : null;
            Assert(tab2List is { Length: > 7 } && tab2List[0] == 0xC2 && tab2List[3] == 0x31
                && tab2List[4] == 0 && tab2List[6] == 2 && tab2List[5] > 0
                && expectedTab2Appearance is not null && tab2List[7] == firstTab2Position
                && tab2List.AsSpan(8, 15).SequenceEqual(expectedTab2Appearance),
                "npc-shop: valid 0x29 emits tab=2 C2/31 with the selected tab's item appearance");
            Assert(host.NpcShopStateForTest(session) == (shopIndex, 2),
                "npc-shop: successful 0x29 updates session tab to 2");
            byte[] changeTab1 = [0xC1, 7, WarehouseProtocol.ClientNpcTabChange, 0,
                (byte)(targetView.Index >> 8), (byte)targetView.Index, 1];
            await client.SendAsync(changeTab1, cancellation.Token).ConfigureAwait(false);
            List<byte[]> tab1Frames = await ReadFramesUntilAsync(reader, cancellation.Token,
                f => f.Length > 7 && f[0] == 0xC2 && f[3] == 0x31 && f[6] == 1).ConfigureAwait(false);
            byte[]? tab1List = tab1Frames.FirstOrDefault(f => f.Length > 7 && f[0] == 0xC2 && f[3] == 0x31);
            Assert(tab1List is { Length: > 7 } && tab1List[0] == 0xC2 && tab1List[3] == 0x31
                && tab1List[6] == 1 && host.NpcShopStateForTest(session) == (shopIndex, 1),
                "npc-shop: valid 0x29 can switch back to tab=1");

            // ---- ② 0x32 买：ack + 21B 回执 + 22B 金币帧 ----
            int moneyBefore = (int)Math.Min(int.MaxValue, session.Money);
            int buyPosition = -1;
            int buyPrice = 0;
            for (int pos = 0; pos < ShopTable.SlotsPerTab; pos++)
            {
                int price = host.NpcShopItemPriceForTest(shopIndex, 1, pos);
                if (price >= 3) { buyPosition = pos; buyPrice = price; break; }
            }
            Assert(buyPosition >= 0, "npc-shop: 店里有售价>0 的商品（Item.xml Value/ItemValue 合成）");
            await client.SendAsync([0xC1, 0x05, ItemFamilyProtocol.CgItemBuy, (byte)buyPosition, 1],
                cancellation.Token).ConfigureAwait(false);
            List<byte[]> buyFrames = await ReadFramesUntilAsync(reader, cancellation.Token,
                f => f.Length == 5 && f[0] == 0xC1 && f[2] == 0xDF,
                f => f.Length == 21 && f[0] == 0xC1 && f[2] == 0xDF && f[3] == 0x00,
                f => f.Length == 22 && f[0] == 0xC3 && f[2] == 0x95).ConfigureAwait(false);
            byte[]? ack = buyFrames.FirstOrDefault(f => f.Length == 5 && f[0] == 0xC1 && f[2] == 0xDF);
            byte[]? receipt = buyFrames.FirstOrDefault(f => f.Length == 21 && f[0] == 0xC1 && f[2] == 0xDF && f[3] == 0x00);
            byte[]? gold = buyFrames.FirstOrDefault(f => f.Length == 22 && f[0] == 0xC3 && f[2] == 0x95);
            Assert(ack is not null, "npc-shop: 买 ① 5B ack C1 05 DF FF 00");
            Assert(receipt is not null && receipt[4] == 1 && receipt[5] < session.Inventory!.Length,
                $"npc-shop: 买 ② 21B C1 15 DF 00 01 ⟨槽⟩⟨15B 外观⟩（槽={receipt?[5]}）");
            Assert(gold is not null, "npc-shop: 买 ④ 22B C3 16 95 FE 金币刷新");
            int boughtSlot = receipt![5];
            Assert(session.Inventory![boughtSlot].ItemIndex < 0x2BFF,
                $"npc-shop: 背包槽 {boughtSlot} 已入货 item=0x{session.Inventory[boughtSlot].ItemIndex:X4}");
            int buyTax = (int)(5f * buyPrice / 100f);
            Assert(session.Money == moneyBefore - buyPrice - buyTax,
                $"npc-shop: 金币按基准价+5%税扣除（{moneyBefore} − {buyPrice} − {buyTax} = 期望 {moneyBefore - buyPrice - buyTax}，实得 {session.Money}）");

            // ---- ③ 0x33 卖：C1 08 30 01 + 入账 + 清槽 ----
            long moneyAfterBuy = session.Money;
            float boughtSellPrice = session.Inventory![boughtSlot].GetSingle(132);
            await client.SendAsync([0xC1, 0x05, ItemFamilyProtocol.CgItemSell, (byte)boughtSlot, 0],
                cancellation.Token).ConfigureAwait(false);
            List<byte[]> sellFrames = await ReadFramesUntilAsync(reader, cancellation.Token,
                f => f.Length == 8 && f[0] == 0xC1 && f[2] == 0x30).ConfigureAwait(false);
            byte[]? sell = sellFrames.FirstOrDefault(f => f.Length == 8 && f[0] == 0xC1 && f[2] == 0x30);
            Assert(sell is not null && sell[3] == 1, "npc-shop: 卖成功帧 C1 08 30 01");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(sell.AsSpan(4, 4)) == (uint)session.Money,
                "npc-shop: 卖帧 [4..7] = 金币低 dword");
            Assert(session.Inventory[boughtSlot].ItemIndex == ItemSlot.ItemIndexEmpty,
                "npc-shop: 卖后背包槽已清");
            // 卖价 = 记录 +132（sub_14037D100：基准价/3 后按 10/100 两档取整 ⇒ 不再是裸 buyPrice/3）。
            Assert(session.Money == moneyAfterBuy + (int)boughtSellPrice,
                $"npc-shop: 卖价 = 槽 +132 取整价（{moneyAfterBuy} + {(int)boughtSellPrice} = 期望 {moneyAfterBuy + (int)boughtSellPrice}，实得 {session.Money}）");

            // ---- ③-a 236..238 槽：8B 结果 + 25B C1 19 25（6693 命中卖家自收支）----
            ItemSlot highSlot = session.Inventory![236];
            highSlot.ClearInPlace();
            highSlot.ItemIndex = 6693;
            highSlot.Level = 7;
            byte[] expectedHighAppearance = highSlot.EncodeAppearance15();
            await client.SendAsync([0xC1, 0x05, ItemFamilyProtocol.CgItemSell, 236, 0],
                cancellation.Token).ConfigureAwait(false);
            List<byte[]> highFrames = await ReadFramesUntilAsync(reader, cancellation.Token,
                f => f.Length == 8 && f[0] == 0xC1 && f[2] == 0x30,
                f => f.Length == 25 && f[0] == 0xC1 && f[2] == 0x25).ConfigureAwait(false);
            byte[]? highSell = highFrames.FirstOrDefault(f => f.Length == 8 && f[0] == 0xC1 && f[2] == 0x30);
            byte[]? highNotify = highFrames.FirstOrDefault(f => f.Length == 25 && f[0] == 0xC1 && f[2] == 0x25);
            int packedHigh = (16 * 236) | (((7 - 1) / 2) & 0xF);
            Assert(highSell is not null && highSell[3] == 1, "npc-shop: 槽 236 卖出 C1 08 30 01");
            Assert(highNotify is not null
                && highNotify[3] == (byte)(session.Id >> 8) && highNotify[4] == (byte)session.Id
                && highNotify[5] == expectedHighAppearance[0] && highNotify[6] == (byte)packedHigh
                && highNotify.AsSpan(7, 12).SequenceEqual(expectedHighAppearance.AsSpan(2, 12))
                && highNotify[20] == 0 && highNotify[23] == 0xFF && highNotify[24] == 0x00,
                "npc-shop: 槽 236 25B C1 19 25 外观/[6]/+944/尾 2B 对齐");
            Assert(session.Inventory[236].ItemIndex == ItemSlot.ItemIndexEmpty,
                "npc-shop: 槽 236 卖后清空");

            // ---- ③-b 装备槽 0..11：卖后 CharacterRecalc + 52B C1 34 55 57 ----
            ItemSlot equipSlot = session.Inventory[1];
            equipSlot.ClearInPlace();
            equipSlot.ItemIndex = 100;
            await client.SendAsync([0xC1, 0x05, ItemFamilyProtocol.CgItemSell, 1, 0],
                cancellation.Token).ConfigureAwait(false);
            List<byte[]> equipFrames = await ReadFramesUntilAsync(reader, cancellation.Token,
                f => f.Length == 8 && f[0] == 0xC1 && f[2] == 0x30,
                f => f.Length == 52 && f[0] == 0xC1 && f[2] == 0x55 && f[3] == 0x57).ConfigureAwait(false);
            Assert(equipFrames.Any(f => f.Length == 52 && f[0] == 0xC1 && f[2] == 0x55 && f[3] == 0x57),
                "npc-shop: 装备槽卖出后发 52B C1 34 55 57 重算帧");

            // ---- ④ 0x31 closes silently; subsequent 0x32 is rejected and cannot mutate money/inventory ----
            await client.SendAsync([0xC1, 0x03, WarehouseProtocol.ClientNpcTalkClose], cancellation.Token)
                .ConfigureAwait(false);
            await AssertNoShopListAsync("0x31 关闭") .ConfigureAwait(false);
            Assert(host.NpcShopStateForTest(session) == (-1, 0),
                "npc-shop: CGNpcTalkCloseRecv 0x31 clears the active shop session");
            long moneyAfterClose = session.Money;
            await client.SendAsync([0xC1, 0x05, ItemFamilyProtocol.CgItemBuy, (byte)buyPosition, 1],
                cancellation.Token).ConfigureAwait(false);
            byte[]? afterCloseBuy = await reader.NextAsync(cancellation.Token, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert(afterCloseBuy is { Length: 5 } && afterCloseBuy.AsSpan().SequenceEqual(ItemFamilyProtocol.BuildBuyReject()),
                "npc-shop: buy after 0x31 receives only the native 5B rejection ack");
            Assert(session.Money == moneyAfterClose && session.Inventory![boughtSlot].ItemIndex == ItemSlot.ItemIndexEmpty,
                "npc-shop: buy after close does not change Zen or inventory");
            Console.WriteLine(
                $"INTEGRATION npc-shop PASSED: 店 {shopIndex} 开店 → tab1/2 切换/拒绝 → 买卖 → 关闭拒买");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>持续读同一连接的帧流（不丢弃已缓冲字节；按 C1/C3 长度字节 / C2 BE16 切帧）。</summary>
    private sealed class StreamFrames(NetworkStream stream)
    {
        private readonly List<byte> _buffer = [];
        private readonly byte[] _chunk = new byte[1024];

        public async Task<byte[]?> NextAsync(CancellationToken cancellationToken, TimeSpan timeout)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            try
            {
                while (true)
                {
                    if (TryTake(out byte[]? frame)) { return frame; }
                    int read = await stream.ReadAsync(_chunk, cts.Token).ConfigureAwait(false);
                    if (read == 0) { return null; }
                    _buffer.AddRange(_chunk.AsSpan(0, read).ToArray());
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        /// <summary>Nonblocking quiet-window probe. Never cancels a pending socket read;
        /// drains only bytes already reported available and preserves partial frames.</summary>
        public List<byte[]> DrainAvailableFrames()
        {
            while (stream.DataAvailable)
            {
                int read = stream.Read(_chunk, 0, _chunk.Length);
                if (read <= 0) { break; }
                _buffer.AddRange(_chunk.AsSpan(0, read).ToArray());
            }

            var frames = new List<byte[]>();
            while (TryTake(out byte[]? frame)) { frames.Add(frame!); }
            return frames;
        }

        private bool TryTake(out byte[]? frame)
        {
            frame = null;
            if (_buffer.Count < 3) { return false; }
            int length = _buffer[0] == 0xC2 ? (_buffer[1] << 8) | _buffer[2] : _buffer[1];
            if (length < 3 || _buffer.Count < length) { return false; }
            frame = _buffer.GetRange(0, length).ToArray();
            _buffer.RemoveRange(0, length);
            return true;
        }
    }

    /// <summary>读到每个判定各命中一次为止（超时返回已命中的部分，由调用方断言）。</summary>
    private static async Task<List<byte[]>> ReadFramesUntilAsync(StreamFrames reader, CancellationToken cancellationToken,
        params Func<byte[], bool>[] matchers)
    {
        var found = new List<byte[]>();
        var pending = matchers.ToList();
        TimeSpan timeout = TimeSpan.FromSeconds(3);
        while (pending.Count > 0)
        {
            byte[]? frame = await reader.NextAsync(cancellationToken, timeout).ConfigureAwait(false);
            if (frame is null) { break; }
            for (int i = 0; i < pending.Count; i++)
            {
                if (pending[i](frame))
                {
                    found.Add(frame);
                    pending.RemoveAt(i);
                    break;
                }
            }
        }

        return found;
    }

    private static object ReadProp(GameObject entity, string name)
        => entity.TryGet(name, out object? value) && value is not null
            ? value : throw new InvalidOperationException("skill-attack: property missing " + name);

    /// <summary>
    /// 从同一 TCP 流里收集多个已知帧（不丢弃已缓冲字节 —— 台架的
    /// <see cref="ReadFrameByMarkerAsync"/> 命中后会丢掉同一读里余下的帧，连续两帧会丢第二帧）。
    /// 每项 = (首字节, 次字节, 第 3 字节, 帧长)；返回顺序与入参一致。
    /// </summary>
    private static async Task<byte[][]> ReadFramesAsync(NetworkStream stream, CancellationToken cancellationToken,
        params (byte A, byte B, byte C, int Length)[] wanted)
    {
        var found = new byte[wanted.Length][];
        int remaining = wanted.Length;
        var buffer = new List<byte>(512);
        var chunk = new byte[512];
        while (remaining > 0)
        {
            int read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("skill-attack: stream closed before the expected frames arrived");
            }

            buffer.AddRange(chunk.AsSpan(0, read).ToArray());
            for (int w = 0; w < wanted.Length; w++)
            {
                if (found[w] is not null) { continue; }
                var want = wanted[w];
                for (int i = 0; i + want.Length <= buffer.Count; i++)
                {
                    if (buffer[i] == want.A && buffer[i + 1] == want.B && buffer[i + 2] == want.C)
                    {
                        found[w] = buffer.GetRange(i, want.Length).ToArray();
                        remaining--;
                        break;
                    }
                }
            }
        }

        return found;
    }
}
