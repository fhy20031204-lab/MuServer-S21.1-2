namespace MuServer.GameServer;

/// <summary>
/// ★ G-29 阶段词汇 —— 原版 <c>CScheduleManager</c> 的状态串，一手直证在
/// <c>0x1401B2910</c>（五个串在同一函数里全部可见）。
///
/// <para><b>这套词汇是共享的，不是每个活动自造一套</b>：<c>0x1403D8CE0</c>（444 行）一键全员清零时，
/// 对 BloodCastle / CastleDeep / ChaosCastleSurvival / DevilSquare / ITR / RAKLION / Doppelganger /
/// BossBattleEvent / EvoMon 逐个打 <c>SetState BLANK</c> ⇒ 这些域共用同一状态机词汇
/// （见 <c>_功能面对照/impl/GS-功能面补完-2026-10-24/C-活动事件副本与BossZone.md</c> §2-1）。</para>
///
/// <para>继承 <c>CScheduleManager::vftable</c> 的 8 个活动域（伪码直证）：
/// <c>0x1401B2BA0</c>(BossBattleEvent)、<c>0x1401C3A30</c>(DungeonLeague)、<c>0x1402D0610</c>(CBloodCastle)、
/// <c>0x1402E3050</c>(CCastleDeep)、<c>0x14033C450</c>(CDevilSquare)、<c>0x1402B9150</c>(AcheronGuardian)、
/// <c>0x140375FA0</c>(CInvasionManager)、<c>0x1401B6E70</c>(CChaosCastleSurvival)。</para>
/// </summary>
internal enum EventPhase
{
    /// <summary>未排期 / 已被一键清零 —— 活动对本拍不存在。</summary>
    Blank = 0,
    /// <summary>空场（已开榜但还没进人）。</summary>
    Empty,
    /// <summary>允许入场等待开战。</summary>
    Stand,
    /// <summary>进行中。</summary>
    Start,
    /// <summary>收尾清场。</summary>
    Clean,
}

/// <summary>
/// 一条排期槽：原版是 50 槽 × 7 dword（<c>0x1401B2BA0</c>），条目含「星期 / 时 / 分 / …」。
/// <para>★ <b>2026-11-02 订正（R171）</b>：本注释原写「S21 部署件里没有这份时间表 —— BC 的时刻来自
/// 各活动自己的 <c>.txt</c>，而该件不在仓库 ⇒ 时刻属证据缺口」。现场复核<b>证死</b>这一句：
/// 两份厂商包都有 <c>Data\Event\BloodCastle.dat</c>（sha256 <c>17ad11fe…201f6e72</c> / 1,561 B，
/// 逐字节全等），且 <c>GameServerInfo - Path.dat</c> 第 77 行就登记了
/// <c>BloodCastle=Event\BloodCastle.dat</c> ⇒ 原生确实打开它。缺的是<b>本仓没导入</b>，不是没取证。
/// 该件已入库并接成 <see cref="BloodCastleEventTable"/> 的排期生产者；<b>槽仍允许由调用方注入</b>，
/// 因为 ini 显式 <c>Schedule=</c> 是运营覆盖件的正道，两条来源并存而不是互相替代。</para>
/// </summary>
/// <param name="Days">生效的星期集合（<b>本地</b> <see cref="DayOfWeek"/>，与原版
/// <c>GetLocalTime().wDay</c> 同源口径）。</param>
/// <param name="StartHour">开战小时（0..23，本地）。</param>
/// <param name="StartMinute">开战分钟（0..59）。</param>
/// <param name="DurationMinutes">进行中的分钟数；&lt; 1 视为非法，装载时夹到 1。</param>
/// <param name="BattleType">战斗类型 1..3 —— 原版 <c>0x1401BB000</c> 用 <c>wDay</c> 比三组日号
/// 后由 <c>0x1401BB160</c> 取的就是这个值，不是本仓自造的档位号。</param>
/// <param name="CloseMinutes">收尾清场分钟数（件里的 <c>CloseTime</c>）；&lt; 1 夹到 1。
/// 原版 <c>CBloodCastle::SetState_EMPTY</c>（<c>sub_1402D0610</c>）在这一档做清场。</param>
internal readonly record struct EventScheduleSlot(
    IReadOnlySet<DayOfWeek> Days, int StartHour, int StartMinute, int DurationMinutes, int BattleType,
    int CloseMinutes = 1)
{
    public bool IsValid =>
        Days.Count > 0 && StartHour is >= 0 and <= 23 && StartMinute is >= 0 and <= 59 && BattleType > 0;
}

