namespace MuServer.GameServer;

/// <summary>
/// 怪物技能三表：<c>MonsterSkillElement</c> / <c>MonsterSkillUnit</c> / <c>MonsterSkill</c>。
/// 装载顺序与原版一致（<c>Element → Unit → Skill</c>，见 <c>GameServer_pseudo</c>）。
///
/// <para><b>一手证据</b>：</para>
/// <list type="bullet">
/// <item><c>MonsterSkillElement</c> = <c>sub_1403DC620</c>：段 0；每行
/// <c>Index Name Type SuccessRate ContinuanceTime IncAndDecType IncAndDecValue
/// NullifiedMagic CharacterClass CharacterLevel</c>；<c>Index &gt; 0xC7</c>（199）跳过；
/// 名称 <c>strcpy_s(...,0x32)</c>（≤49 字节）。</item>
/// <item><c>MonsterSkillUnit</c> = <c>sub_1403E0340</c>：段 0；每行
/// <c>Index Name TargetType ScopeType ScopeAngle ScopeValue Delay ESlot1..ESlot5</c>；
/// <c>Index &gt; 0xC7</c> 跳过；每个 ESlot 只在该元素槽位存在（<c>Index</c> 回读相等）
/// 时落引用，否则落 0；源码列本身仍被逐 token 读取。</item>
/// <item><c>MonsterSkill</c> = <c>sub_1403DF500</c>：段 0；每行
/// <c>Monster Name Type1 Unit1 … Type10 Unit10</c>；<c>Monster &gt; 0x7CF</c>（1999）跳过；
/// Unit 只在对应 Unit 表项存在时落引用，否则 0。</item>
/// </list>
///
/// <para><b>本仓差异</b>：索引越界/同键重复 WARN + 拒收（原版越界静默跳过、重复后者覆盖）。
/// 三表<b>接而未消费</b>：没有技能行为接线，只提供 <c>TryGet</c>。</para>
/// </summary>
internal sealed record MonsterSkillElementRow(
    int Index, string Name, int Type, int SuccessRate, int ContinuanceTime,
    int IncAndDecType, int IncAndDecValue, int NullifiedMagic, int CharacterClass, int CharacterLevel);

internal sealed class MonsterSkillElementTable
{
    /// <summary>原版 <c>sub_1403DC620</c> 的 <c>n0xC7</c> 上界（199）。</summary>
    public const int MaxIndex = 199;

    private readonly Dictionary<int, MonsterSkillElementRow> _rows;

    private MonsterSkillElementTable(Dictionary<int, MonsterSkillElementRow> rows, MonsterTableReport report)
    {
        _rows = rows;
        Report = report;
    }

    public MonsterTableReport Report { get; }

    public IReadOnlyDictionary<int, MonsterSkillElementRow> Rows => _rows;

    public bool TryGet(int index, out MonsterSkillElementRow row) => _rows.TryGetValue(index, out row!);

    public static MonsterSkillElementTable Load(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var rows = new Dictionary<int, MonsterSkillElementRow>();
        int count = 0, rejected = 0, duplicates = 0, outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            count++;
            try
            {
                int index = MemScriptTableReader.IntAt(row.Tokens, 0);
                if (index is < 0 or > MaxIndex) { outOfRange++; rejected++; continue; }
                var parsed = new MonsterSkillElementRow(
                    index,
                    MemScriptTableReader.TextAt(row.Tokens, 1),
                    MemScriptTableReader.IntAt(row.Tokens, 2),
                    MemScriptTableReader.IntAt(row.Tokens, 3),
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6),
                    MemScriptTableReader.IntAt(row.Tokens, 7),
                    MemScriptTableReader.IntAt(row.Tokens, 8),
                    MemScriptTableReader.IntAt(row.Tokens, 9));
                if (!rows.TryAdd(index, parsed)) { duplicates++; rejected++; }
            }
            catch (FormatException) { rejected++; }
        }
        return new(rows, new("MonsterSkillElement", count, rows.Count, rejected, duplicates,
            outOfRange, document.EndSeen, null));
    }
}

internal sealed record MonsterSkillUnitRow(
    int Index, string Name, int TargetType, int ScopeType, int ScopeAngle, int ScopeValue,
    int Delay, IReadOnlyList<int> ElementSlots);

