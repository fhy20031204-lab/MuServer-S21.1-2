namespace MuServer.GameServer;

/// <summary>
/// ★ 任务目标推进钩子面（G2 缺口，`_功能面对照/05a-任务系统.md` §G2）——
/// 原版老任务链在<b>世界事件</b>（怪物死亡 / 死亡掉落）上推进 <c>progress[Number][1]</c> 计数的两个入口
/// 及其伴生帧构造器。此前本仓只有「接受时初始化」（<see cref="QuestProtocol.InitQuestProgress"/>）与
/// 「判定时读」（<see cref="QuestProtocol.CheckQuestRequirement"/> 的 Type 4 支），<b>没有任何写者</b>
/// ⇒ 除扣钱类（Type 2）外永远达不到阈值。本文件补上写者侧。
///
/// <para><b>取证来源（一手 IDA 伪码全文，ida_pseudo/GameServer_pseudo/shard_016.json）</b>：</para>
/// <list type="bullet">
/// <item><b>击杀推进</b> <c>sub_14042A520</c>（= MuEmu-S13 <c>CQuest/QuestObjective</c> 的
///   <c>MonsterKill</c> 对位，S13 <c>ObjectManager.cpp:5786 gQuestObjective.MonsterKill(lpTarget)</c>）：
///   扫描 124 B 需求表 → 状态门/职业门/<c>Type==4</c>/<c>Index==怪物类</c>/<c>sess+1900==RequireIndex</c>
///   → <c>Quantity &gt; 当前计数</c> 的第一行 ⇒ <c>++progress[Number][1]</c> →
///   发 <c>"%s %d/%d"</c> 进度消息（<c>sub_1403EB490</c>）→ 发 26 B 击杀计数帧（<c>sub_140431130</c>）。</item>
/// <item><b>调用点</b>：怪物死亡结算 <c>sub_140409170</c>（50,324 B）在 Lua 钩
///   <c>"BridgeFunction_OnMonsterDie"</c> 之后立刻 <c>sub_14042A520(v52, p_n0x658F)</c>
///   （<c>p_n0x658F</c> = 怪物对象；击杀者由 <c>sub_1403C5880(monster)</c> 在函数内解析）。</item>
/// <item><b>任务物品掉落</b> <c>sub_140429F50</c>（= S13 <c>Monster.cpp:153 gQuestObjective.MonsterItemDrop</c>）：
///   扫描 124 B 表 → 状态门/职业门/<c>Type==1</c> → 怪物等级/类门（<c>[9]==-1</c> 时按 <c>[10]==怪物类</c>，
///   否则按 <c>[9] &lt;= 怪物等级 &lt;= [10]</c>）→ <c>ItemDropRate &lt;= rand()%10000</c> 则跳过 →
///   持有量已足（<c>Quantity &lt;= have</c>）则跳过 → 30 s 节流（<c>sess+1912/1916</c>）→
///   <c>sub_14034CF90(..., 22)</c> 生成地面掉落并写节流字段。</item>
/// <item><b>调用点</b>：怪物死亡掉落链 <c>sub_1403C1540</c>（shard_015）内
///   <c>!sub_140429F50(...) &amp;&amp; !sub_140389F20(...)</c> ⇒ <b>任务掉落命中（返回 1）会短路常规掉落</b>。</item>
/// <item><b>26 B 帧</b> <c>sub_140431130</c>：<c>C1 1A F6 1C</c>（dword <c>0x1CF61AC1</c>，<c>[1]=0x1A=26</c>）
///   + <c>[4]</c> = <c>sess+1900</c> 低字节 + <c>[5]</c> = 有效条目数 + 5×(word 怪物类 + byte 计数)
///   落在 <c>[6..8] [10..12] [14..16] [18..20] [22..24]</c>（每 4 B 一条，<b>[9]/[13]/[17]/[21]/[25] 是栈洞</b>，
///   原版为脏栈字节，本仓补 0 并登记 —— 同 0xA3 帧 <c>[7]</c> 的先例）；
///   发送门 = <c>(int)(sess+1900) &lt; 5</c>（伪码 <c>n5 = a2[475]; if ((int)n5 &gt;= 5) return</c>）。</item>
/// <item><b>DS 装载对侧</b> <c>sub_1404230C0</c>（<c>CQuest::DGQuestKillCountRecv</c>）：
///   写 <c>sess+1896=1</c> · <c>sess+1900=QuestIndex</c> · <c>sess+1904</c> 指向的 <b>40 B = 5×(类,计数)</b>。</item>
/// </list>
///
/// <para><b>已知偏差（全部登记，不得当作已验收）</b>：</para>
/// <list type="bullet">
/// <item><b>① 组队路径未建模</b>：原版 <c>PartyNumber(sess+692)</c> 有效（<b>无符号</b>比较
///   <c>&lt;= 0x658F</c>；单人为 <c>-1</c> ⇒ 无符号大于上界 ⇒ 走单人支）时改走
///   <c>sub_14042A770</c>（击杀·5 队员枚举 <c>sub_1404E6960</c> + 同图 + 距离 <c>sub_1404A8AD0 &lt; 10</c> +
///   <c>PartyMode([14])==0</c> 时只推第一名）/ <c>sub_14042A230</c>（掉落·同款队员循环）。
///   本仓由宿主按 party 槽序驱动击杀任务支；任务物品掉落队伍支仍计数并跳过。</item>
/// <item><b>② 计数生产写口</b>：<see cref="QuestProgressTable.TryAdvanceCount"/> 再核 quest ID / 怪物类双门后，
///   执行原版 <c>++*(DWORD*)(v14 + 8*Number + 4)</c>（不动 <c>[0]</c>、不动 <c>sess+1900</c>）。</item>
/// <item><b>③ 槽宽保真</b>：原版 <c>sess+1904</c> 数组是 <b>5 条 × 8 B = 40 B</b>
///   （<c>sub_1404230C0</c> 写满 10 个 dword、<c>sub_140431130</c> 读 5 条），而本仓
///   <see cref="QuestProgressTable.Capacity"/> = 5（与 DS 存档五组对齐；S21 当前目标数据只使用 Number 0..2）。</item>
/// <item><b>④ <c>*</c> 列语义冲突（掉落门的数据保真阻塞）</b>：掉落门必须消费
///   <c>DropMinLevel[9]/DropMaxLevel[10]/ItemDropRate[11]</c> 三列，而
///   <see cref="QuestObjectiveTable"/> 把文件里的 <c>*</c> 解析为 <b>0</b>（其偏差 ①，「该三列不得消费」）。
///   ★ 一手反证：S13 <c>MemScript.cpp:185-190</c> 对 <c>*</c> 显式特例 <b><c>m_number = -1</c></b>
///   （台账 `_三季逐函数对比/02-逐函数对比台账.md` 行 353）—— 而 <c>[9]==-1</c> 正是
///   「按怪物类匹配」支的钥匙（<c>sub_140429F50</c>）。⇒ 本钩子按原版消费三列，同时把
///   「表里存在 <c>*</c>（StarCount&gt;0）且该行三列出现 0」计为 <see cref="ItemDropStarColumnRisk"/>；
///   根治 = 协调者把 Parse 的 <c>*</c> 落 <b>-1</b>（一行改动，文件本轮只读）。</item>
/// <item><b>⑤ 进度消息与地面掉落生成未落地</b>：消息通道 <c>sub_1403EB490(&amp;off_14433FE70, ...)</c>
///   （聊天/通知发送器）与掉落生成 <c>sub_14034CF90(..., 22)</c>（21 参地图物品生成）本仓均未建模
///   ⇒ 消息以 <see cref="QuestKillAdvanceResult.Notice"/> 描述符返回（计数 <see cref="KillNoticeDeferred"/>），
///   掉落以 <see cref="QuestItemDropRequest"/> 描述符返回（计数 <see cref="ItemDropSpawnDeferred"/>），
///   由接线方决定投递。</item>
/// <item><b>⑥ 攻击者解析归调用方</b>：原版在钩子内部用 <c>sub_1403C5880(monster)</c> 把怪物解析成
///   击杀者会话（18 处调用的通用解析器，语义未逐字取证）⇒ 本钩子把击杀者当<b>入参</b>，
///   接线点必须传「原版语义下的击杀者」（死亡结算里的最后攻击者/归属者）。</item>
/// <item><b>⑦ 副本任务管理器不在本面</b>：原版 <c>sub_14042A520</c> 第一步先调
///   <c>sub_140427320</c>（<c>CQuestInstanceManager::MonsterKill</c>，副本/引导任务系统，属 G4+ 缺口）
///   ⇒ 本仓计 <see cref="KillInstanceManagerDeferred"/> 并跳过。</item>
/// <item><b>⑧ 阈值达成无独立动作</b>：原版击杀推进<b>不做</b>「达阈值即完成」—— 完成发生在客户端下一次
///   0xA2（<c>HandleQuestState</c> 的需求满足支）。本仓同形：达阈值只计数
///   （<see cref="KillThresholdReached"/>），不写位图。</item>
/// </list>
///
/// <para><b>非计数型目标（等级/到图/NPC 对话/拾取）的取证结论</b>：S21 老任务链的 124 B 表
/// <c>Type</c> 实测只有 <c>0/1/2/4</c> 四支（<see cref="QuestProtocol.CheckQuestRequirement"/>）——
/// <b>等级</b>是接任务时的门（<c>sub_1404222B0</c> 的 RequireMin/MaxLevel），<b>物品持有</b>在判定时
/// 现算（<c>sub_14038FE90</c>），<b>NPC 对话</b>驱动 0xA2 客户端写状态，<b>到图</b>不是老链目标
/// （属 MUQuest/QuestGuide/QuestWorld 模块 = 05a 的 G4/G5 缺口）。⇒ 这四类通知在本文件只有
/// 计数桩（<see cref="NotifyLevelUp"/> 等），<b>不臆造推进逻辑</b>。</para>
/// </summary>
internal static class QuestObjectiveHooks
{
    // ------------------------------------------------------------------
    //  观察面计数器（「数字要数不要记」，CombatPipeline 同款）
    // ------------------------------------------------------------------

