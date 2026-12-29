using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// <b>GM 命令族（原版 <c>CCommandManager</c>）分派骨架</b> —— 命令 tag 常量表、命令登记表、
/// 统一分派器、公共门序（权限 / 目标查找 / 回帧）。
///
/// <para><b>★ 取证链（本轮一手，伪码位置全部落在主树
/// <c>E:/MU单机/S20S21服务端逆向/ida_pseudo/GameServer_pseudo/</c>）</b></para>
///
/// <para><b>① 命令从哪来 —— 客户端聊天帧（CG 一级码 0x00），正文以 <c>'/'</c> 开头</b>：</para>
/// <code>
/// CG 分发器 sub_1404162C0(a1 = 帧主码, p_n5057 = 帧体, …)
///   switch ( v9 )            // v9 = a1 = 客户端帧主码
///   {
///     case 0LL:
///       sub_14041AED0(p_n5057, n0x658F, v9);   // ★ 聊天 / GM 命令入口
///   };
/// CG 帧接收线程 sub_14048F5F0 → sub_1404162C0(byte_14A2A7EC2, p_n5057, i_85, n0x658F_63, …)
/// </code>
/// <para>入口 <c>sub_14041AED0</c>（伪码 <c>shard_016.json</c>）的门序（<b>照抄</b>）：</para>
/// <code>
/// 101  if ( n0x658F &lt; 0 ) return;                     // 对象号下界
/// 103  if ( n0x658F &gt;= 26000 ) return;                // 对象号上界
/// 107  if ( obj[+24] != 3 ) return;                     // 对象状态 = 3（在线）
/// 110  if ( obj[+128] != 1 &amp;&amp; obj[+128] != 6 ) return;  // 对象类型 ∈ {1 用户, 6}
/// 112  if ( obj[+30] &gt; 0 ) return;                    // 关闭计数 &gt; 0
/// 112  if ( obj[+3432] ) return;                        // MapServerMoveQuit
/// 112  if ( GetTickCount() - obj[+276] &lt; dword_1444D4478 ) return;   // 发言冷却
/// 114  if ( n0x20 &amp;&amp; obj[+4685] == 1 &amp;&amp; obj[+4694] == 1 ) { 回 717 号文案; return; }
/// 121  Str1 = *(QWORD*)(p_n5057 + 3);                    // 帧里的账号串
/// 125  if ( dword_1444D42A8 == 0 ) { if ( strcmp(Str1, obj+142) ) return; }   // 账号=角色名
/// 127  else if ( dword_1444D42A8 == 1 ) { if ( strcmp(Str1, obj+3893) ) return; }
/// 138  p_n5057[136] = 0;                                // 正文以 NUL 收尾（上限 136B）
/// 140  if ( strlen(p_n5057+13) &lt; 1 ) return;
/// 145  while ( p_n5057[v13+13] == 32 ) { if (++v13 &gt;= len) return; }   // 跳过前导空格
/// 159  if ( *v10 == 47 )                                // ★ '/' = 0x2F
/// 161    sub_140319C30(v16, *v5, (const char *)p_n5057 + 13);   // → GM 命令分派器
/// </code>
///
/// <para><b>★ 0.5 本族实际有「两条独立入口」——CG 文本命令 与 DG 管理协议（各自独立）</b></para>
///
/// <para><b>(a) CG 方向（本件实装的就是这一条）</b>：客户端聊天帧（主码 0x00）正文以 <c>'/'</c> 开头
/// ⇒ 文本命令分派器 <c>sub_140319C30</c>（<b>74 个 case</b>，本件的 tag 表就是它）。</para>
///
/// <para><b>(b) DG 方向（DEVS → GameServer，另一族，本件<b>不</b>实装）</b>：协议一级分发器
/// <c>sub_1403423F0</c> 的 <c>case 0xF</c> 内按 <c>帧[6]</c>（sub）二级分派：</para>
/// <code>
/// case 0xF:                          // DEVS head = 0x0F
///   switch ( *(_BYTE *)(帧 + 6) )    // DEVS sub
///   {
///     case 0x00: sub_140324AC0(…);   // ★ [DGCommandResetRecv]      ← 主侧 CommandResetProtocol 已覆盖
///     case 0x01: sub_140325F40(…);   //   [CommandMasterReset]
///     case 0x03: sub_140328340(…);
///     case 0x04: sub_140313F60(…);   // ★ [DGCommandMakeCointRecv]  ← 一手坐实：MakeCoint 属 DG 家族
///     case 0x10: sub_140327140(…);   //   [CommandEnhanceReset]
///     case 0x11: sub_1403286F0(…);
///     case 0x12: sub_140321DF0(…);
///   };
/// </code>
/// <para><b>⇒ 两族的命名与帧布局都能分辨</b>：DG 家族的 handler 日志串一律带 <c>DGCommand</c> 前缀
/// （如 <c>[DGCommandResetRecv]</c> / <c>[DGCommandMakeCointRecv]</c>），
/// 且其帧布局与 <see cref="CommandResetProtocol"/> 一致
/// （<c>帧[10]</c> 会话 u16 · <c>帧[12]</c> 账号串 · <c>帧[24]</c> 句柄 i64（-2 通配）·
/// <c>帧[32]</c> 子类型）—— 本轮在 <c>sub_140313F60</c> 上逐项核对<b>全部吻合</b>。
/// <b>⇒ 主侧已实装的 <c>CommandResetProtocol</c> 正是 DG 家族那一条</b>，与本件（CG 家族）<b>不是同一条链</b>，
/// 本轮<b>未改动</b>它。</para>
///
/// <para><b>★ 由此可「排除」一条误判</b>：审计把 <c>MakeCoint</c> 列在命令清单里，
/// 但 <b>MakeCoint 是 DG 家族的 <c>sub_140313F60</c></b>（一手坐实），
/// <b>不是</b> CG 分派器的 case 12（<c>sub_14031FDB0</c>，其 callee 表里<b>没有</b> <c>sub_140313F60</c>）
/// ⇒ 本登记表把 case 12 的命令名记为「未取证」而<b>不</b>猜 MakeCoint。</para>
///
/// <para><b>★ 另一处易混点：原版有两套「禁言名单」</b>——
/// GM 命令 <c>/blockchat</c>（本件实装）写 <c>obj+4000</c>（100 条 × 12B，<c>j_strcmp</c> 大小写敏感），
/// 而客户端 CG 子系统（<c>sub_1402CEA40</c> / <c>sub_1402CEC70</c>）操作 <c>obj+4056</c> 指针指向的
/// 20 条 × 13B（<c>stricmp</c> 不区分大小写），并额外带 <b>DS 持久化帧</b>与 <b>GC 列表帧</b>。
/// ⇒ 两套<b>不共享</b>，本件<b>只</b>照抄 GM 命令那条（详见 <see cref="GmCommandHandlers"/> 的说明）。</para>
///
/// <para><b>② 命令怎么分派 —— 文本命令词 → 运行期 map → 整数 tag → switch</b>：</para>
/// <code>
/// 分派器 sub_140319C30(a1, a2 = 发起会话对象, a3 = 正文)
///   sub_140319930(a1, a3, Str, 32, 0);   // 取第 0 个空格分隔词（≤31 字符），★ <b>含前导 '/'</b>
///   v6 = sub_140319A10(v5, Str);         // 小写化 + 在 map 里查 <b>整数 tag</b>；查不到返 0
///   String2 = (a3[v7] == 32) ? a3+v7+1 : a3+v7;   // 参数串 = 第一个空格之后的全部
///   switch ( v6 ) { case 1: … case 76: … }        // ★ 74 个 case（1..76，跳过 31 / 58）
/// </code>
/// <para><b>★ tag 的来源（关键）</b>：命令词 → tag 的映射表
/// <c>qword_140B6EF80</c>（<c>std::map&lt;string,int&gt;</c>）在原版是<b>运行期配置</b>：
/// <c>sub_140319390</c>（伪码 <c>shard_013.json</c>）遍历 10 份语言表
/// （<c>byte_14421A198</c>，由 <c>sub_1403BA570</c> 从语言文件装载），把每份表内嵌的
/// <c>map&lt;string,int&gt;</c> 逐条小写化后并入命令表；随后<b>硬编码</b>两条：</para>
/// <code>
/// sub_140319390:
///   sub_140319680(k,  aTest,   75);   // "/test"  → 75
///   return sub_140319680(k1, &amp;test_, 76);   // "test_" → 76
/// </code>
/// <para>⇒ <b>「整数 tag 值」是原版代码里硬编码的（= 分派器 case 号，取证）</b>；
/// <b>「命令词拼写」来自运行期语言/配置文件（未取证）</b>。本类据此把
/// <b>tag 记为已取证</b>、把<b>命令词标为「词形推定」</b>。</para>
///
/// <para><b>③ 权限怎么校验 —— <c>sub_14035F280</c>（GM 账号表）</b>：</para>
/// <code>
/// char sub_14035F280(a1, a2 = 会话对象, a3 = 要求的 GM 等级)
///   for ( i = 0; i &lt; n0x63; ++i )          // n0x63 = GM 表条目数
///   {
///     v7 = 23LL * i;                          // 每条 23B
///     if ( !strcmp(&amp;byte_140BD4578[v7], (char*)(a2 + 131))      // 账号
///       &amp;&amp; !strcmp(&amp;byte_140BD4583[v7], (char*)(a2 + 142)) // 角色名
///       &amp;&amp; *((BYTE*)&amp;off_140BD4570 + v7 + 30) &gt;= a3 )    // 等级
///       return 1;
///   }
///   return 0;
/// </code>
/// <para>即：<b>账号 + 角色名全串比对（大小写敏感）+ 等级下界</b>。
/// 表为空 ⇒ 一律拒（= 本仓默认行为，天然「默认关闭」）。</para>
///
/// <para><b>④ 回帧 —— <c>sub_1403EB490</c>（0x0D 通知帧）</b>：</para>
/// <code>
/// char sub_1403EB490(a1, a2 = 目标对象号, a3, a4, a5, a6, a7, a8, char *Format, …)
///   v17 = -63;               // [0] = 0xC1
///   v18 = n255 + 17;         // [1] = 正文长度 + 17（<b>总长</b>）
///   n13 = 13;                // [2] = 0x0D
///   v20 = a3; v21 = a4;      // [3] [4]
///   v22 = a6;                // [6..7]  int16
///   v23 = a7;                // [8..11] int32
///   v24 = a8;                // [12]
///   v25 = 正文 + '\\0'         // 末字段
///   sub_14048E280(v15, a2, &amp;v17, v18);   // 发 v18 字节
/// </code>
/// <para><b>★ 长度字节约定已用三个已知帧交叉坐实</b>（<c>sub_1404018B0</c> 尾部的
/// 24B / 16B / 12B 帧，其首 dword 分别为 <c>0xFE3718C1 / 0xFF3718C1 / 0xFE2710C1 /
/// 0xFF2710C1 / 0x94550CC1</c>）：<b><c>[1]</c> = 帧总长（含 2 字节头）</b>。</para>
/// <para>2026-10-27 机器码订正：sub_1403EB490 帧基址 rsp+50h，正文目的地 rsp+5Dh。
/// 正文实际起于 13；总长仍为正文长+17，NUL 后有三字节尾部填充。旧推断正文@16错误。</para>
///
/// <para><b>⑤ 分派器 case 体 → 命令名的对应（本类登记表的取证来源）</b>：
/// 每个 case 调用的 handler <b>自带 <c>[CommandXxx]</c> 日志串</b>，故
/// <b>「case 号 ↔ 命令名」是代码里写死的、可一手取证</b>；
/// 而<b>命令词拼写</b>（配置里的 key）不在二进制里 ⇒ 标「词形推定」。</para>
///
/// <para>Lua 公告包装器 sub_14005B5A0 直接调用相同构帧器，现共用本实现。</para>
/// </summary>
internal static class GmCommandProtocol
{
    // ================================================================
    //  一、命令 tag 常量表
    //  ★ tag 值 = 原版分派器 sub_140319C30 的 case 号（代码内硬编码 ⇒ 已取证）。
    //  ★ 缺口：case 31 / 58 原版没有（switch 里直接跳过）⇒ 本表也不登记。
    // ================================================================

