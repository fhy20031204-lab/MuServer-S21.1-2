namespace MuServer.GameServer;

/// <summary>
/// L6 反外挂四门的 <b>配置真值 × 边界样本</b> 表（2026-11-04）。
///
/// <para><b>为什么单独一张表</b>：既有 <see cref="SelfTestAntiHackGaps"/> 覆盖的是
/// 「单个门的门序」（CD 门 40+ 条、<c>CheckJuper</c> 20+ 条、条件门真值表 20+ 条），
/// 但有两类缺口没人钉：</para>
/// <list type="number">
/// <item><b>0xD7 走路距离门零断言</b> —— <see cref="AntiHackManager.CheckMapMoveDistance"/>
/// 只在生产路径被调用，台架从未直接打过它；</item>
/// <item><b>「配置 → 门限」链路没钉</b> —— 既有路径门用例用的是字面量 <c>3</c>/<c>2</c>，
/// 就算配置解析错了也照样绿。</item>
/// </list>
///
/// <para><b>真值来源</b>：参考部署件 <c>GameServer/DATA/GameServerInfo - Common.dat</c>
/// 第 96..123 行 —— <c>AntihackOnMoveDistanceX/Y=15</c>、<c>AntihackMoveDistanceOnWalk=3</c>、
/// <c>AntihackMoveDistanceOnWalkTolerance=2</c>、<c>AntihackOnTeleportDistanceX/Y=200</c>、
/// <c>AntiSpeedEnable=1</c>、16 个职业 <c>AntihackBasicDelayTolerance=0</c>。
/// <b>部署件 CD 容差是 0，不是程序缺省的 100</b> —— 这是本轮最容易被「顺手修严」的一处。</para>
///
/// <para><b>本表只钉「边界与配置」，不重复门序</b>。门序（同对象/不同图/白名单/Range）
/// 仍由 <see cref="SelfTestAntiHackGaps"/> 负责；这里只回答「限值本身取对没有、
/// 边界那一格是放还是拒」。</para>
/// </summary>
internal static class SelfTestAntiHackBoundaryTable
{
    public static int Run()
    {
        int checks = 0;
        void Assert(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("AntiHack boundary table self-test failed: " + message);
            }
        }

        // ── 参考部署件（Common.dat 96..123）的逐键快照 ───────────────────────────────
        static GameServerConfig Deployed() => new()
        {
            AntihackOnMoveDistanceX = 15,
            AntihackOnMoveDistanceY = 15,
            AntihackMoveDistanceOnWalk = 3,
            AntihackMoveDistanceOnWalkTolerance = 2,
            AntihackOnTeleportDistanceX = 200,
            AntihackOnTeleportDistanceY = 200,
            AntiSpeedEnable = 1,
            AntihackBasicDelayToleranceByClass = new int[16], // 部署件 16 职业全 0
        };

        GameServerConfig deployed = Deployed();
        var manager = new AntiHackManager(deployed, log: null!);

        // ================================================================
        //  表 1：0xD7 走路距离门 —— 双轴同用 X 键（原生如此）
        //
        //  判据是 `dx < -limit || dx > limit || dy < -limit || dy > limit`，
        //  即 **恰好等于 limit 放行**，limit+1 才拒。limit 取 X 键，Y 键在本门是死键。
        // ================================================================
        (int Dx, int Dy, bool Allowed)[] walkGate =
        [
            (0, 0, true),
            (15, 0, true),     // 恰好等于限值 ⇒ 放行（原生是 `>` 不是 `>=`）
            (16, 0, false),    // 越界 1 格 ⇒ 拒
            (-15, 0, true),
            (-16, 0, false),
            (0, 15, true),
            (0, 16, false),    // Y 轴同样按 X 键的 15 判
            (0, -16, false),
            (15, 15, true),    // 两轴同时贴边仍放行
            (-15, -15, true),
            (16, -16, false),  // 任一轴越界即拒，与另一轴无关
            (150, 0, false),   // 大位移（不是「没配就全放」）
        ];
        foreach ((int dx, int dy, bool allowed) in walkGate)
        {
            Assert(manager.CheckMapMoveDistance("acct", "char", dx, dy) == allowed,
                $"walk gate dx={dx} dy={dy} expected {(allowed ? "allow" : "reject")}");
        }

        // Y 键是死键：把它压到 1，同一帧（dy=5）仍然放行 —— 证明本门只读 X 键。
        // 若有人「修好」成 X/Y 分读，这条立刻红（原生双轴同用 X，不得擅自分叉）。
        var yKeyIgnored = new GameServerConfig
        {
            AntihackOnMoveDistanceX = 15,
            AntihackOnMoveDistanceY = 1,
        };
        Assert(new AntiHackManager(yKeyIgnored, log: null!).CheckMapMoveDistance("acct", "char", 0, 5),
            "walk gate reads AntihackOnMoveDistanceX for both axes; a tiny Y key must not tighten it");

