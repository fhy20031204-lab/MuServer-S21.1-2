namespace MuServer.GameServer;

/// <summary>
/// ★ 2026-10-25 JS 联动轮：GS→JoinServer 发送侧（此前除注册 0x00 与登录 0x01 外零发送点，
/// = 链路缺陷档 GG-01/02/03）。全部布局与时机按本轮一手取证（见 <see cref="JoinServerLinkProtocol"/> 类注）。
/// </summary>
internal sealed partial class GameServerHost
{
    // ★ 2026-11-06（联动台账 §13.8 D-42 配套 GS 收尾）：`SendJoinAccountConnected`（进世界
    //   补发 C1 12 40 的扩展时序，GG-01）整支撤除 —— 前置「本仓 JS 0x01 不建账号记录」已由
    //   JS 侧 D-42（2026-11-06）消除；原生 GS 唯一的 0x40 发送点在离线角色批量恢复路径
    //   （sub_1404355D0），本仓无该功能 ⇒ 恢复为「GS 无任何 0x40 发送」的原生形状。
    //   会话身份改由登录应答 [24..31]（HandleJoinLoginReply 的 obj+8 ← a1+24 同位消费）承担。

    /// <summary>
    /// 下线请求（<c>C1 38 02</c>，56B）—— 原 <c>sub_1404A8540</c>（对象拆除）路径发送；
    /// 让 JS 即时摘记录/释放 HWID 名额，不再等 TCP 断开与清扫兜底（GG-03）。
    /// 只对<b>已认证玩家会话</b>发 —— 未过登录的连接没有 JS 记录。
    /// ★ 2026-10-25 换服轮：身份栏 <c>[0x18..0x1F]</c> 改带会话
    /// <see cref="ClientSession.JoinAccountIndex"/>（原拆路径读对象 <c>+8</c>；未采纳时 0）。
    /// 换服窗口内（<see cref="ClientSession.MapMoveDeparting"/>）照发 —— JS 侧 30s move
    /// 窗口会拒绝（result=0）并保留记录给目标服 0x04，与原生时序一致。
    /// </summary>
    private void SendJoinDisconnect(ClientSession session)
    {
        if (string.IsNullOrEmpty(session.AccountId) || !TryGetJoinServerUpstream(out UpstreamConnection? upstream))
        {
            return;
        }

        ulong accountIndex = session.JoinAccountIndex >= 0 ? (ulong)session.JoinAccountIndex : 0;
        byte[] frame = JoinServerLinkProtocol.BuildDisconnectRequest((ushort)session.Id, session.AccountId, accountIndex);
        if (upstream.TrySendToUpstream(frame))
        {
            _log.Info($"[JoinServer] disconnect request: session={session.Id} account={session.AccountId} accountIndex={accountIndex} (C1 38 02)");
        }
    }

