namespace MuServer.GameServer;

/// <summary>
/// ★ <b>效果定义表</b> —— 原版全局 <c>Parameter</c>（<c>108</c> 字节/条 × 500 槽）。
///
/// <para><b>为什么单列一个类</b>：<c>AddEffect</c> 的<b>全部门控与槽模型</b>已从
/// <c>sub_140352EE0</c> / <c>sub_1403529F0</c> 一手取证（见 <see cref="GameObject.TryAddEffect"/>）；
/// 本类按「自索引为准」落表，生产装载入口是 <see cref="LoadFromEffectTable"/>
/// （<c>GameServerHost</c> 在装载 <c>Data/Effect.txt</c> 后接线）。
/// 表<b>未装载</b>时仍按「无表」路径运行（用调用方实参），该分叉登记在 <see cref="IsLoaded"/>。</para>
///
/// <para><b>★ 字段偏移的一手证据</b>（<c>sub_140352EE0</c> 里的取用点，逐条）：</para>
/// <code>
/// v17 = 108 * index;
/// if (*(u32*)((char*)&amp;Parameter + v17 + 8) != index) return 0;   // +8  = 自索引（有效性判据）
/// v21 = *(i32*)(... + 96);   若 == -1 ⇒ 用调用方 count        // +96 = 默认持续
/// ... 若 +88 == 2 ⇒ v21 = time64() + *(i32*)(... + 96)         // +88 = 类型（2 = 限时）
/// v22 = *(i32*)(... + 100);  若 == -1 ⇒ 用调用方 v1            // +100..+112 = v1..v4 默认值
/// v23 = *(i32*)(... + 108);  若 == -1 ⇒ 用调用方 v3
/// v24 = *(i32*)(... + 112);  若 == -1 ⇒ 用调用方 v4
/// // 传给槽初始化器 sub_1403529F0 的定义表字段：
/// //   *(u16*)(... + 12)  → 槽 +10
/// //   *(u8*)(... + 84)   → 槽 +12
/// //   *(u8*)(... + 88)   → 槽 +13（类型）
/// //   *(u8*)(... + 92)   → 槽 +14
/// </code>
///
/// <para><b>★ 表数据来源（一手取证，闭合旧账「数据来源未取证」）</b>：
/// 原版装载器 = <c>sub_140352BB0</c>（MemScript 逐行读 <c>Effect.txt</c>，伪码
/// <c>ida_pseudo/GameServer_pseudo/shard_014.json</c> 键 <c>0x140352bb0</c>）；
/// 装载前 <c>sub_140352B50</c> 先把 500 条记录的 <c>+8</c>（自索引）全填 <c>-1</c>。
/// 每行读 12 列，写入记录基址 <c>&amp;Parameter + 108*col0</c>（汇编
/// <c>imul rcx, rax, 0x6C</c> + 基址 <c>0x140BBF230</c>）：</para>
/// <code>
/// col0..col2   (int)*(float*)  → +8  自索引（== col0） / +12 Group（u16） / +16 ItemIndex
/// col3         Name 字符串     → +20..+83（strcpy_s 64B）
/// col4..col11  (int)*(float*)  → +84 Save(u8) / +88 Type(u8) / +92 Flag(u8) / +96 Count(i32)
///                                / +100 +104 +108 +112 = Value1..Value4（i32）
/// 索引门：col0 &lt;= 0x1F3（500 槽）
/// </code>
///
/// <para><b>★ 与 <see cref="EffectTable"/> 是同一个 108B 数组的两个基址视角</b>：
/// 那份表的「行数组基址 = <c>&amp;Parameter + 8</c>」，故本类的 <c>+8/+12/…/+112</c>
/// 恰对应 <see cref="EffectRow"/> 的 <c>+0/+4/…/+104</c>；<see cref="EffectRow"/>
/// 的 <c>Index/Group/ItemIndex/Name/Save/Type/Flag/Count/Value1..4</c> 与上述 12 列逐列一一对应。
/// <see cref="LoadFromEffectTable"/> 逐行映射：<c>SelfIndex=Index · SubIndex=Group ·
/// Field84=Save · Type=Type · Field92=Flag · Duration=Count · ValueDefaults=Value1..4</c>。
/// 未出现的行自然 <c>TryGet == false</c> —— 等价于原版预填 <c>+8 = -1</c>。</para>
///
/// <para>⚠ <b>残余差异（已登记，不修）</b>：原版 MemScript 的数字 token 先成 <c>float</c>
/// 再经 <c>(int)</c> 截断；本方复用 <see cref="EffectTable"/> 的 <c>int</c> 解析。
/// 现部署件 <c>Effect.txt</c> 的数值列全是整数或 <c>*</c>（<c>*</c> ⇒ <c>-1</c> =
/// <see cref="UseArgument"/>），若将来出现小数会被截断 —— 此处<b>不引入</b>小数解析。</para>
/// </summary>
internal static class GameObjectEffectTable
{
    /// <summary>单条记录的字节数 —— 二进制 <c>108 * index</c>。</summary>
    public const int RecordSize = 108;

    /// <summary>自索引字段偏移 —— 有效性判据 <c>== 查询索引</c>。</summary>
    public const int SelfIndexOffset = 8;

    /// <summary>子索引/图标字段偏移（u16）→ 槽 <c>+10</c>。</summary>
    public const int SubIndexOffset = 12;

    /// <summary>字段 <c>+84</c>（u8）→ 槽 <c>+12</c>。</summary>
    public const int Field84Offset = 84;

