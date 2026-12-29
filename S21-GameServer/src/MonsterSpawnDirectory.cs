using System.Globalization;
using System.Text.RegularExpressions;

namespace MuServer.GameServer;

internal sealed record MonsterMapSpawnLoad(int Map, string Status, string? File, int Rows,
    int Capacity, int DeferredEvents, string? Error);

internal sealed record MonsterDirectoryLoad(IReadOnlyList<MonsterSpawn> Spawns,
    IReadOnlyList<MonsterMapSpawnLoad> Maps)
{
    public int DeferredEvents => Maps.Sum(map => map.DeferredEvents);
}

/// <summary>Loads configured map files; filenames alone never enable a map unless "all" is requested.</summary>
internal static class MonsterSpawnDirectory
{
    /// <summary><c>MonsterSetBaseMaps=all</c>：装载目录内全部合法 map 文件（默认部署值）。</summary>
    public const string AllMaps = "all";

    // 原版 sub_1403D9AD0 只检查文件名前 6 字节 = 三位数字 + " - "，不要求非空 map 名；
    // 源包里 26 份 "NNN - .xml" 因此也是合法部署件（`.*` 而不是 `.+`）。
    private static readonly Regex MapFile = new("^(?<map>[0-9]{3}) - .*\\.xml$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsAllMaps(string value)
        => string.Equals(value.Trim(), AllMaps, StringComparison.OrdinalIgnoreCase);

    public static string? ResolveDirectory(string configured, string baseDirectory, out string[] tried)
    {
        ArgumentException.ThrowIfNullOrEmpty(configured, nameof(configured));
        char sep = Path.DirectorySeparatorChar;
        string normalized = configured.Replace('/', sep).Replace('\\', sep);
        string marker = sep + "Data" + sep;
        int at = normalized.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        string tail = at >= 0 ? normalized[(at + 1)..]
            : Path.Combine("Data", Path.GetFileName(normalized));
        string[] candidates = [configured, Path.Combine(baseDirectory, tail)];
        tried = candidates;
        return candidates.FirstOrDefault(Directory.Exists);
    }

    public static IReadOnlyList<int> ParseMapList(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) { throw new InvalidDataException("MonsterSetBaseMaps is empty"); }
        var maps = new List<int>();
        var seen = new HashSet<int>();
        foreach (string token in value.Split(',', StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int map)
                || map < 0 || map >= MapCollisionTables.MapSlotCount || !seen.Add(map))
            {
                throw new InvalidDataException($"Invalid or duplicate MonsterSetBase map id: '{token}'");
            }
            maps.Add(map);
        }
        return maps;
    }

    public static MonsterDirectoryLoad Load(string directory, string mapsText)
    {
        Dictionary<int, string[]> candidates = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.xml", SearchOption.TopDirectoryOnly)
                .Select(path => (Path: path, Match: MapFile.Match(Path.GetFileName(path))))
                .Where(item => item.Match.Success)
                .Select(item => (item.Path, Map: int.Parse(item.Match.Groups["map"].Value, CultureInfo.InvariantCulture)))
                .Where(item => item.Map < MapCollisionTables.MapSlotCount)
                .GroupBy(item => item.Map)
                .ToDictionary(group => group.Key,
                    group => group.Select(item => item.Path).Order(StringComparer.OrdinalIgnoreCase).ToArray())
            : [];
        IReadOnlyList<int> maps = IsAllMaps(mapsText)
            ? candidates.Keys.Order().ToArray()
            : ParseMapList(mapsText);
        var allSpawns = new List<MonsterSpawn>();
        var reports = new List<MonsterMapSpawnLoad>(maps.Count);

        foreach (int map in maps)
        {
            if (!candidates.TryGetValue(map, out string[]? files) || files.Length == 0)
            {
                reports.Add(new(map, "missing", null, 0, 0, 0, "No matching map file"));
                continue;
            }
            // 原版 sub_1403D9AD0 以 map id 为键去重：同 id 的后续文件直接跳过。
            // 本仓按文件名的 OrdinalIgnoreCase 序取第一份并留下 WARN 文本（源包 123..127
            // 各有一对 Cubera/Kubera 重名件）；不再把整图判为 ambiguous 而丢图。
            string? duplicateNote = files.Length > 1
                ? $"duplicate map files ignored: {string.Join(", ", files.Skip(1).Select(Path.GetFileName))}"
                : null;
            try
            {
                IReadOnlyList<MonsterSpawn> spawns = MonsterSpawnData.LoadSpawns(files[0], map, out int events);
                int capacity = spawns.Sum(spawn => spawn.Quantity);
                allSpawns.AddRange(spawns);
                reports.Add(new(map, "loaded", files[0], spawns.Count, capacity, events, duplicateNote));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or System.Xml.XmlException or InvalidDataException or InvalidOperationException or OverflowException)
            {
                reports.Add(new(map, "invalid", files[0], 0, 0, 0, exception.Message));
            }
        }

        int total = allSpawns.Sum(spawn => spawn.Quantity);
        if (total > GameObjectTable.NonPlayerSlotCount)
        {
            throw new InvalidDataException($"Configured MonsterSetBase capacity {total} exceeds {GameObjectTable.NonPlayerSlotCount}");
        }
        return new(allSpawns, reports);
    }
}
