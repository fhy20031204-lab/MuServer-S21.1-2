using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 五角宝石选项链的宿主接线（G-43 前置链，2026-11-05 落码；取证与布局见
/// <see cref="PentagramJewelLinkProtocol"/>）。
///
/// <para><b>触发点（原生 sub_140347EB0 尾部，与 gens/ams/quest 等入场查询同段）</b>：
/// 选角回程处理完 → 发 <c>0x23/00</c> 两支（mode 0 先、mode 1 后）。原生还有第二个触发点
/// —— 个人商店买入 ItemGroup==25（五角宝石族）后补发 mode 0 刷新
/// （<c>PersonalStoreRenewalAnsBuyItemRequest</c> → <c>sub_140413100(52, objIdx, 0)</c>，
/// 一手 shard_012@0x14027c970）—— 本轮未接，登记余支。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    private long _pentagramQueriesSent;
    private long _pentagramRepliesApplied;
    private long _pentagramGateFailures;

    /// <summary>自检/状态面：已发出的 0x23/00 查询支数（每次选角 +2）。</summary>
    internal long PentagramQueriesSent => Interlocked.Read(ref _pentagramQueriesSent);
    /// <summary>自检/状态面：已消费的 0x23/00 回帧行数。</summary>
    internal long PentagramRepliesApplied => Interlocked.Read(ref _pentagramRepliesApplied);
    /// <summary>自检/状态面：身份门失败的回帧行数（每行 ⇒ CloseClient，原生同形）。</summary>
    internal long PentagramGateFailures => Interlocked.Read(ref _pentagramGateFailures);

    /// <summary>
    /// 选角回程尾部发起五角宝石选项装载：两张缓存清空（0xFF）后连发
    /// mode 0（Type=0，按账号+名字）与 mode 1（Type=1，按账号全域）两支查询。
    /// </summary>
    private void RequestPentagramJewelOptions(ClientSession session)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.State != SessionState.InGame
                || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName))
            {
                return;
            }

            if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.Connected) return;

            // 原生选角即重装载：缓存复位后等回帧覆盖（sub_140412DD0 只写回帧带来的槽，
            // 不清旧值 —— 本仓每次选角重建缓存，等价于「会话对象新建 ⇒ 两张空缓存」）。
            session.PentagramJewelOptions0 = PentagramJewelLinkProtocol.NewJewelCache();
            session.PentagramJewelOptions1 = PentagramJewelLinkProtocol.NewJewelCache();

            int sent = 0;
            foreach (byte mode in new byte[] { 0, 1 })   // 原生顺序：先 mode0 后 mode1（shard_014 连续两调）
            {
                byte[] query = PentagramJewelLinkProtocol.BuildQuery(
                    (int)session.Id, session.AccountId, CharacterListProtocol.DgHandle, session.CharacterName, mode);
                if (ds.TrySendToUpstream(query)) sent++;
            }

            if (sent > 0) Interlocked.Add(ref _pentagramQueriesSent, sent);
        }
    }

    /// <summary>
    /// DS→GS <c>head 0x23 / sub 0x00</c> 消费门（原生 <c>sub_140412DD0</c> 全语义）：
    /// 身份门 → 两张 250×18B 缓存回写 → C2 EE/01 客户端推送。身份门失败 ⇒
    /// <c>Invalid Account</c> 日志 + 断链（原生 CloseClient）。
    /// </summary>
    internal bool TryHandlePentagramJewelReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != 0x23) return false;
        if (header.SubHead != 0x00)
        {
            // 原生分发器 case 0x23 只在内层 sub==0 时进消费者（sub_1403423F0）；
            // sub!=0 是 GS→DS 写腿方向，DS 不会发 ⇒ 不消费（落到 unhandled 计数，与原生丢弃同形）。
            return false;
        }

        if (header.Marker != GameProtocol.DevsMarker) return true;
        if (!PentagramJewelLinkProtocol.TryReadReply(raw, out byte mode, out int count))
        {
            _log.Warn($"[Pentagram] 0x23/00 malformed: len={raw.Length} mode={mode} count={count}"
                + $" (expected {PentagramJewelLinkProtocol.ReplyHeaderSize} + 18×count)");
            return true;
        }

        int id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10, 2));
        if (id >= PentagramJewelLinkProtocol.MaxObjectIndex)
        {
            _log.Warn($"[Pentagram] 0x23/00 object index {id} >= 0x6590 ⇒ dropped（原生取对象表越界门）");
            return true;
        }

        if (_clientListener?.TryGetSession(id, out ClientSession? session) != true || session is null)
        {
            _log.Warn($"[Pentagram] 0x23/00 unknown session {id}; dropped");
            return true;
        }

        bool closeClient = false;
        byte[] cache = PentagramJewelLinkProtocol.NewJewelCache();
        lock (session.ActionSync)
        {
            // 原生门序：obj+24 活跃 → 帧+12 非空 → strcmp(obj+131, 帧+12)==0 → obj+8 != -1
            // → qword(帧+24) == -2 或 == obj+8。本仓镜像：账号 = session.AccountId、
            // 句柄 = CharacterListProtocol.DgHandle（登记差异②）。
            string accountEcho = GameProtocol.ReadFixedString(raw.AsSpan(12, 11));
            long handleEcho = BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(24, 8));
            if (session.IsClosing || session.State != SessionState.InGame
                || raw[12] == 0
                || !string.Equals(accountEcho, session.AccountId, StringComparison.Ordinal)
                || (handleEcho != PentagramJewelLinkProtocol.HandleSentinel
                    && handleEcho != CharacterListProtocol.DgHandle))
            {
                // 原生：[DGPentagramJewelInfoRecv] Invalid Account [%d](%s)(%I64d)
                //   + [CloseClient] [fName:CPentagramSystem::DGPentagramJewelInfoRecv,line:3414]
                _log.Warn($"[Pentagram] DGPentagramJewelInfoRecv Invalid Account [{id}]({accountEcho})({handleEcho})"
                    + " ⇒ CloseClient [fName:CPentagramSystem::DGPentagramJewelInfoRecv,line:3414]（原生同形）");
                Interlocked.Increment(ref _pentagramGateFailures);
                closeClient = true;
            }
            else
            {
                cache = mode == 0
                    ? (session.PentagramJewelOptions0 ??= PentagramJewelLinkProtocol.NewJewelCache())
                    : (session.PentagramJewelOptions1 ??= PentagramJewelLinkProtocol.NewJewelCache());
                int applied = PentagramJewelLinkProtocol.ApplyReplyToCache(cache, raw);
                Interlocked.Add(ref _pentagramRepliesApplied, applied);
                _log.Info($"[Pentagram] session {id}: 0x23/00 mode={mode} rows={count} applied={applied}"
                    + $" → C2 EE/01 push");
            }
        }

        if (closeClient)
        {
            // 原生门失败支：只记日志 + 关连接，不做缓存回写、也不给客户端推送。
            _clientListener?.DropSession(session);
            return true;
        }

        // 原生：消费完（无论行数）即把缓存占用槽推给客户端（sub_140412530 无条件调用）。
        byte[] clientFrame = PentagramJewelLinkProtocol.BuildClientFrame(cache, mode);
        _ = SendToClientAsync(session, clientFrame);
        return true;
    }
}
