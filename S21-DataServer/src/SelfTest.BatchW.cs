using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// Batch W（2026-10-25）：文档 24 §3.2 的两条尾巴 ——
/// <c>0x28</c> QueryManager 的 5 条 F 轮疑留 + <c>0xFE</c> 兜底桩等价性。
///
/// <para>每条断言都挂在<b>纯函数</b>上（<see cref="CQueryManagerHandler"/> 的
/// <c>ApplyPatch30 / BuildFrame280009 / BuildFrame28000A / BuildBrowseRow / BuildFindRow /
/// LookupBrowseTailDword / RegisterResultCode / Upsert</c> 与 <see cref="CGenericStubHandler"/> 的
/// <c>FeHasRealDuty / FeOriginalSemantics</c>），不连 DB、不连网、不动全局表（GuildExtraDword 用例自带 try/finally 复原）。</para>
///
/// <para>取证锚点见 <see cref="CQueryManagerHandler"/> 类头（伪码行号 + <c>dump\DataServerU.exe</c> 反汇编 VA）。</para>
/// </summary>
internal static class SelfTestBatchW
{
    private const int RecA = CQueryManagerHandler.RecASize;      // 224
    private const int RecB = CQueryManagerHandler.RecBSize;      // 36
    private const int RecC = CQueryManagerHandler.RecCSize;      // 40

    public static void Run()
    {
        VerifyB710NotifyShape();       // 疑留① 0x03 b710 寄存器丢失
        VerifyBrowseTailDword();       // 疑留② 0xE4 [224..227]
        VerifyDirectoryFrames();       // 疑留③ 0x280009 / 0x28000A 帧映射
        VerifyPatch30ZeroExtend();     // 疑留④ 0x30 零扩展
        VerifyMapUpsertSemantics();    // 疑留⑤ 满表行为
        VerifyFindRowFromMapB();       // 顺带：0x28/07 检索表 = map B
        VerifyBrowseSubstringFilter(); // 0x28/01 = strstr 子串包含（不是精确相等排除）
        VerifyGuildAverageLevel();     // 2026-10-31 D3：0xE4 行尾 dword 的生产者算法（原版 +0x84 = 成员等级均值）
        VerifyRecAScatterLanding();    // 2026-11-02 `28-browse-one`：recA 散布建块的半字落点 + 0xE4 行映射
        VerifyNameCacheSessionLifetime(); // 2026-11-02：map A/B 的寿命 = 注册它的 GS 会话
        VerifyFeStubEquivalence();     // 0xFE 兜底桩等价性
    }

    // ---------- 2026-11-02：recA 建块的半字落点（A/B 定案，防回退） ----------

    /// <summary>
    /// 定案：伪码 <c>HIWORD(v558[3]) = *(_WORD*)(req+104)</c> 的真落点是 recA[62..63]，
    /// 不是按字面块内偏移读出的 recA[50..51]（那里由 <c>req[68..83] → recA[36..51]</c> 的 16 字节块说了算）。
    /// 证据：<c>build/ds-native-ab/20261102-023910_b88943</c>（标记 req[82..83]=41 42、req[104..105]=5A 5B
    /// ⇒ 原版浏览行 [39..40]=41 42、[62..63]=5A 5B）。本段同时钉住 0xE4 行的三段镜像偏移。
    /// </summary>
    private static void VerifyRecAScatterLanding()
    {
        var req = new byte[250];
        for (int i = 10; i < req.Length; i++) req[i] = (byte)(i % 7);
        req[82] = 0x41; req[83] = 0x42;         // 落 recA[50..51]（16 字节块尾部）
        req[104] = 0x5A; req[105] = 0x5B;       // 落 recA[62..63]（伪码 HIWORD 的真落点）
        req[55] = 0x43; req[75] = 0x44;         // 落 recA[23] / recA[43]
        req[92] = 0x45; req[100] = 0x46;        // 落 recA[60] / recA[61]

        var rec = new byte[CQueryManagerHandler.RecASize];
        CQueryManagerHandler.BuildRecAFromReq02(req, rec);
        Assert(rec[50] == 0x41 && rec[51] == 0x42, "建块: recA[50..51]=req[82..83]（16 字节块，非半字写入）");
        Assert(!(rec[50] == 0x5A && rec[51] == 0x5B), "建块: 反证「伪码字面落 recA[50..51]」的旧实现");
        Assert(rec[62] == 0x5A && rec[63] == 0x5B, "建块: recA[62..63]=req[104..105]（半字写入真落点）");
        Assert(rec[23] == 0x43 && rec[43] == 0x44, "建块: recA[23]=req[55]、recA[43]=req[75]");
        Assert(rec[60] == 0x45 && rec[61] == 0x46, "建块: recA[60]=req[92]、recA[61]=req[100]");

        byte[] row = CQueryManagerHandler.BuildBrowseRow(rec);
        Assert(row[39] == 0x41 && row[40] == 0x42, "0xE4 行: [39..40]←recA[50..51]");
        Assert(row[62] == 0x5A && row[63] == 0x5B, "0xE4 行: [62..63]←recA[62..63]");
        Assert(row[12] == 0x43 && row[32] == 0x44, "0xE4 行: [12]←recA[23]、[32]←recA[43]");
        Assert(row[60] == 0x45 && row[61] == 0x46, "0xE4 行: [60..61]←recA[60..61]");
    }

