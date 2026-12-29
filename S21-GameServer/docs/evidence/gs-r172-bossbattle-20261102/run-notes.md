R172 —— BossBattle 件面 + 入场 L78 门（2026-11-02）

== 为什么挑这一族 ==

总账 §二 G-29 把「活动闭环」整族列为 P0，但八族的**出厂态并不相同**。
现读 `Data/GameServerInfo - Event.dat`：

    BossBattleEventSwitch = 1        ← 槽 15945，八个 EventEnableFamily 开关里**唯一真有值的一个**
    BossBattleEventMinLevel = 800    ← 槽 15946
    BossBattleMaxUser = 6            ← 槽 15947

血堡（15857 `BloodCastleEvent`）在部署件里**没有这根键** ⇒ 值 0 ⇒ `EventEnableGate` 判关 ⇒ 现网恒 Blank。
⇒ 「出厂被允许开的那一族」是 BossBattle，不是血堡。而本仓从来没有 BossBattle 的件。

== 件在不在 ==

`GameServerInfo - Path.dat` 第 123 行：

    BossBattleEvent=Event\\BossBattleEvent.xml

两份厂商包同件、逐字节全等：

    S21/奇迹s21/MUDevs Emulator FULL_BASE_S21.1-2_13.03.2026/Data/Event/BossBattleEvent.xml
    S21/奇迹 S21-1-2/…/MUPAK/MUS2026/SERVER/Data/Event/BossBattleEvent.xml
    sha256 = 027fe963cfe3ebe7a0df72d880294c0efabe2ba2d763817bd016757370bdf91e（两份相同，2,912 B）

本仓 `Data/Event/` 此前只有 `EventMapEntryInfoManager.xml` ⇒ 件面为零。

== 件面（一手 = 件本体）==

根属性 `WarningTime=5 NotifyTime=0 EventTime=5 CloseTime=0`（分钟，与血堡节 0 的四个列名同名同序）

`<Schedule><Info Year="-1" Month="-1" Day="-1" DayOfWeek="-1" Hour="0" Minute="5" Second="0"/>`
 ⇒ 每日一场 00:05。**★ 这条顺带回证了 R171 挂的那条待证**：
 原生入槽函数 `sub_140439110` 的空槽哨兵是 **-1**（年 -1 ⇒ 取当年、月/日 -1 ⇒ 取 1、时分秒 -1 ⇒ 取 0），
 分节件 `BloodCastle.dat` 把同一维写作 `*`，而本件**直接写 -1** ⇒
 两种件形喂的是同一个哨兵，`*` ⇔ `-1` 不再是推测。
 七列名 Year/Month/Day/DayOfWeek/Hour/Minute/Second 也与 `CBloodCastle::SetState_EMPTY`
 （`sub_1402D0610`）遍历 28B 条目时递给 `sub_140439110` 的七个入参同形。

`<MonsterInfo>` 五只 Boss（Class 919 / 921 / 922 / 923 / 924，注释标的是各自的「复制母本」怪号）：
 `AppearProbability=10000`（万分比 ⇒ 100%）、落点 `X=124 Y=149`、`MaxLife=80000000`、
 `BonusLife=2000000` + `BonusPlayerCnt=3`、`LifeCicle=10`、`MonsterLevel=105`、
 `DamageMin=32760 DamageMax=36173`、`Defense=11503`、`ElementalDamageMin=4368 ElementalDamageMax=4545`。
 ⇒ `MaxLife/BonusLife` 按件面值必须落 **long**；本仓 `Monster` 记录头字段用 long，
    用 int 会在 8e7 这一档静默溢出（自检直接钉 80000000）。

`<RewardInfo>` 三条任务，未用奖励槽位件里显式写 **-1**：
 type 1（伤害）objective 1,000,000 → 10318×1 + 10350×1
 type 2（最高伤害）objective 1 → 10350×2
 type 3（最后一击）objective 1 → 10350×2
 三条 `ExpireDayCnt=7`。
 ⇒ 缺属性时同样落 -1，不折成 0：0 在物品号里是「物品号 0」另一个意思。

== 本刀落的行为码：入场腿 L78 ==

一手 = `sub_1401B4240`（shard_013，168 行）。券扫描命中之后第一道是

    if ( !dword_144CEFFB0 ) goto LABEL_9;

而 `LABEL_9` 是 `sub_14048E280(…, n0x658F, &v23, 8)` ⇒ **发 8 字节结果帧**，
此时 `HIDWORD(v23)` 还停在 `v23 = -47052607` 自带的 **-1**
（`struct.pack("<q", -47052607)` = `C1 08 32 FD FF FF FF FF`）。
⇒ 没有实例时原版回的是 **code −1**，不是沉默。

本仓此前在这一支 `StalledOnModel++` 然后**一帧不发**（注释写「停在这里，不猜」）。
那一条把「未建模」当成了「不回帧」，而这两件事在原版里不是一回事：
原版对每一次 0x8B/08 都回帧，只有前缀门（类型/连接态/关闭中/换服中）才裸 return。
⇒ 这是**对外可观测的行为差**，不是取证缺口。现按原生同形改为回 code −1 并计数 `NoInstanceReplies`。

`dword_144CEFFB0` 的写侧全库只 3 处（`sub_1401B2250` / `sub_1401B2490` ×2 / 读者 `sub_1401B4240`），
两支在不同相位里把旗**来回置 1/0**（`n30 > 0` 支置 1；`SetState STAND` 支在
`n3_2 = 2` 之后置 0 并把 `dword_144CEFFB4` 写 -1），「哪一相是 1」尚未逐相定案
⇒ 本刀不拿 `EventPhase` 猜一个映射，而是把它建成 **默认 false 的显式旗**
（`BossBattleEventInstance.InstanceLive`）。出厂态与原生出厂态同为「旗 0」⇒ 回 −1，判据站得住。

== 反证「不猜后面的档」==

新增台架 ⑦b：把 `InstanceLive` 强置 1 后再发一帧 ⇒ 下一道 L83 读的是
`sub_1404E2140(&unk_14468BC40, 44)` 之后的全局（`qword_148AAF1C0` / `qword_14329D040` 的 +8/+314 哨兵），
授权门本仓不复刻（G-33/39 同口径）⇒ 必须**回到沉默 + `StalledOnModel`**，
不得顺推 code 2 / −2 / −6。这条断言钉的是「补一格不等于往后猜一整排」。

== 已建但尚未接的容器（不是行为码）==

`BossBattleEventInstance` 还带那张 50 槽占用表（12B/条目、玩家号在元素内 +8、空槽哨兵 **> 0x658F**），
以及 `OccupiedCount`（= `sub_1401B2ED0(&n3_2)` 的等价读面）——
对应原生 L109 满员（`≥ dword_1444D4E1C` = `BossBattleMaxUser`，件里 6）与 L134/L145 的 **-4**。
**容器与计数先建好、门链接不上**是有意的：它们在原生次序里排在 L83 **之后**，
次序是判据的一部分（后面的门读的是前面门本该拦住的东西），不可前移。

== 仍未闭（登记，不冒认）==

① L83 授权门判据未取证 ⇒ 2 / −2 / −6 / −5 / −4 / 11 / 0 七档仍全部不可达。
② L104 那三把 Common 键（`dword_1444D4970` / `4984` / `4980`）——
   第八十轮已定案「静态全 0、全镜像零写引用」⇒ 一旦能走到 L104，**原版恒回 −6**
   （`!dword_1444D4984 || !dword_1444D4970` 短路在前）。
   这条不是待办，是一条已证的负结论：BossBattle 入场在未打补丁的原版里**本来就不能成功**。
   ⇒ 所以本刀不把 `GameServerConfig.RewardMasterLevelsEnabled`（默认 true）拿来当它的等价物放行，
     那会把「原版进不去」改写成「我们能进」，属于擅改协议。
③ L92 的档号来自 `sub_140209D60(&qword_144EA2908, obj, 5)`；仓内
   `EventMapEntryInfoManager.xml` 确有 `EventInfo ID="5"`（EntryLevel 0 / MinLevel 800 / 16 职业旗全 1），
   但按原生判据 `if (tier > Level + MasterLevel)` ⇒ 命中返 0、未命中返 -1，**两支都不大于等级**
   ⇒ 这一档在该件下**恒不触发**，真正的等级门槛在 ②。此结论只作登记，未接码（在 L83 之后）。
④ `MonsterInfo` 五只与 `RewardInfo` 三条**只有装载、没有生产消费者** ⇒ 按铁律算半条腿，
   不得读成「Boss 战能开」。
⑤ 件里 `NotifyTime=0` / `CloseTime=0` ⇒ 与血堡一样只装载不消费。

== 代码落点 ==

src/BossBattleEventTable.cs        新增：件面（根属性 / Schedule / MonsterInfo / RewardInfo）+ BuildScheduleSlots
src/BossBattleEventInstance.cs     新增：`dword_144CEFFB0` 等价旗 + 50 槽占用表 + OccupiedCount
src/BossBattleProtocol.cs          九档结果码常量（按实现体行序命名）+ `NoInstanceReplies` 观测位
src/GameServerHost.BossBattle.cs   L78 落地：无实例 ⇒ 回 code −1（此前是沉默）；L83 仍沉默但改口径记账
src/GameServerConfig.cs            BossBattleEventDataPath（属性 + ini 键）
src/GameServerHost.cs              装载期走 [PathInfo] BossBattleEvent 键读件
src/GameServerHost.EventActivity.cs TryBuildFileSchedule：件侧排期按**族**分派（血堡 / BossBattle），
                                    其余六族显式返回 false 并说明为什么（不拿「节号大概是这样」供时刻）
src/SelfTestBossBattle.cs          ⑥ 组：件面 + 旗/占用表（42 ⇒ 93 断言）
src/IntegrationSelfTest.BossBattle.cs  ⑦ 改为钉 −1 帧上 socket；新增 ⑦b 反证；⑨ 等式含六个出口
Data/Event/BossBattleEvent.xml     权威包逐字节拷入（csproj 的 `Data\Event\**\*.xml` 通配已覆盖）

== 附带收获：`CharacterCalcAttribute` 的 15-pass 台账被现码纠正 ==

本轮为「下一个缺口挑哪一条」去读 `.ida-mcp/_gs_calcattr_passes.md` 的 15-pass 表，并与
`CharacterRecalc.Recalculate` 现码逐条对，结果与**代码注释**冲突两处：

| 旧注释写「仍开」 | 现码事实 |
|---|---|
| `pass#5` | **已实装** = `Item380OptionApply.Apply`（`sub_1402B7F40`） |
| `pass#6` | **已实装** = `SocketItemOptionApply.ApplyFirst/SecondPhase`（`sub_14048C760`） |

而旧注释**漏列**了五条从来没实装的：`#1 / #3 / #8 / #10 / #12`。
⇒ 真实账是 **4 已装 + 11 未装**，不是「8 条待办」。已按现码同时改 `CharacterRecalc.cs` 的类型注释与
总账 G-43 行（用户口径：文档与代码不一致优先代码，顺手改文档）。