    /// <summary><see cref="MonsterKill"/> 调用数。</summary>
    public static int MonsterKillCalls { get; private set; }

    /// <summary>击杀钩子里被跳过的 <c>CQuestInstanceManager::MonsterKill</c>（偏差 ⑦）。</summary>
    public static int KillInstanceManagerDeferred { get; private set; }

    /// <summary>击杀钩子扫描过的 124 B 需求表行数。</summary>
    public static int KillRowsScanned { get; private set; }

    /// <summary>击杀钩子命中「可推进行」（全门通过且 Quantity &gt; 当前计数）的次数。</summary>
    public static int KillRowMatched { get; private set; }

    /// <summary>真正 <c>++progress[Number][1]</c> 的次数（= 原版写点数）。</summary>
    public static int KillIncremented { get; private set; }

    /// <summary>增量被进度表拒写（Number 越界等）的次数。</summary>
    public static int KillIncrementRejected { get; private set; }

    /// <summary>推进后计数 ≥ Quantity 的次数（偏差 ⑧：原版此处无动作，完成走 0xA2）。</summary>
    public static int KillThresholdReached { get; private set; }

    /// <summary>进度消息 <c>"%s %d/%d"</c> 被描述符化而未投递的次数（偏差 ⑤）。</summary>
    public static int KillNoticeDeferred { get; private set; }

