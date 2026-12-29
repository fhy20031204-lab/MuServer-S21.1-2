namespace MuServer.DataServer;

/// <summary>
/// 20 槽服务器注册表 —— 原版 <c>sub_1400291A0</c>（AddServer）的等价物（2026-10-24，P1-5/P1-5b）。
///
/// <para><b>原版证据</b>（<c>ds_all_functions.c:28449-28645</c>）：</para>
/// <list type="bullet">
///   <item>槽有效性判据（28488-28489）：槽号 &lt; 0x14 且活跃标志非 0 且连接指针非空；</item>
///   <item>第一轮扫描（28490-28495）：在**无效槽**里挑「距上次注册 tick &gt; 10000ms」的**最老**者
///     ——死槽 10s 后可被顶替；从未使用的槽 tick=0，恒满足；</item>
///   <item>第二轮（28502-28515）：从轮转指针（DAT_1401B6404，AddServer 后 +1 回绕 20）起回绕扫
///     20 槽找第一个无效槽；</item>
///   <item>两轮皆空 ⇒ 满槽拒连：<c>"User connection refused due to no slot available ( %s:%d )"</c>
///     （28518-28533），返回 0（上层断连）；</item>
///   <item>lastTick 仅在 AddServer 写入（28584-28585），无每帧刷新（G5 证据不足 #45）。</item>
/// </list>
///
/// <para>定向发送面（P1-5b）：原版 0xFD/20 按槽表里的 ServerCode 匹配**单台** GS
/// （<c>sub_1400458E0</c> 遍历 20 槽找 <c>number == req[16..17]</c>）；0xFD/21 直接把
/// <c>req[16..17]</c> 当**槽位索引**取连接（<c>sub_140045970</c>）。本表同时承载这两个查找。</para>
/// </summary>
internal sealed class GameServerSlotTable
{
    internal const int SlotCount = 20;
    private const int StaleThresholdMs = 10000;

    private sealed record SlotState(int ConnectionId, string Name, ushort ServerCode);

    private readonly object _gate = new();
    private readonly SlotState?[] _slots = new SlotState?[SlotCount];
    // 死槽保留上次注册的 tick（原版 DelServer 清活跃/连接但不清 tick），供第一轮「10s 顶替」判据使用。
    private readonly long[] _lastTick = new long[SlotCount];
    private int _nextScan;

    /// <summary>
    /// AddServer：按原版两轮扫描分配槽。<paramref name="slot"/> = 分到的槽位（0..19）。
    /// false = 满 20 槽（原版拒连日志由调用方打）。
    /// </summary>
    public bool TryAdd(int connectionId, string name, ushort serverCode, out int slot)
    {
        long now = Environment.TickCount64;
        lock (_gate)
        {
            int chosen = -1;

            // ① 无效槽里挑 >10s 的最老者（原版 28490-28495：比较 now - tick，取最大）。
            long bestAge = -1;
            for (int i = 0; i < SlotCount; i++)
            {
                if (_slots[i] is not null)
                {
                    continue;
                }
                long age = now - _lastTick[i];
                if (age > StaleThresholdMs && age > bestAge)
                {
                    chosen = i;
                    bestAge = age;
                }
            }

            // ② 无 stale ⇒ 从轮转指针起回绕扫第一个空槽（28502-28515）。
            if (chosen == -1)
            {
                for (int n = 0; n < SlotCount; n++)
                {
                    int i = (_nextScan + n) % SlotCount;
                    if (_slots[i] is null)
                    {
                        chosen = i;
                        break;
                    }
                }
            }

            if (chosen == -1)
            {
                slot = -1;
                return false;
            }

            _slots[chosen] = new SlotState(connectionId, name, serverCode);
            _lastTick[chosen] = now;
            _nextScan = (chosen + 1) % SlotCount;
            slot = chosen;
            return true;
        }
    }

    /// <summary>DelServer（原版 <c>sub_140064E90</c>）：按连接摘槽；tick 保留（供顶替判据）。</summary>
    public void Remove(int connectionId)
    {
        lock (_gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                if (_slots[i]?.ConnectionId == connectionId)
                {
                    _slots[i] = null;
                }
            }
        }
    }

    /// <summary>当前活跃槽的（槽位, 连接序号）快照 —— 广播面（原版 20 槽遍历）。</summary>
    public IReadOnlyList<(int Slot, int ConnectionId)> ActiveSlots()
    {
        lock (_gate)
        {
            var list = new List<(int, int)>(SlotCount);
            for (int i = 0; i < SlotCount; i++)
            {
                if (_slots[i] is { } s)
                {
                    list.Add((i, s.ConnectionId));
                }
            }
            return list;
        }
    }

    /// <summary>按 ServerCode 找活跃槽的连接（0xFD/20 定向；原版遍历 20 槽精确匹配 number）。</summary>
    public int? FindConnectionByServerCode(ushort serverCode)
    {
        lock (_gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                if (_slots[i] is { } s && s.ServerCode == serverCode)
                {
                    return s.ConnectionId;
                }
            }
            return null;
        }
    }

    /// <summary>按连接序号找其占用的槽位（0xFD/20 回帧 [16..17] 要回显**请求方自己的槽号**）。</summary>
    public int? FindSlotByConnection(int connectionId)
    {
        lock (_gate)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                if (_slots[i]?.ConnectionId == connectionId)
                {
                    return i;
                }
            }
            return null;
        }
    }

    /// <summary>按槽位索引取活跃连接（0xFD/21 定向；原版直接以 req[16..17] 为槽下标）。</summary>
    public int? FindConnectionBySlot(int slot)
    {
        if (slot < 0 || slot >= SlotCount)
        {
            return null;
        }
        lock (_gate)
        {
            return _slots[slot]?.ConnectionId;
        }
    }

    /// <summary>槽位号 → 服务器名（AddServer 日志与状态面用）。</summary>
    public string? NameOfSlot(int slot)
    {
        if (slot < 0 || slot >= SlotCount)
        {
            return null;
        }
        lock (_gate)
        {
            return _slots[slot]?.Name;
        }
    }

    public int ActiveCount
    {
        get
        {
            lock (_gate)
            {
                int count = 0;
                for (int i = 0; i < SlotCount; i++)
                {
                    if (_slots[i] is not null)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
    }
}
