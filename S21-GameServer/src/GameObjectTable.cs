using System.Collections.Concurrent;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>对象表 + <c>GetUser</c> 语义</b> —— 复刻原版全局 <c>qword_14A0FAE30</c>。
///
/// <para><b>原版机制（逐环已坐实，含两处本轮订正）</b>：</para>
/// <code>
/// 表基址      qword_14A0FAE30（单张统一表：玩家/怪物/NPC 共用）
/// 寻址        ptr = *(base + 8*idx + 8)          ← ★ 必须 idx+1
/// 槽位范围    0 .. 0x658F（25999，含）→ 26000 槽。
/// 分区        Monster 0..19999 / Summon 20000..22999 / User 23000..25999。
/// 对象块      0x16B0 = 5808 字节（sub_1404FFDD8(0x16B0)）
/// 存活判据    *(int*)(obj+24) == 3                ← 只查状态，不查 Type
/// 越界/死     → Lua nil
/// 身份缓存    ★ 有！sub_14003E7E0 把创建出的 userdata luaL_ref 到
///             per-slot 槽（偏移 16*idx + 160）
///             ⇒ GetUser(i) == GetUser(i) 必须为真
/// </code>
///
/// <para><b>★ 为什么「身份缓存」必须在托管侧复刻</b>：Lua 脚本用
/// <c>if GetUser(a) == GetUser(b) then</c> 判断「是不是同一个玩家」。
/// 若每次调用都新建包装器，<c>==</c> 永远为 false ⇒ 所有同类判断静默失效。
/// 这不会报错，只会让脚本走错分支 —— 属最危险的一类偏差。</para>
///
/// <para>玩家对象包装 <see cref="ClientListener"/> 中的会话，怪物/NPC 使用独立存储。
/// 分配和发布分离；释放使旧实例失效，复用后创建新实例。双方共享槽预留以防编号冲突。</para>
/// </summary>
internal sealed class GameObjectTable
{
    private readonly ClientListener _listener;
    private readonly object _nonPlayerSync = new();
    private readonly GameObject?[] _nonPlayers = new GameObject?[NonPlayerSlotCount];
    private readonly long?[] _releasedAt = new long?[NonPlayerSlotCount];
    private readonly Func<long> _clock;
    private int _nonPlayerCursor;

    // S21 gObjAddMonster (0x1403C5F30): first 20,000 slots, reuse age >10s.
    public const int NonPlayerSlotCount = 20_000;
    public const long NonPlayerReuseDelayMs = 10_000;

    /// <summary>
    /// 槽位 → 包装器缓存（★ 实例同一性的实现）。
    /// ★ 第一百零二轮修 §四-40②：换 <see cref="ConcurrentDictionary{TKey,TValue}"/> ——
    /// 该缓存被会话线程（每帧的 GetUser）与地面 tick 线程（视口 PopulateNearby）并发读写，
    /// 普通 Dictionary 的并发写会桶损坏，抛出的异常恰在 §四-6 那条无围栏读循环的过滤器之外。
    /// </summary>
    private readonly ConcurrentDictionary<int, GameObject> _wrappers = new();

    /// <summary>创建/命中计数（供自检断言缓存真的生效）。</summary>
    private int _created;
    private int _reused;

    internal GameObjectTable(ClientListener listener, Func<long>? clock = null)
    {
        _listener = listener;
        _clock = clock ?? (() => Environment.TickCount64);
    }

    /// <summary>包装器创建次数（缓存未命中）。</summary>
    public int CreatedCount => _created;

    /// <summary>包装器复用次数（缓存命中）。</summary>
    public int ReusedCount => _reused;

    /// <summary>槽位上限判据 —— 复刻 <c>sub_14003E7E0</c> 的 <c>&gt; 0x658F</c>（含）。</summary>
    public const int MaxIndex = GameObjectProperties.SlotMaxIndex;

