using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// GM 命令族 —— 已实装命令的 handler。
///
/// <para><b>★ 门序照抄原则</b>：每个 handler 的判定顺序、判定条件、回帧编号、
/// 成功时<b>是否回帧</b>，都按原版伪码逐条复刻；本仓缺模型的部分
/// （墨冥背包、封禁表回写、背包整体同步）<b>如实留桩并登记</b>，不臆造。</para>
///
/// <para><b>★ 成功时是否回帧（原版逐条取证，本类照抄）</b>：</para>
/// <list type="bullet">
/// <item><b>回帧</b>：Money（成功无回帧，只有 79/80 两条错误回帧）、PKClear（78）、
/// ClearInvent（521）/ ClearExtInvent（525）/ ClearMuunInvent（648）、
/// Setlvl（536，且目标另有 535）、SetMasterlvl（542，目标另有 541）、
/// PkSet（530）、BlockChat（612）/ UnBlockChat（615）。</item>
/// <item><b>不回帧</b>：SetMoney、SetRuud、Kick、Disconnect、Money 的成功路径。</item>
/// </list>
///
/// <para><b>★ 已知原版偏差（照抄，不修）</b>：
/// <see cref="GmCommandProtocol.Tag.PkSet"/> 的成功回帧回显的是<b>发起者</b>的 PK 等级
/// （原版 <c>sub_14031D8A0</c> 读 <c>a2+344</c>），而实际被改的是<b>目标</b>的 PK 等级。</para>
/// </summary>
internal static class GmCommandHandlers
{
    /// <summary>钱与 RUUD 的上限 —— 原版两处都是 <c>2000000000</c>。</summary>
    public const long MoneyCap = 2_000_000_000L;

    /// <summary>主背包起始槽 —— 原版清包循环 <c>for (i = 12; i &lt; 76; ++i)</c>。</summary>
    public const int MainInventoryFirstSlot = 12;

    /// <summary>主背包结束槽（不含）—— 同上。</summary>
    public const int MainInventoryEndSlot = 76;

    /// <summary>扩展背包起始槽 —— 原版清包循环从 <c>i = 76</c> 起。</summary>
    public const int ExtInventoryFirstSlot = 76;

    /// <summary>扩展背包每页槽数 —— 原版 <c>n140 = 76 + 32 * 扩展页数</c>。</summary>
    public const int ExtInventoryPageSlots = 32;

    /// <summary>墨冥背包槽数 —— 原版清包循环 <c>for (i = 3; i &lt; 103; ++i)</c>。</summary>
    public const int MuunInventorySlots = 100;

    /// <summary>墨冥背包起始槽 —— 原版从 <c>i = 3</c> 起（前 3 槽是特殊位）。</summary>
    public const int MuunInventoryFirstSlot = 3;

    /// <summary>禁言名单条目数 —— 原版 <c>obj+4000</c> 起 100 条 × 12B。</summary>
    public const int BlockedChatListCapacity = 100;

    /// <summary>禁言名单条目长度 —— 原版 12B（11B 名字 + 1B 占用标志）。</summary>
    public const int BlockedChatEntrySize = 12;

    /// <summary>
    /// 禁言名单影子区起点 —— 原生 <c>obj+4000</c> 是**指向 100 条 × 12B 堆块**的指针；
    /// 我方扁平影子数组无指针间接，且 +4000..+5200 与多个已建模字段重叠 ⇒
    /// 数据落在合成区 <see cref="GameObjectProperties.GmBlockedChatShadowOffset"/>（6000..7200）。
    /// </summary>
    /// <remarks>
    /// ★★ <b>原版有「两套禁言名单」，本命令只碰其中一套</b>（取证，见实装档 §五挂账 14）：
    /// <list type="bullet">
    /// <item><b>本命令（GM <c>/blockchat</c>，原版 <c>sub_14031C0E0</c>）</b>：
    /// <c>obj+4000</c> 指针指向 <b>100 条 × 12B</b>，条目布局 = <c>char name[11] + byte used</c>，
    /// 名字比对用 <c>j_strcmp</c>（<b>大小写敏感</b>），找 <c>used != 1</c> 的第一条填入。</item>
    /// <item><b>客户端 CG 子系统</b>（原版 <c>sub_1402CEA40</c> 注册 / <c>sub_1402CEC70</c> 删除）：
    /// <c>obj+4056</c> 是<b>指针</b>，指向 <b>20 条 × 13B</b>，条目布局 =
    /// <c>byte used + byte index + char name[11]</c>，名字比对用 <c>stricmp</c>（<b>不区分大小写</b>），
    /// 并且额外有 <b>DS 持久化帧</b>（<c>GDReqSaveNewBlockChat</c> / <c>GDReqBlockChatDeleteUser</c>）
    /// 与 <b>GC 列表帧</b>（<c>sub_1402CED80</c>，模式 0/1/2）。</item>
    /// </list>
    /// ⇒ 两套名单<b>不共享</b>：GM 命令写入的名单<b>不被</b>客户端 CG 子系统读取。
    /// 本实现<b>照抄原版</b>只写 GM 名单，客户端 CG 那条腿（持久化 + GC 列表帧）在
    /// <c>GameServerHost.ChatDataServer</c> 单独承载（合成区 7300..7560）。
    /// </remarks>
    public const int BlockedChatListOffset = GameObjectProperties.GmBlockedChatShadowOffset;