    /// <summary>26 B 击杀计数帧（<c>sub_140431130</c>）构造次数。</summary>
    public static int KillCountFramesBuilt { get; private set; }

    /// <summary><see cref="TryQuestItemDrop"/> 调用数。</summary>
    public static int ItemDropCalls { get; private set; }

    /// <summary>掉落钩子走了组队支但无 party 模型 ⇒ 空转（原版 <c>sub_14042A230</c>）。</summary>
    public static int ItemDropPartyPathDeferred { get; private set; }

    /// <summary>掉落钩子扫描过的 124 B 需求表行数。</summary>
    public static int ItemDropRowsScanned { get; private set; }

    /// <summary>掉落门被 <c>ItemDropRate &lt;= rand%10000</c> 拒掉的次数。</summary>
    public static int ItemDropRateRejected { get; private set; }

    /// <summary>掉落门因「持有量已足」跳过的次数。</summary>
    public static int ItemDropHaveEnoughSkipped { get; private set; }

    /// <summary>掉落门被 30 s 节流（<c>sess+1912/1916</c>）拦下的次数。</summary>
    public static int ItemDropThrottled { get; private set; }

    /// <summary>判定链全通过、已发出 <see cref="QuestItemDropRequest"/> 的次数。</summary>
    public static int ItemDropRequestsIssued { get; private set; }

    /// <summary>掉落生成 <c>sub_14034CF90</c> 未建模 ⇒ 描述符化次数（偏差 ⑤）。</summary>
    public static int ItemDropSpawnDeferred { get; private set; }

    /// <summary>表含 <c>*</c> 且该行 [9]/[10]/[11] 出现 0 的次数（偏差 ④ 的可见化）。</summary>
    public static int ItemDropStarColumnRisk { get; private set; }

    /// <summary>非计数型通知桩（等级/到图/NPC/拾取）的调用总数。</summary>
    public static int UnevidencedNotifyCalls { get; private set; }

    /// <summary>台架复位（ResetCounters 家族同款）。</summary>
    public static void ResetCounters()
    {
        MonsterKillCalls = 0;
        KillInstanceManagerDeferred = 0;
        KillRowsScanned = 0;
        KillRowMatched = 0;
        KillIncremented = 0;
        KillIncrementRejected = 0;
        KillThresholdReached = 0;
        KillNoticeDeferred = 0;
        KillCountFramesBuilt = 0;
        ItemDropCalls = 0;
        ItemDropPartyPathDeferred = 0;
        ItemDropRowsScanned = 0;
        ItemDropRateRejected = 0;
        ItemDropHaveEnoughSkipped = 0;
        ItemDropThrottled = 0;
        ItemDropRequestsIssued = 0;
        ItemDropSpawnDeferred = 0;
        ItemDropStarColumnRisk = 0;
        UnevidencedNotifyCalls = 0;
    }

    // ------------------------------------------------------------------
    //  常量（一手）
    // ------------------------------------------------------------------

    /// <summary>会话索引上界（伪码 <c>n0x658F</c> = 25999；PartyNumber 的<b>无符号</b>比较上界同值）。</summary>
    public const int SessionIndexMax = 0x658F;

    /// <summary>26 B 击杀计数帧长度（<c>sub_140431130</c> 的 <c>sub_14048E280(..., 26)</c>）。</summary>
    public const int KillCountFrameLength = 26;

