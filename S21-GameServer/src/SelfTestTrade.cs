using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// 交易轮台架（2026-10-27）—— 验证本次改动的四个不可见面：
/// ① 0x24 旗表（1=交易窗 / 2=仓库 / 22=缪恩）；② <c>Transaction</c> 可交易列；
/// ③ <c>+562/+792/+1164/+1208/+1212/+2208</c> 的会话⇄属性镜像（A-N3 单源）；
/// ④ 交易窗容器与 <c>+1164</c> 三段状态字。
/// </summary>
internal static class SelfTestTrade
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("trade: " + message); }
        }

        Check(ItemFamilyProtocol.MoveStorageTrade == 1
              && ItemFamilyProtocol.MoveStorageWarehouse == 2
              && ItemFamilyProtocol.MoveStorageMuun == 22,
            "0x24 旗表：1=交易窗 / 2=仓库 / 22=缪恩（sub_1404EAA90 / 1404BA590 / 1403EA8B0）");

        ItemTable table = ItemTable.Parse(
            "<ItemList>" +
            "<Section Index=\"0\"><Item Index=\"0\" Name=\"Normal\" Width=\"1\" Height=\"2\" Transaction=\"1\"/></Section>" +
            "<Section Index=\"0\"><Item Index=\"1\" Name=\"Bound\" Width=\"1\" Height=\"2\" Transaction=\"0\"/></Section>" +
            "</ItemList>");
        Check(table.Find(0) is { IsTradeable: true }, "Item.xml Transaction=1 ⇒ IsTradeable");
        Check(table.Find(1) is { IsTradeable: false }, "Item.xml Transaction=0 ⇒ 不可交易（[Bound] 血统）");

        // ---- 交易窗容器 ----
        var box = new TradeBox();
        ItemSlot record = ItemSlot.CreateCleared();
        record.ItemIndex = 0;
        record.Serial = 0x12345678;
        record.Durability = 1f;
        TradeSession.TradeSlotItem item = TradeSession.TradeSlotItem.FromInventorySlot(12, record, 1);
        Check(box.TryPut(0, item) && box.Get(0) is not null, "TradeBox: 空槽可放入");
        Check(!box.TryPut(0, item), "TradeBox: 已占槽不覆盖（原版 AddItem 失败语义）");
        Check(box.UsedSlotCount == 1 && box.Snapshot()[0]!.Serial == 0x12345678,
            "TradeBox: 快照保留序列号与归属");
        Check(box.Take(0)!.Payload.Length == 312 && box.Get(0) is null,
            "TradeBox: 取走返回 312B 载荷并清槽");
        box.Clear();
        Check(box.UsedSlotCount == 0, "TradeBox: Clear 清空 32 槽");

        // ---- +1164 三段状态字（原版 sub_1404E8D00/9B10 写序）----
        uint requested = GameServerHost.SetTradeInterfaceState(0, 0);
        Check((requested & 3) == 1 && ((requested >> 6) & 0x3FF) == 1 && ((requested >> 2) & 0xF) == 0,
            "+1164: 请求态 = use1/type1/state0");
        uint active = GameServerHost.SetTradeInterfaceState(requested, 1);
        Check((active & 3) == 1 && ((active >> 6) & 0x3FF) == 1 && ((active >> 2) & 0xF) == 1,
            "+1164: 交易态 = use1/type1/state1");
        Check(GameServerHost.IsTradeInterfaceOpen(new ClientSession(1, new TcpClient()) { InterfaceWord = active })
              && GameServerHost.IsTradeInterfaceActive(new ClientSession(2, new TcpClient()) { InterfaceWord = active }),
            "+1164 判定：open/active 谓词同源");

        // ---- 下行标记推断：C3 帧不再走裸 C1 线路（2026-10-27 收口）----
        Check(ClientSession.ResolveWireMarker(new byte[] { 0xC3, 0x0D, 0x91 }, 0xC1) == 0xC3,
            "ResolveWireMarker: C3 帧 + 缺省 C1 ⇒ C3 信封");
        Check(ClientSession.ResolveWireMarker(new byte[] { 0xC1, 0x04, 0x3E }, 0xC1) == 0xC1,
            "ResolveWireMarker: C1 帧保持裸 C1");
        Check(ClientSession.ResolveWireMarker(new byte[] { 0xC3, 0x0D, 0x91 }, 0xC4) == 0xC4,
            "ResolveWireMarker: 显式 marker 优先");

        // ---- A-N3：会话字段 ⇄ GameObject 属性镜像 ----
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs-trade"));
        var listener = new ClientListener(new GameServerConfig(), log, new HeadCensus());
        var tableGo = new GameObjectTable(listener);
        using var tcp = new TcpClient();
        var session = new ClientSession(7, tcp)
        {
            State = SessionState.InGame,
            Type = SessionType.Player,
            Attributes = new CharacterAttributes { Level = 120 },
            Inventory = Enumerable.Range(0, InventoryLedger.SlotCount)
                .Select(_ => ItemSlot.CreateCleared()).ToArray(),
        };
        Check(listener.InjectSessionForTest(session.Id, session), "A-N3: 会话注入对象槽");
        GameObject go = tableGo.GetUser(session.Id)!;
        Check(go.TrySet("DieRegen", (byte)1) && session.DieRegen == 1,
            "A-N3: 属性 DieRegen(+562) 写入落到 session（0x22 第一道门同源）");
        Check(go.TryGet("DieRegen", out object? dieValue)
              && dieValue is string dieStr && dieStr.Length == 1 && dieStr[0] == (char)1,
            "A-N3: 属性 DieRegen 回读同源");
        Check(go.TrySet("TargetTradeNumber", 42) && session.TradePartnerIndex == 42,
            "A-N3: TargetTradeNumber(+792) ⇄ TradePartnerIndex");
        Check(go.TrySet("TradeMoney", 1234) && session.TradeMoneyAmount == 1234,
            "A-N3: TradeMoney(+1208) ⇄ TradeMoneyAmount");
        Check(go.TrySet("TradeOk", true) && session.TradeOk,
            "A-N3: TradeOk(+1212) ⇄ TradeOk");
        Check(go.TrySet("TradeOkTime", 987654u) && session.TradeTime == 987654u,
            "A-N3: TradeOkTime(+2208) ⇄ TradeTime");
        Check(go.TrySet("DieRegen", (byte)0) && session.DieRegen == 0,
            "A-N3: 清死亡位后 CanActInGame 死亡门可重新打开");

        ClientSession resetTarget = session;
        GameServerHost.ResetTradeState(resetTarget);
        Check(resetTarget.InterfaceWord == 0 && resetTarget.TradePartnerIndex == -1
              && resetTarget.TradeMoneyAmount == 0 && !resetTarget.TradeOk && resetTarget.TradeTime == 0,
            "ResetTradeState: 三段状态字 + 五字段清零（sub_1404EB2B0 收尾）");

        // 生产背包执行器：跨箱重复必须在释放网格/写槽/发帧之前拒绝。
        session.Inventory![12].CopyFrom(record.Raw);
        box.Clear();
        Check(box.TryPut(0, item), "G27: 本人交易箱副本");
        int sent = 0;
        lock (session.ActionSync)
        {
            Check(ItemMoveExecutor.MoveInventoryToInventory(session, 12, 14, table,
                      _ => sent++, ownTradeBox: box) == InventoryMoveStatus.Rejected,
                "G27: 生产背包重排拒绝跨箱重复");
        }
        Check(sent == 0 && session.Inventory[12].Serial == record.Serial && session.Inventory[14].IsEmpty,
            "G27: 拒绝不发成功帧、不改变源/目标");

        return checks;
    }
}
