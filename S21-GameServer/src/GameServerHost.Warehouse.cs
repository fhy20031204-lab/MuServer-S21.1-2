using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

/// <summary>
/// Main warehouse (0x05/00 read-open, 0x05/30 save, client NPC 0x30, close
/// 0x82 and password 0x83) + <b>0x24 旗 2 取放</b>. The 6000-byte DEVS blob is
/// decoded into 240 × 312B slots on load (<c>sub_1404BA590</c>) and re-encoded
/// on save (<c>sub_140379720</c>); movement follows <c>sub_140395740</c>
/// (store), <c>sub_140394B80</c> (withdraw) and the inline warehouse↔warehouse
/// branch. Password open/unlock/set/clear follows the native
/// <c>sub_1404BA3E0</c> (object +1234 PW / +1236 lock).
/// </summary>
internal sealed partial class GameServerHost
{
    private readonly ConcurrentDictionary<int, WarehouseSessionState> _warehouseSessions = new();

    private sealed class WarehouseSessionState
    {
        public readonly object Sync = new();
        public bool Opening;
        public bool Loaded;
        public long SessionToken;
        public long AccountIndex;
        public string AccountId = string.Empty;
        public int Number;
        public int Money;
        public int Password;
        public byte Lock;
        /// <summary>★ G-38②：原生对象 <c>+1232</c> 的仓库操作计数（<c>++[+1232]</c>，字节回绕）。
        /// 本仓记在会话状态上（对象裸偏移未建模），仅用于自检锁定「每次成功存取都 +1」。</summary>
        public byte OperationCount;
        public long OpeningStartedAtTick;
        public ItemSlot[] Slots = WarehouseProtocol.CreateEmptySlots();
    }

    /// <summary>Consumes only the native warehouse NPC conversation and close requests.</summary>
    internal bool TryHandleWarehouseClient(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3) return false;
        if (frame[2] == WarehouseProtocol.ClientNpcTalk)
        {
            if (frame.Length < 5) return false;
            int npcIndex;
            lock (session.ActionSync)
            {
                if (!TryValidateWarehouseNpc(session, frame, out GameObject? npc) || npc is null) return false;
                npcIndex = npc.Index;
                if (_objectTable?.GetUser(session.Id) is { } player)
                    _luaInterp?.QuestState.SetCurrentNpc(session.Id, player, GetGoInt(npc, "Class"));
            }

            // Lua runs outside ActionSync (the interpreter gate must never be acquired
            // while holding a session action lock). A handled NPC conversation consumes
            // the native warehouse operation; otherwise revalidate before opening it.
            if (DispatchLuaHook(LuaHook.NpcTalk, session.Id, npcIndex) != 0) return true;

            lock (session.ActionSync)
            {
                if (!TryValidateWarehouseNpc(session, frame, out _)) return true;
                RequestWarehouseOpen(session);
            }
            return true;
        }

        if (frame[2] == WarehouseProtocol.ClientClose)
        {
            CloseWarehouse(session);
            return true;
        }

        if (frame[2] == WarehouseProtocol.ClientPassword)
        {
            HandleWarehousePassword(session, frame);
            return true;
        }

        // ★ G-38①：CG 0x81 仓库金币存取（原生 sub_1404B9E60，分发器 case 129）—— 此前零入口，
        //   玩家在仓库窗口的「金币存入/取出」点了没有任何反应。
        if (frame[2] == WarehouseProtocol.ClientMoneyMove)
        {
            HandleWarehouseMoneyMove(session, frame);
            return true;
        }

