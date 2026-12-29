namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private long _eventBagItemsRequested, _eventBagUnrepresentable, _eventBagZenGranted, _eventBagNoCandidate;
    private long _eventBagExRuudGranted, _eventBagExBatchOverflow;
    internal long EventBagItemsRequested => Interlocked.Read(ref _eventBagItemsRequested);
    internal long EventBagUnrepresentable => Interlocked.Read(ref _eventBagUnrepresentable);
    internal long EventBagZenGranted => Interlocked.Read(ref _eventBagZenGranted);
    internal long EventBagNoCandidate => Interlocked.Read(ref _eventBagNoCandidate);

    /// <summary>Ex 支累计发放的 RUUD（金额和，不是次数）。</summary>
    internal long EventBagExRuudGranted => Interlocked.Read(ref _eventBagExRuudGranted);

    /// <summary>Ex 支因单批序列号容量被跳过的 Config 数（本方工程约束，原版无此门）。</summary>
    internal long EventBagExBatchOverflow => Interlocked.Read(ref _eventBagExBatchOverflow);
    internal IBagRandom EventBagRandom { get; set; } = SharedBagRandom.Instance;

    /// <summary>MonsterClass route: 1403C1540 -> 1403818C0, before ordinary drops.
    /// SpecialValue uses 140381D80 / Gremory storage and is deliberately a separate unfinished route.
    /// Caller may already hold ActionSync; the lock also protects direct callers and serial batches.</summary>
    internal bool TrySettleEventBagByMonsterClass(ClientSession session, GameObject entity,
        MonsterKilled killed, uint now)
    {
        lock (session.ActionSync)
        {
            if ((uint)killed.Class >= EventItemBagTable.MaxMonsterClass || session.IsClosing
                || !session.CanActInGame() || session.Attributes is not { } attrs
                || !ReferenceEquals(entity.Session, session) || !ReferenceEquals(_objectTable?.GetUser(session.Id), entity)
                || _clientListener is null || !_clientListener.TryGetSession(session.Id, out var current)
                || !ReferenceEquals(current, session) || attrs.MapNumber != killed.Map
                || (uint)killed.Map >= 235 || (uint)killed.X > 255 || (uint)killed.Y > 255)
            { return false; }
            EventBagManagerRecord? record = EventItemBagTable.Current.Records
                .FirstOrDefault(candidate => candidate.MonsterClass == killed.Class);
            if (record?.Bag is not { } bag) { return false; }

            // ★ 原版分派：sub_1403818C0:69-70 在 Ex vector 非空（begin != end）时整支改道
            //   sub_140386AB0，classic 的 ItemDropCount/ItemDropRate/DropZen/Fireworks 全不参与。
            if (bag.ExConfigs.Count > 0)
            { return SettleExtendedBag(session, entity, attrs, record, bag, killed, now); }

            if (!EventItemBagRoll.SupportsClassic(bag, out string? reason))
            {
                Interlocked.Increment(ref _eventBagUnrepresentable);
                _log.Warn($"[EventItemBag] unsupported bag={record.Index}: {reason}");
                return false;
            }

            var drops = new List<ItemSerialProtocol.Drop>();
            bool handled = false;
            IBagRandom random = EventBagRandom;
            for (int round = 0; round < bag.ItemDropCount; round++)
            {
                (int x, int y) = PickBagGroundTile(bag.ItemDropCount, killed, attrs, random);
                if (!EventItemBagRoll.RateGateHits(bag.ItemDropRate, random.Next()))
                {
                    // 1403818C0 calls CMapClass::MoneyItemDrop, not a player-wallet write.
                    if (bag.DropZen > 0)
                    {
                        int slot = GroundFor(killed.Map).TryInsertGold(bag.DropZen, (byte)x, (byte)y,
                            now, _config.MoneyDropTime);
                        if (slot >= 0) { Interlocked.Add(ref _eventBagZenGranted, bag.DropZen); }
                        handled = true; // native suppresses ordinary drops even if the ground is full
                    }
                    continue;
                }
                // Native tests rand()%10000 against SetItemDropRate even when
                // it is zero. Nonzero set generators were rejected above.
                _ = random.Next();
                EventBagRollOutcome roll = EventItemBagRoll.RollOne(bag, random, _itemTable, _config.MaxItemOption);
                if (roll.Status == EventBagRollStatus.NoCandidate)
                { Interlocked.Increment(ref _eventBagNoCandidate); continue; }
                if (roll.Item is not { } item)
                {
                    Interlocked.Increment(ref _eventBagUnrepresentable);
                    _log.Warn($"[EventItemBag] bag={record.Index} round={round} unsupported: {roll.Reason}");
                    continue;
                }
                drops.Add(new(item.ItemIndex, item.Level, item.Skill, item.Luck, item.Option,
                    item.Excellent, killed.Map, x, y, session.Id, EventItemBagRoll.MonsterBagDropType, item.Durability));
                handled = true;
            }
            if (drops.Count > 0)
            {
                if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected
                    || !_itemSerialRequests.TryBeginBatch(session, drops, _itemTable, now, out var first))
                {
                    _log.Warn($"[EventItemBag] batch unavailable bag={record.Index} session={session.Id} count={drops.Count}");
                    // ★ G-37（N4）：这条腿此前只打一行 Warn ⇒ 整批奖励静默丢。
                    //   本点是 TryBeginBatch **入队前**失败，一件都没上线 ⇒ 落 outbox 重放仍是 at-most-once。
                    RetainUnsentRewardBatch(session, record.Index, drops);
                }
                else if (first is not null) { SendNextItemSerial(session, first); }
            }
            if (bag.Fireworks != 0)
            {
                SendBagFireworks(session, attrs);
            }
            return handled;
        }
    }

    /// <summary>
    /// Ex（<c>BagConfigEx</c>）支的怪物袋结算 —— 原版 <c>sub_140386AB0</c>
    /// （由 <c>sub_1403818C0:69-70</c> 在 Ex vector 非空时整支改道进来）。
    ///
    /// <para><b>与 classic 支的三处结构性差别</b>（都按原版，不是本方取舍）：
    /// ① 轮次 = <b>Config 条数</b>，每条 Config 各掷一次 <c>rand()%10000 &lt; DropRate</c>、
    /// 过了就产出一份奖励（classic 是 <c>ItemDropCount</c> 轮共掷一个 <c>ItemDropRate</c>）；
    /// ② 地面金币来自 <b>DropInfo@MoneyAmount</b>（且只在三 vector 全空时），不是 <c>BagConfig@DropZen</c>；
    /// ③ 烟花来自 <b>DropInfo@OptionValue 位 0</b>，不是 <c>BagConfig@Fireworks</c>。
    /// 建物请求的 DropType 也从 15 变成 <b>20</b>（<c>sub_140386AB0:718</c> 末参）。</para>
    ///
    /// <para><b>落点</b>：<c>sub_140386AB0:342-368</c> 只在 <b>第 0 条 Config</b> 上试击杀格
    /// （可走则用），其余 Config 一律走 <c>LABEL_46</c> 的随机偏移搜索（±0..2、10 次、
    /// 退回玩家落点 <c>obj+352/+354</c>）。</para>
    ///
    /// <para><b>本仓工程约束</b>：一次结算最多提交 <see cref="ItemSerialRequests.BatchCapacity"/> 件
    /// （序列号批次在途上限，同 §十），超出的 Config 记 <see cref="EventBagExBatchOverflow"/> 并跳过；
    /// 原版无此上限。S21 部署件单袋最多 8 条 Config ⇒ 该门实测不触发。</para>
    /// </summary>
    private bool SettleExtendedBag(ClientSession session, GameObject entity, CharacterAttributes attrs,
        EventBagManagerRecord record, EventItemBag bag, MonsterKilled killed, uint now)
    {
        var who = new EventBagExWho(session.SessionClass, attrs.ChangeUp, session.AccountLevel);
        var drops = new List<ItemSerialProtocol.Drop>();
        bool handled = false;
        IBagRandom random = EventBagRandom;

        for (int index = 0; index < bag.ExConfigs.Count; index++)
        {
            EventBagExResult result = EventItemBagExRoll.EvaluateConfig(
                bag.ExConfigs[index], who, random, _itemOptionRates, _itemTable);

            switch (result.Kind)
            {
                case EventBagExKind.Nothing:
                    continue;

                case EventBagExKind.Ruud:
                    handled |= GrantExtendedBagRuud(session, entity, attrs, result.Amount);
                    // 原版 :266-270 —— 烟花在 RUUD 支内**无条件**发（金额 0 也发），落点取玩家 obj+352/+354。
                    if (result.Fireworks) { SendBagFireworks(session, attrs); }
                    break;

                case EventBagExKind.Zen:
                {
                    (int zenX, int zenY) = PickExtendedGroundTile(index == 0, killed, attrs, random);
                    int slot = GroundFor(killed.Map).TryInsertGold(result.Amount, (byte)zenX, (byte)zenY,
                        now, _config.MoneyDropTime);
                    if (slot >= 0) { Interlocked.Add(ref _eventBagZenGranted, result.Amount); }
                    handled = true; // 原版 if ( v12 || MoneyAmount >= 1 ) v12 = 1，地面满也算
                    break;          // ★ 原版 Zen 支（:747-751）**不发**烟花
                }

                case EventBagExKind.Item:
                {
                    if (drops.Count == ItemSerialRequests.BatchCapacity)
                    {
                        Interlocked.Increment(ref _eventBagExBatchOverflow);
                        _log.Warn($"[EventItemBag] bag={record.Index} Ex 支超出单批序列号容量 " +
                            $"{ItemSerialRequests.BatchCapacity}，config={index} 起跳过");
                        break;
                    }

                    (int x, int y) = PickExtendedGroundTile(index == 0, killed, attrs, random);
                    EventBagExItemRoll item = result.Item!;
                    drops.Add(new(item.ItemIndex, item.Level, item.Skill, item.Luck, item.Option,
                        item.Excellent, killed.Map, x, y, session.Id,
                        EventItemBagExRoll.MonsterBagExDropType, item.Durability));
                    handled = true;
                    // 原版 :719-726 —— 烟花紧跟在 sub_14034CF90（建物）之后；本仓拒收/超容量时没建任何物 ⇒ 不发。
                    if (result.Fireworks) { SendBagFireworks(session, attrs); }
                    break;
                }

                default:
                    Interlocked.Increment(ref _eventBagUnrepresentable);
                    _log.Warn($"[EventItemBag] bag={record.Index} config={index} Ex 支未接：{result.Reason}");
                    // CashShop 支原版也会发烟花（:332-336），但本仓什么都没发放 ⇒ 不发，
                    // 免得客户端「只见烟花不见奖励」。
                    break;
            }
        }

        if (drops.Count > 0)
        {
            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected
                || !_itemSerialRequests.TryBeginBatch(session, drops, _itemTable, now, out var first))
            {
                _log.Warn($"[EventItemBag] Ex batch unavailable bag={record.Index} session={session.Id} count={drops.Count}");
                // ★ G-37（N4）：与 classic 支同一条腿 —— 入队前失败 ⇒ 整批没上线，落 outbox 等重放。
                //   ⚠ 循环内那条「超出单批容量」的 per-Config 门不在本刀范围（仍是本方工程约束，已登记）。
                RetainUnsentRewardBatch(session, record.Index, drops);
            }
            else if (first is not null) { SendNextItemSerial(session, first); }
        }

        return handled;
    }

    /// <summary>
    /// RUUD 支 —— <c>sub_140386AB0:239-273</c>：等概率取一条 RuudInfo、闭区间抽金额，
    /// 写 <c>obj+224</c>(i64) 并按 <c>&lt; 2000000000</c> 钳制，随后发 16 B 的 <c>C1 10 D0 F1</c>
    /// 通知帧、打 <c>[RuudShop] Saving Ruud Money …</c> 日志。金额 0 不算发放
    /// （原版 <c>if ( !v12 &amp;&amp; !v29 )</c>）。
    /// <para>⚠ <b>缺持久化腿</b>：原版紧接着调 <c>sub_140438AF0</c>，把一条 56 B 记录
    /// （<c>+0=56 · +4=28 · +5=0xF9 · +6..9=0x00EA0000 · +10..20=账号名 · +24..27=余额</c>）
    /// 经 <c>sub_1404CA2E0(qword_144829228, …)</c> 推给 RuudShop/CashShop 上游存库。
    /// 本仓无该上游 ⇒ 只改内存镜像 + 发帧 + 打日志（与 GM <c>/setruud</c> 同态），
    /// 换角色/重连后以 DS 选角回包 <c>raw+7424</c> 为准。</para>
    /// </summary>
    private bool GrantExtendedBagRuud(ClientSession session, GameObject entity, CharacterAttributes attrs, int amount)
    {
        long total = attrs.RuudMoney + amount;
        if (total >= EventItemBagExRoll.RuudCap) { total = EventItemBagExRoll.RuudCap; }
        attrs.RuudMoney = total;
        entity.TrySet("RuudMoney", total);
        _ = SendToClientAsync(session, GmCommandProtocol.BuildRuudFrame(total, amount));
        _log.Info($"[RuudShop] Saving Ruud Money Account[{session.AccountId}] Name[{session.CharacterName}] RuudMoney[{total}]");
        Interlocked.Add(ref _eventBagExRuudGranted, amount);
        return amount != 0;
    }

    /// <summary>
    /// Ex 支落点 —— 第 0 条 Config 试击杀格（<c>sub_140386AB0:342-368</c>），
    /// 其余一律随机偏移搜索（<c>LABEL_46</c>）。
    /// </summary>
    private static (int X, int Y) PickExtendedGroundTile(bool firstConfig, MonsterKilled killed,
        CharacterAttributes owner, IBagRandom random) =>
        firstConfig && MapCollisionTables.IsWalkable(killed.Map, killed.X, killed.Y)
            ? (killed.X, killed.Y)
            : PickOffsetGroundTile(killed, owner, random);

    /// <summary>烟花帧 <c>C1 07 A0 50 00 X Y</c>（<c>sub_140420A20</c>）—— 发本人 + 现有视口观察者。</summary>
    private void SendBagFireworks(ClientSession session, CharacterAttributes attrs)
    {
        byte[] frame = [0xC1, 0x07, 0xA0, 0x50, 0x00, (byte)attrs.PositionX, (byte)attrs.PositionY];
        _ = SendToClientAsync(session, frame);
        ViewportTables.BroadcastSeenBy(session.Id, frame);
    }

    private static (int X, int Y) PickBagGroundTile(int count, MonsterKilled killed,
        CharacterAttributes owner, IBagRandom random)
    {
        if (count <= 1 && MapCollisionTables.IsWalkable(killed.Map, killed.X, killed.Y))
        { return (killed.X, killed.Y); }
        return PickOffsetGroundTile(killed, owner, random);
    }

    /// <summary>±0..2 随机偏移 + 10 次尝试 + 退回玩家落点（classic 与 Ex 共用同一段原生逻辑）。</summary>
    private static (int X, int Y) PickOffsetGroundTile(MonsterKilled killed, CharacterAttributes owner,
        IBagRandom random)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            int signX = 2 * (random.Next() & 1) - 1;
            int dx = EventItemBagRoll.Mod(random.Next(), 3) * signX;
            int signY = 2 * (random.Next() & 1) - 1;
            int dy = EventItemBagRoll.Mod(random.Next(), 3) * signY;
            int x = killed.X + dx, y = killed.Y + dy;
            if ((uint)x <= 255 && (uint)y <= 255 && MapCollisionTables.IsWalkable(killed.Map, x, y))
            { return (x, y); }
        }
        return (owner.PositionX, owner.PositionY);
    }

    private void SendNextItemSerial(ClientSession session, ItemSerialRequests.Pending pending)
    {
        if (_upstreams.TryGetValue("DataServer", out var ds) && ds.Connected && ds.TrySendToUpstream(pending.Request))
        {
            if (pending.Drop.DropType is EventItemBagRoll.MonsterBagDropType
                or EventItemBagExRoll.MonsterBagExDropType)
            { Interlocked.Increment(ref _eventBagItemsRequested); }
            return;
        }
        _itemSerialRequests.Cancel(session); // uncertain send: discard queue, never retry a serial allocation
        _log.Warn($"[ItemSerial] queued create send failed session={session.Id}; batch cancelled");
    }

    private void ContinueItemSerialBatch(ClientSession session)
    {
        if (_itemSerialRequests.TryBeginNext(session, unchecked((uint)Environment.TickCount64), out var next))
        { SendNextItemSerial(session, next!); }
    }
}
