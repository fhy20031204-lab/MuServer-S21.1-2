using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>交易窗整链（2026-10-27 轮）</b> —— 0x36/0x37/0x3A/0x3C/0x3D 五码 + 0x24 的
/// 背包↔交易窗两支，按原版 <c>sub_1404E8D00 / 4E9B10 / 4E77A0 / 4E7C40 / 4E72C0</c>
/// 与 <c>sub_140395260 / 140394870 / 1403954E0</c> 落地。
///
/// <para><b>为什么这一轮做交易</b>：文档 §五-4「0x24 跨容器」的第一段不是装备 ——
/// 一手 <c>sub_1404EAA90</c>（成交后清窗）与 <c>sub_1403910E0</c>（从 <c>+1192</c> 把物品搬进对方背包）
/// 证明 <b>旗 1 是交易窗</b>；装备位只是背包槽 0..11。交易窗容器不通，0x24 的跨容器段就是死路。</para>
///
/// <para><b>已实装</b>：请求/应答/金额/确认/取消五码；<c>+1164</c> 三段状态字（type=1）；
/// <c>+792</c> 伙伴、<c>+1208</c> 金额、<c>+1212</c> 确认位、<c>+2208</c> 时间戳；
/// 0x24 背包→交易窗 / 交易窗→背包 / 交易窗内换位；AntiDup 确认门；取消/掉线回滚；
/// 6 秒金额变更冷却（<c>GetTickCount() - +2208 &gt;= 0x1770</c>）。</para>
///
/// <para><b>与原版的已知差异（诚实登记，不伪造）</b>：</para>
/// <list type="bullet">
/// <item>原版成交用 <c>+1184</c> 239B 背包快照 + <c>sub_140391010</c> 选目标槽；本仓改为
/// 「网格 + 账本双判的空槽首次适配」，<b>不做</b>跨堆叠合并、不做满堆再生成
/// （后者依赖 G-02 物品生成链）；</item>
/// <item>原版成交时会话级 DB 事务（<c>+5696</c> 锁 + <c>sub_14001E620/680</c>）未建模 ——
/// 本仓在进程内完成物品/金币交换，由本分部AbortTradeLocked/返还路径回滚；TradeRollback是零生产调用的旧helper；</item>
/// <item>原版 AntiDup 命中走 <c>sub_1404B4AD0</c>（<b>强制断线</b>）；本仓降级为「回滚 + 拒绝成交 +
/// 红字日志」，不主动断线（避免误杀）；</item>
/// <item>原版成交/取消后的完整背包刷新帧（<c>sub_14039CB70 / 14035C240 / 1403FCF90</c>）未接，
/// 只发交易窗关闭帧 <c>C1 04 BD</c> 与（装备位变化时的）52B <c>C1 34 55 57</c> 重算帧；</item>
/// <item>0x36/0x37已接MapManager.TradeEnable、静态活动禁区及PShopOpen读门。
/// 仍缺+5360/+5696事务、+5192请求对象/PIN及BotType(+3884)、JoinBatteCore(+3892)余支；
/// PShopOpen(+1396)在线档案回程已写入；重登恢复尚缺，不算完整生命周期。公会回帧使用已有权威绑定。</item>
/// </list>
/// </summary>
internal sealed partial class GameServerHost
{
    private readonly TradeSessionRegistry _tradeSessions = new();
    private readonly object _tradeLifecycleSync = new();

    /// <summary>
    /// 0x3C 的金额变更冷却 —— 原版 <c>GetTickCount() - TradeOkTime &gt;= 0x1770</c>（6000 ms）。
    /// internal 供台架缩短；生产恒 6000。
    /// </summary>
    internal int TradeConfirmGateMs { get; set; } = 0x1770;

    /// <summary>当前登记的交易会话数（台架/状态报告用）。</summary>
    internal int TradeSessionCount => _tradeSessions.Count;

    private uint TradeGuildNumber(ClientSession session)
        => Guilds.TryGetBinding((ushort)session.Id, out GuildPlayerBinding binding) && binding.GuildNumber > 0
            ? (uint)binding.GuildNumber : 0;

    private bool HasTradeMapPermission(ClientSession a, ClientSession b)
        => a.Attributes is { } aa && b.Attributes is { } bb
            && MonsterRewardMapRates.Current.IsTradeEnabled(aa.MapNumber)
            && MonsterRewardMapRates.Current.IsTradeEnabled(bb.MapNumber);

    private bool IsPersonalShopOpenForTrade(ClientSession session)
        => _objectTable?.GetUser(session.Id) is { } entity && GetGoInt(entity, "PShopOpen") != 0;

    private void NotifyTradeMapDisabled(ClientSession session)
    {
        if (_chatRuntime.Messages.TryGetValue(672, out string? text) && text.Length != 0)
        { _ = SendToClientAsync(session, GmCommandProtocol.BuildNoticeFrame(text)); }
        else { _log.Warn("[Trade] missing language message 672"); }
    }

    /// <summary>交易/队伍封包共用的会话存活门（原版 <c>sub_1404A8D10</c> 的托管对应物）。</summary>
    private static bool IsCurrentTradeSession(ClientSession session) =>
        session.CanActInGame() && !session.IsClosing;

    private ClientSession? SessionOf(int sessionId) =>
        _clientListener is not null && _clientListener.TryGetSession(sessionId, out ClientSession? session)
            ? session
            : null;

    internal static bool IsTradeInterfaceOpen(ClientSession session) =>
        (session.InterfaceWord & 3) != 0 && ((session.InterfaceWord >> 6) & 0x3FF) == 1;

    internal static bool IsTradeInterfaceActive(ClientSession session) =>
        IsTradeInterfaceOpen(session) && ((session.InterfaceWord >> 2) & 0xF) != 0;

    /// <summary>
    /// 原版三段写入：use=1 → type=1 → state（0=请求待答 / 1=交易中）。
    /// 现式照抄 <c>sub_1404E8D00</c> / <c>sub_1404E9B10</c> 的写序。
    /// </summary>
    internal static uint SetTradeInterfaceState(uint word, int state)
    {
        word = (word & 0xFFFFFFFCu) | 1u;
        word = (word & 0xFFFF003Fu) | 0x40u;
        word &= 0xFFFFFFC3u;
        if (state != 0)
        {
            word |= (uint)(state & 0xF) << 2;
        }

        return word;
    }

    /// <summary>原版收尾三段 <c>&amp;= 0xFFFFFFFC / 0xFFFF003F / 0xFFFFFFC3</c> + 五个字段清零。</summary>
    internal static void ResetTradeState(ClientSession session)
    {
        session.InterfaceWord &= 0xFFFFFFFC;
        session.InterfaceWord &= 0xFFFF003F;
        session.InterfaceWord &= 0xFFFFFFC3;
        session.TradePartnerIndex = -1;
        session.TradeOk = false;
        session.TradeTime = 0;
        session.TradeMoneyAmount = 0;
    }

    private static byte[] FixedName(string value)
    {
        var name = new byte[TradePartyProtocol.TradeItemPayloadLength];
        GameProtocol.WriteFixedString(name, value);
        return name;
    }