未装的 11 条按「叶子体量」排过的取数（一手 = 仓内 `ida_pseudo/GameServer_pseudo`，2026-09-05 快照）：

```
#1  sub_140457B80   2,293 字符   [SetItemOption][CalcSetItemStat]  写镜像 0x118..
#4  sub_140249B80   1,360        槽 +276/+278/+280 三 u16 → sub_1402499C0/140249CA0
#8  sub_1404103E0   —            [PentagramSystem][InsertOption]
#9  sub_140410F30   —            未定名
#10 sub_1402A86E0     386 → 叶子 sub_1402A8750  20,065（大师选项）
#11 sub_1402469A0     497 → 叶子 sub_140246A30   3,401（i_35 映射表）
#12 sub_140286D30   224 insns    [CalcEarringItemOption] Normal/Bonus 两表
#13 sub_1401A3A50   —            门 obj[666] ≠ 0
#14 sub_140019D90   —            门 obj[687] ≠ 0
#15 sub_140027AB0     386 → 叶子 sub_140028260   6,514
#3  sub_140457FA0   3,838        套装追加（另需 sub_140457D30 容器 + LegendaryItem SetType + n3_11）
```

★ 一条省工的实测：**#10 / #11 / #15 三个薄壳共用同一条槽门**，与已实装的 #2
（`sub_14039DD30`）逐字同形 ——

```c
for (i = 0; i != 12; ++i) {
    v = *(QWORD*)(obj + 1176) + 312 * i;
    if ( *(U16*)(v + 6) <= 0x2BFF && *(BYTE*)(v + 228) && *(FLOAT*)(v + 36) != 0.0 )
        leaf(a1, obj, v, a3);          // #11 额外加一条 *(BYTE*)(v + 261) 门
}
```

⇒ 迭代层本仓已经有（`ItemOptionApply` 就是这个形状），接这三条的真实工作量**全在叶子**；
其中 **#11 的叶子只有 3,401 字符**，是 11 条里「已定位 + 最小」的一条，且它写的
`obj+3336/3332/3328/3076/3068/3092/3164/924/928/280/288/292` 与
`CharacterRecalc.MasterDirectOptions` 已登记的偏移**高度重叠**
（3336/3332/3328/3076/3068/3092 都在那张表里）⇒ 容器侧多半已有。
`i_35` 映射表按 48B 节点、11 个 `i_2` 档 + `n0xA` 半字节索引寻址，**这张表的装载器尚未定位**
⇒ 接 #11 之前要先钉住 `i_35` 的来源，否则又会变成「只有机制没有数据源」。


== 追加（同轮）：#1 / #3 的阻塞点已定死，下轮别再重推 ==

对 `sub_140457B80`（#1 套装镜像 pass，2,293 字符）逐条查身份，结果：

| 伪码里的名字 | 身份 | 依据 |
|---|---|---|
| `i_66[136 * n]` | **就是 ItemTable 数组基 `dword_142C43B88`**，`[136*n]` = 表项 `+0` = 展平 itemID | 全库数十处同一惯用法（`sub_140378F90` / `140379040` / `140379080` / `1403790F0` / `140379130` / `140377EB0` … 全是「`*(i16*)(slot+6) <= 0x2BFF` 之后再 `i_66[136*n] <= 0x2BFF`」）；`ItemTable.cs` 表头已把 `+0` 定为展平 itemID ⇒ 两者只能同物 |
| `dword_142C43B8C[136 * n]` | 表项 `+4` = **XML `ItemGroup`** | `ItemTable.cs:55` 一手映射；`== 25` 即「套装组」门 |
| `n3_11[2 * n]` | **`ItemSetTypeTable`**（16B/项，`+0` Index、`+12` OptionIndex2） | `__int64*` 视角下 `[2*n]` = 字节 `16n` ✓；谓词「`Index <= 0x2BFF` 才算登记」与本类 `IsLinked` 逐字同形 |
| `6649..6652`（`(u16)(idx-6649) <= 3`） | Muun 四件 | 与 §1.8 `rec[260]` 五触发里的 `{6649..6652}` 同源 |
| 槽 `+226` | 卓越/socket 掩码字节（已有模型：`ItemOptionMaskExemptions` / `SocketItemTypeTable.IsRegistered` 同一张 `dword_144561B18`） | `(v7 & 0x33) != 0` 与 `(v7 >> 2) & 3` 两读 |
| `sub_14048C020(a1, slot) != 1` | 「该槽是**有真实 socket 的 socket 装**」⇒ #1 **跳过**它 | 体内就是 `dword_144561B18` 登记门 + `+203`/`+226`/`+255..259` 五槽循环调 `sub_14048C260`（本仓 `SocketItemOptionApply` 已引用同一个 `sub_14048C260`）⇒ 原料齐 |
| 数值 `v9` | `slot+227` 非 0 则取之，否则 `5 * ((slot+226 >> 2) & 3)` | 一手 L?；`+227` **写者未定位** |
| 档位 `v8` | 表项 **`+480`（dword 120）** = 套装 OptionAttr 码 | `0x142C43D68 - 0x142C43B88 = 0x1E0 = 480` ✓ |

★ 只剩**两个未知**挡住 #1（#3 的 `sub_140457D30` 撞同一批 + 还要 `dword_144C586B0` = `LegendaryItemTable` 的 SetType）：
① **表项 `+480` 是谁写的** —— `ItemTable` 自己的装载器 `sub_14038AB20` 里**没有 `v49[120]` 写点**，
   且 `0x142C43D68` 在整个 GS 伪码快照里**只出现 1 次**（就在 `sub_140457B80`）⇒ 写者未定位。
   首查方向 = `sub_140456BF0`（`SetItemOption.xml` 装载器，§1.8 行 21 已建模表本体）有没有顺手回写 ItemTable 表项。
② **槽 `+227`** 的写者（`+226` 有模型、`+228` = `EquipmentOccupiedFlag` 有模型，`+227` 没有）。

⇒ 这两条未定前**不落码**：#1 的数值直接来自 `+227`、档位直接来自 `+480`，
   拿「大概就是这个属性」去接重算 pass 就是把猜测当原版（本册 §〇 的判据）。

★★ **收口判定（同轮再查，别在第 3 轮重查）**：全 GS 伪码快照里 `unk_142C43D68`（ItemTable 表项 `+480`）
**只有 2 个读者、0 个写者** —— 读者 = `sub_140457980` 与 `sub_140457B80`（正好就是 §1.8 行 6
挂着未建的「① `sub_140457980` 未建模」与 G-43 的 pass#1），
而清场件 `sub_14038A9C0`（ItemTable 装载前的表项 memset）只把 `+480` **写 0**，
`sub_14038AB20`（ItemTable 装载器）体内**没有 `v49[120]` 写点**
⇒ 写者不在快照（与 IDA 要点 §四.13 的三类「库里没有」中的类①/类② 同形，
  也与 G-02「`sub_1402D49C0` 的装载器不在伪码快照 ⇒ 现在接线只会产出偏离原生的假实装，故不落码」同判据）。
⇒ **裁定**：#1 与 #3 **同因同批**，都卡在这一列的生产者上；先按 §六 R145 的离路
   （脱壳镜像内 x64 RIP-relative 扫描，找 `disp` 指向 `0x142C43D68` 的**写**指令，
   并按 `modrm/opcode` 分 `89`/`C7`/`F3 0F 11` 归类）把写者捞出来，再谈落码。
   在此之前，`sub_140457980`（§1.8 行 6 的 ①）也一并挂到同一个前置上，别各排一张。

★★★ **同轮补查（把「写者未定位」再收窄一步）**：
- `sub_140456BF0`（`SetItemOption.xml` 装载器，20,974 字符）体内**对 ItemTable 数组零引用**
  ⇒ 「SetItemOption 装载时回写 ItemTable 表项 +480」这条首查方向**证伪**。
- `sub_140457980` 的判据是 `*(DWORD*)&unk_142C43D68[136*n] != -1` ⇒ 该列的**空哨兵是 -1**，
  而清场件 `sub_14038A9C0` 只把 `+480` 当 **qword 写 0** ⇒ 写者必须在清场**之后**跑，
  且会显式写 -1 / 真值；这条把「找谁写」从「Item.xml 的某一列」改成了
  「装载序列里 ItemTable 之后的某张套装相关表」。
- 全快照对 `0x142C43D68` 的引用**总计 2 条、全是读**（`sub_140457980` / `sub_140457B80`）。
⇒ 下一步的**唯一有效路线**（IDA 通道当前对 GS 不可用，见 IDA 要点 §六 error 4）：
   按要点 §六「第五条离路」对 `dump/unpacked_GameServer.exe` 做 x64 RIP-relative 扫描，
   收 `target == 0x142C43D68` **以及** `target == 0x142C43B88 且 disp 前立即数/偏移含 +480` 的引用，
   按 modrm/opcode 分 `89`/`C7`/`F3 0F 11`（写）与 `8B`/`8D`（读/取址），
   再用伪码函数起点表归函数 —— **`.themida`(12.3MB) / `.boot`(7.7MB) 两段必须一起扫**，
   只扫 `.text` 会漏（要点 §六 明载此口径）。

★★★ **R173 前置侦察（同轮把上面那条「下一步」跑完，并推翻它自己的猜测）**

按要点 §六「第五条离路」对 `dump/unpacked_GameServer.exe` 做全段 RIP-relative 扫描
（`.text` + 7 个无名段 + `.themida` + `.boot` + `.SCY`，`target = VA + 4 + int32(disp)`）：

1. **`0x142C43D68` 在代码段零引用** —— 唯一命中落在数据段自身（`0x142c43d64`，是数组内容不是指令）
   ⇒ 上面「按 `0x142C43D68` 找写者」这条路**走不通**：字段不是被 RIP 直接引用的，
   而是 `lea rXX, dword_142C43B88`（ItemTable 数组基，全镜像 **99 个函数 / 105 处** 引用）
   之后用 **`+0x1E0` 位移**取的。这正是要点 §六 明载的那个口径坑（「按下标寻址的大偏移要放宽观察窗口，
   否则会误报无写点」）—— 我差点在它警告过的地方误报。
2. 改成「在 99 个装载基址的函数体里找 `disp32 = 0x1E0`」⇒ **命中集中在一个函数：`sub_14038AB20`，6 处**。
   而 `sub_14038AB20` **就是 ItemTable 自己的装载器**（§1.8 行 3）。
   上面写「`sub_14038AB20` 体内没有 `v49[120]` 写点」**是我 grep 错了变量名** ——
   伪码里那条写是 `v48[120] = strtol(...)`（三个分支各一条，`else ⇒ v48[120] = 0`）。
