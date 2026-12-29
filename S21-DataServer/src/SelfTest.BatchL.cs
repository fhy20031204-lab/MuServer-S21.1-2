using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批L 台架：0xE0 公会**关系写支** op 229 / 230 / 235（2026-10-24 补）。
///
/// <para><b>取证面</b>（<c>reverse-artifacts/analysis_outputs/ds_all_functions.c</c>）：
/// <c>FUN_1400491E0</c>（:45676，分发器 <c>case 0xE5</c> = op 229）结盟/宣战、
/// <c>FUN_1400496A0</c>（:45882，<c>case 0xE6</c> = op 230）退盟/停战、
/// <c>FUN_140049B20</c>（:46083，<c>case 0xEB</c> = op 235）联盟除名。
/// 三条支的门都来自 <c>FUN_140048B50</c>（<c>WZ_CS_CheckSiegeGuildList '%s'</c>，:45422-45443），
/// 命中即 <c>return 0x10</c> 且**不碰库**（审计 12 号文档 §二 B6）。</para>
///
/// <para><b>本批只测纯函数</b>（NO-DB）：opcode→sub 映射、请求偏移解析、执行计划的 SQL 形状与结果码、
/// 判定顺序（门与前置谁先，三支互不相同 ⇒ 各自单独断言）、内存表关系字段迁移、三张回帧的字节布局。
/// 异步侧的 <c>EXEC</c> 与 <c>SendFrameAsDevsAsync</c> 需要连接，不在台架内。</para>
/// </summary>
internal static class SelfTestBatchL
{
    public static void Run()
    {
        VerifyOpMappingAndNote();
        VerifyRequestOffsetParsing();
        VerifyPlanRelationWrite();
        VerifyPlanClearRelation();
        VerifyPlanLeaveUnion();
        VerifyRegistryRelationState();
        VerifyRelationFrames();
    }

    // ------------------------------------------------- 1. opcode → 原版 sub 映射 + 未实装台账

    private static void VerifyOpMappingAndNote()
    {
        Assert(CGuildE0Handler.DescribeRelationOp(229)!.Contains("FUN_1400491E0"),
            "op 229 → FUN_1400491E0（分发器 case 0xE5，读 pkt[0xe]/0x10/0x14）");
        Assert(CGuildE0Handler.DescribeRelationOp(230)!.Contains("FUN_1400496A0"),
            "op 230 → FUN_1400496A0（case 0xE6）");
        Assert(CGuildE0Handler.DescribeRelationOp(235)!.Contains("FUN_140049B20"),
            "op 235 → FUN_140049B20（case 0xEB）");

        foreach (int op in new[] { 2, 48, 49, 50, 51, 55, 56, 225, 226, 233, 234, 0 })
        {
            Assert(CGuildE0Handler.DescribeRelationOp(op) is null,
                $"非关系 op {op} 不得映射到关系写支（DescribeRelationOp 返回 null）");
        }

        // 已实装的三个 op 必须从 UnimplementedOpsNote 里消失（否则 WARN 会说谎）
        Assert(!CGuildE0Handler.UnimplementedOpsNote.ContainsKey(229), "台账已删除 op 229（旧键「case 227 内联：读 pkt[14]」= 同一条支）");
        Assert(!CGuildE0Handler.UnimplementedOpsNote.ContainsKey(230), "台账已删除 op 230");
        Assert(!CGuildE0Handler.UnimplementedOpsNote.ContainsKey(235), "台账已删除 op 235");
        // 其余点名条目保留
        foreach (int kept in new[] { 53, 80, 81, 233, 234 })
            Assert(CGuildE0Handler.UnimplementedOpsNote.ContainsKey(kept), $"台账保留未实装 op {kept}");
        // op 0 仍在案，但语义已订正：default 是纯 return（无 SQL 无回包），不再挂 FUN_1400491E0
        string zero = CGuildE0Handler.UnimplementedOpsNote[0];
        Assert(zero.Contains("default") && zero.Contains("return") && !zero.Contains("sub_1400491E0（UPDATE"),
            "台账 op 0 已订正为「default = return，无 SQL 无回包」，不再误挂 FUN_1400491E0");
    }

    // ------------------------------------------------- 2. 请求偏移解析

