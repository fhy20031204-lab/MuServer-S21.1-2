namespace MuServer.GameServer;

internal static class SelfTestMonsterSpawnDirectory
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException(message); }
        }

        IReadOnlyList<int> maps = MonsterSpawnDirectory.ParseMapList("0, 1,2,4");
        Check(maps.SequenceEqual(new[] { 0, 1, 2, 4 }), "Explicit map list order retained");
        string legacyConfig = Path.Combine(Path.GetTempPath(), "gs-spawn-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            File.WriteAllText(legacyConfig, "[GameServerInfo]\nMonsterSetBaseDataPath=custom.xml\nMonsterSetBaseMap=4\n");
            var legacy = GameServerConfig.Load(legacyConfig);
            Check(legacy.MonsterSetBaseMaps.Length == 0 && legacy.MonsterSetBaseDataPath == "custom.xml"
                && legacy.MonsterSetBaseMap == 4, "explicit legacy single-file deployment is not silently replaced");
            File.AppendAllText(legacyConfig, "MonsterSetBaseMaps=0,4\n");
            Check(GameServerConfig.Load(legacyConfig).MonsterSetBaseMaps == "0,4", "explicit map whitelist enables directory mode");
        }
        finally { File.Delete(legacyConfig); }
        foreach (string invalid in new[] { "", "0,0", "245", "-1", "x" })
        {
            bool rejected = false;
            try { MonsterSpawnDirectory.ParseMapList(invalid); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, $"Invalid map list rejected: {invalid}");
        }

        string directory = Path.Combine(AppContext.BaseDirectory, "Data", "Monster", "MonsterSetBase");
        MonsterDirectoryLoad load = MonsterSpawnDirectory.Load(directory, "0,1,2,4");
        Check(load.Maps.Count == 4 && load.Maps.All(map => map.Status == "loaded"), "All configured shipped files load");
        Check(load.Maps.Select(map => map.Map).SequenceEqual(new[] { 0, 1, 2, 4 }), "Only configured map ids are selected");
        Check(load.Maps.Sum(map => map.Capacity) == 1531, "Verified S21 spawn capacity is preserved");
        Check(load.DeferredEvents == 0, "No EVENT rows enter the ordinary map batch");
        Check(load.Spawns.All(spawn => spawn.Map is 0 or 1 or 2 or 4), "Every spawn retains its map id");

        MonsterDirectoryLoad missing = MonsterSpawnDirectory.Load(directory, "200");
        Check(missing.Maps.Single().Status == "missing" && missing.Spawns.Count == 0,
            "Missing map configuration is reported without inventing spawn data");
        return checks;
    }
}