    /// <summary>26 B 帧头 dword（伪码 <c>n485890753 = 485890753</c> ⇒ <c>0x1CF61AC1</c> ⇒ LE <c>C1 1A F6 1C</c>）。</summary>
    public const uint KillCountFrameHeader = 0x1CF61AC1;

    /// <summary>26 B 帧的发送门（伪码 <c>if ((int)(sess+1900) &gt;= 5) return</c>；<c>-1</c> 也放行 ⇒ 低字节 <c>0xFF</c>）。</summary>
    public const int KillCountFrameQuestIndexGate = 5;

    /// <summary>原版 <c>sess+1904</c> 数组的条目数（<c>sub_1404230C0</c> 写 10 dword / <c>sub_140431130</c> 读 5 条）。</summary>
    public const int KillCountEntryCount = 5;

    /// <summary>任务物品掉落的节流窗（伪码 <c>0x7530</c> = 30000 ms）。</summary>
    public const uint QuestDropThrottleMs = 0x7530;

    /// <summary>掉落随机数的模（伪码 <c>v15 / 10000</c> 取余；RNG 本体 = <c>sub_1404B46A0</c>，未建模 ⇒ 入参化）。</summary>
    public const int DropRollModulus = 10000;

    // ------------------------------------------------------------------
    //  结果描述符
    // ------------------------------------------------------------------

    /// <summary>
    /// 进度消息描述符（原版 <c>sub_1403EB490(&amp;off_14433FE70, killerIdx, 1, 0, ..., "%s %d/%d",
    /// monster+142, 当前值, Quantity)</c>；消息通道未建模 ⇒ 只回描述符，偏差 ⑤）。
    /// </summary>
    /// <param name="MonsterName">怪物名（原版取怪物对象 <c>+142</c>）。</param>
    /// <param name="Current">推进<b>后</b>的当前值（原版 Type 4 支读 <c>entry[1]</c>，在 ++ 之后）。</param>
    /// <param name="Required">门槛（<c>row[3] = Quantity</c>）。</param>
    public sealed record QuestProgressNotice(string MonsterName, int Current, int Required)
    {
        /// <summary>原版格式串的直接投影（接线方投递聊天/通知时用）。</summary>
        public string Format() => $"{MonsterName} {Current}/{Required}";
    }

    /// <summary><see cref="MonsterKill"/> 的结果（不动作时 <see cref="Advanced"/> = false，<see cref="Outcome"/> 说明原因）。</summary>
    public sealed record QuestKillAdvanceResult(
        bool Advanced,
        string Outcome,
        int Number = -1,
        int NewCount = 0,
        int Quantity = 0,
        QuestProgressNotice? Notice = null,
        byte[]? KillCountFrame = null,
        bool ContinueParty = true)
    {
        /// <summary>空结果（无会话/组队支/无命中行）。</summary>
        public static QuestKillAdvanceResult None(string outcome) => new(false, outcome);
    }

    /// <summary>
    /// 任务物品掉落请求（判定链 = <c>sub_140429F50</c> 单人次序的逐门复刻；生成 = <c>sub_14034CF90</c>
    /// 未建模 ⇒ 描述符化，偏差 ⑤）。字段全部来自 124 B 行 + 怪物坐标。
    /// </summary>
    public sealed record QuestItemDropRequest(
        int ItemIndex,
        int ItemLevel,
        int Option1,
        int Option2,
        int Option3,
        int NewOption,
        int Map,
        int X,
        int Y,
        int QuestId,
        int Number);

    // ------------------------------------------------------------------
    //  A · 击杀推进 —— CQuest::MonsterKill（sub_14042A520，单人次序全文）
    // ------------------------------------------------------------------