    // ---------- 2026-11-02：名字缓存的会话寿命 ----------

    /// <summary>
    /// 定案：同一 GS 会话内注册的 map A/B 条目对本会话可见，会话结束即收回（原版两处观测：
    /// 同会话二次注册回 -1；换会话浏览看不到）。断言收回只打击**本会话**的条目，别的连接不受影响。
    /// </summary>
    private static void VerifyNameCacheSessionLifetime()
    {
        string keyA = "ZZSelfTestA";
        string keyB = "ZZSelfTestB";
        var rec = new byte[CQueryManagerHandler.RecASize];
        var recB = new byte[CQueryManagerHandler.RecBSize];
        try
        {
            CQueryManagerHandler.UpsertOwned(CQueryManagerHandler.NameRegistry, CQueryManagerHandler.NameOwner, keyA, rec, 701);
            CQueryManagerHandler.UpsertOwned(CQueryManagerHandler.EntryRegistry, CQueryManagerHandler.EntryOwner, keyB, recB, 702);
            Assert(CQueryManagerHandler.NameRegistry.ContainsKey(keyA), "寿命: 注册后条目在表内");
            Assert(CQueryManagerHandler.DropSession(702) == 1, "寿命: 只收回 702 的条目（map B）");
            Assert(!CQueryManagerHandler.EntryRegistry.ContainsKey(keyB) && !CQueryManagerHandler.EntryOwner.ContainsKey(keyB),
                "寿命: 收回时记录与归属同批清除");
            Assert(CQueryManagerHandler.NameRegistry.ContainsKey(keyA), "寿命: 别的连接的 map A 条目不受影响");
            Assert(CQueryManagerHandler.DropSession(701) == 1, "寿命: 收回 701 的 map A 条目");
            Assert(!CQueryManagerHandler.NameRegistry.ContainsKey(keyA) && !CQueryManagerHandler.NameOwner.ContainsKey(keyA),
                "寿命: map A 记录与归属同批清除");
            Assert(CQueryManagerHandler.DropSession(701) == 0, "寿命: 重复收回是幂等空操作");

            // ★2026-11-02：map C 与 A/B 同寿命（`28-notify-mapc` A/B 量出旧目录不随会话收回
            //   ⇒ 下一会话的 0x70「查找 miss 才插」插不进去、定向通知永远发不出）。
            string keyC = "ZZSelfTestC";
            var recC = new byte[CQueryManagerHandler.RecCSize];
            Assert(CQueryManagerHandler.TryAddOwned(CQueryManagerHandler.ServerDirectory,
                CQueryManagerHandler.DirectoryOwner, keyC, recC, 703), "寿命: map C 首插成功");
            Assert(!CQueryManagerHandler.TryAddOwned(CQueryManagerHandler.ServerDirectory,
                CQueryManagerHandler.DirectoryOwner, keyC, recC, 704), "寿命: 同名第二会话不得覆盖（原版 0x70 查找命中就整段跳过）");
            Assert(CQueryManagerHandler.DropSession(703) == 1, "寿命: 收回 703 的 map C 条目");
            Assert(!CQueryManagerHandler.ServerDirectory.ContainsKey(keyC) && !CQueryManagerHandler.DirectoryOwner.ContainsKey(keyC),
                "寿命: map C 记录与归属同批清除");
            Assert(CQueryManagerHandler.TryAddOwned(CQueryManagerHandler.ServerDirectory,
                CQueryManagerHandler.DirectoryOwner, keyC, recC, 704), "寿命: 上一会话收回后新会话可重插（原版可见行为）");
            CQueryManagerHandler.RemoveOwned(CQueryManagerHandler.ServerDirectory, CQueryManagerHandler.DirectoryOwner, keyC);

            // ★2026-11-02：主侧把原版那**一张** map 拆成了 OfflineMap + ServerDirectory，寿命必须一致。
            //   `73-directed` 量出的缺陷就是只给后者配了收回 ⇒ OfflineMap 里的 ServerCode 停在死连接上、
            //   0x72 命中却定向不出帧乙。下面这四条把「两张表同一寿命」钉死。
            string keyO = "ZZSelfTestO";
            var recO = new byte[CQueryManagerHandler.RecCSize];
            Assert(CQueryManagerHandler.TryAddOwned(COfflineDataMapHandler.OfflineMap,
                COfflineDataMapHandler.OfflineMapOwner, keyO, recO, 705), "寿命: OfflineMap 首插成功");
            Assert(!CQueryManagerHandler.TryAddOwned(COfflineDataMapHandler.OfflineMap,
                COfflineDataMapHandler.OfflineMapOwner, keyO, recO, 706), "寿命: OfflineMap 同名不覆盖（与 map C 同形状）");
            Assert(CQueryManagerHandler.DropSession(705) == 1, "寿命: 收回 705 的 OfflineMap 条目");
            Assert(!COfflineDataMapHandler.OfflineMap.ContainsKey(keyO) && !COfflineDataMapHandler.OfflineMapOwner.ContainsKey(keyO),
                "寿命: OfflineMap 记录与归属同批清除（两张表同一寿命）");
            COfflineDataMapHandler.OfflineMap.TryRemove(keyO, out _);
        }
        finally
        {
            CQueryManagerHandler.RemoveOwned(CQueryManagerHandler.NameRegistry, CQueryManagerHandler.NameOwner, keyA);
            CQueryManagerHandler.RemoveOwned(CQueryManagerHandler.EntryRegistry, CQueryManagerHandler.EntryOwner, keyB);
        }
    }

