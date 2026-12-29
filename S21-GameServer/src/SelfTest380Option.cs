namespace MuServer.GameServer;

/// <summary>
/// 380 物品选项施加台架（<c>sub_1402B7F40</c> → <see cref="Item380OptionApply"/>）。
/// <para>数据源 = 原版一键端 <c>SERVER\Data\Item\380 Items - Setting</c>（只读）。</para>
/// </summary>
internal static class SelfTest380Option
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("380-option: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string settingRoot = Path.Combine(serverRoot, "Data", "Item", "380 Items - Setting");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-380-option"));

        // ---- 1) 真实件：选项表 + 类型表 ----
        Item380OptionTable options = Item380OptionTable.Load(Path.Combine(settingRoot, "380ItemOption.txt"), log);
        Check(options.Count == 8, "380ItemOption real file loads 8 rows");
        Check(options.TryGet(2, out Item380OptionTable.Row dmg) && dmg.Value == 200,
            "380ItemOption 2 = Damage PvP 200");
        Check(options.TryGet(6, out Item380OptionTable.Row sd) && sd.Value == 700,
            "380ItemOption 6 = Max SD 700");
        Check(options.TryGet(7, out Item380OptionTable.Row sdType) && sdType.Value == 1
            && options.TryGet(8, out Item380OptionTable.Row sdRate) && sdRate.Value == 2,
            "380ItemOption 7/8 = SD recovery type 1 / rate 2");

        Item380TypeTable types = Item380TypeTable.Load(Path.Combine(settingRoot, "380ItemType.txt"), log);
        Check(types.TryGet(22, out Item380TypeTable.Row row22)
            && row22.OptionIndex1 == 2 && row22.OptionValue1 == -1
            && row22.OptionIndex2 == 1 && row22.OptionValue2 == -1,
            "380ItemType index 22 = option 2 (*) + option 1 (*)");
        Check(types.TryGet(29 + (7 << 9), out Item380TypeTable.Row rowJewel)
            && rowJewel.OptionIndex1 == 8 && rowJewel.OptionIndex2 == 3,
            "380ItemType section 7 type 29 keeps option 8/3");

        Item380TypeTable.Install(types);
        Item380OptionTable.Install(options);
        try
        {
            ItemSlot[] inventory = NewInventory();
            var attrs = new CharacterAttributes();
            var go = new GameObject(0, null);

            // ---- 2) 真数据：index 22 两枚选项 → DamagePvP 200 / AttackSuccessRatePvP 10 ----
            inventory[0] = Worn(22, flag254: 0x80);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(GameObjectStorage.TryGetI32(go, 3216, out int damagePvp) && damagePvp == 200,
                $"DamagePvP(+3216) = 200 (got {damagePvp})");
            Check(GameObjectStorage.TryGetI32(go, 3224, out int attackRate) && attackRate == 10,
                $"AttackSuccessRatePvP(+3224) = 10 (got {attackRate})");
            Check(GameObjectStorage.TryGetI32(go, 3220, out int defensePvp) && defensePvp == 0,
                "DefensePvP(+3220) untouched = 0");
            Check(attrs.SessInt168 == 0, "no option 5 ⇒ MaxLife accumulator unchanged");

            // ---- 3) 选项值覆写：OptionValue1=55 / 第二枚 option 6（默认 700） ----
            Item380TypeTable.Install(Item380TypeTable.Parse("0 22 2 55 6 *"));
            inventory[0] = Worn(22, flag254: 0x80);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(GameObjectStorage.TryGetI32(go, 3216, out damagePvp) && damagePvp == 55,
                $"explicit OptionValue1=55 wins over table default (got {damagePvp})");
            Check(GameObjectStorage.TryGetI32(go, 376, out int addShield) && addShield == 700,
                $"option 6 falls back to 380ItemOption default 700 (got {addShield})");

            // ---- 4) a3[9] bit3 门：+254 高比特清掉 ⇒ 全部归零 ----
            inventory[0] = Worn(22, flag254: 0x00);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(GameObjectStorage.TryGetI32(go, 3216, out damagePvp) && damagePvp == 0,
                "without +254 high bit DamagePvP resets to 0");
            Check(GameObjectStorage.TryGetI32(go, 376, out addShield) && addShield == 0,
                "without +254 high bit AddShield resets to 0");

            // ---- 5) 未登记 380 主码 ⇒ 不施加 ----
            inventory[0] = Worn(24, flag254: 0x80);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(GameObjectStorage.TryGetI32(go, 3216, out damagePvp) && damagePvp == 0,
                "unregistered 380 item index 24 writes nothing");

            // ---- 6) option 5 → +360 MaxLife；option 7/8 → SD 恢复 ----
            Item380TypeTable.Install(Item380TypeTable.Parse("0 22 5 * 0 *"));
            inventory[0] = Worn(22, flag254: 0x80);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(attrs.SessInt168 == 200, $"option 5 adds 200 to +360 (got {attrs.SessInt168})");

            Item380TypeTable.Install(Item380TypeTable.Parse("0 22 7 * 8 *"));
            inventory[0] = Worn(22, flag254: 0x80);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(GameObjectStorage.TryGetU8(go, 3180, out byte recoveryType) && recoveryType == 1,
                $"option 7 sets SDRecoveryType(+3180) = 1 (got {recoveryType})");
            Check(GameObjectStorage.TryGetF32(go, 3172, out float recoveryRate) && recoveryRate == 2f,
                $"option 8 adds SDRecoveryRate(+3172) = 2 (got {recoveryRate})");

            // ---- 7) option 9：原版 switch 无 case ⇒ 只计不写 ----
            //    真实件只到 8 ⇒ 先补一行 9（否则自索引门在 switch 之前就跳过）。
            Item380OptionTable.Install(Item380OptionTable.Parse(
                "1 \"a\" 10\n2 \"b\" 200\n3 \"c\" 10\n4 \"d\" 200\n5 \"e\" 200\n" +
                "6 \"f\" 700\n7 \"g\" 1\n8 \"h\" 2\n9 \"i\" 1\nend"));
            Item380TypeTable.Install(Item380TypeTable.Parse("0 22 9 * 0 *"));
            inventory[0] = Worn(22, flag254: 0x80);
            var stats = Item380OptionApply.Apply(attrs, inventory, go);
            Check(stats.Unmapped == 1 && stats.Applied == 0, "option 9 hits the switch default (counted, not applied)");
            Check(GameObjectStorage.TryGetI32(go, 3216, out damagePvp) && damagePvp == 0,
                "option 9 leaves DamagePvP at 0");

            // ---- 8) 非装备槽（12 以后）即使置位也不扫 ----
            inventory[0] = ItemSlot.CreateCleared();
            inventory[12] = Worn(22, flag254: 0x80);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(GameObjectStorage.TryGetI32(go, 3216, out damagePvp) && damagePvp == 0,
                "slot 12 is outside the native 12-slot equipment loop");
        }
        finally
        {
            Item380TypeTable.Install(Item380TypeTable.Empty);
            Item380OptionTable.Install(Item380OptionTable.Empty);
        }

        return checks;
    }

    private static ItemSlot[] NewInventory()
    {
        var inventory = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
        return inventory;
    }

    private static ItemSlot Worn(int itemIndex, byte flag254)
    {
        ItemSlot slot = ItemSlot.CreateCleared();
        slot.ItemIndex = (ushort)itemIndex;
        slot.EquipmentOccupiedFlag = 1;
        slot.SetByte(254, flag254);
        return slot;
    }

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
            "380-option: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT to the folder " +
            "containing GameServer\\DATA\\GameServerInfo - Path.dat and Data\\");
    }
}