    /// <summary>
    /// 怪物死亡 → 老任务链击杀计数推进；宿主为队伍调用方逐员驱动，单人直接调用一次。
    ///
    /// <para><b>门序（逐条对应伪码）</b>：
    /// ① 副本任务管理器（跳过并计数，偏差 ⑦）→
    /// ② 扫 124 B 表找<b>第一行</b>满足：状态门（<c>RequireIndex==-1</c> 或
    /// <c>&lt;=0xC7 ∧ state(RequireIndex)==RequireState</c>）∧ 职业门（<c>row[15+Class] != 0 ∧
    /// &lt;= ChangeUp+1</c>）∧ <c>Type==4</c> ∧ <c>Index==怪物类</c> ∧
    /// <c>Quantity &gt; 当前计数</c>（当前计数 = <c>sess+1900==RequireIndex ∧ entry[0]==Index</c>
    /// 时的 <c>entry[1]</c>，否则 0）→
    /// ④ 命中 ⇒ <c>++entry[1]</c>（再核一遍 <c>sess+1900/entry[0]</c> 双门，与原版写点同形）→
    /// ⑤ 消息描述符（推进后的计数 / Quantity）→ ⑥ 26 B 帧（门 <c>sess+1900 &lt; 5</c>）。</para>
    ///
    /// <para>★ <b>无命中行 ⇒ 什么都不发生</b>（原版直接 return，无消息无帧）。</para>
    /// </summary>
    /// <param name="objectives">124 B 需求表（原版 <c>unk_14434C038</c>，计数 <c>::n0x63_1</c>）。</param>
    /// <param name="items">物品表 —— 仅用于消息值的 Type 1 支（原版 switch 三支同形，见伪码尾）。</param>
    /// <param name="killer">击杀者会话（原版由 <c>sub_1403C5880(monster)</c> 解析 ⇒ 归调用方，偏差 ⑥）。</param>
    /// <param name="killerGo">击杀者 GameObject（位图 / Class / ChangeUp / PartyNumber / QuestKillCountIndex）。</param>
    /// <param name="monsterClass">怪物类（原版 <c>monster+180</c>，属性 <c>Class</c>）。</param>
    /// <param name="monsterName">怪物名（原版 <c>monster+142</c>，只进消息描述符）。</param>
    public static QuestKillAdvanceResult MonsterKill(
        QuestObjectiveTable objectives,
        ItemTable items,
        ClientSession killer,
        GameObject killerGo,
        int monsterClass,
        string monsterName)
    {
        MonsterKillCalls++;

        // ① CQuestInstanceManager::MonsterKill（sub_140427320）—— 副本任务系统未建模（偏差 ⑦）。
        KillInstanceManagerDeferred++;

        QuestProgressTable progress = killer.QuestProgress;
        int classIndex = GetGoInt(killerGo, "Class");
        int changeUp = GetGoInt(killerGo, "ChangeUp");
        ReadOnlySpan<byte> bitfield = killerGo.QuestBitfield;

        // ③ 找第一行可推进的 Type 4 行（伪码的 while 扫描 + break）。
        QuestObjectiveTable.QuestObjective? hit = null;
        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            KillRowsScanned++;
            if (!MatchesKillRow(row, classIndex, changeUp, bitfield, monsterClass, progress))
            {
                continue;
            }

            if (row.Quantity > ReadKillCount(progress, row, monsterClass))
            {
                hit = row;
                break;
            }
        }

        if (hit is null)
        {
            return QuestKillAdvanceResult.None("no-eligible-row");
        }

        KillRowMatched++;

        // ④ 增量（原版写点：`if (sess+1900==RequireIndex && entry[0]==Index) ++entry[1]`）。
        int number = hit.Values[0];
        int before = ReadKillCount(progress, hit, monsterClass);
        if (!progress.TryAdvanceCount(hit.RequireIndex, number, monsterClass, out int after))
        {
            KillIncrementRejected++;
            return QuestKillAdvanceResult.None("increment-rejected");
        }

        KillIncremented++;
        if (after >= hit.Quantity)
        {
            KillThresholdReached++;
        }

        // ⑤ 进度消息（原版 "%s %d/%d"，当前值 = 推进后的计数；通道未建模 ⇒ 描述符，偏差 ⑤）。
        int messageCurrent = MessageCurrentValue(hit, items, killer, progress, monsterClass);
        var notice = new QuestProgressNotice(monsterName, messageCurrent, hit.Quantity);
        KillNoticeDeferred++;

        // ⑥ 26 B 击杀计数帧（sub_140431130；门 = sess+1900 < 5）。
        byte[]? frame = BuildQuestKillCountFrame(GetGoInt(killerGo, "QuestKillCountIndex"), progress);
        if (frame is not null)
        {
            KillCountFramesBuilt++;
        }