    // ---------- 疑留①：0x03 → b710 的“寄存器丢失” ----------

    /// <summary>
    /// 定案：rcx 是死参数（b710/c0d0/b2c0 全不读），真实三参 = 名字1 键 / recB+0x0B 载荷 / type=2。
    /// 本段把 c0d0 的帧头字段钉死：src=recB 时 [48..55]=recB[11..18]、[56]=recB[19]，
    /// 并反证“旧实现 type=1 + src=recA 起点”会输出完全不同的载荷。
    /// </summary>
    private static void VerifyB710NotifyShape()
    {
        Assert(CQueryManagerHandler.B710NotifyType == 2, "0x03: b710 → c0d0 的 type 是常量 2（0x14004B758 mov r9d,2）");
        Assert(CQueryManagerHandler.B710NotifySrcOffset == 11, "0x03: 载荷源偏移 = recB+0x0B（0x14004B75E lea r8,[rbx+0x4b]）");
        Assert(CQueryManagerHandler.B710NotifySrcOffset == CQueryManagerHandler.RB_Name3, "0x03: 载荷源 = recB 名字3' 字段起点");

        byte[] recB = new byte[RecB];
        byte[] recC = MakeRecC();
        for (int i = 0; i < RecB; i++) recB[i] = (byte)(0xA0 + i);

        byte[] frame = new byte[CQueryManagerHandler.Frame280009Size];
        CQueryManagerHandler.BuildFrame280009(frame, recC, CQueryManagerHandler.B710NotifyType,
            recB, CQueryManagerHandler.B710NotifySrcOffset);

        for (int i = 0; i < 8; i++)
            Assert(frame[48 + i] == recB[11 + i], $"0x03: 0x280009 [48..55] = recB[11..18]（第 {i} 字节）");
        Assert(frame[56] == recB[19], "0x03: 0x280009 [56] = recB[19]（名字3'[8]）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(44)) == 2, "0x03: 0x280009 [44..47] = 2");

        // 反证：把载荷改成“recA 起点 + type=1”（旧实现）⇒ [48..56] 与 [44..47] 都不同。
        byte[] recA = new byte[RecA];
        for (int i = 0; i < 8; i++) recA[i] = (byte)(0x11 + i);
        byte[] oldFrame = new byte[CQueryManagerHandler.Frame280009Size];
        CQueryManagerHandler.BuildFrame280009(oldFrame, recC, 1, recA, 0);
        Assert(oldFrame[48] != frame[48] || oldFrame[49] != frame[49],
            "0x03: 旧实现（src=recA+0）载荷字节与定案不同 —— 反证修前确实是猜测值");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(oldFrame.AsSpan(44)) == 1, "0x03: 旧实现 type=1");
    }

    // ---------- 疑留②：0xE4 行 [224..227] ----------

