using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// G-43 pass#15（<c>sub_140027AB0</c> → <c>sub_140028260</c>）的 **+259 分支**台架。
/// 合成 Legacy OptionArmor/Weapon 表覆盖 type 1..6 与两相位；相位 0 特例支未移植，
/// 只验本类覆盖的范围。
/// </summary>
internal static class SelfTestLegendaryItemOption
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("legendary-option: " + message); }
        }

        ItemTable items = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="0">
                <Item Index="9201" ItemGroup="47" KindA="1" KindB="47" Level="5" Width="1" Height="1" Durability="100" Name="LegendArmor"/>
                <Item Index="9202" ItemGroup="45" KindA="1" KindB="45" Level="5" Width="1" Height="1" Durability="100" Name="LegendWeapon"/>
                <Item Index="9203" ItemGroup="47" KindA="1" KindB="99" Level="5" Width="1" Height="1" Durability="100" Name="NotLegendary"/>
                <Item Index="9204" ItemGroup="46" KindA="1" KindB="46" Level="5" Width="1" Height="1" Durability="100" Name="Group46"/>
                <Item Index="9205" ItemGroup="45" KindA="12" KindB="45" Level="5" Width="1" Height="1" Durability="100" Name="LegendWeaponMagic"/>
                <Item Index="9206" ItemGroup="48" KindA="1" KindB="48" Level="5" Width="1" Height="1" Durability="100" Name="FairyShield"/>
                <Item Index="9207" ItemGroup="49" KindA="1" KindB="49" Level="5" Width="1" Height="1" Durability="100" Name="LancerShield"/>
                <Item Index="9208" ItemGroup="56" KindA="1" KindB="56" Level="5" Width="1" Height="1" Durability="100" Name="AltShield"/>
              </Section>
            </ItemList>
            """);
        Check(items.Count == 8, "fixture item table loads eight entries");

        LegendaryItemTable legendary = LegendaryItemTable.Parse(
            """
            <LegendaryItem>
              <LegendaryWeaponOptionList>
                <Group ItemGroup="0">
                  <Option ID="3" FormulaID="10" OptionType="3" Val2="1" />
                  <Option ID="4" FormulaID="50" OptionType="3" Val2="2" />
                  <Option ID="255" FormulaID="10" OptionType="3" Val2="0" />
                </Group>
              <Group ItemGroup="1">
                <Option ID="255" FormulaID="10" OptionType="99" Val2="999" />
                <Option ID="0" FormulaID="10" OptionType="99" Val2="999" />
                <Option ID="1" FormulaID="20" OptionType="99" Val2="999" />
                <Option ID="2" FormulaID="30" OptionType="99" Val2="999" />
                <Option ID="3" FormulaID="40" OptionType="99" Val2="999" />
                <Option ID="4" FormulaID="60" OptionType="99" Val2="999" />
                <Option ID="5" FormulaID="10" OptionType="99" Val2="999" />
                </Group>
                <Group ItemGroup="2">
                <Option ID="255" FormulaID="20" OptionType="99" Val2="999" />
                <Option ID="0" FormulaID="10" OptionType="99" Val2="999" />
                <Option ID="1" FormulaID="20" OptionType="99" Val2="999" />
                <Option ID="2" FormulaID="30" OptionType="99" Val2="999" />
                <Option ID="3" FormulaID="40" OptionType="99" Val2="999" />
                <Option ID="4" FormulaID="60" OptionType="99" Val2="999" />
                <Option ID="5" FormulaID="10" OptionType="99" Val2="999" />
                </Group>
                <Group ItemGroup="3">
                <Option ID="255" FormulaID="30" OptionType="99" Val2="999" />
                <Option ID="0" FormulaID="10" OptionType="99" Val2="999" />
                <Option ID="1" FormulaID="20" OptionType="99" Val2="999" />
                <Option ID="2" FormulaID="30" OptionType="99" Val2="999" />
                <Option ID="3" FormulaID="40" OptionType="99" Val2="999" />
                <Option ID="4" FormulaID="60" OptionType="99" Val2="999" />
                <Option ID="5" FormulaID="10" OptionType="99" Val2="999" />
                </Group>
                </LegendaryWeaponOptionList>
              <LegendaryItemBonusOption>
                <OptionArmorList>
                  <Option Level="7" Option0="1" OptionValue0="10" Option1="3" OptionValue1="20"
                          Option2="-1" OptionValue2="-1" Option3="-1" OptionValue3="-1" />
                </OptionArmorList>
                <OptionWeaponList>
                  <Option Level="9" Option0="2" OptionValue0="10" Option1="4" OptionValue1="20"
                          Option2="5" OptionValue2="30" Option3="6" OptionValue3="40" />
                </OptionWeaponList>
              </LegendaryItemBonusOption>
            </LegendaryItem>
            """);
        Check(legendary.TryGetWeapon(0, 3, out var weaponOpt1) && weaponOpt1.FormulaId == 10
            && weaponOpt1.Val2 == 1 && legendary.TryGetWeapon(0, 4, out var weaponOpt2)
            && weaponOpt2.Val2 == 2,
            "synthetic LegendaryWeaponOptionList Group0 rows load");
        Check(legendary.TryGetArmorOption(7, out var armorRow)
            && armorRow.Options[0] == 1 && armorRow.Values[0] == 10
            && armorRow.Options[1] == 3 && armorRow.Values[1] == 20,
            "synthetic OptionArmorList Level7 = (1,10) (3,20)");
        Check(legendary.TryGetWeaponOption(9, out var weaponRow)
            && weaponRow.Options[3] == 6 && weaponRow.Values[3] == 40,
            "synthetic OptionWeaponList Level9 four pairs");

        LegendaryItemTable savedLegendary = LegendaryItemTable.Current;
        ItemTable savedItems = ItemTable.Current;
        FormulaTable? savedFormula = FormulaTable.Current;
        string formulaPath = Path.Combine(Path.GetTempPath(), $"gs-legendary-{Guid.NewGuid():N}.txt");
        File.WriteAllText(formulaPath,
            """
            //ExcellentOption
            1
            //Index Formula
            10 "(%d*0)+10"
            20 "(%d*0)+20"
            30 "(%d*0)+30"
            40 "(%d*0)+40"
            50 "(%d*0)+1000"
            60 "%d+%d"
            end
            """);
        FormulaTable formula = FormulaTable.Load(formulaPath, null, out string? formulaError)!;

        ItemTable.Install(items);
        LegendaryItemTable.Install(legendary);
        FormulaTable.Install(formula);
        try
        {
            Check(formulaError is null, "synthetic Formula type 1 parses");
            using var session = new ClientSession(23330, new TcpClient())
            {
                AccountId = "legendary",
                CharacterName = "Legendary",
                Type = SessionType.Player,
                State = SessionState.InGame,
            };

            ItemSlot[] Inventory()
            {
                var slots = new ItemSlot[InventoryLedger.SlotCount];
                for (int i = 0; i < slots.Length; i++) { slots[i] = ItemSlot.CreateCleared(); }
                return slots;
            }

            void Place(ItemSlot[] inv, int slot, ushort index, byte key259)
            {
                inv[slot].ItemIndex = index;
                inv[slot].EquipmentOccupiedFlag = 1;
                inv[slot].Durability = 100f;
                inv[slot].SetByte(259, key259);
            }

            ItemSlot[] inv = Inventory();
            Place(inv, 0, 9201, 7);
            Place(inv, 1, 9202, 9);

            var attrs0 = new CharacterAttributes();
            var go0 = new GameObject(23330, session);
            LegendaryItemOptionApply.ApplySecondPhase(attrs0, inv, items, go0);
            Check(GameObjectStorage.TryGetI32(go0, 932, out int defense) && defense == 10,
                "相位 0：Armor type1 → +932 +10");
            Check(GameObjectStorage.TryGetI32(go0, 5540, out int extraDef) && extraDef == 10,
                "相位 0：Weapon type2 → +5540 +10");
            Check(GameObjectStorage.TryGetI32(go0, 5564, out int nuke) && nuke == 20
                && GameObjectStorage.TryGetI32(go0, 5568, out int bolt) && bolt == 30
                && GameObjectStorage.TryGetI32(go0, 5572, out int aoe) && aoe == 40,
                "相位 0：Weapon type4/5/6 → 5564/5568/5572");
            Check(attrs0.Add[0] == 0 && attrs0.Add[4] == 0,
                "相位 0：type3 不写镜像五维");

            var attrs1 = new CharacterAttributes();
            var go1 = new GameObject(23331, session);
            LegendaryItemOptionApply.ApplyFirstPhase(attrs1, inv, items, go1);
            Check(attrs1.Add[0] == 20 && attrs1.Add[1] == 20 && attrs1.Add[2] == 20
                && attrs1.Add[3] == 20 && attrs1.Add[4] == 20,
                "相位 1：Armor type3 → 五维各 +20");
            Check(!GameObjectStorage.TryGetI32(go1, 932, out int noDef) || noDef == 0,
                "相位 1：type1 不写 +932");

            // KindB99 and +259=FF skip; group46 is a valid armor branch.
            ItemSlot[] skipInv = Inventory();
            Place(skipInv, 0, 9203, 7);   // KindB 99
            Place(skipInv, 1, 9204, 7);   // KindB 46, group 46
            Place(skipInv, 2, 9201, 0xFF); // 合法件但无 +259
            var attrs2 = new CharacterAttributes();
            var go2 = new GameObject(23332, session);
            LegendaryItemOptionApply.ApplySecondPhase(attrs2, skipInv, items, go2);
            Check(GameObjectStorage.TryGetI32(go2, 932, out int skipDef) && skipDef == 10
                && attrs2.Add[0] == 0,
                "group46 reads Armor options while KindB99 and FF remain skipped");

            // ---- 相位 0 的 +258 特例支（组45 → WeaponGroup(0)）----
            ItemSlot[] specialInv = Inventory();
            specialInv[0].ItemIndex = 9205;
            specialInv[0].EquipmentOccupiedFlag = 1;
            specialInv[0].Durability = 100f;
            specialInv[0].SetByte(226, 0x33);
            specialInv[0].SetByte(203, 0);
            specialInv[0].SetByte(258, (4 << 3) | 3); // high=4 (Val2=2), low=3 (Val2=1)
            specialInv[0].SetByte(259, 0xFF);         // 不走 +259 分支
            var attrs6 = new CharacterAttributes();
            var go6 = new GameObject(23334, session);
            LegendaryItemOptionApply.Stats stats6 =
                LegendaryItemOptionApply.ApplySecondPhase(attrs6, specialInv, items, go6);
            // 0xFF → 3092 +10；ID3/Val2=1 → 824/828 +10；ID4/Val2=2 → 1000/33/20+0.05 → +1
            Check(GameObjectStorage.TryGetF32(go6, 3092, out float excellent) && excellent == 10f,
                "相位0特例：0xFF → +3092 +10");
            Check(GameObjectStorage.TryGetI32(go6, 824, out int magicMin) && magicMin == 11
                && GameObjectStorage.TryGetI32(go6, 828, out int magicMax) && magicMax == 11,
                "相位0特例：KindA12 + Val2 1/2 → +824/+828 共 11");
            Check(stats6.Applied >= 3, "相位0特例：三次武器选项均计数");

            // Shield map groups are live: test 0xFF plus both three-bit options.
            ItemSlot[] shieldInv = Inventory();
            shieldInv[0].ItemIndex = 9201;
            shieldInv[0].EquipmentOccupiedFlag = 1;
            shieldInv[0].Durability = 100f;
            shieldInv[0].SetByte(226, 0x33);
            shieldInv[0].SetByte(203, 0);
            shieldInv[0].SetByte(258, (3 << 3) | 2);
            shieldInv[0].SetByte(259, 0xFF);
            var shieldAttrs = new CharacterAttributes { Level = 10, MasterLevel = 2 };
            var shieldGo = new GameObject(23335, session);
            LegendaryItemOptionApply.Stats stats7 =
                LegendaryItemOptionApply.ApplySecondPhase(shieldAttrs, shieldInv, items, shieldGo);
            Check(stats7.Applied == 3 && stats7.ShieldHelperSkipped == 0
                && shieldAttrs.SessInt168 == 30 && shieldAttrs.SessInt16C == 40,
                "group47 applies FF, high=3 mana, low=2 life; OptionType/Val2 are not shield dispatch keys");
            Check(GameObjectStorage.TryGetI32(shieldGo, 3376, out int shieldDefense) && shieldDefense == 10,
                "group1 FF writes ImproveSheldDefence");
            shieldInv[0].SetByte(258, 0); // both option IDs are 0; native applies it twice
            LegendaryItemOptionApply.ApplySecondPhase(shieldAttrs, shieldInv, items, shieldGo);
            Check(GameObjectStorage.TryGetI32(shieldGo, 3272, out int reflect) && reflect == 20,
                "equal shield option IDs are not deduplicated");
            shieldInv[0].ClearInPlace();
            GameObjectStorage.TrySetI32(shieldGo, 3272, reflect + 7);
            LegendaryItemOptionApply.ApplyFirstPhase(shieldAttrs, shieldInv, items, shieldGo);
            Check(GameObjectStorage.TryGetI32(shieldGo, 3272, out reflect) && reflect == 27,
                "phase one does not clear phase-zero persistent contributions");
            LegendaryItemOptionApply.ApplySecondPhase(shieldAttrs, shieldInv, items, shieldGo);
            Check(GameObjectStorage.TryGetI32(shieldGo, 3272, out reflect) && reflect == 7
                && GameObjectStorage.TryGetI32(shieldGo, 3376, out shieldDefense) && shieldDefense == 0,
                "unequip removes prior shield contributions but preserves other sources");
            foreach (var expected in new[] { (9206, 5100, 20), (9207, 3376, 30), (9208, 3376, 10) })
            {
                Place(shieldInv, 0, (ushort)expected.Item1, 0xFF);
                shieldInv[0].SetByte(226, 0x33); shieldInv[0].SetByte(203, 0);
                shieldInv[0].SetByte(258, (4 << 3) | 1);
                var attrsShield = new CharacterAttributes { Level = 10, MasterLevel = 2 };
                var goShield = new GameObject(23336 + expected.Item1, session);
                LegendaryItemOptionApply.ApplySecondPhase(attrsShield, shieldInv, items, goShield);
                Check(GameObjectStorage.TryGetI32(goShield, expected.Item2, out int baseValue) && baseValue == expected.Item3,
                    $"shield group {expected.Item1} selects the native FF target and map");
                int option4Offset = expected.Item1 == 9207 ? 5104 : 3264;
                Check(GameObjectStorage.TryGetI32(goShield, option4Offset, out int value4) && value4 == 17
                    && GameObjectStorage.TryGetI32(goShield, 940, out int rate) && rate == 20,
                    "option4 uses item Level=5 plus total Level=12; option1 writes defense success rate");
            }

            // Use the production recalc orchestrator, including both phases and
            // the direct AddLife/AddMana reset between them.
            using (var recalcSession = new ClientSession(23340, new TcpClient())
                { Attributes = new CharacterAttributes { Level = 10, MasterLevel = 2 } })
            {
                var recalcGo = new GameObject(23340, recalcSession);
                ItemSlot[] recalcInventory = Inventory();
                Place(recalcInventory, 0, 9201, 0xFF);
                recalcInventory[0].SetByte(226, 0x33); recalcInventory[0].SetByte(203, 0);
                recalcInventory[0].SetByte(258, (3 << 3) | 2);
                GameObjectStorage.TrySetI32(recalcGo, 3376, 71);
                for (int round = 0; round < 2; round++)
                {
                    CharacterRecalc.Recalculate(recalcSession.Attributes, recalcInventory, go: recalcGo);
                    Check(recalcSession.Attributes.SessInt168 == 30 && recalcSession.Attributes.SessInt16C == 40
                        && GameObjectStorage.TryGetI32(recalcGo, 3376, out int value) && value == 81,
                        "production recalc restores direct shield stats each round without compounding persistent bonuses");
                }
                recalcInventory[0].ClearInPlace();
                CharacterRecalc.Recalculate(recalcSession.Attributes, recalcInventory, go: recalcGo);
                Check(recalcSession.Attributes.SessInt168 == 0 && recalcSession.Attributes.SessInt16C == 0
                    && GameObjectStorage.TryGetI32(recalcGo, 3376, out int restored) && restored == 71,
                    "production recalc after unequip clears shield life/mana and preserves independent defense bonus");
            }

            // 权威件形状：WeaponGroup(0)、OptionArmorList、OptionWeaponList 都有真实行。
            string serverRoot = FindOriginalServerRoot();
            LegendaryItemTable real = LegendaryItemTable.Load(
                Path.Combine(serverRoot, "Data", "Item", "LegendaryItem.xml"), null);
            Check(real.WeaponGroup(0).Count > 0 && real.ArmorOptions.Count > 0
                && real.WeaponOptions.Count > 0,
                "真 LegendaryItem.xml：WeaponGroup(0)/OptionArmorList/OptionWeaponList 非空");

            // 缺公式行 ⇒ 只计数，不写
            var missing = LegendaryItemTable.Parse(
                """
                <LegendaryItem><LegendaryItemBonusOption><OptionArmorList>
                  <Option Level="7" Option0="1" OptionValue0="99" Option1="-1" OptionValue1="-1"
                          Option2="-1" OptionValue2="-1" Option3="-1" OptionValue3="-1" />
                </OptionArmorList></LegendaryItemBonusOption></LegendaryItem>
                """);
            LegendaryItemTable.Install(missing);
            var attrs3 = new CharacterAttributes();
            var go3 = new GameObject(23333, session);
            LegendaryItemOptionApply.Stats stats3 =
                LegendaryItemOptionApply.ApplySecondPhase(attrs3, inv, items, go3);
            Check(stats3.MissingFormula == 1
                && (!GameObjectStorage.TryGetI32(go3, 932, out int missingDef) || missingDef == 0),
                "缺公式行：MissingFormula=1，不写 +932");
        }
        finally
        {
            ItemTable.Install(savedItems);
            LegendaryItemTable.Install(savedLegendary);
            FormulaTable.Install(savedFormula);
            try { File.Delete(formulaPath); } catch (IOException) { }
        }

        Console.WriteLine($"LEGENDARY-OPTION CHECKS: {checks}");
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
            if (File.Exists(Path.Combine(candidate, "Data", "Item", "LegendaryItem.xml")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("legendary-option: original SERVER data root not found");
    }
}