    private static void VerifyRequestOffsetParsing()
    {
        var num = RelationRequest(type: 2, numberA: 7, numberB: 8);
        Assert(num[0x06] == 1, "235 前置：pkt[6] 必须为 1 才走支（case 0xEB 的 if，:41823）");
        Assert(CGuildE0Handler.ReadByteAt(num, 0x0E) == 2, "关系类型取 pkt[0xe]（十进制 14 ⇒ 旧注「读 pkt[14]」）");
        Assert(CGuildE0Handler.ReadInt32At(num, 0x10) == 7, "公会 A 序号取 pkt[0x10]（4B 小端）");
        Assert(CGuildE0Handler.ReadInt32At(num, 0x14) == 8, "公会 B 序号取 pkt[0x14]");

        var txt = LeaveUnionRequest("LEADER", "MEMBER");
        Assert(CGuildE0Handler.ReadCStr(txt, 0x0D, 9) == "LEADER", "首领名取 pkt[0xd] 起 9B（= 内存记录 +0x11 的 G_Name）");
        Assert(CGuildE0Handler.ReadCStr(txt, 0x16, 9) == "MEMBER", "成员名取 pkt[0x16] 起 9B");
        Assert(CGuildE0Handler.ReadInt32At(txt, 0x16) != 0, "ReadInt32At: 名字槽也能按 4B 读（不特殊化）");

        Assert(CGuildE0Handler.ReadInt32At(new byte[0x13], 0x10) == 0, "ReadInt32At: 不足 4 字节 ⇒ 0（不抛）");
        Assert(CGuildE0Handler.ReadByteAt(new byte[5], 6) == 0, "ReadByteAt: 越界 ⇒ 0（不抛）");
        Assert(CGuildE0Handler.ReadCStr(txt, 0x16, 6) == "MEMBER", "ReadCStr: max 截断到 6 也拿到整名（NUL 恰在边界）");
    }

    // ------------------------------------------------- 3. op 229 计划

