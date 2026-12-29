namespace MuServer.GameServer;

/// <summary>
/// ★ <b>技能效果表</b> —— 原版全局 <c>qword_144556418</c>（<c>2584</c> 字节/条）。
///
/// <para><b>一手证据</b>（<c>GetSkillEffect</c> 的实现 <c>sub_14003DC30</c> 逐字）：</para>
/// <code>
/// if (n0xBB7 &gt; 0xBB7) return 0xFFFFFFFF;                 // 索引域：0..2999
/// v1 = 2584LL * n0xBB7;
/// if (*(DWORD*)(v1 + qword_144556418) &gt; 0xBB7u) return 0xFFFFFFFF;   // +0 = 自索引有效性
/// else return *(unsigned int*)(v1 + qword_144556418 + 288);          // +288 = 返回值
/// </code>
///
/// <para>⇒ 本表只需两个字段（<c>+0</c> 自索引、<c>+288</c> 值）。<b>与效果定义表同理</b>，
/// 表的<b>数据来源</b>（哪个文件 → 这两字段）未取证 ⇒ 做成显式注入点；
/// 未装载时 <c>GetSkillEffect</c> 恒返 <c>-1</c>（= 原版「无效索引」的返回值），
/// 并可用 <see cref="IsLoaded"/> 区分「无表」与「真无效」。</para>
/// </summary>
internal static class GameObjectSkillTable
{
    /// <summary>单条记录字节数 —— 二进制 <c>2584 * index</c>。</summary>
    public const int RecordSize = 2584;

    /// <summary>自索引字段偏移（u32）—— 有效性判据 <c>&lt;= 0xBB7</c>。</summary>
    public const int SelfIndexOffset = 0;

    /// <summary>返回值字段偏移（u32）—— 即 <c>GetSkillEffect</c> 的返回。</summary>
    public const int ValueOffset = 288;

    /// <summary>技能索引上限（含）—— 二进制 <c>0xBB7</c> = 2999。</summary>
    public const int MaxSkillIndex = 0xBB7;

    /// <summary>失败/无效返回值 —— 二进制 <c>0xFFFFFFFF</c>。</summary>
    public const int Invalid = -1;

    private static Dictionary<int, int>? _byIndex;

    /// <summary>表是否已装载 —— <c>false</c> 时 <c>GetSkillEffect</c> 恒 <c>-1</c>（已登记分叉）。</summary>
    public static bool IsLoaded => _byIndex is not null;

    /// <summary>已装载条目数。</summary>
    public static int Count => _byIndex?.Count ?? 0;

    /// <summary>装载 —— 注入点（自索引 → <c>+288</c> 值）。</summary>
    public static void Load(IEnumerable<KeyValuePair<int, int>> entries)
    {
        var map = new Dictionary<int, int>();
        foreach (KeyValuePair<int, int> entry in entries)
        {
            map[entry.Key] = entry.Value;
        }
        _byIndex = map;
    }

    /// <summary>清空（自检复位用）。</summary>
    public static void Clear() => _byIndex = null;

    /// <summary>查索引 → 值；表未装载或未登记 ⇒ <c>false</c>。</summary>
    public static bool TryGet(int index, out int value)
    {
        if (_byIndex is not null && _byIndex.TryGetValue(index, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }
}