namespace MuServer.GameServer;

/// <summary>
/// 地面物品槽元数据 —— 原版 344B 地面记录的<b>尾部 32B</b>
/// （前 312B 是背包记录整拷,由 <see cref="ItemSlot"/> 承载;取证:
/// docs/地面物品模型取证_2026-09-20.md §三。偏移均按「槽基址」视角）。
/// </summary>
internal readonly record struct GroundItemMeta
{
    /// <summary><c>+368</c>(BYTE)落地 X。</summary>
    public byte X { get; init; }

    /// <summary><c>+369</c>(BYTE)落地 Y。</summary>
    public byte Y { get; init; }

    /// <summary>
    /// <c>+370</c>(WORD)—— 低字节 m_Live / 高字节 m_Give,<b>两字节语义捆绑,整体读写</b>
    /// (原版写 1 = Live1/Give0;写 256 = Live0/Give1 墓碑;写 0 = 真释放)。
    /// </summary>
    public ushort LiveGive { get; init; }

    /// <summary><c>+372</c>(DWORD)状态机(1..8,见 <see cref="MapGroundItems"/> 常量)。</summary>
    public int State { get; init; }

    /// <summary><c>+376</c>(DWORD)消失截止(绝对 ms,原版 GetTickCount 基准)。</summary>
    public uint ExpireAtMs { get; init; }

    /// <summary><c>+380</c>(DWORD)掉落者对象索引(≤ 0x658F;拾取锁)。</summary>
    public int OwnerIndex { get; init; }

    /// <summary><c>+384</c>(DWORD)他人拾取解锁时间(原版 = 停留时长的一半)。</summary>
    public uint LootUnlockAtMs { get; init; }

    public const ushort LiveGiveAlive = 1;      // m_Live=1, m_Give=0(落地)
    public const ushort LiveGiveTombstone = 256; // m_Live=0, m_Give=1(拾取墓碑)
    public const ushort LiveGiveFreed = 0;       // 真释放(状态机 case 7)
}

/// <summary>
/// ★ 四件前置③ —— <b>地面物品模型</b>托管实装(原版 CMapClass 的地面物品面;
/// 取证:docs/地面物品模型取证_2026-09-20.md,全部行为逐行对照一手伪码)。
///
/// <para><b>容器形状</b>:<see cref="SlotCount"/>(300,0x12C)槽;每槽 = 背包记录 312B 整拷
/// (<see cref="ItemSlot"/>) + 32B 元数据(<see cref="GroundItemMeta"/>)。
/// 空闲位图 10×u32(320 位,1=空)+ 环形游标,分配语义严格复刻
/// <c>sub_1403AE4E0</c>(含「起点段游标前 mask」「index &lt; 300 才收」「全满 -1」)。</para>
///
/// <para><b>状态机</b>(<c>sub_1403AF750</c>,<see cref="Tick"/>):1 落地动画 → 2 PLAYING(可拾取);
/// 拾取/超时 → 8 墓碑 → 3..6 逐帧 → 7 析构 + 位图释放。★ <b>「清槽」是墓碑不是 memset</b> ——
/// 拾取只写 LiveGive=256/State=8,真正的释放(位图置回)发生在下一轮 tick 的 case 7。</para>
///
/// <para><b>诚实登记(未建模,行为上显式跳过而非臆造)</b>:</para>
/// <list type="bullet">
/// <item>地形由内置位图或宿主 <see cref="DropPositionAllowed"/> 提供；宿主已接静态 &amp;4/&amp;8 门，
/// 缺地形仍保持原先显式登记的放行偏差；动态 bit2 不作为落物阻挡;</item>
/// <item>地图 11..17/52 的 6675 与 7391 Relics 的全局表特例 —— 全局表未取证,不实装。</item>
/// </list>
/// </summary>
internal sealed class MapGroundItems
{
    /// <summary>槽数 —— 原版 0x12C(300);拾取/落地的索引域门同值。</summary>
    public const int SlotCount = 300;

