using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

/// <summary>
/// ★ 2026-11-05 缺口修复轮的承重断言（总账 §二 G-60 / G-59 / G-57 相关行）。
///
/// <para>每条断言都按「把修复回退就一定变红」来写，不写「至少一次」这类弱判据：</para>
/// <list type="number">
/// <item><b>入场限次的读-改-写必须同临界区</b> —— <c>CommitEntry</c> 此前占位拿一次锁、
/// 取次数与写回各拿一次，并发入场把次数吞掉；DS 落库帧的取号（echo）也在锁外 <c>++</c>，
/// 两帧会带同一个关联号，回程按号对账时分不清是谁。</item>
/// <item><b>装载坏行数不能被槽重建刷大</b> —— 血堡/BossBattle 的 <c>MalformedRows</c>
/// 自述是「装载期硬错误」，但槽重建也往同一个计数上加 ⇒ 调度器每重建一次就多一轮，
/// 日志里的非法数是假指标。现拆成 <c>DiscardedSlots</c>，且每次重建归零重计。</item>
/// <item><b>AI Rule 的界要判在 Index 列</b> —— 原实现判 <c>rules.Count &gt; MaxRule</c>：
/// 与同文件其余四表（全判 id 列）口径不一致、多收一行、且 Index 越界/重复照收，
/// 而 <c>TryGetRule</c> 按 Index 线性相等取行 ⇒ 收进来也永远取不到。</item>
/// </list>
/// </summary>
internal static class SelfTestGapRepair20261105
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("gap-repair-20261105: " + message);
        }

        EntryAccountingIsNotLostUnderConcurrency(Check);
        EventScheduleSlotDiscardsDoNotInflateLoadErrors(Check);
        AiRuleBoundIsOnIndexColumn(Check);
        ParserBoundaryRepairs(Check);
        GuildNamePreemptionLeavesNoDanglingUnion(Check);
        MiningFramesMatchNativeImmediates(Check);
        CloseCountCountdownFollowsNative(Check);

        return checks;
    }

    // ══════════════════════════════════════════════════════════════
    //  ⑥ 采矿族帧层（G-50）：钉「帧字节 == 原生立即数」与 byte1==长度 这条反推不变量
    // ══════════════════════════════════════════════════════════════
    private static void MiningFramesMatchNativeImmediates(Action<bool, string> Check)
    {
        // 三条帧头原值（小端展开）：19141825 / 103026369 / 2754753。
        // 本仓曾因把 19141825 误算成 `C1 4C 24 01` 而把错字节写进总账 —— 这条断言就是那次之后的锁。
        byte[] start = MiningProtocol.BuildStartReply(self: 7, target: 9, index: 605, map: 3, stage: 1,
            itemCount: 2, result: 0);
        Check(start.Length == 20 && start.Length == MiningProtocol.StartReplyLength
                && BinaryPrimitives.ReadInt32LittleEndian(start.AsSpan(0, 4)) == 19141825
                && start[1] == 20,
            $"00 回帧必须逐字节对上新立即数且 byte1==自身长度（实得 {Convert.ToHexString(start[..4])} len={start.Length}）");
        Check(start[4] == 7 && start[6] == 9 && start[8] == 0x5D && start[9] == 0x02   // 605 = 0x025D 小端 && start[10] == 3 && start[11] == 1
                && BinaryPrimitives.ReadInt32LittleEndian(start.AsSpan(12, 4)) == 2
                && BinaryPrimitives.ReadInt32LittleEndian(start.AsSpan(16, 4)) == 0,
            "00 回帧字段位序 = self@4 target@6 Index@8 map@10 stage@11 itemCount@12 result@16");

        byte[] ack = MiningProtocol.BuildResultReply(7, 9, 605, 3, 1, code: 3);
        Check(ack.Length == 14 && ack[1] == 14
                && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(0, 4)) == 103026369
                && ack[12] == 3,
            $"01 回帧 14B、头 103026369、result 在 [12]（实得 {Convert.ToHexString(ack[..4])} len={ack.Length}）");

        byte[] wear = MiningProtocol.BuildDurabilityNotify(41f);
        Check(wear.Length == 8 && wear[1] == 8
                && BinaryPrimitives.ReadInt32LittleEndian(wear.AsSpan(0, 4)) == 2754753
                && wear[4] == 41,
            "进度帧 8B 与磨损族同头（0x2A），[4] = (int)剩余耐久");

        // 白名单：十档产物号 + 越界与档外都要拒（StageProductItemIndex 的 default 是 -1）。
        Check(MiningProtocol.StageProductItemIndex.Length == 10
                && MiningProtocol.IsLegalProduct(6159) && MiningProtocol.IsLegalProduct(7212)
                && !MiningProtocol.IsLegalProduct(7191) && !MiningProtocol.IsLegalProduct(-1),
            "产物白名单必须是 sub_1403A1A40 那十档；6159 在第 8 档，漏抄就少一档");

        // 界面字：低 2 位与 0xFFC0 形态两条都要判，写成「非零即采矿态」就是读宽。
        Check(MiningProtocol.IsMiningInterfaceBusy(0x4C1) && !MiningProtocol.IsMiningInterfaceBusy(0x1C1)
                && !MiningProtocol.IsMiningInterfaceBusy(0x4C0),
            "采矿态 = (w&3)!=0 且 (w&0xFFC0)==0x4C0；0x4C0 低两位为 0 ⇒ 不算占用");

        // 空格域随扩展等级 = 8×RowsForLevel = 64/96/128/160/192（原生 n160 那一串）。
        var grid = new InventoryGrid();
        Check(grid.CountFreeCells(0) == 64 && grid.CountFreeCells(1) == 96 && grid.CountFreeCells(2) == 128
                && grid.CountFreeCells(3) == 160 && grid.CountFreeCells(4) == 192,
            $"空格域必须按等级取 64/96/128/160/192（实得 {grid.CountFreeCells(0)}/{grid.CountFreeCells(1)}"
            + $"/{grid.CountFreeCells(2)}/{grid.CountFreeCells(3)}/{grid.CountFreeCells(4)}）"
            + " ⇒ 原生是数 obj+1184 那条 0xFF 数组，长度由 ExtInventory(+2000) 选");
        Check(grid.CountFreeCells(4) > MiningProtocol.RequiredFreeCells
                && MiningProtocol.RequiredFreeCells == 40,
            "满格新背包应过 40 空格门（门值本身抄自原生 `if (n40 < 40) → 结果码 11`）");

        // 给物末参（DropType）：`sub_1403BD2B0` 三处 sub_14034CF90 的末参全是 **8**，
        // 而怪物普通掉落是 30、ItemCoint 换码是 0 ⇒ 这一字节按调用者取，抄错就造出「来源不明」的物。
        Check(MiningProtocol.ProductDropType == 8
                && MiningProtocol.ProductDropType != ItemSerialProtocol.DropTypeMonsterOrdinary,
            $"采矿给物末参应为 8（实得 {MiningProtocol.ProductDropType}）；30 是怪物掉落那一支");

        // MemScript 收尾的**大小写**：原生装载器把 `aEnd_87` = "end" 的四字节 `65 6e 64 00` 与词缓冲
        // **逐字节 Ordinal** 比（`sub_1403BD0D0`：`v6 = aEnd_87[n4++]; if (v6 != *(BYTE*)(v4+n4+283)) break;`
        // 只有 `n4 == 4` 才收尾）⇒ `END` 在原生是一条**数据**。放宽成大小写不敏感会把「大写 END 之后的整表」
        // 静默丢掉（与 JS/DS 轮 AllowableIpList 的 A-11 同族）。
        const string upper = "605 1 2 4750 7181 1 * * *\nEND\n606 1 2 4750 7181 1 * * *\n";
        MiningTable upperTable = MiningTable.Parse(upper);
        Check(upperTable.Rows.Count == 2
                && upperTable.Rows[1].Index == 0 && upperTable.Rows[1].Stage == 606,
            $"大写 END 不闭表，且 atof 无数字前缀 ⇒ 0（应 2 行、第二行 Index=0/Stage=606；"
            + $"实得 {upperTable.Rows.Count} 行 / "
            + $"{(upperTable.Rows.Count > 1 ? upperTable.Rows[1].Index.ToString() : "无")}）"
            + "；读到 1 行 ⇒ 收尾被放宽成 OrdinalIgnoreCase，原生此时把 END 当数据继续吃");

        Check(MiningTable.Parse("605 1 2 4750 7181 1 * * *\nend\n606 1 2 4750 7181 1 * * *\n").Rows.Count == 1,
            "小写 end 必须闭表（部署件原文正是 `\r\nend` 收尾、无最后换行）");

        // atof 的**前缀**语义（同族第二条针）：旧写法 `double.Parse` 对 `12abc` 直接抛 FormatException，
        // 而 `Load` 不收这一型 ⇒ 一个坏 token 就能把开局装载打成崩溃；原生读成 12.0。
        MiningTable prefix = MiningTable.Parse("605 1 12abc 4750e2 7181 1 * * *");
        Check(prefix.Rows.Count == 1 && prefix.Rows[0].Value == 12 && prefix.Rows[0].ItemRate == 475000,
            $"atof 前缀解析：`12abc`⇒12、`4750e2`⇒475000（实得 Value={(prefix.Rows.Count > 0 ? prefix.Rows[0].Value.ToString() : "无")}"
            + $" ItemRate={(prefix.Rows.Count > 0 ? prefix.Rows[0].ItemRate.ToString() : "无")}）");
    }

    // ══════════════════════════════════════════════════════════════
    //  ⑤ 公会投影：同名被别号挤掉时，不能留下「有联盟但对端不存在」的悬空引用（G-57①）
    // ══════════════════════════════════════════════════════════════
    private static void GuildNamePreemptionLeavesNoDanglingUnion(Action<bool, string> Check)
    {
        var projection = new GuildProjection();
        projection.UpsertGuild(new GuildEntry { Number = 10, Name = "Alpha", MasterName = "m10" });
        projection.UpsertGuild(new GuildEntry
        {
            Number = 20,
            Name = "Beta",
            MasterName = "m20",
            Union = 10,
            UnionName = "Alpha",
            UnionMemberNumbers = new System.Collections.Generic.HashSet<int> { 10, 20 },
            UnionMembersComplete = true,
        });

        int preemptBefore = GuildProjectionCounters.NamePreemptedCount;
        int clearedBefore = GuildProjectionCounters.UnionRefsClearedCount;

        // 「Alpha」这个名字被 30 号挤占 ⇒ 10 号对象整体退场。
        projection.UpsertGuild(new GuildEntry { Number = 30, Name = "Alpha", MasterName = "m30" });

        Check(!projection.TryGetGuildByNumber(10, out _), "被挤掉的 10 号不应再查得到");
        Check(projection.TryGetGuildByName("Alpha", out GuildEntry? fresh) && fresh!.Number == 30,
            "名字应归新的 30 号（DS 快照按名给号，这里是唯一可站住的口径）");

        // 关键：20 号的后指必须一起清掉，否则它「有联盟」却指向一个查不到的号。
        Check(projection.TryGetGuildByNumber(20, out GuildEntry? beta), "20 号本身不该被牵连");
        Check(beta!.Union == 0 && beta.UnionName.Length == 0,
            $"20 号对 10 号的联盟后指必须清零（实得 Union={beta.Union} 名={beta.UnionName}）"
            + " ⇒ 旧写法只摘两张索引，留下「有联盟但对端不存在」的悬空引用");
        Check(!beta.UnionMemberNumbers.Contains(10),
            "成员号集合里那个已退场的 10 号也要摘掉（只剩自己 ⇒ 联盟不成立）");
        Check(GuildProjectionCounters.NamePreemptedCount == preemptBefore + 1
                && GuildProjectionCounters.UnionRefsClearedCount >= clearedBefore + 1,
            $"这一支必须可见（preempt +1、清引用 ≥+1；实得 "
            + GuildProjectionCounters.NamePreemptedCount + " / "
            + GuildProjectionCounters.UnionRefsClearedCount + "）"
            + " ⇒ 默认 Enabled=false 时不触发，静默修好等于没记账，接真 SQL 前查不到");
    }

    // ══════════════════════════════════════════════════════════════
    //  ④ 边界解析三处（总账 G-59 ③④⑤ 里本轮可修的那几支）
    // ══════════════════════════════════════════════════════════════
    private static void ParserBoundaryRepairs(Action<bool, string> Check)
    {
        // (a0) 正常两节形状必须照过 —— 下面两条负判据不能是靠把解析器改严来「一起红」。
        Check(SectionDataFile.TryParse("1\n//a b\n1 x\nend\n2\n//a b\n2 y\nend\n", out _, out string goodError),
            "两节正常形状要能过（实得 error=" + goodError + "）");

        // (a1) 重复节号必须报「重复」，不能再借用「值行出现在节外」那条出口。
        Check(!SectionDataFile.TryParse("1\n//a b\n1 x\nend\n1\n//a b\n1 y\nend\n", out _, out string dupError)
                && dupError.Contains("重复", StringComparison.Ordinal),
            $"重复节号要报成重复（实得 error={dupError}）"
            + " ⇒ 旧写法把它落到「值行出现在节外」，把一个形状问题说成另一个");

        // (b) 忘写 end 的下一个节号，不能当成本节的值行收下。
        Check(!SectionDataFile.TryParse("1\n//a b\n1 x\n2\n//a b\n2 y\nend\n", out _, out string noEndError)
                && noEndError.Contains("end", StringComparison.Ordinal),
            $"节内裸数字要报成「上一节缺 end」（实得 error={noEndError}）"
            + " ⇒ 旧写法让它走值行通道：列数不合时报错报错因，列数恰好对上时更糟 —— 节号被当数据收，"
            + "下一节的行全记到上一节名下");

        // (c) 单引号属性是合法 XML，不能在建串这一步被整条丢掉。
        string collapsed = ElementalUpdradeTable.CollapseDuplicateAttributes(
            "<Root Level='0' Name=\"pick\" Level=\"7\" />");
        Check(collapsed.Contains("Level='0'", StringComparison.Ordinal)
                && !collapsed.Contains("Level=\"7\"", StringComparison.Ordinal),
            $"单引号属性必须留下、其后的同名双引号属性才是被丢弃的重复项（实得 {collapsed}）"
            + " ⇒ 旧正则只认双引号 ⇒ 单引号那列连名字都不进重建串，后面读到 null 走默认值");

        // (d) 坏 Index 不能当「0 号物品」收；缺列与读不出数要分账。
        ItemStackTable stack = ItemStackTable.Parse("""
            <ItemStack>
              <Item Index="abc" Level="3" />
              <Item Index="5" Level="not-a-number" />
              <Item Index="6" />
            </ItemStack>
            """);
        Check(stack.Count == 2,
            $"Index 读不出数的那行必须跳掉（实得 {stack.Count} 条）"
            + " ⇒ 旧写法把它按 0 号收进表，TryAdd 还会让这条假 0 号占住真正的 0 号位");
        Check(stack.MalformedAttributes == 2,
            "坏 Index 与坏 Level 各计一条，缺列的 Index=6 那行不计数（实得 "
            + stack.MalformedAttributes + "）⇒ 缺列是正常形状，不能和坏值混成一笔账");
        Check(stack.TryGet(5, out ItemStackTable.Row row5) && row5.Level == -1,
            "坏 Level 仍按原口径落默认值 -1（行本身要留下）");
    }

    // ══════════════════════════════════════════════════════════════
    //  ① 入场记账：64 条并发必须各占一个次数、各取一个号
    // ══════════════════════════════════════════════════════════════
    private static void EntryAccountingIsNotLostUnderConcurrency(Action<bool, string> Check)
    {
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-gap-repair-entry"));
        var days = new HashSet<DayOfWeek>(Enum.GetValues<DayOfWeek>());
        var activity = new EventActivityController(log, new EventStateStore(),
            new EventSchedule([new EventScheduleSlot(days, 20, 0, 60, 1)]),
            entryEventType: 0, dailyEntryLimit: 0, maxUsers: 0, standLeadMinutes: 10);

        const int Entrants = 64;
        activity.ApplyEntryCounts(7001, [0, 0, 0, 0, 0, 0, 0, 0]);

        byte[][] frames = new byte[Entrants][];
        Parallel.For(0, Entrants, i => frames[i] = activity.CommitEntry(7001, "Hero"));

        // 限次：读到同一个 used 就都写 used+1 ⇒ 实得小于 64。回退修复时这条最先红。
        Check(activity.PeekEntryCount(7001) == Entrants,
            $"64 条并发入场必须记满 64 次（实得 {activity.PeekEntryCount(7001) ?? -1}）"
            + " ⇒ 取次数与写回不同临界区就会吞计数");

        // 取号：echo 在锁外 ++ 时两个线程能拿到同一个值 ⇒ DS 回程按号对账撞号。
        var echoes = new ConcurrentBag<int>();
        foreach (byte[] frame in frames)
        {
            echoes.Add(BinaryPrimitives.ReadInt32LittleEndian(
                frame.AsSpan(EventEntryLimitProtocol.EchoOffset, 4)));
        }
        Check(echoes.Distinct().Count() == Entrants,
            $"64 帧的 echo 必须两两不同（实得 {echoes.Distinct().Count()} 个唯一值）"
            + " ⇒ 锁外 ++ 会让两帧带同一个关联号");

        // 次数序列本身也得是 1..64 无重复无空洞：只验「总数对」不够，写回错位也算红。
        var counts = frames.Select(f => f[EventEntryLimitProtocol.CountOffset]).ToArray();
        Check(counts.Distinct().Count() == Entrants && counts.Min() == 1 && counts.Max() == Entrants,
            "逐帧 Count 列必须正好覆盖 1..64（缺号或重号都说明读-改-写没串起来）");
    }

    // ══════════════════════════════════════════════════════════════
    //  ② 装载坏行数 vs 槽重建丢弃数（BossBattle 与 BloodCastle 同一改法）
    // ══════════════════════════════════════════════════════════════
    private static void EventScheduleSlotDiscardsDoNotInflateLoadErrors(Action<bool, string> Check)
    {
        string xml = """
            <BossBattleEvent WarningTime="5" NotifyTime="2" EventTime="30" CloseTime="2">
              <Schedule>
                <Info Hour="20" Minute="0" />
                <Info Year="2026" Month="11" Day="5" Hour="9" Minute="30" />
                <Info Minute="30" />
              </Schedule>
            </BossBattleEvent>
            """;
        BossBattleEventTable table = BossBattleEventTable.Parse(xml, out string error);
        Check(error.Length == 0, "夹具必须干净装载：" + error);

        // 装载期硬错误只有「缺 Hour 那一条」；带显式日期的那条是装载合法行，只是槽模型装不下。
        Check(table.Schedule.Count == 2 && table.MalformedRows == 1,
            $"装载后应为 2 条排期 + 1 条非法行（实得 排期={table.Schedule.Count} 非法={table.MalformedRows}）");

        List<EventScheduleSlot> first = table.BuildScheduleSlots(battleType: 1);
        Check(first.Count == 1 && table.DiscardedSlots == 1 && table.MalformedRows == 1,
            "第一次重建：1 槽 + 1 丢弃，非法行数不许被槽丢弃污染"
            + $"（实得 槽={first.Count} 丢弃={table.DiscardedSlots} 非法={table.MalformedRows}）");

        List<EventScheduleSlot> second = table.BuildScheduleSlots(battleType: 1);
        Check(second.Count == 1 && table.DiscardedSlots == 1,
            "第二次重建的丢弃数必须还是 1，不能和上一轮累加（实得 " + table.DiscardedSlots
            + "）⇒ 共一个计数器时每重建一次就多刷一轮");
        Check(table.MalformedRows == 1, "重建槽不改装载期非法行数（实得 " + table.MalformedRows + "）");
    }

    // ══════════════════════════════════════════════════════════════
    //  ③ AI Rule 的界判在 Index 列：越界 / 负数 / 重复都要拒
    // ══════════════════════════════════════════════════════════════
    private static void AiRuleBoundIsOnIndexColumn(Action<bool, string> Check)
    {
        string temp = Path.Combine(Path.GetTempPath(), "gs-ai-rule-bound-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string Write(string name, string body)
            {
                string path = Path.Combine(temp, name);
                File.WriteAllText(path, body);
                return path;
            }

            string automata = Write("MonsterAIAutomata.txt", "0\nend\n");
            string element = Write("MonsterAIElement.txt", "0\nend\n");
            string group = Write("MonsterAIGroup.txt", "0\nend\n");
            string unit = Write("MonsterAIUnit.txt", "0\nend\n");
            string rule = Write("MonsterAIRule.txt", """
                0
                199 3 "UpperBound" 0 0 10 10 -1 -1 -1 -1 -1
                200 3 "OnePastBound" 0 0 10 10 -1 -1 -1 -1 -1
                -1 3 "Negative" 0 0 10 10 -1 -1 -1 -1 -1
                199 4 "DuplicateIndex" 0 0 10 10 -1 -1 -1 -1 -1
                end
                """);

            MonsterAiTables ai = MonsterAiTables.Load(automata, element, group, rule, unit);

            // 界是闭区间 0..MaxRule(199)：199 收，200 与 -1 拒；同 Index 的第二条拒。
            Check(ai.RuleReport.Rows == 4 && ai.RuleReport.Loaded == 1
                    && ai.RuleReport.OutOfRange == 2 && ai.RuleReport.Duplicates == 1,
                $"Index 列判界 ⇒ 4 行里只该收 1 条（实得 行={ai.RuleReport.Rows} 收={ai.RuleReport.Loaded}"
                + $" 越界={ai.RuleReport.OutOfRange} 重复={ai.RuleReport.Duplicates}）"
                + "；按已收行数判界的旧写法会把 4 条全收下");
            Check(ai.TryGetRule(MonsterAiTables.MaxRule, out MonsterAiRuleRow upper)
                    && upper.Monster == 3 && upper.Name == "UpperBound",
                "MaxRule 那一档必须真取得到（闭区间上界）");
            Check(!ai.TryGetRule(MonsterAiTables.MaxRule + 1, out _) && !ai.TryGetRule(-1, out _),
                "越界 Index 不应在表里（旧写法照收，TryGetRule 线性扫不到只是白占行）");
            Check(ai.TryGetRule(199, out MonsterAiRuleRow kept) && kept.Index == 199,
                "重复 Index 取先入的那条，第二条目不得覆盖");
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    // ══════════════════════════════════════════════════════════════
    //  ⑦ G-61：obj+30 CloseCount 的 6 秒关链倒计时（gObjSecondProc 逐拍递减）
    //     承重目标：删掉 GameObjectCloseFlow.TryBegin/Tick 的生产接线，这一组必红。
    // ══════════════════════════════════════════════════════════════
    private static void CloseCountCountdownFollowsNative(Action<bool, string> Check)
    {
        var go = new GameObject(23001, null);
        Check(GameObjectCloseFlow.CountOf(go) == 0,
            "影子默认 0 = 未关闭（托管侧不写原生 0xFF：Char 格按无符号字节读会把未关闭误判成关闭中）");

        Check(GameObjectCloseFlow.TryBegin(go, closeType: 2)
                && GameObjectCloseFlow.CountOf(go) == 6
                && GameObjectCloseFlow.TypeOf(go) == 2,
            "触发关链一次写 6 + CloseType（原生 sub_1403F3830）");
        Check(!GameObjectCloseFlow.TryBegin(go, closeType: 0) && GameObjectCloseFlow.CountOf(go) == 6,
            "倒计时中再次触发必须被防重入门挡住，且不得重置计时（原生 if (CloseCount > 0) return）");

        int dispatches = 0;
        var remaining = new List<sbyte>();
        for (int second = 0; second < 8; second++)
        {
            if (GameObjectCloseFlow.Tick(go, out byte type, out sbyte left))
            {
                dispatches++;
                Check(type == 2, "归 1 那一拍要把 +31 CloseType 原样交给宿主分派");
            }
            remaining.Add(left);
        }

        Check(dispatches == 1, "6 秒里只在归 1 那一拍触发一次离场分派（实得 " + dispatches + "）");
        sbyte[] expected = [5, 4, 3, 2, 1, 0];
        bool shape = remaining.Count == 8;
        for (int i = 0; i < expected.Length; i++) { shape &= remaining[i] == expected[i]; }
        Check(shape, "每秒 -1：6→5→4→3→2→1→0（实得 " + string.Join(",", remaining) + "）");
        Check(GameObjectCloseFlow.CountOf(go) == 0 && remaining[6] == 0 && remaining[7] == 0,
            "减到 0 后不再进入（原生 >0 门），后续拍不得变负或重新计时");
        Check(go.TryGet("CloseCount", out object? boxed) && boxed is string,
            "Char 格的 Lua 侧仍呈现单字符字符串（本类只写影子字节，不改属性形态）");
    }
}