        return false;
    }

    /// <summary>Consumes matched 0x05/00 contents and first-row-created acknowledgments.</summary>
    internal bool TryHandleWarehouseDataServerReply(byte[] raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != WarehouseProtocol.DataHead || header.SubHead is not (WarehouseProtocol.ReadSub or WarehouseProtocol.CreatedSub))
            return false;

        if (!WarehouseProtocol.TryReadIdentity(raw, out ushort sessionId, out string accountId, out long accountIndex))
        {
            _log.Warn($"[Warehouse] malformed identity reply size={raw.Length}");
            return true;
        }

        if (_clientListener?.TryGetSession(sessionId, out ClientSession? session) != true || session is null
            || session.IsClosing)
        {
            _log.Warn($"[Warehouse] stale reply session={sessionId}; ignored");
            return true;
        }

        if (!_warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? state))
        {
            _log.Warn($"[Warehouse] unrequested reply session={sessionId}; ignored");
            return true;
        }
        lock (session.ActionSync)
        lock (state.Sync)
        {
            if (!state.Opening || state.Loaded
                || state.SessionToken != session.SessionToken
                || state.AccountIndex != accountIndex
                || session.JoinAccountIndex != state.AccountIndex
                || !string.Equals(session.AccountId, state.AccountId, StringComparison.Ordinal)
                || (session.InterfaceWord & 0xFFC0u) != 0x180u
                || (session.InterfaceWord & 0x3u) != 1
                || !string.Equals(state.AccountId, accountId, StringComparison.Ordinal))
            {
                _log.Warn($"[Warehouse] reply identity/state mismatch session={sessionId}; ignored");
                return true;
            }

            byte[] items;
            int money;
            int password;
            if (header.SubHead == WarehouseProtocol.CreatedSub)
            {
                if (!WarehouseProtocol.IsCreatedAck(raw))
                {
                    _log.Warn($"[Warehouse] malformed create ack session={sessionId} size={raw.Length}");
                    return true;
                }
                items = Enumerable.Repeat((byte)0xFF, WarehouseProtocol.ItemsLength).ToArray();
                money = 0;
                password = 0;
            }
            else
            {
                if (!WarehouseProtocol.TryParseReadReply(raw, out WarehouseProtocol.ReadReply reply))
                {
                    _log.Warn($"[Warehouse] malformed read reply session={sessionId} size={raw.Length}");
                    return true;
                }
                items = reply.Items;
                money = reply.Money;
                password = reply.Password;
            }

            state.Slots = WarehouseProtocol.DecodeSlots(items, _itemTable);
            state.Money = money;
            state.Password = password;
            // ★ G-36：原生角色载入时 WarehouseLock = -1（0xFF），开仓不改锁；
            //   随后状态帧按 PW>0 ? 1（锁）/12（已解）推送 ⇒ 客户端弹密码框。
            state.Lock = WarehouseProtocol.LockUnknown;
            state.Loaded = true;
            state.Opening = false;
            session.InterfaceWord = (session.InterfaceWord & 0xFFFF0000u) | 0x185u;
            SetWarehouseObjectProjection(session, state);

            _ = SendToClientAsync(session, WarehouseProtocol.BuildOpenAck(), marker: 0xC3);
            if (header.SubHead == WarehouseProtocol.ReadSub)
            {
                _ = SendToClientAsync(session, WarehouseProtocol.BuildItemList(state.Slots, _itemTable), marker: 0xC2);
            }
            _ = SendToClientAsync(session, WarehouseProtocol.BuildMoneyUpdate(money, unchecked((uint)session.Money)));
            if (header.SubHead == WarehouseProtocol.ReadSub)
                _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordState((short)password, state.Lock));

            _log.Info($"[Warehouse] session {sessionId}: opened number={state.Number}, money={money}, " +
                $"items={CountWarehouseItems(state.Slots)} via 0x05/{header.SubHead:X2}");
        }
        return true;
    }

    private bool TryValidateWarehouseNpc(ClientSession session, ReadOnlySpan<byte> frame, out GameObject? npc)
    {
        npc = null;
        if (!session.CanActInGame() || session.Type is not (SessionType.Player or SessionType.Bot)
            || (session.InterfaceWord & 0x3u) != 0
            || (session.InterfaceWord & 0xFFC0u) == 0x180u
            || string.IsNullOrWhiteSpace(session.AccountId)
            || session.JoinAccountIndex < 0)
        {
            return false;
        }

        int index = (frame[3] << 8) | frame[4];
        GameObject? candidate = _objectTable?.GetUser(index);
        if (candidate is null || !candidate.IsAlive
            || !candidate.TryGet("Type", out object? typeRaw) || Convert.ToInt32(typeRaw) != GameObject.ObjectTypeNpc
            || !candidate.TryGet("Class", out object? classRaw) || Convert.ToInt32(classRaw) != 0xF0
            || !candidate.TryGet("Map", out object? mapRaw) || Convert.ToInt32(mapRaw) != session.MapNumber
            || !candidate.TryGet("X", out object? xRaw) || !candidate.TryGet("Y", out object? yRaw)
            || session.Attributes is not { } attrs
            || Math.Abs(Convert.ToInt32(xRaw) - attrs.PositionX) > 5
            || Math.Abs(Convert.ToInt32(yRaw) - attrs.PositionY) > 5)
        {
            return false;
        }

        npc = candidate;
        return true;
    }

    private void RequestWarehouseOpen(ClientSession session)
    {
        WarehouseSessionState state = _warehouseSessions.GetOrAdd(session.Id, static _ => new WarehouseSessionState());
        lock (session.ActionSync)
        lock (state.Sync)
        {
            if (!session.CanActInGame() || (session.InterfaceWord & 0x3u) != 0
                || (session.InterfaceWord & 0xFFC0u) == 0x180u
                || string.IsNullOrWhiteSpace(session.AccountId) || session.JoinAccountIndex < 0
                || state.Opening || state.Loaded) return;
            if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
            {
                _log.Warn($"[Warehouse] session {session.Id}: DataServer unavailable");
                return;
            }

            state.Opening = true;
            state.SessionToken = session.SessionToken;
            state.AccountId = session.AccountId ?? string.Empty;
            state.AccountIndex = session.JoinAccountIndex;
            state.Number = 0; // The native class 0xF0 NPC opens the main warehouse.
            state.OpeningStartedAtTick = Environment.TickCount64;
            state.Money = 0;
            state.Password = 0;
            state.Lock = WarehouseProtocol.LockUnknown;
            state.Slots = WarehouseProtocol.CreateEmptySlots();
            session.InterfaceWord = (session.InterfaceWord & 0xFFFF0000u) | 0x181u;

            byte[] request;
            try { request = WarehouseProtocol.BuildReadRequest(session, state.Number); }
            catch (ArgumentException ex)
            {
                state.Opening = false;
                session.InterfaceWord &= 0xFFFF0000u;
                _log.Warn($"[Warehouse] session {session.Id}: request rejected: {ex.Message}");
                return;
            }

            if (!ds.TrySendToUpstream(request))
            {
                state.Opening = false;
                session.InterfaceWord &= 0xFFFF0000u;
                _log.Warn($"[Warehouse] session {session.Id}: 0x05/00 send failed");
                return;
            }

            _log.Info($"[Warehouse] session {session.Id}: requested main warehouse 0x05/00");
        }
    }

    private void CloseWarehouse(ClientSession session)
    {
        if (!_warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? state)) return;
        lock (session.ActionSync)
        lock (state.Sync)
        {
            if (!session.CanActInGame() || !state.Loaded || state.Opening
                || state.SessionToken != session.SessionToken
                || state.AccountIndex != session.JoinAccountIndex
                || !string.Equals(state.AccountId, session.AccountId, StringComparison.Ordinal)
                || (session.InterfaceWord & 0xFFC0u) != 0x180u)
            {
                return;
            }
            if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
            {
                _log.Warn($"[Warehouse] session {session.Id}: close held; DataServer unavailable");
                return;
            }

            byte[] save = WarehouseProtocol.BuildSaveRequest(session, state.Number, state.Money, state.Password,
                WarehouseProtocol.EncodeItems(state.Slots));
            if (!ds.TrySendToUpstream(save))
            {
                _log.Warn($"[Warehouse] session {session.Id}: 0x05/30 send failed; warehouse remains open");
                return;
            }

            state.Loaded = false;
            state.Opening = false;
            session.InterfaceWord &= 0xFFFF0000u;
            SetWarehouseObjectProjection(session, state, loaded: false);
            _ = SendToClientAsync(session, WarehouseProtocol.BuildCloseReply());
            RemoveWarehouseState(session.Id, state);
            _log.Info($"[Warehouse] session {session.Id}: saved unchanged raw warehouse blob and closed");
        }
    }

    /// <summary>
    /// ★ G-36：CG 0x83 仓库密码（一手 <c>sub_1404BA3E0</c>）。
    /// type 0 = 解锁（锁为 0 时静默；PW 匹配 ⇒ 锁 0 + state 12，否则 state 10）·
    /// type 1 = 设置（锁 0/0xFF 才允许；个人码过 ⇒ 存 PW + 锁 1 + state 1，否则 13；已锁 ⇒ 11）·
    /// type 2 = 解除（个人码过 ⇒ PW=0 + 锁 0 + state 0，否则 13）。回帧 = <c>C1 04 71 &lt;state&gt;</c>。
    /// 注意：原生载入时锁 = 0xFF，故开仓状态帧对「有密码」的仓推 state 1（弹框），不再 fail-open。
    /// <para>★ G-38③ 复核改判（一手门序 <c>sub_1404BA3E0</c>：
    /// <c>(v7 &amp; 3) != 0 &amp;&amp; (v7 &amp; 0xFFC0) == 0x180 &amp;&amp; (v7 &amp; 0x3C) != 0</c>）：
    /// 原生 0x83 <b>同样</b>要求窗口全开（<c>&amp;0x3C ≠ 0</c>），而该位组合只在 DS 装载回程
    /// （<c>sub_1404BA590</c>）落地后才成立 ⇒ 本仓的 <c>state.Loaded</c> 门与原生<b>等价</b>，
    /// 不是「多一道门」；真正的残差是本仓此前<b>少查</b> <c>&amp;3 ≠ 0</c> 那一段，本刀补齐。
    /// 「未开仓时原生也允许设/解密码」的原述作废。</para>
    /// <para>★ G-38④：个人码门已按 <c>sub_1404A9040</c> 建模（见 <see cref="AccountAcceptsPersonalCode"/>），
    /// <c>PersonalCodeCheck=1</c> 不再恒拒；解锁支（type 0）原生不查个人码，本仓同样不查。</para>
    /// </summary>
    private void HandleWarehousePassword(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 6) return;
        if (!_warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? state)) return;
        lock (session.ActionSync)
        lock (state.Sync)
        {
            if (!session.CanActInGame() || !state.Loaded || state.Opening
                || state.SessionToken != session.SessionToken
                || state.AccountIndex != session.JoinAccountIndex
                || !string.Equals(state.AccountId, session.AccountId, StringComparison.Ordinal)
                || (session.InterfaceWord & 0x3u) == 0
                || (session.InterfaceWord & 0xFFC0u) != 0x180u
                || (session.InterfaceWord & 0x3Cu) == 0)
            {
                return;
            }

            byte type = frame[3];
            short password = (short)BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2));
            switch (type)
            {
                case 0: // unlock
                    if (state.Lock == 0) return; // native: no reply when already unlocked
                    if ((short)state.Password == password)
                    {
                        state.Lock = 0;
                        _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordResult(12), marker: 0x71);
                        _log.Info($"[Warehouse] session {session.Id}: password unlocked (state 12)");
                    }
                    else
                    {
                        _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordResult(10), marker: 0x71);
                        _log.Warn($"[Warehouse] session {session.Id}: wrong warehouse password (state 10)");
                    }
                    return;

                case 1: // set
                    if (state.Lock is not (0 or WarehouseProtocol.LockUnknown))
                    {
                        _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordResult(11), marker: 0x71);
                        _log.Warn($"[Warehouse] session {session.Id}: warehouse already locked; set rejected (state 11)");
                        return;
                    }
                    if (frame.Length < 16 || !AccountAcceptsPersonalCode(session, frame.Slice(6, 10)))
                    {
                        _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordResult(13), marker: 0x71);
                        _log.Warn($"[Warehouse] session {session.Id}: personal code check failed; set rejected (state 13)");
                        return;
                    }
                    state.Password = password;
                    state.Lock = 1;
                    SetWarehouseObjectProjection(session, state);
                    _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordResult(1), marker: 0x71);
                    _log.Info($"[Warehouse] session {session.Id}: warehouse password set (state 1)");
                    return;

                case 2: // clear
                    if (frame.Length < 16 || !AccountAcceptsPersonalCode(session, frame.Slice(6, 10)))
                    {
                        _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordResult(13), marker: 0x71);
                        _log.Warn($"[Warehouse] session {session.Id}: personal code check failed; clear rejected (state 13)");
                        return;
                    }
                    state.Password = 0;
                    state.Lock = 0;
                    SetWarehouseObjectProjection(session, state);
                    _ = SendToClientAsync(session, WarehouseProtocol.BuildPasswordResult(0), marker: 0x71);
                    _log.Info($"[Warehouse] session {session.Id}: warehouse password cleared (state 0)");
                    return;

                default:
                    return; // native: out-of-range type is silent
            }
        }
    }

    /// <summary>
    /// ★ G-38①：CG 0x81 仓库金币存取 —— 一手 <c>sub_1404B9E60</c>（分发器 <c>sub_1404162C0:case 129</c>）。
    /// <para>门与算式逐支照抄原生：</para>
    /// <list type="bullet">
    /// <item>接口状态字三段门（<c>+1164</c> 的 <c>&amp;3 ≠ 0</c> / <c>&amp;0xFFC0 = 0x180</c> / <c>&amp;0x3C ≠ 0</c>）
    /// 不过 ⇒ <b>零回帧</b>（原生整段函数体都在该门内）。</item>
    /// <item>方向 <c>pkt[3]</c>：0 = 背包→仓库、1 = 仓库→背包；<b>≥2 ⇒ 裸 return（零回帧）</b>。</item>
    /// <item>金额门 = 原生 <c>(v - 1) &lt;= 0x7FFFFFFE</c> 即 <c>[1, 0x7FFFFFFF]</c>；不过 ⇒ <b>拒帧</b>。</item>
    /// <item>存：要求 <c>仓钱 + 金额 ≤ 0x7FFFFFFF</c> 且 <c>金额 ≤ 背包钱</c>；扣背包钱（原生 <c>max(0, …)</c>）
    /// → 22B 金钱同步帧 → 加仓钱。<b>不查仓库锁</b>（原生该支没有 <c>+1236</c> 判据）。</item>
    /// <item>取：先查 <c>+1236 != 1</c>（锁着 ⇒ 直接拒帧），再 <c>金额 ≤ 仓钱</c> → 扣仓钱 → 背包钱
    /// <c>min(2e9, …)</c> → 同步帧 → 手续费 <c>sub_1404B9DF0(level, PW)</c>：<b>背包钱够则扣背包钱</b>（并再同步一次），
    /// 否则<b>仓钱够则扣仓钱</b>，两者都不够 ⇒ <b>整笔回滚</b>（仓钱加回、背包钱减回并同步）后发拒帧。</item>
    /// <item>成功 ⇒ <c>++[+1232]</c>（原生该字节计数）+ 12B <c>C1 0C B7 01 ⟨仓钱⟩⟨背包钱⟩</c>；
    /// 拒 ⇒ <c>C1 0C B7 00</c> 且<b>两个钱字段清零</b>（原生 <c>v33 = 0</c>，客户端按「钱没变」自绘）。</item>
    /// </list>
    /// <para>⚠ 本仓边界（如实登记，不伪造）：① 仓库财务镜像（仓钱/锁/PW）在开仓 DS 回程后才存在，
    /// 未开仓（无 state / 未 Loaded）时本支静默拒 —— ★ 2026-10-29 一手复核：这与原生**一致**，
    /// 旧注「原生随选角 <c>sub_1404BA590</c> 装载 ⇒ 未开仓也能搬钱」是**错的**：<c>sub_1404BA590</c>
    /// 是 <c>CWarehouse::DGWarehouseItemRecv</c>（开仓请求的 DG 回程），函数体整体门在
    /// <c>&amp;3 ≠ 0 ∧ &amp;0xFFC0 = 0x180 ∧ &amp;0x3C = 0 ∧ !p[453]</c> 上（= 「请求已发、尚未装载」窗口），
    /// 而 <c>0x81</c> 自己要求 <c>&amp;0x3C ≠ 0</c>（窗口已开）⇒ 原生未开仓同样不动作，无装载时机差异；
    /// ② 原生外层四道对象门（<c>v5[6]==3</c> / <c>+128 ∈ {1,6}</c> / <c>+30 ≤ 0</c> / <c>+3432==0</c>）
    /// 在重写版由 <see cref="ClientSession.CanActInGame"/> + 会话身份等价承载，不逐偏移伪造；
    /// ③ <c>+1232</c> 计数记在会话状态上（对象裸偏移未建模）。</para>
    /// </summary>
    private void HandleWarehouseMoneyMove(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 8) return;   // 原生无长度门 ⇒ 按它实际读的字段下界（[3] 与 [4..7]）
        byte direction = frame[3];
        if (direction is not (WarehouseProtocol.MoneyMoveDeposit or WarehouseProtocol.MoneyMoveWithdraw))
        { return; }                     // 原生：方向 ≥2 裸 return，零回帧

        uint amount = BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(4, 4));   // 原生按 u32 读并做无符号门
        if (!_warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? state)) return;

        lock (session.ActionSync)
        lock (state.Sync)
        {
            if (!session.CanActInGame() || !state.Loaded || state.Opening
                || state.SessionToken != session.SessionToken
                || state.AccountIndex != session.JoinAccountIndex
                || !string.Equals(state.AccountId, session.AccountId, StringComparison.Ordinal))
            { return; }

            if ((session.InterfaceWord & 0x3u) == 0 || (session.InterfaceWord & 0xFFC0u) != 0x180u
                || (session.InterfaceWord & 0x3Cu) == 0)
            { return; }                 // 原生整段在该门内 ⇒ 不过则零回帧

            bool ok;
            if (direction == WarehouseProtocol.MoneyMoveDeposit)
            {
                ok = amount - 1 <= 0x7FFFFFFE
                    && (long)state.Money + amount <= 0x7FFFFFFF
                    && amount <= session.Money;
                if (ok)
                {
                    session.Money = Math.Max(0, session.Money - amount);
                    SyncCharacterMoney(session);
                    state.Money += unchecked((int)amount);
                }
            }
            else
            {
                int fee = WarehouseProtocol.ComputeFee(
                    session.Attributes?.Level ?? 0, unchecked((short)state.Password));
                if (state.Lock == 1)
                {
                    ok = false;         // 原生：锁着 ⇒ 落入拒帧（不是静默）
                }
                else
                {
                    ok = amount - 1 <= 0x7FFFFFFE && amount <= state.Money;
                    if (ok)
                    {
                        state.Money -= unchecked((int)amount);
                        session.Money = Math.Min(2_000_000_000L, session.Money + amount);
                        SyncCharacterMoney(session);
                        if (session.Money >= fee)
                        {
                            session.Money = Math.Max(0, session.Money - fee);
                            SyncCharacterMoney(session);
                        }
                        else if (state.Money >= fee)
                        {
                            state.Money -= fee;
                        }
                        else
                        {
                            // 原生回滚：仓钱加回、背包钱减回（并再同步一次），随后走拒帧
                            state.Money += unchecked((int)amount);
                            if (session.Money >= amount)
                            {
                                session.Money = Math.Max(0, session.Money - amount);
                                SyncCharacterMoney(session);
                            }
                            ok = false;
                        }
                    }
                }
            }

            if (ok)
            {
                state.OperationCount = unchecked((byte)(state.OperationCount + 1));   // 原生 ++[+1232]
                SetWarehouseObjectProjection(session, state);
                _log.Info($"[Warehouse] session {session.Id}: money {(direction == 0 ? "stored" : "taken")} "
                    + $"amount={amount} warehouse={state.Money} ops={state.OperationCount}");
            }
            else
            {
                _log.Warn($"[Warehouse] session {session.Id}: money move rejected direction={direction} "
                    + $"amount={amount} warehouse={state.Money} lock={state.Lock}");
            }

            _ = SendToClientAsync(session, WarehouseProtocol.BuildMoneyMoveResult(
                ok, ok ? state.Money : 0, ok ? session.Money : 0));
        }
    }

    /// <summary>角色钱的 22B 同步帧（原生 <c>sub_14041FAD0</c>）。</summary>
    private void SyncCharacterMoney(ClientSession session)
        => _ = SendToClientAsync(session, QuestProtocol.BuildMoneyUpdateFrame(unchecked((uint)session.Money)));

    private void SetWarehouseObjectProjection(ClientSession session, WarehouseSessionState state, bool loaded = true)
    {
        GameObject? player = _objectTable?.GetUser(session.Id);
        player?.TrySet("LoadWarehouse", loaded ? 1 : 0);
        player?.TrySet("WarehouseMoney", loaded ? state.Money : 0);
        player?.TrySet("WarehousePW", loaded ? state.Password : 0);
        player?.TrySet("WarehouseNumber", loaded ? state.Number : 0);
    }

    private static int CountWarehouseItems(ItemSlot[] slots)
    {
        int count = 0;
        foreach (ItemSlot slot in slots)
            if (!slot.IsEmpty && slot.ItemIndex <= ItemRecordDecoder.ItemIndexMax) count++;
        return count;
    }

    // ================================================================
    //  0x24 旗 2 —— 仓库取放（P0-6）
    // ================================================================

    /// <summary>
    /// 仓库移动的宿主门（原生分发器 <c>sub_140397580:L43</c>）：旗 2 要求
    /// <c>+1164</c> 三段（<c>&amp;3 ≠ 0</c> / <c>&amp;0xFFC0 = 0x180</c> / <c>&amp;0x3C ≠ 0</c>）、
    /// 仓库已装载（<c>p[453]</c>）、锁 ≠ 1（<c>+1236</c>）。调用方持 <c>ActionSync</c>。
    /// </summary>
    private bool WarehouseMoveStateAllows(ClientSession session, WarehouseSessionState state) =>
        session.CanActInGame() && state.Loaded && !state.Opening
        && state.SessionToken == session.SessionToken
        && state.AccountIndex == session.JoinAccountIndex
        && string.Equals(state.AccountId, session.AccountId, StringComparison.Ordinal)
        && (session.InterfaceWord & 0x3u) != 0
        && (session.InterfaceWord & 0xFFC0u) == 0x180u
        && (session.InterfaceWord & 0x3Cu) != 0
        && state.Lock != 1;

    /// <summary>背包→仓库（<c>sub_140395740</c>）。成功回 24B <c>C3 18 4B</c>（[4]=2、仓槽、仓记录外观）。</summary>
    private bool TryWarehouseStore(ClientSession session, ItemFamilyProtocol.MoveRequest request)
    {
        if (!_warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? state)) return false;
        lock (state.Sync)
        {
            if (!WarehouseMoveStateAllows(session, state)) return false;
            TradeSession? ownTrade = _tradeSessions.FindByParticipant(session.Id);
            if (!WarehouseMoveExecutor.TryStore(
                    session, state.Slots, request.SourceSlot, request.TargetSlot, _itemTable,
                    session.Attributes?.ExtWarehouse ?? 0,
                    ownTrade is null ? null : BoxOf(ownTrade, session.Id),
                    s => PersonalShopDuplicateHits(session, s),
                    _log.Info, _log.Warn))
            {
                return false;
            }

            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildMoveReply(
                ItemFamilyProtocol.MoveStorageWarehouse, request.TargetSlot,
                state.Slots[request.TargetSlot].EncodeAppearance15()));
            // 目标槽是仓槽，不是背包槽 —— 只按背包源槽判定装备重算。
            RecalculateEquipmentAfterMove(session, request.SourceSlot, request.SourceSlot);
            return true;
        }
    }

    /// <summary>仓库→背包 / 仓内移动（<c>sub_140394B80</c> + 分发器内联旗 2↔2 支）。</summary>
    private bool TryWarehouseTake(ClientSession session, ItemFamilyProtocol.MoveRequest request)
    {
        if (!_warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? state)) return false;
        lock (state.Sync)
        {
            if (!WarehouseMoveStateAllows(session, state)) return false;
            TradeSession? ownTrade = _tradeSessions.FindByParticipant(session.Id);
            TradeBox? ownBox = ownTrade is null ? null : BoxOf(ownTrade, session.Id);

            if (request.TargetFlag == ItemFamilyProtocol.MoveStorageWarehouse)
            {
                if (!WarehouseMoveExecutor.TryRearrange(
                        session, state.Slots, request.SourceSlot, request.TargetSlot, _itemTable,
                        session.Attributes?.ExtWarehouse ?? 0, ownBox,
                        s => PersonalShopDuplicateHits(session, s), _log.Info, _log.Warn))
                {
                    return false;
                }

                _ = SendToClientAsync(session, ItemFamilyProtocol.BuildMoveReply(
                    ItemFamilyProtocol.MoveStorageWarehouse, request.TargetSlot,
                    state.Slots[request.TargetSlot].EncodeAppearance15()));
                return true;
            }

            int fee = WarehouseProtocol.ComputeFee(session.Attributes?.Level ?? 0, unchecked((short)state.Password));
            if (!WarehouseMoveExecutor.TryWithdraw(
                    session, state.Slots, state.Money, request.SourceSlot, request.TargetSlot, _itemTable,
                    fee, ownBox, s => PersonalShopDuplicateHits(session, s), _log.Info, _log.Warn))
            {
                return false;
            }

            ChargeWarehouseFee(session, state, fee);
            _ = SendToClientAsync(session, ItemFamilyProtocol.BuildMoveReply(
                ItemFamilyProtocol.MoveStorageInventory, request.TargetSlot,
                session.Inventory![request.TargetSlot].EncodeAppearance15()));
            RecalculateEquipmentAfterMove(session, request.TargetSlot, request.TargetSlot);
            return true;
        }
    }

    /// <summary>
    /// 取件手续费扣款（<c>sub_140394B80</c> 尾段）：角色钱够则扣角色钱并发 22B 金钱帧
    /// （<c>sub_14041FAD0</c>），否则扣仓库钱；随后固定发 12B <c>C1 0C B7 01</c>
    /// （仓钱 + 角色钱）。两处都不足已在执行器门前拒绝。
    /// </summary>
    private void ChargeWarehouseFee(ClientSession session, WarehouseSessionState state, int fee)
    {
        if (session.Money >= fee)
        {
            session.Money -= fee;
            _ = SendToClientAsync(session, QuestProtocol.BuildMoneyUpdateFrame(unchecked((uint)session.Money)));
        }
        else
        {
            state.Money -= fee;
            SetWarehouseObjectProjection(session, state);
        }

        _ = SendToClientAsync(session, WarehouseProtocol.BuildMoneyUpdate(state.Money, unchecked((uint)session.Money)));
    }

    /// <summary>移动涉及装备位（0..11 / 236..238）时的重算回调（原版 <c>sub_140393B50</c> 的宿主半边）。</summary>
    private void RecalculateEquipmentAfterMove(ClientSession session, ushort sourceSlot, ushort targetSlot)
    {
        if ((!ItemMoveExecutor.IsEquipZoneSlot(targetSlot) && !ItemMoveExecutor.IsEquipZoneSlot(sourceSlot))
            || session.Attributes is not { } attrs
            || session.Inventory is not { } inventory)
        {
            return;
        }

        GameObject? entity = _objectTable?.GetUser(session.Id);
        CharacterRecalc.Recalculate(attrs, inventory, go: entity, itemTable: _itemTable);
        _ = SendToClientAsync(session, CharacterRecalc.BuildRecalcNotifyFrame(attrs));
        _log.Info($"[ItemMove] session {session.Id}: equip {sourceSlot}/{targetSlot} ⇒ CharacterRecalc + 52B C1 34 55 57");
    }

    /// <summary>Call from the periodic host loop to release an unanswered open after 15 seconds.</summary>
    internal void ExpireWarehouseRequests()
    {
        long now = Environment.TickCount64;
        foreach ((int id, WarehouseSessionState state) in _warehouseSessions)
        {
            if (!state.Opening || now - state.OpeningStartedAtTick < 15_000
                || _clientListener?.TryGetSession(id, out ClientSession? session) != true || session is null)
                continue;
            lock (session.ActionSync)
            lock (state.Sync)
            {
                if (!state.Opening || now - state.OpeningStartedAtTick < 15_000
                    || state.SessionToken != session.SessionToken) continue;
                state.Opening = false;
                state.OpeningStartedAtTick = 0;
                if ((session.InterfaceWord & 0xFFC0u) == 0x180u)
                    session.InterfaceWord &= 0xFFFF0000u;
                _log.Warn($"[Warehouse] session {id}: 0x05/00 timed out; pending request cleared");
                RemoveWarehouseState(id, state);
            }
        }
    }

    /// <summary>Call from the client-session closing hook to discard pending or loaded state.</summary>
    internal void ForgetWarehouseSession(ClientSession session)
    {
        if (!_warehouseSessions.TryGetValue(session.Id, out WarehouseSessionState? state)) return;
        lock (session.ActionSync)
        lock (state.Sync)
            if (state.SessionToken == session.SessionToken)
                RemoveWarehouseState(session.Id, state);
    }

    private void RemoveWarehouseState(int sessionId, WarehouseSessionState state) =>
        ((ICollection<KeyValuePair<int, WarehouseSessionState>>)_warehouseSessions)
            .Remove(new KeyValuePair<int, WarehouseSessionState>(sessionId, state));

    /// <summary>Socket-fixture setup only; the client frame still traverses the production listener.</summary>
    internal int GetWarehouseSocketTestSessionId()
    {
        IReadOnlyList<int>? ids = _clientListener?.SessionIds;
        return ids is { Count: > 0 } ? ids[0] : -1;
    }

    /// <summary>Socket-fixture setup only; the client frame still traverses the production listener.</summary>
    internal bool PrepareWarehouseSocketTestSession(int sessionId, out int warehouseNpcIndex)
    {
        warehouseNpcIndex = -1;
        if (_clientListener?.TryGetSession(sessionId, out ClientSession? session) != true || session is null || _objectTable is null)
            return false;

        session.State = SessionState.InGame;
        session.Type = SessionType.Player;
        session.AccountId = "WHSTEST";
        session.CharacterName = "WarehouseTester";
        session.JoinAccountIndex = 0x102030405060708;
        session.Attributes ??= new CharacterAttributes();
        session.Attributes.Level = 350;
        session.Attributes.ExtWarehouse = 0;
        session.InventoryLevel = 4;
        session.Inventory ??= CreateEmptyInventory();
        session.Grid.RebuildFromInventory(session.Inventory, _itemTable, message => _log.Warn(message));
        session.Attributes.MapNumber = 0;
        session.Attributes.PositionX = 10;
        session.Attributes.PositionY = 20;
        session.Money = 123456;
        session.InterfaceWord = 0;

        GameObject? npc = _objectTable.TryCreateNonPlayer(GameObject.ObjectTypeNpc);
        if (npc is null) return false;
        npc.TrySet("Class", 0xF0);
        npc.TrySet("Map", 0);
        npc.TrySet("X", 11);
        npc.TrySet("Y", 19);
        if (!_objectTable.ActivateNonPlayer(npc)) return false;
        warehouseNpcIndex = npc.Index;
        return true;
    }

    /// <summary>Socket-fixture setup only; places one decoded record into the fixture inventory.</summary>
    internal bool PrepareWarehouseSocketTestItem(int sessionId, int slot, ReadOnlySpan<byte> record)
    {
        if (_clientListener?.TryGetSession(sessionId, out ClientSession? session) != true || session is null
            || session.Inventory is null || slot < 0 || slot >= session.Inventory.Length)
        {
            return false;
        }

        ItemSlot target = session.Inventory[slot];
        target.ClearInPlace();
        if (!ItemRecordDecoder.DecodeInto(target, record)) return false;
        ItemDurability.ApplySlotDerivation(target, _itemTable);
        session.Grid.RebuildFromInventory(session.Inventory, _itemTable, message => _log.Warn(message));
        return true;
    }

    /// <summary>Socket-fixture inspection only.</summary>
    internal ItemSlot? GetWarehouseSocketTestInventorySlot(int sessionId, int slot)
    {
        if (_clientListener?.TryGetSession(sessionId, out ClientSession? session) != true || session is null
            || session.Inventory is null || slot < 0 || slot >= session.Inventory.Length)
        {
            return null;
        }

        return session.Inventory[slot];
    }

    private static ItemSlot[] CreateEmptyInventory()
    {
        var slots = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < slots.Length; i++) slots[i] = ItemSlot.CreateCleared();
        return slots;
    }

    /// <summary>Identity integration fixture only: create an NPC without modifying player identity/state.</summary>
    internal bool PrepareWarehouseNpcForIdentityTest(int sessionId, out int warehouseNpcIndex)
    {
        warehouseNpcIndex = -1;
        if (_clientListener?.TryGetSession(sessionId, out ClientSession? session) != true
            || session is not { State: SessionState.InGame, Attributes: not null }
            || _objectTable is null)
        {
            return false;
        }

        GameObject? npc = _objectTable.TryCreateNonPlayer(GameObject.ObjectTypeNpc);
        if (npc is null) return false;
        npc.TrySet("Class", 0xF0);
        npc.TrySet("Map", session.MapNumber);
        npc.TrySet("X", Math.Min(255, session.Attributes.PositionX + 1));
        npc.TrySet("Y", session.Attributes.PositionY);
        if (!_objectTable.ActivateNonPlayer(npc)) return false;
        warehouseNpcIndex = npc.Index;
        return true;
    }
}

