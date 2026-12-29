namespace MuServer.GameServer;

/// <summary>
/// ★ G-29 <b>BossBattle 活动实例状态</b> —— 原生全局 <c>dword_144CEFFB0</c>（实例旗）与
/// 那张 50 槽占用表（伪码里以 <c>n3_2</c> 出现）的本仓等价物。
///
/// <para><b>为什么必须先有这个东西</b>：入场实现体 <c>sub_1401B4240</c> 在券扫描命中之后立刻是
/// <c>if ( !dword_144CEFFB0 ) goto LABEL_9;</c> —— 而 <c>LABEL_9</c> 发的是那条 8B 结果帧
/// （<c>C1 08 32 FD ⟨i32 code⟩</c>），此时 <c>HIDWORD(v23)</c> 还停在 <c>v23 = -47052607</c>
/// 带来的 <b>-1</b>。⇒ <b>没有实例时原版回的是 code −1，不是沉默</b>。本仓此前停在
/// <c>StalledOnModel</c> 一帧不发，是与原版相反的对外行为。</para>
///
/// <para><b>生命周期（一手，但只取能直证的那半）</b>：<c>dword_144CEFFB0</c> 在伪码全库只出现
/// 3 处 —— <c>sub_1401B2250</c>（阶段推进）、<c>sub_1401B2490</c>（<c>n30 &gt; 0</c> 支置 1 /
/// <c>n30 &lt;= 0</c> 的 SetState STAND 支置 0）、以及读者 <c>sub_1401B4240</c>。
/// 两支的置值方向在不同阶段里来回切换，<b>「哪一相该是 1」尚未逐相定案</b> ⇒ 本类把它建成
/// 一个<b>显式、默认 0</b> 的旗，并且<b>不</b>由 <see cref="EventPhase"/> 猜一个映射：
/// 现网交付态（<c>[EventActivity] Enabled=0</c>、没有 BossBattle 阶段机）下它就是 0，
/// 与原生出厂态（没有该族调度器 ⇒ 旗从未被置 1）一致，L78 因此对每次请求回 <b>−1</b>。
/// 等该族阶段机建起来再按逐相取证打开置 1 的那条腿。</para>
///
/// <para><b>50 槽占用表</b>（<c>sub_1401B4240</c> L112..L145）：条目 12B、玩家号在元素内 +8，
/// 空槽哨兵是「&gt; 0x658F」；命中已在场 ⇒ <b>-4</b>，表满 ⇒ <b>-4</b>，否则登记。
/// <c>sub_1401B2ED0(&amp;n3_2)</c> = 已占数，与 <c>dword_1444D4E1C</c>
/// （= <c>Event.dat</c> 槽 15947 <c>BossBattleMaxUser</c>，部署件实测 6）比 ⇒ 满员 <b>-5</b>。
/// 本类把这三条的<b>容器与计数</b>建出来，供门链接；门链里它们的<b>次序</b>在 L83 之后，
/// 而 L83 读的是授权门（<c>sub_1404E2140</c>）后的全局 ⇒ 当前不可达，见 <c>BossBattleProtocol</c>。</para>
/// </summary>
internal static class BossBattleEventInstance
{
    /// <summary>占用表容量（原生 <c>while (n50 &lt; 50)</c> 的两处循环上限）。</summary>
    public const int SlotCapacity = 50;

    /// <summary>空槽哨兵 —— 原生判「空」用的是 <c>&gt; 0x658F</c>（26,000），不是 -1。</summary>
    public const int FreeSentinel = 0x6590;

    private static readonly object _sync = new();
    private static readonly int[] _occupancy = CreateFree();

    private static int[] CreateFree()
    {
        var table = new int[SlotCapacity];
        Array.Fill(table, FreeSentinel);
        return table;
    }

    /// <summary>
    /// <c>dword_144CEFFB0</c> 等价物。<b>默认 false</b>（= 原生出厂从未被置 1）⇒
    /// 入场腿的 L78 对每次请求回 code −1。置 true 的腿要等该族阶段机按逐相取证接上。
    /// </summary>
    public static bool InstanceLive { get; set; }

    /// <summary>已占数（<c>sub_1401B2ED0</c> 的等价读面）。</summary>
    public static int OccupiedCount
    {
        get { lock (_sync) { return _occupancy.Count(slot => slot < FreeSentinel); } }
    }

    /// <summary>该玩家号是否已在场（L112..L134 的命中支）。</summary>
    public static bool IsRegistered(int sessionIndex)
    {
        lock (_sync)
        {
            return Array.IndexOf(_occupancy, sessionIndex) >= 0;
        }
    }

    /// <summary>
    /// 登记进场（L137..L145）：已在场或表满 ⇒ false（调用方回 <b>-4</b>）；否则占一个空槽。
    /// </summary>
    public static bool TryRegister(int sessionIndex)
    {
        if ((uint)sessionIndex > 0x658F)
        {
            return false;
        }

        lock (_sync)
        {
            if (Array.IndexOf(_occupancy, sessionIndex) >= 0)
            {
                return false;
            }

            int free = Array.IndexOf(_occupancy, FreeSentinel);
            if (free < 0)
            {
                return false;                       // 表满 ⇒ 原生同为 -4
            }

            _occupancy[free] = sessionIndex;
            return true;
        }
    }

    /// <summary>离场/清场时释放（原生该表的清除在阶段收尾支，本仓先给一个唯一的释放入口）。</summary>
    public static void Release(int sessionIndex)
    {
        lock (_sync)
        {
            int at = Array.IndexOf(_occupancy, sessionIndex);
            if (at >= 0)
            {
                _occupancy[at] = FreeSentinel;
            }
        }
    }

    /// <summary>整表清空（阶段收尾 / 台架复位）。</summary>
    public static void Clear()
    {
        lock (_sync)
        {
            Array.Fill(_occupancy, FreeSentinel);
        }
    }

    /// <summary>台架用：把旗与占用表一起复位。</summary>
    internal static void ResetForTest()
    {
        InstanceLive = false;
        Clear();
    }
}
