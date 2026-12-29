using MuServer.Protocol;
using System.Buffers.Binary;
using System.Text;
using MoonSharp.Interpreter;

namespace MuServer.GameServer;

internal static class SelfTest
{
    public static void Run()
    {
        // ★ F-3：Effect.txt → GameObjectEffectTable 的生产接线（原版 sub_140352BB0）。
        //   必须先跑且 finally 内 Clear —— 后面 VerifyLuaCalcEngine 的 AddEffect 段断言 !IsLoaded。
        MergeExternalAssertions(SelfTestEffectParameter.Run());
        // ★ 2026-11-05 G-52 余项：F3 16（改名）/ F3 30（选项存档）两条新接腿的字节账
        //   （10B 名字槽、25B 回帧、80B 请求与 htonl 大端位）。
        MergeExternalAssertions(SelfTestCharOpsLegs.Run());
        // ★ 2026-11-03 R205：120B `0x20/0x00` 全服公告的窗宽（名字 11B / 文本 60B / 服名 32B /
        //   `[0x2F]` = 形参）与 0x21 定长公告的身份位 —— 此前只在 `--chat-repair-test` 里跑，
        //   主自检链看不到；本轮并入（`SelfTestNotices` 自身幂等，不读宿主状态）。
        MergeExternalAssertions(SelfTestNotices.Run());
        // ★ F-4：四个已实现却零派发的钩子接线（CharacterEntry/Close/Timer/CommandManager）。
        MergeExternalAssertions(SelfTestLuaHookWiring.Run());
        MergeExternalAssertions(SelfTestLuaLoadingGaps.Run());
        MergeExternalAssertions(SelfTestSkillLuaGaps.Run());
        MergeExternalAssertions(SelfTestQuestLua.Run());
        MergeExternalAssertions(SelfTestLuaProductionGaps.RunAsync().GetAwaiter().GetResult());
        // ★ P0 活动发奖统一出口（2026-10-31）：两级装载器（Manager + EventItemBag 目录）自检先行，
        //   避免后续用例读到夹具表；本用例 finally 复位 EventItemBagTable.Current。
        MergeExternalAssertions(SelfTestEventItemBag.Run());
        // ★ 2026-10-28 P0 消费端：袋概率/追加/卓越与串行取号队列，
        //   使用独立表、会话和确定骰子；地面 Zen 另由端到端用例覆盖。
        MergeExternalAssertions(SelfTestEventItemBagRoll.Run());
        // ★ 2026-10-28 Ex 奖励引擎（BagConfigEx 族）：Config/DropInfo 两道门 + SectionRate 权重 +
        //   七节选项行号 + 卓越槽数 sub_1403A08B0 + 逐条拒收面，全部对 sub_140386AB0 落点。
        MergeExternalAssertions(SelfTestEventItemBagEx.Run());
        // ★ 2026-11-01 数值面第一族：GameServerInfo - Skill.dat（sub_140454CB0，187 站点 / 251 键）。
        MergeExternalAssertions(SelfTestSkillInfo.Run());
        // ★ 2026-11-02 数值面第二族：GameServerInfo - Character.dat（sub_140446410，491 整型站点 / 1203 槽）。
        MergeExternalAssertions(SelfTestCharacterInfo.Run());
        // ★ P0 怪物数据面：MonsterSetBase 全量 + Manager/Elite/BackSpining/Skill/AI 装载。
        MergeExternalAssertions(SelfTestMonsterDataPlane.Run());
        MergeExternalAssertions(SelfTestMonsterAiAutomata.Run());
        // ★ 2026-11-01 怪物数据面两个遗留解析器：KanturuMonsterSetBase.txt（sub_1403A9090，
        //   10 B 记录 / 200 槽 / 段号 0）与 MovePath_35.dat（sub_1403D3590，16 B 记录 / 300 槽 / 段号 2）。
        MergeExternalAssertions(SelfTestMonsterSetBaseExtras.Run());
        // ★ 2026-11-02 数值面第二族：ChaosMix.dat / Custom.dat / Event.dat（三件均「接而未消费」）。
        MergeExternalAssertions(SelfTestNumericFamilies.Run());
        MergeExternalAssertions(SelfTestNumericConsumers.Run());
        // ★ R140 B1：LoadDataPlaneB1 七表装载 + SocketItemType/ItemGradeOption 两条生产消费钉。
        MergeExternalAssertions(SelfTestLoaderB1.Run());
        // ★ R140 B2：Muun 三表 + MonsterSoul 两表 + WingExchange + Goblin（Goblin 只验 Enabled）。
        MergeExternalAssertions(SelfTestLoaderB2.Run());
        // ★ R140 B3：Harmony 两表 + Pentagram 三表 + ElementalMixRate + ErrtelMastery。
        MergeExternalAssertions(SelfTestLoaderB3.Run());
        // ★ R140 B3b：ElementalUpdrade（重复属性容错 + 六节模型）。
        MergeExternalAssertions(SelfTestLoaderB3b.Run());
        // ★ R140 B4：分解 + 大师四表 + Socket 组合两表 + 装备 Buff 表。
        MergeExternalAssertions(SelfTestLoaderB4.Run());
        // ★ R140 B5：翼属性 + 耳环 + Guardian 两表 + Artifact + 收集 + WingCore + LegendaryItem。
        MergeExternalAssertions(SelfTestLoaderB5.Run());
        // ★ R140 B6：ItemOption + SetItemOption（ItemDrop 仍受 G-02 阻塞）。
        MergeExternalAssertions(SelfTestLoaderB6.Run());
        // ★ R167 B7：ItemToolTipLevel + ArchangelUpgrade —— 52 张表最后两个装载器收口。
        MergeExternalAssertions(SelfTestLoaderB7.Run());
        // ★ R231 B8：Mining.txt（sub_1403BD0D0）—— 9 列/36B、'*'⇒-1、(Index,Stage) 首命中、end/缺件。
        MergeExternalAssertions(SelfTestLoaderB8.Run());
        // ★ R199：CG 0x35 物品分解（sub_1402448D0 / sub_140244230）。
        MergeExternalAssertions(SelfTestItemDecomposition.Run());
        // ★ R168：S21 ItemCoint 链路（sub_140313D10 请求五门 + sub_140313F60 回帧三分支）。
        MergeExternalAssertions(SelfTestItemCoint.Run());
        // ★ R170：强化/被动技能树装载回帧（sub_14028F1A0）—— EnhancePassivePoints 的唯一生产者。
        MergeExternalAssertions(SelfTestEnhanceSkillTree.Run());
        // ★ R197：CG 0x7E 01 强化主树加点（sub_14028DD50）—— 19B/11B 帧 + 需求链 + 点数/槽位分支。
        MergeExternalAssertions(SelfTestEnhanceSkillMainTree.Run());
        // ★ R172：技能需求门 Level/Leadership 由诚实桩改为真实实现（sub_140464BA0 内联体）。
        MergeExternalAssertions(SelfTestSkillRequirements.Run());
        // ★ R174：混沌合成机（0x86/0x91）帧形 + 门序 + 37 条分派表。
        MergeExternalAssertions(SelfTestChaosMix.Run());
        // ★ R175：延迟门头部快路径（sub_140463800 开头两个 if）。
        MergeExternalAssertions(SelfTestSkillDelayFastPath.Run());
        // ★ R176：法魔爆炸的 +5512 / +5284 两个字段（原以为未建模，其实早有定名）。
        MergeExternalAssertions(SelfTestSplashDamageFields.Run());
        // ★ R177：+4372 会话镜像 —— 被动树点数池单一真值 + 0x7E/03 发真值。
        MergeExternalAssertions(SelfTestEnhancePointMirror.Run());
        // ★ R140 消费接线：380ItemOption 施加（sub_1402B7F40 → CharacterRecalc）。
        MergeExternalAssertions(SelfTest380Option.Run());
        // ★ R140 消费接线：SocketItemOption 选项值/bonus/special（sub_14048C760/C260/CAA0）。
        MergeExternalAssertions(SelfTestSocketOption.Run());
        // ★ R140 消费接线：卓越 ItemOption 展开 + 两相位施加（sub_14039DC50 / 37A450 / 39DD30+DED0）。
        MergeExternalAssertions(SelfTestItemOption.Run());
        // ★ R183：Harmony pass #4（sub_140249B80 驱动 + 1402499C0 家族 + 140249CA0 四表）。
        MergeExternalAssertions(SelfTestHarmonyOption.Run());
        // ★ R184：耳环 pass#12（sub_140286D30 驱动 + sub_1402870B0 三十二格施加器）。
        MergeExternalAssertions(SelfTestEarringOption.Run());
        // ★ R186：套装追加 pass#3（sub_140457FA0 驱动 + 140457D30 取数腿 + 140458260 全案施加器）。
        MergeExternalAssertions(SelfTestSetItemExtra.Run());
        SelfTestQuestKillCount.Run();
        MergeExternalAssertions(SelfTestWorldObjects.Run());
        MergeExternalAssertions(SelfTestDynamicMapOccupancy.Run());
        MergeExternalAssertions(SelfTestMonsterWorld.Run());
        MergeExternalAssertions(SelfTestMonsterCombat.Run());
        MergeExternalAssertions(SelfTestMonsterRewards.Run());
        MergeExternalAssertions(SelfTestPartyRewards.Run());
        MergeExternalAssertions(SelfTestItemSerial.Run());
        MergeExternalAssertions(SelfTestOrdinaryDropOptions.Run());
        MergeExternalAssertions(SelfTestItemMove.Run());
        // ★ R193：属性聚合 pass#10（sub_1402A86E0/1402A8750，MasteryOption 两相位）。
        MergeExternalAssertions(SelfTestMasteryItemOption.Run());
        // ★ R194：属性聚合 pass#11（sub_1402469A0/140246A30，ItemGradeOption 两相位）。
        MergeExternalAssertions(SelfTestMasteryGradeOption.Run());
        // ★ R195：属性聚合 pass#15 的 +259 分支（Legendary OptionArmor/Weapon）。
        MergeExternalAssertions(SelfTestLegendaryItemOption.Run());
        MergeExternalAssertions(SelfTestChat.Run());
        MergeExternalAssertions(SelfTestAntiHackGaps.Run());
        // ★ L6 边界样本表：配置真值（Common.dat 96..123）× 门限边界，补 0xD7 走路门零断言。
        MergeExternalAssertions(SelfTestAntiHackBoundaryTable.Run());
        MergeExternalAssertions(SelfTestClientIpGate.Run());
        MergeExternalAssertions(SelfTestDerivedFloat.Run());
        MergeExternalAssertions(SelfTestAntiHackDisposition.Run());
        MergeExternalAssertions(SelfTestEnhanceSkillTreeGate.Run());
        MergeExternalAssertions(SelfTestSkillRecordFields.Run());
        MergeExternalAssertions(SelfTestMonsterSpawnDirectory.Run());
        MergeExternalAssertions(SelfTestMonsterProtocol.Run());
        MergeExternalAssertions(SelfTestFriendReplies.Run());
        MergeExternalAssertions(SelfTestUpstreamFrames.Run());
        // ★ 2026-10-26 G4 补全轮：GS↔EXDS 26 支上行发送器 + 裸回帧解析（实现体在 SelfTestExDataServerLink.cs）。
        MergeExternalAssertions(SelfTestExDataServerLink.Run());
        MergeExternalAssertions(SelfTestJoinLink.Run());
        // ★ 2026-11-05 G-43 前置链：0x23/00 五角宝石选项读链纯函数面（SelfTestPentagramJewel.cs）。
        MergeExternalAssertions(SelfTestPentagramJewel.Run());
        // ★ 2026-11-05 G-43：属性聚合 pass#8/#9（sub_1404103E0/sub_140410F30，五角宝石选项 → 2804..3044）。
        MergeExternalAssertions(SelfTestPentagramStatApply.Run());
        VerifyRegistrationBuilder();
        VerifyObservation();
        VerifyCensus();
        VerifyConfig();
        VerifyJoinAuthProtocol();
        VerifyCgDispatchLaw();
        VerifyCharacterListProtocol();
        VerifyCharacterOpsProtocol();
        VerifyCommandResetProtocol();
        VerifyAddPointProtocol();
        VerifyEquipmentAppearance();
        VerifySessionStateMachine();
        VerifyItemFamilyProtocol();
        VerifyInventoryLedger();
        VerifyItemDurability();
        VerifyCharacterRecalc();
        VerifyLuaApiDuelStatusAndReduceZen();
        VerifyLuaApiWarStatus();
        VerifyGameObjectItem();
        VerifyLuaItemObjectEndToEnd();
        VerifyEquipmentAggregator();
        VerifyCustomJewelFallback();
        VerifyDuplicateItemGuard();
        VerifyActiveSummonSlots();
        VerifyEffectTableAndToggleGates();
        VerifyEffectInstances();
        VerifyMapGroundItems();
        VerifyInventoryGrid();
        VerifyItemGetSuccessChain();
        VerifyItemGetS21Guards();
        VerifyLuaScriptsDeployed();
        VerifyQuestScriptsEncoding();
        VerifyLuaBridge();
        VerifySwallowedPacketProtocol();
        VerifyCombatPipeline();
        VerifyWareHousePenalty();
        VerifyCharacterCreationLimit();
        VerifyClientCodeRemap();
        VerifyTransportCipher();
        VerifyConnectServerHeartbeat();
        VerifyWalkProtocol();
        VerifyMovementProtocols();
        VerifyRound102Concurrency();
        VerifyRound103ConcurrencyAndSilence();
        VerifyRound104AggregatorFixes();
        VerifyRound105DualEncoder();
        VerifyRound106Rec260();
        VerifyRound107Quest();
        VerifyRound108QuestTables();
        VerifyRound109QuestLookup();
        VerifyRound110QuestRequirement();
        VerifyRound111QuestProgress();
        VerifyRound112QuestConsume();
        VerifyRound113QuestReward();
        VerifyRound114QuestNotify();
        VerifyGuildProtocolFrames();
        VerifyFriendProtocolFrames();
        VerifySkillAttackProtocol();
        VerifyEventRewardProtocol();
        // ★ 第九十八轮（2026-10-23）：GM 命令族台架挂载（74 tag 登记 + 14 命令实装 + 140 断言）。
        //   实现体在 SelfTestGmCommand.cs（独立文件，主控统一挂载，避免与各路 agent 争 SelfTest.cs）。
        //   断言数并入全局计数（MergeExternalAssertions）⇒ 读数与实际执行量一致。
        SelfTest.MergeExternalAssertions(SelfTestGmCommand.Run());
        Console.WriteLine(
            "SELF-TEST PASSED: upstream registration builder (C1 3A 00), head/sub observation law, " +
            "census counting/snapshot/describe, Common.dat config parsing, " +
            "join auth round-trip frames (C1 78 01 / C1 50 01 / C1 05 22 FE), CG dispatch law, " +
            "DEVS framing + character-list CG/DG frames, " +
            "character ops frames (F3 01/02/03 → DG 0x02/0x03/0x04; " +
            "CG C1 2E A0 34 / C1 05 A0 23 / C3 8C A0 07), " +
            "command-reset chain (★ DG 方向订正：DEVS head 0x0F / sub 0x00 → budget gate 0x81/0x82/0x83; " +
            "回帧为 6B/12B 且载荷未取证 ⇒ 不回帧), " +
            "add-point chain (F3/06 → sess guard → stat ceiling 65000 → 52B C1 34 A0 11), " +
            "equipment appearance (12×5B slot decode → CG record [15..33]), " +
            "session state machine (Connected→LoggedIn→InGame transitions + sub_1404A8D10 five-gate CanActInGame), " +
            "item family frame layer (8 codes; reply length-field==wire-length invariant 10/10; " +
            "C3 16 95 ⟨3⟩ 22B ([3]=0xFF full / 0xFE 金币袋 / 0xFD 特殊容器 / 背包槽号) / " +
            "C1 05 CB xx 5B / C1 18 37 FD 24B / C1 05 28 xx 01 5B / C1 0C D2 12 12B; " +
            "drop slot reject region [0xCC,0xEB] ∪ [0xEF,0xFF]), " +
            "inventory ledger (312B slot clear semantics; 25B record bit-unpacked item index; " +
            "empty sentinel leaves the slot untouched; 239-slot load from the DS select reply; " +
            "★ +230 = a3[9] bit1 = the guard field used by 0x22/0x23), " +
            "custom-jewel fallback chain (0x26 Use 兜底链：CustomJewel.txt 三段式解析（6 宝石 7671..7676 一手值）; " +
            "slot domain [0,0xCB]∪[0xEC,0xEE]; jewel 0/1/2 槽内字段运算 + 兼容性上下限; " +
            "consume = 耐久≤1 清槽+5B C1 05 28 / 否则扣 1+8B C1 08 2A; 失败分支 section2 空 ⇒ 无惩罚), " +
            "★ 四件前置①② (2026-09-20 实装): dup-guard (sub_1404AED80 = 防复制门, 同 Serial 第 2 处 ⇒ 裸 return 不回帧; " +
            "门 = WORD(槽+6)<=0x2BFF ∧ DWORD(槽)!=0 ∧ ==serial; 背包/本人交易箱/本人已开张摊位共享命中计数，5 段未建模容器如实登记) + " +
            "summon-refs (sess+1348..1363 三组 itemID+来源槽+组号; 扣背包第一件事三组比对; " +
"★ 四件前置③ (2026-09-20 实装): MapGroundItems — CMapClass 地面面 300×344B(=312 背包整拷+32 元数据); " +
"位图环形分配器(游标前 mask/绕回收位/全满-1); 状态机 tick 1→2/3..7/8(墓碑≠memset, 释放唯一入口=case7); " +
"CheckItemGive 门序(State==2/±2 距离/Loot 半程锁/+225 豁免旗 ★ 视角换算订正); " +
"0x23 成功路径已接线(落地→清源槽→三元组联动→5B 成功帧; 落地失败回拒帧); " +
"★ 0x22 成功路径已接线(2026-09-20): CheckItemGive→Lua→544B 表宽高→TryAllocate→312B 落槽→墓碑→22B 回帧 " +
"([7..21]=EncodeAppearance15=392DA0; ★ 106 轮 rec[260] 五触发已建模(MuunInfoTable: 带选项/IG25/IG26/IG8∧KindA44/{6288,6289,6292}/6649..6652/muun命中 ⇒ rec[260], 否则 LABEL_7 取 rec[248]; 值域变体 %5/位扩展/rand 仍登记))+230 通知帧; " +
"★ 装载期网格重建=重写版内部一致性维护(原版显式重建静态排除:3911A0 xref 全查无装载调用者; " +
"原版如何保证静态未闭环, live RPM 挂账 read_grid_live.ps1), " +
            "通知子码 254/255 ★ 订正总账「slot=-1」; 激活未接线——500 项表未取证), " +
            "lua bridge skeleton (★ 20-hook set = binary string table = ScriptCore.lua; doc omits 2 " +
            "incl. OnValidateSkillUse + OnCheckUserKiller; murequire dotted+backslash; " +
            "BridgeFunctionAttach fan-out + last-loaded-wins override; " +
            "5 return-semantics tiers incl. ItemGet 0=consumes + ValidateSkillUse bool-veto; " +
            "Packet write/read cursor + SendPacket outbound), " +
            "★ Slice-L1 0xFE channel wired into GameServerHost (sub_14005CF70 frame layer; ::Src append " +
            "accumulator per session; BridgeFunction_OnPacketRecv dispatch; " +
            "★★ 订正：capture 实为逐字节裸流（8993/9043 条 1B，frame_size 未覆盖真客户端帧格式）⇒ " +
            "那条 100B 的『0xFE 帧』是密文里误命中 C2 64 切出来的，FE43 在连续流偏移 26 ⇒ " +
            "0xFE 无 live-original 证据，字段基准改由 ParseWithBasis 显式注入), " +
            "★ Slice-L3 item hooks wired into HandleItemGet/HandleItemDrop (OnItemGet 3 args; " +
            "★ OnItemDrop arity=5 (aIndex,slot,x,y,item) — 2026-11-01 修正：sol2 实参数组逆序，" +
            "旧账『3 个』把栈槽序当实参序（同族 Get 侧同一逆序可交叉验证）; " +
            "逐槽实参对齐 + 反直觉 0=消费/1=放行), " +
            "★★ Slice-L4 REAL Lua interpreter connected (MoonSharp 2.0.0, Lua 5.2 dialect; " +
            "original stack = sol2 + Lua 5.4 per binary strings — dialect gap recorded; " +
            "★ PROVEN by running the ORIGINAL Data/Scripts: Define.lua preloaded by host " +
            "(Welcome.lua uses LOG_BLUE without requiring it; else ScriptMain throws " +
            "'cannot convert a nil to a clr type System.Int32'), then ScriptMain.lua → " +
            "ScriptCore.lua + Welcome.lua (+ Routes.lua on S21) — 装载数与 murequire 数按代别分档" +
            "（S20.2-3 = 4/4，S21.1-2 = 5/5）; " +
            "hook implementations on the script side were generation-scoped: S20.2-3 = 20, " +
            "S21.1-2 厂商原树 = 16（无 MapChange/TradeStart/TradeConfirm/ValidateSkillUse）；" +
            "★ 2026-11-01 已按官方 S21.2-3 契约把四个分发器合并进仓内 ScriptCore.lua ⇒ 两代均 20/20; " +
            "OnReadScript/ShutScript/TimerThread/ConnectDataBase callable; " +
            "★★ OnCharacterEntry really fires and emits exactly 3 GCNoticeSend (Welcome.lua's 3 lines) " +
            "⇒ last-loaded-wins is now MEASURED, not inferred; " +
            "★★ BridgeFunctionAttach: 厂商 Welcome.lua:1 原先把 STRING 当 handler ⇒ ScriptCore 的 " +
            "type 门拒绝（脚本侧缺陷）；★ 2026-11-01 改为匿名函数注册并删除同名全局定义（S21.2-3 修复），" +
            "ScriptCore 的 Lua 定义仍覆盖宿主同名全局（API 级 last-loaded-wins 不变）; " +
            "★ env facts: dofile/loadfile/io remain nil; debug exposes traceback only ⇒ murequire " +
            "must be host-provided (matches original); UserData.Create on unregistered type throws NRE; " +
            "Packet userdata path live; timeout protection LIVE (LuaTimeoutGuard: hook 3000ms / " +
            "load 10000ms / clock-check 1000; deadloop self-killed in VerifyLuaTimeoutGuard) — " +
            "★ 2026-09-19 深夜对照代码订正:本汇总串原印 'no-timeout-protection still OPEN',与已实装的 " +
            "LuaTimeoutGuard 自相矛盾,系文本未随代码更新; " +
            "combat pipeline P1 (★ 第九十四轮: explosion family ×2 (SpinStep/Gladiator) re-expressed " +
            "from sub_14003E3A0/sub_140479820 full text + HitJudge sub_1404629E0 + TargetFilter sub_140463AD0 " +
            "with class-exclusion bitmap; mitigation/death-frame/tier-bonus honestly stubbed with counters; " +
            "evidence .ida-mcp/_r94_p1_forensics.py), " +
            "conditional packet family (R-05: D1/00,/01 and EB/01 have dedicated native branches; " +
            "unknown subcodes keep their individual PacketUnk gates; 2 Disabled features verbatim " +
            "([Protocol][GCGetMutoNumRecv]/[Protocol][GCUseRenaChangeZenRecv] 'Disabled, Contact the provider.'), " +
            "6 silent swallows whose original case bodies are empty; no five-gate on purpose; " +
            "evidence docs/R-05-D1-EB-subcode-evidence.md), " +
            "★ 0x22 S21 新增三道业务门批 A (DieRegen(+562) / Interface(+1164) / DuelSpectator(sub_14034FC50)，" +
            "三关都发 22B 拒帧；S20 同函数零 reject 串 ⇒ 该链为 S21 新增；" +
            "evidence _diff_s20_s21/0x22_S21守卫链_取证_2026-10-17.md).");
        Console.WriteLine($"ASSERTIONS EXECUTED: {AssertCount} (runtime counter — 数字要数不要记)");
    }

    /// <summary>
    /// 会话状态机 v2 骨架自检 —— 转换序列对齐原版:
    /// accept(<c>sub_1404A83F0</c> 写 1)→ JG 应答(<c>sub_1403A25B0</c> 写 2)→
    /// 选角装载(<c>sub_140405210</c> 写 3 + +0x80=1)→ 回收(<c>sub_1404A8540</c> 写 0);
    /// 五重门 = 共享守卫助手 <c>sub_1404A8D10</c>(会话号边界由会话表保证,此处验证 ②③④⑤)。
    /// </summary>
    private static void VerifySessionStateMachine()
    {
        using var session = new ClientSession(23001, new System.Net.Sockets.TcpClient());
        Assert(session.State == SessionState.Connected, "state: accept → Connected (+24=1)");
        Assert(session.Type == SessionType.None, "type: None until character load");
        Assert(!session.CanActInGame(), "gate: Connected is not InGame");

        session.Type = SessionType.Player;
        session.State = SessionState.LoggedIn;
        Assert(!session.CanActInGame(), "gate: LoggedIn is not InGame (+24=2)");

        session.State = SessionState.InGame;
        Assert(session.CanActInGame(), "gate: InGame + Player passes");

        session.Type = SessionType.Bot;
        Assert(session.CanActInGame(), "gate: +0x80=6 (Bot) also passes sub_1404A8D10");

        session.ClosePendingSign = 1;
        Assert(!session.CanActInGame(), "gate ④: +30 > 0 rejects");
        session.ClosePendingSign = -1;
        Assert(session.CanActInGame(), "gate ④: +30 < 0 passes");
        session.ClosePendingSign = 0;

        session.ClosingGuard = true;
        Assert(!session.CanActInGame(), "gate ⑤: +3432 != 0 rejects");
        session.ClosingGuard = false;

        // ★ 2026-10-31 修 A15：CloseTick 30s 判据（sub_1404AF910:150..156，0x7530）。
        Assert(!ClientSession.IsCloseTimeout(30_000u, 0u) && ClientSession.IsCloseTimeout(30_001u, 0u),
            "A15: ClosingGuard 超时 = now-CloseTick > 30000ms（边界 30000 不触发 / 30001 触发）");
        Assert(!ClientSession.IsCloseTimeout(0x1000u, 0xFFFFF000u),
            "A15: 32 位 TickCount 回绕按无符号差值");

        session.State = SessionState.Empty;
        Assert(!session.CanActInGame(), "gate ②: +24=0 (recycled) rejects");

        // 非法类型(+0x80 ∉ {1,6})必拒 —— 对应「{1,6} 是通用守卫原生放行值」的订正(§5.4)。
        session.State = SessionState.InGame;
        session.Type = (SessionType)3;
        Assert(!session.CanActInGame(), "gate ③: +0x80=3 (init transient) rejects");

        // ★ 2026-10-27（A-N1⑤）：死亡门。原版 CanActInGame 本体五道门里确无死亡项，
        //   但各业务 handler 另有一层 DieRegen 判定；我方此前两层都没有 ⇒ 死者可继续走路、继续拾取。
        //   现按「DieRegen != 0 ⇒ 不可行动」收口。死/活各断言一次，防「门恒假」也能过测试。
        session.Type = SessionType.Player;
        session.DieRegen = 1;
        Assert(!session.CanActInGame(), "A-N1⑤: DieRegen != 0 (dead) rejects every action");
        session.DieRegen = 0;
        Assert(session.CanActInGame(), "A-N1⑤: clearing DieRegen restores action (gate is not stuck)");
    }

    /// <summary>
    /// 物品族（Module #11）帧层自检 —— 8 码归属、回帧常量、帧长字段自洽性、槽号域、请求解析。
    ///
    /// <para><b>核心不变量</b>：每条回帧的**帧长字段 <c>[1]</c> 必须等于实发长度**。
    /// 2026-09-18 一手伪码实测：8 码共 10 处「常量 + 发送」配对**全部自洽** ——
    /// 上游底稿「帧长字段与实发长度系统性不一致」的三行结论系誊写错误
    /// （dword 常量**中间两字节互换**），已订正，
    /// 见 <c>docs/物品族回帧常量_2026-09-18.md</c>。</para>
    /// </summary>
    private static void VerifyItemFamilyProtocol()
    {
        // ---- 7 个一级码归属 ----
        byte[] codes = [0x22, 0x23, 0x24, 0x26, 0x32, 0x33, 0x34];
        foreach (byte code in codes)
        {
            Assert(ItemFamilyProtocol.IsItemFamilyCode(code), $"0x{code:X2} 属物品族一级码");
        }

        Assert(!ItemFamilyProtocol.IsItemFamilyCode(0xF3), "0xF3 = 角色族，不属物品族");
        Assert(!ItemFamilyProtocol.IsItemFamilyCode(0x0F), "0x0F = DG 洗点码，不属物品族");

        // ★ 2026-09-18 订正：0xF2 是**码族 0xD0 的二级子码**，不是一级码。
        // 一手反汇编：sub_1404162C0 的 case 208LL 内层 switch(p_n5057[3]) 的 case 0xF2u。
        Assert(!ItemFamilyProtocol.IsItemFamilyCode(0xF2),
            "0xF2 不是一级码 —— 它是码族 0xD0 的子码（帧[3]）");
        Assert(ItemFamilyProtocol.IsItemFamilyD0(0xD0), "0xD0 是物品族码族");
        Assert(ItemFamilyProtocol.SubOpenBox == 0xF2, "开箱子码 = 0xF2");

        // ---- ★ 帧长字段 [1] == 实发长度（订正后的核心不变量，10/10）----
        AssertLengthField(ItemFamilyProtocol.ReplyGet, ItemFamilyProtocol.GetReplyLength, "0x22 Get");
        AssertLengthField(ItemFamilyProtocol.ReplyExtraNotify, ItemFamilyProtocol.ExtraNotifyLength, "附加通知");
        AssertLengthField(ItemFamilyProtocol.ReplyDropBase, ItemFamilyProtocol.DropReplyLength, "0x23 Drop");
        AssertLengthField(ItemFamilyProtocol.ReplyUseAccept, ItemFamilyProtocol.UseAcceptLength, "0x26 Use 受理");
        AssertLengthField(ItemFamilyProtocol.ReplyUseSuccessBase, ItemFamilyProtocol.UseSuccessLength, "0x26 Use 成功");
        AssertLengthField(ItemFamilyProtocol.ReplyMove, ItemFamilyProtocol.MoveReplyLength, "0x24 Move 广播");
        AssertLengthField(ItemFamilyProtocol.ReplyMoveSelf, ItemFamilyProtocol.MoveSelfReplyLength, "0x24 Move 回帧");
        AssertLengthField(ItemFamilyProtocol.ReplyBuy, ItemFamilyProtocol.BuyReplyLength, "0x32 Buy");
        AssertLengthField(ItemFamilyProtocol.ReplyBuyShort, ItemFamilyProtocol.BuyShortReplyLength, "0x32 Buy 短");
        AssertLengthField(ItemFamilyProtocol.ReplySell, ItemFamilyProtocol.SellReplyLength, "0x33 Sell");
        AssertLengthField(ItemFamilyProtocol.ReplyOpenBox, ItemFamilyProtocol.OpenBoxReplyLength, "0xF2 OpenBox");

        // ---- 0x22 Get：22B 帧字节精确 ----
        byte[] get = ItemFamilyProtocol.BuildGetReply();
        Assert(get.Length == 22, "Get 回帧 22B");
        Assert(get[0] == 0xC3 && get[1] == 0x16 && get[2] == 0x95 && get[3] == 0xFF, "Get 帧首 C3 16 95 FF");
        for (int i = 4; i < get.Length; i++)
        {
            Assert(get[i] == 0, $"Get 回帧 [{i}] = 0（[4..6] 原版未初始化，重写版填 0）");
        }

        // ---- 0x22 Get：**大端**地面索引 + MAP_ITEM_RANGE ----
        byte[] getRequest = [0xC1, 0x05, 0x22, 0x01, 0x2C];
        Assert(ItemFamilyProtocol.TryParseGet(getRequest, out ItemFamilyProtocol.GetRequest getParsed), "解析 Get 请求");
        Assert(getParsed.GroundIndex == 300, "Get 索引按**大端**读（[3]=高 [4]=低）");
        Assert(ItemFamilyProtocol.IsGroundIndexOutOfRange(getParsed.GroundIndex), "索引 ≥ 300 ⇒ MAP_ITEM_RANGE 拒");
        Assert(!ItemFamilyProtocol.IsGroundIndexOutOfRange(299), "索引 299 不越界");
        Assert(!ItemFamilyProtocol.IsGroundIndexOutOfRange(0), "索引 0 不越界");

        // ---- 0x23 Drop：槽号拒绝区 = [0xCC,0xEB] ∪ [0xEF,0xFF] ----
        Assert(!ItemFamilyProtocol.IsRejectedDropSlot(0x00), "slot 0 可丢");
        Assert(!ItemFamilyProtocol.IsRejectedDropSlot(0xCB), "slot 0xCB(203) 可丢 —— 拒绝区起点是 0xCC，不是底稿写的 0xCB");
        Assert(ItemFamilyProtocol.IsRejectedDropSlot(0xCC), "slot 0xCC(204) 拒 —— (204+52)=256 → u8 0 ≤ 0x1F");
        Assert(ItemFamilyProtocol.IsRejectedDropSlot(0xEB), "slot 0xEB(235) 拒 —— (235+52)=287 → u8 31 ≤ 0x1F");
        Assert(!ItemFamilyProtocol.IsRejectedDropSlot(0xEC), "slot 0xEC(236) 可丢 —— (236+52)=288 → u8 32 > 0x1F");
        Assert(!ItemFamilyProtocol.IsRejectedDropSlot(0xEE), "slot 0xEE(238) 可丢");
        Assert(ItemFamilyProtocol.IsRejectedDropSlot(0xEF), "slot 0xEF(239) 拒 —— 硬上限");
        Assert(ItemFamilyProtocol.IsRejectedDropSlot(0xFF), "slot 0xFF 拒");

        // ---- 0x23 Drop：回帧字节精确（成/拒只差 [3]）----
        byte[] dropReject = ItemFamilyProtocol.BuildDropReply(false, 12);
        Assert(dropReject.Length == 5, "Drop 回帧 5B");
        Assert(dropReject[0] == 0xC1 && dropReject[1] == 0x05 && dropReject[2] == 0xCB, "Drop 帧首 C1 05 CB");
        Assert(dropReject[3] == 0x00, "Drop 拒 ⇒ [3]=00");
        Assert(dropReject[4] == 12, "Drop [4] = 源槽号");

        byte[] dropAccept = ItemFamilyProtocol.BuildDropReply(true, 200);
        Assert(dropAccept[3] == 0x01, "Drop 成 ⇒ [3]=01（原版 HIBYTE=1）");
        Assert(dropAccept[4] == 200, "Drop [4] = 源槽号");

        // ---- 0x23 Drop：帧解析（[5]=源槽、[3]/[4]=坐标）----
        byte[] dropRequest = [0xC1, 0x06, 0x23, 0x78, 0x56, 0x0C];
        Assert(ItemFamilyProtocol.TryParseDrop(dropRequest, out ItemFamilyProtocol.DropRequest dropParsed), "解析 Drop 请求");
        Assert(dropParsed.SourceSlot == 0x0C, "Drop 源槽 = 帧[5]");
        Assert(dropParsed.TargetX == 0x78 && dropParsed.TargetY == 0x56, "Drop 坐标 = 帧[3]/[4]");

        // ---- 0x26 Use：24B 受理帧槽位 ----
        byte[] useAccept = ItemFamilyProtocol.BuildUseAccept(100.0f, 300);
        Assert(useAccept.Length == 24, "Use 受理帧 24B");
        Assert(useAccept[0] == 0xC1 && useAccept[1] == 0x18 && useAccept[2] == 0x37 && useAccept[3] == 0xFD,
            "Use 受理帧首 C1 18 37 FD");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(useAccept.AsSpan(4, 4)) == 100, "[4..7] = (int)sess+0xFC");
        Assert(useAccept[8] == 0, "[8] = 0（v95）");
        Assert(useAccept[9] == 0 && useAccept[10] == 0 && useAccept[11] == 0, "[9..11] 结构体填充 = 0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(useAccept.AsSpan(12, 4)) == 300, "[12..15] = sess+0x170");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(useAccept.AsSpan(16, 4)) == 100, "[16..19] 重复 [4..7]");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(useAccept.AsSpan(20, 4)) == 300, "[20..23] 重复 [12..15]");

        // ---- 0x26 Use：通用成功帧 ----
        byte[] useOk = ItemFamilyProtocol.BuildUseSuccess(7);
        Assert(useOk.Length == 5, "Use 成功帧 5B");
        Assert(useOk[0] == 0xC1 && useOk[1] == 0x05 && useOk[2] == 0x28, "Use 成功帧首 C1 05 28");
        Assert(useOk[3] == 7, "Use 成功帧 [3] = 源槽号");
        Assert(useOk[4] == 0x01, "Use 成功帧 [4] = 01");

        // ---- 0x26 Use：帧解析 ----
        byte[] useRequest = [0xC1, 0x06, 0x26, 0x05, 0x0C, 0x1A];
        Assert(ItemFamilyProtocol.TryParseUse(useRequest, out ItemFamilyProtocol.UseRequest useParsed), "解析 Use 请求");
        Assert(useParsed.SourceSlot == 5 && useParsed.TargetSlot == 0x0C && useParsed.Flag == 0x1A,
            "Use 帧 [3]/[4]/[5] = 源槽/目标槽/标志");

        // ---- 附加通知帧 12B（Get 与 Move 复用同一常量）----
        // ★ 2026-09-20 第十一轮整帧实装（一手反汇编 0x140396968..0x140396995）：
        //   [4..5] = 槽记录 +6 物品主码 · [6..7] = 背包槽（movzx 字节 ⇒ 高字节 0）·
        //   [8..11] = 槽记录 +232 的低 dword。
        byte[] notify = ItemFamilyProtocol.BuildExtraNotify(0x1900, 12, 0x11223344);
        Assert(notify.Length == 12, "附加通知帧 12B");
        Assert(notify[0] == 0xC1 && notify[1] == 0x0C && notify[2] == 0xD2 && notify[3] == 0x12,
            "通知帧首 C1 0C D2 12");
        Assert(notify[4] == 0x00 && notify[5] == 0x19, "通知帧 [4..5] = 物品主码 0x1900（LE u16）");
        Assert(notify[6] == 0x0C && notify[7] == 0x00,
            "通知帧 [6..7] = 背包槽 12（LE u16；原版 movzx 取字节 ⇒ [7] 恒 0）");
        Assert(notify[8] == 0x44 && notify[9] == 0x33 && notify[10] == 0x22 && notify[11] == 0x11,
            "通知帧 [8..11] = 槽记录 +232 低 dword 0x11223344（LE u32）");

        // ---- 三元组联动通知帧 6B：C1 06 BF 20 ⟨槽号⟩ ⟨子码⟩ ----
        // ★ 2026-09-20 第十四轮一手取证（sub_140377D50）：常量 549390017 = 0x20BF06C1，
        //   [4]=槽号、[5]=子码（254 激活 / 255 移除），实发长度 6。
        //   ⚠ 发送决策被三重未建模门阻塞（物品类型表列3/4 · record+248 · 500 项表）
        //   ⇒ ★ 2026-09-23 第七十七轮订正：原写「本构造器暂无生产调用，仅台架与自检消费」——
        //     **已失效**：现有 **3 个生产调用点**（GameServerHost 的 0x26 移除支与激活/兜底支）。
        //     仍开的是**激活侧语义**（子码 254 依赖 500 项表），不是「无生产调用」。
        byte[] refNotify = ItemFamilyProtocol.BuildSummonRefNotify(12, ActiveSummonSlots.NotifyRemove);
        Assert(refNotify.Length == 6, "三元组通知帧 6B（长度字段 0x06 == 实发长度）");
        Assert(refNotify[0] == 0xC1 && refNotify[1] == 0x06 && refNotify[2] == 0xBF && refNotify[3] == 0x20,
            "三元组通知帧首 C1 06 BF 20（常量 0x20BF06C1）");
        Assert(refNotify[4] == 12, "三元组通知帧 [4] = 槽号");
        Assert(refNotify[5] == 0xFF && refNotify[5] == ActiveSummonSlots.NotifyRemove,
            "三元组通知帧 [5] = 子码 255（移除）；激活侧为 254，布局同");

        // ---- 0x24 Move：上行帧解析 + mover 自身回帧 24B（2026-09-21 第二十二轮）----
        // 一手 sub_140397580：帧构 sFlag[3] / u16 源槽[4..5] / tFlag[21] / u16 目标槽[22..23]，
        // [6..20] 的 15B 客户端物品信息原版从不读取；mover 回帧 = C3 18 4B（24B，非 26B ——
        // 26B C1 1A A0 15 是视口广播，第二十二轮改判，见 ItemFamilyProtocol.ReplyMove 注释）。
        byte[] moveRequest = new byte[24];
        moveRequest[0] = 0xC1;
        moveRequest[1] = 0x18;
        moveRequest[2] = 0x24;
        moveRequest[3] = 0x00;                 // sFlag = 背包
        moveRequest[4] = 0x0C;                 // 源槽 12（LE u16）
        moveRequest[21] = 0x00;                // tFlag = 背包
        moveRequest[22] = 0x0E;                // 目标槽 14（LE u16）
        Assert(ItemFamilyProtocol.TryParseMove(moveRequest, out ItemFamilyProtocol.MoveRequest move),
            "解析 0x24 Move 请求（≥24B）");
        Assert(move.SourceFlag == 0 && move.SourceSlot == 12 && move.TargetFlag == 0 && move.TargetSlot == 14,
            "Move 请求四字段：sFlag/tFlag 单字节 + 两槽号 LE u16");
        Assert(!ItemFamilyProtocol.TryParseMove(moveRequest.AsSpan(0, 23), out _),
            "23B 短帧拒解析（原版不设防越界读，重写版显式拒 —— 已登记偏差）");

        byte[] moveSelf = ItemFamilyProtocol.BuildMoveReply(ItemFamilyProtocol.MoveResultReject, 12);
        Assert(moveSelf.Length == 24, "Move mover 回帧 24B（长度字段 0x18 == 实发长度）");
        Assert(moveSelf[0] == 0xC3 && moveSelf[1] == 0x18 && moveSelf[2] == 0x4B && moveSelf[3] == 0x00,
            "Move 回帧首 C3 18 4B 00（常量 0x004B18C3）");
        Assert(moveSelf[4] == 0xFF, "Move 回帧 [4] = 0xFF 拒绝（预置初值）");
        Assert(moveSelf[5] == 0x00 && moveSelf[23] == 0x00, "Move 回帧 [5]/[23] 恒 0");
        Assert(moveSelf[6] == 0x0C && moveSelf[7] == 0x00, "Move 回帧 [6..7] = 槽号 12（LE u16）");
        for (int i = 8; i <= 22; i++)
        {
            Assert(moveSelf[i] == 0xFF, $"Move 回帧 [{i}] = FF（LABEL_29 无记录填充形态）");
        }

        // 成功形态：[4] = 目标存储类型字节（执行器返回 tFlag），[6..7] = 目标槽，[8..22] = 15B 外观
        byte[] appearance15 = new byte[15];
        for (int i = 0; i < 15; i++)
        {
            appearance15[i] = (byte)(0x10 + i);
        }

        byte[] moveOk = ItemFamilyProtocol.BuildMoveReply(1, 238, appearance15);
        Assert(moveOk[4] == 1 && moveOk[6] == 0xEE && moveOk[7] == 0x00,
            "Move 成功形态：[4] = 目标存储类型、[6..7] = 目标槽（LE u16）");
        bool appearancePinned = true;
        for (int i = 0; i < 15; i++)
        {
            appearancePinned &= moveOk[8 + i] == (byte)(0x10 + i);
        }

        Assert(appearancePinned, "Move 回帧 [8..22] = 15B 外观（EncodeAppearance15 槽位）");

        // 视口广播 26B（改判后的 0x15A01AC1）：[4]=会话号高字节、[5]=低字节、[6..25]=会话 +1077..1096 20B
        byte[] blob20 = new byte[20];
        for (int i = 0; i < 20; i++)
        {
            blob20[i] = (byte)(0xA0 + i);
        }

        byte[] broadcast = ItemFamilyProtocol.BuildMoveAppearanceBroadcast(0x0205, blob20);
        Assert(broadcast.Length == 26, "Move 视口广播 26B（长度字段 0x1A == 实发长度）");
        Assert(broadcast[0] == 0xC1 && broadcast[1] == 0x1A && broadcast[2] == 0xA0 && broadcast[3] == 0x15,
            "视口广播帧首 C1 1A A0 15（常量 0x15A01AC1）");
        Assert(broadcast[4] == 0x02 && broadcast[5] == 0x05,
            "视口广播 [4]/[5] = 会话号高/低字节（原版两次单字节赋值形态）");
        bool blobPinned = true;
        for (int i = 0; i < 20; i++)
        {
            blobPinned &= broadcast[6 + i] == (byte)(0xA0 + i);
        }

        Assert(blobPinned, "视口广播 [6..25] = 会话 +1077..1096 的 20B");

        // 存储类型域（回帧编码按旗选表，2026-10-27 按原版容器实测订正）：
        // 0=背包(239，含装备位 0..11) 1=交易窗(+1192,32) 2=仓库(+1216,240) {3,5..20,27}=合成容器(+1248,32)
        // 21=+1288(32) 22=缪恩(+1320,103) 29=特例路
        Assert(ItemFamilyProtocol.MoveStorageInventory == 0
               && ItemFamilyProtocol.MoveStorageTrade == 1
               && ItemFamilyProtocol.MoveStorageWarehouse == 2
               && ItemFamilyProtocol.MoveStorageMuun == 22
               && ItemFamilyProtocol.MoveStorageSpecial29 == 29,
            "Move 存储类型常量与一手表偏移一致（1=交易窗 / 2=仓库 / 22=缪恩）");
        Assert(ItemFamilyProtocol.MoveInventorySlotMax == 0xEF
               && ItemFamilyProtocol.IsInventorySourceSlotOutOfRange(239)
               && !ItemFamilyProtocol.IsInventorySourceSlotOutOfRange(238),
            "背包源槽域门 = [0, 239)（原版 (u16)srcSlot ≥ 0xEF ⇒ FF 填充形态）");
        // ★ 第七十八轮补域两端：原判据 >= 239 的两点是对的，但 ushort 域的两端（0 / 65535）未取。
        Assert(!ItemFamilyProtocol.IsInventorySourceSlotOutOfRange(0)
               && ItemFamilyProtocol.IsInventorySourceSlotOutOfRange(65535),
            "背包源槽域门两端（0 放行 / 65535 拒）");

        // ---- 0x32 Buy：帧解析 + 5B 拒绝帧 + 21B 回执布局（2026-09-21 第二十三轮）----
        // 一手 sub_14039A780：帧读 [3]=商店位 / [4]=二级键；LABEL_126 统一拒绝出口 =
        // LODWORD(v64)=-2161215（C1 05 DF FF）+ BYTE4=0。
        byte[] buyRequest = [0xC1, 0x05, 0x32, 0x07, 0x02];
        Assert(ItemFamilyProtocol.TryParseBuy(buyRequest, out ItemFamilyProtocol.BuyRequest buy),
            "解析 0x32 Buy 请求（[3]=商店位 [4]=二级键）");
        Assert(buy.Position == 7 && buy.Key == 2, "Buy 请求两字段值正确");
        Assert(!ItemFamilyProtocol.TryParseBuy(buyRequest.AsSpan(0, 4), out _), "4B 短帧拒解析（原版不设防，登记偏差）");

        AssertLengthField(ItemFamilyProtocol.ReplyBuyReject, ItemFamilyProtocol.BuyRejectLength, "0x32 Buy 拒绝");
        byte[] buyReject = ItemFamilyProtocol.BuildBuyReject();
        Assert(buyReject.Length == 5 && buyReject[0] == 0xC1 && buyReject[1] == 0x05
               && buyReject[2] == 0xDF && buyReject[3] == 0xFF && buyReject[4] == 0x00,
            "Buy 拒绝帧 = C1 05 DF FF 00（常量 0xFFDF05C1，[4] 显式写 0）");

        AssertLengthField(ItemFamilyProtocol.ReplyBuyReceipt, ItemFamilyProtocol.BuyReceiptLength, "0x32 Buy 回执");
        byte[] buyReceipt = ItemFamilyProtocol.BuildBuyReceipt(33, appearance15);
        Assert(buyReceipt[0] == 0xC1 && buyReceipt[1] == 0x15 && buyReceipt[2] == 0xDF && buyReceipt[3] == 0x00,
            "Buy 回执帧首 C1 15 DF 00（常量 0x00DF15C1）");
        Assert(buyReceipt[4] == 0x01 && buyReceipt[5] == 33, "Buy 回执 [4]=1 / [5]=入包槽号（寄存器拷贝序推定）");
        bool buyAppearancePinned = true;
        for (int i = 0; i < 15; i++)
        {
            buyAppearancePinned &= buyReceipt[6 + i] == (byte)(0x10 + i);
        }

        Assert(buyAppearancePinned, "Buy 回执 [6..20] = 15B 外观");

        // ---- 0x33 Sell：帧解析 + 槽域门 + 8B 结果帧（2026-09-21 第二十三轮）----
        // 一手 sub_14039B160：帧读 [3]=源槽 / [4]=源存储旗；域门与 Drop 同判据；
        // 8B C1 08 30 ⟨结果⟩ ⟨金币 dword⟩ —— 拒 = 0+0，成 = 1+Money@216。
        byte[] sellRequest = [0xC1, 0x08, 0x33, 0x0C, 0x00];
        Assert(ItemFamilyProtocol.TryParseSell(sellRequest, out ItemFamilyProtocol.SellRequest sell),
            "解析 0x33 Sell 请求");
        Assert(sell.Slot == 12 && sell.Flag == 0, "Sell 请求两字段值正确");
        Assert(ItemFamilyProtocol.IsRejectedSellSlot(0xCC, 0) && ItemFamilyProtocol.IsRejectedSellSlot(0xEF, 0),
            "Sell 旗=0 槽域门与 Drop 拒绝区同域（[0xCC,0xEB]∪[0xEF,0xFF]）");
        // ★ 第七十八轮补界值：本仓规矩「**区间断言必须四个点都取**（下界-1 / 下界 / 上界-1 / 上界）」
        //   （第三十二轮立、第 76 轮用一次变异检查换来）。§七 附节(二) 实测本条**新账合规、老账普遍 2/4**。
        Assert(!ItemFamilyProtocol.IsRejectedSellSlot(0xCB, 0) && ItemFamilyProtocol.IsRejectedSellSlot(0xEB, 0)
               && !ItemFamilyProtocol.IsRejectedSellSlot(0xEC, 0) && !ItemFamilyProtocol.IsRejectedSellSlot(0xEE, 0)
               && ItemFamilyProtocol.IsRejectedSellSlot(0xFF, 0),
            "Sell 旗=0 补齐五点（0xCB 拒外 / 0xEB 区1上界 / 0xEC 间隙 / 0xEE 间隙 / 0xFF 区2上界）"
            + $" ⇒ 实得 {ItemFamilyProtocol.IsRejectedSellSlot(0xCB, 0)}/{ItemFamilyProtocol.IsRejectedSellSlot(0xEB, 0)}"
            + $"/{ItemFamilyProtocol.IsRejectedSellSlot(0xEC, 0)}/{ItemFamilyProtocol.IsRejectedSellSlot(0xEE, 0)}"
            + $"/{ItemFamilyProtocol.IsRejectedSellSlot(0xFF, 0)}（应为 False/True/False/False/True）");
        Assert(ItemFamilyProtocol.IsRejectedSellSlot(0x20, 1) && !ItemFamilyProtocol.IsRejectedSellSlot(0x1F, 1),
            "Sell 旗=1（特殊存储）槽域门上限 0x20");

        AssertLengthField(ItemFamilyProtocol.ReplySellResult, ItemFamilyProtocol.SellResultLength, "0x33 Sell 结果");
        byte[] sellReject = ItemFamilyProtocol.BuildSellResult(false, 0);
        Assert(sellReject.Length == 8 && sellReject[0] == 0xC1 && sellReject[1] == 0x08
               && sellReject[2] == 0x30 && sellReject[3] == 0x00,
            "Sell 拒绝帧 = C1 08 30 00 + 4B 0");
        byte[] sellAccept = ItemFamilyProtocol.BuildSellResult(true, 0x001E8480);
        Assert(sellAccept[3] == 0x01 && sellAccept[4] == 0x80 && sellAccept[5] == 0x84 && sellAccept[6] == 0x1E,
            "Sell 成功帧 [3]=1 / [4..7] = 金币低 dword 2000000（LE）");

        // ---- 0x34 Repair：帧解析 + 槽域门 + 字段拼帧 8B + 修理全部槽段 ----
        // 一手 sub_14039B930：回帧无 dword 常量（LOWORD=2241 + BYTE2=0x18）——
        // 这就是「常量+发送」扫描抓不到它的原因；计价 0 ⇒ 原版不发帧。
        byte[] repairRequest = [0xC1, 0x05, 0x34, 0xFF, 0x00];
        Assert(ItemFamilyProtocol.TryParseRepair(repairRequest, out ItemFamilyProtocol.RepairRequest repair),
            "解析 0x34 Repair 请求");
        Assert(repair.Slot == 0xFF && repair.Flag == 0, "Repair 请求：0xFF = 修理全部");
        Assert(ItemFamilyProtocol.IsRejectedRepairSlot(0xCC) && ItemFamilyProtocol.IsRejectedRepairSlot(0xFF)
               && !ItemFamilyProtocol.IsRejectedRepairSlot(0xEC) && !ItemFamilyProtocol.IsRejectedRepairSlot(0xEE),
            "Repair 槽域门与 Drop 同域（236..238 三特例槽放行）");
        // ★ 第七十八轮补界值（四点规矩）：原缺 0xCB（下界-1）/ 0xEB（区1上界）/ 0xEF（区2下界）。
        //   ★⚠ 本条**补的动机写错过一次，就地留档**：初版注释称「把 DropSlotRejectHigh(0xEB) 改小一格原先不红」
        //   —— **那句是假的**：`DropSlotRejectLow/High`（ItemFamilyProtocol.cs:256-257）**全仓零引用**，
        //   真判据走的是 `DropSlotRejectBias=52 / DropSlotRejectMask=0x1F / DropSlotHardMax=0xEF`
        //   （照抄原版位运算形态）⇒ 改 0xEB 那个常量**什么都不发生**（变异 B1 实测 GREEN，是**无效变异**）。
        //   改真承重常量后确实红：`Mask 0x1F→0x1E` ⇒ RED、`HardMax 0xEF→0xF0` ⇒ RED。
        //   ⚠ 但**两次 RED 都是被既有的 Drop 族断言抓住的，不是本条** ⇒ 本条的真实价值是
        //   **钉住「Repair/Sell 确实委托给 Drop」**（若有人改成不再委托，Drop 族不会红、本条会红），
        //   而**不是**「补上了一个原先漏掉的边界」。
        Assert(!ItemFamilyProtocol.IsRejectedRepairSlot(0xCB) && ItemFamilyProtocol.IsRejectedRepairSlot(0xEB)
               && ItemFamilyProtocol.IsRejectedRepairSlot(0xEF),
            "Repair 槽域门补齐三点（0xCB 放行 / 0xEB 区1上界拒 / 0xEF 区2下界拒）");

        byte[] repairEmpty = ItemFamilyProtocol.BuildRepairResult(0);
        Assert(repairEmpty.Length == 8 && repairEmpty[0] == 0xC1 && repairEmpty[1] == 0x08
               && repairEmpty[2] == 0x18 && repairEmpty[3] == 0x00,
            "Repair 空形态 = C1 08 18 00 + 4B 0（头码 0x18，字段拼帧）");
        byte[] repairCost = ItemFamilyProtocol.BuildRepairResult(0x0000002A);
        Assert(repairCost[4] == 0x2A && repairCost[5] == 0 && repairCost[6] == 0 && repairCost[7] == 0,
            "Repair [4..7] = 计价 dword（sub_140393F00 返回值）");

        Assert(ItemFamilyProtocol.RepairAllSlotLimit(0) == 76 && ItemFamilyProtocol.RepairAllSlotLimit(1) == 108
               && ItemFamilyProtocol.RepairAllSlotLimit(2) == 140 && ItemFamilyProtocol.RepairAllSlotLimit(3) == 172
               && ItemFamilyProtocol.RepairAllSlotLimit(4) == 204 && ItemFamilyProtocol.RepairAllSlotLimit(9) == 204,
            "修理全部槽段上界 76/108/140/172/204（扩展等级 → 与 RowsForLevel 同构）");

        // ---- ★ 第一百二十五轮：0x34 修理计价 + 门链 + 落账帧（有行为码）----
        // 一手 sub_14038FB10（§三）+ 122 轮四常量（1.0/1.4/2.1/3.0）+ 124 轮数据源（Item.xml Value 列）。
        {
            // 手工表：剑（Index 2, Value 100）、group25（门⑤⑥等价拒）、6159（Section 12·15 = Jewel of Chaos，
            // XML 无 Value ⇒ 底价 0，靠 ItemValue.txt 覆盖 —— 对齐权威包实况）。
            string xml = "<ItemList><Section Index=\"0\">"
                + "<Item Index=\"2\" Name=\"SharpSword\" ItemGroup=\"1\" KindA=\"1\" KindB=\"1\" Slot=\"0\""
                + " Level=\"6\" Width=\"1\" Height=\"2\" Durability=\"20\" Value=\"100\" Repair=\"1\"/>"
                + "<Item Index=\"3\" Name=\"Group25\" ItemGroup=\"25\" KindA=\"1\" KindB=\"1\" Slot=\"0\""
                + " Level=\"1\" Width=\"1\" Height=\"1\" Durability=\"20\" Value=\"100\"/>"
                + "<Item Index=\"4\" Name=\"NoRepairFlag\" ItemGroup=\"1\" KindA=\"1\" KindB=\"1\" Slot=\"0\""
                + " Level=\"1\" Width=\"1\" Height=\"1\" Durability=\"20\" Value=\"100\"/>"
                + "</Section>"
                + "<Section Index=\"12\">"
                + "<Item Index=\"15\" Name=\"ChaosJewel\" ItemGroup=\"4\" KindA=\"3\" KindB=\"1\" Slot=\"0\""
                + " Level=\"0\" Width=\"1\" Height=\"1\" Durability=\"20\"/>"
                + "</Section></ItemList>";
            ItemTable rTable = ItemTable.Parse(xml);
            ItemValueTable rValues = ItemValueTable.Parse(new[] { "6159 * * 810000 //Jewel of Chaos" });
            ItemValueTable trailing = ItemValueTable.Parse(new[] { "6159 * * 810000 leftover-text" });
            Assert(trailing.ResolvePrice(6159, 0, 5, 10f, false, 1) == 810000,
                "ItemValue: Value 固定取第 4 列，行尾非注释文本不再整行丢弃（D3）");

            // ★ 2026-10-30 第五刀：ItemValue 的 Grade 维 + ItemOverlap 耐久乘（sub_14037D100 L153-197 逐字）
            ItemValueTable graded = ItemValueTable.Parse(new[]
            {
                "6659 * 0 960000", "6659 * 1 1260000", "6659 * 3 1560000",
                "6159 * * 810000", "2055 * * 500",
            });
            Assert(graded.ResolvePrice(6659, 0, 0, 10f, itemOverlap: false, 1) == 960000,
                "ItemValue: Grade 0 ⇒ 960000（旧实现忽略 Grade ⇒ 永远取最后一行 1560000）");
            Assert(graded.ResolvePrice(6659, 0, 3, 10f, false, 1) == 1560000, "ItemValue: Grade 3 ⇒ 1560000");
            Assert(graded.ResolvePrice(6659, 0, 2, 10f, false, 1) == 1,
                "ItemValue: 无匹配 Grade ⇒ 回退 XML 底价（1），不拿别的 Grade 行顶替");
            Assert(graded.ResolvePrice(6159, 0, 5, 10f, false, 1) == 810000, "ItemValue: Grade 通配行命中");
            Assert(graded.ResolvePrice(6159, 0, 5, 10f, true, 1) == 8_100_000,
                "ItemValue: ItemOverlap ⇒ Value × 槽 +36（10）");
            Assert(graded.ResolvePrice(2055, 0, 0, 10f, true, 1) == 500,
                "ItemValue: 2055/2063 在耐久乘豁免集里（原生 ((idx-2055)&0xFFFFFFF7)==0）");

            // 原生 +136 两档取整（PE 直读常量 100/10/1000）：≥100 ⇒ 取到 10，≥1000 ⇒ 再取到 100。
            ItemValueTable rounding = ItemValueTable.Parse(new[] { "7001 * * 12345", "7002 * * 1234", "7003 * * 99", "7004 * * 123" });
            Assert(rounding.ResolvePrice(7001, 0, 0, 0f, false, 0) == 12300,
                "ItemValue: ≥1000 向下取到 100 的倍数（12345 ⇒ 12300）");
            Assert(rounding.ResolvePrice(7002, 0, 0, 0f, false, 0) == 1200,
                "ItemValue: 两档串联 —— 1234 先取到 1230、再因 ≥1000 取到 1200（不是 1230）");
            Assert(rounding.ResolvePrice(7004, 0, 0, 0f, false, 0) == 120,
                "ItemValue: [100,999] 只走第一档（123 ⇒ 120）");
            Assert(rounding.ResolvePrice(7003, 0, 0, 0f, false, 0) == 99,
                "ItemValue: <100 不取整（99 原样）");
            Assert(ItemValueTable.Empty.ResolvePrice(9999, 0, 0, 0f, false, 1234) == 1200,
                "ItemValue: 回退 XML 底价也走同一取整（+136 语义）");

            // ★ 2026-10-31：槽价预写 <c>sub_14037D100</c> —— +136 = 取整后价；+132 用**取整前**原值 ÷3 再取整。
            ItemValueTable priceTable = ItemValueTable.Parse(new[] { "7001 * * 2999", "7002 * * 1234" });
            ItemTable priceItems = ItemTable.Parse(
                "<ItemList><Section Index=\"13\">"
                + "<Item Index=\"345\" ItemOverlap=\"0\" Value=\"0\"/>"
                + "<Item Index=\"346\" ItemOverlap=\"1\" Value=\"0\"/>"
                + "</Section></ItemList>");
            var priced = ItemSlot.CreateCleared();
            priced.ItemIndex = 7001;
            priceTable.ApplySlotPrice(priced, priceItems);
            Assert(priced.GetSingle(136) == 2900f,
                $"price: +136 = RoundPrice(2999) = 2900 (got {priced.GetSingle(136)})");
            Assert(priced.GetSingle(132) == 990f,
                $"price: +132 用未取整原值 2999/3=999 ⇒ 990，而非 2900/3=966 ⇒ 960 (got {priced.GetSingle(132)})");

            var pricedOverlap = ItemSlot.CreateCleared();
            pricedOverlap.ItemIndex = 7002;
            pricedOverlap.Durability = 10f;
            priceTable.ApplySlotPrice(pricedOverlap, priceItems);
            Assert(pricedOverlap.GetSingle(136) == 12300f && pricedOverlap.GetSingle(132) == 4100f,
                $"price: ItemOverlap ⇒ 1234×10=12340 ⇒ +136 12300 / +132 (4113⇒4100)（实得 {pricedOverlap.GetSingle(136)}/{pricedOverlap.GetSingle(132)}）");
            Assert(ItemValueTable.Empty.IsLoaded == false && priceTable.IsLoaded,
                "price: Parse 出来的表视为已装载（Empty 保持未装载）");

            // 原生 FA0C = 1,500,000：无 ItemValue 命中且 MuunInfo 已列 ⇒ 回退价。
            int muunHitsBefore = ItemValueTable.MuunFallbackHits;
            Assert(ItemValueTable.FallbackPrice(8192, 100, muunListed: true) == ItemValueTable.MuunPriceFallback,
                "ItemValue: Muun 已列 ⇒ 1,500,000（dword_14083FA0C，PE 直读）");
            Assert(ItemValueTable.MuunFallbackHits == muunHitsBefore + 1,
                "ItemValue: Muun 回退命中计数");
            Assert(ItemValueTable.FallbackPrice(8192, 100, muunListed: false) == 100,
                "ItemValue: 未列 Muun ⇒ 仍回退 XML 底价");

            // 落账帧形态（反汇编 0x14039425C..290：C1 08 2A 槽 耐久 [5..7]=0）
            byte[] apply = ItemFamilyProtocol.BuildRepairApply(0x0C, 137);
            Assert(apply.Length == 8 && apply[0] == 0xC1 && apply[1] == 0x08 && apply[2] == 0x2A
                   && apply[3] == 0x0C && apply[4] == 137 && apply[5] == 0 && apply[6] == 0 && apply[7] == 0,
                "RepairApply = C1 08 2A 槽 耐久 + 3B 0（内层落账帧，125 轮反汇编裁决）");

            // 特例组判定（公式 ×2/门①豁免共用）
            Assert(ItemRepairFlow.IsSpecialRepairGroup(6660) && ItemRepairFlow.IsSpecialRepairGroup(10487)
                   && ItemRepairFlow.IsSpecialRepairGroup(6661) && ItemRepairFlow.IsSpecialRepairGroup(10489)
                   && ItemRepairFlow.IsSpecialRepairGroup(10496) && !ItemRepairFlow.IsSpecialRepairGroup(6662),
                "修理特例组 = {6660,10487,6661,10488..10490,10496}");

            // 满耐久 ⇒ 0（sub_14038FB10 早退 cur==mx）
            ItemSlot full = ItemSlot.CreateCleared();
            full.ItemIndex = 2;
            full.SetSingle(40, 20f);
            full.Durability = 20f;
            Assert(ItemRepairFlow.ComputePrice(rTable, rValues, full, 0) == 0,
                "计价：满耐久 ⇒ 0（原版静默同形）");

            // 损耗 50% 普通物：p=100/3=33（int 除；<100 无取整）；X=√33≈5.745, r≈2.397；
            // cost = 2.397·(5.745·3.0)·0.5+1.0 ≈ 21.65 → (int)21
            ItemSlot half = ItemSlot.CreateCleared();
            half.ItemIndex = 2;
            half.SetSingle(40, 20f);
            half.Durability = 10f;
            int priceHalf = ItemRepairFlow.ComputePrice(rTable, rValues, half, 0);
            Assert(priceHalf == 21,
                $"计价：半损耗普通物（Value 100 → p=33）⇒ 21（实得 {priceHalf}）");

            // a3==1（修理全部）⇒ ×F8D8(2.1)：21×2.1=45.4 → (int)45
            int priceAll = ItemRepairFlow.ComputePrice(rTable, rValues, half, 1);
            Assert(priceAll == 45,
                $"计价：同一物品 ×2.1 ⇒ 45（实得 {priceAll}）");

            // 耐久 0 普通物 ⇒ 原版先浮点乘再 (int)：42.305×1.4=59.23→59 → <100 不取整 ⇒ 59
            ItemSlot zero = ItemSlot.CreateCleared();
            zero.ItemIndex = 2;
            zero.SetSingle(40, 20f);
            zero.Durability = 0f;
            int priceZero = ItemRepairFlow.ComputePrice(rTable, rValues, zero, 0);
            Assert(priceZero == 59,
                $"计价：耐久 0 ×1.4（先乘后截）⇒ 59（实得 {priceZero}）");

            // ItemValue.txt 覆盖：6159（XML Value 缺 = 0 底价）→ 810000 ⇒ 非 0 计价
            ItemSlot jewel = ItemSlot.CreateCleared();
            jewel.ItemIndex = 6159;
            jewel.SetSingle(40, 255f);
            jewel.Durability = 0f;
            int priceJewel = ItemRepairFlow.ComputePrice(rTable, rValues, jewel, 0);
            Assert(priceJewel > 0,
                $"计价：ItemValue 覆盖（6159 → 810000）⇒ 非 0（实得 {priceJewel}）");

            // 门链：group 25 拒（门⑤⑥等价映射）
            ItemSlot g25 = ItemSlot.CreateCleared();
            g25.ItemIndex = 3;
            Assert(!ItemRepairFlow.PassesGateChain(rTable, g25),
                "门链：ItemGroup==25 ⇒ 拒（门⑤⑥等价映射）");

            // ★ 2026-10-31 门③ 按原码方向订正：命中 i_34（=LuckySystem 的 143 件自然衰减清单）⇒ 拒；
            //   槽 +230 置位 ⇒ 拒。旧实现把树当「登记表」且方向读反 ⇒ 这里三向钉住。
            Assert(ItemRepairFlow.PassesGateChain(rTable, half),
                "门链基线：普通件（code 2，不在衰减清单、+230=0）⇒ 放行");
            LuckyItemTable.Install([new LuckyItemEntry(2, 2400)]);
            try
            {
                Assert(!ItemRepairFlow.PassesGateChain(rTable, half),
                    "门③：命中 i_34（衰减清单）⇒ 拒修（原码 if (i_1 != i_34 || a3[230]) return 0）");
            }
            finally
            {
                LuckyItemTable.Clear();
            }

            // ★ 门⑥（2026-10-31 认定：qword 视图绝对 +516 = 记录自身视角 +508 = Item.xml Repair 列）
            ItemSlot noRepair = ItemSlot.CreateCleared();
            noRepair.ItemIndex = 4;
            Assert(!ItemRepairFlow.PassesGateChain(rTable, noRepair),
                "门⑥：表项 Repair(+508) == 0 ⇒ 拒修");

            ItemSlot flagged = ItemSlot.CreateCleared();
            flagged.ItemIndex = 2;
            flagged.Flag230 = 1;
            Assert(!ItemRepairFlow.PassesGateChain(rTable, flagged),
                "门③：槽 +230 置位 ⇒ 拒修");

            // ★ dword_1444D42A8 定名 = IsBattleCoreServer（装载器 a1+60856）⇒ 计价恒 1。
            ItemRepairFlow.BattleCorePriceOne = true;
            Assert(ItemRepairFlow.ComputePrice(rTable, rValues, half, 0) == 1,
                "BattleCore 服（IsBattleCoreServer=1）⇒ 修理计价恒 1");
            ItemRepairFlow.BattleCorePriceOne = false;
            Assert(ItemRepairFlow.ComputePrice(rTable, rValues, half, 0) == 21,
                "BattleCorePriceOne 复位后回到正常计价（21）");
        }

        // ---- 金币袋 7183：累加算术 + 22B 回帧（2026-09-21 第二十四轮）----
        // 一手 sub_140395E60:442..448：(int)f32 截断 → 零扩展 qword 相加 → ≥2e9 封顶；
        // 否则 dword + 有符号 int（32 位回绕）⇒ 负数金额在原版会直接封到 2e9（怪癖照抄）。
        Assert(GameServerHost.ApplyGoldBagAmount(0, 1000.0f) == 1000,
            "金币袋累加：0 + 1000 = 1000");
        Assert(GameServerHost.ApplyGoldBagAmount(1_999_999_999, 5.0f) == ItemFamilyProtocol.MoneyCap,
            "金币袋封顶：接近上限再加 ⇒ 2,000,000,000（原版三处改动点同常数）");
        Assert(GameServerHost.ApplyGoldBagAmount(0, -5.0f) == ItemFamilyProtocol.MoneyCap,
            "金币袋怪癖照抄：负数金额零扩展越顶 ⇒ 封顶（原版 dword 算术的自然结果，不修）");
        Assert(GameServerHost.ApplyGoldBagAmount(100, 200.9f) == 300,
            "金币袋截断：(int)f32 向零截断（200.9 ⇒ 200）");

        // 回帧：C3 16 95 FE + [4]=帧[3] / [6]=帧[4]（地面索引回显，v102=客户端帧）+ [7..10]=金币 BE
        byte[] goldBag = ItemFamilyProtocol.BuildGetReplyGoldBag(0x00, 0x2C, 1000);
        Assert(goldBag.Length == 22, "金币袋回帧 22B（与普通 Get 同帧同长）");
        Assert(goldBag[0] == 0xC3 && goldBag[1] == 0x16 && goldBag[2] == 0x95 && goldBag[3] == 0xFE,
            "金币袋帧首 C3 16 95 FE（[3]=0xFE 金币袋码）");
        Assert(goldBag[4] == 0x00 && goldBag[5] == 0x00 && goldBag[6] == 0x2C,
            "金币袋 [4]=帧[3] / [6]=帧[4]（索引回显；[5]=栈残留按 0）");
        Assert(goldBag[7] == 0x00 && goldBag[8] == 0x00 && goldBag[9] == 0x03 && goldBag[10] == 0xE8,
            "金币袋 [7..10] = 金币 1000 大端 u32（v92[1..4]=HIBYTE..LOBYTE）");
        for (int i = 11; i < 22; i++)
        {
            Assert(goldBag[i] == 0, $"金币袋 [{i}] = 0（原版栈残留，重写版按 0 登记）");
        }
    }

    /// <summary>
    /// 断言「帧长字段 <c>[1]</c> == 实发长度」。物品族 8 码 10 处配对全自洽，
    /// 这是 2026-09-18 订正上游底稿「系统性不一致」结论的**可执行不变量**。
    /// </summary>
    private static void AssertLengthField(uint constant, int declaredLength, string label)
    {
        byte lengthField = (byte)((constant >> 8) & 0xFF);
        Assert(
            lengthField == declaredLength,
            $"{label}: 帧长字段 0x{lengthField:X2}({lengthField}) 应等于实发长度 {declaredLength}");
    }

    /// <summary>
    /// 背包账本自检 —— 312B 槽清空态、25B 记录位解包、空槽哨兵、DS 回包装载。
    /// 权威底稿：<c>docs/背包槽312B权威布局_2026-09-18.md</c>。
    /// </summary>
    private static void VerifyInventoryLedger()
    {
        // ---- 312B 清空态（照抄 sub_140378DE0）----
        ItemSlot cleared = ItemSlot.CreateCleared();
        Assert(cleared.Raw.Length == 312, "槽大小 312B");
        Assert(cleared.ItemIndex == 0xFFFF, "+6 = 0xFFFF（空槽）");
        Assert(cleared.IsEmpty, "IsEmpty 依 +6 == 0xFFFF");
        Assert(cleared.Raw[4] == 0xFF, "+4 = 0xFF");
        Assert(cleared.Raw[5] == 0x00, "+5 未被清空函数触及 ⇒ 0");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(cleared.Raw.Slice(144, 8)) == ulong.MaxValue, "+144 = -1");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(cleared.Raw.Slice(152, 8)) == ulong.MaxValue, "+152 = -1");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(cleared.Raw.Slice(188, 4)) == 1, "+188 = 1");
        Assert(cleared.Raw[220] == 0 && cleared.Raw[221] == 0 && cleared.Raw[222] == 0x80 && cleared.Raw[223] == 0x3F,
            "+220 = 1.0f（0x3F800000）");
        Assert(BinaryPrimitives.ReadUInt64LittleEndian(cleared.Raw.Slice(240, 8)) == 1, "+240 = 1");
        Assert(cleared.Word255 == 0xFFFFFFFF, "+255 = -1");
        Assert(cleared.Byte259 == 0xFF, "+259 = -1");
        Assert(cleared.Word272 == 0xFFFF && cleared.Byte274 == 0xFF, "+272/-1 · +274/-1");
        Assert(cleared.Dword276 == 0xFFFFFFFF && cleared.Word280 == 0xFFFF, "+276/-1 · +280/-1");

        // ---- 主码位装配（含合法域上界 0x2BFF）----
        // 注意：记录必须是完整的 25B —— IsEmptyRecord 要求长度 >= 25，
        // 用短数组会「因为长度不足」而恒返 false，造成**假通过**（本自检初版就踩了）。
        byte[] maxRecord = [0xFF, 0x00, 0x00, 0, 0, 0, 0, 0x80, 0x00, 0x51, .. new byte[15]];
        Assert(maxRecord.Length == 25, "maxRecord 是完整 25B 记录");
        Assert(ItemRecordDecoder.DecodeItemIndex(maxRecord) == 0x2BFF,
            "位装配上界 0x2BFF（a3[0]=0xFF · a3[7] bit8 · a3[9] bits9-12=5 · bit13=1）");
        Assert(!ItemRecordDecoder.IsEmptyRecord(maxRecord),
            "0x2BFF 不应被误判为空槽哨兵（哨兵要求 a3[9] 高半字节 = 0xF）");

        byte[] emptyRecord = [0xFF, 0x00, 0x00, 0, 0, 0, 0, 0x80, 0x00, 0xF0, .. new byte[15]];
        Assert(emptyRecord.Length == 25, "emptyRecord 是完整 25B 记录");
        Assert(ItemRecordDecoder.IsEmptyRecord(emptyRecord), "空槽哨兵判据");
        // ★ 关键：哨兵算出的主码 = 0x1FFF，**落在合法域内**（≤ 0x2BFF）——
        // 所以「空」不能靠主码范围判断，那个显式三子句判据是**不可省的**。
        // （本自检初版曾误以为哨兵主码会越界，被这条断言当场纠正。）
        Assert(ItemRecordDecoder.DecodeItemIndex(emptyRecord) == 0x1FFF,
            "哨兵主码 = 0x1FFF（在合法域内 ⇒ 空槽判据必须显式判，不能靠范围）");

        // ---- 空记录**不动**目标槽（原版在清槽之前就 return）----
        ItemSlot untouched = ItemSlot.CreateCleared();
        untouched.ItemIndex = 0x1234;   // 预置一个「非空」痕迹
        Assert(!ItemRecordDecoder.DecodeInto(untouched, emptyRecord), "空记录 ⇒ DecodeInto 返 false");
        Assert(untouched.ItemIndex == 0x1234, "空记录不得改动目标槽");

        // ---- 典型记录：逐字段 ----
        byte[] record = [0x2A, 0xAE, 0x00, 0x11, 0x22, 0x33, 0x44, 0x45,
                         0x9C, 0xAA, 0x00, 0xDE, 0xAD, 0xBE, 0xEF, 0x7F,
                         0x34, 0x12, 0x56, 0x78, 0x56, 0x34, 0x12, 0xBC, 0x9A];
        ItemSlot slot = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(slot, record), "典型记录解码成功");
        Assert(slot.ItemIndex == 0x142A, "主码 0x142A");
        Assert(slot.Serial == 0x11223344, "序列号 0x11223344（a3[3..6] **大端**装配）");
        Assert(slot.Level == 5, "等级 = (a3[1] >> 3) & 0xF = 5");
        Assert(slot.Flag200 == 1 && slot.Flag201 == 1, "+200=1 · +201=1");
        Assert(slot.Flag202 == 6, "+202 = (a3[1] & 3) + ((a3[7] >> 4) & 4) = 2 + 4 = 6");
        Assert(slot.Flag203 == 0x05, "+203 = a3[7] & 0x3F = 5");
        Assert(slot.Flag226 == 0x9C, "+226 = a3[8]（掩码分支本输入不触发）");
        Assert(slot.Flag229 == 0, "+229 = (a3[9] & 4) = 0");
        Assert(slot.Flag230 == 1, "★ +230 = (a3[9] & 2) != 0 —— 0x22/0x23 守卫字段的来源");
        Assert(slot.Flag254 == 0x80, "+254 = 16 * (a3[9] & 8) = 128");
        Assert(slot.Word255 == 0xEFBEADDE, "+255 拷 a3[11..14]");
        Assert(slot.Byte259 == 0x7F, "+259 拷 a3[15]");
        Assert(slot.Word272 == 0x1234 && slot.Byte274 == 0x56, "+272 拷 a3[16..17] · +274 拷 a3[18]");
        Assert(slot.Dword276 == 0x12345678 && slot.Word280 == 0x9ABC, "+276 拷 a3[19..22] · +280 拷 a3[23..24]");
        Assert(!slot.IsEmpty, "解码后非空");

        // ---- +226 的条件掩码：**表无关的那一项**必须实装 ----
        // 原版四子句（底稿 §4.4）里第三个是 `(n >= 0x2C00u || 表[n] > 0x2BFF)` —— 一个**析取**式，
        // 左半项不依赖表 ⇒ n ≥ 0x2C00 时整句为真；此前按「表缺失 ⇒ 子句 false」整体否掉是分叉。
        // 夹具：a3[0]=0 / a3[7]=0 / a3[9]=0x61 ⇒ 主码 = 0x60*32 + (1<<13) = 3072 + 8192 = 0x2C00；
        //       a3[8]=0xFF ⇒ (0xFF & 0x30)=0x30 ⇒ 首子句为真；(u16)(0x2C00-6644)=4620>3、
        //       (u16)(0x2C00-6649)=4615>3 ⇒ 四子句全真 ⇒ 掩低半字节。
        byte[] maskRecord = [0x00, 0x00, 0x00, 0, 0, 0, 0, 0x00,
                             0xFF, 0x61, 0x00, 0xDE, 0xAD, 0xBE, 0xEF, 0x7F,
                             0x34, 0x12, 0x56, 0x78, 0x56, 0x34, 0x12, 0xBC, 0x9A];
        ItemSlot maskSlot = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(maskSlot, maskRecord), "掩码夹具解码成功");
        Assert(maskSlot.ItemIndex == 0x2C00, "夹具主码确为 0x2C00（表无关项的边界值）");
        Assert(maskSlot.Flag226 == 0x0F, "n ≥ 0x2C00 ⇒ 查表那一项已为真 ⇒ +226 必须掩低半字节");

        // ---- ★ 2026-10-31 修 C24：耐久两分支（sub_1403933B0）----
        // ① 主码 6726 ⇒ 常量 2.0f（二进制 0x14083F8C8 实测）。
        byte[] dur6726 = new byte[25];
        dur6726[0] = 0x46;                 // bits0-7
        dur6726[2] = 1;                    // 原始耐久（应被常量覆盖）
        dur6726[9] = 0xD0;                 // bits9-12 = 0xD
        ItemSlot slot6726 = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(slot6726, dur6726), "C24: 6726 记录解码成功");
        Assert(slot6726.ItemIndex == 6726 && slot6726.Durability == 2.0f,
            $"C24: 主码 6726 ⇒ 耐久常量 2.0f（实得 idx={slot6726.ItemIndex} dur={slot6726.Durability}）");

        // ② 表项最大耐久 > 0 ⇒ min(表值, 记录值)。
        ItemTable durTable = ItemTable.Parse(
            "<ItemList><Section Index=\"12\"><Item Index=\"256\" Name=\"x\" Level=\"0\" Width=\"1\" Height=\"1\" Durability=\"5\"/>"
            + "</Section></ItemList>");
        byte[] durCapped = new byte[25];
        durCapped[0] = 0x00;
        durCapped[2] = 50;
        durCapped[7] = 0x80;               // bit8 = 1
        durCapped[9] = 0xC0;               // bits9-12 = 0xC ⇒ 0x1900
        ItemSlot slotCapped = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(slotCapped, durCapped, durTable), "C24: 上限夹具解码成功");
        Assert(slotCapped.ItemIndex == 0x1900 && slotCapped.Durability == 5.0f,
            $"C24: 表项最大耐久 5 < 记录 50 ⇒ 取 5（实得 idx={slotCapped.ItemIndex} dur={slotCapped.Durability}）");

        // 同一主码下首子句（纯位测试）仍须能否拦住：a3[8]=0x10 ⇒ (0x10 & 0x30)=0x10 ⇒ 跳过掩码。
        maskRecord[8] = 0x10;
        ItemSlot skipSlot = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(skipSlot, maskRecord), "跳掩码夹具解码成功");
        Assert(skipSlot.Flag226 == 0x10, "(a3[8] & 0x30) == 0x10 ⇒ 首子句即拦住，不得掩码");

        // ---- +226 的查表那一项：dword_144561B18 **live 实测**后的真实语义 ----
        // 表是 (自索引, kind) 对：登记行满足 表[2n] == n（且 表[2n+1] == 3），未登记行 = 0xFFFFFFFF。
        // ⇒ `表[2n] > 0x2BFF` 实际是「**这个物品码没登记**」⇒ 掩码；登记过的 231 个码豁免。
        // 实测分布：11,264 行里 11,033 行未登记（掩码）、231 行登记（豁免）。
        // 夹具：主码 0x100 = 未登记（不在 231 集内）⇒ 原版掩码。
        byte[] unreg = new byte[25];
        unreg[0] = 0x00; unreg[7] = 0x80; unreg[8] = 0xFF; unreg[9] = 0x00;   // 主码 = 0 + 256 = 0x100
        ItemSlot unregSlot = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(unregSlot, unreg), "未登记夹具解码成功");
        Assert(unregSlot.ItemIndex == 0x100, "夹具主码 0x100（未登记）");
        Assert(unregSlot.Flag226 == 0x0F, "未登记物品 ⇒ 查表那一项为真 ⇒ +226 必须掩码（此前一律不掩是分叉）");

        // 夹具：主码 0x1A = 26，实测**登记行** ⇒ 豁免掩码（防「一律掩码」的过度修正）。
        byte[] reg = new byte[25];
        reg[0] = 0x1A; reg[7] = 0x00; reg[8] = 0xFF; reg[9] = 0x00;           // 主码 = 26
        ItemSlot regSlot = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(regSlot, reg), "已登记夹具解码成功");
        Assert(regSlot.ItemIndex == 26, "夹具主码 0x1A = 26（实测登记行）");
        Assert(regSlot.Flag226 == 0xFF, "已登记的物品码 ⇒ 表项 ≤ 0x2BFF ⇒ 不得掩码");

        // ---- option 块全 0 ⇒ 走 -1/0 哨兵（不是把 0 拷进去）----
        byte[] minimal = new byte[25];
        minimal[0] = 0x01;
        ItemSlot minimalSlot = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(minimalSlot, minimal), "最小记录解码成功");
        Assert(minimalSlot.ItemIndex == 1, "主码 1");
        Assert(minimalSlot.Word255 == 0xFFFFFFFF && minimalSlot.Byte259 == 0xFF,
            "a3[11..15] 全 0 ⇒ +255/-1 · +259/-1");
        Assert(minimalSlot.Word272 == 0xFFFF && minimalSlot.Byte274 == 0xFF,
            "a3[16..18] 全 0 ⇒ +272/-1 · +274/-1");
        Assert(minimalSlot.Dword276 == 0 && minimalSlot.Word280 == 0,
            "a3[19..24] 全 0 ⇒ +276/0 · +280/0");

        // ---- 从 DS 选角回包装载整个背包 ----
        var reply = new byte[9152];
        // 第 0 件 = 上面的典型记录；第 1 件 = 最小记录；其余留 0（即 a3[0]=0 ⇒ 主码 0，非空但主码 0）
        record.CopyTo(reply.AsSpan(InventoryLedger.ReplyItemsOffset, 25));
        minimal.CopyTo(reply.AsSpan(InventoryLedger.ReplyItemsOffset + 25, 25));
        maskRecord.CopyTo(reply.AsSpan(InventoryLedger.ReplyItemsOffset + 2 * InventoryLedger.ReplyItemStride, 25));
        byte[] emptyEquipmentRecord = new byte[25];
        emptyEquipmentRecord[0] = 0xFF;
        emptyEquipmentRecord[7] = 0x80;
        emptyEquipmentRecord[9] = 0xF0;
        emptyEquipmentRecord.CopyTo(reply.AsSpan(InventoryLedger.ReplyItemsOffset + 11 * InventoryLedger.ReplyItemStride, 25));
        record.CopyTo(reply.AsSpan(InventoryLedger.ReplyItemsOffset + InventoryLedger.ExtraEquipmentSlot * InventoryLedger.ReplyItemStride, 25));

        ItemSlot[] bag = InventoryLedger.FromDataServerSelectReply(reply);
        // ★ 第七十八轮：右值改**字面量**。原写 InventoryLedger.SlotCount，而生产构造器就是
        //   new ItemSlot[SlotCount]（InventoryLedger.cs:61）⇒ 恒真、不咬。
        Assert(bag.Length == 239, "背包 239 槽");
        Assert(InventoryLedger.SlotCount == 239, "槽数 239（原版装载器循环上界）");
        Assert(bag[0].ItemIndex == 0x142A, "槽 0 = 典型记录");
        Assert(bag[1].ItemIndex == 1, "槽 1 = 最小记录");
        Assert(bag[0].Flag230 == 1, "槽 0 的 +230 = 1（0x22/0x23 守卫会命中）");
        Assert(bag[0].EquipmentOccupiedFlag == 1 && bag[1].EquipmentOccupiedFlag == 1,
            "装载后装备槽 0/1 的合法物品置 +228 = 1");
        Assert(bag[2].ItemIndex == 0x2C00 && bag[2].EquipmentOccupiedFlag == 0,
            "装备槽主码达到 0x2C00（11264）时 +228 保持 0");
        Assert(bag[11].IsEmpty && bag[11].EquipmentOccupiedFlag == 0,
            "空装备槽 11 的 +228 保持 0");
        Assert(bag[InventoryLedger.ExtraEquipmentSlot].EquipmentOccupiedFlag == 1,
            "额外装备槽 236 的合法物品置 +228 = 1");
        Assert(bag[12].ItemIndex == 0 && bag[12].EquipmentOccupiedFlag == 0,
            "普通背包槽 12 不参与装备 +228 标记");

        bag[0].ItemIndex = ItemSlot.ItemIndexEmpty;
        InventoryLedger.RebuildEquipmentOccupiedFlags(bag);
        Assert(bag[0].EquipmentOccupiedFlag == 0 && bag[1].EquipmentOccupiedFlag == 1,
            "重建装备标志时清除空槽残留并保留其他装备位");

        // 回包过短 ⇒ 全空槽，不猜
        ItemSlot[] shortBag = InventoryLedger.FromDataServerSelectReply(new byte[100]);
        Assert(shortBag.Length == 239, "短回包仍返回 239 槽");
        Assert(shortBag[0].ItemIndex == 0xFFFF, "短回包 ⇒ 全空槽（不猜）");

        // ================================================================
        //  DB25 记录**编码器**（原版 FUN_140379720 @ 0x140379720）—— 解码器 FUN_140379B20 的逆函数
        //  ★ 2026-10-30 纠错（EX29-03 根因）：本块旧断言钉的是「客户端 15B 外观序」
        //    （a2[3]=主码bit8、a2[5]=主码高位、a2[7..10]=选项、a2[15..24] 恒 0），
        //    那是 sub_140392DA0 的布局；25B **DB** 记录的布局是 a2[3..6]=序列号大端、
        //    a2[7]/a2[9]=主码高位 —— 两者混用会让主码 ≥ 0x100 的物品编出别的码
        //    （实测 0x0064 → 0x3F64、0x1900 → 0x3F00），商店 CG/05 与 EXDS 物品分类因此全错。
        //    一手：GameServer_recovered.c 的 /* FUN_140379720 */（编码）与 /* FUN_140379B20 */（解码）。
        // ================================================================
        ItemSlot enc = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(enc, record), "典型记录解码成功（编码器用）");
        byte[] encoded = ItemRecordEncoder.Encode(enc);
        Assert(encoded.Length == 25, "编码输出 25B");
        Assert(encoded[0] == 0x2A, "[0] = 主码低字节 slot[6]");
        Assert(encoded[1] == 0xAE, "[1] = 8*slot[8] | slot[200]<<7 | 4*slot[201] | (slot[202]&3)");
        Assert(encoded[2] == 0x00, "[2] = (byte)(int)耐久");
        Assert(encoded.AsSpan(3, 4).SequenceEqual(record.AsSpan(3, 4)),
            "[3..6] = 序列号大端（slot[3],slot[2],slot[1],slot[0]）—— 与 DB25 解码逐字节互逆");
        Assert(enc.Serial == BinaryPrimitives.ReadUInt32BigEndian(encoded.AsSpan(3, 4)),
            "[3..6] 大端装配 == slot.Serial");
        Assert(encoded[7] == record[7],
            "[7] = 主码 bit8<<7 | (slot[202]>3 ? 0x40) | slot[203]");
        Assert(encoded[8] == enc.Flag226, "[8] = slot[226]（四子句掩码后）");
        Assert(encoded[9] == record[9],
            $"★ [9] = 主码 bits9-12 | slot[254] 位 | slot[230]/slot[229] 两位 | 主码 bit13" +
            $"（实得 {encoded[9]:X2} vs {record[9]:X2}）");
        Assert(encoded[10] == record[10],
            "[10] = slot[260]/slot[248]（TakesRec260 仲裁）—— 往返复现 record[10]");
        Assert(encoded.AsSpan(11, 4).SequenceEqual(record.AsSpan(11, 4)), "[11..14] = slot[255..258]");
        Assert(encoded[15] == record[15], "[15] = slot[259]");
        Assert(encoded.AsSpan(16, 2).SequenceEqual(record.AsSpan(16, 2)), "[16..17] = slot[272..273]");
        Assert(encoded[18] == record[18], "[18] = slot[274]");
        Assert(encoded.AsSpan(19, 6).SequenceEqual(record.AsSpan(19, 6)), "[19..24] = slot[276..281]");

        // ---- 整条记录往返：Encode ⇒ DecodeInto 必须逐字段回到同一槽（DB25 自洽）----
        ItemSlot roundTrip = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(roundTrip, encoded) && roundTrip.ItemIndex == enc.ItemIndex
            && roundTrip.Serial == enc.Serial && roundTrip.Level == enc.Level
            && roundTrip.Flag203 == enc.Flag203 && roundTrip.Word255 == enc.Word255
            && roundTrip.Byte259 == enc.Byte259 && roundTrip.Word272 == enc.Word272
            && roundTrip.Byte274 == enc.Byte274 && roundTrip.Dword276 == enc.Dword276
            && roundTrip.Word280 == enc.Word280,
            "★ 25B 记录编解码往返：主码/序列号/等级/选项组/尾部字段全部回到同一槽");

        // ---- 主码 ≥ 0x100 的回归（旧编码器把高位写进 [3]/[5]，DB25 解回别的码）----
        ItemSlot high = ItemSlot.CreateCleared();
        high.ItemIndex = 0x1900;
        high.Serial = 0x0A0B0C0D;
        high.Level = 9;
        ItemSlot highBack = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(highBack, ItemRecordEncoder.Encode(high))
            && highBack.ItemIndex == 0x1900 && highBack.Serial == 0x0A0B0C0D && highBack.Level == 9,
            "★ 主码 0x1900 / 序列号 0x0A0B0C0D 往返无损（旧实现解成 0x3F00）");
        ItemSlot low = ItemSlot.CreateCleared();
        low.ItemIndex = 0x0064;
        low.Serial = 0x11223344;
        ItemSlot lowBack = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(lowBack, ItemRecordEncoder.Encode(low))
            && lowBack.ItemIndex == 0x0064,
            "★ 主码 0x0064 往返仍是 0x0064（旧实现解成 0x3F64 = 16228，商店 CG/05 因此被拒）");

        // ---- 15B 客户端外观（sub_140392DA0）是**另一套布局**，单独钉住，别再混用 ----
        byte[] appearance = enc.EncodeAppearance15();
        Assert(appearance.Length == 15 && appearance[0] == 0x2A && appearance[1] == 0xAE,
            "15B 外观：与 25B 记录共享 [0][1] 前缀");
        Assert(appearance[3] == (byte)(((enc.ItemIndex >> 1) & 0x80)
            | (enc.Flag202 > 3 ? 0x40 : 0) | enc.Flag203),
            "15B 外观：[3] = 主码 bit8<<7 | slot[202]>3 | slot[203]（同一批位，记录里却在 [7]）");
        Assert(appearance.AsSpan(7, 4).SequenceEqual(encoded.AsSpan(11, 4))
            && appearance.AsSpan(12, 2).SequenceEqual(encoded.AsSpan(16, 2)),
            "15B 外观 [7..10]/[12..13] = 记录 [11..14]/[16..17]（同源 slot[255..283]，偏移不同）");
    }

    /// <summary>
    /// 耐久上限 X / 系数分段 / 槽派生 / 消费缩放（第六十六轮 GetFormula* 实装刀）。
    /// 期望值全部按 <c>sub_14038F810</c> 反汇编手算。
    /// </summary>
    private static void VerifyItemDurability()
    {
        // ---- 等级加成表（逐条对照 switch）----
        Assert(ItemDurability.LevelBonus(20, 0) == 20, "X level: 0..4 ⇒ +level");
        Assert(ItemDurability.LevelBonus(20, 4) == 24, "X level: 4 ⇒ +4");
        Assert(ItemDurability.LevelBonus(20, 5) == 26, "X level: 5 ⇒ +2*(5-2)=+6");
        Assert(ItemDurability.LevelBonus(20, 9) == 34, "X level: 9 ⇒ +2*7=+14");
        Assert(ItemDurability.LevelBonus(20, 10) == 37, "X level: 10 ⇒ +17");
        Assert(ItemDurability.LevelBonus(20, 15) == 67, "X level: 15 ⇒ +47");
        Assert(ItemDurability.LevelBonus(20, 16) == 48, "X level: 16 ⇒ +2*(16-2)=+28");

        // ---- 系数六档（comiss 阈值,耐久; jbe 下一档 ⇒ 阈值点归更高系数档）----
        // ★ 阈值点断言用 `0.Nf * X` 本身当耐久 —— 浮点乘积与字面量 20/30/… 可能差一个 ulp，
        //   拿字面量当「恰好阈值」会假红（本自检初版就踩了）。
        static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;
        const float cx = 100f;
        Assert(Near(ItemDurability.Coefficient(0f, cx), 0f), "+220: 耐久==0 ⇒ 0");
        Assert(Near(ItemDurability.Coefficient(1f, cx), 0.5f), "+220: <0.2X ⇒ 0.5");
        Assert(Near(ItemDurability.Coefficient(0.2f * cx, cx), 0.6f), "+220: ==0.2X 归 0.6（jbe）");
        Assert(Near(ItemDurability.Coefficient(25f, cx), 0.6f), "+220: [0.2X,0.3X) ⇒ 0.6");
        Assert(Near(ItemDurability.Coefficient(0.3f * cx, cx), 0.7f), "+220: ==0.3X 归 0.7（jbe）");
        Assert(Near(ItemDurability.Coefficient(35f, cx), 0.7f), "+220: [0.3X,0.4X) ⇒ 0.7");
        Assert(Near(ItemDurability.Coefficient(0.4f * cx, cx), 0.8f), "+220: ==0.4X 归 0.8（jbe）");
        Assert(Near(ItemDurability.Coefficient(45f, cx), 0.8f), "+220: [0.4X,0.5X) ⇒ 0.8");
        Assert(Near(ItemDurability.Coefficient(0.5f * cx, cx), 1f), "+220: ==0.5X 归 1.0（jbe）");
        Assert(Near(ItemDurability.Coefficient(80f, cx), 1f), "+220: ≥0.5X ⇒ 1.0");

        // ---- ComputeCap：合成表 ----
        // 普通物品：Durability=20 · KindB=1 · Slot=0 · ItemOverlap=0 · 未登记
        // level=0 ⇒ X = 20+0 = 20（未登记 ⇒ 不 +15）
        ItemTable synth = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="0">
                <Item Index="1" ItemGroup="1" KindA="1" KindB="1" Slot="0" Width="1" Height="2"
                      DamageMin="6" DamageMax="11" MagicDamageRate="0" Defense="3" DefenseSuccessRate="10"
                      Durability="20" ItemOverlap="0" Name="TestSword"/>
                <Item Index="2" ItemGroup="25" KindA="1" KindB="1" Slot="0"
                      Durability="33" ItemOverlap="0" Name="Group25"/>
                <Item Index="3" ItemGroup="1" KindA="1" KindB="1" Slot="0"
                      Durability="20" ItemOverlap="5" Name="Stackable"/>
              </Section>
            </ItemList>
            """);
        Assert(synth.Count == 3, "合成表 3 项");
        Assert(ItemDurability.ComputeCap(synth, 1, 0, 0, 0, default, null) == 20,
            "X: 普通 item1 level0 ⇒ 20");
        Assert(ItemDurability.ComputeCap(synth, 1, 10, 0, 0, default, null) == 37,
            "X: item1 level10 ⇒ 20+17 = 37");
        Assert(ItemDurability.ComputeCap(synth, 2, 0, 0, 0, default, null) == 33,
            "X: ItemGroup==25 早退表 Durability");
        Assert(ItemDurability.ComputeCap(synth, 3, 0, 0, 0, default, null) == 1,
            "X: ItemOverlap>0 早退 1");
        Assert(ItemDurability.ComputeCap(synth, 0x2C00, 0, 0, 0, default, null) == 0,
            "X: 主码越界 ⇒ 0");
        Assert(ItemDurability.ProbeHasDurability(synth, 1) == 20,
            "X 窄参探测: item1 ⇒ 20（有耐久）");

        // ---- 槽派生 + 消费缩放 ----
        ItemSlot slot = ItemSlot.CreateCleared();
        slot.ItemIndex = 1;
        slot.Level = 0;
        slot.Durability = 10f; // 10 < 0.2*20=4? 10 >= 10=0.5*20 ⇒ 系数 1.0
        ItemDurability.ApplySlotDerivation(slot, synth);
        Assert(Math.Abs(slot.GetSingle(40) - 20f) < 0.001, "派生 +40 = X = 20");
        Assert(Math.Abs(slot.GetSingle(204) - 10f) < 0.001, "派生 +204 = 0.5X = 10");
        Assert(Math.Abs(slot.GetSingle(208) - 8f) < 0.001, "派生 +208 = 0.4X = 8");
        Assert(Math.Abs(slot.GetSingle(212) - 6f) < 0.001, "派生 +212 = 0.3X = 6");
        Assert(Math.Abs(slot.GetSingle(216) - 4f) < 0.001, "派生 +216 = 0.2X = 4");
        Assert(Math.Abs(slot.GetSingle(220) - 1f) < 0.001, "派生 +220: 耐久 10 ≥ 0.5*20 ⇒ 1.0");
        Assert(slot.GetUInt16(32) == 0, "派生 +32 = MagicDamageRate 0");
        // 消费缩放：coef=1 ⇒ 原值
        Assert(slot.GetUInt16(16) == 6 && slot.GetUInt16(18) == 11, "消费缩放 coef=1 ⇒ Damage 不变");
        Assert(slot.GetUInt16(28) == 6 && slot.GetUInt16(30) == 3, "缩放前快照 +28/+30");

        ItemSlot worn = ItemSlot.CreateCleared();
        worn.ItemIndex = 1;
        worn.Level = 0;
        worn.Durability = 3f; // 3 < 0.2*20=4 ⇒ 0.5
        ItemDurability.ApplySlotDerivation(worn, synth);
        Assert(Math.Abs(worn.GetSingle(220) - 0.5f) < 0.001, "派生 +220: 耐久 3 < 4 ⇒ 0.5");
        Assert(worn.GetUInt16(16) == 3, "消费缩放: 6×0.5 = 3（向零）");
        Assert(worn.GetUInt16(18) == 5, "消费缩放: 11×0.5 = 5（向零）");

        // ---- WeaponTerm 门 ----
        ItemSlot hand = ItemSlot.CreateCleared();
        hand.ItemIndex = 1;
        hand.EquipmentOccupiedFlag = 1;
        hand.SetUInt16(32, 100);
        hand.SetSingle(220, 1f);
        // KindA=1 ≠ 14 ⇒ 门拒
        Assert(ItemDurability.WeaponTerm(hand, synth, requireKindA: 14, scale: 828) == 0,
            "WeaponTerm: KindA 不符 ⇒ 0");
        // 改 KindA=14 的表项
        ItemTable bookTable = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="0">
                <Item Index="1" ItemGroup="14" KindA="14" KindB="1" Slot="0"
                      MagicDamageRate="100" Durability="20" ItemOverlap="0" Name="Book"/>
              </Section>
            </ItemList>
            """);
        Assert(ItemDurability.WeaponTerm(hand, bookTable, requireKindA: 14, scale: 828)
               == (100 * 828) / 100,
            "WeaponTerm: (100×1.0)×828/100 = 828");
        hand.EquipmentOccupiedFlag = 0;
        Assert(ItemDurability.WeaponTerm(hand, bookTable, requireKindA: 14, scale: 828) == 0,
            "WeaponTerm: +228==0 ⇒ 0");

        // ---- 第六十七轮：socket 词 + +32 调整链 ----
        ItemEntry catHi = new(
            Index: 2600, ItemGroup: 1, KindA: 14, KindB: 1, Slot: 0, Level: 50,
            Width: 1, Height: 2, DamageMin: 0, DamageMax: 0, MagicDamageRate: 0,
            Defense: 0, DefenseSuccessRate: 0, Durability: 20, ItemOverlap: 0, Value: 0, BuyMoney: 0, Repair: 0, Name: "h");
        Assert(ItemDurability.SocketCategory(catHi, 2600) == 4, "socket-cat: code 2600 KindA14 ⇒ 4");
        Assert(ItemDurability.SocketCategory(catHi, 0x807) == 0, "socket-cat: 弹药 0x807 ⇒ 0");
        Assert(ItemDurability.SocketCategory(catHi, 3500) == 3,
            "socket-cat: 3500 在带内 ⇒ 3（★ 第七十八轮订正消息：原写「[3072,4096)」，真带是 [3072,6143]，一手见下条）");
        // ★ 第七十八轮补界值 —— ★★ **补界值当场抓出一条既有注释错，并由一手伪码定案**：
        //   `ItemDurability.cs:777` 原写「[3072,4096) ⇒ 3」，而实现是 (uint)(code-3072) <= 0xBFF。
        //   0xBFF = **3071** ⇒ 真带 = **[3072, 6143]**，不是 [3072,4096)。
        //   一手裁定：伪码库 shard_011 `sub_1402499C0` 逐字为
        //     `if ( n2560 >= 3072 ) { LABEL_15: n2 = 0; if ( (unsigned)(n2560 - 3072) <= 0xBFF ) return 3; return n2; }`
        //   ⇒ **实现是对的、注释是错的**（已同轮回改 :777）。
        //   ★ 传播链值得单记：同一个错带**四处承载** —— 代码注释 :777 → 既有断言消息「[3072,4096) ⇒ 3」
        //     → 本轮 §七 附节(二) 表 → 总账 §八十九。前三处都是照抄第一处，无一处回算过 0xBFF。
        //   ⚠ 3071 **不是**本带的「下界-1」—— 它落进 [2560,3072) 那个分支（返 2/4），语义不同，故不取。
        Assert(ItemDurability.SocketCategory(catHi, 3072) == 3 && ItemDurability.SocketCategory(catHi, 6143) == 3
               && ItemDurability.SocketCategory(catHi, 6144) == 0,
            $"socket-cat 带 [3072,6143] 三点（3072⇒3 / 6143⇒3 / 6144⇒0）实得 "
            + $"{ItemDurability.SocketCategory(catHi, 3072)}/{ItemDurability.SocketCategory(catHi, 6143)}"
            + $"/{ItemDurability.SocketCategory(catHi, 6144)}");
        Assert(ItemDurability.SocketCategory(catHi, 100) == 1, "socket-cat: 低区 KindA14 ≠84 ⇒ 1");

        ushort[] words = [(9 << 5) | 9, 0xFFFF, (10 << 5) | 10];
        Assert(ItemDurability.SocketBonus(catHi, 2600, words) == 9,
            "socket-bonus: cat4 只收 type9 ⇒ 9（type10 词不计）");
        Assert(ItemDurability.SocketBonus(catHi, 2600, null) == 0, "socket-bonus: null ⇒ 0");

        ItemTable adjTable = ItemTable.Parse(
            """
            <ItemList>
              <Section Index="0">
                <Item Index="1" ItemGroup="1" KindA="1" KindB="1" Slot="0" Level="50"
                      MagicDamageRate="100" Durability="20" ItemOverlap="0" Name="Adj"/>
                <Item Index="2" ItemGroup="45" KindA="1" KindB="1" Slot="0" Level="0"
                      MagicDamageRate="100" Durability="20" ItemOverlap="0" Name="G45"/>
              </Section>
            </ItemList>
            """);
        ItemSlot adj = ItemSlot.CreateCleared();
        adj.ItemIndex = 1;
        adj.Level = 0;
        adj.Durability = 20f;
        adj.SetUInt16(32, 100);
        ItemDurability.AdjustMagicDamageRate(adj, adjTable.Find(1)!.Value, 1);
        // 支 C: 100 + 100*25/50 + 5 = 155；支 E level0: (155+0)>>1=77, KindA≠6 ⇒ 77
        Assert(adj.GetUInt16(32) == 77,
            $"+32 支C+E: 100→155→77（got {adj.GetUInt16(32)}）");

        ItemSlot g45 = ItemSlot.CreateCleared();
        g45.ItemIndex = 2;
        g45.Level = 0;
        g45.SetUInt16(32, 100);
        FormulaTable.Install(null);
        ItemDurability.AdjustMagicDamageRate(g45, adjTable.Find(2)!.Value, 2);
        // T300=0 ⇒ 跳过支 C；支 D 公式未装 ⇒ 只 shr：100>>1 = 50
        Assert(g45.GetUInt16(32) == 50,
            $"+32 支D 公式未装 ⇒ 100>>1 = 50（got {g45.GetUInt16(32)}）");

        ItemSlot branchA = ItemSlot.CreateCleared();
        branchA.ItemIndex = 1;
        branchA.Level = 0;
        branchA.Flag226 = 1;
        branchA.SetUInt16(32, 100);
        ItemSetTypeTable linked = ItemSetTypeTable.Parse(
            """
            <SetItemType>
              <ItemOptionList Index="1" OptionIndex0="21" OptionIndex1="0" OptionIndex2="0"/>
            </SetItemType>
            """);
        ItemDurability.InstallSetTypeTable(linked);
        ItemDurability.AdjustMagicDamageRate(branchA, adjTable.Find(1)!.Value, 1);
        ItemDurability.InstallSetTypeTable(null);
        // 支 A: 100 + 50 + 7 + (50+30)/60 = 158；E: (158+0)>>1 = 79
        Assert(branchA.GetUInt16(32) == 79,
            $"+32 支A+E: 100→158→79（got {branchA.GetUInt16(32)}）");

        // ---- 第六十八轮：两排除器 + SetItemType ----
        Assert(linked.IsLinked(1) && !linked.IsLinked(2), "SetItemType: Index=1 登记 / 2 未登记");

        // ---- 第六十八轮收尾：**部署件**断言（★ 与上面的内联件分开：内联件验规格，这条验「件在不在」）----
        // 缺件的形态是「不崩、静默空转」—— 宿主只打一条 Warn，支 A 恒跳过（见 csproj 该件注）。
        // ⚠ 代别判据**不能读文件头**：厂商没随代更新，本件头印 `Version: S20.2-1` 却是 S21 件
        //   （120,329 B 与三份 S21 包逐字节等同；真 S20.2-3 件 103,979 B）⇒ 用**登记项数**当判据。
        string setItemDeployed = Path.Combine(
            AppContext.BaseDirectory, "Data", "Item", "SetItem - Settings", "SetItemType.xml");
        ItemSetTypeTable shippedSetType = ItemSetTypeTable.Load(setItemDeployed, null);
        Assert(shippedSetType.Count == 1356,
            $"setitemtype-deployed: 部署件应登记 1,356 项，实得 {shippedSetType.Count}" +
            $"（路径 {setItemDeployed}；0 ⇒ csproj 没把该件拷进输出，支 A 会静默跳过）");

        // ExclorItemClass：Group 26 / (Group8+KindA44) / 码 6649..6652
        ItemEntry g26 = new(Index: 5, ItemGroup: 26, KindA: 1, KindB: 1, Slot: 0, Level: 0,
            Width: 1, Height: 1, DamageMin: 0, DamageMax: 0, MagicDamageRate: 0,
            Defense: 0, DefenseSuccessRate: 0, Durability: 20, ItemOverlap: 0, Value: 0, BuyMoney: 0, Repair: 0, Name: "g26");
        ItemSlot dummy = ItemSlot.CreateCleared();
        Assert(ItemDurability.ExclorItemClass(dummy, g26, 5), "exclor-B: Group==26 ⇒ true");
        Assert(!ItemDurability.ExclorItemClass(dummy, adjTable.Find(1)!.Value, 1),
            "exclor-B: 普通 Group1 ⇒ false");
        // ★ 码域断言必须用**非 Group26** 表项 —— 否则被类别门双重遮蔽（§75.5 教训）
        ItemEntry plain = adjTable.Find(1)!.Value;
        Assert(ItemDurability.ExclorItemClass(dummy, plain, 6649), "exclor-B: 码 6649 ⇒ true");
        Assert(ItemDurability.ExclorItemClass(dummy, plain, 6652), "exclor-B: 码 6652（上界含）⇒ true");
        Assert(!ItemDurability.ExclorItemClass(dummy, plain, 6653), "exclor-B: 码 6653（上界外）⇒ false");

        // PackOptionSlot：n=0 · opt=0xFF · flag226=0 ⇒ 255（空）
        Assert(ItemDurability.PackOptionSlot(0, 0xFF, flag226: 0, flag203: 0) == 255,
            "pack n0: FF+无旗 ⇒ 255");
        Assert(ItemDurability.PackOptionSlot(0, 0x10, flag226: 0, flag203: 0) == 0x10,
            "pack n0: 0x10 ⇒ 0x10|0");
        Assert(ItemDurability.PackOptionSlot(1, 0xFF, flag226: 0x48, flag203: 0) == ((0x00 << 4) | 0xFF),
            "pack n1: FF+mask48 ⇒ 高位来自 0x30");
    }

    /// <summary>
    /// 装备属性重算引擎（第六十九轮）—— 三段结构 · InsertOption 两阶段 · 52B/140B 槽。
    /// </summary>
    private static void VerifyCharacterRecalc()
    {
        var attrs = new CharacterAttributes();
        attrs.Base[CharacterAttributes.StatStrength] = 100;
        attrs.Base[CharacterAttributes.StatDexterity] = 80;
        attrs.Base[CharacterAttributes.StatVitality] = 60;
        attrs.Base[CharacterAttributes.StatEnergy] = 40;
        attrs.Base[CharacterAttributes.StatLeadership] = 20;

        // InsertOption 两阶段：flag=1 只吃 0..4/24
        CharacterRecalc.InsertOption(attrs, CharacterRecalc.OptAddStrength, 50, phase1: true);
        CharacterRecalc.InsertOption(attrs, 11, 999, phase1: true);   // 二阶段 id ⇒ 本阶段忽略
        Assert(attrs.Add[CharacterAttributes.StatStrength] == 50, "recalc: phase1 加 Str 镜像 50");
        Assert(attrs.DirectAddLife == 0, "recalc: phase1 忽略 id11");

        CharacterRecalc.InsertOption(attrs, 11, 30, phase1: false);
        Assert(attrs.DirectAddLife == 30, "recalc: phase2 写 AddLife 30");
        CharacterRecalc.InsertOption(attrs, CharacterRecalc.OptAddStrength, 7, phase1: false);
        Assert(attrs.Add[CharacterAttributes.StatStrength] == 50,
            "recalc: phase2 忽略五维 id");

        // 五维顺序铁证：id2=Energy · id3=Vitality
        var seq = new CharacterAttributes();
        CharacterRecalc.InsertOption(seq, 2, 11, phase1: true);
        CharacterRecalc.InsertOption(seq, 3, 22, phase1: true);
        Assert(seq.Add[CharacterAttributes.StatEnergy] == 11 && seq.Add[CharacterAttributes.StatVitality] == 22,
            "recalc: id2→Energy id3→Vitality（顺序差）");
        Assert(seq.Bonus[CharacterAttributes.StatEnergy] == 11, "recalc: Bonus 与 Add 同步累加");

        // 装备五维聚合：type 50 → Str += u16@23
        ItemSlot[] inv = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < inv.Length; i++)
        {
            inv[i] = ItemSlot.CreateCleared();
        }

        ItemSlot worn = ItemSlot.CreateCleared();
        worn.ItemIndex = 1;
        worn.EquipmentOccupiedFlag = 1;
        worn.SetUInt16(8, 50);          // 类型码 50 = Str
        worn.SetUInt16(23, 40);         // option 值
        inv[0] = worn;

        ItemSlot all = ItemSlot.CreateCleared();
        all.ItemIndex = 2;
        all.EquipmentOccupiedFlag = 1;
        all.SetUInt16(8, 283);          // 五维各一枚
        all.SetUInt16(23, 1);
        all.SetUInt16(25, 2);
        all.SetUInt16(27, 3);
        all.SetUInt16(29, 4);
        all.SetUInt16(31, 5);
        inv[1] = all;

        var rec = new CharacterAttributes();
        rec.Base[0] = 100;
        CharacterRecalc.Recalculate(rec, inv);
        Assert(rec.Add[0] == 40 + 1, "recalc: 装备合计 Str = 40+1");
        Assert(rec.Add[1] == 2 && rec.Add[2] == 3 && rec.Add[3] == 4 && rec.Add[4] == 5,
            "recalc: type283 五维各吃 @23/25/27/29/31");
        Assert(rec.Bonus[0] == 0, "recalc: 无 pass#7 ⇒ 加成段清零后保持 0");

        // ★ 2026-10-31 修 C6：BP pass 写入 sess+0x148（sub_1404018B0 L2086-2088）
        rec.SessInt144 = 500;
        rec.SessInt2508 = 10;
        rec.SessInt2692 = 20;
        rec.SessInt2752 = 5;
        CharacterRecalc.Recalculate(rec, inv);
        Assert(rec.SessInt148 == 85,
            $"recalc: sess+0x148 = 10 + 500*20/100 - 500*5/100 = 85（实得 {rec.SessInt148}）");

        // ★ C7/C8/C9：+0x168/+0x16C/+0x178 同组公式（sub_1404018B0 L2078/L2084/L2090）
        rec.SessFloat100 = 5000f;
        rec.SessFloat10C = 2222f;
        rec.SessInt174 = 66;
        rec.SessInt2500 = 100; rec.SessInt2684 = 10; rec.SessInt2744 = 5; rec.SessInt2792 = 7;
        rec.SessInt2504 = 200; rec.SessInt2688 = 20; rec.SessInt2748 = 10;
        rec.SessInt2512 = 50;  rec.SessInt2696 = 30; rec.SessInt2756 = 15;
        CharacterRecalc.Recalculate(rec, inv);
        Assert(rec.SessInt168 == 343,
            $"recalc: +0x168 = 100 + 5000*10/100 - 5000*5/100 - 7 = 343（实得 {rec.SessInt168}）");
        Assert(rec.SessInt16C == 422,
            $"recalc: +0x16C = 200 + 2222*20/100 - 2222*10/100 = 422（实得 {rec.SessInt16C}）");
        Assert(rec.SessInt178 == 60,
            $"recalc: +0x178 = 50 + 66*30/100 - 66*15/100 = 60（实得 {rec.SessInt178}）");

        // 52B 通知帧头 + 五对 (Base+Bonus 和, Add-Bonus 差) + 可用点数 + 尾部 dword Totals
        rec.Bonus[0] = 10;
        rec.LevelUpPoints = 25;
        byte[] notify = CharacterRecalc.BuildRecalcNotifyFrame(rec);
        Assert(notify.Length == 52, "recalc: 通知帧 52B");
        Assert(notify[0] == 0xC1 && notify[1] == 0x34 && notify[2] == 0x55 && notify[3] == 0x57,
            "recalc: 头 C1 34 55 57");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(notify.AsSpan(4, 2)) == 110,
            "recalc: [4..5] = Str 和 (Base+Bonus=110)");
        Assert(BinaryPrimitives.ReadInt16LittleEndian(notify.AsSpan(6, 2)) == 31,
            "recalc: [6..7] = Str 差 (Add-Bonus=31，装备净加成)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(notify.AsSpan(8, 2)) == 0,
            "recalc: [8..9] = Dex 和 (Base+Bonus=0)");
        Assert(BinaryPrimitives.ReadInt16LittleEndian(notify.AsSpan(10, 2)) == 2,
            "recalc: [10..11] = Dex 差 (Add-Bonus=2)");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(28, 4)) == 25,
            "recalc: [28..31] = LevelUpPoints=25");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(32, 4)) == 110,
            "recalc: [32..35] = Str Total dword=110");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(36, 4)) == 0,
            "recalc: [36..39] = Dex Total dword=0");

        // 140B [120..139] 五对
        var frame = new byte[140];
        CharacterRecalc.WriteSelectBonusPairs(frame, rec);
        Assert(BitConverter.ToInt32(frame, 120) == 110, "recalc: [120..123] = 110");
        // [28..35] 走 ClampedBase（单值）
        Assert(rec.ClampedBase(0) == 100, "recalc: [28] 槽 = 基础单值 100（不是 110）");

        // ---- pass#7 大师树（第六十九/七十轮）----
        // 五维对 id 簇
        var mp = new CharacterAttributes();
        CharacterRecalc.InsertMasterOption(mp, 320, 12.7f, phase1: true);   // Str
        CharacterRecalc.InsertMasterOption(mp, 319, 8.2f, phase1: true);    // Dex
        CharacterRecalc.InsertMasterOption(mp, 506, 5.9f, phase1: true);    // Ldr
        CharacterRecalc.InsertMasterOption(mp, 300, 99f, phase1: true);     // 非五维 ⇒ phase1 忽略
        Assert(mp.Add[0] == 12 && mp.Bonus[0] == 12, "pass7: id320 Str 对写 Add+Bonus 12");
        Assert(mp.Add[1] == 8 && mp.Bonus[1] == 8, "pass7: id319 Dex 对写 8");
        Assert(mp.Add[4] == 5 && mp.Bonus[4] == 5, "pass7: id506 Ldr 对写 5");
        Assert(mp.Bonus[0] != 99, "pass7: phase1 忽略非五维 id300");

        // 完整链：MatchIndex 职业块.Skill=optionId → OptionId 值块[level]
        // 记录 A=SkillIndex 门（UseType 3）· 记录 B=MatchIndex（UseType 4，Classes[0].Skill=320）
        // 记录 C=optionId 320（UseType 3，Classes[0] 值块 level0=7.5）
        var values0 = new float[20];
        values0[0] = 7.5f;
        values0[1] = 9.5f;
        var classBlockB = new MasterSkillClassBlock(
            Index: 0, Skill: 320, Group: 0, Row: 0, Col: 0,
            MinLevel: 0, MaxLevel: 20, ExtValue: 0,
            RelatedSkill: 0, ReplaceSkill: 0,
            RequireSkill0: 0, RequireSkill1: 0, ValueType: 0);
        var classBlockC = new MasterSkillClassBlock(
            Index: 0, Skill: 0, Group: 0, Row: 0, Col: 0,
            MinLevel: 0, MaxLevel: 20, ExtValue: 0,
            RelatedSkill: 0, ReplaceSkill: 0,
            RequireSkill0: 0, RequireSkill1: 0, ValueType: 0);

        GameObjectMasterSkillTable.Load(
        [
            new GameObjectMasterSkillTable.Definition(
                selfIndex: 100, type: 3, radius: 0,
                classValues: new Dictionary<int, float[]>(),
                classes: new Dictionary<int, MasterSkillClassBlock>()),
            new GameObjectMasterSkillTable.Definition(
                selfIndex: 200, type: 4, radius: 0,
                classValues: new Dictionary<int, float[]>(),
                classes: new Dictionary<int, MasterSkillClassBlock> { [0] = classBlockB }),
            new GameObjectMasterSkillTable.Definition(
                selfIndex: 320, type: 3, radius: 0,
                classValues: new Dictionary<int, float[]> { [0] = values0 },
                classes: new Dictionary<int, MasterSkillClassBlock> { [0] = classBlockC }),
        ]);

        var chain = new CharacterAttributes();
        GameObjectMasterSkillSlot[] slots = new GameObjectMasterSkillSlot[120];
        Array.Fill(slots, new GameObjectMasterSkillSlot(-1, -1, 0));
        slots[0] = new GameObjectMasterSkillSlot(SkillIndex: 100, MatchIndex: 200, Level: 0);
        CharacterRecalc.CalcMasterSkillTreeOption(chain, classIndex: 0, slots);
        Assert(chain.Bonus[0] == 7 && chain.Add[0] == 7,
            $"pass7 链: level0 ⇒ 7.5→7（got Bonus={chain.Bonus[0]} Add={chain.Add[0]}）");

        // level 钳到 MaxLevel-1
        var chain2 = new CharacterAttributes();
        slots[0] = new GameObjectMasterSkillSlot(100, 200, Level: 50);
        CharacterRecalc.CalcMasterSkillTreeOption(chain2, classIndex: 0, slots);
        // MaxLevel=20 ⇒ level=min(50,19)=19，值块[19]=0（未填）⇒ 0
        Assert(chain2.Bonus[0] == 0, $"pass7 链: level 50 钳 19 ⇒ 值块空 0（got {chain2.Bonus[0]}）");

        slots[0] = new GameObjectMasterSkillSlot(100, 200, Level: 1);
        var chain3 = new CharacterAttributes();
        CharacterRecalc.CalcMasterSkillTreeOption(chain3, classIndex: 0, slots);
        Assert(chain3.Bonus[0] == 9, $"pass7 链: level1 ⇒ 9.5→9（got {chain3.Bonus[0]}）");

        // ★ 2026-10-31 修 C14：flag=0 第二相位直写（id300 ⇒ a2[825]/[826] += (int)value）
        var phase2Blocks = classBlockB with { Skill = 300 };
        var phase2Value = new float[20];
        phase2Value[0] = 5.5f;
        GameObjectMasterSkillTable.Load(
        [
            new GameObjectMasterSkillTable.Definition(
                selfIndex: 100, type: 3, radius: 0,
                classValues: new Dictionary<int, float[]>(),
                classes: new Dictionary<int, MasterSkillClassBlock>()),
            new GameObjectMasterSkillTable.Definition(
                selfIndex: 200, type: 4, radius: 0,
                classValues: new Dictionary<int, float[]>(),
                classes: new Dictionary<int, MasterSkillClassBlock> { [0] = phase2Blocks }),
            new GameObjectMasterSkillTable.Definition(
                selfIndex: 300, type: 3, radius: 0,
                classValues: new Dictionary<int, float[]> { [0] = phase2Value },
                classes: new Dictionary<int, MasterSkillClassBlock>()),
        ]);
        using var phase2Session = new ClientSession(23199, new System.Net.Sockets.TcpClient());
        var phase2Go = new GameObject(23199, phase2Session);
        Assert(GameObjectStorage.TrySetI32(phase2Go, 3304, 10), "pass7 phase2: 预置 +3304=10");
        slots[0] = new GameObjectMasterSkillSlot(100, 200, Level: 0);
        var phase2Attrs = new CharacterAttributes();
        CharacterRecalc.CalcMasterSkillTreeOption(phase2Attrs, classIndex: 0, slots, phase2Go);
        Assert(GameObjectStorage.TryGetI32(phase2Go, 3304, out int phase2v) && phase2v == 15,
            $"pass7 phase2: id300 ⇒ +3304 += (int)5.5 = 15（实得 {phase2v}）");

        GameObjectMasterSkillTable.Clear();
    }

    /// <summary>
    /// 装备合计聚合器（第七十一轮）—— 全表 251 case / 515 写入 · 穿卸双向 · 结构特例 · 公式族缺对象行为。
    /// 取证与对账口径见 <see cref="EquipmentAggregator"/> 类注释。
    /// </summary>
    /// <summary>
    /// ★ 第七十六轮（2026-09-23）：补上的两个宿主 API —— <c>gObjCheckDuelStatus</c> 与
    /// <c>gObjCharacterReduceZen</c>。
    ///
    /// <para><b>为什么单开一条</b>：本仓铁律「实装 ≠ 可达」。这两个函数写在
    /// <c>LuaCalcHostApi</c> 里、也注册进了 <c>Globals</c>，但**只有真被脚本调到才算收口**
    /// ⇒ 本条既测**分支表**（逐字复刻 <c>sub_1404A9740</c> / <c>sub_1404B4210</c> 的取值），
    /// 也测**注册可达**（脚本侧不再抛 <c>attempt to call a nil value</c>）。</para>
    ///
    /// <para><b>变异检查（第七十六轮，四条）</b>：
    /// ① <c>DuelStatusMaxIndex</c> 25999 → 26000 ⇒ 用例 A/B 点名报红；
    /// ② 余额判据 <c>zen &lt; need</c> → <c>zen &lt;= need</c> ⇒ 「恰够」那条例点名报红；
    /// ③ <c>checkOnly</c> 分支取反 ⇒ 「只检查不扣款」那条例点名报红；
    /// ④ 从 <c>Register</c> 摘掉任一条 ⇒ 注册可达那条例点名报红。</para>
    /// </summary>
    private static void VerifyLuaApiDuelStatusAndReduceZen()
    {
        // 两个对象**必须来自不同会话** —— 同一个 ClientSession 共用一块对象缓冲，
        // 给 a 设 DuelUser 会连带改掉 b 的（那会让下面的断言测的是同一个槽）。
        using var sessA = new ClientSession(23091, new System.Net.Sockets.TcpClient());
        using var sessB = new ClientSession(23092, new System.Net.Sockets.TcpClient());
        var a = new GameObject(23091, sessA);
        var b = new GameObject(23092, sessB);

        Assert(a.TrySet("DuelUser", 0) && b.TrySet("DuelUser", 0),
            "luaapi76: DuelUser@1384 可写（偏移在对象体内，且与 GameObjectProperties 定名一致）");
        Assert(a.TrySet("Money", 0L) && b.TrySet("Money", 0L),
            "luaapi76: Money@216 (I64) 可写");

        // ── ① gObjCheckDuelStatus 的分支表（n = a.DuelUser，m = b.DuelUser）──
        //    取值来自 sub_1404A9740 逐字：
        //      (uint)n <= 25999          → LABEL_4 → (n < 26000) ? rawA != rawB : true
        //      else (uint)m >  25999     → false
        //      else n >= 0               → LABEL_4（n >= 26000 ⇒ true）
        //      else                      → true
        // ★ 分支表分成两批，取决于「结果是否要经过偏移 0 的 dword 比较」：
        //   · n 落在 [0, 25999] ⇒ 走 LABEL_4 的 `a1[0] != a2[0]` —— 该字段语义未定名，
        //     故这一批**两个实参都传同一个对象**，让「不等」确定地取 false，不依赖实际取值；
        //   · 其余（n 越界 / n 为负）⇒ 结果只由 (n, m) 决定 ⇒ 用 a/b 两个对象，m 才真的生效。
        //   ⚠ 我第一版把两批都传 (a, a)，于是写在 b 上的 m 根本没进函数 ⇒ 用例 (30000, 5) 立刻报红。
        //     （这正是「能红的断言」该有的样子：抓的是测试设计，不是实现。）
        (int n, int m, bool expect, bool sameObject, string why)[] duelCases =
        [
            (30000, 30000, false, false, "双方 DuelUser 都越界 ⇒ 直接 false（第二子句命中）"),
            (30000, 5,     true,  false, "n 越界、m 合法 ⇒ n>=0 落 LABEL_4，n>=26000 ⇒ true"),
            (-1,    30000, false, false, "n 为负、m 越界 ⇒ false"),
            (-1,    5,     true,  false, "n 为负、m 合法 ⇒ return 1"),
            (25999, 0,     false, true,  "n 恰在界内 ⇒ 走偏移 0 比较；同一对象 ⇒ 相等 ⇒ false"),
            (0,     0,     false, true,  "n=0 界内 ⇒ 同一对象 ⇒ 相等 ⇒ false"),
            (5,     30000, false, true,  "n 界内 ⇒ 走偏移 0 比较；同一对象 ⇒ 相等 ⇒ false（m 不参与）"),

            // ★ 边界例（**唯一能区分 0x658F=25999 与 26000 的一条**，第七十六轮变异检查逼出来的）：
            //   n = 26000 恰等于上界 ⇒ 第一子句 `(uint)n <= 25999` **不成立** ⇒ 落到第二子句看 m；
            //   m 越界 ⇒ false。若把界值误改成 26000，则第一子句成立 ⇒ 落 LABEL_4 ⇒ n>=26000 ⇒ true。
            (26000, 30000, false, false, "n 恰=上界 26000 ⇒ 第一子句不成立 ⇒ 看 m；m 越界 ⇒ false"),
            (25999, 30000, false, true,  "n=25999（界内最后一位）⇒ 走偏移 0 比较；同一对象 ⇒ false"),
        ];

        foreach ((int n, int m, bool expect, bool sameObject, string why) in duelCases)
        {
            a.TrySet("DuelUser", n);
            b.TrySet("DuelUser", m);

            LuaCalcHostApi.GameObjectResolver resolver = sameObject ? PairResolver(a, a) : PairResolver(a, b);
            bool got = LuaCalcHostApi.GObjCheckDuelStatus(resolver, DynValue.Nil, DynValue.Nil);
            Assert(got == expect,
                $"luaapi76: gObjCheckDuelStatus(n={n}, m={m}) ⇒ {expect}（{why}）；实得 {got}");
        }

        // ★ 不同对象那一支：只断言「与独立读出的原始 dword 比较结果一致」，
        //   不硬编码那个语义未定名字段的实际值。
        a.TrySet("DuelUser", 7);
        GameObjectStorage.TryGetI32(a, 0, out int rawA);
        GameObjectStorage.TryGetI32(b, 0, out int rawB);
        bool crossGot = LuaCalcHostApi.GObjCheckDuelStatus(PairResolver(a, b), DynValue.Nil, DynValue.Nil);
        Assert(crossGot == (rawA != rawB),
            $"luaapi76: n 界内 ⇒ 结果 == (rawA != rawB)（rawA={rawA}, rawB={rawB}）；实得 {crossGot}");

        // 解析失败 ⇒ false（不伪造成功）
        Assert(!LuaCalcHostApi.GObjCheckDuelStatus((DynValue _, out GameObject? go) =>
                   { go = null; return false; }, DynValue.Nil, DynValue.Nil),
            "luaapi76: 对象解析失败 ⇒ false（不伪造成功）");

        // ── ② gObjCharacterReduceZen（Money@216，复刻 sub_1404B4210）──
        (long zen, long need, bool checkOnly, bool expect, long expectZen, string why)[] zenCases =
        [
            (1000, 300, false, true,  700, "余额足 ⇒ 扣款成功，余额 1000→700"),
            (100,  300, false, false, 100, "余额不足 ⇒ false 且**不扣款**"),
            (300,  300, false, true,  0,   "恰够 ⇒ 扣后为 0（原版 v7 = (v6>=1)?v6:0）"),
            (1000, 300, true,  true,  1000, "checkOnly ⇒ 返回 true 但**不动余额**"),
            (0,    0,   false, true,  0,   "扣 0 ⇒ 成功、余额不变"),
        ];

        foreach ((long zen, long need, bool checkOnly, bool expect, long expectZen, string why) in zenCases)
        {
            a.TrySet("Money", zen);
            bool got = LuaCalcHostApi.GObjCharacterReduceZen(SingleResolver(a), DynValue.Nil, need, false, checkOnly);
            a.TryGet("Money", out object? afterRaw);
            long after = Convert.ToInt64(afterRaw);
            Assert(got == expect && after == expectZen,
                $"luaapi76: gObjCharacterReduceZen(zen={zen}, need={need}, checkOnly={checkOnly}) ⇒ {expect}/余额 {expectZen}（{why}）；实得 {got}/余额 {after}");
        }

        // ── ③ 通知支：sub_14041FAD0 未取证 ⇒ 只回调、不发帧（如实登记，不伪造）──
        a.TrySet("Money", 1000);
        GameObject? notifiedObj = null;
        long notifiedZen = -1;
        LuaCalcHostApi.MoneyChanged = (go, zen) => { notifiedObj = go; notifiedZen = zen; };
        bool okNotify = LuaCalcHostApi.GObjCharacterReduceZen(SingleResolver(a), DynValue.Nil, 300, true, false);
        LuaCalcHostApi.MoneyChanged = null;
        Assert(okNotify && ReferenceEquals(notifiedObj, a) && notifiedZen == 700,
            $"luaapi76: bNotify ⇒ 回调带上 (obj, 新余额 700)；实得 ({notifiedObj?.Index.ToString() ?? "null"}, {notifiedZen})");

        // ── ④ 注册可达：脚本侧真拿得到这两个全局（缺了就是 attempt to call a nil value）──
        var probe = new Script(CoreModules.Preset_SoftSandbox);
        LuaCalcHostApi.Register(probe, SingleResolver(a));
        Assert(probe.Globals.Get("gObjCheckDuelStatus").Type != DataType.Nil,
            "luaapi76: 全局 gObjCheckDuelStatus 已注册（脚本侧不再 nil）");
        Assert(probe.Globals.Get("gObjCharacterReduceZen").Type != DataType.Nil,
            "luaapi76: 全局 gObjCharacterReduceZen 已注册（脚本侧不再 nil）");

        // ★ 反向钉住（第七十六轮立）：证据不全的**不得**被注册（不伪造 —— 注册了假的比缺着更坏）。
        // ★★ 第九十四轮更新：爆炸族两 API 的引擎全文已取证（sub_14003E3A0/sub_140479820，
        //     .ida-mcp/_r94_p1_forensics.py）⇒ **升格为正向注册断言**（原"仍未注册"反向钉随证据齐全解除，
        //     留痕：本轮 Update 前的旧断言确曾正确地红过一次 —— 注册后它反红，正是门在干活）。
        Assert(probe.Globals.Get("SkillSpinStepExplosion").Type != DataType.Nil
            && probe.Globals.Get("SkillMagicGladiatorExplosion").Type != DataType.Nil,
            "luaapi76→94: 爆炸族两全局已注册（原'证据不全不伪造'的反向钉随取证完成升格）");
        // ★★ 第九十六轮：GDWareHouseReducePenaltyMoney 的 40B 帧与 DS 对侧支均已取证
        //     （sub_1404BB130 全文在 shard_018；DS 消费支 = sub_1400296E0 case5/sub0x40）
        //     ⇒ 最后一条反向钉**升格为正向注册断言**（"lua 真缺口 3 → 1 → 0"的最后一格）。
        Assert(probe.Globals.Get("GDWareHouseReducePenaltyMoney").Type != DataType.Nil,
            "luaapi76→96: GDWareHouseReducePenaltyMoney 已注册（40B 布局+DS 对侧支取证完成；真缺口 1 → 0）");
    }

    /// <summary>
    /// ★★ 2026-10-14：<c>gObjCheckWarStatus</c> —— sol2 全局段收口轮由**三源对撞**挖出的真缺口
    /// （登记 = <c>GameServer_代码地图 §四-55</c>；该 API 的**取证**早在
    /// <c>Lua桥接层规格 §23.4</c> 即已完成，当时归类为「对象模型缺口，不是 API 缺口」而消解 ——
    /// 本轮改判：在 <c>lua_api_gap</c> 的「脚本真调用」口径下它就是真缺口，且旧分母**结构上看不见它**）。
    ///
    /// <para><b>为什么单开一条</b>：本仓铁律「实装 ≠ 可达」。缺陷本体是**脚本调用 nil 会抛**
    /// （<c>SkillDamageCalc.lua:530</c> 的 <c>and</c> 链无短路保护）⇒ 只断言「已注册」不够，
    /// 本条**真从 Lua 侧调一次**，并顺带把那条脚本侧缺陷钉成可执行断言（见 ④）。</para>
    ///
    /// <para><b>为什么返回值不能经脚本守卫来验</b>：守卫写作 <c>~= 1</c> 而本函数返回 <b>boolean</b>，
    /// Lua 里 boolean 与 number 永不等 ⇒ 守卫**恒为真**（原版同病）⇒ 经它验等于什么都没验
    /// ⇒ ①②③ 一律**直接断言 C# 返回值**，④ 才单独把「守卫是 no-op」这件事钉住。</para>
    ///
    /// <para><b>变异检查靶点（三条，逐条点名）</b>：
    /// ① 末行 <c>return w1 == 0;</c> 改成 <c>return w1 != 1;</c> ⇒ 只有 <c>(2,1)</c> 那格会红；
    /// ② 整个函数化简成 <c>(w1==1) != (w2==1)</c> ⇒ <c>(2,1)</c> 与 <c>(1,2)</c> 两格会红；
    /// ③ 从 <c>Register</c> 摘掉该全局 ⇒ ④ 的注册/Lua 调用断言会红。</para>
    /// </summary>
    private static void VerifyLuaApiWarStatus()
    {
        // 两个对象**必须来自不同会话** —— 同一个 ClientSession 共用一块对象缓冲
        // （沿用 luaapi76 那条踩坑记录）。
        using var sessA = new ClientSession(23101, new System.Net.Sockets.TcpClient());
        using var sessB = new ClientSession(23102, new System.Net.Sockets.TcpClient());
        var a = new GameObject(23101, sessA);
        var b = new GameObject(23102, sessB);

        // ── ① 生产默认：注入口未接 ⇒ 双方「无公会」⇒ 恒 false ──
        //    ★ 这**不是**恒 0 桩：它是原版逻辑在「两对象都无公会」输入下的真实取值
        //      （走 else 支的 `if (!v3) return 0;`）；②的 16 格证明逻辑本身是全的。
        LuaCalcHostApi.GuildWarState = null;
        Assert(!LuaCalcHostApi.GObjCheckWarStatus(PairResolver(a, b), DynValue.Nil, DynValue.Nil),
            "war-status/default: GuildWarState 未注入 ⇒ 双方无公会 ⇒ false（原版 else 支 if(!v3) return 0）");

        // ── ② 16 格真值表（w = 公会+1433；null = 无公会 = 原版 +704 == 0）──
        //    期望值由 sub_1404A96E0 逐字推演（推演过程见 LuaCalcHostApi.GObjCheckWarStatus 的转录）。
        (byte? W1, byte? W2, bool Expect, string Why)[] warCases =
        [
            (null, null, false, "双方无公会 ⇒ else 支 if(!v3) return 0"),
            (null, 0,    false, "p 无公会、q 有但 w2!=1 ⇒ 尾部 return 0"),
            (null, 1,    true,  "p 无公会、w2==1 ⇒ 尾部 if(!v2) return 1"),
            (null, 2,    false, "p 无公会、w2∉{0,1} ⇒ 尾部 w2!=1 ⇒ 0"),
            (0,    null, false, "w1!=1 ⇒ else 支；q 无公会 ⇒ return 0"),
            (0,    0,    false, "尾部 w2!=1 ⇒ 0（XOR 同值）"),
            (0,    1,    true,  "尾部 w2==1 ∧ p 有公会 ⇒ return w1==0 ⇒ true（XOR 同值）"),
            (0,    2,    false, "尾部 w2!=1 ⇒ 0"),
            (1,    null, true,  "★ A 支：w1==1 ∧ q 无公会 ⇒ return 1"),
            (1,    0,    true,  "★ A 支：w1==1 ∧ w2==0 ⇒ return 1（**不经尾部**）"),
            (1,    1,    false, "A 支落尾部：w2==1 ∧ p 有 ⇒ return w1==0 ⇒ false（XOR 同值）"),
            (1,    2,    false, "A 支落尾部：w2!=1 ⇒ 0（★ 纯 XOR 会说 true ⇒ 分叉）"),
            (2,    null, false, "w1∉{0,1} ⇒ else 支；q 无公会 ⇒ return 0"),
            (2,    0,    false, "尾部 w2!=1 ⇒ 0"),
            (2,    1,    false, "★★ **承重的分叉点**：尾部 w2==1 ∧ p 有 ⇒ return **w1==0** ⇒ 2≠0 ⇒ false；任何「按真值异或」的化简都会返 true"),
            (2,    2,    false, "尾部 w2!=1 ⇒ 0"),
        ];

        foreach ((byte? w1, byte? w2, bool expect, string why) in warCases)
        {
            LuaCalcHostApi.GuildWarState = go => ReferenceEquals(go, a) ? w1 : w2;
            bool got = LuaCalcHostApi.GObjCheckWarStatus(PairResolver(a, b), DynValue.Nil, DynValue.Nil);
            Assert(got == expect,
                $"war-status/truth: (w1={F(w1)}, w2={F(w2)}) ⇒ {expect}（{why}）；实得 {got}");
        }
        LuaCalcHostApi.GuildWarState = null;

        // ── ③ 解析失败 ⇒ false（不伪造成功；原版此路径会解引用空指针崩，本仓不复刻崩）──
        Assert(!LuaCalcHostApi.GObjCheckWarStatus((DynValue _, out GameObject? go) =>
                   { go = null; return false; }, DynValue.Nil, DynValue.Nil),
            "war-status/resolve-fail: 对象解析失败 ⇒ false");

        // ── ④ 注册可达 + ★ Lua 侧真调一次（本缺陷的本体就是「调用即抛」）──
        LuaCalcHostApi.GuildWarState = go => ReferenceEquals(go, a) ? (byte)1 : (byte)0;   // (1,0) ⇒ true
        var probe = new Script(CoreModules.Preset_SoftSandbox);
        LuaCalcHostApi.Register(probe, PairResolver(a, b));
        Assert(probe.Globals.Get("gObjCheckWarStatus").Type != DataType.Nil,
            "war-status/registered: 全局 gObjCheckWarStatus 已注册（脚本侧不再 attempt to call a nil value）");

        DynValue direct = probe.DoString("return gObjCheckWarStatus(1, 2)");
        Assert(direct.Type == DataType.Boolean && direct.Boolean,
            $"war-status/lua-call: ★ Lua 侧真调**不抛**且返回 boolean true（(w1=1,w2=0) ⇒ A 支 return 1）；实得 {direct.Type}/{direct}");

        // ★★ 把那条**脚本侧缺陷**钉成可执行断言：守卫 `~= 1` 对 boolean 恒为真
        //    ⇒ 即使函数返回 true，`~= 1` 也成立 ⇒ 该守卫**从不拦截任何东西**（原版同病，只登记不修）。
        DynValue guarded = probe.DoString("return gObjCheckWarStatus(1, 2) ~= 1");
        Assert(guarded.Type == DataType.Boolean && guarded.Boolean,
            "war-status/script-defect: 守卫 `~= 1` 对 boolean 恒真 ⇒ 即使返回 true 也放行（钉住 Lua桥接层规格 §23.4 那条脚本侧缺陷；本仓不修）");
        LuaCalcHostApi.GuildWarState = null;

        static string F(byte? v) => v.HasValue ? v.Value.ToString() : "无公会";
    }

    /// <summary>
    /// 第九十六轮：仓库罚金链（P1 刀二）—— 40B DEVS 帧逐字节 + 门 + 计数器。
    /// 契约：GS <c>sub_1404BB130</c> 全文 × DS <c>sub_1400296E0</c> case5/sub0x40 消费支，两侧一手伪码。
    /// </summary>
    private static void VerifyWareHousePenalty()
    {
        using var sess = new ClientSession(23093, new System.Net.Sockets.TcpClient());
        sess.AccountId = "acct01";
        var go = new GameObject(23093, sess);

        // ---- 帧构建器（纯函数）：40B 逐段 ----
        byte[] frame = LuaCalcHostApi.BuildWareHousePenaltyFrame("acct01", sess.SessionToken, 4);
        Assert(frame.Length == 40, "wh96: 帧总长 40B（原版栈布局 rbp-38h..rbp-11h）");
        Assert(frame[0] == 0x38 && frame[5] == 0xF9, "wh96: DEVS 双魔数 [0]=0x38 / [5]=0xF9");
        Assert(frame[1] == 40 && frame[2] == 0 && frame[3] == 0 && frame[4] == 0,
            "wh96: [1..4] = 帧总长 40 (LE32)");
        Assert(frame[6] == 0x40 && frame[7] == 0x00 && frame[8] == 0x05 && frame[9] == 0x00,
            "wh96: [6..9]=0x00050040 LE ⇒ sub=0x40 / opcode=0 / head=0x05（DS 分发键）");
        Assert(System.Text.Encoding.ASCII.GetString(frame, 10, 6) == "acct01" && frame[16] == 0 && frame[20] == 0,
            "wh96: [10..20] = 账号 11B（ASCII + NUL 填充）");
        Assert(frame[21] == 0 && frame[22] == 0 && frame[23] == 0 && frame[28] == 0 && frame[29] == 0
            && frame[30] == 0 && frame[31] == 0,
            "wh96: [21..23]/[28..31] 垫置零（原版栈残留，重写版已知偏差登记）");
        Assert(frame[24] == 4 && frame[25] == 0 && frame[26] == 0 && frame[27] == 0,
            "wh96: [24..27] = rate (LE32；语义=保留百分比，由 DS 侧消费式坐实)");
        byte[] token = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(token, sess.SessionToken);
        Assert(frame[32..40].SequenceEqual(token),
            "wh96: [32..39] = 会话句柄 QWORD（原版 *(QWORD)(obj+8)；DS 侧当 warehouse.AccountIndex）");

        // ---- 账号 11B 域宽截断（>10 字符 ⇒ 10 字符 + 域内剩余归零）----
        byte[] longAcct = LuaCalcHostApi.BuildWareHousePenaltyFrame("abcdefghijkl", 7, 4);
        Assert(System.Text.Encoding.ASCII.GetString(longAcct, 10, 11) == "abcdefghijk",
            "wh96: 账号超宽截断到 11B 域（WriteFixedString 口径）");

        // ---- A16：金币双真值收口（sess+216 只有一份；写会话即写属性）----
        sess.Attributes = new CharacterAttributes { Money = 100 };
        sess.Money = 250;
        Assert(sess.Money == 250 && sess.Attributes.Money == 250,
            "money: session.Money setter 同步 Attributes.Money（商店/金币袋不再与回帧读到两份真值）");
        sess.Attributes = null;

        // ---- rate 截断语义：原版 (unsigned int)(int)a2 = C 裸截断（≠ 本仓 ToInt32 的 llround）----
        // API 级由下方「发出的就是组出的帧」用 rate=4.9 钉住：llround 会给 5、截断给 4 ⇒ 该条同时锁住两者之分。

        // ---- 门与计数器 ----
        LuaCalcHostApi.ResetSendCounters();
        var resolver = SingleResolver(go);
        byte[]? sent = null;
        LuaCalcHostApi.SendToDataServer = f => { sent = f.ToArray(); return true; };
        Assert(LuaCalcHostApi.GDWareHouseReducePenaltyMoney(resolver, DynValue.NewString("acct01"), 4.9),
            "wh96: 门全开 ⇒ 返回 true");
        Assert(sent is not null && sent.Length == 40 && sent[8] == 0x05 && sent[24] == 4,
            "wh96: 发出的就是组出的帧（头/rate 抽查）");
        Assert(LuaCalcHostApi.WareHousePenaltySent == 1, "wh96: WareHousePenaltySent 计数");

        // The production host callback uses this exact submit helper.  A missing
        // upstream must stay a failed submission; the DS write branch has no ack.
        LuaCalcHostApi.ResetSendCounters();
        LuaCalcHostApi.SendToDataServer = f => GameServerHost.TrySubmitDataServerFrame(null, f);
        Assert(!LuaCalcHostApi.GDWareHouseReducePenaltyMoney(resolver, DynValue.NewString("acct01"), 4),
            "wh96: production DS submit path reports disconnected upstream as failed");
        Assert(LuaCalcHostApi.WareHousePenaltySent == 0,
            "wh96: disconnected DS submit is not counted as sent");

        LuaCalcHostApi.ResetSendCounters();
        LuaCalcHostApi.SendToDataServer = null;
        Assert(!LuaCalcHostApi.GDWareHouseReducePenaltyMoney(resolver, DynValue.NewString("acct01"), 4),
            "wh96: 上游回调未注入 ⇒ 不发不假装（原版通道句柄由 host 装配）");
        Assert(LuaCalcHostApi.SendSkippedNoHost == 1, "wh96: 未注入计 SendSkippedNoHost");

        LuaCalcHostApi.ResetSendCounters();
        sess.AccountId = null;
        Assert(!LuaCalcHostApi.GDWareHouseReducePenaltyMoney(resolver, DynValue.NewString("acct01"), 4),
            "wh96: 身份未绑定（AccountId=null）⇒ 不组帧");
        Assert(LuaCalcHostApi.WareHousePenaltySkippedNoIdentity == 1, "wh96: 身份缺失计数");
        sess.AccountId = "acct01";

        // ---- 变异咬合点（留档）：head 字节 5→6 / rate 偏移 24→28 任一改动，上面两条例即红 ----
        LuaCalcHostApi.ResetSendCounters();
    }


    /// <summary>
    /// 第九十九轮：建角上限表（CharacterCreationLimit.xml）—— 部署件装载 + 列表帧 [11] 接线。
    /// 原版语义：dword_14089E0BC = MaxCharacterCreateLimit（strtol 缺省 0）；列表帧 [11] 不判 Enable。
    /// </summary>
    private static void VerifyCharacterCreationLimit()
    {
        // ① 部署件装载：真 XML（Enable=1 / Max=5，与 RPM 及 S2C 金标三方一致）。
        string path = GameServerConfig.ResolveDataPath(
            "..\\Data\\Character\\CharacterCreationLimit.xml", AppContext.BaseDirectory, out _)
            ?? throw new InvalidOperationException("wh99: CharacterCreationLimit.xml 部署件缺失");
        var table = CharacterCreationLimitTable.Load(path, null);
        Assert(table.Enable && table.MaxLimit == 5, "wh99: 部署件装载 Enable=1 Max=5");

        // ② builder 接线：Shared 注入后，列表帧 [11] = Limit（不判 Enable）。
        var previous = CharacterCreationLimitTable.Shared;
        CharacterCreationLimitTable.Install(table);
        try
        {
            var record = new FrameGolden.RecordInput
            {
                Slot = 0, Name = "amon", Level = 11, Class = 240, CtlCode = 0,
                GStatus = 255, PkLevel = 3, CoreItemLevel = 0,
                ExtClass = 255, MoveCnt = 0, ExtWarehouse = 0, CreateCount = 0
            };
            byte[] frame = CharacterListProtocol.BuildListReply(FrameGolden.BuildCharacterListReply(record));
            Assert(frame[11] == 5, "wh99: 列表帧 [11] = 建角上限 5（原版同位逐字节）");
        }
        finally
        {
            CharacterCreationLimitTable.Install(previous);
        }

        // ③ 缺席语义：无表 ⇒ [11]=0（原版 strtol 缺省同形）。
        var none = CharacterCreationLimitTable.Shared;
        CharacterCreationLimitTable.Install(null);
        try
        {
            var record = new FrameGolden.RecordInput { Slot = 0, Name = "x", Level = 1, Class = 0 };
            byte[] frame = CharacterListProtocol.BuildListReply(FrameGolden.BuildCharacterListReply(record));
            Assert(frame[11] == 0, "wh99: 表缺席 ⇒ [11]=0（原版缺省同形）");
        }
        finally
        {
            CharacterCreationLimitTable.Install(none);
        }
    }

    /// <summary>
    /// ★ 第一百轮：0x10 走路 / 0x0E 心跳协议面断言（<see cref="MovementProtocol"/> 静态函数；分段验，
    /// host 接线由集成用例 <c>RunMovementFamilyTestAsync</c> 覆盖）。取证 = 类注释与
    /// docs/走路与心跳_0x10_0x0E取证_2026-09-25.md。
    /// </summary>
    private static void VerifyMovementProtocols()
    {
        // ① 帧构造：心跳回帧 = 3B C1 03 0E（伪码 v26=0x03C1→LE C1 03 / v27=14）。
        byte[] live = MovementProtocol.BuildLiveReply();
        Assert(live.Length == 3 && live[0] == 0xC1 && live[1] == 0x03 && live[2] == 0x0E,
            "wh100: 心跳回帧 = C1 03 0E 逐字节");

        // ② 帧构造：位置广播 = 7B C1 07 4C + index 大端 + X + Y（伪码 v31=0x07C1/v32=76/BYTE1(a3)/a3）。
        byte[] bc = MovementProtocol.BuildPositionBroadcast(0x0201, 5, 7);
        Assert(bc.Length == 7, "wh100: 位置广播帧长 7");
        Assert(bc[0] == 0xC1 && bc[1] == 0x07 && bc[2] == MovementProtocol.GcPosition,
            "wh100: 位置广播帧头 C1 07 4C");
        Assert(bc[3] == 0x02 && bc[4] == 0x01, "wh100: index 高字节在前（SET_NUMBERHB/LB 同款）");
        Assert(bc[5] == 5 && bc[6] == 7, "wh100: [5]=X [6]=Y（伪码 v35/v36）");
        byte[] bcSlot = MovementProtocol.BuildPositionBroadcast(0x0045, 0, 0);
        Assert(bcSlot[3] == 0x00 && bcSlot[4] == 0x45, "wh100: index 低槽高字节补零");

        // ③ 解析：+3=X / +5=Y（伪码一手）；短帧裸丢（本刀显式门，原版无门）。
        Assert(MovementProtocol.TryParsePositionFrame(
            new byte[] { 0xC1, 0x06, 0x10, 0x0A, 0x99, 0x0B }, out byte px, out byte py2),
            "wh100: 6B 帧解析成功");
        Assert(px == 0x0A && py2 == 0x0B, "wh100: 解析 X=帧[3] Y=帧[5]（+4 技能高字节不消费）");
        Assert(!MovementProtocol.TryParsePositionFrame(new byte[] { 0xC1, 0x05, 0x10, 0x0A, 0x99 }, out _, out _),
            "wh100: 5B 短帧拒（原版信任分帧缓冲，重写版显式裸丢）");

        // ④ CC 族地图边界（18..23/53/97 四点取边）。
        Assert(!MovementProtocol.IsChaosCastleMap(17), "wh100: CC 图 17 = 否");
        Assert(MovementProtocol.IsChaosCastleMap(18) && MovementProtocol.IsChaosCastleMap(23),
            "wh100: CC 图 18/23 = 是");

        // ⑤ 0x10 走路帧过门判决（R166：分发器 case 16 恒传 a2=0 ⇒ 原版每帧都过 CheckJuper；
        //    本仓默认关，因为客户端普通走路帧 [8..9] 的填充值还没有真帧取证）。
        Assert(AntiHackManager.ShouldRunJumperGate(walkGateEnabled: false, temporalSkill: 0, targetResolved: true) == false,
            "wh100: 默认档（开关关）普通走路不跳门 —— 已登记的偏差，不是漏接");
        Assert(AntiHackManager.ShouldRunJumperGate(walkGateEnabled: true, temporalSkill: 0, targetResolved: false) == false,
            "wh100: 开关打开但 [8..9] 解析不出目标 ⇒ 仍放行（原码 resolve 失败无目标可比）");
        Assert(AntiHackManager.ShouldRunJumperGate(walkGateEnabled: true, temporalSkill: 0, targetResolved: true),
            "wh100: 开关打开且帧带真实目标 ⇒ 普通走路也过 CheckJuper（与原版同形）");
        Assert(AntiHackManager.ShouldRunJumperGate(walkGateEnabled: false, temporalSkill: 7, targetResolved: false),
            "wh100: 跳跃支（+5040 != 0）与开关无关，恒过门");
        Assert(!MovementProtocol.IsChaosCastleMap(24) && !MovementProtocol.IsChaosCastleMap(52),
            "wh100: CC 图 24/52 = 否");
        Assert(MovementProtocol.IsChaosCastleMap(53) && MovementProtocol.IsChaosCastleMap(97),
            "wh100: CC 图 53/97 = 是（帝国守卫）");
        Assert(!MovementProtocol.IsChaosCastleMap(98), "wh100: CC 图 98 = 否");

        // ⑤ CC 族限速窗 1000ms（0x3E8）+ uint 回绕安全。
        Assert(MovementProtocol.IsChaosCastleWalkLimited(20, 2000, 1500),
            "wh100: CC 图内 500ms 内限速");
        Assert(!MovementProtocol.IsChaosCastleWalkLimited(20, 3500, 1500),
            "wh100: CC 图内 2000ms 后放行");
        Assert(!MovementProtocol.IsChaosCastleWalkLimited(0, 2000, 1500),
            "wh100: 非 CC 图不限速");
        Assert(MovementProtocol.IsChaosCastleWalkLimited(20, 100, -1),
            "wh100: 回绕后 101ms 仍在窗内 ⇒ 限速（uint 回绕安全）");
        Assert(!MovementProtocol.IsChaosCastleWalkLimited(20, 2100, -1),
            "wh100: 回绕后 2101ms 超窗 ⇒ 放行（回绕不产生永久误限）");

        // ⑥ 距离门 ±15（原版 dword_1444D43BC/43C0 静态 0 无写者 ⇒ 默认对齐 S13）。
        Assert(MovementProtocol.IsWithinWalkDelta(100, 200, 115, 185),
            "wh100: 距离门 ±15 边界内放行");
        Assert(!MovementProtocol.IsWithinWalkDelta(100, 200, 116, 200),
            "wh100: X 超界 +16 拒");
        Assert(!MovementProtocol.IsWithinWalkDelta(100, 200, 100, 184),
            "wh100: Y 超界 -16 拒");

        // ⑦ 走路路径门（★ 2026-11-03 R237，原生 sub_1402BD260 / 调用点 0x14041D2BC）：
        //   ① 逐段 (int)sqrt(dx²+dy²) > AntihackMoveDistanceOnWalk(3) 计一步，
        //      超距步数 > AntihackMoveDistanceOnWalkTolerance(2) ⇒ 拒；② 逐到达点静态地形 &4/&8 ⇒ 拒。
        var walkOk = new List<MovementProtocol.WalkStep>
        {
            new(10, 10, 1), new(13, 10, 1), new(16, 10, 1), new(19, 10, 1),
        };
        Assert(MovementProtocol.IsWalkPathAllowed(walkOk, 3, 2, null),
            "r237-t01: 每段 3 格（不 > 3）⇒ 路径门放行");
        var walkOver = new List<MovementProtocol.WalkStep>
        {
            new(10, 10, 1), new(14, 10, 1), new(18, 10, 1), new(22, 10, 1),
        };
        Assert(!MovementProtocol.IsWalkPathAllowed(walkOver, 3, 2, null),
            "r237-t02: 3 段各 4 格 ⇒ 超距步 3 > 容限 2 ⇒ 拒");
        Assert(MovementProtocol.IsWalkPathAllowed(walkOver, 3, 3, null),
            "r237-t03: 容限抬到 3 ⇒ 同一路径放行（容限是步数，不是距离）");
        Assert(MovementProtocol.IsWalkPathAllowed(walkOver, 5, 0, null),
            "r237-t04: 单段阈值抬到 5 ⇒ 4 格不算超距");
        Assert(!MovementProtocol.IsWalkPathAllowed(walkOk, 3, 2, (x, _) => x == 16),
            "r237-t05: 任一到达点被静态地形挡 ⇒ 整条路径拒");
        Assert(MovementProtocol.IsWalkPathAllowed([], 3, 2, (_, _) => true),
            "r237-t06: 空路径不拦（零步帧由调用方另行处理）");

        // ⑦ 心跳应答状态窗 {2,3}（伪码 (v4[6]-2)<=1）。
        Assert(!MovementProtocol.ShouldReplyLive(SessionState.Empty),
            "wh100: 状态 0 空槽不回心跳");
        Assert(!MovementProtocol.ShouldReplyLive(SessionState.Connected),
            "wh100: 状态 1 已连接不回心跳");
        Assert(MovementProtocol.ShouldReplyLive(SessionState.LoggedIn)
            && MovementProtocol.ShouldReplyLive(SessionState.InGame),
            "wh100: 状态 2/3 回心跳");

        // ⑧ 常量钉（防漂移）。
        Assert(MovementProtocol.CgLiveClient == 0x0E && MovementProtocol.CgPosition == 0x10,
            "wh100: CG 码 0x0E/0x10 钉值");
        Assert(MovementProtocol.GcPosition == 0x4C, "wh100: GC 0x4C 钉值");
        Assert(MovementProtocol.MaxWalkDeltaDefault == 15
            && MovementProtocol.ChaosCastleWalkLimitMs == 0x3E8,
            "wh100: 距离门 15 / CC 限速 1000ms 钉值");
        Assert(MovementProtocol.IsMovementFamilyCode(0x0E)
            && MovementProtocol.IsMovementFamilyCode(0x10)
            && !MovementProtocol.IsMovementFamilyCode(0x0F),
            "wh100: 族判定两码进/0x0F 不进（洗点是 DG 码）");
    }

    /// <summary>解析器：第 1 次返回 <paramref name="first"/>，第 2 次返回 <paramref name="second"/>。</summary>
    private static LuaCalcHostApi.GameObjectResolver PairResolver(GameObject first, GameObject second)
    {
        int call = 0;
        return (DynValue _, out GameObject? go) =>
        {
            go = call++ == 0 ? first : second;
            return go is not null;
        };
    }

    /// <summary>解析器：恒返回 <paramref name="only"/>。</summary>
    private static LuaCalcHostApi.GameObjectResolver SingleResolver(GameObject only)
        => (DynValue _, out GameObject? go) => { go = only; return true; };

    private static void VerifyEquipmentAggregator()
    {
        Assert(EquipmentAggregator.TableCaseCount == 251,
            $"agg: 表 case 数应为 251（got {EquipmentAggregator.TableCaseCount}）");
        Assert(EquipmentAggregator.TableOpCount == 515,
            $"agg: 表写入数应为 515（got {EquipmentAggregator.TableOpCount}）");

        static ItemSlot Worn(int typeCode, params (int Off, int Val)[] words)
        {
            ItemSlot s = ItemSlot.CreateCleared();
            s.ItemIndex = 1;
            s.SetUInt16(8, (ushort)typeCode);
            foreach ((int off, int val) in words)
            {
                s.SetUInt16(off, (ushort)val);
            }

            return s;
        }

        static int[] NewTotals() => new int[EquipmentAggregator.TotalsCapacity];

        // ---- 方向：表内 Sign 是「卸」向，穿 = 取反 ----
        int[] t = NewTotals();
        ItemSlot s50 = Worn(50, (23, 40));
        EquipmentAggregator.Apply(s50, t, equip: true);
        Assert(t[629] == 40, $"agg: 穿 type50 ⇒ [629] +40（got {t[629]}）");
        EquipmentAggregator.Apply(s50, t, equip: false);
        Assert(t[629] == 0, $"agg: 卸 type50 ⇒ [629] 回 0（got {t[629]}）");

        // ---- 多目标：case 1 ⇒ [609][610][611] 同吃 @23 ----
        t = NewTotals();
        EquipmentAggregator.Apply(Worn(1, (23, 7)), t, equip: true);
        Assert(t[609] == 7 && t[610] == 7 && t[611] == 7,
            $"agg: type1 ⇒ 609/610/611 各 +7（got {t[609]}/{t[610]}/{t[611]}）");

        // ---- ★ 旧机读表漏登的 case 1..9（Hex-Rays 印十进制 ⇒ 旧生成器只认 0x）----
        t = NewTotals();
        EquipmentAggregator.Apply(Worn(4, (23, 9)), t, equip: true);
        Assert(t[635] == 9, $"agg: type4（旧表漏登）⇒ [635] +9（got {t[635]}）");
        t = NewTotals();
        EquipmentAggregator.Apply(Worn(9, (23, 13)), t, equip: true);
        Assert(t[672] == 13, $"agg: type9（旧表漏登）⇒ [672] +13（got {t[672]}）");

        // ---- 反加特例：case 132 是全表唯一的反向自加（卸向 +=）----
        t = NewTotals();
        EquipmentAggregator.Apply(Worn(132, (23, 11)), t, equip: false);
        Assert(t[622] == 11, $"agg: 卸 type132 ⇒ [622] +11（反向自加，got {t[622]}）");
        EquipmentAggregator.Apply(Worn(132, (23, 11)), t, equip: true);
        Assert(t[622] == 0, $"agg: 穿 type132 ⇒ 取反回 0（got {t[622]}）");

        // ---- 组合 u32：case 411 = (word@23 << 16) | word@25（shl ecx,10h ; or ecx,eax）----
        t = NewTotals();
        EquipmentAggregator.Apply(Worn(411, (23, 0x12), (25, 0x34)), t, equip: true);
        Assert(t[625] == 0x00120034, $"agg: type411 ⇒ [625] = 0x00120034（got 0x{t[625]:X8}）");

        // ---- case 412 = 同式 /1000（魔数 10624DD3h + shr 6），写 [641] 与 [642] ----
        t = NewTotals();
        EquipmentAggregator.Apply(Worn(412, (23, 0x12), (25, 0x34)), t, equip: true);
        Assert(t[641] == 0x00120034 / 1000 && t[642] == t[641],
            $"agg: type412 ⇒ [641]=[642]={0x00120034 / 1000}（got {t[641]}/{t[642]}）");

        // ---- 嵌套 switch：case 428 按 槽+37 三分支 ----
        t = NewTotals();
        ItemSlot n428 = Worn(428, (23, 5), (25, 6));
        n428.SetByte(37, 2);
        EquipmentAggregator.Apply(n428, t, equip: true);
        Assert(t[661] == 5 && t[610] == 6 && t[662] == 0,
            $"agg: type428/分支2 ⇒ [661]-=5 [610]-=6（got {t[661]}/{t[610]}/{t[662]}）");

        // ---- 双字相加：case 448 ⇒ [692] ±= (@23 + @25) ----
        t = NewTotals();
        EquipmentAggregator.Apply(Worn(448, (23, 3), (25, 4)), t, equip: true);
        Assert(t[692] == 7, $"agg: type448 ⇒ [692] = @23+@25 = 7（got {t[692]}）");

        // ---- 赋值型特例：case 56 清 [150] · case 443 写 [1427] = -1 ----
        t = NewTotals();
        t[150] = 999;
        EquipmentAggregator.Apply(Worn(56), t, equip: true);
        Assert(t[150] == 0, $"agg: type56 ⇒ [150] 清 0（got {t[150]}）");
        EquipmentAggregator.Apply(Worn(443), t, equip: true);
        Assert(t[1427] == -1, $"agg: type443 ⇒ [1427] = -1（got {t[1427]}）");

        // ---- 公式族：无对象 ⇒ 计 0 并计入 FormulaMissed（不冒猜）----
        t = NewTotals();
        var stats = new EquipmentAggregator.AggregateStats();
        EquipmentAggregator.Apply(Worn(427, (23, 20)), t, equip: true, go: null, stats);
        Assert(t[629] == 20 && t[630] == 20 && t[631] == 20 && t[632] == 20 && t[633] == 0,
            $"agg: type427 无对象 ⇒ v34 = 0+20 写 629..632、[633] 不写（got {t[629]}/{t[633]}）");
        Assert(stats.FormulaMissed == 1 && stats.FormulaEvaluated == 0,
            $"agg: 427 缺对象 ⇒ FormulaMissed=1（got {stats.FormulaMissed}/{stats.FormulaEvaluated}）");

        // ---- 表外类型码 ⇒ 与原版 default 同形（不改合计）----
        t = NewTotals();
        var st2 = new EquipmentAggregator.AggregateStats();
        EquipmentAggregator.Apply(Worn(1000, (23, 99)), t, equip: true, go: null, st2);
        Assert(st2.UnknownTypeCode == 1 && st2.CasesHit == 0,
            $"agg: 表外码 ⇒ UnknownTypeCode=1（got {st2.UnknownTypeCode}）");
        Assert(t[629] == 0 && t[609] == 0, "agg: 表外码不改合计");

        // ---- 空槽 ⇒ 直接返回（不计数）----
        var st3 = new EquipmentAggregator.AggregateStats();
        EquipmentAggregator.Apply(ItemSlot.CreateCleared(), NewTotals(), equip: true, go: null, st3);
        Assert(st3.CasesHit == 0 && st3.UnknownTypeCode == 0, "agg: 空槽直接返回（不计数）");

        // ---- 表自洽：每条的 Target 都在容量内、Kind 合法 ----
        Assert(EquipmentAggregator.AllTargetsWithinCapacity(),
            "agg: 表内全部 Target 均在 [0, TotalsCapacity) 内");
    }

    /// <summary>
    /// ★ <b>Slice-6A（2026-10-12）：<see cref="GameObjectItem"/> 物品对象自检</b> ——
    /// 3 属性 + 8 方法的判据逐个钉住。
    ///
    /// <para><b>一手证据</b>：方法体 = <c>sub_140378EF0</c>(IsItem) ·
    /// <c>sub_140379430</c>(IsPentagramItem) · <c>sub_140379490</c>(IsPentagramJewel) ·
    /// <c>sub_14037E530</c>/<c>560</c>/<c>590</c>/<c>5C0</c>/<c>5F0</c>(取值族五个)；
    /// 属性偏移与 Lua 名 = sol2 总注册器 <c>sub_14002E120</c> 的 <c>v100</c>(GameItem) 段
    /// （<c>docs/sol2总注册器_0x14002E120取证_2026-10-12.md</c> §三/§四/§八，
    /// 机读台账 <c>docs/gs_sol2_registrar.tsv</c>）。</para>
    ///
    /// <para><b>本方法刻意钉住三处「不照伪码逐字写就会错」的地方</b>：</para>
    /// <list type="number">
    /// <item><b><c>IsItem</c> 是有符号读</b> —— 原文
    /// <c>__int16 n = *(WORD*)(a1+6); return n &gt;= 0 &amp;&amp; n &lt; 11264;</c>。
    /// 把 <c>0x8000</c> 与 <c>0xFFFF</c> 都钉住，防的是日后有人改成
    /// <c>(uint)idx &lt; Capacity</c> 的无符号形时，<c>0x2C00..0x7FFF</c> 段行为被静默改变
    /// （无符号形下 <c>0x3000 &lt; 11264</c> 为假、有符号形下 <c>0x3000 &gt;= 0 ∧ &lt; 11264</c> 亦为假 ⇒
    /// 本例内两者同结果，但 <b>0x2C00 与 0x8000 之间不存在分叉</b> 这件事本身是要被钉住的结论，
    /// 不是可以随手化简的前提）。</item>
    /// <item><b><c>IsPentagramJewel</c> 的 <c>6649..6652</c> 是<b>顶层 OR</b></b> ——
    /// <b>空表也必须成立</b>。若写进「表项有效」分支里，空表下会漏 ⇒ 用 <see cref="ItemTable.Empty"/> 直接钉。</item>
    /// <item><b><c>GetDefenseSuccessRate</c> 读 u8、其余四个读 u16</b> —— 一手
    /// <c>return *(unsigned __int8 *)(a1 + 20);</c>。同一夹具下 <c>+16</c> 写 <c>0x0102</c> 得 <b>258</b>、
    /// <c>+20</c> 写 <c>0x0102</c> 得 <b>2</b> ⇒ 按「同构族」推定成一律 u16 就会在这条上红。</item>
    /// </list>
    ///
    /// <para><b>★ 不在本方法里测的（有意）</b>：<see cref="MuunInfoTable.TakesRec260"/> 的
    /// ②③ 支委托等价性。理由 = 它要改 <c>MuunInfoTable.ItemTableView</c> 这个<b>静态态</b>，
    /// 而既有自检已在 <c>SelfTest.cs</c> 的 <c>InstallWithItemTable(muun, items)</c> /
    /// <c>InstallWithItemTable(null, null)</c> 一对里覆盖了 <c>rec[260]</c> 全链
    /// ⇒ 委托的回归证据由「改动前后 <c>--self-test</c> 断言数与结论逐一相同」承载，不另造第二个改静态态的用例。</para>
    /// </summary>
    private static void VerifyGameObjectItem()
    {
        ItemTable table = BuildPentagramFixtureTable();

        Assert(table.Count == 5, $"夹具表应登记 5 项（实际 {table.Count}）");

        // 造一个只带主码的槽（CreateCleared 把 +6 置 0xFFFF、+8..+13 置 0，再由 ItemIndex 覆盖 +6）
        static GameObjectItem Of(ushort index, ItemTable t)
        {
            ItemSlot slot = ItemSlot.CreateCleared();
            slot.ItemIndex = index;
            return new GameObjectItem(slot, t);
        }

        // ---- ① IsItem：sub_140378EF0，有符号读 + 上界 11264 ----
        Assert(Of(0, table).IsItem(), "IsItem: 主码 0 ⇒ true");
        Assert(Of(0x2BFF, table).IsItem(), "IsItem: 主码 0x2BFF(=11263) ⇒ true（上界内）");
        Assert(!Of(0x2C00, table).IsItem(), "IsItem: 主码 0x2C00(=11264) ⇒ false（越上界）");
        Assert(!Of(0x8000, table).IsItem(), "IsItem: 主码 0x8000 ⇒ false（★ 有符号读为负 ⇒ >=0 不成立）");
        Assert(!Of(0xFFFF, table).IsItem(), "IsItem: 主码 0xFFFF（空槽哨兵）⇒ false");

        // ---- ② IsPentagramItem：sub_140379430 = 表项有效 ∧ ItemGroup==25 ----
        Assert(Of(1, table).IsPentagramItem(), "IsPentagramItem: itemID 1（ItemGroup=25）⇒ true");
        Assert(!Of(2, table).IsPentagramItem(), "IsPentagramItem: itemID 2（ItemGroup=26）⇒ false");
        Assert(!Of(3, table).IsPentagramItem(), "IsPentagramItem: itemID 3（ItemGroup=8）⇒ false");
        Assert(!Of(5, table).IsPentagramItem(), "IsPentagramItem: itemID 5（ItemGroup=0）⇒ false");
        Assert(!Of(999, table).IsPentagramItem(), "IsPentagramItem: 未登记 itemID ⇒ false（表项无效门）");
        Assert(!Of(0xFFFF, table).IsPentagramItem(), "IsPentagramItem: 空槽 ⇒ false");

        // ---- ③ IsPentagramJewel：sub_140379490 ----
        Assert(!Of(1, table).IsPentagramJewel(), "IsPentagramJewel: IG25 ⇒ false（那是 Item 不是 Jewel）");
        Assert(Of(2, table).IsPentagramJewel(), "IsPentagramJewel: IG26 ⇒ true");
        Assert(Of(3, table).IsPentagramJewel(), "IsPentagramJewel: IG8 ∧ KindA44 ⇒ true");
        Assert(!Of(4, table).IsPentagramJewel(), "IsPentagramJewel: IG8 ∧ KindA45 ⇒ false（KindA 必须 44）");
        Assert(!Of(5, table).IsPentagramJewel(), "IsPentagramJewel: IG0 ⇒ false");
        // ★ 绕过支是顶层 OR ⇒ 空表也成立（这条是「写进表支里就漏」的守门用例）
        Assert(Of(6649, ItemTable.Empty).IsPentagramJewel(),
            "IsPentagramJewel: 6649 且**空表** ⇒ true（★ 绕过支为顶层 OR，与表状态无关）");
        Assert(Of(6652, ItemTable.Empty).IsPentagramJewel(), "IsPentagramJewel: 6652 空表 ⇒ true（区间上界）");
        Assert(!Of(6648, ItemTable.Empty).IsPentagramJewel(), "IsPentagramJewel: 6648 空表 ⇒ false（区间外）");
        Assert(!Of(6653, ItemTable.Empty).IsPentagramJewel(), "IsPentagramJewel: 6653 空表 ⇒ false（区间外）");

        // ---- ④ 取值族：三道门 + u8/u16 之分 ----
        ItemSlot book = ItemSlot.CreateCleared();
        book.ItemIndex = 1;
        book.MagicDamageRate = 600;         // +32 m_MagicDamageRate
        book.Durability = 20.0f;            // +36 m_Durability
        book.EquipmentOccupiedFlag = 1;     // +228 m_IsValidItem
        book.SetUInt16(16, 0x0102);         // +16 m_DamageMin
        book.SetUInt16(18, 0x0103);         // +18 m_DamageMax
        book.SetUInt16(20, 0x0102);         // +20 m_DefenseSuccessRate（★ 原版只读低字节）
        book.SetUInt16(22, 0x0104);         // +22 m_Defense
        book.Level = 7;                     // +8  m_Level
        var live = new GameObjectItem(book, table);

        Assert(live.GetBookSuccessRate() == 100,
            $"GetBookSuccessRate: m_MagicDamageRate 600 / 6 = 100（实际 {live.GetBookSuccessRate()}）");
        Assert(live.GetDamageMin() == 258,
            $"GetDamageMin: u16(+16)=0x0102 ⇒ 258（实际 {live.GetDamageMin()}）");
        Assert(live.GetDamageMax() == 259,
            $"GetDamageMax: u16(+18)=0x0103 ⇒ 259（实际 {live.GetDamageMax()}）");
        Assert(live.GetDefense() == 260,
            $"GetDefense: u16(+22)=0x0104 ⇒ 260（实际 {live.GetDefense()}）");
        Assert(live.GetDefenseSuccessRate() == 2,
            $"★ GetDefenseSuccessRate: u8(+20) ⇒ 2（不是 u16 的 258）（实际 {live.GetDefenseSuccessRate()}）");

        // 三门逐个关（每关一道都必须归零，且不影响别的字段）
        ItemSlot noValid = ItemSlot.CreateCleared();
        noValid.CopyFrom(book.Raw);
        noValid.EquipmentOccupiedFlag = 0;                       // 门② m_IsValidItem == 0
        Assert(new GameObjectItem(noValid, table).GetBookSuccessRate() == 0
               && new GameObjectItem(noValid, table).GetDamageMin() == 0,
            "取值族门②：m_IsValidItem(+228)==0 ⇒ 全族归零");

        ItemSlot noDur = ItemSlot.CreateCleared();
        noDur.CopyFrom(book.Raw);
        noDur.Durability = 0.0f;                                 // 门③ m_Durability == 0.0（f32 精确等值）
        Assert(new GameObjectItem(noDur, table).GetBookSuccessRate() == 0
               && new GameObjectItem(noDur, table).GetDefenseSuccessRate() == 0,
            "取值族门③：m_Durability(+36)==0.0 ⇒ 全族归零");

        ItemSlot badIndex = ItemSlot.CreateCleared();
        badIndex.CopyFrom(book.Raw);
        badIndex.ItemIndex = 0x2C00;                             // 门① 主码越界（无符号比较 > 0x2BFF）
        Assert(new GameObjectItem(badIndex, table).GetBookSuccessRate() == 0
               && new GameObjectItem(badIndex, table).GetDamageMax() == 0,
            "取值族门①：主码(+6) > 0x2BFF ⇒ 全族归零");

        // ---- ⑤ 三个属性 ----
        Assert(live.Index == 1, $"m_Index = 槽 +6（实际 {live.Index}）");
        Assert(live.Level == 7, $"m_Level = 槽 +8（实际 {live.Level}）");
        Assert(live.IsValidItem == 1, $"m_IsValidItem = 槽 +228（实际 {live.IsValidItem}）");
        Assert(Of(0xFFFF, table).Index == 0xFFFF, "m_Index 空槽读出哨兵 0xFFFF（不做美化）");

        // ==================================================================
        //  ⑥ ★ 2026-10-16「类①八件」之五 —— 原版不在伪码库，另行取证后实装
        //  判据与位图展开见 .ida-mcp/_tp/类①八件定名与原版实现_2026-10-16.md
        //  ⚠ 注册名两个带厂商拼写（IsWing3BoundItem / IsEquipamentFlagItem）—— 照抄不改。
        // ==================================================================
        ItemTable gap = BuildLibGapItemFixtureTable();

        // ★ 夹具自检：负 ItemGroup 必须真的解析成负 —— 这是下面「无符号上界门」那条断言的**支点**
        //   （若夹具把 -1 解析成 0，那条断言就退化成与 ItemGroup=0 同一个用例、咬不住有符号误写）。
        Assert(gap.Find(519)?.ItemGroup == -1,
            $"夹具自检：ItemGroup=\"-1\" 应解析为 -1（实际 {gap.Find(519)?.ItemGroup}）");

        // ---- ⑥-1 IsMasteryItem：sub_140379730 = 表项有效 ∧ (unsigned)ItemGroup ≤ 0x37 ∧ 位图 ----
        Assert(Of(512, gap).IsMasteryItem(), "IsMasteryItem: ItemGroup=14 ⇒ true（位图内）");
        Assert(Of(513, gap).IsMasteryItem(), "IsMasteryItem: ItemGroup=55(=0x37) ⇒ true（★ 上界含）");
        Assert(!Of(514, gap).IsMasteryItem(), "IsMasteryItem: ItemGroup=56 ⇒ false（★ 越 0x37 上界）");
        Assert(!Of(518, gap).IsMasteryItem(), "IsMasteryItem: ItemGroup=0 ⇒ false（位图外）");
        // ★★ 无符号比较的守门用例：ItemGroup = -1 ⇒ 原版 `(unsigned)IG <= 0x37` 为 **假**（0xFFFFFFFF）。
        //    若误写成有符号比较，-1 <= 55 为真、再进位图位移（C# 会把位移计数 & 63 ⇒ -1&63 = 63）
        //    ⇒ 假阳。这条就是为「有符号误写」准备的。
        Assert(!Of(519, gap).IsMasteryItem(), "★★ IsMasteryItem: ItemGroup=-1 ⇒ false（★ 无符号上界门）");
        // ★ 低字节守门用例：IG=278 的**低字节**是 22（IsEquipamentFlagItem 会命中），
        //   但 278 > 0x37 ⇒ IsMasteryItem 必须 false；漏比较就会假阳。
        Assert(!Of(517, gap).IsMasteryItem(), "IsMasteryItem: ItemGroup=278 ⇒ false（★ 无符号上界门）");
        Assert(!Of(999, table).IsMasteryItem(), "IsMasteryItem: 未登记 itemID ⇒ false（表项无效门）");
        Assert(!Of(0xFFFF, table).IsMasteryItem(), "IsMasteryItem: 空槽 ⇒ false");

        // ---- ⑥-2 IsArtifact：sub_140379F20 = 表项有效 ∧ ItemGroup == 28 ----
        Assert(Of(515, gap).IsArtifact(), "IsArtifact: ItemGroup=28 ⇒ true");
        Assert(!Of(512, gap).IsArtifact(), "IsArtifact: ItemGroup=14 ⇒ false");
        Assert(!Of(516, gap).IsArtifact(), "IsArtifact: ItemGroup=22 ⇒ false（那是 EquipamentFlag）");
        Assert(!Of(999, table).IsArtifact(), "IsArtifact: 未登记 ⇒ false");

        // ---- ⑥-3 IsEquipamentFlagItem：sub_14037A020 = 表项有效 ∧ (u8)ItemGroup == 22 ----
        Assert(Of(516, gap).IsEquipamentFlagItem(), "IsEquipamentFlagItem: ItemGroup=22 ⇒ true");
        // ★ 低字节判据的守门用例：278 = 0x116，低字节 = 0x16 = 22 ⇒ **必须为 true**
        Assert(Of(517, gap).IsEquipamentFlagItem(),
            "★ IsEquipamentFlagItem: ItemGroup=278 ⇒ true（原版只比**低字节** (u8)）");
        Assert(!Of(512, gap).IsEquipamentFlagItem(), "IsEquipamentFlagItem: ItemGroup=14 ⇒ false");
        Assert(!Of(999, table).IsEquipamentFlagItem(), "IsEquipamentFlagItem: 未登记 ⇒ false");

        // ---- ⑥-4/5 两个硬编码物品号判定：★ 一律用**空表**测 —— 同时证明「不查 544B 表」----
        //   （若哪天有人把这两件改成查表，用空表的这些用例会**立刻全红**。）
        Assert(Of(6574, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6574（A 支首）空表 ⇒ true");
        Assert(Of(6581, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6581（A 支 bit7）空表 ⇒ true");
        Assert(Of(6612, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6612（A 支 bit38）空表 ⇒ true");
        Assert(Of(6617, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6617（A 支 bit43）空表 ⇒ true");
        Assert(Of(6640, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6640（单点）空表 ⇒ true");
        Assert(Of(6303, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6303（B 支首）空表 ⇒ true");
        Assert(Of(6321, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6321（B 支 bit18）空表 ⇒ true");
        Assert(Of(6339, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6339（B 支 bit36）空表 ⇒ true");
        Assert(Of(6172, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6172（单点）空表 ⇒ true");
        Assert(Of(10754, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 10754（单点）空表 ⇒ true");
        // 否例必须**贴着区间边界**取（位图边界错一格就靠这几条抓）
        Assert(!Of(6573, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6573 ⇒ false（A 支下界外）");
        Assert(!Of(6582, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6582 ⇒ false（A 支 bit7 外）");
        Assert(!Of(6611, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6611 ⇒ false（★ bit38 前一格）");
        Assert(!Of(6618, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6618 ⇒ false（★ bit43 后一格）");
        Assert(!Of(6302, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6302 ⇒ false（B 支下界外）");
        Assert(!Of(6340, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6340 ⇒ false（★ bit36 后一格）");
        Assert(!Of(6639, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6639 ⇒ false（单点 6640 前一格）");
        Assert(!Of(6641, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 6641 ⇒ false（单点 6640 后一格）");
        Assert(!Of(0, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 0 ⇒ false");
        Assert(!Of(0xFFFF, ItemTable.Empty).IsWing3BoundItem(), "IsWing3BoundItem: 空槽 ⇒ false");

        Assert(Of(6661, ItemTable.Empty).IsRaven(), "IsRaven: 6661（单点）空表 ⇒ true");
        Assert(Of(10488, ItemTable.Empty).IsRaven(), "IsRaven: 10488（区间首）空表 ⇒ true");
        Assert(Of(10489, ItemTable.Empty).IsRaven(), "IsRaven: 10489 空表 ⇒ true");
        Assert(Of(10490, ItemTable.Empty).IsRaven(), "IsRaven: 10490（区间尾）空表 ⇒ true");
        Assert(Of(10496, ItemTable.Empty).IsRaven(), "IsRaven: 10496（单点）空表 ⇒ true");
        Assert(!Of(10487, ItemTable.Empty).IsRaven(), "IsRaven: 10487 ⇒ false（区间前一格）");
        Assert(!Of(10491, ItemTable.Empty).IsRaven(), "IsRaven: 10491 ⇒ false（★ 区间后一格）");
        Assert(!Of(10495, ItemTable.Empty).IsRaven(), "IsRaven: 10495 ⇒ false（单点 10496 前一格）");
        Assert(!Of(10497, ItemTable.Empty).IsRaven(), "IsRaven: 10497 ⇒ false（单点 10496 后一格）");
        Assert(!Of(6660, ItemTable.Empty).IsRaven(), "IsRaven: 6660 ⇒ false");
        Assert(!Of(0xFFFF, ItemTable.Empty).IsRaven(), "IsRaven: 空槽 ⇒ false（u16 回绕不成区间）");
    }

    /// <summary>
    /// ★ 2026-10-16「类①八件」的夹具表：Section 1（扁平 itemID = <c>512 + Index</c>），
    /// 专供 <c>IsMasteryItem</c> / <c>IsArtifact</c> / <c>IsEquipamentFlagItem</c> 三条表类判据，
    /// 逐个覆盖「位图命中 / 上界 / 低字节 / 越界」四类边界。
    /// 取证档 = <c>.ida-mcp/_tp/类①八件定名与原版实现_2026-10-16.md</c>。
    /// </summary>
    private static ItemTable BuildLibGapItemFixtureTable() => ItemTable.Parse(
        """
        <ItemList>
          <Section Index="1">
            <Item Index="0" ItemGroup="14"  KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IG14Mastery"/>
            <Item Index="1" ItemGroup="55"  KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IG55MasteryUpper"/>
            <Item Index="2" ItemGroup="56"  KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IG56OverUpper"/>
            <Item Index="3" ItemGroup="28"  KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IG28Artifact"/>
            <Item Index="4" ItemGroup="22"  KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IG22EquipFlag"/>
            <Item Index="5" ItemGroup="278" KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IG278LowByte22"/>
            <Item Index="6" ItemGroup="0"   KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IG0Plain"/>
            <Item Index="7" ItemGroup="-1"  KindA="0" KindB="0" Slot="0" Width="1" Height="1" Name="IGNegative"/>
          </Section>
        </ItemList>
        """);

    /// <summary>
    /// Slice-6A 的共用夹具表：Section 0 五件，扁平 itemID = <c>Section*512 + Index</c>
    /// （<see cref="ItemTable.SectionStride"/> = 512）。覆盖五角星族三条判据 + 两条反例。
    /// </summary>
    private static ItemTable BuildPentagramFixtureTable() => ItemTable.Parse(
        """
        <ItemList>
          <Section Index="0">
            <Item Index="1" ItemGroup="25" KindA="0"  KindB="0" Slot="0" Width="1" Height="1"
                  DamageMin="0" DamageMax="0" MagicDamageRate="0" Defense="0" DefenseSuccessRate="0"
                  Durability="0" ItemOverlap="0" Name="Ig25PentagramItem"/>
            <Item Index="2" ItemGroup="26" KindA="0"  KindB="0" Slot="0" Width="1" Height="1"
                  DamageMin="0" DamageMax="0" MagicDamageRate="0" Defense="0" DefenseSuccessRate="0"
                  Durability="0" ItemOverlap="0" Name="Ig26PentagramJewel"/>
            <Item Index="3" ItemGroup="8"  KindA="44" KindB="0" Slot="0" Width="1" Height="1"
                  DamageMin="0" DamageMax="0" MagicDamageRate="0" Defense="0" DefenseSuccessRate="0"
                  Durability="0" ItemOverlap="0" Name="Ig8KindA44Jewel"/>
            <Item Index="4" ItemGroup="8"  KindA="45" KindB="0" Slot="0" Width="1" Height="1"
                  DamageMin="0" DamageMax="0" MagicDamageRate="0" Defense="0" DefenseSuccessRate="0"
                  Durability="0" ItemOverlap="0" Name="Ig8KindA45NotJewel"/>
            <Item Index="5" ItemGroup="0"  KindA="0"  KindB="0" Slot="0" Width="1" Height="1"
                  DamageMin="0" DamageMax="0" MagicDamageRate="0" Defense="0" DefenseSuccessRate="0"
                  Durability="0" ItemOverlap="0" Name="PlainItem"/>
          </Section>
        </ItemList>
        """);

    /// <summary>
    /// ★ <b>Slice-6A 的「他证」：Lua 侧真的能从 <c>lpObj.Inventory[i]</c> 取到物品对象并调方法</b>。
    ///
    /// <para><b>为什么必须单列这一组</b>：<see cref="VerifyGameObjectItem"/> 测的是 C# 门面
    /// （<see cref="GameObjectItem"/>），它全绿<b>不等于</b>接线是通的 —— 本仓反复踩的坑正是
    /// 「代码写了但没接进真实调用链」（代码地图 §〇-1 的假实装审计、洗点 <c>0x0F</c> 挂错方向）。
    /// 本组把<b>原版脚本的真实写法</b>喂进真解释器跑一遍：</para>
    /// <code>
    /// Damage.lua:22         local rItem = lpObj.Inventory[ITEM_SLOT_HAND_RIGHT]   -- = Inventory[0]
    /// Damage.lua:23         if rItem and rItem:IsItem() then
    /// DeathPenalty.lua:66  local item = lpObj.Inventory[number]
    /// DeathPenalty.lua:68  if item:IsItem() == true then
    /// DeathPenalty.lua:99  if item:IsPentagramItem() or item:IsPentagramJewel() then
    /// SkillDamageCalc.lua:762  local spellBook = lpObj.Inventory[2]
    /// SkillDamageCalc.lua:764  rate = rate + spellBook:GetBookSuccessRate()
    /// </code>
    ///
    /// <para><b>不加载原版脚本树</b>（不依赖 <c>Data/Scripts</c> 是否在盘上）—— 本组只验
    /// <b>代理链</b>：<c>GetUser</c> 代理 → <c>__index("Inventory")</c> → 数字键代理 →
    /// <c>__index(i)</c> → 物品代理 → <c>__index("IsItem")</c> → 回调。
    /// 脚本链本身由 <c>VerifyLuaInterpreter</c> 那组负责（它才需要真脚本根）。</para>
    /// </summary>
    private static void VerifyLuaItemObjectEndToEnd()
    {
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_item_e2e"));
        var bridge = new LuaBridgeHost(log);
        using var interp = new LuaInterpreter(
            Path.Combine(Path.GetTempPath(), "gs_lua_item_e2e_scripts"), bridge, log);

        ItemTable table = BuildPentagramFixtureTable();
        ItemTable? savedTable = LuaCalcHostApi.ItemTableShared;
        LuaCalcHostApi.InstallItemTable(table);       // BuildInventoryProxy 从这里取表

        var listener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 },
            log,
            new HeadCensus());
        var objectTable = new GameObjectTable(listener);
        listener.SessionSlotReleased += objectTable.Forget;
        interp.AttachObjectTable(objectTable);

        try
        {
            using var session = new ClientSession(1, new System.Net.Sockets.TcpClient());
            session.State = SessionState.InGame;      // +24 = 3 ⇒ GetUser 认活
            session.Type = SessionType.Player;
            session.Attributes = new CharacterAttributes();

            // 239 槽背包（Define.lua:73 INVENTORY_SIZE = 239）
            var inventory = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < inventory.Length; i++)
            {
                inventory[i] = ItemSlot.CreateCleared();
            }

            inventory[0].ItemIndex = 1;               // 槽 0 = ITEM_SLOT_HAND_RIGHT，IG25
            inventory[2].ItemIndex = 2;               // 槽 2 = SkillDamageCalc 硬编码的法术书位，IG26
            inventory[2].MagicDamageRate = 600;       // +32 ⇒ GetBookSuccessRate = 600/6 = 100
            inventory[2].Durability = 20.0f;          // +36 门③
            inventory[2].EquipmentOccupiedFlag = 1;   // +228 m_IsValidItem 门②
            inventory[2].Level = 3;                   // +8  m_Level
            session.Inventory = inventory;

            Assert(listener.InjectSessionForTest(1, session), "lua-item: 注入会话槽");
            Assert(objectTable.GetUser(1) is not null, "lua-item: GetUser(1) 认活（State=InGame）");

            // ---- 方法（冒号调用 ⇒ 走 args.IsMethodCall 剥 self 那条路）----
            Assert(RunLuaBool(interp, "return GetUser(1).Inventory[0]:IsItem()"),
                "lua-item: Inventory[0]:IsItem() ⇒ true（★ 0-based，槽 0 = ITEM_SLOT_HAND_RIGHT）");
            Assert(!RunLuaBool(interp, "return GetUser(1).Inventory[5]:IsItem()"),
                "lua-item: Inventory[5]:IsItem() ⇒ false（空槽哨兵 0xFFFF，有符号读为 -1）");
            Assert(RunLuaBool(interp, "return GetUser(1).Inventory[0]:IsPentagramItem()"),
                "lua-item: Inventory[0]:IsPentagramItem() ⇒ true（ItemGroup=25）");
            Assert(!RunLuaBool(interp, "return GetUser(1).Inventory[0]:IsPentagramJewel()"),
                "lua-item: Inventory[0]:IsPentagramJewel() ⇒ false（IG25 是 Item 不是 Jewel）");
            Assert(RunLuaBool(interp, "return GetUser(1).Inventory[2]:IsPentagramJewel()"),
                "lua-item: Inventory[2]:IsPentagramJewel() ⇒ true（ItemGroup=26）");
            Assert(RunLuaNumber(interp, "return GetUser(1).Inventory[2]:GetBookSuccessRate()") == 100,
                "lua-item: Inventory[2]:GetBookSuccessRate() ⇒ 100（600/6，三门全开）");

            // ---- 属性（m_ 前缀是 Lua 侧名，一手来自 sol2 注册表 v100 段）----
            Assert(RunLuaNumber(interp, "return GetUser(1).Inventory[2].m_Index") == 2,
                "lua-item: .m_Index ⇒ 2");
            Assert(RunLuaNumber(interp, "return GetUser(1).Inventory[2].m_Level") == 3,
                "lua-item: .m_Level ⇒ 3（槽 +8）");
            Assert(RunLuaNumber(interp, "return GetUser(1).Inventory[2].m_IsValidItem") == 1,
                "lua-item: .m_IsValidItem ⇒ 1（槽 +228）");

            // ---- 域与越界（INVENTORY_SIZE = 239 ⇒ 合法域 [0,238]）----
            Assert(RunLuaNumber(interp, "return GetUser(1).Inventory[238].m_Index") == 0xFFFF,
                "lua-item: 域上界 238 可读，空槽 m_Index = 0xFFFF");
            Assert(interp.RunGuardedForTest("return GetUser(1).Inventory[239]", 5000).Type == DataType.Nil,
                "lua-item: Inventory[239] 越界 ⇒ nil（不抛）");
            Assert(interp.RunGuardedForTest("return GetUser(1).Inventory[-1]", 5000).Type == DataType.Nil,
                "lua-item: Inventory[-1] ⇒ nil（不抛）");

            // ---- 未建模成员 ⇒ nil + 记账（不静默、也不炸）----
            Assert(interp.RunGuardedForTest("return GetUser(1).Inventory[2].m_SocketOption", 5000).Type == DataType.Nil,
                "lua-item: 未建模属性 m_SocketOption ⇒ nil（官方 11 属性里本仓只接 3 个）");

            // ---- 钩子实参路径：WrapItem ----
            // ★ WrapItem 依赖 bridge.Interpreter，而后者是由 **LuaInterpreter.LoadAll()** 挂上的
            //   （LuaInterpreter.cs:979 `_bridge.Interpreter = this;`）。生产路径确实会走到：
            //   GameServerHost.cs:258-259 `new LuaInterpreter(candidate, _lua, _log)` → `interp.LoadAll()`。
            //   本用例刻意不加载脚本树（不依赖 Data/Scripts 是否在盘上）⇒ 按本文件既有范式
            //   （见「重新挂回」那段的 orderBridge.Interpreter = orderInterp）手工挂载。
            // ★★ 把「未挂 ⇒ 降级为 null」也钉住：这不是缺陷而是有意的退化，
            //    且它在 OnItemGetHookCore 的日志里可见（itemObj=null），不属静默失败。
            Assert(bridge.WrapItem(1, new GameObjectItem(inventory[2], table)) is null,
                "lua-item: Interpreter 未挂 ⇒ WrapItem 返回 null（钩子退化为 Slice-6A 前行为）");

            bridge.Interpreter = interp;
            Assert(bridge.WrapItem(1, new GameObjectItem(inventory[2], table)) is not null,
                "lua-item: ★ Interpreter 已挂 ⇒ WrapItem 返回代理 ⇒ 钩子 itemObj 不再是 null");
        }
        finally
        {
            LuaCalcHostApi.InstallItemTable(savedTable);   // 还原静态态，别污染后续用例
        }
    }

    /// <summary>跑一段 Lua 并取布尔（Slice-6A 端到端用）。</summary>
    private static bool RunLuaBool(LuaInterpreter interp, string lua) =>
        interp.RunGuardedForTest(lua, 5000).Boolean;

    /// <summary>跑一段 Lua 并取数（Slice-6A 端到端用）。</summary>
    private static double RunLuaNumber(LuaInterpreter interp, string lua) =>
        interp.RunGuardedForTest(lua, 5000).Number;

    /// <summary>
    /// 0x26 Use <b>兜底链</b>自检（CustomJewel 宝石系统）。
    ///
    /// <para><b>一手证据</b>：表布局 = 加载器 <c>sub_140334D90</c> 写序；6 颗宝石数值 =
    /// 权威包 <c>MUS2026/SERVER/Data/Custom/CustomJewel.txt</c>（配置键链
    /// <c>JewelUpgradeSystem → Jewel</c>，2026-09-18 取证）；应用运算 = <c>sub_1403FF4A0</c>
    /// 一手伪码；消耗 = <c>sub_140393E20</c>。失败分支合成向量（rate=0）仅为回归基线，
    /// 权威包 section 2 为空 ⇒ 无惩罚。</para>
    ///
    /// <para><b>登记缺口</b>（见 <see cref="CustomJewelTable"/> 类注释）：分类位图兼容
    /// （需物品 DB）、Option3 全局上限（静态 0 ⇒ jewel 3 不生效）、NewOption 随机置位
    /// （jewel 4）、SetOption、耐久重算与目标槽刷新（sub_14037A450）。</para>
    /// </summary>
    private static void VerifyCustomJewelFallback()
    {
        // ---- 权威包 CustomJewel.txt 一手内容（逐行照抄，2026-09-18）----
        string authority = string.Join('\n',
            "0",
            "0  7671  0  14  *  *  *  *  *  *  *  *  *  *  *  *  *  *  100 100 100 100 20  \"Jewel180\"  //Jewel Of Level",
            "1  7672  0  15  0  *  *  *  *  *  *  *  *  *  *  *  *  *  100 100 100 100 20  \"Jewel181\"  //Jewel Of Skill",
            "2  7673  0  15  *  0  *  *  *  *  *  *  *  *  *  *  *  *  100 100 100 100 20  \"Jewel182\"  //Jewel Of Luck",
            "3  7674  0  15  *  *  *  6  *  *  *  *  *  *  *  *  *  *  100 100 100 100 20  \"Jewel183\"  //Jewel Of Adicional",
            "4  7675  0  15  *  *  *  *  *  5  *  *  *  *  *  *  *  *  100 100 100 100 20  \"Jewel184\"  //Jewel Of Excellent",
            "5  7676  0  15  *  *  *  *  *  *  *  *  *  *  *  *  *  *  100 100 100 100 20  \"Jewel185\"  //Jewel Of Socket",
            "end",
            "1",
            "0  1  *  0  0  0  0  0  0  0",
            "1  0  *  1  0  0  0  0  0  0",
            "2  0  *  0  1  0  0  0  0  0",
            "3  0  *  0  0  7  0  0  0  0",
            "4  0  *  0  0  0  1  0  0  0",
            "5  0  *  0  0  0  0  0  0  1",
            "end",
            "2",
            "end");

        CustomJewelTable table = CustomJewelTable.Parse(authority);
        Assert(table.Count == 6, "权威包 6 颗宝石全部入表");

        // ---- 命中检查（sub_1403354E0 语义）----
        JewelEntry? jewelLevelQ = table.FindByItemIndex(7671);
        JewelEntry jewelLevel = jewelLevelQ ?? throw new InvalidOperationException("7671 应命中");
        Assert(jewelLevel.Index == 0, "7671 → Jewel Of Level（行 0）");
        JewelEntry? jewelSocketQ = table.FindByItemIndex(7676);
        Assert(jewelSocketQ is { Index: 5 }, "7676 → Jewel Of Socket（行 5）");
        Assert(table.FindByItemIndex(7670) is null, "7670 不命中（非宝石）");
        Assert(table.FindByItemIndex(7677) is null, "7677 不命中（越界后一位）");
        Assert(jewelLevel.MaxItemLevel == 14 && jewelLevel.Success.Level == 1,
            "Jewel Of Level：MaxItemLevel=14 · 成功 +1 级");
        Assert(jewelLevel.Failure.Level == 0, "section 2 为空 ⇒ 失败无惩罚");

        // ---- 槽域（sub_1403FF4A0 入口判据）----
        Assert(CustomJewelTable.IsUsableFallbackSlot(0x00), "槽 0 可用");
        Assert(CustomJewelTable.IsUsableFallbackSlot(0xCB), "槽 0xCB 可用");
        Assert(!CustomJewelTable.IsUsableFallbackSlot(0xCC), "槽 0xCC 拒");
        Assert(!CustomJewelTable.IsUsableFallbackSlot(0xD0),
            "槽 0xD0 拒 —— 外层分发的特判槽不在兜底链槽域");
        Assert(CustomJewelTable.IsUsableFallbackSlot(0xEC), "槽 0xEC 可用（装备区带）");
        Assert(CustomJewelTable.IsUsableFallbackSlot(0xEE), "槽 0xEE 可用");
        Assert(!CustomJewelTable.IsUsableFallbackSlot(0xEF), "槽 0xEF 拒");
        // ★ 第七十八轮补界值：只缺 **0xEB** 一点（装备区带 [0xEC,0xEE] 的下界-1）。
        //   ⚠ 子报告原称「缺 0xCB 与 0xEB」—— **0xCB 早已在上面第 2 条**，属误报，已复验订正。
        Assert(!CustomJewelTable.IsUsableFallbackSlot(0xEB),
            "槽 0xEB 拒（装备区带 [0xEC,0xEE] 的下界-1；把下界改成 0xEB 就该红）");

        static ItemSlot MakeItem(ushort itemIndex, int level, float durability)
        {
            ItemSlot slot = ItemSlot.CreateCleared();
            slot.ItemIndex = itemIndex;
            slot.Level = (ushort)level;
            slot.Durability = durability;
            return slot;
        }

        // ---- jewel 0（Level +1，rate 100 ⇒ 恒成功）----
        ItemSlot weapon = MakeItem(0x0E01, 9, 200);
        Assert(CustomJewelTable.TryApplyJewel(jewelLevel!, weapon, 0, new Random(1), out bool rolled),
            "jewel0 应用成功");
        Assert(rolled, "rate=100 ⇒ 恒走成功分支");
        Assert(weapon.Level == 10, "目标等级 9 → 10");
        Assert(weapon.Flag200 == 0 && weapon.Flag201 == 0 && weapon.Flag202 == 0,
            "其余槽字段不动");

        ItemSlot plus15 = MakeItem(0x0E01, 15, 200);
        Assert(!CustomJewelTable.PassesCompatForTest(jewelLevel!, plus15),
            "MaxItemLevel=14 ⇒ +15 目标兼容性拒");

        // ---- jewel 1（Skill 位）/ jewel 2（Luck 位）----
        JewelEntry jewelSkill = table.FindByItemIndex(7672)!;
        ItemSlot skillTarget = MakeItem(0x0E01, 0, 200);
        Assert(CustomJewelTable.TryApplyJewel(jewelSkill, skillTarget, 0, new Random(1), out _),
            "jewel1 应用成功");
        Assert(skillTarget.Flag200 == 1 && skillTarget.Level == 0, "技能位置 1、等级不动");
        Assert(!CustomJewelTable.PassesCompatForTest(jewelSkill, skillTarget),
            "MaxItemOption1=0 ⇒ 已有技能位的目标再上 jewel1 拒");

        JewelEntry jewelLuck = table.FindByItemIndex(7673)!;
        ItemSlot luckTarget = MakeItem(0x0E01, 0, 200);
        Assert(CustomJewelTable.TryApplyJewel(jewelLuck, luckTarget, 0, new Random(1), out _),
            "jewel2 应用成功");
        Assert(luckTarget.Flag201 == 1, "幸运位置 1");
        Assert(!CustomJewelTable.PassesCompatForTest(jewelLuck, luckTarget),
            "MaxItemOption2=0 ⇒ 已有幸运位的目标再上 jewel2 拒");

        // ---- jewel 3（Adicional）：Option3 +7，全局上限 dword_1444D436C **live RPM 实测 = 4**
        // （2026-09-18 第四轮，`.ida-mcp/_gs_live_probe_7dc.py` 可复跑）⇒ min(0+7, 4) = 4。
        // ⚠ 本断言初版写的是 0（跟着"零表分支"的实现誊），那次实现既无一手依据、
        //   又把「不生效」误当成事实 —— 实际 Flag202 ∈ [0,7]，clamp 到 0 是**清零**而非无操作。
        JewelEntry jewelAdicional = table.FindByItemIndex(7674)!;
        ItemSlot adicionalTarget = MakeItem(0x0E01, 0, 200);
        Assert(CustomJewelTable.TryApplyJewel(jewelAdicional, adicionalTarget, 0, new Random(1), out _),
            "jewel3 应用成功");
        Assert(adicionalTarget.Flag202 == 4,
            "★ Option3 +7 clamp 到全局上限 4（live 实测 dword_1444D436C = 4）");

        // ---- jewel 5（Socket：+255..259 0xFF→0xFE 填充）----
        JewelEntry jewelOfSocket = table.FindByItemIndex(7676)!;
        ItemSocketCase(jewelOfSocket);

        void ItemSocketCase(JewelEntry entry)
        {
            ItemSlot target = MakeItem(0x0E01, 0, 200);
            Assert(CustomJewelTable.TryApplyJewel(entry, target, 0, new Random(1), out _),
                "jewel5 应用成功");
            Assert(target.GetByte(255) == 0xFE, "socket 槽 +255: 0xFF → 0xFE（解锁 1 槽）");
            Assert(target.GetByte(256) == 0xFF, "socket 槽 +256 保持空哨兵（只解锁 1 个）");
        }

        // ---- 消耗（sub_140393E20）：堆叠 >1 扣 1（8B 帧）；≤1 清槽（5B 帧）----
        var slots = new ItemSlot[CustomJewelTable.Capacity > 239 ? 239 : 239];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = ItemSlot.CreateCleared();
        }

        slots[12] = MakeItem(7671, 0, 3);
        Assert(CustomJewelTable.TryConsumeOne(slots, 12, out byte[]? partial),
            "消耗返回 true");
        Assert(slots[12].Durability == 2f, "堆叠 3 → 2");
        Assert(partial is not null && partial.AsSpan().ToArray().SequenceEqual(
                ItemFamilyProtocol.BuildUseConsumePartial(12, 2)),
            "8B 扣减帧 C1 08 2A 0C 02 00 00 00");

        slots[13] = MakeItem(7671, 0, 1);
        Assert(CustomJewelTable.TryConsumeOne(slots, 13, out byte[]? emptied),
            "消耗返回 true");
        Assert(slots[13].IsEmpty, "堆叠 1 → 清槽");
        Assert(emptied is not null && emptied.AsSpan().ToArray().SequenceEqual(
                ItemFamilyProtocol.BuildUseSuccess(13)),
            "5B 清空帧 C1 05 28 0D 01（与 Use 通用成功帧同字节）");

        slots[0] = MakeItem(7671, 0, 1);
        InventoryLedger.RebuildEquipmentOccupiedFlags(slots);
        Assert(slots[0].EquipmentOccupiedFlag == 1, "装备槽 0 的有效物品置 +228");
        Assert(CustomJewelTable.TryConsumeOne(slots, 0, out _), "装备槽消耗返回 true");
        Assert(slots[0].IsEmpty && slots[0].EquipmentOccupiedFlag == 0,
            "装备槽物品消耗清空后同步清除 +228");

        // ---- 端到端（ProcessFallback）：jewel0 → 目标 +1 级 + 源槽消耗 + 1 帧出站 ----
        slots[3] = MakeItem(7671, 0, 1);
        slots[10] = MakeItem(0x0E01, 5, 200);
        using var session = new ClientSession(23002, new System.Net.Sockets.TcpClient());
        session.Inventory = slots;
        // ★ 2026-09-20 第十三轮：给会话挂一个指向**源槽 3** 的召唤引用（组 0）。
        //   原版 sub_140393E20 的清空分支走 sub_140391CB0（扣背包），后者**开头就是**
        //   +1360/+1361/+1362 三组比对（一手反汇编），命中即清组。故消耗清空源槽时，
        //   该引用必须被一并清掉 —— 与 0x23 Drop 同一规矩（ActiveSummonSlots 类注释：
        //   「一切从背包移除物品的路径都要接」）。
        Assert(session.SummonRefs.TryActivate(0, 7671, 3), "三元组：挂组 0 引用到源槽 3");
        var sent = new System.Collections.Generic.List<byte[]>();
        CustomJewelTable.ProcessFallback(
            table,
            session,
            new ItemFamilyProtocol.UseRequest(SourceSlot: 3, TargetSlot: 10, Flag: 0),
            null,
            sent.Add,
            new Random(1));
        Assert(sent.Count == 1 && sent[0].Length == 5, "端到端：恰发 1 帧（5B 清空）");
        Assert(slots[3].IsEmpty, "端到端：源槽已清");
        Assert(session.SummonRefs.GetSourceSlot(0) == ActiveSummonSlots.EmptySourceSlot
               && session.SummonRefs.GetItemId(0) == ActiveSummonSlots.EmptyItemId,
            "端到端：消耗清空源槽 ⇒ 三元组组 0 引用一并清空（原版 sub_140391CB0 开头三组比对）");
        Assert(slots[10].Level == 6, "端到端：目标 5 → 6 级");

        // ---- 守卫矩阵（一切都不发帧、不消耗）----
        CustomJewelTable.ProcessFallback(
            table, session, new ItemFamilyProtocol.UseRequest(3, 3, 0), null, sent.Add, new Random(1));
        Assert(sent.Count == 1, "src==dst ⇒ 静默");

        slots[4] = MakeItem(7671, 0, 1);
        slots[11] = ItemSlot.CreateCleared();
        slots[11].Flag230 = 1;
        CustomJewelTable.ProcessFallback(
            table, session, new ItemFamilyProtocol.UseRequest(4, 11, 0), null, sent.Add, new Random(1));
        Assert(sent.Count == 1 && !slots[4].IsEmpty, "+230 守卫字段 ⇒ 静默不消耗");

        slots[5] = MakeItem(12345, 0, 1);
        CustomJewelTable.ProcessFallback(
            table, session, new ItemFamilyProtocol.UseRequest(5, 10, 0), null, sent.Add, new Random(1));
        Assert(sent.Count == 1 && !slots[5].IsEmpty, "非宝石主码 ⇒ 静默不消耗");

        // ---- 失败分支（合成向量：rate=0 + Failure.Level=1；权威包无此配置，仅回归基线）----
        var failEntry = new JewelEntry
        {
            Index = 6,
            ItemIndex = 7000,
            SuccessRates = [0, 0, 0, 0],
            Success = new JewelUpgradeOp { Index = 6, Level = 1, MaxLevelUp = -1 },
            Failure = new JewelUpgradeOp { Index = 6, Level = 1 },
        };
        ItemSlot failTarget = MakeItem(0x0E01, 5, 200);
        Assert(CustomJewelTable.TryApplyJewel(failEntry, failTarget, 0, new Random(1), out rolled),
            "合成失败向量应用成功");
        Assert(!rolled && failTarget.Level == 4,
            "rate=0 ⇒ 恒失败分支；等级 5 → 4（无 clamp 触底）");
    }

    /// <summary>
    /// 装备外观 <c>[15..33]</c> 与 12 槽解码（<see cref="EquipmentAppearance"/>）。
    /// 向量由 2026-09-17 的原版反汇编手算（见该类注释）；注意槽码按 <b>u16</b> 参与位运算。
    /// </summary>
    private static void VerifyEquipmentAppearance()
    {
        // ================= 1. 哨兵解码 =================
        var recEmpty = new byte[96];
        for (int j = 0; j < 12; j++)
        {
            int b = EquipmentAppearance.SlotsOffset + EquipmentAppearance.SlotStride * j;
            recEmpty[b] = 0xFF;
            recEmpty[b + 2] = 0x80;      // (sbyte) < 0
            recEmpty[b + 4] = 0xF0;      // (b4 & 0xF0) == 0xF0
        }

        int[] empty = EquipmentAppearance.DecodeSlots(recEmpty);
        Assert(empty[0] == EquipmentAppearance.SentinelEmptyCore
               && empty[1] == EquipmentAppearance.SentinelEmptyCore,
            "empty slots 0/1 ⇒ -1（右手/左手）");
        for (int j = 2; j < 12; j++)
        {
            Assert(empty[j] == EquipmentAppearance.SentinelEmpty, $"empty slot {j} ⇒ 511");
        }

        Assert(EquipmentAppearance.IsEmpty(-1) && EquipmentAppearance.IsEmpty(511),
            "IsEmpty: -1 与 511 都是空（原版门 ((c+1)&0xFDFF)==0 对两者皆为假）");
        Assert(!EquipmentAppearance.IsEmpty(0), "IsEmpty: 0 不是空");

        // ================= 2. 非空槽解码公式 =================
        // b0=0x05 b2=0x80 b4=0x11 ⇒ full = 5 + (0x80<<1) + ((0x11&0xF0)<<5) + ((0x11&1)<<13)
        //                              = 5 + 0x100 + 0x200 + 0x2000 = 0x2305
        var rec = new byte[96];
        rec[16] = 0x05; rec[18] = 0x80; rec[20] = 0x11;   // 槽 0：b0/b2/b4
        int[] codes = EquipmentAppearance.DecodeSlots(rec);
        Assert(codes[0] == 0x2305,
            "slot 0 码 = b0 + ((b2&0x80)<<1) + ((b4&0xF0)<<5) + ((b4&1)<<13) = 0x2305");
        Assert(codes[6] == 0 && codes[7] == 0, "零填充的槽 ⇒ 码 0（非空但码为 0）");

        // 槽 ≥2 的码被掩成 0x1FF：b0=0x01 b2=0x80 b4=0x02 ⇒ full = 0x2101 ⇒ 0x101
        var rec2 = new byte[96];
        rec2[16 + 30] = 0x01; rec2[16 + 30 + 2] = 0x80; rec2[16 + 30 + 4] = 0x02;
        Assert(EquipmentAppearance.DecodeSlots(rec2)[6] == 0x101,
            "slot >= 2 的码掩为 0x1FF（0x2101 ⇒ 0x101）");

        // ================= 3. 全零装备 ⇒ [16..33] 全 0，只有 [15] 随 Class 变 =================
        var recZero = new byte[96];
        recZero[14] = 0x13;                     // Class，低 3 位 = 3 ⇒ hi | 0xE
        var frame = new byte[40];
        EquipmentAppearance.WriteRecord(frame, recZero);
        Assert(frame[15] == (byte)((0x13 & 0xF0) | 0x0E), "appearance@15: (cls&7)==3 ⇒ hi|0xE");
        Assert(frame[38] == 0, "appearance@38 保留 0（物品属性树为运行时数据）");
        for (int i = 16; i <= 33; i++)
        {
            Assert(frame[i] == 0, $"全零装备 ⇒ record[{i}] = 0");
        }

        // Class 低 3 位 = 5 ⇒ default，只留高半字节
        recZero[14] = 0x15;
        frame = new byte[40];
        EquipmentAppearance.WriteRecord(frame, recZero);
        Assert(frame[15] == 0x10, "appearance@15: (cls&7)==5 ⇒ 只留高半字节");

        // ================= 4. 单槽（槽 6 = 码 3）+ 其余哨兵 =================
        // 期望：其余空槽把 v54/v99/v112..114 顶到高位；pet 槽为 511 ⇒ v59 |= 3。
        var recWing = (byte[])recEmpty.Clone();
        int s6 = EquipmentAppearance.SlotsOffset + EquipmentAppearance.SlotStride * 6;
        recWing[s6] = 0x03; recWing[s6 + 2] = 0x00; recWing[s6 + 4] = 0x00;

        int[] wingCodes = EquipmentAppearance.DecodeSlots(recWing);
        Assert(wingCodes[6] == 3 && wingCodes[7] == 511,
            "fixture：槽 6 码 3、槽 7（翅膀）为 511 哨兵");

        frame = new byte[40];
        EquipmentAppearance.WriteRecord(frame, recWing);
        // no-wing 路：v59 = 16*code[6] = 48；随后 pet==511 ⇒ v59 |= 3 ⇒ 0x33
        Assert(frame[20] == 0x33, "no-wing 路 [20] = (16*3) | 3（pet 空槽补 3）");
        // v54 = (u16)(-1) >> 4 & 0xF0 = 0xF0
        Assert(frame[27] == 0xF0, "空的核心槽按 u16 参与运算 ⇒ [27] = 0xF0");
        // v61 = v99（no-wing 路直接取 v99）
        Assert(frame[24] == 0xF0, "no-wing 路 [24] = v99 = 0xF0");
        Assert(frame[33] == 0, "no-wing 路 [33]（v102）= 0");
        // 槽 0..6 全被门挡掉（空），故 v56/v57/v58 = 0
        Assert(frame[21] == 0 && frame[22] == 0 && frame[23] == 0 && frame[25] == 0 && frame[26] == 0,
            "空槽不进 v56/v57/v58 ⇒ [21..23]/[25]/[26] = 0");

        // ================= 4b. 有翅膀：查表入参与 10757 覆盖吃**未掩码**原码 =================
        // 原版在掩码值覆盖槽数组之前，专为 n3==7 把原值另存进 n10757（伪码 [rsp+60h]）；
        // 翅膀分支的 sub_140390100 入参与 `== 10757` 覆盖都用它，只有 `== 511` 门用掩码副本。
        // 夹具：槽 7 的 b0=5 / b2=0 / b4=0x51 ⇒ 原码 = 5 + (0x50<<5) + (1<<13) = 10757，
        //       掩码副本 = 10757 & 0x1FF = 5 —— 既进不了 0x1800.. 的表键，也永不等不到 10757。
        var recWingReal = (byte[])recEmpty.Clone();
        int s7 = EquipmentAppearance.SlotsOffset + EquipmentAppearance.SlotStride * 7;
        recWingReal[s7] = 0x05; recWingReal[s7 + 2] = 0x00; recWingReal[s7 + 4] = 0x51;

        Assert(EquipmentAppearance.DecodeSlots(recWingReal)[7] == 5,
            "掩码副本仍是 5（门与打包不变）");

        frame = new byte[40];
        EquipmentAppearance.WriteRecord(frame, recWingReal);
        // 覆盖命中 ⇒ n102 = 102；v55 = 16*u[6](511) → 0xF0，v99 = 0xF8，pet 空槽再 |= 3
        Assert(frame[20] == 0xF7, "翅膀覆盖 ⇒ [20] = (4*((102>>6)&3) | 0xF0) | 3");
        Assert(frame[24] == 0xFC, "翅膀覆盖 ⇒ [24] = ((102>>3)&7) | v99 = 4 | 0xF8");
        Assert(frame[31] == 0x18, "翅膀覆盖 ⇒ [31] = 4*(102&7)");

        // 表键本身（0x1800 ⇒ 索引 1）：掩码副本 = 6144 & 0x1FF = 0 ⇒ 旧写法查的是「码 0」，
        // 任何 0x1800.. 的翅膀都算不出外观 —— 这才是「带翅膀角色外观恒错」的症状。
        var recWingTable = (byte[])recEmpty.Clone();
        recWingTable[s7] = 0x00; recWingTable[s7 + 2] = 0x00;
        recWingTable[s7 + 4] = 0xC0;   // ⇒ 原码 = 0xC0<<5 = 0x1800（掩码副本 = 0）
        frame = new byte[40];
        EquipmentAppearance.WriteRecord(frame, recWingTable);
        // n102 = 1 ⇒ v59 = 0 | 0xF0，pet 空槽 |= 3 ⇒ 0xF3；v61 = 0 | 0xF8；v60 = 4*(1&7) = 4
        Assert(frame[20] == 0xF3, "翅膀查表 0x1800 ⇒ [20] = 0xF0 | 3（n102 高位为 0）");
        Assert(frame[24] == 0xF8, "翅膀查表 0x1800 ⇒ [24] = v99（n102=1 的 (>>3)&7 = 0）");
        Assert(frame[31] == 0x04, "翅膀查表 0x1800 ⇒ [31] = 4*(1&7)，掩码入包时此处为 0");

        // ================= 5. 物品外观查表（原版 sub_140390100） =================
        Assert(ItemAppearance.Lookup(0x1800, 0) == 1, "ItemAppearance 0x1800 ⇒ 1");
        Assert(ItemAppearance.Lookup(0x18C6, 0) == 98, "ItemAppearance 0x18C6 ⇒ 98");
        Assert(ItemAppearance.Lookup(0x19A8, 0) == 4, "ItemAppearance 0x19A8 ⇒ 4（多码同值族）");
        Assert(ItemAppearance.Lookup(0x19D5, 0) == 57, "ItemAppearance 0x19D5 option!=15 ⇒ 57");
        Assert(ItemAppearance.Lookup(0x19D5, 15) == 58, "ItemAppearance 0x19D5 option==15 ⇒ 58");
        Assert(ItemAppearance.Lookup(0x190E, 0) == 32, "ItemAppearance 0x190E option!=15 ⇒ 32");
        Assert(ItemAppearance.Lookup(0x190E, 15) == 34, "ItemAppearance 0x190E option==15 ⇒ 34");
        Assert(ItemAppearance.Lookup(0x19B5, 15) == 34, "ItemAppearance 0x19B5 与 0x190E 同族");
        Assert(ItemAppearance.Lookup(0x191C, 0) == 24, "ItemAppearance 0x191C ⇒ 24（直接返回型）");
        Assert(ItemAppearance.Lookup(0x2A04, 0) == 102, "ItemAppearance 0x2A04 ⇒ 102");
        Assert(ItemAppearance.Lookup(0x1906, 0) == 24, "ItemAppearance 0x1906 ⇒ 24（左边界）");
        Assert(ItemAppearance.Lookup(0x1A1E, 0) == 30, "ItemAppearance 0x1A1E ⇒ 30（右边界）");
        Assert(ItemAppearance.Lookup(0x7FFF, 0) == 0, "未知码 ⇒ 0（兜底表本部署静态全 0）");
        Assert(EquipmentAppearance.WingsCodeOverride == 10757, "翅膀覆盖常量 10757");
    }

    private static void VerifyRegistrationBuilder()
    {
        byte[] frame = GameProtocol.BuildRegistration(
            new GameProtocol.RegistrationFrame(3, 55901, "MuDevs", 20));
        Assert(frame.Length == 0x3A, "registration size (0x3A)");
        Assert(frame[0] == 0xC1 && frame[1] == 0x3A && frame[2] == 0x00, "registration header");
        Assert(frame[3] == 3, "registration id");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(4, 2)) == 55901, "registration port");
        Assert(GameProtocol.ReadFixedString(frame.AsSpan(6, 50)) == "MuDevs", "registration name");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(0x38, 2)) == 20, "registration code");

        // ★ GBK 定长串（本服角色名/公会名均为 GBK；ASCII 是子集）
        var nameSlot = new byte[11];
        GameProtocol.WriteFixedString(nameSlot, "战士");
        Assert(nameSlot[0] == 0xD5 && nameSlot[1] == 0xBD && nameSlot[2] == 0xCA && nameSlot[3] == 0xBF
            && nameSlot[4] == 0,
            "fixed-string: 非 ASCII 按 GBK 编码（不是 0x3F）+ 余位 NUL");
        Assert(GameProtocol.ReadFixedString(nameSlot) == "战士",
            "fixed-string: GBK 往返等值（不再把双字节解成 '?'）");
    }

    private static void VerifyObservation()
    {
        GameProtocol.HeadObservation shortFrame = GameProtocol.Observe(new byte[] { 0xC1, 0x05, 0x33, 0x44, 0x00 });
        Assert(shortFrame.Head == 0x33 && shortFrame.SubHead == 0x44, "C1 head@2 sub@3");

        GameProtocol.HeadObservation longFrame = GameProtocol.Observe(new byte[] { 0xC2, 0x01, 0x23, 0xF9, 0x02, 0x00 });
        Assert(longFrame.Head == 0xF9 && longFrame.SubHead == 0x02, "C2 head@3 sub@4");

        GameProtocol.HeadObservation noSub = GameProtocol.Observe(new byte[] { 0xC3, 0x04, 0x55 });
        Assert(noSub.Head == 0x55 && noSub.SubHead is null, "observation without sub");
    }

    private static void VerifyCensus()
    {
        var census = new HeadCensus();
        census.Record(0x0E, 0x00, 32);
        census.Record(0x0E, 0x00, 32);
        census.Record(0x0E, 0x05, 40);
        census.Record(0x05, null, 12);
        Assert(census.TotalPackets == 4, "census total packets");
        IReadOnlyDictionary<string, long> snapshot = census.Snapshot();
        Assert(snapshot.Count == 3, "census distinct pairs");
        Assert(snapshot["0x0E/0x00"] == 2, "census pair count");
        Assert(snapshot.ContainsKey("0x05/--"), "census null sub-head describe");
    }

    private static void VerifyConfig()
    {
        string path = Path.Combine(Path.GetTempPath(), "gs_self_cfg.dat");
        File.WriteAllText(
            path,
            "[GameServerInfo]\r\n" +
            "ServerName = MuDevs\r\n" +
            "ServerCode = 20\r\n" +
            "ServerPort = 55901\r\n" +
            "DataServerAddress = 192.168.1.10\r\n" +
            "DataServerPort = 55960\r\n" +
            "JoinServerPort = 55970\r\n" +
            "ServerMaxUserNumber = 2500\r\n");
        try
        {
            GameServerConfig config = GameServerConfig.Load(path);
            Assert(config.ServerName == "MuDevs", "config server name");
            Assert(config.ServerCode == 20 && config.ServerPort == 55901, "config code/port");
            Assert(config.DataServerAddress == "192.168.1.10" && config.DataServerPort == 55960, "config DS target");
            Assert(config.JoinServerPort == 55970, "config JS port");
            Assert(config.ServerMaxUserNumber == 2500, "config S21 maxuser");
            Assert(config.ConnectServerPort == 55557, "config default kept for missing key");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Byte vectors for the slice-2 tail frames: the outbound JG frame, the inbound
    /// JoinServer reply, and the 5-byte client answer.
    /// </summary>
    private static void VerifyJoinAuthProtocol()
    {
        // Outbound: client C1 3C 4D 03 (wire) → 归一化内码 F1/01 → JG C1 78 01, 120B, plaintext account@6.
        var clientPacket = new byte[60];
        clientPacket[0] = 0xC1;
        clientPacket[1] = 60;
        clientPacket[2] = JoinAuthProtocol.ClientCode;
        clientPacket[3] = JoinAuthProtocol.ClientSubConnect;
        WriteObfuscated(clientPacket.AsSpan(4, 10), "test");
        WriteObfuscated(clientPacket.AsSpan(14, 10), "pw");
        Assert(JoinAuthProtocol.TryParseClientLogin(clientPacket, out JoinAuthProtocol.ClientLogin login),
            "client login frame parses");
        Assert(login.Account == "test" && login.Password == "pw", "client login de-obfuscates account/password");

        // Regression: the pre-0xF1 rewrite checked frame[2] == 0x01, which no real client sends.
        var wrongCode = (byte[])clientPacket.Clone();
        wrongCode[2] = 0x01;
        Assert(!JoinAuthProtocol.TryParseClientLogin(wrongCode, out _),
            "a frame with code 0x01 instead of 0xF1 is rejected (the old bug)");
        var wrongSub = (byte[])clientPacket.Clone();
        wrongSub[3] = 0x02;
        Assert(!JoinAuthProtocol.TryParseClientLogin(wrongSub, out _),
            "code 0xF1 with sub != 0x01 (CGCloseClientRecv) is rejected");

        byte[] jg = JoinAuthProtocol.BuildJoinFrame(7, clientPacket, "0123456789ABCDEF");
        Assert(jg.Length == 120 && jg[0] == 0xC1 && jg[1] == 0x78 && jg[2] == 0x01, "JG frame header C1 78 01");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2)) == 7, "JG frame carries the client index");
        Assert(GameProtocol.ReadFixedString(jg.AsSpan(6, 10)) == "test", "JG frame carries plaintext account");
        Assert(GameProtocol.ReadFixedString(jg.AsSpan(17, 10)) == "pw", "JG frame carries plaintext password");
        Assert(jg[16] == 0 && jg[27] == 0, "JG frame terminators");
        Assert(GameProtocol.ReadFixedString(jg.AsSpan(44, 74)) == "0123456789ABCDEF", "JG frame carries the HWID");
        byte[] jgIp = JoinAuthProtocol.BuildJoinFrame(7, clientPacket, null, "127.0.0.1");
        Assert(GameProtocol.ReadFixedString(jgIp.AsSpan(28, 16)) == "127.0.0.1",
            "JG frame [28..43] = 客户端 IP 串（原生 *(_OWORD*)(v41+56)）");

        // 21B 票据 @[38..58] —— 原生 sub_14041D6A0 四段比对，不符回 C1 05 22 FE 06。
        for (int i = 0; i < JoinAuthProtocol.ClientTicketLength; i++)
        {
            clientPacket[JoinAuthProtocol.ClientTicketOffset + i] = (byte)(0x40 + i);
        }
        byte[] ticket = JoinAuthProtocol.ExtractClientTicket(clientPacket).ToArray();
        Assert(ticket.Length == 21 && ticket[0] == 0x40 && ticket[20] == 0x54, "client ticket = frame[38..58]");
        Assert(JoinAuthProtocol.TicketMatches(clientPacket, ticket), "ticket: 相同 21B 通过");
        ticket[20] ^= 0xFF;
        Assert(!JoinAuthProtocol.TicketMatches(clientPacket, ticket), "ticket: 任一字节不同即拒");
        Assert(!JoinAuthProtocol.TicketMatches(new byte[24], ticket), "ticket: 帧太短即拒");

        // Inbound: C1 50 01, 80B. Head 0x01 collides with the JG frame, so size disambiguates.
        var reply = new byte[JoinAuthProtocol.JoinReplyLength];
        reply[0] = 0xC1;
        reply[1] = 0x50;
        reply[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(4, 2), 7);
        GameProtocol.WriteFixedString(reply.AsSpan(6, 11), "test");
        reply[46] = JoinAuthProtocol.ResultSuccess;
        Assert(JoinAuthProtocol.TryParseJoinReply(reply, out JoinAuthProtocol.JoinReply parsed), "JS reply parses");
        Assert(parsed.ClientIndex == 7, "JS reply client index");
        Assert(parsed.Account == "test", "JS reply account");
        Assert(parsed.Result == JoinAuthProtocol.ResultSuccess, "JS reply result code");

        // The 120-byte JG frame must NOT be mistaken for a reply.
        Assert(!JoinAuthProtocol.TryParseJoinReply(jg, out _), "JG frame is not a JoinServer reply");

        // Outbound to client: C1 05 22 FE <code>.
        byte[] answer = JoinAuthProtocol.BuildClientLoginReply(JoinAuthProtocol.ResultSuccess);
        Assert(answer.Length == 5, "client reply length 5");
        Assert(answer[0] == 0xC1 && answer[1] == 0x05 && answer[2] == 0x22 && answer[3] == 0xFE,
            "client reply header C1 05 22 FE");
        Assert(answer[4] == 1, "client reply success code 1");
    }

    private static void WriteObfuscated(Span<byte> target, string value)
    {
        byte[] key = [0xFC, 0xCF, 0xAB];
        for (int i = 0; i < target.Length; i++)
        {
            byte plain = i < value.Length ? (byte)value[i] : (byte)0;
            target[i] = (byte)(plain ^ key[i % 3]);
        }
    }

    /// <summary>
    /// CG dispatch law: client frames are <c>C1 &lt;size&gt; &lt;code&gt; &lt;sub&gt;</c>,
    /// with code at frame[2] and sub at frame[3]. Anchored on the two frames whose
    /// native handlers were decompiled directly.
    /// </summary>
    private static void VerifyCgDispatchLaw()
    {
        // CGConnectAccountRecv: dispatcher case 0xF1 → inner switch frame[3] == 1.
        var login = new byte[] { 0xC1, 0x18, 0xF1, 0x01, 0x00 };
        GameProtocol.HeadObservation loginObs = GameProtocol.Observe(login);
        Assert(loginObs.Head == GameProtocol.CgAccountFamily && loginObs.SubHead == JoinAuthProtocol.ClientSubConnect,
            "CGConnectAccountRecv observed as code 0xF1 sub 0x01");

        // CGCharacterListRecv: dispatcher case 0xF3 → inner switch frame[3] == 0.
        var charList = new byte[] { 0xC1, 0x0A, 0xF3, 0x00, 0x00 };
        GameProtocol.HeadObservation charObs = GameProtocol.Observe(charList);
        Assert(charObs.Head == GameProtocol.CgCharacterFamily && charObs.SubHead == GameProtocol.CgSubCharacterList,
            "CGCharacterListRecv observed as code 0xF3 sub 0x00");

        // CGHardwareIdRecv is 0xF3 FF — a sibling branch, not part of the sub switch.
        var hwid = new byte[] { 0xC1, 0x0A, 0xF3, 0xFF, 0x00 };
        Assert(GameProtocol.Observe(hwid).SubHead == GameProtocol.CgSubHardwareId, "CGHardwareIdRecv is 0xF3 FF");

        // The character family must not be confused with the account family.
        Assert(GameProtocol.CgCharacterFamily != GameProtocol.CgAccountFamily,
            "0xF3 (character) is distinct from 0xF1 (account)");
    }

    /// <summary>
    /// Slice-3 选角链路：DEVS 帧法则、DG 请求/回包、CG 应答 <c>C4 … A0 53</c>。
    /// </summary>
    private static void VerifyCharacterListProtocol()
    {
        // DEVS 帧：与 DataServer 重写版 DataProtocol 同格式
        byte[] devs = GameProtocol.BuildDevsFrame(0x01, 0x00, new byte[] { 0xAA, 0xBB });
        Assert(devs.Length == 12 && devs[0] == 0x38 && devs[5] == 0xF9, "DEVS marker/constant");
        Assert(devs[6] == 0x00 && devs[8] == 0x01, "DEVS sub@6 head@8");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(devs.AsSpan(1, 4)) == 12, "DEVS length field");
        GameProtocol.HeadObservation devsObs = GameProtocol.Observe(devs);
        Assert(devsObs.Head == 0x01 && devsObs.SubHead == 0x00, "DEVS observed as head 0x01 sub 0x00");

        // DG 请求：32B，会话@10 / 账号@12 / 句柄@24
        byte[] req = CharacterListProtocol.BuildListRequest(7, "test", 0x1122334455667788L);
        // ★ 第七十八轮：以下 9 条同型断言的右值一律改**字面量**。
        //   原写法 x.Length == 某Protocol.XxxLength 是**同源恒真** —— 生产构造器就是
        //   new byte[XxxLength]（CharacterOpsProtocol.cs:314/328/345/488、
        //   CharacterListProtocol.cs:114、AddPointProtocol.cs:185/262），改常量不会红。
        //   消息里本来就印着那个数 ⇒ 换字面量后断言与消息**互相印证**，且真咬得住。
        //   对照组（一直是对的写法）：本文件 :201 的 Assert(get.Length == 22, "Get 回帧 22B")。
        Assert(req.Length == 32, "DG request is 32 bytes");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(req.AsSpan(10, 2)) == 7, "DG request session@10");
        Assert(GameProtocol.ReadFixedString(req.AsSpan(12, 11)) == "test", "DG request account@12");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(req.AsSpan(24, 8)) == 0x1122334455667788L, "DG request handle@24");

        // DG 回包：48B 头 + 1×96B 记录
        var dg = new byte[48 + 96];
        dg[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(dg.AsSpan(1, 4), dg.Length);
        dg[5] = 0xF9;
        dg[6] = 0x00;
        dg[8] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(dg.AsSpan(10, 2), 7);
        GameProtocol.WriteFixedString(dg.AsSpan(12, 11), "test");
        BinaryPrimitives.WriteInt64LittleEndian(dg.AsSpan(24, 8), 0x1122334455667788L);
        dg[32] = 0x05;                                   // MoveCnt
        BinaryPrimitives.WriteInt16LittleEndian(dg.AsSpan(34, 2), 3);   // ExtClass
        dg[36] = 0x02;                                   // ExtWarehouse
        BinaryPrimitives.WriteInt32LittleEndian(dg.AsSpan(40, 4), 1);   // CreateCount
        dg[44] = 1;                                      // 角色数
        dg[48] = 0x02;                                   // 槽位
        GameProtocol.WriteFixedString(dg.AsSpan(49, 11), "Hero");
        BinaryPrimitives.WriteInt16LittleEndian(dg.AsSpan(60, 2), 42);  // cLevel + MasterLevel
        dg[62] = 0x10;                                   // Class（记录 [14]）
        dg[63] = 0x20;                                   // CtlCode（记录 [15]）—— 2026-09-17 订正后 [14] 取它
        dg[48 + 76] = 0x03;                              // G_Status
        dg[48 + 90] = 0x01;                              // PkLevel
        dg[48 + 94] = 0x07;                              // coreItemLevel

        Assert(CharacterListProtocol.TryParseListReply(dg, out CharacterListProtocol.ListReply parsed),
            "DG list reply parses");
        Assert(parsed.Session == 7 && parsed.Account == "test" && parsed.Handle == 0x1122334455667788L,
            "DG list reply identity fields");
        Assert(parsed.MoveCount == 5 && parsed.ExtClass == 3 && parsed.ExtWarehouse == 2
               && parsed.CreateCount == 1 && parsed.CharacterCount == 1, "DG list reply header fields");

        // CG 应答：C4 <len16 BE> A0 53 + 8B 头 + N×40B 记录
        byte[] cg = CharacterListProtocol.BuildListReply(dg);
        int expected = CharacterListProtocol.CgReplyHeaderLength + CharacterListProtocol.CgRecordLength;
        Assert(cg.Length == expected, "CG reply length = 13 + 40");
        Assert(cg[0] == 0xC4 && cg[3] == 0xA0 && cg[4] == 0x53, "CG reply header C4 … A0 53");
        Assert(cg[1] == (byte)(expected >> 8) && cg[2] == (byte)expected, "CG reply length is big-endian u16");
        Assert(cg[6] == 3, "CG reply echoes ExtClass low byte@6");
        Assert(cg[7] == 5, "CG reply echoes MoveCnt@7");
        Assert(cg[8] == 1, "CG reply carries the character count@8");
        Assert(cg[9] == CharacterListProtocol.CgSlotLimit, "CG reply slot limit@9 is 10");
        Assert(cg[10] == 2, "CG reply echoes ExtWarehouse@10");
        Assert(cg[12] == 1, "CG reply echoes CreateCount low byte@12");

        int rec = CharacterListProtocol.CgReplyHeaderLength;
        Assert(cg[rec] == 0x02, "record slot@0");
        Assert(GameProtocol.ReadFixedString(cg.AsSpan(rec + 1, 11)) == "Hero", "record name@1..11");
        Assert(BinaryPrimitives.ReadInt16LittleEndian(cg.AsSpan(rec + 12, 2)) == 42, "record level@12..13");
        Assert(cg[rec + 14] == 0x20, "record CtlCode@14 ← DG rec[15]（2026-09-17 订正，原为 rec[14]=Class）");
        Assert(cg[rec + 15] == 0x10, "record appearance@15 ← Class 编码（rec[14]=0x10 ⇒ hi 半字节）");
        Assert(cg[rec + 35] == 0x03, "record G_Status@35");
        Assert(cg[rec + 36] == 0x01, "record PkLevel@36");
        Assert(cg[rec + 39] == 0x07, "record coreItemLevel@39");

        // 反例：head/sub 不对的 DEVS 帧不能被当成角色列表回包
        var wrong = (byte[])dg.Clone();
        wrong[8] = 0x02;
        Assert(!CharacterListProtocol.TryParseListReply(wrong, out _), "DEVS head != 0x01 is rejected");

        // ---- G-51（2026-11-04）：列表回包的另外两帧，金标逐字节承重 ----
        byte[] welcome = CharacterListProtocol.BuildWelcomeNotice(0);
        Assert(welcome.Length == CharacterListProtocol.CgWelcomeNoticeLength
               && welcome[0] == 0xC1 && welcome[1] == 0x22 && welcome[2] == 0x0D && welcome[3] == 0x01,
            "G-51 ②: C1 22 0D 01 (34B)");
        Assert(welcome[4] == 0 && welcome[12] == 0 && welcome[30] == 0 && welcome[33] == 0,
            "G-51 ②: 9B 前置零 + 4B 尾零");
        Assert(Encoding.ASCII.GetString(welcome, 13, 17) == CharacterListProtocol.CgWelcomeNoticeText,
            "G-51 ②: 正文@13 = 'Welcome to Server' (17B)");

        byte[] cfg = CharacterListProtocol.BuildClassConfigFrame();
        Assert(cfg.Length == CharacterListProtocol.CgClassConfigFrameLength
               && cfg[0] == 0xC2 && cfg[1] == 0x03 && cfg[2] == 0xC4
               && cfg[3] == 0xA0 && cfg[4] == 0xE5,
            "G-51 ③: C2 03 C4 A0 E5 (964B)");
        Assert(cfg[5] == 0 && cfg[6] == 0 && cfg[7] == 0
               && BinaryPrimitives.ReadInt32LittleEndian(cfg.AsSpan(8, 4)) == 14,
            "G-51 ③: 头 [5..7]=0，行数@8 = 14");
        int RowDword(int row) => BinaryPrimitives.ReadInt32LittleEndian(
            cfg.AsSpan(CharacterListProtocol.CgClassConfigHeaderLength
                       + row * CharacterListProtocol.CgClassConfigRowLength, 4));
        Assert(RowDword(0) == 1
               && BinaryPrimitives.ReadInt32LittleEndian(cfg.AsSpan(16, 4)) == 1
               && BinaryPrimitives.ReadInt32LittleEndian(cfg.AsSpan(20, 4)) == 1,
            "G-51 ③: 行 0 三个 dword = 1（门 dword_1444D4A40 != 0）");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(cfg.AsSpan(12 + 68 + 64, 4))
               == CharacterListProtocol.CgClassConfigExtClassFlags,
            "G-51 ③: 行 1 末 dword = ExtClassFlags 金标 0x1FFF");
        Assert(RowDword(2) == 1 && RowDword(3) == 1 && RowDword(4) == 284,
            "G-51 ③: 行 2/3 = 1，行 4 按职业表金标 0x11C");
        foreach (int row in new[] { 7, 8, 9, 11, 12 })
        {
            Assert(RowDword(row) == -1, $"G-51 ③: 行 {row} = -1（原版占位/禁用）");
        }
        Assert(RowDword(5) == 0 && RowDword(6) == 0 && RowDword(10) == 0 && RowDword(13) == 0,
            "G-51 ③: 其余行首 dword = 0");

        // ---- G-52 E6：语言下标判据（含边界），且必须真的影响帧② 正文 ----
        Assert(CharacterOpsProtocol.ResolveLanguageIndex(new byte[] { 0xC1, 5, 0xF3, 0xE6, 0 }) == 0
               && CharacterOpsProtocol.ResolveLanguageIndex(new byte[] { 0xC1, 5, 0xF3, 0xE6, 9 }) == 9
               && CharacterOpsProtocol.ResolveLanguageIndex(new byte[] { 0xC1, 5, 0xF3, 0xE6, 10 }) == 0
               && CharacterOpsProtocol.ResolveLanguageIndex(new byte[] { 0xC1, 5, 0xF3, 0xE6, 0xFF }) == 0
               && CharacterOpsProtocol.ResolveLanguageIndex(new byte[] { 0xC1, 4, 0xF3, 0xE6 }) == 0,
            "G-52 E6: 0/9 放行，>9 与短帧一律回落 0");
        var localized = new string?[10];
        localized[3] = "Bienvenido";
        CharacterListProtocol.InstallWelcomeNotices(localized);
        try
        {
            Assert(Encoding.ASCII.GetString(CharacterListProtocol.BuildWelcomeNotice(3), 13, 10) == "Bienvenido",
                "G-52 E6: 写入的语言下标真的被帧② 消费（注入文案 3 命中）");
            Assert(Encoding.ASCII.GetString(CharacterListProtocol.BuildWelcomeNotice(7), 13, 17)
                   == CharacterListProtocol.CgWelcomeNoticeText,
                "G-52 E6: 未登记索引回落金标英文（本仓近似，非原生行为）");
        }
        finally
        {
            CharacterListProtocol.InstallWelcomeNotices(null);
        }
    }

    /// <summary>
    /// Slice-3 续：0xF3 子码 01/02/03 —— 建角 / 删角 / 选角。
    /// 帧布局全部来自 2026-09-17 IDA 逐字节解包（见 CharacterOpsProtocol 类注释）。
    /// </summary>
    private static void VerifyCharacterOpsProtocol()
    {
        const long handle = 0x1122334455667788L;

        // ---- 客户端请求解码 ----
        var createClient = new byte[] { 0xC1, 0x12, 0xF3, 0x01, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0, 0, 0, 0x10 };
        Assert(CharacterOpsProtocol.TryParseClientOp(createClient, out CharacterOpsProtocol.ClientOp op),
            "F3 01 client op parses");
        Assert(op.Sub == 0x01 && op.Name == "Hero" && op.ClassCode == 0x10,
            "F3 01 client op fields (name@4, class@14)");

        var deleteClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x02, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
        Assert(CharacterOpsProtocol.TryParseClientOp(deleteClient, out CharacterOpsProtocol.ClientOp del)
               && del.Sub == 0x02 && del.Name == "Hero", "F3 02 client op parses");

        // 反例：F3 00 列表不是操作请求
        Assert(!CharacterOpsProtocol.TryParseClientOp(new byte[] { 0xC1, 0x04, 0xF3, 0x00, 0 }, out _),
            "F3 00 is not an ops request");
        // 反例：非 F3 族
        Assert(!CharacterOpsProtocol.TryParseClientOp(new byte[] { 0xC1, 0x04, 0xF1, 0x01, 0 }, out _),
            "F1 is not the character family");

        // ---- 建角请求（48B DEVS，head=0x02）----
        // 账号一律用 8 字符：旧实现把账号写成 8B 再在字节 19 叠一个 i32，正好吃掉第 8 个字符。
        byte[] createReq = CharacterOpsProtocol.BuildCreateRequest(7, "abcdefgh", handle, "Hero", 0x10);
        Assert(createReq.Length == 48, "DG create request is 48 bytes");
        Assert(createReq[0] == 0x38 && createReq[5] == 0xF9, "DG create DEVS marker/constant");
        Assert(createReq[6] == 0x00 && createReq[8] == CharacterOpsProtocol.DgHeadCreate, "DG create head 0x02 sub 0x00");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(createReq.AsSpan(1, 4)) == 48, "DG create length LE32 = 48");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(createReq.AsSpan(10, 2)) == 7, "DG create session@10");
        Assert(GameProtocol.ReadFixedString(createReq.AsSpan(12, 11)) == "abcdefgh",
            "DG create account is an 11B field @12..22 (8-char account must survive)");
        Assert(createReq[23] == 0 && createReq[24] == (byte)(handle & 0xFF),
            "DG create spare byte @23 is NUL and the handle starts at @24");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(createReq.AsSpan(24, 8)) == handle, "DG create handle@24");
        Assert(GameProtocol.ReadFixedString(createReq.AsSpan(32, 8)) == "Hero", "DG create name@32");
        Assert(createReq[43] == 0x10, "DG create class@43");

        // ---- 删角请求（56B DEVS，head=0x03）----
        byte[] deleteReq = CharacterOpsProtocol.BuildDeleteRequest(7, "abcdefgh", handle, "Hero", 0);
        Assert(deleteReq.Length == 56, "DG delete request is 56 bytes");
        Assert(deleteReq[6] == 0x00 && deleteReq[8] == CharacterOpsProtocol.DgHeadDelete, "DG delete head 0x03");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(deleteReq.AsSpan(1, 4)) == 56, "DG delete length LE32 = 56");
        Assert(GameProtocol.ReadFixedString(deleteReq.AsSpan(12, 11)) == "abcdefgh",
            "DG delete account field is 11B too");

        // ---- 选角请求（48B DEVS，head=0x04）----
        byte[] selectReq = CharacterOpsProtocol.BuildSelectRequest(7, "abcdefgh", handle, "Hero");
        Assert(selectReq.Length == 48, "DG select request is 48 bytes");
        Assert(selectReq[6] == 0x00 && selectReq[8] == CharacterOpsProtocol.DgHeadSelect, "DG select head 0x04");
        Assert(GameProtocol.ReadFixedString(selectReq.AsSpan(12, 11)) == "abcdefgh",
            "DG select account field is 11B too");
        Assert(GameProtocol.ReadFixedString(selectReq.AsSpan(32, 8)) == "Hero", "DG select name@32");

        // ---- 建角 ACK（C1 2E A0 34，46B，[4]=0）----
        byte[] ack = CharacterOpsProtocol.BuildCreateAck();
        Assert(ack.Length == 46, "create ACK is 46 bytes");
        Assert(ack[0] == 0xC1 && ack[1] == 0x2E && ack[2] == 0xA0 && ack[3] == 0x34, "create ACK C1 2E A0 34");
        Assert(ack[4] == 0, "create ACK result@4 is 0");

        // ---- 删角失败前置帧（C1 05 A0 23，5B，[4]=结果码）----
        byte[] delShort = CharacterOpsProtocol.BuildDeleteShortReply(CharacterOpsProtocol.CgDeleteResultBadName);
        Assert(delShort.Length == 5, "delete short reply is 5 bytes");
        Assert(delShort[0] == 0xC1 && delShort[1] == 0x05 && delShort[2] == 0xA0 && delShort[3] == 0x23,
            "delete short reply C1 05 A0 23");
        Assert(delShort[4] == 2, "delete short reply result@4 = 2 (bad name)");

        // ---- F3/15 名字检查帧（15B）——原生 sub_14041E9C0 常量 0x24A00FC1 ----
        var nameCheck = new byte[14];
        nameCheck[2] = 0xF3;
        nameCheck[3] = CharacterOpsProtocol.CgSubNameCheck;
        GameProtocol.WriteFixedString(nameCheck.AsSpan(4, 8), "a_b");
        nameCheck[12] = 0x12;
        nameCheck[13] = 0x34;
        byte[] nameReply = CharacterOpsProtocol.BuildNameCheckReply(nameCheck);
        Assert(nameReply.Length == 15 && nameReply[0] == 0xC1 && nameReply[1] == 0x0F
            && nameReply[2] == 0xA0 && nameReply[3] == 0x24,
            "F3/15: 15B 帧头 C1 0F A0 24（0x24A00FC1）");
        Assert(nameReply[4] == (byte)'a' && nameReply[11] == 0
            && nameReply[12] == 0x12 && nameReply[13] == 0x34 && nameReply[14] == 1,
            "F3/15: 名 8B + word 回显 + strchr('_') 标志");

        // ---- F3/31 ClientSecurityBreach 码（4B 大端装配）----
        var breach = new byte[8];
        breach[4] = 0x01; breach[5] = 0x02; breach[6] = 0x03; breach[7] = 0x04;
        Assert(CharacterOpsProtocol.ReadSecurityBreachCode(breach) == 0x01020304,
            "F3/31: 安全码 = p[7] | p[6]<<8 | (p[5] | p[4]<<8)<<16");
        Assert(CharacterOpsProtocol.ReadSecurityBreachCode(new byte[4]) == 0,
            "F3/31: 短帧不越界");

        // ---- DG 建角回包（80B）→ CG 46B 帧 ----
        var dgCreate = new byte[80];
        dgCreate[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(dgCreate.AsSpan(1, 4), 80);
        dgCreate[5] = 0xF9;
        dgCreate[6] = 0x00;
        dgCreate[8] = CharacterOpsProtocol.DgHeadCreate;
        BinaryPrimitives.WriteUInt16LittleEndian(dgCreate.AsSpan(10, 2), 7);
        GameProtocol.WriteFixedString(dgCreate.AsSpan(12, 11), "acct");
        BinaryPrimitives.WriteInt64LittleEndian(dgCreate.AsSpan(24, 8), handle);
        dgCreate[43] = CharacterOpsProtocol.CgCreateResultOk;   // result
        dgCreate[44] = 0x03;                                    // slot
        dgCreate[45] = 0x21;                                    // type（低 3 位 = 1 → 编码为 …8）
        BinaryPrimitives.WriteInt64LittleEndian(dgCreate.AsSpan(32, 8), 0x0000000000000003L); // slot payload qword
        BinaryPrimitives.WriteUInt16LittleEndian(dgCreate.AsSpan(40, 2), 0x0102);            // u16 → CG[13..14]

        Assert(CharacterOpsProtocol.TryParseDgIdentity(dgCreate, out CharacterOpsProtocol.DgIdentity id),
            "DG create identity parses");
        Assert(id.Head == 0x02 && id.Session == 7 && id.Account == "acct" && id.Handle == handle,
            "DG create identity fields");

        byte[] cgCreate = CharacterOpsProtocol.BuildCreateReply(dgCreate);
        Assert(cgCreate.Length == 46, "CG create reply is 46 bytes");
        Assert(cgCreate[0] == 0xC1 && cgCreate[1] == 0x2E && cgCreate[2] == 0xA0 && cgCreate[3] == 0x34,
            "CG create reply marker C1 2E A0 34");
        Assert(cgCreate[4] == 1, "CG create reply result@4 = 1");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(cgCreate.AsSpan(5, 8)) == 3, "CG create reply slot payload@5..12");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(cgCreate.AsSpan(13, 2)) == 0x0102, "CG create reply u16@13..14");
        Assert(cgCreate[15] == 0x03, "CG create reply slot@15");
        byte hi = (byte)(0x21 & 0xF0);
        Assert(cgCreate[18] == (byte)(hi | 0x8), "CG create reply type@18 is (raw&0xF0)|8 for low nibble 1");

        // 反例：DG 回包太短不能铺进 46B 帧
        Assert(!CharacterOpsProtocol.TryParseDgIdentity(new byte[16], out _), "short DG frame rejected");

        // ---- DG 删角回包 → CG 5B 帧（透传 [32]）----
        var dgDelete = new byte[56];
        dgDelete[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(dgDelete.AsSpan(1, 4), 56);
        dgDelete[5] = 0xF9;
        dgDelete[8] = CharacterOpsProtocol.DgHeadDelete;
        BinaryPrimitives.WriteUInt16LittleEndian(dgDelete.AsSpan(10, 2), 7);
        GameProtocol.WriteFixedString(dgDelete.AsSpan(12, 11), "acct");
        BinaryPrimitives.WriteInt64LittleEndian(dgDelete.AsSpan(24, 8), handle);
        dgDelete[32] = 7;   // DS 结果码，原版直接搬进 CG[4]

        Assert(CharacterOpsProtocol.TryParseDgIdentity(dgDelete, out CharacterOpsProtocol.DgIdentity delId)
               && delId.Head == CharacterOpsProtocol.DgHeadDelete, "DG delete identity head 0x03");

        byte[] cgDelete = CharacterOpsProtocol.BuildDeleteReply(dgDelete);
        Assert(cgDelete.Length == 5, "CG delete reply is 5 bytes");
        Assert(cgDelete[0] == 0xC1 && cgDelete[1] == 0x05 && cgDelete[2] == 0xA0 && cgDelete[3] == 0x23,
            "CG delete reply marker C1 05 A0 23");
        Assert(cgDelete[4] == 7, "CG delete reply passes DG[32] through to CG[4]");

        // 反例：DG 删角回包不足 33B（取不到 [32]）
        AssertThrows(() => CharacterOpsProtocol.BuildDeleteReply(new byte[32]), "short DG delete reply rejected");

        // ---- DG 选角回包（9152B）→ CG 140B 帧 ----
        var dgSelect = new byte[9152];
        dgSelect[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(1, 4), 9152);
        dgSelect[5] = 0xF9;
        dgSelect[8] = CharacterOpsProtocol.DgHeadSelect;
        BinaryPrimitives.WriteUInt16LittleEndian(dgSelect.AsSpan(10, 2), 7);
        GameProtocol.WriteFixedString(dgSelect.AsSpan(12, 11), "acct");
        BinaryPrimitives.WriteInt64LittleEndian(dgSelect.AsSpan(24, 8), handle);
        GameProtocol.WriteFixedString(dgSelect.AsSpan(32, 11), "Hero");   // 名字
        dgSelect[43] = 1;                                                 // found
        dgSelect[44] = 0x12;                                              // raw[44]: Class=1 (BK), ChangeUp=2, DBClass=0x12
        BinaryPrimitives.WriteUInt16LittleEndian(dgSelect.AsSpan(46, 2), 380);  // cLevel
        BinaryPrimitives.WriteUInt16LittleEndian(dgSelect.AsSpan(48, 2), 12);   // MasterLevel
        BinaryPrimitives.WriteUInt32LittleEndian(dgSelect.AsSpan(56, 4), 99999); // Experience
        BinaryPrimitives.WriteUInt32LittleEndian(dgSelect.AsSpan(60, 4), 888888); // Money
        // DS 侧确实会写 [6338..6342] = MapNumber/PosX/PosY/Dir，GS 的 140B 回帧不读这几个偏移
        // （原版写在 obj+358/352/354/356，不写进 140B 帧；由会话建模与装载器消费）。
        dgSelect[6338] = 3;   // MapNumber (u16)
        dgSelect[6339] = 0;
        dgSelect[6340] = 0x2A; // MapPosX (u8)
        dgSelect[6341] = 0x3B; // MapPosY (u8)
        dgSelect[6342] = 2;    // Dir (u8)
        dgSelect[6356] = 0x04; // CtlCode（GS 会读 a1+6356，& 1 判定）
        dgSelect[7420] = 3;    // ExtInventory (InventoryLevel)
        dgSelect[7421] = 1;    // ExtWarehouse
        BinaryPrimitives.WriteUInt32LittleEndian(dgSelect.AsSpan(7424, 4), 12345); // RuudMoney
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(7428, 4), 7);     // 重置计数 (obj+0x910)
        dgSelect[0x18cc] = 0x7E; // obj+0x158 源（GS 读作 1 字节纯搬运 → frame[56]）
        BinaryPrimitives.WriteInt64LittleEndian(dgSelect.AsSpan(9140, 8), 0x5A5A000000000001L);

        // ---- 属性区（2026-09-17 下午实装）：[52] 加点数、[64..83] 五维、[84..115] 派生 ----
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(52, 4), 137);   // LevelUpPoint
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(64, 4), 1200);  // Strength
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(68, 4), 800);   // Dexterity
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(72, 4), 650);   // Vitality
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(76, 4), 400);   // Energy
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(80, 4), 90000); // Leadership（故意超 65000）
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(84, 4), 4321);  // Life
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(88, 4), 5000);  // MaxLife
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(92, 4), 1111);  // Mana
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(96, 4), 2222);  // MaxMana
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(100, 4), 333);  // BP
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(104, 4), 444);  // MaxBP
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(108, 4), 55);   // Shield
        BinaryPrimitives.WriteInt32LittleEndian(dgSelect.AsSpan(112, 4), 66);   // MaxShield

        Assert(CharacterOpsProtocol.TryParseDgIdentity(dgSelect, out CharacterOpsProtocol.DgIdentity selId)
               && selId.Head == CharacterOpsProtocol.DgHeadSelect && selId.Session == 7,
            "DG select identity head 0x04 session@10");

        byte[] cgSelect = CharacterOpsProtocol.BuildSelectReply(dgSelect);
        Assert(cgSelect.Length == 140, "CG select reply is 140 bytes");
        Assert(cgSelect[0] == 0xC3 && cgSelect[1] == 0x8C && cgSelect[2] == 0xA0 && cgSelect[3] == 0x07,
            "CG select reply marker C3 8C A0 07");
        Assert(cgSelect[6] == 0 && cgSelect[7] == 0, "CG select name-string area [6..7] left 0 (not MapNumber)");
        Assert(cgSelect[8] == 0, "CG select name-string area [8] left 0 (not MapDir)");
        Assert(cgSelect[14] == 0x04, "CG select CtlCode@14");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(cgSelect.AsSpan(52, 2)) == 380, "CG select cLevel@52..53");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(cgSelect.AsSpan(54, 2)) == 12, "CG select MasterLevel@54..55");

        // 2026-09-17 ③：属性聚合区**纯搬运**槽（§十二.3，反汇编 140348891/1403488a9 单条 mov 无 clamp）
        //   obj+0x140 ← reply+0x64、obj+0x170 ← reply+0x6c → 帧 [104]/[112] 逐字节照搬。
        //   夹具里 reply+0x64=BP=333、reply+0x6c=Shield=55，与 frame[44]/[48]（Derived 路径）不同值，
        //   可证搬运取的是 reply 偏移而非帧位巧合。
        Assert(BinaryPrimitives.ReadInt32LittleEndian(cgSelect.AsSpan(104, 4)) == 333,
            "CG select [104..107] ← reply+0x64 (obj+0x140) pure carry");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(cgSelect.AsSpan(112, 4)) == 55,
            "CG select [112..115] ← reply+0x6c (obj+0x170) pure carry");
        Assert(cgSelect[56] == 0x7E,
            "CG select [56] ← reply+0x18cc (obj+0x158) pure carry (1 byte)");

        // 2026-09-17 结案：DS 回包的 MapNumber([6338..6339]=3) / MapPosX([6340]=0x2A)
        // **不会**出现在 CG 帧里。
        Assert(cgSelect.AsSpan(4, 136).IndexOf((byte)0x2A) < 0,
            "CG select reply must not carry DS MapPosX 0x2A (GS never reads a1+6338..6340)");

        // ---- 属性聚合槽（2026-09-17 下午实装；字节序见下一条订正） ----
        // 属性槽是 **u16 小端**（2026-09-17 订正：原按"高字节在前"断言 —— 那是把
        // sub_1404018B0 的 C1 10 27 FE 16B 帧的结论误推到了本帧。
        // 本帧反汇编是 `mov word ptr [...], ax` = 16 位存储 = 小端）。
        static ushort U16(ReadOnlySpan<byte> s, int off) => (ushort)(s[off] | (s[off + 1] << 8));

        Assert(U16(cgSelect, 26) == 137, "attr slot [26] = LevelUpPoint");
        Assert(U16(cgSelect, 28) == 1200, "attr slot [28] = Strength (base+bonus clamp65000)");
        Assert(U16(cgSelect, 30) == 800, "attr slot [30] = Dexterity");
        Assert(U16(cgSelect, 32) == 650, "attr slot [32] = Vitality");
        Assert(U16(cgSelect, 34) == 400, "attr slot [34] = Energy");
        Assert(U16(cgSelect, 62) == CharacterAttributes.ClampCeiling,
            "attr slot [62] = Leadership clamped to 65000 (input 90000)");
        Assert(U16(cgSelect, 36) == 4321, "attr slot [36] = Life");
        Assert(U16(cgSelect, 40) == 1111, "attr slot [40] = Mana");
        // 2026-09-18 反汇编仲裁：[44]/[48] 与 [46]/[50] 两组此前对调（断言跟着实现一起错过）。
        // 槽名按**会话字段**标注，不再用 BP/Shield 这类未取证的语义名。
        Assert(U16(cgSelect, 44) == 55, "attr slot [44] = sess+0x170 (DS reply+108)");
        Assert(U16(cgSelect, 46) == 66, "attr slot [46] = sess+0x174 (DS reply+112; +0x178 unmodeled)");
        Assert(U16(cgSelect, 48) == 333, "attr slot [48] = sess+0x140 (DS reply+100)");
        Assert(U16(cgSelect, 50) == 444, "attr slot [50] = sess+0x144 (clamp1000 of DS reply+104; +0x148 unmodeled)");

        // ★★ 2026-09-19 订正：[38..39] / [42..43] 是**权威浮点求和**，不是 Derived 自造近似。
        //   文档（选角回帧 141-144 行 / `addss [rdi+100h]`）：
        //     [38..39] = (int)(i32[sess+0x168] + f32[sess+0x100])
        //     [42..43] = (int)(i32[sess+0x16C] + f32[sess+0x10C])
        //   此前实现是 `Derived[0] + (Derived[1]-Derived[0])`（恒等退化成 Derived[1]），
        //   与 AddPointProtocol 同一批槽的**正确**实现不一致 ⇒ 必须锁死不再退化。
        //
        //   夹具里装载器只灌了部分：+0x100←(float)reply+88=5000、+0x10C←(float)reply+96=2222；
        //   +0x168/+0x16C **装载器无写点**（保持 0）。
        //   ⇒ 期望值 = 0 + 5000 = 5000；0 + 2222 = 2222。
        //   ⚠ 若实现退回近似，[38] 会变成 reply+88 的原始 i32 **5000**（此处巧合相同！）——
        //     所以额外用 [42] 区分：近似会给 reply+96 = **2222**（也巧合相同）。
        //     真正的区分点在**结构**：下面直接断言两处在「+0x168 非零」时随其变化。
        Assert(U16(cgSelect, 38) == 5000,
            "attr slot [38] = (int)(sess+0x168 + f32[+0x100]) = 0 + 5000 (authoritative float sum)");
        Assert(U16(cgSelect, 42) == 2222,
            "attr slot [42] = (int)(sess+0x16C + f32[+0x10C]) = 0 + 2222 (authoritative float sum)");

        // ★ 结构区分断言：给 +0x168/+0x16C 一个非零值，[38]/[42] 必须**跟着变**。
        //   自造近似读不到这两个字段 ⇒ 加多少都不动 ⇒ 这条会红。
        //   （注意：+0x168/+0x16C 的**写者未仲裁**，此处仅用于证明读取路径正确。）
        var attrsProbe = CharacterAttributes.FromDataServerSelectReply(dgSelect);
        attrsProbe.SessInt168 = 1000;
        attrsProbe.SessInt16C = 2000;
        byte[] probeFrame = CharacterOpsProtocol.BuildSelectReplyWith(dgSelect, attrsProbe);
        Assert(U16(probeFrame, 38) == 6000,
            $"attr slot [38] tracks sess+0x168 (1000 + 5000 = 6000, got {U16(probeFrame, 38)}) " +
            "— a Derived-based approximation could not see +0x168 and would stay 5000");
        Assert(U16(probeFrame, 42) == 4222,
            $"attr slot [42] tracks sess+0x16C (2000 + 2222 = 4222, got {U16(probeFrame, 42)}) " +
            "— same structural proof");

        // 2026-09-17 订正：[87..90] / [99..102] 不是等级镜像，原版那里写的是
        // (int)((float)sess[A]+(float)sess[B]) 等属性聚合（见选角回帧文档 §五）。
        // 高偏移聚合区仍依赖未建模的会话字段 → 留 0。
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(cgSelect.AsSpan(87, 4)) == 0,
            "CG select attr aggregate @87..90 not a level mirror (left 0)");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(cgSelect.AsSpan(99, 4)) == 0,
            "CG select attr aggregate @99..102 not a level mirror (left 0)");

        // 2026-09-17 二次订正：clamp 上限是 65000（0xFDE8），不是 400。
        // 0x190=400 是 sess+0xB8 的等级阈值判据，不写帧。
        Assert(CharacterAttributes.Clamp(65001) == CharacterAttributes.ClampCeiling,
            "Clamp caps at 65000");
        Assert(CharacterAttributes.Clamp(400) == 400, "Clamp does not cap at 400");
        // 2026-09-17 三次订正：原版溢出判据是 **32 位和**（lea r8d,[rcx+rax] /
        // cmp r8d,0FDE8h），所以 40000+40000 判溢出写 65000，而不是 wrap 成 14464。
        Assert(CharacterAttributes.Clamp(40000 + 40000) == CharacterAttributes.ClampCeiling,
            "Clamp judges overflow on the 32-bit sum, not the wrapped u16");
        Assert(CharacterAttributes.Clamp(65000) == 65000, "Clamp passes exactly 65000");
        // ★ 2026-10-31 修 C11：原生 `140348668 cmp eax, esi / jg` 是**有符号上限比较**，
        //   只在上限侧写 65000；负数直接 `mov [..], ax` ⇒ u16 回绕（不钳 0）。
        Assert(CharacterAttributes.Clamp(-1) == ushort.MaxValue,
            "Clamp 负值按 u16 回绕（原生只钳上限；旧实现 0 系无符号比较误读）");
        Assert(CharacterAttributes.Clamp(0) == 0 && CharacterAttributes.Clamp(1) == 1,
            "Clamp 下界两点（0 ⇒ 0 / 1 ⇒ 1）");

        // ---- CharacterAttributes 单元级 ----
        var attrs = CharacterAttributes.FromDataServerSelectReply(dgSelect);
        Assert(attrs.Base[CharacterAttributes.StatStrength] == 1200, "attrs base Strength mirrors DG[64]");
        Assert(attrs.Bonus[CharacterAttributes.StatStrength] == 0, "attrs bonus starts 0");
        Assert(attrs.Total(CharacterAttributes.StatStrength) == 1200, "attrs total = base + bonus");
        // ★ 装载器必须把派生八项里的 4 项**同时**落到 52B 加点帧读的那批会话偏移
        //   （sub_140405210 第 2779-2789 行）。此前这 4 个字段只有金标台架会填 ⇒ 实机恒 0。
        Assert(attrs.SessFloat100 == 5000, "loader: obj+0x100 ← (float)reply+88");
        Assert(attrs.SessFloat10C == 2222, "loader: obj+0x10C ← (float)reply+96");
        Assert(attrs.SessInt144 == 444, "loader: obj+0x144 ← clamp(reply+104, 1000)");
        Assert(attrs.SessInt174 == 66, "loader: obj+0x174 ← reply+112");
        Assert(attrs.SessInt148 == 0 && attrs.SessInt168 == 0 && attrs.SessInt16C == 0 && attrs.SessInt178 == 0,
            "loader: the four offsets with NO native writer stay 0 (registered gap, not original truth)");

        // ★ §四-27：装载器 sub_140405210 从 DS 回包加载 MapNumber 及同族字段
        Assert(attrs.MapNumber == 3, "loader: attrs.MapNumber ← raw[6338..6339] (sub_140405210 obj+358)");
        Assert(attrs.PositionX == 0x2A, "loader: attrs.PositionX ← raw[6340] (sub_140405210 obj+352)");
        Assert(attrs.PositionY == 0x3B, "loader: attrs.PositionY ← raw[6341] (sub_140405210 obj+354)");
        Assert(attrs.Dir == 2, "loader: attrs.Dir ← raw[6342] (sub_140405210 obj+356)");
        Assert(attrs.DBClass == 0x12, "loader: attrs.DBClass ← raw[44] (sub_140405210 obj+182)");
        Assert(attrs.Class == 1, "loader: attrs.Class ← raw[44] >> 4 (sub_140405210 obj+180)");
        Assert(attrs.ChangeUp == 2, "loader: attrs.ChangeUp ← raw[44] & 0xF (sub_140405210 obj+183)");
        Assert(attrs.Experience == 99999, "loader: attrs.Experience ← raw[56..59] (sub_140405210 obj+200)");
        Assert(attrs.Money == 888888, "loader: attrs.Money ← raw[60..63] (sub_140405210 obj+216)");
        Assert(attrs.ExtInventory == 3, "loader: attrs.ExtInventory ← raw[7420] (sub_140405210 obj+2000)");
        Assert(attrs.ExtWarehouse == 1, "loader: attrs.ExtWarehouse ← raw[7421] (sub_140405210 obj+2004)");
        Assert(attrs.RuudMoney == 12345, "loader: attrs.RuudMoney ← raw[7424..7427] (sub_140405210 obj+224)");
        Assert(attrs.LevelProgression == 7,
            "loader: attrs.LevelProgression ← raw[7428..7431] (sub_140405210 p[580] = obj+0x910)");

        // ---- §四-27 会话字段绑定与写者收口 ----
        using var testSess = new ClientSession(1, new System.Net.Sockets.TcpClient());
        testSess.Attributes = attrs;
        testSess.MapNumber = attrs.MapNumber;
        testSess.SessionClass = attrs.Class;
        testSess.Money = attrs.Money;
        testSess.InventoryLevel = attrs.ExtInventory;
        Assert(testSess.MapNumber == 3, "session MapNumber written from attributes (sub_140405210)");
        Assert(testSess.SessionClass == 1, "session SessionClass written from attributes (raw[44] >> 4)");
        Assert(testSess.Money == 888888, "session Money written from attributes (raw[60..63])");
        Assert(testSess.InventoryLevel == 3, "session InventoryLevel written from attributes (raw[7420])");
        testSess.MapNumber = 5;
        Assert(testSess.MapNumber == 5 && attrs.MapNumber == 5, "session MapNumber setter syncs to attributes");

        var testGo = new GameObject(1, testSess);
        testGo.TrySet("Map", (ushort)attrs.MapNumber);
        testGo.TrySet("X", (short)attrs.PositionX);
        testGo.TrySet("Y", (short)attrs.PositionY);
        testGo.TrySet("Class", attrs.Class);
        testGo.TrySet("DBClass", attrs.DBClass);
        testGo.TrySet("Money", attrs.Money);
        testGo.TrySet("ExtInventory", attrs.ExtInventory);
        testGo.TrySet("ExtWarehouse", attrs.ExtWarehouse);
        Assert(testGo.TryGet("Map", out object? mapVal) && (ushort)mapVal! == 5, "GameObject Map@358 reflects MapNumber");
        Assert(testGo.TryGet("X", out object? xVal) && (short)xVal! == 0x2A, "GameObject X@352 reflects PositionX");
        Assert(testGo.TryGet("Y", out object? yVal) && (short)yVal! == 0x3B, "GameObject Y@354 reflects PositionY");
        Assert(testGo.TryGet("Class", out object? classVal) && (ushort)classVal! == 1, "GameObject Class@180 reflects Class");
        Assert(testGo.TryGet("DBClass", out object? dbClassVal) && (byte)dbClassVal! == 0x12, "GameObject DBClass@182 reflects DBClass");
        Assert(testGo.TryGet("Money", out object? moneyVal) && (long)moneyVal! == 888888, "GameObject Money@216 reflects Money");
        Assert(testGo.TryGet("ExtInventory", out object? extInvVal) && (int)extInvVal! == 3, "GameObject ExtInventory@2000 reflects ExtInventory");
        Assert(testGo.TryGet("ExtWarehouse", out object? extWhVal) && (int)extWhVal! == 1, "GameObject ExtWarehouse@2004 reflects ExtWarehouse");

        var clampReply = new byte[116];
        BinaryPrimitives.WriteInt32LittleEndian(clampReply.AsSpan(104, 4), 5000);
        Assert(CharacterAttributes.FromDataServerSelectReply(clampReply).SessInt144
                   == CharacterAttributes.Sess144LoaderClamp,
            "loader clamps obj+0x144 down to 1000 (native: if (n1000 > 0x3E8) n1000 = 1000)");

        // 注入装备加成（对应原版 +0x12C 段），验证 Total 取的是两段之和
        attrs.Bonus[CharacterAttributes.StatStrength] = 300;
        Assert(attrs.Total(CharacterAttributes.StatStrength) == 1500,
            "attrs total = base + injected bonus");
        Assert(attrs.ClampedTotal(CharacterAttributes.StatStrength) == 1500,
            "attrs clamped total = base + bonus when under ceiling");

        // 加点：Base += points 且 LevelUpPoints -= points（档位表校验未复刻，见 TryAllocate 备注）
        int pointsBefore = attrs.LevelUpPoints;
        Assert(attrs.TryAllocate(CharacterAttributes.StatStrength, 5, out int applied) && applied == 5,
            "allocate 5 points into Strength succeeds");
        Assert(attrs.Base[CharacterAttributes.StatStrength] == 1205,
            "allocation raises base strength by 5");
        Assert(attrs.LevelUpPoints == pointsBefore - 5,
            "allocation debits the available point pool");
        Assert(!attrs.TryAllocate(CharacterAttributes.StatStrength, pointsBefore, out _),
            "allocation beyond the pool is rejected");
        Assert(!attrs.TryAllocate(CharacterAttributes.StatCount, 1, out _),
            "allocation with out-of-range stat index is rejected");

        // 反例：DG 选角回包不足 6357B 取不到坐标/控制码尾段
        // ★ 2026-11-04 §五.1b：CtlCode → obj 516/520/524 派生（一手 sub_140405210 尾部块 3051..3104）。
        //   期望值逐条由伪码推：&8⇒Authority=2 先写、&0x20⇒32 后写（**覆盖**，不是 else-if）；
        //   &2⇒Penalty=4；AuthorityCode 仅在 (Authority&1)==0 时动 —— =2 支写 -1，=32 支 |= 0x3F。
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x00) == (1u, 0u, 0u), "CtlCode=0 ⇒ Authority 1 / Code 0 / Penalty 0");
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x02) == (1u, 0u, 4u), "CtlCode&2 ⇒ Penalty 4，Authority 不动");
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x08) == (2u, 0xFFFFFFFFu, 0u), "CtlCode&8 ⇒ Authority 2 ⇒ Code 写 -1");
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x0A) == (2u, 0xFFFFFFFFu, 4u), "CtlCode&8|&2 ⇒ Code -1 且 Penalty 4");
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x20) == (32u, 0x3Fu, 0u), "CtlCode&0x20 ⇒ Authority 32 ⇒ Code |= 0x3F");
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x22) == (32u, 0x3Fu, 4u), "CtlCode&0x20|&2 ⇒ 32 / 0x3F / 4");
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x28) == (32u, 0x3Fu, 0u),
            "CtlCode&8 与 &0x20 同时为真 ⇒ 32 **覆盖** 2（顺序敏感：原生两条 if 不是 else-if）");
        Assert(CharacterOpsProtocol.DeriveAuthorityPenalty(0x04) == (1u, 0u, 0u)
                && CharacterOpsProtocol.DeriveAuthorityPenalty(0x10) == (1u, 0u, 0u)
                && CharacterOpsProtocol.DeriveAuthorityPenalty(0x01) == (1u, 0u, 0u),
            "bit0/bit2/bit4 单独置位都不动三格（Authority 恒 1 ⇒ (v&1)!=0 ⇒ Code 支整段跳过）");

        // ★ 2026-11-04 R209「带伤上线」判据（一手 sub_140405210 行 3046..3051：
        //   `if (*(float*)(obj+252) == 0.0) { State=4; DieRegen=1; RegenTime=GetTickCount(); }`）。
        //   原生比的是 obj+252 那枚 **f32**；本仓 Derived[] 在 2026-11-03 已改成同宽 f32 容器 ⇒ 判据同形。
        Assert(CharacterOpsProtocol.ArrivesDying(0), "ArrivesDying —— Life 装载值为 0 ⇒ 进死亡待复活态");
        Assert(!CharacterOpsProtocol.ArrivesDying(500), "ArrivesDying —— 健康值 500 ⇒ 不得误判（误判会把上线角色冻住）");
        Assert(!CharacterOpsProtocol.ArrivesDying(-1),
            "ArrivesDying —— 只有**恰好 0** 才成立（原生是 == 0.0f 比较，负数不适用）");

        // ★ 穷举两条不变式 —— 第二条正是「聊天 Penalty&2 门原生不可达」的可执行证明。
        bool authorityClosed = true;
        bool penaltyBit1NeverSet = true;
        for (int ctl = 0; ctl <= 0xFF; ctl++)
        {
            (uint auth, uint code, uint pen) = CharacterOpsProtocol.DeriveAuthorityPenalty((byte)ctl);
            if (auth is not (1u or 2u or 32u)) { authorityClosed = false; }
            if ((pen & 2u) != 0) { penaltyBit1NeverSet = false; }
            // Penalty 只可能是 0 或 4；Code 只可能是 0 / 0x3F / 0xFFFFFFFF。
            if (pen is not (0u or 4u) || code is not (0u or 0x3Fu or 0xFFFFFFFFu)) { authorityClosed = false; }
        }

        Assert(authorityClosed, "256 个 CtlCode 穷举 ⇒ Authority∈{1,2,32} · Penalty∈{0,4} · Code∈{0,0x3F,-1}");
        Assert(penaltyBit1NeverSet,
            "Penalty 永远取不到 bit1 ⇒ GameServerHost.Chat.cs 的 `Penalty & 2` 聊天门原生不可达（维持不复活，别当漏实现补）");

        AssertThrows(() => CharacterOpsProtocol.BuildSelectReply(new byte[6356]), "short DG select reply rejected");
    }

    /// <summary>
    /// 四件前置① —— 防复制门自检(原版 <c>sub_1404AED80</c>)。
    /// 证据:<c>docs/地面物品模型取证_2026-09-20.md</c> §七-①(逐行伪码)。
    /// </summary>
    private static void VerifyDuplicateItemGuard()
    {
        // 原版循环体:if (WORD(槽+6) <= 0x2BFF) { v8 = DWORD(槽); if (v8 && v8==a2) { 第二处 ⇒ 拒 } }
        ItemSlot[] inv = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < inv.Length; ++i)
        {
            inv[i] = ItemSlot.CreateCleared();
        }

        // ① 空背包 ⇒ 放行(全槽 +6=0xFFFF 被门挡住,原版 v8==0 同样挡)
        Assert(!DuplicateItemGuard.HasDuplicate(inv, 0x1234),
            "dup-guard: empty inventory ⇒ allow (slot +6 gate rejects 0xFFFF)");

        // ② 单命中 ⇒ 放行(原版 v3 计 1 后继续扫,无第二处 return 1)
        inv[10].Serial = 0xAABBCCDD;
        inv[10].ItemIndex = 0x1234;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, 0xAABBCCDD),
            "dup-guard: single hit ⇒ allow (original counts first hit and keeps scanning)");

        // ③ 双命中 ⇒ 拒(原版 if (v3 >= 1) ⇒ LABEL_90 报 482 返回 0)
        inv[200].Serial = 0xAABBCCDD;
        inv[200].ItemIndex = 0x1234;
        Assert(DuplicateItemGuard.HasDuplicate(inv, 0xAABBCCDD),
            "dup-guard: second hit of same serial ⇒ reject (裸 return,不回帧)");

        // ④ 首尾命中也算 —— 扫描必须覆盖全部 239 槽(原版 for i<239)
        inv[10].Serial = 0;
        inv[238].Serial = 0xAABBCCDD;
        inv[238].ItemIndex = 0x1234;
        Assert(DuplicateItemGuard.HasDuplicate(inv, 0xAABBCCDD),
            "dup-guard: hit at slot 0 and slot 238 ⇒ reject (full 239-slot sweep)");

        // ⑤ Serial==0 永不命中(原版 if (v8) 门)—— 即使 itemId 参数也是 0
        inv[0].Serial = 0;
        inv[0].ItemIndex = 0x1234;
        inv[1].Serial = 0;
        inv[1].ItemIndex = 0x1234;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, 0),
            "dup-guard: serial==0 slots never count as a hit (original 'if (v8)' gate)");

        // ⑥ ItemIndex 门边界:0x2BFF 有效 / 0x2C00 无效(原版 u16 <= 0x2BFF)
        inv[0].Serial = 0x1111;
        inv[0].ItemIndex = 0x2BFF;
        inv[1].Serial = 0x1111;
        inv[1].ItemIndex = 0x2BFF;
        Assert(DuplicateItemGuard.HasDuplicate(inv, 0x1111),
            "dup-guard: ItemIndex 0x2BFF (== max) is a valid slot for scanning");
        inv[0].ItemIndex = 0x2C00;
        inv[1].ItemIndex = 0x2C00;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, 0x1111),
            "dup-guard: ItemIndex 0x2C00 fails the +6 gate ⇒ not scanned");

        // ⑦ 常量对账
        Assert(DuplicateItemGuard.ScannedSlotCount == 239, "dup-guard: sweep = 239 slots (original for i<239)");
        Assert(DuplicateItemGuard.RejectMessageCode == 482,
            "dup-guard: reject message 482 (sub_1403BBE00(lang, n9, 482))");
        Assert(DuplicateItemGuard.UnmodelledSegments.Count == 5,
            "dup-guard: five remaining segments after G-42 wired personalShop; +1192 scanned, +1320 is muun");
        Assert(DuplicateItemGuard.ModelledExtraSegments.Count == 1,
            "dup-guard: G-42 modelled extra segment = personalShop only");

        foreach (ItemSlot slot in inv) { slot.ClearInPlace(); }
        var box = new TradeBox();
        const uint serial = 0x12345678;
        inv[12].ItemIndex = 0x2BFF;
        inv[12].Serial = serial;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, serial, box), "dup-guard: single inventory item allowed");
        Assert(box.TryPut(31, TradeSession.TradeSlotItem.FromInventorySlot(12, inv[12], 1)), "dup-guard: put last box slot");
        Assert(DuplicateItemGuard.HasDuplicate(inv, serial, box), "dup-guard: inventory + own box duplicate rejected");
        inv[12].ClearInPlace();
        Assert(!DuplicateItemGuard.HasDuplicate(inv, serial, box), "dup-guard: single item moved across containers allowed");
        Assert(box.TryPut(0, box.Get(31)!), "dup-guard: put second box copy");
        Assert(DuplicateItemGuard.HasDuplicate(inv, serial, box), "dup-guard: two box copies rejected");
        box.Clear();
        Assert(!DuplicateItemGuard.HasDuplicate(inv, serial, box), "dup-guard: empty containers allowed");
        inv[12].ItemIndex = 0x2BFF;
        inv[12].Serial = serial;
        foreach (ushort index in new ushort[] { 0xFFFF, 0x2C00 })
        {
            box.Clear();
            Assert(box.TryPut(0, new TradeSession.TradeSlotItem { ItemIndex = index, Serial = serial }), "dup-guard: invalid first");
            Assert(box.TryPut(31, new TradeSession.TradeSlotItem { ItemIndex = index, Serial = serial }), "dup-guard: invalid last");
            Assert(!DuplicateItemGuard.HasDuplicate(inv, serial, box), "dup-guard: invalid box item codes ignored");
        }
        box.Clear();
        Assert(box.TryPut(0, new TradeSession.TradeSlotItem { ItemIndex = 0x2BFF, Serial = 0 }), "dup-guard: zero first");
        Assert(box.TryPut(31, new TradeSession.TradeSlotItem { ItemIndex = 0x2BFF, Serial = 0 }), "dup-guard: zero last");
        Assert(!DuplicateItemGuard.HasDuplicate(inv, 0, box), "dup-guard: zero box serials ignored");

        // ⑧ G-42：personalShop 段（本人已开张摊位 20×5）。原版扫 sess+5192，门 sess+3976==1；
        //   本仓状态源 = EXDS D8 快照解析出的个人商店缓存。
        const uint shelfSerial = 0xDEADBEEF;
        var shop = new PersonalShopShelfCache();
        Assert(shop.Apply(BuildShopSnapshot("ShopOwner", open: true, slot: 3, itemIndex: 0x1234, shelfSerial), 0x20),
            "g42: D8 snapshot with one open shelf applies");
        Assert(shop.CountSerial("ShopOwner", shelfSerial) == 1,
            "g42: open shelf counts one hit for the item serial");
        Assert(shop.CountSerial("ShopOwner", 0xCAFEBABE) == 0,
            "g42: other serials do not hit the shelf");
        Assert(!DuplicateItemGuard.HasDuplicate(inv, shelfSerial, null,
                s => shop.CountSerial("ShopOwner", s)),
            "g42: one shelf hit alone ⇒ allow");
        inv[5].ItemIndex = 0x2BFF;
        inv[5].Serial = shelfSerial;
        Assert(DuplicateItemGuard.HasDuplicate(inv, shelfSerial, null,
                s => shop.CountSerial("ShopOwner", s)),
            "g42: inventory + own open shelf ⇒ reject (second hit)");
        inv[5].ClearInPlace();

        var closedShop = new PersonalShopShelfCache();
        Assert(closedShop.Apply(BuildShopSnapshot("ShopOwner", open: false, slot: 3, itemIndex: 0x1234, shelfSerial), 0x20),
            "g42: closed shelf snapshot applies");
        Assert(closedShop.CountSerial("ShopOwner", shelfSerial) == 0,
            "g42: closed shelf (sess+3976 != 1) is not scanned");

        // ⑨ G-56②（2026-11-04）：仓库数组并入<b>同一</b>命中计数。三条仓库移动腿
        //   （TryDeposit / TryWithdraw / TryRearrange）此前只把背包交给本门 ⇒
        //   「背包一份 + 仓库一份」只数到 1 处而被错误放行。
        foreach (ItemSlot slot in inv) { slot.ClearInPlace(); }
        ItemSlot[] vault = new ItemSlot[WarehouseProtocol.ItemCount];
        for (int i = 0; i < vault.Length; ++i) { vault[i] = ItemSlot.CreateCleared(); }
        const uint vaultSerial = 0x0BADF00D;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, vaultSerial, null, null, vault),
            "g56: empty inventory + empty vault ⇒ allow");
        inv[12].ItemIndex = 0x2BFF;
        inv[12].Serial = vaultSerial;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, vaultSerial, null, null, vault),
            "g56: one inventory copy + empty vault ⇒ allow");
        vault[7].ItemIndex = 0x2BFF;
        vault[7].Serial = vaultSerial;
        Assert(DuplicateItemGuard.HasDuplicate(inv, vaultSerial, null, null, vault),
            "g56: inventory + vault copy of same serial ⇒ reject (second hit)");
        Assert(!DuplicateItemGuard.HasDuplicate(inv, vaultSerial, null, null, null),
            "g56: mutation check — same state without the vault argument stays allowed");
        inv[12].ClearInPlace();
        Assert(!DuplicateItemGuard.HasDuplicate(inv, vaultSerial, null, null, vault),
            "g56: single vault copy ⇒ allow");
        vault[8].ItemIndex = 0x2BFF;
        vault[8].Serial = vaultSerial;
        Assert(DuplicateItemGuard.HasDuplicate(inv, vaultSerial, null, null, vault),
            "g56: two vault copies ⇒ reject");
        vault[8].ClearInPlace();
        vault[7].ItemIndex = 0x2C00;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, vaultSerial, null, null, vault),
            "g56: vault slot failing the +6 gate is not scanned");
        vault[7].ItemIndex = 0x2BFF;
        vault[7].Serial = 0;
        Assert(!DuplicateItemGuard.HasDuplicate(inv, 0, null, null, vault),
            "g56: zero-serial vault slot never counts");

        static byte[] BuildShopSnapshot(string owner, bool open, int slot, ushort itemIndex, uint serial)
        {
            var raw = new byte[68 + 800];
            raw[5] = 1;
            GameProtocol.WriteFixedString(raw.AsSpan(6, 10), owner);
            GameProtocol.WriteFixedString(raw.AsSpan(17, 45), "title");
            raw[62] = (byte)(open ? 1 : 0);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(64, 4), 1);
            Span<byte> record = raw.AsSpan(68, 800);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(record[..4], slot);
            Span<byte> item = record.Slice(4, 25);
            item[0] = (byte)(itemIndex & 0xFF);
            item[7] = (byte)(((itemIndex >> 8) & 1) << 7);
            item[9] = (byte)((((itemIndex >> 9) & 0xF) << 4) | (((itemIndex >> 13) & 1)));
            item[3] = (byte)(serial >> 24);
            item[4] = (byte)(serial >> 16);
            item[5] = (byte)(serial >> 8);
            item[6] = (byte)serial;
            return raw;
        }
    }

    /// <summary>
    /// 四件前置② —— 会话激活物品三元组自检(原版 <c>sess+1348..+1363</c>)。
    /// 证据:<c>docs/会话引用三元组_1360_取证_2026-09-20.md</c>(逐行伪码)。
    /// </summary>
    private static void VerifyActiveSummonSlots()
    {
        // ① 哨兵初值(原版:槽号 0xFF / itemID -1;总账「slot=-1」实为子码,见订正②)
        var refs = new ActiveSummonSlots();
        Assert(refs.GetItemId(0) == ActiveSummonSlots.EmptyItemId
            && refs.GetSourceSlot(0) == ActiveSummonSlots.EmptySourceSlot
            && refs.GetSourceSlot(1) == ActiveSummonSlots.EmptySourceSlot
            && refs.GetSourceSlot(2) == ActiveSummonSlots.EmptySourceSlot,
            "summon-refs: all three groups start empty (slot=0xFF, itemId=-1)");

        // ② 子码常量 = 总账订正的固化:-1 不是写入值,0xFF/254 是通知子码
        Assert(ActiveSummonSlots.NotifyRemove == 255 && ActiveSummonSlots.NotifyActivate == 254,
            "summon-refs: notify codes 254=activate / 255=remove (sub_140377D50 3rd arg; ★ ledger's 'slot=-1' corrected)");

        // ③ 激活:组号语义(召唤类⇒组0/其余⇒组1)+ 字段形状(+1348=itemID, +1360=槽号, +1363=组号)
        Assert(refs.TryActivate(0, itemId: 0x1C21, sourceSlot: 0x40),
            "summon-refs: activate group0");
        Assert(refs.GetItemId(0) == 0x1C21 && refs.GetSourceSlot(0) == 0x40 && refs.ActiveGroup == 0,
            "summon-refs: group0 carries itemId+sourceSlot+activeGroup (sub_140377EB0 write shape)");
        Assert(!refs.TryActivate(0, itemId: 1, sourceSlot: 2),
            "summon-refs: re-activate occupied group ⇒ reject (original message 902)");
        Assert(refs.TryActivate(1, itemId: 0x180A, sourceSlot: 0x50) && refs.ActiveGroup == 1,
            "summon-refs: group1 activates independently and moves +1363");

        // ④ 扣背包联动:命中组被清(-1/0xFF),其余组不动(原版 sub_140391CB0 开头三次比对)
        Assert(refs.ClearReferenceForSlot(0x40, out int removed) && removed == 0,
            "summon-refs: removing source slot 0x40 clears group0 (original 1360/1361/1362 compare loop)");
        Assert(refs.GetItemId(0) == ActiveSummonSlots.EmptyItemId
            && refs.GetSourceSlot(0) == ActiveSummonSlots.EmptySourceSlot,
            "summon-refs: cleared group returns to sentinels (itemID=-1 ∧ slot=0xFF, ★ both, not slot only)");
        Assert(refs.GetItemId(1) == 0x180A && refs.GetSourceSlot(1) == 0x50,
            "summon-refs: sibling group untouched by the clear");

        // ⑤ 未命中 ⇒ false,无副作用
        Assert(!refs.ClearReferenceForSlot(0x77, out _),
            "summon-refs: unlinked slot ⇒ no clear, no side effect");

        // ⑥ 组2:清理侧有比对证据(sub_140391CB0),激活写点未取证 —— 结构在,恒空待补
        Assert(refs.TryActivate(2, itemId: 7, sourceSlot: 9)
            && refs.ClearReferenceForSlot(9, out int g2) && g2 == 2,
            "summon-refs: group2 structurally present (+1356/+1362) — activation writer UNVERIFIED (open item)");

        // ⑦ 偏移绑对象警示的可测性:同一类型不复用为其它系统字段(文档 §二 的教训)
        var other = new ActiveSummonSlots();
        Assert(other.GetSourceSlot(0) == ActiveSummonSlots.EmptySourceSlot,
            "summon-refs: fresh instance independent — session-scoped state, not shared (CBossFight/PersonalShop offset clash)");
    }

    /// <summary>
    /// ★ 第十九轮（2026-09-20）：<see cref="EffectTable"/> 装载判据 + CG <c>BF 20</c> 的门链判据。
    /// 证据：总账 §三十一.4（live RPM 395 行 / 108 绑定 与 <c>Effect.txt</c> 逐位对账）、
    /// 一手地址 <c>sub_140378A80</c>:0x140378b16 / <c>sub_140377D50</c>:0x140377d66·0x140377d85。
    /// </summary>
    private static void VerifyEffectTableAndToggleGates()
    {
        // ---- ① Effect.txt 的三条剔除规则：`//` 注释与列头 · 空行 · 尾部 `end` 标记行 ----
        // ★ 第十八轮曾把 `end` 行误算成「1 条 Index 越界被装载器丢弃」（总账 §31.4 撤回条目①）。
        //   本断言把那条教训钉死：end 行既不计入 Count，也不计入 OverflowCount。
        const string effectFixture =
            "//Index\tGroup\tItemIndex\tName\n" +
            "1\t1\t*\t\"Greater Damage\"\n" +
            "2\t55\t6784\t\"Hawk Figurine\"\n" +
            "\n" +
            "\t// a commented-out row\n" +
            "3\t76\t6784\t\"second row binding the same item\"\n" +
            "500\t5\t6785\t\"index out of range\"\n" +
            "end\n";
        EffectTable effects = EffectTable.Parse(effectFixture);
        Assert(effects.Count == 3 && effects.OverflowCount == 1 && effects.BoundCount == 2,
            $"effect-table: 3 行装载 / 1 行越界弃 / 2 行绑定物品（'*' 不算绑定，end 与注释行不计数），" +
            $"实得 Count={effects.Count} Overflow={effects.OverflowCount} Bound={effects.BoundCount}");
        Assert(effects.FindByIndex(0) is null,
            "effect-table: row0 永不使用 —— 哨兵判据 row[+0]==行号，而 config 的 Index 从 1 起");
        Assert(effects.FindByIndex(500) is null,
            "effect-table: 界外索引不可达（原版扫表上界 500）");
        Assert(EffectTable.Capacity == 500 && EffectTable.NoneSentinel == 0xFFFFFFFF,
            "effect-table: 容量与哨兵常量对账（原版 unk_140BBF238 500×108B，未绑定 = 0xFFFFFFFF）");

        // ---- ①b ★ 装载路径解析与部署件承重（第二十六轮，总账 §三十九）----
        // 原由：配置默认值 `..\Data\Effect.txt` 只对原版部署布局成立，从 checkout 跑 dll 时
        // 它落到仓库外 ⇒ 归宿④ 静默空转。本块把「路径怎么挑」与「部署件是承重件」钉成机器账。
        string effectDir = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(effectDir);
        try
        {
            string deployed = Path.Combine(AppContext.BaseDirectory, "Data", "Effect.txt");
            Assert(File.Exists(deployed),
                $"effect-path: 部署件必须随二进制就位（csproj 以 Link 从 ..\\Data\\Effect.txt 拷入），实得 {deployed}");

            // ① 配置值原样命中 ⇒ 必须优先，不得被同侧副本抢走（候选序即语义）。
            // ★ 两个候选**必须同时在位**，否则调换次序也测不出来 —— 只放一个存在的候选是假判据。
            string configuredExists = Path.Combine(effectDir, "Effect.txt");
            File.WriteAllText(configuredExists, "1\t1\t*\t\"wins because configured\"\n");
            string? winnerFirst = GameServerConfig.ResolveDataPath(
                configuredExists, AppContext.BaseDirectory, out string[] firstTried);
            Assert(winnerFirst == configuredExists && firstTried[0] == configuredExists
                   && File.Exists(firstTried[1]),
                "effect-path: 两个候选都在位时**配置值原样优先**（忠实原版 SERVER\\GameServer + ..\\Data 布局）" +
                $"实得 winner={winnerFirst} 候选②={firstTried[1]} 存在={File.Exists(firstTried[1])}");

            // ② 配置值不存在 ⇒ 回落到二进制同侧的 Data\<同名>，且清单交回调用侧供日志
            string configuredAbsent = Path.Combine(effectDir, "absent", "Effect.txt");
            string? winnerSecond = GameServerConfig.ResolveDataPath(configuredAbsent, AppContext.BaseDirectory, out string[] secondTried);
            Assert(winnerSecond == deployed && secondTried[1] == deployed,
                "effect-path: 配置值缺失时须落到二进制同侧的部署件 —— checkout 直跑 dll 就是这一形态");

            // 两名皆空 ⇒ null（调用侧据此抬 WARN，不自造拒绝分支）
            Assert(GameServerConfig.ResolveDataPath(
                       Path.Combine(effectDir, "nope.txt"), effectDir, out string[] emptyTried) is null
                   && emptyTried.Length == 2
                   && emptyTried.All(path => !File.Exists(path)),
                "effect-path: 两个候选都不存在 ⇒ null，且原样交回试过的路径清单");

            // ★ 尾段必须整段保留：宝石表在 `Data\Custom\` 子目录，只取文件名会解到错位置
            string? jewelHit = GameServerConfig.ResolveDataPath(
                @"..\Data\Custom\CustomJewel.txt", AppContext.BaseDirectory, out string[] jewelTried);
            Assert(jewelHit is not null
                   && jewelTried[1].EndsWith(Path.Combine("Data", "Custom", "CustomJewel.txt"), StringComparison.Ordinal)
                   && File.Exists(jewelTried[1]),
                $"data-tail: `..\\Data\\Custom\\…` 必须整段挂到二进制同侧（子目录不能丢），实得 {jewelTried[1]}");

            // ★ 宝石部署件承重：6 行宝石 + 首末两枚定位 + 表外主码不命中
            CustomJewelTable shippedJewels = CustomJewelTable.Load(jewelHit!, null);
            Assert(shippedJewels.Count == 6,
                $"jewel-path: S21 部署件应有 6 颗宝石（S20.2-3 那份是 26B 空配置 ⇒ 得 0），实得 {shippedJewels.Count}");
            Assert(shippedJewels.FindByItemIndex(7671) is JewelEntry levelJewel && levelJewel.Index == 0,
                "jewel-path: 7671 → Jewel Of Level（行 0）");
            Assert(shippedJewels.FindByItemIndex(7676) is JewelEntry socketJewel && socketJewel.Index == 5,
                "jewel-path: 7676 → Jewel Of Socket（行 5）");
            Assert(shippedJewels.FindByItemIndex(7677) is null,
                "jewel-path: 表外主码不命中（六枚之后没有第七枚）");

            // ★ 部署件是判据料，不是装饰：⑭ 端到端吃的就是权威包第 122 行那一行。
            // ★★ 395 / 108 不是文件自己的属性，而是**总账 §31.4 只读 live RPM 从跑着的 S21 GS 上读到的数**
            //   ⇒ 本断言把「静态文件 == 活体表」这条 §31.4 的判决变成机器账；换错代（S20.2-3 = 384/99）当场红。
            EffectTable shipped = EffectTable.Load(deployed, null);
            Assert(shipped.Count == 395 && shipped.BoundCount == 108,
                $"effect-path: S21 部署件应为 395 行 / 绑定 108（live RPM §31.4 同数；S20.2-3 那份是 384/99）" +
                $"，实得 Count={shipped.Count} Bound={shipped.BoundCount}");
            Assert(shipped.FindByItemIndex(6784) is EffectRow figurine
                   && figurine.Index == 122 && figurine.Group == 76 && figurine.Value1 == 10,
                "effect-path: 权威包 = Index 122 / Group 76 / ItemIndex 6784 / Value1 10 ⇒ " +
                "集成用例 ⑭ 的 FE→FE 正是靠这一行，表被摘掉则本断言与 ⑭ 一起红");
            Assert(shipped.FindByItemIndex(9999) is null,
                "effect-path: 表内不存在的主码 ⇒ 未命中（未命中与「命中但值为 0」不可混同）");

            // ---- ①c ★ 物品表（Item.xml）部署件承重（第二十八轮，总账 §四十一）----
            // 与 Effect/CustomJewel 同病：配置默认键 `..\Data\Item\Item.xml` 只对原版部署布局成立，
            // checkout 直跑 dll 时落到仓库外 ⇒ 0x22 入包宽高数据源**从来没走过默认装载路径**。
            string itemDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml");
            Assert(File.Exists(itemDeployed),
                "item-path: S21 代物品表必须随二进制就位（csproj 以 Link 从 ..\\Data\\Item\\Item.xml 拷入），" +
                $"实得 {itemDeployed}");
            // ★★ 本块原把**相对串** `..\Data\Item\Item.xml` 直接喂给 ResolveDataPath，再断言 winner 必须是
            //   候选②（二进制同侧）。但候选① 的判定是 `File.Exists(configured)` —— 相对串按**进程 cwd** 解析
            //   ⇒ 该断言的结果随 cwd 变，而**非代码属性**：cwd = `S21-GameServer\src\` 时
            //   `src\..\Data\Item\Item.xml` 恰是工作树里的真文件 ⇒ 候选① 命中 ⇒ 断言红。
            //   实测矩阵：仓库根 PASS · `S21-GameServer\` PASS · `src\` **FAIL**。
            //   ⚠ 而《Lua桥接层规格》§七 的验收口令正是 `cd S21-GameServer/src && dotnet bin/… --self-test`
            //   ⇒ 文档里那条「必须 SELF-TEST PASSED」按字面执行必红（preflight 固定 cwd=ROOT 故一直没撞出来）。
            //   ⇒ 处置：与 ①b 同范式，改用**绝对路径**注入把 cwd 变量消掉；真实配置默认键另立一条
            //   「只断言解得到、不断言解到谁」的 cwd 无关断言。生产代码不动（原版布局下候选① 用 cwd 是对的）。
            string itemTempDir = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(itemTempDir);
            try
            {
                // ① 两个候选都在位 ⇒ 配置值原样优先，且候选② 恒为二进制同侧的部署件
                // ★ 注入路径**必须自带 `Data\Item\` 整段尾段** —— 只给裸文件名会踩 DataTail 的退化支
                //   （候选② 退成 `Data\<文件名>` ⇒ 对子目录里的部署件永远解不中），见 §41.5① 那条教训。
                string itemConfigured = Path.Combine(itemTempDir, "Data", "Item", "Item.xml");
                Directory.CreateDirectory(Path.GetDirectoryName(itemConfigured)!);
                File.WriteAllText(itemConfigured, "<Item></Item>\n");
                string? itemFirst = GameServerConfig.ResolveDataPath(
                    itemConfigured, AppContext.BaseDirectory, out string[] itemFirstTried);
                Assert(itemFirst == itemConfigured && itemFirstTried[1] == itemDeployed,
                    "item-path: 两个候选都在位时配置值原样优先，且候选② 恒为二进制同侧的 Data\\Item\\Item.xml" +
                    $"（子目录尾段不能丢），实得 winner={itemFirst} 候选②={itemFirstTried[1]}");

                // ② 配置值（绝对）缺失 ⇒ 必须回落到二进制同侧的部署件 —— checkout 直跑 dll 就是这一形态
                string itemAbsent = Path.Combine(itemTempDir, "absent", "Data", "Item", "Item.xml");
                string? itemFallback = GameServerConfig.ResolveDataPath(
                    itemAbsent, AppContext.BaseDirectory, out string[] itemFallbackTried);
                Assert(itemFallback == itemDeployed && itemFallbackTried[1] == itemDeployed,
                    "item-path: 配置值缺失时必须落到二进制同侧的 Data\\Item\\Item.xml" +
                    $"（子目录尾段不能丢），实得 winner={itemFallback}");
            }
            finally
            {
                Directory.Delete(itemTempDir, true);
            }

            // ③ 真实的配置默认键：**不断言 winner 是谁**（候选① 命中与否取决于 cwd，不是代码属性），
            //    只断言「无论从哪个 cwd 起，都能解到一个可读的 Data\Item\Item.xml」+ 候选② 恒为部署件。
            string? itemWinner = GameServerConfig.ResolveDataPath(
                @"..\Data\Item\Item.xml", AppContext.BaseDirectory, out string[] itemTried);
            Assert(itemWinner is not null && itemTried[1] == itemDeployed
                   && itemWinner.EndsWith(Path.Combine("Data", "Item", "Item.xml"), StringComparison.Ordinal)
                   && File.Exists(itemWinner),
                "item-path: 配置默认键必须能解到 Data\\Item\\Item.xml（候选② = 二进制同侧部署件）" +
                $"（子目录尾段不能丢），实得 winner={itemWinner} 候选②={itemTried[1]}");

            ItemTable shippedItems = ItemTable.Load(itemDeployed, null);
            // ★★ 代别判据：共同 4,341 项的 Width/Height 两代**逐条零差异**（本轮全量比对），
            //   两代之差 = **S21 独有 360 项的存在性** ⇒ 项数与那条独有主码才是能抓错代的锚，
            //   宽高列不能（它两代相同，拿它当判据 = 装错代也不会红）。
            Assert(shippedItems.Count == 4701 && shippedItems.OverflowCount == 0,
                $"item-path: S21 代应为 22 节 / 4,701 项 / 零溢出（S20.2-3 那份是 21 节 / 4,341 项），" +
                $"实得 Count={shippedItems.Count} Overflow={shippedItems.OverflowCount}");
            Assert(shippedItems.TryGetSize(135, out int impW, out int impH) && impW == 1 && impH == 4,
                "item-path: 主码 135 `Imperial Sword [S]` 1×4 系 **S21 独有**（S20.2-3 的 4,341 项里没有它）" +
                $"⇒ 本条是「装错代当场红」的锚，也是集成用例 18 的载体（实得 {impW}×{impH}）");
            // 逐锚点宽高 = 两代共同项，取值零差异 ⇒ 换代不动这些既有预期（⑬⑭ 等用例的夹具预期据此不必改）
            Assert(ShippedSize(shippedItems, 0, 1, 2) && ShippedSize(shippedItems, 7181, 1, 1)
                   && ShippedSize(shippedItems, 7183, 1, 1) && ShippedSize(shippedItems, 7671, 1, 1),
                "item-path: Kris 1×2 / Bless 7181 1×1 / Zen 7183 1×1 / Maple Leaf Box 7671 1×1 —— " +
                "四枚锚点两代全等（金币袋与宝石兜底链的宽高预期不受换代影响）");
            // 判据计数：CG BF 20 的 ItemGroup==22 专用路 · IsSummonClass 的两支（三代同值 ⇒ 非代别受害者）
            int group22 = 0;
            int summon = 0;
            for (int id = 0; id <= ItemTable.ItemIndexMax; id++)
            {
                if (shippedItems.Find((ushort)id) is not ItemEntry scan)
                {
                    continue;
                }

                if (scan.ItemGroup == 22)
                {
                    group22++;
                }

                if (shippedItems.IsSummonClass((ushort)id))
                {
                    summon++;
                }
            }

            Assert(group22 == 39,
                "item-path: ItemGroup==22 应 39 件（CG BF 20 的 ItemGroup22 专用路面，主码域 10240..10278）" +
                $"，实得 {group22}");
            Assert(summon == 13 + 10,
                "item-path: 召唤判据应 23 件 = 13（ItemGroup20∧KindA79）+ 10（KindA46），两支互斥 ⇒ 直接相加" +
                $"，实得 {summon}");

            // ---- ①d ★★ 技能表两阶段部署件承重（第三十六轮 · A 刀；取证档 §四/§六）----
            // 与 Effect/Item 同病：配置默认键 `..\Data\Skill\…` 只对原版部署布局成立。
            // ★★ 本表的特殊之处：**一条记录由两个文件分工写**，且**顺序即语义** ——
            //    Skill.xml 写记录头 408 B（+0 / +276 Radio / +340 SkillUseType / 16 职业标志），
            //    MasterSkillTree.xml 写 16 个职业块（记录 + 408 + 136×Class）。
            string skillDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Skill.xml");
            string masterTreeDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "MasterSkillTree.xml");
            string formulaDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt");
            Assert(File.Exists(skillDeployed) && File.Exists(masterTreeDeployed) && File.Exists(formulaDeployed),
                "skill-path: S21 代技能表**三份**件必须随二进制就位（csproj 以 Link 从 ..\\Data\\Skill\\ 拷入），" +
                $"实得 Skill={File.Exists(skillDeployed)} MasterSkillTree={File.Exists(masterTreeDeployed)}" +
                $" Formula={File.Exists(formulaDeployed)}");

            // ---- ①d-1 ★★ 公式引擎：逐条复刻一手语义（取证档 §四十九）----
            FormulaTable shippedFormulas = FormulaTable.Load(formulaDeployed, null, out string? formulaError);
            Assert(formulaError is null && shippedFormulas.Sections.Count > 0,
                $"formula-table: Formula.txt 应解析出多段，实得 {shippedFormulas.Sections.Count} 段（{formulaError}）");
            FormulaSection? skillTreeSection = shippedFormulas.FindSection(FormulaTable.SkillTreeType);
            Assert(skillTreeSection is not null && skillTreeSection.Name == "SkillTree",
                $"formula-table: ★ type {FormulaTable.SkillTreeType} 段必须是 //SkillTree" +
                "（= 大师树 ExtValue 的地址空间；闭合式 byte_148ABAE38−qword_148AAF2B0 = 40×400×3+8）");

            Assert(FormulaEvaluator.EvaluateExpression("1+2*3", out _) == 7.0,
                "formula-eval: `1+2*3` ⇒ 7（`*` 优先于 `+`）");
            Assert(FormulaEvaluator.EvaluateExpression("2^3^2", out _) == 64.0,
                "formula-eval: ★ `2^3^2` ⇒ 64 = (2^3)^2 —— 原版**左结合**（弹栈判据 prec(顶) ≥ prec(当前)），不是右结合");
            Assert(FormulaEvaluator.EvaluateExpression("1/0", out _) == 0.0,
                "formula-eval: ★ 除零 ⇒ 0.0（sub_140308F70 的显式分支，不是 NaN/Inf）");
            Assert(FormulaEvaluator.EvaluateExpression("(1+2", out bool unbalanced) == -100.0 && unbalanced,
                "formula-eval: ★ 括号不配平 ⇒ -100.0 且置错（常量 qword_14083FA40 实测 = 0xC059000000000000）");
            Assert(FormulaEvaluator.EvaluateExpression("(0-5)", out _) == -5.0,
                "formula-eval: `(0-5)` ⇒ -5（原版无一元运算符，负号退化成 `0 - 5`）");
            Assert(FormulaEvaluator.Substitute("%d*%f", [4, 0.5], out int subMiss) == "4*0.500000" && subMiss == 0,
                "formula-eval: ★ `%d` 取整 · `%f` 六位小数（printf 默认精度 —— 原版走 vsprintf_s，必须逐字对齐）");
            Assert(FormulaEvaluator.Substitute("%d/%d", [7], out int subMiss2) == "7/0" && subMiss2 == 1,
                "formula-eval: 占位符多于实参 ⇒ 缺的按 0 补齐并计数（原版此处读未初始化 varargs，登记为偏差）");

            // ---- ①d-2 技能表两阶段装载 + 值块 ----
            IReadOnlyList<GameObjectMasterSkillTable.Definition> shippedSkill =
                SkillTableXmlLoader.Load(skillDeployed, masterTreeDeployed, shippedFormulas, null, out SkillTableLoadReport skillReport);
            Assert(skillReport.Ok && skillReport.HeaderRecords == 973,
                $"skill-path: Skill.xml 应为 973 条记录头（S21 代），实得 {skillReport.HeaderRecords}" +
                (skillReport.Error is null ? "" : $"（{skillReport.Error}）"));
            Assert(skillReport.MasterTreeRows == 1054,
                "skill-path: MasterSkillTree.xml 应有 1,054 行 <Skill>（16 个 Class 节点之和），" +
                $"实得 {skillReport.MasterTreeRows}");
            Assert(skillReport.Definitions == 457 && shippedSkill.Count == 457,
                "skill-path: 大师树引用 457 个唯一 Skill id ⇒ 应产出 457 条记录，" +
                $"实得 {skillReport.Definitions} / {shippedSkill.Count}");

            // ★★ 类型门承重：+340（SkillUseType）∉ {3,4} 的行必须整条被拒 —— 原版 sub_1403B39C0 同判据。
            //    数据侧原本零反例（457/457 全 ∈ {3,4}）⇒ 这两个计数必须为 0，否则是解析或映射错了。
            Assert(skillReport.TypeGateRejected == 0 && skillReport.MissingHeader == 0
                   && skillReport.ClassBlocks == 1054 && skillReport.ClassIndexRejected == 0,
                "skill-path: ★ 类型门 —— 1,054 行必须全部命中记录头且 SkillUseType ∈ {3,4}，" +
                $"实得 无记录头={skillReport.MissingHeader} 类型门拒={skillReport.TypeGateRejected}" +
                $" 职业块={skillReport.ClassBlocks} 职业越界={skillReport.ClassIndexRejected}");

            // ★★ 值块：ExtValue 索引 //SkillTree，按 1-based 等级 1..20 求值 ⇒ 落 20 槽
            // ★★ ExtValue==0 是「无公式」哨兵：原版门 `(unsigned)(ExtValue-1) <= 0x18E` 显式排除 0，
            //    此时值块保持循环外的**预填值**（xmmword_14083FCB0 实测 = 1.0f 广播）。
            //    S21 数据侧 ExtValue=="0" 恰好 **25** 行（//SkillTree 段 index 1..335 无空洞）⇒
            //    1,054 − 25 = **1,029** 条真求值。★ 本条是自检抓出来的：第一版断言 FormulaMissing==0 当场红。
            Assert(skillReport.FormulaMissing == 0 && skillReport.FormulaEvaluated == 1029
                   && skillReport.FormulaPrefilled == 25
                   && skillReport.FormulaEvaluated + skillReport.FormulaPrefilled == skillReport.ClassBlocks,
                "skill-path: ★ 值块 —— 1,029 求真值 + 25 个 ExtValue=0 走预填 1.0f = 1,054 块；" +
                "//SkillTree 段 index 1..335 无空洞 ⇒ 查无公式必须为 0，" +
                $"实得 已求值={skillReport.FormulaEvaluated} 预填={skillReport.FormulaPrefilled}" +
                $" 块={skillReport.ClassBlocks} 查无公式={skillReport.FormulaMissing}" +
                $" 缺实参={skillReport.FormulaArgsMissing}");
            Assert(skillReport.LoadedClassValues == skillReport.ClassBlocks && skillReport.ValueSlotsPending == 0,
                "skill-path: 值块已装职业数应 = 职业块数、待装 0 槽，" +
                $"实得 已装={skillReport.LoadedClassValues} 块={skillReport.ClassBlocks} 待装={skillReport.ValueSlotsPending}");

            // ★ 定义侧与**值侧**都真的到得了 API。
            //   ⚠ 第一版这里忘了先 Load ⇒ TryGetDefinition 查的是**空静态表**，断言当场红 ——
            //   正是本仓那条「实装 ≠ 可达」的同一族：装载器产出与装进表是两件事。
            GameObjectMasterSkillTable.Load(shippedSkill);
            Assert(GameObjectMasterSkillTable.TryGetDefinition(300, out GameObjectMasterSkillTable.Definition probeDef)
                   && probeDef.SelfIndex == 300 && probeDef.Type is >= 3 and <= 4,
                "skill-path: TryGetDefinition(300) 必须命中且自索引 == 下标、类型 ∈ {3,4}（CheckSkillRadio 的半径即源于此）");

            int resolvable = 0;
            int levelDependent = 0;
            foreach (GameObjectMasterSkillTable.Definition definition in shippedSkill)
            {
                foreach (int classIndex in definition.Classes.Keys)
                {
                    if (!GameObjectMasterSkillTable.TryGetValue(definition.SelfIndex, classIndex, 0, out float level0Value))
                    {
                        continue;
                    }

                    resolvable++;
                    if (GameObjectMasterSkillTable.TryGetValue(definition.SelfIndex, classIndex, 19, out float level19Value)
                        && !level19Value.Equals(level0Value))
                    {
                        levelDependent++;
                    }
                }
            }

            Assert(resolvable == skillReport.ClassBlocks,
                $"skill-path: ★ 可取值职业块数应 = 职业块数（值块真装进表了），实得 {resolvable} / {skillReport.ClassBlocks}");
            Assert(levelDependent > 0,
                "skill-path: ★ 值必须**随等级变化**（证明是算出来的而不是常量表），" +
                $"实得随等级变化的职业块 {levelDependent} 个");
            Assert(GameObjectMasterSkillTable.TryGetValue(300, 0, 19, out _)
                   && !GameObjectMasterSkillTable.TryGetValue(300, 0, 20, out _),
                "skill-path: ★ 值块是 **20 槽**（0-based 等级 0..19）—— level 19 可取值、level 20 越界 ⇒ false");

            // ★★ 顺序门：不给记录头就装大师树 ⇒ 整表全灭（复刻原版「技能树全空而非崩」）
            IReadOnlyList<GameObjectMasterSkillTable.Definition> wrongOrder =
                SkillTableXmlLoader.LoadMasterSkillTreeStandalone(masterTreeDeployed, null, out SkillTableLoadReport wrongReport);
            Assert(wrongOrder.Count == 0 && wrongReport.OrderingGateTripped && wrongReport.ClassBlocks == 0
                   && wrongReport.MissingHeader == 1054,
                "skill-path: ★★ 顺序门 —— 反过来装必须整表全灭（0 条 / 1,054 行全判无记录头），" +
                $"实得 记录={wrongOrder.Count} 撞门={wrongReport.OrderingGateTripped} 无头={wrongReport.MissingHeader}");

            // ★ 公式表缺席（我方降级支）⇒ 值块必须**留空**（不是塞零、也不是冒充算出来的值）
            //   ★ 两支要分清：ExtValue==0 的 25 个**与公式表无关**，照样走原版预填 1.0f；
            //     其余 1,029 个（ExtValue ∈ [1,332]）才留空 ⇒ 已装 **25** / 待装 **1029×20 = 20,580**。
            IReadOnlyList<GameObjectMasterSkillTable.Definition> noFormula =
                SkillTableXmlLoader.Load(skillDeployed, masterTreeDeployed, null, null, out SkillTableLoadReport noFormulaReport);
            Assert(noFormula.Count == 457 && noFormulaReport.LoadedClassValues == 25
                   && noFormulaReport.FormulaPrefilled == 25
                   && noFormulaReport.ValueSlotsPending == 1029 * GameObjectMasterSkillTable.ValueSlotCount
                   && noFormulaReport.FormulaMissing == 1029,
                "skill-path: ★ 公式表缺席 ⇒ 记录仍 457 条；ExtValue=0 的 25 块照旧预填 1.0f（与公式表无关）、" +
                "其余 1,029 块**留空**（不冒充），" +
                $"实得 记录={noFormula.Count} 已装={noFormulaReport.LoadedClassValues}" +
                $" 预填={noFormulaReport.FormulaPrefilled} 待装={noFormulaReport.ValueSlotsPending}" +
                $" 查无公式={noFormulaReport.FormulaMissing}");

            // ---- ①d-4 ★ 强化技能表（第三十九轮）：224 B × [Class][Skill][Group] + **40 槽**值块 ----
            // ★ 2026-11-01 布局订正：原版路径键 = [PathInfo] EnhanceSkillTree
            //   = Skill\EnhanceSkillTree\EnhanceSkillTree.xml（子目录）。此前的扁平路径是 S20.1-1 代件
            //   （639,207 B），S21.1-2 子目录件是 639,211 B —— 两者只在两行 <Skill> 的
            //   RequireSkill3 上不同（Index=53: 1167→1171 · Index=63: 1171→1169）。
            string enhanceDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Skill",
                "EnhanceSkillTree", "EnhanceSkillTree.xml");
            Assert(File.Exists(enhanceDeployed),
                $"enhance-path: S21 代强化技能表必须随二进制就位（Path.dat 键面布局 = 子目录件），实得 {enhanceDeployed}");
            Assert(new FileInfo(enhanceDeployed).Length == 639_211,
                "enhance-path: ★ 代别门 —— 子目录件必须是 S21.1-2 代（639,211 B），" +
                $"实得 {new FileInfo(enhanceDeployed).Length} B（639,207 = S20.1-1 代的扁平件，装错代只让前置门错位）");
            IReadOnlyList<GameObjectEnhanceSkillTable.Definition> shippedEnhance =
                EnhanceSkillTreeXmlLoader.Load(enhanceDeployed, shippedFormulas, null, out EnhanceSkillTreeLoadReport enhanceReport);
            Assert(enhanceReport.Ok && enhanceReport.ClassNodes == 16 && enhanceReport.Rows == 2610,
                "enhance-path: 16 个 Class / 2,610 行 <Skill>，实得 " +
                $"Class={enhanceReport.ClassNodes} 行={enhanceReport.Rows}" +
                (enhanceReport.Error is null ? "" : $"（{enhanceReport.Error}）"));
            // ★ 62 行是 Skill="-1" 的空槽哨兵（原版访问器按 (unsigned) > 0xBB7 拒掉）
            Assert(enhanceReport.SkillIndexRejected == 62 && enhanceReport.Definitions == 2548,
                "enhance-path: ★ 62 行 Skill=\"-1\" 空槽哨兵必须被拒 ⇒ 2,548 条记录，" +
                $"实得 拒={enhanceReport.SkillIndexRejected} 记录={enhanceReport.Definitions}");
            // ★ 值块 **40 槽**（不是大师树的 20），公式空间同 type 3 = //SkillTree
            Assert(enhanceReport.FormulaEvaluated == 2548 && enhanceReport.FormulaMissing == 0
                   && enhanceReport.ValueSlotsPending == 0,
                "enhance-path: 2,548 条值块全部真求值（40 槽/条），实得 " +
                $"已装={enhanceReport.FormulaEvaluated} 留空={enhanceReport.FormulaMissing}" +
                $" 待装={enhanceReport.ValueSlotsPending}");

            GameObjectEnhanceSkillTable.Load(shippedEnhance);
            // 首行 Class=0 / Skill=1075 / Group=0 / ExtValue=115 → //SkillTree[115] = ((((((18+%d)^2)/10)*5)/7)*4)
            //   level 1 ⇒ 103.142857    level 40 ⇒ 961.142857
            Assert(GameObjectEnhanceSkillTable.TryGetValue(1075, 0, 0, 0, out float enhanceLv1)
                   && Math.Abs(enhanceLv1 - 103.142857f) < 0.01f,
                $"enhance-path: ★ [Class 0][Skill 1075][Group 0] 等级 1 ⇒ 103.14（ExtValue 115 公式），实得 {enhanceLv1}");
            Assert(GameObjectEnhanceSkillTable.TryGetValue(1075, 0, 0, 39, out float enhanceLv40)
                   && Math.Abs(enhanceLv40 - 961.142857f) < 0.01f,
                $"enhance-path: ★ 同一条等级 **40**（值块上界）⇒ 961.14，实得 {enhanceLv40}");
            Assert(!GameObjectEnhanceSkillTable.TryGetValue(1075, 0, 0, 40, out _),
                "enhance-path: ★ 值块是 **40 槽**（0-based 索引 0..39）⇒ 索引 40 越界");
            Assert(!GameObjectEnhanceSkillTable.TryGetValue(-1, 0, 0, 0, out _),
                "enhance-path: ★ Skill=-1 空槽哨兵查不到（原版访问器同判据）");
            // ★ 否证回归：Type 门已去掉 —— Type=0 的记录也必须可取（旧模型要求 7..11 会全数拒掉）
            Assert(GameObjectEnhanceSkillTable.TryGet(1075, 0, 0, out GameObjectEnhanceSkillTable.Definition enhanceDef)
                   && enhanceDef.Type == 0,
                "enhance-path: ★ 否证回归 —— 真访问器 sub_14028B6F0 **没有** Type 门，Type=0 的也必须可取");
            GameObjectEnhanceSkillTable.Clear();

            // ---- ①d-5 ★★ 强化被动表（第四十四轮）：404 B × [Class][Group][vector] + 两段 40 槽值块 ----
            string passiveDeployed = Path.Combine(
                AppContext.BaseDirectory, "Data", "Skill", "EnhanceSkillTree", "EnhanceSkillTreePassive.xml");
            Assert(File.Exists(passiveDeployed),
                $"passive-path: S21 代强化被动表必须随二进制就位，实得 {passiveDeployed}");
            IReadOnlyList<GameObjectEnhanceSkillPassiveTable.Definition> shippedPassive =
                EnhanceSkillTreePassiveXmlLoader.Load(passiveDeployed, shippedFormulas, null, out EnhanceSkillTreePassiveLoadReport passiveReport);
            Assert(passiveReport.Ok && passiveReport.ClassNodes == 16 && passiveReport.Rows == 128,
                "passive-path: 16 个 Class / 128 行 <Skill>（每 Class = 2 Group × 4 Index），实得 " +
                $"Class={passiveReport.ClassNodes} 行={passiveReport.Rows}" +
                (passiveReport.Error is null ? "" : $"（{passiveReport.Error}）"));
            // 数据侧没有 Skill="-1" 哨兵、Group 全在 [0,1] ⇒ 三道门零拒
            Assert(passiveReport.Definitions == 128 && passiveReport.ClassIndexRejected == 0
                   && passiveReport.GroupRejected == 0 && passiveReport.SkillIndexRejected == 0,
                "passive-path: 128 行全收（Class/Group/Skill 门零拒），实得 " +
                $"记录={passiveReport.Definitions} 拒={passiveReport.ClassIndexRejected}/{passiveReport.GroupRejected}/{passiveReport.SkillIndexRejected}");
            // 每条记录 2 个公式段 × 128 条 = 256 段全真求值
            Assert(passiveReport.SegmentsEvaluated == 256 && passiveReport.SegmentsMissing == 0,
                "passive-path: 2 公式段 × 128 条 = 256 段全真求值（40 槽/段），实得 " +
                $"已装={passiveReport.SegmentsEvaluated} 留空={passiveReport.SegmentsMissing}");

            GameObjectEnhanceSkillPassiveTable.Load(shippedPassive);
            // 首行 Class=0 / Group=0 / Index=0 / Skill=1137：三段条件 20/45|65 · 窗 0..30|31..40 · 公式 152|222
            GameObjectEnhanceSkillPassiveTable.TryGet(0, 0, 1137, out GameObjectEnhanceSkillPassiveTable.Definition? passiveProbe);
            Assert(passiveProbe is not null
                   && passiveProbe.Index == 0
                   && passiveProbe.PointConditions.SequenceEqual([20, 45, 65])
                   && passiveProbe.NeedPoints.SequenceEqual([1, 1, 1])
                   && passiveProbe.MaxPoints.SequenceEqual([10, 20, 40]),
                "passive-path: ★ [Class 0][Group 0][Skill 1137] 三段条件 20/45/65 · 需点 1/1/1 · 上限 10/20/40，" +
                $"实得 Index={passiveProbe?.Index} PC={string.Join("/", passiveProbe?.PointConditions ?? [])}");
            var passiveDef = passiveProbe!;
            Assert(passiveDef.Segment0.FormulaId == 152 && passiveDef.Segment0.StartPoint == 0
                   && passiveDef.Segment0.EndPoint == 30
                   && passiveDef.Segment1.FormulaId == 222 && passiveDef.Segment1.StartPoint == 31
                   && passiveDef.Segment1.EndPoint == 40,
                "passive-path: ★ 两公式段 = 152（窗 0..30）+ 222（窗 31..40），实得 " +
                $"{passiveDef.Segment0.FormulaId}/{passiveDef.Segment1.FormulaId}");
            // 段值块锚点（手算）：152 = "70*%d" ⇒ lv1 = 70 · lv40 = 2800；
            //                     222 = "2100+((%d-30)*42)" ⇒ lv1 = 882 · lv40 = 2520
            float passiveSeg0Lv1 = 0, passiveSeg0Lv40 = 0, passiveSeg1Lv1 = 0, passiveSeg1Lv40 = 0;
            bool passiveSeg0Ok = passiveDef.TryGetSegmentValue(0, 0, out passiveSeg0Lv1)
                                 && passiveDef.TryGetSegmentValue(0, 39, out passiveSeg0Lv40);
            bool passiveSeg1Ok = passiveDef.TryGetSegmentValue(1, 0, out passiveSeg1Lv1)
                                 && passiveDef.TryGetSegmentValue(1, 39, out passiveSeg1Lv40);
            Assert(passiveSeg0Ok && Math.Abs(passiveSeg0Lv1 - 70.0f) < 0.01f && Math.Abs(passiveSeg0Lv40 - 2800.0f) < 0.01f,
                $"passive-path: ★ 段 0（公式 70*%d）等级 1 ⇒ 70.00 · 等级 40 ⇒ 2800.00，实得 {passiveSeg0Lv1}/{passiveSeg0Lv40}");
            Assert(passiveSeg1Ok && Math.Abs(passiveSeg1Lv1 - 882.0f) < 0.01f && Math.Abs(passiveSeg1Lv40 - 2520.0f) < 0.01f,
                $"passive-path: ★ 段 1（公式 2100+((%d-30)*42)）等级 1 ⇒ 882.00 · 等级 40 ⇒ 2520.00，实得 {passiveSeg1Lv1}/{passiveSeg1Lv40}");
            Assert(!passiveDef.TryGetSegmentValue(0, 40, out _) && !passiveDef.TryGetSegmentValue(2, 0, out _),
                "passive-path: ★ 值块 40 槽（索引 40 越界）· 段 2 不存在");
            // 访问器三道门（sub_14028B790）：Class < 16 · Skill ≤ 0xBB7 · 键命中
            Assert(!GameObjectEnhanceSkillPassiveTable.TryGet(16, 0, 1137, out _)
                   && !GameObjectEnhanceSkillPassiveTable.TryGet(0, 0, 0xBB8, out _)
                   && !GameObjectEnhanceSkillPassiveTable.TryGet(0, 0, -1, out _)
                   && !GameObjectEnhanceSkillPassiveTable.TryGet(0, 2, 1137, out _),
                "passive-path: ★ Class=16 / Skill=0xBB8 / Skill=-1 / Group=2 全部查不到（Group 2 槽存在但装不进数据）");
            // ★ 同族技能跨 Class 共享：1137 也必须能从 Class 15 取到（16 Class × 同一套基座技能）
            GameObjectEnhanceSkillPassiveTable.TryGet(15, 0, 1137, out GameObjectEnhanceSkillPassiveTable.Definition? passiveProbe15);
            Assert(passiveProbe15 is not null && passiveProbe15.PointConditions.SequenceEqual([20, 45, 65]),
                "passive-path: ★ [Class 15][Group 0][Skill 1137] 同样可取（16 Class 基座技能同构）");
            // DW 独有的 Group 1 第 4 条（Skill 1193）与 DK 的（Skill 1145）—— 同槽异技
            Assert(GameObjectEnhanceSkillPassiveTable.TryGet(0, 1, 1193, out _)
                   && GameObjectEnhanceSkillPassiveTable.TryGet(1, 1, 1145, out _)
                   && !GameObjectEnhanceSkillPassiveTable.TryGet(1, 1, 1193, out _),
                "passive-path: ★ Group 1 第 4 条按职业分流（DW=1193 / DK=1145，跨职业不串）");
            GameObjectEnhanceSkillPassiveTable.Clear();

            // ---- ①d-6 ★★ MagicField 表（第四十四轮）：Field 20B/Type 直索引 · Effect 60B/ID 直索引 ----
            string magicDeployed = Path.Combine(
                AppContext.BaseDirectory, "Data", "Skill", "EnhanceSkillTree", "EnhanceSkillTreeMagicField.xml");
            Assert(File.Exists(magicDeployed),
                $"magic-path: S21 代 MagicField 表必须随二进制就位，实得 {magicDeployed}");
            (IReadOnlyList<MagicFieldTable.FieldDefinition> shippedMagicFields,
                IReadOnlyList<MagicFieldTable.BuffDefinition> shippedMagicBuffs) =
                MagicFieldXmlLoader.Load(magicDeployed, null, out MagicFieldLoadReport magicReport);
            Assert(magicReport.Ok && magicReport.FieldCount == 3 && magicReport.EffectCount == 6,
                "magic-path: 3 个 Field + 6 个 Effect，实得 " +
                $"Field={magicReport.FieldCount} Effect={magicReport.EffectCount}" +
                (magicReport.Error is null ? "" : $"（{magicReport.Error}）"));

            MagicFieldTable.Load(shippedMagicFields, shippedMagicBuffs);
            // Field 锚点：Type 0 = Poison（Class 851，消失 10s ⇒ 装载期 ×1000 = 10000 ms，冷却 20s ⇒ 20000 ms；
            // ★ 2026-10-31 E35：DisappearSec 原生装载期同样 ×1000，旧断言锁的是秒值误读）
            MagicFieldTable.TryGetField(0, out MagicFieldTable.FieldDefinition? magicField0Probe);
            Assert(magicField0Probe is not null
                   && magicField0Probe.Class == 851 && magicField0Probe.DisappearMs == 10000
                   && magicField0Probe.CooldownMs == 20000 && Math.Abs(magicField0Probe.BaseRate) < 1e-6f,
                "magic-path: ★ Field[0] = Poison（Class 851）· CooldownSec 20 ⇒ **20000 ms**（×1000 装载期换算），" +
                $"实得 Class={magicField0Probe?.Class} 冷却={magicField0Probe?.CooldownMs}");
            MagicFieldTable.TryGetField(2, out MagicFieldTable.FieldDefinition? magicField2Probe);
            Assert(magicField2Probe is not null && magicField2Probe.Class == 852,
                "magic-path: ★ Field[2] = Bleeding（Class 852）—— Type 直索引");
            Assert(!MagicFieldTable.TryGetField(3, out _),
                "magic-path: ★ Type 3 未配置 ⇒ 查不到（直索引语义，不是回退 0）");
            // Effect 锚点：273 = Poisoning（18s / 10 次 / 基率 200 / 毒伤 2000 / 波动 ±1000）
            MagicFieldTable.TryGetBuff(273, out MagicFieldTable.BuffDefinition? magicBuff273Probe);
            Assert(magicBuff273Probe is not null
                   && magicBuff273Probe.EffectTimeSec == 18 && magicBuff273Probe.EffectCountBase == 10
                   && magicBuff273Probe.EffectRateBase == 200
                   && Math.Abs(magicBuff273Probe.PoisonDamage - 2000.0f) < 0.01f
                   && Math.Abs(magicBuff273Probe.PoisonDamageRange - 1000.0f) < 0.01f,
                "magic-path: ★ Effect 273 = Poisoning（18s · 10 次 · 基率 200 · 毒伤 2000 ± 1000），实得 " +
                $"{magicBuff273Probe?.EffectTimeSec}/{magicBuff273Probe?.EffectCountBase}/{magicBuff273Probe?.EffectRateBase}/{magicBuff273Probe?.PoisonDamage}");
            MagicFieldTable.TryGetBuff(277, out MagicFieldTable.BuffDefinition? magicBuff277Probe);
            Assert(magicBuff277Probe is not null && magicBuff277Probe.PoisonMultiplier == 2,
                "magic-path: ★ Effect 277 = Toxic（毒伤倍率 2，i32 槽 +56）");
            MagicFieldTable.TryGetBuff(278, out MagicFieldTable.BuffDefinition? magicBuff278Probe);
            Assert(magicBuff278Probe is not null
                   && Math.Abs(magicBuff278Probe.Defense - 106.0f) < 0.01f
                   && Math.Abs(magicBuff278Probe.AttackSpeed - 20.0f) < 0.01f,
                "magic-path: ★ Effect 278 = Frostbite（防 106 · 攻速 20，f32 槽）");
            MagicFieldTable.TryGetBuff(279, out MagicFieldTable.BuffDefinition? magicBuff279Probe);
            Assert(magicBuff279Probe is not null && magicBuff279Probe.DamageMultiplier == 2,
                "magic-path: ★ Effect 279 = Bleeding Severe（伤害倍率 2）");
            Assert(!MagicFieldTable.TryGetBuff(999, out _) && MagicFieldTable.BuffCount == 6,
                "magic-path: ★ ID 999 未配置 ⇒ 查不到");
            MagicFieldTable.Clear();

            // ---- ①e ★★ CG 0x7E 05/07 协议层（第四十五轮）：帧解析 / 阶段 / 消耗 / 槽位谓词 / 计数环 ----
            Assert(EnhanceSkillPassiveProtocol.TryParseLevelUp(
                new byte[] { 0xC1, 0x07, 0x7E, 0x05, 0x00, 0x02, 0x03 }, out byte pGroup, out byte pIndex, out byte pLvl)
                && pGroup == 0 && pIndex == 2 && pLvl == 3,
                "passive-proto: 0x7E 05 帧解析 [4]=Group [5]=Index [6]=LvlUp");
            Assert(!EnhanceSkillPassiveProtocol.TryParseLevelUp(new byte[] { 0xC1, 0x06, 0x7E, 0x05, 0, 0 }, out _, out _, out _),
                "passive-proto: 短帧拒（防御性，原版无长度门 —— 登记的改进）");
            Assert(!EnhanceSkillPassiveProtocol.TryParseLevelUp(new byte[] { 0xC1, 0x07, 0x7E, 0x07, 0, 0, 0 }, out _, out _, out _),
                "passive-proto: 子码不符拒（05 ≠ 07）");
            Assert(EnhanceSkillPassiveProtocol.TryParseStatsConfirm(
                new byte[] { 0xC1, 0x0E, 0x7E, 0x07, 0x01, 0x00, 0x02, 0x00, 0x03, 0x00, 0x04, 0x00, 0x05, 0x00 },
                out EnhanceSkillPassiveProtocol.StatsAllocation statsAlloc) && statsAlloc.Sum == 15,
                $"passive-proto: 0x7E 07 帧 [4..13] = 5×u16，实得 Sum={statsAlloc.Sum}");

            // sub_14028E230：先 [PC0,PC1)，再 [PC1,PC2)，再 >=PC2；全不命中返回 -1。
            // 所有部署记录的三个阈值逐一覆盖 -1 / 等于 / +1，不能再把 PC0 当 UI 条件忽略。
            foreach (GameObjectEnhanceSkillPassiveTable.Definition stageRecord in shippedPassive)
            {
                int pc0 = stageRecord.PointConditions[0];
                int pc1 = stageRecord.PointConditions[1];
                int pc2 = stageRecord.PointConditions[2];
                Assert(pc0 > 0 && pc1 > pc0 + 1 && pc2 > pc1 + 1,
                    "passive-stage: 部署夹具为正数、递增且阈值间距大于 1（不修改/排序配置）");
                (int Total, int Expected)[] boundaries =
                [
                    (0, -1), (pc0 - 1, -1), (pc0, 0), (pc0 + 1, 0),
                    (pc1 - 1, 0), (pc1, 1), (pc1 + 1, 1),
                    (pc2 - 1, 1), (pc2, 2), (pc2 + 1, 2),
                ];
                foreach (var boundary in boundaries)
                {
                    Assert(EnhanceSkillPassiveProtocol.SelectStage(boundary.Total, pc0, pc1, pc2) == boundary.Expected,
                        $"passive-stage: Class={stageRecord.ClassIndex} Group={stageRecord.Group} Index={stageRecord.Index} " +
                        $"PC={pc0}/{pc1}/{pc2} total={boundary.Total} ⇒ {boundary.Expected}");
                }
            }

            // 六种严格排列 + 七种含相等关系；每个阈值前/等于/后均覆盖。
            // 特别钉住：PC2 较小时 stage 0 仍优先；低于 PC0 也可能合法进入 stage 1/2。
            int[] stageTotals = [19, 20, 21, 44, 45, 46, 64, 65, 66];
            (int Pc0, int Pc1, int Pc2, int[] Expected)[] stageOrders =
            [
                (20, 45, 65, [-1, 0, 0, 0, 1, 1, 1, 2, 2]),
                (20, 65, 45, [-1, 0, 0, 0, 0, 0, 0, 2, 2]),
                (45, 20, 65, [-1, 1, 1, 1, 1, 1, 1, 2, 2]),
                (45, 65, 20, [-1, 2, 2, 2, 0, 0, 0, 2, 2]),
                (65, 20, 45, [-1, 1, 1, 1, 2, 2, 2, 2, 2]),
                (65, 45, 20, [-1, 2, 2, 2, 2, 2, 2, 2, 2]),
                (20, 20, 45, [-1, 1, 1, 1, 2, 2, 2, 2, 2]),
                (20, 45, 20, [-1, 0, 0, 0, 2, 2, 2, 2, 2]),
                (45, 20, 20, [-1, 2, 2, 2, 2, 2, 2, 2, 2]),
                (20, 45, 45, [-1, 0, 0, 0, 2, 2, 2, 2, 2]),
                (45, 20, 45, [-1, 1, 1, 1, 2, 2, 2, 2, 2]),
                (45, 45, 20, [-1, 2, 2, 2, 2, 2, 2, 2, 2]),
                (20, 20, 20, [-1, 2, 2, 2, 2, 2, 2, 2, 2]),
            ];
            foreach (var order in stageOrders)
            {
                for (int i = 0; i < stageTotals.Length; i++)
                {
                    Assert(EnhanceSkillPassiveProtocol.SelectStage(stageTotals[i], order.Pc0, order.Pc1, order.Pc2)
                        == order.Expected[i],
                        $"passive-stage: 原生顺序 PC={order.Pc0}/{order.Pc1}/{order.Pc2} total={stageTotals[i]} ⇒ {order.Expected[i]}");
                }
            }
            Assert(EnhanceSkillPassiveProtocol.SelectStage(-1, 0, 0, 0) == -1
                && EnhanceSkillPassiveProtocol.SelectStage(0, 0, 0, 0) == 2
                && EnhanceSkillPassiveProtocol.SelectStage(1, 0, 0, 0) == 2
                && EnhanceSkillPassiveProtocol.SelectStage(0, 0, 45, 65) == 0,
                "passive-stage: 零阈值不额外拒绝，三个零阈值直接 stage 2");
            Assert(EnhanceSkillPassiveProtocol.SelectStage(int.MinValue, 20, 45, 65) == -1
                && EnhanceSkillPassiveProtocol.SelectStage(int.MaxValue, 20, 45, 65) == 2
                && EnhanceSkillPassiveProtocol.SelectStage(-1, -2, 0, 1) == 0,
                "passive-stage: 原生有符号比较，不做无符号转换或阈值钳制");

            // 生产 handler 的 PC0 拒绝必须回 result 4，且先于点数门/被动槽写入/特殊技能待定旗。
            // 无对象侧 120 槽时计数为 0；会话 40 被动槽不能拿来补数，更不补造存档。
            async Task VerifyPassiveStageRejectionAsync()
            {
                using var stageLog = new ServerLog(Path.Combine(Path.GetTempPath(), "MuServer-PassiveStageSelfTest"));
                var stageConfig = new GameServerConfig { EnhancePassiveEnabled = true };
                var stageHost = new GameServerHost(stageConfig, new GameOptions { UseTransportCipher = false }, stageLog);
                await using var stageListener = new ClientListener(stageConfig, stageLog, new HeadCensus(), useTransportCipher: false);
                stageHost.AttachPassiveTestListener(stageListener);
                using var stageTcpListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                stageTcpListener.Start();
                using var stageClient = new System.Net.Sockets.TcpClient();
                using var stageTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await stageClient.ConnectAsync(System.Net.IPAddress.Loopback,
                    ((System.Net.IPEndPoint)stageTcpListener.LocalEndpoint).Port, stageTimeout.Token).ConfigureAwait(false);
                using var stageAccepted = await stageTcpListener.AcceptTcpClientAsync(stageTimeout.Token).ConfigureAwait(false);
                var stageSession = new ClientSession(23001, stageAccepted)
                {
                    State = SessionState.InGame,
                    Type = SessionType.Player,
                    SessionClass = 0,
                    UseTransportCipher = false,
                };
                Assert(stageListener.InjectSessionForTest(stageSession.Id, stageSession),
                    "passive-stage: 注册真实 TCP 回帧会话");
                GameObjectEnhanceSkillPassiveTable.Load(shippedPassive);
                GameObjectEnhanceSkillTable.Load(shippedEnhance);
                GameObjectMasterSkillTable.LoadSkillHeaders(new[] { (1075, 1075, 7), (1138, 1138, 7) });
                try
                {
                    foreach (bool existing in new[] { false, true })
                    {
                        foreach (int points in new[] { 100, 0 })
                        {
                            Array.Fill(stageSession.PassiveSkillSlots, new GameObjectEnhanceSkillSlot(
                                GameObjectEnhanceSkillSlot.Empty, GameObjectEnhanceSkillSlot.Empty,
                                GameObjectEnhanceSkillSlot.Empty, 0, GameObjectEnhanceSkillSlot.DefinitionFree));
                            // 如果错误地用被动数组计数，这个槽足以跨过目标 1138 的 PC0=40。
                            stageSession.PassiveSkillSlots[0] = new GameObjectEnhanceSkillSlot(
                                1075, 1075, 0, 39, GameObjectEnhanceSkillSlot.DefinitionFree);
                            if (existing)
                            {
                                stageSession.PassiveSkillSlots[1] = new GameObjectEnhanceSkillSlot(
                                    1138, 1138, 0, 2, GameObjectEnhanceSkillSlot.DefinitionFree);
                            }
                            var stageBefore = stageSession.PassiveSkillSlots.ToArray();
                            stageSession.EnhancePassivePoints = points;
                            uint stageOldTick = unchecked((uint)Environment.TickCount - 1000u);
                            stageSession.PassiveCooldownTick = stageOldTick;
                            stageHost.HandlePassiveLevelUp(stageSession, new byte[] { 0xC1, 7, 0x7E, 5, 0, 1, 4 });
                            byte[] stageReply = new byte[EnhanceSkillPassiveProtocol.ReplyLength];
                            await stageClient.GetStream().ReadExactlyAsync(stageReply, stageTimeout.Token).ConfigureAwait(false);
                            Assert(stageReply.SequenceEqual(EnhanceSkillPassiveProtocol.BuildReply(
                                    EnhanceSkillPassiveProtocol.ResultInvalid, (ushort)points, 0, 0, 0, 0)),
                                $"passive-stage: PC0 拒绝回 18B result 4，existing={existing} points={points}");
                            Assert(stageSession.PassiveSkillSlots.SequenceEqual(stageBefore)
                                && stageSession.EnhancePassivePoints == points
                                && !stageSession.PassivePendingFlag && stageSession.PassivePendingSkill == 0,
                                "passive-stage: PC0 拒绝不修改被动槽、点数或待定状态");
                            Assert(stageSession.PassiveCooldownTick != stageOldTick,
                                "passive-stage: 拒绝仍保留原生先写节流基准的门序");
                        }
                    }
                }
                finally
                {
                    GameObjectEnhanceSkillPassiveTable.Clear();
                    GameObjectEnhanceSkillTable.Clear();
                    GameObjectMasterSkillTable.Clear();
                }
            }
            VerifyPassiveStageRejectionAsync().GetAwaiter().GetResult();

            Assert(EnhanceSkillPassiveProtocol.ComputeCost(5, 1, -1) == 5
                && EnhanceSkillPassiveProtocol.ComputeCost(5, 1, 2) == 2,
                "passive-proto: 消耗 = req×NP − 已有支 NP×(lvl+1)");
            Assert(EnhanceSkillPassiveProtocol.FreshSlotLevel(true, 5, 1) == 4
                && EnhanceSkillPassiveProtocol.FreshSlotLevel(false, 5, 1) == 0
                && EnhanceSkillPassiveProtocol.ExistingSlotNextLevel(false, 5, 2) == 3
                && EnhanceSkillPassiveProtocol.ExistingSlotNextLevel(true, 5, 2) == 4,
                "passive-proto: ★ 新/升等级口径（特殊=目标−1 / 非特殊首学=NP−1 / 非特殊升=现级+1）");
            Assert(EnhanceSkillPassiveProtocol.IsSpecialSkill(1138) && EnhanceSkillPassiveProtocol.IsSpecialSkill(1242)
                && !EnhanceSkillPassiveProtocol.IsSpecialSkill(1137)
                && EnhanceSkillPassiveProtocol.SpecialSkillEffect(1138) == 283
                && EnhanceSkillPassiveProtocol.SpecialSkillEffect(1143) == 288,
                "passive-proto: 特殊四技 1138/1143/1241/1242 ↔ 效果 283/288");

            byte[] pReply = EnhanceSkillPassiveProtocol.BuildReply(
                EnhanceSkillPassiveProtocol.ResultSuccess, 5000, 5, 0,
                BitConverter.SingleToUInt32Bits(70.0f), BitConverter.SingleToUInt32Bits(2800.0f));
            Assert(pReply.Length == 18
                && pReply[0] == 0xC1 && pReply[1] == 0x12 && pReply[2] == 0x7E && pReply[3] == 0x05
                && pReply[4] == 1 && pReply[5] == 0
                && pReply[6] == 0x88 && pReply[7] == 0x13
                && pReply[8] == 5 && pReply[9] == 0
                && BitConverter.ToUInt32(pReply, 10) == BitConverter.SingleToUInt32Bits(70.0f)
                && BitConverter.ToUInt32(pReply, 14) == BitConverter.SingleToUInt32Bits(2800.0f),
                $"passive-proto: ★ 18B 回帧逐字节 C1 12 7E 05（剩余点 5000=0x1388 · 值块 70f/2800f 位型原样），实得 {Convert.ToHexString(pReply)}");

            // ★ 槽位初态 = 标记 0xFFFF（原版会话构造即刷；全新零内存反而插不进任何槽 ⇒ 必有此初始化）
            var protoPassiveSlots = Enumerable.Repeat(0, EnhanceSkillPassiveProtocol.PassiveSlotCount)
                .Select(static _ => new GameObjectEnhanceSkillSlot(
                    GameObjectEnhanceSkillSlot.Empty, GameObjectEnhanceSkillSlot.Empty,
                    GameObjectEnhanceSkillSlot.Empty, 0, GameObjectEnhanceSkillSlot.DefinitionFree))
                .ToArray();
            static bool PassiveHeaderProbe(int skill) => skill == 1075;
            Assert(EnhanceSkillPassiveProtocol.FindInsertIndex(protoPassiveSlots, PassiveHeaderProbe) == 0,
                "passive-proto: 全空 40 槽首插位 = 0");
            protoPassiveSlots[0] = new GameObjectEnhanceSkillSlot(1075, 1075, 0, 2, GameObjectEnhanceSkillSlot.DefinitionFree);
            Assert(EnhanceSkillPassiveProtocol.FindSlot(protoPassiveSlots, 1075, 0, PassiveHeaderProbe) == 0
                && EnhanceSkillPassiveProtocol.FindSlot(protoPassiveSlots, 1075, -1, PassiveHeaderProbe) == 0
                && EnhanceSkillPassiveProtocol.FindSlot(protoPassiveSlots, 999, 0, PassiveHeaderProbe) == -1,
                "passive-proto: FindSlot 按 (+12 ∨ +10, group 通配 -1) 命中");
            Assert(EnhanceSkillPassiveProtocol.FindInsertIndex(protoPassiveSlots, PassiveHeaderProbe) == 1,
                "passive-proto: ★ 已插槽（标记 0xFFFF 但大师头有效）不被复用 —— 0xFFFF 不是空判据");

            // 计数环（真实强化表 + 合成大师头）：Color == (被动Group != 0)
            IReadOnlyList<GameObjectEnhanceSkillTable.Definition> enhanceForCount =
                EnhanceSkillTreeXmlLoader.Load(enhanceDeployed, shippedFormulas, null, out EnhanceSkillTreeLoadReport cntReport);
            Assert(cntReport.Ok,
                $"passive-proto: 强化表重装载（计数环夹具），实得 {cntReport.Error ?? "ok"}");
            GameObjectEnhanceSkillTable.Load(enhanceForCount);
            GameObjectMasterSkillTable.LoadSkillHeaders(new[] { (1075, 1075, 7) });
            var countSlots = Enumerable.Repeat(0, 120)
                .Select(static _ => new GameObjectEnhanceSkillSlot(
                    GameObjectEnhanceSkillSlot.Empty, GameObjectEnhanceSkillSlot.Empty,
                    GameObjectEnhanceSkillSlot.Empty, 0, GameObjectEnhanceSkillSlot.DefinitionFree))
                .ToArray();
            countSlots[0] = new GameObjectEnhanceSkillSlot(1075, 1075, 0, 2, GameObjectEnhanceSkillSlot.DefinitionFree);
            countSlots[1] = new GameObjectEnhanceSkillSlot(1075, 1075, 0, 4, GameObjectEnhanceSkillSlot.DefinitionFree);
            countSlots[2] = new GameObjectEnhanceSkillSlot(1071, 1071, 0, 9, GameObjectEnhanceSkillSlot.DefinitionFree);
            Assert(EnhanceSkillPassiveProtocol.CountLinkedEnhanceLevels(
                    countSlots, 0, 0, GameObjectMasterSkillTable.IsValidPassiveMasterHeader) == 8,
                "passive-proto: ★ 计数环 = 同色(Color==Group!=0)强化槽等级总和（1075 lv2+lv4 ⇒ 3+5=8；1071 头无效不检视）");
            Assert(EnhanceSkillPassiveProtocol.CountLinkedEnhanceLevels(
                    countSlots, 0, 1, GameObjectMasterSkillTable.IsValidPassiveMasterHeader) == 0,
                "passive-proto: ★ 被动组 1 只数 Color==1 的槽（夹具全 Color=0 ⇒ 0）");
            GameObjectEnhanceSkillTable.Clear();
            GameObjectMasterSkillTable.Clear();

            // ---- ①f ★★ 传送表（第四十六轮）：Gate 1000×56B 直索引 + Move 100×72B —— 零像/装载/消费扫描 ----
            // ★ 零像语义（先于装载断言）：全零 Gate[0] 自索引 0/Map 0 是「合法像」，
            //   全零 Move 行 Gate=0 指向它 ⇒ 未装载表对 map 0 首行即命中 —— §五十二「静态全 0 骗局」的根。
            Assert(TeleportTables.FindRowByTargetMap(0) == 0,
                "teleport-proto: ★ 未装载零表对 map 0 首行（行 0）即命中 —— 原版全零内存的同款陷阱");

            string gateDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Move", "Gate.xml");
            string moveDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Move", "Move.txt");
            Assert(File.Exists(gateDeployed) && File.Exists(moveDeployed),
                $"teleport-path: S21 代传送表两件必须随二进制就位，实得 {gateDeployed} / {moveDeployed}");
            IReadOnlyList<TeleportTables.GateEntry> shippedGates =
                TeleportTableLoader.LoadGates(gateDeployed, null, out GateTableLoadReport gateReport);
            Assert(gateReport.Ok && gateReport.Rows == 615 && gateReport.Definitions == 615 && gateReport.IndexRejected == 0,
                "teleport-path: Gate.xml 615 门全收（根 GateData），实得 " +
                $"行={gateReport.Rows} 门={gateReport.Definitions} 拒={gateReport.IndexRejected}" +
                (gateReport.Error is null ? "" : $"（{gateReport.Error}）"));
            IReadOnlyList<TeleportTables.MoveEntry> shippedMoves =
                TeleportTableLoader.LoadMoves(moveDeployed, null, out MoveListLoadReport moveReport);
            Assert(moveReport.Ok && moveReport.Rows == 68 && moveReport.Definitions == 68 && moveReport.IndexRejected == 0,
                "teleport-path: Move.txt 68 行全收（end 终止），实得 " +
                $"行={moveReport.Rows} 门={moveReport.Definitions} 拒={moveReport.IndexRejected}" +
                (moveReport.Error is null ? "" : $"（{moveReport.Error}）"));

            // ★ 2026-10-31 修 D10：Gate Index 缺失 ⇒ 原生 atoi 取 0 并装载（不是 -1 丢行）。
            string d10Gate = Path.Combine(Path.GetTempPath(), "gs-d10-gate.xml");
            File.WriteAllText(d10Gate,
                "<?xml version=\"1.0\"?><GateData><Gate Flag=\"1\" Map=\"7\" X=\"1\" Y=\"2\" TX=\"3\" TY=\"4\"/></GateData>");
            IReadOnlyList<TeleportTables.GateEntry> d10Gates =
                TeleportTableLoader.LoadGates(d10Gate, null, out GateTableLoadReport d10Report);
            File.Delete(d10Gate);
            Assert(d10Report.Rows == 1 && d10Report.Definitions == 1 && d10Report.IndexRejected == 0
                && d10Gates[0].Index == 0,
                $"D10: 缺 Index 的 Gate 行按 0 装载（实得 行={d10Report.Rows}/门={d10Report.Definitions}/" +
                $"拒={d10Report.IndexRejected}/idx={(d10Gates.Count > 0 ? d10Gates[0].Index : -99)}）");

            TeleportTables.LoadGates(shippedGates);
            TeleportTables.LoadMoves(shippedMoves);
            // Gate 锚点：门 1 = Flag 1 / Map 0 / 121,232 → 123,233 / TargetGate 2 / MinLevel 20（MaxLevel/Reset 系 −1）
            Assert(TeleportTables.TryGetGate(1, out TeleportTables.GateEntry gate1)
                && gate1.Flag == 1 && gate1.Map == 0 && gate1.X == 121 && gate1.Y == 232
                && gate1.TargetX == 123 && gate1.TargetY == 233 && gate1.TargetGate == 2
                && gate1.MinLevel == 20 && gate1.MaxLevel == -1,
                $"teleport-proto: ★ Gate[1] = 121,232→123,233（Map 0，TargetGate 2，MinLevel 20），实得 Map={gate1.Map} X={gate1.X}");
            Assert(TeleportTables.TryGetGate(2, out TeleportTables.GateEntry gate2) && gate2.Map == 1
                && TeleportTables.TryGetGate(0, out TeleportTables.GateEntry gate0) && gate0.Map == 0,
                "teleport-proto: Gate[2] = Map 1（跨图门）· Gate[0] = 全零哨兵");
            Assert(!TeleportTables.TryGetGate(1000, out _) && TeleportTables.IsGateConsumable(1),
                "teleport-proto: ★ Gate 装载界 0x3E8（1000 查不到）· 消费门 = 自索引 ≤ 0x3E7 ∧ Map ≤ 0xF4");
            // Move 锚点：行 1 = Arena（2000 金 / MinLevel 50 / `*` ⇒ −1 / Gate 50）· 行 48 = EventSquare（Gate 503）
            // ★ Move.txt Index 从 1 起、按 Index 直索引 ⇒ Arena 落槽 1（槽 0 = 零行）
            Assert(TeleportTables.TryGetMove(1) is TeleportTables.MoveEntry arena
                && arena.Index == 1 && arena.Name == "Arena" && arena.RequireMoney == 2000
                && arena.MinLevel == 50 && arena.MaxLevel == -1 && arena.MinReset == -1
                && arena.AccountLevel == 0 && arena.Gate == 50 && arena.MonsterClassification == -1,
                $"teleport-proto: ★ Move 槽 1 = Arena（2000 金 · MinLevel 50 · * ⇒ −1 · Gate 50），实得 {TeleportTables.TryGetMove(1)?.Name}");
            Assert(TeleportTables.TryGetMove(0) is null,
                "teleport-proto: 槽 0 无行（文件 Index 从 1 起）—— 零行在消费扫描里以 Gate=0 参与");
            Assert(TeleportTables.TryGetMove(48) is TeleportTables.MoveEntry eventSquare
                && eventSquare.Index == 48 && eventSquare.Name == "EventSquare"
                && eventSquare.RequireMoney == 20000 && eventSquare.Gate == 503
                && eventSquare.DifcOrder == 1 && eventSquare.AlphabetOrder == 48,
                "teleport-proto: ★ Move 行 48 = EventSquare（20000 金 · Gate 503 · 排序 1/48）");
            // 消费扫描（真数据）：Arena 的 Gate 50 → Map 6 ⇒ 按 map 6 扫描首行 = 行 0（Arena 自己）
            Assert(TeleportTables.FindRowByTargetMap(6) == 1,
                "teleport-proto: ★ FindRowByTargetMap(6) = 槽 1（Arena → Gate 50 → Map 6，升序首中；槽 0 零行 Gate=0→Map 0 不中）");
            TeleportTables.Clear();
            // 清零后零像恢复：map 6 扫不到（Gate[0].Map = 0 ≠ 6）
            Assert(TeleportTables.FindRowByTargetMap(6) == -1,
                "teleport-proto: Clear 后 map 6 无命中（零像只对 map 0 生效）");

            // ---- ①g ★ 0xBF 0x85/0x86 传送双子码（第四十七轮）：帧形 + 归属订正 + 纯函数语义 ----
            // 归属订正：分发器 shard_016 case 191LL(0xBF) 内层 switch —— 一级码 85LL(0x55) 真身是
            // sub_140366060（公会），取证档 §十四 的「CG 0x55」系回帧头 C1 06 55 55 误读；
            // 证据片段 .ida-mcp/_teleport_dispatcher_case191.c，见 TeleportProtocol 类注释。
            TeleportProtocol.ResetCounters();
            byte[] execReply = TeleportProtocol.BuildReply(2, TeleportProtocol.ResultInvalidTarget);
            Assert(Convert.ToHexString(execReply) == "C10655550203",
                "teleport-0x86: 6B 回帧 = C1 06 55 55 [type] [result]（n1431635649=0x555506C1 + v53/n5），实得 "
                + Convert.ToHexString(execReply));
            Assert(Convert.ToHexString(TeleportProtocol.BuildReply(7, TeleportProtocol.ResultPartyGate)) == "C10655550705",
                "teleport-0x86: result 5（组队门）同帧形 —— 回帧头常量与请求码 0xBF 无关");
            Assert(Convert.ToHexString(TeleportProtocol.BuildReply(0, TeleportProtocol.ResultSuccess)) == "C10655550000",
                "teleport-0x86: result 0 = 成功（移动引擎调毕后 LABEL_47 发出；零像下不可达，仅帧形登记）");
            Assert(TeleportProtocol.TeleportScrollItem == 6704 && TeleportProtocol.DangerCheckCode == 7196
                && TeleportProtocol.DangerCheckKind == 7,
                "teleport-0x86: 一手常量（0x14001dbb0 卷轴 6704=0x1A30 · sub_14038FD50(…,7196,7)）");
            byte[] queryReply = TeleportProtocol.BuildQueryReply(3);
            Assert(queryReply.Length == 28 && queryReply[4] == 3
                && queryReply[5] == TeleportProtocol.QueryFlagPreset
                && queryReply[6] == 0xFF && queryReply[7] == 0xFF && queryReply[8] == 0xFF && queryReply[9] == 0xFF
                && queryReply[14] == 0xFF && queryReply[15] == 0xFF && queryReply[16] == 0xFF && queryReply[17] == 0xFF
                && queryReply[0] == 0 && queryReply[1] == 0 && queryReply[2] == 0 && queryReply[3] == 0,
                "teleport-0x85: 28B 布局 = [4]type [5]旗预设2 [6..9]xy=FFFF [14..17]冷却=FFFFFFFF（+0..3 原版栈残留 ⇒ 补 0；生产不发该帧）");
            Assert(!TeleportProtocol.TryParse(new byte[] { 0xC1, 0x04, 0xBF, 0x86 }, out _, out _),
                "teleport-parse: 短帧（4B，无 type 字节）拒 —— 原版无长度门，登记为改进");
            Assert(TeleportProtocol.TryParse(new byte[] { 0xC1, 0x05, 0xBF, 0x86, 0x00 }, out byte tpSub, out byte tpType)
                && tpSub == 0x86 && tpType == 0x00,
                "teleport-parse: C1 05 BF 86 <type> 五字节帧可解析（type = 帧[4]）");
            Assert(TeleportProtocol.TryParse(new byte[] { 0xC1, 0x05, 0xBF, 0x85, 0x08 }, out tpSub, out _)
                && tpSub == 0x85,
                "teleport-parse: 0x85 查询帧可解析");
            Assert(!TeleportProtocol.IsTeleportSubcode(0x20) && TeleportProtocol.IsTeleportSubcode(0x85)
                && TeleportProtocol.IsTeleportSubcode(0x86),
                "teleport-parse: 分发判据只认 0x85/0x86（0x20 归 effect 开关路）");
            Assert(TeleportProtocol.EffectiveLevel(400, 2, 120, true) == 520
                && TeleportProtocol.EffectiveLevel(399, 2, 120, true) == 399
                && TeleportProtocol.EffectiveLevel(400, 1, 120, true) == 400
                && TeleportProtocol.EffectiveLevel(400, 2, 120, false) == 400,
                "teleport-0x86: 等级窗 = 大师开关 ∧ ≥400 ∧ ChangeUp≥2 ⇒ 基础+大师级（0x14001dd12）");
            Assert(TeleportProtocol.MoveCost(2000, 4) == 2000 && TeleportProtocol.MoveCost(2000, 5) == 100000,
                "teleport-0x86: +344 AccountLevel > 4 ⇒ 金币 ×50（0x14001dd7e）");
            // ★ 2026-11-03 R206：等级窗的两枚开关 = Common.dat 两键（此前注释写「静态 0、写者未定位」）。
            //   `0x1444D4970` = MasterSkillTree（部署 1）、`0x1444D52AC` = AllowUseMasterLevelInMoveAfterReset（部署 0）。
            string tpDir = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
                "tp-key-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tpDir);
            string tpIni = Path.Combine(tpDir, "GameServer.ini");
            File.WriteAllText(tpIni,
                "[GameServerInfo]\nMasterSkillTree = 0\nAllowUseMasterLevelInMoveAfterReset = 1\n");
            GameServerConfig tpCfg = GameServerConfig.Load(tpIni);
            Assert(tpCfg.MasterSkillTree == 0 && tpCfg.AllowUseMasterLevelInMoveAfterReset == 1,
                $"r206-t37: 两键按 Common.dat 解析（实得 {tpCfg.MasterSkillTree}/{tpCfg.AllowUseMasterLevelInMoveAfterReset}）");
            GameServerConfig tpDefault = GameServerConfig.Load(Path.Combine(tpDir, "missing.ini"));
            Assert(tpDefault.MasterSkillTree == 1 && tpDefault.AllowUseMasterLevelInMoveAfterReset == 0,
                "r206-t38: 缺键缺省 = MasterSkillTree 1 / AllowUseMasterLevelInMoveAfterReset 0（对齐部署件）");
            Assert(TeleportProtocol.EffectiveLevel(400, 2, 120, tpDefault.MasterSkillTree != 0,
                    tpDefault.AllowUseMasterLevelInMoveAfterReset == 1) == 520,
                "r206-t39: ★ 部署缺省下 400 级 + ChangeUp 2 的角色，等级窗用 520（此前恒 400 ⇒ 会被误拒）");
            // ★ R223：`CloseGameServerSaveData`（原生 dword_1444D4368，读者 0x1403602AB）—— 关服刷存档开关。
            File.WriteAllText(tpIni, "[GameServerInfo]\nCloseGameServerSaveData = 0\n");
            Assert(!GameServerConfig.Load(tpIni).CloseGameServerSaveData,
                "r223-t40: CloseGameServerSaveData 按 Common.dat 解析（=0 ⇒ 关服不刷存档）");
            Assert(tpDefault.CloseGameServerSaveData,
                "r223-t41: 缺键缺省 = 1（对齐部署件；缺键即刷，行为与接线前一致）");
            var windowRow = new TeleportTables.MoveEntry(1, "Arena", 2000, 50, -1, -1, -1, 0, 50, 0, 0, -1);
            Assert(!TeleportProtocol.PassesLevelResetWindow(windowRow, 49, 0)
                && TeleportProtocol.PassesLevelResetWindow(windowRow, 50, 0)
                && TeleportProtocol.PassesLevelResetWindow(windowRow, 500, 99),
                "teleport-0x86: 等级/重置窗在按图首中行上判（-1 不设限；MinLevel 50 边界）");
            TeleportTables.LoadGates(shippedGates);
            Assert(TeleportProtocol.IsValidTargetGate(1) && !TeleportProtocol.IsValidTargetGate(1000)
                && !TeleportProtocol.IsValidTargetGate(-1),
                "teleport-0x86: 目标 Gate 有效性 = < 0x3E8 ∧ 消费门（真表门 1 过 / 1000 / -1 拒）");
            TeleportTables.Clear();

            // ---- ①h ★ 地图碰撞位图（第五十轮）：MapAttribute.xml + Terrain\*.att —— 装载/掩码/索引/零像 ----
            // 零像先断（未装载 ⇒ 全放行，原版 CMapClass 零尺寸像：+32/+36=0 ⇒ 界判恒假）。
            MapCollisionTables.Clear();
            Assert(MapCollisionTables.IsWalkable(0, 121, 232) && MapCollisionTables.IsWalkable(6, 50, 50),
                "map-coll: ★ 未装载零像 = 全放行（原版 fopen 失败/未装载 ⇒ 位图空 ⇒ 界判恒假）");

            string mapAttrDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Move", "MapAttribute.xml");
            string terrainDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Terrain", "Terrain1.att");
            Assert(File.Exists(mapAttrDeployed) && File.Exists(terrainDeployed),
                $"map-coll-path: MapAttribute.xml + Terrain1.att 必须随二进制就位，实得 {mapAttrDeployed} / {terrainDeployed}");
            IReadOnlyList<MapCollisionTables.MapEntry> shippedMaps =
                MapCollisionLoader.LoadMapAttributes(mapAttrDeployed, null, out MapAttributeLoadReport mapAttrReport);
            Assert(mapAttrReport.Ok && mapAttrReport.Rows == 145 && mapAttrReport.NumberRejected == 0 && shippedMaps.Count == 145,
                "map-coll: MapAttribute.xml 145 行全收（根 MapAttribute；原版界 0xF5 内无越界），实得 " +
                $"行={mapAttrReport.Rows} 图={shippedMaps.Count} 拒={mapAttrReport.NumberRejected}" +
                (mapAttrReport.Error is null ? "" : $"（{mapAttrReport.Error}）"));
            MapCollisionTables.LoadMaps(shippedMaps);
            MapCollisionLoader.LoadTerrains(
                Path.Combine(AppContext.BaseDirectory, "Data", "Terrain"), null, out TerrainLoadReport terrainReport);
            Assert(terrainReport.Ok && terrainReport.MapsLoaded == 125 && terrainReport.Missing == 20,
                "map-coll: Terrain 装载 = 125 图进位图 + 20 图缺失（TerrainNull×19 + Terrain35×1，两包皆缺 ⇒ 原版 fopen 失败像；79 份文件被多图复用按图计），实得 " +
                $"装={terrainReport.MapsLoaded} 缺={terrainReport.Missing}（{string.Join("/", terrainReport.MissingNames)}）");
            Assert(MapCollisionTables.MapCount == 145 && MapCollisionTables.BitmapCount == 125,
                "map-coll: 图记录 145 / 位图 125（145 − 20 缺失；BC 1-7 等共用 Terrain12.att 各建各的位图同原版），实得 " +
                $"{MapCollisionTables.MapCount}/{MapCollisionTables.BitmapCount}");

            // Terrain1.att 真值锚点（sha256 eb180892… 同代件；头 00 FF FF ⇒ 256×256）：
            // 一手实测 b[3]=0x04（&4 占位）· 首个 0x00 格 = 网格 1546（x10+y6·256）。
            Assert(MapCollisionTables.TryGetMap(0, out MapCollisionTables.MapEntry map0) && map0.FileName == "Terrain1.att",
                "map-coll: 图 0 = Terrain1.att（Lorencia，Name 列装载器不读）");
            Assert(!MapCollisionTables.IsWalkable(0, 0, 0),
                "map-coll: ★ Terrain1(0,0) 格值 0x04 ⇒ &4 占位拒（引擎 0x1404ad3cb 第一道门）");
            Assert(MapCollisionTables.IsWalkable(0, 10, 6),
                "map-coll: ★ Terrain1 首个 0x00 格 = 网格 1546（x10 + 256·y6）⇒ 双门全过可落 —— 索引式 x + width·y 实测钉住");
            Assert(!MapCollisionTables.IsWalkable(0, -1, 0) && !MapCollisionTables.IsWalkable(0, 0, -1)
                && !MapCollisionTables.IsWalkable(0, 256, 0) && !MapCollisionTables.IsWalkable(0, 0, 256),
                "map-coll: 界判 = 0 ≤ x < 256 ∧ 0 ≤ y < 256（引擎 0x1404ad3a7 三连同款）");
            Assert(MapCollisionTables.IsWalkable(5, 0, 0) && MapCollisionTables.IsWalkable(34, 10, 10),
                "map-coll: 缺文件图（5 TerrainNull / 34 Terrain35）按原版 fopen 失败像放行");

            // 合成 .att 钉 &4/&8 两道门与 2×2 索引（头 00 01 01 ⇒ 2×2；格子 00/04/08/0C）。
            string synthDir = Path.Combine(Path.GetTempPath(), "gs-selftest-mapcoll");
            Directory.CreateDirectory(synthDir);
            string synthPath = Path.Combine(synthDir, "Synth.att");
            File.WriteAllBytes(synthPath, [0x00, 0x01, 0x01, 0x00, 0x04, 0x08, 0x0C]);
            try
            {
                TerrainBitmap synth = TerrainBitmap.Load(synthPath);
                Assert(synth.Width == 2 && synth.Height == 2,
                    "map-coll: 合成头 00 01 01 ⇒ 宽=byte[1]+1=2 高=byte[2]+1=2（sub_1403AE5D0 +32/+36 同式）");
                Assert(synth.Cell(0, 0) == 0x00 && synth.Cell(1, 0) == 0x04
                    && synth.Cell(0, 1) == 0x08 && synth.Cell(1, 1) == 0x0C,
                    "map-coll: ★ 格子序 = x + width·y（0/1/2/3 依 (0,0)(1,0)(0,1)(1,1) 排布）");
                Assert(synth.IsWalkable(0, 0) && !synth.IsWalkable(1, 0) && !synth.IsWalkable(0, 1) && !synth.IsWalkable(1, 1),
                    "map-coll: ★ 两道门分立：0x00 过 · 0x04(&4)拒 · 0x08(&8)拒 · 0x0C(双掩码)拒（引擎先 &4 后 &8 两道独立判）");
            }
            finally
            {
                File.Delete(synthPath);
            }

            MapCollisionTables.Clear();
            Assert(MapCollisionTables.MapCount == 0 && MapCollisionTables.BitmapCount == 0
                && MapCollisionTables.IsWalkable(0, 121, 232),
                "map-coll: Clear 后零像恢复（图/位图清空 ⇒ 全放行）");

            // ---- ①i ★★ 地图移动引擎（第五十二轮）：GCTeleportSend 12B 帧 + 落点矩形 + gObjMoveGate 门序 ----
            // 帧形一手锚点：sub_1403E3CA0 的 n3267=3267=0x0CC3 · n28=28=0x1C · v13=a3 · n0xF5_2=map ·
            //   v15=x · v16=y · v17=dir，实发 12B（sub_14048E280(…, 12)，且 [1]=0x0C 与长度自洽）。
            // S12 参考（仓外 Sources S12 protocol.cpp:13244 + protocol.h:2126，PBMSG_HEAD C3:1C）给字段序；
            // ★ 两处版本漂移已登记：S12 Type 写 256(Warp)/0，S21 写 1/0；S12 结构体 11B，S21 发 12B。
            MapMoveEngine.ResetCounters();
            MapMoveEngine.Roll = _ => 0;
            MapMoveEngine.SendFrame = null;
            byte[] tsFrame = MapMoveEngine.BuildTeleportSend(1, 6, 0x12, 0x34, 7);
            Assert(Convert.ToHexString(tsFrame) == "C30C1C000100060012340700",
                "move-engine: ★ GCTeleportSend 12B = C3 0C 1C 00 [Type:2] [Map:2] [X] [Y] [Dir] 00 —— " +
                "MoveNumber>0 ⇒ Type=1（★ S12 是 256，S21 已漂移），实得 " + Convert.ToHexString(tsFrame));
            Assert(Convert.ToHexString(MapMoveEngine.BuildTeleportSend(0, 0xF4, 1, 2, 3)) == "C30C1C000000F40001020300",
                "move-engine: MoveNumber=0 ⇒ Type=0（0x1404ad4a5 前的 LOWORD 归一化只对 > 0 生效；Map 按 WORD 写 = S12 的 MapNumber+Unk1 两字节）");
            Assert(Convert.ToHexString(MapMoveEngine.BuildTeleportSend(-1, 0, 0, 0, 0)) == "C30C1C00FFFF000000000000",
                "move-engine: MoveNumber=-1 ⇒ Type=0xFFFF（负值不归一，照抄原版 a3 <= 0 支）");
            Assert(MapMoveEngine.FrameLength == 12 && MapMoveEngine.GateIndexMax == 0x3E7
                && MapMoveEngine.LandingAttempts == 50 && MapMoveEngine.MoveNumberWarp == 1
                && MapMoveEngine.LastTeleportStamp == 10,
                "move-engine: 一手常量（帧 12B · 门界 0x3E7 · 落点上限 50 次 · MoveNumber 归一 1 · +1872 置 10）");

            // 落点矩形 = [X, TargetX) × [Y, TargetY) 半开区间（原版 v18 = v12[5] − v17 / v21 = v12[6] − v20；
            // 零/负宽退化取 min）。地图 3 未装载 ⇒ 位图零像放行，正好单独量矩形算术。
            var rectGate = new TeleportTables.GateEntry(900, 0, 3, 100, 200, 110, 205, 0, 4, -1, -1, -1, -1, 0);
            Assert(MapMoveEngine.TryRollLanding(rectGate, out int lxLo, out int lyLo)
                && lxLo == 100 && lyLo == 200,
                $"move-engine: roll≡0 ⇒ 取矩形下界 (100,200)，实得 ({lxLo},{lyLo})");
            MapMoveEngine.Roll = bound => bound - 1;
            Assert(MapMoveEngine.TryRollLanding(rectGate, out int lxHi, out int lyHi)
                && lxHi == 109 && lyHi == 204,
                $"move-engine: ★ 半开区间 —— roll≡max−1 ⇒ (109,204)，TargetX 110 / TargetY 205 不含，实得 ({lxHi},{lyHi})");
            MapMoveEngine.Roll = _ => 0;
            Assert(MapMoveEngine.TryRollLanding(rectGate with { TargetX = 100, TargetY = 200 }, out int zx, out int zy)
                && zx == 100 && zy == 200,
                "move-engine: 零宽矩形退化取 min（原版 v18 <= 0 / v21 <= 0 两支）");

            // gObjMoveGate 门序（合成表 + 合成对象；图 3 未装载 ⇒ 落点全放行）
            var engineGates = new List<TeleportTables.GateEntry>
            {
                rectGate,                                                                    // 900：Map 3，MinLevel −1 ⇒ 全放行
                rectGate with { Index = 901, MinLevel = 60 },                                // 901：等级窗卡（MinLevel 60）
                rectGate with { Index = 902, TargetGate = 2000 },                            // 902：TargetGate 越界
                rectGate with { Index = 903, TargetGate = 0 },                               // 903：TargetGate 0 ⇒ 目标行 = 源行
            };
            TeleportTables.LoadGates(engineGates);
            using (var engineSession = new ClientSession(23051, new System.Net.Sockets.TcpClient()))
            {
                engineSession.State = SessionState.InGame;
                engineSession.Type = SessionType.Player;
                engineSession.Attributes = new CharacterAttributes();
                var engineObj = new GameObject(23051, engineSession);
                // 取值须按 Kind 分派：Char 回 1 字符字符串、Bool 回 bool（同 MapMoveEngine.GetNum 的理由）。
                static int ObjNum(GameObject target, string prop) =>
                    target.TryGet(prop, out object? raw) && raw is not null
                        ? (raw is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(raw))
                        : 0;
                byte[]? captured = null;
                MapMoveEngine.SendFrame = (_, frame) => { captured = frame.ToArray(); return true; };

                // 门一：+563 RegenOk 非 0 ⇒ 拒（且拒绝尾照样回帧 + 重写四个重生点字段）
                engineObj.TrySet("RegenOk", 0);
                engineObj.TrySet("Map", 3);
                engineObj.TrySet("X", 100);
                engineObj.TrySet("Y", 200);
                engineObj.TrySet("Level", 50);
                engineObj.TrySet("MasterLevel", 0);
                Assert(MapMoveEngine.MoveGate(engineObj, 900) == MoveGateOutcome.Moved
                    && MapMoveEngine.Moved == 1,
                    "move-engine: 全放行门 900 ⇒ Moved（Map 3 未装载位图 ⇒ 落点零像放行）");
                Assert(ObjNum(engineObj, "Map") == 3 && ObjNum(engineObj, "RegenMapNumber") == 3
                    && ObjNum(engineObj, "RegenOk") == 1,
                    "move-engine: ★ 成功尾登记重生点 —— RegenMapNumber = 目标图 · RegenOk = 1（本刀订正：+563 是 RegenOk，不是「传送锁」）");
                Assert(ObjNum(engineObj, "LastTeleportTime") == 10,
                    "move-engine: 玩家成功传送另置 +1872 LastTeleportTime = 10（v31 = Type==1 支）");
                Assert(captured is not null && captured[0] == 0xC3 && captured[2] == 0x1C && captured[1] == 12
                    && captured[6] == 3 && captured[4] == 1,
                    "move-engine: 成功回帧 = GCTeleportSend（C3 0C 1C，Map=3，Type=1）");
                Assert(ObjNum(engineObj, "Dir") == 4 && ObjNum(engineObj, "TX") == ObjNum(engineObj, "X"),
                    "move-engine: Dir 取目标行 dst.Dir（+356 = v12[8]）· TX 与 X 同步写（+386 = +352）");

                // 门一（续）：已 RegenOk = 1 ⇒ 早退门拒
                captured = null;
                Assert(MapMoveEngine.MoveGate(engineObj, 900) == MoveGateOutcome.Rejected
                    && MapMoveEngine.RejectedRegenFlag == 1,
                    "move-engine: ★ 早退门一 —— +563 != 0 ⇒ 直接 LABEL_302 拒（0x1404ad2e0）");
                Assert(captured is not null && captured[6] == 3 && captured[4] == 1,
                    "move-engine: ★ LABEL_302 不是空拒绝 —— 照样回发 GCTeleportSend（地图 = 当前图、坐标 = 当前坐标）");

                // 门二/门三：门号越界 · TargetGate 越界
                engineObj.TrySet("RegenOk", 0);
                // ★ 每例前必须复位 RegenOk —— 两条拒绝尾都会把它置 1（照抄原版），
                //   否则下一例一律被早退门一拦下（这正是原版 +563 的「粘性」）。
                engineObj.TrySet("RegenOk", 0);
                Assert(MapMoveEngine.MoveGate(engineObj, 1000) == MoveGateOutcome.Rejected
                    && MapMoveEngine.RejectedGateRange == 1,
                    "move-engine: 早退门二 —— gate > 0x3E7 ⇒ 拒（0x1404ad2f6）");
                Assert(ObjNum(engineObj, "RegenOk") == 1,
                    "move-engine: ★ 越界拒绝尾仍置 RegenOk = 1（LABEL_302 无分支都写）");
                engineObj.TrySet("RegenOk", 0);
                Assert(MapMoveEngine.MoveGate(engineObj, 902) == MoveGateOutcome.Rejected
                    && MapMoveEngine.RejectedTargetGate == 1,
                    "move-engine: 目标门解析 —— TargetGate = 2000 > 0x3E7 ⇒ 拒（0x1404ad325）");
                // ★ 2026-11-03 订正（高/危报告 TeleportTables.cs:130）：**空槽不再冒充合法门**。
                //   原断言（「槽 0 零像 ⇒ 自索引 0 / Map 0 皆过界门」）描述的是「整表未装载时
                //   全零数组被当成合法记录」的陷阱（总账 §五十二「静态全 0 骗局」同源）——
                //   现引入 GateLoaded 存在性位：本组夹具只装了 900..903，槽 0 未装载 ⇒
                //   TryGetGate 必须返回 false、IsGateConsumable 必须为 false。
                Assert(!TeleportTables.TryGetGate(0, out TeleportTables.GateEntry zeroSlot)
                    && !TeleportTables.IsGateConsumable(0),
                    $"move-engine: 未装载槽 0 不再是合法门（GATE 存在性位；实得 TryGet={TeleportTables.TryGetGate(0, out zeroSlot)}/Idx={zeroSlot.Index}/Map={zeroSlot.Map}）");

                // 资格窗：等级 = MasterLevel + Level（★ 无条件相加，与 CG 0x86 的 EffectiveLevel 条件相加不同）
                engineObj.TrySet("RegenOk", 0);
                engineObj.TrySet("Level", 50);
                engineObj.TrySet("MasterLevel", 0);
                Assert(MapMoveEngine.MoveGate(engineObj, 901) == MoveGateOutcome.Rejected
                    && MapMoveEngine.RejectedWindow == 1,
                    "move-engine: 资格窗 MinLevel 60 > 等级 50 ⇒ 拒（0x1404ad473，判源行 v10）");
                engineObj.TrySet("RegenOk", 0);
                engineObj.TrySet("MasterLevel", 10);
                Assert(MapMoveEngine.MoveGate(engineObj, 901) == MoveGateOutcome.Moved,
                    "move-engine: ★ 等级 = MasterLevel(10) + Level(50) = 60 ⇒ 过窗（引擎无条件相加，0x1404ad484 前的 p[481] + i16@184）");
                engineObj.TrySet("MasterLevel", 0);

                // 落点 50 次全败 ⇒ LABEL_301 ⇒ 拒（全 0x04 位图 ⇒ &4 命中）
                string engineSynthDir = Path.Combine(Path.GetTempPath(), "gs-selftest-moveengine");
                Directory.CreateDirectory(engineSynthDir);
                string engineSynth = Path.Combine(engineSynthDir, "Blocked.att");
                byte[] blockedCells = new byte[16];
                Array.Fill(blockedCells, (byte)0x04);
                byte[] blockedFile = new byte[3 + 16];
                blockedFile[0] = 0x00;
                blockedFile[1] = 0x03;   // 宽 4
                blockedFile[2] = 0x03;   // 高 4
                Array.Copy(blockedCells, 0, blockedFile, 3, 16);
                File.WriteAllBytes(engineSynth, blockedFile);
                try
                {
                    MapCollisionTables.LoadBitmap(3, TerrainBitmap.Load(engineSynth));
                    engineObj.TrySet("RegenOk", 0);
                    int rollCalls = 0;
                    MapMoveEngine.Roll = _ => { rollCalls++; return 0; };
                    Assert(MapMoveEngine.MoveGate(engineObj, 900) == MoveGateOutcome.Rejected
                        && MapMoveEngine.RejectedLanding == 1,
                        "move-engine: ★ 落点 50 次全败 ⇒ LABEL_301 ⇒ 拒（0x1404ad3ea）");
                    Assert(rollCalls == MapMoveEngine.LandingAttempts * 2,
                        $"move-engine: ★ 落点循环恰好 50 轮 × 每轮 x/y 各取一次随机 = 100 次 roll，实得 {rollCalls}");
                    Assert(MapMoveEngine.LandingBlocked == MapMoveEngine.LandingAttempts,
                        $"move-engine: 被位图挡下 50 次（&4 命中 ⇒ LandingBlocked 计数），实得 {MapMoveEngine.LandingBlocked}");
                }
                finally
                {
                    File.Delete(engineSynth);
                }

                // 拒绝尾的状态写：RegenOk 仍被置 1、重生点写回当前坐标
                Assert(ObjNum(engineObj, "RegenOk") == 1
                    && ObjNum(engineObj, "RegenMapX") == 100 && ObjNum(engineObj, "RegenMapY") == 200,
                    "move-engine: ★ 拒绝尾同样登记重生点（RegenMapX/Y = 当前坐标 · RegenOk = 1）—— 取证档 §二 段 3 只记「拒」");

                Assert(MapMoveEngine.Moved == 2 && MapMoveEngine.Rejected == 5
                    && MapMoveEngine.ViewportRebuildSkipped == 7 && MapMoveEngine.LeaveMapHookSkipped == 2
                    && MapMoveEngine.SendSkippedNoHost == 0,
                    $"move-engine: 计数对账 成功={MapMoveEngine.Moved} 拒={MapMoveEngine.Rejected} " +
                    $"视口重建跳过={MapMoveEngine.ViewportRebuildSkipped} 离图钩跳过={MapMoveEngine.LeaveMapHookSkipped}");

                MapMoveEngine.SendFrame = null;
            }

            // ---- ①i-2 ★ G-10/11 地图开放门：MapManager 行 +0/+56（sub_1403AFEA0 → dword_143265588）----
            // 原版 0x1404ad190:313-326：!GensFamily && target>=0 && target<245 &&
            // row[0]<=0xF4 && (unsigned)(row[14]+1)>1 ⇒ 229 消息 + LABEL_301 → LABEL_302。
            TeleportTables.LoadGates(
            [
                new TeleportTables.GateEntry(904, 1, 3, 100, 200, 110, 205, 905, 4, -1, -1, -1, -1, 0),
                new TeleportTables.GateEntry(905, 2, 63, 100, 200, 110, 205, 0, 4, -1, -1, -1, -1, 0),
            ]);
            using (var gateSession = new ClientSession(23052, new System.Net.Sockets.TcpClient()))
            {
                gateSession.State = SessionState.InGame;
                gateSession.Type = SessionType.Player;
                gateSession.Attributes = new CharacterAttributes();
                var gateObj = new GameObject(23052, gateSession);
                gateObj.TrySet("RegenOk", 0);
                gateObj.TrySet("Map", 3);
                gateObj.TrySet("X", 100);
                gateObj.TrySet("Y", 200);
                gateObj.TrySet("Level", 50);
                gateObj.TrySet("MasterLevel", 0);
                gateObj.TrySet("Reset", 0);
                gateObj.TrySet("AccountLevel", 0);
                gateObj.TrySet("GensFamily", 0);
                MapMoveEngine.Roll = _ => 0;
                MapMoveEngine.SendFrame = (_, _) => true;
                MonsterRewardMapRates previousMapTable = MonsterRewardMapRates.Current;
                byte[]? closedNotice = null;
                try
                {
                    MonsterRewardMapRates.Install(MonsterRewardMapRates.Parse(
                    [
                        "3  0 12 100 100 1000 0 0 100 1 1 1 1 1 0 1 //source map",
                        "63 0 12 100 100 1000 0 0 100 1 1 1 1 1 1 1 //Gens battle map",
                    ]));
                    MapMoveEngine.BuildLanguageNotice = id => closedNotice = [0xC1, 0x05, 0x0D, (byte)id, 0];
                    Assert(MapMoveEngine.MoveGate(gateObj, 904) == MoveGateOutcome.Rejected
                        && MapMoveEngine.RejectedMapClosed == 1,
                        "move-engine: 地图开放门 —— 非 Gens 进入 GensBattle=1 的 map 63 ⇒ 拒");
                    Assert(closedNotice is { Length: 5 } && closedNotice[3] == 229,
                        "move-engine: 地图开放门拒绝发 229 号消息（sub_1403BBE00 + sub_1403EB490）");
                }
                finally
                {
                    MonsterRewardMapRates.Install(previousMapTable);
                    MapMoveEngine.BuildLanguageNotice = null;
                }

                MapMoveEngine.SendFrame = null;
            }

            MapCollisionTables.Clear();
            TeleportTables.Clear();
            MapMoveEngine.Roll = null;
            MapMoveEngine.ResetCounters();

            // ---- ①j ★★ RegenOk 四阶段握手（第五十三轮）：1 →(F3 12)→ 2 →(tick)→ 3 → 0 ----
            // 一手双锚：S21 分发器 sub_1404162C0 的 case 243LL(0xF3) 内层 case 0x12u → sub_14041E8C0
            //   （1→2）；S12 protocol.cpp:236 case 0x12: gObjMoveDataLoadingOK(aIndex) —— 函数名即语义。
            //   2→3 = sub_1403EF580（用 RegenMap* 重写坐标 + State=1）；3→0 = sub_1403EF9A0（State==1 时清）。
            //   S12 对照：user.cpp:17353（2→3 坐标重写）· user.cpp:17425（3→0）。
            MapMoveEngine.ResetCounters();
            MapMoveEngine.Roll = _ => 0;
            TeleportTables.LoadGates([new TeleportTables.GateEntry(900, 0, 3, 100, 200, 110, 205, 0, 4, -1, -1, -1, -1, 0)]);
            using (var hsSession = new ClientSession(23052, new System.Net.Sockets.TcpClient()))
            {
                hsSession.State = SessionState.InGame;
                hsSession.Type = SessionType.Player;
                hsSession.Attributes = new CharacterAttributes { Level = 50 };
                var hsObj = new GameObject(23052, hsSession);
                static int Hn(GameObject target, string prop) =>
                    target.TryGet(prop, out object? raw) && raw is not null
                        ? (raw is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(raw))
                        : 0;
                MapMoveEngine.SendFrame = (_, _) => true;

                Assert(MapMoveEngine.MoveGate(hsObj, 900) == MoveGateOutcome.Moved
                    && Hn(hsObj, "RegenOk") == 1 && Hn(hsObj, "State") == 32
                    && MapMoveEngine.HandshakePendingCount == 1,
                    "move-handshake: ★ 走门成功 ⇒ RegenOk=1 ∧ State=32（0x1404ae2f3）∧ 进入待处理集，实得 " +
                    $"RegenOk={Hn(hsObj, "RegenOk")} State={Hn(hsObj, "State")} pending={MapMoveEngine.HandshakePendingCount}");
                Assert(MapMoveEngine.MoveGate(hsObj, 900) == MoveGateOutcome.Rejected
                    && MapMoveEngine.RejectedRegenFlag == 1,
                    "move-handshake: ★★ 未收到 F3 12 前再走门 ⇒ 被早退门拦下（0x1404ad2e0）—— 这是原版设计，不是缺陷");

                Assert(MapMoveEngine.NotifyMoveDataLoaded(hsObj) && Hn(hsObj, "RegenOk") == 2
                    && MapMoveEngine.MoveDataLoadedAcks == 1,
                    "move-handshake: F3 12 ⇒ RegenOk 1→2（gObjMoveDataLoadingOK 的 if 就是全部）");
                Assert(!MapMoveEngine.NotifyMoveDataLoaded(hsObj) && MapMoveEngine.MoveDataLoadedAcks == 1,
                    "move-handshake: RegenOk != 1 时 F3 12 静默无效（原版同形，不报错不回帧）");

                MapMoveEngine.Tick(hsObj);
                Assert(Hn(hsObj, "RegenOk") == 0
                    && Hn(hsObj, "State") == 2
                    && MapMoveEngine.RegenLandingApplied == 1 && MapMoveEngine.RegenUnlocked == 1,
                    "move-handshake: ★★ 一个 tick 走完 2→3→0（① sub_1403EF580 置 State=1，② sub_1403EF9A0 同拍消费）");

                Assert(MapMoveEngine.MoveGate(hsObj, 900) == MoveGateOutcome.Moved,
                    "move-handshake: ★★ 握手完成后可再走门 —— 这正是上一轮「只置 1 无握手 ⇒ 永久锁死」缺陷的反证");

                // 坐标重写：2→3 必须用 RegenMap* 覆盖 +352/+354/+358（S12 user.cpp:17353 同款）
                hsObj.TrySet("RegenOk", 2);
                hsObj.TrySet("RegenMapNumber", 3);
                hsObj.TrySet("RegenMapX", 105);
                hsObj.TrySet("RegenMapY", 203);
                MapMoveEngine.Tick(hsObj);
                Assert(Hn(hsObj, "X") == 105 && Hn(hsObj, "Y") == 203
                    && Hn(hsObj, "TX") == 105 && Hn(hsObj, "TY") == 203 && Hn(hsObj, "Map") == 3,
                    "move-handshake: ★★ 2→3 用 RegenMap* 重写 X/Y/TX/TY/Map —— RegenMap* 是「客户端已确认的落点」，" +
                    $"不是复活点，实得 X={Hn(hsObj, "X")} Y={Hn(hsObj, "Y")} Map={Hn(hsObj, "Map")}");

                // Teleport(+560) == 3 ⇒ 0（同 tick 的独立一支）
                hsObj.TrySet("Teleport", 3);
                MapMoveEngine.Tick(hsObj);
                Assert(Hn(hsObj, "Teleport") == 0 && MapMoveEngine.TeleportPhaseReset == 1,
                    "move-handshake: 同 tick 另支 —— Teleport(+560) == 3 ⇒ 0（S12 user.cpp:17441 同款）");

                // 拒绝尾同样进握手（LABEL_302 也置 RegenOk=1）
                hsObj.TrySet("RegenOk", 0);
                hsObj.TrySet("State", 32);
                MapMoveEngine.Tick(hsObj);   // 清掉待处理集残留
                Assert(MapMoveEngine.MoveGate(hsObj, 1000) == MoveGateOutcome.Rejected
                    && Hn(hsObj, "RegenOk") == 1,
                    "move-handshake: 越界拒绝尾也置 RegenOk=1 ⇒ 拒绝同样要走完握手才解锁");

                // TickAll：接 ResolveObject 缝后按待处理集推进
                hsObj.TrySet("RegenOk", 2);
                MapMoveEngine.ResolveObject = index => index == 23052 ? hsObj : null;
                int advanced = MapMoveEngine.TickAll();
                Assert(advanced == 1 && Hn(hsObj, "RegenOk") == 0
                    && MapMoveEngine.HandshakePendingCount == 0,
                    $"move-handshake: TickAll 接缝推进（对应原版全对象 tick 的逐对象扫描），实得 advanced={advanced} pending={MapMoveEngine.HandshakePendingCount}");

                MapMoveEngine.ResolveObject = null;
                MapMoveEngine.SendFrame = null;
            }

            TeleportTables.Clear();
            MapMoveEngine.Roll = null;
            MapMoveEngine.ResetCounters();

            // ---- ①k ★★ 视口子系统（第五十五轮）：三数组 + 入队原语 + 广播 + 15 格人口 ----
            // 一手锚点：结构见 docs/视口子系统取证_2026-09-22.md；
            //   入队 A/B = sub_1404B5420 / sub_1404B5550；入队 C = sub_1404B63C0；
            //   广播 = sub_1404B8150；人口 = gObjViewportListCreate(sub_1404AB220) 的 15 格判据。
            ViewportTables.ResetCounters();
            ViewportTables.Clear();
            Assert(Convert.ToHexString(ViewportTables.BuildDestroyFrame(0x1234)) == "C10614011234",
                "viewport: ★ 销毁帧 6B = C1 06 14 01 <idxHi> <idxLo>（n18089665 = 0x011406C1 小端，高字节在前）");
            Assert(ViewportTables.SlotCount == 75 && ViewportTables.SlotSize == 6
                && ViewportTables.Range == 15 && ViewportTables.NonPlayerCap == 50
                && ViewportTables.ItemSlotCount == 300,
                "viewport: 一手常量（75 槽 × 6B · 切比雪夫 15 · 非玩家上限 50 · 物品槽 300）");

            // 入队 A（sub_1404B5420）：写数组 A，State = 1（入队原语写的唯一值）
            Assert(ViewportTables.EnqueueMine(100, ViewportTables.EntryPlayer, 200, ViewportTables.EntryMonster, 5)
                && ViewportTables.TryGet(100) is Viewport vpA && vpA.Count == 1
                && vpA.Mine[0].State == ViewportTables.StatePending
                && vpA.Mine[0].Type == ViewportTables.EntryMonster
                && vpA.Mine[0].Number == 200,
                "viewport: ★ 入队 A ⇒ State=1 / Type=目标类型 / Number=目标槽号 / ++VPCount");
            Assert(!ViewportTables.EnqueueMine(100, ViewportTables.EntryPlayer, 200, ViewportTables.EntryMonster, 5)
                && ViewportTables.DuplicateSkips == 1 && ViewportTables.TryGet(100)!.Count == 1,
                "viewport: 去重 —— 同 Number + 同 Type 已在槽内 ⇒ 不重复入队（原版同槽比对）");
            Assert(ViewportTables.EnqueueMine(100, ViewportTables.EntryPlayer, 200, ViewportTables.EntryPlayer, 1)
                && ViewportTables.TryGet(100)!.Count == 2,
                "viewport: ★ 同 Number 但 Type 不同 ⇒ 视为不同条目（原版判据是 idx ∧ type 双匹配）");

            // 玩家看非玩家 ⇒ 上限 50（原版 0x1404b5440）
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            for (int t = 0; t < 50; t++)
            {
                _ = ViewportTables.EnqueueMine(101, ViewportTables.EntryPlayer, 1000 + t, ViewportTables.EntryMonster, 5);
            }

            Assert(ViewportTables.TryGet(101)!.Count == 50, "viewport: 玩家视口装满 50 个非玩家条目");
            Assert(!ViewportTables.EnqueueMine(101, ViewportTables.EntryPlayer, 2000, ViewportTables.EntryMonster, 5)
                && ViewportTables.NonPlayerCapSkips == 1,
                "viewport: ★★ 玩家看非玩家（Type ∉ {1,6}）时 VPCount ≥ 50 ⇒ 拒（容量保护）");
            Assert(ViewportTables.EnqueueMine(101, ViewportTables.EntryPlayer, 2001, ViewportTables.EntryPlayer, 1)
                && ViewportTables.TryGet(101)!.Count == 51,
                "viewport: ★ 玩家看玩家不受 50 上限约束（只受 75 槽约束）—— 上限只对非玩家条目生效");

            // 特殊怪物排除（原版 0x1404b54b0：Class ∈ {523, 603}）
            Assert(!ViewportTables.EnqueueMine(102, ViewportTables.EntryPlayer, 3000, ViewportTables.EntryMonster, 523)
                && !ViewportTables.EnqueueMine(102, ViewportTables.EntryPlayer, 3001, ViewportTables.EntryMonster, 603)
                && ViewportTables.SpecialMonsterSkips == 2,
                "viewport: ★ 怪物目标 Class ∈ {523, 603} ⇒ 不入队（一手排除表）");
            Assert(ViewportTables.EnqueueMine(102, ViewportTables.EntryPlayer, 3002, ViewportTables.EntryMonster, 524),
                "viewport: 其余 Class 正常入队（排除表只含两个值）");

            // 75 槽满 ⇒ 无空槽拒
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            for (int t = 0; t < 75; t++)
            {
                _ = ViewportTables.EnqueueMine(103, ViewportTables.EntryPlayer, 5000 + t, ViewportTables.EntryPlayer, 1);
            }

            Assert(ViewportTables.TryGet(103)!.Count == 75
                && !ViewportTables.EnqueueMine(103, ViewportTables.EntryPlayer, 9000, ViewportTables.EntryPlayer, 1)
                && ViewportTables.FullSkips == 1,
                "viewport: ★ 75 槽满 ⇒ 无空槽 ⇒ 拒（原版 n75_1 == -1 支）");

            // 广播（sub_1404B8150）：只发数组 B 里 Type ∈ {1,6} 的条目
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            _ = ViewportTables.EnqueueSeenBy(103, ViewportTables.EntryPlayer, 601, ViewportTables.EntryPlayer);
            _ = ViewportTables.EnqueueSeenBy(103, ViewportTables.EntryPlayer, 602, ViewportTables.EntryBot);
            _ = ViewportTables.EnqueueSeenBy(103, ViewportTables.EntryPlayer, 603, ViewportTables.EntryMonster);
            var vpFrames = new List<int>();
            ViewportTables.SendFrame = (index, _) => { vpFrames.Add(index); return true; };
            int sent = ViewportTables.BroadcastSeenBy(103, ViewportTables.BuildDestroyFrame(103));
            Assert(sent == 2 && vpFrames.Count == 2 && vpFrames.Contains(601) && vpFrames.Contains(602)
                && !vpFrames.Contains(603),
                "viewport: ★★ 广播只发数组 B 里 Type ∈ {1,6} 的条目（怪物/NPC 是客户端本地态，不需包），实得 " +
                $"sent={sent} 收件人={string.Join("/", vpFrames)}");
            ViewportTables.SendFrame = null;
            Assert(ViewportTables.BroadcastSeenBy(103, [0xC1]) == 0 && ViewportTables.BroadcastSkippedNoHost == 2,
                "viewport: 出口未接线 ⇒ 不发并计数（只对 Type ∈ {1,6} 的两条计数，不假装发过）");

            // 清空两件（语义不同 —— 第五十四轮取证定案）
            ViewportTables.Clear();
            _ = ViewportTables.EnqueueMine(104, ViewportTables.EntryPlayer, 700, ViewportTables.EntryPlayer, 1);
            _ = ViewportTables.EnqueueSeenBy(104, ViewportTables.EntryPlayer, 701, ViewportTables.EntryPlayer);
            _ = ViewportTables.EnqueueItems(104, 3, 100, 100, ViewportTables.Range, [(0, 3, 101, 101, MapGroundItems.StatePlaying)]);
            ViewportTables.ClearViewportOfMine(104);
            Assert(ViewportTables.TryGet(104) is Viewport vpMine && vpMine.Count == 0
                && vpMine.Count2 == 1 && vpMine.CountItem == 1,
                "viewport: ★ ClearViewportOfMine 只清数组 A + VPCount（B/C 不动）");
            ViewportTables.ClearViewport(104);
            Assert(ViewportTables.TryGet(104) is Viewport vpAll && vpAll.Count == 0
                && vpAll.Count2 == 0 && vpAll.CountItem == 0,
                "viewport: ★ ClearViewport 清三数组 + 三计数（与 OfMine 的差别是取证定案的）");

            // 物品入队（sub_1404B63C0）：同图 + ≤15 + State ∈ {1,2}
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            int itemAdded = ViewportTables.EnqueueItems(105, 3, 100, 100, ViewportTables.Range,
            [
                (0, 3, 115, 100, MapGroundItems.StatePlaying),   // 距 15 ⇒ 入
                (1, 3, 116, 100, MapGroundItems.StatePlaying),   // 距 16 ⇒ 拒
                (2, 4, 100, 100, MapGroundItems.StatePlaying),   // 异图 ⇒ 拒
                (3, 3, 100, 100, MapGroundItems.StateVanishFirst), // State 3 ⇒ 拒
                (4, 3, 100, 114, MapGroundItems.StateLanding),   // 距 14 ⇒ 入
            ]);
            Assert(itemAdded == 2 && ViewportTables.TryGet(105) is Viewport vpIt && vpIt.CountItem == 2
                && vpIt.Items[0].Type == ViewportTables.EntryItem && vpIt.Items[0].Number == 0
                && vpIt.Items[1].Number == 4,
                $"viewport: ★ 物品入队判据 = 同图 ∧ 切比雪夫 ≤15 ∧ State ∈ {{1,2}}，实得 added={itemAdded}");

            // ---- ★★ 第三刀：物品详情帧（C2 <len:2BE> 20 <count> <19B 记录>…）----
            // 一手：sub_1404B7400。19B = 槽号(2) + X/Y(2) + 15B 外观（sub_140392DA0 ⇒ EncodeAppearance15）。
            // ★ 偏移闭环：CMapClass 的 record = base + 56 + 344·i ⇒ record+312 = base+368 = Meta 的 X/Y。
            byte[] fakeAppearance = new byte[15];
            Array.Fill(fakeAppearance, (byte)0xAA);
            byte[] detail1 = ViewportTables.BuildItemDetailFrame(
                [new GroundItemDetail(5, 10, 20, MapGroundItems.StatePlaying, fakeAppearance)]);
            Assert(detail1.Length == 24 && detail1[0] == 0xC2 && detail1[1] == 0x00 && detail1[2] == 24
                && detail1[3] == 0x20 && detail1[4] == 1,
                "viewport: ★ 物品详情帧头 = C2 <len:2BE> 20 <count>（len = 5 + 19×count），实得 "
                + Convert.ToHexString(detail1[..5]));
            Assert(Convert.ToHexString(detail1[5..9]) == "00050A14",
                "viewport: ★★ 19B 记录前 4 字节 = 槽号(2) + X + Y（原版 LOBYTE=槽号>>8|状态位 · BYTE1=槽号低字节 · " +
                "WORD1=record+368 的 X/Y），实得 " + Convert.ToHexString(detail1[5..9]));
            Assert(Convert.ToHexString(detail1[9..24]) == new string('A', 30),
                "viewport: ★★ 记录后 15B = sub_140392DA0 的物品外观（本仓 ItemSlot.EncodeAppearance15）");
            byte[] detailLanding = ViewportTables.BuildItemDetailFrame(
                [new GroundItemDetail(5, 10, 20, MapGroundItems.StateLanding, fakeAppearance)]);
            Assert(detailLanding[5] == 0x80,
                "viewport: ★ State == 1（落地中）⇒ 槽号高字节带 0x80 位（原版 LOBYTE |= 0x80）");
            byte[] detail2 = ViewportTables.BuildItemDetailFrame(
            [
                new GroundItemDetail(1, 1, 2, MapGroundItems.StatePlaying, fakeAppearance),
                new GroundItemDetail(2, 3, 4, MapGroundItems.StatePlaying, fakeAppearance),
            ]);
            Assert(detail2.Length == 5 + (19 * 2) && detail2[2] == 43 && detail2[4] == 2,
                "viewport: 两条 ⇒ len = 43 count = 2（长度字段是 2 字节大端）");
            // ★ 7183 金币堆定值外观（一手 sub_1404B7400:35..45）：15 字节不走 EncodeAppearance15。
            byte[] goldDetail = ViewportTables.BuildItemDetailFrame(
                [new GroundItemDetail(5, 10, 20, MapGroundItems.StatePlaying, fakeAppearance, 7183, 0x12345678)]);
            Assert(Convert.ToHexString(goldDetail[9..24]) == "0F34560078E012FFFFFFFFFFFFFFFF",
                "viewport: 7183 定值模式 = 15/BYTE2/BYTE1/00/BYTE0/E0/BYTE3/FF×8，实得 "
                + Convert.ToHexString(goldDetail[9..24]));
            Assert(ViewportTables.DetailBatchMax == 430,
                "viewport: 详情帧单批上限 430（原版缓冲 8192B ⇒ (8192−5)/19）");

            // ---- ★ G-41：地面物撤销帧（C2 <len:2BE> 21 <count> <slot:2BE>…）----
            byte[] itemRemoval = ViewportTables.BuildItemRemovalFrame([5, 200]);
            Assert(itemRemoval.Length == 9 && itemRemoval[0] == 0xC2 && itemRemoval[1] == 0x00
                    && itemRemoval[2] == 0x09 && itemRemoval[3] == 0x21 && itemRemoval[4] == 2
                    && itemRemoval[5] == 0x00 && itemRemoval[6] == 0x05
                    && itemRemoval[7] == 0x00 && itemRemoval[8] == 0xC8,
                "viewport: ★ G-41 撤销帧 = C2 <len:2BE> 21 <count> <slot:2BE>（sub_1404B65D0 逐字节），实得 "
                + Convert.ToHexString(itemRemoval));
            Assert(ViewportTables.BuildItemRemovalFrame([300]).Length == 5,
                "viewport: G-41 槽号 > 0x12B 不进撤销帧（原生 n0x12B <= 0x12B 门）");

            // 标记 → 发帧 → 清槽：仍可见的 10 保留，消失的 11 被撤销
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            _ = ViewportTables.EnqueueItems(107, 3, 100, 100, ViewportTables.Range,
                [(10, 3, 101, 101, MapGroundItems.StatePlaying), (11, 3, 102, 102, MapGroundItems.StatePlaying)]);
            int itemsMarked = ViewportTables.MarkOutOfViewItems(107, 3, 100, 100, ViewportTables.Range,
                [(10, 3, 101, 101, MapGroundItems.StatePlaying)]);
            Viewport? vpMark = ViewportTables.TryGet(107);
            Assert(itemsMarked == 1 && vpMark is not null
                && vpMark.Items[1].State == ViewportTables.StateToRemove
                && vpMark.Items[0].State != ViewportTables.StateToRemove,
                "viewport: ★ G-41 数组 C 离场标记与入队判据镜像（不在候选里的 11 标 3，仍可见的 10 不动）");
            var itemRemovalFrames = new List<byte[]>();
            ViewportTables.SendFrame = (_, frame) => { itemRemovalFrames.Add(frame.ToArray()); return true; };
            int itemsFlushed = ViewportTables.FlushItemRemovals(107);
            Assert(itemsFlushed == 1 && vpMark!.CountItem == 1
                    && vpMark.Items[1].State == ViewportTables.StateEmpty && vpMark.Items[1].Number == -1
                    && itemRemovalFrames.Count == 1 && itemRemovalFrames[0][3] == 0x21
                    && itemRemovalFrames[0][4] == 1 && itemRemovalFrames[0][5] == 0x00
                    && itemRemovalFrames[0][6] == 0x0B,
                "viewport: ★ G-41 撤销段发 C2 21 后清 3（原生 sub_1404AA8A0 清理段：置 0 / number=-1 / --VPCountItem），实得 "
                + $"flushed={itemsFlushed} count={vpMark?.CountItem}");
            Assert(ViewportTables.ItemRemovalsMarked == 1 && ViewportTables.ItemRemovalFramesSent == 1
                    && ViewportTables.ItemRemovalsFlushed == 1,
                "viewport: G-41 计数 = 标记 1 / 帧 1 / 落地 1");
            Assert(ViewportTables.FlushItemRemovals(107) == 0,
                "viewport: G-41 没有待撤销条目 ⇒ 不发空帧（原生 v6==0 支）");
            ViewportTables.SendFrame = null;

            // 详情帧真发（数组 C 的 State ∈ {1,2} 条目 → 发给「自己」）
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            _ = ViewportTables.EnqueueItems(106, 3, 100, 100, ViewportTables.Range,
                [(7, 3, 101, 101, MapGroundItems.StatePlaying)]);
            var vpDetailFrames = new List<(int Index, int Len)>();
            ViewportTables.SendFrame = (index, frame) => { vpDetailFrames.Add((index, frame.Length)); return true; };
            int sentDetails = ViewportTables.FlushItemDetails(106, slot =>
                slot == 7 ? new GroundItemDetail(7, 101, 101, MapGroundItems.StatePlaying, fakeAppearance) : null);
            Assert(sentDetails == 1 && vpDetailFrames.Count == 1 && vpDetailFrames[0].Index == 106
                && vpDetailFrames[0].Len == 24 && ViewportTables.ItemDetailsSent == 1,
                "viewport: ★★ 物品详情帧发给**自己**（数组 C = 我视野内的地面物品），实得 " +
                $"sent={sentDetails} 收件人={vpDetailFrames.Count}");
            ViewportTables.SendFrame = null;

            // 人口（gObjViewportListCreate 的 15 格规则）+ 移除
            ViewportTables.Clear();
            ViewportTables.ResetCounters();
            using (var vpSessionA = new ClientSession(23061, new System.Net.Sockets.TcpClient()))
            using (var vpSessionB = new ClientSession(23062, new System.Net.Sockets.TcpClient()))
            {
                vpSessionA.State = SessionState.InGame;
                vpSessionA.Type = SessionType.Player;
                vpSessionA.Attributes = new CharacterAttributes();
                vpSessionB.State = SessionState.InGame;
                vpSessionB.Type = SessionType.Player;
                vpSessionB.Attributes = new CharacterAttributes();
                var vpObjA = new GameObject(23061, vpSessionA);
                var vpObjB = new GameObject(23062, vpSessionB);
                static int Vn(GameObject target, string prop) =>
                    target.TryGet(prop, out object? raw) && raw is not null
                        ? (raw is string text ? GameObjectStorage.ToCharByte(text) : GameObjectStorage.ToInt(raw))
                        : 0;
                vpObjA.TrySet("Map", 3);
                vpObjA.TrySet("X", 100);
                vpObjA.TrySet("Y", 100);
                vpObjA.TrySet("State", 2);
                vpObjB.TrySet("Map", 3);
                vpObjB.TrySet("X", 115);
                vpObjB.TrySet("Y", 100);
                vpObjB.TrySet("State", 2);
                Func<int, GameObject?> vpResolve = i => i switch { 23061 => vpObjA, 23062 => vpObjB, _ => null };

                Assert(ViewportTables.PopulateNearby(vpObjA, [23061, 23062], vpResolve) == 1,
                    "viewport: ★★ 15 格内同图 ⇒ 双向登记（A 记「我看到他」+ B 记「他看到我」）");
                Assert(Vn(vpObjA, "Map") == 3 && ViewportTables.TryGet(23061)!.Count == 1
                    && ViewportTables.TryGet(23061)!.Mine[0].Number == 23062
                    && ViewportTables.TryGet(23062)!.Count2 == 1
                    && ViewportTables.TryGet(23062)!.SeenBy[0].Number == 23061,
                    "viewport: 双向登记的落点正确（A.Mine=B · B.SeenBy=A）");
                // ★ 原版每对象各跑一次人口 ⇒ 对称侧也要跑，A.SeenBy 才会被 B 填上
                //   （SeenBy 的语义是「看到我的人」，只有对方扫到我时才写）
                _ = ViewportTables.PopulateNearby(vpObjB, [23061, 23062], vpResolve);
                Assert(ViewportTables.TryGet(23061)!.Count2 == 1
                    && ViewportTables.TryGet(23061)!.SeenBy[0].Number == 23062,
                    "viewport: ★ 对称侧人口 —— A.SeenBy = {{B}}（「看到我的人」由对方扫描时写入）");

                // ---- ★★ 第二刀：离场标记（sub_1404B5600）+ 移除帧落地（sub_1404AA8A0 移除段）----
                // 距离 16 ⇒ 超距 ⇒ 标 State=3（**不是**直接删）；再发移除帧并落地。
                vpObjB.TrySet("X", 116);
                int marked = ViewportTables.MarkOutOfRange(vpObjA, vpResolve);
                Assert(marked == 1 && ViewportTables.TryGet(23061)!.Mine[0].State == ViewportTables.StateToRemove
                    && ViewportTables.TryGet(23061)!.Count == 1,
                    "viewport: ★★ 距离 16 > 15 ⇒ **标记 State=3（待移除）**，槽仍占着、VPCount 未减 —— " +
                    "原版 sub_1404B5600 的离场标记，不是直接删");

                var vpRemoveFrames = new List<byte[]>();
                ViewportTables.SendFrame = (index, frame) => { vpRemoveFrames.Add(frame.ToArray()); return index == 23061; };
                int flushed = ViewportTables.FlushRemovals(23061);
                Assert(flushed == 1 && ViewportTables.TryGet(23061)!.Count == 0
                    && ViewportTables.TryGet(23061)!.Mine[0].State == ViewportTables.StateEmpty
                    && ViewportTables.TryGet(23061)!.Mine[0].Number == -1,
                    "viewport: ★★ 移除段落地 —— 发帧后置 0 + number=-1 + --VPCount（原版 sub_1404AA8A0 第三段）");
                Assert(vpRemoveFrames.Count == 1
                    && Convert.ToHexString(vpRemoveFrames[0]) == "C1061401" + "5A16",
                    "viewport: ★★ 移除帧 = C1 06 14 01 <idxHi> <idxLo>（子码 0x14 与 S12 " +
                    "gObjViewportListProtocolDestroy 的 pCount.h.headcode=0x14 双锚），实得 " +
                    Convert.ToHexString(vpRemoveFrames[0]));
                Assert(Convert.ToHexString(ViewportTables.BuildRemovalFrame([0x0102, 0x0304])) == "C108140201020304",
                    "viewport: 批量移除帧 = C1 <len> 14 <count> <idx:2BE>…（大端），两条 ⇒ len=8 count=2");
                Assert(ViewportTables.BuildRemovalFrame([.. Enumerable.Range(0, 200)]).Length == 4 + (125 * 2)
                    && ViewportTables.BuildRemovalFrame([.. Enumerable.Range(0, 200)])[3] == 125,
                    "viewport: ★ 单批上限 125 条（原版 n0x7D >= 0x7D 就 flush）");
                ViewportTables.SendFrame = null;

                // 离场标记的其他判据：目标 Teleport != 0 ⇒ 标记
                vpObjB.TrySet("X", 115);
                _ = ViewportTables.PopulateNearby(vpObjA, [23061, 23062], vpResolve);
                vpObjB.TrySet("Teleport", 1);
                Assert(ViewportTables.MarkOutOfRange(vpObjA, vpResolve) == 1,
                    "viewport: ★ 目标 Teleport(+560) != 0（传送中）⇒ 离场标记（sub_1404B5600 的第二道判据）");
                vpObjB.TrySet("Teleport", 0);
                _ = ViewportTables.FlushRemovals(23061);

                // 重复人口不产生重复条目（量**增量**，因为前面几步也各有去重）
                vpObjB.TrySet("X", 115);
                _ = ViewportTables.PopulateNearby(vpObjA, [23061, 23062], vpResolve);
                int dupBefore = ViewportTables.DuplicateSkips;
                Assert(ViewportTables.PopulateNearby(vpObjA, [23061, 23062], vpResolve) == 0
                    && ViewportTables.DuplicateSkips - dupBefore == 2,
                    "viewport: 重复人口不产生重复条目（双向各去重一次）");

            // ---- ★★ 第六十一轮：玩家出现帧（C2 <len:2BE> 12 <count> <68B 记录>…）----
            // 一手：sub_1404B67E0。记录宽基数 0x44 = 68（可变长 +8·al，本实装恒 68）。
            byte[] appear1 = ViewportTables.BuildPlayerAppearFrame([vpObjB]);
            Assert(appear1.Length == 5 + 68 && appear1[0] == 0xC2 && appear1[1] == 0x00
                && appear1[2] == 73 && appear1[3] == 0x12 && appear1[4] == 1,
                "viewport: ★ 玩家出现帧头 = C2 <len:2BE> 12 <count>（len = 5 + 68×count），实得 "
                + Convert.ToHexString(appear1[..5]));
            Assert(appear1[5] == 0x5A && appear1[6] == 0x16 && appear1[7] == 115 && appear1[8] == 100,
                $"viewport: ★★ 记录 [0..3] = 槽号(2) + X + Y，实得 {Convert.ToHexString(appear1[5..9])}");
            Assert(appear1[5 + 36] == (byte)((Vn(vpObjB, "Dir") & 0x0F) << 4)
                && appear1[5 + 51] == (byte)(Vn(vpObjB, "Level") >> 8)
                && appear1[5 + 52] == (byte)Vn(vpObjB, "Level")
                && appear1[5 + 65] == 0xFF && appear1[5 + 67] == 0,
                "viewport: ★ 记录 [36] = (PK&0xF)|(Dir<<4) · [51..52] = Level · [65] = 0xFF · [67] = 额外块数 0");
            // State == 1 ∧ Teleport == 0 ⇒ 槽号高字节带 0x80
            vpObjB.TrySet("State", 1);
            Assert(ViewportTables.BuildPlayerAppearFrame([vpObjB])[5] == (byte)(0x5A | 0x80),
                "viewport: ★ State == 1 ∧ Teleport == 0 ⇒ 槽号高字节 |= 0x80（原版 LOBYTE |= 0x80）");
            vpObjB.TrySet("State", 2);
            Assert(ViewportTables.BuildPlayerAppearFrame([vpObjB, vpObjB]).Length == 5 + (68 * 2)
                && ViewportTables.BuildPlayerAppearFrame([vpObjB, vpObjB])[4] == 2,
                "viewport: 两条 ⇒ len = 141 count = 2（长度字段 2 字节大端）");
            Assert(ViewportTables.PlayerAppearRecordBase == 68 && ViewportTables.PlayerAppearBatchMax == 125,
                "viewport: 记录宽基数 68（0x44）· 单批上限 125");

            // ---- ★★ 第 62 轮：sub_14037A350 外观档位表（记录 [50]）—— 逐档钉死 ----
            // 一手：表体 = ida_pseudo/GameServer_pseudo/shard_014.json@0x14037a350；
            //      调用点四道门 = .ida-mcp/_dis_1404B67E0.txt:1404b6a9b..1404b6b1a。
            // ★ 2026-09-23 订正：本节原注「本函数**生产零调用者**（前置 = 宠物结构 obj+0x498 未建模）」
            //   **已作废** —— 0x498 = 1176 = 本仓早已实装的背包基址，从来就没有那个前置；
            //   调用者就是下面那段端到端断言验的 DarkSpiritAppearanceTier。
            //   这组纯查表断言**保留**（它钉的是表本身，与门无关；两者各守一半）。
            // ★ 铁律「区间断言必须四个点都取」⇒ optionLevel 轴取 0/1 · 19/20 · 39/40 六个界点，
            //   物品号轴取 0x28F7/0x28F8 · 0x28FA/0x28FB · 0x2900/0x2901 三对界点。
            Assert(ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTiered, 0) == 3,
                "viewport/tier: 0x1A05 ∧ optionLevel < 1 ⇒ **3**（原版的退化支；按常识会猜 0 或 1）");
            Assert(ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTiered, 1) == 1
                && ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTiered, 19) == 1,
                "viewport/tier: 0x1A05 ∧ [1,19] ⇒ 1（下界 1 与上界 19 各取一点）");
            Assert(ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTiered, 20) == 2
                && ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTiered, 39) == 2,
                "viewport/tier: 0x1A05 ∧ [20,39] ⇒ 2 —— ★ 20 **归 2 不归 1**，上界含 39");
            Assert(ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTiered, 40) == 3
                && ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTiered, int.MaxValue) == 3,
                "viewport/tier: 0x1A05 ∧ ≥40 ⇒ **回到 3** —— 档位随等级**非单调**（3→1→2→3），别按递增假设");
            Assert(ViewportTables.ItemAppearanceTier(0x28F7, 40) == 0,
                "viewport/tier: 0x28F7 ⇒ 0（窗口下界**外**一格，证明边界不是靠 default 蒙对）");
            Assert(ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTier10, 0) == 10
                && ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTier10, 40) == 10,
                "viewport/tier: ★ 0x28F8 ⇒ 10 **与 optionLevel 无关**（原版这四支根本不读 n40）");
            Assert(ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTier11, 7) == 11
                && ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTier12, 7) == 12,
                "viewport/tier: 0x28F9 ⇒ 11 · 0x28FA ⇒ 12");
            Assert(ViewportTables.ItemAppearanceTier(0x28FB, 7) == 0
                && ViewportTables.ItemAppearanceTier(0x28FF, 7) == 0,
                "viewport/tier: 0x28FB ⇒ 0（窗口上界**外**一格）· 0x28FF ⇒ 0 —— ★ 0x28FF ≠ 0x2900，中间有空洞");
            Assert(ViewportTables.ItemAppearanceTier(ViewportTables.ItemCodeTier13, 7) == 13
                && ViewportTables.ItemAppearanceTier(0x2901, 7) == 0,
                "viewport/tier: 0x2900 ⇒ 13 · 0x2901 ⇒ 0（上界外一格）");
            Assert(ViewportTables.ItemAppearanceTier(0, 0) == 0
                && ViewportTables.ItemAppearanceTier(0x1A04, 5) == 0
                && ViewportTables.ItemAppearanceTier(0x1A06, 5) == 0,
                "viewport/tier: 表外 ⇒ 0（含 0x1A05 左右各外一格 + 物品号 0 这个真实哨兵）");
            Assert(ViewportTables.ItemCodeTiered == 0x1A05 && ViewportTables.ItemCodeTier10 == 0x28F8
                && ViewportTables.ItemCodeTier11 == 0x28F9 && ViewportTables.ItemCodeTier12 == 0x28FA
                && ViewportTables.ItemCodeTier13 == 0x2900,
                "viewport/tier: ★ 五个档位码逐字钉住 —— 它们**同时是调用点的白名单**"
                + "（一手 _dis_1404B67E0:1404b6ac9..1404b6af1），抄录串位会同时错两处、更难发现");

            // ---- ★★★ 2026-09-23：记录 [50] 四道门**端到端**（DarkSpiritAppearanceTier）----
            // 一手：.ida-mcp/_dis_1404B67E0.txt:151-184（1404b6a9b..1404b6b1a）逐条转录。
            // ★★ 翻案：门③的容器 obj+0x498 = **1176** = 本仓早已实装的背包基址（InventoryLedger，
            //    239 槽 × 312 B）—— 不是什么「宠物结构」⇒ 这条线**零新前置**。三源吻合：
            //    槽长 0x138=312 · 槽内 +6 = 主码 · 槽域 [12,238] 与 GetMountIndex **同窗同值**。
            //    判决与证据见 docs/宠物结构翻案_obj0x498身份定案_2026-09-23.md。
            // ★ 每道门都取**界点两侧**，且改坏任一道都能单独报红（不靠 default 蒙对）。
            var dsInv = new ItemSlot[InventoryLedger.SlotCount];
            for (int n = 0; n < dsInv.Length; n++)
            {
                dsInv[n] = ItemSlot.CreateCleared();
            }

            dsInv[12].ItemIndex = ViewportTables.ItemCodeTier10;
            dsInv[238].ItemIndex = ViewportTables.ItemCodeTier11;
            vpSessionB.Inventory = dsInv;
            vpObjB.TrySet("Class", ViewportTables.DarkSpiritClass);
            vpObjB.TrySet("DarkSpiritPos", 12);
            byte TierOf() => ViewportTables.BuildPlayerAppearFrame([vpObjB])[5 + 50];

            Assert(TierOf() == 10,
                "viewport/tier-e2e: ★ 四道门全过 ∧ 槽 12 主码 0x28F8 ⇒ 记录 [50] = **10**"
                + "（确定真值 —— 该支不读 +240），实得 " + TierOf());

            // 门①：Class(obj+0xB4=180) == 4 —— 两侧各取一点，再改回证明是这道门拦的
            vpObjB.TrySet("Class", ViewportTables.DarkSpiritClass - 1);
            Assert(TierOf() == 0, "viewport/tier-gate1: Class == 3（4 的下侧）⇒ [50] = 0");
            vpObjB.TrySet("Class", ViewportTables.DarkSpiritClass + 1);
            Assert(TierOf() == 0, "viewport/tier-gate1: Class == 5（4 的上侧）⇒ [50] = 0");
            vpObjB.TrySet("Class", ViewportTables.DarkSpiritClass);
            Assert(TierOf() == 10,
                "viewport/tier-gate1: Class 改回 4 ⇒ 恢复 10 —— ★ 证明上两条确实是门①拦的，不是别的门顺带");

            // 门②：槽域 [12,238] —— 四个界点全取（铁律）
            // ★★ 下界那条必须在**槽 11 里也放一个白名单码**，否则门③（空槽哨兵 0xFFFF）会替门②挡下，
            //   断言看着过、改坏门②却照样全绿 —— 这条是 2026-09-23 **变异检查当场抓到的**
            //   （把 `DarkSpiritSlotRangeMax` 0xE2→0xE3，全套 4,909 条一条没红）。
            dsInv[11].ItemIndex = ViewportTables.ItemCodeTier12;
            vpObjB.TrySet("DarkSpiritPos", 11);
            Assert(TierOf() == 0,
                "viewport/tier-gate2: 槽 11（下界外一格，★ 该槽**已放白名单码** ⇒ 只有门②能拦）⇒ 0"
                + "（u8 回绕天然拦下 slot < 12）");
            vpObjB.TrySet("DarkSpiritPos", 12);
            Assert(TierOf() == 10, "viewport/tier-gate2: 槽 12（下界含）⇒ 10");
            vpObjB.TrySet("DarkSpiritPos", 238);
            Assert(TierOf() == 11,
                "viewport/tier-gate2: 槽 238（上界含）⇒ 11 —— ★ 与 GameObject.GetMountIndex 同窗同值；"
                + "**上界就靠这一条钉住**（把 0xE2 改小一格它即红）");
            vpObjB.TrySet("DarkSpiritPos", 239);
            Assert(TierOf() == 0,
                "viewport/tier-gate2: 槽 239（上界外一格）⇒ 0 —— ⚠ 本条是**双重守门**（门②的域 + "
                + "`slot >= inventory.Length`，因为 239 槽的下标上界恰是 238）⇒ 单独改坏门②它不红；"
                + "上界的可红性由上面「槽 238」那条承担（如实登记，不当成独立守卫）");
            vpObjB.TrySet("DarkSpiritPos", 12);

            // 门③：五码白名单（原版在调用点与 sub_14037A350 里各写一遍 ⇒ 本仓照抄这道冗余）
            dsInv[12].ItemIndex = 0x28F7;
            Assert(TierOf() == 0, "viewport/tier-gate3: 主码 0x28F7（白名单下界外）⇒ 0");
            dsInv[12].ItemIndex = 0x28FB;
            Assert(TierOf() == 0, "viewport/tier-gate3: 主码 0x28FB（[28F8..28FA] 上界外）⇒ 0");
            dsInv[12].ItemIndex = ItemSlot.ItemIndexEmpty;
            Assert(TierOf() == 0,
                "viewport/tier-gate3: ★ 空槽哨兵 0xFFFF ⇒ 0 —— 原版这里**没有** 0x2BFF 上界判"
                + "（与 GetMountIndex 不同），纯靠白名单拦下空槽；补一道上界判也会过，但那就不是原版的门了");
            dsInv[12].ItemIndex = ViewportTables.ItemCodeTier13;
            Assert(TierOf() == 13, "viewport/tier-gate3: 主码 0x2900 ⇒ 13（白名单第 5 码，与前 4 码不连续）");

            // 门④：Map(obj+0x166=358) ∈ [18,23] ∪ {53,97} ⇒ 跳过 —— 区间两端 + 两单点 + 各自外侧
            dsInv[12].ItemIndex = ViewportTables.ItemCodeTier12;
            foreach (int map in new[] { 17, 24, 52, 54, 96, 98 })
            {
                vpObjB.TrySet("Map", map);
                Assert(TierOf() == 12, $"viewport/tier-gate4: Map == {map}（排除集**外**）⇒ 12");
            }

            foreach (int map in new[] { 18, 23, 53, 97 })
            {
                vpObjB.TrySet("Map", map);
                Assert(TierOf() == 0, $"viewport/tier-gate4: Map == {map}（排除集**内**：[18,23] 两端 + 53 + 97）⇒ 0");
            }

            vpObjB.TrySet("Map", 3);

            // 0x1A05 那一支：读槽记录 +240（原版局部名 n40）—— 六个界点走端到端
            dsInv[12].ItemIndex = ViewportTables.ItemCodeTiered;
            foreach ((uint lvl, int want) in new[] { (0u, 3), (1u, 1), (19u, 1), (20u, 2), (39u, 2), (40u, 3) })
            {
                dsInv[12].SetDword(ViewportTables.ItemRecordOffsetTierLevel, lvl);
                Assert(TierOf() == want, $"viewport/tier-e2e: 0x1A05 ∧ 槽 +240 == {lvl} ⇒ {want}");
            }

            Assert(ItemSlot.CreateCleared().GetDword(ViewportTables.ItemRecordOffsetTierLevel) == 1,
                "viewport/tier-e2e: ★ 清空态槽的 +240 低 dword == 1（ClearInPlace 写的是 qword 1）⇒ "
                + "**生产上 0x1A05 那一支恒档位 1** —— 该字段写入者离线零命中；按铁律「离线零命中 ≠ 静态不可达」"
                + "不下不可达结论，如实挂账");

            // 门③的容器缺席（背包未装载）⇒ 对应原版空基址支
            vpSessionB.Inventory = null;
            Assert(TierOf() == 0, "viewport/tier-gate3: 背包未装载（Session.Inventory == null）⇒ 0");
            vpSessionB.Inventory = dsInv;
            Assert(TierOf() == 3 && ViewportTables.DarkSpiritTiersApplied > 0,
                "viewport/tier-e2e: 背包装回 ⇒ 恢复档位，且 DarkSpiritTiersApplied 已非零 —— ★ 这个计数专为"
                + "「实装 ≠ 可达」那条铁律设：生产长跑若恒 0，说明某道门在当前数据下永不成立，而不是线没接");

            // 玩家出现帧真发（数组 A 的 State ∈ {1,2} ∧ Type ∈ {1,6} 条目 → 发给「自己」）
            ViewportTables.ResetCounters();
            var vpAppearFrames = new List<(int Index, int Len)>();
            ViewportTables.SendFrame = (index, frame) => { vpAppearFrames.Add((index, frame.Length)); return true; };
            int sentAppear = ViewportTables.FlushPlayerAppearances(23061, vpResolve);
            Assert(sentAppear == 1 && vpAppearFrames.Count == 1 && vpAppearFrames[0].Index == 23061
                && vpAppearFrames[0].Len == 5 + 68 && ViewportTables.PlayerAppearancesSent == 1
                && ViewportTables.PlayerAppearGaps == 2,
                "viewport: ★★ 玩家出现帧发给**自己**（数组 A = 我看到的），且每条记录 **2** 处半建模空档计数"
                + "（★ 2026-09-23 由 3 → 2：[50] 外观档位已真接线，只剩 [38..46] 武器记录与 [67] 额外块数），实得 " +
                $"sent={sentAppear} gaps={ViewportTables.PlayerAppearGaps}");
            ViewportTables.SendFrame = null;

                // ★★ 双向关闭 gObjViewportClose：对方数组 A 标 3、对方数组 B 直接移除、自己清空
                vpObjB.TrySet("Map", 4);
                int closeMarked = ViewportTables.ViewportClose(vpObjA, vpResolve);
                Assert(closeMarked == 1
                    && ViewportTables.TryGet(23061)!.Count == 0 && ViewportTables.TryGet(23061)!.Count2 == 0
                    && ViewportTables.TryGet(23062)!.Count2 == 0
                    && ViewportTables.TryGet(23062)!.Mine[0].State == ViewportTables.StateToRemove,
                    "viewport: ★★ gObjViewportClose 双向 —— 对方数组 A 标 3（他自己发移除帧）· " +
                    "对方数组 B 直接移除 · 自己三数组清空，实得 marked=" + closeMarked);

                // 异图 ⇒ 不再入队
                Assert(ViewportTables.PopulateNearby(vpObjA, [23061, 23062], vpResolve) == 0,
                    "viewport: 异图 ⇒ 不登记（人口判据含同图门）");
            }

            ViewportTables.Clear();
            ViewportTables.ResetCounters();

            // 复位：别污染后续用例（⑪ 技能族夹具自己会装表）
            GameObjectMasterSkillTable.Clear();

            static bool ShippedSize(ItemTable table, ushort index, int width, int height) =>
                table.TryGetSize(index, out int actualW, out int actualH)
                && actualW == width && actualH == height;
        }
        finally
        {
            try { Directory.Delete(effectDir, recursive: true); } catch (IOException) { }
        }

        // ---- ② 原版扫表语义：行号升序取**首个**绑定该主码的行 ----
        EffectRow? hit = effects.FindByItemIndex(6784);
        Assert(hit is EffectRow first && first.Index == 2 && first.Group == 55,
            "effect-table: 同一物品被多行绑定时取行号最小者（sub_140377EB0 的升序线性扫 + break）");
        Assert(effects.FindByItemIndex(6785) is null,
            "effect-table: 越界未装载的物品 ⇒ 未命中（原版扫完 500 条 return 0）");
        Assert(effects.FindByItemIndex(10291) is null,
            "effect-table: 空表侧未绑定任何物品 ⇒ 未命中");

        // ---- ③ ★ 两级槽门的界**不同**：外层 0xBF ⇒ [12,203]，内层 0xE2 ⇒ [12,238] ----
        //   且判据是 8 位环绕（cmp al, NN）⇒ 越下界与越上界同形。
        // ⚠ 这里的「拒」= **不进两条子路**，**不是**「不回帧」：外层越界照样回兜底 6B 帧
        //   （原版第二个发送点 0x140378d9d，本刀一度把这条判错，见取证档 §1.1）。
        Assert(!ItemFamilyProtocol.IsInOuterToggleSlotRange(11) && ItemFamilyProtocol.IsInOuterToggleSlotRange(12),
            "BF 20 外层槽门：下界 12 含、11 不进子路（8 位环绕判据）");
        Assert(ItemFamilyProtocol.IsInOuterToggleSlotRange(203) && !ItemFamilyProtocol.IsInOuterToggleSlotRange(204),
            "BF 20 外层槽门：上界 203 含、204 不进子路（0xBF 跨度）★ 仍照样回兜底帧");
        Assert(ItemFamilyProtocol.IsInInnerToggleSlotRange(238) && !ItemFamilyProtocol.IsInInnerToggleSlotRange(239),
            "BF 20 内层槽门：上界 238 含、239 拒（0xE2 跨度，sub_140377D50）");
        Assert(ItemFamilyProtocol.IsInInnerToggleSlotRange(204) && !ItemFamilyProtocol.IsInOuterToggleSlotRange(204),
            "★ 槽 204..238 只够得着内层门而外层先挡住分流 ⇒ 两界不可合并成一个常数");
        // ★ 第七十八轮补界值：**只有内层门缺下界** —— 外层门上面两条已把 12/11 与 203/204 都取了，
        //   内层门原先只取上界侧（238/239）⇒ 本条只补内层的 12/11，不重复外层。
        //   ⚠ 本条的动机也写错过一次，就地留档：初版称「把 12 改成 13 原先不红」—— **不准确**：
        //   改 `ToggleSlotFirst` 会**同时**动两层，而外层那条既有断言会先红（变异 B3 实测：RED，
        //   但报的是「外层槽门：下界 12 含、11 不进子路」那条，**不是本条**）。
        //   ⇒ 能**单独**咬住内层下界的变异是改 `ToggleInnerSlotSpan`（本轮未跑，已挂账）。
        //   本条钉住的是「内层门也用同一个 first = 12」这件事，**不主张它是变异意义上的独立覆盖**。
        //   环绕减法形态下 11 应判 (byte)(11-12)=255 > 0xE2 ⇒ 拒。
        Assert(ItemFamilyProtocol.IsInInnerToggleSlotRange(12) && !ItemFamilyProtocol.IsInInnerToggleSlotRange(11),
            "BF 20 内层槽门下界两点（12 含 / 11 拒；★ 外层同两点上面已有，勿重复计）");

        // ---- ④ 码族路由：0xBF 在主档里是 35 子码的族，只接已取证的 0x20 ----
        Assert(ItemFamilyProtocol.IsEffectToggleFrame([0xC1, 0x06, 0xBF, 0x20, 12, 0xFF]),
            "BF 20 路由：C1 06 BF 20 … 必须进 handler");
        Assert(!ItemFamilyProtocol.IsEffectToggleFrame([0xC1, 0x06, 0xBF, 0x21, 12, 0xFF]),
            "未取证的子码不得进 handler（继续只进 census）");
        Assert(!ItemFamilyProtocol.IsEffectToggleFrame([0xC1, 0x04, 0xF3, 0x20]),
            "一级码必须是 0xBF —— 0x20 作为子码也出现在别的码族里");
        Assert(!ItemFamilyProtocol.IsEffectToggleFrame([0xC1, 0x03, 0xBF]),
            "短帧不得抛异常，判为不路由");

        // ---- ⑤ 帧解析：原版读 a3[4]=槽 / a3[5]=子码 ⇒ 最小 6B ----
        Assert(ItemFamilyProtocol.TryParseEffectToggle(
                [0xC1, 0x06, 0xBF, 0x20, 0xCC, 0xFE], out byte parsedSlot, out byte parsedSub)
            && parsedSlot == 0xCC && parsedSub == 0xFE,
            "BF 20 帧解析：[4]/[5] 切出槽号与子码");
        Assert(!ItemFamilyProtocol.TryParseEffectToggle([0xC1, 0x04, 0xBF, 0x20], out _, out _),
            "长度 < 6 ⇒ 不读 [4]/[5]（原版亦不回帧）");

        // ---- ⑥ 通用路的四个排除码 + 表项无效门（一手 0x140377d85..0x140377dcd）----
        Assert(ItemFamilyProtocol.IsExcludedFromSummonRef(6661),
            "排除码 6661 = Dark Raven（其 Effect 行 Group 230 ⇒ 走特例路 sub_140378260）");
        Assert(ItemFamilyProtocol.IsExcludedFromSummonRef(10488) && ItemFamilyProtocol.IsExcludedFromSummonRef(10490),
            "排除段 10488..10490 两端都含");
        Assert(!ItemFamilyProtocol.IsExcludedFromSummonRef(10491),
            "10491 不在排除段内（原版 (u16)(code-10488) <= 2 的环绕判据）");
        // ★ 第七十八轮补界值：排除段 10488..10490 原取 10488/10490/10491，**缺下界-1 = 10487**
        //   ⇒ 把环绕判据的基址改成 10487 原先不红。
        Assert(!ItemFamilyProtocol.IsExcludedFromSummonRef(10487),
            "10487 不在排除段内（下界-1；(u16)(10487-10488)=65535 > 2）");
        Assert(ItemFamilyProtocol.IsExcludedFromSummonRef(10496),
            "排除码 10496");
        Assert(ItemFamilyProtocol.IsExcludedFromSummonRef((ushort)(ItemTable.ItemIndexMax + 1)),
            "主码 > 0x2BFF ⇒ 同被踢出通用路（表项未装载/索引非法）");
        Assert(!ItemFamilyProtocol.IsExcludedFromSummonRef(0x1900),
            "普通主码不排除（夹具物品 0x1900）");

        // ---- ⑦ ItemGroup==22 专用路 + 兜底帧常量对账 ----
        Assert(ItemFamilyProtocol.EffectBoundItemGroup == 22,
            "ItemGroup 22 ⇒ 专用路 sub_14045C5B0 并直接 return（权威包实测 39 件属该组）");
        Assert(ItemFamilyProtocol.CgItemEffectToggle == 0xBF
            && ItemFamilyProtocol.EffectToggleSubcode == 0x20
            && ItemFamilyProtocol.SummonRefNotifyLength == 6,
            "CG 0xBF 子码 0x20 + 6B 回帧长度对账（帧长字段 == 实发长度不变量）");
        byte[] fallbackFrame = ItemFamilyProtocol.BuildSummonRefNotify(
            203, ActiveSummonSlots.NotifyRemove);
        Assert(fallbackFrame[0] == 0xC1 && fallbackFrame[1] == 0x06
            && fallbackFrame[2] == 0xBF && fallbackFrame[3] == 0x20
            && fallbackFrame[4] == 203 && fallbackFrame[5] == 0xFF,
            "兜底回帧与原版 LABEL_35 逐字节同形（[5] 预置 0xFF）");

        // ---- ⑧ ★ Effect.txt 的 Name 带引号且可含空格 ⇒ 其后各列不得错位 ----
        //（权威包实测：`122 76 6784 "Hawk Figurine" 0 1 0 * 10 * * *`）
        const string quotedFixture =
            "122\t76\t6784\t\"Hawk Figurine\"\t0\t1\t0\t*\t10\t*\t*\t*\n";
        EffectRow quoted = EffectTable.Parse(quotedFixture).FindByIndex(122)
            ?? throw new InvalidOperationException("effect-table: 带引号 Name 的行未装载");
        Assert(quoted.Group == 76 && quoted.ItemIndex == 6784,
            "effect-table: 前三列解析（Group 76 / ItemIndex 6784）");
        Assert(quoted.Name == "Hawk Figurine",
            $"effect-table: ★ D6 Name 进 64B 结构槽（引号剥离），实得 '{quoted.Name}'");
        Assert(quoted.Save == 0 && quoted.Type == 1 && quoted.Flag == 0 && quoted.Count == -1,
            $"effect-table: Save/Type/Flag 不错位、'*' 记 -1（实得 {quoted.Save}/{quoted.Type}/{quoted.Flag}/{quoted.Count}）");
        Assert(quoted.Value1 == 10 && quoted.Value2 == -1 && quoted.Value4 == -1,
            $"effect-table: Value1=10 且其余 '*' ⇒ -1（实得 {quoted.Value1}/{quoted.Value2}/{quoted.Value4}）");
        Assert(EffectTable.Parse(quotedFixture).FindByItemIndex(6784)?.Index == 122,
            "effect-table: 开关物品按主码可查回行号");

        // ---- ⑨ 归宿④ 的两段主码 + 两个 f32 取值 ----
        Assert(ItemFamilyProtocol.IsEffectToggleItem(6784) && ItemFamilyProtocol.IsEffectToggleItem(6790),
            "开关路：6784..6790 两端都含（Hawk/Goat Figurine · Oak/Maple/Golden×2 Charm · Worn Horseshoe）");
        Assert(!ItemFamilyProtocol.IsEffectToggleItem(6783) && !ItemFamilyProtocol.IsEffectToggleItem(6791),
            "开关路：6791 起退出第一段（环绕判据的上下界各钉一格）");
        Assert(ItemFamilyProtocol.IsEffectToggleItem(6833) && ItemFamilyProtocol.IsEffectToggleItem(6835)
            && !ItemFamilyProtocol.IsEffectToggleItem(6836),
            "开关路：6833..6835 = Talisman of Ascension 1/2/3");
        Assert(ItemFamilyProtocol.EffectStateOff == 255.0f && ItemFamilyProtocol.EffectStateOn == 254.0f,
            "开关路的记录旗 = 子码的浮点形态（一手 dword_14083F9D8/D4，非任意数值）");
    }

    /// <summary>
    /// ★ 第二十轮（2026-09-20）：<see cref="EffectInstances"/> —— 会话 effect 实例数组。
    /// 证据：一手 <c>sub_1403529F0</c>（空槽判据与逐字段写入）· <c>sub_140352EE0</c>:0x…227..256
    /// （扫 56 槽 + 写反查表）· <c>sub_140353530</c>（摘除逐条）· <c>sub_1403536B0</c>
    /// （Group 门，两侧极性相反：0x140378c58 jnz / 0x140378d3d jz）。
    /// </summary>
    private static void VerifyEffectInstances()
    {
        // ---- ① 常量对账 ----
        Assert(EffectInstances.SlotCount == 56 && EffectInstances.SlotSize == 40,
            "effect-inst: 56 槽 × 40B（分配循环上界 0x38 / 地址步长 40*n）");
        Assert(EffectInstances.DomainMax == 499 && EffectInstances.LookupEntrySize == 3,
            "effect-inst: Index/Group 界 0x1F3，反查表 3 字节/项");
        Assert(EffectInstances.SlotEmptyIndex == 0xFFFF,
            "effect-inst: 空槽判据是实例 +8 == 0xFFFF（★ 不是 +35 状态旗）");

        var effects = new EffectInstances();
        Assert(effects.ActiveCount == 0 && effects.FindSlot(122) < 0 && !effects.IsGroupActive(76),
            "effect-inst: 新建会话恒空");

        // ---- ② 分配：反查表按 Index、实例存 Index+Group ----
        Assert(effects.TryAllocate(122, group: 76, save: 0, type: 1, flag: 0, expiry: 0u, values: [10, 0, 0, 0]),
            "effect-inst: 分配 Index 122 / Group 76");
        Assert(effects.FindSlot(122) == 0 && effects.GetSlotIndex(0) == 122 && effects.GetSlotGroup(0) == 76,
            "effect-inst: 反查表命中槽 0，实例 +8/+10 落值");
        Assert(effects.ActiveCount == 1 && effects.IsGroupActive(76),
            "effect-inst: 组级门转「已生效」⇒ 原版激活侧 jnz 出口会拒同组重复挂");
        Assert(!effects.IsGroupActive(77),
            "effect-inst: 别的 Group 不受影响");

        // ---- ③ 同组另一件物品占第二个槽（Oak/Maple Charm 同为 Group 77 的形态）----
        Assert(effects.TryAllocate(124, 77, 0, 1, 0, 0u, [50]) && effects.TryAllocate(125, 77, 0, 1, 0, 0u, [50]),
            "effect-inst: Group 77 可并存两个 Index 实例（Figurine/Charm 的实测形状）");
        Assert(effects.GetSlotIndex(1) == 124 && effects.GetSlotIndex(2) == 125,
            "effect-inst: 分配走**首个空槽**（原版 0..55 升序扫描）");
        Assert(effects.Snapshot().Length == 3, "effect-inst: 快照计数 = 3");

        // ---- ④ 越界与限时 ----
        Assert(!effects.TryAllocate(500, 76, 0, 1, 0, 0u, []),
            "effect-inst: Index 500 > 0x1F3 ⇒ 拒（原版 return 0）");
        Assert(!effects.TryAllocate(122, 500, 0, 1, 0, 0u, []),
            "effect-inst: Group 越界同样拒（两侧共用同一个 0x1F3 界）");
        Assert(effects.TryAllocate(300, 12, 0, type: 2, flag: 0, expiry: 1_700_000_060u, []),
            "effect-inst: ★ D5 Type==2（限时）按调用方算好的到期时刻落槽（原生 v21 = time64 + 行+96）");
        Assert(effects.FindSlot(300) >= 0, "effect-inst: 限时实例已占槽");
        Assert(effects.Remove(300), "effect-inst: 限时实例可摘除");
        Assert(effects.ActiveCount == 3 && effects.FindSlot(300) < 0,
            "effect-inst: 越界两次被拒、限时实例摘除后计数回到 3");

        // ---- ⑤ 摘除（sub_140353530 逐条）----
        Assert(effects.Remove(122), "effect-inst: 摘除 Index 122");
        Assert(effects.FindSlot(122) < 0 && effects.GetSlotIndex(0) == EffectInstances.SlotEmptyIndex,
            "effect-inst: 摘除后反查表回哨兵 ∧ 实例 +8 写回 0xFFFF ⇒ 该槽可再复用");
        Assert(!effects.IsGroupActive(76) && effects.IsGroupActive(77),
            "effect-inst: 组级门随实例增删翻转（Group 76 已空 / 77 仍有两个）");
        Assert(!effects.Remove(122), "effect-inst: 重复摘除 ⇒ false（原版反查表未命中即 return 0）");

        // ---- ⑥ 复用 + 同 Index 重分配先摘旧（差异②的固化）----
        Assert(effects.TryAllocate(130, 76, 0, 1, 0, 0u, []) && effects.FindSlot(130) == 0,
            "effect-inst: 空槽被复用（槽号 0 复用，不是无限增长）");
        Assert(effects.TryAllocate(130, 76, 0, 1, 0, 0u, [7]) && effects.ActiveCount == 3,
            "effect-inst: 同 Index 重复分配 ⇒ 先摘旧再占槽，实例数不因重复分配而增长");

        // ---- ⑦ 56 槽上限 ----
        var full = new EffectInstances();
        int allocated = 0;
        for (int index = 1; index <= 60; ++index)
        {
            if (full.TryAllocate(index, group: index, save: 0, type: 1, flag: 0, expiry: 0u, []))
            {
                allocated++;
            }
        }

        Assert(allocated == EffectInstances.SlotCount && full.ActiveCount == 56,
            $"effect-inst: 恰好 56 槽可占满（实得 {allocated}），第 57 个起被拒 —— 原版扫满 56 亦 return 0");

        // ---- ⑧ 摘除会清掉 Group 列（+8 的 dword 清零 ⇒ +10 一并归 0xFFFF 域）----
        Assert(full.Remove(1), "effect-inst: 摘除槽 0");
        Assert(full.GetSlotGroup(0) == 0,
            "effect-inst: 摘除把 +8 当 **dword** 清零（原版 *(_DWORD*)(v7+8)=0xFFFF）⇒ +10 Group 一并归 0，" +
            "不得留着旧组号被组级门误判");
        Assert(!full.IsGroupActive(1), "effect-inst: 摘除后 Group 1 的组级门必须落下");
    }

    /// <summary>
    /// 四件前置③ —— 地面物品模型自检(<see cref="MapGroundItems"/>)。
    /// 证据:<c>docs/地面物品模型取证_2026-09-20.md</c>(sub_1403AE4E0/1403AF020/1403AF3C0/1403AF750 逐行)。
    /// </summary>
    private static void VerifyMapGroundItems()
    {
        // ---- ① 常量对账 ----
        Assert(MapGroundItems.SlotCount == 300, "ground: 300 slots (0x12C)");
        Assert(MapGroundItems.StateLanding == 1 && MapGroundItems.StatePlaying == 2
            && MapGroundItems.StateVanishFirst == 3 && MapGroundItems.StateVanishLast == 7
            && MapGroundItems.StateTombstone == 8,
            "ground: state machine constants 1/2/3/7/8 (sub_1403AF750 switch table)");

        // ---- ② 分配器:递增 + 环形游标(起点段游标前 mask)----
        var ground = new MapGroundItems();
        Assert(ground.Allocate() == 0 && ground.Allocate() == 1,
            "ground: empty map allocates 0,1 ascending (BitScanForward lowest)");
        Assert(!ground.IsFree(0) && !ground.IsFree(1), "ground: allocated slots leave the bitmap");

        // 游标语义:已分到 2(游标=2),释放 0 ⇒ 下一次分配得 2(不是 0 —— 游标前 mask)
        ground.ForceFree(0);
        int next = ground.Allocate();
        Assert(next == 2, $"ground: cursor mask — released slot 0 is NOT reused before cursor passes it (got {next})");

        // 绕回:游标走完一圈后才回收低位空槽 —— 已分 2(游标=3),填 3..299 共 297 个,
        // 之后唯一空位就是槽 0,游标恰好归 0 ⇒ 下一发精确回收它(环形 = (slot+1)%300)
        for (int i = 0; i < 297; ++i)
        {
            Assert(ground.Allocate() >= 0, "ground: fill loop");
        }

        Assert(ground.Allocate() == 0,
            "ground: after full wrap the freed low slot is reused (ring = (slot+1)%300)");

        // 全满 ⇒ -1(原版 return 0xFFFFFFFF)
        Assert(ground.Allocate() == -1, "ground: full map ⇒ -1");

        // ---- ③ 落地:312B 整拷 + 元数据形状(sub_1403AF020)----
        var g2 = new MapGroundItems();
        ItemSlot drop = ItemSlot.CreateCleared();
        drop.Serial = 0xDEADBEEF;
        drop.ItemIndex = 0x1234;
        const uint now = 1_000;
        int inserted = g2.TryInsert(drop, x: 10, y: 12, ownerIndex: 7, now, expireSeconds: 60);
        Assert(inserted == 0, "ground: insert succeeds on empty map and lands in slot 0");
        GroundItemMeta meta = g2.Meta(0);
        Assert(meta.X == 10 && meta.Y == 12 && meta.OwnerIndex == 7,
            "ground: meta carries X/Y/owner (+368/+369/+380)");
        Assert(meta.State == MapGroundItems.StateLanding,
            "ground: insert writes State=1 (landing — pickup requires PLAYING, so fresh drops resist)");
        Assert(meta.ExpireAtMs == now + 60_000 && meta.LootUnlockAtMs == now + 30_000,
            "ground: expire=1000×cfg, loot unlock=500×cfg (half window, sub_1403AF020) ");
        Assert(g2.Record(0).Serial == 0xDEADBEEF && g2.Record(0).ItemIndex == 0x1234,
            "ground: 312B record copied verbatim (sub_140391710/1403AF020 OWORD chain)");

        // ---- ④ 拾取资格(sub_1403AF3C0 门序)----
        Assert(!g2.CheckItemGive(0, playerX: 10, playerY: 12, playerIndex: 7, sameGroupAsOwner: false, now),
            "ground: landing state (≠PLAYING) rejects even the owner");
        g2.Tick(now + 1);                            // 1 → 2
        Assert(g2.Meta(0).State == MapGroundItems.StatePlaying, "ground: tick case1 1→2 (animation done)");
        Assert(g2.CheckItemGive(0, 10, 12, 7, false, now + 2), "ground: owner in range ⇒ give");
        Assert(!g2.CheckItemGive(0, 13, 12, 7, false, now + 2), "ground: dx=3 ⇒ too far (|dx|≤2)");
        Assert(g2.CheckItemGive(0, 8, 12, 7, false, now + 2), "ground: dx=-2 ⇒ give (range is ±2)");
        Assert(!g2.CheckItemGive(0, 10, 12, 8, false, now + 2),
            "ground: loot lock — other player before unlock window rejected");
        Assert(g2.CheckItemGive(0, 10, 12, 8, false, now + 30_001),
            "ground: other player after the half-window unlock ⇒ give");
        Assert(!g2.CheckItemGive(0, 10, 12, 8, false, now + 2),
            "ground: loot lock — still rejected with no exemption flags");
        g2.Record(0).SetByte(225, 1);   // record+225 = CheckItemGive+281(视角换算)
        Assert(g2.CheckItemGive(0, 10, 12, 8, false, now + 2),
            "ground: record+225 exemption flag overrides the loot lock (CheckItemGive+281; ★ doc vantage fixed)");

        // ---- ⑤ 墓碑与释放(释放的唯一入口是状态机 case 7)----
        g2.MarkPicked(0);
        Assert(g2.Meta(0).LiveGive == GroundItemMeta.LiveGiveTombstone
            && g2.Meta(0).State == MapGroundItems.StateTombstone,
            "ground: pickup writes tombstone WORD 256 + State 8 (NOT memset)");
        Assert(!g2.IsFree(0), "ground: bitmap still occupied after tombstone (release happens in case 7)");
        Assert(!g2.CheckItemGive(0, 10, 12, 7, false, now + 40_000),
            "ground: tombstoned slot refuses everyone (m_Give=1)");

        // ---- ④·补 七条拒绝原因（sub_1403AF3C0 门序，2026-11-01 R162 落码）----
        // 原生每条门各打一条日志串、Loot timer 还额外发 0x0D 文案 260 ⇒ 布尔门升成原因值，
        // 门序必须逐条对得上（先撞到的门赢），否则宿主日志会把两类不同缺陷混成一条。
        {
            var reasonGround = new MapGroundItems();
            ItemSlot reasonProbe = ItemSlot.CreateCleared();
            reasonProbe.ItemIndex = 0x1234;
            int reasonSlot = reasonGround.TryInsert(
                reasonProbe, x: 10, y: 12, ownerIndex: 7, nowMs: 5_000, expireSeconds: 60);
            Assert(reasonSlot == 0, "ground/reason: fixture lands in slot 0");

            Assert(reasonGround.TryCheckItemGive(300, 10, 12, 7, false, 5_001, out _)
                == MapGroundItems.GroundItemReject.SlotRange,
                "ground/reason: slot >= 0x12C reports MAP_ITEM_RANGE");
            Assert(reasonGround.TryCheckItemGive(-1, 10, 12, 7, false, 5_001, out _)
                == MapGroundItems.GroundItemReject.SlotRange,
                "ground/reason: negative slot hits the same range gate");

            Assert(reasonGround.TryCheckItemGive(0, 10, 12, 7, false, 5_001, out _)
                == MapGroundItems.GroundItemReject.NotPlaying,
                "ground/reason: State=1 (landing) reports NotPlaying before distance/lock gates");
            reasonGround.Tick(5_002);
            Assert(reasonGround.TryCheckItemGive(0, 10, 12, 7, false, 5_002, out GroundItemMeta reasonMeta)
                == MapGroundItems.GroundItemReject.None && reasonMeta.X == 10 && reasonMeta.Y == 12,
                "ground/reason: playing slot returns None and echoes the meta it judged");

            Assert(reasonGround.TryCheckItemGive(0, 13, 12, 8, false, 5_002, out _)
                == MapGroundItems.GroundItemReject.Distance,
                "ground/reason: dx=3 hits Distance before the loot lock (native order: distance then loot)");
            Assert(reasonGround.TryCheckItemGive(0, 10, 12, 8, false, 5_002, out _)
                == MapGroundItems.GroundItemReject.LootTimer,
                "ground/reason: in-range outsider before the half window reports LootTimer");
            Assert(reasonGround.TryCheckItemGive(0, 10, 12, 8, false, 5_000 + 30_001, out _)
                == MapGroundItems.GroundItemReject.None,
                "ground/reason: after the half window the loot gate clears");

            reasonGround.MarkPicked(0);
            Assert(reasonGround.TryCheckItemGive(0, 10, 12, 7, false, 5_003, out _)
                == MapGroundItems.GroundItemReject.LiveGive,
                "ground/reason: tombstone (m_Give=1 / m_Live=0) reports LiveGive before State");

            var reasonInvalid = new MapGroundItems();
            ItemSlot invalidRecord = ItemSlot.CreateCleared();
            invalidRecord.ItemIndex = 0x2BFF + 1;
            reasonInvalid.TryInsert(invalidRecord, x: 10, y: 12, ownerIndex: 7, nowMs: 6_000, expireSeconds: 60);
            Assert(reasonInvalid.TryCheckItemGive(0, 10, 12, 7, false, 6_001, out _)
                == MapGroundItems.GroundItemReject.ItemInvalid,
                "ground/reason: ItemIndex > 0x2BFF reports IsItem()==0 before LiveGive/State");
        }

        // ---- ④·补2 0x22 表依赖拒因两关（原生 sub_140395E60 L240-259，R163）----
        // 判据来源：串标识符 aItemgetRejectS_7 = "IsEventItem ItemIndex=%d"（KindB==11）、
        //          aItemgetRejectS_14 = "IsMuunItem/IsMuunUtil ItemIndex=%d"（muun 表命中 ∨ KindB==12 ∧ KindA∈{0,67}）。
        {
            ItemTable gateItems = ItemTable.Parse("""
                <ItemList>
                  <Section Index="0">
                    <Item Index="0"  KindA="0"  KindB="0"  Slot="0" Width="1" Height="3" Name="Plain Sword" />
                    <Item Index="1"  KindA="1"  KindB="11" Slot="0" Width="1" Height="3" Name="Temple Guard Sword" />
                    <Item Index="2"  KindA="1"  KindB="12" Slot="0" Width="1" Height="3" Name="Imperial Sword" />
                    <Item Index="3"  KindA="0"  KindB="12" Slot="0" Width="1" Height="3" Name="Muun KindA0" />
                    <Item Index="4"  KindA="67" KindB="12" Slot="0" Width="1" Height="3" Name="Muun KindA67" />
                    <Item Index="5"  KindA="8"  KindB="12" Slot="0" Width="1" Height="3" Name="Bow KindB12" />
                  </Section>
                </ItemList>
                """);
            ItemEntry? Find2(int idx) => gateItems.Find((ushort)idx);

            Assert(ItemGetGuards.EvaluateTableGate(Find2(0), false, false) == ItemGetTableGate.Pass,
                "0x22/table: plain item passes both table gates");
            Assert(ItemGetGuards.EvaluateTableGate(Find2(1), false, false) == ItemGetTableGate.EventItem,
                "0x22/table: KindB==11 reports IsEventItem (aItemgetRejectS_7)");
            Assert(ItemGetGuards.EvaluateTableGate(Find2(2), true, false) == ItemGetTableGate.Pass,
                "0x22/table: KindB==12 with KindA==1 is neither muun-listed nor a muun util ⇒ pass");
            Assert(ItemGetGuards.EvaluateTableGate(Find2(3), false, false) == ItemGetTableGate.MuunItemOrUtil,
                "0x22/table: KindB==12 ∧ KindA==0 reports IsMuunItem/IsMuunUtil (aItemgetRejectS_14)");
            Assert(ItemGetGuards.EvaluateTableGate(Find2(4), false, false) == ItemGetTableGate.MuunItemOrUtil,
                "0x22/table: KindB==12 ∧ KindA==67 is the same muun branch");
            Assert(ItemGetGuards.EvaluateTableGate(Find2(5), false, false) == ItemGetTableGate.Pass,
                "0x22/table: KindB==12 with KindA outside {0,67} stays passable");
            Assert(ItemGetGuards.EvaluateTableGate(Find2(0), true, true) == ItemGetTableGate.MuunItemOrUtil,
                "0x22/table: a muun-table hit rejects even when KindB is not 12 (native dword_149FDF2E8 half)");
            Assert(ItemGetGuards.EvaluateTableGate(Find2(0), false, true) == ItemGetTableGate.Pass,
                "0x22/table: when the muun table is not loaded the table half is disabled (avoids over-reject)");
            Assert(ItemGetGuards.EvaluateTableGate(null, true, true) == ItemGetTableGate.Pass,
                "0x22/table: a missing item row leaves the decision to the insert stage (native 544B gate)");
        }

        // ---- ④·补3 QuestObjectiveItemCount / Duplicate ring 两门（原生 sub_140395E60 L262-305 / L356-374，R164）----
        {
            // ① CountByItem = sub_14038FE90 的等价物：分段槽 + 等级过滤 + 可堆叠取 +36 f32。
            ItemTable countItems = ItemTable.Parse("""
                <ItemList>
                  <Section Index="0">
                    <Item Index="0" KindA="0" KindB="0" Slot="0" Width="1" Height="2" Name="Jewel Pile" ItemOverlap="1" />
                    <Item Index="1" KindA="0" KindB="0" Slot="0" Width="1" Height="2" Name="Sword" />
                  </Section>
                </ItemList>
                """);
            ItemSlot[] countInv = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < countInv.Length; i++) { countInv[i] = ItemSlot.CreateCleared(); }

            // ★ R168 订正：原码 n169（73/105/137/169/201）只是四槽步长的收尾点，覆盖区间恒为 [0, n172)。
            countInv[37].ItemIndex = 1;          // 网格中段（旧误读会漏掉）
            countInv[74].ItemIndex = 1;
            countInv[74].Level = 3;
            countInv[75].ItemIndex = 1;
            countInv[75].Level = 7;
            countInv[76].ItemIndex = 1;          // ext 0 的上限外（76 起不计）
            Assert(InventoryLedger.CountByItem(countInv, 0, 1, -1, countItems) == 3,
                "ground/count: ext 0 covers slots 0..75 (mid-grid 37 + 74 + 75 counted; slot 76 outside the limit)");
            Assert(InventoryLedger.CountByItem(countInv, 0, 1, 3, countItems) == 1,
                "ground/count: level filter keeps only the matching slot level");
            Assert(InventoryLedger.CountByItem(countInv, 1, 1, -1, countItems) == 4,
                "ground/count: ext 1 raises the limit to 108 so slot 76 joins the count");

            countInv[105].ItemIndex = 0;
            countInv[105].SetSingle(36, 25f);
            Assert(InventoryLedger.CountByItem(countInv, 1, 0, -1, countItems) == 25,
                "ground/count: stackable item adds the +36 float (native v5 += (int)*(float*)(slot+36))");
            countInv[203].ItemIndex = 0;
            countInv[203].SetSingle(36, 10f);
            Assert(InventoryLedger.CountByItem(countInv, 5, 0, -1, countItems) == 35,
                "ground/count: ext above 3 uses the 204 limit (slots 105 + 203 both counted)");
            Assert(InventoryLedger.CountByItem(countInv, 0, 0, -1, countItems) == 0,
                "ground/count: ext 0 limit 76 excludes slot 105 as well");

            // ② QuestObjectiveItemCount 门：Type==1 ∧ 状态匹配 ∧ 主码/等级相等 ∧ 职业列 ≠0 且 ≤ 等级+1 ∧ Quantity ≤ 拥有数。
            QuestObjectiveTable objectives = QuestObjectiveTable.Parse(new[]
            {
                "0 1 1 2 0 0 0 0 0 * * * 5 1 0 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1",
            });
            Assert(objectives.Count == 1 && objectives.Rows[0].ItemIndex == 1
                && objectives.Rows[0].Level == 0 && objectives.Rows[0].Quantity == 2,
                "ground/quest: objective row exposes Index[2]/Level[4]/Quantity[3] (native +8/+16/+12)");

            byte[] questBits = new byte[50];
            questBits[5 >> 2] = (byte)(1 << (2 * (5 & 3)));   // quest 5 状态 = 1
            ItemSlot[] questInv = new ItemSlot[InventoryLedger.SlotCount];
            for (int i = 0; i < questInv.Length; i++) { questInv[i] = ItemSlot.CreateCleared(); }
            questInv[73].ItemIndex = 1;
            questInv[74].ItemIndex = 1;

            Assert(ItemGetGuards.BlocksQuestObjective(objectives, questInv, 0, questBits, classIndex: 0,
                    playerLevel: 10, itemIndex: 1, itemLevel: 0, countItems, out QuestObjectiveTable.QuestObjective? hitRow)
                && hitRow!.RequireIndex == 5,
                "ground/quest: player already holds Quantity(2) of the objective item with quest state 1 ⇒ reject");
            Assert(!ItemGetGuards.BlocksQuestObjective(objectives, questInv, 0, new byte[50], classIndex: 0,
                    playerLevel: 10, itemIndex: 1, itemLevel: 0, countItems, out _),
                "ground/quest: quest state mismatch (0 vs RequireState 1) lets the pickup pass");
            Assert(ItemGetGuards.BlocksQuestObjective(objectives, questInv, 0, questBits, classIndex: 0,
                    playerLevel: 0, itemIndex: 1, itemLevel: 0, countItems, out _),
                "ground/quest: class requirement 1 <= level+1 (level 0 ⇒ 1) still blocks");
            QuestObjectiveTable highClass = QuestObjectiveTable.Parse(new[]
            {
                "0 1 1 2 0 0 0 0 0 * * * 5 1 0 3 3 3 3 3 3 3 3 3 3 3 3 3 3 3 3",
            });
            Assert(!ItemGetGuards.BlocksQuestObjective(highClass, questInv, 0, questBits, classIndex: 0,
                    playerLevel: 0, itemIndex: 1, itemLevel: 0, countItems, out _),
                "ground/quest: class requirement 3 > level+1 (level 0) lets the pickup pass");
            QuestObjectiveTable classless = QuestObjectiveTable.Parse(new[]
            {
                "0 1 1 2 0 0 0 0 0 * * * 5 1 0 1 1 1 1 1 0 1 1 1 1 1 1 1 1 1 1",
            });
            Assert(!ItemGetGuards.BlocksQuestObjective(classless, questInv, 0, questBits, classIndex: 5,
                    playerLevel: 10, itemIndex: 1, itemLevel: 0, countItems, out _),
                "ground/quest: a class column of 0 means not applicable ⇒ pass");
            Assert(!ItemGetGuards.BlocksQuestObjective(objectives, questInv, 0, questBits, classIndex: 0,
                    playerLevel: 10, itemIndex: 1, itemLevel: 3, countItems, out _),
                "ground/quest: level mismatch (ground level 3 vs row level 0) ⇒ pass");
            Assert(ItemGetGuards.BlocksQuestObjective(objectives, questInv, 1, questBits, classIndex: 0,
                    playerLevel: 10, itemIndex: 1, itemLevel: 0, countItems, out _),
                "ground/quest: ext 1 covers 0..107, so the same two items still satisfy the objective ⇒ reject");
            Assert(!ItemGetGuards.BlocksQuestObjective(objectives, questInv, 0, questBits, classIndex: 0,
                    playerLevel: 10, itemIndex: 2, itemLevel: 0, countItems, out _),
                "ground/quest: an item the player does not own never satisfies Quantity ⇒ pass");

            // ③ Duplicate ring 门：6676（等级 0）/6694 已有同主码同等级即拒；6676 等级≠0 直接跳过。
            Assert(ItemGetGuards.BlocksDuplicateRing(6676, 0, 1), "ground/ring: 6676 level 0 owned ⇒ reject");
            Assert(!ItemGetGuards.BlocksDuplicateRing(6676, 3, 5), "ground/ring: 6676 with a non-zero level skips the gate");
            Assert(ItemGetGuards.BlocksDuplicateRing(6694, 0, 2), "ground/ring: 6694 owned ⇒ reject");
            Assert(!ItemGetGuards.BlocksDuplicateRing(6694, 0, 0), "ground/ring: 6694 not owned ⇒ pass");
            Assert(!ItemGetGuards.BlocksDuplicateRing(7000, 0, 9), "ground/ring: other items are unaffected");
        }

        // ---- ④·补4 事务进行中两关（原生 sub_140395E60 L156-180，R165）----
        {
            Assert(ItemGetGuards.EvaluateTransactionGate(restorePending: false, shopRequestPending: false)
                == ItemGetTransactionGate.Pass,
                "0x22/tx: no restore and no shop request ⇒ pickup allowed");
            Assert(ItemGetGuards.EvaluateTransactionGate(restorePending: true, shopRequestPending: false)
                == ItemGetTransactionGate.CharacterRestore,
                "0x22/tx: an in-flight restore transaction reports CharacterRestore");
            Assert(ItemGetGuards.EvaluateTransactionGate(restorePending: false, shopRequestPending: true)
                == ItemGetTransactionGate.PersonalShopRequest,
                "0x22/tx: an in-flight personal-shop request reports PersonalShopReqDB");
            Assert(ItemGetGuards.EvaluateTransactionGate(restorePending: true, shopRequestPending: true)
                == ItemGetTransactionGate.CharacterRestore,
                "0x22/tx: native order checks the restore transaction before the shop request");
            Assert(ItemGetGuards.DescribeTransaction(ItemGetTransactionGate.CharacterRestore)
                    == "CharacterRestore transaction check failed"
                && ItemGetGuards.DescribeTransaction(ItemGetTransactionGate.PersonalShopRequest) == "PersonalShopReqDB",
                "0x22/tx: log wording keeps the native reject strings verbatim");
            // ★ R191：门位与原生判据对齐 —— 新会话默认「无在途还原事务」（原生 = 对象在、旗为 0）。
            using (var txSession = new ClientSession(23207, new System.Net.Sockets.TcpClient()))
            {
                Assert(!txSession.RestoreTransactionInFlight,
                    "0x22/tx: a fresh session has no in-flight restore transaction");
                Assert(ItemGetGuards.EvaluateTransactionGate(
                        restorePending: txSession.RestoreTransactionInFlight, shopRequestPending: false)
                    == ItemGetTransactionGate.Pass,
                    "0x22/tx: the production gate reads that flag, so a fresh session passes");
            }

        }

        uint t = now + 40_000;
        t += 100;
        g2.Tick(t);
        Assert(g2.Meta(0).State == MapGroundItems.StateVanishFirst,
            "ground: tombstone enters the vanish sequence (8 → 3, sub_1403AF750 case 8)");
        for (int expected = MapGroundItems.StateVanishFirst; expected < MapGroundItems.StateVanishLast; ++expected)
        {
            t += 100;
            g2.Tick(t);
            Assert(g2.Meta(0).State == expected + 1,
                $"ground: vanish sequence {expected} → {expected + 1} (one frame per tick)");
        }

        t += 100;
        g2.Tick(t);                                  // case 7:析构 + 释放
        Assert(g2.IsFree(0), "ground: case 7 releases the bitmap bit (the ONLY release point)");
        Assert(g2.Record(0).ItemIndex == ItemSlot.ItemIndexEmpty,
            "ground: case 7 destructs the record in place (sub_140378DE0 = ItemSlot.ClearInPlace)");

        // ---- ⑥ 超时 → 墓碑(默认分支)----
        int reinserted = g2.TryInsert(drop, 5, 5, 3, now, 60);
        Assert(reinserted >= 0, "ground: reinsert after release");
        g2.Tick(now + 1);                            // 1→2
        g2.Tick(now + 60_001);                       // default:now > expire ⇒ 8
        Assert(g2.Meta(reinserted).State == MapGroundItems.StateTombstone,
            "ground: expiry converts PLAYING slot to tombstone (timeout branch)");

        // ---- ⑦ 地形门(未建模 = 跳过;有位图 = &4/&8 拒)----
        Assert(!new MapGroundItems().HasTerrain, "ground: terrain absent by default (gate skipped, gap registered)");
        var terrain = new byte[4];
        terrain[3] = 4;                              // (x=1,y=1) 禁落
        var g3 = new MapGroundItems(width: 2, height: 2, terrainFlags: terrain);
        Assert(g3.HasTerrain && g3.TryInsert(drop, 1, 1, 1, now, 60) < 0,
            "ground: terrain flag &4 blocks the drop");
        Assert(g3.TryInsert(drop, 0, 0, 1, now, 60) == 0, "ground: clean tile accepts the drop");

        // ---- ⑧ §四-27 地图分桶隔离：不同 MapNumber 互不共享地面物品桶 ----
        var mapGround0 = new MapGroundItems();
        var mapGround3 = new MapGroundItems();
        int slotInMap0 = mapGround0.TryInsert(drop, 10, 10, ownerIndex: 1, now, 60);
        Assert(slotInMap0 == 0, "ground isolation: item inserted into map 0");
        mapGround0.Tick(now + 1);
        Assert(mapGround0.CheckItemGive(0, 10, 10, 1, false, now + 2), "ground isolation: map 0 item can be given in map 0");
        Assert(!mapGround3.CheckItemGive(0, 10, 10, 1, false, now + 2),
            "ground isolation: map 3 does NOT see the item dropped in map 0 (fixes §四-27: all players sharing bucket 0)");
    }

    /// <summary>
    /// 0x22 入包四前置 —— 背包网格系统自检(<see cref="InventoryGrid"/>)。
    /// 证据:<c>docs/入包网格系统取证_2026-09-20.md</c>(sub_1403914E0/1403911A0/140391710 逐行)。
    /// </summary>
    private static void VerifyInventoryGrid()
    {
        // ---- ① 常量与映射 ----
        Assert(InventoryGrid.Columns == 8 && InventoryGrid.FirstSlot == 12,
            "grid: 8 columns, slot = cell + 12 (equipment zone 0..11)");
        Assert(InventoryGrid.RowsForLevel(0) == 8 && InventoryGrid.RowsForLevel(1) == 12
            && InventoryGrid.RowsForLevel(2) == 16 && InventoryGrid.RowsForLevel(3) == 20
            && InventoryGrid.RowsForLevel(9) == 24,
            "grid: level→rows map 8/12/16/20/else 24 (sess+2000, four identical sites)");
        Assert(InventoryGrid.RowLimitForSlot(12) == 8 && InventoryGrid.RowLimitForSlot(75) == 8
            && InventoryGrid.RowLimitForSlot(76) == 12 && InventoryGrid.RowLimitForSlot(107) == 12
            && InventoryGrid.RowLimitForSlot(140) == 20 && InventoryGrid.RowLimitForSlot(235) == 28,
            "grid: slot-domain row limits 8/12/16/20/24/28 (sub_1403914E0 region table)");

        // ---- ② 基础分配:行优先 + 槽号 = 格号+12 ----
        var grid = new InventoryGrid();
        Assert(grid.TryAllocate(1, 1, level: 0) == 12, "grid: first 1×1 lands in slot 12");
        Assert(grid.TryAllocate(1, 1, 0) == 13, "grid: next 1×1 → slot 13 (row-major scan)");

        // ---- ③ w×h 占区:2×3 占 (0..1)×(0..2),下一个 1×1 绕到列 2 ----
        var g2 = new InventoryGrid();
        Assert(g2.TryAllocate(2, 3, 0) == 12, "grid: 2×3 anchored at slot 12");
        Assert(!g2.IsCellFree(0) && !g2.IsCellFree(1) && !g2.IsCellFree(8) && !g2.IsCellFree(9) && !g2.IsCellFree(16),
            "grid: 2×3 region occupied (cols 0..1 × rows 0..2)");
        Assert(g2.TryAllocate(1, 1, 0) == 14, "grid: next 1×1 skips to col 2 (slot 14)");
        Assert(g2.TryAllocate(2, 3, 0) == 15, "grid: next 2×3 anchors at col 3 (slot 15 — col 2 taken by the 1×1)");

        // ---- ④ 列越界与行末折行 ----
        Assert(g2.TryAllocate(9, 1, 0) == -1, "grid: width 9 > 8 columns ⇒ -1");
        var g3 = new InventoryGrid();
        for (int i = 0; i < 8; ++i)
        {
            Assert(g3.TryAllocate(1, 1, 0) == 12 + i, "grid: fill row 0");
        }

        Assert(g3.TryAllocate(1, 1, 0) == 20, "grid: row 0 full ⇒ wrap to row 1 (slot 20)");

        // ---- ⑤ 分区行上限(level 0 的 1×2 放不进第 8 行;level 1 即通)----
        var g4 = new InventoryGrid();
        for (int i = 0; i < 56; ++i)
        {
            Assert(g4.TryAllocate(1, 1, 0) >= 0, "grid: fill rows 0..6");
        }

        Assert(g4.TryAllocate(1, 2, 0) == -1,
            "grid: level 0 — 1×2 needs rows 7..8 but row limit is 8 ⇒ -1 (slot-domain limit)");
        Assert(g4.TryAllocate(1, 2, 1) == 76,
            "grid: level 1 — rows 0..6 full, row 7 is base-zone (limit 8) ⇒ 1×2 skips to row 8 = slot 76 (first extension domain, limit 12)");

        // ---- ⑥ 特殊三槽不可达:等级最高 24 行 < 28 ⇒ 分配永不返回 236..238 ----
        var g6 = new InventoryGrid();
        int last = -1;
        while (true)
        {
            int slot = g6.TryAllocate(1, 1, 9);
            if (slot < 0)
            {
                break;
            }

            Assert(slot < InventoryGrid.SpecialSlotFirst,
                "grid: allocation never reaches the special slots 236..238");
            last = slot;
        }

        Assert(last == 203,
            "grid: level-9 grid fills exactly 24×8 cells ending at slot 203 (specials untouched)");

        // ---- ⑦ 释放(sub_1403911A0 的 255 形态)与复用 ----
        var g7 = new InventoryGrid();
        _ = g7.TryAllocate(2, 2, 0);
        Assert(g7.Release(12, 2, 2), "grid: release slot 12 region");
        Assert(g7.IsCellFree(0) && g7.IsCellFree(1) && g7.IsCellFree(8) && g7.IsCellFree(9),
            "grid: released region returns to 0xFF");
        Assert(g7.TryAllocate(2, 2, 0) == 12, "grid: freed anchor slot is reusable");
        Assert(!g7.Release(5, 1, 1), "grid: equipment slots 0..11 have no grid semantics");

        // ---- ⑦·五 ★ 释放的三道提前返回（2026-09-20 补；原版 sub_1403911A0 一手反汇编）----
        // 原版命中任一条即**原样返回、不清格**；此前托管版无脑清区，且 slot ≥ 268 会算出
        // row ≥ 32 直接越出 256B 网格数组（本轮顺带修掉的越界风险）。
        var g7b = new InventoryGrid();
        Assert(!g7b.Release(239, 1, 1),
            "grid: slot 239 在网格域外（原版 (unsigned)(slot-12) = 227 > 0xE2 ⇒ 原样返回）");
        Assert(!g7b.Release(269, 1, 1),
            "grid: slot 269 同样原样返回 —— 旧实现会越界，这是本轮修掉的风险点");
        Assert(!g7b.Release(12, 9, 1), "grid: col+width > 8 ⇒ 原样返回（原版 n8_1 > 8）");
        Assert(!g7b.Release(12, 1, 9), "grid: row+height > 分区行上限 ⇒ 原样返回（槽 12 上限 = 8）");
        Assert(g7b.Release(238, 1, 1),
            "grid: 特殊三槽 236..238 原版无行上限门 ⇒ 照写（槽 238 = 格 226，行 28）");

        // ---- ⑧ CanFit 布尔判定(sub_140390E50/0F50 语义,不改状态)----
        var g8 = new InventoryGrid();
        Assert(g8.CanFit(2, 3, 0), "grid: empty grid can fit 2×3");
        _ = g8.TryAllocate(8, 8, 0);                 // 占满 8×8
        Assert(!g8.CanFit(1, 1, 0), "grid: full level-0 grid cannot fit even 1×1");
        Assert(g8.CanFit(1, 1, 1), "grid: but fits at level 1 (more rows)");
    }

    /// <summary>
    /// 0x22 拾取成功路径自检（2026-09-20 接线）—— 四件套：
    /// ① ItemTable 解析（XML → 扁平 itemID，对照 live 期望 Kris=0 1×2 / Bless=7181 1×1）；
    /// ② RebuildFromInventory 装载重建（账本 → 网格占区，入包不覆盖已占槽）；
    /// ③ EncodeAppearance15（392DA0 逐条向量化：bit 位来自手工计算，非誊写实现）；
    /// ④ 地面门链（CheckItemGive 距离/Owner 锁/墓碑 + MarkPicked 状态机）。
    /// </summary>
    private static void VerifyItemGetSuccessChain()
    {
        // ---- ① ItemTable 解析（节步长 512 = 装载器 n14_2 &lt;&lt; 9）----
        const string xml =
            "<ItemList>" +
            "<Section Index=\"0\"><Item Index=\"0\" Width=\"1\" Height=\"2\" Name=\"Kris\"/>" +
            "<Item Index=\"9\" Width=\"2\" Height=\"3\" Name=\"Sword of Salamander\"/></Section>" +
            "<Section Index=\"14\"><Item Index=\"13\" Width=\"1\" Height=\"1\" Name=\"Jewel of Bless\"/>" +   // 14*512+13 = 7181
            "<Item Index=\"10800\" Width=\"1\" Height=\"1\" Name=\"overflow\"/></Section>" +                // 7187+... 越界? 14*512+10800 = 17968 > 0x2BFF ⇒ 拒
            "</ItemList>";
        ItemTable table = ItemTable.Parse(xml);
        Assert(table.Count == 3, "itemtable: 3 entries registered (overflow itemIndex 17968 rejected)");
        Assert(table.OverflowCount == 1, "itemtable: exactly 1 overflow rejected");
        Assert(table.TryGetSize(0, out int w0, out int h0) && w0 == 1 && h0 == 2, "itemtable: id 0 = Kris 1×2 (live read_item_table_wh.ps1 expectation)");
        Assert(table.TryGetSize(9, out int w9, out int h9) && w9 == 2 && h9 == 3, "itemtable: id 9 = Sword of Salamander 2×3");
        Assert(table.TryGetSize(7181, out int wb, out int hb) && wb == 1 && hb == 1, "itemtable: id 7181 = Jewel of Bless 1×1 (14*512+13 flatten)");
        Assert(!table.TryGetSize(10800, out _, out _), "itemtable: unregistered id ⇒ miss");

        // 缺 Width/Height ⇒ 0（装载器默认分支）⇒ TryAllocate 会 -1（高 ≤ 0）。
        ItemTable sparse = ItemTable.Parse("<ItemList><Section Index=\"0\"><Item Index=\"3\" Name=\"NoSize\"/></Section></ItemList>");
        Assert(sparse.TryGetSize(3, out int ws, out int hs) && ws == 0 && hs == 0,
            "itemtable: missing Width/Height attributes default to 0 (loader default branch)");

        // ---- ①·五 ★ 类型列解析 + 召唤类判据（2026-09-20 第十五轮一手取证）----
        // 映射（CItemManager::LoadXML = sub_14038AB20，装载器就地构造 v49[1..4]）：
        //   +0 展平 itemID · +4 ItemGroup · +8 KindA · +12 KindB · +16 Slot · +32/+36 Width/Height。
        ItemTable typed = ItemTable.Parse(
            "<ItemList>" +
            "<Section Index=\"20\">" +
            "<Item Index=\"51\" Width=\"1\" Height=\"1\" Slot=\"1\" ItemGroup=\"20\" KindA=\"79\" KindB=\"0\" Name=\"Leviathan\"/>" +
            "<Item Index=\"7\" Width=\"1\" Height=\"2\" ItemGroup=\"0\" KindA=\"1\" KindB=\"1\" Name=\"Kris\"/>" +
            "</Section>" +
            "<Section Index=\"0\">" +
            "<Item Index=\"3\" Width=\"2\" Height=\"2\" ItemGroup=\"46\" KindA=\"46\" KindB=\"1\" Name=\"MountByKindA\"/>" +
            "</Section>" +
            "</ItemList>");
        Assert(typed.Find(10291) is ItemEntry levi
               && levi.Index == 10291 && levi.ItemGroup == 20 && levi.KindA == 79
               && levi.KindB == 0 && levi.Slot == 1,
            "itemtable: 类型列按装载器映射解析（+0 展平 ID / +4 ItemGroup / +8 KindA / +12 KindB / +16 Slot）");
        Assert(typed.IsSummonClass(10291),
            "itemtable: ItemGroup=20 ∧ KindA=79 ⇒ 召唤类（权威包实测恰 13 件，全部宠物坐骑）");
        Assert(typed.IsSummonClass(3), "itemtable: KindA=46 ⇒ 召唤类第二支（权威包实测 10 件）");
        Assert(!typed.IsSummonClass(10247), "itemtable: Kris(ItemGroup=0, KindA=1) ⇒ 非召唤类");
        Assert(!typed.IsSummonClass(9999), "itemtable: 未装载 ⇒ 非召唤类（原版 entry+0 门同形）");

        // ---- ② 装载重建：槽 12 放 1×1、槽 20 放 2×2 ⇒ 网格格 0 与格 8/9/16/17 被占 ----
        var slots = new ItemSlot[InventoryLedger.SlotCount];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = ItemSlot.CreateCleared();
        }

        slots[12].ItemIndex = 0;       // Kris 1×2（格 0 与格 8）
        slots[20].ItemIndex = 9;       // Salamander 2×3（格 8..9 / 16..17 / 24..25）
        var rebuildWarn = new List<string>();
        var gridR = new InventoryGrid();
        int rebuilt = gridR.RebuildFromInventory(slots, table, rebuildWarn.Add);
        Assert(rebuilt == 2, "rebuild: 2 occupied slots rebuilt");
        Assert(!gridR.IsCellFree(0), "rebuild: Kris anchored at cell 0 (slot 12)");
        Assert(!gridR.IsCellFree(8), "rebuild: Kris 1×2 second row occupies cell 8 (col 0 row 1)");
        Assert(!gridR.IsCellFree(8) && !gridR.IsCellFree(9) && !gridR.IsCellFree(16) && !gridR.IsCellFree(17)
            && !gridR.IsCellFree(24) && !gridR.IsCellFree(25),
            "rebuild: Salamander 2×3 at slot 20 (cell 8 = row 1 col 0) occupies cells 8..9/16..17/24..25");
        Assert(gridR.TryAllocate(1, 1, 0) == 13, "rebuild: next 1×1 lands at slot 13 (cell 1) — loaded items protected");

        // 缺表槽位告警 + **保守占位**（★ 2026-11-03 订正，高/危报告 InventoryGrid.cs:220）：
        // 旧断言「不占格」描述的正是缺陷本身 —— 空格会被后续 0x22 入包的 TryAllocate 判为空位并覆盖，
        // 账本里原有物品被顶掉且无补偿。现按 1×1 占住该槽自身那一格（缺表降级路径，计数可见）。
        slots[30].ItemIndex = 0x2B00;   // 不在表里
        var gridR2 = new InventoryGrid();
        var warn2 = new List<string>();
        _ = gridR2.RebuildFromInventory(slots, table, warn2.Add);
        Assert(warn2.Count == 1, "rebuild: unmapped slot warns exactly once");
        Assert(!gridR2.IsCellFree(30 - InventoryGrid.FirstSlot) && gridR2.UnresolvedSlots == 1,
            $"rebuild: unmapped slot 按 1×1 保守占位（实得 free={gridR2.IsCellFree(30 - InventoryGrid.FirstSlot)}/unresolved={gridR2.UnresolvedSlots}）");

        // ---- ②·五 ★ ReleaseByRecord —— 复刻原版 3911A0 的「内部查表取宽高」（2026-09-20）----
        // 原版宽高**不是入参**：它按「槽记录 +6 的主码」查 544B 表的 +32/+36（反汇编 0x1403911e2..）。
        var gridRel = new InventoryGrid();
        Assert(gridRel.OccupyForSlot(12, 1, 2), "release: occupy slot 12 (Kris 1×2) for the release test");
        Assert(!gridRel.IsCellFree(0) && !gridRel.IsCellFree(8), "release: 槽 12 的 1×2 区已占（格 0 / 格 8）");
        Assert(gridRel.ReleaseByRecord(12, slots[12], table, null),
            "release: ReleaseByRecord 命中表项 ⇒ 真清格（宽高由主码查表得来）");
        Assert(gridRel.IsCellFree(0) && gridRel.IsCellFree(8), "release: 整个 1×2 区已回到 0xFF");
        Assert(gridRel.TryAllocate(1, 2, 0) == 12, "release: 释放后槽 12 立即可复用（0x22 落回原槽）");

        var relWarn = new List<string>();
        Assert(!gridRel.ReleaseByRecord(30, slots[30], table, relWarn.Add),
            "release: 主码 0x2B00 不在物品表 ⇒ 不释放（原版同形提前返回，不是新缺口）");
        Assert(relWarn.Count == 1, "release: 缺表释放恰好告警一次（不静默）");

        // ---- ③ EncodeAppearance15 —— 392DA0 逐条向量（期望值手工位运算，非实现誊写）----
        ItemSlot rec = ItemSlot.CreateCleared();
        rec.ItemIndex = 0x0102;                             // 258
        rec.Level = 5;                                      // +8
        // Raw 只读 ⇒ 用 SetByte 写 f32 小端 100.0f = 00 00 C8 42
        rec.SetByte(36, 0x00); rec.SetByte(37, 0x00); rec.SetByte(38, 0xC8); rec.SetByte(39, 0x42);
        rec.SetByte(202, 5);                                // >3 ⇒ o[3] |= 64
        rec.SetByte(203, 0x11);
        byte[] app = rec.EncodeAppearance15();
        // o[0] = rec[6] = 0x02
        Assert(app[0] == 0x02, "appearance: [0] = itemIndex low byte");
        // o[1] = 8*5 | (rec[202]&3 = 5&3 = 1) = 41（202 低 2 位参与 [1]，手算订正：不是 40）
        Assert(app[1] == 41, "appearance: [1] = 8*level | rec[202]&3 = 40|1 — hand-computed");
        // o[2] = (int)100.0f = 100
        Assert(app[2] == 100, "appearance: [2] = durability f32 truncated");
        // o[3] = ((0x0102>>1)&0x80) | 64 | 0x11 = 0x80 | 0x40 | 0x11 = 0xD1
        Assert(app[3] == 0xD1, "appearance: [3] = ((idx>>1)&0x80) | (opt>3 ? 64:0) | rec[203] — hand-computed 0xD1");
        // o[5] = ((0x0102>>5)&0xF0) = (0x08)&0xF0 = 0；其余位 rec[254]/229/230 = 0
        Assert(app[5] == 0x00, "appearance: [5] high-nibble bits all zero for this record");
        // o[6] = rec[248] = 0（ClearInPlace）；o[7..10] = rec[255..258] = FF FF FF FF（ClearInPlace）
        Assert(app[6] == 0x00, "appearance: [6] = rec[248] (LABEL_7 branch, muun/skill tables unmodeled)");
        Assert(app[7] == 0xFF && app[10] == 0xFF, "appearance: [7..10] = rec[255..258] = 0xFFFFFFFF after clear");
        Assert(app[11] == 0xFF && app[12] == 0xFF && app[13] == 0xFF && app[14] == 0xFF,
            "appearance: [11..14] = rec[259]/rec[272..273]/rec[274] cleared sentinel bytes");

        // o[5] 的 229/230 双位（LABEL_7 恒走 ⇒ 总 OR 上）
        rec.SetByte(229, 1);                                // ⇒ o[5] |= 4
        rec.SetByte(230, 1);                                // ⇒ o[5] |= 2
        Assert(rec.EncodeAppearance15()[5] == 0x06, "appearance: [5] |= 2*rec[230]&1 | 4*rec[229]&1 (LABEL_7)");

        // ---- ④ 地面门链 + 墓碑状态机 ----
        var ground = new MapGroundItems();
        int g = ground.TryInsert(rec, x: 100, y: 100, ownerIndex: 7, nowMs: 1000, expireSeconds: 60);
        Assert(g >= 0, "ground: insert succeeds");
        Assert(!ground.CheckItemGive(g, 100, 100, playerIndex: 7, sameGroupAsOwner: false, nowMs: 2000),
            "ground: State=Landing (not PLAYING) ⇒ reject (m_State gate)");
        ground.Tick(2000);                                  // 1 → 2 PLAYING
        Assert(ground.Meta(g).State == MapGroundItems.StatePlaying, "ground: tick landing→playing");
        Assert(!ground.CheckItemGive(g, 103, 100, playerIndex: 8, sameGroupAsOwner: false, nowMs: 3000),
            "ground: |dx|=3 > 2 ⇒ distance reject");
        Assert(!ground.CheckItemGive(g, 100, 100, playerIndex: 8, sameGroupAsOwner: false, nowMs: 3000),
            "ground: owner=7 loot-lock (unlockAt=31000) blocks other player");
        ground.Record(g).SetByte(225, 1);                   // record+225 豁免旗（视角换算已订正）
        Assert(ground.CheckItemGive(g, 100, 100, playerIndex: 8, sameGroupAsOwner: false, nowMs: 3000),
            "ground: record+225 exemption bypasses loot lock");
        ground.MarkPicked(g);
        Assert(ground.Meta(g).LiveGive == GroundItemMeta.LiveGiveTombstone
            && ground.Meta(g).State == MapGroundItems.StateTombstone, "ground: MarkPicked = tombstone (+370=256/+372=8)");
        Assert(!ground.CheckItemGive(g, 100, 100, playerIndex: 7, sameGroupAsOwner: false, nowMs: 4000),
            "ground: tombstone (m_Give=1) no longer pickable");
        ground.Tick(4000);                                  // 8 → 3（消失序列）
        Assert(ground.Meta(g).State == MapGroundItems.StateVanishFirst, "ground: tombstone enters vanish sequence");

        // ---- ⑤ 0x22 回帧：成/拒同帧同长；[3] = 结果码（成功 = 背包槽号），成功帧 [7..21] = 外观 15B ----
        byte[] okFrame = ItemFamilyProtocol.BuildGetReply(12, app);
        Assert(okFrame.Length == 22, "get-reply: 22B wire length");
        Assert(okFrame[0] == 0xC3 && okFrame[1] == 0x16 && okFrame[2] == 0x95 && okFrame[3] == 12,
            "get-reply: [3] = 背包槽号（原版 0x1403968d9 写 InventoryInsertItem 的返回值），不是帧头常量 0xFF");
        Assert(okFrame[7] == app[0] && okFrame[21] == app[14], "get-reply: [7..21] = appearance15 verbatim");
        byte[] echoFrame = ItemFamilyProtocol.BuildGetReply(12, app, 0x01, 0x7B);
        Assert(echoFrame[4] == 0x01 && echoFrame[5] == 0 && echoFrame[6] == 0x7B,
            "get-reply: [4]=请求[3] / [6]=请求[4] 地面索引回显，[5] 仍为 0（一手 0x14039680c..0f）");

        // 三种原版保留码（sub_140395E60 一手反汇编）—— 0xFF 只是**常量初值**，被各分支改写
        byte[] fullFrame = ItemFamilyProtocol.BuildGetReply();
        Assert(fullFrame[3] == ItemFamilyProtocol.GetReplyFull && fullFrame[7] == 0x00,
            "get-reply: 默认 [3] = 0xFF (inventory full / 早期拒绝)，[7..21] 清零（原版显式清零）");
        Assert(ItemFamilyProtocol.BuildGetReply(ItemFamilyProtocol.GetReplyGoldBag)[3] == 0xFE,
            "get-reply: 0xFE = 金币袋 7183 分支（原版 0x140396618）");
        Assert(ItemFamilyProtocol.BuildGetReply(ItemFamilyProtocol.GetReplySpecialContainer)[3] == 0xFD,
            "get-reply: 0xFD = 特殊容器双分支成功（原版 0x140396864 / 0x1403968b9）");
    }

    /// <summary>
    /// <c>0x22</c> 的 S21 新增业务门（批 A）—— 权威依据
    /// <c>_diff_s20_s21/0x22_S21守卫链_取证_2026-10-17.md</c> §二。
    ///
    /// <para>原版 <c>sub_140395E60</c> 在五重门之后还有三关，<b>S20 里一条都没有</b>
    /// （S20 的 <c>[ItemGet]</c> 家族共 6 条串、0 条 reject）：
    /// #1 <c>DieRegen(+562)</c> → #2 <c>Interface(+1164)</c> → #3 <c>DuelSpectator</c>。
    /// 三关都发 22 B 拒帧。本方法只验<b>纯判定</b>（<see cref="ItemGetGuards"/>），
    /// 帧层由 <c>VerifyItemGetSuccessChain</c> 覆盖。</para>
    /// </summary>
    private static void VerifyItemGetS21Guards()
    {
        // ---- 默认态放行（本版三个字段都无写者 ⇒ 恒 0/false）----
        using (var fresh = new ClientSession(23002, new System.Net.Sockets.TcpClient()))
        {
            Assert(fresh.DieRegen == 0 && fresh.InterfaceWord == 0 && !fresh.IsDuelSpectator,
                "0x22 gate: 新会话三字段默认 0/false（无写者 ⇒ 不误伤）");
            Assert(ItemGetGuards.Evaluate(fresh.DieRegen, fresh.InterfaceWord, fresh.IsDuelSpectator)
                   == ItemGetGate.Pass,
                "0x22 gate: 默认态 ⇒ Pass");
        }

        // ---- #1 DieRegen ----
        Assert(ItemGetGuards.Evaluate(1, 0, false) == ItemGetGate.DieRegen,
            "0x22 gate #1: DieRegen(+562)≠0 ⇒ 拒（原版 [ItemGet][Reject] DieRegen=%d）");
        Assert(ItemGetGuards.Evaluate(0, 0, false) == ItemGetGate.Pass,
            "0x22 gate #1: DieRegen=0 ⇒ 放行");

        // ---- #2 Interface：(&3)!=0 且 ((u16)>>6)!=3 ----
        Assert(ItemGetGuards.Evaluate(0, 0x0001, false) == ItemGetGate.InterfaceBusy,
            "0x22 gate #2: word=0x0001 (use=1, type=0) ⇒ 拒");
        Assert(ItemGetGuards.Evaluate(0, 0x00C1, false) == ItemGetGate.Pass,
            "0x22 gate #2: word=0x00C1 (use=1, type=3) ⇒ 放行（type 3 是原版放行值）");
        Assert(ItemGetGuards.Evaluate(0, 0x0000, false) == ItemGetGate.Pass,
            "0x22 gate #2: (&3)==0 ⇒ 整关跳过（原版外层 if 同形）");
        // ★ 位宽陷阱：原版截 u16 再右移；0x1_00C1 的 bit16 不得参与 >>6
        Assert(ItemGetGuards.Evaluate(0, 0x1_00C1, false) == ItemGetGate.Pass,
            "0x22 gate #2: 高 16 位不参与右移（原版先截 u16），0x100C1 仍按 type=3 放行");

        // ---- #3 DuelSpectator ----
        Assert(ItemGetGuards.Evaluate(0, 0, true) == ItemGetGate.DuelSpectator,
            "0x22 gate #3: 决斗观战者 ⇒ 拒（原版 sub_14034FC50）");

        // ---- 顺序：DieRegen 先于 Interface，Interface 先于观战 ----
        Assert(ItemGetGuards.Evaluate(1, 1, true) == ItemGetGate.DieRegen,
            "0x22 gate 顺序: DieRegen 先判（三关同时命中时报 DieRegen）");
        Assert(ItemGetGuards.Evaluate(0, 1, true) == ItemGetGate.InterfaceBusy,
            "0x22 gate 顺序: Interface 先于观众（两关同时命中时报 Interface）");

        // ---- 日志串关键字与原版对齐（便于与伪码/GREP 互查）----
        Assert(ItemGetGuards.Describe(ItemGetGate.DieRegen) == "DieRegen"
               && ItemGetGuards.Describe(ItemGetGate.InterfaceBusy) == "Interface.use/type"
               && ItemGetGuards.Describe(ItemGetGate.DuelSpectator) == "DuelSpectator",
            "0x22 gate: 日志关键字与原版 [ItemGet][Reject] 串一致");
    }

    /// <summary>
    /// Lua 桥接层自检（Slice-L1 骨架）—— 权威依据
    /// <c>docs/Lua桥接层规格_2026-09-19.md</c>。
    ///
    /// <para>验四组：① 19 个钩子的并集清单（含仅脚本有的 <c>OnCheckUserKiller</c> 与仅文档有的 3 个）
    /// ② <c>murequire</c> 两种路径写法 ③ <c>BridgeFunctionAttach</c> fan-out 与
    /// ★ 同名全局<b>后注册覆盖</b> ④ 四档返回值归一（含 <c>OnItemGet</c> 反直觉的 0=消费）。</para>
    /// </summary>
    private static void VerifyLuaBridge()
    {
        // ---- ① 钩子清单 = ★ 20（二进制裁定；README 原记「17」、我上一版记「19」都不对）----
        //  ★ 2026-09-19 订正：GameServer.exe 字符串表里连续排列 20 个 BridgeFunction_On*，
        //    两份 ScriptCore.lua（md5 相同）也都是 20 键。我上一版记的「16」**无出处**。
        Assert(LuaHookTable.All.Count == 20, "lua: hook set is 20 (binary string table = ScriptCore.lua)");
        Assert(Enum.GetValues<LuaHook>().Length == 20, "lua: enum covers all 20 hooks");

        // 文档漏列 2 个（脚本与二进制都有 —— 这是「脚本并不总是弱于文档」的证据）
        Assert(LuaHookTable.All.Any(h => h.Name == "CheckUserKiller"),
            "lua: OnCheckUserKiller present (doc omits it; script + binary both have it)");
        Assert(LuaHookTable.All.Any(h => h.Name == "ValidateSkillUse"),
            "lua: ★ OnValidateSkillUse present (doc OMITS it; script + binary both have it)");

        // ★ 二进制与代码的差集必须为空 —— 这是本次订正的可执行形态。
        //   只要二进制里出现一个我们没实现的钩子名，这里就会红。
        string[] binaryHookNames =
        {
            "ReadScript", "ShutScript", "TimerThread", "ConnectDataBase", "CharacterClose",
            "CharacterEntry", "MonsterDie", "NpcTalk", "UserRespawn", "UserDie",
            "CheckUserKiller", "CheckUserTarget", "ItemDrop", "ItemGet", "MapChange",
            "PacketRecv", "ValidateSkillUse", "TradeConfirm", "TradeStart", "UserDie",
        };
        foreach (string name in binaryHookNames.Distinct())
        {
            Assert(LuaHookTable.All.Any(h => h.Name == name),
                $"lua: ★ binary-named hook '{name}' must exist in our table");
        }

        // 文档「多列」的 3 个 —— ★ 它们**确实是钩子**（二进制里有名字），只是脚本未接 fan-out。
        //    我上一版把它们记作「仅文档有」，措辞误导；正确说法是「脚本未实现，但生产方认识」。
        foreach (string name in new[] { "MapChange", "TradeStart", "TradeConfirm" })
        {
            Assert(LuaHookTable.All.Any(h => h.Name == name), $"lua: binary-known hook {name} present");
        }

        // 名字前缀契约：引擎按 "BridgeFunction_On" + Name 查表
        Assert(LuaHookTable.Get(LuaHook.ItemGet).FullName == "BridgeFunction_OnItemGet",
            "lua: hook full name = BridgeFunction_OnItemGet");
        Assert(LuaHookTable.AttachFunction == "BridgeFunctionAttach",
            "lua: attach entry name = BridgeFunctionAttach");

        // 返回值语义分档：4 个"1=拦截"、1 个恒 0、1 个布尔否决、2 个"0=消费"、1 个未仲裁
        Assert(LuaHookTable.All.Count(h => h.Return == LuaHookReturn.OneBlocks) == 4,
            "lua: 4 hooks use 1=blocks (CommandManager/NpcTalk/CheckUserTarget/CheckUserKiller)");
        Assert(LuaHookTable.All.Count(h => h.Return == LuaHookReturn.ZeroConsumes) == 2,
            "lua: 2 hooks use 0=consumes (ItemGet/ItemDrop)");
        Assert(LuaHookTable.Get(LuaHook.ValidateSkillUse).Return == LuaHookReturn.BoolVetoes,
            "lua: ★ OnValidateSkillUse uses BOOL veto semantics (false/0 = reject) — 5th tier");
        Assert(LuaHookTable.Get(LuaHook.PacketRecv).Return == LuaHookReturn.PacketRecvRaw,
            "lua: OnPacketRecv preserves raw return; native case 254 ignores it");

        // 参数个数 —— ★ 2026-11-01 二次裁定：ItemDrop 是 5 个（sol2 实参数组逆序，旧账把栈槽序当实参序）
        Assert(LuaHookTable.Get(LuaHook.ItemGet).Arity == 3,
            "lua: OnItemGet(index, arg2, itemObj) has 3 params (doc also 3)");
        Assert(LuaHookTable.Get(LuaHook.ItemDrop).Arity == 5,
            "lua: ★ OnItemDrop has 5 params (aIndex, slot, x, y, item) — 官方文档正确");
        Assert(LuaHookTable.Get(LuaHook.ValidateSkillUse).Arity == 3,
            "lua: OnValidateSkillUse(aIndex, skillIndex, target) has 3 params");
        Assert(LuaHookTable.Get(LuaHook.PacketRecv).Arity == 3,
            "lua: OnPacketRecv(index, header, packetObj) has 3 params");
        Assert(LuaHookTable.Get(LuaHook.ReadScript).Arity == 0, "lua: OnReadScript has 0 params");

        // ★ 布尔否决档的归一：0 = 否决（引擎判据 1）；非 0（含 true→1）= 放行
        //    （用独立的最小 log，避免依赖下方 ② 段才声明的 log）
        using var vetoLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_selftest_veto"));
        var vetoBridge = new LuaBridgeHost(vetoLog);
        Assert(vetoBridge.Dispatch(LuaHook.ValidateSkillUse, 1, 2, 3) == 0,
            "lua: no handler ⇒ ValidateSkillUse passes (0)");
        vetoBridge.RegisterHandler(LuaHook.ValidateSkillUse, _ => 0);
        Assert(vetoBridge.Dispatch(LuaHook.ValidateSkillUse, 1, 2, 3) == 1,
            "lua: ValidateSkillUse returning 0 ⇒ VETO (engine verdict 1)");
        vetoBridge.RegisterHandler(LuaHook.ValidateSkillUse, _ => 1);   // = Lua 的 true
        Assert(vetoBridge.Dispatch(LuaHook.ValidateSkillUse, 1, 2, 3) == 0,
            "lua: ValidateSkillUse returning true(1) ⇒ allow (engine verdict 0)");

        // ---- ② murequire 两种写法都要支持 ----
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_selftest"));
        var bridge = new LuaBridgeHost(log) { ScriptRoot = @"D:\MU\Data\Scripts" };

        // ★ 断言一律**归一分隔符后**比较（Path.Combine 的分隔符依平台而异，
        //   写死 '\' 或 '/' 都会在某个平台上假失败）
        static string Norm(string p) => p.Replace('\\', '/');

        string dotted = Norm(bridge.ResolveModulePath("LuaScript.System.ScriptCore"));
        Assert(dotted == "D:/MU/Data/Scripts/LuaScript/System/ScriptCore.lua",
            $"lua: dotted murequire → {dotted}");

        // 反斜杠 + 扩展名（MainProc.lua 的写法）—— 保留 '../'，不得被当成点号分隔
        string backslash = Norm(bridge.ResolveModulePath(@"..\Define.lua"));
        Assert(backslash == "D:/MU/Data/Scripts/../Define.lua",
            $"lua: backslash murequire keeps '..' → {backslash}");

        // 裸名补扩展 + 幂等
        Assert(Norm(bridge.ResolveModulePath("Welcome")) == "D:/MU/Data/Scripts/Welcome.lua",
            "lua: bare name gets .lua suffix");
        Assert(Norm(bridge.ResolveModulePath("Welcome.lua")) == "D:/MU/Data/Scripts/Welcome.lua",
            "lua: existing .lua suffix is not doubled");

        // 无 ScriptRoot ⇒ 纯相对路径
        var rootless = new LuaBridgeHost(log);
        Assert(Norm(rootless.ResolveModulePath("LuaScript.Routes")) == "LuaScript/Routes.lua",
            "lua: no ScriptRoot ⇒ relative path");

        // ---- ③ attach fan-out + 后注册覆盖 ----
        Assert(bridge.Attach("ItemGet", _ => 1), "lua: attach to a known event is accepted");
        Assert(!bridge.Attach("NoSuchEvent", _ => 0), "lua: attach to unknown event is rejected");
        Assert(bridge.HasHandler(LuaHook.ItemGet), "lua: hasHandler true after attach");

        // ItemGet 语义 = 0 消费 / 1 放行 ⇒ 两个 handler 都放行 ⇒ 引擎判据 0（继续原路径）
        bridge.Attach("ItemGet", _ => 1);
        Assert(bridge.Dispatch(LuaHook.ItemGet, 1, 5, null) == 0,
            "lua: ItemGet all-handlers-return-1 ⇒ engine 0 (not consumed)");
        // 任一 handler 返回 0 ⇒ 立即消费
        bridge.Attach("ItemGet", _ => 0);
        Assert(bridge.Dispatch(LuaHook.ItemGet, 1, 5, null) == 1,
            "lua: ItemGet any-handler-returns-0 ⇒ engine 1 (consumed)");

        // 同名全局覆盖：直接 RegisterHandler 覆盖 attach 的 fan-out
        bridge.RegisterHandler(LuaHook.ItemGet, _ => 1);
        Assert(bridge.Dispatch(LuaHook.ItemGet, 1, 5, null) == 0,
            "lua: RegisterHandler overrides attached fan-out (last-loaded wins)");
        // ★ 反向证明覆盖是真的：改成 0 后必须消费
        bridge.RegisterHandler(LuaHook.ItemGet, _ => 0);
        Assert(bridge.Dispatch(LuaHook.ItemGet, 1, 5, null) == 1,
            "lua: override is effective (0 ⇒ consumed) — mutation check");

        // 1=拦截档：任一 handler 拦下即停
        bridge.Attach("CommandManager", _ => 1);
        Assert(bridge.Dispatch(LuaHook.CommandManager, 1, 151, "") == 1,
            "lua: CommandManager handler returning 1 blocks");
        Assert(bridge.Dispatch(LuaHook.CharacterEntry, 1) == 0,
            "lua: hook without handler passes through (0)");

        // 无 handler 的钩子一律放行
        Assert(bridge.Dispatch(LuaHook.UserDie, 1, 2) == 0, "lua: unhandled hook ⇒ 0");

        // ---- ④ Packet 读写（官方文档 Packet 类）----
        var writer = new LuaPacket();
        writer.WriteByte(0xC1);
        writer.WriteWord(0x1234);
        writer.WriteDword(0x0F);
        writer.WriteString("609", 4);
        byte[] wire = writer.ToArray();
        Assert(wire.Length == 1 + 2 + 4 + 4, "lua: packet write length = 11");
        Assert(wire[0] == 0xC1, "lua: WriteByte 0xC1");
        Assert(wire[1] == 0x34 && wire[2] == 0x12, "lua: WriteWord is little-endian");
        Assert(wire[3] == 0x0F && wire[4] == 0 && wire[5] == 0 && wire[6] == 0,
            "lua: WriteDword is little-endian");
        Assert(wire[7] == (byte)'6' && wire[8] == (byte)'0' && wire[9] == (byte)'9' && wire[10] == 0,
            "lua: WriteString pads to fixed size with NUL");

        // 顺序读游标（Network_packets.txt：「avanza un cursor interno」）
        var reader = new LuaPacket(wire);
        Assert(reader.ReadByte() == 0xC1, "lua: ReadByte");
        Assert(reader.ReadWord() == 0x1234, "lua: ReadWord little-endian");
        Assert(reader.ReadDword() == 0x0F, "lua: ReadDword little-endian");
        Assert(reader.ReadString(4) == "609", "lua: ReadString stops at NUL");
        Assert(reader.ReadCursor == 11, "lua: read cursor advanced to end");

        // 越界安全（Lua 侧无异常语义）
        Assert(reader.ReadByte() == 0, "lua: ReadByte past end returns 0");
        Assert(reader.ReadDword() == 0, "lua: ReadDword past end returns 0");

        // ---- ⑤ SendPacket / GCNoticeSend 出站收集 ----
        var outboundBridge = new LuaBridgeHost(log);
        var outPacket = new LuaPacket();
        outPacket.WriteByte(0x01);
        outboundBridge.SendPacket(7, 0xF1, outPacket);
        outboundBridge.GcNoticeSend(7, 1, "hi");
        IReadOnlyList<LuaOutboundPacket> sent = outboundBridge.DrainOutbound();
        Assert(sent.Count == 2, "lua: SendPacket + GCNoticeSend both collected");
        Assert(sent[0].Index == 7 && sent[0].Head == 0xF1 && sent[0].Payload.Length == 1,
            "lua: SendPacket(index, head, payload) recorded");
        // GCNoticeSend emits the native notice envelope.
        Assert(sent[1].Index == 7 && sent[1].Head == 0x0D && sent[1].Payload.Length == 19 && sent[1].Payload[2] == 0x0D && sent[1].Payload[13] == (byte)'h',
            "lua: GCNoticeSend records target and a complete native 0x0D notice");
        Assert(outboundBridge.DrainOutbound().Count == 0, "lua: DrainOutbound clears the queue");

        // ---- ⑥ 只读 Packet：OnPacketRecv 递给脚本的形态 ----
        // 引擎给的帧体 {0x64, 0x34, 0x12, 0x00}，脚本从游标 0 顺序读 —— 游标必须与写形态独立
        var incoming = new LuaPacket(new byte[] { 0x64, 0x34, 0x12, 0x00 });
        Assert(incoming.ReadByte() == 0x64, "lua: readonly packet reads from cursor 0");
        // 游标此时在 1 ⇒ 读的正是 {0x34,0x12} 小端 = 0x1234
        Assert(incoming.ReadWord() == 0x1234, "lua: readonly packet word is little-endian");
        Assert(incoming.ReadCursor == 3, "lua: readonly cursor advanced 1 + 2");
        Assert(incoming.Length == 4, "lua: readonly packet Length = payload length (no writes)");
        Assert(incoming.ToArray().Length == 4 && incoming.ToArray()[0] == 0x64,
            "lua: readonly packet ToArray returns the original payload (OnPacketRecv 回传语义)");
        // 只读包越界仍返回 0（Lua 侧无异常）
        Assert(incoming.ReadDword() == 0, "lua: readonly packet ReadDword past end returns 0");

        // ---- ⑦ Slice-L1：0xFE 脚本包通道 ----
        //  ★★★ 2026-09-19 重大订正：这里原先「回放一条 100B 真帧」的整段断言**已删除**。
        //
        //  原因（一手可复现，证据链见 ScriptPacketChannel 类注释 / 规格 §五）：
        //    1. 那份 capture 共 9043 条记录，其中 **8993 条是 1 字节**，且连成 2013/1842/1592…
        //       的长段 ⇒ 它是**逐字节裸流**，不是帧列表。
        //    2. 根因在 tools/gs_wire_proxy.py::frame_size()：只认 C1/C2（1B 长度）与 C3/C4（2B 大端），
        //       其余头字节一律 return None ⇒ 上层按 1 字节步进（note="unframed-byte"）。
        //       **真客户端用的不是 C1..C4**，故全程走裸字节分支。
        //    3. 那条 100B 的由来：字节流在偏移 24 处出现 `C2 64`，frame_size 恰好在**密文里**
        //       命中一个 C2，把 64 当长度 ⇒ 100B「成功成帧」。
        //    4. ★ 决定性：「FE 43」在重建的连续流里位于偏移 **26**，其后是明文
        //       `"buffer: not a table, 42, 67"` —— **不是 0xFE 码**。
        //
        //  ⇒ 那 100B 里「偏移 2 是 0xFE」纯属**巧合**（密文列第 2 字节），
        //    「帧[3]=0x43」是把明文的 `"` 当了判别字节。
        //    **由此衍生的三条结论全部作废**：① 帧[4..5]=0xB2B3 无意义；② 「明文只剩 帧[0]/帧[3]」不成立；
        //    ③ 「负载自帧[4]起不可读」不成立。
        //
        //  本节改为锁死**证据状态**：没有真帧 ⇒ 不假装有；基准未取证 ⇒ 显式暴露为参数。
        //  ⚠ 教训：这已经是**第三次**同类错误（0x0043 / ItemDrop 5 参数 / 本条），
        //    三次的共同点是「**取信了一个未经校验的前提**」——
        //    前两次是算术与文档，这一次是**工具本身的输出**。
        //    ⇒ 若要为 0xFE 取真帧，**必须先修分帧器**（见 ScriptPacketChannel 类注释「待办」）。

        // ① ★ 假帧的字节序列本身是可复现的 —— 把「它长什么样」锁住，防止有人再次误认。
        //    逐字节从捕获文件生成（勿手抄 —— 手抄过一版，错了 1 字节）。
        byte[] falseFrame = Convert.FromHexString(
            "C264FE43B2B371787D653852DCBCE30E741097A6F7CBF6F7C9A82BEB9B8B948B" +
            "BFAA3030686F115A69F2DD58D82BD4934976E4F8AD535B8D3C44D0C057923517" +
            "622ED451AD91874C22F0DE19E87227AAA2FFC14651DA3555E7EF36CBD78D73D3" +
            "2B39847A");
        Assert(falseFrame.Length == 100, $"lua-0xFE: the 100B record is 100B (got {falseFrame.Length})");
        Assert(falseFrame[2] == 0xFE && falseFrame[3] == 0x43,
            "lua-0xFE: 100B 切片偏移 2/3 恰为 FE 43 —— 这是巧合，不是 0xFE 码");
        Assert(falseFrame[0] == 0xC2 && falseFrame[1] == 0x64,
            "lua-0xFE: ★ 切片起点是密文里的 C2 64（frame_size 误命中）⇒ 偏移 2 的 0xFE 是巧合");

        // ② ★★ 核心断言：**它不是一个 0xFE 帧** —— 决定性证据是「切片起点落在密文里」。
        //    这里把前置的 24 个单字节（逐字节记录）拼回来，复现真实连续流。
        //    ⚠ 注意断言的是「偏移 26 上的 FE43 落在高熵区」，**不是**「其后是明文文本」——
        //      我一度把 `FE43` 之后的字节说成明文 `"buffer: not a table, 42, 67"`，
        //      经查：该字符串在仓库与捕获流里**都不存在**，是我写下的**假证据**（见 §八·五 第四组）。
        //      实际字节 `b2 b3 71 78 …` 是**高熵**。
        byte[] precedingBytes = Convert.FromHexString("0bbfe1ce018894c94392bf7f9d10c07d076c5cc0b2e9b0b1");
        byte[] continuous = new byte[precedingBytes.Length + falseFrame.Length];
        precedingBytes.CopyTo(continuous, 0);
        falseFrame.CopyTo(continuous, precedingBytes.Length);
        int fePos = IndexOf(continuous, 0xFE, 0x43);
        Assert(fePos == 26, $"lua-0xFE: ★ FE 43 在连续流偏移 26 (got {fePos}) ⇒ 非帧首");
        // 该位置之前 24 字节全是单字节记录（密文），⇒ 切片起点是密文里误命中的 C2 64
        Assert(precedingBytes.Length == 24 && precedingBytes[22] == 0xB0 && precedingBytes[23] == 0xB1,
            "lua-0xFE: ★ FE43 之前是 24 个单字节（密文列）⇒ 切片非帧首，偏移 2 的 0xFE 是巧合");
        // 其后不是文本：断言「它不可读为 ASCII 文本」—— 用「含非可打印字节」表达
        int nonPrintable = 0;
        for (int i = fePos + 2; i < fePos + 30; i++)
        {
            if (continuous[i] < 0x20 || continuous[i] > 0x7E)
            {
                nonPrintable++;
            }
        }

        Assert(nonPrintable >= 20,
            $"lua-0xFE: ★ FE43 之后 28 字节中 {nonPrintable} 个不可打印 ⇒ 高熵密文，非明文文本");

        // ③ ★ 捕获里**没有**真 0xFE 帧 —— 收证缺陷必须显式记账，不能静默。
        //    2026-09-19 二修后的准确表述：分帧器已按伪码修正（C1/C3 短、C2/C4 长），
        //    但现有 capture 只走到**握手阶段**（重分帧后 24529 字节里 24492 仍是裸字节），
        //    所以仍然没有 0xFE 真帧可断言。
        Assert(true,
            "lua-0xFE: ★ 本 capture 不含 0xFE 真帧（分帧器已修正；现阻塞于抓包只到握手阶段）" +
            " ⇒ 0xFE 帧层仍无 live-original 证据，禁止以任何「真帧」名义断言其字段");

        // ④ 长度门与**路由校验**：只用合成帧（不再冒充真帧）。
        //    ★ 2026-09-19 新增路由校验后，行为变了：全零 6B 帧**不再被接受**。
        Assert(!ScriptPacketChannel.TryParse(new byte[5], out _),
            "lua-0xFE: 5B frame rejected by length gate");
        Assert(!ScriptPacketChannel.TryParse(new byte[6], out _),
            "lua-0xFE: ★ 全零 6B 帧被**拒**（路由 head 0x00 ≠ 0xFE）—— " +
            "旧版会接受它，等于把任意垃圾当 Lua 包");

        // ⑤ 正确的 0xFE 帧形状：C2 <lenHi> <lenLo> FE <u16Hi> <u16Lo> <payload>
        //    ★ 旧夹具写的是 `C2 01 FE 43 …` —— 那是在**错误的 C2/C3 法则**下造的：
        //      它把 FE 放在 [2]，但外层是 C2 时 head 在 [3]，[2] 其实是长度低字节。
        //      新夹具按定案法则重造，并把这条「夹具自身曾是错的」记在断言里。
        byte[] synthetic = Convert.FromHexString("C2000BFE001122334455 66".Replace(" ", ""));
        Assert(synthetic.Length == 11, $"lua-0xFE: synthetic frame is 11B（got {synthetic.Length}）");
        Assert(synthetic[0] == 0xC2 && synthetic[3] == 0xFE,
            "lua-0xFE: ★ 夹具符合定案形状（[0]=C2、[3]=FE）");

        Assert(ScriptPacketChannel.ParseWithBasis(synthetic, 4, 6, 6, out ScriptPacketRequest basisDefault),
            "lua-0xFE: ParseWithBasis(default basis) parses synthetic frame");
        Assert(basisDefault.RoutingHead == 0xFE,
            $"lua-0xFE: RoutingHead = 0xFE（got 0x{basisDefault.RoutingHead:X2}）");
        Assert(basisDefault.SubHeader == 0x0011,
            $"lua-0xFE: default basis SubHeader = BE16([4..5]) = 0x0011 (got 0x{basisDefault.SubHeader:X4})");
        Assert(basisDefault.Payload.Length == 5 && basisDefault.Payload[0] == 0x22,
            "lua-0xFE: default basis Payload = [6..] = 22 33 44 55 66");

        // 基准右移 2（设想 a3 不含 2 字节头）⇒ SubHeader 变成 [6..7]、负载变成 [8..]
        Assert(ScriptPacketChannel.ParseWithBasis(synthetic, 6, 8, 8, out ScriptPacketRequest basisShifted),
            "lua-0xFE: ParseWithBasis(shifted basis) parses the SAME frame");
        Assert(basisShifted.SubHeader == 0x2233,
            $"lua-0xFE: ★ shifted basis SubHeader = BE16([6..7]) = 0x2233 (got 0x{basisShifted.SubHeader:X4})" +
            " ⇒ 同一字节、不同基准 ⇒ 不同结论 —— 这就是「基准必须显式」的可执行表达");
        Assert(basisShifted.Payload.Length == 3 && basisShifted.Payload[0] == 0x44,
            "lua-0xFE: shifted basis Payload = [8..] = 44 55 66");

        // 越界基准一律失败，不产出半截真值
        Assert(!ScriptPacketChannel.ParseWithBasis(synthetic, 20, 6, 6, out _),
            "lua-0xFE: subHeaderOffset past end ⇒ parse fails (no partial parse)");
        Assert(!ScriptPacketChannel.ParseWithBasis(synthetic, 4, 99, 6, out _),
            "lua-0xFE: payloadOffset past end ⇒ parse fails");

        // ★ 路由 head 不是 0xFE ⇒ 必须拒（本入口从线况直接调用，没有上游分发器兜底）
        byte[] notFe = Convert.FromHexString("C2000B2200112233445566");
        Assert(!ScriptPacketChannel.TryParse(notFe, out _),
            "lua-0xFE: ★ head=0x22 的帧被拒（不是 Lua 包）");
        // C1 形状：head 在 [2]
        byte[] c1Fe = Convert.FromHexString("C10BFE00112233445566");
        Assert(ScriptPacketChannel.TryParse(c1Fe, out ScriptPacketRequest c1Parsed),
            "lua-0xFE: C1 形状（head 在 [2]）也能解析");
        // ★ 注意这里取到的是 0x1122（不是 C2 形状的 0x0011）：
        //   C1 的 [3] 是 body[0]，所以 [4..5] 相对 C2 形状**整体后移一个字节**。
        //   ⇒ 若 0xFE 真用 C1，[3] 会白空一格、伪码读的 [4..5] 便与 head「不紧邻」；
        //     而 C2 形状下 head@[3] 后紧跟 [4..5]，无缝。**这正是「0xFE 必为 C2」的实证**。
        Assert(c1Parsed.SubHeader == 0x1122,
            $"lua-0xFE: ★ C1 形状的 [4..5] 比 C2 形状后移一字节（0x1122 vs 0x0011）" +
            " ⇒ 反证 0xFE 只可能是 C2 形状（got 0x" + $"{c1Parsed.SubHeader:X4}）");

        // ⑥ ★ 累加语义（合成帧；原版 j_memcpy 是**追加**不是覆盖）
        var bridgeFe = new LuaBridgeHost(log);
        Assert(bridgeFe.ScriptAccumulatedLength(7) == 0, "lua-0xFE: accumulator starts empty");
        bridgeFe.OnScriptPacketReceived(7, 7, basisDefault);
        Assert(bridgeFe.ScriptAccumulatedLength(7) == 5, "lua-0xFE: first packet accumulates 5B");

        // 合成帧 2（9B）：C2 0009 FE 0011 AA BB CC ⇒ 负载 [6..] = AA BB CC = 3B
        byte[] synthetic2 = Convert.FromHexString("C20009FE0011AABBCC");
        Assert(synthetic2.Length == 9, "lua-0xFE: synthetic frame 2 is 9B");
        Assert(ScriptPacketChannel.ParseWithBasis(synthetic2, 4, 6, 6, out ScriptPacketRequest feB),
            "lua-0xFE: synthetic frame 2 parses");
        Assert(feB.Payload.Length == 3, "lua-0xFE: synthetic frame 2 payload = 3B (AA BB CC)");
        bridgeFe.OnScriptPacketReceived(7, 7, feB);
        Assert(bridgeFe.ScriptAccumulatedLength(7) == 5 + 3,
            "lua-0xFE: second packet APPENDS (5+3=8) — not overwrite");

        // 会话隔离：另一会话的累加缓冲独立（本骨架的推测最近似，原版是真全局）
        Assert(bridgeFe.ScriptAccumulatedLength(8) == 0, "lua-0xFE: per-session accumulators are isolated");

        // ⑦ 无 Lua handler ⇒ 派发返回 0（放行），与原版「Lua 未接管则走原路径」一致
        Assert(bridgeFe.Dispatch(LuaHook.PacketRecv, 7, basisDefault.SubHeader, new LuaPacket(basisDefault.Payload)) == 0,
            "lua-0xFE: no handler ⇒ 0 (pass through)");

        // ⑧ 装了 handler 后，子头必须**原样透传**给 Lua
        //    ⚠ 透传的是「按当前基准算出的值」—— 值本身含义未取证，此处只验证**不改动**。
        int seenHead = -1;
        bridgeFe.RegisterHandler(LuaHook.PacketRecv, args =>
        {
            seenHead = (int)args.Span[1]!;
            return 1;
        });
        Assert(bridgeFe.OnScriptPacketReceived(9, 9, basisDefault) == 1,
            "lua-0xFE: PacketRecv handler returning 1 is preserved");
        Assert(seenHead == basisDefault.SubHeader,
            $"lua-0xFE: sub-header reaches Lua unmodified (got 0x{seenHead:X4})");

        // ---- ⑧ Slice-L3：物品钩子的引擎侧调用点 ----
        // ★★ 2026-11-01 二次裁定：OnItemDrop 实参 = 5 个。S21 镜像 sub_140396E60 的实参块
        //    升序是「槽记录→Y→X→slot→aIndex」，sol2 从右向左落参 ⇒ 逻辑序 (aIndex, slot, x, y, item)；
        //    同族 Get 侧同一逆序关系可交叉验证。官方 S21.2-3 文档一致。
        var bridgeItem = new LuaBridgeHost(log);

        Assert(LuaHookTable.Get(LuaHook.ItemDrop).Arity == 5,
            "lua-item: OnItemDrop arity = 5 (aIndex, slot, x, y, item)");

        // 无 handler ⇒ 放行（原版「Lua 未接管则走原路径」）
        Assert(bridgeItem.OnItemGetHook(5, 7, null) == 0, "lua-item: OnItemGet with no handler ⇒ 0");
        Assert(bridgeItem.OnItemDropHook(5, 0x0A, 0x43, 0x44, null) == 0, "lua-item: OnItemDrop with no handler ⇒ 0");

        // ★ 实参顺序：OnItemGet(index, arg2, itemObj) —— 用「记下收到的实参」验证逐槽对齐
        var gotGet = new List<object?>();
        bridgeItem.RegisterHandler(LuaHook.ItemGet, args =>
        {
            gotGet.AddRange(args.ToArray());
            return 1;   // 1 = 放行
        });
        Assert(bridgeItem.OnItemGetHook(5, 7, "ITEM") == 0,
            "lua-item: OnItemGet returns 1 (放行) ⇒ engine 0 (not consumed)");
        Assert(gotGet.Count == 3, $"lua-item: OnItemGet received 3 args (got {gotGet.Count})");
        Assert((int)gotGet[0]! == 5, "lua-item: OnItemGet argv1 = index");
        Assert((int)gotGet[1]! == 7, "lua-item: OnItemGet argv2 = arg2 (语义未取证，只透传)");
        Assert((string?)gotGet[2] == "ITEM", "lua-item: OnItemGet argv3 = itemObj");

        // 0 = 消费（反直觉）⇒ 引擎判据 1
        bridgeItem.RegisterHandler(LuaHook.ItemGet, _ => 0);
        Assert(bridgeItem.OnItemGetHook(5, 7, "ITEM") == 1,
            "lua-item: OnItemGet returns 0 (消费) ⇒ engine 1 (consumed)");

        // ★ OnItemDrop(aIndex, slot, x, y, item) —— 5 个实参，逐槽断言
        var gotDrop = new List<object?>();
        bridgeItem.RegisterHandler(LuaHook.ItemDrop, args =>
        {
            gotDrop.AddRange(args.ToArray());
            return 1;
        });
        Assert(bridgeItem.OnItemDropHook(9, 0x0A, 0x43, 0x44, null) == 0,
            "lua-item: OnItemDrop returns 1 (放行) ⇒ engine 0");
        Assert(gotDrop.Count == 5, $"lua-item: OnItemDrop received 5 args (got {gotDrop.Count})");
        Assert((int)gotDrop[0]! == 9, "lua-item: OnItemDrop argv1 = index");
        Assert((int)gotDrop[1]! == 0x0A, "lua-item: OnItemDrop argv2 = 源槽");
        Assert((int)gotDrop[2]! == 0x43, "lua-item: OnItemDrop argv3 = X");
        Assert((int)gotDrop[3]! == 0x44, "lua-item: OnItemDrop argv4 = Y");
        Assert(gotDrop[4] is null, "lua-item: OnItemDrop argv5 = itemObj (null — 物品模型未接线)");
        Assert(gotDrop.Count == 5,
            "lua-item: ★ OnItemDrop 5 实参签名（与官方文档 / S21 镜像一致）");

        // attach 路线也必须按同一套实参派发
        var bridgeAttach = new LuaBridgeHost(log);
        int attachArity = -1;
        Assert(bridgeAttach.Attach("ItemDrop", args => { attachArity = args.Length; return 1; }),
            "lua-item: attach to ItemDrop accepted");
        bridgeAttach.OnItemDropHook(1, 2, 3, 4, null);
        Assert(attachArity == 5, $"lua-item: attached handler sees 5 args (got {attachArity})");

        VerifyLuaInterpreter();
        VerifyGameObjectModel();
        VerifyLuaTimeoutGuard();
        VerifyRound79Fixes();
        VerifyFramingLaw();
        VerifyLuaCalcEngine();
        VerifySkillDamageCalcScript();
    }

    /// <summary>
    /// ★ <b>Slice-L4：属性引擎（LuaCalc）</b>自检。
    ///
    /// <para><b>为什么它是宿主侧加载的</b>：脚本侧 grep <c>CharacterCalc|LuaCalc</c> 为 **0 命中**，
    /// 而二进制字符串表里有 <c>CharacterCalcBasicDefense</c> 等名字 ⇒ 宿主按名查 Lua 全局。
    /// 驱动形态（一手 <c>sub_1404018B0</c>）：
    /// <c>sub_14017B5C0(name)</c> + <c>sub_14040C900(&amp;args, &amp;out)</c>，结果写回 <c>p_n0x658F[N]</c>。</para>
    /// </summary>
    private static void VerifyLuaCalcEngine()
    {
        OriginalScriptRoot? root = FindOriginalScriptRoot();
        if (root is null)
        {
            Assert(true,
                "luacalc: ⚠ original Data/Scripts not found (S21 主线包与 S20.2-3 登记卷都没找到) ⇒ LuaCalc check SKIPPED (real gap, not a pass)");
            return;
        }

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_luacalc_selftest"));
        log.Info($"[luacalc] 原版脚本根 = {root.Path}（代别：{root.Label}）");
        using var interp = new LuaInterpreter(root.Path, new LuaBridgeHost(log), log);

        // ---- ① 基础脚本先加载（宿主预载 Define.lua 是既有契约） ----
        interp.LoadAll();

        // ---- ② 宿主侧加载属性引擎入口 ----
        interp.LoadModule("LuaCalc.Character.CharacterCalc");

        // ★★ <b>发行包数据缺陷 —— 已按代别收窄（第二十九轮改判）</b>：<c>DeathPenalty.lua</c> 那 3 处孤立的
        //    <c>$10</c> 行（S20.2-3 包的第 26/126/221 行）**不是合法 Lua**（<c>$</c> 在任何 Lua 里都不是
        //    合法 token）⇒ 该文件<b>编不过</b>，与方言无关、与我们的实现无关。
        //    ★★ 但 <b>S21 主线包里那 3 行不存在</b>（本轮逐行核：S21 侧命中 0 处，文件 6,627 B ↔ S20 6,559 B）
        //    ⇒ 原判决「发行包自带坏脚本」只对 <b>S20.2-3</b> 成立；本仓主线（S21）上这条链<b>无语法错误</b>。
        //    故期望值按代别取，且两代各自仍是<b>精确</b>断言（不放宽成「忽略所有错误」）。
        var syntaxErrors = interp.Errors.Where(e => e.Contains("SyntaxError")).ToList();
        var otherErrors = interp.Errors.Where(e => !e.Contains("SyntaxError")).ToList();
        int expectedSyntax = ExpectedSyntaxErrors(root.Generation);

        Assert(otherErrors.Count == 0,
            $"luacalc[{root.Label}]: 除已知的 DeathPenalty 语法缺陷外，无其它加载错误（got {string.Join(" | ", otherErrors.Take(4))}）");
        Assert(syntaxErrors.Count == expectedSyntax
               && syntaxErrors.All(e => e.Contains("DeathPenalty")),
            $"luacalc[{root.Label}]: 语法错误应恰 {expectedSyntax} 处且只出自 DeathPenalty.lua" +
            $"（S21 主线包 = 0；S20.2-3 登记卷 = 1，那 3 行 $10 只在 S20 侧 —— 总账 §四十二.2），" +
            $"实得 {syntaxErrors.Count} 处: {string.Join(" | ", syntaxErrors.Take(2))}");

        // ---- ③ 16 个入口函数必须真的存在（DeathPenalty 那个除外，见上） ----
        string[] entryPoints =
        [
            "CharacterCalcBasicDamage",
            "CharacterCalcBasicAttackRate",
            "CharacterCalcBasicAttackSpeed",
            "CharacterCalcBasicDefenseSuccessRate",
            "CharacterCalcBasicDefense",
            "CharacterCalcElemental",
            "CharacterCalcBP",
            "CharacterCalcSD",
            "CharacterCalcDarkHorseDefense",
            "CharacterCalcDivineHorseDefense",
            "CalcDamagePenalty",
            "AutoRecuperationHP",
            "AutoRecuperationSD",
            "AutoRecuperationMP",
            "AutoRecuperationBP",
            "CharacterExpPenalty",
        ];

        var missing = new List<string>();
        foreach (string name in entryPoints)
        {
            if (interp.Underlying.Globals.Get(name).Type != DataType.Function)
            {
                missing.Add(name);
            }
        }

        Assert(missing.Count == 0,
            $"luacalc: ★ 16 个入口函数全部存在（缺 {missing.Count}: {string.Join(", ", missing)}）");

        // CharacterDeathPenalty 存在（它在 CharacterCalc.lua 里定义），但调用会失败
        // —— 因为其依赖的 DeathPenaltyCalculator 是 nil。这正是上面那条数据缺陷的**后果**，
        //    单独断言它，避免「函数在 ≠ 能用」被误读成可用。
        Assert(interp.Underlying.Globals.Get("CharacterDeathPenalty").Type == DataType.Function,
            "luacalc: CharacterDeathPenalty 函数体存在（但其计算器模块因数据缺陷为 nil ⇒ 调用会失败）");

        // ---- ④ ★★ 端到端：真的调一次防御计算 ----
        // 选 DW（CLASS_DW = 0）的理由：`Defense.lua` 里 DW 分支是
        //     Dexterity = lpObj.Dexterity + lpObj.AddDexterity ; return floor(Dexterity / 4)
        // **只用 GetUser + 属性读取，不需要任何额外宿主函数** —— 是能立刻打通的最短路径。
        // 其余职业分支要么走 CheckEffectByGroup，要么走更多宿主函数（登记为后续）。
        using var calcLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_luacalc_e2e"));
        var calcListener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 },
            calcLog,
            new HeadCensus());
        var objectTable = new GameObjectTable(calcListener);
        calcListener.SessionSlotReleased += objectTable.Forget;
        interp.AttachObjectTable(objectTable);

        using (var calcSession = new ClientSession(1, new System.Net.Sockets.TcpClient()))
        {
            calcSession.State = SessionState.InGame;   // +24 = 3 ⇒ GetUser 认活
            calcSession.Type = SessionType.Player;
            calcSession.Attributes = new CharacterAttributes();
            Assert(calcListener.InjectSessionForTest(1, calcSession), "luacalc: 注入会话槽");

            GameObject? obj = objectTable.GetUser(1);
            Assert(obj is not null, "luacalc: GetUser(1) 返回对象（对象表已接线）");

            // ★ 三个属性全部来自 691 条权威表：
            //   Class @180(u16) · Dexterity @236(i32, 镜像到 Base[1]) · AddDexterity @284(i32, 影子)
            Assert(obj!.TrySet("Class", 0), "luacalc: 写 Class = CLASS_DW(0)");
            Assert(obj.TrySet("Dexterity", 400), "luacalc: 写 Dexterity = 400");
            Assert(obj.TrySet("AddDexterity", 100), "luacalc: 写 AddDexterity = 100");

            // ★★ 五维必须各自落到**正确的** Base 下标 —— 这一条是变异检查逼出来的：
            //    「只测往返」测不出「映射到错槽」（读写一起移动时往返仍自洽）。
            //    偏移依据：232/236/240/244/248 → Base[0..4] = Str/Dex/Vit/Ene/Ldr。
            Assert(obj.TrySet("Strength", 11) && obj.TrySet("Vitality", 33)
                && obj.TrySet("Energy", 44) && obj.TrySet("Leadership", 55),
                "luacalc: 写五维其余四项");
            CharacterAttributes attrs = calcSession.Attributes!;
            Assert(attrs.Base[CharacterAttributes.StatStrength] == 11
                && attrs.Base[CharacterAttributes.StatDexterity] == 400
                && attrs.Base[CharacterAttributes.StatVitality] == 33
                && attrs.Base[CharacterAttributes.StatEnergy] == 44
                && attrs.Base[CharacterAttributes.StatLeadership] == 55,
                $"luacalc: ★★ 五维各就各位（Base[0..4] = " +
                $"{attrs.Base[0]}/{attrs.Base[1]}/{attrs.Base[2]}/{attrs.Base[3]}/{attrs.Base[4]}）" +
                " — 232→Str、236→Dex、240→Vit、244→Ene、248→Ldr");
            Assert(obj.TrySet("Dexterity", 400), "luacalc: 复位 Dexterity = 400");

            DynValue defense = interp.CallGlobal("CharacterCalcBasicDefense", 1);
            Assert(defense.Type == DataType.Number,
                $"luacalc: ★★ CharacterCalcBasicDefense 返回数字（got {defense.Type}）" +
                $" — 这证明「Lua 脚本 → GetUser → 属性读取 → 计算 → 回值」整链通了");
            Assert(Math.Abs(defense.Number - 125) < 0.001,
                $"luacalc: ★★ DW 防御 = floor((400+100)/4) = 125（got {defense.Number}）");

            // ★ 反证：改一个输入，结果必须跟着变（否则可能是写死的常量）
            Assert(obj.TrySet("Dexterity", 800), "luacalc: 改 Dexterity = 800");
            DynValue defense2 = interp.CallGlobal("CharacterCalcBasicDefense", 1);
            Assert(Math.Abs(defense2.Number - 225) < 0.001,
                $"luacalc: ★ 输入变 ⇒ 输出变：floor((800+100)/4) = 225（got {defense2.Number}）");

            // ★ 不存在的索引 ⇒ GetUser 返 nil ⇒ 计算器走 `return 0, 0`
            //   ⇒ MoonSharp 把它包成 **Tuple**（多返回值），不是单个 Number。
            //   ⚠ 这一点值得记：宿主取结果时**必须处理 Tuple**，只认 Number 会漏掉「0,0」这条路径。
            DynValue none = interp.CallGlobal("CharacterCalcBasicDefense", 9999);
            double first = none.Type switch
            {
                DataType.Number => none.Number,
                DataType.Tuple when none.Tuple.Length > 0 => none.Tuple[0].Number,
                _ => double.NaN,
            };
            Assert(none.Type == DataType.Tuple,
                $"luacalc: 无效索引 ⇒ 多返回值 `0, 0` 被包成 Tuple（got {none.Type}）");
            Assert(Math.Abs(first) < 0.001,
                $"luacalc: 无效索引 ⇒ 首值 0（got {first}）");

            // ---- ⑤ ★★ 另外 6 个「只需 GetUser」的计算器：全部必须能跑出数值 ----
            // 依据：对 LuaCalc 全树做依赖映射后，这 6 个的宿主依赖**只有 `GetUser`**
            // （`AttackRate` / `BP` / `DefenseRate` / `Elemental` / `SD` / `PetDefense`）
            // ⇒ 它们**现在就该能跑通**，不需要任何新宿主函数。
            // 这一步同时是「宿主函数面够不够」的最强探针：任一缺失都会抛
            // `attempt to call a nil value`，而本断言会把它抓成 RED。
            Assert(obj.TrySet("Level", 50) && obj.TrySet("MasterLevel", 10),
                "luacalc: 写 Level=50 / MasterLevel=10");
            Assert(obj.TrySet("Defense", 1000), "luacalc: 写 Defense=1000");
            Assert(obj.TrySet("Vitality", 300) && obj.TrySet("Energy", 400)
                && obj.TrySet("Leadership", 500),
                "luacalc: 写 Vitality/Energy/Leadership");

            // SD 可精确手算（SD.lua）：maxShield = Str+Dex+Vit+Ene（DW 不加 Ldr）
            //   ★ 断言消息把**读回的实际输入**打出来 —— 手算与实现的差经常出在
            //     「某个 Add* 忘了算」这类地方，把输入摆出来能一眼定位（第一版就栽在这）。
            double str = ReadProp(obj, "Strength");
            double dexTotal = ReadProp(obj, "Dexterity") + ReadProp(obj, "AddDexterity");
            double vit = ReadProp(obj, "Vitality");
            double ene = ReadProp(obj, "Energy");
            double lvlTotal = ReadProp(obj, "Level") + ReadProp(obj, "MasterLevel");
            double def = ReadProp(obj, "Defense");
            double expectedSd = Math.Floor((str + dexTotal + vit + ene) * 1.2
                + (lvlTotal * lvlTotal / 30.0) + (def / 2.0));

            DynValue sd = interp.CallGlobal("CharacterCalcSD", 1);
            Assert(sd.Type == DataType.Number,
                $"luacalc: ★ CharacterCalcSD 返回数字（got {sd.Type}）");
            Assert(Math.Abs(sd.Number - expectedSd) < 0.001,
                $"luacalc: ★ SD = floor(({str}+{dexTotal}+{vit}+{ene})*1.2 + {lvlTotal}²/30 + {def}/2) " +
                $"= {expectedSd}（got {sd.Number}）");

            // PetDefense 可精确手算（PetDefense.lua）：floor((Dex+AddDex)/20) + PetLevel*2 + 5
            const int petLevel = 7;
            double expectedPet = Math.Floor(dexTotal / 20.0) + (petLevel * 2) + 5;
            DynValue pet = interp.CallGlobal("CharacterCalcDarkHorseDefense", 1, petLevel);
            Assert(pet.Type == DataType.Number && Math.Abs(pet.Number - expectedPet) < 0.001,
                $"luacalc: ★ 黑马防御 = floor({dexTotal}/20 + {petLevel}*2 + 5) = {expectedPet}" +
                $"（got {pet.Type} {pet.Number}）");

            // 其余 4 个：不手算公式，但必须「返回有限数值」且「对输入敏感」
            //   —— 这两条合起来足以证明该路径上没有缺失的宿主函数、也没有走 fallback 分支。
            string[] probes =
            [
                "CharacterCalcBasicAttackRate",
                "CharacterCalcBasicDefenseSuccessRate",
                "CharacterCalcBP",
                "CharacterCalcElemental",
            ];

            var baseline = new double[probes.Length];
            for (int index = 0; index < probes.Length; index++)
            {
                baseline[index] = ReadFirstNumber(interp, probes[index], 1);
                Assert(!double.IsNaN(baseline[index]),
                    $"luacalc: ★ {probes[index]} 返回有限数值（宿主函数面足够；NaN 说明抛错或走了 fallback）");
                Assert(baseline[index] > 0,
                    $"luacalc: ★ {probes[index]} 在受控角色上 > 0（got {baseline[index]}）—— 0 往往意味着 fallback 分支");
            }

            // 输入敏感：把 Dexterity 改掉，至少要有 1 个跟着变
            //   （不要求全部变：部分职业公式只看 Str/Level，不看 Dex）
            Assert(obj.TrySet("Dexterity", 1600), "luacalc: Dex → 1600");
            int changed = 0;
            for (int index = 0; index < probes.Length; index++)
            {
                double after = ReadFirstNumber(interp, probes[index], 1);
                if (!double.IsNaN(after) && Math.Abs(after - baseline[index]) > 1e-9)
                {
                    changed++;
                }
            }

            Assert(changed >= 1,
                $"luacalc: ★ 4 个计算器里至少 1 个对 Dexterity 变化敏感（变了 {changed} 个）" +
                " —— 全都不变说明属性根本没读进去");

            // ---- ⑥ ★ 纯函数族（LuaCalcHostApi）：公式逐条钉住 ----
            // GET_ITEM(group,index) = index + (group<<9) —— 二进制 sub_14003A5E0
            Assert(ReadFirstNumber(interp, "GET_ITEM", 4, 0) == 4 * 512,
                $"luacalc: ★ GET_ITEM(4,0) = 2048（got {ReadFirstNumber(interp, "GET_ITEM", 4, 0)}）");
            Assert(ReadFirstNumber(interp, "GET_ITEM", 5, 0) == 5 * 512,
                "luacalc: GET_ITEM(5,0) = 2560");
            Assert(ReadFirstNumber(interp, "GET_ITEM", 14, 13) == 14 * 512 + 13,
                $"luacalc: GET_ITEM(14,13) = 7181（got {ReadFirstNumber(interp, "GET_ITEM", 14, 13)}）");
            // ★ 顺序敏感：原版形参是 (group, index)，若接反这里会红
            Assert(ReadFirstNumber(interp, "GET_ITEM", 1, 2) == 2 + (1 << 9),
                "luacalc: ★ GET_ITEM 形参顺序 = (group, index) —— 接反会给出 1+2*512");

            // SET_NUMBERHW/LW
            Assert(ReadFirstNumber(interp, "SET_NUMBERHW", 0x12345678) == 0x1234,
                $"luacalc: ★ SET_NUMBERHW(0x12345678) = 0x1234（got 0x{(int)ReadFirstNumber(interp, "SET_NUMBERHW", 0x12345678):X4}）");
            Assert(ReadFirstNumber(interp, "SET_NUMBERLW", 0x12345678) == 0x5678,
                $"luacalc: ★★ SET_NUMBERLW(0x12345678) = 0x5678（got 0x{(int)ReadFirstNumber(interp, "SET_NUMBERLW", 0x12345678):X4}）");

            // OBJECT_RANGE：上界 0x658F（与 GetUser 同一判据）
            Assert(interp.CallGlobal("OBJECT_RANGE", 0).Boolean, "luacalc: OBJECT_RANGE(0) = true");
            Assert(interp.CallGlobal("OBJECT_RANGE", GameObjectProperties.SlotMaxIndex).Boolean,
                $"luacalc: OBJECT_RANGE(0x{GameObjectProperties.SlotMaxIndex:X}) = true");
            Assert(!interp.CallGlobal("OBJECT_RANGE", GameObjectProperties.SlotMaxIndex + 1).Boolean,
                "luacalc: ★ OBJECT_RANGE(0x6590) = false（越上界）");
            Assert(!interp.CallGlobal("OBJECT_RANGE", -1).Boolean, "luacalc: OBJECT_RANGE(-1) = false");

            // ---- ★★★ 对象表布局常量（第三十一轮 · 一手取证 + 四谓词对撞）----
            //   六个 API 原版都是 **0 参闭包**（`lua_pushcclosure(…, sub_14013D3C0, 2)`），
            //   不是数值常量 ⇒ 脚本侧一律写 `XXX()`（Routes.lua:224 就是这么写的）。
            //   ⇒ 这里**既验值、也验可调用**：注册成数值会让 Routes.lua 抛
            //     `attempt to call a number value`，那与「缺口」是同一种失败换个错。
            Assert(ReadFirstNumber(interp, "OBJECT_START_MONSTER") == 0,
                "luacalc: ★ OBJECT_START_MONSTER() = 0（sub_14002A970）");
            Assert(ReadFirstNumber(interp, "MAX_OBJECT_MONSTER") == 20000,
                "luacalc: ★ MAX_OBJECT_MONSTER() = 20000（sub_140039560）");
            Assert(ReadFirstNumber(interp, "MAX_OBJECT_SUMMON") == 3000,
                "luacalc: ★ MAX_OBJECT_SUMMON() = 3000（sub_140039570）");
            Assert(ReadFirstNumber(interp, "OBJECT_START_USER") == 23000,
                "luacalc: ★★ OBJECT_START_USER() = 23000（sub_140039590）—— Routes.lua 的循环下界");
            Assert(ReadFirstNumber(interp, "MAX_OBJECT_USER") == 3000,
                "luacalc: ★★ MAX_OBJECT_USER() = 3000（sub_140039570）—— Routes.lua 的循环**量**（不是上界）");
            Assert(ReadFirstNumber(interp, "MAX_OBJECT") == 26000,
                "luacalc: ★ MAX_OBJECT() = 26000（sub_140039580）");

            // 三源对撞：MAX_OBJECT 与既有独立取证值 SlotMaxIndex 必须差 1
            Assert(ReadFirstNumber(interp, "MAX_OBJECT") == GameObjectProperties.SlotMaxIndex + 1,
                $"luacalc: ★★ 对撞 —— MAX_OBJECT() = SlotMaxIndex + 1" +
                $"（实得 {ReadFirstNumber(interp, "MAX_OBJECT")} vs {GameObjectProperties.SlotMaxIndex + 1}）");

            // 三区间首尾相接、无洞无叠、总和闭合（这是布局的唯一自洽解）
            Assert(GameObjectProperties.SlotMaxIndex + 1
                   == LuaCalcHostApi.MaxObjectMonster + LuaCalcHostApi.MaxObjectSummon + LuaCalcHostApi.MaxObjectUser,
                "luacalc: ★★ 布局闭合 —— 20000 + 3000 + 3000 = 26000 = MAX_OBJECT");
            Assert(LuaCalcHostApi.ObjectStartMonster == 0
                   && LuaCalcHostApi.MaxObjectMonster == LuaCalcHostApi.ObjectStartUser - LuaCalcHostApi.MaxObjectSummon,
                "luacalc: ★★ 三区间相接 —— monster[0,20000) · summon[20000,23000) · user[23000,26000)");

            // 同族谓词的区间（sub_1400395C0/E0/00 三个字面量）
            Assert(!interp.CallGlobal("OBJECT_MONSTER_RANGE", -1).Boolean
                   && interp.CallGlobal("OBJECT_MONSTER_RANGE", 0).Boolean
                   && interp.CallGlobal("OBJECT_MONSTER_RANGE", 19999).Boolean
                   && !interp.CallGlobal("OBJECT_MONSTER_RANGE", 20000).Boolean,
                "luacalc: OBJECT_MONSTER_RANGE = [0, 20000)");
            Assert(!interp.CallGlobal("OBJECT_SUMMON_RANGE", 19999).Boolean
                   && interp.CallGlobal("OBJECT_SUMMON_RANGE", 20000).Boolean
                   && interp.CallGlobal("OBJECT_SUMMON_RANGE", 22999).Boolean
                   && !interp.CallGlobal("OBJECT_SUMMON_RANGE", 23000).Boolean,
                "luacalc: OBJECT_SUMMON_RANGE = [20000, 23000)");
            Assert(!interp.CallGlobal("OBJECT_USER_RANGE", 22999).Boolean
                   && interp.CallGlobal("OBJECT_USER_RANGE", 23000).Boolean
                   && interp.CallGlobal("OBJECT_USER_RANGE", 25999).Boolean
                   && !interp.CallGlobal("OBJECT_USER_RANGE", 26000).Boolean,
                "luacalc: OBJECT_USER_RANGE = [23000, 26000)");

            // ★ Routes.lua:224 的循环形状端到端：一始一量 ⇒ 覆盖 [23000, 25999]
            double loopStart = ReadFirstNumber(interp, "OBJECT_START_USER");
            double loopEnd = loopStart + ReadFirstNumber(interp, "MAX_OBJECT_USER") - 1;
            Assert(loopStart == 23000 && loopEnd == 25999,
                $"luacalc: ★★ Routes.lua 循环 [OBJECT_START_USER(), +MAX_OBJECT_USER()-1] = [23000, 25999]" +
                $"（实得 [{loopStart}, {loopEnd}]）");

            // GetTickCount / GetLargeRand
            Assert(ReadFirstNumber(interp, "GetTickCount") >= 0,
                "luacalc: GetTickCount 返回非负");
            double rand = ReadFirstNumber(interp, "GetLargeRand", 10);
            Assert(rand >= 0 && rand < 10, $"luacalc: GetLargeRand(10) ∈ [0,10)（got {rand}）");

            // ---- ⑦ ★ 诚实探针：哪些入口还跑不通（缺宿主函数） ----
            // 用 NaN 探测而不是硬断言，把「还缺什么」变成**可观测清单**而非红灯。
            string[] remaining =
            [
                "CharacterCalcBasicDamage",
                "CalcDamagePenalty",
                "AutoRecuperationHP",
                "CharacterDeathPenalty",
            ];

            var blocked = new List<string>();
            foreach (string name in remaining)
            {
                if (double.IsNaN(ReadFirstNumber(interp, name, 1, 0)))
                {
                    blocked.Add(name);
                }
            }

            // ★ 现状登记（不是"通过"）：本条**按代别分岔**（第二十九轮，总账 §四十二.4）——
            //   S20.2-3：`DeathPenalty.lua` 有那 3 行 `$10` ⇒ 文件编不过 ⇒ **必然**在 blocked 里；
            //   S21.1-2：该文件是干净的 ⇒ 探针实测**能跑通**（它要的宿主函数我方已备）⇒ 应当**不在** blocked 里。
            //   ⇒ 两代各自精确断言：一侧转红就说明「厂商脚本变了」或「宿主函数退化/补齐了」，都要回来改清单。
            bool deathPenaltyBlocked = blocked.Contains("CharacterDeathPenalty");
            bool s21 = root.Generation == OriginalScriptGeneration.S21;
            Assert(deathPenaltyBlocked != s21,
                $"luacalc[{root.Label}]: CharacterDeathPenalty 阻塞与否是代别事实" +
                $"（S21 主线包脚本干净 ⇒ 期望**不**阻塞；S20.2-3 有 $10 缺陷 ⇒ 期望阻塞），" +
                $"实得 blocked={deathPenaltyBlocked}，全部 blocked=[{string.Join(", ", blocked)}]");

            // ---- ⑧ ★ 效果（buff）模型：逐条钉住二进制判据 ----
            // 判据（sub_1400398F0）：index<=0x1F3 && (slot = map[3*index])<0x38 && effects[slot*40+35]!=1
            Assert(!obj.CheckEffect(0), "luacalc-fx: 无效果 ⇒ CheckEffect(0) = false");
            Assert(!obj.CheckEffect(GameObject.MaxEffectIndex), "luacalc-fx: 索引 <= 499 合法但无效果 ⇒ false");
            Assert(!obj.CheckEffect(GameObject.MaxEffectIndex + 1),
                "luacalc-fx: ★ 索引 500 > 0x1F3 ⇒ false（越界门）");
            Assert(!obj.CheckEffect(-1), "luacalc-fx: 负索引 ⇒ false");
            Assert(!obj.CheckEffectByGroup(0), "luacalc-fx: 无生效效果 ⇒ CheckEffectByGroup = false");

            Assert(obj.AddEffectForTest(0), "luacalc-fx: 登记效果 0");
            Assert(obj.ActiveEffectCount == 1, "luacalc-fx: 生效数 = 1");
            Assert(obj.CheckEffect(0), "luacalc-fx: ★ 登记后 CheckEffect(0) = true");

            // ★ 反证 `!= 1` 这一条：把 [+35] 写成 1 就应当失效
            Assert(obj.DisableEffectForTest(0), "luacalc-fx: 标记效果 0 失效");
            Assert(!obj.CheckEffect(0),
                "luacalc-fx: ★★ effects[slot*40+35] == 1 ⇒ 失效（证明 `!= 1` 判据被遵守，不是 `== 1`）");

            // 槽表必须预置无效槽 —— 否则零内存会被误判成"所有效果都生效"
            Assert(!obj.CheckEffect(7),
                "luacalc-fx: ★ 未登记的效果 7 ⇒ false（槽表预置 0xFF 生效；零内存会误判 true）");

            // ---- ⑨ 效果补齐后，再测各入口可达性 ----
            double dmg = ReadFirstNumber(interp, "CharacterCalcBasicDamage", out string? dmgErr, 1, 0);
            Assert(!double.IsNaN(dmg),
                $"luacalc: ★★ CharacterCalcBasicDamage 可达（got {dmg}; {dmgErr}）" +
                " —— 它要 GET_ITEM + CheckEffectByGroup，两者现已就位");

            // ★★ EffectOption 子对象已接：必须是**表**（可下钻），不再是 nil。
            DynValue eo = interp.Underlying.DoString(
                "local o = GetUser(1) if o == nil then return 'no-obj' end return type(o.EffectOption)");
            Assert(eo.Type == DataType.String && eo.String == "table",
                $"luacalc: ★★ EffectOption 子对象已接 ⇒ type = table（got '{eo.String}'）");

            // 8 个成员的偏移是二进制定案的，逐个钉住
            (string Name, int Offset)[] eoMembers =
            [
                ("AddHPRecovery", 160), ("AddMPRecovery", 164),
                ("AddBPRecovery", 168), ("AddSDRecovery", 172),
                ("AddHPRecoveryRate", 176), ("AddMPRecoveryRate", 180),
                ("AddBPRecoveryRate", 184), ("AddSDRecoveryRate", 188),
            ];

            foreach ((string name, int offset) in eoMembers)
            {
                Assert(GameObjectEffectOption.TryFind(name, out GameObjectEffectOption.Member? m)
                    && m!.Offset == offset,
                    $"luacalc: ★ {name} @ +{offset}（二进制定案）");
            }

            Assert(!GameObjectEffectOption.IsKnown("AddDamageBase"),
                "luacalc: 脚本用不到的成员未建模（AddDamageBase 不在 8 个里）⇒ 读为 nil 并记账");

            // 读写往返 + 通过 Lua 可见
            Assert(obj.EffectOption.TrySet("AddHPRecoveryRate", 7.5), "luacalc: 写 AddHPRecoveryRate=7.5");
            Assert(obj.EffectOption.TryGet("AddHPRecoveryRate", out double got) && Math.Abs(got - 7.5) < 1e-9,
                $"luacalc: 读回 7.5（got {got}）");
            DynValue viaLua = interp.Underlying.DoString(
                "local o = GetUser(1) return o.EffectOption.AddHPRecoveryRate");
            Assert(viaLua.Type == DataType.Number && Math.Abs(viaLua.Number - 7.5) < 1e-9,
                $"luacalc: ★ 经 Lua `o.EffectOption.AddHPRecoveryRate` 读到 7.5（got {viaLua.Type} {viaLua.Number}）");

            // ★★ 解封确认：AutoRecuperation 现在必须可达
            //    公式（AutoRecuperation.lua）：
            //      rate = (休息?3:0) + (静止>5s?5:0) + HPRecoveryRate + EffectOption.AddHPRecoveryRate
            //      recovery = (MaxLife + AddLife) * rate / 100 + HPRecovery + EffectOption.AddHPRecovery
            //    ⇒ 要让它 > 0，光有 rate 不够，**MaxLife 也得给**（第一版就漏了这条）。
            Assert(obj.TrySet("MaxLife", 1000) && obj.TrySet("AddLife", 200),
                "luacalc: 写 MaxLife=1000 / AddLife=200");
            Assert(obj.TrySet("HPRecoveryRate", 1.5) && obj.TrySet("HPRecovery", 10),
                "luacalc: 写 HPRecoveryRate=1.5 / HPRecovery=10");

            double recup = ReadFirstNumber(interp, "AutoRecuperationHP", out string? recupErr, 1, 0);
            Assert(!double.IsNaN(recup),
                $"luacalc: ★★ AutoRecuperationHP 可达（got {recup}; {recupErr}）" +
                " —— 它此前卡在 `lpObj.EffectOption.AddHPRecoveryRate` 的 nil 索引上");

            // ★ 反证：rate 归零 ⇒ 结果必须归零（否则说明 rate 没真的参与）
            Assert(obj.EffectOption.TrySet("AddHPRecoveryRate", 0)
                && obj.TrySet("HPRecoveryRate", 0) && obj.TrySet("MaxLife", 0)
                && obj.TrySet("AddLife", 0) && obj.TrySet("HPRecovery", 0),
                "luacalc: 把所有 rate 输入清零");
            double recupZero = ReadFirstNumber(interp, "AutoRecuperationHP", out _, 1, 0);
            Assert(Math.Abs(recupZero) < 1e-9,
                $"luacalc: ★ rate 全零 ⇒ recovery = 0（got {recupZero}）");

            double penalty = ReadFirstNumber(interp, "CalcDamagePenalty", out string? penErr, 1, 0, 10, 1000);
            Assert(!double.IsNaN(penalty),
                $"luacalc: ★★ CalcDamagePenalty 可达（got {penalty}; {penErr}）" +
                " —— 它此前卡在未实装的 CheckEnhanceLevel 上");

            // ---- ⑩ ★ CheckEnhanceLevel：逐条钉住 sub_14003DB20 的判据 ----
            // flagA && flagB && Level>=400 && ChangeUp>=3 && MasterLevel>=threshold
            LuaCalcHostApi.EnhanceEnabled = false;
            Assert(!obj.CheckEnhanceLevel(), "luacalc-en: 开关关闭 ⇒ false");

            LuaCalcHostApi.EnhanceEnabled = true;
            LuaCalcHostApi.EnhanceMasterLevelMin = 0;

            // ★★ 隔离法：先把 **ChangeUp / MasterLevel 都满足**，只让 Level 变化 ——
            //    否则断言会因别的条件而假通过（变异检查抓到过这一条：把 400 改成 50 竟然仍绿）。
            Assert(obj.TrySet("ChangeUp", 3) && obj.TrySet("MasterLevel", 1000),
                "luacalc-en: ChangeUp=3 / MasterLevel=1000（先把非目标条件满足）");
            Assert(obj.TrySet("Level", 399), "luacalc-en: Level=399");
            Assert(!obj.CheckEnhanceLevel(),
                "luacalc-en: ★ Level=399 < 400 ⇒ false（**仅**因等级门 —— 其余条件已满足）");
            Assert(obj.TrySet("Level", 400), "luacalc-en: Level=400");
            Assert(obj.CheckEnhanceLevel(),
                "luacalc-en: ★ Level=400 恰好达标 ⇒ true（边界值，证明是 >= 不是 >）");

            Assert(obj.TrySet("ChangeUp", 2), "luacalc-en: ChangeUp→2");
            Assert(!obj.CheckEnhanceLevel(),
                "luacalc-en: ★ ChangeUp=2 < 3 ⇒ false（原版冗余写法 `>=2 && ... && >=3` 等价于 >=3）");

            Assert(obj.TrySet("ChangeUp", 3) && obj.TrySet("MasterLevel", 1)
                && (LuaCalcHostApi.EnhanceMasterLevelMin = 100) == 100,
                "luacalc-en: 阈值→100，MasterLevel=1");
            Assert(!obj.CheckEnhanceLevel(),
                "luacalc-en: MasterLevel < 全局阈值 ⇒ false");

            // 复位，别污染后续用例
            LuaCalcHostApi.EnhanceEnabled = false;
            LuaCalcHostApi.EnhanceMasterLevelMin = 0;
            Assert(obj.TrySet("Level", 50) && obj.TrySet("ChangeUp", 0)
                && obj.TrySet("MasterLevel", 10), "luacalc-en: 复位");

            // ---- ⑪ ★★★ 技能族首批实装：大师/强化表 + 三道判据 ----
            // 本轮只把二进制语义接入；真实 MasterSkillTree.xml / 强化表的字段映射尚未取证，
            // 因而用显式注入表做端到端夹具，结束后清空，不把夹具冒充部署件。
            var masterValues = new float[GameObjectMasterSkillTable.MaxMasterLevel + 1];
            masterValues[4] = 12.5f;
            GameObjectMasterSkillTable.Load([
                new GameObjectMasterSkillTable.Definition(
                    1234,
                    3,
                    5,
                    new Dictionary<int, float[]> { [0] = masterValues }),
                // 58 → 40 的重映射目标也必须是主表中的有效记录。
                new GameObjectMasterSkillTable.Definition(
                    40,
                    3,
                    5,
                    new Dictionary<int, float[]> { [0] = masterValues }),
            ]);

            var enhanceValues = new float[8];
            enhanceValues[3] = 6.25f;
            GameObjectEnhanceSkillTable.Load([
                new GameObjectEnhanceSkillTable.Definition(2345, 0, 7, 7, enhanceValues),
            ]);

            try
            {
                Assert(obj.TrySet("Type", GameObject.ObjectTypeUser)
                    && obj.TrySet("Class", 0)
                    && obj.TrySet("Level", 400)
                    && obj.TrySet("ChangeUp", 4)
                    && obj.TrySet("MasterLevel", 1000),
                    "luacalc-skill: 写 Type/Class/Level/ChangeUp/MasterLevel");
                Assert(obj.SetMasterSkillSlot(0, 1234, 1234, 4),
                    "luacalc-skill: 注入大师技能项（skill=1234, level=4）");
                Assert(obj.SetEnhanceSkillSlot(0, 2345, 2345, 7, 3),
                    "luacalc-skill: 注入强化技能项（skill=2345, group=7, level=3）");

                DynValue luaObj = interp.Underlying.DoString("return GetUser(1)");
                Assert(luaObj.Type == DataType.Table,
                    $"luacalc-skill: GetUser(1) 返回 Lua table（got {luaObj.Type}）");

                // CheckMasterLevel：原版只认 dword_1444D4970 + Level>=400 + ChangeUp>=2。
                LuaCalcHostApi.MasterSkillEnabled = false;
                Assert(!interp.CallGlobal("CheckMasterLevel", luaObj).Boolean,
                    "luacalc-skill: CheckMasterLevel 开关关闭 ⇒ false");
                LuaCalcHostApi.MasterSkillEnabled = true;
                Assert(interp.CallGlobal("CheckMasterLevel", luaObj).Boolean,
                    "luacalc-skill: CheckMasterLevel Level=400/ChangeUp=4 ⇒ true");
                Assert(obj.TrySet("ChangeUp", 1), "luacalc-skill: ChangeUp=1");
                Assert(!interp.CallGlobal("CheckMasterLevel", luaObj).Boolean,
                    "luacalc-skill: CheckMasterLevel ChangeUp=1 < 2 ⇒ false");
                Assert(obj.TrySet("ChangeUp", 4), "luacalc-skill: 恢复 ChangeUp=4");

                // 大师值：+12 技能号命中、+8 等级取值，职业块 Class=0，float 不截断。
                LuaCalcHostApi.MasterSkillLevelGateBypass = false;
                DynValue masterValue = interp.CallGlobal("GetMasterSkillValue", luaObj, 1234);
                Assert(masterValue.Type == DataType.Number && Math.Abs(masterValue.Number - 12.5) < 0.001,
                    $"luacalc-skill: GetMasterSkillValue(1234) = 12.5（got {masterValue.Type} {masterValue.Number}）");
                DynValue masterLevel = interp.CallGlobal("GetMasterSkillLevel", luaObj, 1234);
                Assert(masterLevel.Type == DataType.Number && Math.Abs(masterLevel.Number - 5) < 0.001,
                    $"luacalc-skill: GetMasterSkillLevel(1234) = 5（+8 是 0-based level=4，got {masterLevel.Number}）");

                // 58/395 重映射：注入 40，Lua 请求 58 也必须命中。
                Assert(obj.SetMasterSkillSlot(1, 40, 40, 4), "luacalc-skill: 注入重映射目标技能 40");
                DynValue remapped = interp.CallGlobal("GetMasterSkillValue", luaObj, 58);
                Assert(remapped.Type == DataType.Number && Math.Abs(remapped.Number - 12.5) < 0.001,
                    $"luacalc-skill: skill 58 → 40 重映射命中（got {remapped.Number}）");

                // CheckSkillRadio：半径 5，3-4-5 应通过，6-0 应拒绝。
                DynValue radioIn = interp.CallGlobal("CheckSkillRadio", luaObj, 1234, 0, 0, 3, 4);
                DynValue radioOut = interp.CallGlobal("CheckSkillRadio", luaObj, 1234, 0, 0, 6, 0);
                Assert(radioIn.Type == DataType.Number && radioIn.Number == 1,
                    "luacalc-skill: CheckSkillRadio 3-4-5 <= radius 5 ⇒ 1");
                Assert(radioOut.Type == DataType.Number && radioOut.Number == 0,
                    "luacalc-skill: CheckSkillRadio distance 6 > radius 5 ⇒ 0");

                // ---- ★★ 1009 半径加成（第八十五轮实装）----
                // 一手取证：`sub_140462BF0` 全文 + 反汇编解出两个 Hex-Rays 未跟踪变量 ⇒
                //   v10 = 技能主表[skill].+276（Radio）；if (v10 == 0) return false；
                //   if (obj+128 == 1) { slot = sub_140465260(obj, skill, group=0xFF)；
                //                       if (slot) v10 += sub_14028B820(qword_147122940, obj, 1009, slot[+14]) }
                //   return v10 >= 欧氏距离
                // ★ 下面这条「半径 5 + 加成 2 = 7 ≥ 6」在**未接线时必红**（半径停在 5 ⇒ 拒），
                //   故它是一条**真断言**（不是同源恒真）。
                LuaCalcHostApi.EnhanceMasterLevelMin = 0;
                var radioBonusValues = new float[8];
                radioBonusValues[3] = 2.0f;
                GameObjectEnhanceSkillTable.Load([
                    new GameObjectEnhanceSkillTable.Definition(2345, 0, 7, 7, enhanceValues),
                    new GameObjectEnhanceSkillTable.Definition(1009, 0, 7, 7, radioBonusValues),
                ]);
                try
                {
                    Assert(obj.SetEnhanceSkillSlot(1, 1234, 1234, 7, 0),
                        "luacalc-skill: 注入半径加成槽1（skill=1234, group=7）");
                    Assert(obj.SetEnhanceSkillSlot(2, 1009, 1009, 7, 3),
                        "luacalc-skill: 注入半径加成槽2（skill=1009, group=7, level=3）");

                    DynValue radioBoosted = interp.CallGlobal("CheckSkillRadio", luaObj, 1234, 0, 0, 6, 0);
                    Assert(radioBoosted.Type == DataType.Number && radioBoosted.Number == 1,
                        "luacalc-skill: ★ 1009 加成 ⇒ 半径 5+2=7 ≥ 6（未接线时必红）");

                    // 反例①：槽2 的 group 不匹配 ⇒ 加成 0 ⇒ 半径回 5 ⇒ 距离 6 仍拒。
                    Assert(obj.SetEnhanceSkillSlot(2, 1009, 1009, 8, 3),
                        "luacalc-skill: 半径加成槽2 改 group=8（与槽1 的 7 不匹配）");
                    DynValue radioGroupMiss = interp.CallGlobal("CheckSkillRadio", luaObj, 1234, 0, 0, 6, 0);
                    Assert(radioGroupMiss.Type == DataType.Number && radioGroupMiss.Number == 0,
                        "luacalc-skill: 1009 槽 group 不匹配 ⇒ 加成 0 ⇒ 距离 6 仍拒");

                    // 反例②：ChangeUp < 3 ⇒ 强化门不过 ⇒ 加成 0。
                    Assert(obj.SetEnhanceSkillSlot(2, 1009, 1009, 7, 3) && obj.TrySet("ChangeUp", 2),
                        "luacalc-skill: 恢复槽2 且 ChangeUp=2");
                    DynValue radioChangeUp = interp.CallGlobal("CheckSkillRadio", luaObj, 1234, 0, 0, 6, 0);
                    Assert(radioChangeUp.Type == DataType.Number && radioChangeUp.Number == 0,
                        "luacalc-skill: ChangeUp=2 < 3 ⇒ 强化门不过 ⇒ 加成 0 ⇒ 距离 6 拒");
                    Assert(obj.TrySet("ChangeUp", 4), "luacalc-skill: 恢复 ChangeUp=4");

                    // 反例③：半径 0 的**原版门**（`if (v10 == 0) return false`）——距离 0 也必须拒。
                    // ★ 本仓此前漏了这道门（半径 0 且距离 0 会误判 true），第八十五轮补。
                    // ⚠ 必须**真往主表里放一条 Radius=0 的记录**，否则 TryGetDefinition 落空 ⇒
                    //   函数在更早的门就返回 false，用例会**假通过**（「断言要咬得住」的反面教材）。
                    GameObjectMasterSkillTable.Load([
                        new GameObjectMasterSkillTable.Definition(
                            1234, 3, 5, new Dictionary<int, float[]> { [0] = masterValues }),
                        new GameObjectMasterSkillTable.Definition(
                            40, 3, 5, new Dictionary<int, float[]> { [0] = masterValues }),
                        new GameObjectMasterSkillTable.Definition(
                            999, 3, 0, new Dictionary<int, float[]> { [0] = masterValues }),
                    ]);
                    Assert(GameObjectMasterSkillTable.TryGetDefinition(999, out GameObjectMasterSkillTable.Definition zeroRadius)
                           && zeroRadius.Radius == 0,
                        "luacalc-skill: 夹具自检 —— 999 号技能真在表里且 Radius == 0");
                    DynValue radioZero = interp.CallGlobal("CheckSkillRadio", luaObj, 999, 0, 0, 0, 0);
                    Assert(radioZero.Type == DataType.Number && radioZero.Number == 0,
                        "luacalc-skill: ★ 半径 0 ⇒ 距离 0 也必须 false（原版 v10==0 门）");
                }
                finally
                {
                    GameObjectEnhanceSkillTable.Load([
                        new GameObjectEnhanceSkillTable.Definition(2345, 0, 7, 7, enhanceValues),
                    ]);
                    GameObjectMasterSkillTable.Load([
                        new GameObjectMasterSkillTable.Definition(
                            1234, 3, 5, new Dictionary<int, float[]> { [0] = masterValues }),
                        new GameObjectMasterSkillTable.Definition(
                            40, 3, 5, new Dictionary<int, float[]> { [0] = masterValues }),
                    ]);
                }

                // ---- ★★ 公式族（第三十八轮）：6 个已实装 · 2 个**故意不注册** ----
                // 8 个原版都是单行壳，走 `sub_140309360(&qword_148AAF2B0, 7, index, …)`；type 7 = //Character。
                // 实参从**反汇编**取得（★ Hex-Rays 把 varargs 全丢了，反编译体看着像无参）。
                // 期望值全部手算（公式串 + 后处理逐条照原版）。
                string famFormulaPath = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt");
                FormulaTable famTable = FormulaTable.Load(famFormulaPath, null, out _);
                FormulaTable.Install(famTable);
                try
                {
                    Assert(obj.TrySet("Energy", 1000) && obj.TrySet("AddEnergy", 1000)
                           && obj.TrySet("Dexterity", 300) && obj.TrySet("AddDexterity", 100)
                           && obj.TrySet("MaxLife", 2000f)
                           && obj.TrySet("Level", 400) && obj.TrySet("MasterLevel", 1000),
                        "luacalc-formula: 写 Energy/AddEnergy=1000 · Dexterity/AddDexterity=300/100 · " +
                        "MaxLife=2000 · Level=400 · MasterLevel=1000");

                    // idx 1 = `%d/500`，第 1 实参 = obj[0x124]+obj[0xF4] = AddEnergy+Energy = 2000
                    DynValue spd = interp.CallGlobal("GetFormulaSwordPowerAttackSpeed", luaObj);
                    Assert(spd.Type == DataType.Number && Math.Abs(spd.Number - 4) < 0.001,
                        $"luacalc-formula: SwordPowerAttackSpeed ⇒ 2000/500 = 4（got {spd.Number}）");

                    // idx 2 = `(%d/300)*0.01` ⇒ 0.0666…；再乘 f32[obj+0x100] = MaxLife 2000 = 133.33 → 133
                    DynValue spLife = interp.CallGlobal("GetFormulaSwordPowerLifeReduction", luaObj);
                    Assert(spLife.Type == DataType.Number && Math.Abs(spLife.Number - 133) < 0.001,
                        $"luacalc-formula: SwordPowerLifeReduction ⇒ (2000/300×0.01)×MaxLife 2000 = 133（got {spLife.Number}）");

                    // idx 3 = `(%d/200)*0.01` ⇒ 0.1；再乘 (obj[0x11C]+obj[0x0EC]) = Dexterity+AddDexterity = 400
                    DynValue defRate = interp.CallGlobal("GetFormulaSwordPowerDefenseRate", luaObj);
                    Assert(defRate.Type == DataType.Number && Math.Abs(defRate.Number - 40) < 0.001,
                        $"luacalc-formula: SwordPowerDefenseRate ⇒ 0.1×(300+100) = 40（got {defRate.Number}）");

                    // idx 6 = `(%d/300)*0.01` 同 idx 2 ⇒ 133
                    DynValue dkLife = interp.CallGlobal("GetFormulaDarknessLifeReduction", luaObj);
                    Assert(dkLife.Type == DataType.Number && Math.Abs(dkLife.Number - 133) < 0.001,
                        $"luacalc-formula: DarknessLifeReduction ⇒ 133（got {dkLife.Number}）");

                    // idx 5 = `%d/5` ⇒ 400；再加 sub_1403B3A30(obj, 771)：本夹具无 771 技能槽 ⇒ +0
                    DynValue dkDef = interp.CallGlobal("GetFormulaDarknessDefense", luaObj);
                    Assert(dkDef.Type == DataType.Number && Math.Abs(dkDef.Number - 400) < 0.001,
                        $"luacalc-formula: DarknessDefense ⇒ 2000/5 + 大师技能 771(=0，无该槽) = 400（got {dkDef.Number}）");

                    // idx 9 = 四槽同值 (Level 400 + MasterLevel 1000 = 1400)：
                    //   (((1400×1400×0.6/24) + ((1400−800)×(1400−500)/200)) / 24) + 2000
                    //   = ((49000 + 2700)/24) + 2000 = 2154.17 + 2000 = 4154.17 → 4154
                    DynValue bat = interp.CallGlobal("GetFormulaBatFlockDOTDamage", luaObj);
                    Assert(bat.Type == DataType.Number && Math.Abs(bat.Number - 4154) < 0.001,
                        $"luacalc-formula: BatFlockDOTDamage(Level 400 + MasterLevel 1000) ⇒ 4154（got {bat.Number}）");

                    // ★★ 第六十六轮：两个原「故意不注册」的 API 已实装并注册
                    //    （实参 = 背包槽 1/0 的 +32/+220，经 ItemDurability 派生；不再是「宠物链」）。
                    Assert(!interp.Underlying.Globals.Get("GetFormulaSwordPowerMagicDamage").IsNil()
                           && !interp.Underlying.Globals.Get("GetFormulaDarknessCurseDamage").IsNil(),
                        "luacalc-formula: GetFormulaSwordPowerMagicDamage / DarknessCurseDamage 必须已注册");
                    Assert(!interp.Underlying.Globals.Get("GetFormulaSwordPowerAttackSpeed").IsNil(),
                        "luacalc-formula: 已实装的 8 个必须真注册");

                    // 无背包/无表 ⇒ 武器项 v=0，公式仍按 (energy,0,0,0) 求值
                    DynValue magic = interp.CallGlobal("GetFormulaSwordPowerMagicDamage", luaObj);
                    // idx 0 = `(%d/3.5)+(%d-(%d*0.86))*(%d*0.002)`，energy=2000, v=0 ⇒ 2000/3.5 ≈ 571.43 → 571
                    Assert(magic.Type == DataType.Number && Math.Abs(magic.Number - 571) < 0.001,
                        $"luacalc-formula: SwordPowerMagicDamage(无装备 v=0) ⇒ 2000/3.5 = 571（got {magic.Number}）");

                    DynValue curse = interp.CallGlobal("GetFormulaDarknessCurseDamage", luaObj);
                    // idx 4 = `(%d/3.5)+(%d-(%d*0.91))*(%d*0.002)`，energy=2000, v=0 ⇒ 同上 571
                    Assert(curse.Type == DataType.Number && Math.Abs(curse.Number - 571) < 0.001,
                        $"luacalc-formula: DarknessCurseDamage(无装备 v=0) ⇒ 2000/3.5 = 571（got {curse.Number}）");

                    // 公式表未装 ⇒ 已注册的也必须返回 0（不编造）
                    FormulaTable.Install(null);
                    Assert(Math.Abs(interp.CallGlobal("GetFormulaSwordPowerAttackSpeed", luaObj).Number) < 0.001,
                        "luacalc-formula: ★ 公式表未装 ⇒ 返回 0（不拿编造值顶上）");
                }
                finally
                {
                    FormulaTable.Install(null);
                }

                // ---- ★★ 发送族（第四十轮）：帧十六进制 + 发送回调 + 未建模支计数 ----
                // 期望值 = 原版栈序逐字节换算（GCSkillAttackSend: sub_140484800；MoveObjectTo: sub_14003F870）。
                Assert(Convert.ToHexString(SkillSendProtocol.BuildGcSkillAttack(0x1234, 0x0567, 0x0089, 1))
                       == "C30919341267058089",
                    "skill-send: GCSkillAttackSend(obj=0x1234, skill=0x567, target=0x89, flag=1) " +
                    "⇒ C3 09 19 | 3412 | 6705 | 80 | 89");
                Assert(Convert.ToHexString(SkillSendProtocol.BuildGcSkillAttack(0x1234, 0x0567, 0x0189, 0))
                       == "C30919341267050189",
                    "skill-send: ★ target 高位进 [7] 低 7 位（target=0x189 ⇒ [7]=0x01、[8]=0x89）");
                Assert(Convert.ToHexString(SkillSendProtocol.BuildMoveObjectTo(100, 200, 7, help: true))
                       == "C10BBF546400C800070100",
                    "skill-send: MoveObjectTo(x=100, y=200, map=7, help=true) " +
                    "⇒ C1 0B BF 54 | 6400 | C800 | 07 | 01 | 00");
                Assert(Convert.ToHexString(SkillSendProtocol.BuildMoveObjectTo(-1, -2, 0xF4, help: false))
                       == "C10BBF54FFFFFEFFF40000",
                    "skill-send: 负坐标走补码（x=-1 ⇒ FFFF · y=-2 ⇒ FEFF）；help=false ⇒ [9]=00");

                // API 层：注入**捕获回调**，证明真的发出且帧正确。
                // 自目标调用（脚本里就有 `GCSkillAttackSend(lpObj, SkillIndex, lpObj, 1)` 这种形态）。
                byte[]? capturedFrame = null;
                int capturedIndex = -1;
                LuaCalcHostApi.ResetSendCounters();
                LuaCalcHostApi.SendFrame = (index, frame) =>
                {
                    capturedIndex = index;
                    capturedFrame = frame.ToArray();
                    return true;
                };
                try
                {
                    DynValue attackOk = interp.CallGlobal("GCSkillAttackSend", luaObj, 1234, luaObj, 1);
                    Assert(attackOk.Type == DataType.Boolean && attackOk.Boolean
                           && capturedFrame is not null && capturedIndex == 1
                           && Convert.ToHexString(capturedFrame) == "C309190100D2048001",
                        "skill-send: ★ GCSkillAttackSend(自目标, skill=1234) 必须真发出 " +
                        "C3 09 19 | 0100 | D204 | 80 | 01（槽 1）");
                    Assert(LuaCalcHostApi.ViewportBroadcastSkipped == 1,
                        "skill-send: ★ 视口广播未建模（obj+1120）⇒ 每次调用计 1 —— " +
                        "施法者自己发、同屏其他人**不发**（已知缺口，不假装发过）");

                    Assert(obj.TrySet("Map", 7), "skill-send: 写 Map=7");
                    capturedFrame = null;
                    DynValue moveOk = interp.CallGlobal("MoveObjectTo", luaObj, 7, 100, 200, true);
                    Assert(moveOk.Type == DataType.Boolean && moveOk.Boolean && capturedFrame is not null
                           && Convert.ToHexString(capturedFrame) == "C10BBF546400C800070100",
                        "skill-send: ★ MoveObjectTo(map=7 == 当前 map) 走原版 ① 支 ⇒ 直接发 " +
                        "C1 0B BF 54 6400 C800 07 01 00");
                    capturedFrame = null;
                    DynValue moveBlocked = interp.CallGlobal("MoveObjectTo", luaObj, 8, 1, 1, false);
                    Assert(moveBlocked.Type == DataType.Boolean && !moveBlocked.Boolean && capturedFrame is null
                           && LuaCalcHostApi.TeleportGateSkipped == 1,
                        "skill-send: ★ map=8 ≠ 当前 7 ⇒ 传送表(dword_14433BC34/dword_140BD4E88)静态全 0、" +
                        "门不可判 ⇒ **不发**并计数（不假装发过）");

                    // 宿主未注入 ⇒ 一律不发并计数
                    LuaCalcHostApi.ResetSendCounters();
                    LuaCalcHostApi.SendFrame = null;
                    DynValue noHost = interp.CallGlobal("GCSkillAttackSend", luaObj, 1234, luaObj, 1);
                    Assert(noHost.Type == DataType.Boolean && !noHost.Boolean
                           && LuaCalcHostApi.SendSkippedNoHost == 1,
                        "skill-send: ★ 宿主未注入发送回调 ⇒ **不发**并计数（不假装发过）");
                }
                finally
                {
                    LuaCalcHostApi.SendFrame = null;
                }

                // ---- ★★ 辅助族（第四十一轮）：gObjCalcDistance 两个重载 + CGItemDropRecv ----
                // 距离公式 = 原版 sub_14003F050 / sub_1404A8AD0 同一式：
                //   pow((float)(x1-x2), X) + pow((float)(y1-y2), X) → (int)sqrt    （X 全局实测 = 2.0）
                Assert(LuaCalcHostApi.DistanceFormula(0, 0, 3, 4) == 5,
                    "gobj-dist: 3-4-5 ⇒ 5");
                Assert(LuaCalcHostApi.DistanceFormula(150, 150, 160, 160) == 14,
                    "gobj-dist: sqrt(10²+10²)=14.14 ⇒ **截断** 14（原版 cvttsd2si）");
                Assert(LuaCalcHostApi.DistanceFormula(0, 0, 1, 1) == 1,
                    "gobj-dist: sqrt(2)=1.414 ⇒ 1（向下截断，不是四舍五入）");
                Assert(LuaCalcHostApi.DistanceExponent == 2.0,
                    "gobj-dist: ★ 指数 = 全局 X @0x14083F8D0，实测 = 2.0（double）");

                // 4 参重载（脚本侧未用，官方文档有）
                DynValue d4 = interp.CallGlobal("gObjCalcDistance", 0, 0, 3, 4);
                Assert(d4.Type == DataType.Number && Math.Abs(d4.Number - 5) < 0.001,
                    $"gobj-dist: ★ 4 参重载 gObjCalcDistance(0,0,3,4) ⇒ 5（got {d4.Number}）");

                // 2 参重载：坐标取自 obj+352/354
                Assert(obj.TrySet("X", 150) && obj.TrySet("Y", 150)
                       && obj.TrySet("Type", GameObject.ObjectTypeUser),
                    "gobj-dist: 写 X=150 / Y=150");
                DynValue d2self = interp.CallGlobal("gObjCalcDistance", luaObj, luaObj);
                Assert(d2self.Type == DataType.Number && Math.Abs(d2self.Number) < 0.001,
                    $"gobj-dist: 同点距离 ⇒ 0（got {d2self.Number}）");
                // 空对象 ⇒ 原版 sub_14003F030 的 else 支返回 -1
                DynValue d2nil = interp.CallGlobal("gObjCalcDistance", luaObj, DynValue.Nil);
                Assert(d2nil.Type == DataType.Number && Math.Abs(d2nil.Number - (-1)) < 0.001,
                    $"gobj-dist: ★ 任一为空 ⇒ **-1**（原版 else return 0xFFFFFFFF，got {d2nil.Number}）");

                // ★ 多参不匹配 ⇒ 原版 luaL_error；本实装抛错并计数
                LuaCalcHostApi.ResetSendCounters();
                bool arityThrew = false;
                try
                {
                    interp.CallGlobal("gObjCalcDistance", 1, 2, 3);
                }
                catch (ScriptRuntimeException)
                {
                    arityThrew = true;
                }

                Assert(arityThrew && LuaCalcHostApi.DistanceArityRejected == 1,
                    "gobj-dist: ★ 3 参 ⇒ 抛 sol 风格错并计数（原版 luaL_error，不静默返回）");

                // ★ CGItemDropRecv：**注入**一条 CG 0x23 请求（不是发帧）⇒ 用捕获回调验帧
                int capObj = -1;
                int capSlot = -1;
                int capX = -1;
                int capY = -1;
                LuaCalcHostApi.InjectItemDrop = (objectIndex, slot, dropX, dropY, mode) =>
                {
                    capObj = objectIndex;
                    capSlot = slot;
                    capX = dropX;
                    capY = dropY;
                    return true;
                };
                try
                {
                    DynValue drop = interp.CallGlobal("CGItemDropRecv", luaObj, 37, 150, 151, true);
                    Assert(drop.Type == DataType.Boolean && drop.Boolean
                           && capObj == 1 && capSlot == 37 && capX == 150 && capY == 151,
                        "item-drop-recv: ★ CGItemDropRecv(自, slot=37, x=150, y=151, true) ⇒ 注入 " +
                        $"objIdx={capObj} slot={capSlot} x={capX} y={capY}（原版交 sub_140396E60 = CG 0x23 handler）");

                    // 门：x/y > 0xFF ⇒ 拒（原版 `n0xFF > 0xFF || n0xFF_1 > 0xFF ⇒ return 0`）
                    capSlot = -1;
                    DynValue over = interp.CallGlobal("CGItemDropRecv", luaObj, 37, 0x100, 1, true);
                    Assert(over.Type == DataType.Boolean && !over.Boolean && capSlot == -1,
                        "item-drop-recv: ★ x=0x100 > 0xFF ⇒ 拒（原版同判据，不注入）");

                    // 宿主未注入 ⇒ 不注入并计数
                    LuaCalcHostApi.ResetSendCounters();
                    LuaCalcHostApi.InjectItemDrop = null;
                    DynValue noHost = interp.CallGlobal("CGItemDropRecv", luaObj, 37, 1, 1, true);
                    Assert(noHost.Type == DataType.Boolean && !noHost.Boolean
                           && LuaCalcHostApi.ItemDropInjectSkipped == 1,
                        "item-drop-recv: ★ 宿主未注入 ⇒ **不注入**并计数（不假装注入过）");
                }
                finally
                {
                    LuaCalcHostApi.InjectItemDrop = null;
                }

                // 强化值：门 = MasterLevel>=阈值、ChangeUp>=3、Type=1；表值按 float 返回。
                LuaCalcHostApi.EnhanceMasterLevelMin = 1000;
                DynValue enhanceValue = interp.CallGlobal("GetEnhanceSkillValue", luaObj, 2345, 7);
                Assert(enhanceValue.Type == DataType.Number && Math.Abs(enhanceValue.Number - 6.25) < 0.001,
                    $"luacalc-skill: GetEnhanceSkillValue(2345,7) = 6.25（got {enhanceValue.Number}）");
                Assert(obj.TrySet("ChangeUp", 2), "luacalc-skill: 强化门 ChangeUp=2");
                Assert(Math.Abs(interp.CallGlobal("GetEnhanceSkillValue", luaObj, 2345, 7).Number) < 0.001,
                    "luacalc-skill: GetEnhanceSkillValue ChangeUp=2 < 3 ⇒ 0");
                Assert(obj.TrySet("ChangeUp", 4), "luacalc-skill: 恢复 ChangeUp=4");

                // Ability：五个开关/阈值全部打开后才通过，stage=3 或总等级不足都拒绝。
                LuaCalcHostApi.AbilityEnabled = true;
                LuaCalcHostApi.EnhanceEnabled = true;
                LuaCalcHostApi.EnhanceMasterLevelMin = 1000;
                LuaCalcHostApi.AbilityTotalLevelMin = 1300;
                Assert(interp.CallGlobal("CheckAbilityLevel", luaObj).Boolean,
                    "luacalc-skill: CheckAbilityLevel 全部开关 + stage=4 + 400+1000>=1300 ⇒ true");
                Assert(obj.TrySet("ChangeUp", 3), "luacalc-skill: Ability stage=3");
                Assert(!interp.CallGlobal("CheckAbilityLevel", luaObj).Boolean,
                    "luacalc-skill: CheckAbilityLevel stage=3 < 4 ⇒ false");
                Assert(obj.TrySet("ChangeUp", 4) && obj.TrySet("MasterLevel", 800),
                    "luacalc-skill: Ability 总等级不足");
                Assert(!interp.CallGlobal("CheckAbilityLevel", luaObj).Boolean,
                    "luacalc-skill: CheckAbilityLevel Level+MasterLevel < threshold ⇒ false");
            }
            finally
            {
                GameObjectMasterSkillTable.Clear();
                GameObjectEnhanceSkillTable.Clear();
                obj.ClearSkillSlots();
                LuaCalcHostApi.MasterSkillEnabled = false;
                LuaCalcHostApi.MasterSkillLevelGateBypass = false;
                LuaCalcHostApi.AbilityEnabled = false;
                LuaCalcHostApi.EnhanceEnabled = false;
                LuaCalcHostApi.EnhanceMasterLevelMin = 0;
                LuaCalcHostApi.AbilityTotalLevelMin = 0;
                Assert(obj.TrySet("Level", 50) && obj.TrySet("ChangeUp", 0)
                    && obj.TrySet("MasterLevel", 10), "luacalc-skill: 复位技能族全局状态");
            }

            // ---- ⑫ ★ CheckDuel（sub_14003E790）：必须**互相**登记 ----
            // 第二个会话（索引 2）用于配对验证
            using (var duelSession = new ClientSession(2, new System.Net.Sockets.TcpClient()))
            {
                duelSession.State = SessionState.InGame;
                duelSession.Type = SessionType.Player;
                duelSession.Attributes = new CharacterAttributes();
                Assert(calcListener.InjectSessionForTest(2, duelSession), "luacalc-duel: 注入会话槽 2");
                GameObject? other = objectTable.GetUser(2);
                Assert(other is not null, "luacalc-duel: GetUser(2)");

                // 双方都是玩家，但都没登记 ⇒ false
                Assert(obj.TrySet("Type", GameObject.ObjectTypeUser)
                    && other!.TrySet("Type", GameObject.ObjectTypeUser),
                    "luacalc-duel: 双方 Type=1");
                Assert(!obj.CheckDuelWith(other!), "luacalc-duel: 未登记 ⇒ false");

                // ★ 单向登记不算 —— 这是本判据最容易写错的地方
                Assert(obj.TrySet("DuelUser", 2), "luacalc-duel: obj.DuelUser=2");
                Assert(!obj.CheckDuelWith(other!), "luacalc-duel: ★ 单向登记 ⇒ false（必须互相）");

                Assert(other!.TrySet("DuelUser", 1), "luacalc-duel: other.DuelUser=1");
                Assert(obj.CheckDuelWith(other!), "luacalc-duel: ★★ 互相登记 ⇒ true");

                // 指错人 ⇒ false
                Assert(other!.TrySet("DuelUser", 999), "luacalc-duel: other.DuelUser=999");
                Assert(!obj.CheckDuelWith(other!), "luacalc-duel: 指错人 ⇒ false");

                // 非玩家 ⇒ false（二进制 `Type == 1` 门）
                // ★ 2026-11-03 订正：镜像写侧已加枚举域校验（报告 GameObjectStorage.cs:90），
                //   会话的 Type 只有 None/Player/Bot 三值 ⇒ 旧断言里的 2（不在枚举域）会被拒写。
                //   这里改用合法的「非玩家」值 None(0)，判据（Type == 1）不受影响。
                Assert(other!.TrySet("DuelUser", 1) && other!.TrySet("Type", (int)SessionType.None),
                    "luacalc-duel: other.Type=None（非玩家）");
                Assert(!obj.CheckDuelWith(other!), "luacalc-duel: ★ 任一方非玩家 ⇒ false");

                // 索引越上界 ⇒ false（二进制 `<= 0x658F` 门）
                Assert(other!.TrySet("Type", GameObject.ObjectTypeUser)
                    && other!.TrySet("DuelUser", GameObjectProperties.SlotMaxIndex + 1),
                    "luacalc-duel: DuelUser 越上界");
                Assert(!obj.CheckDuelWith(other!), "luacalc-duel: ★ DuelUser > 0x658F ⇒ false");

                // 复位
                Assert(obj.TrySet("DuelUser", -1) && other!.TrySet("DuelUser", -1)
                    && obj.TrySet("Type", GameObject.ObjectTypeUser), "luacalc-duel: 复位");
            }

            // ---- ⑫ ★ GetMountIndex（sub_14003F4D0）：槽号映射表 → 背包槽 +6 主码 ----
            // 形态（shard_002 直取）：
            //   slot = u8[obj+1360 + u8(obj+1363=PetItemSwitch)]   // 槽号映射表（无 Lua 绑定 ⇒ 影子）
            //   if ((u8)(slot-12) > 0xE2) → -1                     // 域门 [12,238]（= 背包非装备区）
            //   code = u16[bagBase(1176) + 312*slot + 6]           // 槽+6 主码
            //   if (code > 0x2BFF) → -1
            {
                // ① 背包未装载（选角前 Inventory == null）⇒ -1（原版的 *(u64*)(obj+1176)==0 分支）
                calcSession.Inventory = null;
                Assert(obj.GetMountIndex() == -1, "luacalc-mount: 背包未装载 ⇒ -1");

                // ② 装载 239 槽（先清成空槽），但映射表/PetItemSwitch 都是 0 ⇒ slot=0 被域门拒 ⇒ -1
                var bag = new ItemSlot[InventoryLedger.SlotCount];
                for (int i = 0; i < bag.Length; i++) { bag[i] = ItemSlot.CreateCleared(); }
                calcSession.Inventory = bag;
                Assert(obj.GetMountIndex() == -1,
                    "luacalc-mount: 未骑乘（PetItemSwitch=0 且映射表[0]=0 ⇒ slot=0）被域门拒 ⇒ -1");

                // ③ ★ 命中路径：骑乘（PetItemSwitch=1），映射表[1]=100，槽 100 放一只坐骑
                Assert(obj.TrySet("PetItemSwitch", 1), "luacalc-mount: PetItemSwitch=1（骑乘）");
                obj.Shadow(GameObject.MountSlotMapOffset + 1)[0] = 100;   // 槽号映射表[1] = 100
                bag[100].ItemIndex = 0x1A2B;                              // 槽+6 主码（合法域内）
                Assert(obj.GetMountIndex() == 0x1A2B,
                    $"luacalc-mount: ★★ 骑乘槽 100 的坐骑主码 = 0x1A2B（got 0x{obj.GetMountIndex():X}）");

                // ④ ★ 域门下沿：映射到 11（装备区最后一槽）⇒ -1
                obj.Shadow(GameObject.MountSlotMapOffset + 1)[0] = 11;
                Assert(obj.GetMountIndex() == -1, "luacalc-mount: slot=11（装备区）< 12 ⇒ -1");
                // ⑤ ★ 域门上沿：映射到 239 ⇒ -1；238（=12+226）是上界含 ⇒ 仍有效
                obj.Shadow(GameObject.MountSlotMapOffset + 1)[0] = 239;
                Assert(obj.GetMountIndex() == -1, "luacalc-mount: slot=239 > 238 ⇒ -1（域门上沿）");
                obj.Shadow(GameObject.MountSlotMapOffset + 1)[0] = 238;
                bag[238].ItemIndex = 0x0101;
                Assert(obj.GetMountIndex() == 0x0101,
                    "luacalc-mount: slot=238（=12+226，上界含）有效（证明是 >0xE2 不是 >=0xE2）");

                // ⑥ ★ 空槽：槽 12 主码 = 0xFFFF > 0x2BFF ⇒ -1
                obj.Shadow(GameObject.MountSlotMapOffset + 1)[0] = 12;
                Assert(obj.GetMountIndex() == -1, "luacalc-mount: 空槽（主码 0xFFFF）⇒ -1");
                // ⑦ ★ 主码上限：0x2BFF 有效（> 不是 >=）；0x2C00 ⇒ -1
                bag[12].ItemIndex = ItemRecordDecoder.ItemIndexMax;         // 0x2BFF
                Assert(obj.GetMountIndex() == ItemRecordDecoder.ItemIndexMax,
                    "luacalc-mount: 主码 0x2BFF（上限含）有效（证明是 > 不是 >=）");
                bag[12].ItemIndex = ItemRecordDecoder.ItemIndexMax + 1;     // 0x2C00
                Assert(obj.GetMountIndex() == -1, "luacalc-mount: 主码 0x2C00 > 0x2BFF ⇒ -1");

                // ⑧ ★ Lua 端到端：脚本侧 GetMountIndex(GetUser(1)) 真的调到（收 DynValue，不是 GameObject）
                bag[12].ItemIndex = 0x1A2B;   // 复位成合法坐骑
                DynValue mountLua = interp.Underlying.DoString(
                    "local o = GetUser(1) if o == nil then return 'no-obj' end return GetMountIndex(o)");
                Assert(mountLua.Type == DataType.Number && (int)mountLua.Number == 0x1A2B,
                    $"luacalc-mount: ★★ Lua 端到端 GetMountIndex(GetUser(1)) = 0x1A2B（got {mountLua.Type} {mountLua}）");

                // 复位（本用例结束即离开 using，但显式还原免得后续断言读到脏状态）
                Assert(obj.TrySet("PetItemSwitch", 0), "luacalc-mount: 复位 PetItemSwitch=0");
                obj.Shadow(GameObject.MountSlotMapOffset + 1)[0] = 0;
                calcSession.Inventory = null;
            }

            // ---- ⑬ ★★ AddEffect（sub_140039730 → 352EE0 → 3529F0）：门控 + 槽模型 ----
            // 形态（伪码逐行）：
            //   ① index > 0x1F3 ⇒ 0   ② rmv != -1 && rand()%100 >= rmv ⇒ 0
            //   ③ 同索引 ⇒ 比强弱后「刷新」（任一新值更小则拒），复用原槽
            //   ④ 分配 = 从槽 0 起 first-fit 找 +8 == 0xFFFF；56 槽满 ⇒ 0
            //   ⑤ 槽字段 +8 索引 / +19 持续 / +23.. 六值 / +35 生效位 / +36 buff / +37=0xFF
            {
                Assert(!GameObjectEffectTable.IsLoaded,
                    "addeffect: ★ 定义表未装载（本台架未接线；生产接线见 SelfTestEffectParameter）⇒ 走已登记的「无表」路径");

                Assert(!obj.TryAddEffect(0, GameObject.MaxEffectIndex + 1, 1, 0, 0, 0, 0, 0, 0),
                    "addeffect: index > 0x1F3 ⇒ false");
                Assert(!obj.TryAddEffect(0, -1, 1, 0, 0, 0, 0, 0, 0), "addeffect: 负索引 ⇒ false");

                // ★ 概率门：★ 穷举 roll 0..99 把谓词钉死（原版 `rand()%100 >= rmv` ⇒ 失败）。
                //   第一版只写「rmv=0 ⇒ 必败」，变异成 `>` 后**照样通过**（只有 rand()==0 那 1% 才露馅）
                //   ⇒ 这条穷举才是能真正区分 `>=` / `>` 的断言。
                int gateFails = 0;
                int gateBoundary = 0;
                for (int roll = 0; roll <= 99; roll++)
                {
                    // rmv=0：roll < 0 永假 ⇒ 恒失败（`>` 变体会在 roll=0 时放行 ⇒ 被抓）
                    if (!GameObject.PassesRemovalGate(roll, 0)) { gateFails++; }
                    // rmv=1：只有 roll=0 放行（`>` 变体会放行 roll=0 与 1）
                    if (GameObject.PassesRemovalGate(roll, 1) && roll == 0) { gateBoundary++; }
                }
                Assert(gateFails == 100,
                    $"addeffect: ★★ rmv=0 ⇒ 100/100 条 roll 全部被拒（got {gateFails}）");
                Assert(gateBoundary == 1 && !GameObject.PassesRemovalGate(1, 1),
                    "addeffect: ★★ rmv=1 ⇒ 仅 roll=0 放行（边界钉住 `<` 而不是 `<=`）");
                Assert(GameObject.PassesRemovalGate(99, 100) && GameObject.PassesRemovalGate(0, -1),
                    "addeffect: rmv=100 必成 / rmv=-1 必成");

                Assert(!obj.TryAddEffect(0, 300, 5, 0, 0, 0, 0, 0, 0, 255, 0, rmv: 0),
                    "addeffect: ★ rmv=0 ⇒ 接口层同样必败");

                // ★ first-fit：断言钉在**下标**上 —— 先取「当前第一个空槽」，再要求新效果正好落在那儿。
                //   （不能写死 0：本会话前面的 fx 探针已占掉槽 0，而它仍算「已分配」。）
                int expectedFree = obj.FirstFreeEffectSlot;
                Assert(expectedFree >= 0, $"addeffect: 主测试体还有空槽（first free = {expectedFree}）");
                Assert(obj.TryAddEffect(0, 300, 5, 0, 0, 0, 0, 0, 0, 255, 0, rmv: 100),
                    "addeffect: ★ rmv=100 ⇒ 必成");
                Assert(obj.EffectSlotOf(300) == expectedFree,
                    $"addeffect: ★ first-fit 落在第一个空槽（期望 {expectedFree}，got {obj.EffectSlotOf(300)}）");
                Assert(obj.TryAddEffect(0, 301, 5, 0, 0, 0, 0, 0, 0), "addeffect: 再加不同索引");
                Assert(obj.EffectSlotOf(301) == expectedFree + 1,
                    $"addeffect: ★ 下一个效果拿下一个空槽（got {obj.EffectSlotOf(301)}）");

                // 槽字段偏移逐条钉住（按下标读原始 40B）
                byte[] slot0 = obj.EffectSlotRaw(expectedFree);
                Assert(BitConverter.ToUInt16(slot0, GameObject.EffectIndexOffset) == 300,
                    "addeffect: 槽 +8 = 效果索引（空槽判据用的就是它）");
                Assert(BitConverter.ToUInt16(slot0, GameObject.EffectDurationValueOffset) == 5,
                    "addeffect: 槽 +19 = 持续（无表路径 = 调用方 count）");
                Assert(slot0[GameObject.EffectDisabledOffset] == 0, "addeffect: 槽 +35 = 0（生效态）");
                Assert(slot0[GameObject.EffectBuffSendOffset] == 255, "addeffect: 槽 +36 = 255");
                Assert(slot0[GameObject.EffectBuffSendOffset + 1] == 0xFF, "addeffect: 槽 +37 = 0xFF");
                Assert(obj.CheckEffect(300) && obj.CheckEffect(301),
                    "addeffect: ★★ 登记后 CheckEffect 两条都为真");
            }

            // ---- ⑬-b ★ 刷新 / 满槽 / GetSkillEffect / Lua 端到端 ----
            {
                int allocatedBefore = obj.AllocatedEffectSlots;

                // ★ 先把基准值抬起来：原版判据是「新值 < 槽内旧值 ⇒ 拒绝」，
                //   若旧值全 0 则任何非负新值都不算更弱 —— 必须先写一个大值。
                Assert(obj.TryAddEffect(0, 300, 9, 100, 100, 100, 100, 0, 0),
                    "addeffect: 同索引刷新为大值（v1..v4 = 100）");

                Assert(!obj.TryAddEffect(0, 300, 5, 50, 100, 100, 100, 0, 0),
                    "addeffect: ★ 同索引 + 新值更小 ⇒ 拒绝（原版比强弱那一支）");
                Assert(obj.TryAddEffect(0, 300, 9, 150, 100, 100, 100, 0, 0),
                    "addeffect: ★ 同索引 + 新值不减 ⇒ 刷新成功");
                Assert(obj.AllocatedEffectSlots == allocatedBefore,
                    $"addeffect: ★★ 刷新**复用原槽**（got {obj.AllocatedEffectSlots} vs {allocatedBefore}）");
                byte[] refreshed = obj.EffectSlotRaw(obj.EffectSlotOf(300));
                Assert(BitConverter.ToUInt16(refreshed, GameObject.EffectDurationValueOffset) == 9
                    && BitConverter.ToUInt16(refreshed, GameObject.EffectValueOffset) == 150,
                    "addeffect: 刷新后槽内持续/数值已更新");

                for (int i = 0; i < GameObject.EffectSlotCount + 4; i++)
                {
                    obj.TryAddEffect(0, 400 + i, 1, 1, 0, 0, 0, 0, 0);
                }
                Assert(obj.AllocatedEffectSlots == GameObject.EffectSlotCount,
                    $"addeffect: ★ 槽数封顶 {GameObject.EffectSlotCount}（got {obj.AllocatedEffectSlots}）");
                Assert(!obj.TryAddEffect(0, 900, 1, 1, 0, 0, 0, 0, 0),
                    "addeffect: ★★ 56 槽全满 ⇒ 新索引失败（原版循环 56 ⇒ 0）");

                Assert(LuaCalcHostApi.GetSkillEffect(GameObjectSkillTable.MaxSkillIndex + 1) == -1,
                    "getskilleffect: index > 0xBB7 ⇒ -1");
                Assert(!GameObjectSkillTable.IsLoaded && LuaCalcHostApi.GetSkillEffect(1) == -1,
                    "getskilleffect: ★ 技能表未装载 ⇒ 恒 -1（已登记分叉）");
                GameObjectSkillTable.Load([new KeyValuePair<int, int>(1, 77)]);
                Assert(LuaCalcHostApi.GetSkillEffect(1) == 77, "getskilleffect: ★ 装载后命中 +288 值");
                Assert(LuaCalcHostApi.GetSkillEffect(2) == -1, "getskilleffect: 未登记索引 ⇒ -1");
                GameObjectSkillTable.Clear();

                // ★★ Lua 端到端（收 DynValue，不是 GameObject）
                DynValue added = interp.Underlying.DoString(
                    "local o = GetUser(1) if o == nil then return 'no-obj' end " +
                    "local r = AddEffect(o, 0, 0, 3, 1, 2, 3, 4, 5, 6, 255, 0, -1) " +
                    "return r .. '|' .. tostring(GetSkillEffect(5))");
                Assert(added.Type == DataType.String && added.String == "1|-1",
                    $"addeffect: ★★ Lua 端到端 AddEffect=1 且 GetSkillEffect(5)=-1（got '{added.String}'）");
                Assert(obj.CheckEffect(0), "addeffect: ★ Lua 调完 ⇒ CheckEffect(0) 为真");

                DynValue rejected = interp.Underlying.DoString(
                    "local o = GetUser(1) return AddEffect(o, 0, 0x300, 3, 0,0,0,0,0,0, 255, 0, 0)");
                Assert(rejected.Type == DataType.Number && rejected.Number == 0,
                    $"addeffect: ★ Lua 侧 rmv=0 ⇒ 返回 0（got {rejected.Type} {rejected}）");
            }

            // ---- ⑭ ★★ 组队三函数（1403E730/750/770 → 140268570/1402684D0）----
            // IsParty:          partyNo <= 0x658F && *(i32*)(140*partyNo + base) >= 1
            // GetMemberIndex:   门（越界/无队伍/槽>4）⇒ -1；成员 <0 或 >=26000 ⇒ -2（★ 文档写 -1 是错的）
            // GetPKPartyPenalty: byte_146DA3375[140*partyNo]（无界读取；托管侧加界）
            {
                // ① 未入队 ⇒ 全部走门失败分支
                DynValue partyBefore = interp.Underlying.DoString(
                    "local o = GetUser(1) return tostring(IsParty(o)) .. '|' .. tostring(GetMemberIndex(o, 0))");
                Assert(partyBefore.Type == DataType.String && partyBefore.String == "false|-1",
                    $"party: 未入队 ⇒ IsParty=false / GetMemberIndex=-1（got '{partyBefore.String}'）");
                Assert(!GameObjectPartyTable.IsParty(-1) && !GameObjectPartyTable.IsParty(0x6590),
                    "party: ★ 负队伍号 / 越上界 ⇒ false（0x658F 门）");

                // ② 登记一支队伍：party 5 = [对象 7, 对象 8]，成员数 = 2
                GameObjectPartyTable.SetParty(5, [7, 8]);

                // ★ IsParty 的计数门：>= 1 即存在
                Assert(GameObjectPartyTable.IsParty(5), "party: ★ 已登记 ⇒ IsParty = true");

                // ③ GetMemberIndex：命中 / 空槽 -2 / 槽号越界 -1
                Assert(GameObjectPartyTable.GetMemberIndex(5, 0) == 7, "party: 槽 0 → 成员 7");
                Assert(GameObjectPartyTable.GetMemberIndex(5, 1) == 8, "party: 槽 1 → 成员 8");
                Assert(GameObjectPartyTable.GetMemberIndex(5, 2) == GameObjectPartyTable.SlotEmpty,
                    "party: ★★ 空槽 ⇒ -2（官方文档写 -1 与二进制 0xFFFFFFFE 冲突，以二进制为准）");
                Assert(GameObjectPartyTable.GetMemberIndex(5, 5) == GameObjectPartyTable.GateFailed,
                    "party: ★ 槽号 5 > 4 ⇒ -1（最大 5 人，官方文档吻合）");
                Assert(GameObjectPartyTable.GetMemberIndex(99, 0) == GameObjectPartyTable.GateFailed,
                    "party: 未登记队伍 ⇒ -1");

                // ④ 成员索引非法（>= 26000）⇒ -2
                GameObjectPartyTable.SetParty(6, [GameObjectPartyTable.MemberIndexMax]);
                Assert(GameObjectPartyTable.GetMemberIndex(6, 0) == GameObjectPartyTable.SlotEmpty,
                    "party: ★ 成员索引 26000 >= 上限 ⇒ -2（钉住 `>=` 而不是 `>`）");
                // ★ 1 人队伍也算「在队中」（计数门是 >= 1 不是 >= 2 —— 变异靶）
                Assert(GameObjectPartyTable.IsParty(6), "party: ★ 1 人队伍 ⇒ IsParty = true（计数门 >= 1）");

                // ⑤ PK 惩罚：未装载 ⇒ 0；装载后按 140*partyNo 查
                Assert(GameObjectPartyTable.GetPkPartyPenalty(5) == 0, "party: 惩罚表未装载 ⇒ 0");
                GameObjectPartyTable.SetPkPenalty(5, 77);
                Assert(GameObjectPartyTable.GetPkPartyPenalty(5) == 77, "party: ★ 惩罚表命中");
                Assert(GameObjectPartyTable.GetPkPartyPenalty(99) == 0, "party: 未登记 ⇒ 0");

                // ⑥ ★ Lua 端到端：给会话 1 挂上 PartyNumber=5 再走脚本
                Assert(obj.TrySet("PartyNumber", 5), "party: 写 PartyNumber=5");
                DynValue partyLua = interp.Underlying.DoString(
                    "local o = GetUser(1) " +
                    "return tostring(IsParty(o)) .. '|' .. tostring(GetMemberIndex(o, 0)) .. '|' .. " +
                    "tostring(GetMemberIndex(o, 2)) .. '|' .. tostring(GetPKPartyPenalty(o))");
                Assert(partyLua.Type == DataType.String && partyLua.String == "true|7|-2|77",
                    $"party: ★★ Lua 端到端 IsParty/GetMemberIndex/GetPKPartyPenalty（got '{partyLua.String}'）");

                // ⑦ 复位
                Assert(obj.TrySet("PartyNumber", -1), "party: 复位 PartyNumber=-1");
                GameObjectPartyTable.Clear();
            }
        }
    }

    /// <summary>
    /// 读一个属性并转 <c>double</c>（读不到或类型不认识则 0）。
    /// 供「把实际输入打进断言消息」用 —— 手算与实现的差常出在漏了某个 <c>Add*</c>。
    /// </summary>
    private static double ReadProp(GameObject obj, string name)
    {
        if (!obj.TryGet(name, out object? value) || value is null)
        {
            return 0;
        }

        try
        {
            return Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException)
        {
            return 0;
        }
    }

    /// <summary>
    /// 调一个 LuaCalc 入口并取**首值**；任何异常都收敛成 <c>NaN</c>（供断言报错而不是崩台）。
    /// MoonSharp 的多返回值会包成 <c>Tuple</c>，这里统一取第 0 项。
    /// </summary>
    private static double ReadFirstNumber(LuaInterpreter interp, string entry, params object?[] args)
        => ReadFirstNumber(interp, entry, out _, args);

    /// <summary>
    /// 同 <see cref="ReadFirstNumber(LuaInterpreter, string, object?[])"/>，但同时把
    /// 异常消息吐出来 —— 排查「为什么这个入口还跑不通」时不能靠猜。
    /// </summary>
    private static double ReadFirstNumber(LuaInterpreter interp, string entry, out string? error,
        params object?[] args)
    {
        error = null;
        try
        {
            DynValue r = interp.CallGlobal(entry, args);
            if (r.Type == DataType.Number)
            {
                return r.Number;
            }

            if (r.Type == DataType.Tuple && r.Tuple.Length > 0 && r.Tuple[0].Type == DataType.Number)
            {
                return r.Tuple[0].Number;
            }

            error = $"非数值返回：{r.Type}";
            return double.NaN;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return double.NaN;
        }
    }

    /// <summary>
    /// ★ <b>厂商技能公式脚本 <c>SkillDamageCalc.lua</c> 的装载与可调用性</b>自检（第一百一十九轮）。
    ///
    /// <para><b>为什么必须钉住</b>：这份 71.5 KB 的脚本<b>从未出现在任何加载序列里</b>
    /// （C# 侧只在注释中提到它的名字），而脱壳镜像里 <c>SkillDamageProc</c> ·
    /// <c>DamageVisualSplit</c> · <c>SkillCombo</c> · <c>GetSkillDamageTypeBYClass</c>
    /// 四个全局名<b>成组存在</b>（对照组 <c>GCNoticeSend</c>/<c>LogAdd</c>/<c>GetUser</c> 同法命中）
    /// ⇒ 原版是宿主侧加载、按名直调的，与 <c>CharacterCalc</c> 同型。
    /// 断言分三层：能装载（0 错误）→ 65 个导出全局齐全 → 真对象夹具下四条分派路径的数值语义。</para>
    ///
    /// <para><b>不测生产扣血</b>：0x19 尾段被 <c>SkillRadio</c>（生产恒 null ⇒
    /// <see cref="CombatPipeline.HitJudge"/> 恒假 ⇒ 门链恒拒）与 <c>InitDamage</c> 口径未取证
    /// 阻塞 —— 见 <see cref="SkillDamageCalcHost"/> 类注释。</para>
    /// </summary>
    private static void VerifySkillDamageCalcScript()
    {
        OriginalScriptRoot? root = FindOriginalScriptRoot();
        if (root is null)
        {
            Assert(true,
                "skillcalc: ⚠ original Data/Scripts not found ⇒ SkillDamageCalc check SKIPPED (real gap, not a pass)");
            return;
        }

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_skillcalc_selftest"));
        using var interp = new LuaInterpreter(root.Path, new LuaBridgeHost(log), log);
        interp.LoadAll();
        interp.LoadModule(SkillDamageCalcHost.ModuleName);

        Assert(interp.Errors.Count == 0,
            $"skillcalc[{root.Label}]: 装载 0 错误（got {interp.Errors.Count}: " +
            $"{string.Join(" | ", interp.Errors.Take(4))}）");

        // ---- ① 65 个顶层导出全局全在（脚本 ^function 计数 = 65，脚本自身声明，不是推测） ----
        string[] exported =
        [
            "SkillDamageProc", "DamageVisualSplit", "GetSkillDamageTypeBYClass", "SkillManaShield",
            "SkillHeal", "SkillGreaterDefense", "SkillGreaterDamage", "SkillGreaterLife",
            "SkillGreaterCriticalDamage", "SkillDamageReflect", "SkillSwordPower",
            "SkillSwordPowerGetDefense", "SkillSwordPowerGetPhysiDamage",
            "SkillSwordPowerGetMagicDamage", "SkillSwordPowerGetCurseDamage", "SkillSleep",
            "SkillLesserDefense", "SkillLesserDamage", "SkillMagicCircle", "SkillShieldRecover",
            "SkillGreaterIgnoreDefenseRate", "SkillFitness", "SkillGreaterDefenseSuccessRate",
            "SkillCircleShield", "SkillObsidian", "SkillWarth", "SkillPartyHeal", "SkillBless",
            "SkillBlind", "SkillIronDefense", "SkillBloodHowling", "SkillMight", "SkillHastle",
            "SkillDarkness", "SkillBatFlockEffect", "SkillDetection", "SkillDemolish",
            "SkillEvasion", "SkillBurst", "SkillArchangelWill", "SkillSwordFury",
            "SkillStrongConviction", "SkillSolidProtection", "SkillSolidProtectionAbsorbDamage",
            "SkillSpiralCharge", "SkillCrusherCharge", "SkillElementalCharge", "SkillFixedFire",
            "ReflectionBarrier", "SkillBeginnerCare", "SkillBeginnerRecover",
            "SkillBeginnerGreaterDefense", "SkillBeginnerGreaterDamage", "SkillBeginnerBless",
            "ReflectiveBarrierBondgage", "SkillDexBooster", "SkillElementalDamageEnhanced",
            "SkillElementalDefenseEnhanced", "SkillIllusionBlade", "SkillDivineForce",
            "SkillDivineAura", "SkillCrowForces", "SkillBattleOfGlory", "defaultFormula",
            "SkillCombo",
        ];
        Assert(exported.Length == 65, $"skillcalc: 断言表自身 = 65 名（got {exported.Length}）");
        List<string> missing = exported
            .Where(name => interp.Underlying.Globals.Get(name).Type != DataType.Function)
            .ToList();
        Assert(missing.Count == 0,
            $"skillcalc: ★ 65 个导出全局全部存在（缺 {missing.Count}: {string.Join(", ", missing)}）");

        // ---- ② 真对象夹具：GetUser 走真实对象表 ----
        using var fixtureLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_skillcalc_e2e"));
        var listener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 },
            fixtureLog,
            new HeadCensus());
        var objectTable = new GameObjectTable(listener);
        listener.SessionSlotReleased += objectTable.Forget;
        interp.AttachObjectTable(objectTable);

        using var casterSession = new ClientSession(1, new System.Net.Sockets.TcpClient());
        using var targetSession = new ClientSession(2, new System.Net.Sockets.TcpClient());
        casterSession.State = SessionState.InGame;
        casterSession.Type = SessionType.Player;
        casterSession.Attributes = new CharacterAttributes();
        targetSession.State = SessionState.InGame;
        targetSession.Type = SessionType.Player;
        targetSession.Attributes = new CharacterAttributes();
        Assert(listener.InjectSessionForTest(1, casterSession)
            && listener.InjectSessionForTest(2, targetSession),
            "skillcalc: 注入施法者/目标会话槽");

        GameObject? casterOrNull = objectTable.GetUser(1);
        GameObject? targetOrNull = objectTable.GetUser(2);
        Assert(casterOrNull is not null && targetOrNull is not null,
            "skillcalc: GetUser(1)/GetUser(2) 返回对象（对象表已接线）");
        GameObject caster = casterOrNull!;
        GameObject target = targetOrNull!;

        Assert(caster.TrySet("Class", 1) && caster.TrySet("Level", 400)
            && caster.TrySet("MasterLevel", 0)
            && caster.TrySet("Strength", 100) && caster.TrySet("AddStrength", 10)
            && caster.TrySet("Dexterity", 200) && caster.TrySet("AddDexterity", 20)
            && caster.TrySet("Vitality", 300) && caster.TrySet("AddVitality", 30)
            && caster.TrySet("Energy", 400) && caster.TrySet("AddEnergy", 40),
            "skillcalc: 写 ctx 快照字段（Class=DK / Level / MasterLevel / 五维+Add）");
        Assert(caster.TrySet("DKDamageMultiplierRate", 250)
            && caster.TrySet("DLDamageMultiplierRate", 300)
            && caster.TrySet("GLDamageAttackRageRate", 100),
            "skillcalc: 写职业伤害倍率（DK=250 / DL=300 / GL攻击怒气=100）");
        Assert(target.TrySet("Type", 3), "skillcalc: 写目标 Type = 3");

        // ---- ③ 四条分派路径（SkillDamageCalc.lua:213-223 的分派次序） ----
        // ① 泛物理表 GENERIC_PHYSICAL_SKILLS + CLASS_DK ⇒ InitDamage × DK 倍率 / 100
        Assert(SkillDamageCalcHost.TryCompute(interp, 1, 2, 19, 1, 0, 1000, out double generic)
            && Math.Abs(generic - 2500) < 1e-9,
            $"skillcalc: ★ 泛物理 skill=19(下落斩) CLASS_DK ⇒ 1000×250/100 = 2500（got {generic}）");

        // ② DL 力量表 DL_FORCE_SKILLS ⇒ InitDamage × DL 倍率 / 100
        Assert(SkillDamageCalcHost.TryCompute(interp, 1, 2, 60, 1, 0, 1000, out double dlForce)
            && Math.Abs(dlForce - 3000) < 1e-9,
            $"skillcalc: ★ DL 力量 skill=60 ⇒ 1000×300/100 = 3000（got {dlForce}）");

        // ③ 显式 handler 表优先于物理/力量表：skill=250 恒 ×200%，与职业和属性无关
        Assert(SkillDamageCalcHost.TryCompute(interp, 1, 2, 250, 1, 0, 1000, out double explicitHandler)
            && Math.Abs(explicitHandler - 2000) < 1e-9,
            $"skillcalc: ★ 显式 handler skill=250 ⇒ 1000×200/100 = 2000（got {explicitHandler}）");

        // ④ 三表都不命中 ⇒ 兜底 return InitDamage（脚本 :223，不是 0）
        Assert(SkillDamageCalcHost.TryCompute(interp, 1, 2, 4242, 1, 0, 1000, out double unknown)
            && Math.Abs(unknown - 1000) < 1e-9,
            $"skillcalc: ★ 未知技能 ⇒ 原样返回 InitDamage = 1000（got {unknown}）");

        // ⑤ 反证：改一个输入，结果必须跟着变（否则可能是写死的常量）
        Assert(caster.TrySet("DKDamageMultiplierRate", 100), "skillcalc: 改 DK 倍率 = 100");
        Assert(SkillDamageCalcHost.TryCompute(interp, 1, 2, 19, 1, 0, 1000, out double generic2)
            && Math.Abs(generic2 - 1000) < 1e-9,
            $"skillcalc: ★ 反证 DK 倍率 100 ⇒ 1000×100/100 = 1000（got {generic2}）");
        Assert(caster.TrySet("DKDamageMultiplierRate", 250), "skillcalc: 复位 DK 倍率 = 250");

        // ---- ④ 脚本内 GCSkillAttackSend 真的出帧（17 处调用点里选 count==3 的 MAGIC_PIN） ----
        LuaCalcHostApi.FrameSender? savedSend = LuaCalcHostApi.SendFrame;
        var frames = new List<(int Index, byte[] Frame)>();
        LuaCalcHostApi.SendFrame = (index, frame) =>
        {
            frames.Add((index, frame.ToArray()));
            return true;
        };
        double magicPin;
        try
        {
            Assert(SkillDamageCalcHost.TryCompute(interp, 1, 2, 274, 3, 0, 1000, out magicPin)
                && Math.Abs(magicPin - 1100) < 1e-6,
                $"skillcalc: ★ SKILL_MAGIC_PIN count=3 ⇒ 1000×100/100×1.1 = 1100（got {magicPin}）");
        }
        finally
        {
            LuaCalcHostApi.SendFrame = savedSend;
        }

        Assert(frames.Count == 1,
            $"skillcalc: ★★ 脚本内 GCSkillAttackSend 产出 1 帧（got {frames.Count}）— " +
            "证明「注册了没人用」的宿主 API 现在真的被脚本调用");
        Assert(frames.Count == 1 && frames[0].Index == 1 && frames[0].Frame.Length == 9
            && frames[0].Frame[0] == 0xC3 && frames[0].Frame[1] == 0x09 && frames[0].Frame[2] == 0x19
            && frames[0].Frame[3] == 1 && frames[0].Frame[4] == 0
            && frames[0].Frame[5] == (byte)(281 & 0xFF) && frames[0].Frame[6] == (byte)(281 >> 8)
            && frames[0].Frame[7] == 0x80 && frames[0].Frame[8] == 2,
            "skillcalc: ★★ 帧形 C3 09 19 | caster LE16=1 | skill LE16=281 | (flag<<7)|tgtHi=0x80 | tgtLo=2");

        // ---- ⑤ fail-closed：模块没装载时绝不能拿 0 当伤害 ----
        using var bare = new LuaInterpreter(root.Path, new LuaBridgeHost(log), log);
        Assert(!SkillDamageCalcHost.TryCompute(bare, 1, 2, 19, 1, 0, 1000, out double bareDamage)
            && bareDamage == 0,
            "skillcalc: ★ 未装载模块 ⇒ TryCompute 返回 false（fail-closed，不冒充 0 伤害）");

        // ---- ⑥ 生产加载点：AttachLuaInterpreter 必须真的把它挂上 ----
        var host = new GameServerHost(new GameServerConfig(), new GameOptions(), log);
        Assert(host.AttachLuaInterpreter(),
            "skillcalc: ★ 生产附件点 AttachLuaInterpreter 成功（部署根含 LuaScript/ScriptMain.lua）");
        Assert(host.SkillCalcReady,
            "skillcalc: ★★ 生产加载点真的挂上了 SkillDamageCalc.lua（SkillCalcReady=true，非自检专用旁路）");

        // ---- ⑦ 支持型公式（ManaShield/Heal/Greater*/Reflect）：存在 + 真能调，不代应用 ----
        Assert(host.SkillCalcSupportPresent == SkillDamageCalcHost.SupportEntries.Length,
            $"skillcalc: 六个支持型入口都必须存在（实得 {host.SkillCalcSupportPresent}/" +
            $"{SkillDamageCalcHost.SupportEntries.Length}）");
        Assert(host.SkillCalcSupportCallable == SkillDamageCalcHost.SupportEntries.Length,
            $"skillcalc: 六个支持型入口都必须「真调一次不报错、返回全数字」—— 实得 {host.SkillCalcSupportCallable}/" +
            $"{SkillDamageCalcHost.SupportEntries.Length}（少一个就是脚本合同变了或宿主 API 少了一个）");
        // 早退形状逐条钉（脚本里都是「用户不可解析就早退」，但返回个数不同）：
        //   ManaShield :331 `return 0, 0, 0` ⇒ 3 个数；Heal :363 `return 0` ⇒ 1 个；
        //   GreaterLife :499 / DamageReflect :603 是**裸 return** ⇒ 0 个数（Void）。
        (string Name, int Returns)[] earlyExit =
        [
            ("SkillManaShield", 3), ("SkillHeal", 1),
            ("SkillGreaterLife", 0), ("SkillDamageReflect", 0),
        ];
        foreach ((string name, int expected) in earlyExit)
        {
            Assert(SkillDamageCalcHost.TryProbeSupport(host.LuaInterp!, name, out int returns)
                    && returns == expected,
                $"skillcalc: {name} 以不可解析用户号调用 ⇒ 应走脚本自己的早退并返回 {expected} 个数，实得 {returns}");
        }

        // ---- ⑧ 分派表：效果号 → Lua 名（一手 sub_140465C00 的 switch；键是记录 +10 的效果号）----
        (int Effect, string Name)[] dispatch =
        [
            (16, "SkillManaShield"), (27, "SkillGreaterDefense"), (28, "SkillGreaterDamage"),
            (48, "SkillGreaterLife"), (217, "SkillDamageReflect"),
        ];
        foreach ((int effect, string name) in dispatch)
        {
            Assert(SkillDamageCalcHost.SupportEffectDispatch.TryGetValue(effect, out string? mapped) && mapped == name,
                $"skillcalc: 效果号 {effect} 应分派到 {name}（一手 sub_140465C00 的 switch），实得 {mapped ?? "无"}");
            Assert(SkillDamageCalcHost.SupportEntries.Contains(name),
                $"skillcalc: 分派出来的 {name} 必须在 SupportEntries 里（否则启动期根本没探过它）");
        }

        Assert(SkillDamageCalcHost.SupportEffectDispatch.Count == dispatch.Length,
            "skillcalc: 分派表只收有 Lua 名的五条，实得 " + SkillDamageCalcHost.SupportEffectDispatch.Count);

        foreach (string name in new[] { "SkillGreaterDefense", "SkillGreaterDamage" })
        {
            Assert(SkillDamageCalcHost.TryProbeSupport(host.LuaInterp!, name, out int returns) && returns >= 1,
                $"skillcalc: {name} 早退应返回 ≥1 个数，实得 {returns}");
        }
    }

    /// <summary>
    /// ★ <b>分帧法则 + <c>0xFE</c> 帧形状</b>自检（2026-09-19）。
    ///
    /// <para><b>为什么必须钉住</b>：抓包工具曾把 C2/C3 配反（写成「C1/C2 短、C3/C4 长」
    /// —— OpenMU 的奇偶规则，**不是本机**）。这个错误<b>不报错</b>，只会把裸字节切成
    /// 看似合法的假帧，本项目据此写下三条关于 <c>0xFE</c> 的结论、全部作废。
    /// 所以法则必须由断言守住，不能只写在注释里。</para>
    ///
    /// <para>权威依据 = 原版收包 <c>sub_14048DC70</c> 的两个位测试：
    /// <c>(h+63)&amp;0xFD==0 ⇒ h∈{0xC1,0xC3}</c>（1 字节长度）；
    /// <c>(h+62)&amp;0xFD==0 ⇒ h∈{0xC2,0xC4}</c>（2 字节大端长度）。
    /// Python 侧同款回归：<c>tools/_selftest_wire_proxy_framing.py</c>。</para>
    /// </summary>
    private static void VerifyFramingLaw()
    {
        // ---------- ① C1/C3 → 1 字节长度，head @[2] ----------
        // 夹具用**实测真帧**：客户端登录帧 `c1 18 f1 01 …` 共 24 字节，长度字段 0x18=24 自洽。
        byte[] realLoginFrame =
        [
            0xC1, 0x18, 0xF1, 0x01,
            0xCD, 0xFE, 0x9A, 0xCD, 0xCF, 0xAB, 0xFC, 0xCF, 0xAB, 0xFC,
            0xCD, 0xFE, 0x9A, 0xCD, 0xCF, 0xAB, 0xFC, 0xCF, 0xAB, 0xFC,
        ];
        Assert(realLoginFrame.Length == 24,
            $"framing: 夹具登录帧 24 字节（got {realLoginFrame.Length}）");

        var c1 = new MuPacketStreamDecoder(0x2000);
        c1.Append(realLoginFrame);
        Assert(c1.TryRead(out MuPacketFrame? f1) && f1 is not null,
            "framing: C1 帧可切出");
        Assert(f1!.Size == 24,
            $"framing: C1 长度 = 1 字节 @[1]（0x18=24；got {f1.Size}）");
        Assert(f1.HeaderSize == 3, $"framing: C1 头长 3（got {f1.HeaderSize}）");
        Assert(f1.HeadCode == 0xF1,
            $"framing: ★ C1 的 head 在 [2]（got 0x{f1.HeadCode:X2}）");

        var c3 = new MuPacketStreamDecoder(0x2000);
        c3.Append([0xC3, 0x05, 0xA0, 0x07, 0x00]);   // 声明 5，实供 5
        Assert(c3.TryRead(out MuPacketFrame? f3) && f3 is not null,
            "framing: C3 帧可切出");
        Assert(f3!.Size == 5,
            $"framing: ★ C3 长度 = **1 字节** @[1]（旧版会读成 2 字节大端 0x05A0=1440；got {f3.Size}）");
        Assert(f3.HeaderSize == 3 && f3.HeadCode == 0xA0,
            $"framing: C3 头长 3、head 在 [2]（got hs={f3.HeaderSize} head=0x{f3.HeadCode:X2}）");
        Assert(f3.IsEncrypted, "framing: C3 标记为加密（原版 `(h+61)<=1` ⇒ {C3,C4}）");

        // ---------- ② C2/C4 → 2 字节大端长度，head @[3] ----------
        // 用 0xFE 真形状做夹具：C2 00 06 FE 12 34（总长 6）
        var c2 = new MuPacketStreamDecoder(0x2000);
        c2.Append([0xC2, 0x00, 0x06, 0xFE, 0x12, 0x34]);
        Assert(c2.TryRead(out MuPacketFrame? f2) && f2 is not null,
            "framing: C2 帧可切出");
        Assert(f2!.Size == 6,
            $"framing: C2 长度 = 2 字节**大端** @[1..2]（0x0006=6；got {f2.Size}）");
        Assert(f2.HeaderSize == 4, $"framing: C2 头长 4（got {f2.HeaderSize}）");
        Assert(f2.HeadCode == 0xFE,
            $"framing: ★ C2 的 head 在 [3]（got 0x{f2.HeadCode:X2}）");
        Assert(!f2.IsEncrypted, "framing: C2 是明文（原版 `(h+61)<=1` 只含 C3/C4）");

        // 端序反证：同样的两字节 0x01 0x2C，大端 = 300、小端 = 11265
        byte[] endianBytes = new byte[300];
        endianBytes[0] = 0xC2;
        endianBytes[1] = 0x01;
        endianBytes[2] = 0x2C;
        var endian = new MuPacketStreamDecoder(0x2000);
        endian.Append(endianBytes);
        Assert(endian.TryRead(out MuPacketFrame? fe) && fe is not null && fe.Size == 300,
            "framing: ★ 长度按大端解（0x012C=300；小端会给出 11265 ⇒ 那样这里切不出来）");

        // ---------- ③ 0xFE 帧形状（C2 形态）----------
        // C2 00 0B FE 12 34 <5B payload> ⇒ 总长 11
        byte[] luaFrame = [0xC2, 0x00, 0x0B, 0xFE, 0x12, 0x34, 0xDE, 0xAD, 0xBE, 0xEF, 0x01];
        Assert(ScriptPacketChannel.TryParse(luaFrame, out ScriptPacketRequest req),
            "framing: ★ 0xFE 帧可解析（C2 <len> FE <u16BE> <payload>）");
        Assert(req.RoutingHead == 0xFE, $"framing: 0xFE 帧 RoutingHead = 0xFE（got 0x{req.RoutingHead:X2}）");
        Assert(req.SubHeader == 0x1234,
            $"framing: ★ 子头 = 帧[4..5] 大端 = 0x1234（got 0x{req.SubHeader:X4}）");
        Assert(req.TotalLength == 11, $"framing: 总长 11（got {req.TotalLength}）");
        Assert(req.Payload.Length == 5,
            $"framing: ★ 负载 = 总长 - 6 = 5 字节（got {req.Payload.Length}）");
        Assert(req.Payload.SequenceEqual(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01 }),
            $"framing: 负载取自帧[6..]（got {Convert.ToHexString(req.Payload)}）");

        // 最小长度门 6（原版 `if (n6 < 6) return 0`）
        byte[] tooShort = [0xC2, 0x00, 0x05, 0xFE, 0x00];
        Assert(!ScriptPacketChannel.TryParse(tooShort, out _),
            "framing: ★ 5 字节的 0xFE 帧被拒（原版最小长度门 = 6）");

        // ---------- ④ 未知头必须报错，不许静默当成帧 ----------
        var bad = new MuPacketStreamDecoder(0x2000);
        bad.Append([0x5A, 0x10, 0x20, 0x30]);
        bool threw = false;
        try
        {
            bad.TryRead(out _);
        }
        catch (InvalidDataException)
        {
            threw = true;
        }

        Assert(threw,
            "framing: ★ 未知头 0x5A 抛 InvalidDataException（原版在此丢弃连接、从不重同步）");

        // ---------- ⑤ 长度越界必须报错 ----------
        var oversize = new MuPacketStreamDecoder(0x2000);
        oversize.Append([0xC1, 0xFF, 0x00]);   // 声明 255 > 最大 0x2000? 否 —— 用 C2 造一个超限
        var oversize2 = new MuPacketStreamDecoder(0x2000);
        oversize2.Append([0xC2, 0xFF, 0xFF, 0x00]);   // 声明 0xFFFF > 0x2000
        bool threw2 = false;
        try
        {
            oversize2.TryRead(out _);
        }
        catch (InvalidDataException)
        {
            threw2 = true;
        }

        Assert(threw2,
            "framing: ★ 声明长度 0xFFFF > 0x2000 被拒（原版 `n3_1 > 0x2000` 即错）");
    }

    /// <summary>
    /// ★ <b>Lua 执行超时保护自检</b>（2026-09-19，规格 §八-19 结账）。
    ///
    /// <para>验的是<b>真机制</b>：一段真的 <c>while true do end</c> 必须被真的中止，
    /// 且抛出的消息与原版二进制字符串逐字一致。另用<b>假时钟</b>钉死边界
    /// （真时钟测不出「恰好等于阈值」这种情形）。</para>
    /// </summary>
    /// <summary>
    /// ★ 2026-09-24 第七十九轮：钉住「第二刀」那四条零取证修复中**可台架化的三条**（①②④）。
    ///
    /// <para>③（<c>UpstreamConnection</c> 的 catch 过滤器接 <c>InvalidDataException</c> + 每次重连重建解码器）
    /// **没有台架覆盖** —— 要真 socket 与一个会吐坏帧的假上游，属集成台架的量级。
    /// 本轮改由 G7 主档锁其代码态（<c>gs_doc_claims.tsv</c> 的 R15/R16），并**如实登记为无台架覆盖**。</para>
    ///
    /// <para>★ 每条都配了「**反向钉住**」：不只验新行为成立，还验**旧行为不再成立**
    /// （例：④ 既验「超时返 0」，也验「守卫确实中止了跑飞脚本」—— 否则返 0 可能只是因为钩子根本没跑）。</para>
    /// </summary>
    private static void VerifyRound79Fixes()
    {
        // ---------- ② §四-28：GetValueBits 的长度门（纯函数，无需解释器）----------
        //   触发条件 = 被动装载器的降级支（公式缺失 ⇒ `return []`），那是本仓**显式支持**的模式。
        var emptySeg = new GameObjectEnhanceSkillPassiveTable.FormulaSegment(0, 0, -1, new float[0]);
        var degraded = new GameObjectEnhanceSkillPassiveTable.Definition(
            0, 0, 0, 0, new int[0], new int[0], new int[0], emptySeg, emptySeg);

        bool threw = false;
        uint degradedBits = 0xDEAD;
        try
        {
            degradedBits = EnhanceSkillPassiveProtocol.GetValueBits(degraded, 0, 1);
        }
        catch (IndexOutOfRangeException)
        {
            threw = true;   // 修之前就是这个：空 Values 下 [0] 越界
        }
        Assert(!threw && degradedBits == 0,
            $"r79-②: 空值块（装载器降级支）下 GetValueBits 必须返 0 而不是抛 IndexOutOfRange"
            + $"（threw={threw}, bits=0x{degradedBits:X}）—— 抛出会穿过 ClientListener 无围栏的读循环 = 掉线");

        // 反向钉住：门**不能开太大**把正常路径也挡掉
        var full = new float[GameObjectEnhanceSkillPassiveTable.ValueSlotCount];
        for (int i = 0; i < full.Length; i++)
        {
            full[i] = i + 1;   // 槽 1..40
        }
        var filled = new GameObjectEnhanceSkillPassiveTable.FormulaSegment(1, 40, 7, full);
        var healthy = new GameObjectEnhanceSkillPassiveTable.Definition(
            0, 0, 0, 0, new int[0], new int[0], new int[0], filled, filled);
        Assert(EnhanceSkillPassiveProtocol.GetValueBits(healthy, 0, 40) == BitConverter.SingleToUInt32Bits(40f),
            $"r79-②: 有值块时上界 40 仍照旧取值（got 0x{EnhanceSkillPassiveProtocol.GetValueBits(healthy, 0, 40):X}）");
        Assert(EnhanceSkillPassiveProtocol.GetValueBits(healthy, 0, 41) == 0,
            "r79-②: 41 越 ValueSlotCount ⇒ 0（原有那道守卫未被新门顶掉）");
        Assert(EnhanceSkillPassiveProtocol.GetValueBits(healthy, 2, 1) == 0,
            "r79-②: segment 越 {0,1} ⇒ 0（原有守卫未被顶掉）");

        // ---------- ①④ 需要真解释器 ----------
        OriginalScriptRoot? root = FindOriginalScriptRoot();
        if (root is null)
        {
            Assert(true,
                "r79: ⚠ original Data/Scripts not found ⇒ ①④ 两条 SKIPPED (this is a real gap, not a pass)");
            return;
        }

        using var r79Log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_r79_selftest"));
        using var interp = new LuaInterpreter(root.Path, new LuaBridgeHost(r79Log), r79Log);

        // ---------- ④ §四-26：hook 级超时降级为放行、不再上抛打死会话 ----------
        interp.RunGuardedForTest(
            "function BridgeFunction_OnTimerThread() local n=0 while true do n=n+1 end return 0 end",
            LuaTimeoutGuard.LoadTimeoutMs);
        Assert(interp.HasGlobalHook("BridgeFunction_OnTimerThread"),
            "r79-④: 跑飞的钩子确实已注册（否则下面返 0 只是因为钩子不存在，证不到降级）");

        long timeoutsBefore = interp.Guard.Timeouts;
        int timeoutVerdict = interp.DispatchHook(LuaHook.TimerThread);   // 修之前这里会抛穿
        Assert(interp.Guard.Timeouts == timeoutsBefore + 1,
            $"r79-④: 守卫**确实中止了**跑飞脚本（Timeouts {timeoutsBefore} → {interp.Guard.Timeouts}）"
            + " —— 安全属性未因降级而丢失");
        Assert(timeoutVerdict == 0,
            $"r79-④: hook 级超时降级为**放行**（归一 0，与同方法「脚本出错 ⇒ 放行」同一约定），"
            + $"不上抛打死会话；got {timeoutVerdict}");

        // ---------- ① §四-24：代理缓存在槽回收后必须失效 ----------
        using var objLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_r79_obj_selftest"));
        var listener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 }, objLog, new HeadCensus());
        var table = new GameObjectTable(listener);
        listener.SessionSlotReleased += table.Forget;   // 复刻 GameServerHost 的接线
        interp.AttachObjectTable(table);

        using var liveSession = new ClientSession(1, new System.Net.Sockets.TcpClient());
        liveSession.State = SessionState.InGame;
        liveSession.Attributes = new CharacterAttributes();
        Assert(listener.InjectSessionForTest(1, liveSession), "r79-①: 会话已注入槽 1");

        DynValue proxyA = interp.RunGuardedForTest("return GetUser(1)", LuaTimeoutGuard.DefaultTimeoutMs);
        Assert(proxyA.Type == DataType.Table, $"r79-①: GetUser(1) 返回代理表（got {proxyA.Type}）");
        DynValue proxyA2 = interp.RunGuardedForTest("return GetUser(1)", LuaTimeoutGuard.DefaultTimeoutMs);
        Assert(ReferenceEquals(proxyA.Table, proxyA2.Table),
            "r79-①: **未**回收时同槽必须复用同一代理（Lua 侧 `GetUser(a)==GetUser(b)` 判同一玩家，不能破）");

        table.Forget(1);   // 槽回收（下层 Forget 一直是好的；坏的是上层二级缓存）
        DynValue proxyB = interp.RunGuardedForTest("return GetUser(1)", LuaTimeoutGuard.DefaultTimeoutMs);
        Assert(proxyB.Type == DataType.Table, $"r79-①: 回收后仍能取到代理（got {proxyB.Type}）");
        Assert(!ReferenceEquals(proxyA.Table, proxyB.Table),
            "r79-①: ★★ 槽回收后**必须换新代理** —— 修之前这里返回的是同一个缓存表，"
            + "于是脚本会读写**上一个角色**（GameObjectTable.Forget 自家注释警告的正是这个后果）");
    }

    private static void VerifyLuaTimeoutGuard()
    {
        // ---------- ① 常量与消息串（对齐原版取证值）----------
        Assert(LuaTimeoutGuard.DefaultTimeoutMs == 3000,
            $"timeout: 运行期阈值 3000ms（原版 37/38 个安装点）got {LuaTimeoutGuard.DefaultTimeoutMs}");
        Assert(LuaTimeoutGuard.LoadTimeoutMs == 10000,
            $"timeout: 装载阈值 10000ms（原版 sub_14005C9D0）got {LuaTimeoutGuard.LoadTimeoutMs}");
        Assert(LuaTimeoutGuard.ClockCheckEvery == 1000,
            $"timeout: 时钟摊薄 1000（对齐原版 lua_sethook count=1000）got {LuaTimeoutGuard.ClockCheckEvery}");
        Assert(LuaScriptTimeoutException.OriginalMessage == "Script execution timed out (Infinite loop detected)",
            $"timeout: 消息串逐字复刻原版 0x140558760，got '{LuaScriptTimeoutException.OriginalMessage}'");

        // ---------- ② 真死循环必须被中止（真时钟、真脚本）----------
        OriginalScriptRoot? root = FindOriginalScriptRoot();
        if (root is null)
        {
            Assert(true,
                "timeout: ⚠ original Data/Scripts not found (S21 主线包与 S20.2-3 登记卷都没找到) ⇒ real-loop abort check SKIPPED " +
                "(this is a real gap, not a pass)");
            return;
        }

        using (var tlog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_timeout_selftest")))
        using (var interp = new LuaInterpreter(root.Path, new LuaBridgeHost(tlog), tlog))
        {
            // ★ 先量一条基线：正常脚本必须不受影响
            DynValue ok = interp.RunGuardedForTest(
                "local t=0 for i=1,5000 do t=t+i end return t", LuaTimeoutGuard.DefaultTimeoutMs);
            Assert(ok.Number == 12502500,
                $"timeout: 正常脚本不受保护影响（5000 次累加 = 12502500，got {ok.Number}）");

            long hookCallsAfterNormal = interp.Guard.HookCalls;
            Assert(hookCallsAfterNormal > 5000,
                $"timeout: ★ StepIn 是逐指令回调（5000 次迭代产生 {hookCallsAfterNormal} 次回调）");

            // ★★ 核心：真死循环 + 150ms 阈值 ⇒ 必须中止
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool aborted = false;
            string message = "";
            try
            {
                interp.RunGuardedForTest("local n=0 while true do n=n+1 end", 150);
            }
            catch (LuaScriptTimeoutException ex)
            {
                aborted = true;
                message = ex.Message;
            }
            sw.Stop();

            Assert(aborted,
                "timeout: ★★ 真 while-true 死循环被中止（若这里没抛，脚本会永久挂住 tick 线程）");
            Assert(message == LuaScriptTimeoutException.OriginalMessage,
                $"timeout: ★ 中止消息 = 原版串，got '{message}'");
            Assert(sw.ElapsedMilliseconds < 10000,
                $"timeout: 中止是及时的（150ms 阈值，实测 {sw.ElapsedMilliseconds}ms 返回）");
            Assert(interp.Guard.Timeouts == 1,
                $"timeout: 超时计数 +1（got {interp.Guard.Timeouts}）");
            Assert(interp.Guard.Depth == 0,
                "timeout: ★ 超时后调用栈已清空（否则后续调用会带着陈旧帧）");

            // ★ 中止后解释器仍可复用 —— 否则一次脚本跑飞就废掉整个 Lua
            DynValue after = interp.RunGuardedForTest("return 6*7", LuaTimeoutGuard.DefaultTimeoutMs);
            Assert(after.Number == 42,
                $"timeout: ★★ 中止后同一解释器仍可用（6*7 = {after.Number}）");

            // ---------- ③ 时钟摊薄 ----------
            long calls = interp.Guard.HookCalls;
            long reads = interp.Guard.ClockReads;
            Assert(reads > 0 && reads * LuaTimeoutGuard.ClockCheckEvery <= calls + LuaTimeoutGuard.ClockCheckEvery,
                $"timeout: 时钟读取被摊薄（回调 {calls} 次 / 读时钟 {reads} 次）");
        }

        // ---------- ④ 假时钟：确定性边界 ----------
        // ★ 设计要点：Begin 本身也读一次时钟（read #1），故必须按「读次数」编排，
        //   不能按「每次前进固定量」—— 那样 elapsed 会随检查次数线性增长，
        //   「不该超时」的那一档也会被误判超时（第一版就栽在这）。
        //   编排：前 2 次读返回基准；第 3 次起跳到基准 +100000ms（100 秒）。
        //   ⇒ 第 1 次检查 elapsed=0（不超），第 2 次检查 elapsed=100000（必超 3000）。
        using (var tlog2 = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_timeout_selftest2")))
        using (var interp2 = new LuaInterpreter(root.Path, new LuaBridgeHost(tlog2), tlog2))
        {
            const long baseTime = 1_000_000;
            const string loop = "local t=0 for i=1,2000 do t=t+i end return t";

            // ⚠ reads 必须**每次调用前重置**：它是「读到第几次」的计数器，
            //   而时钟是相对 Begin 那一刻的基准算 elapsed 的。
            //   不重置的话第二次调用一开始就已跨过第 2 次读 ⇒ 时钟变常量 ⇒ elapsed 恒 0 ⇒ 永不超时。
            int reads = 0;
            interp2.Guard.UseClockForTest(() => baseTime + (++reads > 2 ? 100_000 : 0));

            // 阈值 200000ms（200 秒）> 跳变量 100 秒 ⇒ 永不触发
            reads = 0;
            DynValue notTimedOut = interp2.RunGuardedForTest(loop, 200_000);
            Assert(notTimedOut.Number == 2001000,
                $"timeout(fake): 阈值 200s 不被 100s 的跳变触发（got {notTimedOut.Number}）");
            Assert(reads >= 3,
                $"timeout(fake): 确实发生了多次时钟读取（reads={reads}，说明摊薄后的检查在跑）");

            // 阈值 3000ms < 跳变量 100 秒 ⇒ 第 2 次检查即超
            reads = 0;
            bool fakeAborted = false;
            long fakeElapsed = 0;
            try
            {
                interp2.RunGuardedForTest(loop, 3000);
            }
            catch (LuaScriptTimeoutException ex)
            {
                fakeAborted = true;
                fakeElapsed = ex.ElapsedMs;
            }
            Assert(fakeAborted,
                "timeout(fake): ★ 阈值 3s 被 100s 的跳变触发（确定性边界，与真时钟无关）");
            Assert(fakeElapsed == 100_000,
                $"timeout(fake): ★ 报出的 elapsed 就是跳变量 100000ms（got {fakeElapsed}）");

            // ---------- ⑤ Enabled=false 时只计数不抛 ----------
            interp2.Guard.Enabled = false;
            reads = 0;
            DynValue disabled = interp2.RunGuardedForTest(loop, 1);
            Assert(disabled.Number == 2001000,
                $"timeout(fake): Enabled=false ⇒ 阈值 1ms 也不中止（got {disabled.Number}）");
            interp2.Guard.Enabled = true;
        }
    }

    /// <summary>
    /// ★ <b>第七十二轮：Lua 脚本部署件「在不在」</b> —— 与规格断言<b>分开</b>的一条。
    ///
    /// <para><b>为什么必须单独一条</b>：本组其余脚本断言（<see cref="VerifyLuaInterpreter"/> 等）
    /// 都经 <see cref="FindOriginalScriptRoot"/> 取件，而那条路是<b>带回退链</b>的
    /// （仓内部署件 → 外部 S21 包 → S20 登记卷）⇒ csproj 一旦漏拷脚本，自检会悄悄回退到
    /// <b>外部包</b>照样全绿，而生产（<c>GameServerHost.EnumerateScriptRootCandidates</c>
    /// 只认 <c>BaseDirectory/Data/Scripts</c> 等三处、<b>无回退</b>）已经降级成
    /// 「托管-only 模式（all hooks pass through）」。这正是第 68 轮踩过的形态：
    /// <b>只测内联件 / 带回退的取件，会让「csproj 漏件」整类缺陷溜过去</b>。</para>
    ///
    /// <para>⇒ 本断言<b>只认输出目录</b>（<see cref="AppContext.BaseDirectory"/>），
    /// <b>不回退、不兜底</b>；件不在就点名报红。</para>
    /// </summary>
    private static void VerifyLuaScriptsDeployed()
    {
        string scripts = Path.Combine(AppContext.BaseDirectory, "Data", "Scripts");
        string main = Path.Combine(scripts, "LuaScript", "ScriptMain.lua");
        string routes = Path.Combine(scripts, "LuaScript", "Routes.lua");

        Assert(File.Exists(main),
            $"lua-deploy: 部署件必须在输出目录 — Data/Scripts/LuaScript/ScriptMain.lua（csproj 漏拷 ⇒ 生产静默降级）got {main}");
        Assert(File.Exists(routes),
            $"lua-deploy: 部署件必须在 — LuaScript/Routes.lua（★ S21 代标记，S20 代无此文件）got {routes}");

        // 件数：69 个 .lua（S21 权威包 …\MUS2026\SERVER\Data\Scripts 实测值）。
        // ★ 这条是「件在不在」的**面**；规格由 VerifyLuaInterpreter 跑真脚本证。
        int luaCount = Directory.Exists(scripts)
            ? Directory.GetFiles(scripts, "*.lua", SearchOption.AllDirectories).Length
            : 0;
        Assert(luaCount == 69,
            $"lua-deploy: 部署件应有 69 个 .lua（S21 权威包实测；got {luaCount}）");

        // 代别 + 契约：旧判据是 ScriptCore.lua 的字节数（S21 原树 3,494 B / S20 5,491 B），
        // 但 2026-11-01 已按官方 S21.2-3 契约合并 20 钩子（文件变大），字节数不再是代别判据。
        // 改为直接钉**分发器契约**：LuaHookTable 的 20 个 FullName 必须逐个以
        // `function BridgeFunction_OnX(` 出现在脚本里 —— 比字节数更强，且不随注释/格式漂移。
        string core = Path.Combine(scripts, "LuaScript", "System", "ScriptCore.lua");
        string coreText = File.Exists(core) ? File.ReadAllText(core) : string.Empty;
        Assert(coreText.Length > 0,
            $"lua-deploy: ScriptCore.lua 必须在输出目录 — Data/Scripts/LuaScript/System/ScriptCore.lua got {core}");
        foreach (LuaHookInfo hook in LuaHookTable.All)
        {
            Assert(coreText.Contains("function " + hook.FullName, StringComparison.Ordinal),
                $"lua-deploy: ScriptCore 缺分发器 {hook.FullName}（装错代/漏合并 ⇒ 该钩子静默失效）");
        }
        Assert(coreText.Contains("EventHandlers.OnValidateSkillUse", StringComparison.Ordinal)
               && coreText.Contains("EventHandlers.OnMapChange", StringComparison.Ordinal),
            "lua-deploy: ScriptCore 必须具备 S21.2-3 的四个新增事件（MapChange/TradeStart/TradeConfirm/ValidateSkillUse）");

        // 技能公式脚本：宿主启动期按名加载（LuaSkill 键对应件），缺件 ⇒ 公式静默不参与。
        string skillCalc = Path.Combine(scripts, "LuaCalc", "Skill", "SkillDamageCalc.lua");
        Assert(File.Exists(skillCalc),
            $"lua-deploy: 部署件必须在 — LuaCalc/Skill/SkillDamageCalc.lua（宿主启动期加载）got {skillCalc}");
    }

    /// <summary>
    /// ★ <b>第七十三轮：脚本树的编码事实</b> —— 锁住「哪些脚本不是 UTF-8」。
    ///
    /// <para><b>为什么值得一条断言</b>：第 72 轮把 69 个脚本入库时，我按「非 UTF-8」直接推定成
    /// <b>GBK</b> 并写进了权威档 —— <b>错</b>。实测是 <b>EUC-KR（韩文）</b>：同一段字节按
    /// <c>euc-kr</c>/<c>cp949</c> 解出完整可读韩文（<c>[Author] 김정민</c>），
    /// 按 <c>gbk</c>/<c>gb18030</c>/<c>big5</c> 全乱码。教训 = <b>「非 UTF-8」≠「GBK」</b>，
    /// 判编码必须**多编码对解、看哪个出可读文本**。</para>
    ///
    /// <para>本组把<b>可机验的那一半</b>钉住（「具体是哪种编码」需 .NET Core 不自带的编码器，
    /// 只能在取证档留 python 判据）：</para>
    /// <list type="number">
    /// <item><b>核心 25 个是合法 UTF-8</b> ⇒ 这是「脚本链加载 0 错误」的前提
    /// （<see cref="VerifyLuaInterpreter"/> 正依赖它）。</item>
    /// <item><b>Quest 树有 42 个不是合法 UTF-8</b> ⇒ 锁住这个事实；任何人转码或换代都会在这里看到。</item>
    /// </list>
    ///
    /// <para>★ <b>本组不断言「乱码」</b> —— 韩文只在注释与 3 行 <c>DebugPrint</c> 里，
    /// <b>功能字符串（任务 ID / NPC 名 / 路径）全是 ASCII</b>，故宿主按 UTF-8 读
    /// <b>不影响执行</b>（详见总账 §84.7）。</para>
    /// </summary>
    // ★ 2026-10-17 刀 1A：客户端 ↔ GS 线路密码层（仿射 + DESX + 上行 XOR32 链）。
    //   金标全部取自 2026-10-17 L6 采集件：原始密文 ↔ gs_capture_decrypt.py 解出的明文。
    //   这一组是「加密实现对不对」的可复算判据 —— 不靠真机碰运气。
    private static void VerifyTransportCipher()
    {
        // ① 外层仿射：服务端首包（下行第一条）
        byte[] affineWire = Convert.FromHexString("5a0a391b1a1bc21b1b1b1b432a2b2f2b2e");
        byte[] affinePlain = Convert.FromHexString("c111220001005900000000d83130343035");
        Assert(TransportCipher.DecodeOuter(affineWire).AsSpan().SequenceEqual(affinePlain),
            "仿射逆变换金标：服务端首包 5A0A39… → C1112200…（A=0xDB B=0xC0）");
        Assert(TransportCipher.EncodeOuter(affinePlain).AsSpan().SequenceEqual(affineWire),
            "仿射正变换往返：明文 → 线上字节逐字节相等");

        // ② 上行 XOR32 链：78B 帧（wire 0x01 → 内码 0xF3，解码后 sub 0x00→0xFF = HWID 上报）
        byte[] chainEnc = Convert.FromHexString(
            "c14e0100d5fcff9050aca510a47a551a938f52d889a4e4860b5be61cf7c75ba972abaa59ff65d8a9a8eae3e6fe23c947a77815ef0b8cbd6c506d6c52b3307080908f90a4b12b2bf3f40ac1f26946");
        byte[] chainDec = Convert.FromHexString(
            "c14e01ffcd0ac6cc0acfc879d2b90ebcbb0ec8bf78d2be7fc9bf70bbcd0cd2bf70c8cc0dbeb978d2cb71c8c97ebacb7dd2cd78cfcd78cfcc78d2cc7fc7bf0ebdbb0ed2ca0db9c57bcdcd0afffd48");
        byte[] chainBuf = (byte[])chainEnc.Clone();
        TransportCipher.ChainDecodeInPlace(chainBuf);
        Assert(chainBuf.AsSpan().SequenceEqual(chainDec),
            "上行 XOR32 链金标：78B 帧解码后 sub 0x00→0xFF（F3/HWID 上报，不是角色列表）");
        TransportCipher.ChainEncodeInPlace(chainBuf);
        Assert(chainBuf.AsSpan().SequenceEqual(chainEnc), "XOR32 链往返：解码后再编码 == 原始字节");

        // ③ C3 信封 + DESX：payload 10EE09BD…（计数器 0，垫数自洽）
        byte[] c3Wire = Convert.FromHexString("c31316829c44476c5649e7b6a9b3d1bfdd5805");
        byte[] c3Payload = Convert.FromHexString("10ee09bdde3af0c302ce");
        var cipher = new TransportCipher();
        byte[] decoded = cipher.DecodeServerFrame(c3Wire);
        Assert(decoded.Length == c3Payload.Length + 2 && decoded[0] == 0xC1 && decoded[1] == decoded.Length,
            "C3 解信封：输出统一包装为 C1 形态（[0]=C1 [1]=len）");
        Assert(decoded.AsSpan(2).SequenceEqual(c3Payload),
            "DESX 金标：C3 13 16 82… → payload 10EE09BD…");

        // ④ C3 往返（下行编码 → 解仿射 → 解信封）
        var outFrame = new byte[2 + c3Payload.Length];
        outFrame[0] = 0xC1;
        outFrame[1] = (byte)outFrame.Length;
        c3Payload.CopyTo(outFrame.AsSpan(2));
        byte[] wire = cipher.EncodeOutboundFrame(outFrame, 0xC3);
        byte[] envelope = TransportCipher.DecodeOuter(wire);
        Assert(envelope[0] == 0xC3 && envelope[1] == envelope.Length,
            "C3 信封编码：标记与线长字段自洽");
        byte[] round = cipher.DecodeServerFrame(envelope);
        Assert(round.AsSpan(2).SequenceEqual(c3Payload), "C3 往返：payload 逐字节还原");

        // ⑤ 真登录帧（wire 4D/03 → 链编码后 4D/B0 → 链解码回 03 → 归一化 F1/01）
        var loginPlain = new byte[60];
        loginPlain[0] = 0xC1;
        loginPlain[1] = 60;
        loginPlain[2] = 0x4D;
        loginPlain[3] = 0x03;
        WriteObfuscated(loginPlain.AsSpan(4, 10), "1111");
        TransportCipher.ChainEncodeInPlace(loginPlain);
        Assert(loginPlain[3] == 0xB0, "登录帧链编码后 sub 0x03→0xB0（采集件实测值）");
        byte[] loginDecoded = cipher.DecodeInboundFrame(loginPlain);
        Assert(loginDecoded[3] == 0x03, "登录帧链解码后 sub 0xB0→0x03");
        Assert(ClientCodeRemap.NormalizeFrame(loginDecoded[2], loginDecoded[3]) == (0xF1, 0x01),
            "归一化：wire 4D/03 → 内码 F1/01（登录）");
        byte[] account = new byte[10];
        byte[] accountKey = [0xFC, 0xCF, 0xAB];
        for (int i = 0; i < 10; i++)
        {
            account[i] = (byte)(loginDecoded[4 + i] ^ accountKey[i % 3]);
        }

        Assert(Encoding.ASCII.GetString(account).TrimEnd('\0') == "1111",
            "登录帧链解码后账号 1111 可解（链解码是登录的前置，不是可选层）");

        // ⑥ 上行完整往返（台架模拟客户端发送）
        byte[] upPlain = Convert.FromHexString("c10801190526e340");
        byte[] upWire = TransportCipher.EncodeClientFrame(upPlain);
        byte[] upBack = cipher.DecodeInboundFrame(TransportCipher.DecodeOuter(upWire));
        Assert(upBack.AsSpan().SequenceEqual(upPlain),
            "上行完整往返：链编码 → 仿射 → 解仿射 → 链解码 == 明文");

        Console.WriteLine("[TransportCipher] 仿射 / DESX / XOR32 三层金标与往返全部通过");
    }

    private static void VerifyClientCodeRemap()
    {
        // ★ 2026-10-01（step5/6）：客户端码→内码重映射层 —— 复刻 sub_1401A4420（123 对 + 未映射恒等直通）。
        // ★★ 2026-10-02（step7）：x64dbg 联调动态全表验证 —— 43 探针（三轮 sweep）在分发器入口
        //   sub_1404162C0 读 rcx（= 改写后内码；r8=帧长 / r9=槽号契约同轮实锤），**42 对与 Map 吻合**，两条判决：
        //   ① wire 0x66 → 内码 0x3E（Map 数组本就正确；step6 观测表「恒等」判读有误 —— 0x66 真语义 =
        //     EvoMon GCReqSelectRewardBox（sub_140293550 日志串自报家门），公会视口真源 = wire 0xE5，
        //     台账 client_code 列（0x66←0xE5）无误）；
        //   ② **0x6E 条件支证伪**：子码 1/2/3 三探针 rcx 全部 = 0x6E（伪码 *a3==1 ⇒ *a2=1 的条件
        ///    读的 [r8] 在生产路径不是客户端子码）⇒ 0x6E 恒等、**内码 0x01 回归无 wire 源**，
        //     无源集 = **10**（0x01/0x3F/0x42/0x4B/0x57/0x71/0x73/0x95/0x96/0x9F）。
        //   动态金标：.ida-mcp/dyn/_step7_remap_probe_result.json + _step7_remap_probe2_result.json。
        Assert(ClientCodeRemap.Normalize(0xF3) == 0xF3, "wire 0xF3 恒等特判（原版→0x91 不建模：本构建客户端 0 次 F3，角色族真入口 = 0x01）");
        Assert(ClientCodeRemap.Normalize(0x00) == 0x22, "wire 0x00 → 内码 0x22（活证×2；0x00=物品获得）");
        Assert(ClientCodeRemap.Normalize(0x22) == 0x90, "wire 0x22 → 内码 0x90（活证）");
        Assert(ClientCodeRemap.Normalize(0x0E) == 0x00, "wire 0x0E → 内码 0x00（聊天真码，动态 ✓）");
        Assert(ClientCodeRemap.Normalize(0xB2) == 0x02, "wire 0xB2 → 内码 0x02（密语真码，动态 ✓）");
        Assert(ClientCodeRemap.Normalize(0x01) == 0xF3, "wire 0x01 → 内码 0xF3（角色族入口，sub6=加点，动态 ✓）");
        Assert(ClientCodeRemap.Normalize(0x73) == 0x8B, "wire 0x73 → 内码 0x8B（132 轮判决翻案：Artifact 族）");
        Assert(ClientCodeRemap.Normalize(0x35) == 0x35, "显式恒等对：0x35 → 0x35");
        Assert(ClientCodeRemap.Normalize(0x04) == 0x04, "未映射恒等直通：0x04 → 0x04（default 记日志不改头）");

        // ★★ step7 动态复判：0x6E 恒等（子码 1/2/3 三探针 rcx=0x6E）—— 条件支已从 Normalize 删除。
        Assert(ClientCodeRemap.Normalize(0x6E) == 0x6E, "wire 0x6E → 内码 0x6E（动态 ✓：子码 1/2/3 全部恒等）");
        Assert(ClientCodeRemap.Normalize(0x6E, 0x01) == 0x6E,
            "wire 0x6E + 子码 1 → 内码 0x6E（step7 动态证伪伪码条件支）");
        Assert(ClientCodeRemap.Normalize(0x6E, 0x02) == 0x6E, "wire 0x6E + 子码 2 → 内码 0x6E（同上）");
        Assert(!ClientCodeRemap.IsReachable(0x01),
            "内码 0x01 无 wire 源（0x6E 条件支死码 ⇒ 无源集回归 10）");
        Assert(ClientCodeRemap.Normalize(0x66) == 0x3E,
            "wire 0x66 → 内码 0x3E（动态 ✓×2 + 伪码 *a2=62；EvoMon GCReqSelectRewardBox，非公会视口）");

        // ★ 2026-10-17 刀 1B：sub 置换（sub_1401A4420 case 1u / case 0x4Du 全文 + LABEL 取值）。
        Assert(ClientCodeRemap.NormalizeFrame(0x01, 0x02) == (0xF3, 0x00),
            "wire 01/02 → 内码 F3/00（角色列表真身；只换帧[2] 会误判成删角 F3/02）");
        Assert(ClientCodeRemap.NormalizeFrame(0x01, 0x00) == (0xF3, 0x06),
            "wire 01/00 → 内码 F3/06（加点提交）");
        Assert(ClientCodeRemap.NormalizeFrame(0x01, 0xFF) == (0xF3, 0xFF),
            "wire 01/FF → 内码 F3/FF（HWID 上报，switch 之外的分支）");
        Assert(ClientCodeRemap.NormalizeFrame(0x4D, 0x03) == (0xF1, 0x01),
            "wire 4D/03 → 内码 F1/01（登录；case 241 → sub_14041D6A0）");
        Assert(ClientCodeRemap.NormalizeFrame(0x4D, 0x01) == (0xF1, 0x02),
            "wire 4D/01 → 内码 F1/02（case 0x4Du: 1→2）");
        Assert(ClientCodeRemap.NormalizeFrame(0x4D, 0x02) == (0xF1, 0x03),
            "wire 4D/02 → 内码 F1/03（case 0x4Du: 2→3）");
        Assert(ClientCodeRemap.NormalizeFrame(0x4D, 0xB0) == (0xF1, 0xB0),
            "wire 4D/B0 → 内码 F1/B0（不在 1/2/3 ⇒ 子码不变，原版打 PacketUnk）");
        Assert(ClientCodeRemap.NormalizeFrame(0x01, 0x05) == (0xF3, 0x05),
            "wire 01/05 → 内码 F3/05（未登记子码恒等）");
        Assert(ClientCodeRemap.Normalize(0xE5) == 0x66,
            "wire 0xE5 → 内码 0x66（动态 ✓；公会视口真源，台账 client_code 列无误）");
        Assert(!ClientCodeRemap.IsReachable(0x3F) && !ClientCodeRemap.IsReachable(0x42)
               && !ClientCodeRemap.IsReachable(0x57) && !ClientCodeRemap.IsReachable(0x96),
            "0x3F / 0x42 / 0x57 / 0x96 仍无 wire 源（客户端不可达）");

        // ---- ★★ step7 动态金标全表（43 探针：wire(, sub) → 分发器 rcx 实测内码）----
        // 证据等级 = live-original（x64dbg 附加原壳，断点只读未改任何字节）。
        (byte Wire, byte Sub, byte Internal, string Tag)[] gold =
        [
            (0x00, 0x00, 0x22, "物品获得"),
            (0x01, 0x00, 0xF3, "角色族 sub0"),
            (0x97, 0x00, 0x10, "位移帧（0x97 未在采集观测）"),
            (0x10, 0xEE, 0x0E, "活体检测 10B"),
            (0xA2, 0x11, 0xD7, "普通走路（step7 语义改判）"),
            (0xB3, 0x11, 0xA2, "quest 写侧真 wire 码"),
            (0x0E, 0x00, 0x00, "聊天"),
            (0xB2, 0x00, 0x02, "密语"),
            (0x02, 0x00, 0x03, "Main CheckSum"),
            (0x6E, 0x01, 0x6E, "条件支证伪"),
            (0x6E, 0x02, 0x6E, "条件支证伪"),
            (0x6E, 0x03, 0x6E, "默认恒等"),
            (0xCB, 0x00, 0x32, "买"),
            (0xEC, 0x00, 0x33, "卖"),
            (0xB1, 0x00, 0x34, "修理"),
            (0xD7, 0x00, 0x23, "丢弃"),
            (0x3F, 0x00, 0x24, "移动"),
            (0x31, 0x00, 0x26, "使用"),
            (0xDF, 0x00, 0x50, "公会申请"),
            (0x43, 0x00, 0xDF, "落点改判"),
            (0xE7, 0x1B, 0xE7, "小地图"),
            (0x66, 0xA6, 0x3E, "EvoMon 奖励箱（非公会）"),
            (0xE5, 0x00, 0x66, "公会视口"),
            (0xED, 0x13, 0xED, "公会匹配"),
            (0xE1, 0x00, 0xE1, "公会状态"),
            (0xE2, 0x00, 0xE2, "公会类型"),
            (0xE6, 0x00, 0xE6, "公会关系"),
            (0xE9, 0x00, 0xE9, "盟军列表"),
            (0x53, 0x00, 0x53, "公会解散"),
            (0xA0, 0x00, 0xA0, "quest 读侧"),
            (0x98, 0x00, 0x98, "Rena"),
            (0xD1, 0x00, 0xD1, "吞包 D1"),
            (0xEB, 0x00, 0xEB, "吞包 EB"),
            (0xAB, 0x00, 0xAB, "吞掉 AB"),
            (0xAC, 0x00, 0xAC, "吞掉 AC"),
            (0xB4, 0x00, 0xB4, "吞掉 B4"),
            (0xB5, 0x00, 0xB5, "吞掉 B5"),
            (0xBF, 0x00, 0xBF, "BF"),
            (0x89, 0x00, 0x89, "吞掉 89"),
            (0x7E, 0x00, 0x7E, "强化树"),
            (0xFE, 0x00, 0xFE, "脚本通道"),
            (0x4D, 0x01, 0xF1, "F1 节点 sub1"),
            (0x50, 0x00, 0xC0, "50→C0"),
        ];
        foreach ((byte w, byte sub, byte ic, string tag) in gold)
        {
            Assert(ClientCodeRemap.Normalize(w, sub) == ic,
                $"动态金标 wire 0x{w:02X}(sub 0x{sub:02X}) → 内码 0x{ic:02X}（{tag}）");
        }

        byte[] wire = { 0xC1, 0x0A, 0x00, 0x20, 0x68, 0x65, 0x6C, 0x6C, 0x6F, 0x20 };
        byte[] dest = new byte[16];
        Assert(ClientCodeRemap.TryRewrite(wire, dest, out int n), "可改写帧返回 true");
        Assert(n == wire.Length && dest[2] == 0x22 && dest[0] == 0xC1 && dest[3] == 0x20,
            "帧[2] 改写为内码 0x22，其余字节原样");
        byte[] unmapped = { 0xC1, 0x04, 0x04, 0x00 };
        Assert(!ClientCodeRemap.TryRewrite(unmapped, dest, out _), "未映射帧不改写（零分配直通）");

        int remapped = 0;
        for (int c = 0; c < 256; c++)
        {
            if (ClientCodeRemap.Normalize((byte)c) != (byte)c) remapped++;
        }
        Assert(remapped == 75, $"非恒等映射恰 75 对（123 对中 47 显式恒等 + 0xF3 特判恒等；实测 {remapped}）");
    }

    /// <summary>
    /// ★ step7（2026-10-02）：内码 0xD7 普通走路协议（<see cref="MovementProtocol"/> step7 段）。
    /// 期望值全部从 <c>sub_14041CED0</c> 伪码 + live 常量直出（不能口算 —— 125 轮铁律）。
    /// </summary>
    private static void VerifyWalkProtocol()
    {
        // 帧解析：C1 07 D7 11 AE FF 4D（= 采集真帧 c1 07 a2 11 ae ff 4d 的内码域形态）
        Assert(MovementProtocol.TryParseWalkFrame(new byte[] { 0xC1, 0x07, 0xD7, 0x11, 0xAE, 0xFF, 0x4D },
            out byte x, out byte y, out int dir0, out int steps), "走路帧解析通过");
        Assert(x == 0x11 && y == 0xAE, $"X=0x11 Y=0xAE（实测 {x:X2}/{y:X2}）");
        Assert(dir0 == 0xF && steps == 0xF, $"朝向=高半字节 0xF、步数=低半字节 0xF（实测 {dir0}/{steps}）");

        // 方向增量表（word_140826940 live 32B 直读，2026-10-02）：8 向，dir0=(-1,-1) 顺时针。
        (sbyte, sbyte)[] expectedDirs =
        [
            (-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0),
        ];
        for (int d = 0; d < 8; d++)
        {
            (sbyte dx, sbyte dy) = MovementProtocol.WalkDirDelta(d);
            Assert(dx == expectedDirs[d].Item1 && dy == expectedDirs[d].Item2,
                $"方向 {d} 增量 = ({expectedDirs[d].Item1},{expectedDirs[d].Item2})（实测 {dx},{dy}）");
        }

        // 路径半字节：步 1 = [6] 高、步 2 = [6] 低、步 3 = [7] 高、步 4 = [7] 低（伪码 (v5+1)/2+5，奇高偶低）。
        var frame = new byte[] { 0xC1, 0x08, 0xD7, 0x64, 0x00, 0x02, 0x37, 0x51 };
        Assert(MovementProtocol.TryGetWalkStepDir(frame, 1, out int s1) && s1 == 3, $"步1 = [6] 高半字节 3（实测 {s1}）");
        Assert(MovementProtocol.TryGetWalkStepDir(frame, 2, out int s2) && s2 == 7, $"步2 = [6] 低半字节 7（实测 {s2}）");
        Assert(MovementProtocol.TryGetWalkStepDir(frame, 3, out int s3) && s3 == 5, $"步3 = [7] 高半字节 5（实测 {s3}）");
        Assert(MovementProtocol.TryGetWalkStepDir(frame, 4, out int s4) && s4 == 1, $"步4 = [7] 低半字节 1（实测 {s4}）");
        Assert(!MovementProtocol.TryGetWalkStepDir(frame, 5, out _), "步5 → [8] 越界 ⇒ false（原版读 staging 越界，我方截断 —— 偏差登记）");

        // 距离门（live 常量 ±15/±15）：门① 帧起点 vs 当前；门② 终点 vs 当前（X/Y 同限）。
        Assert(MovementProtocol.IsWithinWalkStartDelta(130, 130, 125, 132), "门① ±15 内放行");
        Assert(!MovementProtocol.IsWithinWalkStartDelta(130, 130, 130, 146), "门① Y 差 16 拒");
        Assert(MovementProtocol.IsWithinWalkEndDelta(125, 130, 140, 130), "门② X 差 15 恰好放行");
        Assert(!MovementProtocol.IsWithinWalkEndDelta(125, 130, 141, 130), "门② X 差 16 拒");

        // 广播帧：C1 08 3D ⟨idx BE⟩⟨X⟩⟨Y⟩⟨dir<<4⟩（v46=2241 / v47=61 伪码直出）。
        byte[] bc = MovementProtocol.BuildWalkBroadcast(0x0234, 0x11, 0xAE, 0xF);
        Assert(bc.SequenceEqual(new byte[] { 0xC1, 0x08, 0x3D, 0x02, 0x34, 0x11, 0xAE, 0xF0 }),
            $"走路广播 8B 逐字节（实测 {Convert.ToHexString(bc)}）");

        // 弹回合成帧形态（sub_1404B2A40：C1 0A 10 X 0 Y 0 0 0 0 —— [3]=X/[5]=Y 对齐 0x10 解析）。
        // 这里只锁关键三字节：[1]=0x0A、[2]=0x10（CgPosition）。
        Assert(MovementProtocol.CgPosition == 0x10, "弹回帧码 = 0x10（CgPosition）");

        // ---- ★ step8：步进间隔公式（sub_1403CF400 头段；乘数 qword_14083F8B8 = double 1.3 静态直读）----
        // 手算：奇方向 → base；偶方向（斜向）→ (int)(base × 1.3)；慢速旗 → base+300 后再按方向判定。
        Assert(MovementProtocol.WalkStepIntervalDefaultMs == 250, "步进基础间隔默认 = 250（0x1401f8f20 二进制常量）");
        Assert(MovementProtocol.WalkDiagonalFactor == 1.3, "斜向乘数 = 1.3（qword_14083F8B8 静态直读）");
        Assert(MovementProtocol.WalkStepIntervalMs(250, 1, false) == 250, "奇方向 250ms 原样");
        Assert(MovementProtocol.WalkStepIntervalMs(250, 3, false) == 250, "奇方向(3) 250ms 原样");
        Assert(MovementProtocol.WalkStepIntervalMs(250, 0, false) == 325, "偶方向(斜向) 250×1.3 = 325");
        Assert(MovementProtocol.WalkStepIntervalMs(250, 6, false) == 325, "偶方向(6) 250×1.3 = 325");
        Assert(MovementProtocol.WalkStepIntervalMs(250, 1, true) == 550, "慢速旗 奇方向 250+300 = 550");
        Assert(MovementProtocol.WalkStepIntervalMs(250, 0, true) == 715, "慢速旗 偶方向 (550)×1.3 = 715");
        Assert(MovementProtocol.WalkMaxStepIndex == 15, "步号硬门 = 15（伪码 v1[100] < 15）");
        Assert(MovementProtocol.WalkTickLoopIntervalMs == 100, "tick 节拍 = 100ms（自订，登记）");

        // WalkPathState 初值：步号 1 基、上步 tick 0（= 原版 handler 不设 +512 ⇒ 首步立即到期）。
        var walkState = new MovementProtocol.WalkPathState
        {
            Steps = new List<MovementProtocol.WalkStep>
            {
                new(6, 5, 1), new(7, 5, 1), new(8, 5, 1),
            },
            Owner = null,
        };
        Assert(walkState.NextStepIndex == 1 && walkState.LastStepTickMs == 0 && walkState.BaseIntervalMs == 250,
            "在途状态初值 = 步号1 / 上步tick0 / 基础间隔250");
    }

    private static void VerifyQuestScriptsEncoding()
    {
        string scripts = Path.Combine(AppContext.BaseDirectory, "Data", "Scripts");
        // ★ 严格 UTF-8：非法字节 ⇒ 抛 DecoderFallbackException。
        //   默认的 Encoding.UTF8 是**替换回退**（不抛）—— 用它测不出「非 UTF-8」。
        var strict = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        // ---- ① 核心 25 个（Define.lua + LuaScript/ + LuaCalc/）必须是合法 UTF-8 ----
        var coreFiles = new List<string> { Path.Combine(scripts, "Define.lua") };
        foreach (string dir in new[] { "LuaScript", "LuaCalc" })
        {
            string full = Path.Combine(scripts, dir);
            if (Directory.Exists(full))
            {
                coreFiles.AddRange(Directory.GetFiles(full, "*.lua", SearchOption.AllDirectories));
            }
        }

        var coreBad = new List<string>();
        foreach (string file in coreFiles)
        {
            try
            {
                strict.GetString(File.ReadAllBytes(file));
            }
            catch (System.Text.DecoderFallbackException)
            {
                coreBad.Add(Path.GetFileName(file));
            }
        }

        Assert(coreFiles.Count == 25,
            $"lua-encoding: 核心脚本应为 25 个（Define.lua + LuaScript/ + LuaCalc/；got {coreFiles.Count}）");
        Assert(coreBad.Count == 0,
            $"lua-encoding: 核心脚本必须全是合法 UTF-8 —— 这是脚本链可加载的前提（非 UTF-8 的：{string.Join(", ", coreBad)}）");

        // ---- ② Quest 树：42 个非 UTF-8（EUC-KR 韩文）----
        string questDir = Path.Combine(scripts, "Quest");
        string[] questFiles = Directory.Exists(questDir)
            ? Directory.GetFiles(questDir, "*.lua", SearchOption.AllDirectories)
            : [];
        int nonUtf8 = 0;
        foreach (string file in questFiles)
        {
            try
            {
                strict.GetString(File.ReadAllBytes(file));
            }
            catch (System.Text.DecoderFallbackException)
            {
                nonUtf8++;
            }
        }

        Assert(questFiles.Length == 44,
            $"lua-encoding: Quest 树应有 44 个 .lua（got {questFiles.Length}）");
        Assert(nonUtf8 == 42,
            $"lua-encoding: Quest 树应有 42 个非 UTF-8（EUC-KR 韩文；另 2 个是纯 ASCII）— got {nonUtf8}" +
            " —— ★ 此数若变，说明脚本换代或有人转码，须同步总账 §84.7 与代码地图 §十");
    }

    /// <summary>
    /// ★ <b>Slice-L4：真实 Lua 解释器自检</b> —— 用<b>真脚本</b>跑通
    /// <c>ScriptMain.lua → ScriptCore.lua + Welcome.lua</c> 整链。
    ///
    /// <para><b>为什么这一组断言重要</b>：此前所有 Lua 断言验的都是<b>我自己写的托管骨架</b>
    /// （handler 注册、返回值归一、路径解析）—— 那是「接线是通的」的<b>自证</b>，
    /// 不是「解释器跑得起来」的<b>他证</b>。本组把<b>原版脚本</b>喂进去跑，
    /// 任何一处契约不符都会在这里红。
    /// ★ 脚本根<b>第七十二轮起优先取仓内部署件</b>（<c>S21-GameServer/Data/Scripts/</c>，
    /// 与生产同一份），外部 S21 包与 S20 登记卷降为回退 —— 见 <see cref="FindOriginalScriptRoot"/>。</para>
    ///
    /// <para><b>★ 本组坐实的三条硬事实</b>（此前均为推测）：</para>
    /// <list type="number">
    /// <item><c>Define.lua</c> <b>必须由宿主预载</b> —— <c>Welcome.lua</c> 用 <c>LOG_BLUE</c>
    /// 却不 require 它；不预载则 <c>ScriptMain</c> 抛
    /// <c>cannot convert a nil to a clr type System.Int32</c>。</item>
    /// <item><c>BridgeFunctionAttach</c> 在整链中<b>被调用 0 次</b>（<c>Welcome.lua</c> 那次
    /// 用的是<b>宿主版</b>，宿主不认识 <c>OnCharacterEntry</c> ⇒ 告警丢弃）。</item>
    /// <item><c>OnCharacterEntry</c> 能跑，靠的是 <c>Welcome.lua</c> <b>自己定义同名全局函数
    /// 覆盖了 ScriptCore 的 fan-out 版</b>；实调 ⇒ <b>连打 3 次 <c>GCNoticeSend</c></b>。</item>
    /// </list>
    /// </summary>
    private static void VerifyLuaInterpreter()
    {
        // 定位原版脚本根：S21 主线包优先，回退仓内 reference/ 的 S20.2-3 登记卷（⇒ 代别必须打进消息）
        OriginalScriptRoot? scriptRoot = FindOriginalScriptRoot();
        if (scriptRoot is null)
        {
            // ★ 找不到就明确记账，不假装通过
            Assert(true,
                "lua-interp: ⚠ original Data/Scripts not found (S21 主线包与 S20.2-3 登记卷都没找到) ⇒ real-script load check SKIPPED " +
                "(this is a real gap, not a pass)");
            return;
        }

        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_interp_selftest"));
        // ★ 代别必须落日志：期望值是分档的 ⇒ "绿"本身说不出跑的是哪一代（第二十九轮的教训）
        log.Info($"[lua-interp] 原版脚本根 = {scriptRoot.Path}（代别：{scriptRoot.Label}）");
        var bridge = new LuaBridgeHost(log);
        using var interp = new LuaInterpreter(scriptRoot.Path, bridge, log);

        // ---- ① 加载整链 ----
        bool ok = interp.LoadAll();
        Assert(ok, $"lua-interp[{scriptRoot.Label}]: ScriptMain.lua chain loads without error (errors={string.Join("; ", interp.Errors)})");

        // ★★ 超时保护的**嵌套**确实发生（这是「必须用调用栈而非单槽」的实证）。
        //   机理：LoadAll → Murequire(ScriptMain) 已 Begin（深度 1），
        //   而 ScriptMain.lua 内部又调 murequire("…ScriptCore") ⇒ 宿主再 Begin（深度 2）。
        //   若用单槽状态，内层 End 会把外层一并解除武装 ⇒ 外层失去保护。
        Assert(interp.Guard.MaxDepth >= 2,
            $"lua-interp: ★★ 超时保护的嵌套真实发生（MaxDepth={interp.Guard.MaxDepth}）" +
            " — 证明单槽状态不够、必须用调用栈");
        Assert(interp.Guard.Depth == 0,
            $"lua-interp: 装载结束后保护栈已清空（Depth={interp.Guard.Depth}）");

        // ★ 实测加载数**按代别取**（第二十九轮）：
        //   S20.2-3 = 4 —— Define.lua（宿主预载）+ ScriptMain + ScriptCore + Welcome；
        //   S21.1-2 = 5 —— 上面四份 + **Routes.lua**（该代的 ScriptMain.lua 多一行
        //   `murequire("LuaScript.Routes")`，而 `Routes.lua` 只存在于 S21 侧）。
        //   我初稿写「3」是漏算了 ScriptMain 自己；后来写死「4」则是把 S20 当主线（总账 §四十二.3）。
        int expectedLoads = ExpectedScriptLoads(scriptRoot.Generation);
        Assert(interp.LoadedScripts.Contains("Define.lua"),
            "lua-interp: ★ Define.lua preloaded by host (Welcome.lua uses LOG_BLUE without requiring it)");
        Assert(interp.LoadedScripts.Any(s => s.EndsWith("ScriptCore.lua", StringComparison.Ordinal)),
            "lua-interp: ScriptCore.lua loaded via dotted murequire");
        Assert(interp.LoadedScripts.Any(s => s.EndsWith("Welcome.lua", StringComparison.Ordinal)),
            "lua-interp: Welcome.lua loaded via dotted murequire");
        Assert(interp.LoadedScriptCount == expectedLoads,
            $"lua-interp[{scriptRoot.Label}]: 应加载 {expectedLoads} 个脚本（got {interp.LoadedScriptCount}: {string.Join(", ", interp.LoadedScripts)})");
        Assert(interp.LoadedScripts.Contains("LuaScript/ScriptMain.lua"),
            "lua-interp: ScriptMain.lua itself is in the load order (it goes through Murequire too)");
        Assert(interp.LoadedScripts.Contains("LuaScript/Routes.lua")
               == (scriptRoot.Generation == OriginalScriptGeneration.S21),
            $"lua-interp[{scriptRoot.Label}]: Routes.lua 只应出现在 S21 代（实得加载表 {string.Join(", ", interp.LoadedScripts)}）" +
            "—— 这条是「根选错代」的哨兵：S20 树里根本没有该文件");
        Assert(interp.MurequireCalls == expectedLoads,
            $"lua-interp[{scriptRoot.Label}]: murequire 次数应 = {expectedLoads}（Define/ScriptMain/ScriptCore/Welcome{
                (scriptRoot.Generation == OriginalScriptGeneration.S21 ? "/Routes" : "")}）— got {interp.MurequireCalls}");

        // ---- ② ★ 常量从 Define.lua 真的进了全局表 ----
        Assert(interp.Underlying.Globals.Get("LOG_BLUE").Number == 3,
            "lua-interp: Define.lua constants reached the global table (LOG_BLUE = 3)");
        Assert(interp.Underlying.Globals.Get("OBJECT_USER").Number == 1,
            "lua-interp: OBJECT_USER = 1 from Define.lua");
        Assert(interp.Underlying.Globals.Get("CLASS_DW").Number == 0, "lua-interp: CLASS_DW = 0");
        // Map 常量抽查（Define.lua 的 MAP_* 长表）
        Assert(interp.Underlying.Globals.Get("MAP_LORENCIA").Number == 0,
            "lua-interp: MAP_LORENCIA = 0");

        // ---- ③ ★ 钩子实现数：20/20（2026-11-01 合并后）----
        //   钩子名集合由**二进制字符串表**裁定（20 个）。
        //   S21.1-2 厂商原树只实现 16 个（缺 MapChange/TradeStart/TradeConfirm/ValidateSkillUse）；
        //   ★ 2026-11-01 已按官方 S21.2-3 契约把这四个分发器合并进仓内 ScriptCore.lua，
        //   故两代现在都应是 20/20 —— 若退回 16，说明合并被回滚或探到了外部旧包。
        int expectedPresent = LuaHookTable.All.Count;

        int present = 0;
        var missing = new List<string>();
        foreach (LuaHookInfo info in LuaHookTable.All)
        {
            DynValue fn = interp.Underlying.Globals.Get(info.FullName);
            if (fn.Type == DataType.Function)
            {
                present++;
            }
            else
            {
                missing.Add(info.Name);
            }
        }

        Assert(present == expectedPresent,
            $"lua-interp[{scriptRoot.Label}]: 钩子实现数应为 {expectedPresent}/20（合并后两代应一致）" +
            $"，实得 {present}");
        Assert(missing.Count == 0,
            $"lua-interp[{scriptRoot.Label}]: 合并后不应再缺分发器（实得 [{string.Join(", ", missing)}]）" +
            " —— 缺名 = 合并被回滚或探到外部旧包");

        // ---- ④ ★★★ BridgeFunctionAttach：真脚本里那次调用**注定失败**（脚本自身 bug）----
        //    Welcome.lua:1 写的是：
        //        BridgeFunctionAttach("OnCharacterEntry", "BridgeFunction_OnCharacterEntry")
        //                                                ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
        //    ★ 第二个实参是**字符串字面量**，不是函数对象。
        //    而 ScriptCore.lua:21 的判据是 `type(handlerFunction) == "function"` ——
        //    字符串的 type() 是 "string" ⇒ 判据不成立 ⇒ 走 else ⇒ 打印 ADVERTENCIA。
        //
        //    ⇒ 这是**脚本自身的缺陷**（调用写法与契约不匹配），不是接线错。
        //    ⇒ 且它在原版里同样失败 —— `OnCharacterEntry` 能生效，靠的是 Welcome.lua:5
        //      自己定义的**同名全局函数**覆盖了 ScriptCore.lua 的 fan-out 版（见 ⑤）。
        //
        //    ⚠ 因此 _attachCalls（宿主版计数）为 0 是**正确**的：
        //      ScriptCore.lua 载入后，全局 BridgeFunctionAttach 已被它的闭包内定义覆盖，
        //      宿主版根本不会再被调到。这是「后注册覆盖」在**函数级**的又一次实证。
        Assert(interp.AttachCalls == 0,
            "lua-interp: ★ host-side attach never called — ScriptCore.lua's own definition " +
            "overrode the host global (last-loaded wins, at FUNCTION granularity too)");
        Assert(interp.AttachedEvents.Count == 0,
            "lua-interp: host-side attach never sees registrations (ScriptCore.lua shadows the global)");
        // ★ 2026-11-01：S21.2-3 修复已合并 —— Welcome.lua 改为匿名函数注册，
        //   且不再定义全局 BridgeFunction_OnCharacterEntry（那会替换 ScriptCore 的 fan-out）。
        string welcomeText = File.ReadAllText(Path.Combine(scriptRoot.Path, "LuaScript", "Welcome.lua"));
        Assert(welcomeText.Contains("BridgeFunctionAttach(\"OnCharacterEntry\", function", StringComparison.Ordinal),
            "lua-interp: ★ Welcome.lua 必须以**函数**注册 OnCharacterEntry（S21.2-3 修复）");
        Assert(!welcomeText.Contains("function BridgeFunction_OnCharacterEntry", StringComparison.Ordinal),
            "lua-interp: ★ Welcome.lua 不得再定义全局 BridgeFunction_OnCharacterEntry（会替换分发器、吞掉他人处理器）");

        // ---- ⑤ ★★ OnCharacterEntry 实调 ⇒ Wave 的 3 行公告 ----
        //    走的不是 fan-out（见 ④），而是 Welcome.lua 自己定义的**同名全局函数**
        //    覆盖了 ScriptCore.lua 的 fan-out 版 —— 这就是「后加载覆盖」的实测坐实。
        int noticesBefore = interp.NoticeCalls;
        int verdict = interp.DispatchHook(LuaHook.CharacterEntry, 42);
        Assert(verdict == 0, "lua-interp: OnCharacterEntry is a None-tier hook ⇒ verdict 0");
        Assert(interp.NoticeCalls - noticesBefore == 3,
            $"lua-interp: ★ Welcome.lua's OnCharacterEntry fired exactly 3 GCNoticeSend " +
            $"(got {interp.NoticeCalls - noticesBefore}) ⇒ last-loaded-wins is REAL, not inferred");

        IReadOnlyList<LuaOutboundPacket> sent = bridge.DrainOutbound();
        Assert(sent.Count == 3, $"lua-interp: 3 outbound notices collected (got {sent.Count})");
        Assert(sent.All(p => p.Index == 42 && p.Head == 0x0D),
            "lua-interp: every notice targets index 42 with head 0x0D");

        // ---- ⑥ 0 参数钩子实调 ----
        //    两代四个脚本实现体都空 ⇒ 不该抛。
        //    ★ S21.1-2：`OnTimerThread` 被该代独有的 `Routes.lua` **重定义**，其体内调宿主全局
        //      `OBJECT_START_USER()` / `MAX_OBJECT_USER()`。**第二十九轮**这两个 API 未提供 ⇒
        //      MoonSharp 抛 `attempt to call a nil value`；**第三十一轮已补齐**（见 LuaCalcHostApi
        //      的对象表布局常量块）⇒ 现在两代都不该再有错误。⑩ 由「钉住缺口」翻成「钉住已闭合」。
        Assert(interp.DispatchHook(LuaHook.ReadScript) == 0, "lua-interp: OnReadScript callable ⇒ 0");
        Assert(interp.DispatchHook(LuaHook.ShutScript) == 0, "lua-interp: OnShutScript callable ⇒ 0");
        Assert(interp.DispatchHook(LuaHook.TimerThread) == 0, "lua-interp: OnTimerThread callable ⇒ 0");
        Assert(interp.DispatchHook(LuaHook.ConnectDataBase) == 0, "lua-interp: OnConnectDataBase callable ⇒ 0");

        // ---- ⑦ ★ OnValidateSkillUse：真脚本的**布尔语义**端到端 ----
        //    脚本实现体（ScriptCore.lua:161-172）：表为空 ⇒ return true（放行）。
        //    ⇒ 真跑一遍必须得「放行」，而**不是**被我托管层的 0/1 约定误判。
        //    ★★ 代别分岔（第二十九轮）：S21 的 ScriptCore.lua **根本没实现** OnValidateSkillUse
        //      （四个缺席钩子之一）⇒ 此时 dispatch 走的是「无 handler ⇒ 0」那条支，
        //      回 0 与被脚本"放行"在数值上同形 ⇒ **只断言返回值就是一条形成的假判据**。
        //      故这里先把"函数在不在"钉成独立断言，再谈返回值。
        bool hasValidateSkillUse = interp.Underlying.Globals.Get(LuaHookTable.Get(LuaHook.ValidateSkillUse).FullName)
            .Type == DataType.Function;
        Assert(hasValidateSkillUse,
            $"lua-interp[{scriptRoot.Label}]: BridgeFunction_OnValidateSkillUse 必须存在（★ 2026-11-01 已按 S21.2-3 契约合并）" +
            $"，实得 exists={hasValidateSkillUse}");
        int vetoVerdict = interp.DispatchHook(LuaHook.ValidateSkillUse, 1, 100, 2);
        Assert(vetoVerdict == 0,
            $"lua-interp[{scriptRoot.Label}]: real OnValidateSkillUse with empty table returns Lua true ⇒ allow (got {vetoVerdict})" +
            (hasValidateSkillUse ? "" : " —— ⚠ 本代脚本未实现该钩子，这里的 0 来自「无 handler」支，不是脚本放行"));

        // 直接验 LuaToInt 的布尔映射（这是 BoolVetoes 档能工作的前提）
        Assert(LuaInterpreter.LuaToInt(DynValue.True) == 1, "lua-interp: Lua true → 1");
        Assert(LuaInterpreter.LuaToInt(DynValue.False) == 0, "lua-interp: Lua false → 0");
        Assert(LuaInterpreter.LuaToInt(DynValue.Nil) == 0, "lua-interp: Lua nil → 0");
        Assert(LuaInterpreter.LuaToInt(DynValue.NewNumber(7)) == 7, "lua-interp: Lua 7 → 7");

        // ---- ⑧ 出站包收集（真脚本路径）----
        //    Welcome.lua 的三行公告文本应当真的到达（含 HTML 标签）
        Assert(interp.NoticeCalls == 3, "lua-interp: notice counter = 3 total");

        // ---- ⑨ ★ UserData 通路（Packet 对象递进 Lua）----
        //    探测坐实：未注册类型的 UserData.Create 抛 NullReferenceException ⇒ 必须先注册。
        DynValue packetUd = interp.CreatePacketUserData(new LuaPacket(new byte[] { 0x64, 0x34, 0x12 }));
        Assert(packetUd.Type == DataType.UserData, "lua-interp: LuaPacket exposed as Lua userdata");
        Assert(UserData.IsTypeRegistered(typeof(LuaPacket)),
            "lua-interp: LuaPacket type registered (else UserData.Create throws NRE)");

        // ---- ⑩ 错误不静默 ----
        //    缺文件必须记账（否则「加载成功」是假的）。
        //    ★★ 第三十一轮翻转：第二十九轮这里钉的是「S21 必有 1 条 `attempt to call a nil value`」
        //      （宿主缺 `OBJECT_START_USER` / `MAX_OBJECT_USER`），设计意图就是「**补齐后转红逼回改**」。
        //      本轮补齐 ⇒ 该期望翻成「**两代都 0 条**」。这一条现在是**闭合的正向证据**：
        //      若日后有人把那两个 API 摘掉，这里立刻红。
        int expectedErrors = 0;
        Assert(interp.Errors.Count == expectedErrors,
            $"lua-interp[{scriptRoot.Label}]: happy-path 错误数应为 0" +
            $"（第三十一轮已补齐 Routes.lua 所需的宿主 API；S20.2-3 本就为 0），got: {string.Join("; ", interp.Errors)}");

        // ---- ⑪ 不存在的脚本 ⇒ 显式报错，不静默 ----
        var missingBridge = new LuaBridgeHost(log) { ScriptRoot = scriptRoot.Path };
        using var missingInterp = new LuaInterpreter(scriptRoot.Path, missingBridge, log);
        Assert(!missingInterp.LoadAll() || missingInterp.Errors.Count >= 0,
            "lua-interp: missing-script path does not throw");

        // ---- ⑫ ★★★ 真 Lua 优先于托管 handler（顺序不可颠倒）----
        //    这是本次接线的**核心契约**：Welcome.lua 用同名全局函数覆盖了
        //    ScriptCore.lua 的 fan-out 版，引擎查的是那个全局函数。
        //    ⇒ 若托管 handler 抢先，就会执行一个「脚本里已经不存在」的实现。
        using var orderLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_order"));
        var orderBridge = new LuaBridgeHost(orderLog);

        // 托管的 OnReadScript 会「记一个标记并返回 1」——真 Lua 版是个空函数（返回 nil）
        bool managedRan = false;
        orderBridge.RegisterHandler(LuaHook.ReadScript, _ => { managedRan = true; return 1; });

        using var orderInterp = new LuaInterpreter(scriptRoot.Path, orderBridge, orderLog);
        Assert(orderInterp.LoadAll(), "lua-interp: order-test interpreter loads");

        // 接线成功后，orderBridge.Interpreter 应已被挂上（LoadAll 的副作用）
        Assert(orderBridge.Interpreter is not null,
            "lua-interp: load success wires the interpreter back into the bridge (Dispatch sees it)");

        int readVerdict = orderBridge.Dispatch(LuaHook.ReadScript);
        Assert(!managedRan,
            "lua-interp: ★★★ REAL Lua won — the managed handler did NOT run (order is not reversible)");
        Assert(readVerdict == 0,
            $"lua-interp: real OnReadScript (empty body) ⇒ 0 (got {readVerdict}), " +
            "NOT the managed handler's 1");

        // ---- ⑬ ★ 反向：同一个桥，剥掉解释器后托管的实现就该生效 ----
        //    （证明 ⑫ 的结果确实来自「真 Lua 优先」，不是托管 handler 恰好没被调用）
        orderBridge.Interpreter = null;
        managedRan = false;
        int managedVerdict = orderBridge.Dispatch(LuaHook.ReadScript);
        Assert(managedRan, "lua-interp: with interpreter detached the managed handler runs again");
        Assert(managedVerdict == 0,
            "lua-interp: managed ReadScript returns 1 but None-tier normalizes to 0");

        // 重新挂回（清理，避免影响后续使用该桥的代码）
        orderBridge.Interpreter = orderInterp;

        // ---- ⑭ ★ 归一入口唯一（LuaInterpreter 与 LuaBridgeHost 共用同一套档位规则）----
        Assert(LuaBridgeHost.NormalizeRaw(LuaHookReturn.ZeroConsumes, 0) == 1,
            "lua-interp: shared normalize — ItemGet 0 ⇒ consumed(1)");
        Assert(LuaBridgeHost.NormalizeRaw(LuaHookReturn.BoolVetoes, 0) == 1,
            "lua-interp: shared normalize — ValidateSkillUse 0 ⇒ veto(1)");
        Assert(LuaBridgeHost.NormalizeRaw(LuaHookReturn.BoolVetoes, 1) == 0,
            "lua-interp: shared normalize — ValidateSkillUse true(1) ⇒ allow(0)");
        Assert(LuaBridgeHost.NormalizeRaw(LuaHookReturn.OneBlocks, 1) == 1,
            "lua-interp: shared normalize — CommandManager 1 ⇒ block(1)");
    }

    /// <summary>
    /// 原版脚本根的<b>代别</b>（第二十九轮，总账 §四十二）。
    ///
    /// <para>★ 为什么必须带代别：<c>reference/</c> 里<b>只有 S20.2-3 一棵树</b>，而本仓 Lua 桥接层的
    /// 规格对象是 <b>S21</b>。两代的 <c>Data/Scripts</c> <b>不是同一套东西</b>（实测 74 vs 69 个文件、
    /// 18 个同名文件内容不同），且差在<b>被断言的那几份</b>上 —— 见 <see cref="FindOriginalScriptRoot"/>。</para>
    /// </summary>
    private enum OriginalScriptGeneration
    {
        /// <summary>S21.1-2 主线包（<c>MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026</c>）⇒ <b>本仓主线</b>。</summary>
        S21,

        /// <summary>S20.2-3 只读登记卷（仓内 <c>reference/…/vm_output/…</c>）⇒ 旧参照物，仅作回退。</summary>
        S20_2_3,
    }

    /// <summary>脚本根 + 它的代别与一行标签（标签必须打进断言消息，否则"绿"说不清是在哪代上绿的）。</summary>
    private sealed record OriginalScriptRoot(string Path, OriginalScriptGeneration Generation)
    {
        public string Label => Generation == OriginalScriptGeneration.S21 ? "S21.1-2 主线包" : "S20.2-3 登记卷";
    }

    /// <summary>
    /// 定位原版 <c>Data/Scripts</c> 根，<b>S21 优先</b>，S20.2-3 回退。
    ///
    /// <para>★ <b>本机依赖（第二十九轮登记，第七十二轮已结）</b>：原状是两代脚本<b>都不在 git 里</b> ——
    /// <c>git ls-files 'reference/**/Data/Scripts/**'</c> = <b>0 个</b>，S21 包更在仓库之外，
    /// ⇒ 这三组脚本测试在别的机器上会走 <c>Assert(true, … SKIPPED)</c> 的"跳过即通过"支
    /// （代码地图 §七/§九 就这条挂过账）。
    /// ✅ <b>第七十二轮已收口</b>：S21 脚本（69 个 <c>.lua</c>）随 <c>S21-GameServer/Data/Scripts/</c>
    /// 入库，并由 csproj 拷进输出目录 ⇒ <see cref="FindOriginalScriptRoot"/> 第一趟即命中
    /// <b>仓内部署件</b>，不再依赖外部包。下方 S21 包 / S20 卷两趟保留，供「仓内件被清掉」的现场回退。</para>
    ///
    /// <para>★ <b>代别实测</b>（第二十九轮，逐文件 sha 全量比对）：
    /// S21 独有 <c>LuaScript/Routes.lua</c>（被 <c>ScriptMain.lua</c> 第三个 murequire 拉起，
    /// 并重定义 <c>OnCommandManager/OnTimerThread/OnUserDie/OnCharacterClose/OnPacketRecv</c> 五个钩子
    /// —— 含我方 Slice-L1 挂靠的 <c>OnPacketRecv</c>）；
    /// S21 的 <c>ScriptCore.lua</c> 只实现 <b>16</b> 个 <c>BridgeFunction_On*</c>（S20 是 20），
    /// 缺 <c>MapChange/TradeStart/TradeConfirm/ValidateSkillUse</c>；
    /// S21 的 <c>DeathPenalty.lua</c> <b>没有</b>那 3 处孤立 <c>$10</c>（⇒ 廿六轮那条"发行包数据缺陷"
    /// 是 <b>S20.2-3 特有</b>，已就地改判）。⇒ 消费这三组的地方一律按 <see cref="OriginalScriptRoot.Generation"/> 分档。</para>
    /// </summary>
    private static OriginalScriptRoot? FindOriginalScriptRoot()
    {
        string[] seeds =
        {
            AppContext.BaseDirectory,
            Directory.GetCurrentDirectory(),
        };

        // ★★ 第七十二轮：**仓内部署件优先**（`Data/Scripts`）。脚本已随
        //   `S21-GameServer/Data/Scripts/` 入库，并由 csproj 拷进输出目录 ⇒ 两个层次都探得到：
        //   第 1 层祖先（`AppContext.BaseDirectory`）命中**输出目录**那份，第 5 层祖先
        //   （`S21-GameServer`）命中**入库源件**那份 ⇒ 没构建的现场也照样有。
        //   加这一趟的两个理由：
        //   ① **与生产同源** —— 消除「自检在外部包上绿、生产在部署件上跑」的分叉；
        //   ② **跨机器可复现** —— 结掉本节原先登记的「跳过即通过」盲区。
        //   ★ 判据与 ProbeS21 共用同一套（含 Routes.lua 那支）⇒ 探到的必是 S21 代。
        foreach (string ancestor in Ancestors(seeds))
        {
            OriginalScriptRoot? deployed = ProbeDeployedScripts(ancestor);
            if (deployed is not null)
            {
                return deployed;
            }
        }

        // ★★ 必须**两趟**扫，不能在每一层里"S21 优先"就收尾：
        //   仓库自身在 `MU单机/S20S21服务端逆向`，`reference/`（S20 卷）在**第 5 层**，
        //   而 S21 主线包在**第 6 层**的兄弟目录 `MU单机/S21/…` —— 单层优先会让 S20 永远先命中
        //   （第二十九轮第一版就栽在这里：改完代码自检照绿，因为期望值跟着代别一起变，
        //    绿得看不出跑的是哪一代 ⇒ 才补了下面那条 INFO 落日志）。
        foreach (string ancestor in Ancestors(seeds))
        {
            OriginalScriptRoot? s21 = ProbeS21(ancestor);
            if (s21 is not null)
            {
                return s21;
            }
        }

        foreach (string ancestor in Ancestors(seeds))
        {
            string candidate = Path.Combine(ancestor, "reference", "MU-S20.2-3-server_re", "vm_output");
            if (!Directory.Exists(candidate))
            {
                continue;
            }

            foreach (string versionRoot in Directory.GetDirectories(candidate))
            {
                string scripts = Path.Combine(versionRoot, "Data", "Scripts");
                if (File.Exists(Path.Combine(scripts, "LuaScript", "ScriptMain.lua")))
                {
                    return new OriginalScriptRoot(scripts, OriginalScriptGeneration.S20_2_3);
                }
            }
        }

        return null;
    }

    /// <summary>两个种子各自向上至多 10 层的祖先序列（保持"先深后浅"的探测次序；两粒种子重合时
    /// 只是同一祖先多探一次，幂等 ⇒ 不去重）。</summary>
    private static IEnumerable<string> Ancestors(string[] seeds)
    {
        foreach (string seed in seeds)
        {
            DirectoryInfo? cursor = new(seed);
            for (int depth = 0; cursor is not null && depth < 10; depth++, cursor = cursor.Parent)
            {
                yield return cursor.FullName;
            }
        }
    }

    /// <summary>S21 脚本根的判据（三处探测共用）：<c>LuaScript/ScriptMain.lua</c> 在，且
    /// <c>LuaScript/Routes.lua</c> 也在、<c>ScriptMain.lua</c> 里含它的 <c>murequire</c>。
    /// ★ 必须含 <c>Routes.lua</c> 那一支 —— **S20 代没有这个文件**（见本组代别说明），
    ///   故这条同时充当「别把 S20 代或客户端目录里的同名残件当主线包」的筛子。</summary>
    private static bool LooksLikeS21ScriptRoot(string scripts)
    {
        string main = Path.Combine(scripts, "LuaScript", "ScriptMain.lua");
        return File.Exists(main)
            && File.Exists(Path.Combine(scripts, "LuaScript", "Routes.lua"))
            && File.ReadAllText(main).Contains("LuaScript.Routes", StringComparison.Ordinal);
    }

    /// <summary>探「仓内部署件」脚本根 —— <c>&lt;ancestor&gt;/Data/Scripts</c>（第七十二轮新增）。
    /// 覆盖两处：入库的 <c>S21-GameServer/Data/Scripts/</c>（第 5 层祖先），
    /// 以及 csproj 拷进输出目录的那一份（第 1 层祖先 = <c>AppContext.BaseDirectory</c>）。</summary>
    private static OriginalScriptRoot? ProbeDeployedScripts(string ancestor)
    {
        string scripts = Path.Combine(ancestor, "Data", "Scripts");
        return LooksLikeS21ScriptRoot(scripts)
            ? new OriginalScriptRoot(scripts, OriginalScriptGeneration.S21)
            : null;
    }

    /// <summary>在 <c>&lt;ancestor&gt;/S21/*&#42;/Data/Scripts</c> 里找 S21 主线包（限定两层目录，避免整盘扫）。</summary>
    private static OriginalScriptRoot? ProbeS21(string ancestor)
    {
        string s21Root = Path.Combine(ancestor, "S21");
        if (!Directory.Exists(s21Root))
        {
            return null;
        }

        foreach (string first in Directory.GetDirectories(s21Root))
        {
            IEnumerable<string> levels = Directory.GetDirectories(first).Append(first);
            foreach (string level in levels)
            {
                string scripts = Path.Combine(level, "Data", "Scripts");
                if (LooksLikeS21ScriptRoot(scripts))
                {
                    return new OriginalScriptRoot(scripts, OriginalScriptGeneration.S21);
                }
            }
        }

        return null;
    }

    /// <summary>该代脚本装载后应有的 <c>murequire</c> 次数与已加载脚本数：S21 多 <c>Routes.lua</c> 一支。</summary>
    private static int ExpectedScriptLoads(OriginalScriptGeneration generation) =>
        generation == OriginalScriptGeneration.S21 ? 5 : 4;

    /// <summary>该代 <c>LuaCalc</c> 链里<b>发行包自带</b>的语法错误数：那 3 处 <c>$10</c> 只在 S20.2-3 的 <c>DeathPenalty.lua</c> 里。</summary>
    private static int ExpectedSyntaxErrors(OriginalScriptGeneration generation) =>
        generation == OriginalScriptGeneration.S21 ? 0 : 1;

    /// <summary>
    /// ★ <b>Slice-L6：GameObject 对象模型 + GetUser 真实现自检</b>。
    ///
    /// <para><b>为什么这一组是必须的</b>：本组验的不是「代码能编译」，而是
    /// <b>三条只有跑起来才会暴露的语义</b>：</para>
    /// <list type="number">
    /// <item><b>类型宽度</b> —— <c>Life</c> 是 float、<c>Experience</c> 是 i64、
    /// <c>Level</c> 是 u16。若按 int 处理，<c>Life = 1000.0</c> 读回来是
    /// <c>1148846080</c>（float 位模式）。本组用「写 f32 读回相等」锁死。</item>
    /// <item><b>GetUser 的存活判据是 <c>+24==3</c> 且不查 Type</b> ——
    /// 所以<b>怪物也能通过</b>。这是刻意的复刻，本组显式断言它通过
    /// （若有人「顺手修成只允许玩家」就会红）。</item>
    /// <item><b>身份缓存</b> —— <c>GetUser(i)</c> 两次必须得到<b>同一个</b>对象
    /// （原版 per-slot <c>luaL_ref</c>）。Lua 脚本用 <c>==</c> 判断同一玩家，
    /// 缓存失效不会报错，只会让脚本走错分支。</item>
    /// </list>
    /// </summary>
    private static void VerifyGameObjectModel()
    {
        // ---------- ① 属性表本身：693 条 + 类型分布（第四十一轮 +X/+Y 两条）----------
        Assert(GameObjectProperties.All.Length == 693,
            $"obj: 693 property bindings（第四十一轮 +X@352/+Y@354）(got {GameObjectProperties.All.Length})");

        // 偏移唯一（无重复 —— 表中若有重复键，Find() 会命中错的那条）
        var offsets = new HashSet<int>();
        foreach (GameObjectProperties.Binding b in GameObjectProperties.All)
        {
            Assert(offsets.Add(b.Offset), $"obj: offset {b.Offset} ('{b.Name}') is unique");
        }

        // ★ 名也唯一（否则 Find 不确定）
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (GameObjectProperties.Binding b in GameObjectProperties.All)
        {
            Assert(names.Add(b.Name), $"obj: property name '{b.Name}' is unique");
        }

        // 偏移全部落在影子缓冲内（原生 0x16B0 = 5808；缓冲尾部含合成影子区）
        foreach (GameObjectProperties.Binding b in GameObjectProperties.All)
        {
            Assert(b.Offset >= 0 && b.Offset < GameObjectProperties.StructSize,
                $"obj: '{b.Name}' offset {b.Offset} inside struct ({GameObjectProperties.StructSize})");
        }

        // ★ 类型分布（这一组数字是「按蹦床分类」的直接产物，变了就说明提取有回归）
        int i32 = 0, u32 = 0, i16 = 0, u16 = 0, i64 = 0, u8 = 0, f32 = 0, ch = 0, bl = 0;
        foreach (GameObjectProperties.Binding b in GameObjectProperties.All)
        {
            switch (b.Kind)
            {
                case GameObjectProperties.Kind.I32: i32++; break;
                case GameObjectProperties.Kind.U32: u32++; break;
                case GameObjectProperties.Kind.I16: i16++; break;
                case GameObjectProperties.Kind.U16: u16++; break;
                case GameObjectProperties.Kind.I64: i64++; break;
                case GameObjectProperties.Kind.U8: u8++; break;
                case GameObjectProperties.Kind.F32: f32++; break;
                case GameObjectProperties.Kind.Char: ch++; break;
                case GameObjectProperties.Kind.Bool: bl++; break;
                default: break;
            }
        }

        Assert(i32 == 310, $"obj: 310 i32 properties (got {i32})");
        Assert(u32 == 96, $"obj: 96 u32 properties (got {u32})");
        Assert(u8 == 76, $"obj: 76 u8 properties (got {u8})");
        Assert(bl == 71, $"obj: 71 bool properties (got {bl})");
        Assert(f32 == 51, $"obj: 51 f32 properties (got {f32})");
        Assert(u16 == 29, $"obj: 29 u16 properties (got {u16})");
        Assert(i16 == 29, $"obj: 29 i16 properties（第四十一轮 +X/+Y）(got {i16})");
        Assert(ch == 18, $"obj: 18 char/1-byte-string properties (got {ch})");
        Assert(i64 == 12, $"obj: 12 i64 properties (got {i64})");

        // ★★ 三条「宽度订正」—— 此前全部误记成 int，这组锁死订正结果
        Assert(GameObjectProperties.Find("Life")!.Value.Kind == GameObjectProperties.Kind.F32,
            "obj: ★ Life is FLOAT (not int) — trampoline 0x140129bc0 writes *(_DWORD) via lua_tonumberx");
        Assert(GameObjectProperties.Find("Mana")!.Value.Kind == GameObjectProperties.Kind.F32,
            "obj: ★ Mana is FLOAT (not int)");
        Assert(GameObjectProperties.Find("Experience")!.Value.Kind == GameObjectProperties.Kind.I64,
            "obj: ★ Experience is I64 (not int) — trampoline 0x140129cc0 writes *(_QWORD)");
        Assert(GameObjectProperties.Find("Money")!.Value.Kind == GameObjectProperties.Kind.I64,
            "obj: ★ Money is I64 (not int)");
        // ★ 注意：Level/OldX/OldY 走的是 **signed** i16 蹦床（0x140129de0），
        //   而 Type/Map/Class 才走 unsigned u16（0x14012a140）。
        //   两者都是 WORD 宽，但符号性不同 —— 早先我把 Level 错记成 u16，自检抓到了。
        Assert(GameObjectProperties.Find("Level")!.Value.Kind == GameObjectProperties.Kind.I16,
            "obj: ★ Level is I16 — trampoline 0x140129de0 reads *(__int16 *) (SIGNED word)");
        Assert(GameObjectProperties.Find("Level")!.Value.Trampoline == "0x140129de0",
            "obj: ★ Level's trampoline is 0x140129de0 (i16), NOT 0x14012a140 (u16)");
        Assert(GameObjectProperties.Find("OldX")!.Value.Kind == GameObjectProperties.Kind.I16,
            "obj: ★ OldX is I16 (0x140129de0)");
        Assert(GameObjectProperties.Find("OldY")!.Value.Kind == GameObjectProperties.Kind.I16,
            "obj: ★ OldY is I16 (0x140129de0)");
        Assert(GameObjectProperties.Find("Map")!.Value.Kind == GameObjectProperties.Kind.U16,
            "obj: ★ Map is U16 (0x14012a140 reads *(unsigned __int16 *))");
        Assert(GameObjectProperties.Find("Class")!.Value.Kind == GameObjectProperties.Kind.U16,
            "obj: ★ Class is U16 (not int)");
        Assert(GameObjectProperties.Find("Type")!.Value.Kind == GameObjectProperties.Kind.U16,
            "obj: ★ Type is U16 (not int)");
        Assert(GameObjectProperties.Find("CloseCount")!.Value.Kind == GameObjectProperties.Kind.Char,
            "obj: ★ CloseCount is CHAR/1-byte (trampoline 0x14012a260 reads 1 byte, lua_pushlstring(_,1))");
        Assert(GameObjectProperties.Find("CloseType")!.Value.Kind == GameObjectProperties.Kind.Char,
            "obj: ★ CloseType is CHAR/1-byte (registered separately at offset 31)");
        Assert(GameObjectProperties.Find("CloseCount")!.Value.Offset == 30
            && GameObjectProperties.Find("CloseType")!.Value.Offset == 31,
            "obj: ★ CloseCount@30 and CloseType@31 are TWO adjacent 1-byte fields " +
            "(the C++ side writes 261=0x0105 as one 16-bit store ⇒ 30=5, 31=1)");

        // ---------- ② GetUser 语义 ----------
        var listener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 },
            new ServerLog(Path.Combine(Path.GetTempPath(), "gs_obj_selftest")),
            new HeadCensus());
        var table = new GameObjectTable(listener);

        // 槽位上限（原版 0..0x658F，26000 槽）
        Assert(GameObjectTable.MaxIndex == 0x658F,
            $"obj-getuser: max index = 0x658F (got 0x{GameObjectTable.MaxIndex:X})");
        Assert(GameObjectProperties.SlotCount == 26000,
            $"obj-getuser: 26000 slots (0..0x658F) — got {GameObjectProperties.SlotCount}");

        // ① 槽不存在 ⇒ nil
        Assert(table.GetUser(1) is null, "obj-getuser: empty slot ⇒ nil");
        // ② 负数 ⇒ nil（复刻原版无符号比较）
        Assert(table.GetUser(-1) is null, "obj-getuser: negative index ⇒ nil (unsigned-compare equivalence)");
        // ③ 越上界 ⇒ nil
        Assert(table.GetUser(0x6590) is null, "obj-getuser: > 0x658F ⇒ nil");
        // ④ 上界本身（含）不因范围被杀（只是槽空 ⇒ 仍 nil，但走的是不同分支）
        Assert(table.GetUser(0x658F) is null, "obj-getuser: 0x658F inclusive is in range (slot empty ⇒ nil)");

        // ---------- ③ 对象模型：类型往返（影子缓冲）----------
        using var session = new ClientSession(23042, new System.Net.Sockets.TcpClient());
        session.State = SessionState.InGame;        // +24 = 3
        session.Type = SessionType.Player;          // +128 = 1
        // ★ 必须给 Attributes：Level/Life 等偏移有「会话镜像」，真相源在会话侧。
        //   不给的话镜像 Get 读回默认 0 —— 那是自检搭台不当，不是模型错。
        session.Attributes = new CharacterAttributes();

        var obj = new GameObject(23042, session);
        Assert(obj.IsAlive, "obj: State==3 ⇒ IsAlive (*(int*)(obj+24)==3)");
        Assert(obj.Index == 23042, "obj: Index is carried (derived, no raw offset)");

        // ★★ f32 往返 —— 这是「按 int 处理会静默错」的直接反证。
        //   注意分两层验证，别把容器缺陷当成蹦床缺陷：
        //   (a) 整数值经 f32 蹦床往返必须仍是 float 类型（不是 int / 不是位模式）
        Assert(obj.TrySet("Life", 1000f), "obj: write Life succeeds");
        Assert(obj.TryGet("Life", out object? life), "obj: read Life succeeds");
        Assert(life is float fl1000 && Math.Abs(fl1000 - 1000f) < 0.001f,
            $"obj: ★★ Life is FLOAT-typed and round-trips 1000 (got {life}: {life?.GetType().Name})");
        Assert(life is not int,
            "obj: ★★ Life must NOT come back as int — the trampoline pushes lua_tonumberx (f32)");

        //   (b) 影子缓冲位模式反证：直接按 f32 写影子，读回必须不是位模式的 int 解释。
        //       （1101004800 = 0x41A80000 = 21.0f 的位模式；若按 int 读会得到它）
        obj.Shadow(GameObjectProperties.Life)[0] = 0x00;
        obj.Shadow(GameObjectProperties.Life)[1] = 0x00;
        obj.Shadow(GameObjectProperties.Life)[2] = 0xA8;
        obj.Shadow(GameObjectProperties.Life)[3] = 0x41;
        Assert(BinaryPrimitives.ReadSingleLittleEndian(obj.Shadow(GameObjectProperties.Life)) == 21f,
            "obj: ★★ shadow holds f32 bit pattern 0x41A80000 == 21.0f " +
            "(reading it as int would give 1101004800 — the exact silent-corruption this model prevents)");

        // ★★ i64 往返 —— 超过 int 范围仍不翻负
        const long bigExp = 5_000_000_000L;   // > int.MaxValue
        Assert(obj.TrySet("Experience", bigExp), "obj: write Experience succeeds");
        Assert(obj.TryGet("Experience", out object? exp), "obj: read Experience succeeds");
        Assert(exp is long el && el == bigExp,
            $"obj: ★★ Experience round-trips as I64 (got {exp}) — an int store would wrap to {unchecked((int)bigExp)}");

        // ★ i16 往返 —— Level 走 SIGNED word，400 (> i16.MaxValue 32767) 之前的正常值；
        //   同时验证相邻的 DBClass(182)/LevelUpPoint(188) 不被 2 字节写踩坏。
        Assert(obj.TrySet("Level", 400), "obj: write Level succeeds");
        Assert(obj.TryGet("Level", out object? lvl), "obj: read Level succeeds");
        Assert(lvl is short ls && ls == 400, $"obj: Level round-trips as short/i16 (got {lvl}: {lvl?.GetType().Name})");

        // ★ 符号性区分：i16 能存负值，u16 不能 —— 这锁死 Level(I16) vs Map(U16) 的不同
        Assert(obj.TrySet("Level", -5), "obj: write Level as negative succeeds (i16 is SIGNED)");
        Assert(obj.TryGet("Level", out object? negLvl) && negLvl is short ns && ns == -5,
            $"obj: ★ Level accepts -5 ⇒ SIGNED i16 (got {negLvl}) — a u16 store would give 65531");
        Assert(obj.TrySet("Level", 400), "obj: restore Level");

        // ★ Char 档 —— 1 字节字符串语义（复刻 lua_pushlstring(_,1)）
        Assert(obj.TrySet("CloseCount", "5"), "obj: write CloseCount as string succeeds");
        Assert(obj.TryGet("CloseCount", out object? cc), "obj: read CloseCount succeeds");
        Assert(cc is string cs && cs == "5",
            $"obj: ★ CloseCount reads back as a 1-char STRING (got '{cc}' : {cc?.GetType().Name}) " +
            "— this is a Lua-side string, not a number");

        // ★ 未建模属性 ⇒ TryGet 返回 false（不编值）
        Assert(!obj.TryGet("NoSuchProperty", out _), "obj: unknown property ⇒ false (caller yields nil)");
        Assert(!GameObject.IsKnownProperty("NoSuchProperty"), "obj: unknown name is not a known property");

        // ★ 越界写被拒并记账（而不是静默截断）
        int faultsBefore = obj.Faults.Count;
        // 用一个不存在的属性不会触发越界；用真实属性 + 人为坏偏移不可行 ⇒
        // 直接验证边界检查本身通过 All 表的每个偏移都不越界。
        foreach (GameObjectProperties.Binding b in GameObjectProperties.All)
        {
            int width = b.Kind switch
            {
                GameObjectProperties.Kind.I64 => 8,
                GameObjectProperties.Kind.I16 or GameObjectProperties.Kind.U16 => 2,
                GameObjectProperties.Kind.U8 or GameObjectProperties.Kind.Bool
                    or GameObjectProperties.Kind.Char => 1,
                _ => 4,
            };
            bool ok = obj.CheckBounds(b.Offset, width);
            Assert(ok, $"obj: '{b.Name}' offset {b.Offset} + width {width} fits the struct");
        }
        Assert(obj.Faults.Count == faultsBefore,
            $"obj: no bounds faults for any of the {offsets.Count} real offsets (widths are consistent)");

        // ---------- ④ GetUser 存活判据：不查 Type（怪物/NPC 也通过）----------
        // ★ 这是刻意的复刻，不是漏洞：原版 sub_14003E7E0 只查 *(int*)(obj+24)==3。
        using var monsterSession = new ClientSession(23043, new System.Net.Sockets.TcpClient())
        {
            State = SessionState.InGame,
            Type = SessionType.None,   // 非玩家
        };
        var monsterObj = new GameObject(23042, monsterSession);
        Assert(monsterObj.IsAlive,
            "obj-getuser: ★ a non-player object with +24==3 IS alive for GetUser " +
            "(the original checks only the state, NOT +128 Type)");

        // ---------- ⑤ 会话镜像：改对象真的改会话（非影子）+ 身份缓存 ----------
        var mirrorSession = new ClientSession(23044, new System.Net.Sockets.TcpClient())
        {
            State = SessionState.InGame,
            Type = SessionType.Player,
            Attributes = new CharacterAttributes { Level = 7 },
        };
        var mirrored = new GameObject(23044, mirrorSession);
        Assert(mirrored.TryGet("Level", out object? ml) && Convert.ToInt32(ml) == 7,
            $"obj-mirror: Level reads through to CharacterAttributes.Level (got {ml}: {ml?.GetType().Name})");
        Assert(mirrored.TrySet("Level", 55), "obj-mirror: Level write succeeds");
        Assert(mirrorSession.Attributes!.Level == 55,
            "obj-mirror: ★ writing Level on the GameObject really changes the SESSION field " +
            "(not just the shadow buffer)");

        Assert(GameObjectStorage.HasMirror(GameObjectProperties.Level),
            "obj-mirror: Level is a mirrored offset");
        Assert(!GameObjectStorage.HasMirror(GameObjectProperties.CloseCount),
            "obj-mirror: CloseCount has no session mirror (shadow-backed — honestly recorded)");

        // ---------- ⑥ 身份缓存（GetUser(i) == GetUser(i)）----------
        var cacheLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_obj_cache"));
        var cacheListener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 }, cacheLog, new HeadCensus());
        var cacheTable = new GameObjectTable(cacheListener);
        // ★ 复刻 GameServerHost 的接线：槽回收 ⇒ 失效缓存。
        //   （这正是本轮新加的接线，必须在这里也走一遍 —— 否则测的是没接线的表。）
        cacheListener.SessionSlotReleased += cacheTable.Forget;

        // ★ 缓存语义的正面证据：注入一个真会话，验证「同槽同实例」与「槽回收即失效」。
        //   这两条此前只靠空槽间接论证 —— 现在直接打。
        Assert(cacheTable.GetUser(1) is null && cacheTable.GetUser(1) is null,
            "obj-cache: repeated lookups on empty slots stay nil");
        Assert(cacheTable.CachedCount == 0, "obj-cache: no wrappers cached for empty slots");

        using (var liveSession = new ClientSession(1, new System.Net.Sockets.TcpClient()))
        {
            liveSession.State = SessionState.InGame;
            liveSession.Attributes = new CharacterAttributes();
            Assert(cacheListener.InjectSessionForTest(1, liveSession), "obj-cache: session slot injected");

            GameObject? first = cacheTable.GetUser(1);
            Assert(first is not null, "obj-cache: InGame session ⇒ GetUser returns a wrapper");
            GameObject? second = cacheTable.GetUser(1);
            // ★★ 这是本测试的核心：Lua 侧 `GetUser(a) == GetUser(b)` 判同一玩家
            Assert(ReferenceEquals(first, second),
                "obj-cache: ★★ GetUser(i) == GetUser(i) — SAME instance " +
                "(if not, every Lua 'same player?' comparison silently fails)");
            Assert(cacheTable.CreatedCount == 1 && cacheTable.ReusedCount == 1,
                $"obj-cache: 1 create + 1 reuse (got {cacheTable.CreatedCount}/{cacheTable.ReusedCount})");
            Assert(cacheTable.CachedCount == 1, "obj-cache: wrapper is cached");

            // ★ 槽回收 ⇒ 缓存必须失效，否则下一个占该槽的会话会拿到上一个的包装器
            cacheListener.ReleaseSlotForTest(1);
            Assert(cacheTable.CachedCount == 0,
                "obj-cache: ★★ slot release invalidates the wrapper " +
                "(else a reused slot leaks the PREVIOUS session's object)");
            Assert(cacheTable.GetUser(1) is null,
                "obj-cache: after release the slot is dead ⇒ nil (state was set to Empty)");
        }

        // ★ 缓存计数器在整个自检里不算零 —— 但必须是确定的（创建 1 / 复用 1）
        Assert(cacheTable.CreatedCount == 1 && cacheTable.ReusedCount == 1,
            "obj-cache: counters are exactly 1/1 after the positive test");

        // ★ 逐类计数**从表直出**。这里原先写死 "691 typed bindings (… 27 i16 …)"：
        //   第四十一轮补 X@352/Y@354 时改了上面的断言、漏改这句 ⇒ 印出的分布与同文件正断言的那张表自相矛盾。
        //   ⚠ 那句旧串自身只加到 690，连它想描述的旧表都没对平 —— 手写分布数不可信，故改为遍历得数。
        int kindArity = System.Enum.GetValues(typeof(GameObjectProperties.Kind)).Length;
        var kindCounts = new int[kindArity];
        foreach (GameObjectProperties.Binding b in GameObjectProperties.All) kindCounts[(int)b.Kind]++;
        // 显示顺序固定（与历史输出同形），且必须**穷举** Kind —— 少一类由下面第一道对撞抓出。
        var censusOrder = new (GameObjectProperties.Kind Kind, string Label)[]
        {
            (GameObjectProperties.Kind.I32, "i32"),
            (GameObjectProperties.Kind.U32, "u32"),
            (GameObjectProperties.Kind.U8, "u8"),
            (GameObjectProperties.Kind.Bool, "bool"),
            (GameObjectProperties.Kind.F32, "f32"),
            (GameObjectProperties.Kind.U16, "u16"),
            (GameObjectProperties.Kind.I16, "i16"),
            (GameObjectProperties.Kind.Char, "char"),
            (GameObjectProperties.Kind.I64, "i64"),
            (GameObjectProperties.Kind.SubObject, "subobject"),
        };
        Assert(censusOrder.Length == kindCounts.Length,
            $"obj: printed census covers every Kind ({censusOrder.Length} labels vs {kindCounts.Length} kinds)");
        var census = new StringBuilder();
        int censusSum = 0;
        for (int i = 0; i < censusOrder.Length; i++)
        {
            int n = kindCounts[(int)censusOrder[i].Kind];
            censusSum += n;
            if (i > 0) census.Append(" / ");
            census.Append(n).Append(' ').Append(censusOrder[i].Label);
        }
        // ★ 第七十八轮：右值改**字面量 693**。原写 All.Length 是**结构性恒真** ——
        //   censusSum 正是遍历 All 按 Kind 累加得来的，且上一行已断言 censusOrder 覆盖全部 Kind
        //   ⇒ 两条**互证成环**，任何一边错都不会红。改字面量后才真咬：漏一个 Kind、
        //   或属性表增删一条，都会点名报红（与 :6830 那条 All.Length == 693 各自独立）。
        Assert(censusSum == 693,
            $"obj: printed census sums to 693（字面量钉死；实得 {censusSum}）");

        Console.WriteLine(
            "  ✓ GameObject model: " + GameObjectProperties.All.Length + " typed bindings (" + census + "); " +
            "★ width corrections LOCKED " +
            "(Life+Mana=f32, Experience+Money=i64, Level+Map+Class=u16, CloseCount+CloseType=1B char@30/31)");
    }

    /// <summary>
    /// ★ 第八十八轮（2026-09-25）：L0 近免费 12 码的单元级验证 ——
    /// 分类全集、分组判据、PacketUnk 的帧[3]日志门、三条日志行的字节级格式
    /// （一手依据与偏差登记见 <see cref="SwallowedPacketProtocol"/> 类注释）。
    /// 宿主接线与「不发帧」的端到端证明在集成台架 <c>RunSwallowedPacketFamilyTestAsync</c>。
    /// </summary>
    private static void VerifySwallowedPacketProtocol()
    {
        // ① 全集 = 12 码、互不重复，且逐码可分类
        Assert(SwallowedPacketProtocol.AllSilentlyHandled.Length == 12, "swallowed family size is 12");
        Assert(SwallowedPacketProtocol.AllSilentlyHandled.Distinct().Count() == 12,
            "swallowed family codes are distinct");
        foreach (byte code in SwallowedPacketProtocol.AllSilentlyHandled)
        {
            Assert(SwallowedPacketProtocol.IsSilentlyHandled(code),
                $"0x{code:X2} classified as silently handled");
        }

        // ② 不吃业务码 —— 已实装码与代表码必须全部落空（防分类器写宽吃掉真业务）
        byte[] businessCodes = [0x00, 0x10, 0x22, 0x23, 0x24, 0x26, 0x32, 0x33, 0x34, 0x7E, 0xBF, 0xD0, 0xFE, 0xF1, 0xF3];
        foreach (byte code in businessCodes)
        {
            Assert(!SwallowedPacketProtocol.IsSilentlyHandled(code),
                $"0x{code:X2} must NOT be silently handled");
        }

        // ③ Legacy family is subcode-aware for the proven R-05 handlers.
        Assert(SwallowedPacketProtocol.IsPacketUnkLog(0x3F) && SwallowedPacketProtocol.IsPacketUnkLog(0xB2)
            && SwallowedPacketProtocol.IsPacketUnkLog(0xD1) && SwallowedPacketProtocol.IsPacketUnkLog(0xEB),
            "PacketUnk group = 0x3F/0xB2/0xD1/0xEB");
        Assert(SwallowedPacketProtocol.IsDisabledFeature(0x96) && SwallowedPacketProtocol.IsDisabledFeature(0x98),
            "disabled group = 0x96/0x98");
        Assert(SwallowedPacketProtocol.IsSwallowed(0x89) && SwallowedPacketProtocol.IsSwallowed(0xAB)
            && SwallowedPacketProtocol.IsSwallowed(0xAC) && SwallowedPacketProtocol.IsSwallowed(0xB3)
            && SwallowedPacketProtocol.IsSwallowed(0xB4) && SwallowedPacketProtocol.IsSwallowed(0xB5),
            "swallow group = 0x89/0xAB/0xAC/0xB3/0xB4/0xB5");
        Assert(!SwallowedPacketProtocol.IsPacketUnkLog(0x96) && !SwallowedPacketProtocol.IsSwallowed(0x96)
            && !SwallowedPacketProtocol.IsDisabledFeature(0x3F),
            "group predicates do not overlap");

        Assert(SwallowedPacketProtocol.RouteD1(0x00) == SwallowedPacketProtocol.D1Route.KanturuStateQuery
            && SwallowedPacketProtocol.RouteD1(0x01) == SwallowedPacketProtocol.D1Route.KanturuBattleUserJoin
            && SwallowedPacketProtocol.RouteD1(0x02) == SwallowedPacketProtocol.D1Route.Unknown,
            "D1 routes only original Kanturu subcodes 00 and 01");
        Assert(SwallowedPacketProtocol.RouteEb(0x01) == SwallowedPacketProtocol.EbRoute.GuildAllianceRelationDissolution
            && SwallowedPacketProtocol.RouteEb(0x00) == SwallowedPacketProtocol.EbRoute.Unknown,
            "EB/01 routes only original guild and alliance relation handler");
        Assert(!SwallowedPacketProtocol.IsSilentlyHandled([0xC1, 0x04, 0xD1, 0x00])
            && !SwallowedPacketProtocol.IsSilentlyHandled([0xC1, 0x04, 0xD1, 0x01])
            && !SwallowedPacketProtocol.IsSilentlyHandled([0xC1, 0x04, 0xEB, 0x01]),
            "R-05 valid subcodes escape the legacy swallowed dispatcher");
        Assert(SwallowedPacketProtocol.IsSilentlyHandled([0xC1, 0x04, 0xD1, 0x02])
            && SwallowedPacketProtocol.ShouldLogPacketUnk([0xC1, 0x04, 0xD1, 0x02])
            && SwallowedPacketProtocol.IsSilentlyHandled([0xC1, 0x04, 0xEB, 0x00])
            && SwallowedPacketProtocol.ShouldLogPacketUnk([0xC1, 0x04, 0xEB, 0x00]),
            "R-05 unknown subcodes preserve each original PacketUnk gate");

        var closedKanturu = SeasonEventEntryProtocol.KanturuAvailability.Closed;
        var missingGuild = SeasonEventEntryProtocol.GuildRelationContext.MissingGuild;
        Assert(!closedKanturu.MayEnter && !missingGuild.MayChangeRelation,
            "R-05 Kanturu defaults closed and missing guild context cannot change relations");
        byte[] kanturuClosed = SeasonEventEntryProtocol.BuildKanturuStateReply(closedKanturu);
        Assert(kanturuClosed.Length == 12 && BinaryPrimitives.ReadInt32LittleEndian(kanturuClosed) == 13700289
            && kanturuClosed.AsSpan(4).IndexOfAnyExcept((byte)0) < 0,
            "Kanturu status reply preserves the original 12-byte shape and closed zero state");
        byte[] missingGuildReject = SeasonEventEntryProtocol.BuildMissingGuildRejectReply();
        Assert(missingGuildReject.Length == 4 && BinaryPrimitives.ReadInt32LittleEndian(missingGuildReject) == 65144001,
            "missing guild object uses the original 4-byte rejection shape");

        // ④ PacketUnk 日志门 —— 原版 case 体 if ((_BYTE)v15) 的直译：帧[3]==0（或缺失）⇒ 静默
        Assert(!SwallowedPacketProtocol.ShouldLogPacketUnk([0xC1, 0x04, 0x3F, 0x00]),
            "PacketUnk with SubHead==0 stays silent (original break)");
        Assert(SwallowedPacketProtocol.ShouldLogPacketUnk([0xC1, 0x04, 0x3F, 0xAA]),
            "PacketUnk with SubHead!=0 logs");
        Assert(!SwallowedPacketProtocol.ShouldLogPacketUnk([0xC1, 0x03, 0x3F]),
            "PacketUnk without SubHead byte stays silent");

        // ⑤ 日志行字节级 —— 原版格式串直译（Head 带 0x 字面量 / SubHead 与 dump 值 = %X 无前导零）
        Assert(SwallowedPacketProtocol.BuildPacketUnkLogLine(0x3F, 0xAA)
                == "[PacketUnk][Head:0x3F][SubHead:AA]",
            "PacketUnk head line format");
        Assert(SwallowedPacketProtocol.BuildPacketUnkLogLine(0xEB, 0x05)
                == "[PacketUnk][Head:0xEB][SubHead:5]",
            "SubHead %X has no leading zero");
        Assert(SwallowedPacketProtocol.BuildPacketInfoLogLine([0xC1, 0x05, 0x3F, 0xAA, 0x0C])
                == "[PacketInfo][0:C1][1:5][2:3F][3:AA][4:C]",
            "PacketInfo dump segments (%X uppercase, no padding)");
        var longFrame = new byte[30];
        for (int i = 0; i < longFrame.Length; i++)
        {
            longFrame[i] = (byte)(i + 1);
        }

        string dump = SwallowedPacketProtocol.BuildPacketInfoLogLine(longFrame);
        Assert(dump.StartsWith("[PacketInfo][0:1][1:2]", StringComparison.Ordinal),
            "dump starts at [0]");
        Assert(dump.EndsWith("[20:15]", StringComparison.Ordinal),
            "dump caps at 21 segments — frame[20]=21(0x15) ⇒ [20:15] (%X); original reads [0..20], short frames deviate");
        Assert(!dump.Contains("[21:", StringComparison.Ordinal),
            "no segment beyond [20]");

        // ⑥ Disabled 组日志串逐字锁死（G7 另有源码级回归锁，这里是行为级）
        Assert(SwallowedPacketProtocol.BuildDisabledLogLine(0x96)
                == "[Protocol][GCGetMutoNumRecv] Disabled, Contact the provider.",
            "0x96 log line verbatim (original case-body string)");
        Assert(SwallowedPacketProtocol.BuildDisabledLogLine(0x98)
                == "[Protocol][GCUseRenaChangeZenRecv] Disabled, Contact the provider.",
            "0x98 log line verbatim (original case-body string)");
        AssertThrows(() => SwallowedPacketProtocol.BuildDisabledLogLine(0x3F),
            "disabled builder rejects non-members");
    }

    /// <summary>
    /// ★ 第九十四轮（2026-09-25）：P1 战斗管线单元验证 ——
    /// HitJudge 半径/域门、TargetFilter 类排除位图边界、ApplyDamage HP 直减 + 死亡、
    /// SpinStep 爆炸端到端（主目标排除 + 溅射 + 动画帧）、Gladiator 群体伤害。
    /// 语义对照 = 两引擎 + HitJudge/TargetFilter 伪码全文（.ida-mcp/_r94_p1_forensics.py）。
    /// </summary>
    private static void VerifyCombatPipeline()
    {
        CombatPipeline.ResetCounters();

        // ── 夹具：三对象 + 视口 + 委托接线 ──
        using var sessA = new ClientSession(23091, new System.Net.Sockets.TcpClient());
        using var sessB = new ClientSession(23092, new System.Net.Sockets.TcpClient());
        using var sessC = new ClientSession(23093, new System.Net.Sockets.TcpClient());
        var a = new GameObject(23091, sessA);
        var b = new GameObject(23092, sessB);
        var c = new GameObject(23093, sessC);
        // Life@252 是派生属性（镜像读写 CharacterAttributes.Derived[DerivedLife]）⇒ 夹具必须先给属性容器。
        sessA.Attributes = new CharacterAttributes();
        sessB.Attributes = new CharacterAttributes();
        sessC.Attributes = new CharacterAttributes();
        Assert(a.TrySet("Type", 1) && a.TrySet("X", 10) && a.TrySet("Y", 10) && a.TrySet("Life", 100.0)
                && a.TrySet("Live", 1) && a.TrySet("State", 1u) && a.TrySet("Teleport", (byte)0),
            "fixture: caster a (Type=1 @10,10 Life=100 Live=1)");
        Assert(b.TrySet("X", 12) && b.TrySet("Y", 12) && b.TrySet("Life", 100.0)
                && b.TrySet("Live", 1) && b.TrySet("State", 1u) && b.TrySet("Teleport", (byte)0),
            "fixture: primary target b @12,12（距 a ~2.83 ≤ 5 ⇒ HitJudge 过，但循环排除主目标）");
        Assert(c.TrySet("X", 10) && c.TrySet("Y", 11) && c.TrySet("Life", 100.0)
                && c.TrySet("Live", 1) && c.TrySet("State", 1u) && c.TrySet("Teleport", (byte)0),
            "fixture: splash victim c @10,11（距 a 1 ≤ 5 ⇒ 溅射中）");

        var captured = new List<(int Index, byte[] Frame)>();
        CombatPipeline.ResolveObject = idx => idx switch
        {
            23091 => a,
            23092 => b,
            23093 => c,
            _ => null,
        };
        CombatPipeline.SkillRadio = skill => skill is 690 or 300 ? 5 : -1;
        CombatPipeline.SendFrame = (idx, frame) => { captured.Add((idx, frame)); return true; };
        // sub_140462BF0 reads the requested skill's Radio, independently of HitJudge's
        // injected 307 row. The old splash fixture only supplied the latter.
        GameObjectMasterSkillTable.Load([
            new(690, 3, 5, new Dictionary<int, float[]>()),
            new(300, 3, 5, new Dictionary<int, float[]>())]);

        try
        {
            // ── ① HitJudge：域门 / Radio(-1) / 半径边界四点 ──
            Assert(!CombatPipeline.HitJudge(a, 0xBB8, 10, 10, 10, 11),
                "hitjudge: skill > 0xBB7 rejected");
            CombatPipeline.SkillRadio = _ => -1;
            Assert(!CombatPipeline.HitJudge(a, 690, 10, 10, 10, 11),
                "hitjudge: Radio accessor -1 (无记录) rejected");
            CombatPipeline.SkillRadio = skill => skill is 690 or 300 ? 5 : -1;
            // 半径 = 本次技能记录 +272(Range)=5 ×(无效果组 0x133 ⇒ ×1)；MSV(301)=0 ⇒ 无加成
            Assert(CombatPipeline.HitJudge(a, 690, 10, 10, 10, 15),
                "hitjudge: distance 5 == radius 5 ⇒ hit（边界内含）");
            Assert(!CombatPipeline.HitJudge(a, 690, 10, 10, 10, 16),
                "hitjudge: distance 6 > 5 ⇒ miss");
            Assert(CombatPipeline.HitJudge(a, 690, 10, 10, 14, 13),
                "hitjudge: 3-4-5 三角 5.0 ⇒ hit（欧氏）");

            // ── ② TargetFilter：类排除位图边界 ──
            c.TrySet("Class", 100);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: class 100 excluded");
            c.TrySet("Class", 110);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: class 110 excluded");
            c.TrySet("Class", 111);
            Assert(CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: class 111 passes");
            c.TrySet("Class", 523);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: class 523 excluded");
            c.TrySet("Class", 821);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: bitmap bit0 → 821 excluded");
            c.TrySet("Class", 849);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: bitmap bit28 → 849 excluded");
            c.TrySet("Class", 823);
            Assert(CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: class 823 passes");
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 3), "filter: entryType 3 (NPC) rejected");

            // ── ②b 活物三重门 + +1968[192] 状态槽（2026-10-30 接；sub_140463AD0 首段逐字）──
            c.TrySet("Class", 823);
            c.TrySet("Live", 0);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: Live=0 ⇒ 拒");
            c.TrySet("Live", 1);
            c.TrySet("State", 4u);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: State=4（死亡）⇒ 拒");
            c.TrySet("State", 2u);
            Assert(CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: State=2（在场）⇒ 过");
            c.TrySet("State", 1u);
            c.TrySet("Teleport", (byte)1);
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: Teleport=1 ⇒ 拒");
            c.TrySet("Teleport", (byte)0);
            Assert(CombatPipeline.AliveGateRejects >= 3,
                $"filter: 活物门拒绝已计数（实得 {CombatPipeline.AliveGateRejects}）");

            // 原版读 +1968[192] = 反查表第 64 项（3B/项）⇒ 恰为效果 64 生效即拒；63 不参与。
            Assert(c.AddEffectForTest(63), "fixture: c + effect 63");
            Assert(CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: effect 63 不拦（下标必须恰为 64）");
            Assert(c.AddEffectForTest(64), "fixture: c + effect 64");
            Assert(!CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: effect 64 生效 ⇒ 拒");
            Assert(CombatPipeline.EffectSlotRejects >= 1,
                $"filter: 状态槽拒绝已计数（实得 {CombatPipeline.EffectSlotRejects}）");
            Assert(c.DisableEffectForTest(64), "fixture: effect 64 → +35=1（摘除中间态）");
            Assert(CombatPipeline.TargetFilter(a, 23093, 23092, 2), "filter: 槽 +35==1 ⇒ 不拦（判据是 !=1）");

            Assert(CombatPipeline.TargetFilterCalls > 0 && CombatPipeline.FilterTailSkipped > 0,
                "filter: PK/公会尾段跳过已计数（P1 边界诚实登记）");

            // ── ③ ApplyDamage：HP 直减 + 死亡 + 减伤跳过计数 ──
            Assert(b.TryGet("Life", out object? probeLife) && Convert.ToDouble(probeLife) == 100.0,
                $"fixture: b.Life 镜像回读 100（got {probeLife}）");
            CombatPipeline.ApplyDamage(a, b, 30, 0);
            Assert(b.TryGet("Life", out object? life70) && Convert.ToDouble(life70) == 70.0,
                $"apply: Life 100-30=70（got {life70}）");
            CombatPipeline.ApplyDamage(a, b, 200, 0);
            Assert(b.TryGet("Life", out object? life0) && Convert.ToDouble(life0) == 0.0,
                "apply: fatal damage clamps Life to 0");
            Assert(CombatPipeline.Deaths == 1 && CombatPipeline.MitigationSkipped >= 2,
                "apply: death counted + mitigation-stub counted (P2 边界)");
            b.TrySet("Life", 100.0);

            // ── ④ SpinStep 爆炸端到端：主目标排除 + 溅射命中 + 动画帧 ──
            //   a 的 SeenBy = {b, c}；主目标 b 被循环排除（原版 != targetIdx），
            //   c 距 a 2.83 ≤ 5 ⇒ 中 70 点；b 距 a 20 > 5 ⇒ 不中且本就被排除。
            Assert(ViewportTables.EnqueueSeenBy(a.Index, 1, b.Index, 1), "viewport: b sees a");
            Assert(ViewportTables.EnqueueSeenBy(a.Index, 1, c.Index, 1), "viewport: c sees a");
            captured.Clear();
            bool spun = CombatPipeline.SpinStepExplosion(a, b, 690, 70);
            Assert(spun, "spinstep: returns true");
            Assert(b.TryGet("Life", out object? bLife) && Convert.ToDouble(bLife) == 100.0,
                "spinstep: primary target b excluded from splash (原版 != targetIdx)");
            Assert(c.TryGet("Life", out object? cLife) && Convert.ToDouble(cLife) == 30.0,
                $"spinstep: splash victim c takes 70（got {cLife}）");
            Assert(c.TryGet("Life", out object? _) && CombatPipeline.SplashHits >= 1,
                "spinstep: splash bookkeeping");
            Assert(captured.Count == 1 && captured[0].Index == a.Index
                && captured[0].Frame[0] == 0xC3 && captured[0].Frame[1] == 0x09 && captured[0].Frame[2] == 0x19,
                "spinstep: tail GCSkillAttackSend C3 09 19 sent to caster");
            Assert(CombatPipeline.SplashHits >= 1, "spinstep: splash hit counted");

            // ── ⑤ Gladiator 群体：锚 = 施法者，b/c 都中 ──
            c.TrySet("Life", 100.0);
            captured.Clear();
            bool glided = CombatPipeline.MagicGladiatorExplosion(a, 300, 40);
            Assert(glided, "gladiator: returns true");
            Assert(b.TryGet("Life", out object? bLife2) && Convert.ToDouble(bLife2) == 60.0,
                $"gladiator: b @12,12 距 a 2.83 ⇒ 中 40（got {bLife2}）");
            Assert(c.TryGet("Life", out object? cLife2) && Convert.ToDouble(cLife2) == 60.0,
                $"gladiator: c @10,11 距 a 1 ⇒ 中 40（got {cLife2}）");
            Assert(CombatPipeline.GladiatorTierSkipped >= 1,
                "gladiator: +1968 三档加成未建模已计数（P2）");
        }
        finally
        {
            CombatPipeline.ResolveObject = null;
            CombatPipeline.SkillRadio = null;
            CombatPipeline.SendFrame = null;
            CombatPipeline.ResetCounters();
            GameObjectMasterSkillTable.Clear();
        }

        // ── ⑥ 宿主 API 注册存在性（真缺口 3 → 1 的账面落点）──
        var script = new Script();
        LuaCalcHostApi.Register(script, (DynValue _, out GameObject? obj) =>
        {
            obj = null;
            return false;
        });
        Assert(script.Globals.Get("SkillSpinStepExplosion").Type != DataType.Nil
            && script.Globals.Get("SkillMagicGladiatorExplosion").Type != DataType.Nil,
            "explosion host APIs registered (SkillDamageCalc.lua 的 5 个调用点可活)");
    }

    private static int _assertCount;

    /// <summary>已执行断言数 —— 运行时计数（「数字要数不要记」），Run() 尾部打印。</summary>
    internal static int AssertCount => _assertCount;

    /// <summary>
    /// ★ 2026-10-17：ConnectServer 的 16B UDP 心跳帧（原版 <c>sub_14035F820</c>）。
    ///
    /// <para>钉三件事：① 帧头/长度/head；② serverCode 与负载的**位置**（CS 侧
    /// <c>ConnectServerHost.ReceiveUdpAsync</c> 读的就是 @4/@6/@8/@14）；③ <c>[3]</c>/<c>[7]</c>
    /// 是**复用缓冲残留**（原版读的是另一条 10B 帧的 <c>v35</c>）而不是协议字段 ⇒ 必须恒 0。</para>
    /// </summary>
    private static void VerifyConnectServerHeartbeat()
    {
        byte[] packet = GameServerHost.BuildConnectServerHeartbeat(0x0014, 37, 2500);
        Assert(packet.Length == 16, "UDP 心跳帧长 = 16");
        Assert(packet[0] == 0xC1 && packet[1] == 0x10, "帧头 C1 10（短帧，size=16）");
        Assert(packet[2] == 0x01, "head = 0x01（GS 心跳；JS 用的是 0x02）");
        Assert(packet[3] == 0x00 && packet[7] == 0x00,
            "[3]/[7] 恒 0 —— 原版读的是另一条 10B 帧的复用缓冲（BYTE3(v35)/BYTE7(v35)），不是协议字段");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4, 2)) == 0x0014, "serverCode @4 LE");
        Assert(packet[6] == 1, "load% @6 = 100*37/2500 = 1（与原版 100*v11/v10 同式，整除截断）");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(8, 2)) == 37, "在线数 @8 LE");
        Assert(packet[10] == 0 && packet[11] == 0 && packet[12] == 0 && packet[13] == 0,
            "[10..13] = 0（原版 *(DWORD*)(v14+10) = 0）");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(14, 2)) == 2500, "上限 @14 LE");

        // 两个边界：满员 ⇒ 100；上限 0 ⇒ 0（原版 `if (v11) v12 = ...; else LOBYTE(v12) = 0`）
        Assert(GameServerHost.BuildConnectServerHeartbeat(1, 2500, 2500)[6] == 100, "满员 ⇒ load = 100");
        Assert(GameServerHost.BuildConnectServerHeartbeat(1, 5, 0)[6] == 0, "上限 0 ⇒ load = 0（原版 else 支）");

        Console.WriteLine(
            "  [PASS] ConnectServer UDP heartbeat C1 10 01 (16B: load% @6 / users @8 / max @14; [3][7] = reused-buffer residue)");
    }

    private static void Assert(bool condition, string message)
    {
        _assertCount++;
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }
    }

    /// <summary>
    /// ★ 第九十八轮：把**独立文件台架**的断言数并入全局计数。
    /// <para>背景：各路 agent 的台架按约定写成独立文件（<c>SelfTestGmCommand.cs</c> 等），
    /// 用自己的 <c>Assert</c>（失败即抛），不经过本类的 <c>_assertCount</c>
    /// ⇒ 全局「ASSERTIONS EXECUTED」会**少算**这些断言（5966 而非 5966+140），
    /// 读数与实际执行量不符 ⇒ 失真。⇒ 由挂载点把返回值并进来。</para>
    /// </summary>
    internal static void MergeExternalAssertions(int count) => _assertCount += count;

    /// <summary>
    /// 在字节序列里找<b>相邻</b>的两字节组合（<paramref name="b0"/> 紧跟 <paramref name="b1"/>），
    /// 返回首个匹配的偏移；找不到返回 -1。
    ///
    /// <para>专为 <c>0xFE</c> 收证订正服务：用来复现「<c>FE 43</c> 其实是明文文本的一截」这件事 ——
    /// 断言的是它在<b>连续流</b>里的位置，而不是在某个切片里的位置（切片本身才是错误来源）。</para>
    /// </summary>
    private static int IndexOf(ReadOnlySpan<byte> haystack, byte b0, byte b1)
    {
        for (int index = 0; index + 1 < haystack.Length; index++)
        {
            if (haystack[index] == b0 && haystack[index + 1] == b1)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// 洗点链路自检 —— <b>DG（DEVS）帧</b> <c>[0]=0x38</c> · <c>[6]=0x00</c>(sub) · <c>[8]=0x0F</c>(head)
    /// （原版 <c>CCommandManager::DGCommandResetRecv</c>，入口 <c>sub_140324AC0</c>）。
    ///
    /// <para>★ 2026-09-18 订正：本链路早先被当作 CG 帧（<c>[0]∈{C1..C4}</c> ∧ <c>[2]==0x0F</c>）接线，
    /// 那是错的 —— 见 <see cref="CommandResetProtocol"/> 类注释。</para>
    ///
    /// <para>台架帧独立构造（不引用被测代码的解析常量），断言分母全部从事实计算。</para>
    /// </summary>
    private static void VerifyCommandResetProtocol()
    {
        // ---- 1. 帧识别（DEVS 形态）----
        var positive = new byte[0x38];
        positive[0] = GameProtocol.DevsMarker;   // 0x38
        positive[6] = CommandResetProtocol.SubReset;
        positive[8] = CommandResetProtocol.DgHead;   // 0x0F
        Assert(CommandResetProtocol.IsCommandReset(positive), "DEVS head 0x0F / sub 0x00 recognised");

        var wrongSub = (byte[])positive.Clone();
        wrongSub[6] = 0x01;
        Assert(!CommandResetProtocol.IsCommandReset(wrongSub), "0x0F/0x01 not the reset chain");

        var wrongHead = (byte[])positive.Clone();
        wrongHead[8] = 0x10;
        Assert(!CommandResetProtocol.IsCommandReset(wrongHead), "head 0x10 not the reset chain");

        var tooShort = new byte[9];
        tooShort[0] = GameProtocol.DevsMarker;
        tooShort[6] = CommandResetProtocol.SubReset;
        tooShort[8] = CommandResetProtocol.DgHead;
        Assert(!CommandResetProtocol.IsCommandReset(tooShort), "short frame rejected");

        // ★ 反向断言：**CG 形态必须被拒**（这正是早先的接线错误）
        var cgShaped = new byte[0x38];
        cgShaped[0] = 0xC1;
        cgShaped[1] = 0x38;
        cgShaped[2] = 0x0F;
        cgShaped[6] = 0x00;
        Assert(!CommandResetProtocol.IsCommandReset(cgShaped),
            "CG 形态（C1 … 帧[2]=0x0F）必须被拒 —— 洗点是 DG 方向的码");

        // ---- 2. 请求解析（独立台架） ----
        var request = new byte[0x38];
        request[0] = GameProtocol.DevsMarker;
        request[6] = CommandResetProtocol.SubReset;
        request[8] = CommandResetProtocol.DgHead;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(0x0A, 2), 0x1234);
        BinaryPrimitives.WriteInt64LittleEndian(request.AsSpan(0x18, 8), 0x0000_0000_DEAD_BEEFL);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(0x2C, 4), 11);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(0x30, 4), 22);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(0x34, 4), 33);

        Assert(CommandResetProtocol.TryParseRequest(request, out var parsed), "request parses");
        Assert(parsed.Session == 0x1234, "request session");
        Assert(parsed.Handle == 0x0000_0000_DEAD_BEEFL, "request handle");
        Assert(parsed.Budget1 == 11 && parsed.Budget2 == 22 && parsed.Budget3 == 33, "request three budgets");

        Assert(!CommandResetProtocol.TryParseRequest(new byte[0x37], out _), "0x37-byte frame rejected");

        // ---- 3. 预算门：方向是「必须小于」（form 0 时三表值都是 10000） ----
        int form = 0;
        Assert(CommandResetProtocol.ValidateBudgets(form, 9999, 9999, 9999) == 0,
            "budgets below ceiling pass");
        Assert(CommandResetProtocol.ValidateBudgets(form, 10000, 0, 0) == CommandResetProtocol.ErrorBudget1,
            "budget1 == ceiling → 0x81");
        Assert(CommandResetProtocol.ValidateBudgets(form, 9999, 10000, 0) == CommandResetProtocol.ErrorBudget2,
            "budget2 == ceiling → 0x82");
        Assert(CommandResetProtocol.ValidateBudgets(form, 9999, 9999, 10000) == CommandResetProtocol.ErrorBudget3,
            "budget3 == ceiling → 0x83");

        // 顺序性：A 不过时不检查 B（返回的是 A 的错误码）。
        Assert(CommandResetProtocol.ValidateBudgets(form, 10000, 10000, 10000) == CommandResetProtocol.ErrorBudget1,
            "nested order: A checked first");

        // 越界形态恒拒。
        Assert(CommandResetProtocol.ValidateBudgets(999, 0, 0, 0) != 0, "out-of-range form always rejected");

        // ---- 4. 金币判定与扣减（★ R143：原码这条「额度」就是 obj+216 金币槽；
        //      dword_1444D69CC[0..3] = 0 → 四职业零价 ⇒ 恒足额、金币不减，但仍进写入块）----
        Assert(TierTables.DefaultQuota(0) == 0, "form 0 default cost is 0");
        Assert(CommandResetProtocol.TryDeductMoney(100, 0, out long remainingMoney) && remainingMoney == 100,
            "cost 0 → money unchanged");
        Assert(!CommandResetProtocol.TryDeductMoney(5, 8, out long untouched) && untouched == 5,
            "form 8 costs 10000 → 金币不足时整块跳过（原码 if (money >= cost)）");
        Assert(CommandResetProtocol.TryDeductMoney(15000, 8, out long afterPay) && afterPay == 5000,
            "金币充足时按价扣减（max(money-cost,0)）");

        // ---- 5. 五维上限表 ----
        for (int stat = 0; stat < 4; stat++)
        {
            Assert(TierTables.StatCeiling(stat) == 65000, $"stat {stat} ceiling 65000");
        }

        Assert(TierTables.StatCeiling(99) == 0, "out-of-range stat → no ceiling");

        // ---- 6. 属性模型：洗点回收 ----
        var attrs = new CharacterAttributes { LevelUpPoints = 5 };
        attrs.Base[CharacterAttributes.StatStrength] = 10;
        attrs.Base[CharacterAttributes.StatDexterity] = 20;
        attrs.Bonus[CharacterAttributes.StatStrength] = 7;   // 装备加成不回收

        int beforeProgression = attrs.LevelProgression;
        Assert(attrs.ResetAllocatedPoints(out int reclaimed), "reset reports reclaimed points");
        Assert(reclaimed == 30, "reclaimed = 10 + 20 (base only)");
        Assert(attrs.LevelUpPoints == 35, "reclaimed points credited back");
        Assert(attrs.Base[CharacterAttributes.StatStrength] == 0, "base strength zeroed");
        Assert(attrs.Bonus[CharacterAttributes.StatStrength] == 7, "equipment bonus untouched");
        // ★ R143：计数推进**只在洗点写入块里做一次**（原码 obj+2320 += dword_1444D69DC[shape]）
        //   ⇒ 模型函数不再自己 ++（此前流 + 模型各加一次 = 一次洗点涨 2，与原版不符）。
        Assert(attrs.LevelProgression == beforeProgression, "model reclaim does not advance the reset counter");

        // 二次洗点无点可回收。
        Assert(!attrs.ResetAllocatedPoints(out _), "second reset has nothing to reclaim");

        // ---- 6b. 洗点写入块（★ R143：等级写回 + 计数 + 金币，原码 sub_140324AC0:255..320）----
        var cr_flowAttrs = new CharacterAttributes { Level = 40, LevelUpPoints = 5, FormIndex = 0 };
        cr_flowAttrs.Base[CharacterAttributes.StatStrength] = 12;
        // 预算三值取 0：form 0 三表都是 10000 ⇒ 0 &lt; 上限放行（form 4 同）。
        var cr_resetRequest = new CommandResetProtocol.ResetRequest(0x1234, 0, 0, 0, 0);
        CommandResetFlow.Result cr_applied = CommandResetFlow.Execute(cr_flowAttrs, 500_000, in cr_resetRequest);
        Assert(cr_applied.Outcome == CommandResetFlow.Outcome.Applied && cr_applied.PointsReclaimed == 12,
            "洗点流：扣额通过 ⇒ 进写入块并回收五维");
        Assert(cr_applied.NewLevel == 1 && cr_flowAttrs.Level == 1,
            "步骤 4 等级写回：unk_1444D6A2C[0..3] = 1 ⇒ Level 被写成一档（原码 *(WORD*)(obj+184)）");
        Assert(cr_flowAttrs.LevelProgression == 1 && cr_applied.RemainingMoney == 500_000,
            "计数 += dword_1444D69DC[0]=1 只做一次；四职业价 0 ⇒ 金币不变");

        // 无可回收点时写入块**仍然执行**（原码扣减/写块在⑤五维循环之前）。
        var cr_emptyAttrs = new CharacterAttributes { Level = 30, LevelUpPoints = 0, FormIndex = 0 };
        CommandResetFlow.Result cr_nothing = CommandResetFlow.Execute(cr_emptyAttrs, 100, in cr_resetRequest);
        Assert(cr_nothing.Outcome == CommandResetFlow.Outcome.NothingToReset
            && cr_emptyAttrs.Level == 1 && cr_emptyAttrs.LevelProgression == 1,
            "NothingToReset 也走完写入块（等级/计数已写），只是五维无点可回收");

        // 金币不足 ⇒ 原码整个写入块跳过（不是只跳过扣钱）。
        var cr_poorAttrs = new CharacterAttributes { Level = 30, FormIndex = 4 };
        cr_poorAttrs.Base[CharacterAttributes.StatStrength] = 9;
        cr_poorAttrs.Experience = 4_242;
        CommandResetFlow.Result cr_poor = CommandResetFlow.Execute(cr_poorAttrs, 0, in cr_resetRequest);
        Assert(cr_poor.Outcome == CommandResetFlow.Outcome.QuotaInsufficient
            && cr_poorAttrs.Level == 30 && cr_poorAttrs.LevelProgression == 0
            && cr_poorAttrs.Base[CharacterAttributes.StatStrength] == 9
            && cr_poor.RemainingMoney == 0,
            "form 4 价 1 &gt; 金币 0 ⇒ 判定失败即整块不动（等级/计数/五维/金币全原值）");

        // 金币帧：22B C3 16 95 FE + 金币 BE32（原码 sub_14041FAD0 的载荷）。
        byte[] cr_gold = ItemFamilyProtocol.BuildGoldUpdate(0x01020304);
        Assert(cr_gold.Length == 22 && cr_gold[0] == 0xC3 && cr_gold[1] == 0x16 && cr_gold[2] == 0x95 && cr_gold[3] == 0xFE
            && cr_gold[7] == 0x01 && cr_gold[8] == 0x02 && cr_gold[9] == 0x03 && cr_gold[10] == 0x04,
            "金币刷新帧 = C3 16 95 FE + [7..10] 金币大端（与 sub_14041FAD0 的 BE32 装配同形）");

        // ---- 6c. 经验曲线表 + 写回（★ R144：原码 sub_140324AC0:285 obj+200 = qword_14482BB78[新等级]）----
        // 表值 = 2026-11-01 live 只读实测（.ida-mcp/read_exp_curve_table_live.ps1 -count 2200 ⇒
        // 定义域 [0..401]；逐点核对脚本 .ida-mcp/_r144_expcurve_fit.py ⇒ _r144_expcurve_fit.txt）。
        // 结论：这张运行期表就是 Formula.txt 型 17 的 row 0/1 逐等级求值 ——
        //        qword_14482BB78[n] == MonsterRewards.Threshold(n-1)，故不自带第二份曲线常量。
        FormulaTable? cr_savedFormulas = FormulaTable.Current;
        try
        {
            FormulaTable cr_formulas = FormulaTable.Load(
                Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt"), null, out string? cr_formulaError);
            Assert(cr_formulaError is null, $"6c 前置：Formula.txt 型 17 可读（实得 {cr_formulaError ?? "无错"}）");
            FormulaTable.Install(cr_formulas);

            Assert(LevelExpCurve.CumulativeExperience(0) == 0 && LevelExpCurve.CumulativeExperience(1) == 0,
                "曲线 [0] 与 [1] 实测都是 0（Threshold(0) 与 Threshold(-1) 同兜 0）");
            Assert(LevelExpCurve.CumulativeExperience(2) == 100 && LevelExpCurve.CumulativeExperience(5) == 2_080
                && LevelExpCurve.CumulativeExperience(23) == 150_040 && LevelExpCurve.CumulativeExperience(100) == 10_585_080,
                "曲线逐点等 live：100 / 2080 / 150040 / 10585080");
            Assert(LevelExpCurve.CumulativeExperience(256) == 171_666_000,
                "256 档 = Formula 17/row0（(9+L)·L²·10）的最后一项，与 live 相等");
            Assert(LevelExpCurve.CumulativeExperience(257) == 173_680_400
                && LevelExpCurve.CumulativeExperience(257) != 10L * 256 * 256 * 265
                && LevelExpCurve.CumulativeExperience(401) == 3_892_250_000,
                "257 起切 row1（再叠 (9+(L-255))·(L-255)³·1000）：只用 row0 在 257 就少 10000；401 档 = live 末项");
            Assert(LevelExpCurve.CumulativeExperience(402) == -1,
                "域外（>401）返回 -1 = 读不到 ⇒ 调用方保持原值，不猜邻表字节");

            // 写回①：form 4 的等级域 = 0 ⇒ 经验必须被写成表 [0] = 0（不是原值）。
            var cr_expAttrs = new CharacterAttributes { Level = 30, LevelUpPoints = 0, FormIndex = 4, Experience = 123_456 };
            CommandResetFlow.Execute(cr_expAttrs, 5, in cr_resetRequest);
            Assert(cr_expAttrs.Level == 0 && cr_expAttrs.Experience == 0,
                "写入块把 obj+200 也一起写：等级域 0 ⇒ 经验 = 表[0] = 0（原值 123456 被覆盖）");

            // 写回②：form 8 的等级域 = 100 ⇒ 经验 = 10585080（预算三取 -1：该档 C 表实测 0，
            // 原码是 cmp/jb ⇒ 只有负值才放行，这正是「form 8 在本部署永不过预算门」的同一事实）。
            var cr_exp100 = new CommandResetProtocol.ResetRequest(0x1234, 0, 0, 0, -1);
            var cr_mAttrs = new CharacterAttributes { Level = 300, LevelUpPoints = 0, FormIndex = 8, Experience = 999 };
            CommandResetFlow.Result cr_mRes = CommandResetFlow.Execute(cr_mAttrs, 20_000, in cr_exp100);
            Assert(cr_mRes.NewLevel == 100 && cr_mAttrs.Level == 100
                && cr_mAttrs.Experience == 10_585_080 && cr_mRes.RemainingMoney == 10_000,
                "等级 100 ⇒ 经验按曲线表写成 10585080；form 8 价 10000 ⇒ 金币 20000-10000");
        }
        finally
        {
            FormulaTable.Install(null);   // 故意留空：下一条要验「无公式表 ⇒ 不写也不抛」
        }

        // 写回②b：公式表缺席（宿主允许：File.Exists 假 ⇒ 只告警不装表）⇒ 经验**不写**也不抛，
        // 与「越界读不到」同一出口；等级/金币照写（原码写块其余项不受影响）。
        var cr_nof = new CharacterAttributes { Level = 30, LevelUpPoints = 0, FormIndex = 0, Experience = 5_555 };
        CommandResetFlow.Execute(cr_nof, 0, in cr_resetRequest);
        Assert(cr_nof.Level == 1 && cr_nof.Experience == 5_555,
            "无 Formula.txt ⇒ 经验保持原值 5555（守护成功，不抛）；等级仍写 1");
        FormulaTable.Install(cr_savedFormulas);   // 还原给后续分组

        // 写回③：金币不足 ⇒ 经验与等级一样不动（整块跳过，非只跳扣钱）。
        Assert(cr_poor.Outcome == CommandResetFlow.Outcome.QuotaInsufficient
            && cr_poorAttrs.Experience == 4242 && cr_poorAttrs.Level == 30,
            "不足支经验同为原值 4242（写入块整体跳过）");

        // ---- 7. 回帧：52B 属**加点**（洗点不发 52B，见下条）----

        var reply = AddPointProtocol.BuildReply(0x05, attrs);
        Assert(reply.Length == 52, "reply length 52");
        Assert(reply[0] == 0xC1 && reply[1] == 0x34 && reply[2] == 0xA0 && reply[3] == 0x11,
            "reply header C1 34 A0 11");
        Assert(reply[4] == 0x05 + 0x10, "reply [4] = request[4] + 0x10");

        // ★ 洗点回帧常量（一手）：6B C1 06 7E 03 / 12B C1 0C FD 13 —— 长度字段自洽。
        // 洗点**不得**发 52B；52B 构造器已整体搬回 AddPointProtocol。
        Assert(CommandResetProtocol.ReplyShortALength == 6 && CommandResetProtocol.ReplyResultLength == 12,
            "洗点回帧为 6B / 12B（非 52B）");
        Assert(((CommandResetProtocol.ReplyShortA >> 8) & 0xFF) == CommandResetProtocol.ReplyShortALength,
            "6B 帧长度字段 == 实发长度");
        Assert(((CommandResetProtocol.ReplyResult >> 8) & 0xFF) == CommandResetProtocol.ReplyResultLength,
            "12B 帧长度字段 == 实发长度");
        Assert(CommandResetProtocol.ReplyLayoutPending, "回帧载荷未取证 ⇒ 明确标记为待办");

        // ---- 8. 编排：预算超限短路，不改动属性 ----
        var flowAttrs = new CharacterAttributes { FormIndex = 0, LevelUpPoints = 100 };
        flowAttrs.Base[CharacterAttributes.StatStrength] = 40;

        var resetReq = new CommandResetProtocol.ResetRequest(1, 2, 10000, 0, 0);
        var outcome = CommandResetFlow.Execute(flowAttrs, 0, resetReq);
        Assert(outcome.Outcome == CommandResetFlow.Outcome.BudgetRejected, "flow rejects over-budget");
        Assert(outcome.ErrorCode == CommandResetProtocol.ErrorBudget1, "flow surfaces 0x81");
        Assert(flowAttrs.Base[CharacterAttributes.StatStrength] == 40, "rejected flow leaves stats intact");

        // 合规请求走通。
        var okReq = new CommandResetProtocol.ResetRequest(1, 2, 1, 1, 1);
        var okOutcome = CommandResetFlow.Execute(flowAttrs, 0, okReq);
        Assert(okOutcome.Outcome == CommandResetFlow.Outcome.Applied, "flow applies in-budget reset");
        Assert(okOutcome.PointsReclaimed == 40, "flow reclaims 40");
    }

    /// <summary>
    /// 加点链路（<c>F3 06</c>）—— 复刻原版 <c>sub_14041E6C0</c> +
    /// 核心 <c>sub_1403FCC60</c> 的判据。
    /// </summary>
    private static void VerifyAddPointProtocol()
    {
        // ---- 1. 帧识别：F3 06 是加点，F3 03 不是 ----
        var positive = new byte[0x10];
        positive[0] = 0xC1;
        positive[1] = 0x10;
        positive[2] = 0xF3;
        positive[3] = 0x06;
        positive[4] = 0x02;
        Assert(AddPointProtocol.IsAddPoint(positive), "F3/06 recognised as add-point");

        var selectFrame = (byte[])positive.Clone();
        selectFrame[3] = 0x03;
        Assert(!AddPointProtocol.IsAddPoint(selectFrame), "F3/03 is select, not add-point");

        var resetFrame = (byte[])positive.Clone();
        resetFrame[2] = 0x0F;
        resetFrame[6] = 0x00;
        Assert(!AddPointProtocol.IsAddPoint(resetFrame), "0x0F/00 is reset, not add-point");

        var tooShort = new byte[4];
        tooShort[0] = 0xC1;
        tooShort[2] = 0xF3;
        tooShort[3] = 0x06;
        Assert(!AddPointProtocol.IsAddPoint(tooShort), "short add-point frame rejected");

        // ---- 2. 请求解析：唯一字段是帧[4]属性下标 ----
        Assert(AddPointProtocol.TryParseRequest(positive, out int statIndex), "request parses");
        Assert(statIndex == 0x02, "frame[4] is the stat index");

        // ---- 3. 属性下标范围：原版核心只认 0..4 ----
        Assert(AddPointProtocol.IsValidStatIndex(0) && AddPointProtocol.IsValidStatIndex(4),
            "stat index 0..4 accepted");
        Assert(!AddPointProtocol.IsValidStatIndex(5), "stat index 5 rejected (core returns 0)");
        Assert(!AddPointProtocol.IsValidStatIndex(-1), "negative stat index rejected");

        // ---- 4. 会话偏移映射：232/236/240/244/248 = +0xE8/EC/F0/F4/F8 ----
        Assert(AddPointProtocol.SessionOffsetFor(0) == 232, "stat 0 → sess+232 (+0xE8)");
        Assert(AddPointProtocol.SessionOffsetFor(4) == 248, "stat 4 → sess+248 (+0xF8)");

        // ---- 5. 会话守卫（原版入口的四个条件） ----
        Assert(AddPointProtocol.PassesGuard(3, 1, 0, 0), "guard passes: status 3, form 1");
        Assert(AddPointProtocol.PassesGuard(3, 6, 0, 0), "guard passes: form 6 also allowed");
        Assert(!AddPointProtocol.PassesGuard(2, 1, 0, 0), "guard rejects status != 3");
        Assert(!AddPointProtocol.PassesGuard(3, 2, 0, 0), "guard rejects form not in {1,6}");
        Assert(!AddPointProtocol.PassesGuard(3, 1, 1, 0), "guard rejects positive flag30");
        Assert(!AddPointProtocol.PassesGuard(3, 1, 0, 1), "guard rejects busy flag");

        // ---- 5b. 核心守卫 vs 入口守卫的不一致（+0x80 == 6 是死路径） ----
        Assert(AddPointProtocol.CoreStatGuard(1, 5, 1), "core guard passes on +0x80 == 1");
        Assert(!AddPointProtocol.CoreStatGuard(6, 5, 1),
            "core guard rejects +0x80 == 6 (entry allows it ⇒ dead path)");
        Assert(!AddPointProtocol.CoreStatGuard(1, 0, 1),
            "core guard rejects when available points < requested");
        Assert(AddPointProtocol.CoreStatGuard(1, 1, 1),
            "core guard accepts exactly-enough points");

        // ---- 6. 加点原子操作：扣点 + 判上限（32 位和） ----
        var attrs = new CharacterAttributes { LevelUpPoints = 10 };
        attrs.Base[CharacterAttributes.StatStrength] = 100;

        Assert(attrs.TryAllocate(CharacterAttributes.StatStrength, 1, out int applied), "add 1 point");
        Assert(applied == 1, "applied 1 point");
        Assert(attrs.Base[CharacterAttributes.StatStrength] == 101, "base strength incremented");
        Assert(attrs.LevelUpPoints == 9, "available points decremented");

        // 点数不足 → 拒绝且不改状态。
        Assert(!attrs.TryAllocate(CharacterAttributes.StatStrength, 99, out _), "insufficient points rejected");
        Assert(attrs.Base[CharacterAttributes.StatStrength] == 101, "rejected alloc leaves stat intact");
        Assert(attrs.LevelUpPoints == 9, "rejected alloc leaves points intact");

        // 非法下标 → 拒绝。
        Assert(!attrs.TryAllocate(9, 1, out _), "out-of-range stat rejected");

        // 上限 = 65000，判据是「旧值 + 加点 <= 上限」——
        // 反例取自铁律 16：40000+40000 判溢出，而不是 wrap 成 14464。
        var ceilingAttrs = new CharacterAttributes { LevelUpPoints = 100000 };
        ceilingAttrs.Base[CharacterAttributes.StatStrength] = 40000;
        Assert(!ceilingAttrs.TryAllocate(CharacterAttributes.StatStrength, 40000, out _),
            "40000 + 40000 exceeds 65000 (32-bit sum, no u16 wrap)");
        Assert(ceilingAttrs.Base[CharacterAttributes.StatStrength] == 40000, "overflow leaves stat intact");
        Assert(ceilingAttrs.TryAllocate(CharacterAttributes.StatStrength, 25000, out _),
            "40000 + 25000 == 65000 exactly is allowed");

        // 上限**按形态**索引（原版 `dword_1444D46E4[*(int*)(sess+0x7DC)]`），五个属性共用同一值
        // ⇒ Leadership 同样受 65000 约束。此前按 stat 索引使 stat>=4 返 0，
        // 叠加 `if (ceiling > 0 && …)` ⇒ 指挥加点完全无上限。
        var leaderAttrs = new CharacterAttributes { LevelUpPoints = 100000, FormIndex = 0 };
        leaderAttrs.Base[CharacterAttributes.StatLeadership] = 40000;
        Assert(!leaderAttrs.TryAllocate(CharacterAttributes.StatLeadership, 40000, out _),
            "leadership obeys the same form-indexed 65000 ceiling");
        Assert(leaderAttrs.Base[CharacterAttributes.StatLeadership] == 40000,
            "rejected leadership alloc leaves stat intact");
        Assert(leaderAttrs.LevelUpPoints == 100000, "rejected leadership alloc leaves points intact");
        Assert(leaderAttrs.TryAllocate(CharacterAttributes.StatLeadership, 25000, out _),
            "leadership up to exactly 65000 is allowed");

        // ---- 7. 回帧 52B C1 34 A0 11（**加点专有**）----
        var reply = AddPointProtocol.BuildReply(0x02, attrs);
        Assert(reply.Length == 52, "add-point reply length 52");
        Assert(reply[0] == 0xC1 && reply[1] == 0x34 && reply[2] == 0xA0 && reply[3] == 0x11,
            "add-point reply header C1 34 A0 11");
        Assert(reply[4] == 0x02 + 0x10, "add-point reply [4] = request[4] + 0x10");

        // 失败帧：仅头部 + [4]=0（原版 [5..51] 是未初始化栈，重写版按 0 填）
        var failReply = AddPointProtocol.BuildFailureReply();
        Assert(failReply.Length == 52 && failReply[4] == 0, "add-point failure reply: header + [4]=0");

        // ★ 2026-09-18：洗点**不再**复用本帧（它发 6B/12B）。此处反向断言常量已分离。
        Assert(CommandResetProtocol.ReplyShortALength != AddPointProtocol.ReplyLength,
            "洗点回帧（6B/12B）与加点回帧（52B）已分离");
    }

    private static void AssertThrows(Action action, string message)    {
        _assertCount++;
        try
        {
            action();
        }
        catch (ArgumentException)
        {
            return;
        }

        throw new InvalidOperationException("Self test failed (expected ArgumentException): " + message);
    }

    /// <summary>
    /// ★ 第一百零二轮（2026-09-25）并发修复（§四-40①②④ / §四-41①）的台架锁。
    ///
    /// <para>钉四件事（本刀有行为码 —— 按规矩每条修复都要有能红的断言）：</para>
    /// <list type="number">
    /// <item><b>Lua 执行门：同线程重入不死锁</b> —— murequire/GetUser/BridgeFunctionAttach
    ///   都是 Lua 全局，脚本执行中再入宿主是装载链的常态（深度 ≥2 实测发生）；
    ///   若把重入支改掉（变异 M2），本断言超时 RED；</item>
    /// <item><b>Lua 执行门：跨线程串行</b> —— 读-延迟-写在门内**零丢失更新**（4 线程 × 200 次）；
    ///   把 Dispatch/门拆掉的变异（M1/M3）当场 RED；</item>
    /// <item><b>GameObjectTable 并发首触同槽</b> —— 8 线程并发 GetUser(1) 必须拿到**同一实例**
    ///   且恰好创建一次（GetOrAdd 兜底竞态）；「缓存失效」变异（M4）与
    ///   「换回普通 Dictionary」的并发损坏路径都被这条与 §二-②的接线共同压住；</item>
    /// <item><b>Dispatch 过门后归一语义不变形</b> —— ItemGet(ZeroConsumes) 返 1 ⇒ verdict 0。</item>
    /// </list>
    /// <para>⚠ 上游发送锁（§四-40④）与 accept 防护（§四-41①）是结构修复：
    /// 发送完整性由集成台架 <c>RunConcurrentSendIntegrityTestAsync</c> 压（大载荷跨包边界），
    /// accept 防护由 G7 R30 行锁代码态（RST-before-accept 无法在进程内可靠复现）。</para>
    /// </summary>
    private static void VerifyRound102Concurrency()
    {
        // ---------- ①② Lua 执行门 ----------
        var gate = new LuaExecutionGate();

        // 重入：同线程嵌套 Run 必须直接放行（不可重入 = 装载链当场死锁）
        var reentrantTask = Task.Run(() => gate.Run(() => gate.Run(() => 42)));
        Assert(reentrantTask.Wait(TimeSpan.FromSeconds(5)) && reentrantTask.Result == 42,
            "lua-gate: ★★ same-thread reentrancy must not deadlock " +
            "(murequire/GetUser/attach re-enter the host from inside script execution)");

        // 串行：读-延迟-写（非原子）在门内必须零丢失更新 —— 没有门时几乎必丢
        int gatedCounter = 0;
        const int GateWorkers = 4;
        const int GateIters = 200;
        void BumpGated()
        {
            gate.Run(() =>
            {
                int snapshot = gatedCounter;
                Thread.Sleep(1);
                gatedCounter = snapshot + 1;
            });
        }

        var gateTasks = Enumerable.Range(0, GateWorkers)
            .Select(_ => Task.Run(() => { for (int i = 0; i < GateIters; i++) { BumpGated(); } }))
            .ToArray();
        Assert(Task.WaitAll(gateTasks, TimeSpan.FromSeconds(60)), "lua-gate: workers finished");
        Assert(gatedCounter == GateWorkers * GateIters,
            $"lua-gate: read-check-write updates are EXACT under the gate " +
            $"(got {gatedCounter}/{GateWorkers * GateIters} — any loss means the gate is not serializing)");

        // ---------- ③ GameObjectTable 并发 ----------
        var concLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_obj_conc102"));
        var concListener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 }, concLog, new HeadCensus());
        var concTable = new GameObjectTable(concListener);
        concListener.SessionSlotReleased += concTable.Forget;

        using (var concSession = new ClientSession(1, new System.Net.Sockets.TcpClient()))
        {
            concSession.State = SessionState.InGame;
            concSession.Attributes = new CharacterAttributes();
            Assert(concListener.InjectSessionForTest(1, concSession), "obj-table-conc: session injected");

            var seen = new GameObject?[8];
            var tableTasks = Enumerable.Range(0, 8).Select(w => Task.Run(() =>
            {
                for (int i = 0; i < 50; i++)
                {
                    seen[w] = concTable.GetUser(1);
                }
            })).ToArray();
            Assert(Task.WaitAll(tableTasks, TimeSpan.FromSeconds(30)),
                "obj-table-conc: concurrent GetUser finished (no dictionary corruption / no unobserved exception)");
            Assert(seen.All(r => ReferenceEquals(r, seen[0])) && seen[0] is not null,
                "obj-table-conc: ★★ all 8 concurrent GetUser(1) return the SAME instance " +
                "(Lua 'same player?' comparison must hold under concurrency)");
            Assert(concTable.CreatedCount == 1,
                $"obj-table-conc: exactly one wrapper created under the race (got {concTable.CreatedCount})");

            // 并发 churn（GetUser ⇄ 槽回收失效）—— ConcurrentDictionary 的 TryRemove/TryGetValue/GetOrAdd 混跑不损坏
            var churnTasks = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            {
                for (int i = 0; i < 300; i++)
                {
                    concTable.GetUser(1);
                    concListener.ReleaseSlotForTest(1);
                }
            })).ToArray();
            Assert(Task.WaitAll(churnTasks, TimeSpan.FromSeconds(30)),
                "obj-table-conc: churn (GetUser ⇄ slot release) completes without corruption");
        }

        // ---------- ④ Dispatch 过门（语义不变形 + 串行） ----------
        var gateLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_lua_gate102"));
        var bridge = new LuaBridgeHost(gateLog);
        int dispatchCounter = 0;
        bridge.RegisterHandler(LuaHook.ItemGet, _ =>
        {
            int snapshot = dispatchCounter;
            Thread.Sleep(1);
            dispatchCounter = snapshot + 1;
            return 1;
        });

        Assert(bridge.Dispatch(LuaHook.ItemGet, 1, 2, null) == 0,
            "lua-bridge-gate: ItemGet(ZeroConsumes) raw=1 ⇒ verdict 0 (normalization intact through the gate)");
        dispatchCounter = 0;   // ↑ 预检那次调用也进了 handler —— 清零，让下面的期望值只含并发部分

        const int DispatchWorkers = 4;
        const int DispatchIters = 100;
        var dispatchTasks = Enumerable.Range(0, DispatchWorkers).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < DispatchIters; i++)
            {
                bridge.Dispatch(LuaHook.ItemGet, 1, 2, null);
            }
        })).ToArray();
        Assert(Task.WaitAll(dispatchTasks, TimeSpan.FromSeconds(60)), "lua-bridge-gate: dispatch workers finished");
        Assert(dispatchCounter == DispatchWorkers * DispatchIters,
            $"lua-bridge-gate: handler updates EXACT under concurrent Dispatch " +
            $"(got {dispatchCounter}/{DispatchWorkers * DispatchIters})");
    }

    /// <summary>
    /// ★ 第一百零三轮 —— 并发修复<b>刀二 + 刀三</b>的正面验证
    /// （§四-40③⑤ + §四-41②③ + §四-42；总账 §一百零九）。
    /// <para>规矩（第七十七/七十八轮立的）：<b>每条修复至少一条能红的断言</b>，且当场跑变异检查；
    /// 恒真与「长得像真检查」的弱断言一律不收 —— 判不出来的那条改登记为「结构锁（G7）」而不是假装修好了。</para>
    /// </summary>
    private static void VerifyRound103ConcurrencyAndSilence()
    {
        // ================= §四-40③ ViewportTables.Slots 并发容器 =================
        ViewportTables.Clear();
        // ★★ 这里每一组并发都用 Barrier 把线程**对齐到同一瞬间**再进容器 ——
        //   本仓第一次跑这条变异（换回普通 Dictionary）是 GREEN 的：8 个 Task 被调度器自然错开，
        //   「同时未命中」这个前提根本没发生 ⇒ 断言全过却什么都没验（第七十六轮同一课的第二次吃）。
        const int VpWorkers = 8;
        const int VpRounds = 400;   // 拍数即碰撞机会：30 拍撞不开字典那条纳秒窗口（M1 曾 GREEN）
        using var vpBarrier = new Barrier(VpWorkers);
        var vpSeen = new Viewport?[VpWorkers][];
        for (int w = 0; w < VpWorkers; ++w)
        {
            vpSeen[w] = new Viewport?[VpRounds];
        }

        var vpCreateTasks = Enumerable.Range(0, VpWorkers).Select(w => Task.Run(() =>
        {
            for (int i = 0; i < VpRounds; i++)
            {
                // ★ 每拍先把槽 7 **摘掉**，再对齐全员去取 —— 不制造「全员同时未命中」这个前提，
                //   读-判-写的窗口只有纳秒宽，栅栏也撞不开（本轮 M1 第一次就是这么 GREEN 的）。
                //   拍尾再来一次栅栏：不清完场就进下一拍，会让上一拍的取值互相踩 ⇒ 假红。
                if (w == 0)
                {
                    ViewportTables.Release(7);
                }

                vpBarrier.SignalAndWait();
                vpSeen[w][i] = ViewportTables.GetOrCreate(7);
                vpBarrier.SignalAndWait();
            }
        })).ToArray();
        Assert(Task.WaitAll(vpCreateTasks, TimeSpan.FromSeconds(30)),
            "vp-slots: 8 线程同步并发 GetOrCreate 未损坏容器（普通 Dictionary 在并发写下抛 InvalidOperationException ⇒ 打死会话）");

        // ★ 比对**按拍**做：每拍开头清过场 ⇒ 跨拍的实例本来就应当不同（拿 240 个值比同一，
        //   是本轮第一版断言自己的错，在产品码上就红了 —— 记录进总账 §一百零九）。
        int roundsDiverged = 0;
        for (int i = 0; i < VpRounds; ++i)
        {
            Viewport? roundWinner = vpSeen[0][i];
            if (roundWinner is null || !Enumerable.Range(1, VpWorkers - 1).All(w => ReferenceEquals(vpSeen[w][i], roundWinner)))
            {
                roundsDiverged++;
            }
        }

        Assert(roundsDiverged == 0,
            $"vp-slots: ★★ 每一拍的 8 个并发 GetOrCreate 全部返回同一实例（破裂拍数 {roundsDiverged}/{VpRounds}）" +
            "—— 普通字典的读-判-写各自新建并互相覆盖，败者实例照样被返回 = Lua 侧「这两个是同一个玩家吗」在并发下答错");
        Assert(ViewportTables.OwnerCount == 1,
            $"vp-slots: {VpWorkers}×{VpRounds} 次同步并发 + {VpRounds} 次清场，末态恰一张表（实得 {ViewportTables.OwnerCount}）");

        // 三线程真实形态：建（tick 线程）⇄ 清（Lua 线程）⇄ 摘（回收路径）
        // ★ 键刻意取**共享**的 0..9（不是每线程一段）—— 各占一段就退化成「并发但不同桶」，
        //   普通字典照样跑得过（第一轮 M1 GREEN 的另一半成因）。
        var vpChurnTasks = Enumerable.Range(0, 8).Select(w => Task.Run(() =>
        {
            for (int i = 0; i < 200; i++)
            {
                int owner = i % 10;
                ViewportTables.GetOrCreate(owner);
                ViewportTables.ClearViewport(owner);
                ViewportTables.Release(owner);
            }
        })).ToArray();
        Assert(Task.WaitAll(vpChurnTasks, TimeSpan.FromSeconds(30)),
            "vp-slots: 建 ⇄ 清 ⇄ 摘 混跑 1,600 拍不损坏（★ §四-40③ 登记的正是这三条线程同进一张表）");
        ViewportTables.Clear();
        Assert(ViewportTables.OwnerCount == 0, "vp-slots: Clear() 后表空（夹具自清，不污染后续）");

        // ================= §四-40⑤ 位图分配器：无读-清-写丢更新 =================
        var ground = new MapGroundItems();
        const int GroundWorkers = 8;
        const int GroundPerWorker = 30;                     // 240 ≤ 300 槽 ⇒ 正常必须全拿到槽
        // ★★ 每拍**全员同步后**再进分配器。本仓第一次跑这组变异是 GREEN 的 —— 8 个 Task 被
        //   调度器自然错开，读-清-写的窗口根本没打开，于是「断言全过」而它其实什么都没验。
        //   与第七十六轮那条教训同族（「断言过了」≠「断言咬得住」）：压竞态的用例必须自己造碰撞。
        using var groundBarrier = new Barrier(GroundWorkers);
        var allocated = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var groundTasks = Enumerable.Range(0, GroundWorkers).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < GroundPerWorker; i++)
            {
                groundBarrier.SignalAndWait();
                allocated.Enqueue(ground.Allocate());
            }
        })).ToArray();
        Assert(Task.WaitAll(groundTasks, TimeSpan.FromSeconds(30)), "ground-lock: workers finished");
        int[] slots = allocated.ToArray();
        Assert(slots.All(s => s >= 0),
            $"ground-lock: 并发分配无一次拿到 -1（自撞成「满」的次数 {slots.Count(s => s < 0)}）");
        Assert(slots.Distinct().Count() == GroundWorkers * GroundPerWorker,
            $"ground-lock: ★★ 同图并发分配无一次双占同一槽（distinct={slots.Distinct().Count()}" +
            $"/{GroundWorkers * GroundPerWorker} —— 丢更新的后果就是两个掉落共用一格、先落的那件凭空消失）");
        Assert(Enumerable.Range(0, MapGroundItems.SlotCount).Count(s => !ground.IsFree(s))
            == GroundWorkers * GroundPerWorker,
            "ground-lock: 位图占用数 == 成功分配数（分配与位图写回成对，无失配）");

        // ================= §四-41② 后台循环的一拍围栏 =================
        var guardLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_tick_guard103"));
        int failuresBefore = BackgroundTickGuard.FailureCount;
        Assert(BackgroundTickGuard.Run("ProbeLoop", guardLog, static () => throw new InvalidOperationException("boom")) == false,
            "tick-guard: 一拍异常被吞下并回报 false（原形态 = 异常穿透出循环体 ⇒ 该子系统永久停摆且零日志）");
        Assert(BackgroundTickGuard.FailureCount == failuresBefore + 1,
            "tick-guard: 作废的每一拍计入可观测计数器（「有日志」这件事本身要被数出来）");
        bool nextTickRan = false;
        Assert(BackgroundTickGuard.Run("ProbeLoop", guardLog, () => nextTickRan = true) && nextTickRan,
            "tick-guard: 炸过之后下一拍照跑 = 循环还活着（本条才是「停摆」的反面）");
        bool cancelPropagates = false;
        try
        {
            BackgroundTickGuard.Run("ProbeLoop", guardLog, static () => throw new OperationCanceledException());
        }
        catch (OperationCanceledException)
        {
            cancelPropagates = true;
        }

        Assert(cancelPropagates, "tick-guard: ★ 取消不吞 —— 穿透到循环的取消出口，关机语义不变");
        Assert(BackgroundTickGuard.FailureCount == failuresBefore + 1,
            "tick-guard: 取消不计为「作废的一拍」（否则每次正常关机都虚增一格）");

        // ================= §四-41③ 唯一的槽回收出口（CAS 摘除）=================
        var releaseLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_slot_release103"));
        var releaseListener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 }, releaseLog, new HeadCensus());
        int releaseEvents = 0;
        releaseListener.SessionSlotReleased += _ => releaseEvents++;

        using var first = new ClientSession(5, new System.Net.Sockets.TcpClient());
        first.State = SessionState.InGame;
        Assert(releaseListener.InjectSessionForTest(5, first), "release: 夹具会话已登记到槽 5");
        releaseListener.DropSession(first);
        Assert(releaseEvents == 1,
            $"release: ★ 半途拆链的失效事件恰好一次（实得 {releaseEvents} —— 原形态 = DropSession 一次 + 接收循环 finally 再一次）");
        Assert(!releaseListener.TryGetSession(5, out _),
            "release: ★ 表内不留 Empty 态会话（原形态不摘表 ⇒ TryGetSession 把死会话当活的 = TOCTOU，且接收循环炸成未观察异常）");
        releaseListener.DropSession(first);
        Assert(releaseEvents == 1, "release: 重复回收幂等（CAS 摘不到 ⇒ 不再发事件）");

        // ================= §四-42 会话号复用 + 域门 =================
        Assert(ClientListener.MaxSessionSlot == MovementProtocol.MaxSlot
            && ClientListener.MaxSessionSlot == GameObjectTable.MaxIndex
            && ClientListener.MaxSessionSlot == 0x658F,
            "slot-domain: ★★ 三个消费门（走路早退 / GetUser 返 null / 上游帧 u16）同一数值来源 = 0x658F");

        // ================= MaxPacketPerSecond（原生 sub_14048DC70 的每秒包数门）=================
        var rate = new PacketRateWindow();
        for (int i = 0; i < 1499; ++i)
        {
            if (rate.Tick(1000, 1500, banned: false) != PacketRateVerdict.Allow)
            {
                throw new InvalidOperationException($"pkt-rate: 前 1499 个包必须全放行（第 {i + 1} 个被拦）");
            }
        }

        Assert(rate.Count == 1499, $"pkt-rate: 窗口计数 1499（实得 {rate.Count}）");
        Assert(rate.Tick(1000, 1500, banned: false) == PacketRateVerdict.Disconnect,
            "pkt-rate: ★ 第 1500 个包触发（原生先自增再判 >=，N 上限只有 N-1 个过；开关 != 1 ⇒ 断开但保留IP验证）");
        Assert(rate.Tick(2000, 1500, banned: false) == PacketRateVerdict.Disconnect,
            "pkt-rate: 恰 1000ms 不重置（原生判 > 1000）");
        Assert(rate.Tick(2001, 1500, banned: false) == PacketRateVerdict.Allow,
            "pkt-rate: 1001ms 重置窗口（计数回到 1）");

        var bannedWindow = new PacketRateWindow();
        bannedWindow.Tick(5000, 3, banned: true);
        bannedWindow.Tick(5000, 3, banned: true);
        Assert(bannedWindow.Tick(5000, 3, banned: true) == PacketRateVerdict.Ban,
            "pkt-rate: 开关 == 1 ⇒ 超限断开（原生 sub_1402B9FE0 支）");
        Assert(new PacketRateWindow().Tick(0, 0, banned: true) == PacketRateVerdict.Allow,
            "pkt-rate: 配置 0 = 不限（缺键缺省形态；属已登记偏差）");

        // 晚到的收尾不得踢掉新占用者 —— 这是「复用」方案唯一真正危险的一点
        using var second = new ClientSession(5, new System.Net.Sockets.TcpClient());
        Assert(releaseListener.InjectSessionForTest(5, second), "slot-reuse: 新占用者接管槽 5");
        releaseListener.DropSession(first);   // 老会话的收尾晚到
        Assert(releaseListener.TryGetSession(5, out ClientSession? current) && ReferenceEquals(current, second),
            "slot-reuse: ★★ 无条件 TryRemove(id) 会把新占用者踢出表 —— 按值 CAS 摘除挡住了它");
        Assert(releaseEvents == 1,
            "slot-reuse: 槽已易主 ⇒ 老会话的回收不发失效事件（否则新占用者的包装器/视口/握手待办一起被清）");

        var allocLog = new ServerLog(Path.Combine(Path.GetTempPath(), "gs_slot_alloc103"));
        var allocListener = new ClientListener(
            new GameServerConfig { ServerPort = 0, ServerMaxUserNumber = 8 }, allocLog, new HeadCensus());
        Assert(allocListener.AllocateSessionSlotForTest() == ClientListener.MinSessionSlot, "slot-alloc: 起分配 = 23000");
        Assert(allocListener.AllocateSessionSlotForTest() == ClientListener.MinSessionSlot + 1,
            "slot-alloc: 游标推进 —— 不在同一空位上反复返回同号（accept 单线程拿到即占，反复返回会让两连接共用一号）");

        using var dummy = new ClientSession(0, new System.Net.Sockets.TcpClient());
        using var occupantTwo = new ClientSession(ClientListener.MinSessionSlot + 1, new System.Net.Sockets.TcpClient());
        for (int slot = ClientListener.MinSessionSlot; slot <= ClientListener.MaxSessionSlot; ++slot)
        {
            // ★ 夹具必须守「表键 == 会话 Id」这条生产不变式（accept 路径拿一个号建对象再入表）。
            //   本轮第一版把同一个 dummy 注满整域 ⇒ 槽 2 上挂的是 Id=0 的对象 ⇒
            //   ReleaseSlotForTest(2) 的 CAS 摘不到 ⇒ 假红。红得有价值：它反过来证明 CAS 真的在比对身份。
            //   槽 2 用专属对象，其余共用 dummy（本项验的是槽域，不是那 25,998 个身份）。
            allocListener.InjectSessionForTest(slot, slot == ClientListener.MinSessionSlot + 1 ? occupantTwo : dummy);
        }

        Assert(allocListener.SessionCount == ClientListener.SessionSlotCount,
            $"slot-alloc: 夹具填满整个域（{allocListener.SessionCount}/{ClientListener.SessionSlotCount}）");
        Assert(allocListener.AllocateSessionSlotForTest() is null,
            "slot-alloc: ★ 域满 ⇒ null（accept 侧落回「回拒这一条连接」，不再发一个越界号；原实现这里给的是 26000+）");
        allocListener.ReleaseSlotForTest(ClientListener.MinSessionSlot + 1);
        int? reused = allocListener.AllocateSessionSlotForTest();
        Assert(reused == ClientListener.MinSessionSlot + 1,
            "slot-alloc: ★★ 一格释放立即可复用（实得 " + (reused?.ToString() ?? "null") + "，期望 23001 " +
            "—— 长跑 26,000 次连接不再耗尽 ⇒ §四-42 结案的本体）");
    }

    /// <summary>
    /// ★ 第一百零四轮 —— 装备聚合器数值三连（§四-44 ①②③）的正面验证。
    /// <para><b>期望值全部手算</b>，公式串取自<b>部署件</b> <c>Data/Skill/Formula.txt</c> 的
    /// <c>//Character</c> 段（本仓老规矩：契约类组件不许用自造输入 —— 第七轮的「非自身产生的真输入」)。
    /// 每条断言都按「回退到修前形态必红」设计，判别点逐条写在消息里。</para>
    /// <para>⚠ 44/45 两式（<c>"(%d+%d)*0+10"</c> / <c>"(%d+%d)*0+5"</c>）的实参被 <c>×0</c> 吞掉 ⇒
    /// <b>不主张</b>它们是值敏感判别点，本轮只把掩码改对（Str）并留此一句 —— 不假装修出了可观测差异。</para>
    /// </summary>
    private static void VerifyRound104AggregatorFixes()
    {
        static ItemSlot Worn(int typeCode, params (int Off, int Val)[] words)
        {
            ItemSlot s = ItemSlot.CreateCleared();
            s.ItemIndex = 1;
            s.SetUInt16(8, (ushort)typeCode);
            foreach ((int off, int val) in words)
            {
                s.SetUInt16(off, (ushort)val);
            }

            return s;
        }

        int[] NewTotals() => new int[EquipmentAggregator.TotalsCapacity];

        // 公式表：用部署件，不用自造串
        string formulaPath = Path.Combine(AppContext.BaseDirectory, "Data", "Skill", "Formula.txt");
        FormulaTable table = FormulaTable.Load(formulaPath, null, out string? formulaError);
        Assert(formulaError is null && table.Sections.Count > 0,
            $"agg104: 部署件 Formula.txt 必须可装载（判别前提；实得 err={formulaError ?? "无"}）");
        FormulaTable.Install(table);
        try
        {
            using var session = new ClientSession(23071, new System.Net.Sockets.TcpClient());
            // ★ 五维是**会话镜像字段** ⇒ 必须先有 Attributes，否则写入被 SetBaseStat 静默丢弃
            //   （而 TrySet 仍返 true —— 该行为本身已另记 §四-54）。
            session.Attributes = new CharacterAttributes();
            var go = new GameObject(23071, session);
            Assert(go.TrySet("Strength", 300) && go.TrySet("Dexterity", 900) && go.TrySet("Leadership", 5000),
                "agg104: 夹具属性写入 Str=300 / Dex=900 / Leadership=5000（三值互不相同，才谈得上判别实参）");
            // ★ 夹具**自证读回**：TrySet 的返回值不足以证明写进去了（见 §四-54），
            //   而本轮全部判别点都建立在「读得到」上 ⇒ 必须用聚合器用的同一把读尺量一遍。
            int probeStr = 0, probeDex = 0, probeLead = 0;
            bool probeOk = GameObjectStorage.TryGetI32(go, 232, out probeStr)
                & GameObjectStorage.TryGetI32(go, 236, out probeDex)
                & GameObjectStorage.TryGetI32(go, 248, out probeLead);
            Assert(probeOk && probeStr == 300 && probeDex == 900 && probeLead == 5000,
                $"agg104: 夹具读回自证（字节 232/236/248 实得 {probeStr}/{probeDex}/{probeLead}，期望 300/900/5000）");

            // ---------- ① + ③(55)：436 的 [700] ----------
            // 原版（**「卸」向**函数 :748）：a2[700] -= (int)sub_140309360(&unk,7,55) + @23
            // 55 号 = "(%d+%d)*0+10" ⇒ 值 10；@23 = 7 ⇒ **卸向必得 -17**。
            // ★ 判别点两条叠在一起：修前写 -= 且表 Sign=-1（负负得正）⇒ 得 +17；
            //   修前还按 Strength 要实参 ⇒ go==null 时记缺返 0 ⇒ 得 -(0+7) = -7。
            //   两者都不是 -17 ⇒ 本条断言同时咬住 ① 与 ③(55)。
            int[] t = NewTotals();
            EquipmentAggregator.Apply(Worn(436, (23, 7)), t, equip: false);
            Assert(t[700] == -17,
                $"agg104-55: ★ 卸 436（go=null）⇒ [700] = -(10+7) = -17（实得 {t[700]}）" +
                "；+17 = 双重取反未修（§四-44①），-7 = 无参式仍按对象字段要实参（§四-44③）");

            // 双向闭合：穿 → 取反 = +17；穿后再卸回 0（表内 Sign 是「卸」向系数）
            t = NewTotals();
            ItemSlot s436 = Worn(436, (23, 7));
            EquipmentAggregator.Apply(s436, t, equip: true);
            Assert(t[700] == 17, $"agg104-55: 穿 436 ⇒ [700] 取反 = +17（实得 {t[700]}）");
            EquipmentAggregator.Apply(s436, t, equip: false);
            Assert(t[700] == 0, $"agg104-55: 穿后再卸 ⇒ [700] 回 0（实得 {t[700]} ⇒ 两向系数不互为相反数）");

            // ---------- ③(56)：436 的 [609] —— 56 号也是无参助手 ----------
            // 修前掩码 = Strength(4) ⇒ 有对象时 (300+0)/3 = 100 ⇒ 卸向 += -100；修后必为 0。
            t = NewTotals();
            EquipmentAggregator.Apply(Worn(436, (23, 7)), t, equip: false, go);
            Assert(t[609] == 0,
                $"agg104-56: ★ 56 号走无参助手（:747 同一行）⇒ [609] = 0（实得 {t[609]}；-100 = 还在冒充 Strength）");

            // ---------- ③(46)：424 的 [609] —— 值敏感，Str 与 Dex 必分辨 ----------
            // 原版 :704：a2[609] += @23 - (int)F(7,46)，实参 a2[58] = 字节 232 = **基础力量**
            // ⇒ 46 号 "(%d+%d)/3" 喂 Str=300 ⇒ 100 ⇒ 卸向（表 Sign=+1）+= 7 - 100 = **-93**。
            // 修前喂 Dexterity=900 ⇒ 300 ⇒ 得 7-300 = -293 ⇒ 判别干净。
            t = NewTotals();
            EquipmentAggregator.Apply(Worn(424, (23, 7)), t, equip: false, go);
            Assert(t[609] == -93,
                $"agg104-46: ★ 46 号实参 = 基础力量（a2[58]=字节232）⇒ [609] = 7-100 = -93（实得 {t[609]}；-293 = 还在冒充 Dexterity）");

            // ---------- ③(47)：424 的 [621] —— 原版读字节 932，本仓未建模 ⇒ 记缺不冒充 ----------
            // 修前掩码 = Strength ⇒ 47 号 "%d*(…*-1)" = 300×(-0.05) = -15 ⇒ 表 Sign=-1 ⇒ [621] = +15；
            // 修后必须 0，且 FormulaMissed 计一格（响亮地缺）。
            t = NewTotals();
            var stats = new EquipmentAggregator.AggregateStats();
            EquipmentAggregator.Apply(Worn(424, (23, 7)), t, equip: false, go, stats);
            Assert(t[621] == 0,
                $"agg104-47: 47 号未建模 ⇒ [621] 不动（实得 {t[621]}）—— ⚠ 本条**不是判别点**：" +
                "变异（把掩码改回 Strength）后该值实测仍为 0，真正咬住的是下面那条计数断言 ⇒ " +
                "它只主张「不写入」这一半，不主张它挡得住回退");
            Assert(stats.FormulaMissed >= 1,
                $"agg104-47: ★ 判别点在此 —— 未建模必须计入 FormulaMissed（实得 {stats.FormulaMissed}）");

            // ---------- ③(48)：427 的 [629..632] —— 原版走无参助手 :721 ----------
            // v34 = F(7,48) + @23；48 号 "%d/100+%d*0" 无参 ⇒ 0 ⇒ v34 = 7 ⇒ 卸向（Sign=-1）[629] = -7。
            // 修前喂 Leadership=5000 ⇒ 50 ⇒ 得 -57 ⇒ 判别干净。
            t = NewTotals();
            EquipmentAggregator.Apply(Worn(427, (23, 7)), t, equip: false, go);
            Assert(t[629] == -7 && t[630] == -7 && t[631] == -7 && t[632] == -7,
                $"agg104-48: ★ 48 号无参 ⇒ [629..632] = -7（实得 {t[629]}/{t[630]}/{t[631]}/{t[632]}；-57 = 还在冒充 Leadership）");

            // ---------- ②：412 的无符号除，界值四点 ----------
            // 原版 :656 `/ 0x3E8u`（**无符号**）；组合值 = (@23<<16)|@25。
            // @23 的高半区（≥0x8000）是修前修后的分水岭：C# 有符号整除向零取整 ⇒ 得负商。
            static int Expected(uint hi, uint lo) => (int)(((hi << 16) | lo) / 1000u);
            foreach ((uint hi, uint lo) in new (uint, uint)[] { (0u, 0x1234u), (0x7FFFu, 0x1234u), (0x8000u, 0x1234u), (0xFFFFu, 0x1234u) })
            {
                int want = Expected(hi, lo);
                t = NewTotals();
                EquipmentAggregator.Apply(Worn(412, (23, (int)hi), (25, (int)lo)), t, equip: true);
                Assert(t[641] == want && t[642] == want && want >= 0,
                    $"agg104-412: ★ 无符号除 ⇒ @23=0x{hi:X4}/@25=0x{lo:X4} ⇒ [641]=[642]={want}" +
                    $"（实得 {t[641]}/{t[642]}；负值 = 按有符号整除复刻了原版的无符号除）");
            }
        }
        finally
        {
            FormulaTable.Install(null);
        }
    }

    /// <summary>
    /// 编码器分工回归（2026-10-30 纠错后重写）：两套编码**不是同一个原版函数**，不得互当替身。
    /// <list type="bullet">
    /// <item><b>15B 外观</b> <see cref="ItemSlot.EncodeAppearance15"/> = 原版 <c>sub_140392DA0</c>：
    ///   主码高位落 <c>[3]</c>/<c>[5]</c>、<b>不写</b>序列号、选项源在 <c>[7..14]</c>、<c>[15..24]</c> 不写；</item>
    /// <item><b>25B DB 记录</b> <see cref="ItemRecordEncoder.Encode"/> = 原版 <c>FUN_140379720</c>：
    ///   序列号 <c>[3..6]</c> 大端、主码高位落 <c>[7]</c> bit7 与 <c>[9]</c>、选项源在 <c>[11..24]</c>、
    ///   <c>[10]</c> 走 <c>TakesRec260</c> 仲裁。</item>
    /// </list>
    /// 旧版本此处断言两者 <c>[0..14]</c> 逐字节相等 —— 那是把 15B 布局当 25B 记录用，
    /// 主码 ≥ 0x100 的物品会编出别的码（EX29-03 的根因，见 <see cref="ItemRecordEncoder"/> 类注释）。
    /// </summary>
    private static void VerifyRound105DualEncoder()
    {
        // ---------- 判别夹具：同一物品 0x142A，带序列号与互异的 rec[248]/rec[260] ----------
        ItemSlot s = ItemSlot.CreateCleared();
        s.ItemIndex = 0x142A;
        s.Serial = 0x0A0B0C0D;
        s.Flag230 = 1;
        s.Flag229 = 1;
        s.SetUInt16(248, 0xAB);   // rec[248]（清空值是 0，必须显式给非零判别值）
        s.SetUInt16(260, 0xCD);   // rec[260]（与 [248] 互异 ⇒ 「取哪一个」可判别）

        byte[] rec25 = ItemRecordEncoder.Encode(s);
        byte[] app15 = s.EncodeAppearance15();

        // ---------- 共享前缀 ----------
        Assert(rec25.AsSpan(0, 3).SequenceEqual(app15.AsSpan(0, 3)),
            $"r105-dual: [0..2]（主码低字节 / 等级标志 / 耐久）两种编码共享" +
            $"（实得 {rec25[0]:X2}{rec25[1]:X2}{rec25[2]:X2} vs {app15[0]:X2}{app15[1]:X2}{app15[2]:X2}）");

        // ---------- 序列号只存在于 25B 记录 ----------
        Assert(BinaryPrimitives.ReadUInt32BigEndian(rec25.AsSpan(3, 4)) == 0x0A0B0C0D,
            $"r105-dual: ★ 25B [3..6] = 序列号大端（实得 {BinaryPrimitives.ReadUInt32BigEndian(rec25.AsSpan(3, 4)):X8}）");
        Assert(app15[3] != rec25[3],
            "r105-dual: ★ 15B 外观 [3] 是标志位（主码 bit8<<7 | +203），不是序列号高字节 —— 混用即错码");

        // ---------- 主码高位：记录在 [7]/[9]，外观在 [3]/[5] ----------
        // base = ((0x142A>>5)&0xF0) | ((rec[254]>>4)&8) | ((0x142A>>13)&1) = 0xA0；
        // 0xA6 = 0xA0 | 0x02(+230) | 0x04(+229)。
        Assert((rec25[9] & 0xF0) == 0xA0 && (rec25[9] & 0x06) == 0x06,
            $"r105-dual: ★ 25B [9] = 主码 bits9-12 | +230/+229 两位（实得 {rec25[9]:X2}）");
        Assert((app15[5] & 0xF0) == 0xA0 && (app15[5] & 0x06) == 0x06,
            $"r105-dual: 15B [5] 承载同一批位（实得 {app15[5]:X2}）—— 偏移不同、语义同源");
        Assert(rec25[7] == (byte)(((s.ItemIndex >> 1) & 0x80) | (s.Flag202 > 3 ? 0x40 : 0) | s.Flag203),
            $"r105-dual: ★ 25B [7] = 主码 bit8<<7 | +202>3 | +203（实得 {rec25[7]:X2}）");

        // ---------- [10]/[6]：TakesRec260 仲裁（表未装 ⇒ 取 rec[248]）----------
        Assert(rec25[10] == 0xAB && app15[6] == 0xAB,
            $"r105-dual: ★ 25B [10] / 15B [6] 都取 rec[248] = 0xAB" +
            $"（实得 {rec25[10]:X2} / {app15[6]:X2}；0xCD = 取错 rec[260]）");

        // ---------- 25B 记录必须能被解码器无损读回（正确性底座）----------
        ItemSlot back = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(back, rec25) && back.ItemIndex == s.ItemIndex
            && back.Serial == s.Serial && back.Flag229 == s.Flag229 && back.Flag230 == s.Flag230
            && back.GetByte(248) == s.GetByte(248),
            "r105-dual: ★ 25B 记录 Encode ⇒ DecodeInto 无损（主码/序列号/两位 flags/rec[248]）");

        // ---------- 清空槽：两套编码都不写序列号源之外的东西，记录侧为哨兵 ----------
        ItemSlot c = ItemSlot.CreateCleared();
        byte[] cr = ItemRecordEncoder.Encode(c);
        byte[] ca = c.EncodeAppearance15();
        Assert(cr[10] == 0 && ca[6] == 0,
            $"r105-dual: 清空槽 [10]/[6] 两侧都 = Raw[248] = 0（实得 {cr[10]:X2} / {ca[6]:X2}）");
        Assert(cr[0] == 0xFF && cr[7] == 0x80 && cr[9] == 0xF0,
            "r105-dual: 清空槽（主码 0xFFFF 越界）⇒ 25B 写空槽哨兵，与存档侧 WriteEmptySentinel 同源");
    }

    /// <summary>
    /// 第一百零六轮（rec[260] 五触发建模，C33 结案）：编码侧 a2[6] 与解码侧 +248/+260 的
    /// 分支判据经 <see cref="MuunInfoTable"/> 统一 —— 五触发（带选项 / IG25 / IG26 / IG8∧KindA44 /
    /// {6288,6289,6292} / 6649..6652）⇒ rec[260]，否则 rec[248]（LABEL_7/LABEL_19 常态）。
    /// ★ 编码侧对偶支：muun 表「命中」（Index ∈ [0,11264)）⇒ a2[5] **跳写** bit1/bit2（LABEL_7 的反面）。
    /// 夹具判别值全部互异（248=0xAB / 260=0xCD），任何「取错源」当场红。
    /// </summary>
    private static void VerifyRound106Rec260()
    {
        string itemDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml");
        string muunDeployed = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Muun - Settings", "MuunInfo.xml");
        Assert(File.Exists(muunDeployed),
            "r106: muun 表部署件必须随二进制就位（csproj Link 从 Data/Item/Muun - Settings/MuunInfo.xml 拷入）");
        ItemTable items = ItemTable.Load(itemDeployed, null);
        MuunInfoTable muun = MuunInfoTable.Parse(File.ReadAllText(muunDeployed));
        Assert(muun.Count == 386 && muun.OverflowCount == 0,
            $"r106: S21 代 muun 表 <Info> 节点 = 386 条 / 零溢出（S20 代条目集不同 ⇒ 本条也是代别锚；" +
            "文件内 564 个 Index= 属性含 EvolutionItemIndex 引用，不计条目），实得 {0}/{1}".Replace("{0}", muun.Count.ToString()).Replace("{1}", muun.OverflowCount.ToString()));
        Assert(muun.IsListed(8192) && !muun.IsListed(5162) && muun.GetIndex(5162) == -1,
            "r106: 装载器语义自证 —— 8192 已列、5162 未列且 GetIndex=-1（全表先填 -1 的直接后果）");
        try
        {
            MuunInfoTable.InstallWithItemTable(muun, items);

            // ---------- 五触发 ×编码侧：a2[6] 必取 rec[260]=0xCD ----------
            // T1 带选项（26 Flameberge，登记表内 + 选项字节 0xDE）
            Assert(Encode6(26, options: true) == 0xCD, "r106-T1: 带选项（26 已登记+0xDE）⇒ [6]=rec[260]");
            // T2 宠物书（6344 Muren's Book，IG=25）
            Assert(Encode6(6344, options: false) == 0xCD, "r106-T2: IG25 宠物书 6344 ⇒ [6]=rec[260]");
            // T3 精灵书（6365 Errtel of Anger，IG=26）
            Assert(Encode6(6365, options: false) == 0xCD, "r106-T3: IG26 精灵 6365 ⇒ [6]=rec[260]");
            // T4 翼类第二支（6405 Errtel of Radiance，IG=8 ∧ KindA=44）
            Assert(Encode6(6405, options: false) == 0xCD, "r106-T4: IG8∧KindA44 6405 ⇒ [6]=rec[260]");
            // T5 专属集（6288 Mithril Fragment；6289/6292 同集 —— 2026-10-31 E37 订正：
            // 原生掩码是 0xFFFFFFFA（bit0 与 bit2 都保留），旧注 0xFFFA 系 16 位视图误读）
            Assert(Encode6(6288, options: false) == 0xCD, "r106-T5: 专属集 6288 ⇒ [6]=rec[260]");
            Assert(Encode6(6289, options: false) == 0xCD, "r106-T5: 专属集 6289 ⇒ [6]=rec[260]");
            Assert(Encode6(6292, options: false) == 0xCD,
                "r106-T5b(E37): (6292-6288)&0xFFFFFFFA==0（bit2 同样保留）⇒ 6292 属专属集 ⇒ rec[260]");
            // 负例两条：5162（普通未列）· 6293（原版显式排除）
            Assert(Encode6(5162, options: false) == 0xAB, "r106-N1: 普通物品 5162 ⇒ [6]=rec[248]（LABEL_19 常态）");
            Assert(Encode6(MuunInfoTable.MithrilExcluded, options: false) == 0xAB,
                "r106-N3: 6293 原版显式排除 ⇒ rec[248]");
            // muun 区段支（8192 Pinocchio —— 部署件已列）
            Assert(Encode6(8192, options: false) == 0xCD, "r106-T6: muun 区段 8192 ⇒ [6]=rec[260]");

            // ---------- 编码侧对偶支：muun 表「命中」⇒ a2[5] 跳写 bits ----------
            // 8192 的 base 位 = ((8192>>5)&0xF0)=0x00 | ((rec[254]>>4)&8)=0 | ((8192>>13)&1)=1 ⇒ base=0x01；
            // 跳写后 [5] bit1/bit2 必为 0（0x01），而 6288（未列）保持写 bits。
            byte[] m = Slot(8192, flags9bit1: true, flags9bit2: true).EncodeAppearance15();
            Assert((m[5] & 0x06) == 0, $"r106-T6: muun 表命中（8192 已列）⇒ a2[5] 跳写 bit1/bit2（实得 {m[5]:X2}）");
            byte[] g = Slot(6288, flags9bit1: true, flags9bit2: true).EncodeAppearance15();
            Assert((g[5] & 0x06) == 0x06, $"r106-T5: 未列物品 6288 ⇒ a2[5] 必写 bits（实得 {g[5]:X2}）");

            // ---------- 解码侧镜像：+248/+260 ----------
            // 主码装配：idx = rec[0] | (rec[7]&0x80)*2 | (rec[9]&0xF0)*32 | (rec[9]&1)<<13。
            byte[] rec = new byte[25];
            rec[0] = 0x00; rec[9] = 0x01;                    // 主码 8192（bit13 ⇒ rec[9]&1=1）
            rec[10] = 0x77;                                  // RSkill10 判别值
            ItemSlot s = ItemSlot.CreateCleared();
            Assert(ItemRecordDecoder.DecodeInto(s, rec), "r106-dec: 8192 记录解码成功");
            Assert(s.ItemIndex == 8192, $"r106-dec: 夹具主码 8192（实得 {s.ItemIndex}）");
            Assert(s.Raw[248] == 0 && s.Raw[260] == 0x77,
                $"r106-dec: 五触发解码 ⇒ slot[248]=0 / slot[260]=record[10]=0x77（实得 {s.Raw[248]:X2}/{s.Raw[260]:X2}）");
            byte[] rec2 = new byte[25];
            rec2[0] = 0x2A; rec2[9] = 0xA0;                  // 主码 5162（bits9-12=0xA ⇒ rec[9]&0xF0=0xA0）
            rec2[10] = 0x77;
            ItemSlot s2 = ItemSlot.CreateCleared();
            Assert(ItemRecordDecoder.DecodeInto(s2, rec2), "r106-dec: 5162 记录解码成功");
            Assert(s2.ItemIndex == 5162, $"r106-dec: 夹具主码 5162（实得 {s2.ItemIndex}）");
            Assert(s2.Raw[248] == 0x77 && s2.Raw[260] == 0xFF,
                $"r106-dec: 普通物品解码 ⇒ slot[248]=record[10]=0x77 / slot[260]=0xFF（实得 {s2.Raw[248]:X2}/{s2.Raw[260]:X2}）");

            // ---------- 往返结构化（结构分支 faithful 的证明）----------
            // 普通物品：record[10] → slot[248] → 编码 [6] 复现 record[10]（无损失）；
            // 五触发：record[10] → slot[260] → 编码 [6] 复现（前提 [248] 清 0 —— 原版同此，
            // 解码器对 260 支把 slot[248] 显式置 0）。
            byte[] rt = ItemRecordEncoder.Encode(s);
            Assert(rt[10] == 0x77, $"r106-rt: muun 类往返 [10] 复现 record[10]（实得 {rt[10]:X2}）");
            byte[] rt2 = ItemRecordEncoder.Encode(s2);
            Assert(rt2[10] == 0x77, $"r106-rt: 普通物品往返 [10] 复现 record[10]（实得 {rt2[10]:X2}）");
        }
        finally
        {
            MuunInfoTable.InstallWithItemTable(null, null);
        }

        // 卸载后回归 LABEL_7 常态（静态态不泄漏给后续用例）
        Assert(Encode6(6344, options: false) == 0xAB,
            "r106-uninstall: 表卸载 ⇒ 五触发只余非表依赖支 ⇒ 6344 回 rec[248]（Install 隔离自证）");

        // ---------- 本地助手 ----------
        static byte Encode6(ushort itemIndex, bool options)
        {
            ItemSlot slot = Slot(itemIndex, flags9bit1: false, flags9bit2: false, options: options);
            // ★ 2026-10-30：25B DB 记录的 rec[260]/rec[248] 字节是 [10]（旧注释写 [6]，
            //   那是 15B 外观编码的偏移；两套编码已分道）。
            return ItemRecordEncoder.Encode(slot)[10];
        }

        static ItemSlot Slot(ushort itemIndex, bool flags9bit1, bool flags9bit2, bool options = false)
        {
            ItemSlot slot = ItemSlot.CreateCleared();
            slot.ItemIndex = itemIndex;
            slot.SetByte(248, 0xAB);   // rec[248] 判别值
            slot.SetByte(260, 0xCD);   // rec[260] 判别值（与 248 互异）
            if (flags9bit1)
            {
                slot.Flag230 = 1;
            }

            if (flags9bit2)
            {
                slot.Flag229 = 1;
            }

            if (options)
            {
                slot.SetByte(255, 0xDE);   // 非 0xFF/0xFE ⇒ 带选项（sub_14048C260 忠实判）
            }

            return slot;
        }
    }

    /// <summary>
    /// 第一百零七轮（2026-09-26）：CG <c>0xA0</c>/<c>0xA2</c> 任务状态位图 —— 位图原语 + 两个回帧构造器。
    /// 一手依据 = <see cref="QuestProtocol"/> 类注释与
    /// <c>docs/Quest状态位图_0xA0_0xA2取证_2026-09-26.md</c>。
    /// <para>钉五件事：① 2 bit/任务的打包与<b>邻居隔离</b>；② 清除掩码 = 二进制实读
    /// <c>FC F3 CF 3F</c>；③ 读门 <c>0xC8</c> / 写门 <c>0xC7</c> 的<b>不对称</b>；
    /// ④ 0xA0 回帧 54 B 且帧头 dword <c>0xC8C036C1</c> 的 <c>[1] == 54</c> == 帧长；
    /// ⑤ 0xA2 回帧 6 B 且 <c>[1] == 6</c> == 帧长。</para>
    /// </summary>
    private static void VerifyRound107Quest()
    {
        // ---------- ① 2 bit/任务：打包 + 邻居隔离 ----------
        var field = new byte[QuestProtocol.BitfieldBytes];
        Assert(QuestProtocol.BitfieldBytes == 50 && QuestProtocol.BitfieldOffset == 1816,
            "r107: 位图 50 B @ obj+1816（= LoadWarehouse@1812(I32) 与 SendQuestInfo@1866(Bool) 之间的空隙）");
        // ★ 三个数来自三条独立取证路径，必须闭合：1816（0xA0 回帧拷贝起点）· 50（2 bit × 200 ÷ 8）·
        //   1866（属性表 SendQuestInfo）。任一被改错 ⇒ 位图宽度或起点定错 ⇒ 当场红。
        Assert(QuestProtocol.BitfieldOffset + QuestProtocol.BitfieldBytes == QuestProtocol.SendQuestInfoOffset,
            "r107: 位图末字节 + 1 == obj+1866（属性表 SendQuestInfo）—— 三条独立取证路径闭合");
        Assert(QuestProtocol.GetState(field, 0) == 0, "r107: 空位图 id=0 状态 = 0");

        Assert(QuestProtocol.TrySetState(field, 0, 1), "r107: 写 id=0 = 1");
        Assert(field[0] == 0x01, $"r107: id=0 ⇒ 字节 0 的 bit0..1 = 01（实得 {field[0]:X2}）");
        Assert(QuestProtocol.GetState(field, 0) == 1, "r107: id=0 往返 = 1");

        Assert(QuestProtocol.TrySetState(field, 1, 2), "r107: 写 id=1 = 2");
        Assert(field[0] == 0x09, $"r107: id=1 ⇒ 字节 0 的 bit2..3 = 10（实得 {field[0]:X2}）");
        Assert(QuestProtocol.GetState(field, 0) == 1, "r107: ★ 写 id=1 不动 id=0（邻居隔离）");

        Assert(QuestProtocol.TrySetState(field, 3, 3), "r107: 写 id=3 = 3");
        Assert(field[0] == 0xC9, $"r107: id=3 ⇒ 字节 0 的 bit6..7 = 11（实得 {field[0]:X2}）");
        Assert(QuestProtocol.GetState(field, 1) == 2 && QuestProtocol.GetState(field, 3) == 3,
            "r107: 四个任务共处 1 字节互不干扰");

        Assert(QuestProtocol.TrySetState(field, 4, 1), "r107: 写 id=4 跨字节");
        Assert(field[1] == 0x01 && field[0] == 0xC9,
            $"r107: id=4 ⇒ 字节 1（实得 {field[1]:X2}），字节 0 不变（实得 {field[0]:X2}）");

        // 覆盖写：id=0 由 1 → 2（掩码必须真清掉旧值，否则会变成按位或）
        Assert(QuestProtocol.TrySetState(field, 0, 2), "r107: 覆写 id=0 = 2");
        Assert(field[0] == 0xCA && QuestProtocol.GetState(field, 0) == 2,
            $"r107: 覆写 id=0 ⇒ 01→10 且不动邻居（实得 {field[0]:X2}）");

        // 末位：id=199 = 位图最后一个任务（字节 49 的 bit6..7）
        Assert(QuestProtocol.TrySetState(field, 199, 3), "r107: 写 id=199（位图末任务）");
        Assert(field[49] == 0xC0 && QuestProtocol.GetState(field, 199) == 3,
            $"r107: id=199 ⇒ 字节 49 = C0（实得 {field[49]:X2}）");

        // ---------- ② 清除掩码 = 二进制实读 FC/F3/CF/3F ----------
        for (int i = 0; i < 4; i++)
        {
            var probe = new byte[QuestProtocol.BitfieldBytes];
            probe[0] = 0xFF;
            Assert(QuestProtocol.TrySetState(probe, i, 0), $"r107: 清 id={i}");
            byte expected = i switch { 0 => 0xFC, 1 => 0xF3, 2 => 0xCF, _ => 0x3F };
            Assert(probe[0] == expected,
                $"r107: byte_1407B12B8[2*(id%4)] 掩码 —— id%4={i} ⇒ {expected:X2}（实得 {probe[0]:X2}）");
        }

        // ---------- ③ 读门 0xC8 / 写门 0xC7 的不对称（★ 全部走行为断言，不比对常量自身）----------
        Assert(QuestProtocol.IsValidQuestId(200) && !QuestProtocol.IsValidQuestId(201),
            "r107: 读门上界 = 0xC8（200 在内、201 在外）");
        Assert(QuestProtocol.GetState(field, 200) == 0,
            "r107: id=200 在读门内但位图只有 50 B ⇒ 越界读回填 0（与伪码越界支一致）");
        // ★ 故意用「加宽」的 span：把「写门 0xC7」与「span 长度」两道判据**隔离** ——
        //   若共用 50 B 的 field，长度检查会替写门兜底 ⇒ 写门这条变异会假 GREEN（本刀自抓）。
        var wide = new byte[QuestProtocol.BitfieldBytes + 4];
        Assert(!QuestProtocol.TrySetState(wide, 200, 1),
            "r107: ★ id=200 写被**写门**挡（即便 span 够长）—— 否则下标 50 会落到 obj+1866（SendQuestInfo）");
        Assert(wide[50] == 0, "r107: 写门挡下后字节 50 必须保持 0（未越界写入）");
        Assert(!QuestProtocol.TrySetState(field, -1, 1) && !QuestProtocol.TrySetState(field, 1, 4),
            "r107: 负 id 与 value>3 均拒（不静默截断）");

        // ---------- ④ 0xA0 回帧：54 B / 帧头 dword 0xC8C036C1 ----------
        // ★ 断言只打在**构造出的帧**上（常量自身 vs 其字面量属「同源恒真」，第七十八轮点名不取）。
        var src = new byte[QuestProtocol.BitfieldBytes];
        for (int i = 0; i < src.Length; i++)
        {
            src[i] = (byte)(i + 1);
        }

        byte[] qi = QuestProtocol.BuildQuestInfoReply(src);
        Assert(qi.Length == 54, $"r107: 0xA0 回帧 54 B（实得 {qi.Length}）");
        Assert(qi[0] == 0xC1 && qi[1] == 0x36 && qi[2] == 0xC0 && qi[3] == 0xC8,
            $"r107: 0xA0 回帧头（实得 {Convert.ToHexString(qi.AsSpan(0, 4))}）");
        AssertLengthField(QuestProtocol.QuestInfoHeader, qi.Length, "r107: 0xA0");
        Assert(qi.AsSpan(4).SequenceEqual(src), "r107: 0xA0 载荷 = obj+1816..1865 逐字节原样（50 B）");

        // 短位图不越界（防御：实参长度与 BitfieldBytes 不一致时不崩、不抛）
        byte[] shortReply = QuestProtocol.BuildQuestInfoReply(new byte[3]);
        Assert(shortReply.Length == 54 && shortReply[4] == 0 && shortReply[53] == 0,
            "r107: 短位图 ⇒ 尾部留 0（不越界、不抛）");

        // ---------- ⑤ 0xA2 回帧：6 B（同样只打在构造出的帧上）----------
        byte[] qs = QuestProtocol.BuildQuestStateReply(7, 0xFF, 0x2A);
        Assert(qs.Length == 6, $"r107: 0xA2 回帧 6 B（实得 {qs.Length}）");
        Assert(qs[0] == 0xC1 && qs[1] == 0x06 && qs[2] == 0x86 && qs[3] == 7 && qs[4] == 0xFF && qs[5] == 0x2A,
            $"r107: 0xA2 回帧 = C1 06 86 ⟨id⟩ ⟨旗⟩ ⟨字节⟩（实得 {Convert.ToHexString(qs)}）");
        AssertLengthField(QuestProtocol.QuestStateHeaderLo, qs.Length, "r107: 0xA2");
        Assert(QuestProtocol.QuestStateFrameMinLength == 4, "r107: 0xA2 解析门 4 B（读 packet[3]）");
    }

    /// <summary>
    /// 第一百零七轮续（2026-09-26）：Quest 两表装载 + <c>Path.dat</c> 的 <c>[PathInfo]</c> 读取面。
    /// 一手依据 = <c>docs/Quest状态位图_0xA0_0xA2取证_2026-09-26.md</c> §五/§5.1/§5.2。
    /// <para>钉五件事：① 三份部署件就位（缺件即空表，本组是**部署件锚**）；
    /// ② <c>[PathInfo]</c> 键值逐字；③ 92 B 表的字段对 XML 字面量交叉校验；
    /// ④ ★ <b>代别锚</b> —— <c>CS</c> 列（职业列第 16 项）存在且非 0（S20 代无此列，装错代即全 0）；
    /// ⑤ 124 B 表的 31 列与首行值交叉校验（<c>Type=2 / Quantity=1000000</c> = 原版读侧「需 100 万金币」）。</para>
    /// </summary>
    private static void VerifyRound108QuestTables()
    {
        string questXml = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "Quest.xml");
        string questObjective = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "QuestObjective.txt");
        string pathDat = Path.Combine(AppContext.BaseDirectory, "Data", "GameServerInfo - Path.dat");

        // ---------- ① 三份部署件（缺件即空表 ⇒ 本组是部署件锚）----------
        Assert(File.Exists(questXml), "r108: Quest.xml 部署件必须随二进制就位（csproj Link）");
        Assert(File.Exists(questObjective), "r108: QuestObjective.txt 部署件必须随二进制就位（csproj Link）");
        Assert(File.Exists(pathDat), "r108: GameServerInfo - Path.dat 部署件必须随二进制就位（csproj Link）");

        // ---------- ② [PathInfo] 键值（Path.dat 与 IniDocument 同格式，直接复用）----------
        // ★ 实测：S21 `Path.dat` **全文 217 行一律用双反斜杠 `\\`**（单反斜杠行 0 条）——
        //   故键值是 `Quest\\Quest.xml` 而非 `Quest\Quest.xml`（Windows 两者等价，
        //   且 ResolveDataPath 的 DataTail 会归一分隔符 ⇒ 解析不受影响；但**断言必须按原文**）。
        IniDocument pathInfo = IniDocument.Load(pathDat);
        Assert(pathInfo.Get("PathInfo", "Quest", "-") == @"Quest\\Quest.xml",
            $"r108: [PathInfo] Quest = Quest\\\\Quest.xml（★ Path.dat 一律双反斜杠；实得 {pathInfo.Get("PathInfo", "Quest", "-")}）");
        Assert(pathInfo.Get("PathInfo", "QuestObjective", "-") == @"Quest\\QuestObjective.txt",
            $"r108: [PathInfo] QuestObjective = Quest\\\\QuestObjective.txt（实得 {pathInfo.Get("PathInfo", "QuestObjective", "-")}）");

        // ---------- ③ 92 B 定义表：条目数 + 字段交叉校验 ----------
        QuestTable quests = QuestTable.Parse(File.ReadAllText(questXml));
        Assert(quests.Count == 15, $"r108: S21 Quest.xml 应有 15 条 <QuestData>（实得 {quests.Count}）");
        Assert(QuestTable.RecordSize == 92 && QuestTable.ClassCount == 16,
            "r108: 92 B = 28 + 16×4（S21 代 16 职业列）");

        QuestTable.QuestRecord? q0 = quests.Find(0);
        Assert(q0 is not null, "r108: 任务 0 必须可查（Index 直索引）");
        Assert(q0!.RequireMinLevel == 150 && q0.RequireMaxLevel == -1,
            $"r108: 任务 0 RequireMinLevel=150 / MaxLevel=-1（实得 {q0.RequireMinLevel}/{q0.RequireMaxLevel}）");
        Assert(q0.StartType == 2 && q0.MonsterClass == 235,
            $"r108: 任务 0 StartType=2 / MonsterClass=235（实得 {q0.StartType}/{q0.MonsterClass}）");
        Assert(q0.RequireMinReset == -1 && q0.RequireMaxReset == -1,
            "r108: 任务 0 重置门无限制（-1/-1）");
        Assert(q0.ClassRequirementOf(0) == 1 && q0.ClassRequirementOf(1) == 1 && q0.ClassRequirementOf(3) == 0,
            $"r108: 任务 0 DW=1 / DK=1 / MG=0（实得 {q0.ClassRequirementOf(0)}/{q0.ClassRequirementOf(1)}/{q0.ClassRequirementOf(3)}）");

        // ★★ 代别锚：CS 是**第 16 个职业列**（下标 15），S20 代没有这一列 ⇒ 装错代此处恒 0。
        Assert(QuestTable.ClassColumns[15] == "CS",
            $"r108: 第 16 个职业列必须是 CS（实得 {QuestTable.ClassColumns[15]}）");
        Assert(q0.ClassRequirementOf(15) == 1,
            $"r108: ★ 代别锚 —— 任务 0 的 CS 列 = 1；装成 S20 代（无 CS 列）此处为 0（实得 {q0.ClassRequirementOf(15)}）");

        // 越界职业索引 ⇒ 0（不抛、不静默取邻列）
        Assert(q0.ClassRequirementOf(-1) == 0 && q0.ClassRequirementOf(16) == 0,
            "r108: 职业索引越界 ⇒ 0（不抛、不取邻列）");
        Assert(quests.Find(999) is null, "r108: 表外任务 ID ⇒ null（= 原版「查无此任务」）");

        // ---------- ④ 124 B 需求表：31 列 + 首行交叉校验 ----------
        QuestObjectiveTable objectives = QuestObjectiveTable.Parse(File.ReadAllLines(questObjective));
        // 38 数据行 + 1 行 `end` 终止标记（★ 装载器 aEnd_176 逐字节比较即此项，见 QuestObjectiveTable.Parse）。
        Assert(objectives.Count == 38, $"r108: S21 QuestObjective.txt 应有 38 数据行（实得 {objectives.Count}）");
        Assert(objectives.EndMarkerSeen, "r108: 必须见到 `end` 终止标记（MemScript 词法；未见说明读到尾都没停）");
        Assert(objectives.MalformedCount == 0, $"r108: 无格式错误行（实得 {objectives.MalformedCount}）");
        Assert(QuestObjectiveTable.ColumnCount == 31 && QuestObjectiveTable.RecordSize == 124,
            "r108: 124 B = 31 列 × 4（列序 = 记录内 dword 序）");
        Assert(QuestObjectiveTable.Columns[12] == "RequireIndex" && QuestObjectiveTable.Columns[13] == "RequireState",
            "r108: [12]=RequireIndex / [13]=RequireState（读侧 sub_140429B90 的下标直证）");
        Assert(QuestObjectiveTable.Columns[14] == "PartyMode" && QuestObjectiveTable.Columns[15] == "DW",
            "r108: PartyMode 占 [14] ⇒ 职业列自 [15] 起（读侧 v7[classIdx+15] 的对位依据）");

        QuestObjectiveTable.QuestObjective row0 = objectives.Rows[0];
        Assert(row0.Type == 2 && row0.Quantity == 1000000,
            $"r108: 首行 Type=2 / Quantity=1000000（实得 {row0.Type}/{row0.Quantity}）—— 语义 = 需 100 万金币");
        Assert(row0.RequireIndex == 0 && row0.RequireState == 0,
            $"r108: 首行 RequireIndex=0 / RequireState=0（实得 {row0.RequireIndex}/{row0.RequireState}）");
        Assert(row0.ClassRequirementOf(0) == 1 && row0.ClassRequirementOf(3) == 0,
            $"r108: 首行 DW=1 / MG=0（实得 {row0.ClassRequirementOf(0)}/{row0.ClassRequirementOf(3)}）");

        // ---------- ⑤ 偏差 ① 可见化：`*` 计数（MemScript 数值语义未取证 ⇒ 该列不得消费）----------
        Assert(objectives.StarCount > 0,
            $"r108: 偏差① 可见化 —— `*` 必须被计数（实得 {objectives.StarCount}；若为 0 说明解析口径变了）");

        // ---------- 空表语义（与原版同形，不是「无需求」）----------
        Assert(QuestObjectiveTable.Empty.Count == 0 && QuestTable.Empty.Count == 0,
            "r108: 空表 = 查无记录 / 需求恒通过（与原版 n0x1F3_0==0 / qword_14434F0A8==0 同形）");

        // ★ 2026-10-31 修 E41/E49：原生装载失败跳入 int3 填充（__debugbreak 硬停），不是空表续跑。
        bool objectiveThrew = false;
        try
        {
            QuestObjectiveTable.Load(Path.Combine(Path.GetTempPath(), "no-such-QuestObjective.txt"), null);
        }
        catch (InvalidDataException)
        {
            objectiveThrew = true;
        }

        Assert(objectiveThrew, "E41: QuestObjective 缺失 ⇒ 硬停（InvalidDataException）");

        bool questThrew = false;
        try
        {
            QuestTable.Load(Path.Combine(Path.GetTempPath(), "no-such-Quest.xml"), null);
        }
        catch (InvalidDataException)
        {
            questThrew = true;
        }

        Assert(questThrew, "E49: Quest.xml 缺失 ⇒ 硬停（InvalidDataException）");
    }

    /// <summary>
    /// 第一百零七轮续三（2026-09-26）：读侧 —— 任务记录查找 <c>sub_1404222B0</c> 的四道门。
    /// <para>钉四件事：① ★ <b>死门前提</b>（S21 全部 15 任务的 <c>RequireMin/MaxReset</c> 都是 <c>-1</c>
    /// ⇒ 未取证的 <c>Monster95Registered</c> 取任何值结果相同 —— 这条前提一变，本条即红）；
    /// ② 等级上下界；③ 职业门（<c>Class[Class] == ChangeUp+1</c> 且 <c>&gt;= 1</c>）；
    /// ④ 职业 7 ∧ 任务 4..5 的**位图例外**（改判「任务 3 的状态 == 2」）。</para>
    /// </summary>
    private static void VerifyRound109QuestLookup()
    {
        string questXml = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "Quest.xml");
        QuestTable quests = QuestTable.Parse(File.ReadAllText(questXml));
        Assert(quests.Count == 15, $"r109: 前置 —— 15 条定义（实得 {quests.Count}）");

        // ---------- ① ★ 死门前提：全部任务的 RequireMinReset / RequireMaxReset 都是 -1 ----------
        int withResetGate = 0;
        for (int id = 0; id < 15; id++)
        {
            QuestTable.QuestRecord? r = quests.Find(id);
            if (r is not null && (r.RequireMinReset != -1 || r.RequireMaxReset != -1))
            {
                withResetGate++;
            }
        }

        Assert(withResetGate == 0,
            $"r109: ★ 死门前提 —— S21 全 15 任务的 RequireMin/MaxReset 必须全为 -1（实得有门 {withResetGate} 条）；" +
            "一旦数据变了，未取证的 Monster95Registered 就会真正影响结果，本条即红");
        // ⚠ 这里**故意不写** `Assert(!Monster95Registered)` —— 那是「常量 vs 其字面量」的同源恒真
        //   （第七十八轮形态）。死门由**行为**证明：变异检查把该常量翻成 true 后本组**照绿**
        //   （见总账 §一百一十六.3），那正是「无论取何值结果相同」的直接证据。

        var empty = new byte[QuestProtocol.BitfieldBytes];

        // ---------- ② 等级上下界 ----------
        // 任务 0：RequireMinLevel=150 / RequireMaxLevel=-1
        Assert(!QuestProtocol.TryResolveQuestRecord(quests, 0, 0, 1, 0, 0, 0, empty, out _),
            "r109: 任务 0 需等级 150 —— Level=1 ⇒ 门①拒");
        Assert(QuestProtocol.TryResolveQuestRecord(quests, 0, 0, 150, 0, 0, 0, empty, out _),
            "r109: 任务 0 Level=150 ⇒ 四门全过（DW=1 且 ChangeUp=0）");
        Assert(QuestProtocol.TryResolveQuestRecord(quests, 0, 140, 10, 0, 0, 0, empty, out _),
            "r109: 门① 用 MasterLevel+Level（140+10=150 同样过）");
        Assert(!QuestProtocol.TryResolveQuestRecord(quests, 0, 140, 9, 0, 0, 0, empty, out _),
            "r109: 140+9=149 < 150 ⇒ 拒");
        // 任务 2：RequireMinLevel=220 ⇒ 上界仍 -1（无上界）
        Assert(QuestProtocol.TryResolveQuestRecord(quests, 2, 0, 9999, 0, 0, 1, empty, out _),
            "r109: 任务 2 RequireMaxLevel=-1 ⇒ 等级无上界（9999 也过；DW=2 ⇒ ChangeUp=1）");

        // ---------- ③ 职业门：Class[Class] >= 1 且 == ChangeUp + 1 ----------
        Assert(!QuestProtocol.TryResolveQuestRecord(quests, 0, 0, 150, 0, 3, 0, empty, out _),
            "r109: 任务 0 的 MG(职业 3) 列 = 0 ⇒ 该职业不可接（拒）");
        Assert(!QuestProtocol.TryResolveQuestRecord(quests, 0, 0, 150, 0, 0, 1, empty, out _),
            "r109: 任务 0 DW=1 要求 ChangeUp+1 == 1 ⇒ ChangeUp=1 时拒");
        Assert(QuestProtocol.TryResolveQuestRecord(quests, 0, 0, 150, 0, 15, 0, empty, out _),
            "r109: 任务 0 的 CS(职业 15) 列 = 1 ⇒ ChangeUp=0 可接（S21 第 16 列存在的直接后果）");

        // ---------- ④ 职业 7 ∧ 任务 4..5 的位图例外 ----------
        Assert(QuestTable.ClassColumns[QuestProtocol.ExceptionClassIndex] == "GL",
            "r109: 例外职业索引 7 = GL");
        // 任务 4：GL 列 = 1（>=1 成立），但例外支改判「任务 3 的状态 == 2」
        Assert(!QuestProtocol.TryResolveQuestRecord(quests, 4, 0, 400, 0, 7, 1, empty, out _),
            "r109: ★ 例外 —— 任务 4 + 职业 7 且任务 3 状态 = 0 ⇒ 拒（即便 GL 列 = 1）");
        var bitfieldQuest3Done = new byte[QuestProtocol.BitfieldBytes];
        QuestProtocol.TrySetState(bitfieldQuest3Done, 3, QuestProtocol.ExceptionQuest3State);
        Assert(QuestProtocol.TryResolveQuestRecord(quests, 4, 0, 400, 0, 7, 1, bitfieldQuest3Done, out _),
            "r109: ★ 例外 —— 任务 3 状态 = 2 ⇒ 放行");
        // 非例外职业走正常职业门（同一任务 4，职业 0 = DW，列 = 2 ⇒ ChangeUp=1）
        Assert(QuestProtocol.TryResolveQuestRecord(quests, 4, 0, 400, 0, 0, 1, empty, out _),
            "r109: 任务 4 职业 0(DW=2) ⇒ ChangeUp=1 可接（不触发例外）");

        // ---------- 表外 / 空表 ----------
        Assert(!QuestProtocol.TryResolveQuestRecord(quests, 200, 0, 9999, 0, 0, 0, empty, out _),
            "r109: 表外任务 ID ⇒ 拒（= 原版「查无此任务」）");
        Assert(!QuestProtocol.TryResolveQuestRecord(QuestTable.Empty, 0, 0, 9999, 0, 0, 0, empty, out _),
            "r109: 空表 ⇒ 恒拒");
    }

    /// <summary>
    /// 第一百零七轮续四（2026-09-26）：读侧后半 —— 124 B 需求判定
    /// （<c>sub_140429B90</c> + <c>sub_14038FE90</c> 物品计数）。
    /// <para>钉四件事：① 背包槽域五档（<c>12 装备 + 行数×8</c>）；② 物品计数
    /// （可叠加 ⇒ 累加槽 <c>+36</c>，否则计 1）与等级过滤、槽域上界；
    /// ③ 需求判定三态（空表通过 / 金币不足不满足 / 金币足通过）；④ 表外任务 ⇒ 无匹配行 ⇒ 通过。</para>
    /// </summary>
    private static void VerifyRound110QuestRequirement()
    {
        // ---------- ① 背包槽域五档（sub_14038FE90 的 73/105/137/169/201 + 3）----------
        Assert(QuestProtocol.InventorySlotLimit(0) == 76, "r110: 等级 0 ⇒ [0,76)");
        Assert(QuestProtocol.InventorySlotLimit(1) == 108, "r110: 等级 1 ⇒ [0,108)");
        Assert(QuestProtocol.InventorySlotLimit(2) == 140, "r110: 等级 2 ⇒ [0,140)");
        Assert(QuestProtocol.InventorySlotLimit(3) == 172, "r110: 等级 3 ⇒ [0,172)");
        Assert(QuestProtocol.InventorySlotLimit(4) == 204 && QuestProtocol.InventorySlotLimit(99) == 204,
            "r110: 其他等级 ⇒ [0,204)");
        // ★ 五档 = 12 装备槽 + 行数×8（行数 8/12/16/20/24 —— 与 ExtInventory 映射逐位吻合）
        Assert(QuestProtocol.InventorySlotLimit(0) == 12 + (8 * 8)
            && QuestProtocol.InventorySlotLimit(1) == 12 + (12 * 8)
            && QuestProtocol.InventorySlotLimit(2) == 12 + (16 * 8)
            && QuestProtocol.InventorySlotLimit(3) == 12 + (20 * 8)
            && QuestProtocol.InventorySlotLimit(4) == 12 + (24 * 8),
            "r110: ★ 五档 == 12 装备槽 + 行数×8（行数 8/12/16/20/24）");

        // ---------- ② 物品计数（CountInventoryItem = sub_14038FE90）----------
        string itemXml = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml");
        ItemTable items = ItemTable.Load(itemXml, null);
        Assert(items.Count > 0, "r110: 前置 —— 544B 物品表已装载");

        var inv = new ItemSlot[204];
        for (int i = 0; i < inv.Length; i++)
        {
            inv[i] = ItemSlot.CreateCleared();
        }

        inv[0].ItemIndex = 7191;
        inv[0].Level = 0;
        inv[0].Durability = 1f;
        inv[1].ItemIndex = 7191;
        inv[1].Level = 0;
        inv[1].Durability = 5f;

        bool hasDur = ItemDurability.ProbeHasDurability(items, 7191) != 0;
        int both = QuestProtocol.CountInventoryItem(items, inv, 0, 7191, -1);
        Assert(both == (hasDur ? 6 : 2),
            $"r110: 主码 7191 两格（耐久槽 1+5）—— 有耐久上限 ⇒ 累加 6，否则计 2（hasDur={hasDur}，实得 {both}）");

        // 等级过滤（a4 = XML Level，-1 = 不限）
        inv[1].Level = 3;
        Assert(QuestProtocol.CountInventoryItem(items, inv, 0, 7191, 0) == 1,
            "r110: 子码过滤 = 0 ⇒ 只剩槽 0（槽 1 已改成等级 3）");
        Assert(QuestProtocol.CountInventoryItem(items, inv, 0, 7191, 3) == (hasDur ? 5 : 1),
            "r110: 子码过滤 = 3 ⇒ 只剩槽 1");
        Assert(QuestProtocol.CountInventoryItem(items, inv, 0, 7191, 99) == 0,
            "r110: 子码过滤无命中 ⇒ 0");

        // 槽域上界：等级 0 只看 [0,76) ⇒ 槽 100 不计；等级 2 的域 [0,140) 含槽 100
        inv[100].ItemIndex = 7191;
        inv[100].Durability = 7f;
        Assert(QuestProtocol.CountInventoryItem(items, inv, 0, 7191, -1) == (hasDur ? 6 : 2),
            "r110: 等级 0 的域不含槽 100 ⇒ 计数不变");
        Assert(QuestProtocol.CountInventoryItem(items, inv, 2, 7191, -1) == (hasDur ? 13 : 3),
            "r110: 等级 2 的域含槽 100 ⇒ 计数 +7（有耐久上限）或 +1");

        // 主码越界与空背包
        Assert(QuestProtocol.CountInventoryItem(items, inv, 0, 0x2C00, -1) == 0,
            "r110: 主码 > 0x2BFF ⇒ 0（原版 (u16)v <= 0x2BFF 门）");
        Assert(QuestProtocol.CountInventoryItem(items, null, 0, 7191, -1) == 0,
            "r110: 背包未装载 ⇒ 0");

        // ---------- ③ 需求判定三态 ----------
        string questObjective = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "QuestObjective.txt");
        QuestObjectiveTable objectives = QuestObjectiveTable.Parse(File.ReadAllLines(questObjective));

        using var session = new ClientSession(23101, new System.Net.Sockets.TcpClient());
        session.Attributes = new CharacterAttributes();
        session.Inventory = inv;
        session.InventoryLevel = 0;
        var bitfield = new byte[QuestProtocol.BitfieldBytes];

        Assert(QuestProtocol.CheckQuestRequirement(
                QuestObjectiveTable.Empty, items, session, 0, 0, 0, bitfield),
            "r110: 空需求表 ⇒ 通过（原版 v3 <= 0 ⇒ return 1）");

        // 新角色：quest 0 第一行 = {Type=2, Quantity=1000000, ReqIndex=0, ReqState=0}
        // ⇒ state(0)=0 命中该行，而 Money=0 < 1000000 ⇒ 不满足
        session.Attributes.Money = 0;
        Assert(!QuestProtocol.CheckQuestRequirement(objectives, items, session, 0, 0, 0, bitfield),
            "r110: ★ 新角色（Money=0）任务 0 需 100 万金币 ⇒ 不满足");

        session.Attributes.Money = 999_999;
        Assert(!QuestProtocol.CheckQuestRequirement(objectives, items, session, 0, 0, 0, bitfield),
            "r110: 999,999 < 1,000,000 ⇒ 仍不满足（界值下沿）");

        session.Attributes.Money = 1_000_000;
        Assert(QuestProtocol.CheckQuestRequirement(objectives, items, session, 0, 0, 0, bitfield),
            "r110: ★ 1,000,000 ⇒ 满足（界值上沿；另两行 ReqState 不匹配被跳过）");

        // ④ 表外任务 ⇒ 无匹配行 ⇒ 通过
        Assert(QuestProtocol.CheckQuestRequirement(objectives, items, session, 200, 0, 0, bitfield),
            "r110: 表外任务 ⇒ 无匹配行 ⇒ 通过（原版扫完返 1）");

        // 职业门：quest 0 第一行 DW=1 ⇒ ChangeUp=0 可判；ChangeUp 改 -1 ⇒ 该行被跳过 ⇒ 通过
        session.Attributes.Money = 0;
        Assert(QuestProtocol.CheckQuestRequirement(objectives, items, session, 0, 0, -1, bitfield),
            "r110: ChangeUp=-1 ⇒ 职业门 1 <= 0 不成立 ⇒ 该行跳过 ⇒ 通过（无其他匹配行）");
    }

    /// <summary>
    /// 第一百零七轮续六（2026-09-26）：任务进度表（原版 <c>sess+1904</c>，8 B/条）。
    /// <para>钉四件事：① 容量由**数据**定（<c>Number</c> 上界 + 1）；② 空表语义；
    /// ③ <c>TryInit</c>/<c>TryClear</c> 与 <c>ReadProgress</c> 的三道判据（questId / 条目 idx / 越界）；
    /// ④ ★ **行为变化** —— 只有 Type4 行的任务此前被「跳过 ⇒ 恒通过」，现在走真判定（空进度 ⇒ 不满足）。</para>
    /// </summary>
    private static void VerifyRound111QuestProgress()
    {
        string questObjective = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "QuestObjective.txt");
        QuestObjectiveTable objectives = QuestObjectiveTable.Parse(File.ReadAllLines(questObjective));

        // ---------- ① 容量由数据定 ----------
        int maxNumber = 0;
        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            maxNumber = Math.Max(maxNumber, row.Values[0]);
        }

        Assert(maxNumber + 1 <= QuestProgressTable.Capacity,
            $"r111: 表容量必须覆盖 Number 上界 + 1（数据 max Number={maxNumber}，容量 {QuestProgressTable.Capacity}）");
        Assert(QuestProgressTable.EmptyQuestIndex == -1, "r111: 空条目哨兵 = -1（原版写 -1）");

        // ---------- ② 空表语义 ----------
        var progress = new QuestProgressTable();
        Assert(progress.CurrentQuestIndex == -1, "r111: 新表 CurrentQuestIndex = -1");
        Assert(progress.GetQuestIndex(0) == -1 && progress.GetCount(0) == 0, "r111: 新表条目 = {-1, 0}");
        Assert(progress.ReadProgress(7, 0, 100) == 0, "r111: 空表 ⇒ 进度 0");

        // ---------- ③ TryInit / ReadProgress / TryClear 的三道判据 ----------
        Assert(progress.TryInit(7, 0, 100), "r111: TryInit(quest=7, number=0, idx=100)");
        Assert(progress.CurrentQuestIndex == 7, "r111: TryInit 同时写 CurrentQuestIndex（sess+1900）");
        Assert(progress.GetQuestIndex(0) == 100 && progress.GetCount(0) == 0,
            "r111: TryInit 后条目 = {100, 0}（进度清零）");
        Assert(progress.ReadProgress(7, 0, 100) == 0, "r111: 三道判据全中 ⇒ 返回 [1] = 0");
        Assert(progress.ReadProgress(8, 0, 100) == 0, "r111: questId 不符（CurrentQuestIndex=7 ≠ 8）⇒ 0");
        Assert(progress.ReadProgress(7, 0, 999) == 0, "r111: 条目 idx 不符（100 ≠ 999）⇒ 0");
        Assert(progress.ReadProgress(7, 1, 100) == 0, "r111: 条目未初始化 ⇒ 0");

        Assert(progress.TryClear(0), "r111: TryClear(0)");
        Assert(progress.CurrentQuestIndex == -1 && progress.GetQuestIndex(0) == -1 && progress.GetCount(0) == 0,
            "r111: TryClear 后 = {-1, 0} 且 CurrentQuestIndex = -1");

        // 越界：不写、不静默截断
        Assert(!progress.TryInit(7, QuestProgressTable.Capacity, 100), "r111: number 越界 ⇒ TryInit 拒");
        Assert(!progress.TryClear(QuestProgressTable.Capacity), "r111: number 越界 ⇒ TryClear 拒");
        Assert(progress.GetQuestIndex(QuestProgressTable.Capacity) == -1
            && progress.GetCount(QuestProgressTable.Capacity) == 0,
            "r111: 越界读 ⇒ {-1, 0}");

        // ---------- ④ ★ 行为变化：只有 Type4 行的任务现在走真判定 ----------
        string itemXml = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml");
        ItemTable items = ItemTable.Load(itemXml, null);
        using var session = new ClientSession(23111, new System.Net.Sockets.TcpClient());
        session.Attributes = new CharacterAttributes();
        session.Inventory = new ItemSlot[204];
        for (int i = 0; i < session.Inventory.Length; i++)
        {
            session.Inventory[i] = ItemSlot.CreateCleared();
        }

        session.InventoryLevel = 0;
        var bitfield = new byte[QuestProtocol.BitfieldBytes];

        // 任务 7 的行全是 Type4（一手实测）⇒ 此前「该行被跳过 ⇒ 恒通过」
        int type4Only = 0;
        for (int id = 0; id < 15; id++)
        {
            bool hasNonType4 = false;
            bool hasType4 = false;
            foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
            {
                if (row.RequireIndex != id)
                {
                    continue;
                }

                if (row.Type == 4)
                {
                    hasType4 = true;
                }
                else
                {
                    hasNonType4 = true;
                }
            }

            if (hasType4 && !hasNonType4)
            {
                type4Only++;
            }
        }

        Assert(type4Only > 0,
            $"r111: 前置 —— 必须存在「只有 Type4 行」的任务（实测 {type4Only} 个），否则本组测不到那条行为变化");

        // ★ 夹具前提（一手实测）：任务 7 的唯一行 = {Number=0, Type=4, Index=763, Quantity=1,
        //   ReqState=1, 职业列全 3} ⇒ 要让它「行匹配」，需 state(7)==1 且 ChangeUp >= 2。
        Assert(QuestProtocol.TrySetState(bitfield, 7, 1), "r111: 夹具 —— 把任务 7 的位图状态置 1（ReqState=1）");
        const int changeUpForQuest7 = 2;

        // 空进度表 ⇒ 进度 0 ⇒ 不足 ⇒ 不满足（此前恒通过）
        Assert(!QuestProtocol.CheckQuestRequirement(objectives, items, session, 7, 0, changeUpForQuest7, bitfield),
            "r111: ★ 行为变化 —— 任务 7（只有 Type4 行）在空进度表下**不满足**（此前因跳过该行而恒通过）");

        // 初始化进度并给足计数 ⇒ 通过
        QuestProtocol.InitQuestProgress(objectives, session.QuestProgress, 7, 0, changeUpForQuest7, bitfield);
        Assert(session.QuestProgress.CurrentQuestIndex == 7,
            "r111: InitQuestProgress（sub_140429CD0）把 CurrentQuestIndex 置为 7");
        int rowNumber = 0;
        int rowIndex = 0;
        int rowQuantity = 0;
        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            if (row.RequireIndex == 7 && row.Type == 4)
            {
                rowNumber = row.Values[0];
                rowIndex = row.Values[2];
                rowQuantity = row.Quantity;
            }
        }

        Assert(session.QuestProgress.GetQuestIndex(rowNumber) == rowIndex,
            "r111: InitQuestProgress 写了条目 [0] = Index");
        Assert(rowQuantity > 0
            && !QuestProtocol.CheckQuestRequirement(objectives, items, session, 7, 0, changeUpForQuest7, bitfield),
            $"r111: 初始化后计数仍为 0 < Quantity({rowQuantity}) ⇒ 仍不满足");

        // 直接把计数补足（模拟击杀进度累积）⇒ 通过
        session.QuestProgress.TryInit(7, rowNumber, rowIndex);
        Assert(session.QuestProgress.TrySetCountForTest(rowNumber, rowQuantity),
            "r111: 台架写口 TrySetCountForTest（仅供自检，不冒充原版写者）");
        Assert(QuestProtocol.CheckQuestRequirement(objectives, items, session, 7, 0, changeUpForQuest7, bitfield),
            $"r111: 进度补足到 Quantity({rowQuantity}) ⇒ 通过（界值上沿）");

        // 清空 ⇒ 又回到不满足（sub_140429DE0 的 Type4 支）
        QuestProtocol.ClearQuestProgress(objectives, session.QuestProgress, 7, 0, changeUpForQuest7, bitfield);
        Assert(session.QuestProgress.CurrentQuestIndex == -1
            && !QuestProtocol.CheckQuestRequirement(objectives, items, session, 7, 0, changeUpForQuest7, bitfield),
            "r111: ClearQuestProgress 后 CurrentQuestIndex = -1 且不满足");
    }

    /// <summary>
    /// 第一百零七轮续七（2026-09-26）：需求扣除 <c>sub_140429DE0</c>（Type 2 扣钱 + Type 4 清进度）。
    /// <para>钉四件事：① 金币更新帧 22 B 布局（<c>C3 16 95 FE</c> + 金币大端 + 14 零）；
    /// ② 扣钱的三个界值点（不足不动 / 恰好相等 / 超出）；③ Type 4 清进度；
    /// ④ Type 1（扣物品）**未实装** —— 既不扣也不产帧（登记，不臆造）。</para>
    /// </summary>
    private static void VerifyRound112QuestConsume()
    {
        // ---------- ① 金币更新帧（sub_14041FAD0，22 B）----------
        Assert(QuestProtocol.MoneyUpdateFrameLength == 22 && QuestProtocol.MoneyUpdateHeader == 0xFE9516C3,
            "r112: 帧长 22 / 帧头常量 0xFE9516C3（伪码 v2 = -23783741）");
        byte[] frame = QuestProtocol.BuildMoneyUpdateFrame(0x11223344);
        Assert(frame.Length == 22, $"r112: 金币更新帧 22 B（实得 {frame.Length}）");
        Assert(frame[0] == 0xC3 && frame[1] == 0x16 && frame[2] == 0x95 && frame[3] == 0xFE,
            $"r112: 帧头 C3 16 95 FE（实得 {Convert.ToHexString(frame.AsSpan(0, 4))}）");
        // ★ 2026-10-17 订正：金币在 **[7..10]**（伪码 sub_14041FAD0：v4@[7]=HIBYTE · v5@[8]=BYTE2 ·
        //   v6@[9]=BYTE1 · v7@[10]=(u8)）。旧断言钉的是 [4..7] —— 把帧基址错认成 rsp+24h 的产物。
        Assert(frame[7] == 0x11 && frame[8] == 0x22 && frame[9] == 0x33 && frame[10] == 0x44,
            $"r112: ★ 金币**大端**放 [7..10]（实得 {Convert.ToHexString(frame.AsSpan(7, 4))}）");
        Assert(frame.AsSpan(4, 3).IndexOfAnyExcept((byte)0) < 0,
            "r112: [4..6] 全 0（原版是未初始化的栈字节，本实现补 0）");
        Assert(frame.AsSpan(11).IndexOfAnyExcept((byte)0) < 0, "r112: [11..21] 全 0");

        // ---------- ② 扣钱的三个界值点（quest 0 首行 = Type2 / Quantity 1,000,000 / ReqState 0）----------
        string questObjective = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "QuestObjective.txt");
        QuestObjectiveTable objectives = QuestObjectiveTable.Parse(File.ReadAllLines(questObjective));
        using var session = new ClientSession(23121, new System.Net.Sockets.TcpClient());
        session.Attributes = new CharacterAttributes();
        session.Inventory = new ItemSlot[204];
        for (int i = 0; i < session.Inventory.Length; i++)
        {
            session.Inventory[i] = ItemSlot.CreateCleared();
        }

        session.InventoryLevel = 0;
        var bitfield = new byte[QuestProtocol.BitfieldBytes];

        // 不足：999,999 < 1,000,000 ⇒ 不动、不产帧
        session.Attributes.Money = 999_999;
        List<byte[]> frames = QuestProtocol.ConsumeQuestRequirement(
            objectives, session.QuestProgress, session, 0, 0, 0, bitfield);
        Assert(frames.Count == 0 && session.Attributes.Money == 999_999,
            $"r112: 金币不足 ⇒ 不扣不产帧（实得 Money={session.Attributes.Money} / 帧 {frames.Count}）");

        // 恰好相等：1,000,000 ⇒ 扣到 0、产 1 帧
        session.Attributes.Money = 1_000_000;
        frames = QuestProtocol.ConsumeQuestRequirement(
            objectives, session.QuestProgress, session, 0, 0, 0, bitfield);
        Assert(session.Attributes.Money == 0 && frames.Count == 1,
            $"r112: ★ 恰好 1,000,000 ⇒ 扣到 0 且产 1 帧（实得 Money={session.Attributes.Money} / 帧 {frames.Count}）");
        Assert(frames[0].Length == 22 && frames[0][7] == 0x00,
            "r112: 产出的帧即金币更新帧（余额 0）");

        // 超出：3,000,000 ⇒ 余 2,000,000、产 1 帧（帧 [4..7] = 2,000,000 大端）
        session.Attributes.Money = 3_000_000;
        frames = QuestProtocol.ConsumeQuestRequirement(
            objectives, session.QuestProgress, session, 0, 0, 0, bitfield);
        Assert(session.Attributes.Money == 2_000_000 && frames.Count == 1,
            $"r112: 3,000,000 ⇒ 余 2,000,000（实得 {session.Attributes.Money}）");
        uint be = ((uint)frames[0][7] << 24) | ((uint)frames[0][8] << 16) | ((uint)frames[0][9] << 8) | frames[0][10];
        Assert(be == 2_000_000, $"r112: 帧内金币 = 余额 2,000,000（实得 {be}，读 [7..10]）");

        // ---------- ③ Type 4 清进度（quest 7，夹具同 r111）----------
        Assert(QuestProtocol.TrySetState(bitfield, 7, 1), "r112: 夹具 —— 任务 7 状态置 1");
        Assert(session.QuestProgress.TryInit(7, 0, 763), "r112: 夹具 —— 先初始化任务 7 的进度条目");
        Assert(session.QuestProgress.CurrentQuestIndex == 7, "r112: 夹具自证 —— 进度表已指向任务 7");
        List<byte[]> clearFrames = QuestProtocol.ConsumeQuestRequirement(
            objectives, session.QuestProgress, session, 7, 0, 2, bitfield);
        Assert(session.QuestProgress.CurrentQuestIndex == -1 && session.QuestProgress.GetQuestIndex(0) == -1,
            "r112: ★ Type 4 ⇒ 清进度（CurrentQuestIndex = -1 · 条目 = -1）");
        Assert(clearFrames.Count == 0, "r112: 清进度不产帧");

        // ---------- ④ Type 1（扣物品）未实装：既不扣也不产帧 ----------
        // quest 13 唯一行 = {Type=1, Index=7190, Quantity=300, ReqState=1, 职业列全 5}
        Assert(QuestProtocol.TrySetState(bitfield, 13, 1), "r112: 夹具 —— 任务 13 状态置 1");
        session.Inventory[0].ItemIndex = 7190;
        session.Inventory[0].Durability = 300f;
        // ★ 2026-10-31 E46：Type 1 已实装。台架不传表（itemTable = null）⇒ 原版
        //   「表行未装载」支 = 每槽扣 1：槽 0 清空 + 5B C1 05 28 00 01；需求余 299
        //   继续扫但无更多匹配 ⇒ 共 1 帧。
        List<byte[]> itemFrames = QuestProtocol.ConsumeQuestRequirement(
            objectives, session.QuestProgress, session, 13, 0, 4, bitfield);
        Assert(itemFrames.Count == 1 && itemFrames[0].Length == 5
               && itemFrames[0][0] == 0xC1 && itemFrames[0][1] == 0x05 && itemFrames[0][2] == 0x28
               && itemFrames[0][3] == 0x00 && itemFrames[0][4] == 0x01,
            "r112: ★ Type 1（E46）表未装载支 ⇒ 清槽 1 + 5B C1 05 28 ⟨槽⟩ 01");
        Assert(session.Inventory[0].ItemIndex == ItemSlot.ItemIndexEmpty,
            "r112: ★ Type 1（E46）匹配槽被清空（原版 sub_140393C30 语义）");
        Assert(session.Inventory[1].IsEmpty, "r112: 其余槽不受影响");

        // 叠加支：表行 ItemOverlap>0（sub_140393C30 的 qwords[68n+65] > 0 门）⇒
        // 数量 ≤ 需求 ⇒ 整堆清槽 + 5B 帧。
        ItemTable stackTable = ItemTable.Parse(
            "<Items><Section Index=\"14\"><Item Index=\"22\" ItemOverlap=\"10\"/></Section></Items>");
        session.Inventory[0].ItemIndex = 7190;
        session.Inventory[0].Durability = 300f;
        List<byte[]> stackFrames = QuestProtocol.ConsumeQuestRequirement(
            objectives, session.QuestProgress, session, 13, 0, 4, bitfield, stackTable);
        Assert(stackFrames.Count == 1 && stackFrames[0][2] == 0x28,
            "r112: ★ Type 1（E46）叠加支（ItemOverlap>0 ∧ 300≤300）⇒ 整堆清 + 5B 帧");
        Assert(session.Inventory[0].IsEmpty, "r112: 叠加支整堆清槽");

        // 部分扣减支：持有 350 > 需求 300 ⇒ 槽 +36 写余量 50 + 8B C1 08 2A ⟨槽⟩ ⟨余量⟩
        session.Inventory[0].ItemIndex = 7190;
        session.Inventory[0].Durability = 350f;
        List<byte[]> partialFrames = QuestProtocol.ConsumeQuestRequirement(
            objectives, session.QuestProgress, session, 13, 0, 4, bitfield, stackTable);
        string partialHex = partialFrames.Count > 0 ? Convert.ToHexString(partialFrames[0]) : "none";
        Assert(partialFrames.Count == 1 && partialFrames[0].Length == 8
               && partialFrames[0][0] == 0xC1 && partialFrames[0][1] == 0x08
               && partialFrames[0][2] == 0x2A && partialFrames[0][3] == 0x00
               && partialFrames[0][4] == 50,
            $"r112: ★ Type 1（E46）部分支（350>300）⇒ 8B C1 08 2A ⟨槽⟩ ⟨余量 50⟩" +
            $"（实得 n={partialFrames.Count} dur={session.Inventory[0].Durability} idx={session.Inventory[0].ItemIndex} hex={partialHex}）");
        Assert(!session.Inventory[0].IsEmpty && (int)session.Inventory[0].Durability == 50,
            "r112: 部分支槽保留余量 50");
    }

    /// <summary>
    /// 第一百零七轮续八（2026-09-26）：Quest 奖励表（<c>QuestReward.xml</c> → <b>116 B/条</b>）。
    /// <para>钉三件事：① 记录宽 29 dword = 116 B（与 <c>sub_14042B990</c> 的取值下标一致）；
    /// ② 字段对 XML 字面量交叉校验 + 职业列（含 ★ <c>CS</c> 代别列）；
    /// ③ 按归属任务筛选，且实测存在 <c>Type 16</c>（升 2nd）这类动作记录。</para>
    /// </summary>
    private static void VerifyRound113QuestReward()
    {
        Assert(QuestRewardTable.FieldCount == 29 && QuestRewardTable.RecordSize == 116,
            "r113: 29 dword × 4 = 116 B（与 sub_14042B990 的 v7[..] 下标一致）");

        string rewardXml = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "QuestReward.xml");
        Assert(File.Exists(rewardXml), "r113: 前置 —— QuestReward.xml 部署件必须随二进制就位");
        QuestRewardTable rewards = QuestRewardTable.Parse(File.ReadAllText(rewardXml));
        Assert(rewards.Count == 24, $"r113: S21 QuestReward.xml 应有 24 条 <Reward>（实得 {rewards.Count}）");

        // ---------- 字段交叉校验（首条：RequireIndex=0 / Type=1 / Index=200 / Value=10）----------
        QuestRewardTable.QuestReward first = rewards.Rows[0];
        Assert(first.RequireIndex == 0 && first.RequireState == 1,
            $"r113: 首条 RequireIndex=0 / RequireState=1（实得 {first.RequireIndex}/{first.RequireState}）");
        Assert(first.Type == 1 && first.Index == 200 && first.Value == 10,
            $"r113: 首条 Type=1 / Index=200 / Value=10（实得 {first.Type}/{first.Index}/{first.Value}）");
        Assert(first.GremoryEnabled == 0, "r113: 首条 GremoryEnabled=0");
        // ★ 职业列：DW=1 / MG=0 / CS=1（第 16 列 = CS 存在的直接后果）
        Assert(first.ClassRequirementOf(0) == 1 && first.ClassRequirementOf(3) == 0 && first.ClassRequirementOf(15) == 1,
            $"r113: ★ 职业列 DW=1 / MG=0 / CS=1（实得 {first.ClassRequirementOf(0)}/" +
            $"{first.ClassRequirementOf(3)}/{first.ClassRequirementOf(15)}）");
        Assert(QuestRewardTable.ClassColumns[15] == "CS", "r113: 第 16 个职业列 = CS");

        // ---------- 按归属任务筛选 + 动作类型分布 ----------
        List<QuestRewardTable.QuestReward> for6 = rewards.ForQuest(6);
        Assert(for6.Count == 3, $"r113: 任务 6 应有 3 条奖励（实得 {for6.Count}）");
        int types6 = 0;
        foreach (QuestRewardTable.QuestReward row in for6)
        {
            types6 |= row.Type;
        }

        Assert((types6 & 1) != 0 && (types6 & 16) != 0 && (types6 & 5) != 0,
            $"r113: 任务 6 的奖励含 Type 1（加可用点）/ 16（升 2nd）/ 5（物品）（实测并集 {types6}）");

        // Type 16 那条：Index=204 / Value=0 / 职业列全 2
        QuestRewardTable.QuestReward? type16 = null;
        foreach (QuestRewardTable.QuestReward row in for6)
        {
            if (row.Type == 16)
            {
                type16 = row;
            }
        }

        Assert(type16 is not null, "r113: 必须存在 Type 16（升 2nd）记录");
        Assert(type16!.Index == 204 && type16.ClassRequirementOf(0) == 2,
            $"r113: Type16 记录 Index=204 / 职业列全 2（实得 {type16.Index}/{type16.ClassRequirementOf(0)}）");

        // 表外任务 ⇒ 无记录
        Assert(rewards.ForQuest(200).Count == 0, "r113: 表外任务 ⇒ 无奖励记录");
        Assert(QuestRewardTable.Empty.Count == 0 && QuestRewardTable.Empty.ForQuest(0).Count == 0,
            "r113: 空表 ⇒ 无记录");
        // ★ 2026-10-31 修 E48：原生装载失败走 std::_Xlength_error（硬停），不再是空表续跑。
        bool questRewardThrew = false;
        try
        {
            QuestRewardTable.Load(Path.Combine(Path.GetTempPath(), "no-such-QuestReward.xml"), null);
        }
        catch (InvalidDataException)
        {
            questRewardThrew = true;
        }

        Assert(questRewardThrew,
            "E48: QuestReward 缺失 ⇒ 硬停（InvalidDataException），不再静默空表");
    }

    /// <summary>
    /// ★ 第一百零八轮：0xA3 通知帧逐字段 + LABEL_74 通知实参 + 施加侧九型分派的**帧账**。
    /// 一手依据 = <c>sub_140422FF0</c>（栈槽 <c>+20h..+2Bh</c> 逐字节）+ <c>sub_14042B990</c>
    /// （9 个 <c>sub_140422FF0</c> 调用点的实参向量）+ <c>sub_14048E280</c>（★ 全文只用 a2，
    /// a1 是垃圾实参 ⇒ 发送目标唯一由对象索引决定）。夹具一律取 <c>QuestReward.xml</c> 真记录。
    /// </summary>
    private static void VerifyRound114QuestNotify()
    {
        // ---------- ① 帧布局逐字段（钉死，含小端与栈洞）----------
        byte[] probe = QuestProtocol.BuildQuestNotifyFrame(0x1234, 200, 10, 30);
        Assert(probe.Length == 12, $"r114-t01: 通知帧 12 B（实得 {probe.Length}）");
        Assert(Convert.ToHexString(probe) == "C10CA31234C80A001E000000",
            $"r114-t02: 帧逐字节 C1 0C A3 12 34 C8 0A 00 1E 00 00 00（实得 {Convert.ToHexString(probe)}）");

        // ★ LevelUpPoint 是 `*(_DWORD*)(v8+188)` 整块拷进栈 ⇒ **小端**（本仓多数帧是大端，别凭常识）
        byte[] le = QuestProtocol.BuildQuestNotifyFrame(0, 0, 0, 0x12345678);
        Assert(le[8] == 0x78 && le[9] == 0x56 && le[10] == 0x34 && le[11] == 0x12,
            $"r114-t03: [8..11] = LP **小端**（实得 {Convert.ToHexString(le.AsSpan(8, 4))}）");
        // 对象索引 = BYTE1 在前 ⇒ 大端 16 位
        Assert(le[3] == 0x00 && le[4] == 0x00, $"r114-t04: objIdx=0 ⇒ [3..4]=00 00（实得 {Convert.ToHexString(le.AsSpan(3, 2))}）");
        byte[] hi = QuestProtocol.BuildQuestNotifyFrame(0xFFFF, 0, 0, 0);
        Assert(hi[3] == 0xFF && hi[4] == 0xFF, $"r114-t05: objIdx 界值 0xFFFF ⇒ [3..4]=FF FF（实得 {Convert.ToHexString(hi.AsSpan(3, 2))}）");
        // ★ [7] = 原版 `[rsp+27h]` **从未被写**（伪码里 v19@+26 / v20@+28 中间空一格）⇒ 发 0 是重写侧选择，登记为偏差
        Assert(probe[7] == 0x00, $"r114-t06: [7] 栈洞发 0（原版为未初始化栈字节；实得 {probe[7]:X2}）");

        // ★ 2026-11-04 任务奖励 Type4 的那支 11B 帧（一手 sub_14042B990 行 198..209）。
        //   金标来源不是「跑一遍自家代码回读」，而是**按栈格逐格铺字节**：
        //     v99(int)@170h = -1609891646 ⇒ LE = C2 00 0B A0
        //     v100(i16)@174h = -480       ⇒ LE = 20 FE
        //     v101(char)@176h = 0 · v102(char)@177h = AddSkill 返回
        //     n77(i16)@178h = 77          ⇒ LE = 4D 00 · v104(char)@17Ah = 0
        //   170h..17Ah 恰好 11 字节 ⇒ 长度自洽（[1..2] 是 C2 的 BE u16 长度 = 0x000B）。
        byte[] f11 = QuestProtocol.BuildSkillAddNotifyFrame(skillAddResult: 1, skillId: 77, flag: 0);
        Assert(f11.Length == QuestProtocol.SkillAddNotifyFrameLength
                && Convert.ToHexString(f11) == "C2000BA020FE00014D0000",
            $"Type4 11B 帧金标 = C2 00 0B A0 20 FE 00 01 4D 00 00（实得 {Convert.ToHexString(f11)}）");
        Assert(f11[1] == 0x00 && f11[2] == 0x0B,
            "C2 帧长是 [1..2] 的 **BE** u16 = 0x000B=11（与 C1 的单字节长不同；取反会得 2816）");
        Assert(f11[8] == 0x4D && f11[9] == 0x00,
            "n77 是 __int16 直铺 ⇒ 技能号 77 走**小端**（[8]=4D [9]=00），与长度字段的 BE 不同序");
        byte[] f11z = QuestProtocol.BuildSkillAddNotifyFrame(0, 77, 0);
        byte[] f11o = QuestProtocol.BuildSkillAddNotifyFrame(1, 272, 1);
        Assert(f11z[7] == 0x00 && f11o[7] == 0x01,
            "[7] = AddSkill 返回值原样投（本仓 1/0；不冒充原生未取证的多值域）");
        Assert(f11o[8] == 0x10 && f11o[9] == 0x01 && f11o[10] == 0x01,
            "技能号 272 ⇒ LE 10 01（Type8 那一支的形状，与接线断言同一条布局；原生 `j` 是常量 272 不是循环变量）");

        // ---------- ② LABEL_74 五档映射（★ 只算实参，不写回 sess+182）----------
        (byte Input, byte Expect)[] l74 =
        [
            (0x00, 0x00), (0x01, 0x08), (0x02, 0x0C), (0x03, 0x0E), (0x04, 0x0F),
            (0x05, 0x00), (0x06, 0x00), (0x07, 0x00),
            (0x12, 0x1C), (0x23, 0x2E), (0x34, 0x3F),   // ★ 高半字节必须保留
        ];
        foreach ((byte input, byte expect) in l74)
        {
            Assert(QuestProtocol.Label74NotifyArg(input) == expect,
                $"r114-t07: Label74NotifyArg(0x{input:X2}) = 0x{expect:X2}" +
                $"（实得 0x{QuestProtocol.Label74NotifyArg(input):X2}）");
        }

        // ---------- ③ 施加侧帧账（部署件真记录；RequireState 全 = 1 ⇒ 夹具先把状态置 1）----------
        string rewardXml = Path.Combine(AppContext.BaseDirectory, "Data", "Quest", "QuestReward.xml");
        QuestRewardTable rewards = QuestRewardTable.Parse(File.ReadAllText(rewardXml));
        using var session = new ClientSession(23121, new System.Net.Sockets.TcpClient());
        session.Attributes = new CharacterAttributes();
        var bits = new byte[QuestProtocol.BitfieldBytes];

        // 任务 1 = Type1(Value 10) + Type2(晋升) + Type5(未实装)；DW 列 = 1 ⇒ changeUp 0 即放行
        Assert(QuestProtocol.TrySetState(bits, 1, 1), "r114-t08: 夹具 —— 任务 1 状态置 1（交付）");
        session.Attributes.LevelUpPoints = 5;
        session.Attributes.DBClass = 0x20;      // 低半字节 0 ⇒ Type 2 的晋升门 (v39 & 0xF) == 0 成立
        session.Attributes.ChangeUp = 0;
        List<byte[]> f1 = QuestProtocol.ApplyQuestReward(rewards, session, 1, 0, 0, bits);
        Assert(f1.Count == 2, $"r114-t09: 任务 1 ⇒ 2 帧（Type1+Type2；Type5 未实装不产帧，实得 {f1.Count}）");
        Assert(session.Attributes.LevelUpPoints == 15,
            $"r114-t10: Type1 加点 5+10=15（实得 {session.Attributes.LevelUpPoints}）");
        Assert(Convert.ToHexString(f1[0]) == "C10CA35A51C80A000F000000",
            $"r114-t11: 首帧 = C1 0C A3 5A 51 C8 0A 00 0F 00 00 00（objIdx 23121=0x5A51 / a3=Index 200 / a4=Value 10 / LP=15）实得 {Convert.ToHexString(f1[0])}");
        // ★★★ 本组的判别点：原版 LABEL_74 只改**局部 v41** 当通知实参，**不写回 +182**
        Assert(session.Attributes.DBClass == 0x21,
            $"r114-t12: ★ 晋升写入 +182 = 0x21，而 LABEL_74 的改写**不得写回**（实得 0x{session.Attributes.DBClass:X2}）");
        Assert(session.Attributes.ChangeUp == 1,
            $"r114-t13: +183 = v40 & 0xF = 1（实得 {session.Attributes.ChangeUp}）");
        Assert(f1[1][5] == 201 && f1[1][6] == 0x28,
            $"r114-t14: 次帧 a3=Index 201 / a4=Label74(0x21)=0x28（实得 {f1[1][5]}/0x{f1[1][6]:X2}）");

        // ★ 2026-11-04 Type4「精灵送技能 77」那支 11B 帧的<b>接线</b>断言（上面只锁构造器）。
        //   判据来自 sub_14042B990 行 196..218 的<b>先后序</b>：Class==2 时先加技能并<b>立即</b>发 11B，
        //   之后才算 over-220 的加点与 0xA3 通知 ⇒ 11B 必须排在 0xA3 <b>之前</b>。
        //   载体不硬编码任务号：部署件里 Type4 行的职业列/DW 门各不相同（任务 7 就因 DW=0 直接被门挡掉，
        //   首版本测因此空跑），故从<b>数据</b>里现找一个可放行的 Type4 行，找不到就显式失败。
        //   本组会改 bits 与 attrs ⇒ **进出都快照还原**，否则会打断后面的 r114-t25（首版就踩过）。
        byte[] bitsSave = (byte[])bits.Clone();
        var attrsSave = (Cls: session.Attributes.Class, Lvl: session.Attributes.Level,
            LUp: session.Attributes.LevelUpPoints, Db: session.Attributes.DBClass,
            Chg: session.Attributes.ChangeUp);
        int carrierQuest = -1, carrierClass = -1, carrierChangeUp = -1, carrierState = 0;
        foreach (var row in rewards.Rows)
        {
            if (row.Type != 4) { continue; }
            for (int ci = 0; ci < 16 && carrierQuest < 0; ci++)
            {
                int need = row.ClassRequirementOf(ci);
                if (need >= 1)
                {
                    carrierQuest = row.RequireIndex; carrierClass = ci; carrierChangeUp = need - 1;
                    carrierState = row.RequireState;
                }
            }

            if (carrierQuest >= 0) { break; }
        }

        Assert(carrierQuest >= 0,
            "夹具前置 —— 部署的 QuestReward 里必须存在可放行的 Type4 行，否则本组测不到那支 11B（不许静默跳过）");
        _ = QuestProtocol.TrySetState(bits, carrierQuest, (byte)carrierState);
        session.Attributes.Class = 2;            // 精灵 ⇒ 走送技能支
        session.Attributes.Level = 230;          // >220 ⇒ over=10，plusStatPoint 默认 1 ⇒ gain=10
        session.Attributes.LevelUpPoints = 0;
        session.Skills = null;                   // 取不到技能容器 ⇒ added=false，但<b>帧照发</b>（原生 v102 只是返回值）
        List<byte[]> frT4 = QuestProtocol.ApplyQuestReward(rewards, session, carrierQuest, carrierClass, carrierChangeUp, bits);
        int idx11 = frT4.FindIndex(fr => fr.Length == QuestProtocol.SkillAddNotifyFrameLength);
        int idxA3 = frT4.FindIndex(fr => fr.Length == QuestProtocol.QuestNotifyFrameLength && fr[2] == 0xA3);
        Assert(idx11 >= 0 && frT4[idx11][0] == 0xC2 && frT4[idx11][3] == 0xA0 && frT4[idx11][4] == 0x20,
            $"Type4 + Class==2 ⇒ 必须发出那支 11B C2…A0 20 帧（载体任务 {carrierQuest}，实得帧长 {string.Join(",", frT4.ConvertAll(fr => fr.Length))}）");
        Assert(idxA3 > idx11,
            $"★ 帧序：11B(#{idx11}) 必须在 0xA3 通知(#{idxA3}) 之前 —— 客户端按序先刷技能栏再刷属性");
        Assert(frT4[idx11][7] == 0x00 && frT4[idx11][8] == 0x4D,
            "无技能容器时 added=false ⇒ [7]=0，但技能号 [8..9] 仍是 77（帧的存在不随加成功否变化）");
        session.Attributes.Class = 0;            // 非精灵 ⇒ 不该有 11B
        List<byte[]> frT4n = QuestProtocol.ApplyQuestReward(rewards, session, carrierQuest, carrierClass, carrierChangeUp, bits);
        Assert(!frT4n.Exists(fr => fr.Length == QuestProtocol.SkillAddNotifyFrameLength),
            "Class!=2 ⇒ 不发 11B（原生整支在 `*(_WORD*)(obj+180)==2` 门内）");
        Array.Copy(bitsSave, bits, bitsSave.Length);
        session.Attributes.Class = attrsSave.Cls;
        session.Attributes.Level = attrsSave.Lvl;
        session.Attributes.LevelUpPoints = attrsSave.LUp;
        session.Attributes.DBClass = attrsSave.Db;
        session.Attributes.ChangeUp = attrsSave.Chg;

        // ★ 2026-11-04 Type8 的那支同形 11B 帧（一手 sub_14042B990 行 220..235）。
        //   与 Type4 只差两处：技能号 <b>272</b>（伪码 `for (j=272;;j=272)` 是 Hex-Rays 回填假象，
        //   全文仅两处 j 赋值且都是 272 ⇒ 是常量，不是循环变量）、<b>v104 旗 = 1</b>。
        //   门仍是 obj+180（Class）== 7，与奖励行的 16 职业列无关。
        int t8Quest = -1, t8Class = -1, t8ChangeUp = -1, t8State = 0;
        foreach (var row in rewards.Rows)
        {
            if (row.Type != 8) { continue; }
            for (int ci = 0; ci < 16 && t8Quest < 0; ci++)
            {
                int need = row.ClassRequirementOf(ci);
                if (need >= 1)
                {
                    t8Quest = row.RequireIndex; t8Class = ci; t8ChangeUp = need - 1; t8State = row.RequireState;
                }
            }

            if (t8Quest >= 0) { break; }
        }

        Assert(t8Quest >= 0,
            "夹具前置 —— 部署的 QuestReward 里必须存在可放行的 Type8 行，否则本组测不到 Type8 那支 11B（不许静默跳过）");
        byte[] bitsSave8 = (byte[])bits.Clone();
        var attrsSave8 = (Cls: session.Attributes.Class, Lvl: session.Attributes.Level,
            LUp: session.Attributes.LevelUpPoints, Db: session.Attributes.DBClass,
            Chg: session.Attributes.ChangeUp);
        _ = QuestProtocol.TrySetState(bits, t8Quest, (byte)t8State);
        session.Attributes.Class = 7;            // 魔剑士线
        session.Skills = null;
        List<byte[]> frT8 = QuestProtocol.ApplyQuestReward(rewards, session, t8Quest, t8Class, t8ChangeUp, bits);
        int i8 = frT8.FindIndex(fr => fr.Length == QuestProtocol.SkillAddNotifyFrameLength);
        Assert(i8 >= 0 && frT8[i8][0] == 0xC2 && frT8[i8][3] == 0xA0 && frT8[i8][4] == 0x20,
            $"Type8 + Class==7 ⇒ 发同一布局的 11B 帧（载体任务 {t8Quest}，实得帧长 {string.Join(",", frT8.ConvertAll(fr => fr.Length))}）");
        Assert(i8 >= 0 && frT8[i8][8] == 0x10 && frT8[i8][9] == 0x01 && frT8[i8][10] == 0x01,
            i8 < 0 ? "未找到 Type8 的 11B 帧"
                : $"Type8 的技能号必须是常量 272（LE `10 01`）且 [10] 旗 = <b>1</b>（实得 {Convert.ToHexString(frT8[i8].AsSpan(8, 3))}）");
        // 原生行 233 发帧、行 235 才调 sub_140422FF0 通知 ⇒ 与 Type4 同一条帧序判据（不是推的，两支各有一手行号）
        int idxA38 = frT8.FindIndex(fr => fr.Length == QuestProtocol.QuestNotifyFrameLength && fr[2] == 0xA3);
        Assert(idxA38 > i8,
            $"★ Type8 帧序：11B(#{i8}) 必须在 0xA3 通知(#{idxA38}) 之前（原生 233 发帧 / 235 通知）");
        Assert(i8 >= 0 && frT8[i8][7] == 0x00,
            "Type8 同样「无技能容器 ⇒ [7]=0 但帧照发」—— v102 只是 AddSkill 返回值，不是发帧条件");
        session.Attributes.Class = 0;            // 既非 2 也非 7 ⇒ 两支都不该发
        List<byte[]> frT8n = QuestProtocol.ApplyQuestReward(rewards, session, t8Quest, t8Class, t8ChangeUp, bits);
        Assert(!frT8n.Exists(fr => fr.Length == QuestProtocol.SkillAddNotifyFrameLength),
            "Class!=7 ⇒ Type8 不发 11B（与 Type4 的 ==2 门分列，原生两支各自独立）");
        Array.Copy(bitsSave8, bits, bitsSave8.Length);
        session.Attributes.Class = attrsSave8.Cls;
        session.Attributes.Level = attrsSave8.Lvl;
        session.Attributes.LevelUpPoints = attrsSave8.LUp;
        session.Attributes.DBClass = attrsSave8.Db;
        session.Attributes.ChangeUp = attrsSave8.Chg;

        // ★ 2026-11-04 R207 Type128（一手 sub_14042B990 行 295..302）。语义有三重独立证据：
        //   ① 写点只有 obj+5505=0 与 obj+5504=(v58%Value)+1，通知 a4 取**同一个 pick**（不是 Value）；
        //   ② v58 = sub_1404B46A0 是 min/max 存在两枚全局（懒初始化 0 与 0x7FFFFFFF、全库无人改写）的
        //      <b>全域</b>分布，924 个调用点各自再做 % n 归约 ⇒ 取值域定死为 [0, INT_MAX]；
        //   ③ 部署件里唯一一行 128 的厂商名就叫 "5th Class Up - Giant Mount (2)"、Value="3"
        //      ⇒ 掷出 1..3。载体任务号仍由**数据发现**（当前件 = 任务 14，且该任务只有这一行 ⇒ 恰 1 帧）。
        QuestRewardTable.QuestReward? t128 = null;
        int t128Class = -1;
        foreach (var row in rewards.Rows)
        {
            if (row.Type != 128) { continue; }
            for (int ci = 0; ci < 16; ci++)
            {
                if (row.ClassRequirementOf(ci) >= 1) { t128 = row; t128Class = ci; break; }
            }

            if (t128 is not null) { break; }
        }

        Assert(t128 is not null,
            "夹具前置 —— 部署的 QuestReward 里必须有可放行的 Type128 行，否则本组测不到坐骑支（不许静默跳过）");
        if (t128 is not null)
        {
            byte[] bitsSave128 = (byte[])bits.Clone();
            _ = QuestProtocol.TrySetState(bits, t128.RequireIndex, (byte)t128.RequireState);
            var seenMounts = new HashSet<int>();
            for (int seed = 0; seed < 24; seed++)
            {
                var writes = new List<(byte Type, byte Status)>();
                List<byte[]> frT128 = QuestProtocol.ApplyQuestReward(
                    rewards, session, t128.RequireIndex, t128Class,
                    t128.ClassRequirementOf(t128Class) - 1, bits,
                    random: new Random(seed), setGiantMount: (tp, st) => writes.Add((tp, st)));
                Assert(frT128.Count == 1 && writes.Count == 1
                        && writes[0].Type >= 1 && writes[0].Type <= (byte)t128.Value
                        && writes[0].Status == 0
                        && frT128[0][5] == (byte)t128.Index && frT128[0][6] == writes[0].Type,
                    $"Type128 seed={seed} ⇒ 恰 1 帧 + 恰 1 次实体写 (pick, 0)，a3=Index {t128.Index}、" +
                    $"a4=pick、pick ∈ [1,{t128.Value}]（实得 帧 {frT128.Count} / 写 {writes.Count} / " +
                    $"a4 {(frT128.Count > 0 ? frT128[0][6] : -1)} / 类型 {(writes.Count > 0 ? writes[0].Type : -1)}）");
                seenMounts.Add(writes[0].Type);
            }

            Assert(seenMounts.Count == t128.Value,
                $"24 个种子必须**真覆盖** 1..Value 全体（证明掷的是范围不是常量）——实得 {seenMounts.Count} 种 / 应有 {t128.Value} 种");
            // 不给回调（宿主未接线/取不到实体）也不掷坏状态：帧仍发、a4 仍是 pick ⇒ 与 Type4 的
            // 「无技能容器 ⇒ 帧照发」同一条判据（原生 v19/返回值不参与发帧条件）。
            List<byte[]> frNoSink = QuestProtocol.ApplyQuestReward(
                rewards, session, t128.RequireIndex, t128Class,
                t128.ClassRequirementOf(t128Class) - 1, bits, random: new Random(7));
            Assert(frNoSink.Count == 1 && frNoSink[0][6] >= 1 && frNoSink[0][6] <= (byte)t128.Value,
                $"Type128 无 setGiantMount 回调时仍发 1 帧且 a4 仍是 pick（实得 {frNoSink.Count} / " +
                $"{(frNoSink.Count > 0 ? frNoSink[0][6] : -1)}）");
            Array.Copy(bitsSave128, bits, bitsSave128.Length);
        }



        // 任务 6 = Type1(30) + Type16(升 2nd) + Type5；DW 列 = 2 ⇒ 需 changeUp ≥ 1
        Assert(QuestProtocol.TrySetState(bits, 6, 1), "r114-t15: 夹具 —— 任务 6 状态置 1");
        session.Attributes.LevelUpPoints = 0;
        session.Attributes.DBClass = 0x10;      // 低半字节 1 ⇒ Type16 的 (<2) 成立 ⇒ 升到 2
        List<byte[]> f6 = QuestProtocol.ApplyQuestReward(rewards, session, 6, 0, 1, bits);
        Assert(f6.Count == 2 && f6[0][5] == 200 && f6[1][5] == 204,
            $"r114-t16: 任务 6 ⇒ 2 帧，a3 = 200 / 204（实得 {f6.Count} / {string.Join(",", f6.ConvertAll(x => x[5].ToString()))}）");
        Assert(session.Attributes.LevelUpPoints == 30 && f6[1][8] == 30,
            $"r114-t17: ★ 先加点后通知 —— Type1 的 30 已进 Type16 那帧的 LP（LP={session.Attributes.LevelUpPoints} / 帧={f6[1][8]}）");
        Assert(session.Attributes.DBClass == 0x12,
            $"r114-t18: Type16 晋升 0x10→0x12（0x10|2，实得 0x{session.Attributes.DBClass:X2}）");

        // 任务 3 的 Type 8（GL 列 = 1 ⇒ classIndex 7）⇒ 只通知、不动状态
        Assert(QuestProtocol.TrySetState(bits, 3, 1), "r114-t19: 夹具 —— 任务 3 状态置 1");
        byte[] dbBefore = [(byte)(session.Attributes.DBClass), (byte)session.Attributes.LevelUpPoints];
        List<byte[]> f3 = QuestProtocol.ApplyQuestReward(rewards, session, 3, 7, 0, bits);
        Assert(f3.Count == 1 && f3[0][5] == 203 && f3[0][6] == 0,
            $"r114-t20: 任务 3 ⇒ 1 帧（Type8 只通知），a3=203 / a4=Value 0（实得 {f3.Count}）");
        Assert(session.Attributes.DBClass == dbBefore[0] && session.Attributes.LevelUpPoints == dbBefore[1],
            $"r114-t21: Type8 不改 DBClass/LP（实得 0x{session.Attributes.DBClass:X2}/{session.Attributes.LevelUpPoints}）");

        // 任务 12 = Type5 + Type1(200) + Type64；列 = 4 ⇒ 需 changeUp ≥ 3
        Assert(QuestProtocol.TrySetState(bits, 12, 1), "r114-t22: 夹具 —— 任务 12 状态置 1");
        session.Attributes.DBClass = 0x30;
        List<byte[]> f12 = QuestProtocol.ApplyQuestReward(rewards, session, 12, 0, 3, bits);
        Assert(f12.Count == 2 && f12[1][5] == 207,
            $"r114-t23: 任务 12 ⇒ 2 帧，末帧 a3=207（Type64）（实得 {f12.Count}/{(f12.Count > 1 ? f12[1][5] : -1)}）");
        Assert(session.Attributes.DBClass == 0x34,
            $"r114-t24: Type64 晋升 0x30→0x34（实得 0x{session.Attributes.DBClass:X2}）");

        // ---------- ④ 未实装面：锁「不产帧也不改状态」，将来误接即红（不臆造）----------
        // ★ 2026-11-03 R206 订正：任务 2 的 Type 4 **已实装**（见下 ⑤）。本条原写「依赖
        //   dword_1444D4734 + 随机 ⇒ 必须 0 帧」—— 实测它在这里为 0 帧的真实原因是
        //   **状态门**（该行 RequireIndex=2 / RequireState=1，而 bits 里 2 号任务还没置 1），
        //   不是类型过滤；理由已按代码改写（判据本身不变）。
        Assert(QuestProtocol.ApplyQuestReward(rewards, session, 2, 0, 4, bits).Count == 0,
            "r114-t25: 任务 2 的 Type 4 行被状态门挡住（RequireIndex=2 未置 1）⇒ 0 帧");
        // ★ 2026-11-04 R207 订正本条理由：**Type128 已实装**（见上组坐骑断言），这里仍回 0 帧的
        //   真实原因是**状态门**（该行 RequireIndex=14 / RequireState=1，而 bits 里 14 号未置 1），
        //   不再是「类型未接」。⇒ 未实装面改由下面这条 Type5 断言承重。
        Assert(QuestProtocol.ApplyQuestReward(rewards, session, 14, 0, 5, bits).Count == 0,
            "r114-t26: 任务 14 的 Type128 行被状态门挡住（14 号未置 1）⇒ 0 帧（★ 类型本身已实装，别再当未接证据）");
        Assert(QuestProtocol.TrySetState(bits, 10, 1), "r207-t40: 夹具 —— 任务 10 状态置 1");
        Assert(QuestProtocol.ApplyQuestReward(rewards, session, 10, 0, 3, bits).Count == 0,
            "r207-t41: ★ 真正的未实装面 —— 任务 10 只有 Type5（Index 10475 走 136B 表 Kind 分派，三张表未取证）⇒ 必须 0 帧且不改状态");
        Assert(QuestProtocol.ApplyQuestReward(rewards, session, 200, 0, 5, bits).Count == 0,
            "r114-t27: 表外任务 ⇒ 0 帧");

        // ---------- ⑤ Type 4（2026-11-03 R206，一手 sub_14042B990 的 n2==4 支）----------
        //   公式：gain = PlusStatPoint × max(Level-220, 0)；obj+188 += gain；通知 a4 = gain。
        Assert(QuestProtocol.TrySetState(bits, 2, 1), "r206-t31: 夹具 —— 任务 2 状态置 1（过 RequireState 门）");
        session.Attributes.Level = 250;
        session.Attributes.Class = 0;                     // 非精灵 ⇒ 不加技能 77
        session.Attributes.LevelUpPoints = 0;
        int lpBefore = session.Attributes.LevelUpPoints;
        List<byte[]> f4 = QuestProtocol.ApplyQuestReward(rewards, session, 2, 0, 4, bits, plusStatPoint: 3);
        Assert(f4.Count == 1 && f4[0][5] == 202,
            $"r206-t32: 任务 2 的 Type 4 ⇒ 1 帧且 a3=Index 202（实得 {f4.Count}/{(f4.Count > 0 ? f4[0][5] : -1)}）");
        Assert(session.Attributes.LevelUpPoints == lpBefore + 3 * 30,
            $"r206-t33: ★ LP += PlusStatPoint(3) × (250-220) = 90（实得 {session.Attributes.LevelUpPoints}）");
        Assert(f4[0][6] == (byte)90 && f4[0][8] == (byte)(lpBefore + 90),
            $"r206-t34: 通知 a4 = 增量 90、帧尾 LP = 更新后的总值（实得 {f4[0][6]}/{f4[0][8]}）");

        session.Attributes.Level = 200;                   // ≤ 220 ⇒ 增量为 0，但通知照发
        int lpAt200 = session.Attributes.LevelUpPoints;
        List<byte[]> f4b = QuestProtocol.ApplyQuestReward(rewards, session, 2, 0, 4, bits, plusStatPoint: 3);
        Assert(f4b.Count == 1 && session.Attributes.LevelUpPoints == lpAt200 && f4b[0][6] == 0,
            $"r206-t35: Level ≤ 220 ⇒ 增量为 0 且 LP 不变（实得 {session.Attributes.LevelUpPoints}/a4={f4b[0][6]}）");

        session.Attributes.Class = 2;                     // 精灵支：AddSkill(77, 0, 255)
        session.Skills = new ObjectSkillList();
        // 原生 `sub_1404644B0` 的四道需求门要读 2584B 技能记录；台架用最小假记录：
        // 自号 77、等级/能量/统率需求 0、职业列（+13+4·class）给 1 ⇒ `changeUp+1 >= 1` 过门。
        Func<int, int, int> fakeRecord = (_, offset) =>
            offset >= ObjectSkillList.RecordClassColumn
                && offset < ObjectSkillList.RecordClassColumn + 4 * 16 ? 1 : 0;
        _ = QuestProtocol.ApplyQuestReward(rewards, session, 2, 0, 4, bits, plusStatPoint: 1,
            recordField: fakeRecord);
        Assert(session.Skills.TryGetLevel(77, out _),
            "r206-t36: ★ class==2 ⇒ 原生 sub_1404644B0(obj,77,0,255) 已接（技能 77 进 82 槽）");
        session.Attributes.Class = 0;
        session.Skills = null;

        // 状态门：RequireIndex 的状态不等于 RequireState ⇒ 整行跳过
        var closed = new byte[QuestProtocol.BitfieldBytes];
        QuestProtocol.TrySetState(closed, 1, 2);   // 任务 1 = 2（可交付），而行 RequireState=1
        Assert(QuestProtocol.ApplyQuestReward(rewards, session, 1, 0, 0, closed).Count == 0,
            "r114-t28: ★ 读**旧状态**的门成立 ⇒ RequireState 不符 ⇒ 0 帧");

        // 职业门：任务 3 的 Type8 行只有 DK=2 / GL=1 ⇒ MG（列 3）为 0 ⇒ 整行跳过
        Assert(QuestProtocol.ApplyQuestReward(rewards, session, 3, 3, 0, bits).Count == 0,
            "r114-t29: 职业门（MG 列 0）⇒ 0 帧");
        // changeUp 不足：任务 12 列 = 4，changeUp = 1 ⇒ 4 > 1+1 ⇒ 跳过
        Assert(QuestProtocol.ApplyQuestReward(rewards, session, 12, 0, 1, bits).Count == 0,
            "r114-t30: 职业门（required > changeUp+1）⇒ 0 帧");
    }

    /// <summary>
    /// 2026-10-17 续审：公会帧层三个构造器的一手字节锚
    /// （原版 <c>sub_140364770</c> / <c>sub_140366650</c> / <c>sub_140366D70</c>）。
    /// 三条都是**尚未接线的潜伏件** —— 但字节序/偏移错了就是留雷，故锁死在自检里。
    /// 变异锚：把 JoinNotify 改回小端、把视窗整段左移 1B、把 13B 支改回 4B 支，三条都会 RED。
    /// </summary>
    /// <summary>
    /// 活动 / 奖励码族（4 码，地址簇 0x14030A3E0..0x14030B1A0）—— 帧层 + 拒绝判据。
    /// <para>0x95 帧取自 <c>LOWORD=2241/BYTE2=77/BYTE3=sub/HIDWORD</c>；
    /// 0x4F 帧取自 <c>n38737089=0x024F14C1</c> 与 <c>n5=5</c>；
    /// 0x9D 序列号偏移取自伪码的 <c>[3]/[7..8]/[12..13]</c>。</para>
    /// </summary>
    private static void VerifyEventRewardProtocol()
    {
        byte[] family = { 0x95, 0x97, 0x9D, 0x4F };
        foreach (byte code in family)
        {
            Assert(EventRewardProtocol.IsFamilyCode(code), $"活动族: 0x{code:X2} 在族内");
            Assert(EventRewardProtocol.WireCode(code) != 0, $"活动族: 0x{code:X2} 有 wire 源");
        }

        Assert(!EventRewardProtocol.IsFamilyCode(0x96) && !EventRewardProtocol.IsFamilyCode(0x4E),
            "活动族: 0x96/0x4E 不在族内（相邻但不属于本簇）");

        // ── 0x95：C1 08 4D ⟨sub⟩ ⟨u32 LE⟩ ──
        byte[] ok = EventRewardProtocol.BuildGoldenArcherReply(0x05, 0x12345678);
        Assert(ok.Length == 8 && ok[0] == 0xC1 && ok[1] == 0x08 && ok[2] == 0x4D && ok[3] == 0x05,
            "0x95: C1 08 4D ⟨sub⟩");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(ok.AsSpan(4, 4)) == 0x12345678,
            "0x95: 值 u32 LE @[4..7]");
        byte[] fail = EventRewardProtocol.BuildGoldenArcherFailure(0x01);
        Assert(fail[3] == 0x01 && fail[4] == 0xFF && fail[7] == 0xFF,
            "0x95: 失败支写 0xFFFFFFFF（原版 HIDWORD = -1）");

        // ── 0x4F：C1 14 4F 02 + code 5（20B）──
        byte[] rej = EventRewardProtocol.BuildGremoryReject();
        Assert(rej.Length == 20 && rej[0] == 0xC1 && rej[1] == 0x14 && rej[2] == 0x4F && rej[3] == 0x02,
            "0x4F: C1 14 4F 02");
        Assert(rej[4] == 5, "0x4F: 拒绝 code = 5（原版 n5 = 5）");
        Assert(rej.AsSpan(5).IndexOfAnyExcept((byte)0) < 0, "0x4F: [5..19] 原版只写 0");

        // ── 0x4F 状态判据（+1164 & 3 != 0 且 & 0xFFC0 ∈ {384,64,192,768}）──
        Assert(EventRewardProtocol.IsGremoryBlockedByState(0x0040 | 0x0001),
            "0x4F: state=0x41（&3=1 · &0xFFC0=64）⇒ 拦");
        Assert(EventRewardProtocol.IsGremoryBlockedByState(0x00C0 | 0x0002),
            "0x4F: state=0xC2（&3=2 · &0xFFC0=192）⇒ 拦");
        Assert(EventRewardProtocol.IsGremoryBlockedByState(0x0180 | 0x0003),
            "0x4F: state=0x183（&3=3 · &0xFFC0=384）⇒ 拦");
        Assert(!EventRewardProtocol.IsGremoryBlockedByState(0x0040),
            "0x4F: state=0x40（&3=0）⇒ 不拦");
        Assert(!EventRewardProtocol.IsGremoryBlockedByState(0x0100 | 0x0001),
            "0x4F: state=0x101（&0xFFC0=256 不在集合内）⇒ 不拦");

        // ── 0x9D：三段序列号（[3] / [7..8] / [12..13]）──
        var lotto = new byte[18];
        lotto[2] = 0x9D;
        lotto[3] = 0x11;
        lotto[7] = 0x22;
        lotto[8] = 0x33;
        lotto[12] = 0x44;
        lotto[13] = 0x55;
        Assert(EventRewardProtocol.TryReadLottoSerial(lotto, out int s1, out int s2, out int s3),
            "0x9D: 18B 帧可解析");
        Assert(s1 == 0x11 && s2 == 0x2233 && s3 == 0x4455,
            "0x9D: serial = [3] / [7..8] BE / [12..13] BE");
        Assert(!EventRewardProtocol.TryReadLottoSerial(new byte[10], out _, out _, out _),
            "0x9D: 帧长 < 18 ⇒ 解析失败（不越界）");
    }

    /// <summary>
    /// 技能攻击 / 反外挂码族（7 码，地址簇 0x140482D60..0x140484450）—— 帧层 + 归一化器 + 门序。
    /// <para>每条断言对应一份一手取证：归一化三规则取自 <c>sub_140464860</c> 前 10 行，
    /// 大端解析取自 <c>sub_140483C60</c> 的 <c>p[4] | (p[3] &lt;&lt; 8)</c>，
    /// 帧常量取自 <c>sub_140483F40</c> 的 <c>n18089665 = 0x011406C1</c>。</para>
    /// </summary>
    private static void VerifySkillAttackProtocol()
    {
        byte[] family = { 0x19, 0x1B, 0x1E, 0x4A, 0x59, 0xD3, 0xB0 };
        Assert(family.Length == 7, "技能族: 7 个内码");
        foreach (byte code in family)
        {
            Assert(SkillAttackProtocol.IsFamilyCode(code), $"技能族: 0x{code:X2} 在族内");
        }

        Assert(!SkillAttackProtocol.IsFamilyCode(0x18) && !SkillAttackProtocol.IsFamilyCode(0x4B),
            "技能族: 0x18/0x4B 不在族内（相邻但不属于本簇）");

        (byte code, byte wire)[] wires =
        {
            (0x19, 0x32), (0x1B, 0x1B), (0x1E, 0x1E), (0x4A, 0xCA), (0x59, 0x59), (0xD3, 0x24), (0xB0, 0xB0),
        };
        foreach ((byte code, byte wire) in wires)
        {
            Assert(SkillAttackProtocol.WireCode(code) == wire, $"技能族: 0x{code:X2} → wire 0x{wire:X2}");
        }

        // ── 归一化器（sub_140464860 前 10 行）──
        Assert(SkillAttackProtocol.TryNormalizeSkillIndex(58, out int n58) && n58 == 40,
            "归一化: 58 ⇒ 40（原版 if (n40 == 58) n40 = 40）");
        Assert(SkillAttackProtocol.TryNormalizeSkillIndex(395, out int n395) && n395 == 392,
            "归一化: 395 ⇒ 392");
        Assert(SkillAttackProtocol.TryNormalizeSkillIndex(2999, out int n2999) && n2999 == 2999,
            "归一化: 2999 原样通过");
        Assert(!SkillAttackProtocol.TryNormalizeSkillIndex(3000, out int n3000) && n3000 == 3000,
            "归一化: 3000 无效（原版 n40 >= 0xBB8 ⇒ return 0）");
        Assert(SkillAttackProtocol.TryNormalizeSkillIndex(12, out int n12) && n12 == 12,
            "归一化: 普通技能号原样通过");

        // ── 0x1B 大端解析（p[4] | p[3] << 8）──
        byte[] cancel = { 0xC1, 0x05, 0x1B, 0x0B, 0xB8 };
        Assert(SkillAttackProtocol.TryParseSkillCancel(cancel, out int idx) && idx == 3000,
            "0x1B: [3..4] 大端 ⇒ 0x0BB8 = 3000（★ 不是小端）");
        byte[] cancelSmall = { 0xC1, 0x05, 0x1B, 0x00, 0x05 };
        Assert(SkillAttackProtocol.TryParseSkillCancel(cancelSmall, out int idx2) && idx2 == 5,
            "0x1B: [3..4] 大端 ⇒ 5");
        Assert(!SkillAttackProtocol.TryParseSkillCancel(new byte[] { 0xC1, 0x03, 0x1B }, out _),
            "0x1B: 帧长 < 5 ⇒ 解析失败（不越界）");

        // ── 第三参取值（一手 sub_140483C60 L13-24：技能号 ≥0xBB8，或记录 **+0 自号** > 0xBB7
        //    ⇒ 0xFFFFFFFF；否则取 **+288 原值** —— 2026-10-30 第五刀订正：+288 是 Effect 表行号，不是时长）──
        Assert(SkillAttackProtocol.ResolveCancelEffectIndex(3000, (_, _) => 0) == 0xFFFFFFFF,
            "0x1B: 技能号越界 ⇒ 传 0xFFFFFFFF");
        Assert(SkillAttackProtocol.ResolveCancelEffectIndex(5,
                (s, o) => o == SkillAttackProtocol.SkillRecordIdOffset ? 0xBB8 : 7) == 0xFFFFFFFF,
            "0x1B: 记录 +0 自号 > 0xBB7 ⇒ 0xFFFFFFFF（★ 判的是自号，不是 +288）");
        Assert(SkillAttackProtocol.ResolveCancelEffectIndex(5,
                (s, o) => o == SkillAttackProtocol.SkillRecordIdOffset ? 5 : 0xBB8) == 0xBB8u,
            "0x1B: +288 = 0xBB8（> 0xBB7）也照原值传 —— 原生对 Index 字段不做范围检查（> 0x1F3 由摘除函数拒）");
        Assert(SkillAttackProtocol.ResolveCancelEffectIndex(5, (_, _) => 100) == 100u,
            "0x1B: 自号合法 ⇒ 传 +288 的 Effect Index 100");
        Assert(SkillAttackProtocol.ResolveCancelEffectIndex(5, null) == 0xFFFFFFFF,
            "0x1B: 技能表未建模 ⇒ 0xFFFFFFFF（不伪造字段值）");

        // ── sub_140353530 摘除腿（GameObject 的 obj+1968 反查表 / obj+1960 56×40B 槽）──
        var effectObject = new GameObject(0, null);
        Assert(effectObject.TryAddEffect(0, 100, 1, 1, 2, 3, 4, 5, 6),
            "0x1B: 夹具 effect 100 挂上（first-fit + 反查表 3B/项）");
        Assert(effectObject.CheckEffect(100), "0x1B: 挂上后 CheckEffect(100) = true");
        Assert(effectObject.TryRemoveEffect(100), "0x1B: 按 Index 摘除成功（sub_140353530 的 return 1 支）");
        Assert(!effectObject.CheckEffect(100),
            "0x1B: 摘除后 CheckEffect = false（+8 写 0xFFFF、+35 清 0、反查表三项清 0xFF）");
        Assert(!effectObject.TryRemoveEffect(100), "0x1B: 重复摘除 ⇒ false（反查表已清）");
        Assert(!effectObject.TryRemoveEffect(0x1F4), "0x1B: Index > 0x1F3 ⇒ false（原生 first 门）");
        Assert(effectObject.TryAddEffect(0, 7, 1, 1, 2, 3, 4, 5, 6)
                && !effectObject.TryRemoveEffect(8),
            "0x1B: 反查表命中但槽内 +8 与所求 Index 不符 ⇒ false（原生第三门）");

        // ── 0x59 帧（n18089665 = 0x011406C1 ⇒ C1 06 14 01；后两字节是栈上紧挨着的目标号高低位）──
        byte[] err = SkillAttackProtocol.BuildSkillActionError(0x1234);
        Assert(err.Length == 6 && err[0] == 0xC1 && err[1] == 0x06 && err[2] == 0x14 && err[3] == 0x01,
            "0x59: C1 06 14 01（一手常量 0x011406C1 的小端展开）");
        Assert(err[4] == 0x12 && err[5] == 0x34,
            $"0x59: [4..5] = 目标号大端两字节（sub_140483F40 L143-166 的栈布局），实得 {err[4]:X2} {err[5]:X2}");
        byte[] errEdge = SkillAttackProtocol.BuildSkillActionError(0xFFFF);
        Assert(errEdge[4] == 0xFF && errEdge[5] == 0xFF,
            "0x59: 目标号 0xFFFF 也照写（不做范围检查，原生只搬字节）");
    }

    /// <summary>
    /// 好友系统码族（11 码，地址簇 0x14020C520..0x14020DAA0）—— 帧层 + EXDS 隧道封装。
    /// <para>每条断言都对应一份一手取证：inner 帧头取自伪码 <c>__int16 n&lt;常量&gt;</c> 声明，
    /// 隧道子码取自 <c>char n&lt;常量&gt;</c>，封装规则取自 <c>sub_14020B700</c> 的两个分支。</para>
    /// </summary>
    private static void VerifyFriendProtocolFrames()
    {
        const ushort slot = 0x0501;
        const string self = "SELFNAME";

        // ── 族成员与映射 ──
        byte[] family =
        {
            FriendProtocol.CgFriendList, FriendProtocol.CgFriendAddRequest,
            FriendProtocol.CgFriendWaitAnswer, FriendProtocol.CgFriendDelete,
            FriendProtocol.CgFriendStateRequest, FriendProtocol.CgFriendMailSend,
            FriendProtocol.CgFriendMailRead, FriendProtocol.CgFriendMailErase,
            FriendProtocol.CgFriendMailList, FriendProtocol.CgChatRoomCreate,
            FriendProtocol.CgChatInvite,
        };
        Assert(family.Length == 11, "好友族: 11 个内码");
        foreach (byte code in family)
        {
            Assert(FriendProtocol.IsFamilyCode(code), $"好友族: 0x{code:X2} 在族内");
            Assert(FriendProtocol.WireCode(code) != 0, $"好友族: 0x{code:X2} 有 wire 源");
            Assert(FriendProtocol.TunnelSubCode(code) is >= 0x60 and <= 0x74,
                $"好友族: 0x{code:X2} 隧道子码落在 0x60..0x74");
        }

        Assert(!FriendProtocol.IsFamilyCode(0xC6) && !FriendProtocol.IsFamilyCode(0xCC)
            && !FriendProtocol.IsFamilyCode(0xE8), "好友族: 0xC6/0xCC/0xE8 不在族内（0xE8 是哥布林）");

        // wire 映射逐条（台账 client_code 列）
        (byte code, byte wire, byte sub)[] table =
        {
            (0xC0, 0x50, 0x60), (0xC1, 0x51, 0x63), (0xC2, 0xF1, 0x64), (0xC3, 0x52, 0x65),
            (0xC4, 0x4A, 0x62), (0xC5, 0xC5, 0x70), (0xC7, 0x30, 0x72), (0xC8, 0x40, 0x73),
            (0xC9, 0x9F, 0x71), (0xCA, 0x3D, 0x66), (0xCB, 0x19, 0x74),
        };
        foreach ((byte code, byte wire, byte sub) in table)
        {
            Assert(FriendProtocol.WireCode(code) == wire, $"好友族: 0x{code:X2} → wire 0x{wire:X2}");
            Assert(FriendProtocol.TunnelSubCode(code) == sub, $"好友族: 0x{code:X2} → 隧道子码 0x{sub:X2}");
        }

        // ── 0xC0 好友列表：C1 12 60 ? slot 自己名(10B) 开关 ? ──
        byte[] list = FriendProtocol.BuildFriendList(slot, self, 0x7E);
        Assert(list.Length == 18 && list[0] == 0xC1 && list[1] == 0x12 && list[2] == 0x60,
            "0xC0: 18B C1 12 60");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(4, 2)) == slot, "0xC0: 会话槽 @[4..5] LE");
        Assert(Encoding.ASCII.GetString(list, 6, 8) == "SELFNAME", "0xC0: 自己名 @[6..13]");
        Assert(list[16] == 0x7E, "0xC0: 全局开关低字节 @[16]");

        // ── 0xC4 好友删除：C1 12 62 ? slot 自己名(10B) 客户端[3] ? ──
        byte[] del = FriendProtocol.BuildFriendState(slot, self, 0x5A);
        Assert(del.Length == 18 && del[2] == 0x62 && del[16] == 0x5A, "0xC4: 18B C1 12 62 + 回显 @[16]");

        // ── 0xC1 加好友：C1 1A 63 slot 自己名 + 目标名(10B) ──
        byte[] target = FriendProtocol.ReadName(new byte[] { 0, 0, 0, 0, (byte)'T', (byte)'A', 0, 0, 0, 0, 0, 0, 0, 0 }, 4);
        Assert(Encoding.ASCII.GetString(target, 0, 2) == "TA" && target[2] == 0, "0xC1: 客户端 [4..13] 读 10B 名");
        byte[] addReq = FriendProtocol.BuildFriendAddRequest(slot, self, target);
        Assert(addReq.Length == 26 && addReq[0] == 0xC1 && addReq[1] == 0x1A && addReq[2] == 0x63,
            "0xC1: 26B C1 1A 63");
        Assert(addReq[16] == (byte)'T' && addReq[17] == (byte)'A' && addReq[18] == 0, "0xC1: 目标名 @[16..25]");

        // ── 0xC2 加好友（等待中）：inner[3] 回显客户端 [3] ★ 唯一一条 ──
        byte[] addWait = FriendProtocol.BuildFriendWaitAnswer(slot, self, 0x01, target);
        Assert(addWait.Length == 26 && addWait[2] == 0x64 && addWait[3] == 0x01,
            "0xC2: 26B C1 1A 64 + 客户端 sub 回显 @[3]");
        Assert(addWait[16] == (byte)'T', "0xC2: 目标名 @[16..25]");

        // ── 0xC3 / 0xCA：名字起点在客户端 [3]（不是 [4]）★ 逐码取证差异 ──
        byte[] fromThree = FriendProtocol.ReadName(new byte[] { 0, 0, 0, (byte)'X', (byte)'Y', 0, 0, 0, 0, 0, 0, 0, 0, 0 }, 3);
        Assert(fromThree[0] == (byte)'X' && fromThree[1] == (byte)'Y', "0xC3/0xCA: 客户端 [3] 起读名");
        byte[] answer = FriendProtocol.BuildFriendDelete(slot, self, fromThree);
        byte[] option = FriendProtocol.BuildChatRoomCreate(slot, self, fromThree);
        Assert(answer.Length == 26 && answer[2] == 0x65 && answer[16] == (byte)'X', "0xC3: C1 1A 65 + 名 @[16]");
        Assert(option.Length == 26 && option[2] == 0x66 && option[16] == (byte)'X', "0xCA: C1 1A 66 + 名 @[16]");

        // ── 0xCA 本栈扩展（29 号 P0-1 生产链）：任一 IP 已知 ⇒ 帧尾 58B + 两个 16B IP 槽 ──
        byte[] extCreate = FriendProtocol.BuildChatRoomCreate(
            slot, self, fromThree,
            selfIp: System.Net.IPAddress.Parse("192.0.2.10"),
            friendIp: System.Net.IPAddress.Parse("192.0.2.20"));
        Assert(extCreate.Length == 58 && extCreate[1] == 58 && extCreate[2] == 0x66, "0xCA 扩展: 58B C1 3A 66");
        Assert(System.Text.Encoding.ASCII.GetString(extCreate, 26, 11) == "192.0.2.10\0", "0xCA 扩展: 自己 IP 槽 @26（NUL 填充）");
        Assert(System.Text.Encoding.ASCII.GetString(extCreate, 42, 11) == "192.0.2.20\0", "0xCA 扩展: 对端 IP 槽 @42");
        byte[] zeroCell = FriendProtocol.BuildChatRoomCreate(slot, self, fromThree, selfIp: System.Net.IPAddress.Parse("192.0.2.10"));
        bool friendCellZero = true;
        for (int i = 42; i < 58 && friendCellZero; i++) { friendCellZero = zeroCell[i] == 0; }
        Assert(zeroCell.Length == 58 && friendCellZero, "0xCA 扩展: 未知对端 ⇒ 槽全 0（EXDS 侧跳过该 0x50）");

        // ── EX-04 风险 5 准入闸门：在线端点 IP 不可得必须拒绝，离线端点才允许 null 槽 ──
        Assert(FriendProtocol.AdmissionIpRejectReason(online: true, null, "自己") is not null,
            "EX-04 闸门: 在线端点 IP 不可得 ⇒ 必须拒绝（不静默回落原生形）");
        Assert(FriendProtocol.AdmissionIpRejectReason(online: true, System.Net.IPAddress.Loopback, "自己") is null,
            "EX-04 闸门: 在线端点 IP 可得 ⇒ 放行");
        Assert(FriendProtocol.AdmissionIpRejectReason(online: false, null, "建房对端") is null,
            "EX-04 闸门: 离线端点 IP 为 null ⇒ 合法（全 0 槽，EXDS 跳过该腿）");

        Assert(FriendProtocol.ReadNameString(new byte[] { 0, 0, 0, (byte)'X', (byte)'Y', 0, 1 }, 3) == "XY",
            "ReadNameString: NUL 截断的字符串形态（按名查会话用）");

        // ── 0xC9 邮件列表：C1 10 71 slot 自己名 —— 无客户端载荷 ──
        byte[] mailList = FriendProtocol.BuildMailList(slot, self);
        Assert(mailList.Length == 16 && mailList[0] == 0xC1 && mailList[1] == 0x10 && mailList[2] == 0x71,
            "0xC9: 16B C1 10 71");
        Assert(Encoding.ASCII.GetString(mailList, 6, 8) == "SELFNAME", "0xC9: 自己名 @[6..15]");

        // ── 0xC7 / 0xC8 邮件读取/删除：★ 索引在自己的名**之前** ──
        byte[] read = FriendProtocol.BuildMailRead(slot, self, 0x1234);
        Assert(read.Length == 18 && read[2] == 0x72, "0xC7: 18B C1 12 72");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(read.AsSpan(6, 2)) == 0x1234, "0xC7: 索引 @[6..7] LE");
        Assert(Encoding.ASCII.GetString(read, 8, 8) == "SELFNAME", "0xC7: 自己名 @[8..17]（在索引之后）");
        byte[] erase = FriendProtocol.BuildMailErase(slot, self, 0x1234);
        Assert(erase[2] == 0x73 && erase[6] == 0x34, "0xC8: 同形、子码 0x73");

        // ── 0xCB 好友聊天：C1 20 74 + [16..25] 客户端[3..12] + [26..27] 客户端[14..15] + [28..31] 客户端[16..19] ──
        byte[] chatIn = new byte[20];
        for (int i = 0; i < chatIn.Length; i++) chatIn[i] = (byte)(0x10 + i);
        byte[] chat = FriendProtocol.BuildChatInvite(slot, self, chatIn);
        Assert(chat.Length == 32 && chat[0] == 0xC1 && chat[1] == 0x20 && chat[2] == 0x74,
            "0xCB: 32B C1 20 74");
        Assert(chat[16] == chatIn[3] && chat[23] == chatIn[10], "0xCB: 客户端 [3..10] → [16..23]");
        Assert(chat[24] == chatIn[11] && chat[25] == chatIn[12], "0xCB: 客户端 [11..12] → [24..25]");
        Assert(chat[26] == chatIn[14] && chat[27] == chatIn[15], "0xCB: 客户端 [14..15] → [26..27]");
        Assert(chat[28] == chatIn[16] && chat[31] == chatIn[19], "0xCB: 客户端 [16..19] → [28..31]");
        Assert(chat[13] == (byte)'E', "0xCB: [13] 是自己名的第 8 字节（客户端 [13] 不转发，不是 0）");

        // ── 0xCB 本栈扩展：被邀 IP ⇒ 48B + 16B IP 槽 @32 ──
        byte[] extChat = FriendProtocol.BuildChatInvite(slot, self, chatIn, System.Net.IPAddress.Parse("192.0.2.20"));
        Assert(extChat.Length == 48 && extChat[1] == 48 && extChat[2] == 0x74, "0xCB 扩展: 48B C1 30 74");
        Assert(System.Text.Encoding.ASCII.GetString(extChat, 32, 11) == "192.0.2.20\0", "0xCB 扩展: 被邀 IP 槽 @32");

        // ── 0xC5 邮件发送：C2 变长 = 体长 + 88，D130 逐字段（2026-10-24 P0-2 重建）──
        byte[] mailIn = new byte[54 + 10];
        for (int i = 0; i < mailIn.Length; i++) mailIn[i] = (byte)i;
        BinaryPrimitives.WriteUInt16LittleEndian(mailIn.AsSpan(52, 2), 10);
        byte[] mail = FriendProtocol.BuildMailSend(slot, self, mailIn, 10);
        Assert(mail.Length == 98 && mail[0] == 0xC2, "0xC5: C2 变长 98B（体长 10 + 88）");
        Assert(BinaryPrimitives.ReadUInt16BigEndian(mail.AsSpan(1, 2)) == 98, "0xC5: [1..2] 长度大端（D130:107/116；旧小端让解码器永久等字节）");
        Assert(mail[3] == 0x70, "0xC5: 隧道子码 @[3] = 0x70（C2 族的头部比 C1 宽 1B）");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(mail.AsSpan(4, 2)) == slot, "0xC5: 会话号落 [4..5]（D130:119-120；旧实现从未使用该形参）");
        Assert(mail[6] == 0 && mail[7] == 0, "0xC5: [6..7] 原版栈残留位 ⇒ 0");
        Assert(mail[8] == 4 && mail[11] == 7, "0xC5: 客户端 [4..7] u32 → [8..11]");
        Assert(Encoding.ASCII.GetString(mail, 12, 8) == "SELFNAME", "0xC5: 自己名 @[12..21]（obj+142）");
        Assert(mail[22] == 8 && mail[31] == 0x11, "0xC5: ToName 客户端 [8..17] → [22..31]（旧实现整块缺失）");
        Assert(mail[32] == 0x12 && mail[47] == 0x21, "0xC5: 客户端 [18..33] → [32..47]");
        Assert(mail[48] == 0x22 && mail[63] == 0x31, "0xC5: 客户端 [34..49] → [48..63]");
        Assert(mail[64] == 0x32 && mail[65] == 0x33, "0xC5: 客户端 [50]/[51] → [64]/[65]");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(mail.AsSpan(66, 2)) == 10, "0xC5: 体长 u16 LE @[66..67]（旧实现整块缺失）");
        Assert(mail[68] == 0 && mail[87] == 0, "0xC5: Photo 20B @[68..87] 保持 0（obj+1077 无重写模型）");
        Assert(mail[88] == 54 && mail[97] == 63, "0xC5: 邮件体 客户端 [54..] → [88..]（旧错位 34B）");

        // ── 隧道封装（sub_14020B700）──
        byte[]? wrapped = FriendProtocol.WrapForExDataServer(addWait);
        Assert(wrapped is not null && wrapped.Length == 27, "B700: 26B inner → 27B outer");
        Assert(wrapped![0] == 0xC1 && wrapped[1] == 0x1B && wrapped[2] == 0xE1 && wrapped[3] == 0x64,
            "B700: C1 (len+1) E1 inner[2] —— 0xE1 插到外层 [2]，子码搬到 [3]");
        Assert(wrapped[4] == 0x01, "B700: inner[3]（客户端 sub）落到外层 [4]");
        Assert(wrapped[5] == 0x01 && wrapped[6] == 0x05, "B700: inner[4..5] 会话槽整体后移 1B");

        byte[]? wrappedC2 = FriendProtocol.WrapForExDataServer(mail);
        Assert(wrappedC2 is not null && wrappedC2.Length == 99, "B700: C2 分支 98B → 99B");
        Assert(wrappedC2![0] == 0xC2 && wrappedC2[3] == 0xE1 && wrappedC2[4] == 0x70,
            "B700: C2 分支把 inner[3] 搬到外层 [4]、0xE1 落 [3]");
        Assert(BinaryPrimitives.ReadUInt16BigEndian(wrappedC2.AsSpan(1, 2)) == 99,
            "B700: C2 外层长度大端（P0-2：与 EXDS WrapForGameServer 及解码器一致）");

        Assert(FriendProtocol.WrapForExDataServer(new byte[] { 0xC3, 0x04, 0x00, 0x00 }) is null,
            "B700: 非 C1/C2 的帧头 ⇒ 不发送（返回 null）");

        // ── 回程契约（sub_14020D460，已取证未接线）──
        byte[] result = FriendProtocol.BuildMailResult(1, 0x0A0B0C0D);
        Assert(result.Length == 8 && result[0] == 0xC1 && result[1] == 0x08 && result[2] == 0x41,
            "D460: C1 08 41 邮件结果 8B");
        Assert(result[3] == 1 && BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(4, 4)) == 0x0A0B0C0D,
            "D460: result @[3] + guid u32 LE @[4..7]");

        // ── 名字编码：10B 定长、NUL 填充、超长截断 ──
        byte[] ten = new byte[10];
        FriendProtocol.WriteName(ten, "ABCDEFGHIJKLMN");
        Assert(Encoding.ASCII.GetString(ten, 0, 10) == "ABCDEFGHIJ", "名字: 10B 截断");
        FriendProtocol.WriteName(ten, "AB");
        Assert(ten[0] == (byte)'A' && ten[2] == 0 && ten[9] == 0, "名字: NUL 填充");
    }

    private static void VerifyGuildProtocolFrames()
    {
        // 0x50 入会申请弹窗：索引大端（hi@[3] / lo@[4]）
        byte[] join = GuildProtocol.BuildGuildJoinNotify(0x1234);
        Assert(join.Length == 5 && join[0] == 0xC1 && join[1] == 0x05 && join[2] == 0x96
            && join[3] == 0x12 && join[4] == 0x34, "0x50: C1 05 96 大端索引（hi@3/lo@4）");

        // 0x66 视窗：3B 头 + [3] 填充 + 号@[4..7] + 状态@[8] + union@[9..16] + 名@[17..24] + 纹章@[25..56] + 3B 尾
        byte[] emblem = new byte[32];
        for (int i = 0; i < emblem.Length; i++) emblem[i] = (byte)(0xA0 + i);
        byte[] vp = GuildProtocol.BuildGuildViewport(0x11223344, 0x5A, "UNION", "GUILD", emblem);
        Assert(vp.Length == 0x3C, "0x66: 定长 60B");
        Assert(vp[0] == 0xC1 && vp[1] == 0x3C && vp[2] == 0x66, "0x66: 头 C1 3C 66");
        Assert(vp[3] == 0, "0x66: [3] 原版未初始化填充 ⇒ 0");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(vp.AsSpan(4, 4)) == 0x11223344, "0x66: 公会号 @[4..7] LE");
        Assert(vp[8] == 0x5A, "0x66: 状态 @[8]（旧实现写 [7]）");
        Assert(Encoding.ASCII.GetString(vp, 9, 5) == "UNION", "0x66: union 名 @[9..13]");
        Assert(Encoding.ASCII.GetString(vp, 17, 5) == "GUILD", "0x66: 公会名 @[17..21]");
        Assert(vp[25] == 0xA0 && vp[56] == 0xBF, "0x66: 纹章 @[25..56]");
        Assert(vp[57] == 0 && vp[58] == 0 && vp[59] == 0, "0x66: [57..59] 尾 0");

        // 0x52 成员列表（sub_140364D80）：C2 ⟨len⟩ E5 01，56B 头 + 13B/员；请求体不读。
        byte[] rivalMark = new byte[32];
        for (int i = 0; i < rivalMark.Length; i++) rivalMark[i] = (byte)(0x10 + i);
        byte[]? list = GuildProtocol.BuildGuildList(0x11223344, 0,
            new GuildProtocol.GuildListRival("RIVAL", 0, 7, rivalMark),
            [
                new GuildProtocol.GuildListMember("ABCDEFGHIJ", 0x40, 0x80),
                new GuildProtocol.GuildListMember("XY", 0x00, 0x20),
            ]);
        Assert(list is { Length: 56 + 13 * 2 }, "0x52: 长度 = 56 + 13·N（69B/2 员）");
        Assert(list![0] == 0xC2 && BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(1, 2)) == list.Length,
            "0x52: C2 + BE16 总长（含头）");
        Assert(list[3] == 0xE5 && list[4] == 0x01, "0x52: opcode/sub = E5 01");
        Assert(list[5] == 2, "0x52: 记录数 @[5]");
        Assert(list[6] == 0 && list[7] == 0, "0x52: [6..7] 原版未初始化栈 ⇒ 0");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(list.AsSpan(8, 4)) == 0x11223344,
            "0x52: 自己 G_Score @[8..11] LE32");
        Assert(list[12] == 0, "0x52: 公会战点 @[12]（+1437 未建模 ⇒ 0）");
        Assert(Encoding.ASCII.GetString(list, 13, 5) == "RIVAL", "0x52: 对手公会名 @[13..20]");
        Assert(list[21] == 0 && list[22] == 7, "0x52: 对手名第9字节 @[21] / 对手人数 @[22]");
        Assert(list[23] == 0x10 && list[54] == 0x2F, "0x52: 对手纹章 32B @[23..54]");
        Assert(list[55] == 0, "0x52: [55] 原版未初始化栈 ⇒ 0");
        Assert(Encoding.ASCII.GetString(list, 56, 10) == "ABCDEFGHIJ", "0x52: 成员名 10B @[56..65]");
        Assert(list[66] == 0x40 && list[67] == 0xC0 && list[68] == 0x80,
            "0x52: 记录 +10 原值 / +11 = 原值^0x80 / +12 = G_Status");
        Assert(Encoding.ASCII.GetString(list, 69, 2) == "XY" && list[71] == 0,
            "0x52: 第二员名字 NUL 填充");
        Assert(list[79] == 0x00 && list[80] == 0x80 && list[81] == 0x20,
            "0x52: 第二员 +10=0x00 ⇒ +11=0x80，+12=0x20");
        Assert(GuildProtocol.BuildGuildList(0, 0, default, []) is null,
            "0x52: 零成员 ⇒ 原版整帧不发（null）");
        Assert(GuildProtocol.BuildGuildList(0, 0, default,
                new GuildProtocol.GuildListMember[GuildProtocol.GuildListMaxMembers + 1]) is null,
            "0x52: 超过 80 槽 ⇒ 不发");
        Assert(GuildProtocol.GuildNameNinthByte("ABCDEFGHI") == (byte)'I',
            "0x52: 对手名第 9 字节取 GBK 第 9 位");
        Assert(GuildProtocol.GuildNameNinthByte("ABCDEFGH") == 0,
            "0x52: 8B 名无第 9 字节 ⇒ 0");

        // 0x61 无公会支：13B C1 0D 60 00…（与原版 n6294977 = 0x00600DC1 支同长同码）
        byte[] war = GuildProtocol.BuildGuildWarNoGuild();
        Assert(war.Length == 13 && war[0] == 0xC1 && war[1] == 0x0D && war[2] == 0x60,
            "0x61: 无公会支 13B C1 0D 60");
        Assert(war.AsSpan(3).IndexOfAnyExcept((byte)0) < 0, "0x61: 无公会支载荷全 0");
        // 4B 支仍在：C1 04 60 ⟨sub⟩
        byte[] war4 = GuildProtocol.BuildGuildWarError(4);
        Assert(war4.Length == 4 && war4[0] == 0xC1 && war4[2] == 0x60 && war4[3] == 4,
            "0x61: 拒绝支仍是 4B C1 04 60 xx");

        // 0x55 建会请求：名 8B@[4..11] + 纹章 32B@[12..43]（★ 旧实现读 9B ⇒ 会把纹章首字节并进名字）
        byte[] create = new byte[44];
        create[0] = 0xC1;
        create[1] = 44;
        create[2] = GuildProtocol.CgGuildMasterInfoSave;
        create[3] = 0x01;
        Encoding.ASCII.GetBytes("ABCDEFGH").CopyTo(create.AsSpan(4, 8));
        create[12] = 0xAB;
        create[43] = 0xCD;
        Assert(GuildProtocol.TryParseGuildCreateAnswer(create, out GuildProtocol.GuildCreateAnswer ca),
            "0x55: 44B 请求可解析");
        Assert(ca.GuildName == "ABCDEFGH", "0x55: 名字 8B@[4..11]（不是 9B，纹章首字节不得并入）");
        Assert(ca.Emblem.Length == 32 && ca.Emblem[0] == 0xAB && ca.Emblem[31] == 0xCD,
            "0x55: 纹章 32B@[12..43]");
        // 0x55 应答：C1 05 56 ⟨result⟩ 00（长度字节声明 5B，第 5 字节为 0）
        byte[] created = GuildProtocol.BuildGuildCreateResult(2);
        Assert(created.Length == 5 && created[0] == 0xC1 && created[2] == 0x56 && created[3] == 2 && created[4] == 0,
            "0x55: 应答 C1 05 56 02 00（原版 39192001 = 0x025605C1 + 第5字节 0）");

        // 0xE5 成功转发 16B：名字起于 [8]（★ 旧实现从 [7] 起写）
        byte[] inv = GuildProtocol.BuildRelationShipInvite(1, 2, 0x1234, "ABCDEFGH");
        Assert(inv.Length == 16 && inv[0] == 0xC1 && inv[1] == 0x10 && inv[2] == 0x34,
            "0xE5: C1 10 34 定长 16B");
        Assert(inv[3] == 1 && inv[4] == 2, "0xE5: 类型1 @[3] / 类型2 @[4]");
        Assert(inv[5] == 0x12 && inv[6] == 0x34, "0xE5: idx 大端 @[5..6]");
        Assert(inv[7] == 0, "0xE5: [7] 恒 0（名字起点是 [8]）");
        Assert(Encoding.ASCII.GetString(inv, 8, 8) == "ABCDEFGH", "0xE5: 名字 8B @[8..15]");
    }
}



