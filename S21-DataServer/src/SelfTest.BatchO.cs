using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批O 台架（纯函数层）：BattlePass 10s 调度器的**严格激活窗口**与**事件号判决**。
///
/// 锚：原版 <c>sub_140010DB0</c>（<c>reverse-artifacts/analysis_outputs/ds_all_functions.c</c> ~12060-12230）
/// —— 开季 <c>local_a8 = 1</c>、无激活季 <c>local_a8 = 2</c>、同 ID 什么都不做；
/// 窗口判据 <c>difftime(end, now) &gt; 0 &amp;&amp; difftime(now, start) &gt; 0</c> ⇒ **两侧均不含**。
/// 与注册推送 <c>sub_140012610</c>（<c>BattlePassSchedule.Resolve</c>，事件号 0、粘性）刻意不同，
/// 本批同时钉住两套语义，防止下一轮把它们合并。DB 写与广播不在本台架覆盖范围。
/// </summary>
internal static class SelfTestBatchO
{
    private const string Xml =
        "<?xml version=\"1.0\"?><BattlePass Enabled=\"1\"><Schedule>" +
        "<Info ID=\"1\" StartDate=\"2024-01-01 00:00\" EndDate=\"2024-01-30 23:59\" />" +
        "<Info ID=\"2\" StartDate=\"2024-02-01 00:00\" EndDate=\"2024-02-28 23:59\" />" +
        "</Schedule></BattlePass>";

    public static void Run()
    {
        string path = Path.Combine(Path.GetTempPath(), "ds_selftest_battlepass_batchO.xml");
        File.WriteAllText(path, Xml);
        try
        {
            var schedule = new BattlePassSchedule(path);
            Assert(schedule.EntryCount == 2 && schedule.LoadError is null, "批O: 夹具两季装载成功");

            VerifyActiveWindowStrictness(schedule);
            VerifyTransitions(schedule);
            VerifyStickyResolveUnaffected(schedule);
        }
        finally
        {
            File.Delete(path);
        }

        VerifyOverlapTakesFirst();
        VerifyScheduleRowEncoding();
    }

    /// <summary>激活窗口两侧均不含：起止那一秒都不算激活。</summary>
    private static void VerifyActiveWindowStrictness(BattlePassSchedule schedule)
    {
        DateTime inSeason = new(2024, 1, 15, 12, 0, 0, DateTimeKind.Local);
        Assert(schedule.TryGetActive(inSeason, out BattlePassState mid) && mid.Id == 1,
            "批O: 季中 ⇒ 激活季 id=1");
        Assert(mid.StartDate != 0 && mid.EndDate > mid.StartDate, "批O: 激活季带起止 Unix 秒");

        // 起点 = 2024-01-01 00:00:59（原版 Tm.tm_sec=59）；正好落在该秒 ⇒ 非严格小于 ⇒ 不激活。
        DateTime onStart = new(2024, 1, 1, 0, 0, 59, DateTimeKind.Local);
        Assert(!schedule.TryGetActive(onStart, out _), "批O: 起点那一秒不激活（原版 start<now 严格）");
        Assert(schedule.TryGetActive(onStart.AddSeconds(1), out BattlePassState oneSecondIn) && oneSecondIn.Id == 1,
            "批O: 起点后一秒即激活");

        // 终点 = 2024-01-30 23:59:59；正好落在该秒 ⇒ now<end 不成立 ⇒ 不激活。
        DateTime onEnd = new(2024, 1, 30, 23, 59, 59, DateTimeKind.Local);
        Assert(!schedule.TryGetActive(onEnd, out _), "批O: 终点那一秒不激活（原版 now<end 严格）");

        DateTime inGap = new(2024, 1, 31, 12, 0, 0, DateTimeKind.Local);
        Assert(!schedule.TryGetActive(inGap, out _), "批O: 季间空档 ⇒ 无激活季");

        DateTime beforeAll = new(2023, 12, 31, 12, 0, 0, DateTimeKind.Local);
        Assert(!schedule.TryGetActive(beforeAll, out _), "批O: 首季之前 ⇒ 无激活季");
    }