    /// <summary>
    /// ★ <b><c>GetUser(index)</c></b> —— 复刻 <c>sub_140143E90 → sub_140143DE0 → sub_14003E7E0</c>。
    ///
    /// <para><b>原版逐行</b>：</para>
    /// <code>
    /// if ((unsigned)idx > 0x658F)                    → nil   // 上界（负数靠无符号强转天然被拒）
    /// obj = *(base + 8*idx + 8)                      // idx+1 寻址
    /// if (obj == null || *(int*)(obj+24) != 3)       → nil   // 只查状态
    /// // 否则：查 per-slot userdata 缓存，命中则 rawgeti 取出，未命中则创建 + luaL_ref
    /// </code>
    ///
    /// <para><b>⚠ 两个刻意的复刻细节</b>：</para>
    /// <list type="number">
    /// <item><b>不查 <c>Type</c></b> —— 怪物（<c>Type=2</c>）/NPC（<c>Type=3</c>）
    /// 只要 <c>+24==3</c> 也会被返回。这是原版行为，不是漏洞。
    /// （对比 <see cref="ClientSession.CanActInGame"/> 的五重门 —— 那是另一条路径。）</item>
    /// <item><b>负数索引</b> —— 原版把索引按 <c>unsigned</c> 比较，负数变成巨大值 ⇒ 被上界拒。
    /// 本方法显式判 <c>&lt; 0</c> 达成同一结果，并在自检里锁死这个等价性。</item>
    /// </list>
    /// </summary>
    /// <returns>存活对象的包装（★ 同一索引必返回<b>同一实例</b>）；否则 <c>null</c>（Lua 侧 <c>nil</c>）。</returns>
    public GameObject? GetUser(int index)
    {
        // ① 上界 + 负数（等价于原版的无符号比较）
        if (index < 0 || index > MaxIndex)
        {
            return null;
        }

        if (index < NonPlayerSlotCount)
        {
            lock (_nonPlayerSync)
            {
                if (_nonPlayers[index] is { } entity)
                {
                    return entity.IsAlive ? entity : null;
                }
            }
        }

        // ② 取对象；不存在 → nil
        if (!_listener.TryGetSession(index, out ClientSession? session) || session is null)
        {
            return null;
        }

        // ③ 存活判据：*(int*)(obj+24) == 3（只查状态，不查 Type）
        if (session.State != SessionState.InGame)
        {
            return null;
        }

        // ④ ★ per-slot 身份缓存（复刻 16*idx+160 的 luaL_ref 缓存）
        // ★ 第一百零二轮修 §四-40②：读-造-写改成原子形态 —— 先 TryGetValue 命中（快路径），
        //   未命中用 GetOrAdd 兜底竞态（并发首触同槽时两线程各造一个包装器、只有先入表的赢，
        //   败者的实例被丢弃 —— 「同槽同实例」语义由 GetOrAdd 返回值保证）。计数改 Interlocked。
        // ★ 2026-11-03（高/危报告 GameObjectTable.cs:116）：**命中路径必须复核会话身份**。
        //   报告描述的窗口：本线程 111 行取到会话并判 InGame 之后、133 行 GetOrAdd 之前，
        //   该槽被 ReleaseSlot 回收（先置 Empty 再发 SessionSlotReleased → Forget 此刻摘不到条目），
        //   随后新会话占用同一槽号 ⇒ 缓存里留下的是持有**已 Dispose 旧会话**的包装器，
        //   此后 GetUser 走快路径不再复核 State，脚本会把上一个角色的对象当活对象用。
        //   修法（报告建议的第一种）：命中与入表两侧都比对「包装器内会话 ≡ 当前槽会话」的引用相等。
        if (_wrappers.TryGetValue(index, out GameObject? cached))
        {
            if (ReferenceEquals(cached.Session, session))
            {
                Interlocked.Increment(ref _reused);
                return cached;
            }

            // 槽已易主 ⇒ 陈旧包装器作废（按值摘除：不误伤并发重建的新条目）。
            _wrappers.TryRemove(new KeyValuePair<int, GameObject>(index, cached));
            StaleWrapperDrops++;
        }

        var wrapper = new GameObject(index, session);
        GameObject winner = _wrappers.GetOrAdd(index, wrapper);
        if (ReferenceEquals(winner, wrapper))
        {
            Interlocked.Increment(ref _created);
            return wrapper;
        }

        if (!ReferenceEquals(winner.Session, session))
        {
            // 入表竞态里赢家也指向旧会话 ⇒ 同样判陈旧：摘掉后重走一次（本次调用仍只回一个对象）。
            _wrappers.TryRemove(new KeyValuePair<int, GameObject>(index, winner));
            StaleWrapperDrops++;
            winner = _wrappers.GetOrAdd(index, wrapper);
            if (ReferenceEquals(winner, wrapper))
            {
                Interlocked.Increment(ref _created);
                return wrapper;
            }
        }

        Interlocked.Increment(ref _reused);
        return winner;
    }

