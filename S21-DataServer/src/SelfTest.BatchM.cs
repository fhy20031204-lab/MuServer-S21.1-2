using System.Buffers.Binary;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批M 台架（2026-10-23 刀）：0x07 取号失败方向（审计 12 §一 A2）+ ItemDropLimit 的
/// 容器语义 / 周清零重试 / 闸门建行判据（审计《DataServer_源码对照审计_2026-10-20》§三 P3-3/P3-4/P3-5、
/// 审计 12 §四 D2 与 §五 V3/V5）。
/// <para>全程**无 DB**：只钉住从两侧抽出来的 <c>internal static</c> 纯决策函数与 XML 折叠，
/// 不碰 ODBC。原表 <c>SelfTest.VerifyItemDropLimit</c> 的既有断言（含
/// 「同日第二次 <c>TakeDueRules</c> ⇒ 0」的认领语义）保持不变。</para>
/// </summary>
internal static class SelfTestBatchM
{
    public static void Run()
    {
        VerifySerialTakenDecision();
        VerifyPetRowDecision();
        VerifyNoRowFrameShape();
        VerifyDuplicateDropTypeFirstWins();
        VerifyOneResetUpdatePerDropType();
        VerifyResetRetryDecision();
        VerifyGateBranchDecisions();
    }

    /// <summary>
    /// A2：原版 <c>FUN_140022d60</c> 的 <c>if (cVar2 != '\0' &amp;&amp; SQLFetch != 100)</c> 门
    /// （<c>ds_all_functions.c:24002-24005</c>）——只有取到行才写 <c>*param_3</c>。
    /// 我方等价物 = <see cref="CItemSerialHandler.TryTakeSerial"/>：null/DBNull ⇒ false 且 serial 保持 0。
    /// </summary>
    private static void VerifySerialTakenDecision()
    {
        Assert(!CItemSerialHandler.TryTakeSerial(null, out long nullSerial) && nullSerial == 0,
            "A2: scalar=null ⇒ 未取到号、serial 保持 0（原版 param_3 不写）");
        Assert(!CItemSerialHandler.TryTakeSerial(DBNull.Value, out long dbNullSerial) && dbNullSerial == 0,
            "A2: scalar=DBNull ⇒ 未取到号、serial 保持 0");

        // SP 真返回了 0：取到行 ⇒ taken=true（这与「无行」必须是两个不同的日志/决策面）。
        Assert(CItemSerialHandler.TryTakeSerial(0L, out long zeroSerial) && zeroSerial == 0,
            "A2: 值就是 0 ⇒ 取到号（taken=true），与「无行」区分开");
        Assert(CItemSerialHandler.TryTakeSerial(0, out long zeroInt) && zeroInt == 0,
            "A2: 装箱 int 0 同样算取到号");
        Assert(CItemSerialHandler.TryTakeSerial(1234567890123L, out long real) && real == 1234567890123L,
            "A2: 正常号原样取回");
        Assert(CItemSerialHandler.TryTakeSerial(4242, out long widened) && widened == 4242L,
            "A2: int ⇒ long 加宽不丢值");

        // P3-5 选项 b 的策略支不动：只有「DB 抛异常」才回拦截帧。
        Assert(!CItemSerialHandler.ShouldBlockOnDbFailure(null),
            "P3-5: 没有异常 ⇒ 不回拦截帧");
        Assert(CItemSerialHandler.ShouldBlockOnDbFailure(new InvalidOperationException("db down")),
            "P3-5: DB 异常 ⇒ 回 [78]=1（已登记的有意偏离）");
    }

