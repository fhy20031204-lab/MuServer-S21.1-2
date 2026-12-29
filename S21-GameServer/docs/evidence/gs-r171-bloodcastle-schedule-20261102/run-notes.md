R171 —— G-29 血堡排期数据生产者落地（2026-11-02）

== 立项起因：现场复核推翻了总账的一条前提 ==

总账 §一.3 与 EventSchedule.cs 的类型注释都写着：
  「S21 部署件里没有这份时间表（BC 的时刻来自各活动自己的 .txt，而该件不在仓库 ⇒ 时刻属证据缺口）」
GameServer.ini.example 的 [EventActivity] 段同样写着「No phase times are baked into the binary …
the per-activity .txt that holds them is not in this repository」。

2026-11-02 现场复核 = 反证：

1) 件**在**厂商包里，而且两份都有、逐字节全等：
   E:/MU单机/S21/奇迹s21/MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026/Data/Event/BloodCastle.dat
   E:/MU单机/S21/奇迹 S21-1-2/MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版/MUPAK/MUS2026/SERVER/Data/Event/BloodCastle.dat
   sha256(两份相同) = 17ad11fe78d6018d9b5a16a0f18c8810d51fdc2c801806bc1f1be939201f6e72
   size = 1,561 B / CRLF 55 行 / 纯 ASCII
   仓内 Data/Event/ 此前只有 EventMapEntryInfoManager.xml 一件 ⇒ 「不在仓库」说的是本仓没导入，
   不是厂商没有；总账把它写成「证据缺口」是把「没导入」和「没取证」混成了一件事。

2) 原生**确实**打开这个件：
   S21-GameServer/Data/GameServerInfo - Path.dat 第 77 行
       BloodCastle=Event\\BloodCastle.dat
   ⇒ 与 [PathInfo] 前缀拼接即 .\Data\Event\BloodCastle.dat，与其它 PathInfo 键同一规则。
   本仓因此走 GameServerConfig.ResolvePathInfo(pathInfoFile, "BloodCastle", …)，
   即「路径由原生同一个键给」，没有另起一条自造路径。

== 件面（一手 = 件内 // 列名行自己写的名字）==

节 0  //WarningTime NotifyTime EventTime CloseTime      ⇒ 5 / 1 / 15 / 4（分钟）
节 1  //Year Month Day DoW Hour Minute Second            ⇒ 12 行，日期四列全 *
      01:06 02:00 04:00 06:00 08:00 10:00 13:00 15:03 16:00 18:00 20:00 22:00
节 2  //Level ExperienceTable1 ExperienceTable2          ⇒ L0..L7
      20000/5000 50000/10000 80000/15000 90000/20000 100000/25000
      110000/30000 120000/35000 130000/40000
节 3  //Level MoneyTable1 MoneyTable2                   ⇒ L0..L7
      20000/10000 50000/25000 100000/50000 150000/80000 200000/100000
      250000/120000 300000/140000 350000/160000   （行内空格与制表符混用）
节 4  //Level GateNpcLife StatueNpcLife                  ⇒ L0..L7
      65000/150000 105000/205000 145000/260000 185000/325000 225000/400000
      265000/480000 305000/565000 345000/650000

同一格式在 sibling 件里通用（实测 DevilSquare.dat / ChaosCastleSurvival.dat /
CastleDeepEvent.dat 都是「节号行 + // 列名行 + 值行 + end」），所以读者做成
无类型的 SectionDataFile，列语义由各活动自己的表类钉死。
注意节号**没有**全局语义：CastleDeepEvent 的节 0 就是排期，而 BC 的排期在节 1。

== 伪码锚点（仓内 ida_pseudo/GameServer_pseudo 现读）==

sub_1402D0610 = CBloodCastle::SetState_EMPTY（shard_013）
  遍历 a1+13656..13664 的 28B(=7 dword) 条目，逐条
      sub_140439110(&sched, e[0], e[1], e[2], e[4], e[5], e[6], e[3])
  ⇒ 槽布局 [0]Year [4]Month [8]Day [12]DoW [16]Hour [20]Minute [24]Second
  与 BC 节 1 的七个列名**逐位一致**；随后
      Time1 = min(未来时刻)；*(_DWORD*)(a2+12) = 剩余秒；(a2+16) = 开启时刻
      "[Blood Castle] (%d) Sync Start Time. [%d] min remain"
  —— 本仓 EventSchedule.TryNextStart / MinutesRemaining 就是这条的等价物。

sub_140439110 = CScheduleManager 入槽（shard_016，11,416 字符）
  通配哨兵是 **-1**：year==-1 ⇒ 取当年(localtime)、month/day==-1 ⇒ 取 1、h/m/s==-1 ⇒ 取 0；
  越界则 sub_1401AC390 报 HRESULT。