    /// <summary>GM 命令族 tag 常量（原版分派器 case 号）。</summary>
    public static class Tag
    {
        /// <summary>case 1 —— GM 封禁表查找（<c>sub_1403E2F20</c>），命令名未取证。</summary>
        public const int GmTable = 1;

        /// <summary>case 2 —— <c>CommandPost</c>。</summary>
        public const int Post = 2;

        /// <summary>case 3 —— <c>CommandAddPoint</c>（属性型 0 = 力量）。</summary>
        public const int AddPointStrength = 3;

        /// <summary>case 4 —— <c>CommandAddPoint</c>（属性型 1 = 敏捷）。</summary>
        public const int AddPointDexterity = 4;

        /// <summary>case 5 —— <c>CommandAddPoint</c>（属性型 2 = 体力）。</summary>
        public const int AddPointVitality = 5;

        /// <summary>case 6 —— <c>CommandAddPoint</c>（属性型 3 = 智力）。</summary>
        public const int AddPointEnergy = 6;

        /// <summary>case 7 —— <c>CommandAddPoint</c>（属性型 4 = 统率）。</summary>
        public const int AddPointLeadership = 7;

        /// <summary>case 8 —— <c>CommandPKClear</c>。</summary>
        public const int PkClear = 8;

        /// <summary>case 9 —— <c>CommandMoney</c>（改自己的钱）。</summary>
        public const int Money = 9;