    /// <summary>
    /// 分派入口 —— 按 tag 落到具体 handler。
    /// </summary>
    /// <param name="context">分派上下文。</param>
    /// <param name="spec">命令登记项。</param>
    /// <param name="args">参数串（命令词之后的部分）。</param>
    public static GmCommandProtocol.GmDispatchResult Execute(
        GmCommandContext context,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(spec);

        return spec.Tag switch
        {
            GmCommandProtocol.Tag.GmPost or GmCommandProtocol.Tag.Notice or GmCommandProtocol.Tag.GmGlobalPost
                => Announcement(context, spec, args),
            GmCommandProtocol.Tag.SetMoney => SetMoney(context, spec, args),
            GmCommandProtocol.Tag.SetRuud => SetRuud(context, spec, args),
            GmCommandProtocol.Tag.SetLevel => SetLevel(context, spec, args),
            GmCommandProtocol.Tag.SetMasterLevel => SetMasterLevel(context, spec, args),
            GmCommandProtocol.Tag.PkSet => PkSet(context, spec, args),
            GmCommandProtocol.Tag.PkClear => PkClear(context, spec, args),
            GmCommandProtocol.Tag.BlockChat => BlockChat(context, spec, args),
            GmCommandProtocol.Tag.UnBlockChat => UnBlockChat(context, spec, args),
            GmCommandProtocol.Tag.ClearInvent => ClearInvent(context, spec, args),
            GmCommandProtocol.Tag.ClearExtInvent => ClearExtInvent(context, spec, args),
            GmCommandProtocol.Tag.ClearMuunInvent => ClearMuunInvent(context, spec, args),
            GmCommandProtocol.Tag.Money => Money(context, spec, args),
            GmCommandProtocol.Tag.Kick => Kick(context, spec, args),
            GmCommandProtocol.Tag.Disconnect => Disconnect(context, spec, args),
            _ => new GmCommandProtocol.GmDispatchResult(
                GmCommandProtocol.GmOutcome.NotImplemented, spec.Tag, spec.Word, "无 handler"),
        };
    }

    private static GmCommandProtocol.GmDispatchResult Announcement(GmCommandContext context,
        GmCommandProtocol.GmCommandSpec spec, string text)
    {
        bool applied = text.Length != 0 && context.SendAnnouncement?.Invoke(spec.Tag, context.IssuerName, text) == true;
        return new(applied ? GmCommandProtocol.GmOutcome.Applied : GmCommandProtocol.GmOutcome.NotModeled,
            spec.Tag, spec.Word, applied ? "announcement queued" : "announcement unavailable");
    }

    // ================================================================
    //  /setmoney —— 原版 sub_1403217A0
    // ================================================================
    //  if ( dword_1444D6D5C )                       ← CommandSetMoneySwitch
    //  {
    //    if ( !sub_14035F280(a1, a2, dword_1444D6D60) ) { 回 110; return; }
    //    名字 = 第 0 段(≤10) ; 目标 = 扫对象表按 obj+142 找
    //    if ( !目标 ) { 回 111; return; }
    //    金额 = atoi(第 1 段)
    //    if ( 金额 < 0 ) { 回 112; return; }
    //    if ( 金额 ) { 钱 = min(钱 + 金额, 2000000000); }    ← ★ 金额 0 ⇒ 不变
    //    sub_14041FAD0(目标);                                  ← 重算
    //    日志 "[CommandSetMoney][%s][%s] - (Name: %s, Money: %d)"
    //  }
    //  ★ 成功路径**不回帧**（原版只记日志）。

    private static GmCommandProtocol.GmDispatchResult SetMoney(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        string targetName = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (targetName.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.SetMoneyTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, "目标角色名为空");
        }

        GmCommandContext.GmCommandTarget? target = ctx.FindTarget(targetName);
        if (target is null)
        {
            ctx.ReplyToIssuer(GmMessageId.SetMoneyTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, $"找不到目标 {targetName}");
        }

