using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批G 台架：0x23 Pentagram 四支拆分（2026-10-24）。
/// <para>钉住：① 四个精确 sub 注册键（00/30/31/32，head 级通配已撤）；
/// ② 0x32 的 b[34] 二选一 SQL（提取为纯函数 <see cref="CPentagramSystemHandler.BuildDeletePlan"/>）；
/// ③ 0x00 读回帧（48B 头 + 18B×行，纯函数 <see cref="CPentagramSystemHandler.BuildReadFrame"/>）；
/// ④ 0x30 的 18B 行区解析（纯函数 <see cref="CPentagramSystemHandler.ParseMultiSaveRows"/>）。
/// ⑤ 0x31 的 16B 绑定布局仍由 <c>SelfTest.VerifyPentagramBindValues</c> 覆盖，本批不动。</para>
/// </summary>
internal static class SelfTestBatchG
{
    public static void Run()
    {
        VerifyPentagramSubHeads();
        VerifyPentagramDeletePlan();
        VerifyPentagramReadFrame();
        VerifyPentagramMultiSaveRows();
    }

    /// <summary>
    /// 分发器 case 0x23（伪码 offset 87137）：b[6]=00 读 / 30 多行 / 31 单条 / 32 删除，其余 return 1。
    /// 旧实现是 head 级通配 ⇒ 这里要求四个实例都以精确 sub 注册。
    /// </summary>
    private static void VerifyPentagramSubHeads()
    {
        IDataHandler read = new CPentagramSystemHandler(0x00, null!, null!, null!);
        IDataHandler multi = new CPentagramSystemHandler(0x30, null!, null!, null!);
        IDataHandler single = new CPentagramSystemHandler(0x31, null!, null!, null!);
        IDataHandler delete = new CPentagramSystemHandler(0x32, null!, null!, null!);

        Assert(read.Head == 0x23 && read.SubHead is 0x00, "0x23/00: Head=0x23 SubHead=0x00（精确键，不再是 null 通配）");
        Assert(multi.Head == 0x23 && multi.SubHead is 0x30, "0x23/30: Head=0x23 SubHead=0x30");
        Assert(single.Head == 0x23 && single.SubHead is 0x31, "0x23/31: Head=0x23 SubHead=0x31");
        Assert(delete.Head == 0x23 && delete.SubHead is 0x32, "0x23/32: Head=0x23 SubHead=0x32");
        Assert(read.Name != multi.Name && multi.Name != single.Name && single.Name != delete.Name,
            "0x23: 四支 Name 可区分（日志/冲突记账可读）");
    }

