using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ G-29 BossBattle 入场腿（CG <c>0x8B</c>/08，实现体 <c>sub_1401B4240</c>）自测。
///
/// <para><b>钉三件事</b>：</para>
/// <list type="number">
/// <item><b>判据形状</b> —— <c>sub_1404B3950</c> 七档里只有 <c>0x1C0</c> 那档额外要
/// <c>(v&amp;3)==1</c>，其余六档只看掩码；把七档并成「非零即拦」就是把判据读宽。</item>
/// <item><b>帧字节</b> —— 期望值同时由两条路给出：手抄的 <c>C1 08 32 FD FF FF FF FF</c>，
/// 以及伪码字面量 <c>-47052607</c> 的小端展开。两条必须撞上，否则要么抄错要么解错。</item>
/// <item><b>外层总开关</b> —— 同一个 Event.dat 槽 15945、同一个「非零即开」形状；
/// 与 <c>DoubleGoerEvent</c> 的 <c>== 1</c> 形状做跨族对照（值 2 一族开、另一族关），
/// 这条既有论点在本腿再钉一次。</item>
/// </list>
/// </summary>
internal static class SelfTestBossBattle
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("boss-battle: " + message);
            }
        }

        // ══════════════════════════════════════════════════════════════
        //  ① sub_1404B3950 的七档形状（obj+1164 u32）
        // ══════════════════════════════════════════════════════════════
        // 六档「只看掩码」：低两位取 0 和取 3 都必须拦 —— 写反成「都要 use 位」就是漏放，
        // 写反成「掩码命中即可」漏掉 0x1C0 的例外就是多拦。
        uint[] maskOnly = [0x40, 0xC0, 0x180, 0x340, 0x440, 0x200];
        foreach (uint masked in maskOnly)
        {
            Check(BossBattleProtocol.IsInterfaceBusy(masked),
                $"掩码 0x{masked:X} 只看掩码就该拦（低两位 = 0 也拦），实得放行");
            Check(BossBattleProtocol.IsInterfaceBusy(masked | 3),
                $"掩码 0x{masked:X} 低两位 = 3 时同样该拦，实得放行");
        }

        Check(BossBattleProtocol.IsInterfaceBusy(0x1C0 | 1),
            "0x1C0 那一档原生写的是 (v&3)==1 && 掩码==0x1C0 ⇒ use=1 才拦");
        foreach (uint use in new uint[] { 0, 2, 3 })
        {
            Check(!BossBattleProtocol.IsInterfaceBusy(0x1C0 | use),
                $"0x1C0 且 use={use}（不是 1）⇒ 原生放行，本仓不得跟着掩码一起拦");
        }

        uint[] notBusy = [0x0000, 0x0080, 0x0100, 0x0140, 0x02C0, 0x0400];
        foreach (uint state in notBusy)
        {
            Check(!BossBattleProtocol.IsInterfaceBusy(state),
                $"0x{state:X4} 的掩码不在七档里 ⇒ 放行（写成「非零即拦」就会多拦）");
        }

        // 掩码 0xFFC0 只吃 bit6..15 ⇒ bit16 以上不参与判据（写成 0xFFFFC0 就会把高位也算进去）。
        Check(BossBattleProtocol.IsInterfaceBusy(0x0001_0040),
            "bit16 不参与 0xFFC0 掩码 ⇒ 仍按 0x40 档拦（若掩码被写成 0xFFFFC0 就会多拦/漏放）");
        Check(!BossBattleProtocol.IsInterfaceBusy(0x0001_0000),
            "bit16 自己不构成七档里的任何掩码 ⇒ 放行");
        Check(!BossBattleProtocol.IsInterfaceBusy(0xFFFF_FFC0),
            "全 1 的掩码是 0xFFC0，不在七档里 ⇒ 放行（低两位 = 0 且掩码不是 0x1C0）");

        // ══════════════════════════════════════════════════════════════
        //  ② 结果帧：手抄金标 vs 伪码字面量的 LE 展开
        // ══════════════════════════════════════════════════════════════
        var fromLiteral = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(fromLiteral, BossBattleProtocol.ResultFrameLiteral);
        byte[] handWritten = [0xC1, 0x08, 0x32, 0xFD, 0xFF, 0xFF, 0xFF, 0xFF];
        Check(fromLiteral.AsSpan(0, 4).SequenceEqual(handWritten.AsSpan(0, 4)),
            $"伪码字面量 -47052607 的 LE 前 4 字节 = {Convert.ToHexString(fromLiteral.AsSpan(0, 4))}，" +
            $"与手抄的 C1 08 32 FD 不等 ⇒ 有一条是错的（金标不互校等于没钉）");
        Check(fromLiteral.AsSpan(4).SequenceEqual(handWritten.AsSpan(4)),
            "字面量的高 4 字节就是 FF FF FF FF ⇒ code −1 是「不写 HIDWORD」那一支的真值，不是猜的");

        byte[] rejectMinus1 = BossBattleProtocol.BuildEntryResult(-1);
        Check(rejectMinus1.SequenceEqual(handWritten),
            $"BuildEntryResult(-1) 应为 {Convert.ToHexString(handWritten)}，实得 {Convert.ToHexString(rejectMinus1)}");

        // 其余七档 code 的字节形（每档都是伪码里真实写下的值）：补码直写，不化成正数。
        byte[] codeMinus9 = BossBattleProtocol.BuildEntryResult(-9);
        Check(codeMinus9[4] == 0xF7 && codeMinus9[5] == 0xFF && codeMinus9[6] == 0xFF && codeMinus9[7] == 0xFF,
            $"code −9 应为 F7 FF FF FF（补码直写），实得 {Convert.ToHexString(codeMinus9.AsSpan(4))}");
        byte[] codeEleven = BossBattleProtocol.BuildEntryResult(11);
        Check(codeEleven[4] == 0x0B && codeEleven[5] == 0 && codeEleven[6] == 0 && codeEleven[7] == 0,
            $"code 11 应为 0B 00 00 00，实得 {Convert.ToHexString(codeEleven.AsSpan(4))}");
        byte[] codeTwo = BossBattleProtocol.BuildEntryResult(2);
        Check(codeTwo[4] == 0x02 && codeTwo[5] == 0, "code 2（L83 活动实例门）低字节 02、次字节 00");
        byte[] codeZero = BossBattleProtocol.BuildEntryResult(0);
        Check(codeZero[4] == 0 && codeZero[5] == 0 && codeZero[6] == 0 && codeZero[7] == 0,
            "code 0（成功支）八字节全零载荷 = C1 08 32 FD 00 00 00 00");
        foreach (int code in new[] { -1, -9, -6, -5, -4, -2, 0, 2, 11 })
        {
            byte[] frame = BossBattleProtocol.BuildEntryResult(code);
            Check(frame.Length == BossBattleProtocol.EntryResultLength
                    && frame[1] == BossBattleProtocol.EntryResultLength
                    && frame[0] == 0xC1 && frame[2] == BossBattleProtocol.GcHead
                    && frame[3] == BossBattleProtocol.GcSub,
                $"code {code} 的帧必须是 C1 ⟨尺寸 8⟩ 32 FD，实得 {Convert.ToHexString(frame)}");
        }

        // ★ 反证上一轮那条误记：结果帧的头/子码**不是**请求的 0x8B/0x08，也不是「回显请求头」。
        Check(BossBattleProtocol.GcHead != BossBattleProtocol.CgBossBattle
                && BossBattleProtocol.GcSub != BossBattleProtocol.SubEntryRequest,
            "GC 头/子码（0x32/0xFD）与 CG 请求码（0x8B/0x08）互不相等 ⇒ 「把请求帧头原样回显」那句是误读");

        // 成功支的补发帧同样由字面量给出：LODWORD = 35784385 ⇒ C1 06 22 02，再 WORD2 = 8 ⇒ 08 00。
        var successHead = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(successHead, 35784385);
        byte[] successHandWritten = [0xC1, 0x06, 0x22, 0x02];
        Check(successHead.AsSpan().SequenceEqual(successHandWritten),
            $"35784385 的 LE 展开应为 C1 06 22 02，实得 {Convert.ToHexString(successHead)}"
            + "（⇒ 尺寸字节是 0x06、与实发的 6 字节相等；旧台账记的 0x0E 是误读）");

        // ══════════════════════════════════════════════════════════════
        //  ③ 券扫描的行数分档（L42-52 的 if 链）
        // ══════════════════════════════════════════════════════════════
        (int extInventory, int rows)[] rowTable = [(0, 76), (1, 108), (2, 140), (3, 172), (4, 204), (9, 204), (-1, 204)];
        foreach ((int ext, int rows) in rowTable)
        {
            Check(BossBattleProtocol.TicketRowCount(ext) == rows,
                $"ExtInventory={ext} ⇒ 原生扫 {rows} 行，实得 {BossBattleProtocol.TicketRowCount(ext)}");
        }

        // ══════════════════════════════════════════════════════════════
        //  ④ 券扫描（L63-L77）：312B/行 · 行内 +6 的 u16 · 窗口由 ExtInventory 分档
        // ══════════════════════════════════════════════════════════════
        Check(ItemSlot.Size == BossBattleProtocol.InventoryRowBytes,
            $"本仓物品槽 {ItemSlot.Size}B 必须等于原生的行步长 {BossBattleProtocol.InventoryRowBytes}B "
            + "—— 这一条不成立，整个券扫描的「同构」就是类比而不是直译");
        Check(ItemSlot.CreateCleared().ItemIndex == ItemSlot.ItemIndexEmpty
                && ItemSlot.ItemIndexEmpty == 0xFFFF,
            "清空槽的行内 +6 必须是 0xFFFF（一手：清空例程 sub_140378DE0 写 +6 的 8 字节 = 0xFFFF）");

        ItemSlot[] BuildInventory(int length)
        {
            var slots = new ItemSlot[length];
            for (int i = 0; i < length; i++)
            {
                slots[i] = ItemSlot.CreateCleared();
            }

            return slots;
        }

        Check(!BossBattleProtocol.HasEntryTicket(null, 76),
            "物品链为 null ⇒ 扫不到（原生扫空链同形；不是「可能有券」的猜测）");
        Check(!BossBattleProtocol.HasEntryTicket(BuildInventory(239), 76),
            "239 行全空 ⇒ 扫不到");
        Check(!BossBattleProtocol.HasEntryTicket(BuildInventory(239), 0),
            "窗口 0 行 ⇒ 扫不到（行数分档表里没有 0，但函数不该因此越界）");

        ItemSlot[] ticket = BuildInventory(239);
        ticket[75].ItemIndex = (ushort)BossBattleProtocol.EntryTicketItemIndex;
        Check(BossBattleProtocol.HasEntryTicket(ticket, 76),
            "券在第 75 行、窗口 76 行 ⇒ 该扫到（0..75 都在窗口内）");
        Check(!BossBattleProtocol.HasEntryTicket(ticket, 75),
            "同一张券、窗口 75 行 ⇒ 摸不到第 75 行 ⇒ 不许扫到（边界差一就是错）");

        ticket[75].ItemIndex = ItemSlot.ItemIndexEmpty;
        ticket[76].ItemIndex = (ushort)BossBattleProtocol.EntryTicketItemIndex;
        Check(!BossBattleProtocol.HasEntryTicket(ticket, 76),
            "券在第 76 行、窗口 76 行 ⇒ 窗口外 ⇒ 不许扫到");
        Check(BossBattleProtocol.HasEntryTicket(ticket, 77),
            "窗口 77 行 ⇒ 第 76 行进入窗口 ⇒ 该扫到（边界另一侧）");

        ticket[76].ItemIndex = (ushort)(BossBattleProtocol.EntryTicketItemIndex + 1);
        Check(!BossBattleProtocol.HasEntryTicket(ticket, 239),
            "10350 ≠ 10349 ⇒ 不许扫到（判据是等号，不是 ≥、也不是「同主码段」）");

        Check(!BossBattleProtocol.HasEntryTicket(BuildInventory(10), 1000),
            "窗口大于链长 ⇒ 只扫现有行、不抛（Math.Min 夹住，原生那条链也不会比 n140 短）");

        // ══════════════════════════════════════════════════════════════
        //  ⑤ 外层总开关：槽 15945、形状「非零即开」，并与 == 1 形状跨族对照
        // ══════════════════════════════════════════════════════════════
        Check(EventEnableGate.TryRule(EventEnableFamily.BossBattle, out EventEnableRule bossRule)
                && bossRule.Slot == 15945 && bossRule.Key == "BossBattleEventSwitch"
                && !bossRule.ExactOne && !bossRule.NeedsUnmodeledTerm,
            $"BossBattle 规则应为 键=BossBattleEventSwitch 槽=15945 形状=非零 无未建模项，实得 {bossRule}");

        foreach (int onValue in new[] { 1, 2 })
        {
            EventEnableResult opened = EventEnableGate.Evaluate(EventEnableFamily.BossBattle,
                EventInfoTable.Parse($"[GameServerInfo]\r\nBossBattleEventSwitch = {onValue}\r\n"));
            Check(opened.Verdict == EventEnableVerdict.Enabled && opened.RawValue == onValue,
                $"sub_1401B4240 L28 是 if (dword_1444D4E14)（非零即真）⇒ 值 {onValue} 该放行入场，实得 {opened.Verdict}");
        }

        EventEnableResult shut = EventEnableGate.Evaluate(EventEnableFamily.BossBattle,
            EventInfoTable.Parse("[GameServerInfo]\r\nBossBattleEventSwitch = 0\r\n"));
        Check(shut.Verdict == EventEnableVerdict.Disabled,
            $"值 0 ⇒ 原生整个不做事（入场请求连一帧都不发），实得 {shut.Verdict}");

        EventEnableResult absent = EventEnableGate.Evaluate(EventEnableFamily.BossBattle, EventInfoTable.Parse("[GameServerInfo]\r\n"));
        Check(absent.Verdict == EventEnableVerdict.Disabled && absent.RawValue == 0,
            "键缺席 ⇒ Get 返 0 ⇒ 关（缺键不等于开，也不报错：装载器给的就是默认 0）");

        Check(EventEnableGate.Evaluate(EventEnableFamily.DoubleGoer,
                EventInfoTable.Parse("[GameServerInfo]\r\nDoubleGoerEvent = 2\r\n")).Verdict
            == EventEnableVerdict.Disabled,
            "跨族对照：值 2 在 BossBattle（非零）算开、在 DoubleGoer（== 1）算关 ⇒ 两种形状没被并成一个");

        // ══════════════════════════════════════════════════════════════
        //  ⑤ 计数器：跑一次再复位，确保 ResetCounters 覆盖全部观测位
        // ══════════════════════════════════════════════════════════════
        BossBattleProtocol.EntryFramesParsed = 3;
        BossBattleProtocol.SwitchOffSilences = 1;
        BossBattleProtocol.PrefixRejected = 2;
        BossBattleProtocol.InterfaceBusyReplies = 4;
        BossBattleProtocol.NoTicketReplies = 7;
        BossBattleProtocol.NoInstanceReplies = 9;
        BossBattleProtocol.TicketScans = 8;
        BossBattleProtocol.StalledOnModel = 5;
        BossBattleProtocol.ParseFailures = 6;
        BossBattleProtocol.ResetCounters();
        Check(BossBattleProtocol.EntryFramesParsed == 0 && BossBattleProtocol.SwitchOffSilences == 0
                && BossBattleProtocol.PrefixRejected == 0 && BossBattleProtocol.InterfaceBusyReplies == 0
                && BossBattleProtocol.NoTicketReplies == 0 && BossBattleProtocol.NoInstanceReplies == 0
                && BossBattleProtocol.TicketScans == 0
                && BossBattleProtocol.StalledOnModel == 0 && BossBattleProtocol.ParseFailures == 0,
            "九个观测位必须全部被 ResetCounters 归零（漏一个就会让台架的等式判据失真）");

        checks += VerifyBossBattleEventFileAndInstance();

        return checks;
    }

    /// <summary>
    /// ★ ⑥ 件面 + 实例状态（2026-11-02 R172）。
    ///
    /// <para><b>期望值来源</b>：权威包 <c>FULL_BASE_S21.1-2_13.03.2026\Data\Event\BossBattleEvent.xml</c>
    /// 本体（sha256 <c>027fe963…70bdf91e</c>，与 MUPAK 包逐字节全等），已随构建落 bin。
    /// 读的是<b>这份真件</b>，不是内嵌副本。</para>
    /// </summary>
    private static int VerifyBossBattleEventFileAndInstance()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("boss-battle: " + message);
            }
        }

        string deployed = Path.Combine(AppContext.BaseDirectory, "Data", "Event", "BossBattleEvent.xml");
        Check(File.Exists(deployed), $"交付态必须带件：{deployed}");

        BossBattleEventTable table = BossBattleEventTable.Load(deployed, null);
        Check(table.IsLoaded && table.MalformedRows == 0,
            $"真件装载：排期 {table.Schedule.Count} / Boss {table.Monsters.Count} / 任务 {table.Missions.Count}"
            + $" / 非法 {table.MalformedRows}");
        Check(table.WarningTime == 5 && table.NotifyTime == 0 && table.EventTime == 5 && table.CloseTime == 0,
            "根属性 = Warning 5 / Notify 0 / Event 5 / Close 0 分钟（件自己写的）");

        Check(table.Schedule.Count == BossBattleEventTable.VendorScheduleRowCount
                && table.Schedule[0].Year == -1 && table.Schedule[0].Month == -1
                && table.Schedule[0].Day == -1 && table.Schedule[0].DayOfWeek == -1
                && table.Schedule[0].Hour == 0 && table.Schedule[0].Minute == 5,
            "唯一一场 = 每日 00:05；四列 -1 就是原生 sub_140439110 的空槽哨兵本身"
            + "（分节件写作 *，本件直接写 -1 ⇒ 同一语义两种件形，回证 R171 那条待证）");
        Check(table.Schedule[0].IsDateUnconstrained && table.Schedule[0].Days().Count == 7,
            "Year/Month/Day 全 -1 ⇒ 无日期约束、星期折成全七天");

        Check(table.Monsters.Count == BossBattleEventTable.VendorMonsterCount,
            $"MonsterInfo 五只（实得 {table.Monsters.Count}）");
        Check(table.TryMonster(919, out BossBattleEventTable.Monster kundun)
                && kundun.AppearProbability == 10000 && kundun.X == 124 && kundun.Y == 149
                && kundun.MaxLife == 80000000 && kundun.BonusLife == 2000000
                && kundun.BonusPlayerCnt == 3 && kundun.LifeCicle == 10
                && kundun.MonsterLevel == 105 && kundun.DamageMin == 32760 && kundun.DamageMax == 36173
                && kundun.Defense == 11503 && kundun.ElementalDamageMin == 4368
                && kundun.ElementalDamageMax == 4545 && kundun.Name == "Illusion of Kundun",
            "919 一行的 14 个字段逐一对齐件面（MaxLife/BonusLife 是 long，8e7 装进 int 会静默溢出）");
        Check(table.TryMonster(924, out BossBattleEventTable.Monster nix) && nix.Name == "God of Darkness"
                && !table.TryMonster(920, out _),
            "924 在件里、920 不在件里 ⇒ false（不拿相邻条目兜底）");

        Check(table.Missions.Count == BossBattleEventTable.VendorMissionCount,
            $"RewardInfo 三条（实得 {table.Missions.Count}）");
        Check(table.TryMission(1, out BossBattleEventTable.Mission damage)
                && damage.MissionObjective == 1000000 && damage.RewardIndex[0] == 10318
                && damage.RewardCount[0] == 1 && damage.RewardIndex[1] == 10350
                && damage.RewardCount[1] == 1 && damage.RewardIndex[2] == -1
                && damage.ExpireDayCnt == 7,
            "任务 1 = 伤害 1,000,000 → 10318×1 + 10350×1，未用槽位在件里是 -1 ⇒ 必须原样留 -1，"
            + "折成 0 就变成「奖励物品号 0」另一个意思");
        Check(table.TryMission(2, out BossBattleEventTable.Mission top)
                && top.MissionObjective == 1 && top.RewardIndex[0] == 10350 && top.RewardCount[0] == 2
                && top.RewardIndex[1] == -1,
            "任务 2 = 最高伤害 → 10350×2");
        Check(table.TryMission(3, out BossBattleEventTable.Mission lastHit)
                && lastHit.RewardIndex[0] == 10350 && lastHit.RewardCount[0] == 2,
            "任务 3 = 最后一击 → 10350×2");

        List<EventScheduleSlot> slots = table.BuildScheduleSlots(BossBattleEventTable.UntieredBattleType);
        Check(slots.Count == 1 && slots[0].DurationMinutes == 5 && slots[0].StartHour == 0
                && slots[0].StartMinute == 5 && slots[0].IsValid,
            "件排期 → 一条 00:05 / 5 分钟的合法槽（EventTime 作进行时长）");
        Check(new EventSchedule(slots).TryNextStart(new DateTime(2026, 11, 2, 1, 0, 0),
                out DateTime next, out _) && next == new DateTime(2026, 11, 3, 0, 5, 0),
            "01:00 已过今天的 00:05 ⇒ 明日 00:05（实得 " + next + "）");
        Check(table.BuildScheduleSlots(0).Count == 0, "档号 ≤0 ⇒ 一条不建（件里没有战斗类型列）");

        // ---------- 实例状态：L78 的那根旗与 50 槽占用表 ----------
        BossBattleEventInstance.ResetForTest();
        Check(!BossBattleEventInstance.InstanceLive && BossBattleEventInstance.OccupiedCount == 0,
            "出厂态：旗 = 0（原生 dword_144CEFFB0 的置 1 腿未接）⇒ 入场腿必须回 code −1，不是沉默");
        Check(BossBattleEventInstance.TryRegister(17) && BossBattleEventInstance.IsRegistered(17)
                && BossBattleEventInstance.OccupiedCount == 1,
            "登记一个空槽 ⇒ 占数 1（原生 L137..L145）");
        Check(!BossBattleEventInstance.TryRegister(17), "同一玩家重复登记 ⇒ false（原生 -4「已在场」）");
        BossBattleEventInstance.Release(17);
        Check(!BossBattleEventInstance.IsRegistered(17) && BossBattleEventInstance.OccupiedCount == 0,
            "释放唯一入口把槽还回空哨兵；不释放就会永久占位");
        Check(!BossBattleEventInstance.TryRegister(0x6590),
            "玩家号越过原生 0x658F 上限 ⇒ 拒（原生入表前先过同一道号域门）");

        int filled = 0;
        for (int i = 0; i < BossBattleEventInstance.SlotCapacity; i++)
        {
            if (BossBattleEventInstance.TryRegister(1000 + i))
            {
                filled++;
            }
        }

        Check(filled == BossBattleEventInstance.SlotCapacity,
            $"50 个不同玩家号应全部登记成功（实成 {filled}）");

        Check(BossBattleEventInstance.OccupiedCount == BossBattleEventInstance.SlotCapacity,
            $"50 槽填满（实得 {BossBattleEventInstance.OccupiedCount}）");
        Check(!BossBattleEventInstance.TryRegister(2000),
            "表满 ⇒ false（原生同为 -4，不扩表、不挤掉别人）");
        BossBattleEventInstance.Clear();
        Check(BossBattleEventInstance.OccupiedCount == 0, "清场把整表还回空哨兵");

        // 空槽哨兵是「> 0x658F」而不是 -1 —— 用 0 当空槽会把玩家号 0 误判成空位。
        Check(BossBattleEventInstance.FreeSentinel == 0x6590 && BossBattleEventInstance.FreeSentinel > 0x658F,
            "原生判空用 (> 0x658F)，本仓同形；写成 == -1 或 == 0 都会读错空槽");

        return checks;
    }
}