    private static void VerifyPlanRelationWrite()
    {
        var a = new GuildRecord { Name = "GUILD_A", Number = 7 };
        var b = new GuildRecord { Name = "GUILD_B", Number = 8 };

        // 双公会存在性先于门（:45719-45724）
        var p = CGuildE0Handler.PlanRelationWrite(null, b, 2, false, false, NoMembers);
        Assert(p.Result == 0 && p.Writes.Count == 0, "229: A 找不到 ⇒ 0，不产 SQL");
        Assert(CGuildE0Handler.PlanRelationWrite(a, null, 2, false, false, NoMembers).Result == 0,
            "229: B 找不到 ⇒ 0");

        // 门在 type 判定**之前**（:45725-45728 ⇒ 0x10 优先于「type 非法 ⇒ 0」）
        p = CGuildE0Handler.PlanRelationWrite(a, b, 2, true, false, NoMembers);
        Assert(p.Result == 0x10 && p.Writes.Count == 0, "229: A 在攻城名单 ⇒ 0x10 且不碰库（审计 B6）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, b, 2, false, true, NoMembers).Result == 0x10,
            "229: B 在攻城名单同样 ⇒ 0x10（双方各一道门）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, b, 3, true, true, NoMembers).Result == 0x10,
            "229: 判定顺序 —— type 非法但门命中 ⇒ 落 0x10（门在前，:45726 先于 :45729）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, b, 3, false, false, NoMembers).Result == 0,
            "229: type=3（既非 1 也非 2）⇒ 0（:45729-45732）");

        // type=2 宣战：两条互写 SQL + 两条内存迁移
        p = CGuildE0Handler.PlanRelationWrite(a, b, 2, false, false, NoMembers);
        Assert(p.Result == 1 && p.Allowed, "229 宣战: 前置全过 ⇒ result 1");
        Assert(p.Writes.Count == 2, "229 宣战: 两条 UPDATE（:45746 与 :45753）");
        Assert(p.Writes[0].Sql == "UPDATE Guild SET G_Rival=? WHERE Number=?"
               && Arg(p, 0, 0) == 7 && Arg(p, 0, 1) == 8,
            "229 宣战 SQL1: SET G_Rival=A(7) WHERE Number=B(8)（实参序 *puVar10,*puVar11）");
        Assert(p.Writes[1].Sql == "UPDATE Guild SET G_Rival=? WHERE Number=?"
               && Arg(p, 1, 0) == 8 && Arg(p, 1, 1) == 7,
            "229 宣战 SQL2: SET G_Rival=B(8) WHERE Number=A(7)（实参序对调）");
        Assert(p.MemoryUpdates.Count == 2 && p.MemoryUpdates[0] == (8, false, 7)
               && p.MemoryUpdates[1] == (7, false, 8),
            "229 宣战内存: B.Rival=A（:45752）后 A.Rival=B（:45758）");

        // 宣战四条前置
        Assert(CGuildE0Handler.PlanRelationWrite(new GuildRecord { Name = "A", Number = 7, Rival = 9 }, b, 2, false, false, NoMembers).Result == 0,
            "229 宣战: A 已有敌对 ⇒ 0（:45733）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, new GuildRecord { Name = "B", Number = 8, Rival = 9 }, 2, false, false, NoMembers).Result == 0,
            "229 宣战: B 已有敌对 ⇒ 0（:45736）");
        Assert(CGuildE0Handler.PlanRelationWrite(new GuildRecord { Name = "A", Number = 7, Union = 99 }, b, 2, false, false, NoMembers).Result == 0,
            "229 宣战: A 的 G_Union 指向他盟（非自身）⇒ 0（:45739）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, new GuildRecord { Name = "B", Number = 8, Union = 99 }, 2, false, false, NoMembers).Result == 0,
            "229 宣战: B 的 G_Union 指向他盟 ⇒ 0（:45742）");
        // 首领自指（G_Union == 自身 Number）不算"他盟成员"，原版放行
        Assert(CGuildE0Handler.PlanRelationWrite(new GuildRecord { Name = "A", Number = 7, Union = 7 }, b, 2, false, false, NoMembers).Result == 1,
            "229 宣战: A 的 G_Union 指向自身（自己是首领）⇒ 仍放行（:45739 的 != *puVar10 例外）");

        // type=1 结盟：先立首领自指，再让 A 指过去
        p = CGuildE0Handler.PlanRelationWrite(a, b, 1, false, false, NoMembers);
        Assert(p.Result == 1 && p.Writes.Count == 2, "229 结盟: result 1 + 两条 UPDATE（:45830 与 :45837）");
        Assert(p.Writes[0].Sql == "UPDATE Guild SET G_Union=? WHERE Number=?"
               && Arg(p, 0, 0) == 8 && Arg(p, 0, 1) == 8,
            "229 结盟 SQL1: SET G_Union=B WHERE Number=B（uVar6,uVar6 ⇒ 首领自指）");
        Assert(p.Writes[1].Sql == "UPDATE Guild SET G_Union=? WHERE Number=?"
               && Arg(p, 1, 0) == 8 && Arg(p, 1, 1) == 7,
            "229 结盟 SQL2: SET G_Union=B WHERE Number=A");
        Assert(p.MemoryUpdates[0] == (8, true, 8) && p.MemoryUpdates[1] == (7, true, 8),
            "229 结盟内存: B.Union=B（:45836）、A.Union=B（:45842）");

        Assert(CGuildE0Handler.PlanRelationWrite(new GuildRecord { Name = "A", Number = 7, Union = 8 }, b, 1, false, false, NoMembers).Result == 0,
            "229 结盟: A 已在联盟 ⇒ 0（:45786）");
        Assert(CGuildE0Handler.PlanRelationWrite(new GuildRecord { Name = "A", Number = 7, Rival = 9 }, b, 1, false, false, NoMembers).Result == 0,
            "229 结盟: A 有敌对 ⇒ 0（:45789）");

        // 满编判定只在 b.G_Union != 0 时生效（原版 :45794-45802 的扫描前置）
        var leaderB = new GuildRecord { Name = "B", Number = 8, Union = 8 };
        Assert(CGuildE0Handler.PlanRelationWrite(a, leaderB, 1, false, false, new[] { 1, 2, 3, 4 }).Result == 0,
            "229 结盟: 首领 B 已有 4 个其它成员 ⇒ 满编 return 0（:45825-45827 的 4 < 计数）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, leaderB, 1, false, false, new[] { 1, 2, 3 }).Result == 1,
            "229 结盟: 3 个其它成员 ⇒ 放行（加上 A 正好满编 5）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, leaderB, 1, false, false, new[] { 1, 2, 3, 4, 5 }).Result == 0,
            "229 结盟: 收集列表按原版上界截断后仍 ≥4 ⇒ 拒（不因多给一条而放行）");
        Assert(CGuildE0Handler.PlanRelationWrite(a, new GuildRecord { Name = "B", Number = 8, Union = 0 }, 1, false, false, new[] { 1, 2, 3, 4 }).Result == 1,
            "229 结盟: B.G_Union==0 ⇒ 原版根本不扫描（:45794 的 puVar4[1] != 0 条件）⇒ 成员数不参与拒");
    }

    // ------------------------------------------------- 4. op 230 计划

