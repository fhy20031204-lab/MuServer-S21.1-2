namespace MuServer.GameServer;

internal static class SelfTestMonsterCombat
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("monster-combat: " + message); }
        }
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-monster-combat"));
        var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
        try
        {
            var objects = new GameObjectTable(listener);
            var definition = new MonsterDefinition(0, 1, 100, 0, 0,
                new Dictionary<string, int> { ["AttackRange"] = 1, ["ViewRange"] = 8, ["MoveSpeed"] = 100 }, 100);
            var spawn = new MonsterSpawn(0, GameObject.ObjectTypeMonster, 0, 0, 10, 10, 10, 10, 0, 1, 0, 0);
            using (var world = new MonsterWorld(objects, new Dictionary<int, MonsterDefinition> { [0] = definition },
                [spawn], (_, _, _) => true))
            {
                world.Tick(0);
                GameObject entity = objects.NonPlayerSnapshot().Single();
                var stats = new PveStats(GameObject.ObjectTypeUser, 1, new Dictionary<int, int>(), 0);
                var first = new MonsterPlayer(23000, new object(), 0, 11, 10, 0, true, stats);
                var second = first with { Index = 23001, Identity = new object() };
                int generation = world.CaptureViews().Single().Generation;
                Check(!world.TryHit(entity.Index, generation, first with { Alive = false }, 10, 0).Applied,
                    "dead player cannot contribute damage");
                Check(!world.TryHit(entity.Index, generation, first with { Map = 1 }, 10, 0).Applied,
                    "cross-map damage rejected");
                Check(!world.TryHit(entity.Index, generation, first with { X = 30 }, 10, 0).Applied,
                    "out-of-range damage rejected");
                Check(world.TryHit(entity.Index, generation, first, 40, 1) is { Applied: true, Killed: false, Life: 60 },
                    "nonlethal damage changes authoritative HP");
                Check(world.TryHit(entity.Index, generation, second, 1000, 2) is { Applied: true, Killed: true, Damage: 60, Life: 0 },
                    "overkill only credits remaining HP");
                Check(!world.TryHit(entity.Index, generation, second, 1000, 3).Applied,
                    "duplicate lethal attack rejected");
                MonsterKilled killed = world.DrainEvents().OfType<MonsterKilled>().Single();
                Check(killed.Contributions.Count == 2 && killed.Contributions[0].Player.Index == second.Index
                    && killed.Contributions.Sum(c => c.Damage) == 100, "death event retains bounded damage credits");
                Check(world.DrainEvents().Count == 0, "death event drains once");
                world.Tick(1002);
                Check(world.ActiveCount == 0, "strict regen deadline holds at equality");
                world.Tick(1003);
                Check(world.ActiveCount == 1 && world.CaptureViews().Single().Generation == generation + 1,
                    "respawn advances generation");
                Check(!world.TryHit(entity.Index, generation, first, 100, 1004).Applied,
                    "late old-generation attack cannot hit replacement life");
                for (int cycle = 0; cycle < 25; cycle++)
                {
                    int gen = world.CaptureViews().Single().Generation;
                    long now = 2000L + cycle * 1100;
                    MonsterHit hit = world.TryHit(entity.Index, gen, first, 100, now);
                    MonsterKilled death = world.DrainEvents().OfType<MonsterKilled>().Single();
                    Check(hit.Killed && death.Contributions.Count == 1 && death.Contributions[0].Damage == 100,
                        "respawn clears previous-life contributions");
                    world.Tick(now + 1001);
                    Check(objects.NonPlayerSnapshot().Count == 1 && ReferenceEquals(objects.GetUser(entity.Index), entity),
                        "ordinary respawn retains exactly one resident slot");
                }
            }
            Check(objects.NonPlayerSnapshot().Count == 0, "world disposal releases its retained resident slot");
        }
        finally { listener.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        return checks;
    }
}
