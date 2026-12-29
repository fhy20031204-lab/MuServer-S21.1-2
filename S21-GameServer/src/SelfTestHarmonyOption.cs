using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// Harmony pass #4 台架（<c>sub_140249B80</c> 驱动 + <c>sub_1402499C0</c> 家族判定 +
/// <c>sub_140249CA0</c> 四表施加）。数据源 = 原版一键端 <c>SERVER\Data\Item\Item.xml</c> 与
/// <c>SERVER\Data\Item\JewelOfHarmony - Settings\HarmonyRefinementOption.xml</c>（只读）。
/// </summary>
internal static class SelfTestHarmonyOption
{
    private const int Empty = HarmonyStatApply.EmptyWord;

    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("harmony-option: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        ItemTable savedItems = ItemTable.Current;
        ItemTable real = ItemTable.Parse(File.ReadAllText(
            Path.Combine(serverRoot, "Data", "Item", "Item.xml")));
        Check(real.Count > 4000 && real.Find(0) is not null && real.Find(3072) is not null,
            $"authoritative Item.xml loads {real.Count} rows with Kris and Small Shield present");
        ItemTable.Install(real);
        try
        {
            RunChecks(real, Check);
        }
        finally
        {
            ItemTable.Install(savedItems);
        }

        Console.WriteLine($"HARMONY-OPTION CHECKS: {checks}");
        return checks;
    }