    private static void VerifyPlanClearRelation()
    {
        var self = new GuildRecord { Name = "GUILD_A", Number = 7, Union = 8, Rival = 9 };
        var leader = new GuildRecord { Name = "GUILD_B", Number = 8, Union = 8 };
        var rival = new GuildRecord { Name = "GUILD_C", Number = 9 };

        Assert(CGuildE0Handler.PlanClearRelation(null, 1, false, null, NoMembers).Result == 0,
            "230: self 找不到 ⇒ 0（:45912-45914）");

        // type=1 退盟
        Assert(CGuildE0Handler.PlanClearRelation(self, 1, true, leader, NoMembers).Result == 0x10,
            "230 退盟: 门命中 ⇒ 0x10 且不碰库（:45919-45922）");
        Assert(CGuildE0Handler.PlanClearRelation(new GuildRecord { Name = "L", Number = 8, Union = 8 }, 1, false, null, NoMembers).Result == 0,
            "230 退盟: 自己是首领（G_Union 指向自身）⇒ 0（:45925-45927）");
        Assert(CGuildE0Handler.PlanClearRelation(self, 1, false, null, NoMembers).Result == 0,
            "230 退盟: G_Union 指向的首领行不存在 ⇒ 0（:45929-45931）");
        Assert(CGuildE0Handler.PlanClearRelation(self, 1, false, new GuildRecord { Name = "B", Number = 8, Union = 0 }, NoMembers).Result == 0,
            "230 退盟: 首领 G_Union 已为 0 ⇒ 0（:45944-45946）");

        var p = CGuildE0Handler.PlanClearRelation(self, 1, false, leader, new[] { 7 });
        Assert(p.Result == 1 && p.Writes.Count == 1
               && p.Writes[0].Sql == "UPDATE Guild SET G_Union=0 WHERE Number IN (?,?)"
               && Arg(p, 0, 0) == 8 && Arg(p, 0, 1) == 7,
            "230 退盟 iVar12==2: 只剩首领+自己 ⇒ IN(首领 8, 另一成员 7)（:45965-45967）");
        Assert(p.MemoryUpdates.Count == 2 && p.MemoryUpdates[0] == (7, true, 0) && p.MemoryUpdates[1] == (8, true, 0),
            "230 退盟 IN: self.Union=0（:45972）+ 首领.Union=0（:45973）");

        p = CGuildE0Handler.PlanClearRelation(self, 1, false, leader, new[] { 7, 11 });
        Assert(p.Result == 1 && p.Writes[0].Sql == "UPDATE Guild SET G_Union=0 WHERE Number=?" && Arg(p, 0, 0) == 7,
            "230 退盟 别的分支: 联盟还有更多成员 ⇒ 只清自己那行 WHERE Number=self（:45997-45998）");
        Assert(p.MemoryUpdates.Count == 1 && p.MemoryUpdates[0] == (7, true, 0),
            "230 退盟 单行支: 只清 self.Union（:46003）");
        p = CGuildE0Handler.PlanClearRelation(self, 1, false, leader, NoMembers);
        Assert(p.Writes[0].Sql == "UPDATE Guild SET G_Union=0 WHERE Number=?",
            "230 退盟: 成员列表为空（iVar12==1，非 2）⇒ 也落单行支");

        // type=2 停战
        Assert(CGuildE0Handler.PlanClearRelation(self, 2, true, rival, NoMembers).Result == 0x10,
            "230 停战: 门命中 ⇒ 0x10（:46031-46034）");
        Assert(CGuildE0Handler.PlanClearRelation(self, 2, false, null, NoMembers).Result == 0,
            "230 停战: G_Rival 指向的对手行不存在 ⇒ 0（:46036-46039）");
        p = CGuildE0Handler.PlanClearRelation(self, 2, false, rival, NoMembers);
        Assert(p.Result == 1 && p.Writes.Count == 1
               && p.Writes[0].Sql == "UPDATE Guild SET G_Rival=0 WHERE Number IN (?,?)",
            "230 停战 SQL: UPDATE Guild SET G_Rival=0 WHERE Number IN (?,?)（:46044-46045 的形状）");
        Assert(Arg(p, 0, 0) == 7 && Arg(p, 0, 1) == 9,
            "230 停战实参: 原版只传 1 个实参、第二个 %d 是栈垃圾（取证事实）⇒ 本实现按内存语义补成 (self 7, rival 9)，有意漂移");
        Assert(p.MemoryUpdates.Count == 2 && p.MemoryUpdates[0] == (7, false, 0) && p.MemoryUpdates[1] == (9, false, 0),
            "230 停战内存: self.Rival=0（:46050）+ rival.Rival=0（:46051）");

        // 判定顺序与 229 相反：230 是**先按 type 分流**、门在支内（:45918/46028）
        Assert(CGuildE0Handler.PlanClearRelation(self, 3, true, null, NoMembers).Result == 0,
            "230: type=3 且门命中 ⇒ 落 0 而非 0x10（type 分流先于门，:46028-46030）");
    }

