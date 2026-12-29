using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// pass #3 台架（R186）—— 套装<b>追加</b>属性施加：驱动 <c>sub_140457FA0</c> · 取数腿
/// <c>sub_140457D30</c> · 施加器 <c>sub_140458260</c> · 档位数件 <c>sub_1404578D0</c> ·
/// 传说门 <c>sub_140027900</c>。
///
/// <para><b>数据源</b>（只读）：原版一键端 <c>SERVER\Data\Item\SetItem - Settings\SetItemOption.xml</c>（1,000 行）·
/// <c>Item\SetItem - Settings\SetItemType.xml</c> · <c>Item\LegendaryItem.xml</c> ·
/// <c>Item\Item.xml</c> · <c>Skill\Formula.txt</c>（type 4 <c>//SetOption</c>）。</para>
///
/// <para><b>为什么用合成行</b>：真行是 6 档全填 + 大量选项，逐格期望值无法一眼手算；
/// 而「档位等式」「相位互斥」「传说占位门」这三条最容易写错的判据只有<b>合成行</b>才能钉死。
/// 真行只用来钉「1,000 行 / 档位数件 / 公式族存在」这三条数据面事实。</para>
///
/// <para><b>两条槽位细节来自反汇编而非摘要</b>（<c>r185_setextra.txt</c> 0x140457E5D..0x140457EB5）：
/// ① 槽 0/1 与槽 10/11 各有一道「<b>同编号同件码 ⇒ 只算一件</b>」的去重门；
/// ② 被传说套占用的件<b>连逐槽等级字节都不写</b>（保持 <c>0xFF</c>），公式求和支因此跳过它。</para>
/// </summary>
internal static class SelfTestSetItemExtra
{
    private const ushort LegendaryCode = 3072;      // 被传说套登记的件（Section 6 / Type 0）
    private const ushort OrdinaryCode = 3073;       // 同编号 900 但未被登记的件

    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value)
            {
                throw new InvalidOperationException("set-item-extra: " + message);
            }
        }

        string root = FindOriginalServerRoot();
        ItemTable savedItems = ItemTable.Current;
        ItemSetTypeTable savedSetTypes = ItemSetTypeTable.Current;
        SetItemOptionTable savedOptions = SetItemOptionTable.Current;
        LegendaryItemTable savedLegendary = LegendaryItemTable.Current;
        FormulaTable? savedFormula = FormulaTable.Current;

        ItemTable realItems = ItemTable.Parse(File.ReadAllText(
            Path.Combine(root, "Data", "Item", "Item.xml")));
        SetItemOptionTable realOptions = SetItemOptionTable.Load(
            Path.Combine(root, "Data", "Item", "SetItem - Settings", "SetItemOption.xml"), null);
        ItemSetTypeTable realSetTypes = ItemSetTypeTable.Load(
            Path.Combine(root, "Data", "Item", "SetItem - Settings", "SetItemType.xml"), null);
        LegendaryItemTable realLegendary = LegendaryItemTable.Load(
            Path.Combine(root, "Data", "Item", "LegendaryItem.xml"), null);
        FormulaTable formula = FormulaTable.Load(
            Path.Combine(root, "Data", "Skill", "Formula.txt"), null, out string? formulaError);

        ItemTable.Install(realItems);
        try
        {
            RunChecks(root, realItems, realOptions, realSetTypes, realLegendary, formula, formulaError, Check);
        }
        finally
        {
            ItemTable.Install(savedItems);
            ItemSetTypeTable.Install(savedSetTypes);
            SetItemOptionTable.Install(savedOptions);
            LegendaryItemTable.Install(savedLegendary);
            FormulaTable.Install(savedFormula);
        }

        Console.WriteLine($"SET-ITEM-EXTRA CHECKS: {checks}");
        return checks;
    }

    private static void RunChecks(
        string root,
        ItemTable realItems,
        SetItemOptionTable realOptions,
        ItemSetTypeTable realSetTypes,
        LegendaryItemTable realLegendary,
        FormulaTable formula,
        string? formulaError,
        Action<bool, string> Check)
    {
        // ---- 1) 数据面：真表三张 + 公式族 ----
        Check(realOptions.Count == 1000, $"authoritative SetItemOption.xml = 1000 rows (got {realOptions.Count})");
        Check(realSetTypes.Count > 0, $"SetItemType.xml registers {realSetTypes.Count} rows");
        Check(realLegendary.SetCount > 0, $"LegendaryItem.xml registers {realLegendary.SetCount} set rows");
        Check(formulaError is null && formula.IsLoaded, $"Formula.txt loads ({formulaError ?? "ok"})");
        FormulaTable.Install(formula);

        Check(realOptions.TryGet(0, out SetItemOptionTable.Row row0)
            && SetItemExtraStatApply.DefinedTiers(row0) == 0,
            "row 0 defines zero tiers (every Option column is -1)");
        Check(realOptions.TryGet(1, out SetItemOptionTable.Row row1)
            && SetItemExtraStatApply.DefinedTiers(row1) == 6,
            "row 1 (Warrior's) defines six tiers");

        // 独立复算：直接从 XML 数「每档是否至少一个 Option != -1」（不走表类的 Slots）。
        XElement setRoot = XDocument.Parse(File.ReadAllText(
            Path.Combine(root, "Data", "Item", "SetItem - Settings", "SetItemOption.xml"))).Root!;
        int mismatched = 0;
        int sampled = 0;
        foreach (XElement element in setRoot.Elements().Where(e => e.Name.LocalName == "Option"))
        {
            int index = int.Parse(element.Attribute("Index")!.Value);
            if (!realOptions.TryGet(index, out SetItemOptionTable.Row row))
            {
                continue;
            }

            int expected = 0;
            for (int tier = 1; tier <= 6; tier++)
            {
                if (Attr(element, $"Option{tier}_0") != -1 || Attr(element, $"Option{tier}_1") != -1)
                {
                    expected++;
                }
            }

            sampled++;
            if (expected != SetItemExtraStatApply.DefinedTiers(row))
            {
                mismatched++;
            }
        }

        Check(sampled == 1000 && mismatched == 0,
            $"DefinedTiers == XML recount on all {sampled} real rows (mismatch {mismatched})");
        Check(FormulaTable.TryGetCurrent(SetItemExtraStatApply.FormulaType, 16, out string formula16)
            && formula16.Contains("%d", StringComparison.Ordinal),
            "Formula type 4 row 16 = //SetOption family with one %d placeholder");

        // ---- 2) 合成表：一条 1 档的套装（档 1 = 选项 2/3，Full = 选项 11，Legendary = 选项 144）----
        //     公式行 16 = (((%d*1)^1)+1) ⇒ 「等级 + 1」，可手算。
        SetItemOptionTable.Install(SetItemOptionTable.Parse(SyntheticOptions));
        ItemSetTypeTable.Install(ItemSetTypeTable.Parse(SyntheticSetTypes));
        LegendaryItemTable.Install(LegendaryItemTable.Parse(SyntheticLegendary));

        Check(realItems.Find(LegendaryCode) is not null && realItems.Find(OrdinaryCode) is not null,
            $"authoritative Item.xml carries both synthetic codes {LegendaryCode}/{OrdinaryCode}");
        Check(SetItemOptionTable.Current.TryGet(900, out SetItemOptionTable.Row syntheticRow)
            && SetItemExtraStatApply.DefinedTiers(syntheticRow) == 1,
            "synthetic row 900 defines exactly one tier");

        // ---- 3) 取数腿：门 + 计数 + 逐槽等级缓冲 ----
        var emptyCounter = new SetItemExtraStatApply.Accumulator();
        Check(SetItemExtraStatApply.Collect(Inventory([]), realItems,
            ItemSetTypeTable.Current, LegendaryItemTable.Current, out _, ref emptyCounter).Count == 0,
            "empty ring collects nothing");

        var counter = new SetItemExtraStatApply.Accumulator();
        byte[] levels;
        List<SetItemExtraStatApply.Collected> one = SetItemExtraStatApply.Collect(
            Inventory([(2, OrdinaryCode, 7)]), realItems, ItemSetTypeTable.Current,
            LegendaryItemTable.Current, out levels, ref counter);
        Check(one.Count == 1 && one[0].SetIndex == 900 && one[0].Count == 1,
            $"one ordinary piece ⇒ set 900 count 1 (got {Describe(one)})");
        Check(levels[2] == 7, $"collected slot writes its level byte (got {levels[2]})");
        Check(levels[3] == SetItemExtraStatApply.EmptyLevel, "uncollected slot keeps 0xFF");

        var pairCounter = new SetItemExtraStatApply.Accumulator();
        List<SetItemExtraStatApply.Collected> two = SetItemExtraStatApply.Collect(
            Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems,
            ItemSetTypeTable.Current, LegendaryItemTable.Current, out _, ref pairCounter);
        Check(two.Count == 1 && two[0].Count == 2, $"two ordinary pieces ⇒ count 2 (got {Describe(two)})");

        // 传说占位门：登记过的件码不计入，且逐槽等级字节也不写。
        var occupied = new SetItemExtraStatApply.Accumulator();
        byte[] occupiedLevels;
        Check(SetItemExtraStatApply.Collect(
            Inventory([(0, LegendaryCode, 5)]), realItems, ItemSetTypeTable.Current,
            LegendaryItemTable.Current, out occupiedLevels, ref occupied).Count == 0,
            "a code registered by LegendaryItemSetType does not count toward the ordinary tiers");
        Check(occupiedLevels[0] == SetItemExtraStatApply.EmptyLevel,
            "legendary-occupied slot keeps 0xFF in the level buffer");

        var mixed = new SetItemExtraStatApply.Accumulator();
        List<SetItemExtraStatApply.Collected> mixedSets = SetItemExtraStatApply.Collect(
            Inventory([(0, LegendaryCode, 5), (2, OrdinaryCode, 7)]), realItems,
            ItemSetTypeTable.Current, LegendaryItemTable.Current, out _, ref mixed);
        Check(mixedSets.Count == 1 && mixedSets[0].Count == 1,
            $"mixed ring counts only the ordinary piece (got {Describe(mixedSets)})");

        var noValid = new SetItemExtraStatApply.Accumulator();
        Check(SetItemExtraStatApply.Collect(
            Inventory([(2, OrdinaryCode, 7)], flag228: 0), realItems, ItemSetTypeTable.Current,
            LegendaryItemTable.Current, out _, ref noValid).Count == 0,
            "+228 == 0 blocks the slot (collector-only gate, pass#1 does not have it)");

        var noMask = new SetItemExtraStatApply.Accumulator();
        Check(SetItemExtraStatApply.Collect(
            Inventory([(2, OrdinaryCode, 7)], flag226: 0), realItems, ItemSetTypeTable.Current,
            LegendaryItemTable.Current, out _, ref noMask).Count == 0,
            "+226 & 0x33 == 0 blocks the slot");

        var excluded = new SetItemExtraStatApply.Accumulator();
        Check(SetItemExtraStatApply.Collect(
            Inventory([(2, 6649, 7)]), realItems, ItemSetTypeTable.Current,
            LegendaryItemTable.Current, out _, ref excluded).Count == 0,
            "6649..6652 are excluded from the collector");

        // ---- 3b) 反汇编 0x140457E5D 的去重门：槽 0/1 与槽 10/11 各自成对 ----
        var dupFirst = new SetItemExtraStatApply.Accumulator();
        List<SetItemExtraStatApply.Collected> dupFirstSets = SetItemExtraStatApply.Collect(
            Inventory([(0, OrdinaryCode, 7), (1, OrdinaryCode, 7)]), realItems,
            ItemSetTypeTable.Current, LegendaryItemTable.Current, out _, ref dupFirst);
        Check(dupFirstSets.Count == 1 && dupFirstSets[0].Count == 1,
            $"slots 0/1 with the same set and code count once (got {Describe(dupFirstSets)})");

        var dupSecond = new SetItemExtraStatApply.Accumulator();
        List<SetItemExtraStatApply.Collected> dupSecondSets = SetItemExtraStatApply.Collect(
            Inventory([(10, OrdinaryCode, 7), (11, OrdinaryCode, 7)]), realItems,
            ItemSetTypeTable.Current, LegendaryItemTable.Current, out _, ref dupSecond);
        Check(dupSecondSets.Count == 1 && dupSecondSets[0].Count == 1,
            $"slots 10/11 with the same set and code count once (got {Describe(dupSecondSets)})");

        // 槽 2..9 没有去重门：同码两件照两件算。
        var noDedup = new SetItemExtraStatApply.Accumulator();
        List<SetItemExtraStatApply.Collected> noDedupSets = SetItemExtraStatApply.Collect(
            Inventory([(2, OrdinaryCode, 7), (4, OrdinaryCode, 7)]), realItems,
            ItemSetTypeTable.Current, LegendaryItemTable.Current, out _, ref noDedup);
        Check(noDedupSets.Count == 1 && noDedupSets[0].Count == 2,
            $"slots 2..9 are not deduplicated (got {Describe(noDedupSets)})");

        var invalid = new SetItemExtraStatApply.Accumulator();
        Check(SetItemExtraStatApply.Collect(
            Inventory([(2, OrdinaryCode, 7)], flag226: 0x20), realItems, ItemSetTypeTable.Current,
            LegendaryItemTable.Current, out _, ref invalid).Count == 0
            && invalid.InvalidNumber == 1,
            "flag 0x20 logs Invalid and drops the slot");

        // ---- 4) 档位等式：件数 − 1 == 已定义档数 才走 Full ----
        var lone = new CharacterAttributes();
        SetItemExtraStatApply.ApplyFirstPhase(lone, Inventory([(2, OrdinaryCode, 7)]), realItems, null);
        Check(lone.Add[0] == 0 && lone.Add[2] == 0 && lone.Add[3] == 0,
            "1 piece ⇒ tiers 0 != 1 defined ⇒ no tier pair and no Full leg");

        var three = new CharacterAttributes();
        SetItemExtraStatApply.ApplySecondPhase(three,
            Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7), (4, OrdinaryCode, 7)]), realItems, null);
        Check(three.SessInt168 == 0,
            "3 pieces ⇒ tiers 2 != 1 defined ⇒ Full leg stays closed (equality gate, not >=)");
        var threePhaseOne = new CharacterAttributes();
        SetItemExtraStatApply.ApplyFirstPhase(threePhaseOne,
            Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7), (4, OrdinaryCode, 7)]), realItems, null);
        Check(threePhaseOne.Add[2] == 7 && threePhaseOne.Add[3] == 5,
            "tier 1 still applies at 3 pieces (only the Full leg is gated by the equality)");

        // ---- 5) 相位互斥 + 2↔3 互换 ----
        var phaseOne = new CharacterAttributes();
        SetItemExtraStatApply.ApplyFirstPhase(phaseOne,
            Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, null);
        Check(phaseOne.Add[2] == 7 && phaseOne.Add[3] == 5,
            $"phase 1 writes option 3⇒+0x120 and option 2⇒+0x124 (the 2↔3 swap); got Add[2]={phaseOne.Add[2]} Add[3]={phaseOne.Add[3]}");
        Check(phaseOne.SessInt168 == 0, "phase 1 does not touch 360 (option 11 belongs to phase 0)");

        var phaseZero = new CharacterAttributes();
        SetItemExtraStatApply.ApplySecondPhase(phaseZero,
            Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, null);
        Check(phaseZero.Add[2] == 0 && phaseZero.Add[3] == 0,
            "phase 0 does not touch the mirror (options 0..4 belong to phase 1)");

        // ---- 6) Full / Legendary 两腿（相位 0，需要对象）----
        using (var session = new ClientSession(23201, new System.Net.Sockets.TcpClient()))
        {
            var go = new GameObject(23201, session);
            var attrs = new CharacterAttributes();
            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(0, LegendaryCode, 5), (1, LegendaryCode, 5),
                           (2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, go);
            Check(attrs.SessInt168 == 30,
                $"2 counted pieces ⇒ tiers 1 == 1 defined ⇒ Full pair (option 11) adds +30 to 360 (got {attrs.SessInt168})");
            Check(GameObjectStorage.TryGetI32(go, 952, out int extra) && extra == 16,
                $"Legendary pair (option 144 = formula row 16) sums 8 per counted level-7 slot ⇒ 16 @ +952 (got {extra})");
            Check(GameObjectStorage.TryGetU8(go, 1881, out byte full) && full == 1,
                "complete set marks the native full-set flag");
            GameObjectStorage.TrySetI32(go, 952, extra + 11); // another pass's independent contribution
            SetItemExtraStatApply.ApplySecondPhase(attrs, Inventory([]), realItems, go);
            Check(GameObjectStorage.TryGetU8(go, 1881, out full) && full == 0,
                "unequipping every set item clears the full-set flag");
            Check(GameObjectStorage.TryGetI32(go, 952, out int remaining) && remaining == 11,
                "empty set phase removes its old contribution while preserving other passes");
            SetItemExtraStatApply.ApplySecondPhase(attrs, Inventory([]), realItems, go);
            Check(GameObjectStorage.TryGetI32(go, 952, out remaining) && remaining == 11,
                "repeated empty phases do not subtract the old contribution twice");
            GameObjectStorage.TrySetU8(go, 1881, 1);
            SetItemExtraStatApply.ApplyFirstPhase(attrs, Inventory([]), realItems, go);
            Check(GameObjectStorage.TryGetU8(go, 1881, out full) && full == 0,
                "phase one also clears the full-set flag on empty inventory");
        }

        // ---- 7) 公式行越界守卫（> 399 直接返回 0）----
        SetItemOptionTable.Install(SetItemOptionTable.Parse(SyntheticOptionsWithOverflowFormula));
        using (var session = new ClientSession(23204, new System.Net.Sockets.TcpClient()))
        {
            var go = new GameObject(23204, session);
            var attrs = new CharacterAttributes();
            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(0, LegendaryCode, 5), (1, LegendaryCode, 5),
                           (2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, go);
            Check(attrs.SessInt168 == 30, "Full leg still applies when the Legendary formula row overflows 399");
            Check(GameObjectStorage.TryGetI32(go, 952, out int blocked) && blocked == 0,
                "formula row > 399 contributes nothing (guard before evaluation)");
        }

        // ---- 8) 传说门负例：该编号未在 LegendaryItem 登记 ----
        //      ★ 注意件数：登记后那两件被「传说占位门」排除 ⇒ 只剩 2 件计入；未登记时它们会计入 ⇒ 3 件。
        //      所以这一组用「只有 2 件普通件」的环，让 Full 腿的入口条件与上一组一致。
        SetItemOptionTable.Install(SetItemOptionTable.Parse(SyntheticOptions));
        LegendaryItemTable.Install(LegendaryItemTable.Parse(SyntheticLegendaryWithoutSet));
        using (var session = new ClientSession(23203, new System.Net.Sockets.TcpClient()))
        {
            var go = new GameObject(23203, session);
            var attrs = new CharacterAttributes();
            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, go);
            Check(attrs.SessInt168 == 30, "Full leg applies without any legendary registration");
            Check(GameObjectStorage.TryGetI32(go, 952, out int blocked) && blocked == 0,
                "Legendary leg stays closed when the set row is not registered");
        }

        // 同一条环换回「登记了 900」的表：仍然只有 2 件计入，但槽 0/1 空 ⇒ 传说门依然关。
        LegendaryItemTable.Install(LegendaryItemTable.Parse(SyntheticLegendary));
        using (var session = new ClientSession(23205, new System.Net.Sockets.TcpClient()))
        {
            var go = new GameObject(23205, session);
            var attrs = new CharacterAttributes();
            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, go);
            Check(attrs.SessInt168 == 30 && GameObjectStorage.TryGetI32(go, 952, out int none) && none == 0,
                "legendary leg needs slots 0/1 to hold registered codes (empty slots ⇒ closed)");
        }

        LegendaryItemTable.Install(LegendaryItemTable.Parse(SyntheticLegendary));
        ItemSlot[] gateSlots = Inventory([(0, LegendaryCode, 5), (1, LegendaryCode, 5)]);
        Check(SetItemExtraStatApply.LegendaryGate(900, gateSlots[0], gateSlots[1],
                realItems, LegendaryItemTable.Current),
            "LegendaryGate = OR when the row registers exactly one code");
        Check(!SetItemExtraStatApply.LegendaryGate(901, gateSlots[0], gateSlots[1],
                realItems, LegendaryItemTable.Current),
            "LegendaryGate is false for an unregistered set index");

        // 传说门要求 +228 == 1（与取数腿同值），清掉即关闭。
        ItemSlot[] flagOff = Inventory([(0, LegendaryCode, 5), (1, LegendaryCode, 5)], flag228: 0);
        Check(!SetItemExtraStatApply.LegendaryGate(900, flagOff[0], flagOff[1],
                realItems, LegendaryItemTable.Current),
            "LegendaryGate requires +228 == 1 on both slots");

        // ---- 9) 字节加格（选项 248..254 → 1105..1109）+ 集齐旗 obj+1881 ----
        SetItemOptionTable.Install(SetItemOptionTable.Parse(SyntheticOptionsWithByteCells));
        using (var session = new ClientSession(23206, new System.Net.Sockets.TcpClient()))
        {
            var go = new GameObject(23206, session);
            var attrs = new CharacterAttributes();
            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(2, OrdinaryCode, 7)]), realItems, go);
            Check(GameObjectStorage.TryGetU8(go, 1106, out byte cold) && cold == 0
                && GameObjectStorage.TryGetU8(go, SetItemExtraStatApply.FullSetAppliedFlag, out byte flagCold)
                && flagCold == 0,
                "1 piece ⇒ Full leg closed ⇒ byte cells untouched and the 集齐旗 stays 0");

            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, go);
            bool read452 = GameObjectStorage.TryGetU8(go, 1106, out byte b452);
            bool read451 = GameObjectStorage.TryGetU8(go, 1105, out byte b451);
            Check(read452 && b452 == 3 && read451 && b451 == 4,
                $"option 248 ⇒ +3 @0x452 and option 251 ⇒ +4 @0x451 (got {b452}/{b451})");
            Check(GameObjectStorage.TryGetU8(go, SetItemExtraStatApply.FullSetAppliedFlag, out byte flagHot)
                && flagHot == 1, "Full leg sets the 集齐旗 to 1");

            // 第二遍同数据 ⇒ 字节通道按「本 pass 贡献」去重，不能复利累加。
            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(2, OrdinaryCode, 7), (3, OrdinaryCode, 7)]), realItems, go);
            Check(GameObjectStorage.TryGetU8(go, 1106, out byte again) && again == 3,
                $"byte channel is idempotent across recalcs (got {again})");

            // 件数掉回 1 ⇒ Full 腿关、贡献回退、旗归零。
            SetItemExtraStatApply.ApplySecondPhase(attrs,
                Inventory([(2, OrdinaryCode, 7)]), realItems, go);
            bool readRolled = GameObjectStorage.TryGetU8(go, 1106, out byte rolled);
            bool readFlagRolled = GameObjectStorage.TryGetU8(
                go, SetItemExtraStatApply.FullSetAppliedFlag, out byte flagRolled);
            Check(readRolled && rolled == 0 && readFlagRolled && flagRolled == 0,
                $"losing a piece rolls the byte contribution back and clears the flag (got {rolled}/{flagRolled})");
        }

        SetItemOptionTable.Install(SetItemOptionTable.Parse(SyntheticOptions));
    }

    private static string Describe(List<SetItemExtraStatApply.Collected> sets) =>
        sets.Count == 0 ? "(none)" : string.Join(",", sets.Select(s => $"{s.SetIndex}x{s.Count}"));

    private static int Attr(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, out int value) ? value : 0;

    /// <summary>建 12 槽装备环（其余槽保持清空态），可指定若干 <c>(槽号, 主码, 等级)</c>。</summary>
    private static ItemSlot[] Inventory(
        (int Slot, ushort Code, int Level)[] pieces, int flag226 = 1, int flag228 = 1)
    {
        var slots = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = ItemSlot.CreateCleared();
        }

        foreach ((int slot, ushort code, int level) in pieces)
        {
            slots[slot].ItemIndex = code;
            slots[slot].SetUInt16(SetItemExtraStatApply.LevelColumn, (ushort)level);
            slots[slot].Flag226 = (byte)flag226;
            slots[slot].SetByte(InventoryLedger.EquipmentOccupiedFlagOffset, (byte)flag228);
        }

        return slots;
    }

    // ==================== 合成数据 ====================

    private const string SyntheticOptions = """
        <?xml version="1.0" encoding="utf-8"?>
        <SetItemOption>
          <Option Index="900" Name="Synthetic One"
            Option1_0="2" Value1_0="5" Option1_1="3" Value1_1="7"
            Option2_0="-1" Value2_0="-1" Option2_1="-1" Value2_1="-1"
            Option3_0="-1" Value3_0="-1" Option3_1="-1" Value3_1="-1"
            Option4_0="-1" Value4_0="-1" Option4_1="-1" Value4_1="-1"
            Option5_0="-1" Value5_0="-1" Option5_1="-1" Value5_1="-1"
            Option6_0="-1" Value6_0="-1" Option6_1="-1" Value6_1="-1"
            FullOption1="11" FullValue1="30" FullOption2="-1" FullValue2="-1"
            FullOption3="-1" FullValue3="-1" FullOption4="-1" FullValue4="-1"
            FullOption5="-1" FullValue5="-1" FullOption6="-1" FullValue6="-1"
            FullOption7="-1" FullValue7="-1" FullOption8="-1" FullValue8="-1"
            FullOption9="-1" FullValue9="-1" FullOption10="-1" FullValue10="-1"
            Legendary_FullOption1="144" Legendary_FullValue1="16"
            Legendary_FullOption2="-1" Legendary_FullValue2="-1"
            Legendary_FullOption3="-1" Legendary_FullValue3="-1"
            Legendary_FullOption4="-1" Legendary_FullValue4="-1"
            Legendary_FullOption5="-1" Legendary_FullValue5="-1"
            Legendary_FullOption6="-1" Legendary_FullValue6="-1"
            Legendary_FullOption7="-1" Legendary_FullValue7="-1"
            Legendary_FullOption8="-1" Legendary_FullValue8="-1"
            Legendary_FullOption9="-1" Legendary_FullValue9="-1"
            Legendary_FullOption10="-1" Legendary_FullValue10="-1" />
        </SetItemOption>
        """;

    /// <summary>Legendary 的公式行 = 500（&gt; 399 的守卫上限）⇒ 求和支返回 0，Full 腿不受影响。</summary>
    private const string SyntheticOptionsWithOverflowFormula = """
        <?xml version="1.0" encoding="utf-8"?>
        <SetItemOption>
          <Option Index="900" Name="Synthetic Overflow"
            Option1_0="2" Value1_0="5" Option1_1="-1" Value1_1="-1"
            Option2_0="-1" Value2_0="-1" Option2_1="-1" Value2_1="-1"
            Option3_0="-1" Value3_0="-1" Option3_1="-1" Value3_1="-1"
            Option4_0="-1" Value4_0="-1" Option4_1="-1" Value4_1="-1"
            Option5_0="-1" Value5_0="-1" Option5_1="-1" Value5_1="-1"
            Option6_0="-1" Value6_0="-1" Option6_1="-1" Value6_1="-1"
            FullOption1="11" FullValue1="30"
            Legendary_FullOption1="144" Legendary_FullValue1="500" />
        </SetItemOption>
        """;

    /// <summary>Full 腿挂两个<b>字节加</b>格（248 → <c>+0x452</c> 加 3、251 → <c>+0x451</c> 加 4）。</summary>
    private const string SyntheticOptionsWithByteCells = """
        <?xml version="1.0" encoding="utf-8"?>
        <SetItemOption>
          <Option Index="900" Name="Synthetic ByteCells"
            Option1_0="2" Value1_0="5" Option1_1="-1" Value1_1="-1"
            Option2_0="-1" Value2_0="-1" Option2_1="-1" Value2_1="-1"
            Option3_0="-1" Value3_0="-1" Option3_1="-1" Value3_1="-1"
            Option4_0="-1" Value4_0="-1" Option4_1="-1" Value4_1="-1"
            Option5_0="-1" Value5_0="-1" Option5_1="-1" Value5_1="-1"
            Option6_0="-1" Value6_0="-1" Option6_1="-1" Value6_1="-1"
            FullOption1="248" FullValue1="3" FullOption2="251" FullValue2="4"
            FullOption3="-1" FullValue3="-1" FullOption4="-1" FullValue4="-1"
            FullOption5="-1" FullValue5="-1" FullOption6="-1" FullValue6="-1"
            FullOption7="-1" FullValue7="-1" FullOption8="-1" FullValue8="-1"
            FullOption9="-1" FullValue9="-1" FullOption10="-1" FullValue10="-1"
            Legendary_FullOption1="-1" Legendary_FullValue1="-1" />
        </SetItemOption>
        """;

    private const string SyntheticSetTypes = """
        <?xml version="1.0" encoding="utf-8"?>
        <SetItemType>
          <ItemOptionList Index="3072" OptionIndex0="900" OptionIndex1="901" OptionIndex2="902" />
          <ItemOptionList Index="3073" OptionIndex0="900" OptionIndex1="901" OptionIndex2="902" />
          <ItemOptionList Index="6649" OptionIndex0="900" OptionIndex1="901" OptionIndex2="902" />
        </SetItemType>
        """;

    private const string SyntheticLegendary = """
        <?xml version="1.0" encoding="utf-8"?>
        <LegendaryItem>
          <LegendaryItemSetType>
            <Set OptionID="900" Section0="6" Type0="0" Section1="-1" Type1="-1"
                 Section2="-1" Type2="-1" Section3="-1" Type3="-1" />
          </LegendaryItemSetType>
        </LegendaryItem>
        """;

    private const string SyntheticLegendaryWithoutSet = """
        <?xml version="1.0" encoding="utf-8"?>
        <LegendaryItem>
          <LegendaryItemSetType>
            <Set OptionID="901" Section0="6" Type0="0" Section1="-1" Type1="-1"
                 Section2="-1" Type2="-1" Section3="-1" Type3="-1" />
          </LegendaryItemSetType>
        </LegendaryItem>
        """;

    private static string FindOriginalServerRoot()
    {
        string? env = Environment.GetEnvironmentVariable("S21_ORIGINAL_SERVER_ROOT");
        string[] candidates =
        [
            env ?? string.Empty,
            @"E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER",
            @"E:\MU单机\S21\奇迹s21\MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026",
        ];
        foreach (string candidate in candidates)
        {
            if (candidate.Length == 0) { continue; }
            if (File.Exists(Path.Combine(candidate, "GameServer", "DATA", "GameServerInfo - Path.dat"))
                && Directory.Exists(Path.Combine(candidate, "Data")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "set-item-extra: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT to the folder " +
            "containing GameServer\\DATA\\GameServerInfo - Path.dat and Data\\");
    }
}
