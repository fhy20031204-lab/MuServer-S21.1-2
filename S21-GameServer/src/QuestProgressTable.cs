namespace MuServer.GameServer;

/// <summary>
/// ★ 第一百零七轮续六：任务进度表 —— 原版 <c>sess+1904</c> 指针指向的 <b>8 B/条</b> 数组
/// （<c>[0]</c> = 任务 idx · <c>[1]</c> = 进度计数），<b>索引 = 124 B 需求记录的 <c>Number</c> 列</b>。
///
/// <para><b>三处消费者（均一手伪码）</b>：</para>
/// <list type="bullet">
/// <item><b>写 · 初始化</b> <c>sub_140429CD0</c>(263 B)：`Type 4` 行 ⇒
///   <c>sess+1900 = questId</c> · <c>progress[Number][0] = Index</c> · <c>[1] = 0</c>；</item>
/// <item><b>写 · 清空</b> <c>sub_140429DE0</c>(361 B) 的 `Type 4` 支：<c>sess+1900 = -1</c> ·
///   <c>progress[Number][0] = -1</c> · <c>[1] = 0</c>；</item>
/// <item><b>读</b> <c>sub_140429B90</c>(316 B) 的 `Type 4` 支：
///   <c>sess+1900 == RequireIndex ∧ progress[Number][0] == Index</c> ⇒ <c>v11 = progress[Number][1]</c>。</item>
/// </list>
///
/// <para><b>条目数 = 5</b>（<see cref="Capacity"/>）：DS <c>QuestKillCount</c> 读帧固定返回 5 组
/// MonsterClass/KillCount，必须完整保留以便后续原样存盘；当前 S21 <c>QuestObjective.txt</c> 的
/// <c>Number</c> 列实测只取 <c>{0,1,2}</c>，所以活动目标仅使用前三槽，槽 3/4 是保留的 DS 数据。</para>
///
/// <para><b>⚠ 已知偏差（登记）</b>：原版该表是<b>指针</b>（<c>sess+1904</c>），本仓建模为
/// <b>会话自有数组</b>。分配点在本仓可查的伪码里<b>只见于非玩家模板分支</b>
/// （<c>sub_1403B7EF0</c> 的 <c>n23000 &gt;= 23000</c> 支：<c>sess+1904 = *(template+200)</c>），
/// <b>玩家侧的分配/初值路径未取证</b> ⇒ 本仓按「会话创建即空表（<c>[-1, 0]</c>）」建模，
/// 与「新角色无任何任务进度」同形。该偏差不影响 0xA2 的读判定（空表 ⇒ 进度 0 ⇒ 不足）。</para>
/// </summary>
internal sealed class QuestProgressTable
{
    /// <summary>DS QuestKillCount 的五组槽宽；S21 当前目标表只消费 <c>Number ∈ {0,1,2}</c>。</summary>
    public const int Capacity = 5;

    /// <summary>空条目哨兵（原版写 <c>-1</c>）。</summary>
    public const int EmptyQuestIndex = -1;

    private readonly int[] _questIndex = new int[Capacity];
    private readonly int[] _count = new int[Capacity];

    public QuestProgressTable() => ClearAll();

    /// <summary>
    /// 当前进度归属的任务 ID（原版 <c>sess+1900</c>，属性名 <c>QuestKillCountIndex</c>）；
    /// <c>-1</c> = 无。★ 读侧 Type 4 的第一道判据即 <c>== RequireIndex</c>。
    /// </summary>
    public int CurrentQuestIndex { get; set; } = EmptyQuestIndex;

    /// <summary>条目 <paramref name="number"/> 的 <c>[0]</c>（任务 idx）；越界 ⇒ <c>-1</c>。</summary>
    public int GetQuestIndex(int number) =>
        number >= 0 && number < Capacity ? _questIndex[number] : EmptyQuestIndex;