        /// <summary>case 10 —— <c>CommandChange</c>。</summary>
        public const int Change = 10;

        /// <summary>case 11 —— <c>CommandWare</c>。</summary>
        public const int Ware = 11;

        /// <summary>case 12 —— 命令名未取证（<c>sub_14031FDB0</c>，296 行）。</summary>
        public const int Unnamed12 = 12;

        /// <summary>case 13 —— <c>CommandGMMove</c>。</summary>
        public const int GmMove = 13;

        /// <summary>case 14 —— <c>CommandGMPost</c>。</summary>
        public const int GmPost = 14;

        /// <summary>case 15 —— <c>CommandTrack</c>。</summary>
        public const int Track = 15;

        /// <summary>case 16 —— <c>CommandTrace</c>。</summary>
        public const int Trace = 16;

        /// <summary>case 17 —— <c>CommandDisconnect</c>。</summary>
        public const int Disconnect = 17;

        /// <summary>case 18 —— <c>CommandFireworks</c>。</summary>
        public const int Fireworks = 18;

        /// <summary>case 19 —— <c>CommandMake</c>。</summary>
        public const int Make = 19;

        /// <summary>case 20 —— <c>CommandSkin</c>。</summary>
        public const int Skin = 20;

        /// <summary>case 21 —— <c>CommandSetMoney</c>。</summary>
        public const int SetMoney = 21;

        /// <summary>case 22 —— <c>CommandNotice</c>。</summary>
        public const int Notice = 22;

        /// <summary>case 23 —— 命令名未取证（<c>sub_1403219E0</c>）。</summary>
        public const int Unnamed23 = 23;

        /// <summary>case 24 —— 命令名未取证（按序查表，伪码内联）。</summary>
        public const int Unnamed24 = 24;

        /// <summary>case 25 —— 命令名未取证（伪码内联，与 24 同落点）。</summary>
        public const int Unnamed25 = 25;

        /// <summary>case 26 —— 命令名未取证（<c>sub_140322180</c>）。</summary>
        public const int Unnamed26 = 26;

        /// <summary>case 27 —— 命令名未取证（<c>sub_140338010</c>）。</summary>
        public const int Unnamed27 = 27;

        /// <summary>case 28 —— 命令名未取证（<c>sub_140338280</c>）。</summary>
        public const int Unnamed28 = 28;

        /// <summary>case 29 —— <c>CommandHide</c>。</summary>
        public const int Hide = 29;

        /// <summary>case 30 —— 命令名未取证（<c>sub_14032BDA0</c>）。</summary>
        public const int Unnamed30 = 30;

        /// <summary>case 32 —— <c>CommandGMGlobalPost</c>。</summary>
        public const int GmGlobalPost = 32;

        /// <summary>case 33 —— <c>CommandBuyPost</c>。</summary>
        public const int BuyPost = 33;

        /// <summary>case 34 —— <c>CommandSellPost</c>。</summary>
        public const int SellPost = 34;

        /// <summary>case 35 —— <c>CommandClearInvent</c>。</summary>
        public const int ClearInvent = 35;

        /// <summary>case 36 —— <c>CommandClearExtInvent</c>。</summary>
        public const int ClearExtInvent = 36;

        /// <summary>case 37 —— <c>CommandPkSet</c>。</summary>
        public const int PkSet = 37;

        /// <summary>case 38 —— <c>CommandSetlvl</c>。</summary>
        public const int SetLevel = 38;

        /// <summary>case 39 —— <c>CommandSetMasterlvl</c>。</summary>
        public const int SetMasterLevel = 39;

        /// <summary>case 40 —— <c>CommandSendStat</c>（变体 0）。</summary>
        public const int SendStat0 = 40;

        /// <summary>case 41 —— <c>CommandSendStat</c>（变体 1）。</summary>
        public const int SendStat1 = 41;

        /// <summary>case 42 —— <c>CommandSendStat</c>（变体 2）。</summary>
        public const int SendStat2 = 42;

        /// <summary>case 43 —— <c>CommandSendStat</c>（变体 3）。</summary>
        public const int SendStat3 = 43;

        /// <summary>case 44 —— <c>CommandSendStat</c>（变体 4）。</summary>
        public const int SendStat4 = 44;

        /// <summary>case 45 —— <c>CommandUserBanned</c>（变体 0）。</summary>
        public const int UserBanned0 = 45;

        /// <summary>case 46 —— <c>CommandUserBanned</c>（变体 1）。</summary>
        public const int UserBanned1 = 46;

        /// <summary>case 47 —— <c>CommandDebuff</c>。</summary>
        public const int Debuff = 47;

        /// <summary>case 48 —— <c>CommandAddEffect</c>。</summary>
        public const int AddEffect = 48;

        /// <summary>case 49 —— <c>CommandGodMode</c>。</summary>
        public const int GodMode = 49;

        /// <summary>case 50 —— 原版 switch 里是<b>空 case</b>（无任何动作）。</summary>
        public const int Empty50 = 50;

        /// <summary>case 51 —— <c>CommandBlockChat</c>。</summary>
        public const int BlockChat = 51;

        /// <summary>case 52 —— <c>CommandUnBlockChat</c>。</summary>
        public const int UnBlockChat = 52;

        /// <summary>case 53 —— <c>CommandGremoryCaseGmGIf</c>。</summary>
        public const int GremoryCaseGmGif = 53;

        /// <summary>case 54 —— <c>CommandClearMuunInvent</c>。</summary>
        public const int ClearMuunInvent = 54;

        /// <summary>case 55 —— 命令名未取证（<c>sub_140322750</c>，参数 1）。</summary>
        public const int Unnamed55 = 55;

