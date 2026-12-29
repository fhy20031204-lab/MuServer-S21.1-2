using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using MuServer.DataServer.Handlers;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>
/// Batch X —— <b>2026-10-29 全量终裁轮</b>：把「有差·高」里经一手伪码复核确认的真缺陷钉死。
/// 锚点：
/// <list type="number">
/// <item><c>FUN_14004F1A0</c> :50365-50376 —— 0x0F/04 扣点比较是 <b>uint</b>，负 want 不得反向加币。</item>
/// <item><c>sub_140026600</c> :26404-26407 —— 0x87 回帧 [12..15]=result、[16..17]=MapSvrGroup。</item>
/// <item><c>sub_140061560</c> 栈帧 —— 0x10/52 的 [10..20]/[32..35]/[36]/[37]/[38]/[40..47]/[48]。</item>
/// <item><c>FUN_14001A1C0</c> :18535-18536 —— 0x86 结果行 8B 名字 + 4B csGuildID。</item>
/// <item><c>FUN_140009BB0</c> :7310-7317 —— 0xF8/38 广播按 req[12..13] 过滤，112B 帧最多 5 条记录。</item>
/// <item>建角/改名共用的禁字符位图 <c>0x8500000000</c> —— 只含 <c>0x20/0x22/0x27</c>。</item>
/// <item><c>sub_1400296E0</c> case 0x24 :2521-2562 —— 整段无 <c>[6]</c> 读，0x24 是 head 级而非 0x24/00 精确键。</item>
/// <item><c>sub_1400296E0</c> case 75/76 @ <c>0x14002e94c</c>/<c>0x14002e7ed</c>（2026-10-30 一手反汇编，
/// 探针 <c>.ida-mcp/_ds_subgate/gate.json</c>）—— 0x4B/0x4C 是 <c>cmp [rsi+6],0 / jnz default</c> 窄门。</item>
/// </list>
/// </summary>
internal static class SelfTestBatchX
{
    public static void Run()
    {
        VerifyCashShopPointUnsignedDeduct();
        VerifySiegeGuildSetResponse();
        VerifyPlayTime52Frame();
        VerifyPlayTime54Frame();
        VerifyShortCashShopWhitelistFrameFields();
        VerifyUnionInfoRow();
        VerifyArcaWinBroadcastTarget();
        VerifyForbiddenCharBitmap();
        VerifySnsDataHeadWildcard();
        VerifyPartyMatchingFlags();
        VerifyNativeSubGateSilence();
        VerifyCharacterSnapshotFailureCodes();
        VerifyOfflineQueryFrameOrder();
        VerifyGlobalBroadcast20EchoWindow();
        VerifyDevsHeaderOwnershipAndStampGuard();
        VerifyBanChatWriteLeg();
        VerifyFavoriteWarpSaveGuardAndTransaction();
        VerifyMonsterSoulSaveEntryGuard();
        VerifySiegeStaleRowGates();
        VerifyArtifactSaveGuardAndBinaryBlob();
        VerifyPeriodicItemPerEntryIsolation();
        VerifyPersonalShopItemsRawBlob();
        VerifyLegacyRegistrationFrame();
        VerifyGensColIntTolerant();
        VerifyRenameResultIsFirstColumn();
        VerifyOfflineMapRemoval();
        VerifyShopAndArcaTransactions();
        VerifyRenameQueryResultColumn();
        VerifySelectProcTolerance();
        VerifySelectAuxLegChainTolerance();
        VerifySiege81ReadIntTolerance();
        VerifyDeathRecordsTransaction();
        VerifyEventChipsAndEntryLimit();
        VerifyIniBooleanAndFamilyGbk();
        VerifyAccountNameClampAndDevilEcho();
        VerifyCashShop0FDeductAndQuery();
        VerifyArcaAllMarkFailureFrame();
        VerifyArcaGbkTruncation();
        VerifyScalarTolerance();
        VerifyLowBatch2();
        VerifyBinarySlotBindingType();
        VerifySqlTemplateProbeFallbackAndBanMacBindings();
        VerifyLegacyC1RegistrationReply();
        VerifyHexDecodeByteArray();
        VerifyUnifiedWriteLegBinding();
    }

    // ── X1：0x0F/04 扣点 ──────────────────────────────────────────────────────
    private static void VerifyCashShopPointUnsignedDeduct()
    {
        Assert(CCashShopPointHandler.ResolveStatus(true, 100, 50) == 0,
            "X1: 0x0F/04 余额 100 扣 50 ⇒ status=0");
        Assert(CCashShopPointHandler.ResolveStatus(true, 50, 50) == 0,
            "X1: 0x0F/04 余额恰好够 ⇒ status=0（原版 `<` 语义）");
        Assert(CCashShopPointHandler.ResolveStatus(true, 49, 50) == 2,
            "X1: 0x0F/04 余额差 1 ⇒ status=2");
        Assert(CCashShopPointHandler.ResolveStatus(true, 100, -1) == 2,
            "X1: 0x0F/04 want=-1 按 uint 是 0xFFFFFFFF ⇒ status=2（旧实现会反向加币）");
        Assert(CCashShopPointHandler.ResolveStatus(false, -1, 0) == 1,
            "X1: 0x0F/04 无行 ⇒ status=1，不得与余额不足混算");
        Assert(CCashShopPointHandler.ApplyDeduction(100, 50) == 50,
            "X1: 0x0F/04 扣款 = WCoinP - want（uint 同式）");
        // ★ 在位实现（DataServerHost 注册的是 CCashShopPointHandler，不是 CCashShop0FHandler(0x0F,0x04)）
        // 的回帧字节形状此前没有任何针。[23] 与 [33..35] 是**原版栈填充**（伪码 local_60 起于 [24]、
        // local_54 起于 [36] ⇒ 两处一字节不写；且请求 [23]=0xF7 从不出现在回帧 ⇒ 也不回显）。
        // 2026-11-01 首跑三支恒 FF 曾误判「稳定⇒复现」而硬写 FF；2026-11-04 的 120 例轮同一二进制
        // 同一 norow 用例给 00 ⇒ 跨轮不稳 ⇒ 按本仓口径归零 + 出窗（与 0F/03 的 D-10 同一裁定）。
        byte[] pointReq = CashShop0FRequest(0x04, 30);
        for (int i = 19; i < 24; i++) pointReq[i] = (byte)(0xE0 + i);   // req[23]=0xF7
        byte[] point = CCashShopPointHandler.BuildResponse(pointReq, 2);
        Assert(point.Length == 40 && point[32] == 2
               && BinaryPrimitives.ReadInt32LittleEndian(point.AsSpan(36, 4)) == 30,
            "X1: 0x0F/04 在位回帧 40B / [32]=status / [36..39]=req[44..47]");
        Assert(point[23] == 0 && point[33] == 0 && point[34] == 0 && point[35] == 0
               && point.AsSpan(19, 4).SequenceEqual(pointReq.AsSpan(19, 4)),
            "X1: 0x0F/04 的 [23] 与 [33..35] 必须归 0（栈填充：硬写 FF 或把 req[23] 回显出去都当场红）");
    }