    /// <summary>
    /// <c>sub_1403AF3C0 CheckItemGive</c> 的**七条拒绝原因**（顺序 = 原码门序）：
    /// <c>MAP_ITEM_RANGE</c> → <c>IsItem()==0</c> → <c>m_Give/m_Live</c> → <c>m_State(not PLAYING)</c> →
    /// <c>Distance too far</c> → <c>Loot timer active</c>。原生每条各打一条日志串，
    /// 其中 Loot timer 还额外发一条 0x0D 提示（文案 260）—— 本仓据此把布尔门升成可断言的原因值。
    /// </summary>
    public enum GroundItemReject
    {
        /// <summary>放行。</summary>
        None = 0,
        /// <summary>槽号 ≥ 0x12C（<c>MAP_ITEM_RANGE failed index=%d</c>）。</summary>
        SlotRange = 1,
        /// <summary>槽内主码 &gt; 0x2BFF（<c>IsItem()==0 index=%d</c>）。</summary>
        ItemInvalid = 2,
        /// <summary><c>m_Give==1 ∨ m_Live==0</c>（<c>m_Give=%d m_Live=%d</c>）。</summary>
        LiveGive = 3,
        /// <summary>状态机不在 2(PLAYING)（<c>m_State=%d (not PLAYING)</c>）。</summary>
        NotPlaying = 4,
        /// <summary>|dx|&gt;2 ∨ |dy|&gt;2（<c>Distance too far</c>）。</summary>
        Distance = 5,
        /// <summary>他人拾取锁未解且无豁免（<c>Loot timer active</c>，另发 0x0D 文案 260）。</summary>
        LootTimer = 6,
    }

    /// <summary>槽有效门 —— 原版 <c>*(WORD*)(槽+62) &gt; 0x2BFF ⇒ IsItem()==0</c>。</summary>
    public const ushort ItemIndexMax = 0x2BFF;

    // ---- 状态机常量(sub_1403AF750 switch 全表) ----
    public const int StateLanding = 1;
    public const int StatePlaying = 2;
    public const int StateVanishFirst = 3;
    public const int StateVanishLast = 7;
    public const int StateTombstone = 8;

    /// <summary>拾取距离门 —— 原版 |dx|,|dy| ≤ 2(PLAYER_RANGE)。</summary>
    public const int PickupRange = 2;

    private readonly uint[] _freeBitmap = [uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue];

    private int _cursor;

    private readonly ItemSlot[] _records = new ItemSlot[SlotCount];
    private readonly GroundItemMeta[] _meta = new GroundItemMeta[SlotCount];
    // Managed lifetime guard, separate from the native 32B metadata layout.
    private readonly object?[] _ownerIdentities = new object?[SlotCount];

    /// <summary>
    /// ★ 第一百零三轮修 §四-40⑤：串行化<b>本图内部</b>的分配/落地/墓碑/tick 释放。
    /// <para>原先宿主 <c>_groundSync</c> 只护「字典本身」（分桶懒建），单张图内的
    /// <see cref="Allocate"/> 读-清-写（读 <paramref name="_freeBitmap"/> 段 → 判空位 → 写回 → 移游标）
    /// 全程无锁 ⇒ 同图两会话并发掉落可<b>双占同一槽</b>（后写覆盖先写 = 物品凭空消失 + 位图永久失配），
    /// tick 线程的 case 7 释放与会话线程的分配也互相丢更新。</para>
    /// <para>⚠ <b>锁的形状</b>：① <see cref="OwnerRefClearer"/> 是宿主注入的外部委托，
    /// 一律<b>出了锁再调</b>（见 <see cref="Tick"/> 的收集-回调两段式），否则锁语义由别人决定；
    /// ② 只读面（<see cref="Meta"/> / <see cref="Record"/> / <see cref="CheckItemGive"/> / <see cref="IsFree"/>）
    /// <b>不在锁内</b> —— 它们返回的是可变的 <see cref="ItemSlot"/> 引用，锁住读取瞬间也护不住调用方随后的使用，
    /// 且 <c>_meta</c> 元素是 32B 结构、整字段拷贝的撕裂风险不属本条（本条只判「丢更新」）；
    /// ③ 锁序 = 会话动作锁 → 本锁（<c>GroundFor</c> 的 <c>_groundSync</c> 在取到桶后即释放，不构成持锁嵌套），
    /// 本类<b>从不</b>反向持本锁去要外层锁。</para>
    /// </summary>
    private readonly object _sync = new();

    private readonly int _width;
    private readonly int _height;
    private readonly byte[]? _terrainFlags;

    /// <summary>
    /// 原版 Owner+1912 = QuestItemDropIndex；超时且仍等于本物品种类时清 -1。
    /// 宿主已接线；附带托管会话身份以拒绝对象槽复用后的迟到清理，回调在地面锁之外执行。
    /// </summary>
    public Action<int, ushort, object?>? OwnerRefClearer { get; set; }

    internal Func<int, int, bool>? DropPositionAllowed { get; set; }