    /// <summary>类型字段偏移（u8）；<c>2</c> = 限时（到期用绝对时间）。</summary>
    public const int TypeOffset = 88;

    /// <summary>字段 <c>+92</c>（u8）→ 槽 <c>+14</c>。</summary>
    public const int Field92Offset = 92;

    /// <summary>默认持续字段偏移（i32）；<c>-1</c> ⇒ 用调用方 <c>count</c>。</summary>
    public const int DurationOffset = 96;

    /// <summary>v1..v4 默认值字段偏移（i32）—— <c>+100/+104/+108/+112</c>；<c>-1</c> ⇒ 用调用方实参。</summary>
    public static readonly int[] ValueDefaultOffsets = [100, 104, 108, 112];

    /// <summary>「限时」类型值 —— 二进制 <c>+88 == 2</c>。</summary>
    public const int TypeTimed = 2;

    /// <summary>「用调用方实参」的哨兵值 —— 二进制 <c>-1</c>。</summary>
    public const int UseArgument = -1;

    /// <summary>一条效果定义（只含 <c>AddEffect</c> 路径实际读到的字段）。</summary>
    /// <param name="SelfIndex">自索引 —— 必须等于查询索引，否则视为未定义。</param>
    /// <param name="SubIndex">→ 槽 <c>+10</c>。</param>
    /// <param name="Field84">→ 槽 <c>+12</c>。</param>
    /// <param name="Type">→ 槽 <c>+13</c>；<see cref="TypeTimed"/> = 限时。</param>
    /// <param name="Field92">→ 槽 <c>+14</c>。</param>
    /// <param name="Duration"><c>-1</c> ⇒ 用调用方 <c>count</c>。</param>
    /// <param name="ValueDefaults">v1..v4 默认值（长度 4）；<c>-1</c> ⇒ 用调用方实参。</param>
    public sealed record Definition(
        int SelfIndex,
        int SubIndex,
        int Field84,
        int Type,
        int Field92,
        int Duration,
        int[] ValueDefaults);

    private static Dictionary<int, Definition>? _byIndex;

    /// <summary>表是否已装载 —— <c>false</c> 时 <c>AddEffect</c> 走「无表」路径（已登记的分叉）。</summary>
    public static bool IsLoaded => _byIndex is not null;

    /// <summary>已装载条目数。</summary>
    public static int Count => _byIndex?.Count ?? 0;

    /// <summary>
    /// 装载定义表 —— <b>通用注入点</b>（整表替换）。
    /// <para>调用方负责把数据源映射成本类型；本方法只做「自索引为准」的落表。</para>
    /// </summary>
    public static void Load(IEnumerable<Definition> definitions)
    {
        var map = new Dictionary<int, Definition>();
        foreach (Definition d in definitions)
        {
            map[d.SelfIndex] = d;
        }
        _byIndex = map;
    }

    /// <summary>
    /// ★ <b>生产装载入口</b> —— 把 <see cref="EffectTable"/> 的行数组映射成本定义表（整表替换）。
    ///
    /// <para>逐行映射与一手装载器 <c>sub_140352BB0</c> 的列序一致（见类注释）：
    /// <c>SelfIndex=row.Index · SubIndex=row.Group · Field84=row.Save · Type=row.Type ·
    /// Field92=row.Flag · Duration=row.Count · ValueDefaults=[row.Value1..row.Value4]</c>。
    /// 未出现的行不落表 ⇒ <see cref="TryGet"/> 恒 <c>false</c>（等价于原版 <c>sub_140352B50</c>
    /// 预填 500 条 <c>+8 = -1</c>）。</para>
    /// <para>⚠ 空表调用 ⇒ 落成空定义表（<see cref="IsLoaded"/> = <c>true</c>、<see cref="Count"/> = 0，
    /// <see cref="TryGet"/> 仍恒 <c>false</c>）；生产调用方 <c>GameServerHost</c> 对空表<b>不调用</b>，
    /// 以保持「未装载」语义。</para>
    /// </summary>
    /// <param name="table">已装载的 Effect 行表（<see cref="EffectTable.Load"/> 或 <see cref="EffectTable.Parse"/>）。</param>
    /// <returns>装载条数（正常 == <paramref name="table"/>.<see cref="EffectTable.Count"/>）。</returns>
    public static int LoadFromEffectTable(EffectTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        var map = new Dictionary<int, Definition>(table.Count);
        for (int index = 0; index < EffectTable.Capacity; index++)
        {
            if (table.FindByIndex(index) is not EffectRow row)
            {
                continue;                                   // 原版该槽 +8 == -1 ⇒ TryGet 不命中
            }

            map[row.Index] = new Definition(
                row.Index,
                row.Group,
                row.Save,
                row.Type,
                row.Flag,
                row.Count,
                [row.Value1, row.Value2, row.Value3, row.Value4]);
        }

        _byIndex = map;
        return map.Count;
    }

    /// <summary>清空（自检复位用）。</summary>
    public static void Clear() => _byIndex = null;

    /// <summary>
    /// 查定义 —— 复刻原版判据的第一半：<b>记录的自索引必须等于查询索引</b>。
    /// 表未装载 ⇒ 返回 <c>false</c>（调用方据此走「无表」路径）。
    /// </summary>
    public static bool TryGet(int index, out Definition definition)
    {
        if (_byIndex is not null && _byIndex.TryGetValue(index, out Definition? found) && found.SelfIndex == index)
        {
            definition = found;
            return true;
        }

        definition = null!;
        return false;
    }
}