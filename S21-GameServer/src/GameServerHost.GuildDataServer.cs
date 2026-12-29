using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    private readonly GuildCreatePendingTracker _pendingGuildCreates = new();

    private bool TryHandleGuildDataServerReply(byte[] raw)
    {
        byte tag;
        // Only EB (the native leave-union reply) carries sub=1.  Require it
        // explicitly; accepting both sub values made malformed replies ambiguous.
        if (raw.Length < 8) return false;
        if (raw[7] == 0xEB)
        {
            if (!GuildDataServerProtocol.TryRead(raw, out tag, out _, expectedSub: 1)) return false;
        }
        else if (!GuildDataServerProtocol.TryRead(raw, out tag, out _)) return false;
        // ★ 2026-11-04：补 0xE8（关系变更通知）/ 0xE9（联盟名单中继）—— DS 三支成功支已按原生帧序
        //   广播 E7→E8→结果帧，白名单缺这两支时 E8 被当"非公会回程"丢弃（台账 §13.7 0xE0/0xE8 行）。
        if (tag is not (0x30 or 0x31 or 0x32 or 0x33 or 0x35 or 0x36 or 0xE7 or 0xE5 or 0xE6 or 0xEB
                or 0xE8 or 0xE9)) return false;

        switch (tag)
        {
            case 0x31:
            case 0x32:
            case 0x33:
                HandleGuildMembershipReply(tag, raw);
                return true;
            case 0x30:
                if (raw.Length != 72) { _log.Warn($"[GuildReply] malformed create frame ({raw.Length}B)"); return true; }
                HandleGuildCreateReply(raw);
                return true;

            case 0x36:
                if (!GuildDataServerProtocol.TrySnapshot(raw, out GuildEntry? entry) || entry is null)
                { _log.Warn($"[GuildReply] malformed 0x36 snapshot ({raw.Length}B)"); return true; }
                Guilds.UpsertGuild(entry);
                Guilds.Enabled = true;
                ApplyGuildMembersToLiveSessions(entry);
                return true;

            case 0xE7:
                if (!GuildDataServerProtocol.TryRelation(raw, out byte relationType, out int guildNumber, out int[] related))
                { _log.Warn("[GuildReply] malformed E7 relation snapshot"); return true; }
                if (!Guilds.ApplyRelationSnapshot(guildNumber, relationType, related))
                    _log.Info($"[GuildReply] E7 for guild {guildNumber} arrived before its 0x36 snapshot; ignored");
                return true;

            case 0xE8:
                // ★ 2026-11-04 接入（一手 sub_14035A630）：联盟支清 +1832 并回传公会对象，
                //   无条件支逐号 +1840；原生只读 [11]/[12]/[16+4i]。
                if (!GuildDataServerProtocol.TryReadRelationNotification(raw, out byte legFlag, out int[] notifyNumbers))
                { _log.Warn("[GuildReply] malformed E8 relation notification"); return true; }
                GuildEntry? undone = Guilds.ApplyRelationNotification(legFlag, notifyNumbers);
                if (undone is not null) SendUnionUndoneNotices(undone);
                return true;

            case 0xE9:
                // ★ 2026-11-04 接入（一手 sub_14035A930）：把 DS op233 回帧重排成 C2 0xE9 发回
                //   帧[12..13] 点名的玩家（该槽位是 CG 0xE9 深支发 op233 请求时带回显的）。
                if (!GuildDataServerProtocol.TryBuildUnionListRelay(raw, out byte[] relay, out ushort relayTarget))
                { _log.Warn("[GuildReply] malformed E9 union list frame"); return true; }
                if (_clientListener is not null
                    && _clientListener.TryGetSession(relayTarget, out ClientSession? relaySession)
                    && relaySession is not null && relaySession.CanActInGame())
                {
                    _ = SendToClientAsync(relaySession, relay);
                }
                else
                {
                    _log.Info($"[GuildReply] E9 relay target {relayTarget} not online ⇒ dropped (原生按裸槽号入队，离线即无人收)");
                }
                return true;

            case 0x35:
                if (!GuildDataServerProtocol.TryMemberGuild(raw, out string guildName, out string memberName,
                        out byte status, out byte guildType))
                { _log.Warn("[GuildReply] malformed 0x35 member-guild frame"); return true; }
                if (Guilds.TryGetGuildByName(guildName, out GuildEntry? guild))
                {
                    guild.MemberStatuses[memberName] = status;
                    guild.MemberServerCodes[memberName] = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(32, 2));
                    if (_clientListener is not null)
                    {
                        foreach (int slot in _clientListener.SessionIds)
                        {
                            if (!_clientListener.TryGetSession(slot, out ClientSession? live) || live is null) continue;
                            if (!live.CanActInGame() || !string.Equals(live.CharacterName, memberName, StringComparison.Ordinal)) continue;
                            Guilds.BindPlayer((ushort)live.Id, guild.Number);
                        }
                    }
                    return true;
                }
                // 0x35 may beat 0x36 on independently scheduled GS links. Do not invent a partial guild entry.
                _log.Info($"[GuildReply] 0x35 member '{memberName}' refers to not-yet-seen guild '{guildName}' (type={guildType}); ignored");
                return true;

            case 0xE5:
                if (!GuildDataServerProtocol.TryRelationWrite(raw, out _, out byte writeResult, out byte writeType,
                        out int numberA, out int numberB, out string nameA, out string nameB))
                { _log.Warn("[GuildReply] malformed E5 relation-write frame"); return true; }
                if (writeResult == 1 && !Guilds.ApplyRelationWrite(writeType, numberA, numberB, nameA, nameB))
                    _log.Warn($"[GuildReply] E5 success did not match current guild identities/state: A={numberA}:{nameA} B={numberB}:{nameB}");
                return true;

            case 0xE6:
                if (!GuildDataServerProtocol.TryRelationClear(raw, out _, out byte clearResult, out byte clearType,
                        out int selfNumber, out int partnerNumber))
                { _log.Warn("[GuildReply] malformed E6 relation-clear frame"); return true; }
                if (clearResult == 1 && !Guilds.ApplyRelationClear(clearType, selfNumber, partnerNumber))
                    _log.Warn($"[GuildReply] E6 success did not match current relation: type={clearType} self={selfNumber} partner={partnerNumber}");
                return true;

            case 0xEB:
                if (!GuildDataServerProtocol.TryUnionLeave(raw, out _, out byte leaveResult,
                        out string leaderName, out string leavingMemberName))
                { _log.Warn("[GuildReply] malformed EB union-leave frame"); return true; }
                if (leaveResult == 1 && !Guilds.ApplyUnionLeave(leaderName, leavingMemberName))
                    _log.Warn($"[GuildReply] EB success did not match current guild relation: leader='{leaderName}' member='{leavingMemberName}'");
                return true;
        }
        return false;
    }

    private void HandleGuildMembershipReply(byte tag, byte[] raw)
    {
        if (raw.Length != (tag == 0x32 ? 36 : 34) || raw[11] > 1)
        { _log.Warn($"[GuildReply] malformed {tag:X2} membership reply"); return; }

        // ★ G-15 深支回程首段（一手 sub_140358A70 / sub_140358670 同形）：origin 副本（frame[11]==1）
        //   无条件把 DS 的结果字节回给发起会话 —— **成功与失败都回**，形状都是 C1 04 B1 ⟨frame[10]⟩。
        //   另两道原生判据：会话 state==3（本仓 CanActInGame）且回帧里的名字与该会话的角色名逐字相等。
        //   原生还有「名字不等 ⇒ 发 result=5」一支（sub_140358A70 的 else），本仓按同形发出。
        if (raw[11] == 1)
        {
            ushort actorIndex = BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(12, 2));
            string actorName = ReadGuildName(raw.AsSpan(23, 11));
            if (_clientListener is not null
                && _clientListener.TryGetSession(actorIndex, out ClientSession? actor)
                && actor is not null && actor.CanActInGame())
            {
                byte forwarded = string.Equals(actor.CharacterName, actorName, StringComparison.Ordinal)
                    ? raw[10]
                    : (byte)5;
                _ = SendToClientAsync(actor, GuildProtocol.BuildGuildDeleteResult(forwarded));
            }
        }

        if (raw[10] != 1) return;
        // ★ G-15 视口通知腿（一手 sub_140358A70 L67-99）：DS 结果字节 == 1 且这是「成员移出」(0x33)
        //   的回程时，原生按名字在 23000..25999 里找到离队者的对象槽（还要求 +24==3 玩家、+700>0
        //   仍绑公会），把 C1 05 5D ⟨idx⟩ 发给他<b>本人</b>，再逐格发给他视口表里 type==1||6 的<b>邻居</b>，
        //   然后才清他 +700..+728 的公会绑定 ⇒ 本仓也排在解绑之前发，顺序照抄。
        if (tag == GuildDataServerProtocol.CodeMemberDelete)
        {
            BroadcastGuildLeftNotice(ReadGuildName(raw.AsSpan(23, 11)));
        }
        string guildName = ReadGuildName(raw.AsSpan(14, tag == 0x32 ? 8 : 9));
        if (!Guilds.TryGetGuildByName(guildName, out GuildEntry? guild)) return;
        if (tag == 0x31) { Guilds.RemoveGuild(guild.Number); return; }
        string member = ReadGuildName(raw.AsSpan(23, 11));
        if (member.Length == 0) return;
        if (tag == 0x32)
        {
            if (!guild.Members.Contains(member, StringComparer.Ordinal)) guild.Members.Add(member);
            guild.MemberStatuses[member] = raw[22];
            guild.MemberServerCodes[member] = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(34, 2));
        }
        else
        {
            guild.Members.RemoveAll(name => string.Equals(name, member, StringComparison.Ordinal));
            guild.MemberStatuses.Remove(member); guild.MemberServerCodes.Remove(member);
        }
        guild.MemberCount = checked((byte)Math.Min(80, guild.Members.Count));
        ApplyGuildMembersToLiveSessions(guild);
    }

    /// <summary>消息 443「Alliance was undone %s」（部署语言表 <c>Data/Lang/English.xml</c> Msg ID=443）。</summary>
    private const int UnionUndoneMessageCode = 443;

    /// <summary>
    /// E8 联盟支的成员公告（一手 <c>sub_14035A630</c>：清 <c>+1832</c> 后遍历公会 80 成员槽，
    /// 每个在线成员按其语言字节取消息 443、以公会名为 <c>%s</c> 实参经 <c>sub_1403EB490</c> 发 0x0D 帧）。
    /// <para>本仓等价实现：遍历在线会话按镜像 <c>Members</c> 匹配（原版按槽位占用位 + 对象号，
    /// 两边都是"该会成员里在线的那批"）；语言字节未建模 ⇒ 取语言表缺省装入的这套
    /// （部署只启用 ID 0 = English，与 LangManager.xml 一致）。语言表缺 443 ⇒ 不发（不编造文案，
    /// 与 890/482/260 三支同判据）；文案只有首个 <c>%s</c> 吃实参（vsprintf 单实参同形）。</para>
    /// </summary>
    private void SendUnionUndoneNotices(GuildEntry guild)
    {
        if (_clientListener is null || guild.Members.Count == 0) return;
        if (!_chatRuntime.Messages.TryGetValue(UnionUndoneMessageCode, out string? template)
            || template is null || template.Length == 0)
        {
            _log.Info($"[GuildReply] E8: 公会 \"{guild.Name}\" 联盟已清（版本→{guild.RelationVersion}），"
                + $"语言表缺消息 {UnionUndoneMessageCode} ⇒ 不发公告");
            return;
        }
        int substitution = template.IndexOf("%s", StringComparison.Ordinal);
        string text = substitution < 0 ? template
            : string.Concat(template.AsSpan(0, substitution), guild.Name, template.AsSpan(substitution + 2));
        byte[] notice = GmCommandProtocol.BuildNoticeFrame(text);
        var members = new HashSet<string>(guild.Members, StringComparer.Ordinal);
        int sent = 0;
        foreach (int slot in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(slot, out ClientSession? live) || live is null
                || !live.CanActInGame() || live.CharacterName is not { } memberName
                || !members.Contains(memberName)) continue;
            _ = SendToClientAsync(live, notice);
            sent++;
        }
        _log.Info($"[GuildReply] E8: 公会 \"{guild.Name}\" 联盟已清（版本→{guild.RelationVersion}）⇒ "
            + $"消息 {UnionUndoneMessageCode} 公告发给在线成员 {sent} 人");
    }

    /// <summary>
    /// ★ G-15 余支结案：<c>C1 05 5D ⟨离队者 idx⟩</c> 视口广播 —— 旧账写「本仓视口邻居广播未接线
    /// ⇒ 该通知暂不发」，那是 <c>ViewportTables.BroadcastSeenBy</c>（统一视口轮）落地之前的状态。
    /// <para>原生判据（<c>sub_140358A70</c> L72-99）：在 <c>23000..25999</c> 里找
    /// 「<c>+24 == 3</c>（玩家）∧ <c>+700 &gt; 0</c>（还绑着公会）∧ <c>+142</c> 起的名字与 DS 回程里的
    /// 成员名逐字相等」的那一个槽；命中 ⇒ 把 5B 通知发给<b>他本人</b>，再沿他
    /// <c>+1120</c> 的 75 格视口表把<b>同一条帧</b>发给每一格里 <c>type == 1 || type == 6</c> 的邻居
    /// （本仓 <see cref="ViewportTables.BroadcastSeenBy"/> 的过滤条件正是 1/6，同一口径）。
    /// 找不到在线的离队者 ⇒ 原生扫到尾也不发 ⇒ 本仓同样只记一条 INFO，不猜人。</para>
    /// </summary>
    private void BroadcastGuildLeftNotice(string memberName)
    {
        if (_clientListener is null || memberName.Length == 0)
        {
            return;
        }

        foreach (int slot in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(slot, out ClientSession? live) || live is null
                || !live.CanActInGame())
            {
                continue;
            }

            if (!string.Equals(live.CharacterName, memberName, StringComparison.Ordinal))
            {
                continue;
            }

            // 原生要求 +700 > 0：已经没绑定的人不该再收到「他退会了」。
            if (!Guilds.TryGetBinding((ushort)live.Id, out GuildPlayerBinding? binding)
                || binding.GuildNumber <= 0)
            {
                _log.Info($"[Guild] 0x33 回程里的离队者 \"{memberName}\" 在线但没有 +700 绑定"
                    + " ⇒ 不发 C1 05 5D（原生 if (+24==3 && +700>0) 同判据）");
                return;
            }

            byte[] notice = GuildProtocol.BuildLeftViewportNotice(live.Id);
            _ = SendToClientAsync(live, notice);
            int viewers = ViewportTables.BroadcastSeenBy(live.Id, notice);
            _log.Info($"[Guild] 离队者 \"{memberName}\"(idx={live.Id}) ⇒ C1 05 5D 本人 1 帧"
                + $" + 视口邻居 {viewers} 帧（原生 75 格表里 type==1||6 那几格）");
            return;
        }

        _log.Info($"[Guild] 0x33 回程里的离队者 \"{memberName}\" 不在线 ⇒ 不发 C1 05 5D"
            + "（原生扫 23000..25999 未命中同样不发）");
    }

    /// <summary>
    /// ★ G-15 深支：CG <c>0x53</c> 退会 / 踢人 / 解散 —— 一手 <c>sub_140365390</c>（shard_014，长 11,428）。
    /// <para>原生判序逐支照抄：</para>
    /// <list type="bullet">
    /// <item><c>!dword_1444D44F4 || +700 == 0</c> ⇒ <c>LABEL_12</c> ⇒ <c>C1 04 B1 00</c>
    /// （公会系统未活或无绑定；本仓以 <see cref="GuildProjection.Enabled"/> 承载「公会系统是否已活」，
    /// 原生那枚全局在语料里**只有这一处读、没有写点** ⇒ 生产者未取证）。</item>
    /// <item><c>v12 = strcmp(公会对象+47, 自己名)</c> ⇒ 是否会长；
    /// <c>v13 = strcmp(自己名, 名字1)</c> ⇒ 名字1 是不是自己。</item>
    /// <item><b>非会长</b>：名字1 不是自己 ⇒ <c>C1 04 B1 00</c>；是自己 ⇒ <b>退会</b> ⇒ DEVS <c>[7]=0x33</c>。</item>
    /// <item><b>会长</b>：名字1 不是自己 ⇒ <b>踢人</b> ⇒ 同一张 <c>0x33</c> 请求（目标名 = 名字1）；
    /// 名字1 是自己 ⇒ <b>解散</b> ⇒ DEVS <c>[7]=0x31</c>。</item>
    /// <item>三个工作支都先过<b>个人码</b>：原生把 0x53 的<b>名字2</b>（包 <c>[13..22]</c>）当个人码送进
    /// <c>sub_1404A9040</c> 同一条截断/前缀判据，<b>不过 ⇒ 仍落 <c>C1 04 B1 00</c></b>（不是独立错误号）。</item>
    /// <item>发出 DS 请求后原生**不给客户端任何即时回帧** ⇒ 本仓同样不回；结果只由 DS 回程转发
    /// （见 <see cref="HandleGuildMembershipReply"/>）。</item>
    /// </list>
    /// <para>⚠ 未落的本支（如实登记，不伪造）：原生同一分支还并发
    /// 计时 Buff 删除帧 <c>02/05 00 E8</c>、会长散会时的 ArcaBattle 标记删除 <c>53 00 F8</c>
    /// 与 <c>sub_1404B28E0</c> / <c>sub_140369C20</c> 两个副作用，以及散会前的攻城战守卫
    /// <c>dword_1444D4588 ∧ 公会对象+712 == 某全局名</c> —— 这些子系统本仓未建模 ⇒ 只发成员/公会删除主帧。
    /// 成功回程里原生还给**离队者视口内的玩家**广播 <c>C1 05 5D ⟨idx⟩</c>
    /// （<c>sub_140358A70</c> L84-99 扫 75 格视口表，只发 <c>type==1||6</c> 的邻居），
    /// ★ 2026-10-30 已接：<see cref="BroadcastGuildLeftNotice"/>。</para>
    /// </summary>
    private void HandleGuildLeaveOrDismiss(ClientSession session, ReadOnlySpan<byte> packet,
        GuildProtocol.GuildDeleteRequest request)
    {
        string selfName = session.CharacterName ?? string.Empty;

        // ★ 2026-11-03（ini `GuildDeleteSwitch` → 槽 `0x1444D44F4`）：原生 `sub_140365390`（CG 0x53）
        //   在 0x14036541A 处 `cmp dword [0x1444D44F4], 0` / `je 0x14036545A`（**直接去发帧**），
        //   即开关为 0 时跳过全部业务、回同一枚 4B 结果帧且 [3]=0（拒）。
        //   顺带验证：同处常量 `0x00B104C1` 的小端字节是 `C1 04 B1 00` ⇒ 本仓
        //   `BuildGuildDeleteResult` 的 `0xB1` **是对的**（曾误判为 0xB1 应为 0x0B，已撤回）。
        //   缺省 1 ⇒ 与改前逐字一致。
        if (_config.GuildDeleteSwitch == 0)
        {
            _ = SendToClientAsync(session, GuildProtocol.BuildGuildDeleteResult(0));
            _log.Info($"[Guild] session {session.Id}: GuildDeleteSwitch=0 ⇒ C1 04 B1 00（原生 :0x14036545A 同形）");
            return;
        }

        GuildEntry? guild = null;
        if (Guilds.TryGetBinding((ushort)session.Id, out GuildPlayerBinding binding)
            && binding.GuildNumber > 0
            && Guilds.TryGetGuildByNumber(binding.GuildNumber, out GuildEntry? resolved))
        {
            guild = resolved;
        }

        if (!Guilds.Enabled || guild is null || selfName.Length == 0)
        {
            Guilds.EvaluateLeave(BuildGuildPlayerView(session));
            _ = SendToClientAsync(session, GuildProtocol.BuildGuildDeleteResult(0));
            _log.Warn($"[Guild] session {session.Id}: 0x53 name1=\"{request.Name1}\" ⇒ 公会系统未活或无有效绑定 ⇒ " +
                "C1 04 B1 00（一手 LABEL_12 同形）");
            return;
        }

        bool isMaster = string.Equals(guild!.MasterName, selfName, StringComparison.Ordinal);
        bool nameIsSelf = string.Equals(request.Name1, selfName, StringComparison.Ordinal);
        if (!isMaster && !nameIsSelf)
        {
            _ = SendToClientAsync(session, GuildProtocol.BuildGuildDeleteResult(0));
            _log.Warn($"[Guild] session {session.Id}: 0x53 name1=\"{request.Name1}\" 非会长且不是自己 ⇒ " +
                "C1 04 B1 00（原生 if (v12) { if (v13) goto LABEL_12 }）");
            return;
        }

        // 名字2 = 个人码（原生 sub_140365390 内联 sub_1404A9040 的实参就是包 [13..22]）
        if (!AccountAcceptsPersonalCode(session, packet.Slice(13, 10)))
        {
            _ = SendToClientAsync(session, GuildProtocol.BuildGuildDeleteResult(0));
            _log.Warn($"[Guild] session {session.Id}: 0x53 名字2 个人码不过 ⇒ C1 04 B1 00（原生共用 LABEL_12）");
            return;
        }

        bool dismiss = isMaster && nameIsSelf;
        byte code = dismiss ? GuildDataServerProtocol.CodeGuildDelete : GuildDataServerProtocol.CodeMemberDelete;
        byte[] frame = GuildDataServerProtocol.BuildMembershipDelRequest(
            code, (ushort)session.Id, guild.Name, request.Name1);
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            _log.Warn($"[Guild] session {session.Id}: 0x53 {(dismiss ? "解散" : "退会/踢人")} 因 DataServer 不可用而未发出");
            return;
        }

        if (!ds.TrySendToUpstream(frame))
        {
            _log.Warn($"[Guild] session {session.Id}: 0x53 DS 0x{code:X2} 发送失败 ⇒ 本地镜像不动（原生不回即时帧）");
            return;
        }

        _log.Info($"[Guild] session {session.Id}: 0x53 ⇒ DS 0x{code:X2} guild=\"{guild.Name}\" target=\"{request.Name1}\" " +
            $"{(dismiss ? "dismiss" : nameIsSelf ? "leave" : "kick")}");
    }

    private void HandleGuildJoinAnswer(ClientSession responder, GuildProtocol.GuildJoinAnswer answer)
    {
        if (_clientListener is null || !_clientListener.TryGetSession(answer.ApplicantIndex, out ClientSession? applicant)
            || applicant is null || !applicant.CanActInGame()) return;
        if (!Guilds.TryGetBinding((ushort)responder.Id, out var responderBinding)
            || !Guilds.TryGetBinding((ushort)applicant.Id, out var applicantBinding)
            || responderBinding.PendingTarget != applicant.Id || applicantBinding.PendingTarget != responder.Id) return;
        GuildResultVerdict verdict = Guilds.EvaluateResult(BuildGuildPlayerView(responder), BuildGuildPlayerView(applicant),
            answer.Answer, applyMembership: false);
        if (verdict.Outcome == GuildOpOutcome.Reject)
        {
            // ★ 原版三支 gens 拒绝发回<b>答复方本人</b>（`sub_140364A40` 的 LABEL_40 用 n0x658F），
            //   其余支发帧内申请人（n0x6590）⇒ 收件人由裁决带出来，不能恒发申请人。
            ClientSession rejectTo = verdict.RecipientIndex == (ushort)responder.Id ? responder : applicant;
            _ = SendToClientAsync(rejectTo, GuildProtocol.BuildGuildError(verdict.ErrorSub));
            return;
        }
        if (!verdict.IsAccepted || !Guilds.TryGetGuildByNumber(verdict.GuildNumber, out GuildEntry? guild)) return;
        byte[] request = GuildDataServerProtocol.BuildMemberAddRequest((ushort)applicant.Id, guild.Name, verdict.MemberName);
        if (!_upstreams.TryGetValue("DataServer", out var ds) || !ds.TrySendToUpstream(request))
        {
            _log.Warn("[Guild] member-add submission failed; local membership unchanged");
            _ = SendToClientAsync(applicant, GuildProtocol.BuildGuildError(GuildJoinError.BusyOrNotAccepting));
        }
    }

    private void HandleGuildCreateReply(ReadOnlySpan<byte> frame)
    {
        if (frame[11] != 1) return; // DS flags the requester copy; broadcasts are not client replies.
        int index = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(16, 2));
        string characterName = ReadGuildName(frame.Slice(18, 11));
        string guildName = ReadGuildName(frame.Slice(29, 9));
        ClientSession? current = null;
        _clientListener?.TryGetSession(index, out current);
        string accountId = current?.AccountId ?? string.Empty;
        string currentCharacter = current?.CharacterName ?? string.Empty;
        // Consume matched failure replies too, otherwise a failed DS create would
        // leave this slot permanently blocked. A stale matching reply is retired
        // even if the old session has already left the listener table.
        if (!_pendingGuildCreates.TryTakeMatched(index, current, accountId, currentCharacter,
                characterName, guildName)) return;
        if (current is null || current.IsClosing || !current.Authenticated || !current.CanActInGame()) return;
        _ = SendToClientAsync(current, GuildProtocol.BuildGuildCreateResult(frame[10]));
    }

    private void ApplyGuildMembersToLiveSessions(GuildEntry guild)
    {
        if (_clientListener is null) return;
        var names = new HashSet<string>(guild.Members, StringComparer.Ordinal);
        foreach (int slot in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(slot, out ClientSession? live) || live is null) continue;
            if (!live.CanActInGame() || string.IsNullOrEmpty(live.CharacterName)) continue;
            if (names.Contains(live.CharacterName)) Guilds.BindPlayer((ushort)live.Id, guild.Number);
            else Guilds.UnbindPlayerFromGuild((ushort)live.Id, guild.Number);
        }
    }

    private static string ReadGuildName(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        if (end < 0) end = bytes.Length;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding("GBK").GetString(bytes[..end]);
    }

    private void HandleGuildCreateRequest(ClientSession session, GuildProtocol.GuildCreateAnswer request)
    {
        // ★ 2026-11-03（ini `GuildCreateSwitch` → 槽 `0x1444D44F0`）：原生建会 handler 在
        //   `0x14045C7DD` 处 `cmp dword [0x1444D44F0], 0` / `jne 继续`，为 0 时取**语言串 590**
        //   (`0x24E`) 经 `sub_1403EB490` 发提示后中止。
        //   本仓没有 Common.dat 的语言串表 ⇒ 用既有的 `BuildGuildCreateResult(2)`（同一链路上
        //   既有的拒绝码）代替那条提示帧，**不伪造 590 的文案**。
        //   缺省 1 ⇒ 与改前逐字一致。
        if (_config.GuildCreateSwitch == 0)
        {
            _ = SendToClientAsync(session, GuildProtocol.BuildGuildCreateResult(2));
            _log.Info($"[Guild] session {session.Id}: GuildCreateSwitch=0 ⇒ 建会拒绝（原生 :0x14045C7DD 同门）");
            return;
        }

        string characterName = session.CharacterName ?? string.Empty;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        int guildNameBytes = Encoding.GetEncoding("GBK").GetByteCount(request.GuildName);

        // ★ 2026-11-03（ini `GuildCreateMinLevel`/`GuildCreateMinReset` → 槽 `0x1444D44F8`/`0x1444D44FC`）：
        //   原生在建会 handler 里（`0x14045C952` 起）先取 `movsx eax, word [rbx+0xB8]`（角色等级），
        //   `0x14045C959 cmp eax, dword [0x1444D44F8]` / `jl` ⇒ 不足则取语言串 246 提示后中止；
        //   紧接着 `cmp dword [rbx+0x910], dword [0x1444D44FC]`（转生次数）同理。
        //   本仓此前只校验名字长度 ⇒ 低级角色也能建会（部署件 MinLevel=100，正好被漏掉）。
        //   缺省两键都是 0（= 原生缺键时的 GetPrivateProfileInt 缺省，等于不设门槛）⇒ 仅当部署配了才生效。
        if (session.Attributes is { } createAttrs)
        {
            int resetCount = _objectTable?.GetUser((int)session.Id) is { } creatorObject
                ? GetGoInt(creatorObject, "Reset")
                : 0;
            if (createAttrs.Level < _config.GuildCreateMinLevel)
            {
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildCreateResult(2));
                _log.Info(
                    $"[Guild] session {session.Id}: 等级 {createAttrs.Level} < GuildCreateMinLevel " +
                    $"{_config.GuildCreateMinLevel} ⇒ 建会拒绝（原生 :0x14045C959 同门）");
                return;
            }

            if (resetCount < _config.GuildCreateMinReset)
            {
                _ = SendToClientAsync(session, GuildProtocol.BuildGuildCreateResult(2));
                _log.Info(
                    $"[Guild] session {session.Id}: 转生 {resetCount} < GuildCreateMinReset " +
                    $"{_config.GuildCreateMinReset} ⇒ 建会拒绝（原生 :0x14045C967 同门）");
                return;
            }
        }

        if (!session.Authenticated || !session.CanActInGame() || string.IsNullOrEmpty(characterName)
            || guildNameBytes is < 3 or > 8)
        {
            _ = SendToClientAsync(session, GuildProtocol.BuildGuildCreateResult(2));
            return;
        }
        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            _log.Warn($"[Guild] session {session.Id}: create request held because DataServer is unavailable");
            return;
        }
        int slot = session.Id;
        if (!_pendingGuildCreates.TryBegin(slot, session, session.AccountId ?? string.Empty, characterName, request.GuildName))
        {
            _log.Warn($"[Guild] session {slot}: create still pending for this slot; CG55 ignored until matching DS reply or GS process restart");
            return;
        }
        byte[] frame = GuildDataServerProtocol.BuildCreateRequest((ushort)session.Id, request.GuildName,
            characterName, request.Sub, request.Emblem);
        if (!ds.TrySendToUpstream(frame))
        {
            // The transport reports false after an attempted send, so a partial
            // write cannot be ruled out. Keep the no-nonce transaction quarantined.
            _log.Warn($"[Guild] session {session.Id}: create send reported failure; pending identity retained until matching DS reply or GS process restart");
        }
        else _log.Info($"[Guild] session {slot}: create pending guild='{request.GuildName}' until matched DS result or GS process restart");
    }
}