    // ------------------------------------------------- 5. op 235 计划

    private static void VerifyPlanLeaveUnion()
    {
        var member = new GuildRecord { Name = "MEMBER", Number = 7, Union = 8 };
        var leader = new GuildRecord { Name = "LEADER", Number = 8, Union = 8 };

        Assert(CGuildE0Handler.PlanLeaveUnion(null, leader, false, false, NoMembers).Result == 0,
            "235: 成员名找不到 ⇒ 0（:46113-46136）");
        Assert(CGuildE0Handler.PlanLeaveUnion(member, null, false, false, NoMembers).Result == 0,
            "235: 首领名找不到 ⇒ 0");
        Assert(CGuildE0Handler.PlanLeaveUnion(new GuildRecord { Name = "M", Number = 7, Union = 99 }, leader, false, false, NoMembers).Result == 0,
            "235: 成员 G_Union 不指向该首领 ⇒ 0（:46137）");
        Assert(CGuildE0Handler.PlanLeaveUnion(member, new GuildRecord { Name = "L", Number = 8, Union = 99 }, false, false, NoMembers).Result == 0,
            "235: 首领 G_Union 不指向自身 ⇒ 0（:46138）");

        // 前置在门之前（与 229 相反）：前置不成立时连门都不跑 ⇒ 落 0 不是 0x10
        Assert(CGuildE0Handler.PlanLeaveUnion(member, new GuildRecord { Name = "L", Number = 8, Union = 99 }, true, true, NoMembers).Result == 0,
            "235: 前置不成立 ⇒ 0，即使门会命中（前置 :46137 先于门 :46141）");
        Assert(CGuildE0Handler.PlanLeaveUnion(member, leader, true, false, NoMembers).Result == 0x10,
            "235: 成员在攻城名单 ⇒ 0x10（:46141-46144）");
        Assert(CGuildE0Handler.PlanLeaveUnion(member, leader, false, true, NoMembers).Result == 0x10,
            "235: 首领在攻城名单同样 ⇒ 0x10（双方各一道门，审计 B6）");

        var p = CGuildE0Handler.PlanLeaveUnion(member, leader, false, false, new[] { 7 });
        Assert(p.Result == 1 && p.Writes.Count == 1
               && p.Writes[0].Sql == "UPDATE Guild SET G_Union=0 WHERE Number IN (?,?)"
               && Arg(p, 0, 0) == 7 && Arg(p, 0, 1) == 8,
            "235 iVar3==2: 只有这一个成员 ⇒ IN(成员 7, 首领 8)（:46210 实参 uVar14,uVar10）");
        Assert(p.MemoryUpdates.Count == 2 && p.MemoryUpdates[0] == (7, true, 0) && p.MemoryUpdates[1] == (8, true, 0),
            "235 IN 支内存: 成员.Union=0（:46215）+ 首领.Union=0（:46216）");

        p = CGuildE0Handler.PlanLeaveUnion(member, leader, false, false, new[] { 7, 11 });
        Assert(p.Result == 1 && p.Writes[0].Sql == "UPDATE Guild SET G_Union=0 WHERE Number=?" && Arg(p, 0, 0) == 7,
            "235 单行支: 联盟还有别的成员 ⇒ 只清成员行 WHERE Number=成员（:46163）");
        Assert(p.MemoryUpdates.Count == 1 && p.MemoryUpdates[0] == (7, true, 0),
            "235 单行支内存: 只清成员.Union，首领继续自指（:46167）");
        p = CGuildE0Handler.PlanLeaveUnion(member, leader, false, false, NoMembers);
        Assert(p.Writes[0].Sql == "UPDATE Guild SET G_Union=0 WHERE Number=?",
            "235: 成员列表为空（iVar3==1，非 2）⇒ 也落单行支");
    }

    // ------------------------------------------------- 6. 内存表关系字段迁移