        // 配置驱动：限值改成 5，边界随之移动（防止把 15 写死在判定里）。
        var tight = new GameServerConfig { AntihackOnMoveDistanceX = 5 };
        var tightManager = new AntiHackManager(tight, log: null!);
        Assert(tightManager.CheckMapMoveDistance("acct", "char", 5, 0)
            && tightManager.CheckMapMoveDistance("acct", "char", 0, -5),
            "configured limit 5 admits the exact boundary on both axes");
        Assert(!tightManager.CheckMapMoveDistance("acct", "char", 6, 0)
            && !tightManager.CheckMapMoveDistance("acct", "char", 0, 6),
            "configured limit 5 rejects 6 on both axes");

        // 限 0 的语义：原地放行、任何位移都拒（不是「0 = 关闭」）。
        var zero = new GameServerConfig { AntihackOnMoveDistanceX = 0 };
        var zeroManager = new AntiHackManager(zero, log: null!);
        Assert(zeroManager.CheckMapMoveDistance("acct", "char", 0, 0),
            "limit 0 still admits a zero displacement");
        Assert(!zeroManager.CheckMapMoveDistance("acct", "char", 1, 0)
            && !zeroManager.CheckMapMoveDistance("acct", "char", 0, -1),
            "limit 0 rejects any non-zero displacement; it is a threshold, not a disable switch");

        // ================================================================
        //  表 2：走路路径门 —— 参数直接取部署配置（既有 r237 用例是字面量）
        //
        //  语义：N 个到达点算 N-1 段；每段 (int)sqrt 后 > maxDelta 计一「超距步」；
        //  超距步数 **> tolerance** 才拒（所以 tolerance=2 时 2 步仍放行）。
        // ================================================================
        static List<MovementProtocol.WalkStep> Path(params (int X, int Y)[] points) =>
            [.. points.Select(p => new MovementProtocol.WalkStep((byte)p.X, (byte)p.Y, 1))];

        int maxDelta = deployed.AntihackMoveDistanceOnWalk;             // 3
        int tolerance = deployed.AntihackMoveDistanceOnWalkTolerance;   // 2
        Assert(maxDelta == 3 && tolerance == 2, "deployed walk-path values are 3 / 2");

        Assert(MovementProtocol.IsWalkPathAllowed(Path((10, 10), (13, 10)), maxDelta, tolerance, null),
            "path gate: a 3-tile segment does not count as over (strict >)");
        Assert(MovementProtocol.IsWalkPathAllowed(Path((10, 10), (13, 10), (16, 10)), maxDelta, tolerance, null),
            "path gate: two 3-tile segments stay inside the tolerance");
        Assert(MovementProtocol.IsWalkPathAllowed(Path((10, 10), (14, 10)), maxDelta, tolerance, null),
            "path gate: one 4-tile segment is 1 over, still <= tolerance 2");
        Assert(MovementProtocol.IsWalkPathAllowed(Path((10, 10), (14, 10), (18, 10)), maxDelta, tolerance, null),
            "path gate: two over-steps equal the tolerance and still pass (rejection is strict >)");
        Assert(!MovementProtocol.IsWalkPathAllowed(Path((10, 10), (14, 10), (18, 10), (22, 10)), maxDelta, tolerance, null),
            "path gate: three over-steps exceed tolerance 2 and are rejected");
        Assert(!MovementProtocol.IsWalkPathAllowed(Path((10, 10), (14, 10)), maxDelta, 0, null),
            "path gate: tolerance 0 makes a single over-step fatal");
        Assert(MovementProtocol.IsWalkPathAllowed(Path((10, 10), (13, 10)), maxDelta, 0, null),
            "path gate: tolerance 0 still admits a clean 3-tile path");
        Assert(MovementProtocol.IsWalkPathAllowed(Path((10, 10)), maxDelta, 0, null),
            "path gate: a single point has no segment and never trips the distance rule");

        // ================================================================
        //  表 3：0x10 位置帧传送距离门 —— 200/200，与 0xD7 的 ±15 是两套键
        //
        //  原生 0x10 读 AntihackOnTeleportDistanceX/Y（不是 OnMoveDistance）：
        //  两条键族不得互相串用，否则「走路放宽」会顺手把瞬移也放宽。
        // ================================================================
        Assert(MovementProtocol.IsWithinWalkDelta(100, 100, 300, 100, deployed.AntihackOnTeleportDistanceX),
            "teleport gate: X displacement of exactly 200 passes");
        Assert(!MovementProtocol.IsWithinWalkDelta(100, 100, 301, 100, deployed.AntihackOnTeleportDistanceX),
            "teleport gate: X displacement of 201 is rejected");
        Assert(MovementProtocol.IsWithinWalkDelta(100, 100, 100, 300, deployed.AntihackOnTeleportDistanceY),
            "teleport gate: Y displacement of exactly 200 passes");
        Assert(!MovementProtocol.IsWithinWalkDelta(100, 100, 100, 301, deployed.AntihackOnTeleportDistanceY),
            "teleport gate: Y displacement of 201 is rejected");
        Assert(MovementProtocol.IsWithinWalkDelta(100, 100, 200, 200, 200),
            "teleport gate: both axes at the boundary pass together");
        Assert(!MovementProtocol.IsWithinWalkDelta(100, 100, 201, 100, deployed.AntihackOnMoveDistanceX),
            "teleport gate does not silently fall back to the 15-tile walk limit");