        return new QuestKillAdvanceResult(
            true, "advanced", number, after, hit.Quantity, notice, frame,
            ContinueParty: hit.Values[14] != 0);
    }

    /// <summary>
    /// 26 B 击杀计数帧（原版 <c>sub_140431130</c> 全文）：
    /// <c>C1 1A F6 1C ⟨QuestKillCountIndex 低字节⟩ ⟨有效条目数⟩ + 5×(word 怪物类 · byte 计数)</c>。
    /// <para>门：<c>questKillCountIndex &gt;= 5</c> ⇒ 不发（<c>null</c>）；<c>-1</c> 放行（低字节 <c>0xFF</c>）。
    /// 每条目占 4 B，第 4 字节是原版栈洞（本仓补 0，偏差登记见类注释）。</para>
    /// </summary>
    public static byte[]? BuildQuestKillCountFrame(int questKillCountIndex, QuestProgressTable progress)
    {
        if (questKillCountIndex >= KillCountFrameQuestIndexGate)
        {
            return null;
        }

        var frame = new byte[KillCountFrameLength];
        frame[0] = (byte)(KillCountFrameHeader & 0xFF);          // C1
        frame[1] = (byte)((KillCountFrameHeader >> 8) & 0xFF);   // 1A = 26
        frame[2] = (byte)((KillCountFrameHeader >> 16) & 0xFF);  // F6
        frame[3] = (byte)((KillCountFrameHeader >> 24) & 0xFF);  // 1C
        frame[4] = (byte)questKillCountIndex;

        byte filled = 0;
        for (int entry = 0; entry < KillCountEntryCount; entry++)
        {
            int monsterClass = progress.GetQuestIndex(entry);
            if (monsterClass == QuestProgressTable.EmptyQuestIndex)
            {
                continue;
            }

            filled++;
            int at = 6 + (4 * entry);
            frame[at] = (byte)monsterClass;
            frame[at + 1] = (byte)(monsterClass >> 8);
            frame[at + 2] = (byte)progress.GetCount(entry);
            // frame[at + 3] = 原版栈洞（v9@+28 与 v10@+2A 之间空一格）⇒ 本仓 0，登记。
        }

        frame[5] = filled;
        return frame;
    }

    /// <summary>
    /// 击杀行匹配（<c>sub_14042A520</c> 扫描部的逐门复刻）：状态门 ∧ 职业门 ∧ <c>Type==4</c> ∧
    /// <c>Index==怪物类</c>。<b>不含</b> <c>Quantity &gt; 当前</c>（那一步在调用方，保持原版 break 形状）。
    /// </summary>
    private static bool MatchesKillRow(
        QuestObjectiveTable.QuestObjective row,
        int classIndex,
        int changeUp,
        ReadOnlySpan<byte> bitfield,
        int monsterClass,
        QuestProgressTable progress)
    {
        // 状态门：RequireIndex == -1 ⇒ 无条件；否则 <= 0xC7 ∧ state == RequireState。
        if (row.RequireIndex != -1)
        {
            if (row.RequireIndex > QuestProtocol.MaxWritableQuestId)
            {
                return false;
            }

            if (QuestProtocol.GetState(bitfield, row.RequireIndex) != row.RequireState)
            {
                return false;
            }
        }

        // 职业门：row[15+Class] != 0 ∧ <= ChangeUp+1。
        int required = row.ClassRequirementOf(classIndex);
        if (required == 0 || required > changeUp + 1)
        {
            return false;
        }

        // Type 4 ∧ 怪物类匹配 ∧ sess+1900 == RequireIndex（原版在取「当前计数」时同判）。
        return row.Type == 4
            && row.Values[2] == monsterClass
            && progress.CurrentQuestIndex == row.RequireIndex;
    }

    /// <summary>
    /// Type 4 当前计数（原版 <c>v15 = entry[0]==Index ? entry[1] : 0</c>，前置 <c>sess+1900==RequireIndex</c>；
    /// 双门任一不成立 ⇒ 0 —— 即「未经 0xA2 接受初始化（<c>sub_140429CD0</c>）的任务永不被推进」，与原版同形）。
    /// </summary>
    private static int ReadKillCount(
        QuestProgressTable progress, QuestObjectiveTable.QuestObjective row, int monsterClass) =>
        progress.CurrentQuestIndex == row.RequireIndex && progress.GetQuestIndex(row.Values[0]) == monsterClass
            ? progress.GetCount(row.Values[0])
            : 0;

    /// <summary>
    /// 消息里的「当前值」（原版推进后的 switch 三支：<c>1</c> ⇒ <c>sub_14038FE90</c> 物品计数 ·
    /// <c>2</c> ⇒ <c>sess+216</c> 金币 · <c>4</c> ⇒ <c>sess+1900==row[12] ∧ entry[0]==row[2]</c> 时的
    /// <c>entry[1]</c>；其余 ⇒ 0）。击杀钩子实际只会命中 Type 4，三支照抄保持同形。
    /// </summary>
    private static int MessageCurrentValue(
        QuestObjectiveTable.QuestObjective row,
        ItemTable items,
        ClientSession killer,
        QuestProgressTable progress,
        int monsterClass)
    {
        switch (row.Type)
        {
            case 1:
                return QuestProtocol.CountInventoryItem(
                    items, killer.Inventory, killer.InventoryLevel, row.Values[2], row.Values[4]);
            case 2:
                return (int)(killer.Attributes?.Money ?? 0);
            case 4:
                return progress.CurrentQuestIndex == row.RequireIndex
                    && progress.GetQuestIndex(row.Values[0]) == row.Values[2]
                        ? progress.GetCount(row.Values[0])
                        : 0;
            default:
                _ = monsterClass; // Type 0/未知 ⇒ 0（原版 default 支）；参数保持签名对称。
                return 0;
        }
    }

    // ------------------------------------------------------------------
    //  B · 任务物品掉落 —— CQuest::MonsterItemDrop（sub_140429F50，单人次序全文）
    // ------------------------------------------------------------------

    /// <summary>
    /// 怪物死亡掉落链 → 任务物品掉落判定（原版 <c>sub_140429F50</c> 单人支；命中即<b>短路常规掉落</b>，
    /// 见调用点 <c>sub_1403C1540</c> 的 <c>!quest &amp;&amp; !normal</c> 链）。
    ///
    /// <para><b>门序（逐条对应伪码）</b>：
    /// ① <c>(uint)PartyNumber &lt;= 0x658F</c> ⇒ 组队支 <c>sub_14042A230</c>（无 party 模型 ⇒ 计数空转）→
    /// ② 扫表找<b>第一行</b>：状态门 ∧ 职业门 ∧ <c>Type==1</c> ∧ 怪物门
    /// （<c>[9]==-1</c> ⇒ <c>[10]==怪物类</c>；否则 <c>[9] &lt;= 怪物等级 &lt;= [10]</c>）∧
    /// 随机门（<c>[11] &gt; roll</c>，roll = rand%10000）∧ 持有门（<c>Quantity &gt; have</c>）→
    /// ③ 30 s 节流（<c>[1912] != -1 ∧ now - [1916] &lt; 30000</c> ⇒ 不掉落，常规掉落继续）→
    /// ④ 发掉落请求描述符 + 写节流字段（<c>sess+1912 = Index</c> · <c>sess+1916 = now</c>）。</para>
    ///
    /// <para>★ 生成器 <c>sub_14034CF90</c>（21 参，尾参 <c>22</c>）未建模 ⇒ 返回描述符（偏差 ⑤）；
    /// 随机源 <c>sub_1404B46A0</c> 未建模 ⇒ <paramref name="rollMod10000"/> 入参化（台架可确定化）。</para>
    /// </summary>
    /// <param name="rollMod10000">随机门掷值（原版 <c>sub_1404B46A0() % 10000</c>；接线方喂 RNG）。</param>
    /// <param name="nowTick">节流钟（原版 <c>GetTickCount()</c>）。</param>
    /// <returns>命中 ⇒ 掉落请求；未命中/被节流 ⇒ <c>null</c>（原版返回 0 ⇒ 常规掉落继续）。</returns>
    public static QuestItemDropRequest? TryQuestItemDrop(
        QuestObjectiveTable objectives,
        ItemTable items,
        ClientSession session,
        GameObject go,
        int monsterClass,
        int monsterLevel,
        int monsterMap,
        int monsterX,
        int monsterY,
        int rollMod10000,
        uint nowTick)
    {
        ItemDropCalls++;

        // ① 组队物品掉落支（sub_14042A230）尚未接入队员循环。
        if ((uint)GetGoInt(go, "PartyNumber") <= SessionIndexMax)
        {
            ItemDropPartyPathDeferred++;
            return null;
        }

        QuestProgressTable progress = session.QuestProgress;
        int classIndex = GetGoInt(go, "Class");
        int changeUp = GetGoInt(go, "ChangeUp");
        ReadOnlySpan<byte> bitfield = go.QuestBitfield;

        // ② 扫表。
        foreach (QuestObjectiveTable.QuestObjective row in objectives.Rows)
        {
            ItemDropRowsScanned++;

            // 状态门（RequireIndex == -1 ⇒ 无条件）。
            if (row.RequireIndex != -1)
            {
                if (row.RequireIndex > QuestProtocol.MaxWritableQuestId)
                {
                    continue;
                }

                if (QuestProtocol.GetState(bitfield, row.RequireIndex) != row.RequireState)
                {
                    continue;
                }
            }

            // 职业门 + Type 1。
            int required = row.ClassRequirementOf(classIndex);
            if (required == 0 || required > changeUp + 1 || row.Type != 1)
            {
                continue;
            }

            // 怪物门：[9]==-1 ⇒ 按怪物类（[10]）；否则按等级区间 [9..10]。
            int dropMin = row.Values[9];
            int dropMax = row.Values[10];
            if (objectives.StarCount > 0
                && (dropMin == 0 || dropMax == 0 || row.Values[11] == 0))
            {
                // 偏差 ④：`*` 被 Parse 落 0（S13 MemScript 证据 = -1）⇒ 该行判定可能失真，计数可见化。
                ItemDropStarColumnRisk++;
            }

            if (dropMin == -1)
            {
                if (dropMax != monsterClass)
                {
                    continue;
                }
            }
            else if (dropMin > monsterLevel || dropMax < monsterLevel)
            {
                continue;
            }

            // 随机门：ItemDropRate <= roll ⇒ 跳过（原版 `if (v11[11] <= v15 % 10000) goto next`）。
            if (row.Values[11] <= rollMod10000)
            {
                ItemDropRateRejected++;
                continue;
            }

            // 持有门：已足 ⇒ 跳过本行（原版 `if (row[3] <= have) next`；have 按 Type 三支取，
            // 本扫描只放 Type 1 进来 ⇒ 实际走 CountInventoryItem 支）。
            int have = row.Type switch
            {
                1 => QuestProtocol.CountInventoryItem(
                    items, session.Inventory, session.InventoryLevel, row.Values[2], row.Values[4]),
                2 => (int)(session.Attributes?.Money ?? 0),
                4 => progress.CurrentQuestIndex == row.RequireIndex
                    && progress.GetQuestIndex(row.Values[0]) == row.Values[2]
                        ? progress.GetCount(row.Values[0])
                        : 0,
                _ => 0,
            };
            if (row.Quantity <= have)
            {
                ItemDropHaveEnoughSkipped++;
                continue;
            }

            // 原版紧随其后还有一次 `CountInventoryItem > Quantity ⇒ return 0`（同参重复调用，
            // 前一门已保证 have < Quantity ⇒ 恒假；照抄形状不改变行为）。
            if (QuestProtocol.CountInventoryItem(
                    items, session.Inventory, session.InventoryLevel, row.Values[2], row.Values[4])
                > row.Quantity)
            {
                return null;
            }

            // ③ 30 s 节流（sess+1912 != -1 且未到窗 ⇒ 整个函数返回 0，常规掉落继续）。
            if (GetGoInt(go, "QuestItemDropIndex") != -1
                && nowTick - (uint)GetGoInt(go, "QuestItemDropTicket") < QuestDropThrottleMs)
            {
                ItemDropThrottled++;
                return null;
            }

            // ④ 命中：原版 sub_14034CF90(killer, map, x, y, Index, Level, 0, Opt1..3, ..., NewOption,
            //    ..., 0xFF, ..., nullptr, 22) 生成地面物品，随后写 sess+1912/1916。
            //    生成器未建模 ⇒ 描述符 + 计数（偏差 ⑤）；节流字段照原版即时写。
            go.TrySet("QuestItemDropIndex", row.Values[2]);
            go.TrySet("QuestItemDropTicket", nowTick);
            ItemDropRequestsIssued++;
            ItemDropSpawnDeferred++;
            return new QuestItemDropRequest(
                row.Values[2], row.Values[4], row.Values[5], row.Values[6], row.Values[7],
                row.Values[8], monsterMap, monsterX, monsterY, row.RequireIndex, row.Values[0]);
        }

        return null;
    }

    // ------------------------------------------------------------------
    //  C · 非计数型通知桩（等级/到图/NPC/拾取）—— 取证结论 = 老链无此类计数器
    // ------------------------------------------------------------------

    /// <summary>
    /// 升级通知桩。<b>取证结论</b>：老任务链的等级是<b>接任务门</b>（<c>sub_1404222B0</c> 的
    /// RequireMin/MaxLevel，已在 <see cref="QuestProtocol.TryResolveQuestRecord"/> 实装），
    /// 不是推进计数器；「等级」作为目标类型只存在于 MUQuest/QuestGuide 模块（S16
    /// <c>QuestGuidedObjectiveType.LEVEL</c> 等 = 05a G4/G5 缺口，另案）。⇒ 只计数，不动状态。
    /// </summary>
    public static void NotifyLevelUp(ClientSession session)
    {
        _ = session;
        UnevidencedNotifyCalls++;
    }

    /// <summary>
    /// 到图通知桩。<b>取证结论</b>：老任务链 124 B 表无「到图」目标类型（Type 实测 0/1/2/4）；
    /// REACH_ZONE/LOCATION 属 QuestGuided/MUQuest 模块（05a G4/G5，另案）。⇒ 只计数，不动状态。
    /// </summary>
    public static void NotifyMapEnter(ClientSession session, int map)
    {
        _ = session;
        _ = map;
        UnevidencedNotifyCalls++;
    }

    /// <summary>
    /// NPC 对话通知桩。<b>取证结论</b>：老链的 NPC 交互由客户端发起 0xA2（<c>HandleQuestState</c>）
    /// 直接写状态位图，服务端没有「对话计数」目标；FIND_NPC 属 QuestGuided 模块（另案）。⇒ 只计数。
    /// </summary>
    public static void NotifyNpcTalk(ClientSession session, int npcClass)
    {
        _ = session;
        _ = npcClass;
        UnevidencedNotifyCalls++;
    }

    /// <summary>
    /// 拾取通知桩。<b>取证结论</b>：Type 1（物品）目标的持有量在<b>判定时现算</b>
    /// （<c>sub_140429B90</c> → <c>sub_14038FE90</c> = <see cref="QuestProtocol.CountInventoryItem"/>），
    /// 拾取本身<b>不写任何计数器</b>（原版伪码无拾取侧写点；S13 的 <c>MonsterItemDrop</c> 亦只在
    /// 死亡掉落侧）。⇒ 只计数，不动状态 —— 这条桩的存在是为了让「拾取要不要钩」有登记答案：不要。
    /// </summary>
    public static void NotifyItemPickup(ClientSession session, int itemIndex)
    {
        _ = session;
        _ = itemIndex;
        UnevidencedNotifyCalls++;
    }

    // ------------------------------------------------------------------
    //  内部小件
    // ------------------------------------------------------------------

    /// <summary>GameObject 属性读值转 int（缺属性 = 0；GameServerHost.GetGoInt 同款语义）。</summary>
    private static int GetGoInt(GameObject go, string name) =>
        go.TryGet(name, out object? value) && value is not null ? Convert.ToInt32(value) : 0;
}