    private static void VerifyRegistryRelationState()
    {
        var reg = new GuildRegistry();
        var a = new GuildRecord { Name = "GA", Number = 7 };
        var b = new GuildRecord { Name = "GB", Number = 8, Union = 8 };   // 首领：G_Union 自指
        var c = new GuildRecord { Name = "GC", Number = 9, Union = 8 };
        var d = new GuildRecord { Name = "GD", Number = 10, Union = 8 };
        reg.AddGuild(a); reg.AddGuild(b); reg.AddGuild(c); reg.AddGuild(d);

        reg.SetRelation(7, false, 8);
        Assert(a.Rival == 8 && a.Union == 0, "GuildRegistry.SetRelation: 只写目标字段（Rival），不误伤 Union");
        reg.SetRelation(7, true, 8);
        Assert(a.Union == 8, "GuildRegistry.SetRelation: isUnion=true 写 G_Union");
        reg.SetRelation(7, true, 0);
        Assert(a.Union == 0 && a.Rival == 8, "GuildRegistry.SetRelation: 清零同一路径（退盟）");
        reg.SetRelation(12345, true, 1);
        Assert(reg.GuildCount == 4, "GuildRegistry.SetRelation: 表内没有该序号 ⇒ 空操作、不抛");

        // 原版向量扫描：收集 G_Union==leader 且排除首领自身
        var ms = reg.CollectUnionMembers(8);
        Assert(ms.Count == 2 && ms.Contains(9) && ms.Contains(10),
            "CollectUnionMembers: 只收 G_Union 指向 8 的行（此处 9/10）");
        Assert(!ms.Contains(8), "CollectUnionMembers: 排除首领自身（原版 local_1e8[0] 另记，条件 *p != leader）");
        Assert(!ms.Contains(7), "CollectUnionMembers: Union=0 的行不进列表");
        reg.SetRelation(7, true, 8);
        ms = reg.CollectUnionMembers(8);
        Assert(ms.Count == 3 && ms.Contains(7) && ms.Contains(9) && ms.Contains(10),
            "CollectUnionMembers: 7/9/10 三个成员都指向首领 8");
        Assert(reg.CollectUnionMembers(8, limit: 2).Count == 2, "CollectUnionMembers: limit 生效（原版 4 < 计数即停）");
        Assert(reg.CollectUnionMembers(99).Count == 0, "CollectUnionMembers: 无人指向该序号 ⇒ 空表");
        Assert(GuildRegistry.UnionScanLimit == 4, "联盟收集上界 = 4（其它成员）⇒ 首领 + 4 = 满编 5");

        // 满编传导：registry 截断后恰为上界 4 ⇒ 229 结盟必须落 return 0
        var reg2 = new GuildRegistry();
        var leader2 = new GuildRecord { Name = "L2", Number = 20, Union = 20 };
        reg2.AddGuild(leader2);
        for (int i = 0; i < 5; i++) reg2.AddGuild(new GuildRecord { Name = "M" + i, Number = 30 + i, Union = 20 });
        var full = reg2.CollectUnionMembers(20);
        Assert(full.Count == GuildRegistry.UnionScanLimit,
            "满编扫描: 实际 5 个成员也只收到上界 4（原版收集到第 4 个即 break，:45821）");
        Assert(CGuildE0Handler.PlanRelationWrite(new GuildRecord { Name = "NEW", Number = 99 }, leader2, 1, false, false, full).Result == 0,
            "满编传导: 截断后的 4 ⇒ PlanRelationWrite 落 0（:45825-45827）");

        reg.ClearRelations(8);
        Assert(a.Union == 0 && b.Union == 0 && c.Union == 0 && d.Union == 0,
            "GuildRegistry.ClearRelations: 指向 8 的联盟引用与 8 自身一起清（op49 删公会仍照此）");
    }

    // ------------------------------------------------- 7. 三张回帧

