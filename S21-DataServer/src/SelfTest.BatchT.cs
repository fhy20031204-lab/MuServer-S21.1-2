using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// Batch T —— <b>P1-4：三季台账「有差·高」逐条修复</b>的纯函数台架（不连 DB、不连 socket）。
///
/// <para>覆盖工单 9 条中的 8 条可断言项（第 9 条 <c>CSiegeGuildSet</c> 经复核判定
/// 「文档该项已不成立」，详见 <c>CSiegeMiscHandlers.cs</c> 的 0x87 实现与
/// <c>pseudo_get.py --find "WZ_CS_GuildSet"</c> 的 0 命中，本批次不含其断言）。</para>
///
/// <para>每条都以「一手伪码锚点」定桩，改回旧实现必 RED：</para>
/// <list type="number">
/// <item>T1 <c>CCharacterSaveHandler.SqlRealFromInt</c> —— 整数→浮点数值转换，非 IEEE 位重解释。</item>
/// <item>T2 <c>CAccountLockoutHandler</c> —— 写支 AccountIndex@+128 / 读支@+32；28B 回帧的 [12..15]/[16]/[17..27]。</item>
/// <item>T3 <c>CCharacterListHandler.BuildListFrame</c> —— 记录 0 的 coreItemIndex@[140..141] 不得被硬写。</item>
/// <item>T4 <c>CGremoryCaseWriteHandler.ReadUseArgs/ReadDeleteArgs</c> —— 两 sub 第二参取不同偏移。</item>
/// <item>T5 <c>CFamily0FHandlers2.CanDeduct</c> —— 负扣减额拒绝（加固项）+ 余额判定。</item>
/// <item>T6 <c>CCashShop18Handler.WriteEcho85</c> —— <c>req[36]</c> 落 <b>[68]</b>，不是 [65]。</item>
/// <item>T7 <c>CCashShopPeriodicHandler.BuildFrame</c> —— 40+12n 定长，异常也回帧。</item>
/// <item>T8 <c>CCashShopInventoryHandler.BuildEcho</c> —— <c>[46] = req[42]</c>；长度门覆盖整段回显源。</item>
/// </list>
/// </summary>
internal static class SelfTestBatchT
{
    public static void Run()
    {
        VerifySqlRealIsNumericConversion();
        VerifyCharacterSaveLengthGate();
        VerifyAccountLockoutFrame();
        VerifyCharacterListCoreItemIndex();
        VerifyGremoryCaseBindings();
        VerifyCashShopDeductGuards();
        VerifyCashShop85EchoOffset();
        VerifyCashShopPeriodicFrame();
        VerifyCashShopInventoryEcho();
    }