        int amount = GmCommandProtocol.ParseTokenInt(args, 1);
        if (amount < 0)
        {
            ctx.ReplyToIssuer(GmMessageId.SetMoneyBadArgument);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"金额非法 {amount}");
        }

        if (amount != 0)
        {
            long money = ReadMoney(target.Session) + amount;
            if (money >= MoneyCap)
            {
                money = MoneyCap;
            }

            WriteMoney(target.Session, target.Object, money);
        }

        Recalculate(target.Session, target.Object);

        ctx.Write(
            $"[CommandSetMoney][{ctx.IssuerAccount}][{ctx.IssuerName}] - (Name: {targetName}, " +
            $"Money: {amount})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"已加 {amount} 金币给 {targetName}");
    }

    // ================================================================
    //  /setruud —— 原版 sub_140324630
    // ================================================================
    //  if ( dword_1444D6F88 )                       ← CommandSetRuudSwitch
    //  {
    //    if ( !GM(level) ) { 回 761; return; }
    //    名字 = 第 0 段 ; 目标查找 ; if (!目标) { 回 762; return; }
    //    金额 = atoi(第 1 段) ; if ( 金额 < 1 ) { 回 763; return; }
    //    RUUD = min(RUUD + 金额, 2000000000)
    //    发 16B 帧给**目标**（C1 10 D0 F1 <i32 变更后总额> <i32 本次请求额> 01 + 3B 零尾）
    //    sub_140438AF0(目标)                     ← ★ 2026-10-28 展开取证：不是「存档」，是把 56B 记录
    //       （+0=56 · +4=28 · +5=0xF9 · +6..9=0x00EA0000 · +10..20=账号名 · +24..27=余额）经
    //       sub_1404CA2E0(qword_144829228, …) 推给 RuudShop/CashShop 上游，并打
    //       "[RuudShop] Saving Ruud Money Account[%s] Name[%s] RuudMoney[%d]"。本仓无该上游 ⇒ 未接线
    //       （Ex 袋的 RUUD 支同态，见 GameServerHost.EventItemBag.GrantExtendedBagRuud）。
    //    日志 "[CommandSetRuud][%s][%s] - (LevelUp: %d)"
    //  }

    private static GmCommandProtocol.GmDispatchResult SetRuud(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        string targetName = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (targetName.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.SetRuudTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, "目标角色名为空");
        }

        GmCommandContext.GmCommandTarget? target = ctx.FindTarget(targetName);
        if (target is null)
        {
            ctx.ReplyToIssuer(GmMessageId.SetRuudTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, $"找不到目标 {targetName}");
        }

        int amount = GmCommandProtocol.ParseTokenInt(args, 1);
        if (amount < 1)
        {
            ctx.ReplyToIssuer(GmMessageId.SetRuudBadArgument);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"金额非法 {amount}");
        }

        long ruud = ReadRuud(target.Session, target.Object) + amount;
        if (ruud >= MoneyCap)
        {
            ruud = MoneyCap;
        }

        WriteRuud(target.Session, target.Object, ruud);

        // ★ 原版发给**目标**（不是发起者）；帧内 [4..7]=钳制后总额、[8..11]=本次增量
        //   （sub_140324630：v24 = v15 是**请求额**，不是钳制后的差值）。
        ctx.Send(target.Session, GmCommandProtocol.BuildRuudFrame(ruud, amount));

        ctx.Write(
            $"[CommandSetRuud][{ctx.IssuerAccount}][{ctx.IssuerName}] - (LevelUp: {ruud})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"已加 {amount} RUUD 给 {targetName}");
    }

    // ================================================================
    //  /setlvl —— 原版 sub_14031D260
    // ================================================================
    //  if ( dword_1444D6DC4 )
    //  {
    //    if ( !GM(level) ) { 回 532; return; }
    //    名字 = 第 0 段 ; 目标查找 ; if (!目标) { 回 533; return; }
    //    等级 = atoi(第 1 段) ; if ( 等级 < 1 ) { 回 534; return; }
    //    obj[+184] = 等级 ; sub_1404207B0(obj)          ← 重算
    //    if ( strcmp(目标名, 发起者名) ) 回**目标** 535
    //    回**发起者** 536 (等级)
    //    日志 "[CommandSetlvl][%s][%s] - (LevelUp: %d)"
    //  }

    private static GmCommandProtocol.GmDispatchResult SetLevel(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        string targetName = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (targetName.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.SetLevelTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, "目标角色名为空");
        }

        GmCommandContext.GmCommandTarget? target = ctx.FindTarget(targetName);
        if (target is null)
        {
            ctx.ReplyToIssuer(GmMessageId.SetLevelTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, $"找不到目标 {targetName}");
        }

        int level = GmCommandProtocol.ParseTokenInt(args, 1);
        if (level < 1)
        {
            ctx.ReplyToIssuer(GmMessageId.SetLevelBadArgument);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"等级非法 {level}");
        }

        WriteLevel(target.Session, target.Object, level);
        Recalculate(target.Session, target.Object);

        if (!string.Equals(targetName, ctx.IssuerName, StringComparison.Ordinal))
        {
            ctx.Send(target.Session,
                GmCommandProtocol.BuildNoticeFrame(GmMessageCatalog.Text(GmMessageId.SetLevelNotifyTarget)));
        }

        ctx.ReplyToIssuer(GmMessageId.SetLevelDone, level);

        ctx.Write(
            $"[CommandSetlvl][{ctx.IssuerAccount}][{ctx.IssuerName}] - (LevelUp: {level})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"已把 {targetName} 设为 {level} 级");
    }

    // ================================================================
    //  /setmasterlvl —— 原版 sub_14031D570
    // ================================================================
    //  等级 = atoi(第 1 段) ; if ( 等级 <= 0 ) { 回 540; return; }
    //  上限 = dword_1444D4980 + dword_1444D498C          ← MasterLevel 上限（配置）
    //  obj[+1924] = min(等级, 上限)                        ← MasterLevel
    //  obj[+1928] = dword_1444D497C * 等级                  ← MasterPoint（每级点数）
    //  sub_1403B71E0(obj)
    //  目标另有 541 ; 发起者 542 (点数)

    private static GmCommandProtocol.GmDispatchResult SetMasterLevel(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        string targetName = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (targetName.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.SetMasterLevelTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, "目标角色名为空");
        }

        GmCommandContext.GmCommandTarget? target = ctx.FindTarget(targetName);
        if (target is null)
        {
            ctx.ReplyToIssuer(GmMessageId.SetMasterLevelTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, $"找不到目标 {targetName}");
        }

        int level = GmCommandProtocol.ParseTokenInt(args, 1);
        if (level <= 0)
        {
            ctx.ReplyToIssuer(GmMessageId.SetMasterLevelBadArgument);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"大师等级非法 {level}");
        }

        // ★ 原版这三个是 **GameServerInfo 全局量**（dword_1444D4980 / dword_1444D498C / dword_1444D497C），
        //   本仓放在命令设置里（未单独配置时回落 ctx.DefaultSettings）。
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);
        int cap = settings.MasterLevelCap + settings.MasterLevelCapBonus;
        int applied = level < cap ? level : cap;
        int points = settings.MasterPointPerLevel * level;

        WriteMasterLevel(target.Session, target.Object, applied, points);
        Recalculate(target.Session, target.Object);

        if (!string.Equals(targetName, ctx.IssuerName, StringComparison.Ordinal))
        {
            ctx.Send(target.Session,
                GmCommandProtocol.BuildNoticeFrame(GmMessageCatalog.Text(GmMessageId.SetMasterLevelNotifyTarget)));
        }

        ctx.ReplyToIssuer(GmMessageId.SetMasterLevelDone, points);

        ctx.Write(
            $"[CommandSetMasterlvl][{ctx.IssuerAccount}][{ctx.IssuerName}] - " +
            $"(MasterLevelUp: {applied},MasterPoints: {points})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word,
            $"已把 {targetName} 的大师等级设为 {applied}（点数 {points}）");
    }

    // ================================================================
    //  /pkset —— 原版 sub_14031D8A0
    // ================================================================
    //  if ( dword_1444D6DBC )
    //  {
    //    if ( !GM(level) ) { 回 527; return; }
    //    名字 = 第 0 段 ; 目标查找 ; if (!目标) { 回 528; return; }
    //    PK = atoi(第 1 段) ; if ( PK < 0 ) { 回 529; return; }
    //    目标.obj[+344] = PK ; sub_140420940(目标, PK)
    //    回**发起者** 530 (★ 回显发起者自己的 obj[+344])
    //    日志（★ 同样打发起者的账号/名与 PK）
    //  }

    private static GmCommandProtocol.GmDispatchResult PkSet(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        string targetName = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (targetName.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.PkSetTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, "目标角色名为空");
        }

        GmCommandContext.GmCommandTarget? target = ctx.FindTarget(targetName);
        if (target is null)
        {
            ctx.ReplyToIssuer(GmMessageId.PkSetTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, $"找不到目标 {targetName}");
        }

        int pk = GmCommandProtocol.ParseTokenInt(args, 1);
        if (pk < 0)
        {
            ctx.ReplyToIssuer(GmMessageId.PkSetBadArgument);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"PK 等级非法 {pk}");
        }

        WritePkLevel(target.Object, pk);

        // ★ 照抄原版偏差：回帧回显的是**发起者**的 PK 等级。
        int issuerPk = ReadPkLevel(ctx.IssuerObject);
        ctx.ReplyToIssuer(GmMessageId.PkSetDone, issuerPk);

        ctx.Write(
            $"[CommandPkSet][{ctx.IssuerAccount}][{ctx.IssuerName}] - (PKLevel: {issuerPk})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"已把 {targetName} 的 PK 设为 {pk}");
    }

    // ================================================================
    //  /pkclear —— 原版 sub_14031F4A0
    // ================================================================
    //  if ( dword_1444D6860 )
    //  {
    //    if ( !按等级启用 ) { 回 75; return; }
    //    if ( obj[+344] <= 3 ) { 回 76; return; }
    //    花费 = 按等级花费 ; if ( 钱 < 花费 ) { 回 77(花费); return; }
    //    钱 -= 花费 ; 重算
    //    obj[+344] = 3 ; sub_140420940(obj, 3)
    //    封禁表回写（dword_146DA3340）★ 本仓未接线
    //    回 78 ; 日志
    //  }

    private static GmCommandProtocol.GmDispatchResult PkClear(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            ctx.ReplyToIssuer(GmMessageId.PkClearDisabled);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        int pk = ReadPkLevel(ctx.IssuerObject);
        if (pk <= 3)
        {
            ctx.ReplyToIssuer(GmMessageId.PkClearBadState);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"PK 等级 {pk} ≤ 3，不满足条件");
        }

        int cost = settings.CostOf(ctx.IssuerForm);
        if (!TrySpend(ctx, cost, GmMessageId.PkClearNotEnoughMoney))
        {
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"费用不足（需 {cost}）");
        }

        WritePkLevel(ctx.IssuerObject, 3);

        ctx.ReplyToIssuer(GmMessageId.PkClearDone);

        ctx.Write(
            $"[CommandPKClear][{ctx.IssuerAccount}][{ctx.IssuerName}] - (PKLevel: {ReadPkLevel(ctx.IssuerObject)})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, "PK 已清为 3");
    }

    // ================================================================
    //  /blockchat —— 原版 sub_14031C0E0
    // ================================================================
    //  if ( sub_1404E2140(&unk_14468BC40, 13) && dword_1444D6E20 )
    //  {
    //    if ( !按等级启用 ) { 回 610; return; }
    //    花费 ; if ( 钱 < 花费 ) { 回 611(花费); return; }
    //    钱 -= 花费 ; 重算
    //    名字 = 第 0 段(≤10)
    //    在 obj+4000 的 100 条 × 12B 名单里找第一条 used==0 的槽写入名字
    //    回 612 ; 日志
    //  }

    private static GmCommandProtocol.GmDispatchResult BlockChat(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            ctx.ReplyToIssuer(GmMessageId.BlockChatDisabled);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        int cost = settings.CostOf(ctx.IssuerForm);
        if (!TrySpend(ctx, cost, GmMessageId.BlockChatNotEnoughMoney))
        {
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"费用不足（需 {cost}）");
        }

        string name = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (name.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.BlockChatDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, "被禁言角色名为空");
        }

        if (ctx.IssuerObject is null)
        {
            ctx.ReplyToIssuer(GmMessageId.BlockChatDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.NotModeled, "发起者无对象镜像，禁言名单无处落");
        }

        if (!TryAddBlockedChatName(ctx.IssuerObject, name))
        {
            ctx.ReplyToIssuer(GmMessageId.BlockChatDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.NotModeled, "禁言名单已满或越界");
        }

        ctx.ReplyToIssuer(GmMessageId.BlockChatDone, name);

        ctx.Write(
            $"[CommandBlockChat][Account:{ctx.IssuerAccount}][Name:{ctx.IssuerName}] - [BlockName:{name}]");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"已禁言 {name}");
    }

    // ================================================================
    //  /unblockchat —— 原版 sub_14031C340
    // ================================================================

    private static GmCommandProtocol.GmDispatchResult UnBlockChat(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            ctx.ReplyToIssuer(GmMessageId.UnBlockChatDisabled);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        int cost = settings.CostOf(ctx.IssuerForm);
        if (!TrySpend(ctx, cost, GmMessageId.UnBlockChatNotEnoughMoney))
        {
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"费用不足（需 {cost}）");
        }

        string name = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (name.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.UnBlockChatDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, "被禁言角色名为空");
        }

        if (ctx.IssuerObject is null)
        {
            ctx.ReplyToIssuer(GmMessageId.UnBlockChatDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.NotModeled, "发起者无对象镜像，禁言名单无处查");
        }

        bool removed = TryRemoveBlockedChatName(ctx.IssuerObject, name);

        ctx.ReplyToIssuer(GmMessageId.UnBlockChatDone, name);

        ctx.Write(
            $"[CommandUnBlockChat][Account:{ctx.IssuerAccount}][Name:{ctx.IssuerName}] - [UnBlockName:{name}]");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word,
            removed ? $"已解除 {name} 的禁言" : $"名单中没有 {name}");
    }

    // ================================================================
    //  /clearinvent —— 原版 sub_14031DB20
    // ================================================================
    //  if ( dword_1444D6D74 )
    //  {
    //    if ( !按等级启用 ) { 回 519; return; }
    //    if ( 锁账号门 ) { 回 717; return; }
    //    花费 ; if ( 钱 < 花费 ) { 回 520(花费); return; }
    //    钱 -= 花费 ; 重算
    //    for ( i = 12; i < 76; ++i ) { 清槽 ; 发 5B 删除帧 }
    //    sub_1402AF530(obj)                  ← 背包整体同步，★ 本仓未接线
    //    回 521 ; 日志
    //  }

    private static GmCommandProtocol.GmDispatchResult ClearInvent(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            ctx.ReplyToIssuer(GmMessageId.ClearInventDisabled);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        int cost = settings.CostOf(ctx.IssuerForm);
        if (!TrySpend(ctx, cost, GmMessageId.ClearInventNotEnoughMoney))
        {
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"费用不足（需 {cost}）");
        }

        ItemSlot[]? inventory = ctx.Issuer.Inventory;
        if (inventory is null)
        {
            ctx.ReplyToIssuer(GmMessageId.ClearInventDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.NotModeled, "发起者无背包模型");
        }

        int cleared = ClearSlotRange(ctx, ctx.Issuer, ctx.IssuerObject, inventory,
            MainInventoryFirstSlot, MainInventoryEndSlot);

        ctx.ReplyToIssuer(GmMessageId.ClearInventDone);

        ctx.Write($"[CommandClearInvent][{ctx.IssuerName}] - (ClearInvent) cleared={cleared}");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"主背包已清（{cleared} 槽）");
    }

    // ================================================================
    //  /clearextinvent —— 原版 sub_14031DEF0
    // ================================================================
    //  循环上界 = 76 + 32 × obj[+2000]（扩展背包页数），
    //  页面数取值：n140 = 76 + 32 * (obj[+2000])（原版按 p[500] 逐级回退 4/3/2/1/0）。
    //  其余门序与 /clearinvent 相同（519→523→524→525）。

    private static GmCommandProtocol.GmDispatchResult ClearExtInvent(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            ctx.ReplyToIssuer(GmMessageId.ClearExtInventDisabled);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        int cost = settings.CostOf(ctx.IssuerForm);
        if (!TrySpend(ctx, cost, GmMessageId.ClearExtInventNotEnoughMoney))
        {
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"费用不足（需 {cost}）");
        }

        ItemSlot[]? inventory = ctx.Issuer.Inventory;
        if (inventory is null)
        {
            ctx.ReplyToIssuer(GmMessageId.ClearExtInventDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.NotModeled, "发起者无背包模型");
        }

        int pages = ctx.Issuer.Attributes?.ExtInventory ?? 0;
        if (pages < 0)
        {
            pages = 0;
        }

        int end = ExtInventoryFirstSlot + (ExtInventoryPageSlots * pages);
        int cleared = ClearSlotRange(ctx, ctx.Issuer, ctx.IssuerObject, inventory, ExtInventoryFirstSlot, end);

        ctx.ReplyToIssuer(GmMessageId.ClearExtInventDone);

        ctx.Write($"[CommandClearExtInvent][{ctx.IssuerName}] - (ClearExtInvent) cleared={cleared}");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"扩展背包已清（{cleared} 槽）");
    }

    // ================================================================
    //  /clearmuuninvent —— 原版 sub_14031BDA0
    // ================================================================
    //  循环 i = 3..103（墨冥背包 100 槽，原版 obj+1320）。
    //  ★ 本仓**尚无墨冥背包独立模型** ⇒ 由宿主经 GmCommandContext.MuunInventory 提供；
    //    未提供 ⇒ 回 NotModeled（**不扣费**，避免「扣了钱却没清」）。

    private static GmCommandProtocol.GmDispatchResult ClearMuunInvent(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            ctx.ReplyToIssuer(GmMessageId.ClearMuunInventDisabled);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        ItemSlot[]? muun = ctx.MuunInventory?.Invoke(ctx.Issuer);
        if (muun is null)
        {
            ctx.ReplyToIssuer(GmMessageId.ClearMuunInventDone);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.NotModeled,
                "本仓无墨冥背包模型（宿主未提供 MuunInventory）");
        }

        int cost = settings.CostOf(ctx.IssuerForm);
        if (!TrySpend(ctx, cost, GmMessageId.ClearMuunInventNotEnoughMoney))
        {
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"费用不足（需 {cost}）");
        }

        int cleared = ClearSlotRange(ctx, ctx.Issuer, ctx.IssuerObject, muun,
            MuunInventoryFirstSlot, MuunInventoryFirstSlot + MuunInventorySlots);

        ctx.ReplyToIssuer(GmMessageId.ClearMuunInventDone);

        ctx.Write($"[CommandClearMuunInvent][Name:{ctx.IssuerName}] - (ClearMuunInvent) cleared={cleared}");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"墨冥背包已清（{cleared} 槽）");
    }

    // ================================================================
    //  /money —— 原版分派器 case 9（内联）
    // ================================================================
    //  if ( dword_1444D68C4 )                       ← CommandMoneySwitch
    //  {
    //    if ( !按等级启用 ) return;                ← ★ 静默返回，**不回帧**
    //    金额 = atoi(第 0 段) ; if ( 金额 < 0 ) { 回 80; return; }
    //    if ( 金额 ) 钱 = min(钱 + 金额, 2000000000); else 钱 = 0;   ← ★ 0 ⇒ 清零
    //    sub_14041FAD0(obj)
    //    日志 "[CommandMoney][%s][%s] - (Money: %d)"
    //  }

    private static GmCommandProtocol.GmDispatchResult Money(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        int amount = GmCommandProtocol.ParseTokenInt(args, 0);
        if (amount < 0)
        {
            ctx.ReplyToIssuer(GmMessageId.MoneyBadArgument);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.BadArgument, $"金额非法 {amount}");
        }

        long money;
        if (amount != 0)
        {
            money = ReadMoney(ctx.Issuer) + amount;
            if (money >= MoneyCap)
            {
                money = MoneyCap;
            }
        }
        else
        {
            money = 0;
        }

        WriteMoney(ctx.Issuer, ctx.IssuerObject, money);
        Recalculate(ctx.Issuer, ctx.IssuerObject);

        ctx.Write(
            $"[CommandMoney][{ctx.IssuerAccount}][{ctx.IssuerName}] - (Money: {amount})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"自身金币设为 {money}");
    }

    // ================================================================
    //  /kick —— 原版 sub_14031B120（2026-11-04 一手伪码取证，GS 侧 72B 帧已定案）
    // ================================================================
    //  if ( sub_1404E2140(&unk_14468BC40, 106) && dword_1444D6EB8 )
    //  {
    //    if ( !按等级启用 ) { 回 869; return; }
    //    名字 = 第 0 段 ; 目标查找 ; if (!目标) { 回 870; return; }
    //    组 72B DEVS 帧 → sub_1404CA2E0(qword_144829228, &n56) 投递
    //    日志 "[CommandKick][Account:%s][Name:%s][Mac:%s] - (Disconect - Account:%s,Name:%s)"
    //  }
    //  ★ 成功路径**不回帧**，也不等 DS 应答（伪码投递后直接 return 日志函数）。
    //  ★ 帧面（原文 72B 栈块，n56 @rsp+50h 起）：
    //    [0]=56(0x38=DevsMarker) [1..4]=72 [5]=-7(0xF9=DevsConstant)
    //    [6..9]=983057=0x000F0011 ⇒ sub=0x11 / head=0x0F（与 GameProtocol.BuildDevsFrame 逐位一致）
    //    [10..11]=发起者会话号 u16 [12..13]=目标会话号 u16
    //    [14..24]=目标账号 11B(obj+131) [25..31]=栈残留(本仓归零)
    //    [32..39]=qword(obj+8 账号句柄；本仓无镜像 ⇒ 归零并登记)
    //    [40..50]=目标名 11B(obj+142) [51..70]=命令第 2 段 20B（原版按空格取段并定长截断）
    //    [71]=栈残留(本仓归零)
    //  ★ DS 侧消费者已在位：CMembPwdCheckHandler(0x0F/0x11,72B) 读 req[14] 账号 / req[51] 密码
    //    ⇒ 这条帧的职责是**账号密码校验 / 留痕**，不是「踢人通知」；R3 的定性按代码订正。

    /// <summary>/kick 的 DS 上行帧长（DEVS 头 10 + 正文 62）。</summary>
    internal const int KickDataServerFrameLength = 72;

    /// <summary>组 /kick 的 72B DEVS 上行帧（head 0x0F / sub 0x11）。</summary>
    internal static byte[] BuildKickDataServerFrame(
        ushort issuerIndex, ushort targetIndex, string targetAccount, string targetName, string secondToken)
    {
        var body = new byte[KickDataServerFrameLength - GameProtocol.DevsHeaderLength];
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0, 2), issuerIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2, 2), targetIndex);
        GameProtocol.WriteFixedString(body.AsSpan(4, 11), targetAccount);
        // [25..31]、[32..39]（原生 obj+8 账号句柄，本仓无镜像）与 [71] 原版是栈残留 ⇒
        // 按仓内「不稳定 ⇒ 归零 + 收窗」口径清零，不虚构状态。
        GameProtocol.WriteFixedString(body.AsSpan(30, 11), targetName);
        GameProtocol.WriteFixedString(body.AsSpan(41, 20), secondToken);
        return GameProtocol.BuildDevsFrame(0x0F, 0x11, body);
    }

    private static GmCommandProtocol.GmDispatchResult Kick(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        GmCommandContext.GmCommandSettings settings = ctx.SettingsOf(spec);

        if (!settings.IsFormEnabled(ctx.IssuerForm))
        {
            ctx.ReplyToIssuer(GmMessageId.KickDisabled);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.SwitchOff, "该账号等级未启用");
        }

        string targetName = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (targetName.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.KickTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, "目标角色名为空");
        }

        GmCommandContext.GmCommandTarget? target = ctx.FindTarget(targetName);
        if (target is null)
        {
            ctx.ReplyToIssuer(GmMessageId.KickTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, $"找不到目标 {targetName}");
        }

        string targetAccount = target.Session.AccountId ?? string.Empty;
        ctx.Write(
            $"[CommandKick][Account:{ctx.IssuerAccount}][Name:{ctx.IssuerName}] - " +
            $"(Disconect - Account:{targetAccount},Name:{targetName})");

        // ★ G-58②（2026-11-04 取证后接线）：原版先投 72B DEVS 帧再断连，且不等应答。
        //   未注入 SendToDataServer 的台架/退化宿主 ⇒ 不发帧（与其它 GM 注入口同款）。
        ctx.SendToDs(BuildKickDataServerFrame(
            unchecked((ushort)ctx.Issuer.Id), unchecked((ushort)target.Session.Id),
            targetAccount, targetName,
            GmCommandProtocol.ExtractToken(args, 1, 20)));
        CloseTarget(ctx, target.Session);

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"已踢出 {targetName}");
    }

    // ================================================================
    //  /disconnect —— 原版 sub_140320A20
    // ================================================================
    //  if ( dword_1444D6D3C )
    //  {
    //    if ( !GM(level) ) { 回 103; return; }
    //    名字 = 第 0 段 ; 目标查找 ; if (!目标) { 回 104; return; }
    //    if ( obj[+2236] ) sub_14032F8A0(obj, 1);          ← 自定义攻击态
    //    else if ( obj[+30] <= 0 ) obj[+30] = 6;            ← 关闭计数 = 6
    //    日志 "[CommandDisconnect][%s][%s] - (Name: %s)"
    //  }
    //  ★ 成功路径**不回帧**。

    private static GmCommandProtocol.GmDispatchResult Disconnect(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        string args)
    {
        string targetName = GmCommandProtocol.ExtractToken(args, 0, GmCommandProtocol.MaxTargetNameLength);
        if (targetName.Length == 0)
        {
            ctx.ReplyToIssuer(GmMessageId.DisconnectTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, "目标角色名为空");
        }

        GmCommandContext.GmCommandTarget? target = ctx.FindTarget(targetName);
        if (target is null)
        {
            ctx.ReplyToIssuer(GmMessageId.DisconnectTargetNotFound);
            return Fail(ctx, spec, GmCommandProtocol.GmOutcome.TargetNotFound, $"找不到目标 {targetName}");
        }

        bool customAttack = false;
        if (target.Object is not null
            && target.Object.TryGet("CustomAttackState", out object? ca)
            && ca is byte caByte)
        {
            customAttack = caByte != 0;
        }

        if (customAttack)
        {
            // 原版 sub_14032F8A0(obj, 1) —— 自定义攻击态下的踢人分支，★ 本仓未接线。
            CloseTarget(ctx, target.Session);
        }
        else
        {
            // 原版：obj[+30]（关闭计数，1 字节有符号）≤ 0 时置 6（= 关闭态）。
            // ★ 该字段在本仓登记为 Kind.Char（Lua 侧呈现为单字符串）⇒ 直接读影子字节。
            if (target.Object is not null
                && target.Object.CheckBounds(GameObjectProperties.CloseCount, 1))
            {
                sbyte closeCount = (sbyte)target.Object.Shadow(GameObjectProperties.CloseCount)[0];
                if (closeCount <= 0)
                {
                    target.Object.Shadow(GameObjectProperties.CloseCount)[0] = 6;
                }
            }

            CloseTarget(ctx, target.Session);
        }

        ctx.Write(
            $"[CommandDisconnect][{ctx.IssuerAccount}][{ctx.IssuerName}] - (Name: {targetName})");

        return new GmCommandProtocol.GmDispatchResult(
            GmCommandProtocol.GmOutcome.Applied, spec.Tag, spec.Word, $"已断开 {targetName}");
    }

    // ================================================================
    //  公共工具
    // ================================================================

    private static GmCommandProtocol.GmDispatchResult Fail(
        GmCommandContext ctx,
        GmCommandProtocol.GmCommandSpec spec,
        GmCommandProtocol.GmOutcome outcome,
        string detail)
    {
        ctx.Write($"[GmCommand][{ctx.IssuerName}] {spec.Word} ⇒ {outcome}: {detail}");
        return new GmCommandProtocol.GmDispatchResult(outcome, spec.Tag, spec.Word, detail);
    }

    /// <summary>读钱 —— 原版 <c>obj+216</c>。</summary>
    private static long ReadMoney(ClientSession session)
    {
        if (session.Money != 0)
        {
            return session.Money;
        }

        return session.Attributes?.Money ?? 0;
    }

    /// <summary>写钱 —— 原版 <c>obj+216</c>；本仓三处镜像一起写（会话 / 属性 / 对象影子）。</summary>
    private static void WriteMoney(ClientSession session, GameObject? go, long money)
    {
        session.Money = money;
        if (session.Attributes is not null)
        {
            session.Attributes.Money = money;
        }

        go?.TrySet("Money", money);
    }

    /// <summary>读 RUUD —— 原版 <c>obj+224</c>。</summary>
    private static long ReadRuud(ClientSession session, GameObject? go)
    {
        if (go is not null && go.TryGet("RuudMoney", out object? v) && v is long l)
        {
            return l;
        }

        return session.Attributes?.RuudMoney ?? 0;
    }

    /// <summary>写 RUUD —— 原版 <c>obj+224</c>。</summary>
    private static void WriteRuud(ClientSession session, GameObject? go, long ruud)
    {
        if (session.Attributes is not null)
        {
            session.Attributes.RuudMoney = ruud;
        }

        go?.TrySet("RuudMoney", ruud);
    }

    /// <summary>写等级 —— 原版 <c>obj+184</c>。</summary>
    private static void WriteLevel(ClientSession session, GameObject? go, int level)
    {
        if (session.Attributes is not null)
        {
            session.Attributes.Level = level;
        }

        go?.TrySet("Level", (short)level);
    }

    /// <summary>写大师等级 / 大师点数 —— 原版 <c>obj+1924</c> / <c>obj+1928</c>。</summary>
    private static void WriteMasterLevel(ClientSession session, GameObject? go, int masterLevel, int points)
    {
        if (session.Attributes is not null)
        {
            session.Attributes.MasterLevel = masterLevel;
        }

        go?.TrySet("MasterLevel", masterLevel);
        go?.TrySet("MasterPoint", points);
    }

    /// <summary>读 PK 等级 —— 原版 <c>obj+344</c>。</summary>
    private static int ReadPkLevel(GameObject? go)
    {
        if (go is not null && go.TryGet("PKLevel", out object? v) && v is int i)
        {
            return i;
        }

        return 0;
    }

    /// <summary>写 PK 等级 —— 原版 <c>obj+344</c>。</summary>
    private static void WritePkLevel(GameObject? go, int pk)
    {
        if (go is null)
        {
            return;
        }

        go.TrySet("PKLevel", pk);
    }

    /// <summary>
    /// 扣费 —— 原版统一形态：<c>钱 &gt;= 花费</c> 才扣，扣后 <c>max(钱 - 花费, 0)</c>，
    /// 随后 <c>sub_14041FAD0</c> 重算。返回 false ⇒ 费用不足（已按原版回错误文案）。
    /// </summary>
    private static bool TrySpend(GmCommandContext ctx, int cost, GmMessageId notEnoughId)
    {
        if (cost <= 0)
        {
            return true;
        }

        long money = ReadMoney(ctx.Issuer);
        if (money < cost)
        {
            ctx.ReplyToIssuer(notEnoughId, cost);
            return false;
        }

        WriteMoney(ctx.Issuer, ctx.IssuerObject, Math.Max(money - cost, 0));
        Recalculate(ctx.Issuer, ctx.IssuerObject);
        return true;
    }

    /// <summary>重算 —— 原版 <c>sub_14041FAD0</c> / <c>sub_1404207B0</c> / <c>sub_140420940</c> 的统一落点。</summary>
    private static void Recalculate(ClientSession session, GameObject? go)
    {
        CharacterAttributes? attrs = session.Attributes;
        if (attrs is null)
        {
            return;
        }

        CharacterRecalc.Recalculate(attrs, session.Inventory, go: go);
    }

    /// <summary>
    /// 清一段背包槽 —— 照抄原版清包循环的「逐槽清 + 逐槽发 5B 删除帧」。
    /// </summary>
    /// <remarks>
    /// ★ 原版在清每一槽前还有三重守卫（装备占用位、坐骑槽映射表 1360..1365、
    /// 若干特殊物品主码区间），本实现保留了<b>坐骑槽守卫</b>（<c>obj+1360..1365</c>），
    /// 另两重<b>未取证完整清单</b> ⇒ 登记挂账（见实装档 §五）。
    /// </remarks>
    private static int ClearSlotRange(
        GmCommandContext ctx,
        ClientSession owner,
        GameObject? ownerObject,
        ItemSlot[] inventory,
        int from,
        int to)
    {
        int cleared = 0;
        int limit = Math.Min(to, inventory.Length);

        for (int i = from; i < limit; i++)
        {
            if (IsMountSlot(ownerObject, i))
            {
                continue;
            }

            ItemSlot slot = inventory[i];
            if (slot.IsEmpty)
            {
                continue;
            }

            slot.ClearInPlace();
            cleared++;
            ctx.Send(owner, GmCommandProtocol.BuildItemDeleteFrame(i));
        }

        return cleared;
    }

    /// <summary>
    /// 坐骑槽守卫 —— 原版 <c>*((_BYTE *)obj + v21 + 1360) == i</c>
    /// （<c>obj+1360..1365</c> 三字节的坐骑槽映射表）。
    /// </summary>
    private static bool IsMountSlot(GameObject? go, int slot)
    {
        if (go is null)
        {
            return false;
        }

        if (!go.CheckBounds(GameObject.MountSlotMapOffset, 3))
        {
            return false;
        }

        Span<byte> map = go.Shadow(GameObject.MountSlotMapOffset);
        for (int i = 0; i < 3; i++)
        {
            if (map[i] == slot)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 禁言名单加名 —— 照抄 <c>sub_14031C0E0</c>：找第一条 <c>used == 0</c> 的 12B 槽，
    /// 写入 11B 名字 + 置 <c>used = 1</c>（名字栏剩余字节原版不清零，本实现也不清）。
    /// </summary>
    private static bool TryAddBlockedChatName(GameObject go, string name)
    {
        if (!go.CheckBounds(BlockedChatListOffset, BlockedChatListCapacity * BlockedChatEntrySize))
        {
            return false;
        }

        Span<byte> list = go.Shadow(BlockedChatListOffset);
        for (int i = 0; i < BlockedChatListCapacity; i++)
        {
            int offset = i * BlockedChatEntrySize;
            if (list[offset + 11] != 0)
            {
                continue;
            }

            list[offset + 11] = 1;
            WriteFixedName(list.Slice(offset, 11), name);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 禁言名单除名 —— 照抄 <c>sub_14031C340</c>：找 <c>used != 0</c> 且名字相同的槽，
    /// 整条 12B 置零（原版写的是 <c>qword_14055C25D</c>，即全零常量）。
    /// </summary>
    private static bool TryRemoveBlockedChatName(GameObject go, string name)
    {
        if (!go.CheckBounds(BlockedChatListOffset, BlockedChatListCapacity * BlockedChatEntrySize))
        {
            return false;
        }

        Span<byte> list = go.Shadow(BlockedChatListOffset);
        for (int i = 0; i < BlockedChatListCapacity; i++)
        {
            int offset = i * BlockedChatEntrySize;
            if (list[offset + 11] == 0)
            {
                continue;
            }

            if (!string.Equals(ReadFixedName(list.Slice(offset, 11)), name, StringComparison.Ordinal))
            {
                continue;
            }

            list.Slice(offset, BlockedChatEntrySize).Clear();
            return true;
        }

        return false;
    }

    private static void WriteFixedName(Span<byte> dst, string name)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(name);
        int n = Math.Min(bytes.Length, dst.Length);
        bytes.AsSpan(0, n).CopyTo(dst);
    }

    private static string ReadFixedName(ReadOnlySpan<byte> src)
    {
        int end = src.IndexOf((byte)0);
        if (end < 0)
        {
            end = src.Length;
        }

        return System.Text.Encoding.ASCII.GetString(src[..end]);
    }

    /// <summary>断开目标会话 —— 原版的关连接动作（<c>sub_14032F8A0</c> / DS 通知链的落地）。</summary>
    private static void CloseTarget(GmCommandContext ctx, ClientSession session)
    {
        if (ctx.CloseSession is not null)
        {
            ctx.CloseSession(session);
            return;
        }

        // 退化：只置本仓的关闭信号位（真正断链由 ClientListener 驱动）。
        session.ClosePendingSign = -1;
        session.CloseSetFlag = true;
        session.State = SessionState.LoggedIn;
    }
}
