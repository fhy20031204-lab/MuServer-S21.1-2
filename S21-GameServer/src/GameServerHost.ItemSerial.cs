using System.Buffers.Binary;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private readonly ItemSerialRequests _itemSerialRequests = new();
    private Item380TypeTable _item380Types = Item380TypeTable.Empty;
    internal IBagRandom OrdinaryItemDropRandom { get; set; } = SharedBagRandom.Instance;

    internal bool RequestQuestItemDrop(ClientSession session, GameObject entity,
        QuestObjectiveHooks.QuestItemDropRequest quest, uint now)
    {
        // Ordinary quest items in the deployed table have no socket/set/period/muun options.
        // Keep this path limited to that evidenced subset until those constructors are ported.
        if ((uint)quest.ItemIndex > ItemRecordDecoder.ItemIndexMax || (quest.ItemIndex >> 9) != 14
            || _itemTable.Find((ushort)quest.ItemIndex) is not { ItemGroup: 0 }
            || quest.NewOption != 0 || !_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected)
        {
            ClearQuestDropReference(entity, (ushort)quest.ItemIndex);
            _log.Warn($"[ItemSerial] quest drop unavailable: item={quest.ItemIndex}, DataServer connected={dsConnected()}");
            return false;
        }
        var drop = new ItemSerialProtocol.Drop(quest.ItemIndex, quest.ItemLevel, quest.Option1,
            quest.Option2, quest.Option3, quest.NewOption, quest.Map, quest.X, quest.Y, session.Id, 22);
        if (!_itemSerialRequests.TryBegin(session, drop, _itemTable, now, out var pending))
        {
            _log.Warn($"[ItemSerial] create already pending: session={session.Id}");
            return false;
        }
        if (ds.TrySendToUpstream(pending!.Request)) { return true; }
        _itemSerialRequests.Cancel(session);
        ClearQuestDropReference(entity, (ushort)quest.ItemIndex);
        return false;

        bool dsConnected() => _upstreams.TryGetValue("DataServer", out var upstream) && upstream.Connected;
    }

    /// <summary>
    /// ★ G-02：怪物<b>普通随机掉落</b>的取号请求 —— 原版 <c>sub_1403C1540</c> 尾段
    /// （<c>:1034</c> 调 <c>sub_14034CF90</c>，回程 <c>sub_14034B160</c> 的 <b>default 支</b>落地）。
    /// 决策顺序：独立套装门 → 卓越门/候选等级减25 → 候选池抽取 → ItemRate → 选项/Set/socket → 07/00。
    /// <para>落物<b>复用</b>既有 <see cref="HandleItemSerialReply"/> → <see cref="MapGroundItems.TryInsert"/>，
    /// 不开第二条地面路径（缺口总账 §十.4 的硬约束）。</para>
    /// <para>返回 <c>false</c> = 本次不出物品，调用方继续走金币链
    /// （原生同形：物品支命中即 <c>return</c>，未命中落到 <c>LABEL_296</c> 金币支）。</para>
    /// </summary>
    internal bool RequestOrdinaryItemDrop(ClientSession session, GameObject entity, MonsterKilled killed, uint now)
    {
        if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) { return false; }
        // sub_1403C1540:311 —— 活动图整函数直接 return（18..23 血色 / 53 恶魔广场 / 97 / 139）。
        // 这里只控制普通物品；金币由调用方独立结算，活动控制器余支另有登记。
        if (killed.Map is (>= 18 and <= 23) or 53 or 97 or 139) { return false; }
        int monsterLevel = killed.Definition.Level;
        IBagRandom random = OrdinaryItemDropRandom;
        MonsterRewardMapRates.Rates mapRates = _monsterRewardMapRates.ForMap(killed.Map);
        // sub_1403C1540:805-820: map Set drop precedes excellent and ordinary rolls.
        if (monsterLevel >= 25 && EventItemBagExRoll.Mod(random.Next(), 1_000_000) < mapRates.Set)
        {
            if (ItemSerialOptionGenerator.TryGenerateMapSetDrop(_itemTable, _itemSetTypeTable,
                _itemOptionRates, random, killed.Map, killed.X, killed.Y, session.Id, out var setDrop))
            { SubmitMonsterItemDrop(session, setDrop!, now); }
            // The native caller returns even when the independent set pool is empty.
            return true;
        }
        // sub_1403C1540:823-832: excellent is decided BEFORE selecting the level bucket.
        // BonusManager(type4) rate adjustment remains a separate unimplemented G-21 dependency.
        bool excellent = monsterLevel >= 25
            && EventItemBagExRoll.Mod(random.Next(), 1_000_000) < mapRates.Excellent;
        int poolLevel = excellent ? monsterLevel - 25 : monsterLevel;
        // sub_1403C1540:847 —— (unsigned)level > 0x257 ⇒ 只掉金（候选池只有 600 级桶）。
        if ((uint)poolLevel >= ItemDropPool.LevelCount) { return false; }

        // sub_1403C1540:849-899 —— 桶内过滤后等概率抽取；空桶 ⇒ 只掉金。
        int itemIndex = _itemDropPool.Pick(poolLevel, random.Next(), excellent, mapRates.Socket != 0);
        if (itemIndex < 0) { return false; }

        // sub_1403C1540:759-780 的阈值算式。装备加成@2592 与 ItemDropRate@3136：
        // 原生 sub_1404A79C0 把 +3136 初值置 **100**、+2592 置 0（后者由 sub_1403537F0/140354C90
        // 的穿脱装聚合增减）。本仓两者皆无写者 ⇒ 按金币支既有约定以常量 100 顶初值（G-21 同族挂账）。
        int account = Math.Clamp(GetGoInt(entity, "AccountLevel"), 0, 3);
        long playerRate = 100L + GetGoInt(entity, "ItemDropRate") + ShadowRate(entity, 2592);
        int threshold = MonsterRewards.ItemDropThreshold(
            mapRates.Item, _config.ItemDropRates[account], playerRate);

        // sub_1403C1540:901-908 —— 除数 = 怪物 ItemRate(+990)，为 0 时兜 1。
        int itemRate = killed.Definition.Fields.GetValueOrDefault("ItemRate");
        if (!MonsterRewards.ItemDropRollSucceeds(itemRate,
                EventItemBagExRoll.Mod(random.Next(), Math.Max(1, itemRate)), threshold)) { return false; }

        // All six option sections share row v115, not just the excellent count section.
        int row = excellent ? 1 : ItemOptionRateTable.RowCommon;
        int Draw(int section) => _itemOptionRates.HasRow(section, row)
            ? _itemOptionRates.Roll(section, row, random) : 0;
        int level = MonsterRewards.OrdinaryDropLevel(itemIndex, Draw(ItemOptionRateTable.SectionLevel));
        int skill = Draw(ItemOptionRateTable.SectionSkill);
        int luck = Draw(ItemOptionRateTable.SectionLuck);
        int option = Draw(ItemOptionRateTable.SectionJewelOfLife);
        int requestedExcellent = Draw(ItemOptionRateTable.SectionExcellent);
        int requestedSet = Draw(ItemOptionRateTable.SectionSet);
        var itemEntry = _itemTable.Find((ushort)itemIndex)!.Value;
        int socketRow = ItemSerialOptionGenerator.SocketRateRow(itemEntry);
        int socketCount = _itemOptionRates.HasRow(ItemOptionRateTable.SectionSocket, socketRow)
            ? _itemOptionRates.Roll(ItemOptionRateTable.SectionSocket, socketRow, random) : 0;
        int excellentMask = itemIndex < 6144
            ? EventItemBagExRoll.RollExcellentMask(itemIndex, itemEntry, requestedExcellent, random) : 0;
        if (itemIndex >= 6144) { skill = luck = 0; }
        byte setOption = ItemSerialOptionGenerator.GenerateSetOption(itemIndex, requestedSet, _itemSetTypeTable, random);
        byte[] sockets = ItemSerialOptionGenerator.BuildSocketOptions(itemIndex, itemEntry, socketCount);
        var drop = new ItemSerialProtocol.Drop(itemIndex, level, skill, luck, option,
            excellentMask, killed.Map, killed.X, killed.Y, session.Id, ItemSerialProtocol.DropTypeMonsterOrdinary,
            SetOption: setOption, SocketOptions: sockets);
        return SubmitMonsterItemDrop(session, drop, now);
    }

    private bool SubmitMonsterItemDrop(ClientSession session, ItemSerialProtocol.Drop drop, uint now)
    {
        if (!_itemSerialRequests.TryBegin(session, drop, _itemTable, now, out var pending))
        {
            // 每会话只允许一个在途 07（该帧无 nonce）。原生无此节流 ⇒ 登记偏差：
            // 高频连杀时后续掉落被吞，改走金币链而不是排队。
            _log.Warn($"[ItemDrop] create pending, ordinary drop skipped: session={session.Id} item={drop.ItemIndex}");
            return false;
        }
        if (_upstreams.TryGetValue("DataServer", out var ds) && ds.TrySendToUpstream(pending!.Request))
        {
            Interlocked.Increment(ref _monsterItemDropsRequested);
            return true;
        }
        _itemSerialRequests.Cancel(session);
        return false;
    }

    /// <summary>
    /// 0x24 满堆换码的新件取号（目的地 235 = 背包直投）。原版在 <c>sub_140392170</c> 内
    /// 调 <c>sub_14034CF90(..., 235, ...)</c>，生成本地队列后必然受理；本仓 DS 断线时返回
    /// <c>false</c>，调用方退回「保留满堆 + 8B 数量帧」。
    /// </summary>
    private bool SubmitInventoryCreate(ClientSession session, ItemSerialProtocol.Drop drop)
    {
        if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) { return false; }
        if (!_itemSerialRequests.TryBegin(session, drop, _itemTable,
            unchecked((uint)Environment.TickCount64), out var pending))
        {
            _log.Warn($"[ItemMove] 换码取号已有在途请求，保留满堆: session={session.Id} item={drop.ItemIndex}");
            return false;
        }
        if (ds.TrySendToUpstream(pending!.Request)) { return true; }
        _itemSerialRequests.Cancel(session);
        return false;
    }

    /// <summary>读对象存储里一个<b>未进属性表</b>的裸偏移（与 <c>RewardPlan.cs</c> 的 <c>Read(offset)</c> 同形）。</summary>
    private static int ShadowRate(GameObject entity, int offset) =>
        GameObjectStorage.TryGetI32(entity, offset, out int value) ? value : 0;

    /// <summary>★ G-02 台架访问器：候选池（<c>sub_1403D8AC0</c> 的等价物）。</summary>
    internal ItemDropPool DropPoolForTest => _itemDropPool;

    /// <summary>★ G-02 台架访问器：已发出的普通掉落取号请求数（请求与落地隔着 DS 回程，故与地面槽分开记）。</summary>
    internal long MonsterItemDropsRequested => Interlocked.Read(ref _monsterItemDropsRequested);

    internal void HandleItemSerialReply(byte[] raw)    {
        if (!ItemSerialProtocol.IsReply(raw)) { _log.Warn("[ItemSerial] malformed 07 reply"); return; }
        int id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10, 2));
        if (_clientListener is null || !_clientListener.TryGetSession(id, out var session) || session is null) { return; }
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame()
                || !_itemSerialRequests.TryComplete(session, raw, unchecked((uint)Environment.TickCount64),
                    out var pending, out uint serial))
            { _log.Warn($"[ItemSerial] unsolicited/stale/mismatched reply: session={id}"); return; }
            if (_objectTable?.GetUser(id) is not { } entity) { return; }
            var drop = pending!.Drop;
            if (serial == 0)
            {
                ClearQuestDropReference(entity, (ushort)drop.ItemIndex);
                _log.Warn($"[ItemSerial] blocked or zero serial: item={drop.ItemIndex} session={id}");
                ContinueItemSerialBatch(session);
                return;
            }
            // ★ reply[34] == 235：背包直投（原版 sub_14034B160 case 235）。
            //   放格 = sub_140391710（等级/列/行/分区上限，见 InventoryGrid）；
            //   落格后发 22B 外观帧（sub_14039CD40）；有选项再发 18B（sub_14024CC00）；
            //   reply[60..63] 非 0 追加 12B（315755713 = C1 0C D2 12）。
            if (drop.Map == ItemSerialProtocol.InventoryDestination)
            {
                ItemSlot direct = ItemSerialProtocol.BuildItem(drop, serial, raw[43], _itemTable);
                ItemSlot[]? directInventory = session.Inventory;
                if (directInventory is null
                    || !_itemTable.TryGetSize(direct.ItemIndex, out int directWidth, out int directHeight))
                {
                    _log.Warn($"[ItemSerial] 235 直投：背包/尺寸不可用 item={drop.ItemIndex} session={id}");
                    ContinueItemSerialBatch(session);
                    return;
                }

                int directSlot = session.Grid.TryAllocate(directWidth, directHeight, session.InventoryLevel);
                if (directSlot < 0)
                {
                    // 原版放不下时 235 支同样不发帧（sub_140391710 返回 0xFF）。
                    _log.Warn($"[ItemSerial] 235 直投：背包已满 item={drop.ItemIndex} session={id} ⇒ 不发帧");
                    ContinueItemSerialBatch(session);
                    return;
                }

                directInventory[directSlot].CopyFrom(direct.Raw);
                _ = SendToClientAsync(session,
                    ItemFamilyProtocol.BuildGetReply((byte)directSlot, direct.EncodeAppearance15()));
                if (ItemFamilyProtocol.HasDirectInsertOptions(direct))
                {
                    _ = SendToClientAsync(session,
                        ItemFamilyProtocol.BuildDirectInsertOptionFrame((byte)directSlot, direct));
                }

                int extraNotify = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(60, 4));
                if (extraNotify != 0)
                {
                    _ = SendToClientAsync(session,
                        ItemFamilyProtocol.BuildExtraNotify(direct.ItemIndex, (byte)directSlot, (uint)extraNotify));
                }

                _log.Info($"[ItemSerial] 235 直投 item={drop.ItemIndex} serial={serial} slot={directSlot} session={id}");
                ContinueItemSerialBatch(session);
                return;
            }

            ItemSlot item = ItemSerialProtocol.BuildItem(drop, serial, pending.Request[39], _itemTable);
            // ★ 停留秒数 = 原生 dword_1444D466C（Common.dat 的 ItemDropTime，S21 实测 30）：
            //   sub_14034B160 的地面支写 到期 = 1000× 本值、归属解锁 = 500× 本值，
            //   与 MapGroundItems.TryInsert 的两个窗口同形 ⇒ 直接透传，不再用 assumption 级的 60。
            int slot = GroundFor(drop.Map).TryInsert(item, (byte)drop.X, (byte)drop.Y,
                drop.Owner, unchecked((uint)Environment.TickCount64), _config.ItemDropTime, ownerIdentity: session);
            if (slot < 0) { ClearQuestDropReference(entity, (ushort)drop.ItemIndex); }
            _log.Info($"[ItemSerial] item={drop.ItemIndex} serial={serial} map={drop.Map} groundSlot={slot}");
            ContinueItemSerialBatch(session);
        }
    }

    private void ClearExpiredGroundOwner(int map, int owner, ushort itemIndex, object? identity)
    {
        if (identity is not ClientSession expected || _clientListener is null
            || !_clientListener.TryGetSession(owner, out var session) || !ReferenceEquals(session, expected)) { return; }
        lock (expected.ActionSync)
        {
            if (!expected.IsClosing && _objectTable?.GetUser(owner) is { } entity)
            { ClearQuestDropReference(entity, itemIndex); }
        }
    }

    internal static bool ClearQuestDropReference(GameObject entity, ushort itemIndex)
    {
        // sub_1403AF750: only clear +1912 when it still refers to this item kind.
        if (GetGoInt(entity, "QuestItemDropIndex") != itemIndex) { return false; }
        return entity.TrySet("QuestItemDropIndex", -1);
    }
}