    /// <summary>
    /// 定案：来源 = Guild 表（G_Name@+0x11）命中项 +0x84；空表 ⇒ 原版读未初始化栈 ⇒ 主侧落 0。
    /// 有表时按名字3 命中即取该 dword（不动全局表：局部表断言 + 全局表 try/finally 复原）。
    /// </summary>
    private static void VerifyBrowseTailDword()
    {
        var empty = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        Assert(CQueryManagerHandler.LookupBrowseTailDword("Knight", empty) == 0u,
            "0xE4: 空 Guild 表 ⇒ [224..227]=0（原版读未初始化栈的确定性等价）");

        var table = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            ["Knight"] = 0x11223344u,
            ["Mage"] = 0x55667788u,
        };
        Assert(CQueryManagerHandler.LookupBrowseTailDword("Knight", table) == 0x11223344u,
            "0xE4: 命中 Guild 项取 +0x84");
        Assert(CQueryManagerHandler.LookupBrowseTailDword("KNIGHT", table) == 0x11223344u,
            "0xE4: 匹配用 stricmp ⇒ 大小写不敏感");
        Assert(CQueryManagerHandler.LookupBrowseTailDword("Archer", table) == 0u,
            "0xE4: 未命中 ⇒ 0（原版 local_48 保持未赋值）");