/// <summary>
/// ★ <c>CScheduleManager</c> 的本仓等价物：排期表 + 「下一个未来时刻」求解 + 阶段推进。
///
/// <para>原版求解口径（<c>0x1401B2BA0</c> 一族）：<c>time64()</c> + <c>difftime64()</c> 在所有槽里
/// 取<b>最小的大于现在的未来时刻</b>，把剩余秒写进 <c>+16</c>、把开启时刻写进 <c>+20</c>，
/// 并打 <c>"[X] Sync Start Time. [%d] min remain"</c>。本仓保留同一语义与同一句日志形状。</para>
/// </summary>
internal sealed class EventSchedule
{
    private readonly List<EventScheduleSlot> _slots = [];
    private readonly object _sync = new();

    public EventSchedule(IEnumerable<EventScheduleSlot> slots)
    {
        foreach (EventScheduleSlot slot in slots)
        {
            if (!slot.IsValid)
            {
                continue;
            }

            _slots.Add(slot with
            {
                DurationMinutes = Math.Max(1, slot.DurationMinutes),
                CloseMinutes = Math.Max(1, slot.CloseMinutes),
            });
        }
    }

    /// <summary>已装载的合法槽数（非法槽在构造期就被丢掉）。</summary>
    public int SlotCount
    {
        get { lock (_sync) { return _slots.Count; } }
    }

    /// <summary>是否排过期 —— 原版 <c>SetState BLANK</c> 的判据之一：没有可用槽时活动恒在 Blank。</summary>
    public bool HasSlots => SlotCount > 0;

    /// <summary>
    /// 下一个开战时刻（严格大于 <paramref name="now"/>，本地时区）。
    /// <para>跨周回绕：本周全部已过 ⇒ 取下一周最早的一条。找不到（空表）⇒ false。</para>
    /// </summary>
    internal bool TryNextStart(DateTime now, out DateTime startLocal, out EventScheduleSlot slot)
    {
        DateTime best = DateTime.MinValue;
        EventScheduleSlot bestSlot = default;
        bool found = false;

        lock (_sync)
        {
            for (int dayOffset = 0; dayOffset <= 7 && !found; dayOffset++)
            {
                foreach (EventScheduleSlot candidate in _slots)
                {
                    if (!candidate.Days.Contains(now.Date.AddDays(dayOffset).DayOfWeek))
                    {
                        continue;
                    }

                    DateTime at = now.Date.AddDays(dayOffset)
                        .AddHours(candidate.StartHour).AddMinutes(candidate.StartMinute);
                    if (at <= now)
                    {
                        continue;
                    }

                    if (!found || at < best)
                    {
                        best = at;
                        bestSlot = candidate;
                    }

                    found = true;
                }
            }
        }

        startLocal = best;
        slot = bestSlot;
        return found;
    }

    /// <summary>
    /// 按<b>本地</b>星期取战斗类型（原版 <c>0x1401BB000</c> 比三组日号 ⇒ 1/2/3）。
    /// 没有任何槽命中该天时返回 0（原版语义：不属于今天任何一种战斗）。
    /// </summary>
    internal int BattleTypeOf(DayOfWeek day)
    {
        lock (_sync)
        {
            foreach (EventScheduleSlot slot in _slots)
            {
                if (slot.Days.Contains(day))
                {
                    return slot.BattleType;
                }
            }
        }

        return 0;
    }

    /// <summary>
    /// 一拍的阶段推进。<paramref name="now"/> 是本地当前时刻；<paramref name="startLocal"/> /
    /// <paramref name="slot"/> 是本轮由 <see cref="TryNextStart"/> 解出来的那一场。
    /// <para>阶段序列（原版词表能直证的就是这五档的循环）：
    /// Blank →（提前 <paramref name="standLeadMinutes"/> 分钟）Stand →（到点）Start →
    /// （持续满 <c>DurationMinutes</c>）Clean → Blank。</para>
    /// <para>★ <paramref name="standLeadMinutes"/> 同样是排期数值的一部分，本仓不写死默认值：
    /// 调用方从配置取，取不到就传 0 ⇒ 没有独立等待期，直接 Blank→Start。</para>
    /// </summary>
    internal EventPhase PhaseAt(DateTime now, DateTime startLocal, EventScheduleSlot slot, int standLeadMinutes)
    {
        if (now < startLocal)
        {
            // 原版「Sync Start Time」那条日志就落在这段：还没开，报剩余分钟。
            return standLeadMinutes > 0 && (startLocal - now).TotalMinutes <= standLeadMinutes
                ? EventPhase.Stand
                : EventPhase.Empty;
        }

        if (now < startLocal.AddMinutes(slot.DurationMinutes))
        {
            return EventPhase.Start;
        }

        if (now < startLocal.AddMinutes(slot.DurationMinutes + Math.Max(1, slot.CloseMinutes)))
        {
            return EventPhase.Clean;
        }

        return EventPhase.Blank;
    }

    /// <summary>原版 <c>"[%d] min remain"</c> 的取值：距下一场的剩余整分钟（负数夹 0）。</summary>
    internal static int MinutesRemaining(DateTime now, DateTime startLocal)
    {
        double minutes = (startLocal - now).TotalMinutes;
        return minutes <= 0 ? 0 : (int)minutes;
    }
}