sub_1402D5D50（shard_013，75,912 字符）
  用 j_strcmp 逐条比字面列名 "WarningTime"/"NotifyTime"/"EventTime"/"CloseTime"
  落 dword_148AAAE04 / E08 / E0C / E10，另有 "BotHide"→"Enabled"、"Schedule"→"Time"→"DoW"；
  取数用 strtol，"0x" 前缀走 16 进制基（⇒ 本读者同样支持 0x）。
  ⚠ 该函数读的是**具名节**形状，与 BC 的**数字节**形状不同族，因此不能据它反推 BC 装载器。

== 仍未闭环（如实登记，不冒认）==

① BC 排期向 a1+13656 的**写入者**不在伪码快照里：全库扫 "13656" 只命中读者
   sub_1402D0610 一处 ⇒ 与 G-02「装载器不在伪码快照」同一类缺口。
   因此「件里的 * 如何换成原生 -1 哨兵」这一步**没有一手证明**。
   本仓按**件自己的约定**把 * 解释为「该维不设约束」，并把它记成待证；
   没有假装与 sub_140439110 逐字等价。
② BC 件里**没有**战斗类型列（TryOut/SemiFinal/Final 三档是 ChaosCastleSurvival 节 1 的形状）
   ⇒ EventScheduleSlot.BattleType 取 UntieredBattleType=1 作「单一档」占位。
   该值只流向阶段日志与 EventActivityController.BattleType 内部状态，
   **不写进任何出站帧**（全库检索 BattleType 的读者仅 EventSchedule/GameServerHost.EventActivity
   /SelfTestEventActivity 三处）⇒ 对外可观测行为不受这个占位影响。
   一旦哪天有帧要吃它，必须先回原生取证。
③ 显式日期：本仓 EventScheduleSlot 只有「星期 + 时分」，没有「某年某月某日」这一维。
   件里三列全 * ⇒ 无损；一旦出现显式日期 ⇒ BuildScheduleSlots **丢槽并计 MalformedRows**，
   不静默降级成「每周重复」（自检有这一组的定向断言）。
④ CloseTime=4 只装载、未参与阶段推进 —— 本仓阶段机沿用「Duration 后 +1min Clean」，
   件里给的是 4 分钟收尾档。这一差已登记，未改判（改判要同时复核原生 SetState CLEAN 的边界）。
⑤ NotifyTime=1 同样只装载不消费 —— 它该触发哪条广播未取证，不猜。
⑥ 节 2/3 的「经验/金币对」只证**件里按 L0..L7 给了这两组数**，本仓**不裁定**它是完场发还是场内击杀发
   （件里只有列名，两侧的读者都不在伪码快照）。G-29 说的「完场 SpecialValue 奖励」是另一条机制
   （选袋 / 并栈 / Gremory 兜底 + DS 0xEC/01 持久提交），**不能**因这两节入库而宣告结案。
   同理节 4 的 Gate/Statue 耐久只是装载，血堡战斗面（门像/守护神/ClearMonster 那 200 槽）仍未接。
⑦ 交付态默认仍未打开：GameServer.ini 出厂没有 [EventLoop]/[EventActivity] 段，
   部署件 Event.dat 里 BloodCastleEvent 缺键 ⇒ 值 0 ⇒ EventEnableGate 判关 ⇒ 现网恒 Blank。
   「时刻终于有生产者」≠「血堡在生产上开着」——后者要的是运营把开关打开 + 真客户端验收。

== 代码落点 ==

src/SectionDataFile.cs              新增：无类型分节件读者（节号/列名/end/通配/0x）
src/BloodCastleEventTable.cs        新增：BC 节 0..4 类型化读面 + BuildScheduleSlots
src/GameServerConfig.cs             BloodCastleDataPath（属性 + ini 键，兜底候选）
src/GameServerHost.cs               装载期走 [PathInfo] BloodCastle 键读件并 Install
src/GameServerHost.EventActivity.cs  LoadEventActivity：ini 无 Schedule ⇒ 件侧排期；
                                     ini 未写 StandLeadMinutes ⇒ 件侧 WarningTime
src/SelfTestEventActivity.cs        VerifyBloodCastleSectionFile()（读真件，非内嵌副本）
src/IntegrationSelfTest.EventActivity.cs  RunBloodCastleFileScheduleTestAsync()
src/IntegrationSelfTest.cs / src/Program.cs   台架注册
src/MuServer.GameServer.csproj      Data\Event\BloodCastle.dat 随构建落 bin
Data/Event/BloodCastle.dat          权威包逐字节拷入（sha256 同上）