        byte[] recA = new byte[RecA];
        PutName(recA, CQueryManagerHandler.RA_Name3, "Knight", CQueryManagerHandler.RA_Name3Len);
        byte[] row = CQueryManagerHandler.BuildBrowseRow(recA);
        Assert(row.Length == CQueryManagerHandler.BrowseRowSize, "0xE4: 行体 228B");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(row.AsSpan(224)) == 0u,
            "0xE4: 无生产者 ⇒ 行尾 dword = 0");

        // 全局表注入一次，确认取值路径真的接上了（然后复原，避免污染 integration-test）。
        int baseline = CQueryManagerHandler.GuildExtraDword.Count;
        try
        {
            CQueryManagerHandler.GuildExtraDword["Knight"] = 0xCAFEBABEu;
            byte[] row2 = CQueryManagerHandler.BuildBrowseRow(recA);
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(row2.AsSpan(224)) == 0xCAFEBABEu,
                "0xE4: 有生产者时行尾 dword = Guild 记录 +0x84");
            Assert(row2[0] == recA[0x0B], "0xE4: 行尾取值不影响 [0..223] 的既有映射");
        }
        finally
        {
            CQueryManagerHandler.GuildExtraDword.TryRemove("Knight", out _);
        }
        Assert(CQueryManagerHandler.GuildExtraDword.Count == baseline, "0xE4: 全局 Guild 表已复原");
    }

    // ---------- 2026-10-31 D3：0xE4 行尾 dword 的「生产者」算法 ----------

    /// <summary>
    /// 原版公会记录 <c>+0x84</c> 的唯一写点是 <c>FUN_14004A0D0</c>（L46492
    /// <c>*(int*)(record+0x84) = (int)((double)sum / (double)count)</c>），
    /// 采集窗口 = 前 <c>0x50</c>=80 个成员槽（L46403-46470，槽首字节非 0 才计），
    /// 槽值 = <c>Character.cLevel + MasterSkillTree.MasterLevel</c>（<c>FUN_140049F00</c>，缺行不累加）。
    /// 本用例钉住<b>算法</b>与<b>发布腿</b>（加/减成员即重算），不连 DB。
    /// </summary>
    private static void VerifyGuildAverageLevel()
    {
        Assert(GuildRegistry.ComputeAverageLevel(Array.Empty<int>()) == 0u,
            "+0x84: 0 名成员 ⇒ 0（原版 0.0/0.0=NaN，cvttsd2si 截断落 0）");
        Assert(GuildRegistry.ComputeAverageLevel(new[] { 100 }) == 100u,
            "+0x84: 单成员 ⇒ 自身值");
        Assert(GuildRegistry.ComputeAverageLevel(new[] { 80, 100, 111 }) == 97u,
            "+0x84: (80+100+111)/3 = 97（向零截断，非四舍五入）");
        Assert(GuildRegistry.ComputeAverageLevel(new[] { 460 + 65, 0 }) == 262u,
            "+0x84: 槽值 = cLevel+MasterLevel 之和（460+65 与 0 → 262）");

        var wide = new int[100];
        for (int i = 0; i < 80; i++) wide[i] = 10;
        for (int i = 80; i < wide.Length; i++) wide[i] = 900;   // 第 81 名起不进采集窗口
        Assert(GuildRegistry.ComputeAverageLevel(wide) == 10u,
            "+0x84: 只采前 80 名（0x50 槽上界；若全采会得到 92）");

        // 发布腿：GuildRegistry 装载后的加/减成员时机（原版 FUN_140049F00 → FUN_14004A0D0）。
        var reg = new GuildRegistry();
        reg.AddGuild(new GuildRecord { Name = "TailG", Number = 777 });
        int baseline = CQueryManagerHandler.GuildExtraDword.Count;
        try
        {
            reg.AddMember("TailG", new GuildMemberRecord { Name = "T1", GuildName = "TailG", LevelSum = 100 });
            Assert(CQueryManagerHandler.GuildExtraDword["TailG"] == 100u, "+0x84: 加 1 名(100) ⇒ 发布 100");

            reg.AddMember("TailG", new GuildMemberRecord { Name = "T2", GuildName = "TailG", LevelSum = 90 });
            Assert(CQueryManagerHandler.GuildExtraDword["TailG"] == 95u, "+0x84: 两名(100,90) ⇒ 重算 95");

            reg.RemoveMember("T1");
            Assert(CQueryManagerHandler.GuildExtraDword["TailG"] == 90u, "+0x84: 减员后重算 ⇒ 90");

            byte[] recA = new byte[RecA];
            PutName(recA, CQueryManagerHandler.RA_Name3, "TailG", CQueryManagerHandler.RA_Name3Len);
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(CQueryManagerHandler.BuildBrowseRow(recA).AsSpan(224)) == 90u,
                "+0x84: 生产者的值真的进到 0xE4 行 [224..227]");
        }
        finally
        {
            CQueryManagerHandler.GuildExtraDword.TryRemove("TailG", out _);
        }
        Assert(CQueryManagerHandler.GuildExtraDword.Count == baseline, "+0x84: 用例已复原全局 Guild 表");
    }

    // ---------- 疑留③：0x280009 / 0x28000A 的乱序-重叠映射 ----------

    /// <summary>
    /// 定案映射表（两帧共用），recC[i] 用 0x40+i 做指纹，逐字节核对：
    /// [10..11]=recC[32..33] · [12..19]=recC[11..18] · [19..22]=recC[18..21] · [24..31]=recC[24..31] ·
    /// [32..39]=recC[0..7] · [39..42]=recC[7..10] · [44..47]=0（0x28000A）/ type（0x280009）。
    /// [19]/[39] 是“重叠同值字节”（原版先 8B 后 4B 两次写），这是“反编译乱序”的全部来源。
    /// 同时这是 0x280009 漏写 [12..18] 的回归断言。
    /// </summary>
    private static void VerifyDirectoryFrames()
    {
        byte[] recC = MakeRecC();

        // ---- 0x28000A（48B）----
        byte[] f2 = new byte[CQueryManagerHandler.Frame28000ASize];
        CQueryManagerHandler.BuildFrame28000A(f2, recC);
        Assert(f2.Length == 48, "0x28000A: 帧长 48B");

        for (int i = 0; i < 2; i++)
            Assert(f2[10 + i] == recC[32 + i], $"0x28000A: [10..11] = recC[32..33]（第 {i} 字节）");
        for (int i = 0; i < 8; i++)
            Assert(f2[12 + i] == recC[11 + i], $"0x28000A: [12..19] = recC[11..18]（第 {i} 字节）");
        for (int i = 0; i < 4; i++)
            Assert(f2[19 + i] == recC[18 + i], $"0x28000A: [19..22] = recC[18..21]（第 {i} 字节）");
        for (int i = 0; i < 8; i++)
            Assert(f2[24 + i] == recC[24 + i], $"0x28000A: [24..31] = recC[24..31]（第 {i} 字节）");
        for (int i = 0; i < 8; i++)
            Assert(f2[32 + i] == recC[i], $"0x28000A: [32..39] = recC[0..7]（第 {i} 字节）");
        for (int i = 0; i < 4; i++)
            Assert(f2[39 + i] == recC[7 + i], $"0x28000A: [39..42] = recC[7..10]（第 {i} 字节）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f2.AsSpan(44)) == 0, "0x28000A: [44..47]=0");
        Assert(f2[23] == 0 && f2[43] == 0, "0x28000A: [23]/[43] 原版不写 ⇒ 0（栈残留漂移）");
        Assert(f2[19] == recC[18] && f2[39] == recC[7], "0x28000A: [19]/[39] 为重叠同值字节（乱序来源）");

        // ---- 0x280009（64B）----
        byte[] src = new byte[RecB];
        for (int i = 0; i < RecB; i++) src[i] = (byte)(0x80 + i);
        byte[] f9 = new byte[CQueryManagerHandler.Frame280009Size];
        CQueryManagerHandler.BuildFrame280009(f9, recC, 1, src, 11);
        Assert(f9.Length == 64, "0x280009: 帧长 64B");

        for (int i = 0; i < 8; i++)
            Assert(f9[12 + i] == recC[11 + i],
                $"0x280009: [12..19] = recC[11..18]（第 {i} 字节）—— 修前整段漏写，本断言即回归钉");
        Assert(f9[12] != 0, "0x280009: [12] 非 0（漏写时该字节恒 0，GS 侧收到截断名）");
        for (int i = 0; i < 8; i++)
            Assert(f9[32 + i] == recC[i], $"0x280009: [32..39] = recC[0..7]（第 {i} 字节）");
        for (int i = 0; i < 8; i++)
            Assert(f9[48 + i] == src[11 + i], $"0x280009: [48..55] = *(u64*)(src+off)（第 {i} 字节）");
        Assert(f9[56] == src[19], "0x280009: [56] = src[off+8]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f9.AsSpan(44)) == 1, "0x280009: [44..47] = type");
        Assert(f9[57] == 0 && f9[63] == 0, "0x280009: [57..63] 原版不写 ⇒ 0");

        // 目的 ServerCode = recC[34..35]（0x14004BFEF / 0x14004C10A 的 r9w），与 [10..11] 的 recC[32..33] 是两个字段
        ushort echoPair = BinaryPrimitives.ReadUInt16LittleEndian(f9.AsSpan(10));
        ushort serverCode = BinaryPrimitives.ReadUInt16LittleEndian(recC.AsSpan(34));
        Assert(echoPair == BinaryPrimitives.ReadUInt16LittleEndian(recC.AsSpan(32)), "0x280009: [10..11] = recC[32..33]（不是 ServerCode）");
        Assert(serverCode != echoPair, "0x280009: ServerCode(recC[34..35]) 与回显 [10..11] 不同源 —— 妙用同一 recC 的不同偏移");
    }

    // ---------- 疑留④：0x30 零扩展 ----------

    /// <summary>
    /// 定案：recA[72..75] = u16 零扩展自 req[44..45]（0x14002DF6F movzx + 0x14002DF73 mov dword）。
    /// 关键反证：req[45]=0xFF 时高位是 00 00 而不是 FF FF（排除符号扩展）；且确实是 4B 写（排除 2B 写）。
    /// </summary>
    private static void VerifyPatch30ZeroExtend()
    {
        byte[] recA = new byte[RecA];
        byte[] req = new byte[64];
        req[43] = 0x11;
        req[44] = 0x34;
        req[45] = 0x12;
        req[46] = 0x22;
        req[47] = 0x33;
        CQueryManagerHandler.ApplyPatch30(recA, req);
        Assert(recA[61] == 0x11, "0x30: recA[61] = req[43]");
        Assert(recA[62] == 0x22, "0x30: recA[62] = req[46]");
        Assert(recA[84] == 0x33, "0x30: recA[84] = req[47]");
        Assert(recA[72] == 0x34 && recA[73] == 0x12 && recA[74] == 0 && recA[75] == 0,
            "0x30: recA[72..75] = 34 12 00 00（u16 小端 + 零扩展 4B）");

        byte[] recA2 = new byte[RecA];
        byte[] req2 = new byte[64];
        req2[44] = 0x00;
        req2[45] = 0xFF;   // 符号扩展会写 FF FF
        CQueryManagerHandler.ApplyPatch30(recA2, req2);
        Assert(recA2[74] == 0 && recA2[75] == 0,
            "0x30: req[45]=0xFF 时 recA[74..75] 仍为 0 ⇒ 零扩展（非符号扩展）");

        // 相邻字节不被踩：只写 61/62/72..75/84
        byte[] recA3 = new byte[RecA];
        for (int i = 0; i < RecA; i++) recA3[i] = (byte)i;
        byte[] snapshot = (byte[])recA3.Clone();
        CQueryManagerHandler.ApplyPatch30(recA3, req);
        int changed = 0;
        for (int i = 0; i < RecA; i++) if (recA3[i] != snapshot[i]) changed++;
        Assert(changed == 7, $"0x30: 恰好写 7 字节（61/62/72/73/74/75/84），实际变动 {changed}");
        Assert(recA3[63] == snapshot[63] && recA3[71] == snapshot[71] && recA3[76] == snapshot[76],
            "0x30: 相邻字节（63/71/76）不被踩");
    }

    // ---------- 0x28/01：sub_14004BB30 的过滤是 strstr 子串包含 ----------

    /// <summary>
    /// 一手锚点：`sub_14004BB30` 的 `if (!strstr((char*)node + 75, SubStr)) goto LABEL_14;`
    /// （node+75 = recA+0x0B = 名字2）。空串 ⇒ strstr 命中全部；区分大小写。
    /// 旧实现按 `stricmp(...)==0 → 跳过` 写反了包含/排除方向，且忽略了“部分匹配”。
    /// </summary>
    private static void VerifyBrowseSubstringFilter()
    {
        GbkInit.Ensure();
        var gbk = Encoding.GetEncoding("GBK");
        byte[] rec = new byte[RecA];
        gbk.GetBytes("GuildAlpha").CopyTo(rec, CQueryManagerHandler.RA_Name2);

        Assert(CQueryManagerHandler.BrowseFilterMatches(rec, gbk.GetBytes("Guild")),
            "0x28/01: 搜索 Guild 命中 GuildAlpha（strstr 子串包含；旧实现精确相等会漏掉）");
        Assert(CQueryManagerHandler.BrowseFilterMatches(rec, gbk.GetBytes("Alpha")),
            "0x28/01: 搜索 Alpha 命中 GuildAlpha");
        Assert(!CQueryManagerHandler.BrowseFilterMatches(rec, gbk.GetBytes("alpha")),
            "0x28/01: strstr 区分大小写（alpha 不命中 Alpha）");
        Assert(!CQueryManagerHandler.BrowseFilterMatches(rec, gbk.GetBytes("Beta")),
            "0x28/01: 不含则过滤掉");
        Assert(CQueryManagerHandler.BrowseFilterMatches(rec, Array.Empty<byte>()),
            "0x28/01: 空搜索串 ⇒ strstr(hay, \"\") 命中全部");

        byte[] cn = new byte[RecA];
        gbk.GetBytes("测试盟").CopyTo(cn, CQueryManagerHandler.RA_Name2);   // C2 E2 CA D4 C3 C9
        Assert(CQueryManagerHandler.BrowseFilterMatches(cn, gbk.GetBytes("试")),
            "0x28/01: GBK 名字内整字子串命中");
        Assert(!CQueryManagerHandler.BrowseFilterMatches(cn, gbk.GetBytes("测盟")),
            "0x28/01: 非连续字节不命中（测盟 不是 测试盟 的子串）");
        // ★2026-11-02 A/B 回归：搜索串是**单个 GBK 尾字节**时，原版 strstr 按字节命中；
        //   旧的「string → GBK 字节」往返会把落单尾字节先解成 ? 再编回去 ⇒ 漏命中
        //   （`28-browse-gbktrail` 实测原版 1 行 / 我方 0 行）。
        Assert(CQueryManagerHandler.BrowseFilterMatches(cn, new byte[] { 0xD4 }),
            "0x28/01: 落单 GBK 尾字节按字节命中（与原版 strstr 同式，旧往返解码会漏）");
        Assert(!CQueryManagerHandler.BrowseFilterMatches(cn, new byte[] { 0xFF }),
            "0x28/01: 尾字节也不命中名字里没有的字节");
        Assert(CQueryManagerHandler.RawCString(new byte[] { 0x41, 0x00, 0x42 }, 0).Length == 1,
            "RawCString: C 字符串在首个 NUL 收口");
    }

    // ---------- 疑留⑤：满表行为 ----------

    /// <summary>
    /// 定案：无“满表”态 —— 同键覆盖、新键追加、无拒写、无第三个错误码。
    /// 断言：02 结果码只有 {0,-1}；同键 upsert 不增长计数；大表（原版 max_size 相距 10^17 量级）
    /// 依然照常插入/覆盖，不会返回任何“满”信号。
    /// </summary>
    private static void VerifyMapUpsertSemantics()
    {
        Assert(CQueryManagerHandler.RegisterResultCode(false) == 0, "满表⑤: 02 未命中 ⇒ [44..47]=0");
        Assert(CQueryManagerHandler.RegisterResultCode(true) == -1, "满表⑤: 02 重名 ⇒ [44..47]=-1（业务级，非‘满’）");

        var map = new System.Collections.Concurrent.ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[] first = new byte[RecB];
        first[0] = 0x01;
        byte[] second = new byte[RecB];
        second[0] = 0x02;

        CQueryManagerHandler.Upsert(map, "Alpha", first);
        Assert(map.Count == 1, "满表⑤: 新键插入");
        CQueryManagerHandler.Upsert(map, "Alpha", second);
        Assert(map.Count == 1, "满表⑤: 同键覆盖不增长计数（std::map[key]= 语义）");
        Assert(map["Alpha"][0] == 0x02, "满表⑤: 同键覆盖为新值");
        CQueryManagerHandler.Upsert(map, "alpha", second);
        Assert(map.Count == 1, "满表⑤: 键大小写归一（原版逐字节 tolower 后查表）");

        for (int i = 0; i < 2000; i++) CQueryManagerHandler.Upsert(map, "Name" + i, first);
        Assert(map.Count == 2001, "满表⑤: 2000 条追加全部成功（无容量上限、无拒写）");
        CQueryManagerHandler.Upsert(map, "Name1999", second);
        Assert(map["Name1999"][0] == 0x02 && map.Count == 2001, "满表⑤: 大表下同键仍走覆盖分支");
    }

    // ---------- 顺带：0x28/07 的行体来自 map B ----------

    /// <summary>
    /// 定案：0x28/07 遍历 map B（0x14002DD2B → 0x1400B2438），行 = recB[0..10] + recB[31] + recB[32..35]。
    /// 断言：行体逐字节等于 recB 的这三段；recA（map A）同名位置的值不会混进来。
    /// </summary>
    private static void VerifyFindRowFromMapB()
    {
        byte[] recB = new byte[RecB];
        for (int i = 0; i < RecB; i++) recB[i] = (byte)(0x40 + i);
        byte[] row = CQueryManagerHandler.BuildFindRow(recB);
        Assert(row.Length == 16, "0x28/07: 行体 16B");
        for (int i = 0; i < 11; i++)
            Assert(row[i] == recB[i], $"0x28/07: row[0..10] = recB[0..10]（第 {i} 字节）");
        Assert(row[11] == recB[CQueryManagerHandler.RB_Flag], "0x28/07: row[11] = recB[31]");
        for (int i = 0; i < 4; i++)
            Assert(row[12 + i] == recB[CQueryManagerHandler.RB_Level + i], $"0x28/07: row[12..15] = recB[32..35]（第 {i} 字节）");
        Assert(row[12] == recB[32] && recB.Length == 36, "0x28/07: 读到的最高偏移 = 35，与 recB 36B 边界吻合（map A 224B 不吻合该读法）");
    }

    // ---------- 0xFE 兜底桩等价性 ----------

    /// <summary>
    /// 定案：原版 case 0xFE 只有 0x00/0x01/0x02 三个分支体（0x1400328A0 / 0x1400328A5 / 0x1400328B0），
    /// 其余一切 sub 走 0x1400328AA <c>jne 0x1400329EF</c> ⇒ <c>mov eax,1; ret</c>（零 SQL、零回帧）。
    /// 三个真实分支在宿主均已精确键注册 ⇒ head 级兜底只覆盖 no-op 区，与原版等价。
    /// </summary>
    private static void VerifyFeStubEquivalence()
    {
        Assert(CGenericStubHandler.FeHasRealDuty(0x00), "0xFE: sub 0x00 有真实职责（RestoreOffline upsert）");
        Assert(CGenericStubHandler.FeHasRealDuty(0x01), "0xFE: sub 0x01 有真实职责（sub_140063C50 列表下发）");
        Assert(CGenericStubHandler.FeHasRealDuty(0x02), "0xFE: sub 0x02 有真实职责（DELETE RestoreOffline）");
        foreach (byte sub in new byte[] { 0x03, 0x04, 0x10, 0x28, 0x7F, 0xFD, 0xFE, 0xFF })
            Assert(!CGenericStubHandler.FeHasRealDuty(sub), $"0xFE: sub 0x{sub:X2} 是 no-op（原版 jne 0x1400329EF 直返 1）");

        Assert(CGenericStubHandler.FeOriginalSemantics(0x03).Contains("no-op"), "0xFE: no-op 语义文案可读（WARN/日志用）");
        Assert(CGenericStubHandler.FeOriginalSemantics(0x01).Contains("140063C50"), "0xFE: sub 01 语义带原版函数名");

        var stub = new CGenericStubHandler(0xFE, null!, null!);
        Assert(stub.Head == 0xFE, "0xFE: 桩的 head = 0xFE");
        Assert(stub.SubHead is null, "0xFE: 桩是 head 级通配（SubHead=null），故只兜 no-op 区");
    }

    // ---------- 工具 ----------

    /// <summary>recC 指纹：recC[i] = 0x40 + i（40B）。</summary>
    private static byte[] MakeRecC()
    {
        var recC = new byte[RecC];
        for (int i = 0; i < RecC; i++) recC[i] = (byte)(0x40 + i);
        return recC;
    }

    private static void PutName(byte[] buf, int off, string name, int max)
    {
        byte[] b = Encoding.ASCII.GetBytes(name);
        Array.Clear(buf, off, max);
        Array.Copy(b, 0, buf, off, Math.Min(b.Length, max - 1));
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Batch W: " + message);
    }
}
