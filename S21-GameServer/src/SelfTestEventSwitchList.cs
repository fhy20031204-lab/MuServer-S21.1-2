using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// ★ 数据消费（<c>Event.dat</c> / <c>Common.dat</c> 的活动开关族）自测。
///
/// <para><b>两块内容各证明什么</b>：</para>
/// <list type="number">
/// <item><see cref="EventEnableGate"/> —— <c>0x1403D8CE0</c> 那八段「读自己的 Event 槽决定要不要
/// SetState BLANK」的形状（非零 vs <c>== 1</c>）与它挂进阶段机之后的行为。</item>
/// <item><see cref="EventSwitchListProtocol"/> —— <c>sub_14035C4C0</c> 那十三支帧：
/// 每帧逐字节按伪码里那个 8 字节常量的<strong>小端展开</strong>核对，
/// 主开关为 0 时<strong>整条不发</strong>，以及<strong>部署件真的决定发出去哪几帧</strong>。</item>
/// </list>
///
/// <para>金标一律手推：常量直接抄自伪码字面量，期望帧数由两份真件的键值手算，
/// 不从本仓代码回读（回读只会把 bug 钉成「预期值」）。</para>
/// </summary>
internal static class SelfTestEventSwitchList
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("event-switch-list: " + message);
            }
        }

        // ══════════════════════════════════════════════════════════════
        //  ① EventEnableGate 名单形状：八族、槽号、判定形状
        // ══════════════════════════════════════════════════════════════
        Check(EventEnableGate.All.Count == 8,
            $"0x1403D8CE0 里是八段开关门控（BC/CastleDeep/CCSurvival/DS/Tormented/DoubleGoer/TormentedBattle/BossBattle），"
            + $"名单实得 {EventEnableGate.All.Count} 条 ⇒ 少一条就是有一族没接");

        (EventEnableFamily family, string key, int slot, bool exactOne, bool extra)[] expected =
        [
            (EventEnableFamily.BloodCastle, "BloodCastleEvent", 15857, false, false),
            (EventEnableFamily.CastleDeep, "CastleDeepEvent", 15864, false, false),
            (EventEnableFamily.ChaosCastleSurvival, "ChaosCastleSurvivalEvent", 15903, false, true),
            (EventEnableFamily.DevilSquare, "DevilSquareEvent", 15916, false, false),
            (EventEnableFamily.TormentedSquare, "TormentedSquareSwitch", 15942, true, true),
            (EventEnableFamily.DoubleGoer, "DoubleGoerEvent", 15918, true, false),
            (EventEnableFamily.TormentedSquareBattle, "TormentedSquareBattleSwitch", 15940, true, false),
            (EventEnableFamily.BossBattle, "BossBattleEventSwitch", 15945, false, false),
        ];
        foreach ((EventEnableFamily family, string key, int slot, bool exactOne, bool extra) in expected)
        {
            Check(EventEnableGate.TryRule(family, out EventEnableRule rule)
                    && rule.Key == key && rule.Slot == slot
                    && rule.ExactOne == exactOne && rule.NeedsUnmodeledTerm == extra,
                $"{family} 的规则应为 键={key} 槽={slot} 形状={(exactOne ? "== 1" : "非零")} "
                + $"第二项未建模={extra}；实得 " + rule);
        }

        // 槽号必须落在 EventInfoTable 的槽区里，否则读到的永远是 0（门恒关 = 假实现）。
        foreach (EventEnableRule rule in EventEnableGate.All)
        {
            Check(rule.Slot >= EventInfoTable.FirstSlot && rule.Slot <= EventInfoTable.LastSlot,
                $"{rule.Key} 的槽 {rule.Slot} 不在 Event.dat 槽区 {EventInfoTable.FirstSlot}..{EventInfoTable.LastSlot} "
                + "⇒ EventInfoTable.Get 会恒返 0，这条门是假的");
        }

        // ══════════════════════════════════════════════════════════════
        //  ② 判定形状：值 2 在两种形状下必须分道（并成「非零」就是伪造）
        // ══════════════════════════════════════════════════════════════
        EventInfoTable shaped = EventInfoTable.Parse(
            "[GameServerInfo]\r\n"
            + "BossBattleEventSwitch = 2\r\n"      // 非零形状 ⇒ 开
            + "DoubleGoerEvent = 2\r\n"            // == 1 形状 ⇒ 关
            + "BloodCastleEvent = -1\r\n");       // 装载器不吃八进制，负数合法 ⇒ 非零即开
        Check(EventEnableGate.Evaluate(EventEnableFamily.BossBattle, shaped).Verdict
                == EventEnableVerdict.Enabled,
            "BossBattleEventSwitch=2：原生写 if (dword) ⇒ 非零即真 ⇒ 开");
        Check(EventEnableGate.Evaluate(EventEnableFamily.DoubleGoer, shaped).Verdict
                == EventEnableVerdict.Disabled,
            "DoubleGoerEvent=2：原生写 if (dword == 1) ⇒ 只认 1 ⇒ 关。"
            + "把两种形状并成「非零」就是把没证的分支当已证");
        Check(EventEnableGate.Evaluate(EventEnableFamily.BloodCastle, shaped).Verdict
                == EventEnableVerdict.Enabled,
            "BloodCastleEvent=-1：非零形状 ⇒ 开（负数在这套装载器里是合法读值，不是错误）");

        // 两族判据第二项未建模 ⇒ 只能是 Unresolved，既不算开也不算关。
        int unresolvedBefore = EventEnableGate.UnresolvedEvaluations;
        EventEnableResult ccSurvival = EventEnableGate.Evaluate(
            EventEnableFamily.ChaosCastleSurvival, EventInfoTable.Parse("[GameServerInfo]\r\nChaosCastleSurvivalEvent = 1\r\n"));
        Check(ccSurvival.Verdict == EventEnableVerdict.Unresolved
                && ccSurvival.RawValue == 1
                && EventEnableGate.UnresolvedEvaluations == unresolvedBefore + 1,
            "混沌城堡幸存的原生判据是 if (槽 && (模式==2 || dword_1444D42A8==1))："
            + "第二项读的是没解析的全局 ⇒ 必须 Unresolved 并计数，不能拿猜测裁决");
        Check(EventEnableGate.Evaluate(EventEnableFamily.TormentedSquare,
                EventInfoTable.Parse("[GameServerInfo]\r\nTormentedSquareSwitch = 1\r\n")).Verdict
                == EventEnableVerdict.Unresolved,
            "苦痛广场同形：if (== 1 && dword_1444D42B8 == 1) ⇒ 第二项未建模 ⇒ Unresolved");

        // ══════════════════════════════════════════════════════════════
        //  ③ 部署件：八族里只有一族真的开着
        // ══════════════════════════════════════════════════════════════
        string? eventPath = GameServerConfig.ResolveDataPath(
            new GameServerConfig().EventInfoDataPath, AppContext.BaseDirectory, out string[] eventTried);
        Check(eventPath is not null, "Event.dat 部署件必须解析得到；试过： " + string.Join(" | ", eventTried));
        EventInfoTable shipped = EventInfoTable.Load(eventPath!, null, out string? shippedError);
        Check(shippedError is null && shipped.LoadedKeyCount == 32,
            $"部署件应读到 32/102 站点（实测 {shipped.LoadedKeyCount}，错误 {shippedError}）");

        var enabledFamilies = new List<string>();
        foreach (EventEnableRule rule in EventEnableGate.All)
        {
            EventEnableResult result = EventEnableGate.Evaluate(rule.Family, shipped);
            if (result.Verdict == EventEnableVerdict.Enabled)
            {
                enabledFamilies.Add(rule.Family.ToString());
            }
        }

        Check(string.Join(",", enabledFamilies) == "BossBattle",
            "部署件 Event.dat 里八族只有 BossBattleEventSwitch=1 写了值（其余七族的键不存在 ⇒ 取装载器第三参 0）"
            + $" ⇒ 应只有 BossBattle 开；实得：{(enabledFamilies.Count > 0 ? string.Join(",", enabledFamilies) : "（无）")}");
        Check(EventEnableGate.Evaluate(EventEnableFamily.BloodCastle, shipped).Verdict
                == EventEnableVerdict.Disabled,
            "血堡在部署件上没有 BloodCastleEvent 键 ⇒ 恒关 ⇒ 阶段恒 Blank。这正是厂商的现网表现，"
            + "但从这一次起是**数据决定的**，不是我们没接");

        // ══════════════════════════════════════════════════════════════
        //  ④ 门挂进阶段机之后：有排期也不放行
        // ══════════════════════════════════════════════════════════════
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(),
            "MuServer.GameServer.Tests", "switch-gate-" + Guid.NewGuid().ToString("N")));
        var allDays = new HashSet<DayOfWeek>(Enum.GetValues<DayOfWeek>());
        var schedule = new EventSchedule([new EventScheduleSlot(allDays, 0, 0, 1440, 1)]);
        EventInfoTable.Install(shipped);          // 让生产入口读到的就是部署件那一份
        var bc = new EventActivityController(log, new EventStateStore(), schedule,
            entryEventType: 0, dailyEntryLimit: 0, maxUsers: 0, standLeadMinutes: 1440,
            enableFamily: EventEnableFamily.BloodCastle);
        EventPhase ticked = bc.Tick(DateTime.Now);
        Check(ticked == EventPhase.Blank && bc.Phase == EventPhase.Blank,
            "排期给的是「今天 0 点开、持续 1440 分钟、等待期 1440」⇒ 没有门的话必然落在 Start；"
            + $"实得 {ticked} ⇒ 只有配置门按住才解释得通");
        Check(bc.EnableVerdict == EventEnableVerdict.Disabled
                && bc.EnableWhy!.Contains("BloodCastleEvent=0"),
            $"门控要能自证是哪一个键、什么值按住的；实得 {bc.EnableVerdict} / {bc.EnableWhy}");
        Check(bc.EvaluateEntry(1) == EventEntryReject.SwitchOff,
            "入场判定必须给「开关关」这一个独立原因，不能和「阶段不对」混成一个 ⇒ 台账里两条腿要分得开");

        var boss = new EventActivityController(log, new EventStateStore(), schedule,
            entryEventType: 0, dailyEntryLimit: 0, maxUsers: 0, standLeadMinutes: 1440,
            enableFamily: EventEnableFamily.BossBattle);
        Check(boss.Tick(DateTime.Now) != EventPhase.Blank,
            "同一张排期、同一个表，换成部署件里开着的那一族 ⇒ 阶段机照常走。"
            + "这条和上一条成对，才排除「门控其实是恒关」");
        Check(boss.EvaluateEntry(1) != EventEntryReject.SwitchOff,
            "开着的那族不该被开关拦（实得 " + boss.EvaluateEntry(1) + "）");

        var unresolved = new EventActivityController(log, new EventStateStore(), schedule,
            entryEventType: 0, dailyEntryLimit: 0, maxUsers: 0, standLeadMinutes: 1440,
            enableFamily: EventEnableFamily.ChaosCastleSurvival);
        Check(unresolved.Tick(DateTime.Now) != EventPhase.Blank,
            "判据没读全的一族 ⇒ 门控**不裁决**，阶段机保持既有行为（既不因猜测放行、也不因猜测关死）");

        // ══════════════════════════════════════════════════════════════
        //  ⑤ A7/36 帧形：逐字节 = 伪码那十三个 8 字节常量的小端展开
        // ══════════════════════════════════════════════════════════════
        (byte type, ulong constant)[] goldens =
        [
            (0x00, 916916417UL),          // if ( dword_1444D4A7C ) { v45[0] = 916916417; … }
            (0x08, 0x836A708C1UL),
            (0x09, 0x936A708C1UL),
            (0x0B, 0xB36A708C1UL),
            (0x13, 0x1336A708C1UL),
            (0x15, 0x1536A708C1UL),
            (0x02, 0x236A708C1UL),
            (0x04, 0x436A708C1UL),
            (0x05, 0x536A708C1UL),
            (0x06, 0x636A708C1UL),
            (0x0A, 0xA36A708C1UL),
            (0x0C, 0xC36A708C1UL),
            (0x16, 0x1636A708C1UL),
        ];
        Check(goldens.Length == EventSwitchListProtocol.Entries.Length,
            $"帧金标 {goldens.Length} 条 vs 名单 {EventSwitchListProtocol.Entries.Length} 条 ⇒ 有一支没被钉住");
        foreach ((byte type, ulong constant) in goldens)
        {
            var want = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(want, constant);
            byte[] got = EventSwitchListProtocol.BuildFrame(type);
            Check(got.AsSpan().SequenceEqual(want),
                $"类型 0x{type:X2} 的帧应为 {Convert.ToHexString(want)}（伪码常量的 LE 展开），实得 {Convert.ToHexString(got)}");
            Check(got.Length == 8 && got[1] == 8 && got[2] == 0xA7 && got[3] == 0x36,
                $"类型 0x{type:X2}：C1 08 A7 36 是硬结构（[1]=整帧长、[2]/[3]=码族/子码），实得 {Convert.ToHexString(got)}");
        }

        // 十三支全是「非零即真」：值 2 也要发，且发的是同一帧。
        var allTwo = new Dictionary<int, int>();
        foreach (EventSwitchListProtocol.Entry entry in EventSwitchListProtocol.Entries)
        {
            allTwo[entry.Slot] = 2;
        }

        Check(EventSwitchListProtocol.BuildEnabledFrames(slot => allTwo.GetValueOrDefault(slot)).Count
                == EventSwitchListProtocol.Entries.Length,
            "主开关 + 十二支全给 2 ⇒ 十三帧全发（这套判据里没有一支是 == 1 形状）");

        // ══════════════════════════════════════════════════════════════
        //  ⑥ 主开关链：为 0 时一帧都不发，连它自己那帧 0x00 也不发
        // ══════════════════════════════════════════════════════════════
        Check(EventSwitchListProtocol.BuildEnabledFrames(slot => slot == EventSwitchListProtocol.MasterSlot
                ? 0 : 1).Count == 0,
            "原生 v27 = dword_1444D4A7C，之后每一支都 && v27 ⇒ 主开关 0 时其余十二支全被按住");
        Check(EventSwitchListProtocol.BuildEnabledFrames(slot => 1).Count
                == EventSwitchListProtocol.Entries.Length,
            "全 1 ⇒ 十三帧；少一帧说明有一支没进链");

        // ══════════════════════════════════════════════════════════════
        //  ⑦ 两份真件一起决定「发出去哪几帧」——数据驱动，不是代码里的常数
        // ══════════════════════════════════════════════════════════════
        string commonPath = FindShippedCommonDat();
        GameServerConfig commonConfig = GameServerConfig.Load(commonPath);
        Check(commonConfig.EventInventorySwitch == 1,
            $"部署件 Common.dat 的 EventInventorySwitch 应为 1（第 566 行），实得 {commonConfig.EventInventorySwitch}"
            + " ⇒ 它是这套推送的主开关");
        Check(commonConfig.BombHuntSwitch == 1 && commonConfig.JewelBingoSwitch == 1
                && commonConfig.BallsAndCowsSwitch == 1,
            $"Common 侧其余三键应全为 1（第 585/590/595 行），实得 "
            + $"{commonConfig.BombHuntSwitch}/{commonConfig.JewelBingoSwitch}/{commonConfig.BallsAndCowsSwitch}");

        int ReadShipped(int slot) => slot switch
        {
            EventSwitchListProtocol.MasterSlot => commonConfig.EventInventorySwitch,
            15727 => commonConfig.BombHuntSwitch,
            15726 => commonConfig.JewelBingoSwitch,
            15728 => commonConfig.BallsAndCowsSwitch,
            _ => shipped.Get(slot),
        };

        IReadOnlyList<byte[]> pushed = EventSwitchListProtocol.BuildEnabledFrames(ReadShipped);
        string pushedTypes = string.Join(" ", pushed.Select(frame => $"0x{frame[4]:X2}"));
        Check(pushedTypes == "0x00 0x08 0x09 0x0B 0x13 0x15",
            "部署件上这套推送应当恰好发 6 帧、且顺序 = 伪码出现次序（Event 侧只有 MapleLeaf/20TH 两键为 1）；"
            + $"实得 {pushed.Count} 帧：{pushedTypes}");

        // 变异：把 Event 侧那两把键改成 0（写进临时件、重新装载）⇒ 只剩 Common 侧 4 帧。
        string mutated = File.ReadAllText(eventPath!, Encoding.UTF8)
            .Replace("MapleLeafSwitch = 1", "MapleLeafSwitch = 0")
            .Replace("20THAnniversarySwitch = 1", "20THAnniversarySwitch = 0");
        EventInfoTable mutant = EventInfoTable.Parse(mutated);
        int ReadMutated(int slot) => slot switch
        {
            EventSwitchListProtocol.MasterSlot => commonConfig.EventInventorySwitch,
            15727 => commonConfig.BombHuntSwitch,
            15726 => commonConfig.JewelBingoSwitch,
            15728 => commonConfig.BallsAndCowsSwitch,
            _ => mutant.Get(slot),
        };

        IReadOnlyList<byte[]> afterMutation = EventSwitchListProtocol.BuildEnabledFrames(ReadMutated);
        string afterTypes = string.Join(" ", afterMutation.Select(frame => $"0x{frame[4]:X2}"));
        Check(afterTypes == "0x00 0x08 0x09 0x0B",
            "只改件的字节、不改一行代码 ⇒  observable 集合跟着缩。这条是本项「真的在消费数据」的判据："
            + $"若仍是 6 帧（{pushedTypes}），说明输出和件无关；实得 {afterTypes}");

        // ══════════════════════════════════════════════════════════════
        //  ⑧ 身份五重门：拒的口径要能一条一条指出来
        // ══════════════════════════════════════════════════════════════
        byte[] envelope = BuildEnvelope("Hero", 7, 0x26, subHead: 0);
        Check(EventSwitchListProtocol.TryValidateEnvelope(envelope, "Hero", 7, out _),
            "账号一致 + socket 全等 ⇒ 放行（原版第 4/5 条）");
        Check(EventSwitchListProtocol.TryValidateEnvelope(
                BuildEnvelope("Hero", -2, 0x26, subHead: 0), "Hero", 7, out _),
            "★ 通配 -2 在**封套**那侧（原版 v6 = *(a2+24)，判据 v6 == -2 || v5 == v6）"
            + " ⇒ 封套写 -2、会话 socket 是 7，也放行");
        Check(!EventSwitchListProtocol.TryValidateEnvelope(envelope, "Other", 7, out string whyAccount),
            "账号名对不上必须拒（原版 strcmp 不等 → Invalid Account → closesocket）");
        Check(whyAccount.Contains("Other") && whyAccount.Contains("Hero"),
            "拒绝原因要把两边的名字都带出来，否则现网排障只能靠猜：" + whyAccount);
        Check(!EventSwitchListProtocol.TryValidateEnvelope(envelope, "Hero", 8, out string whySocket),
            "socket 既不是 -2 也不相等 ⇒ 拒（第 5 条的后半支）");
        Check(whySocket.Contains("-2"), "原因里要写明 -2 通配这条规则，不然读日志的人以为 -2 是非法值：" + whySocket);
        Check(!EventSwitchListProtocol.TryValidateEnvelope(
                BuildEnvelope(string.Empty, 7, 0x26, subHead: 0), string.Empty, 7, out string whyEmpty),
            "空账号名即使「和会话相等」也拒 —— 原版第一道就是 *(frame+12) != 0");
        Check(whyEmpty.Contains("首字节"), "空名那条的原因要落在 [12] 首字节上，实得：" + whyEmpty);
        Check(!EventSwitchListProtocol.TryValidateEnvelope(
                new byte[31], "Hero", 7, out string whyShort),
            "不足 32B 连 [24] 的 socket 都取不到 ⇒ 必须先拒，不能读到越界");
        Check(!EventSwitchListProtocol.TryValidateEnvelope(
                BuildEnvelope("Hero", 7, 0x26, subHead: 0)[..24], "Hero", 7, out _),
            "长度刚够到 [24] 之前也要拒（切片版）");

        // 反查表：类型号能回到键名，日志里才说得出「这一帧是谁」。
        Check(EventSwitchListProtocol.ByEventType(0x13)?.Key == "MapleLeafSwitch"
                && EventSwitchListProtocol.ByEventType(0x16)?.Slot == 15746
                && EventSwitchListProtocol.ByEventType(0x02)?.EventType == 0x02,
            "类型号 ↔ 键/槽 反查必须成立（0x13=MapleLeaf@15738、0x16=BlessingBox@15746、0x02=MonsterEgg）");
        Check(EventSwitchListProtocol.ByEventType(0x07) is null,
            "没建模的类型号（如 0x07）必须反查为空，不能落回某个默认键");

        return checks;
    }

    /// <summary>建一条 DEVS(0x38) 封套：[6]=subHead、[8]=head、[10]=会话号、[12..22]=账号名、[24]=socket i64。</summary>
    private static byte[] BuildEnvelope(string account, long socket, byte head, byte subHead)
    {
        var frame = new byte[40];
        frame[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = GameProtocol.DevsConstant;
        frame[6] = subHead;
        frame[8] = head;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(CharacterOpsProtocol.DgOffsetSession, 2), 3);
        byte[] name = System.Text.Encoding.ASCII.GetBytes(account);
        name.AsSpan(0, Math.Min(name.Length, 10)).CopyTo(frame.AsSpan(CharacterOpsProtocol.DgOffsetAccount));
        BinaryPrimitives.WriteInt64LittleEndian(
            frame.AsSpan(CharacterOpsProtocol.DgOffsetHandle, 8), socket);
        return frame;
    }

    /// <summary>
    /// 找部署件 <c>GameServerInfo - Common.dat</c>。
    /// <para>★ 它<b>不在</b>输出目录的 <c>Data\</c> 里（csproj 只搬数值面那几件），运行期是靠
    /// <c>GameServer.ini</c> 的 <c>CommonConfigPath</c> 指过去的；自测没有那份 ini
    /// ⇒ 从 <c>AppContext.BaseDirectory</c> 逐级上溯找件，找不到就把试过的路径全列出来抛。</para>
    /// </summary>
    private static string FindShippedCommonDat()
    {
        const string name = "GameServerInfo - Common.dat";
        var tried = new List<string>();
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int hop = 0; hop <= 6 && directory is not null; hop++, directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "Data", name);
            tried.Add(candidate);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "event-switch-list: 找不到部署件 GameServerInfo - Common.dat ⇒ 第 ⑦ 组（数据驱动输出）"
            + "没有件可读就是空测。试过：" + string.Join(" | ", tried));
    }
}