        /// <summary>case 56 —— 命令名未取证（<c>sub_1403239A0</c>，参数 1）。</summary>
        public const int Unnamed56 = 56;

        /// <summary>case 57 —— 命令名未取证（<c>sub_1403239A0</c>，参数 2）。</summary>
        public const int Unnamed57 = 57;

        /// <summary>case 59 —— 命令名未取证（<c>sub_140322A00</c>）。</summary>
        public const int Unnamed59 = 59;

        /// <summary>case 60 —— 命令名未取证（<c>sub_140322E90</c>）。</summary>
        public const int Unnamed60 = 60;

        /// <summary>★ case 61 = <c>/coint</c> —— 命令词**已取证**：<c>Data\Lang\English.xml</c> 的
        /// <c>&lt;Command&gt;&lt;Msg ID="61" Text="/coint" /&gt;</c>（两棵树同字节）；
        /// 处理器 <c>sub_140313D10</c>（ItemCoint 请求侧，见 <see cref="ItemCointFlow"/>）。
        /// 同一 ID 在 <c>&lt;Message&gt;</c> 段也有 729 = <c>/coint</c>（命令清单展示用）。</summary>
        public const int Coint = 61;

        /// <summary>case 62 —— 命令名未取证（<c>sub_140323320</c>）。</summary>
        public const int Unnamed62 = 62;

        /// <summary>case 63 —— 命令名未取证（<c>sub_140323720</c>）。</summary>
        public const int Unnamed63 = 63;

        /// <summary>case 64 —— <c>CommandReadd</c>（原版日志串写作 <c>[Readd]</c>）。</summary>
        public const int Readd = 64;

        /// <summary>case 65 —— 命令名未取证（<c>sub_1403242F0</c>）。</summary>
        public const int Unnamed65 = 65;

        /// <summary>case 66 —— <c>CommandSetRuud</c>。</summary>
        public const int SetRuud = 66;

        /// <summary>case 67 —— <c>CommandClearEventInvent</c>。</summary>
        public const int ClearEventInvent = 67;

        /// <summary>case 68 —— 命令名未取证（伪码内联：师徒/等级差调整）。</summary>
        public const int Unnamed68 = 68;

        /// <summary>case 69 —— <c>CommandKick</c>。</summary>
        public const int Kick = 69;

        /// <summary>case 70 —— <c>CommandSpot</c>。</summary>
        public const int Spot = 70;

        /// <summary>case 71 —— <c>CommandStartEvent</c>。</summary>
        public const int StartEvent = 71;

        /// <summary>case 72 —— 命令名未取证（伪码内联：双方数值比对）。</summary>
        public const int Unnamed72 = 72;

        /// <summary>case 73 —— 命令名未取证（伪码内联：遍历某表）。</summary>
        public const int Unnamed73 = 73;

        /// <summary>case 74 —— 命令名未取证（伪码内联：LOG 开关）。</summary>
        public const int Unnamed74 = 74;

        /// <summary>case 75 —— <c>"/test"</c>（<b>命令词硬编码，已取证</b>）。</summary>
        public const int Test = 75;

        /// <summary>case 76 —— <c>"test_"</c>（<b>命令词硬编码，已取证</b>）。</summary>
        public const int TestUnderscore = 76;
    }

    // ================================================================
    //  二、命令登记表
    // ================================================================

    /// <summary>
    /// 单条命令的登记项。
    /// </summary>
    /// <param name="Tag">整数 tag（= 原版分派器 case 号，<b>已取证</b>）。</param>
    /// <param name="Word">命令词（含前导 <c>'/'</c>，小写）。</param>
    /// <param name="ConfigKey">原版 GameServerInfo 配置键族（<b>已取证</b>）。</param>
    /// <param name="OriginalHandler">原版 handler 地址（<b>已取证</b>）。</param>
    /// <param name="Implemented">本轮是否实装。</param>
    /// <param name="WordProvenance">命令词来源：<c>取证</c> / <c>推定</c>。</param>
    /// <param name="Note">备注（未取证项、模型依赖等）。</param>
    public sealed record GmCommandSpec(
        int Tag,
        string Word,
        string ConfigKey,
        string OriginalHandler,
        bool Implemented,
        string WordProvenance,
        string Note);

    private const string ProvenanceProven = "取证";
    private const string ProvenanceInferred = "推定";

