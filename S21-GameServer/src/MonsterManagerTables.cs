namespace MuServer.GameServer;

/// <summary>
/// 怪物管理/精英/背刺三张表。
///
/// <para><b>一手证据</b>（<c>GameServer_pseudo</c>）：</para>
/// <list type="bullet">
/// <item><c>MonsterManager</c> = <c>sub_1403D9800</c>：段号后逐行 <c>MapId Name</c>，
/// 写入 <c>std::map&lt;int,string&gt;</c>（同键后者被 map 插入语义丢弃，即首行为准）；无越界门。</item>
/// <item><c>EliteMonster</c> = <c>sub_140206E30</c>：段号 = debuff 类型，仅接受 <c>0..4</c>
/// （<c>n5 &gt;= 0 &amp;&amp; n5 &lt; 5</c>）；每行 7 列
/// <c>Effect EffectA EffectB EffectC EffectD EffectTime EffectRate</c>，同段多行按 vector 追加。</item>
/// <item><c>BackSpining</c> = <c>sub_140284C60</c>：段号 0；每行 <c>MonsterClass Distance</c>；
/// 表容量 <c>0x7D0</c>（2000），<c>class &gt; 0x7CF</c> 原版打
/// <c>[BackSpining][Load] error class overflow</c> 后致命；同键后者覆盖。</item>
/// </list>
///
/// <para><b>本仓差异</b>：越界/重复一律 WARN + 拒收该行（不 fatal、不静默覆盖）。
/// 三表当前<b>均无消费面</b>，只暴露 <c>TryGet</c>，不代表已接线玩法。</para>
/// </summary>
internal sealed class MonsterManagerTable
{
    public const int NativeSlotCount = 0; // 原版 std::map 动态节点，无固定槽位/越界门

    private readonly Dictionary<int, string> _names;

    private MonsterManagerTable(Dictionary<int, string> names, MonsterTableReport report)
    {
        _names = names;
        Report = report;
    }

    public MonsterTableReport Report { get; }

    public IReadOnlyDictionary<int, string> Names => _names;

    public bool TryGetName(int map, out string name) => _names.TryGetValue(map, out name!);

    public static MonsterManagerTable Load(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var names = new Dictionary<int, string>();
        int rows = 0, rejected = 0, duplicates = 0, outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            rows++;
            try
            {
                int map = MemScriptTableReader.IntAt(row.Tokens, 0);
                string name = MemScriptTableReader.TextAt(row.Tokens, 1);
                // 原版 sub_1403D9800 对键无上界比较（std::map<int,...>）；只拒负键。
                if (map < 0)
                {
                    outOfRange++;
                    rejected++;
                    continue;
                }
                if (!names.TryAdd(map, name))
                {
                    duplicates++;
                    rejected++;
                }
            }
            catch (FormatException) { rejected++; }
        }
        return new(names, new("MonsterManager", rows, names.Count, rejected, duplicates,
            outOfRange, document.EndSeen, null));
    }
}

/// <summary>精英怪 debuff 行（列序见 <see cref="EliteMonsterTable"/> 类注释）。</summary>
internal sealed record EliteMonsterEffect(
    int Effect, int EffectA, int EffectB, int EffectC, int EffectD, int EffectTime, int EffectRate);

internal sealed class EliteMonsterTable
{
    /// <summary>原版 <c>sub_140206E30</c> 的段号上界：<c>n5 &lt; 5</c>（0..4）。</summary>
    public const int MaxEffectType = 4;

    private readonly Dictionary<int, List<EliteMonsterEffect>> _effects;

    private EliteMonsterTable(Dictionary<int, List<EliteMonsterEffect>> effects, MonsterTableReport report)
    {
        _effects = effects;
        Report = report;
    }

    public MonsterTableReport Report { get; }

    public IReadOnlyDictionary<int, IReadOnlyList<EliteMonsterEffect>> Effects
        => _effects.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<EliteMonsterEffect>)pair.Value);

    public bool TryGet(int effectType, out IReadOnlyList<EliteMonsterEffect> effects)
    {
        if (_effects.TryGetValue(effectType, out List<EliteMonsterEffect>? found))
        {
            effects = found;
            return true;
        }
        effects = [];
        return false;
    }

    public static EliteMonsterTable Load(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var effects = new Dictionary<int, List<EliteMonsterEffect>>();
        int rows = 0, rejected = 0, outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            rows++;
            if (row.Section is < 0 or > MaxEffectType) { outOfRange++; rejected++; continue; }
            try
            {
                var effect = new EliteMonsterEffect(
                    MemScriptTableReader.IntAt(row.Tokens, 0),
                    MemScriptTableReader.IntAt(row.Tokens, 1),
                    MemScriptTableReader.IntAt(row.Tokens, 2),
                    MemScriptTableReader.IntAt(row.Tokens, 3),
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6));
                if (!effects.TryGetValue(row.Section, out List<EliteMonsterEffect>? list))
                {
                    list = [];
                    effects.Add(row.Section, list);
                }
                list.Add(effect); // 原版同段 vector 追加，重复不拒。
            }
            catch (FormatException) { rejected++; }
        }
        return new(effects, new("EliteMonster", rows, effects.Sum(pair => pair.Value.Count), rejected,
            0, outOfRange, document.EndSeen, null));
    }
}

internal sealed class BackSpiningTable
{
    /// <summary>原版 <c>sub_140284C60</c> 容量：<c>0x7D0</c> 槽，合法键 <c>0..0x7CF</c>。</summary>
    public const int NativeSlotCount = 2000;
    public const int MaxMonsterClass = NativeSlotCount - 1;

    private readonly Dictionary<int, int> _distances;

    private BackSpiningTable(Dictionary<int, int> distances, MonsterTableReport report)
    {
        _distances = distances;
        Report = report;
    }

    public MonsterTableReport Report { get; }

    public IReadOnlyDictionary<int, int> Distances => _distances;

    public bool TryGet(int monsterClass, out int distance) => _distances.TryGetValue(monsterClass, out distance);

    public static BackSpiningTable Load(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var distances = new Dictionary<int, int>();
        int rows = 0, rejected = 0, duplicates = 0, outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            rows++;
            try
            {
                int monsterClass = MemScriptTableReader.IntAt(row.Tokens, 0);
                int distance = MemScriptTableReader.IntAt(row.Tokens, 1);
                if (monsterClass is < 0 or > MaxMonsterClass)
                {
                    outOfRange++;
                    rejected++;
                    continue;
                }
                if (!distances.TryAdd(monsterClass, distance))
                {
                    duplicates++;
                    rejected++;
                }
            }
            catch (FormatException) { rejected++; }
        }
        // 原版对全 2000 槽预填 -1（dword_14711EA50[2*i] = -1），本仓不伪造未出现的条目：
        // TryGet 对未装载键恒 false。
        return new(distances, new("BackSpining", rows, distances.Count, rejected, duplicates,
            outOfRange, document.EndSeen, null));
    }
}