    private static void RunChecks(ItemTable real, Action<bool, string> Check)
    {
        // ---- 1) XML 四节 ↔ 四张跳表（数据侧的独立印证）----
        string harmonyPath = Path.Combine(
            FindOriginalServerRoot(), "Data", "Item", "JewelOfHarmony - Settings",
            "HarmonyRefinementOption.xml");
        XElement root = XDocument.Parse(File.ReadAllText(harmonyPath)).Root!;
        XElement? armor = root.Element("Armor");
        Check(armor is not null, "HarmonyRefinementOption.xml carries an Armor section");
        int[] armorIndices = armor!.Elements("Option")
            .Select(o => int.Parse(o.Attribute("Index")!.Value)).OrderBy(v => v).ToArray();
        Check(armorIndices.Length == 11 && !armorIndices.Contains(3) && !armorIndices.Contains(12),
            $"Armor section = 11 rows with no Index 3/12 (got {string.Join(",", armorIndices)}) "
            + "⇒ exactly the two jump-table cells that only log HARMONY_OPTION_TYPE_ARMOR_INCREASE_NONE_3/_12");
        Check(armor.Elements("Option").Any(o => o.Attribute("Index")!.Value == "10"
                && (o.Attribute("Name")?.Value ?? "").Contains("Durability", StringComparison.OrdinalIgnoreCase)),
            "Armor Index 10 = Item Durability ⇒ its default cell is right (durability is not an attribute)");
        Check(root.Element("Weapon")!.Elements("Option").Any(o => o.Attribute("Index")!.Value == "5"
                && (o.Attribute("Name")?.Value ?? "").Contains("Increase Damage", StringComparison.Ordinal)),
            "Weapon Index 5 name = Increase Damage ⇒ the 840..852 physical SIMD cell");
        Check(root.Element("Books")!.Elements("Option").Any(o => o.Attribute("Index")!.Value == "5"
                && (o.Attribute("Name")?.Value ?? "").Contains("Curse", StringComparison.OrdinalIgnoreCase)),
            "Books Index 5 name = Increase Curse Damage ⇒ the 832/836 cell of category 4");

        // ---- 2) 家族判定：真件 ----
        Check(HarmonyStatApply.CategoryOf(real, 0) == HarmonyStatApply.CategoryWeapon, "0 Kris = Weapon");
        Check(HarmonyStatApply.CategoryOf(real, 2) == HarmonyStatApply.CategoryWeapon, "2 Rapier = Weapon");
        Check(HarmonyStatApply.CategoryOf(real, 2056) == HarmonyStatApply.CategoryWeapon,
            "2056 Crossbow stays Weapon: the exclusion mask clears only bit3 (~8), not the low three bits");
        Check(HarmonyStatApply.CategoryOf(real, 2055) == 0, "2055 Bolt = category 0 (ammunition, driver skips)");
        Check(HarmonyStatApply.CategoryOf(real, 2063) == 0, "2063 Arrow = category 0 (the mask's other hit)");
        Check(HarmonyStatApply.CategoryOf(real, 2560) == HarmonyStatApply.CategoryStaff, "2560 Skull Staff = Staff");
        Check(HarmonyStatApply.CategoryOf(real, 2628) == HarmonyStatApply.CategoryStaff,
            "2628 Basic Magic Book is Staff -- KindA 89, while the Book branch wants KindA 14");
        Check(HarmonyStatApply.CategoryOf(real, 2581) == HarmonyStatApply.CategoryBook,
            "2581 Book of Samut (ItemGroup 1 / KindA 14) = Book -- reachable with real items");
        Check(HarmonyStatApply.CategoryOf(real, 2090) == HarmonyStatApply.CategoryStaff,
            "2090 Entro Magic Gun (KindA 84, index < 2560) = Staff via the low-range KindA branch");
        Check(HarmonyStatApply.CategoryOf(real, 6593) == 0,
            "6593 Earring of Wrath [Left] sits past 0x17FF => Harmony never touches earrings");
        Check(HarmonyStatApply.CategoryOf(real, 3072) == HarmonyStatApply.CategoryArmor, "3072 Small Shield = Armor");
        Check(HarmonyStatApply.CategoryOf(real, 6143) == HarmonyStatApply.CategoryArmor, "6143 = last Armor index");
        Check(HarmonyStatApply.CategoryOf(real, 6144) == 0, "6144 Wings of Elf is past 0x17FF ⇒ category 0");

        // 全索引空间：原版直接按 544B 数组取行，未登记行 = 全 0 行。
        int weapon = 0, staff = 0, armorCount = 0, book = 0, none = 0;
        for (int index = 0; index <= ItemTable.ItemIndexMax; index++)
        {
            switch (HarmonyStatApply.CategoryOf(real, index))
            {
                case HarmonyStatApply.CategoryWeapon: weapon++; break;
                case HarmonyStatApply.CategoryStaff: staff++; break;
                case HarmonyStatApply.CategoryArmor: armorCount++; break;
                case HarmonyStatApply.CategoryBook: book++; break;
                default: none++; break;
            }
        }

        Check(book == 14 && weapon == 2541 && staff == 515 && armorCount == 3072 && none == 5122,
            $"space census Weapon/Staff/Armor/Book/none = {weapon}/{staff}/{armorCount}/{book}/{none} "
            + "(expect 2541/515/3072/14/5122)");
        Check(real.Find(0) is ItemEntry kris && kris.ItemGroup == 1
                && kris.KindA != HarmonyStatApply.MagicWeaponKindA,
            "the real Weapon row is keyed by ItemGroup 1 with KindA != 84 (NOT KindB/Slot)");

        // ---- 3) 家族判定：门与合成支 ----
        ItemTable synthetic = ItemTable.Parse(
            "<ItemList>"
            + "<Section Index=\"5\"><Item Index=\"0\" ItemGroup=\"14\" KindA=\"14\"/></Section>"
            + "<Section Index=\"0\"><Item Index=\"100\" ItemGroup=\"1\" KindA=\"84\"/>"
            + "<Item Index=\"101\" ItemGroup=\"2\" KindA=\"1\"/>"
            + "<Item Index=\"102\" ItemGroup=\"50\" KindA=\"84\"/></Section>"
            + "</ItemList>");
        Check(HarmonyStatApply.CategoryOf(synthetic, 2560) == HarmonyStatApply.CategoryBook,
            "ItemGroup 14 (also in the bitmap) with KindA 14 => Book");
        Check(HarmonyStatApply.CategoryOf(synthetic, 100) == HarmonyStatApply.CategoryStaff,
            "KindA 84 below 2560 => Staff");
        Check(HarmonyStatApply.CategoryOf(synthetic, 101) == HarmonyStatApply.CategoryWeapon,
            "ItemGroup 2 misses the 0x200000004002 bitmap => Weapon");
        Check(HarmonyStatApply.CategoryOf(synthetic, 102) == HarmonyStatApply.CategoryWeapon,
            "ItemGroup 50 > 45 is rejected before the KindA test => Weapon");
        Check(HarmonyStatApply.CategoryOf(synthetic, 7) == HarmonyStatApply.CategoryWeapon,
            "an unregistered row (the clear routine writes 0x2C00 into item +0) => Weapon, not a skip");
        Check(HarmonyStatApply.CategoryOf(synthetic, 3000) == HarmonyStatApply.CategoryStaff,
            "an unregistered row in 2560..3071 ⇒ Staff");
        Check(HarmonyStatApply.IsHarmonyItemGroup(1) && HarmonyStatApply.IsHarmonyItemGroup(53)
            && !HarmonyStatApply.IsHarmonyItemGroup(0),
            "the bitmap is over ItemGroup; bit 53 stays unreachable behind the 45 bound");

        // ---- 4) 选项字编码 ----
        Check(HarmonyStatApply.OptionOf(0x0065) == 5 && HarmonyStatApply.LevelOf(0x0065) == 3,
            "word 0x0065 = option 5 / level 3 (low nibble, bits5+)");
        Check(HarmonyStatApply.OptionOf(0xFFFF) == 15 && HarmonyStatApply.LevelOf(0xFFFF) == 2047,
            "the 0xFFFF sentinel decodes to option 15 / level 2047 ⇒ out of every table");
        Check(HarmonyStatApply.OptionOf(0x0010) == 0, "bit4 alone is not an option (the code never reads it)");

        // ---- 5) 驱动门 ----
        Check(HarmonyStatApply.ApplyFirstPhase(Attrs(), Ring(
                HarmonySlot(0, word0: Empty, word1: Empty, word2: Empty)), real) == 0,
            "three 0xFFFF words ⇒ the slot is skipped");
        ItemSlot deadFlag = HarmonySlot(0, word0: Word(1, 7));
        deadFlag.EquipmentOccupiedFlag = 0;
        Check(HarmonyStatApply.ApplyFirstPhase(Attrs(), Ring(deadFlag), real) == 0, "slot +228 = 0 ⇒ skipped");
        Check(HarmonyStatApply.ApplyFirstPhase(Attrs(), Ring(HarmonySlot(6144, word0: Word(1, 7))), real) == 0,
            "category 0 ⇒ skipped even with a live option word");
        Check(HarmonyStatApply.ApplyFirstPhase(Attrs(), Ring(HarmonySlot(3000, word0: Word(1, 7))), real) == 1,
            "an unregistered row still runs (category 2)");

        // ---- 6) 相位 1 = 只有镜像五维 ----
        CharacterAttributes str = Attrs();
        Check(HarmonyStatApply.ApplyFirstPhase(str, Ring(HarmonySlot(0, word0: Word(1, 7))), real) == 1,
            "Weapon opt1 applies");
        Check(str.Add[CharacterAttributes.StatStrength] == 7,
            $"opt1 → +0x118 AddStrength += level (got {str.Add[0]})");

        CharacterAttributes ene = Attrs();
        HarmonyStatApply.ApplyFirstPhase(ene, Ring(HarmonySlot(0, word0: Word(3, 4))), real);
        Check(ene.Add[CharacterAttributes.StatEnergy] == 4 && ene.Add[CharacterAttributes.StatVitality] == 0,
            "opt3 → +0x124 AddEnergy (NOT +0x120) — the 3↔4 displacement is an original-code fact");

        CharacterAttributes dex = Attrs();
        HarmonyStatApply.ApplyFirstPhase(dex, Ring(HarmonySlot(0, word0: Word(2, 9))), real);
        Check(dex.Add[CharacterAttributes.StatDexterity] == 9, "opt2 → +0x11C AddDexterity");

        CharacterAttributes vit = Attrs();
        Check(HarmonyStatApply.ApplyFirstPhase(vit, Ring(HarmonySlot(3072, word0: Word(1, 6))), real) == 1,
            "Armor opt1 applies");
        Check(vit.Add[CharacterAttributes.StatVitality] == 6, "Armor opt1 → +0x120 AddVitality (Stamina)");

        CharacterAttributes armorOffPhase = Attrs();
        Check(HarmonyStatApply.ApplyFirstPhase(armorOffPhase, Ring(HarmonySlot(3072, word0: Word(2, 6))), real) == 0,
            "Armor opt2 is outside the a6!=0 chain ⇒ nothing happens in phase 1");

        CharacterAttributes triple = Attrs();
        Check(HarmonyStatApply.ApplyFirstPhase(triple, Ring(
            HarmonySlot(0, word0: Word(1, 2), word1: Word(1, 3), word2: Word(2, 4))), real) == 3,
            "all three words of one slot are applied");
        Check(triple.Add[0] == 5 && triple.Add[1] == 4,
            $"three-word accumulation = 2+3 Str / 4 Dex (got {triple.Add[0]}/{triple.Add[1]})");

        CharacterAttributes sentinel = Attrs();
        Check(HarmonyStatApply.ApplyFirstPhase(sentinel, Ring(
            HarmonySlot(0, word0: 0xFFFF, word1: Word(1, 3))), real) == 1,
            "a 0xFFFF first word with a live second word: only the live one applies");
        Check(sentinel.Add[0] == 3, "the sentinel's nibble 15 is out of the table ⇒ no write");
        Check(HarmonyStatApply.ApplyFirstPhase(sentinel, Ring(HarmonySlot(0, word0: Word(1, 0))), real) == 1,
            "level 0 is still a write (chain selection is by phase, not by level)");

        // ---- 7) 相位 0 的共享格（家族 1/2/4）----
        int[][] shared = [[4, 920], [6, 3088], [7, 3096], [8, 3064], [10, 3212]];
        foreach (int[] pair in shared)
        {
            var go = new GameObject(0, null);
            ProbeSecond(Attrs(), real, go, 0, pair[0], 5);
            Check(ReadI32(go, pair[1]) == 5,
                $"Weapon opt{pair[0]} → object offset {pair[1]} += level (got {ReadI32(go, pair[1])})");
        }

        var durabilityGo = new GameObject(0, null);
        ProbeSecond(Attrs(), real, durabilityGo, 0, 9, 5);
        Check(ReadI32(durabilityGo, 920) == 0 && ReadI32(durabilityGo, 3212) == 0
            && ReadI32(durabilityGo, 3088) == 0,
            "opt9 = Item Durability is a default cell in the Weapon/Staff/Book tables");

        // ---- 8) 选项 5 的三支分叉 ----
        var physGo = new GameObject(0, null);
        ProbeSecond(Attrs(), real, physGo, 0, 5, 9);
        Check(ReadI32(physGo, 840) == 9 && ReadI32(physGo, 844) == 9 && ReadI32(physGo, 848) == 9
            && ReadI32(physGo, 852) == 9 && ReadI32(physGo, 856) == 0,
            "Weapon opt5 = the SIMD cell: 840/844/848/852 all +9, 856 (ExtraDamageMin) untouched");

        var staffGo = new GameObject(0, null);
        ProbeSecond(Attrs(), real, staffGo, 2560, 5, 8);
        Check(ReadI32(staffGo, 824) == 8 && ReadI32(staffGo, 828) == 8
            && ReadI32(staffGo, 832) == 0 && ReadI32(staffGo, 836) == 0,
            "Staff opt5 = 824/828 Wizardry only");

        var bookGo = new GameObject(0, null);
        ProbeSecond(Attrs(), real, bookGo, 2581, 5, 7);
        Check(ReadI32(bookGo, 832) == 7 && ReadI32(bookGo, 836) == 7 && ReadI32(bookGo, 824) == 0,
            "Book opt5 = 832/836 Curse on the real 2581 Book of Samut");

        // ---- 9) 公式族 ----
        CharacterAttributes formula = Attrs();
        formula.SessInt16C = 200;
        formula.SessFloat10C = 100f;
        Check(HarmonyStatApply.ManaToDamage(formula, 3) == 18,
            $"(200 + 100) * 5 / 100 + 3 = 18 (got {HarmonyStatApply.ManaToDamage(formula, 3)})");
        Check(HarmonyStatApply.StaffManaToDamage(formula) == -15,
            "Staff variant multiplies by -5.0 and drops the level term");
        CharacterAttributes truncCase = Attrs();
        truncCase.SessInt16C = 33;
        Check(HarmonyStatApply.ManaToDamage(truncCase, 0) == 1,
            $"33 * 5 / 100 = 1.65 → cvttss2si truncates toward zero (got {HarmonyStatApply.ManaToDamage(truncCase, 0)})");

        var physFormula = new GameObject(0, null);
        CharacterAttributes weaponFormula = Attrs();
        weaponFormula.SessInt16C = 200;
        weaponFormula.SessFloat10C = 100f;
        ProbeSecond(weaponFormula, real, physFormula, 0, 11, 3);
        Check(ReadI32(physFormula, 840) == 18 && ReadI32(physFormula, 852) == 18,
            "Weapon opt11 = the same formula into the four physical slots");

        var staffFormulaGo = new GameObject(0, null);
        CharacterAttributes staffFormulaAttrs = Attrs();
        staffFormulaAttrs.SessInt16C = 200;
        staffFormulaAttrs.SessFloat10C = 100f;
        ProbeSecond(staffFormulaAttrs, real, staffFormulaGo, 2560, 11, 999);
        Check(ReadI32(staffFormulaGo, 824) == 15 && ReadI32(staffFormulaGo, 828) == 15
            && ReadI32(staffFormulaGo, 832) == 15 && ReadI32(staffFormulaGo, 836) == 15,
            $"Staff opt11: sub of -15 = +15 on all four slots, and the level 999 must NOT leak in (got {ReadI32(staffFormulaGo, 824)})");

        ItemTable bookFormulaTable = real;
        var bookFormulaGo = new GameObject(0, null);
        CharacterAttributes bookFormulaAttrs = Attrs();
        bookFormulaAttrs.SessInt16C = 200;
        bookFormulaAttrs.SessFloat10C = 100f;
        ProbeSecond(bookFormulaAttrs, bookFormulaTable, bookFormulaGo, 2581, 11, 5);
        Check(ReadI32(bookFormulaGo, 824) == 20 && ReadI32(bookFormulaGo, 836) == 20,
            $"Book opt11 = formula + level → 824/828/832/836 (got {ReadI32(bookFormulaGo, 824)})");

        // 家族 3 的选项 13 读的是**当场**的 364：同槽先写 opt6(+300) 再走 13 ⇒ 公式含那 300。
        CharacterAttributes live = Attrs();
        HarmonyStatApply.Stats liveStats = HarmonyStatApply.ApplySecondPhase(
            live, Ring(HarmonySlot(3072, word0: Word(6, 300), word1: Word(13, 0))), real, go: null);
        Check(live.SessInt16C == 300, "Armor opt6 → +0x16C AddMana raised in place");
        Check(live.SessInt168 == 15,
            $"Armor opt13 saw the raised 364: (300 + 0) * 5 / 100 + 0 = 15 (got {live.SessInt168})");
        Check(liveStats.Applied == 2, $"two applied cells (got {liveStats.Applied})");

        // ---- 10) 家族 3 的其余格 ----
        CharacterAttributes armorAttrs = Attrs();
        HarmonyStatApply.Stats armorStats = HarmonyStatApply.ApplySecondPhase(armorAttrs, Ring(
            HarmonySlot(3072, word0: Word(4, 20), word1: Word(5, 30), word2: Word(9, 11))), real, go: null);
        Check(armorAttrs.SessInt148 == 20 && armorAttrs.SessInt168 == 30,
            "Armor opt4 → +0x148 AddBP, opt5 → +0x168 AddLife");
        Check(armorStats.Applied == 3, $"opt9 is applied too (got {armorStats.Applied})");

        var armorGo = new GameObject(0, null);
        ProbeSecond(Attrs(), real, armorGo, 3072, 7, 2);
        Check(Math.Abs(ReadF32(armorGo, 3144) - 2f) < 0.001f,
            "Armor opt7 → f32 +0xC48 HPRecovery (3144) += (float)level");
        ProbeSecond(Attrs(), real, armorGo, 3072, 8, 3);
        Check(Math.Abs(ReadF32(armorGo, 3148) - 3f) < 0.001f, "Armor opt8 → f32 3148 MPRecovery");
        ProbeSecond(Attrs(), real, armorGo, 3072, 11, 4);
        Check(ReadI32(armorGo, 3208) == 4, "Armor opt11 → +0xC88 ShieldGaugeRate (3208)");
        ProbeSecond(Attrs(), real, armorGo, 3072, 10, 6);
        Check(ReadI32(armorGo, 3208) == 0, "Armor opt10 (Item Durability) is the default cell of the Armor table");

        // ★ 原版事实：相位 0 的 `lea eax,[r9-2] / cmp eax,1 / jbe DEFAULT` 不分家族 ⇒
        //   Armor 的 Index 2「Increase Defense」与 Index 3 在两条相位上都打不到。
        //   台架必须钉住这一点：按 XML 名字补 Defense 就是假实装。
        var defenseGo = new GameObject(0, null);
        CharacterAttributes defenseAttrs = Attrs();
        HarmonyStatApply.Stats defenseStats = ProbeSecond(defenseAttrs, real, defenseGo, 3072, 2, 40);
        Check(defenseStats.Applied == 0 && defenseStats.Logged == 0 && defenseStats.OutOfTable == 0,
            "Armor opt2 is dropped by the phase-0 chain gate before the table (no counters move)");
        HarmonyStatApply.Stats sentinelCells = HarmonyStatApply.ApplySecondPhase(Attrs(), Ring(
            HarmonySlot(3072, word0: Word(5, 40), word1: Empty, word2: Empty)), real, go: null);
        Check(sentinelCells.Applied == 1 && sentinelCells.OutOfTable == 2,
            $"the 0xFFFF untouched words DO reach the applicator (nibble 15) and are dropped at the table bound "
            + $"(applied={sentinelCells.Applied} outOfTable={sentinelCells.OutOfTable})");
        Check(ReadI32(defenseGo, 932) == 0 && defenseAttrs.Add[2] == 0,
            "…and Defense (+0x3A4) really stays untouched, in both the object and the mirror");
        CharacterAttributes armorPhase1 = Attrs();
        Check(HarmonyStatApply.ApplyFirstPhase(armorPhase1, Ring(HarmonySlot(3072, word0: Word(2, 40))), real) == 0
            && armorPhase1.Add[2] == 0,
            "…and phase 1 only lets Armor opt 1 through, so opt2 never reaches the Vitality mirror either");

        CharacterAttributes logOnly = Attrs();
        HarmonyStatApply.Stats logStats = HarmonyStatApply.ApplySecondPhase(logOnly, Ring(
            HarmonySlot(3072, word0: Word(12, 5), word1: Word(3, 6))), real, go: null);
        Check(logStats.Logged == 1 && logStats.Applied == 0,
            $"only Armor opt12 reaches its log cell; opt3 is gate-dead (logged={logStats.Logged} applied={logStats.Applied})");
        Check(logOnly.SessInt148 == 0 && logOnly.SessInt168 == 0, "the log-only cells write nothing");

        HarmonyStatApply.Stats armorOverflow = HarmonyStatApply.ApplySecondPhase(Attrs(), Ring(
            HarmonySlot(3072, word0: Word(14, 5), word1: Word(15, 5))), real, go: null);
        Check(armorOverflow.OutOfTable == 2,
            $"options 14/15 are past the 13-cell Armor table (got {armorOverflow.OutOfTable})");
        HarmonyStatApply.Stats weaponOverflow = HarmonyStatApply.ApplySecondPhase(Attrs(), Ring(
            HarmonySlot(0, word0: Word(12, 5), word1: Word(13, 5))), real, go: null);
        Check(weaponOverflow.OutOfTable == 2,
            $"the 11-cell Weapon/Staff/Book tables reject 12/13 (got {weaponOverflow.OutOfTable})");

        // ---- 11) 相位 0 不放行选项 1..3 ----
        CharacterAttributes lowOpt = Attrs();
        HarmonyStatApply.Stats lowStats = HarmonyStatApply.ApplySecondPhase(lowOpt, Ring(
            HarmonySlot(0, word0: Word(1, 40), word1: Word(2, 40), word2: Word(3, 40))), real, go: null);
        Check(lowStats.Applied == 0 && lowStats.OutOfTable == 0,
            "phase 0 rejects options 1/2/3 at the chain gate, not via the table bound");
        Check(lowOpt.Add[0] == 0 && lowOpt.Add[1] == 0 && lowOpt.Add[3] == 0, "and the mirror stays clean");

        // ---- 12) 贡献账本：同 pass 重跑是替换不是累加 ----
        var ledgerGo = new GameObject(0, null);
        ItemSlot[] repeatRing = Ring(HarmonySlot(0, word0: Word(4, 5)));
        HarmonyStatApply.ApplySecondPhase(Attrs(), repeatRing, real, ledgerGo);
        int first = ReadI32(ledgerGo, 920);
        HarmonyStatApply.ApplySecondPhase(Attrs(), repeatRing, real, ledgerGo);
        Check(first == 5 && ReadI32(ledgerGo, 920) == 5, "a repeated pass replaces its own contribution");
        HarmonyStatApply.ApplySecondPhase(Attrs(), Ring(HarmonySlot(0)), real, ledgerGo);
        Check(ReadI32(ledgerGo, 920) == 0,
            $"taking the option off rewinds it (got {ReadI32(ledgerGo, 920)})");

        // ---- 13) 端到端：整轮重算里 Harmony 真的在算 ----
        CharacterAttributes withBare = Attrs();
        CharacterRecalc.Recalculate(withBare, Ring(HarmonySlot(0)));
        CharacterAttributes withWeapon = Attrs();
        CharacterRecalc.Recalculate(withWeapon, Ring(HarmonySlot(0, word0: Word(1, 12))));
        Check(withWeapon.Add[0] == withBare.Add[0] + 12,
            $"production recalc carries the Weapon opt1 level into the mirror ({withBare.Add[0]} → {withWeapon.Add[0]})");

        CharacterAttributes armorPhase = Attrs();
        CharacterRecalc.Recalculate(armorPhase, Ring(HarmonySlot(3072, word0: Word(1, 9))));
        Check(armorPhase.Add[2] == withBare.Add[2] + 9,
            $"Armor opt1 (Stamina) lands on the Vitality mirror in the same production recalc ({withBare.Add[2]} → {armorPhase.Add[2]})");

        CharacterAttributes lifeBare = Attrs();
        CharacterRecalc.Recalculate(lifeBare, Ring(HarmonySlot(3072)));
        CharacterAttributes lifeArmor = Attrs();
        CharacterRecalc.Recalculate(lifeArmor, Ring(HarmonySlot(3072, word0: Word(5, 25))));
        Check(lifeArmor.SessInt168 == lifeBare.SessInt168 + 25,
            $"Armor opt5 survives the derived recompute of +0x168 ({lifeBare.SessInt168} → {lifeArmor.SessInt168})");
    }