3. **该列的 XML 属性名 = `SetOptionStatType`**（装载器里三个分支都比这个串）。
   权威包 `Data\Item\item.xml` 实测出现 **3,053 次**，取值直方图
   `6:1155 · 0:777 · 4:713 · 1:191 · 3:147 · 2:70` —— 全部落在 `sub_140457B80`
   那个 `switch (0..6)` 的档位域内 ⇒ 列身份坐实，不是类比。
   ⇒ `i_66` = `dword_142C43B88`（ItemTable 数组基）**同时得证**：
   `i_66[136*n]` = 表项 `+0` 展平 itemID，`dword_142C43B8C[136*n]` = `+4` = `ItemGroup`，
   `unk_142C43D68[136*n]` = `+480` = `SetOptionStatType`，三者同一个 544B 步长。
4. 再查「谁写槽 `+227`」：全快照**只有一个读者群之外的写者 = `sub_140457980`**
   （`*(_BYTE*)(a2+227) = 0` 与 `= n0x2BFF_1` 两条）。
   ⇒ **§1.8 行 6 挂的「① `sub_140457980` 未建模」与 G-43 的 pass#1 是同一件事**，
   而且顺序固定：`140457980` 先算出 `+227`，`140457B80` 才有数值可加。
   两者都别在 #3 之前排，也别各排一张。
5. **`sub_140457980` 现在还不能落码** —— 伪码里 `switch (v12)` 的 `v12` 与 `v11`/`v13`
   **三条都没有赋值点**（Hex-Rays 把 `sub_140027870` 的多输出寄存器丢了）。
   它的档位式是 `v14 = (v11 != 1) + K`（K ∈ {0,2,4,6,8,10,12}）→ 查公式表 **type 2** 的 `v14` 行 →
   `sub_140309210(qword_148AAF2B0, format, *(a3+300))` 求值写进 `+227`；
   公式表与求值器本仓**已有且在生产**（`FormulaTable` / `FormulaEvaluator`，
   `EquipmentAggregator.cs:632/695` 就是消费者），缺的只是 `v11/v12/v13` 到底怎么来。
   ⇒ 下一刀的正确手段是**反汇编**该函数（`gs_ida.py decompile` 不吃 SAFE_MODE 门，
   或按要点 §十 的逐指令取操作数法），不是照这份 lossy 伪码硬写。
   硬写就是把「寄存器没显示出来」当成「值就是 0」。

⇒ 结论：G-43 的 #1/#3 与 §1.8 行 6 ① **合并成一条**，前置是「反汇编 `sub_140457980` 拿到
   `+227` 的档位算式」；`SetOptionStatType` 这一列已可安全入库（三个原生读者身份已证）。

---

## 七、R178（同日下一刀）反汇编把这条前置解掉并落码

### 7.1 手段与产物

`gs_ida.py script ../ida_db/s21/unpacked_GameServer.exe.i64 --py ../.ida-mcp/_r174_disasm_457980.py`
（★ 该 IDB 重建后**直开可用**：无 error 4、无租约残留、不复制进 `sessions\SID_*` —— IDA 要点 §六
的「GS 侧不可用」条目对本件过期）。两条实测坑记入要点：
`idautils.XrefsFrom` 的元素是 `xref` 对象 ⇒ 用 `xr.to`（**不是** `xr.to_ea`，`CodeRefsTo` 才返回 int）；
探针输出**必须自己落盘**，且落 `%TEMP%` 的 ASCII 路径（stdout 走 `gs_ida.py` 时被 GBK 解码打断过一轮）。

原始产物已随本档归档：`disasm_sub_140457980.txt`（508 B 全函数逐指令 + 出边 xref）与
`caller_sub_14037A450_decompiled.txt`（跳表七档实落点 + 唯一调用点所在函数的反编译）。

### 7.2 伪码丢掉的三个寄存器，逐指令还原

| 伪码符号 | 真实来源（地址） | 判据 |
|---|---|---|
| `v13` → 入参 `r9b` | 调用者 `sub_14037A450` 的 `v307` | `(a7 >> 2) & 3`，**豁免支与非法编码支恒 0**（`0x14037CEC2` 的调用点；`v307` 的三个赋值点在 `sub_14037A450` 内、与写 `a1+226` 同一段） |
| `v11` | `r11b` | `IsMasteryItem`：`0x1404579E4` 起内联展开 `(u32)ItemGroup <= 0x37` + `bt 8000020804C000h` —— 与本仓 `ItemTable.IsMasteryItem` 同一份字面量，只是不经 `sub_140379730` |
| `v12` | `dl` = `sub_140027870` 的 al | 本体只读表项 **+4**：`(&off_142C43B80)[68n+1]` = 数组基视角的 `544n` 记录，`HIDWORD` = ItemGroup ⇒ **ItemGroup ∈ {45,46,47,48,49,56}** |

### 7.3 档位算式（跳表 `jpt_140457A51` 七档实落点已核，不靠 IDA 的行尾注释）

```
入口： (u8)(v307 - 1) > 1  ⇒ return，**不写 +227**（v307 只认 1 / 2）
门：   index = *(i16*)(slot+6) ≤ 0x2BFF ∧ 表项 +0 ≤ 0x2BFF ∧ col = 表项 +480 ≠ -1
族门：  !mastery ∧ !family ⇒ *(u8*)(slot+227) = 0 并 return      ← ★ 在跳表之前
col 1..5 → K = 0,2,4,6,8      col 6 → mastery ? 12 : 10
col 0 → 0x140457B35（只日志）  col ≥ 7 → 0x140457B21（"Unk ItemOption"）
tier = K + (v307 != 1)
若 [base + 40*tier + 0x7D00] == -1 ⇒ 只日志（该档没配公式；0x7D00 = 40×400×2 ⇒ type 2）
否则 +227 = (u8)(int)sub_140309210(容器, 串, 表项 +300)      ← cvttsd2si 截断，不是四舍五入
```

★ **两个容易写反的点**（台架各钉一条）：
1. 族门在跳表**之前** ⇒ `col == 0` 的「只日志」支在权威包里不可达：实测 `stat 0` 的 777 行
   **全部**既非 mastery 也非族 ⇒ 它们全被「写 0」截走。（本刀首版就写反过，被自测当场判出。）
2. `tier` 的 `+1` 变体来自 **`v307 != 1`**（`setnz bl`），不是 `col` 的一部分；且 case 0/case 6 非 mastery
   支比的是 `v307 != dl` —— 那一支里 `dl == 1` 恒成立（否则已在族门返回）⇒ 是防御性死码，不照抄。

### 7.4 与真件的双向交叉印证（`Formula.txt` type 2 `//SetAddStatOption` 十四行）

| tier | 公式 | 命中它的真件簇 | 结果 |
|---|---|---|---|
| 0 / 1 | `%d/10` ` %d/5` | mastery ∧ col 1（ItemGroup 14，如 42 Bloodangel Sword，`Level` +300 = 150） | 15 / 30 |
| 6 / 7 | `%d/10` / `%d/5` | mastery ∧ col 4（ItemGroup 27，如 3106 Bloodangel Fairy Shield） | 15 / 30 |
| 10 / 11 | `%d/20` / `%d/10` | family ∧ col 6（ItemGroup 45/46/47，`Level` 150 / 340 / 360） | 7·15 / 17·34 / 18·36 |
| 12 / 13 | `(%d*0)+7` / `(%d*0)+15` | mastery ∧ col 6（ItemGroup 18，`Level` 恒 150） | **7 / 15** |

⇒ 常量档（12/13）与除法档（10/11）在 `Level = 150` 上**收敛到同一对 7/15**，
而 7/15 正是 MU 传统「套装加成档位」⇒ 这张档位表不是类比，是真的对上了。

### 7.5 落码与台架

`ItemEntry.SetOptionStatType`（表项 +480，装载器 `sub_14038AB20` 的 `v48[120] = strtol(...)`，
缺属性 ⇒ 0）· 新件 `SetItemOptionLevel.cs`（142 行，含 `OptionLevel(a3[8], 豁免)` 抽取）·
`ItemSlot.SetOptionStatLevel`（+227）· 接在 `ItemRecordDecoder.DecodeInto` 的 `+226` 支之后
（选角装载腿，生产在位）。台架 = `SelfTestItemOption.VerifySetItemOptionLevel`（55 条，
真 Item.xml 3,053 属性计数 + 9 行真表项三列 + type2 十四行 + 档位映射 + 真件金标 + 端到端两支 +
合成表项钉 col0/col7）。变异三刀逐个实测转红：去豁免 / mastery↔族互换 / 中和入口门。

### 7.6 仍未闭（不在本刀）

1. **消费者 `sub_140457B80`**（G-43 #1）：`switch(col)` → 镜像 `dword[70..74]`
   （1⇒70 · 2⇒71 · 4⇒72 · 3⇒73 · 5⇒74 · 6⇒70..73 SIMD 同加**且** 74），门 `(col+1)>1` ∧ `(槽+226 & 0x33)≠0`，
   加的是 `槽+227`（为 0 时兜底 `5*((槽+226>>2)&3)`）；但它还过一道 **`n3_11[2*idx]` 的 `dword[0] ≤ 0x2BFF`** 门
   —— 这张 16B 步长的表**身份未定**（`sub_140457D30` 还按 `dword[1..3]` 取三个选项号，像「物品→套装目录行」）。
   ⇒ 定它之前不落 #1。
2. **`ItemGroup == 25` 的命名疑点已排除**：`sub_140457B80` / `sub_140457D30` 都在
   `表项 +0 ≤ 0x2BFF ∧ ItemGroup == 25` 时**跳过**（排除式），与 `ItemTable.PentagramItemGroup = 25`
   同值同向 ⇒ 不是冲突，是「五角星件走自己那条属性腿、不吃套装档」。
3. ★ **新登一条 `+226` 争议**（主账 §二 已开行）：原版 `v26` 是三值分支（含「非法编码 ⇒ **0**」），
   本仓四子句写法只有「掩 / 不掩」两值。可复算反例：`a3[8] = 0x13` 与 `0x0F` 在「主码未登记」侧
   原版写 0、本仓写 0x13 / 0x0F。未擅改的理由与下一刀判据写在主账那一行 —— 关键未证点是
   「参数版 `sub_14037A450` 的 `a7`」与「25B 记录版的 `a3[8]`」是否同一条支（`sub_1403933B0` 中途有没有预处理）。



---

## 八、R179（同日续刀）#1 消费者落码：`n3_11` 的身份一查就结了

上一节末尾「仍未闭 ①」的前置是 `n3_11` 身份。用 `gs_ida.py script` 直开重建后的 GS IDB
（探针 `.ida-mcp/_r179_n311.py` → `S21-GameServer/.ida-runs/r179_n311.txt`）三行就定了：

```
NAME n3_11 = BADADDR                                  ← 它不是全局名，是伪码里的局部别名
0x140457c20  cmp dword ptr ds:rva qword_1445265D8[r15+rax*8], r12d    ; rax = 2*idx
```

