using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// G-22 第一批（2026-10-26）：0x24 背包→背包执行器 <see cref="ItemMoveExecutor"/>
/// （原版 <c>sub_140394300</c> + 堆叠合并 <c>sub_140392170</c>）的台架。
/// 夹具 = 手造 ItemTable XML + 239 槽清空背包；断言覆盖门序全分支与副作用帧。
/// </summary>
internal static class SelfTestItemMove
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value)
            {
                throw new InvalidOperationException("item-move: " + message);
            }
        }

        ItemTable table = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="14">
                <Item Index="13" ItemGroup="14" KindA="0"  KindB="0" Width="1" Height="1" ItemOverlap="20" Name="Bless"/>
                <Item Index="50" ItemGroup="14" KindA="0"  KindB="0" Width="2" Height="2" ItemOverlap="0"  Name="Sword2x2"/>
              </Section>
              <Section Index="0">
                <Item Index="100" ItemGroup="1"  KindA="46" KindB="0" Width="1" Height="1" ItemOverlap="0"  Name="StackTypeA"/>
                <Item Index="101" ItemGroup="22" KindA="0"  KindB="0" Width="1" Height="1" ItemOverlap="0"  Name="Group22"/>
                <Item Index="102" ItemGroup="20" KindA="79" KindB="0" Width="1" Height="1" ItemOverlap="0"  Name="Group20"/>
                <!-- sub_140390730 fixture：Slot/等级/五维/职业列/地图黑名单 -->
                <Item Index="200" ItemGroup="1" KindA="1" KindB="1" Slot="0" Width="1" Height="2" RequireLevel="0" RequireStrength="0" RequireDexterity="0" RequireVitality="0" RequireEnergy="0" RequireLeadership="0" DW="1" Name="TestSword"/>
                <Item Index="201" ItemGroup="3" KindA="17" KindB="1" Slot="3" Width="2" Height="3" DW="1" Name="TestArmor"/>
                <Item Index="202" ItemGroup="1" KindA="1" KindB="1" Slot="0" Width="1" Height="2" DW="2" Name="ClassReq2"/>
                <Item Index="203" ItemGroup="1" KindA="1" KindB="1" Slot="0" Width="1" Height="2" RequireLevel="200" DW="1" Name="LevelReq200"/>
                <Item Index="6658" ItemGroup="1" KindA="1" KindB="1" Slot="0" Width="1" Height="2" DW="1" Name="Map7Sword"/>
                <Item Index="6666" ItemGroup="1" KindA="1" KindB="1" Slot="10" Width="2" Height="2" DW="1" Name="Wing6666"/>
                <Item Index="6694" ItemGroup="1" KindA="1" KindB="1" Slot="10" Width="2" Height="2" DW="1" Name="Wing6694"/>
                <Item Index="300" ItemGroup="14" KindA="0" KindB="0" Width="1" Height="1" ItemOverlap="2" Name="FragmentA"/>
                <Item Index="301" ItemGroup="14" KindA="0" KindB="0" Width="1" Height="1" ItemOverlap="0" Name="FragmentB"/>
              </Section>
              <Section Index="12">
                <Item Index="144" ItemGroup="9" KindA="0" KindB="0" Width="1" Height="1" ItemOverlap="10" Name="Spirit6288"/>
              </Section>
            </ItemList>
            """);
        Check(table.Count == 15, "fixture table loads fifteen entries");

        using var session = new ClientSession(23100, new TcpClient())
        {
            AccountId = "moveacc",
            CharacterName = "Mover",
            Type = SessionType.Player,
            State = SessionState.InGame,
        };
        // sub_140390730 门序夹具：Level+MasterLevel、Base+Add 五维、Class/ChangeUp、Map。
        session.Attributes = new CharacterAttributes
        {
            Level = 100,
            MasterLevel = 0,
            Class = 0,
            ChangeUp = 0,
            MapNumber = 0,
        };
        Array.Fill(session.Attributes.Base, 1000);

        var sent = new List<byte[]>();
        void Send(byte[] frame) => sent.Add(frame);

        ItemSlot[] Reset(int level = 0)
        {
            sent.Clear();
            session.InventoryLevel = level;
            for (int i = 0; i < InventoryLedger.SlotCount; i++)
            {
                session.Inventory![i] = ItemSlot.CreateCleared();
            }

            session.Grid.ResetForTest();
            return session.Inventory!;
        }

        session.Inventory = NewInventory();
        ItemSlot[] NewInventory()
        {
            var slots = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = ItemSlot.CreateCleared();
            }

            return slots;
        }

        void Place(ItemSlot[] inventory, int slot, ushort index, uint serial, ushort level, float durability)
        {
            inventory[slot].ItemIndex = index;
            inventory[slot].Serial = serial;
            inventory[slot].Level = level;
            inventory[slot].Durability = durability;
            table.TryGetSize(index, out int width, out int height);
            if (!ItemMoveExecutor.IsEquipZoneSlot((ushort)slot))
            {
                session.Grid.OccupyForSlot(slot, width, height);
            }
        }

        // ---- 1. 基础移动（1×1，12 → 14）----
        ItemSlot[] inv = Reset();
        Place(inv, 12, 7181, 0x1111, 0, 5);
        InventoryMoveStatus status = ItemMoveExecutor.MoveInventoryToInventory(
            session, 12, 14, table, Send);
        Check(status == InventoryMoveStatus.Moved, "basic 1x1 move succeeds");
        Check(inv[14].ItemIndex == 7181 && inv[14].Serial == 0x1111 && inv[14].Durability == 5,
            "record lands at target intact (312B copy)");
        Check(inv[12].IsEmpty, "source record cleared");
        Check(session.Grid.IsCellFree(0) && !session.Grid.IsCellFree(2),
            "grid occupancy follows (cell0 free, cell2 occupied)");

        // ---- 2. 源 == 目标 / 域外 / 扩展门 ----
        Reset();
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 12, table, Send)
            == InventoryMoveStatus.Rejected, "src==tgt rejected");
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 239, 14, table, Send)
            == InventoryMoveStatus.Rejected, "src=239 out of domain rejected");
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 204, 14, table, Send)
            == InventoryMoveStatus.Rejected, "src=204 (0xCC, outside 236..238) rejected");
        inv = Reset();
        Place(inv, 20, 7181, 1, 0, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 20, 76, table, Send)
            == InventoryMoveStatus.Rejected, "target 76 needs expansion level >= 1");
        inv = Reset(level: 1);
        Place(inv, 20, 7181, 1, 0, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 20, 76, table, Send)
            == InventoryMoveStatus.Moved, "target 76 passes at expansion level 1");
        Check(ItemMoveExecutor.PassesExpansionGate(75, 0) && !ItemMoveExecutor.PassesExpansionGate(76, 0)
            && ItemMoveExecutor.PassesExpansionGate(107, 1) && !ItemMoveExecutor.PassesExpansionGate(108, 1)
            && !ItemMoveExecutor.PassesExpansionGate(140, 2) && !ItemMoveExecutor.PassesExpansionGate(172, 3)
            && ItemMoveExecutor.PassesExpansionGate(236, 0) && ItemMoveExecutor.PassesExpansionGate(0, 0),
            "expansion ladder: 76/108/140/172 boundaries and special-zone exemption");

        // ---- 3. 目标非空 / 网格适配失败（含失败回补） ----
        inv = Reset();
        Place(inv, 12, 7181, 1, 0, 1);
        Place(inv, 14, 100, 2, 0, 1);              // 异码占位（同码同级会先进合并支，见第 4 组）
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected, "occupied target rejected (sub_1403918E0 empty gate)");
        inv = Reset();
        Place(inv, 12, 7218, 1, 0, 1);           // 2×2 at cells 0,1,8,9
        Place(inv, 14, 7181, 2, 0, 1);           // 1×1 at cell 2
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 13, table, Send)
            == InventoryMoveStatus.Rejected, "2x2 to col1 blocked by cell2 rejected");
        Check(inv[12].ItemIndex == 7218 && !session.Grid.IsCellFree(0) && !session.Grid.IsCellFree(1)
            && !session.Grid.IsCellFree(8) && !session.Grid.IsCellFree(9),
            "failed insert re-occupies source grid (registered deviation from original)");

        // ---- 4. 堆叠合并：部分转移并清空源（8B 数量帧 + 5B 消耗帧 + 成功） ----
        inv = Reset();
        Place(inv, 12, 7181, 0x1111, 0, 5);
        Place(inv, 14, 7181, 0x2222, 0, 8);
        status = ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send);
        Check(status == InventoryMoveStatus.MergedSourceEmpty, "partial merge empties source => success");
        Check(inv[14].Durability == 13 && inv[12].IsEmpty, "counts merged 5+8=13, source cleared");
        Check(sent.Count == 2 && sent[0][0] == 0xC1 && sent[0][1] == 0x08 && sent[0][2] == 0x2A
            && sent[0][3] == 14 && sent[0][4] == 13,
            "8B count frame C1 08 2A <tgt> <new count>");
        Check(sent[1][0] == 0xC1 && sent[1][1] == 0x05 && sent[1][2] == 0x28 && sent[1][3] == 12 && sent[1][4] == 1,
            "5B consume frame C1 05 28 <src> 01");

        // ---- 5. 合并恰好装满（满堆变换支未实装 ⇒ 8B + 保留满堆 + 清源） ----
        inv = Reset();
        Place(inv, 12, 7181, 0x1111, 0, 7);
        Place(inv, 14, 7181, 0x2222, 0, 13);
        status = ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send);
        Check(status == InventoryMoveStatus.MergedSourceEmpty && inv[14].Durability == 20,
            "exact-full merge keeps full stack (transform branch unmodelled) and clears source");

        // ---- 6. 合并受 room 钳制、源有余量 ⇒ 拒（8B 已发） ----
        inv = Reset();
        Place(inv, 12, 7181, 0x1111, 0, 5);
        Place(inv, 14, 7181, 0x2222, 0, 16);
        status = ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send);
        Check(status == InventoryMoveStatus.Rejected, "merge leaving source remainder returns -1 (original semantics)");
        Check(inv[14].Durability == 20 && inv[12].Durability == 1 && !inv[12].IsEmpty,
            "room-capped transfer 4: tgt full, src keeps 1");
        Check(sent.Count == 1 && sent[0][3] == 14 && sent[0][4] == 20, "8B count frame sent for full target");

        // ---- 7. 同码不同级 / 6288 特例 +260 门 ----
        inv = Reset();
        Place(inv, 12, 7181, 0x1111, 3, 5);
        Place(inv, 14, 7181, 0x2222, 4, 8);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected, "same index different level: no merge, occupied target => reject");
        inv = Reset();
        Place(inv, 12, 6288, 0x1111, 0, 5);
        Place(inv, 14, 6288, 0x2222, 0, 5);
        inv[12].SetByte(260, 7);
        inv[14].SetByte(260, 9);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 20, table, Send)
            == InventoryMoveStatus.Moved, "6288 pair with different +260: no merge => plain move");
        Check(inv[20].GetByte(260) == 7, "+260 travels with the 312B copy");

        // ---- 8. 防复制 / 堆叠类 +248 / 22 类封印 / 装备区 / 空源 ----
        inv = Reset();
        Place(inv, 12, 7181, 0xAAAA, 0, 1);
        Place(inv, 20, 7181, 0xAAAA, 0, 1);
        byte[] duplicateNotice = GmCommandProtocol.BuildNoticeFrame("duplicate");
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send,
                duplicateNotice: duplicateNotice)
            == InventoryMoveStatus.Rejected, "duplicate serial in inventory rejected (guard)");
        Check(sent.Count == 1 && ReferenceEquals(sent[0], duplicateNotice),
            "duplicate guard emits the 482 notice frame before rejecting");
        inv = Reset();
        Place(inv, 12, 100, 1, 0, 1);
        inv[12].SetByte(248, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected, "KindA=46 item with +248==1 rejected");
        inv = Reset();
        Place(inv, 12, 100, 1, 0, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Moved, "KindA=46 item with +248==0 moves");
        inv = Reset();
        Place(inv, 12, 102, 1, 0, 1);
        inv[12].SetByte(248, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected, "ItemGroup=20 item with +248==1 rejected");
        inv = Reset();
        Place(inv, 12, 101, 1, 0, ItemMoveExecutor.SealedDurability);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected, "group-22 item with durability 254.0f rejected (dword_14083F9D4)");
        inv = Reset();
        Place(inv, 12, 101, 1, 0, 100);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Moved, "group-22 item with normal durability moves");
        inv = Reset();
        Place(inv, 12, 7181, 1, 0, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 5, table, Send)
            == InventoryMoveStatus.Rejected, "equip-zone target 5: Slot 0 vs target 5 mismatch rejected");
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 236, table, Send)
            == InventoryMoveStatus.Rejected, "special-zone target 236: Slot 0 vs target 236 mismatch rejected");
        inv = Reset();
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected, "empty source rejected (insert index gate)");

        // ---- 9. sub_140390730 装备区全门序 + 空装备槽搬入 ----
        inv = Reset();
        Place(inv, 12, 200, 0x3001, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Moved, "equip slot 0: empty target passes full gate");
        Check(inv[0].ItemIndex == 200 && inv[12].IsEmpty, "equip record lands at slot 0; source cleared");
        Check(inv[0].EquipmentOccupiedFlag == 1 && inv[12].EquipmentOccupiedFlag == 0,
            "equipment occupied flags rebuilt after equip");
        Check(session.Grid.IsCellFree(0), "source grid cell released on equip move");
        byte[] equipped = inv[0].Raw.ToArray();
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 0, 12, table, Send)
            == InventoryMoveStatus.Moved, "equipped weapon returns to inventory");
        Check(inv[0].IsEmpty && inv[12].Serial == 0x3001 && inv[12].EquipmentOccupiedFlag == 0,
            "unequip preserves serial and clears equipment occupancy");
        Check(!session.Grid.IsCellFree(0), "unequip occupies the destination grid");
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Moved, "returned weapon can be equipped again");
        Place(inv, 12, 7181, 0x4000, 0, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 0, 12, table, Send)
            == InventoryMoveStatus.Rejected && inv[0].Raw.SequenceEqual(equipped),
            "occupied destination leaves equipped record byte-for-byte unchanged");

        inv = Reset();
        Place(inv, 12, 201, 0x3002, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Rejected, "armor Slot 3 cannot enter slot 0");
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 3, table, Send)
            == InventoryMoveStatus.Moved, "armor Slot 3 enters slot 3");

        inv = Reset();
        Place(inv, 12, 202, 0x3003, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Rejected, "class column 2 with ChangeUp 0 rejected");
        session.Attributes!.ChangeUp = 1;
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Moved, "class column 2 with ChangeUp 1 passes");
        session.Attributes.ChangeUp = 0;

        inv = Reset();
        Place(inv, 12, 203, 0x3004, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Rejected, "RequireLevel 200 with Level 100 rejected");
        session.Attributes.Level = 200;
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Moved, "RequireLevel 200 with Level 200 passes");
        session.Attributes.Level = 100;

        inv = Reset();
        Place(inv, 12, 6658, 0x3005, 0, 10);
        session.Attributes.MapNumber = 7;
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Rejected, "map 7 blacklist item 6658 rejected");
        session.Attributes.MapNumber = 0;
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Moved, "map 0 item 6658 passes");

        inv = Reset();
        Place(inv, 11, 6666, 0x3006, 0, 10);
        Place(inv, 12, 6666, 0x3007, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 10, table, Send)
            == InventoryMoveStatus.Moved, "wing 6666: pseudo skips other-hand duplicate check");
        inv = Reset();
        Place(inv, 11, 6694, 0x3008, 0, 10);
        Place(inv, 12, 6694, 0x3009, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 10, table, Send)
            == InventoryMoveStatus.Rejected, "wing 6694: other hand same code rejected");
        inv = Reset();
        Place(inv, 12, 6694, 0x300A, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 10, table, Send)
            == InventoryMoveStatus.Moved, "wing 6694: empty other hand passes");

        // ★ G-56⑦（2026-11-04 一手伪码 sub_140394300 / sub_140390730）：原版没有
        //   「源/目标同为装备区 ⇒ 整体拒绝」这一门，装备目标槽全由门 7 逐项判。
        //   修复前本仓自造的同域拒绝会把双翼合法重定位也挡掉。
        inv = Reset();
        Place(inv, 10, 6666, 0x300B, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 10, 11, table, Send)
            == InventoryMoveStatus.Moved,
            "g56: wing slot 10 → empty wing slot 11 passes full gate (no equip-pair blanket reject)");
        Check(inv[10].IsEmpty && inv[11].ItemIndex == 6666,
            "g56: equip→equip relocation moves the record and clears the source");
        inv = Reset();
        Place(inv, 10, 200, 0x300C, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 10, 11, table, Send)
            == InventoryMoveStatus.Rejected,
            "g56: gate 7 still rejects a Slot 0 sword into wing slot 11");

        session.Attributes = null;
        inv = Reset();
        Place(inv, 12, 200, 0x3009, 0, 10);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 0, table, Send)
            == InventoryMoveStatus.Rejected, "equip target without loaded attributes rejected");
        session.Attributes = new CharacterAttributes { Level = 100, Class = 0, ChangeUp = 0, MapNumber = 0 };
        Array.Fill(session.Attributes.Base, 1000);

        // ---- 10. 未装载表项 ----
        inv = Reset();
        Place(inv, 12, 9999, 1, 0, 1);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected, "item missing from table cannot grid-fit => reject");

        // ---- 11. 时效件续期支（sub_1403995A0:176..183 → sub_140274BC0）----
        // 夹具：code 101 = ItemGroup 22 ⇒ 九条件门放行；两枚都是 +230 时效件且在续期位图里。
        long clockNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        PeriodExtendableItemTable.Install(PeriodExtendableItemTable.Parse("0 101 //续期清单\nend\n"));
        Check(PeriodExtendableItemTable.Current.IsExtendableByCode(101)
            && !PeriodExtendableItemTable.Current.IsExtendableByCode(102),
            "续期位图按 512*Section|Index 建键（原码 byte_14711BE00）");

        int mergeBefore = PeriodExtendFlow.MergeApplied;
        inv = Reset();
        Place(inv, 12, 101, 0x5001, 0, 0f);
        inv[12].Flag230 = 1;
        inv[12].SetDword(232, (uint)(clockNow + 1000));
        Place(inv, 14, 101, 0x5002, 0, 0f);
        inv[14].Flag230 = 1;
        inv[14].SetDword(232, (uint)(clockNow + 2000));
        status = ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send);
        Check(inv[12].IsEmpty && inv[14].GetDword(232) == (uint)(clockNow + 3000)
            && PeriodExtendFlow.MergeApplied == mergeBefore + 1,
            "续期合并：源剩余 1000 s 并入目标 ⇒ 目标到期 +1000、源槽清空");
        Check(sent.Count == 2 && sent[0][0] == 0xC1 && sent[0][1] == 0x05 && sent[0][2] == 0x28
            && sent[0][3] == 12 && sent[0][4] == 1,
            "5B 消耗帧 C1 05 28 <源槽> 01（与 0x26 清空同帧）");
        Check(sent[1][0] == 0xC1 && sent[1][1] == 0x0C && sent[1][2] == 0xD2 && sent[1][3] == 0x12
            && BitConverter.ToUInt16(sent[1], 4) == 101 && sent[1][6] == 14
            && BitConverter.ToUInt32(sent[1], 8) == (uint)(clockNow + 3000),
            "12B 时效通知 C1 0C D2 12 <主码><目标槽><新到期>");

        // 终局语义：源是时效件而目标不是 ⇒ 原码直接 return（既不移也不合）。
        inv = Reset();
        Place(inv, 12, 101, 0x5003, 0, 0f);
        inv[12].Flag230 = 1;
        inv[12].SetDword(232, (uint)(clockNow + 1000));
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send)
            == InventoryMoveStatus.Rejected
            && inv[12].ItemIndex == 101 && inv[14].IsEmpty && sent.Count == 0,
            "目标非时效件（空槽）⇒ 时效支终局：不移动、不发帧（原码 return）");
        Place(inv, 20, 100, 0x5004, 0, 1f);
        Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 20, table, Send)
            == InventoryMoveStatus.Rejected && inv[20].ItemIndex == 100,
            "目标为异码占用槽 ⇒ 同样终局（不交换）");

        // 显式时钟重载入：位图外 / 254 封印 / 50 天上限。
        inv = Reset();
        Place(inv, 12, 102, 0x5005, 0, 0f);
        inv[12].Flag230 = 1;
        inv[12].SetDword(232, (uint)(clockNow + 1000));
        Place(inv, 14, 102, 0x5006, 0, 0f);
        inv[14].Flag230 = 1;
        inv[14].SetDword(232, (uint)(clockNow + 2000));
        Check(!PeriodExtendFlow.TryExtend(session, inv, 12, 14, table, Send, clockNow)
            && inv[12].ItemIndex == 102,
            "九条件门放行（Group20∧KindA79）但主码不在续期位图 ⇒ 不合");

        inv = Reset();
        Place(inv, 12, 101, 0x5007, 0, ItemPeriodGate.SealedDurability);
        inv[12].Flag230 = 1;
        inv[12].SetDword(232, (uint)(clockNow + 1000));
        Place(inv, 14, 101, 0x5008, 0, 0f);
        inv[14].Flag230 = 1;
        inv[14].SetDword(232, (uint)(clockNow + 2000));
        Check(!PeriodExtendFlow.TryExtend(session, inv, 12, 14, table, Send, clockNow)
            && inv[12].Durability == ItemPeriodGate.SealedDurability,
            "耐久恰为 254.0f（dword_14083F9D4 直读）⇒ 永远不可续期（真值表四支之一）");

        inv = Reset();
        Place(inv, 12, 101, 0x5009, 0, 0f);
        inv[12].Flag230 = 1;
        inv[12].SetDword(232, (uint)(clockNow + 3_000_000));
        Place(inv, 14, 101, 0x500A, 0, 0f);
        inv[14].Flag230 = 1;
        inv[14].SetDword(232, (uint)(clockNow + 2_000_000));
        Check(!PeriodExtendFlow.TryExtend(session, inv, 12, 14, table, Send, clockNow)
            && inv[14].GetDword(232) == (uint)(clockNow + 2_000_000),
            "合计剩余 5,000,000 s ≥ 4,320,000 s（50 天）⇒ 原码 < 才合 ⇒ 拒");

        // 九条件门真值表（sub_140377800）。
        Check(ItemPeriodGate.Extends(table, 101) && ItemPeriodGate.Extends(table, 102)
            && !ItemPeriodGate.Extends(table, 100),
            "门真值：Group22 放行 / Group20∧KindA79 放行 / Group1∧KindA46 拒");
        Check(ItemPeriodGate.Extends(table, 6784) && ItemPeriodGate.Extends(table, 6835)
            && ItemPeriodGate.Extends(table, 6658) && ItemPeriodGate.Extends(table, 6693),
            "门豁免码表：6784..6790 ∪ 6833..6835 与 6658..6661/6693（表里没有这些码也放行）");
        PeriodExtendableItemTable.Install(null);

        // ---- 满堆换码（ItemStack 300→301；原版 sub_140392170 末支 + 235 直投）----
        ItemStackTable.Install(ItemStackTable.Parse(
            """
            <ItemStack>
              <Item Index="300" Level="-1" CreateItemIndex="301" MultiSplit="-1" Name="FragmentA"/>
            </ItemStack>
            """));
        try
        {
            inv = Reset();
            Place(inv, 12, 300, 0x6001, 0, 1f);
            Place(inv, 14, 300, 0x6002, 0, 1f);
            inv[12].SetByte(260, 0x12);
            var creates = new List<ItemSerialProtocol.Drop>();
            status = ItemMoveExecutor.MoveInventoryToInventory(
                session, 12, 14, table, Send,
                requestCreate: drop => { creates.Add(drop); return true; });
            Check(status == InventoryMoveStatus.MergedSourceEmpty,
                "满堆换码：目标清空、源清空 ⇒ MergedSourceEmpty");
            Check(inv[14].IsEmpty && inv[12].IsEmpty,
                "满堆换码：目标槽与源槽都被清空（sub_140391CB0 + 源余量 < 1f）");
            Check(sent.Any(f => f.Length == 5 && f[0] == 0xC1 && f[1] == 5
                && f[2] == 0x28 && f[3] == 14 && f[4] == 1)
                && sent.Any(f => f.Length == 5 && f[0] == 0xC1 && f[1] == 5
                    && f[2] == 0x28 && f[3] == 12 && f[4] == 1),
                "满堆换码：目标与源各回 5B C1 05 28 <槽> 01");
            Check(creates.Count == 1 && creates[0].ItemIndex == 301
                && creates[0].Map == ItemSerialProtocol.InventoryDestination
                && creates[0].Level == 0 && creates[0].SpecialOption == 0x12
                && creates[0].Durability == ItemDurability.ComputeCap(table, 301, 0, 0, 0, default, null),
                "满堆换码：235 直投请求的换码主码/等级/特化字节/耐久按原生参数");
            Check(!sent.Any(f => f.Length == 8 && f[2] == 0x2A),
                "满堆换码命中后不再发 8B 满堆数量帧");
        }
        finally
        {
            ItemStackTable.Install(null);
        }

        // 无换码行 ⇒ 保持满堆 + 8B 数量帧（原版同形）。
        inv = Reset();
        Place(inv, 12, 300, 0x6003, 0, 1f);
        Place(inv, 14, 300, 0x6004, 0, 1f);
        status = ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table, Send,
            requestCreate: _ => true);
        Check(status == InventoryMoveStatus.MergedSourceEmpty
            && inv[14].Durability == 2f,
            "无换码行：保留满堆（目标耐久 = 容量）");
        Check(sent.Any(f => f.Length == 8 && f[0] == 0xC1 && f[1] == 8 && f[2] == 0x2A
            && f[3] == 14 && f[4] == 2),
            "无换码行：回 8B C1 08 2A <目标槽> <数量>");

        // ---- 235 直投的 18B 选项帧（sub_14024CC00）----
        ItemSlot optionRecord = ItemSlot.CreateCleared();
        optionRecord.SetUInt16(276, (2 << 5) | 3);
        optionRecord.SetUInt16(278, 0);                 // 空选项 ⇒ code 0xFF / level 0
        optionRecord.SetUInt16(280, (1 << 5) | 7);
        Check(ItemFamilyProtocol.HasDirectInsertOptions(optionRecord),
            "18B 选项帧门：任一选项低 4 位非 0 ⇒ 发");
        byte[] optionFrame = ItemFamilyProtocol.BuildDirectInsertOptionFrame(7, optionRecord);
        Check(optionFrame.Length == 18
            && optionFrame[0] == 0xC2 && optionFrame[1] == 0x00
            && optionFrame[2] == 0x12 && optionFrame[3] == 0x10
            && optionFrame[4] == 0x21 && optionFrame[5] == 0 && optionFrame[6] == 1
            && optionFrame[8] == 7
            && optionFrame[9] == 3 && BitConverter.ToUInt16(optionFrame, 10) == 2
            && optionFrame[12] == 0xFF && BitConverter.ToUInt16(optionFrame, 13) == 0
            && optionFrame[15] == 7 && BitConverter.ToUInt16(optionFrame, 16) == 1,
            "18B 帧逐字节：C2 00 12 10 21 00 01 00 <槽> <code><level>×3");
        Check(!ItemFamilyProtocol.HasDirectInsertOptions(ItemSlot.CreateCleared()),
            "18B 选项帧门：三选项全空（低 4 位 0 / 0xFFFF）⇒ 不发");

        // 235 直投的 312B 记录：+260 来自请求特化字节。
        ItemSlot directItem = ItemSerialProtocol.BuildItem(
            new ItemSerialProtocol.Drop(301, 0, 0, 0, 0, 0,
                ItemSerialProtocol.InventoryDestination, 0, 0, session.Id, 6,
                Durability: 1, SpecialOption: 0x12),
            0x7001, 1, table);
        Check(directItem.ItemIndex == 301 && directItem.Serial == 0x7001
            && directItem.GetByte(260) == 0x12,
            "235 直投记录：主码/序列号/+260 特化字节按原生");

        // ItemCoint 造物请求（sub_140313F60:53-75）：235 / owner=-1 / a17=255 / a19=数量。
        byte[] cointRequest = ItemSerialProtocol.BuildRequest(session,
            new ItemSerialProtocol.Drop(301, 0, 0, 0, 0, 0,
                ItemSerialProtocol.InventoryDestination, 0, 0, -1, 0,
                SpecialOption: 0xFF, Amount: 7),
            table);
        Check(cointRequest.Length == 80
            && BitConverter.ToUInt16(cointRequest, 34) == ItemSerialProtocol.InventoryDestination
            && BitConverter.ToUInt16(cointRequest, 36) == 301
            && BitConverter.ToUInt16(cointRequest, 44) == 0xFFFF
            && cointRequest[54] == 0xFF
            && BitConverter.ToInt32(cointRequest, 60) == 7,
            "ItemCoint 造物请求：235/owner=-1/+54=255/[60..63]=数量");
        return checks;
    }
}
