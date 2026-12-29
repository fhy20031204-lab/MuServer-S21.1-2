using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批F 台架：0x90 四支拆键（战令读写 + 翅膀兑换读写）。
/// 钉住 <see cref="CBattlePassHandler"/> / <see cref="CWingExchangeHandler"/> 的精确 SubHead、
/// 0x90/00 回帧（<b>72B 头 + 20B×n、[6]=0x00</b>）、0x90/20 回帧（<b>56B、[6]=0x20</b>、五字段 [36..55]）、
/// 以及两条写请求的纯解析偏移（0x90/01 与 0x90/21 的 CharacterIndex 分别在 72 / 56）。
/// </summary>
internal static class SelfTestBatchF
{
    public static void Run()
    {
        VerifyExactSubHeads();
        VerifyBattlePassReadFrame();
        VerifyWingExchangeReadFrame();
        VerifyWriteParsers();
    }

    /// <summary>四把精确键：0x90/00 · 0x90/01 · 0x90/20 · 0x90/21（head 级通配已撤）。</summary>
    private static void VerifyExactSubHeads()
    {
        IDataHandler bpRead = new CBattlePassHandler(0x00, null!, null!, null!);
        IDataHandler bpWrite = new CBattlePassHandler(0x01, null!, null!, null!);
        IDataHandler wingRead = new CWingExchangeHandler(0x20, null!, null!, null!);
        IDataHandler wingWrite = new CWingExchangeHandler(0x21, null!, null!, null!);

        Assert(bpRead.Head == 0x90, "0x90/00: Head = 0x90");
        Assert(bpRead.SubHead is 0x00, "0x90/00: SubHead = 0x00（精确键，不再是 head 级通配）");
        Assert(bpWrite.Head == 0x90 && bpWrite.SubHead is 0x01, "0x90/01: 写支精确键在位");
        Assert(wingRead.Head == 0x90 && wingRead.SubHead is 0x20, "0x90/20: 翅膀兑换读精确键在位");
        Assert(wingWrite.Head == 0x90 && wingWrite.SubHead is 0x21, "0x90/21: 翅膀兑换写精确键在位");
        Assert(bpRead.Name.Contains("0x90/00", StringComparison.Ordinal), "0x90/00: 日志名带精确键");
        Assert(wingWrite.Name.Contains("0x90/21", StringComparison.Ordinal), "0x90/21: 日志名带精确键");
    }