    private static void VerifyRelationFrames()
    {
        var req = RelationRequest(type: 2, numberA: 7, numberB: 8);

        var f = GuildFrames.BuildRelationWriteFrame(req, 1, "GUILD_A", "GUILD_B");
        Assert(f.Length == 48 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 48,
            "229 回帧: 定长 48B（case 0xE5 的 uVar22/local_87 = 0x30）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0xE5 && f[8] == 0xE0 && f[9] == 0x00,
            "229 回帧头: local_82 = 0xe0e500 ⇒ [7]=0xE5 · [8]=0xE0");
        Assert(f[10] == 1, "229 回帧: [10]=origin（local_7e，本服 1）");
        Assert(f[12] == req[0x0A] && f[13] == req[0x0B], "229 回帧: [12..13]=req[10..11]（uStack_7c）");
        Assert(f[14] == req[0x0C] && f[15] == req[0x0D], "229 回帧: [14..15]=req[0x0c..0x0d]（uStack_7a）");
        Assert(f[11] == 0 && f[18] == 0 && f[19] == 0, "229 回帧: [11]/[18]/[19] 原版未赋值 ⇒ 清零");
        Assert(f[16] == 1, "229 回帧: [16]=result（cStack_78）");
        Assert(f[17] == req[0x0E], "229 回帧: [17]=req[0xe] 关系类型（uStack_77）");
        Assert(f[20] == req[0x10] && f[23] == req[0x13], "229 回帧: [20..23]=req[0x10] 公会 A 序号回显");
        Assert(f[24] == req[0x14] && f[27] == req[0x17], "229 回帧: [24..27]=req[0x14] 公会 B 序号回显");
        Assert(f[28] == (byte)'G' && f[34] == (byte)'A', "229 回帧成功后: [28..36]=公会 A 名（记录 +0x11 起 9B，:41883-41888）");
        Assert(f[37] == (byte)'G' && f[43] == (byte)'B', "229 回帧成功后: [37..45]=公会 B 名（:41890-41891）");
        Assert(f[46] == 0 && f[47] == 0, "229 回帧: [46..47] 原版未赋值 ⇒ 清零");

        var f0 = GuildFrames.BuildRelationWriteFrame(req, 0x10);
        Assert(f0[16] == 0x10 && f0[28] == 0 && f0[37] == 0,
            "229 回帧（门拒 0x10）: result 原样进 [16]，失败路径不填名字（原版走 LAB_1400439b4）");
        Assert(GuildFrames.BuildRelationWriteFrame(req, 1, "A", "B", origin: false)[10] == 0,
            "229 回帧: origin=false ⇒ [10]=0（跨服广播别服那一支）");

        var g = GuildFrames.BuildClearRelationFrame(req, 1);
        Assert(g.Length == 28 && BinaryPrimitives.ReadInt32LittleEndian(g.AsSpan(1, 4)) == 28,
            "230 回帧: 定长 28B（case 0xE6 的 uVar16/local_b7 = 0x1c）");
        Assert(g[7] == 0xE6 && g[8] == 0xE0 && g[6] == 0x00, "230 回帧头: local_b2 = 0xe0e600 ⇒ [7]=0xE6");
        Assert(g[10] == 1 && g[16] == 1 && g[17] == req[0x0E], "230 回帧: [10]=origin · [16]=result · [17]=req[0xe]");
        Assert(g[12] == req[0x0A] && g[13] == req[0x0B] && g[14] == req[0x0C] && g[15] == req[0x0D],
            "230 回帧: [12..13]=req[10..11]（uStack_ac/ab）· [14..15]=req[0x0c..0x0d]（uStack_aa/cStack_a9）");
        Assert(g[20] == req[0x10] && g[21] == req[0x11] && g[22] == req[0x12] && g[23] == req[0x13],
            "230 回帧: [20..23]=req[0x10] 公会序号（uStack_a4..a1）");
        Assert(g[24] == req[0x14] && g[27] == req[0x17], "230 回帧: [24..27]=req[0x14] 回显（被调方不使用）");
        Assert(g[11] == 0 && g[18] == 0 && g[19] == 0, "230 回帧: 原版未赋值字节清零（不复制栈残留）");
        Assert(GuildFrames.BuildClearRelationFrame(req, 0x10)[16] == 0x10, "230 回帧: 门拒时 [16]=0x10（原版 else 支仍发帧）");

        var txt = LeaveUnionRequest("LEADER", "MEMBER");
        var h = GuildFrames.BuildLeaveUnionFrame(txt, 1);
        Assert(h.Length == 34 && BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(1, 4)) == 34,
            "235 回帧: 定长 34B（case 0xEB 的 uVar22/local_b7 = 0x22）");
        Assert(h[6] == 0x01 && h[7] == 0xEB && h[8] == 0xE0, "235 回帧头: local_b2 = 0xe0eb01 ⇒ [6]=0x01 · [7]=0xEB（三支里唯一 [6]≠0）");
        Assert(h[10] == 1 && h[11] == 0, "235 回帧: [10]=origin · [11]（uStack_ad）原版未赋值 ⇒ 清零");
        Assert(h[12] == txt[0x0A] && h[13] == txt[0x0B] && h[14] == txt[0x0C],
            "235 回帧: [12..13]=req[10..11] · [14]=req[0xc]（各 1 字节，不像 229/230 那样成对拷）");
        Assert(h[15] == 1, "235 回帧: [15]=result（cStack_a9，三支里 result 唯一不在 [16]）");
        Assert(h[16] == (byte)'L' && h[21] == (byte)'R' && h[22] == 0,
            "235 回帧: [16..24]=req[0x0d..0x15] 首领名 9B（按定长槽原样搬，含 NUL 之后的字节）");
        Assert(h[23] == txt[0x14] && h[24] == txt[0x15], "235 回帧: 首领名槽尾部 [23][24]=req[0x14][0x15]");
        Assert(h[25] == (byte)'M' && h[30] == (byte)'R' && h[31] == 0,
            "235 回帧: [25..32]=req[0x16..0x1d] 成员名 8B");
        Assert(h[32] == txt[0x1D] && h[33] == txt[0x1E], "235 回帧: [32][33]=req[0x1d][0x1e]（第 9 字节单列，local_97）");

