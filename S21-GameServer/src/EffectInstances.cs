using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>会话 effect 实例数组</b> —— 原版 <c>sess+1960</c>（56 槽 × 40B）与
/// <c>sess+1968</c>（500 项 × 3B 反查表）的行为兼容实装。
///
/// <para><b>一手证据</b>（2026-09-20 第二十轮，取证档《会话 effect 实例数组装载取证》）：
/// 分配循环 <c>sub_140352EE0</c>:0x…227..256（扫 56 槽 → 写反查表）·
/// 槽填充 <c>sub_1403529F0</c>（全文，含<b>空槽判据 <c>inst+8 == 0xFFFF</c></b> 与逐字段写入）·
/// 摘除 <c>sub_140353530</c>（全文）· 别名装配 <c>sub_1403B7EF0</c>
/// （<c>sess+1960 ← a3+64</c> · <c>sess+1968 ← a3+72</c>）。</para>
///
/// <para><b>★★ 两条索引域不同（本仓一度把两者混成一回事）</b>：
/// <list type="bullet">
/// <item><b>反查表按 effect <c>Index</c></b>（≤499）：<c>byte[3*Index]</c> =
/// <c>{ pos:u8 @+0, Index:u16 @+1 }</c>，哨兵 = 三字节全 <c>0xFF</c>
/// （一手 <c>sub_140352EE0</c>:0x…254 <c>*(_BYTE*)(3*Index + base) = pos;</c>
/// <c>*(_WORD*)(…+1) = Index;</c>）；</item>
/// <item><b>Group 区间表按 <c>Group</c></b>：全局 <c>qword_140BCC528</c> = 500 × 24B
/// （<c>sub_140005900</c> 的 <c>sub_1404FFE14(ptr, 24, 500)</c>），
/// 读侧 <c>sub_1403536B0</c> 取 <c>[3*Group]</c> / <c>[3*Group+1]</c> 为区间首尾。</item>
/// </list></para>
///
/// <para><b>实例 40B 布局（<c>sub_1403529F0</c> 逐字段一手）</b>：
/// <c>+8</c> u16 effect Index（<b>空槽哨兵 0xFFFF</b>）· <c>+10</c> u16 Group ·
/// <c>+12</c> u8 Save · <c>+13</c> u8 Type · <c>+14</c> u8 Flag · <c>+15</c> u32 时长 ·
/// <c>+19</c> u32 到期时刻 · <c>+23</c>..+35 u16×7（Value1..4 等）· <c>+36</c> u8 附加 ·
/// <c>+37</c> u8（装载尾写 <c>0xFF</c>，摘除尾亦写 <c>0xFF</c>）·
/// <c>+35</c> u8 是<b>「正在摘除」中间态旗</b>（摘除时先置 1 再清零，<c>sub_1403536B0</c> 读它）。
/// ⇒ <c>+23..+36</c> 各字段的<b>业务语义</b>未取证 ⇒ 本类只按偏移存取，不命名。</para>
///
/// <para><b>⚠ 三处与原版的已登记差异</b>：
/// <list type="number">
/// <item><b>容器归会话所有</b> —— 原版的两个数组由外部对象持有、会话初始化时只是
/// <b>拷指针</b>（<c>sub_1403B7EF0</c>），故可跨连接存活；托管版<b>每会话新建</b>
/// ⇒ 断线重连后原版可能仍带 effect，我方不会（该对象的生命周期未取证）。</item>
/// <item><b>同 Index 重复分配先摘旧</b> —— 原版对「该 Index 已在表内」的情形走
/// <c>sub_140357200</c>/<c>sub_1403537F0</c> 的<b>并入/刷新</b>分支（含 <c>Time</c> 参数系统），
/// 本类改为「先 <see cref="Remove"/> 再占空槽」⇒ 刷新语义（时长累加/优先级）未复刻。</item>
/// <item><b>Group 区间表以派生视图代替</b> —— 原版的全局 <c>qword_140BCC528</c>（500 × 24B）
/// 静态无写者，本类用 <see cref="IsGroupActive"/> 扫实例槽等价替代；
/// 等价性论证与失效场景（另有维护者 / 过期未清理）见该方法文档。</item>
/// </list></para>
/// </summary>
internal sealed class EffectInstances
{
    /// <summary>实例槽数 —— 原版分配循环上界 <c>56</c>（<c>0x38</c>）。</summary>
    public const int SlotCount = 56;

