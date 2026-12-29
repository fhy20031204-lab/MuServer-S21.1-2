using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// G-43 pass#11（<c>sub_1402469A0</c> → <c>sub_140246A30</c>）台架。
/// 数据源 = <c>ItemGradeOption.xml</c>（原版 map <c>qword_144EA4820</c>）；
/// 合成夹具覆盖 mode 0/1 与两相位，末尾用权威 XML 再跑一条真数据链。
/// </summary>
internal static class SelfTestMasteryGradeOption
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("mastery-grade: " + message); }
        }

        ItemTable table = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="0">
                <Item Index="9101" ItemGroup="15" KindA="900" KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="GradeMode0"/>
                <Item Index="9102" ItemGroup="15" KindA="901" KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="GradeMode1"/>
                <Item Index="9103" ItemGroup="15" KindA="76"  KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="Real4thWing"/>
                <Item Index="9104" ItemGroup="15" KindA="999" KindB="1" Level="1" Width="1" Height="1" Durability="100" Name="NoGrade"/>
              </Section>
            </ItemList>
            """);
        Check(table.Count == 4, "fixture table loads four entries");

        ItemGradeOptionTable synthetic = ItemGradeOptionTable.Parse(BuildSyntheticXml());
        Check(synthetic.KindCount == 2 && synthetic.OptionCount == 22,
            "synthetic ItemGradeOption = 2 KindA × 11 options");

        ItemGradeOptionTable saved = ItemGradeOptionTable.Current;
        ItemTable savedItems = ItemTable.Current;

        ItemTable.Install(table);
        ItemGradeOptionTable.Install(synthetic);
        try
        {
            using var session = new ClientSession(23320, new TcpClient())
            {
                AccountId = "grade",
                CharacterName = "Grade",
                Type = SessionType.Player,
                State = SessionState.InGame,
            };

            ItemSlot[] Inventory()
            {
                var slots = new ItemSlot[InventoryLedger.SlotCount];
                for (int i = 0; i < slots.Length; i++) { slots[i] = ItemSlot.CreateCleared(); }
                return slots;
            }

            void Place(ItemSlot[] inv, int slot, ushort index, byte opt261,
                byte o255 = 0xFF, byte o256 = 0xFF, byte o257 = 0xFF, byte o258 = 0xFF,
                byte o259 = 0xFF, byte o272 = 0xFF, byte o273 = 0xFF, byte o274 = 0xFF)
            {
                inv[slot].ItemIndex = index;
                inv[slot].EquipmentOccupiedFlag = 1;
                inv[slot].Durability = 100f;
                inv[slot].SetByte(261, opt261);
                inv[slot].SetByte(255, o255);
                inv[slot].SetByte(256, o256);
                inv[slot].SetByte(257, o257);
                inv[slot].SetByte(258, o258);
                inv[slot].SetByte(259, o259);
                inv[slot].SetByte(272, o272);
                inv[slot].SetByte(273, o273);
                inv[slot].SetByte(274, o274);
            }

            // ---- mode 0 两相位 ----
            ItemSlot[] inv = Inventory();
            Place(inv, 0, 9101, 1,
                o255: 0x01,  // pos 0, tier 1 → 1
                o256: 0x42,  // pos 4, tier 2 → 402
                o257: 0x63,  // pos 6, tier 3 → 603
                o258: 0x70,  // pos 7, tier 0 → 700 (phase 1 only)
                o259: 0xA1); // pos 10, tier 1 → 1001 (phase 1 only)
            var attrs0 = new CharacterAttributes();
            var go0 = new GameObject(23320, session);
            MasteryGradeOptionApply.ApplySecondPhase(attrs0, inv, table, go0);
            Check(attrs0.Add[0] == 0 && attrs0.Add[1] == 0,
                "mode0 相位 0：位置 7/10 不写镜像五维");
            Check(GameObjectStorage.TryGetF32(go0, 3336, out float manaRate) && manaRate == 1f,
                "mode0 相位 0：位置 0 → +3336 (float)");
            Check(GameObjectStorage.TryGetI32(go0, 924, out int speed924) && speed924 == 402
                && GameObjectStorage.TryGetI32(go0, 928, out int speed928) && speed928 == 402,
                "mode0 相位 0：位置 4 → +924/+928 (int)");
            Check(GameObjectStorage.TryGetF32(go0, 3068, out float doubleRate) && doubleRate == 603f,
                "mode0 相位 0：位置 6 → +3068 (float)");
            Check(!GameObjectStorage.TryGetF32(go0, 3332, out float empty1) || empty1 == 0f,
                "mode0 相位 0：未出现的选项不写");

            var attrs1 = new CharacterAttributes();
            var go1 = new GameObject(23321, session);
            MasteryGradeOptionApply.ApplyFirstPhase(attrs1, inv, table, go1);
            Check(attrs1.Add[0] == 700 && attrs1.Add[1] == 1001
                && attrs1.Add[2] == 0 && attrs1.Add[3] == 0,
                "mode0 相位 1：位置 7→Str / 10→Dex，其余不写");
            Check(!GameObjectStorage.TryGetF32(go1, 3336, out float noPhase1) || noPhase1 == 0f,
                "mode0 相位 1：不写战斗属性");

            // ---- mode 1：3 字节、tier 恒 0 ----
            ItemSlot[] inv1 = Inventory();
            Place(inv1, 0, 9102, 1, o272: 2, o273: 8, o274: 5);
            var attrs2 = new CharacterAttributes();
            var go2 = new GameObject(23322, session);
            MasteryGradeOptionApply.ApplySecondPhase(attrs2, inv1, table, go2);
            Check(GameObjectStorage.TryGetF32(go2, 3328, out float reflect) && reflect == 200f
                && GameObjectStorage.TryGetF32(go2, 3092, out float excellent) && excellent == 500f,
                "mode1 相位 0：+272=2 → +3328、+274=5 → +3092（tier 0）");
            Check(attrs2.Add[2] == 0, "mode1 相位 0：位置 8 不在本相位");

            var attrs3 = new CharacterAttributes();
            var go3 = new GameObject(23323, session);
            MasteryGradeOptionApply.ApplyFirstPhase(attrs3, inv1, table, go3);
            Check(attrs3.Add[2] == 800, "mode1 相位 1：位置 8 → AddVitality(+288)");
            Check(!GameObjectStorage.TryGetF32(go3, 3328, out float noMode1) || noMode1 == 0f,
                "mode1 相位 1：不写 +3328");

            // ---- +261 生产者：KindA 命中 ItemGradeOption map ----
            ItemSlot gradeSlot = ItemSlot.CreateCleared();
            gradeSlot.ItemIndex = 9101;
            ItemDurability.ApplySlotDerivation(gradeSlot, table);
            Check(gradeSlot.GetByte(261) == 1, "+261 生产者：KindA 900 命中 ⇒ 1");
            ItemSlot noGradeSlot = ItemSlot.CreateCleared();
            noGradeSlot.ItemIndex = 9104;
            ItemDurability.ApplySlotDerivation(noGradeSlot, table);
            Check(noGradeSlot.GetByte(261) == 0, "+261 生产者：KindA 999 未命中 ⇒ 0");

            // ---- 权威 XML：4th Wing (KindA76, type0) / 5th Wing (KindA106, type1) ----
            string serverRoot = FindOriginalServerRoot();
            ItemGradeOptionTable real = ItemGradeOptionTable.Load(
                Path.Combine(serverRoot, "Data", "Item", "ItemGradeOption.xml"), null);
            Check(real.TryGetGradeKind(76, out int mode76, out var opt76)
                && mode76 == 0 && opt76.Length == 11 && opt76[4].Values[2] == 9,
                "真 XML：KindA76 type0，option4 GradeValue2 = 9");
            Check(real.TryGetGradeKind(106, out int mode106, out var opt106)
                && mode106 == 1 && opt106[7].Values[0] == 65,
                "真 XML：KindA106 type1，option7 GradeValue0 = 65");

            ItemGradeOptionTable.Install(real);
            ItemSlot[] realInv = Inventory();
            Place(realInv, 0, 9103, 1, o255: 0x42, o256: 0x73);
            var attrs4 = new CharacterAttributes();
            var go4 = new GameObject(23324, session);
            MasteryGradeOptionApply.ApplySecondPhase(attrs4, realInv, table, go4);
            Check(GameObjectStorage.TryGetI32(go4, 924, out int realSpeed) && realSpeed == 9,
                "真数据链相位 0：4th Wing 位置4 tier2 → +924/+928 +9");
            var attrs5 = new CharacterAttributes();
            var go5 = new GameObject(23325, session);
            MasteryGradeOptionApply.ApplyFirstPhase(attrs5, realInv, table, go5);
            Check(attrs5.Add[0] == 65, "真数据链相位 1：4th Wing 位置7 tier3 → AddStrength +65");
        }
        finally
        {
            ItemTable.Install(savedItems);
            ItemGradeOptionTable.Install(saved);
        }

        Console.WriteLine($"MASTERY-GRADE CHECKS: {checks}");
        return checks;
    }

    private static string BuildSyntheticXml()
    {
        var sb = new StringBuilder();
        sb.AppendLine("<ItemGradeOption><OptionList>");
        for (int kind = 0; kind < 2; kind++)
        {
            int kindA = 900 + kind;
            sb.AppendLine($"<ItemOption ItemKindA=\"{kindA}\" ItemOptionType=\"{kind}\" Name=\"Synthetic{kind}\">");
            for (int i = 0; i <= 10; i++)
            {
                sb.Append($"<Option Index=\"{i}\" ");
                for (int tier = 0; tier <= 9; tier++)
                {
                    sb.Append($"GradeValue{tier}=\"{i * 100 + tier}\" ");
                }
                sb.AppendLine("Rate=\"5000\" />");
            }
            sb.AppendLine("</ItemOption>");
        }
        sb.AppendLine("</OptionList><RateList>");
        for (int kind = 0; kind < 2; kind++)
        {
            int kindA = 900 + kind;
            sb.AppendLine($"<RateOption ItemKindA=\"{kindA}\" ItemOptionType=\"{kind}\" Name=\"Synthetic{kind}\">");
            for (int i = 0; i <= 10; i++)
            {
                sb.Append($"<Option Index=\"{i}\" GradeRate0=\"1000000\" ");
                for (int tier = 1; tier <= 9; tier++) { sb.Append($"GradeRate{tier}=\"0\" "); }
                sb.AppendLine("/>");
            }
            sb.AppendLine("</RateOption>");
        }
        sb.AppendLine("</RateList></ItemGradeOption>");
        return sb.ToString();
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
            if (File.Exists(Path.Combine(candidate, "Data", "Item", "ItemGradeOption.xml")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("mastery-grade: original SERVER data root not found");
    }
}
