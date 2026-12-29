using System.Buffers.Binary;
using System.Data;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>
/// 2026-11-02（第二轮）两个 P1 缺陷的回归例。只用脚本库 + 回环 TCP，不连真库。
///
/// <para><b>缺陷 ①「入会等级查询异常打断已落库入会」</b>
/// （总账 §3.1 首条）：原版 <c>sub_140048FF0</c> INSERT 成功 → 先落槽 → 再调 <c>sub_140049F00</c>，
/// 后者对 <c>SELECT cLevel …</c> 与 <c>SELECT MasterLevel …</c> **逐腿判成败**
/// （<c>sub_140061E40(...) != 0 &amp;&amp; SQLFetch != 100</c>），失败只丢该腿的值，
/// 函数末尾**无条件**调 <c>sub_14004A0D0</c> 重算，调用方照样 <c>return 1</c>。
/// 旧实现把两条查询裸放在 <c>db.Create()</c> 里且先查后落槽 ⇒ 任一异常冒到
/// <c>HeadDispatcher</c> 的 catch，结果是「库里有行、内存没入会、请求方连 36B 应答都收不到」。</para>
///
/// <para><b>缺陷 ②「槽位模型」</b>：原版成员是 80 个定长槽（记录 <c>+136</c> 起 20B×0x50），
/// 入会 <c>sub_140048FF0</c> 的落槽循环从 <c>i=1</c> 起、<c>i&gt;=0x50</c> 即返 4 ⇒ **只试 1..79，0 号槽专属会长**；
/// 而均值 <c>sub_14004A0D0</c> 遍历 **0..79**。旧实现按字典 <c>Count&gt;=80</c> 判容量，
/// 在「槽 0 空 + 1..79 满」时多放一人。</para>
/// </summary>
internal static class SelfTestGuildSlots
{
    public static void Run()
    {
        VerifyAddMemberSurvivesLevelQueryFailureAsync().GetAwaiter().GetResult();
        VerifyMemberSlotModelAsync().GetAwaiter().GetResult();
        VerifyLoadDropsMemberWhenSlotsFullAsync().GetAwaiter().GetResult();
        Console.WriteLine("GUILD SLOT/LEVEL-FAULT PASSED: 入会取值三支故障（cLevel / MasterLevel / 建连）后仍回 result=1"
                          + " 且库行/内存/均值/36B 帧/广播齐全；容量按 1..79 裁决、槽 0 专属会长、均值含槽 0、装载超编丢行");
    }

    // ------------------------------------------------------------------ 缺陷 ①