internal sealed class MonsterSkillUnitTable
{
    public const int MaxIndex = 199;

    private readonly Dictionary<int, MonsterSkillUnitRow> _rows;

    private MonsterSkillUnitTable(Dictionary<int, MonsterSkillUnitRow> rows, MonsterTableReport report)
    {
        _rows = rows;
        Report = report;
    }

    public MonsterTableReport Report { get; }

    public IReadOnlyDictionary<int, MonsterSkillUnitRow> Rows => _rows;

    public bool TryGet(int index, out MonsterSkillUnitRow row) => _rows.TryGetValue(index, out row!);

    public static MonsterSkillUnitTable Load(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var rows = new Dictionary<int, MonsterSkillUnitRow>();
        int count = 0, rejected = 0, duplicates = 0, outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            count++;
            try
            {
                int index = MemScriptTableReader.IntAt(row.Tokens, 0);
                if (index is < 0 or > MaxIndex) { outOfRange++; rejected++; continue; }
                var slots = new int[5];
                for (int slot = 0; slot < slots.Length; slot++)
                {
                    int value = MemScriptTableReader.IntAt(row.Tokens, 7 + slot);
                    // 原版逐 token 读取；槽值 >199 时跳出并保留已读值。本仓只校验记录列，
                    // 元素存在性属于引用解析（消费面，当前未建模），原始列照存。
                    slots[slot] = value;
                }
                var parsed = new MonsterSkillUnitRow(
                    index,
                    MemScriptTableReader.TextAt(row.Tokens, 1),
                    MemScriptTableReader.IntAt(row.Tokens, 2),
                    MemScriptTableReader.IntAt(row.Tokens, 3),
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6),
                    slots);
                if (!rows.TryAdd(index, parsed)) { duplicates++; rejected++; }
            }
            catch (FormatException) { rejected++; }
        }
        return new(rows, new("MonsterSkillUnit", count, rows.Count, rejected, duplicates,
            outOfRange, document.EndSeen, null));
    }
}

internal sealed record MonsterSkillRow(
    int Monster, string Name, IReadOnlyList<int> Types, IReadOnlyList<int> Units)
{
    /// <summary>非 <c>*</c> 的 (Type,Unit) 对数；原版以 unit 引用是否解析成功计数，本仓按原始列计。</summary>
    public int PairCount => Units.Count(unit => unit >= 0);
}

internal sealed class MonsterSkillTable
{
    /// <summary>原版 <c>sub_1403DF500</c> 的 <c>n0x7CF</c> 上界（1999）。</summary>
    public const int MaxMonster = 1999;
    public const int PairSlots = 10;

    private readonly Dictionary<int, MonsterSkillRow> _rows;

    private MonsterSkillTable(Dictionary<int, MonsterSkillRow> rows, MonsterTableReport report)
    {
        _rows = rows;
        Report = report;
    }

    public MonsterTableReport Report { get; }

    public IReadOnlyDictionary<int, MonsterSkillRow> Rows => _rows;

    public bool TryGet(int monster, out MonsterSkillRow row) => _rows.TryGetValue(monster, out row!);

    public static MonsterSkillTable Load(string path)
    {
        MemScriptTableReader.ScriptDocument document = MemScriptTableReader.Read(path);
        var rows = new Dictionary<int, MonsterSkillRow>();
        int count = 0, rejected = 0, duplicates = 0, outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            count++;
            try
            {
                int monster = MemScriptTableReader.IntAt(row.Tokens, 0);
                if (monster is < 0 or > MaxMonster) { outOfRange++; rejected++; continue; }
                string name = MemScriptTableReader.TextAt(row.Tokens, 1);
                var types = new int[PairSlots];
                var units = new int[PairSlots];
                for (int pair = 0; pair < PairSlots; pair++)
                {
                    types[pair] = MemScriptTableReader.IntAt(row.Tokens, 2 + pair * 2);
                    units[pair] = MemScriptTableReader.IntAt(row.Tokens, 3 + pair * 2);
                }
                var parsed = new MonsterSkillRow(monster, name, types, units);
                if (!rows.TryAdd(monster, parsed)) { duplicates++; rejected++; }
            }
            catch (FormatException) { rejected++; }
        }
        return new(rows, new("MonsterSkill", count, rows.Count, rejected, duplicates,
            outOfRange, document.EndSeen, null));
    }
}
