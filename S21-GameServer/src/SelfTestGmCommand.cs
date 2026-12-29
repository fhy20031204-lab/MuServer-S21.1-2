using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// GM 命令族自测 —— 命令 tag 登记完整性、分派路由正确性、各命令回帧字节、门序拒绝支。
///
/// <para><b>挂载约定</b>：本类的 <see cref="Run"/> 返回<b>断言条数</b>；
/// 由主控在 <c>SelfTest.cs</c> 里统一挂载（<b>本文件不动 <c>SelfTest.cs</c></b>）。</para>
///
/// <para><b>★ 单独跑本文件</b>（不依赖主控挂载）：</para>
/// <code>
/// cd S21-GameServer/src
/// dotnet run --project MuServer.GameServer.csproj -- --gm-self-test
/// </code>
/// <para>
/// ★ **2026-10-23 主控订正**：原设计是
/// <c>-p:DefineConstants=GM_SELFTEST_STANDALONE</c> + <c>-p:StartupObject=…</c>，
/// 但 **<c>StartupObject</c> 是 MSBuild 的全局属性** ⇒ 它会被**传递到引用项目**
/// <c>Common/Protocol</c>（它是**类库**，不能有 Main）⇒
/// <b>CS2017「如果生成模块或库，则无法指定 /main」</b> ⇒ <b>那种方式根本编不过</b>。
/// ⇒ 改用 <c>Program.cs</c> 里的 <c>--gm-self-test</c> 命令行开关
/// （开关入口见 <c>Program.cs</c> 注释）⇒ 无需额外编译符号、无需第二个入口点，
/// <b>普通构建完全不受影响</b>。本类原先的 <c>#if GM_SELFTEST_STANDALONE</c> 独立
/// <c>Main</c> 块已随之删除（它只在特殊符号下存在，却会让
/// <c>gs_zeroref_census.py</c> 的<strong>文本扫描</strong>把 <c>Program.Main</c> 误判为
/// 「整词出现两次」⇒ 零引用面虚增一项 —— 该工具不做条件编译判定）。
/// </para>
/// </summary>
internal static class SelfTestGmCommand
{
    /// <summary>跑 GM 命令族自测，返回断言条数（失败即抛异常）。</summary>
    public static int Run()
    {
        int checks = 0;

        checks += VerifyRegistry();
        checks += VerifyFrameBuilders();
        checks += VerifyTokenHelpers();
        checks += VerifyPermissionGate();
        checks += VerifyDispatchRouting();
        checks += VerifySetMoney();
        checks += VerifySetRuud();
        checks += VerifySetLevel();
        checks += VerifySetMasterLevel();
        checks += VerifyPkSet();
        checks += VerifyPkClear();
        checks += VerifyBlockChat();
        checks += VerifyClearInvent();
        checks += VerifyMoney();
        checks += VerifyKickAndDisconnect();
        checks += VerifyKickDataServerFrame();

        return checks;
    }

    // ================================================================
    //  一、登记表完整性
    // ================================================================

    private static int VerifyRegistry()
    {
        int checks = 0;

        // 原版分派器 switch 的 case 号是 1..76，跳过 31 / 58 ⇒ 74 条。
        const int ExpectedTags = 74;
        checks += Assert(GmCommandProtocol.RegisteredCount == ExpectedTags,
            $"命令登记表条数 = {GmCommandProtocol.RegisteredCount}（期望 {ExpectedTags}）");

        checks += Assert(GmCommandProtocol.ImplementedCount >= 8,
            $"已实装命令数 = {GmCommandProtocol.ImplementedCount}（期望 ≥ 8）");

        // tag 唯一 & 覆盖 1..76（除 31 / 58）。
        HashSet<int> seen = new();
        int duplicates = 0;
        foreach (GmCommandProtocol.GmCommandSpec spec in GmCommandProtocol.Commands)
        {
            if (!seen.Add(spec.Tag))
            {
                duplicates++;
            }
        }

        checks += Assert(duplicates == 0, $"tag 重复 {duplicates} 处");

        bool missing = false;
        for (int tag = 1; tag <= 76; tag++)
        {
            if (tag == 31 || tag == 58)
            {
                if (GmCommandProtocol.FindByTag(tag) is not null)
                {
                    missing = true;
                }

                continue;
            }

            if (GmCommandProtocol.FindByTag(tag) is null)
            {
                missing = true;
            }
        }

        checks += Assert(!missing, "case 1..76（除 31/58）全部登记");

        // 命令词唯一。
        HashSet<string> words = new(StringComparer.Ordinal);
        int wordDuplicates = 0;
        foreach (GmCommandProtocol.GmCommandSpec spec in GmCommandProtocol.Commands)
        {
            if (!words.Add(spec.Word))
            {
                wordDuplicates++;
            }
        }

        checks += Assert(wordDuplicates == 0, $"命令词重复 {wordDuplicates} 处");

        // 已取证的命令词：/test → 75、test_ → 76（原版 sub_140319390 硬编码）。
        GmCommandProtocol.GmCommandSpec? test = GmCommandProtocol.FindByWord("/test");
        checks += Assert(test is not null && test.Tag == GmCommandProtocol.Tag.Test,
            "\"/test\" → 75（硬编码取证）");
        checks += Assert(test is not null && test.WordProvenance == "取证", "\"/test\" 命令词来源标为取证");

        GmCommandProtocol.GmCommandSpec? testU = GmCommandProtocol.FindByWord("test_");
        checks += Assert(testU is not null && testU.Tag == GmCommandProtocol.Tag.TestUnderscore,
            "\"test_\" → 76（硬编码取证）");

        // 命令词必须是小写（查表用小写化后的串）。
        int notLower = 0;
        foreach (GmCommandProtocol.GmCommandSpec spec in GmCommandProtocol.Commands)
        {
            if (!string.Equals(spec.Word, spec.Word.ToLowerInvariant(), StringComparison.Ordinal))
            {
                notLower++;
            }
        }

        checks += Assert(notLower == 0, $"命令词全小写（违例 {notLower} 处）");

        // 每条登记项都要有原版出处与说明。
        int noHandler = 0;
        int noNote = 0;
        foreach (GmCommandProtocol.GmCommandSpec spec in GmCommandProtocol.Commands)
        {
            if (string.IsNullOrWhiteSpace(spec.OriginalHandler))
            {
                noHandler++;
            }

            if (string.IsNullOrWhiteSpace(spec.Note))
            {
                noNote++;
            }
        }

        checks += Assert(noHandler == 0, $"登记项都有原版出处（缺 {noHandler} 处）");
        checks += Assert(noNote == 0, $"登记项都有备注（缺 {noNote} 处）");

        // ★ 取证结论锁定：MakeCoint 属 **DG 家族**（sub_140313F60，DG 分发器 case 0xF/sub 0x04），
        //   **不是** CG 分派器的 case 12 ⇒ 登记表必须显式排除，不能默认它就是 MakeCoint。
        GmCommandProtocol.GmCommandSpec? case12 = GmCommandProtocol.FindByTag(GmCommandProtocol.Tag.Unnamed12);
        checks += Assert(case12 is not null && case12.Note.Contains("MakeCoint", StringComparison.Ordinal)
            && case12.Note.Contains("排除", StringComparison.Ordinal),
            "case 12 显式登记「已排除 MakeCoint」（MakeCoint = DG 家族 sub_140313F60）");

        // ★ 取证结论锁定：本件实装的是 **CG 家族**（文本命令分派器），不是 DG 家族。
        checks += Assert(GmCommandProtocol.FindByTag(GmCommandProtocol.Tag.SetMoney)?.OriginalHandler
            == "0x1403217A0", "CG 家族 case 21 → 0x1403217A0（[CommandSetMoney] handler）");

        return checks;
    }