    /// <summary>条目 <paramref name="number"/> 的 <c>[1]</c>（进度计数）；越界 ⇒ <c>0</c>。</summary>
    public int GetCount(int number) => number >= 0 && number < Capacity ? _count[number] : 0;

    /// <summary>
    /// 初始化条目（原版 <c>sub_140429CD0</c>）：<c>CurrentQuestIndex = questId</c> ·
    /// <c>[0] = questIndex</c> · <c>[1] = 0</c>。越界 ⇒ false（不写、不静默截断）。
    /// </summary>
    public bool TryInit(int questId, int number, int questIndex)
    {
        if (number < 0 || number >= Capacity)
        {
            return false;
        }

        CurrentQuestIndex = questId;
        _questIndex[number] = questIndex;
        _count[number] = 0;
        return true;
    }

    /// <summary>
    /// 清空条目（原版 <c>sub_140429DE0</c> 的 `Type 4` 支）：<c>CurrentQuestIndex = -1</c> ·
    /// <c>[0] = -1</c> · <c>[1] = 0</c>。越界 ⇒ false。
    /// </summary>
    public bool TryClear(int number)
    {
        if (number < 0 || number >= Capacity)
        {
            return false;
        }

        CurrentQuestIndex = EmptyQuestIndex;
        _questIndex[number] = EmptyQuestIndex;
        _count[number] = 0;
        return true;
    }

    /// <summary>
    /// ★ 仅供自检：直接写条目计数（<c>[1]</c>）。
    /// <para>⚠ <b>不冒充原版行为</b>：原版该字段的写者（击杀/采集进度累积路径）**未取证**，
    /// 本口只让台架能构造「进度已足」的状态；生产路径不使用它。</para>
    /// </summary>
    internal bool TrySetCountForTest(int number, int value)
    {
        if (number < 0 || number >= Capacity)
        {
            return false;
        }

        _count[number] = value;
        return true;
    }

    /// <summary>生产击杀写口：复核 questId 与怪物类双门后，执行原版 <c>++progress[Number][1]</c>。</summary>
    internal bool TryAdvanceCount(int questId, int number, int monsterClass, out int count)
    {
        count = 0;
        if (number < 0 || number >= Capacity || CurrentQuestIndex != questId
            || _questIndex[number] != monsterClass) { return false; }
        count = unchecked(_count[number] + 1);
        _count[number] = count;
        return true;
    }

    /// <summary>
    /// 从 DS 0x0C/00 回帧恢复完整五组击杀存档。第五组之后的数据不会丢弃；即使当前
    /// QuestObjective 数据只消费 Number 0..2，存档与再次写回仍保留槽 3/4。
    /// </summary>
    internal bool TryRestoreFromDataServer(int questId, ReadOnlySpan<int> monsterClasses, ReadOnlySpan<int> counts)
    {
        if (monsterClasses.Length < Capacity || counts.Length < Capacity)
        {
            return false;
        }

        CurrentQuestIndex = questId;
        for (int i = 0; i < Capacity; i++)
        {
            _questIndex[i] = monsterClasses[i];
            _count[i] = counts[i];
        }
        return true;
    }

    /// <summary>全表清空（会话创建/台架隔离用）。</summary>
    public void ClearAll()
    {
        CurrentQuestIndex = EmptyQuestIndex;
        for (int i = 0; i < Capacity; i++)
        {
            _questIndex[i] = EmptyQuestIndex;
            _count[i] = 0;
        }
    }

    /// <summary>
    /// 读侧 Type 4 判定（原版 <c>sub_140429B90</c> 的 `Type 4` 支）：
    /// <c>CurrentQuestIndex == questId ∧ [number][0] == questIndex</c> ⇒ 返回 <c>[1]</c>，否则 <c>0</c>。
    /// </summary>
    public int ReadProgress(int questId, int number, int questIndex) =>
        CurrentQuestIndex == questId && GetQuestIndex(number) == questIndex ? GetCount(number) : 0;
}