    public MapGroundItems(int width = 0, int height = 0, byte[]? terrainFlags = null)
    {
        _width = width;
        _height = height;
        _terrainFlags = terrainFlags;
        for (int i = 0; i < SlotCount; ++i)
        {
            _records[i] = ItemSlot.CreateCleared();
        }
    }

    /// <summary>地形位图是否已接入(false ⇒ 坐标门跳过,登记缺口)。</summary>
    public bool HasTerrain => _terrainFlags is not null;

    /// <summary>槽的 312B 背包记录(只读视图经 <see cref="ItemSlot.Raw"/>)。</summary>
    public ItemSlot Record(int slot) => _records[slot];

    /// <summary>槽的地面元数据。</summary>
    public GroundItemMeta Meta(int slot) => _meta[slot];

    /// <summary>槽当前是否空闲(位图第 <paramref name="slot"/> 位)。</summary>
    public bool IsFree(int slot) => (_freeBitmap[slot >> 5] & (1u << (slot & 31))) != 0;

    /// <summary>
    /// ★ 仅供自检:绕过状态机直接置回空位 —— 用于验证分配器的游标/绕回语义。
    /// 生产路径的释放<b>只</b>发生在 <see cref="Tick"/> 的 case 7。
    /// </summary>
    internal void ForceFree(int slot)
    {
        lock (_sync)
        {
            SetBitmapFree(slot, true);
        }
    }

    private void SetBitmapFree(int slot, bool free)
    {
        if (free)
        {
            _freeBitmap[slot >> 5] |= 1u << (slot & 31);
        }
        else
        {
            _freeBitmap[slot >> 5] &= ~(1u << (slot & 31));
        }
    }

    /// <summary>
    /// 槽分配 —— <c>sub_1403AE4E0</c> 严格复刻:从游标所在段起环形最多 11 段,
    /// 段内取最低空位(<c>BitScanForward</c>);起点段把游标之前的位 mask 掉;
    /// index ≥ 300 的位跳过;成功后游标写回 <c>(slot+1) % 300</c>;全满 -1。
    /// </summary>
    /// <summary>
    /// 槽分配 —— <c>sub_1403AE4E0</c> 严格复刻:从游标所在段起环形最多 11 段,
    /// 段内取最低空位(<c>BitScanForward</c>);起点段把游标之前的位 mask 掉;
    /// index ≥ 300 的位跳过;成功后游标写回 <c>(slot+1) % 300</c>;全满 -1。
    /// <para>★ 第一百零三轮：整段在 <see cref="_sync"/> 内 —— 这条读-清-写序列是本条缺陷的形体。</para>
    /// </summary>
    public int Allocate()
    {
        lock (_sync)
        {
            for (int step = 0; step <= 10; ++step)
            {
                int segment = (step + _cursor / 32) % 10;
                uint bits = _freeBitmap[segment];
                if (bits == 0)
                {
                    continue;
                }

                if (step == 0 && step != 10)
                {
                    // 起点段:游标之前的位不可用(原版 v7 &= -1 << v4 / v7 &= v5-1)
                    int cursorInSegment = _cursor % 32;
                    if (cursorInSegment > 0)
                    {
                        bits &= ~((1u << cursorInSegment) - 1);
                    }
                    else if (step != 0)
                    {
                        // unreachable;保持与原版分支形态一致
                    }
                }

                while (bits != 0)
                {
                    int bit = System.Numerics.BitOperations.TrailingZeroCount(bits);
                    bits &= ~(1u << bit);
                    int slot = (segment * 32) + bit;
                    if (slot < SlotCount)
                    {
                        _cursor = (slot + 1) % SlotCount;
                        SetBitmapFree(slot, false);
                        return slot;
                    }
                }
            }

            return -1;
        }
    }

