namespace MuServer.GameServer;

/// <summary>
/// Evidence-backed integer fields from the 2584-byte native skill record.
/// Skill.xml writes the record header; MasterSkillTree owns the separate +408.. class blocks.
/// This table deliberately exposes only fields proven by the Skill.xml loader and CheckSkill* readers.
/// </summary>
internal static class GameObjectSkillRecordTable
{
    public const int RecordSize = 2584;
    public const int HeaderSize = 408;

    internal sealed record Definition(int SkillIndex, IReadOnlyDictionary<int, int> Fields);

    private static Dictionary<int, Dictionary<int, int>>? _records;

    public static bool IsLoaded => _records is not null;
    public static int Count => _records?.Count ?? 0;

    public static void Load(IEnumerable<Definition> definitions)
    {
        var records = new Dictionary<int, Dictionary<int, int>>();
        foreach (Definition definition in definitions)
        {
            if (definition.SkillIndex is < 0 or >= GameObjectMasterSkillTable.MaxSkillIndex + 1)
                continue;
            records[definition.SkillIndex] = new Dictionary<int, int>(definition.Fields);
        }
        _records = records;
    }

    public static void Clear() => _records = null;

    /// <summary>Read a documented dword field; unavailable/unmodeled fields return native invalid sentinel -1.</summary>
    public static int ReadField(int skillIndex, int byteOffset)
    {
        if (skillIndex is < 0 or > GameObjectMasterSkillTable.MaxSkillIndex
            || byteOffset < 0 || byteOffset >= RecordSize || (byteOffset & 3) != 0
            || _records is null
            || !_records.TryGetValue(skillIndex, out Dictionary<int, int>? fields)
            || !fields.TryGetValue(byteOffset, out int value))
        {
            return -1;
        }

        return value;
    }

}