⇒ `n3_11` ≡ **`qword_1445265D8`**（16 B/项、按主码下标）= 本仓**早已建成**的
`ItemSetTypeTable`（`SetItemType.xml`，`Index` + `OptionIndex0..2`，登记 1,356 行）。
同理 `sub_140457B80` 的另一道门 `sub_14048C020` = 本仓在位的 `ItemDurability.ExclorSetItemPacked`。
⇒ 这条「前置」其实一直有现成源，缺的只是**把它认出来**；教训写进要点 §六：
**伪码里的 `nN_MM` 型别名不能当全局用，必须回反汇编看它的基址寄存器从哪个 `rva` 来**。

### 跳表 `jpt_140457C8C` 的七档实落（逐条从反汇编读，不信 IDA 行尾注释）

| col | 落点 | 写哪里 |
|---|---|---|
| 1 | `0x140457C8E` | `add [rsi+118h]` = 镜像 dword[70] |
| 2 | `0x140457C96` | `add [rsi+11Ch]` = [71] |
| 4 | `0x140457C9E` | `add [rsi+120h]` = [72] |
| 3 | `0x140457CA6` | `add [rsi+124h]` = [73] ← **★ 3 与 4 的偏移是互换的** |
| 5 | `0x140457CC2` | `add [rsi+128h]` = [74] |
| 6 | `0x140457CAE` | `movdqu/paddd [rsi+118h]`（四路 = [70..73]）**再落入 case 5** ⇒ 五维全加 |
| 0 | `0x140457B35` 系（`(col+1)>1` 已先挡住）⇒ 不可达 |
| ≥7 | `0x140457CCA` default：日志 `Option Attr Unk`，`r9 = [rsi+8Eh]` = 角色名 |

`0x118..0x128` 与本仓 `CharacterAttributes.Add[0..4]` 同源（类首布局表），
且 `Add[i] - Bonus[i]` 会进 52B 重算通知帧 `[6+4i]` ⇒ 这条 pass 的效果**线上可见**，
台架因此既有 `Apply` 的字段级断言，也有 `Recalculate` 的差值断言 + 帧字段断言。

### 数据面副产物（台架逼出来的，不是设计出来的）

首版把 2053（col2 · Level 56）的期望写成 `56/10 = 5`、3703（col3 · Level 80）写成 `80/10 = 8`，
实跑判出 **3703 得 5、不是 8** —— 因为 `sub_140457980` 的**族门在跳表之前**：
col 1..5 在 `SetItemType.xml` 里登记的 391 件**全部**既非 mastery 也非族 ⇒ `+227` 恒被写 0 ⇒
消费者只能走 `5*((+226>>2)&3)` 的兜底值。把两条期望都改回 5，并另用**合成登记**
（`ItemSetTypeTable.Parse` 造一行 `Index=42`）补上「单镜像 + 非零 +227」那一格。
⇒ 结论：权威包里真正带非零 `+227` 的件全是 col 6（五维全加，值 = 7/15/17/34/18/36）。

### 静态真源收拢（一处改，两处受益）

`ItemSetTypeTable` 此前只由 `ItemDurability` 的私有字段持有（只喂 `+32` 支 A）。
新增第二个读者之后把它收拢成 `ItemSetTypeTable.Current/Install`，
`ItemDurability.InstallSetTypeTable` 降级成转发 ⇒ 三个装载点（Host + 两个台架）代码不变，
但两张表（`SetItemType` 与 `+32` 门）不会再各自演化。

### 仍开

**#3 `sub_140457FA0`**（套装追加）：经 `sub_140457D30` 容器 → 324 B 步长表 `off_1444D7420`。
`sub_140457D30` 读的 `n3_11` 现在已确认 = `ItemSetTypeTable`（它按 `dword[1..3]` 取三个选项号，
本仓 `TryGet(out option0/1/2)` 在位）⇒ 该刀只剩 `off_1444D7420` 一张表的身份待定。


---

## 九、R180 `+226` 两阶段结案（登记 → 反证 → 修）

R178 §7.6 第 3 条登记的「`+226` 谓词与原版不同形」，本轮用 25B 解码器的一手伪码
（`gs_fn.py 0x1403933b0`）结案。**答案不是「谁写错」，是两阶段写**：

```
sub_1403933B0(slot, record)                         ← 阶段一
  v12 = record[8];
  if ( ((v12 & 0x30) - 16) & 0xEF != 0             // bits4-5 != 01
    && (idx >= 0x2C00 || dword_144561B18[2*idx] > 0x2BFF)   // 没登记
    && (u16)(idx - 6644) > 3 && (u16)(idx - 6649) > 3 )  v12 &= 0xF;
  slot[226] = v12;                                   ← 与本仓 DecodeInto 四子句逐字同形
  ...（+255/+248/+260/+272/+276 各块都以这个值为准）...
  sub_14037A450(slot, idx, s[200], s[201], s[202], s[203],
                s[226],  ←★★ a7 就是阶段一的输出
                s[248], s[254], &s[255], s[260], &s[272], &s[276]);

sub_14037A450(... a7 ...)                            ← 阶段二（LABEL_57）
  exempt = (idx ≤ 0x2BFF ∧ 已登记) ∨ idx∈6649..6652 ∨ idx∈6644..6647
  A = (a7&3)∈{1,2} · B = (a7&0x30)==0x10 · C = ((a7>>2)&3)∈{1,2}
  v26/v307 = exempt ? (a7, 0)
             : (!A && !B) ∨ !C ? (0, 0)             ← ★ 本仓此前缺这一档
             : A ? (a7 & 0xF, bits) : (a7, bits)
  slot[226] = v26;      // 覆写
```

⇒ 三条推论全部落进代码与台架：
1. **阶段一没错**（本仓 `DecodeInto` 与原版逐字同形）⇒ R178 那条「四子句写法不同形」的猜测**被证伪**，
   缺的是阶段二；
2. **`v307` 的入参是阶段一的输出**，不是 `record[8]` 也不是终值 —— 三者在本分支下对 `bits2-3` 同值
   （阶段一只清 bits4-5），所以 R178 用原始 `a3[8]` 算出的档位**恰好等价**、无须回退；
   但 R180 仍改成显式喂阶段一值，把等价性从「推论」收成语义；
3. 阶段二会被**反复跑到**（穿卸/耐久/仓库/每轮重算都调 `ApplySlotDerivation`）⇒ 必须幂等，
   台架用 `for b in 0..255 × exempt{false,true}` 全输入循环钉住。

### 搬接线点带来的第二个收益

`+227` 的生产者原先接在 `DecodeInto`（只有选角解码路径会走）。原版挂在 `sub_14037A450` 内，
而本仓该函数的镜像是 `ItemDurability.ApplySlotDerivation` ⇒ 搬过去之后，
**商店买入 / 交易 / 掉落 / 仓库**这些「造出来」的件也开始产出 +227。

### 一条被现有不变量当场抓住的自伤

新写的端到端里我 `ItemTable.Install(items)` 没还原，污染了全局态，
下游 `CharacterSaveProtocol.ValidateRecord`（选存盘往返不变量）立刻抛
`Flag200/201/202 0→1`。真因不是产品缺陷：该测试原以 `ItemTable.Empty` 跑，
换成真表后 `ApplySlotDerivation` 按 ItemOption 目录**合法地**重写了那三个旗。
⇒ 改成「显式传表、不碰静态」即回绿；顺带证明这条不变量在替我们看门（登记它的价值）。

### 证据边界（不粉饰）

三套台架全绿 ⇒ **现有抓帧里没有一条 `a3[8]` 落在「非法编码 ⇒ 0」那一档**，
所以这一档由伪码 + 反汇编钉住、**尚无 live-original 独立复证**；
变异（摘掉清 0 行）实测转红，说明断言不是空转。将来若拿到相悖的真帧，以真帧为准回退。


---

## 十、R182 前置侦察：G-43 pass#4（Harmony）与 pass#12（耳环）的结构已取全，差的是实现

本轮不落码（两条都是多小时量级），但把**下一刀不必再逆一遍**的东西一次取完。原始产物已入本目录：
`disasm_sub_140249CA0_140249B80.txt`（逐指令 + 三个浮点常量）、`jumptables_harmony.txt`（跳表探针）。

### 10.1 pass#4 `sub_140249B80`（Harmony 精炼属性施加，75 insns）

两相调用点已钉死在重算引擎的原文里（`.ida-mcp/_gs_1404018B0.c`）：

```
L508  sub_140457B80(v31, v3);          ← pass#1，无相位参（R179 的接线位置由此二次确认）
L510  sub_14039DD30(v35, v3, 1);
L512  sub_140457FA0(v37, v3, 1);
L514  sub_140249B80(v39, v3, 1);       ← a3 = 1（第一相）
L516  sub_1402B7F40(v41, v3, 1);
L1746 sub_14039DD30(v263, v3, 0);  L1747 sub_140457FA0(…,0);
L1748 sub_140249B80(v265, v3, 0);      ← a3 = 0（第二相）
L1749 sub_1402B7F40(…,0);  L1750 sub_14048C760(…,0);
```

⇒ 与已实装的 #2/#5/#6/#7 同一套「先 1 相后 0 相」骨架，接进来时**照这两处插**，别只接一相。

**入参来源**：扫固定环 12 槽，读槽 `+276/+278/+280` 三个 u16（本仓 `ItemDurability.ReadSocketWords` 已是同一格的读者）。
逐字门的原语义 = 任一词 `!= -1` 且 `(词 & 0xF) != 0`；每次取 `(词 & 0xF)` 当**选项号**、`(词 >> 5)` 当**数值**
（★ 注意 bit4 被跳过，`>>5` 不是 `>>4`）。

**分类器 `sub_1402499C0(itemIndex)` → cat ∈ {0,1,2,3,4}**（伪码足够，不必反汇编）：
`idx < 0 ⇒ 0`；`0 ≤ idx < 2560 且 idx ∉ {2055, 2063}` ⇒ 查表项：`+0 ≤ 0x2BFF ∧ KindB(+12) ≤ 45
∧ bit(KindB) of 0x200000004002（= {1,14,37}）∧ Slot(+16) == 84 ⇒ 2`，否则 1；
`2560 ≤ idx < 3072` ⇒ 同门但 `Slot == 14 ⇒ 4`，否则 2；`idx ∈ {2055,2063} ⇒ 0`；
`3072 ≤ idx ≤ 6143 ⇒ 3`；其余 ⇒ 0。

**施加器 `sub_140249CA0(_, attrs, cat, optType, value, phase)`** 的臂（反汇编逐条，每条 1~4 指令 + `retn`）：
共享三常量已按 PE 直读取到 —— `dword_14083F938 = 5.0`、`dword_14083F9BC = 100.0`、`dword_14083FA50 = -5.0`。
公共档（`optType-1 ∈ {0,1,2,3,4,5,6,7,9,10,11}`）落 `attrs+280/284/292/920/840×4(SIMD)/3088/3096/3064/3212/…`；
case 10 的式子 = `(int)(((int)(attrs+364) + (float)(attrs+268)) * 5.0 / 100.0) + value`；
cat 2 / cat 4 各有专属子表（cat2 的 case 10 用 **-5.0/100.0** 且对 `+824/828/832/836` 是 **减**）；
cat 1 的 `optType==1` 等早退臂在反汇编里是 `jz def_…`（走 default 日志），**伪码把它渲染成跨 switch 的 goto**，
所以照伪码硬写会错 —— 这一条是本轮必须落反汇编的全部理由。

