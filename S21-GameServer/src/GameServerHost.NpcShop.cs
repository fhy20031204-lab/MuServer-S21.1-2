using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// NPC 商店宿主面（G-34）：0x30 开店 / 0x32 买 / 0x33 卖。
/// 证据：<c>docs/evidence/gs-shop-2026-10-29/manifest.txt</c>（伪码行号逐条对应）。
///
/// <para><b>关键口径</b>：<c>C1 05 DF FF 00</c> 是**中性 ack**（成/败都发，成功靠其后是否还有回执区分）；
/// 卖成功 = <c>C1 08 30 01 ⟨金币 LE32⟩</c>；买成功 = ack + 21B <c>C1 15 DF 00 01 ⟨槽⟩ ⟨15B 外观⟩</c>
/// （+ 有期限时 12B <c>C1 0C D2 12</c>）+ 22B 金币刷新 <c>C3 16 95 FE ⟨金币 BE32⟩</c>。</para>
///
/// <para><b>未建模边界</b>：① 职业 92/96 三倍价开关（<c>dword_1444D42BC</c>）在 IDA 9.5 全量 xref 中
/// 只有读（cmp），静态未见写者 ⇒ 本构建按未激活处理（不乘）；② 商店 XML 的
/// SetOption/Harmony/Socket 只写外观字节位，不建完整选项记录；③ 特殊容器卖支（<c>[4]=1</c>）拒绝
/// （<c>sess+1288</c> 32 槽 vault 未建模）；④ 买支只有普通背包路径（LABEL_81 的缪恩/仓库直购支未建模）。
/// ★ 2026-10-30：税率源（DS <c>0x80/0x17</c> → <c>dword_14089D450</c>，含城主战盟免税）、
/// 236..238 槽 25B 通知、装备槽卖出重算已接。
/// ★ 2026-11-02 R196：商品记录按 <c>sub_14045BE30</c> 补期限三格（记录 +230/+231/+232，块 +266/+267/+268）
/// 与 <c>sub_14037A450</c> 派生链；<c>+230</c> 是限时守卫，不再由 HarmonyOption 误写。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    private ShopTable? _shopTable;

    internal ShopTable? ShopTableForTest => _shopTable;

    /// <summary>会话商店态（原生 <c>sess+800</c> 店索引 / <c>sess+806</c> tab）。</summary>
    private sealed class NpcShopState
    {
        public int ShopIndex = -1;
        public int Tab;
        public int NpcIndex = -1;
    }

    private readonly ConcurrentDictionary<int, NpcShopState> _npcShopSessions = new();

    /// <summary>城堡税收字段 —— 原版 <c>dword_14089D448/44C/450/454</c>；来源 DG <c>0x80/0x17</c> 36B 中继。</summary>
    private uint _castleTaxMoneyA;
    private uint _castleTaxMoneyB;
    private int _castleShopTaxRate;
    private uint _castleTaxMoneyC;
    private string _castleOwnerGuild = string.Empty;

    internal (int Rate, string OwnerGuild, uint Field448, uint Field44C, uint Field454) CastleTaxForTest
        => (_castleShopTaxRate, _castleOwnerGuild, _castleTaxMoneyA, _castleTaxMoneyB, _castleTaxMoneyC);

    /// <summary>
    /// 消费 DS <c>0x80/0x17</c> 36B 中继：<c>[10..11]</c> 必须等于本服 <c>MapServerGroup</c>，
    /// 随后 <c>[12..15]/[16..19]/[20..23]/[24..27]</c> 落四个 dword，<c>[28..35]</c> 为城主战盟名。
    /// 一手 <c>sub_1403423F0</c> case 0x17（<c>[CastleSiege]</c> 报文）；DS 侧同帧由
    /// <c>CSiegeBroadcast17Handler</c> 纯中继 36B。
    /// </summary>
    internal bool TryHandleCastleSiegeTaxReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0x80 || header.SubHead != 0x17) { return false; }
        if (raw.Length < 0x24)
        {
            _log.Warn($"[CastleSiege] 0x80/17 only {raw.Length}B (< 36) ⇒ ignored");
            return true;
        }

        ushort group = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10, 2));
        if (group != (ushort)_config.MapServerGroup) { return true; }

        _castleTaxMoneyA = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(12, 4));
        _castleTaxMoneyB = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(16, 4));
        uint rate = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(20, 4));
        _castleTaxMoneyC = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(24, 4));
        _castleShopTaxRate = (int)Math.Min(rate, 255u);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ReadOnlySpan<byte> name = raw.AsSpan(28, 8);
        int end = name.IndexOf((byte)0);
        _castleOwnerGuild = Encoding.GetEncoding("GBK").GetString(name[..(end < 0 ? name.Length : end)]);
        _log.Info($"[CastleSiege] 0x80/17 group={group}: tax={_castleShopTaxRate}% " +
                  $"owner=\"{_castleOwnerGuild}\" fields={_castleTaxMoneyA}/{_castleTaxMoneyB}/{_castleTaxMoneyC}");
        return true;
    }

    /// <summary>商店税率 = 原版 <c>sub_1401B5070</c>：默认城堡税；城主战盟成员免/零税。</summary>
    private int NpcShopTaxRateFor(ClientSession session)
    {
        if (_castleShopTaxRate <= 0) { return Math.Max(0, _castleShopTaxRate); }
        if (_castleOwnerGuild.Length > 0
            && Guilds.TryGetBinding((ushort)session.Id, out GuildPlayerBinding binding)
            && binding.GuildNumber > 0
            && Guilds.TryGetGuildByNumber(binding.GuildNumber, out GuildEntry guild)
            && string.Equals(guild.Name, _castleOwnerGuild, StringComparison.Ordinal))
        {
            return 0;
        }

        return _castleShopTaxRate;
    }

    /// <summary>商店 XML 目录解析：配置目录优先，其次 BaseDirectory/Data/Shop，最后 ShopManager 同级 Shop\。</summary>
    private string ResolveShopDirectory(string shopManagerPath)
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, _config.ShopDataPath),
            Path.Combine(AppContext.BaseDirectory, "Data", "Shop"),
            Path.Combine(Path.GetDirectoryName(shopManagerPath) ?? AppContext.BaseDirectory, "Shop"),
        ];
        foreach (string candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return candidates[0];
    }

    // ================================================================
    //  0x30 CNpcTalk —— 开店三连帧
    // ================================================================

    /// <summary>
    /// CG 0x30 开店：帧 <c>C1 05 30 ⟨objHi⟩ ⟨objLo⟩</c>。五重门 → NPC 对象（Type=3、活、同图、≤5 格）
    /// → 按 <c>ShopManager</c> 解析店号（无店 ⇒ 静默，原生 <c>NPC+804 = -1</c> 同态）。
    /// 成功 ⇒ <c>C3 0C B2</c>（12B）+ 商品表 <c>C2 31</c>（tab 1）+ <c>C1 06 53 07 02 ⟨税率⟩</c>。
    /// </summary>
    internal bool TryHandleNpcShopOpen(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 5 || frame[2] != WarehouseProtocol.ClientNpcTalk)
        {
            return false;
        }

        if (_shopTable is null || _shopTable.ShopCount == 0)
        {
            return false; // 无数据 ⇒ 交回原链路（与仓库 NPC 的过滤互不干扰）
        }

        int npcIndex = (frame[3] << 8) | frame[4];
        GameObject? npc = _objectTable?.GetUser(npcIndex);
        if (npc is null || !npc.IsAlive
            || GetGoInt(npc, "Type") != GameObject.ObjectTypeNpc
            || !npc.TryGet("Class", out object? classRaw) || classRaw is null
            || !npc.TryGet("Map", out object? mapRaw) || mapRaw is null
            || Convert.ToInt32(mapRaw) != session.MapNumber
            || session.Attributes is not { } attrs
            || Math.Abs(GetGoInt(npc, "X") - attrs.PositionX) > 5
            || Math.Abs(GetGoInt(npc, "Y") - attrs.PositionY) > 5)
        {
            return false;
        }

        int shopIndex = _shopTable.ResolveShopIndex(Convert.ToInt32(classRaw), session.MapNumber,
            GetGoInt(npc, "X"), GetGoInt(npc, "Y"));
        if (shopIndex < 0 || !_shopTable.TryGetShop(shopIndex, out ShopTable.Shop shop) || shop.Tabs.Count == 0)
        {
            _log.Info($"[Shop] session {session.Id}: 0x30 NPC {npcIndex}（Class={classRaw}）无对应商店 ⇒ 静默（原版 +804=-1 同态）");
            return false;
        }

        // 原生 0x30 收尾派发 BridgeFunction_OnNpcTalk；返回 1 = 脚本接管 ⇒ 不开店。
        if (DispatchLuaHook(LuaHook.NpcTalk, session.Id, npcIndex) != 0)
        {
            _log.Info($"[Shop] session {session.Id}: 0x30 NPC {npcIndex} 被 Lua OnNpcTalk 接管 ⇒ 不开店");
            return true;
        }

        _npcShopSessions[session.Id] = new NpcShopState { ShopIndex = shopIndex, Tab = 1, NpcIndex = npcIndex };
        _log.Info($"[Shop] session {session.Id}: 0x30 NPC {npcIndex} → 店 {shopIndex}（{shop.Tabs.Count} tab）⇒ 三连帧");
        SendShopOpenFrames(session, shop);
        return true;
    }

    internal bool TryHandleNpcShopTabChange(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!WarehouseProtocol.TryParseNpcShopTabChange(frame, out var request)) { return false; }
        if (!_npcShopSessions.TryGetValue(session.Id, out NpcShopState? state)) { return true; }
        int npcIndex = request.NpcIndex;
        int tabIndex = request.TabIndex;
        GameObject? npc = _objectTable?.GetUser(npcIndex);
        if (npc is null || !npc.IsAlive || GetGoInt(npc, "Type") != GameObject.ObjectTypeNpc
            || !npc.TryGet("Class", out object? classRaw) || classRaw is null
            || !npc.TryGet("Map", out object? mapRaw) || mapRaw is null
            || Convert.ToInt32(mapRaw) != session.MapNumber || session.Attributes is not { } attrs
            || Math.Abs(GetGoInt(npc, "X") - attrs.PositionX) > 5
            || Math.Abs(GetGoInt(npc, "Y") - attrs.PositionY) > 5) { return true; }
        int resolved = _shopTable?.ResolveShopIndex(Convert.ToInt32(classRaw), session.MapNumber,
            GetGoInt(npc, "X"), GetGoInt(npc, "Y")) ?? -1;
        if (resolved != state.ShopIndex || _shopTable is null
            || !_shopTable.TryGetShop(state.ShopIndex, out ShopTable.Shop shop)
            || !shop.Tabs.TryGetValue(tabIndex, out ShopTable.ShopTab? tab)) { return true; }
        state.Tab = tabIndex;
        state.NpcIndex = npcIndex;
        SendShopList(session, tabIndex, tab);
        return true;
    }

    internal bool TryHandleNpcShopClose(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3 || frame[2] != WarehouseProtocol.ClientNpcTalkClose) { return false; }
        _npcShopSessions.TryRemove(session.Id, out _);
        return true;
    }

    private void SendShopList(ClientSession session, int tabIndex, ShopTable.ShopTab tab)
    {
        var entries = new List<(int Position, byte[] Appearance15)>(tab.Count);
        for (int position = 0; position < tab.Count; position++)
        {
            if (tab.Slots[position] is not { } item) { continue; }
            ItemSlot record = BuildShopItemRecord(item, basePrice: 0f, _itemTable);
            entries.Add((position, record.EncodeAppearance15()));
        }
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildShopList(tabIndex, entries));
    }

    private void SendShopOpenFrames(ClientSession session, ShopTable.Shop shop)
    {
        // ① 12B C3 0C B2 00（[3..10] 原版未写 ⇒ 0；[11] = tab 数）
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildShopOpenAck(shop.Tabs.Count), 0xC3);

        // ② 商品表：本构建只发 tab 1（原生 sess+806 只写 0/1，见取证 §3.4）。
        int tabIndex = shop.Tabs.ContainsKey(1) ? 1 : shop.Tabs.Keys.First();
        ShopTable.ShopTab tab = shop.Tabs[tabIndex];
        SendShopList(session, tabIndex, tab);

        // 期限商品附加帧（原生紧跟 ②，逐件；到期 = now + Duration）
        uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        for (int position = 0; position < tab.Count; position++)
        {
            if (tab.Slots[position] is { Duration: > 0 } expiring)
            {
                _ = SendToClientAsync(session,
                    ItemFamilyProtocol.BuildShopExpiry(expiring.Index, position, now + (uint)expiring.Duration));
            }
        }

        // ③ 6B C1 06 53 07 02 ⟨税率⟩
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildShopTax((byte)Math.Clamp(NpcShopTaxRateFor(session), 0, 255)));
    }

    // ================================================================
    //  0x32 CGItemBuyRecv —— 买
    // ================================================================

    /// <summary>
    /// 买：门序 = 已开店 → tab/位取商品 → 计价（基准价 + 税）→ 金币门 → 背包空间 → 入包 → 扣钱 → 帧。
    /// 失败**仍发 5B ack**（原版 LABEL_126；客户端靠其后无回执判失败）。
    /// </summary>
    internal void HandleNpcShopBuy(ClientSession session, in ItemFamilyProtocol.BuyRequest request)
    {
        if (_shopTable is null
            || !_npcShopSessions.TryGetValue(session.Id, out NpcShopState? state) || state.ShopIndex < 0
            || !_shopTable.TryGetShop(state.ShopIndex, out ShopTable.Shop shop)
            || !shop.Tabs.TryGetValue(request.Key, out ShopTable.ShopTab? tab)
            || request.Position < 0 || request.Position >= tab.Count
            || tab.Slots[request.Position] is not { } item)
        {
            _log.Info($"[ShopBuy] session {session.Id}: pos={request.Position} tab={request.Key} 无此商品/未开店 ⇒ 5B ack");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildBuyReject());
            return;
        }

        int basePrice = ShopItemBasePrice(item, stackLevel: item.Level);
        int taxRate = NpcShopTaxRateFor(session);
        int tax = (int)((float)taxRate * basePrice / 100f);
        int price = Math.Max(0, basePrice + tax);

        if (session.Money < price)
        {
            _log.Info($"[ShopBuy] session {session.Id}: 金币 {session.Money} < 售价 {price} ⇒ 5B ack");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildBuyReject());
            return;
        }

        if (!_itemTable.TryGetSize((ushort)item.Index, out int width, out int height))
        {
            _log.Warn($"[ShopBuy] session {session.Id}: item=0x{item.Index:X4} 不在 544B 物品表 ⇒ 5B ack");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildBuyReject());
            return;
        }

        ItemSlot[]? inventory = session.Inventory;
        int slot = session.Grid.TryAllocate(width, height, session.InventoryLevel);
        if (inventory is null || slot < 0)
        {
            _log.Info($"[ShopBuy] session {session.Id}: {width}×{height} 放不下 ⇒ 5B ack（原版 inventory full）");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildBuyReject());
            return;
        }

        ItemSlot record = BuildShopItemRecord(item, basePrice, _itemTable);
        // 原生 sub_14037A450 Convert 链同款：+136/+132 按 10/100 两档取整重写（+132 = 未取整原值 /3 再取整）。
        if (_itemValueTable.IsLoaded) { _itemValueTable.ApplySlotPrice(record, _itemTable); }
        record.EquipmentOccupiedFlag = 1;
        inventory[slot].CopyFrom(record.Raw);

        long moneyAfter = Math.Max(0, session.Money - price);
        session.Money = moneyAfter;

        // 成功：① ack ② 21B 回执 ③ 期限帧（如有）④ 金币刷新
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildBuyReject());
        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildBuyReceipt((byte)slot, record.EncodeAppearance15()));
        if (item.Duration > 0)
        {
            uint expireAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (uint)item.Duration;
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildShopExpiry(item.Index, slot, expireAt));
        }

        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildGoldUpdate((uint)moneyAfter), 0xC3);
        _log.Info(
            $"[ShopBuy] session {session.Id}: item=0x{item.Index:X4} Lv{item.Level} ⇒ 槽 {slot}，扣 {price}" +
            $"（基准 {basePrice} + 税 {tax}），金币 {moneyAfter}");
    }

    // ================================================================
    //  0x33 CGItemSellRecv —— 卖
    // ================================================================

    /// <summary>
    /// 卖：已开店 → 槽域门（与 0x23 Drop 同判据）→ 槽非空 → 计价（普通 = 基准价/3；特例固定价）
    /// → 入账（≤2e9）→ 清槽 + 释放占位 → <c>C1 08 30 01 ⟨金币⟩</c>。
    /// 特殊容器支（<c>[4]=1</c>）未建模 ⇒ 8B 失败帧。
    /// </summary>
    internal void HandleNpcShopSell(ClientSession session, in ItemFamilyProtocol.SellRequest request)
    {
        int shopIndex = _npcShopSessions.TryGetValue(session.Id, out NpcShopState? state) ? state.ShopIndex : -1;
        ItemSlot[]? inventory = session.Inventory;
        if (shopIndex < 0 || request.Flag == 1 || inventory is null
            || ItemFamilyProtocol.IsRejectedSellSlot(request.Slot, request.Flag)
            || request.Slot < 0 || request.Slot >= inventory.Length
            || inventory[request.Slot].ItemIndex > 0x2BFF)
        {
            _log.Info(
                $"[ShopSell] session {session.Id}: slot={request.Slot} flag={request.Flag} shop={shopIndex} " +
                "⇒ 门拒/特殊容器未建模 ⇒ 8B C1 08 30 00");
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildSellResult(false, 0));
            return;
        }

        ItemSlot record = inventory[request.Slot];
        int itemIndex = record.ItemIndex;
        ItemEntry? entry = _itemTable.Find((ushort)itemIndex);
        // 25B 通知的源字段必须在清槽前抓（原生在 sub_140391CB0 清槽前读取同一 312B 记录）。
        byte[] appearance15 = record.EncodeAppearance15();
        ushort level = record.Level;
        byte data255 = record.GetByte(255);
        byte data276 = record.GetByte(276);
        byte data278 = record.GetByte(278);
        int price = ShopItemSellPrice(record);
        long moneyAfter = Math.Min(2_000_000_000L, session.Money + price);
        session.Money = moneyAfter;

        int slot = request.Slot;
        _itemTable.TryGetSize((ushort)itemIndex, out int width, out int height);
        if (!session.Grid.Release(slot, width, height))
        {
            _log.Warn($"[ShopSell] session {session.Id}: 槽 {slot} 占位释放失败（继续，槽已清）");
        }

        record.ClearInPlace();

        // 原生 sub_140391CB0：槽 ∈[0,11] 先走装备摘除/属性重算，再发 8B 结果。
        if (slot < 12)
        {
            RecalculateEquipmentAfterMove(session, (ushort)slot, (ushort)slot);
        }

        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildSellResult(true, (uint)moneyAfter));
        if (slot is >= 236 and <= 238)
        {
            ushort extra = 0x00FF;
            if (entry is { ItemGroup: 6, KindA: 106 } && data255 != 0xFF)
            {
                extra = (ushort)(data276 | (data278 << 8));
            }
            byte elemental = 0;
            if (session.Type == SessionType.Player && _objectTable?.GetUser(session.Id) is { } entity)
            {
                elemental = (byte)GetGoInt(entity, "ElementalAttribute");
            }
            byte[] notify = ItemFamilyProtocol.BuildSellSlotNotify25(session.Id, (byte)slot, appearance15,
                level, elemental, extra);
            bool selfNotify = itemIndex is (>= 6658 and <= 6660) or 10487 or 6693
                || entry is { ItemGroup: 20, KindA: 79 } or { ItemGroup: 6, KindA: 106 };
            if (selfNotify && session.Type == SessionType.Player)
            {
                _ = SendToClientAsync(session, notify);
            }
            int observers = ViewportTables.BroadcastSeenBy(session.Id, notify);
            _log.Info($"[ShopSell] session {session.Id}: 槽 {slot} 25B C1 19 25 ⇒ self={selfNotify} observers={observers}");
        }

        _log.Info($"[ShopSell] session {session.Id}: slot={slot} item=0x{itemIndex:X4} ⇒ +{price}，金币 {moneyAfter}");
    }

    // ================================================================
    //  共用件
    // ================================================================

    /// <summary>台架探针：指定店/tab/位的基准价（无该位 ⇒ -1）。</summary>
    internal int NpcShopItemPriceForTest(int shopIndex, int tab, int position)
    {
        if (_shopTable is null || !_shopTable.TryGetShop(shopIndex, out ShopTable.Shop shop)
            || !shop.Tabs.TryGetValue(tab, out ShopTable.ShopTab? shopTab)
            || position < 0 || position >= shopTab.Count
            || shopTab.Slots[position] is not { } item)
        {
            return -1;
        }

        return ShopItemBasePrice(item, item.Level);
    }

    internal byte[]? NpcShopItemAppearanceForTest(int shopIndex, int tab, int position)
    {
        if (_shopTable is null || !_shopTable.TryGetShop(shopIndex, out ShopTable.Shop shop)
            || !shop.Tabs.TryGetValue(tab, out ShopTable.ShopTab? shopTab)
            || position < 0 || position >= shopTab.Count || shopTab.Slots[position] is not { } item)
        { return null; }
        return BuildShopItemRecord(item, 0f, _itemTable).EncodeAppearance15();
    }

    /// <summary>台架探针：按店/tab/位造 312B 商品记录（无该位 ⇒ null）。</summary>
    internal ItemSlot? NpcShopItemRecordForTest(int shopIndex, int tab, int position)
    {
        if (_shopTable is null || !_shopTable.TryGetShop(shopIndex, out ShopTable.Shop shop)
            || !shop.Tabs.TryGetValue(tab, out ShopTable.ShopTab? shopTab)
            || position < 0 || position >= shopTab.Count || shopTab.Slots[position] is not { } item)
        { return null; }
        return BuildShopItemRecord(item, 0f, _itemTable);
    }

    /// <summary>台架探针：会话商店态（未开店 ⇒ (-1, 0)）。</summary>
    internal (int ShopIndex, int Tab) NpcShopStateForTest(ClientSession session)
        => _npcShopSessions.TryGetValue(session.Id, out NpcShopState? state)
            ? (state.ShopIndex, state.Tab) : (-1, 0);

    /// <summary>台架探针（静态）：按商品项造 312B 记录（含期限三格与 <c>sub_14037A450</c> 派生链）。</summary>
    internal static ItemSlot BuildShopItemRecordForTest(ShopTable.ShopItem item, float basePrice, ItemTable table)
        => BuildShopItemRecord(item, basePrice, table);

    /// <summary>台架探针：当前会话适用的商店税率（含城主战盟免税）。</summary>
    internal int NpcShopTaxRateForTest(ClientSession session) => NpcShopTaxRateFor(session);

    /// <summary>
    /// 按商店项造 312B 记录（外观字节与 <see cref="ItemSlot.EncodeAppearance15"/> 的读点对齐）。
    /// 写入序照原生 <c>sub_14045BE30</c>：等级/耐久 → 期限三格 → <c>sub_14037A450</c>
    /// （本仓 <see cref="ItemDurability.ApplySlotDerivation"/>）派生 +40/+204..+220/+261/+226。
    /// <para>★ 证据 <c>manifest.txt</c> §2 的 <c>+42/+44/+72/+266/+267/+268</c> 是**块基址**偏移
    /// （记录 = 块 + 36）⇒ 记录 <c>+6/+8/+36/+230/+231/+232</c>；其中 <c>+230</c> 正是
    /// 0x22 Get / 0x23 Drop 的「限时道具」守卫。</para>
    /// </summary>
    private static ItemSlot BuildShopItemRecord(ShopTable.ShopItem item, float basePrice, ItemTable table)
    {
        ItemSlot record = ItemSlot.CreateCleared();
        record.ItemIndex = (ushort)item.Index;
        record.Level = (ushort)Math.Clamp(item.Level, 0, 15);
        record.Durability = item.Durability;
        ItemEntry? tableEntry = table.Find((ushort)item.Index);
        record.Flag200 = tableEntry is { Skill: not 0 } ? (byte)Math.Clamp(item.Skill, 0, 0xFF) : (byte)0;
        record.Flag201 = (byte)Math.Clamp(item.Luck, 0, 0xFF);
        record.Flag202 = (byte)Math.Clamp(item.Option, 0, 0xFF);
        record.Flag203 = (byte)Math.Clamp(item.Excellent, 0, 0x3F);
        // 原生 sub_14045BE30 → sub_14037A450 的实参序列（2026-11-02 R196 反汇编定案）：
        //   37A450 a7←SetOption · a8←HarmonyOption · a9←OptionEx · a10←SocketOption0..4
        //   a11←SocketOptionBonus · a12←SocketOptionEx0..2 · a13←HarmonyOptionEx0..2
        // ★ 中间层自己的 a11(v315) 不向下传，故伪码里该局部无赋值；不要把它当 +248 来源。
        record.Flag226 = (byte)Math.Clamp(item.SetOption, 0, 0xFF);
        record.SetByte(248, (byte)Math.Clamp(item.HarmonyOption, 0, 0xFF)); // +248 ← a8
        record.SetByte(254, (byte)Math.Clamp(item.OptionEx, 0, 0xFF));      // +254 ← a9
        for (int i = 0; i < item.SocketOptions.Length && i < 5; i++)
        {
            if (item.SocketOptions[i] >= 0)
            {
                record.SetByte(255 + i, (byte)Math.Clamp(item.SocketOptions[i], 0, 0xFF));
            }
        }

        if (item.SocketOptionBonus >= 0)
        {
            record.SetByte(260, (byte)Math.Clamp(item.SocketOptionBonus, 0, 0xFF)); // +260 ← a11
        }

        for (int i = 0; i < item.SocketExOptions.Length && i < 3; i++)
        {
            record.SetByte(272 + i, (byte)item.SocketExOptions[i]);   // -1 ⇒ 0xFF（清空值同）
        }

        for (int i = 0; i < item.HarmonyExOptions.Length && i < 3; i++)
        {
            record.SetUInt16(276 + 2 * i, (ushort)item.HarmonyExOptions[i]); // -1 ⇒ 0xFFFF
        }

        record.SetSingle(36, item.Durability);

        // 期限：记录 +230/+231 = 有期限标志，+232 = Duration 秒（原生块 +266/+267/+268）。
        byte periodic = item.Duration > 0 ? (byte)1 : (byte)0;
        record.Flag230 = periodic;
        record.SetByte(231, periodic);
        record.SetDword(232, item.Duration > 0 ? (uint)item.Duration : 0u);

        ItemDurability.ApplySlotDerivation(record, table);
        record.SetSingle(136, basePrice);                       // 基准价（+136）
        record.SetSingle(132, basePrice / 3f);                  // 卖价（+132 = 基准价/3）
        return record;
    }

    /// <summary>基准价 = Item.xml Value × ItemValue.txt 覆盖（与 0x34 修理同源）。</summary>
    private int ShopItemBasePrice(ShopTable.ShopItem item, int stackLevel)
    {
        ItemEntry? entry = _itemTable.Find((ushort)item.Index);
        if (entry is not ItemEntry tableEntry || tableEntry.Index <= 0)
        {
            return 0;
        }

        return _itemValueTable.ResolvePrice(item.Index, stackLevel, item.Excellent, item.Durability,
            tableEntry.ItemOverlap > 0, tableEntry.Value);
    }

    /// <summary>
    /// 卖价：普通 = 记录 +132（= 基准价/3）；特例固定价（原生 <c>sub_14037E1D0</c>）：
    /// 6660 ⇒ 2,000,000×(记录+240) · 6661 ⇒ 1,000,000×(记录+240) · 10487..10490/10496 ⇒ 1,000,000。
    /// </summary>
    private static int ShopItemSellPrice(ItemSlot record)
    {
        int itemIndex = record.ItemIndex;
        int multiplier = (int)Math.Min(int.MaxValue, record.GetDword(240));
        if (itemIndex == 6660) { return (int)Math.Min(int.MaxValue, 2_000_000L * multiplier); }
        if (itemIndex == 6661) { return (int)Math.Min(int.MaxValue, 1_000_000L * multiplier); }
        if (itemIndex is >= 10487 and <= 10490 or 10496) { return 1_000_000; }

        float sell = record.GetDword(132) == 0 ? 0 : BinaryPrimitives.ReadSingleLittleEndian(record.Raw.Slice(132, 4));
        if (sell > 0)
        {
            return (int)Math.Min(int.MaxValue, sell);
        }

        return 0;
    }
}
