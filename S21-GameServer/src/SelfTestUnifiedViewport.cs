namespace MuServer.GameServer;

/// <summary>
/// 2026-10-25 统一视口轮专项自检 —— 验收场景对齐施工计划《世界功能施工顺序与统一视口首批计划》
/// 第一阶段验收表：出现/移除不双发、移动广播走统一观察者、同槽死亡再生代别、
/// 断线/槽位复用清理、非玩家容量门槛、并发维护交错。
/// </summary>
internal static class SelfTestUnifiedViewport
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("unified-viewport: " + message); }
        }

        ViewportTables.Clear();
        ViewportTables.ResetCounters();
        ViewportTables.SendFrame = null;
        try
        {
            RunScenarios(Check);
        }
        finally
        {
            ViewportTables.SendFrame = null;
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
        }
        return checks;
    }

    private static void RunScenarios(Action<bool, string> check)
    {
        // ---- 夹具：两个会话玩家（23061/23062）+ 一个怪物世界居民（Spider）+ 一个 NPC ----
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-unified-viewport"));
        var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
        try
        {
            var objects = new GameObjectTable(listener);
            var definition = new MonsterDefinition(0, 1, 100, 0, 0,
                new Dictionary<string, int> { ["AttackRange"] = 1, ["ViewRange"] = 8, ["MoveSpeed"] = 100 }, 100);
            var monsterSpawn = new MonsterSpawn(0, GameObject.ObjectTypeMonster, 0, 0, 10, 10, 10, 10, 0, 1, 0, 0);
            var npcSpawn = new MonsterSpawn(0, GameObject.ObjectTypeNpc, 0, 0, 12, 12, 12, 12, 0, 1, 0, 0);
            using var world = new MonsterWorld(objects, new Dictionary<int, MonsterDefinition> { [0] = definition },
                [monsterSpawn, npcSpawn], (_, _, _) => true);
            world.Tick(0);
            GameObject[] nonPlayers = objects.NonPlayerSnapshot().ToArray();
            check(nonPlayers.Length == 2, $"fixture: one monster + one NPC resident (got {nonPlayers.Length})");
            GameObject monster = nonPlayers.First(e => e.TryGet("Type", out object? t) && Convert.ToInt32(t) == GameObject.ObjectTypeMonster);
            GameObject npc = nonPlayers.First(e => e.TryGet("Type", out object? t) && Convert.ToInt32(t) == GameObject.ObjectTypeNpc);
            world.TryGetGeneration(monster.Index, out int generation);
            int monsterIndex = monster.Index;

            using var sessionA = new ClientSession(23061, new System.Net.Sockets.TcpClient());
            using var sessionB = new ClientSession(23062, new System.Net.Sockets.TcpClient());
            GameObject MakePlayer(ClientSession session, int x, int y)
            {
                var go = new GameObject(session.Id, session);
                go.TrySet("Type", (ushort)GameObject.ObjectTypeUser);
                go.TrySet("Connected", (int)SessionState.InGame);
                go.TrySet("State", 2u);
                go.TrySet("Map", 0);
                go.TrySet("X", (short)x);
                go.TrySet("Y", (short)y);
                go.TrySet("Class", (ushort)0);
                GameObjectStorage.TrySetU8(go, GameObjectProperties.Live, 1);
                return go;
            }
            GameObject playerA = MakePlayer(sessionA, 10, 10);
            GameObject playerB = MakePlayer(sessionB, 60, 60); // 玩家 B 距离所有成员 > 15，视口之外
            GameObject? Resolve(int index) => index switch
            {
                23061 => playerA,
                23062 => playerB,
                _ => objects.GetUser(index),
            };
            int GenerationOf(int index) => world.TryGetGeneration(index, out int gen) ? gen : 0;

            var framesA = new List<byte[]>();
            ViewportTables.SendFrame = (index, frame) =>
            {
                if (index == 23061) { framesA.Add(frame.ToArray()); }
                return true;
            };

            // ---- 场景 1：玩家进入怪物/NPC 视野 —— 出现一次、不双发 ----
            ViewportTables.PopulateNearby(playerA, [23062, monster.Index, npc.Index], Resolve, GenerationOf);
            Viewport? viewportA = ViewportTables.GetOrCreate(23061);
            check(viewportA.Count == 2 && viewportA.Mine.Count(s => s.Occupied) == 2,
                "scene1: 玩家 A 的 A 数组登记怪物 + NPC 两条（NPC 距离 2、怪物距离 0）");
            check(viewportA.Mine.Any(s => s.Number == monster.Index && s.Type == ViewportTables.EntryMonster
                    && s.Generation == generation),
                "scene1: 怪物条目携带当代代别");
            check(ViewportTables.GetOrCreate(monster.Index).Count2 == 1
                && ViewportTables.GetOrCreate(npc.Index).Count2 == 1,
                "scene1: 反向 B 数组（怪物/NPC 被玩家 A 看到）同步登记");

            int appearSent = ViewportTables.FlushMonsterAppearances(23061, Resolve, GenerationOf);
            check(appearSent == 2 && framesA.Count(f => f[3] == 0x13) == 2,
                $"scene1: 出现帧序列化发出 2 条（怪物 + NPC，C2..13..01 单记录帧），实得 {appearSent}");
            check(framesA.Count == 2, "scene1: 无重复帧 —— 每个新成员只出现一次");
            // 已发条目置活跃态：再次序列化不重发
            framesA.Clear();
            check(ViewportTables.FlushMonsterAppearances(23061, Resolve, GenerationOf) == 0 && framesA.Count == 0,
                "scene1: 已出现成员不重发（State 1 → 2 过渡）");

            // ---- 场景 2：普攻可见性校验与广播成员一致 ----
            check(ViewportTables.TryGetMineGeneration(23061, monsterIndex, out int seenGen) && seenGen == generation,
                "scene2: 普攻可见性门从 A 数组取到目标与代别");
            check(!ViewportTables.TryGetMineGeneration(23062, monsterIndex, out _),
                "scene2: 视野外玩家（距离 > 15）取不到成员关系 —— 可见性校验与成员一致");
            check(ViewportTables.IsSeenByPlayer(monsterIndex, 23061)
                && !ViewportTables.IsSeenByPlayer(monsterIndex, 23062),
                "scene2: 怪物侧攻击目标门（B 数组）只认看得到它的玩家");

            // ---- 场景 3：同槽死亡再生 —— 旧代离场、新代重现、旧代攻击拒绝 ----
            // 死亡两连（SettleMonsterDeath 的视口段）：销毁广播 → 双向关闭。
            framesA.Clear();
            int destroyPushed = ViewportTables.BroadcastDestroy(monsterIndex);
            int closeMarked = ViewportTables.ViewportClose(monster, Resolve);
            check(destroyPushed == 1 && closeMarked == 1
                && framesA.Any(f => f is [0xC1, 0x06, 0x14, 0x01, ..]),
                "scene3: 死亡 ⇒ 销毁广播（C1 06 14 01）直推观察者");
            check(viewportA.Mine.First(s => s.Number == monsterIndex).State == ViewportTables.StateToRemove,
                "scene3: 双向关闭把观察者 A 条目标 3（下一拍 flush 成移除帧）");
            ViewportTables.FlushRemovals(23061);
            check(framesA.Any(f => f.Length >= 6 && f[0] == 0xC1 && f[2] == 0x14 && f[4] == (byte)(monsterIndex >> 8)
                    && f[5] == (byte)monsterIndex),
                "scene3: 移除帧落地（C1 .. 14 .. <idx>，含怪物条目）");
            check(viewportA.Mine.All(s => s.Number != monsterIndex || !s.Occupied),
                "scene3: 旧代条目清除");
            check(!ViewportTables.TryGetMineGeneration(23061, monsterIndex, out _),
                "scene3: 旧代攻击/引用被拒绝（成员关系已断）");

            // 再生：代别 +1，重新入队带新代别
            var attacker = new MonsterPlayer(23061, sessionA, 0, 10, 10, 0, true,
                new PveStats(GameObject.ObjectTypeUser, 1, new Dictionary<int, int>(), 0));
            world.TryHit(monsterIndex, generation, attacker, 1000, 1);
            world.DrainEvents();
            world.Tick(2000);
            check(world.TryGetGeneration(monsterIndex, out int newGeneration) && newGeneration == generation + 1,
                "scene3: 再生后代别 +1");
            ViewportTables.PopulateNearby(playerA, [23062, monster.Index, npc.Index], Resolve, GenerationOf);
            framesA.Clear();
            check(ViewportTables.FlushMonsterAppearances(23061, Resolve, GenerationOf) == 1,
                "scene3: 新代重新出现（NPC 已发过不重发）");
            check(framesA.Count == 1 && framesA[0][3] == 0x13,
                "scene3: 新代出现帧只此一条");
            check(ViewportTables.TryGetMineGeneration(23061, monsterIndex, out int refreshed) && refreshed == newGeneration,
                "scene3: 攻击校验看到的是新代代别");

            // ---- 场景 4：怪物事件广播只发当代观察者 ----
            framesA.Clear();
            // 观察者 A 条目代别与事件代别一致才收（经 PlayerObservers + 反查代别）。
            // 模拟：把 A 条目代别回拨成旧代，广播旧代事件应命中、广播新代事件应被代别门拦下 ——
            // 反过来验证代别门真的在比对（防恒真）。
            Viewport viewportOfA = ViewportTables.GetOrCreate(23061);
            for (int i = 0; i < ViewportTables.SlotCount; i++)
            {
                if (viewportOfA.Mine[i].Number == monsterIndex) { viewportOfA.Mine[i].Generation = generation; }
            }
            bool oldGenerationDelivered = DeliversToObserver(monsterIndex, generation, 23061, Resolve);
            bool newGenerationDelivered = DeliversToObserver(monsterIndex, newGeneration, 23061, Resolve);
            check(oldGenerationDelivered && !newGenerationDelivered,
                "scene4: 广播代别门 —— 观察者 A 条目记的是旧代 ⇒ 旧代事件可达、新代事件被拦");
            for (int i = 0; i < ViewportTables.SlotCount; i++)
            {
                if (viewportOfA.Mine[i].Number == monsterIndex) { viewportOfA.Mine[i].Generation = newGeneration; }
            }

            // ---- 场景 5：离场收割（距离）与 B 侧修剪 ----
            playerA.TrySet("X", (short)60); // 走远：距怪物 50 格
            framesA.Clear();
            ViewportTables.Tick(23061, playerA, Resolve); // 收割标记 + 移除帧落地同拍
            check(viewportA.Mine.Where(s => s.Occupied).All(s => s.Number != monsterIndex),
                "scene5: 超距怪物条目被收割并落地（B5BF0 子集；Tick 含 flush）");
            check(framesA.Any(f => f.Length >= 6 && f[0] == 0xC1 && f[2] == 0x14
                    && f[4] == (byte)(monsterIndex >> 8) && f[5] == (byte)monsterIndex),
                "scene5: 超距移除帧在本拍发出");
            // B 侧（怪物的观察者名单）由 PruneSeers 修剪 —— 与宿主 TickViewports 收尾一致；
            // 玩家侧收割只动玩家自己的 A 条目，不越权改对方 B。
            int pruned = ViewportTables.PruneSeers(monster, Resolve);
            check(pruned >= 1 && ViewportTables.GetOrCreate(monster.Index).Count2 == 0
                && !ViewportTables.PlayerObservers(monsterIndex).Contains(23061)
                && !ViewportTables.IsSeenByPlayer(monsterIndex, 23061),
                $"scene5: B 侧修剪移除失效观察者（pruned={pruned}），走远后双向关系都不再命中玩家 A");
            playerA.TrySet("X", (short)10);

            // ---- 场景 6：断线 ⇒ 收割 + 修剪双侧清理（槽位复用不串档）----
            ViewportTables.PopulateNearby(playerA, [23062, monster.Index, npc.Index], Resolve, GenerationOf);
            ViewportTables.FlushMonsterAppearances(23061, Resolve, GenerationOf);
            check(ViewportTables.IsSeenByPlayer(monsterIndex, 23061), "scene6: 复入场后成员关系重建");
            GameObjectStorage.TrySetI32(playerA, GameObjectProperties.Connected, 0); // 断线（Connected != 3）
            // 生产断线路径：SessionSlotReleased ⇒ ViewportTables.Release 清自己的表（原版 = 对象
            // teardown 调 gObjViewportClose + gObjClearViewport）；B 侧由怪物侧修剪收口。
            ViewportTables.Release(23061);
            ViewportTables.PruneSeers(monster, Resolve);
            ViewportTables.PruneSeers(npc, Resolve);
            check(!ViewportTables.IsSeenByPlayer(monsterIndex, 23061)
                && !ViewportTables.IsSeenByPlayer(npc.Index, 23061),
                "scene6: 断线 ⇒ 怪物/NPC 的 B 侧观察者关系被修剪");
            check(ViewportTables.TryGet(23061) is null,
                "scene6: 玩家 A 自己的视口表随槽释放整体回收（槽位复用不继承旧成员）");
            GameObjectStorage.TrySetI32(playerA, GameObjectProperties.Connected, (int)SessionState.InGame);

            // ---- 场景 7：非玩家容量门槛（玩家看非玩家 ≥ 50 拒）----
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            ViewportTables.GetOrCreate(23061);
            int accepted = 0;
            for (int i = 0; i < 60; i++)
            {
                if (ViewportTables.EnqueueMine(23061, GameObject.ObjectTypeUser, 5000 + i,
                        ViewportTables.EntryMonster, 0, generation))
                {
                    accepted++;
                }
            }
            check(accepted == ViewportTables.NonPlayerCap && ViewportTables.NonPlayerCapSkips == 10,
                $"scene7: 玩家看非玩家容量 50 —— 60 次入队恰收 {accepted}（NonPlayerCap=50，拒 10 记账）");

            // ---- 场景 8：并发交错（维护 tick × 入队 × 关闭 × 读校验）—— 无异常、无重复成员 ----
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            ViewportTables.PopulateNearby(playerA, [monster.Index], Resolve, GenerationOf);
            var workers = new List<Exception>();
            void Guard(Action action)
            {
                try { action(); }
                catch (Exception ex) { lock (workers) { workers.Add(ex); } }
            }
            var tasks = new[]
            {
                Task.Run(() => Guard(() =>
                {
                    for (int i = 0; i < 200; i++) { ViewportTables.Tick(23061, playerA, Resolve); }
                })),
                Task.Run(() => Guard(() =>
                {
                    for (int i = 0; i < 200; i++)
                    {
                        ViewportTables.PopulateNearby(playerA, [monster.Index], Resolve, GenerationOf);
                    }
                })),
                Task.Run(() => Guard(() =>
                {
                    for (int i = 0; i < 200; i++)
                    {
                        _ = ViewportTables.TryGetMineGeneration(23061, monsterIndex, out _);
                        _ = ViewportTables.PlayerObservers(monsterIndex);
                    }
                })),
                Task.Run(() => Guard(() =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        _ = ViewportTables.PruneSeers(monster, Resolve);
                        _ = ViewportTables.FlushMonsterAppearances(23061, Resolve, GenerationOf);
                    }
                })),
            };
            Task.WaitAll(tasks);
            check(workers.Count == 0, $"scene8: 四路并发交错零异常（{workers.Count} 个异常）");
            // 收尾清场后重入：成员关系仍可正确重建（无悬挂态）。
            ViewportTables.Clear();
            ViewportTables.PopulateNearby(playerA, [monster.Index], Resolve, GenerationOf);
            check(ViewportTables.TryGetMineGeneration(23061, monsterIndex, out int finalGen)
                && finalGen == newGeneration,
                "scene8: 清场重建后成员关系与代别正确（无悬挂/串档）");
        }
        finally
        {
            listener.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>复刻 GameServerHost.BroadcastMonster 的代别门判定（不经网络，只验证成员判定）。</summary>
    private static bool DeliversToObserver(int monsterIndex, int generation, int observer,
        Func<int, GameObject?> resolve)
    {
        foreach (int candidate in ViewportTables.PlayerObservers(monsterIndex))
        {
            if (candidate == observer
                && ViewportTables.TryGetMineGeneration(observer, monsterIndex, out int seen)
                && seen == generation)
            {
                return true;
            }
        }
        _ = resolve;
        return false;
    }
}