    /// <summary>★ 2026-11-03：命中路径上被判定为「持有已换代会话」而摘除的包装器数（自检/状态面）。</summary>
    internal int StaleWrapperDrops { get; private set; }

    /// <summary>
    /// 会话回收时清除对应槽的包装器缓存。
    ///
    /// <para><b>为什么必须清</b>：原版对象释放（<c>sub_1404A8540</c>，实为一个大型
    /// DeleteObject 流程）会把 <c>+24</c> 置 0，其 per-slot userdata 引用会被 <c>luaL_unref</c>。
    /// 若托管侧不清，则「槽位复用后 <c>GetUser</c> 返回旧包装器」会让脚本看到<b>上一个角色的属性</b>。
    /// </para>
    /// </summary>
    public void Forget(int index) => _wrappers.TryRemove(index, out _);

    /// <summary>当前缓存的包装器数（供自检与状态报告）。</summary>
    public int CachedCount => _wrappers.Count;

    /// <summary>分配独立怪物/NPC对象；未装载刷怪表前不自动生成实体。</summary>
    public GameObject? TryCreateNonPlayer(int objectType)
    {
        if (objectType is not (GameObject.ObjectTypeMonster or GameObject.ObjectTypeNpc))
        {
            return null;
        }

        lock (_nonPlayerSync)
        {
            long now = _clock();
            for (int scanned = 0; scanned < NonPlayerSlotCount; scanned++)
            {
                int index = _nonPlayerCursor;
                _nonPlayerCursor = (index + 1) % NonPlayerSlotCount;
                if (_nonPlayers[index] is not null
                    || (_releasedAt[index] is long released && now - released <= NonPlayerReuseDelayMs)
                    || !_listener.TryReserveNonPlayerSlot(index))
                {
                    continue;
                }

                var entity = new GameObject(index, null);
                GameObjectStorage.TrySetU16(entity, GameObjectProperties.Type, (ushort)objectType);
                GameObjectStorage.TrySetI32(entity, GameObjectProperties.Connected, (int)SessionState.Connected);
                _nonPlayers[index] = entity;
                return entity;
            }
        }
        return null;
    }

    /// <summary>装载完成后发布；与分配态(+24=1)分开，避免 GetUser 看到半初始化对象。</summary>
    public bool ActivateNonPlayer(GameObject entity)
    {
        if (entity.Index < 0 || entity.Index >= NonPlayerSlotCount) { return false; }
        lock (_nonPlayerSync)
        {
            if (!ReferenceEquals(_nonPlayers[entity.Index], entity)) { return false; }
            return GameObjectStorage.TrySetI32(entity, GameObjectProperties.Connected, (int)SessionState.InGame);
        }
    }

    /// <summary>按实例释放，阻止旧实体的迟到清理删除同槽的新占用者。</summary>
    public bool ReleaseNonPlayer(GameObject entity)
    {
        if (entity.Index < 0 || entity.Index >= NonPlayerSlotCount)
        {
            return false;
        }
        lock (_nonPlayerSync)
        {
            if (!ReferenceEquals(_nonPlayers[entity.Index], entity))
            {
                return false;
            }
            GameObjectStorage.TrySetI32(entity, GameObjectProperties.Connected, 0);
            _nonPlayers[entity.Index] = null;
            _releasedAt[entity.Index] = _clock();
            _listener.ReleaseNonPlayerSlot(entity.Index);
            return true;
        }
    }

    public IReadOnlyList<GameObject> NonPlayerSnapshot()
    {
        lock (_nonPlayerSync)
        {
            return _nonPlayers.Where(entity => entity is { IsAlive: true }).Cast<GameObject>().ToArray();
        }
    }

    /// <summary>
    /// 清空缓存（整服重载脚本时用）。
    /// </summary>
    public void Clear()
    {
        _wrappers.Clear();
    }
}