    private static TradeAntiDup.PartyIdentity IdentityOf(ClientSession session) =>
        new(session.AccountId ?? string.Empty, session.CharacterName ?? string.Empty, session.HardwareId ?? string.Empty);

    private static TradeBox BoxOf(TradeSession trade, int sessionId) =>
        sessionId == trade.InitiatorSessionIndex ? trade.InitiatorBox : trade.PartnerBox;

    private static uint MoneyOf(TradeSession trade, int sessionId) =>
        sessionId == trade.InitiatorSessionIndex ? trade.InitiatorMoney : trade.PartnerMoney;

    private static void SetMoneyOf(TradeSession trade, int sessionId, uint amount)
    {
        if (sessionId == trade.InitiatorSessionIndex)
        {
            trade.InitiatorMoney = amount;
        }
        else
        {
            trade.PartnerMoney = amount;
        }
    }

    private static bool ConfirmedOf(TradeSession trade, int sessionId) =>
        sessionId == trade.InitiatorSessionIndex ? trade.InitiatorConfirmed : trade.PartnerConfirmed;

    private static void SetConfirmedOf(TradeSession trade, int sessionId, bool value)
    {
        if (sessionId == trade.InitiatorSessionIndex)
        {
            trade.InitiatorConfirmed = value;
        }
        else
        {
            trade.PartnerConfirmed = value;
        }
    }

    private static uint NowMs() => unchecked((uint)Environment.TickCount64);

    private ClientSession OtherSession(TradeSession trade, ClientSession session)
    {
        int otherId = session.Id == trade.InitiatorSessionIndex
            ? trade.PartnerSessionIndex
            : trade.InitiatorSessionIndex;
        return SessionOf(otherId) ?? session;
    }

    /// <summary>按会话 ID 升序锁双方 <see cref="ClientSession.ActionSync"/>，避免与 0x24 尾段成环。</summary>
    private static void WithSessionLocks(ClientSession a, ClientSession b, Action body)
    {
        ClientSession first = a.Id <= b.Id ? a : b;
        ClientSession second = ReferenceEquals(first, a) ? b : a;
        lock (first.ActionSync)
        {
            if (ReferenceEquals(first, second))
            {
                body();
                return;
            }

            lock (second.ActionSync)
            {
                body();
            }
        }
    }

    // ================================================================
    //  0x36 / 0x37 / 0x3A / 0x3C / 0x3D
    // ================================================================

    /// <summary>CG 0x36 —— 交易请求（<c>sub_1404E8D00</c>）。目标索引在 [3..4] 大端。</summary>
    private void HandleTradeRequest(ClientSession session, ReadOnlySpan<byte> packet)
    {
        // ★ 2026-11-03（ini `TradeSwitch` → 槽 `0x1444D44C0`）：原生**函数第一句**就是这道门 ——
        //   `0x1404E8D16 cmp dword [0x1444D44C0], 0` / `jne +0E` / `jmp 函数尾`
        //   （整支早退，不回任何帧）。本仓此前没建这个键 ⇒ 配 `TradeSwitch=0` 也照样能交易。
        //   缺省 1 ⇒ 与本轮之前行为逐字一致。
        if (_config.TradeSwitch == 0)
        {
            _log.Info($"[Trade] session {session.Id}: TradeSwitch=0 ⇒ 交易请求丢弃（原生 sub_1404E8D00 首门）");
            return;
        }

        if (!TradePartyProtocol.TryReadBigEndianUInt16(packet, TradePartyProtocol.TradeRequestTargetOffset,
                out ushort targetId) || targetId == session.Id)
        {
            return;
        }

        bool started = false;
        lock (_tradeLifecycleSync)
        {
            ClientSession? target = SessionOf(targetId);
            if (target is null || !IsCurrentTradeSession(session) || !IsCurrentTradeSession(target)
                || _tradeSessions.FindByParticipant(session.Id) is not null
                || _tradeSessions.FindByParticipant(targetId) is not null)
            {
                _ = SendToClientAsync(session,
                    TradePartyProtocol.BuildTradeItemAdd(0, FixedName(target?.CharacterName ?? string.Empty), 0, 0));
                _log.Info($"[Trade] {NameOf(session)} → {targetId}: request rejected (offline/busy/self)");
                return;
            }

            // Native sub_1403B0180 must return exactly 1 for both maps.
            // This branch sends message 672; it does not create a trade or send a zero ACK.
            if (!HasTradeMapPermission(session, target))
            {
                NotifyTradeMapDisabled(session);
                return;
            }

            if (session.Attributes is not { } selfAttrs || target.Attributes is not { } targetAttrs
                || selfAttrs.MapNumber != targetAttrs.MapNumber
                || TradePartyProtocol.IsTradeMapForbidden(selfAttrs.MapNumber)
                || IsPersonalShopOpenForTrade(session) || IsPersonalShopOpenForTrade(target)
                || Math.Abs(selfAttrs.PositionX - targetAttrs.PositionX) > 2
                || Math.Abs(selfAttrs.PositionY - targetAttrs.PositionY) > 2
                || !target.AcceptGuildRequests)
            {
                // +1368 bit0 在原版同时是「接受请求」门（0x36 判 *(v6+1368)&1）；本仓沿用
                // AcceptGuildRequests 这个已建模的同址位，语义按原版注释登记。
                _ = SendToClientAsync(session,
                    TradePartyProtocol.BuildTradeItemAdd(0, FixedName(target.CharacterName ?? string.Empty), 0, 0));
                _log.Info($"[Trade] {NameOf(session)} → {NameOf(target)}: request rejected (map/distance/accept flag)");
                return;
            }

            WithSessionLocks(session, target, () =>
            {
                var trade = new TradeSession(session.Id, target.Id);
                _tradeSessions.Register(trade);

                foreach (ClientSession party in new[] { session, target })
                {
                    party.TradePartnerIndex = party.Id == session.Id ? target.Id : session.Id;
                    party.TradeMoneyAmount = 0;
                    party.TradeOk = false;
                    party.TradeTime = 0;
                    party.InterfaceWord = SetTradeInterfaceState(party.InterfaceWord, 0);
                }

                trade.InitiatorInterfaceWord = session.InterfaceWord;
                trade.PartnerInterfaceWord = target.InterfaceWord;
                started = true;

                // 原版 sub_1404EB160(target, selfName) = C3 0D 91 <10B>。
                _ = SendToClientAsync(target, TradePartyProtocol.BuildTradeItemNotify(FixedName(NameOf(session))));
                _log.Info($"[Trade] {NameOf(session)} → {targetId}: request delivered (interface type=1 state=0)");
            });
        }

        if (started) _ = DispatchLuaHook(LuaHook.TradeStart, session.Id, targetId);
    }

