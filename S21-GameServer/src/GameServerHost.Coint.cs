namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// S21 <b>ItemCoint</b> 请求侧 —— 原版 <c>sub_140313D10</c>（79 行伪码），入口 =
    /// 聊天命令执行器 <c>sub_140319C30</c> 的 <c>case 61</c>（命令词 <c>/coint</c>，
    /// 取证自 <c>Data\Lang\English.xml</c> 的 <c>&lt;Command&gt;&lt;Msg ID="61" Text="/coint"/&gt;</c>）。
    ///
    /// <para><b>门序（照抄，顺序不可换）</b>：授权门 45 ∧ <c>ItemCointValueEnabledCreate</c> →
    /// 交易态 730 → 数量 &lt; 1 ⇒ 731 → 数量 &gt; <c>ItemCointValueMaxCoint</c> ⇒ 732 →
    /// 背包无空格（<c>sub_140390F50</c>）⇒ 733 → 通过则发 48B DEVS 上行。</para>
    ///
    /// <para><b>★ 授权门口径</b>：原版整段包在 <c>sub_1404E2140(&amp;unk_14468BC40, 45)</c> 里。
    /// 本仓按仓规「授权门只登记不执行」（<see cref="CustomInfoTable"/> 的第三列就是门号）
    /// ⇒ 这里把门当作<b>已开</b>，真正的开关是 <c>ItemCointValueEnabledCreate</c>。
    /// 该键在两棵部署树的 <c>GameServerInfo - Custom.dat</c> 里都不存在 ⇒ 取原版缺省 0
    /// ⇒ 命令**静默不动作**（与原版同件同行为）。</para>
    ///
    /// <para><b>★ 未接边界</b>：DS 侧落库/上限判定（跨服，见联动台账 §13.7）仍开；
    /// GS 侧「发一件 <c>ItemCointValueItemIndex</c> 物品」已由 R192 接上（<see cref="RequestCointItem"/>，
    /// 走 235 背包直投）。部署件缺该键 ⇒ 取 0 ⇒ 原版同样不造物。</para>
    /// </summary>
    private void HandleCointCommand(ClientSession session, GameObject entity, string args)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame())
            {
                return;
            }

            int amount = ItemCointFlow.ParseAmount(args);
            bool inTrade = ItemCointFlow.IsInTradeState(session.InterfaceWord);
            CustomInfoTable custom = CustomInfoTable.Current;
            ItemCointFlow.MakeRequestVerdict verdict = ItemCointFlow.EvaluateMakeRequest(
                licenseGranted: true,
                createEnabled: custom.ItemCointValueEnabledCreate != 0,
                inTrade: inTrade,
                amount: amount,
                maxCoint: custom.ItemCointValueMaxCoint,
                hasFreeInventorySlot: ItemCointFlow.HasFreeInventorySlot(session.Grid, session.InventoryLevel));

            if (verdict != ItemCointFlow.MakeRequestVerdict.Accepted)
            {
                _log.Info($"[Coint] session {session.Id}: /coint {amount} ⇒ {verdict}");
                if (ItemCointFlow.MessageFor(verdict) is { } rejectId)
                {
                    NotifyCoint(session, rejectId, amount);
                }

                return;
            }

            byte[] frame = ItemCointFlow.BuildMakeRequestFrame(
                (int)session.Id, session.AccountId ?? string.Empty, session.SessionToken,
                session.CharacterName ?? string.Empty, amount);
            if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? dataServer) || dataServer is null
                || !dataServer.TrySendToUpstream(frame))
            {
                _log.Warn($"[Coint] session {session.Id}: /coint {amount} 已过门但 DataServer 不可用 ⇒ 不上行");
                return;
            }

            _log.Info($"[MakeCoint][{session.AccountId}][{session.CharacterName}] - (SendMake Coint: {amount})");
        }
    }

    /// <summary>
    /// S21 <b>ItemCoint</b> 回帧处理 —— 原版 <c>CItemCointValue::DGCommandMakeCointRecv</c>
    /// （<c>sub_140313F60</c>，124 行伪码）。
    ///
    /// <para><b>门序（逐行照抄）</b>：会话号 ≥ 0x6590 ⇒ <c>[DGCommandMakeCointRecv] Index Overflow</c>；
    /// 四段会话校验（<c>sess+24 != 0</c> ∧ 账号非空且与 <c>sess+131</c> 相等 ∧ <c>sess+8 != -1</c> ∧
    /// 句柄 <c>-2</c> 通配或等于 <c>sess+8</c>）不过 ⇒ <c>[DGCommandMakeCointRecv] Invalid Account</c>
    /// （原版同支还走 <c>[CloseClient]</c> 关连接 —— 本仓沿用
    /// <see cref="TryResolveCharacterOpSession"/> 的既有口径：身份不符即 <c>DropSession</c>）。</para>
    ///
    /// <para><b>三分支</b>：<c>[0x20]==0</c> ⇒ 消息 734 <c>[Coin] Coint (%d) created</c>（<c>%d</c> = <c>[0x24]</c>）
    /// 且原版同支调 <c>sub_14034CF90(obj, …, ItemCointValueItemIndex, …, amount, …)</c> 发一件 coint 物品；
    /// <c>==1</c> ⇒ 消息 735 <c>Internal Error</c>；<c>==2</c> ⇒ 消息 736 <c>[Coin] Insufficient coins</c>；
    /// 其余 ⇒ 静默（原版三分支都不命中）。</para>
    ///
    /// <para><b>★ 本仓接线边界（不伪造）</b>：① 消息文本走 <c>_chatRuntime.Messages</c>
    /// （原生 <c>sub_1403BBE00</c> 的同表），缺表 ⇒ 只写日志不回 0x0D；
    /// ② <b>「发一件 coint 物品」已于 R192 接线</b>（<see cref="RequestCointItem"/>：
    /// 235 直投 + <c>ItemCointValueItemIndex</c> + <c>a19 = 应答数量</c>）；部署件缺该键时
    /// 值为 0，与原版同形（不造物）。</para>
    /// </summary>
    private void HandleCointReply(ReadOnlySpan<byte> packet)
    {
        if (!ItemCointFlow.TryParseReply(packet, out ItemCointFlow.Reply reply))
        {
            _log.Warn($"[Coint] DG frame lacks coint reply fields ({packet.Length}B)");
            return;
        }

        if (reply.Session >= ItemCointFlow.SessionCeiling)
        {
            _log.Warn($"[Coint] [DGCommandMakeCointRecv] Index Overflow session={reply.Session}");
            return;
        }

        if (_clientListener is null
            || !_clientListener.TryGetSession(reply.Session, out ClientSession? session)
            || session is null)
        {
            _log.Warn($"[Coint] [DGCommandMakeCointRecv] Invalid Account [{reply.Session}]({reply.Account})" +
                "（会话表无此槽）");
            return;
        }

        if (!ItemCointFlow.IsReplySessionValid(
                reply.Session, reply.Account, reply.Handle,
                session.AccountId ?? string.Empty, session.SessionToken))
        {
            _log.Warn($"[Coint] session {session.Id}: [DGCommandMakeCointRecv] Invalid Account " +
                $"({reply.Account}) handle={reply.Handle} token={session.SessionToken} → closing client");
            _clientListener.DropSession(session);
            return;
        }

        ItemCointFlow.ReplyOutcome outcome = ItemCointFlow.ClassifyReply(reply.ResultCode);
        _log.Info($"[Coint] session {session.Id}: result={reply.ResultCode} ({outcome}) amount={reply.Amount}");

        if (ItemCointFlow.MessageFor(outcome) is { } messageId)
        {
            NotifyCoint(session, messageId, reply.Amount);
        }

        // 原版 sub_140313F60 的成功支（result==0）同支调 sub_14034CF90：
        //   235 / 0 / 0 / ItemCointValueItemIndex / 0 / … / owner=-1 / a17=255 /
        //   a19=应答数量 ⇒ 换码后由235背包直投落格并回22B；数量落slot+184。
        //   12B期限通知只由非零a18触发，与a19数量独立。
        if (outcome == ItemCointFlow.ReplyOutcome.Created)
        {
            RequestCointItem(session, reply.Amount);
        }
    }

    /// <summary>
    /// ItemCoint 成功支造物 —— <c>sub_140313F60:53-75</c> 的 22 参实参逐项映射：
    /// 目的地 <b>235</b>、等级 0、<c>a11 = -1</c>（owner/句柄通配）、<c>a17 = 255</c>、
    /// <c>a19 = 应答数量</c>、<c>a22 = 0</c>；耐久由生成器按 level 0 现算
    /// （<see cref="ItemDurability.ComputeCap"/> = <c>sub_14038F810</c>）。
    /// 配置键 <c>ItemCointValueItemIndex</c> 在部署件缺失时取 0 ⇒ 原版同样不造物。
    /// </summary>
    private void RequestCointItem(ClientSession session, int amount)
    {
        int itemIndex = CustomInfoTable.Current.ItemCointValueItemIndex;
        if (itemIndex <= 0 || itemIndex > ItemTable.ItemIndexMax
            || _itemTable.Find((ushort)itemIndex) is null)
        {
            _log.Warn($"[Coint] session {session.Id}: ItemCointValueItemIndex={itemIndex} " +
                "缺失/无效 ⇒ 不造物（部署件无此键时原版同形）");
            return;
        }

        var drop = new ItemSerialProtocol.Drop(
            itemIndex, 0, 0, 0, 0, 0,
            ItemSerialProtocol.InventoryDestination, 0, 0, -1, 0,
            SpecialOption: 0xFF, Amount: amount);
        if (!SubmitInventoryCreate(session, drop))
        {
            _log.Warn($"[Coint] session {session.Id}: 造物取号未受理（DS 断线/在途）item={itemIndex} amount={amount}");
        }
    }

    /// <summary>语言消息 → <c>0x0D</c> 通知（消息缺表 ⇒ 只记日志）。</summary>
    private void NotifyCoint(ClientSession session, int messageId, int amount)
    {
        string text = FormatCointMessage(messageId, amount);
        if (text.Length == 0)
        {
            _log.Warn($"[Coint] message {messageId} 不在语言表 ⇒ 只记日志（不回 0x0D）");
            return;
        }

        _ = SendToClientAsync(session, GmCommandProtocol.BuildNoticeFrame(text));
    }

    /// <summary>
    /// 取语言消息并按原版 <c>%d</c> 口径填参（730/731/733/735/736 无参；732/734 带数量）。
    /// </summary>
    private string FormatCointMessage(int messageId, int amount)
    {
        if (!_chatRuntime.Messages.TryGetValue(messageId, out string? template) || template is not { Length: > 0 })
        {
            return string.Empty;
        }

        return messageId is ItemCointFlow.MessageAboveMax or ItemCointFlow.MessageCreated
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, template, amount)
            : template;
    }
}
