using System.Buffers.Binary;
using System.Data;
using System.Text;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

internal static class SelfTest
{
    public static void Run()
    {
        SelfTestAmsData.RunAsync().GetAwaiter().GetResult();
        VerifyLabyrinthRankingHandlerAsync().GetAwaiter().GetResult();
        VerifyBlockChatHandlerAsync().GetAwaiter().GetResult();
        VerifyRegistration();
        VerifyDevsRegistration();
        VerifyCensus();
        VerifyBattlePassFrame();
        VerifyBattlePassSchedule();
        VerifyWarehousePenalty();
        VerifyZeroEntryFamilyFrames();
        VerifyPentagramBindValues();
        VerifyLabyrinthRankingFrame();
        VerifyLabyrinthRankingRows();
        VerifyGbkWireText();
        VerifyMuunPeriodItems();
        VerifyLabyrinthQueryFrame();
        VerifyCharacterDeleteCompaction();
        VerifyMultiPostFrame();
        VerifyDeathRecordsFrame();
        VerifyHelperFrame();
        VerifyQuestExpFrame();
        VerifyArtifactScalar();
        VerifyOptionDataFrame();
        VerifyGensSubFrames();
        VerifySantaClausFrame();
        VerifyWildcardSplitPart2();
        VerifyItemDropLimit();
        VerifyLabyrinthSettlement();
        VerifyGuildFramesAndRegistry();
        SelfTestBatchA.Run();
        SelfTestBatchB.Run();
        SelfTestBatchR.Run();
        SelfTestBatchC.Run();
        SelfTestBatchS.Run();
        SelfTestBatchD.Run();
        SelfTestBatchU.Run();
        SelfTestBatchE.Run();
        SelfTestBatchT.Run();
        SelfTestBatchF.Run();
        SelfTestBatchV.Run();
        SelfTestBatchG.Run();
        SelfTestBatchH.Run();
        SelfTestBatchW.Run();
        SelfTestBatchX.Run();
        // ★ 2026-11-05 DS↔JS 共用名单口径收口：CMemScript 分词四条同形针（SelfTestBatchY.cs）。
        SelfTestBatchY.Run();
        SelfTestBatchI.Run();
        SelfTestBatchJ.Run();
        SelfTestBatchK.Run();
        SelfTestBatchL.Run();
        SelfTestBatchM.Run();
        SelfTestBatchN.Run();
        SelfTestBatchO.Run();
        SelfTestBatchP.Run();
        SelfTestBatchQ.Run();
        SelfTestGap26Requests.RunAsync().GetAwaiter().GetResult();
        SelfTestRuntime27.RunAsync().GetAwaiter().GetResult();
        Console.WriteLine(
            "SELF-TEST PASSED: C1 + DEVS registration parse (4-field ServerInfo family), head/sub observation law " +
            "(incl. 0xE0 opcode @[7]), census counting/snapshot/describe, BattlePass 0x90/02 field layout, " +
            "BattlePass schedule XML load + sticky season resolution, " +
            "warehouse penalty sub=0x40 arithmetic (rate×Money/100 unsigned + <1→0), " +
            "zero-entry family frames (0xE9 count@[27] + [12..15] echo + u32 length at 20 rows; " +
            "0x7C 2968B template: [36] has-row flag / [37..81] ShopName≤44 / [82] Status / [84..] 2880B slots + Items hex decode), " +
            "multi-post 0x22 read frame (320B: status@[16] / List1..5@[17+60i] hex-decoded), " +
            "death-records 0x18 read frame (20B + 60B×N, response code 0x17, echo@[12..15], count@[16..19]), " +
            "Gens sub-codes 0x11/00·03·04 (56B: [43]=result / [44]=Family / [48..51]=Rank / [52..55]=Contribution|Status; " +
            "0x03 rank-change ⇒ 24B 0x11/70 broadcast, no 56B), " +
            "0x0E/01 EventSantaClaus (48B: [43]=Status; same-day ⇒ keep, else reset), " +
            "wildcard-split part2 (0x11/01 48B + unconditional 24B 0x11/70; 0x11/30 write-only; " +
            "0x10/00 448B with 400B block at [43]; 0x10/53·81 input offsets; 0x0E/00 48B), " +
            "ItemDropLimit (sub_14004F680 XML parse: optional attrs default 0, one node per DropType; " +
            "sub_1400506C0 gate = SELECT/INSERT/UPDATE DropCount, MaxDrop<1 ⇒ block; " +
            "10s weekly reset by tm_wday+1; 0x07 blocked frame [78]=1), " +
            "Labyrinth 0x77 (0x77/00 88B + reward claim 44B 0x77/10 frames / GremoryCase>34 / RewardState=1; " +
            "0x77/09 no reply, dense ranks, promote rank1/2, demote rank5 floor 0, PlayType=1 no-op; " +
            "reward insert only Week=5/Type=3/Play=2), " +
            "guild 0xE0 (op48 72B: [10]=result/[11]=origin/[12..15]=Number + name@29; " +
            "op49 34B: [10]=result 1/2/3; op50 36B: result 0/1/3/4 + literal G_Status=0; " +
            "name validator rejects 0x20/0x22/0x27; in-memory registry add/remove/clear-relations), " +
            "2026-10-23 fixes (0x07 pet serial=ItemIndex@36; 0x0C/00+0x0C/30 split; " +
            "0x05/00+0x05/30+0x05/40 exact keys incl. warehouse Items/Money/pw write; " +
            "ReadStr short-buffer clamp; quest 0x10/41 per-entry isolation; " +
            "0x90/00·01·20·21, 0x23/00·30·31·32, 0x7C/00·01·02, 0xE9/00·01·02, " +
            "0x1A/00·01·02·30·31, 0xEC/00·01, 0xFE/01 exact keys, " +
            "0x80 siege write-side pre-SQL name gates (0x0A/0x0C/0x0D/0x11/0x12 + 0x10 share the " +
            "0x8500000000 mask over req[0x10..0x17], reject 0x20/0x22/0x27 before touching the DB), " +
            "guild 0xE0 relation writes op229/230/235 (both-side CheckSiegeGuildList gate -> 0x10, " +
            "48B/28B/34B replies, default opcode is a bare return), " +
            "serial no-row => no pet row, ItemDropLimit first-wins per DropType + ResetDone only on success, " +
            "0xEC/00 sends on DB failure too, " +
            "2026-10-29 DS39 (0x03 compaction guard reads destination slot + two minimal counterexamples; " +
            "0x77/08 SELECT TOP 5 * with column-name scan and missing-column degradation, " +
            "main-query failure still sends full 192B with [16]=1), " +
            "BattlePass 10s scheduler (strict active window, event 1 on season switch / event 2 once when idle, " +
            "BattlePassSchedule upsert) and the FeatureCatalog path/registration self-check).");
    }

