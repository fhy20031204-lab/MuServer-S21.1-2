using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Net.Sockets;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>
/// Independent, database-free coverage for the 0xE0 multi-GS delivery path.
/// The parent SelfTest.Run can call <see cref="Run"/> when ready to wire this batch in.
/// </summary>
internal static class SelfTestCrossServerGuild
{
    public static void Run()
    {
        VerifyOriginAwareBroadcast(0x31, GuildFrames.BuildDeleteFrame(new byte[40], 1, true),
            GuildFrames.BuildDeleteFrame(new byte[40], 1, false), 11);
        VerifyOriginAwareBroadcast(0x32, GuildFrames.BuildAddMemberFrame(new byte[40], 1, 0x1234, true),
            GuildFrames.BuildAddMemberFrame(new byte[40], 1, 0x1234, false), 11);
        VerifyOriginAwareBroadcast(0x33, GuildFrames.BuildDeleteMemberFrame(new byte[40], 1, true),
            GuildFrames.BuildDeleteMemberFrame(new byte[40], 1, false), 11);
        VerifyOriginAwareBroadcast(0xE1, GuildFrames.BuildMemberStatusFrame(new byte[40], 0, true),
            GuildFrames.BuildMemberStatusFrame(new byte[40], 0, false), 10);
        VerifyOriginAwareBroadcast(0xE2, GuildFrames.BuildGuildTypeFrame(new byte[40], 0, true),
            GuildFrames.BuildGuildTypeFrame(new byte[40], 0, false), 10);

        foreach (byte tag in new byte[] { 0x35, 0x37, 0x38, 0x50, 0x51 })
        {
            byte[] frame = new byte[24];
            frame[0] = 0x38;
            frame[7] = tag;
            VerifyBroadcast(tag, frame, null);
        }

        VerifyDirectOnly();
        SelfTestGuildSlots.Run();   // 2026-11-02：入会取值异常收敛 + 80 槽模型两条 P1 的回归例
        VerifyChatHandlerWireAsync().GetAwaiter().GetResult();
        VerifyNoticeHandlerWireAsync().GetAwaiter().GetResult();
        VerifyOp53SnapshotSequenceAsync().GetAwaiter().GetResult();
        VerifyCreateGuildPostSnapshotAsync().GetAwaiter().GetResult();
        VerifyRelationWriteFanoutAsync().GetAwaiter().GetResult();
        VerifySnapshotFallbackAsync().GetAwaiter().GetResult();
    }

    private static async Task VerifyRelationWriteFanoutAsync()
    {
        foreach (byte op in new byte[] { 229, 230, 235 })
        foreach (bool failWrite in new[] { false, true })
            await VerifyRelationCaseAsync(op, failWrite).ConfigureAwait(false);
    }