⚠ **本刀不下结论的地方**：四张跳表（`jpt_140249D26/140249DEA/140249F29/140249F9A`）的 `(cat, optType) → 目标`
还没逐格对上（探针里 `get_operand_value` 对 `(jpt-X - 140000000h)[rbp+rax*4]` 取到的是位移不是表址），
⇒ 下一刀先用 `idaapi.get_dref_from(mov_ea)` 取表址再逐格展开，**在对齐之前不要落码**。

### 10.2 pass#12 `sub_140286D30`（耳环，224 insns）—— 结构一次读完

* 扫的是**槽 237 与 238 两只耳环**（`312*(n+237)`；`+73950` 那条就是「槽 237 的 `+6` ≤ 0x2BFF」）。
* 表项门：`+0 ≤ 0x2BFF ∧ ItemGroup(+4) == 19` ⇒ 耳环族 = ItemGroup 19。
* 三张运行期表（都由 `EarringSystem.txt` 段建，本仓 `EarringSystemTable` 已有件但**键形不同**）：
  `i_42` = 主码 → 耳环季（16B 节点、键在 `+28`、值高 dword 在 `+36`），季号归一 `n8>=8 ? n8-8 : n8`；
  `i_45` = (季, 选项号) → 行（**12B 步长**：`+0` 季 / `+4` 选项 / `+8` 值），缺失打
    `[CalcEarringItemOption][Normal] Table Dont Have Info [EarringSeason:%d][OptionValue:%d]`；
  `i_44` = 季 → Bonus 行（**28B 步长**，三对 `(选项号, 等级)` 在 dword[2..7]），缺失打 `…[Bonus] Table Dont Have Info…`。
*  Normal 腿：每只耳环取槽 `+255..+259` 五字节，`0xFF` ⇒ 跳过该只；否则 `选项 = 字节 & 7`、`等级 = 字节 >> 3`。
*  Bonus 腿只在**两只耳环同季且 `槽+36 > 0.0`** 时进；且对第二只（`n2_1 == 1`）只放行
  选项号 `∈ {28,29,30,31}` ⇒ 防重复计入，这条最容易写漏。
* 施加器又是 `sub_1402870B0(...)`（与 pass#4 的施加器不同件）⇒ 耳环这刀还要再读一个 switch。

### 10.3 顺带查实：两个「登记理由」不准，已按现码改

`GameServerHost.cs` 注入处与 `CombatPipeline.cs:303` 原写「三元组槽号表在本仓**无写者**」/「CombatPipeline
尚无会话反查」——两条都不成立：会话反查早就有（`ResolveEffects = _objectTable.GetUser(idx)?.Session?.Effects`），
`ActiveSummonSlots` 也有三处生产**清除**调用（`GameServerHost.cs:5393` / `GameServerHost.EventActivity.cs:1148` /
`CustomJewelTable.cs:298`）；**真正缺的是「装」那一半 —— `TryActivate` 只有自检调用点**。
结论（武器门该留 null）不变，但理由要按现码说，否则会误导下一刀去接一个读到恒空的注入点。

## 十一、R183（2026-11-02）：pass #4 Harmony 落码 —— 上一刀登记的「四张跳表未对齐」是伪前置

### 11.1 跳表根本不用 dump

§10.1 留的话是「四张跳表 `jpt_140249D26/140249DEA/140249F29/140249F9A` 的 `(cat, opt) → 目标` 还没逐格对上
（探针里 `get_operand_value` 对 `(jpt-X - 140000000h)[rbp+rax*4]` 取到的是位移不是表址）」，并据此把落码推迟。
本轮两个动作都把它解了：

1. **反汇编文本里 IDA 已经把每格标注好了** —— 目标指令行自带
   `; jumptable 0000000140249DEA case 5` 这样的注释，`grep "jumptable 0000000140249"` 就是逐格映射。
   我上一刀只盯着「取表址」这一条路，忽略了标注本身。
2. 仍要交叉验证，因为 `HarmonyRefinementOption.xml` 的 Weapon/Staff 节各 11 行，而标注只给出
   `case 5 / case 11` 两格 —— 看着像「标注漏了」。于是按机器码关系
   （`lea r8, cs:140000000h` + `mov eax, (jpt_X-140000000h)[r8+rax*4]` + `add rax, r8` ⇒
   **表址 = disp32 + 0x140000000，目标 = 0x140000000 + 表项 u32**）把四张表 46 格全 dump
   （`.ida-runs/r183_jpt.txt`）⇒ 真相是 **编译器把相同的格合并到同一落点**：
   家族 1/2/4 的选项 1,2,3,4,6,7,8,10 指向同一批指令，**只有选项 5 与 11 按家族分叉**。
   ⇒ 「表里只有两格」是合并错觉。★ 这条判据值得记住：MSVC 跳表的格数 ≠ 唯一落点数，
   合并后的格在别的表的注释里也会露出（dump 里 `case 5` 那行同时是 `jpt_140249DEA` 的落点）。

### 11.2 参数映射只能用机器码 disp32，不能信 IDA 的 `arg_XX`

施加器 `sub_140249CA0` 是无栈帧叶子，IDA 把它的两个栈读打成
`cmp [rsp+arg_28], 0` / `mov ecx, [rsp+arg_20]`；驱动只往栈上写两格。
按 `arg_XX` 的字面偏移去算会得出「加数读的是四参影子槽 = 未初始化」这种荒谬结论。
真字节（`.ida-runs/r183_args.txt`）：

| 位置 | 字节 | 真实含义 |
|---|---|---|
| `0x140249C60` | `44 88 7C 24 28` | 驱动写 `[R+28h] = 相位旗`（六参位） |
| `0x140249C65` | `44 89 44 24 20` | 驱动写 `[R+20h] = 槽字 >> 5`（五参位） |
| `0x140249CA0` | `80 7C 24 30 00` | 施加器读 `[rsp+30h]` = `R+28h` = **相位旗 ⇒ 选链** |
| `0x140249CA5` | `8B 4C 24 28` | 施加器读 `[rsp+28h]` = `R+20h` = **档位 ⇒ 加数** |

反编译器签名同向印证：`sub_140249CA0(a1, a2=对象, a3=家族, a4=选项, a5=档位, a6=相位)`，
且体内第一句就是 `_mm_shuffle_epi32(_mm_cvtsi32_si128(a5), 0)`（把**档位**广播给 SIMD 支）。
⇒ **加的是档位值，不是 1**；链选择看相位。
★ 通用教训（已同步进 `文档/IDA_MCP新通道使用要点_2026-09-24.md`）：无栈帧叶子函数的
`arg_XX` 标签与真实 disp32 可以差 8，参数身份要用 `ida_bytes.get_bytes` 直接取位移。

### 11.3 家族判定与真件普查

`sub_1402499C0`（全文 60 行，`.ida-runs/r183_harmony_cat.txt`）的三支判据见
`HarmonyStatApply.CategoryOf` 的行内注释。用 `.ida-mcp/_r183_harmony_data.py` 对权威包
`Item.xml`（4,701 行）跑普查：

```
家族 1 Weapon = 325 件   （Kris / Short Sword / Crossbow 全系，KindB=1 · Slot=0）
家族 2 Staff  = 156 件   （Skull Staff 起 · 含 Basic Magic Book 2628 —— 书被打成法杖）
家族 3 Armor  = 2112 件  （3072 Small Shield 起）
家族 4 Book   = 0 件     ★ 全索引空间无一件 Slot == 14 ⇒ 该支在权威包里完全不可达
例外两支      = 2055 Bolt · 2063 Arrow（掩码 0xFFFFFFF7 只清 bit3 ⇒ 弩 2056..2062 不受影响）
KindB 实测域 = 0..12 ⇒ 位图 0x200000004002 里的 bit13/14/53 三支全死，实际等价于 KindB==1
Slot 实测域  = -1,0..10,236..238 ⇒ 魔数 84 与 14 一件都没有
```

⇒ 落码时家族 4 只能用**合成表项**钉（台架里 `Slot="14"` 的一行），并在总账登记「真件不可达」。

### 11.4 家族 ↔ XML 四节的三向互证（这张表不是类比）

1. **选项 5 的三个名字对上三个落点**：Weapon「Increase Damage」→ `movdqu [obj+348h]` 的
   840/844/848/852 四槽物理伤害；Staff「Increase Wizardry Damage」→ 824/828；Books
   「Increase Curse Damage」→ 832/836。三处都由 `GameObjectProperties` 的权威名（PhysiDamage\*/MagicDamage\*/CurseDamage\*）命名。
2. **Armor 节缺 Index 3 与 12**，而家族 3 的跳表里唯二「只打日志」的两格就是 `case 3 / case 12`
   （串 `HARMONY_OPTION_TYPE_ARMOR_INCREASE_NONE_3` / `_12`）。
3. **四节都有 Index 9「Increase Item Durability」**（Armor 是 10），而跳表里那一格全是 default
   —— 耐久不走属性面，与耐久链自洽。
4. **选项 11/13 的名字都是「5% of mana converted to …」**，对上三处 `mulss 5.0 / divss 100.0` 公式支。
   ★ Armor 的名字写「10% of mana to life」，机器码用的是同一枚 `5.0` ⇒ **文档与代码不一致，按代码**（已登记）。

### 11.5 台架当场判出的两处「按名字补」陷阱（两处都是我自己写的错预期）

1. **相位 0 的 `lea eax,[r9-2] / cmp eax,1 / jbe DEFAULT` 是无条件的**（不分家族），
   而相位 1 对家族 3 又只放行选项 1 ⇒ **Armor 的 Index 2「Increase Defense」整条 pass 打不到**，
   `NONE_3` 那格日志也是死代码（`NONE_12` 仍可打到）。首版台架按 XML 名字断言
   「opt2 → +0x3A4 Defense」⇒ 跑红。改成断言「两条相位都不写」并把这个不可达写进类注释与总账。
2. **`0xFFFF` 哨兵字会真的进施加器**（驱动只过滤 `字 & 0xF == 0`，而 `0xFFFF & 0xF = 15`），
   到表界才被丢回 ⇒ 计数器的 `OutOfTable` 会把未触及的哨兵字也算进去。
   台架里未用的字改写 `0`（选项 0 = 驱动不入口），并单独钉一条断言记录「哨兵会进表」这个事实。

### 11.6 接线位次

