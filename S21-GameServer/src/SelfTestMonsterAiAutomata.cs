namespace MuServer.GameServer;

/// <summary>
/// ★ G-09 自动机自测 —— 跑在<b>部署件</b>上（<c>Data/Monster/AI/*.txt</c>：Automata 210 /
/// Element 69 / Group 81 / Rule 0 / Unit 53 行）。
///
/// <para>这一刀接的是「五张 AI 表零消费者 + 八个 AI 对象字段从没人写」，所以判据必须落在
/// <b>状态真的会变</b> 与 <b>字段真的被写</b> 两件事上，而不是"类装配成功了"。</para>
/// </summary>
internal static class SelfTestMonsterAiAutomata
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("monster-ai-automata: " + message); }
        }

        var plane = MonsterDataPlane.Load(new GameServerConfig(), PathInfoFile(), null);
        Check(plane.Ai is not null, "MonsterAIAutomata/Unit/Group 三表必须装载成功");
        if (plane.Ai is null) { return checks; }

        // ① 绑定链：怪物种类 → MonsterAIGroup{StartAI} → MonsterAIUnit{Automata}。
        var automata = new MonsterAiAutomata(plane, new Random(11));
        Check(automata.HasData, "接线后 HasData=true");
        Check(!automata.TryBind(999_999, out _), "越界怪物号 ⇒ 绑不上（不是抛）");

        int bound = 0, boundAutomata = 0;
        for (int number = 0; number <= MonsterAiTables.MaxGroup; number++)
        {
            for (int guid = 0; guid <= MonsterAiTables.MaxGroupGuid; guid++)
            {
                if (!plane.Ai.TryGetGroup(number, guid, out MonsterAiGroupRow group)) { continue; }
                if (automata.TryBind(group.Monster, out MonsterAiAutomata.State state))
                {
                    bound++;
                    if (state.AutomataNumber > 0)
                    {
                        boundAutomata++;
                    }
                }
                else
                {
                    // 群组行存在但没绑到单元 ⇒ 也必须被承认是"没配 AI"，而不是绑成功了却号是 0。
                    Check(state.AutomataNumber == 0, "绑失败时不得留下半截自动机号");
                }
            }
        }
        Check(bound > 0, $"部署件里至少要有一只怪能沿链条绑上 AI（实得 {bound} 只）");
        Check(boundAutomata > 0, $"其中至少一只真拿到自动机号（实得 {boundAutomata}）");

        // ② 状态机真的推进，并且**极性对**：近处目标只能挑到型 1/6、远处只能型 2/6、无目标只能型 0/6。
        var runner = new MonsterAiAutomata(plane, new Random(2026));
        int transitionsWithTarget = 0, transitionsWithoutTarget = 0, states = 0, transitionsFar = 0;
        var nearPickedTypes = new List<int>();
        var noTargetPickedTypes = new List<int>();
        var farPickedTypes = new List<int>();
        for (int monster = 0; monster <= MonsterSkillTable.MaxMonster; monster++)
        {
            if (!runner.TryBind(monster, out MonsterAiAutomata.State probe)) { continue; }
            states++;
            long startMs = 1_000;
            for (int tick = 0; tick < 6; tick++)
            {
                // ★ 极性订正后：目标存在且<strong>近</strong>（1 ≤ AttackRange 6）⇒ 候选的是型 1（与 6），
                //   型 0 在此必须不候选（它的原式是「没有合法目标才候选」）、型 2 也不候选。
                if (probe.AutomataNumber > 0
                    && runner.Step(probe, 12345, 1, 6, in AutomataBlood.Empty, startMs)
                    == AutomataStep.Transitioned)
                {
                    transitionsWithTarget++;
                    nearPickedTypes.Add(runner.SelectedRow!.TransitionType);
                }
                startMs += 1000;
            }
            var cold = new MonsterAiAutomata(plane, new Random(2026));
            if (!cold.TryBind(monster, out MonsterAiAutomata.State empty)) { continue; }
            long coldMs = 1_000;
            for (int tick = 0; tick < 6; tick++)
            {
                // targetIndex = -1（无目标）⇒ 候选的只可能是型 0 或型 6；
                // 型 1/2 的原式在目标不合法时直接 goto LABEL_73（连掷点都不掷）。
                if (empty.AutomataNumber > 0
                    && cold.Step(empty, -1, int.MaxValue, 6, in AutomataBlood.Empty, coldMs)
                    == AutomataStep.Transitioned)
                {
                    transitionsWithoutTarget++;
                    noTargetPickedTypes.Add(cold.SelectedRow!.TransitionType);
                }
                coldMs += 1000;
            }
            var far = new MonsterAiAutomata(plane, new Random(7));
            if (far.TryBind(monster, out MonsterAiAutomata.State farState) && farState.AutomataNumber > 0
                && far.Step(farState, 12345, 99, 6, in AutomataBlood.Empty, 1_000) == AutomataStep.Transitioned)
            {
                transitionsFar++;
                farPickedTypes.Add(far.SelectedRow!.TransitionType);
            }
        }
        Check(states > 0, $"扫全表至少要绑到几只怪（实得 {states}）");
        Check(transitionsWithTarget > 0,
            $"目标在近处时必须真的发生状态转移（实得 {transitionsWithTarget} 次）"
            + " ⇒ 这一步不过，五张 AI 表就还是零消费");
        // ★ 这三条钉的是「极性」本身：每支的排除集就是伪码里那条 `goto LABEL_73` 的方向。
        //   为什么写成排除而不是包含：型 4/5 只看血量、与目标和距离无关，而这里喂的是
        //   AutomataBlood.Empty（Life=0）⇒ 4 的 `value>=0` 与 5 的 `0>=0` 都<strong>该</strong>候选，
        //   把它们算进「不该出现」反而是本仓自己读错原式。
        Check(nearPickedTypes.Count > 0 && !nearPickedTypes.Any(t => t is 0 or 2),
            $"目标在近处（d=1 < AttackRange=6）时，型 0（要「目标号不合法」才候选）与型 2"
            + $"（要 d>=range）都不该被选中；实得 {string.Join(",", nearPickedTypes.Distinct())}"
            + " —— 出现 0/2 就是把 LABEL_73/31 读反了");
        Check(farPickedTypes.Count > 0 && !farPickedTypes.Any(t => t is 0 or 1),
            $"目标在远处（d=99 ≥ AttackRange=6）时，型 1（d<=range 才候选）与型 0 都不该被选中；"
            + $"实得 {string.Join(",", farPickedTypes.Distinct())}");
        Check(transitionsWithoutTarget > 0,
            "★ 没有目标时<strong>也要</strong>能转移 —— 部署件里 53 条型 0（rate=100 ⇒ 必提交）的原式是"
            + "「目标号不合法才候选」，正是「无目标 ⇒ 走开/闲逛」。第一版把这条断言写成「一支都不许转」，"
            + $"因为那时把候选支当成了 LABEL_73；实得 {transitionsWithoutTarget} 次");
        Check(noTargetPickedTypes.Count > 0 && !noTargetPickedTypes.Any(t => t is 1 or 2),
            $"无目标时型 1/2 都不该被选中（原式在 `目标号 > 0x658F` 时直接 goto LABEL_73，连掷点都不掷）；"
            + $"实得 {string.Join(",", noTargetPickedTypes.Distinct())}");

        // ②乙 型 4/5 的浮点边界：走单行判据缝，钉成确定的数字（不靠整表优先级顺序碰运气）。
        var type4 = new MonsterAiAutomataRow(1, "t4", 0, 0, 1, 4, 100, -1, 2000, 1000);
        Check(MonsterAiAutomata.Judge(type4, -1, 99, 6, new AutomataBlood(1999.5f, 5000f, 0))
                == MonsterAiAutomata.AutomataJudgement.Candidate
            && MonsterAiAutomata.Judge(type4, -1, 99, 6, new AutomataBlood(2000.5f, 5000f, 0))
                == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 4 的原式是 `if ((float)value >= obj+252{Life}) goto LABEL_31` ⇒ value=2000 时"
            + "血量 1999.5 候选、2000.5 不候选（边界含等号，方向不能反）");
        var type5 = new MonsterAiAutomataRow(1, "t5", 0, 0, 1, 5, 100, -1, 40, 800);
        // (AddLife 100 + MaxLife 1000) × 40 ÷ 100 = 440 ⇒ 血量 ≤440 候选、>440 不候选。
        Check(MonsterAiAutomata.Judge(type5, -1, 99, 6, new AutomataBlood(440f, 1000f, 100))
                == MonsterAiAutomata.AutomataJudgement.Candidate
            && MonsterAiAutomata.Judge(type5, -1, 99, 6, new AutomataBlood(441f, 1000f, 100))
                == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 5 的原式是 `((obj+360{AddLife} + obj+256{MaxLife}) × value / 100.0f) >= obj+252{Life}`"
            + " ⇒ 1100×40/100=440，血量 440 候选、441 不候选");
        Check(MonsterAiAutomata.Judge(new MonsterAiAutomataRow(1, "t3", 0, 0, 1, 3, 100, -1, -1, 1000),
                -1, 99, 6, in AutomataBlood.Empty) == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 3 不在原版 switch 的 case 里 ⇒ 落 default：打 Unk 日志之后 goto LABEL_73（不候选、继续扫），"
            + "所以它是**已证的「不候选」**，不能记成未证");

        // ②丙 型 7/8：度量来自 20 槽观察表（播种 1000 / 效果脚本 value/10 累加）。
        //   判据走部署件真行（automata 1 / state 4 / priority 1 = "Avoid -> Attack" type 7 value 3000 rate 70）。
        Check(plane.Ai.TryGetAutomata(1, 4, 1, out MonsterAiAutomataRow deployedHate)
            && deployedHate.TransitionType == 7 && deployedHate.TransitionValue == 3000,
            "部署件 automata 1 的 Avoid 段 priority 1 必须是型 7 / value 3000（数据形状先钉住）");
        Check(MonsterAiAutomata.Judge(deployedHate, 12345, 1, 6, in AutomataBlood.Empty, 3000)
                == MonsterAiAutomata.AutomataJudgement.Candidate
            && MonsterAiAutomata.Judge(deployedHate, 12345, 1, 6, in AutomataBlood.Empty, 2999)
                == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 7 原式 `if (v30 < value) goto LABEL_73` ⇒ 度量 3000 候选、2999 不候选（边界含等号）");
        Check(MonsterAiAutomata.Judge(deployedHate, -1, 1, 6, in AutomataBlood.Empty, 3000)
                == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 7 目标号 > 0x658F 时先 `goto LABEL_73`（连槽都不查）⇒ 无目标必须不候选");
        var type8 = new MonsterAiAutomataRow(1, "t8", 0, 0, 1, 8, 100, -1, 1500, 1000);
        Check(MonsterAiAutomata.Judge(type8, 12345, 1, 6, in AutomataBlood.Empty, 1500)
                == MonsterAiAutomata.AutomataJudgement.Candidate
            && MonsterAiAutomata.Judge(type8, 12345, 1, 6, in AutomataBlood.Empty, 1501)
                == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 8 原式 `if (v33 <= value) goto LABEL_31` ⇒ 度量 1500 候选、1501 不候选");
        Check(MonsterAiAutomata.Judge(type8, 12345, 1, 6, in AutomataBlood.Empty)
                == MonsterAiAutomata.AutomataJudgement.Candidate,
            "型 8 找不到槽 ⇒ 度量取 -1，`-1 <= value` 恒成立 ⇒ 候选（原版反向开关的一半）");

        // ②丁 型 0xC：sub_1403D5E30 选「附近受伤同伴怪」（部署件 automata 14 的 Help 段就是它）。
        var type12 = new MonsterAiAutomataRow(14, "t12", 2, 0, 5, 12, 80, -1, 60, 1000);
        var wounded = new List<AutomataAlly>
        {
            new(23001, 0, 12, 10, 100, true, 2, 500f, 1000f, 0),
        };
        var healthy = new List<AutomataAlly>
        {
            new(23001, 0, 12, 10, 100, true, 2, 700f, 1000f, 0),
        };
        var moving = new List<AutomataAlly>
        {
            new(23001, 0, 12, 10, 100, true, 1, 500f, 1000f, 0),
        };
        var farAlly = new List<AutomataAlly>
        {
            new(23001, 0, 16, 10, 100, true, 2, 500f, 1000f, 0),
        };
        var senses = new AutomataSenses(23000, 100, 0, 10, 10, 3, wounded);
        Check(MonsterAiAutomata.Judge(type12, -1, 99, 6, in AutomataBlood.Empty, -1, senses)
                == MonsterAiAutomata.AutomataJudgement.Candidate,
            "型 0xC：同伴 50% 血 < value 60 ⇒ 候选");
        Check(MonsterAiAutomata.Judge(type12, -1, 99, 6, in AutomataBlood.Empty, -1,
                senses with { Allies = healthy }) == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 0xC：同伴 70% 血 ≥ value 60 ⇒ 不候选");
        Check(MonsterAiAutomata.Judge(type12, -1, 99, 6, in AutomataBlood.Empty, -1,
                senses with { Allies = moving }) == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 0xC：目标怪 +540 不是 2（未就绪/已死）⇒ 不候选");
        Check(MonsterAiAutomata.Judge(type12, -1, 99, 6, in AutomataBlood.Empty, -1,
                senses with { Allies = farAlly }) == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 0xC：`sub_1404A8AD0 < 6` 是严格小于 ⇒ 距离 6 不候选");
        Check(MonsterAiAutomata.Judge(type12, -1, 99, 6, in AutomataBlood.Empty, -1,
                senses with { SelfClass = 524 }) == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 0xC：自身类号 524..528 走原式 `(u16)(class-524) > 4` 之外 ⇒ 不参战");
        Check(MonsterAiAutomata.Judge(type12, -1, 99, 6, in AutomataBlood.Empty)
                == MonsterAiAutomata.AutomataJudgement.NotCandidate,
            "型 0xC 没有同批怪快照 ⇒ 无可扫对象 ⇒ 不候选");
        Check(MonsterAiAutomata.Judge(new MonsterAiAutomataRow(1, "t10", 0, 0, 1, 10, 100, -1, 0, 1000),
                -1, 99, 6, in AutomataBlood.Empty) == MonsterAiAutomata.AutomataJudgement.Unproven,
            "型 0xA/0xB 依赖运行期群组实例表（本仓无写者、部署件 0 行）⇒ 继续记未证");

        // ②戊 20 槽观察表：视口加边播种 1000、离屏清槽、同一玩家不重复占槽。
        var watcher = new MonsterAiAutomata(plane, new Random(9));
        var watchState = new MonsterAiAutomata.State();
        var watchStats = new PveStats(GameObject.ObjectTypeUser, 1, new Dictionary<int, int>(), 0);
        var near = new MonsterPlayer(23000, new object(), 0, 12, 10, 0, true, watchStats);
        var outOfView = new MonsterPlayer(23001, new object(), 0, 90, 90, 0, true, watchStats);
        watcher.Observe(watchState, [near, outOfView], 0, 10, 10, 12);
        Check(MonsterAiAutomata.MetricFor(watchState, 23000) == MonsterAiAutomata.ObservationSeedMetric
            && MonsterAiAutomata.MetricFor(watchState, 23001) == -1,
            "视口加边只播种视距内的玩家，度量 = 1000（sub_1404B5420）");
        watcher.Observe(watchState, [near], 0, 10, 10, 12);
        Check(watcher.ObservationsSeeded == 1
            && MonsterAiAutomata.MetricFor(watchState, 23000) == MonsterAiAutomata.ObservationSeedMetric,
            "同一玩家第二次进观察时不得重复占槽、不得重置度量");
        watcher.Observe(watchState, [near with { X = 90, Y = 90 }], 0, 10, 10, 12);
        Check(watcher.ObservationsCleared == 1
            && MonsterAiAutomata.MetricFor(watchState, 23000) == -1,
            "离开视距 ⇒ 清槽（sub_1404B5BF0 的离屏清槽）");

        // ③ 节拍：同一只怪在一拍内不得连转两次（DelayTime 没到就得 Waited）。
        var cadence = new MonsterAiAutomata(plane, new Random(5));
        int cadenceMonster = -1;
        for (int monster = 0; monster <= MonsterSkillTable.MaxMonster; monster++)
        {
            if (cadence.TryBind(monster, out MonsterAiAutomata.State s) && s.AutomataNumber > 0)
            {
                cadenceMonster = monster;
                break;
            }
        }
        Check(cadenceMonster >= 0, "取一只可测节拍的怪");
        if (cadenceMonster >= 0)
        {
            cadence.TryBind(cadenceMonster, out MonsterAiAutomata.State ticking);
            AutomataStep first = cadence.Step(ticking, 12345, 1, 6, in AutomataBlood.Empty, 10_000);
            AutomataStep second = cadence.Step(ticking, 12345, 1, 6, in AutomataBlood.Empty, 10_001);
            Check(first == AutomataStep.Transitioned,
                $"节拍门初始不该拦住第一拍（obj+3756 还没被写过 ⇒ 原版 `tick - 3752 >= 3756` 恒过），"
                + $"第一拍实得 {first}");
            Check(second == AutomataStep.Waited,
                $"节拍没到 ⇒ 必须 Waited（第一拍 {first}，delay={ticking.DelayMs}ms，实得第二拍 {second}）");
            Check(ticking.DelayMs > 0, "DelayTime 必须落到状态上（部署件常见 1000ms）");
        }

        // ④ State settle：sub_1403EF9A0 在 2000ms 后把出战 State 1 的怪推成 2（0xC 的目标门）。
        using (var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-monster-ai-ai-ready")))
        {
            var objects = new GameObjectTable(new ClientListener(new GameServerConfig(), log, new HeadCensus()));
            var definition = new MonsterDefinition(349, 1, 100, 0, 0,
                new Dictionary<string, int> { ["AttackRange"] = 6, ["ViewRange"] = 12, ["MoveSpeed"] = 100 }, 100);
            var spawn = new MonsterSpawn(349, GameObject.ObjectTypeMonster, 0, 0, 10, 10, 10, 10, 0, 1, 0, 0);
            using var world = new MonsterWorld(objects,
                new Dictionary<int, MonsterDefinition> { [349] = definition }, [spawn], (_, _, _) => true);
            world.Tick(1_000);
            GameObject entity = objects.NonPlayerSnapshot().Single();
            Check(MonsterProtocol.Read(entity, "State") == 1, "刚出世的怪必须是 State 1（gObjSetMonster）");
            world.Tick(1_000 + MonsterWorld.AiReadyDelayMs - 1);
            Check(MonsterProtocol.Read(entity, "State") == 1, "未到 2000ms 不得提前就绪");
            world.Tick(1_000 + MonsterWorld.AiReadyDelayMs);
            Check(MonsterProtocol.Read(entity, "State") == 2,
                "2000ms 后必须转 State 2（sub_1403EF9A0）；不转则型 0xC 的目标门永远打不开");
        }

        // ⑤ ★ 接缝：MonsterWorld 真的把八个字段写上了，而且状态会随拍变化。
        using (var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-monster-ai-seam")))
        {
            var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
            var objects = new GameObjectTable(listener);
            int written = 0, transitions = 0;
            for (int monster = 0; monster <= MonsterSkillTable.MaxMonster && written < 12; monster++)
            {
                var definition = new MonsterDefinition(monster, 1, 100, 0, 0,
                    new Dictionary<string, int> { ["AttackRange"] = 6, ["ViewRange"] = 12, ["MoveSpeed"] = 100 }, 100);
                var spawn = new MonsterSpawn(monster, GameObject.ObjectTypeMonster, 0, 0, 10, 10, 10, 10, 0, 1, 0, 0);
                // 部署面上有一批种类是「活动/特殊怪，必须自带控制器」（MonsterWorld.SupportsOrdinaryRegen
                // 直接拒建）。那不是本测要问的问题 ⇒ 跳过，不把它算成 AI 失败。
                MonsterWorld? world = null;
                try
                {
                    world = new MonsterWorld(objects,
                        new Dictionary<int, MonsterDefinition> { [monster] = definition }, [spawn],
                        (_, _, _) => true, new Random(3));
                }
                catch (InvalidDataException) { continue; }
                using (world)
                {
                    var ai = new MonsterAiAutomata(plane, new Random(3));
                    world.Ai = ai;
                    world.Tick(0);
                    GameObject entity = objects.NonPlayerSnapshot().Single();
                    var stats = new PveStats(GameObject.ObjectTypeUser, 1, new Dictionary<int, int>(), 0);
                    var player = new MonsterPlayer(23000, new object(), 0, 12, 10, 0, true, stats);
                    world.TickAi(10, [player]);
                    int state1 = MonsterProtocol.Read(entity, "CurrentAIState");
                    world.TickAi(11_000, [player]);
                    int state2 = MonsterProtocol.Read(entity, "CurrentAIState");

                    // 八个字段必须真的被写过（哪怕值是 0）—— "登记了没人写" 和 "写过且是 0" 是两件事。
                    if (MonsterProtocol.Read(entity, "BasicAI") != 0 || MonsterProtocol.Read(entity, "GroupNumber") != 0)
                    {
                        written++;
                    }

                    // ★ 判据落在「运行器自己承认转移过」+「写进对象的 state 与之一致」，
                    //   而不是「两拍之间必须看到变化」—— 状态机完全可能在第一拍就走到这一场的终态、
                    //   第二停在原地，那是**正确行为**；拿「两拍必须不同」当判据会把对的代码判成错的。
                    if (ai.Transitions > 0)
                    {
                        transitions++;
                        Check(state2 == ai.LastState,
                            $"运行器停在状态 {ai.LastState}，对象上写的却是 {state2}"
                            + " ⇒ 状态推进没落到对象上（接缝断在最后一公里）");
                    }
                    if (MonsterProtocol.Read(entity, "LastAutomataDelay") < 0)
                    {
                        Check(false, "AI 字段不得写成负数节拍");
                    }
                }
            }
            Check(written > 0,
                $"Tick 之后 MonsterAIGroup/Unit 绑上的怪必须真的被写进 BasicAI/GroupNumber（实得 {written} 只）");
            Check(transitions > 0,
                $"在真实 TickAi 循环里必须至少有一只怪被状态机推进过（实得 {transitions} 只）"
                + " ⇒ 这才叫状态机在跑，而不是把 0 写了两遍");
        }

        // Executor rejection must preserve state while consuming the selected row's cadence.
        var rejected = new MonsterAiAutomata(plane, new Random(3));
        Check(rejected.TryBind(349, out var rejectedState), "deployed Balgass AI must bind");
        int executions = 0;
        var rejectedResult = rejected.Step(rejectedState, 23000, 1, 6,
            new AutomataBlood(100, 100, 0), 2000, row => { executions++; return false; });
        Check(rejectedResult == AutomataStep.Held && rejectedState.CurrentState == 0
            && rejected.Transitions == 0 && executions == 1, "failed element must not commit next state");
        Check(rejected.SelectedRow is not null && rejectedState.NextRuntimeMs > 2000,
            "failed element still consumes automata cadence");
        Check(rejected.Step(rejectedState, 23000, 1, 6, new AutomataBlood(100, 100, 0), 2001)
            == AutomataStep.Waited && rejected.SelectedRow is null, "wait must clear stale selected row");

        using (var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-ai-actions")))
        {
            var objects = new GameObjectTable(new ClientListener(new GameServerConfig(), log, new HeadCensus()));
            var definition = new MonsterDefinition(349, 1, 100, 0, 0,
                new Dictionary<string, int> { ["AttackRange"] = 1, ["ViewRange"] = 20, ["MoveSpeed"] = 100 }, 100);
            var spawn = new MonsterSpawn(349, GameObject.ObjectTypeMonster, 0, 0, 10, 10, 10, 10, 0, 1, 0, 0);
            using var world = new MonsterWorld(objects,
                new Dictionary<int, MonsterDefinition> { [349] = definition }, [spawn], (_, _, _) => true);
            world.Ai = new MonsterAiAutomata(plane, new Random(3));
            world.Tick(0);
            var entity = objects.NonPlayerSnapshot().Single();
            var player = new MonsterPlayer(23000, new object(), 0, 5, 10, 0, true,
                new PveStats(GameObject.ObjectTypeUser, 1, new Dictionary<int, int>(), 0));
            world.TickAi(2000, [player]);
            var events = world.DrainEvents();
            Check(events.OfType<MonsterMoved>().Any(), "type12 must actually enqueue movement");
            Check(MonsterProtocol.Read(entity, "X") > 10,
                "type12 must move toward table X=121, not chase player at X=5");
            Check(!events.OfType<MonsterAttack>().Any(), "movement element must not attack");
            int x = MonsterProtocol.Read(entity, "X");
            world.TickAi(2001, [player]);
            Check(world.DrainEvents().Count == 0 && MonsterProtocol.Read(entity, "X") == x,
                "automata wait must not fall through to ordinary movement");
            Check(MonsterProtocol.Read(entity, "LastAIRunTime") == 2000,
                "successful executor stamps unit runtime");
            Check(MonsterProtocol.Read(entity, "CurrentAI") == 4,
                "CurrentAI stores unit index, not automata number");
            string pathFile = Path.GetTempFileName();
            try
            {
                int y = MonsterProtocol.Read(entity, "Y");
                File.WriteAllText(pathFile, $"2\n0 0 {x} {y + 5}\nend\n");
                world.AiMovePaths = MovePathTable.Parse(pathFile);
                world.TickAi(4000, [player]);
                Check(MonsterProtocol.Read(entity, "X") <= x && MonsterProtocol.Read(entity, "Y") > y,
                    "type12 must consume nearby map waypoint instead of walking directly to final goal");
            }
            finally { File.Delete(pathFile); }
        }

        return checks;
    }

    private static string PathInfoFile()
    {
        string candidate = Path.Combine(AppContext.BaseDirectory, "Data", "GameServerInfo - PathInfo.dat");
        return File.Exists(candidate) ? candidate : "Data/GameServerInfo - PathInfo.dat";
    }
}