    // ================================================================
    //  二、回帧字节
    // ================================================================

    private static int VerifyFrameBuilders()
    {
        int checks = 0;

        // 通知帧：0xC1 / len = 正文长 + 17 / [2] = 0x0D / 正文在 [13] / 末尾 NUL。
        byte[] notice = GmCommandProtocol.BuildNoticeFrame("HELLO");
        checks += Assert(notice.Length == 5 + 17, $"通知帧总长 = {notice.Length}（期望 22）");
        checks += Assert(notice[0] == 0xC1, "通知帧 [0] = 0xC1");
        checks += Assert(notice[1] == 22, $"通知帧 [1] = {notice[1]}（期望 22 = 正文长 + 17）");
        checks += Assert(notice[2] == 0x0D, $"通知帧 [2] = 0x{notice[2]:X2}（期望 0x0D）");
        checks += Assert(notice[3] == 1, "通知帧 [3] = 通知类型 1");
        checks += Assert(notice[4] == 0, "通知帧 [4] = 子型 0");
        checks += Assert(notice.AsSpan(19, 3).SequenceEqual(new byte[3]), "通知帧 NUL 后三字节填 0");
        checks += Assert(notice[13] == (byte)'H', "通知帧正文起始于 [13]");
        checks += Assert(notice[notice.Length - 1] == 0, "通知帧正文以 NUL 收尾");

        // 空正文 ⇒ 总长 17。
        byte[] empty = GmCommandProtocol.BuildNoticeFrame(string.Empty);
        checks += Assert(empty.Length == 17, $"空通知帧总长 = {empty.Length}（期望 17）");
        checks += Assert(empty[1] == 17, $"空通知帧 [1] = {empty[1]}（期望 17）");

        // RUUD 帧：C1 10 D0 F1 <i32 总额> <i32 增量> 01 + 3B 零尾。
        // ★ 2026-10-28 订正：此处旧断言写的是「[4..11] = int64 金额」，正好把
        //   BuildRuudFrame 的错布局锁住了（增量槽被总额高位占用 ⇒ 恒 0）。
        //   两处一手（GM 支 sub_140324630 / Ex 袋支 sub_140386AB0:260-262）都是
        //   dword 总额 + dword 增量，故断言随一手改，不随实现改。
        byte[] ruud = GmCommandProtocol.BuildRuudFrame(1234567890L, 500);
        checks += Assert(ruud.Length == 16, $"RUUD 帧总长 = {ruud.Length}（期望 16）");
        checks += Assert(ruud[0] == 0xC1 && ruud[1] == 0x10, "RUUD 帧头 C1 10");
        checks += Assert(ruud[2] == 0xD0 && ruud[3] == 0xF1, "RUUD 帧子码 D0 F1");
        checks += Assert(BinaryPrimitives.ReadInt32LittleEndian(ruud.AsSpan(4, 4)) == 1234567890,
            $"RUUD 帧 [4..7] = int32 变更后总额（实得 {BinaryPrimitives.ReadInt32LittleEndian(ruud.AsSpan(4, 4))}）");
        checks += Assert(BinaryPrimitives.ReadInt32LittleEndian(ruud.AsSpan(8, 4)) == 500,
            $"RUUD 帧 [8..11] = int32 本次增量（实得 {BinaryPrimitives.ReadInt32LittleEndian(ruud.AsSpan(8, 4))}）");
        checks += Assert(ruud[12] == 0x01, "RUUD 帧 [12] = 01");
        checks += Assert(ruud[13] == 0 && ruud[14] == 0 && ruud[15] == 0,
            "RUUD 帧 [13..15] = 零尾（原版为栈残留，本仓统一清零）");

        // 槽删除帧：C1 05 28 <slot> 01。
        byte[] del = GmCommandProtocol.BuildItemDeleteFrame(37);
        checks += Assert(del.Length == 5, $"槽删除帧总长 = {del.Length}（期望 5）");
        checks += Assert(del[0] == 0xC1 && del[1] == 0x05, "槽删除帧头 C1 05");
        checks += Assert(del[2] == 0x28, $"槽删除帧 [2] = 0x{del[2]:X2}（期望 0x28）");
        checks += Assert(del[3] == 37, "槽删除帧 [3] = 槽号");
        checks += Assert(del[4] == 0x01, "槽删除帧 [4] = 01");

        return checks;
    }