    /// <summary>
    /// 第九十六轮：仓库罚金算式（head=0x05 / sub=0x40 消费支）——
    /// 原版 <c>sub_1400296E0</c> case5：新Money = (uint)(rate×Money)/100，&lt;1 归 0。
    /// 界值取四点 + 无符号回绕语义各一点（GS 侧来源 = Lua GDWareHouseReducePenaltyMoney 的 40B 帧）。
    /// </summary>
    /// <summary>
    /// ★ 2026-10-17：<c>0x77/00</c> 回帧 —— 原版 <c>sub_140053800</c> 是 **88B 定长**，
    /// 且与 <c>0x77/01</c> 是**两条不同的路**（`0x01` 只写不回包）。旧实现把两者合并成一条 upsert 并回了自造帧。
    /// </summary>
    private static void VerifyLabyrinthQueryFrame()
    {
        byte[] floor = new byte[41];
        floor[0] = 0xAA;
        floor[40] = 0xBB;

        byte[] frame = CLabyrinthHandler.BuildQueryFrame(
            requestEcho: 0x11223344,
            created: true,
            leagueScore: 1234567890123L,
            fristPlay: 3,
            floorFristPlay: floor,
            leagueType: 5,
            leagueGroup: 2);

        Assert(frame.Length == 88, "0x77/00: 定长 88B");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x00 && frame[8] == 0x77,
            "0x77/00: 头 38 / F9 / sub 00 / head 77");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 88, "0x77/00: [1..4] = 88");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12, 4)) == 0x11223344,
            "0x77/00: [12..15] = 请求 [32..35]");
        Assert(frame[16] == 1, "0x77/00: [16] = 新建标志（INSERT 支置 1）");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(24, 8)) == 1234567890123L,
            "0x77/00: [24..31] = LeagueScore i64");
        Assert(frame[32] == 1, "0x77/00: [32] = FristPlay != 0");
        Assert(frame[33] == 0xAA && frame[33 + 40] == 0xBB, "0x77/00: [33..73] = FloorFristPlay 41B");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(76, 4)) == 5, "0x77/00: [76..79] = LeagueType");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(80, 4)) == 2, "0x77/00: [80..83] = LeagueGroup");
        Assert(frame.AsSpan(84, 4).IndexOfAnyExcept((byte)0) < 0, "0x77/00: [84..87] 全 0");

        Assert(frame[16] == 1 && CLabyrinthHandler.BuildQueryFrame(0, false, 0, 0, new byte[41], 0, 1)[16] == 0,
            "0x77/00: [16] 随 created 翻转");
    }

    /// <summary>
    /// ★ 2026-10-29 DS39-A1：<c>0x03</c> 删角槽位压实的**守卫槽位**。
    /// 原版 <c>sub_140020B20</c> 的循环 <c>if (j_strlen(v43[k]) &gt;= 2)</c> 读**目的槽**现名；
    /// 旧实现读源槽 <c>gameIds[k+1]</c>（差一）⇒ 被删名后紧跟空槽时跳过搬运，幽灵槽留在原列。
    /// </summary>
    private static void VerifyCharacterDeleteCompaction()
    {
        long[] idx = Enumerable.Range(0, 10).Select(i => 100L + i).ToArray();

        // 反例 1（38 号册原文）：[0]="AA"(被删) [1]="" [2]="CC"
        //   原版：k=0 守卫 "AA" ⇒ GameID1 ← 槽1("")；k=1 目的槽空 ⇒ skip；k=2 守卫 "CC" ⇒ GameID3 ← 槽3。
        //   旧实现：k=0 守卫槽1("") ⇒ skip ⇒ GameID1 仍是 "AA"（幽灵）；k=1 守卫 "CC" ⇒ GameID2 ← "CC"（重名）。
        string[] ids = { "AA", "", "CC", "", "", "", "", "", "", "" };
        var plan = CCharacterDeleteHandler.PlanCompaction(ids, idx, 0);
        Assert(plan.Count == 2, $"0x03: 反例1 计划 2 条（实际 {plan.Count}）");
        Assert(plan[0] == (1, "", idx[1]), "0x03: 反例1 k=0 守卫读目的槽(AA) ⇒ GameID1 ← 空槽（清幽灵）");
        Assert(plan[1] == (3, ids[3], idx[3]), "0x03: 反例1 k=1 目的槽空 ⇒ skip；k=2 ⇒ GameID3 ← 槽3");
        Assert(!plan.Exists(u => u.Column == 2), "0x03: 反例1 不得出现 GameID2 ← CC（旧守卫读源槽的差一）");

        // 反例 2：hole 之后的非空槽仍按目的槽守卫继续搬（原版「hole 后连清」）：
        //   [0]="AA"(被删) [1]="BB" [2]="" [3]="DD" ⇒ k=0/1/3 搬，k=2 跳过
        ids = new[] { "AA", "BB", "", "DD", "", "", "", "", "", "" };
        plan = CCharacterDeleteHandler.PlanCompaction(ids, idx, 0);
        Assert(plan.Select(u => u.Column).SequenceEqual(new[] { 1, 2, 4 }),
            "0x03: 反例2 列序 = 1,2,4（k=2 目的槽空跳过，k=3 仍清 GameID4）");
        Assert(plan[0].Name == "BB" && plan[1].Name == "" && plan[2].Name == "",
            "0x03: 反例2 搬运值 BB → GameID1 / '' → GameID2 / '' → GameID4");

        Assert(CCharacterDeleteHandler.PlanCompaction(ids, idx, 9).Count == 0,
            "0x03: 删末槽(at=9) ⇒ 循环域空，只剩调用侧 GameID10=NULL/-1");
        Assert(CCharacterDeleteHandler.PlanCompaction(ids, idx, -1).Count == 0,
            "0x03: 名字不在槽表(at=-1) ⇒ 不搬运");
    }

    /// <summary>
    /// ★ 2026-10-17：<c>0x27/01</c>（Muun 周期道具）的输入数组与回帧 —— 原版 <c>sub_14005BA10</c>：
    /// <c>count=req[32]</c> · item 基址 <c>req[40]</c> · <c>kind@40+8i</c> · <c>serial@44+8i</c>；
    /// 回帧行 <b>从 [40] 起、步长 12</b>。旧实现从 <c>req[32+8i]</c> 读 dword、行从 8 起步长 8。
    /// </summary>
    private static void VerifyMuunPeriodItems()
    {
        byte[] packet = new byte[56];
        packet[32] = 2;                       // count
        packet[40] = 0x11;                    // item 0 kind
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(44, 4), 1234);   // item 0 serial
        packet[48] = 0x22;                    // item 1 kind
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(52, 4), 5678);   // item 1 serial

        var items = CMuunSystemHandler.ParseItems(packet);
        Assert(items.Count == 2, "0x27/01: count=req[32]=2");
        Assert(items[0].Kind == 0x11 && items[0].Serial == 1234,
            "0x27/01: item0 = kind@40 / serial@44（旧实现取 32+0 ⇒ 读到 count 之后那 4 字节）");
        Assert(items[1].Kind == 0x22 && items[1].Serial == 5678, "0x27/01: item1 步长 8");

        var rows = new List<(byte Kind, int Serial, int Time)>
        {
            (0x11, 1234, 99),
            (0x22, 5678, 0),
        };
        byte[] frame = CMuunSystemHandler.BuildFrame(rows);
        Assert(frame.Length == 40 + 24, "0x27/01: 帧长 = 40 + 12n（旧实现 8 + 8n）");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x01 && frame[8] == 0x27,
            "0x27/01: 头 38 / F9 / sub 01 / head 27");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == frame.Length, "0x27/01: [1..4] = 帧长");
        Assert(frame[40] == 0x11, "0x27/01: 首行 kind 在 [40]（旧实现行从 [8] 起）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(44, 4)) == 1234, "0x27/01: 首行 serial i32@+4");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(48, 4)) == 99, "0x27/01: 首行 time i32@+8");
        Assert(frame[52] == 0x22 && BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(56, 4)) == 5678,
            "0x27/01: 第二行自 [52] 起（步长 12）");
    }

    /// <summary>
    /// ★ 2026-10-17：<c>0x77/08</c>（迷宫排行）回帧 —— 原版 <c>sub_140053F60</c> 是 **192B 定长**，
    /// 5 条 × 32B 记录 + 尾巴 1B LeagueElement；旧实现自己造了 88B，**差 102 字节且字段全错**。
    /// </summary>
    private static void VerifyLabyrinthRankingFrame()
    {
        byte[] request = new byte[48];
        for (int i = 0; i < request.Length; i++) request[i] = (byte)(0x10 + i);

        var rows = new List<(string Name, long Score, int Class)>
        {
            ("Alice", 900, 2),
            ("Bob",   900, 1),     // 同分 ⇒ 名次不递增
            ("Carol", 700, 0),     // 分数变 ⇒ 名次 2
            ("Dave",  0,   3),     // 分数 < 1 ⇒ 名次 0
        };

        byte[] frame = CLabyrinthHandler.BuildRankingFrame(request, rows, 7, queryFailed: false);
        Assert(frame.Length == 192, "0x77/08: 定长 192B（旧实现 88B）");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x08 && frame[8] == 0x77,
            "0x77/08: 头 38 / F9 / sub 08 / head 77");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 192, "0x77/08: [1..4] = 192");
        Assert(frame.AsSpan(12, 4).SequenceEqual(request.AsSpan(32, 4)), "0x77/08: [12..15] = 请求 [32..35] 回显");
        Assert(frame[16] == 0, "0x77/08: 成功支 [16]=0（原版 v27 只在主查询失败支置 1）");
        Assert(frame[17] == 32, "0x77/08: [17]=0x20 记录步长（NativeAB 零/2/5 行三种数据下原版恒 0x20；旧实现漏写）");

        Assert(frame.AsSpan(24, 5).SequenceEqual(Encoding.Default.GetBytes("Alice")), "0x77/08: 记录 0 名自 [24]");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(24 + 16, 8)) == 900, "0x77/08: 记录 0 分 i64@+16");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(24 + 24, 2)) == 1, "0x77/08: 记录 0 名次 = 1");
        Assert(frame[24 + 26] == 2, "0x77/08: 记录 0 Class = 2");

        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(56 + 24, 2)) == 1,
            "0x77/08: 记录 1 同分 ⇒ 名次仍 1（原版 `if (*(qword)prev != v16) v17 = ++v61`）");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(88 + 24, 2)) == 2,
            "0x77/08: 记录 2 分数变 ⇒ 名次 2");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(120 + 24, 2)) == 0,
            "0x77/08: 记录 3 分数 < 1 ⇒ 名次 0");

        Assert(frame[184] == 7, "0x77/08: [184] = LeagueElement");
        Assert(frame.AsSpan(185, 7).IndexOfAnyExcept((byte)0) < 0, "0x77/08: [185..191] 全 0");

        // ★ DS41-A1：原版 strncpy_s 拷 DB 的 ANSI(GBK) 字节；net8 的 Encoding.Default 是 UTF-8，
        //   中文名会写成 E6 B5 8B E8 AF 95 这类前缀（10B 内只能塞 3 个汉字）⇒ 客户端乱码。
        var gbkRows = new List<(string Name, long Score, int Class)> { ("测试", 5, 0) };
        byte[] gbkFrame = CLabyrinthHandler.BuildRankingFrame(new byte[44], gbkRows, 0, queryFailed: false);
        Assert(gbkFrame.AsSpan(24, 4).SequenceEqual(new byte[] { 0xB2, 0xE2, 0xCA, 0xD4 }),
            "0x77/08: 中文名按 GBK 落帧（B2 E2 CA D4），不是 UTF-8（DS41-A1）");

        // ★ 2026-10-29 DS39-C2：原版 v58 的三态区分（命中/缺列/查询失败）由 ResolveLeagueElement 的
        //   五条断言承重；不再用 `BuildRankingFrame(…, element)` 的纯 cast（element<0?0xFF:element）充数。
        //   缺列 ⇒ -1 只在整链路（ResolveLeagueElement → 帧）上断言。
        Assert(CLabyrinthHandler.ResolveLeagueElement(StateRow("LeagueElement", 7)) == 7,
            "0x77/08: 列命中 ⇒ 取列值");
        Assert(CLabyrinthHandler.ResolveLeagueElement(StateRow("leagueelement", 4)) == 4,
            "0x77/08: 列名大小写不敏感（原版 stricmp 扫列名）");
        Assert(CLabyrinthHandler.ResolveLeagueElement(StateRow("LeagueElement", DBNull.Value)) == 0,
            "0x77/08: 列为 SQL NULL ⇒ 0（原版 atoi 空串），不是 0xFF");
        Assert(CLabyrinthHandler.ResolveLeagueElement(StateRow("LeagueState", 9)) == -1,
            "0x77/08: 整表扫不到 LeagueElement 列 ⇒ -1（原版 v12 初值）");
        Assert(CLabyrinthHandler.ResolveLeagueElement(StateRow("LeagueElement", 7, extraFirst: "Year")) == 7,
            "0x77/08: 前置无关列不影响扫描（原版 SELECT * 全列扫）");

        int missing = CLabyrinthHandler.ResolveLeagueElement(StateRow("LeagueState", 9));
        Assert(CLabyrinthHandler.BuildRankingFrame(request, rows, missing, queryFailed: false)[184] == 0xFF,
            "0x77/08: 缺列（Resolve 返回 -1）⇒ 帧 [184]=0xFF");

        // ★ 2026-10-29 DS39-A2：主查询失败 ⇒ 原版仍发满 192B（else 支 v27=1 + sub_1400772F0(...,n192)），
        //   旧实现落外层 catch 只 Warn，整帧不发。
        byte[] failed = CLabyrinthHandler.BuildRankingFrame(
            request, Array.Empty<(string Name, long Score, int Class)>(), 0, queryFailed: true);
        Assert(failed.Length == 192 && failed[16] == 1,
            "0x77/08: 主查询失败 ⇒ [16]=1 且仍发满 192B");
        Assert(failed.AsSpan(12, 4).SequenceEqual(request.AsSpan(32, 4)), "0x77/08: 失败支也回显 [12..15]");
        Assert(failed.AsSpan(24, 160).IndexOfAnyExcept((byte)0) < 0,
            "0x77/08: 失败支 5×32B 记录区全 0（原版 v28..v57 入口清零）");
    }

    /// <summary>
    /// ★ 2026-10-29 DS39-A2：<c>0x77/08</c> 行读取改回原版 <c>SELECT TOP 5 *</c> + 按列名扫
    /// （<c>stricmp("Name"/"LeagueScore"/"Class")</c>）。缺列时原版降级：Name ⇒ 空、LeagueScore ⇒ -1、
    /// Class ⇒ -1（帧内 0xFF）；显式列名会让缺列抛异常，落进失败支而丢行。
    /// </summary>
    private static void VerifyLabyrinthRankingRows()
    {
        var rows = CLabyrinthHandler.ReadRankingRows(RankTable(
            new[] { "class", "LEAGUESCORE", "Name" },
            new object?[] { 2, 900, "Alice" }));
        Assert(rows.Count == 1 && rows[0].Name == "Alice" && rows[0].Score == 900 && rows[0].Class == 2,
            "0x77/08: 按列名扫 —— 列序打乱 + 大小写不敏感仍取对（原版逐列 stricmp）");

        rows = CLabyrinthHandler.ReadRankingRows(RankTable(
            new[] { "Name", "LeagueScore" },
            new object?[] { "Bob", 700 }));
        Assert(rows[0].Class == -1, "0x77/08: 缺 Class 列 ⇒ -1（原版 LABEL_26: v21 = -1）");
        byte[] frame = CLabyrinthHandler.BuildRankingFrame(new byte[44], rows, 0, queryFailed: false);
        Assert(frame[24 + 26] == 0xFF, "0x77/08: 缺 Class 列 ⇒ 记录 +26 = 0xFF");

        // 列存在但值特殊：NULL ⇒ atoi("")=0（不是缺列的 0xFF）；负数按 char 低 8 位（-2 ⇒ FE）。
        rows = CLabyrinthHandler.ReadRankingRows(RankTable(
            new[] { "Name", "Class" },
            new object?[] { "Bob", null }));
        Assert(rows[0].Class == 0, "0x77/08: Class 列 SQL NULL ⇒ 0（原版 atoi 空串），与缺列 -1 分档");
        rows = CLabyrinthHandler.ReadRankingRows(RankTable(
            new[] { "Name", "Class" },
            new object?[] { "Bob", -2 }));
        frame = CLabyrinthHandler.BuildRankingFrame(new byte[44], rows, 0, queryFailed: false);
        Assert(frame[24 + 26] == 0xFE, "0x77/08: Class=-2 ⇒ 记录 +26 = 0xFE（原版 char 赋值低 8 位）");

        rows = CLabyrinthHandler.ReadRankingRows(RankTable(
            new[] { "Name", "Class" },
            new object?[] { "Bob", 2 }));
        Assert(rows[0].Score == -1, "0x77/08: 缺 LeagueScore 列 ⇒ -1（原版 LABEL_12: v16 = -1）");
        frame = CLabyrinthHandler.BuildRankingFrame(new byte[44], rows, 0, queryFailed: false);
        Assert(BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(24 + 16, 8)) == -1
               && BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(24 + 24, 2)) == 0,
            "0x77/08: 缺 LeagueScore ⇒ 记录分 i64=-1、名次 0（分数 < 1）");

        rows = CLabyrinthHandler.ReadRankingRows(RankTable(
            new[] { "LeagueScore", "Class" },
            new object?[] { 900, 2 }));
        Assert(rows[0].Name == "", "0x77/08: 缺 Name 列 ⇒ 空名（原版缓冲零填充）");

        rows = CLabyrinthHandler.ReadRankingRows(RankTable(
            new[] { "Name", "LeagueScore", "Class" },
            new object?[] { "A", 5, 0 }, new object?[] { "B", 4, 0 }, new object?[] { "C", 3, 0 },
            new object?[] { "D", 2, 0 }, new object?[] { "E", 1, 0 }, new object?[] { "F", 0, 0 }));
        Assert(rows.Count == 5, "0x77/08: TOP 5 上限 —— 第 6 行不得读入");
    }

    /// <summary>
    /// ★ DS41-A1：写帧文本一律按 ANSI(GBK) 取字节。net8 的 `Encoding.Default` 是 UTF-8、`Encoding.ASCII`
    /// 会把非 ASCII 写成 '?'，两者都不等于原版 `strncpy` 直接拷 DB 字节。
    /// </summary>
    private static void VerifyGbkWireText()
    {
        var guild = new DataTable();
        guild.Columns.Add("G", typeof(object));
        guild.Rows.Add("测试");
        using (var reader = guild.CreateDataReader())
        {
            reader.Read();
            var rec = new byte[16];
            CSiegeListHandlerBase.WriteStr8(rec, 0, reader, "G");
            Assert(rec.AsSpan(0, 4).SequenceEqual(new byte[] { 0xB2, 0xE2, 0xCA, 0xD4 }),
                "0x83/0x85/0x88: 中文公会名按 GBK 落帧（ASCII 会写 '?'）");
            Assert(rec.AsSpan(4, 12).IndexOfAnyExcept((byte)0) < 0, "0x83/0x85/0x88: 8B 槽其余保持 0");
        }

        var names = new DataTable();
        names.Columns.Add("mUserName1", typeof(object));
        names.Rows.Add("测试");
        using (var reader = names.CreateDataReader())
        {
            reader.Read();
            var row = new byte[40];
            CDevilSquareFinalHandler.CopyName10(reader, "mUserName1", row, 0);
            Assert(row.AsSpan(0, 4).SequenceEqual(new byte[] { 0xB2, 0xE2, 0xCA, 0xD4 }),
                "0xFC/05: 中文角色名按 GBK 落帧（ASCII 会写 '?'）");
        }
    }

    /// <summary>造 <c>T_LabyrinthLeague</c> 形状的 <see cref="IDataReader"/>（游标在首行之前）。</summary>
    private static IDataReader RankTable(string[] columns, params object?[][] rows)
    {
        var table = new DataTable { TableName = "T_LabyrinthLeague" };
        foreach (string column in columns) table.Columns.Add(column, typeof(object));
        foreach (object?[] cells in rows) table.Rows.Add(cells);
        return table.CreateDataReader();
    }

    /// <summary>
    /// ★ 2026-10-29 DS39-A2（handler 层）：建连/主查询失败都必须**发满 192B 且 [16]=1**
    /// （旧实现落外层 catch 只 Warn，整帧不发）；成功支必须走 <c>SELECT TOP 5 *</c> 列名扫描；
    /// 状态表失败 ≠ 主查询失败，不得置 [16]、不得丢行。
    /// </summary>
    private static async Task VerifyLabyrinthRankingHandlerAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "MuServer.LabyrinthTests", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(root);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var options = new DataServerOptions { CaptureOnly = false };

        byte[] request = new byte[48];
        request[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1, 4), request.Length);
        request[5] = 0xF9; request[6] = 0x08; request[8] = 0x77;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(32, 4), 0x11223344);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(36, 4), 3);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(40, 4), 2);

        foreach (IDbConnectionFactory db in new IDbConnectionFactory[]
        {
            new NullDbConnectionFactory(),
            new CrossServerTestDb(_ => throw new InvalidOperationException("injected ranking failure"))
        })
        {
            using var peer = await CrossServerTestPeer.OpenAsync(deadline.Token);
            await new CLabyrinthHandler(0x08, log, db, options).HandleAsync(request, peer.Connection, deadline.Token);
            byte[] frame = await peer.ReadAsync(192, deadline.Token);
            Assert(frame[0] == 0x38 && BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 192 && frame[16] == 1,
                "0x77/08 handler: 建连/主查询失败 ⇒ 仍发满 192B 且 [16]=1（旧实现一帧不发）");
            Assert(frame[6] == 0x08 && frame[8] == 0x77 && frame.AsSpan(12, 4).SequenceEqual(request.AsSpan(32, 4)),
                "0x77/08 handler: 失败支帧头与回显完整");
        }

        var dbOk = new CrossServerTestDb(call =>
            call.Sql.Contains("T_LabyrinthLeagueState", StringComparison.Ordinal)
                ? RankTable(new[] { "LeagueElement" }, new object?[] { -2 })
                : RankTable(new[] { "Name", "LeagueScore", "Class" },
                    new object?[] { "Alice", 900L, 2 }, new object?[] { "Bob", 800L, 1 }));
        using (var peer = await CrossServerTestPeer.OpenAsync(deadline.Token))
        {
            await new CLabyrinthHandler(0x08, log, dbOk, options).HandleAsync(request, peer.Connection, deadline.Token);
            byte[] frame = await peer.ReadAsync(192, deadline.Token);
            Assert(frame[16] == 0, "0x77/08 handler: 成功支 [16]=0");
            Assert(frame.AsSpan(24, 5).SequenceEqual(Encoding.Default.GetBytes("Alice"))
                   && BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(40, 8)) == 900
                   && BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(48, 2)) == 1,
                "0x77/08 handler: 行0 = Alice / 900 / 名次 1");
            Assert(frame[184] == 0xFE, "0x77/08 handler: DB LeagueElement=-2 => [184]=FE（原版低8位）");
            Assert(dbOk.Calls.Count(c => c.Sql.Contains("SELECT TOP 5 *", StringComparison.Ordinal)) == 1,
                "0x77/08 handler: 主查询走 SELECT TOP 5 *（DS39-A2）");
        }

        var dbStateFail = new CrossServerTestDb(call =>
            call.Sql.Contains("T_LabyrinthLeagueState", StringComparison.Ordinal)
                ? throw new InvalidOperationException("injected state failure")
                : RankTable(new[] { "Name", "LeagueScore", "Class" }, new object?[] { "Alice", 900L, 2 }));
        using (var peer = await CrossServerTestPeer.OpenAsync(deadline.Token))
        {
            await new CLabyrinthHandler(0x08, log, dbStateFail, options).HandleAsync(request, peer.Connection, deadline.Token);
            byte[] frame = await peer.ReadAsync(192, deadline.Token);
            Assert(frame[16] == 0 && frame[184] == 0 && frame.AsSpan(24, 5).SequenceEqual(Encoding.Default.GetBytes("Alice")),
                "0x77/08 handler: 状态表失败 ⇒ [16]=0、[184]=0（惯例）、行不丢");
        }
    }

    private static async Task VerifyBlockChatHandlerAsync()
    {
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "MuServer.BlockChatTests", Guid.NewGuid().ToString("N")));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var options = new DataServerOptions { CaptureOnly = false };
        byte[] request = new byte[40];
        request[0] = 0x38; request[5] = 0xF9; request[8] = 0xE9;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1), request.Length);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(12), 0x12345678);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(32), 12345);
        foreach (int count in new[] { 0, 2, 20, 21, -1, -2, -3 })
        {
            var table = new DataTable();
            // -3 覆盖缺列降级；其余用倒序列测试按列名取值。
            table.Columns.Add("Other", typeof(int));
            if (count != -3) { table.Columns.Add("bLoCkNaMe", typeof(string)); table.Columns.Add("BLOCKINDEX", typeof(int)); }
            for (int i = 0; i < Math.Max(count, count == -3 ? 1 : 0); i++)
                table.Rows.Add(count == -3 ? new object[] { 99 } : new object[] { 99, "Blocked" + i, i });
            var scripted = new CrossServerTestDb(_ => count == -1
                ? throw new InvalidOperationException("injected query failure") : table);
            IDbConnectionFactory db = count == -2 ? new NullDbConnectionFactory() : scripted;
            using var peer = await CrossServerTestPeer.OpenAsync(deadline.Token);
            await new CBlockChatHandler(0, log, db, options).HandleAsync(request, peer.Connection, deadline.Token);
            int expectedCount = count == -3 ? 1 : Math.Clamp(count, 0, 20);
            byte[] frame = await peer.ReadAsync(28 + 12 * expectedCount, deadline.Token);
            Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1)) == frame.Length
                && frame[27] == expectedCount && frame[6] == 0 && frame[8] == 0xE9
                && frame.AsSpan(12, 4).SequenceEqual(request.AsSpan(12, 4)),
                $"E9 handler: count={count}, 28+12n/u32/count@27/echo（失败仍回28B）");
            if (count > 0)
                Assert(frame[28] == 0 && frame.AsSpan(29, 8).SequenceEqual(Encoding.ASCII.GetBytes("Blocked0")),
                    "E9 handler: 列重排/大小写仍读到 BlockIndex 和 BlockName");
            if (count == -3)
                Assert(frame[28] == 0xFF && frame.AsSpan(29, 11).IndexOfAnyExcept((byte)0) < 0,
                    "E9 handler: 缺列 => index FF/空名");
            if (count >= 0)
                Assert(scripted.Calls.Single().Sql == "SELECT * FROM BlockChat WHERE CharacterIndex=?"
                    && Convert.ToInt64(scripted.Calls.Single().Values[0]) == 12345,
                    "E9 handler: 生产查询和 CharacterIndex 参数");
        }
    }

    /// <summary>
    /// 造一行 <c>T_LabyrinthLeagueState</c> 形状的 <see cref="IDataRecord"/>，供列名扫描断言。
    /// 游标预先推进到首行 —— 生产侧同样只在 <c>ReadAsync()</c> 命中后才调用 <c>ResolveLeagueElement</c>。
    /// </summary>
    private static IDataRecord StateRow(string column, object? value, string? extraFirst = null)
    {
        var table = new DataTable { TableName = "T_LabyrinthLeagueState" };
        if (extraFirst is not null) { table.Columns.Add(extraFirst, typeof(object)); }
        table.Columns.Add(column, typeof(object));
        object?[] cells = extraFirst is not null ? new object?[] { 1, value } : new object?[] { value };
        table.Rows.Add(cells.Select(c => c ?? DBNull.Value).ToArray());
        var reader = table.CreateDataReader();
        if (!reader.Read()) throw new InvalidOperationException("test fixture must yield one row");
        return reader;
    }

    /// <summary>
    /// ★ 2026-10-17：<c>0x23 CPentagramSystem</c> 的 15 个绑定值**布局**。
    /// <para>原版 <c>sub_14005F200</c> 的实参是 <c>u8@36 · u8@37 · **u16@38** · u8@40..u8@51</c>（共 16 字节），
    /// 不是「15 个连续字节」—— 旧实现 <c>f[i] = b[36+i]</c> 从第 3 个参数起**整体左移 1B**，
    /// 且 <c>MasteryOptionIndex</c>（b[51]）永远读不到。</para>
    /// </summary>
    private static void VerifyPentagramBindValues()
    {
        byte[] packet = new byte[52];
        for (int i = 0; i < packet.Length; i++) packet[i] = (byte)(0xA0 + i);

        int[] values = CPentagramSystemHandler.BuildBindValues(packet);
        Assert(values.Length == 15, "0x23: 绑定值 15 个");
        Assert(values[0] == packet[36] && values[1] == packet[37], "0x23: 前两项 = u8@36 / u8@37");
        Assert(values[2] == (packet[38] | (packet[39] << 8)),
            "0x23: 第 3 项是 u16@38（ItemType 两字节），不是 b[38] 单字节");
        Assert(values[3] == packet[40], "0x23: 第 4 项 = b[40]（旧实现取 b[39] ⇒ 整体左移 1B）");
        Assert(values[14] == packet[51], "0x23: 末项 = b[51]（MasteryOptionIndex，旧实现永远读到 b[50]）");

        // 实测请求只有 48B ⇒ [48..51] 在原版属越界过读；本实现按「越界即 0」并登记未证
        byte[] packet48 = new byte[48];
        for (int i = 0; i < packet48.Length; i++) packet48[i] = (byte)(0xA0 + i);
        int[] values48 = CPentagramSystemHandler.BuildBindValues(packet48);
        Assert(values48[10] == packet48[47] && values48[11] == 0 && values48[14] == 0,
            "0x23: 48B 请求下 index 0..10 落在 36..47，index 11..14 越界 ⇒ 0（不复制原版过读）");
    }

    /// <summary>
    /// ★ 2026-10-17：两个「零条目族」的回帧（<c>0xE9</c> / <c>0x7C</c>）逐字节钉住。
    ///
    /// <para>立项理由：这两族的族级事实此前**只活在类注释里**（5 份治理档零命中）。
    /// 本轮取原版伪码全文（<c>sub_140013800</c> / <c>sub_14005F670</c> + <c>sub_14005F980</c> +
    /// <c>sub_1400621D0</c>）复刻，并修掉三处「装了没接」：<c>0xE9</c> 的计数位与长度、
    /// <c>0x7C</c> 的槽区起点与 ShopName/Status 两字段。证据见
    /// <c>DataServer_零条目族取证_2026-10-17.md</c>。</para>
    /// </summary>
    private static void VerifyZeroEntryFamilyFrames()
    {
        // ── 0xE9 CBlockChat ────────────────────────────────────────────────────
        byte[] req = new byte[40];
        req[12] = 0xDE; req[13] = 0xAD; req[14] = 0xBE; req[15] = 0xEF;

        byte[] row0 = new byte[12];
        row0[0] = 0x07;
        Encoding.ASCII.GetBytes("Alice").CopyTo(row0, 1);
        byte[] row1 = new byte[12];
        row1[0] = 0xFF;                       // BlockIndex 列缺失 ⇒ 0xFF（原版 v11 = -1）

        byte[] f = CBlockChatHandler.BuildFrame(new[] { row0, row1 }, req);
        Assert(f.Length == 28 + 24, "e9: 帧长 = 28 + 12n");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[8] == 0xE9, "e9: 头 38 / F9 / sub 0 / head E9");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == f.Length, "e9: [1..4] = u32 帧长");
        Assert(f[27] == 2, "e9: [27] = 行数（原版 v15[27] = n0x14 —— 旧实现把这句写在注释里，恒 0）");
        Assert(f.AsSpan(12, 4).SequenceEqual(req.AsSpan(12, 4)), "e9: [12..15] = 请求 [12..15] 回显");
        Assert(f.AsSpan(28, 12).SequenceEqual(row0) && f.AsSpan(40, 12).SequenceEqual(row1), "e9: 行自 [28] 起每 12B");

        // ★ 20 行 = 268B > 255：旧实现 `if (resp.Length > 255) resp[1] = 0xFF` 会把 u32 长度写坏
        byte[][] twenty = new byte[20][];
        for (int i = 0; i < twenty.Length; i++) { twenty[i] = new byte[12]; twenty[i][0] = (byte)i; }
        byte[] big = CBlockChatHandler.BuildFrame(twenty, req);
        Assert(big.Length == 268 && big[27] == 20, "e9: 20 行 ⇒ 268B / 计数 20");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(big.AsSpan(1, 4)) == 268,
            "e9: 20 行时长度仍是 268（旧实现的 resp[1]=0xFF 分支会把长度写坏）");

        // ── 0x7C CPersonalShop ────────────────────────────────────────────────
        byte[] shopReq = new byte[56];
        for (int i = 0; i < shopReq.Length; i++) shopReq[i] = (byte)(0x40 + i);
        shopReq[48] = 0x11;                    // CharacterIndex @48（本用例只看回显，不看它）

        // ① 无行：槽区纯 0xFF，[36]=0，[82]=0xFF，且 [64]/[72] 不得再写 1/7
        byte[] none = CPersonalShopHandler.BuildFrame(false, string.Empty, -1, null, shopReq);
        Assert(none.Length == 2968, "7c: 定长 2968B");
        Assert(none[0] == 0x38 && none[5] == 0xF9 && none[8] == 0x7C, "7c: 头 38 / F9 / head 7C");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(none.AsSpan(1, 4)) == 2968, "7c: [1..4] = 2968");
        Assert(none[36] == 0, "7c: [36] 无行标志 = 0");
        Assert(none[82] == 0xFF, "7c: [82] Status 缺列 = 0xFF");
        Assert(none.AsSpan(84, 2880).IndexOfAnyExcept((byte)0xFF) < 0,
            "7c: 槽区 [84..2963] 纯 0xFF（原版是先填图案再 j_memset(…,255,…) 整个覆盖）");
        Assert(none[64] == 0 && none[72] == 0,
            "7c: [64]/[72] 恒 0 —— 旧实现的 1/7 两个 u64 落在 ShopName 字段内，原版没有");

        // ② 回显三段：请求 [10..20] / [24..31] / [44..47]
        Assert(none.AsSpan(10, 11).SequenceEqual(shopReq.AsSpan(10, 11)), "7c: [10..20] = 请求 [10..20] 回显");
        Assert(none.AsSpan(24, 8).SequenceEqual(shopReq.AsSpan(24, 8)), "7c: [24..31] = 请求 [24..31] 回显");
        Assert(none.AsSpan(32, 4).SequenceEqual(shopReq.AsSpan(44, 4)), "7c: [32..35] = 请求 [44..47] 回显");

        // ③ 有行：ShopName @37（≤44）、Status @82、Items hex 解码进 [84..]
        byte[] one = CPersonalShopHandler.BuildFrame(true, "MyShop", 3, "0A0B0C", shopReq);
        Assert(one[36] == 1, "7c: [36] 有行标志 = 1");
        Assert(one.AsSpan(37, 6).SequenceEqual(Encoding.Default.GetBytes("MyShop")), "7c: ShopName 自 [37] 起");
        byte[] gbkShop = CPersonalShopHandler.BuildFrame(true, "测试", 0, null, shopReq);
        Assert(gbkShop.AsSpan(37, 4).SequenceEqual(new byte[] { 0xB2, 0xE2, 0xCA, 0xD4 }),
            "7c: ShopName 按 GBK 落帧（DS41-A1）");
        Assert(one[82] == 3, "7c: [82] Status = 3");
        Assert(one[84] == 0x0A && one[85] == 0x0B && one[86] == 0x0C && one[87] == 0x00,
            "7c: Items hex \"0A0B0C\" 解码 = 0A 0B 0C 00（原版 sub_1400621D0：先清零再高低 nibble 交替）");

        // ④ 名字超 44 字符必须截断（原版 strncpy_s(Destination, 0x2D, …, 0x2C)）
        string longName = new string('Z', 60);
        byte[] truncated = CPersonalShopHandler.BuildFrame(true, longName, 0, null, shopReq);
        Assert(truncated[37 + 43] == (byte)'Z' && truncated[37 + 44] == 0,
            "7c: ShopName 截断在 44 字符（第 45 字节回到 0）");
    }

    private static void VerifyWarehousePenalty()
    {
        // 常规：4% 保留。
        Assert(WarehouseHandler.ComputePenaltyMoney(4, 1000) == 40, "wh96: 4×1000/100 = 40");
        // 截断：整除不尽向下。
        Assert(WarehouseHandler.ComputePenaltyMoney(4, 1019) == 40, "wh96: 4×1019/100 = 40（截断 40.76→40）");
        // 商 0 / 恰进位两点 —— 锁「无符号整除」的截断；★ <1→0 钳是等价变异（首跑 GREEN，见 ComputePenaltyMoney 留档），不主张覆盖。
        Assert(WarehouseHandler.ComputePenaltyMoney(4, 24) == 0, "wh96: 96/100 = 0（无符号整除下界点）");
        Assert(WarehouseHandler.ComputePenaltyMoney(4, 25) == 1, "wh96: 100/100 = 1（整除恰进位点）");
        // rate=0 / Money=0 恒 0。
        Assert(WarehouseHandler.ComputePenaltyMoney(0, 500) == 0 && WarehouseHandler.ComputePenaltyMoney(4, 0) == 0,
            "wh96: rate=0 或 Money=0 ⇒ 0");
        // 100% 保留 = 原值（上界语义）。
        Assert(WarehouseHandler.ComputePenaltyMoney(100, 777) == 777, "wh96: rate=100 ⇒ 原值");
        // 无符号除法语义：int 乘法回绕后按 uint 除 —— 负中间值不得走有符号除法。
        Assert(WarehouseHandler.ComputePenaltyMoney(int.MaxValue, 4)
                == unchecked((int)((uint)(int.MaxValue * 4) / 100u)),
            "wh96: 乘法回绕 + 无符号除（int.MaxValue×4 回绕为 -4 → (uint)4294967292/100 = 42949672）");
        Assert(WarehouseHandler.ComputePenaltyMoney(int.MaxValue, 4) == 42949672, "wh96: 回绕值逐位钉住");
    }

    private static void VerifyRegistration()
    {
        byte[] packet = new byte[0x3A];
        packet[0] = 0xC1;
        packet[1] = 0x3A;
        packet[2] = 0x00;
        packet[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), 55901);
        DataProtocol.WriteFixedString(packet.AsSpan(6, 50), "GameServer");
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x38, 2), 20);
        Assert(DataProtocol.TryParseRegistration(packet, out DataProtocol.RegistrationRequest registration), "registration parse");
        Assert(registration.Id == 1 && registration.Port == 55901, "registration id/port");
        Assert(registration.Name == "GameServer" && registration.ServerCode == 20, "registration name/code");

        // Wrong head / short frame must be rejected.
        packet[2] = 0x01;
        Assert(!DataProtocol.TryParseRegistration(packet, out _), "registration rejects wrong head");
        packet[2] = 0x00;
        Assert(!DataProtocol.TryParseRegistration(packet.AsSpan(0, 0x30), out _), "registration rejects short frame");
    }

    /// <summary>
    /// DEVS 注册帧解析（2026-09-25 审查修复）。帧形取自实测抓包；
    /// 名字故意用 20 字节长名，覆盖旧的「只读 10 字节」截断缺陷。
    /// </summary>
    private static void VerifyDevsRegistration()
    {
        GbkInit.Ensure();
        byte[] packet = new byte[68];
        packet[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(1, 4), 68);
        packet[5] = 0xF9;
        packet[8] = 0x00;                                                        // head=0x00 注册
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(12, 2), 55901);    // Port
        Encoding.GetEncoding("GBK").GetBytes("GameServer-Long-Name").CopyTo(packet.AsSpan(14));
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(64, 2), 20);       // ServerCode
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(66, 2), 7);        // Extra

        (ushort port, string name, ushort serverCode, ushort extra) = RegistrationHandler.ParseDevsRegistration(packet);
        Assert(port == 55901, "DEVS port @12");
        Assert(name == "GameServer-Long-Name", "DEVS name reads full 50-byte field (>10B not truncated)");
        Assert(serverCode == 20, "DEVS server code @64");
        Assert(extra == 7, "DEVS extra @66 (independent, not merged with @64)");

        // 50 字节上限：名字区填满且无 NUL ⇒ 恰好读满 50 字节后停止。
        var full = new byte[68];
        Encoding.GetEncoding("GBK").GetBytes(new string('A', 50)).CopyTo(full.AsSpan(14));
        Assert(RegistrationHandler.ReadDevsName(full).Length == 50, "DEVS name caps at 50 bytes");

        // NUL 截断：名字后紧跟 NUL ⇒ 只读到 NUL 之前。
        var nul = new byte[68];
        Encoding.GetEncoding("GBK").GetBytes("AB").CopyTo(nul.AsSpan(14));
        Assert(RegistrationHandler.ReadDevsName(nul) == "AB", "DEVS name stops at NUL");
    }

    private static void VerifyCensus()
    {
        var census = new HeadCensus();
        census.Record(0x0E, 0x00, 32);
        census.Record(0x0E, 0x00, 32);
        census.Record(0x0E, 0x05, 40);
        census.Record(0x05, null, 12);
        Assert(census.TotalPackets == 4, "census total packets");
        IReadOnlyDictionary<string, long> snapshot = census.Snapshot();
        Assert(snapshot.Count == 3, "census distinct pairs");
        Assert(snapshot["0x0E/0x00"] == 2, "census pair count");
        Assert(snapshot.ContainsKey("0x05/--"), "census null sub-head describe");

        DataProtocol.HeadObservation observation = DataProtocol.Observe(new byte[] { 0xC1, 0x04, 0x22 });
        Assert(observation.Head == 0x22 && observation.SubHead is null, "observation without sub");
        DataProtocol.HeadObservation full = DataProtocol.Observe(new byte[] { 0xC1, 0x05, 0x33, 0x44, 0x00 });
        Assert(full.Head == 0x33 && full.SubHead == 0x44 && full.Size == 5, "observation with sub");
        DataProtocol.HeadObservation longFrame = DataProtocol.Observe(new byte[] { 0xC2, 0x01, 0x23, 0xF9, 0x02, 0x00 });
        Assert(longFrame.Head == 0xF9 && longFrame.SubHead == 0x02, "observation C2 head offset");

        // DEVS 判别字节：0xE0 族读 [7]，其余 head 读 [6]（2026-09-25 审查修复）。
        DataProtocol.HeadObservation e0 = DataProtocol.Observe(new byte[] { 0x38, 0x0E, 0x00, 0x00, 0x00, 0xF9, 0x00, 0x02, 0xE0, 0x00 });
        Assert(e0.Head == 0xE0 && e0.SubHead == 0x02, "observation DEVS 0xE0 opcode @[7]");
        DataProtocol.HeadObservation f8 = DataProtocol.Observe(new byte[] { 0x38, 0x0C, 0x00, 0x00, 0x00, 0xF9, 0x39, 0x00, 0xF8, 0x00 });
        Assert(f8.Head == 0xF8 && f8.SubHead == 0x39, "observation DEVS non-0xE0 sub @[6]");
    }

    /// <summary>0x90/0x02 BattlePass 帧字段布局（按实测抓包逐字节核对）。</summary>
    private static void VerifyBattlePassFrame()
    {
        // 空闲态：原版 fresh-start 观测常量（10 次 A/B 采样一致）。
        byte[] idle = RegistrationPushFrames.BuildBattlePassFrame(BattlePassSchedule.IdleState);
        Assert(idle.Length == 40 && idle[0] == 0x38 && idle[5] == 0xF9 && idle[6] == 0x02 && idle[8] == 0x90,
            "BattlePass frame header 38 / 40 / F9 02 00 90 00");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(idle.AsSpan(10, 4)) == 0xFFFF42E7, "BattlePass idle id @[10]");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(idle.AsSpan(14, 8)) == 0xFFFF, "BattlePass idle start @[14]");

        // 激活季：ID/Start/End/事件号 全部落到实测偏移，日期按 8 字节写（旧实现只写 2 字节）。
        var state = new BattlePassState(12, 0x65A2B1C0, 0x65C9D5E0, 1);
        byte[] active = RegistrationPushFrames.BuildBattlePassFrame(state);
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(active.AsSpan(10, 4)) == 12, "BattlePass active id @[10]");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(active.AsSpan(14, 8)) == 0x65A2B1C0, "BattlePass active start @[14] (8B)");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(active.AsSpan(22, 8)) == 0x65C9D5E0, "BattlePass active end @[22] (8B)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(active.AsSpan(30, 4)) == 1, "BattlePass active event @[30]");

        // 事件号 2（无激活季广播）不得被写成 0。
        byte[] closed = RegistrationPushFrames.BuildBattlePassFrame(BattlePassSchedule.IdleState with { EventNumber = 2 });
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(closed.AsSpan(30, 4)) == 2, "BattlePass closed event @[30]");
    }

    /// <summary>
    /// BattlePass 激活季状态源：XML 装载 + 「粘性」解析（对应原版 <c>sub_1400106D0</c> 装载 / <c>sub_140010DB0</c> 扫描）。
    /// </summary>
    private static void VerifyBattlePassSchedule()
    {
        string path = Path.Combine(Path.GetTempPath(), "ds_selftest_battlepass.xml");
        File.WriteAllText(path,
            "<?xml version=\"1.0\"?><BattlePass Enabled=\"1\"><Schedule>" +
            "<Info ID=\"1\" StartDate=\"2024-01-01 00:00\" EndDate=\"2024-01-30 23:59\" />" +
            "<Info ID=\"2\" StartDate=\"2024-02-01 00:00\" EndDate=\"2024-02-28 23:59\" />" +
            "</Schedule></BattlePass>");
        try
        {
            var schedule = new BattlePassSchedule(path);
            Assert(schedule.EntryCount == 2, "BattlePass xml parses 2 schedule entries");
            Assert(schedule.LoadError is null, "BattlePass xml load has no error");
            Assert(schedule.Resolve(new DateTime(2023, 12, 31)).Id == BattlePassSchedule.IdleState.Id,
                "BattlePass before any season -> idle state");
            Assert(schedule.Resolve(new DateTime(2024, 1, 15)).Id == 1, "BattlePass in-season -> id 1");
            Assert(schedule.Resolve(new DateTime(2024, 2, 10)).Id == 2, "BattlePass second season -> id 2");
            // ★ 粘性：原版季结束后不清空 a1+32/+72/+112 ⇒ 季间空档与末季之后都保留最近一季。
            Assert(schedule.Resolve(new DateTime(2024, 1, 31)).Id == 1, "BattlePass gap -> sticky id 1 (native keeps last)");
            Assert(schedule.Resolve(new DateTime(2024, 6, 1)).Id == 2, "BattlePass after last season -> sticky id 2");
            // ★ 日期语义：按本地时间折算 + 秒固定 59（原版 sub_140010550 的 mktime64 + Tm.tm_sec=59）。
            DateTime expectedStart = new(2024, 1, 1, 0, 0, 59, DateTimeKind.Local);
            Assert(schedule.Resolve(new DateTime(2024, 1, 15, 12, 0, 0)).StartDate
                   == (ulong)new DateTimeOffset(expectedStart).ToUnixTimeSeconds(),
                "BattlePass start = local time with seconds forced to 59");
        }
        finally
        {
            File.Delete(path);
        }

        // 原版 strtok 只取前 5 段 ⇒ "yyyy-MM-dd HH:mm:ss" 也解析，且 ss 被丢弃、强制 59。
        string withSec = Path.Combine(Path.GetTempPath(), "ds_selftest_battlepass_sec.xml");
        File.WriteAllText(withSec,
            "<BattlePass><Schedule><Info ID=\"7\" StartDate=\"2024-03-01 08:00:30\" EndDate=\"2024-03-05 09:00:00\" /></Schedule></BattlePass>");
        try
        {
            var s2 = new BattlePassSchedule(withSec);
            Assert(s2.EntryCount == 1, "BattlePass tolerates 'yyyy-MM-dd HH:mm:ss' (strtok takes first 5 fields)");
            DateTime t = new(2024, 3, 1, 8, 0, 59, DateTimeKind.Local);
            Assert(s2.Resolve(new DateTime(2024, 3, 2)).StartDate == (ulong)new DateTimeOffset(t).ToUnixTimeSeconds(),
                "BattlePass ignores the ss field and forces 59");
        }
        finally
        {
            File.Delete(withSec);
        }

        // 非法日期 ⇒ 原版 throw ATL::CAtlException(0x80004005)；本实现抛 → 构造器捕获进 LoadError。
        string bad = Path.Combine(Path.GetTempPath(), "ds_selftest_battlepass_bad.xml");
        File.WriteAllText(bad,
            "<BattlePass><Schedule><Info ID=\"1\" StartDate=\"1969-01-01 00:00\" EndDate=\"2024-01-30 23:59\" /></Schedule></BattlePass>");
        try
        {
            var s3 = new BattlePassSchedule(bad);
            Assert(s3.LoadError is not null, "BattlePass out-of-range date -> LoadError (native throws CAtlException)");
        }
        finally
        {
            File.Delete(bad);
        }

        var missing = new BattlePassSchedule(Path.Combine(Path.GetTempPath(), "ds_selftest_missing_battlepass.xml"));
        Assert(missing.EntryCount == 0 && missing.LoadError is not null, "BattlePass missing file -> 0 entries + loadError");
        Assert(missing.Resolve(DateTime.Now).Id == BattlePassSchedule.IdleState.Id, "BattlePass missing file -> idle state");
    }

    /// <summary>
    /// 2026-10-17 续审：0xFD/0x22 读侧帧（320B）—— 原版 <c>sub_14005A350</c>。
    /// 锚：status @[16]、List1..5 @[17+60i] 且经 hex 解码；变异锚（写回 [41]/[42+60i] 或去掉解码）必 RED。
    /// </summary>
    private static void VerifyMultiPostFrame()
    {
        var lists = new byte[][] { [0xAB], [0x01, 0x02], [], [0xF0], null! };
        byte[] frame = CMultiPostListHandler.BuildReadFrame(0x07, lists);

        Assert(frame.Length == 320, "0xFD/22: 定长 320B");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x22 && frame[8] == 0xFD,
            "0xFD/22: 头 38 / F9 / sub 22 / head FD");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 320, "0xFD/22: [1..4] = 320");
        Assert(frame[16] == 0x07, "0xFD/22: status @[16]（不是旧实现的 [41]）");
        Assert(frame[17] == 0xAB, "0xFD/22: List1 @[17] 原样 60B");
        Assert(frame[77] == 0x01 && frame[78] == 0x02, "0xFD/22: List2 @[77] 原样 60B");
        Assert(frame.AsSpan(137, 60).IndexOfAnyExcept((byte)0) < 0, "0xFD/22: 空列 ⇒ List3 全 0");
        Assert(frame[197] == 0xF0, "0xFD/22: List4 @[197] 原样 60B");
        Assert(frame.AsSpan(257, 60).IndexOfAnyExcept((byte)0) < 0, "0xFD/22: null ⇒ List5 全 0");
        Assert(frame.AsSpan(317, 3).IndexOfAnyExcept((byte)0) < 0, "0xFD/22: [317..319] 尾 0");
    }

    /// <summary>
    /// 2026-10-17 续审：0xFD/0x18 读侧回帧（20B 头 + 60B × N，响应 sub = 0x17）—— 原版 <c>sub_140026FE0</c>。
    /// 锚：每条记录的 KillerName/KillerClass/cLevel/Guild/[27]=0/Murdered/Killed/Map/Date 逐字段。
    /// </summary>
    private static void VerifyDeathRecordsFrame()
    {
        var rows = new List<CDeathRecordsHandler.DeathRecord>
        {
            new(KillerName: "KILLER", KillerClass: 0x03, CLevel: 400, Guild: "GUILD",
                Murdered: 2, Killed: 7, Map: 42, Date: "2026-10-17 12:34:56"),
            new(KillerName: "X", KillerClass: -1, CLevel: -1, Guild: "",
                Murdered: -1, Killed: 0, Map: 0, Date: ""),
        };
        byte[] frame = CDeathRecordsHandler.BuildListFrame(0x11223344, rows);

        Assert(frame.Length == 20 + 60 * 2, "0xFD/18: 20B 头 + 60B×2");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x17 && frame[8] == 0xFD,
            "0xFD/18: 响应 code = 0x17（请求 0x18）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12, 4)) == 0x11223344, "0xFD/18: [12..15] = req+12 回显");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(16, 4)) == 2, "0xFD/18: [16..19] = 行数");

        int o = 20;
        Assert(System.Text.Encoding.ASCII.GetString(frame, o, 6) == "KILLER", "0xFD/18: [0..10] KillerName");
        Assert(frame[o + 11] == 0x03, "0xFD/18: [11] KillerClass");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(o + 12, 4)) == 400, "0xFD/18: [12..15] cLevel");
        Assert(System.Text.Encoding.ASCII.GetString(frame, o + 16, 5) == "GUILD", "0xFD/18: [16..26] Guild");
        Assert(frame[o + 27] == 0, "0xFD/18: [27] 原版未初始化 ⇒ 0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(o + 28, 4)) == 2, "0xFD/18: [28..31] Murdered");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(o + 32, 4)) == 7, "0xFD/18: [32..35] Killed");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(o + 36, 4)) == 42, "0xFD/18: [36..39] Map");
        Assert(System.Text.Encoding.ASCII.GetString(frame, o + 40, 19) == "2026-10-17 12:34:56", "0xFD/18: [40..59] Date");

        // 第二行：缺失列 ⇒ -1；char 型字段 -1 落 0xFF
        Assert(frame[o + 60 + 11] == 0xFF, "0xFD/18: KillerClass 缺列(-1) ⇒ 0xFF");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(o + 60 + 12, 4)) == -1, "0xFD/18: cLevel 缺列 ⇒ -1");
        Assert(frame.AsSpan(o + 60 + 40, 20).IndexOfAnyExcept((byte)0) < 0, "0xFD/18: Date 空 ⇒ 20B 全 0");
    }

    /// <summary>
    /// 2026-10-17 续审三：0xFD/0x26（OfflineHelper 读）回帧 —— 原版 <c>sub_14005C840</c>。
    /// 锚：140B 定长 + 六段窗口 55/55/5/5/2/2 @[16,71,126,131,136,138]，各经 hex 解码。
    /// 变异锚：把任意窗口起点或长度改回旧实现（4 字节 / 55 总长）必 RED。
    /// </summary>
    private static void VerifyHelperFrame()
    {
        var fields = new byte[][]
        {
            [0xFF], [0x01, 0x02], [0xAA, 0xBB, 0xCC, 0xDD, 0xEE], [0x0F], [0x12, 0x34], [0x56],
        };
        byte[] frame = CHelperHandler.BuildReadFrame(0x55667788, fields);

        Assert(frame.Length == 140, "0xFD/26: 定长 140B");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x26 && frame[8] == 0xFD,
            "0xFD/26: 头 38 / F9 / sub 26 / head FD");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 140, "0xFD/26: [1..4] = 140");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12, 4)) == 0x55667788, "0xFD/26: [12..15] = req+12");

        Assert(frame[16] == 0xFF, "0xFD/26: CustomAttackName 55B @[16]");
        Assert(frame[70] == 0 && frame[71] == 0x01 && frame[72] == 0x02, "0xFD/26: 55B 窗口不越界 + 密码 @[71]");
        Assert(frame[126] == 0xAA && frame[130] == 0xEE, "0xFD/26: PartyLock 5B @[126..130]");
        Assert(frame[131] == 0x0F && frame[135] == 0, "0xFD/26: SummonLock 5B @[131..135]");
        Assert(frame[136] == 0x12 && frame[137] == 0x34, "0xFD/26: SpawnLock 2B @[136..137]");
        Assert(frame[138] == 0x56 && frame[139] == 0, "0xFD/26: CharacterLock 2B @[138..139]");
        Assert(frame.AsSpan(73, 53).IndexOfAnyExcept((byte)0) < 0, "0xFD/26: 密码窗剩余位为 0");
    }

    /// <summary>
    /// 2026-10-17 续审四：0xF7（T_QUEST_EXP_INFO 读）回帧 —— 原版 <c>sub_14005BCB0</c>。
    /// 锚：响应 head = <b>0xF6</b>、16B 头 + 40B×N、行数 @[10]、回显 @[12..15]、
    /// 记录内三处 hex 5B（ASK_INDEX/[6]、ASK_VALUE/[11]、ASK_STATE/[16]）与两个 i64 日期 @[24]/[32]。
    /// </summary>
    private static void VerifyQuestExpFrame()
    {
        var rows = new List<CQuestExpHandler.QuestExpRow>
        {
            new(Episode: 0x0102, QuestSwitch: 0x0003, ProgState: 0x0004,
                AskIndex: [0xAA, 0xBB, 0xCC, 0xDD, 0xEE], AskValue: [0x01, 0x02, 0x03, 0x04, 0x05], AskState: [0x0F],
                StartDateConvert: 0x1122334455667788L, EndDateConvert: -2L),
        };
        byte[] frame = CQuestExpHandler.BuildReadFrame(0x0A0B0C0D, rows);

        Assert(frame.Length == 16 + 40, "0xF7: 16B 头 + 40B×1");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x00 && frame[8] == 0xF6,
            "0xF7: 响应 head = 0xF6（请求是 0xF7）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 56, "0xF7: [1..4] = 总长");
        Assert(frame[10] == 1, "0xF7: [10] = 行数");
        Assert(frame[11] == 0, "0xF7: [11] 原版未初始化 ⇒ 0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12, 4)) == 0x0A0B0C0D, "0xF7: [12..15] = req+12");

        int o = 16;
        Assert(BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(o, 2)) == 0x0003, "0xF7: QUEST_SWITCH @[0..1]（dword=QS+(EP<<16)）");
        Assert(BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(o + 2, 2)) == 0x0102, "0xF7: EPISODE @[2..3]");
        Assert(BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(o + 4, 2)) == 0x0004, "0xF7: PROG_STATE @[4..5]");
        Assert(frame[o + 6] == 0xAA && frame[o + 10] == 0xEE, "0xF7: ASK_INDEX 5B @[6..10]");
        Assert(frame[o + 11] == 0x01 && frame[o + 15] == 0x05, "0xF7: ASK_VALUE 5B @[11..15]");
        Assert(frame[o + 16] == 0x0F && frame[o + 20] == 0, "0xF7: ASK_STATE 5B @[16..20]");
        Assert(frame[o + 21] == 0 && frame[o + 22] == 0 && frame[o + 23] == 0, "0xF7: [21..23] 原版未初始化 ⇒ 0");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(o + 24, 8)) == 0x1122334455667788L,
            "0xF7: StartDateConvert i64 @[24..31]");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(o + 32, 8)) == -2L,
            "0xF7: EndDateConvert i64 @[32..39]");
    }

    /// <summary>
    /// 2026-10-17 子 agent 核对 + 主线复核：0x75/00 四个 int 列的取值语义 ——
    /// 原版 NULL ⇒ 空串 ⇒ atoi("")=0；其余 atoi 后赋 char ⇒ 8 位截断。
    /// </summary>
    private static void VerifyArtifactScalar()
    {
        Assert(CArtifactSystemHandler.ScalarToByte(DBNull.Value) == 0, "0x75: NULL ⇒ 0（不是 0xFF）");
        Assert(CArtifactSystemHandler.ScalarToByte(null) == 0, "0x75: 缺值 ⇒ 0");
        Assert(CArtifactSystemHandler.ScalarToByte(300) == 0x2C, "0x75: 300 ⇒ 8 位截断 0x2C");
        Assert(CArtifactSystemHandler.ScalarToByte(-1) == 0xFF, "0x75: -1 ⇒ 0xFF");
        Assert(CArtifactSystemHandler.ScalarToByte(7) == 7, "0x75: 7 ⇒ 7");
    }

    /// <summary>
    /// 2026-10-17 子 agent 核对 + 主线复核：0x08 定长 80B 帧与「无行默认」。
    /// 锚：头/回显两段、[43..68]=FF×26、[72..75]=FF×4、[76]=0、[69..71] 保持 0。
    /// </summary>
    private static void VerifyOptionDataFrame()
    {
        byte[] req = new byte[56];
        req[10] = 0x11; req[12] = 0x22; req[19] = 0x33; req[24] = 0x44; req[39] = 0x55; req[42] = 0x66;
        byte[] frame = COptionDataHandler.BuildFrame(req);

        Assert(frame.Length == 80, "0x08: 定长 80B");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x00 && frame[8] == 0x08,
            "0x08: 头 38 / F9 / sub 00 / head 08");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 80, "0x08: [1..4]=80");
        Assert(frame[10] == 0x11 && frame[12] == 0x22 && frame[19] == 0x33, "0x08: 回显 [10..22]");
        Assert(frame[24] == 0x44 && frame[39] == 0x55 && frame[42] == 0x66, "0x08: 回显 [24..42]");

        COptionDataHandler.ApplyNoRowDefaults(frame);
        Assert(frame[43] == 0xFF && frame[68] == 0xFF, "0x08: 无行 [43..68]=FF×26");
        Assert(frame[69] == 0 && frame[70] == 0 && frame[71] == 0, "0x08: [69..71] 原版不赋值 ⇒ 0");
        Assert(frame[72] == 0xFF && frame[75] == 0xFF, "0x08: 无行 QWERLevel=-1 @[72..75]");
        Assert(frame[76] == 0, "0x08: 无行 ChangeSkin=0");
    }

    /// <summary>
    /// 2026-10-19 刀：Gens 三个**精确子码**（0x11/00 · 03 · 04）——
    /// 一手伪码 <c>sub_140046610</c> / <c>sub_140046D50</c> / <c>sub_140047020</c>。
    /// 锚：三处输入偏移互不相同（00 的 ci@48 / 03 的 ci@56 与 Contribution@48 / 04 的 ci@48）、
    /// 56B 帧的 [43]/[44]/[48..51]/[52..55]，以及 03 的 24B <c>0x11/70</c> 广播帧。
    /// </summary>
    private static void VerifyGensSubFrames()
    {
        const long Ci = 0x1122334455667788L;

        // 0x11/00：Name@32 / Family@43 / CharacterIndex@48
        byte[] reqInfo = new byte[56];
        reqInfo[10] = 0x11; reqInfo[12] = 0x22; reqInfo[19] = 0x33; reqInfo[24] = 0x44;
        reqInfo[23] = 0xF7;                             // 原版空洞：不得带回（下面 [23]==0 的针因此会咬）
        reqInfo[32] = (byte)'A'; reqInfo[33] = (byte)'B';
        reqInfo[39] = 0x55; reqInfo[42] = 0x66; reqInfo[43] = 0x02;
        BinaryPrimitives.WriteInt64LittleEndian(reqInfo.AsSpan(48, 8), Ci);

        var info = CGensInfoHandler.ParseRequest(reqInfo);
        Assert(info.CharacterIndex == Ci, "0x11/00: CharacterIndex @48");
        Assert(info.Family == 0x02, "0x11/00: Family @43");
        Assert(info.Name == "AB", "0x11/00: Name @32（GBK / NUL 截断）");

        // 0x11/03：Contribution i32@48 / OldRank u32@44 / Family@43 / CharacterIndex i64@56
        byte[] reqContrib = new byte[64];
        reqContrib[10] = 0x11; reqContrib[12] = 0x22; reqContrib[19] = 0x33; reqContrib[24] = 0x44;
        reqContrib[39] = 0x55; reqContrib[42] = 0x66; reqContrib[43] = 0x02;
        BinaryPrimitives.WriteUInt32LittleEndian(reqContrib.AsSpan(44, 4), 7);
        BinaryPrimitives.WriteInt32LittleEndian(reqContrib.AsSpan(48, 4), 123);
        BinaryPrimitives.WriteInt64LittleEndian(reqContrib.AsSpan(56, 8), Ci);

        var contrib = CGensContributionHandler.ParseRequest(reqContrib);
        Assert(contrib.CharacterIndex == Ci, "0x11/03: CharacterIndex @56（不是 48）");
        Assert(contrib.Contribution == 123, "0x11/03: Contribution @48");
        Assert(contrib.OldRank == 7, "0x11/03: OldRank @44");
        Assert(contrib.Family == 0x02, "0x11/03: Family @43");

        // 0x11/04：CharacterIndex@48
        byte[] reqReward = new byte[56];
        BinaryPrimitives.WriteInt64LittleEndian(reqReward.AsSpan(48, 8), Ci);
        Assert(CGensRewardHandler.ParseCharacterIndex(reqReward) == Ci, "0x11/04: CharacterIndex @48");

        // 56B 回帧（三子码同构）
        byte[] f00 = GensFrames.Build(reqInfo, 0x00, 0, 0x02, 11, 22);
        Assert(f00.Length == 56, "0x11: 定长 56B");
        Assert(f00[0] == 0x38 && f00[5] == 0xF9 && f00[6] == 0x00 && f00[8] == 0x11,
            "0x11/00: 头 38 / F9 / sub 00 / head 11");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f00.AsSpan(1, 4)) == 56, "0x11: [1..4]=56");
        Assert(f00[10] == 0x11 && f00[19] == 0x33 && f00[24] == 0x44 && f00[39] == 0x55 && f00[42] == 0x66,
            "0x11: 回显 [10..42]（word@10 / qword@12+dword@19 / qword@24 / qword@32+dword@39）");
        Assert(f00[23] == 0,
            "0x11: [23] 原版栈填充 ⇒ 保持 0（uStack_65 止于 [22]、local_60 起于 [24]；11-03-same 2026-11-02 与 0f-04-norow 2026-11-04 均实测 FF/00 跨进程翻转 ⇒ 旧「恒 FF 复现」撤销，硬写 FF 判红）");
        Assert(f00[43] == 0 && f00[44] == 0x02, "0x11/00: [43]=结果标志 / [44]=Family");
        Assert(f00[45] == 0 && f00[46] == 0 && f00[47] == 0,
            "0x11: [45..47] 原版**不稳定**（同用例两轮独立进程分别 `FF FF FF` / `00 00 00`）⇒ 我方归 0 且不进对拍窗口");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f00.AsSpan(48, 4)) == 11, "0x11: [48..51]=Rank");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f00.AsSpan(52, 4)) == 22, "0x11: [52..55]=Contribution/Status");

        byte[] f03 = GensFrames.Build(reqContrib, 0x03, 1, 0x00, 0, 0);
        Assert(f03[6] == 0x03, "0x11/03: sub @[6]=03");
        Assert(f03[43] == 1 && f03[44] == 0, "0x11/03: UPDATE 失败支 [43]=1 且 [44]=0（原版此时未写 Family）");

        byte[] notify = GensFrames.BuildRankNotify(0x02, 3, 9);
        Assert(notify.Length == 24, "0x11/03: 名次变化广播帧 24B（不是 56）");
        Assert(notify[0] == 0x38 && notify[5] == 0xF9 && notify[6] == 0x70 && notify[8] == 0x11,
            "0x11/03: 广播 38 / F9 / sub 70 / head 11");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(1, 4)) == 24, "0x11/03: 广播 [1..4]=24");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(12, 4)) == 2, "0x11/03: 广播 [12..15]=Family");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(16, 4)) == 3, "0x11/03: 广播 [16..19]=低名次");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(20, 4)) == 9, "0x11/03: 广播 [20..23]=高名次");
    }

    /// <summary>
    /// 2026-10-19 刀：0x0E/01 EventSantaClaus 每日状态（原版 <c>sub_14005C570</c>）。
    /// 锚：**48B** 帧（不是 56）、[43]=Status、[44..47] 不赋值；以及「同日不重置 / 非同日重置 / 列缺失即重置」判据。
    /// </summary>
    private static void VerifySantaClausFrame()
    {
        byte[] req = new byte[48];
        req[10] = 0x11; req[12] = 0x22; req[19] = 0x33; req[24] = 0x44;
        req[32] = (byte)'A'; req[33] = (byte)'B';
        req[39] = 0x55; req[42] = 0x66;

        byte[] frame = CEventSantaClausHandler.BuildFrame(req, 3);
        Assert(frame.Length == 48, "0x0E/01: 定长 48B（原版 n48=48，不是 56）");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9 && frame[6] == 0x01 && frame[8] == 0x0E,
            "0x0E/01: 头 38 / F9 / sub 01 / head 0E");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == 48, "0x0E/01: [1..4]=48");
        Assert(frame[10] == 0x11 && frame[19] == 0x33 && frame[24] == 0x44 && frame[39] == 0x55 && frame[42] == 0x66,
            "0x0E/01: 回显 [10..42]");
        Assert(frame[23] == 0, "0x0E/01: [23] 原版未写 ⇒ 0");
        Assert(frame[43] == 3, "0x0E/01: [43]=Status");
        Assert(frame[44] == 0 && frame[45] == 0 && frame[46] == 0 && frame[47] == 0,
            "0x0E/01: [44..47] 原版未初始化 ⇒ 0");
        Assert(CEventSantaClausHandler.ParseName(req) == "AB", "0x0E/01: Name @32");

        var today = new DateTime(2026, 10, 19, 12, 0, 0);
        Assert(!CEventSantaClausHandler.ShouldReset(today.Date, today), "0x0E/01: 同日 ⇒ 不重置（读 Status）");
        Assert(CEventSantaClausHandler.ShouldReset(today.AddDays(-1), today), "0x0E/01: 非同日 ⇒ 重置");
        Assert(CEventSantaClausHandler.ShouldReset(null, today), "0x0E/01: RewardDate 为 NULL ⇒ 重置");
        Assert(CEventSantaClausHandler.ShouldReset(DBNull.Value, today), "0x0E/01: 列缺失 ⇒ 重置");
        Assert(!CEventSantaClausHandler.ShouldReset("2026-10-19", today), "0x0E/01: 字符串日期同日 ⇒ 不重置");
    }

    /// <summary>
    /// 2026-10-19 刀（续）：把剩下三类「head 级通配/空桩」拆干净后的纯函数锚 ——
    /// ① 0x11/01（48B 帧 + 无条件 24B 广播）与 0x11/30（写侧无回帧）；
    /// ② 0x10/00 的 448B 帧（**400B 块自 [43] 起**）与 BlobCodec 的两种列形态；
    /// ③ 0x0E/00 的 **48B** 帧（旧实现 44B）与 0x10/53 · 0x10/81 的输入偏移。
    /// </summary>
    private static void VerifyWildcardSplitPart2()
    {
        const long Ci = 0x0102030405060708L;

        // 0x11/01 专用：Family@43 与 OldRank@44（与 0x11/30 的 Status@40 会重叠，必须分开造帧）
        var reqDel = new byte[72];
        reqDel[10] = 0x11; reqDel[12] = 0x22; reqDel[19] = 0x33; reqDel[24] = 0x44;
        reqDel[32] = (byte)'A'; reqDel[39] = 0x55; reqDel[42] = 0x66;
        reqDel[43] = 0x02;
        BinaryPrimitives.WriteUInt32LittleEndian(reqDel.AsSpan(44, 4), 7);
        BinaryPrimitives.WriteInt64LittleEndian(reqDel.AsSpan(48, 8), Ci);

        // 0x11/30 专用：Name@23 / Rank@36 / Status@40 / CharacterIndex@48
        var reqSave = new byte[72];
        reqSave[23] = (byte)'X'; reqSave[24] = (byte)'Y';
        BinaryPrimitives.WriteInt32LittleEndian(reqSave.AsSpan(36, 4), 11);
        BinaryPrimitives.WriteInt32LittleEndian(reqSave.AsSpan(40, 4), 22);
        BinaryPrimitives.WriteInt64LittleEndian(reqSave.AsSpan(48, 8), Ci);

        // 0x10/00 专用：回显标记
        var reqQw = new byte[56];
        reqQw[10] = 0x11; reqQw[12] = 0x22; reqQw[19] = 0x33; reqQw[24] = 0x44;
        reqQw[32] = (byte)'A'; reqQw[39] = 0x55; reqQw[42] = 0x66;

        // ① 0x11/01：48B 帧（2026-11-01 实测整帧逐位稳定且全 0），24B 广播 lo=OldRank+1 / hi=FFFFFFFF
        var del = CGensRankDeleteHandler.ParseRequest(reqDel);
        Assert(del.CharacterIndex == Ci, "0x11/01: CharacterIndex @48");
        Assert(del.Family == 0x02, "0x11/01: Family @43");
        Assert(del.OldRank == 7, "0x11/01: OldRank @44");

        byte[] delFrame = GensFrames.BuildDelete(reqDel, 0);
        Assert(delFrame.Length == 48, "0x11/01: 定长 48B（不是 56）");
        Assert(delFrame[6] == 0x01 && delFrame[8] == 0x11, "0x11/01: sub 01 / head 11");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(delFrame.AsSpan(1, 4)) == 48, "0x11/01: [1..4]=48");
        Assert(delFrame[43] == 0, "0x11/01: [43]=结果标志");
        Assert(delFrame[44] == 0 && delFrame[47] == 0, "0x11/01: 无 Family ⇒ [44..47] 全 0（实测 5/5 稳定）");
        Assert(delFrame[23] == 0, "0x11/01: [23]=0 —— 48B 支与 56B 支不同（后者实测 FF），合并构造器就会红");
        byte[] delNotify = GensFrames.BuildRankNotify(0x02, unchecked(del.OldRank + 1), 0xFFFFFFFFu);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(delNotify.AsSpan(16, 4)) == 8, "0x11/01: 广播低名次 = OldRank+1");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(delNotify.AsSpan(20, 4)) == -1, "0x11/01: 广播高名次 = 0xFFFFFFFF");

        // ① 0x11/30：Name@23 / Rank@36 / Status@40 / CharacterIndex@48
        var save = CGensRewardSaveHandler.ParseRequest(reqSave);
        Assert(save.CharacterIndex == Ci, "0x11/30: CharacterIndex @48");
        Assert(save.Name == "XY", "0x11/30: Name @23");
        Assert(save.Rank == 11, "0x11/30: Rank @36");
        Assert(save.Status == 22, "0x11/30: Status @40");

        // ② 0x10/00：448B，400B 块自 [43] 起（伪码 v566@rsp+1C4B − n56@rsp+1C20 = 0x2B）
        var block = new byte[400];
        block[0] = 0xAA;
        block[399] = 0xBB;
        byte[] qwFrame = CQuestWorldQueryHandler.BuildFrame(reqQw, block);
        Assert(qwFrame.Length == 448, "0x10/00: 定长 448B");
        Assert(qwFrame[6] == 0x00 && qwFrame[8] == 0x10, "0x10/00: sub 00 / head 10");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(qwFrame.AsSpan(1, 4)) == 448, "0x10/00: [1..4]=448");
        Assert(qwFrame[43] == 0xAA, "0x10/00: 400B 块自 [43] 起（不是 48）");
        Assert(qwFrame[442] == 0xBB, "0x10/00: 块末 [442]");
        Assert(qwFrame[10] == 0x11 && qwFrame[42] == 0x66, "0x10/00: 回显 [10..42]");

        var raw = new byte[400];
        BlobCodec.CopyInto(new byte[] { 1, 2, 3 }, raw, 400);
        Assert(raw[0] == 1 && raw[2] == 3 && raw[3] == 0, "BlobCodec: byte[] 原样拷贝（varbinary 路径）");
        var hex = new byte[400];
        BlobCodec.CopyInto("0A0B0C", hex, 400);
        Assert(hex[0] == 0x0A && hex[1] == 0x0B && hex[2] == 0x0C, "BlobCodec: 大写 hex 解码（varchar 路径）");

        // ③ 0x0E/00：48B（旧实现 44B）
        byte[] leoReq = new byte[48];
        leoReq[10] = 0x11; leoReq[12] = 0x22; leoReq[19] = 0x33; leoReq[24] = 0x44;
        leoReq[32] = (byte)'A'; leoReq[39] = 0x55; leoReq[42] = 0x66;
        byte[] leo = CharacterHandler.BuildLeoFrame(leoReq, 3);
        Assert(leo.Length == 48, "0x0E/00: 定长 48B（旧实现 44B）");
        Assert(leo[6] == 0x00 && leo[8] == 0x0E, "0x0E/00: sub 00 / head 0E");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(leo.AsSpan(1, 4)) == 48, "0x0E/00: [1..4]=48");
        Assert(leo[43] == 3, "0x0E/00: [43]=Status");

        // ④ 0x10/53 与 0x10/81 的输入偏移
        var ptReq = new byte[72];
        ptReq[10] = (byte)'A'; ptReq[11] = (byte)'C'; ptReq[12] = (byte)'C';
        ptReq[21] = (byte)'N'; ptReq[22] = (byte)'M';
        ptReq[36] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(ptReq.AsSpan(40, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(ptReq.AsSpan(44, 4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(ptReq.AsSpan(48, 4), 3);
        BinaryPrimitives.WriteInt64LittleEndian(ptReq.AsSpan(56, 8), 9);
        BinaryPrimitives.WriteInt64LittleEndian(ptReq.AsSpan(64, 8), 0x1122334455667788L);
        var pt = CPlayTimeEventSaveHandler.ParseRequest(ptReq);
        Assert(pt.Ci == 0x1122334455667788L, "0x10/53: Ci @64");
        Assert(pt.RoundPlay == 1 && pt.RoundComplete == 2, "0x10/53: roundPlay@40 / roundComplete@44");
        Assert(pt.RewardState == 3, "0x10/53: rewardState@48");
        Assert(pt.AccumulateTime == 9, "0x10/53: accumulateTime i64@56");
        Assert(pt.Flag == 1, "0x10/53: flag@36");
        Assert(pt.Account == "ACC" && pt.Name == "NM", "0x10/53: Account@10 / Name@21");

        byte[] qgReq = new byte[56];
        qgReq[12] = (byte)'A'; qgReq[13] = (byte)'C'; qgReq[14] = (byte)'C';
        qgReq[23] = (byte)'N'; qgReq[24] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(qgReq.AsSpan(36, 4), 5);
        BinaryPrimitives.WriteInt32LittleEndian(qgReq.AsSpan(40, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(qgReq.AsSpan(44, 4), 2);
        BinaryPrimitives.WriteInt64LittleEndian(qgReq.AsSpan(48, 8), Ci);
        var qg = CQuestGuideSaveHandler.ParseRequest(qgReq);
        Assert(qg.QuestIndex == 5 && qg.State == 1 && qg.Objective == 2, "0x10/81: QuestIndex@36 / State@40 / Objective@44");
        Assert(qg.Account == "ACC" && qg.Name == "NM", "0x10/81: Account@12 / Name@23");
    }

    /// <summary>
    /// 2026-10-19 刀（ItemDropLimit）：原版三处 —— 装载 <c>sub_14004F680</c>、闸门 <c>sub_1400506C0</c>、
    /// 10s 清零块（<c>sub_14001E890</c>）。
    /// 锚：① 匹配段五条条件（Index / Level 下界 / IsSkill / IsSocket / MaxDrop）；
    /// ② 原版「物品是 Luck 时**跳过**规则 IsLuck 校验」这条怪癖；
    /// ③ 清零标志的跨日语义（同日只清一次、非本日清标志、下周同日再清）；
    /// ④ 0x07 的 80B 帧两态（拦截 [78]=1 / 正常 serial@36）。
    /// </summary>
    private static void VerifyItemDropLimit()
    {
        const string xml = """
            <ItemDropLimit Enabled="1">
              <ItemList DayOfWeek="4" DropType="10">
                <Item Index="7122" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5" Name="A"/>
                <Item Index="7639" Level="5" IsLuck="-1" IsSkill="1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="2" Name="B"/>
                <Item Index="8000" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="1" MaxDrop="1" Name="C"/>
                <Item Index="8100" Level="-1" IsLuck="0" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="1" Name="D"/>
                <Item Index="9000" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="0" Name="E"/>
              </ItemList>
              <ItemList DayOfWeek="5" DropType="3">
                <Item Index="1" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="1" Name="F"/>
              </ItemList>
            </ItemDropLimit>
            """;

        ItemDropLimitTable table = ItemDropLimitTable.Parse(xml);
        Assert(table.Enabled, "IDL: Enabled=1");
        Assert(table.LoadError is null, "IDL: 解析无错");
        Assert(table.RuleCount == 2, "IDL: 2 条 ItemList");
        Assert(table.EntryCount == 6, "IDL: 6 条 Item");

        byte[] noSocket = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        byte[] withSocket = [0x00, 0xFF, 0xFF, 0xFF, 0xFF];

        var a = table.Match(10, 7122, 15, isLuck: false, isSkill: false, isSetItem: false, isExeItem: false, noSocket);
        Assert(a is not null && a.MaxDrop == 5, "IDL: Level=-1 命中任意等级");
        Assert(table.Match(10, 7639, 5, false, true, false, false, noSocket) is not null, "IDL: Level>=5 + IsSkill 命中");
        Assert(table.Match(10, 7639, 6, false, true, false, false, noSocket) is null, "IDL: Level 5 < 实际 6 ⇒ 不命中");
        Assert(table.Match(10, 7639, 5, false, false, false, false, noSocket) is null, "IDL: 规则 IsSkill=1 而物品非 skill ⇒ 不命中");
        Assert(table.Match(10, 8000, 0, false, false, false, false, noSocket) is null, "IDL: 规则 IsSocket=1 而物品无孔 ⇒ 不命中");
        Assert(table.Match(10, 8000, 0, false, false, false, false, withSocket) is not null, "IDL: 有孔 ⇒ 命中");
        Assert(table.Match(10, 9999, 0, false, false, false, false, noSocket) is null, "IDL: 未登记 Index ⇒ 放行");
        Assert(table.Match(11, 7122, 0, false, false, false, false, noSocket) is null, "IDL: 未登记 DropType ⇒ 放行");
        // ★ 原版怪癖：物品是 Luck 时**整段跳过**规则 IsLuck 校验
        Assert(table.Match(10, 8100, 0, isLuck: false, false, false, false, noSocket) is null,
            "IDL: 规则 IsLuck=0 且物品非 luck ⇒ 要求规则 -1 ⇒ 不命中");
        Assert(table.Match(10, 8100, 0, isLuck: true, false, false, false, noSocket) is not null,
            "IDL: 物品是 luck ⇒ 跳过 IsLuck 校验 ⇒ 命中（原版怪癖）");
        Assert(table.Match(10, 9000, 0, false, false, false, false, noSocket)!.MaxDrop == 0, "IDL: MaxDrop=0 记录仍在");

        // 清零标志：2026-10-21 是周三（tm_wday=3 ⇒ DayOfWeek=4）；周四对应第二条（DayOfWeek=5）
        var wed = new DateTime(2026, 10, 21, 10, 0, 0);
        Assert(table.TakeDueRules(wed).Count == 1, "IDL: 周三 ⇒ DayOfWeek=4 那条到期");
        Assert(table.TakeDueRules(wed).Count == 0, "IDL: 同日第二次 ⇒ 不再清");
        Assert(table.TakeDueRules(wed.AddDays(1)).Count == 1, "IDL: 次日（周四）⇒ 只清 DayOfWeek=5 那条");
        Assert(table.TakeDueRules(wed.AddDays(2)).Count == 0, "IDL: 周五 ⇒ 两条都不到期");
        Assert(table.TakeDueRules(wed.AddDays(7)).Count == 1, "IDL: 下周三 ⇒ 第一条再次到期（跨日已复位）");

        // 0x07 帧两态
        var req = new byte[80];
        req[10] = 0x11; req[12] = 0x22; req[19] = 0x33; req[24] = 0x44;
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(36, 2), 7122);
        req[38] = 9; req[40] = 1; req[41] = 0; req[43] = 0; req[46] = 0; req[74] = 10;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(32, 4), 0x0A0B0C0D);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(44, 4), 0x01020304);
        req[48] = 0x05; req[49] = 0x06; req[53] = 0x07; req[56] = 0x08; req[60] = 0x09;
        req[64] = 0x0A; req[66] = 0x0B; req[68] = 0x0C; req[72] = 0x0D;

        var parsed = CItemSerialHandler.ParseRequest(req);
        Assert(parsed.DropType == 10 && parsed.Index == 7122 && parsed.Level == 9, "0x07: DropType@74 / Index@36 / Level@38");
        Assert(parsed.IsSkill && !parsed.IsLuck, "0x07: IsSkill@40 / IsLuck@41");

        byte[] blocked = CItemSerialHandler.BuildFrame(req, 0, blocked: true);
        Assert(blocked.Length == 80, "0x07: 定长 80B");
        Assert(blocked[6] == 0x00 && blocked[8] == 0x07, "0x07: sub 00 / head 07");
        Assert(blocked[78] == 1, "0x07: 拦截态 [78]=1");
        Assert(blocked[40] == req[36] && blocked[41] == req[37], "0x07: 拦截态 [40..41]=Index");
        Assert(blocked[36] == 0 && blocked[37] == 0, "0x07: 拦截态不写 serial");

        byte[] normal = CItemSerialHandler.BuildFrame(req, 0x1122334455667788L, blocked: false);
        Assert(normal[78] == 0, "0x07: 正常态 [78]=0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(normal.AsSpan(36, 4)) == unchecked((int)0x55667788L),
            "0x07: [36..39]=serial 低 32 位");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(normal.AsSpan(32, 4)) == 0x0A0B0C0D, "0x07: [32..35]=req+32");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(normal.AsSpan(48, 4)) == 0x01020304, "0x07: [48..51]=req+44");
        Assert(normal[52] == 0x05 && normal[53] == 0x06, "0x07: [52]=req+48 / [53..56]=req+49");
        Assert(normal[57] == 0x07 && normal[60] == 0x08 && normal[64] == 0x09, "0x07: [57]/[60]/[64] 三处");
        Assert(normal[70] == 0x0B && normal[72] == 0x0C && normal[76] == 0x0D, "0x07: [70]/[72]/[76] 三处");
    }

    /// <summary>
    /// 2026-10-19 刀（ITL 赛季结算）：<c>0x77/09</c> 的纯函数核心 ——
    /// 请求偏移（Year@12 … LeagueElement@36）· 稠密名次（同分并列 / &lt;1 记 0）·
    /// 升降级映射（名次 1/2 升一层、5 降一层且下限 0、其余不动）。
    /// </summary>
    private static void VerifyLabyrinthSettlement()
    {
        var req = new byte[40];
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(12, 4), 2026);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(16, 4), 10);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(20, 4), 19);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(24, 4), 5);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(28, 4), 3);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(32, 4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(36, 4), 7);

        var r = LabyrinthSettlement.ParseRequest(req);
        Assert(r.Year == 2026 && r.Month == 10 && r.Day == 19, "0x77/09: Year@12 / Month@16 / Day@20");
        Assert(r.Week == 5 && r.LeagueType == 3 && r.LeaguePlayType == 2 && r.LeagueElement == 7,
            "0x77/09: Week@24 / Type@28 / Play@32 / Element@36");

        int[] ranks = LabyrinthSettlement.ComputeDenseRanks(new long[] { 100, 100, 50, 0 });
        Assert(ranks[0] == 1 && ranks[1] == 1 && ranks[2] == 2 && ranks[3] == 0,
            "ITL: 稠密名次 100/100/50/0 ⇒ 1/1/2/0（同分并列 + <1 记 0）");
        ranks = LabyrinthSettlement.ComputeDenseRanks(new long[] { 5, 4, 3, 2, 1 });
        Assert(ranks[0] == 1 && ranks[4] == 5, "ITL: 无同分 ⇒ 1..5");
        ranks = LabyrinthSettlement.ComputeDenseRanks(new long[] { 0, 0 });
        Assert(ranks[0] == 0 && ranks[1] == 0, "ITL: 全 0 分 ⇒ 名次全 0");

        Assert(LabyrinthSettlement.TargetLeagueType(1, 0) == 1, "ITL: 名次 1 ⇒ 升一层");
        Assert(LabyrinthSettlement.TargetLeagueType(2, 2) == 3, "ITL: 名次 2 ⇒ 升一层");
        Assert(LabyrinthSettlement.TargetLeagueType(5, 3) == 2, "ITL: 名次 5 ⇒ 降一层");
        Assert(LabyrinthSettlement.TargetLeagueType(5, 1) == 0, "ITL: 名次 5 且当前 1 ⇒ 降到 0（下限）");
        Assert(LabyrinthSettlement.TargetLeagueType(5, 0) == 0, "ITL: 名次 5 且当前 0 ⇒ 仍 0");
        Assert(LabyrinthSettlement.TargetLeagueType(3, 1) == -1, "ITL: 名次 3 ⇒ 不动");
        Assert(LabyrinthSettlement.TargetLeagueType(4, 2) == -1, "ITL: 名次 4 ⇒ 不动");
        Assert(LabyrinthSettlement.TargetLeagueType(0, 1) == -1, "ITL: 名次 0 ⇒ 不动");
    }

    /// <summary>
    /// 2026-10-19：0xE0 公会族 —— op48/op49 回帧布局、公会名校验、内存表增删。
    ///
    /// <para>帧偏移来源：op48 <c>FUN_140043D90</c>（基址 0x78）、op49 <c>FUN_140044050</c>（基址 0x48）；
    /// 每个 <c>local_XX</c> 的帧内偏移 = 基址 − XX。</para>
    /// </summary>
    private static void VerifyGuildFramesAndRegistry()
    {
        var req = new byte[0x41];
        byte[] name = Encoding.ASCII.GetBytes("GUILDX");
        byte[] master = Encoding.ASCII.GetBytes("MASTER");
        Array.Copy(name, 0, req, 10, name.Length);
        Array.Copy(master, 0, req, 0x13, master.Length);
        for (int i = 0; i < 32; i++) req[0x1E + i] = (byte)(0xA0 + i);   // mark
        req[0x12] = 0x33; req[0x14] = 0x44;
        req[0x3E] = 0x11; req[0x3F] = 0x22;
        req[0x40] = 0x02;                                                 // guild type
        for (int i = 0; i < 8; i++) req[0x0C + i] = (byte)(0x50 + i);     // delete echo block
        for (int i = 0; i < 4; i++) req[0x1C + i] = (byte)(0x70 + i);

        byte[] create = GuildFrames.BuildCreateFrame(req, 1, 7);
        Assert(create.Length == 72, "0xE0/48: 定长 72B");
        Assert(create[0] == 0x38 && create[5] == 0xF9 && create[6] == 0x00 && create[7] == 0x30 && create[8] == 0xE0,
            "0xE0/48: 头 38 · F9 · sub 00 · tag 30 · head E0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(create.AsSpan(1, 4)) == 72, "0xE0/48: [1..4]=72");
        Assert(create[10] == 1 && create[11] == 1, "0xE0/48: [10]=result 1 · [11]=origin 1");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(create.AsSpan(12, 4)) == 7, "0xE0/48: [12..15]=Number");
        Assert(create[16] == req[0x3E] && create[17] == req[0x3F], "0xE0/48: [16][17]=req[0x3e][0x3f]");
        Assert(create[18] == req[0x13] && create[24] == req[0x19], "0xE0/48: [18..24]=req[0x13..0x19]");
        Assert(create[25] == req[0x1A] && create[28] == req[0x1D], "0xE0/48: [25..28]=req[0x1a..0x1d]");
        Assert(create[29] == (byte)'G' && create[36] == req[17], "0xE0/48: [29..36]=req[10..17]（公会名）");
        Assert(create[37] == req[0x12], "0xE0/48: [37]=req[0x12]");
        Assert(create[38] == req[0x1E] && create[53] == req[0x2D], "0xE0/48: [38..53]=req[0x1e..0x2d]");
        Assert(create[54] == req[0x2E] && create[69] == req[0x3D], "0xE0/48: [54..69]=req[0x2e..0x3d]");
        Assert(create[70] == 0x02, "0xE0/48: [70]=req[0x40]（guild type）");

        byte[] del = GuildFrames.BuildDeleteFrame(req, 2);
        Assert(del.Length == 34, "0xE0/49: 定长 34B");
        Assert(del[0] == 0x38 && del[5] == 0xF9 && del[7] == 0x31 && del[8] == 0xE0, "0xE0/49: 头 tag 31 / head E0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(del.AsSpan(1, 4)) == 34, "0xE0/49: [1..4]=34");
        Assert(del[10] == 2 && del[11] == 1, "0xE0/49: [10]=result 2（CS 拒绝）· [11]=origin 1");
        Assert(del[12] == req[10] && del[13] == req[11], "0xE0/49: [12][13]=req[10][11]");
        Assert(del[14] == req[0x0C] && del[21] == req[0x13], "0xE0/49: [14..21]=req[0x0c..0x13]");
        Assert(del[22] == req[0x14], "0xE0/49: [22]=req[0x14]");
        Assert(del[23] == req[0x15] && del[29] == req[0x1B], "0xE0/49: [23..29]=req[0x15..0x1b]");
        Assert(del[30] == req[0x1C] && del[33] == req[0x1F], "0xE0/49: [30..33]=req[0x1c..0x1f]");

        Assert(GuildFrames.IsValidGuildName(Encoding.ASCII.GetBytes("GUILD")), "公会名: 普通名通过");
        Assert(!GuildFrames.IsValidGuildName(Encoding.ASCII.GetBytes("AB CD")), "公会名: 空格（0x20）拒绝");
        Assert(!GuildFrames.IsValidGuildName(Encoding.ASCII.GetBytes("A\"B")), "公会名: 双引号（0x22）拒绝");
        Assert(!GuildFrames.IsValidGuildName(Encoding.ASCII.GetBytes("A'B")), "公会名: 单引号（0x27）拒绝");
        Assert(GuildFrames.IsValidGuildName(Encoding.ASCII.GetBytes("A-B_1")), "公会名: 连字符/下划线通过");

        var reg = new GuildRegistry();
        Assert(!reg.Loaded, "GuildRegistry: 初始未装载");
        var g1 = new GuildRecord { Name = "G1", Number = 7, Type = 1 };
        g1.Members["M1"] = new GuildMemberRecord { Name = "M1", GuildName = "G1", Level = 1, Status = 128 };
        reg.AddGuild(g1);
        Assert(reg.HasGuild("G1") && reg.HasMember("M1"), "GuildRegistry: 增行后可按名查到公会/成员");
        Assert(reg.GuildCount == 1 && reg.MemberCount == 1, "GuildRegistry: 计数 1/1");
        var g2 = new GuildRecord { Name = "G2", Number = 8, Union = 7 };
        reg.AddGuild(g2);
        reg.ClearRelations(7);
        Assert(reg.TryGetGuild("G2", out var g2b) && g2b.Union == 0, "GuildRegistry: ClearRelations 清掉指向 7 的联盟");
        reg.RemoveGuild("G1");
        Assert(!reg.HasGuild("G1") && !reg.HasMember("M1"), "GuildRegistry: 删公会连带删成员");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }
    }
}