    // ── X2：0x87 回帧 ────────────────────────────────────────────────────────
    private static void VerifySiegeGuildSetResponse()
    {
        byte[] f = CSiegeGuildSetHandler.BuildResponse(0x1234, 1);
        Assert(f.Length == 20 && f[0] == 0x38 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 20,
            "X2: 0x87 回帧定长 20B");
        Assert(f[5] == 0xF9 && f[8] == 0x87, "X2: 0x87 回帧 [5]=F9 / [8]=87");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(12, 4)) == 1,
            "X2: 0x87 [12..15]=result（原版 v19@+12）");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(16, 2)) == 0x1234,
            "X2: 0x87 [16..17]=MapSvrGroup（原版 v20@+16；旧实现写 [10..11]）");
        Assert(f.AsSpan(10, 2).IndexOfAnyExcept((byte)0) < 0,
            "X2: 0x87 [10..11] 原版未写 ⇒ 0");
    }

    // ── X3：0x10/52 56B ──────────────────────────────────────────────────────
    private static void VerifyPlayTime52Frame()
    {
        var req = new byte[56];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x20 + i);

        byte[] hit = CPlayTimeEventHandler.Build52Frame(req, found: true, 3, 4, 0x0102030405060708L, 5);
        Assert(hit.Length == 56 && hit[0] == 0x38 && BinaryPrimitives.ReadInt32LittleEndian(hit.AsSpan(1, 4)) == 56,
            "X3: 0x10/52 定长 56B");
        Assert(hit.AsSpan(10, 11).SequenceEqual(req.AsSpan(10, 11)),
            "X3: 0x10/52 [10..20] = req[10..20]（原版 v24 11B 回显）");
        Assert(hit.AsSpan(32, 4).SequenceEqual(req.AsSpan(32, 4)),
            "X3: 0x10/52 [32..35] = req[32..35]（原版 v25）");
        Assert(hit[36] == 0, "X3: 0x10/52 [36]=notFound=0（有行）");
        Assert(hit[37] == 3 && hit[38] == 4 && hit[48] == 5,
            "X3: 0x10/52 [37]=roundPlay / [38]=roundComplete / [48]=rewardState");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(hit.AsSpan(40, 8)) == 0x0102030405060708L,
            "X3: 0x10/52 [40..47]=accumulateTime(i64)");
        Assert(hit.AsSpan(39, 1).IndexOfAnyExcept((byte)0) < 0 && hit.AsSpan(49, 7).IndexOfAnyExcept((byte)0) < 0,
            "X3: 0x10/52 [39] 与 [49..55] 原版未写 ⇒ 0");

        byte[] miss = CPlayTimeEventHandler.Build52Frame(req, found: false, 0, 0, 0, 0);
        Assert(miss[36] == 1 && miss.AsSpan(37, 19).IndexOfAnyExcept((byte)0) < 0,
            "X3: 0x10/52 无行 ⇒ [36]=1，四字段保持 0");
    }

    // ── X3b：0x10/54 40B 状态机帧（D-08 把发帧腿移出 try/catch 后补的针）──────
    private static void VerifyPlayTime54Frame()
    {
        var req = new byte[56];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x20 + i);

        byte[] f = CPlayTimeEventHandler.Build54Frame(req, state: 1);
        Assert(f.Length == 40 && f[0] == 0x38
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 40,
            "X3b: 0x10/54 定长 40B（旧实现误用 0x52 的 56B）");
        Assert(f[5] == 0xF9 && f[6] == 0x54 && f[8] == 0x10,
            "X3b: 0x10/54 [6]=54 / [8]=10");
        Assert(f.AsSpan(10, 11).SequenceEqual(req.AsSpan(10, 11)),
            "X3b: 0x10/54 [10..20] = req[10..20]（local_4e+uStack_47）");
        Assert(f.AsSpan(32, 4).SequenceEqual(req.AsSpan(32, 4)),
            "X3b: 0x10/54 [32..35] = req[32..35]（local_38）");
        Assert(f.AsSpan(21, 11).IndexOfAnyExcept((byte)0) < 0 && f.AsSpan(37, 3).IndexOfAnyExcept((byte)0) < 0,
            "X3b: 0x10/54 [21..31]/[37..39] 原版不写 ⇒ 0");
        foreach (byte s in new byte[] { 0, 1, 2, 3 })
            Assert(CPlayTimeEventHandler.Build54Frame(req, s)[36] == s,
                $"X3b: 0x10/54 [36]=状态码 {s}（1 同时覆盖\"无行\"与\"SQL 失败\"两腿）");
    }

    // ── X3c：0x18/10 短帧字段夹取（D-07，原版 93B 帧照回 1160B）────────────────
    private static void VerifyShortCashShopWhitelistFrameFields()
    {
        var b = new byte[93];
        for (int i = 0; i < b.Length; i++) b[i] = 0;
        b[84] = 0x02; b[85] = 0; b[88] = 0x07; b[92] = 0x03;   // page=2 · InvType=7 · count 只有 1 个字节在场
        Assert(CCashShop18Handler.ReadInt32Clamped(b, 84) == 2,
            "X3c: D-07 93B 帧 page 取 req[84..87]（缺的字节补 0，不抛越界）");
        Assert(CCashShop18Handler.ReadInt32Clamped(b, 92) == 3,
            "X3c: D-07 93B 帧 listCount 只读到 req[92] 一字节 ⇒ 3（旧实现 BitConverter 直接抛）");
        Assert(CCashShop18Handler.ReadInt32Clamped(b, 100) == 0 &&
               CCashShop18Handler.ReadInt32Clamped(new byte[23], 84) == 0,
            "X3c: D-07 字段整段不在帧内 ⇒ 0（不得静默吞帧，仍发 1160B）");
        var full = new byte[100];
        BinaryPrimitives.WriteInt32LittleEndian(full.AsSpan(92, 4), 0x01020304);
        Assert(CCashShop18Handler.ReadInt32Clamped(full, 92) == 0x01020304,
            "X3c: D-07 满帧取值与 BitConverter.ToInt32 同形（夹取不改长帧语义）");
    }

    // ── X25：选角辅助腿逐腿容错（D-02）─────────────────────────────────────────
    private static void VerifySelectAuxLegChainTolerance()
    {
        // 夹具：ExtWarehouse 腿整腿失败（缺表等价），其余腿正常。
        var calls = new List<string>();
        var db = new Gap26ScriptDb(c =>
        {
            calls.Add(c.Sql);
            if (c.Sql.Contains("ExtWarehouse", StringComparison.Ordinal))
                throw new InvalidOperationException("scripted missing table AccountCharacter.ExtWarehouse");
            if (c.Sql.Contains("MasterLevel", StringComparison.Ordinal)) return (object?)7;
            if (c.Sql.Contains("DngPvP", StringComparison.Ordinal)) return (object?)999;
            return (object?)1;
        });
        using var conn = db.Create();
        var resp = new byte[MuServer.Protocol.CharacterWireLayout.SelectLength];
        string dir = Path.Combine(Path.GetTempPath(), "MuDataServer.D02", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(dir);
        Task<bool> Leg(string name, Func<Task> body) =>
            CCharacterSelectHandler.TryLegAsync(log, "0x04", name, body);

        bool okExt = Leg("ExtWarehouse", () => CCharacterSelectHandler.FillExtWarehouseAsync(conn, "acct", resp, CancellationToken.None))
            .GetAwaiter().GetResult();
        bool okMaster = Leg("MasterLevel", () => CCharacterSelectHandler.FillMasterLevelAsync(conn, "Hero", resp, CancellationToken.None))
            .GetAwaiter().GetResult();
        bool okDng = Leg("DngPvP", () => CCharacterSelectHandler.FillDngPvPointAsync(conn, "acct", "Hero", resp, CancellationToken.None))
            .GetAwaiter().GetResult();
        bool okIdc = Leg("GameIDC", () => CCharacterSelectHandler.WriteGameIdcAsync(conn, "acct", "Hero", CancellationToken.None))
            .GetAwaiter().GetResult();

        Assert(!okExt && okMaster && okDng && okIdc,
            "D-02: 前腿失败必须只返回 false，后腿照走（旧实现整条链被外层 catch 吃掉）");
        Assert(resp[7421] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(resp.AsSpan(48, 2)) == 7,
            "D-02: 失败腿字段保持默认 0、成功腿字段照常落帧");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(
                   resp.AsSpan(MuServer.Protocol.CharacterWireLayout.DngPvpPoint, 4)) == 999,
            "D-02: DngPvP.Point 在 ExtWarehouse 失败后仍落帧");
        Assert(calls.Exists(s => s.Contains("UPDATE AccountCharacter SET GameIDC", StringComparison.Ordinal)),
            "D-02: GameIDC 尾腿不再被前腿异常吞掉");

        // 尾腿失败也不能抛出（外层 catch 只该收主查询，不该收单腿）。
        var db2 = new Gap26ScriptDb(c => c.Sql.Contains("UPDATE AccountCharacter SET GameIDC", StringComparison.Ordinal)
            ? throw new InvalidOperationException("scripted write failure") : (object?)0);
        using var conn2 = db2.Create();
        Assert(!Leg("GameIDC", () => CCharacterSelectHandler.WriteGameIdcAsync(conn2, "acct", "Hero", CancellationToken.None))
                .GetAwaiter().GetResult(),
            "D-02: 写腿失败 ⇒ false + 不抛出（主帧仍由发帧腿无条件外发）");
    }

    // ── X4：0x86 结果行 ──────────────────────────────────────────────────────
    private static void VerifyUnionInfoRow()
    {
        byte[] row = CSiegeGuildUnionInfoHandler.BuildUnionRow("测试ABC", unchecked((int)0x11223344));
        Assert(row.Length == 12, "X4: 0x86 结果行定长 12B");
        Assert(row.AsSpan(0, 4).SequenceEqual(new byte[] { 0xB2, 0xE2, 0xCA, 0xD4 }),
            "X4: 0x86 行 [0..3]=GUILD_NAME 前 4B（GBK）");
        Assert(row[4] == (byte)'A' && row[5] == (byte)'B' && row[6] == (byte)'C' && row[7] == 0,
            "X4: 0x86 行 [4..7]=名字余下字节（名字最多 8B）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(row.AsSpan(8, 4)) == unchecked((int)0x11223344),
            "X4: 0x86 行 [8..11]=请求记录 [off+8..11] 的 csGuildID（旧实现恒 0）");

        byte[] longName = CSiegeGuildUnionInfoHandler.BuildUnionRow("ABCDEFGHIJ", 7);
        Assert(longName[7] == (byte)'H' && BinaryPrimitives.ReadInt32LittleEndian(longName.AsSpan(8, 4)) == 7,
            "X4: 0x86 行名字截到 8B，不挤占 [8..11]");
    }

    // ── X5：0xF8/38 广播目标 ────────────────────────────────────────────────
    private static void VerifyArcaWinBroadcastTarget()
    {
        Assert(CArcaWinGuildInsertHandler.ClampRecordCount(0) == 0
               && CArcaWinGuildInsertHandler.ClampRecordCount(5) == 5,
            "X5: 0xF8/38 count 0..5 原样");
        Assert(CArcaWinGuildInsertHandler.ClampRecordCount(6) == 5
               && CArcaWinGuildInsertHandler.ClampRecordCount(255) == 5,
            "X5: 0xF8/38 count>5 钳到 5（112B 帧容量）");

        var req = new byte[40];
        req[12] = 0x34; req[13] = 0x12;
        Assert(CArcaWinGuildInsertHandler.TargetGroup(req) == 0x1234,
            "X5: 0xF8/38 广播过滤键 = req[12..13]（原版 :7313）");
    }

    // ── X6：CheckTextSyntax 位图 ─────────────────────────────────────────────
    private static void VerifyForbiddenCharBitmap()
    {
        Assert(CharacterCore.IsAsciiAlnumName("Test123") && !CharacterCore.IsAsciiAlnumName("a-b")
               && !CharacterCore.IsAsciiAlnumName("测试"),
            "X6: EnableSymbolsOnName=0 白名单只放行 ASCII 字母数字");

        // 位图门的现行唯一入口按**定宽裸槽**求值（五处站点都是 do/while(i<11)，不在 NUL 收口）。
        // ⚠ 这里刻意不测「解码后的字符串」版本：旧实现用它，比原版少拒「NUL 之后补禁字节」这一类请求，
        //   2026-11-02 已按代码裁掉（攻城写侧的 strlen/strstr 宽度另走 CSiegeWriteHandlersBase）。
        byte[] Slot(string name, byte pad = 0)
        {
            GbkInit.Ensure();
            var s = new byte[11];
            byte[] nb = System.Text.Encoding.GetEncoding("GBK").GetBytes(name);
            Array.Copy(nb, s, Math.Min(11, nb.Length));
            for (int i = nb.Length; i < 11; i++) s[i] = pad;
            return s;
        }
        Assert(CharacterCore.HasForbiddenNameSlotByte(Slot("Hero")) == false,
            "X6: 选角槽门放行纯 ASCII 名");
        Assert(CharacterCore.HasForbiddenNameSlotByte(Slot("测试英雄")) == false,
            "X6: 选角槽门放行 GBK 名（首字节 >0x27 直接跳过位图）");
        Assert(CharacterCore.HasForbiddenNameSlotByte(Slot("A B")) && CharacterCore.HasForbiddenNameSlotByte(Slot("A\"B"))
               && CharacterCore.HasForbiddenNameSlotByte(Slot("A'B")),
            "X6: 选角槽门禁 0x20/0x22/0x27");
        Assert(CharacterCore.HasForbiddenNameSlotByte(Slot("AB", 0x20)),
            "X6: NUL 之后的槽内尾字节照样能否（原版循环固定跑满 11 次）");
        Assert(!CharacterCore.HasForbiddenNameSlotByte(Slot("AB", 0x08))
               && !CharacterCore.HasForbiddenNameSlotByte(new byte[11]),
            "X6: 填充 0x00/0x08 放行（bit0 未置位，非 0 也非禁字节）");
        Assert(CharacterCore.HasForbiddenNameSlotByte(Slot("AB", 0x22))
               && CharacterCore.HasForbiddenNameSlotByte(Slot("AB", 0x27)),
            "X6: 槽尾补 0x22/0x27 同样被拒（三个禁字节都要在 NUL 之后仍然生效）");
    }

    // ── X7：0x24 head 级注册 ────────────────────────────────────────────────
    private static void VerifySnsDataHeadWildcard()
    {
        IDataHandler sns = new CSNSDataQueryHandler(null!, null!, null!);
        Assert(sns.Head == 0x24 && sns.SubHead is null,
            "X7: 0x24 必须是 head 级通配（原版 case 0x24 整段不读 sub 字节 [6]，任意 sub 走同一条 SNSData 查询；旧精确键 24/00 会丢弃 sub≠0）");
    }

    // ── X8：选角 [7440]/[7444] 寻队旗标互斥 ─────────────────────────────────
    private static void VerifyPartyMatchingFlags()
    {
        int Flag(byte[] r, int off) => BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(off, 4));

        var inGuild = new byte[CharacterSaveLayout.SelectReplyLength];
        CharacterSaveLayout.WritePartyMatchingFlags(inGuild, hasGuild: true, guildRegistered: true, characterRegistered: true);
        Assert(Flag(inGuild, CharacterSaveLayout.PartyMatchingGuildReplyOffset) == 1
               && Flag(inGuild, CharacterSaveLayout.PartyMatchingCharReplyOffset) == 0,
            "X8: 在会且公会已登记 ⇒ [7440]=1、[7444]=0（原版 else 支不可达）");

        var guildUnregistered = new byte[CharacterSaveLayout.SelectReplyLength];
        CharacterSaveLayout.WritePartyMatchingFlags(guildUnregistered, hasGuild: true, guildRegistered: false, characterRegistered: true);
        Assert(Flag(guildUnregistered, CharacterSaveLayout.PartyMatchingGuildReplyOffset) == 0
               && Flag(guildUnregistered, CharacterSaveLayout.PartyMatchingCharReplyOffset) == 0,
            "X8: 在会但公会未登记 ⇒ 两槽都 0（角色名不得越支命中 map B）");

        var solo = new byte[CharacterSaveLayout.SelectReplyLength];
        CharacterSaveLayout.WritePartyMatchingFlags(solo, hasGuild: false, guildRegistered: true, characterRegistered: true);
        Assert(Flag(solo, CharacterSaveLayout.PartyMatchingGuildReplyOffset) == 0
               && Flag(solo, CharacterSaveLayout.PartyMatchingCharReplyOffset) == 1,
            "X8: 无公会且自身已登记 ⇒ [7440]=0、[7444]=1");

        Assert(CharacterSaveLayout.PartyMatchingGuildReplyOffset == 7440
               && CharacterSaveLayout.PartyMatchingCharReplyOffset == 7444,
            "X8: 槽位锚点 = EnhanceReset@7436 与 DngPvpPoint@7452 之间的两 DWORD（原版栈 v189/v190，reply=栈−0x80）");

        var neighbour = new byte[CharacterSaveLayout.SelectReplyLength];
        BinaryPrimitives.WriteInt32LittleEndian(neighbour.AsSpan(7436), 0x11223344);
        BinaryPrimitives.WriteInt32LittleEndian(neighbour.AsSpan(7452), 0x55667788);
        CharacterSaveLayout.WritePartyMatchingFlags(neighbour, hasGuild: false, guildRegistered: false, characterRegistered: true);
        Assert(BinaryPrimitives.ReadInt32LittleEndian(neighbour.AsSpan(7436)) == 0x11223344
               && BinaryPrimitives.ReadInt32LittleEndian(neighbour.AsSpan(7452)) == 0x55667788,
            "X8: 写旗标不越界挤占 EnhanceReset/DngPvP");

        bool shortRejected = false;
        try { CharacterSaveLayout.WritePartyMatchingFlags(new byte[7444], false, false, true); }
        catch (ArgumentException) { shortRejected = true; }
        Assert(shortRejected, "X8: 短回帧必须显式抛，不得静默越界");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // ── X9：八支 sub 窄门 —— 被拒 sub 必须零 SQL、零回帧 ───────────────────────
    //
    // 一手锚点 = ida_db/s21/DataServerU.exe.i64 的 sub_1400296E0（0x4B/0x4C 取 2026-10-30 反汇编
    // 探针 .ida-mcp/_ds_subgate/gate.json；其余支取同一函数的离线伪码 S21/_s21_re/_dispatcher_296e0.txt）：
    //   0x22 :2415  n74=[6]; if(n74){ if(n74==74){…} } else sub_1400567B0 ⇒ 受理 {00,4A}
    //   0x4B :0x14002e94c  cmp [rsi+6],r12b / jnz def_1400297AD → call sub_1400510B0 ⇒ 受理 {00}
    //   0x4C :0x14002e7ed  同形 → call sub_14001A750（十槽 UPDATE，写侧）            ⇒ 受理 {00}
    //   0xED :5087  if(sub!=2) return 1 ⇒ 受理 {02}
    //   0xEE :5119/5124/5175/5177  sub∈{01,02,06,20}，其余 return 1  ⇒ 受理 {01,02,06,20}
    //   0xF2 :5385/5389/5444/5448  sub∈{01,02,05,06}，其余 return 1  ⇒ 受理 {01,02,05,06}
    //   0xFE :6026/6061/6066  sub∈{00,01,02}，其余 return 1          ⇒ 受理 {00,01,02}
    //   0xFF :6072  仅 sub∈{FE,FF} 自增计数器 ⇒ 回帧集 ∅
    // def_1400297AD 即伪码末支 default: return 1（零 SQL、零回帧）。这八支全部按 head 通配注册
    // （0xED 也是 head 通配 + 内部 guardSub，见 SqlTemplateHandler:79），所以被拒 sub 必然会进到
    // 这里注册的 handler —— 静默责任落在 handler 侧，逐支断言而不是只看注册面。
    private static void VerifyNativeSubGateSilence()
    {
        (byte Head, byte Sub, string Why)[] rejected =
        {
            (0x22, 0x05, "非 00/4A"),
            (0x4B, 0x01, "非 00"),
            (0x4C, 0x01, "非 00 —— 本支是写侧，多跑一次就脏库"),
            (0xED, 0x01, "非 02"),
            (0xEE, 0x03, "非 01/02/06/20"),
            (0xF2, 0x03, "非 01/02/05/06"),
            (0xFE, 0x05, "非 00/01/02"),
            (0xFF, 0x01, "非 FE/FF"),
        };

        foreach ((byte head, byte sub, string why) in rejected)
        {
            using ServerLog log = NewGateLog();
            var db = new Gap26ScriptDb(GateScript);
            var dispatcher = new HeadDispatcher(log, new HeadCensus());
            dispatcher.Register(GateHandler(head, log, db));
            using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
                .GetAwaiter().GetResult();

            dispatcher.DispatchAsync(GateRequest(head, sub), peer.Connection, CancellationToken.None)
                .GetAwaiter().GetResult();

            Assert(db.OpenCount == 0 && db.Calls.Count == 0,
                $"X9: 0x{head:X2}/0x{sub:X2}（{why}）原版零 SQL，本实现开了 {db.OpenCount} 次连接、发 {db.Calls.Count} 条语句");
            Assert(!peer.Client.GetStream().DataAvailable,
                $"X9: 0x{head:X2}/0x{sub:X2}（{why}）原版走 default 静默 return 1，本实现回了帧");
            Assert(!dispatcher.IsRegistered(head, sub),
                $"X9: 0x{head:X2}/0x{sub:X2} 不得被登记成精确键（原版该 sub 无受理支，注册即与窄门不符）");
        }

        // 正对照：门不得把原版真正受理的那一支一起吞掉。
        // ⚠ 这两个 handler 按 OdbcCommand 强绑，脚本库喂不进去（CreateCommand 的 cast 先抛），
        //    故这里只断言「门放行」的可观测面：0x4B 仍然发帧、0x4C 仍然进 DB —— 不断言 SQL/字段。
        {
            using ServerLog log = NewGateLog();
            var db = new Gap26ScriptDb(GateScript);
            var dispatcher = new HeadDispatcher(log, new HeadCensus());
            dispatcher.Register(new CCharacterListV2Handler(log, db, GateOptions()));
            using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
                .GetAwaiter().GetResult();
            dispatcher.DispatchAsync(GateRequest(0x4B, 0x00), peer.Connection, CancellationToken.None)
                .GetAwaiter().GetResult();
            byte[] reply = peer.ReadAsync(40, CancellationToken.None).GetAwaiter().GetResult();
            Assert(BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(1, 4)) == 40
                   && reply[8] == 0x4B && reply[6] == 0x00 && db.OpenCount == 1,
                "X9: 0x4B/00 受理支未被门吞掉（仍进 DB 并回 40B 帧）");
            // 脚本库的 Command 不是 OdbcCommand ⇒ 首条 SELECT 处即抛，stage 仍为 -1。
            // 原生这条支（执行失败与无行合用）必须是 result=1，旧实现停在 0 = 向 GS 宣告快照成功。
            Assert(reply[32] == 1, "X9: 0x4B 异常收敛到 result=1（原生首条 SELECT 失败/无行同支），不得留在 0");
        }
        {
            using ServerLog log = NewGateLog();
            var db = new Gap26ScriptDb(GateScript);
            var dispatcher = new HeadDispatcher(log, new HeadCensus());
            dispatcher.Register(new CGameIdReorderHandler(log, db, GateOptions()));
            using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
                .GetAwaiter().GetResult();
            dispatcher.DispatchAsync(GateRequest(0x4C, 0x00), peer.Connection, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(db.OpenCount == 1, "X9: 0x4C/00 受理支未被门吞掉（仍进 DB 走重排）");
            Assert(!peer.Client.GetStream().DataAvailable, "X9: 0x4C 原版是写侧，任何 sub 都不回帧");
        }
    }

    private static DataServerOptions GateOptions() => new() { CaptureOnly = false };

    private static ServerLog NewGateLog() =>
        new(Path.Combine(Path.GetTempPath(), "DataServer.BatchX", Guid.NewGuid().ToString("N")));

    /// <summary>受理支用「空结果集」放行，被拒支一旦被误执行就是零调用 —— 断言只看调用次数，不看返回值。</summary>
    private static object? GateScript(Gap26ScriptDb.Call call) =>
        call.Kind == "reader" ? new DataTable() : (object?)0;

    /// <summary>DEVS 请求帧：[0]=38、[6]=sub、[8]=head（0xE0 族除外，本批八支都读 [6]）。</summary>
    private static byte[] GateRequest(byte head, byte sub, int length = 128)
    {
        var frame = new byte[length];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), length);
        frame[5] = 0xF9;
        frame[6] = sub;
        frame[8] = head;
        return frame;
    }

    /// <summary>与 DataServerHost 的注册面一一对应（head 通配 + handler 内部门）。</summary>
    private static IDataHandler GateHandler(byte head, ServerLog log, IDbConnectionFactory db)
    {
        DataServerOptions options = GateOptions();
        return head switch
        {
            0x22 => new CLuckyItemHandler(log, db, options),
            0x4B => new CCharacterListV2Handler(log, db, options),
            0x4C => new CGameIdReorderHandler(log, db, options),
            0xED => new SqlTemplateHandler(0xED, 2, "SqlTemplate(0xED/BanMacInfo)", null, null,
                SqlTemplateRegistry.BanMacProbe, SqlTemplateRegistry.BanMacNoRow, SqlTemplateRegistry.BanMacRow,
                log, db, options),
            0xEE => new CEventChipsHandler(log, db, options),
            0xF2 => new CMonsterSoulConverterHandler(log, db, options),
            0xFE => new CGenericStubHandler(0xFE, log, options),
            0xFF => new CUnknownHeadCounterHandler(),
            _ => throw new ArgumentOutOfRangeException(nameof(head)),
        };
    }

    // ── X10：0x4B 快照的 result 编码（原生 sub_1400510B0 的短路 && 链）─────────
    //
    // 一手锚点 = ida_pseudo/ds_pseudo shard_001 的 0x1400510b0 :39-196（本轮取证件
    // build/ds-subgate-20261030/sub_1400510B0.txt）：
    //   :39   if (!sub_140061E40("SELECT * FROM AccountCharacter WHERE AccountIndex=%I64d") || SQLFetch()==100)
    //             { LOBYTE(v22[0]) = 1; sub_1400772F0(conn, &v21, 40); }        // 执行失败与无行【同支】
    //   :84   if ( sub_140051520(..) && sub_140051840(..) )                     // ★ 两支合用一个 else
    //   :186  else LOBYTE(v22[0]) = 2;
    //   :178/170/162/154/146 = 3/4/5/6/7（Warehouse/ExtWarehouse/GremoryCase/PersonalShop/RestoreItem）
    // 每条失败支都 send(&v21, 40) —— 帧长字段仍是 40 ⇒ 已累计记录不进帧。
    private static void VerifyCharacterSnapshotFailureCodes()
    {
        Assert(CCharacterListV2Handler.NativeFailureResult(-1) == 1,
            "X10: 未进任何 builder 即失败（首条 SELECT 执行失败或无行）⇒ result=1");
        Assert(CCharacterListV2Handler.NativeFailureResult(0) == 2
               && CCharacterListV2Handler.NativeFailureResult(1) == 2,
            "X10: Inventory 与 EventInventory 合用 2 —— 旧实现给 EventInventory 编成 3，从这支起整体错位一位");
        Assert(CCharacterListV2Handler.NativeFailureResult(2) == 3
               && CCharacterListV2Handler.NativeFailureResult(3) == 4
               && CCharacterListV2Handler.NativeFailureResult(4) == 5
               && CCharacterListV2Handler.NativeFailureResult(5) == 6
               && CCharacterListV2Handler.NativeFailureResult(6) == 7,
            "X10: Warehouse/ExtWarehouse/GremoryCase/PersonalShop/RestoreItem ⇒ 3/4/5/6/7");
        Assert(CCharacterListV2Handler.NativeFailureResult(7) == 0,
            "X10: 支号越界不得凭空造失败码");
    }

    // ── X11：0x72 离线数据查询的两帧顺序与字段（原版 case 0x72，_disp L3705-3767）────
    //
    // 一手锚点（本轮收紧口径的探针 .ida-mcp/_ds_outbound_scan.py →
    //   build/ds-subgate-20261030/original_send_points.json 的 tight_pairs）：
    //   :3709  *(_DWORD *)&_8P[6] = 7471104;            = 0x00720000 ⇒ 帧甲 head=0x72 sub=0x00
    //   :3727  *(_DWORD *)((char *)v558 + 6) = 7536640; = 0x00730000 ⇒ 帧乙 head=0x73 sub=0x00
    //          （旧注把 7536640 写成 0x00730020 是算错：0x73<<16=7536640，全库无 7536672）
    //   :3758  sub_1400772F0(目标槽, v558, 120);        ⇒ 命中支**先**发帧乙
    //   :3766  sub_1400772F0(请求槽, _8P,  120);        ⇒ **后**发帧甲
    //   :3754  20 槽找不到 ServerCode ⇒ goto LABEL_559 ⇒ 帧乙不发，但帧甲照发
    // 本实现帧乙的 sub 仍按仓库既有约定发 0x20（GS 入站门与 CrossServer 用例同值，改值须三处同批，
    // 见 文档/跨服联动缺陷台账_2026-10-26.md §13.8）—— 这里只钉「两帧都在、顺序对、字段对」。
    private static void VerifyOfflineQueryFrameOrder()
    {
        const string Key = "X11TGT";
        var rec = new byte[40];
        System.Text.Encoding.ASCII.GetBytes(Key).CopyTo(rec, 0);      // Name[0..10]
        System.Text.Encoding.ASCII.GetBytes("X11ACC").CopyTo(rec, 11); // Account[11..21]
        for (int i = 0; i < 8; i++) rec[24 + i] = (byte)(0x60 + i);    // 会话 token[24..31]
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(32, 2), 0x1234);  // userIndex
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(34, 2), 0x0007);  // ServerCode

        COfflineDataMapHandler.OfflineMap[Key] = rec;
        try
        {
            using ServerLog log = NewGateLog();
            var dispatcher = new HeadDispatcher(log, new HeadCensus());
            using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
                .GetAwaiter().GetResult();

            int directed = 0;
            ushort seenCode = 0;
            bool broadcastUsed = false;
            // 定向支：把帧乙写回**同一条**测试链路，于是两帧在同一 TCP 流上可按序读回 ⇒ 顺序可证。
            CNotifyServerRelayHandler.SendToServerCodeDelegate send =
                async (frame, head, sub, serverCode, ct) =>
                {
                    directed++;
                    seenCode = serverCode;
                    await peer.Connection.SendFrameAsDevsAsync(frame, head, sub, ct).ConfigureAwait(false);
                    return true;
                };
            CSiegeBroadcastDelegate bcast = (frame, head, sub, ct) =>
            {
                broadcastUsed = true;
                return peer.Connection.SendFrameAsDevsAsync(frame, head, sub, ct);
            };
            dispatcher.Register(new COfflineDataQueryHandler(log, GateOptions(), bcast, send));

            var req = GateRequest(0x72, 0x00);
            for (int i = 10; i < 114; i++) req[i] = (byte)(i & 0xFF);       // 回显字段全填
            System.Text.Encoding.ASCII.GetBytes(Key).CopyTo(req, 43);       // key @ req[43..]
            req[43 + Key.Length] = 0;                                       // 原版 sub_14001B2C0 读 C 字符串
            dispatcher.DispatchAsync(req, peer.Connection, CancellationToken.None)
                .GetAwaiter().GetResult();

            byte[] first = peer.ReadAsync(120, CancellationToken.None).GetAwaiter().GetResult();
            byte[] second = peer.ReadAsync(120, CancellationToken.None).GetAwaiter().GetResult();

            Assert(first[0] == 0x38 && first[5] == 0xF9 && first[8] == 0x73 && first[6] == 0x00
                   && BinaryPrimitives.ReadInt32LittleEndian(first.AsSpan(1, 4)) == 120,
                "X11: 命中支第一帧 = 120B 帧乙(head 0x73、sub 0x00) —— 原版常量 0x00730000；旧实现发过 0x20");
            Assert(second[8] == 0x72 && second[6] == 0x00 && second[43] == 1,
                "X11: 第二帧 = 帧甲 0x72/00 且 [43]=1（命中旗标；帧甲 sub 必须是原版常量 0x00720000 的 0x00）");
            Assert(directed == 1 && seenCode == 0x0007 && !broadcastUsed,
                $"X11: 帧乙按记录 [34..35] 定向单 GS（ServerCode=7），不得退回广播（directed={directed} code={seenCode} bcast={broadcastUsed}）");

            Assert(BinaryPrimitives.ReadUInt16LittleEndian(first.AsSpan(10, 2)) == 0x1234,
                "X11: 帧乙 [10..11]=记录 userIndex[32..33]");
            Assert(first.AsSpan(12, 11).SequenceEqual(rec.AsSpan(11, 11)),
                "X11: 帧乙 [12..22]=记录 Account[11..21]");
            Assert(first.AsSpan(24, 8).SequenceEqual(rec.AsSpan(24, 8)),
                "X11: 帧乙 [24..31]=记录 token[24..31]");
            Assert(first.AsSpan(32, 11).SequenceEqual(rec.AsSpan(0, 11)),
                "X11: 帧乙 [32..42]=记录 Name[0..10]");
            Assert(first.AsSpan(43, 11).SequenceEqual(req.AsSpan(32, 11))
                   && first.AsSpan(54, 60).SequenceEqual(req.AsSpan(54, 60)),
                "X11: 帧乙 [43..53]=req[32..42]（发信人名）、[54..113]=req[54..113]（正文）");

            Assert(second.AsSpan(10, 13).SequenceEqual(req.AsSpan(10, 13))
                   && second.AsSpan(24, 19).SequenceEqual(req.AsSpan(24, 19))
                   && second.AsSpan(44, 71).SequenceEqual(req.AsSpan(43, 71)),
                "X11: 帧甲 [10..22]/[24..42]/[44..114] 三段回显（原版 _8P 只跳 [23]）");
            Assert(!peer.Client.GetStream().DataAvailable, "X11: 命中支恰好两帧，不得多发");

            // 未命中支：只回帧甲，[43]=0，且完全不碰定向委托。
            var miss = GateRequest(0x72, 0x00);
            System.Text.Encoding.ASCII.GetBytes("X11NONE").CopyTo(miss, 43);
            dispatcher.DispatchAsync(miss, peer.Connection, CancellationToken.None)
                .GetAwaiter().GetResult();
            byte[] only = peer.ReadAsync(120, CancellationToken.None).GetAwaiter().GetResult();
            Assert(only[8] == 0x72 && only[6] == 0x00 && only[43] == 0,
                "X11: 未命中只回帧甲 0x72/00 且 [43]=0");
            Assert(directed == 1 && !broadcastUsed, "X11: 未命中支不得发帧乙");
            Assert(!peer.Client.GetStream().DataAvailable, "X11: 未命中支恰好一帧");
        }
        finally
        {
            COfflineDataMapHandler.OfflineMap.TryRemove(Key, out _);
        }
    }

    // ── X39：0x20 全服广播的回显窗 = [10..118] 共 109B（一手订正，2026-11-06）────
    // 原版 case 0x20（_dispatcher_296e0.txt:2319-2341）逐字段拷贝净覆盖 [10..118]，
    // 最后一块 `*(_OWORD *)&_8P[103] = *(_OWORD *)(v3 + 103)` 拷到 [118] 收口 ⇒
    // GS 入站读的文本区 [59..118] 末 4 字节原版是**带过去的**；旧实现只拷 105B ⇒
    // 文本尾 4 字节被清零。本针同时钉：120B 帧形、短帧门 119（有意强于原版）。
    private static void VerifyGlobalBroadcast20EchoWindow()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        byte[]? sent = null;
        CSiegeBroadcastDelegate bcast = (frame, head, sub, ct) =>
        {
            sent = frame;
            return Task.CompletedTask;
        };
        var handler = new CGlobalBroadcast20Handler(log, GateOptions(), bcast);

        var req = new byte[120];
        for (int i = 10; i < 120; i++) req[i] = (byte)((i * 7 + 3) & 0xFF);   // 全窗可辨
        handler.HandleAsync(req, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();

        Assert(sent is { Length: 120 }, "X39: 回帧恒 120B");
        byte[] echo = sent!;
        // 帧头 [0..9] 由广播委托统一重写（X12 的所有权法），载荷窗从 [10] 起才有定义。
        Assert(echo.AsSpan(10, 109).SequenceEqual(req.AsSpan(10, 109)),
            "X39: 回显窗 = [10..118] 共 109B —— 旧实现只到 [114]，文本尾 4 字节被截（一手订正）");
        Assert(echo[119] == 0, "X39: [119] 原版不写 ⇒ 0");

        // 短帧门：窗口 [10..118] 需要请求 ≥119B 才有定义；旧门 115 放行的 115..118 请求现在拒收。
        byte[] shortReq = new byte[118];
        shortReq[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(shortReq.AsSpan(1, 4), 118);
        shortReq[5] = 0xF9; shortReq[8] = 0x20;
        sent = null;
        handler.HandleAsync(shortReq, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(sent is null, "X39: <119B 请求拒收不广播（窗宽门随窗订正到 119；原版无门读邻域，有意强于原版）");
    }

    // ── X12：SendFrameAsDevsAsync 拥有帧头 [0..9]，且「钉头≠实参」现在是硬错 ──────
    //
    // 这是本轮 0xFD/08·09 封禁帧静默变成 0x04/00 的根因机制（`DataServerHost.cs:1421-1427`
    // 无条件重写 [0]=38、[1..4]=帧长、[5]=F9、[6]=sub、[7]=tag7、[8]=head、[9]=0）。
    // 2026-10-30 之前本例只钉「实参覆盖一切」，其后果是**同类缺陷只能靠事后扫描发现**
    // （`.ida-mcp/_ds_header_stamp_mismatch.py`），而 `VerifyFrame` 因在覆写之后才读 [6]/[8]
    // 恒为真、结构上拦不住。现接口把**覆写之前**调用方钉的那对取下来交给 VerifyFrame 比对 ⇒
    // 「代码里看着发 A、线上发 B」当场抛，而不是静默上线。三段各自钉住一件事：
    private static void VerifyDevsHeaderOwnershipAndStampGuard()
    {
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        // ① 接口拥有 [0..9]：没钉头（[6]/[8] 留 0）时，杂乱的 [0]/[1..4]/[5] 一律被规范化，
        //    而 [10..] 载荷原样外送 —— 这条是本例的原始目的，必须继续成立。
        var frame = new byte[20];
        frame[0] = 0xAA;                       // 故意与 DEVS 标记不同
        frame[5] = 0x11;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 777);
        frame[12] = 0x5E;                      // 载荷首字节，必须不被帧头重写波及

        peer.Connection.SendFrameAsDevsAsync(frame, 0xFD, 0x08, CancellationToken.None)
            .GetAwaiter().GetResult();
        byte[] wire = peer.ReadAsync(20, CancellationToken.None).GetAwaiter().GetResult();

        Assert(wire[0] == 0x38 && wire[5] == 0xF9 && wire[6] == 0x08 && wire[8] == 0xFD,
            "X12: 帧头由实参决定（0xFD/08），杂乱的 0xAA/0x11/777 一律被覆盖");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(wire.AsSpan(1, 4)) == 20,
            "X12: [1..4] 由接口按实际帧长重写（手工写的 777 不生效）");
        Assert(wire[7] == 0 && wire[9] == 0, "X12: [7]/[9] 缺省清 0（tag7 只在 0xE0 族显式传）");
        Assert(wire[12] == 0x5E && wire[10] == 0 && wire[19] == 0,
            "X12: 只改 [0..9]，[10..] 载荷原样外送");

        // ② 钉头与实参**不一致** ⇒ 抛，且不得有任何一帧上线。旧行为是静默发 0xFD/08，
        //    正是「钉的那对被实参覆盖」这一类缺陷的成因；拆掉 VerifyFrame 里那两条钉头比对，本段当场红。
        var bad = new byte[20];
        bad[6] = 0x99;                         // 手工钉的 sub
        bad[8] = 0x77;                         // 手工钉的 head
        string? thrown = null;
        try
        {
            peer.Connection.SendFrameAsDevsAsync(bad, 0xFD, 0x08, CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        catch (InvalidOperationException ex) { thrown = ex.Message; }
        Assert(thrown is not null && thrown.Contains("被实参覆盖") && thrown.Contains("0x77"),
            $"X12: 钉头 0x77/0x99 与实参 0xFD/08 不一致必须抛（实测 thrown={thrown ?? "<none>"}）");

        // 同一接口不得就地污染调用方缓冲区（广播多连接共享一份 frame 时的前提）：
        // ①里那份即便头是乱的也不被改写，②里那份抛了也留着原钉的头。
        Assert(frame[0] == 0xAA && frame[8] == 0 && frame[12] == 0x5E,
            "X12: 接口先 ToArray 再改头 ⇒ 入参数组本身不被就地重写");
        Assert(bad[8] == 0x77 && bad[6] == 0x99,
            "X12: 抛错支同样不得就地改写调用方缓冲区（共享帧的调用方不能看到半改过的头）");

        // ③ 正面参照（防这条豁免被日后越放越宽、把整个比对放没）：head=0 的**回显**帧不得被钉头比对误杀。
        //    注册 ACK 就是 `packet.ToArray()` 原样回显 GS 的注册包，[6]/[8] 上落的是名字/IP 的
        //    ASCII 数据而非钉的头（实测 0x6E='n'）。拆掉 VerifyFrame 里 `expectedHead != 0` 那半边，本段当场红。
        var echo = new byte[20];
        echo[6] = 0x2F;                        // 回显数据恰好落在 sub 位
        echo[8] = 0x6E;                        // 回显数据恰好落在 head 位
        peer.Connection.SendFrameAsDevsAsync(echo, 0x00, 0x00, CancellationToken.None)
            .GetAwaiter().GetResult();
        byte[] echoWire = peer.ReadAsync(20, CancellationToken.None).GetAwaiter().GetResult();
        Assert(echoWire[0] == 0x38 && echoWire[6] == 0 && echoWire[8] == 0,
            "X12: head=0 的回显 ACK 帧照常送出，[6..9] 被清 0（不得因 [6]/[8] 是数据而误抛）");
    }

    // ── X13：0xFD/08·09 写库腿 —— CT 不得被当成 SQL 参数 ─────────────────────
    //
    // 2026-10-31 复核确认的真缺陷（总账 §三·一 D-1）：ExecAsync 的 params 数组尾部混入
    // cancellationToken ⇒ 参数比 ? 多一个且类型不可映射，四条 INSERT/UPDATE/DELETE 全支静默 WARN。
    // 本例把三支都驱动一遍并同时钉住两件事：绑定参数个数/值，以及 CT 确实走了
    // ExecuteNonQueryAsync(ct) 形参（旧实现调用无参重载，命令只能拿到 None）。
    private static void VerifyBanChatWriteLeg()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        using var cts = new CancellationTokenSource();

        // ① type=1 直接 DELETE
        var delDb = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CBanChatPostHandler(0x08, log, delDb, GateOptions())
            .HandleAsync(BanChatRequest(1, 0), peer.Connection, cts.Token).GetAwaiter().GetResult();
        Assert(delDb.Calls.Count == 1 && delDb.Calls[0].Sql == "DELETE FROM BanChatInfo WHERE Account=? AND Name=?",
            "X13: 0xFD/08 type=1 执行原版 DELETE");
        Assert(delDb.Calls[0].Values.Length == 2 && Equals(delDb.Calls[0].Values[0], "acct")
               && Equals(delDb.Calls[0].Values[1], "Hero"),
            $"X13: 0xFD/08 DELETE 只绑 Account/Name 两参（旧实现把 CT 当第 3 参，实际 {delDb.Calls[0].Values.Length} 参）");
        Assert(delDb.NonQueryTokens.Count == 1 && delDb.NonQueryTokens[0] == cts.Token,
            "X13: 0xFD/08 CT 走 ExecuteNonQueryAsync 形参（旧实现无参重载 ⇒ 命令拿到 None）");

        // ② type=0 无行 ⇒ INSERT 三参
        var insDb = new Gap26ScriptDb(c => c.Kind switch
        {
            "scalar" => null,
            "nonquery" => (object?)1,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        new CBanChatPostHandler(0x09, log, insDb, GateOptions())
            .HandleAsync(BanChatRequest(0, 120), peer.Connection, cts.Token).GetAwaiter().GetResult();
        Assert(insDb.Calls.Count == 2 && insDb.Calls[1].Sql == "INSERT INTO BanPostInfo (Account,Name,BanTime) VALUES (?,?,?)",
            "X13: 0xFD/09 无行 ⇒ 原版 INSERT");
        Assert(insDb.Calls[1].Values.Length == 3 && Equals(insDb.Calls[1].Values[2], 120),
            $"X13: 0xFD/09 INSERT 绑 Account/Name/BanTime 三参（旧实现 4 参，实际 {insDb.Calls[1].Values.Length} 参）");

        // ③ type=0 有行 + BanTime≠0 ⇒ UPDATE 四参
        var updDb = new Gap26ScriptDb(c => c.Kind switch
        {
            "scalar" => (object?)1,
            "nonquery" => (object?)1,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        new CBanChatPostHandler(0x08, log, updDb, GateOptions())
            .HandleAsync(BanChatRequest(0, 300), peer.Connection, cts.Token).GetAwaiter().GetResult();
        Assert(updDb.Calls.Count == 2 && updDb.Calls[1].Sql == "UPDATE BanChatInfo SET BanTime=? WHERE Account=? AND Name=?",
            "X13: 0xFD/08 有行且 BanTime≠0 ⇒ 原版 UPDATE");
        Assert(updDb.Calls[0].Sql.Contains("COUNT(1)", StringComparison.Ordinal),
            "X13: 存在性探测用 COUNT(1)（首列 NULL 不再被误判成无行）");
        Assert(updDb.Calls[1].Values.Length == 3 && Equals(updDb.Calls[1].Values[0], 300),
            $"X13: 0xFD/08 UPDATE 绑 BanTime/Account/Name 三参（旧实现把 CT 混成第 4 参，实际 {updDb.Calls[1].Values.Length} 参）");

        // ④ type=0 有行 + BanTime==0 ⇒ DELETE 两参（解禁支）
        var unbanDb = new Gap26ScriptDb(c => c.Kind switch
        {
            "scalar" => (object?)1,
            "nonquery" => (object?)1,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        new CBanChatPostHandler(0x08, log, unbanDb, GateOptions())
            .HandleAsync(BanChatRequest(0, 0), peer.Connection, cts.Token).GetAwaiter().GetResult();
        Assert(unbanDb.Calls.Count == 2 && unbanDb.Calls[1].Sql == "DELETE FROM BanChatInfo WHERE Account=? AND Name=?"
               && unbanDb.Calls[1].Values.Length == 2,
            "X13: 0xFD/08 BanTime=0 解禁支只绑 Account/Name 两参");
    }

    private static byte[] BanChatRequest(byte type, int banTime)
    {
        var req = new byte[40];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x08;
        req[8] = 0xFD;
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 10);
        System.Text.Encoding.ASCII.GetBytes("Hero").CopyTo(req, 21);
        req[32] = type;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(36, 4), banTime);
        return req;
    }

    // ── X14：0xF0/01 收藏传送点 —— 守卫不得溢出，DELETE+INSERT 必须同事务 ────────
    //
    // 2026-10-31 复核确认的真缺陷（总账 §三·一 D-2）：旧守卫 `40 + count * 4` 是 int 乘法，
    // count=0x20000000 时乘积翻负，守卫反放行 ⇒ 先提交 DELETE、循环里越界抛、收藏夹清空。
    // 原版这一支本就不校验长度（越界读是它的 UB），所以本缺陷是我们自己守卫算错，不是继承形状。
    private static void VerifyFavoriteWarpSaveGuardAndTransaction()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        // ① 溢出帧：112B/count=0x20000000。新守卫 0x20000000 > (112-40)/4 ⇒ 一进库都不开；
        //    旧守卫 40 + 0x20000000*4 = 40 + int.MinValue < 112 ⇒ 放行，DELETE 后 18 条 INSERT 才越界。
        var overflowDb = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CFavoriteWarpSaveHandler(log, overflowDb, GateOptions())
            .HandleAsync(FavoriteWarpRequest(0x20000000), peer.Connection, CancellationToken.None)
            .GetAwaiter().GetResult();
        Assert(overflowDb.OpenCount == 0 && overflowDb.Calls.Count == 0,
            "X14: 0xF0/01 count*4 溢出的帧必须被守卫整帧拒收（旧守卫恒过 ⇒ 清空后部分写入）");

        // ② 18 条正常帧（112B）：DELETE + 18×INSERT 同一事务一次提交
        var entries = Enumerable.Range(0, 18).Select(i => ((ushort)(0x100 + i), (ushort)(0x200 + i))).ToArray();
        var db = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CFavoriteWarpSaveHandler(log, db, GateOptions())
            .HandleAsync(FavoriteWarpRequest(18, entries), peer.Connection, CancellationToken.None)
            .GetAwaiter().GetResult();
        Assert(db.Calls.Count == 19 && db.Calls[0].Sql == "DELETE FROM FavoriteWarpList WHERE CharacterIndex=?"
               && db.Calls.Skip(1).All(c => c.Sql.StartsWith("INSERT INTO FavoriteWarpList")),
            $"X14: 0xF0/01 18 条 = 1×DELETE + 18×INSERT（实际 {db.Calls.Count} 条）");
        Assert(db.BeginTransactionCount == 1 && db.CommitCount == 1,
            "X14: 0xF0/01 DELETE 与全部 INSERT 在同一事务、只提交一次（旧实现无事务）");
        var last = db.Calls[18].Values;
        Assert(last.Length == 4 && Equals(last[0], "Hero") && Convert.ToInt32(last[1]) == 0x111
               && Convert.ToInt32(last[2]) == 0x211 && Equals(last[3], 0x1122334455667788L),
            "X14: 0xF0/01 末条绑定 Name/WarpSlot/WarpIndex/CharacterIndex");

        // ③ 中途 INSERT 失败：不得提交（回滚由事务处置承担）
        int attempted = 0;
        var failDb = new Gap26ScriptDb(c =>
        {
            if (c.Kind != "nonquery") throw new InvalidOperationException("unexpected " + c.Kind);
            if (++attempted >= 3) throw new InvalidOperationException("scripted INSERT failure");
            return (object?)1;
        });
        new CFavoriteWarpSaveHandler(log, failDb, GateOptions())
            .HandleAsync(FavoriteWarpRequest(18, entries), peer.Connection, CancellationToken.None)
            .GetAwaiter().GetResult();
        Assert(failDb.CommitCount == 0 && failDb.TransactionDisposeCount == 1,
            "X14: 0xF0/01 INSERT 失败不得提交，事务随 using 处置");
    }

    private static byte[] FavoriteWarpRequest(int count, params (ushort Slot, ushort Index)[] entries)
    {
        var req = new byte[40 + entries.Length * 4];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x01;
        req[8] = 0xF0;
        System.Text.Encoding.ASCII.GetBytes("Hero").CopyTo(req, 10);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(24, 4), count);
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(32, 8), 0x1122334455667788L);
        for (int i = 0; i < entries.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(40 + i * 4, 2), entries[i].Slot);
            BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(42 + i * 4, 2), entries[i].Index);
        }
        return req;
    }

    // ── X15：0xF2/02 灵魂转换器落盘 —— 条目步长 64B，单条也要存得下 ─────────────
    //
    // 2026-10-31 复核确认的真缺陷（总账 §三·一 D-3）：守卫写成 `o + 112 > req.Length`，112 是
    // i=0 时的**绝对尾偏移**（48+64），被当成了条目长度 ⇒ 112B 单条目帧一条都存不下、N 条帧恒
    // 丢末条，且 DELETE 已先提交。原生同一支是 `v422 = i << 6` 后读 +48..+104，条目确为 64B。
    private static void VerifyMonsterSoulSaveEntryGuard()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        // ① 112B 单条目：旧守卫 48+112>112 ⇒ break（UPDATE/DELETE 已提交、零 INSERT）
        var oneDb = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CMonsterSoulConverterHandler(log, oneDb, GateOptions())
            .HandleAsync(MonsterSoulSaveRequest(1), peer.Connection, CancellationToken.None)
            .GetAwaiter().GetResult();
        Assert(oneDb.Calls.Count == 3
               && oneDb.Calls[0].Sql.StartsWith("UPDATE MonsterSoulConverterWeeklyPurchases")
               && oneDb.Calls[1].Sql.StartsWith("DELETE FROM MonsterSoulConverterItem")
               && oneDb.Calls[2].Sql.StartsWith("INSERT INTO MonsterSoulConverterItem"),
            $"X15: 0xF2/02 112B 单条目 = UPDATE + DELETE + 1×INSERT（旧守卫一条都不存，实际 {oneDb.Calls.Count} 条）");
        Assert(oneDb.BeginTransactionCount == 1 && oneDb.CommitCount == 1 && oneDb.TransactionDisposeCount == 1,
            "X15: 0xF2/02 UPDATE/DELETE/INSERT 同一事务提交一次（旧实现无事务）");
        var ins = oneDb.Calls[2].Values;
        Assert(ins.Length == 10 && Equals(ins[0], "acct") && Equals(ins[1], "Hero")
               && Convert.ToInt32(ins[2]) == 100 && Convert.ToInt32(ins[3]) == 101
               && Convert.ToInt32(ins[4]) == 0x33 && Convert.ToInt32(ins[5]) == 0x44556677
               && ins[6] is byte[] mi && mi.Length == 32 && Convert.ToInt32(ins[7]) == 0x55
               && Equals(ins[8], 0x0102030405060708L) && Equals(ins[9], 0x1234567890ABCDEFL),
            "X15: 0xF2/02 单条目十字段按原版偏移绑定（Level@48/ItemIndex@52/Slot@56/Serial@60/MissionInfo@64/State@96/Expire@104/CharacterIndex@40）");
        // ★ 绑定型也钉：脚本库不做 ODBC 类型编组，byte[] 交 VarChar 在这里不抛 ⇒ 只断言值等于零防护。
        //   真库实测 `OdbcType.VarChar + byte[]` 在 ExecuteNonQuery 抛 InvalidCastException
        //   （2026-10-31 NativeAB f2-02 抓到），列是 varbinary(32) ⇒ 必须按 Binary 绑。
        Assert(oneDb.Calls[2].Types.Length == 10 && oneDb.Calls[2].Types[6] == System.Data.DbType.Binary,
            "X15: 0xF2/02 MonsterSoulMissionInfo 按 Binary 绑定（VarChar 会在真 ODBC 上抛异常并回滚整条写腿）");

        // ② 176B 两条目：旧守卫只存 i=0（i=1 时 112+112>176 ⇒ break），新守卫两条都存
        var twoDb = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CMonsterSoulConverterHandler(log, twoDb, GateOptions())
            .HandleAsync(MonsterSoulSaveRequest(2), peer.Connection, CancellationToken.None)
            .GetAwaiter().GetResult();
        Assert(twoDb.Calls.Count == 4 && Convert.ToInt32(twoDb.Calls[3].Values[2]) == 110,
            $"X15: 0xF2/02 176B 两条目必须存满 2 条（旧守卫恒丢末条，实际 {twoDb.Calls.Count - 2} 条）");

        // ③ INSERT 失败：不得提交
        int attempted = 0;
        var failDb = new Gap26ScriptDb(c =>
        {
            if (c.Kind != "nonquery") throw new InvalidOperationException("unexpected " + c.Kind);
            if (++attempted >= 3) throw new InvalidOperationException("scripted INSERT failure");
            return (object?)1;
        });
        new CMonsterSoulConverterHandler(log, failDb, GateOptions())
            .HandleAsync(MonsterSoulSaveRequest(2), peer.Connection, CancellationToken.None)
            .GetAwaiter().GetResult();
        Assert(failDb.CommitCount == 0 && failDb.TransactionDisposeCount == 1,
            "X15: 0xF2/02 INSERT 失败不得提交，事务随 using 处置");
    }

    private static byte[] MonsterSoulSaveRequest(int entries)
    {
        var req = new byte[48 + 64 * entries];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x02;
        req[8] = 0xF2;
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 10);
        System.Text.Encoding.ASCII.GetBytes("Hero").CopyTo(req, 21);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(32, 4), 7);                 // purchases
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(36, 2), (ushort)entries);
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(40, 8), 0x1234567890ABCDEFL);
        for (int i = 0; i < entries; i++)
        {
            int o = 48 + 64 * i;
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(o, 4), 100 + 10 * i);
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(o + 4, 4), 101 + 10 * i);
            req[o + 8] = 0x33;
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(o + 12, 4), 0x44556677);
            req.AsSpan(o + 16, 32).Fill((byte)(0x60 + i));
            req[o + 48] = 0x55;
            BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(o + 56, 8), 0x0102030405060708L);
        }
        return req;
    }

    // ── X16：0x80/01·04·06 单例字段不得跨请求残留 ─────────────────────────────
    //
    // 2026-10-31 中危复核（分片 9 条已逐条对现码：6 条已修，剩这三条「FillFromRow 无条件写」）：
    // 原版 sub_140017A80/17D10/17FA0 的帧写点都在 SQLFetch **成功分支**内；
    // 无行/执行失败时整块不写。我方 handler 单例注册，_ownerGuild/_npcHp/_money 等字段
    // 只在 OnRow 更新，基类无条件调 FillFromRow ⇒ 失败帧会带出上一次请求的值。
    private static void VerifySiegeStaleRowGates()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        // 0x01：[24..41] = OwnerGuild 8B + OwnerGuildMaster 10B
        {
            DataTable rows = SiegeRow(("QueryResult", 1), ("OwnerGuild", "GUILD01"), ("OwnerGuildMaster", "MASTER01"));
            DataTable empty = rows.Clone();
            DataTable current = rows;
            var db = new Gap26ScriptDb(c => c.Kind == "reader" ? current : throw new InvalidOperationException("unexpected " + c.Kind));
            var handler = new CSiegeOwnerGuildMasterHandler(log, db, GateOptions());
            handler.HandleAsync(SiegeRequest(0x01), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] hit = peer.ReadAsync(0x2C, CancellationToken.None).GetAwaiter().GetResult();
            Assert(hit.AsSpan(24, 7).SequenceEqual(System.Text.Encoding.ASCII.GetBytes("GUILD01")) && hit[31] == 0
                   && hit.AsSpan(32, 8).SequenceEqual(System.Text.Encoding.ASCII.GetBytes("MASTER01")),
                "X16: 0x80/01 有行时正常写 OwnerGuild/OwnerGuildMaster");

            current = empty;
            handler.HandleAsync(SiegeRequest(0x01), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] miss = peer.ReadAsync(0x2C, CancellationToken.None).GetAwaiter().GetResult();
            Assert(miss.AsSpan(24, 18).IndexOfAnyExcept((byte)0) < 0,
                "X16: 0x80/01 无行帧 [24..41] 必须全 0（旧实现带出上次请求的行会名）");
        }

        // 0x04：[32..39] = NPC_MAXHP / NPC_HP
        {
            DataTable rows = SiegeRow(("QueryResult", 1), ("NPC_MAXHP", 4321), ("NPC_HP", 1234));
            DataTable empty = rows.Clone();
            DataTable current = rows;
            var db = new Gap26ScriptDb(c => c.Kind == "reader" ? current : throw new InvalidOperationException("unexpected " + c.Kind));
            var handler = new CSiegeNpcRepairHandler(log, db, GateOptions());
            handler.HandleAsync(SiegeRequest(0x04), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] hit = peer.ReadAsync(0x2C, CancellationToken.None).GetAwaiter().GetResult();
            Assert(BinaryPrimitives.ReadInt32LittleEndian(hit.AsSpan(32, 4)) == 4321
                   && BinaryPrimitives.ReadInt32LittleEndian(hit.AsSpan(36, 4)) == 1234,
                "X16: 0x80/04 有行时正常写 NPC_MAXHP/NPC_HP");

            current = empty;
            handler.HandleAsync(SiegeRequest(0x04), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] miss = peer.ReadAsync(0x2C, CancellationToken.None).GetAwaiter().GetResult();
            Assert(miss.AsSpan(32, 8).IndexOfAnyExcept((byte)0) < 0,
                "X16: 0x80/04 无行帧 [32..39] 必须全 0（旧实现带出上次 HP）");
        }

        // 0x06：[24..43] = MONEY(i64) / TAX_RATE_CHAOS / TAX_RATE_STORE / TAX_HUNT_ZONE
        {
            DataTable rows = SiegeRow(("QueryResult", 1), ("MONEY", 9876543210L),
                ("TAX_RATE_CHAOS", 11), ("TAX_RATE_STORE", 22), ("TAX_HUNT_ZONE", 33));
            DataTable empty = rows.Clone();
            DataTable current = rows;
            var db = new Gap26ScriptDb(c => c.Kind == "reader" ? current : throw new InvalidOperationException("unexpected " + c.Kind));
            var handler = new CSiegeCastleTaxInfoHandler(log, db, GateOptions());
            handler.HandleAsync(SiegeRequest(0x06), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] hit = peer.ReadAsync(0x30, CancellationToken.None).GetAwaiter().GetResult();
            Assert(BinaryPrimitives.ReadInt64LittleEndian(hit.AsSpan(24, 8)) == 9876543210L
                   && BinaryPrimitives.ReadInt32LittleEndian(hit.AsSpan(32, 4)) == 11
                   && BinaryPrimitives.ReadInt32LittleEndian(hit.AsSpan(36, 4)) == 22
                   && BinaryPrimitives.ReadInt32LittleEndian(hit.AsSpan(40, 4)) == 33,
                "X16: 0x80/06 有行时正常写 MONEY/税率");

            current = empty;
            handler.HandleAsync(SiegeRequest(0x06), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] miss = peer.ReadAsync(0x30, CancellationToken.None).GetAwaiter().GetResult();
            Assert(miss.AsSpan(24, 20).IndexOfAnyExcept((byte)0) < 0,
                "X16: 0x80/06 无行帧 [24..43] 必须全 0（旧实现带出上次资金/税率）");
        }

        // SQL 执行失败同样不得写（!LastSqlOk 半边）
        {
            var db = new Gap26ScriptDb(_ => throw new InvalidOperationException("scripted failure"));
            var handler = new CSiegeCastleTaxInfoHandler(log, db, GateOptions());
            handler.HandleAsync(SiegeRequest(0x06), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] fail = peer.ReadAsync(0x30, CancellationToken.None).GetAwaiter().GetResult();
            Assert(fail.AsSpan(24, 20).IndexOfAnyExcept((byte)0) < 0,
                "X16: 0x80/06 SQL 失败帧 [24..43] 必须全 0");
        }

        // ★ 2026-11-01：`MONEY` 在 schema 里是 **money** 列（CLR 型 = decimal），一手伪码 `sub_140018510`
        //   对它的取法是 `atoi64(文本绑定)` ⇒ 在十进制点截断；而 `Convert.ToInt64(123456.78m)` 给
        //   123457（.NET 对 decimal 走四舍五入）⇒ 帧上逐位可见。上面那条 pin 的 MONEY 给的是 **long**，
        //   类型本身就不对 ⇒ 这条偏移在台架里一直隐形（80-/82- 首次进真库 A/B 判出同一条缺陷时，
        //   只改了 0x80/00 与 0x81 两处，`CSiegeOwnerGuildMasterHandler.ReadInt64` 这个共用读数还留着
        //   Convert.ToInt64 ⇒ 用它的 0x80/06 与 0x80/08 两支仍是四舍五入）。下面两支就是挡这件事的。
        {
            DataTable rows = SiegeRow(("QueryResult", 1), ("MONEY", 123456.78m),
                ("TAX_RATE_CHAOS", 0), ("TAX_RATE_STORE", 0), ("TAX_HUNT_ZONE", 0));
            var db = new Gap26ScriptDb(c => c.Kind == "reader" ? rows
                : throw new InvalidOperationException("unexpected " + c.Kind));
            var handler = new CSiegeCastleTaxInfoHandler(log, db, GateOptions());
            handler.HandleAsync(SiegeRequest(0x06), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] hit = peer.ReadAsync(0x30, CancellationToken.None).GetAwaiter().GetResult();
            Assert(BinaryPrimitives.ReadInt64LittleEndian(hit.AsSpan(24, 8)) == 123456L,
                "X16: 0x80/06 的 money 列必须向零截断（123456.78 ⇒ 123456；改回 Convert.ToInt64 当场红）");
        }
        {
            DataTable rows = SiegeRow(("QueryResult", 1), ("MONEY", -123456.78m));
            var db = new Gap26ScriptDb(c => c.Kind == "reader" ? rows
                : throw new InvalidOperationException("unexpected " + c.Kind));
            var handler = new CSiegeModifyMoney2Handler(log, db, GateOptions());
            handler.HandleAsync(SiegeRequest(0x08), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] hit = peer.ReadAsync(0x28, CancellationToken.None).GetAwaiter().GetResult();
            Assert(BinaryPrimitives.ReadInt64LittleEndian(hit.AsSpan(32, 8)) == -123456L,
                "X16: 0x80/08 ModifyMoney 同一条读数 ⇒ 负 money 也向零截断（-123456，不是 -123457）");
        }
    }

    private static DataTable SiegeRow(params (string Column, object Value)[] values)
    {
        var table = new DataTable();
        foreach ((string column, object value) in values)
            table.Columns.Add(column, value.GetType());
        table.Rows.Add(values.Select(v => v.Value).ToArray());
        return table;
    }

    private static byte[] SiegeRequest(byte sub)
    {
        var req = new byte[0x30];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = sub;
        req[8] = 0x80;
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(10, 2), 1);
        return req;
    }

    // ── X17：0x75/01 神器存档 —— count 门 + 事务 + ItemInfo 二进制绑定 ───────────
    //
    // 一手锚点 `_dispatcher_296e0.txt:3768-3807`（case 0x75/1）：
    //   count=*(i32*)(req+36)，行跨度 29B（GroupIndex@48+29i…ItemInfo 25B@52+29i），
    //   DELETE 后逐条 INSERT；ItemInfo 用 SQLBindParameter(SQL_C_BINARY(-2), cbColDef=25)。
    // 原版不校验 count、也不开事务；本轮按数据保全加固加「除法门 + 单事务」，
    // 行界按实际所需 25B（旧实现 o+29 ⇒ 紧凑帧 48+29n 的最后一行被跳过）。
    private static void VerifyArtifactSaveGuardAndBinaryBlob()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        // ① 紧凑单条帧 77B：旧守卫 52+29=81 > 77 会 DELETE 后零插入；新守卫存 1 条
        var oneDb = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CArtifactSaveHandler(log, oneDb, GateOptions())
            .HandleAsync(ArtifactSaveRequest(1), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(oneDb.Calls.Count == 2 && oneDb.Calls[0].Sql.StartsWith("DELETE FROM ArtifactSystem")
               && oneDb.Calls[1].Sql.StartsWith("INSERT INTO ArtifactSystem"),
            $"X17: 0x75/01 紧凑 77B/1 条 = DELETE+INSERT（旧行界多要 4B，实际 {oneDb.Calls.Count} 条语句）");
        Assert(oneDb.BeginTransactionCount == 1 && oneDb.CommitCount == 1 && oneDb.TransactionDisposeCount == 1,
            "X17: 0x75/01 DELETE+INSERT 同一事务提交一次");
        Assert(oneDb.Calls[1].Values[6] is byte[] blob && blob.Length == 25 && blob[0] == 0xC0
               && oneDb.Calls[1].Types[6] == System.Data.DbType.Binary,
            "X17: 0x75/01 ItemInfo 以 25B 二进制绑定（原版 SQL_C_BINARY；旧实现 VarChar 会截断 0x00）");

        // ② count 溢出帧：77B 紧凑帧 + count=0x20000000 ⇒ 零连接零语句
        var overflow = ArtifactSaveRequest(1);
        BinaryPrimitives.WriteInt32LittleEndian(overflow.AsSpan(36, 4), 0x20000000);
        var overflowDb = new Gap26ScriptDb(c => (object?)1);
        new CArtifactSaveHandler(log, overflowDb, GateOptions())
            .HandleAsync(overflow, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(overflowDb.OpenCount == 0 && overflowDb.Calls.Count == 0,
            "X17: 0x75/01 count 越界必须整帧拒收（旧实现先 DELETE 再越界/截断）");

        // ③ 两条紧凑帧 106B：旧守卫只存 i=0；新守卫存满 2 条
        var twoDb = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CArtifactSaveHandler(log, twoDb, GateOptions())
            .HandleAsync(ArtifactSaveRequest(2), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(twoDb.Calls.Count == 3, $"X17: 0x75/01 紧凑 106B/2 条必须存满 2 条（实际 {twoDb.Calls.Count - 1} 条）");

        // ④ 中途 INSERT 失败：不得提交
        int attempted = 0;
        var failDb = new Gap26ScriptDb(c =>
        {
            if (c.Kind != "nonquery") throw new InvalidOperationException("unexpected " + c.Kind);
            if (++attempted >= 2) throw new InvalidOperationException("scripted INSERT failure");
            return (object?)1;
        });
        new CArtifactSaveHandler(log, failDb, GateOptions())
            .HandleAsync(ArtifactSaveRequest(2), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(failDb.CommitCount == 0 && failDb.TransactionDisposeCount == 1,
            "X17: 0x75/01 INSERT 失败不得提交（旧实现 DELETE 已生效）");
    }

    private static byte[] ArtifactSaveRequest(int entries)
    {
        var req = new byte[48 + 29 * entries];   // 紧凑帧：官方上游按 48+29n 发送
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x01;
        req[8] = 0x75;
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 12);
        System.Text.Encoding.ASCII.GetBytes("Hero").CopyTo(req, 23);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(36, 4), entries);
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(40, 8), 0x1122334455667788L);
        for (int i = 0; i < entries; i++)
        {
            int row = 48 + 29 * i;
            req[row] = (byte)(0x10 + i);
            req[row + 1] = (byte)(0x20 + i);
            req[row + 2] = (byte)(0x30 + i);
            req[row + 3] = (byte)(0x40 + i);
            req.AsSpan(row + 4, 25).Fill((byte)(0xC0 + i));
        }
        return req;
    }

    // ── X18：0x18/34 · 0x27/02 限时道具逐条收敛 ─────────────────────────────
    //
    // 一手锚点 `_dispatcher_296e0.txt:2046-2088`（0x18/34）与 `:2722-2764`（0x27/02）：
    // 原版逐条 `probe → INSERT/UPDATE`，不检查 sub_140061E40 返回值、单条失败继续。
    // 旧实现把整轮放在一个 try 里，任一条异常就丢掉其余条目；现改条目级 catch。
    private static void VerifyPeriodicItemPerEntryIsolation()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        var empty = new DataTable();
        empty.Columns.Add("ItemSerial", typeof(int));
        int writes = 0;
        var db = new Gap26ScriptDb(c =>
        {
            if (c.Kind == "reader") return empty;
            if (c.Kind != "nonquery") throw new InvalidOperationException("unexpected " + c.Kind);
            if (++writes == 1) throw new InvalidOperationException("scripted first-item failure");
            return (object?)1;
        });
        new CCashShopPeriodicItemHandler(log, db, GateOptions())
            .HandleAsync(PeriodicItemRequest(2), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(writes == 2 && db.Calls.Count == 4,
            $"X18: 0x18/34 首条失败后必须继续处理第二条（旧实现整轮中断，实际 {db.Calls.Count} 条语句）");

        var muun = new Gap26ScriptDb(c => c.Kind switch
        {
            "reader" => empty,
            "nonquery" => (object?)1,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        new CMuunPeriodItemHandler(log, muun, GateOptions())
            .HandleAsync(PeriodicItemRequest(2), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(muun.Calls.Count == 4 && muun.Calls.Count(c => c.Kind == "reader") == 2,
            "X18: 0x27/02 两条各 probe 一次 + 写一次");
    }

    private static byte[] PeriodicItemRequest(int entries)
    {
        var req = new byte[24 + 8 * entries];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x34;
        req[8] = 0x18;
        req[23] = (byte)entries;
        for (int i = 0; i < entries; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(24 + 8 * i, 4), 100 + i);
            BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(28 + 8 * i, 4), 200 + i);
        }
        return req;
    }

    // ── X19：0x7C/00 个人商店 Items 槽区 = varbinary 原始字节 ─────────────────
    //
    // 一手判据：`PersonalShopRenewalList.Items` 是 `varbinary(2880)`
    // （MUPAK `MuOnline Create Script.sql`），原版写侧 `SQL_C_BINARY` 存原始槽区；
    // 读侧 SQL_C_CHAR 得到 hex 文本再 `sub_1400621D0` 解码 ⇒ 净效果 = 原始字节。
    // 旧读路径把 ODBC 返回的原始 byte[] 先 ASCII 成串、再当 hex 解析 ⇒ 非 ASCII 槽区损坏。
    private static void VerifyPersonalShopItemsRawBlob()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        var items = new byte[2880];
        for (int i = 0; i < items.Length; i++) items[i] = (byte)(i * 7 + 3);
        items[0] = 0x00;
        items[1] = 0x80;
        items[2] = 0xFF;
        items[3] = 0x7F;
        items[143] = 0xAA;
        items[2879] = 0x55;

        var table = new DataTable();
        table.Columns.Add("ShopName", typeof(string));
        table.Columns.Add("Status", typeof(int));
        table.Columns.Add("Items", typeof(byte[]));
        table.Rows.Add("MyShop", 3, items);

        var db = new Gap26ScriptDb(c => c.Kind == "reader"
            ? table
            : throw new InvalidOperationException("unexpected " + c.Kind));
        var handler = new CPersonalShopHandler(0x00, log, db, GateOptions());
        handler.HandleAsync(PersonalShopReadRequest(), peer.Connection, CancellationToken.None)
            .GetAwaiter().GetResult();
        byte[] frame = peer.ReadAsync(2968, CancellationToken.None).GetAwaiter().GetResult();

        Assert(frame[36] == 1 && frame[82] == 3,
            "X19: 0x7C/00 有行标志/[82]=Status 正常");
        Assert(frame.AsSpan(84, 2880).SequenceEqual(items),
            "X19: 0x7C/00 槽区逐字节等于 varbinary 原始内容（旧 ASCII+hex 反解会损坏 0x80/0xFF 等字节）");
    }

    private static byte[] PersonalShopReadRequest()
    {
        var req = new byte[56];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[8] = 0x7C;
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(48, 8), 0x1122334455667788L);
        return req;
    }

    // ── X20：C1 旧季注册帧（0x3A / 0x3D）与 Extra ─────────────────────────────
    //
    // S12 发送侧 `h.size = sizeof(SDHP_SERVERINFO) = 0x3D`（ServerVIP@58、MaxHWIDUseCount@59..60）；
    // 旧实现强等 `packet[1]==0x3A` 会把 0x3D 帧整帧拒收，并把 [0x3A-2] 当 Extra ⇒ 恒等于 ServerCode。
    // C1 帧没有分组字段：Extra 置 0，分组广播走 DEVS 路径 [66..67]。
    private static void VerifyLegacyRegistrationFrame()
    {
        byte[] Legacy(byte size, string name)
        {
            var p = new byte[Math.Max((int)size, 0x3A)];
            p[0] = 0xC1;
            p[1] = size;
            p[2] = 0;
            p[3] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4, 2), 55901);
            Handlers.GbkInit.Ensure();
            System.Text.Encoding.GetEncoding("GBK").GetBytes(name).CopyTo(p, 6);
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x38, 2), 20);
            return p;
        }

        var f3a = Legacy(0x3A, "神罚一区");
        Assert(DataProtocol.TryParseRegistration(f3a, out var r3a)
               && r3a.Port == 55901 && r3a.ServerCode == 20 && r3a.Name == "神罚一区" && r3a.Extra == 0,
            "X20: C1 0x3A 注册帧可解析，GBK 服名不丢字，Extra=0（不再复制 ServerCode）");

        var f3d = Legacy(0x3D, "LegacyGS");
        f3d[0x3A] = 1;   // ServerVIP
        f3d[0x3B] = 2;   // MaxHWIDUseCount 低字节 —— 不得被当成 Extra
        Assert(DataProtocol.TryParseRegistration(f3d, out var r3d)
               && r3d.ServerCode == 20 && r3d.Extra == 0,
            "X20: S12 0x3D 注册帧必须受理，且 ServerVIP/MaxHWID 不污染 Extra");

        Assert(!DataProtocol.TryParseRegistration(Legacy(0x39, "x"), out _),
            "X20: 小于 0x3A 的 C1 帧仍拒收");
    }

    // ── X21：Gens ColInt 按 atoi 容错（varchar 列不抛） ─────────────────────────
    //
    // 原版从绑定缓冲走 atoi：非数字串 → 0、NULL → 0、列缺失 → -1，均不抛。
    // 旧实现 Convert.ToInt32(string) 对 "abc" 抛 FormatException，被上层 catch 吞成 result=1。
    private static void VerifyGensColIntTolerant()
    {
        var table = new DataTable();
        table.Columns.Add("Rank", typeof(string));
        table.Columns.Add("Contribution", typeof(string));
        table.Columns.Add("NullCol", typeof(int));
        table.Rows.Add("12abc", "abc", DBNull.Value);
        using var reader = table.CreateDataReader();
        Assert(reader.Read(), "X21: 测试行可读");
        Assert(GensFrames.ColInt(reader, "Rank") == 12,
            "X21: \"12abc\" 按 atoi ⇒ 12（不抛）");
        Assert(GensFrames.ColInt(reader, "Contribution") == 0,
            "X21: \"abc\" 按 atoi ⇒ 0（旧实现 FormatException）");
        Assert(GensFrames.ColInt(reader, "NullCol") == 0,
            "X21: NULL ⇒ 0");
        Assert(GensFrames.ColInt(reader, "Missing") == -1,
            "X21: 列缺失 ⇒ -1");
    }

    // ── X21b：0x0B 改名的结果码必须按「列 0」读 ───────────────────────────────
    //
    // WZ_RenameCharacter 的返回是 `SELECT @Result` ⇒ 结果集的列**没有名字**。
    // 旧实现按列名 QueryResult 找、找不到就 result=0 ⇒ 「新名已被占（@Result=1）」也回成功。
    // 2026-11-01 由 NativeAB 的 0b-taken 判出（原版 [54]=1 / 我方 0），改成按列 0 取。
    private static void VerifyRenameResultIsFirstColumn()
    {
        var table = new DataTable();
        // 刻意不叫 QueryResult：这正是 SP 的实际形状（SELECT @Result ⇒ 无别名列）。
        table.Columns.Add(string.Empty, typeof(object));
        table.Rows.Add(1);
        table.Rows.Add(0);
        table.Rows.Add(DBNull.Value);
        table.Rows.Add("2x");
        using var reader = table.CreateDataReader();
        Assert(reader.Read() && CRenameHandler.ResultFromRow(reader) == 1,
            "X21b: 无名首列 = 1 ⇒ 1（旧实现按列名找不到 ⇒ 回 0，即「被拒也报成功」）");
        Assert(reader.Read() && CRenameHandler.ResultFromRow(reader) == 0,
            "X21b: 首列 = 0 ⇒ 0");
        Assert(reader.Read() && CRenameHandler.ResultFromRow(reader) == 0,
            "X21b: 首列 NULL ⇒ atoi 空串 = 0");
        Assert(reader.Read() && CRenameHandler.ResultFromRow(reader) == 2,
            "X21b: 首列 \"2x\" 按 atoi ⇒ 2（不抛）");
    }

    // ── X22：0x71 离线记录删除 —— 短包不抛 + 精确值匹配原子删除 ───────────────
    //
    // 原版 map miss 静默返回；旧实现对 len<=23 的帧把 length=0 交给 ReadStr（startIndex 越界）
    // 抛异常冒泡到 dispatcher。另 TryGetValue→TryRemove 之间有并发窗口，会把别人刚写入的新值删掉。
    private static void VerifyOfflineMapRemoval()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        var handler = new COfflineDataMapHandler(log, GateOptions(), _ => 7);

        // 短帧：12B（有 userIndex 无 key）/ 23B（key 起点即末尾）都不得抛
        handler.HandleAsync(new byte[12], peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        handler.HandleAsync(new byte[23], peer.Connection, CancellationToken.None).GetAwaiter().GetResult();

        const string Key = "X22KEY";
        try
        {
            var rec = new byte[40];
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(32, 4),
                COfflineDataMapHandler.BuildExpectedKey(0x1234, 7));
            COfflineDataMapHandler.OfflineMap[Key] = rec;
            CQueryManagerHandler.ServerDirectory[Key] = new byte[CQueryManagerHandler.RecCSize];

            var req = new byte[23 + Key.Length + 1];
            System.Text.Encoding.ASCII.GetBytes(Key).CopyTo(req, 23);
            BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(10, 2), 0x1234);

            handler.HandleAsync(req, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!COfflineDataMapHandler.OfflineMap.ContainsKey(Key)
                   && !CQueryManagerHandler.ServerDirectory.ContainsKey(Key),
                "X22: 0x71 命中后同时删除 OfflineMap 与 ServerDirectory");

            // 值匹配语义：不同的 byte[] 引用不得删除（防并发覆盖后误删）
            var recA = new byte[40];
            var recB = new byte[40];
            COfflineDataMapHandler.OfflineMap[Key] = recA;
            bool removedWrong = ((ICollection<KeyValuePair<string, byte[]>>)COfflineDataMapHandler.OfflineMap)
                .Remove(new KeyValuePair<string, byte[]>(Key, recB));
            Assert(!removedWrong && COfflineDataMapHandler.OfflineMap.ContainsKey(Key),
                "X22: (key,value) 不匹配时不得删除（旧 TryRemove(key) 会误删并发新值）");
        }
        finally
        {
            COfflineDataMapHandler.OfflineMap.TryRemove(Key, out _);
            CQueryManagerHandler.ServerDirectory.TryRemove(Key, out _);
        }
    }

    // ── X23：0x18/31 三币扣减与 0xF8/FE 三表全清 —— 单事务 ────────────────────
    //
    // 两条原生都是「逐条自动提交」：0x18/31 是 SELECT 后另发 UPDATE，并发双读旧余额；
    // 0xF8/FE 是三条 DELETE，中途失败留下半清状态。本实现按数据保全加固并入单事务
    // （0x18/31 另加 UPDLOCK/HOLDLOCK），金额/清除语义不变。
    private static void VerifyShopAndArcaTransactions()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        // 0x18/31：余额 100/50/10，扣 10/20/30 ⇒ 90/30/0
        var wallet = new DataTable();
        wallet.Columns.Add("WCoinC", typeof(int));
        wallet.Columns.Add("WCoinP", typeof(int));
        wallet.Columns.Add("GoblinPoint", typeof(int));
        wallet.Rows.Add(100, 50, 10);
        var tripleDb = new Gap26ScriptDb(c => c.Kind switch
        {
            "reader" => wallet,
            "nonquery" => (object?)1,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        new CCashShopTripleHandler(log, tripleDb, GateOptions())
            .HandleAsync(TripleRequest(), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(tripleDb.Calls.Count == 2 && tripleDb.BeginTransactionCount == 1 && tripleDb.CommitCount == 1,
            "X23: 0x18/31 扣减在同一事务内提交（SELECT 带 UPDLOCK/HOLDLOCK）");
        var upd = tripleDb.Calls[1].Values;
        Assert(Convert.ToInt32(upd[0]) == 90 && Convert.ToInt32(upd[1]) == 30 && Convert.ToInt32(upd[2]) == 0,
            "X23: 0x18/31 扣减结果 90/30/0（余额不足置 0，延续原版 clamp）");

        // 0xF8/FE：三条 DELETE 单事务
        var resetDb = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? (object?)1
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CArcaBattleResetHandler(log, resetDb, GateOptions())
            .HandleAsync(new byte[12], peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(resetDb.Calls.Count == 3 && resetDb.BeginTransactionCount == 1 && resetDb.CommitCount == 1,
            "X23: 0xF8/FE 三条 DELETE 单事务提交");

        int attempted = 0;
        var failDb = new Gap26ScriptDb(c =>
        {
            if (c.Kind != "nonquery") throw new InvalidOperationException("unexpected " + c.Kind);
            if (++attempted >= 2) throw new InvalidOperationException("scripted second DELETE failure");
            return (object?)1;
        });
        new CArcaBattleResetHandler(log, failDb, GateOptions())
            .HandleAsync(new byte[12], peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(failDb.CommitCount == 0 && failDb.TransactionDisposeCount == 1,
            "X23: 0xF8/FE 中途失败不得提交（旧实现前一条 DELETE 已生效）");
    }

    // ── X24：0x0B 改名取**首列**（不是 QueryResult 列） ─────────────────────────
    //
    // ★ 2026-11-01 由 NativeAB 的 `0b-taken` 改判：这条原来钉的是「取名为 QueryResult 的列」，
    //   依据是伪码读法推测；而 SP 原文是 `SELECT @Result`（**无别名列**），原版取的是绑定缓冲里的
    //   **第一列**（`v469 = atoi(&byte_1401B73D2[v32])`）。真库里两侧对拍：新名被占时原版 [54]=1、
    //   按列名取的旧实现给 0 ⇒ 判据必须反过来钉。夹具仍留两列（首列 7 / 名为 QueryResult 的列 "3"），
    //   因为**只有两列取值不同，这条针才分得开两种读法**。
    private static void VerifyRenameQueryResultColumn()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        var table = new DataTable();
        table.Columns.Add("Other", typeof(int));
        table.Columns.Add("QueryResult", typeof(string));
        table.Rows.Add(7, "3");                     // 首列 7，另一列 3 ⇒ 必须取**首列**
        var db = new Gap26ScriptDb(c => c.Kind == "reader"
            ? table
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CRenameHandler(log, db, GateOptions())
            .HandleAsync(RenameRequest(), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        byte[] frame = peer.ReadAsync(56, CancellationToken.None).GetAwaiter().GetResult();
        Assert(frame[54] == 7, $"X24: 0x0B result 取首列（按列名 QueryResult 取 ⇒ 3；SP 的列是无名的）实际 {frame[54]}");

        // 第二支钉的是 SP 的**真实形状**：结果集只有一列（`SELECT @Result`，无别名）。
        // 旧实现在这张表上找不到 QueryResult 列 ⇒ 静默回 0 ⇒ 与新实现（取该列 = 7）可分辨。
        var singleColumn = new DataTable();
        singleColumn.Columns.Add("Other", typeof(int));
        singleColumn.Rows.Add(7);
        var db2 = new Gap26ScriptDb(c => c.Kind == "reader"
            ? singleColumn
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CRenameHandler(log, db2, GateOptions())
            .HandleAsync(RenameRequest(), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        byte[] frame2 = peer.ReadAsync(56, CancellationToken.None).GetAwaiter().GetResult();
        Assert(frame2[54] == 7, "X24: 0x0B 单列结果集（SP 的真实形状）必须取该列 ⇒ 7（按列名找不到就回 0 的旧读法会被 SP 的 1 骗成「改名成功」）");

        // 首列 NULL ⇒ atoi 空串 = 0（不是「无行」的 1）
        var nullColumn = new DataTable();
        nullColumn.Columns.Add("Other", typeof(int));
        nullColumn.Rows.Add(DBNull.Value);
        var db3 = new Gap26ScriptDb(c => c.Kind == "reader"
            ? nullColumn
            : throw new InvalidOperationException("unexpected " + c.Kind));
        new CRenameHandler(log, db3, GateOptions())
            .HandleAsync(RenameRequest(), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        byte[] frame3 = peer.ReadAsync(56, CancellationToken.None).GetAwaiter().GetResult();
        Assert(frame3[54] == 0, "X24: 0x0B 首列 NULL ⇒ 0（无行才是 1，两者不得混）");
    }

    private static byte[] RenameRequest()
    {
        var req = new byte[54];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[8] = 0x0B;
        System.Text.Encoding.ASCII.GetBytes("OldName").CopyTo(req, 12);
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 32);
        System.Text.Encoding.ASCII.GetBytes("NewName").CopyTo(req, 43);
        return req;
    }

    private static byte[] TripleRequest()
    {
        var req = new byte[48];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x31;
        req[8] = 0x18;
        req[23] = 0;                                   // 名字源 = req[12]
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 12);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(36, 4), 10);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(40, 4), 20);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(44, 4), 30);
        return req;
    }

    // ── X25：选角 Reset 家族逐过程容错 ─────────────────────────────────────
    //
    // 原版每个 WZ_Get*ResetInfo 独立调用，缺过程只影响该字段；旧实现三条同在
    // 外层 try 内，任一过程缺失会跳过 MasterLevel/寻队/DngPvP/GameIDC 却仍以 found=1 回帧。
    private static void VerifySelectProcTolerance()
    {
        var db = new Gap26ScriptDb(c => c.Kind switch
        {
            "scalar" when c.Sql.Contains("WZ_GetResetInfo", StringComparison.Ordinal)
                => throw new InvalidOperationException("scripted missing proc"),
            "scalar" => (object?)7,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        using var conn = db.Create();
        byte[] resp = new byte[16];
        bool ok1 = CCharacterSelectHandler.TryFillProcInt(conn, "WZ_GetResetInfo", "acct", "Hero", resp, 4,
            CancellationToken.None).GetAwaiter().GetResult();
        Assert(!ok1 && BinaryPrimitives.ReadInt32LittleEndian(resp.AsSpan(4, 4)) == 0,
            "X25: 缺过程返回 false，字段保持默认，不抛出");
        bool ok2 = CCharacterSelectHandler.TryFillProcInt(conn, "WZ_GetMasterResetInfo", "acct", "Hero", resp, 8,
            CancellationToken.None).GetAwaiter().GetResult();
        Assert(ok2 && BinaryPrimitives.ReadInt32LittleEndian(resp.AsSpan(8, 4)) == 7,
            "X25: 后续过程仍可执行并写回字段（旧实现整条中断）");
    }

    // ── X26：0x81 ReadInt 缺列不抛（否则整帧无回包） ─────────────────────────
    private static void VerifySiege81ReadIntTolerance()
    {
        var table = new DataTable();
        table.Columns.Add("A", typeof(int));
        table.Rows.Add(5);
        using var reader = table.CreateDataReader();
        Assert(reader.Read(), "X26: 测试行可读");
        Assert(CSiege81Handler.ReadInt(reader, "A") == 5, "X26: 有列正常取值");
        Assert(CSiege81Handler.ReadInt(reader, "Missing") == -1,
            "X26: 缺列返回 -1，不抛异常（旧实现 GetOrdinal 抛 → 整帧无回包）");
    }

    // ── X27：0xFD/17 死亡台账双行单事务 ─────────────────────────────────────
    //
    // 原版两次 upsert 各自自动提交；第二行失败会留下“Murdered+1 而 Killed 未+1”的永久偏差，
    // 且 SELECT COUNT→INSERT 有 TOCTOU。现改单事务 + UPDLOCK/HOLDLOCK 范围锁。
    private static void VerifyDeathRecordsTransaction()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();

        var db = new Gap26ScriptDb(c => c.Kind switch
        {
            "scalar" => (object?)0,
            "nonquery" => (object?)1,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        new CDeathRecordsHandler(0x17, log, db, GateOptions())
            .HandleAsync(DeathRecordRequest(), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(db.Calls.Count == 4 && db.BeginTransactionCount == 1 && db.CommitCount == 1,
            $"X27: 0xFD/17 两行 upsert 同一事务提交（实际 {db.Calls.Count} 条语句）");
        Assert(db.Calls[0].Sql.Contains("UPDLOCK,HOLDLOCK", StringComparison.Ordinal),
            "X27: 0xFD/17 存在性探测带 UPDLOCK/HOLDLOCK（封 TOCTOU）");

        int attempted = 0;
        var failDb = new Gap26ScriptDb(c => c.Kind switch
        {
            "scalar" => (object?)0,
            "nonquery" => ++attempted >= 2
                ? throw new InvalidOperationException("scripted second row failure")
                : (object?)1,
            _ => throw new InvalidOperationException("unexpected " + c.Kind),
        });
        new CDeathRecordsHandler(0x17, log, failDb, GateOptions())
            .HandleAsync(DeathRecordRequest(), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(failDb.CommitCount == 0 && failDb.TransactionDisposeCount == 1,
            "X27: 第二行失败不得提交（旧实现第一行已生效）");
    }

    private static byte[] DeathRecordRequest()
    {
        var b = new byte[88];
        b[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(1, 4), b.Length);
        b[5] = 0xF9;
        b[6] = 0x17;
        b[8] = 0xFD;
        System.Text.Encoding.ASCII.GetBytes("Victim").CopyTo(b, 10);
        b[21] = 1;
        System.Text.Encoding.ASCII.GetBytes("Killer").CopyTo(b, 22);
        b[33] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(36, 4), 11);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40, 4), 12);
        System.Text.Encoding.ASCII.GetBytes("KGuild").CopyTo(b, 44);
        System.Text.Encoding.ASCII.GetBytes("VGuild").CopyTo(b, 55);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(68, 4), 3);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(72, 8), 100);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(80, 8), 200);
        return b;
    }

    // ── X28：0xEE/02 自增 flag 与 0xEC/00 计数列值域 ─────────────────────────
    private static void VerifyEventChipsAndEntryLimit()
    {
        Assert(CEventChipsHandler.IncrementFlag(-1) == 0 && CEventChipsHandler.IncrementFlag(0) == 1
               && CEventChipsHandler.IncrementFlag(5) == 1,
            "X28: 0xEE/02 仅 chips != -1 才置成功位（旧实现有行即 1 ⇒ 缺列假成功）");

        // 驱动生产 handler：结果集无 EventChips 列 ⇒ chips=-1、flag 必须为 0
        using (var log = NewGateLog())
        using (var peer = CrossServerTestPeer.OpenAsync(CancellationToken.None).GetAwaiter().GetResult())
        {
            var row = new DataTable();
            row.Columns.Add("Other", typeof(int));
            row.Rows.Add(1);
            var db = new Gap26ScriptDb(c => c.Kind switch
            {
                "nonquery" => (object?)1,
                "reader" => row,
                _ => throw new InvalidOperationException("unexpected " + c.Kind),
            });
            new CEventChipsHandler(log, db, GateOptions())
                .HandleAsync(EventChipsIncrementRequest(), peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
            byte[] frame = peer.ReadAsync(32, CancellationToken.None).GetAwaiter().GetResult();
            Assert(frame[28] == 0 && BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(30, 2)) == -1,
                "X28: 0xEE/02 缺 EventChips 列 ⇒ flag=0、chips=-1（旧实现 flag=1 假成功）");
        }

        static byte Read(object? value)
        {
            var t = new DataTable();
            t.Columns.Add("Entry", typeof(object));
            t.Rows.Add(value);
            using var r = t.CreateDataReader();
            r.Read();
            return CEventEntryLimitHandler.ReadEntry(r, "Entry");
        }

        Assert(Read(300) == 255, "X28: 0xEC/00 计数 300 ⇒ 255（旧实现 Convert.ToByte 抛 Overflow）");
        Assert(Read(-1) == 0, "X28: 0xEC/00 负值 ⇒ 0");
        Assert(Read(DBNull.Value) == 0xFF, "X28: 0xEC/00 NULL ⇒ 0xFF（原版口径）");

        var missing = new DataTable();
        missing.Columns.Add("Other", typeof(int));
        missing.Rows.Add(1);
        using (var mr = missing.CreateDataReader())
        {
            mr.Read();
            Assert(CEventEntryLimitHandler.ReadEntry(mr, "Entry") == 0xFF, "X28: 0xEC/00 缺列 ⇒ 0xFF");
        }
    }

    private static byte[] EventChipsIncrementRequest()
    {
        var req = new byte[28];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = 0x02;
        req[8] = 0xEE;
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 17);
        return req;
    }

    // ── X29：INI 布尔文本解析 + Family0F 定长写 GBK 注册 ─────────────────────
    private static void VerifyIniBooleanAndFamilyGbk()
    {
        string path = Path.Combine(Path.GetTempPath(), "ds-ini-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            File.WriteAllText(path,
                "[X]\r\nCaptureOnly=false\r\nUseControlIP=yes\r\nEnableSymbolsOnName=1\r\nOff=off\r\nBad=maybe\r\n");
            IniDocument ini = IniDocument.Load(path);
            Assert(!ini.GetBoolean("X", "CaptureOnly", true),
                "X29: 文本 false 必须解析为 false（旧实现回落默认 true ⇒ 采集模式卡登录）");
            Assert(ini.GetBoolean("X", "UseControlIP", false), "X29: yes ⇒ true");
            Assert(ini.GetBoolean("X", "EnableSymbolsOnName", false), "X29: 1 ⇒ true");
            Assert(!ini.GetBoolean("X", "Off", true), "X29: off ⇒ false");
            Assert(ini.GetBoolean("X", "Bad", true), "X29: 无法识别的值回落 fallback");
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }

        var table = new DataTable();
        table.Columns.Add("N", typeof(string));
        table.Rows.Add("测试");
        using var reader = table.CreateDataReader();
        reader.Read();
        byte[] dest = new byte[12];
        Family0F.WriteFixed(reader, "N", dest, 0, 8);
        Assert(dest.AsSpan(0, 4).SequenceEqual(new byte[] { 0xB2, 0xE2, 0xCA, 0xD4 }),
            "X29: Family0F.WriteFixed 中文按 GBK 落帧（缺 GbkInit 时首调会抛异常丢整帧）");
    }

    // ── X30：账号查询名 11B 截断 + 0xFC/05 免建连回显 ───────────────────────
    private static void VerifyAccountNameClampAndDevilEcho()
    {
        var req = new byte[80];
        System.Text.Encoding.ASCII.GetBytes("ABCDEFGHIJKLMNOPQRST").CopyTo(req, 57);
        Assert(CCharacterAccountQueryHandler.ReadCharName(req) == "ABCDEFGHIJK",
            "X30: 0x18/02 角色名只取 11B（旧实现读包尾会把 [68..] 业务字段并进 Name 键）");

        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        var db = new Gap26ScriptDb(_ => throw new InvalidOperationException("pure echo must not touch DB"));
        byte[] frameReq = new byte[18];
        frameReq[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frameReq.AsSpan(1, 4), 18);
        frameReq[5] = 0xF9;
        frameReq[6] = 0x05;
        frameReq[8] = 0xFC;
        frameReq[10] = 1;   // mode ∉ {2,3,4} ⇒ 12B 空表帧
        new CDevilSquareFinalHandler(0x05, log, db, GateOptions())
            .HandleAsync(frameReq, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        byte[] reply = peer.ReadAsync(12, CancellationToken.None).GetAwaiter().GetResult();
        Assert(db.OpenCount == 0 && reply[8] == 0xFC && reply[6] == 0x05
               && reply[10] == 0 && reply[11] == 1,
            "X30: 0xFC/05 mode∉{2,3,4} 不建连，仍回 12B 空表帧（旧实现 DB 不可达时无应答）");
    }

    // ── X31：0x0F/04 与 0x0F/03 的**在位件**判据 ─────────────────────────────
    // ★ 2026-11-01：这一支原来驱动的是死件 `CCashShop0FHandler(0x0F,0x03/0x04)`（派发表上没有它的位），
    //   且它对 0x0F/03 的整套判据是**错的**：一手伪码 sub_14001CA50 里 0x0F/03 不是「查两币」，
    //   而是「查两币 → 判够不够 → EXEC WZ_RenameCharacter → 按返回码扣币」，状态落回帧 [54]。
    //   死件已删。⚠ 在位两件把命令强转成 (OdbcCommand)，而 OdbcCommand 是 sealed ⇒ 脚本库连接
    //   Gap26ScriptDb 驱动不了它们（原死件用 (DbCommand) 才碰巧可驱动）⇒ 这里钉的是纯函数腿，
    //   端到端形状由 NativeAB 0f-04-* 三支真库对拍承担。
    private static void VerifyCashShop0FDeductAndQuery()
    {
        // 0x0F/04（sub_14004F1A0，40B）：[32]=status · [36..39]=req[44..47] 回显 ·
        //   [10..22] 与 [24..31] 逐字节回显 · [23] 与 [33..35] = 原版栈填充、一字节不写
        //   （X1 已钉归零，这里钉「发送体用的就是这个纯函数」）。
        byte[] req4 = CashShop0FRequest(0x04, 30);
        req4[23] = 0xF7;
        byte[] deduct = CCashShopPointHandler.BuildResponse(req4, 0);
        Assert(deduct.Length == 40 && deduct[32] == 0
               && BinaryPrimitives.ReadInt32LittleEndian(deduct.AsSpan(36, 4)) == 30,
            "X31: 0x0F/04 在位件 40B / [32]=result / [36..39]=req[44..47]");
        Assert(deduct.AsSpan(10, 13).SequenceEqual(req4.AsSpan(10, 13))
               && deduct.AsSpan(24, 8).SequenceEqual(req4.AsSpan(24, 8)),
            "X31: 0x0F/04 在位件 [10..22] 与 [24..31] 逐字节回显请求");
        Assert(deduct[23] == 0 && deduct[33] == 0 && deduct[34] == 0 && deduct[35] == 0,
            "X31: 0x0F/04 在位件 [23] 与 [33..35] 归 0（栈填充；既不硬写 FF 也不回显 req[23]=F7，写 FF 或回显当场红）");

        // 0x0F/03（sub_14001CA50，56B）：整帧只有「请求回显 + [54]=状态」——
        //   既没有币数也没有 result dword；死件当年往 [10..17] 写 WCoinP/WCoinC 就是把别的帧的形状
        //   套了过来。[23] 与 [55] 原版一字节不写：2026-11-01 的 25 张帧恒 FF 曾判「稳定⇒复现」，
        //   2026-11-04 原版进程同批用例给 00 ⇒ 跨进程不稳定 ⇒ 现按本仓口径「不稳定一律归零 + 收窗」处理。
        byte[] req3 = RenamePointsRequest();
        byte[] q3 = CRenameCharacterPointsHandler.BuildResponse(req3, 2);
        Assert(q3.Length == 56 && q3[54] == 2 && q3[23] == 0x00 && q3[55] == 0x00,
            "X31: 0x0F/03 在位件 56B / 状态在 [54] / [23] 与 [55] 归 0（无写点，2026-11-04 反证后改判；再写 FF 判红）");
        Assert(q3.AsSpan(10, 13).SequenceEqual(req3.AsSpan(10, 13))
               && q3.AsSpan(24, 30).SequenceEqual(req3.AsSpan(24, 30)),
            "X31: 0x0F/03 在位件 [10..22] 与 [24..53] 逐字节回显请求（原版 4 组重叠拷贝的净效果）");
        Assert(!CRenameCharacterPointsHandler.CanDeduct(true, 10, 200, 40, 50)
               && !CRenameCharacterPointsHandler.CanDeduct(true, 100, 20, 40, 50)
               && CRenameCharacterPointsHandler.CanDeduct(true, 100, 200, 40, 50),
            "X31: 0x0F/03 WCoinP 与 WCoinC 各自都要够 ⇒ 任一根不足就 status=3 且一条 SQL 不多发");

        // 改名 SP 返回码 → (状态, 是否扣币)：只有 ==1 不扣；返回 2 仍是「状态=2 且照扣」。
        //   「SP 失败/无行」是另一条路（状态 2 且**不扣**）⇒ 两支同码不同路，写反就少扣或多扣。
        Assert(CRenameCharacterPointsHandler.ResolveRenameOutcome(0) == (0, true)
               && CRenameCharacterPointsHandler.ResolveRenameOutcome(1) == (1, false)
               && CRenameCharacterPointsHandler.ResolveRenameOutcome(2) == (2, true),
            "X31: 0x0F/03 只有 SP 返回 1 不扣币；返回 0/2 都是「状态=该值且照扣」");
    }

    /// <summary>
    /// 0x0F/03 请求 64B：账号@12 · 旧名@32 · 新名@43 · 扣减额 i32@56/@60。
    /// [10..53] 先铺满互不相同的非零判别子，再写三段名字并在每段后落一根 NUL
    /// —— <c>ReadCString</c> 找不到 NUL 就会一路吞掉后面的判别子，判别子正是用来挡这件事的。
    /// </summary>
    private static byte[] RenamePointsRequest()
    {
        var req = new byte[64];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        for (int i = 10; i < 54; i++) req[i] = (byte)(0x40 + (i % 32));
        req[5] = 0xF9;
        req[6] = 0x03;
        req[8] = 0x0F;
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 12);
        req[16] = 0;
        System.Text.Encoding.ASCII.GetBytes("oldname").CopyTo(req, 32);
        req[39] = 0;
        System.Text.Encoding.ASCII.GetBytes("newname").CopyTo(req, 43);
        req[50] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(56, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(60, 4), 50);
        return req;
    }

    private static byte[] CashShop0FRequest(byte sub, int wantP)
    {
        var req = new byte[48];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9;
        req[6] = sub;
        req[8] = 0x0F;
        System.Text.Encoding.ASCII.GetBytes("acct").CopyTo(req, 12);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(44, 4), wantP);
        return req;
    }

    // ── X32：0xF8/FB 全标记查询失败仍回 12B count=0 ─────────────────────────
    private static void VerifyArcaAllMarkFailureFrame()
    {
        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        var db = new Gap26ScriptDb(_ => throw new InvalidOperationException("scripted ALLMARK failure"));
        new CArcaAllMarkCntHandler(log, db, GateOptions())
            .HandleAsync(new byte[12], peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        byte[] frame = peer.ReadAsync(12, CancellationToken.None).GetAwaiter().GetResult();
        Assert(frame[8] == 0xF8 && frame[6] == 0xFC
               && BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(10, 2)) == 0,
            "X32: 0xF8/FB 失败仍回 12B count=0（旧实现一帧不发，GS 等超时）");
    }

    // ── X33：GBK 定长名不得切出半个汉字 ─────────────────────────────────────
    private static void VerifyArcaGbkTruncation()
    {
        byte[] b = ArcaF8Util.NameBytes("测试", 3);
        Assert(b[0] == 0xB2 && b[1] == 0xE2 && b[2] == 0x00,
            "X33: \"测试\" 截 3B 只保留完整\"测\"，不落半个汉字");
    }

    // ── X34：脏列值按 atoi 容错，不丢整帧 ───────────────────────────────────
    private static void VerifyScalarTolerance()
    {
        Assert(CArtifactSystemHandler.ScalarToByte("abc") == 0,
            "X34: 神器列脏值按 atoi=0（旧实现 FormatException 丢整帧）");
        Assert(CArtifactSystemHandler.ScalarToByte(DBNull.Value) == 0,
            "X34: 神器列 NULL ⇒ 0（原版 atoi 空串）");
        Assert(CAnniversaryFamilyHandler.ScalarI32("abc") == 0,
            "X34: 周年 RewardState 脏值按 atoi=0");
        Assert(CAnniversaryFamilyHandler.ScalarI32(DBNull.Value) == -1,
            "X34: 周年 NULL 保持既有 -1 口径");
    }

    // ── X35：低危第二批 —— 状态截断 / GBK 名字 / 负长 / 取参异常仍回帧 ─────
    private static void VerifyLowBatch2()
    {
        Assert(CArcaBattleHandler.ToStatusByte("abc") == 0 && CArcaBattleHandler.ToStatusByte(300L) == 44
               && CArcaBattleHandler.ToStatusByte(DBNull.Value) == 0,
            "X35: 0xF8/3F 状态按 atoi + 8 位截断，脏值不丢帧");

        byte[] nameBuf = new byte[6];
        CDeathRecordsHandler.WriteName(nameBuf, 0, 6, "测");
        Assert(nameBuf[0] == 0xB2 && nameBuf[1] == 0xE2 && nameBuf[2] == 0,
            "X35: 死亡记录名按 GBK 字节写满并补 NUL（旧实现按字符数只写 1B）");

        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        int broadcasts = 0;
        var multicast = new CSiegeMulticastHandler(log, GateOptions(),
            (f, h, s, ct) => Task.FromResult(0),
            (f, h, s, g, ct) => { broadcasts++; return Task.FromResult(1); });
        byte[] neg = new byte[20];
        neg[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(neg.AsSpan(1, 4), neg.Length);
        neg[5] = 0xF9; neg[6] = 0x1C; neg[8] = 0x80;
        BinaryPrimitives.WriteInt32LittleEndian(neg.AsSpan(16, 4), -1);
        multicast.HandleAsync(neg, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(broadcasts == 0, "X35: 0x80/1C 负 argLen 按 u32 视为超长，不广播");

        var throwDb = new Gap26ScriptDb(_ => throw new InvalidOperationException("must not reach DB"));
        var badArgs = new ThrowingArgsHandler(log, throwDb, GateOptions());
        byte[] req = new byte[20];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[6] = 0x7F; req[8] = 0x80;
        badArgs.HandleAsync(req, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        byte[] frame = peer.ReadAsync(20, CancellationToken.None).GetAwaiter().GetResult();
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12, 4)) == 0,
            "X35: 0x80 写侧 BuildArguments 抛错仍回 result=0 帧");
    }

    // ── X36：二进制槽位的绑定型（byte[] 必须走 Binary，不是 VarChar）──────────
    //
    // 成因（2026-10-31，NativeAB 新增的 f2-02 零回帧对拍抓到）：`OdbcType.VarChar` 对应 SQL_C_CHAR，
    // 值只接受 string/char[]；交 byte[] 会在 ExecuteNonQuery 当场抛
    // `InvalidCastException: Unable to cast object of type 'System.Byte[]' to type 'System.Char[]'`。
    // 因为这类写腿外层是方法级 catch → WARN，真库上的表现是**整条支零写入**（不是存错值），
    // 而 D-2/D-3 把语句并入单事务后又把「部分落库」压成「全部不落」⇒ 只有真库对拍能看见。
    // 脚本库不做 ODBC 编组，所以必须在这里显式钉绑定型；本层原先连累到
    // `SqlTemplateHandler` 把命令强转 OdbcCommand ⇒ 自检完全进不去，缺陷因此存活。
    private static void VerifyBinarySlotBindingType()
    {
        byte[] probe = [0x41, 0x00, 0x42, 0x80, 0xFF, 0x27];

        OdbcParameter viaCodec = QueryManagerCodec.PBlob("@s", 6, probe);
        Assert(viaCodec.OdbcType == System.Data.Odbc.OdbcType.VarBinary
               && viaCodec.DbType == System.Data.DbType.Binary && viaCodec.Size == 6
               && ReferenceEquals(viaCodec.Value, probe),
            "X36: QueryManagerCodec.PBlob 必须按 Binary 绑（EnhanceSkillTree/MasterSkillTree 的槽位列都是 varbinary）");

        byte[] frame = new byte[90];
        for (int i = 0; i < frame.Length; i++) frame[i] = (byte)i;
        OdbcParameter? viaTemplate = SqlTemplateHandler.Parameter(
            new SqlTemplateHandler.TParam { Type = SqlTemplateHandler.PType.Blob, Off = 52, Len = 25 }, frame);
        Assert(viaTemplate is not null
               && viaTemplate.OdbcType == System.Data.Odbc.OdbcType.VarBinary
               && viaTemplate.DbType == System.Data.DbType.Binary && viaTemplate.Size == 25
               && viaTemplate.Value is byte[] slice && slice.Length == 25 && slice[0] == 52,
            "X36: SqlTemplateHandler 的 PType.Blob 必须按 Binary 绑（SNSData/HelperData/ArtifactSystem 三条活支）");

        // 帧尾不足时仍按声明长度补零，且补出来的仍是二进制参数（原版同样把整段定长发出去）。
        OdbcParameter? shortFrame = SqlTemplateHandler.Parameter(
            new SqlTemplateHandler.TParam { Type = SqlTemplateHandler.PType.Blob, Off = 84, Len = 25 }, frame);
        Assert(shortFrame is { Value: byte[] padded } && padded.Length == 25
               && padded[0] == 84 && padded[^1] == 0
               && shortFrame.OdbcType == System.Data.Odbc.OdbcType.VarBinary,
            "X36: 越界尾段补零后仍按 Binary 绑定（不得退成文本）");

        // 同型回归哨兵：字符串参数保持 VarChar，证明这条断言不是「把所有参数都改成 Binary」。
        OdbcParameter? textParam = SqlTemplateHandler.Parameter(
            new SqlTemplateHandler.TParam { Type = SqlTemplateHandler.PType.Str, Off = 10 }, frame);
        Assert(textParam is not null && textParam.OdbcType == System.Data.Odbc.OdbcType.VarChar,
            "X36: Str 参数保持 VarChar（Binary 只适用于二进制槽位）");
    }

    // ── X37：探针执行失败走无行分支 + 0xED 三参偏移 ───────────────────────────
    //
    // 一手锚点：_dispatcher_296e0.txt:5086-5115 —— 0xED sub!=2 直接 return；探针/写支读
    //   [10]=Account、[21]=Name、[32]=HardwareId。探针条件为
    //   `if (!sub_140061E40(probe) || SQLFetch==100) { INSERT } else { UPDATE }`：
    //   探针**执行失败**与无行走同一分支。旧实现把探针异常交给外层 catch ⇒ 整支放弃，
    //   INSERT 永不执行。本测试用脚本库让 reader 抛、nonquery 计数，钉住回落方向。
    //   （执行器是 vsprintf 拼串，0xED 的 `?` 不会被替换；该支的接受差异见 SqlTemplateHandler 类头。）
    private static void VerifySqlTemplateProbeFallbackAndBanMacBindings()
    {
        Assert(SqlTemplateRegistry.BanMacProbe.Params[0].Off == 32
               && SqlTemplateRegistry.BanMacNoRow.Params.Select(p => p.Off).SequenceEqual(new[] { 10, 21, 32 })
               && SqlTemplateRegistry.BanMacRow.Params.Select(p => p.Off).SequenceEqual(new[] { 10, 21, 32 }),
            "X37: 0xED 三参偏移按一手伪码钉死（Account@10/Name@21/HardwareId@32）");

        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        var db = new Gap26ScriptDb(c => c.Kind == "nonquery"
            ? 1
            : throw new InvalidOperationException("probe failure"));
        var probe = new SqlTemplateHandler.TStmt { Sql = "SELECT Name FROM RankingDuel WHERE Name=?" };
        var noRow = new SqlTemplateHandler.TStmt
        {
            Sql = "INSERT INTO RankingDuel (Name) VALUES (?)",
            Params = new[] { new SqlTemplateHandler.TParam { Type = SqlTemplateHandler.PType.Str, Off = 10 } },
        };
        var row = new SqlTemplateHandler.TStmt { Sql = "UPDATE RankingDuel SET Name=? WHERE Name=?" };
        var handler = new SqlTemplateHandler(0xED, (byte)2, "X37-probe", null, null,
            probe, noRow, row, log, db, GateOptions());

        byte[] req = new byte[64];
        req[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(1, 4), req.Length);
        req[5] = 0xF9; req[8] = 0xED;

        req[6] = 0x01;
        handler.HandleAsync(req, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        Assert(db.Calls.Count == 0, "X37: 0xED 仅 sub==2 受理，其余 sub 不碰 DB");

        req[6] = 0x02;
        handler.HandleAsync(req, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();
        // 脚本库在执行前就先记账：第 1 条是抛错的探针 reader，第 2 条必须是 no-row 的 nonquery。
        Assert(db.Calls.Count == 2
               && db.Calls[0].Kind == "reader"
               && db.Calls[1].Kind == "nonquery" && db.Calls[1].Sql == noRow.Sql,
            "X37: 探针执行失败必须走无行分支（原版 !DS_SQLExec(probe) → INSERT；旧实现整支放弃）");
    }

    // ── X38：旧季 C1 注册应答不再是「回显请求」 ───────────────────────────────
    //
    // 一手判据（旧季源码，2026-10-31 定案）：
    //   S12 `DataServer/DSprotocol.cpp:1347-1363`：`SDHP_RESULT pResult` 新帧，
    //       `PHeadSetB(...,0x00,sizeof(pResult)); pResult.Result=1; pResult.ItemCount=m_iItemCount;`
    //   S13 `DataServer/DataServerProtocol.cpp:785-810`：`SDHP_SERVER_INFO_SEND` 新帧，
    //       header.set(0x00,sizeof)；result=1；ItemCount 读 GameServerInfo(Number=0)。
    //   两季结构体同形：PBMSG_HEAD(C1 size head) 3B + result 1B + DWORD ItemCount = 8B。
    //   S12 prodef.h:252 注释里就是真实抓包 `c1 08 00 01 bb 0b 00 00`（ItemCount=3003）。
    // 旧实现把请求原包回显、还经 SendFrameAsDevsAsync 重写成 0x38 头 ⇒ 旧季 GS 必然解析失败。
    private static void VerifyLegacyC1RegistrationReply()
    {
        byte[] req = new byte[0x3D];
        req[0] = 0xC1; req[1] = 0x3D; req[2] = 0x00; req[3] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(4, 2), 55901);
        System.Text.Encoding.ASCII.GetBytes("LegacyGS").CopyTo(req, 6);
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(0x38, 2), 0x1234);

        var itemCount = new DataTable();
        itemCount.Columns.Add("ItemCount", typeof(int));
        itemCount.Rows.Add(3003);
        var db = new Gap26ScriptDb(c => c.Kind == "reader" ? itemCount : 1);

        using ServerLog log = NewGateLog();
        using CrossServerTestPeer peer = CrossServerTestPeer.OpenAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        var servers = new System.Collections.Concurrent.ConcurrentDictionary<int, GameServerEntry>();
        var handler = new RegistrationHandler(servers, new GameServerSlotTable(), log, db, GateOptions(),
            new BattlePassSchedule(Path.Combine(Path.GetTempPath(), "ds-x38-absent-battlepass.xml")));
        handler.HandleAsync(req, peer.Connection, CancellationToken.None).GetAwaiter().GetResult();

        byte[] ack = peer.ReadAsync(8, CancellationToken.None).GetAwaiter().GetResult();
        Assert(ack[0] == 0xC1 && ack[1] == 8 && ack[2] == 0x00 && ack[3] == 0x01
               && BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(4, 4)) == 3003,
            "X38: 旧季 C1 注册回 SDHP_RESULT 8B（C1 08 00 01 + ItemCount=3003），不是回显请求/DEVS 头");
        Assert(!peer.Client.GetStream().DataAvailable,
            "X38: C1 注册只回 8B ACK，不推 F2/F3/90");
        Assert(servers.Count == 1
               && servers.Values.First().Port == 55901
               && servers.Values.First().Name == "LegacyGS"
               && servers.Values.First().ServerCode == 0x1234,
            "X38: C1 注册仍正确入服务器表（Port/Name/ServerCode）");
    }

    // ── X39：HexDecodeColumn 对 byte[] 原样拷贝（真库 varbinary 读回）─────────
    //
    // 2026-10-31 真库实测（ODBC `{SQL Server}`）：EnhanceSkillTree.EnhanceSkill(480) /
    //   .EnhanceSkillPassive(160) / MasterSkillTree.MasterSkill(360) /
    //   MonsterSoulConverterItem.MonsterSoulMissionInfo(32) 的 GetValue() 全是 byte[]。
    // 旧实现只走 value.ToString() → "System.Byte[]" 被当 hex 解成 6 字节垃圾 ⇒ 读帧整段坏。
    // 原版净效果 = 原始字节（SQL_C_CHAR 得 hex 文本再 sub_1400621D0 解码）。
    private static void VerifyHexDecodeByteArray()
    {
        byte[] raw = [0x00, 0x80, 0xFF, 0x27];
        byte[] bin = new byte[6];
        Array.Fill(bin, (byte)0xAA);
        QueryManagerCodec.DecodeColumnValue(raw, bin);
        Assert(bin[0] == 0x00 && bin[1] == 0x80 && bin[2] == 0xFF && bin[3] == 0x27
               && bin[4] == 0xAA && bin[5] == 0xAA,
            "X39: byte[] 列原样拷贝（旧实现把 \"System.Byte[]\" 当 hex 解，真库读帧整段坏）");

        byte[] hex = new byte[6];
        Array.Fill(hex, (byte)0xAA);
        QueryManagerCodec.DecodeColumnValue("0080FF27", hex);
        Assert(hex[0] == 0x00 && hex[1] == 0x80 && hex[2] == 0xFF && hex[3] == 0x27 && hex[4] == 0xAA,
            "X39: string 列仍按 hex 解码（旧驱动/脚本夹具回退）");

        byte[] nul = new byte[4];
        Array.Fill(nul, (byte)0xAA);
        QueryManagerCodec.DecodeColumnValue(DBNull.Value, nul);
        QueryManagerCodec.DecodeColumnValue(null, nul);
        Assert(nul.All(b => b == 0xAA), "X39: NULL 不写输出（全 0 由调用方初始化）");

        byte[] shortOut = new byte[2];
        QueryManagerCodec.DecodeColumnValue(raw, shortOut);
        Assert(shortOut[0] == 0x00 && shortOut[1] == 0x80,
            "X39: 列长于输出时按输出长度截断（原版解码器写满即停）");
    }

    // ── X40：参数化写腿的统一绑定型（三处猜型点收成一处）───────────────────────
    //
    // 原先三处按 C# 运行型「猜」OdbcType：0xFD/08·09 写腿（`is int ? Int : VarChar`）、
    // 0x87 攻城写腿（`is string ? VarChar : is byte ? TinyInt : Int`）、
    // 0x80 攻城族 `CSiegeWriteHandlerBase.OdbcTypeOf`（`string/byte`，其余一律 Int）。
    // 三处的「其余」支都不认 byte[] ⇒ 正是 D-5 的形状：真库 ExecuteNonQuery 当场
    // InvalidCastException，被方法级 catch 收成 WARN ⇒ 整条写腿静默不执行。
    // 现收成 SqlBind.Parameter 一处，并把「没登记过的型」由静默降级改成当场抛。
    private static void VerifyUnifiedWriteLegBinding()
    {
        byte[] blob = [0x00, 0x80, 0xFF, 0x27];

        OdbcParameter bin = SqlBind.Parameter("@p0", blob);
        Assert(bin.OdbcType == OdbcType.VarBinary && bin.DbType == DbType.Binary
               && bin.Size == blob.Length && ReferenceEquals(bin.Value, blob),
            "X40: byte[] 必须按 Binary 绑（旧猜型点落 VarChar/Int ⇒ 真库整条写腿静默不执行）");

        Assert(SqlBind.Parameter("@p1", "Hero").OdbcType == OdbcType.VarChar, "X40: string 保持 VarChar");
        Assert(SqlBind.Parameter("@p2", 120).OdbcType == OdbcType.Int, "X40: int 保持 Int");
        Assert(SqlBind.Parameter("@p3", (ushort)0x1234).OdbcType == OdbcType.Int,
            "X40: ushort 仍按 Int 绑（0x87/0x80 族的 MapSvrGroup 现形状不得改判）");
        Assert(SqlBind.Parameter("@p4", (byte)3).OdbcType == OdbcType.TinyInt,
            "X40: byte 仍按 TinyInt 绑（0x80 族 req[0x28..0x2A] 三条实参走的就是这支）");

        OdbcParameter nul = SqlBind.Parameter("@p5", null);
        Assert(nul.OdbcType == OdbcType.VarChar && Equals(nul.Value, DBNull.Value),
            "X40: null ⇒ VarChar + DBNull（旧 0x80 猜型点把 null 当 Int 下发）");

        // 回归哨兵：未登记的型必须当场抛，不得退回「默认当 Int/文本」的静默形状。
        bool threw = false;
        try { SqlBind.Parameter("@p6", 1234567890123L); } catch (ArgumentException) { threw = true; }
        Assert(threw, "X40: 未登记型当场抛 ArgumentException（旧实现静默按 Int 绑 long ⇒ 截断或炸在 Execute）");

        // 生产助手本体：byte[] 经 SqlBind.ExecuteNonQueryAsync 真的以 Binary 抵达命令，CT 不混进参数。
        var db = new Gap26ScriptDb(c => (object?)1);
        using IDbConnection conn = db.Create();
        using var cts = new CancellationTokenSource();
        SqlBind.ExecuteNonQueryAsync(conn, cts.Token,
            "INSERT INTO T (Name, Slot) VALUES (?,?)", "Hero", blob).GetAwaiter().GetResult();
        Assert(db.Calls.Count == 1 && db.Calls[0].Values.Length == 2
               && db.NonQueryTokens.Count == 1 && db.NonQueryTokens[0] == cts.Token,
            $"X40: 生产助手只绑两参、CT 走 ExecuteNonQueryAsync 形参"
            + $"（实际 {db.Calls.Count} 次调用 / {(db.Calls.Count > 0 ? db.Calls[0].Values.Length : -1)} 参 / {db.NonQueryTokens.Count} 个 CT）");
        Assert(db.Calls[0].Types[0] == DbType.AnsiString && Equals(db.Calls[0].Values[0], "Hero"),
            $"X40: string 参数以 AnsiString（OdbcType.VarChar）型抵达命令（实际 {db.Calls[0].Types[0]} / {db.Calls[0].Values[0]}）");
        Assert(db.Calls[0].Types[1] == DbType.Binary
               && db.Calls[0].Values[1] is byte[] sent && sent.SequenceEqual(blob),
            $"X40: byte[] 以 Binary 型抵达命令（实际 DbType={db.Calls[0].Types[1]} 值型={db.Calls[0].Values[1]?.GetType().Name}）");

        // 同一条腿挡住不支持的型时不得先打到 SQL（bind 时就抛 ⇒ Calls 仍为空）。
        var guard = new Gap26ScriptDb(c => (object?)1);
        using IDbConnection guardConn = guard.Create();
        bool blocked = false;
        try
        {
            SqlBind.ExecuteNonQueryAsync(guardConn, CancellationToken.None,
                "UPDATE T SET V=?", 1234567890123L).GetAwaiter().GetResult();
        }
        catch (ArgumentException) { blocked = true; }
        Assert(blocked && guard.Calls.Count == 0,
            "X40: 未登记型在 bind 阶段就挡住 ⇒ 不会带着错型发出一条真语句");
    }

    private sealed class ThrowingArgsHandler : CSiegeWriteHandlerBase
    {
        public ThrowingArgsHandler(ServerLog log, IDbConnectionFactory db, DataServerOptions options)
            : base(log, db, options) { }
        protected override byte SubCode => 0x7F;
        protected override int FrameSize => 20;
        protected override string ProcName => "x";
        protected override object[] BuildArguments(byte[] req) =>
            throw new InvalidOperationException("bad args");
    }
}
