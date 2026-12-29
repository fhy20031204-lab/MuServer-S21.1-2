using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批 C 自检：公会 op50 的 36B 回帧 + GuildRegistry 成员表接线（P1-3 / P1-4 / P3-1）。
/// 独立文件，不改动 <see cref="SelfTest"/> 既有用例与汇总文案；由 <c>SelfTest.Run()</c> 调用。
/// </summary>
internal static class SelfTestBatchC
{
    public static void Run()
    {
        VerifyAddMemberFrame();
        VerifyRegistryMemberWiring();
        VerifyRegistrySnapshotSemantics();
    }

    /// <summary>
    /// op50 帧：<c>ds_all_functions.c:41271-41323</c>。36B；<c>[10]=result</c>、<c>[11]=origin</c>、
    /// 回显 <c>[12]=req[30] [13]=req[31] [14..21]=req[10..17] [22]=req[18] [23..29]=req[19..25]
    /// [30..33]=req[26..29]</c>；<c>[34..35]=recordCode</c>（★2026-10-25 P2-1：原版 :433-437 按成员名
    /// 查离线 map 取 40B 记录 [34..35]，miss ⇒ 0xFFFF —— 旧实现恒 0，本批断言已订正）。
    /// </summary>
    private static void VerifyAddMemberFrame()
    {
        var req = new byte[40];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x40 + i);

        byte[] f = GuildFrames.BuildAddMemberFrame(req, 3, recordCode: 0xFFFF);
        Assert(f.Length == 36, "op50 帧: 定长 36B");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0x32 && f[8] == 0xE0 && f[9] == 0x00,
            "op50 帧: 38 · F9 · sub 00 · tag 32 · head E0 · [9]=0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 36, "op50 帧: [1..4]=36");
        Assert(f[10] == 3, "op50 帧: [10]=result (3=成员已存在)");
        Assert(f[11] == 1, "op50 帧: [11]=origin 默认 1");

        Assert(f[12] == req[30] && f[13] == req[31], "op50 帧: [12][13]=req[30][31]");
        Assert(f[14] == req[10] && f[21] == req[17], "op50 帧: [14..21]=req[10..17]");
        Assert(f[22] == req[18], "op50 帧: [22]=req[18]（仅回显，非 G_Status）");
        Assert(f[23] == req[19] && f[29] == req[25], "op50 帧: [23..29]=req[19..25]");
        Assert(f[30] == req[26] && f[33] == req[29], "op50 帧: [30..33]=req[26..29]");