    /// <summary>0x32 内联 DELETE：b[34]=0 带 Name、=1 只 Account、其它不执行 SQL。</summary>
    private static void VerifyPentagramDeletePlan()
    {
        byte[] req = new byte[48];
        WriteAscii(req, 12, "acct01");
        WriteAscii(req, 23, "hero");
        req[34] = 0;
        req[35] = 7;

        CPentagramSystemHandler.DeletePlan byName = CPentagramSystemHandler.BuildDeletePlan(req);
        Assert(byName.Executes, "0x23/32 b[34]=0: 执行 SQL");
        Assert(byName.Sql == CPentagramSystemHandler.DeleteByNameSql, "0x23/32 b[34]=0: SQL 文本 = 原版语句");
        Assert(byName.Sql.Contains("Account=?") && byName.Sql.Contains("Name=?") &&
               byName.Sql.Contains("Type=0") && byName.Sql.Contains("[Index]=?"),
            "0x23/32 b[34]=0: 键 = Account+Name+Type(0)+Index，且全部参数化");
        Assert(byName.Account == "acct01" && byName.CharacterName == "hero",
            "0x23/32 b[34]=0: Account@12 / Name@23");
        Assert(byName.Type == 0 && byName.Index == 7, "0x23/32 b[34]=0: Type=b[34] Index=b[35]");

        req[34] = 1;
        CPentagramSystemHandler.DeletePlan byAccount = CPentagramSystemHandler.BuildDeletePlan(req);
        Assert(byAccount.Executes, "0x23/32 b[34]=1: 执行 SQL");
        Assert(byAccount.Sql == CPentagramSystemHandler.DeleteByAccountSql, "0x23/32 b[34]=1: SQL 文本 = 原版语句");
        Assert(byAccount.Sql.Contains("Account=?") && !byAccount.Sql.Contains("Name=?") &&
               byAccount.Sql.Contains("Type=1") && byAccount.Sql.Contains("[Index]=?"),
            "0x23/32 b[34]=1: 键 = Account+Type(1)+Index，无 Name");
        Assert(byAccount.CharacterName.Length == 0, "0x23/32 b[34]=1: 不读 Name");

        req[34] = 2;
        CPentagramSystemHandler.DeletePlan unknown = CPentagramSystemHandler.BuildDeletePlan(req);
        Assert(!unknown.Executes && unknown.Sql.Length == 0,
            "0x23/32 b[34]=2: Error Jewel Type Unk ⇒ 不执行 SQL（原版只打日志）");
        Assert(unknown.Type == 2 && unknown.Index == 7, "0x23/32 b[34]=2: 仍回填 Type/Index 供日志");

        // 短包：原版会越界读 b[35]；本实现拒绝执行（Type/Index = -1）。
        CPentagramSystemHandler.DeletePlan shortPacket = CPentagramSystemHandler.BuildDeletePlan(new byte[35]);
        Assert(!shortPacket.Executes && shortPacket.Type == -1, "0x23/32: 短包（<36B）不执行 SQL");
    }

    /// <summary>0x00 读回帧：48B 头 + 18B×行；头是请求 [10..42]+[43] 带回，[23]/[45..47] 定 0。</summary>
    private static void VerifyPentagramReadFrame()
    {
        byte[] req = new byte[48];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x40 + i);
        req[23] = 0x5A;                                   // 原版空洞：不得带回
        req[43] = 0x00;                                   // mode=0

        var rows = new[]
        {
            new CPentagramSystemHandler.PentagramRow(
                0, 1, 2, 3, 0x1234, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16),
            new CPentagramSystemHandler.PentagramRow(
                1, 0x21, 0x22, 0x23, 0xBEEF, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2B,
                0x2C, 0x2D, 0x2E, 0x2F, 0x30),
        };