    // ── T1b ───────────────────────────────────────────────────────────────────
    /// <summary>
    /// ★2026-10-25（P1-7）：0x30 存档的完整帧长度门。原版 <c>sub_1400239D0</c> 无长度门、
    /// 固定偏移裸读（最后读取点 <c>a1+9089</c> = GiantMountStatus）⇒ 消费下界 9090B。
    /// 2026-10-24 的「字段级零填充照常入库」会把 40..9088B 截断帧的 Inventory/MagicList/Life…
    /// 整行写空 ⇒ 本门拒收。改回无门/零填充必 RED。
    /// ★2026-10-30：原版**声明**帧长取证为 9092（GS <c>sub_14034D990</c> 0x14034daa0
    /// <c>Size = 9092</c> → <c>sub_1404CA2E0(…, &amp;n56, Size)</c>），与消费下界是两个数，
    /// 门按消费下界判 ⇒ 9090 与 9092 都放行。
    /// </summary>
    private static void VerifyCharacterSaveLengthGate()
    {
        Assert(CharacterSaveLayout.SaveRequestLength == 9092,
            "T1b: 原版声明帧长 = 9092B（GS sub_14034D990 Size=9092 直接作发送长度）");
        Assert(CharacterSaveLayout.SaveConsumeLowerBound == 9090
               && CharacterSaveLayout.SaveConsumeLowerBound == CharacterSaveLayout.GiantMountStatusRequestOffset + 1,
            "T1b: 消费下界 = 9090 且与尾段读取点自洽（GiantMountStatus@9089 + 1）");
        Assert(CharacterSaveLayout.SaveRequestLength == CharacterSaveLayout.SaveConsumeLowerBound + 2,
            "T1b: 原版比消费下界多带 [9090..9091] 两字节 —— DS 侧无读取点（全 DS 9000..9400 只有 9152 一个立即数）");

        Assert(CCharacterSaveHandler.IsCompleteSaveFrame(9090),
            "T1b: 恰 9090B ⇒ 放行（本实现发射的等价帧）");
        Assert(CCharacterSaveHandler.IsCompleteSaveFrame(9092),
            "T1b: 原版 9092B ⇒ 放行（声明帧长 = GS 字面量）");
        Assert(CCharacterSaveHandler.IsCompleteSaveFrame(9152),
            "T1b: 长于下界 ⇒ 放行（原版绑定固定偏移，多余字节不读）");
        Assert(!CCharacterSaveHandler.IsCompleteSaveFrame(9089),
            "T1b: 9089B（差 1B）⇒ 拒收 —— GiantMountStatus 读不到");
        Assert(!CCharacterSaveHandler.IsCompleteSaveFrame(40),
            "T1b: 40B 短帧 ⇒ 拒收（旧实现零填充照常入库 ⇒ Inventory/MagicList 整行写空）");
        Assert(!CCharacterSaveHandler.IsCompleteSaveFrame(0),
            "T1b: 空帧 ⇒ 拒收");

        // 尾段读取在完整帧上必须取到真值（门 + 读两点都钉）。
        var full = new byte[9092];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(full.AsSpan(9084, 4), 0x1234);
        full[9088] = 0x56; full[9089] = 0x78;
        CharacterSaveLayout.TryReadSaveTail(full, out var tail);
        Assert(tail.LastGateIndex == 0x1234 && tail.GiantMountType == 0x56 && tail.GiantMountStatus == 0x78,
            "T1b: 完整帧的尾段三字段按偏移读出（LastGate@9084 / Type@9088 / Status@9089）");
    }

    // ── T1 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// Life/Mana/BP/Shield 八字段（偏移 72/76/80/84/88/92/96/100）的落库值语义。
    /// 锚：S12 <c>GJSetCharacterInfo@1950</c> / S13 <c>GDCharacterInfoSaveRecv@1691</c> 的 SQL 是
    /// <c>(float)Life</c> 强转，GS 侧已是 <c>(DWORD)lpObj-&gt;Life</c> 截断值。
    /// </summary>
    private static void VerifySqlRealIsNumericConversion()
    {
        Assert(CCharacterSaveHandler.SqlRealFromInt(300) == 300f,
            "T1: 整数 300 落库 = 300.0f（数值转换）");
        Assert(CCharacterSaveHandler.SqlRealFromInt(0) == 0f
               && CCharacterSaveHandler.SqlRealFromInt(-7) == -7f,
            "T1: 0 与负值同样是数值转换（-7 ⇒ -7.0f）");

        // 关键判别点：位模式重解释会把 0x3F800000 读成 1.0f，数值转换读成 1065353216.0f。
        const int bits = 0x3F800000;
        Assert(BitConverter.Int32BitsToSingle(bits) == 1f,
            "T1: 旧实现的 BitConverter.Int32BitsToSingle(0x3F800000) = 1.0f（对照桩）");
        Assert(CCharacterSaveHandler.SqlRealFromInt(bits) == 1065353216f
               && CCharacterSaveHandler.SqlRealFromInt(bits) != BitConverter.Int32BitsToSingle(bits),
            "T1: 新实现 SqlRealFromInt(0x3F800000) = 1065353216.0f ≠ 1.0f ⇒ 与旧实现可区分");

        // 八字段共用的局部函数必须真的走这条纯函数（防止有人把 F32 改回位重解释）。
        Assert(CCharacterSaveHandler.SqlRealFromInt(0x0000012C) == 300f,
            "T1: 0x0000012C(300) 落库 300.0f —— 旧实现给的是 4.2E-43 这类次正规数");
    }

