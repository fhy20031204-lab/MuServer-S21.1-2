using System.Text.Json;

namespace MuServer.GameServer;

/// <summary>★ G-37：一批「确定一件都没上线」的怪物袋奖励（对比册 N4 的持久化载体）。</summary>
internal sealed record RetainedRewardBatch(int SessionId, long SessionToken, string Account, string Name,
    DateTime CreatedUtc, Guid Owner, int BagIndex, ItemSerialProtocol.Drop[] Drops);

internal enum RewardBatchVerdict
{
    /// <summary>本进程所有、未过期 ⇒ 可重放。</summary>
    Replayable,
    /// <summary>空/坏记录（连账号角色名都没有）⇒ 隔离，不参与任何判定。</summary>
    Invalid,
    /// <summary>上一个进程留下的 ⇒ 无法证明那条连接还在 ⇒ 隔离，不重放。</summary>
    ForeignOwner,
    /// <summary>超过 <c>PendingSaveTtlMs</c> ⇒ 隔离，不重放。</summary>
    Expired,
}

/// <summary>
/// ★ G-37（对比册 N4）发奖 outbox 的**纯磁盘面** —— 切块、落盘、读回、归类。
/// 与角色存档 outbox（<c>GameServerHost.SaveOutbox.cs</c>）同构：
/// 临时件 + <see cref="FileOptions.WriteThrough"/> + <c>Flush(true)</c> + <c>File.Move(overwrite)</c>，
/// 坏件/超件改名 <c>.expired</c> 隔离而不是删除（留取证现场）。
/// <para>本类**不知道**会话、上游、序列号队列 ⇒ 「能不能重放」的身份/在途门留在宿主侧，
/// 这里只保证「写下去的一定读得回来，且切块不超单批容量」。</para>
/// </summary>
internal static class RewardOutboxStore
{
    /// <summary>单件 JSON 字节上界，与角色存档 outbox 同值（64 件的实测体积约 10 KB）。</summary>
    internal const int MaxFileBytes = 32_768;

    /// <summary>
    /// 按 <paramref name="capacity"/> 切块。DS 侧「单批不超容量」是硬门
    /// （<see cref="ItemSerialRequests.TryBeginBatch"/>），不切块的话这种批次永远无法准入、
    /// 只能等到 TTL 被隔离 ⇒ 切块让「超容量」退化成「多拍送完」。
    /// </summary>
    internal static IReadOnlyList<ItemSerialProtocol.Drop[]> Chunk(IReadOnlyList<ItemSerialProtocol.Drop> drops,
        int capacity)
    {
        if (capacity <= 0) { throw new ArgumentOutOfRangeException(nameof(capacity)); }
        if (drops.Count <= capacity) { return drops.Count == 0 ? [] : [drops.ToArray()]; }
        var chunks = new List<ItemSerialProtocol.Drop[]>((drops.Count + capacity - 1) / capacity);
        for (int offset = 0; offset < drops.Count; offset += capacity)
        {
            int length = Math.Min(capacity, drops.Count - offset);
            var chunk = new ItemSerialProtocol.Drop[length];
            for (int i = 0; i < length; i++) { chunk[i] = drops[offset + i]; }
            chunks.Add(chunk);
        }
        return chunks;
    }

    internal static byte[] Encode(RetainedRewardBatch batch) =>
        JsonSerializer.SerializeToUtf8Bytes(batch, JsonOptions);

    internal static RetainedRewardBatch? Decode(byte[] json)
    {
        try { return JsonSerializer.Deserialize<RetainedRewardBatch>(json, JsonOptions); }
        catch (JsonException) { return null; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.General);

    /// <summary>
    /// 归类 —— 判定顺序即优先级：坏件先隔离，其次**异主**（跨进程不可重放），最后 TTL。
    /// </summary>
    internal static RewardBatchVerdict Classify(RetainedRewardBatch? batch, Guid owner, int ttlMs, DateTime nowUtc)
    {
        if (batch is null || batch.Drops is not { Length: > 0 } || string.IsNullOrEmpty(batch.Account)
            || string.IsNullOrEmpty(batch.Name) || batch.SessionId <= 0) { return RewardBatchVerdict.Invalid; }
        if (batch.Owner != owner) { return RewardBatchVerdict.ForeignOwner; }
        if (nowUtc - batch.CreatedUtc > TimeSpan.FromMilliseconds(ttlMs)) { return RewardBatchVerdict.Expired; }
        return RewardBatchVerdict.Replayable;
    }

    /// <summary>写盘（临时件 → 落盘 → 改名）。IO 异常原样抛给宿主，由宿主计入「丢失」。</summary>
    internal static void Write(string directory, string fileName, RetainedRewardBatch batch)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, fileName), temporary = path + ".tmp";
        byte[] data = Encode(batch);
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None,
            4096, FileOptions.WriteThrough))
        { file.Write(data); file.Flush(flushToDisk: true); }
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// 读回一个目录里的全部批次。返回「文件名 → 批次」；坏件/超件就地改名 <c>.expired</c>
    /// 并计入 <paramref name="quarantined"/>（宿主据此打 CRITICAL，不静默吞）。
    /// </summary>
    internal static Dictionary<string, RetainedRewardBatch> ReadAll(string directory, out int quarantined)
    {
        quarantined = 0;
        var found = new Dictionary<string, RetainedRewardBatch>(StringComparer.Ordinal);
        if (!Directory.Exists(directory)) { return found; }
        foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
        {
            string fileName = Path.GetFileName(path);
            if (new FileInfo(path).Length > MaxFileBytes)
            { Quarantine(path); quarantined++; continue; }
            RetainedRewardBatch? batch = Decode(File.ReadAllBytes(path));
            if (batch is null) { Quarantine(path); quarantined++; continue; }
            found[fileName] = batch;
        }
        return found;
    }

    /// <summary>改名隔离（不是删除）—— 留现场给运维核对，语义与角色存档 outbox 一致。</summary>
    internal static void Quarantine(string path) => File.Move(path, path + ".expired", overwrite: true);

    /// <summary>按文件名隔离（归类判完就调用）。</summary>
    internal static void QuarantineByName(string directory, string fileName) =>
        Quarantine(Path.Combine(directory, fileName));

    internal static void DeleteByName(string directory, string fileName)
    {
        string path = Path.Combine(directory, fileName);
        if (File.Exists(path)) { File.Delete(path); }
    }
}
