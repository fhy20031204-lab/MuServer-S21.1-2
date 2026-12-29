namespace MuServer.GameServer;

/// <summary>
/// ★ <b>G-29 的 BossBattle 入场腿</b>（CG 内码 <c>0x8B</c> / 子码 <c>08</c>，
/// 实现体 <c>sub_1401B4240</c>）。帧层与判据的取证在 <see cref="BossBattleProtocol"/>。
///
/// <para><b>走到哪一档</b>：L28-L40 六条前缀门 + <c>−1</c>（状态字命中）与 L42-L77 的
/// <b>券扫描 + <c>−9</c></b>（前 N 行物品链找不到 10349）都已接；L78 之后仍缺承载
/// （<c>dword_144CEFFB0</c> 活动实例旗、<c>sub_140209D60</c> 那棵等级上限 std::map、
/// <c>sub_1404E2140</c> 的 199 项 × 60B 自校验表（判据编号 44/72/93）、50 槽占用表、
/// 成功支的吃券与进场登记）⇒ 这些一律<b>只计数不发帧</b>。</para>
/// <para>★ 两条已接的回复之所以敢发，是因为它们都是「只要命中，native 必发」的支：
/// <c>−1</c> 读的状态字 <c>+1164</c> 本仓<b>有真写者</b>（交易五码）；<c>−9</c> 扫的物品链
/// 与原生<b>逐字同构</b> —— 本仓 <see cref="ItemSlot.Size"/> 就是 312 B/行、
/// <see cref="ItemSlot.ItemIndex"/> 就是行内 <c>+6</c> 的 u16（空槽 0xFFFF），
/// 而 <c>TicketRowCount</c> 的 76/108/140/172/204 与 <c>InventoryGrid.RowLimitForSlot</c>
/// 的槽域边界是同一组数 ⇒ 槽号下标也对得上。**没有一处是猜的**。</para>
///
/// <para><b>外层总开关是部署数据决定的</b>：<c>if (dword_1444D4E14)</c>（Event.dat 槽 15945
/// <c>BossBattleEventSwitch</c>，形状 = 非零即开）沿用 <see cref="EventEnableGate"/> 已登记的
/// <c>BossBattle</c> 规则 ⇒ 这是 Event.dat 的<b>第三条</b>生产消费腿；件里那把键写 0 就整条链静默，
/// 写 1（现网值）才往下走。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    /// <summary>
    /// 入场请求（<c>C1 04 8B 08</c>，实现体不读任何载荷字节 ⇒ 4 字节就是完整请求）。
    /// <para>门序逐条照抄实现体，每条都标了行号；<c>L17-L36</c> 那几条拒绝支是<b>裸 return</b>
    /// （原生不发帧、不打日志），所以本方法那几条也只计数。</para>
    /// </summary>
    private void HandleBossBattleEntry(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4 || packet[3] != BossBattleProtocol.SubEntryRequest)
        {
            BossBattleProtocol.ParseFailures++;
            _log.Warn(
                $"[BossBattle] session {session.Id}: 0x8B 帧长 {packet.Length} 摸不到子码，或子码不是 08" +
                $"（实得 {(packet.Length >= 4 ? $"0x{packet[3]:X2}" : "无")}）⇒ 静默（分发器内层 switch 认不到这一支）");
            return;
        }

        BossBattleProtocol.EntryFramesParsed++;

        // L28  if ( dword_1444D4E14 )                                        —— Event.dat 槽 15945
        EventEnableResult enableGate = EventEnableGate.Evaluate(EventEnableFamily.BossBattle);
        if (enableGate.Verdict != EventEnableVerdict.Enabled)
        {
            BossBattleProtocol.SwitchOffSilences++;
            _log.Info(
                $"[BossBattle] session {session.Id}: {enableGate.Why} ⇒ 原生整个不做事（无回帧、无日志）");
            return;
        }

        // L30  if ( n0x658F <= 0x658F )
        if ((uint)session.Id >= BossBattleProtocol.EntryIndexBound)
        {
            RejectPrefix(session, $"槽号 {session.Id} 越出 [0,0x{BossBattleProtocol.EntryIndexBound:X})");
            return;
        }

        // L33  if ( *(_DWORD*)(v4 + 24) == 3 )   —— 对象表只挂玩家像 ⇒ 取不到像即同形
        GameObject? user = ResolveUserObject(session);
        if (user is null)
        {
            RejectPrefix(session, "玩家像不可解析（obj+24 != 3 同形）");
            return;
        }

        // L35-36  n6 = obj+128; (n6 == 1 || n6 == 6) && *(char*)(obj+30) <= 0 && !obj+3432
        int type = GetGoInt(user, "Type");
        if (type is not (1 or 6))
        {
            RejectPrefix(session, $"obj+128 Type={type} 不是 1 也不是 6");
            return;
        }

        // 原生这一条比的是 <b>signed char</b>（`*(char*)(obj+30) <= 0`）：0x80..0xFF 落负数 ⇒ 放行。
        // 本仓此前按无符号整值比较，于是 128..255 多拒一次 ⇒ 与原生分叉。现按 signed 截断同形。
        int closeCount = GetGoInt(user, "CloseCount");
        if ((sbyte)(closeCount & 0xFF) > 0)
        {
            RejectPrefix(session, $"obj+30 CloseCount={closeCount}（按 signed char = {(sbyte)(closeCount & 0xFF)}）> 0（会话关闭中）");
            return;
        }

        if (GetGoInt(user, "MapServerMoveQuit") != 0)
        {
            RejectPrefix(session, "obj+3432 MapServerMoveQuit 非 0（正在换服）");
            return;
        }

        // L39-40  if ( (unsigned __int8)sub_1404B3950(v6) == 1 ) goto LABEL_9;   —— 不写 HIDWORD ⇒ code = -1
        if (BossBattleProtocol.IsInterfaceBusy(session.InterfaceWord))
        {
            BossBattleProtocol.InterfaceBusyReplies++;
            byte[] frame = BossBattleProtocol.BuildEntryResult(-1);
            _log.Info(
                $"[BossBattle] session {session.Id}: obj+1164 InterfaceWord=0x{session.InterfaceWord:X8}" +
                $"（掩码 0x{(session.InterfaceWord & 0xFFC0).ToString("X")}）命中 sub_1404B3950 ⇒ " +
                $"回 code −1 ⇒ {Convert.ToHexString(frame)}（一手：字面量 C1 08 32 FD FF FF FF FF）");
            _ = SendToClientAsync(session, frame);
            return;
        }

        // L42-L77  券扫描：行数由 obj+2000(ExtInventory) 分档，沿 obj+1176 的物品链找行内 +6(u16) == 10349。
        //         本仓的 ItemSlot 就是 312B/行、ItemIndex 就是 +6 的 u16 ⇒ 逐字同构（不是类比）。
        int ticketRows = BossBattleProtocol.TicketRowCount(GetGoInt(user, "ExtInventory"));
        BossBattleProtocol.TicketScans++;
        if (!BossBattleProtocol.HasEntryTicket(session.Inventory, ticketRows))
        {
            BossBattleProtocol.NoTicketReplies++;
            byte[] noTicket = BossBattleProtocol.BuildEntryResult(-9);
            _log.Info(
                $"[BossBattle] session {session.Id}: 前 {ticketRows} 行物品链里没有入场券 {BossBattleProtocol.EntryTicketItemIndex}" +
                $"（ExtInventory={GetGoInt(user, "ExtInventory")}）⇒ 回 code −9 ⇒ {Convert.ToHexString(noTicket)}");
            _ = SendToClientAsync(session, noTicket);
            return;
        }

        // ★ L78 —— `if ( !dword_144CEFFB0 ) goto LABEL_9;`。LABEL_9 发的是 8B 结果帧，此时
        //   HIDWORD(v23) 还停在 v23 = -47052607 带来的 **-1** ⇒ 没有实例时原版回 code −1。
        //   本仓此前在这里一帧不发（StalledOnModel），对外可观测行为与原版相反 —— 现已按原生同形改掉。
        //   旗的置 1 腿要等该族阶段机逐相取证，见 BossBattleEventInstance 的类型注释。
        if (!BossBattleEventInstance.InstanceLive)
        {
            BossBattleProtocol.NoInstanceReplies++;
            byte[] notLive = BossBattleProtocol.BuildEntryResult(BossBattleProtocol.CodeNoInstance);
            _log.Info(
                $"[BossBattle] session {session.Id}: 券扫描命中（前 {ticketRows} 行），"
                + "但 dword_144CEFFB0 = 0（无活动实例）⇒ 原生回 code −1（8B C1 08 32 FD FF FF FF FF）"
                + $" ⇒ {Convert.ToHexString(notLive)}");
            _ = SendToClientAsync(session, notLive);
            return;
        }

        // L83 起仍缺承载：该支读的是授权门 sub_1404E2140(&unk_14468BC40, 44) 之后的全局
        // （qword_148AAF1C0 / qword_14329D040+8 / +314 == 0xFFFD），本仓不复刻门态（G-33/39 同口径）
        // ⇒ 不裁决、不发帧。旗为 1 的腿一旦接上，这里就必须先补逐相取证，不能顺推。
        BossBattleProtocol.StalledOnModel++;
        _log.Info(
            $"[BossBattle] session {session.Id}: 实例旗已置 1，但 L83 的授权门判据（sub_1404E2140 gate 44 "
            + "+ qword_14329D040 的 +8/+314 哨兵）未取证 ⇒ 不裁决、不发帧（StalledOnModel 记账）。"
            + "其后各档（2/-2/-6/-5/-4/11/0）的次序不可前移，见 BossBattleProtocol 的 code 表");
    }

    private void RejectPrefix(ClientSession session, string why)
    {
        BossBattleProtocol.PrefixRejected++;
        _log.Info(
            $"[BossBattle] session {session.Id}: 被原生前缀门拒 ⇒ {why}" +
            "⇒ 静默（实现体那几条都是裸 return，不发帧）");
    }
}