    // ================================================================
    //  三、参数原语
    // ================================================================

    private static int VerifyTokenHelpers()
    {
        int checks = 0;

        checks += Assert(GmCommandProtocol.ExtractToken("abc 123 xyz", 0, 11) == "abc",
            "取第 0 段 = abc");
        checks += Assert(GmCommandProtocol.ExtractToken("abc 123 xyz", 1, 11) == "123",
            "取第 1 段 = 123");
        checks += Assert(GmCommandProtocol.ExtractToken("abc 123 xyz", 2, 11) == "xyz",
            "取第 2 段 = xyz");
        checks += Assert(GmCommandProtocol.ExtractToken("abc", 1, 11).Length == 0,
            "越界段返回空串");
        checks += Assert(GmCommandProtocol.ExtractToken("abcdefghijk", 0, 11).Length == 10,
            "取段按 maxLength-1 截断");

        checks += Assert(GmCommandProtocol.ParseTokenInt("abc 42", 1) == 42, "解析第 1 段 = 42");
        checks += Assert(GmCommandProtocol.ParseTokenInt("abc", 0) == 0, "非数字段 = 0");

        // 命令行解析：命令词含前导 '/'，参数串 = 第一个空格之后。
        checks += Assert(GmCommandProtocol.TryParseCommandLine("/setmoney hero 100", out string w, out string a)
            && w == "/setmoney" && a == "hero 100", "解析 /setmoney hero 100");
        checks += Assert(GmCommandProtocol.TryParseCommandLine("/money 50", out string w2, out string a2)
            && w2 == "/money" && a2 == "50", "解析 /money 50");
        checks += Assert(GmCommandProtocol.TryParseCommandLine("/SETMONEY hero", out string w3, out _)
            && w3 == "/setmoney", "命令词小写化");
        checks += Assert(!GmCommandProtocol.TryParseCommandLine("hello", out _, out _),
            "非 '/' 开头 ⇒ 不是 GM 命令");
        checks += Assert(!GmCommandProtocol.TryParseCommandLine("/solo", out string w4, out string a4)
            || (w4 == "/solo" && a4.Length == 0), "无参数时参数串为空");

        return checks;
    }

    // ================================================================
    //  四、权限门
    // ================================================================

    private static int VerifyPermissionGate()
    {
        int checks = 0;

        List<GmCommandProtocol.GmAccountEntry> table =
        [
            new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 3),
            new GmCommandProtocol.GmAccountEntry("gm02", "GMTWO", 1),
        ];

        checks += Assert(GmCommandProtocol.CheckGameMaster(table, "gm01", "GMONE", 3),
            "账号 + 名 + 等级全中 ⇒ 放行");
        checks += Assert(GmCommandProtocol.CheckGameMaster(table, "gm01", "GMONE", 1),
            "等级下界满足 ⇒ 放行");
        checks += Assert(!GmCommandProtocol.CheckGameMaster(table, "gm01", "GMONE", 4),
            "等级不足 ⇒ 拒");
        checks += Assert(!GmCommandProtocol.CheckGameMaster(table, "gm01", "gMone", 1),
            "角色名大小写敏感 ⇒ 拒");
        checks += Assert(!GmCommandProtocol.CheckGameMaster(table, "gmXX", "GMONE", 1),
            "账号不匹配 ⇒ 拒");
        checks += Assert(!GmCommandProtocol.CheckGameMaster(
                Array.Empty<GmCommandProtocol.GmAccountEntry>(), "gm01", "GMONE", 0),
            "GM 表为空 ⇒ 一律拒（默认关闭）");