        // ★2026-10-25（P2-1）：[34..35] = 离线 map 记录 [34..35]（0x70 存入的发送方 ServerCode），
        //   miss ⇒ 0xFFFF（原版 :433-437）。旧实现恒 0 ⇒ 改回必 RED。
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(34, 2)) == 0xFFFF,
            "op50 帧: [34..35] miss ⇒ 0xFFFF（原版 :435-436，旧实现恒 0）");
        byte[] hit = GuildFrames.BuildAddMemberFrame(req, 1, recordCode: 0x1234);
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(hit.AsSpan(34, 2)) == 0x1234
               && hit[34] == 0x34 && hit[35] == 0x12,
            "op50 帧: [34..35] = recordCode 小端透传（命中离线 map 记录时落 ServerCode）");
        Assert(hit[10] == 1 && hit[11] == 1,
            "op50 帧: recordCode 不干扰 [10]=result / [11]=origin");

        byte[] g = GuildFrames.BuildAddMemberFrame(req, 0, 0xFFFF, origin: false);
        Assert(g[10] == 0 && g[11] == 0, "op50 帧: result 0 · origin=false ⇒ [11]=0");
    }

    /// <summary>P3-1：op50 成功路径 <c>AddMember</c> / op51 成功路径 <c>RemoveMember</c> 的内存表效果。</summary>
    private static void VerifyRegistryMemberWiring()
    {
        var reg = new GuildRegistry();
        Assert(!reg.Loaded, "GuildRegistry: 初始未装载");

        var guild = new GuildRecord { Name = "G1", Number = 7 };
        reg.AddGuild(guild);
        Assert(reg.MemberCount == 0, "GuildRegistry: 初始成员计数 0");

        var member = new GuildMemberRecord { Name = "M1", GuildName = "G1", Level = 1, Status = 0 };
        reg.AddMember("G1", member);
        Assert(reg.HasMember("M1"), "GuildRegistry: AddMember 后 HasMember(M1)");
        Assert(reg.MemberCount == 1, "GuildRegistry: AddMember 后成员计数 1");
        Assert(reg.TryGetGuild("G1", out var got) && got.Members.ContainsKey("M1"),
            "GuildRegistry: AddMember 同步挂到公会节点");

        reg.RemoveMember("M1");
        Assert(!reg.HasMember("M1"), "GuildRegistry: RemoveMember 后 HasMember(M1)=false");
        Assert(reg.MemberCount == 0, "GuildRegistry: RemoveMember 后成员计数 0");
        Assert(reg.TryGetGuild("G1", out var after) && after.Members.Count == 0,
            "GuildRegistry: RemoveMember 同步从公会节点摘除");
    }

    /// <summary>
    /// ★2026-10-25（P2-5）：GuildRegistry 返回**快照**而非活引用 —— 旧版 op229/230 的
    /// 「读→判→写」在锁外进行，另一连接的直接字段写（g.Score=/g.Type=/g.Notice=）可穿插进来。
    /// 现 TryGetGuild/FindByNumber 返回 Clone，写一律走 SetScore/SetType/SetNotice 锁内方法。
    /// </summary>
    private static void VerifyRegistrySnapshotSemantics()
    {
        var reg = new GuildRegistry();
        var guild = new GuildRecord { Name = "G1", Number = 7, Score = 100, Type = 3, Notice = "old" };
        guild.Members["M1"] = new GuildMemberRecord { Name = "M1", GuildName = "G1" };
        reg.AddGuild(guild);

        // ① 取到的是副本：改副本不污染表内记录（旧版活引用下会）。
        Assert(reg.TryGetGuild("G1", out var snap), "GuildRegistry: TryGetGuild 命中");
        snap.Score = 999; snap.Type = 99; snap.Notice = "hacked"; snap.Union = 12345;
        snap.Members.Clear();
        Assert(reg.TryGetGuild("G1", out var fresh), "GuildRegistry: 再次取命中");
        Assert(fresh.Score == 100 && fresh.Type == 3 && fresh.Notice == "old" && fresh.Union == 0
               && fresh.Members.Count == 1,
            "P2-5: 副本字段/Members 改动不污染表内记录（旧版活引用会穿透）");

        // ② FindByNumber 同样返回副本。
        var byNum = reg.FindByNumber(7);
        Assert(byNum is { Name: "G1" }, "GuildRegistry: FindByNumber 命中");
        byNum!.Score = -1;
        var byNum2 = reg.FindByNumber(7);
        Assert(byNum2 is { Score: 100 },
            "P2-5: FindByNumber 也返回快照（改副本不动表内）");

        // ③ 锁内写方法穿透到表内记录（handler 的直接字段写已改为走这些方法）。
        Assert(reg.SetScore("G1", 250) && reg.SetType("G1", 5) && reg.SetNotice("G1", "new"),
            "P2-5: SetScore/SetType/SetNotice 命中返回 true");
        Assert(reg.TryGetGuild("G1", out var written)
               && written.Score == 250 && written.Type == 5 && written.Notice == "new",
            "P2-5: 三个锁内写都穿透到表内记录");
        Assert(!reg.SetScore("NoSuchGuild", 1) && !reg.SetType("NoSuchGuild", 1) && !reg.SetNotice("NoSuchGuild", "x"),
            "P2-5: 表内没有该公会 ⇒ 写方法返回 false（不新建行）");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }
    }
}
