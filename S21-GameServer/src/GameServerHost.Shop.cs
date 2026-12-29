using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private sealed record PendingShopRegister(long SessionToken, string Account, string Name,
        long AccountIndex, byte[] Request);
    private sealed record PendingShopRequest(long SessionToken, string Account, string Name,
        long AccountIndex, byte[] Request, int Slot = -1, byte[]? Snapshot = null);
    private readonly ConcurrentDictionary<int, PendingShopRegister> _shopRegisterPending = new();
    private readonly ConcurrentDictionary<int, PendingShopRequest> _shopDeletePending = new();
    private readonly ConcurrentDictionary<int, PendingShopRequest> _shopProfilePending = new();
    private long _exShopUplinks;
    internal long ExShopUplinks => Interlocked.Read(ref _exShopUplinks);

    /// <summary>
    /// ★ G-55④ / GS-EX-09～13（2026-11-04 修复）：个人商店列表帧的<b>统一下行标记</b>。
    /// <see cref="PersonalShopShelfCache.BuildShelf"/> 产的是 C1 形态载荷，20 架满时
    /// 69 + 29×20 = 649B &gt; 255B ⇒ C1 长度字节必然饱和（构造器自己就 Min(255,…)）。
    /// <c>EncryptEnvelope</c> 只取 payload、不读 C1 长度字节 ⇒ 套 0xC4 信封后长列表完整。
    /// 普通列表（case 0 / case 2）与<b>购后刷新</b>必须走同一个标记；后者此前漏传，
    /// 在缓存已失效时以裸 C1 发出 649B ⇒ 客户端按长度字节截断。
    /// </summary>
    internal const byte PersonalShopEnvelopeMarker = 0xC4;

    /// <summary>台架探针：最近一次「购后刷新」实际使用的下行标记（删掉 0xC4 即红）。</summary>
    internal byte LastShelfRefreshMarkerForTest { get; private set; }

    /// <summary>
    /// CharacterIndex is captured from the selected-character DS reply by the existing
    /// identity cache. Never substitute SessionToken or a client field for it.
    /// </summary>
    internal bool TryGetSelectedShopCharacterIndex(ClientSession session, out long characterIndex)
        => TryGetSelectedCharacterIndex(session, out characterIndex);

    /// <summary>
    /// ★ G-42：原版防复制门 <c>sub_1404AED80</c> 的 <c>personalShop@sess+5192</c> 段
    /// （20×5 物品记录，门 <c>sess+3976==1</c>）。本仓等价物 = 本人已开张摊位的 D8 缓存。
    /// </summary>
    private int PersonalShopDuplicateHits(ClientSession session, uint serial)
        => string.IsNullOrEmpty(session.CharacterName)
            ? 0
            : _exShopSnapshots.CountSerial(session.CharacterName!, serial);

    internal bool IsShopRegisterPending(ClientSession session) =>
        _shopRegisterPending.TryGetValue(session.Id, out PendingShopRegister? pending)
        && pending.SessionToken == session.SessionToken;

    internal bool IsShopDeletePending(ClientSession session) =>
        _shopDeletePending.TryGetValue(session.Id, out PendingShopRequest? pending)
        && pending.SessionToken == session.SessionToken;

    /// <summary>
    /// 本会话是否有**任一**摊位请求在途（注册 / 删除 / 档案）。
    /// 原生 <c>0x22</c> 的 <c>PersonalShopReqDB</c> 门读的就是「摊位请求对象 +1 == 1」这一位。
    /// </summary>
    internal bool IsShopProfilePending(ClientSession session) =>
        _shopProfilePending.TryGetValue(session.Id, out PendingShopRequest? pending)
        && pending.SessionToken == session.SessionToken;

    internal bool IsAnyShopRequestPending(ClientSession session)
        => IsShopRegisterPending(session) || IsShopDeletePending(session) || IsShopProfilePending(session);

    private void ClearPersonalShopPending(int sessionId)
    {
        _shopRegisterPending.TryRemove(sessionId, out _);
        _shopDeletePending.TryRemove(sessionId, out _);
        _shopProfilePending.TryRemove(sessionId, out _);
        // EX29-02：购买 pending 也必须随槽释放摘除，否则槽号复用时旧 key 会把新会话
        // 永久挡成「another purchase is awaiting EXDS」（busy 6）。摘下来的单子进孤儿表对账。
        DetachShopPurchasePending(sessionId);
    }

    private bool TryHandlePersonalShopClient(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 5 || frame[2] != ExDataServerOuterProtocol.ClientShopHead) return false;

        // ★ 2026-11-03（ini `PersonalShopSwitch` → 槽 `0x1444D44C4`）：原生在个人商店的**每支 handler
        //   函数开头**都是 `cmp dword [0x1444D44C4], 0 / je 退出`（4 处读者：`0x140279937`、`0x140279E64`、
        //   `0x14027A27A`、`0x140338543`）。本仓此前没建这个键 ⇒ 置 0 也照样能开摊/查摊。
        //   这里按同一位置收口：整支吞掉（返回 true = 已消费，不回帧、不下发 EXDS 请求）。
        //   缺省 1 ⇒ 与本轮之前行为逐字一致。
        if (_config.PersonalShopSwitch == 0)
        {
            _log.Info($"[PersonalShop] session {session.Id}: PersonalShopSwitch=0 ⇒ 个人商店请求丢弃（原生首门）");
            return true;
        }

        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame() || string.IsNullOrWhiteSpace(session.CharacterName))
                return true;

            byte sub = frame[4];
            switch (sub)
            {
                // These two native CG paths are local readers, not EXDS requests.
                case 0:
                    foreach (byte[] page in _exShopSnapshots.BuildOwners(session.CharacterName!))
                        _ = SendToClientAsync(session, page, PersonalShopEnvelopeMarker);
                    return true;
                case 2 when frame.Length >= 20:
                {
                    string owner = GameProtocol.ReadFixedString(frame.Slice(9, 11));
                    byte[] result = _exShopSnapshots.BuildShelf(owner, session.CharacterName!, frame.Slice(5, 4));
                    _ = SendToClientAsync(session, result, PersonalShopEnvelopeMarker);
                    return true;
                }
                case 8:
                    SendShopRegister(session, frame);
                    return true;
                case 9:
                    SendShopDelete(session, frame);
                    return true;
                case 0x0A:
                    SendShopProfile(session, frame);
                    return true;
                case 5:
                    return TryHandleExShopPurchaseClient(session, frame);
                default:
                    _log.Warn($"[PersonalShop] unsupported local CG sub={sub:X2}; no EXDS frame emitted");
                    return true;
            }
        }
    }

    private void SendShopRegister(ClientSession session, ReadOnlySpan<byte> client)
    {
        string reason = "";
        byte[] frame = [];
        if (!TryGetShopIdentity(session, out long characterIndex)
            || !PersonalShopProtocol.TryBuildRegister(session.AccountId!, session.CharacterName!,
                session.JoinAccountIndex, characterIndex, (ushort)session.Id, session.Inventory, _itemTable,
                client, out frame, out reason))
        {
            _log.Warn($"[PersonalShop] CG/08 withheld for {NameOf(session)}: " +
                (string.IsNullOrEmpty(reason) ? "trusted account/character identity is not ready" : reason));
            return;
        }
        var pending = new PendingShopRegister(session.SessionToken, session.AccountId!, session.CharacterName!,
            session.JoinAccountIndex, frame);
        if (!_shopRegisterPending.TryAdd(session.Id, pending))
        {
            _log.Warn($"[PersonalShop] CG/08 withheld for {NameOf(session)}: another registration is awaiting EXDS");
            return;
        }
        if (SendExUplink(frame)) Interlocked.Increment(ref _exShopUplinks);
        else _shopRegisterPending.TryRemove(session.Id, out _);
    }

    private bool HandleShopRegisterReply(ExDataServerOuterProtocol.Reply reply)
    {
        if (_clientListener is null || reply.Raw.Length != 216 || reply.Session is not int id
            || !_shopRegisterPending.TryGetValue(id, out PendingShopRegister? pending)
            || !_clientListener.TryGetSession(id, out ClientSession? session) || session is null) return false;
        lock (session.ActionSync)
        {
            bool correlated = session.SessionToken == pending.SessionToken && !session.IsClosing
                && session.CanActInGame() && session.JoinAccountIndex == pending.AccountIndex
                && string.Equals(session.AccountId, pending.Account, StringComparison.Ordinal)
                && string.Equals(session.CharacterName, pending.Name, StringComparison.Ordinal)
                && GameProtocol.ReadFixedString(reply.Raw.AsSpan(5, 11)) == pending.Account
                && BinaryPrimitives.ReadInt64LittleEndian(reply.Raw.AsSpan(16, 8)) == pending.AccountIndex
                && BinaryPrimitives.ReadUInt16LittleEndian(reply.Raw.AsSpan(24, 2)) == id
                && reply.Raw.AsSpan(28, 144).SequenceEqual(pending.Request.AsSpan(76, 144))
                && reply.Raw.AsSpan(172, 40).SequenceEqual(pending.Request.AsSpan(220, 40));
            if (!correlated)
            {
                _shopRegisterPending.TryRemove(id, out _);
                _log.Warn($"[PersonalShop] rejected uncorrelated 0x7C/00 reply for session {id}");
                return true;
            }
            _shopRegisterPending.TryRemove(id, out _);
            byte verdict = reply.Raw[26];
            if (verdict != 0)
            {
                _log.Warn($"[PersonalShop] registration rejected by EXDS verdict={verdict} ({NameOf(session)})");
                return true;
            }
            ItemSlot[]? inventory = session.Inventory;
            if (inventory is null)
            {
                _log.Warn($"[PersonalShop] registration reply lacked a valid local inventory/cache ({NameOf(session)})");
                return true;
            }

            var removals = new List<int>(5);
            for (int i = 0; i < 5; i++)
            {
                int sourceSlot = BinaryPrimitives.ReadInt32LittleEndian(reply.Raw.AsSpan(172 + 4 * i, 4));
                int inventoryType = BinaryPrimitives.ReadInt32LittleEndian(reply.Raw.AsSpan(192 + 4 * i, 4));
                ReadOnlySpan<byte> registered = reply.Raw.AsSpan(32 + 25 * i, 25);
                if (sourceSlot == -2 && ItemRecordDecoder.IsEmptyRecord(registered)) continue;
                if (inventoryType != 0 || sourceSlot is < 12 or > 203 || sourceSlot >= inventory.Length
                    || ItemRecordDecoder.IsEmptyRecord(registered)
                    || !ItemRecordEncoder.Encode(inventory[sourceSlot]).AsSpan().SequenceEqual(registered))
                {
                    _log.Warn($"[PersonalShop] 0x7C/00 reply item {i} no longer matches trusted inventory; inventory preserved");
                    return true;
                }
                removals.Add(sourceSlot);
            }
            if (removals.Count == 0)
            {
                _log.Warn($"[PersonalShop] 0x7C/00 reply contained no removable source items");
                return true;
            }

            if (!_exShopSnapshots.ApplyRegisterReply(pending.Name, reply.Raw))
            {
                _log.Warn($"[PersonalShop] malformed 0x7C/00 slot record; inventory preserved ({NameOf(session)})");
                return true;
            }

            foreach (int sourceSlot in removals) inventory[sourceSlot].ClearInPlace();
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
            session.Grid.RebuildFromInventory(inventory, _itemTable, w => _log.Warn(w));
            foreach (int sourceSlot in removals)
                _ = SendToClientAsync(session, GmCommandProtocol.BuildItemDeleteFrame(sourceSlot));
            if (PersonalShopProtocol.TryBuildRegisterClientReply(reply.Raw, out byte[] clientReply))
                _ = SendToClientAsync(session, clientReply, marker: 0xC4);
            SaveCharacter(session, "personal-shop-register");
            Interlocked.Increment(ref _exOuterAccepted);
            return true;
        }
    }

    private void SendShopProfile(ClientSession session, ReadOnlySpan<byte> client)
    {
        string reason = "";
        byte[] frame = [];
        if (!TryGetShopIdentity(session, out long characterIndex)
            || !PersonalShopProtocol.TryBuildProfile(session.AccountId!, session.CharacterName!,
                session.JoinAccountIndex, characterIndex, (uint)session.Id, client,
                _config.PersonalShopFeature169 ? (byte)1 : (byte)0,
                out frame, out reason))
        {
            _log.Warn($"[PersonalShop] CG/0A withheld for {NameOf(session)}: " +
                (string.IsNullOrEmpty(reason) ? "trusted account/character identity is not ready" : reason));
            return;
        }
        var pending = new PendingShopRequest(session.SessionToken, session.AccountId!, session.CharacterName!,
            session.JoinAccountIndex, frame);
        if (!_shopProfilePending.TryAdd(session.Id, pending))
        {
            _log.Warn($"[PersonalShop] CG/0A withheld for {NameOf(session)}: another profile is awaiting EXDS");
            return;
        }
        if (SendExUplink(frame)) Interlocked.Increment(ref _exShopUplinks);
        else _shopProfilePending.TryRemove(session.Id, out _);
    }

    /// <summary>Profile push used after a native server lifecycle event (disconnect/settlement).</summary>
    internal bool TryBuildShopProfileForEvent(ClientSession session, byte branch, out byte[] frame)
    {
        frame = [];
        if (string.IsNullOrWhiteSpace(session.AccountId) || string.IsNullOrWhiteSpace(session.CharacterName)
            || session.JoinAccountIndex < 0
            || !TryGetSelectedShopCharacterIndex(session, out long characterIndex)
            || !_exShopSnapshots.TryGetTitle(session.CharacterName!, out string title)) return false;
        return PersonalShopProtocol.TryBuildProfileForEvent(session.AccountId!, session.CharacterName!,
            session.JoinAccountIndex, characterIndex, (uint)session.Id, title, branch,
            _config.PersonalShopFeature169 ? (byte)1 : (byte)0, out frame);
    }

    private void SendShopProfileForDisconnect(ClientSession session)
    {
        // Native disconnect producer sub_140338530 uses branch 1. Only emit if
        // a prior EXDS shelf snapshot proves this character has a shop node.
        if (TryBuildShopProfileForEvent(session, 1, out byte[] frame)
            && SendExUplink(frame)) Interlocked.Increment(ref _exShopUplinks);
    }

    private void SendShopDelete(ClientSession session, ReadOnlySpan<byte> client)
    {
        if (client.Length < 25 || !TryGetShopIdentity(session, out long characterIndex))
        {
            _log.Warn($"[PersonalShop] CG/09 withheld for {NameOf(session)}: trusted identity or request is not ready");
            return;
        }
        int shopSlot = client[20];
        if (!_exShopSnapshots.TryGetRecord(session.CharacterName!, shopSlot, out byte[] cached))
        {
            _log.Warn($"[PersonalShop] CG/09 withheld for {NameOf(session)}: own shelf slot is not in the EXDS cache");
            return;
        }
        if (!PersonalShopProtocol.TryBuildDelete(session.AccountId!, session.CharacterName!,
                session.JoinAccountIndex, characterIndex, (ushort)session.Id, client, cached,
                out byte[] frame, out string reason))
        {
            _log.Warn($"[PersonalShop] CG/09 withheld for {NameOf(session)}: {reason}");
            return;
        }
        var pending = new PendingShopRequest(session.SessionToken, session.AccountId!, session.CharacterName!,
            session.JoinAccountIndex, frame, shopSlot, cached.ToArray());
        if (!_shopDeletePending.TryAdd(session.Id, pending))
        {
            _log.Warn($"[PersonalShop] CG/09 withheld for {NameOf(session)}: another delete is awaiting EXDS");
            return;
        }
        if (SendExUplink(frame)) Interlocked.Increment(ref _exShopUplinks);
        else _shopDeletePending.TryRemove(session.Id, out _);
    }

    private bool TryGetShopIdentity(ClientSession session, out long characterIndex)
    {
        characterIndex = -1;
        return !session.IsClosing && session.CanActInGame()
            && !string.IsNullOrWhiteSpace(session.AccountId)
            && !string.IsNullOrWhiteSpace(session.CharacterName)
            && session.JoinAccountIndex >= 0
            && TryGetSelectedShopCharacterIndex(session, out characterIndex);
    }

    private bool HandleShopDeleteReply(ExDataServerOuterProtocol.Reply reply)
    {
        if (_clientListener is null || reply.Raw.Length != 48 || reply.Session is not int id
            || !_shopDeletePending.TryGetValue(id, out PendingShopRequest? pending)
            || !_clientListener.TryGetSession(id, out ClientSession? session) || session is null) return false;
        lock (session.ActionSync)
        {
            bool correlated = session.SessionToken == pending.SessionToken && !session.IsClosing
                && session.CanActInGame() && session.JoinAccountIndex == pending.AccountIndex
                && string.Equals(session.AccountId, pending.Account, StringComparison.Ordinal)
                && string.Equals(session.CharacterName, pending.Name, StringComparison.Ordinal)
                && GameProtocol.ReadFixedString(reply.Raw.AsSpan(5, 11)) == pending.Account
                && BinaryPrimitives.ReadUInt16LittleEndian(reply.Raw.AsSpan(36, 2)) == id
                && BinaryPrimitives.ReadUInt32LittleEndian(reply.Raw.AsSpan(40, 4)) == (uint)pending.Slot
                && GameProtocol.ReadFixedString(reply.Raw.AsSpan(24, 12)) == pending.Name
                && reply.Raw.AsSpan(16, 8).SequenceEqual(pending.Request.AsSpan(16, 8));
            if (!correlated)
            {
                _shopDeletePending.TryRemove(id, out _);
                _log.Warn($"[PersonalShop] rejected uncorrelated 0x7C/01 reply for session {id}");
                return true;
            }
            if (reply.Raw[44] != 0)
            {
                _shopDeletePending.TryRemove(id, out _);
                _ = SendToClientAsync(session,
                    PersonalShopProtocol.BuildDeleteClientReply(reply.Raw, deliverySucceeded: false), marker: 0xC4);
                _log.Info($"[PersonalShop] EXDS rejected 0x7C/01 for {NameOf(session)}; shelf retained");
                return true;
            }
            if (pending.Snapshot is null)
            {
                _shopDeletePending.TryRemove(id, out _);
                _log.Warn($"[PersonalShop] 0x7C/01 succeeded without a captured shelf block for {NameOf(session)}");
                return true;
            }
            // EXDS has removed the row. Do not acknowledge or hide our cache copy
            // until every item has been durably added to the seller's Gremory case.
            StartShopWithdrawalDelivery(session, pending.Snapshot, (delivered, reason) =>
                CompleteShopWithdrawalDelivery(id, pending.SessionToken, pending, reply.Raw,
                    delivered, reason));
            return true;
        }
    }

    private void CompleteShopWithdrawalDelivery(int sessionId, long sessionToken, PendingShopRequest pending,
        byte[] deleteReply, bool delivered, string? reason)
    {
        if (_clientListener is null || !_clientListener.TryGetSession(sessionId, out ClientSession? session)
            || session is null || session.SessionToken != sessionToken) return;
        lock (session.ActionSync)
        {
            if (!_shopDeletePending.TryGetValue(sessionId, out PendingShopRequest? current)
                || !ReferenceEquals(current, pending) || session.IsClosing
                || session.JoinAccountIndex != pending.AccountIndex
                || !string.Equals(session.AccountId, pending.Account, StringComparison.Ordinal)
                || !string.Equals(session.CharacterName, pending.Name, StringComparison.Ordinal)) return;
            if (!delivered)
            {
                _log.Warn($"[PersonalShop] EXDS deleted shelf {pending.Name}/{pending.Slot}, but Gremory delivery did not complete: {reason ?? "unknown delivery failure"}. Cache retained for recovery; no success ack sent.");
                return;
            }
            if (pending.Snapshot is null
                || !_exShopSnapshots.ApplyDeleteReply(pending.Name, pending.Slot, pending.Snapshot, deleteReply))
            {
                _log.Warn($"[PersonalShop] Gremory delivery completed but shelf cache commit failed for {pending.Name}/{pending.Slot}; no success ack sent");
                return;
            }
            _shopDeletePending.TryRemove(sessionId, out _);
            _ = SendToClientAsync(session, PersonalShopProtocol.BuildDeleteClientReply(deleteReply, deliverySucceeded: true), marker: 0xC4);
            Interlocked.Increment(ref _exOuterAccepted);
        }
    }

    private bool HandleShopProfileReply(ExDataServerOuterProtocol.Reply reply)
    {
        if (_clientListener is null || reply.Raw.Length != 40 || reply.Session is not int id
            || !_shopProfilePending.TryGetValue(id, out PendingShopRequest? pending)
            || !_clientListener.TryGetSession(id, out ClientSession? session) || session is null) return false;
        lock (session.ActionSync)
        {
            bool correlated = session.SessionToken == pending.SessionToken && !session.IsClosing
                && session.CanActInGame() && session.JoinAccountIndex == pending.AccountIndex
                && string.Equals(session.AccountId, pending.Account, StringComparison.Ordinal)
                && string.Equals(session.CharacterName, pending.Name, StringComparison.Ordinal)
                && reply.Raw.AsSpan(5, 27).SequenceEqual(pending.Request.AsSpan(5, 27))
                && BinaryPrimitives.ReadUInt32LittleEndian(reply.Raw.AsSpan(32, 4))
                    == BinaryPrimitives.ReadUInt32LittleEndian(pending.Request.AsSpan(44, 4))
                && reply.Raw[36] == pending.Request[93] && reply.Raw[37] == pending.Request[94];
            _shopProfilePending.TryRemove(id, out _);
            if (!correlated)
            {
                _log.Warn($"[PersonalShop] rejected uncorrelated 0x7C/02 reply for session {id}");
                return true;
            }
            // Native sub_14027B570: branch0 closes, branch1 opens, branch2
            // refreshes information without changing +1396. Update only after correlation.
            if (reply.Raw[36] <= 1 && _objectTable?.GetUser(session.Id) is { } owner)
            { owner.TrySet("PShopOpen", reply.Raw[36] == 1); }
            _ = SendToClientAsync(session, PersonalShopProtocol.BuildProfileClientReply(reply.Raw), marker: 0xC4);
            Interlocked.Increment(ref _exOuterAccepted);
            return true;
        }
    }

}