        // 帧头自洽：SendFrameAsDevsAsync 会按 (head,sub,tag7) 重写 [6]/[7]/[8]/[9] 与 [1..4]，
        // 这里用同一个校验函数确认三张帧本来自洽（尤其 235 的 [6]=0x01 不是笔误）。
        ServerConnection.VerifyFrame(f, 0xE0, 0x00);
        ServerConnection.VerifyFrame(g, 0xE0, 0x00);
        ServerConnection.VerifyFrame(h, 0xE0, 0x01);
        Assert(h[6] == 0x01, "235 回帧的 sub 位是 0x01（原版常量 0xe0eb01）⇒ 发送时必须传 sub: 0x01");
    }

    // ------------------------------------------------- 台架工具

    private static readonly IReadOnlyList<int> NoMembers = Array.Empty<int>();

    /// <summary>
    /// op 229/230 请求骨架：<c>type@0x0e</c>、公会序号 <c>@0x10</c>/<c>@0x14</c>、回显位 <c>@0x0a..0x0d</c>。
    /// 注意 229/230 用**序号**、235 用**名字**，两套布局在 0x0d..0x17 上重叠 ⇒ 台架分开造两条帧，
    /// 这也正是原版同一 head 下不同 opcode 各自的载荷形状。
    /// </summary>
    private static byte[] RelationRequest(int type, int numberA, int numberB)
    {
        var req = new byte[0x18];
        req[0] = 0xC1;                       // GS→DS 加密帧的观测首字节（台架里只是占位）
        req[5] = 0x5F;
        req[6] = 0x01;                       // case 0xEB 的门（229/230 不看这一位，235 看）
        req[7] = 0xE5;                       // opcode（229；230 只换这一个字节）
        req[8] = 0xE0;
        req[0x0A] = 0x33; req[0x0B] = 0x44; req[0x0C] = 0x55; req[0x0D] = 0x66;   // 进回帧 [12..15]
        req[0x0E] = (byte)type;
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(0x10, 4), numberA);
        BinaryPrimitives.WriteInt32LittleEndian(req.AsSpan(0x14, 4), numberB);
        return req;
    }

    /// <summary>op 235 请求骨架：<c>[6]=1</c>、首领名 9B 槽 <c>@0x0d</c>、成员名 9B 槽 <c>@0x16</c>。</summary>
    private static byte[] LeaveUnionRequest(string leaderName, string memberName)
    {
        var req = new byte[0x1F];
        req[0] = 0xC1; req[5] = 0x5F;
        req[6] = 0x01;                       // case 0xEB 的门：pkt[6] 必须为 1
        req[7] = 0xEB; req[8] = 0xE0;
        req[0x0A] = 0x33; req[0x0B] = 0x44; req[0x0C] = 0x55;   // 进回帧 [12..14]
        PutName(req, 0x0D, leaderName);      // 9B 槽：0x0d..0x15
        PutName(req, 0x16, memberName);      // 9B 槽：0x16..0x1e
        req[0x14] = 0xAA; req[0x15] = 0xBB;  // 首领名槽尾部（NUL 之后）的可辨回显位
        req[0x1C] = 0x00; req[0x1D] = 0x88; req[0x1E] = 0x99;   // 成员名 NUL + 尾部回显位
        return req;
    }

    private static void PutName(byte[] dst, int off, string name)
    {
        byte[] raw = Encoding.ASCII.GetBytes(name);
        Array.Copy(raw, 0, dst, off, Math.Min(raw.Length, 8));   // 9B 槽留尾字节给 NUL
    }

    private static int Arg(CGuildE0Handler.RelationPlan p, int stmt, int arg)
        => Convert.ToInt32(p.Writes[stmt].Args[arg]!);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchL self test failed: " + message);
        }
    }
}