    private static HarmonyStatApply.Stats ProbeSecond(
        CharacterAttributes attrs, ItemTable table, GameObject? go, int code, int option, int level) =>
        HarmonyStatApply.ApplySecondPhase(
            attrs, Ring(HarmonySlot(code, word0: Word(option, level))), table, go);

    private static CharacterAttributes Attrs() => new() { Class = 0, Level = 100 };

    private static int ReadI32(GameObject go, int offset) =>
        GameObjectStorage.TryGetI32(go, offset, out int value) ? value : int.MinValue;

    private static float ReadF32(GameObject go, int offset) =>
        GameObjectStorage.TryGetF32(go, offset, out float value) ? value : float.MinValue;

    private static ItemSlot[] Ring(ItemSlot slot)
    {
        var ring = new ItemSlot[InventoryLedger.SlotCount];
        ring[0] = slot;
        for (int i = 1; i < ring.Length; i++)
        {
            ring[i] = ItemSlot.CreateCleared();
        }

        return ring;
    }

    private static ItemSlot HarmonySlot(int code, int word0 = 0, int word1 = 0, int word2 = 0)
    {
        ItemSlot slot = ItemSlot.CreateCleared();
        slot.ItemIndex = (ushort)code;
        slot.EquipmentOccupiedFlag = 1;
        slot.SetUInt16(HarmonyStatApply.WordOffset, (ushort)word0);
        slot.SetUInt16(HarmonyStatApply.WordOffset + 2, (ushort)word1);
        slot.SetUInt16(HarmonyStatApply.WordOffset + 4, (ushort)word2);
        return slot;
    }

    private static int Word(int option, int level) =>
        (option | (level << HarmonyStatApply.LevelShift)) & 0xFFFF;

    private static string FindOriginalServerRoot()
    {
        string[] candidates =
        [
            @"E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER",
            @"E:\MU单机\S21\MUPAK\MUS2026\SERVER",
        ];
        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "Data", "Item", "Item.xml")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("harmony-option: original SERVER data root not found");
    }
}
