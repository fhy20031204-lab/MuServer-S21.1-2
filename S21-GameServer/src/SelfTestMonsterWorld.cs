namespace MuServer.GameServer;

internal static class SelfTestMonsterWorld
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("monster-world: " + message); }
        }
        string root = Path.Combine(AppContext.BaseDirectory, "Data", "Monster");
        var definitions = MonsterSpawnData.LoadDefinitions(Path.Combine(root, "Monster.xml"));
        var spawns = MonsterSpawnData.LoadSpawns(Path.Combine(root, "MonsterSetBase", "000 - Lorencia.xml"), 0, out int events);
        Check(definitions.Count == 900 && definitions[0].MaxLife == 100 && definitions[0].RegenSeconds == 10,
            "shipped S21 definitions parsed with native values");
        Check(spawns.Count == 39 && spawns.Sum(p => p.Quantity) == 320 && events == 0,
            "shipped Lorencia includes 30 NPCs and 290 monsters");
        string fixture = Path.GetTempFileName();
        try
        {
            const string point = "<Config Class=\"0\" Range=\"0\" PositionX=\"10\" PositionY=\"11\" Direction=\"-1\" Element=\"0\" RewpawnTime=\"2500\"/>";
            File.WriteAllText(fixture, "<MonsterSetBase><MONSTER>" + point + "</MONSTER><EVENT>" + point + "</EVENT></MonsterSetBase>");
            var parsed = MonsterSpawnData.LoadSpawns(fixture, 0, out int deferred);
            Check(parsed.Count == 1 && deferred == 1 && parsed[0].RespawnMilliseconds == 2500
                && parsed[0].RandomAroundPoint,
                "MONSTER parser preserves millisecond override and defers EVENT");
            File.WriteAllText(fixture, "<MonsterSetBase><SPOT><Config Class=\"0\" Range=\"0\" BeginPosX=\"10\" BeginPosY=\"10\" EndPosX=\"9\" EndPosY=\"11\" Direction=\"0\" Element=\"0\" Quantity=\"1\"/></SPOT></MonsterSetBase>");
            // 原版 strtol 不校验 Begin/End 顺序；源包确有反向矩形。本仓归一为 [min,max] 后装载，
            // 不再拒收整张图（否则 100/110/134-137 等部署件会丢图）。
            var normalizedRectangle = MonsterSpawnData.LoadSpawns(fixture, 0, out _);
            Check(normalizedRectangle.Count == 1 && normalizedRectangle[0].BeginX == 9
                && normalizedRectangle[0].EndX == 10 && normalizedRectangle[0].BeginY == 10
                && normalizedRectangle[0].EndY == 11,
                "reversed rectangle is normalized instead of producing an invalid random range");
            File.WriteAllBytes(fixture, [0, 0, 0, 1]);
            TerrainBitmap safeZone = TerrainBitmap.Load(fixture);
            Check(safeZone.IsWalkable(0, 0) && !safeZone.CanSpawnMonster(0, 0),
                "monster placement excludes safe zones that player walking allows");
            Check(safeZone.IsSafeZone(0, 0) && !safeZone.CanFightAt(0, 0)
                && !safeZone.IsSafeZone(-1, 0) && !safeZone.CanFightAt(-1, 0),
                "safe-zone mask and known-map bounds independently close the combat position gate");
            Check(MapCollisionTables.CanFightAt(244, 10, 10),
                "missing terrain in a valid map follows movement pass-through behavior for combat");
            Check(!MapCollisionTables.CanFightAt(300, 10, 10)
                && !MapCollisionTables.CanFightAt(244, -1, 10) && !MapCollisionTables.CanFightAt(244, 256, 10),
                "missing terrain does not bypass map or wire-coordinate bounds");
        }
        finally { File.Delete(fixture); }
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-monster-world"));
        var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
        try
        {
            var objects = new GameObjectTable(listener);
            GameObject? disposedMonster = null;
            using (var world = new MonsterWorld(objects, definitions, spawns, (_, _, _) => true, new Random(21)))
            {
                world.Tick(0);
                var entities = objects.NonPlayerSnapshot();
                Check(world.ActiveCount == 320 && entities.Count == 320, "actual table produces all configured entities");
                GameObject npc = entities.First(e => Read(e, "Type") == GameObject.ObjectTypeNpc);
                Check(!world.NotifyDeath(npc, 0), "NPC does not enter ordinary monster respawn");
                GameObject monster = entities.First(e => Read(e, "Type") == GameObject.ObjectTypeMonster);
                disposedMonster = monster;
                Check(DynamicMapOccupancy.HasReservation(monster), "published monster owns a runtime bit-2 cell reservation");
                int cls = Read(monster, "Class");
                long delay = (long)definitions[cls].RegenSeconds * 1000;
                Check(GameServerHost.IsAliveForMonsterCombat(monster),
                    "positive Life is sufficient for combat alive state regardless of terrain");
                monster.TrySet("Life", 0.5f);
                Check(GameServerHost.IsAliveForMonsterCombat(monster),
                    "any positive fractional Life remains alive");
                monster.TrySet("Life", definitions[cls].MaxLife);
                Check(Read(monster, "Live") == 1 && Read(monster, "State") == 1
                    && Read(monster, "MaxRegenTime") == delay, "native initial life and regen fields");
                Check(world.NotifyDeath(monster, 100) && !world.NotifyDeath(monster, 100), "death is idempotent");
                Check(Read(monster, "State") == 4 && Read(monster, "Live") == 0
                    && RawDieRegen(monster) == 1 && world.ActiveCount == 319
                    && DynamicMapOccupancy.HasReservation(monster),
                    "dead resident keeps its reserved cell until actual respawn or object release");
                world.Tick(100 + delay + 1000);
                Check(RawDieRegen(monster) == 1, "strict boundary does not respawn at delay +1000");
                world.Tick(101 + delay + 1000);
                Check(Read(monster, "State") == 1 && Read(monster, "Live") == 1
                    && RawDieRegen(monster) == 0 && world.ActiveCount == 320
                    && DynamicMapOccupancy.HasReservation(monster), "respawn restores population and cell reservation");
                Check(ReferenceEquals(objects.GetUser(monster.Index), monster)
                    && Read(monster, "Life") == definitions[cls].MaxLife, "respawn keeps slot identity and restores HP");
                monster.TrySet("Life", 0f);
                world.Tick(100000);
                Check(RawDieRegen(monster) == 1, "tick observes future combat HP writes");
            }
            Check(objects.NonPlayerSnapshot().Count == 0
                && disposedMonster is not null && !DynamicMapOccupancy.HasReservation(disposedMonster),
                "shutdown releases resident slots and their cell reservations");

            var single = new MonsterSpawn(0, GameObject.ObjectTypeMonster, 0, 0, 10, 10, 10, 10, 2, 1, 0, 0);
            bool walkable = false;
            using var probe = new MonsterWorld(objects, definitions, [single], (_, _, _) => walkable, new Random(1));
            probe.Tick(0);
            Check(probe.ActiveCount == 0, "blocked positions are not published");
            walkable = true;
            probe.Tick(100);
            GameObject entity = objects.NonPlayerSnapshot().Single();
            Check(Read(entity, "X") == 10 && Read(entity, "Dir") == 2
                && Read(entity, "MaxRegenTime") == 0, "zero-millisecond override is preserved");
            probe.NotifyDeath(entity, 100);
            walkable = false;
            probe.Tick(1101);
            Check(RawDieRegen(entity) == 2 && Read(entity, "State") == 8 && probe.ActiveCount == 0,
                "blocked respawn stays pending in native state 8");
            walkable = true;
            probe.Tick(1200);
            Check(probe.ActiveCount == 1 && RawDieRegen(entity) == 0, "pending respawn retries after collision clears");

            bool rejected = false;
            try { using var invalid = new MonsterWorld(objects, definitions, [single with { Class = 65535 }]); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "missing class rejected before publishing any objects");
            rejected = false;
            try { using var invalid = new MonsterWorld(objects, definitions, [single with { Map = 102 }]); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "DSF map is not treated as ordinary regen");
            bool warningLogged = false;
            bool loaded = GameServerHost.TryLoadMonsterWorld(() =>
            {
                using var invalid = new MonsterWorld(objects, definitions, [single with { Map = 102 }]);
            }, _ => warningLogged = true);
            Check(!loaded && warningLogged,
                "host load wrapper logs InvalidDataException and returns through startup degradation");
            using (var afterFallback = new MonsterWorld(objects, definitions, [single],
                (_, _, _) => true, new Random(4)))
            {
                afterFallback.Tick(0);
                Check(afterFallback.ActiveCount == 1,
                    "world initialization continues after the invalid-data fallback path");
            }
            using (var missingTerrainSpawn = new MonsterWorld(objects, definitions,
                [single with { Map = 244 }], random: new Random(4)))
            {
                missingTerrainSpawn.Tick(0);
                Check(missingTerrainSpawn.ActiveCount == 0 && missingTerrainSpawn.CaptureViews().Count == 0,
                    "missing terrain keeps production spawn pending and publishes no ghost monster");
            }
            var offset = single with { BeginX = 20, EndX = 20, RespawnMilliseconds = 2500 };
            using var overrideWorld = new MonsterWorld(objects, definitions, [offset], (_, _, _) => true);
            overrideWorld.Tick(0);
            GameObject custom = objects.NonPlayerSnapshot().Single(e => Read(e, "X") == 20);
            Check(Read(custom, "MaxRegenTime") == 2500, "nonzero override is not multiplied by 1000");
            overrideWorld.NotifyDeath(custom, 0);
            overrideWorld.Tick(3500);
            Check(RawDieRegen(custom) == 1, "override boundary includes extra 1000ms");
            overrideWorld.Tick(3501);
            Check(RawDieRegen(custom) == 0, "override respawns after strict deadline");
            using var npcWorld = new MonsterWorld(objects, definitions,
                [single with { Class = 226, ObjectType = GameObject.ObjectTypeNpc, BeginX = 30, EndX = 30 }],
                (_, _, _) => false);
            npcWorld.Tick(0);
            Check(npcWorld.ActiveCount == 1, "fixed NPC placement bypasses terrain collision");
            using var pointWorld = new MonsterWorld(objects, definitions,
                [single with { BeginX = 40, EndX = 40, BeginY = 40, EndY = 40, RandomAroundPoint = true }],
                (_, x, y) => x is >= 37 and < 43 && y is >= 37 and < 43 && (x != 40 || y != 40), new Random(9));
            pointWorld.Tick(0);
            Check(pointWorld.ActiveCount == 1, "MONSTER can use a nearby tile when its center is blocked");

            bool movementAllowed = false;
            using var independentGates = new MonsterWorld(objects, definitions, [single with { BeginX = 50, EndX = 50,
                BeginY = 50, EndY = 50 }], (_, _, _) => movementAllowed, new Random(3), (_, _, _) => true);
            independentGates.Tick(0);
            GameObject moving = objects.NonPlayerSnapshot().Single(e => Read(e, "X") == 50);
            moving.TrySet("ViewRange", 20);
            moving.TrySet("AttackRange", 0);
            moving.TrySet("MoveSpeed", 100);
            int movingGeneration = independentGates.CaptureViews().Single(v => v.Index == moving.Index).Generation;
            var safeZonePlayer = new MonsterPlayer(9000, new object(), 0, 53, 50, 0, true,
                PveStats.Capture(moving), InSafeZone: true);
            Check(safeZonePlayer.Alive && safeZonePlayer.InSafeZone,
                "safe-zone combat status is stored independently from positive-Life Alive state");
            independentGates.TickAi(800, [safeZonePlayer]);
            Check(Read(moving, "TargetNumber") == -1
                && independentGates.DrainEvents().All(e => e is not MonsterAttack),
                "AI does not select or attack a living player in a safe zone");
            MonsterHit safeZoneHit = independentGates.TryHit(moving.Index, movingGeneration, safeZonePlayer, 10, 850);
            Check(!safeZoneHit.Applied, "TryHit rejects a safe-zone attacker while preserving Alive");
            independentGates.TickAi(1000, [new MonsterPlayer(9000, new object(), 0, 53, 50, 0, true,
                PveStats.Capture(moving))]);
            Check(independentGates.ActiveCount == 1 && Read(moving, "X") == 50,
                "spawn gate can publish an entity while a blocked movement gate prevents stepping");
            movementAllowed = true;
            independentGates.TickAi(1200, [new MonsterPlayer(9000, new object(), 0, 53, 50, 0, true,
                PveStats.Capture(moving))]);
            Check((Read(moving, "X") != 50 || Read(moving, "Y") != 50)
                && DynamicMapOccupancy.HasReservation(moving)
                && DynamicMapOccupancy.IsOccupied(Read(moving, "Map"), Read(moving, "X"), Read(moving, "Y")),
                "movement proceeds when terrain allows a step and migrates its runtime cell reservation");

            using var missingTerrainWorld = new MonsterWorld(objects, definitions,
                [single with { Map = 244, BeginX = 70, EndX = 70, BeginY = 70, EndY = 70 }],
                (_, _, _) => true, new Random(5), (_, _, _) => true);
            missingTerrainWorld.Tick(0);
            GameObject missingMapMonster = objects.NonPlayerSnapshot().Single(e => Read(e, "Map") == 244);
            var ordinaryPlayer = new MonsterPlayer(9001, new object(), 244, 71, 70, 0, true,
                PveStats.Capture(missingMapMonster));
            bool normalCombatTile = MapCollisionTables.CanFightAt(ordinaryPlayer.Map, ordinaryPlayer.X, ordinaryPlayer.Y);
            int missingMapGeneration = missingTerrainWorld.CaptureViews()
                .Single(v => v.Index == missingMapMonster.Index).Generation;
            MonsterHit missingMapHit = missingTerrainWorld.TryHit(missingMapMonster.Index, missingMapGeneration,
                ordinaryPlayer, 10, 100);
            Check(GameServerHost.IsAliveForMonsterCombat(missingMapMonster) && normalCombatTile
                && missingMapHit.Applied,
                "missing terrain keeps positive-Life players alive and permits normal combat through pass-through movement semantics");
        }
        finally { listener.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        return checks;
    }

    private static int Read(GameObject entity, string name)
        => entity.TryGet(name, out object? value) ? Convert.ToInt32(value) : throw new InvalidOperationException(name);
    private static byte RawDieRegen(GameObject entity)
        => GameObjectStorage.TryGetU8(entity, 562, out byte value) ? value : throw new InvalidOperationException("DieRegen");
}
