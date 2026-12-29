using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// 耳环 pass #12 台架（<c>sub_140286D30</c> 驱动 + <c>sub_1402870B0</c> 32 格施加器）。
/// 数据源 = 原版一键端 <c>SERVER\Data\Item\EarringItemOption.txt</c> 与
/// <c>SERVER\Data\Skill\Formula.txt</c>（type 9 = <c>//Earrings</c>），只读。
/// </summary>
internal static class SelfTestEarringOption
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("earring-option: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        using ServerLog log = new(Path.Combine(Path.GetTempPath(), "gs-earring-option"));

        EarringSystemTable saved = EarringSystemTable.Current;
        FormulaTable? savedFormula = FormulaTable.Current;
        ItemTable savedItems = ItemTable.Current;

        EarringSystemTable earrings = EarringSystemTable.Load(
            Path.Combine(serverRoot, "Data", "Item", "EarringItemOption.txt"), log);
        Check(earrings.OptionCount == 16 && earrings.BonusCount == 8 && earrings.ProbabilityCount == 15,
            $"real EarringItemOption.txt = 16 item rows / 8 bonus groups / 15 probabilities "
            + $"(got {earrings.OptionCount}/{earrings.BonusCount}/{earrings.ProbabilityCount})");
        Check(earrings.TryGetOption(6593, out EarringSystemTable.OptionRow left0) && left0.Group == 0,
            "6593 Earring of Wrath [Left] carries Group 0 (the season the pass folds)");
        Check(earrings.TryGetOption(6601, out EarringSystemTable.OptionRow right8) && right8.Group == 8,
            "6601 Earring of Wrath [Right] carries Group 8 ⇒ folds to the same 0 as its left twin");
        Check(earrings.TryGetExtra(0, 0, out int zeroTier) && zeroTier == 200
            && earrings.TryGetExtra(0, 1, out int oneTier) && oneTier == 17,
            "season 0: OptionValue 0 ⇒ 200, OptionValue 1 ⇒ 17 (the amounts the applier adds)");
        Check(earrings.TryGetBonusRow(0, out EarringSystemTable.BonusRow bonus0)
            && bonus0.Indexes[0] == 21 && bonus0.Values[0] == 7
            && bonus0.Indexes[1] == 24 && bonus0.Values[1] == 2 && bonus0.Values[2] == -1,
            "bonus group 0 = (21,7) (24,2) (-1,-1) ⇒ the third cell is empty and must be skipped");
        Check(earrings.TryGetBonusRow(3, out EarringSystemTable.BonusRow bonus3)
            && bonus3.Indexes[2] == 31 && bonus3.Values[2] == 8,
            "bonus group 3 carries the FORMULA cell (31,8) ⇒ it is the one the right earring must skip");

        ItemTable real = ItemTable.Parse(File.ReadAllText(
            Path.Combine(serverRoot, "Data", "Item", "Item.xml")));
        Check(real.Find(6593) is ItemEntry wrathLeft && wrathLeft.ItemGroup == 19
            && wrathLeft.KindA == 77 && wrathLeft.KindB == 1 && wrathLeft.Slot == 238,
            "6593 is ItemGroup 19 / KindA 77 / KindB 1 / Slot 238 ⇒ the gate reads +4 (ItemGroup), not KindB");

        ItemTable.Install(real);
        EarringSystemTable.Install(earrings);
        FormulaTable formula = FormulaTable.Load(
            Path.Combine(serverRoot, "Data", "Skill", "Formula.txt"), log, out string? formulaError)!;
        FormulaTable.Install(formula);
        Check(formulaError is null && FormulaTable.TryGetCurrent(
                EarringStatApply.FormulaType, 5, out string earringsRow5) && earringsRow5.Contains("%d*5"),
            "Formula.txt type 9 = //Earrings and its row 5 carries the %d*5 body");

        try
        {
            RunChecks(real, earrings, Check);
        }
        finally
        {
            ItemTable.Install(savedItems);
            EarringSystemTable.Install(saved);
            FormulaTable.Install(savedFormula);
        }

        Console.WriteLine($"EARRING-OPTION CHECKS: {checks}");
        return checks;
    }

    private static void RunChecks(ItemTable real, EarringSystemTable earrings, Action<bool, string> Check)
    {
        // ---- 1) 季数折叠与字节编码 ----
        Check(EarringStatApply.FoldSeason(8) == 0 && EarringStatApply.FoldSeason(15) == 7
            && EarringStatApply.FoldSeason(7) == 7 && EarringStatApply.FoldSeason(0) == 0,
            "season fold = n >= 8 ? n-8 : n (left groups 0..7, right groups 8..15)");
        Check(Effect(5, 2) == 42 && (42 & EarringStatApply.TierMask) == 2 && (42 >> 3) == 5,
            "byte 42 = OptionValue 2 / effect 5 (low 3 bits are the TABLE key, high 5 are the switch)");
        Check(EarringStatApply.IsFormulaEffect(28) && EarringStatApply.IsFormulaEffect(31)
            && !EarringStatApply.IsFormulaEffect(27),
            "effects 28..31 are the //Earrings formula cells");
        Check(!EarringStatApply.IsAttrsOnlyCell(5) && EarringStatApply.IsAttrsOnlyCell(24),
            "effects 0..4/11/12/13/24 land on attrs; the rest need the object");

        // ---- 2) 门 ----
        CharacterAttributes bare = Attrs();
        Check(EarringStatApply.ApplyFirstPhase(bare, Ring(), real, go: null).Applied == 0,
            "an empty ring writes nothing");

        var notEarring = Ring(earringAt: EarringSlot(0, word0: Effect(0, 6)));   // Kris = ItemGroup 1
        Check(EarringStatApply.ApplyFirstPhase(Attrs(), notEarring, real, go: null).Applied == 0,
            "item 0 (Kris, ItemGroup 1) is not an earring ⇒ whole slot skipped");

        var unregistered = Ring(earringAt: EarringSlot(6609, word0: Effect(0, 6)));   // 不在段 1 的 map 里
        Check(EarringStatApply.ApplyFirstPhase(Attrs(), unregistered, real, go: null).Applied == 0,
            "an ItemGroup-19 item that is not in the earring map is skipped (map first, then bytes)");

        var emptyBytes = Ring(earringAt: EarringSlot(6593));
        Check(EarringStatApply.ApplyFirstPhase(Attrs(), emptyBytes, real, go: null).Applied == 0,
            "five 0xFF bytes ⇒ nothing to apply");

        // ---- 3) Normal 腿：镜像五维只在相位 1 ----
        CharacterAttributes mirror = Attrs();
        EarringStatApply.Stats first = EarringStatApply.ApplyFirstPhase(
            mirror, Ring(earringAt: EarringSlot(6593, word0: Effect(2, 1))), real, go: null);
        Check(first.Applied == 1 && mirror.Add[CharacterAttributes.StatEnergy] == 17
            && mirror.Add[CharacterAttributes.StatVitality] == 0,
            "effect 2 → AddEnergy(292) + Extra(0,1)=17 — the 2↔3 swap is an original-code fact");

        CharacterAttributes second = Attrs();
        EarringStatApply.Stats phase0 = EarringStatApply.ApplySecondPhase(
            second, Ring(earringAt: EarringSlot(6593, word0: Effect(2, 1))), real, go: null);
        Check(phase0.Applied == 0 && phase0.GuardSkipped == 1 && second.Add[3] == 0,
            "phase 0 returns before the table for effects 0..4 ⇒ the mirror is untouched");

        CharacterAttributes vit = Attrs();
        EarringStatApply.ApplyFirstPhase(vit, Ring(earringAt: EarringSlot(6593, word0: Effect(3, 0))), real, go: null);
        Check(vit.Add[CharacterAttributes.StatVitality] == 200,
            "effect 3 → AddVitality(288) with OptionValue 0 ⇒ +200");

        CharacterAttributes allFive = Attrs();
        EarringStatApply.ApplyFirstPhase(allFive,
            Ring(earringAt: EarringSlot(6593, word0: Effect(24, 3))), real, go: null);
        Check(allFive.Add[0] == 10 && allFive.Add[4] == 10,
            "effect 24 = the five-stat SIMD cell (Extra(0,3)=10 on every mirror slot)");
        Check(EarringStatApply.ApplySecondPhase(Attrs(),
            Ring(earringAt: EarringSlot(6593, word0: Effect(24, 3))), real, go: null).GuardSkipped == 1,
            "effect 24 is explicitly returned in phase 0 (the early cmp r8d,18h is only for phase 0)");

        // ---- 4) 两只耳环：右只的 Group 8 折回 0，两腿都跑 ----
        CharacterAttributes pair = Attrs();
        ItemSlot[] twoEarrings = Ring(
            earringAt: EarringSlot(6593, word0: Effect(0, 6)),
            earringAt2: EarringSlot(6601, word0: Effect(1, 6)));
        EarringStatApply.Stats pairStats = EarringStatApply.ApplyFirstPhase(pair, twoEarrings, real, go: null);
        Check(pairStats.Applied == 4 && pair.Add[0] == 43 && pair.Add[1] == 43 && pairStats.NoTarget == 2,
            "同季 ⇒ Bonus 腿一起跑：Normal 给 Str/Dex 各 +35，bonus 的 effect 24 再给每个镜像 +4×2，"
            + "effect 21 那两格因没有对象而记 NoTarget");

        // ---- 5) Bonus 腿：同季 + 右只耐久 ----
        var bonusGo = new GameObject(0, null);
        CharacterAttributes bonusAttrs = Attrs();
        EarringStatApply.Stats bonusStats = EarringStatApply.ApplyFirstPhase(
            bonusAttrs, Ring(
                earringAt: EarringSlot(6593, word0: 0xFF, durability: 0f),
                earringAt2: EarringSlot(6601, word0: 0xFF, durability: 130f)), real, bonusGo);
        Check(bonusStats.Applied == 4 && bonusAttrs.Add[0] == 8 && bonusAttrs.Add[3] == 8
            && System.Math.Abs(ReadF32(bonusGo, 3076) - 2f) < 0.001f,
            $"bonus group 0 = (21,7)(24,2) runs for BOTH earrings: effect 21 → f32 3076 += 1 twice, "
            + $"effect 24 → every mirror slot += 4 twice (applied={bonusStats.Applied}, Add0={bonusAttrs.Add[0]})");

        var mismatched = EarringStatApply.ApplyFirstPhase(Attrs(), Ring(
            earringAt: EarringSlot(6593, word0: 0xFF),        // group 0
            earringAt2: EarringSlot(6594, word0: 0xFF)),      // group 1 ⇒ 折叠后 1 ≠ 0
            real, go: null);
        Check(mismatched.Applied == 0 && mismatched.GuardSkipped == 0,
            "different folded seasons ⇒ the bonus leg never starts (and Normal had nothing to apply)");

        var zeroDurability = EarringStatApply.ApplyFirstPhase(Attrs(), Ring(
            earringAt: EarringSlot(6593, word0: 0xFF),
            earringAt2: EarringSlot(6601, word0: 0xFF, durability: 0f)), real, go: null);
        Check(zeroDurability.Applied == 0,
            "right earring with 槽+36 == 0 ⇒ no bonus (原版 comiss xmm6=0)");

        // ★ 第二只耳环必须跳过公式腿（31 那格）——最容易写漏的一条
        var formulaPair = new GameObject(0, null);
        EarringStatApply.Stats formulaStats = EarringStatApply.ApplyFirstPhase(Attrs(), Ring(
            earringAt: EarringSlot(6596, word0: 0xFF, level: 100),      // group 3
            earringAt2: EarringSlot(6604, word0: 0xFF, level: 100)),    // group 11 → 3 ⇒ 同季
            real, formulaPair);
        Check(formulaStats.GuardSkipped == 1 && formulaStats.Applied == 5,
            $"bonus group 3 carries the formula cell (31,8): the RIGHT earring must skip exactly it "
            + $"(guard={formulaStats.GuardSkipped} applied={formulaStats.Applied})");
        Check(ReadI32(formulaPair, 840) == 660 && ReadI32(formulaPair, 824) == 660,
            $"...and the LEFT earring applied //Earrings[6] = (100*6)+60 = 660 into the physical and "
            + $"magic ranges (got {ReadI32(formulaPair, 840)})");

        // ---- 6) 百分比两格（7 与 22）----
        var pctGo = new GameObject(0, null);
        GameObjectStorage.TrySetI32(pctGo, 824, 100);
        GameObjectStorage.TrySetI32(pctGo, 828, 100);
        EarringStatApply.ApplySecondPhase(Attrs(),
            Ring(earringAt: EarringSlot(6601, word0: Effect(7, 5))), real, pctGo);   // Extra(0,5) = 7
        Check(ReadI32(pctGo, 824) == 107 && ReadI32(pctGo, 828) == 107,
            $"effect 7 = 824/828 各 += 自身*量/100 with 量=7 ⇒ 100 → 107 (got {ReadI32(pctGo, 824)})");

        var shieldGo = new GameObject(0, null);
        GameObjectStorage.TrySetI32(shieldGo, 932, 200);
        ItemSlot[] withShield = Ring(earringAt: EarringSlot(6593, word0: Effect(22, 4)));
        withShield[1] = EarringSlot(3072);                      // 左手 Small Shield = 0xC00
        EarringStatApply.ApplySecondPhase(Attrs(), withShield, real, shieldGo);   // Extra(0,4) = 20
        Check(ReadI32(shieldGo, 932) == 240,
            $"effect 22 with a shield in slot 1 ⇒ Defense 200 += 200*20/100 = 240 (got {ReadI32(shieldGo, 932)})");

        var noShieldGo = new GameObject(0, null);
        GameObjectStorage.TrySetI32(noShieldGo, 932, 200);
        ItemSlot[] swordHand = Ring(earringAt: EarringSlot(6593, word0: Effect(22, 4)));
        swordHand[1] = EarringSlot(0);                          // Kris，不是盾
        EarringStatApply.Stats noShield = EarringStatApply.ApplySecondPhase(
            Attrs(), swordHand, real, noShieldGo);
        Check(noShield.GuardSkipped == 1 && ReadI32(noShieldGo, 932) == 200,
            "effect 22 without a shield in the left hand is a no-op (the [obj+498]+13E gate)");

        // ---- 7) 公式族（真实 //Earrings 行）----
        var formulaGo = new GameObject(0, null);
        ItemSlot formulaSlot = EarringSlot(6594, word0: Effect(29, 2));   // group 1, Extra(1,2) = 5
        formulaSlot.Level = 100;
        EarringStatApply.ApplySecondPhase(Attrs(), Ring(earringAt: formulaSlot), real, formulaGo);
        Check(ReadI32(formulaGo, 3096) == 625,
            $"effect 29 → //Earrings[5] = (((100*5)+125)/1) = 625 into ExcellentDamage (got {ReadI32(formulaGo, 3096)})");

        var bigAmountGo = new GameObject(0, null);
        EarringStatApply.Stats bigAmount = EarringStatApply.ApplySecondPhase(Attrs(),
            Ring(earringAt: EarringSlot(6596, word0: Effect(28, 0))), real, bigAmountGo);
        Check(bigAmount.GuardSkipped == 1 && bigAmount.Applied == 0 && ReadI32(bigAmountGo, 824) == 0,
            "the formula cells guard 量 > 399 before reading the table (Extra(3,0) = 800 ⇒ skipped)");

        var missingFormulaGo = new GameObject(0, null);
        // ★ 档位只有 3 位（0..7）⇒ OptionValue 8 只能从 Bonus 腿进来；这里改用档位 5
        //   （Extra(3,5) = 7）→ //Earrings[7] = ((100*5)+166)/1.8 = 370。
        ItemSlot f30Slot = EarringSlot(6596, word0: Effect(30, 5), level: 100);
        EarringStatApply.Stats f30 = EarringStatApply.ApplySecondPhase(
            Attrs(), Ring(earringAt: f30Slot), real, missingFormulaGo);
        Check(f30.Applied == 1 && ReadI32(missingFormulaGo, 3088) == 370,
            $"effect 30 = //Earrings[7] → CriticalDamage 3088 +370 (got {ReadI32(missingFormulaGo, 3088)})");
        Check(EarringStatApply.ApplySecondPhase(Attrs(),
            Ring(earringAt: EarringSlot(6596, word0: Effect(30, 8))), real, new GameObject(0, null)).MissingRow == 0,
            "a byte whose 4th bit is set cannot carry OptionValue 8 (3-bit tier) ⇒ it degrades to tier 0");

        // ---- 8) default / 无对象承载 ----
        CharacterAttributes noneAttrs = Attrs();
        var noTarget = EarringStatApply.ApplySecondPhase(noneAttrs,
            Ring(earringAt: EarringSlot(6593, word0: Effect(6, 1), word1: Effect(25, 1), word2: Effect(11, 3))),
            real, go: null);
        Check(noTarget.NoTarget == 1 && noTarget.DefaultLog == 1 && noTarget.Applied == 1
            && noneAttrs.SessInt168 == 10,
            "without a GameObject the object cells count as NoTarget and effect 25 stays a "
            + "default-log cell; only effect 11 (AddLife) lands");

        // ---- 9) 账本幂等（卸下要回退）----
        var ledgerGo = new GameObject(0, null);
        ItemSlot[] repeat = Ring(earringAt: EarringSlot(6593, word0: Effect(16, 1)));   // Extra(0,1)=17
        EarringStatApply.ApplySecondPhase(Attrs(), repeat, real, ledgerGo);
        int once = ReadI32(ledgerGo, 3088);
        EarringStatApply.ApplySecondPhase(Attrs(), repeat, real, ledgerGo);
        Check(once == 17 && ReadI32(ledgerGo, 3088) == 17,
            $"the ledger replaces this pass's contribution ⇒ no double count (got {ReadI32(ledgerGo, 3088)})");
        EarringStatApply.ApplySecondPhase(Attrs(), Ring(earringAt: EarringSlot(6593)), real, ledgerGo);
        Check(ReadI32(ledgerGo, 3088) == 0, "taking the bytes off rewinds it");

        // ---- 10) 端到端 ----
        CharacterAttributes e2eBare = Attrs();
        CharacterRecalc.Recalculate(e2eBare, Ring(earringAt: EarringSlot(6593)));
        CharacterAttributes e2e = Attrs();
        CharacterRecalc.Recalculate(e2e, Ring(earringAt: EarringSlot(6593, word0: Effect(0, 6))));
        Check(e2e.Add[0] == e2eBare.Add[0] + 35,
            $"production recalc carries the left earring's effect 0 into the mirror ({e2eBare.Add[0]} → {e2e.Add[0]})");
    }

    /// <summary>把 (效果, 档位) 编成原版的选项字节。</summary>
    private static int Effect(int effect, int tier) => (effect << 3) | tier;

    private static CharacterAttributes Attrs() => new() { Class = 0, Level = 100 };

    private static ItemSlot EarringSlot(int code, int word0 = 0xFF, int word1 = 0xFF,
        int word2 = 0xFF, int word3 = 0xFF, int word4 = 0xFF, float durability = 130f, int level = 0)
    {
        ItemSlot slot = ItemSlot.CreateCleared();
        slot.ItemIndex = (ushort)code;
        slot.EquipmentOccupiedFlag = 1;
        slot.Durability = durability;
        slot.Level = (ushort)level;
        slot.SetByte(EarringStatApply.OptionByteOffset, (byte)word0);
        slot.SetByte(EarringStatApply.OptionByteOffset + 1, (byte)word1);
        slot.SetByte(EarringStatApply.OptionByteOffset + 2, (byte)word2);
        slot.SetByte(EarringStatApply.OptionByteOffset + 3, (byte)word3);
        slot.SetByte(EarringStatApply.OptionByteOffset + 4, (byte)word4);
        return slot;
    }

    /// <summary>239 槽环：只有 237/238（与可选的左手 1 号）放东西，其余保持清槽。</summary>
    private static ItemSlot[] Ring(ItemSlot? earringAt = null, ItemSlot? earringAt2 = null)
    {
        var ring = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < ring.Length; i++)
        {
            ring[i] = ItemSlot.CreateCleared();
        }

        if (earringAt is not null)
        {
            ring[EarringStatApply.FirstEarringSlot] = earringAt;
        }

        if (earringAt2 is not null)
        {
            ring[EarringStatApply.FirstEarringSlot + 1] = earringAt2;
        }

        return ring;
    }

    private static int ReadI32(GameObject go, int offset) =>
        GameObjectStorage.TryGetI32(go, offset, out int value) ? value : int.MinValue;

    private static float ReadF32(GameObject go, int offset) =>
        GameObjectStorage.TryGetF32(go, offset, out float value) ? value : float.MinValue;

    private static string FindOriginalServerRoot()
    {
        string[] candidates =
        [
            @"E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER",
            @"E:\MU单机\S21\MUPAK\MUS2026\SERVER",
        ];
        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "Data", "Item", "EarringItemOption.txt")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("earring-option: original SERVER data root not found");
    }
}