`CharacterRecalc.Recalculate`：`ApplyFirstPhase` 紧接 pass#1（只写镜像 `Add[]`，原版把它排在 #2/#3 之后，
那两条不碰 `0x118..` ⇒ 位次不可观测）；`ApplySecondPhase` 接在**派生重算之后、pass#5（380）之前**，
与原版 a3=0 序列 `14039DD30 → 140457FA0 → 140249B80 → 1402B7F40 → 14048C760` 同序
（★ 必须在派生重算之后：它要写的 328/360/364 每轮被那几行覆写，且它的公式族读的就是重算后的 364/268）。

## 十二、R184（2026-11-02）：pass #12 耳环落码 —— 顺带把 R183 的字段基址判错纠回

### 12.1 一手件与探针（三件都在本目录归档）

| 探针（`.ida-mcp/`） | 输出（`.ida-runs/` → 本目录） | 取到什么 |
| --- | --- | --- |
| `_r184_earring.py` | `r184_earring.txt`（22 KB） | 驱动 `sub_140286D30`（891 B）与施加器 `sub_1402870B0`（1,580 B）逐指令全文；32 格跳表 `jpt_140287142` 的**逐格标注**（`case 0/1/2/3/4` 是链式 `cmp` 前置，其余走表；`default case, case 25` ⇒ 25 与 default 合并，正是 R183 立的「格数 ≠ 唯一落点数」判据的第二次实证） |
| `_r184_earring_tables.py` | `r184_earring_tables.txt`（4.4 KB） | 三张运行期表全局（`qword_1471228E8` / `xmmword_147122910` / …）的**全部写者与读者**，并按写点邻域把日志串拉出来：装载器 `sub_1402865E0`（1,857 B，`EarringItemOption.txt` 五节）· 属性 pass `sub_140286D30`（两条 `[CalcEarringItemOption][Normal]/[Bonus] Table Dont Have Info` 日志支）· 造件侧 `sub_140287700`（`[EarringSystem][MakeEarringOptions] onTryCount:%d` / `ERROR RandomManager is Empy`） |
| `_r184_earring_args.py` | `r184_earring_args.txt`（11 KB） | 调用点与施加器体内**每一处栈相对访问的 raw bytes**（下条逐条引用） |

伪码快照对这两件依旧是 `goto` 汤，所以本轮全部按反汇编 + 字节落判据，与 R183 同一路线。

### 12.2 参数身份（raw bytes 逐条，`arg_XX` 标签一律不信）

```
0x140286F55  89 44 24 28      mov  [rsp+0D8h+var_B0], eax    ← var_B0 = R+28h（第六参）← 耳环物品 Level（槽+8）
0x140286F59  41 c1 e8 03      shr  r8d, 3                     ← 效果 = 字节 >> 3
0x140286F5D  44 88 64 24 20   mov  [rsp+0D8h+var_B8], r12b    ← var_B8 = R+20h（第五参）← 相位旗
0x1402870BA  80 7C 24 50 00   cmp  byte [rsp+50h], 0          ← 施加器读 R+20h ⇒ 第五参 = 选链
0x140287462  44 8B 44 24 58   mov  r8d, [rsp+58h]             ← 施加器读 R+28h ⇒ 第六参 = 公式实参
0x1402870B0  48 89 5C 24 10   mov  [rsp+arg_8], rbx           ← 把 rbx 溢出到 a1 影子槽 ⇒ a1 确实未用
```
（★ 驱动栈帧基是 `0D8h`，所以 IDA 的 `var_B0/var_B8` 换算回来正是 `R+28h/R+20h` —— 与施加器
`sub rsp,20h` 之后 `0x28+0x28 = 0x50`、`0x28+0x30 = 0x58` 两次读点完全对上。第二处调用点
`0x140287093 = 0f bf 4c 28 08`（`movsx ecx, word [rax+rbp+8]` = 取 `槽+8`）+ `89 4c 24 28` 是同一条腿的另一支。）

⇒ 签名定为 `sub_1402870B0(a1=未用, a2=对象, a3=效果, a4=量, a5=相位旗, a6=耳环Level)`。
★ **与 R183 的 Harmony 只差一格**：Harmony 的第五参是档位、第六参是相位；耳环的第五参是相位、第六参是等级。
两次都是「谁是被加的、谁是选链的」这类二义，**只能用 disp32 判**，同名 `arg_20/arg_28` 在两个函数里指向不同含义。

### 12.3 字节口径（这里判反了一次直觉）

`槽+255..+259` 五字节逐个：`0xFF` ⇒ 未镶跳过；**`字节 & 7` = 查表档位**（原版日志串里就叫
`OptionValue`，见 12.1 的 `[CalcEarringItemOption] … [OptionValue:%d]` —— 它是**查表键**不是效果号）；
**`字节 >> 3` = 效果**（跳表下标）。`shr r8d, 3` 的字节在 12.2 已钉住。
季数 = `std::map` 节点 `+0x24`（`mov rax,[rcx+20h]; shr rax,20h` = 「键在 +0x20、值从 +0x24」的取法），
再折 `n ≥ 8 ? n - 8 : n`（`lea ebx,[rax-8] / cmovl ebx,eax`）。
⇒ 档位只有 3 bit，**「档位 = 8」在真件面不可能出现**，所以 `//Earrings` 公式族最高只能吃到 `[7]`。

### 12.4 ★ 本轮真正的收获：ItemTable 消费者基址 = 数组首项 − 8

R183 落 Harmony 时把家族判定登记成「读 `KindA(+8) / KindB(+12) / Slot(+16)`」，
并据此普查出「Book 家族 0 件、`KindA` 魔数 84 无件」，写了两个「真件不可达」的结论。
本轮耳环的硬门是 `ItemGroup == 19`，而权威包真耳环实测
`ItemGroup=19 KindA=77 KindB=1 Slot=238(左)/237(右)` —— 按 R183 的口径**一个都配不上**。
回到字节重判：544 B 记录的消费者基址是 `off_142C43B80`，**比数组首项 `dword_142C43B88` 低 8 字节**，所以

| 消费者写法 | 表项真实偏移 | 字段 |
| --- | --- | --- |
| `[rdx+8]` | +0 | 展平 itemID（清场件 `sub_14038A9C0` 写 `0x2C00` = 「未装载」⇒ 这一格身份铁证） |
| `[rdx+0Ch]` | **+4** | **ItemGroup** |
| `[rdx+10h]` | **+8** | **KindA** |

⇒ `sub_1402499C0` 读的是 **ItemGroup 位图 + KindA 魔数**。连带普查订正：`ItemGroup` 真值域 0..58 里
只有 {1,14} 进得了 Harmony 位图，`KindA` 的 84 与 14 **都有真件**（2090 Entro Magic Gun / 2581 Book of Samut）
⇒ **Book 家族 = 权威包 14 件、Staff 低段支真件可达**，R183 的两条「真件不可达」作废。
判据写法已抽象成 IDA 要点 §六 的新行（**字段身份要用「同一函数的另一处硬门 + 权威包真件值」双向对齐；
「某家族普查 0 件」先怀疑自己的偏移**）。

### 12.5 落码结构与照抄点（不优化的地方是原版的，不是我的）

- `EarringStatApply.Scan(phaseOne,…)`：Normal 腿**两只都跑**（季数不同不拦 Normal，同季只影响 Bonus 旗）；
  Bonus 腿旗 = 「第二只同季 ∧ 第二只 `槽+36 > 0`」∧ `季 ≤ 8`，再对**两只**都发腿，
  但 `i == 1 && 效果 ∈ [28,31]` ⇒ `GuardSkipped++` 跳过（防公式腿重复计入）。
- Normal 门比 Bonus 门多两条（`(u16)码 < 0x2C00` 与符号检查）⇒ 两个门写成两个函数、**不合并**，照抄。
- 32 格落点见 `EarringStatApply.cs` 类注释的表；效果 7/22/23/27/31 含**百分比**运算
  ⇒ 整 pass 走 `ObjectContributionLedger.ApplyOrdered`（普通差值账本会让百分比每轮复利）。
- 两相位各用自己的账本键（`PhaseOneKey`/`PhaseTwoKey`，同 `ItemOptionApply` 口径）：
  共用一键时相位 0 会把相位 1 的贡献当「上轮」退掉。
- 镜像五维 `0→+0x118 · 1→+0x11C · 2→+0x124 · 3→+0x120 · 4→+0x128` ⇒ **2↔3 又是互换的**，照抄。
- 相位 0 对 `效果 ≤ 4` 与 `效果 == 24` 直接 return（24 = 五维全加，只在相位 1 生效），
  ★ 这条 return 必须排在「无承载点 `NoTarget` 门」**之前**，否则计数归类错位（本轮实测踩过）。
- 公式族 `dword_148AAF2B0 + 0x23280 + 40*量` ⇒ 下标 = `量 + 400×9` = `Formula.txt` **type 9 `//Earrings`**；
  同一函数 `[FormulaAlgorithm][GetFormulaInfo]` 日志支硬编码 `r8d = 9` 二次确认；先挡 `量 > 0x18F`。

### 12.6 台架（`SelfTestEarringOption.cs`，333 行）判出的四处「按名字补」陷阱

1. **公式表要在断言之前装**：本仓 `FormulaTable` 是运行期装载件，台架先装真 `Formula.txt` 再跑，
   否则 type 9 全空 ⇒ 公式腿静默不写，看起来像「实装没生效」。
2. `Effect(5,2)` 实得 **42**，不是按 XML 名字推的 45。
3. **同季也会开 Bonus 腿**（不是「只有跨季才走」）：`pairStats.Applied == 4`、`Add[0] == 43`；
   跨季组只钉 `NoTarget == 2`。
4. `slot.Level` 必须真的传进施加器：漏传时公式腿算出 60、传对是 660 ⇒ 这一格差异是「参数身份判错」的哨兵。

### 12.7 变异三刀（逐刀实测转红，`tools/gs_mutate_check.py`）

| 刀名 | 改了什么 | 红在哪条 |
| --- | --- | --- |
| `kindb` | 把 `HarmonyStatApply.CategoryOf` 的 KindA 支退回 R183 的 KindB 写法 | 「2090 Entro Magic Gun（KindA 84，index<2560）走低段支判成 Staff」 |
| `swap` | 耳环镜像 2↔3 落点互换回「不互换」 | 五维条（Ene/Vit 差值） |
| `skipguard` | 摘掉 Bonus 腿第二只的公式效果守卫 | `formulaStats.GuardSkipped == 1` 且 `Applied == 5` |

### 12.8 复跑与簿记