    /// <summary>
    /// A2 修法本体：宠物补行必须跟「取到号」绑定
    /// （原版 <c>SELECT ItemSerial … / INSERT INTO T_PetItem_Info …</c> 整段在取号支内，<c>:24008-24019</c>）。
    /// </summary>
    private static void VerifyPetRowDecision()
    {
        int[] petTypes = [6660, 6661, 10487, 10488, 10489, 10490, 10496];
        foreach (int index in petTypes)
        {
            Assert(CItemSerialHandler.IsPetSerialType(index), $"A2: index={index} 是宠物类（原版 param_2 门）");
            Assert(CItemSerialHandler.ShouldCreatePetRow(index, serialTaken: true),
                $"A2: index={index} 且取到号 ⇒ 落 T_PetItem_Info");
            Assert(!CItemSerialHandler.ShouldCreatePetRow(index, serialTaken: false),
                $"A2: index={index} 但没取到号 ⇒ 绝不落 0 号行（旧缺陷点）");
        }

        // 门边界：6662 落在 `1 < param_2 - 0x1a04U` 之外、10491 落在 `3 < param_2 - 0x28f7U` 之外。
        Assert(!CItemSerialHandler.IsPetSerialType(6662) && !CItemSerialHandler.IsPetSerialType(10491),
            "A2: 6662/10491 不是宠物类（不额外加码）");
        Assert(!CItemSerialHandler.ShouldCreatePetRow(0, serialTaken: false) &&
               !CItemSerialHandler.ShouldCreatePetRow(400, serialTaken: true),
            "A2: 非宠物类一律不落宠物行（与取号成败无关）");
    }

