namespace MuServer.GameServer;

/// <summary>AntiHack BasicDelay regression checks from recovered 0x1402BBC70 and Common.dat.</summary>
internal static class SelfTestAntiHackGaps
{
    public static int Run()
    {
        int checks = 0;
        void Assert(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("AntiHack gap self-test failed: " + message);
        }

        static ClientSession Session(ushort classIndex = 0) => new(23000, new System.Net.Sockets.TcpClient())
        {
            AccountId = "a",
            CharacterName = "one",
            SessionClass = classIndex,
        };

        var defaults = new GameServerConfig();
        Assert(defaults.AntihackBasicDelayToleranceByClass.Length == 16
            && defaults.AntihackBasicDelayToleranceByClass.All(value => value == 100),
            "programmatic defaults contain all 16 native class tolerances, in milliseconds");
        Assert(!ReferenceEquals(defaults.AntihackBasicDelayToleranceByClass,
            new GameServerConfig().AntihackBasicDelayToleranceByClass),
            "default class tables are not shared between configurations");
        var manager = new AntiHackManager(defaults, log: null!);
        using var first = Session();
        Assert(manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_000), "first cast seeds the timestamp");
        Assert(!manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_000),
            "same-millisecond repeat is rejected even with logging disabled");
        Assert(!manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_099), "99ms is below default 100ms");
        Assert(manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_100),
            "exact 100ms boundary passes; denied requests did not refresh the timestamp");
        Assert(!manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_199),
            "accepted boundary cast refreshes the timestamp");
        Assert(manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_201), "101ms also passes without seconds rounding");
        Assert(manager.CheckAllowSendSkillAt(first, 21, 1, 0, 10_201), "another skill has its own table entry");
        Assert(!manager.CheckAllowSendSkillAt(first, 21, 0, 0, 10_201),
            "non-type3 calls share the same skill entry regardless of skillType");

        using var otherCharacter = Session();
        otherCharacter.CharacterName = "two";
        Assert(manager.CheckAllowSendSkillAt(otherCharacter, 20, 1, 0, 10_201),
            "another character does not inherit the first character's timestamp");
        using var reused = Session();
        Assert(manager.CheckAllowSendSkillAt(reused, 20, 1, 0, 10_201),
            "same account, name and numeric slot still have separate connection lifetimes");
        first.CharacterName = "two";
        Assert(manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_201),
            "changing characters on a connection selects a different table");
        first.CharacterName = "one";
        first.AccountId = "b";
        Assert(manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_201),
            "different account identity cannot inherit a same-named character's timestamp");
        first.AccountId = "a";
        Assert(!manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_201),
            "returning to the original identity preserves its timestamp");

        Assert(manager.CheckAllowSendSkillAt(first, 22, 1, 0, 20_000), "seed tDel test");
        Assert(!manager.CheckAllowSendSkillAt(first, 22, 1, 24, 20_075),
            "75ms elapsed plus 24ms queue delay is below 100ms");
        Assert(manager.CheckAllowSendSkillAt(first, 22, 1, 25, 20_075),
            "75ms elapsed plus 25ms queue delay reaches the exact boundary");
        Assert(!manager.CheckAllowSendSkillAt(first, 22, 1, 0, 20_174),
            "accepted timestamp stores now, not now plus tDel");
        Assert(manager.CheckAllowSendSkillAt(first, 22, 1, 0, 20_175),
            "tDel does not move the next last-cast baseline");

        Assert(manager.CheckAllowSendSkillAt(first, 23, 1, 0, 30_000), "seed sentinel test");
        Assert(!manager.CheckAllowSendSkillAt(first, 23, 1, -1, 30_001),
            "tDel=-1 alone is not a bypass: adjusted elapsed is zero");
        Assert(!manager.CheckAllowSendSkillAt(first, 23, 1, -4, 30_002),
            "adjusted -2 is rejected; only adjusted -1 is exceptional");
        Assert(manager.CheckAllowSendSkillAt(first, 23, 1, -3, 30_002),
            "adjusted time exactly -1 takes the native bypass branch");
        Assert(!manager.CheckAllowSendSkillAt(first, 23, 1, 0, 30_101),
            "sentinel acceptance refreshes the timestamp");
        Assert(manager.CheckAllowSendSkillAt(first, 23, 1, 0, 30_102),
            "sentinel acceptance still permits the next exact 100ms boundary");

        Assert(manager.CheckAllowSendSkillAt(first, 90, 3, 0, 40_000), "type3 seeds entry zero");
        Assert(!manager.CheckAllowSendSkillAt(first, 99, 3, 0, 40_099), "all type3 skills alias entry zero");
        Assert(!manager.CheckAllowSendSkillAt(first, 0, 1, 0, 40_099), "type3 aliases ordinary skill zero too");
        Assert(manager.CheckAllowSendSkillAt(first, 90, 1, 0, 40_099),
            "type3 does not seed its incoming nonzero skill index");
        Assert(manager.CheckAllowSendSkillAt(reused, 99, 3, 0, 40_099), "type3 entry zero is session-local");
        Assert(manager.CheckAllowSendSkillAt(first, 99, 3, 0, 40_100), "type3 exact boundary passes");

        manager.ForgetSession(first);
        manager.ForgetSession(first);
        Assert(manager.CheckAllowSendSkillAt(first, 90, 1, 0, 40_100), "session cleanup removes ordinary skill entries");
        Assert(manager.CheckAllowSendSkillAt(first, 99, 3, 0, 40_100), "session cleanup removes the type3 entry");
        Assert(!manager.CheckAllowSendSkillAt(reused, 99, 3, 0, 40_100), "cleanup leaves other sessions untouched");
        first.CharacterName = "two";
        Assert(manager.CheckAllowSendSkillAt(first, 20, 1, 0, 10_201),
            "cleanup removes previous character identities on the same session");
        first.SessionClass = 16;
        Assert(!manager.CheckAllowSendSkillAt(first, 24, 1, 0, 50_000), "out-of-range class cannot bypass the gate");
        first.SessionClass = 0;
        Assert(!manager.CheckAllowSendSkillAt(first, 3000, 1, 0, 50_000), "native skill table ends at 2999");
        Assert(!manager.CheckAllowSendSkillAt(first, -1, 1, 0, 50_000), "negative skill index is rejected");

        // ---- sub_1402BCD80 CheckJuper：跳跃支全门序 ----
        static AntiHackManager.JumperTarget JumpTarget(
            int index = 7, int map = 3, int x = 11, int y = 10, float life = 1f, int state = 2)
            => new(index, map, x, y, life, state);

        static int SkillField(int skill, int offset) => offset switch
        {
            0 => skill,
            272 => 5,
            _ => -1,
        };

        bool Jump(
            int frameX = 12, int frameY = 10, int frameSkill = 0x13, int targetSlot = 7,
            int temporal = 0x13, int castTarget = 7, int selfMap = 3,
            int currentX = 10, int currentY = 10,
            Func<int, AntiHackManager.JumperTarget?>? target = null,
            Func<int, int, int>? field = null)
            => manager.CheckJuper(5, selfMap, currentX, currentY, frameX, frameY,
                frameSkill, targetSlot, temporal, castTarget,
                target ?? (_ => JumpTarget()), field ?? SkillField);

        Assert(Jump(), "jump: whitelisted skill within +272 range and matching target passes");
        Assert(!Jump(frameX: 10, frameY: 10), "jump: zero displacement is rejected before range checks");
        Assert(!Jump(targetSlot: 0), "jump: target slot 0 is outside [1,0x658F]");
        Assert(!Jump(targetSlot: 0x6590), "jump: target slot above 0x658F is rejected");
        Assert(!Jump(targetSlot: 8, target: _ => null), "jump: missing target object is rejected");
        Assert(!Jump(target: _ => JumpTarget(index: 5)), "jump: target equal to caster is rejected");
        Assert(!Jump(target: _ => JumpTarget(map: 4)), "jump: target on another map is rejected");
        Assert(!Jump(target: _ => JumpTarget(life: 0f)), "jump: target with Life==0 is rejected");
        Assert(!Jump(target: _ => JumpTarget(state: 1)), "jump: target State!=2 is rejected");
        Assert(!Jump(frameSkill: 0x105, temporal: 0x105), "jump: 0x105 is not in the native whitelist");
        Assert(AntiHackManager.IsJumperSkill(0x104) && AntiHackManager.IsJumperSkill(0x106)
            && !AntiHackManager.IsJumperSkill(0x10A) && !AntiHackManager.IsJumperSkill(0x10C),
            "jump: 0x104/0x106 admitted, 0x10A/0x10C rejected");
        Assert(!Jump(frameSkill: 0x106, temporal: 0x13), "jump: frame skill must equal obj+5040");

        static int SmallRange(int skill, int offset) => offset switch
        {
            0 => skill,
            272 => 2,
            _ => -1,
        };
        Assert(!Jump(frameX: 13, field: SmallRange), "jump: distance 3 > Range 2 is rejected");
        Assert(Jump(frameX: 12, field: SmallRange), "jump: distance 2 == Range 2 passes");
        Assert(!Jump(field: (skill, offset) => offset == 0 ? 3000 : 5),
            "jump: skill record self index >0xBB7 is rejected");
        Assert(!Jump(field: (skill, offset) => offset == 0 ? skill : -1),
            "jump: missing +272 Range fails closed");
        Assert(!Jump(castTarget: 8), "jump: cast target 8 != frame target 7 is rejected");
        Assert(Jump(castTarget: -1), "jump: cast target -1 means no target restriction");
        Assert(Jump(frameSkill: 651, temporal: 651, targetSlot: 0, castTarget: 8,
                target: _ => throw new InvalidOperationException("651 must not resolve a target")),
            "jump: 651 skips target object checks and uses plain distance");
        Assert(!Jump(frameX: 13, frameSkill: 651, temporal: 651, targetSlot: 0, field: SmallRange),
            "jump: 651 still enforces +272 Range");
        Assert(Jump(frameSkill: 651, temporal: 651, targetSlot: 0x6590),
            "jump: 651 does not require a valid target slot");
        Assert(!Jump(frameSkill: 651, temporal: 651, targetSlot: 0x6590, frameX: 13, field: SmallRange),
            "jump: 651 still rejects distance above Range even with an invalid target slot");

        byte[] positionFrame =
            [0xC1, 0x0A, 0x10, 0x0A, 0x00, 0x0A, 0x13, 0x00, 0x07, 0x00];
        Assert(MovementProtocol.TryParseJumpPositionFrame(
                positionFrame, out byte frameX, out byte frameY, out int frameSkill, out int targetSlot)
            && frameX == 10 && frameY == 10 && frameSkill == 0x13 && targetSlot == 7,
            "0x10 frame: [3]=X [4]<<8|[6]=skill [5]=Y [8..9]=target (u16 LE)");
        Assert(!MovementProtocol.TryParseJumpPositionFrame(
                positionFrame.AsSpan(0, 9), out _, out _, out _, out _),
            "0x10 frame: fewer than 10 bytes cannot carry skill/target");
        Assert(MovementProtocol.IsJumpExemptPoint(123, 0xBE, 65)
            && MovementProtocol.IsJumpExemptPoint(127, 0xA7, 62)
            && !MovementProtocol.IsJumpExemptPoint(122, 0xBE, 65)
            && !MovementProtocol.IsJumpExemptPoint(123, 0xBF, 65),
            "0x10 exempt point: maps 123..127 at (0xBE,65)/(0xA7,62) only");

        string temp = Path.Combine(Path.GetTempPath(), "gs-antihack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string path = Path.Combine(temp, "GameServerInfo - Common.dat");
            Assert(GameServerConfig.Load(path).AntihackBasicDelayToleranceByClass.SequenceEqual(
                defaults.AntihackBasicDelayToleranceByClass), "missing Common.dat uses native 100ms defaults");
            File.WriteAllText(path, "[GameServerInfo]\n");
            Assert(GameServerConfig.Load(path).AntihackBasicDelayToleranceByClass.SequenceEqual(
                defaults.AntihackBasicDelayToleranceByClass), "missing class keys use native 100ms defaults");

            File.WriteAllText(path, "[GameServerInfo]\nAntihackOnTeleportDistanceX=9\nAntihackOnTeleportDistanceY=11\n");
            GameServerConfig teleport = GameServerConfig.Load(path);
            Assert(teleport.AntihackOnTeleportDistanceX == 9 && teleport.AntihackOnTeleportDistanceY == 11,
                "AntihackOnTeleportDistanceX/Y load independently from AntihackOnMoveDistance keys");
            Assert(teleport.AntihackOnMoveDistanceX == 15 && teleport.AntihackOnMoveDistanceY == 15,
                "teleport keys do not leak into the 0xD7 move-distance keys");

            // Independent expected order from sub_1404B5130; exercise the actual file loader and consumer.
            string[] prefixes = ["DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL", "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS"];
            File.WriteAllText(path, "[GameServerInfo]\n" + string.Join("\n", prefixes.Select((prefix, i) =>
                $"{prefix}AntihackBasicDelayTolerance={101 + i * 17}")));
            GameServerConfig custom = GameServerConfig.Load(path);
            var customManager = new AntiHackManager(custom, log: null!);
            for (ushort i = 0; i < prefixes.Length; i++)
            {
                int tolerance = 101 + i * 17;
                Assert(custom.AntihackBasicDelayToleranceByClass[i] == tolerance, $"{prefixes[i]} key maps to Class {i}");
                using var player = Session(i);
                player.MapNumber = 244;
                Assert(customManager.CheckAllowSendSkillAt(player, 20, 1, 0, 100_000), $"seed class {i}");
                Assert(!customManager.CheckAllowSendSkillAt(player, 20, 1, 0, 100_000 + tolerance - 1),
                    $"class {i} rejects tolerance minus one millisecond");
                player.MapNumber = 0;
                Assert(customManager.CheckAllowSendSkillAt(player, 20, 1, 0, 100_000 + tolerance),
                    $"class {i} accepts its own exact threshold, independent of map");
                customManager.ForgetSession(player);
            }

            using var wizard = Session(0);
            using var knight = Session(1);
            Assert(customManager.CheckAllowSendSkillAt(wizard, 30, 1, 0, 200_000)
                && customManager.CheckAllowSendSkillAt(knight, 30, 1, 0, 200_000), "seed two different classes");
            Assert(customManager.CheckAllowSendSkillAt(wizard, 30, 1, 0, 200_101)
                && !customManager.CheckAllowSendSkillAt(knight, 30, 1, 0, 200_101),
                "same elapsed time passes DW 101ms but rejects DK 118ms");
            Assert(customManager.CheckAllowSendSkillAt(knight, 30, 1, 0, 200_118), "DK rejection did not refresh its timestamp");
            knight.SessionClass = 0;
            Assert(customManager.CheckAllowSendSkillAt(knight, 30, 1, 0, 200_219),
                "consumer reads the current session Class rather than a cached class or map");

            File.WriteAllText(path, "[Other]\nDWAntihackBasicDelayTolerance=1\n[GameServerInfo]\n"
                + "AntihackBasicDelayTolerance=0\nFEAntihackBasicDelayTolerance=0\nCSAntihackBasicDelayTolerance=237\n");
            GameServerConfig partial = GameServerConfig.Load(path);
            Assert(partial.AntihackBasicDelayToleranceByClass[0] == 100
                && partial.AntihackBasicDelayToleranceByClass[1] == 100,
                "unprefixed key and wrong section cannot override class defaults");
            Assert(partial.AntihackBasicDelayToleranceByClass[2] == 0
                && partial.AntihackBasicDelayToleranceByClass[15] == 237,
                "explicit zero and S21 class 15 custom values are preserved");
            using var elf = Session(2);
            var partialManager = new AntiHackManager(partial, log: null!);
            Assert(partialManager.CheckAllowSendSkillAt(elf, 20, 1, 0, 300_000)
                && partialManager.CheckAllowSendSkillAt(elf, 20, 1, 0, 300_000),
                "explicit class zero threshold permits immediate repeats");
            using var defaultWizard = Session(0);
            Assert(partialManager.CheckAllowSendSkillAt(defaultWizard, 20, 1, 0, 300_000)
                && !partialManager.CheckAllowSendSkillAt(defaultWizard, 20, 1, 0, 300_099)
                && partialManager.CheckAllowSendSkillAt(defaultWizard, 20, 1, 0, 300_100),
                "zero in another class does not disable an omitted class's default gate");

            // Production wrapper uses the loaded Class and the same gate; a generous interval avoids sleeps.
            File.WriteAllText(path, "[GameServerInfo]\nCSAntihackBasicDelayTolerance=60000\n");
            var production = new AntiHackManager(GameServerConfig.Load(path), log: null!);
            using var crusader = Session(15);
            Assert(production.CheckAllowSendSkillAt(crusader, 20, 1, 60_000, Environment.TickCount64),
                "seed production-clock timestamp with a known passing offset");
            Assert(!production.CheckAllowSendSkill(crusader, 20, 1, 0),
                "production entry consumes custom class threshold instead of a hardcoded zero");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        // ── CheckConditionForJumper（原生 sub_1402BC930，2026-11-01 R160 落码）真值表 ──────────
        // 一手伪码：docs/evidence/gs-s20s21-native-20261101/families/sub_1402BC930.c
        // 武器面用真 Item.xml 的列语义：弓 KindA=8 · 弩 KindA=9 · 魔枪 KindA=84，均 KindB=1。
        {
            const int Bow = 2048, Crossbow = 2056, MagicGun = 2090, Sword = 0, GunKindB2 = 2092;
            ItemTable items = ItemTable.Parse("""
                <ItemList>
                  <Section Index="0">
                    <Item Index="0" KindA="0" KindB="0" Slot="0" Width="1" Height="3" Name="Kris" />
                  </Section>
                  <Section Index="4">
                    <Item Index="0"  KindA="8"  KindB="1" Slot="0" Width="1" Height="3" Name="Short Bow" />
                    <Item Index="8"  KindA="9"  KindB="1" Slot="0" Width="1" Height="3" Name="Crossbow" />
                    <Item Index="42" KindA="84" KindB="1" Slot="0" Width="1" Height="3" Name="Magic Gun" />
                    <Item Index="44" KindA="84" KindB="2" Slot="0" Width="1" Height="3" Name="Magic Gun B2" />
                  </Section>
                </ItemList>
                """);
            Assert(items.Find(Bow) is { KindA: 8, KindB: 1 }
                && items.Find(Crossbow) is { KindA: 9, KindB: 1 }
                && items.Find(MagicGun) is { KindA: 84, KindB: 1 }
                && items.Find(Sword) is { KindA: 0, KindB: 0 },
                "condition-gate fixture parses bow/crossbow/gun/sword rows from Item.xml columns");

            var gate = new AntiHackManager(new GameServerConfig(), log: null!);
            ItemEntry? Find(int index) => items.Find((ushort)index);
            AntiHackManager.JumperTarget target = AntiHackManager.MakeJumperTarget(700, 3, 100, 100, 90f, 2);

            bool Pass(int cls, int temporal, int weapon, int fx, int fy, AntiHackManager.JumperTarget tgt, out string? why)
                => gate.CheckConditionForJumper(1, cls, 3, 100, 100, tgt, fx, fy, temporal,
                    weapon, Find, out _, out _, out why);

            Assert(!Pass(2, 0, Bow, 103, 103, AntiHackManager.MakeJumperTarget(1, 3, 100, 100, 90f, 2), out string? whySame)
                && whySame == "jumper and target is same",
                "condition gate rejects when jumper and target are the same object");
            Assert(!Pass(2, 0, Bow, 103, 103, AntiHackManager.MakeJumperTarget(700, 4, 100, 100, 90f, 2), out string? whyMap)
                && whyMap == "jumper and target not the same map",
                "condition gate rejects when target is on another map");
            Assert(!Pass(2, 0, Bow, 103, 103, AntiHackManager.MakeJumperTarget(700, 3, 100, 100, 0f, 2), out _)
                && !Pass(2, 0, Bow, 103, 103, AntiHackManager.MakeJumperTarget(700, 3, 100, 100, 90f, 3), out _),
                "dead or non-state-2 target is rejected silently (native returns 0 without a log)");

            Assert(Pass(0, 5, Sword, 103, 103, target, out _),
                "non-zero TemporalSkill short-circuits before class/distance/weapon gates (native: a5 != 0 => return 1)");

            Assert(!Pass(0, 0, Bow, 103, 103, target, out string? whyClass)
                && whyClass == "class dont allow for jump in normal Attack",
                "normal-attack jump is limited to classes 2/6/10 (wizard class 0 rejected)");
            Assert(Pass(6, 0, Sword, 103, 103, target, out _),
                "class 6 (RageFighter) passes without any weapon requirement");
            Assert(!Pass(14, 0, Bow, 103, 103, target, out _),
                "class 14 is excluded even though (14-2)&0xFFF3 == 0");

            Assert(Pass(2, 0, Bow, 103, 103, target, out _) && Pass(2, 0, Crossbow, 103, 103, target, out _),
                "elf passes with a bow (KindA 8) or a crossbow (KindA 9), both KindB 1");
            Assert(!Pass(2, 0, Sword, 103, 103, target, out string? whyElf)
                && whyElf == "elf dont have bow or crossbow",
                "elf with a non-bow weapon is rejected");
            // 原生先 (int)sqrt(...) 截断再比较：偏移 (3,3)⇒4、(4,5)⇒6 都放行，(5,5)⇒7 才拒。
            Assert(Pass(2, 0, Bow, 103, 103, target, out _)
                && Pass(2, 0, Bow, 104, 105, target, out _)
                && !Pass(2, 0, Bow, 105, 105, target, out string? whyElfPos)
                && whyElfPos == "position distance is to long",
                "elf limit is 6 with native truncation: offsets (3,3)=4 and (4,5)=6 pass, (5,5)=7 is rejected");

            Assert(Pass(2, 0, Bow, 103, 103, AntiHackManager.MakeJumperTarget(700, 3, 106, 100, 90f, 2), out _)
                && !Pass(2, 0, Bow, 103, 103, AntiHackManager.MakeJumperTarget(700, 3, 107, 100, 90f, 2), out string? whyDist)
                && whyDist == "target distance is to long",
                "target-object distance uses the same class limit (elf 6): 6 passes, 7 is rejected");
            Assert(Pass(6, 0, Sword, 108, 100, target, out _)
                && !Pass(6, 0, Sword, 109, 100, target, out _),
                "non-elf limit is 8: exactly 8 passes, 9 is rejected");

            Assert(Pass(10, 0, MagicGun, 103, 103, target, out _),
                "GunCrusher passes with a KindA 84 magic gun whose KindB is 1");
            Assert(!Pass(10, 0, Bow, 103, 103, target, out string? whyGun)
                && whyGun == "GunCrusher dont have bow or crossbow",
                "GunCrusher rejects a bow (weapon must be KindA 84)");
            Assert(!Pass(10, 0, GunKindB2, 103, 103, target, out _),
                "GunCrusher rejects KindB 2 (native bitmap admits only KindB 1/14/45)");
            Assert(!Pass(2, 0, ItemTable.ItemIndexMax + 1, 103, 103, target, out _),
                "weapon index above 0x2BFF is treated as no bow/crossbow");
        }
        return checks;
    }
}