        // ================================================================
        //  表 4：技能 CD 门在部署件下的语义 —— 16 职业容差全 0 ⇒ 恒放行
        //
        //  这是本轮最关键的基线：拿程序缺省（100ms）去冒烟会得出「原版有 CD 门」的
        //  错误结论；部署件实际是 0，同毫秒连发也放行。
        // ================================================================
        static ClientSession Session(ushort classIndex = 0, string name = "bot1") =>
            new(23001, new System.Net.Sockets.TcpClient())
            {
                AccountId = "bot",
                CharacterName = name,
                SessionClass = classIndex,
            };

        using (ClientSession bot = Session())
        {
            Assert(manager.CheckAllowSendSkillAt(bot, 20, 1, 0, 1_000),
                "deployed tolerance 0: first cast passes");
            Assert(manager.CheckAllowSendSkillAt(bot, 20, 1, 0, 1_000),
                "deployed tolerance 0: a same-millisecond repeat also passes (native deployment does not throttle)");
            Assert(manager.CheckAllowSendSkillAt(bot, 20, 1, 0, 1_001),
                "deployed tolerance 0: back-to-back casts across milliseconds pass");
            Assert(manager.CheckAllowSendSkillAt(bot, 99, 3, 0, 1_001),
                "deployed tolerance 0: the skillType==3 alias entry is equally open");
        }

        // 开关关闭（AntiSpeedEnable=0）：整支 CD 门跳过，且计数可观测。
        var speedOff = new GameServerConfig
        {
            AntiSpeedEnable = 0,
            AntihackBasicDelayToleranceByClass = [.. Enumerable.Repeat(1_000, 16)],
        };
        var offManager = new AntiHackManager(speedOff, log: null!);
        using (ClientSession bot = Session(name: "bot2"))
        {
            Assert(offManager.CheckAllowSendSkillAt(bot, 20, 1, 0, 5_000)
                && offManager.CheckAllowSendSkillAt(bot, 20, 1, 0, 5_000),
                "AntiSpeedEnable=0 skips the whole CD gate even with a 1000ms tolerance configured");
            Assert(offManager.SpeedGateDisabledByConfig == 2,
                "every skipped cast is counted (SpeedGateDisabledByConfig)");
        }

        // 容差 1 时的边界：99 拒 / 100 放（与部署 0 形成对照，证明读的是配置而不是常量）。
        var oneMs = new GameServerConfig { AntihackBasicDelayToleranceByClass = [.. Enumerable.Repeat(1, 16)] };
        var oneManager = new AntiHackManager(oneMs, log: null!);
        using (ClientSession bot = Session(name: "bot3"))
        {
            Assert(oneManager.CheckAllowSendSkillAt(bot, 20, 1, 0, 10_000), "tolerance 1: seed");
            Assert(!oneManager.CheckAllowSendSkillAt(bot, 20, 1, 0, 10_000),
                "tolerance 1: same-millisecond repeat is rejected");
            Assert(oneManager.CheckAllowSendSkillAt(bot, 20, 1, 0, 10_001),
                "tolerance 1: +1ms passes exactly at the boundary");
        }

        // ================================================================
        //  表 5：配置漂移守护 —— 程序缺省 vs 部署件
        //
        //  两者**故意不同**：缺省是原生兜底 100ms，部署件显式写 0。
        //  这条断言不是验证代码，而是把「不要拿缺省当部署基线」钉进台架。
        // ================================================================
        var defaults = new GameServerConfig();
        Assert(defaults.AntihackOnMoveDistanceX == 15
            && defaults.AntihackOnMoveDistanceY == 15
            && defaults.AntihackMoveDistanceOnWalk == 3
            && defaults.AntihackMoveDistanceOnWalkTolerance == 2
            && defaults.AntihackOnTeleportDistanceX == 200
            && defaults.AntihackOnTeleportDistanceY == 200,
            "programmatic defaults mirror the native fallback limits (15/15/3/2/200/200)");
        Assert(defaults.AntihackBasicDelayToleranceByClass.Length == 16
            && defaults.AntihackBasicDelayToleranceByClass.All(v => v == 100),
            "programmatic CD fallback is 100ms for all 16 classes");
        Assert(deployed.AntihackBasicDelayToleranceByClass.All(v => v == 0),
            "deployed Common.dat sets every class tolerance to 0; do not smoke-test with the 100ms fallback");
        Assert(!ReferenceEquals(defaults.AntihackBasicDelayToleranceByClass,
                new GameServerConfig().AntihackBasicDelayToleranceByClass),
            "class tolerance tables are per-instance, not a shared static array");

        return checks;
    }
}