    /// <summary>命令登记表（按 tag 升序）。</summary>
    public static readonly IReadOnlyList<GmCommandSpec> Commands = new GmCommandSpec[]
    {
        new(Tag.GmTable, "/gm", "—", "0x140319C30 case1 → 0x1403E2F20", false, ProvenanceInferred,
            "GM 封禁表按名查找；命令词与表内容均未取证"),
        new(Tag.Post, "/post", "CommandPost", "0x14031E940", false, ProvenanceInferred,
            "公告/信箱投递"),
        new(Tag.AddPointStrength, "/addpoint0", "CommandAddPoint", "0x14031EE80(mode=0)", false, ProvenanceInferred,
            "属性型 0（力量）由分派器实参坐实；命令词未取证"),
        new(Tag.AddPointDexterity, "/addpoint1", "CommandAddPoint", "0x14031EE80(mode=1)", false, ProvenanceInferred,
            "属性型 1（敏捷）"),
        new(Tag.AddPointVitality, "/addpoint2", "CommandAddPoint", "0x14031EE80(mode=2)", false, ProvenanceInferred,
            "属性型 2（体力）"),
        new(Tag.AddPointEnergy, "/addpoint3", "CommandAddPoint", "0x14031EE80(mode=3)", false, ProvenanceInferred,
            "属性型 3（智力）"),
        new(Tag.AddPointLeadership, "/addpoint4", "CommandAddPoint", "0x14031EE80(mode=4)", false, ProvenanceInferred,
            "属性型 4（统率）；原版对统率另设门槛（obj+180 == 4）"),
        new(Tag.PkClear, "/pkclear", "CommandPKClear", "0x14031F4A0", true, ProvenanceInferred,
            "已实装；作用于发起者自身"),
        new(Tag.Money, "/money", "CommandMoney", "0x140319C30 case9（内联）", true, ProvenanceInferred,
            "已实装；改发起者自己的钱，金额 0 ⇒ 清零（与 SetMoney 的「0 不变」不同）"),
        new(Tag.Change, "/change", "CommandChange", "0x14031F780", false, ProvenanceInferred, "未实装"),
        new(Tag.Ware, "/ware", "CommandWare", "0x14031FB40", false, ProvenanceInferred, "未实装"),
        new(Tag.Unnamed12, "/cmd12", "—", "0x14031FDB0", false, ProvenanceInferred,
            "命令名未取证；★ 已排除 MakeCoint（MakeCoint = DG 家族 sub_140313F60，"
            + "本 handler 的 callee 表里没有它）"),
        new(Tag.GmMove, "/gmmove", "CommandGMMove", "0x1403203C0", false, ProvenanceInferred, "未实装"),
        new(Tag.GmPost, "/gmpost", "CommandGMPost", "0x140319C30 case14（内联）", true, ProvenanceInferred, "本服公告广播"),
        new(Tag.Track, "/track", "CommandTrack", "0x140320620", false, ProvenanceInferred, "未实装"),
        new(Tag.Trace, "/trace", "CommandTrace", "0x140320820", false, ProvenanceInferred, "未实装"),
        new(Tag.Disconnect, "/disconnect", "CommandDisconnect", "0x140320A20", true, ProvenanceInferred,
            "已实装；改发起者之外的在线角色"),
        new(Tag.Fireworks, "/fireworks", "CommandFireworks", "0x140319C30 case18（内联）", false, ProvenanceInferred, "未实装"),
        new(Tag.Make, "/make", "CommandMake", "0x140320C30", false, ProvenanceInferred, "未实装"),
        new(Tag.Skin, "/skin", "CommandSkin", "0x140321540", false, ProvenanceInferred, "未实装"),
        new(Tag.SetMoney, "/setmoney", "CommandSetMoney", "0x1403217A0", true, ProvenanceInferred,
            "已实装；金额 0 ⇒ 不变（照抄原版 if (v14) 分支）"),
        new(Tag.Notice, "/notice", "CommandNotice", "0x140319C30 case22（内联）", true, ProvenanceInferred, "DS 0x21 公告中继"),
        new(Tag.Unnamed23, "/cmd23", "—", "0x1403219E0", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed24, "/cmd24", "—", "0x140319C30 case24（内联）", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed25, "/cmd25", "—", "0x140319C30 case25（内联）", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed26, "/cmd26", "—", "0x140322180", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed27, "/cmd27", "—", "0x140338010", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed28, "/cmd28", "—", "0x140338280", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Hide, "/hide", "CommandHide", "0x140319C30 case29（内联）", false, ProvenanceInferred, "未实装"),
        new(Tag.Unnamed30, "/cmd30", "—", "0x14032BDA0", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.GmGlobalPost, "/gmglobalpost", "CommandGMGlobalPost", "0x140319C30 case32（内联）", true, ProvenanceInferred, "DS 0x20 全服消息中继"),
        new(Tag.BuyPost, "/buypost", "CommandBuyPost", "0x14031E310", false, ProvenanceInferred, "未实装"),
        new(Tag.SellPost, "/sellpost", "CommandSellPost", "0x14031E630", false, ProvenanceInferred, "未实装"),
        new(Tag.ClearInvent, "/clearinvent", "CommandClearInvent", "0x14031DB20", true, ProvenanceInferred,
            "已实装；清主背包 12..75"),
        new(Tag.ClearExtInvent, "/clearextinvent", "CommandClearExtInvent", "0x14031DEF0", true, ProvenanceInferred,
            "已实装；清扩展背包 76..(76+32×ExtInventory-1)"),
        new(Tag.PkSet, "/pkset", "CommandPkSet", "0x14031D8A0", true, ProvenanceInferred,
            "已实装；★ 照抄原版偏差：改的是<b>目标</b>的 PKLevel，回帧却回显<b>发起者</b>的 PKLevel"),
        new(Tag.SetLevel, "/setlvl", "CommandSetlvl", "0x14031D260", true, ProvenanceInferred,
            "已实装；等级必须 ≥ 1"),
        new(Tag.SetMasterLevel, "/setmasterlvl", "CommandSetMasterlvl", "0x14031D570", true, ProvenanceInferred,
            "已实装；大师等级上限取 MasterLevelCap 配置"),
        new(Tag.SendStat0, "/sendstat0", "CommandSendStat", "0x14031CB60(mode=0)", false, ProvenanceInferred, "未实装"),
        new(Tag.SendStat1, "/sendstat1", "CommandSendStat", "0x14031CB60(mode=1)", false, ProvenanceInferred, "未实装"),
        new(Tag.SendStat2, "/sendstat2", "CommandSendStat", "0x14031CB60(mode=2)", false, ProvenanceInferred, "未实装"),
        new(Tag.SendStat3, "/sendstat3", "CommandSendStat", "0x14031CB60(mode=3)", false, ProvenanceInferred, "未实装"),
        new(Tag.SendStat4, "/sendstat4", "CommandSendStat", "0x14031CB60(mode=4)", false, ProvenanceInferred, "未实装"),
        new(Tag.UserBanned0, "/userbanned0", "CommandUserBanned", "0x14031C950(mode=0)", false, ProvenanceInferred, "未实装"),
        new(Tag.UserBanned1, "/userbanned1", "CommandUserBanned", "0x14031C950(mode=1)", false, ProvenanceInferred, "未实装"),
        new(Tag.Debuff, "/debuff", "CommandDebuff", "0x140319C30 case47（内联）", false, ProvenanceInferred, "未实装"),
        new(Tag.AddEffect, "/addeffect", "CommandAddEffect", "0x14031C5E0", false, ProvenanceInferred, "未实装"),
        new(Tag.GodMode, "/godmode", "CommandGodMode", "0x140319C30 case49（内联）", false, ProvenanceInferred, "未实装"),
        new(Tag.Empty50, "/cmd50", "—", "0x140319C30 case50（空）", false, ProvenanceInferred,
            "原版 switch 里是空 case（无动作）"),
        new(Tag.BlockChat, "/blockchat", "CommandBlockChat", "0x14031C0E0", true, ProvenanceInferred,
            "已实装；禁言名单 100 条 × 12B（原生 obj+4000 堆指针 → 本仓合成影子区 6000..7200，避开与客户端名单重叠）。"
            + "★ 客户端 CG 子系统另有一套 20 条 × 13B 名单（合成区 7300..7560，DS 持久化 + GC 列表帧），两套不共享"),
        new(Tag.UnBlockChat, "/unblockchat", "CommandUnBlockChat", "0x14031C340", true, ProvenanceInferred,
            "已实装；解除 obj+4000 名单项"),
        new(Tag.GremoryCaseGmGif, "/gremorycasegmgif", "CommandGremoryCaseGmGIf", "0x14031B7D0", false, ProvenanceInferred, "未实装"),
        new(Tag.ClearMuunInvent, "/clearmuuninvent", "CommandClearMuunInvent", "0x14031BDA0", true, ProvenanceInferred,
            "已实装；墨冥背包在本仓<b>尚无独立模型</b> ⇒ 由宿主提供数组，未提供则回 NotModeled"),
        new(Tag.Unnamed55, "/cmd55", "—", "0x140322750(mode=1)", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed56, "/cmd56", "—", "0x1403239A0(mode=1)", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed57, "/cmd57", "—", "0x1403239A0(mode=2)", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed59, "/cmd59", "—", "0x140322A00", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed60, "/cmd60", "—", "0x140322E90", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Coint, "/coint", "—", "0x140313D10（+ DS 回帧 0x140313F60）", true, ProvenanceProven,
            "★ R169 命令词取证：English.xml <Command> Msg ID=61 = /coint（两棵树同字节）。玩家命令，"
            + "不过 GM 开关门；实际生效由 ItemCointValueEnabledCreate/MaxCoint 与授权门 45 决定，"
            + "当前部署件无这两个键 ⇒ 静默不动作"),
        new(Tag.Unnamed62, "/cmd62", "—", "0x140323320", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed63, "/cmd63", "—", "0x140323720", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Readd, "/readd", "CommandReadd", "0x140319C30 case64（内联）", false, ProvenanceInferred, "未实装"),
        new(Tag.Unnamed65, "/cmd65", "—", "0x1403242F0", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.SetRuud, "/setruud", "CommandSetRuud", "0x140324630", true, ProvenanceInferred,
            "已实装；金额 ≥ 1，累加，封顶 2,000,000,000"),
        new(Tag.ClearEventInvent, "/cleareventinvent", "CommandClearEventInvent", "0x1403248B0", false, ProvenanceInferred,
            "活动背包在本仓无独立模型 ⇒ 本轮仅登记"),
        new(Tag.Unnamed68, "/cmd68", "—", "0x140319C30 case68（内联）", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Kick, "/kick", "CommandKick", "0x14031B120", true, ProvenanceInferred,
            "已实装；走踢人链路（DS 通知 + 断连）"),
        new(Tag.Spot, "/spot", "CommandSpot", "0x14031B400", false, ProvenanceInferred, "未实装"),
        new(Tag.StartEvent, "/startevent", "CommandStartEvent", "0x1402090C0", false, ProvenanceInferred, "未实装"),
        new(Tag.Unnamed72, "/cmd72", "—", "0x140319C30 case72（内联）", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed73, "/cmd73", "—", "0x140319C30 case73（内联）", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Unnamed74, "/cmd74", "—", "0x140319C30 case74（内联）", false, ProvenanceInferred, "命令名未取证"),
        new(Tag.Test, "/test", "—", "0x140319C30 case75（空）", false, ProvenanceProven,
            "★ 命令词 \"/test\" → 75 由 sub_140319390 硬编码（已取证）；case75 本体为空"),
        new(Tag.TestUnderscore, "test_", "—", "0x140319C30 case76（空）", false, ProvenanceProven,
            "★ 命令词 \"test_\" → 76 由 sub_140319390 硬编码（已取证）；"
            + "★ 但聊天入口要求正文以 '/' 开头 ⇒ 该词从聊天路径<b>不可达</b>"),
    };