    /// <summary>判决表：换季=1、同季=不动、无季首发=2、无季已发=不动。</summary>
    private static void VerifyTransitions(BattlePassSchedule schedule)
    {
        DateTime season1 = new(2024, 1, 15, 12, 0, 0, DateTimeKind.Local);
        BattlePassState idle = BattlePassSchedule.IdleState;

        // ① 冷启动后运行态仍是空闲哨兵 ⇒ 季中 ⇒ SeasonStart + 事件号 1。
        BattlePassEvent first = schedule.Decide(idle, false, season1, out BattlePassState emit1);
        Assert(first == BattlePassEvent.SeasonStart, "批O: 运行态 ID 与激活季不同 ⇒ SeasonStart");
        Assert(emit1.EventNumber == 1 && emit1.Id == 1, "批O: 开季帧事件号 = 1（原版 local_a8=1）");

        // ② 已落到该季 ⇒ 同 ID 什么都不做（原版不写库不广播）。
        BattlePassState running = emit1 with { EventNumber = 0 };
        Assert(schedule.Decide(running, false, season1, out BattlePassState emit2) == BattlePassEvent.None &&
               emit2.Id == running.Id,
            "批O: 同季同 ID ⇒ 不动，且 emit 原样回传当前状态");

        // ③ 季间空档且从未广播过 ⇒ 事件 2，字段取**当前状态原值**（不是空档里的某一季）。
        DateTime gap = new(2024, 1, 31, 12, 0, 0, DateTimeKind.Local);
        BattlePassEvent idleKind = schedule.Decide(running, false, gap, out BattlePassState emit3);
        Assert(idleKind == BattlePassEvent.NoActiveSeason, "批O: 无激活季且未广播 ⇒ NoActiveSeason");
        Assert(emit3.EventNumber == 2, "批O: 无激活季帧事件号 = 2（原版 local_a8=2）");
        Assert(emit3.Id == running.Id && emit3.StartDate == running.StartDate && emit3.EndDate == running.EndDate,
            "批O: 事件 2 的三字段取当前状态原值（原版取 a1+0x20/+0x48/+0x70）");

        // ④ 空闲帧只发一次（原版 a1+0x7C 置 1 后跳过）。
        Assert(schedule.Decide(running, true, gap, out _) == BattlePassEvent.None,
            "批O: 空闲帧已发过 ⇒ 不重复广播");

        // ⑤ 下一季开始 ⇒ 再次 SeasonStart（并须由调用方清空闲标志）。
        DateTime season2 = new(2024, 2, 10, 12, 0, 0, DateTimeKind.Local);
        Assert(schedule.Decide(running, true, season2, out BattlePassState emit5) == BattlePassEvent.SeasonStart,
            "批O: 换到 id=2 仍判 SeasonStart（空闲标志由调用方在开季支复位）");
        Assert(emit5.Id == 2 && emit5.EventNumber == 1, "批O: 第二季帧带 id=2 与事件号 1");

        // ⑥ 有激活季时**不看**空闲标志（原版命中激活支即 goto 末尾，跳过空闲支）。
        Assert(schedule.Decide(running, true, season1, out _) == BattlePassEvent.None,
            "批O: 激活支优先于空闲支（同 ID 时不得发事件 2）");
    }

    /// <summary>粘性 Resolve（注册推送用）不得被调度器的严格窗口改动。</summary>
    private static void VerifyStickyResolveUnaffected(BattlePassSchedule schedule)
    {
        DateTime gap = new(2024, 1, 31, 12, 0, 0, DateTimeKind.Local);
        Assert(!schedule.TryGetActive(gap, out _), "批O: 空档 —— 调度器判无激活季");
        Assert(schedule.Resolve(gap).Id == 1, "批O: 空档 —— 注册推送仍粘性回最近一季 id=1");
        Assert(schedule.Resolve(gap).EventNumber == 0, "批O: 注册场景事件号恒 0（原版 sub_140012610 的 a3=0）");

        DateTime afterLast = new(2024, 6, 1, 12, 0, 0, DateTimeKind.Local);
        Assert(!schedule.TryGetActive(afterLast, out _), "批O: 末季之后 —— 调度器判无激活季");
        Assert(schedule.Resolve(afterLast).Id == 2, "批O: 末季之后 —— 注册推送粘性回 id=2");
    }

    /// <summary>重叠条目取 XML 顺序里的第一条（原版命中即跳出向量循环）。</summary>
    private static void VerifyOverlapTakesFirst()
    {
        string path = Path.Combine(Path.GetTempPath(), "ds_selftest_battlepass_overlap_batchO.xml");
        File.WriteAllText(path,
            "<BattlePass><Schedule>" +
            "<Info ID=\"10\" StartDate=\"2024-01-01 00:00\" EndDate=\"2024-12-31 23:59\" />" +
            "<Info ID=\"11\" StartDate=\"2024-01-01 00:00\" EndDate=\"2024-12-31 23:59\" />" +
            "</Schedule></BattlePass>");
        try
        {
            var overlap = new BattlePassSchedule(path);
            Assert(overlap.TryGetActive(new DateTime(2024, 6, 1, 12, 0, 0, DateTimeKind.Local),
                                        out BattlePassState chosen) && chosen.Id == 10,
                "批O: 两条重叠季 ⇒ 取 XML 第一条");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>季行 DB 取值：ID 按 %d（32 位有符号），起止按 Unix 秒整数（原版 SQL 的 %d 实参）。</summary>
    private static void VerifyScheduleRowEncoding()
    {
        var st = new BattlePassState(7, 1_700_000_000UL, 1_700_086_459UL, 1);
        (int id, long start, long end) = BattlePassSchedule.ScheduleRow(st);
        Assert(id == 7 && start == 1_700_000_000L && end == 1_700_086_459L,
            "批O: ScheduleRow 原样给出 id/起/止");

        // 空闲哨兵 ID = 0xFFFF42E7 按 %d 传成负数 —— 原版同样把它当有符号 int 拼进 SQL。
        (int idleId, _, _) = BattlePassSchedule.ScheduleRow(BattlePassSchedule.IdleState);
        Assert(idleId == unchecked((int)0xFFFF42E7u) && idleId < 0,
            "批O: 哨兵 ID 按有符号 32 位下传（与原版 %d 同形）");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }
    }
}