    // ── T2 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// 0xFD/0x10（读）与 0xFD/0x11（写）的 AccountIndex 偏移 + 读回帧 28B 逐字节。
    /// 锚：<c>sub_140008130</c>:59 <c>v6 = *(_QWORD *)(a2 + 32)</c>；
    /// <c>sub_140008870</c>:13 <c>*(_QWORD *)(a2 + 128)</c>（:47 用于 INSERT）。
    /// </summary>
    private static void VerifyAccountLockoutFrame()
    {
        // ① AccountIndex 偏移：写支 +128，读支 +32。旧实现两条都按 +32。
        Assert(CAccountLockoutHandler.AccountIndexOffset(0x11) == 128,
            "T2: 写支(0x11) AccountIndex 取 req+128");
        Assert(CAccountLockoutHandler.AccountIndexOffset(0x10) == 32,
            "T2: 读支(0x10) AccountIndex 仍取 req+32（不被写支修正带偏）");
        Assert(CAccountLockoutHandler.ReadRequestMinLength == 40
               && CAccountLockoutHandler.WriteRequestMinLength == 136,
            "T2: 长度门 读支 >=40 / 写支 >=136（各覆盖自己的 i64 读取点）");

        // ② 回帧骨架：28B、[6]=0x10 sub、[8]=0xFD head。
        var req = new byte[40];
        req[12] = 0xDE; req[13] = 0xAD; req[14] = 0xBE; req[15] = 0xEF;
        var on = new long[] { 1, 0, 1, 0, 0, 1, 1, 0, 1, 0, -1 };
        byte[] hasRow = CAccountLockoutHandler.BuildReadFrame(req, true, on);
        Assert(hasRow.Length == 28 && hasRow[0] == 0x38 && hasRow[5] == 0xF9
               && hasRow[6] == 0x10 && hasRow[8] == 0xFD,
            "T2: 回帧定长 28B / 38 F9 / sub 0x10 / head 0xFD");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(hasRow.AsSpan(1, 4)) == 28,
            "T2: [1..4] = 28");

        // ③ [12..15] = req[12..15] 回显（原版 :66 v45 = *(_DWORD*)(a2+12)）。
        //    旧实现写的是 account 十六进制前 2B，且读支 account 恒为空串 ⇒ 4 字节恒 0。
        Assert(hasRow.AsSpan(12, 4).SequenceEqual(req.AsSpan(12, 4)),
            "T2: [12..15] = 请求 [12..15] 回显（不是 account hex 前 2B）");

        // ④ [16] 行标志 + [17..27] 十一开关，顺序 = State..Post。
        Assert(hasRow[16] == 0, "T2: [16] 有行 ⇒ 0");
        Assert(hasRow[17] == 1 && hasRow[18] == 0 && hasRow[19] == 1 && hasRow[20] == 0
               && hasRow[21] == 0 && hasRow[22] == 1 && hasRow[23] == 1 && hasRow[24] == 0
               && hasRow[25] == 1 && hasRow[26] == 0 && hasRow[27] == 0xFF,
            "T2: [17..27] = State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post（缺列 -1 ⇒ 0xFF）");