        return checks;
    }

    // ================================================================
    //  五、分派路由
    // ================================================================

    private static int VerifyDispatchRouting()
    {
        int checks = 0;

        using var issuer = NewSession(24001, "gm01", "GMONE");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));

        // 5.1 不是 GM 命令。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "hello world");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.NotCommand, "非 '/' ⇒ NotCommand");
        checks += Assert(sent.Count == 0, "NotCommand 不回帧");

        // 5.2 未登记的命令词。
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/nosuchcmd a b");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.UnknownCommand, "未登记 ⇒ UnknownCommand");
        checks += Assert(sent.Count == 0, "UnknownCommand 不回帧");

        // 5.3 已登记未实装。
        GmCommandProtocol.GmDispatchResult r3 = GmCommandProtocol.Dispatch(ctx, "/gmmove 1 2 3");
        checks += Assert(r3.Outcome == GmCommandProtocol.GmOutcome.NotImplemented, "已登记未实装 ⇒ NotImplemented");
        checks += Assert(r3.Tag == GmCommandProtocol.Tag.GmMove, "NotImplemented 带回 tag");

        // 5.4 权限不足（GM 表里没有该账号）。
        GmCommandContext noGm = NewContext(issuer, sent, null);
        GmCommandProtocol.GmDispatchResult r4 = GmCommandProtocol.Dispatch(noGm, "/setmoney hero 10");
        checks += Assert(r4.Outcome == GmCommandProtocol.GmOutcome.PermissionDenied, "GM 表无此人 ⇒ PermissionDenied");
        checks += Assert(sent.Count == 1, "PermissionDenied 回一条通知");
        checks += Assert(sent[0][0] == 0xC1 && sent[0][2] == 0x0D, "PermissionDenied 回的是 0x0D 通知帧");

        // 5.5 等级不足。
        GmCommandContext lowGm = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 0));
        Dictionary<string, GmCommandContext.GmCommandSettings> settings = new(StringComparer.Ordinal)
        {
            ["/setmoney"] = new GmCommandContext.GmCommandSettings { Switch = true, GameMasterLevel = 5 },
        };
        lowGm = Rebuild(lowGm, settings);
        GmCommandProtocol.GmDispatchResult r5 = GmCommandProtocol.Dispatch(lowGm, "/setmoney hero 10");
        checks += Assert(r5.Outcome == GmCommandProtocol.GmOutcome.PermissionDenied, "等级不足 ⇒ PermissionDenied");

        // 5.6 命令开关关闭。
        GmCommandContext offCtx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        offCtx = Rebuild(offCtx, new Dictionary<string, GmCommandContext.GmCommandSettings>(StringComparer.Ordinal)
        {
            ["/setmoney"] = new GmCommandContext.GmCommandSettings { Switch = false },
        });
        int before = sent.Count;
        GmCommandProtocol.GmDispatchResult r6 = GmCommandProtocol.Dispatch(offCtx, "/setmoney hero 10");
        checks += Assert(r6.Outcome == GmCommandProtocol.GmOutcome.SwitchOff, "开关关闭 ⇒ SwitchOff");
        checks += Assert(sent.Count == before, "SwitchOff 不回帧（原版直接 return）");

        return checks;
    }

    // ================================================================
    //  六、/setmoney（原版 sub_1403217A0）
    // ================================================================

    private static int VerifySetMoney()
    {
        int checks = 0;

        using var issuer = NewSession(24002, "gm01", "GMONE");
        using var hero = NewSession(24003, "player", "HERO");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        hero.Attributes = new CharacterAttributes { FormIndex = 0 };
        hero.Money = 1000;

        List<byte[]> sent = new();
        List<string> logs = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, hero, logs);

        // 6.1 找不到目标 ⇒ TargetNotFound + 一条通知。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/setmoney nobody 100");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.TargetNotFound, "SetMoney 找不到目标 ⇒ TargetNotFound");
        checks += Assert(sent.Count == 1, "TargetNotFound 回一条通知");

        // 6.2 金额非法 ⇒ BadArgument。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/setmoney HERO -5");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.BadArgument, "SetMoney 负金额 ⇒ BadArgument");
        checks += Assert(hero.Money == 1000, "BadArgument 未改钱");

        // 6.3 正常加钱。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r3 = GmCommandProtocol.Dispatch(ctx, "/setmoney HERO 500");
        checks += Assert(r3.Outcome == GmCommandProtocol.GmOutcome.Applied, "SetMoney 正常 ⇒ Applied");
        checks += Assert(hero.Money == 1500, $"SetMoney 加钱后 = {hero.Money}（期望 1500）");
        checks += Assert(hero.Attributes!.Money == 1500, "SetMoney 同步写属性镜像");
        checks += Assert(sent.Count == 0, "★ SetMoney 成功路径不回帧（原版只记日志）");
        checks += Assert(logs.Exists(l => l.Contains("[CommandSetMoney]")), "SetMoney 记原版日志串");

        // 6.4 ★ 金额 0 ⇒ 不变（原版 if (v14) 分支）。
        GmCommandProtocol.GmDispatchResult r4 = GmCommandProtocol.Dispatch(ctx, "/setmoney HERO 0");
        checks += Assert(r4.Outcome == GmCommandProtocol.GmOutcome.Applied, "SetMoney 0 金额 ⇒ Applied");
        checks += Assert(hero.Money == 1500, $"★ SetMoney 金额 0 不改钱（= {hero.Money}，期望 1500）");

        // 6.5 封顶 2,000,000,000。
        hero.Money = 1_999_999_999;
        hero.Attributes.Money = hero.Money;
        GmCommandProtocol.Dispatch(ctx, "/setmoney HERO 999");
        checks += Assert(hero.Money == 2_000_000_000, $"SetMoney 封顶 = {hero.Money}");

        return checks;
    }

    // ================================================================
    //  七、/setruud（原版 sub_140324630）
    // ================================================================

    private static int VerifySetRuud()
    {
        int checks = 0;

        using var issuer = NewSession(24004, "gm01", "GMONE");
        using var hero = NewSession(24005, "player", "HERO");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        hero.Attributes = new CharacterAttributes { FormIndex = 0, RuudMoney = 100 };

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, hero);

        // 7.1 金额 0 ⇒ BadArgument（原版要求 ≥ 1）。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/setruud HERO 0");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.BadArgument, "SetRuud 金额 0 ⇒ BadArgument");
        checks += Assert(hero.Attributes!.RuudMoney == 100, "SetRuud BadArgument 未改 RUUD");

        // 7.2 正常加。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/setruud HERO 50");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.Applied, "SetRuud 正常 ⇒ Applied");
        checks += Assert(hero.Attributes!.RuudMoney == 150, $"SetRuud 后 = {hero.Attributes.RuudMoney}（期望 150）");

        // 7.3 ★ 16B 帧发给**目标**（不是发起者）；[4..7]=变更后总额、[8..11]=本次请求额
        //     （sub_140324630：v24 = v15 = 请求额 50，不是钳制差值）。
        checks += Assert(sent.Count == 1, "SetRuud 发一帧");
        checks += Assert(sent[0].Length == 16 && sent[0][0] == 0xC1 && sent[0][1] == 0x10,
            "SetRuud 帧 = 16B C1 10");
        checks += Assert(sent[0][2] == 0xD0 && sent[0][3] == 0xF1, "SetRuud 帧子码 D0 F1");
        checks += Assert(BinaryPrimitives.ReadInt32LittleEndian(sent[0].AsSpan(4, 4)) == 150,
            $"SetRuud 帧 [4..7] = 变更后总额（实得 {BinaryPrimitives.ReadInt32LittleEndian(sent[0].AsSpan(4, 4))}）");
        checks += Assert(BinaryPrimitives.ReadInt32LittleEndian(sent[0].AsSpan(8, 4)) == 50,
            $"SetRuud 帧 [8..11] = 本次增量（实得 {BinaryPrimitives.ReadInt32LittleEndian(sent[0].AsSpan(8, 4))}）");
        checks += Assert(sent[0][12] == 0x01, "SetRuud 帧 [12] = 01");

        return checks;
    }

    // ================================================================
    //  八、/setlvl（原版 sub_14031D260）
    // ================================================================

    private static int VerifySetLevel()
    {
        int checks = 0;

        using var issuer = NewSession(24006, "gm01", "GMONE");
        using var hero = NewSession(24007, "player", "HERO");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        hero.Attributes = new CharacterAttributes { FormIndex = 0, Level = 10 };

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, hero);

        // 8.1 等级 0 ⇒ BadArgument。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/setlvl HERO 0");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.BadArgument, "Setlvl 等级 0 ⇒ BadArgument");
        checks += Assert(hero.Attributes!.Level == 10, "Setlvl BadArgument 未改等级");

        // 8.2 正常改级。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/setlvl HERO 55");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.Applied, "Setlvl 正常 ⇒ Applied");
        checks += Assert(hero.Attributes!.Level == 55, $"Setlvl 后等级 = {hero.Attributes.Level}（期望 55）");

        // 8.3 目标 ≠ 发起者 ⇒ 回两帧（目标 535 + 发起者 536）。
        checks += Assert(sent.Count == 2, $"Setlvl 回两帧（实际 {sent.Count}）");
        checks += Assert(sent.All(f => f[0] == 0xC1 && f[2] == 0x0D), "Setlvl 两帧都是 0x0D 通知帧");

        // 8.4 目标 == 发起者 ⇒ 只回一帧。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r3 = GmCommandProtocol.Dispatch(ctx, "/setlvl GMONE 33");
        checks += Assert(r3.Outcome == GmCommandProtocol.GmOutcome.Applied, "Setlvl 自身 ⇒ Applied");
        checks += Assert(sent.Count == 1, $"Setlvl 自身只回一帧（实际 {sent.Count}）");
        checks += Assert(issuer.Attributes!.Level == 33, "Setlvl 自身改级成功");

        return checks;
    }

    // ================================================================
    //  九、/setmasterlvl（原版 sub_14031D570）
    // ================================================================

    private static int VerifySetMasterLevel()
    {
        int checks = 0;

        using var issuer = NewSession(24008, "gm01", "GMONE");
        using var hero = NewSession(24009, "player", "HERO");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        hero.Attributes = new CharacterAttributes { FormIndex = 0 };

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, hero);
        ctx = Rebuild(ctx, new Dictionary<string, GmCommandContext.GmCommandSettings>(StringComparer.Ordinal)
        {
            ["/setmasterlvl"] = new GmCommandContext.GmCommandSettings
            {
                Switch = true,
                MasterLevelCap = 200,
                MasterLevelCapBonus = 50,
                MasterPointPerLevel = 3,
            },
        });

        // 9.1 等级 0 ⇒ BadArgument。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/setmasterlvl HERO 0");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.BadArgument, "SetMasterlvl 等级 0 ⇒ BadArgument");

        // 9.2 正常改级（受上限 200+50 约束）。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/setmasterlvl HERO 30");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.Applied, "SetMasterlvl 正常 ⇒ Applied");
        checks += Assert(hero.Attributes!.MasterLevel == 30, $"MasterLevel = {hero.Attributes.MasterLevel}（期望 30）");

        // 9.3 超过上限 ⇒ 截断到 200+50 = 250（点数按原请求的 30 算）。
        GmCommandProtocol.Dispatch(ctx, "/setmasterlvl HERO 999");
        checks += Assert(hero.Attributes!.MasterLevel == 250, $"MasterLevel 截断 = {hero.Attributes.MasterLevel}（期望 250）");

        return checks;
    }

    // ================================================================
    //  十、/pkset（原版 sub_14031D8A0）
    // ================================================================

    private static int VerifyPkSet()
    {
        int checks = 0;

        using var issuer = NewSession(24010, "gm01", "GMONE");
        using var hero = NewSession(24011, "player", "HERO");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        hero.Attributes = new CharacterAttributes { FormIndex = 0 };

        GameObject issuerGo = NewObject(24010, issuer);
        GameObject heroGo = NewObject(24011, hero);
        issuerGo.TrySet("PKLevel", 1);

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, hero, null, issuerGo);
        ctx = Rebuild(ctx, null, hero, null, issuerGo, heroGo);

        // 10.1 负数 ⇒ BadArgument。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/pkset HERO -1");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.BadArgument, "PkSet 负数 ⇒ BadArgument");

        // 10.2 正常改 PK（改的是目标）。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/pkset HERO 5");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.Applied, "PkSet 正常 ⇒ Applied");
        checks += Assert(heroGo.TryGet("PKLevel", out object? pk) && pk is int pkv && pkv == 5,
            "PkSet 改的是目标的 PKLevel");
        checks += Assert(issuerGo.TryGet("PKLevel", out object? ipk) && ipk is int ipkv && ipkv == 1,
            "PkSet 未改发起者 PKLevel");

        // 10.3 ★ 回帧回显发起者自己的 PKLevel（原版偏差，照抄）。
        checks += Assert(sent.Count == 1, "PkSet 回一帧");
        checks += Assert(sent[0][0] == 0xC1 && sent[0][2] == 0x0D, "PkSet 回的是 0x0D 通知帧");

        return checks;
    }

    // ================================================================
    //  十一、/pkclear（原版 sub_14031F4A0）
    // ================================================================

    private static int VerifyPkClear()
    {
        int checks = 0;

        using var issuer = NewSession(24012, "gm01", "GMONE");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        issuer.Money = 100;

        GameObject issuerGo = NewObject(24012, issuer);
        issuerGo.TrySet("PKLevel", 6);

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, null, null, issuerGo);

        // 11.1 PK ≤ 3 ⇒ BadArgument（原版回 76）。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/pkclear");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.Applied, "PK=6 ⇒ 放行");
        checks += Assert(issuerGo.TryGet("PKLevel", out object? pk) && pk is int pkv && pkv == 3,
            "PKClear 把 PKLevel 置 3");

        // 11.2 费用不足 ⇒ BadArgument（按账号等级 1 收 1000，发起者只有 10）。
        issuerGo.TrySet("PKLevel", 6);
        issuer.Money = 10;
        issuer.Attributes!.FormIndex = 1;
        GmCommandContext paid = Rebuild(ctx, new Dictionary<string, GmCommandContext.GmCommandSettings>(StringComparer.Ordinal)
        {
            ["/pkclear"] = new GmCommandContext.GmCommandSettings
            {
                Switch = true,
                FormCost = [0, 1000],
            },
        });
        paid = Rebuild(paid, null, null, null, issuerGo);
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(paid, "/pkclear");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.BadArgument, "PKClear 费用不足 ⇒ BadArgument");
        checks += Assert(issuer.Money == 10, "PKClear 费用不足未扣钱");

        // 11.3 费用够 ⇒ 扣钱 + 清 PK。
        issuer.Money = 1000;
        GmCommandContext rich = Rebuild(ctx, new Dictionary<string, GmCommandContext.GmCommandSettings>(StringComparer.Ordinal)
        {
            ["/pkclear"] = new GmCommandContext.GmCommandSettings
            {
                Switch = true,
                FormCost = [0, 1000],
            },
        });
        rich = Rebuild(rich, null, null, null, issuerGo);
        GmCommandProtocol.GmDispatchResult r3 = GmCommandProtocol.Dispatch(rich, "/pkclear");
        checks += Assert(r3.Outcome == GmCommandProtocol.GmOutcome.Applied, "PKClear 费用够 ⇒ Applied");
        checks += Assert(issuer.Money == 0, $"PKClear 扣费后 = {issuer.Money}（期望 0）");

        return checks;
    }

    // ================================================================
    //  十二、/blockchat & /unblockchat（原版 sub_14031C0E0 / sub_14031C340）
    // ================================================================

    private static int VerifyBlockChat()
    {
        int checks = 0;

        using var issuer = NewSession(24013, "gm01", "GMONE");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        issuer.Money = 1000;

        GameObject issuerGo = NewObject(24013, issuer);

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, null, null, issuerGo);

        // 12.1 禁言。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/blockchat VICTIM");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.Applied, "BlockChat ⇒ Applied");
        checks += Assert(sent.Count == 1, "BlockChat 回一帧");

        Span<byte> list = issuerGo.Shadow(GmCommandHandlers.BlockedChatListOffset);
        checks += Assert(list[11] == 1, "禁言名单首条占用标志 = 1");
        checks += Assert(Encoding.ASCII.GetString(list[..6]) == "VICTIM", "禁言名单写入名字");

        // 12.2 再禁一个 ⇒ 占第二条。
        GmCommandProtocol.Dispatch(ctx, "/blockchat OTHER");
        checks += Assert(list[23] == 1, "第二条禁言占用标志 = 1");

        // 12.3 解除。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/unblockchat VICTIM");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.Applied, "UnBlockChat ⇒ Applied");
        checks += Assert(list[11] == 0, "解除后占用标志清零");
        checks += Assert(list[23] == 1, "解除只动命中那条");

        return checks;
    }

    // ================================================================
    //  十三、/clearinvent（原版 sub_14031DB20）
    // ================================================================

    private static int VerifyClearInvent()
    {
        int checks = 0;

        using var issuer = NewSession(24014, "gm01", "GMONE");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        issuer.Money = 1000;

        ItemSlot[] inventory = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < inventory.Length; i++)
        {
            inventory[i] = ItemSlot.CreateCleared();
        }

        // 在主背包 12..75 与扩展背包 76..107 各放一件。
        inventory[20].ItemIndex = 1234;
        inventory[80].ItemIndex = 2345;
        inventory[5].ItemIndex = 3456;   // 装备槽 —— 原版不动
        issuer.Inventory = inventory;

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, null, null, null, null, inventory);

        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/clearinvent");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.Applied, "ClearInvent ⇒ Applied");
        checks += Assert(inventory[20].IsEmpty, "主背包 20 号槽已清");
        checks += Assert(!inventory[80].IsEmpty, "★ 扩展背包 80 号槽未被主背包清理波及");
        checks += Assert(!inventory[5].IsEmpty, "★ 装备槽 5 号槽未被清");
        checks += Assert(sent.Count == 2, $"ClearInvent 回两帧（逐槽删除帧 + 成功文案），实际 {sent.Count}");
        checks += Assert(sent.Any(f => f.Length == 5 && f[0] == 0xC1 && f[1] == 0x05 && f[2] == 0x28 && f[3] == 20),
            "ClearInvent 发了 20 号槽的 5B 删除帧");
        checks += Assert(sent.Any(f => f[0] == 0xC1 && f[2] == 0x0D),
            "ClearInvent 回了 0x0D 成功文案");

        // 扩展背包清理：ExtInventory = 1 ⇒ 76..107。
        issuer.Attributes.ExtInventory = 1;
        GmCommandContext ext = Rebuild(ctx, null, null, null, null, null, inventory);
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ext, "/clearextinvent");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.Applied, "ClearExtInvent ⇒ Applied");
        checks += Assert(inventory[80].IsEmpty, "扩展背包 80 号槽已清");
        checks += Assert(!inventory[5].IsEmpty, "扩展背包清理不动装备槽");

        return checks;
    }

    // ================================================================
    //  十四、/money（原版分派器 case 9 内联）
    // ================================================================

    private static int VerifyMoney()
    {
        int checks = 0;

        using var issuer = NewSession(24015, "gm01", "GMONE");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        issuer.Money = 1000;
        issuer.Attributes.Money = 1000;

        List<byte[]> sent = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));

        // 14.1 正常加。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/money 500");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.Applied, "Money ⇒ Applied");
        checks += Assert(issuer.Money == 1500, $"Money 后 = {issuer.Money}（期望 1500）");
        checks += Assert(sent.Count == 0, "★ Money 成功路径不回帧");

        // 14.2 ★ 金额 0 ⇒ 清零（与 SetMoney 的「0 不变」相反）。
        GmCommandProtocol.Dispatch(ctx, "/money 0");
        checks += Assert(issuer.Money == 0, $"★ Money 金额 0 ⇒ 清零（= {issuer.Money}）");

        // 14.3 负数 ⇒ BadArgument + 一条通知。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r3 = GmCommandProtocol.Dispatch(ctx, "/money -1");
        checks += Assert(r3.Outcome == GmCommandProtocol.GmOutcome.BadArgument, "Money 负数 ⇒ BadArgument");
        checks += Assert(sent.Count == 1, "Money 负数回一条通知");

        return checks;
    }

    // ================================================================
    //  十五、/kick 与 /disconnect（原版 sub_14031B120 / sub_140320A20）
    // ================================================================

    private static int VerifyKickAndDisconnect()
    {
        int checks = 0;

        using var issuer = NewSession(24016, "gm01", "GMONE");
        using var hero = NewSession(24017, "player", "HERO");
        issuer.Attributes = new CharacterAttributes { FormIndex = 0 };
        hero.Attributes = new CharacterAttributes { FormIndex = 0 };

        List<byte[]> sent = new();
        List<ClientSession> closed = new();
        GmCommandContext ctx = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm01", "GMONE", 9));
        ctx = Rebuild(ctx, null, hero, null, null, null, null, closed);

        // 15.1 踢人：成功不回帧（原版只记日志）。
        GmCommandProtocol.GmDispatchResult r1 = GmCommandProtocol.Dispatch(ctx, "/kick HERO");
        checks += Assert(r1.Outcome == GmCommandProtocol.GmOutcome.Applied, "Kick ⇒ Applied");
        checks += Assert(sent.Count == 0, "★ Kick 成功路径不回帧");
        checks += Assert(closed.Contains(hero), "Kick 断开了目标会话");

        // 15.2 踢不到人 ⇒ TargetNotFound + 一条通知。
        sent.Clear();
        GmCommandProtocol.GmDispatchResult r2 = GmCommandProtocol.Dispatch(ctx, "/kick NOBODY");
        checks += Assert(r2.Outcome == GmCommandProtocol.GmOutcome.TargetNotFound, "Kick 找不到目标 ⇒ TargetNotFound");
        checks += Assert(sent.Count == 1, "Kick 找不到目标回一条通知");

        // 15.3 /disconnect：成功不回帧 + 断连。
        sent.Clear();
        closed.Clear();
        GmCommandProtocol.GmDispatchResult r3 = GmCommandProtocol.Dispatch(ctx, "/disconnect HERO");
        checks += Assert(r3.Outcome == GmCommandProtocol.GmOutcome.Applied, "Disconnect ⇒ Applied");
        checks += Assert(sent.Count == 0, "★ Disconnect 成功路径不回帧");
        checks += Assert(closed.Contains(hero), "Disconnect 断开了目标会话");

        return checks;
    }

    /// <summary>
    /// ★ G-58②（2026-11-04 一手伪码 sub_14031B120）：/kick 的 72B DEVS 帧面与生产接线。
    /// 帧面判据 = 原文栈块 [0]=56 / [1..4]=72 / [5]=-7 / [6..9]=983057；
    /// DS 侧 CMembPwdCheckHandler 的 req[14]/req[51] 两个读点逐位对上。
    /// </summary>
    private static int VerifyKickDataServerFrame()
    {
        int checks = 0;
        using var issuer = NewSession(24018, "gm02", "GMTWO");
        using var hero = NewSession(24019, "victim", "VICTIM");
        var sent = new List<byte[]>();
        var closed = new List<ClientSession>();
        var dsFrames = new List<byte[]>();
        GmCommandContext plain = NewContext(issuer, sent, new GmCommandProtocol.GmAccountEntry("gm02", "GMTWO", 9));

        GmCommandContext wired = Rebuild(plain, null, hero, null, null, null, null, closed, dsFrames.Add);
        checks += Assert(GmCommandProtocol.Dispatch(wired, "/kick VICTIM secret").Outcome
            == GmCommandProtocol.GmOutcome.Applied, "g58: /kick still applies with the DS uplink wired");
        checks += Assert(dsFrames.Count == 1 && sent.Count == 0,
            "g58: successful /kick emits exactly one DEVS uplink and no client frame");
        byte[] f = dsFrames[0];
        checks += Assert(f.Length == GmCommandHandlers.KickDataServerFrameLength,
            "g58: kick DEVS uplink is 72B");
        checks += Assert(f[0] == GameProtocol.DevsMarker && f[5] == GameProtocol.DevsConstant
            && f[6] == 0x11 && f[8] == 0x0F,
            "g58: head/sub = 0x0F/0x11 with the native DEVS marker and constant");
        checks += Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 72,
            "g58: DEVS length field = 72");
        checks += Assert(BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(10, 2)) == issuer.Id
            && BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(12, 2)) == hero.Id,
            "g58: [10..13] carries issuer and target session ids");
        checks += Assert(GameProtocol.ReadFixedString(f.AsSpan(14, 11)) == "victim"
            && GameProtocol.ReadFixedString(f.AsSpan(40, 11)) == "VICTIM",
            "g58: [14] target account / [40] target name match the DS handler read points");
        checks += Assert(GameProtocol.ReadFixedString(f.AsSpan(51, 20)) == "secret",
            "g58: [51] second command token matches CMembPwdCheck req[51]");
        bool zeroed = true;
        for (int i = 25; i < 40; i++) { zeroed &= f[i] == 0; }
        zeroed &= f[71] == 0;
        checks += Assert(zeroed, "g58: native stack-residue windows are zeroed, not invented state");

        dsFrames.Clear();
        closed.Clear();
        GmCommandContext bare = Rebuild(plain, null, hero, null, null, null, null, closed);
        checks += Assert(GmCommandProtocol.Dispatch(bare, "/kick VICTIM").Outcome
            == GmCommandProtocol.GmOutcome.Applied && dsFrames.Count == 0,
            "g58: host without a DS uplink injects nothing (no dead leg)");

        return checks;
    }

    // ================================================================
    //  工具
    // ================================================================

    private static int Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("[SelfTestGmCommand] 断言失败：" + message);
        }

        return 1;
    }

    private static ClientSession NewSession(int id, string account, string characterName)
    {
        var session = new ClientSession(id, new System.Net.Sockets.TcpClient())
        {
            AccountId = account,
            CharacterName = characterName,
            State = SessionState.InGame,
            Type = SessionType.Player,
        };
        session.Attributes = new CharacterAttributes { FormIndex = 0 };
        return session;
    }

    private static GameObject NewObject(int index, ClientSession session)
    {
        var go = new GameObject(index, session);
        go.TrySet("Connected", 3);
        go.TrySet("Type", (ushort)1);
        return go;
    }

    private static GmCommandContext NewContext(
        ClientSession issuer,
        List<byte[]> sent,
        GmCommandProtocol.GmAccountEntry? gm)
    {
        return new GmCommandContext(issuer)
        {
            GameMasters = gm is null
                ? Array.Empty<GmCommandProtocol.GmAccountEntry>()
                : new[] { gm },
            SendFrame = (_, frame) => sent.Add(frame),
        };
    }

    /// <summary>
    /// 造一个带目标 / 对象 / 日志 / 背包的上下文（各参数可空 ⇒ 不接该项）。
    /// </summary>
    private static GmCommandContext Rebuild(
        GmCommandContext source,
        Dictionary<string, GmCommandContext.GmCommandSettings>? settings = null,
        ClientSession? target = null,
        List<string>? logs = null,
        GameObject? issuerObject = null,
        GameObject? targetObject = null,
        ItemSlot[]? inventory = null,
        List<ClientSession>? closed = null,
        Action<byte[]>? sendToDs = null)
    {
        return new GmCommandContext(source.Issuer)
        {
            GameMasters = source.GameMasters,
            Settings = settings ?? source.Settings,
            DefaultSettings = source.DefaultSettings,
            SendFrame = source.SendFrame,
            Log = logs is null ? source.Log : (m => logs.Add(m)),
            CloseSession = closed is null ? source.CloseSession : (s => closed.Add(s)),
            IssuerObject = issuerObject,
            ResolveTarget = target is null
                ? source.ResolveTarget
                : (name => string.Equals(name, target.CharacterName, StringComparison.Ordinal)
                    ? new GmCommandContext.GmCommandTarget { Session = target, Object = targetObject }
                    : string.Equals(name, source.IssuerName, StringComparison.Ordinal)
                        ? new GmCommandContext.GmCommandTarget { Session = source.Issuer, Object = issuerObject }
                        : null),
            ResolveObject = _ => targetObject,
            MuunInventory = source.MuunInventory,
            SendToDataServer = sendToDs ?? source.SendToDataServer,
        };
    }
}

