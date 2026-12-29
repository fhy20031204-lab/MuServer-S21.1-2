namespace MuServer.GameServer;

/// <summary>
/// Socket 选项值施加台架（<c>sub_14048C760/C260/CAA0</c> → <see cref="SocketItemOptionApply"/>）。
/// <para>数据源 = 原版一键端 <c>SERVER\Data\Item\Socket - Settings</c>（只读）。</para>
/// </summary>
internal static class SelfTestSocketOption
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) { throw new InvalidOperationException("socket-option: " + message); }
        }

        string serverRoot = FindOriginalServerRoot();
        string settingRoot = Path.Combine(serverRoot, "Data", "Item", "Socket - Settings");
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-socket-option"));

        SocketItemTypeTable types = SocketItemTypeTable.Load(
            Path.Combine(settingRoot, "SocketItemType.xml"), log);
        SocketItemOptionTable options = SocketItemOptionTable.Load(
            Path.Combine(settingRoot, "SocketItemOption.xml"), log);
        Check(types.IsLoaded && types.IsRegistered(26), "SocketItemType real file registers item 26");
        Check(options.OptionCount == 30 && options.BonusCount == 40 && options.SpecialCount == 2,
            "SocketItemOption real file 30/40/2");
        Check(options.TryGetOption(1, out SocketItemOptionTable.OptionRow option1)
            && option1.Element == 1 && option1.Values[0] == 7 && option1.Values[1] == 8,
            "option 1 = Fire, Value1=7 / Value2=8");
        Check(options.TryGetOption(11, out SocketItemOptionTable.OptionRow option11)
            && option11.Element == 2 && option11.Values[0] == 30 && option11.Values[10] == 65,
            "option 11 = Water, Value1=30 / Value11=65");

        SocketItemTypeTable.Install(types);
        SocketItemOptionTable.Install(options);
        ItemTable.Install(ItemTable.Empty);
        try
        {
            ItemSlot[] inventory = NewInventory();
            var attrs = new CharacterAttributes();
            var go = new GameObject(0, null);

            // ---- 1) 选项码 1 ⇒ option 1 level 0 ⇒ +924/+928 += 7 ----
            inventory[0] = Socketed(26, 0, 1);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(ReadI32(go, 924) == 7 && ReadI32(go, 928) == 7,
                $"option 1 value 7 lands on +924/+928 (got {ReadI32(go, 924)}/{ReadI32(go, 928)})");

            // ---- 2) 码 51 = 1 + 50*1 ⇒ option 1 level 1 ⇒ 8 ----
            inventory[0] = Socketed(26, 0, 51);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(ReadI32(go, 924) == 8, $"level index = code/50 (got {ReadI32(go, 924)})");

            // ---- 3) 码 11 ⇒ option 11 ⇒ +932/+936 += 30 ----
            inventory[0] = Socketed(26, 0, 11);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(ReadI32(go, 932) == 30 && ReadI32(go, 936) == 30,
                $"option 11 value 30 lands on +932/+936 (got {ReadI32(go, 932)}/{ReadI32(go, 936)})");

            // ---- 4) +226 bit7 ⇒ 4*(0x80) 高位并入码：0x201 ⇒ 511 ⇒ option 11 level 10 = 65 ----
            ItemSlot high = Socketed(26, 0, 1);
            high.SetByte(226, 0x80);
            inventory[0] = high;
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(SocketItemOptionApply.DeriveCode(high, 0) == 0x0201,
                $"DeriveCode folds +226 & 0xC0 into bits 9..10 (got 0x{SocketItemOptionApply.DeriveCode(high, 0):X4})");
            Check(ReadI32(go, 932) == 65, $"0x201 resolves to option 11 level 10 = 65 (got {ReadI32(go, 932)})");

            // ---- 5) +260 bonus 0（SubIndex 0 / Value 11）⇒ 824/828/840..852 += 11 ----
            ItemSlot bonusSlot = Socketed(26, 0, 0xFE);
            bonusSlot.SetByte(260, 0);
            inventory[0] = bonusSlot;
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(ReadI32(go, 824) == 11 && ReadI32(go, 828) == 11
                && ReadI32(go, 840) == 11 && ReadI32(go, 844) == 11
                && ReadI32(go, 848) == 11 && ReadI32(go, 852) == 11,
                "bonus 0 (SubIndex 0) adds 11 to the six attack accumulators");
            Check(ReadI32(go, 932) == 0, "previous option contribution is removed (delta ledger)");

            // ---- 6) special 0：六元素各 ≥1 ⇒ DoubleDamageRate(+3068) += 3 ----
            for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
            inventory[0] = Socketed(26, 0, 0, 10, 16, 21, 29);   // Fire/Water/Ice/Wind/Light
            inventory[1] = Socketed(26, 0, 34);                  // Earth
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(ReadF32(go, 3068) == 3f, $"special 0 needs one seed per element ⇒ 3068 = 3 (got {ReadF32(go, 3068)})");
            Check(ReadF32(go, 3076) == 0f, "special 1 needs 3 Water seeds ⇒ not active");

            // ---- 7) a3=1 相位：34..37 → 五维 Add 镜像 ----
            for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
            inventory[0] = Socketed(26, 0, 0xFE);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            int[] baseAdd = (int[])attrs.Add.Clone();

            inventory[0] = Socketed(26, 0, 34, 35, 36, 37);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(options.TryGetOption(34, out var o34) && options.TryGetOption(37, out var o37)
                && attrs.Add[CharacterAttributes.StatStrength] - baseAdd[CharacterAttributes.StatStrength] == o34.Values[0]
                && attrs.Add[CharacterAttributes.StatEnergy] - baseAdd[CharacterAttributes.StatEnergy] == o37.Values[0],
                "phase a3=1 maps 34..37 onto Add Str/Dex/Vit/Ene");

            // ---- 8) 5 号孔门：ItemGroup∈{2,16} ∧ KindB==2 ⇒ 255 ----
            ItemTable.Install(ItemTable.Parse(
                "<Item><Section Index=\"0\">" +
                "<Item Index=\"26\" ItemGroup=\"2\" KindB=\"2\" />" +
                "<Item Index=\"27\" ItemGroup=\"2\" KindB=\"7\" />" +
                "</Section></Item>"));
            ItemSlot five = Socketed(26, 4, 1);
            Check(SocketItemOptionApply.DeriveCode(five, 4) == 255,
                "KindB==2 & ItemGroup==2 forbids the 5th socket");
            ItemSlot fiveOther = Socketed(27, 4, 1);
            Check(SocketItemOptionApply.DeriveCode(fiveOther, 4) != 255,
                "KindB!=2 keeps the 5th socket");
            ItemTable.Install(ItemTable.Empty);

            // ---- 9) 非登记主码不扫 ----
            for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
            inventory[0] = Socketed(24, 0, 1);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(ReadI32(go, 924) == 0, "unregistered socket item index writes nothing");

            // ---- 10) 第 13 槽不扫 ----
            for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
            inventory[12] = Socketed(26, 0, 1);
            CharacterRecalc.Recalculate(attrs, inventory, go: go);
            Check(ReadI32(go, 924) == 0, "slot 12 is outside the native 12-slot loop");
        }
        finally
        {
            SocketItemTypeTable.Install(SocketItemTypeTable.Empty);
            SocketItemOptionTable.Install(SocketItemOptionTable.Empty);
            ItemTable.Install(ItemTable.Empty);
        }

        return checks;
    }

    private static int ReadI32(GameObject go, int offset) =>
        GameObjectStorage.TryGetI32(go, offset, out int value) ? value : int.MinValue;

    private static float ReadF32(GameObject go, int offset) =>
        GameObjectStorage.TryGetF32(go, offset, out float value) ? value : float.NaN;

    private static ItemSlot[] NewInventory()
    {
        var inventory = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < inventory.Length; i++) { inventory[i] = ItemSlot.CreateCleared(); }
        return inventory;
    }

    private static ItemSlot Socketed(int itemIndex, int firstSocket, params byte[] socketBytes)
    {
        ItemSlot slot = ItemSlot.CreateCleared();
        slot.ItemIndex = (ushort)itemIndex;
        slot.EquipmentOccupiedFlag = 1;
        for (int i = 0; i < socketBytes.Length && firstSocket + i < 5; i++)
        {
            slot.SetByte(255 + firstSocket + i, socketBytes[i]);
        }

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
            "socket-option: original S21 SERVER root not found; set S21_ORIGINAL_SERVER_ROOT to the folder " +
            "containing GameServer\\DATA\\GameServerInfo - Path.dat and Data\\");
    }
}