`dotnet build -c Release` 0 警 0 错；`--self-test` **11,336**（R183 的 11,296 ⇒ +40）；
`--golden-test` 31/32（同一条已登记偏差，未新增未消失）。
新件 `EarringStatApply.cs`（526）/ `SelfTestEarringOption.cs`（333）；
`HarmonyStatApply.cs` 467⇒482（字段口径订正 + 注释），`CharacterRecalc.cs` 741⇒748（#4/#12 两相位接线），
`EarringSystemTable.cs` 122⇒158（`TryGetExtra` / `TryGetBonusRow` 保序线性首中，不排序不建索引）。
零引用仍 454：`EarringSystemTable.Probabilities` 是**既有**零读者项，12.1 的 xref 已定它的读者在造件侧
`sub_140287700`（快照内调用者 `sub_1401CA480` / `sub_1401CD7B0` / `sub_14034B160`）⇒ 属 G-02 造件链前置，不是本 pass 的漏。
门收编：`gs_func_index.py --build` 前 `cp` 备份 ⇒ 登记表 1,513⇒1,514（新增 `0x1402870B0` 一行）；
`preflight.py` **17 绿 / 1 红**，唯一红的 `G10` = 并行 DS 轮那件未跟踪的 `Program.Residue9152.cs`（与 §十一 收口时登记的同一条，
DS 在范围外 ⇒ 不代跑）。★ 本轮把「回写文档 ⇒ 再跑 `--build` ⇒ 再跑门」这个次序补记为收口规矩：
先 `--build` 再改文档，G8 会因为文档里新写的地址反着红一次（R183/R184 两轮都踩在同一处）。

### 12.9 剩八条 pass 的前置（下一刀入口）

#3 `sub_140457FA0` 只差 `off_1444D7420`（324 B）表身份；#8 `sub_1404103E0` / #9 `sub_140410F30` Pentagram 两 pass；
#10 `sub_1402A86E0→sub_1402A8750`（大师选项叶子 20,065 字符）；#11 `sub_1402469A0→sub_140246A30`（`i_35` 映射）；
#13 `sub_1401A3A50`（门 `obj[666]`）；#14 `sub_140019D90`（门 `obj[687]`）；#15 `sub_140027AB0→sub_140028260`。
★ 三条薄壳（#10/#11/#15）共用同一条槽门（`u16@+6 ≤ 0x2BFF ∧ byte@+228 ∧ float@+36 ≠ 0`，12 槽 312 B 步长），
工作量在**叶子**不在迭代。

## 十三、R185（2026-11-02）：pass #3 的前置**当场解掉** —— `off_1444D7420` 的身份、记录布局与施加器全案

★ 本轮是取证刀（不落功能码），因为盘满把工程节奏打断（见 13.4）。上一节写的「#3 只差 `off_1444D7420`（324 B）表身份」由本轮结掉，且把 #3 的**整条调用链**取到可以直接照着写码的粒度。

### 13.1 表身份：`CSetItemOption` 静态单例（不是堆表）

一手字节（探针 `.ida-mcp/_r185_setextra.py` → `.ida-runs/r185_setextra.txt`，已归档本目录 `r185_setextra.txt`）：

```
0x1444d7420 name=off_1444D7420   bytes=48e5834001000000   ← qword = 0x14083E548
名字表里 0x14083e548 = ??_7CSetItemOption@@6B@             ← MSVC vftable 符号
```

⇒ `off_1444D7420` 是 **`CSetItemOption` 对象的首槽（vftable 指针）**，对象是 `.bss` 里的静态单例；
记录数组从对象 **+8** 起，**1000 条 × 324 B**（`dword_1444D7428[81*i]` 与 `&off_1444D7420 + 324*i` 是同一处，
差 8 字节 —— 与 R184 那条 ItemTable 陷阱同族，本轮再次靠字节而不是靠 IDA 命名判定）。
清场件 `sub_1400086B0`（53 B，注册进 `sub_1404FFDC0` 的初调表）只写 `对象+8+324*i = -1` ⇒ **+8 那条 dword 是「装载了没」的自校验位**。
装载器 `sub_140456BF0`（35,852 B）的一手串把 schema 钉死：`SetItemOption` / `Option%d_%d` / `Value%d_%d` /
`FullOption%d` / `FullValue%d` / `Legendary_FullOption%d` / `Legendary_FullValue%d` / `Error - %s file load failed! (%s)`。
★ 本仓 **数据面早已在位**：`src/SetItemOptionTable.cs`（R140 批次，1000 行 × `Slots[12] / Full[10] / Legendary[10]`），
权威包 `Data/Item/SetItem - Settings/SetItemOption.xml` 实测 1,000 行、`Index` 域 0..999 全覆盖。⇒ **#3 缺的只有消费腿**。

### 13.2 记录布局（三处偏移全部由一手取数指令定死）

| 记录内偏移 | 内容 | 证据 |
| --- | --- | --- |
| +0 | 未用（装载器不写） | `sub_1400086B0` 只写 +8 |
| **+8** | 自校验的套装编号（`Index`），未装载 = −1 | `if (*(((_DWORD*)v10 + 2)) == n0x3E7` |
| **+76 + 16·k**，k=0..5 | 6 个「件数组」档位，每档 **两对** `(选项, 量)` = `+76/+80` 与 `+84/+88` | `sub_140457FA0` 的 `*(_DWORD *)&v10[16 * v12 + 76]` / `+80` / `+84` / `+88` |
| **+172 + 8·i**，i=0..9 | 10 对 `Full*`（集齐整套才加） | `*(_DWORD *)&v10[8 * i + 172]` / `+176` |
| **+252 + 8·j**，j=0..9 | 10 对 `Legendary_Full*`（传说套才加） | `*(_DWORD *)&v10[8 * j + 252]` / `+256` |

档位计数件 `sub_1404578D0(index)`（164 B）= 「这条记录里有多少档至少填了一对」，只查 6 档的
`+76/+84/+92/+100/+108/+116`（dword 序 17/19/21/23/25/27/29/31/33/35/37/39 相对 `对象+8`），最多返回 6。
⇒ **入口条件 = `件数 − 1 == 已定义档数`**（`v11 = *(node+32) - 1` 与 `sub_1404578D0` 相等才走 Full/Legendary 腿）：
数据里定义了 2 档的套，穿 3 件 ⇒ 先加第 1、2 档，再补 Full；穿 2 件 ⇒ 只加第 1 档。
★ 这条等式是原版行为，**不能改成 `>=`**（改了就是「比原版更能加」）。

### 13.3 取数腿 `sub_140457D30`（`[GetSetItemOptionIndex]`，609 B）逐门与**方向已由字节定死**

12 槽 × 312 B（`imul rdi, r14, 138h` + `[r13+498h]` = 背包基址）逐槽：

| 字节位置 | 判据 | 不过 ⇒ |
| --- | --- | --- |
| `0x140457D71` | `movsx rbx, word [槽+6]`；`cmp bx, 2BFFh` `ja` | 跳过该槽 |
| `0x140457D82` | `sub_14048C020(槽) == 1`（= 本仓 `ItemDurability.ExclorSetItemPacked`，在位） | 跳过 |
| `0x140457DA2` | `ItemTable[件码].Index ≤ 0x2BFF` **且** `dword_142C43B8C + 544·件码 == 0x19` | 跳过 ⇒ ★ 这里的 `+0Ch` 正是 R184 订正后的**表项 +4 = ItemGroup**，判的是 `ItemGroup == 25` |
| `0x140457DC3` | `(u16)(件码 − 0x19F9) ≤ 3`（6649..6652 四件排除） | 跳过 |
| `0x140457DD0` | `byte[槽+0E2h]（=+226）& 0x33 != 0` | 跳过 |
| `0x140457DE0` | `byte[槽+0E4h]（=+228）!= 0` | 跳过 |
| `0x140457DFB` | `qword_1445265D8[16·件码]（= 本仓 `ItemSetTypeTable`）` 的 `dword[0] ≤ 0x2BFF` | 跳过 |

编号来源（`cl` = `+226`）：`dl = cl & 0x30`；`((dl − 0x10) & 0xEF) == 0` ⇒ 保留 `dl`，否则 `cl &= 3`。
⇒ `10h` 取 `n3_11[3]`；`20h` 打日志 `[GetSetItemOptionIndex] Number == (0x20 - 1) Invalid` 并**整槽作废**；
`cl − 1 ≤ 2` 取 `n3_11[cl]`（与 pass#1 R179 用的是同一张表的其它列）。
再 `edx < 1` 作废。

**分组比较（这里最容易写反）**：`r15d` = 槽号 0..11，
`n0x3E8 >= 0x3E8 || SetType 行 dword[0] >= 0x3E8` ⇒ 直接记字节 + 计数；
否则扫 `dword_144C586B0`（**48 B/行**，`lea rcx,[rax+rax*4]` + `rcx*8` ⇒ 12 dword）行的 **dword[1..4]** 找当前件码 ——
★ 一手字节 `0x140457EF0: cmp [rcx+rax*4], ebx / jz loc_140457F6A` ⇒ **「找到 ⇒ 不计入」**，
四个都不匹配才落到 `0x140457EFE` 记字节 + 计数。这张 `dword_144C586B0` 的身份本仓 R172 已定 =
**`LegendaryItemTable` 的 SetType**（见本文 §七 末行）⇒ 语义 = 「已经被传说套登记占用的件，不走这条普通档位数腿」，
与伪码里 `LABEL_31/36/46` 的 `goto` 汤对得上，**伪码单独看会判反**。
记的字节 = `movzx eax, byte [槽+8]`（= 物品 Level 的低字节）写到 `[r15 + arg_18]` ⇒
施加器的第 6 参 `a6` 是**一条 12 字节的「逐槽等级」缓冲**（调用点初始化 `v24 = v25 = -1` ⇒ 空槽留 `0xFF`）。
计数腿 = 红黑树 `std::map`：`sub_1400292A0` 插入 `{编号, 1}`，命中已有节点则 `inc [node+0x20]`。

### 13.4 ★ 环境账：E: 盘满把 IDA 通道打死，绕行法已定形（本轮实测）

- 现象：`gs_ida.py` 0 s `exit=1`，stdout 里 `Not enough disk space to unpack database (wanted: 444813792, available: 142684160)`
  ⇒ IDA 解包按 **IDB 所在盘** 要空间，本仓 IDB 在 E:，本轮观测到 E: 空闲从 135 MB 掉到 **57 MB**（同树有并行轮在写）。
- **绕行（不动任何人的文件）**：`cp ida_db/s21/unpacked_GameServer.exe.i64 C:/idat_work/gs.i64`，
  再 `python S21-GameServer/tools/gs_ida.py script C:/idat_work/gs.i64 --py <探针> --out <仓库路径>`
  ⇒ 日志首行 `Database for file 'unpacked_GameServer.exe' has been loaded.`，IDB 换盘后**照开**（IDA 认库内记录的原 exe 名，不要求同目录）。
- 配套第二条（本轮就靠它抓到自己的错）：探针**必须先 `open(OUT,'w')` 再干活**、整体包 `try/except` 把
  `traceback.format_exc()` 写进同一个文件 —— `gs_ida` 的 stdout 采集线程在非 GBK 字节上会整批崩（本目录 §六 早记过），
  本轮 `ida_bytes.get_insn_length` 在 IDA 9.5 **不存在**（正确是 `idc.get_insn_length` 或用 `next_head` 差值），
  错误只在 stdout 出现 ⇒ 不加这层就只剩「未产出」三个字。

### 13.5 施加器 `sub_140458260`（3,479 B）全案分派（`jpt_1404583CC`，逐格标注直出）