    /// <summary>
    /// 落地 —— <c>sub_1403AF020</c> 严格复刻:地形门(未建模时跳过)→ 分配槽 →
    /// State 清 0 → <b>312B 整拷</b> → 写 X/Y/LiveGive=1/State=1/双时间戳/Owner → 位图占用。
    /// </summary>
    /// <param name="sourceRecord">来源背包记录(312B 整拷进地面槽)。</param>
    /// <param name="x">落地 X(0x23 帧 [3];字节域)。</param>
    /// <param name="y">落地 Y(0x23 帧 [4])。</param>
    /// <param name="ownerIndex">掉落者会话索引。</param>
    /// <param name="nowMs">当前 tick(注入时钟;原版 GetTickCount)。</param>
    /// <param name="expireSeconds">停留秒数(原版 dword_1444D466C;★ 默认值未取证,由 host 配置并登记)。</param>
    public int TryInsert(ItemSlot sourceRecord, byte x, byte y, int ownerIndex, uint nowMs, int expireSeconds, bool publicLoot = false,
        object? ownerIdentity = null)
    {
        if (DropPositionAllowed is { } allowed && !allowed(x, y)) { return -1; }
        if (HasTerrain)
        {
            if (x >= _width || y >= _height)
            {
                return -1;
            }

            byte flags = _terrainFlags![(y * _width) + x];
            if ((flags & 4) != 0 || (flags & 8) != 0)
            {
                return -1;                       // 原版:&4 与 &8 两类禁落格
            }
        }

        int slot = Allocate();
        if (slot < 0)
        {
            return -1;
        }

        // ★ 第一百零三轮：分配与写入同锁 —— 出锁再写会让「已占位但记录still默认」的窗口外扩，
        //   且与 Tick 的 case 7 释放（同样持锁）之间失去配对。
        lock (_sync)
        {
            _meta[slot] = default;
            _ownerIdentities[slot] = ownerIdentity;
            _records[slot].CopyFrom(sourceRecord.Raw);
            _meta[slot] = new GroundItemMeta
            {
                X = x,
                Y = y,
                LiveGive = GroundItemMeta.LiveGiveAlive,
                State = StateLanding,                // ★ 插入写 1(动画期);case 1 才转 PLAYING
                ExpireAtMs = nowMs + (uint)(1000 * expireSeconds),
                OwnerIndex = ownerIndex,
                LootUnlockAtMs = publicLoot ? 0 : nowMs + (uint)(500 * expireSeconds),
            };
        }

        return slot;                                 // 原版返回 char 1/0;托管版返回槽号供调用方/自检定位
    }

    /// <summary>0x1403AEED0: public gold, 7183, amount at record+132/+136, no owner lock.</summary>
    public int TryInsertGold(int amount, byte x, byte y, uint nowMs, int expireSeconds)
    {
        if (amount <= 0) { return -1; }
        ItemSlot record = ItemSlot.CreateCleared();
        record.ItemIndex = ItemFamilyProtocol.GoldBagItemIndex;
        record.SetSingle(132, amount); record.SetSingle(136, amount);
        return TryInsert(record, x, y, -1, nowMs, expireSeconds, publicLoot: true);
    }

    /// <summary>
    /// 拾取资格 —— <c>sub_1403AF3C0</c>(CheckItemGive)的门序逐条复刻
    /// (地图匹配由调用方保证:本表本身按地图号分桶)。
    /// </summary>
    /// <param name="slot">地面槽号(≥ 300 ⇒ false)。</param>
    /// <param name="playerX">玩家 X(原版会话 +352)。</param>
    /// <param name="playerY">玩家 Y(+354)。</param>
    /// <param name="playerIndex">拾取者索引(与 Owner 比对)。</param>
    /// <param name="sameGroupAsOwner">
    /// 拾取者与 Owner 的组旗互查结果(原版:双方 +692 相等 ⇒ 豁免;
    /// ★ +692 语义未取证,host 传 false —— 行为 = 无组豁免,登记)。</param>
    /// <param name="nowMs">当前 tick。</param>
    public bool CheckItemGive(int slot, int playerX, int playerY, int playerIndex, bool sameGroupAsOwner, uint nowMs)
        => TryCheckItemGive(slot, playerX, playerY, playerIndex, sameGroupAsOwner, nowMs, out _) == GroundItemReject.None;

