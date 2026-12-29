using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// ★ G-29 活动闭环自测：入场限次帧形（DS 0xEC）、排期求解、阶段推进、
/// 入场四道门、日清只清日界槽、一键清零。
///
/// <para><b>为什么每条都要手算</b>：本仓的规矩是金标由伪码手推，不从自家代码回读
/// （回读只会把 bug 钉成"预期值"）。下面每个期望数旁边都写了它是从哪条原生判据来的。</para>
/// </summary>
internal static class SelfTestEventActivity
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("event-activity: " + message);
            }
        }

        checks += VerifyEventMapEntryInfo();
        checks += VerifyBloodCastleSectionFile();

        // ---------- ① DS 0xEC/00 读请求：40B 帧形 ----------
        byte[] read = EventEntryLimitProtocol.BuildReadRequest(0x0102030405060708L, 0x11223344);
        Check(read.Length == 40 && read[0] == 0x38
                && BinaryPrimitives.ReadInt32LittleEndian(read.AsSpan(1, 4)) == 40
                && read[5] == 0xF9 && read[8] == 0xEC && read[9] == 0x00
                && BinaryPrimitives.ReadInt32LittleEndian(read.AsSpan(12, 4)) == 0x11223344
                && BinaryPrimitives.ReadInt64LittleEndian(read.AsSpan(32, 8)) == 0x0102030405060708L,
            $"0xEC/00 读请求：[0]=38 [1..4]=40 [5]=F9 [8]=EC [9]=00 回显@12 角色号 i64@32（实得 {Convert.ToHexString(read)}）");

        // ---------- ② DS 0xEC/01 写请求：Name GBK@16..26 · EventType@27 · Count@28 · i64@32 ----------
        byte[] save = EventEntryLimitProtocol.BuildSaveRequest(9001, "Hero", eventType: 0, count: 3, echo: 77);
        Check(save.Length == 40 && save[8] == 0xEC && save[9] == 0x01
                && Encoding.ASCII.GetString(save, 16, 11).TrimEnd('\0') == "Hero"
                && save[27] == 0 && save[28] == 3
                && BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(32, 8)) == 9001,
            "0xEC/01 写请求的四个字段偏移必须与 DS 侧 ParseSaveRequest 完全同形（错位 = 记到别的活动列）");
        Check(save[26] == 0, "名字槽第 11 字节必须是终止符 0（GBK 11B 定长槽）");
        bool threw = false;
        try { _ = EventEntryLimitProtocol.BuildSaveRequest(1, "X", eventType: 8, count: 1, echo: 1); }
        catch (ArgumentOutOfRangeException) { threw = true; }
        Check(threw, "EventType 越界必须在构帧侧就挡住（DS 侧对未知类型只记日志不落列 ⇒ 静默丢次数更糟）");

        // ---------- ③ 回程消费：[16] 有无行标志门控（原版 FUN_1402ffc80） ----------
        byte[] replyFound = new byte[28];
        replyFound[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(replyFound.AsSpan(1, 4), 28);
        replyFound[5] = 0xF9; replyFound[8] = 0xEC;
        BinaryPrimitives.WriteInt32LittleEndian(replyFound.AsSpan(12, 4), 55);
        replyFound[16] = 1;
        replyFound[17] = 4; replyFound[18] = 9;   // EntryBloodCastle=4、EntryChaosCastle=9
        byte[]? found = EventEntryLimitProtocol.TryReadReply(replyFound, 55);
        Check(found is not null && found.Length == 8 && found[0] == 4 && found[1] == 9,
            $"有行支按八列原样入账（实得 {Convert.ToHexString(found ?? [])}）");
        Check(EventEntryLimitProtocol.TryReadReply(replyFound, 56) is null,
            "回显号对不上 ⇒ 不认领（迟到/串号回包不得覆盖新状态）");
        Check(EventEntryLimitProtocol.ReplyEcho(replyFound) == 55 && EventEntryLimitProtocol.IsReadReply(replyFound),
            "回程族判定 + 回显号读取（宿主按族认领、按号配对）");

        byte[] replyNoRow = (byte[])replyFound.Clone();
        replyNoRow[16] = 0;                        // 无行 / DB 故障：DS 侧八列写 0，但即便它写脏值也不该被读
        replyNoRow[17] = 0xFF;
        byte[]? noRow = EventEntryLimitProtocol.TryReadReply(replyNoRow, 55);
        Check(noRow is not null && noRow[0] == 0 && noRow[1] == 0,
            "★ 原版 [16]==0 时**根本不读**八列 ⇒ 本仓同样取 0：把「查无此角色」当「没用过」，"
            + "写错就会把全服新角色挡在活动门外");

        // ---------- ④ 排期条目解析：不接受宽松写法 ----------
        Check(GameServerHost.TryParseScheduleSlot("1-2-3@20:00=60#1", out EventScheduleSlot parsed)
                && parsed.StartHour == 20 && parsed.StartMinute == 0 && parsed.DurationMinutes == 60
                && parsed.BattleType == 1
                && parsed.Days.SetEquals([DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday]),
            "合法条目（日@时:分=分钟#战斗类型）⇒ 周一/二/三 @20:00 · 60min · type1");
        Check(GameServerHost.TryParseScheduleSlot("7@09:30=45#3", out EventScheduleSlot sunday)
                && sunday.Days.SetEquals([DayOfWeek.Sunday]) && sunday.StartHour == 9
                && sunday.StartMinute == 30 && sunday.DurationMinutes == 45 && sunday.BattleType == 3,
            "「7」按周一=1…周日=7 的口径折回 DayOfWeek.Sunday（不是周三，也不是 0=Monday）");
        foreach (string bad in new[] { "20:00=60#1", "1@20:00#1", "1@20=60#1", "1@24:00=60#1",
                "1@20:60=60#1", "1@20:00=0#1", "1@20:00=60#0", "0@20:00=60#1", "8@20:00=60#1", "" })
        {
            Check(!GameServerHost.TryParseScheduleSlot(bad, out _), $"非法条目必须拒：\"{bad}\"");
        }

        // ---------- ⑤ 排期求解：最远不过下周、跨周回绕、无表 ⇒ 不跑 ----------
        var allDays = new HashSet<DayOfWeek>(Enum.GetValues<DayOfWeek>());
        var tonight = new EventScheduleSlot(allDays, 20, 0, 60, 1);
        var schedule = new EventSchedule([tonight]);
        Check(schedule.HasSlots && schedule.SlotCount == 1, "一条合法槽 ⇒ HasSlots");
        Check(schedule.TryNextStart(new DateTime(2026, 10, 30, 19, 0, 0), out DateTime next19, out _)
                && next19 == new DateTime(2026, 10, 30, 20, 0, 0),
            "今天 20:00 还没到 ⇒ 就取今天，不跳到明天（实得 " + next19 + "）");
        Check(schedule.TryNextStart(new DateTime(2026, 10, 30, 21, 30, 0), out DateTime nextLate, out _)
                && nextLate == new DateTime(2026, 10, 31, 20, 0, 0),
            "今天这场已经过完 ⇒ 跨天回绕到明天 20:00（实得 " + nextLate + "）");
        Check(EventSchedule.MinutesRemaining(new DateTime(2026, 10, 30, 19, 17, 0), next19) == 43,
            "「Sync Start Time … min remain」那条日志的分钟数 = 向下取整");
        Check(new EventSchedule([]).SlotCount == 0 && !new EventSchedule([]).HasSlots,
            "空表 ⇒ HasSlots=false ⇒ 控制器恒 Blank（不拿空表假装在跑）");
        Check(new EventSchedule([new EventScheduleSlot(allDays, 9, 0, 30, 2)])
                .BattleTypeOf(DayOfWeek.Monday) == 2, "BattleTypeOf 按天取原版 1/2/3 那一档");
        Check(new EventSchedule([new EventScheduleSlot(new HashSet<DayOfWeek> { DayOfWeek.Monday }, 9, 0, 30, 2)])
                .BattleTypeOf(DayOfWeek.Friday) == 0, "该天不在任何槽里 ⇒ 0（不是 1，也不是抛）");

        // ---------- ⑥ 阶段序列：Empty → Stand → Start → Clean → Blank ----------
        using (var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-event-activity")))
        {
            var state = new EventStateStore();
            var activity = new EventActivityController(log, state, schedule,
                entryEventType: 0, dailyEntryLimit: 2, maxUsers: 0, standLeadMinutes: 10);
            Check(activity.Phase == EventPhase.Blank, "建出来恒 Blank（等第一拍）");

            Check(activity.Tick(new DateTime(2026, 10, 30, 19, 0, 0)) == EventPhase.Empty, "距开 60min、等待期 10min ⇒ Empty");
            Check(activity.EvaluateEntry(5001) == EventEntryReject.WrongPhase, "Empty 不放行入场");
            Check(activity.Tick(new DateTime(2026, 10, 30, 19, 55, 0)) == EventPhase.Stand, "距开 5min ≤ 等待期 ⇒ Stand");
            Check(activity.EvaluateEntry(5001) == EventEntryReject.EntryCountUnknown,
                "★ 限次还没从 DS 取回 ⇒ 拦（把「没查到」当「没用过」就是复制入场次数）");
            activity.ApplyEntryCounts(5001, [0, 0, 0, 0, 0, 0, 0, 0]);
            Check(activity.EvaluateEntry(5001) == EventEntryReject.None, "查回来是 0 次 ⇒ 放行");

            byte[] saveFrame = activity.CommitEntry(5001, "Hero");
            Check(saveFrame[27] == 0 && saveFrame[28] == 1,
                "CommitEntry 出的 0xEC/01 必须是「EventType=0 列、次数 1」");
            Check(activity.PeekEntryCount(5001) == 1, "本地限次同步 +1（不等 DS 确认：DS 那一支本来就无回帧）");
            activity.CommitEntry(5001, "Hero");
            Check(activity.EvaluateEntry(5001) == EventEntryReject.DailyLimitReached, "日限 2 用满 ⇒ 拦");
            Check(activity.EvaluateEntry(5002) == EventEntryReject.EntryCountUnknown,
                "别的人没查过 ⇒ 仍按 EntryCountUnknown，不共享别人的额度");

            Check(activity.Tick(new DateTime(2026, 10, 30, 20, 30, 0)) == EventPhase.Start, "进入 60min 窗口 ⇒ Start");
            activity.Leave(5001);
            Check(activity.Tick(new DateTime(2026, 10, 30, 21, 0, 30)) == EventPhase.Clean,
                "过了 Duration 但在 +1min 内 ⇒ Clean（这一拍必须看得见，不能被立刻改写成 Blank）");
            Check(activity.Tick(new DateTime(2026, 10, 30, 21, 5, 0)) == EventPhase.Blank
                    || activity.Tick(new DateTime(2026, 10, 30, 21, 5, 0)) == EventPhase.Empty,
                "Clean 之后重新求解下一场 ⇒ 回到未开状态");

            // ★ 用「真实今天 +1」而不是写死日期：入账侧的 dayTag 取 DateTime.Now，
            //   写死 2026-10-31 会在本机日期恰好是 10-31 时变成「同一天」⇒ 假红。
            Check(activity.RollDay(DateOnly.FromDateTime(DateTime.Now).AddDays(1)) >= 1,
                "日清跨到新一天 ⇒ 带日界标记的限次槽被清");
            Check(activity.PeekEntryCount(5001) is null,
                "★ 日清后限次归零 ⇒ 变回「没查过」，必须重新问 DS（不能沿用昨天的计数）");
            Check(state.Snapshot().Count(pair => pair.Key.StartsWith("event.entry.", StringComparison.Ordinal)) == 0,
                "状态槽里不再残留任何入场限次");

            // 一键清零（异常退出支）：先放两个人进去，再清。
            activity.Tick(new DateTime(2026, 10, 31, 19, 55, 0));
            activity.ApplyEntryCounts(6001, [0, 0, 0, 0, 0, 0, 0, 0]);
            activity.CommitEntry(6001, "A");
            activity.CommitEntry(6002, "B");
            Check(activity.OccupantCount == 2, $"两场提交后在场 2 人（实得 {activity.OccupantCount}）");
            activity.LeaveAll("台架模拟进程关停");
            Check(activity.OccupantCount == 0 && activity.Phase == EventPhase.Blank,
                "LeaveAll = 原版 0x1403D8CE0 那一支：撤下全部在场 + SetState BLANK");
        }

        // ---------- ⑦ 人数上限这一道门（MaxUsers>0 才生效，配 0 = 不拦） ----------
        using (var log2 = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-event-activity2")))
        {
            var capped = new EventActivityController(log2, new EventStateStore(), schedule,
                entryEventType: 0, dailyEntryLimit: 0, maxUsers: 1, standLeadMinutes: 10);
            capped.Tick(new DateTime(2026, 10, 30, 19, 55, 0));
            Check(capped.EvaluateEntry(7001) == EventEntryReject.None, "上限 1、场上 0 ⇒ 放行");
            capped.CommitEntry(7001, "A");
            Check(capped.EvaluateEntry(7002) == EventEntryReject.Full, "场上已满 ⇒ Full");
            capped.Leave(7001);
            Check(capped.EvaluateEntry(7002) == EventEntryReject.None,
                "★ 异常退出（掉线/离场）释放占位后必须能再放人 —— 否则一场就锁死名额");
        }

        // ---------- ⑦½ Clean 逐人清场出口（原版 sub_1402D0610：14B + sub_1404AD190(obj,504)） ----------
        {
            Check(Convert.ToHexString(GameServerHost.BuildBloodCastleCleanupFrame())
                    == "C10E9B020000000000000000FF00",
                "收场 14B = C1 0E 9B 02 … 00 FF 00（v33=3777/v34=667/v35=0/v36=-1；末字节原版栈填充，本仓写 0）");
            using var cleanupLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-event-activity-cleanup"));
            var cleanup = new EventActivityController(cleanupLog, new EventStateStore(), schedule,
                entryEventType: 0, dailyEntryLimit: 0, maxUsers: 0, standLeadMinutes: 10);
            cleanup.Tick(new DateTime(2026, 10, 30, 19, 55, 0));
            cleanup.CommitEntry(8001, "A");
            cleanup.CommitEntry(8002, "B");
            var seen = new List<long>();
            cleanup.CleanupParticipant = c => { seen.Add(c); return c == 8001; };
            cleanup.Tick(new DateTime(2026, 10, 30, 20, 0, 30)); // 进 Start，_openedAtTicks 非 0
            cleanup.Tick(new DateTime(2026, 10, 30, 21, 0, 30));
            Check(seen.Count == 2 && seen.Contains(8001) && seen.Contains(8002) && cleanup.OccupantCount == 0,
                "Clean 一档对每个在场角色调用清场出口（离线/失败不阻断其余人），并清空占用");
        }

        // ---------- ⑧ EventLoop 本身终于有人驱动（旧账「无宿主驱动」） ----------
        {
            int ran = 0;
            var loop = new EventLoop(new ServerLog(Path.Combine(Path.GetTempPath(), "gs-event-loop")),
                new EventLoopOptions { Enabled = false },
                state: new EventStateStore());
            loop.Table.Register("Probe", TimeSpan.FromMilliseconds(1000), () => ran++, enabled: true);
            Check(loop.TickCount == 0 && ran == 0, "没 Start 之前一拍都不打");
            Check(loop.Table.Tasks.Count(task => task.Enabled) == 1, "enabled:true 的注册项确实被打开");
            loop.TickOnce(Environment.TickCount64 + 1500);
            Check(ran == 1, $"TickOnce 真的执行了已启用的调度项（实得 ran={ran}）");
            loop.TickOnce(Environment.TickCount64 + 1600);
            Check(ran == 1, $"未到间隔 ⇒ 不重复执行（实得 ran={ran}）");
            loop.TickOnce(Environment.TickCount64 + 2600);
            Check(ran == 2, "跨过间隔 ⇒ 再执行一次");
            Check(loop.FailedTicks == 0, "健康拍不记账失败");
        }

        // ---------- ⑨ 状态槽的两类生存期 ----------
        {
            var store = new EventStateStore();
            store.Set("expiring", "x", EventStateLifetime.Expiring, ttl: TimeSpan.FromMilliseconds(-50));
            store.Set("persistent", "p", dayTag: new DateOnly(2026, 10, 30));
            store.Set("plain", "q");
            Check(store.TryGet<string>("expiring", out _) == false, "过期槽读到时按已失效并顺手清掉");
            Check(store.ClearExpired(DateTimeOffset.UtcNow) >= 0, "ClearExpired 可反复调用");
            Check(store.RollDay(new DateOnly(2026, 10, 31)) == 1, "只清带日界标记的那一个");
            Check(store.Contains("plain"), "不带日界的跨拍持久态不受日清影响");
        }

        // ---------- ⑩ 客户端入场码 0x9A 的帧层（sub_1402D35C0） ----------
        {
            byte[] result = EventEntryLimitProtocol.BuildClientEntryResult(
                EventEntryLimitProtocol.ClientEntryCodeBadSlotOrTicket);
            Check(result.Length == 4 && result[0] == 0xC1 && result[1] == 0x04 && result[2] == 0xC3 && result[3] == 0x01,
                "★ 结果帧必须 = 字面量 12780737 的 LE（C1 04 C3 00）+ BYTE3=code ⇒ C1 04 C3 01");
            Check(EventEntryLimitProtocol.BuildClientEntryResult(EventEntryLimitProtocol.ClientEntryCodeLimit)[3] == 0x0B,
                "限次支 code = 11（0x0B）");

            Check(EventEntryLimitProtocol.IsClientEntrySlotAllowed(0)
                    && EventEntryLimitProtocol.IsClientEntrySlotAllowed(203),
                "槽域下段 [0,203] 放行");
            Check(!EventEntryLimitProtocol.IsClientEntrySlotAllowed(204)
                    && !EventEntryLimitProtocol.IsClientEntrySlotAllowed(235),
                "槽 204..235 在 (u8)(slot+52)<=0x1F 的拒绝域内");
            Check(EventEntryLimitProtocol.IsClientEntrySlotAllowed(236)
                    && EventEntryLimitProtocol.IsClientEntrySlotAllowed(238),
                "槽 236..238（特殊三槽）放行");
            Check(!EventEntryLimitProtocol.IsClientEntrySlotAllowed(239)
                    && !EventEntryLimitProtocol.IsClientEntrySlotAllowed(255),
                "slot >= 0xEF 一律拒");
            Check(EventEntryLimitProtocol.ClientEntryEventTypeCount == 8
                    && EventEntryLimitProtocol.CgEventEntry == 0x9A,
                "八列类型域 + 内码 0x9A（wire 0x81）");

            // ★ 0x9A L53 件开关门：dword_1444D42C0 = IsInstanceServer（装载器 a1+60880 一手）。
            //   `!BloodCastleEvent && IsInstanceServer==1` 才静默；部署件 IsInstanceServer=0 ⇒ 不静默。
            Check(EventEntryLimitProtocol.ClientEntrySwitchSilences(bloodCastleOn: false, instanceServer: true),
                "实例服 + 血堡关 ⇒ 整支静默");
            Check(!EventEntryLimitProtocol.ClientEntrySwitchSilences(true, true),
                "血堡开 ⇒ 不静默（与实例服无关）");
            Check(!EventEntryLimitProtocol.ClientEntrySwitchSilences(false, false),
                "普通 GS（IsInstanceServer=0）+ 血堡关 ⇒ 不静默 —— 部署件形态");
            Check(!EventEntryLimitProtocol.ClientEntrySwitchSilences(true, false),
                "普通 GS + 血堡开 ⇒ 不静默");
        }

        return checks;
    }

    /// <summary>
    /// ★ G-29 实例服档位表 + 门映射的纯函数自测（数据用最小 XML，期望由
    /// <c>sub_140209D60</c> 的伪码手推：Level+MasterLevel ∈ [Min,Max] ∧ 职业旗非 0）。
    /// </summary>
    private static int VerifyEventMapEntryInfo()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("event-activity: " + message);
            }
        }

        const string xml = """
            <EventMapEntryInfoManager>
              <EventInfo ID="1">
                <LevelInfo EntryLevel="0" MinLevel="50" MaxLevel="399" DW="1" DK="1" FE="1" MG="1" DL="1" SU="1" RF="1" GL="1" RW="1" SL="1" GC="1" KM="1" LM="1" IK="1" AL="1" CS="1" Name="BC1" />
                <LevelInfo EntryLevel="1" MinLevel="400" MaxLevel="-1" DW="1" DK="0" FE="1" MG="1" DL="1" SU="1" RF="1" GL="1" RW="1" SL="1" GC="1" KM="1" LM="1" IK="1" AL="1" CS="1" Name="BC2" />
              </EventInfo>
            </EventMapEntryInfoManager>
            """;
        EventMapEntryInfoTable.Install(EventMapEntryInfoTable.Parse(xml));
        Check(EventMapEntryInfoTable.Count == 1,
            "事件表 1 条 EventInfo");
        Check(EventMapEntryInfoTable.ResolveEntryLevel(1, 50, 1) == 0,
            "BC 档 0：50 级 + DK ⇒ EntryLevel 0");
        Check(EventMapEntryInfoTable.ResolveEntryLevel(1, 399, 1) == 0,
            "BC 档 0 上界 399 含");
        Check(EventMapEntryInfoTable.ResolveEntryLevel(1, 400, 1) == -1,
            "档 1 的 DK 旗 = 0 ⇒ 不命中（sub_140209D60 的 record[class+4] 门）");
        Check(EventMapEntryInfoTable.ResolveEntryLevel(1, 400, 0) == 1,
            "档 1：DW 旗 = 1 ⇒ EntryLevel 1");
        Check(EventMapEntryInfoTable.ResolveEntryLevel(1, 49, 0) == -1,
            "低于 50 无档 ⇒ -1");
        Check(EventMapEntryInfoTable.ResolveEntryLevel(2, 50, 0) == -1,
            "事件不存在 ⇒ -1");
        Check(EventMapEntryInfoTable.ResolveEntryLevel(1, 400, 16) == -1,
            "职业索引越界 ⇒ -1");

        Check(EventEntryLimitProtocol.ClientEntryGateForTier(0) == 66
                && EventEntryLimitProtocol.ClientEntryGateForTier(5) == 71
                && EventEntryLimitProtocol.ClientEntryGateForTier(6) == 80
                && EventEntryLimitProtocol.ClientEntryGateForTier(7) == 271
                && EventEntryLimitProtocol.ClientEntryGateForTier(8) == -1,
            "档 0..5→66..71 · 6→80 · 7→271 · 越界 -1（sub_1402D35C0 switch）");
        Check(EventEntryLimitProtocol.ClientEntryCodeSuccess == 0
                && EventEntryLimitProtocol.ClientEntryCodeNotOpen == 2
                && EventEntryLimitProtocol.ClientEntryCodeTierTooLow == 3
                && EventEntryLimitProtocol.ClientEntryCodeTierTooHigh == 4
                && EventEntryLimitProtocol.ClientEntryCodeFull == 5
                && EventEntryLimitProtocol.ClientEntryCodeWindow == 7
                && EventEntryLimitProtocol.ClientEntryCodeLimit == 11,
            "实例服结果码 0/2/3/4/5/7 + 限次 11");

        return checks;
    }

    /// <summary>
    /// ★ G-29 排期<b>数据生产者</b>自测（2026-11-02）：分节件读者 + 血堡件类型化读面。
    ///
    /// <para><b>期望数从哪来</b>：件本体。权威包
    /// <c>MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026\Data\Event\BloodCastle.dat</c>
    /// （1,561 B / sha256 <c>17ad11fe78d6018d9b5a16a0f18c8810d51fdc2c801806bc1f1be939201f6e72</c>，
    /// 与 MUPAK 包逐字节全等）已随构建落进 <c>bin\...\Data\Event\</c> —— 本方法的时:分:秒与奖励数值
    /// 断言读的是<b>这份真件</b>，内嵌串只钉读者本身的边界（通配 / 十六进制 / 坏形）。</para>
    /// </summary>
    private static int VerifyBloodCastleSectionFile()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("event-activity: " + message);
            }
        }

        // ---------- A. 读者本身：节号/列名/end/通配/十六进制 ----------
        string sample = string.Join('\n',
            "0",
            "//WarningTime   NotifyTime   EventTime   CloseTime",
            "5               1            0xf         4",
            "end",
            "",
            "1",
            "//Year   Month   Day   DoW   Hour   Minute   Second",
            "*        *       *     3     20     30       0",
            "end",
            "",
            "2",
            "//Level   Value",
            "0         100");
        Check(SectionDataFile.TryParse(sample, out SectionDataFile parsed, out string parseError),
            $"合法分节件应当解析通过（实得错误：{parseError}）");
        Check(parsed.SectionCount == 3 && parsed.SectionIndexes.SequenceEqual([0, 1, 2]),
            "三节 0/1/2 ⇒ 节号原样可寻，不重编号（CastleDeepEvent 的节 0 就是排期，节号本身无固定语义）");
        Check(parsed.TryGetSection(0, out SectionDataFile.Section phases)
                && phases.TryGetInt("EventTime", out int eventTime) && eventTime == 15,
            "0xf ⇒ 15 —— 原生读者按 \"0x\" 前缀切 16 进制基（sub_1402D5D50 的 n10 分支），本读者同形");
        Check(parsed.TryGetSection(1, out SectionDataFile.Section sched)
                && sched.RowCount == 1 && sched.IsWildcard("Year", 0)
                && !sched.TryGetInt("Year", 0, out _),
            "列值 * ⇒ 通配旗真、取数假 —— 通配不能悄悄当 0");
        Check(sched.TryGetInt("DoW", 0, out int dow) && dow == 3 && !sched.IsWildcard("DoW", 0),
            "DoW=3 是数不是通配（原生 wDay 口径 1=周一…7=周日）");
        Check(!sched.TryGetInt("Missing", 0, out _), "缺列 ⇒ 不可解，不返回 0 冒充 0");

        // 值行抢在列名行之前 / 节外 end ⇒ 判坏件（宁可不跑，也不按列序猜一遍）。
        Check(!SectionDataFile.TryParse("0\n10 20 30\nend", out _, out string badReason),
            $"值行抢在 // 列名行之前必须判坏（实得：{badReason}）");
        Check(!SectionDataFile.TryParse("end\n0\n//A\n1\nend", out _, out _),
            "节外 end ⇒ 判坏（件被截/被改时不能默默少一节课）");

        // ---------- B. 真件：从构建产物读，钉住交付态确实带件 ----------
        string deployed = Path.Combine(AppContext.BaseDirectory, "Data", "Event", "BloodCastle.dat");
        Check(File.Exists(deployed),
            $"★ 交付态必须带件（csproj 已登记 CopyToOutputDirectory）：{deployed}");
        BloodCastleEventTable table = BloodCastleEventTable.Load(deployed, null);
        Check(table.IsLoaded && table.MalformedRows == 0,
            $"真件装载：排期 {table.Schedule.Count} 行 / 非法 {table.MalformedRows} 行");
        Check(table.WarningTime == 5 && table.NotifyTime == 1
                && table.EventTime == 15 && table.CloseTime == 4,
            "节 0 = Warning 5 / Notify 1 / Event 15 / Close 4 分钟（列名是件自己给的，不是本仓取的）");
        Check(table.Schedule.Count == BloodCastleEventTable.VendorScheduleRowCount,
            $"节 1 = {BloodCastleEventTable.VendorScheduleRowCount} 行一天场次（实得 {table.Schedule.Count}）");

        // 12 场的时:分:秒 —— 逐行取自件本体（每行 Year/Month/Day/DoW 皆为 *）。
        (int Hour, int Minute, int Second)[] vendorClock =
        [
            (1, 6, 0), (2, 0, 0), (4, 0, 0), (6, 0, 0), (8, 0, 0), (10, 0, 0),
            (13, 0, 0), (15, 3, 0), (16, 0, 0), (18, 0, 0), (20, 0, 0), (22, 0, 0),
        ];
        for (int i = 0; i < vendorClock.Length; i++)
        {
            BloodCastleEventTable.ScheduleRow row = table.Schedule[i];
            Check(row.YearAny && row.MonthAny && row.DayAny && row.DayOfWeekAny
                    && row.Hour == vendorClock[i].Hour && row.Minute == vendorClock[i].Minute
                    && row.Second == vendorClock[i].Second,
                $"排期第 {i + 1} 行必须 = 每日 *:*:* @{vendorClock[i].Hour}:{vendorClock[i].Minute}"
                    + $"（实得 {row.Hour}:{row.Minute}:{row.Second} DoWAny={row.DayOfWeekAny}）");
        }

        Check(table.Schedule[0].Days().Count == 7,
            "DoW=* ⇒ 折成全七天（BC 件里 wDay 那一维恒为通配）");

        // ★ 显式 DoW 折算（2026-11-03 缺口修复轮）：Day 通配时 TryCol 填 0，曾经被误当 wDay 读
        //   ⇒ 显式星期排期整条折成空集并被 BuildScheduleSlots 静默丢弃。锁住三格不回退。
        static BloodCastleEventTable.ScheduleRow RowWithDod(int dow) =>
            new(true, 0, true, 0, true, 0, false, dow, 12, 0, 0);
        Check(RowWithDod(1).Days().SetEquals(new[] { DayOfWeek.Monday })
                && RowWithDod(7).Days().SetEquals(new[] { DayOfWeek.Sunday })
                && RowWithDod(4).Days().SetEquals(new[] { DayOfWeek.Thursday }),
            "显式 DoW 按原生 wDay 折算：1=周一 / 4=周四 / 7=周日（不得读「几号」列）");
        Check(RowWithDod(0).Days().Count == 0 && RowWithDod(8).Days().Count == 0,
            "DoW 越界（0 / 8）⇒ 空集，交给 EventScheduleSlot.IsValid 丢槽");
        Check(RowWithDod(3).Days().Count == 1,
            "DoW 与 Day 解耦：Day 恒 0 时显式 DoW 仍折出恰好一天");

        // ---------- C. 档位奖励数值面（节 2/3/4）----------
        // ★ 这两节只证「件里有 L0..L7 的经验/金币对」，**不**裁定它们是完场发还是场内击杀发
        //   （件里只有列名，读者不在伪码快照）⇒ 不得据此宣称 G-29 的 SpecialValue 完场奖励已结案。
        Check(table.ExperienceByLevel.Count == BloodCastleEventTable.VendorRewardLevelCount
                && table.MoneyByLevel.Count == BloodCastleEventTable.VendorRewardLevelCount
                && table.NpcLifeByLevel.Count == BloodCastleEventTable.VendorRewardLevelCount,
            $"节 2/3/4 各 {BloodCastleEventTable.VendorRewardLevelCount} 级（实得 "
            + $"{table.ExperienceByLevel.Count}/{table.MoneyByLevel.Count}/{table.NpcLifeByLevel.Count}）");
        Check(table.TryExperience(0, out BloodCastleEventTable.LevelPair exp0)
                && exp0.Level == 0 && exp0.Value1 == 20000 && exp0.Value2 == 5000,
            "L0 经验对 = 20000 / 5000（件第 2 节首行）");
        Check(table.TryExperience(7, out BloodCastleEventTable.LevelPair exp7)
                && exp7.Value1 == 130000 && exp7.Value2 == 40000,
            "L7 经验对 = 130000 / 40000");
        Check(table.TryMoney(7, out BloodCastleEventTable.LevelPair money7)
                && money7.Value1 == 350000 && money7.Value2 == 160000,
            "L7 金币对 = 350000 / 160000（件第 3 节，行内混用制表符也必须切得开）");
        Check(table.TryNpcLife(0, out BloodCastleEventTable.LevelNpcLife life0)
                && life0.GateNpcLife == 65000 && life0.StatueNpcLife == 150000,
            "L0 Gate=65000 / Statue=150000（件第 4 节）");
        Check(table.TryNpcLife(7, out BloodCastleEventTable.LevelNpcLife life7)
                && life7.GateNpcLife == 345000 && life7.StatueNpcLife == 650000,
            "L7 Gate=345000 / Statue=650000");
        Check(!table.TryExperience(8, out _), "第 8 级件里没有 ⇒ false（不拿上一级兜底假装命中）");

        // ---------- D. 件 → EventScheduleSlot：排期终于有了生产者 ----------
        List<EventScheduleSlot> slots = table.BuildScheduleSlots(BloodCastleEventTable.UntieredBattleType);
        Check(slots.Count == 12 && slots.TrueForAll(s => s.DurationMinutes == 15 && s.CloseMinutes == 4 && s.IsValid),
            $"12 条合法槽、进行时长取件里的 EventTime=15min、收尾窗取 CloseTime=4min（实得 {slots.Count}）");
        Check(new EventSchedule(slots).TryNextStart(new DateTime(2026, 11, 2, 1, 0, 0),
                out DateTime first, out EventScheduleSlot firstSlot)
                && first == new DateTime(2026, 11, 2, 1, 6, 0) && firstSlot.StartHour == 1
                && firstSlot.StartMinute == 6,
            "接上求解器：01:00 之后最近的一场就是件里第一行 01:06（Minute=6 不是 0，别把件读成整点）");
        Check(new EventSchedule(slots).TryNextStart(new DateTime(2026, 11, 2, 1, 10, 0),
                out DateTime second, out _) && second == new DateTime(2026, 11, 2, 2, 0, 0),
            "01:06 那场过点 ⇒ 下一场 02:00，不取过去时刻");
        Check(new EventSchedule(slots).TryNextStart(new DateTime(2026, 11, 2, 22, 30, 0),
                out DateTime wrap, out _) && wrap == new DateTime(2026, 11, 3, 1, 6, 0),
            "过完最后一场（22:00）⇒ 回绕到次日 01:06，而不是恒 Blank");
        DateTime closeStart = new(2026, 11, 2, 1, 6, 0);
        var closeSchedule = new EventSchedule(slots);
        Check(closeSchedule.PhaseAt(closeStart.AddMinutes(18.9), closeStart, slots[0], 0) == EventPhase.Clean
                && closeSchedule.PhaseAt(closeStart.AddMinutes(19.1), closeStart, slots[0], 0) == EventPhase.Blank,
            "件里 CloseTime=4 ⇒ 15..19min 为 Clean，19min 后才 Blank（不再把 4 分钟压成 1 分钟）");
        var legacyDays = new HashSet<DayOfWeek>(Enum.GetValues<DayOfWeek>());
        var legacySlot = new EventScheduleSlot(legacyDays, 1, 6, 15, 1);
        Check(new EventSchedule([legacySlot]).PhaseAt(closeStart.AddMinutes(16.5), closeStart, legacySlot, 0)
                == EventPhase.Blank,
            "未带 CloseMinutes 的旧槽仍按 1min Clean（默认值保持旧行为）");
        Check(table.BuildScheduleSlots(0).Count == 0,
            "档号 ≤0 ⇒ 一条不建（本仓不替 BC 编一个战斗类型：件里没有这一列）");

        // 显式日期在 BC 件里没有对应维度 ⇒ 丢槽并记账，绝不「忽略日期」假装等价。
        string dated = string.Join('\n',
            "1",
            "//Year   Month   Day   DoW   Hour   Minute   Second",
            "2026     11      5     *     20     0        0",
            "end");
        BloodCastleEventTable datedTable = BloodCastleEventTable.Parse(dated, out string datedError);
        // ⚠ 2026-11-05 口径订正：`MalformedRows` 现在**只在装载期**计（每重建一次都累加会把
        //   「调度器重建 12 次」读成「件里有 12 条非法行」，是上一轮修的那个病）；
        //   显式日期这一支是**重建期丢槽** ⇒ 记 DiscardedSlots。这一行装载合法 ⇒ MalformedRows 必须 0。
        Check(datedError.Length == 0 && datedTable.Schedule.Count == 1
                && datedTable.BuildScheduleSlots(1).Count == 0 && datedTable.DiscardedSlots == 1
                && datedTable.MalformedRows == 0,
            "显式 Year/Month/Day ⇒ 本仓槽模型没有这一维 ⇒ 丢槽计 DiscardedSlots（装载期非法另计），"
            + $"不静默降级成「每周重复」（实得 discarded={datedTable.DiscardedSlots} malformed={datedTable.MalformedRows}）");

        // 同一条的**重建不变量**：连续重建两次，丢槽计数应是「这一轮 1」而不是累加成 2 ——
        // 这正是 MalformedRows 与 DiscardedSlots 分开的那条理由，钉住它防回归。
        BloodCastleEventTable twice = datedTable;
        _ = twice.BuildScheduleSlots(1);
        Check(twice.BuildScheduleSlots(1).Count == 0 && twice.DiscardedSlots == 1 && twice.MalformedRows == 0,
            $"DiscardedSlots 每次重建归零重计（实得 discarded={twice.DiscardedSlots}）");

        return checks;
    }
}
