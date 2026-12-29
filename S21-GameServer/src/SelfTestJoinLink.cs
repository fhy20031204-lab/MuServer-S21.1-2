using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 2026-10-25 JS 联动轮专项自检 —— <see cref="JoinServerLinkProtocol"/> 构造器/解析器逐字节
/// （全部对照本轮一手取证：GS 侧 sub_1403A37E0/sub_14035F820/sub_1403A25B0 的打包序列 ×
/// 原版 JS 分派器回帧布局）。端到端（真 TCP 假 JS）见 IntegrationSelfTest.JoinLink。
/// </summary>
internal static class SelfTestJoinLink
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("join-link: " + message); }
        }

        // ---- C1 12 40（18B）账号连接：★ 2026-11-06 随进世界 0x40 扩展时序撤除，builder 已删 ----
        //   （原生唯一发送点在离线批量恢复 sub_1404355D0，本仓无该功能 ⇒ 不留死构造器。）

        // ---- C1 38 02（56B）下线请求 ----
        byte[] disconnect = JoinServerLinkProtocol.BuildDisconnectRequest(23061, "linkacc");
        Check(disconnect.Length == 56 && disconnect[0] == 0xC1 && disconnect[1] == 0x38 && disconnect[2] == 0x02,
            "disconnect: C1 38 02 / 56B");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(disconnect.AsSpan(4, 2)) == 23061
            && disconnect[6] == (byte)'l'
            && BinaryPrimitives.ReadUInt64LittleEndian(disconnect.AsSpan(0x18, 8)) == 0
            && disconnect[0x30] == 0,
            "disconnect: [4..5]=索引 · [6..16]=账号 · [0x18] 身份补 0 · [0x30] flag=0（原 MD5 模式位）");

        // ---- C1 0A 20（10B）人数上报 ----
        byte[] userCount = JoinServerLinkProtocol.BuildUserCountUpdate(3, 2500, 0);
        Check(userCount.Length == 10 && userCount[0] == 0xC1 && userCount[1] == 0x0A && userCount[2] == 0x20,
            "user-count: C1 0A 20 / 10B");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(userCount.AsSpan(4, 2)) == 3
            && BinaryPrimitives.ReadUInt16LittleEndian(userCount.AsSpan(6, 2)) == 2500
            && userCount[8] == 0 && userCount[9] == 0,
            "user-count: +4=Cur · +6=Max · +8=percent · +9=flag（对照 sub_14035F820 的 WORD2/WORD3/BYTE8/HIBYTE）");

        // ---- C1 0E 30（14B）账号查询 ----
        byte[] query = JoinServerLinkProtocol.BuildAccountQuery("linkacc");
        Check(query.Length == 14 && query[0] == 0xC1 && query[1] == 0x0E && query[2] == 0x30
            && query[3] == (byte)'l' && query[13] == 0,
            "account-query: C1 0E 30 / 14B · 账号在 [3..13]（JS case 0x30 读 param_3+3）");

        // ---- C1 28 02（40B）下线应答解析 ----
        var ackFrame = new byte[40];
        ackFrame[0] = 0xC1; ackFrame[1] = 0x28; ackFrame[2] = 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(ackFrame.AsSpan(4, 2), 23061);
        Encoding.ASCII.GetBytes("linkacc").CopyTo(ackFrame.AsSpan(6));
        BinaryPrimitives.WriteUInt64LittleEndian(ackFrame.AsSpan(24, 8), 0xdeadbeefUL);
        ackFrame[32] = 1;
        Check(JoinServerLinkProtocol.TryParseDisconnectAck(ackFrame, out JoinServerLinkProtocol.DisconnectAck ack)
            && ack.SessionIndex == 23061 && ack.Account == "linkacc" && ack.Identity == 0xdeadbeefUL && ack.Result == 1,
            "disconnect-ack parse: [4..5]/[6..16]/[24..31]/[32]");

        // ---- C1 20 30（32B）强踢解析 ----
        var kickFrame = new byte[32];
        kickFrame[0] = 0xC1; kickFrame[1] = 0x20; kickFrame[2] = 0x30;
        BinaryPrimitives.WriteUInt16LittleEndian(kickFrame.AsSpan(4, 2), 23061);
        Encoding.ASCII.GetBytes("linkacc").CopyTo(kickFrame.AsSpan(6));
        BinaryPrimitives.WriteUInt64LittleEndian(kickFrame.AsSpan(24, 8), 7UL);
        Check(JoinServerLinkProtocol.TryParseForceLogout(kickFrame, out JoinServerLinkProtocol.ForceLogout kick)
            && kick.SessionIndex == 23061 && kick.Account == "linkacc" && kick.Identity == 7,
            "force-logout parse: [4..5]=UserIndex · [6..16]=账号 · [24..31]=身份块");

        // ---- C1 28 42（40B）账号通知解析 ----
        var noticeFrame = new byte[40];
        noticeFrame[0] = 0xC1; noticeFrame[1] = 0x28; noticeFrame[2] = 0x42;
        BinaryPrimitives.WriteUInt16LittleEndian(noticeFrame.AsSpan(4, 2), 9);
        Encoding.ASCII.GetBytes("other").CopyTo(noticeFrame.AsSpan(6));
        noticeFrame[32] = 0;
        Check(JoinServerLinkProtocol.TryParseAccountNotification(noticeFrame, out JoinServerLinkProtocol.AccountNotification notice)
            && notice.SessionIndex == 9 && notice.Account == "other",
            "account-notification parse: [4..5]=UserIndex · [6..16]=账号");

        // ---- C1 0C 40（12B）人数广播解析（含 [3]=原生栈残留位不判）----
        var countFrame = new byte[12];
        countFrame[0] = 0xC1; countFrame[1] = 0x0C; countFrame[2] = 0x40; countFrame[3] = 0x55;
        BinaryPrimitives.WriteUInt16LittleEndian(countFrame.AsSpan(4, 2), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(countFrame.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(countFrame.AsSpan(8, 2), 200);
        countFrame[10] = 50; countFrame[11] = 7;
        Check(JoinServerLinkProtocol.TryParseServerCount(countFrame, out JoinServerLinkProtocol.ServerCount count)
            && count.ServerCode == 20 && count.Current == 1 && count.Maximum == 200
            && count.Percent == 50 && count.Flag == 7,
            "server-count parse: [4..5]=服码 · [6..7]=Cur · [8..9]=Max · [10]=percent · [11]=flag");

        // ---- C1 06 41（6B）槽位下线解析 ----
        byte[] offlineFrame = [0xC1, 0x06, 0x41, 0x00, 20, 0];
        Check(JoinServerLinkProtocol.TryParseServerOffline(offlineFrame, out ushort offlineCode) && offlineCode == 20,
            "server-offline parse: [4..5]=服码");

        // ---- C1 5D 50（93B）服务数据回放解析（74B 不透明转发）----
        var replayFrame = new byte[0x5D];
        replayFrame[0] = 0xC1; replayFrame[1] = 0x5D; replayFrame[2] = 0x50;
        Encoding.ASCII.GetBytes("10.0.0.7").CopyTo(replayFrame.AsSpan(3));
        replayFrame[0x13] = 0xAA; replayFrame[0x5C] = 0xBB;
        Check(JoinServerLinkProtocol.TryParseServerInfoReplay(replayFrame, out JoinServerLinkProtocol.ServerInfoReplay replay)
            && replay.IpAddress == "10.0.0.7" && replay.InfoBlob.Length == 0x5D - 0x13
            && replay.InfoBlob[0] == 0xAA && replay.InfoBlob[^1] == 0xBB,
            $"server-info replay parse: IP@[3..0x13) · 74B blob@[0x13..0x5D)（实得 {replay.InfoBlob.Length}B）");

        // ---- 负例：长度/头不符一律拒 ----
        Check(!JoinServerLinkProtocol.TryParseDisconnectAck(kickFrame, out _)
            && !JoinServerLinkProtocol.TryParseForceLogout(ackFrame, out _)
            && !JoinServerLinkProtocol.TryParseServerCount(offlineFrame, out _)
            && !JoinServerLinkProtocol.TryParseServerInfoReplay(new byte[92], out _),
            "negative: 头/长不符的帧全部拒收");

        // ---- 人数脏检查的纯函数面：percent=100*cur/max（0 除保 0）----
        Check(JoinServerLinkProtocol.BuildUserCountUpdate(0, 0, 0).Length == 10,
            "user-count: cur=max=0 不越界（percent 由宿侧重连拍兜 0）");

        // ================================================================
        // ★ 2026-10-25 换服轮（GG-04）：0x03/0x04/CHANGE/0xB1 客户端帧/指路帧
        // ================================================================

        // ---- C1 40 03（64B）换服请求（sub_1403A3870 栈序）----
        byte[] move = JoinServerLinkProtocol.BuildMoveRequest(23061, "linkacc", 77UL, "Hero", 20, 21, 3);
        Check(move.Length == 64 && move[0] == 0xC1 && move[1] == 0x40 && move[2] == 0x03 && move[3] == 0,
            "move: C1 40 03 / 64B / [3] 无写者");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(4, 2)) == 23061
            && JoinServerLinkProtocol.ReadFixedString(move.AsSpan(6, 11)) == "linkacc"
            && BinaryPrimitives.ReadUInt64LittleEndian(move.AsSpan(24, 8)) == 77
            && JoinServerLinkProtocol.ReadFixedString(move.AsSpan(32, 11)) == "Hero",
            "move: [4..5] 索引 · [6..16] 账号 · [24..31] 身份(AccountIndex) · [32..42] 角色名");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(44, 2)) == 20
            && BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(46, 2)) == 21
            && BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(48, 2)) == 3,
            "move: [44..45] 源服码 · [46..47] 目标服码 · [48..49] map");

        // ---- C1 30 04（48B）重连请求（sub_14041CC00 栈序：明文账号 + 回显 + stamp）----
        byte[] echo = new byte[11];
        Encoding.ASCII.GetBytes("linkaccE").CopyTo(echo, 0);
        byte[] stamp = new byte[16];
        for (int i = 0; i < 16; i++) { stamp[i] = (byte)(0xA0 + i); }
        byte[] reconnect = JoinServerLinkProtocol.BuildReconnectRequest(23061, "linkacc", echo, stamp, 21);
        Check(reconnect.Length == 48 && reconnect[0] == 0xC1 && reconnect[1] == 0x30 && reconnect[2] == 0x04
            && reconnect[3] == 0,
            "reconnect: C1 30 04 / 48B / [3] 无写者");
        Check(JoinServerLinkProtocol.ReadFixedString(reconnect.AsSpan(6, 11)) == "linkacc"
            && reconnect.AsSpan(0x11, 11).SequenceEqual(echo)
            && BinaryPrimitives.ReadUInt16LittleEndian(reconnect.AsSpan(0x1C, 2)) == 21
            && reconnect[0x1E] == 0 && reconnect[0x1F] == 0
            && reconnect.AsSpan(0x20, 16).SequenceEqual(stamp),
            "reconnect: [6..16] 明文账号 · [0x11..0x1B] 回显原样 · [0x1C..0x1D] 本服码 · [0x20..0x2F] stamp 原样");

        // ---- C1 12 10（18B）CHANGE 兜底（sub_1403A2B10:100）----
        byte[] change = JoinServerLinkProtocol.BuildChangeNotice(23061, "linkacc");
        Check(change.Length == 18 && change[0] == 0xC1 && change[1] == 0x12 && change[2] == 0x10
            && BinaryPrimitives.ReadUInt16LittleEndian(change.AsSpan(4, 2)) == 23061
            && JoinServerLinkProtocol.ReadFixedString(change.AsSpan(6, 11)) == "linkacc",
            "change: C1 12 10 / 18B · [4..5] 索引 · [6..16] 账号");

        // ---- 客户端 0xB1/01（69B）解析：XOR 账号 + 回显/stamp 原样 + 票据区 ----
        var auth = new byte[69];
        auth[0] = 0xC1; auth[1] = 0x45; auth[2] = 0xB1; auth[3] = 0x01;
        byte[] xorKey = [0xFC, 0xCF, 0xAB];
        var accountField = new byte[10];
        Encoding.ASCII.GetBytes("linkacc").CopyTo(accountField, 0);   // 尾部 NUL 补齐
        for (int i = 0; i < 10; i++) { auth[4 + i] = (byte)(accountField[i] ^ xorKey[i % 3]); }
        Encoding.ASCII.GetBytes("linkaccECHO").CopyTo(auth.AsSpan(0x10));
        auth.AsSpan(0x1C, 16).Fill(0x5A);
        auth.AsSpan(0x30, 21).Fill(0x77);
        BinaryPrimitives.WriteUInt32LittleEndian(auth.AsSpan(0x2C), 12345);
        Check(JoinServerLinkProtocol.TryParseMapMoveAuth(auth, out JoinServerLinkProtocol.MapMoveAuthRequest parsed)
            && parsed.Account == "linkacc"
            && parsed.AccountEcho.Length == 11 && parsed.AccountEcho[0] == (byte)'l'
            && parsed.StateStamp.Length == 16 && parsed.StateStamp[0] == 0x5A
            && parsed.Ticket.Length == 21 && parsed.Ticket[0] == 0x77
            && parsed.ClientTick == 12345,
            "map-move-auth: [4..0xE] XOR 账号 · [0x10..0x1A] 回显原样 · [0x1C..0x2B] stamp · [0x30..0x44] 票据 · [0x2C] tick");
        Check(!JoinServerLinkProtocol.TryParseMapMoveAuth(new byte[68], out _)
            && !JoinServerLinkProtocol.TryParseMapMoveAuth(change, out _),
            "map-move-auth: 短帧/异头拒收");

        // ---- C3 28 90 01（40B）指路帧：IP/port/code/tick + 失败支全零 ----
        byte[] redirect = JoinServerLinkProtocol.BuildMoveRedirect("10.1.2.3", 55901, 21, stamp);
        Check(redirect.Length == 40 && redirect[0] == 0xC3 && redirect[1] == 0x28 && redirect[2] == 0x90 && redirect[3] == 0x01,
            "move-redirect: C3 28 90 01 / 40B");
        Check(Encoding.ASCII.GetString(redirect.AsSpan(4, 8)) == "10.1.2.3" && redirect[12] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(redirect.AsSpan(20, 2)) == 55901
            && BinaryPrimitives.ReadUInt16LittleEndian(redirect.AsSpan(22, 2)) == 21
            && redirect.AsSpan(24, 16).SequenceEqual(stamp),
            "move-redirect: [4..19] IP · [20..21] port · [22..23] code · [24..39] tick");
        byte[] redirectFail = JoinServerLinkProtocol.BuildMoveRedirect(null, 0, 0, default);
        Check(redirectFail.Length == 40 && redirectFail.AsSpan(4).ToArray().All(b => b == 0),
            "move-redirect: 失败支 = 同帧载荷全零（原生 memset 后发送）");

        // ---- 限流帧（8B C1 08 55 95 55 <code>）与结果帧（5B C1 05 90 00 <code>）----
        byte[] limited = JoinServerLinkProtocol.BuildMoveRateLimitedReply(20);
        Check(limited.Length == 8 && limited[0] == 0xC1 && limited[1] == 0x08 && limited[2] == 0x55
            && limited[3] == 0x95 && limited[4] == 55
            && BinaryPrimitives.ReadUInt16LittleEndian(limited.AsSpan(5, 2)) == 20,
            "move-rate-limited: C1 08 55 95 55 <serverCode> 00");
        Check(JoinServerLinkProtocol.BuildMoveResultReply(6) is [0xC1, 0x05, 0x90, 0x00, 0x06],
            "move-result: C1 05 90 00 <code>");

        // ---- C1 48 03（72B）换服应答解析（case 3 消费面）----
        var moveReply = new byte[72];
        moveReply[0] = 0xC1; moveReply[1] = 0x48; moveReply[2] = 0x03;
        BinaryPrimitives.WriteUInt16LittleEndian(moveReply.AsSpan(4, 2), 23061);
        Encoding.ASCII.GetBytes("linkacc").CopyTo(moveReply.AsSpan(6));
        BinaryPrimitives.WriteUInt64LittleEndian(moveReply.AsSpan(24, 8), 77);
        moveReply[43] = 1;
        BinaryPrimitives.WriteUInt64LittleEndian(moveReply.AsSpan(44, 8), 0x0000_0000_0015_0000UL); // 回显 qword，[46..47]=21（LE 第 3..4 字节）
        moveReply.AsSpan(52, 16).CopyTo(stamp);
        BinaryPrimitives.WriteUInt32LittleEndian(moveReply.AsSpan(68, 4), 12);
        Check(JoinServerLinkProtocol.TryParseMoveReply(moveReply, out JoinServerLinkProtocol.MoveReply mr)
            && mr.SessionIndex == 23061 && mr.Account == "linkacc" && mr.Identity == 77
            && mr.Status == 1 && mr.TargetServerCode == 21
            && mr.TickBlock.SequenceEqual(stamp) && mr.RetryAfterSeconds == 12,
            "move-reply: [4..5]/[6..16]/[24..31]/[43]/[46..47 目标服码]/[52..67 tick]/[68..71]");
        Check(!JoinServerLinkProtocol.TryParseMoveReply(moveReply[..71], out _)
            && !JoinServerLinkProtocol.TryParseMoveReply(reconnect, out _),
            "move-reply: 短帧/异头拒收");

        // ---- C1 58 04（88B）重连应答解析（case 4 消费面，[80..87] = AccountIndex）----
        var rcReply = new byte[88];
        rcReply[0] = 0xC1; rcReply[1] = 0x58; rcReply[2] = 0x04;
        BinaryPrimitives.WriteUInt16LittleEndian(rcReply.AsSpan(4, 2), 23061);
        Encoding.ASCII.GetBytes("linkacc").CopyTo(rcReply.AsSpan(6));
        rcReply[42] = 1; rcReply[43] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(rcReply.AsSpan(44, 2), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(rcReply.AsSpan(46, 2), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(rcReply.AsSpan(54, 2), 5);
        BinaryPrimitives.WriteUInt64LittleEndian(rcReply.AsSpan(80, 8), 77);
        Check(JoinServerLinkProtocol.TryParseReconnectReply(rcReply, out JoinServerLinkProtocol.ReconnectReply rr)
            && rr.SessionIndex == 23061 && rr.Account == "linkacc" && rr.Result == 1 && rr.BlocCode == 0
            && rr.LastServerCode == 20 && rr.Map == 3 && rr.AccountLevel == 5 && rr.AccountIndex == 77,
            "reconnect-reply: [42] result · [43] bloc · [44..45] last · [46..47] map · [54..55] level · [80..87] AccountIndex");
        Check(!JoinServerLinkProtocol.TryParseReconnectReply(rcReply[..87], out _),
            "reconnect-reply: 短帧拒收");

        return checks;
    }
}
