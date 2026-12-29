using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace MuServer.GameServer;

/// <summary>
/// GS ↔ EXDataServer 链路（G4 补全轮）。
///
/// <para><b>本轮补的是什么</b>：2026-10-23 的缺陷档只登记了三处（G1 端序 / G2 内层端序 / G3 回帧订阅），
/// 那三条早已修完；剩下 **G4 = 发送面 4/27** —— EXDS 43 个叶子里 25 个子码从来没有输入端。
/// 本文件把五个客户端入口（<c>0xEF</c> 组队匹配 10 支、<c>0x7C</c> 个人商店 1 码、
/// <c>0xBF/0x83</c> helper 直注册、<c>0xBF/0x84</c> helper 状态同步、<c>0xBF/0x54|0x56</c> 跨服交接）
/// 接上 EXDS 上行，并把 EXDS 的回帧按 <see cref="ExDataServerOuterProtocol.Reply"/> 的
/// <c>ClientFrames</c> 转给客户端。</para>
///
/// <para><b>0xBF 那三支的子码是「原版客户端码」不是「EXDS 子码」</b>（2026-10-26 第二轮订正）：
/// 第一版把 helper 注册挂在客户端 <c>0xBF/00</c> 上，而原版分发器 <c>case 191</c> 的 <c>0x00</c> 支是
/// **空实现**（`gs_frame_sweep.tsv` 记 <c>EMPTY</c>，客户端从不发它）⇒ 那条上行是死链。
/// 真身是 <c>0xBF/0x83</c>（`sub_140259460`，32B <c>C1 20 BF 00</c>）、
/// <c>0xBF/0x84</c>（`sub_1402596B0`，先存节点再经 <c>sub_140259B20</c> 发 68B <c>C1 44 BF 01</c>）、
/// <c>0xBF/0x54|0x56</c>（`sub_140225690` / <c>sub_140225D00</c>，发 20B <c>C1 14 17 01</c>）。</para>
///
/// <para><b>0xA4/17 的真身也是「回别人的推送」</b>：`sub_140267890`（唯一调用者 = 组队匹配路由
/// <c>sub_14020A020</c> 的 <c>case 0x16</c>）用 <b>44B</b> <c>C1 2C A4 17</c> 回填，
/// 触发点 = EXDS 推给被邀好友那一端的 48B <c>C1 30 A4 16</c>。第一版把 0xA4/17 写成 40B 且没有调用者，
/// 已按伪码订正长度并接到入站 0xA4/16 上（见 <see cref="HandleExInviteFriendPush"/>）。</para>
///
/// <para><b>原版没有独立发送器的三支</b>（0xA4/11 快照重播、0xA4/12 成员同步、0xA4/15 招募信息）。
/// 全长度枚举扫 19496 个函数，`C1 ?? A4 07/11/12/15` 只在 0xA4/07 找到 `sub_140266130`（24B），
/// 由原版 0xEF/06 解散支回填；后三支原版零发送点。本版按语义挂到 **GS 本地 roster 变化** 与
/// **按名搜索** 两个真实事件上，并在 <see cref="SendExPartyRosterRefresh"/> 的注释里逐条注明
/// 「触发器是 GS 本地，不是原版 CG 入口」。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    /// <summary>EXDS 推送的个人商店全量快照（按店名索引；0x7C/0x20 进来，0x7C/0x10 摘除）。</summary>
    private readonly PersonalShopShelfCache _exShopSnapshots = new();

    /// <summary>按 (会话, 头, 子码) 保留的最近一份裸回帧 —— 未建客户端支的子码也不丢数据。</summary>
    private readonly ConcurrentDictionary<(int Session, byte Head, byte Sub), (long Token, byte[] Raw)> _exOuterReplies = new();

    /// <summary>按会话的组队匹配状态（= 原版 <c>dword_146DA3340[35*idx]</c> 那一行的会话侧投影）。</summary>
    private readonly ConcurrentDictionary<int, ExPartyMatching> _exPartyMatching = new();

    /// <summary>本地队伍号 → 最近一次上报给 EXDS 的队长名（换队长判定用）。</summary>
    private readonly ConcurrentDictionary<int, string> _exPartyReportedLeader = new();

    /// <summary>
    /// 按会话的 MuHelperPlus 节点投影（原版 <c>sess+5208</c> 指向的那个 80B 结构）。
    /// <para>字段照原版偏移：<c>+1</c> 已注册旗、<c>+2</c> 开关、<c>+32</c> 等级、<c>+36..79</c> 四名助手（4×11B）、
    /// <c>+112</c> 上次状态帧的 TickCount（1s 限流门）。</para>
    /// </summary>
    private readonly ConcurrentDictionary<int, ExMuHelperState> _exMuHelper = new();

    /// <summary>队伍号的交接限流闸（原版 <c>*(DWORD*)(party+4)</c>，1s 一次）。</summary>
    /// <remarks>闸的读与写由 <see cref="_exHandoverGateSync"/> 串行化，见 <c>TryPassHandoverGate</c>。</remarks>
    private readonly ConcurrentDictionary<int, long> _exHandoverGate = new();
    private readonly object _exHandoverGateSync = new();

    private long _exOuterAccepted;
    private long _exOuterIdentityRejected;
    private long _exPartyUplinks;
    private long _exHelperUplinks;
    private long _exHandoverUplinks;

    internal long ExOuterRepliesAccepted => Interlocked.Read(ref _exOuterAccepted);

    /// <summary>0xA4 回帧在身份交叉校验处被拒的条数（XSV-44；正常应恒为 0）。</summary>
    internal long ExOuterIdentityRejected => Interlocked.Read(ref _exOuterIdentityRejected);

    /// <summary>本轮新增：成功发往 EXDS 的 0xA4/0x7C/0x17/0xBF 上行帧计数（G4 的度量面）。</summary>
    internal long ExPartyUplinks => Interlocked.Read(ref _exPartyUplinks);

    /// <summary>0xBF/00 与 0xBF/01 两条 helper 上行的计数（G4 逐子码判据用）。</summary>
    internal long ExHelperUplinks => Interlocked.Read(ref _exHelperUplinks);

    /// <summary>0x17/01 跨服交接上行的计数（G4 逐子码判据用）。</summary>
    internal long ExHandoverUplinks => Interlocked.Read(ref _exHandoverUplinks);

    /// <summary>会话侧 MuHelperPlus 投影（原版 <c>sess+5208</c> 节点的等价物）。</summary>
    internal sealed class ExMuHelperState
    {
        /// <summary>原版 <c>node+1</c>：0xBF/83 的门是「尚未注册」（<c>!= 1</c>）。</summary>
        public bool Registered;

        /// <summary>原版 <c>node+2</c>：helper 开关（0xBF/84 的 <c>[4..7]==1</c>）。</summary>
        public byte Switch;

        /// <summary>原版 <c>node+32</c>：等级（客户端 <c>[8]</c> 单字节）。</summary>
        public uint Level;

        /// <summary>原版 <c>node+36..79</c>：四名助手，11B 步进。</summary>
        public byte[] Block = new byte[44];

        /// <summary>原版 <c>node+112</c>：上次状态帧时间戳（&lt;1000ms ⇒ flood 丢弃）。</summary>
        public long LastStatusTick;

        public bool Synchronized;
    }

    /// <summary>单个会话在 EXDS 组队匹配里的投影。</summary>
    internal sealed class ExPartyMatching
    {
        /// <summary>最近一次登记的队长名（原版 <c>dword_146DA3344[35*idx]</c> 指向的会话的 <c>+142</c>）。</summary>
        public string LeaderName = string.Empty;

        /// <summary>等待队列表里已有本会话的行（原版 <c>dword_146DA3340[35*idx] &gt;= 1</c>）。</summary>
        public bool Registered;

        /// <summary>已在匹配队列里（原版 <c>sess+1164</c> 低 2 位 + 0xFFC0 掩码 0x80 的判据）。</summary>
        public bool InQueue;

        /// <summary>最近一份 216B <c>C2 00 D8 A4 11</c> 快照原帧。</summary>
        public byte[] Snapshot = [];

        /// <summary>队伍序列号（快照 <c>[24..27]</c>；未收到快照时 = -1）。</summary>
        public int PartySerial = -1;

        /// <summary>最近一次快照里的成员（名/会话号/等级/职业/槽）。</summary>
        public List<ExPartyMember> Members = [];
    }

    internal readonly record struct ExPartyMember(string Name, int Number, int Level, byte Class, int Slot);

    // ==================================================================
    // 0xEF —— 客户端组队匹配入口（原版 case 239，十支 handler）
    // ==================================================================

    /// <summary>
    /// CG <c>0xEF</c> 十支（`sub_140264CA0` / `140265010` / `140265170` / `1402653A0` / `140265430` /
    /// `1402654C0` / `140265560` / `140265600` / `140265C50` / `140265E50`）。
    /// <para>共同门（原版每支开头）：会话状态字 <c>+24 == 3</c>（游戏中）、类型 <c>+128 ∈ {1,6}</c>、
    /// 管理员等级 <c>+30 &lt;= 0</c>、<c>+3432 == 0</c>。本版：<see cref="CanMatchParty"/> 覆盖前三项，
    /// <c>+3432</c> 无建模（恒 0，等价于原版未置位）。</para>
    /// </summary>
    private bool TryHandleExPartyMatchingClient(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[2] != ExDataServerOuterProtocol.ClientPartyHead) { return false; }
        if (!CanMatchParty(session)) { return true; }

        byte sub = frame[3];
        ExPartyMatching state = GetExPartyMatching(session);
        switch (sub)
        {
            case ExDataServerOuterProtocol.PartyCreate: HandleExPartyCreate(session, state, frame); break;
            case ExDataServerOuterProtocol.PartyList: HandleExPartyList(session, state, frame); break;
            case ExDataServerOuterProtocol.PartyJoin: HandleExPartyJoin(session, state, frame); break;
            case ExDataServerOuterProtocol.PartyDetail:
                SendExParty(session, ExDataServerOuterProtocol.BuildPartyDetail((ushort)session.Id, NameOf(session)));
                break;
            case ExDataServerOuterProtocol.PartyMemberList:
                SendExParty(session, ExDataServerOuterProtocol.BuildPartyMemberList((ushort)session.Id, NameOf(session)));
                break;
            case ExDataServerOuterProtocol.PartyApprove: HandleExPartyApprove(session, state, frame); break;
            case ExDataServerOuterProtocol.PartyCancel: HandleExPartyCancel(session, state, frame); break;
            case 0x07: HandleExPartyKickMember(session, state, frame); break;
            case 0x25: HandleExPartyInviteFriend(session, state, frame); break;
            case 0x26: HandleExPartyCharacterForward(session, frame); break;
            default:
                // 原版 case 239 的第二级 switch 只有这十支；其余字节落 default（无帧、无日志）。
                _log.Warn($"[PMATCHING][CG][0xEF][0x{sub:X2}] 未建模子码 session {session.Id} size {frame.Length}");
                break;
        }

        return true;
    }

    /// <summary>原版四道共同门里的三道（状态字 / 类型 / 管理员等级）。</summary>
    private static bool CanMatchParty(ClientSession session) =>
        session.CanActInGame() && !session.IsClosing
        && session.Type is SessionType.Player or SessionType.Bot
        && !string.IsNullOrEmpty(session.CharacterName);

    private static string NameOf(ClientSession session) => session.CharacterName ?? string.Empty;

    private static int LevelOf(ClientSession session) =>
        session.Attributes?.Level ?? 0;

    private static byte ClassOf(ClientSession session) =>
        session.Attributes is { } attributes ? (byte)Math.Clamp((int)attributes.Class, 0, 255) : (byte)0;

    private ExPartyMatching GetExPartyMatching(ClientSession session)
    {
        ExPartyMatching state = _exPartyMatching.GetOrAdd(session.Id, _ => new ExPartyMatching());
        lock (state)
        {
            if (string.IsNullOrEmpty(state.LeaderName)) { state.LeaderName = NameOf(session); }
        }

        return state;
    }

    /// <summary>
    /// 0xEF/00 建房：`sub_140264CA0`。
    /// <list type="bullet">
    /// <item>已在队列（<c>+1164</c> 判据）⇒ 客户端 <c>C1 08 EF 00</c> 带 <b>-2</b>，不发上行。</item>
    /// <item>否则发 80B <c>C1 50 A4 00</c>（EXDS `[PMATCHING][CreateParty]`）。</item>
    /// <item>原版还有一支 <b>-3</b>（队列行被别的会话占）—— 本版按「行存在且不是本会话」复刻。</item>
    /// </list>
    /// </summary>
    private void HandleExPartyCreate(ClientSession session, ExPartyMatching state, ReadOnlySpan<byte> frame)
    {
        lock (state)
        {
            if (state.InQueue)
            {
                _ = SendToClientAsync(session, ExDataServerOuterProtocol.BuildPartyAck(ExDataServerOuterProtocol.PartyCreate, -2));
                _log.Info($"[PMATCHING][GC][0xEF][0x00] ({NameOf(session)}) resultCode:-2 (already queued)");
                return;
            }

            if (state.Registered && !string.Equals(state.LeaderName, NameOf(session), StringComparison.Ordinal))
            {
                _ = SendToClientAsync(session, ExDataServerOuterProtocol.BuildPartyAck(ExDataServerOuterProtocol.PartyCreate, -3));
                _log.Info($"[PMATCHING][GC][0xEF][0x00] ({NameOf(session)}) resultCode:-3 (slot held by {state.LeaderName})");
                return;
            }

            byte[] packet = ExDataServerOuterProtocol.BuildPartyCreate(
                (ushort)session.Id, NameOf(session), LevelOf(session), ClassOf(session),
                state.Registered ? (byte)1 : (byte)0, frame);
            if (SendExParty(session, packet))
            {
                state.LeaderName = NameOf(session);
                state.Registered = true;
            }
        }
    }

    /// <summary>
    /// 0xEF/01 等待列表分页：`sub_140265010`。客户端的过滤类型 <c>[19]</c> 先归一化（0→2/1→0/2→1），
    /// 越界（&gt;3）整支静默 —— 与原版一致。应答是 EXDS 的 768B <c>C2 03 00 A4 01</c>，
    /// GS 侧翻成 <c>C2 21+123n EF 01</c>。
    /// <para>◇ 本版附加支（非原版）：过滤类型 = 1（「按名搜索」，归一化自客户端 2）且客户端带了搜索名时，
    /// 顺带发一条 <c>0xA4/15</c> 招募信息查询 —— 否则 `0xA4/15` 这支在线上永远没有输入端（G4 清单里的一条）。</para>
    /// </summary>
    private void HandleExPartyList(ClientSession session, ExPartyMatching state, ReadOnlySpan<byte> frame)
    {
        if (frame.Length <= 19 || !ExDataServerOuterProtocol.TryNormalizeListFilter(frame[19], out byte filter))
        {
            return;
        }

        byte variant = (byte)(state.Registered ? 1 : 0);
        int level = LevelOf(session);
        SendExParty(session, ExDataServerOuterProtocol.BuildPartyList(
            (ushort)session.Id, filter, level, ClassOf(session), variant, frame));

        if (filter == 1)
        {
            string search = frame.Length > 22 ? GameProtocol.ReadFixedString(frame.Slice(22, Math.Min(12, frame.Length - 22))) : string.Empty;
            if (search.Length >= 3)
            {
                SendExParty(session, ExDataServerOuterProtocol.BuildPartyRecruit(search, (uint)level));
            }
        }
    }

    /// <summary>
    /// 0xEF/02 申请入队：`sub_140265170`。
    /// <list type="bullet">
    /// <item>已在队列 ⇒ <c>C1 40 EF 02</c> 带 <b>-4</b>（64B，不是 8B 那条）。</item>
    /// <item>已有队/已登记 ⇒ <c>C1 40 EF 02</c> 带 <b>-6</b> + 原版日志串。</item>
    /// <item>否则发 56B <c>C1 38 A4 02</c>。</item>
    /// </list>
    /// </summary>
    private void HandleExPartyJoin(ClientSession session, ExPartyMatching state, ReadOnlySpan<byte> frame)
    {
        lock (state)
        {
            if (state.InQueue)
            {
                _ = SendToClientAsync(session, ExDataServerOuterProtocol.BuildPartyJoinAck(-4));
                return;
            }

            if (state.Registered || session.PartyNumber >= 0)
            {
                _ = SendToClientAsync(session, ExDataServerOuterProtocol.BuildPartyJoinAck(-6));
                _log.Info($"[PMATCHING][GC][0xEF][0x02] ({NameOf(session)}) resultCode:-6");
                return;
            }

            // 原版 [36..39] = sess+72（本仓无对应写者 ⇒ 0）、[52..55] = 全局配置 dword（未取证 ⇒ 0）。
            SendExParty(session, ExDataServerOuterProtocol.BuildPartyJoin(
                (ushort)session.Id, NameOf(session), LevelOf(session), ClassOf(session), 0, 0, frame));
        }
    }

    /// <summary>0xEF/05 审批：`sub_1402654C0` → `sub_140265F80`（52B）。客户端 <c>[15]</c> 即同意/拒绝。</summary>
    private void HandleExPartyApprove(ClientSession session, ExPartyMatching state, ReadOnlySpan<byte> frame)
    {
        byte accept = frame.Length > 15 ? frame[15] : (byte)0;
        SendExParty(session, ExDataServerOuterProtocol.BuildPartyApprove(
            (ushort)session.Id, NameOf(session), LevelOf(session), ClassOf(session), accept, frame));
    }

    /// <summary>0xEF/06 取消/解散：`sub_140265560`（20B）。<c>[4]=1</c> 退出等待队列，<c>0</c> 解散队伍。</summary>
    private void HandleExPartyCancel(ClientSession session, ExPartyMatching state, ReadOnlySpan<byte> frame)
    {
        SendExParty(session, ExDataServerOuterProtocol.BuildPartyCancel((ushort)session.Id, NameOf(session), frame));
        lock (state)
        {
            if (frame.Length > 4 && frame[4] == 0)
            {
                state.Registered = false;
                state.InQueue = false;
                state.LeaderName = NameOf(session);
                state.PartySerial = -1;
            }
            else
            {
                state.InQueue = false;
            }
        }
    }

    /// <summary>
    /// 0xEF/07 成员离队/踢出：`sub_140265600`。
    /// <para>原版门链：会话在队内且队列行首 ≥1、行主是本会话、<c>sess+72</c> 对上、目标在线、
    /// 且**双方都不在禁止匹配的地图上**。任一门不过 ⇒ 只回 <c>C1 06 EF 07 00 00</c>。</para>
    /// </summary>
    private void HandleExPartyKickMember(ClientSession session, ExPartyMatching state, ReadOnlySpan<byte> frame)
    {
        bool leader;
        lock (state) { leader = state.Registered && string.Equals(state.LeaderName, NameOf(session), StringComparison.Ordinal); }

        string targetName = frame.Length > 4
            ? GameProtocol.ReadFixedString(frame.Slice(4, Math.Min(10, frame.Length - 4)))
            : string.Empty;

        if (!leader || targetName.Length < 3 || !IsPartyMatchingMapAllowed(session.MapNumber)
            || !TryFindSessionByName(targetName, out ClientSession? target) || target is null
            || !IsPartyMatchingMapAllowed(target.MapNumber))
        {
            _ = SendToClientAsync(session, ExDataServerOuterProtocol.BuildPartyOfflineAck());
            return;
        }

        SendExParty(session, ExDataServerOuterProtocol.BuildPartyMemberOffline(
            (ushort)session.Id, NameOf(session), frame));
    }

    /// <summary>0xEF/25 邀请好友：`sub_140265C50`（52B）。原版门：在队、行主是自己、目标名非空。</summary>
    private void HandleExPartyInviteFriend(ClientSession session, ExPartyMatching state, ReadOnlySpan<byte> frame)
    {
        bool leader;
        lock (state) { leader = state.Registered && string.Equals(state.LeaderName, NameOf(session), StringComparison.Ordinal); }
        if (!leader)
        {
            return;
        }

        string friendName = frame.Length > 4
            ? GameProtocol.ReadFixedString(frame.Slice(4, Math.Min(10, frame.Length - 4)))
            : string.Empty;
        if (friendName.Length < 3 || string.Equals(friendName, NameOf(session), StringComparison.Ordinal))
        {
            return;
        }

        SendExParty(session, ExDataServerOuterProtocol.BuildPartyInviteFriend(
            NameOf(session), friendName, (uint)Math.Max(0, session.PartyNumber)));
    }

    /// <summary>0xEF/26 角色信息转发：`sub_140265E50`（44B）。原版门：客户端 <c>[8..]</c> 名字长度 ≥3。</summary>
    private void HandleExPartyCharacterForward(ClientSession session, ReadOnlySpan<byte> frame)
    {
        string targetName = frame.Length > 8
            ? GameProtocol.ReadFixedString(frame.Slice(8, Math.Min(10, frame.Length - 8)))
            : string.Empty;
        if (targetName.Length < 3)
        {
            return;
        }

        SendExParty(session, ExDataServerOuterProtocol.BuildPartyCharacterForward(
            (ushort)session.Id, NameOf(session), LevelOf(session), ClassOf(session), frame));
    }

    /// <summary>
    /// 原版 `sub_140265600` 的地图禁匹配区间（五段，逐段照抄伪码）：
    /// <c>[82,90]</c>、<c>[7000,10999]</c>、<c>[45,50]</c>、<c>{98,99}</c>、<c>[103,106]</c>。
    /// </summary>
    internal static bool IsPartyMatchingMapAllowed(int map)
    {
        if (map is < 0 or > ushort.MaxValue) { return true; }
        int value = map & 0xFFFF;
        if (value >= 82 && value <= 90) { return false; }
        if (value >= 7000 && value <= 10999) { return false; }
        if (value >= 45 && value <= 50) { return false; }
        if (value is 98 or 99) { return false; }
        if (value >= 103 && value <= 106) { return false; }
        return true;
    }

    // ==================================================================
    // 0x7C —— 客户端个人商店入口（原版单码、二级判别在帧[4]）
    // ==================================================================

    /// <summary>
    /// CG <c>0x7C</c>：原版在这个码上只有 11 支客户端 frame[4] 判别（台账 `0x7C` 展开 11 子码），
    /// [4]=0 店铺列表、[4]=2 货架浏览消费服务端缓存。其余写操作仍待恢复容器与事务。
    /// CG 与 EXDS 是不同子码空间，不能换头直通。
    /// </summary>
    private bool TryHandleExShopClient(ClientSession session, ReadOnlySpan<byte> frame) =>
        TryHandlePersonalShopClient(session, frame);

    // ==================================================================
    // 0xBF/0x83 + 0xBF/0x84 —— mu-helper（原版 case 191 的二级 switch）
    // ==================================================================

    /// <summary>
    /// CG <c>0xBF</c> 的两支 helper 入口。
    /// <para>⚠ 只认 <b>0x83</b>（直注册）与 <b>0x84</b>（状态同步）：原版的 <c>0x00</c> 支是空实现
    /// （`gs_frame_sweep.tsv` 的 <c>0xBF/00 = EMPTY</c>），而 <c>0x20</c>（effect 开关）、
    /// <c>0x85/0x86</c>（传送）由既有 handler 接管 ⇒ 其余子码返回 false 继续往下走。</para>
    /// </summary>
    private bool TryHandleExHelperClient(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[2] != ExDataServerOuterProtocol.ClientHelperHead) { return false; }
        switch (frame[3])
        {
            case ExDataServerOuterProtocol.ClientHelperRegister:
                HandleExMuHelperRegister(session, frame);
                return true;
            case ExDataServerOuterProtocol.ClientHelperStatus:
                HandleExMuHelperStatus(session, frame);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// CG <c>0xBF/0x83</c> → <c>C1 20 BF 00</c>（32B，`sub_140259460`）。
    /// <para>原版门链：会话合法 ∧ <c>node+1 != 1</c>（尚未注册）∧ <c>strlen(client+4) &gt;= 4</c>；
    /// 任一不过 ⇒ 回 5B <c>C1 05 BF 83 00</c>（常量 <c>0x83BF05C1</c>），不发上行。</para>
    /// <para>上行 <c>[19..29]</c> 取的是<b>客户端给的名字</b>（`v13` 整块 11B），不是会话名 ——
    /// EXDS 的 `ParseMuHelperRegister` 只读 <c>@19</c>，所以必须照搬客户端那份。</para>
    /// </summary>
    private void HandleExMuHelperRegister(ClientSession session, ReadOnlySpan<byte> frame)
    {
        ExMuHelperState state = GetExMuHelper(session);
        string registerName = frame.Length > 4
            ? GameProtocol.ReadFixedString(frame.Slice(4, Math.Min(11, frame.Length - 4)))
            : string.Empty;

        if (state.Registered || registerName.Length < 4 || !CanMatchParty(session))
        {
            _ = SendToClientAsync(session, ExDataServerOuterProtocol.BuildMuHelperReject());
            return;
        }

        if (SendExHelper(ExDataServerOuterProtocol.BuildMuHelperRegister(
            (uint)session.Id, NameOf(session), registerName)))
        {
            // 原版置位在 EXDS 应答之后（0xBF/00 的 [8]==1）；本版同一口径，见 HandleExOuterReply。
            _log.Info($"[MuHelperPlus] {NameOf(session)} 请求直注册 name={registerName}");
        }
    }

    /// <summary>
    /// CG <c>0xBF/0x84</c>（<c>CGMuHelperPlusStatusInfoRecv</c>）→ <c>C1 44 BF 01</c>（68B，`sub_1402596B0`
    /// → `sub_140259B20`）。
    /// <para>门链：会话/节点存在；<c>GetTickCount()-node+112 &lt; 1000</c> ⇒ 记
    /// <c>[CGMuHelperPlusStatusInfoRecv] Error flood packet..</c> 并<b>丢弃本帧</b>（原版同形，不回帧）。</para>
    /// <para>开关为开 ⇒ 写 <c>node+2/+32/+36..79</c>；为关 ⇒ 清零后<b>照发</b>一条开关=0 的同步帧
    /// （原版两支都调 <c>sub_140259B20</c>，不是只在开的时候发）。</para>
    /// </summary>
    private void HandleExMuHelperStatus(ClientSession session, ReadOnlySpan<byte> frame)
    {
        ExMuHelperState state = GetExMuHelper(session);
        if (!state.Registered || !CanMatchParty(session))
        {
            // 节点不存在 ⇒ 原版走同一个 5B 常量（回的是 0x83，不是 0x84），见 BuildMuHelperReject 注释。
            _ = SendToClientAsync(session, ExDataServerOuterProtocol.BuildMuHelperReject());
            return;
        }

        long now = Environment.TickCount64;
        lock (state)
        {
            if (state.LastStatusTick != 0 && now - state.LastStatusTick < 1000)
            {
                _log.Warn($"[CGMuHelperPlusStatusInfoRecv] Error flood packet.. " +
                          $"[Account:{session.AccountId}][Name:{NameOf(session)}]");
                return;
            }

            state.LastStatusTick = now;
            if (!ExDataServerOuterProtocol.TryParseMuHelperStatus(frame, out byte toggle, out byte level, out byte[] block))
            {
                return;
            }

            state.Switch = toggle;
            if (toggle != 0)
            {
                state.Level = level;
                block.CopyTo(state.Block, 0);
            }
            else
            {
                state.Level = 0;
                Array.Clear(state.Block);
            }

            SendExHelper(ExDataServerOuterProtocol.BuildMuHelperSync(
                (uint)session.Id, NameOf(session), state.Switch, state.Level, state.Block));
        }
    }

    private ExMuHelperState GetExMuHelper(ClientSession session) =>
        _exMuHelper.GetOrAdd(session.Id, _ => new ExMuHelperState());

    private bool SendExHelper(byte[] frame)
    {
        if (!SendExOuter(frame))
        {
            _log.Warn($"[MuHelperPlus] EXDataServer 上行未发出 head=0x{frame[2]:X2} sub=0x{frame[3]:X2} size={frame.Length}");
            return false;
        }

        Interlocked.Increment(ref _exHelperUplinks);
        Interlocked.Increment(ref _exPartyUplinks);
        return true;
    }

    // ==================================================================
    // 0xBF/0x54 + 0xBF/0x56 —— 队伍槽位交接（→ 0x17/01）
    // ==================================================================

    /// <summary>
    /// CG <c>0xBF/0x54</c>（逐槽刷新）与 <c>0xBF/0x56</c>（指定槽）→ <c>C1 14 17 01</c>（20B）。
    /// <para>两支都发同一种帧（`sub_140225690` / `sub_140225D00` 的栈序完全一致，头常量都是 <c>0x011714C1</c>）：
    /// <c>[4..5]</c>=会话 u16、<c>[6..16]</c>=<b>自己的名</b> 11B、<c>[17]</c>=fromSlot、<c>[18]</c>=toSlot。</para>
    /// <list type="bullet">
    /// <item><b>0x56</b>：<c>toSlot = client[4]</c>、<c>fromSlot = 自己的槽</c>（原版 <c>party+2</c>）——「把我挪到第 N 槽」。</item>
    /// <item><b>0x54</b>：从槽 1 起逐个成员槽发一条，<c>fromSlot = 该成员槽</c>、<c>toSlot = 0</c>（原版 <c>v51 = 0</c>）——「压紧到 0 号槽」。</item>
    /// </list>
    /// <para>◇ 未建模：原版的两道「是否需要跨服」判据 <c>slotUser != sess+5268+1</c> 与
    /// <c>sub_140225290</c>；<c>sess+5268</c> 的语义未取证 ⇒ 本版按「恒走跨服支」处理（= 原版 else 支），
    /// 由此上行的每一帧都是真跨服询问，EXDS 按 <c>ServerCode</c> 自行判同服/转发。
    /// 限流：原版每队 1s（<c>party+4</c>），本版用 <see cref="_exHandoverGate"/>。</para>
    /// </summary>
    private bool TryHandleExHandoverClient(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 5 || frame[2] != ExDataServerOuterProtocol.ClientHelperHead) { return false; }
        switch (frame[3])
        {
            case ExDataServerOuterProtocol.ClientHandoverRefresh:
                HandleExHandoverRefresh(session, frame);
                return true;
            case ExDataServerOuterProtocol.ClientHandoverMove:
                HandleExHandoverMove(session, frame);
                return true;
            default:
                return false;
        }
    }

    /// <summary>0xBF/0x56：把我从当前槽挪到 <c>client[4]</c> 指定的槽。</summary>
    private void HandleExHandoverMove(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!CanMatchParty(session) || !TryResolvePartySlot(session, out int partyNumber, out int[] members, out int mySlot))
        {
            return;
        }

        byte toSlot = frame[4];
        if (toSlot >= GameObjectPartyTable.MaxMemberSlot + 1 || !IsPartyMatchingMapAllowed(session.MapNumber))
        {
            return;
        }

        if (!TryPassHandoverGate(partyNumber)) { return; }
        SendExPartyHandover(session, (byte)mySlot, toSlot, members.Length);
    }

    /// <summary>0xBF/0x54：把槽 1..4 上的成员逐个「压紧到 0 号槽」（原版 <c>toSlot = 0</c>）。</summary>
    private void HandleExHandoverRefresh(ClientSession session, ReadOnlySpan<byte> frame)
    {
        if (!CanMatchParty(session) || !TryResolvePartySlot(session, out int partyNumber, out int[] members, out int mySlot))
        {
            return;
        }

        if (!IsPartyMatchingMapAllowed(session.MapNumber) || !TryPassHandoverGate(partyNumber)) { return; }
        for (int slot = 1; slot <= GameObjectPartyTable.MaxMemberSlot && slot < members.Length; slot++)
        {
            if (members[slot] < 0) { continue; }
            SendExPartyHandover(session, (byte)slot, 0, members.Length);
        }
    }

    /// <summary>原版 <c>party+4</c> 的 1s 限流闸（每队一条）。</summary>
    /// <remarks>读与写必须同临界区：TryGetValue 与索引器分两步时，同一队的两条并发交接
    /// 都看到「窗口已过」，两条一起放行 ⇒ 限流形同不存在。原生是单线程 tick 上的逐队判定，
    /// 这里等价地补一把专用锁（低频路径，不与 <c>_sync</c> 交叉，无逆向持锁顺序）。</remarks>
    private bool TryPassHandoverGate(int partyNumber)
    {
        long now = Environment.TickCount64;
        lock (_exHandoverGateSync)
        {
            if (_exHandoverGate.TryGetValue(partyNumber, out long last) && now - last < 1000) { return false; }
            _exHandoverGate[partyNumber] = now;
            return true;
        }
    }

    /// <summary>当前会话所在队伍号 / 成员数组 / 自己的槽号（原版 <c>party+13+i</c> 的槽表）。</summary>
    private bool TryResolvePartySlot(ClientSession session, out int partyNumber, out int[] members, out int mySlot)
    {
        partyNumber = session.PartyNumber;
        members = [];
        mySlot = -1;
        if (partyNumber < 0 || !GameObjectPartyTable.IsParty(partyNumber)) { return false; }
        members = GameObjectPartyTable.GetMembers(partyNumber);
        if (members.Length == 0) { return false; }
        mySlot = Array.IndexOf(members, session.Id);
        return mySlot is >= 0 and <= GameObjectPartyTable.MaxMemberSlot;
    }

    // ==================================================================
    // 上行发送
    // ==================================================================

    private bool SendExOuter(byte[] frame) => _upstreams.TryGetValue("EXDataServer", out var upstream)
        && upstream.Connected && upstream.TrySendToUpstream(frame);

    private bool SendExParty(ClientSession session, byte[] frame) => SendExUplink(frame);

    /// <summary>发一帧 EXDS 上行并记账（<see cref="ExPartyUplinks"/> = G4 的度量面）。</summary>
    private bool SendExUplink(byte[] frame)
    {
        if (!SendExOuter(frame))
        {
            _log.Warn($"[PMATCHING] EXDataServer 上行未发出 head=0x{frame[2]:X2} sub=0x{frame[3]:X2} size={frame.Length}");
            return false;
        }

        Interlocked.Increment(ref _exPartyUplinks);
        return true;
    }

    private void SendExPresence(ClientSession session, bool reconnect = false)
    {
        if (session.IsClosing || !session.CanActInGame() || string.IsNullOrEmpty(session.CharacterName)
            || string.IsNullOrEmpty(session.AccountId)) { return; }
        // ⚠ 0x17/00 队伍状态位**不**跟在这里发：原版这一支没有「上线即发」的发送点
        //   （0x17 在 GS 侧没有 CG 入口，EXDS 侧只在队伍状态变化时用它）。改由
        //   SendExPartyRosterRefresh（本地 roster 变化）上报，见那里的注释。
        SendExUplink(ExDataServerOuterProtocol.BuildPresence((ushort)session.Id, session.AccountId,
            (ulong)Math.Max(0, session.JoinAccountIndex), session.CharacterName, reconnect));

    }

    private void SendExOffline(ClientSession session)
    {
        if (!string.IsNullOrEmpty(session.CharacterName))
        {
            SendShopProfileForDisconnect(session);
            SendExOuter(ExDataServerOuterProtocol.BuildOffline((ushort)session.Id, session.CharacterName));
        }

        foreach (var key in _exOuterReplies.Keys.Where(key => key.Session == session.Id)) { _exOuterReplies.TryRemove(key, out _); }
        _exPartyMatching.TryRemove(session.Id, out _);
        _exMuHelper.TryRemove(session.Id, out _);
    }

    private void RestoreExPresence()
    {
        _exShopSnapshots.Clear();
        _exOuterReplies.Clear();
        if (_clientListener is null) { return; }
        foreach (int id in _clientListener.SessionIds)
        {
            if (_clientListener.TryGetSession(id, out var session) && session is not null) { SendExPresence(session, reconnect: true); }
        }
    }

    // ==================================================================
    // GS 本地 roster → EXDS（0xA4/07、11、12 这三支没有原版 CG 入口）
    // ==================================================================

    /// <summary>
    /// 本地球队 roster 变化后的 EXDS 同步。三支各自的语义（EXDS 侧叶子全部就绪）：
    /// <list type="number">
    /// <item><b>0xA4/07 换队长</b>：本地球队 <c>members[0]</c> 换了人 ⇒ 通知匹配服务换 leader
    /// （EXDS 会改 <c>WZ_UpdatePartyMatchingList</c> + <c>PartyRenewaInfo</c> 并重播快照）。</item>
    /// <item><b>0xA4/11 快照重播</b>：让 EXDS 把 216B 成员快照再扇出一遍（每人一份）。</item>
    /// <item><b>0xA4/12 成员同步</b>：带队伍序列号的 148B 帧，EXDS 原样回抄 <c>[8..]</c> 给每个在线槽。</item>
    /// </list>
    /// <para>⚠ 触发器是 <b>GS 本地事件</b>（<see cref="BroadcastPartyRoster"/> / 队长离开），
    /// 不是原版 CG 入口 —— 原版这三支的发送点不在 0xEF 十支里（`_frame_sweep.json` 0xEF 全族零命中）。</para>
    /// </summary>
    private void SendExPartyRosterRefresh(int partyNumber)
    {
        if (_clientListener is null || !GameObjectPartyTable.IsParty(partyNumber)) { return; }
        int[] members = GameObjectPartyTable.GetMembers(partyNumber);
        if (members.Length == 0) { return; }
        if (!_clientListener.TryGetSession(members[0], out ClientSession? leader) || leader is null
            || string.IsNullOrEmpty(leader.CharacterName)) { return; }

        string leaderName = leader.CharacterName;
        bool leaderChanged = _exPartyReportedLeader.TryGetValue(partyNumber, out string? reported)
            && !string.Equals(reported, leaderName, StringComparison.Ordinal);
        _exPartyReportedLeader[partyNumber] = leaderName;

        // 0x17/00 队伍状态位：成员在队内（非队长）⇒ flag=1，EXDS 只对这种请求写 slot+37 并重播快照；
        // 队长本人请求是空操作（原版 FC0:118-136 的门），照发不报错。
        foreach (int memberId in members.Skip(1))
            if (_clientListener.TryGetSession(memberId, out ClientSession? member)
                && member is not null && !string.IsNullOrEmpty(member.CharacterName))
                SendExUplink(ExDataServerOuterProtocol.BuildHandoverState(member.CharacterName, 1));

        if (leaderChanged)
        {
            // sub_1404E3420:422 的第三个实参是**会话索引**（Hex-Rays 因比较界把它命名为 `n0x658F`，
            // 那是变量名不是常量 25999；调用方 0x1403F2950 传 `*p_n0x658F` = 离开/接任者索引）。
            // sub_140266130 把它写进 24B 帧的 [16..19]（echo）。⇒ 传新队长 members[0]。
            SendExUplink(ExDataServerOuterProtocol.BuildPartyChangeLeader((uint)members[0], leaderName));
            _log.Info($"[PMATCHING][ChangeLeader] local party {partyNumber} → {leaderName} (uplink 0xA4/07)");
        }

        SendExUplink(ExDataServerOuterProtocol.BuildPartySnapshotRequest(leaderName));

        ExPartyMatching? leaderState = _exPartyMatching.TryGetValue(leader.Id, out ExPartyMatching? found) ? found : null;
        if (leaderState is not null)
        {
            byte[] snapshot;
            int serial;
            lock (leaderState)
            {
                snapshot = leaderState.Snapshot;
                serial = leaderState.PartySerial;
            }

            if (serial >= 0 && snapshot.Length == 216)
                SendExUplink(ExDataServerOuterProtocol.BuildPartySync((uint)serial, snapshot));
        }
    }

    /// <summary>
    /// Local party dissolved after its final member left. EXDS' native <c>0xA4/07</c> handler
    /// looks up the named member in its party node and disbands when that member was the leader
    /// and no connected successor remains. Only send this edge when GS previously reported this
    /// same local leader; this keeps unrelated one-player local-party cleanup off the EXDS link.
    /// Mode 11 is the native leader-departure form: <c>sub_14000FF30</c> normalizes it to 1 and
    /// suppresses the requester reply.
    /// </summary>
    private void SendExPartyFinalLeaderExit(int partyNumber, ClientSession departing)
    {
        if (!_exPartyReportedLeader.TryRemove(partyNumber, out string? reportedLeader)
            || string.IsNullOrEmpty(departing.CharacterName)
            || !string.Equals(reportedLeader, departing.CharacterName, StringComparison.Ordinal))
        {
            return;
        }

        // sub_1404E3420:429 同样传**离开者索引**（不是 0x658F 常量），mode 11 = 最终离队。
        SendExUplink(ExDataServerOuterProtocol.BuildPartyChangeLeader(
            (uint)departing.Id, departing.CharacterName, mode: 11));
        _log.Info($"[PMATCHING][ChangeLeader] local party {partyNumber} final leader {departing.CharacterName} left " +
                  "(uplink 0xA4/07 mode=11)");
    }

    /// <summary>
    /// EXDS 的 48B <c>C1 30 A4 16</c> 邀请推送落到「被邀好友那一端」时的回填（→ 44B <c>C1 2C A4 17</c>）。
    /// <para>链路（原版同一跳）：GS-A 的 <c>0xEF/25</c> → EXDS 查出好友 B 的槽 → 推 48B 给 GS-B；
    /// GS-B 用 <c>sub_140267890</c> 回 <c>0xA4/17</c> 把 B 的角色信息回填给 EXDS；EXDS 据此把 B 塞进等待队列，
    /// 并借道 <c>0xA4/04</c> + <c>A4/03</c> 作答。⇒ <b>这一帧不是「客户端请求」的应答，是「上游推送」的应答</b>，
    /// 所以挂在这里而不是 0xEF 分支。</para>
    /// <para>flag（帧 <c>[36]</c>）：已恢复原生必需的 <c>Option(+1368)&amp;1</c> 与
    /// <c>UsePartyMatching(+2140)!=1</c>，后者按 <c>sub_14020A020</c> 的成功/取消回包写入。
    /// <c>PKLevel(+344)</c> 和 <c>GensFamily(+2376)</c> 描述符已登记，且选角/族数据来源正在接线；
    /// 它们还受未映射的原生全局开关控制，故本 handler 尚不臆造开关值。<c>sub_1404E6E90</c> →
    /// <c>sub_140268570</c> 的队伍存在门由 <see cref="GameObjectPartyTable.IsParty"/> 实现。
    /// 等级比较使用 <c>MasterLevel(+1924)+Level(+184)</c>；容差全局值的 Common.dat/config
    /// 写者未找到，30 仍是待取证的兼容值。<c>sess+1077</c> 状态字节没有来源，继续保持显式未建模。</para>
    /// </summary>
    private void HandleExInviteFriendPush(ClientSession session, byte[] raw)
    {
        if (!CanMatchParty(session)) { return; }
        // Do not let LevelOf's missing-data sentinel (0) masquerade as a real character level.
        // A4/17 flag=1 is the native rejection leg and prevents EXDS from inserting this friend
        // into the wait list while the session has no loaded character attributes.
        byte flag = session.Attributes is null ? (byte)1 : (byte)0;
        GameObject? inviteeObject = ResolveUserObject(session);
        if (flag == 0
            && (inviteeObject is null
                || !inviteeObject.TryGet("Option", out object? optionRaw)
                || optionRaw is not uint option || (option & 1) == 0
                || !inviteeObject.TryGet("UsePartyMatching", out object? matchingRaw)
                || matchingRaw is not int usePartyMatching || usePartyMatching == 1
                || GameObjectPartyTable.IsParty(session.PartyNumber)))
        {
            flag = 1;
        }

        // 原版 v11 = 推送帧 [36..39] 的目标等级；-1 = 不做等级门。
        if (flag == 0 && raw.Length >= 40)
        {
            int targetLevel = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(36, 4));
            int myLevel = PartyMatchingLevelOf(session);
            if (targetLevel != -1 && Math.Abs((long)targetLevel - myLevel) > PartyMatchLevelTolerance) { flag = 1; }
        }

        if (!IsPartyMatchingMapAllowed(session.MapNumber)) { flag = 1; }

        SendExParty(session, ExDataServerOuterProtocol.BuildPartyFriendInfo(
            (ushort)session.Id, raw, flag, 0, PartyMatchingLevelOf(session)));
        _log.Info($"[PartyMatching] 0xA4/16 推送 → 回填 0xA4/17 flag={flag} ({NameOf(session)})");
    }

    /// <summary>匹配邀请使用的总等级（原生 <c>sess+1924 + (int16)sess+184</c>）。</summary>
    private static int PartyMatchingLevelOf(ClientSession session) =>
        session.Attributes is { } attributes ? attributes.MasterLevel + attributes.Level : 0;

    /// <summary>原版 <c>dword_1444D4B94</c> 的等级容差。Common.dat/config 写者尚未取证；30 仅为兼容值。</summary>
    private const int PartyMatchLevelTolerance = 30;

    /// <summary>0x17/01 跨服交接：把「我在 fromSlot、要挪到 toSlot」报给 EXDS。</summary>
    private void SendExPartyHandover(ClientSession session, byte fromSlot, byte toSlot, int memberCount)
    {
        if (!CanMatchParty(session) || fromSlot == toSlot) { return; }
        if (SendExUplink(ExDataServerOuterProtocol.BuildHandoverRequest(
            (ushort)session.Id, NameOf(session), fromSlot, toSlot)))
        {
            Interlocked.Increment(ref _exHandoverUplinks);
            _log.Info($"[PMATCHING][Handover] {NameOf(session)} slot {fromSlot} → {toSlot} " +
                      $"(members={memberCount}, uplink 0x17/01 total={ExHandoverUplinks})");
        }
    }

    // ==================================================================
    // 入站（EXDS → GS）
    // ==================================================================

    private bool HandleExOuterReply(byte[] raw)
    {
        if (!ExDataServerOuterProtocol.TryParse(raw, out var reply) || reply is null) { return false; }

        // Native sub_14027B780 / sub_14027CF80 mutate a server-side shelf cache;
        // these frames contain account data and are not client broadcasts.
        if (reply.Head == ExDataServerOuterProtocol.HeadShop && reply.Sub is 0x20 or 0x10)
        {
            if (!_exShopSnapshots.Apply(raw, reply.Sub))
            { _log.Warn("[PersonalShop] malformed shelf snapshot/release; cache unchanged"); return true; }
            if (reply.Sub == 0x20)
                ClearCompletedShopOrders(GameProtocol.ReadFixedString(raw.AsSpan(6, 10)));
            Interlocked.Increment(ref _exOuterAccepted);
            return true;
        }

        // D1-D3 have distinct native client replies and require request/session
        // correlation; never run them through a generic C2→C1 frame conversion.
        if (reply.Head == ExDataServerOuterProtocol.HeadShop && reply.Sub == 0x00)
        {
            // Account gate: shop answers carry Account@5, not CharacterName. A reused
            // session slot (the Echo) must never consume a reply addressed to a different
            // account — the pending-table correlation inside HandleShopRegisterReply only
            // runs after this gate, so an uncorrelated-but-legitimate account still passes.
            if (!TryResolveExReplySession(reply, out _))
            {
                _log.Warn("[PersonalShop] 0x7C/00 register reply account does not match any live session; rejected");
                return false;
            }
            if (!HandleShopRegisterReply(reply))
                _log.Warn("[PersonalShop] consumed unmatched 0x7C/00 register reply without client forwarding");
            return true;
        }
        if (reply.Head == ExDataServerOuterProtocol.HeadShop && reply.Sub == 0x01)
        {
            if (!HandleShopDeleteReply(reply))
                _log.Warn("[PersonalShop] consumed unmatched 0x7C/01 delete reply without client forwarding");
            return true;
        }
        if (reply.Head == ExDataServerOuterProtocol.HeadShop && reply.Sub == 0x02)
        {
            if (!HandleShopProfileReply(reply))
                _log.Warn("[PersonalShop] consumed unmatched 0x7C/02 profile reply without client forwarding");
            return true;
        }
        if (reply.Head == ExDataServerOuterProtocol.HeadShop && reply.Sub == 0x50
            && HandleExShopGremoryCasePush(reply.Raw)) return true;

        // Purchase settlement is a push from EXDS to the seller; the 0x06
        // answer is correlated to the buyer's pending request. Both handlers
        // perform their own SessionToken/identity checks before mutating state.
        if (reply.Head == ExDataServerOuterProtocol.HeadShop && reply.Sub == 0x05
            && HandleExShopPurchaseOrder(reply)) return true;
        if (reply.Head == ExDataServerOuterProtocol.HeadShop && reply.Sub is (0x04 or 0x06)
            && HandleExShopPurchaseReply(reply)) return true;

        if (!TryResolveExReplySession(reply, out ClientSession? session) || session is null) { return false; }
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.CanActInGame()) { return false; }
            _exOuterReplies[(session.Id, reply.Head, reply.Sub)] = (session.SessionToken, raw.ToArray());
            if (reply.Head == ExDataServerOuterProtocol.HeadParty)
            {
                // Native sub_14020A020 case 2 sets sess+2140 when a successful A4/02 join
                // answer carries result@8 == 0. This descriptor-backed state is consumed by
                // HandleInviteFriend and the later helper/cancel routes.
                if (reply.Sub == ExDataServerOuterProtocol.PartyJoin && raw.Length >= 12
                    && BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(8, 4)) == 0)
                {
                    ResolveUserObject(session)?.TrySet("UsePartyMatching", 1);
                }
                // Native case 6 clears sess+2140 on the successful cancellation/disband leg
                // (result@12 == 0); case 7 clears it on the peer-leave notification.
                else if (reply.Sub == 6 && raw.Length >= 16
                         && BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(12, 4)) == 0)
                {
                    ResolveUserObject(session)?.TrySet("UsePartyMatching", 0);
                }

                // 0xA4/11 快照：把 EXDS 的成员表投影到会话状态（= 原版 slot+8/+12/+32 的读取面）。
                if (reply.Sub == ExDataServerOuterProtocol.PartySnapshot)
                {
                    ApplyExPartySnapshot(session, raw);
                }
                else if (reply.Sub == ExDataServerOuterProtocol.PartyMemberList)
                {
                    // Keep EXDS' serial separate from the GS local party number.
                    ResolveUserObject(session)?.TrySet("m_nPartyMatchingIndex", BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(24, 4)));
                }
                else if (reply.Sub == 5)
                {
                    ExPartyMatching state = GetExPartyMatching(session);
                    lock (state)
                    {
                        if (raw[17] != 0 && raw[18] == 0 && raw[16] == 0)
                            state.Registered = false;
                    }
                    if (raw[18] == 1 && raw[16] == 1)
                        _ = SendToClientAsync(session, GmCommandProtocol.BuildNoticeFrame(
                            $"Party matching: {GameProtocol.ReadFixedString(raw.AsSpan(30, 10))}"));
                }
                else if (reply.Sub == 7 && raw[16] != 0
                         && BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(12)) == 0)
                {
                    ResolveUserObject(session)?.TrySet("UsePartyMatching", 0);
                    ExPartyMatching state = GetExPartyMatching(session);
                    lock (state) { state.InQueue = false; state.Registered = false; state.PartySerial = -1; }
                    ResolveUserObject(session)?.TrySet("m_nPartyMatchingIndex", -1);
                }
                else if (reply.Sub == 0x12)
                {
                    ExPartyMatching state = GetExPartyMatching(session);
                    lock (state)
                    {
                        if (!state.Registered || state.PartySerial != BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(8)))
                            return true;
                    }
                }
                else if (reply.Sub == 0x18)
                {
                    ExMuHelperState helper = GetExMuHelper(session);
                    bool helperOn;
                    lock (helper) helperOn = helper.Switch == 1;
                    SendExUplink(ExDataServerOuterProtocol.BuildPartyCharacterReply(
                        (ushort)session.Id, LevelOf(session), ClassOf(session), helperOn, raw));
                }
                else if (reply.Sub == ExDataServerOuterProtocol.PartyInviteFriend && raw.Length == 48)
                {
                    // EXDS 推给「被邀好友」那一端：48B C1 30 A4 16。原版这一跳不发给客户端，
                    // 而是立刻回 44B 0xA4/17（sub_140267890），由 EXDS 决定塞不塞等待队列。
                    HandleExInviteFriendPush(session, raw);
                    Interlocked.Increment(ref _exOuterAccepted);
                    return true;
                }
            }
            else if (reply.Head == ExDataServerOuterProtocol.HeadHelper
                     && reply.Sub == ExDataServerOuterProtocol.HelperRegister && raw.Length == 12)
            {
                // 0xBF/00 的 12B 应答：[8] = 判定（1 = 已注册）。原版 node+1 由此置位。
                ExMuHelperState state = GetExMuHelper(session);
                lock (state) { state.Registered = raw[8] == 1; }
                _log.Info($"[MuHelperPlus] 0xBF/00 应答 verdict={raw[8]} ({NameOf(session)})");
            }
            else if (reply.Head == ExDataServerOuterProtocol.HeadHelper && reply.Sub == 1)
            {
                ExMuHelperState state = GetExMuHelper(session);
                lock (state)
                {
                    state.Synchronized = raw[8] == 0;
                    if (raw[8] != 0)
                    {
                        state.Registered = false; state.Switch = 0; state.Level = 0;
                        state.Block.AsSpan().Clear();
                    }
                }
                if (raw[8] == 0)
                    for (int i = 0; i < 4; i++)
                    {
                        string friend = GameProtocol.ReadFixedString(raw.AsSpan(9 + 11 * i, 11));
                        if (friend.Length >= 3)
                            SendExUplink(ExDataServerOuterProtocol.BuildPartyInviteFriend(NameOf(session), friend, 0));
                    }
            }

            // 0x7C 族的客户端下行是 C4 信封（原版 sweep `C4 00 46 7C …`），其余族是裸 C1。
            byte marker = reply.Head == ExDataServerOuterProtocol.HeadShop ? (byte)0xC4 : (byte)0xC1;
            foreach (byte[] clientFrame in reply.ClientFrames) { _ = SendToClientAsync(session, clientFrame, marker); }
            Interlocked.Increment(ref _exOuterAccepted);
            return true;
        }
    }

    /// <summary>
    /// 回帧归户：先按会话号，再按名字（0xA4/0x18 与整个 0x7C 族 EXDS 只带名字）。
    /// </summary>
    private bool TryResolveExReplySession(ExDataServerOuterProtocol.Reply reply, out ClientSession? session)
    {
        session = null;
        if (_clientListener is null) { return false; }
        if (reply.Head == ExDataServerOuterProtocol.HeadShop)
        {
            // Shop answers carry Account@5, not CharacterName. A reused session slot
            // must never receive a reply addressed to a different account.
            if (string.IsNullOrEmpty(reply.RouteName)) return false;
            foreach (int id in _clientListener.SessionIds)
                if (_clientListener.TryGetSession(id, out ClientSession? candidate) && candidate is not null
                    && !candidate.IsClosing && candidate.CanActInGame()
                    && string.Equals(candidate.AccountId, reply.RouteName, StringComparison.Ordinal)
                    && (reply.Session is null || reply.Session == id))
                { session = candidate; return true; }
            return false;
        }
        if (reply.Session is int index && _clientListener.TryGetSession(index, out session) && session is not null)
        {
            if (reply.Head == ExDataServerOuterProtocol.HeadParty
                && !ExPartyReplyIdentityMatches(reply, session, reply.Raw))
            {
                Interlocked.Increment(ref _exOuterIdentityRejected);
                _log.Warn($"[PMATCHING][Identity] rejected 0xA4/{reply.Sub:X2} for slot {session.Id}: " +
                          "the reply does not identify this session");
                session = null;
                return false;
            }
            return true;
        }

        return reply.RouteName is { Length: > 0 } name && TryFindSessionByName(name, out session);
    }

    /// <summary>
    /// 0xA4 回帧的身份交叉校验。会话号只是上游给的索引 —— EXDS 写错一个值就会清掉在线的别人
    /// 的匹配状态（XSV-44），所以归户后还要用帧内自带的身份字段复核一次：
    /// 有名字的腿比对名字，带队伍序列号的腿比对 <see cref="ExPartyMatching.PartySerial"/>，
    /// 换队长腿没有名字也没有序列号，按其唯一合法来源（本服队伍队长）校验。
    /// </summary>
    private bool ExPartyReplyIdentityMatches(ExDataServerOuterProtocol.Reply reply, ClientSession session, byte[] raw)
    {
        switch (reply.Sub)
        {
            // 审批应答两条腿各带收件人的名字：requester leg 名字@30，peer leg 名字@19。
            case ExDataServerOuterProtocol.PartyApprove when raw.Length >= 40:
            {
                string name = GameProtocol.ReadFixedString(raw.AsSpan(raw[17] != 0 ? 19 : 30, 10));
                return name.Length > 0 && string.Equals(session.CharacterName, name, StringComparison.Ordinal);
            }

            // 07 has no name/serial identity field. Native case 7 routes by [8] and applies
            // only the mirror-state gates; requiring a current local leader would reject the
            // native promotion leg addressed to the just-departed former leader.
            case ExDataServerOuterProtocol.PartyChangeLeader:
                return true;

            // 快照的收件人必须是快照成员之一；广播解散形（成员数 0）没有成员表，退而比对序列号。
            case ExDataServerOuterProtocol.PartySnapshot when raw.Length >= 36:
            {
                int count = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(8, 4));
                if (count > 0)
                {
                    for (int slot = 0; slot < 5; slot++)
                    {
                        int offset = 36 + 36 * slot;
                        if (raw[offset] == 0) { continue; }
                        string name = GameProtocol.ReadFixedString(raw.AsSpan(offset + 8, 10));
                        if (string.Equals(session.CharacterName, name, StringComparison.Ordinal)) { return true; }
                    }
                    return false;
                }
                return ExPartySerialMatches(session, BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(24, 4)));
            }

            // 状态同步带队伍序列号；已知序列号时不允许被另一个队覆盖。
            case ExDataServerOuterProtocol.PartySync when raw.Length >= 12:
                return ExPartySerialMatches(session, BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(8, 4)));

            // 角色信息回填带目标名字@12。
            case 0x18 when raw.Length >= 22:
            {
                string name = GameProtocol.ReadFixedString(raw.AsSpan(12, 10));
                return name.Length == 0 || string.Equals(session.CharacterName, name, StringComparison.Ordinal);
            }

            default:
                return true;
        }
    }

    private bool ExPartySerialMatches(ClientSession session, int serial)
    {
        if (!_exPartyMatching.TryGetValue(session.Id, out ExPartyMatching? state)) { return true; }
        lock (state) { return state.PartySerial < 0 || state.PartySerial == serial; }
    }

    /// <summary>按角色名找当前在线会话（EXDS 推送只带名字，见 0xA4/0x18 / 0x7C 族）。</summary>
    private bool TryFindSessionByName(string name, out ClientSession? session)
    {
        session = null;
        if (_clientListener is null || string.IsNullOrEmpty(name)) { return false; }
        foreach (int id in _clientListener.SessionIds)
        {
            if (_clientListener.TryGetSession(id, out ClientSession? candidate) && candidate is not null
                && !candidate.IsClosing
                && string.Equals(candidate.CharacterName, name, StringComparison.Ordinal))
            {
                session = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 216B <c>C2 00 D8 A4 11</c>：队伍序列号 <c>[24..27]</c>、收件槽 <c>[32..35]</c>，
    /// 成员块 <c>36 + 36*i</c>：<c>+0</c> 占用、<c>+8..17</c> 名字、<c>+20</c> 会话号、<c>+28</c> 用户号。
    /// </summary>
    private void ApplyExPartySnapshot(ClientSession session, byte[] raw)
    {
        if (raw.Length < 216) { return; }
        ExPartyMatching state = GetExPartyMatching(session);
        var members = new List<ExPartyMember>(5);
        for (int i = 0; i < 5; i++)
        {
            int offset = 36 + 36 * i;
            if (BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(offset, 4)) == 0) { continue; }
            string name = GameProtocol.ReadFixedString(raw.AsSpan(offset + 8, 10));
            members.Add(new ExPartyMember(
                name,
                BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset + 20, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset + 24, 4)),
                (byte)raw[offset + 32],
                i));
        }

        lock (state)
        {
            state.Snapshot = raw;
            state.PartySerial = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(24, 4));
            state.Members = members;
            state.Registered = members.Count > 0;
        }

        // 原版把「我在队伍里」落成 sess+692 = 队列行号；本仓会话 +692 是 PartyNumber 的属性面。
        ResolveUserObject(session)?.TrySet("m_nPartyMatchingIndex", state.PartySerial);
    }

    /// <summary>把最近一份 0xA4/11 快照按店名脱管（测试与 GM 面用）。</summary>
    internal byte[]? GetExPartySnapshot(ClientSession session) =>
        _exPartyMatching.TryGetValue(session.Id, out ExPartyMatching? state) ? state.Snapshot.ToArray() : null;

    internal byte[]? GetExOuterReply(ClientSession session, byte head, byte sub) =>
        _exOuterReplies.TryGetValue((session.Id, head, sub), out var reply) && reply.Token == session.SessionToken
            ? reply.Raw.ToArray() : null;
}