    /// <summary>实例槽字节数 —— 原版 <c>40 * n</c>（<c>sub_1403529F0</c> 最大写偏移 37 &lt; 40）。</summary>
    public const int SlotSize = 40;

    /// <summary>effect Index / Group 的取值界 —— 原版 <c>&gt; 0x1F3 ⇒ return 0</c>。</summary>
    public const int DomainMax = 0x1F3;      // 499

    /// <summary>反查表每项字节数 —— 原版 <c>3 * Index</c> 定长。</summary>
    public const int LookupEntrySize = 3;

    /// <summary>实例 <c>+8</c> 的空槽哨兵 —— <b>这是唯一的空槽判据</b>（<c>sub_1403529F0</c>:0x…首行）。</summary>
    public const ushort SlotEmptyIndex = 0xFFFF;

    /// <summary>实例 <c>+35</c> 的「正在摘除」旗 —— 摘除时先置 1（<c>sub_140353530</c>:0x…）。</summary>
    public const byte StateRemoving = 1;

    // 实例内已取证的写点偏移（sub_1403529F0 逐条）。
    private const int OffIndex = 8;
    private const int OffGroup = 10;
    private const int OffSave = 12;
    private const int OffType = 13;
    private const int OffFlag = 14;
    private const int OffDuration = 15;
    private const int OffExpiry = 19;
    private const int OffRemoving = 35;
    private const int OffTail36 = 36;
    private const int OffTail37 = 37;

    private readonly List<byte[]> _slots = [];
    private readonly byte[] _lookup = new byte[(DomainMax + 1) * LookupEntrySize];

    public EffectInstances()
    {
        ClearLookup();
    }

    /// <summary>哨兵 = 三字节 0xFF（<c>u8 pos = -1</c> ∧ <c>u16 Index = -1</c>）。</summary>
    private void ClearLookup() => _lookup.AsSpan().Fill(0xFF);

    private void ClearLookupAt(int effectIndex) =>
        _lookup.AsSpan(effectIndex * LookupEntrySize, LookupEntrySize).Fill(0xFF);

    /// <summary>已占用的实例槽数（诊断/对账用）。</summary>
    public int ActiveCount => _slots.Count(static slot => BinaryPrimitives.ReadUInt16LittleEndian(
        slot.AsSpan(OffIndex, 2)) != SlotEmptyIndex);

    /// <summary>按 effect Index 找实例槽号；未挂 ⇒ -1（先校验反查表的 Index 列，同原版）。</summary>
    public int FindSlot(int effectIndex)
    {
        if (effectIndex < 0 || effectIndex > DomainMax)
        {
            return -1;
        }

        int entry = effectIndex * LookupEntrySize;
        byte pos = _lookup[entry];
        ushort recorded = BinaryPrimitives.ReadUInt16LittleEndian(_lookup.AsSpan(entry + 1, 2));
        if (pos >= SlotCount || recorded != effectIndex)
        {
            return -1;
        }

        return pos;
    }

    /// <summary>读实例槽的 effect Index（<see cref="SlotEmptyIndex"/> = 空槽）；槽号非法 ⇒ 哨兵。</summary>
    public ushort GetSlotIndex(int slot) =>
        slot < 0 || slot >= _slots.Count
            ? SlotEmptyIndex
            : BinaryPrimitives.ReadUInt16LittleEndian(_slots[slot].AsSpan(OffIndex, 2));

    /// <summary>读实例槽的 Group（<c>+10</c>）。</summary>
    public ushort GetSlotGroup(int slot) =>
        slot < 0 || slot >= _slots.Count
            ? SlotEmptyIndex
            : BinaryPrimitives.ReadUInt16LittleEndian(_slots[slot].AsSpan(OffGroup, 2));

    /// <summary>读实例槽 <c>+35</c> 的「正在摘除」旗（0x7E 05/07 的检查点，第四十五轮）。</summary>
    public bool IsSlotRemoving(int slot) =>
        slot < 0 || slot >= _slots.Count
            ? false
            : _slots[slot][OffRemoving] == StateRemoving;

    /// <summary>
    /// F3/60 的判据（原生 <c>sub_14041EE20</c>）：<b>该 effect Index 是否「未挂或正在摘除」</b>。
    /// <para>原生读法 = 只读反查表 <c>pos</c> 字节：<c>pos ≥ 0x38</c>（含空哨兵 0xFF）⇒ 回 <c>true</c>；
    /// 否则读实例槽 <c>+35 == 1</c>。本方法用 <see cref="FindSlot"/> 等价表达 —— 空/越界/记录号不符
    /// 都落 <c>true</c>，正常挂载则看 <see cref="IsSlotRemoving"/>。</para>
    /// </summary>
    public bool IsEffectRemovalPending(int effectIndex)
    {
        int slot = FindSlot(effectIndex);
        return slot < 0 || IsSlotRemoving(slot);
    }

