using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record PendingShopPurchase(
        ClientSession Session,
        long SessionToken,
        string Account,
        string BuyerName,
        long AccountIndex,
        long CharacterIndex,
        string OwnerName,
        int ShopSlot,
        uint Price,
        uint NetPrice,
        byte PayType,
        byte[] ShelfBlock,
        byte[] ClientEcho,
        bool BotRoute = false);

    // A 0x7C/05 request is single-flight per client session. The SessionToken and
    // selected-character identity are checked again on every EXDS reply.
    private readonly ConcurrentDictionary<int, PendingShopPurchase> _pendingShopPurchases = new();
    private readonly ConcurrentDictionary<string, byte> _completedShopOrderKeys = new(StringComparer.Ordinal);

    /// <summary>
    /// 会话槽释放后仍在等 EXDS 决策的购买（EX29-02 的处置）：
    /// 会话槽一旦复用，旧 key 会以「另一个会话实体」身份把新会话挡成常量 busy，
    /// 所以必须把它从 <see cref="_pendingShopPurchases"/> 摘出来；但 D6 可能**在断线之后**
    /// 才到（见 <see cref="SaveShopPurchaseCharacter"/> 的既有注释），而「D6 成功却无法安全
    /// 扣款」的交易也不允许直接丢弃 ⇒ 摘下来的单子进本表，按 session.Id 保留身份，
    /// 由晚到的 D6/D9 走对账日志，而不是被当成新会话的入口锁。
    /// </summary>
    private sealed record DetachedShopPurchase(PendingShopPurchase Pending, DateTimeOffset DetachedUtc);

    private readonly ConcurrentDictionary<int, DetachedShopPurchase> _detachedShopPurchases = new();
    private static readonly TimeSpan DetachedShopPurchaseTtl = TimeSpan.FromMinutes(10);
    private const int MaxDetachedShopPurchases = 64;

    /// <summary>会话槽释放回调：摘掉 pending，避免新会话被旧 key 挡成 busy 常量。</summary>
    private void DetachShopPurchasePending(int sessionId)
    {
        if (!_pendingShopPurchases.TryRemove(sessionId, out PendingShopPurchase? pending))
        {
            return;
        }

        PurgeDetachedShopPurchases();
        _detachedShopPurchases[sessionId] = new DetachedShopPurchase(pending, DateTimeOffset.UtcNow);
        _log.Info($"[PersonalShop] purchase order detached into reconciliation session={sessionId} "
            + $"owner={pending.OwnerName} slot={pending.ShopSlot} price={pending.Price} "
            + "(EXDS decision still unknown; next EXDS frame journals it)");

        while (_detachedShopPurchases.Count > MaxDetachedShopPurchases)
        {
            int oldestKey = -1;
            DateTimeOffset oldest = DateTimeOffset.MaxValue;
            foreach ((int key, DetachedShopPurchase value) in _detachedShopPurchases)
            {
                if (value.DetachedUtc < oldest)
                {
                    oldest = value.DetachedUtc;
                    oldestKey = key;
                }
            }

            if (oldestKey < 0 || !_detachedShopPurchases.TryRemove(oldestKey, out DetachedShopPurchase? evicted))
            {
                break;
            }

            JournalDetachedPurchase(evicted, "detached purchase evicted before EXDS decision (session slot reused)");
        }
    }

    /// <summary>超过 TTL 的孤儿单落对账日志后释放（不静默丢）。</summary>
    private void PurgeDetachedShopPurchases()
    {
        if (_detachedShopPurchases.IsEmpty)
        {
            return;
        }

        DateTimeOffset deadline = DateTimeOffset.UtcNow - DetachedShopPurchaseTtl;
        foreach ((int key, DetachedShopPurchase value) in _detachedShopPurchases)
        {
            if (value.DetachedUtc > deadline)
            {
                continue;
            }

            if (_detachedShopPurchases.TryRemove(key, out DetachedShopPurchase? expired))
            {
                JournalDetachedPurchase(expired, "detached purchase expired before EXDS decision");
            }
        }
    }

    private void JournalDetachedPurchase(DetachedShopPurchase detached, string reason)
    {
        PersistShopPurchaseRecovery(detached.Pending, ReadOnlySpan<byte>.Empty, reason);
        _log.Warn($"[PersonalShop] detached purchase journalled session={detached.Pending.Session.Id} "
            + $"token={detached.Pending.SessionToken} owner={detached.Pending.OwnerName} reason={reason}");
    }

    /// <summary>
    /// 解析一次 EXDS 回包对应的单子：活会话优先（同一 <c>session.Id</c> 且 <c>SessionToken</c> 相同），
    /// 否则回落到孤儿单（回包只带 session.Id，故会话槽复用后必须靠孤儿表区分）。
    /// </summary>
    private bool TryResolveShopPurchase(int sessionId, out PendingShopPurchase pending, out bool detached)
    {
        detached = false;
        if (_pendingShopPurchases.TryGetValue(sessionId, out PendingShopPurchase? live))
        {
            pending = live;
            return true;
        }

        if (_detachedShopPurchases.TryGetValue(sessionId, out DetachedShopPurchase? orphan))
        {
            pending = orphan.Pending;
            detached = true;
            return true;
        }

        pending = null!;
        return false;
    }

    private void CompleteDetachedShopPurchase(int sessionId, PendingShopPurchase pending, string reason)
    {
        if (_detachedShopPurchases.TryRemove(sessionId, out DetachedShopPurchase? orphan)
            && (!ReferenceEquals(orphan.Pending, pending) || orphan.Pending.SessionToken != pending.SessionToken))
        {
            _detachedShopPurchases.TryAdd(sessionId, orphan);
            return;
        }

        _log.Info($"[PersonalShop] detached purchase reconciled session={sessionId} reason={reason}");
    }

    private bool TryHandleExShopPurchaseClient(ClientSession session, ReadOnlySpan<byte> clientFrame)
    {
        if (clientFrame.Length < 5 || clientFrame[2] != ExDataServerOuterProtocol.ClientShopHead
            || clientFrame[4] != 5)
            return false;

        lock (session.ActionSync)
        {
            if (!TryGetShopIdentity(session, out long characterIndex)
                || session.Inventory is null || session.Attributes is null)
            {
                _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: trusted buyer identity or inventory is not ready");
                return true;
            }

            // sub_1402787C0 reads seller name@9 and shelf slot@20. It compares all
            // three echoed prices@111/115/119 and the item count@32 with server shelf data.
            if (clientFrame.Length < 123)
            {
                _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: native purchase request is shorter than 123 bytes");
                return true;
            }

            string ownerName = GameProtocol.ReadFixedString(clientFrame.Slice(9, 11));
            int shopSlot = clientFrame[20];
            if (string.IsNullOrWhiteSpace(ownerName) || shopSlot >= 20
                || !_exShopSnapshots.TryGetShelfInfo(ownerName, out bool open, out byte payType, out bool directBotRoute)
                || !open
                || !_exShopSnapshots.TryGetRecord(ownerName, shopSlot, out byte[] shelfBlock)
                || shelfBlock.Length != 800
                || BinaryPrimitives.ReadUInt32LittleEndian(shelfBlock) != shopSlot)
            {
                _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: owner shelf is absent or closed");
                return true;
            }

            uint price = BinaryPrimitives.ReadUInt32LittleEndian(shelfBlock.AsSpan(132, 4));
            uint jewelOfChaosPrice = BinaryPrimitives.ReadUInt32LittleEndian(shelfBlock.AsSpan(136, 4));
            uint jewelOfBlessPrice = BinaryPrimitives.ReadUInt32LittleEndian(shelfBlock.AsSpan(140, 4));
            // EX30-02: pay types follow the native buyer-side table (sub_1402787C0:429-443 and
            // the seller credit switch sub_14027C0E0:357-387): 0 = Zen, 1 = WCoinC, 2 = WCoinP,
            // 3 = GoblinPoint, 4 = Ruud. The jewel "prices" (次价) are physical jewel COUNTS
            // (Chaos 7181 / Bless 7182): sub_1402787C0:445-453 counts the buyer's stock through
            // sub_1402756A0 and rejects with client status 2 on any shortfall, exactly like the
            // Zen/Ruud balance gates above.
            if (payType > 4 || price == 0 || price > int.MaxValue)
            {
                _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: pay type {payType} is not enabled");
                return true;
            }

            // Seller jewel credit split (sub_1402787C0:459-491): the Zen commission applies to
            // the jewel counts too, and the credit is split into (loose remainder, full stacks)
            // per stack size; the pairs ride U4 Raw72 to the seller's GS (sub_140275B20 there).
            uint chaosCreditLoose = 0, chaosCreditStacks = 0, blessCreditLoose = 0, blessCreditStacks = 0;
            if (jewelOfChaosPrice > 0 || jewelOfBlessPrice > 0)
            {
                uint chaosStock = CountShopJewels(session, JewelOfChaosIndex);
                uint blessStock = CountShopJewels(session, JewelOfBlessIndex);
                if (jewelOfChaosPrice > chaosStock || jewelOfBlessPrice > blessStock)
                {
                    _log.Info($"[PersonalShop] CG/05 rejected for {NameOf(session)}: jewel stock is below the cached shelf price "
                        + $"(chaos need {jewelOfChaosPrice} have {chaosStock}, bless need {jewelOfBlessPrice} have {blessStock})");
                    _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(2), marker: 0xC4);
                    return true;
                }

                (chaosCreditLoose, chaosCreditStacks) = SplitShopJewelCredit(jewelOfChaosPrice, JewelOfChaosIndex);
                (blessCreditLoose, blessCreditStacks) = SplitShopJewelCredit(jewelOfBlessPrice, JewelOfBlessIndex);
            }

            if (BinaryPrimitives.ReadUInt32LittleEndian(clientFrame.Slice(111, 4)) != price
                || BinaryPrimitives.ReadUInt32LittleEndian(clientFrame.Slice(115, 4)) != jewelOfChaosPrice
                || BinaryPrimitives.ReadUInt32LittleEndian(clientFrame.Slice(119, 4)) != jewelOfBlessPrice)
            {
                _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: client price echo does not match the cached shelf");
                _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(3), marker: 0xC4);
                return true;
            }

            int itemCount = 0;
            var itemRecords = new List<byte[]>(5);
            for (int i = 0; i < 5; i++)
            {
                ReadOnlySpan<byte> encoded = shelfBlock.AsSpan(4 + 25 * i, 25);
                if (ItemRecordDecoder.IsEmptyRecord(encoded)) continue;
                ushort itemIndex = ItemRecordDecoder.DecodeItemIndex(encoded);
                if (itemIndex > ItemRecordDecoder.ItemIndexMax || !_itemTable.TryGetSize(itemIndex, out _, out _))
                {
                    _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: cached shelf item index {itemIndex} is unsupported (tableHit={_itemTable.TryGetSize(itemIndex, out _, out _)})");
                    return true;
                }
                var decoded = ItemSlot.CreateCleared();
                if (!ItemRecordDecoder.DecodeInto(decoded, encoded)
                    || !clientFrame.Slice(36 + 15 * i, 15).SequenceEqual(decoded.EncodeAppearance15()))
                {
                    _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: item appearance echo does not match the cached shelf");
                    _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(3), marker: 0xC4);
                    return true;
                }
                itemRecords.Add(encoded.ToArray());
                itemCount++;
            }

            if (itemCount == 0 || BinaryPrimitives.ReadInt32LittleEndian(clientFrame.Slice(32, 4)) != itemCount)
            {
                _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: item count does not match the cached shelf");
                _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(3), marker: 0xC4);
                return true;
            }

            // Native sub_1402787C0:430-443 pre-checks only the currencies that live on the GS
            // object itself: Zen (+216) for pay type 0 and Ruud (+224) for pay type 4. Wallet
            // pay types 1..3 are validated by EXDS against CashShopData (now with a reserve-time
            // debit), so there is deliberately no local balance check here.
            if (payType == 0 && session.Money < price)
            {
                _log.Info($"[PersonalShop] CG/05 rejected for {NameOf(session)}: Zen balance is below cached price");
                _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(2), marker: 0xC4);
                return true;
            }
            if (payType == 4 && (session.Attributes is null || session.Attributes.RuudMoney < price))
            {
                _log.Info($"[PersonalShop] CG/05 rejected for {NameOf(session)}: Ruud balance is below cached price");
                _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(2), marker: 0xC4);
                return true;
            }

            uint netPrice = CalculateShopNetZen(price, _config.PersonalShopMoneyCommisionRate);
            var pending = new PendingShopPurchase(
                session,
                session.SessionToken,
                session.AccountId!,
                session.CharacterName!,
                session.JoinAccountIndex,
                characterIndex,
                ownerName,
                shopSlot,
                price,
                netPrice,
                payType,
                shelfBlock,
                clientFrame.Slice(5, Math.Min(4, clientFrame.Length - 5)).ToArray(),
                BotRoute: directBotRoute);

            // EX29-02：活动请求按 session.Id + SessionToken 隔离。槽号复用时留下的**旧 token**
            // 条目属于上一个会话实体，不得把当前会话挡成 busy —— 先把它摘到孤儿表再登记本次请求。
            if (_pendingShopPurchases.TryGetValue(session.Id, out PendingShopPurchase? previous)
                && previous.SessionToken != session.SessionToken)
            {
                if (_pendingShopPurchases.TryRemove(new KeyValuePair<int, PendingShopPurchase>(session.Id, previous)))
                {
                    _detachedShopPurchases[session.Id] = new DetachedShopPurchase(previous, DateTimeOffset.UtcNow);
                    _log.Info($"[PersonalShop] stale purchase order detached before reuse session={session.Id} "
                        + $"oldToken={previous.SessionToken} newToken={session.SessionToken}");
                }
            }

            if (!_pendingShopPurchases.TryAdd(session.Id, pending))
            {
                _log.Warn($"[PersonalShop] CG/05 withheld for {NameOf(session)}: another purchase is awaiting EXDS");
                _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(6), marker: 0xC4);
                return true;
            }

            // sub_1402787C0's route branch: node+136 != 0 (bot shop) sends the 208B 0x7C/20
            // full-detail uplink instead of U4/04 — EXDS's sub_14001BF50 then gates the wallet
            // (WCoinC quirk), books the GremoryCase items and answers with the "_System_" D6.
            byte[] upstream = directBotRoute
                ? BuildShopBotBuyU6(
                    session.AccountId!, session.CharacterName!, session.JoinAccountIndex,
                    characterIndex, (uint)session.Id, ownerName, payType, shelfBlock)
                : BuildShopBuyU4(
                    session.AccountId!, session.CharacterName!, session.JoinAccountIndex, characterIndex,
                    (uint)session.Id, ownerName, shopSlot, netPrice,
                    chaosCreditLoose, chaosCreditStacks, blessCreditLoose, blessCreditStacks);
            if (!SendExUplink(upstream))
            {
                _pendingShopPurchases.TryRemove(new KeyValuePair<int, PendingShopPurchase>(session.Id, pending));
                return true;
            }
            Interlocked.Increment(ref _exShopUplinks);
            return true;
        }
    }

    private bool HandleExShopPurchaseReply(ExDataServerOuterProtocol.Reply reply)
    {
        if (reply.Head != ExDataServerOuterProtocol.HeadShop) return false;
        if (reply.Sub == 4) return HandleExShopBuyReject(reply.Raw);
        if (reply.Sub == 6) return HandleExShopSettlementAnswer(reply.Raw);
        return false;
    }

    private bool HandleExShopBuyReject(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != 32) return true;
        int sessionId = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(24, 4));
        if (!TryResolveShopPurchase(sessionId, out PendingShopPurchase pending, out bool detached))
            return true;

        if (detached)
        {
            PersistShopPurchaseRecovery(pending, raw,
                "EXDS rejected the purchase after the buyer session slot was released");
            CompleteDetachedShopPurchase(sessionId, pending, "D4 rejection journalled");
            return true;
        }

        ClientSession session = pending.Session;

        lock (session.ActionSync)
        {
            if (pending.SessionToken != session.SessionToken
                || !IsShopBuyerIdentity(session, raw, accountOffset: 5, accountIndexOffset: 16, nameOffset: null))
                return true;
            if (!_pendingShopPurchases.TryRemove(new KeyValuePair<int, PendingShopPurchase>(session.Id, pending)))
                return true;

            byte status = raw[28] switch
            {
                7 or 8 or 0x0F => 2,
                9 or 0x0A or 0x0B => 6,
                _ => 3,
            };
            if (!session.IsClosing)
                _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(status), marker: 0xC4);
        }
        return true;
    }

    private bool HandleExShopSettlementAnswer(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != 864) return true;
        int sessionId = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(36, 4));
        if (!TryResolveShopPurchase(sessionId, out PendingShopPurchase pending, out bool detached))
            return true;

        if (detached)
        {
            // 会话槽已释放：没有活的买家状态可以安全扣款，回包本身是唯一凭据 ⇒ 落对账日志，
            // 不重试、不静默丢弃（EX29-02）。
            PersistShopPurchaseRecovery(pending, raw,
                "EXDS decision arrived after the buyer session slot was released; debit requires manual reconciliation");
            CompleteDetachedShopPurchase(sessionId, pending, "D6 journalled for reconciliation");
            return true;
        }

        ClientSession session = pending.Session;

        lock (session.ActionSync)
        {
            if (pending.SessionToken != session.SessionToken
                || !IsShopBuyerIdentity(session, raw, accountOffset: 5, accountIndexOffset: 16, nameOffset: 24)
                || pending.Account != session.AccountId
                || pending.BuyerName != session.CharacterName
                || BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(36, 4)) != (uint)session.Id
                || GameProtocol.ReadFixedString(raw.Slice(52, 11)) != pending.OwnerName)
                return true;

            if (raw[40] != 0)
            {
                _pendingShopPurchases.TryRemove(new KeyValuePair<int, PendingShopPurchase>(session.Id, pending));
                byte status = raw[40] switch
                {
                    1 or 2 or 3 or 4 or 5 or 6 or 8 => 3,
                    7 => 6,
                    _ => 3,
                };
                if (!session.IsClosing)
                    _ = SendToClientAsync(session, BuildShopPurchaseClientStatus(status), marker: 0xC4);
                return true;
            }

            // The authoritative 800B block is returned after EXDS accepts the sale.
            // The native assigns new Pentagram indexes during delivery, so compare all
            // invariant bytes and validate only the documented extension/index rewrites.
            // The jewel price dwords at +136/+140 are legitimate for jewel sales;
            // IsSettledShopBlockMatch byte-compares them against the cached shelf, so the
            // hard zero checks from the Zen-only era are gone. The bot leg (14001BF50:149-170,
            // 277-290) echoes the 144B record at [64..208) with no 800B block and no D5 leg;
            // its [41..52) = "_System_" and [52..63) = the bot seller name already pass the
            // identity checks above.
            bool blockMatches = pending.BotRoute
                ? raw.Length >= 208 && raw.Slice(64, 144).SequenceEqual(pending.ShelfBlock.AsSpan(0, 144))
                : IsSettledShopBlockMatch(pending.ShelfBlock, raw.Slice(64, 800))
                    && BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(64 + 132, 4)) == pending.Price;
            if (pending.PayType > 4 || session.Inventory is null || session.Attributes is null
                || (pending.PayType == 0 && session.Money < pending.Price)
                || (pending.PayType == 4 && session.Attributes.RuudMoney < pending.Price)
                || !blockMatches)
            {
                const string reason = "EXDS returned D6 success, but buyer state or authoritative shelf block did not match; debit was withheld and no retry was attempted";
                PersistShopPurchaseRecovery(pending, raw, reason);
                _log.Warn($"[PersonalShop] {reason}; reservation remains active for {NameOf(session)} until disconnect/reconciliation");
                return true;
            }

            // The jewel counts were reserved at CG/05 (sub_1402756A0) and client inventory
            // mutations are suppressed while a purchase is pending, so a shortfall here can
            // only mean external drift: keep the withhold semantics (pending retained, recovery
            // journal, no retry) instead of partially consuming.
            uint chaosDebit = BinaryPrimitives.ReadUInt32LittleEndian(pending.ShelfBlock.AsSpan(136, 4));
            uint blessDebit = BinaryPrimitives.ReadUInt32LittleEndian(pending.ShelfBlock.AsSpan(140, 4));
            if ((chaosDebit > 0 && CountShopJewels(session, JewelOfChaosIndex) < chaosDebit)
                || (blessDebit > 0 && CountShopJewels(session, JewelOfBlessIndex) < blessDebit))
            {
                const string jewelReason = "EXDS returned D6 success, but the buyer no longer holds the reserved jewels; debit was withheld and no retry was attempted";
                PersistShopPurchaseRecovery(pending, raw, jewelReason);
                _log.Warn($"[PersonalShop] {jewelReason}");
                return true;
            }

            if (!_pendingShopPurchases.TryRemove(new KeyValuePair<int, PendingShopPurchase>(session.Id, pending)))
                return true;

            // Buyer debit by pay type (EX30-02). Zen stays on the session money mirror; Ruud
            // follows the native obj+224 wallet and is persisted through the dedicated DS 0xEA leg. Wallet pay types 1/2/3 were
            // already debited by EXDS inside the settlement gate; touching CashShopData from
            // the GS here would double-charge, so nothing local remains to do.
            if (pending.PayType == 0)
            {
                session.Money -= pending.Price;
                session.Attributes.Money = session.Money;
                if (!session.IsClosing)
                    _ = SendToClientAsync(session, QuestProtocol.BuildMoneyUpdateFrame((uint)session.Money));
                SaveShopPurchaseCharacter(session, "personal-shop-buy");
            }
            else if (pending.PayType == 4)
            {
                session.Attributes.RuudMoney -= pending.Price;
                if (!session.IsClosing)
                    _ = SendToClientAsync(session, GmCommandProtocol.BuildRuudFrame(session.Attributes.RuudMoney, checked(-(int)pending.Price)));
                SaveCharacter(session, "personal-shop-ruud-buy");
                _log.Info($"[PersonalShop] Ruud debit applied for {NameOf(session)}: -{pending.Price} (remaining {session.Attributes.RuudMoney}); "
                    + "dedicated DS 0xEA wallet save submitted or queued");
            }

            // Buyer jewel debit on success (native D6 consumer): the counts reserved at CG/05
            // leave the buyer's inventory here, after the pending order is retired.
            if (chaosDebit > 0) _ = TryDebitShopJewels(session, JewelOfChaosIndex, chaosDebit);
            if (blessDebit > 0) _ = TryDebitShopJewels(session, JewelOfBlessIndex, blessDebit);

            // Native D6 consumer refreshes the seller's shop list. The D8/10 cache
            // broadcast is asynchronous; only send a refresh once that invalidation landed.
            // ★ G-55④：与普通列表同一条 0xC4 信封（见 GameServerHost.Shop.cs 的
            //   PersonalShopEnvelopeMarker 注释）。此前这里漏传 marker ⇒ 缓存失效时的
            //   购后刷新以裸 C1 发 649B，长列表被长度字节饱和截断。
            if (!_exShopSnapshots.TryGetRecord(pending.OwnerName, pending.ShopSlot, out _)
                && session.CharacterName is not null)
            {
                byte[] shelf = _exShopSnapshots.BuildShelf(
                    pending.OwnerName, session.CharacterName, pending.ClientEcho);
                LastShelfRefreshMarkerForTest = PersonalShopEnvelopeMarker;
                _ = SendToClientAsync(session, shelf, PersonalShopEnvelopeMarker);
            }
        }
        return true;
    }

    private bool HandleExShopPurchaseOrder(ExDataServerOuterProtocol.Reply reply)
    {
        if (reply.Head != ExDataServerOuterProtocol.HeadShop || reply.Sub != 5) return false;
        ReadOnlySpan<byte> raw = reply.Raw;
        if (raw.Length != 120) return true;

        int ownerSessionId = BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(36, 2));
        if (_clientListener?.TryGetSession(ownerSessionId, out ClientSession? owner) != true || owner is null)
            return true;

        lock (owner.ActionSync)
        {
            if (!TryGetShopIdentity(owner, out _)
                || owner.AccountId != GameProtocol.ReadFixedString(raw.Slice(5, 11))
                || owner.CharacterName != GameProtocol.ReadFixedString(raw.Slice(24, 11)))
            {
                SendShopSettlementFailure(raw, 1);
                return true;
            }

            string buyerAccount = GameProtocol.ReadFixedString(raw.Slice(40, 11));
            string buyerName = GameProtocol.ReadFixedString(raw.Slice(51, 11));
            long buyerAccountIndex = BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(64, 8));
            long buyerCharacterIndex = BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(72, 8));
            uint buyerSessionId = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(80, 4));
            int buyerServerSlot = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(84, 4));
            int shopSlot = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(88, 4));
            long netPriceField = BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(92, 8));
            string orderKey = BuildCompletedShopOrderKey(
                owner.CharacterName ?? string.Empty, shopSlot, buyerAccount, buyerName,
                buyerSessionId, buyerAccountIndex, buyerCharacterIndex);

            // D5 is a push with no ack. EXDS can replay a queued frame before its
            // D8 cache update reaches GS, so remember completed identity/slot pairs.
            if (_completedShopOrderKeys.ContainsKey(orderKey)) return true;

            if (string.IsNullOrWhiteSpace(buyerAccount) || string.IsNullOrWhiteSpace(buyerName)
                || buyerAccountIndex < 0 || buyerCharacterIndex < 0 || buyerSessionId >= 26000
                || buyerServerSlot is < 0 or >= 26000 || (uint)shopSlot >= 20)
            {
                _log.Warn($"[PersonalShop] D5/05 purchase order rejected for {NameOf(owner)}: seller identity or cached Zen shelf is invalid");
                SendShopSettlementFailure(raw, 1);
                return true;
            }

            if (!_exShopSnapshots.TryGetShelfInfo(owner.CharacterName!, out bool open, out byte payType, out _)
                || !open)
            {
                SendShopSettlementFailure(raw, 2);
                return true;
            }
            // Native sub_14027C0E0 credits the seller by SellType (0 Zen, 1 WCoinC, 2 WCoinP,
            // 3 GoblinPoint, 4 Ruud) and logs "error SellType Unk" for anything else. EX30-02:
            // wallet currencies are credited by EXDS inside the settlement gate, so this GS
            // only moves the currencies it owns locally (Zen 0, Ruud 4).
            if (payType > 4)
            {
                _log.Warn($"[PersonalShop] D5/05 purchase order rejected for {NameOf(owner)}: error SellType Unk:{payType}");
                SendShopSettlementFailure(raw, 7);
                return true;
            }
            if (!_exShopSnapshots.TryGetRecord(owner.CharacterName!, shopSlot, out byte[] shelfBlock)
                || shelfBlock.Length != 800
                || BinaryPrimitives.ReadUInt32LittleEndian(shelfBlock) != (uint)shopSlot)
            {
                SendShopSettlementFailure(raw, 4);
                return true;
            }

            uint price = BinaryPrimitives.ReadUInt32LittleEndian(shelfBlock.AsSpan(132, 4));
            uint expectedNet = CalculateShopNetZen(price, _config.PersonalShopMoneyCommisionRate);
            const long nativeMoneyMax = 2_000_000_000L;
            // [100..116] carries the seller jewel credit split EXDS forwards from U4 Raw72
            // (chaos loose/stacks, bless loose/stacks); sub_14027C0E0:398-399 feeds the two
            // pairs to sub_140275B20 after the currency credit. The old "expectedNet echo at
            // [100..104] plus zero tail" reading was the Zen-only approximation of these fields.
            uint chaosCreditLoose = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(100, 4));
            uint chaosCreditStacks = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(104, 4));
            uint blessCreditLoose = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(108, 4));
            uint blessCreditStacks = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(112, 4));
            if (price == 0 || price > nativeMoneyMax
                || netPriceField != expectedNet)
            {
                _log.Warn($"[PersonalShop] D5/05 purchase order rejected for {NameOf(owner)}: price or Zen ceiling is unsupported");
                SendShopSettlementFailure(raw, 7);
                return true;
            }
            // Native outer gate (sub_14027C0E0:185-188): the 2e9 Zen cap is only consulted for
            // SellType 0; wallet and Ruud settlements skip it.
            if (payType == 0
                && (owner.Money < 0 || owner.Money > nativeMoneyMax
                    || expectedNet > nativeMoneyMax - owner.Money))
            {
                _log.Info($"[PersonalShop] D5/05 purchase order rejected for {NameOf(owner)}: seller Zen would exceed native cap {nativeMoneyMax}");
                SendShopSettlementFailure(raw, 7);
                return true;
            }

            // Native owner busy bit (+1397): claim this exact cached 800B image
            // before queuing either uplink, so D8 races and duplicate D5 cannot pay twice.
            if (!_exShopSnapshots.ConsumeSlot(owner.CharacterName!, shopSlot, shelfBlock))
            {
                SendShopSettlementFailure(raw, 5);
                return true;
            }
            if (!_completedShopOrderKeys.TryAdd(orderKey, 0)) return true;

            byte[] release = BuildShopSlotReleaseU7(owner.AccountId!, owner.CharacterName!, ownerSessionId, shopSlot);
            byte[] settle = BuildShopSettlementU5(
                buyerAccount, buyerName, buyerSessionId, buyerAccountIndex, buyerCharacterIndex,
                owner.AccountId!, owner.CharacterName!, buyerServerSlot, shopSlot, switchByte: 0);

            // Native order is U7 slot withdrawal, local seller update, then U5 buyer
            // settlement. Restore only when the first frame was not queued; after U7
            // succeeds the remote slot may already be gone and must not be resurrected.
            if (!SendExUplink(release))
            {
                _completedShopOrderKeys.TryRemove(orderKey, out _);
                _ = _exShopSnapshots.RestoreSlot(owner.CharacterName!, shopSlot, shelfBlock);
                return true;
            }
            Interlocked.Increment(ref _exShopUplinks);

            // Seller credit by SellType, mirroring sub_14027C0E0's switch at :357-387. Zen
            // (0) credits the money mirror with the money-update frame; Ruud (4) credits
            // obj+224 with the native 2e9 clamp and the C1 10 D0 F1 frame; wallet currencies
            // (1/2/3) are credited by EXDS at settlement time, so the GS stays hands-off.
            if (payType == 0)
            {
                owner.Money += expectedNet;
                if (owner.Attributes is not null) owner.Attributes.Money = owner.Money;
                _ = SendToClientAsync(owner, QuestProtocol.BuildMoneyUpdateFrame((uint)owner.Money));
            }
            else if (payType == 4)
            {
                if (owner.Attributes is not null)
                {
                    owner.Attributes.RuudMoney = Math.Min(owner.Attributes.RuudMoney + expectedNet, nativeMoneyMax);
                    _ = SendToClientAsync(owner, GmCommandProtocol.BuildRuudFrame(owner.Attributes.RuudMoney, checked((int)expectedNet)));
                }
                _log.Info($"[PersonalShop] Ruud seller credit applied for {NameOf(owner)}: +{expectedNet} (payType 4)");
            }

            // sub_14027C0E0:398-399 - credit the seller's physical jewels after the currency
            // credit, before the post-sale save/notice.
            if (chaosCreditLoose > 0 || chaosCreditStacks > 0)
                GrantShopJewels(owner, JewelOfChaosIndex, chaosCreditLoose, chaosCreditStacks);
            if (blessCreditLoose > 0 || blessCreditStacks > 0)
                GrantShopJewels(owner, JewelOfBlessIndex, blessCreditLoose, blessCreditStacks);

            if (payType == 4)
                SaveCharacter(owner, "personal-shop-ruud-sale");
            else
                SaveShopPurchaseCharacter(owner, "personal-shop-sale");

            bool remainingOpen = false;
            for (int slot = 0; slot < 20 && !remainingOpen; slot++)
                remainingOpen = _exShopSnapshots.TryGetRecord(owner.CharacterName!, slot, out _);
            _ = SendToClientAsync(owner,
                BuildShopPurchaseClientNotice(buyerName, shopSlot, remainingOpen), marker: 0xC4);

            if (TryBuildShopProfileForEvent(owner, branch: 0, out byte[] profile)
                && SendExUplink(profile))
                Interlocked.Increment(ref _exShopUplinks);

            if (SendExUplink(settle)) Interlocked.Increment(ref _exShopUplinks);
            else
                _log.Warn($"[PersonalShop] U7/10 was queued but U5/05 failed for {NameOf(owner)}; seller proceeds were credited while buyer settlement remains uncertain");
        }
        return true;
    }

    /// <summary>Correlate a persisted EXDS GremoryCase push through its pending purchase echo.</summary>
    internal bool HandleExShopGremoryCasePush(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != 72 || raw[0] != 0xC2 || raw[3] != ExDataServerOuterProtocol.HeadShop || raw[4] != 0x50)
            return true;
        uint echo = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(8, 4));
        if (echo >= 26000 || !TryResolveShopPurchase((int)echo, out PendingShopPurchase pending, out bool detached)
            || pending.Session.Id != (int)echo || pending.SessionToken != pending.Session.SessionToken
            || raw[12] != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(16, 2)) != 4
            || !IsPendingShopItem(pending.ShelfBlock, raw.Slice(19, 25)))
        {
            _log.Warn($"[PersonalShop] D9/50 Gremory push withheld: no matching purchase for echo {echo}");
            return true;
        }

        if (detached)
        {
            // 买家已断线：GremoryCase 已由 EXDS 落库，客户端通知无处可送 ⇒ 只留对账痕迹。
            _log.Warn($"[PersonalShop] D9/50 Gremory push has no live buyer (session {echo} slot released); "
                + "item stays in GremoryCase and the order is journalled");
            return true;
        }

        ClientSession buyer = pending.Session;
        if (!buyer.IsClosing && buyer.State == SessionState.InGame && buyer.CanActInGame())
        {
            _ = SendToClientAsync(buyer, BuildShopGremoryClientNotice(raw));
        }
        // EXDS wrote GremoryCase before this notification. Preserve its original
        // client-facing C1 34 4F 01 projection; the item remains in GremoryCase.
        return true;
    }

    private static bool IsPendingShopItem(ReadOnlySpan<byte> shelfBlock, ReadOnlySpan<byte> deliveredItem)
    {
        if (shelfBlock.Length != 800 || deliveredItem.Length != 25) return false;
        for (int slot = 0; slot < 5; slot++)
        {
            ReadOnlySpan<byte> source = shelfBlock.Slice(4 + 25 * slot, 25);
            if (ItemRecordDecoder.IsEmptyRecord(source)) continue;
            bool equal = true;
            for (int offset = 0; offset < 25; offset++)
            {
                if (offset is >= 15 and <= 19)
                {
                    int jewel = offset - 15;
                    byte extensionIndex = shelfBlock[144 + 90 * slot + 18 * jewel + 1];
                    if (extensionIndex != 0xFF && deliveredItem[offset] <= 0xFE) continue;
                }
                if (source[offset] != deliveredItem[offset]) { equal = false; break; }
            }
            if (equal) return true;
        }
        return false;
    }

    internal static byte[] BuildShopGremoryClientNotice(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != 72) throw new ArgumentException("D9/50 frame must be 72 bytes.", nameof(raw));
        return BuildShopGremoryAddNotice(
            raw[16], raw[17], raw[18], raw.Slice(19, 25),
            BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(48, 4)),
            BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(64, 8)));
    }

    /// <summary>sub_14030CB90 common Gremory item notice builder used by purchase and withdrawal routes.</summary>
    internal static byte[] BuildShopGremoryAddNotice(
        byte storage, byte source, int guid, ReadOnlySpan<byte> item, int auth, long expiry)
    {
        if (item.Length < 25) throw new ArgumentException("Gremory item requires the native 25B record.", nameof(item));
        byte[] frame = new byte[52];
        frame[0] = 0xC1; frame[1] = 52; frame[2] = 0x4F; frame[3] = 1;
        frame[4] = storage; frame[5] = source;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), guid);
        ItemSlot decoded = ItemSlot.CreateCleared();
        if (!ItemRecordDecoder.DecodeInto(decoded, item[..25]))
            throw new ArgumentException("Gremory item record could not be decoded.", nameof(item));
        decoded.EncodeAppearance15().CopyTo(frame.AsSpan(12, 15));
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(28, 4), auth);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(32, 4), unchecked((uint)expiry));
        return frame;
    }

    /// <summary>Called after a fresh complete D8 snapshot; permits a later real relist of the same item.</summary>
    internal void ClearCompletedShopOrders(string owner)
    {
        string prefix = owner + "|";
        foreach (string key in _completedShopOrderKeys.Keys)
            if (key.StartsWith(prefix, StringComparison.Ordinal))
                _completedShopOrderKeys.TryRemove(key, out _);
    }

    internal bool ShopPurchaseHasShelfForTest(string owner, int slot) =>
        _exShopSnapshots.TryGetRecord(owner, slot, out _);

    /// <summary>EX29-02 回归用：该槽是否仍有**活**购买单（同 token）；孤儿单不算。</summary>
    internal bool ShopPurchaseHasPendingForTest(ClientSession session) => IsShopPurchasePending(session);

    /// <summary>EX29-02 回归用：该槽是否有被摘下的孤儿单（会话槽已复用，等待对账）。</summary>
    internal bool ShopPurchaseHasDetachedForTest(int sessionId) => _detachedShopPurchases.ContainsKey(sessionId);

    private static string BuildCompletedShopOrderKey(
        string owner, int slot, string buyerAccount, string buyerName, uint buyerSession,
        long buyerAccountIndex, long buyerCharacterIndex) =>
        $"{owner}|{slot}|{buyerAccount}|{buyerName}|{buyerSession}|{buyerAccountIndex}|{buyerCharacterIndex}";

    private void SendShopSettlementFailure(ReadOnlySpan<byte> raw, byte switchByte)
    {
        if (raw.Length != 120 || switchByte is < 1 or > 7) return;
        uint buyerSession = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(80, 4));
        int buyerServerSlot = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(84, 4));
        long accountIndex = BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(64, 8));
        long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(72, 8));
        int slot = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(88, 4));
        if (buyerSession >= 26000 || buyerServerSlot is < 0 or >= 26000 || slot is < 0 or >= 20
            || accountIndex < 0 || characterIndex < 0) return;
        byte[] reject = BuildShopSettlementU5(
            GameProtocol.ReadFixedString(raw.Slice(40, 11)), GameProtocol.ReadFixedString(raw.Slice(51, 11)),
            buyerSession, accountIndex, characterIndex,
            GameProtocol.ReadFixedString(raw.Slice(5, 11)), GameProtocol.ReadFixedString(raw.Slice(24, 11)),
            buyerServerSlot, slot, switchByte);
        if (SendExUplink(reject)) Interlocked.Increment(ref _exShopUplinks);
    }

    private bool IsCurrentShopBuyer(
        ClientSession session,
        ReadOnlySpan<byte> raw,
        int accountOffset,
        int accountIndexOffset,
        int? nameOffset)
    {
        if (session.IsClosing || !session.CanActInGame()
            || session.AccountId != GameProtocol.ReadFixedString(raw.Slice(accountOffset, 11))
            || session.JoinAccountIndex != BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(accountIndexOffset, 8)))
            return false;
        return nameOffset is null
            || session.CharacterName == GameProtocol.ReadFixedString(raw.Slice(nameOffset.Value, 11));
    }

    private static bool IsShopBuyerIdentity(
        ClientSession session,
        ReadOnlySpan<byte> raw,
        int accountOffset,
        int accountIndexOffset,
        int? nameOffset) =>
        session.AccountId == GameProtocol.ReadFixedString(raw.Slice(accountOffset, 11))
        && session.JoinAccountIndex == BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(accountIndexOffset, 8))
        && (nameOffset is null
            || session.CharacterName == GameProtocol.ReadFixedString(raw.Slice(nameOffset.Value, 11)));

    /// <summary>
    /// D8 registers a pending ordinary action that can mutate inventory or money.
    /// Keep the native-facing reservation until D4/D6 completes; a slot token check
    /// prevents a recycled session ID from inheriting the lock.
    /// </summary>
    internal bool IsShopMutationPending(ClientSession session)
    {
        return IsShopPurchasePending(session) || IsShopRegisterPending(session) || IsShopDeletePending(session);
    }

    private bool IsShopPurchasePending(ClientSession session) =>
        _pendingShopPurchases.TryGetValue(session.Id, out PendingShopPurchase? pending)
        && pending.SessionToken == session.SessionToken;

    /// <summary>Only block client requests that can change inventory/economy or invalidate the selected identity.</summary>
    internal bool TryRejectShopMutationWhilePending(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!IsShopMutationPending(session) || frame.Length <= CgCodeOffset) return false;
        byte code = frame[CgCodeOffset];
        if (IsShopPurchasePending(session)
            && code == ExDataServerOuterProtocol.ClientShopHead && frame.Length > 4 && frame[4] == 5)
            return false; // Let CG/05 return the native busy failure for a duplicate purchase.
        bool mutation = GameProtocol.IsCharacterFamily(frame)
            || ItemFamilyProtocol.IsItemFamilyCode(code)
            || ItemFamilyProtocol.IsItemFamilyD0(code)
            || TradePartyProtocol.IsTradeCode(code)
            || code is WarehouseProtocol.ClientNpcTalk or WarehouseProtocol.ClientClose
            || code is TradePartyProtocol.CgChaosCastleEnter or TradePartyProtocol.CgMapServerMoveAuth
            || code == ExDataServerOuterProtocol.ClientShopHead && frame.Length > 4 && frame[4] is 5 or 8 or 9;
        if (!mutation) return false;
        _log.Info($"[PersonalShop] suppressed client mutation 0x{code:X2} while D8 purchase/register is pending for {NameOf(session)}");
        return true;
    }

    internal static bool IsSettledShopBlockMatch(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after)
    {
        if (before.Length != 800 || after.Length != 800) return false;
        int nextIndex = -1;
        for (int itemIndex = 0; itemIndex < 5; itemIndex++)
        {
            int itemOffset = 4 + 25 * itemIndex;
            for (int jewel = 0; jewel < 5; jewel++)
            {
                int extensionIndexOffset = 144 + 90 * itemIndex + 18 * jewel + 1;
                byte oldIndex = before[extensionIndexOffset];
                byte newIndex = after[extensionIndexOffset];
                byte oldItemIndex = before[itemOffset + 15 + jewel];
                byte newItemIndex = after[itemOffset + 15 + jewel];
                if (oldIndex == 0xFF)
                {
                    if (newIndex != oldIndex || newItemIndex != oldItemIndex) return false;
                    continue;
                }
                if (newIndex == 0xFF || newItemIndex != newIndex) return false;
                if (nextIndex >= 0 && newIndex != unchecked((byte)nextIndex)) return false;
                nextIndex = unchecked(newIndex + 1);
            }
        }

        for (int i = 0; i < before.Length; i++)
        {
            if (i is >= 19 and <= 23 or >= 44 and <= 48 or >= 69 and <= 73
                or >= 94 and <= 98 or >= 119 and <= 123)
                continue;
            bool extensionIndex = false;
            for (int itemIndex = 0; itemIndex < 5 && !extensionIndex; itemIndex++)
                for (int jewel = 0; jewel < 5; jewel++)
                    if (i == 144 + 90 * itemIndex + 18 * jewel + 1)
                    { extensionIndex = true; break; }
            if (!extensionIndex && before[i] != after[i]) return false;
        }
        return true;
    }

    private void SaveShopPurchaseCharacter(ClientSession session, string reason)
    {
        // D6 may arrive just after TCP teardown. The pending request retains the old
        // session object, so persist the authoritative debit after the disconnect save.
        lock (_characterSaveSync)
        {
            if (session.SaveSnapshot is null || session.Attributes is null
                || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName)) return;
            try
            {
                byte[] request = session.SaveSnapshot.BuildRequest(session);
                var key = (session.AccountId, session.CharacterName);
                if (!TrySubmitCharacterSave(key, request))
                {
                    RetainFailedCharacterSave(key, request);
                    _log.Warn($"[CharacterSave] shop purchase debit retained session={session.Id} reason={reason}; DS submission failed");
                    return;
                }
                _log.Info($"[CharacterSave] shop purchase debit submitted session={session.Id}; DB commit unconfirmed (no ACK)");
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or OverflowException or NotSupportedException)
            {
                _log.Warn($"[CharacterSave] shop purchase debit snapshot rejected session={session.Id}: {exception.Message}");
            }
        }
    }

    private void PersistShopPurchaseRecovery(PendingShopPurchase pending, ReadOnlySpan<byte> raw, string reason)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "ShopPurchaseRecovery");
        string path = Path.Combine(directory, $"purchase-{pending.Session.Id}-{pending.SessionToken}.json");
        try
        {
            Directory.CreateDirectory(directory);
            var record = new
            {
                State = "RecoveryRequired",
                SessionId = pending.Session.Id,
                pending.SessionToken,
                pending.Account,
                pending.BuyerName,
                pending.AccountIndex,
                pending.CharacterIndex,
                pending.OwnerName,
                pending.ShopSlot,
                pending.Price,
                pending.NetPrice,
                pending.PayType,
                RecordedUtc = DateTimeOffset.UtcNow,
                Reason = reason,
                ShelfBlockHex = Convert.ToHexString(pending.ShelfBlock),
                D6Hex = Convert.ToHexString(raw),
                AutomaticRetry = false,
            };
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log.Warn($"[PersonalShop] D6 recovery journal write failed for {NameOf(pending.Session)}: {exception.Message}");
        }
    }

    internal bool ShopPurchaseItemTableReadyForTest() => _itemTable.Count > 0;

    internal static uint CalculateShopNetZen(uint price, int taxRate)
    {
        int tax = Math.Clamp(taxRate, 0, 100);
        // sub_1402787C0 uses single-precision multiply/divide and truncation; the
        // offline image's dword_1444D44CC default is zero (RVA 0x44D44CC).
        float net = ((float)(100 - tax) * price) / 100.0f;
        return (uint)Math.Clamp((long)net, 0, int.MaxValue);
    }

    internal static byte[] BuildShopBuyU4(
        string account, string buyerName, long accountIndex, long characterIndex,
        uint buyerSession, string ownerName, int shopSlot, uint netPrice,
        uint chaosCreditLoose = 0, uint chaosCreditStacks = 0,
        uint blessCreditLoose = 0, uint blessCreditStacks = 0)
    {
        byte[] frame = BuildShopC2(88, 0x04);
        GameProtocol.WriteFixedString(frame.AsSpan(5, 11), account);
        GameProtocol.WriteFixedString(frame.AsSpan(16, 11), buyerName);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(28, 4), buyerSession);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(32, 8), accountIndex);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(40, 8), characterIndex);
        GameProtocol.WriteFixedString(frame.AsSpan(48, 11), ownerName);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(60, 4), (uint)shopSlot);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(64, 8), netPrice);
        // [72..88] is the opaque Raw72 tail EXDS forwards verbatim into D5 [100..116]
        // (14001B940:245-266; consumed by sub_14027C0E0:398-399 → sub_140275B20): the seller
        // jewel credit split as (loose remainder, full stacks) per jewel type. Zen-only
        // purchases carry all-zero jewel fields.
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(72, 4), chaosCreditLoose);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(76, 4), chaosCreditStacks);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(80, 4), blessCreditLoose);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(84, 4), blessCreditStacks);
        return frame;
    }

    internal static byte[] BuildShopSettlementU5(
        string buyerAccount, string buyerName, uint buyerSession,
        long buyerAccountIndex, long buyerCharacterIndex,
        string ownerAccount, string ownerName, int buyerServerSlot, int shopSlot, byte switchByte = 0)
    {
        byte[] frame = BuildShopC2(120, 0x05);
        GameProtocol.WriteFixedString(frame.AsSpan(5, 11), buyerAccount);
        GameProtocol.WriteFixedString(frame.AsSpan(16, 11), buyerName);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(28, 4), buyerSession);
        frame[32] = switchByte;
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(40, 8), buyerAccountIndex);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(48, 8), buyerCharacterIndex);
        GameProtocol.WriteFixedString(frame.AsSpan(56, 11), ownerAccount);
        GameProtocol.WriteFixedString(frame.AsSpan(67, 11), ownerName);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(84, 4), buyerServerSlot);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(88, 4), shopSlot);
        return frame;
    }

    /// <summary>
    /// 208B 0x7C/20 机器人商店购买上行（sub_1402787C0 的 node+136 ≠ 0 分支；
    /// EXDS 侧 sub_14001BF50 消费）：[5..16) 买家账号、[16..27) 买家名、[28..32) 会话号
    /// 回显、[32..40) 账号索引、[40..48) 角色索引、[48..59) 卖家机器人名、[59] 支付类型、
    /// [60..204) 货架块前 144B（其 +132 = 主价、+136/+140 = 双宝石价）。
    /// </summary>
    internal static byte[] BuildShopBotBuyU6(
        string account, string buyerName, long accountIndex, long characterIndex,
        uint buyerSession, string sellerName, byte payType, byte[] shelfBlock)
    {
        if (shelfBlock.Length != 800)
            throw new ArgumentException("The bot leg carries the cached 800B shelf block.", nameof(shelfBlock));
        byte[] frame = new byte[208];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), 208);
        frame[3] = ExDataServerOuterProtocol.HeadShop;
        frame[4] = 0x20;
        GameProtocol.WriteFixedString(frame.AsSpan(5, 11), account);
        GameProtocol.WriteFixedString(frame.AsSpan(16, 11), buyerName);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(28, 4), buyerSession);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(32, 8), accountIndex);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(40, 8), characterIndex);
        GameProtocol.WriteFixedString(frame.AsSpan(48, 11), sellerName);
        frame[59] = payType;
        shelfBlock.AsSpan(0, 144).CopyTo(frame.AsSpan(60, 144));
        return frame;
    }

    internal static byte[] BuildShopSlotReleaseU7(string account, string name, int ownerSession, int shopSlot)
    {
        byte[] frame = BuildShopC2(36, 0x10);
        GameProtocol.WriteFixedString(frame.AsSpan(5, 11), account);
        GameProtocol.WriteFixedString(frame.AsSpan(16, 11), name);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(28, 4), (uint)ownerSession);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(32, 4), (uint)shopSlot);
        return frame;
    }

    internal static byte[] BuildShopPurchaseClientStatus(byte status)
    {
        // SendToClientAsync expects canonical C1-shape input before applying C4.
        byte[] frame = new byte[21];
        frame[0] = 0xC1; frame[1] = 21;
        frame[2] = ExDataServerOuterProtocol.ClientShopHead;
        frame[3] = 5;
        frame[4] = status;
        return frame;
    }

    internal static byte[] BuildShopPurchaseClientNotice(string buyerName, int slot, bool shopOpen)
    {
        // Native sub_14027C0E0 builds C4 00 22 7C 0C: status@20, slot@21,
        // remaining-open@22, buyer name@23..33. Convert to canonical C1 shape;
        // the C4 transport wrapper is applied only at SendToClientAsync.
        byte[] frame = new byte[32];
        frame[0] = 0xC1; frame[1] = (byte)frame.Length;
        frame[2] = ExDataServerOuterProtocol.ClientShopHead; frame[3] = 0x0C;
        frame[18] = 1;
        frame[19] = (byte)slot;
        frame[20] = shopOpen ? (byte)1 : (byte)0;
        GameProtocol.WriteFixedString(frame.AsSpan(21, 11), buyerName);
        return frame;
    }

    private static byte[] BuildShopC2(int size, byte sub)
    {
        byte[] frame = new byte[size];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), (ushort)size);
        frame[3] = ExDataServerOuterProtocol.HeadShop;
        frame[4] = sub;
        return frame;
    }

    // ------------------------------------------------------------------
    // 次价（宝石支付）—— 原生 sub_1402756A0（买家清点）/ sub_140275B20（卖家入账）
    // 链路的重写侧。宝石「价格」是物理宝石颗数：Chaos = 7181（14×512+13，原生 type 1）、
    // Bless = 7182（14×512+14，原生 type 2）。
    // ------------------------------------------------------------------

    /// <summary>Jewel of Chaos 主码（原生 <c>sub_1402756A0</c> type 1 = 7181）。</summary>
    internal const ushort JewelOfChaosIndex = 7181;

    /// <summary>Jewel of Bless 主码（原生 type 2 = 7182）。</summary>
    internal const ushort JewelOfBlessIndex = 7182;

    /// <summary>
    /// sub_1402756A0 的清点口径：可堆叠槽（表 ItemOverlap &gt; 0）按 +36 数量计
    /// （(int) 截断，0xF 段同 0x2BFF 上限语义），不可堆叠槽按 1 计；只扫 +6 主码命中的槽。
    /// </summary>
    private uint CountShopJewels(ClientSession session, ushort itemIndex)
    {
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null) return 0;
        bool stackable = _itemTable.Find(itemIndex) is { } entry
            && entry.Index <= ItemTable.ItemIndexMax && entry.ItemOverlap > 0;
        uint total = 0;
        for (int i = 0; i < inventory.Length; i++)
        {
            ItemSlot slot = inventory[i];
            if (slot.IsEmpty || slot.ItemIndex != itemIndex) continue;
            total += stackable ? (uint)Math.Max(0, (int)slot.Durability) : 1u;
        }
        return total;
    }

    /// <summary>
    /// sub_1402787C0:459-491 的卖家信用折减：佣金同样作用于宝石颗数
    /// （(100-tax)×count/100 单精度截断，与 <see cref="CalculateShopNetZen"/> 同式），
    /// 再按表堆叠容量拆成 (松散余数, 整堆数)。
    /// <para>★ 2026-11-03 R229 订正：宝石腿的费率**不是**金币键 —— 原生两条腿各用各的槽：
    /// 金币 = <c>dword_1444D44C8</c> = <c>PersonalShopMoneyCommisionRate</c>（读者 <c>0x14027C2C8</c>，
    /// 部署 1）；宝石 = <c>dword_1444D44CC</c> = <c>PersonalShopJewelCommisionRate</c>
    /// （读者 <c>0x140278DC4</c>，部署 <b>3</b>，公式在 <c>sub_1402787C0:457-458</c> 与 <c>:474-475</c>）。
    /// 本方法此前误用金币率 ⇒ 宝石卖家按 1% 而非 3% 折减，每 100 颗多给 2 颗。</para>
    /// </summary>
    private (uint Loose, uint Stacks) SplitShopJewelCredit(uint required, ushort itemIndex)
    {
        if (required == 0) return (0, 0);

        int stackMax = 0;
        if (_itemTable.Find(itemIndex) is { } entry && entry.Index <= ItemTable.ItemIndexMax)
        {
            stackMax = entry.ItemOverlap;
        }

        return SplitJewelCreditPure(required, _config.PersonalShopJewelCommisionRate, stackMax);
    }

    /// <summary>
    /// 宝石佣金折减的**纯算式**（台架可直接调）：<c>credit = floor((100-tax)×required/100)</c>（单精度），
    /// 再按堆叠上限拆 (松散余数, 整堆数)。<c>tax</c> 必须传**宝石键**
    /// <c>PersonalShopJewelCommisionRate</c>（原生 <c>dword_1444D44CC</c>，部署 3），不是金币键。
    /// </summary>
    internal static (uint Loose, uint Stacks) SplitJewelCreditPure(uint required, int taxPercent, int stackMax)
    {
        if (required == 0) return (0, 0);
        int tax = Math.Clamp(taxPercent, 0, 100);
        float net = ((float)(100 - tax) * required) / 100.0f;
        uint credit = (uint)Math.Clamp((long)net, 0, int.MaxValue);
        if (credit == 0) return (0, 0);
        if (stackMax <= 1) return (credit, 0);
        return (credit % (uint)stackMax, credit / (uint)stackMax);
    }

    /// <summary>
    /// 买家宝石扣减（原生 D6 成功后的逐颗消耗）：逐槽吃 +36 数量，部分消耗回
    /// 8B 数量帧（C1 08 2A），清空则释放格位并回 5B 消耗帧 —— 与背包堆叠合并
    /// （<c>ItemMoveExecutor.TryMergeStack</c>）的出站口径一致。
    /// </summary>
    private bool TryDebitShopJewels(ClientSession session, ushort itemIndex, uint count)
    {
        if (count == 0) return true;
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null) return false;
        if (_itemTable.Find(itemIndex) is not { } entry
            || entry.Index > ItemTable.ItemIndexMax || entry.ItemOverlap <= 0)
        {
            return false; // 非堆叠宝石不走数量语义，交由调用方挂账。
        }

        if (CountShopJewels(session, itemIndex) < count) return false;

        uint remaining = count;
        for (int i = 0; i < inventory.Length && remaining > 0; i++)
        {
            ItemSlot slot = inventory[i];
            if (slot.IsEmpty || slot.ItemIndex != itemIndex) continue;
            int have = (int)slot.Durability;
            if (have <= 0) continue;
            int take = (int)Math.Min(remaining, (uint)have);
            remaining -= (uint)take;
            float left = have - take;
            if (left < 1.0f)
            {
                session.Grid.ReleaseByRecord(i, slot, _itemTable);
                slot.ClearInPlace();
                _ = SendToClientAsync(session, ItemFamilyProtocol.BuildUseSuccess((byte)i));
            }
            else
            {
                slot.Durability = left;
                _ = SendToClientAsync(session, ItemFamilyProtocol.BuildUseConsumePartial((byte)i, (byte)Math.Min(left, 255f)));
            }
        }

        return remaining == 0;
    }

    /// <summary>
    /// 卖家宝石入账（sub_140275B20 的重写侧）：一笔松散数（先并入现有未满堆，
    /// 放不下开新槽）+ 每整堆一笔满堆新槽。出站帧沿用两条既有主路：
    /// 8B 数量帧 / 21B 回执。背包放不下时记 Warn 留痕（原生把该情形交给
    /// sub_14030BC80 内部处理，此处不静默丢账）。
    /// </summary>
    private void GrantShopJewels(ClientSession session, ushort itemIndex, uint loose, uint stacks)
    {
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null) return;
        if (_itemTable.Find(itemIndex) is not { } entry
            || entry.Index > ItemTable.ItemIndexMax || entry.ItemOverlap <= 0)
        {
            _log.Warn($"[PersonalShop] seller jewel credit skipped for {NameOf(session)}: item 0x{itemIndex:X4} is not a stackable table entry");
            return;
        }

        int stackMax = Math.Max(1, entry.ItemOverlap);
        uint left = loose;
        for (int i = 0; i < inventory.Length && left > 0; i++)
        {
            ItemSlot slot = inventory[i];
            if (slot.IsEmpty || slot.ItemIndex != itemIndex) continue;
            float room = stackMax - slot.Durability;
            if (room < 1.0f) continue;
            uint take = Math.Min(left, (uint)Math.Floor(room));
            slot.Durability = slot.Durability + take;
            left -= take;
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildUseConsumePartial((byte)i, (byte)Math.Min(slot.Durability, 255f)));
        }

        while (left > 0)
        {
            uint take = Math.Min(left, (uint)stackMax);
            if (!TryGrantJewelSlot(session, itemIndex, take))
            {
                _log.Warn($"[PersonalShop] seller jewel credit incomplete for {NameOf(session)}: inventory full (item=0x{itemIndex:X4}, {left} loose jewels not granted)");
                return;
            }

            left -= take;
        }

        for (uint i = 0; i < stacks; i++)
        {
            if (!TryGrantJewelSlot(session, itemIndex, (uint)stackMax))
            {
                _log.Warn($"[PersonalShop] seller jewel credit incomplete for {NameOf(session)}: inventory full (item=0x{itemIndex:X4}, granted {i}/{stacks} full stacks)");
                return;
            }
        }
    }

    private bool TryGrantJewelSlot(ClientSession session, ushort itemIndex, uint quantity)
    {
        int slot = session.Grid.TryAllocate(1, 1, session.InventoryLevel);
        if (slot < 0 || session.Inventory is null) return false;
        ItemSlot record = ItemSlot.CreateCleared();
        record.ItemIndex = itemIndex;
        record.Durability = quantity;
        session.Inventory[slot].CopyFrom(record.Raw);
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildBuyReceipt((byte)slot, record.EncodeAppearance15()));
        return true;
    }
}
