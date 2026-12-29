namespace MuServer.GameServer;

/// <summary>
/// 卓越（ItemOption）消费链接线台架 —— 展开 <c>sub_14039DC50</c> / 选项块 <c>sub_14037A450</c>
/// 走原版一键端真 <c>ItemOption.xml</c>，两相位施加 <c>sub_14039DD30 + sub_14039DED0</c>
/// 用合成目录（偏移与门可直接断言）。
/// </summary>
internal static class SelfTestItemOption
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("item-option: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-item-option"));
        ItemOptionTable real = ItemOptionTable.Load(
            Path.Combine(serverRoot, "Data", "Item", "ItemOption - Settings", "ItemOption.xml"), log);
        Check(real.KeyCount == 2718 && real.OptionCount == 16305,
            $"real ItemOption.xml 2718 keys / 16305 options (got {real.KeyCount}/{real.OptionCount})");
        ItemOptionTable.Install(real);
        ItemTable.Install(ItemTable.Empty);
        try
        {
            // ---- 1) 展开门：无旗 ⇒ 全不展开 ----
            ItemSlot bare = Expand(code: 0, level: 0);
            Check(bare.GetUInt16(46) == 0 && bare.GetUInt16(48) == 0 && bare.GetUInt16(50) == 0
                && bare.Flag200 == 0 && bare.Flag201 == 0 && bare.Flag202 == 0,
                "Kris with no excellence flags expands nothing (RequiereOption1..3 all gate)");

            // ---- 2) 三旗齐 ⇒ T0/T1/T2 命中（Kris T1=84/5、T2=80/4） ----
            ItemSlot kris = Expand(code: 0, level: 0, option1: 1, option2: 1, option3: 1);
            Check(kris.GetUInt16(46) == 0 && kris.GetUInt16(48) == 84 && kris.GetUInt16(80) == 5
                && kris.GetUInt16(50) == 80 && kris.GetUInt16(82) == 4,
                "Kris expands T1 → 84/5 and T2 → 80/4");
            Check(kris.Flag200 == 1 && kris.Flag201 == 1 && kris.Flag202 == 1,
                "successful 0/1/2 keep the raised +200/+201/+202");

            // ---- 3) +82 *= +202（选项 2 成功支） ----
            ItemSlot doubled = Expand(code: 0, level: 0, option3: 2);
            Check(doubled.GetUInt16(50) == 80 && doubled.GetUInt16(82) == 8,
                $"+82 = 4 * +202 = 8 (got {doubled.GetUInt16(82)})");

            // ---- 4) +110 五乘支（主码 < 6144 且不在 LuckyItem 树） ----
            Check(doubled.GetUInt16(110) == 10,
                $"+110 += 5 * +202 = 10 for code 0 outside the i_34 tree (got {doubled.GetUInt16(110)})");

            // ---- 5) LuckyItem 树命中 ⇒ 不加需 ----
            LuckyItemTable.Install([new LuckyItemEntry(0, 0)]);
            try
            {
                ItemSlot lucky = Expand(code: 0, level: 0, option3: 2);
                Check(lucky.GetUInt16(110) == 0 && lucky.GetUInt16(50) == 80,
                    "i_34 (LuckyItem) hit suppresses the 5x requirement bump but keeps the option");
            }
            finally { LuckyItemTable.Clear(); }

            // ---- 6) 显式清单 0x1801..0x1806 ⇒ 四乘支 ----
            ItemSlot list = Expand(code: 6147, level: 0, option3: 2);
            Check(list.GetUInt16(110) == 8,
                $"+110 += 4 * +202 = 8 for the explicit 6147 list entry (got {list.GetUInt16(110)})");

            // ---- 7) ≥ 6144 且非清单 ⇒ 未命中树也不加需（Wings of Elf 6144） ----
            ItemSlot above = Expand(code: 6144, level: 0, option3: 1);
            Check(above.GetUInt16(50) == 85 && above.GetUInt16(82) == 1 && above.GetUInt16(110) == 0,
                "6144 expands T2 85/1 and takes no +110 bump");

            // ---- 8) 同槽追加 ⇒ 首个「过门」者胜（6147 T2: 85/1 需 N=32，其次 80/4） ----
            ItemSlot skip = Expand(code: 6147, level: 0, option3: 1);
            Check(skip.GetUInt16(50) == 80 && skip.GetUInt16(82) == 4,
                "the 85/1 record is skipped when its RequiereNewOption bit is clear ⇒ 80/4 wins");
            ItemSlot first = Expand(code: 6147, level: 0, option3: 1, newOption: 32);
            Check(first.GetUInt16(50) == 85 && first.GetUInt16(82) == 1,
                "with +203 bit5 the appended 85/1 record wins (first match, not last)");

            // ---- 9) RequiereLevel 门（6676 T10 = L0 与 L3 两条） ----
            ItemSlot ring0 = Expand(code: 6676, level: 0, option2: 0);
            ItemSlot ring3 = Expand(code: 6676, level: 3);
            ItemSlot ring5 = Expand(code: 6676, level: 5);
            Check(ring3.GetUInt16(66) == 96 && ring3.GetUInt16(98) == 10,
                "6676 T10 matches the L=3 record at item level 3");
            Check(ring5.GetUInt16(66) == 0,
                "6676 T10 has no record for level 5 ⇒ stays cleared");
            Check(ring0.GetUInt16(66) == 96 && ring0.GetUInt16(98) == 10,
                "6676 T10 matches the L=0 record at item level 0");

            // ---- 10) XML Skill 覆盖选项 0（Katana 的 T0 记录本身是类型 20） ----
            ItemSlot plain = Expand(code: 3, level: 0, option1: 1);
            Check(plain.GetUInt16(46) == 20 && plain.GetByte(224) == 0,
                $"Katana T0 expands to the XML record type 20 (got {plain.GetUInt16(46)})");
            ItemTable.Install(ItemTable.Parse(
                "<ItemList><Section Index=\"0\">"
                + "<Item Index=\"3\" Skill=\"66\"/>"
                + "<Item Index=\"4\" Skill=\"5\"/>"
                + "</Section></ItemList>"));
            Check(ItemTable.Current.Find(3) is { Skill: 66 }, "synthetic Item.xml carries the Skill column");
            ItemSlot skill66 = Expand(code: 3, level: 0, option1: 1);
            Check(skill66.GetUInt16(46) == 0 && skill66.GetByte(224) == 1,
                "Skill=66 forces type 0 at +46 and raises +224");
            ItemSlot skill5 = Expand(code: 4, level: 0, option1: 1);
            Check(skill5.GetUInt16(46) == 5 && skill5.GetByte(224) == 0,
                "a non-66 Skill overwrites the type without touching +224");
            ItemTable.Install(ItemTable.Empty);
            ItemSlot skillNone = Expand(code: 3, level: 0, option1: 1);
            Check(skillNone.GetUInt16(46) == 20 && skillNone.GetByte(224) == 0,
                "no Item.xml entry ⇒ the record type survives the pass");

            // ---- 11) 职业类（sub_140027870 KindB∈45..49/56）⇒ 选项 2 整槽清零 ----
            ItemTable.Install(ItemTable.Parse(
                "<ItemList><Section Index=\"0\"><Item Index=\"0\" KindB=\"45\"/></Section></ItemList>"));
            ItemSlot classItem = Expand(code: 0, level: 0, option3: 1);
            Check(classItem.GetUInt16(50) == 0 && classItem.GetUInt16(82) == 0 && classItem.GetUInt16(110) == 0,
                "KindB 45 clears +50/+82 and skips the +110 leg");
            ItemTable.Install(ItemTable.Empty);

            // ---- 11b) 选项 3（LABEL_618）：非职业类展开并把 +84 乘 +202 ----
            ItemSlot blade = Expand(code: 18, level: 0, option3: 2);
            Check(blade.GetUInt16(52) == 81 && blade.GetUInt16(84) == 8,
                $"Thunder Blade T3 = 81/4 and +84 *= +202 ⇒ 8 (got {blade.GetUInt16(52)}/{blade.GetUInt16(84)})");

            // ---- 11c) 职业类的选项 3 恒清零且不查目录（原版公式门对恒假 ⇒ 不可达） ----
            ItemTable.Install(ItemTable.Parse(
                "<ItemList><Section Index=\"0\"><Item Index=\"18\" KindB=\"45\"/></Section></ItemList>"));
            ItemSlot bladeClass = Expand(code: 18, level: 0, option3: 2);
            Check(bladeClass.GetUInt16(52) == 0 && bladeClass.GetUInt16(84) == 0,
                "KindB 45 clears +52/+84 without consulting the catalog (sub_14037A130/A1A0 are unsatisfiable)");
            ItemTable.Install(ItemTable.Empty);

            // ---- 11d) 真件 T3 的类型 81 经生产重算落 +824/+828（不是 +832/+836）——同槽差分法 ----
            var bladeAttrs = new CharacterAttributes { Class = 5, Level = 100, MasterLevel = 50 };
            ItemSlot bladeOn = Expand(code: 18, level: 0, option3: 2);
            ItemSlot bladeOff = Expand(code: 18, level: 0, option3: 2);
            for (int i = 0; i < ItemOptionApply.OptionSlots; i++)
            {
                bladeOff.SetUInt16(46 + (2 * i), 0);
                bladeOff.SetUInt16(78 + (2 * i), 0);
            }

            // 槽 18（Blade）不是原生扫描面的成员：固定环只扫 0..11、动态腿只扫 obj+1360 起的槽号，
            // ⇒ 本支必须把它挂在 +1365 上（= 本仓唯一能把任意槽号拉进扫描面的腿）。
            var goBlade = new GameObject(0, null);
            var goBladeOff = new GameObject(0, null);
            ItemSlot[] bladeInv = NewInventory();
            ItemSlot[] bladeInvOff = NewInventory();
            bladeInv[18] = bladeOn;
            bladeInvOff[18] = bladeOff;
            bladeOn.EquipmentOccupiedFlag = 0;
            bladeOff.EquipmentOccupiedFlag = 0;
            GameObjectStorage.TrySetU8(goBlade, GameObjectProperties.DarkSpiritPos, 18);
            GameObjectStorage.TrySetU8(goBladeOff, GameObjectProperties.DarkSpiritPos, 18);
            CharacterRecalc.Recalculate(bladeAttrs, bladeInv, go: goBlade);
            CharacterRecalc.Recalculate(bladeAttrs, bladeInvOff, go: goBladeOff);
            Check(ReadI32(goBlade, 824) - ReadI32(goBladeOff, 824) == 8
                && ReadI32(goBlade, 828) - ReadI32(goBladeOff, 828) == 8
                && ReadI32(goBlade, 832) - ReadI32(goBladeOff, 832) == 0
                && ReadI32(goBlade, 836) - ReadI32(goBladeOff, 836) == 0,
                "the real T3 type 81 adds 8 to +824/+828 only, even for class 5");

            // ---- 12) 施加 a3=1 相位：只有类型 105（+296 += 值×等级 + 10） ----
            var attrs = new CharacterAttributes { Level = 100, MasterLevel = 50 };
            ItemSlot[] inventory = NewInventory();
            inventory[0] = OptionSlot(0, [(105, 20)]);
            inventory[0].Level = 3;
            var go = new GameObject(0, null);
            ItemOptionApply.ApplyFirstPhase(attrs, inventory, go);
            Check(ReadI32(go, 296) == 70,
                $"phase a3=1 applies only 105 ⇒ +296 = 20*3+10 = 70 (got {ReadI32(go, 296)})");

            inventory[1] = OptionSlot(0, [(80, 4)]);
            ItemOptionApply.ApplyFirstPhase(attrs, inventory, go);
            Check(ReadI32(go, 840) == 0 && ReadI32(go, 852) == 0,
                "phase a3=1 ignores every type except 105");

            // ---- 13) 施加 a3=0 相位：类型 80 ⇒ +840..852 += 值 ----
            var go2 = new GameObject(0, null);
            ItemSlot[] inv2 = NewInventory();
            inv2[0] = OptionSlot(0, [(80, 4)]);
            ItemOptionApply.Stats stats = ItemOptionApply.ApplySecondPhase(attrs, inv2, go2);
            Check(ReadI32(go2, 840) == 4 && ReadI32(go2, 844) == 4
                && ReadI32(go2, 848) == 4 && ReadI32(go2, 852) == 4,
                "type 80 adds the value to all four attack accumulators");
            Check(stats.Slots == 1 && stats.Options == 1 && stats.Unmapped == 0,
                $"stats = 1 slot / 1 option / 0 unmapped (got {stats})");

            // ---- 14) 类型 81 回归锁：原版 case 1 = goto LABEL_52 ⇒ 无条件 +824/+828 ----
            var go3 = new GameObject(0, null);
            var wizard = new CharacterAttributes { Class = 5, Level = 100 };
            ItemSlot[] inv3 = NewInventory();
            inv3[0] = OptionSlot(0, [(81, 10)]);
            ItemOptionApply.ApplySecondPhase(wizard, inv3, go3);
            Check(ReadI32(go3, 824) == 10 && ReadI32(go3, 828) == 10
                && ReadI32(go3, 832) == 0 && ReadI32(go3, 836) == 0,
                "type 81 writes +824/+828 even for class 5 (the class gate lives only in type 130)");

            // ---- 15) 类型 130 的职业门（Class==5 ⇒ +832/+836） ----
            var go4 = new GameObject(0, null);
            ItemSlot[] inv4 = NewInventory();
            inv4[0] = OptionSlot(0, [(130, 10)]);
            ItemOptionApply.ApplySecondPhase(wizard, inv4, go4);
            Check(ReadI32(go4, 832) == 10 && ReadI32(go4, 836) == 10 && ReadI32(go4, 824) == 0,
                "type 130 with Class==5 writes +832/+836");
            var go5 = new GameObject(0, null);
            ItemOptionApply.ApplySecondPhase(new CharacterAttributes { Class = 0 }, inv4, go5);
            Check(ReadI32(go5, 824) == 10 && ReadI32(go5, 832) == 0,
                "type 130 with Class!=5 writes +824/+828");

            // ---- 16) 类型 118 需背包第 9 槽主码 ∈ {6736,6779} ----
            var go6 = new GameObject(0, null);
            ItemSlot[] inv6 = NewInventory();
            inv6[0] = OptionSlot(0, [(118, 10)]);
            ItemOptionApply.ApplySecondPhase(attrs, inv6, go6);
            Check(ReadI32(go6, 3128) == 0, "type 118 without the slot-8 item writes nothing");
            inv6[8].ItemIndex = 6736;
            inv6[8].EquipmentOccupiedFlag = 1;
            inv6[8].Durability = 1f;
            ItemOptionApply.ApplySecondPhase(attrs, inv6, go6);
            Check(ReadI32(go6, 3128) == 10 && ReadI32(go6, 3132) == 10,
                "slot 8 main code 6736 opens the type 118 branch");

            // ---- 17) 类型 93 用 (MasterLevel+Level)/值；类型 121 用等级和/值 ----
            var go7 = new GameObject(0, null);
            ItemSlot[] inv7 = NewInventory();
            inv7[0] = OptionSlot(0, [(93, 20)]);
            ItemOptionApply.ApplySecondPhase(attrs, inv7, go7);
            Check(ReadI32(go7, 840) == 7 && ReadI32(go7, 852) == 7,
                $"type 93 ⇒ (50+100)/20 = 7 on +840..852 (got {ReadI32(go7, 840)})");
            var go8 = new GameObject(0, null);
            inv7[0] = OptionSlot(0, [(121, 0)]);
            ItemOptionApply.Stats zero = ItemOptionApply.ApplySecondPhase(attrs, inv7, go8);
            Check(ReadI32(go8, 360) == 0 && zero.Unmapped == 1,
                "type 121 with value 0 divides-by-zero guard ⇒ counted unmapped");

            // ---- 18) 百分比支不复利（同一 GameObject 重算多轮） ----
            var go9 = new GameObject(0, null);
            ItemSlot[] inv9 = NewInventory();
            inv9[0] = OptionSlot(0, [(82, 40)]);
            ItemOptionApply.ApplySecondPhase(attrs, inv9, go9);
            Check(ReadI32(go9, 940) == 40, $"type 82 seeds +940 with 40 (got {ReadI32(go9, 940)})");

            ItemSlot[] inv9b = NewInventory();
            inv9b[0] = OptionSlot(0, [(82, 40), (87, 50)]);
            ItemOptionApply.ApplySecondPhase(attrs, inv9b, go9);
            Check(ReadI32(go9, 940) == 60,
                $"+940 = 40 + 40*50/100 = 60 (got {ReadI32(go9, 940)})");
            ItemOptionApply.ApplySecondPhase(attrs, inv9b, go9);
            ItemOptionApply.ApplySecondPhase(attrs, inv9b, go9);
            Check(ReadI32(go9, 940) == 60,
                "the contribution ledger keeps the percentage from compounding on re-run");

            // ---- 19) 门：耐久 0 / +228 清零 / 第 13 槽不扫 ----
            var go10 = new GameObject(0, null);
            ItemSlot[] inv10 = NewInventory();
            ItemSlot worn = OptionSlot(0, [(80, 4)]);
            worn.Durability = 0f;
            inv10[0] = worn;
            ItemOptionApply.ApplySecondPhase(attrs, inv10, go10);
            Check(ReadI32(go10, 840) == 0, "durability 0 skips the slot");

            var go11 = new GameObject(0, null);
            ItemSlot[] inv11 = NewInventory();
            ItemSlot unflagged = OptionSlot(0, [(80, 4)]);
            unflagged.EquipmentOccupiedFlag = 0;
            inv11[0] = unflagged;
            ItemOptionApply.ApplySecondPhase(attrs, inv11, go11);
            Check(ReadI32(go11, 840) == 0, "+228 clear skips the slot");

            var go12 = new GameObject(0, null);
            ItemSlot[] inv12 = NewInventory();
            inv12[12] = OptionSlot(0, [(80, 4)]);
            ItemOptionApply.ApplySecondPhase(attrs, inv12, go12);
            Check(ReadI32(go12, 840) == 0, "inventory index 12 sits outside the native 12-slot loop");

            // ---- 20) 动态槽 1..3 = obj+1360/+1361/+1362（召唤三元组来源槽，有 +228 门） ----
            var go13 = new GameObject(0, null);
            ItemSlot[] inv13 = NewInventory();
            // 组 0 指向 200 号槽，组 1 指向 201 号槽，组 2 空（0xFF 哨兵 ⇒ 槽域门外）。
            inv13[200] = OptionSlot(0, [(80, 4)]);
            inv13[201] = OptionSlot(0, [(80, 5)]);
            inv13[201].EquipmentOccupiedFlag = 0;   // 组 1 的件 +228 清零 ⇒ 该腿不施加
            using (var dynSession = new ClientSession(23201, new System.Net.Sockets.TcpClient()))
            {
                dynSession.Inventory = inv13;
                dynSession.SummonRefs.TryActivate(0, 6288, 200);
                dynSession.SummonRefs.TryActivate(1, 6649, 201);
                var dynGo = new GameObject(200, dynSession);
                ItemOptionApply.ApplySecondPhase(attrs, inv13, dynGo);
                Check(ReadI32(dynGo, 840) == 4,
                    $"group 0 dynamic slot (obj+1360 = 200) is scanned through the +228 gate (got {ReadI32(dynGo, 840)})");
            }

            // 组 1 的件 +228 = 0 ⇒ 不施加；把旗提起来才施加（两支对照，证明该腿确实走 +228 门）。
            inv13[201].EquipmentOccupiedFlag = 1;
            using (var dynSession2 = new ClientSession(23202, new System.Net.Sockets.TcpClient()))
            {
                dynSession2.Inventory = inv13;
                dynSession2.SummonRefs.TryActivate(0, 6288, 200);
                dynSession2.SummonRefs.TryActivate(1, 6649, 201);
                var dynGo2 = new GameObject(200, dynSession2);
                ItemOptionApply.ApplySecondPhase(attrs, inv13, dynGo2);
                Check(ReadI32(dynGo2, 840) == 9,
                    $"group 0 + group 1 dynamic slots both land once +228 is set (got {ReadI32(dynGo2, 840)})");
            }

            // ---- 20b) 动态槽 4 = obj+1365（DarkSpiritPos）：★ 唯一不查 +228 的一条腿 ----
            var go14a = new GameObject(0, null);
            ItemSlot[] inv14a = NewInventory();
            ItemSlot darkSpirit = OptionSlot(0, [(80, 6)]);
            darkSpirit.EquipmentOccupiedFlag = 0;   // 故意清零
            inv14a[InventoryLedger.ExtraEquipmentSlot] = darkSpirit;   // 236 号尾部槽
            GameObjectStorage.TrySetU8(go14a, GameObjectProperties.DarkSpiritPos,
                InventoryLedger.ExtraEquipmentSlot);
            ItemOptionApply.ApplySecondPhase(attrs, inv14a, go14a);
            Check(ReadI32(go14a, 840) == 6,
                "+1365 leg takes no +228 gate (got " + ReadI32(go14a, 840) + ")");

            // ---- 20c) 槽域门 (u8)(v-12) <= 0xE2：11 与 239 都在域外 ⇒ 不扫 ----
            var go14b = new GameObject(0, null);
            ItemSlot[] inv14b = NewInventory();
            inv14b[11] = OptionSlot(0, [(80, 7)]);            // 装备区内但由固定 12 槽那环覆盖，动态腿不再扫
            GameObjectStorage.TrySetU8(go14b, GameObjectProperties.DarkSpiritPos, 11);
            ItemOptionApply.ApplySecondPhase(attrs, inv14b, go14b);
            // 固定环 +228 已置 1 ⇒ 施加一次；动态腿必须在域门外 ⇒ 不重复第二次
            Check(ReadI32(go14b, 840) == 7,
                $"slot 11 through +1365 is outside the [12,238] domain and must not double-apply (got {ReadI32(go14b, 840)})");

            // ---- 20d) +1365 仍要过主码与耐久门（伪码 L47 的两项） ----
            var go14c = new GameObject(0, null);
            ItemSlot[] inv14c = NewInventory();
            ItemSlot wornOut = OptionSlot(0, [(80, 8)]);
            wornOut.Durability = 0f;
            inv14c[120] = wornOut;
            GameObjectStorage.TrySetU8(go14c, GameObjectProperties.DarkSpiritPos, 120);
            ItemOptionApply.ApplySecondPhase(attrs, inv14c, go14c);
            Check(ReadI32(go14c, 840) == 0, "+1365 leg still requires durability != 0");

            // ---- 20e) 0xFF 哨兵 ⇒ 槽域门 (u8)(0xFF-12) = 0xED > 0xE2 ⇒ 不扫 ----
            var go14d = new GameObject(0, null);
            ItemSlot[] inv14d = NewInventory();
            inv14d[238] = OptionSlot(0, [(80, 9)]);
            GameObjectStorage.TrySetU8(go14d, GameObjectProperties.DarkSpiritPos,
                ActiveSummonSlots.EmptySourceSlot);
            ItemOptionApply.ApplySecondPhase(attrs, inv14d, go14d);
            Check(ReadI32(go14d, 840) == 0, "the 0xFF sentinel falls outside the dynamic-slot domain");

            // ---- 20f) 上沿 238 在域内（(u8)(238-12) = 0xE2 ≤ 0xE2） ----
            var go14e = new GameObject(0, null);
            ItemSlot[] inv14e = NewInventory();
            ItemSlot topEdge = OptionSlot(0, [(80, 10)]);
            topEdge.EquipmentOccupiedFlag = 0;
            inv14e[238] = topEdge;
            GameObjectStorage.TrySetU8(go14e, GameObjectProperties.DarkSpiritPos, 238);
            ItemOptionApply.ApplySecondPhase(attrs, inv14e, go14e);
            Check(ReadI32(go14e, 840) == 10,
                $"slot 238 is the inclusive upper edge of the dynamic domain (got {ReadI32(go14e, 840)})");

            // ---- 21) 未映射类型计数（106/107/108/112 原版无 case） ----
            var go14 = new GameObject(0, null);
            ItemSlot[] inv14 = NewInventory();
            inv14[0] = OptionSlot(0, [(106, 1), (107, 1), (108, 1), (112, 1), (82, 3)]);
            ItemOptionApply.Stats mixed = ItemOptionApply.ApplySecondPhase(attrs, inv14, go14);
            Check(mixed.Unmapped == 4 && ReadI32(go14, 940) == 3,
                $"four unmodelled types counted, type 82 still lands on +940 (got {mixed.Unmapped})");

            // ---- 22) 生产接线钉：CharacterRecalc.Recalculate 走两相位（与「同槽无选项」差分） ----
            ItemSlot withOpts = Expand(code: 0, level: 0, option1: 1, option2: 1, option3: 1);
            ItemSlot noOpts = ItemSlot.CreateCleared();
            noOpts.ItemIndex = 0;
            noOpts.EquipmentOccupiedFlag = 1;
            noOpts.Durability = 10f;
            noOpts.Level = withOpts.Level;
            noOpts.Flag200 = 1;
            noOpts.Flag201 = 1;
            noOpts.Flag202 = 1;
            var goProdA = new GameObject(0, null);
            var goProdB = new GameObject(0, null);
            ItemSlot[] prodA = NewInventory();
            ItemSlot[] prodB = NewInventory();
            prodA[0] = withOpts;
            prodB[0] = noOpts;
            var prodAttrs = new CharacterAttributes { Level = 100, MasterLevel = 50 };
            CharacterRecalc.Recalculate(prodAttrs, prodA, go: goProdA);
            CharacterRecalc.Recalculate(prodAttrs, prodB, go: goProdB);
            Check(ReadI32(goProdA, 840) - ReadI32(goProdB, 840) == 4
                && ReadI32(goProdA, 844) - ReadI32(goProdB, 844) == 4
                && ReadI32(goProdA, 848) - ReadI32(goProdB, 848) == 4
                && ReadI32(goProdA, 852) - ReadI32(goProdB, 852) == 4,
                "the production recalc pass applies the expanded type-80 array to +840..852");
            Check(ReadF32(goProdA, 3084) - ReadF32(goProdB, 3084) == 5f,
                "the production recalc pass applies the type-84 leg to +3084");
        }
        finally
        {
            ItemOptionTable.Install(ItemOptionTable.Empty);
            ItemTable.Install(ItemTable.Empty);
            LuckyItemTable.Clear();
        }

        checks += VerifySetItemOptionLevel();
        checks += VerifySetItemStatPass();

        return checks;
    }

    /// <summary>
    /// ★ G-43 pass#1 —— 套装属性施加（原版 <c>sub_140457B80</c>）台架。
    /// 承重件 = 真 <c>Item.xml</c> + 真 <c>SetItemType.xml</c>（= 反汇编里的 <c>n3_11</c>
    /// ≡ <c>qword_1445265D8</c>）+ 真 <c>Formula.txt</c> type 2；期望数由
    /// <see cref="SetItemOptionLevel"/> 的档位式与 <c>跳表实落点</c> 手算，不从本仓代码回读。
    /// </summary>
    private static int VerifySetItemStatPass()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("item-option: " + message); }
        }

        string setItemTypePath = Path.Combine(
            AppContext.BaseDirectory, "Data", "Item", "SetItem - Settings", "SetItemType.xml");
        Check(File.Exists(setItemTypePath),
            $"set-stat: SetItemType.xml 必须随二进制就位（{setItemTypePath}）");

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-setitem-stat"));
        ItemTable items = ItemTable.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml")));
        ItemSetTypeTable linked = ItemSetTypeTable.Load(setItemTypePath, log);
        FormulaTable formulas = FormulaTable.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt"), log, out _);
        Check(linked.Count > 1_000, $"set-stat: 真 SetItemType.xml 登记行应有 1356 条量级（实得 {linked.Count}）");

        // ---------- ① 档位 → 镜像下标（跳表 jpt_140457C8C 实落点，含 col 3 ↔ col 4 互换）----------
        Check(SetItemStatApply.MirrorIndex(1) == 0 && SetItemStatApply.MirrorIndex(2) == 1
                && SetItemStatApply.MirrorIndex(4) == 2 && SetItemStatApply.MirrorIndex(3) == 3
                && SetItemStatApply.MirrorIndex(5) == 4 && SetItemStatApply.MirrorIndex(6) == 5,
            "set-stat: 1→+0x118 · 2→+0x11C · 4→+0x120 · 3→+0x124 · 5→+0x128 · 6→五维全加"
            + "（★ 3 与 4 的偏移互换是原版事实，照抄；与 sub_140458260 的 case2/3 同族）");
        Check(SetItemStatApply.MirrorIndex(0) == -1 && SetItemStatApply.MirrorIndex(7) == -1
                && SetItemStatApply.MirrorIndex(-1) == -1,
            "set-stat: col 0 在跳表里是空支（且被 (col+1)>1 的门提前挡住），col ≥7 走 default 日志支");

        FormulaTable? savedFormula = FormulaTable.Current;
        ItemTable? savedItems = ItemTable.Current;
        ItemSetTypeTable? savedLinked = ItemSetTypeTable.Current;
        FormulaTable.Install(formulas);
        ItemTable.Install(items);
        ItemSetTypeTable.Install(linked);
        try
        {
            // ---------- ② 加值兜底：槽 +227 为 0 才用 5*((+226>>2)&3) ----------
            ItemSlot bare = ItemSlot.CreateCleared();
            bare.Flag226 = 0x05;
            Check(SetItemStatApply.OptionValue(bare) == 5,
                $"set-stat: +227 为 0 ⇒ 兜底 5*((0x05>>2)&3) = 5（实得 {SetItemStatApply.OptionValue(bare)}）");
            bare.SetOptionStatLevel = 17;
            Check(SetItemStatApply.OptionValue(bare) == 17,
                "set-stat: +227 非 0 时**不**看兜底（原版 0x140457C5F 的 test/jnz）");

            // ---------- ③ 真件（先过生产者算 +227，再喂消费者）----------
            //   ★ 真件组合空间实测：SetItemType.xml 登记的 1,356 件里，col 1..5 的那 391 件
            //     **全部**既非 mastery 也非套装族 ⇒ 生产者按原版的族门写 +227 = 0，
            //     消费者只能走「5 * ((+226>>2)&3)」的兜底值；有非零 +227 的真件全是 col 6
            //     （= 五维全加）。两条值路都在这儿钉住，单镜像 + 非零档位那一格用合成登记补。
            (int code, int col, int wantLevel, int wantMirror, int wantValue)[] realCases =
            [
                // 128 Temple Guard Sword [S]：g45（族）· col6 · Level(+300)=340
                //   ⇒ v307=1 → tier 10 → "%d/20" → 17 ⇒ col6 = 五维各 +17
                (128, 6, 17, -1, 17),
                // 2053 Silver Bow：g1 · col2 · Level 56 —— 非 mastery 非族 ⇒ +227 写 0 ⇒ 兜底 5 → 镜像 1
                (2053, 2, 0, 1, 5),
                // 3703 Kenaz Bandana：g3 · col3 · Level 80 —— 同上 ⇒ 兜底 5 → **镜像 3**（★ 互换那一格）
                (3703, 3, 0, 3, 5),
                // 3072 Small Shield：g3 · col4 · Level 3 —— 同上 ⇒ 兜底 5 → 镜像 2
                (3072, 4, 0, 2, 5),
            ];
            foreach ((int code, int col, int wantLevel, int wantMirror, int wantValue) in realCases)
            {
                ItemEntry entry = items.Find((ushort)code)!.Value;
                Check(entry.SetOptionStatType == col,
                    $"set-stat: 真件 {code} 的 +480 应为 {col}（实得 {entry.SetOptionStatType}）");
                Check(linked.IsLinked(code),
                    $"set-stat: 真件 {code} 必须已在 SetItemType.xml 登记，否则本 pass 根本不碰它");

                bool wrote = SetItemOptionLevel.TryCompute(entry, optionLevel: 1, out byte level);
                Check(wrote && level == wantLevel,
                    $"set-stat: 生产者 sub_140457980 腿：{code} ⇒ +227 = {wantLevel}（实得 wrote={wrote} 值={level}）");

                var attrs = new CharacterAttributes();
                ItemSlot[] ring = Ring();
                ring[0].ItemIndex = (ushort)code;
                ring[0].Flag226 = 0x05;             // bits0-1=1 ∧ bits2-3=1 ⇒ 合法编码、v307=1
                ring[0].SetOptionStatLevel = level;

                SetItemStatApply.Apply(attrs, ring, items);

                if (wantMirror < 0)
                {
                    for (int stat = 0; stat < CharacterAttributes.StatCount; stat++)
                    {
                        Check(attrs.Add[stat] == wantValue,
                            $"set-stat: col6 是五维全加 ⇒ Add[{stat}] = {wantValue}（实得 {attrs.Add[stat]}）");
                    }
                }
                else
                {
                    int sum = 0;
                    for (int stat = 0; stat < CharacterAttributes.StatCount; stat++) { sum += attrs.Add[stat]; }
                    Check(attrs.Add[wantMirror] == wantValue && sum == wantValue,
                        $"set-stat: {code} 只应落到镜像下标 {wantMirror} 的 {wantValue}"
                        + $"（实得 Add=[{string.Join(",", attrs.Add)}]）");
                }
            }

            // ---------- ③b 合成登记补上「单镜像 + 非零档位」那一格 ----------
            //   42 Bloodangel Sword：ItemGroup 14（mastery 位图内）· col1 · Level 150
            //   ⇒ tier 0 → "%d/10" → +227 = 15；真 SetItemType.xml 没有 42 ⇒ 用合成登记放门。
            ItemSetTypeTable synth = ItemSetTypeTable.Parse(
                """<SetItemType><ItemOptionList Index="42" OptionIndex0="1" OptionIndex1="0" OptionIndex2="0" /></SetItemType>""");
            Check(synth.IsLinked(42) && !linked.IsLinked(42),
                "set-stat: 合成登记只放开 42，且真件里 42 确实未登记");
            ItemSetTypeTable.Install(synth);
            try
            {
                ItemEntry bloodangel = items.Find(42)!.Value;
                Check(SetItemOptionLevel.TryCompute(bloodangel, optionLevel: 1, out byte baLevel)
                        && baLevel == 15,
                    $"set-stat: 42（mastery ∧ col1 ∧ Level 150）⇒ +227 = 15（实得 {baLevel}）");
                var synthAttrs = new CharacterAttributes();
                ItemSlot[] synthRing = Ring();
                synthRing[0].ItemIndex = 42;
                synthRing[0].Flag226 = 0x05;
                synthRing[0].SetOptionStatLevel = baLevel;
                SetItemStatApply.Apply(synthAttrs, synthRing, items);
                Check(synthAttrs.Add[0] == 15
                        && Enumerable.Range(1, CharacterAttributes.StatCount - 1).All(s => synthAttrs.Add[s] == 0),
                    $"set-stat: 非零档位走单镜像 ⇒ 只有 Add[0] = 15（实得 [{string.Join(",", synthAttrs.Add)}]）");
            }
            finally
            {
                ItemSetTypeTable.Install(linked);
            }

            // ---------- ④ 门：未登记 / +226 位掩码 ----------
            ItemEntry kris = items.Find(0)!.Value;          // Kris：col1 但 g1，且不在 SetItemType.xml 登记
            var gated = new CharacterAttributes();
            ItemSlot[] gateRing = Ring();
            gateRing[0].ItemIndex = 0;
            gateRing[0].Flag226 = 0x05;
            SetItemOptionLevel.TryCompute(kris, optionLevel: 1, out byte krisLevel);
            gateRing[0].SetOptionStatLevel = krisLevel;      // 0 —— Kris 非 mastery 非族 ⇒ 生产者写 0
            SetItemStatApply.Apply(gated, gateRing, items);
            Check(krisLevel == 0 && gated.Add.All(v => v == 0),
                "set-stat: 未登记件（Kris 不在 SetItemType.xml）⇒ 整支不加，哪怕 col=1 且 +226 合法");

            gateRing[0].Flag226 = 0x04;                      // bits2-3=1 但 (0x04 & 0x33) == 0
            gateRing[0].ItemIndex = 128;
            gateRing[0].SetOptionStatLevel = 17;
            var masked = new CharacterAttributes();
            SetItemStatApply.Apply(masked, gateRing, items);
            Check(masked.Add.All(v => v == 0),
                "set-stat: 槽 +226 & 0x33 == 0 ⇒ 原版第一道位门就挡下（0x140457C11）");

            // ---------- ⑤ 生产接线：Recalculate 的 attrs.Add 差值 == 本 pass 的贡献 ----------
            var withTable = new CharacterAttributes();
            var withoutTable = new CharacterAttributes();
            ItemSlot[] equip = Ring();
            equip[0].ItemIndex = 3703;
            equip[0].Flag226 = 0x05;
            equip[0].SetOptionStatLevel = 0;                 // 真件 col3 走兜底 ⇒ 5

            CharacterRecalc.Recalculate(withTable, equip);
            ItemSetTypeTable.Install(ItemSetTypeTable.Empty);   // 登记门全关 ⇒ pass 不动镜像
            CharacterRecalc.Recalculate(withoutTable, equip);
            ItemSetTypeTable.Install(linked);

            Check(withTable.Add[3] - withoutTable.Add[3] == 5
                    && Enumerable.Range(0, CharacterAttributes.StatCount)
                        .All(stat => stat == 3 || withTable.Add[stat] == withoutTable.Add[stat]),
                $"set-stat: 走 CharacterRecalc.Recalculate 也必须只把 +5 落进镜像下标 3"
                + $"（实得 with=[{string.Join(",", withTable.Add)}] without=[{string.Join(",", withoutTable.Add)}]）");

            byte[] frame = CharacterRecalc.BuildRecalcNotifyFrame(withTable);
            byte[] frameOff = CharacterRecalc.BuildRecalcNotifyFrame(withoutTable);
            Check(BitConverter.ToInt16(frame, 6 + 3 * 4) - BitConverter.ToInt16(frameOff, 6 + 3 * 4) == 5,
                "★ set-stat: 52B 重算通知帧的 [6+4i] = Add−Bonus 必须随套装档位变化"
                + "（这条把它从「内部字段」抬成**线上可见**的效果）");
        }
        finally
        {
            FormulaTable.Install(savedFormula);
            ItemTable.Install(savedItems);
            ItemSetTypeTable.Install(savedLinked);
        }

        return checks;
    }

    /// <summary>
    /// ★ G-43 pass#1 —— 槽 <c>+227</c>（套装属性档位）的生产者台架（原版 <c>sub_140457980</c>，
    /// 2026-11-02 由反汇编重取：伪码快照在该函数上是 lossy 的）。
    ///
    /// <para><b>承重</b>：部署件<b>真</b> <c>Item.xml</c>（列值 + 三个簇）与<b>真</b>
    /// <c>Formula.txt</c> 的 <c>//SetAddStatOption</c>（type 2）；每个期望数都由那 14 行公式
    /// <b>手算</b>得出，不从本仓代码回读。藏件即红。</para>
    /// </summary>
    private static int VerifySetItemOptionLevel()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) { throw new InvalidOperationException("item-option: " + message); }
        }

        string itemPath = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml");
        string formulaPath = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt");
        Check(File.Exists(itemPath) && File.Exists(formulaPath),
            $"set-level: 承重件必须随二进制就位（{itemPath} · {formulaPath}）");

        string itemXml = File.ReadAllText(itemPath);
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-setitem-level"));
        ItemTable items = ItemTable.Parse(itemXml);
        FormulaTable formulas = FormulaTable.Load(formulaPath, log, out string? formulaError);
        Check(formulaError is null, $"set-level: Formula.txt 必须装载成功（实得 {formulaError}）");

        // ---------- ① 列本身：装载器三个分支都比 SetOptionStatType 这个串 ----------
        Check(System.Text.RegularExpressions.Regex.Matches(itemXml, @"SetOptionStatType\s*=").Count == 3_053,
            $"set-level: 权威包 Item.xml 的 SetOptionStatType 属性计数 = 3053（实得 "
            + $"{System.Text.RegularExpressions.Regex.Matches(itemXml, @"SetOptionStatType\s*=").Count}）");
        (int code, int stat, int group, int level)[] realRows =
        [
            (42, 1, 14, 150),      // Bloodangel Sword —— mastery 位图内（bit14）
            (3690, 6, 18, 150),    // Soul Knight Helm [S] —— mastery（bit18）
            (128, 6, 45, 340),     // Temple Guard Sword [S] —— 套装族 45
            (3935, 6, 46, 150),    // Temple Guard Alchemist Helm —— 套装族 46
            (3155, 6, 47, 340),    // Temple Guard Shield —— 套装族 47
            (3106, 4, 27, 150),    // Bloodangel Fairy Shield —— mastery（bit27）
            (3956, 4, 53, 60),     // [Speed] Black Dragon Helm —— 既非 mastery 也非族
            (19, 0, 1, 86),        // Divine Sword —— 档位 0
            (0, 1, 1, 6),          // Kris —— 档位 1 但两簇都不属
        ];
        foreach ((int code, int stat, int group, int level) in realRows)
        {
            ItemEntry entry = items.Find((ushort)code)
                ?? throw new InvalidOperationException($"item-option: set-level 缺表项 {code}");
            Check(entry.SetOptionStatType == stat && entry.ItemGroup == group && entry.Level == level,
                $"set-level: 表项 {code} 必须按 +480/+4/+300 三列装载"
                + $"（期望 stat{stat}/g{group}/L{level}，实得 stat{entry.SetOptionStatType}"
                + $"/g{entry.ItemGroup}/L{entry.Level}）");
        }

        // ---------- ② type 2 段（//SetAddStatOption）的 14 行 = 档位表的正文 ----------
        string[] tierFormulas =
        [
            "%d/10", "%d/5", "%d/10", "%d/5", "%d/10", "%d/5",
            "%d/10", "%d/5", "%d/10", "%d/5", "%d/20", "%d/10",
            "(%d*0)+7", "(%d*0)+15",
        ];
        (byte, int) N(byte a7, bool exempt)
        {
            SetItemOptionLevel.Normalize(a7, exempt, out byte flag, out int level);
            return (flag, level);
        }

        FormulaTable? saved = FormulaTable.Current;
        FormulaTable.Install(formulas);
        try
        {
            for (int tier = 0; tier < tierFormulas.Length; tier++)
            {
                Check(FormulaTable.TryGetCurrent(SetItemOptionLevel.FormulaType, tier, out string format)
                        && format == tierFormulas[tier],
                    $"set-level: type2[{tier}] 必须是 \"{tierFormulas[tier]}\"（实得 \"{format}\"）");
            }

            // ---------- ③ 档位映射（跳表实落点：col 1..5 → K=0,2,4,6,8 · col 6 → 12/10 · col 0/≥7 → 无档）----------
            Check(SetItemOptionLevel.BaseTier(1, false) == 0
                    && SetItemOptionLevel.BaseTier(2, false) == 2
                    && SetItemOptionLevel.BaseTier(3, false) == 4
                    && SetItemOptionLevel.BaseTier(4, false) == 6
                    && SetItemOptionLevel.BaseTier(5, false) == 8,
                "set-level: col 1..5 的基址常量 = 2*(col-1)");
            Check(SetItemOptionLevel.BaseTier(6, true) == 12
                    && SetItemOptionLevel.BaseTier(6, false) == 10,
                "set-level: col 6 —— mastery 走 12（常量档），族走 10（除法档）");
            Check(SetItemOptionLevel.BaseTier(0, true) == -1
                    && SetItemOptionLevel.BaseTier(7, true) == -1,
                "set-level: col 0 与 col ≥7 在原版只记日志（跳表实落 0x140457B35）⇒ 无档位");
            Check(SetItemOptionLevel.TierOf(3, optionLevel: 2, mastery: true, family: false) == 5
                    && SetItemOptionLevel.TierOf(3, optionLevel: 1, mastery: true, family: false) == 4,
                "set-level: 非 mastery 支的 +1 变体由 (optionLevel != 1) 决定（0x140457A55 setnz bl）");
            Check(SetItemOptionLevel.TierOf(1, optionLevel: 0, mastery: true, family: false) == -1
                    && SetItemOptionLevel.TierOf(1, optionLevel: 3, mastery: true, family: false) == -1,
                "★ set-level: 入口门 (u8)(opt-1) > 1 ⇒ optionLevel 只认 1/2，其余**整支不写 +227**"
                + "（不是写 0 —— 「没档位」与「档位 0」在原生物面上可分）");

            // ---------- ④ 真件手算金标 ----------
            void Expect(int code, int optionLevel, int want)
            {
                ItemEntry entry = items.Find((ushort)code)!.Value;
                bool wrote = SetItemOptionLevel.TryCompute(entry, optionLevel, out byte got);
                Check(wrote && got == want,
                    $"set-level: 表项 {code}（g{entry.ItemGroup}/stat{entry.SetOptionStatType}/L{entry.Level}）"
                    + $" opt{optionLevel} ⇒ 写 +227 = {want}（实得 wrote={wrote} 值={got}）");
            }

            void ExpectNoWrite(int code, int optionLevel)
            {
                ItemEntry entry = items.Find((ushort)code)!.Value;
                Check(!SetItemOptionLevel.TryCompute(entry, optionLevel, out _),
                    $"set-level: 表项 {code}（stat{entry.SetOptionStatType}）opt{optionLevel} ⇒ 原版不写 +227");
            }

            // 42 = mastery + col1 ⇒ tier 0/1 ⇒ 150/10=15 · 150/5=30
            Expect(42, optionLevel: 1, want: 15);
            Expect(42, optionLevel: 2, want: 30);
            // 3106 = mastery(g27) + col4 ⇒ tier 6/7 ⇒ 150/10=15 · 150/5=30
            Expect(3106, optionLevel: 1, want: 15);
            Expect(3106, optionLevel: 2, want: 30);
            // 3690 = mastery(g18) + col6 ⇒ tier 12/13 = 常量 7 / 15（与下面的除法档同值 ⇒ 交叉印证）
            Expect(3690, optionLevel: 1, want: 7);
            Expect(3690, optionLevel: 2, want: 15);
            // 3935 = 族(g46) + col6 ⇒ tier 10/11 ⇒ 150/20 = 7.5 ⇒ **截断 7**（cvttsd2si 不是四舍五入）
            Expect(3935, optionLevel: 1, want: 7);
            Expect(3935, optionLevel: 2, want: 15);
            // 128 / 3155 = 族(45/47) + col6 + L340 ⇒ 17 / 34
            Expect(128, optionLevel: 1, want: 17);
            Expect(128, optionLevel: 2, want: 34);
            Expect(3155, optionLevel: 1, want: 17);
            // 0 = Kris：g1 既非 mastery 也非族 ⇒ 写 0（原版 0x140457A1E），但只在 opt∈{1,2} 时
            Expect(0, optionLevel: 1, want: 0);
            Expect(3956, optionLevel: 2, want: 0);
            // 19 = col0、g1 非 mastery 非族 ⇒ **仍写 0**：原版的 family 门在 switch 之前
            // （0x140457A17 → 0x140457A1E），col 0 那条「只日志」支在真件里根本走不到
            // ——实测 stat0 的 777 行**全部**既非 mastery 也非族。
            Expect(19, optionLevel: 1, want: 0);
            ExpectNoWrite(42, optionLevel: 0);
            ExpectNoWrite(42, optionLevel: 3);

            // col 0 / col ≥7 的「只日志、不写 +227」支：真件没有这种组合，只能用合成表项钉
            ItemEntry syntheticCol0 = new(0, 14, 0, 0, 0, 150, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                "合成/mastery+col0", SetOptionStatType: 0);
            ItemEntry syntheticCol7 = new(0, 14, 0, 0, 0, 150, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                "合成/mastery+col7", SetOptionStatType: 7);
            Check(!SetItemOptionLevel.TryCompute(syntheticCol0, optionLevel: 1, out _)
                    && !SetItemOptionLevel.TryCompute(syntheticCol7, optionLevel: 2, out _),
                "set-level: mastery 使 family 门失效后，col 0 与 col ≥7 都只记日志 ⇒ 不写 +227"
                + "（default 支印 \"[CalcSetItemAddStat] Unk ItemOption\"，0x140457B21）");

            // ---------- ⑤ v307 与 +226 终值同段产出（R180：+226 是两阶段写）----------
            Check(N(0x09, exempt: false) == (0x09, 2)
                    && N(0x06, exempt: false) == (0x06, 1),
                "set-level: (raw&3)∈{1,2} ∧ bits2-3∈{1,2} ⇒ 掩到低半字节、档位取那两位");
            Check(N(0x14, exempt: false) == (0x14, 1),
                "set-level: (raw&0x30)==0x10 那一支（A 假 ∧ B ∧ C）⇒ +226 保留整字节、档位仍取 bits2-3");
            Check(N(0x13, exempt: false) == (0x00, 0)
                    && N(0x0F, exempt: false) == (0x00, 0)
                    && N(0x0D, exempt: false) == (0x00, 0),
                "★ set-level: 非法编码 ⇒ **+226 写 0**（阶段一没有这一档 ⇒ 这正是 R178 登记的那处不同形）");
            Check(N(0x13, exempt: true) == (0x13, 0)
                    && N(0x09, exempt: true) == (0x09, 0),
                "★ set-level: 豁免支（主码已登记 / 6644..6647 / 6649..6652）⇒ +226 原样、v307 恒 0"
                + " ⇒ 档位不能拿 slot.Flag226 反推");

            // 阶段二会被多次跑到（穿卸/耐久/仓库/每轮重算都调 ApplySlotDerivation）⇒ 必须幂等
            bool idempotent = true;
            for (int b = 0; b < 256; b++)
            {
                foreach (bool ex in new[] { false, true })
                {
                    (byte once, int lv1) = N((byte)b, ex);
                    (byte twice, int lv2) = N(once, ex);
                    if (once != twice || lv1 != lv2) { idempotent = false; break; }
                }
            }
            Check(idempotent, "set-level: Normalize 必须对全部 256 种输入幂等（同一槽会被反复派生）");

            // ---------- ⑥ 端到端：解码 + 派生 = 原版 sub_1403933B0 → sub_14037A450----------
            byte[] rec = new byte[ItemRecordDecoder.RecordSize];
            rec[0] = 42;              // 主码低 8 位（Bloodangel Sword：ItemGroup 14 / +480 = 1 / +300 = 150）
            rec[8] = 0x09;            // 选项字节 ⇒ 阶段一不掩（bits4-5=00 → 首子句真、且已掩成 0x09）
            ItemSlot slot = ItemSlot.CreateCleared();
            Check(ItemRecordDecoder.DecodeInto(slot, rec, items),
                "set-level: 25B 记录必须被认成有物记录");
            ItemDurability.ApplySlotDerivation(slot, items);   // 表显式传入，不动 ItemTable.Current
            Check(slot.SetOptionStatLevel == 30,
                $"set-level: 解码+派生两腿走完 ⇒ +227 = 30（mastery ∧ col1 ∧ opt2 ⇒ tier 1 = \"%d/5\"，150/5）"
                + $"（实得 {slot.SetOptionStatLevel}）");
            Check(slot.Flag226 == 0x09,
                $"set-level: 阶段二对合法编码是恒等（A ∧ C ⇒ 掩低半字节，已是 0x09）（实得 0x{slot.Flag226:X2}）");

            rec[8] = 0x05;            // ⇒ v307 = 1 ⇒ tier 0 ⇒ 150/10 = 15
            ItemSlot slot1 = ItemSlot.CreateCleared();
            _ = ItemRecordDecoder.DecodeInto(slot1, rec, items);
            ItemDurability.ApplySlotDerivation(slot1, items);
            Check(slot1.SetOptionStatLevel == 15,
                $"set-level: 同一件、选项位不同 ⇒ +227 = 15（实得 {slot1.SetOptionStatLevel}）");

            // 非法编码走完整两腿：阶段一留 0x13，阶段二必须清成 0，且 v307 = 0 ⇒ +227 不动
            byte[] badRec = new byte[ItemRecordDecoder.RecordSize];
            badRec[0] = 42;
            badRec[8] = 0x13;
            ItemSlot badSlot = ItemSlot.CreateCleared();
            _ = ItemRecordDecoder.DecodeInto(badSlot, badRec, items);
            Check(badSlot.Flag226 == 0x13,
                "set-level: 阶段一（解码器）对 bits4-5==01 不掩码 ⇒ +226 仍是 0x13");
            badSlot.SetOptionStatLevel = 77;             // 预置一个档位，验证「不写」≠「写 0」
            ItemDurability.ApplySlotDerivation(badSlot, items);
            Check(badSlot.Flag226 == 0 && badSlot.SetOptionStatLevel == 77,
                $"★ set-level: 阶段二把非法编码清 0（实得 0x{badSlot.Flag226:X2}），"
                + "且 v307 = 0 ⇒ 入口门直接 return ⇒ +227 保持原值（清成 0 就是凭空造档位）");

        }
        finally
        {
            FormulaTable.Install(saved);
        }

        return checks;
    }

    /// <summary>造一副全空的 239 槽背包（套装 pass 只读固定环 0..11，其余留空）。</summary>
    private static ItemSlot[] Ring()
    {
        var ring = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < ring.Length; i++)
        {
            ring[i] = ItemSlot.CreateCleared();
        }

        return ring;
    }

    /// <summary>造一个已穿戴、耐久非 0 的装备槽并只跑选项块展开。</summary>
    private static ItemSlot Expand(
        int code, int level, int option1 = 0, int option2 = 0, int option3 = 0, int newOption = 0)
    {
        ItemSlot slot = ItemSlot.CreateCleared();
        slot.ItemIndex = (ushort)code;
        slot.Level = (ushort)level;
        slot.EquipmentOccupiedFlag = 1;
        slot.Durability = 10f;
        slot.Flag200 = (byte)option1;
        slot.Flag201 = (byte)option2;
        slot.Flag202 = (byte)option3;
        slot.Flag203 = (byte)newOption;
        ItemOptionApply.ExpandSlotOptions(slot, ItemTable.Current);
        return slot;
    }

    /// <summary>直接写「类型/值」数组（+46/+78 各 16 槽）的装备槽，跳过展开。</summary>
    private static ItemSlot OptionSlot(int code, params (int Type, int Value)[] options)
    {
        ItemSlot slot = ItemSlot.CreateCleared();
        slot.ItemIndex = (ushort)code;
        slot.EquipmentOccupiedFlag = 1;
        slot.Durability = 10f;
        for (int i = 0; i < options.Length && i < ItemOptionApply.OptionSlots; i++)
        {
            slot.SetUInt16(46 + (2 * i), (ushort)options[i].Type);
            slot.SetUInt16(78 + (2 * i), (ushort)options[i].Value);
        }

        return slot;
    }

    private static ItemSlot[] NewInventory()
    {
        var inventory = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
        return inventory;
    }

    private static int ReadI32(GameObject go, int offset) =>
        GameObjectStorage.TryGetI32(go, offset, out int value) ? value : int.MinValue;

    private static float ReadF32(GameObject go, int offset) =>
        GameObjectStorage.TryGetF32(go, offset, out float value) ? value : float.NaN;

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
            "item-option: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT to the folder " +
            "containing GameServer\\DATA\\GameServerInfo - Path.dat and Data\\");
    }
}
