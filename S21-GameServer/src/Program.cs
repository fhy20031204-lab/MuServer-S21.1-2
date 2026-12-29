using System.Text;
using System.Text.Json;

namespace MuServer.GameServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Contains("--character-extension-test", StringComparer.OrdinalIgnoreCase))
        {
            LabyrinthLeagueProtocolTests.Run();
            await IntegrationSelfTest.RunCharacterExtensionSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--numeric-consumer-test", StringComparer.OrdinalIgnoreCase))
        {
            SelfTestNumericConsumers.Run();
            return 0;
        }
        if (args.Contains("--loader-b1-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B1 SELF-TEST PASSED ({SelfTestLoaderB1.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--loader-b2-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B2 SELF-TEST PASSED ({SelfTestLoaderB2.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--loader-b3-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B3 SELF-TEST PASSED ({SelfTestLoaderB3.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--loader-b3b-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B3B SELF-TEST PASSED ({SelfTestLoaderB3b.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--loader-b4-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B4 SELF-TEST PASSED ({SelfTestLoaderB4.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--loader-b5-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B5 SELF-TEST PASSED ({SelfTestLoaderB5.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--loader-b6-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B6 SELF-TEST PASSED ({SelfTestLoaderB6.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--loader-b7-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADER B7 SELF-TEST PASSED ({SelfTestLoaderB7.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--event-item-bag-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"EVENT BAG SELF-TEST PASSED ({SelfTestEventItemBagRoll.Run()} assertions)");
            Console.WriteLine($"EVENT BAG EX SELF-TEST PASSED ({SelfTestEventItemBagEx.Run()} assertions)");
            await IntegrationSelfTest.RunEventItemBagTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--item-grade-option-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"ITEM GRADE OPTION SELF-TEST PASSED ({SelfTestItemGradeOption.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--quest-ds-test", StringComparer.OrdinalIgnoreCase))
        {
            SelfTestQuestKillCount.Run();
            await IntegrationSelfTest.RunQuestKillCountSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--ordinary-item-drop-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"ORDINARY DROP OPTIONS SELF-TEST PASSED ({SelfTestOrdinaryDropOptions.Run()} assertions)");
            await IntegrationSelfTest.RunOrdinaryItemDropTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunOrdinaryItemDropTestAsync(forceExcellent: true).ConfigureAwait(false);
            await IntegrationSelfTest.RunOrdinaryItemDropTestAsync(forceSet: true).ConfigureAwait(false);
            await IntegrationSelfTest.RunOrdinaryItemDropTestAsync(forceSocket: true).ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--monster-ai-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"MONSTER AI AUTOMATA SELF-TEST PASSED ({SelfTestMonsterAiAutomata.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--monster-skill-casting-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"MONSTER SKILL CASTING SELF-TEST PASSED ({SelfTestMonsterSkillCasting.Run()} assertions)");
            return 0;
        }
        if (args.Contains("--event-activity-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"EVENT ACTIVITY SELF-TEST PASSED ({SelfTestEventActivity.Run()} assertions)");
            await IntegrationSelfTest.RunEventEntryLimitDataServerLinkTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunEventClientEntrySocketTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunEventInstanceEntrySocketTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunBloodCastleFileScheduleTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--event-switch-list-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"EVENT SWITCH LIST SELF-TEST PASSED ({SelfTestEventSwitchList.Run()} assertions)");
            await IntegrationSelfTest.RunEventSwitchListPushTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--boss-battle-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"BOSS BATTLE SELF-TEST PASSED ({SelfTestBossBattle.Run()} assertions)");
            await IntegrationSelfTest.RunBossBattleEntrySocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--skill-attack-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunSkillAttackSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--lock-order-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunActionSyncLuaGateLockOrderTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--master-skill-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunMasterSkillTreeSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--guild-frames-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunGuildClientFrameSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        // ★ 2026-11-05 G-43 前置链：0x23/00 五角宝石选项读链端到端（真 socket 假 DS）单测旗标。
        if (args.Contains("--pentagram-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunPentagramJewelSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        // ★ 2026-11-05 取证后补 25 语义轮：GS↔JS 链路族单测旗标（登录应答身份窗/换服/重连）。
        if (args.Contains("--ip-control-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"IP CONTROL SELF-TEST PASSED ({SelfTestClientIpGate.Run()} assertions)");
            await IntegrationSelfTest.RunPacketRateCloseWithoutBanTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunJoinLinkTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--join-link-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunJoinLinkTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--explosion-kill-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunExplosionKillSettlementTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--npc-shop-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunNpcShopSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--warehouse-link-test", StringComparer.OrdinalIgnoreCase))
        {
            await WarehouseIntegrationSelfTest.RunAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunWarehouseIdentityTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--query-manager-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunQueryManagerDataServerLinkTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--ams-ds-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunAmsDataServerSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--chat-repair-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"NOTICE SELF-TEST PASSED ({SelfTestNotices.Run()} assertions)");
            await IntegrationSelfTest.RunChatTestAsync(repairMode: true).ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--chat-ds-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunChatDataServerSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--exds-link-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunExPartyMatchingTunnelTestAsync().ConfigureAwait(false);
            Console.WriteLine("EXDS LINK REGRESSION PASSED");
            return 0;
        }
        if (args.Contains("--shop-profile-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunPersonalShopRegisterTcpTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--personal-shop-test", StringComparer.OrdinalIgnoreCase))
        {
            SelfTestExDataServerLink.Run();
            IntegrationSelfTest.VerifyShopPurchaseWireAndPricing();
            await IntegrationSelfTest.RunPersonalShopRegisterTcpTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopPurchaseSettlementAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopBotPurchaseAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopWithdrawalTcpTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopPurchasePayTypesAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--personal-shop-withdraw-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunShopWithdrawalTcpTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--cross-server-regression", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunExPartyMatchingTunnelTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunJoinMoveTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunGuildDataServerProtocolTestAsync().ConfigureAwait(false);
            await CharacterSaveIntegrationTest.RunAsync().ConfigureAwait(false);
            Console.WriteLine("CROSS-SERVER REGRESSION PASSED");
            return 0;
        }
        if (args.Contains("--guild-ds-self-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunGuildDataServerProtocolTestAsync().ConfigureAwait(false);
            Console.WriteLine("GUILD DS PROTOCOL SELF-TEST PASSED");
            return 0;
        }
        if (args.Contains("--guild-chat-self-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunGuildChatProtocolTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunGuildChatSocketTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--movement-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunMovementFamilyTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--passive-handler-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunPassiveLevelUpHandlerTestAsync().ConfigureAwait(false);
            Console.WriteLine("INTEGRATION passive-handler PASSED: insufficient points preserve slot; success deducts points");
            return 0;
        }
        if (args.Contains("--monster-reward-gap-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunMonsterRewardGapsTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--item-drop-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunOrdinaryItemDropTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--party-experience-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"PARTY EXPERIENCE SELF-TEST PASSED ({SelfTestPartyExperience.Run()} assertions)");
            await IntegrationSelfTest.RunPartyExperienceTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunPartyExperienceTestAsync(renewal: true).ConfigureAwait(false);
            await IntegrationSelfTest.RunPartyExperienceBoundariesTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--party-experience-boundary-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunPartyExperienceBoundariesTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--r05-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunR05SubcodeDispatchTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--chat-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"CHAT SELF-TEST PASSED ({SelfTestChat.Run()} assertions)");
            await IntegrationSelfTest.RunChatTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--mining-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunMiningTestAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunMiningTestAsync(largeBatch: true).ConfigureAwait(false);
            Console.WriteLine("MINING TEST PASSED: 0x4C/00 门阶梯（工具不合=18）→ 8B 进度帧 → 20B 承诺回显；"
                + "0x4C/01 双侧互指核对 → 交付（07/00 逐参：235/[39]数量/owner/末参 8）→ 清场 14B result 3");
            return 0;
        }
        if (args.Contains("--periodic-item-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunPeriodicItemTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--item-serial-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestItemSerial.Run();
            Console.WriteLine($"ITEM SERIAL SELF-TEST PASSED ({checks} assertions)");
            await IntegrationSelfTest.RunItemSerialTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--item-decomposition-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestItemDecomposition.Run();
            Console.WriteLine($"ITEM DECOMPOSITION SELF-TEST PASSED ({checks} assertions)");
            await IntegrationSelfTest.RunItemDecompositionTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--party-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestPartyRewards.Run();
            Console.WriteLine($"PARTY SELF-TEST PASSED ({checks} assertions)");
            await IntegrationSelfTest.RunPartyLifecycleTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--anti-hack-gap-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestAntiHackGaps.Run();
            Console.WriteLine($"ANTI-HACK GAP SELF-TEST PASSED ({checks} assertions)");
            return 0;
        }
        if (args.Contains("--anti-hack-boundary-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestAntiHackBoundaryTable.Run();
            Console.WriteLine($"ANTI-HACK BOUNDARY SELF-TEST PASSED ({checks} assertions)");
            return 0;
        }
        if (args.Contains("--skill-record-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestSkillRecordFields.Run();
            Console.WriteLine($"SKILL RECORD SELF-TEST PASSED ({checks} assertions)");
            return 0;
        }
        if (args.Contains("--monster-spawn-directory-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestMonsterSpawnDirectory.Run();
            Console.WriteLine($"MONSTER SPAWN DIRECTORY SELF-TEST PASSED ({checks} assertions)");
            return 0;
        }
        if (args.Contains("--friend-mail-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunFriendMailCurrencyTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--cross-service-friend-test", StringComparer.OrdinalIgnoreCase))
        {
            string? exdsDll = GetStringArgument(args, "--exds-dll");
            if (string.IsNullOrWhiteSpace(exdsDll))
            {
                Console.Error.WriteLine("--cross-service-friend-test requires --exds-dll <built EXDataServer DLL>");
                return 2;
            }
            await IntegrationSelfTest.RunProductionExDataRosterTestAsync(exdsDll).ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--friend-roster-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunFriendRosterTunnelTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--friend-integration-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunFriendReplyTunnelTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--upstream-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestFriendReplies.Run() + SelfTestUpstreamFrames.Run();
            Console.WriteLine($"UPSTREAM SELF-TEST PASSED ({checks} assertions)");
            return 0;
        }
        if (args.Contains("--trade-lifecycle-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunTradeLifecycleTestAsync().ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--world-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestWorldObjects.Run() + SelfTestMonsterWorld.Run()
                + SelfTestDynamicMapOccupancy.Run() + SelfTestMonsterSpawnDirectory.Run()
                + SelfTestMonsterCombat.Run() + SelfTestMonsterRewards.Run() + SelfTestMonsterProtocol.Run()
                + SelfTestUnifiedViewport.Run()
                // ★ 2026-10-27 复活支：字段序台架（ApplyRespawnFields 的 13 条断言）
                + SelfTestRespawn.Run()
                // ★ 2026-10-27 交易轮：0x24 旗表 / Transaction 可交易列 / A-N3 镜像 / 交易窗容器
                + SelfTestTrade.Run();
            Console.WriteLine($"WORLD SELF-TEST PASSED ({checks} assertions)");
            return 0;
        }
        if (args.Contains("--save-test", StringComparer.OrdinalIgnoreCase))
        {
            SelfTestCharacterSave.Run();
            Console.WriteLine($"SELF-TEST fruit-use PASSED: {SelfTestFruitUse.Run()} checks");
            await CharacterSaveIntegrationTest.RunAsync(GetStringArgument(args, "--save-artifacts")).ConfigureAwait(false);
            return 0;
        }
        if (args.Contains("--lua-gap-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestLuaLoadingGaps.Run() + SelfTestSkillLuaGaps.Run() + SelfTestQuestLua.Run();
            checks += await SelfTestLuaProductionGaps.RunAsync().ConfigureAwait(false);
            Console.WriteLine($"LUA GAP SELF-TEST PASSED: {checks} assertions (RF computed-property gaps are reported separately)");
            return 0;
        }
        if (args.Contains("--lua-object-coverage", StringComparer.OrdinalIgnoreCase))
        {
            string root = GetStringArgument(args, "--script-root") ?? Path.Combine(AppContext.BaseDirectory, "Data", "Scripts");
            string output = GetStringArgument(args, "--output") ?? Path.Combine(Environment.CurrentDirectory, "Lua对象成员覆盖.md");
            File.WriteAllText(output, LuaObjectCoverage.Build(root), new System.Text.UTF8Encoding(false));
            Console.WriteLine($"Lua object coverage written: {Path.GetFullPath(output)}");
            return 0;
        }
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            SelfTest.Run();
            SelfTestCharacterSave.Run();
            Console.WriteLine($"SELF-TEST fruit-use PASSED: {SelfTestFruitUse.Run()} checks");
            // ★ 2026-11-05 缺口修复轮承重断言（入场限次并发 / 槽重建与装载非法数分账 / AI Rule 判界列）。
            Console.WriteLine($"SELF-TEST gap-repair-20261105 PASSED: {SelfTestGapRepair20261105.Run()} checks");
            Console.WriteLine("SELF-TEST PASSED: character-save fields, shared live state, and DB25 inventory codec");
            return 0;
        }

        if (args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunAsync().ConfigureAwait(false);
            return 0;
        }

        if (args.Contains("--golden-test", StringComparer.OrdinalIgnoreCase))
        {
            return FrameGolden.RunCommand(GetStringArgument(args, "--golden-file"), Console.Out);
        }

        // ★ 第九十八轮（2026-10-23）：GM 命令族台架**独立**入口。
        //   原设计用 `-p:StartupObject=...` + `-p:DefineConstants=GM_SELFTEST_STANDALONE`，
        //   但 **StartupObject 是全局属性** ⇒ 会被传递到引用项目 `Common/Protocol`
        //   （它是类库）⇒ CS2017「如果生成模块或库，则无法指定 /main」⇒ **该方式根本编不过**。
        //   ⇒ 改为命令行开关：无需改入口点、无需额外编译符号，普通构建不受影响。
        if (args.Contains("--gm-self-test", StringComparer.OrdinalIgnoreCase))
        {
            int checks = SelfTestGmCommand.Run();
            Console.WriteLine($"[SelfTestGmCommand] PASSED ({checks} assertions)");
            return 0;
        }

        // ★ 2026-10-18：数据面审计 —— 把「缺件 = 静默空转」变成「启动即报」。
        //   17 个 ResolveDataPath 配置项逐个解析 + 代别可疑检测；退出码即门。
        if (args.Contains("--data-audit", StringComparer.OrdinalIgnoreCase))
        {
            return DataAudit.Run(GetStringArgument(args, "--config"));
        }

        GameOptions options = GameOptions.Load(Path.Combine(AppContext.BaseDirectory, "GameServer.ini"));
        // ★ 2026-10-29：GameServer.ini 的 CommonConfigPath 此前只被读进 GameOptions、零消费
        //   （告警却叫用户改它）⇒ 配了不生效。现在真按它解析，相对路径取 BaseDirectory。
        string configuredCommonPath = string.IsNullOrWhiteSpace(options.CommonConfigPath)
            ? "GameServerInfo - Common.dat" : options.CommonConfigPath;
        string commonConfigPath = GetStringArgument(args, "--config")
            ?? (Path.IsPathRooted(configuredCommonPath)
                ? configuredCommonPath
                : Path.Combine(AppContext.BaseDirectory, configuredCommonPath));
        // ★ 2026-10-27（A-N4）：Common.dat 缺件从「静默取代码缺省」改为**启动期显式告警**。
        //   原生 sub_14044FB10 对全部倍率键的 GetPrivateProfileIntA 第三参都是 0（shard_017 亲取）
        //   ⇒ 缺件时组队经验、大师经验、掉落/金币倍率统统为 0，而进程照常起、玩家照常进。
        //   这是本轮多赛季复核里最隐蔽的一条：算式全对，乘数为 0。
        //   不 exit —— 台架与 --run-for-ms 共用本入口，GS 不做 DS 那种 exit 2；
        //   但要让它在 stderr 与日志里都显眼，不能只留一行 Info。
        bool commonConfigPresent = File.Exists(commonConfigPath);
        GameServerConfig config = GameServerConfig.Load(commonConfigPath);
        if (!commonConfigPresent)
        {
            Console.Error.WriteLine(
                "[CONFIG][DEGRADED] GameServerInfo - Common.dat 不存在：" + commonConfigPath + Environment.NewLine +
                "  将全部使用原生缺省值（原生缺省多为 0）⇒" + Environment.NewLine +
                "   · PartyGeneralExperience1..5 / PartySpecialExperience1..5 = 0 ⇒ **组队经验恒 0**" + Environment.NewLine +
                "   · AddMasterExperienceRate_AL0..3 = 0 ⇒ **大师经验恒 0**（配合 MasterSkillTree 缺省 false，大师支整条不走）" + Environment.NewLine +
                "   · AddExperienceRate_AL0..3 / MoneyAmountDropRate_AL0..3 = 0 ⇒ 无额外经验/金币加成" + Environment.NewLine +
                "   · MonsterSetBaseMaps 默认 all（目录扫描全部 NNN - *.xml）；MasterSkillTree / PartyRenewelExpBonus 取 false" + Environment.NewLine +
                "  修法：确认 Data\\GameServerInfo - Common.dat 已随构建复制到本目录（csproj 已登记），" +
                "或用 GameServer.ini 的 CommonConfigPath 指向真件；模板见 src\\GameServerInfo - Common.dat.example。");
        }

        using var log = new ServerLog(AppContext.BaseDirectory);
        if (!commonConfigPresent)
        {
            log.Warn("[CONFIG][DEGRADED] Common.dat missing ⇒ party/master experience and drop rates run at native defaults (0). See stderr for the full list.");
        }
        using var cancellation = new CancellationTokenSource();
        string stopRequestPath = Path.Combine(AppContext.BaseDirectory, "runtime", "stop.request");
        TryDelete(stopRequestPath);
        int? runForMilliseconds = GetInt32Argument(args, "--run-for-ms");
        if (runForMilliseconds is > 0)
        {
            cancellation.CancelAfter(runForMilliseconds.Value);
        }

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        Task stopMonitor = Task.CompletedTask;
        try
        {
            await using var host = new GameServerHost(config, options, log);
            stopMonitor = MonitorStopRequestAsync(stopRequestPath, log, cancellation);
            await host.RunAsync(cancellation.Token);
            return 0;
        }
        catch (Exception exception)
        {
            log.Warn("Fatal: " + exception);
            WriteFatalStatus(exception);
            return 1;
        }
        finally
        {
            cancellation.Cancel();
            try
            {
                await stopMonitor.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            TryDelete(stopRequestPath);
        }
    }

    private static string? GetStringArgument(string[] args, string name)
    {
        for (int index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static int? GetInt32Argument(string[] args, string name) =>
        int.TryParse(GetStringArgument(args, name), out int value) ? value : null;

    private static async Task MonitorStopRequestAsync(
        string path,
        ServerLog log,
        CancellationTokenSource cancellation)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellation.Token).ConfigureAwait(false))
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                log.Info("Graceful stop requested by local control panel.");
                cancellation.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void WriteFatalStatus(Exception exception)
    {
        try
        {
            string runtimeDir = Path.Combine(AppContext.BaseDirectory, "runtime");
            Directory.CreateDirectory(runtimeDir);
            string path = Path.Combine(runtimeDir, "status.json");
            var status = new
            {
                state = "exited",
                reason = "fatal",
                exitCode = 1,
                error = exception.GetType().Name + ": " + exception.Message,
                pid = Environment.ProcessId,
                updatedUtc = DateTime.UtcNow,
            };
            File.WriteAllText(path, JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // best-effort; the host already logged the fatal error.
        }
    }
}
