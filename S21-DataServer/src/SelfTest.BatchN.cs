using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批N 台架（纯函数层，无 DB）：审计 12 §一 A1/A3 两条登记项的**判决收口**。
///
/// <para>覆盖三件事：①0x02 建角色"SP 已成功但 CharacterIndex 回查取空"的写槽判决
/// （<see cref="CCharacterCreateHandler.DecideSlotWrite"/>）；②0xEC/00 的三态回帧
/// （有行 / 无行 / DB 故障，<see cref="CEventEntryLimitHandler.DecideReadOutcome"/> +
/// <see cref="CEventEntryLimitHandler.BuildReadFrame"/>）；③无行支 Entry 归一取 0 而非 0xFF 的取舍，
/// 以及该取值在 GS 侧消费口径下的观测等价性。</para>
///
/// <para><b>本批断言的是"逐支真值定案后的判决"，不是审计初稿猜想的方向</b>：A1 初稿主张
/// "取空即拒 + 不写外键 + 不计数"，回读 <c>ds_all_functions.c:22560-22610</c> 后该主张被否证
/// （原版三支取空路径无条件写 -1 且照计数），故本批把**照抄原版的 parity** 钉死成断言，
/// 一旦有人把它改成防御式收口，台架会红并指向锚点注释。</para>
/// </summary>
internal static class SelfTestBatchN
{
    private const int EntryCount = 8;   // = CEventEntryLimitHandler.EntryColumns.Length

    public static void Run()
    {
        VerifySlotWriteDecisionSize();
        VerifySlotWriteParityOnMissingIndex();
        VerifySlotWriteSkippedOnSpFailure();
        VerifyReadFrameRowPath();
        VerifyReadFrameMissingAndErrorMerge();
        VerifyEntryNormalisationChoice();
        VerifyGsSideConsumptionEquivalence();
        VerifyOutcomeGuardsAgainstBogusInputs();
    }

    /// <summary>八列列名表必须是 8 项且顺序即原版 switch case 0..7 的 Entry 列序。</summary>
    private static void VerifySlotWriteDecisionSize()
    {
        Assert(CEventEntryLimitHandler.EntryColumns.Length == EntryCount,
            "0xEC: Entry 列必须 8 项（原版 local_37..local_30 八个字节）");
        Assert(CEventEntryLimitHandler.EntryColumns[0] == "EntryBloodCastle" &&
               CEventEntryLimitHandler.EntryColumns[7] == "EntryMazeOfDimensions",
            "0xEC: 列序首尾锚定（EntryBloodCastle … EntryMazeOfDimensions），错序会让 [17..24] 串位");
        Assert(CEventEntryLimitHandler.MinLength == 40,
            "0xEC: 回显 CharacterIndex@32 需 40B 下限");
    }

    /// <summary>
    /// A1 判决：SP=1 时，回查取空（null）仍写 -1、仍占槽、仍计数 —— 原版逐支照抄。
    /// 取空标志 LinkMissing 只用于打 WARN，不参与任何写库/回帧判决。
    /// </summary>
    private static void VerifySlotWriteParityOnMissingIndex()
    {
        var ok = CCharacterCreateHandler.DecideSlotWrite(1, 4231);
        Assert(ok.WriteSlot && ok.CharacterIndex == 4231 && ok.BumpCreateLimit && !ok.LinkMissing,
            "A1: SP=1 且回查到值 ⇒ 写实值、计数、无缺链标志");

        var missing = CCharacterCreateHandler.DecideSlotWrite(1, null);
        Assert(missing.WriteSlot && missing.CharacterIndex == -1 && missing.BumpCreateLimit && missing.LinkMissing,
            "A1: SP=1 但回查取空 ⇒ 仍写 -1、仍计数（ds_all_functions.c:22560-22610 三支汇流，唯一门是 SP 结果码）");
        Assert(missing.CharacterIndex == -1,
            "A1: -1 是原版槽位空哨兵（对照同文件 :18823/:22873 的 GameID=NULL,CharacterIndex_%d=-1 清槽支）");

        // 库里真存着 -1 的行不是"取空"：不得误置缺链标志（否则 WARN 会淹掉真病态支）。
        var literalMinusOne = CCharacterCreateHandler.DecideSlotWrite(1, -1L);
        Assert(literalMinusOne.WriteSlot && literalMinusOne.CharacterIndex == -1 && !literalMinusOne.LinkMissing,
            "A1: 回查真值 -1 与「取空」可区分 —— 缺链标志只在 null 时置位");
    }