    /// <summary>
    /// 0x90/00 回帧 —— 原版 <c>FUN_140011A40</c>。
    /// 锚：<c>iStack_87=0x48</c>（72B 头，不是旧实现的 56B）、<c>uStack_82=0</c>（[6]=0，不是 0x20）、
    /// <c>uStack_64=ID@36</c>、八字段 [36..67]、行数 [68]、任务行自 [72] 起。
    /// </summary>
    private static void VerifyBattlePassReadFrame()
    {
        var req = new byte[56];
        req[10] = 0xA1; req[11] = 0xA2;
        for (int i = 0; i < 11; i++) req[12 + i] = (byte)(0x40 + i);   // [12..22]
        req[23] = 0x5F;                                                // 原版不拷贝 ⇒ 回帧应为 0
        for (int i = 0; i < 8; i++) req[24 + i] = (byte)(0x60 + i);    // [24..31]
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(44, 4), 7); // ID
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(48, 8), 0x1122334455667788L);

        var row = new CBattlePassHandler.BattlePassRow(
            CLevel: 10, Experience: 20, PassTicketCount: 3,
            GoldPassUse: true, PremiumPassUse: false,
            NormalPassRewardReclame: 1, GoldPassRewardReclame: 2, PremiumPassRewardReclame: 3);
        var missions = new List<CBattlePassHandler.DailyMissionRow>
        {
            new(21, 22, 23, 24),
            new(31, -1, 33, 34),
        };

        byte[] f = CBattlePassHandler.BuildReadFrame(req, found: true, id: 7, row, missions);

        Assert(f.Length == 72 + 2 * 20, "0x90/00: 帧长 = 72 + 20n（旧实现 56 头 + 20n）");
        Assert(f[0] == 0x38 && f[5] == 0xF9, "0x90/00: [0]=38 / [5]=F9");
        Assert(f[6] == 0x00 && f[8] == 0x90, "0x90/00: [6]=0x00（旧实现写死 0x20）/ [8]=0x90");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == f.Length, "0x90/00: [1..4] = u32 帧长");

        Assert(f[10] == 0xA1 && f[11] == 0xA2, "0x90/00: [10..11] = 请求回显");
        Assert(f.AsSpan(12, 11).SequenceEqual(req.AsSpan(12, 11)), "0x90/00: [12..22] = 请求回显");
        Assert(f[23] == 0, "0x90/00: [23] 原版未写 ⇒ 0");
        Assert(f.AsSpan(24, 8).SequenceEqual(req.AsSpan(24, 8)), "0x90/00: [24..31] = 请求回显");

        Assert(f[32] == 0, "0x90/00: [32]=0（有行）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(36, 4)) == 7, "0x90/00: [36..39] = ID（旧实现把 ID 写在 [32]）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(40, 4)) == 10, "0x90/00: [40..43] = cLevel");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44, 4)) == 20, "0x90/00: [44..47] = Experience");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48, 4)) == 3, "0x90/00: [48..51] = PassTicketCount");
        Assert(f[52] == 1 && f[53] == 0, "0x90/00: [52]=GoldPassUse!=0 / [53]=PremiumPassUse!=0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(56, 4)) == 1, "0x90/00: [56..59] = NormalPassRewardReclame");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(60, 4)) == 2, "0x90/00: [60..63] = GoldPassRewardReclame");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(64, 4)) == 3, "0x90/00: [64..67] = PremiumPassRewardReclame");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(68, 4)) == 2, "0x90/00: [68..71] = 任务行数");

        int o = 72;
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(o, 4)) == 21
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(o + 4, 4)) == 22
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(o + 8, 4)) == 23
               && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(o + 12, 4)) == 24,
            "0x90/00: 任务行自 [72] 起 4×i32");
        Assert(f.AsSpan(o + 16, 4).IndexOfAnyExcept((byte)0) < 0, "0x90/00: 行尾 4B 恒 0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(o + 20, 4)) == 31, "0x90/00: 第二行步长 20");

        // 无行：仍回 72B，[32]=1，字段区原版不赋值 ⇒ 0
        byte[] nf = CBattlePassHandler.BuildReadFrame(req, found: false, id: 7, default, Array.Empty<CBattlePassHandler.DailyMissionRow>());
        Assert(nf.Length == 72, "0x90/00: 无行帧仍是 72B");
        Assert(nf[6] == 0x00 && nf[8] == 0x90, "0x90/00: 无行帧 [6]=0 / [8]=0x90");
        Assert(nf[32] == 1, "0x90/00: 无行 [32]=1");
        Assert(nf.AsSpan(33, 35).IndexOfAnyExcept((byte)0) < 0, "0x90/00: 无行 [33..67] 全 0（原版栈残留收紧为 0）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(nf.AsSpan(68, 4)) == 0, "0x90/00: 无行行数 0");
    }

    /// <summary>
    /// 0x90/20 回帧 —— 原版 <c>FUN_140069050</c>。
    /// 锚：<c>local_6f=0x38</c>（56B）、<c>local_6a=0x900020</c>（[6]=0x20/[8]=0x90）、
    /// <c>local_50</c>[32] 结果字节、五列 [36..55]（不是任务书写的 [32..51]）。
    /// </summary>
    private static void VerifyWingExchangeReadFrame()
    {
        var req = new byte[56];
        req[10] = 0xC1; req[11] = 0xC2;
        for (int i = 0; i < 11; i++) req[12 + i] = (byte)(0x70 + i);   // [12..22]
        req[23] = 0x5F;                                                // 原版不拷贝
        for (int i = 0; i < 8; i++) req[24 + i] = (byte)(0x80 + i);    // [24..31]
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(48, 8), 0x1122334455667788L);

        byte[] f = CWingExchangeHandler.BuildReadFrame(req, found: true,
            headerId: 100, gainOptionCnt: 2, itemIndex: 200, selectedItemId: 300, optionId: 400);

        Assert(f.Length == 56, "0x90/20: 定长 56B");
        Assert(f[0] == 0x38 && f[5] == 0xF9, "0x90/20: [0]=38 / [5]=F9");
        Assert(f[6] == 0x20 && f[8] == 0x90, "0x90/20: [6]=0x20 / [8]=0x90（local_6a=0x00900020）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 56, "0x90/20: [1..4]=56");
        Assert(f[10] == 0xC1 && f[11] == 0xC2, "0x90/20: [10..11] = 请求回显");
        Assert(f.AsSpan(12, 11).SequenceEqual(req.AsSpan(12, 11)), "0x90/20: [12..22] = 请求回显");
        Assert(f[23] == 0, "0x90/20: [23] 原版未写 ⇒ 0");
        Assert(f.AsSpan(24, 8).SequenceEqual(req.AsSpan(24, 8)), "0x90/20: [24..31] = 请求回显");
        Assert(f[32] == 0, "0x90/20: [32]=0（有行）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(36, 4)) == 100, "0x90/20: [36..39]=HeaderID（列 3）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(40, 4)) == 2, "0x90/20: [40..43]=GainOptionCnt（列 4）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(44, 4)) == 200, "0x90/20: [44..47]=ItemIndex（列 5）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(48, 4)) == 300, "0x90/20: [48..51]=SelectedItemID（列 6）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(52, 4)) == 400, "0x90/20: [52..55]=OptionID（列 7）");

        byte[] nf = CWingExchangeHandler.BuildReadFrame(req, found: false, 0, 0, 0, 0, 0);
        Assert(nf.Length == 56 && nf[32] == 1, "0x90/20: 无行仍回 56B 且 [32]=1");
        Assert(nf.AsSpan(36, 20).IndexOfAnyExcept((byte)0) < 0, "0x90/20: 无行五字段全 0");
    }

    /// <summary>
    /// 两条写请求的纯解析 —— 0x90/01（<c>FUN_140012300</c>）与 0x90/21（<c>FUN_140069300</c>）。
    /// 重点锚：0x90/01 的 GoldPassUse/PremiumPassUse 是**单字节**@52/53；两族的 CharacterIndex 分别在 72 / 56。
    /// </summary>
    private static void VerifyWriteParsers()
    {
        // ── 0x90/01 战令写 ────────────────────────────────────────────────
        var req = new byte[80 + 2 * 20];
        Encoding.ASCII.GetBytes("ACC").CopyTo(req, 12);
        Encoding.ASCII.GetBytes("NAME").CopyTo(req, 23);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(36, 4), 11);   // ID
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(40, 4), 2);    // cLevel
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(44, 4), 3);    // Experience
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(48, 4), 4);    // PassTicketCount
        req[52] = 1;                                                     // GoldPassUse（u8）
        req[53] = 0x7F;                                                  // PremiumPassUse（u8）
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(56, 4), 5);    // NormalPassRewardReclame
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(60, 4), 6);    // GoldPassRewardReclame
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(64, 4), 7);    // PremiumPassRewardReclame
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(68, 4), 2);    // 任务条数
        BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(72, 8), 0x1122334455667788L);   // CharacterIndex
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(80, 4), 21);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(84, 4), 22);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(88, 4), 23);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(92, 4), 24);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(100, 4), 31);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(104, 4), 32);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(108, 4), 33);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(112, 4), 34);

        CBattlePassHandler.WriteRequest w = CBattlePassHandler.ParseWriteRequest(req);
        Assert(w.Account == "ACC" && w.Name == "NAME", "0x90/01: Account@12 / Name@23");
        Assert(w.Id == 11, "0x90/01: ID i32@36（不是读支的 44）");
        Assert(w.CLevel == 2 && w.Experience == 3 && w.PassTicketCount == 4, "0x90/01: cLevel@40 / Experience@44 / PassTicketCount@48");
        Assert(w.GoldPassUse == 1 && w.PremiumPassUse == 0x7F,
            "0x90/01: GoldPassUse u8@52 / PremiumPassUse u8@53（读 4B 会把 0x7F 吞进 GoldPassUse）");
        Assert(w.NormalPassRewardReclame == 5 && w.GoldPassRewardReclame == 6 && w.PremiumPassRewardReclame == 7,
            "0x90/01: 三个 Reclame @56/60/64");
        Assert(w.CharacterIndex == 0x1122334455667788L, "0x90/01: CharacterIndex i64@72");
        Assert(w.Missions.Count == 2, "0x90/01: 任务条数 @68");
        Assert(w.Missions[0].MissionIndex == 21 && w.Missions[0].MissionStatus == 22
               && w.Missions[0].MissionRequiereCount == 23 && w.Missions[0].MissionRepeatCount == 24,
            "0x90/01: 任务行自 @80 起 4×i32");
        Assert(w.Missions[1].MissionIndex == 31 && w.Missions[1].MissionRepeatCount == 34, "0x90/01: 任务行步长 20");

        // 条数多于实包 ⇒ 按可用字节截断（原版越界读，本实现收紧）
        var shortReq = new byte[100];
        BinaryPrimitives.WriteInt32LittleEndian(shortReq.AsSpan(68, 4), 2);
        Assert(CBattlePassHandler.ParseWriteRequest(shortReq).Missions.Count == 1,
            "0x90/01: 声明 2 条但只装得下 1 条 ⇒ 截断为 1");

        // ── 0x90/21 翅膀兑换写 ────────────────────────────────────────────
        var wreq = new byte[64];
        Encoding.ASCII.GetBytes("WACC").CopyTo(wreq, 12);
        Encoding.ASCII.GetBytes("WNAME").CopyTo(wreq, 23);
        BinaryPrimitives.WriteInt32LittleEndian(wreq.AsSpan(36, 4), 0x11);   // HeaderID
        BinaryPrimitives.WriteInt32LittleEndian(wreq.AsSpan(40, 4), 0x22);   // GainOptionCnt
        BinaryPrimitives.WriteInt32LittleEndian(wreq.AsSpan(44, 4), 0x33);   // ItemIndex
        BinaryPrimitives.WriteInt32LittleEndian(wreq.AsSpan(48, 4), 0x44);   // SelectedItemID
        BinaryPrimitives.WriteInt32LittleEndian(wreq.AsSpan(52, 4), 0x55);   // OptionID
        BinaryPrimitives.WriteInt64LittleEndian(wreq.AsSpan(56, 8), 0x0102030405060708L);   // CharacterIndex

        CWingExchangeHandler.SaveRequest s = CWingExchangeHandler.ParseSaveRequest(wreq);
        Assert(s.Account == "WACC" && s.Name == "WNAME", "0x90/21: Account@12 / Name@23");
        Assert(s.HeaderId == 0x11 && s.GainOptionCnt == 0x22 && s.ItemIndex == 0x33
               && s.SelectedItemId == 0x44 && s.OptionId == 0x55,
            "0x90/21: 五字段 @36/40/44/48/52");
        Assert(s.CharacterIndex == 0x0102030405060708L, "0x90/21: CharacterIndex i64@56（读支是 48）");

        // 0x90/21 的 Account/Name 原版按 10B 绑定：第 11 字节不得读入
        var longName = new byte[64];
        Encoding.ASCII.GetBytes("ABCDEFGHIJK").CopyTo(longName, 12);   // 11 字节无 NUL
        Assert(CWingExchangeHandler.ParseSaveRequest(longName).Account == "ABCDEFGHIJ",
            "0x90/21: Account 按 10B 绑定截断");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchF self test failed: " + message);
        }
    }
}
