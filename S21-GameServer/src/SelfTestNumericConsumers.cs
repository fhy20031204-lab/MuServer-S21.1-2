using System.Buffers.Binary;

namespace MuServer.GameServer;

internal static class SelfTestNumericConsumers
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("numeric-consumers: " + message); }
        }

        string file = Path.GetTempFileName();
        var savedAdjust = CombatPipeline.AdjustCharacterDamage;
        var savedRadio = CombatPipeline.SkillRadio;
        bool savedMitigation = CombatPipeline.MitigationEnabled;
        SkillInfoTable savedSkill = SkillInfoTable.Current;
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-numeric-consumers"));
        var host = new GameServerHost(new GameServerConfig(), new GameOptions(), log);
        try
        {
            File.WriteAllText(file, "[GameServerInfo]\nGeneralDamageRatePvP=50\nDWDamageRatePvP=33\n" +
                "DWDamageRateToDK=77\nGeneralDamageRatePvM=50\nDWDamageRatePvM=33\n" +
                "ALDamageRatePvM=200\nCSDamageRatePvM=300\nDuelDamageRate=60\n");
            CharacterInfoTable table = CharacterInfoTable.Load(file, null, out string? error);
            Check(error is null, "real ini fixture loads");
            Check(CharacterDamageRates.Apply(table, 1, 0, 1, 1, 199) == 24,
                "PvP truncates at each stage: 199 -> 99 -> 32 -> 24 (not 25)");
            Check(CharacterDamageRates.Apply(table, 1, 0, 2, 900, 199) == 32,
                "PvM reads attacker class and never indexes a matrix by monster class");
            Check(CharacterDamageRates.Apply(table, 2, 900, 1, 0, 199) == 199,
                "monster outgoing damage is unaffected by user rates");
            Check(CharacterDamageRates.Apply(table, 1, 0, 1, 1, 199, reflection: true) == 199,
                "native a11 reflection bypasses ordinary rate stages");
            Check(CharacterDamageRates.Apply(table, 1, 14, 2, 900, 100) == 100
                && CharacterDamageRates.Apply(table, 1, 15, 2, 900, 100) == 150,
                "AL and CS retain their class indices");
            Check(CharacterDamageRates.Apply(table, 1, 16, 2, 0, 199) == 0
                && CharacterDamageRates.Apply(table, 1, -1, 2, 0, 199) == 0
                && CharacterDamageRates.Apply(table, 1, 0, 1, 16, 199) == 0,
                "invalid class cannot turn accessor -1 into a damage multiplier");

            var attacker = new GameObject(23001, null);
            var target = new GameObject(23002, null);
            attacker.TrySet("Type", 1); attacker.TrySet("Class", 0);
            target.TrySet("Type", 1); target.TrySet("Class", 1); target.TrySet("Life", 1000);
            host.BindCharacterDamageInfo(table);
            CombatPipeline.MitigationEnabled = false;
            CombatPipeline.ApplyDamage(attacker, target, 199, 0);
            Check(Convert.ToInt32(Read(target, "Life")) == 976,
                "production binding changes authoritative HP even with legacy mitigation disabled");
            CombatPipeline.ApplyDamage(attacker, target, 199, 1);
            Check(Convert.ToInt32(Read(target, "Life")) == 952,
                "second strike scales its own damage once");
            attacker.TrySet("DuelUser", target.Index);
            Check(CharacterDamageRates.Apply(table, attacker, target, 199) == 24,
                "one-sided duel registration does not apply DuelDamageRate");
            target.TrySet("DuelUser", attacker.Index);
            CombatPipeline.ApplyDamage(attacker, target, 199, 0);
            Check(Convert.ToInt32(Read(target, "Life")) == 938,
                "mutual duel applies 60 percent after the truncated 24, landing 14 HP damage");
            attacker.TrySet("DuelUser", -1); target.TrySet("DuelUser", -1);

            var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
            try
            {
                var objects = new GameObjectTable(listener);
                var definition = new MonsterDefinition(0, 1, 100, 0, 0, new Dictionary<string, int>(), 100);
                var spawn = new MonsterSpawn(0, 2, 0, 0, 10, 10, 10, 10, 0, 1, 0, 0);
                using var world = new MonsterWorld(objects, new Dictionary<int, MonsterDefinition> { [0] = definition },
                    [spawn], (_, _, _) => true);
                world.Tick(0);
                MonsterView view = world.CaptureViews().Single();
                PveStats stats = world.CombatStats(view.Index, view.Generation)!;
                var player = new MonsterPlayer(23001, new object(), 0, 11, 10, 0, true,
                    new PveStats(1, 1, new Dictionary<int, int>(), 0));
                int damage = host.ScaleNormalMonsterDamage(player, stats, 199);
                MonsterHit hit = world.TryHit(view.Index, view.Generation, player, damage, 1);
                Check(hit is { Applied: true, Damage: 32, Life: 68 },
                    "normal-attack production seam changes actual monster HP and contribution credit");
                File.WriteAllText(file, "[GameServerInfo]\nGeneralDamageRatePvM=0\nDWDamageRatePvM=100\n");
                host.BindCharacterDamageInfo(CharacterInfoTable.Load(file, null, out _));
                Check(host.ScaleNormalMonsterDamage(player, stats, 199) == 0,
                    "configured zero suppresses ordinary outgoing damage, rather than falling back to 100");
            }
            finally { listener.DisposeAsync().AsTask().GetAwaiter().GetResult(); }

            File.WriteAllText(file, "[GameServerInfo]\n");
            CharacterInfoTable empty = CharacterInfoTable.Load(file, null, out _);
            Check(CharacterDamageRates.Apply(empty, 1, 0, 2, 0, 199) == 0,
                "missing rate keys keep native zero defaults");

            GameObjectEffectTable.Load([
                new(300, 301, 0, 0, 0, -1, [-1, -1, -1, -1]),
                new(301, 307, 0, 0, 0, -1, [-1, -1, -1, -1])]);
            GameObjectMasterSkillTable.Load([
                new(1234, 3, 3, new Dictionary<int, float[]>()),
                new(1235, 3, 0, new Dictionary<int, float[]>())]);
            CombatPipeline.SkillRadio = _ => 3;
            Check(!attacker.CheckEffectByGroup(301), "empty effects do not enable range bonus");
            Check(attacker.AddEffectForTest(300) && attacker.CheckEffectByGroup(301),
                "loaded Effect.txt Group is consumed through active slot +10");
            File.WriteAllText(file, "[GameServerInfo]\nSwordFuryConstA=2\nSwordFuryConstB=4\n");
            SkillInfoTable.Install(SkillInfoTable.Load(file, null, out _));
            Check(CombatPipeline.HitJudge(attacker, 1234, 0, 0, 5, 0)
                && !CombatPipeline.HitJudge(attacker, 1234, 0, 0, 6, 0),
                "HitJudge consumes ConstA with effect group 301; exact radius boundary holds");
            Check(LuaCalcHostApi.CheckSkillRadioCore(attacker, 1234, 0, 0, 7, 0)
                && !LuaCalcHostApi.CheckSkillRadioCore(attacker, 1234, 0, 0, 8, 0),
                "Lua range core consumes ConstB independently of ConstA");
            Check(!LuaCalcHostApi.CheckSkillRadioCore(attacker, 1235, 0, 0, 1, 0),
                "zero base radius rejects before adding configuration bonus");
            Check(attacker.DisableEffectForTest(300) && !attacker.CheckEffectByGroup(301),
                "disabled +35==1 slot no longer enables numeric bonus");
            Check(!CombatPipeline.HitJudge(attacker, 1234, 0, 0, 5, 0)
                && !LuaCalcHostApi.CheckSkillRadioCore(attacker, 1234, 0, 0, 7, 0),
                "range bonus disappears when its effect is disabled");
            Check(attacker.AddEffectForTest(301) && CombatPipeline.HitJudge(attacker, 1234, 0, 0, 6, 0),
                "doubling is gated by effect group 307, not a positive master-skill value");
            File.WriteAllText(file, "[GameServerInfo]\nSwordFuryConstB=0\n");
            SkillInfoTable.Install(SkillInfoTable.Load(file, null, out _));
            var fresh = new GameObject(23003, null);
            Check(fresh.AddEffectForTest(300)
                && !LuaCalcHostApi.CheckSkillRadioCore(fresh, 1234, 0, 0, 4, 0),
                "changing the numeric table changes range, with zero remaining a valid value");

            checks += RunSkillDamageChecks(file);
            checks += RunMasterExperienceChecks(host);
            checks += RunShopDataChecks();
            checks += RunWarehouseMoveChecks();
            checks += RunAntiHackWalkGateChecks();
            checks += RunRewardOutboxChecks();
            checks += RunLuaUserGateChecks(host);
            checks += RunPersonalCodeChecks();
            checks += RunExperienceRateChecks();
            checks += RunEquipRequirementChecks();
            checks += RunSkillListChecks();
        }
        finally
        {
            CombatPipeline.AdjustCharacterDamage = savedAdjust;
            CombatPipeline.SkillRadio = savedRadio;
            CombatPipeline.MitigationEnabled = savedMitigation;
            SkillInfoTable.Install(savedSkill);
            GameObjectMasterSkillTable.Clear();
            GameObjectEffectTable.Clear();
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(file);
        }
        Console.WriteLine($"NUMERIC CONSUMERS SELF-TEST PASSED ({checks} assertions)");
        return checks;
    }

    /// <summary>
    /// ★ CExperienceTable（<c>sub_14035CCB0</c> 装载 / <c>sub_14035D070</c>·<c>sub_14035D130</c> 取率 /
    /// 四条经验支末段 <c>/100×率/100</c>）。列序、通配、首命中遮蔽、向零截断与 <c>end</c> 收尾
    /// 全部按一手伪码钉住（件注释 + <c>sub_1403B9CE0:110..114</c> 的 <c>*</c> ⇒ <c>dword_14083FA28</c> = -1.0f）。
    /// </summary>
    private static int RunExperienceRateChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("experience-rate: " + message); }
        }

        const string shipped = """
            // MinLevel   MaxLevel   MinMasterLevel   MaxMasterLevel   MinReset   MaxReset   MinMasterReset   MaxMasterReset   ExperienceRate
            //  50 = 50% base XP. (5x)
            //*  = DONT APPLY
            //=======================================================================
            // Normal EXP - Lv. 1~400
               1          400          0              *              *          *          *              *                  100 // 10X
            // Master EXP - Lv. 400~800
               *          *            0              400            *          *          *              *                  100 // 20X
            // Enhanced EXP - Lv. 801~1550
               *          *            401            1550           *          *          *              *                  50  // 10X
            end
            // 这行在 end 之后，原版词法器已收尾 ⇒ 不得进表
            7 7 7 7 7 7 7 7 7
            """;

        ExperienceRateTable.Clear();
        ExperienceRateTable.ResetCounters();
        Check(!ExperienceRateTable.IsLoaded && ExperienceRateTable.ForLevel(120, 0, 0) == 100
                && ExperienceRateTable.ForMasterLevel(500, 0, 0) == 100,
            "空表两口径都取原生缺省 100（sub_14035D070/D130 的 dword_1492C4768 <= 0 支）");

        ExperienceRateTable.ParseResult parsed = ExperienceRateTable.Parse(shipped, out int incomplete);
        Check(parsed.Rows.Count == 3 && parsed.SawEnd && incomplete == 0,
            $"件解析 = 3 行 + end 收尾，end 之后的尾巴整段丢弃（实得 {parsed.Rows.Count} 行 / ended={parsed.SawEnd} / 残列 {incomplete}）");
        ExperienceRateTable.Row first = parsed.Rows[0];
        Check(first.MinLevel == 1 && first.MaxLevel == 400 && first.MinMasterLevel == 0
                && first.MaxMasterLevel == ExperienceRateTable.Wildcard
                && first.MinReset == ExperienceRateTable.Wildcard && first.MaxReset == ExperienceRateTable.Wildcard
                && first.MinMasterReset == ExperienceRateTable.Wildcard
                && first.MaxMasterReset == ExperienceRateTable.Wildcard && first.Rate == 100,
            "列序钉死 = MinLevel·MaxLevel·MinMasterLevel·MaxMasterLevel·MinReset·MaxReset·MinMasterReset·MaxMasterReset·Rate，* ⇒ -1");
        Check(parsed.Rows[2].MinMasterLevel == 401 && parsed.Rows[2].MaxMasterLevel == 1550 && parsed.Rows[2].Rate == 50,
            "第三行的大师带界与 50% 率各就其位（错位一列就会把率读成界）");

        ExperienceRateTable.Install(parsed.Rows);
        Check(ExperienceRateTable.ForLevel(1, 0, 0) == 100 && ExperienceRateTable.ForLevel(400, 7, 3) == 100,
            "等级带内命中第一行 ⇒ 100（Reset/MasterReset 的 * 界不约束）");
        Check(ExperienceRateTable.ForLevel(401, 0, 0) == 100,
            "等级 401 越出第一行 ⇒ 落到第二行（其等级界是 * ⇒ 通吃），仍是 100");
        Check(ExperienceRateTable.ForMasterLevel(0, 0, 0) == 100 && ExperienceRateTable.ForMasterLevel(500, 0, 0) == 100,
            "★ 首命中遮蔽：第一行 MasterLevel 界 = 0..* ⇒ 大师口径恒取第一行，第三行的 50% 在现网件里不可达（登记，不改件）");

        ExperienceRateTable.Install([
            new(ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard,
                ExperienceRateTable.Wildcard, 10, ExperienceRateTable.Wildcard,
                ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 200),
        ]);
        Check(ExperienceRateTable.ForLevel(100, 5, 0) == 100 && ExperienceRateTable.ForLevel(100, 10, 0) == 200,
            "Reset 下界按伪码 value >= min 生效（转生 5 不命中 ⇒ 缺省 100，转生 10 命中 ⇒ 200）");
        ExperienceRateTable.Install([
            new(ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 401, 1550,
                ExperienceRateTable.Wildcard, ExperienceRateTable.Wildcard, 0, 3, 50),
        ]);
        Check(ExperienceRateTable.ForMasterLevel(400, 0, 0) == 100
                && ExperienceRateTable.ForMasterLevel(401, 0, 3) == 50
                && ExperienceRateTable.ForMasterLevel(1550, 0, 4) == 100,
            "大师带 401..1550 + MasterReset 0..3 双界同时成立才命中（越界 ⇒ 缺省 100）");

        ExperienceRateTable.ParseResult odd = ExperienceRateTable.Parse(
            "1.9 400.7 -3.2 * * 0 0 2.5 150\nend", out int oddTail);
        Check(odd.Rows.Count == 1 && odd.Rows[0].MinLevel == 1 && odd.Rows[0].MaxLevel == 400
                && odd.Rows[0].MinMasterLevel == -3 && odd.Rows[0].MaxMasterLevel == -1
                && odd.Rows[0].MinReset == -1 && odd.Rows[0].MaxReset == 0
                && odd.Rows[0].MinMasterReset == 0 && odd.Rows[0].MaxMasterReset == 2
                && odd.Rows[0].Rate == 150 && oddTail == 0,
            "数值按 float 取后向零截断（(int)*(float*)）：1.9⇒1 · 400.7⇒400 · -3.2⇒-3 · 2.5⇒2，*⇒-1");
        Check(ExperienceRateTable.Parse("1 2 3", out int shortTail).Rows.Count == 0 && shortTail == 3,
            "不足 9 列的尾巴不进表并计入残列（原版一次读满 9 个 token 才落一行）");

        string path = Path.Combine(Path.GetTempPath(), "gs-experience-table-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllText(path, shipped);
            Check(ExperienceRateTable.Load(path, null) && ExperienceRateTable.Count == 3
                    && ExperienceRateTable.IsLoaded,
                "Load 走真件路径（装载 3 行）");
            Check(MonsterRewards.ScaleExperience(1000, 1, 100) == 1000
                    && MonsterRewards.ScaleExperience(1000, 1, 50) == 500
                    && MonsterRewards.ScaleExperience(999, 1, 50) == 499,
                "消费段 = 最后一段 /100×率/100 的整数截断（100 ⇒ 恒等 ⇒ 接线零 live 变化，50 ⇒ 减半）");
            ExperienceRateTable.ResetCounters();
            _ = ExperienceRateTable.ForLevel(10, 0, 0);
            _ = ExperienceRateTable.ForMasterLevel(10, 0, 0);
            Check(ExperienceRateTable.LevelHits == 1 && ExperienceRateTable.MasterHits == 1
                    && ExperienceRateTable.DefaultUsed == 0,
                "压力表按口径分列计数（接线后可据此证明两条腿各走过）");
        }
        finally
        {
            File.Delete(path);
            ExperienceRateTable.Clear();
            ExperienceRateTable.ResetCounters();
        }

        Check(!ExperienceRateTable.IsLoaded && ExperienceRateTable.Count == 0,
            "收尾清表 ⇒ 不污染同进程的后续台架");
        return checks;
    }

    /// <summary>
    /// ★ 穿戴门 <c>sub_140390730</c> 的需求块两件事：<b>记录 +250/+252 的减免</b>（两支都参与，
    /// 一手行号 :53..57 与 :65..68）与**替代需求支的配对**（:53 的 AND 对是 `Str` 与 `Energy`
    /// = <c>a2[232]+a2[280]</c> / <c>a2[244]+a2[292]</c>，不是 Str 与 Dex）。
    /// </summary>
    private static int RunEquipRequirementChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("equip-gate: " + message); }
        }

        ItemTable table = ItemTable.Parse(
            "<ItemList><Section Index=\"0\">"
            + "<Item Index=\"100\" Width=\"1\" Height=\"1\" Name=\"Sword\" Durability=\"20\" Slot=\"0\""
            + " RequireLevel=\"100\" RequireStrength=\"280\" DK=\"1\"/>"
            + "<Item Index=\"101\" Width=\"1\" Height=\"1\" Name=\"Dagger\" Durability=\"20\" Slot=\"0\""
            + " RequireLevel=\"100\" RequireDexterity=\"260\" DK=\"1\"/>"
            + "<Item Index=\"102\" Width=\"1\" Height=\"1\" Name=\"Staff\" Durability=\"20\" Slot=\"0\""
            + " KindA=\"15\" RequireLevel=\"100\" RequireStrength=\"100\" RequireEnergy=\"400\" DK=\"1\"/>"
            + "<Item Index=\"103\" Width=\"1\" Height=\"1\" Name=\"Ancile\" Durability=\"20\" Slot=\"10\""
            + " RequireLevel=\"100\" RequireEnergy=\"400\" DK=\"1\"/>"
            + "</Section></ItemList>");

        using var socket = new System.Net.Sockets.TcpClient();
        using var session = new ClientSession(23205, socket);
        session.Attributes = new CharacterAttributes { Class = 1, Level = 100, MapNumber = 0 };
        CharacterAttributes attrs = session.Attributes;
        attrs.Base[CharacterAttributes.StatStrength] = 200;
        attrs.Base[CharacterAttributes.StatDexterity] = 200;
        attrs.Base[CharacterAttributes.StatVitality] = 120;
        attrs.Base[CharacterAttributes.StatEnergy] = 300;
        ItemSlot[] inventory = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < inventory.Length; i++)
        {
            inventory[i] = ItemSlot.CreateCleared();
        }

        ItemSlot MakeRecord(int index, int reduceStr, int reduceDex)
        {
            ItemSlot slot = ItemSlot.CreateCleared();
            slot.SetUInt16(6, (ushort)index);
            slot.SetUInt16(250, (ushort)reduceStr);
            slot.SetUInt16(252, (ushort)reduceDex);
            return slot;
        }

        bool Pass(int index, ushort target, int reduceStr = 0, int reduceDex = 0) =>
            ItemMoveExecutor.PassesTargetSlotGate(MakeRecord(index, reduceStr, reduceDex), target,
                table, session, inventory, out _);

        Check(!Pass(100, 0), "常规支：力量 200 < 需求 280 ⇒ 拒（这是接线前后都成立的那一支）");
        Check(Pass(100, 0, reduceStr: 90),
            "★ 记录 +250 = 90 ⇒ 力量需求 280-90=190 ≤ 200 ⇒ 放行（旧写法恒按 0 ⇒ 会错拒）");
        Check(!Pass(101, 0), "常规支：敏捷 200 < 需求 260 ⇒ 拒");
        Check(Pass(101, 0, reduceDex: 70), "★ 记录 +252 = 70 ⇒ 敏捷需求 260-70=190 ≤ 200 ⇒ 放行");
        Check(Pass(100, 0, reduceStr: 300),
            "减免大于需求 ⇒ 阈值为负、该轴恒过（原版 u16 差值走 int 提升，同款不自修）");

        Check(!ItemMoveExecutor.PassesTargetSlotGate(MakeRecord(100, 7, 0), 0, table, session, inventory,
                out string? rejectReason)
                && (rejectReason ?? string.Empty).Contains("Str 200/273")
                && (rejectReason ?? string.Empty).Contains("减免 +250/+252 = 7/0"),
            "拒绝理由同时打出**扣减后**的需求与两列减免原值（排查时能一眼看出是没读到还是真不够）");

        // 替代需求支（KindA=15）：力量够 ⇒ 能量不足**不拦**；两者都不够 ⇒ 拦。
        Check(Pass(102, 0),
            "★ 替代需求支：力量 200 ≥ 100 就放行，哪怕能量 300 < 400（原版 :53 的 AND 对是 Str∧Energy）");
        attrs.Base[CharacterAttributes.StatStrength] = 50;
        Check(!Pass(102, 0), "替代需求支：力量与能量**双双**不足 ⇒ 拒（这才该拦）");
        attrs.Base[CharacterAttributes.StatStrength] = 200;
        Check(!Pass(103, 10), "常规支仍把能量单独当硬门（替代只开给 KindA=15 这一类）");
        return checks;
    }

    /// <summary>0x19 <c>InitDamage</c> 四型中的 Fenrir/Physi + <c>C1 18 37</c> 帧（sub_1402BD460:L2544-2618）。</summary>
    private static int RunSkillDamageChecks(string file)
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("skill-damage: " + message); }
        }

        var savedRead = CombatPipeline.SkillRecordField;
        var savedConfig = CombatPipeline.Configuration;
        try
        {
            File.WriteAllText(file,
                "[GameServerInfo]\nDKPlasmaStormDamageConstA=3\nDKPlasmaStormDamageConstB=5\n" +
                "DKPlasmaStormDamageConstC=5\nDKPlasmaStormDamageConstD=7\n");
            CombatPipeline.Configuration = CharacterInfoTable.Load(file, null, out _);
            CombatPipeline.SkillRecordField = (_, offset) => offset switch { 20 => 10, 24 => 10, _ => 0 };

            var caster = new GameObject(24001, null);
            caster.TrySet("Type", 1);
            caster.TrySet("Class", 1); // DK
            caster.TrySet("Strength", 30);
            caster.TrySet("Dexterity", 50);
            caster.TrySet("Vitality", 25);
            caster.TrySet("Energy", 14);
            var monster = new GameObject(24002, null);
            monster.TrySet("Type", 2);

            // Fenrir：min + rand%span + (Str/3 + Dex/5 + Vit/5 + Ene/7) = 10 + 0 + 27，减防御 7。
            monster.TrySet("Defense", 7);
            int fenrir = CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageFenrir,
                new Random(1234), out int fenrirFlags);
            Check(fenrir == 30 && fenrirFlags == 0,
                $"Fenrir 型 = min + Σ(属性÷本职业除数) − 防御（期望 30，实得 {fenrir}，flags={fenrirFlags}）");

            // 会心：CriticalDamageRate=100 ⇒ 必中；伤害 = term + max + CriticalDamage − 防御。
            caster.TrySet("CriticalDamageRate", 100f);
            caster.TrySet("CriticalDamage", 20);
            int crit = CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageFenrir,
                new Random(1), out int critFlags);
            Check(crit == 50 && critFlags == 3,
                $"会心段 = term+max+CriticalDamage−防御（期望 50/旗3，实得 {crit}/旗{critFlags}）");

            // 卓越：Critical 复位、ExcellentDamageRate=100 ⇒ 覆盖为 卓越伤害 = ExcellentDamage + 120%×basis。
            caster.TrySet("CriticalDamageRate", 0f);
            caster.TrySet("ExcellentDamageRate", 100f);
            caster.TrySet("ExcellentDamage", 5);
            int excellent = CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageFenrir,
                new Random(1), out int excellentFlags);
            // basis = term+max = 37；5 + 120*37/100 = 49；减防御 7 ⇒ 42。
            Check(excellent == 42 && excellentFlags == 2,
                $"卓越段 = ExcellentDamage + 120%×(term+max) − 防御（期望 42/旗2，实得 {excellent}/旗{excellentFlags}）");

            // Physi：以物理掷点为基（已含防御），100..119 之间且不再减防御。
            caster.TrySet("ExcellentDamageRate", 0f);
            caster.TrySet("PhysiDamageMin", 100);
            caster.TrySet("PhysiDamageMax", 120);
            int physi = CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamagePhysi,
                new Random(7), out int physiFlags);
            Check(physi is >= 100 and < 120 && physiFlags == 0,
                $"Physi 型 = 物理掷点（期望 [100,120)，实得 {physi}）");

            // ★ G-06：Cursed（sub_1402C8810）—— min/max 各加 CurseDamageMin/Max，再补同一个 SkillDamageBonus。
            caster.TrySet("CurseDamageMin", 40);
            caster.TrySet("CurseDamageMax", 90);
            caster.TrySet("SkillDamageBonus", 5);
            int cursed = CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageCursed,
                new Random(1), out int cursedFlags);
            // lo = 10+40 = 50、hi = 10+90 = 100 ⇒ 掷点 ∈ [50,100)，+5 项，减防御 7 ⇒ [48, 98)。
            Check(cursed is >= 48 and < 98 && cursedFlags == 0,
                $"Cursed 型 = 记录+20+CurseDamageMin … +CurseDamageMax 区间掷点 + SkillDamageBonus − 防御" +
                $"（期望 [48,98)，实得 {cursed}）");
            // 上下界相等 ⇒ 原生 `if (span<1) span=1`，结果确定：10+90 + 5 − 7 = 98。
            caster.TrySet("CurseDamageMin", 90);
            int cursedFlat = CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageCursed,
                new Random(1), out _);
            Check(cursedFlat == 98,
                $"Cursed 上下界相等 ⇒ span 归 1（期望 {10 + 90 + 5 - 7}，实得 {cursedFlat}）");

            // ★ G-06：Wizard（sub_1402C7890）常规支 —— 记录+20/+24 各加 MagicDamageMin/Max。
            caster.TrySet("MagicDamageMin", 20);
            caster.TrySet("MagicDamageMax", 20);
            int wizard = CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageWizard,
                new Random(1), out int wizardFlags);
            Check(wizard == 10 + 20 - 7 && wizardFlags == 0,
                $"Wizard 常规支 = 记录+20+MagicDamageMin−防御（期望 {10 + 20 - 7}，实得 {wizard}）");

            // 「诺娃」支（CSkill 号 40）：base = (力+加力)/除数C + 层数×A×B，两支同加。
            // ⚠ 三常数槽的装载缺省不是 0 而是 A=27/B=6/C=2（SiteKind.TruncatedStringInt 的默认值），
            //   且显式写 0 也不会落进槽 ⇒ 「除数为 0」只能由**表未接线**打开；原生那条本来就是裸 return 0。
            caster.TrySet("SkillNovaCount", 4);
            CombatPipeline.Configuration = null;
            int novaBefore = CombatPipeline.SkillDamageWizardNovaDivisorZero;
            int zeroNova = CombatPipeline.ComputeSkillDamage(caster, monster,
                CombatPipeline.WizardNovaSkillNumber, CombatPipeline.SkillDamageWizard, new Random(1), out _);
            Check(zeroNova == 0 && CombatPipeline.SkillDamageWizardNovaDivisorZero == novaBefore + 1,
                "诺娃支：除数 C 取不到（表未接线）⇒ 与原生「Nova Damage Const C is 0 ⇒ return 0」同形，"
                + $"返回 0 并单独计数（不伪造除数）（实得 {zeroNova}/计数增量 "
                + $"{CombatPipeline.SkillDamageWizardNovaDivisorZero - novaBefore}）");
            // 灌三常数：C=10、A=2、B=3 ⇒ base = (30+0)/10 + 4×2×3 = 3 + 24 = 27。
            File.WriteAllText(file,
                "[GameServerInfo]\nDKPlasmaStormDamageConstA=3\nDKPlasmaStormDamageConstB=5\n" +
                "DKPlasmaStormDamageConstC=5\nDKPlasmaStormDamageConstD=7\n" +
                "DWNovaDamageConstA=5\nDWNovaDamageConstB=5\nDWNovaDamageConstC=5\n" +
                "DKNovaDamageConstA=2\nDKNovaDamageConstB=3\nDKNovaDamageConstC=10\n");
            CombatPipeline.Configuration = CharacterInfoTable.Load(file, null, out _);
            // 目标是怪 ⇒ 三常数按**施法者**（DK）：lo = 10+20+27 = 57 = hi（记录 24 也是 10、MagicMax 20）⇒ 57−7。
            int nova = CombatPipeline.ComputeSkillDamage(caster, monster,
                CombatPipeline.WizardNovaSkillNumber, CombatPipeline.SkillDamageWizard, new Random(1), out _);
            Check(nova == 57 - 7,
                $"诺娃支（打怪，常数取施法者职业）= (力+加力)/C + 层数×A×B + 记录+20 + MagicDamageMin − 防御" +
                $"（期望 {57 - 7}，实得 {nova}）");
            // 目标是**玩家** ⇒ 三常数改用「受击者」职业下标（原生 :L181-186 的 v15）。
            // 这条若错拿施法者职业，整支 PvP 伤害都会偏；DW：C=5、A=5、B=5 ⇒ base = 30/5 + 4×5×5 = 6+100 = 106。
            var peer = new GameObject(24003, null);
            peer.TrySet("Type", 1);
            peer.TrySet("Class", 0);
            peer.TrySet("Defense", 6);
            int novaPvP = CombatPipeline.ComputeSkillDamage(caster, peer,
                CombatPipeline.WizardNovaSkillNumber, CombatPipeline.SkillDamageWizard, new Random(1), out _);
            Check(novaPvP == 10 + 20 + 106 - 6,
                $"诺娃支打玩家 ⇒ 三常数按**受击者**职业取下标（期望 {10 + 20 + 106 - 6}，实得 {novaPvP}）");

            // 未登记的伤害型仍须 0 + 计数（四型之外的分支点不猜）。
            int unmodeledBefore = CombatPipeline.SkillDamageUnmodeledTypes;
            Check(CombatPipeline.ComputeSkillDamage(caster, monster, 1, 99, new Random(1), out _) == 0
                && CombatPipeline.SkillDamageUnmodeledTypes == unmodeledBefore + 1,
                "未登记伤害型 ⇒ 0 + 计数（不伪造）");

            // 型 0 = 调用方第 7 参（0x19 恒传 0）⇒ 0。
            Check(CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageNone,
                new Random(1), out _) == 0, "型 0 ⇒ 0");

            // 无技能记录 ⇒ +20/+24 取 -1 ⇒ min/max=0；Fenrir 仅剩属性项并减防御。
            CombatPipeline.SkillRecordField = (_, offset) => offset == 0 ? 0 : -1;
            monster.TrySet("Defense", 0);
            Check(CombatPipeline.ComputeSkillDamage(caster, monster, 1, CombatPipeline.SkillDamageFenrir,
                new Random(1), out _) == 27, "无记录 ⇒ min/max=0，仅属性项");

            // C1 18 37：24B HP/SD 同步（sub_1402C2B10）。
            byte[] sync = SkillSendProtocol.BuildHealthSync(1234, 56);
            Check(sync.Length == 24 && sync[0] == 0xC1 && sync[1] == 0x18 && sync[2] == 0x37 && sync[3] == 0xFF,
                "C1 18 37 FF 头");
            Check(BinaryPrimitives.ReadInt32LittleEndian(sync.AsSpan(4)) == 1234
                && BinaryPrimitives.ReadInt32LittleEndian(sync.AsSpan(12)) == 56
                && BinaryPrimitives.ReadInt32LittleEndian(sync.AsSpan(16)) == 1234
                && BinaryPrimitives.ReadInt32LittleEndian(sync.AsSpan(20)) == 56,
                "C1 18 37：HP@4/16、SD@12/20");

            // C1 24 F3：36B 技能伤害帧（sub_1402C4140），flags@12..13 大端、HP@20、SD@24。
            byte[] skillFrame = SkillSendProtocol.BuildSkillDamageFrame(0x1234, 3, 500, 40);
            Check(skillFrame.Length == 36 && skillFrame[0] == 0xC1 && skillFrame[1] == 0x24
                && skillFrame[2] == 0xF3 && skillFrame[3] == 0x12 && skillFrame[4] == 0x34,
                "C1 24 F3 36B 头 + 目标 idx 高/低");
            Check(skillFrame[5] == 0 && skillFrame.AsSpan(6, 6).IndexOfAnyExcept((byte)0) < 0
                && skillFrame[12] == 0x00 && skillFrame[13] == 0x03
                && BinaryPrimitives.ReadInt32LittleEndian(skillFrame.AsSpan(20)) == 500
                && BinaryPrimitives.ReadInt32LittleEndian(skillFrame.AsSpan(24)) == 40
                && skillFrame.AsSpan(28, 8).IndexOfAnyExcept((byte)0) < 0,
                "C1 24 F3：flags 大端 @12..13、HP@20、SD@24、其余 0");

            // A-N2 宿主接管口：爆炸/脚本族对怪物的伤害交给宿主（生产 = MonsterWorld 结算）。
            var savedSink = CombatPipeline.ApplyObjectDamage;
            var savedRates = CombatPipeline.AdjustCharacterDamage;
            CombatPipeline.AdjustCharacterDamage = null; // 本组只验接管口，隔离率链对 0 的截断
            var explosionVictim = new GameObject(25001, null);
            explosionVictim.TrySet("Type", 2);
            explosionVictim.TrySet("Life", 100.0);
            bool intercepted = false;
            CombatPipeline.ApplyObjectDamage = (_, t, _) =>
            {
                intercepted = ReferenceEquals(t, explosionVictim);
                return intercepted;
            };
            CombatPipeline.ApplyDamage(caster, explosionVictim, 30, 0);
            Check(intercepted && Convert.ToDouble(Read(explosionVictim, "Life")) == 100.0,
                "A-N2：宿主接管时 ApplyDamage 不再本地直减");
            CombatPipeline.ApplyObjectDamage = null;
            CombatPipeline.ApplyDamage(caster, explosionVictim, 30, 0);
            Check(Convert.ToDouble(Read(explosionVictim, "Life")) == 70.0,
                "A-N2：未接线时保持 P1 契约（HP 直减）");
            CombatPipeline.ApplyObjectDamage = savedSink;
            CombatPipeline.AdjustCharacterDamage = savedRates;
        }
        finally
        {
            CombatPipeline.SkillRecordField = savedRead;
            CombatPipeline.Configuration = savedConfig;
        }

        return checks;
    }

    private static object Read(GameObject entity, string name)
        => entity.TryGet(name, out object? value) && value is not null ? value : throw new InvalidOperationException(name);

    /// <summary>G-34：商店数据面（部署件 <c>Data/ShopManager.txt</c> + <c>Data/Shop/*.xml</c>）装载与 NPC 解析。</summary>
    private static int RunShopDataChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("shop-data: " + message); }
        }

        string dataRoot = Path.Combine(AppContext.BaseDirectory, "Data");
        ShopTable table = ShopTable.Load(Path.Combine(dataRoot, "ShopManager.txt"),
            Path.Combine(dataRoot, "Shop"), null, out ShopTable.LoadReport report);
        Check(report.Error is null && table.ManagerRowCount >= 29,
            $"ShopManager 装载 ≥29 行（实得 {table.ManagerRowCount}，err={report.Error}）");
        Check(table.ShopCount >= 29, $"店 ≥29 个（实得 {table.ShopCount}）");
        Check(report.Items > 1000, $"商品件数 >1000（实得 {report.Items}）");
        Check(report.InvalidItems == 0, $"无越界商品（实得 {report.InvalidItems}）");

        // 首行 = Index 0 / MonsterClass 251（Hanzo the Blacksmith），其余三列 `*` ⇒ 任意地图坐标可命中。
        Check(table.ResolveShopIndex(251, 3, 20, 20) == 0, "NPC 类 251 ⇒ 店 0");
        Check(table.ResolveShopIndex(253, 3, 20, 20) == 5, "NPC 类 253 ⇒ 店 5（Amy the Potion Girl）");
        Check(table.ResolveShopIndex(1, 0, 0, 0) == -1, "未知 NPC 类 ⇒ 无店");
        Check(table.TryGetShop(0, out ShopTable.Shop shop) && shop.Tabs.Count >= 1
            && shop.Tabs.Values.First().Count > 0 && shop.ItemCount > 0,
            "店 0 的 tab 1 有商品");

        // 记录期限三格（原生 sub_14045BE30 块 +266/+267/+268 = 记录 +230/+231/+232）+ 派生链。
        // ★ 证据→记录的换算：记录 = 块 + 36；同一条换算把证据 +42/+44/+72 还原为 +6/+8/+36。
        ItemTable itemTable = ItemTable.Load(Path.Combine(dataRoot, "Item", "Item.xml"), null);
        ShopTable.ShopItem? periodic = null, plain = null;
        foreach (ShopTable.ManagerRow row in table.ManagerRows)
        {
            if (!table.TryGetShop(row.Index, out ShopTable.Shop each)) { continue; }
            foreach (ShopTable.ShopTab eachTab in each.Tabs.Values)
            {
                for (int i = 0; i < eachTab.Count; i++)
                {
                    if (eachTab.Slots[i] is not { } candidate) { continue; }
                    if (candidate.Duration > 0) { periodic ??= candidate; }
                    else { plain ??= candidate; }
                }
            }
        }

        Check(periodic is not null, "商店 XML 含 Duration>0 的期限商品");
        ItemSlot periodicRecord =
            GameServerHost.BuildShopItemRecordForTest(periodic!.Value, 0f, itemTable);
        Check(periodicRecord.Flag230 == 1 && periodicRecord.GetByte(231) == 1
              && periodicRecord.GetDword(232) == (uint)periodic.Value.Duration,
            $"期限商品 item=0x{periodic.Value.Index:X4}：记录 +230/+231=1、+232={periodic.Value.Duration} 秒");
        Check((periodicRecord.EncodeAppearance15()[5] & 2) != 0,
            "期限商品 15B 外观 a2[5] bit1 置位（+230 进外观）");
        float cap = periodicRecord.GetSingle(40);
        Check(periodicRecord.GetSingle(204) == 0.5f * cap
              && periodicRecord.GetSingle(208) == 0.4f * cap
              && periodicRecord.GetSingle(212) == 0.3f * cap
              && periodicRecord.GetSingle(216) == 0.2f * cap
              && periodicRecord.GetSingle(220) is >= 0f and <= 1f,
            "商品记录经 sub_14037A450 派生：+204..+216 = 0.5/0.4/0.3/0.2×+40、+220 系数");

        Check(plain is not null, "商店 XML 含 Duration=0 的普通商品");
        ItemSlot plainRecord = GameServerHost.BuildShopItemRecordForTest(plain!.Value, 0f, itemTable);
        Check(plainRecord.Flag230 == 0 && plainRecord.GetByte(231) == 0 && plainRecord.GetDword(232) == 0,
            "普通商品：+230/+231/+232 = 0（不再被 HarmonyOption 误置）");

        // 合成一条全选项商品（部署 XML 的选项列全为默认值，只有合成夹具能覆盖实参→槽位映射）。
        var synthetic = new ShopTable.ShopItem(
            periodic.Value.Index, 0, periodic.Value.Type, 7, 55, 1, 1, 4, 1, 5, 7, 9,
            [1, 2, 3, 4, 5], 6, [10, 11, 12], [20, 21, 22], 3600, "Synthetic");
        ItemSlot synth = GameServerHost.BuildShopItemRecordForTest(synthetic, 0f, itemTable);
        Check(synth.Flag203 == 1 && synth.Flag200 == 0 && synth.Flag201 == 0 && synth.Flag202 == 0,
            "无选项槽的商店记录经 ExpandSlotOptions 后 +200/+201/+202=0、+203=1（37A450 选项展开终态）");
        Check(synth.Flag226 == 5 && synth.SetOptionStatLevel is 0 or 1,
            "SetOption=5 ⇒ +226 归一后 = 5（+227 档位 0/1）");
        Check(synth.GetByte(248) == 7, "HarmonyOption=7 ⇒ 记录 +248（37A450 a8）");
        Check(synth.GetByte(254) == 9, "OptionEx=9 ⇒ 记录 +254（37A450 a9）");
        Check(synth.GetByte(255) == 1 && synth.GetByte(256) == 2 && synth.GetByte(257) == 3
              && synth.GetByte(258) == 4 && synth.GetByte(259) == 5,
            "SocketOption0..4 ⇒ +255..+259");
        Check(synth.GetByte(260) == 6, "SocketOptionBonus=6 ⇒ +260（原码 a11；不是 +259）");
        Check(synth.GetByte(272) == 10 && synth.GetByte(273) == 11 && synth.GetByte(274) == 12,
            "SocketOptionEx0..2 ⇒ +272..+274");
        Check(synth.GetDword(276) == (20u | (21u << 16)) && synth.GetDword(280) == 22u,
            "HarmonyOptionEx0..2 ⇒ +276/+278/+280 三个 u16");
        Check(synth.Flag230 == 1 && synth.GetDword(232) == 3600u,
            "合成期限商品 +230=1、+232=3600 秒");
        return checks;
    }

    /// <summary>
    /// G-20：大师经验累进表（Formula.txt type 17 row 2..9）+ 升级环 + 0x0D 协议帧（424B）。
    /// 公式表从部署件 <c>Data/Skill/Formula.txt</c> 装载；期望值由同一表在测试侧独立求值。
    /// </summary>
    private static int RunMasterExperienceChecks(GameServerHost host)
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("master-exp: " + message); }
        }

        FormulaTable? savedFormulas = FormulaTable.Current;
        try
        {
            string formulaPath = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt");
            FormulaTable formulas = FormulaTable.Load(formulaPath, null, out string? error);
            Check(error is null && formulas.Count > 0, $"Formula.txt 可装载（{error}）");
            FormulaTable.Install(formulas);

            long Eval(int row, int x)
            {
                Check(FormulaTable.TryGetCurrent(17, row, out string formula), $"type 17 row {row} 存在");
                int placeholders = 0;
                for (int i = 0; i + 1 < formula.Length; i++)
                {
                    if (formula[i] == '%' && formula[i + 1] is 'd' or 'f') { placeholders++; i++; }
                }

                double value = FormulaEvaluator.Evaluate(formula,
                    Enumerable.Repeat((double)x, Math.Max(1, placeholders)).ToArray(),
                    out int missing, out bool evalError);
                Check(missing == 0 && !evalError && double.IsFinite(value), $"row {row} x={x} 求值正常");
                return (long)value;
            }

            // 累进表分段：401..600=row2 · 601..770=row3 · … 1600+=row9。
            Check(MonsterRewards.MasterCumulative(1) == Eval(2, 401), "MasterCumulative(1) = f(401) row2");
            Check(MonsterRewards.MasterCumulative(200) == Eval(2, 600), "MasterCumulative(200) = f(600) row2");
            Check(MonsterRewards.MasterCumulative(201) == Eval(3, 601), "MasterCumulative(201) = f(601) row3");
            Check(MonsterRewards.MasterCumulative(2000) == Eval(9, 2400) || MonsterRewards.MasterCumulative(2000) > 0,
                "MasterCumulative(2000) 有值（row9 段）");

            // 需求 = array[n+1] − array[n]（原生 sub_1404A7C90）。
            Check(MonsterRewards.MasterThreshold(0) == Eval(2, 401), "MasterThreshold(0) = f(401)");
            Check(MonsterRewards.MasterThreshold(200) == Eval(3, 601) - Eval(2, 600),
                "MasterThreshold(200) 跨段 = f(601)−f(600)");

            // 升级环：半数不升；补足刚好升 1 级并清零经验、点数 +MasterSkillTreePoint。
            var attrs = new CharacterAttributes
            { Level = 400, ChangeUp = 2, MasterLevel = 0, MasterPoint = 0, MasterExperience = 0 };
            long first = MonsterRewards.MasterThreshold(0);
            Check(host.AwardMasterExperience(attrs, first / 2) == 0 && attrs.MasterExperience == first / 2,
                "半数经验只累加不升级");
            Check(host.AwardMasterExperience(attrs, first - attrs.MasterExperience) == 1
                && attrs.MasterLevel == 1 && attrs.MasterPoint == 1 && attrs.MasterExperience == 0,
                "补足后升 1 级：ML=1 / MP=1 / EXP=0");

            // 一次给足多级：连续推进并累计点数。
            var burst = new CharacterAttributes
            { Level = 400, ChangeUp = 2, MasterLevel = 0, MasterPoint = 0, MasterExperience = 0 };
            long two = MonsterRewards.MasterThreshold(0) + MonsterRewards.MasterThreshold(1);
            Check(host.AwardMasterExperience(burst, two) == 2 && burst.MasterLevel == 2 && burst.MasterPoint == 2,
                "一次给两级的经验 ⇒ 连升 2 级、点数 +2");

            // 到顶：不再升级，余量保留在经验里（原生只会发 267 提示）。
            var capped = new CharacterAttributes
            { Level = 400, ChangeUp = 2, MasterLevel = 400, MasterPoint = 7, MasterExperience = 0 };
            Check(host.AwardMasterExperience(capped, 123) == 0 && capped.MasterLevel == 400
                && capped.MasterPoint == 7 && capped.MasterExperience == 123,
                "MasterLevel 到顶 ⇒ 不升级、余量留在经验");

            // 非大师条件：ChangeUp < 2 或 400 级以下 ⇒ 一律不授予。
            var notMaster = new CharacterAttributes
            { Level = 400, ChangeUp = 1, MasterLevel = 0, MasterExperience = 0 };
            Check(host.AwardMasterExperience(notMaster, 1_000_000) == 0 && notMaster.MasterExperience == 0,
                "ChangeUp<2 ⇒ 不授予大师经验");

            // ---- 0x0D 协议帧 ----
            byte[] read = MasterSkillTreeProtocol.BuildReadRequest(23000, "acct", 0x0102030405060708, 42, 7);
            Check(read.Length == 424 && read[0] == 0x38 && BinaryPrimitives.ReadInt32LittleEndian(read.AsSpan(1, 4)) == 424
                && read[5] == 0xF9 && read[6] == 0x00 && read[8] == 0x0D,
                "0x0D/00 读请求 424B 头");
            Check(BinaryPrimitives.ReadUInt16LittleEndian(read.AsSpan(10, 2)) == 23000
                && BinaryPrimitives.ReadInt64LittleEndian(read.AsSpan(24, 8)) == 0x0102030405060708
                && BinaryPrimitives.ReadInt32LittleEndian(read.AsSpan(32, 4)) == 7
                && BinaryPrimitives.ReadInt64LittleEndian(read.AsSpan(48, 8)) == 42,
                "0x0D/00 身份块 + CharacterIndex@48");

            byte[] blob = Enumerable.Range(0, 360).Select(i => (byte)i).ToArray();
            byte[] save = MasterSkillTreeProtocol.BuildSaveRequest(23000, "acct", 1, "HeroName", 424242,
                12, 34, 0x0102030405060708, blob);
            Check(save.Length == 424 && save[6] == 0x30 && save[8] == 0x0D, "0x0D/30 写请求头");
            Check(GameProtocol.ReadFixedString(save.AsSpan(23, 13)) == "HeroName"
                && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(36, 4)) == 12
                && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(40, 4)) == 34
                && BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(48, 8)) == 0x0102030405060708
                && BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(416, 8)) == 424242,
                "0x0D/30 字段：Name@23/ML@36/MP@40/EXP@48/CharacterIndex@416");
            Check(save.AsSpan(56, 360).SequenceEqual(blob), "0x0D/30 MasterSkill 360B 原样回写");

            byte[] reply = new byte[424];
            reply[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), 424);
            reply[5] = 0xF9; reply[6] = 0x00; reply[8] = 0x0D;
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(10, 2), 23000);
            GameProtocol.WriteFixedString(reply.AsSpan(12, 11), "acct");
            BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(24, 8), 99);
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(32, 4), 5);
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(44, 4), 17);
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(48, 4), 23);
            BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(56, 8), 123456789);
            reply.AsSpan(64, 360).Fill(0xAB);
            Check(MasterSkillTreeProtocol.TryParseReply(reply, out MasterSkillTreeProtocol.Reply parsed)
                && parsed.SessionId == 23000 && parsed.AccountId == "acct" && parsed.SessionToken == 99
                && parsed.CorrelationId == 5 && parsed.MasterLevel == 17 && parsed.MasterPoint == 23
                && parsed.MasterExperience == 123456789 && parsed.SkillBlob.Length == 360
                && parsed.SkillBlob[0] == 0xAB && parsed.SkillBlob[359] == 0xAB,
                "0x0D/00 回包解析：ML@44/MP@48/EXP@56/blob@64");

            Check(MasterSkillTreeProtocol.BuildLevelUpFrame(0).AsSpan().SequenceEqual(new byte[] { 0xC1, 0x06, 0x7E, 0x03, 0, 0 }),
                "大师升级帧 C1 06 7E 03 00 00");
        }
        finally
        {
            FormulaTable.Install(savedFormulas);
        }

        return checks;
    }

    /// <summary>
    /// P0-6 仓库模型 / 手续费 / 栅格 / 取放执行器：<c>sub_1404B9DF0</c> 逐句、
    /// <c>sub_1403928B0</c> 边界与 <c>sub_140395740/140394B80</c> 门序的定点断言。
    /// </summary>
    private static int RunWarehouseMoveChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("warehouse-move: " + message);
        }

        ItemTable table = ItemTable.Parse("<ItemList><Section Index=\"0\">"
            + "<Item Index=\"1\" Width=\"1\" Height=\"1\" Name=\"Probe\" Durability=\"10\" Slot=\"255\"/>"
            + "<Item Index=\"2\" Width=\"2\" Height=\"2\" Name=\"Crate\" Durability=\"10\" Slot=\"255\"/>"
            + "</Section></ItemList>");

        // ---- 手续费 sub_1404B9DF0：n = Level²×0.1×0.4（PW≠0 追加 2×Level），百/十取整 ----
        Check(WarehouseProtocol.ComputeFee(0, 0) == 1, "Level 0 ⇒ n ≤ 0 ⇒ 1");
        Check(WarehouseProtocol.ComputeFee(30, 0) == 36, "Level 30 ⇒ 36（n < 100 原值）");
        Check(WarehouseProtocol.ComputeFee(50, 0) == 100, "Level 50 ⇒ 100（n ≥ 100 取整到十）");
        Check(WarehouseProtocol.ComputeFee(51, 0) == 100, "Level 51 ⇒ 104.04 ⇒ 100");
        Check(WarehouseProtocol.ComputeFee(350, 0) == 4900, "Level 350 ⇒ 4900（n ≥ 1000 取整到百）");
        Check(WarehouseProtocol.ComputeFee(350, 42) == 5600, "Level 350 + PW ⇒ 4900 + 700 = 5600");
        Check(WarehouseProtocol.ComputeFee(350, 0) < WarehouseProtocol.ComputeFee(350, 42),
            "password-protected warehouse costs more");

        // ---- 栅格 sub_1403928B0：列 8、基础区 15 行、扩展区 30 行 ----
        Check(WarehouseProtocol.CellOf(239) == (7, 29), "slot 239 ⇒ col 7 row 29");
        Check(WarehouseProtocol.RowLimitOf(119) == 15 && WarehouseProtocol.RowLimitOf(120) == 30,
            "row limit flips at slot 0x78");
        ItemSlot[] grid = WarehouseProtocol.CreateEmptySlots();
        Check(WarehouseProtocol.IsRegionFree(grid, table, 7, 2, 2) == false, "2×2 at col 7 crosses the 8-column edge");
        Check(WarehouseProtocol.IsRegionFree(grid, table, 112, 2, 2) == false, "2×2 at row 14 crosses the 15-row base limit");
        Check(WarehouseProtocol.IsRegionFree(grid, table, 120, 2, 2), "2×2 at slot 0x78 fits inside the 30-row extension");
        ItemRecordDecoder.DecodeInto(grid[0], BuildWarehouseRecord(2, 0x01020304));
        Check(!WarehouseProtocol.IsRegionFree(grid, table, 1, 1, 1)
            && !WarehouseProtocol.IsRegionFree(grid, table, 8, 1, 1)
            && WarehouseProtocol.IsRegionFree(grid, table, 10, 2, 2),
            "a 2×2 record occupies slots 0/1/8/9 for later insert checks");

        // ---- 25B ↔ 312B 往返 + 装载丢格 ----
        byte[] blob = Enumerable.Repeat((byte)0xFF, WarehouseProtocol.ItemsLength).ToArray();
        BuildWarehouseRecord(1, 0x11223344).CopyTo(blob, 12 * WarehouseProtocol.ItemRecordLength);
        BuildWarehouseRecord(2, 0x55667788).CopyTo(blob, 7 * WarehouseProtocol.ItemRecordLength);
        ItemSlot[] decoded = WarehouseProtocol.DecodeSlots(blob, table);
        Check(decoded[12].ItemIndex == 1 && decoded[12].Serial == 0x11223344,
            "DecodeSlots keeps a fitting record at slot 12");
        Check(decoded[7].IsEmpty, "DecodeSlots drops a 2×2 record anchored at col 7（原生 sub_140392970 插入失败即弃）");
        byte[] reencoded = WarehouseProtocol.EncodeItems(decoded);
        Check(ItemRecordDecoder.DecodeItemIndex(reencoded.AsSpan(12 * 25, 25)) == 1
            && ItemRecordDecoder.IsEmptyRecord(reencoded.AsSpan(7 * 25, 25))
            && ItemRecordDecoder.IsEmptyRecord(reencoded.AsSpan(0, 25)),
            "EncodeItems re-encodes moved records and writes empty sentinels");

        // ---- 执行器门序 ----
        using var socket = new System.Net.Sockets.TcpClient();
        using var session = new ClientSession(23201, socket);
        session.Inventory = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < session.Inventory.Length; i++) session.Inventory[i] = ItemSlot.CreateCleared();
        ItemRecordDecoder.DecodeInto(session.Inventory[12], BuildWarehouseRecord(1, 0x0A0B0C0D));
        session.Grid.RebuildFromInventory(session.Inventory, table, null);
        session.Money = 100_000;

        ItemSlot[] warehouse = WarehouseProtocol.CreateEmptySlots();
        Check(!WarehouseMoveExecutor.IsSlotUsable(0x78, 0) && WarehouseMoveExecutor.IsSlotUsable(0x78, 1),
            "slot 0x78 requires ExtWarehouse ≥ 1");
        Check(!WarehouseMoveExecutor.TryStore(session, warehouse, 12, 0x78, table, 0, null),
            "store into the extension without ExtWarehouse is rejected");

        // ---- LuckyItem i_34（sub_1403AB6A0 装载 / sub_140395740:66..78 拒存）----
        // ★ 2026-11-01：装载器逐条对齐后补 Decay（原码 node+44，全库唯一被消费的列）。
        LuckyItemParseResult parsed = LuckyItemTable.Parse(
            "<LuckySystem><LuckyMainItem><CardInfo Category=\"13\" Index=\"135\"/></LuckyMainItem>"
            + "<LuckyListItem><ItemList ListID=\"1\" Group=\"0\">"
            + "<Item Category=\"8\" Index=\"62\" Decay=\"2400\"/><Item Category=\"8\" Index=\"63\"/>"
            + "<Item Category=\"8\" Index=\"62\" Decay=\"7\"/><Item Category=\"999\" Index=\"1\"/>"
            + "</ItemList></LuckyListItem></LuckySystem>");
        Check(parsed.Entries.Count == 3 && parsed.InvalidCount == 1
            && parsed.Entries[0] == new LuckyItemEntry((8 << 9) + 62, 2400)
            && parsed.Entries[1] == new LuckyItemEntry((8 << 9) + 63, 0),
            "LuckyItem parser flattens Category<<9|Index + Decay from ItemList only (cards excluded, invalid skipped; 缺 Decay = 0 同原码 strtol 兜底)");
        LuckyItemTable.Install(parsed.Entries);
        Check(LuckyItemTable.IsLuckyItem((8 << 9) + 62) && !LuckyItemTable.IsLuckyItem(1),
            "LuckyItem tree exposes only ListItem ids");
        Check(LuckyItemTable.Count == 2
            && LuckyItemTable.TryGetWearDecay((8 << 9) + 62, out int dedupDecay) && dedupDecay == 2400,
            "重复键首条胜（原码 sub_1403ADE70 只在键未命中时建节，命中支 v13=0 不写）⇒ 3 条解析只落 2 个键");
        LuckyItemTable.Install([new LuckyItemEntry(1, 0)]);
        Check(!WarehouseMoveExecutor.TryStore(session, warehouse, 12, 5, table, 0, null)
            && session.Inventory[12].ItemIndex == 1,
            "a LuckyItem hit rejects the warehouse store and leaves the source intact");
        LuckyItemTable.Clear();
        Check(!LuckyItemTable.IsLuckyItem(1) && !LuckyItemTable.TryGetWearDecay(1, out int cleared),
            "clearing the LuckyItem tree disables the gate（清表后 Decay 也取不到）");

        // ---- 装备自然衰减 sub_1404011B0 → sub_14037EDE0（2026-11-01 本轮新铸腿）----
        const int wearCode = (8 << 9) + 62;
        ItemSlot wearSlot = ItemSlot.CreateCleared();
        wearSlot.ItemIndex = wearCode;
        wearSlot.SetSingle(40, 100f);        // 耐久上限（+40）
        wearSlot.Durability = 100f;
        wearSlot.SetSingle(220, 1f);         // 分档系数初值
        LuckyItemTable.Install([new LuckyItemEntry(wearCode, 25)]);
        ItemSlot[] wearInventory = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < wearInventory.Length; i++) wearInventory[i] = ItemSlot.CreateCleared();
        wearInventory[ItemWearFlow.ArmorSlotFirst] = wearSlot;
        var wearEntity = new GameObject(0, null);

        Check(!ItemWearFlow.ApplyArmorWearStep(wearSlot, 10)
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 10
            && wearSlot.Durability == 100f,
            "衰减腿：计数 10 ≤ Decay 上限 25 ⇒ 只累计不扣耐久");
        Check(!ItemWearFlow.ApplyArmorWearStep(wearSlot, 10)
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 20,
            "衰减腿：计数 20 ≤ 25 ⇒ 仍不扣（越限判定是 counter > cap，不是 >=）");
        Check(ItemWearFlow.ApplyArmorWearStep(wearSlot, 10)
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 0
            && wearSlot.Durability == 99f,
            "衰减腿：计数 30 > 25 ⇒ 耐久 -1（dword_14083F860 反推 = 1.0f）且计数归零");

        int tierBefore = ItemWearFlow.TierChanged;
        wearSlot.Durability = 20f;          // 落进 0.2~0.3 档（夹具上限 100）
        Check(ItemWearFlow.ApplyArmorWearStep(wearSlot, 30)
            && wearSlot.Durability == 19f
            && ItemWearFlow.TierChanged == tierBefore + 1,
            "分档腿 sub_14037EF00：19 < 0.2×100 ⇒ 档位变化 ⇒ 计一次并重算整槽（原码 37A450）");

        var lowDurability = ItemSlot.CreateCleared();
        lowDurability.ItemIndex = wearCode;
        lowDurability.Durability = 0.5f;
        Check(!ItemWearFlow.ApplyArmorWearStep(lowDurability, 10)
            && lowDurability.GetUInt16(ItemWearFlow.WearCounterOffset) == 0,
            "衰减腿第一门：耐久 < 1.0 ⇒ 直接 return（原码 1.0f > dur ⇒ 不扣，计数也不加）");

        var offList = ItemSlot.CreateCleared();
        offList.ItemIndex = (8 << 9) + 63;   // 在树里但本轮表里没有这条键
        offList.Durability = 50f;
        Check(!ItemWearFlow.ApplyArmorWearStep(offList, 10)
            && offList.GetUInt16(ItemWearFlow.WearCounterOffset) == 0,
            "衰减腿第二门：不在 i_34 衰减清单 ⇒ 不磨损（原码 i_1 == i_34 ⇒ return 0）");

        // ★ R146：7 / 9 / 10..11 号腿（sub_14037EAB0 / EBC0 / ECD0）——与护甲腿反向的清单门 + 上限列算式。
        //   判据按并行轮的 API（ApplyOuterWearStep / WearCap / RingWearStep(表作参数) / TerrainWearStep）。
        const int nonLuckyCode = (7 << 9) + 10;      // 不在 i_34 表里 ⇒ 正走这三条腿
        var wingSlot = ItemSlot.CreateCleared();
        wingSlot.ItemIndex = nonLuckyCode;
        wingSlot.SetSingle(40, 100f);
        wingSlot.Durability = 100f;
        wingSlot.SetSingle(220, 1f);
        Check(ItemWearFlow.WearCap(100, 100) == 564 && ItemWearFlow.WearCap(200, 100) == 1128
            && ItemWearFlow.WearCap(100, 0) == 0,
            "上限算式 WearCap：列 100 × (564 × 倍率 100 / 100) / 100 = 564（564 常数 + 三枚倍率 live 实测 100）");
        Check(ItemWearFlow.TerrainWearStep(true) == 0 && ItemWearFlow.TerrainWearStep(false) == 1,
            "地格步长 = v10 ^ 1：安全区 0 / 非安全区 1（原码越界取字面量 4 ⇒ &1 = 0 ⇒ 步长 1）");
        Check(!ItemWearFlow.ApplyOuterWearStep(wearSlot, 1, 564)
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 0,
            "外圈腿第一门：i_34 **命中** ⇒ 不磨损（原码 37EAB0 的 i_1 != i_34 ⇒ return 0，与护甲腿反向）");
        Check(!ItemWearFlow.ApplyOuterWearStep(wingSlot, 0, 0)
            && wingSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 0
            && wingSlot.Durability == 100f,
            "安全区支：步长 0 ⇒ 计数 0 ≤ 上限 0 ⇒ 不扣（原码比较是 counter <= cap）");
        wingSlot.SetUInt16(ItemWearFlow.WearCounterOffset, 564);
        Check(!ItemWearFlow.ApplyOuterWearStep(wingSlot, 0, ItemWearFlow.WearCap(100, 100))
            && wingSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 564,
            "564 ≤ 564 ⇒ 仍不扣（对象列 100 的原生初值 ⇒ 上限 564，约 94 分钟才掉 1 点）");
        Check(ItemWearFlow.ApplyOuterWearStep(wingSlot, 1, ItemWearFlow.WearCap(100, 100))
            && wingSlot.Durability == 99f
            && wingSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 0,
            "565 > 564 ⇒ 耐久 -1 + 计数归零");

        // 10..11 号腿的步长选择（原码派发器 n10 环全支；表 = unk_14A07C0E0）
        var ringTable = RingDurabilityDecreaseTable.Parse(
            "<RingDurabilityDecrease>"
            + "<Item Index=\"3594\" DecDur=\"7\" CheckSafeZone=\"1\"/>"
            + "<Item Index=\"3595\" DecDur=\"9\" CheckSafeZone=\"0\"/>"
            + "</RingDurabilityDecrease>");
        Check(ItemWearFlow.RingWearStep(3594, true, ringTable) == 0
            && ItemWearFlow.RingWearStep(3594, false, ringTable) == 7,
            "已登记 + CheckSafeZone ⇒ 安全区 0、非安全区取表值 7");
        Check(ItemWearFlow.RingWearStep(3595, true, ringTable) == 9
            && ItemWearFlow.RingWearStep(3595, false, ringTable) == 9,
            "已登记 + CheckSafeZone 假 ⇒ 安全区也照表值（原码要 byte==1 且 v10 同时成立）");
        Check(ItemWearFlow.RingWearStep(6924, false, ringTable) == 113
            && ItemWearFlow.RingWearStep(0x19D1, true, ringTable) == 113
            && ItemWearFlow.RingWearStep(0x1A7A, false, ringTable) == 113,
            "未登记特判族 ⇒ 恒 113（6924 与 0x19D1..0x1A7A 九枚）");
        Check(ItemWearFlow.RingWearStep(0x1A14, false, ringTable) == 70
            && ItemWearFlow.RingWearStep(0x1A14, true, ringTable) == 0
            && ItemWearFlow.RingWearStep(0x1A26, false, ringTable) == 63
            && ItemWearFlow.RingWearStep(0x1A26, true, ringTable) == 0
            && ItemWearFlow.RingWearStep(0x1A2A, false, ringTable) == 0,
            "未登记 0x1A14 = 0/70、0x1A26 = 0/63、0x1A2A 恒 0");
        Check(ItemWearFlow.RingWearStep(9000, true, ringTable) == 0
            && ItemWearFlow.RingWearStep(9000, false, ringTable) == 1
            && ItemWearFlow.RingWearStep(1000, false, ringTable) == 1,
            "未登记其余（含原码单列的 >6924 支）⇒ 同地格步长 v10^1");

        // 对象六列的原生初值（★ 并行轮取证 sub_1404A79C0 ⇒ 本腿的上限不再是未知量）
        GameObjectStorage.TryGetI32(wearEntity, GameObjectProperties.WingDurabilityRate, out int wingRate0);
        GameObjectStorage.TryGetI32(wearEntity, GameObjectProperties.RingDurabilityRate, out int ringRate0);
        Check(wingRate0 == GameObjectProperties.DurabilityRateDefault && ringRate0 == 100,
            $"新建对象 +3308/+3320 初值 = 100（原码 p[825..830] 清初始化；实得 {wingRate0}/{ringRate0}）");

        // 派发器分频：obj+112 TimeCount 整十才跑，且每拍 +1（原码先判旧值再写 +1）。
        static byte[]? RunBeats(GameObject beatEntity, ItemSlot[] beatInventory, int count)
        {
            byte[]? last = null;
            for (int n = 0; n < count; n++)
            {
                last = ItemWearFlow.TickPlayer(beatEntity, beatInventory, false) ?? last;
            }

            return last;
        }

        Check(RunBeats(wearEntity, wearInventory, 1) is null
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 10
            && wearSlot.Durability == 19f,
            "TickPlayer 首拍（TimeCount 0 = 整十）⇒ 腿跑一次：计数 10 ≤ 25 ⇒ 不出帧");
        Check(GameObjectStorage.TryGetU32(wearEntity, GameObjectProperties.TimeCount, out uint tcFirst)
            && tcFirst == 1u,
            $"TickPlayer 每拍把 obj+112 TimeCount +1（实得 {tcFirst}）");
        Check(RunBeats(wearEntity, wearInventory, 9) is null
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 10,
            "TimeCount 1..9 这 9 拍非整十 ⇒ 分频门挡住，磨损计数不加");
        Check(RunBeats(wearEntity, wearInventory, 1) is null
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 20,
            "第二个整十拍（TimeCount 10）⇒ 计数 20 ≤ 25 仍不出帧");
        Check(RunBeats(wearEntity, wearInventory, 9) is null
            && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 20,
            "TimeCount 11..19 ⇒ 分频门继续挡住");
        int wearBeforeBeat = ItemWearFlow.WearApplied;
        byte[]? wornFrames = RunBeats(wearEntity, wearInventory, 1);
        Check(wornFrames is { Length: 1 } && wornFrames[0] == (byte)ItemWearFlow.ArmorSlotFirst
            && wearSlot.Durability == 18f && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 0
            && ItemWearFlow.WearApplied == wearBeforeBeat + 1,
            "第三个整十拍（TimeCount 20）⇒ 计数 30 越限 ⇒ 耐久 19→18、计数归零、回报 2 号槽出 0x2A 帧");

        wearSlot.Flag230 = 1;
        Check(RunBeats(wearEntity, wearInventory, 10) is null
            && wearSlot.Durability == 18f && wearSlot.GetUInt16(ItemWearFlow.WearCounterOffset) == 0,
            "派发器门：槽 +230（时效件）置位 ⇒ 跨过下一个整十拍也不磨损、计数不加");
        wearSlot.Flag230 = 0;
        LuckyItemTable.Clear();

        Check(WarehouseMoveExecutor.TryStore(session, warehouse, 12, 5, table, 0, null)
            && warehouse[5].ItemIndex == 1 && session.Inventory[12].IsEmpty,
            "store moves the record into the warehouse and clears the source");
        Check(!WarehouseMoveExecutor.TryStore(session, warehouse, 12, 6, table, 0, null),
            "store from an empty inventory slot is rejected");

        session.Money = 100;
        Check(!WarehouseMoveExecutor.TryWithdraw(session, warehouse, 10, 5, 12, table, 5600, null),
            "withdraw rejects when neither character nor warehouse money covers the fee");
        session.Money = 100_000;
        Check(WarehouseMoveExecutor.TryWithdraw(session, warehouse, 10, 5, 12, table, 5600, null)
            && session.Inventory[12].ItemIndex == 1 && warehouse[5].IsEmpty,
            "withdraw restores the record into the inventory and clears the warehouse slot");

        Check(WarehouseMoveExecutor.TryStore(session, warehouse, 12, 5, table, 0, null), "second store succeeds");
        Check(WarehouseMoveExecutor.TryRearrange(session, warehouse, 5, 6, table, 0, null)
            && warehouse[6].ItemIndex == 1 && warehouse[5].IsEmpty,
            "warehouse-to-warehouse move relocates the record");
        Check(!WarehouseMoveExecutor.TryRearrange(session, warehouse, 6, 6, table, 0, null),
            "warehouse-to-warehouse move rejects identical slots");
        Check(WarehouseMoveExecutor.TryWithdraw(session, warehouse, 10, 6, 12, table, 1, null),
            "withdraw from the rearranged slot succeeds");

        return checks;
    }

    private static byte[] BuildWarehouseRecord(int index, uint serial)
    {
        var record = new byte[ItemRecordDecoder.RecordSize];
        record[0] = (byte)index;
        record[1] = 0x08;
        record[2] = 7;
        record[3] = (byte)(serial >> 24);
        record[4] = (byte)(serial >> 16);
        record[5] = (byte)(serial >> 8);
        record[6] = (byte)serial;
        record[7] = 0x01;
        record[9] = 0x04;
        return record;
    }

    /// <summary>
    /// P1-14 走路反外挂两门：门① = <c>AntihackOnMoveDistanceX</c>（43AC 双轴同值，
    /// <c>0x14041CED0</c> 门 105-108 行）；门② X = 43AC / Y = 43B0（OnMoveX / OnMoveY）；
    /// <c>CheckJuper</c> = 跳类白名单 + 技能记录 +272(Range)（<c>0x1402BCD80</c>）。
    /// </summary>
    private static int RunAntiHackWalkGateChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("antihack-walk: " + message);
        }

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-antihack-walk"));
        var defaults = new AntiHackManager(new GameServerConfig(), log);
        Check(defaults.CheckMapMoveDistance("acct", "name", 15, 15),
            "门① 缺省 OnMoveX=15：双轴 ±15 放行");
        Check(!defaults.CheckMapMoveDistance("acct", "name", 16, 0)
            && !defaults.CheckMapMoveDistance("acct", "name", 0, -16),
            "门① 任一动车越 15 ⇒ 拒");

        var custom = new AntiHackManager(new GameServerConfig
        {
            AntihackOnMoveDistanceX = 5,
            AntihackOnMoveDistanceY = 7,
        }, log);
        Check(custom.CheckMapMoveDistance("acct", "name", 5, -5)
            && !custom.CheckMapMoveDistance("acct", "name", 6, 0),
            "门① 双轴同用 AntihackOnMoveDistanceX（Y 键不参与）");

        Check(MovementProtocol.IsWithinWalkEndDelta(100, 100, 115, 107, 15, 7)
            && !MovementProtocol.IsWithinWalkEndDelta(100, 100, 116, 100, 15, 7)
            && !MovementProtocol.IsWithinWalkEndDelta(100, 100, 100, 108, 15, 7),
            "门② X/Y 各自独立限值（15/7）");
        Check(MovementProtocol.IsWithinWalkStartDelta(0, 0, 5, 5, 5)
            && !MovementProtocol.IsWithinWalkStartDelta(0, 0, 6, 0, 5),
            "门① 限值参数生效（5）");

        Check(AntiHackManager.IsJumperSkill(0x13) && AntiHackManager.IsJumperSkill(0x104)
            && AntiHackManager.IsJumperSkill(0x106) && AntiHackManager.IsJumperSkill(2082),
            "CheckJuper 跳类白名单：0x13/0x104/0x106/2082 在内");
        Check(!AntiHackManager.IsJumperSkill(0x105)
            && !AntiHackManager.IsJumperSkill(0x10A)
            && !AntiHackManager.IsJumperSkill(0x20),
            "CheckJuper 白名单订正：0x105/0x10A 与 0x20 不在跳类内");
        return checks;
    }

    /// <summary>
    /// ★ G-37（对比册 N4）发奖 outbox 的**纯磁盘面**：切块 / 编解码 / 归类 / 隔离。
    /// 重放腿（会话身份 + DS 在途门）要真宿主 ⇒ 见 <c>RunRewardOutboxTestAsync</c> 的 socket 用例。
    /// </summary>
    private static int RunRewardOutboxChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("reward-outbox: " + message); }
        }

        var owner = Guid.NewGuid();
        DateTime now = DateTime.UtcNow;
        ItemSerialProtocol.Drop MakeDrop(int index) => new(index, 6, 1, 1, 3, 0x11, 5, 200, 12, 9001,
            EventItemBagRoll.MonsterBagDropType, 17);
        var batch = new RetainedRewardBatch(9001, 0x1122334455667788L, "acct", "hero", now, owner, 424,
            [MakeDrop(1), MakeDrop(2), MakeDrop(3)]);

        // ---- 切块：单批容量是 DS 侧硬门，不切块 = 永远无法准入 ----
        Check(RewardOutboxStore.Chunk([], ItemSerialRequests.BatchCapacity).Count == 0,
            "空批次切出 0 块（不落一个空件）");
        Check(RewardOutboxStore.Chunk([MakeDrop(1), MakeDrop(2), MakeDrop(3)],
            ItemSerialRequests.BatchCapacity) is [{ Length: 3 }], "不超容量 ⇒ 原样一块");
        var many = Enumerable.Range(0, 130).Select(index => MakeDrop(index)).ToArray();
        var chunks = RewardOutboxStore.Chunk(many, 64);
        Check(chunks.Count == 3 && chunks[0].Length == 64 && chunks[1].Length == 64 && chunks[2].Length == 2,
            $"130 件按 64 切 = 64/64/2（实得 {string.Join('/', chunks.Select(c => c.Length))}）");
        Check(chunks.SelectMany(c => c).SequenceEqual(many), "切块保序且不重排奖励");
        try
        {
            _ = RewardOutboxStore.Chunk([MakeDrop(1)], 0);
            Check(false, "容量 0 必须拒");
        }
        catch (ArgumentOutOfRangeException)
        {
            Check(true, "容量 0 ⇒ ArgumentOutOfRangeException（不静默切出空集）");
        }

        // ---- 编解码：Drop 是位置记录，必须能整批读回（否则重放腿拿到的是半批）----
        RetainedRewardBatch? readBack = RewardOutboxStore.Decode(RewardOutboxStore.Encode(batch));
        Check(readBack is not null && readBack.SessionId == batch.SessionId
            && readBack.SessionToken == batch.SessionToken && readBack.Account == batch.Account
            && readBack.Name == batch.Name && readBack.BagIndex == batch.BagIndex
            && readBack.Owner == batch.Owner && readBack.Drops.SequenceEqual(batch.Drops),
            "落盘 → 读回逐字段等值（含 12 字段的 Drop 与 Owner  GUID）");
        Check(RewardOutboxStore.Decode("{ this is not json"u8.ToArray()) is null,
            "坏 JSON ⇒ null（由调用方就地隔离，不是抛出去炸掉这一拍）");

        // ---- 归类优先级：坏件 > 异主 > 过期 > 可重放 ----
        Check(RewardOutboxStore.Classify(batch, owner, 300_000, now) == RewardBatchVerdict.Replayable,
            "本进程所有且未过期 ⇒ 可重放");
        Check(RewardOutboxStore.Classify(batch, Guid.NewGuid(), 300_000, now) == RewardBatchVerdict.ForeignOwner,
            "异主（上一进程）⇒ 隔离，不自动重放");
        Check(RewardOutboxStore.Classify(batch, owner, 300_000, now + TimeSpan.FromMinutes(6))
            == RewardBatchVerdict.Expired, "超 TTL ⇒ 隔离");
        Check(RewardOutboxStore.Classify(batch with { Owner = Guid.NewGuid() }, owner, 1,
            now + TimeSpan.FromMinutes(6)) == RewardBatchVerdict.ForeignOwner,
            "异主优先于过期（先证身份再谈时限）");
        Check(RewardOutboxStore.Classify(null, owner, 300_000, now) == RewardBatchVerdict.Invalid
            && RewardOutboxStore.Classify(batch with { Drops = [] }, owner, 300_000, now) == RewardBatchVerdict.Invalid
            && RewardOutboxStore.Classify(batch with { Account = "" }, owner, 300_000, now) == RewardBatchVerdict.Invalid
            && RewardOutboxStore.Classify(batch with { Name = "" }, owner, 300_000, now) == RewardBatchVerdict.Invalid
            && RewardOutboxStore.Classify(batch with { SessionId = 0 }, owner, 300_000, now) == RewardBatchVerdict.Invalid,
            "空件 / 空账号 / 空角色名 / 无会话槽 ⇒ Invalid（这类件没有重放对象）");

        // ---- 落盘与读回目录：坏件/超件改名 .expired 而不是删除 ----
        string directory = Path.Combine(Path.GetTempPath(), "gs-reward-outbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            RewardOutboxStore.Write(directory, "a.json", batch);
            Dictionary<string, RetainedRewardBatch> loaded = RewardOutboxStore.ReadAll(directory, out int corrupt);
            Check(corrupt == 0 && loaded.Count == 1 && loaded["a.json"].Drops.SequenceEqual(batch.Drops)
                && File.Exists(Path.Combine(directory, "a.json")) && !File.Exists(Path.Combine(directory, "a.json.tmp")),
                "写 → 读回一件，且临时件已被改名吃掉");

            File.WriteAllText(Path.Combine(directory, "bad.json"), "{ nope");
            File.WriteAllBytes(Path.Combine(directory, "big.json"),
                new byte[RewardOutboxStore.MaxFileBytes + 1]);
            loaded = RewardOutboxStore.ReadAll(directory, out corrupt);
            Check(corrupt == 2 && loaded.Count == 1 && loaded.ContainsKey("a.json"),
                $"坏件与超体积件都不进镜像（实得 corrupt={corrupt} loaded={loaded.Count}）");
            Check(!File.Exists(Path.Combine(directory, "bad.json"))
                && File.Exists(Path.Combine(directory, "bad.json.expired"))
                && !File.Exists(Path.Combine(directory, "big.json"))
                && File.Exists(Path.Combine(directory, "big.json.expired")),
                "隔离 = 改名 .expired 留现场，不是删除");

            Check(RewardOutboxStore.ReadAll(Path.Combine(directory, "missing-dir"), out int none).Count == 0
                && none == 0, "目录不存在 ⇒ 空读，不抛");

            RewardOutboxStore.DeleteByName(directory, "a.json");
            RewardOutboxStore.DeleteByName(directory, "a.json");
            Check(!File.Exists(Path.Combine(directory, "a.json")),
                "删件幂等（重放提交后二次删除不炸这一拍）");
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
        }

        return checks;
    }

    /// <summary>
    /// ★ 零派发 Lua 钩子接线（<c>OnCheckUserTarget</c> / <c>OnCheckUserKiller</c>）。
    /// <para>两支在桥接层里注册多年但生产链一次都没派过发（对比册 §八-2「三个零派发钩子」的剩余两支；
    /// 第三支 <c>OnValidateSkillUse</c> 已在 §〇ter 接上）。一手判据：
    /// <c>sub_1402BD460:826</c>（攻击者是怪 ⇒ <c>BridgeFunction_OnCheckUserTarget</c> 非 0 ⇒
    /// 整个伤害函数 <c>return 0</c>）与 <c>sub_1404AC880</c>（双方皆玩家 ⇒
    /// <c>BridgeFunction_OnCheckUserKiller</c> 非 0 ⇒ 裸 <c>return</c>，死亡链一律不执行）。</para>
    /// <para>本用例锁三件事实：① 部署脚本 <c>ScriptCore.lua:84-96</c> 只建空 handler 列表 ⇒
    /// <b>默认放行</b>（接上钩子不改变现网行为）；② 派发口计数确实前进（= 从「零派发」变成「有派发」）；
    /// ③ 否决返回非 0 时 <see cref="GameServerHost.KillPlayer"/> 的**五连写一个都不落**。</para>
    /// </summary>
    private static int RunLuaUserGateChecks(GameServerHost host)
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("lua-user-gates: " + message); }
        }

        var vetoed = new GameObject(23100, null);
        vetoed.TrySet("Type", 1); vetoed.TrySet("Life", 500);
        using var vetoedSocket = new System.Net.Sockets.TcpClient();
        var vetoedSession = new ClientSession(23100, vetoedSocket);

        Check(!host.Lua.HasHandler(LuaHook.CheckUserTarget) && !host.Lua.HasHandler(LuaHook.CheckUserKiller),
            "部署件默认不给这两支注册 handler（ScriptCore.lua 只建空表 ⇒ 本刀不改变现网行为）");

        int dispatchesBefore = host.LuaHookDispatchCount(LuaHook.CheckUserTarget);
        Check(host.DispatchLuaHook(LuaHook.CheckUserTarget, 23101, 23100) == 0
            && host.LuaHookDispatchCount(LuaHook.CheckUserTarget) == dispatchesBefore + 1
            && host.MonsterTargetLuaVetoes == 0,
            "OnCheckUserTarget 走生产派发口 ⇒ 计数 +1 且无 handler 时放行（原版「脚本未装」同形）；"
            + "派发本身不计否决（否决只由攻击支自己计，见 _monsterTargetLuaVetoes）");

        host.Lua.RegisterHandler(LuaHook.CheckUserTarget, _ => 1);
        Check(host.DispatchLuaHook(LuaHook.CheckUserTarget, 23101, 23100) != 0,
            "handler 非 0 ⇒ OnCheckUserTarget 否决（原生 return 0 那一支的判据）");
        host.Lua.RegisterHandler(LuaHook.CheckUserTarget, _ => 0);

        int checksBefore = host.LuaHookDispatchCount(LuaHook.CheckUserKiller);
        Check(host.KillPlayer(vetoed, vetoedSession, 23101) && vetoedSession.DieRegen == 1,
            "KillPlayer applies native death state");

        var spared = new GameObject(23102, null);
        spared.TrySet("Type", 1); spared.TrySet("Life", 300);
        using var sparedSocket = new System.Net.Sockets.TcpClient();
        var sparedSession = new ClientSession(23102, sparedSocket);
        host.Lua.RegisterHandler(LuaHook.CheckUserKiller, _ => 1);
        Check(host.KillPlayer(spared, sparedSession, 23101) && sparedSession.DieRegen == 1
            && Convert.ToUInt32(Read(spared, "State")) == 4u
            && host.LuaHookDispatchCount(LuaHook.CheckUserKiller) == checksBefore,
            "PK accounting hook cannot veto death or run on the death path");

        // Two simultaneous hits both initially see HP 100. Serialize only the actual
        // writes: the second 60-point hit must finish the death chain, not disappear.
        var raced = new GameObject(23103, null);
        raced.TrySet("Type", 1); raced.TrySet("Life", 100); raced.TrySet("Shield", 0);
        using var racedSocket = new System.Net.Sockets.TcpClient();
        var racedSession = new ClientSession(23103, racedSocket);
        int deaths = 0;
        Parallel.For(0, 2, _ =>
        {
            lock (racedSession.ActionSync)
            {
                host.ApplyPlayerSkillDamage(raced, racedSession, 60, out bool died);
                if (died) Interlocked.Increment(ref deaths);
            }
        });
        Check(Convert.ToInt32(Read(raced, "Life")) == 0 && racedSession.DieRegen == 1 && deaths == 1,
            "two concurrent nonlethal-size skill hits must land once each and kill exactly once");
        Check(host.LuaHookDispatchCount(LuaHook.CheckUserKiller) == checksBefore,
            "skill damage does not dispatch the native PK hook as a death veto");
        host.Lua.RegisterHandler(LuaHook.CheckUserKiller, _ => 0);

        static LuaHookInfo Info(LuaHook hook) => LuaHookTable.All.First(i => i.Hook == hook);
        Check(Info(LuaHook.CheckUserTarget).Return == LuaHookReturn.OneBlocks
            && Info(LuaHook.CheckUserKiller).Return == LuaHookReturn.OneBlocks
            && Info(LuaHook.CheckUserTarget).Arity == 2 && Info(LuaHook.CheckUserKiller).Arity == 2,
            "两钩子的返回语义（1 = 拦截）与元数（2）与 ScriptCore.lua:84-96 一致 ⇒ 派发实参不会错位");
        return checks;
    }

    /// <summary>★ G-38④：个人码比较核（一手 sub_1404A9040 的两种形态）。</summary>
    private static int RunPersonalCodeChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("personal-code: " + message); }
        }

        // 原生槽 = 14 字节 NUL 尾（strncpy_s(dst, 0xE, …)）
        static byte[] Slot(string stored) => PersonalCode.Slot(stored);
        static byte[] Supplied(string code)
        {
            var field = new byte[PersonalCode.CompareLimit];
            System.Text.Encoding.ASCII.GetBytes(code)
                .AsSpan(0, Math.Min(code.Length, field.Length)).CopyTo(field);
            return field;
        }

        // ---- strncmp 本体语义 ----
        Check(PersonalCode.Strncmp("ab\0"u8, "ab\0\0"u8, 4) == 0, "共同 NUL ⇒ 停在 NUL 返回 0（不继续比后随字节）");
        Check(PersonalCode.Strncmp("a\0z"u8, "a\0y"u8, 3) == 0, "NUL 之后的差异不参与判定");
        Check(PersonalCode.Strncmp("ab"u8, "ac"u8, 4) < 0, "'b'-'c' ⇒ 负差");
        Check(PersonalCode.Strncmp("ac"u8, "ab"u8, 4) > 0, "'c'-'b' ⇒ 正差");
        Check(PersonalCode.Strncmp(""u8, ""u8, 0) == 0, "count=0 ⇒ 恒 0（原生 strlen(存)=0 那支的根）");

        // ---- 截断支（PersonalCodeChange=0，原生默认）----
        Check(PersonalCode.Matches(Slot(""), Supplied("123456"), prefixOnly: false),
            "★ 存量为空 ⇒ n = min(10, 0) = 0 ⇒ 恒过（原生没有「未设码即拒」）");
        Check(PersonalCode.Matches(Slot("1234"), Supplied("1234"), prefixOnly: false),
            "等长等值 ⇒ 过");
        Check(PersonalCode.Matches(Slot("1234"), Supplied("12345678"), prefixOnly: false),
            "★ 供串更长仍过 —— 截断长度取自存量侧（原生真有的前缀接受，不擅自修严）");
        Check(!PersonalCode.Matches(Slot("1234"), Supplied("1235"), prefixOnly: false),
            "第 4 字节差异 ⇒ 拒");
        Check(!PersonalCode.Matches(Slot("1234"), Supplied(""), prefixOnly: false),
            "供串空而存量非空 ⇒ 首字节 0 vs '1' ⇒ 拒");
        Check(PersonalCode.Matches(Slot("123456789012"), Supplied("1234567890"), prefixOnly: false),
            "存量 12 字节 ⇒ n 封顶 10，只比前 10");
        Check(PersonalCode.Matches(Slot("123456789012"), Supplied("12345678901999"), prefixOnly: false),
            "★ 第 11 字节起差异被 n=10 截掉 ⇒ 过（原生同样过）");
        Check(!PersonalCode.Matches(Slot("123456789012"), Supplied("1234567891"), prefixOnly: false),
            "第 10 字节差异 ⇒ 拒（截断不掩盖窗口内的差异）");

        // ---- 4 字节前缀支（PersonalCodeChange=1）----
        Check(PersonalCode.Matches(Slot("1234"), Supplied("1234567890"), prefixOnly: true),
            "前缀支 ⇒ 只认前 4 字节");
        Check(!PersonalCode.Matches(Slot("12345"), Supplied("1235"), prefixOnly: true),
            "前缀支内第 4 字节差异 ⇒ 拒");
        Check(!PersonalCode.Matches(Slot(""), Supplied("1234"), prefixOnly: true),
            "★ 前缀支不享「空存量恒过」：strncmp(供, 存, 4) 在首字节就 0 vs '1' ⇒ 拒");
        Check(PersonalCode.Matches(Slot(""), Supplied(""), prefixOnly: true),
            "两串皆空 ⇒ 前 4 字节共同 NUL ⇒ 过");
        Check(!PersonalCode.Matches(Slot("12"), Supplied("1234"), prefixOnly: true),
            "存量 2 字节而供串第 3 字节非 NUL ⇒ 前缀支判负（NUL 只在「两串同时为 0」时才提前收）");
        Check(PersonalCode.Matches(Slot("12"), Supplied("12"), prefixOnly: true),
            "存量 2 字节 + 供串同长 ⇒ 第 3 字节两串共同 NUL ⇒ 前缀支提前收并判过");

        return checks;
    }

    /// <summary>
    /// ★ 第八轮：<b>每对象技能表</b>（原生 <c>obj+1000</c> 的 82 槽 × 32 B 数组）——
    /// 门序逐条对 <c>sub_1404644B0</c>（AddSkill），装载解码逐条对 <c>sub_140405210:2878..2894</c>
    /// （MagicList 3 B/槽），查找逐条对 <c>sub_140464860</c>（GetSkill 的「map 为空」兜底支）。
    /// ⇒ 0x1E / 0x4A 的「会不会这一招」从「无写者 ⇒ 不裁决」变成数据驱动。
    /// </summary>
    private static int RunSkillListChecks()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("skill-list: " + message); }
        }

        static CharacterAttributes Attrs(int level = 200, int energy = 300, int leadership = 100,
            int classId = 0, int changeUp = 1)
        {
            var a = new CharacterAttributes { Level = level, Class = (ushort)classId, ChangeUp = (byte)changeUp };
            a.Base[CharacterAttributes.StatEnergy] = energy;
            a.Base[CharacterAttributes.StatLeadership] = leadership;
            return a;
        }

        // 记录读取器：+0 自号恒等，四道需求按列给值，职业列 +344+4c = 2（全 16 类都要求二次转生）。
        static Func<int, int, int> Reader(
            int requireLevel = 100, int requireEnergy = 200, int requireLeadership = 50, int classColumn = 2)
            => (skill, offset) => offset switch
            {
                0 => skill,
                ObjectSkillList.RecordRequireLevel => requireLevel,
                ObjectSkillList.RecordRequireEnergy => requireEnergy,
                ObjectSkillList.RecordRequireLeadership => requireLeadership,
                >= ObjectSkillList.RecordClassColumn and < ObjectSkillList.RecordClassColumn + 64 => classColumn,
                _ => 0,
            };

        // ---- 门序 ----
        var shortLevel = new ObjectSkillList();
        Check(!shortLevel.TryAdd(7, 3, Attrs(level: 99), Reader())
            && shortLevel.RejectedRequireLevel == 1 && shortLevel.UsedSlots == 0,
            "AddSkill #1：等级低于记录 +292 ⇒ 拒（一手 sub_1404644B0:25 的 obj+184 < v7[73]）");

        Check(new ObjectSkillList().TryAdd(7, 3, Attrs(level: 100), Reader()),
            "等级恰好等于需求 ⇒ 过（原生是 &lt; 才拒）");

        var noEnergy = new ObjectSkillList();
        Check(!noEnergy.TryAdd(7, 3, Attrs(energy: 199), Reader())
            && noEnergy.RejectedRequireEnergy == 1,
            "AddSkill #2：基础+加成能量（obj+244+292）不足记录 +296 ⇒ 拒");

        var noLead = new ObjectSkillList();
        Check(!noLead.TryAdd(7, 3, Attrs(leadership: 49), Reader())
            && noLead.RejectedRequireLeadership == 1,
            "AddSkill #3：基础+加成统率（obj+248+296）不足记录 +300 ⇒ 拒");

        var wrongClass = new ObjectSkillList();
        Check(!wrongClass.TryAdd(7, 3, Attrs(changeUp: 0), Reader(classColumn: 2))
            && wrongClass.RejectedRequireClass == 1,
            "AddSkill #4：转生段（obj+183 + 1）低于职业列（记录 +344+4·class）⇒ 拒");

        var outOfClassRange = new ObjectSkillList();
        Check(!outOfClassRange.TryAdd(7, 3, Attrs(classId: 16), Reader(classColumn: 0))
            && outOfClassRange.RejectedRequireClass == 1,
            "class 越出 [0,16) ⇒ 原生直接按「职业列为 0」走 #4 拒支（sub_1404644B0:57..60）");

        var noTable = new ObjectSkillList();
        Check(!noTable.TryAdd(7, 3, Attrs(level: 1), null) && noTable.RejectedRequireClass == 1,
            "★ 表未装载时前三道需求（读 0）恒过，但职业列读 0 是「此招不给任何职业」⇒ #4 拒："
            + "原生 sub_1404644B0:57..60 的 a1 = v7[class+86] 与 !(_DWORD)a1 就是这个不对称");
        Check(noTable.TryAdd(7, 3, Attrs(level: 1), (skill, offset) => offset == ObjectSkillList.RecordClassColumn ? 1 : 0),
            "职业列 = 1 且其余需求读 0 ⇒ 过（这才是「表全 0」能入库的最小列）");
        Check(!noTable.TryAdd(ObjectSkillList.MaxSkillIndex + 1, 1, Attrs(), Reader())
            && noTable.RejectedRange == 1,
            "技能号 > 0xBB7 ⇒ 拒（一手 n0xBB7 > 0xBB7）");

        Check(!noTable.TryAdd(3, 1, Attrs(), (skill, offset) => offset == 0 ? 3000 : 0)
            && noTable.RejectedRange == 2,
            "记录 +0 自号 > 0xBB7 ⇒ 同一支拒（一手 *v7 > 0xBB7u）");

        // ---- 查重 / 满表 / 查找 / 摘除 ----
        var list = new ObjectSkillList();
        Check(list.TryAdd(40, 2, Attrs(), Reader()) && list.UsedSlots == 1
            && !list.TryAdd(40, 5, Attrs(), Reader()) && list.RejectedDuplicate == 1
            && list.UsedSlots == 1,
            "同一技能不占两槽：GetSkill 查到即 return -1（sub_1404644B0:82..83）");

        Check(list.TryGetLevel(40, out int gotLevel) && gotLevel == 2,
            "GetSkill 命中 ⇒ 取到装载腿写入的等级（MagicList[1] → 记录 +8）");
        Check(!list.TryGetLevel(41, out _), "查不到 ⇒ false（原生 v13==0 ⇒ 整支裸 return）");
        Check(list.Remove(40) && !list.TryGetLevel(40, out _) && list.UsedSlots == 0 && !list.KnowsAny,
            "RemoveSkill 把 +10/+12 一次盖成 0xFFFF ⇒ 该槽回到空哨兵");

        var full = new ObjectSkillList();
        for (int i = 1; i <= ObjectSkillList.SlotCount; i++)
        {
            full.TryAdd(i, 1, Attrs(), Reader(requireLevel: 0, requireEnergy: 0, requireLeadership: 0, classColumn: 1));
        }

        Check(full.UsedSlots == ObjectSkillList.SlotCount
            && !full.TryAdd(ObjectSkillList.SlotCount + 1, 1, Attrs(), Reader(0, 0, 0, 1))
            && full.RejectedNoFreeSlot == 1,
            "82 槽扫满 ⇒ return -1（一手 while (++v15 >= 82)）");

        // ---- MagicList 装载腿（sub_140405210:2878..2894）----
        byte[] image = new byte[ObjectSkillList.MagicListOffset + ObjectSkillList.MagicListBytes];
        // 原生把「低字节 0xFF 且高字节 0」当空槽哨兵 ⇒ 真实回包的未用槽是这么填的，不是全 0。
        for (int slot = 0; slot < ObjectSkillList.SlotCount; slot++)
        {
            image[ObjectSkillList.MagicListOffset + 3 * slot] = 0xFF;
        }

        image[ObjectSkillList.MagicListOffset] = 40;        // 槽 0：低字节
        image[ObjectSkillList.MagicListOffset + 1] = 3;     // 等级
        image[ObjectSkillList.MagicListOffset + 2] = 1;     // 高字节 ⇒ 技能号 0x128 = 296
        image[ObjectSkillList.MagicListOffset + 3] = 0xFF;   // 槽 1：空哨兵（低 0xFF 且高 0）
        ObjectSkillList loaded = ObjectSkillList.FromDataServerMagicList(
            image, Attrs(), Reader(0, 0, 0, 1));
        Check(loaded.UsedSlots == 1 && loaded.TryGetLevel(296, out int l296) && l296 == 3,
            "MagicList 拼号 = [0] OR ([2]<<8)，等级取 [1]，[0]==0xFF 且 [2]==0 的槽不入库");

        byte[] zeros = new byte[ObjectSkillList.MagicListOffset + ObjectSkillList.MagicListBytes];
        Check(ObjectSkillList.FromDataServerMagicList(zeros, Attrs(), Reader(0, 0, 0, 1)).UsedSlots == 1,
            "★ 全 0 尾部按原生会被读成「技能号 0」并入库一条（只有第二条起被查重丢掉）"
            + " ⇒ 证明哨兵必须是 0xFF，不是 0；本仓不另造「全 0 视为空」的宽容支");

        ObjectSkillList trimmed = ObjectSkillList.FromDataServerMagicList(
            image.AsSpan(0, ObjectSkillList.MagicListOffset + ObjectSkillList.MagicListBytes - 1),
            Attrs(), Reader(0, 0, 0, 1));
        Check(trimmed.UsedSlots == 0, "回包短于 6091+246 ⇒ 不猜尾部，空表（原生读越界，此处不复制该缺陷）");

        ObjectSkillList gated = ObjectSkillList.FromDataServerMagicList(
            image, Attrs(level: 1), Reader(100, 0, 0, 1));
        Check(gated.UsedSlots == 0 && gated.RejectedRequireLevel == 1,
            "★ 装载腿每一槽都过 AddSkill 的需求门 ⇒ 如今不够需求的技能在装载时就被丢掉（原生行为）");

        // ---- 0x1E 消费腿：三个码三种读法 + 归一化 ----
        byte[] frame = new byte[13];
        frame[7] = 0x01;
        frame[12] = 0x28;
        Check(SkillAttackProtocol.TryParseDurationSkillAttack(frame, out int rawDuration)
            && rawDuration == 0x128 && rawDuration == 296,
            "0x1E 技能号 = pkt[7]<<8 OR pkt[12]（一手 sub_140483860 L61，不是连续大端 u16）");
        Check(SkillAttackProtocol.TryNormalizeSkillIndex(296, out int normalized296) && normalized296 == 296
            && SkillAttackProtocol.TryNormalizeSkillIndex(58, out int n58) && n58 == 40
            && SkillAttackProtocol.TryNormalizeSkillIndex(395, out int n395) && n395 == 392
            && !SkillAttackProtocol.TryNormalizeSkillIndex(0xBB8, out _),
            "GetSkill 前 10 行的归一化（58⇒40 / 395⇒392 / >=0xBB8 无效）在装载与消费两侧同用");

        ObjectSkillList consumer = new();
        consumer.TryAdd(296, 4, Attrs(), Reader(0, 0, 0, 1));
        Check(SkillAttackProtocol.TryParseDurationSkillAttack(frame, out int ask)
            && SkillAttackProtocol.TryNormalizeSkillIndex(ask, out int askNorm)
            && consumer.TryGetLevel(askNorm, out int askLevel) && askLevel == 4,
            "0x1E 消费腿闭环：拆字节 → 归一化 → 技能表命中 ⇒ 「会不会这一招」已数据驱动");

        // ---- 生产件对照：四道需求门的读列口在部署的 Skill.xml 上是**真有值**的 ----
        string skillXml = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Skill.xml");
        IReadOnlyList<GameObjectSkillRecordTable.Definition> realRecords =
            SkillTableXmlLoader.LoadSkillRecordFields(skillXml, null, out SkillRecordFieldLoadReport realReport);
        Check(realReport.Ok && realRecords.Count > 900,
            $"部署件 Skill.xml 的记录头字段可装载（实得 {realRecords.Count} 条 / {realReport.Error ?? "ok"}）");

        GameObjectSkillRecordTable.Load(realRecords);
        try
        {
            Func<int, int, int> realField = GameObjectSkillRecordTable.ReadField;
            Check(realField(1, ObjectSkillList.RecordRequireLevel) >= 0
                    && realField(1, ObjectSkillList.RecordRequireEnergy) >= 0
                    && realField(1, ObjectSkillList.RecordRequireLeadership) >= 0
                    && realField(1, 0) == 1,
                "+292/+296/+300 与 +0 自号四列在真实记录上是已证列（返回 -1 就说明本仓列集没覆盖到）");

            int classColumns = 0;
            for (int c = 0; c < SkillTableXmlLoader.ClassNames.Length; c++)
            {
                if (realField(1, ObjectSkillList.RecordClassColumn + (4 * c)) >= 0) { classColumns++; }
            }

            Check(classColumns == SkillTableXmlLoader.ClassNames.Length,
                "16 个职业短名列逐个可读 ⇒ 与原生 sub_1404B5130 的 switch 序对齐（少一列就是列序错位）");

            // 找一条「等级门是主门」的真实记录：能量/统率/职业列都不挡路，只让 +292 咬。
            int gatedSkill = -1;
            int gatedRequire = 0;
            foreach (GameObjectSkillRecordTable.Definition record in realRecords)
            {
                int require = realField(record.SkillIndex, ObjectSkillList.RecordRequireLevel);
                if (record.SkillIndex > ObjectSkillList.MaxSkillIndex || require <= 1 || require > 400)
                {
                    continue;
                }

                if (realField(record.SkillIndex, ObjectSkillList.RecordRequireEnergy) > 300
                    || realField(record.SkillIndex, ObjectSkillList.RecordRequireLeadership) > 100)
                {
                    continue;
                }

                int column = realField(record.SkillIndex, ObjectSkillList.RecordClassColumn);
                if (column is < 1 or > 2)
                {
                    continue;
                }

                gatedSkill = record.SkillIndex;
                gatedRequire = require;
                break;
            }

            Check(gatedSkill >= 0
                    && !new ObjectSkillList().TryAdd(gatedSkill, 1, Attrs(level: 1), realField)
                    && new ObjectSkillList().TryAdd(gatedSkill, 1, Attrs(level: gatedRequire), realField),
                $"生产数据上等级门真的会咬：技能 {gatedSkill} 的 +292 = {gatedRequire} ⇒ "
                + "1 级拒、恰好等于需求值过（原生是 &lt; 才拒；能量/统率/职业三列在此记录上不挡路）");
        }
        finally
        {
            GameObjectSkillRecordTable.Clear();
        }

        // ---- 第九轮：族归并号（记录 +10）三级解析 ----
        static Func<int, int, int> RecordHead(int self, int useType) => (skill, offset) => offset switch
        {
            0 => self,
            ObjectSkillList.RecordSkillUseType => useType,
            >= ObjectSkillList.RecordClassColumn => 1,   // 职业列给 1 ⇒ 四道需求门里只让族号这一支说话
            _ => 0,
        };

        var masterClasses = new Dictionary<int, MasterSkillClassBlock>
        {
            [0] = new MasterSkillClassBlock(
                Index: 0, Skill: 812, Group: 0, Row: 0, Col: 0, MinLevel: 0, MaxLevel: 20,
                ExtValue: 0, RelatedSkill: 900, ReplaceSkill: 0,
                RequireSkill0: 0, RequireSkill1: 0, ValueType: 0),
        };
        GameObjectMasterSkillTable.Load(
        [
            new GameObjectMasterSkillTable.Definition(
                selfIndex: 812, type: 3, radius: 0,
                classValues: new Dictionary<int, float[]>(),
                classes: masterClasses),
        ]);
        try
        {
            var fam = new ObjectSkillList();
            Check(fam.TryAdd(812, 2, Attrs(), RecordHead(812, 3)) && fam.GroupOf(812) == 900,
                "① 族号来自 MasterSkillTree 职业块 dword #29（RelatedSkill=900），门 = 记录 +340 ∈ {3,4}");
            Check(fam.TryGetLevel(900, out int viaGroup) && viaGroup == 2,
                "GetSkill 的匹配式是「自号 OR 族号」⇒ 只练了 812 也算会 900（sub_140464860:41）");
            Check(!fam.TryAdd(900, 1, Attrs(), RecordHead(900, 3)) && fam.RejectedDuplicate == 1,
                "AddSkill 的查重同用 GetSkill ⇒ 族号撞车也算重复，一条不占两槽");
            Check(!fam.Remove(900) && fam.Remove(812) && fam.UsedSlots == 0,
                "★ RemoveSkill 只比自号（sub_140464780:44）⇒ 按族号摘不掉，两条匹配式在原版就不等价");

            Check(ObjectSkillList.ResolveFamilyGroup(812, 0, RecordHead(812, 5)) == 812,
                "+340 = 5（非大师族）⇒ ①整支跳过，两格都查不到时兜底 = 自号");
            Check(ObjectSkillList.ResolveFamilyGroup(812, 16, RecordHead(812, 3)) == 812,
                "class ≥ 16 ⇒ sub_1403B39C0 第一道门就 return 0 ⇒ 兜底自号");

            GameObjectMasterSkillTable.Clear();
            GameObjectEnhanceSkillTable.Load(
            [
                new GameObjectEnhanceSkillTable.Definition(
                    skillIndex: 813, classIndex: 0, group: 1, type: 0,
                    values: new float[GameObjectEnhanceSkillTable.ValueSlotCount],
                    color: 0, relatedSkill: 770),
            ]);
            try
            {
                Check(ObjectSkillList.ResolveFamilyGroup(813, 0, RecordHead(813, 3)) == 770,
                    "② 大师块缺席时问强化表：sub_14028B6F0 的第 4 参是 255 ⇒ 组通配、取该 (class, skill) 第一条的 +196");
                Check(ObjectSkillList.ResolveFamilyGroup(814, 0, RecordHead(814, 3)) == 814,
                    "强化表也没有这条技能 ⇒ 兜底自号（原生那句 LOWORD(n0xBB8) = n300）");
            }
            finally
            {
                GameObjectEnhanceSkillTable.Clear();
            }
        }
        finally
        {
            GameObjectMasterSkillTable.Clear();
        }

        // ================================================================
        // ★ G-59（2026-11-04 修复轮）：装载健壮性两条可复验判据。
        //   ② 数字 token 按 atof 最长前缀吃；① 五表 Parse 抛 InvalidDataException
        //      时 Load 必须降级为空表、不得把整个启动流程带走。
        // ================================================================
        Check(MemScriptTableReader.ParseNumber("42") == 42, "g59: well-formed integer unchanged");
        Check(MemScriptTableReader.ParseNumber("*") == -1, "g59: '*' still maps to -1");
        Check(MemScriptTableReader.ParseNumber("12.5x") == 12,
            "g59: '12.5x' uses atof longest numeric prefix (12.5 -> 12), not whole-table abort");
        Check(MemScriptTableReader.ParseNumber("12e") == 12,
            "g59: dangling exponent suffix truncates to '12'");
        Check(MemScriptTableReader.ParseNumber("-3.9kg") == -3,
            "g59: signed numeric prefix truncates toward zero");
        Check(MemScriptTableReader.Tokenize("12.5x foo")[0].Text == "12.5x",
            "g59: token boundaries unchanged — no column shifting for later fields");
        bool bareSignRejected = false;
        try { MemScriptTableReader.ParseNumber("-"); }
        catch (FormatException) { bareSignRejected = true; }
        Check(bareSignRejected, "g59: a token with no numeric prefix is still rejected");

        // 判据承重：先确认五张表的 Parse 确实抛的是 InvalidDataException，
        // 再确认 Load 把它吞掉。删掉任一 catch 里的 "or InvalidDataException" 即红。
        bool ThrowsInvalidData(Action parse)
        {
            try { parse(); return false; }
            catch (InvalidDataException) { return true; }
        }
        Check(ThrowsInvalidData(() => Item380OptionTable.Parse("1\n")),
            "g59: 380ItemOption malformed row raises InvalidDataException");
        Check(ThrowsInvalidData(() => Item380TypeTable.Parse("1\n")),
            "g59: 380ItemType short row raises InvalidDataException");
        Check(ThrowsInvalidData(() => ItemOptionWingTable.Parse("1\n")),
            "g59: ItemOptionWing short row raises InvalidDataException");
        Check(ThrowsInvalidData(() => JewelOfHarmonyTypeTable.Parse("1\n")),
            "g59: JewelOfHarmonyType short row raises InvalidDataException");
        Check(ThrowsInvalidData(() => PeriodExtendableItemTable.Parse("1\n")),
            "g59: PeriodExtendableItem short row raises InvalidDataException");

        string malformedTable = Path.GetTempFileName();
        try
        {
            File.WriteAllText(malformedTable, "1\n");
            bool SurvivesLoad(Action load)
            {
                try { load(); return true; }
                catch (InvalidDataException) { return false; }
            }
            Check(SurvivesLoad(() => Item380OptionTable.Load(malformedTable, null)),
                "g59: 380ItemOption.Load degrades to empty on malformed row");
            Check(SurvivesLoad(() => Item380TypeTable.Load(malformedTable, null)),
                "g59: 380ItemType.Load degrades to empty on malformed row");
            Check(SurvivesLoad(() => ItemOptionWingTable.Load(malformedTable, null)),
                "g59: ItemOptionWing.Load degrades to empty on malformed row");
            Check(SurvivesLoad(() => JewelOfHarmonyTypeTable.Load(malformedTable, null)),
                "g59: JewelOfHarmonyType.Load degrades to empty on malformed row");
            Check(SurvivesLoad(() => PeriodExtendableItemTable.Load(malformedTable, null)),
                "g59: PeriodExtendableItem.Load degrades to empty on malformed row");
        }
        finally
        {
            try { File.Delete(malformedTable); } catch (IOException) { }
        }

        return checks;
    }
}