    /// <summary>
    /// ★ 2026-10-25 换服轮（GG-04 落地）：源服侧换服发起 —— 向 JS 发 <c>C1 40 03</c>（64B，
    /// 原 <c>sub_1403A3870</c>）。应答由 <c>OnJoinServerFrame</c> case 3（源服支）消费：
    /// 成功 ⇒ 查 <see cref="GameServerConfig.MoveTargetServers"/> 取 IP/端口，连同 16B tick
    /// block 以 <c>C3 28 90 01</c> 回告客户端；客户端随后断开、连目标服、发内码 <c>0xB1/01</c>。
    /// <para>MapMoveEngine 在走门资格/落点校验后，通过 MapServerRoutes 调本方法。
    /// 地图归属和公开 IPv4 端点由部署配置提供；原版服表装载器及 0xAF 事件仍未恢复。</para>
    /// </summary>
    internal bool BeginMapServerMove(ClientSession session, ushort targetServerCode, ushort? targetMap = null,
        byte? targetX = null, byte? targetY = null)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame() || targetServerCode == _config.ServerCode
                || string.IsNullOrEmpty(session.AccountId) || string.IsNullOrEmpty(session.CharacterName)
                || !TryGetJoinServerUpstream(out UpstreamConnection? upstream)) return false;
            if (!SaveCharacter(session, "map-server-move")) return false;
            ushort map = targetMap ?? checked((ushort)Math.Max(0, session.MapNumber));
            ulong identity = session.JoinAccountIndex >= 0 ? (ulong)session.JoinAccountIndex : 0;
            byte[] frame = JoinServerLinkProtocol.BuildMoveRequest((ushort)session.Id, session.AccountId,
                identity, session.CharacterName, (ushort)_config.ServerCode, targetServerCode, map,
                targetX ?? (byte)Math.Clamp(session.Attributes!.PositionX, 0, 255),
                targetY ?? (byte)Math.Clamp(session.Attributes!.PositionY, 0, 255));
            session.MapMoveTargetServer = targetServerCode;
            session.MapMoveDeadline = Environment.TickCount64 + 30_000;
            if (!upstream.TrySendToUpstream(frame))
            {
                // A false send can follow a partial write. Retain the freeze until
                // timeout/close instead of permitting uncertain duplicate requests.
                return false;
            }
            _log.Info($"[JoinServer] map move session={session.Id} server={_config.ServerCode}→{targetServerCode} map={map}");
            return true;
        }
    }

    /// <summary>
    /// 人数上报（<c>C1 0A 20</c>，10B）—— 原 <c>sub_14035F820:442</c>：<b>脏检查</b>后发送
    /// （Cur/Max/percent 任一变化才发；断连期间视为脏 ⇒ 重连后第一拍必发）。
    /// percent = 100*Cur/Max。Max = 配置 <c>ServerMaxUserNumber</c>（原全局 n0x12B 同位）。
    /// 原版的检查节拍未取证（挂 1s GroundTick，登记 EVIDENCE GAP）。
    /// </summary>
    internal void TickJoinUserCount()
    {
        if (!TryGetJoinServerUpstream(out UpstreamConnection? upstream))
        {
            // 原版断连时清脏检查缓存（dword_1448292xx = 0）⇒ 重连后必发 —— 同义复刻
            _joinUserCountLastCur = -1;
            _joinUserCountLastMax = -1;
            _joinUserCountLastPercent = -1;
            return;
        }

        if (_clientListener is null)
        {
            return;
        }

        int current = 0;
        foreach (int id in _clientListener.SessionIds)
        {
            if (_clientListener.TryGetSession(id, out ClientSession? session)
                && session is { IsClosing: false, State: SessionState.InGame })
            {
                current++;
            }
        }

        int maximum = Math.Max(1, _config.ServerMaxUserNumber);
        int percent = current > 0 ? 100 * current / maximum : 0;
        if (current == _joinUserCountLastCur && maximum == _joinUserCountLastMax
            && percent == _joinUserCountLastPercent)
        {
            return;
        }

        byte[] frame = JoinServerLinkProtocol.BuildUserCountUpdate(
            (ushort)Math.Min(current, ushort.MaxValue), (ushort)Math.Min(maximum, ushort.MaxValue), (byte)percent);
        if (upstream.TrySendToUpstream(frame))
        {
            _joinUserCountLastCur = current;
            _joinUserCountLastMax = maximum;
            _joinUserCountLastPercent = percent;
            _log.Info($"[JoinServer] user count report: cur={current}/max={maximum} percent={percent} (C1 0A 20)");
        }
    }

    private bool TryGetJoinServerUpstream([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out UpstreamConnection? upstream)
    {
        if (_upstreams.TryGetValue("JoinServer", out upstream) && upstream is { Connected: true })
        {
            return true;
        }

        upstream = null;
        return false;
    }

    /// <summary>Bench accessor: live session by client index (link self-test only).</summary>
    internal ClientSession? ResolveSessionForLinkTest(int id) =>
        _clientListener is not null && _clientListener.TryGetSession(id, out ClientSession? session) ? session : null;

    /// <summary>Bench accessor: current session ids (link self-test only; move test locates sessions by account).</summary>
    internal System.Collections.Generic.IReadOnlyList<int> SessionIdsForLinkTest() =>
        _clientListener?.SessionIds is { } ids ? ids : System.Array.Empty<int>();
}