    private static readonly Dictionary<int, GmCommandSpec> SpecsByTag =
        Commands.ToDictionary(s => s.Tag);

    private static readonly Dictionary<string, GmCommandSpec> SpecsByWord =
        Commands.ToDictionary(s => s.Word, StringComparer.Ordinal);

    /// <summary>登记表条数。</summary>
    public static int RegisteredCount => Commands.Count;

    /// <summary>已实装命令条数。</summary>
    public static int ImplementedCount => Commands.Count(s => s.Implemented);

    /// <summary>按 tag 查命令登记项。</summary>
    public static GmCommandSpec? FindByTag(int tag)
        => SpecsByTag.TryGetValue(tag, out GmCommandSpec? spec) ? spec : null;

    /// <summary>按命令词查命令登记项（区分大小写，命令词一律小写）。</summary>
    public static GmCommandSpec? FindByWord(string word)
        => SpecsByWord.TryGetValue(word, out GmCommandSpec? spec) ? spec : null;

    // ================================================================
    //  三、公共门序 / 参数解析原语（照抄 sub_140319930 / sub_140319870 / sub_14035F280）
    // ================================================================

    /// <summary>命令正文首字符 —— <c>'/'</c>（0x2F），原版 <c>sub_14041AED0</c> 的 <c>if (*v10 == 47)</c>。</summary>
    public const char CommandPrefix = '/';

    /// <summary>命令词最大长度（含 NUL）—— 原版 <c>sub_140319930(…, 32, 0)</c>。</summary>
    public const int MaxCommandWordLength = 32;

    /// <summary>目标角色名最大长度（含 NUL）—— 原版多处 <c>sub_140319930(…, 11, 0)</c>。</summary>
    public const int MaxTargetNameLength = 11;

    /// <summary>
    /// GM 账号表的一条 —— 原版 <c>byte_140BD4578</c> 起的 23B/条：
    /// <c>char account[11]; char name[11]; byte level;</c>。
    /// </summary>
    /// <param name="Account">账号（原版 <c>obj+131</c>）。</param>
    /// <param name="CharacterName">角色名（原版 <c>obj+142</c>）。</param>
    /// <param name="Level">GM 等级（≥ 命令要求的等级才放行）。</param>
    public sealed record GmAccountEntry(string Account, string CharacterName, int Level);

