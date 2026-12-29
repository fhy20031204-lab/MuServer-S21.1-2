using System.Buffers.Binary;
using MuServer.Protocol;

namespace MuServer.EXDataServer;

/// <summary>
/// The 0x7C family (personal shop / PersonalStore renewal), seven sub codes.
///
/// Every branch is written against the offsets the native handlers read (anchors inline) and
/// reproduces the three quirks that matter for byte-compatibility:
///   - the byte at [4] of an answer is the sub code constant, the verdict sits elsewhere;
///   - a slot that is not in a purchase flow is "empty" when its first dword is &gt;= 0x14
///     (0xFFFFFFFF is the canonical empty value);
///   - 0x7C/0x01 has ONE path that sends no frame at all: a cache node whose status byte is 1
///     (1AC90:319-324).
/// </summary>
internal sealed partial class EXDataServerHost
{
    private const string DefaultShopName = "Sell Item";

    private async ValueTask HandleShopFamilyAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        int subOffset = ExProtocol.SubHeadOffset(frame.Raw[0]);
        byte sub = frame.Raw.Length > subOffset ? frame.Raw[subOffset] : (byte)0xFF;
        switch (sub)
        {
            case 0x00:
                await HandleShopRegisterAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x01:
                await HandleShopDeleteItemAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x02:
                await HandleShopProfileAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x04:
                await HandleShopBuyAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x05:
                await HandleShopSettleAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x10:
                await HandleShopBuyDeleteAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            case 0x20:
                await HandleShopBotBuyAsync(connection, frame, cancellationToken).ConfigureAwait(false);
                break;
            default:
                // FC0:204 - the 0x7C case has no default branch and no log line.
                break;
        }
    }

    // ------------------------------------------------------------------
    // 0x7C/0x00 - register or modify one shop slot (sub_14001A140)
    // ------------------------------------------------------------------

    private async ValueTask HandleShopRegisterAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopRegisterRequest request = ExProtocol.ParseShopRegister(frame.Raw);

        // EX29-01: 1A140 reads the persisted row, rewrites one 144-byte record and writes it back;
        // the same node's blocks are what 0x7C/05 snapshots and resets, so the whole branch runs
        // inside the shop's serial boundary (the native sits in lpCriticalSection__0 as well).
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.Name, cancellationToken).ConfigureAwait(false);
        byte verdict = ShopVerdicts.Ok;
        uint slot = request.SlotNumber;
        byte[]? items = await _repository
            .LoadShopItemsByIndexAsync(request.CharacterIndex, request.AccountIndex, cancellationToken)
            .ConfigureAwait(false);

        if (items is null && request.IsModify == 1)
        {
            verdict = ShopVerdicts.ModifyNoData;
            _log.Info($"[PersonalShop] IsModify Zero data account={request.Account}");
        }
        else if (items is null)
        {
            // 1A140:371-382 - no row yet: INSERT with the hard-coded "Sell Item" shop name and
            // the request's 144-byte record placed at its own display-slot index.
            var fresh = new byte[ShopNode.DbItemsSize];
            fresh.AsSpan().Fill(0xFF);
            if (slot < ShopNode.SlotCount)
            {
                request.Record.AsSpan(0, Math.Min(ShopNode.DbSlotSize, request.Record.Length))
                    .CopyTo(fresh.AsSpan((int)slot * ShopNode.DbSlotSize));
            }

            await _repository
                .InsertShopRowAsync(
                    request.Account,
                    request.Name,
                    DefaultShopName,
                    fresh,
                    request.CharacterIndex,
                    request.AccountIndex,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else if (slot >= ShopNode.SlotCount)
        {
            // Keep the index-keyed SELECT and missing-row verdict above. The native's
            // unchecked slot access cannot be reproduced as a managed out-of-range read.
            _log.Warn($"[PersonalShop] invalid display slot={slot}; existing row unchanged");
        }
        else if (BinaryPrimitives.ReadUInt32LittleEndian(items.AsSpan((int)slot * ShopNode.DbSlotSize, 4)) > ShopNode.SlotCount - 1 || request.IsModify != 0)
        {
            int baseOffset = (int)slot * ShopNode.DbSlotSize;
            if (request.IsModify == 1)
            {
                // 1A140:400-405 - a modify only touches the three price dwords at +132..+143.
                uint value = ReadU32(frame.Raw, 208);
                uint jobValue = ReadU32(frame.Raw, 212);
                uint joSValue = ReadU32(frame.Raw, 216);
                if (baseOffset >= 0 && baseOffset + ShopNode.DbSlotSize <= items.Length)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(items.AsSpan(baseOffset + 132, 4), value);
                    BinaryPrimitives.WriteUInt32LittleEndian(items.AsSpan(baseOffset + 136, 4), jobValue);
                    BinaryPrimitives.WriteUInt32LittleEndian(items.AsSpan(baseOffset + 140, 4), joSValue);
                }
            }
            else if (baseOffset + ShopNode.DbSlotSize <= items.Length)
            {
                request.Record.AsSpan(0, Math.Min(ShopNode.DbSlotSize, request.Record.Length))
                    .CopyTo(items.AsSpan(baseOffset));
            }

            await _repository
                .UpdateShopItemsByIndexAsync(request.CharacterIndex, request.AccountIndex, items, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            // 1A140:437-447 - the slot is already on display and this is not a modify.
            verdict = ShopVerdicts.SlotInUse;
            _log.Info($"[PersonalShop] Item Slot In Used account={request.Account} slot={slot}");
        }

        await SendBareAsync(
            connection,
            ExProtocol.BuildShopRegisterAnswer(request, verdict),
            cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // 0x7C/0x01 - delete one item from a slot (sub_14001AC90)
    // ------------------------------------------------------------------

    private async ValueTask HandleShopDeleteItemAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopDeleteRequest request = ExProtocol.ParseShopDelete(frame.Raw);

        // EX29-01: 1AC90 reads the persisted row and the cache node's SlotInUse bitmap, then
        // rewrites the row. Same boundary as the settlement that owns the block.
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.Name, cancellationToken).ConfigureAwait(false);
        byte[]? items = await _repository
            .LoadShopItemsAsync(request.Account, request.Name, cancellationToken)
            .ConfigureAwait(false);

        if (items is null)
        {
            await SendBareAsync(
                connection,
                ExProtocol.BuildShopDeleteAnswer(request, ShopVerdicts.NoRow),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        // EX-M03: 1AC90 multiplies the raw u32 slot by 144 and reads the display dword there;
        // a wrapped offset reads adjacent memory in the native and still answers "Slot Dont
        // Used", while a truncated negative baseOffset here would throw inside AsSpan and take
        // the whole connection down. Range-check in uint before the int truncation.
        if (request.Slot >= ShopNode.SlotCount)
        {
            _log.Info($"[PersonalShop] Slot Dont Used account={request.Account} slot={request.Slot}");
            await SendBareAsync(
                connection,
                ExProtocol.BuildShopDeleteAnswer(request, ShopVerdicts.SlotNotUsed),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        int baseOffset = (int)request.Slot * ShopNode.DbSlotSize;
        uint displaySlot = baseOffset + 4 <= items.Length
            ? BinaryPrimitives.ReadUInt32LittleEndian(items.AsSpan(baseOffset, 4))
            : uint.MaxValue;
        if (displaySlot > ShopNode.SlotCount - 1)
        {
            _log.Info($"[PersonalShop] Slot Dont Used account={request.Account} slot={request.Slot}");
            await SendBareAsync(
                connection,
                ExProtocol.BuildShopDeleteAnswer(request, ShopVerdicts.SlotNotUsed),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_shopCache.TryGet(request.Name, out ShopNode node))
        {
            // 1AC90:319-324 - status 1 swallows the whole request: no frame, no SQL.
            if (node.Status == 1)
            {
                return;
            }

            // 1AC90:279/325 indexes SlotInUse by the DISPLAY slot (n0x13 = rgbValue[36*raw])
            // just like 0x7C/10 - the raw shelf slot only locates the DB record. Same D1 fix.
            if (node.SlotInUse[(int)displaySlot])
            {
                _log.Info($"[PersonalShop] item slot on buy proc account={request.Account} slot={request.Slot}");
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildShopDeleteAnswer(request, ShopVerdicts.SlotOnBuy),
                    cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        if (baseOffset + ShopNode.DbSlotSize <= items.Length)
        {
            // N-10 fix, 1AC90:329-340 decoded against an int-typed rgbValue: the display dword
            // becomes -1, the 125 bytes of the five 25-byte item records (slot+4..slot+128)
            // become 0xFF, the three padding bytes at +129..+131 are NOT touched (no store in
            // the native - the qword store at element +33 starts at byte 132), and the price
            // dwords at +132..+143 are zeroed.
            items.AsSpan(baseOffset, 4).Fill(0xFF);
            items.AsSpan(baseOffset + 4, ShopNode.ItemSize * 5).Fill(0xFF);
            items.AsSpan(baseOffset + 132, 12).Clear();
        }

        await _repository
            .UpdateShopItemsAsync(request.Account, request.Name, items, cancellationToken)
            .ConfigureAwait(false);
        await SendBareAsync(
            connection,
            ExProtocol.BuildShopDeleteAnswer(request, ShopVerdicts.Deleted),
            cancellationToken).ConfigureAwait(false);

        // EX29-01 cleanup: a successful withdraw retires the shop's gate, so a node rebuilt under
        // the same name starts from a fresh semaphore. Retire only drops the entry when nothing is
        // held or awaited - the delete itself is still inside this lease, so the removal happens on
        // release and the in-flight request can never be split across two gates.
        _shopGates.Retire(request.Name);
    }

    // ------------------------------------------------------------------
    // 0x7C/0x02 - shop profile: name / sell type / pay type (sub_14001B660)
    // ------------------------------------------------------------------

    private async ValueTask HandleShopProfileAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopProfileRequest request = ExProtocol.ParseShopProfile(frame.Raw);

        // EX29-01: branch 1 rebuilds all twenty 800-byte blocks from PersonalShopRenewalList and
        // branch 2 loads the persisted items back into the cached node, so this entry mutates the
        // exact bytes a settlement snapshots and resets. The 40-byte answer and the 0x7C/20 shelf
        // broadcast that reads those blocks stay inside the same lease, like the native, which only
        // leaves lpCriticalSection__0 after building its answer (1CA00:484-485).
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.Name, cancellationToken).ConfigureAwait(false);
        byte verdict = await RunShopProfilePassCoreAsync(request, suppressAnswer: false, cancellationToken)
            .ConfigureAwait(false);
        await SendBareAsync(
            connection,
            ExProtocol.BuildShopProfileAnswer(frame.Raw, verdict),
            cancellationToken).ConfigureAwait(false);
        if (_shopCache.TryGet(request.Name, out ShopNode node))
        {
            await BroadcastShopSnapshotAsync(node, request.Branch, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The shared body of sub_14001B660. Both callers use it:
    ///   - 0x7C/0x02 with a4 = 0: UPDATE ShopName/SellType, answer 40 bytes, broadcast 0x7C/0x20;
    ///   - the outer 0x71 step and the disconnect sweep with a4 = 1 and a synthetic request:
    ///     no UPDATE, no answer, but the 0x7C/0x20 broadcast still happens (1B660:127,144 - the
    ///     suppression covers the SQL and the answer only).
    /// Returns the verdict byte the native stores at [38].
    /// The 0x7C/02 entry above runs this body plus its own answer/broadcast inside one lease; the
    /// two synthetic callers (outer 0x71 offline and the socket teardown sweep) enter through this
    /// gated wrapper, because they rewrite the same cache blocks.
    /// </summary>
    private async ValueTask<byte> RunShopProfilePassAsync(
        byte[] raw,
        bool suppressAnswer,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopProfileRequest request = ExProtocol.ParseShopProfile(raw);
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.Name, cancellationToken).ConfigureAwait(false);
        return await RunShopProfilePassCoreAsync(request, suppressAnswer, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The 1B660 body proper; every caller already holds that shop's lease.</summary>
    private async ValueTask<byte> RunShopProfilePassCoreAsync(
        ExProtocol.ShopProfileRequest request,
        bool suppressAnswer,
        CancellationToken cancellationToken)
    {
        byte verdict = request.Branch switch
        {
            0 => ProbeShopNode(request.Name, connectionSlot: -1, request.Account),
            1 => await RebuildShopNodeAsync(request, cancellationToken).ConfigureAwait(false),
            2 => await EnsureShopRowAsync(request, cancellationToken).ConfigureAwait(false),
            _ => ShopVerdicts.Ok,
        };

        // 1B660:118-129 - the UPDATE runs only when the verdict is neither 17 nor 49.
        if (!suppressAnswer && verdict != ShopVerdicts.NotFound && verdict != ShopVerdicts.RebuildNoRow && verdict != ShopVerdicts.InsertDone)
        {
            await _repository
                .UpdateShopProfileAsync(request.Account, request.Name, request.ShopName, request.SellType, cancellationToken)
                .ConfigureAwait(false);
            // Native 1B660 only updates the database here. It does not write the cached
            // node's title, sell type, or pay type on this path.
        }

        if (suppressAnswer && _shopCache.TryGet(request.Name, out ShopNode broadcastNode))
        {
            await BroadcastShopSnapshotAsync(broadcastNode, request.Branch, cancellationToken).ConfigureAwait(false);
        }

        return verdict;
    }

    /// <summary>
    /// 1B660:109-115 - the branch-0 cache probe: 16 on a hit (status byte cleared), 17 on a miss.
    /// A miss does NOT create a node: the native only ever inserts through branch 1
    /// (sub_140017F30) and branch 2 (sub_140019C90), which is what makes 0x7C/04's "shop closed"
    /// verdict meaningful.
    /// </summary>
    private byte ProbeShopNode(string name, int connectionSlot, string account)
    {
        _ = connectionSlot;
        _ = account;
        if (_shopCache.TryGet(name, out ShopNode node))
        {
            node.Status = 0;
            return ShopVerdicts.Found;
        }

        return ShopVerdicts.NotFound;
    }

    /// <summary>
    /// Branch 1 (sub_140017F30): rebuild the node from PersonalShopRenewalList; 33 when the row
    /// is missing. The native rebuilds the pentagram and wing-core extension data from their
    /// tables after loading the persisted 2880-byte Items blob.
    /// </summary>
    private async ValueTask<byte> RebuildShopNodeAsync(ExProtocol.ShopProfileRequest request, CancellationToken cancellationToken)
    {
        string name = request.Name, account = request.Account;
        byte[]? items = await _repository
            .LoadShopItemsAsync(account, name, cancellationToken)
            .ConfigureAwait(false);
        if (items is null)
        {
            return ShopVerdicts.RebuildNoRow;
        }

        ShopNode node = _shopCache.GetOrAdd(name, account, -1);
        node.LoadDbItems(items);
        for (int slot = 0; slot < ShopNode.SlotCount; slot++)
        {
            InitializeShopExtensionDefaults(node.Blocks[slot]);
            await BackfillShopExtensionAsync(account, name, node.Blocks[slot], cancellationToken).ConfigureAwait(false);
        }
        // Native 140017F30: v115[0]=1; title comes from a4, pay type v122=a6.
        node.Status = 1;
        node.ShopName = request.ShopName;
        node.PayType = request.SellType;
        return 32; // 140017F30 LABEL_121 writes *verdict = 32 after rebuilding the node.
    }

    /// <summary>
    /// Branch 2 (sub_140019C90): 49 when the row had to be created, 48 when the cache already
    /// held the node, 50 when the row exists but the cache does not.
    /// </summary>
    private async ValueTask<byte> EnsureShopRowAsync(
        ExProtocol.ShopProfileRequest request,
        CancellationToken cancellationToken)
    {
        byte[]? items = await _repository
            .LoadShopItemsAsync(request.Account, request.Name, cancellationToken)
            .ConfigureAwait(false);
        bool cached = _shopCache.TryGet(request.Name, out ShopNode node);

        if (items is null)
        {
            var fresh = new byte[ShopNode.DbItemsSize];
            for (int i = 0; i < ShopNode.SlotCount; i++)
            {
                ShopNode.CreateEmptyBlock().AsSpan(0, 132).CopyTo(fresh.AsSpan(i * ShopNode.DbSlotSize));
            }

            await _repository
                .InsertShopRowAsync(request.Account, request.Name, request.ShopName, fresh, 0, 0, cancellationToken)
                .ConfigureAwait(false);
            if (!cached)
            {
                _shopCache.GetOrAdd(request.Name, request.Account, -1);
            }

            return ShopVerdicts.InsertDone;
        }

        if (!cached)
        {
            return 50;
        }

        node.ShopName = request.ShopName;
        node.LoadDbItems(items);
        return 48;
    }

    /// <summary>
    /// The 0x7C/0x20 full-shop broadcast (sub_14001DFF0 tail): 68-byte header + one 800-byte
    /// block per non-empty slot, sent to every valid connection (slots 0..19).
    /// </summary>
    private async ValueTask BroadcastShopSnapshotAsync(ShopNode node, byte branch, CancellationToken cancellationToken)
    {
        var slots = new List<int>(ShopNode.SlotCount);
        for (int i = 0; i < ShopNode.SlotCount; i++)
        {
            if (branch == 1 && !node.IsSlotEmpty(i))
            {
                slots.Add(i);
            }
        }

        byte[] packet = ExProtocol.BuildShopBroadcast(node, slots, branch);
        for (int slot = 0; slot < MaxConnections; slot++)
        {
            if (FindSlotConnection(slot) is null)
            {
                continue;
            }

            await SendBareToSlotAsync(slot, packet, cancellationToken).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------
    // 0x7C/0x04 - buyer purchase validation (sub_14001B940)
    // ------------------------------------------------------------------

    private async ValueTask HandleShopBuyAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopBuyRequest request = ExProtocol.ParseShopBuy(frame.Raw);

        // EX29-01: this branch reads the owner node's status byte, the block's price dword at +132
        // and the SlotInUse bitmap, and it RESERVES the display slot. The reservation and the
        // settlement's occupancy test have to share one domain, otherwise the test and the set are
        // a TOCTOU pair and a second settlement can pass the same gate.
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.OwnerName, cancellationToken).ConfigureAwait(false);

        if (!_nameCache.TryGet(request.OwnerName, out NameCacheEntry owner))
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.OwnerGone, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!_shopCache.TryGet(request.OwnerName, out ShopNode ownerShop))
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.OwnerShopMissing, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 1B940:118-121 - the shop-open byte gates everything else, including the money read.
        if (ownerShop.Status == 0)
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.ShopClosed, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 1B940:120-121 - the request slot indexes the 800-byte block; the DISPLAY index inside
        // that block is what the bounds test and the reservation bitmap use.
        if (request.SlotIndex < 0 || request.SlotIndex >= ShopNode.SlotCount)
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.SlotOutOfRange, cancellationToken).ConfigureAwait(false);
            return;
        }

        uint displaySlot = ownerShop.DisplaySlot(request.SlotIndex);
        if (displaySlot >= ShopNode.SlotCount)
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.SlotOutOfRange, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 1B940:123-215 - the money block runs BEFORE the occupancy test, and it runs on the
        // price stored at block+132 (v12[33], where v12 is the block itself). Pay type 3 is the
        // Goblin-Point wallet, 1 = WCoinC, 2 = WCoinP; each has its own overflow/insufficient pair.
        CashShopBalance? balance = await _repository
            .LoadCashShopAsync(request.Account, cancellationToken)
            .ConfigureAwait(false);
        if (balance is null)
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.CashRowMissing, cancellationToken).ConfigureAwait(false);
            return;
        }

        uint price = BinaryPrimitives.ReadUInt32LittleEndian(ownerShop.Blocks[request.SlotIndex].AsSpan(132, 4));
        long funds = ownerShop.PayType switch
        {
            1 => balance.WCoinC,
            2 => balance.WCoinP,
            3 => balance.GoblinPoint,
            _ => 0,
        };
        if (ownerShop.PayType is >= 1 and <= 3 && funds + price > int.MaxValue)
        {
            byte verdict = ownerShop.PayType switch
            {
                1 => ShopVerdicts.WCoinOverflow, 2 => ShopVerdicts.WCoinPOverflow, _ => ShopVerdicts.GoblinOverflow,
            };
            await RejectBuyAsync(connection, request, verdict, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (ownerShop.PayType is >= 1 and <= 3 && funds < price)
        {
            byte verdict = ownerShop.PayType switch
            {
                1 => ShopVerdicts.WCoinInsufficient, 2 => ShopVerdicts.WCoinPInsufficient, _ => ShopVerdicts.GoblinInsufficient,
            };
            await RejectBuyAsync(connection, request, verdict, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 1B940:219-268 - only now the reservation bitmap, whose index is the DISPLAY slot.
        if (ownerShop.SlotInUse[displaySlot])
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.OwnerGone, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 1B940:220-242 - the native scans its 20-slot table for the entry that carries the
        // owner's connection index; no hit means the owner has no live GS socket.
        GameServerEntry? ownerServer = _servers.Values.FirstOrDefault(entry => entry.ServerCode == owner.ServerCode);
        if (ownerServer is null)
        {
            await RejectBuyAsync(connection, request, ShopVerdicts.OwnerServerGone, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 1B940:222-244 - reserve the slot, then hand the purchase to the owner's server.
        // EX30-02: the native leaves the wallet untouched here and relies on the buyer's GS
        // to debit through the RuudShop/CashShop upstream at D6 time - an upstream this
        // rewrite does not model, and a two-legged cross-GS debit that leaves the "D6 lost
        // in transit" orphan class. The funds read above stays as the native verdict source;
        // the debit itself is the same conditional wallet statement at the same point of the
        // sequence, and every later failure path refunds through the EX30-01 ledger.
        ShopWalletReservation? walletReservation = await DebitBuyerForShopPurchaseAsync(
            ownerShop, request, price, cancellationToken).ConfigureAwait(false);
        if (walletReservation is null && ownerShop.PayType is 1 or 2 or 3)
        {
            // EX-M05: a price past the int column domain always lands on the native overflow
            // verdict (the 64-bit compare at 1B940 cannot pass with a non-negative balance),
            // not the plain insufficient one.
            bool overflow = price > int.MaxValue;
            byte verdict = (ownerShop.PayType, overflow) switch
            {
                (1, true) => ShopVerdicts.WCoinOverflow,
                (2, true) => ShopVerdicts.WCoinPOverflow,
                (_, true) => ShopVerdicts.GoblinOverflow,
                (1, false) => ShopVerdicts.WCoinInsufficient,
                (2, false) => ShopVerdicts.WCoinPInsufficient,
                _ => ShopVerdicts.GoblinInsufficient,
            };
            await RejectBuyAsync(connection, request, verdict, cancellationToken).ConfigureAwait(false);
            return;
        }

        ownerShop.SlotInUse[displaySlot] = true;
        await SendBareToSlotAsync(
            ownerServer.Slot,
            ExProtocol.BuildShopPurchaseOrder(owner, request, connection.Id),
            cancellationToken).ConfigureAwait(false);
    }

    private ValueTask RejectBuyAsync(
        ServerConnection connection,
        ExProtocol.ShopBuyRequest request,
        byte verdict,
        CancellationToken cancellationToken) =>
        SendBareAsync(connection, ExProtocol.BuildShopBuyReject(request, verdict), cancellationToken);

    // ------------------------------------------------------------------
    // 0x7C/0x05 - cross-server purchase settlement (sub_14001CA00)
    // ------------------------------------------------------------------

    private async ValueTask HandleShopSettleAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopSettleRequest request = ExProtocol.ParseShopSettle(frame.Raw);
        int targetSlot = request.TargetSlot;

        if (targetSlot < 0 || targetSlot >= MaxConnections)
        {
            _log.Warn($"[PersonalShop] settlement target slot {targetSlot} out of range, dropped");
            return;
        }

        if (request.Switch != 0)
        {
            // 1CA00:130-134 - the switch short-circuits everything: one 864-byte answer with an
            // empty block, no DB and no cache work. EX30-02: the switch is the seller GS's
            // rejection of the purchase order, so the wallet debit taken at 0x7C/04 is refunded
            // here before the echo goes out (one ledger Refund row per reservation). The refund
            // runs inside the shop's gate so it can never race a settlement completing the same
            // reservation; the native echo bytes are unchanged.
            using ShopGateLease switchGate = await _shopGates.AcquireAsync(request.OwnerName, cancellationToken).ConfigureAwait(false);
            await RefundOpenShopReservationsAsync(
                request.Account, request.OwnerName, request.ShopSlot,
                $"seller GS rejected the purchase order (switch={request.Switch})",
                cancellationToken).ConfigureAwait(false);
            await SendBareToSlotAsync(
                targetSlot,
                ExProtocol.BuildShopSettlementAnswer(request, request.Switch, ShopNode.CreateEmptyBlock()),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        // EX29-01: the occupancy test, the item snapshot, the three persistence statements, the
        // 864-byte answer and the block reset are ONE serialized sequence per shop. The native
        // holds lpCriticalSection__0 from before the status test (1CA00:145) until after the
        // answer is built (1CA00:484-485); without the boundary two GS connections both pass the
        // SlotInUse test while the first one is parked in SQL, and the same items are written to
        // PentagramJewel/WingCoreItem/GremoryCase twice and reset twice.
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.OwnerName, cancellationToken).ConfigureAwait(false);

        if (!_shopCache.TryGet(request.OwnerName, out ShopNode shop))
        {
            await RefundOpenShopReservationsAsync(
                request.Account, request.OwnerName, request.ShopSlot, "shop cache entry missing at settlement",
                cancellationToken).ConfigureAwait(false);
            await SendBareToSlotAsync(
                targetSlot,
                ExProtocol.BuildShopSettlementAnswer(request, ShopVerdicts.BuyFailed, ShopNode.CreateEmptyBlock()),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.ShopSlot < 0 || request.ShopSlot >= ShopNode.SlotCount || shop.DisplaySlot(request.ShopSlot) >= ShopNode.SlotCount || !shop.SlotInUse[shop.DisplaySlot(request.ShopSlot)])
        {
            _log.Info($"[PersonalShop] OnBuyItem status false slot={request.ShopSlot} name={request.OwnerName}");
            await RefundOpenShopReservationsAsync(
                request.Account, request.OwnerName, request.ShopSlot, "slot reservation missing at settlement",
                cancellationToken).ConfigureAwait(false);
            await SendBareToSlotAsync(
                targetSlot,
                ExProtocol.BuildShopSettlementAnswer(request, ShopVerdicts.BuyFailed, ShopNode.CreateEmptyBlock()),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        byte[] block = shop.Blocks[request.ShopSlot];

        // EX-W02 order. The old sequence was: hand the goods over through three independent SQL
        // statements, then write the Deliver row, then credit the seller. A crash in the window
        // between the last item write and the Deliver row left a delivered purchase with no
        // marker, so the startup recovery refunded the buyer and the sale paid out twice
        // (goods AND money). The reservation is now claimed BEFORE anything moves, the goods and
        // the Deliver marker commit together (IExDataRepository.DeliverShopPurchaseAsync), and
        // the seller credit follows as the last step - each stage is idempotent by the
        // (ReserveKey, Kind) key, so a failure at any point leaves an open Reserve that the
        // recovery classifies correctly.
        ShopWalletReservation? reservation = null;
        bool unbilled = false;
        if (shop.PayType is 1 or 2 or 3)
        {
            (reservation, unbilled) = await ClaimShopWalletReservationAsync(shop, request, cancellationToken)
                .ConfigureAwait(false);
        }

        bool delivered;
        try
        {
            delivered = await SettlePurchasedItemsAsync(request, block, targetSlot, reservation, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // A thrown persistence failure aborts the connection (the native has no try/catch
            // either), but the claim must not outlive it: release the in-flight flag so the
            // sweep/startup recovery can refund the debit instead of leaving it stuck.
            if (reservation is not null)
            {
                _shopWalletReservations[reservation.ReserveKey] = reservation with { InFlight = false };
            }

            throw;
        }

        if (!delivered)
        {
            // Nothing was handed over (the transaction rolled back): give the buyer the money
            // back and answer the failure verdict instead of a success the goods do not back.
            // The reservation was claimed before the delivery, so it has to go back into the
            // table for the refund's own claim to succeed (same shape as the settle-pending
            // retry path).
            if (reservation is not null)
            {
                _shopWalletReservations[reservation.ReserveKey] = reservation;
                await RefundShopReservationAsync(
                    reservation, "item delivery failed inside the settlement transaction", cancellationToken)
                    .ConfigureAwait(false);
            }

            _log.Warn($"[PersonalShop] settlement delivery FAILED account={request.Account} owner={request.OwnerName} " +
                      $"slot={request.ShopSlot}; answered BuyFailed, reservation refunded");
            await SendBareToSlotAsync(
                targetSlot,
                ExProtocol.BuildShopSettlementAnswer(request, ShopVerdicts.BuyFailed, ShopNode.CreateEmptyBlock()),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (reservation is not null)
        {
            // The settlement proper: credit the seller's NET and journal the Settle row in one
            // transaction. A failure keeps the reservation settle-pending so the 30s sweep
            // retries exactly the outstanding credit; the Deliver marker is already durable.
            if (!await SettleWalletCoreAsync(reservation, cancellationToken).ConfigureAwait(false))
            {
                _shopWalletReservations[reservation.ReserveKey] = reservation with { SettlePending = true, InFlight = false };
                _log.Warn($"[PersonalShop] seller credit+Settle FAILED seller={reservation.SellerAccount} net={reservation.NetPrice} " +
                          $"reserveKey={reservation.ReserveKey}; kept settle-pending for the sweep retry");
            }
            else
            {
                // The sale is complete: release the claim so the sweep and the recovery both
                // stop looking at this reserve.
                _shopWalletReservations.TryRemove(reservation.ReserveKey, out _);
                _log.Info($"[PersonalShop] wallet settled buyer={reservation.BuyerAccount} seller={reservation.SellerAccount} " +
                          $"owner={reservation.OwnerName} slot={reservation.ShopSlot} gross={reservation.GrossPrice} net={reservation.NetPrice}");
            }
        }
        else if (unbilled)
        {
            // EXDS restarted between 0x7C/04 and this settle (the startup recovery already
            // refunded the buyer) and the re-adopted debit was refused: the goods still have to
            // be handed over, so the delivered-but-unbilled purchase is journaled instead of a
            // silent success.
            uint blockPrice = ReadU32(block, 132);
            _log.Warn($"[PersonalShop] settle adopt FAILED account={request.Account} owner={request.OwnerName} " +
                      $"slot={request.ShopSlot}; items were delivered but no wallet debit could be applied - Deliver audit row written");
            await _repository
                .RecordShopWalletLedgerAsync(
                    new ShopWalletLedgerEntry(
                        "Deliver", "A" + Guid.NewGuid().ToString("N"), request.Account, shop.Account,
                        request.OwnerName, request.ShopSlot, shop.PayType, blockPrice, 0,
                        "items delivered but the settle adopt could not debit the buyer; manual reconciliation required"),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await SendBareToSlotAsync(
            targetSlot,
            ExProtocol.BuildShopSettlementAnswer(request, 0, block),
            cancellationToken).ConfigureAwait(false);

        // sub_14001CA00 sends the full block first, then calls the unique reset helper
        // sub_1400171D0 on this exact cache block. Keep SlotInUse untouched: the native
        // reset helper only mutates the 800-byte block, not the purchase-flow bitmap.
        ResetShopBlock(block);
    }

    /// <summary>
    /// EX-W02 step 1: resolve and CLAIM the reservation this settlement owns. The in-memory
    /// debit taken at 0x7C/04 is removed from the table immediately (so a sweep refund or a
    /// concurrent settle can never touch it again); when EXDS restarted in between, the debit is
    /// re-adopted from the block's price. <c>AdoptFailed</c> = the re-adoption was attempted and
    /// refused - the buyer keeps the recovery's refund and the sale becomes an unbilled delivery.
    /// </summary>
    private async ValueTask<(ShopWalletReservation? Reservation, bool AdoptFailed)> ClaimShopWalletReservationAsync(
        ShopNode ownerShop,
        ExProtocol.ShopSettleRequest request,
        CancellationToken cancellationToken)
    {
        ShopWalletReservation? reservation = _shopWalletReservations.Values.FirstOrDefault(value =>
            string.Equals(value.BuyerAccount, request.Account, StringComparison.Ordinal)
            && string.Equals(value.OwnerName, request.OwnerName, StringComparison.Ordinal)
            && value.ShopSlot == request.ShopSlot);

        if (reservation is null)
        {
            uint blockPrice = ReadU32(ownerShop.Blocks[Math.Clamp(request.ShopSlot, 0, ShopNode.SlotCount - 1)], 132);
            reservation = await DebitBuyerForShopPurchaseAsync(ownerShop, new ExProtocol.ShopBuyRequest
            {
                Account = request.Account,
                OwnerName = request.OwnerName,
                SlotIndex = request.ShopSlot,
                Echo28 = request.Echo28,
            }, blockPrice, cancellationToken).ConfigureAwait(false);
            if (reservation is null)
            {
                return (null, true);
            }
        }

        if (!_shopWalletReservations.TryGetValue(reservation.ReserveKey, out ShopWalletReservation? stored)
            || stored.InFlight)
        {
            // Another settlement/sweep owns it; nothing of ours to deliver or credit.
            return (null, false);
        }

        // EX-W02: claim IN PLACE (flag instead of remove). The sweep still sees the reservation
        // but skips it, and a crash between the claim and the commit leaves an identifiable open
        // Reserve in the ledger for the startup recovery.
        reservation = stored with { InFlight = true };
        _shopWalletReservations[reservation.ReserveKey] = reservation;
        return (reservation, false);
    }

    /// <summary>
    /// The five-item loop of sub_14001CA00: for every non-empty 25-byte item, the native reads
    /// the item definition (sub_14000CFC0), writes the pentagram record when the definition kind
    /// is 25, updates WingCoreItem when it is 6/106, and always hands the item to GremoryCase.
    /// The item-definition table itself lives in the GameServer data set and is NOT available to
    /// EXDataServer in this rewrite, so the kind test is driven by the slot record flag the
    /// native keeps at +15 of the 25-byte item (documented in the record header) instead of a
    /// definition lookup. Anything that cannot be classified is still delivered to GremoryCase -
    /// which is exactly what the native does for every item.
    ///
    /// EX-W02: with a claimed wallet reservation the whole set of writes (pentagram rows,
    /// WingCoreItem moves, GremoryCase rows) AND the Deliver marker commit in one transaction;
    /// <c>false</c> means nothing was handed over and the caller must not answer success. The
    /// non-wallet shape (and the post-restart unbilled shape) keeps the historical per-statement
    /// order, whose failure modes are the native's own.
    /// </summary>
    private async ValueTask<bool> SettlePurchasedItemsAsync(
        ExProtocol.ShopSettleRequest request,
        byte[] block,
        int targetSlot,
        ShopWalletReservation? reservation,
        CancellationToken cancellationToken)
    {
        var items = new List<ShopDeliveryItem>(5);
        var blockSlots = new List<int>(5);
        var wingSerials = new List<long>();
        for (int i = 0; i < 5; i++)
        {
            byte[] item = block.AsSpan(4 + ShopNode.ItemSize * i, ShopNode.ItemSize).ToArray();
            if (item[0] == 0xFF && (item[7] & 0x80) != 0 && (item[9] & 0xF0) == 0xF0)
            {
                continue;
            }

            var pentagrams = new List<ShopDeliveryPentagram>(5);
            if (_itemDefinitions.Find(ItemDefinitionCatalog.ItemKey(item)) is { ItemGroup: 25 })
            {
                for (int jewel = 0; jewel < 5; jewel++)
                {
                    // 1CA00:331-338: 18 * (8 + 5 * itemIndex + jewel).
                    int offset = 144 + 90 * i + 18 * jewel;
                    if (block[offset + 1] == 0xFF) { continue; }
                    pentagrams.Add(new ShopDeliveryPentagram(jewel, block.AsSpan(offset, 18).ToArray()));
                }
            }

            if (_itemDefinitions.Find(ItemDefinitionCatalog.ItemKey(item)) is { ItemGroup: 6, KindA: 106 })
            {
                // The persisted item serial is big-endian at +3, shared with DS CharacterCore.ItemCode.
                wingSerials.Add(BinaryPrimitives.ReadInt32BigEndian(item.AsSpan(3, 4)));
            }

            items.Add(new ShopDeliveryItem(item, pentagrams));
            blockSlots.Add(i);
        }

        ShopDeliveryOutcome outcome = reservation is null
            ? await DeliverShopItemsIndividuallyAsync(request, items, wingSerials, cancellationToken).ConfigureAwait(false)
            : await _repository
                .DeliverShopPurchaseAsync(
                    new ShopDeliveryBatch(
                        request.Account, request.Name, request.Value40, request.Value48, items, wingSerials),
                    BuildLedgerEntry("Deliver", reservation, "items handed over at settlement"),
                    cancellationToken)
                .ConfigureAwait(false);
        if (!outcome.Committed)
        {
            return false;
        }

        // Rebuild the block exactly like the pre-EX-W02 loop: the record keeps its assigned
        // [Index] at +1, the item keeps it at 15 + jewel, and the whole item image is copied back
        // (the 864B answer and sub_1400171D0 both read this array).
        int index = 0;
        for (int n = 0; n < items.Count; n++)
        {
            ShopDeliveryItem delivery = items[n];
            int blockSlot = blockSlots[n];
            foreach (ShopDeliveryPentagram pentagram in delivery.Pentagrams)
            {
                int offset = 144 + 90 * blockSlot + 18 * pentagram.JewelIndex;
                byte[] record = pentagram.Record;
                record[1] = (byte)outcome.PentagramIndexes[index];
                record.CopyTo(block.AsSpan(offset, 18));
                index++;
            }

            delivery.Item.CopyTo(block.AsSpan(4 + ShopNode.ItemSize * blockSlot, ShopNode.ItemSize));
        }

        for (int n = 0; n < items.Count; n++)
        {
            (int ItemGuid, int AuthCode) added = outcome.GremoryRows[n];
            if (added.ItemGuid == 0 && added.AuthCode == 0)
            {
                continue;
            }

            await SendBareToSlotAsync(
                targetSlot,
                ExProtocol.BuildGremoryCasePush(request.Echo28, added.ItemGuid, items[n].Item, added.AuthCode),
                cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// The historical per-statement delivery used when the settlement has no wallet reservation
    /// (PayType outside 1..3) or when the post-restart re-adoption was refused. It keeps the
    /// native's "ignore the INSERT/UPDATE result and answer anyway" behaviour - there is no
    /// Reserve to refund in either shape, so the atomic path does not apply.
    /// </summary>
    private async ValueTask<ShopDeliveryOutcome> DeliverShopItemsIndividuallyAsync(
        ExProtocol.ShopSettleRequest request,
        IReadOnlyList<ShopDeliveryItem> items,
        IReadOnlyList<long> wingSerials,
        CancellationToken cancellationToken)
    {
        var indexes = new List<int>();
        var gremory = new List<(int ItemGuid, int AuthCode)>();
        foreach (ShopDeliveryItem delivery in items)
        {
            int next = 0;
            bool probed = false;
            foreach (ShopDeliveryPentagram pentagram in delivery.Pentagrams)
            {
                if (!probed)
                {
                    next = Math.Max(0, await _repository
                        .NextPentagramIndexAsync(request.Account, request.Name, 0, cancellationToken).ConfigureAwait(false));
                    probed = true;
                }
                else
                {
                    next++;
                }

                byte[] record = (byte[])pentagram.Record.Clone();
                record[1] = (byte)next;
                int inserted = await _repository
                    .InsertPentagramJewelAsync(request.Account, request.Name, 0, record, cancellationToken).ConfigureAwait(false);
                if (inserted < 0)
                {
                    // Native sub_14001CA00 ignores the INSERT result and continues the
                    // response path. The local cache record is still advanced.
                    _log.Warn($"[PersonalShop] PentagramJewel insert failed for {request.Name}; keeping native flow");
                }

                if (15 + pentagram.JewelIndex < delivery.Item.Length)
                {
                    delivery.Item[15 + pentagram.JewelIndex] = (byte)next;
                }

                indexes.Add(next);
            }
        }

        foreach (long serial in wingSerials)
        {
            int updated = await _repository.UpdateWingCoreAsync(serial, request.Value48, cancellationToken).ConfigureAwait(false);
            if (updated < 0)
            {
                // Native sub_14001CA00 ignores the UPDATE result and still sends its
                // 864-byte settlement response.
                _log.Warn($"[PersonalShop] WingCoreItem update failed for serial={serial}; keeping native flow");
            }
        }

        foreach (ShopDeliveryItem delivery in items)
        {
            (int ItemGuid, int AuthCode)? added = await _repository
                .AddGremoryCaseItemAsync(
                    request.Account,
                    request.Name,
                    request.Value40,
                    request.Value48,
                    delivery.Item,
                    cancellationToken)
                .ConfigureAwait(false);
            gremory.Add(added is { } pair ? pair : (0, 0));
        }

        return new ShopDeliveryOutcome(true, indexes, gremory);
    }

    /// <summary>
    /// Restores the native 800-byte empty-block image used by sub_1400171D0. The 25
    /// 18-byte pentagram records use the exact sentinel pattern written by that helper;
    /// the five wing-core records contain a zero serial/slot and an all-FF item image.
    /// </summary>
    internal static void ResetShopBlock(byte[] block)
    {
        Interlocked.Increment(ref _resetShopBlockCalls);
        ShopNode.CreateEmptyBlock().CopyTo(block, 0);
        InitializeShopExtensionDefaults(block);
    }

    private static long _resetShopBlockCalls;

    /// <summary>
    /// Instrumentation for the EX29-01 regression: the native calls the reset helper exactly once
    /// per settlement (1CA00:468), so a second reset for the same shop/slot is the observable
    /// signature of two settlements having entered the critical section together. Only ever read
    /// by the test benches; no behaviour depends on it.
    /// </summary>
    internal static long ResetShopBlockCalls => Volatile.Read(ref _resetShopBlockCalls);

    private static void InitializeShopExtensionDefaults(byte[] block)
    {
        for (int item = 0; item < 5; item++)
        {
            for (int jewel = 0; jewel < 5; jewel++)
            {
                int offset = 144 + 90 * item + 18 * jewel;
                Span<byte> record = block.AsSpan(offset, 18);
                record.Clear();
                record[0] = 0xFF;
                record[1] = 0xFF;
                record[2] = 0xFF;
                record[3] = 0xFF;
                record[4] = 0xFF;
                record[5] = 0x01;
                record[6] = 0x00;
                record[7..14].Fill(0xFF);
                record[14..18].Fill(0xFF);
            }

            int coreOffset = 600 + 40 * item;
            Span<byte> core = block.AsSpan(coreOffset, 40);
            core.Clear();
            core[12..37].Fill(0xFF);
        }
    }

    /// <summary>
    /// Mirrors sub_140017F30's two extension SELECTs. Pentagram rows are laid out as
    /// 18-byte records at 144 + 90*item + 18*jewel. WingCoreItem's serial, slot, and
    /// 25-byte itemInfo occupy the 40-byte record at 600 + 40*item.
    /// </summary>
    private async ValueTask BackfillShopExtensionAsync(string account, string name, byte[] block, CancellationToken cancellationToken)
    {
        for (int itemIndex = 0; itemIndex < 5; itemIndex++)
        {
            int itemOffset = 4 + ShopNode.ItemSize * itemIndex;
            byte[] item = block.AsSpan(itemOffset, ShopNode.ItemSize).ToArray();
            ItemDefinitionCatalog.Definition? definition = _itemDefinitions.Find(ItemDefinitionCatalog.ItemKey(item));
            if (definition is { ItemGroup: 25 })
            {
                for (int jewel = 0; jewel < 5; jewel++)
                {
                    byte index = item[15 + jewel];
                    if (index > 0xFD)
                    {
                        continue;
                    }

                    IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository.QueryAsync(
                        "SELECT TOP 1 Type,[Index],Attribute,ItemSection,ItemType,ItemLevel," +
                        "OptionIndexRank1,OptionLevelRank1,OptionIndexRank2,OptionLevelRank2," +
                        "OptionIndexRank3,OptionLevelRank3,OptionIndexRank4,OptionLevelRank4," +
                        "OptionIndexRank5,OptionLevelRank5,MasteryOptionIndex " +
                        "FROM PentagramJewel WHERE Account=@account AND Name=@name AND Type=@type AND [Index]=@index",
                        cancellationToken,
                        ("@account", account),
                        ("@name", name),
                        ("@type", 0),
                        ("@index", (int)index)).ConfigureAwait(false);
                    if (rows.Count == 0)
                    {
                        continue;
                    }

                    WritePentagramExtension(block.AsSpan(144 + 90 * itemIndex + 18 * jewel, 18), rows[0]);
                }
            }

            if (definition is { ItemGroup: 6, KindA: 106 } && item[0] != 0xFF)
            {
                int serial = BinaryPrimitives.ReadInt32BigEndian(item.AsSpan(3, 4));
                IReadOnlyList<IReadOnlyDictionary<string, string>> rows = await _repository.QueryAsync(
                    "SELECT coreSerial,coreSlot,CONVERT(varchar(50),itemInfo,2) AS itemInfoHex " +
                    "FROM WingCoreItem WHERE coreSerial=@serial",
                    cancellationToken,
                    ("@serial", (long)serial)).ConfigureAwait(false);
                if (rows.Count > 0)
                {
                    WriteWingCoreExtension(block.AsSpan(600 + 40 * itemIndex, 40), serial, rows[0]);
                }
            }
        }
    }

    internal static void WritePentagramExtension(Span<byte> destination, IReadOnlyDictionary<string, string> row)
    {
        string[] columns =
        [
            "Type", "Index", "Attribute", "ItemSection", "ItemType", "ItemLevel",
            "OptionIndexRank1", "OptionLevelRank1", "OptionIndexRank2", "OptionLevelRank2",
            "OptionIndexRank3", "OptionLevelRank3", "OptionIndexRank4", "OptionLevelRank4",
            "OptionIndexRank5", "OptionLevelRank5", "MasteryOptionIndex",
        ];
        for (int i = 0; i < columns.Length; i++)
        {
            int value = row.TryGetValue(columns[i], out string? text)
                && int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : 0;
            if (i == 4)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(4, 2), unchecked((ushort)value));
            }
            else
            {
                int offset = i < 4 ? i : i + 1;
                destination[offset] = unchecked((byte)value);
            }
        }
    }

    internal static void WriteWingCoreExtension(Span<byte> destination, int serial, IReadOnlyDictionary<string, string> row)
    {
        long coreSerial = row.TryGetValue("coreSerial", out string? serialText)
            && long.TryParse(serialText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long parsedSerial)
            ? parsedSerial
            : serial;
        int coreSlot = row.TryGetValue("coreSlot", out string? slotText)
            && int.TryParse(slotText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsedSlot)
            ? parsedSlot
            : 0;
        BinaryPrimitives.WriteInt64LittleEndian(destination, coreSerial);
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(8, 4), coreSlot);
        if (row.TryGetValue("itemInfoHex", out string? hex) && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                byte[] itemInfo = Convert.FromHexString(hex);
                itemInfo.AsSpan(0, Math.Min(itemInfo.Length, 25)).CopyTo(destination.Slice(12, 25));
            }
            catch (FormatException)
            {
                // The native zero-fills the itemInfo block if the column cannot be resolved.
                destination.Slice(12, 25).Clear();
            }
        }
        else
        {
            destination.Slice(12, 25).Clear();
        }
    }

    // ------------------------------------------------------------------
    // 0x7C/0x10 - buyer deletes a settled item (sub_14001D630)
    // ------------------------------------------------------------------

    private async ValueTask HandleShopBuyDeleteAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopBuyDeleteRequest request = ExProtocol.ParseShopBuyDelete(frame.Raw);

        // EX29-01: 1D630 reads the cache node's SlotInUse bitmap before it rewrites the persisted
        // slot, so it belongs to the same per-shop domain as the reservation (0x7C/04) and the
        // settlement (0x7C/05) that owns the reservation.
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.Name, cancellationToken).ConfigureAwait(false);
        byte[]? items = await _repository
            .LoadShopItemsAsync(request.Account, request.Name, cancellationToken)
            .ConfigureAwait(false);

        if (items is null)
        {
            // 1D630:32-35 - a missing row closes the cursor and sends nothing at all.
            return;
        }

        // EX-M03: same uint range-check before the int truncation as 0x7C/01 - a wrapped slot
        // must not reach AsSpan with a negative baseOffset; the native's garbage dword read
        // still lands on "Slot Dont Used" (1D630 answers nothing on this branch).
        if (request.Slot >= ShopNode.SlotCount)
        {
            _log.Info($"[PersonalShop] Slot Dont Used account={request.Account} slot={request.Slot}");
            return;
        }

        int baseOffset = (int)request.Slot * ShopNode.DbSlotSize;
        uint displaySlot = baseOffset + 4 <= items.Length
            ? BinaryPrimitives.ReadUInt32LittleEndian(items.AsSpan(baseOffset, 4))
            : uint.MaxValue;
        if (displaySlot > ShopNode.SlotCount - 1)
        {
            _log.Info($"[PersonalShop] Slot Dont Used account={request.Account} slot={request.Slot}");
            return;
        }

        // 1D630:267/305 indexes SlotInUse by the DISPLAY slot read from the DB record, not by
        // the raw shelf slot: 0x7C/04 reserves / 0x7C/05 checks / the wallet refund clears the
        // same display-slot bit (D1). The persisted record's raw slot may diverge from its
        // display dword (display is what buyers see and what the broadcast releases).
        int slotIndex = (int)displaySlot;
        bool allowed = !_shopCache.TryGet(request.Name, out ShopNode node)
                       || slotIndex >= ShopNode.SlotCount
                       || node.SlotInUse[slotIndex];
        if (!allowed)
        {
            _log.Info($"[PersonalShop] slot dont buy account={request.Account} slot={request.Slot}");
            return;
        }

        if (baseOffset + ShopNode.DbSlotSize <= items.Length)
        {
            var cleared = new byte[ShopNode.DbSlotSize];
            BinaryPrimitives.WriteUInt32LittleEndian(cleared.AsSpan(0, 4), ShopNode.EmptyDisplaySlot);
            cleared.AsSpan(4, 125).Fill(0xFF);
            cleared.CopyTo(items.AsSpan(baseOffset));
        }

        await _repository
            .UpdateShopItemsAsync(request.Account, request.Name, items, cancellationToken)
            .ConfigureAwait(false);

        byte[] packet = ExProtocol.BuildShopSlotReleased(request.Name, displaySlot);
        for (int slot = 0; slot < MaxConnections; slot++)
        {
            if (FindSlotConnection(slot) is null)
            {
                continue;
            }

            await SendBareToSlotAsync(slot, packet, cancellationToken).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------
    // 0x7C/0x20 - MuHelper bot buys the shelf (sub_14001BF50)
    // ------------------------------------------------------------------

    private async ValueTask HandleShopBotBuyAsync(
        ServerConnection connection,
        MuPacketFrame frame,
        CancellationToken cancellationToken)
    {
        ExProtocol.ShopBotBuyRequest request = ExProtocol.ParseShopBotBuy(frame.Raw);

        // EX29-01: the bot leg carries its own 144-byte record and never reads a cache block, but its
        // seller at [48] IS the shop cache key, so a bot purchase for this shop joins the same domain
        // as that shop's 0x7C/04 reservation and 0x7C/05 settlement instead of racing their GremoryCase
        // bookings (the one write both paths share).
        using ShopGateLease gate = await _shopGates.AcquireAsync(request.SellerName, cancellationToken).ConfigureAwait(false);

        if (request.PayType is 1 or 2 or 3)
        {
            CashShopBalance? balance = await _repository
                .LoadCashShopAsync(request.Account, cancellationToken)
                .ConfigureAwait(false);
            if (balance is null)
            {
                await SendBareAsync(
                    connection,
                    ExProtocol.BuildShopBotBuyReject(request, ShopVerdicts.CashRowMissing),
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            uint price = request.Price;
            if (price > 0)
            {
                if (request.PayType == 3 && balance.GoblinPoint < price)
                {
                    await SendBareAsync(
                        connection,
                        ExProtocol.BuildShopBotBuyReject(request, ShopVerdicts.GoblinInsufficient),
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

                // 1BF50:98-99 and :188-190 both atoi WCoinP and throw the value away - the
                // native only ever checks WCoinC here. Kept as-is on purpose.
                if (request.PayType is 1 or 2 && balance.WCoinC < price)
                {
                    await SendBareAsync(
                        connection,
                        ExProtocol.BuildShopBotBuyReject(
                            request,
                            request.PayType == 1 ? ShopVerdicts.WCoinInsufficient : ShopVerdicts.WCoinPInsufficient),
                        cancellationToken).ConfigureAwait(false);
                    return;
                }
            }
        }

        for (int i = 0; i < 5; i++)
        {
            int offset = 4 + ShopNode.ItemSize * i;
            if (offset + ShopNode.ItemSize > request.Record.Length)
            {
                break;
            }

            byte[] item = request.Record.AsSpan(offset, ShopNode.ItemSize).ToArray();
            if (item[0] == 0xFF && (item[7] & 0x80) != 0 && (item[9] & 0xF0) == 0xF0)
            {
                continue;
            }

            (int ItemGuid, int AuthCode)? added = await _repository
                .AddGremoryCaseItemAsync(request.Account, request.Name, request.Value32, request.Value40, item, cancellationToken)
                .ConfigureAwait(false);
            if (added is null)
            {
                continue;
            }

            await SendBareAsync(
                connection,
                ExProtocol.BuildGremoryCasePush(request.Echo28, added.Value.ItemGuid, item, added.Value.AuthCode),
                cancellationToken).ConfigureAwait(false);
        }

        await SendBareAsync(
            connection,
            ExProtocol.BuildShopBotBuyAnswer(request, request.Record),
            cancellationToken).ConfigureAwait(false);
    }

    private static uint ReadU32(ReadOnlySpan<byte> source, int offset) =>
        offset + 3 < source.Length ? BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(offset, 4)) : 0u;

    private static int ReadI32(ReadOnlySpan<byte> source, int offset) =>
        offset + 3 < source.Length ? BinaryPrimitives.ReadInt32LittleEndian(source.Slice(offset, 4)) : 0;
}