    /// <summary>
    /// 三支故障注入，逐支断言「SQL 已写、内存已入会、均值已发布、请求方 36B 回帧、其它 GS 广播」：
    /// <list type="number">
    ///   <item><c>SELECT cLevel …</c> 抛异常 ⇒ 该腿不累加（只剩 MasterLevel 30），结果仍是 1；</item>
    ///   <item><c>SELECT MasterLevel …</c> 抛异常 ⇒ 该腿不累加（只剩 cLevel 200），结果仍是 1；</item>
    ///   <item>INSERT 之后的**建连**失败 ⇒ 两腿都不加值（槽值 0），结果仍是 1。</item>
    /// </list>
    /// 三支都必须同时满足：<c>INSERT INTO GuildMember</c> 在脚本库留痕、<c>TryGetMember</c> 命中、
    /// <c>GuildExtraDword</c> 已重算、回帧 <c>[10]=1 / [11]=1</c>、对端 <c>[10]=1 / [11]=0</c>。
    /// </summary>
    private static async Task VerifyAddMemberSurvivesLevelQueryFailureAsync()
    {
        foreach (string failing in new[] { "cLevel", "MasterLevel", "connect" })
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.GuildSlots", Guid.NewGuid().ToString("N")));

            var scripted = GuildScript(failing);

            // 装载走原始脚本库（三支的装载都必须成功，否则走不到"已装载"的入会支）。
            var registry = new GuildRegistry();
            await registry.EnsureLoadedAsync(scripted, log, timeout.Token).ConfigureAwait(false);
            Check(registry.Loaded, $"[{failing}] 公会装载必须成功（LastError={registry.LastError}）");
            Check(CQueryManagerHandler.GuildExtraDword.TryGetValue("DS50G", out uint baseline) && baseline == 150u,
                $"[{failing}] 装载基线：会长 100+50=150（1 名成员 ⇒ 均值 150）");

            // "connect" 支：装载已用掉第 1 次 Create ⇒ 处理器里 INSERT 是第 1 次、等级取值是第 2 次，
            // 让第 2 次抛 ⇒ 精确复现"INSERT 成功后建连失败"。
            IDbConnectionFactory db = failing == "connect"
                ? new FailNthCreateDb(scripted, failAt: 2)
                : scripted;

            using var source = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
            using var recipient = await CrossServerTestPeer.OpenAsync(timeout.Token).ConfigureAwait(false);
            int fanout = 0;
            var handler = new CGuildE0Handler(log, db, new DataServerOptions { CaptureOnly = false },
                broadcast: null, registry,
                taggedBroadcast: async (others, requester, head, sub, tag, requesterId, ct) =>
                {
                    fanout++;
                    Check(tag == 0x32 && requesterId == source.Connection.Id && requester is not null,
                        $"[{failing}] op50: 广播回调拿到 tag/请求方身份");
                    await source.Connection.SendFrameAsDevsAsync(requester ?? others, head, sub, ct, tag7: tag).ConfigureAwait(false);
                    await recipient.Connection.SendFrameAsDevsAsync(others, head, sub, ct, tag7: tag).ConfigureAwait(false);
                });

            await handler.HandleAsync(AddMemberRequest("DS50G", "Rookie"), source.Connection, timeout.Token)
                .ConfigureAwait(false);

            byte[] requesterFrame = await source.ReadAsync(36, timeout.Token).ConfigureAwait(false);
            byte[] otherFrame = await recipient.ReadAsync(36, timeout.Token).ConfigureAwait(false);

            // 期望槽值：cLevel 腿失败 ⇒ 0+30；MasterLevel 腿失败 ⇒ 200+0；建连失败 ⇒ 0。
            int expectedSlot = failing switch { "cLevel" => 30, "MasterLevel" => 200, _ => 0 };
            int expectedAverage = (150 + expectedSlot) / 2;

            Check(scripted.Calls.Any(c => c.Kind == "nonquery"
                    && c.Sql.StartsWith("INSERT INTO GuildMember", StringComparison.OrdinalIgnoreCase)),
                $"[{failing}] INSERT 必须已经执行（原版先写库、再取值）");
            Check(registry.HasMember("Rookie"), $"[{failing}] 成员必须已进内存表（旧实现此处置 false）");
            Check(registry.TryGetMember("Rookie", out var stored) && stored.LevelSum == expectedSlot,
                $"[{failing}] 成员槽 LevelSum 期望 {expectedSlot}，实得 {(registry.TryGetMember("Rookie", out var s2) ? s2.LevelSum : -1)}");
            Check(CQueryManagerHandler.GuildExtraDword.TryGetValue("DS50G", out uint avg) && avg == (uint)expectedAverage,
                $"[{failing}] +0x84 均值期望 {expectedAverage}（会长 150 + 新成员 {expectedSlot}，2 名），实得 {avg}");
            Check(requesterFrame[10] == 1 && requesterFrame[11] == 1,
                $"[{failing}] 请求方 36B 回帧 [10]=1 / [11]=1，实得 {requesterFrame[10]}/{requesterFrame[11]}（旧实现这一帧根本发不出）");
            Check(otherFrame[10] == 1 && otherFrame[11] == 0,
                $"[{failing}] 其它 GS 槽收到广播 [10]=1 / [11]=0");
            Check(fanout == 1, $"[{failing}] 成功支只走一次 20 槽广播");

            CQueryManagerHandler.GuildExtraDword.TryRemove("DS50G", out _);
        }
    }

    /// <summary>
    /// 脚本库：装载期 9 列 Guild / 4 列 GuildMember / 两条全表等级投影，
    /// 入会期 INSERT + 两条按名等级查询（按 <paramref name="failing"/> 决定哪条腿抛）。
    /// </summary>
    private static CrossServerTestDb GuildScript(string failing) => new(call =>
    {
        if (call.Kind == "reader")
        {
            if (call.Sql.StartsWith("SELECT G_Name, G_Mark", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                for (int i = 0; i < 9; i++) t.Columns.Add("c" + i, i == 1 ? typeof(byte[]) : typeof(object));
                t.Rows.Add("DS50G", new byte[32], 0, "Boss", string.Empty, 55, 1, 0, 0);
                return t;
            }
            if (call.Sql.StartsWith("SELECT Name, G_Name, G_Level", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                t.Columns.Add("Name", typeof(string)); t.Columns.Add("G_Name", typeof(string));
                t.Columns.Add("G_Level", typeof(int)); t.Columns.Add("G_Status", typeof(int));
                t.Rows.Add("Boss", "DS50G", 1, 128);
                return t;
            }
            if (call.Sql.StartsWith("SELECT Name, cLevel", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                t.Columns.Add("Name", typeof(string)); t.Columns.Add("cLevel", typeof(int));
                t.Rows.Add("Boss", 100); t.Rows.Add("Rookie", 200);
                return t;
            }
            if (call.Sql.StartsWith("SELECT Name, MasterLevel", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                t.Columns.Add("Name", typeof(string)); t.Columns.Add("MasterLevel", typeof(int));
                t.Rows.Add("Boss", 50); t.Rows.Add("Rookie", 30);
                return t;
            }
            if (call.Sql.StartsWith("SELECT cLevel FROM Character WHERE", StringComparison.OrdinalIgnoreCase))
            {
                if (failing == "cLevel") throw new InvalidOperationException("scripted cLevel query failure");
                var t = new DataTable(); t.Columns.Add("cLevel", typeof(int)); t.Rows.Add(200);
                return t;
            }
            if (call.Sql.StartsWith("SELECT MasterLevel FROM MasterSkillTree WHERE", StringComparison.OrdinalIgnoreCase))
            {
                if (failing == "MasterLevel") throw new InvalidOperationException("scripted MasterLevel query failure");
                var t = new DataTable(); t.Columns.Add("MasterLevel", typeof(int)); t.Rows.Add(30);
                return t;
            }
        }
        if (call.Kind == "nonquery" && call.Sql.StartsWith("INSERT INTO GuildMember", StringComparison.OrdinalIgnoreCase))
            return 1;
        throw new InvalidOperationException($"[{failing}] unexpected guild SQL: {call.Kind} {call.Sql}");
    });

    /// <summary>op 0x32 请求帧（40B；[7]=0x32、[10..18]=公会名、[19..29]=成员名）。</summary>
    private static byte[] AddMemberRequest(string guild, string member)
    {
        byte[] req = new byte[40];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[7] = 0x32; req[8] = 0xE0;
        System.Text.Encoding.ASCII.GetBytes(guild).CopyTo(req, 10);
        System.Text.Encoding.ASCII.GetBytes(member).CopyTo(req, 19);
        return req;
    }

    // ------------------------------------------------------------------ 缺陷 ②

    /// <summary>
    /// 槽位裁决四条边界（纯内存、不连库 —— 原版这四条全在内存表内判决）：
    /// <list type="number">
    ///   <item>槽 0 有会长 + 1..79 满 ⇒ 第 81 人**拒绝**（原版 :84-85 返 4）；</item>
    ///   <item>删掉一名普通成员 ⇒ 腾出的槽可复用（原版整槽清零）；</item>
    ///   <item><b>槽 0 空</b> + 1..79 满 ⇒ **仍然拒绝** —— 旧实现按 <c>Count&gt;=80</c> 会误放，
    ///         这是本用例的核心回归钉；</item>
    ///   <item>会长在槽 0 时均值把会长算进去（原版 <c>sub_14004A0D0</c> 遍历 0..79）。</item>
    /// </list>
    /// </summary>
    private static Task VerifyMemberSlotModelAsync()
    {
        // ---- ① 槽 0 有会长 + 1..79 满 ⇒ 第 81 人拒绝 ----
        var reg = new GuildRegistry();
        var g = new GuildRecord { Name = "SlotA", Master = "Boss" };
        var boss = new GuildMemberRecord { Name = "Boss", GuildName = "SlotA", LevelSum = 100 };
        g.Slots[0] = boss;
        g.Members["Boss"] = boss;
        reg.AddGuild(g);

        for (int i = 1; i < GuildRegistry.MemberSlotCapacity; i++)
            Check(reg.AddMember("SlotA", new GuildMemberRecord { Name = $"M{i}", GuildName = "SlotA", LevelSum = 10 }),
                "槽 1..79 未满时必须能入会");

        Check(!reg.AddMember("SlotA", new GuildMemberRecord { Name = "Overflow", GuildName = "SlotA", LevelSum = 10 }),
            "槽 0 有会长 + 1..79 全满 ⇒ 必须拒绝（原版 sub_140048FF0 返回 4）");
        Check(!reg.HasMember("Overflow"), "被容量拒绝的成员不得进内存表（旧实现会记进去）");
        Check(reg.MembersForGuild("SlotA").Count == 80,
            $"满编公会成员数期望 80，实得 {reg.MembersForGuild("SlotA").Count}");

        // ---- ② 删一员即可复用该槽 ----
        reg.RemoveMember("M1");
        Check(reg.AddMember("SlotA", new GuildMemberRecord { Name = "Overflow", GuildName = "SlotA", LevelSum = 10 }),
            "删掉一名成员后腾出的槽必须可被下一次入会复用");
        Check(reg.MembersForGuild("SlotA").Count == 80, "补洞后成员数回到 80");

        // ---- ③ 槽 0 空 + 1..79 满 ⇒ 仍然拒绝（核心回归钉）----
        var reg2 = new GuildRegistry();
        reg2.AddGuild(new GuildRecord { Name = "SlotB", Master = "Ghost" });   // 会长没有 GuildMember 行 ⇒ 槽 0 空
        for (int i = 1; i < GuildRegistry.MemberSlotCapacity; i++)
            reg2.AddMember("SlotB", new GuildMemberRecord { Name = $"N{i}", GuildName = "SlotB", LevelSum = 10 });
        Check(reg2.MembersForGuild("SlotB").Count == 79, "槽 0 空时 1..79 只能是 79 人");
        Check(!reg2.AddMember("SlotB", new GuildMemberRecord { Name = "N80", GuildName = "SlotB", LevelSum = 10 }),
            "槽 0 空 + 1..79 满 ⇒ 原版仍返回 4；按 Members.Count>=80 判会误放（本断言即该缺陷的回归钉）");

        // ---- ④ 均值口径：槽 0（会长）计入、空槽不占分母 ----
        var reg3 = new GuildRegistry();
        var g3 = new GuildRecord { Name = "SlotC", Master = "Boss" };
        var boss3 = new GuildMemberRecord { Name = "Boss", GuildName = "SlotC", LevelSum = 400 };
        g3.Slots[0] = boss3;
        g3.Members["Boss"] = boss3;
        reg3.AddGuild(g3);
        reg3.RepublishAverage("SlotC");
        Check(CQueryManagerHandler.GuildExtraDword.TryGetValue("SlotC", out uint avgOne) && avgOne == 400u,
            "只有会长一人 ⇒ 均值就是他自己的值（槽 0 必须计入）");
        reg3.AddMember("SlotC", new GuildMemberRecord { Name = "B", GuildName = "SlotC", LevelSum = 100 });
        Check(CQueryManagerHandler.GuildExtraDword.TryGetValue("SlotC", out uint avgTwo) && avgTwo == 250u,
            $"(400+100)/2 = 250，实得 {avgTwo}");

        foreach (string key in new[] { "SlotA", "SlotB", "SlotC" })
            CQueryManagerHandler.GuildExtraDword.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 装载期落槽：原版 <c>sub_1400481E0</c>（:283-303）先判「成员名 == G_Master ⇒ 0 号槽」，
    /// 否则在 1..79 找空槽；80 槽都占满时该行**直接丢弃**（不进内存表、不参与按名查找）。
    /// 夹具给 81 条 GuildMember 行（会长 + 80 个普通成员），断言第 81 个被丢、槽序会长在最前。
    /// </summary>
    private static async Task VerifyLoadDropsMemberWhenSlotsFullAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.GuildSlots", Guid.NewGuid().ToString("N")));
        var db = new CrossServerTestDb(call =>
        {
            if (call.Kind != "reader") throw new InvalidOperationException("unexpected load write: " + call.Sql);
            if (call.Sql.StartsWith("SELECT G_Name, G_Mark", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                for (int i = 0; i < 9; i++) t.Columns.Add("c" + i, i == 1 ? typeof(byte[]) : typeof(object));
                t.Rows.Add("SlotLoad", new byte[32], 0, "Boss", string.Empty, 77, 1, 0, 0);
                return t;
            }
            if (call.Sql.StartsWith("SELECT Name, G_Name, G_Level", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                t.Columns.Add("Name", typeof(string)); t.Columns.Add("G_Name", typeof(string));
                t.Columns.Add("G_Level", typeof(int)); t.Columns.Add("G_Status", typeof(int));
                t.Rows.Add("Boss", "SlotLoad", 1, 128);
                for (int i = 1; i <= 80; i++) t.Rows.Add($"L{i}", "SlotLoad", 1, 0);   // 80 个普通成员 ⇒ 第 80 个应被丢
                return t;
            }
            if (call.Sql.StartsWith("SELECT Name, cLevel", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                t.Columns.Add("Name", typeof(string)); t.Columns.Add("cLevel", typeof(int));
                t.Rows.Add("Boss", 100);
                for (int i = 1; i <= 80; i++) t.Rows.Add($"L{i}", 10);
                return t;
            }
            if (call.Sql.StartsWith("SELECT Name, MasterLevel", StringComparison.OrdinalIgnoreCase))
            {
                var t = new DataTable();
                t.Columns.Add("Name", typeof(string)); t.Columns.Add("MasterLevel", typeof(int));
                t.Rows.Add("Boss", 50);
                return t;
            }
            throw new InvalidOperationException("unexpected load SQL: " + call.Sql);
        });

        var registry = new GuildRegistry();
        await registry.EnsureLoadedAsync(db, log, timeout.Token).ConfigureAwait(false);
        Check(registry.Loaded, $"装载必须成功（LastError={registry.LastError}）");

        Check(registry.HasMember("Boss") && registry.HasMember("L79"),
            "会长与 1..79 号槽的成员都必须在内存表内");
        Check(!registry.HasMember("L80"), "80 个普通成员只能占 1..79 ⇒ 第 80 个（L80）必须被丢弃（原版 LABEL_97）");

        var rows = registry.MembersForGuild("SlotLoad");
        Check(rows.Count == 80, $"槽序成员数期望 80，实得 {rows.Count}");
        Check(rows[0].Name == "Boss" && rows[0].Status == 128,
            $"0 号槽必须是会长（实得 {rows[0].Name}/{rows[0].Status}）");
        Check(rows[1].Name == "L1", $"1 号槽 = 第一个普通成员 L1，实得 {rows[1].Name}");

        // 均值：会长 100+50=150，L1..L79 各 10 ⇒ (150 + 790)/80 = 11.75 → 11。
        Check(CQueryManagerHandler.GuildExtraDword.TryGetValue("SlotLoad", out uint avg) && avg == 11u,
            $"装载发布的 +0x84 期望 11，实得 {avg}");

        CQueryManagerHandler.GuildExtraDword.TryRemove("SlotLoad", out _);
    }

    /// <summary>让第 N 次 <see cref="Create"/> 抛异常，用来精确命中"某条 SQL 之前的建连失败"。</summary>
    private sealed class FailNthCreateDb : IDbConnectionFactory
    {
        private readonly IDbConnectionFactory _inner;
        private readonly int _failAt;
        private int _creates;

        public FailNthCreateDb(IDbConnectionFactory inner, int failAt) { _inner = inner; _failAt = failAt; }

        public string ConnectionString => _inner.ConnectionString;
        public bool IsAvailable => true;

        public IDbConnection Create()
        {
            if (++_creates == _failAt) throw new InvalidOperationException("scripted connection failure");
            return _inner.Create();
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SELF-TEST FAILED: " + message);
    }
}