    /// <summary>CG 0x37 —— 交易应答（<c>sub_1404E9B10</c>）。[3]=0 拒 / 1 接受。</summary>
    private void HandleTradeResponse(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte accept = packet.Length > TradePartyProtocol.TradeResponseFlagOffset
            ? packet[TradePartyProtocol.TradeResponseFlagOffset]
            : (byte)0;

        lock (_tradeLifecycleSync)
        {
            TradeSession? trade = _tradeSessions.FindByParticipant(session.Id);
            if (trade is null)
            {
                return;
            }

            ClientSession? initiator = SessionOf(trade.InitiatorSessionIndex);
            ClientSession? partner = SessionOf(trade.PartnerSessionIndex);
            if (initiator is null || partner is null)
            {
                AbortTradeLocked(trade, initiator, partner, 0, "peer lost before response");
                return;
            }

            WithSessionLocks(initiator, partner, () =>
            {
                if (session.Id != trade.PartnerSessionIndex)
                {
                    _log.Warn($"[Trade] {NameOf(session)}: 0x37 only accepted from the requested party");
                    return;
                }

                if (!IsCurrentTradeSession(initiator) || !IsCurrentTradeSession(partner))
                {
                    AbortTradeLocked(trade, initiator, partner, 0, "peer left before response");
                    return;
                }

                if (!IsTradeInterfaceOpen(initiator) || !IsTradeInterfaceOpen(partner)
                    || ((initiator.InterfaceWord >> 2) & 0xF) != 0
                    || ((partner.InterfaceWord >> 2) & 0xF) != 0)
                {
                    AbortTradeLocked(trade, initiator, partner, 0, "interface word not pending trade");
                    return;
                }

                if (!HasTradeMapPermission(initiator, partner))
                {
                    // Native response path preserves the pending pair on this notice branch.
                    NotifyTradeMapDisabled(session);
                    return;
                }

                if (accept != 1)
                {
                    // 原版 LABEL_88：双方各回 C1 14 54 00 ⟨对方名⟩ 0 0。
                    _ = SendToClientAsync(initiator,
                        TradePartyProtocol.BuildTradeItemAdd(0, FixedName(NameOf(partner)), 0, 0));
                    _ = SendToClientAsync(partner,
                        TradePartyProtocol.BuildTradeItemAdd(0, FixedName(NameOf(initiator)), 0, 0));
                    ResetTradeState(initiator);
                    ResetTradeState(partner);
                    _tradeSessions.Remove(trade.InitiatorSessionIndex);
                    _log.Info($"[Trade] {NameOf(partner)} rejected {NameOf(initiator)}");
                    return;
                }

                // 原版接受支的双向门：原图 + 距离 ≤2 + 坐标有效。
                if (initiator.Attributes is not { } a || partner.Attributes is not { } b
                    || a.MapNumber != b.MapNumber
                    || TradePartyProtocol.IsTradeMapForbidden(a.MapNumber)
                    || IsPersonalShopOpenForTrade(initiator) || IsPersonalShopOpenForTrade(partner)
                    || Math.Abs(a.PositionX - b.PositionX) > 2
                    || Math.Abs(a.PositionY - b.PositionY) > 2)
                {
                    _ = SendToClientAsync(initiator,
                        TradePartyProtocol.BuildTradeItemAdd(0, FixedName(NameOf(partner)), 0, 0));
                    _ = SendToClientAsync(partner,
                        TradePartyProtocol.BuildTradeItemAdd(0, FixedName(NameOf(initiator)), 0, 0));
                    ResetTradeState(initiator);
                    ResetTradeState(partner);
                    _tradeSessions.Remove(trade.InitiatorSessionIndex);
                    _log.Info($"[Trade] accept rejected: {NameOf(initiator)} / {NameOf(partner)} out of range");
                    return;
                }

                trade.InitiatorBox.Clear();
                trade.PartnerBox.Clear();
                trade.InitiatorConfirmed = false;
                trade.PartnerConfirmed = false;
                trade.InitiatorMoney = 0;
                trade.PartnerMoney = 0;

                foreach (ClientSession party in new[] { initiator, partner })
                {
                    party.TradeMoneyAmount = 0;
                    party.TradeOk = false;
                    party.TradeTime = 0;
                    party.InterfaceWord = SetTradeInterfaceState(party.InterfaceWord, 1);
                }

                trade.InitiatorInterfaceWord = initiator.InterfaceWord;
                trade.PartnerInterfaceWord = partner.InterfaceWord;

                // 原版接受支：双方各得 C1 14 54 01 ⟨对方名⟩ ⟨对方等级⟩ ⟨对方+700⟩。
                // +700 = GuildNumber; use the authoritative DS-backed guild projection.
                _ = SendToClientAsync(initiator,
                    TradePartyProtocol.BuildTradeItemAdd(1, FixedName(NameOf(partner)),
                        (ushort)(partner.Attributes?.Level ?? 0), TradeGuildNumber(partner)));
                _ = SendToClientAsync(partner,
                    TradePartyProtocol.BuildTradeItemAdd(1, FixedName(NameOf(initiator)),
                        (ushort)(initiator.Attributes?.Level ?? 0), TradeGuildNumber(initiator)));
                _log.Info($"[Trade] {NameOf(initiator)} ⇄ {NameOf(partner)}: accepted (state=1)");
            });
        }
    }

    /// <summary>CG 0x3A —— 交易金额（<c>sub_1404E77A0</c>）。金额在 [4..7] LE u32。</summary>
    private void HandleTradeMoney(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < TradePartyProtocol.TradeMoneyAmountOffset + 4)
        {
            return;
        }

        uint amount = BinaryPrimitives.ReadUInt32LittleEndian(
            packet.Slice(TradePartyProtocol.TradeMoneyAmountOffset, 4));