        byte[] frame = CPentagramSystemHandler.BuildReadFrame(req, rows);
        Assert(frame.Length == 0x30 + 0x12 * 2, "0x23/00: 帧长 = 48 + 18×行数");
        Assert(frame[0] == 0x38, "0x23/00: [0]=0x38");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(1, 4)) == frame.Length,
            "0x23/00: [1..4] = 帧总长");
        Assert(frame[5] == 0xF9, "0x23/00: [5]=0xF9");
        Assert(frame[6] == 0x00 && frame[7] == 0x00 && frame[8] == 0x23 && frame[9] == 0x00,
            "0x23/00: [6]=sub 0x00 / [8]=head 0x23（原版 *(u32*)(buf+6)=0x230000）");

        for (int i = 10; i <= 42; i++)
        {
            byte expected = i == 23 ? (byte)0x00 : req[i];
            Assert(frame[i] == expected, $"0x23/00: 头 [{i}] 带回" + (i == 23 ? "（空洞定 0）" : ""));
        }

        Assert(frame[43] == req[43], "0x23/00: [43]=mode 回显");
        Assert(frame[44] == 2, "0x23/00: [44]=行数");
        Assert(frame[45] == 0 && frame[46] == 0 && frame[47] == 0, "0x23/00: [45..47] 定 0");

        int r0 = 0x30;
        Assert(frame[r0 + 0] == 0 && frame[r0 + 1] == 1 && frame[r0 + 2] == 2 && frame[r0 + 3] == 3,
            "0x23/00: 行 0 = Type·Index·Attribute·ItemSection");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(r0 + 4, 2)) == 0x1234,
            "0x23/00: 行 0 ItemType = u16@行内 4");
        Assert(frame[r0 + 6] == 5, "0x23/00: 行 0 ItemLevel @行内 6");
        Assert(frame[r0 + 7] == 6 && frame[r0 + 8] == 7 && frame[r0 + 9] == 8 && frame[r0 + 10] == 9,
            "0x23/00: 行 0 OptIdxR1/OptLvlR1/OptIdxR2/OptLvlR2 @7..10");
        Assert(frame[r0 + 11] == 10 && frame[r0 + 12] == 11 && frame[r0 + 13] == 12 && frame[r0 + 14] == 13,
            "0x23/00: 行 0 OptIdxR3/OptLvlR3/OptIdxR4/OptLvlR4 @11..14");
        Assert(frame[r0 + 15] == 14 && frame[r0 + 16] == 15 && frame[r0 + 17] == 16,
            "0x23/00: 行 0 OptIdxR5/OptLvlR5/Mastery @15..17");

        int r1 = 0x30 + 0x12;
        Assert(frame[r1 + 0] == 1 && frame[r1 + 1] == 0x21 &&
               BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(r1 + 4, 2)) == 0xBEEF &&
               frame[r1 + 17] == 0x30,
            "0x23/00: 行 1 起点 = 48+18（步长 18）");

        // 无行 ⇒ 仍回 48B 空帧（原版 SQLFetch==100 / SELECT 失败都走 LAB_14005eae2）。
        byte[] empty = CPentagramSystemHandler.BuildReadFrame(req, Array.Empty<CPentagramSystemHandler.PentagramRow>());
        Assert(empty.Length == 0x30, "0x23/00: 无行仍回 48B");
        Assert(empty[44] == 0, "0x23/00: 无行 [44]=0");
    }

    /// <summary>0x30 行区：b[34] 行数，行区 @36 步长 18，行内 Type/Index 在 +0/+1。</summary>
    private static void VerifyPentagramMultiSaveRows()
    {
        byte[] req = new byte[36 + 18 * 2];
        req[34] = 2;
        for (int i = 0; i < 18 * 2; i++) req[36 + i] = (byte)(0xA0 + i);

        CPentagramSystemHandler.PentagramRow[] rows = CPentagramSystemHandler.ParseMultiSaveRows(req);
        Assert(rows.Length == 2, "0x23/30: 行数 = b[34]");
        Assert(rows[0].Type == req[36] && rows[0].Index == req[37],
            "0x23/30: 行 0 Type@36 / Index@37");
        Assert(rows[0].Attribute == req[38] && rows[0].ItemSection == req[39],
            "0x23/30: 行 0 Attribute@38 / ItemSection@39");
        Assert(rows[0].ItemType == (ushort)(req[40] | (req[41] << 8)),
            "0x23/30: 行 0 ItemType = u16@40");
        Assert(rows[0].ItemLevel == req[42], "0x23/30: 行 0 ItemLevel@42");
        Assert(rows[0].OptionIndexRank1 == req[43] && rows[0].OptionLevelRank1 == req[44],
            "0x23/30: 行 0 OptIdxR1@43 / OptLvlR1@44");
        Assert(rows[0].MasteryOptionIndex == req[53], "0x23/30: 行 0 Mastery@53（行尾 36+17）");
        Assert(rows[1].Type == req[54] && rows[1].MasteryOptionIndex == req[71],
            "0x23/30: 行 1 起点 = 36+18，末字节 @36+18+17");

        req[34] = 0;
        Assert(CPentagramSystemHandler.ParseMultiSaveRows(req).Length == 0,
            "0x23/30: b[34]=0 ⇒ 空（原版 `if (a2[0x22] != 0)` 不成立，无 SQL）");

        req[34] = 2;
        Assert(CPentagramSystemHandler.ParseMultiSaveRows(req.AsSpan(0, 60)).Length == 0,
            "0x23/30: 行区不完整 ⇒ 空（不复制原版越界读）");
    }

    private static void WriteAscii(byte[] buffer, int offset, string text)
    {
        System.Text.Encoding.ASCII.GetBytes(text).CopyTo(buffer, offset);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchG self test failed: " + message);
        }
    }
}