签名 = `sub_140458260(a1=表基, a2=对象, a3=选项号, a4=量, a5=相位旗, a6=12 字节逐槽等级)`。
★ `edi = a4`（普通量）、`esi =` 公式腿算出的量（120..147 族）；对象偏移沿用 `GameObjectProperties` 口径。

| 选项 | 落点（对象字节偏移） | 形 | 选项 | 落点 | 形 |
| --- | --- | --- | --- | --- | --- |
| 0 | +0x118 | 直加 | 19 | +0xBF8 | 直加 |
| 1 | +0x11C | 直加 | 20 | float（`movd xmm0,edi`） | f32 |
| 2 | +0x124 | 直加 | 21 | float | f32 |
| 3 | +0x120 | 直加 | 22 | +0xD30 | 直加 |
| 4 | +0x128 | 直加 | 23 | 走 `[rbx+498h]` 分支 | 特殊 |
| 5 | +0x34C | 直加 | 24 | +0x118.. SIMD | SIMD |
| 6 | +0x348 | 直加 | 25 | +0x13D8 | 直加 |
| 7 | +0x338 | **百分比**（`mov r8d,[rbx+338h]`） | 26 | 与 8 同格 | SIMD |
| 8 | +0x348 起 16 B | SIMD | 27 | +0x338 | 直加 |
| 9 | +0x398 | **百分比** | 28..30 | +0x13DC/13E0/13E4 | 直加 |
| 10 | +0x3A4 | 直加 | 31 | float | f32 |
| 11 | +0x168 | 直加 | 32 | +0x13E8 | 直加 |
| 12 | +0x16C | 直加 | 33 | +0x338 | 直加 |
| 13 | +0x148 | 直加 | 34 | +0x1450 | 直加 |
| 14/15/17 | float | f32 | 35 | +0x1454 | 直加 |
| 16 | +0xC10 | 直加 | 36 | 与 10 同格 | 直加 |
| 18 | +0xC18 | 直加 | 120 | +0x348 起 SIMD（用 `esi`） | SIMD |
| 121..125 | +0x338/+0x13D8/+0xC18/+0xC10/+0x168（`esi`） | 直加 | 131 | +0x338 | 直加 |
| 126/134/135 | +0xBF8 | 直加 | 132 | +0xCC0 | 直加 |
| 127/128/129 | +0x118/+0x11C/+0x124 | 直加 | 133/143 | +0x3BC | 直加 |
| 130 | +0x118 起 SIMD | SIMD | 142 | +0x1450 | 直加 |
| 137..140 | 常数 `0x51EB851F` = **除以 25** 的魔数 | 除法 | 144..148 | +0x3B8/+0x165C/+0x1660/+0x15BC/+0x15A4 | 直加 |
| 141 | 与 243..247 同链（`test edi,edi` 门） | 门 | 243..247 | 逐字节门支 | 特殊 |
| 248/249/250/251/252 | 字节 +0x452/+0x455/+0x454/+0x451/+0x453（`add …, dil`） | 字节 | 253/254 | 与 250/248 同格 | 字节 |
| 37..119、136、149..242 | **default ⇒ 日志**（`mov r8d, r15d`） | 日志 | | | |

前置两条（跳表之前，不分家族）：`a5 != 0`（相位 1）时选项 ≤ 4 走五维、= 24 走 SIMD，其余 return；
`a5 == 0` 时选项 ≤ 4 与 == 24 直接 return（与耳环 pass#12 同形，★ 又一次「两相位互斥」）。
120..147 族的量 = `sub_140309210(dword_148AAF2B0, 公式行, 逐槽等级字节)` 对 12 槽求和
（`a6[i] == 0xFF` 的槽跳过），先挡 `选项 − 120 ≤ 0x1C` 且 `量 ≤ 0x18F`、再挡公式行首 dword == −1
（`[FormulaAlgorithm][GetFormulaInfo] nFormulaIndex == -1) Type:%d - Index:%d`，★ 这里的 Type 实参 = 4 ⇒ **Formula.txt type 4**）；
137..140 四格另走 `sub_140309360(dword_148AAF2B0, 4, 选项, 0)`。

### 13.6 真件普查（权威包 `SetItemOption.xml` 1,000 行）—— 决定台架用真行还是合成行

| 腿 | 出现过的选项号（次数） |
| --- | --- |
| 六档 `Option{d}_{j}` | 0..22、26..30、33 + 公式族 **120,121,123,124,126,127,128,129,131** |
| `Full*` | 0..23、25..27、31、34..36 + **122,125,130,132,134,141** |
| `Legendary_Full*` | **137..148**（137×35 / 138×35 / 139×33 / 140×35 / 147×16 / 142..146,148 各 2） |

⇒ 三条腿各打不同区段，**台架必须三条都上真行**；`37..119` 与 `149..242` 在真数据里 0 次出现 ⇒
default 日志腿只能合成钉。★ 顺带把「传说腿为什么在 `137..148`」对上原版 `Full/Legendary` 两列的分段。

### 13.7 下一刀（#3 落码）的施工图与已知风险

1. 新件 `SetItemExtraStatApply.cs`：`Collect()`（13.3 的 12 槽腿 + 红黑树换成「编号→件数」字典，
   ★ 保持原版**只按编号聚合、不排序**，遍历顺序不影响加法）→ `ApplyTiers()`（`件数 − 1` 与 `已定义档数` 的等式门）
   → `Full`/`Legendary` 两腿 → `ApplyCell()`（13.5 全案）。
2. 相位与账本：本 pass 含**百分比**（7、9）与 **SIMD 同加**格 ⇒ 必须走 `ObjectContributionLedger.ApplyOrdered`
   且两相位各用自己的键（耳环/Harmony 同口径）；`+0x118..` 五维与 `328/360/364` 即时写 `attrs`。
3. 接线位次：原版 `sub_140457FA0` 在 a3=1 与 a3=0 两序列里都出现，且排在 `sub_140457B80`（#1）之后、
   `sub_140249B80`（#4，R183）之前 ⇒ 与 `CharacterRecalc.Recalculate` 的现有位次直接对得上。
4. ★ 已知风险两条，落码时逐条钉：① `sub_1404578D0` 的「已定义档数」是**按档**计数（每档两对里任一非 −1），
   不是按对计数 —— 数错就会让 Full 腿在「穿够件但数据只填了一半」时错发；
   ② 12 字节等级缓冲里写的是 `byte[槽+8]`（Level 低字节），**Level > 255 会截断** —— 原版如此，照抄并钉一条断言。
5. ⚠ 本轮没动的东西要说清：#3 的功能码一行都没写，所以 `G-43` 的「仍开 8 个」计数**不变**；
   变的是「#3 已从『前置未定』降级为『前置已解，纯工程』」。E: 盘剩余 57 MB 时不宜再跑 `dotnet build`
   （产物几百 MB 级），故把落码排到盘清出来之后 —— 这是环境阻塞，不是技术未知。
## 十四、R186（2026-11-02）：§13.7 的施工图**已照此落码**

- 新件 `src/SetItemExtraStatApply.cs`（887 行）：`Collect()` = §13.3 取数腿 + 红黑树换字典（**升序遍历**，保加法次序）；`DefinedTiers()` = §13.2 的 `sub_1404578D0`；`LegendaryGate()` = `sub_140027900`；`ApplyCell()` = §13.5 全案跳表（逐格对伪码，**137..140 是 `/100` 不是 `/25`** —— 本节早先的摘要写错，以伪码与机器码为准）。
- 相位：`ApplyFirstPhase` = `a3=1`（只放行选项 0..4 与 24，落点全是镜像五维）；`ApplySecondPhase` = `a3=0`。接线位次 `CharacterRecalc.Recalculate`：相位 1 在 `SetItemStatApply` 之后 / `HarmonyStatApply` 之前；相位 0 在 5b 派生重算之后 / Harmony 之前（原版 #1 → #2 → #3 → #4）。
- ★ **反汇编另补出两条摘要里没有的门**（`0x140457E5D..0x140457EB5`）：
  1. 槽 **0/1** 与槽 **10/11** 各自成对 —— **同套装编号且两槽同件码 ⇒ 只算一件**（`[rcx+6]`/`[rcx+13Eh]` 与 `[rcx+0C36h]`/`[rcx+0D6Eh]` 两处比较）；
  2. 被传说套占用的件**连逐槽等级字节都不写**（缓冲保持 `0xFF`）⇒ 公式求和支因此跳过它。
- 台架 `src/SelfTestSetItemExtra.cs`（461 行 / **41 断言**）：真 `SetItemOption.xml` 1,000 行 + 对全表「已定义档数」XML 独立重算（0 处不一致）+ 合成行钉「件数−1 == 已定义档数（非 ≥）」「相位互斥」「2↔3 互换」「槽 0/1 / 10/11 去重」「传说占位不计入且不写等级字节」「公式行 > 399 守卫」。
- 仍登记（非本 pass 缺口）：选项 **248..254** 的字节加七格不写（贡献账本只有 int/float 两层；权威包 1,000 行里这七格出现 **0** 次）· 集齐旗 `obj+1881` 与尾部 `sub_140250260`（依赖 `obj+0x1498`）。
## 十五、R186b（2026-11-02 续刀）：字节通道 + 集齐旗

- **动机**：§十四 登记的两条残留（选项 248..254 的字节加七格、`obj+1881` 集齐旗）都不是「不知道怎么写」，而是**宿主能力缺口** —— `ObjectContributionLedger` 只有 int / float 两层。
- **做法**：账本新增第三层 `Bytes`（`State.Bytes` / `VirtualObject.GetByte` / `AddByte` / `Commit` 的字节分支），语义与另两层一致：取值 = `对象当前值 − 本 pass 上轮贡献`，提交时按 `target − 其它 pass 基值` 回写；字节加 **unchecked 截断**（原版 `*(BYTE*)p += v`）。
- **落码**：`SetItemExtraStatApply` 的 `case 248/254 → 1106(0x452)` · `249 → 1109(0x455)` · `250/253 → 1108(0x454)` · `251 → 1105(0x451)` · `252 → 1107(0x453)`，全部走 `AddByte`。
- **集齐旗**：`*(obj+759h)`（= 1881）按 `0x140457FCC: mov byte ptr [rdx+759h], 0` 在入口清零、Full 腿命中后置 1（原版在传说腿之后，本仓放在 Full 腿之后，等价 —— 传说门无副作用）。★ 该字节的**读者仍未定名** ⇒ 只写不消费，登记在总账 G-43。
- **台架**（`SelfTestSetItemExtra` 46 断言，新增 5 条）：1 件 ⇒ Full 关、字节 0、旗 0；2 件 ⇒ `0x452 += 3` / `0x451 += 4`、旗 1；同数据再跑一遍 ⇒ **仍 3/4（不复利）**；掉回 1 件 ⇒ 字节回退到 0、旗归 0。
- 仍登记：尾部 `sub_140250260`（依赖 `obj+0x1498`）未接。