/// <summary>
/// GM 命令族自测的<b>独立运行入口</b>。
///
/// <para><b>怎么单独跑</b>（不依赖主控把 <see cref="SelfTestGmCommand.Run"/> 挂进 <c>SelfTest.cs</c>）：</para>
/// <code>
/// cd S21-GameServer/src
/// dotnet run --project MuServer.GameServer.csproj ^
///   -p:DefineConstants=GM_SELFTEST_STANDALONE ^
///   -p:StartupObject=MuServer.GameServer.GmCommandSelfTestRunner
/// </code>
/// <para>
/// ★ 之所以要带 <c>-p:DefineConstants</c>：仓库里已存在 <c>Program.Main</c>，
/// 再加一个入口点会触发 <c>CS0017</c>。⇒ 独立入口包在
/// <c>#if GM_SELFTEST_STANDALONE</c> 里，<b>普通构建不受影响</b>。
/// </para>
/// </summary>
internal static class GmCommandSelfTestRunner
{
    /// <summary>独立跑 GM 命令族自测，返回断言条数（失败抛异常）。</summary>
    public static int Run()
    {
        int checks = SelfTestGmCommand.Run();
        Console.WriteLine($"[SelfTestGmCommand] PASSED ({checks} assertions)");
        return checks;
    }
}