    private static async Task VerifyRelationCaseAsync(byte op, bool failWrite)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.RelationFanout", Guid.NewGuid().ToString("N")));
        var db = new CrossServerTestDb(call =>
        {
            if (call.Kind == "reader" && call.Sql.StartsWith("SELECT G_Name, G_Mark", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable(); for (int i = 0; i < 9; i++) t.Columns.Add("c" + i, i == 1 ? typeof(byte[]) : typeof(object));
                AddGuild("Member", 10, rival: op == 230 ? 20 : 0, union: op == 235 ? 20 : 0);
                AddGuild("Leader", 20, rival: op == 230 ? 10 : 0, union: op == 235 ? 20 : 0);
                return t;
                void AddGuild(string name, int number, int rival, int union)
                { var mark = new byte[32]; t.Rows.Add(name, mark, 0, name, "", number, 1, rival, union); }
            }
            if (call.Kind == "reader" && call.Sql.StartsWith("SELECT Name, G_Name, G_Level", StringComparison.OrdinalIgnoreCase))
            { var t = new DataTable(); t.Columns.Add("Name"); t.Columns.Add("G_Name"); t.Columns.Add("G_Level", typeof(int)); t.Columns.Add("G_Status", typeof(int)); return t; }
            if (call.Kind == "reader" && call.Sql.StartsWith("EXEC WZ_CS_CheckSiegeGuildList", StringComparison.OrdinalIgnoreCase))
            { var t = new DataTable(); t.Columns.Add("result", typeof(int)); return t; }
            if (call.Kind == "nonquery")
            {
                if (failWrite && call.Sql.StartsWith("UPDATE Guild", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("scripted relation write failure");
                return 1;
            }
            throw new InvalidOperationException($"unexpected op{op} SQL: {call.Kind} {call.Sql}");
        });
        using var source = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        using var recipient = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        int fanout = 0; byte? otherOrigin = null;
        var sentTags = new List<byte>();
        var handler = new CGuildE0Handler(log, db, new DataServerOptions { CaptureOnly = false }, null, new GuildRegistry(),
            async (others, requester, head, sub, tag, requesterId, ct) =>
            {
                fanout++; sentTags.Add(tag);
                Check(requesterId == source.Connection.Id && requester is not null, $"op{op}: requester and frame supplied");
                otherOrigin = others[10];
                await source.Connection.SendFrameAsDevsAsync(requester ?? others, head, sub, ct, tag7: tag).ConfigureAwait(false);
                await recipient.Connection.SendFrameAsDevsAsync(others, head, sub, ct, tag7: tag).ConfigureAwait(false);
            });

        byte[] req = new byte[op == 235 ? 0x1F : 0x18]; req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length); req[5] = 0xF9;
        if (op == 229)
        { req[7] = op; req[0x0E] = 2; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(0x10, 4), 10); BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(0x14, 4), 20); }
        else if (op == 230)
        { req[7] = op; req[0x0E] = 2; BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(0x10, 4), 10); }
        else
        { req[7] = op; req[6] = 1; "Leader"u8.CopyTo(req.AsSpan(0x0D)); "Member"u8.CopyTo(req.AsSpan(0x16)); }
        await handler.HandleAsync(req, source.Connection, timeout.Token).ConfigureAwait(false);

        // D-04（2026-11-04）：原版成功支的帧序是 **E7 快照×n → 416B E8 通知 → 结果帧**
        // （实测 build/ds-dyn-e1/20261103-112444-op230、…112542-op235、cap-20261103-111949-e5-fixed）。
        // 三支的本夹具形状：229 敌对 = E7(10)/E7(20)/E8/E5；230 停战 = E7(10)/E7(20)/E8/E6；
        // 235 除名 = E7(首领)/E8/EB。失败支零尾帧、只回结果帧。
        int length = op == 229 ? 48 : op == 230 ? 28 : 34;
        byte tagExpected = op == 229 ? (byte)0xE5 : op == 230 ? (byte)0xE6 : (byte)0xEB;
        // 结果帧之前的尾链（失败支没有尾链）
        byte[] expectTail = failWrite ? Array.Empty<byte>()
            : op == 235 ? new[] { (byte)0xE7, (byte)0xE8 }
                        : new[] { (byte)0xE7, (byte)0xE7, (byte)0xE8 };

        for (int i = 0; i < expectTail.Length; i++)
        {
            int frameLen = expectTail[i] == 0xE7 ? GuildFrames.GuildRelationSnapshotSize
                                               : GuildFrames.RelationNotificationSize;
            var fromSource = await source.ReadAsync(frameLen, timeout.Token).ConfigureAwait(false);
            Check(fromSource.Length == frameLen && fromSource[7] == expectTail[i] && fromSource[10] == 1,
                $"op{op} success: 第 {i + 1} 帧 = 0x{expectTail[i]:X2} {frameLen}B、请求槽 origin=1");
            if (expectTail[i] == 0xE8)
            {
                Check(fromSource[12] == 2
                      && BinaryPrimitives.ReadInt32LittleEndian(fromSource.AsSpan(16, 4)) == (op == 235 ? 20 : 10)
                      && BinaryPrimitives.ReadInt32LittleEndian(fromSource.AsSpan(20, 4)) == (op == 235 ? 10 : 20),
                    $"op{op}: E8 [12]=编号数 · [16]/[20]=两个公会号（实测帧同形）");
                Check(fromSource.AsSpan(24).IndexOfAnyExcept((byte)0) < 0,
                    $"op{op}: E8 [24..415] 原版从不赋值 ⇒ 本实现清零");
            }
            var fromOther = await recipient.ReadAsync(frameLen, timeout.Token).ConfigureAwait(false);
            Check(fromOther[7] == expectTail[i] && fromOther[10] == 0 && otherOrigin == 0,
                $"op{op} success: 第 {i + 1} 帧广播到另一槽且 origin=0");
        }

        var result = await source.ReadAsync(length, timeout.Token).ConfigureAwait(false);
        Check(result[7] == tagExpected && result[10] == 1, $"op{op}: 结果帧最后到、请求槽 origin=1");
        if (!failWrite)
        {
            Check(sentTags.Count == expectTail.Length + 1
                  && sentTags[..expectTail.Length].SequenceEqual(expectTail),
                $"op{op} success: 广播 tag 序列 = {string.Join(",", expectTail.Select(t => $"0x{t:X2}"))} + 结果帧");
            var fromOther = await recipient.ReadAsync(length, timeout.Token).ConfigureAwait(false);
            Check(fromOther[7] == tagExpected && fromOther[10] == 0,
                $"op{op} success: 结果帧广播到另一槽 origin=0");
            Check(sentTags[^1] == tagExpected, $"op{op} success: DEVS tag 序列末位是结果帧");
            Check(result[op == 235 ? 15 : 16] == 1, $"op{op} success: result confirms SQL writes applied");
        }
        else
        {
            Check(fanout == 0 && recipient.Client.Available == 0, $"op{op} failed SQL: requester-only response, no other-slot send");
            Check(result[op == 235 ? 15 : 16] == 0, $"op{op} failed SQL: response carries failure result");
            Check(db.Calls.Any(c => c.Kind == "nonquery"), $"op{op} failure case executed SQL write through production handler");
        }
    }

    private static async Task VerifyCreateGuildPostSnapshotAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.GuildCreate", Guid.NewGuid().ToString("N")));
        var db = new Gap26ScriptDb(call =>
        {
            if (call.Kind == "reader" && call.Sql.StartsWith("SELECT G_Name, G_Mark", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable(); for (int i = 0; i < 9; i++) t.Columns.Add("c" + i, i == 1 ? typeof(byte[]) : typeof(object)); return t;
            }
            if (call.Kind == "reader" && call.Sql.StartsWith("SELECT Name, G_Name, G_Level", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable(); t.Columns.Add("Name", typeof(string)); t.Columns.Add("G_Name", typeof(string)); t.Columns.Add("G_Level", typeof(byte)); t.Columns.Add("G_Status", typeof(byte)); return t;
            }
            if (call.Kind == "reader" && call.Sql.StartsWith("EXEC WZ_GuildCreate", StringComparison.OrdinalIgnoreCase))
            { var t = new DataTable(); t.Columns.Add("result", typeof(int)); t.Rows.Add(0); return t; }
            if (call.Kind == "reader" && call.Sql.StartsWith("SELECT Number FROM Guild", StringComparison.OrdinalIgnoreCase))
            { var t = new DataTable(); t.Columns.Add("Number", typeof(int)); t.Rows.Add(42); return t; }
            if (call.Kind == "nonquery") return 1;
            throw new InvalidOperationException("unexpected op48 create SQL: " + call.Sql);
        });
        var guilds = new GuildRegistry();
        using var source = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        using var recipient = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        var tags = new List<byte>(); int broadcasts = 0;
        var handler = new CGuildE0Handler(log, db, new DataServerOptions { CaptureOnly = false }, null, guilds,
            async (others, requester, head, sub, tag, requesterId, ct) =>
            {
                broadcasts++; tags.Add(tag); Check(requesterId == source.Connection.Id, "op48: fanout retains requester identity");
                await source.Connection.SendFrameAsDevsAsync(requester ?? others, head, sub, ct, tag7: tag).ConfigureAwait(false);
                await recipient.Connection.SendFrameAsDevsAsync(others, head, sub, ct, tag7: tag).ConfigureAwait(false);
            });
        byte[] request = new byte[0x41]; request[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1, 4), request.Length);
        request[5] = 0xF9; request[7] = 48; request[8] = 0xE0;
        "Guild"u8.CopyTo(request.AsSpan(10)); "Master"u8.CopyTo(request.AsSpan(0x13));
        await handler.HandleAsync(request, source.Connection, timeout.Token).ConfigureAwait(false);
        // The newly created record has Union=Rival=0 and the in-memory table has no
        // Number=0 guild. Native FUN_140044C60 returns on the missing relation lookup,
        // so only 0x36 and 0x35 follow the create response; it does not emit empty E7s.
        var sizes = new[] { 72, 110, 34 };
        foreach (int n in sizes) _ = await recipient.ReadAsync(n, timeout.Token).ConfigureAwait(false);
        var sourceCreate = await source.ReadAsync(72, timeout.Token).ConfigureAwait(false);
        var requesterSnapshot = await source.ReadAsync(110, timeout.Token).ConfigureAwait(false);
        var requesterMember = await source.ReadAsync(34, timeout.Token).ConfigureAwait(false);
        Check(broadcasts == 3 && tags.SequenceEqual(new byte[] { 0x30, 0x36, 0x35 }), "op48 CreateGuild handler emits 0x30 then native post-snapshot 0x36 and 0x35 without fabricated empty E7s");
        Check(sourceCreate[10] == 1 && sourceCreate[11] == 1 && requesterSnapshot[7] == 0x36 && requesterMember[7] == 0x35,
            $"op48: requester result/tags mismatch create={sourceCreate[10]}/{sourceCreate[11]} snap={requesterSnapshot[7]:X2} member={requesterMember[7]:X2}");
        Check(BinaryPrimitives.ReadInt32LittleEndian(requesterSnapshot.AsSpan(12,4)) == 42
              && System.Text.Encoding.GetEncoding("GBK").GetString(requesterSnapshot,16,9).TrimEnd('\0') == "Guild",
            "op48: snapshot carries created guild number/name");
        Check(requesterMember.AsSpan(19, 11).SequenceEqual(new byte[] { (byte)'M', (byte)'a', (byte)'s', (byte)'t', (byte)'e', (byte)'r', 0, 0, 0, 0, 0 }),
            "op48: 0x35 member-name slot [19..29] comes from request+19 master name");
        Check(source.Client.Available == 0, "op48: requester receives one frame per emitted post-snapshot broadcast");
    }

    private static async Task VerifySnapshotFallbackAsync()
    {
        // 全表加载故障时，单公会SQL兜底也必须取齐徽章/会长/分数，不能用关系查询的4列伪造全量状态。
        foreach (bool failMembers in new[] { false, true })
        {
            var db = new CrossServerTestDb(call =>
            {
                if (call.Sql.StartsWith("SELECT G_Name, G_Mark")) throw new InvalidOperationException("registry load failure");
                var row = new DataTable();
                if (call.Sql.StartsWith("SELECT G_Name, G_Level"))
                {
                    row.Columns.Add("Guild", typeof(string)); row.Columns.Add("Level", typeof(int)); row.Columns.Add("Status", typeof(int));
                    row.Rows.Add("Fallback", 99, 4);
                }
                else if (call.Sql.StartsWith("SELECT G_Name, Number"))
                {
                    for (int i = 0; i < 8; i++) row.Columns.Add("c" + i, typeof(object));
                    if (Equals(call.Values.Single(), "Fallback"))
                        row.Rows.Add("Fallback", 71, 0, 0, "Master", new byte[32], 9876, 3);
                }
                else if (call.Sql.StartsWith("SELECT Name, G_Status"))
                {
                    if (failMembers) throw new InvalidOperationException("member list query failure");
                    row.Columns.Add("Name", typeof(string)); row.Columns.Add("Status", typeof(int));
                    row.Rows.Add("Hero", 4);
                }
                else throw new InvalidOperationException("unexpected fallback SQL: " + call.Sql);
                return row;
            });
            using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.GuildFallback", Guid.NewGuid().ToString("N")));
            using var peer = await CrossServerTestPeer.OpenAsync(CancellationToken.None);
            var frames = new List<byte[]>();
            var handler = new CGuildE0Handler(log, db, new DataServerOptions { CaptureOnly = false }, null, new GuildRegistry(),
                (others, requester, head, sub, tag, id, token) => { frames.Add(others); return Task.CompletedTask; });
            var request = new byte[23];
            request[7] = 0x35;
            "Hero"u8.CopyTo(request.AsSpan(12));
            await handler.HandleAsync(request, peer.Connection, CancellationToken.None);
            if (failMembers)
                Check(frames.Count == 0 && !peer.Client.GetStream().DataAvailable, "failed member query suppresses empty snapshot");
            else
                Check(frames.Count == 2 && frames[0][7] == 0x36 && frames[1][7] == 0x35 &&
                      BinaryPrimitives.ReadInt32LittleEndian(frames[0].AsSpan(68, 4)) == 9876 && frames[0][72] == 3 &&
                      System.Text.Encoding.GetEncoding("GBK").GetString(frames[0], 25, 11).TrimEnd('\0') == "Master",
                    "single-row fallback retains full guild fields in the actual snapshot");
        }
    }

    private static async Task VerifyChatHandlerWireAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.GuildChat", Guid.NewGuid().ToString("N")));
        var db = new NoDbFactory();
        using var source = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        using var recipient = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        int callbackCount = 0;
        byte observedTag = 0;
        var handler = new CGuildE0Handler(log, db, new DataServerOptions { CaptureOnly = false },
            broadcast: null, new GuildRegistry(),
            taggedBroadcast: async (others, requester, head, sub, tag, requesterId, ct) =>
            {
                callbackCount++;
                observedTag = tag;
                Check(head == 0xE0 && sub == 0 && requesterId == source.Connection.Id,
                    $"guild chat {tag:X2}: handler passes DEVS identity and source connection");
                Check(requester is not null && others.AsSpan().SequenceEqual(requester),
                    $"guild chat {tag:X2}: same payload variant is supplied for every slot");
                await recipient.Connection.SendFrameAsDevsAsync(others, head, sub, ct, tag).ConfigureAwait(false);
            });

        foreach (byte tag in new byte[] { 0x50, 0x51 })
        {
            byte[] request = RelayRequest(tag);
            await handler.HandleAsync(request, source.Connection, timeout.Token).ConfigureAwait(false);
            byte[] frame = await recipient.ReadAsync(88, timeout.Token).ConfigureAwait(false);
            ServerConnection.VerifyFrame(frame, 0xE0, 0x00);
            Check(frame[7] == tag && observedTag == tag, $"guild chat {tag:X2}: opcode preserved on loopback wire");
            Check(frame.AsSpan(12, 75).SequenceEqual(request.AsSpan(12, 75)),
                $"guild chat {tag:X2}: bytes [12..86] are relayed exactly");
            Check(frame[87] == 0, $"guild chat {tag:X2}: original uninitialized tail stays zero");
            Check(source.Client.Available == 0, $"guild chat {tag:X2}: no duplicate direct reply to requester");
        }

        Check(callbackCount == 2, "guild chat: one captured broadcast callback per request");
        Check(db.CreateCount == 0, "guild chat 0x50/0x51: handler does not open the database");
    }

    private static async Task VerifyNoticeHandlerWireAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.GuildNotice", Guid.NewGuid().ToString("N")));
        var db = new CrossServerTestDb(call => call.Kind switch
        {
            "scalar" => 1,     // SELECT 1 FROM Guild WHERE G_Name=?
            "nonquery" => 1,   // UPDATE Guild SET G_Notice=? WHERE G_Name=?
            _ => throw new InvalidOperationException("unexpected test DB command: " + call.Kind),
        });
        using var source = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        using var recipient = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        int callbackCount = 0;
        var handler = new CGuildE0Handler(log, db, new DataServerOptions { CaptureOnly = false },
            broadcast: null, new GuildRegistry(),
            taggedBroadcast: async (others, requester, head, sub, tag, requesterId, ct) =>
            {
                callbackCount++;
                Check(tag == 0x38 && requesterId == source.Connection.Id,
                    "guild notice: tagged broadcaster receives opcode and source connection");
                Check(requester is not null && others.AsSpan().SequenceEqual(requester),
                    "guild notice: identical 79B notice frame is sent to every server slot");
                await recipient.Connection.SendFrameAsDevsAsync(others, head, sub, ct, tag).ConfigureAwait(false);
            });

        byte[] request = NoticeRequest();
        await handler.HandleAsync(request, source.Connection, timeout.Token).ConfigureAwait(false);
        byte[] frame = await recipient.ReadAsync(79, timeout.Token).ConfigureAwait(false);
        ServerConnection.VerifyFrame(frame, 0xE0, 0x00);
        Check(frame[7] == 0x38 && frame[6] == 0, "guild notice: exact DEVS head/sub/tag on wire");
        Check(frame.AsSpan(10, 69).SequenceEqual(request.AsSpan(10, 69)),
            "guild notice: payload [10..78] matches the 69B GS notice envelope");
        Check(callbackCount == 1 && source.Client.Available == 0,
            "guild notice: one broadcast path, with no extra direct requester reply");
        Check(db.Calls.Any(call => call.Kind == "nonquery" && call.Sql.Contains("UPDATE Guild SET G_Notice")),
            "guild notice: real handler executes the expected update through the scripted database");
    }

    private static byte[] RelayRequest(byte tag)
    {
        byte[] req = Enumerable.Range(0, 88).Select(i => (byte)(0x41 + i * 7)).ToArray();
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[6] = 0; req[7] = tag; req[8] = 0xE0; req[9] = 0;
        req[87] = 0xCC; // source stack tail is outside the copied [12..86] relay body
        return req;
    }

    private static byte[] NoticeRequest()
    {
        byte[] req = new byte[79];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[6] = 0; req[7] = 0x38; req[8] = 0xE0; req[9] = 0;
        "Guild"u8.CopyTo(req.AsSpan(10));
        for (int i = 19; i <= 78; i++) req[i] = (byte)(0x21 + (i % 70));
        return req;
    }

    private static async Task VerifyOp53SnapshotSequenceAsync()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.GuildSnapshot", Guid.NewGuid().ToString("N")));
        var db = new CrossServerTestDb(call =>
        {
            if (call.Kind == "nonquery" && call.Sql.StartsWith("UPDATE GuildMember SET G_Status", StringComparison.OrdinalIgnoreCase)) return 1;
            if (call.Kind != "reader") throw new InvalidOperationException("unexpected op53 DB operation: " + call.Kind);
            if (call.Sql.StartsWith("SELECT G_Name, G_Mark", StringComparison.OrdinalIgnoreCase))
            {
                var table = new DataTable();
                for (int i = 0; i < 9; i++) table.Columns.Add("c" + i, i == 1 ? typeof(byte[]) : typeof(object));
                AddGuild("龙门", 10, union: 20, rival: 30, type: 3, score: 501, master: "掌门");
                AddGuild("Union", 20, union: 20, rival: 0, type: 1, score: 10, master: "Lead");
                AddGuild("Rival", 30, union: 0, rival: 10, type: 2, score: 20, master: "Enemy");
                return table;

                void AddGuild(string name, int number, int union, int rival, int type, int score, string master)
                {
                    var mark = new byte[32]; mark[0] = (byte)number;
                    table.Rows.Add(name, mark, score, master, "", number, type, rival, union);
                }
            }
            if (call.Sql.StartsWith("SELECT Name, G_Name, G_Level, G_Status", StringComparison.OrdinalIgnoreCase))
            {
                var table = new DataTable();
                table.Columns.Add("Name", typeof(string)); table.Columns.Add("G_Name", typeof(string));
                table.Columns.Add("G_Level", typeof(byte)); table.Columns.Add("G_Status", typeof(byte));
                table.Rows.Add("小明", "龙门", (byte)99, (byte)4);
                table.Rows.Add("小华", "龙门", (byte)77, (byte)5);
                return table;
            }
            // 2026-10-31 D3：公会装载的等级投影腿（原版 FUN_140049F00 的两条查询，压成全表读）。
            if (call.Sql.StartsWith("SELECT Name, cLevel FROM Character", StringComparison.OrdinalIgnoreCase))
            {
                var table = new DataTable();
                table.Columns.Add("Name", typeof(string)); table.Columns.Add("cLevel", typeof(int));
                table.Rows.Add("小明", 100); table.Rows.Add("小华", 200);
                return table;
            }
            if (call.Sql.StartsWith("SELECT Name, MasterLevel FROM MasterSkillTree", StringComparison.OrdinalIgnoreCase))
            {
                var table = new DataTable();
                table.Columns.Add("Name", typeof(string)); table.Columns.Add("MasterLevel", typeof(int));
                table.Rows.Add("小明", 5);
                return table;
            }
            throw new InvalidOperationException("unexpected op53 reader SQL: " + call.Sql);
        });

        using var source = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        using var recipient = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
        var tags = new List<byte>();
        var registry = new GuildRegistry();
        var handler = new CGuildE0Handler(log, db, new DataServerOptions { CaptureOnly = false },
            broadcast: null, registry,
            taggedBroadcast: async (others, requester, head, sub, tag, requesterId, ct) =>
            {
                tags.Add(tag);
                Check(requesterId == source.Connection.Id && head == 0xE0 && sub == 0,
                    "op53: snapshot callback identifies requester and DEVS tag");
                Check(requester is not null, "op53: each fanout supplies an explicit requester-slot frame");
                await source.Connection.SendFrameAsDevsAsync(requester ?? others, head, sub, ct, tag).ConfigureAwait(false);
                await recipient.Connection.SendFrameAsDevsAsync(others, head, sub, ct, tag).ConfigureAwait(false);
            });

        byte[] request = new byte[23];
        request[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1, 4), request.Length);
        request[5] = 0xF9; request[7] = 0x35; request[8] = 0xE0;
        System.Text.Encoding.GetEncoding("GBK").GetBytes("小明").CopyTo(request, 12);
        await handler.HandleAsync(request, source.Connection, timeout.Token).ConfigureAwait(false);

        byte[] snapshot = await recipient.ReadAsync(124, timeout.Token).ConfigureAwait(false);
        byte[] union = await recipient.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        byte[] rival = await recipient.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        byte[] memberGuild = await recipient.ReadAsync(34, timeout.Token).ConfigureAwait(false);
        byte[] requesterSnapshot = await source.ReadAsync(124, timeout.Token).ConfigureAwait(false);
        byte[] requesterUnion = await source.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        byte[] requesterRival = await source.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        _ = await source.ReadAsync(34, timeout.Token).ConfigureAwait(false);
        Check(tags.SequenceEqual(new byte[] { 0x36, 0xE7, 0xE7, 0x35 }), "op53: original snapshot send order 36, union E7, rival E7, 35");
        // 同一次装载必须顺手把 0x28 浏览行尾 dword（原版公会记录 +0x84）发布出来：
        // 龙门 = ((cLevel 100 + Master 5) + (cLevel 200 + 无行 0)) / 2 = 152（向零截断）；无成员公会 ⇒ 0。
        Check(registry.Loaded, "op53: 等级投影失败不得打断公会装载（核心面必须 Loaded）");
        Check(CQueryManagerHandler.GuildExtraDword.TryGetValue("龙门", out uint tailLongmen) && tailLongmen == 152u,
            "op53: 装载后发布 龙门 +0x84 = 152");
        Check(CQueryManagerHandler.GuildExtraDword.TryGetValue("Union", out uint tailUnion) && tailUnion == 0u,
            "op53: 无成员公会发布 0（原版 0.0/0.0 截断）");
        foreach (string guildKey in new[] { "龙门", "Union", "Rival" })
            CQueryManagerHandler.GuildExtraDword.TryRemove(guildKey, out _);
        ServerConnection.VerifyFrame(snapshot, 0xE0, 0);
        Check(snapshot[7] == 0x36 && snapshot[10] == 0 && snapshot[11] == 0,
            "op53 0x36: original header padding remains zero for every destination");
        Check(BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(12, 4)) == 10
              && System.Text.Encoding.GetEncoding("GBK").GetString(snapshot, 16, 9).TrimEnd('\0') == "龙门"
              && snapshot[72] == 3 && snapshot[73] == 0 && snapshot[93] == 2,
            "op53 0x36: guild fields/count offsets and byte-sized type match pseudo");
        Check(System.Text.Encoding.GetEncoding("GBK").GetString(snapshot, 96, 11).TrimEnd('\0') == "小明"
              && snapshot[107] == 4 && BinaryPrimitives.ReadUInt16LittleEndian(snapshot.AsSpan(108, 2)) == 0xFFFF
              && System.Text.Encoding.GetEncoding("GBK").GetString(snapshot, 110, 11).TrimEnd('\0') == "小华"
              && snapshot[121] == 5 && BinaryPrimitives.ReadUInt16LittleEndian(snapshot.AsSpan(122, 2)) == 0xFFFF,
            "op53 0x36: rows use name@0/status@11/offline-map serverCode@12, never G_Level");
        ServerConnection.VerifyFrame(union, 0xE0, 0);
        ServerConnection.VerifyFrame(rival, 0xE0, 0);
        Check(union[7] == 0xE7 && union[10] == 0 && union[11] == 1 && union[12] == 2
              && BinaryPrimitives.ReadInt32LittleEndian(union.AsSpan(24, 4)) == 20
              && BinaryPrimitives.ReadInt32LittleEndian(union.AsSpan(28, 4)) == 20
              && BinaryPrimitives.ReadInt32LittleEndian(union.AsSpan(32, 4)) == 10,
            "op53 union E7: origin=0 at other GS, type=1, leader then member numbers");
        Check(requesterSnapshot[10] == 0 && requesterSnapshot[11] == 0
              && requesterUnion[10] == 1 && requesterRival[10] == 1,
            "op53 requester wire: 0x36 has no origin field and each E7 sets origin=1");
        Check(rival[7] == 0xE7 && rival[10] == 0 && rival[11] == 2 && rival[12] == 1
              && BinaryPrimitives.ReadInt32LittleEndian(rival.AsSpan(24, 4)) == 30
              && BinaryPrimitives.ReadInt32LittleEndian(rival.AsSpan(28, 4)) == 10,
            "op53 rival E7: origin=0, type=2, target record and back-reference number");
        Check(memberGuild[7] == 0x35 && memberGuild[32] == 0xFF,
            "op53 final member-guild response is sent through broadcast, with 16-bit map miss low byte");

        byte[] statusRequest = new byte[34];
        statusRequest[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(statusRequest.AsSpan(1, 4), statusRequest.Length);
        statusRequest[5] = 0xF9; statusRequest[7] = 0xE1; statusRequest[8] = 0xE0; statusRequest[13] = 9;
        System.Text.Encoding.GetEncoding("GBK").GetBytes("小明").CopyTo(statusRequest, 23);
        await handler.HandleAsync(statusRequest, source.Connection, timeout.Token).ConfigureAwait(false);
        byte[] statusReply = await recipient.ReadAsync(38, timeout.Token).ConfigureAwait(false);
        byte[] statusReplyRequester = await source.ReadAsync(38, timeout.Token).ConfigureAwait(false);
        Check(statusReply[7] == 0xE1 && statusReplyRequester[10] == 1 && statusReply[10] == 0
              && statusReply[15] == 1 && registry.TryGetMember("小明", out var updated)
              && updated.Status == 9, "op225: successful member status write updates the registry snapshot");

        await handler.HandleAsync(request, source.Connection, timeout.Token).ConfigureAwait(false);
        byte[] snapshotAfterStatus = await recipient.ReadAsync(124, timeout.Token).ConfigureAwait(false);
        _ = await recipient.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        _ = await recipient.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        _ = await recipient.ReadAsync(34, timeout.Token).ConfigureAwait(false);
        _ = await source.ReadAsync(124, timeout.Token).ConfigureAwait(false);
        _ = await source.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        _ = await source.ReadAsync(428, timeout.Token).ConfigureAwait(false);
        _ = await source.ReadAsync(34, timeout.Token).ConfigureAwait(false);
        Check(snapshotAfterStatus[107] == 9 && tags.SequenceEqual(new byte[] { 0x36, 0xE7, 0xE7, 0x35, 0xE1, 0x36, 0xE7, 0xE7, 0x35 }),
            "op53: follow-up snapshot reads synchronized status from the registry and preserves response ordering");
    }

    private sealed class NoDbFactory : IDbConnectionFactory
    {
        public int CreateCount { get; private set; }
        public string ConnectionString => "self-test://no-db";
        public bool IsAvailable => false;
        public IDbConnection Create() { CreateCount++; throw new InvalidOperationException("chat relay must not touch DB"); }
    }

    private static void VerifyOriginAwareBroadcast(byte tag, byte[] requester, byte[] others, int originOffset)
    {
        Check(requester.Length == others.Length && requester[7] == tag && others[7] == tag,
            $"guild {tag:X2}: requester/other frames keep their opcode and size");
        Check(requester[originOffset] == 1 && others[originOffset] == 0,
            $"guild {tag:X2}: origin byte is 1 for requester and 0 elsewhere");
        VerifyBroadcast(tag, others, requester);
    }

    private static void VerifyBroadcast(byte tag, byte[] others, byte[]? requester)
    {
        int broadcastCalls = 0;
        int directCalls = 0;
        byte[]? observedOthers = null;
        byte[]? observedRequester = null;
        byte observedHead = 0, observedSub = 0, observedTag = 0;
        int observedConnection = 0;

        CGuildE0Handler.DispatchGuildFrameAsync(others, requester, true, tag, 73,
            CancellationToken.None,
            (_, _) => { directCalls++; return Task.CompletedTask; },
            (fo, fr, head, sub, tag7, connectionId, _) =>
            {
                broadcastCalls++;
                observedOthers = fo; observedRequester = fr;
                observedHead = head; observedSub = sub; observedTag = tag7; observedConnection = connectionId;
                return Task.CompletedTask;
            }).GetAwaiter().GetResult();

        Check(broadcastCalls == 1 && directCalls == 0, $"guild {tag:X2}: broadcast path sends once and does not direct-reply");
        Check(ReferenceEquals(observedOthers, others) && ReferenceEquals(observedRequester, requester),
            $"guild {tag:X2}: both recipient variants reach the slot broadcaster");
        Check(observedHead == 0xE0 && observedSub == 0 && observedTag == tag && observedConnection == 73,
            $"guild {tag:X2}: tagged broadcast identity and requester connection are preserved");
    }

    private static void VerifyDirectOnly()
    {
        byte[] requester = [0x38, 0xF9];
        int directCalls = 0, broadcastCalls = 0;
        CGuildE0Handler.DispatchGuildFrameAsync(requester, null, false, 0x31, 73,
            CancellationToken.None,
            (frame, _) =>
            {
                directCalls++;
                Check(ReferenceEquals(frame, requester), "guild failed result: only requester frame is sent");
                return Task.CompletedTask;
            },
            (_, _, _, _, _, _, _) => { broadcastCalls++; return Task.CompletedTask; })
            .GetAwaiter().GetResult();
        Check(directCalls == 1 && broadcastCalls == 0,
            "guild failed result: direct requester reply is sent once without a broadcast");

        directCalls = 0;
        CGuildE0Handler.DispatchGuildFrameAsync(requester, null, true, 0x31, 73,
            CancellationToken.None,
            (frame, _) =>
            {
                directCalls++;
                Check(ReferenceEquals(frame, requester), "guild no-host fallback chooses requester frame");
                return Task.CompletedTask;
            }, taggedBroadcast: null).GetAwaiter().GetResult();
        Check(directCalls == 1, "guild no-host fallback sends one direct reply");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SELF-TEST FAILED: " + message);
    }
}