        // ⑤ 无行：标志翻 1，且 [17..27] 保持 0（原版此处 v47..v57 未赋值 ⇒ 项目约定掩码 0）。
        byte[] noRow = CAccountLockoutHandler.BuildReadFrame(req, false, on);
        Assert(noRow[16] == 1, "T2: [16] 无行 ⇒ 1（旧实现恒 0，GS 永远以为有行）");
        Assert(noRow.AsSpan(17, 11).IndexOfAnyExcept((byte)0) < 0,
            "T2: 无行时 [17..27] 恒 0（原版未初始化栈 ⇒ 掩码）");

        // ⑥ 开关列名顺序与常量一致（列名表被改乱则上面第 ④ 条会静默通过，故单独钉住）。
        Assert(CAccountLockoutHandler.LockoutSwitchColumns.Length == CAccountLockoutHandler.LockoutSwitchCount
               && CAccountLockoutHandler.LockoutSwitchColumns[0] == "State"
               && CAccountLockoutHandler.LockoutSwitchColumns[10] == "Post",
            "T2: 开关列名表 11 项且首尾 = State / Post");

        // ⑦ ★2026-10-25（P1-2）：读支无行建行 + DB 异常也回帧。
        //    原版 :68-95：SELECT 失败或无行 ⇒ INSERT 新鲜行（Account=a2+16、LastAddress=NULL、
        //    HWID='None'、十一开关 0）；:286 无条件 send 28B。旧实现 catch 只 WARN 不回帧、无行不建行。
        Assert(CAccountLockoutHandler.FreshInsertSql.Contains(
                   "INSERT INTO AccountLockout (Account,LastAddress,HWID,State,Trade,Inventory,Warehouse,PersonalShop,Buy,Sell,ChaosMix,CashShop,Chat,Post,AccountIndex)")
               && CAccountLockoutHandler.FreshInsertSql.Contains("VALUES (?,NULL,'None',0,0,0,0,0,0,0,0,0,0,0,?)"),
            "T2: 无行建行 SQL = 原版 :73-91（Account,LastAddress=NULL,HWID='None',11×0,AccountIndex）");
        Assert(CAccountLockoutHandler.FreshInsertAccountOffset == 16
               && CAccountLockoutHandler.FreshInsertAccountLength == 11,
            "T2: 无行建行的 Account 取 req[16..26]（a2+16）—— 与写支 a2+10 不同槽（伪码 :77 vs sub_140008870:13）");