    /// <summary>
    /// 同 <see cref="CheckItemGive"/>，但把「为什么拒」以 <see cref="GroundItemReject"/> 返回
    /// （原码 <c>sub_1403AF3C0</c> 七条门各自一条日志串；宿主按原因打原生形状日志，
    /// <see cref="GroundItemReject.LootTimer"/> 还额外发 0x0D 文案 260）。
    /// </summary>
    public GroundItemReject TryCheckItemGive(
        int slot, int playerX, int playerY, int playerIndex, bool sameGroupAsOwner, uint nowMs,
        out GroundItemMeta meta)
    {
        meta = default;
        if (slot < 0 || slot >= SlotCount)
        {
            return GroundItemReject.SlotRange;
        }

        ItemSlot record = _records[slot];
        if (record.ItemIndex > ItemIndexMax)
        {
            return GroundItemReject.ItemInvalid;
        }

        meta = _meta[slot];
        if (meta.LiveGive == 0 || (meta.LiveGive & 0xFF00) != 0)
        {
            // 原版:m_Give==1 ∨ !m_Live ⇒ 拒(WORD 高位非 0 即 Give=1)
            return GroundItemReject.LiveGive;
        }

        if (meta.State != StatePlaying)
        {
            return GroundItemReject.NotPlaying;
        }

        int dx = meta.X - playerX;
        int dy = meta.Y - playerY;
        if ((uint)(dx + PickupRange) > (2 * PickupRange) || (uint)(dy + PickupRange) > (2 * PickupRange))
        {
            return GroundItemReject.Distance;
        }

        if (meta.OwnerIndex >= 0 && meta.OwnerIndex <= 0x658F
            && unchecked((int)(nowMs - meta.LootUnlockAtMs)) < 0 && meta.OwnerIndex != playerIndex)
        {
            // ★ 视角换算:CheckItemGive 槽基址(无 +56)的 +281 = 记录内 +225
            //   (281 - 56;自检抓出的文档视角错,取证档 §三 已订正)。
            bool exempt = record.GetByte(225) != 0 || sameGroupAsOwner;
            if (!exempt)
            {
                return GroundItemReject.LootTimer;
            }
        }

        return GroundItemReject.None;
    }

    /// <summary>
    /// 拾取墓碑 —— 原版 <c>WORD@+370 := 256(m_Live=0/m_Give=1) + DWORD@+372 := 8</c>。
    /// ★ 不清 312B、不放位图 —— 释放只能由状态机 case 7 执行。
    /// </summary>
    public void MarkPicked(int slot)
    {
        lock (_sync)
        {
            GroundItemMeta meta = _meta[slot];
            _meta[slot] = meta with { LiveGive = GroundItemMeta.LiveGiveTombstone, State = StateTombstone };
        }
    }

    /// <summary>
    /// 状态机 tick —— <c>sub_1403AF750</c> 全 300 槽逐槽:
    /// 1→2(动画完成,转 PLAYING)· 3..6 → +1 · 7 = 析构(ClearInPlace)+ m_Live 清 + 位图释放 ·
    /// 8 → 3(墓碑进消失序列)· 其余(0/2)= 检查过期 → 8(超时墓碑 + Owner 引用清理桩)。
    /// </summary>
    public void Tick(uint nowMs)
    {
        // 超时分支的 Owner 引用清理 = 外部委托 ⇒ 先收集、出锁再调（见 _sync 的锁形状登记②）。
        List<(int Owner, ushort ItemIndex, object? Identity)>? clearerCalls = null;

        lock (_sync)
        {
            for (int slot = 0; slot < SlotCount; ++slot)
            {
                ItemSlot record = _records[slot];
                if (record.ItemIndex > ItemIndexMax)
                {
                    continue;                        // 原版:空槽整个跳过(+62 门)
                }

                GroundItemMeta meta = _meta[slot];
                switch (meta.State)
                {
                    case StateLanding:
                        _meta[slot] = meta with { State = StatePlaying };
                        break;

                    case >= StateVanishFirst and < StateVanishLast:
                        _meta[slot] = meta with { State = meta.State + 1 };
                        break;

                    case StateVanishLast:
                        record.ClearInPlace();       // 原版 sub_140378DE0(槽+56)
                        _ownerIdentities[slot] = null;
                        _meta[slot] = meta with { LiveGive = GroundItemMeta.LiveGiveFreed };
                        SetBitmapFree(slot, true);   // ★ 释放 = 位图置回(全模型唯一释放点)
                        break;

                    case StateTombstone:
                        _meta[slot] = meta with { State = StateVanishFirst };
                        break;

                    default:
                        if (unchecked((int)(nowMs - meta.ExpireAtMs)) > 0)
                        {
                            if (meta.OwnerIndex >= 0 && meta.OwnerIndex <= 0x658F)
                            {
                                (clearerCalls ??= new()).Add((meta.OwnerIndex, record.ItemIndex, _ownerIdentities[slot]));
                            }

                            _meta[slot] = meta with { State = StateTombstone };
                        }

                        break;
                }
            }
        }

        if (clearerCalls is not null)
        {
            foreach ((int owner, ushort itemIndex, object? identity) in clearerCalls)
            {
                OwnerRefClearer?.Invoke(owner, itemIndex, identity);
            }
        }
    }
}