    /// <summary>
    /// GM 权限校验 —— 照抄 <c>sub_14035F280</c>：账号与角色名<b>全串、大小写敏感</b>比对，
    /// 且表内等级 ≥ 要求等级。表为空 ⇒ 一律拒（默认关闭）。
    /// </summary>
    /// <param name="table">GM 账号表。</param>
    /// <param name="account">发起者账号。</param>
    /// <param name="characterName">发起者角色名。</param>
    /// <param name="requiredLevel">命令要求的 GM 等级。</param>
    public static bool CheckGameMaster(
        IReadOnlyList<GmAccountEntry> table,
        string? account,
        string? characterName,
        int requiredLevel)
    {
        if (table is null || table.Count == 0 || account is null || characterName is null)
        {
            return false;
        }

        for (int i = 0; i < table.Count; i++)
        {
            GmAccountEntry entry = table[i];
            if (string.Equals(entry.Account, account, StringComparison.Ordinal)
                && string.Equals(entry.CharacterName, characterName, StringComparison.Ordinal)
                && entry.Level >= requiredLevel)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 取第 <paramref name="index"/> 个空格分隔词 —— 照抄 <c>sub_140319930</c>
    /// （按空格计数，第 <c>index</c> 段原样拷出，最长 <paramref name="maxLength"/>-1 字符 + NUL）。
    /// </summary>
    /// <param name="text">源串（参数串）。</param>
    /// <param name="index">段号（0 = 第一段）。</param>
    /// <param name="maxLength">缓冲长度（含 NUL），原版多为 11 / 9 / 5。</param>
    public static string ExtractToken(string? text, int index, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 1 || index < 0)
        {
            return string.Empty;
        }

        int limit = maxLength - 1;
        int spaces = 0;
        int written = 0;
        System.Text.StringBuilder sb = new(limit);

        foreach (char c in text)
        {
            if (c == ' ')
            {
                spaces++;
                continue;
            }

            if (spaces != index)
            {
                continue;
            }

            if (written >= limit)
            {
                break;
            }

            sb.Append(c);
            written++;
        }

        return sb.ToString();
    }

    /// <summary>
    /// 取第 <paramref name="index"/> 段并按十进制解析 —— 照抄 <c>sub_140319870</c>
    /// （收集第 <c>index</c> 段后 <c>atoi</c>；解析失败返回 0）。
    /// </summary>
    public static int ParseTokenInt(string? text, int index)
    {
        string token = ExtractToken(text, index, MaxTargetNameLength);
        return int.TryParse(token, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out int value)
            ? value
            : 0;
    }

    // ================================================================
    //  四、回帧构造
    // ================================================================

    /// <summary>通知帧首字节 —— <c>0xC1</c>。</summary>
    public const byte NoticeMarker = 0xC1;

    /// <summary>通知帧子码 —— <c>0x0D</c>。</summary>
    public const byte NoticeSubCode = 0x0D;

    /// <summary>通知帧正文偏移 —— 13 字节（NUL 后保留三字节尾部填充）。</summary>
    public const int NoticeHeaderLength = 13;

    /// <summary>
    /// 构造 0x0D 通知帧 —— 照抄 <c>sub_1403EB490</c> 的帧体。
    ///
    /// <para><b>布局</b>（<c>[1]</c> = 总长，与原版三个已知帧交叉坐实）：</para>
    /// <code>
    /// [0]      0xC1                       （原版 v17 = -63）
    /// [1]      正文长度 + 17               （原版 v18 = n255 + 17）
    /// [2]      0x0D                       （原版 n13 = 13）
    /// [3]      通知类型 a3                 （原版 v20 = a3）
    /// [4]      通知子型 a4                 （原版 v21 = a4）
    /// [5]      0x00                       （原版结构体对齐填充）
    /// [6..7]   int16 a6                   （原版 v22）
    /// [8..11]  int32 a7                   （原版 v23）
    /// [12]     a8                          （原版 v24）
    /// [13..]   正文（GB2312 编码）+ NUL + 3B 零填充
    /// </code>
    /// </summary>
    /// <param name="text">正文。</param>
    /// <param name="noticeType">通知类型（GM 命令族原版恒传 1）。</param>
    /// <param name="noticeSub">通知子型（原版恒传 0）。</param>
    public static byte[] BuildNoticeFrame(string text, byte noticeType = 1, byte noticeSub = 0)
    {
        byte[] body = NoticeProtocol.EncodeText(text ?? string.Empty, 238);
        byte[] frame = new byte[17 + body.Length];

        frame[0] = NoticeMarker;
        frame[1] = (byte)(body.Length + 17);
        frame[2] = NoticeSubCode;
        frame[3] = noticeType;
        frame[4] = noticeSub;
        // [5] / [6..11] / [12] 原版恒为 0（GM 命令族调用点全传 0）
        // 三字节未初始化尾域在重写版统一清零，正文从 [13] 开始。
        body.CopyTo(frame, NoticeHeaderLength);
        frame[frame.Length - 1] = 0;
        return frame;
    }

    /// <summary>
    /// 构造「RUUD 变更通知」帧 —— 照抄 <c>sub_140324630</c> 尾部
    /// <c>sub_14048E280(v14, v18, Str2, 16)</c> 的帧体。
    /// <code>
    /// [0]      0xC1
    /// [1]      0x10 = 16（总长）
    /// [2]      0xD0
    /// [3]      0xF1
    /// [4..7]   int32 变更后的 RUUD 总额（原版 <c>*(_DWORD *)&amp;Str2[4] = n2000000000</c>，已按 2e9 钳制）
    /// [8..11]  int32 本次增量（原版 <c>v24 = v15</c>；Ex 袋支 <c>sub_140386AB0:262</c> 的 <c>v163[2] = v29</c> 同位同义）
    /// [12]     0x01
    /// [13..15] 0x00 00 00   （★ 原版只填 13 B 就按 16 B 发 ⇒ 尾 3 B 是栈残留；本仓统一清零）
    /// </code>
    /// <para>★ <b>2026-10-28 订正</b>：本函数此前把 <c>[4..11]</c> 当 <b>int64 总额</b> 写，
    /// 于是 <c>[8..11]</c> 恒为总额高位（&lt; 2^31 时恒 0）⇒ <b>增量字段永远是 0</b>。
    /// 两处一手都是「dword 总额 + dword 增量」：GM 支 <c>sub_140324630</c>
    /// （<c>v24 = v15</c> 先写、随后 <c>*(_DWORD *)&amp;Str2[4] = n2000000000</c> 覆盖低 4 B），
    /// Ex 袋支 <c>sub_140386AB0:260-262</c>（<c>v163[1] = 钳制总额 · v163[2] = 本次金额</c>）。</para>
    /// </summary>
    public static byte[] BuildRuudFrame(long ruud, int delta)
    {
        byte[] frame = new byte[16];
        frame[0] = NoticeMarker;
        frame[1] = 0x10;
        frame[2] = 0xD0;
        frame[3] = 0xF1;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), (int)ruud);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), delta);
        frame[12] = 0x01;
        return frame;
    }

    /// <summary>
    /// 构造「槽位删除通知」帧 —— 照抄 <c>sub_14031DB20</c> 内的
    /// <c>LOWORD(v29) = 1473; BYTE2(v29) = 40; BYTE3(v29) = i; BYTE4(v29) = 1;</c>。
    /// <code>
    /// [0] 0xC1   [1] 0x05（总长 5）   [2] 0x28（40）   [3] 槽号   [4] 0x01
    /// </code>
    /// </summary>
    public static byte[] BuildItemDeleteFrame(int slot)
    {
        byte[] frame = new byte[5];
        frame[0] = NoticeMarker;
        frame[1] = 0x05;
        frame[2] = 0x28;
        frame[3] = (byte)slot;
        frame[4] = 0x01;
        return frame;
    }

    /// <summary>
    /// 正文编码 —— 原版走 <c>vsprintf_s</c> + 区域设置代码页；本仓既有公告帧用
    /// <c>GB2312</c>（见 <see cref="LuaBridgeHost"/>），此处保持一致。
    /// </summary>
    private static byte[] EncodeBody(string text)
    {
        if (text.Length == 0)
        {
            return Array.Empty<byte>();
        }

        try
        {
            Encoding enc = Encoding.GetEncoding("GB2312");
            return enc.GetBytes(text);
        }
        catch (ArgumentException)
        {
            // 平台缺少 GB2312 代码页 ⇒ 退回 UTF-8（长度口径随之变化，仍自洽）。
            return Encoding.UTF8.GetBytes(text);
        }
    }

    // ================================================================
    //  五、分派器
    // ================================================================

    /// <summary>分派结果分类。</summary>
    public enum GmOutcome
    {
        /// <summary>正文不是 GM 命令（首字符非 <c>'/'</c>）—— 原版走普通聊天分支。</summary>
        NotCommand,

        /// <summary>命令词未在命令表里 —— 原版返 0，<b>不回帧</b>。</summary>
        UnknownCommand,

        /// <summary>命令开关关闭 —— 原版 handler 直接 return，<b>不回帧</b>。</summary>
        SwitchOff,

        /// <summary>命令已登记但本轮未实装 —— <b>不回帧</b>。</summary>
        NotImplemented,

        /// <summary>GM 等级不足 —— 原版回一条通知。</summary>
        PermissionDenied,

        /// <summary>找不到目标角色 —— 原版回一条通知。</summary>
        TargetNotFound,

        /// <summary>参数非法 —— 原版回一条通知。</summary>
        BadArgument,

        /// <summary>依赖的模型本仓尚未接线（原版无此态）—— <b>不回帧</b>，只记账。</summary>
        NotModeled,

        /// <summary>已执行。</summary>
        Applied,
    }

    /// <summary>分派结果。</summary>
    /// <param name="Outcome">结果分类。</param>
    /// <param name="Tag">命令 tag（未识别时为 0）。</param>
    /// <param name="Command">命令词。</param>
    /// <param name="Detail">可读细节（用于日志 / 自测断言）。</param>
    public readonly record struct GmDispatchResult(GmOutcome Outcome, int Tag, string Command, string Detail)
    {
        /// <summary>是否已执行成功。</summary>
        public bool Applied => Outcome == GmOutcome.Applied;
    }

    /// <summary>
    /// 解析命令正文 —— 拆出「命令词」与「参数串」。
    ///
    /// <para>照抄 <c>sub_140319C30</c> 头部：</para>
    /// <code>
    /// Str = 第 0 段（≤31 字符，<b>含前导 '/'</b>）
    /// v6  = sub_140319A10(Str)      // 小写化 + 查表 ⇒ tag
    /// 参数串 = (正文[strlen(Str)] == ' ') ? 正文 + strlen(Str) + 1 : 正文 + strlen(Str)
    /// </code>
    /// </summary>
    /// <param name="line">客户端聊天帧正文（原版位于帧体 +13）。</param>
    /// <param name="word">输出：命令词（小写，含前导 '/'）。</param>
    /// <param name="args">输出：参数串（第一个空格之后的全部）。</param>
    /// <returns>首字符是 <c>'/'</c> 且能取出命令词 ⇒ true。</returns>
    public static bool TryParseCommandLine(string? line, out string word, out string args)
    {
        word = string.Empty;
        args = string.Empty;
        if (string.IsNullOrEmpty(line) || line[0] != CommandPrefix)
        {
            return false;
        }

        int end = line.IndexOf(' ');
        string head = end >= 0 ? line[..end] : line;
        if (head.Length > MaxCommandWordLength - 1)
        {
            head = head[..(MaxCommandWordLength - 1)];
        }

        word = head.ToLowerInvariant();
        args = end >= 0 ? line[(end + 1)..] : string.Empty;
        return word.Length > 1;
    }

    /// <summary>
    /// 统一分派 —— 原版 <c>sub_140319C30</c> 的等价骨架：
    /// 取词 → 小写 → 查表 → 命中 case → 走该命令的门序与 handler。
    /// </summary>
    /// <param name="context">分派上下文。</param>
    /// <param name="line">客户端聊天帧正文。</param>
    public static GmDispatchResult Dispatch(GmCommandContext context, string? line,
        Func<string, GmCommandSpec?>? resolveWord = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!TryParseCommandLine(line, out string word, out string args))
        {
            return new GmDispatchResult(GmOutcome.NotCommand, 0, string.Empty, "正文首字符非 '/'");
        }

        GmCommandSpec? spec = resolveWord is null ? FindByWord(word) : resolveWord(word);
        if (spec is null)
        {
            return new GmDispatchResult(GmOutcome.UnknownCommand, 0, word, "命令词未登记");
        }

        if (!spec.Implemented)
        {
            return new GmDispatchResult(GmOutcome.NotImplemented, spec.Tag, word,
                $"命令已登记（tag {spec.Tag}）但本轮未实装：{spec.Note}");
        }

        GmCommandContext.GmCommandSettings settings = context.SettingsOf(spec);
        if (!settings.Switch)
        {
            return new GmDispatchResult(GmOutcome.SwitchOff, spec.Tag, word,
                $"命令开关关闭（配置键 {spec.ConfigKey}Switch）");
        }

        if (!CheckGameMaster(context.GameMasters, context.IssuerAccount, context.IssuerName,
                settings.GameMasterLevel))
        {
            context.ReplyToIssuer(GmMessageId.PermissionDenied);
            return new GmDispatchResult(GmOutcome.PermissionDenied, spec.Tag, word,
                $"GM 等级不足（要求 {settings.GameMasterLevel}）");
        }

        return GmCommandHandlers.Execute(context, spec, args);
    }
}