    /// <summary>SP 未成功（0x00 重名 / 0x03 槽满 / 0x02 其它）⇒ 不写槽、不计数，且不算缺链。</summary>
    private static void VerifySlotWriteSkippedOnSpFailure()
    {
        foreach (byte bad in new byte[] { 0x00, 0x02, 0x03, 0xFF })
        {
            var d = CCharacterCreateHandler.DecideSlotWrite(bad, 777);
            Assert(!d.WriteSlot && !d.BumpCreateLimit && !d.LinkMissing,
                $"A1: SP={bad:X2}(非 1) ⇒ 不写槽不计数（原版 UPDATE 整块包在 if(cVar3==1) 内）");
            // 取空也不改变"非成功支"的形态：缺链标志此时无意义，必须保持 false。
            var m = CCharacterCreateHandler.DecideSlotWrite(bad, null);
            Assert(!m.WriteSlot && !m.BumpCreateLimit && !m.LinkMissing,
                $"A1: SP={bad:X2} 且取空 ⇒ 仍不写不计数（不额外加码）");
        }
    }

    /// <summary>有行支：[16]=1，[17..24]=八列实测值，逐字节不得被归一改动。</summary>
    private static void VerifyReadFrameRowPath()
    {
        byte[] req = MakeRequest(echo: new byte[] { 0x11, 0x22, 0x33, 0x44 }, characterIndex: 99);
        byte[] row = { 1, 2, 3, 4, 5, 6, 7, 8 };
        var (found, entries) = CEventEntryLimitHandler.DecideReadOutcome(true, row);
        Assert(found, "0xEC: 有行 ⇒ flag=1");
        Assert(SequenceEqual(entries, row), "0xEC: 有行支八列原样透传，不做任何归一");

        byte[] f = CEventEntryLimitHandler.BuildReadFrame(req, entries, found);
        Assert(f.Length == 28, "0xEC: 帧长恒 28B（原版 FUN_1400772f0(...,0x1c)）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0 && f[7] == 0, "0xEC: 帧头 0x38/0xF9 与 [6..7] 保留位");
        Assert(f[8] == 0xEC && f[9] == 0x00, "0xEC: head=0xEC sub=0x00");
        Assert(f[1] == 28 && f[2] == 0 && f[3] == 0 && f[4] == 0, "0xEC: [1..4]=28 LE 自描述长度");
        Assert(f[10] == 0 && f[11] == 0, "0xEC: [10..11] 原版未赋值 ⇒ 0（不得被别的支污染）");
        Assert(f[12] == 0x11 && f[13] == 0x22 && f[14] == 0x33 && f[15] == 0x44,
            "0xEC: [12..15] 回显 req[12..15]（GS 用它索引挂起请求，错则答复对不上号）");
        Assert(f[16] == 1, "0xEC: 有行 ⇒ [16]=1");
        for (int i = 0; i < EntryCount; i++)
            Assert(f[17 + i] == (byte)(i + 1), $"0xEC: [17+{i}] = 第 {i} 列实测值（列序/偏移不得串位）");
    }

    /// <summary>
    /// 无行与 DB 故障并成同一形态，且**都发帧**（A3 主体：异常支原先一帧不发）。
    /// </summary>
    private static void VerifyReadFrameMissingAndErrorMerge()
    {
        byte[] req = MakeRequest(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, 12345);

        var (mf, me) = CEventEntryLimitHandler.DecideReadOutcome(false, null);   // 无行
        var (ef, ee) = CEventEntryLimitHandler.DecideReadOutcome(false, null);   // DB 故障（同一支）
        Assert(!mf && !ef, "0xEC: 无行/故障 ⇒ flag=0（原版 local_38 建帧前置 0，仅有行支置 1）");

        byte[] noRow = CEventEntryLimitHandler.BuildReadFrame(req, me, mf);
        byte[] dbErr = CEventEntryLimitHandler.BuildReadFrame(req, ee, ef);
        Assert(SequenceEqual(noRow, dbErr),
            "0xEC: 无行与 DB 故障出**同一字节序列**（原版 ExecQuery 失败与 SQLFetch==100 并成一支）");
        Assert(noRow.Length == 28, "0xEC: 故障支同样发满 28B —— 不发帧即 GS 挂等，是 A3 的真实缺口");
        Assert(noRow[16] == 0, "0xEC: 无行/故障 [16]=0");
        Assert(noRow[12] == 0xAA && noRow[15] == 0xDD, "0xEC: 故障支也照常回显 [12..15]");
        for (int i = 0; i < EntryCount; i++)
            Assert(noRow[17 + i] == 0, $"0xEC: 无行/故障 [17+{i}] 归一为 0（不是 0xFF、不是栈垃圾）");
    }

    /// <summary>归一取值本身：无行支全 0；有行支的 0xFF 保留（两支不互换语义）。</summary>
    private static void VerifyEntryNormalisationChoice()
    {
        var (_, noRow) = CEventEntryLimitHandler.DecideReadOutcome(false, null);
        Assert(noRow.Length == EntryCount, "0xEC: 归一后仍须是八字节（短了会让 BuildReadFrame 切片越界）");
        Assert(Array.TrueForAll(noRow, b => b == 0x00),
            "0xEC: 无行 ⇒ 八列全 0。新角色/周清表后无行属正常态，全 0 = 无场次记录 = 放行");
        Assert(!Array.Exists(noRow, b => b == 0xFF),
            "0xEC: 无行支绝不出现 0xFF（0xFF 只属「有行且列缺失/NULL」，混用会把正常新号挡死在全部活动外）");

        byte[] rowMissingCols = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        var (f, e) = CEventEntryLimitHandler.DecideReadOutcome(true, rowMissingCols);
        Assert(f && Array.TrueForAll(e, b => b == 0xFF),
            "0xEC: 有行但八列皆取不到 ⇒ 0xFF 原样保留（原版列块尾部 local_3x=0xff 兜底，本批不改有行支）");
    }

    /// <summary>
    /// GS 侧消费口径镜像（GameServer_recovered.c:616345-616351，FUN_1402ffc80）：
    /// <c>flag==0 ⇒ 八个计数字节根本不读、一律写 0；否则原样搬 [17..24]</c>。
    /// 用它证明"全 0 与原版栈垃圾观测等价"，以及"0xFF 只有在消费者尊重 [16] 时才安全"。
    /// </summary>
    private static void VerifyGsSideConsumptionEquivalence()
    {
        byte[] req = MakeRequest(new byte[] { 1, 0, 0, 0 }, 7);
        byte[] noRow = CEventEntryLimitHandler.BuildReadFrame(
            req, CEventEntryLimitHandler.DecideReadOutcome(false, null).Entries, false);
        byte[] rowZero = CEventEntryLimitHandler.BuildReadFrame(
            req, new byte[EntryCount], true);

        Assert(GsMirrorCounters(noRow).All(c => c == 0),
            "0xEC: GS 消费无行帧 ⇒ 八计数全 0 ⇒ 新角色不被任何活动挡（0xEC/01 首存播种全 0 是同一水位）");
        Assert(GsMirrorCounters(noRow).SequenceEqual(GsMirrorCounters(rowZero)),
            "0xEC: 无行帧与「有行且全 0」帧在 GS 侧落到同一终态（限次闸门对两票同号）");

        // 反证归一取值的健壮性：把无行帧的八个字节换成 0xFF，只要消费者读 [16] 就仍是 0；
        // 一旦某消费者不读 [16] 而直搬八列，0xFF 就成了"255 次 = 全活动拦死"。选 0 去掉这层隐式依赖。
        byte[] ffNoRow = CEventEntryLimitHandler.BuildReadFrame(req, Fill(0xFF), false);
        Assert(GsMirrorCounters(ffNoRow).All(c => c == 0),
            "0xEC: 尊重 [16] 的 GS 下 0xFF 也无害 ⇒ 全 0 不是行为改动，是观测等价的确定性加固");
        Assert(ffNoRow.AsSpan(17, EntryCount).ToArray().All(b => b == 0xFF) &&
               !noRow.AsSpan(17, EntryCount).ToArray().All(b => b == 0xFF),
            "0xEC: 但字节面确实不同 ⇒ 不读 [16] 的消费者会得 255；这就是本批不选 0xFF 的理由");
    }

    /// <summary>判决函数对异常入参的自稳：谎称有行/长度不符都退回"无行形态"，绝不越界。</summary>
    private static void VerifyOutcomeGuardsAgainstBogusInputs()
    {
        var (f1, e1) = CEventEntryLimitHandler.DecideReadOutcome(true, null);
        Assert(!f1 && e1.Length == EntryCount && e1.All(b => b == 0),
            "0xEC: found=true 却没给数组 ⇒ 退化为无行形态（flag=0 + 全 0），不抛不越界");

        var (f2, e2) = CEventEntryLimitHandler.DecideReadOutcome(true, new byte[] { 1, 2, 3 });
        Assert(!f2 && e2.Length == EntryCount && e2.All(b => b == 0),
            "0xEC: 短数组（非八列）⇒ 同样退化，绝不把三字节的半截数据发出去");

        byte[] req = MakeRequest(new byte[] { 9, 9, 9, 9 }, 1);
        byte[] f = CEventEntryLimitHandler.BuildReadFrame(req, Fill(0x7F), true);
        Assert(f.Length == 28 && f[17] == 0x7F && f[24] == 0x7F,
            "0xEC: 更长的 entries 也只取前八列进 [17..24]，帧长恒 28");
        Assert(CEventEntryLimitHandler.MinLength == 40 && req.Length >= 40,
            "0xEC: 夹具长度满足回显下限（[12..15]/[32..39] 都在范围内）");
    }

    // ---- 夹具与小工具 ----

    /// <summary>造一帧 ≥40B 的 0xEC 请求：[12..15]=echo，[32..39]=CharacterIndex。</summary>
    private static byte[] MakeRequest(byte[] echo, long characterIndex)
    {
        byte[] req = new byte[40];
        echo.AsSpan(0, 4).CopyTo(req.AsSpan(12));
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(req.AsSpan(32, 8), characterIndex);
        return req;
    }

    private static byte[] Fill(byte v)
    {
        byte[] a = new byte[EntryCount];
        Array.Fill(a, v);
        return a;
    }

    /// <summary>
    /// 原版 GS 消费 0xEC/00 的镜像：<c>if (frame[0x10]==0) 八字节视为 0; else 读 frame[0x11..0x18]</c>
    /// （锚 <c>GameServer_recovered.c:616345-616351</c> 的 <c>*(puVar2+0x3ef) = uVar3</c>）。
    /// </summary>
    private static byte[] GsMirrorCounters(byte[] frame)
    {
        if (frame[16] == 0) return new byte[EntryCount];
        return frame.AsSpan(17, EntryCount).ToArray();
    }

    private static bool SequenceEqual(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchN self test failed: " + message);
        }
    }
}
