using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// G-43 pass#10（<c>sub_1402A86E0</c> → <c>sub_1402A8750</c>）台架。
/// 合成夹具覆盖两相位的全部分支；末尾再用权威 <c>MasteryOption.xml</c> +
/// <c>Formula.txt</c>（type 10 = <c>//Group10</c>）跑一条真数据链。
/// </summary>
internal static class SelfTestMasteryItemOption
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("mastery-option: " + message); }
        }

        ItemTable table = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="0">
                <Item Index="9001" ItemGroup="15" KindA="1"  KindB="1" Level="5" Width="1" Height="1" Durability="100" Name="ArmorA"/>
                <Item Index="9002" ItemGroup="14" KindA="12" KindB="1" Level="3" Width="1" Height="1" Durability="100" Name="WeaponMagic"/>
                <Item Index="9003" ItemGroup="14" KindA="14" KindB="1" Level="3" Width="1" Height="1" Durability="100" Name="WeaponCurse"/>
                <Item Index="9004" ItemGroup="14" KindA="99" KindB="1" Level="3" Width="1" Height="1" Durability="100" Name="WeaponPhysi"/>
                <Item Index="9005" ItemGroup="25" KindA="1"  KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="Pentagram"/>
                <Item Index="9006" ItemGroup="99" KindA="1"  KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="OtherGroup"/>
              </Section>
            </ItemList>
            """);
        Check(table.Count == 6, "fixture table loads six entries");

        MasteryItemOptionTable options = MasteryItemOptionTable.Parse(
            """
            <MasteryOption>
              <OptionList>
                <Option Group="1" Index="6" Value="0" Name="ArmorHP"/>
                <Option Group="1" Index="8" Value="3" Name="ArmorDR"/>
                <Option Group="1" Index="4" Value="4" Name="ArmorDRBonus"/>
                <Option Group="0" Index="7" Value="1" Name="WeaponDamageA"/>
                <Option Group="0" Index="6" Value="2" Name="WeaponDamageB"/>
                <Option Group="0" Index="1" Value="5" Name="WeaponStatBonus"/>
              </OptionList>
              <BonusOptionList />
              <OptionDrop />
            </MasteryOption>
            """);
        Check(options.OptionCount == 6 && options.TryGetOption(0, 1, out int statBonus)
            && statBonus == 5, "synthetic MasteryOption rows load; first-match lookup works");

        MasteryItemOptionTable savedOptions = MasteryItemOptionTable.Current;
        FormulaTable? savedFormula = FormulaTable.Current;
        ItemTable savedItems = ItemTable.Current;
        string formulaPath = Path.Combine(Path.GetTempPath(), $"gs-mastery-{Guid.NewGuid():N}.txt");
        File.WriteAllText(formulaPath,
            """
            //Group10
            10
            //Index Formula
            0 "(%d*0)+100"
            1 "%d+%d"
            2 "(%d*0)+7"
            3 "(%d*0)+33"
            4 "(%d*0)+44"
            5 "(%d*0)+55"
            end
            """);
        FormulaTable formula = FormulaTable.Load(formulaPath, null, out string? formulaError)!;
        Check(formulaError is null && formula.TryGet(10, 1, out string row1) && row1 == "%d+%d",
            "synthetic Formula.txt section 10 parses");

        ItemTable.Install(table);
        MasteryItemOptionTable.Install(options);
        FormulaTable.Install(formula);
        try
        {
            using var session = new ClientSession(23310, new TcpClient())
            {
                AccountId = "mastery",
                CharacterName = "Mastery",
                Type = SessionType.Player,
                State = SessionState.InGame,
            };
            var attrs = new CharacterAttributes { Level = 10, MasterLevel = 2 };
            var inventory = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }

            void Place(int slot, ushort index, byte opt255 = 0xFF, byte opt256 = 0xFF,
                byte opt257 = 0xFF, byte opt259 = 0xFF)
            {
                inventory[slot].ItemIndex = index;
                inventory[slot].EquipmentOccupiedFlag = 1;
                inventory[slot].Durability = 100f;
                inventory[slot].SetByte(255, opt255);
                inventory[slot].SetByte(256, opt256);
                inventory[slot].SetByte(257, opt257);
                inventory[slot].SetByte(259, opt259);
            }

            // ---- 相位 1：只认 +259 的 Group 0 → 镜像五维 ----
            var go1 = new GameObject(23310, session);
            Place(0, 9001, opt259: 4);            // 防具的 Group 1 行：相位 1 不加
            Place(1, 9002, opt259: 1);            // 武器 Group 0 行：Value 5
            MasteryItemOptionApply.ApplyFirstPhase(attrs, inventory, table, go1);
            Check(attrs.Add[0] == 5 && attrs.Add[1] == 5 && attrs.Add[2] == 5
                && attrs.Add[3] == 5 && attrs.Add[4] == 5,
                "相位 1：Group 0 的 Value 加到镜像五维（+280..+296）");
            Check(!GameObjectStorage.TryGetI32(go1, 3264, out int phase1Dr) || phase1Dr == 0,
                "相位 1：不写 +3264（Group 1 的 +259 只在相位 0）");

            // ---- 相位 0：+255..257 公式族 + +259 Group 1 ----
            var attrs2 = new CharacterAttributes { Level = 10, MasterLevel = 2 };
            var go2 = new GameObject(23311, session);
            var inventory2 = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < inventory2.Length; i++) { inventory2[i] = ItemSlot.CreateCleared(); }
            void Place2(int slot, ushort index, byte o255 = 0xFF, byte o256 = 0xFF, byte o259 = 0xFF)
            {
                inventory2[slot].ItemIndex = index;
                inventory2[slot].EquipmentOccupiedFlag = 1;
                inventory2[slot].Durability = 100f;
                inventory2[slot].SetByte(255, o255);
                inventory2[slot].SetByte(256, o256);
                inventory2[slot].SetByte(259, o259);
            }

            Place2(0, 9001, o255: 6, o256: 8, o259: 4);   // 防具：+360 100、+3264 33+4
            Place2(1, 9002, o255: 7);                     // 武器魔法：公式行1 → +824/828 15
            Place2(2, 9003, o255: 6);                     // 武器诅咒：公式行2 → +832/836 7
            Place2(3, 9004, o255: 6);                     // 武器物理：公式行2 → +840..852 7
            Place2(4, 9005, o255: 6);                     // Group 25 ⇒ 整槽跳过
            Place2(5, 9006, o255: 6);                     // 非 14/15/18/27/33/55 ⇒ 跳过
            MasteryItemOptionApply.ApplySecondPhase(attrs2, inventory2, table, go2);

            Check(attrs2.SessInt168 == 100, "相位 0：防具 +255=6 → +360（SessInt168 +100）");
            Check(attrs2.SessInt16C == 0, "相位 0：防具 +255=6 不走 +364");
            Check(GameObjectStorage.TryGetI32(go2, 3264, out int dr) && dr == 37,
                "相位 0：+256=8 的公式 33 与 +259 Group1 的 Value 4 都落 +3264");
            Check(GameObjectStorage.TryGetI32(go2, 824, out int magMin) && magMin == 15
                && GameObjectStorage.TryGetI32(go2, 828, out int magMax) && magMax == 15,
                "武器 KindA 12 → 魔法伤害 +824/+828");
            Check(GameObjectStorage.TryGetI32(go2, 832, out int curMin) && curMin == 7
                && GameObjectStorage.TryGetI32(go2, 836, out int curMax) && curMax == 7,
                "武器 KindA 14 → 诅咒伤害 +832/+836");
            Check(GameObjectStorage.TryGetI32(go2, 840, out int p0) && p0 == 7
                && GameObjectStorage.TryGetI32(go2, 844, out int p1) && p1 == 7
                && GameObjectStorage.TryGetI32(go2, 848, out int p2) && p2 == 7
                && GameObjectStorage.TryGetI32(go2, 852, out int p3) && p3 == 7,
                "武器其余 KindA → 物理伤害 +840/+844/+848/+852");
            Check(attrs2.Add[0] == 0 && attrs2.Add[4] == 0,
                "相位 0：不写镜像五维（+259 Group0 只在相位 1）");

            // 幂等：同一对象再跑一次，对象偏移不翻倍（SessInt 由 5b 每轮重算，此处手动归零）。
            attrs2.SessInt168 = 0;
            attrs2.SessInt16C = 0;
            MasteryItemOptionApply.ApplySecondPhase(attrs2, inventory2, table, go2);
            Check(attrs2.SessInt168 == 100
                && GameObjectStorage.TryGetI32(go2, 3264, out int dr2) && dr2 == 37
                && GameObjectStorage.TryGetI32(go2, 824, out int mag2) && mag2 == 15,
                "贡献账本幂等：重跑相位 0 后 +3264/+824 不翻倍");

            // ---- 权威数据链：MasteryOption.xml Group1/Index8 → Formula type 10 row4 = 100 ----
            string serverRoot = FindOriginalServerRoot();
            MasteryItemOptionTable realOptions = MasteryItemOptionTable.Load(
                Path.Combine(serverRoot, "Data", "Item", "Mastery - Settings", "MasteryOption.xml"), null);
            FormulaTable realFormula = FormulaTable.Load(
                Path.Combine(serverRoot, "Data", "Skill", "Formula.txt"), null, out string? realError)!;
            MasteryItemOptionTable.Install(realOptions);
            FormulaTable.Install(realFormula);
            Check(realError is null && realOptions.TryGetOption(1, 8, out int realRow) && realRow == 4,
                "真 MasteryOption.xml：Group1/Index8 → Formula row 4");
            Check(FormulaTable.TryGetCurrent(10, 4, out string realBody)
                && (int)FormulaEvaluator.Evaluate(realBody, [0, 0], out _, out _) == 100,
                "真 Formula.txt type 10 row4 = (%d*0)+100");
            var attrs3 = new CharacterAttributes { Level = 1, MasterLevel = 0 };
            var go3 = new GameObject(23312, session);
            var inventory3 = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < inventory3.Length; i++) { inventory3[i] = ItemSlot.CreateCleared(); }
            inventory3[0].ItemIndex = 9001;
            inventory3[0].EquipmentOccupiedFlag = 1;
            inventory3[0].Durability = 100f;
            inventory3[0].SetByte(255, 0xFF);
            inventory3[0].SetByte(256, 8);
            MasteryItemOptionApply.ApplySecondPhase(attrs3, inventory3, table, go3);
            Check(GameObjectStorage.TryGetI32(go3, 3264, out int realDr) && realDr == 100,
                "真数据链：防具 +256=8 → +3264 +100");
        }
        finally
        {
            ItemTable.Install(savedItems);
            MasteryItemOptionTable.Install(savedOptions);
            FormulaTable.Install(savedFormula);
            try { File.Delete(formulaPath); } catch (IOException) { }
        }

        Console.WriteLine($"MASTERY-OPTION CHECKS: {checks}");
        return checks;
    }

    private static string FindOriginalServerRoot()
    {
        string[] candidates =
        [
            @"E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER",
            @"E:\MU单机\S21\MUPAK\MUS2026\SERVER",
        ];
        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "Data", "Item", "Mastery - Settings", "MasteryOption.xml")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("mastery-option: original SERVER data root not found");
    }
}