    /// <summary>
    /// 读实例槽 <c>+23..+33</c> 的 5×u16 基值（0x7E 07 与客户端分配逐项相加的那组；
    /// 原版读点 <c>40*n + 23/25/27/29/31</c>，第四十五轮）。槽号非法 ⇒ 全 0。
    /// </summary>
    public void GetSlotBaseValues(int slot, Span<ushort> values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = 0;
        }

        if (slot < 0 || slot >= _slots.Count)
        {
            return;
        }

        byte[] raw = _slots[slot];
        for (int i = 0; i < values.Length && 23 + 2 * i + 1 < raw.Length; i++)
        {
            values[i] = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(23 + 2 * i, 2));
        }
    }

    /// <summary>
    /// 分配一个实例槽 —— 原版 <c>sub_140352EE0</c> 的空槽那一支。
    /// </summary>
    /// <param name="effectIndex">Effect 表行号（≤<see cref="DomainMax"/>）。</param>
    /// <param name="group">Effect 行 <c>+4</c>。</param>
    /// <param name="save">行 <c>+76</c>（列名 <c>Save</c> 系推定，见类文档）。</param>
    /// <param name="type">行 <c>+80</c>（== 2 时原版走限时分支，本类不支持）。</param>
    /// <param name="flag">行 <c>+84</c>。</param>
    /// <param name="expiry">到期时刻（<c>+19</c>）；非限时写 0。Type==2 时由调用方按
    /// <c>time64 + 行+96(Value2)</c> 计算（原生 <c>sub_140352EE0</c> 限时支）。</param>
    /// <param name="values"><c>+23</c> 起的 u16 序列（Effect.txt 的 Value1..4），不足补 0。</param>
    /// <param name="tail36"><c>+36</c> 附加字节。</param>
    /// <returns><c>false</c> = Index 越界 / 56 槽全满。</returns>
    public bool TryAllocate(
        int effectIndex,
        int group,
        byte save,
        byte type,
        byte flag,
        uint expiry,
        ReadOnlySpan<ushort> values,
        byte tail36 = 0)
    {
        if (effectIndex < 0 || effectIndex > DomainMax || group < 0 || group > DomainMax)
        {
            return false;                       // 原版：n0x1F3 > 0x1F3 ⇒ return 0
        }

        // ★ 2026-10-31 修 D5：Type==2（限时）不再直判失败 —— 原生 v21 = time64 + 行+96；
        //   到期时刻由调用方算好传入，本方法只负责落 +19（与原版非限时支共用同一落槽路径）。

        // 原版在同一 Index 已在表内时走并入/刷新支；本实装先摘除再占空槽（差异②）。
        Remove(effectIndex);

        byte[]? free = null;
        foreach (byte[] slot in _slots)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(slot.AsSpan(OffIndex, 2)) == SlotEmptyIndex)
            {
                free = slot;
                break;
            }
        }

        if (free is null)
        {
            if (_slots.Count >= SlotCount)
            {
                return false;                   // 原版：扫满 56 ⇒ return 0
            }

            free = new byte[SlotSize];
            BinaryPrimitives.WriteUInt16LittleEndian(free.AsSpan(OffIndex, 2), SlotEmptyIndex);
            _slots.Add(free);
        }

        int pos = _slots.IndexOf(free);
        free[OffSave] = save;
        free[OffType] = type;
        free[OffFlag] = flag;
        BinaryPrimitives.WriteUInt32LittleEndian(free.AsSpan(OffDuration, 4), 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(free.AsSpan(OffExpiry, 4), expiry);
        for (int i = 0; i < 7; ++i)
        {
            ushort value = i < values.Length ? values[i] : (ushort)0;
            BinaryPrimitives.WriteUInt16LittleEndian(free.AsSpan(23 + 2 * i, 2), value);
        }

        free[OffTail36] = tail36;
        free[OffTail37] = 0xFF;                 // 原版装载尾：mov [inst+25h]... 见 sub_1403529F0 末三行
        BinaryPrimitives.WriteUInt16LittleEndian(free.AsSpan(OffGroup, 2), (ushort)group);
        BinaryPrimitives.WriteUInt16LittleEndian(free.AsSpan(OffIndex, 2), (ushort)effectIndex);

        int entry = effectIndex * LookupEntrySize;
        _lookup[entry] = (byte)pos;
        BinaryPrimitives.WriteUInt16LittleEndian(_lookup.AsSpan(entry + 1, 2), (ushort)effectIndex);
        return true;
    }

    /// <summary>
    /// 摘除一个 effect —— 原版 <c>sub_140353530</c> 逐条照抄
    /// （先置 <c>+35 = 1</c> 的中间态，再清 <c>+8</c> 组 / <c>+12</c>/<c>+14</c> /
    /// <c>+15..22</c> / <c>+23..30</c> / <c>+31</c> / <c>+35..36</c> / <c>+37</c>，最后清反查表）。
    /// </summary>
    /// <returns><c>false</c> = Index 越界、反查表未命中、或实例的 Group 列与该 Index 不符。</returns>
    public bool Remove(int effectIndex)
    {
        int pos = FindSlot(effectIndex);
        if (pos < 0)
        {
            return false;
        }

        byte[] slot = _slots[pos];

        // 原版把 +12 的字节先当 u16 清零（+13 一并），随后 +35=0 / +36=0xFF / +37=0xFF。
        slot[OffRemoving] = StateRemoving;
        slot[OffFlag] = 0;
        slot[OffSave] = 0;
        slot[OffType] = 0;
        BinaryPrimitives.WriteUInt64LittleEndian(slot.AsSpan(15, 8), 0ul);
        BinaryPrimitives.WriteUInt64LittleEndian(slot.AsSpan(23, 8), 0ul);
        BinaryPrimitives.WriteUInt32LittleEndian(slot.AsSpan(31, 4), 0u);
        slot[OffRemoving] = 0;
        slot[OffTail36] = 0xFF;
        slot[OffTail37] = 0xFF;
        BinaryPrimitives.WriteUInt32LittleEndian(slot.AsSpan(OffIndex, 4), 0xFFFFu);

        ClearLookupAt(effectIndex);
        return true;
    }

    /// <summary>
    /// 该 Group 当前是否有活跃实例 —— 原版 <c>sub_1403536B0</c>（读全局区间表
    /// <c>qword_140BCC528</c>）的<b>派生视图等价实现</b>。
    ///
    /// <para><b>为什么可以派生</b>：该全局表在 IDB 里<b>只有 3 个引用</b>
    /// （构造 <c>sub_140005900</c> · 读 <c>sub_1403536B0</c> · 析构 <c>sub_140512DF0</c>），
    /// <b>无任何写入 xref</b> ⇒ 它按定义只能是「按 Group 组织的活跃实例清单」，
    /// 其内容完全由实例的增删决定 ⇒ 扫实例数组即等价。
    /// ⚠ 但「只有增删会动它」这一条是<b>推定</b>（写入经寄存器持有的地址，静态看不见，
    /// 与 Effect 表装载器同一类不可见）⇒ 若真机另有维护者（如按秒过期的清扫循环），
    /// 本实现会在「实例已过期但未清理」这种场景上与原版分叉。已挂账。</para>
    ///
    /// <para>★ <b>两侧极性相反（一手反汇编，故本判据是硬门）</b>：
    /// 激活 <c>0x140378c50: call sub_1403536B0; test rax,rax; jnz 0x140378d5a</c>
    /// ⇒ <b>非 0 即拒</b>（同组已在跑 ⇒ 不许重复挂）；
    /// 摘除 <c>0x140378d35: call; test; jz 0x140378d5a</c> ⇒ <b>为 0 就不摘</b>。
    /// ⇒ 两侧共用本方法即可闭合，不必再猜区间表内容。</para>
    /// </summary>
    public bool IsGroupActive(int group)
    {
        foreach (byte[] slot in _slots)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(slot.AsSpan(OffIndex, 2)) != SlotEmptyIndex
                && BinaryPrimitives.ReadUInt16LittleEndian(slot.AsSpan(OffGroup, 2)) == group)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>测试/诊断视图 —— 已占用槽的 (Index, Group) 快照，按槽号升序。</summary>
    public (int Slot, ushort Index, ushort Group)[] Snapshot()
    {
        var result = new List<(int, ushort, ushort)>();
        for (int i = 0; i < _slots.Count; ++i)
        {
            ushort index = GetSlotIndex(i);
            if (index != SlotEmptyIndex)
            {
                result.Add((i, index, GetSlotGroup(i)));
            }
        }

        return result.ToArray();
    }
}