        // DB 异常/无行 fallback 帧（原版 :286 无条件发送的同款）：28B、[16]=1、[17..27] 全 0。
        byte[] fallback = CAccountLockoutHandler.BuildReadFrame(req, false, null);
        Assert(fallback.Length == 28 && fallback[0] == 0x38 && fallback[6] == 0x10 && fallback[8] == 0xFD
               && fallback[16] == 1 && fallback.AsSpan(17, 11).IndexOfAnyExcept((byte)0) < 0,
            "T2: DB 异常 fallback 帧 28B、[16]=1、开关全 0（旧实现 catch 后一帧不发 ⇒ GS 等锁表状态超时）");
    }

    // ── T3 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// 0x01 列表回帧：记录 0 的 coreItemIndex 在 [140..141]，不得被硬写。
    /// 锚：<c>sub_14001F380</c> 头部写序止于 :597 <c>v57[47] = v82</c>；记录 0 自 :563
    /// <c>*(_OWORD *)((char *)Block + n48)</c>（n48=48）起铺 96B，其 [+92..93] = <c>WORD6(v74)</c>
    /// 即 coreItemIndex（对照 :472 / :567）。
    /// </summary>
    private static void VerifyCharacterListCoreItemIndex()
    {
        var req = new byte[40];
        req[10] = 0x11; req[12] = 0x22; req[19] = 0x33;
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(24, 8), 0x1122334455667788L);

        var rec = new byte[96];
        rec[0] = 0;                                   // 槽位
        rec[14] = 0x20;                               // Class
        BinaryPrimitives.WriteInt16LittleEndian(rec.AsSpan(92, 2), 0x1234);   // coreItemIndex
        rec[94] = 7;                                  // coreItemLevel
        rec[90] = 3;                                  // PkLevel

        byte[] f = CCharacterListHandler.BuildListFrame(req, 5, 2, 1, 9, new[] { rec });

        // ① 核心物品下标必须活着穿过帧装配（旧实现的 resp[140]=0/[141]=0 会把它抹成 0）。
        Assert(f[140] == 0x34 && f[141] == 0x12,
            "T3: 记录 0 的 coreItemIndex i16 落在 [140..141] 且保留原值（旧实现硬写 0/0）");
        Assert(f[94 + 48] == 7 && f[90 + 48] == 3,
            "T3: 记录 0 的 coreItemLevel@[142] / PkLevel@[138] 与 coreItemIndex 不互相覆盖");

        // ② 头部字段：48B 头 + N×96B，ExtClass/ExtWarehouse/CreateCount/记录数 各就各位。
        Assert(f.Length == 48 + 96 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 144,
            "T3: 帧长 = 48 + 96n，[1..4] 同值");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[8] == 0x01,
            "T3: 头 38 / F9 / sub 00 / head 01");
        Assert(f[32] == 5 && BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(34, 2)) == 2
               && f[36] == 1 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(40, 4)) == 9 && f[44] == 1,
            "T3: [32]=MoveCnt / [34..35]=ExtClass / [36]=ExtWarehouse / [40..43]=CreateCount / [44]=记录数");

        // ③ 回显与「原版未初始化」区。
        Assert(f[10] == 0x11 && f[12] == 0x22 && f[19] == 0x33
               && BinaryPrimitives.ReadInt64LittleEndian(f.AsSpan(24, 8)) == 0x1122334455667788L,
            "T3: 回显 [10..11] / [12..19] / [19..23] / [24..31]");
        Assert(f[45] == 0 && f[46] == 0 && f[47] == 0,
            "T3: [45..47] 原版 v81/v82 未初始化 ⇒ 0");
    }

    // ── T4 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// 0xE5 两 sub 的 SP 实参取自不同偏移（原版行为，非错位）。
    /// 锚：<c>sub_1400296E0</c>:4742（use）与 :4769-4773（delete）。
    /// </summary>
    private static void VerifyGremoryCaseBindings()
    {
        var use = new byte[64];
        BinaryPrimitives.WriteInt64LittleEndian(use.AsSpan(48, 8), 0x0102030405060708L);
        BinaryPrimitives.WriteInt32LittleEndian(use.AsSpan(44, 4), 0x0A0B0C0D);
        BinaryPrimitives.WriteInt32LittleEndian(use.AsSpan(16, 4), unchecked((int)0xDEADBEEF));

        (long useIdx, int usePayload) = CGremoryCaseWriteHandler.ReadUseArgs(use);
        Assert(useIdx == 0x0102030405060708L, "T4: 0xE5/00 第 1 参 = req[48..55] i64");
        Assert(usePayload == 0x0A0B0C0D,
            "T4: 0xE5/00 第 2 参 = req[44..47]（不是 req[16..19]）");

        var del = new byte[64];
        BinaryPrimitives.WriteInt64LittleEndian(del.AsSpan(24, 8), 0x1122334455667788L);
        BinaryPrimitives.WriteInt32LittleEndian(del.AsSpan(16, 4), 0x0F1E2D3C);
        BinaryPrimitives.WriteInt32LittleEndian(del.AsSpan(44, 4), unchecked((int)0xCAFEBABE));

        (long delIdx, int delPayload) = CGremoryCaseWriteHandler.ReadDeleteArgs(del);
        Assert(delIdx == 0x1122334455667788L, "T4: 0xE5/01 第 1 参 = req[24..31] i64");
        Assert(delPayload == 0x0F1E2D3C,
            "T4: 0xE5/01 第 2 参 = req[16..19]（不是 req[44..47]）");

        // 长度门各覆盖自己的最后读取点。
        Assert(CGremoryCaseWriteHandler.UseRequestMinLength == 56
               && CGremoryCaseWriteHandler.DeleteRequestMinLength == 32,
            "T4: 长度门 use>=56（覆盖 req[48..55]）/ delete>=32（覆盖 req[24..31]）");
    }

    // ── T5 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// 0x0F/03（改名扣币）与 0x0F/13（三币扣款）的前置判定。
    /// 原版比较式：<c>sub_14001CA50</c>:95 与 <c>sub_14001C720</c>:110-118；
    /// 负扣减额的拒绝是<b>加固项</b>（原版无此校验），已在 <c>CanDeduct</c> 注释登记。
    /// </summary>
    private static void VerifyCashShopDeductGuards()
    {
        // ① 0x0F/03
        Assert(CRenameCharacterPointsHandler.CanDeduct(true, 100, 200, 100, 200),
            "T5: 0x0F/03 余额恰好够 ⇒ 允许扣（原版 `<` 语义，等值放行）");
        Assert(!CRenameCharacterPointsHandler.CanDeduct(true, 99, 200, 100, 200),
            "T5: 0x0F/03 WCoinP 差 1 ⇒ 拒（status=3，不扣币）");
        Assert(!CRenameCharacterPointsHandler.CanDeduct(false, 0, 0, 0, 0),
            "T5: 0x0F/03 无行 ⇒ 拒（即使请求扣 0）");
        Assert(!CRenameCharacterPointsHandler.CanDeduct(true, 100, 200, -1, 0)
               && !CRenameCharacterPointsHandler.CanDeduct(true, 100, 200, 0, -1),
            "T5: 0x0F/03 负扣减额 ⇒ 拒（⚠ 加固：原版会反向加币）");

        // ② 0x0F/13
        Assert(CCashShopMultiPointHandler.CanDeduct(true, 10, 20, 30, 10, 20, 30),
            "T5: 0x0F/13 三币恰好够 ⇒ 允许扣");
        Assert(!CCashShopMultiPointHandler.CanDeduct(true, 9, 20, 30, 10, 20, 30)
               && !CCashShopMultiPointHandler.CanDeduct(true, 10, 19, 30, 10, 20, 30)
               && !CCashShopMultiPointHandler.CanDeduct(true, 10, 20, 29, 10, 20, 30),
            "T5: 0x0F/13 任一币种差 1 ⇒ 拒（status=3，一个 UPDATE 都不发）");
        Assert(!CCashShopMultiPointHandler.CanDeduct(false, 0, 0, 0, 0, 0, 0),
            "T5: 0x0F/13 无行 ⇒ 拒");
        Assert(!CCashShopMultiPointHandler.CanDeduct(true, 10, 20, 30, -5, 0, 0)
               && !CCashShopMultiPointHandler.CanDeduct(true, 10, 20, 30, 0, -5, 0)
               && !CCashShopMultiPointHandler.CanDeduct(true, 10, 20, 30, 0, 0, -5),
            "T5: 0x0F/13 三个扣减额任一为负 ⇒ 拒（⚠ 加固：原版会反向加币）");
    }

    // ── T6 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// 0x18/0x85 的请求回显：<c>req[36]</c> 落 <b>[68]</b>。
    /// 锚：<c>sub_140016EC0</c> 栈帧 <c>_BYTE _8_[40]</c> @[rsp+20h] ——
    /// <c>v30</c>(int)@[rsp+60h] ⇒ 帧 [64..67] = req[32..35]；
    /// <c>v31</c>(char)@[rsp+64h] ⇒ 帧 <b>[68]</b> = req[36]。
    /// [65] 落在 [64..67] 中间，写进去会把 req[33] 覆盖掉。
    /// </summary>
    private static void VerifyCashShop85EchoOffset()
    {
        var req = new byte[120];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x40 + i);
        req[36] = 0x99;                       // 与相邻回显字节刻意不同，便于判别
        var resp = new byte[120];

        CCashShop18Handler.WriteEcho85(req, resp);

        Assert(resp[68] == 0x99, "T6: 0x18/85 req[36] 落 [68]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(resp.AsSpan(64, 4))
               == BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(32, 4)),
            "T6: [64..67] 完整保留 req[32..35] 四字节回显");
        Assert(resp[64] == req[32] && resp[65] == req[33] && resp[66] == req[34] && resp[67] == req[35],
            "T6: [64]/[65]/[66]/[67] 逐字节 = req[32]/[33]/[34]/[35]（旧实现把 [65] 改成 req[36]，req[33] 被吞）");
        Assert(resp[65] != 0x99, "T6: [65] 不是 req[36] 的落点");

        // 其余回显段不受影响。
        Assert(resp.AsSpan(10, 13).SequenceEqual(req.AsSpan(10, 13))
               && resp.AsSpan(24, 8).SequenceEqual(req.AsSpan(24, 8)),
            "T6: [10..22] / [24..31] 回显不变");
        Assert(resp.AsSpan(72, 16).SequenceEqual(req.AsSpan(40, 16)),
            "T6: [72..87] = req[40..55]");
        Assert(resp.AsSpan(88, 4).SequenceEqual(req.AsSpan(56, 4))
               && resp.AsSpan(92, 9).SequenceEqual(req.AsSpan(60, 9)),
            "T6: [88..91] = req[56..59]；[92..100] = req[60..68]（9B，余下由 [101..] 覆盖）");
        Assert(resp.AsSpan(101, 16).SequenceEqual(req.AsSpan(69, 16)),
            "T6: [101..116] = req[69..84]（原版 :59 的 *(v34+9) 覆盖段）");

        // 短帧安全：req 只到 [36] 时 [68] 仍写，但 [72..] 不动。
        var shortReq = new byte[37];
        shortReq[32] = 0xA1; shortReq[33] = 0xA2; shortReq[34] = 0xA3; shortReq[35] = 0xA4; shortReq[36] = 0xA5;
        var shortResp = new byte[120];
        CCashShop18Handler.WriteEcho85(shortReq, shortResp);
        Assert(shortResp[65] == 0xA2 && shortResp[68] == 0xA5,
            "T6: 37B 短帧下 [65] 仍是 req[33]、[68] = req[36]");
        Assert(shortResp.AsSpan(72, 48).IndexOfAnyExcept((byte)0) < 0,
            "T6: 37B 短帧下 [72..119] 不被越界写入");
    }

    // ── T7 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// 0x18/0x05 回帧：<c>40 + 12n</c>，异常支也必须发出（原版 <c>sub_140015680</c> 恒回）。
    /// </summary>
    private static void VerifyCashShopPeriodicFrame()
    {
        var req = new byte[56];
        req[32] = 2;
        for (int i = 10; i < 40; i++) req[i] = (byte)(0x70 + i);
        req[40] = 0x11; req[44] = 0x22; req[48] = 0x33; req[52] = 0x44;

        // ① 零行（SQL 失败/无条目时走的分支）：仍是 40B，不是 10B 空帧。
        byte[] empty = CCashShopPeriodicHandler.BuildFrame(req, Array.Empty<(int, int, int)>());
        Assert(empty.Length == 40, "T7: 0 行 ⇒ 40B（旧实现异常时发 10B 空帧，GS 按 40B 解析即越界）");
        Assert(empty[0] == 0x38 && empty[5] == 0xF9 && empty[6] == 0x05 && empty[8] == 0x18,
            "T7: 头 38 / F9 / sub 05 / head 18");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(empty.AsSpan(1, 4)) == 40 && empty[32] == 0,
            "T7: [1..4]=40 / [32]=行数 0");
        Assert(empty.AsSpan(10, 22).SequenceEqual(req.AsSpan(10, 22))
               && empty.AsSpan(33, 7).SequenceEqual(req.AsSpan(33, 7)),
            "T7: 空表帧仍回显 req[10..31] 与 req[33..39]（[32] 被行数覆盖）");

        // ② 两行：行基址 40、步长 12。
        var rows = new[] { (Echo: 0x0A0B0C0D, Serial: 1234, Time: 99), (Echo: 0x01020304, Serial: 5678, Time: 0) };
        byte[] f = CCashShopPeriodicHandler.BuildFrame(req, rows);
        Assert(f.Length == 40 + 24 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 64,
            "T7: 2 行 ⇒ 40 + 12×2 = 64B，[1..4] 同值");
        Assert(f[32] == 2, "T7: [32] = 实际行数（覆盖回显同名字节）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(40, 4)) == 0x0A0B0C0D
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44, 4)) == 1234
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48, 4)) == 99,
            "T7: 行 0 @[40] = echo@+0 / serial@+4 / time@+8");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(52, 4)) == 0x01020304
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(56, 4)) == 5678
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(60, 4)) == 0,
            "T7: 行 1 @[52]（步长 12）");
    }

    // ── T8 ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// 0x18/0x04 回显区 + 长度门。
    /// 锚：<c>sub_1400150A0</c> :58/:59/:60/:62/:65-67/:68/:70/:71/:76/:78。
    /// </summary>
    private static void VerifyCashShopInventoryEcho()
    {
        var req = new byte[52];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x30 + i);
        req[42] = 0xC7;                        // 只被 [46] 引用

        byte[] f = CCashShopInventoryHandler.BuildEcho(req, 0x0A0B0C0D);
        Assert(f.Length == 136, "T8: 定长 136B");
        Assert(f[0] == 0 && f[5] == 0 && f[8] == 0,
            "T8: BuildEcho 不写帧头（[0]/[5]/[6..9] 由 SendFrameAsDevsAsync 重写）");

        // ① 长度门覆盖 [32..42]：读点最深到 req[42]，48 ≥ 43。
        Assert(CCashShopInventoryHandler.RequestMinLength >= 43,
            "T8: 长度门 ≥ 43 ⇒ req[36..39]/req[40..41]/req[42] 全部在界内（文档「req[36] 越界」不成立）");
        Assert(CCashShopInventoryHandler.RequestMinLength == 48,
            "T8: 现行长度门 = 48");

        // ② [46] = req[42]（2026-10-25 修掉的差异；旧注释按「恒 0」不写）。
        Assert(f[46] == 0xC7, "T8: [46] = req[42]（旧实现留 0）");
        Assert(f[46] != req[19], "T8: [46] 不是 req[19]（旧注释里那次试验用错了源字节）");

        // ③ 其余回显段。
        Assert(f.AsSpan(10, 13).SequenceEqual(req.AsSpan(10, 13)) && f[23] == 0,
            "T8: [10..22] = req[10..22]，[23] 原版不写 ⇒ 0");
        Assert(f.AsSpan(24, 8).SequenceEqual(req.AsSpan(24, 8)), "T8: [24..31] = req[24..31]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(36, 4)) == 0x0A0B0C0D,
            "T8: [36..39] = 本次查询的 BaseItemCode");
        Assert(f.AsSpan(40, 4).SequenceEqual(req.AsSpan(36, 4)),
            "T8: [40..43] = req[36..39] u32");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(44, 2))
               == BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(40, 2)),
            "T8: [44..45] = req[40..41] u16");
        Assert(f[32] == 1, "T8: [32] 默认「无行」= 1（取到行再改 0）");
        Assert(f.AsSpan(48, 4).IndexOfAnyExcept((byte)0) < 0 && f[68] == 0 && f[91] == 0,
            "T8: 数据区 [48..] 与未写区 [68..71]/[91] 在装配阶段保持 0");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