    /// <summary>
    /// 回帧形态不变：无行时原版调用点 <c>n10</c> 预置 0 后**仍无条件回写** ⇒
    /// 我方继续发正常 80B 帧、<c>[36..39]=0</c>、<c>[78]=0</c>（不拦截、不改协议）。
    /// </summary>
    private static void VerifyNoRowFrameShape()
    {
        var req = new byte[80];
        BinaryPrimitives.WriteUInt16LittleEndian(req.AsSpan(36, 2), 6660);
        req[74] = 10;

        byte[] frame = CItemSerialHandler.BuildFrame(req, 0, blocked: false);
        Assert(frame.Length == CItemSerialHandler.FrameSize && frame[0] == 0x38 && frame[8] == 0x07,
            "A2: 无行仍回 80B / 0x07 帧（原版 n10 预置 0 的形态）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(36, 4)) == 0, "A2: 无行 ⇒ [36..39]=0");
        Assert(frame[78] == 0, "A2: 无行不是拦截态 ⇒ [78]=0");

        byte[] blockedFrame = CItemSerialHandler.BuildFrame(req, 0, blocked: true);
        Assert(blockedFrame[78] == 1 && blockedFrame[36] == 0 && blockedFrame[37] == 0,
            "P3-5: DB 异常支仍回 [78]=1 且 [40..41]=Index（本轮未动）");
        Assert(blockedFrame[40] == req[36] && blockedFrame[41] == req[37],
            "P3-5: 拦截帧的 [40..41] 仍是 Index 低字节");
    }

    /// <summary>
    /// P3-4 容器语义：<c>std::map&lt;DropType,…&gt;</c> 的 <b>first-wins</b>
    /// （<c>ds_all_functions.c:51288-51301</c> 的 lower_bound + 「键相等就不分配节点」，
    /// 新 ItemList 的临时 vector 在 <c>:51332</c> 被直接析构 ⇒ 不合并、不覆盖）。
    /// </summary>
    private static void VerifyDuplicateDropTypeFirstWins()
    {
        // 7 条 ItemList 全用 DropType=10（「一天一条」的现实配法），DayOfWeek 1..7、Index 互不相同。
        var xml = new System.Text.StringBuilder("<ItemDropLimit Enabled=\"1\">");
        for (int day = 1; day <= 7; day++)
        {
            xml.Append($"<ItemList DayOfWeek=\"{day}\" DropType=\"10\">" +
                       $"<Item Index=\"{7000 + day}\" Level=\"-1\" IsLuck=\"-1\" IsSkill=\"-1\" " +
                       $"IsSetItem=\"-1\" IsExeItem=\"-1\" IsSocket=\"-1\" MaxDrop=\"5\" Name=\"D{day}\" />" +
                       "</ItemList>");
        }
        xml.Append("</ItemDropLimit>");

        ItemDropLimitTable table = ItemDropLimitTable.Parse(xml.ToString());
        Assert(table.LoadError is null, "P3-4: 折叠解析无错");
        Assert(table.RuleCount == 1, $"P3-4: 7 条同 DropType ⇒ 只有 1 个节点（实得 {table.RuleCount}）");
        Assert(table.EntryCount == 1, $"P3-4: 后 6 条整条丢弃 ⇒ 条目数 1（实得 {table.EntryCount}）");

        var any = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        Assert(table.Match(10, 7001, 0, false, false, false, false, any) is not null,
            "P3-4: DayOfWeek=1 那条（XML 里最先出现）生效");
        for (int day = 2; day <= 7; day++)
        {
            Assert(table.Match(10, 7000 + day, 0, false, false, false, false, any) is null,
                $"P3-4: 第 {day} 条同键 ItemList 被丢弃 ⇒ 它的 Index 不参与匹配（不是合并）");
        }
        Assert(table.Rules.First().DayOfWeek == 1, "P3-4: 保留的节点带着**第一条**的 DayOfWeek ⇒ 非 last-wins");

        // 纯函数面：折叠次序 = 首次出现 + 键升序输出（原版中序遍历）。
        var candidates = new[]
        {
            Rule(dropType: 20, day: 7, index: 1),
            Rule(dropType: 10, day: 3, index: 2),
            Rule(dropType: 20, day: 1, index: 3),   // 同键 ⇒ 丢
            Rule(dropType: 10, day: 5, index: 4),   // 同键 ⇒ 丢
            Rule(dropType: 5, day: 2, index: 5),
        };
        var folded = ItemDropLimitTable.FoldRulesFirstWins(candidates).ToList();
        Assert(folded.Count == 3, "P3-4: 折叠后 3 个 DropType");
        Assert(folded[0].Key == 5 && folded[1].Key == 10 && folded[2].Key == 20,
            "P3-4: 输出按 DropType 升序（等价原版 map 中序遍历）");
        Assert(folded[1].Value.Items[0].Index == 2 && folded[2].Value.Items[0].Index == 1,
            "P3-4: 每个键留的是**首次出现**的那条");
        Assert(folded[1].Value.DayOfWeek == 3 && folded[2].Value.DayOfWeek == 7,
            "P3-4: DayOfWeek 也随整条节点一起 first-wins");
        Assert(ItemDropLimitTable.ShouldDiscardDuplicateRule(true) &&
               !ItemDropLimitTable.ShouldDiscardDuplicateRule(false),
            "P3-4: 判据 = 键已存在则丢弃");
    }

    /// <summary>
    /// P3-4 的可观察后果：清零块按节点走 ⇒ 一个 DropType 一天只发一条 UPDATE。
    /// 旧实现（List + 遍历全部 rule）在 7 条同 DropType 时会把同一计数器一天清 7 次 ⇒ 限流形同虚设。
    /// </summary>
    private static void VerifyOneResetUpdatePerDropType()
    {
        const string xml = """
            <ItemDropLimit Enabled="1">
              <ItemList DayOfWeek="4" DropType="10"><Item Index="1" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5"/></ItemList>
              <ItemList DayOfWeek="4" DropType="10"><Item Index="2" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5"/></ItemList>
              <ItemList DayOfWeek="4" DropType="10"><Item Index="3" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5"/></ItemList>
              <ItemList DayOfWeek="4" DropType="3"><Item Index="4" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5"/></ItemList>
              <ItemList DayOfWeek="4" DropType="7"><Item Index="5" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5"/></ItemList>
              <ItemList DayOfWeek="6" DropType="9"><Item Index="6" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5"/></ItemList>
            </ItemDropLimit>
            """;
        ItemDropLimitTable table = ItemDropLimitTable.Parse(xml);
        Assert(table.RuleCount == 4, "P3-4: 6 条 ItemList / 4 个 DropType ⇒ 4 节点");

        var wed = new DateTime(2026, 10, 21, 10, 0, 0);   // 周三 ⇒ tm_wday+1 = 4
        List<ItemDropRule> due = table.TakeDueRules(wed);
        Assert(due.Count == 3, $"P3-4: 周三到期的 DropType 只有 3 个节点（实得 {due.Count}）");
        Assert(due[0].DropType == 3 && due[1].DropType == 7 && due[2].DropType == 10,
            "P3-4: 清零按 DropType 升序逐节点各一条 UPDATE");
        Assert(due.All(r => r.ResetDone), "D2: 认领后标志置位（同一轮不被重复领取）");
        Assert(table.TakeDueRules(wed).Count == 0, "D2: 同日第二次 ⇒ 全部已认领，不再清");

        // DropType=9 那条 DayOfWeek=6：周五（tm_wday+1=6）才到期；周六谁都不对 ⇒ 全部标志清回 0（原版 node[6]=0）。
        var fri = new DateTime(2026, 10, 23, 10, 0, 0);   // 周五
        var sat = new DateTime(2026, 10, 24, 10, 0, 0);   // 周六 ⇒ tm_wday+1 = 7，本表无 DayOfWeek=7
        Assert(table.TakeDueRules(sat).Count == 0, "V5: 周六无匹配星期 ⇒ 一条都不清");
        Assert(table.TakeDueRules(wed).Count == 3, "D2: 非本日把已认领标志清回 0 ⇒ 周三可再次领取（原版 node[6]=0 支）");
        Assert(table.TakeDueRules(fri).Count == 1, "V5: 周五 ⇒ 只有 DayOfWeek=6 的 DropType 9 到期（tm_wday+1 映射）");
    }

    /// <summary>
    /// D2：清零 SQL 瞬时失败 ⇒ 标志必须回滚为未清，下一个 10s tick 重新领到这条。
    /// 台架无 DB，钉的是 <see cref="ItemDropLimitTable.ShouldKeepResetDone"/> 这条收口决策
    /// （<c>ResetDueAsync</c> 把 <c>rule.ResetDone = ShouldKeepResetDone(ok)</c> 作为唯一写点）。
    /// </summary>
    private static void VerifyResetRetryDecision()
    {
        Assert(!ItemDropLimitTable.ShouldKeepResetDone(updateSucceeded: false),
            "D2: UPDATE 失败 ⇒ 标志不保留（原版无条件置 1，这是登记的有意偏离）");
        Assert(ItemDropLimitTable.ShouldKeepResetDone(updateSucceeded: true),
            "D2: UPDATE 成功 ⇒ 标志置位");
        Assert(ItemDropLimitTable.IsDueForReset(false) && !ItemDropLimitTable.IsDueForReset(true),
            "D2: 到期判据 = 未清成功（原版 ds_all_functions.c:21362 的 node[6] != 1）");

        ItemDropLimitTable table = ItemDropLimitTable.Parse("""
            <ItemDropLimit Enabled="1">
              <ItemList DayOfWeek="4" DropType="10"><Item Index="7122" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="5"/></ItemList>
            </ItemDropLimit>
            """);
        var wed = new DateTime(2026, 10, 21, 10, 0, 0);
        ItemDropRule rule = table.Rules.First();

        Assert(table.TakeDueRules(wed).Count == 1, "D2: 首个 tick 领到 1 条");
        rule.ResetDone = ItemDropLimitTable.ShouldKeepResetDone(false);      // 模拟 UPDATE 抛异常
        Assert(!rule.ResetDone, "D2: 失败后标志已回滚为未清");
        Assert(table.TakeDueRules(wed).Count == 1, "D2: 下一个 tick 仍能领到（整周不再丢失）");

        rule.ResetDone = ItemDropLimitTable.ShouldKeepResetDone(true);       // 模拟重试成功
        Assert(rule.ResetDone, "D2: 成功后标志置位");
        Assert(table.TakeDueRules(wed).Count == 0, "D2: 成功后同日不再清（幂等，不会重复给量）");

        // 原版只在「非本日」把 node[6] 清回 0（ds_all_functions.c:21374）⇒
        // 必须经过一个不对日的星期，下周同日才会再次到期（时钟直接前跳整周 ⇒ 该周不再清，与原版同形）。
        Assert(table.TakeDueRules(wed.AddDays(1)).Count == 0, "D2: 周四与该节点不对日 ⇒ 不发 UPDATE");
        Assert(!rule.ResetDone, "D2: 非本日 ⇒ 标志清回未清（原版 node[6]=0 支）");
        Assert(table.TakeDueRules(wed.AddDays(7)).Count == 1,
            "D2: 跨过一次非本日 ⇒ 下周三再次到期");
    }

    /// <summary>V3（P3-3）与 V5：闸门两支纯判据。</summary>
    private static void VerifyGateBranchDecisions()
    {
        // V3：SELECT 失败与「无行」共用 INSERT DropCount=1 支（ds_all_functions.c:51482-51490）。
        Assert(ItemDropLimitTable.FallsIntoFirstCountBranch(selectFailed: true, hasRow: false),
            "V3: SELECT 抛异常 ⇒ 走建行支（旧缺陷：直接 return false 不建行）");
        Assert(ItemDropLimitTable.FallsIntoFirstCountBranch(selectFailed: true, hasRow: true),
            "V3: 原版 || 短路，ExecQuery 失败时不看 SQLFetch ⇒ 仍走建行支");
        Assert(ItemDropLimitTable.FallsIntoFirstCountBranch(selectFailed: false, hasRow: false),
            "V3: 无行 ⇒ 建行支（首次计数=1）");
        Assert(!ItemDropLimitTable.FallsIntoFirstCountBranch(selectFailed: false, hasRow: true),
            "V3: 取到计数 ⇒ 走比较/自增支");

        // V5：MaxDrop<1 一律拦、MaxDrop==DropCount 也拦（`:51471` 与 `:51513`）。
        Assert(ItemDropLimitTable.IsHardBlock(0) && ItemDropLimitTable.IsHardBlock(-1),
            "V5: MaxDrop=0/-1 ⇒ 硬拦，连 SELECT 都不发");
        Assert(!ItemDropLimitTable.IsHardBlock(1), "V5: MaxDrop=1 不硬拦（首次放行、第二次起拦）");
        Assert(!ItemDropLimitTable.AllowsDropAndIncrements(5, 5),
            "V5: MaxDrop == DropCount ⇒ 拦（<=）");
        Assert(ItemDropLimitTable.AllowsDropAndIncrements(5, 4), "V5: MaxDrop > DropCount ⇒ 放行并 +1");

        // 表内 MaxDrop=0 的记录仍在（V5 的「命中但拦」前提）。
        ItemDropLimitTable table = ItemDropLimitTable.Parse("""
            <ItemDropLimit Enabled="1">
              <ItemList DayOfWeek="4" DropType="10"><Item Index="9000" Level="-1" IsLuck="-1" IsSkill="-1" IsSetItem="-1" IsExeItem="-1" IsSocket="-1" MaxDrop="0"/></ItemList>
            </ItemDropLimit>
            """);
        var all = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        ItemDropEntry? e = table.Match(10, 9000, 0, false, false, false, false, all);
        Assert(e is not null && ItemDropLimitTable.IsHardBlock(e.MaxDrop),
            "V5: MaxDrop=0 记录仍在且命中即拦（与 SELECT 无关）");
        Assert(table.Match(10, 9001, 0, false, false, false, false, all) is null,
            "V5: 未登记 Index ⇒ Match=null ⇒ 放行");
    }

    private static ItemDropRule Rule(int dropType, int day, int index)
    {
        var rule = new ItemDropRule { DropType = dropType, DayOfWeek = day };
        rule.Items.Add(new ItemDropEntry
        {
            Index = index,
            Level = -1,
            IsLuck = -1,
            IsSkill = -1,
            IsSetItem = -1,
            IsExeItem = -1,
            IsSocket = -1,
            MaxDrop = 5,
        });
        return rule;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("BatchM self test failed: " + message);
        }
    }
}