        lock (_tradeLifecycleSync)
        {
            TradeSession? trade = _tradeSessions.FindByParticipant(session.Id);
            if (trade is null)
            {
                return;
            }

            ClientSession? initiator = SessionOf(trade.InitiatorSessionIndex);
            ClientSession? partner = SessionOf(trade.PartnerSessionIndex);
            if (initiator is null || partner is null)
            {
                AbortTradeLocked(trade, initiator, partner, 0, "peer lost at money step");
                return;
            }

            WithSessionLocks(initiator, partner, () =>
            {
                if (!IsTradeInterfaceActive(initiator) || !IsTradeInterfaceActive(partner)
                    || amount >= TradePartyProtocol.TradeMoneyCap || session.Money < amount)
                {
                    _log.Info(
                        $"[Trade] {NameOf(session)} money {amount} rejected " +
                        $"(cap={TradePartyProtocol.TradeMoneyCap}, wallet={session.Money}, " +
                        $"active={IsTradeInterfaceActive(session)})");
                    return;
                }

                // 原版 0x3A 只做「展示预算」：sub_14041FAD0(money - amount) 是金币更新帧，不是扣钱；
                // 真正扣钱/加钱在 0x3C 的 sub_1404B4210/4260。这里保持同口径。
                _ = SendToClientAsync(session,
                    QuestProtocol.BuildMoneyUpdateFrame((uint)(session.Money - amount)));
                _ = SendToClientAsync(session, TradePartyProtocol.BuildTradeMoneyAccepted());

                session.TradeMoneyAmount = amount;
                session.TradeOk = false;
                partner.TradeOk = false;
                session.TradeTime = NowMs();
                partner.TradeTime = session.TradeTime;
                SetMoneyOf(trade, session.Id, amount);

                _ = SendToClientAsync(session, TradePartyProtocol.BuildTradeResult(0));
                _ = SendToClientAsync(partner, TradePartyProtocol.BuildTradeResult(2));
                _ = SendToClientAsync(partner, TradePartyProtocol.BuildTradeMoney(amount));
                _log.Info($"[Trade] {NameOf(session)} sets money {amount} (not deducted until confirm)");
            });
        }
    }

    /// <summary>CG 0x3C —— 确认按钮（<c>sub_1404E7C40</c>）。[3]=0 取消勾选 / 1 勾选。</summary>
    private void HandleTradeOkButton(ClientSession session, ReadOnlySpan<byte> packet)
    {
        byte flag = packet.Length > TradePartyProtocol.TradeOkFlagOffset
            ? packet[TradePartyProtocol.TradeOkFlagOffset]
            : (byte)0;

        int? confirmTarget = null;
        lock (_tradeLifecycleSync)
        {
            TradeSession? trade = _tradeSessions.FindByParticipant(session.Id);
            if (trade is null)
            {
                return;
            }

            ClientSession? initiator = SessionOf(trade.InitiatorSessionIndex);
            ClientSession? partner = SessionOf(trade.PartnerSessionIndex);
            if (initiator is null || partner is null)
            {
                AbortTradeLocked(trade, initiator, partner, 0, "peer lost at confirm");
                return;
            }

            WithSessionLocks(initiator, partner, () =>
            {
                if (!IsTradeInterfaceActive(initiator) || !IsTradeInterfaceActive(partner))
                {
                    return;
                }

                uint now = NowMs();
                if (session.TradeTime != 0 && unchecked(now - session.TradeTime) < (uint)TradeConfirmGateMs)
                {
                    // 原版：聊天提示剩余秒 + C1 04 3E 03（本仓只发后者，提示文本未接）。
                    uint remain = (uint)(TradeConfirmGateMs - unchecked((int)(now - session.TradeTime)));
                    _ = SendToClientAsync(session, TradePartyProtocol.BuildTradeResult(3));
                    _log.Info($"[Trade] {NameOf(session)} confirm gated: {remain} ms remaining");
                    return;
                }

                TradeAntiDup.TradeAntiDupResult antiDup = TradeAntiDup.Check(
                    trade, initiator.Inventory, partner.Inventory,
                    initiatorAntiDupFlag: false, partnerAntiDupFlag: false,
                    IdentityOf(initiator), IdentityOf(partner));
                if (!antiDup.AllowCompletion)
                {
                    _log.Warn(
                        $"[Trade][AntiDup] {NameOf(session)} confirm blocked: {antiDup.Reason}; " +
                        (antiDup.LogLine ?? string.Empty));
                    AbortTradeLocked(trade, initiator, partner, 6, "AntiDup");
                    return;
                }

                bool confirmed = flag == 1;
                SetConfirmedOf(trade, session.Id, confirmed);
                session.TradeOk = confirmed;
                if (confirmed)
                    confirmTarget = ReferenceEquals(session, initiator) ? partner.Id : initiator.Id;

                ClientSession other = ReferenceEquals(session, initiator) ? partner : initiator;
                _ = SendToClientAsync(other, TradePartyProtocol.BuildTradeResult((byte)(confirmed ? 1 : 0)));
                trade.InitiatorInterfaceWord = initiator.InterfaceWord;
                trade.PartnerInterfaceWord = partner.InterfaceWord;

                if (trade.InitiatorConfirmed && trade.PartnerConfirmed)
                {
                    CompleteTradeLocked(trade, initiator, partner);
                }
            });
        }

        if (confirmTarget is int targetId)
            _ = DispatchLuaHook(LuaHook.TradeConfirm, session.Id, targetId);
    }

    /// <summary>CG 0x3D —— 取消按钮（<c>sub_1404E72C0</c>）。</summary>
    private void HandleTradeCancel(ClientSession session, ReadOnlySpan<byte> packet)
    {
        lock (_tradeLifecycleSync)
        {
            TradeSession? trade = _tradeSessions.FindByParticipant(session.Id);
            if (trade is null)
            {
                return;
            }

            ClientSession? initiator = SessionOf(trade.InitiatorSessionIndex);
            ClientSession? partner = SessionOf(trade.PartnerSessionIndex);
            if (initiator is null || partner is null)
            {
                AbortTradeLocked(trade, initiator, partner, 0, "peer lost at cancel");
                return;
            }

            WithSessionLocks(initiator, partner, () =>
            {
                if (!IsTradeInterfaceActive(initiator) || !IsTradeInterfaceActive(partner))
                {
                    return;
                }

                AbortTradeLocked(trade, initiator, partner, 0, $"cancel by {NameOf(session)}");
            });
        }
    }

    /// <summary>会话下线 —— 原版 <c>sub_1404EB2B0</c> 的托管对应物。</summary>
    private void CloseTradeOnDisconnect(ClientSession closing)
    {
        lock (_tradeLifecycleSync)
        {
            TradeSession? trade = _tradeSessions.FindByParticipant(closing.Id);
            if (trade is null)
            {
                return;
            }

            ClientSession? initiator = SessionOf(trade.InitiatorSessionIndex);
            ClientSession? partner = SessionOf(trade.PartnerSessionIndex);
            if (initiator is null || partner is null)
            {
                AbortTradeLocked(trade, initiator, partner, 0, "disconnect");
                return;
            }

            WithSessionLocks(initiator, partner, () =>
                AbortTradeLocked(trade, initiator, partner, 0, $"disconnect {NameOf(closing)}"));
        }
    }

    // ================================================================
    //  成交 / 回滚
    // ================================================================

    private sealed record TradePlacement(
        int BoxSlot,
        TradeSession.TradeSlotItem Item,
        int TargetSlot,
        int Width,
        int Height,
        TradeBox SourceBox);

    /// <summary>
    /// 成交（<c>sub_1404E7C40</c> 的「双方确认」段）。调用方须持 <c>_tradeLifecycleSync</c>
    /// 与双方 <see cref="ClientSession.ActionSync"/>。
    /// </summary>
    private void CompleteTradeLocked(TradeSession trade, ClientSession initiator, ClientSession partner)
    {
        if (initiator.Inventory is null || partner.Inventory is null)
        {
            AbortTradeLocked(trade, initiator, partner, 2, "inventory not loaded");
            return;
        }

        TradeAntiDup.TradeAntiDupResult antiDup = TradeAntiDup.Check(
            trade, initiator.Inventory, partner.Inventory,
            initiatorAntiDupFlag: false, partnerAntiDupFlag: false,
            IdentityOf(initiator), IdentityOf(partner));
        if (!antiDup.AllowCompletion)
        {
            _log.Warn($"[Trade][AntiDup] completion blocked: {antiDup.Reason}");
            AbortTradeLocked(trade, initiator, partner, 6, "AntiDup at completion");
            return;
        }

        List<TradePlacement>? toPartner = PlanPlacements(trade.InitiatorBox, partner);
        List<TradePlacement>? toInitiator = PlanPlacements(trade.PartnerBox, initiator);
        if (toPartner is null || toInitiator is null)
        {
            AbortTradeLocked(trade, initiator, partner, 2, "recipient inventory has no room");
            return;
        }

        // 原版 money 门（sub_1404B42B0 / 4210 的 check 支）：
        // ① 自己必须付得起自己的 +1208；② money + amount 不得越过 2e9（native 溢出保护）。
        if (!MoneyGate(initiator, trade.InitiatorMoney) || !MoneyGate(partner, trade.PartnerMoney))
        {
            AbortTradeLocked(trade, initiator, partner, 5, "money gate");
            return;
        }

        var applied = new List<TradePlacement>();
        if (!ApplyPlacements(toPartner, partner, applied) || !ApplyPlacements(toInitiator, initiator, applied))
        {
            UndoPlacements(applied, trade, initiator, partner);
            AbortTradeLocked(trade, initiator, partner, 2, "placement failed");
            return;
        }

        // 原版：各自扣自己的 +1208、收对方的 +1208；sub_1404B4260 对 2e9 封顶。
        initiator.Money = Math.Min(2_000_000_000L,
            initiator.Money - trade.InitiatorMoney + trade.PartnerMoney);
        partner.Money = Math.Min(2_000_000_000L,
            partner.Money - trade.PartnerMoney + trade.InitiatorMoney);
        if (initiator.Attributes is { } ia) { ia.Money = initiator.Money; }
        if (partner.Attributes is { } pa) { pa.Money = partner.Money; }

        _ = SendToClientAsync(initiator, QuestProtocol.BuildMoneyUpdateFrame((uint)initiator.Money));
        _ = SendToClientAsync(partner, QuestProtocol.BuildMoneyUpdateFrame((uint)partner.Money));

        InventoryLedger.RebuildEquipmentOccupiedFlags(initiator.Inventory);
        InventoryLedger.RebuildEquipmentOccupiedFlags(partner.Inventory);
        uint initiatorMoney = trade.InitiatorMoney;
        uint partnerMoney = trade.PartnerMoney;
        trade.Close();
        ResetTradeState(initiator);
        ResetTradeState(partner);
        _tradeSessions.Remove(trade.InitiatorSessionIndex);

        _ = SendToClientAsync(initiator, TradePartyProtocol.BuildTradeCancel(1));
        _ = SendToClientAsync(partner, TradePartyProtocol.BuildTradeCancel(1));
        RecalcAfterTrade(initiator);
        RecalcAfterTrade(partner);
        _log.Info(
            $"[Trade] {NameOf(initiator)} ⇄ {NameOf(partner)} completed: " +
            $"items {toPartner.Count}/{toInitiator.Count}, money {initiatorMoney}/{partnerMoney}");
    }

    private static bool MoneyGate(ClientSession session, uint amount) =>
        session.Money >= amount && session.Money + amount <= 2_000_000_000L;

    /// <summary>
    /// 目的地方位规划 —— 原版 <c>sub_140391010</c> 的「239B 快照找空槽」的托管替代：
    /// 网格与账本<b>双判</b>空槽，首次适配；不合并堆叠、不生成满堆（登记）。
    /// </summary>
    private List<TradePlacement>? PlanPlacements(TradeBox box, ClientSession recipient)
    {
        ItemSlot[]? inventory = recipient.Inventory;
        if (inventory is null)
        {
            return null;
        }

        int rows = InventoryGrid.RowsForLevel(recipient.InventoryLevel);
        var occupied = new bool[InventoryGrid.Columns * InventoryGrid.MaxRows];
        for (int slot = InventoryGrid.FirstSlot; slot < InventoryGrid.SpecialSlotFirst; slot++)
        {
            int cell = slot - InventoryGrid.FirstSlot;
            occupied[cell] = !inventory[slot].IsEmpty || !recipient.Grid.IsCellFree(cell);
        }

        TradeSession.TradeSlotItem?[] snapshot = box.Snapshot();
        var placements = new List<TradePlacement>();
        for (int boxSlot = 0; boxSlot < snapshot.Length; boxSlot++)
        {
            TradeSession.TradeSlotItem? item = snapshot[boxSlot];
            if (item is null)
            {
                continue;
            }

            if (!_itemTable.TryGetSize(item.ItemIndex, out int width, out int height)
                || width <= 0 || height <= 0 || width > InventoryGrid.Columns)
            {
                return null;
            }

            bool placed = false;
            for (int row = 0; row < rows && !placed; row++)
            {
                for (int col = 0; col < InventoryGrid.Columns && !placed; col++)
                {
                    if (col + width > InventoryGrid.Columns || row + height > rows)
                    {
                        continue;
                    }

                    bool free = true;
                    for (int r = 0; r < height && free; r++)
                    {
                        for (int c = 0; c < width; c++)
                        {
                            if (occupied[(row + r) * InventoryGrid.Columns + col + c])
                            {
                                free = false;
                                break;
                            }
                        }
                    }

                    if (!free)
                    {
                        continue;
                    }

                    for (int r = 0; r < height; r++)
                    {
                        for (int c = 0; c < width; c++)
                        {
                            occupied[(row + r) * InventoryGrid.Columns + col + c] = true;
                        }
                    }

                    int targetSlot = (row * InventoryGrid.Columns) + col + InventoryGrid.FirstSlot;
                    placements.Add(new TradePlacement(boxSlot, item, targetSlot, width, height, box));
                    placed = true;
                }
            }

            if (!placed)
            {
                return null;
            }
        }

        return placements;
    }

    private static bool ApplyPlacements(List<TradePlacement> placements, ClientSession recipient,
        List<TradePlacement> applied)
    {
        ItemSlot[]? inventory = recipient.Inventory;
        if (inventory is null)
        {
            return false;
        }

        foreach (TradePlacement placement in placements)
        {
            if (!inventory[placement.TargetSlot].IsEmpty)
            {
                return false;
            }

            inventory[placement.TargetSlot].CopyFrom(placement.Item.Payload);
            if (!recipient.Grid.OccupyForSlot(placement.TargetSlot, placement.Width, placement.Height))
            {
                inventory[placement.TargetSlot].ClearInPlace();
                return false;
            }

            placement.SourceBox.Take(placement.BoxSlot);
            applied.Add(placement);
        }

        return true;
    }

    private void UndoPlacements(List<TradePlacement> placements, TradeSession trade,
        ClientSession initiator, ClientSession partner)
    {
        foreach (TradePlacement placement in placements)
        {
            ClientSession recipient = ReferenceEquals(placement.SourceBox, trade.InitiatorBox)
                ? partner
                : initiator;
            if (recipient.Inventory is { } inventory && placement.TargetSlot < inventory.Length)
            {
                recipient.Grid.ReleaseByRecord(placement.TargetSlot, inventory[placement.TargetSlot], _itemTable);
                inventory[placement.TargetSlot].ClearInPlace();
            }

            placement.SourceBox.TryPut(placement.BoxSlot, placement.Item);
        }

        if (initiator.Inventory is { } initiatorInventory)
        {
            InventoryLedger.RebuildEquipmentOccupiedFlags(initiatorInventory);
        }

        if (partner.Inventory is { } partnerInventory)
        {
            InventoryLedger.RebuildEquipmentOccupiedFlags(partnerInventory);
        }
    }

    /// <summary>
    /// 取消 / 回滚（原版 <c>sub_1404EB2B0</c>）：各退各的物品 + 清窗 + 清状态。
    /// 金币在 0x3A 未扣，故本方法不动钱包（与原版一致）。
    /// </summary>
    private void AbortTradeLocked(TradeSession trade, ClientSession? initiator, ClientSession? partner,
        byte code, string reason)
    {
        // 丢失伙伴的入口也必须锁住仍在线的一方；调用方已持生命周期锁。
        if (initiator is not null && partner is not null)
        {
            WithSessionLocks(initiator, partner,
                () => AbortTradeCore(trade, initiator, partner, code, reason));
        }
        else if ((initiator ?? partner) is { } remaining)
        {
            lock (remaining.ActionSync)
            {
                AbortTradeCore(trade, initiator, partner, code, reason);
            }
        }
        else
        {
            AbortTradeCore(trade, initiator, partner, code, reason);
        }
    }

    private void AbortTradeCore(TradeSession trade, ClientSession? initiator, ClientSession? partner,
        byte code, string reason)
    {
        var failed = new List<string>();
        if (initiator is not null)
        {
            ReturnBox(trade.InitiatorBox, initiator, failed);
            ResetTradeState(initiator);
        }
        else
        {
            RecordUnreturned(trade.InitiatorBox, "initiator offline", failed);
        }

        if (partner is not null)
        {
            ReturnBox(trade.PartnerBox, partner, failed);
            ResetTradeState(partner);
        }
        else
        {
            RecordUnreturned(trade.PartnerBox, "partner offline", failed);
        }

        if (failed.Count == 0)
        {
            trade.Close();
            _tradeSessions.Remove(trade.InitiatorSessionIndex);
        }
        else
        {
            // 物品未能回包：保留会话对象（容器仍持有载荷）并且不 Close ⇒ 不静默丢物品。
            _log.Warn(
                $"[Trade][FATAL] {trade.InitiatorSessionIndex}/{trade.PartnerSessionIndex}: " +
                $"{failed.Count} item(s) could not be returned; session kept for inspection: " +
                string.Join("; ", failed));
        }

        if (initiator is not null)
        {
            _ = SendToClientAsync(initiator, TradePartyProtocol.BuildTradeCancel(code));
            RecalcAfterTrade(initiator);
        }

        if (partner is not null)
        {
            _ = SendToClientAsync(partner, TradePartyProtocol.BuildTradeCancel(code));
            RecalcAfterTrade(partner);
        }

        _log.Info(
            $"[Trade] {trade.InitiatorSessionIndex}/{trade.PartnerSessionIndex} aborted code={code}: {reason}");
    }

    private static void RecordUnreturned(TradeBox box, string reason, List<string> failed)
    {
        TradeSession.TradeSlotItem?[] snapshot = box.Snapshot();
        for (int slot = 0; slot < snapshot.Length; slot++)
        {
            if (snapshot[slot] is { } item)
            {
                failed.Add($"{reason} slot {slot} item 0x{item.ItemIndex:X4}");
            }
        }
    }

    private void ReturnBox(TradeBox box, ClientSession owner, List<string> failed)
    {
        TradeSession.TradeSlotItem?[] snapshot = box.Snapshot();
        for (int slot = 0; slot < snapshot.Length; slot++)
        {
            TradeSession.TradeSlotItem? item = snapshot[slot];
            if (item is null)
            {
                continue;
            }

            box.Take(slot);
            if (!ReturnItem(owner, item))
            {
                box.TryPut(slot, item);
                failed.Add($"slot {slot} item 0x{item.ItemIndex:X4}");
            }
        }

        if (owner.Inventory is { } inventory)
        {
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
        }
    }

    /// <summary>原样退回 —— 先来源槽、再网格空位、最后地面兜底（不静默丢物品）。</summary>
    private bool ReturnItem(ClientSession owner, TradeSession.TradeSlotItem item)
    {
        if (owner.Inventory is not { } inventory)
        {
            return false;
        }

        _ = _itemTable.TryGetSize(item.ItemIndex, out int width, out int height);
        if (width <= 0) { width = 1; }
        if (height <= 0) { height = 1; }

        int source = item.SourceSlot;
        if (source >= 0 && source < inventory.Length && inventory[source].IsEmpty)
        {
            if (source >= InventoryGrid.FirstSlot && source < InventoryGrid.SpecialSlotFirst)
            {
                if (owner.Grid.OccupyForSlot(source, width, height))
                {
                    inventory[source].CopyFrom(item.Payload);
                    return true;
                }
            }
            else
            {
                inventory[source].CopyFrom(item.Payload);
                return true;
            }
        }

        int freeSlot = FindFreeInventorySlot(owner, width, height);
        if (freeSlot >= 0)
        {
            inventory[freeSlot].CopyFrom(item.Payload);
            _ = owner.Grid.OccupyForSlot(freeSlot, width, height);
            return true;
        }

        ItemSlot groundRecord = ItemSlot.CreateCleared();
        groundRecord.CopyFrom(item.Payload);
        byte x = (byte)Math.Clamp(owner.Attributes?.PositionX ?? 0, 0, byte.MaxValue);
        byte y = (byte)Math.Clamp(owner.Attributes?.PositionY ?? 0, 0, byte.MaxValue);
        int groundSlot = GroundFor(owner.MapNumber).TryInsert(
            groundRecord, x, y, owner.Id, NowMs(), _config.ItemDropTime, publicLoot: true, ownerIdentity: owner);
        if (groundSlot >= 0)
        {
            _log.Warn(
                $"[Trade] {NameOf(owner)}: item 0x{item.ItemIndex:X4} returned to ground slot {groundSlot} " +
                "(source/free slot unavailable)");
            return true;
        }

        return false;
    }

    private static int FindFreeInventorySlot(ClientSession owner, int width, int height)
    {
        ItemSlot[]? inventory = owner.Inventory;
        if (inventory is null)
        {
            return -1;
        }

        int rows = InventoryGrid.RowsForLevel(owner.InventoryLevel);
        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < InventoryGrid.Columns; col++)
            {
                int cell = (row * InventoryGrid.Columns) + col;
                int slot = owner.Grid.TryOccupyRegion(cell, col, row, width, height);
                if (slot < 0)
                {
                    continue;
                }

                bool empty = true;
                for (int r = 0; r < height && empty; r++)
                {
                    for (int c = 0; c < width; c++)
                    {
                        int candidate = (row + r) * InventoryGrid.Columns + col + c + InventoryGrid.FirstSlot;
                        if (candidate >= inventory.Length || !inventory[candidate].IsEmpty)
                        {
                            empty = false;
                            break;
                        }
                    }
                }

                if (empty)
                {
                    return slot;
                }
            }
        }

        return -1;
    }

    private void RecalcAfterTrade(ClientSession session)
    {
        if (session.Inventory is not { } inventory || session.Attributes is not { } attrs)
        {
            return;
        }

        GameObject? entity = _objectTable?.GetUser(session.Id);
        CharacterRecalc.Recalculate(attrs, inventory, go: entity, itemTable: _itemTable);
        _ = SendToClientAsync(session, CharacterRecalc.BuildRecalcNotifyFrame(attrs));
    }

    // ================================================================
    //  0x24 —— 背包 ↔ 交易窗（原版 sub_140395260 / 140394870 / 1403954E0）
    // ================================================================

    /// <summary>
    /// 0x24 的跨容器交易支。调用方是 <see cref="HandleItemMove"/>，<b>不得</b>先持
    /// <see cref="ClientSession.ActionSync"/>（本方法按 <c>_tradeLifecycleSync → 双方 ActionSync</c>
    /// 的固定锁序取锁，反序会与 0x24 尾段成环）。
    /// </summary>
    private void HandleTradeBoxItemMove(ClientSession session, ItemFamilyProtocol.MoveRequest request)
    {
        lock (_tradeLifecycleSync)
        {
            TradeSession? trade = _tradeSessions.FindByParticipant(session.Id);
            ClientSession? initiator = trade is null ? null : SessionOf(trade.InitiatorSessionIndex);
            ClientSession? partner = trade is null ? null : SessionOf(trade.PartnerSessionIndex);
            if (trade is null || initiator is null || partner is null)
            {
                _ = SendToClientAsync(session,
                    ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, request.SourceSlot));
                _log.Warn($"[Trade][0x24] {NameOf(session)}: no live trade session ⇒ reject");
                return;
            }

            WithSessionLocks(initiator, partner, () =>
            {
                if (!IsTradeInterfaceActive(initiator) || !IsTradeInterfaceActive(partner))
                {
                    _ = SendToClientAsync(session,
                        ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, request.SourceSlot));
                    _log.Warn($"[Trade][0x24] {NameOf(session)}: interface not active ⇒ reject");
                    return;
                }

                bool sourceInventory = request.SourceFlag == ItemFamilyProtocol.MoveStorageInventory;
                bool targetInventory = request.TargetFlag == ItemFamilyProtocol.MoveStorageInventory;
                bool sourceTrade = request.SourceFlag == ItemFamilyProtocol.MoveStorageTrade;
                bool targetTrade = request.TargetFlag == ItemFamilyProtocol.MoveStorageTrade;

                if (sourceInventory && targetTrade)
                {
                    MoveInventoryToTrade(session, trade, request);
                }
                else if (sourceTrade && targetInventory)
                {
                    MoveTradeToInventory(session, trade, request);
                }
                else if (sourceTrade && targetTrade)
                {
                    MoveTradeToTrade(session, trade, request);
                }
                else
                {
                    _ = SendToClientAsync(session,
                        ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, request.SourceSlot));
                    _log.Warn(
                        $"[Trade][0x24] {NameOf(session)}: sFlag={request.SourceFlag} tFlag={request.TargetFlag} " +
                        "组合未建模（原版 1↔21 / 21↔3..20 等支）⇒ 24B 拒绝");
                }
            });
        }
    }

    private void MoveInventoryToTrade(ClientSession session, TradeSession trade,
        ItemFamilyProtocol.MoveRequest request)
    {
        ushort sourceSlot = request.SourceSlot;
        ushort targetTradeSlot = request.TargetSlot;
        ItemSlot[]? inventory = session.Inventory;
        TradeBox box = BoxOf(trade, session.Id);

        if (inventory is null || !IsTradeSourceSlotAllowed(sourceSlot)
            || targetTradeSlot >= TradeSession.BoxSlotCount
            || !ItemMoveExecutor.PassesExpansionGate(sourceSlot, session.InventoryLevel))
        {
            RejectTradeMove(session, request, "source/target domain gate");
            return;
        }

        ItemSlot record = inventory[sourceSlot];
        if (record.IsEmpty)
        {
            RejectTradeMove(session, request, "source empty");
            return;
        }

        if (_itemTable.Find(record.ItemIndex) is not { } entry || !entry.IsTradeable
            || record.GetByte(230) != 0)
        {
            RejectTradeMove(session, request, "item not tradeable (Transaction=0 / +230)");
            return;
        }

        if (DuplicateItemGuard.HasDuplicate(inventory, record.Serial, box,
                s => PersonalShopDuplicateHits(session, s)))
        {
            NotifyDuplicateItem(session);
            RejectTradeMove(session, request, "duplicate serial");
            return;
        }

        if (ItemMoveExecutor.IsStackMoveType(_itemTable, record.ItemIndex) && record.GetByte(248) == 1)
        {
            RejectTradeMove(session, request, "stack move type +248==1");
            return;
        }

        if (ItemMoveExecutor.IsItemGroupLowByte(_itemTable, record.ItemIndex, 22)
            && record.Durability == ItemMoveExecutor.SealedDurability)
        {
            RejectTradeMove(session, request, "group 22 sealed durability");
            return;
        }

        if (box.Get(targetTradeSlot) is not null)
        {
            RejectTradeMove(session, request, "trade target slot occupied");
            return;
        }

        byte[] appearance = record.EncodeAppearance15();
        ushort quantity = ItemMoveExecutor.IsStackMoveType(_itemTable, record.ItemIndex)
            ? (ushort)Math.Clamp((int)record.Durability, 1, ushort.MaxValue)
            : (ushort)1;
        TradeSession.TradeSlotItem item = TradeSession.TradeSlotItem.FromInventorySlot(sourceSlot, record, quantity);
        if (!box.TryPut(targetTradeSlot, item))
        {
            RejectTradeMove(session, request, "trade box put failed");
            return;
        }

        session.Grid.ReleaseByRecord(sourceSlot, record, _itemTable);
        int itemIndex = record.ItemIndex;
        record.ClearInPlace();
        InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);

        ClientSession other = OtherSession(trade, session);

        _ = SendToClientAsync(other,
            TradePartyProtocol.BuildTradeSlotAdd((byte)targetTradeSlot, appearance));
        _ = SendToClientAsync(session,
            ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveStorageTrade, targetTradeSlot, appearance));

        if (ItemMoveExecutor.IsEquipZoneSlot(sourceSlot))
        {
            RecalcAfterTrade(session);
        }

        _log.Info(
            $"[Trade][0x24] {NameOf(session)}: inv {sourceSlot} → trade {targetTradeSlot} item 0x{itemIndex:X4}");
    }

    private void MoveTradeToInventory(ClientSession session, TradeSession trade,
        ItemFamilyProtocol.MoveRequest request)
    {
        ushort tradeSlot = request.SourceSlot;
        ushort targetSlot = request.TargetSlot;
        ItemSlot[]? inventory = session.Inventory;
        TradeBox box = BoxOf(trade, session.Id);

        if (inventory is null || tradeSlot >= TradeSession.BoxSlotCount
            || !ItemMoveExecutor.IsSlotInDomain(targetSlot)
            || !ItemMoveExecutor.PassesExpansionGate(targetSlot, session.InventoryLevel))
        {
            RejectTradeMove(session, request, "source/target domain gate");
            return;
        }

        TradeSession.TradeSlotItem? item = box.Get(tradeSlot);
        if (item is null)
        {
            RejectTradeMove(session, request, "trade source empty");
            return;
        }

        if (DuplicateItemGuard.HasDuplicate(inventory, item.Serial, box,
                s => PersonalShopDuplicateHits(session, s)))
        {
            NotifyDuplicateItem(session);
            RejectTradeMove(session, request, "duplicate serial");
            return;
        }

        ItemSlot incoming = ItemSlot.CreateCleared();
        incoming.CopyFrom(item.Payload);
        int itemIndex = incoming.ItemIndex;

        byte[] incomingAppearance = incoming.EncodeAppearance15();

        if (!_itemTable.TryGetSize((ushort)itemIndex, out int width, out int height))
        {
            RejectTradeMove(session, request, "item size unknown", incomingAppearance);
            return;
        }

        if (!inventory[targetSlot].IsEmpty)
        {
            RejectTradeMove(session, request, "inventory target occupied", incomingAppearance);
            return;
        }

        if (ItemMoveExecutor.IsEquipZoneSlot(targetSlot))
        {
            if (!ItemMoveExecutor.PassesTargetSlotGate(incoming, targetSlot, _itemTable, session, inventory,
                    out string? gateReason))
            {
                RejectTradeMove(session, request, gateReason ?? "equipment gate", incomingAppearance);
                return;
            }

            inventory[targetSlot].CopyFrom(item.Payload);
        }
        else
        {
            int col = (targetSlot - InventoryGrid.FirstSlot) % InventoryGrid.Columns;
            int row = (targetSlot - InventoryGrid.FirstSlot) / InventoryGrid.Columns;
            if (session.Grid.TryOccupyRegion(targetSlot - InventoryGrid.FirstSlot, col, row, width, height) < 0)
            {
                RejectTradeMove(session, request, "inventory grid does not fit", incomingAppearance);
                return;
            }

            inventory[targetSlot].CopyFrom(item.Payload);
            _ = session.Grid.OccupyForSlot(targetSlot, width, height);
        }

        box.Take(tradeSlot);
        InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);

        // 原版 sub_140394870 尾段：双方确认位清零、双方 +2208 = now、自/对方各一条 C1 04 3E、
        // 对方收 C1 04 38 ⟨交易窗源槽⟩。
        session.TradeOk = false;
        ClientSession other = OtherSession(trade, session);
        other.TradeOk = false;
        session.TradeTime = NowMs();
        other.TradeTime = session.TradeTime;

        _ = SendToClientAsync(session, TradePartyProtocol.BuildTradeResult(0));
        _ = SendToClientAsync(other, TradePartyProtocol.BuildTradeResult(2));
        _ = SendToClientAsync(other, TradePartyProtocol.BuildTradeSlotCleared((byte)tradeSlot));
        _ = SendToClientAsync(session,
            ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveStorageInventory, targetSlot,
                inventory[targetSlot].EncodeAppearance15()));

        if (ItemMoveExecutor.IsEquipZoneSlot(targetSlot))
        {
            RecalcAfterTrade(session);
        }

        _log.Info($"[Trade][0x24] {NameOf(session)}: trade {tradeSlot} → inv {targetSlot} item 0x{itemIndex:X4}");
    }

    private void MoveTradeToTrade(ClientSession session, TradeSession trade,
        ItemFamilyProtocol.MoveRequest request)
    {
        ushort sourceSlot = request.SourceSlot;
        ushort targetSlot = request.TargetSlot;
        TradeBox box = BoxOf(trade, session.Id);
        TradeSession.TradeSlotItem? sourceItem = sourceSlot < TradeSession.BoxSlotCount
            ? box.Get(sourceSlot)
            : null;
        byte[] sourceAppearance = Array.Empty<byte>();
        if (sourceItem is not null)
        {
            ItemSlot sourceRecord = ItemSlot.CreateCleared();
            sourceRecord.CopyFrom(sourceItem.Payload);
            sourceAppearance = sourceRecord.EncodeAppearance15();
        }

        if (sourceSlot >= TradeSession.BoxSlotCount || targetSlot >= TradeSession.BoxSlotCount
            || sourceSlot == targetSlot || box.Get(targetSlot) is not null)
        {
            RejectTradeMove(session, request, "trade-to-trade slot gate",
                sourceAppearance.Length == 15 ? sourceAppearance : ReadOnlySpan<byte>.Empty);
            return;
        }

        if (session.Inventory is not { } inventory)
        {
            RejectTradeMove(session, request, "inventory missing or duplicate serial");
            return;
        }

        if (sourceItem is not null
            && DuplicateItemGuard.HasDuplicate(inventory, sourceItem.Serial, box,
                s => PersonalShopDuplicateHits(session, s)))
        {
            NotifyDuplicateItem(session);
            RejectTradeMove(session, request, "inventory missing or duplicate serial");
            return;
        }

        TradeSession.TradeSlotItem? item = box.Take(sourceSlot);
        if (item is null)
        {
            RejectTradeMove(session, request, "trade source empty");
            return;
        }

        if (!box.TryPut(targetSlot, item))
        {
            box.TryPut(sourceSlot, item);
            RejectTradeMove(session, request, "trade target put failed");
            return;
        }

        ClientSession other = OtherSession(trade, session);

        ItemSlot record = ItemSlot.CreateCleared();
        record.CopyFrom(item.Payload);
        byte[] appearance = record.EncodeAppearance15();

        _ = SendToClientAsync(other, TradePartyProtocol.BuildTradeSlotCleared((byte)sourceSlot));
        _ = SendToClientAsync(other, TradePartyProtocol.BuildTradeSlotAdd((byte)targetSlot, appearance));
        _ = SendToClientAsync(session,
            ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveStorageTrade, targetSlot, appearance));
        _log.Info($"[Trade][0x24] {NameOf(session)}: trade {sourceSlot} → trade {targetSlot}");
    }

    /// <summary>
    /// 原版 <c>sub_140395260</c> 的源槽域门：
    /// <c>((u16)(slot-204) &lt;= 0x1F || slot &gt;= 238) &amp;&amp; slot != 238</c> ⇒ 拒。
    /// ⇒ 允许 [0,203] ∪ {236,237,238}，拒 [204,235] ∪ [239,65535]。
    /// </summary>
    private static bool IsTradeSourceSlotAllowed(ushort slot) =>
        !(((ushort)(slot - 204) <= 0x1F || slot >= 238) && slot != 238);

    private void RejectTradeMove(ClientSession session, ItemFamilyProtocol.MoveRequest request, string reason) =>
        RejectTradeMove(session, request, reason, ReadOnlySpan<byte>.Empty);

    private void RejectTradeMove(ClientSession session, ItemFamilyProtocol.MoveRequest request, string reason,
        ReadOnlySpan<byte> appearanceOverride)
    {
        ItemSlot[]? inventory = session.Inventory;
        ReadOnlySpan<byte> appearance = appearanceOverride.Length >= 15
            ? appearanceOverride
            : inventory is not null && request.SourceSlot < inventory.Length
                ? inventory[request.SourceSlot].EncodeAppearance15()
                : default;

        _ = SendToClientAsync(session,
            ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, request.SourceSlot, appearance));
        _log.Info(
            $"[Trade][0x24] {NameOf(session)}: sFlag={request.SourceFlag} tFlag={request.TargetFlag} " +
            $"src={request.SourceSlot} tgt={request.TargetSlot} ⇒ {reason} ⇒ 24B 拒绝");
    }
}

