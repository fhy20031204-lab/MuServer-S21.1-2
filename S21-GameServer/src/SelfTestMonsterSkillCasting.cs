namespace MuServer.GameServer;

/// <summary>
/// ★ G-09「放技」自测 —— 全部跑在<b>部署件</b>上（<c>Data/Monster/Skill/*.txt</c>），
/// 不是自造 fixture：这三张表此前是「装载完成、零消费者」，用真件才证明它们现在真的在驱动决策。
///
/// <para>手算依据（读件首行即可复核，不靠本仓代码回读）：
/// <c>MonsterSkill.txt</c> 里 <c>304 "Aida"→Witch Queen</c> 的两对是 <c>(Type 0, Unit 4)</c> 与
/// <c>(Type 0, Unit 1)</c>；<c>MonsterSkillUnit.txt</c> 的 <c>1 "Thunder Break"</c> 是
/// <c>TargetType 1 · ScopeType 0 · ScopeAngle * · ScopeValue 6 · Delay 300 · ESlot1 1</c>；
/// <c>MonsterSkillElement.txt</c> 的 <c>1 "Stern"</c> 是 <c>Type 0 · SuccessRate 10</c>。</para>
/// </summary>
internal static class SelfTestMonsterSkillCasting
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok)
            {
                throw new InvalidOperationException("monster-skill-casting: " + message);
            }
        }

        // 部署件必须能装载成非空表 —— 这一条本身就是「接而未消费」被翻掉的正面证据。
        var plane = MonsterDataPlane.Load(new GameServerConfig(), PathInfoFile(), null);
        Check(plane.Skill is not null, "MonsterSkill.txt 必须装载成功（缺件 ⇒ 部署面漏件，不是「厂商没配」）");
        Check(plane.SkillUnit is not null, "MonsterSkillUnit.txt 必须装载成功");
        Check(plane.SkillElement is not null, "MonsterSkillElement.txt 必须装载成功");

        // ① 表没接线 ⇒ 恒不放（AI 退回纯近战，行为与接刀前逐拍等价）。
        var off = new MonsterSkillCasting(null);
        Check(!off.HasData && !off.TrySelectCast(1, 304, 1, 0, out _),
            "没有数据面时 HasData=false 且恒不放 ⇒ 宿主装载失败不会让怪凭空多一种攻击");

        // ② Aida(304) 用 unit 1：ScopeValue 6 ⇒ 距离 6 内可放，7 外必须不放。
        //    Deterministic Random(1)：element "Stern" SuccessRate=10 ⇒ 掷 100 要 <10 才命中，
        //    这里先把命中率当门槛验「距离」这一维，命中档用 rate=100 的另一支（unit 1 之后是 unit 4）。
        var casting = new MonsterSkillCasting(plane, new Random(1));
        Check(casting.HasData, "接线后 HasData=true");

        bool near = casting.TrySelectCast(5001, 304, 6, 1000, out MonsterCastPlan planNear);
        bool far = casting.TrySelectCast(5002, 304, 999, 1000, out _);
        Check(!far, "距离超出 unit 的 ScopeValue ⇒ 必须不放（作用距离这一维现在真的参与决策）");
        if (near)
        {
            Check(planNear.UnitIndex is 1 or 4 && planNear.ElementIndex >= 0,
                $"放出的支必须来自表里的 pair（unit ∈ {1,4}，实得 unit={planNear.UnitIndex}"
                + $" element={planNear.ElementIndex} successRate={planNear.SuccessRate} delay={planNear.DelayMs}）");
            // 冷却：同一支在 Delay 内不能连着放。若这一支 Delay=0（表里真有），就跳过这条而不是伪造。
            if (planNear.DelayMs > 0)
            {
                long blockedBefore = casting.CastsBlockedByDelay;
                long offeredBefore = casting.CastsOffered;
                bool again = casting.TrySelectCast(5001, 304, 6, 1000 + planNear.DelayMs - 1, out _);
                Check(!again || casting.CastsOffered > offeredBefore,
                    "同一怪物在 Delay 之内重复请求：要么被冷却挡住，要么换到另一支可用技能");
                Check(casting.TrySelectCast(5001, 304, 6, 1000 + planNear.DelayMs + 10, out _),
                    $"过了 Delay（{planNear.DelayMs}ms）之后同一支必须重新可用");
                Check(casting.CastsBlockedByDelay > blockedBefore, "冷却挡住时必须有记账（不放≠静默）");
            }
            // 对象号隔离：另一只怪不该继承上面的冷却。
            Check(casting.TrySelectCast(9999, 304, 6, 1000 + planNear.DelayMs + 10, out _)
                || !casting.HasData, "不同对象号各自记账（不能一把全局冷却）");
            // Forget：再生/换图必须能清。
            casting.Forget(5001);
            Check(casting.TrySelectCast(5001, 304, 6, 1001, out _) || planNear.DelayMs == 0,
                "Forget 之后同一对象号立刻回到可用（对象槽会复用，不清会让新怪继承旧怪冷却）");
        }

        // ③ 没有技能行的怪必须被单独计数，而不是和「有行但都在冷却」混成一个数。
        var probe = new MonsterSkillCasting(plane, new Random(7));
        Check(!probe.TrySelectCast(6001, 199_999, 1, 0, out _), "越界怪物号 ⇒ 不放");
        Check(probe.MonstersWithoutSkillRow > 0,
            "表里没有这一行 ⇒ MonstersWithoutSkillRow 记账（这是「真不会放技能的怪」）");

        // ④ 全表扫一遍：必须存在至少一个「现在就能放」的 (怪, 支) 组合，
        //    否则这一刀等于只加了个永不命中的开关 ⇒ 表依然是零消费。
        int castable = 0, withRow = 0;
        var sweep = new MonsterSkillCasting(plane, new Random(20261030));
        for (int monster = 0; monster <= MonsterSkillTable.MaxMonster; monster++)
        {
            if (!plane.Skill!.TryGet(monster, out MonsterSkillRow row)) { continue; }
            withRow++;
            if (row.Units.Any(unit => unit >= 0)) { castable += sweep.TrySelectCast(7000 + monster, monster, 1, 0, out _) ? 1 : 0; }
        }
        Check(withRow > 0, $"MonsterSkill 表必须有行（实得 {withRow} 只怪挂了技能）");
        Check(castable > 0,
            $"全表扫下来至少要有一支真的放得出去（可放行 {withRow} 只 / 实际放出 {castable} 只）"
            + "—— 一支都放不出就等于这张表仍然零消费，只是多写了一个类");
        Check(sweep.CastsOffered > 0 && sweep.CastsOffered == castable,
            $"放出的次数必须与决策器自报一致（实得 offered={sweep.CastsOffered}, 扫出={castable}）");

        // ⑤ ★ 真正的接缝：TickAi 有没有把决策变成事件。
        //    上面只证明「决策器会说放」，不证明 AI 循环听它的 —— 「只装不接」正是本仓最贵的错法。
        //    这里用真部署件 + 一个最小 MonsterWorld，把怪与玩家摆进同一作用距离内跑一拍。
        int seamCasts = RunWorldSeamCheck(plane);
        Check(seamCasts > 0,
            $"TickAi 必须真的排出 MonsterSkillCast 事件（试过挂技能的怪，实得事件 {seamCasts} 个）"
            + "⇒ 这一步过了才叫『三表进了 AI 决策』，不过就只是又一个没人调用的类");

        return checks;
    }

    /// <summary>
    /// 用最小 <see cref="MonsterWorld"/> 跑一拍，数 <see cref="MonsterSkillCast"/> 事件。
    /// 逐一试挂有技能的怪（最多 40 只 × 3 个种子）—— 部署件的命中率参差，
    /// 接缝只要通，就必然至少排出一支。
    /// </summary>
    private static int RunWorldSeamCheck(MonsterDataPlane plane)
    {
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-monster-skill-seam"));
        // ClientListener 是 IAsyncDisposable；本自检是同步方法，按 SelfTestMonsterCombat 的同一口径
        // 不做 using（进程随自检退出即收），避免为了一个测试把整条链改成 async。
        var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
        var objects = new GameObjectTable(listener);
        int seen = 0, probed = 0;
        for (int monster = 0; monster <= MonsterSkillTable.MaxMonster && probed < 40; monster++)
        {
            if (!plane.Skill!.TryGet(monster, out MonsterSkillRow row)
                || !row.Units.Any(unit => unit >= 0)) { continue; }
            probed++;
            foreach (int seed in new[] { 1, 7, 2026 })
            {
                var definition = new MonsterDefinition(monster, 1, 100, 0, 0,
                    new Dictionary<string, int>
                    {
                        ["AttackRange"] = 1, ["ViewRange"] = 12, ["MoveSpeed"] = 100,
                    }, 100);
                var spawn = new MonsterSpawn(monster, GameObject.ObjectTypeMonster, 0, 0,
                    10, 10, 10, 10, 0, 1, 0, 0);
                using var world = new MonsterWorld(objects,
                    new Dictionary<int, MonsterDefinition> { [monster] = definition }, [spawn],
                    (_, _, _) => true, new Random(seed));
                world.SkillCasting = new MonsterSkillCasting(plane, new Random(seed));
                world.Tick(0);
                // 玩家站在距刷点 2 格：落在部署件常见的 ScopeValue 6 之内，又不和怪重叠。
                var stats = new PveStats(GameObject.ObjectTypeUser, 1, new Dictionary<int, int>(), 0);
                var player = new MonsterPlayer(23000, new object(), 0, 12, 10, 0, true, stats);
                world.TickAi(10, [player]);
                if (world.DrainEvents().Any(message => message is MonsterSkillCast))
                {
                    seen++;
                    break;
                }
            }
        }

        return seen;
    }

    /// <summary>PathInfo 件（原版 <c>PathInfo.dat</c>）；缺件 ⇒ 装载器回落各默认路径。</summary>
    private static string PathInfoFile()
    {
        string candidate = Path.Combine(AppContext.BaseDirectory, "Data", "GameServerInfo - PathInfo.dat");
        return File.Exists(candidate) ? candidate : "Data/GameServerInfo - PathInfo.dat";
    }
}
