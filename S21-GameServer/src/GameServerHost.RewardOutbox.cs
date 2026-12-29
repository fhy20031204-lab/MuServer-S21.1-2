namespace MuServer.GameServer;

/// <summary>
/// ★ G-37（对比册 N4）：怪物袋奖励的**持久发奖 outbox**。
/// <para>此前 DS 未连接 / 单批容量拒收时，本批奖励只留一行 Warn 就**静默丢**
/// （<c>GameServerHost.EventItemBag.cs</c> 的 classic 与 Ex 两个提交点）。
/// 现在这些点把整批落进 outbox：<b>同进程内</b>由 1 s 拍按会话身份重放，
/// <b>跨进程</b>留下可核对的 JSON 件并按异主隔离（与角色存档 outbox 同一处置策略）。</para>
///
/// <para><b>为什么可以重放</b>：登记点全部在 <see cref="ItemSerialRequests.TryBeginBatch"/>
/// 真正入队**之前**失败的位置 ⇒ 该批一件都没上过线 ⇒ 重放仍是 at-most-once。
/// 反之「请求已发出但超时/回程不明」走 <c>SendNextItemSerial</c> 的 Cancel 支，
/// 那条腿<b>永不重放</b>（原生 DS 已可能把号发出去，重发会造出幽灵serial —— 该策略在
/// <see cref="ItemSerialRequests"/> 类注释里已钉死，本刀不动它）。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    /// <summary>本进程的 outbox 所有权凭证（同 <see cref="_saveOutboxOwner"/> 的用法）。</summary>
    private readonly Guid _rewardOutboxOwner = Guid.NewGuid();
    private readonly object _rewardOutboxSync = new();

    /// <summary>内存镜像 = 待重放批次；键是磁盘文件名。启动时由 <see cref="LoadRetainedRewardBatches"/> 填。</summary>
    private readonly Dictionary<string, RetainedRewardBatch> _retainedRewards = new(StringComparer.Ordinal);

    private long _rewardOutboxRetained, _rewardOutboxReplayed, _rewardOutboxQuarantined, _rewardOutboxLost;

    /// <summary>登记的待发批次数（按批计，不是按件）。</summary>
    internal long RewardOutboxRetained => Interlocked.Read(ref _rewardOutboxRetained);

    /// <summary>重放成功的件数。</summary>
    internal long RewardOutboxReplayed => Interlocked.Read(ref _rewardOutboxReplayed);

    /// <summary>被隔离的批次数（异主 / 过期 / 坏件 / 超体积）。</summary>
    internal long RewardOutboxQuarantined => Interlocked.Read(ref _rewardOutboxQuarantined);

    /// <summary>outbox 已满而彻底丢弃的批次数（本方工程约束，原版无此队列）。</summary>
    internal long RewardOutboxLost => Interlocked.Read(ref _rewardOutboxLost);

    internal int RewardOutboxPendingCount
    {
        get { lock (_rewardOutboxSync) { return _retainedRewards.Count; } }
    }

    internal string RewardOutboxDirectory => Path.Combine(SaveOutboxPath, "reward");

    /// <summary>
    /// 登记一批**确定没上线**的怪物袋奖励。只在 DS 未连接 / 批次被拒收的点调用。
    /// <para>超单批容量 ⇒ 按 <see cref="ItemSerialRequests.BatchCapacity"/> 切块，
    /// 否则这种批次永远无法准入、只能等到 TTL 被隔离。</para>
    /// </summary>
    private void RetainUnsentRewardBatch(ClientSession session, int bagIndex,
        IReadOnlyList<ItemSerialProtocol.Drop> drops)
    {
        if (drops.Count == 0 || session.AccountId is not { Length: > 0 } account
            || session.CharacterName is not { Length: > 0 } name)
        { return; }

        string directory = RewardOutboxDirectory;
        foreach (ItemSerialProtocol.Drop[] chunk in RewardOutboxStore.Chunk(drops,
                     ItemSerialRequests.BatchCapacity))
        {
            string? fileName = null;
            var batch = new RetainedRewardBatch(session.Id, session.SessionToken, account, name,
                DateTime.UtcNow, _rewardOutboxOwner, bagIndex, chunk);
            try
            {
                lock (_rewardOutboxSync)
                {
                    if (_retainedRewards.Count >= _options.PendingSaveMemoryLimit)
                    {
                        Interlocked.Increment(ref _rewardOutboxLost);
                        _log.Warn($"[RewardOutbox] CRITICAL: outbox full at {_options.PendingSaveMemoryLimit} "
                            + $"batches; bag={bagIndex} session={session.Id} count={chunk.Length} reward lost");
                        continue;
                    }

                    fileName = Guid.NewGuid().ToString("N") + ".json";
                    RewardOutboxStore.Write(directory, fileName, batch);
                    _retainedRewards[fileName] = batch;
                }

                Interlocked.Increment(ref _rewardOutboxRetained);
                _log.Warn($"[RewardOutbox] retained bag={bagIndex} session={session.Id} name={name} "
                    + $"count={chunk.Length} file={fileName}");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // 落盘失败也要留在内存里重放：比原先「只打一行 Warn」多一条腿。
                lock (_rewardOutboxSync)
                {
                    if (_retainedRewards.Count < _options.PendingSaveMemoryLimit)
                    {
                        fileName ??= Guid.NewGuid().ToString("N") + ".json";
                        _retainedRewards[fileName] = batch;
                    }
                    else { Interlocked.Increment(ref _rewardOutboxLost); }
                }

                Interlocked.Increment(ref _rewardOutboxRetained);
                _log.Warn($"[RewardOutbox] CRITICAL: durable write failed ({error.GetType().Name}); "
                    + $"bag={bagIndex} session={session.Id} count={chunk.Length} kept in memory only");
            }
        }
    }

    /// <summary>
    /// 1 s 拍重放。身份门 = 会话槽号 + 账号 + 角色名（连接令牌只留作日志线索）：
    /// 同一条连接换角 ⇒ 名字对不上 ⇒ 不重放；玩家**重连**后同槽同名 ⇒ 仍然补发，
    /// 这正是本刀要救的场景。槽位被别的账号占用时同样不重放，批次留到 TTL 隔离。
    /// </summary>
    private void SweepRewardOutbox()
    {
        string[] names;
        lock (_rewardOutboxSync)
        {
            if (_retainedRewards.Count == 0) { return; }
            names = new string[_retainedRewards.Count];
            _retainedRewards.Keys.CopyTo(names, 0);
        }

        string directory = RewardOutboxDirectory;
        foreach (string fileName in names)
        {
            RetainedRewardBatch? batch;
            lock (_rewardOutboxSync) { _retainedRewards.TryGetValue(fileName, out batch); }
            if (batch is null) { continue; }

            RewardBatchVerdict verdict = RewardOutboxStore.Classify(batch, _rewardOutboxOwner,
                _options.PendingSaveTtlMs, DateTime.UtcNow);
            if (verdict != RewardBatchVerdict.Replayable)
            {
                QuarantineRewardBatch(directory, fileName, batch, verdict);
                continue;
            }

            if (_clientListener is null || !_clientListener.TryGetSession(batch.SessionId, out var slotSession)
                || slotSession is not { } target) { continue; }   // 角色还没回来 ⇒ 留在盘上等 TTL

            lock (target.ActionSync)
            {
                if (target.IsClosing || !target.CanActInGame() || target.Attributes is null
                    || target.AccountId != batch.Account || target.CharacterName != batch.Name)
                { continue; }

                if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) { continue; }

                try
                {
                    if (!_itemSerialRequests.TryBeginBatch(target, batch.Drops, _itemTable,
                            unchecked((uint)Environment.TickCount64), out var first)) { continue; }

                    // 受理即提交：先摘镜像 + 删件，再上线。删件失败只留盘上孤儿，
                    // 重启后因异主隔离不会被二次重放。
                    lock (_rewardOutboxSync) { _retainedRewards.Remove(fileName); }
                    TryDeleteRewardFile(directory, fileName, batch);
                    Interlocked.Add(ref _rewardOutboxReplayed, batch.Drops.Length);
                    _log.Info($"[RewardOutbox] replayed bag={batch.BagIndex} session={target.Id} "
                        + $"name={batch.Name} count={batch.Drops.Length}");
                    if (first is not null) { SendNextItemSerial(target, first); }
                }
                catch (Exception error) when (error is ArgumentException or IOException
                          or UnauthorizedAccessException)
                {
                    // 盘上批次按当前 ItemTable 已构造不出请求（数据面换季/坏件）⇒ 隔离，而不是每拍炸这一拍。
                    QuarantineRewardBatch(directory, fileName, batch, RewardBatchVerdict.Invalid,
                        error.GetType().Name);
                }
            }
        }
    }

    private void QuarantineRewardBatch(string directory, string fileName, RetainedRewardBatch batch,
        RewardBatchVerdict verdict, string? detail = null)
    {
        lock (_rewardOutboxSync) { _retainedRewards.Remove(fileName); }
        try
        {
            RewardOutboxStore.QuarantineByName(directory, fileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"[RewardOutbox] CRITICAL: quarantine rename failed ({error.GetType().Name}) for {fileName}");
            return;
        }

        Interlocked.Increment(ref _rewardOutboxQuarantined);
        _log.Warn($"[RewardOutbox] CRITICAL: batch quarantined verdict={verdict} bag={batch.BagIndex} "
            + $"session={batch.SessionId} name={batch.Name} count={batch.Drops.Length}"
            + (detail is null ? string.Empty : $" detail={detail}")
            + " — reward NOT delivered, reconcile from the .expired file");
    }

    private void TryDeleteRewardFile(string directory, string fileName, RetainedRewardBatch batch)
    {
        try
        {
            RewardOutboxStore.DeleteByName(directory, fileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"[RewardOutbox] CRITICAL: replay committed but {fileName} still on disk "
                + $"({error.GetType().Name}) bag={batch.BagIndex} session={batch.SessionId} name={batch.Name} "
                + "— do NOT restart before reviewing, the batch is already on the wire");
        }
    }

    /// <summary>
    /// 启动（或台架）时读回盘上批次。异主 / 过期 / 超体积 / 坏件 ⇒ 就地改名 <c>.expired</c> 并计入隔离；
    /// 其余进内存镜像等重放。<b>不</b>自动重放上一个进程的批次 —— 那条连接已无法证明还属于本进程。
    /// </summary>
    internal int LoadRetainedRewardBatches()
    {
        string directory = RewardOutboxDirectory;
        Dictionary<string, RetainedRewardBatch> found;
        try
        {
            found = RewardOutboxStore.ReadAll(directory, out int corrupt);
            if (corrupt > 0)
            {
                Interlocked.Add(ref _rewardOutboxQuarantined, corrupt);
                _log.Warn($"[RewardOutbox] CRITICAL: {corrupt} retained reward image(s) quarantined "
                    + "(oversized or undecodable)");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"[RewardOutbox] CRITICAL: outbox read failed ({error.GetType().Name})");
            return 0;
        }

        int loaded = 0;
        foreach ((string fileName, RetainedRewardBatch batch) in found)
        {
            RewardBatchVerdict verdict = RewardOutboxStore.Classify(batch, _rewardOutboxOwner,
                _options.PendingSaveTtlMs, DateTime.UtcNow);
            if (verdict != RewardBatchVerdict.Replayable)
            {
                QuarantineRewardBatch(directory, fileName, batch, verdict);
                continue;
            }

            lock (_rewardOutboxSync)
            {
                if (_retainedRewards.Count >= _options.PendingSaveMemoryLimit)
                {
                    Interlocked.Increment(ref _rewardOutboxLost);
                    continue;
                }
                _retainedRewards[fileName] = batch;
            }
            loaded++;
        }

        if (loaded > 0)
        { _log.Warn($"[RewardOutbox] {loaded} retained reward batch(es) loaded for replay"); }
        return loaded;
    }
}
