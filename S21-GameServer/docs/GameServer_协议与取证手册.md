# S21 GameServer 协议与取证手册

本手册保留多轮对比中仍有效的协议、布局、算法和复核入口；当前功能与待办只看 [现状与缺口](GS缺口总账_2026-10-25.md)。整理复核日期为2026-10-30；原记录中日期/轮次冲突不用于排序，采用实际实现、原版证据和验收范围裁决。历史验收条数只证明对应快照，当前命令以 `src/Program.cs` 为准。

## 一、证据与码域

- S21真值：`ida_pseudo/GameServer_pseudo/shard_*.json` 与 `dump/GameServerU.exe`。旧季源码仅供结构参考，不按同号照搬。
- 一级分发器 `sub_1404162C0` 的136个外层case与子码分开；wire↔内码以 `ClientCodeRemap.cs` 为准，不能以整数相等认同一协议。
- 单码、子码、GS↔DS的head/sub及客户端下行是不同域。`0x7C`从frame[4]取子码；私聊内码0x02/wire0xB2；0x0D是下行通知，不能列为缺CG入口。
- 原版吞掉/空实现不属于待补业务。按分发器的fallthrough/return定性，不能将最近的sub函数猜成当前case的handler。
- 判“零消费”按族名和职责检索生产调用，排除自检；旧builder孤立不代表被新路径替代的功能消失。

详表：[CG主档](gs_cg_master_rebuilt.tsv)、[覆盖账](gs_coverage_ledger.tsv)、[子码账](gs_unit_ledger.tsv)、[函数登记](gs_function_registry.tsv)、[数据账](gs_data_plane_gap.tsv)。机器表有各自生成器和快照时点，不能代替功能现状。

## 二、死亡与复活

`sub_140409170` 不调用视口关闭/销毁，玩家尸体留在他人视口是原版行为；`sub_14041F970` 对75个观察者发送9B死亡帧。

死亡支 `sub_140409170:993-1005` 写Live/State/RegenTime/DieRegen/PathCount；仅Teleport==1时清0。伪码指针是DWORD*：p[135]=+540、p[142]=+568、p[99]=+396，不能按字节下标读。

DieRegen有三态：1已死等计时，`sub_1403EF580`置2待执行复活，`sub_1403EF9A0`复活后置0。条件为unsigned tick差大于MaxRegenTime+1000ms，置State=8并重算属性。复活恢复Live=1、ViewState/Teleport/MiniMapState=0、TX/TY=X/Y；HP/MP/BP/SD都是base+add，不能只写max。原地/回城及活动死亡分派仍须各自验证。

## 三、技能与数值

0x19链：释放门→HitJudge→Lua伤害型→InitDamage→SkillDamageProc→角色倍率→落血/死亡结算→动画/伤害/HP同步→扣Mana/AG。

| 契约 | 原版与本仓锚点 |
|---|---|
| 伤害引擎四型 | sub_1402BD460:2544-2618；四型的**基础项**均已接（Fenrir/Physi/Cursed/Wizard），中段技能族分支与BonusManager倍率仍缺；`CombatPipeline.ComputeSkillDamage` |
| 半径 | sub_1404629E0读本次技能2584B记录+272，0先拒；效果组0x133使半径×2，0x12D加SwordFuryConstA+MSV802。效果组号不是技能号307 |
| 伤害/动画/同步 | C1 24 F3共36B；C3 09 19共9B；C1 18 37共24B。玩家F3载荷是剩余HP/SD，不是本次伤害；Mana/AG回帧布局仍待证 |
| 门后执行 | sub_140483370→sub_1404653D0→sub_1404694C0；`GameServerHost.SkillCalc.cs` |
| 授予大师经验 | DS0D/00装载、0D/30保存；Formula.txt type17 row2..9累计阈值；技能块360B原样透传，不伪造槽 |
| 树槽 | +4376为120槽强化主树，+4384为40槽被动树，均32B记录；阶段按[PC0,PC1)/[PC1,PC2)/≥PC2，不中为无效 |

★ 2026-10-29 G-06 两支基础项定稿（一手：仓库根 `.tmp_2C8810.txt` 327行、`.tmp_2C7890.txt` 707行，即 `sub_1402C8810`/`sub_1402C7890` 的完整伪码；下列偏移都是 `p_n0x658F` 的 **dword 下标**，`p[N]` = 字节 `4N`，对象属性名见 `GameObjectProperties.cs`）：

| 型 | 原生入口 | 上界/下界与项 |
|---|---|---|
| 2 Cursed | `sub_1402C8810:L98-120` | `min = 记录+20 + p[208]{CurseDamageMin}`、`max = 记录+24 + p[209]{CurseDamageMax}`；两支同加 `v17 = p[692] + p[766]{SkillDamageBonus} + 技能族项`。掷点 `min + rand % span`，`if (span<1) span=1`（`:L295-301`）。尾段（会心旗3/卓越旗2/`p[804]`PvP/减防御 `a6`）与已建模的共用尾同形 |
| 3 Wizard | `sub_1402C7890:L161-190` | 常规支 `min = 记录+20 + p[206]{MagicDamageMin}`、`max = 记录+24 + p[207]{MagicDamageMax}`。仅当 `*(WORD*)(记录+10) == 40`（诺娃）另叠 `base = (p[58]{Strength}+p[70]{AddStrength}) / C[cls] + *(U8*)(obj+1874){SkillNovaCount} × A[cls] × B[cls]` 并同时加到两支；**除数 C 为 0 ⇒ 原生 `"[GetAttackDamageWizard] Nova Damage Const C is 0"` 后裸 `return 0`**，本仓同形并单列计数。**★ `A/B/C[cls]` 的下标用哪个职业**：`*(WORD*)(目标+128) != 1`（目标不是玩家）⇒ 施法者的 Class；目标是玩家 ⇒ 改用**受击者**的 Class（`:L181-186` 的 v15）。同一支两套常数，拿错边整支 PvP 伤害都偏 |
| 三常数 | `dword_1444D5A4C`/`1444D5A8C`/`1444D5ACC` | 三个 16 项 int 数组（地址差恰 `0x40` = 16×4），下标 = `*(WORD*)(obj+180){Class}`；对应 Character.dat 的 `{Class}NovaDamageConstA/B/C`，槽基址 16727/16743/16759（序 0=DW、1=DK…）。**装载缺省不是 0**：`SiteKind.TruncatedStringInt` 这三族分别缺省 A=27、B=6、C=2（`CharacterInfoTable.cs:575+/607`），且显式写 `=0` 也不落槽 ⇒ 原生「除数 C 为 0」那条在实机只可能来自被真改成 0 的表，本仓用「表未接线 ⇒ 取不到常数 ⇒ 同样裸 return 0 并单列计数」验收 |

两支共同的**未建模项按 0，不伪造**：技能族上下界调整 `sub_1403B3D80`、`sub_14028B930`/`sub_14028C160`；BonusManager 的 `sub_1403E9030` 七支（id 1/8/5/12/7/14/22）；`p[692]`（字节 2768，属性表未登记）；`p[848]` 起的条件加伤。Wizard 打怪物时原生还用 `sub_1402C6550` 重算防御项 `a6`，本仓仍按普通防御减。这些连同 `p[637]/p[638]` 一起属 G-08。

普通玩家→怪物在物理掷点后、MonsterWorld.TryHit前应用Character倍率；怪物→玩家不套玩家输出倍率。PvP/PvM总倍率、逐职业、PvP对阵、互登DuelUser的决斗修正逐级截断，例如199×50%→99×33%→32×77%→24。缺键按原装载器0，不回退100；非法职业不拿-1哨兵作倍率。

效果组实例判断须检查+8占用、+10 Group、+35!=1；对象/会话效果镜像未因此自动统一。反射、元素有独立入口，不能用普通输出倍率冒充。

证据：[技能伤害](evidence/gs-0x19-damage-2026-10-29/manifest.txt)、原版绝对全局引用 `config_global_references.tsv`（在既有数值消费证据目录中，包含数组基址引用，不代表同数键已消费）。技能/修理/槽312B等独立布局文档继续保留。

## 三之补 · G-09 高级 AI 的原生合同与实现边界

当前 `MonsterAiAutomata.cs` 已实现状态扫描、概率、节拍及型 0/1/2/4/5/6 判据，型 3 明确跳过；`GameServerHost.Monsters.cs` 注入自动机，`MonsterSimulation.cs` 消费选中行。`MonsterSkillCasting.cs` 已消费 Skill→Unit→Element 并产出放技决议。下述原生事实用于继续补余支，不再表示整族未实装。

来源 = `ida_pseudo/GameServer_pseudo/shard_015.json` 的 `0x1403ceef0` / `0x1403d0150`（254 行）/ `0x1403d0ea0`（310 行）；这条链在 `_伪码索引/parts/gs_map_C.jsonl` 可反查。目的：下一轮接 AI 时不必重新拆一遍。

- **调用链**：`sub_1403CEEF0`（139 行，派发口）→ `sub_1403D0150`（自动机转移）→ `sub_1403D0EA0`（行为执行）。唯一上层调用者是 worker `sub_14035EB30`。
- **自动机行布局**：行号 `slot = 132 * (Priority + 30 * CurrentState)`（⇒ 8 状态 × 30 优先级 × 132B）。行内 **+24** = TransitionType、**+28** = TransitionRate、**+36** = TransitionValue、**+40** = DelayTime。入口门：`*(obj+3560)（CurrentAIState）<= 7` 且 `*(a1 + 4*state + 31692) > 0`（该状态的行数）。
- **TransitionType 判据（★ 2026-10-30 订正标号含义 —— 本仓第一版就是被这一句坑的）**：
  `sub_1403D0150` 里 **`LABEL_73` = 「取本状态的下一行接着扫」**（它做 `v18 = obj+3560; ++v19; while (v19 < 行数)`），
  **`LABEL_31` = 「本行候选」**：先掷率 `if (rand % 100 < (DWORD)row[16]/*TransitionRate*/) { obj+3756 = row[28]/*DelayTime*/; return row; }`，
  **掷不中则落到 `LABEL_73` 继续扫下一行**（不是整拍作废）。
  函数**只读不写** `obj+3560`；真正写它的是调用方 `sub_1403CEEF0`：拿到返回的行之后
  `p_obj[890/*字节 3560*/] = *(DWORD*)(row+8)`，且条件是其元素执行器 `sub_1403D0EA0` 返回非 0；
  同一处还用 `p_obj[938/*3752*/]` 与 `p_obj[939/*3756*/]` 做节拍门 `tick - 3752 >= 3756`，
  而这两个槽<strong>只在选中行时才被写</strong> ⇒ 没选中 ⇒ 下一拍照常再扫。
  各型「候选」条件（`goto LABEL_31` 的那一支）：
  `0` 目标号 `obj+784 > 0x658F`（<b>没有</b>合法目标）；
  `1` 目标合法且 `sub_1404A8AD0(自己,目标) <= *(WORD*)(obj+982){AttackRange}`；
  `2` 目标合法且距离 `>= AttackRange`；
  `3` <b>不在 switch 的 case 里</b> ⇒ 落 `default`：打 `[MonsterAIAutomataInfo][RunAutomataInfo][Unk] Index:%d` 之后 `goto LABEL_73`（已证的「不候选」）；
  `4` `(float)row[24]{TransitionValue} >= (float)obj+252{Life}`；
  `5` `((int)obj+360{AddLife} + (float)obj+256{MaxLife}) × value / 100.0f >= obj+252{Life}`（除数是 `dword_14083F9BC`，全语料只出现在「/100」的百分数位置）；
  `6` 无条件候选；
  `7` 目标合法 ⇒ 在 20 槽观察表里按 `obj+8i+3592`（被观察对象号）找该目标，取同槽 `+3596` 的度量值，
      要求 `度量 >= value`，再掷率；找不到槽 ⇒ 度量取 `-1` ⇒ `‑1 < value` ⇒ 不候选；
  `8` 同样查槽，`度量 <= value` 才候选（未找到 ⇒ `-1 <= value` ⇒ 候选）；
  `0xA`/`0xB` 以 `obj+3568{GroupNumber} <= 0x31` 为前置：`0xA` 自己扫组表 100 行找「`+12 != -1` ∧ 成员非自己
      ∧ 成员 `+3580 != -1` ∧ 成员已死」；`0xB` 走 `sub_1403D3080`（同样扫组表，要求成员距自己 ≤6 且
      `value > Life*100/(AddLife+MaxLife)`）⇒ 这两型都依赖**运行期群组实例表** `unk_149F30F50` 的实例槽；
  `0xC` 走 `sub_1403D5E30`（返回负数或 ≥26000 则**不**候选；返回合法对象号 ⇒ 候选）——
      该函数是「选附近受伤同伴怪」：扫全场对象，要求 `+24==3`（在局内）∧ `+128==2`（怪）∧ `+130`（存活）
      ∧ `+540==2`（AI 就绪态）∧ 非自己 ∧ 同图（`+358`）∧ `sub_1404A8AD0 < 6` ∧ **自身**类号不在 524..528，
      再取 `value > Life*100/(AddLife+MaxLife)` 的最低血量者；同一个函数也是元素 51（Help Heal）的选目标口。
  ★ 率是<strong>无符号</strong>比较 ⇒ 装载器把 `*` 落成 `-1` 之后等于 `0xFFFFFFFF` ⇒ 恒提交；`100` 也恒提交。
  部署件 210 行实测：`rate=100` 占 174 行（型 0 53 / 型 2 53 / 型 1 49 / 型 6 9 / 型 4 5 / 型 5 5），其余是 1/2/25/30/50/80 这类小值 ⇒
  即「每拍 1..80% 的转移概率」，不是「命中率」。
  ★ 反证就在第一行：`"General -> Go"` 是 型 0 / rate 100 / Delay 1000 ⇒ 订正后读作「<b>没目标时必候选</b>」= 闲逛；
  按旧的那份笔记（`LABEL_73 = 接受`）读就成了「一有目标就去逛」，说不通。
- **★ `+3592/+3596` 二十槽观察表的完整生产-消费链（2026-10-30 追到底，旧记「计时/计数值语义未取证」已作废）**：
  槽 = `<c>*(DWORD*)(obj + 8*i + 3592)</c>（被观察对象号）+ <c>*(DWORD*)(obj + 8*i + 3596)</c>（度量）`，i &lt; 20，空槽标记是 `> 0x658F`。
  - **写点（播种）= `sub_1404B5420`**（视口加入例程，它同时写 75 格表的 `state/type/index` 三字节并 `++obj+1136`）：
    仅当 **`*(WORD*)(owner+128) == 2` ∧ `owner+3556 != 0`（这只怪挂了自动机）∧ 被加入者 `type == 1`（玩家）** 时，
    取第一个空槽写 `slot.object = 玩家号; slot.metric = 1000` ⇒ **度量初值 1000**。
  - **累加点 = shard_017 里一族同形的处理例程**（`sub_14046a510` / `0x14046aa40` / `0x14047c3f0` / `0x14047c930` /
    `0x14047d860` / `0x14047de40` / `0x140469fc0` / `0x14047b940` / `0x14046efe0` / `0x14047bec0`，全在 shard_017）：
    沿**玩家**视口表里 `type == 2` 的那些格取出怪物对象，要求怪物 `+3556 != 0`，
    再在**怪物**的 20 槽里按 `+3592 == 玩家号` 找槽，找到就
    <c>slot.metric += 位移量 / 10</c>（一半的例程写的是 <c>/ 40</c>）。
    位移量那两个输出 `v44/v45` 来自 `sub_1404862E0(…, Block, v47, {&v45,&v44})`。
    ★ **这两个输出的语义已定案（2026-10-31）**：`sub_1404862E0` 是 **Lua 调用器** ——
    `EnterCriticalSection` + `lua_sethook` + `sub_14017B610`（函数名）+ `sub_140489FC0`（压 4 个实参）
    + `sub_1400F7E60(..., a4[1], 0)` / `(..., *a4, 1)` 取**两个返回值**，出错时走 `sol::error` 的
    `__G__GENERATE_TRACEBACK__` 上报。函数名由调用方给：`sub_14046A510` 传的是
    `"SkillGreaterDefense"`（`Data/Scripts/LuaCalc/Skill/SkillDamageCalc.lua:390`），
    该脚本 `return value, count`（`value` = 防御加成，`count` = 持续秒数）。
    按 out 口顺序 `v44 = return[0] = value`、`v45 = return[1] = count` ⇒
    <c>slot.metric += value / 10</c>（另一族 `/40` 的技能同理）。
    ⇒ 度量 = **「该玩家对目标施放的支援效果强度/10」的累计值（仇恨/关注度）**，
    不是位移量；先前两版（计时器 / 玩家位移）均已撤回。
  - **读点**：① `sub_1403D0150` 开头拿它挑目标 —— 扫 20 槽找「`+24 == 3` 且 `+130` 非 0（活着）」、
    落在自己 X/Y（`+352/+354`）的 **±7 方框**内且可走的槽，按 `+3596` **从大到小**取胜者写进 `obj+784`；
    不合格的直接 `*(_QWORD*)(obj + 8*i + 3592) = -1`（一次清两字）。
    ② 判据型 7/8 按 `+3592 == 当前目标` 找槽取 `+3596`（**找不到 ⇒ 度量取 -1**）：
    7 候选条件 `度量 >= TransitionValue`，8 候选条件 `度量 <= TransitionValue`。
  - **数据自证（只依赖「度量从 1000 起、只会 += 变大」，不依赖它的单位）**：部署件里型 7 一共三行且都对得上 ——
    `"Avoid -> Attack"` value=1000 rate=70 / value=3000 rate=70、`"Attack -> Attack"` value=3000 rate=50。
    `value=1000` 恰等于播种值 ⇒ 「一进了观察名单就够格候选（再按 70% 掷）」；
    `value=3000` ⇒ 还要再累加 2000 才够格（无论那是什么量）；
    而型 8 的候选条件是 `度量 <= value`，配小 value 时<strong>只要槽被播种过就永不成立</strong> ⇒
    它实际只剩「按当前目标<strong>找不到</strong>槽（度量取 -1）」这一支成立，
    即「**没被这个玩家观察**才候选」——与型 7 正好互为反面，两条一起构成一对开关。
  - ★ **本仓落码（2026-10-31）**：20 槽表 = `MonsterAiAutomata.State.Observed`（`Index` + `Metric`，空槽 -1）；
    `Observe` 按「存活 + 同图 + 距 ≤ ViewRange」近似怪物视口，加边写 1000、离屏/死亡清槽；
    `MetricFor` 给型 7/8 取槽；`Evaluate` 里 7 = `目标合法 ∧ 度量 >= value`、8 = `度量 <= value`，
    0xC 按上表逐条实现；`MonsterWorld.AiReadyDelayMs = 2000` 复刻 `sub_1403EF9A0` 的 State 1→2 settle。
    **仍缺两腿**：① 效果累加（本仓无支持型 effect 引擎，支援技不落地 ⇒ 度量只停在播种值 1000）；
    ② 原生「按度量降序选目标」（本仓仍取最近目标；观察表只喂型 7/8）。
    0xA/0xB 的群组实例表 `unk_149F30F50`（50 组 × 100 行 × 72B，`sub_1403D2370` 只写静态列、
    实例槽 `+64` 由 AddGroupInstance 回填）在本仓无写者，且部署件 210 行里 **0 行**用到这两型
    ⇒ 继续计 `UnprovenPredicates`，不自造「同 GroupNumber 即同组」的成员关系。
- **行为执行 `sub_1403D0EA0` 的元素类型 switch 全集**：`1、11、12、13、21、22、23、31、32、41、51、52、62、64、65、66、67、68`，`default` 打 `"[CMonsterAIElementInfo][ForceAIElementInfo][UNK] m_ElementType:%d"`。其中 **type 23 调 `sub_1403DFBB0(idx, target, 2, -1, 0)` = 放技**（`[UseMonsterSkill]`），type 12/13→`sub_1403D15F0`，21→`sub_1403D19E0`，22→`sub_1403D1CA0`，67→`sub_1403D1FB0`，68→`sub_1403D26E0`。⇒ 当前已消费Skill→Unit→Element生成放技决议；余下缺口是其它元素执行器、状态写回与施法帧，不再说整条消费链未接；五张表的列序与门限已在 `MonsterAiTables.cs` 头部注释里钉好，装载件实有 Automata 210 / Element 69 / Group 81 / Rule 0 / Unit 53 行。
- **实现与证据边界**：`sub_1404A8AD0` 已核对 = `(int)sqrt(dx²+dy²)`（`j_pow`/`sqrt` 逐行），与 `MonsterWorld.Distance` 同式 ⇒ 型 1/2 与 0xC 的距离门同尺。型 7/8/0xC 判据已落码（见上），剩余未证面只剩 **0xA/0xB 的群组实例表**与 **效果累加腿**；怪物施法客户端帧及其余元素执行器（51 等）不因已有放技决议而结案。

## 三之补二 · G-29 血色城堡入口腿的可用一手事实（2026-10-30 现挖；第一段已实装）

★ 2026-10-30 第五刀：本表的**帧层/门序/券/拒绝帧**已落码（`HandleEventClientEntry` + `EventEntryLimitProtocol`），
拒绝帧逐字节 `C1 04 C3 ⟨code⟩`（字面量 12780737 的 LE = `C1 04 C3 00`，`BYTE3=code`）；
**落点装配/传送/成功帧仍停在未建模件**，`byte_148AADB60/61` 两个限次全局仍无生产者。

来源 = `ida_pseudo/GameServer_pseudo/shard_013.json` 的 `0x1402d35c0`（301 行，即 C 册登记的 BC 入口 handler；`gs_cg_master_rebuilt.tsv:79` 同记 `0x9A` 单码 sub 0 · wire `0x81`）。下一轮接客户端入场码时按这张表施工，不要重新拆：

| 判据 | 伪码 | 本仓对应 |
|---|---|---|
| 只对「玩家对象」生效 | `*(obj+24) != 3` 直接返回 | 本仓 `GameObject.ObjectTypeUser` 口径 |
| 红手/恶意 PK 挡入口 | `*(int*)(obj+344) >= 4`（两支，分别受 `dword_1444D4D2C` / `dword_1444D448C` 两个开关门控） | `PKLevel`（= 344，已登记）+ `EventInfoTable` 的 `BloodCastlePkCanEnter`（槽 15887，部署 0）⇒ **部署件是「不拦」**，别反向加码 |
| 入场券 = 背包里某件物品 | 取 `obj+1176`（背包基址）按 312B/条 扫，读记录 **+6** 的物品主码，判 `!= 6674 && != 6703` | 6674/6703 是 BC 票的两代主码；本仓物品面已有 `ItemRecordDecoder`/`InventoryLedger`，**主码含义未查表证实前不要写死**，先按「表里给出这两个数」实现 |
| 限次已装载门 | `obj+4036 == 0` 那一支 | 属性表已命名为 **`loadEventEntryLimit`** —— 正是本轮 `0xEC/00` 读腿该置的那一位；本仓现在只在控制器里用字典记「查没查过」，接这条时**改挂这一位**，与原版同观测面 |
| 当日次数落点 | `obj+4028` 与一个字节全局比 | 4028 **尚未登记**进 `GameObjectProperties`；接之前先补这一条 |
| 入场后的地图/落点装配 | `obj+4108`、`obj+5692`、`obj+5688`、`obj+1164 &= 0xFFFF0000` | 已登记为 `EventMapPointIntegration` / `DestPayEntryLimitType` / `DestMoveServer`；`+1164` 是那位**未建模的位域**（`EventRewardProtocol.cs:34-38` 已声明不建模，相关帧必须继续不发） |
| 拒绝/提示走消息目录 | `sub_1403BBE00(&off_14421A090, *(u8*)(obj+3776), 653)` | 消息号 **653**、语言位 = `obj+3776`；本仓语言 Message 面仍是 G-09/数据消费余支 ⇒ 现在没有可发的消息目录，**不许自造回帧** |

★ 与本轮已接部分的接缝：`EventActivityController.EvaluateEntry` 的四道门里，`WrongPhase` / `Full` / `DailyLimitReached` / `EntryCountUnknown` 都已可判；**上面这张表补的是「客户端怎么进来」和「进来以后落哪」**。两者接不上之前，G-29 这一项不能结案（本仓现在只到「GS 内部判定 + DS 限次读腿」）。

## 三之补三 · G-29 BossBattle 入场腿（CG 内码 `0x8B` / 子码 `08`，第一片已实装）

一手实现体 = `sub_1401B4240`（shard_010，168 行；底稿 `build/gs-gap-20261030/0x1401b4240.txt`）。
归属直证 = 分发器 `sub_1404162C0`（shard_016 键 `0x1404162c0`）第 **803** 行 `case 139LL:` →
第 **804** 行 `switch (p_n5057[3])` → 第 **827-828** 行 `case 8u: sub_1401B4240(n3_2, p_n5057, n0x658F)`。
★ 首实参 `n3_2` **就是**那张 50 槽占用表本体 ⇒ 体里裸出现的 `n3_2` 是形参不是全局。
wire 侧有两个源都能到内码 `0x8B`：`Map[0x73] = 0x8B`、`Map[0x8B] = 0x8B`（恒等）。
同一层还有 `case 3u/4u/5u/6u/0x20u`（ArtifactMapInventory 族 `sub_14019FC20` 等）⇒ 我方只截 `08`，其余子码不认领。

**两条回帧的字节是反解出来的，不是排出来的**：

| 帧 | 伪码写法 | 反解 | 实际字节 |
|---|---|---|---|
| 结果帧（8 B） | `v23 = -47052607;` 然后 `HIDWORD(v23) = code` | `struct.pack("<q", -47052607)` | `C1 08 32 FD` + code 的 4 字节补码 |
| 成功支补发（6 B） | `LODWORD(v23) = 35784385; WORD2(v23) = 8;` | `struct.pack("<i", 35784385)` | `C1 06 22 02 08 00`（尺寸字节 0x06 与实发 6 **相等**） |

⇒ 三条曾被写错过、现在钉成断言的结论：① 头两字节之后是 `32 FD` 而不是 `8B 08`；
② 它**不是**「把请求帧头原样回显」——`v23 = a2` 那一句在 `-47052607` 赋值之前、被整个盖掉，而且 a2 是包指针；
③ 「成功帧尺寸 0x0E 与实发 6 不等、是要照抄的旧不致」那句是**误读**（跟着作废的那条「不许顺手改对」也作废）。
台架用**双路金标**互校：手抄的 `C1 08 32 FD FF FF FF FF` 与字面量 LE 反解必须撞上，任一路写错就红。

**code 表（九档，按实现体行号）**：`−1` L40/L78（两支都**不写** HIDWORD ⇒ 字面量里的 `FF FF FF FF` 原样出门）·
`−9` L75 无入场券 · `2` L83 活动实例门 · `−2` L92 等级上限 · `−6` L104 三把 Common 键 + `Level<400` + ChangeUp + MasterLevel ·
`−5` L109 满员（`sub_1401B2ED0(n3_2) >= dword_1444D4E1C` = Event.dat 槽 15947 `BossBattleMaxUser`，现网 6）·
`−4` L134/L145 已在场或表满 · `11` L153 `sub_1402FF750` 登记失败 · `0` L158 成（随后 `sub_1404AD190(index, 681)` = `gObjMoveGate` 传门 681，**不是**发消息）。

**已实装的前缀门序（逐条照抄，行号即出处）**：

| 序 | 判据 | 出处 | 本仓来源 |
|---|---|---|---|
| 0 | `dword_1444D4E14` 非零（形状是裸 `if`，不是 `== 1`） | L28 | Event.dat 槽 15945 `BossBattleEventSwitch`，经 `EventEnableGate` 已登记的 `BossBattle` 规则 ⇒ **第三条生产消费腿** |
| 1 | `index <= 0x658F` | L30 | `session.Id < 26000` |
| 2 | `obj+24 == 3` | L33 | 对象表只挂玩家像 ⇒ `ResolveUserObject` 取不到即同形 |
| 3 | `obj+128` 是 1 或 6 | L35 | 属性 `Type`(128, U16) |
| 4 | `*(char*)(obj+30) <= 0` | L36 | 属性 `CloseCount`(30, Char) —— ⚠ 原生比的是 **signed** char，本仓读出来是无符号 ⇒ `≥128` 时本仓多拒一次，差额已登记 |
| 5 | `!obj+3432` | L36 | 属性 `MapServerMoveQuit`(3432, Bool) |
| 6 | `sub_1404B3950(obj) == 1` ⇒ 回 `−1` | L39-40 | `session.InterfaceWord`（`GameObjectStorage` 的 [1164] 镜像；**交易五码是真写者**） |

`sub_1404B3950` 逐字（`v = obj+1164` u32）：`(v&3)==1 && (v&0xFFC0)==0x1C0` **或** `(v&0xFFC0) ∈ {0x40, 0xC0, 0x440, 0x340, 0x180, 512}`。
★ C 的 `&&` 只绑第一条：七档里**只有 `0x1C0` 那档额外要 use 位**，其余六档只看掩码；并成「非零即拦」就是读宽（值 2 落在 `0x1C0` 上原生**不**拦）。
`0xFFC0` 只吃 bit6..15 ⇒ bit16 以上不参与（本仓台架钉了 `0x00010040` 拦、`0x00010000` 放、`0xFFFFFFFF` 放三条）。

**L42 之后仍缺承载（八档 code 全卡在这里，不是缺力气）**：
① 券扫描 **（2026-10-30 第二片已接，不再算缺口）**：行数由 `obj+2000`(`ExtInventory`) 分档 `0→76 / 1→108 / 2→140 / 3→172 / 其余→204`，沿 `obj+1176` 那条链扫每行（步长 **312 B**）的 `+6`（u16）== **10349**。★ 本仓物品模型与它**逐字同构**：`ItemSlot.Size == 312`、`ItemSlot.ItemIndex` 就是行内 `+6` 的 u16（空槽 0xFFFF），而 76/108/140/172/204 这组数与 `InventoryGrid.RowLimitForSlot` 的槽域边界**完全同值** ⇒ 槽号下标也对得上。扫不到就回 `−9`（`C1 08 32 FD F7 FF FF FF`）；扫到了才继续往下。
② 等级上限 `sub_140209D60(&qword_144EA2908, obj, 5)`：一棵 std::map（`i[1]` 右、`*i` 左、`+25` 处 end 哨兵、`(DWORD*)i+8` = key），取 key≤5 的下界节点后用 `obj+1924 + obj+184`（`MasterLevel + Level`）落进 `[v7[2], v7[3]]`（`−1` = 不限）挑行，再按 `*(u16*)(obj+180)` 取列；取不到返 `0xFFFFFFFF` ⇒ 上层判 `−2`。表本身的生产者未取证。
③ 活动实例门 `sub_1404E2140(&unk_14468BC40, n)`：`n ∈ [0,199)` 且 `*(DWORD*)(base + 60n + 1048792) == n` 才真 ⇒ **199 项 × 60 B 的自校验表**（每项存自己的编号），本仓无此面；判据编号 **44 / 72 / 93** 三支都挂在它上面。
④ 50 槽 × 12 B 占用表本体：`sub_1401B2ED0` 计数、体内两处 `n3_2[3n+7]` / `(&n3_2[7] + 12v)` 的字段式（Ghidra 给的基址与 12 B 步长不自洽，**未硬猜**）；`+1164` 位域在本仓只到交易那一段语义。
⑤ 成功支还要 `sub_140393E20(行, obj, 券行下标, 1)`（吃券）与 `sub_1402FF750(&byte_148AADB60, obj, 6)`（进场登记，返 0 即 `11`），外加 L80 读的 `qword_14329D040`（`+8` 计数、`+314` 的 u16 要 `== 0xFFFD`）与 `qword_148AAF1C0` —— 五件都不在本仓属性表里。

**顺手归完的三把 Common 键**（装载器 `sub_14044FB10`，配置块基址 `a1`，槽 = 偏移 / 4）：
`dword_1444D4970` = `a1+62592` = 槽 **15648** = `[GameServerInfo] MasterSkillTree`；
`dword_1444D4980` = `a1+62608` = 槽 **15652** = `MasterSkillTreeMaxLevel`（本仓 `GameServerConfig.MasterSkillTreeMaxLevel` 已有，但本仓默认 **400**、装载器默认 **0** ⇒ 键缺席时两代语义不同，登记不擅自对齐）；
`dword_1444D4984` = `a1+62612` = 槽 **15653** = `EnhanceSkillTree`（本仓只有同名**路径**键 `EnhanceSkillTreeDataPath`，这把**开关**没装载）。

---

## 三之补四 · 经验结算的四条支与 `CExperienceTable` 倍率段

**四条支与入口路由**（`docs/2026-10-25-S21组队经验与金币种子原生取证.md` 的定界仍成立）：
怪物 `+4464 != 0` ⇒ `sub_1403FBED0`（renewal 派发器：有队伍号的组各调一次 `sub_1403FB380`，
无有效队伍号的贡献**逐条**调 `sub_1403F9D60`）；否则 `sub_1404E5AB0` 判队伍路径
⇒ `sub_140285C50` 或 `sub_1403FA570`（传统组队），false 才遍历 40 条贡献逐条 `sub_1403F95B0`。
本仓 `GameServerHost.RewardPlan.cs` 按同四支分派（legacy 单人 / renewal 单人 / 传统组队 / 新式组队）。

**末段共同形状**（一手行号，四支一致）：

```
上一段 = 基础经验 × 账号率 /100 × (地图率 + obj+2572) /100 × Bonus(245) /100
v33    = 上一段 × 地图表率(n100，缺省 100)
末段    = v33 / 100 × CExperienceTable率 / 100        ← 本轮补的那一段
再两层  = 特性旗 sub_1404E2140(&unk_14468BC40,8) ⇒ ×sub_140337970/100
          dword_140B6F050 ∧ dword_140B6F058==1 ⇒ ×dword_140B6F064/100   （本仓未建模，登记）
```

`F95B0:248` · `FA570:493` · `FB380:349` · `F9D60:229` · `285C50:262` 五处同款。
`FB380` 在末段之后才 `*(a4+216) = v70`（金币种子）⇒ 我方种子留存必须排在倍率段之后。

**`CExperienceTable` 本体**（装载器 `sub_14035CCB0`，件 `Data/Util/ExperienceTable.txt`）：

- 行 = **9 个 int32 = 36 B**；列序由件首注释钉死：
  `MinLevel · MaxLevel · MinMasterLevel · MaxMasterLevel · MinReset · MaxReset · MinMasterReset · MaxMasterReset · ExperienceRate`。
- 取率口两把，**首命中即返回**，界值 `-1` = 不约束：
  `sub_14035D070(未用, obj)` 用 列0/1 比 `obj+184`（Level，**int16** 读法）、列4/5 比 `obj+2320`（Reset）、列6/7 比 `obj+2324`（MasterReset）；
  `sub_14035D130(未用, obj)` 只把第一对换成 列2/3 比 `obj+1924`（MasterLevel），后两对同判据。
  ⇒ 选哪把 = 大师施放旗（`F95B0:64..74` 的 `v10 = dword_1444D4970 ∧ Level ≥ 400 ∧ obj+183 ≥ 2`，
  即上节刚归键的 `[GameServerInfo] MasterSkillTree`；`v11` 是 `v10` 的子集 ⇒ `v10 ∨ v11 == v10`）。
- 空表（`dword_1492C4768 ≤ 0`）或全不命中 ⇒ **返回 100**（恒等）。
- `*` 的钉法（易踩坑）：MemScript 词法器 `sub_1403B9CE0:110..114` 对「独立一个 `*`」不跑 `atof`，
  而取常量 `dword_14083FA28`；脱壳镜像 `dump/GameServerU.exe` RVA `0x83FA28` 直读 `00 00 80 BF` = **-1.0f** ⇒ `(int)` 后正是 `-1`。
  数字列经 `atof` 后 `(int)` **向零截断**（`400.7 ⇒ 400`、`-3.2 ⇒ -3`）。
- 解析到 token `end`（逐字节比 4 B）或 EOF 收尾；`//` 到行尾整段丢弃（可夹在数据行尾）。

**本仓落点**：`src/ExperienceRateTable.cs`（`Parse`/`Install`/`ForLevel`/`ForMasterLevel` + 三只压力表）·
配置键 `ExperienceTableDataPath` · 装载 `GameServerHost.cs:681` · 消费四条支
`GameServerHost.RewardPlan.cs:92/115/155/171`。
代别：S21 权威包与仓内 reference 的 S20.2-3 那份**逐字节相同**（1,085 B / md5 `2f251a79…`）。

**现网恒等与「不可达行」**（不要误读成"接了没生效所以没测"）：件内第 1 行的
`MinMasterLevel..MaxMasterLevel = 0 .. *` ⇒ 大师口径下第 1 行恒先命中 ⇒ 第 3 行的 50% **不可达**；
普通口径下 `1..400` 覆盖全部合法等级 ⇒ 三行实际都取 100。
所以接线前后逐位一致（`--monster-reward-gap-test` 用 100% 恒等判据钉住这一点），
要让 50% 生效必须改件（收紧第 1 行大师界）—— 那是配置动作，不是产品缺陷，本仓不代改。

**本段仍未接的两件（登记，不含糊）**：
① 原生路由里的**第五支** `sub_140285C50`（`0x1404E5AB0` 判队伍路径后「部分对象」转它，
   末段同款 `v57 = v47 / 0x64 * v45 / 0x64`，行 :262/:356）—— 本仓 `RewardPlan` 没有这一支的分派，
   其"哪些对象转它"的判据未取证 ⇒ 不硬接；
② 末段之后的两层倍率（特性旗 `sub_1404E2140(&unk_14468BC40,8)` ⇒ `×sub_140337970/100`，
   与 `dword_140B6F050 ∧ dword_140B6F058 == 1` ⇒ `×dword_140B6F064/100`）。
   ★ **2026-10-30 已把后一层的三个全局定名**（Event.dat 装载器 `sub_140453E80:264..284`，一手）：
   `dword_140B6F050` = `[GameServerInfo] CrywolfPenaltySwitch`（EventInfoTable 槽 15913）、
   `dword_140B6F060` = `CrywolfPenaltyJewelDrop`（15914）、`dword_140B6F064` = `CrywolfPenaltyExperience`（15915）
   ⇒ 这一层就是 **Crywolf 完场惩罚**（开关开 ∧ `140B6F058 == 1` ⇒ 经验按 `CrywolfPenaltyExperience%` 打折）。
   而 `dword_140B6F058` 全库**只有一个写者** `sub_1403423F0`（运行期写，不是配置键）⇒
   它是 Crywolf 活动状态机的产物；本仓活动控制器未闭（G-29）⇒ 现接线只会读到 0 ⇒ 恒不惩罚，
   故**登记为"G-29 的下游"**，等 Crywolf 控制器落地再接（开关与百分比两键本仓 EventInfoTable 已在表内）。
   特性表本体仍是 Themida 运行期填充（总账 G-33/39 已钉静态不可恢复）⇒ 不猜。

---

## 三之补五 · 每对象技能表 `obj+1000` 与 0x1E/0x4A 的「会不会这一招」

**结论先说**：0x1E 与 0x4A 战斗支此前登记为「停在对象模板链未建模（`obj+1008` 是堆指针、本仓该数组无写者）」，
这条**与代码不符**，本轮按「代码优先、顺手改文档」订正：`obj+1000` 那张每对象技能表**可以只靠脱壳伪码建出来**，
它的门序、记录布局、装载腿、查找语义四条全有一手行号；真正还没取证的是它**后面**的三格（见末段）。

### 1 两张结构，别混

- `obj+1000` = **82 槽 × 32 B** 的 `CSkill` 记录数组（权威侧）。判据：AddSkill `sub_1404644B0` 找空位循环
  `while (*(WORD*)(arr+32i+12) != 0xFFFF) { if (++i >= 82) return -1; }`，
  选角装载腿 `sub_140405210:2867` 的 `for (k = 0; k != 82; ++k)` 双向对齐。
- `obj+1008` = **3 B / 技能号**的索引图（缓存侧）。判据不在 Ghidra 的表达式里，而在 RemoveSkill
  `sub_140464780:26..29` 的两条写：`*(BYTE*)(3n + map) = -1` 与 `*(WORD*)(3n + map + 1) = -1`
  ⇒ 步长是 **3**（Ghidra 在 GetSkill 里写成 `2LL * n40` 是类型猜错，它随后又用 `n40 + v4 + 1` 取 u16，
  两个式子只有步长 3 才自洽）。图内有效性：槽字节 `< 0x52`、回指 u16 `< 0xBB8`。
- 两读一写都分成「图存在就用图，否则扫 82 槽」两支（`sub_140464860:29` 与 `:37`、`sub_140464780:22` 与 `:38`），
  且 AddSkill 同时维护两者（`sub_1404644B0:108..114`）⇒ **结果同集**。本仓只建权威侧，不留第二份可漂移副本。

### 2 32 B 记录的已证列（写者 `sub_14045D970`、清者 `sub_140464780`、初始化 `sub_140405210:2867..2875`）

- `+8` u8 = **等级**。AddSkill 的第 4 参；装载腿传 MagicList 的 `[1]`（`sub_140405210:2888` 的
  `v447[8] = *(BYTE*)(k + base + 1)`）。Remove 置 0。
- `+10` u16 = **技能族归并号**。由 `sub_1403B39C0(记录, 自号, class)` 与职业序表
  ~~`qword_147122940` 的第 49 个 dword 解析~~ ⇒ ★ **2026-10-30 第九轮一手订正**：`qword_147122940` **不是**「职业序表里的第 49 个 dword」，
  它是**三层 `std::vector` 的强化技能表**（224 B/条 · 值块 40 float · 访问器 `sub_14028B6F0` **无 Type 门**），族号取自该表记录的 `+196`
  （= EnhanceSkillTree 的 `RelatedSkill`；装载腿第 4 参恒 **255** = 组通配 ⇒ 本仓另建 `TryGetFirstForSkill` 还原「短路取首条」那一支，不拿「组号精确命中」的 `TryGet` 冒充）。
  三级判据 = ① 大师树 `RelatedSkill`（块内 `408 + 136·class + 116`，装载器 `sub_1403B2C50` 职业块 34 dword 逐字段）
  → ② 强化表 `+196` → ③ 两格皆无 ⇒ **兜底 = 自号**（`sub_14045D970:34` 的
  `if (!(_WORD)n0xBB8) LOWORD(n0xBB8) = n300`，同形，不是伪造）。★ **本条已落码**：`ObjectSkillList.cs:195 ResolveFamilyGroup`（三级同序），入表处 `:178`。
- `+12` u16 = **自号**，空槽哨兵 `0xFFFF`。Remove 不单独清它，而是 `*(_DWORD*)(rec+10) = -1`
  一次盖掉 `+10/+12` 两列 ⇒ 所有读侧只认 `+12 == 0xFFFF`。
- `+14` u8 = AddSkill 的第 5 参，装载腿恒传 **255**（`sub_140405210:2892` 最后那个 `255`），
  Remove 也置 `0xFF` ⇒ 这一列是「未设」语义，**不是等级**（旧稿若把等级读成 `+14` 会整族错位）。
- `+16` u16 = AddSkill 从职业序表 `qword_14482EE58`（3 个 qword/职业 = vector 的 begin/end/cap，
  记录 32 B，取 `+12` 比自号、`+16` 当组号）带下来的组号；Remove 置 `0xFFFF`。
- `+20` dword = 族技能那条 2584 B 记录的 `+260`；`+24` = 它的 1.5 倍（`v13 + v13/2`）。

### 3 AddSkill 的门序（`sub_1404644B0`，117 行逐条）

整段需求判定包在 `if (*(WORD*)(obj+128) == 1 && !dword_1444D73D4)` 里。
`dword_1444D73D4` 在全库**只有读者、零写者** ⇒ 运行期恒 0 ⇒ 对「在图且 obj+128==1」的玩家恒适用；
对 `obj+128 != 1` 的对象四道门整体跳过。

1. `n0xBB7 > 0xBB7` **或** 记录 `+0` 自号 `> 0xBB7` **或** `obj+184 < rec[73]` ⇒ `#1 CheckSkillRequireLevel`；
2. `obj+244 + obj+292 < rec[74]` ⇒ `#2 CheckSkillRequireEnergy`（基础能量 + 加成能量，不是只读基础）；
3. `obj+248 + obj+296 < rec[75]` ⇒ `#3 CheckSkillRequireLeadership`；
4. `class = obj+180`，`class >= 0x10` **或** `rec[class + 86] == 0` **或** `obj+183 + 1 < rec[class+86]` ⇒ `#4 CheckSkillRequireClass`
   —— ★ 这一道是**不对称**的：前三道「需求读成 0」恒过，而职业列读成 0 是「此招不给任何职业」⇒ **拒**。
      所以技能记录表（`n3000_0`）没装载时，原生和重写版都是**一条也加不进去**，不是「全放过」。
5. `sub_140464860` 查到 ⇒ `return -1`（同一技能不占两槽）；
6. 扫 82 槽取第一个 `+12 == 0xFFFF`；满 ⇒ `return -1`；
7. `sub_14045D970` 写记录；成功后若 `obj+1008` 图存在 ⇒ 写回 `3×自号` 那三项（槽字节 + 回指 u16）。

### 4 装载腿：DS 选角回包的 MagicList（`sub_140405210:2878..2894`）

基址 = 选角图 `+6091`，**3 B / 槽 × 82**（长度 246 与 DS 侧 `MagicList` 那列的绑定长 `0xF6` 相等）。
拼号 `low = [0]`、`high = [2]`：当 `low == 0xFF && high == 0` 时原生把 high 当 `-1` ⇒ 拼出 `0xFFFF` ⇒ **跳过**；
否则 `skill = [0] OR (high << 8)`，`level = [1]`，**每一槽都要再过一遍上面第 3 节的六道门**
⇒ 「练过但如今不够需求」的技能在装载时就被丢掉，这是原生行为，重写版不擅自放宽。

⚠ 哨兵必须是 `0xFF/0`，**不是 0**。全 0 尾部按原生会被读成「技能号 0」并真的入库一条（第二条起才被查重丢掉）。
本仓台架把这条钉成了断言（`SelfTestNumericConsumers.cs` 的 `skill-list` 组）。
跨服口径：S21-DataServer 在 `MagicList` 列缺失时把 246 B **全填 0**（`S21-DataServer/src/SelfTest.BatchS.cs`
自证的「缺列: MagicList 246B 全 0」）⇒ 那种角色到 GS 就会带一条技能号 0 的影子记录。
原生同形，不算 GS 缺陷，已按联动口径登记在 `文档/跨服联动缺陷台账_2026-10-26.md`。

### 5 消费腿：0x1E 与 0x4A 现在真的按表裁决

- `0x1E`（`sub_140483860`）六道门后先归一化（`58 ⇒ 40`、`395 ⇒ 392`、`>= 0xBB8` 无效），再分两支：
  - `obj+128 == 1` ⇒ `sub_140464860` 取记录项，整条后续都包在 `if (v13)` 里 ⇒ **查不到就是裸 return**（静默、无回帧）；
  - `obj+128 != 1` ⇒ **把技能号当槽下标**直接取 `obj+1000 + 32×skill` 看 `+12` 哨兵。
    这一支与第 1 节的「82 槽找空位」是同一指针的**两种下标口径**，且那类对象的数组**分配长度未取证**
    （技能号可达 `0xBB7`，远超 82）⇒ 本仓**继续只登记不裁决**，不猜越界语义。
- `0x4A`（`sub_140483CF0`）L27 同样先 `sub_140464860`，取不到即整支静默 ⇒ 本轮起也走表；
  取到之后写 `obj+1074 = rec+10`（族归并号）/`obj+1020 = rec+12`（自号）两格~~仍未接~~：
  ~~`+12` 本模型已知，`+10` 要靠 `sub_1403B39C0` 与 `qword_147122940` 那两格，拿兜底自号冒充就是伪造 ⇒ 计数停手。~~
  ⇒ ★ **2026-10-30 第九轮订正**：`+10` 的三级链已一手取证并落码（见第 2 节 `+10` 条），**L34 的 `obj+1074` 现已真写**
  （宿主侧同判据另见 `GameServerHost.cs:3526-3529`）。**L35 按 `obj+128` 分两档**：`!= 1` 时原生 `v7 != 1` 直接短路 ⇒ 已写；
  `== 1` 时要 `obj+3768` 非空 + `sub_1402BC810`（对象动画时钟）+ 整条 `sub_1402BBC70`（11,783 B 多支，本仓只还原了 BasicDelay 一支）
  ⇒ **不拿单支冒充整链**，只计数 `RageFighterAntiHackChainMissing`。

### 6 本轮落了什么、还欠什么

★ **四道需求门的读列口本仓是真有值的**（本轮复核订正，代码优先）：
`SkillTableXmlLoader.LoadSkillRecordFields` 已把 `+0` Index、`+292` RequireLevel、`+296` RequireEnergy、
`+300` RequireLeadership、`+340` SkillUseType 与 `+344..+404` 的 16 个职业短名列
（`ClassNames` = `DW DK FE MG DL SU RF GL RW SL GC KM LM IK AL CS`，与原生
`sub_1404B5130` 的 switch 分支序**逐个对齐**）写进记录字典 ⇒ `GameObjectSkillRecordTable.ReadField`
对这五组列返回真值，不是 `-1` 哨兵。
所以集成台架日志里那句「保留 1 槽（需求门零丢弃）」的成因是**数据侧只有一条记录**：
测试角色的 DS `MagicList` 是全 0 尾部 ⇒ 只拼出一条技能号 0（第 4 节那条），而技能 0 那条记录的需求本可由玩家满足 ⇒ 不丢。
★ 反过来，**表未装载**时 `recordField` 为 `null`，本仓读口按原生「记录全 0」同形处理 ⇒ 前三道恒过、
职业列读 0 **一条也加不进去**（第 3 节第 4 条那个不对称）。两种失败形态相反，都不许混成「门没用」。

落了：`src/ObjectSkillList.cs`（82 槽 + 门序 + MagicList 装载 + 查找/摘除）、
`ClientSession.Skills`（原生 `obj+1000` 的托管位）、选角装载腿的生产者、
以及 `SkillAttackProtocol` 的四个新表压
（`DurationSkillListSlotsLoaded` / `DurationSkillListRejectedByRequirement` /
`DurationSkillUnknown` / `DurationSkillKnown`）。台架：`--numeric-consumer-test` 的 `skill-list` 组 26 条断言（22 条门序/装载/查找 + 4 条部署件 Skill.xml 实测）。

★ **R199b 已接 `sub_1404850D0` 的 82 槽刷新帧**：`ObjectSkillList.BuildClientFrame` 构造 `C2 ⟨len hi⟩⟨len lo⟩ A0 20 ⟨count⟩ ⟨flag⟩` + 每槽 4B `{slot, skill LE16, (8*level)|((skill/0xFF)&7)}`，主树成功支在 19B 回帧后发送；`SelfTestEnhanceSkillMainTree` 读流并断言 count/长度。

欠（按依赖序）：
① ~~技能族归并号链 `sub_1403B39C0` + `qword_147122940[49]` + 职业序表 `qword_14482EE58`~~ ⇒ **已由第九轮闭合**（三级链落码，见第 2 节 `+10` 条；旧文两处错写已就地订正：`qword_147122940` 是三层 vector 的**强化技能表**而非「第 49 个 dword」、`qword_14482EE58` 只在 AddSkill 侧当 `+16` 组号源，与族归并号链无关）。
② `obj+128 != 1` 那类对象的 `obj+1000` 分配长度；
③ ~~0x1E 命中之后的 `sub_140463800` 资格判定与 `sub_14041FB30` 广播帧（本仓伪码未取到全文）~~ ⇒ `sub_140463800` 早已实装为 `CombatPipeline.CheckSkillDelay`（诚实桩只剩头部快路径与大师树三段公式加成）；**`sub_14041FB30` 广播帧仍欠**（本仓未建模，未取证）。
④ Lua `BridgeFunction_OnValidateSkillUse` 的否决位（S21.1-2 的 ScriptCore.lua 未实现该钩子，已在总账 Lua 侧对照表登记）；
⑤ ~~0x4A 的 `obj+1074`/`obj+1020` 写入（等 ①）~~ ⇒ **半闭**：L34 的 `obj+1074` 已真写；L35 的 `obj+1020/1028` 在 `obj+128 == 1` 档仍等 `sub_1402BBC70` **整链**（本仓只有 BasicDelay 一支），计数 `RageFighterAntiHackChainMissing`。

---

## 四、并发边界（R-A02）

项目规定锁序LuaExecutionGate→ActionSync→地面/网格锁，持会话锁不能反取Lua门。

当前静态反例：`GameServerHost.MonsterCombat.cs:209`持会话锁，:228 DispatchLuaHook；致死经KillPlayer:272/291派发Killer/UserDie。技能尾支`GameServerHost.SkillCalc.cs:196`持受害者锁后也调KillPlayer。`LuaBridgeHost.Dispatch:326`无条件进Gate，底层SemaphoreSlim.Wait。

反向已有生产链：Lua→InjectItemDrop（GameServerHost.cs:1223）→HandleItemDrop→:4376取同一ActionSync。两线程可形成等待环；钩子无handler不能消除此门竞争。同线程可重入也不能解决跨线程环。

★ 2026-11-05 原生复核订正 R-A02：锁序仍为「锁外Lua统计/OnCheckUserTarget → 锁内HP/SD及死亡五连写 → 锁外OnUserDie」。原先将 `OnCheckUserKiller` 解释成死亡否决门是错的：`sub_1404AC880` 351行的实际写点为 `PKCount(+340)`、`PKLevel(+344)`、`PKTime(+348)`，没有Live/State/DieRegen死亡写点；`sub_1402BD460` 行2289先要求双方Type==1才进入该钩子所在块，行2340结果只控制行2409的 `sub_1404B18A0`（敌对/反击记录+644..+688），随后无条件汇合LABEL_737。故怪物攻击、玩家技能/爆炸伤害与KillPlayer均撤去这个自造死亡门，并删除“锁外预判非致死、锁内致死则整击作废”。致死分类和落血统一在ActionSync内完成，脚本通知仍锁外，不引入ABBA。CheckUserKiller的真正PK/敌对消费链仍归G-07/08/21，未因删除误接宣告已实现。

验收：`IntegrationSelfTest.LockOrder.cs`（`--lock-order-test`，也已挂进 `--integration-test`）——注入腿在门内持受害者的 `ActionSync`，生产腿走真实客户端 0x19 致死技能；`LuaExecutionGate.EnterProbe` 在申请门的瞬间用 `Monitor.IsEntered`（按当前线程持有权）查会话锁，命中即违例。8 轮交叠、门申请 118 次、违例 0；把钩子挪回锁内的变异则记到 24 次违例 ⇒ 这台架确实能抓这条环。★ 2026-10-30 注入腿余支结案：注入腿不再自己 `lock`，而是在 `Gate.Run` 内直调生产入口 `LuaCalcHostApi.InjectItemDrop`（真物品 4096 青铜甲、落点先过地图 `.att` 可落格门）⇒ 「持 Lua 门等会话动作锁」这条等待由生产 0x23 路自己产生；现值 8 轮 · 门申请 166 次 · 违例 0 · 真物品落地 8。变异对照重跑（把 `OnItemDrop` 挪回锁内）⇒ 违例 32 记红，日志 `evidence/gs-gap-repair-20261030/lock-order-mutation-red-20261030.log`。仍开的余支只剩 `0x22/0x26/0x24` 三条路径上 ActionSync 的覆盖本身（代码地图 §四-40⑥ 老账）与台架预算时序债。

## 五、容器、仓库与个人码

| 0x24旗 | 原版容器 |
|---|---|
| 0 | 背包+1176，239槽；装备是背包0..11 |
| 1 | 交易窗+1192，32槽 |
| 2 | 仓库+1216，240槽 |
| 3/5..20/27 | 合成+1248 |
| 21 | 特殊+1288 |
| 22 | Muun+1320，103槽 |

仓库装载由sub_1404BA590开仓DG回程承担，**不是选角装载**。原版先检查窗口“请求已发、尚未全开”，0x81金币与0x83密码则要求全开；本仓Loaded门不能据此误判为额外限制。

仓库逐槽25B解码为312B并入8列栅格，基础15/扩展30行，放不下的记录丢弃；空槽回编码为空哨兵。存仓源域/扩展行、时效、防重及目标网格先验；取仓手续费sub_1404B9DF0=Level²×0.1×0.4，有密码加2×Level并按百/十取整；先扣背包钱，否则仓钱。回帧24B C3 18 4B，失败附源槽/外观，成功附目标。

0x81内码/wire0xC4，方向0/1、金额1..0x7FFFFFFF；存不查锁，取要求+1236!=1；手续费两边都不够整笔回滚。成功C1 0C B7 01带两钱，失败B7 00两钱清0；方向>=2及窗口门失败零本请求回帧。0x83/wire0x9D设/解/清密码，state 10/12/11/1/13/0按sub_1404BA3E0复刻。

个人码sub_1404A9040通常取min(10,strlen(存量))做strncmp：空存量恒过，供串比存串长可前缀接受，不能擅改等长。PersonalCodeChange或特性表65项选4B前缀支；后者未建模。+153..166账号码仅有Lua strncpy_s写点和断线清零，无DS回程来源。角色删除、公会0x53复用同一核；不能为填值猜DS字段。

证据：[仓库](evidence/gs-warehouse-2026-10-29/manifest.txt)、[金币](evidence/gs-warehouse-money-2026-10-29/manifest.txt)、[个人码](evidence/gs-personal-code-2026-10-29/manifest.txt)、[穿戴门需求块原文](evidence/gs-equip-requirement-20261030/raw_sub_140390730.c)。

## 五之补 · 穿戴门 `sub_140390730` 的需求块

一手 = `ida_pseudo/GameServer_pseudo/shard_015.json:0x140390730`（193 行全文，已存
`evidence/gs-equip-requirement-20261030/raw_sub_140390730.c`）。

**参与判据的三组偏移**（`a3` = 312B 槽记录，`a2` = 玩家对象）：

| 记录列 | 含义 | 玩家侧比较项 |
|---|---|---|
| `+6`(i16) | 主码（`> 0x2BFF` ⇒ 直接拒） | — |
| `+10`(u8) | 该件的 `Slot`（`0xFF` ⇒ 拒） | 目标槽 |
| `+110`(u16) | 需求 Strength | `a2[232]+a2[280]` |
| `+112`(u16) | 需求 Dexterity | `a2[236]+a2[284]` |
| `+114`(u16) | 需求 Energy | `a2[244]+a2[292]` |
| `+116`(u16) | 需求等级 | `a2+1924 + a2+184`（MasterLevel + Level） |
| `+118`(u16) | 需求 Vitality | `a2[240]+a2[288]` |
| `+120`(u16) | 需求 Leadership | `a2[248]+a2[296]` |
| `+250`(u16) | **本件自带的减少需求 Strength** | 从 `+110` 里**扣掉** |
| `+252`(u16) | **本件自带的减少需求 Dexterity** | 从 `+112` 里**扣掉** |

**两支的判据形状**（`:53..59` 与 `:65..71`，逐字对照）：

```
masteryAlt = (KindA == 15 ∧ bit15∈MasteryKindMask)
           ∨ (Class == 1 ∧ KindA ≤ 0x37 ∧ bit 命中 ∧ Index < 512)

分支一（masteryAlt 成立，:53..59）：
  拒 ⇔ (Str和 < +110 - +250  ∧  Ene和 < +114)  ∨  Dex和 < +112 - +252
      ∨ Vit和 < +118 ∨ Lead和 < +120
分支二（其余，:65..71）：
  拒 ⇔ Str和 < +110 - +250 ∨ Dex和 < +112 - +252 ∨ Vit和 < +118
      ∨ Ene和 < +114 ∨ Lead和 < +120
```

两点必须按一手读，不能凭直觉：
1. **替代需求**只在分支一：那里 `Str` 与 `Energy` 是**一对 AND**（力量够 *或* 能量够就行），
   而 `Dex/Vit/Lead` 各自是独立 OR。旧实现把它写成 `Str ∧ Dex` ⇒ 「力量足而能量不足」的角色
   会被错拒（比原版严）。本轮按一手改回 `Str ∧ Energy`，台架 `equip-gate` 用
   「KindA=15 · 需求 Str 100 / Ene 400 · 玩家 Str 200 / Ene 300 ⇒ 放行」钉住这一支。
2. `+250/+252` **两支都参与**且只作用于 `Str`/`Dex` 两列（`Ene/Vit/Lead` 没有减免列）。
   减法走 `u16 - u16` 的 int 提升 ⇒ 减免大于需求时阈值为负、该轴恒过（原版自伤也不自修）。

**现网效应**：`+250/+252` 的**生产者**在物品生成/DB blob 那一侧（本仓尚无写者，
`ItemRecordDecoder` 的 25B 位包也不含这两列）⇒ 接线后运行时读到的是 0，与接线前逐位一致；
真正改变行为的是**分支一的配对**（对法杖/书类放宽到与原版一致）。
两列现在能从记录读，等 G-02 生成链落地就自动生效，不必再改判据。

台架：`--numeric-consumer-test` **186 断言**（`equip-gate` 轮 9 条：两支各正反例、
减免大于需求、拒绝理由同时打印扣减后需求与两列原值）。

### 五之补二 · 对象容器接线表与分配尺寸（`sub_1403B7EF0` + `sub_1403B8790`，2026-11-02 R187/R189 一手）

**这张表回答的是「对象上那些容器是谁造的、多大」** —— 三个函数串起来就是全貌：

| 函数 | 角色 |
|---|---|
| `sub_1403B8790(表)` | **构造器**：把 72 个容器逐个 `new` 出来（`sub_1404FFDD8` = 定长 new、`sub_1404FFF4C` = 另一路分配、`sub_1404FFE14` = 池化 new），指针写进表的 `+8·N` |
| `sub_1403B8590(表)` | **清零器**：把整张 624 B 表抹成 0、`dword[0] = -1` |
| `sub_1403B7EF0(a1, index, 表)` | **装配器**：只对 `index >= 23000`（玩家对象）那一支，把表的 71~72 个 qword 搬到对象上 |

调用侧：`sub_14035DF70`（服务器引导：`CreateMutexA("Could not open GameServer")` + `memset(qword_14A0FAE30,0,0x16B0)`，`表` = 栈上 `v26[632]`）与 `sub_1404A7E70(n20000, …)`（先 `sub_1403B8590` 清零、再填 `[0] = 序号|0x100000000`、`+8 = GetTickCount()`、整表拷到 `v22[39]` 后调用）。

| 对象偏移 | 表槽（`a3+`） | 分配尺寸（一手） | 身份 / 备注 |
|---|---|---|---|
| `+1176` | `+88` | **74,568 = 239×312** | 背包基址 |
| `+1248` | `+136` | **9,984 = 32×312** | `slot32`（G-42 未建模） |
| `+1288` | `+152` | **9,984 = 32×312** | `vault32`（G-42 未建模） |
| `+1320` | `+168` | **32,136 = 103×312** | `muun103`（G-42 未建模） |
| `+3968` | `+288` | **1,680 = 5×336** | `misc5x336`（G-42 未建模） |
| `+1264`?/`+980` | — | 0x44C0 / 0xCE40 = **50×352 / 150×352** | `gremoryCase` 两档（不在 71 对里，另有装配点） |
| `+5192` | `+480` | **31,792（0x7C30）** | 个人商店请求对象（`sub_1402DD990` 构造；0x22 的 `PersonalShopReqDB` 门读它） |
| `+5328` | `+536` | **40（0x28）** | 属性聚合 #13（`sub_1401A3A50`）的入口结构 |
| `+5360` | `+560` | **28（0x1C）** | 防复制/摊位对象（`sub_1402448D0` 门③） |
| `+5496` | `+584` | **171,752（0x29EE8）= 530×324 + 32 B 尾** | 属性聚合 #14/#15 共用的结构（构造器同处写 `n530 = 530`、尾段 `+171732 = 2086` / `+171740 = 100`） |
| `+5696` | `+600` | **72（0x48）** | 还原事务对象（0x22 的 `CharacterRestore` 门读它） |

★ **纠错（R189）**：上表 `+5496` 早先被记成「50 × 324 B」—— 那是**驱动里 `i = 3..49` 的循环上界**，不是分配尺寸；真 `.text` 立即数扫（`mov ecx, 0x29EE8` 无命中 ⇒ 走 `sub_1404FFDD8(0x29EE8u)` 这一路）与构造器的 `n530 = 530` 一起定死为 **530 条 × 324 B + 32 B 尾**。`0x3F48`（50×324）在镜像里 **0 命中**，可作反证。

★ `gremoryCase`（`sess+980`，4 类 50/150×352）**不在**这 71 对里，但它的两档尺寸（`0x44C0` / `0xCE40`）确实在同一个构造器里分配 ⇒ 装配点不同、构造点相同。

**两条后继**：① 构造器 `sub_1403B8790` 的调用者是引导腿（`sub_14035DF70`）⇒ 容器是**每会话/启动期**造好的，不是玩家进场时按需造；② `+5328` / `+5496` 的内容由谁填（不是谁造）仍未定，`sub_1403B8590` 只清零，`sub_1404A7E70` 只写 `[0]` ⇒ **填内容的那一侧仍未找到**，这是 #13/#14/#15 落码前的最后一道前置。

**对 0x22 两道事务门的直接含义**：`CharacterRestore` 读的 `obj+5696` 与 `PersonalShopReqDB` 读的 `obj+5192` **都是会话侧对象**（`a3+600` / `a3+480`，各为 72 B / 31,792 B 的实分配），不是「待回计数」。本仓当前用 `JoinRestorePendingCount` 顶替它，语义不同（那条是 JS `C1 12 40` 账号上报的待回计数）⇒ 这就是 G-45 A①「上移会永久拒拾取」的根因：**要上移门，先得把 `a3+600` 那个 72 B 事务对象建模出来**。

## 六、商店与物品记录

**15B外观不等于25B数据库记录**：sub_140392DA0是客户端外观，FUN_140379720/FUN_140379B20是DB记录；DB25序列号[3..6]大端。混用会把0x0064编成0x3F64、0x1900编成0x3F00。InventoryLedger已修；回归须做解码往返，不能只钉手抄偏移。DS GremoryCase把25B ItemInfo不透明保存，转换支也在同一位置写序列号。

个人商店GS-EX-07编码、08购买pending清理、14台架三问题已修：活动pending按Id+SessionToken，释放槽后转detached表（TTL10min/上限64），不确定结果写RecoveryRequired。GS-EX-09非Zen/次价、10 Muun/type32、11 Bot/U6、12自动对账、13异步帧语义仍开；只有恢复日志不等于有重放消费者。

NPC商店29店/62tab/1772件为装载快照；ShopManager按中序首个NPC匹配，店XML非法注释先剥离。开店B2页签、31商品、53税率帧；0x32中性5B ack成败均发，成功追加入包及金币；0x33卖价基价/3，若干特殊码固定价。Value缺失的零价须按数据事实区分。证据：[NPC商店](evidence/gs-shop-2026-10-29/manifest.txt)。

### 六之补 · 物品分解 CG 0x35 的门链（R199 复核；本仓已实装）

★ **旧文纠正**：`sub_1402448D0` 不是「个人商店上架算价预览」，而是**物品分解**请求
（分发器 `case 53` → `0x35`，executor `sub_140244230`）。旧稿把执行体 `sub_140244230`
误读成算价器、把 12B 帧误读成价格帧，现按伪码全文更正。

**请求**：`[3]` = 背包槽（12..238）、`[4]` = 费用档（1 = `NeedMoneyManual`，2 = `NeedMoneyAuto`，
其余 0 费）。**回帧 12B** `C1 0C 35 ⟨success⟩ ⟨resultIndex i32 LE⟩ ⟨count i32 LE⟩`
（常量 `3476673 = 0x00350CC1`；成功 `[3]=1`，失败 `[3]=0` 且 8B 载荷为 0）。
成功消耗另有 **5B** `C1 05 28 ⟨slot⟩ 01`。

**外层门序**（逐条伪码）：
① 会话 state==3 / Type∈{1,6} / close≤0 / 非 MapServerMove；② `InterfaceWord &3 ==0` 或
`&0xFFC0==0xC0`；③ `obj+5696` 事务对象 `*v8!=1`；④ `obj+5360` 反重复 `*v9!=1`；
⑤ `obj+5192` 商店请求 `*(v10+1)!=1`；⑥ 槽域 12..238；⑦ `sub_1404AED80` 防复制返回 1；
⑧ `i_34` 衰减清单**未命中**；⑨ `sub_1402446F0(...) == 0`（资格）。

**执行体**：按 `sub_140379080`（套装）/`sub_140379490`（Errtel）/20 组 79（Guardian）/
限时过期（`+230==1` 且非 `+229 && +232`）/28 组（Artifact）分类 → 查 `ItemDecomposition.xml`
44B 行 → Zen 门槛 → `rand()%10000` 按 Normal/Rare/Epic 累计取索引 → 扣 Zen、清源槽、
发 5B、按 `AcquisitionCount` 逐件 `sub_14034CF90`（`ItemBagMode=0` 走 235 背包直投；
非 0 走事件袋 + 255 特殊容器）→ 12B 回帧。

**本仓**：`ItemDecompositionPolicy.cs`（分类 + `sub_1402446F0` 资格逐支 + 结果选择）·
`GameServerHost.ItemDecomposition.cs`（门序/扣费/清槽/取号/回帧）·
`ItemDecompositionProtocol.cs`（0x35 帧层）· 台架 `SelfTestItemDecomposition` 13 断言。
**仍开项查 G-47**（真客户端 + 真 DS 端到端）；`ItemBagMode!=0`（部署 5 行全 0）归 G-02。
★ 末尾 `sub_1401AC690(obj+668, obj, 12, 1)` 经 R199 复核**不是分解尾腿**，而是
`BattlePassUser::CheckMissionComplete`（任务 12 进度 +1，日志 `[BattlePassUser][CheckMissionComplete]`）
⇒ 归 BattlePass 任务状态模型，不在分解族重复排期。`obj+5360` 反重复会话态未建模（按未置位处理）。

## 七、掉落、袋与持久奖励

普通掉落sub_1403C1540按物品优先、未命中才金币；候选等级桶、账号/地图率及选项逐段截断，DropType30。ItemDrop.xml特殊掉落可先短路；卓越池等级减25、套装/socket等不能用Common支代替。Lua/爆炸对怪物的伤害应走MonsterWorld.TryHit产生MonsterKilled，不能只MarkDead漏贡献/经验/掉落。

### 七.1 ItemDrop.xml 特殊掉落（2026-10-30 一手定界；**R198 装载器已实装，消费者未接**）

装载器 `sub_140388E20`（`shard_015`，全文 `evidence/gs-gap-repair-20261030/raw_0x140388e20.txt`）：
逐 `<ItemDrop><Info …/>` 建 **72B 记录**，追加进全局 `xmmword_142C0EFB8`（条数 `dword_142C43B78`，
装载前先整体清零）。按解析序落字段（缺属性的默认值一并记）：

| 偏移 | XML 属性 | 缺省 | 偏移 | XML 属性 | 缺省 |
|---|---|---|---|---|---|
| +0 | Index | 0 | +36 | Option6 | 0 |
| +4 | Level | 0 | +40 | Duration | 0 |
| +8 | Grade | 0 | +44 | Durability | **−1** |
| +12 | Option0 | 0 | +48 | MapNumber | 0 |
| +16 | Option1 | 0 | +52 | MonsterClass | 0 |
| +20 | Option2 | 0 | +56 | MonsterLevelMin | 0 |
| +24 | Option3 | 0 | +60 | MonsterLevelMax | 0 |
| +28 | Option4 | 0 | +64 | ItemBagIndex | 0 |
| — | Option5 (+32) | 0 | +68 | DropRate | 仅属性在场才写 |

消费者 `sub_140389F20`（全文 `raw_0x140389f20.txt`），调用点在 `sub_1403C1540:757`
——位于事件袋 `sub_1403818C0` / `sub_140429F50` 之后、普通候选池之前；**返非 0 ⇒ 整条普通掉落不再走**。
逐行判据（`LABEL_29` = 跳行）：

1. `+0 Index ≤ 0x2BFF` 且 544B 表有该项；
2. `+48 MapNumber ∉ {−1, obj+358}` ⇒ 跳；
3. `+52 MonsterClass ∉ {−1, obj+180}` ⇒ 跳；
4. `+56 MonsterLevelMin ≠ −1 且 > obj+184` ⇒ 跳；`+60 MonsterLevelMax ≠ −1 且 < obj+184` ⇒ 跳；
5. 率 = `sub_1402D49C0(class, killer, **type 3**, DropRate, Index, Level, class, level)`；
   6169 与 7181..7199 两组另有 `dword_140B6F050/58/60` 门（命中则该次率归 0）；
6. 有效值 = `dword_1444D4670[killer+2012] * 上值`，再 `shr5`（含符号修正）；`DropRate == −1` 时按 1,000,000；
7. 每行权重 = `1,000,000 / 有效值`（>0 才入表），累加成区间表；`total == 0` ⇒ 不投；
8. 命中后：`ItemBagIndex(+64) ≠ −1` 且 ≤ 0x62 ⇒ 走该活动袋 `sub_140380DA0`；
   否则以 `+4 Level` 作预置值再过七个 `ItemOptionRate` 消费器（选项率的行键取 `+12`（`Option0`）；
   `sub_14039FAA0(a1,a2,a3)` 的 **a1（`+44`）不参与查表、a2（`+12`）才是树键、a3 是出参**），
   最后进 `sub_14034CF90` 取号链。

★ **2026-10-31 复核：① 已解除，② 余量收窄，真正的硬前置只剩速率修正表**：
① **`+12` 不是字段序错误** —— 装载器 `raw_0x140388e20.txt` 的 store 序列与消费者 `raw_0x140389f20.txt` 的
   `0x14000000C + 72*v9 + 46198712` 逐位对齐：`+12` 就是 XML `Option0`。消费者把它作为
   `sub_14039FAA0(a1,a2,a3)` 的 **a2 = 选项率树的行键**，`+4`（XML `Level`）是速率值/兜底等级；
   `sub_14039FAA0` 体内 **a1（=+44）根本不参与查表**（只有 a2 走树、a3 是 16 权重抽样出参）⇒
   旧「属性名冲突」是误读，记录字段序无需重排。
② 6169/7181..7199 的 `dword_140B6F050/58/60`：`140B6F050` = `CrywolfPenaltySwitch`、
   `140B6F060` = `CrywolfPenaltyJewelDrop`、`140B6F058` 唯一写者 = 运行期 `sub_1403423F0`
   ⇒ 这一门是 **Crywolf 完场惩罚**，默认（未开 Crywolf）`058 != 1` ⇒ 门不生效，不是常态化缺口。
   `+44`（XML `Durability`）在该调用里被忽略，但**是否在后续取号链被读仍未证**。
③ **仍不可实装的硬前置**：`sub_1402D49C0(class, killer, type3, DropRate, Index, Level, class, level)`
   本身是 **30 组 × 11 dword 的速率修正表**（组头 `dword_140B1272C[20*i]==2`，条目 +1..+4 按
   `killer+2012` 的类索引取百分比，type 0..2 加算 / 3..5 补差 / 6..8 加绝对值）；
   **该表的装载器不在 2026-09-05 伪码快照里**，表未装载时函数返回原值；再加上
   `dword_1444D4670[killer+2012]` 的每账号/每角色倍率生产者未定 ⇒ 现在接线只能产出
   「率可能偏离原生」的假实装。故本项仍按**开放缺口 + 判据已定界**保留，不落码。
数据侧：`Data/Item/ItemDrop.xml` 在原生包副本与本仓 `S21-GameServer/Data/Item/` 均存在（**56,207 B / 198 条 `<Info>`，2026-11-02 复核**），随构建进入运行目录。

**R198 落地（2026-11-02）**：`ItemDropSpecialTable.cs` 按上表逐字段解析（72 B/条、最多 3,000 条、
`Durability` 缺属性 = −1、`strtol` 十进制 / `0x` 十六进制、`Name` 原生不读），
由 `GameServerHost.LoadDataPlaneB6` 按 `[PathInfo] ItemDrop` 装载并安装；部署件实测 198 行。
**消费者 `sub_140389F20` 仍不接** —— `sub_1402D49C0` 的 30×11 速率表装载器不在 2026-09-05 伪码快照、
`dword_1444D4670` 倍率生产者未定，直接接线只能产出偏离原生的率 ⇒ 维持开放（G-02）。
验证：`--loader-b6-test` 19 断言（198 行逐字段 / 缺省 −1 / `0x` 与前导零 / 3000 上限 / 宿主装载）、
`--data-audit` 29/29。

MUDEVS用Data/EventItemBag（S21快照424），IGCN用ItemBags；不能混发行血统。Ex vector非空时整体改道sub_140386AB0，每条Config独立roll并各产一份；全部不中不发金币，不用classic的ItemDropCount/DropZen。开箱分支sub_140384DC0独立，不能用怪物袋结案覆盖。

| Ex结构 | 取证布局 |
|---|---|
| vector | bag+32088 begin、+32096 end、+32104 cap；前8B头用途未证 |
| Config | 3704B，+0 Index/+4 DropRate/+8 EqualAttributes/+16起20个DropInfo/+3696计数 |
| DropInfo | 184B；12标量、16职业旗、+112/+136/+160三个ItemEx/Ruud/CashShop vector |
| ItemEx/Ruud/CashShop | 60B/12B/28B；Config按Index归组，子项按Section归组 |

账号/职业旗缺省1，其余标量0；职业映射KM=11、LM=12按名字匹配，不能跟XML书写序走。Config容量本仓截20并计数，原版有越界行为；本仓加权抽取用roll%total而原版用高位乘法，不保证逐位同源。socket、成对套装表、errtel等未建模面必须显式拒绝，不能生成DS有选项而本地无选项的记录。

Ruud帧是dword总额+dword增量，不是int64总额。未发送奖励（DS未连/批次拒收）才落持久outbox，按容量切块、原子落盘，1s拍经会话槽+账号+角色及活动状态重放；坏件/异主/过期隔离。已发出后超时不盲重放。原版没有这条补偿腿，属于本方工程实现。证据：[outbox](evidence/gs-reward-outbox-2026-10-29/manifest.txt)。

## 八、公会、JS与EXDS协议

公会0x52：C2头、len=56+13N，上限1096，GS本地镜像生成，无DS往返；0x66为60B C1 3C 66，按请求公会号查镜像，**不要求请求者本人有公会**。0x53三支由is-master×name1==self判退会/踢人/解散，个人码在包[13..22]；前两发DEVS[7]=0x33、解散发0x31，32B请求。客户端结果C1 04 B1 result。★ 2026-10-30 补上回程第二节：DS `0x33` 回程结果字节 == 1 时，`sub_140358A70` 在 23000..25999 里找「`+24==3` ∧ `+700>0` ∧ `+142` 名字与回程成员名逐字相等」的离队者，发 **`C1 05 5D ⟨idxHi&0x7F⟩ ⟨idxLo⟩`（5B）** 给他**本人**，再沿他 `+1120` 的 75 格视口表把同一条帧发给每一格 `type==1||6` 的邻居，**然后**才清 `+700..+728`。帧形逐字节 = `LOWORD=1473(0x05C1)` + `BYTE2=93(0x5D)` + 大端索引带 `0x7F` 掩码；同一函数另一支的 `C1 04 B1` 用 `LOWORD=1217(0x04C1)` 且**无掩码** ⇒ 两条索引写法不可互相「统一」。本仓已接（`BroadcastGuildLeftNotice`）；真 socket 台架只钉得住本人那一帧（单客户端 ⇒ 邻居集为空），邻居那一支由 `ViewportTables.BroadcastSeenBy` 的 1/6 过滤承担。证据：[公会帧](evidence/gs-guild52-2026-10-29/manifest.txt)。

JS换服0x03请求64B，源服[44..45]；回程目标[46..47]、tick[52..67]、剩余秒[68..71]。客户端B1/01（69B，wire96）认证后0x04身份来自AccountIndex[80..87]；指路C3 28 90 01共40B，失败全零；无目标表命中走C1 12 10 CHANGE兜底，不虚构地址。入站身份门校槽、活对象、账号与已采纳AccountIndex。

EXDS隧道C2/C4长度按大端，内外长度分别验；好友/邮件等回程已经接，不能继续引用早期“全部不消费”。GS到ChatServer没有直连上游，客户端直连ChatServer；EXDS须先代发0x50准入。

G-30私有扩展：CA→66运行58B（原生26B）、CB→74运行48B/32B（原生32B），尾16B IP供我方EXDS授权。原生EXDS不读/不转发尾槽；“原生GS→我方EXDS”缺IP可能断准入，不能只按反方向推影响。验原/改GS×原/改EXDS四组合及C4真实线路，台架绿不足以消债。

07/00取号无nonce，会话最多一个pending；不确定发送/超时后隔离至重登，防迟到回包套新请求。回复serial32位在[36..39]，零号主动拒绝；真DS/SQL的唯一号、无行、NULL和DB故障另验。

### 八之补 · `07/00` 回包的**目的地字段**（`reply[34]`）与「背包直投」那条腿（2026-11-02 R186 现挖；★ R192 已实装 235）

取号回包不是只有「地面」一种归宿：`sub_14034B160` 在通过名字/序号两道门后按 **`reply[34]`（= 请求里那个 Map 槽）** 分派，`reply[78]==1` 先走拦截支（回「你不能再从这里拿到更多 %s」语言串）。五个目的地分支：

| `reply[34]` | 归宿 | 一手证据 |
|---|---|---|
| **235** | **背包直投**（★ R192 已实装） | `case 235`：`sub_140378DE0` 清记录 → 填 `serial@36` / `count/耐久@43` / `@64` → `sub_140287700` + `sub_140221CD0`（索引 40 + 选项 53 两腿的属性钩）→ `sub_14037A450` 填 312B（与地面掉落**同一个填充器**）→ 6660/6661/10487..10490/10496 走 `sub_14037E2B0(rec,1,0)` → **`sub_140391710(表, 对象号, rec, 1)` 放格并返回槽号**（0xFF = 放不下）→ 22B 外观帧 + 12B（条件）/ 18B（有选项）/ 变长（缪恩/时限） |
| 236 | 另一类直投（`sub_14035AF30` / `sub_14035C330`） | `case 236` |
| 237 | Muun 兑换腿 | `case 237`，带 `[MuunSystem][MuunExchange][CheckAndDelItemMuunExchange][ItemDelFail]` 日志 |
| 254 / 255 | 特殊容器（`n255` 预置值参与） | `if (n255_1 != 254)` / `!= 255` 两支 |
| 其它 ≥ `0xF5` | 只有 `dword_1444D42C0 == 1` 或 `sub_14029B110(map, 21)` 才放行 | 函数头那组门 |

**235 支的落格与回帧**（★ R192 一手复核并实装；`sub_14048E280` 是发送原语）：

- **放格** `sub_140391710`：按 `obj+2000` 扩展档扫 8 列 × **8/12/16/20/24** 行（0..4 档，≥4 取 24），
  每格先查占用字节 `obj+1184` 为 `0xFF`，再进 `sub_1403914E0` 验列/行/分区上限与
  `宽×高` 全空；宽高取 ItemTable 消费基址 `+32/+36`（= 数组首项 `+24/+28` 的 Width/Height）。
  命中后把 312B 记录整拷到 `obj+1176 + 312×slot`，再由 `sub_1403911A0` 写占用区；
  放不下返回 `0xFF`，**此时 235 支一帧都不发**。本仓等价物 = `InventoryGrid.TryAllocate`。
- **22B 外观帧** `sub_14039CD40` → `C3 16 95 <slot>` + 15B `EncodeAppearance15`。
  **这才是落格的主通知帧**（原 `sub_1402AF170` 是物品计数汇总，不是 12B 帧）。
  成功落格后**必定发**；本仓 `BuildGetReply((byte)slot, item.EncodeAppearance15())`。
- **18B 选项帧** `sub_14024CC00`（只有选项存在时才发；0x24 换码传强制旗 0）：
  `C2 00 12 10 | 21 | storage(0=背包) | 01 00 | slot | code1 | level1 u16 | code2 | level2 u16 | code3 | level3 u16`。
  三个选项字 = 槽 `+276/+278/+280`：`code = word & 0xF`、`level = word >> 5`；
  低 4 位为 0 ⇒ `code=0xFF`、`level=0`。门 = 任一 `word != 0xFFFF && (word & 0xF) != 0`。
  本仓 `ItemFamilyProtocol.HasDirectInsertOptions` + `BuildDirectInsertOptionFrame`。
- **12B 计数帧**：仅当 `reply[60..63] != 0` 才发；常量 `315755713 = C1 0C D2 12`，
  `[4..5]=主码`、`[6..7]=槽`、`[8..11]=reply[60..63]`。本仓 `BuildExtraNotify`。
- **变长帧** `sub_1402A9CE0`：缪恩/时限记录展开，本仓未建模（登记）。

★ 另外 `obj+4107`（= `0x100B`）是一个 **6 值「待接收模式」**，非 0 时**替换**上面那批帧：

| `obj+4107` | 帧 |
|---|---|
| 1 | `C1 07 55 75 …`（7B，第 5 字节 `<slot>` 后置 1） |
| 2 | `C1 07 78 01 …`（7B） |
| 3 | `C1 06 70 00 …`（6B，`[4]=0`、`[5]=<slot>`） |
| 4 | `C1 06 55 91 …`（6B，`[4]=<slot>`、`[5]=1`） |
| 5 | `C1 06 55 91 …`（6B，`[4]=<slot>`、`[5]=2`） |
| 6 | `C1 06 55 30 …`（6B，`[4]=<slot>`、`[5]=1`，并清对象 `+1276`） |

**R192 落码结论**：① 放格语义 = 上表 `sub_140391710` + `InventoryGrid`（后者此前已按同一函数建模）；
② 18B 帧逐字段已定（见上）；③ `obj+4107` 默认值 0 时原版**不发特殊帧并把它清 0**，
故默认路径可直接实装，1..6 五支仍因写者未定位而不落码。235 直投由此接线：
`GameServerHost.ItemSerial.HandleItemSerialReply` 在 `drop.Map == 235` 时走
「`TryAllocate` → 312B 落槽 → 22B → 可选 18B → 可选 12B」；
0x24 满堆换码（`sub_140392170`）在换码命中时清目标 + 5B + 提交 235 取号，**该行已闭**。

仍在 235 之外的边界：目的地 **236/237/254/255** 四支、`obj+4107` 的 1..6 五种待接收帧、
`sub_1402A9CE0` 的缪恩/时限变长帧 —— 分别登记，不冒充已通。
ItemCoint 的造物腿现在已有落点（`SubmitInventoryCreate`），但 `GameServerHost.Coint.cs`
成功支仍只发通知、未调用该腿 ⇒ G-45 只闭「0x24 满堆」半边，不闭 ItemCoint。

## 九、扩展读取与数据消费

扩展请求绑定当前会话/账号/角色，独立64位关联号在DS回显[24..31]，不再解释为真实socket；保存循环间隔15s、幂等读最多4次，断线/换角/换季失效。对未恢复数据不造默认写回。

初始只读契约：18/07请求276B/回280B，WCoinP@[276..279]，保留-1；10/00请求56B/回448B，QuestWorld400B@[43..442]；90/20有行@[32]、五字段@[36..55]；F2/05回208B含160B恢复列表。后续客户端链与各族边界见主账三。

XSV专项一手地址：商城余额1402DE100/1402DFAC0，BattlePass140347EB0/1401A96E0/1401AD420，死亡提示140022400；其余全文摘录和SHA见 [XSV manifest](evidence/xsv55-60-2026-10-29/manifest.json)。14个出站注册候选点不是候选全部可达的证明；转发适配器不是新增业务族。

数据面按件→装载→访问→生产消费分层。Common.dat真件/复制已补，SkillDamageCalc.TryCompute已有生产调用；MagicField 与 ChaosMix/Custom 两张表则不能用加载日志认完成（ChaosMix 缺的是整块合成面：`0x86/0x87/0x88`、`0xE8` 全是「有名无实现」，配方面未装载）。数据账历史193件三段链未全量重审，不沿用旧比例。EnhanceSkillTree存在扁平/嵌套路径，按实际配置钉加载文件。

### 九之补 · Event.dat 活动开关族的两条生产消费腿（2026-10-30 结案口径）

★ 先订正一句旧表述：`EventInfoTable`/`ChaosMixInfoTable` 的类注原先都写「全伪码库扫槽号只命中装载器自身」——**这句是错的**。只按裸偏移字面量搜会漏，原版访问这批槽走的是解析后的具名全局；`tools/gs_numeric_consumer_evidence.py` 解析基址后，Event.dat 槽区可查 **182** 条引用（清单 `docs/evidence/numeric-consumers-2026-10-29/config_global_references.tsv`）。槽号→全局的映射式已两处交叉验证：`addr = 0x1444D4AD8 + (slot − 15738) × 4`（血堡 `15857 → dword_1444D4CB4`、BossBattle `15945 → dword_1444D4E14`）。

**腿一 · 八族 `SetState BLANK` 门控（`0x1403D8CE0`，444 行）** —— 每族读自己那一个 Event 槽，决定「跑该域自己的 routine 并把状态位置 1」还是「状态位写 0 + 打 `SetState BLANK`」：

| 族 | 键（槽） | 原生判据形状 | else 支 |
|---|---|---|---|
| BloodCastle | `BloodCastleEvent`（15857） | `if (x)` 非零 | 八槽循环 `for j in 0..8`，步长 213 dword |
| CastleDeep | `CastleDeepEvent`（15864） | `if (x)` | `sub_1402E3050` |
| ChaosCastleSurvival | `ChaosCastleSurvivalEvent`（15903） | `if (x && (模式==2 ‖ dword_1444D42A8==1))` | ★ 第二项未解析 ⇒ 本仓只给 `Unresolved` |
| DevilSquare | `DevilSquareEvent`（15916） | `if (x)` | 七槽循环 `for n in 0..7`，步长 230 dword |
| TormentedSquare | `TormentedSquareSwitch`（15942） | `if (x == 1 && dword_1444D42B8 == 1)` | ★ 第二项未解析 ⇒ `Unresolved` |
| DoubleGoer | `DoubleGoerEvent`（15918） | `if (x == 1)` 只认 1 | `sub_1401F35C0` 一族 |
| TormentedSquareBattle | `TormentedSquareBattleSwitch`（15940） | `if (x == 1)` | `sub_1401E7350` |
| BossBattle | `BossBattleEventSwitch`（15945） | `if (x)` | `sub_1401B2BA0`（= 50 槽排期机本体） |

⇒ **两种形状必须分开**：值 2 在 `BossBattleEventSwitch` 上算开、在 `DoubleGoerEvent` 上算关；并成「非零」就是伪造。入口腿另有同键的第二处读点（`0x1402D35C0` L41 `if ( !BloodCastleEvent && dword_1444D42C0 == 1 )` ⇒ 拒），本仓据此把「开关关」单列成 `EventEntryReject.SwitchOff`。★ **2026-10-30 定名**：`dword_1444D42C0` = `[GameServerInfo] IsInstanceServer`（装载器 `sub_14044FB10` 的 `a1+60880` 一手；部署件 = **0**）⇒ 该门按 `!BloodCastleEvent && IsInstanceServer==1` **精确**判定，普通 GS 即使血堡关也不静默。部署件里八族只有 BossBattle 开着（其余七族在该件里没键 ⇒ 取装载器第三参 0）。

**0x9A 入场腿的落点/传送（2026-10-31 伪码 + IDA 反汇编定界）**：`sub_1402D35C0` 门后按 `IsInstanceServer` 分两支。**普通 GS**（=0）读 `dword_140BDBC90` 的 14 dword 记录——静态全 0、12 处 xref **全为读、无写者** ⇒ 地图 0、矩形 (0,0)-(0,0)，是全 0 兜底，不是活动落点。**实例服**（=1）才是真入场：先查 `unk_140B0F110`（**1704B/类型 · 8 档**）的 active/map/capacity 与 **50×16B 占位**（+72 起），再 `sub_140393E20` 扣券（耐久≤1 ⇒ 清槽 + `C1 05 28 01`；否则耐久−1 + `C1 08 2A`），回 `C1 04 C3 00` 成功帧；这条分支的拒绝码（同 4B 帧 `C1 04 C3 ⟨code⟩`）= 2（未开/无占位）/ 3（请求档低于玩家应档）/ 4（请求档高于应档）/ 5（人数满）/ 7（等级/转生窗），另有 11（`byte_148AADB60` 限次门）。按 client `[3]` 走门：`0..5→66..71`（BC 11..16）· `6→80`（17）· `7→271`（DS 52），调 `sub_1404AD190`（= `MapMoveEngine.MoveGate`：Gate.xml 矩形 + ≤50 次随机重试 + TargetGate + 等级/转生/账号等级门 + `sub_1403A3870` 传送）。`dword_140BD4E88` 已定名 = **Gate.xml 的 1000×14 字段表**（`sub_140360D00` 装载：Index/Flag/Map/X/Y/TX/TY/TargetGate/Dir/MinLevel/MaxLevel/MinReset/MaxReset/AccountLevel）；旧「独立 50 槽活动落点表」措辞作废。**2026-10-31 已落实例服入场腿**（`HandleInstanceEventEntry`）：`EventMapEntryInfoTable` 供档位（`sub_140209D60`：Level+MasterLevel + 职业旗）、`sub_140393E20` 扣券、`C1 04 C3 00`、`MapMoveEngine.MoveGate`、成功后 `CommitEntry` + DS `0xEC/01`；档位不符回 3/4 且扣券前拒绝。**人数门** <c>dword_1444D4CB8</c> = Event.dat `BloodCastleMaxUser`（槽 15858）：静态 0、IDA 仅 1 处读、无写者，部署件缺键 ⇒ 原生 `count >= 0` 恒满（code 5）；本仓直接读该键，缺键/0 在扣券前拒绝，件里显式 >0 才放行。★ 键↔全局的映射为**推定**（`sub_140453E80` 的写点未在 2026-09-05 快照定位；依据 = 名称 + 缺键/0 同值），不冒充一手。**仍缺**：`unk_140B0F110` 的 8 档 active/容量独立状态（各活动控制器）——本仓单族控制器用 phase/occupancy/MaxUsers 等价；普通 GS 的默认门记录全 0 ⇒ 停在装配。

**★ 2026-11-02 G-29 状态机写者复核（纠正旧句「8 档 active/容量无写者」）**：`sub_140004370` 是 8×1704B 容器的构造器（`sub_1404FFE14(&unk_140B0F0F8, 1704, 8, …)`），记录首址 `0x140B0F0F8`、`+24` 为 active、`+8` 为 map/档号、`+72` 起为 50×16B 占位；运行期写者是 `CBloodCastle` 状态机 `sub_1402CFEE0`（`a2[1]=3`、`a2[8]=1`、`sub_1402D0A50`）与 `sub_1402D00A0`（`a2[9]` 0..4 阶段、`a2[10]/a2[11]` 计时、`sub_1402D20A0`），收场 `sub_1402D0610`（`CBloodCastle::SetState_EMPTY`）对每个占位发 14B 帧并 `sub_1404AD190(obj, 504)` 清场。⇒ 8 档状态确有写者，旧句作废；实现状态查总账 G-29。

**腿二 · DG `0x26` → `C1 08 A7 36` 清单推送（`sub_1403423F0 case 0x26` → `sub_14035C4C0`，源名 `CEventInventory::DGEventInventoryRecv`）** —— 十三支各读一个开关，开着的推一帧；类型号是每支那个 8 字节常量的**小端第 5 字节**，不是本仓排版：

```
916916417 → C1 08 A7 36 00 …（EventInventorySwitch，Common.dat 槽 15715 = a1+62860，主开关）
0x836A708C1 → …08（BombHuntSwitch 15727）  0x936A708C1 → …09（JewelBingoSwitch 15726）
0xB36A708C1 → …0B（BallsAndCowsSwitch 15728）
0x1336A708C1 → …13（MapleLeafSwitch 15738） 0x1536A708C1 → …15（20THAnniversarySwitch 15739）
0x236A708C1 → …02（MonsterEgg）0x436A708C1 → …04（LunarNewYear）0x536A708C1 → …05（MerryChristmas）
0x636A708C1 → …06（NewYear）  0xA36A708C1 → …0A（CherryBlossom） 0xC36A708C1 → …0C（Chicken）
0x1636A708C1 → …16（BlessingBoxSwitch 15746）
```

判据五条：① 发送顺序 = 伪码出现顺序（`00 08 09 0B 13 15 02 04 05 06 0A 0C 16`），**不是**类型号序；② 主开关 `v27 = dword_1444D4A7C` 串在后面十二支的 `&& v27` 上 ⇒ 主开关 0 时连它自己那帧 `0x00` 都不发；③ 十三支全是「非零即真」，没有一支是 `== 1`；④ 一次性：`if ( !v4[321] ) { v4[321] = 1; … }`（gObj 字节 `+1284`）⇒ 每会话只推一次，本仓把标记放 `ClientSession.EventSwitchListPushed`（不写裸对象偏移）；⑤ 身份五重门 = 槽号 `< 0x6590` ∧ 槽位已占用 ∧ 封套 `[12]` 非空名 ∧ 账号名与 gObj `+524` 全等 ∧（封套 `[24] == -2` 通配 或 与对象 socket 全等），不过则 `Invalid Account` + `closesocket`。

部署件把这条腿钉成可观测的六个字节：Common 侧四键 `EventInventorySwitch/BombHuntSwitch/JewelBingoSwitch/BallsAndCowsSwitch` 全 = 1（`Common.dat:566/585/590/595`），Event 侧只有 `MapleLeafSwitch`/`20THAnniversarySwitch` = 1 ⇒ **恰好六帧 `00 08 09 0B 13 15`**；只把件里那两个键改成 0、代码一行不动，就缩到四帧。这是本仓第一次让 `Event.dat` 的字节决定发给客户端什么（验收 `--event-switch-list-test`：78 项 + 端到端四腿）。

### 九之补 · AbilityEnhancement（能力强化卡）系统导航表（2026-11-02 R190 一手）

总账「P1 编排表外能力强化」行此前记的是「七个 Path 键未找到装载与业务消费者」。本轮把**整族定位完**（离线伪码 + 镜像字符串 + 厂商 `Path.dat` 三方对上），结论如下。

**① 命名有两族，检索时必须分开搜**（这也是此前「找不到」的直接原因）：

- **XML 根标签族**（装载器逐文件校验根元素）：`AbilityParticleBook` · `AbilityLevelUP` · `AbilityReduction` · `AbilityOption` · `AbilityAddOption` · `AbilityParticleSkill`
- **Path.dat 键族**（全拼 `Enhancement`）：`AbilityEnhancementBook` / `LevelUP` / `LevelReduction` / `Option` / `AddOption` / `Skill` / `Core` —— **七个键与总账记的名字逐字相符**
- **效果参数键族**（★ 拼写是 `Enhacement`，**少一个 n**，共 13 个）：`AbilityEnhacementDamagePercent_{Nuke,AoE,Bolt}` · `AbilityEnhacementDamageRate_{Nuke,AoE,Bolt}` · `AbilityEnhacementTargetCount_{Nuke,AoE,Bolt}` · `AbilityEnhacementMinLevel` · `AbilityEnhacementCore`

**② 键 → 件 → 装载器**（厂商 `GameServerInfo - Path.dat` 原文 + 伪码函数地址）：

| Path 键 | 件（`Skill\AbilityEnhancementCore\`） | 在厂商包 | 装载器 |
|---|---|---|---|
| `AbilityEnhancementBook` | `AbilityParticleBook.xml`（61,271 B） | ✅ | `sub_1400134F0`（根 `AbilityParticleBook`，节 `CardInfo`，列 `ISection`/`IType`/`OptionIndex1`…） |
| `AbilityEnhancementLevelUP` | `AbilityLevelUP.xml`（2,020 B） | ✅ | `sub_140013C80`（根 `AbilityLevelUP`，节 `CardType`，列 `LvlInfo`/`Level`/`ReqCardCnt`） |
| `AbilityEnhancementLevelReduction` | `AbilityReduction.xml`（681 B） | ✅ | `sub_140014640` |
| `AbilityEnhancementOption` | `AbilityOption.xml`（16,560 B） | ✅ | `sub_140014E00` |
| `AbilityEnhancementAddOption` | `AbilityAddOption.xml`（524 B） | ✅ | `sub_140015780` |
| `AbilityEnhancementSkill` | `AbilityParticleSkill.xml`（5,856 B） | ✅ | `sub_140018B20`（`[AbilityEnhancementCoreSkill][LoadSkillXML]`） |
| `AbilityEnhancementCore` | **`AbilityEnhancementCore.xml`** | ❌ **整包缺件** | （无件可装；名为 `sub_1400134F0` 同族，地址未取） |

★ 缺件是**厂商包的事实**：`MUS2026` 全树搜 `AbilityEnhancementCore.xml` **0 命中**，而 Path.dat 有键 ⇒ 原生自己也会走 `Error - %s file load failed!` 那条。本仓 `Data/Skill/` 下**六个件一个都没导入**。

**③ CG 入口与门链**（head `0x8B` 的子码分派，与 BossBattle `0x8B/08` 同一个 head）：

| 子码 | 处理函数 | 身份（一手日志串） |
|---|---|---|
| `0x20` | `sub_140010670` | `CAbilityEnhancementCore::CGAbilityEnhancementCoreCardLevelUPRecv` |
| 待取 | `sub_140010DE0` | `…CardDecLevelRecv` |
| 待取 | `sub_140011640` | `…CardConversionRecv` |

LevelUP 的**门链六条**（每条都有独立日志串，全部「拒」都是不发业务帧）：`Can not CloseType %d` → `Can not MapSvrMoveReq` → `State is OBJST_DELCMD` → `Can not MapSvrMoveQuit` → `Interface ON! - Cannot EnhanceEarrings` → `Inventory MixLock ON! - Cannot EnhanceEarrings` → `is Already Opening PShop, EnhanceEarnings Failed`。出站两处 12B（`sub_14048E280(…,12)`）与一处变长 `n12`。

**④ 状态源在 DS**：`GDAbilityEnhancementCoreReqInfoSend` / `GDAbilityEnhancementCoreSaveInfoSend`（GS→DS）与 `DGAbilityEnhancementCoreReqInfoRecv`（DS→GS，`sub_140011FD0`，日志 `Invalid Account` / `error card slot invalid [saveSlot:%d][cardIndex:%d]`）⇒ 卡槽与卡索引是**持久化状态**，落码前必须先取这三帧的布局。

**⇒ 落码前的最后三项**（按依赖序）：① 三帧 GD/DG 布局；② `AbilityEnhancementCore.xml` **要运营补件**（或确认原生缺件时的降级行为）；③ 六个 XML 的导入必须与"卡等级→属性/技能效果"的消费腿同批（本仓 §1.8 规矩：不做「装了没人读」的假数据面）。

## 十、老季蓝本与复跑

| 职责 | 本机参考 |
|---|---|
| 活动总管/入场限次 | S16 `E:/IGCN S21/参考-S16-Legend/Game/EventManager.cpp`：Update:208、CanEnterEvent:804、EventEnter:834 |
| 技能/持续 | S13 `E:/IGCN S21/emulador-muemu-s13/source-files/GameServer/GameServer/SkillManager.cpp`；S16 PlayerSkillUse |
| AI/移动/决斗 | S16 MonsterAI/MonsterMovement/DuelMgr；S13 User/Attack |
| C#结构 | MuEmu-CS EventManagement/Quests；OpenMU GameLogic。不是S21同号帧权威 |

历史全量比较在`_三季逐函数对比/`，七季矩阵在`_功能面对照/17-GS七季矩阵-2026-10-24.md`，均属库外、新克隆不可复核。比较过不等于修过；必须回读当前实现。详细布局继续查本目录的背包312B、选角140B、修理0x34、Lua桥接、技能生产数据、视口和装载器等专题。

```powershell
dotnet build S21-GameServer/src/MuServer.GameServer.csproj -c Release
# 仅构建成功后执行，避免误跑旧DLL：
dotnet S21-GameServer/src/bin/Release/net8.0/GameServer.Rewrite.dll --self-test
dotnet S21-GameServer/src/bin/Release/net8.0/GameServer.Rewrite.dll --integration-test
python -X utf8 S21-GameServer/tools/preflight.py
```

专项入口：`--skill-attack-test`、`--master-skill-test`、`--guild-frames-test`、`--explosion-kill-test`、`--npc-shop-test`、`--warehouse-link-test`、`--event-item-bag-test`、`--personal-shop-test`、`--exds-link-test`、`--numeric-consumer-test`、`--character-extension-test`、`--quest-ds-test`、`--query-manager-test`、`--ams-ds-test`、`--cross-server-regression`。以当前Program.cs支持的参数为准；socket夹具不等于真SQL/原版客户端。

台架按完整C1/C3或C2/C4帧及业务身份过滤异步视口帧，保持目标帧严格断言；“没有任何字节”不是无本请求回包。取消NetworkStream读可abort连接，遗留孤儿读会吞下一请求，应统一后台读泵/队列。普通存档周期拍要找体现变更的快照，不能机械取第一帧。

原始证据目录不改，22:12构建/检查/哈希在 [审计证据](evidence/gs-function-audit-20261029/snapshot.json)。本轮文档合并的备份和检查日志位于`build/gs-doc-merge-20261029/`，不作为新的现状文档。

## 十一、登录→选角链路：`C4 A0 53` 三帧捆绑与 `A0 E5` / `A0 EC`（2026-11-04 IDA 一手）

> 缺口编号见[总账 G-51/G-52/G-53](GS缺口总账_2026-10-25.md)；产物 `.ida-mcp/_gap_s21_20261104/`。
> 对象 `ida_db\s21\GameServerU.exe.i64`（19,496 函数，`.text 0x140001000-0x140515000`）；
> 金标抓包 `_r132/live_capture_定向采集_2026-09-19.plain.json`（真客户端，账号 `amon`，session 37）。

### 11.1 列表回包是**三帧**，不是一个帧

同一函数 `sub_1403469C0`（DG 列表回包消费）尾段连发三帧，抓包 index 39/40/41 与反汇编逐帧吻合：

```asm
140347AD4  call sub_14048E280     ; ① C4 00 35 A0 53   53B
140347AEE  call sub_1403BBE00     ;    Format = off_14421A090[sess+3776], 581
140347B22  call sub_1403EB490     ; ② C1 22 0D 01 …    34B  GCNoticeSend
140347B2A  call sub_140333560     ; ③ C2 03 C4 A0 E5 … 964B
```

`sub_140333560` 的**唯一调用者**就是 `0x140347B2A`（`ida_callers` count=1）⇒ ③ 是列表回包的一部分，不是旁路帧。
只发 ① 的症状：真客户端停在选角界面、5 槽全空。

### 11.2 帧① `C4 00 35 A0 53`（53B，**已对齐**）

抓包工具剥掉了 3B `C4` 头，下表是补回头后的帧内绝对偏移（原生实测）：

```
偏移  00 01 02 03 04 05 06 07 08 09 0A 0B 0C
字节  C4 00 35 A0 53 00 FF 00 01 0A 00 05 00
偏移  0D 0E 0F 10 11 12 13 14 15 16 17 18 19
字节  00 61 6D 6F 6E 00 00 00 00 00 00 00 0D
偏移  1A 1B 1C 1D 1E 1F 20 21 22 23 24 25 26
字节  00 00 F0 00 FF FF FF F3 00 00 00 F8 00
偏移  27 28 29 2A 2B 2C 2D 2E 2F 30 31 32 33
字节  00 20 FF FF FF 00 00 00 00 FF 03 00 00
偏移  34
字节  00
```

| 偏移 | 语义 | 一手依据 |
|---|---|---|
| `[0..2]` | `C4` + 总长 BE u16（`00 35`=53） | `0x140347A90..A97` |
| `[3..4]` | `A0 53` | `0x140347A9A`（`mov …, 53A0h`） |
| `[5]` | 原版取**另一局部缓冲**的字节（ASLR 相关）⇒ 置 0 正确 | `0x140347AA0-AA4`（读 `var_20C0+5`） |
| `[6]` | ExtClass 低字节 | `0x140347AA7`（`v80 = *(WORD*)(dg+34)`，尾部 `v150=v80`） |
| `[7]` | MoveCnt | `0x140347AAB`（`v151=v8`） |
| `[8]` | 角色数 | `0x140347AAF`（`v152=v9`，记录循环 `++v105`） |
| `[9]` | **恒 10** | `0x140347AB3`（`mov …, 0Ah`） |
| `[10]` | ExtWarehouse | `0x140347AB7` |
| `[11]` | 建角上限（`dword_14089E0BC`，实机 =5） | `0x140347ABB` |
| `[12]` | CreateCount 低字节 | `0x140347AC4` |
| `[13]` | 槽位 ← DG 96B 记录 `[0]` | `v108 = *(_BYTE*)(v19+48)` |
| `[14..24]` | 名 11B | `v123 = *(QWORD*)(v19+49)` + `v121 = *(DWORD*)(v19+56)` |
| `[25..26]` | i16 LE：`[25]`=cLevel `[26]`=MasterLevel | `*((_WORD*)v79+6) = *(_WORD*)(v19+60)` |
| `[27]` | CtlCode（源 = 记录 `[15]`） | `v79[14] = *(_BYTE*)(v19+63)` |
| `[28..46]` | 19B 装备外观（12 槽 5B → 位打包） | `EquipmentAppearance.WriteRecord` 逐条移植 |
| `[47]` | 常量 0 | `v79[34] = 0` |
| `[48]` | G_Status | `v79[35] = v77`（`= *(_BYTE*)(v19+124)`… 见 G 系） |
| `[49..50]` | PkLevel（**byte→word 零扩展**，高位恒 0） | `*((_WORD*)v79+18) = v78`，`v78` 是 byte |
| `[51]` | 物品属性树（运行时）⇒ 留 0 无害 | `v115 = *((_DWORD*)v73+8)` |
| `[52]` | coreItemLevel | `v79[39] = v104` |

⇒ 本仓 `CharacterListProtocol.BuildListReply` 与上表**每个字节的来源都对**；原生金标 `[11]=05` 与本仓配置一致。
**列表帧本身不是缺口**，别再改它的布局。

### 11.3 帧② `C1 22 0D 01`（34B，GCNoticeSend）

- 构造器 `sub_1403EB490`（自身串 `[ERROR][GCNoticeSend] Format Invalid [#1]`），模板表 `off_14433FE70`，本次取**索引 1**；
- 可变文本 `Format = sub_1403BBE00(&off_14421A090, *(BYTE*)(sess+3776), 581)` —— `sess+3776` 的唯一写者是 `F3 E6`；
- 实帧：`C1 22 0D 01` + `00`×9 + `"Welcome to Server"` + `00`×4。

### 11.4 帧③ `C2 03 C4 A0 E5`（964B = 12B 头 + 14×68B）

构造器 `sub_140333560(a1, session)`：

| 段 | 内容 |
|---|---|
| 头 12B | `[0]=C2` `[1..2]=总长 BE u16` `[3..4]=A0 E5` `[5..7]=0` `[8..11]=行数 LE u32 = **14**` |
| 行 68B × 14 | 首 dword = 值，其余 64B 清零（行 1 例外：带 64B 配置块） |

14 行的取值来源（`switch` 0..13）：

| 行 | 来源 | 备注 |
|---|---|---|
| 0 | `dword_1444D4A50 / 4A54 / 4A58`（三 dword） | 门 = `dword_1444D4A40 != 0`，否则全 0 |
| 1 | 64B 配置块 `0x1444D4858..`，末 dword = `*(u16*)(sess+76)` | 与列表帧 `[6]/[7]` 同源（ExtClass） |
| 2 | `dword_1444D5FB8` | |
| 3 | `dword_1444D4898` | |
| 4 | `dword_140AD7CC4[ *(u8*)(sess+180) ]` | **按职业** |
| 5 | `dword_1444D44BC` | |
| 6 | `dword_1444D52A8` | |
| 7,8,9,11,12 | `-1`（`0xFFFFFFFF`） | 占位/禁用 |
| 10 | `dword_1444D52AC` | |
| 13 | `dword_1444D43C4[c]`, `dword_1444D4404[c]`，`c = *(u16*)(sess+180)` | **按职业**二次查表 |

实帧头（抓包）：`C2 03 C4 A0 E5 00 00 00 0E 00 00 00` + 行 0 = `01 01 01`（⇒ `4A50/4A54/4A58` 均 =1）。

### 11.5 `C2 08 2C A0 EC`（2092B）

- 发送点：`sub_1403A25B0`（串 `JGConnectAccountRecv` / `[ObjectManager][%d] AddAccountInfo (%s)`）`0x1403A2A23` → `sub_140284AA0`；
- 结构：12B 头（`[3..4]=A0 EC`，`[8..11]=行数`）+ 行 **20B**，`[+8]==-1` 的行跳过；
- 行源：静态表 `off_140AD6290`，**335 行 × 20B**；装载器 `sub_140284840` = MemScript 文本表（先全置 `-1` 再逐行），路径由 `sub_14043B140` 拼进 `byte_144340B8C`；
- 抓包：本帧 104 行存活，帧序 `A0 EC` → `C1 03 0E`(3B) → `C4 A0 53`(53B)；
- ⚠ 表语义（对应哪个 MemScript、20B 行的列义）**未取证** ⇒ 先定表再落码。

### 11.6 CG `F3` 内层 switch 全表

外层 `sub_1404162C0` `cmp edi,0FEh / switch 255 cases` → `case 243` 体 `0x140419920`；
内层 `cmp r8d,0E6h / switch 231 cases`，表 `jpt_14041995A`（`0x14041995A`），default 支 `0x140419941`。

| 子码 | case 体 | handler | 行为 | 本仓 |
|---|---|---|---|---|
| `00` | `0x14041995C` | `sub_14041DBE0` | 32B DEVS 列表（head `0x01`） | ✅ |
| `01` | `0x140419968` | `sub_14041DCA0` | 建角：46B ACK + 48B DEVS（head `0x02`） | ✅ |
| `02` | `0x14041997C` | `sub_14041E180` | 删角：56B DEVS（head `0x03`）→ `C1 05 A0 23` | ✅ |
| `03` | `0x140419990` | `sub_14041E360` | 选角：48B DEVS（head `0x04`）→ `C3 8C A0 07` 140B | ✅ |
| `06` | `0x1404199A4` | `sub_14041E6C0` | 加点 → `C1 34 A0 11` 52B | ✅ |
| `12` | `0x1404199B8` | `sub_14041E8C0` | state=3；置 `sess+563` 1→2；**9 连发** `C1 06 22 02 <slot> 01` | ⚠ 有 case，语义待核 |
| `15` | `0x1404199C4` | `sub_14041E9C0` | 名字检查 `C1 0F A0 24`（含 `strchr(name,'_')` 旗） | ✅ |
| `16` | `0x1404199D8` | `sub_14041EA60` | state=2；**56B DEVS（head `0x0B`）**：`[12..22]`账号 + `[24..31]`句柄 + **10B 双名**（`[32..41]`/`[43..52]`，NUL 在 `[42]`/`[53]`）；回程 `case 0xB` 发 **25B `C1 19 A0 37`** | ✅ |
| `21` | `0x1404199EC` | `sub_14041EB90` | state=3；`pkt[4]→sess+2332` + `sub_1404AA840`；map∈{57,58} 回 `C1 06 D1 11 …` | ❌ |
| `26` | `0x140419A00` | `sub_14041EC20` | state=3；回 `C1 08 A0 40 <dword_1444D42AC>`（= Common.dat `BattleCoreNotice`） | ✅ 2026-11-05 |
| `30` | `0x140419A0C` | `sub_14041EC70` | state=3；**80B DEVS（head `0x33`）**：`[23..33]`角色名 + 20B SkillKey + 6 开关 + `htonl(pkt[30])` + ChangeSkin + CharacterIndex；**DS 无回包** | ✅ |
| `31` | `0x140419A20` | `sub_14041EDA0` | `[ClientSecurityBreach] (Code:%d)`，**无回帧** | ✅ |
| `32` | `0x140419A34` | `0x1401EE930` | 目标 = **空函数** `pfnAPC`（反编译体只有 `;`，无帧、无副作用） ⇒ **U-T 终态，不补也不计缺口** | ✅（不补） |
| `52` | `0x140419A50` | `sub_1403B6B30` | 大师技能树下发；★ 2026-11-05 IDA 复核：函数**真实存在**（64 块 / 108 边 / 复杂度 46 / 4,275 字符反汇编），离线伪码 0 字节是 **decompiler failure_code -13**；入口分支发 32B `C1 20 A0 14`（`var_54=6`），门 `(*(u32*)(obj+0x48C) & 3)==1 ∧ (& 0xFFC0)==0x40` ⇒ 仍需按反汇编续读 | ❌ |
| `60` | `0x140419A6C` | `sub_14041EE20` | state=3；回 `C1 05 A0 51 <bool>`（effect **292** 的实例 `+35==1`；反查表哨兵 ⇒ 1） | ✅ 2026-11-05 |
| `E3` | `0x140419A80` | `sub_14041EEA0` | state=3；`[4..5]` **大端** u16 vs `obj+5288`（同值裸返回）；过 `sub_140464860` 已学门后写 **原值**到 5288；值非 0 且 `obj+128==1` 时 `obj+4416 = sub_14028B820(...,1008,槽+14)`；发 12B `C1 0C 55 94 <physi+enh> <magic+enh>`；清 5290/5292、写 5296 | ✅ 2026-11-05 |
| `E6` | `0x140419A94` | `sub_14041EFD0` | **无回帧**；`i=pkt[4]`，`i≤9` 且 `dword_14421A198[46*i]≤9` 且该行 `[+17]`≠0 ⇒ `sess+3776=i`，否则 0 | ❌ |
| `FF` | `0x140419AF1` | — | 硬件 ID（74B，键 `FD 48 FF`）→ GUID | ✅ |

**default 吞 194 个**：`4,5,7..17,19,20,23..32,34..37,39..47,51..81,83..95,97..226,228,229`
⇒ 原版就是丢弃；`unhandled F3 sub` 告警对这批是正常行为，别当缺陷补。

帧头立即数（decoded）：`0x24A00FC1`⇒`C1 0F A0 24`、`0x11D106C1`⇒`C1 06 D1 11`、`0x40A008C1`⇒`C1 08 A0 40`、`0x51A005C1`⇒`C1 05 A0 51`、`0x94550CC1`⇒`C1 0C 55 94`、`0x022206C1`⇒`C1 06 22 02`。
★ `F3 21` 的 `[4]` = `dword_1444C3568`、`[5]` = `dword_1444C35A4` —— 总账 §五.19 挂的「未追明的 `n9`」即前者。

### 11.7 验收顺序

1. 按抓包常量回放 ③（964B，不查表）⇒ 真客户端 5 槽是否出现（这一步决定后面要不要动布局）。
2. 补 ② 与 `F3 E6`（`sess+3776` 的唯一写者）—— 两者是同一件事的两半。
3. 再按 §11.6 补 `21/52/E3` 的帧（`26`/`60` 已于 2026-11-05 落码，见 §11.10；`16/30` 见 §11.9）；`A0 EC` 待表语义取证后再落。

### 11.8 落地状态（2026-11-04 G-51 轮，代码优先）

> 本节只记「文档写的布局 → 现码落到哪一步」，不重复 §11.2~11.6 的逐字节表。
> 缺口编号见[总账 G-51/G-52/G-53](GS缺口总账_2026-10-25.md)；完成结论归[完成归档 6.6](GameServer_流水归档_2026-09-27.md#六已完成子项归档2026-11-01)。

| 帧 | 现码 | 验收边界 |
|---|---|---|
| ① `C4 00 35 A0 53` | `CharacterListProtocol.BuildListReply`（未改布局） | 金标逐字节已对齐；`[11]` 由 `CharacterCreationLimitTable` 按部署件 `MaxCharacterCreateLimit=5` 装载（**代码旧注释「本部署按 0」已订正**，缺文件才回落 0） |
| ② `C1 22 0D 01` 34B | `CharacterListProtocol.BuildWelcomeNotice(languageIndex)`，复用 `GmCommandProtocol.BuildNoticeFrame(text, 1, 0)` | 与金标 34B 逐字节一致；文案只取到 index 0 金标 `"Welcome to Server"`，其余索引回落英文（近似，非原生 `sub_1403BBE00` 本地化） |
| ③ `C2 03 C4 A0 E5` 964B | `CharacterListProtocol.BuildClassConfigFrame(extClassFlags)`，12B 头 + 14×68B | 按金标常量回放：行 0 三个 1 / 行 1 末 dword `0x1FFF` / 行 2·3=1 / 行 4=284 / 行 7·8·9·11·12=-1 / 其余 0。⚠ 14 个源全局在脱壳镜像**静态全 0**（运行期装载），装载源未取证 ⇒ `CgClassConfigRowValues` 是替换点，**不是配置装载** |
| 帧序 | `GameServerHost.SendCharacterListBundleAsync` 内三次顺序 `await` | 三次 `_ = SendToClientAsync` 会各抢 `_sendLock` ⇒ 帧序不保证；C4 套 DESX、C2 只仿射 ⇒ 不能拼成一次写 |
| `F3 E6` | `ClientSession.LanguageType` ← `CharacterOpsProtocol.ResolveLanguageIndex`，被帧② 消费 | 原生另两道表门 `dword_14421A198` 未复刻（该表静态全 0 / 运行期装载），当前只按 `i<=9` 放行 |

**台架**：`SelfTest.VerifyCharacterListProtocol` 加 17 条（两帧帧形/行值/边界/注入文案），`IntegrationSelfTest.DrainCharacterListCompanionsAsync` 统一消费三帧并由 `RunCharacterListTestAsync` / `JoinLink` 用例调用。日志实证：`[CharList] … → CG C4 53B + C1 0D 34B + C2 A0 E5 964B`、`[Client] tx 964B hex=C203C4A0E50000000E000000…`。
**仍未验**：真客户端 5 槽是否出现（回环不替代真机，见总账 §4.3）；`A0 EC` 表语义（G-53）；G-52 余 8 子码判据（总账 G-52 行）。

### 11.9 `F3 16` / `F3 30` 两条腿的现码落点（2026-11-05）

> 本节记「一手伪码 → 现码字节」，逐格可对；缺口编号见[总账 G-52](GS缺口总账_2026-10-25.md)，完成结论归[完成归档 6.12](GameServer_流水归档_2026-09-27.md#612-2026-11-05-g-52-余项f3-16--f3-30-两条腿)。

**① `F3 16` → DG `0x0B/00` 56B（`CharacterOpsProtocol.BuildRenameRequest` / `HandleCharacterRenameRequest`）**

| 线上偏移 | 值 | 一手依据（`sub_14041EA60`） |
|---|---|---|
| `[0]`/`[1..4]`/`[5]`/`[6]`/`[8]` | `0x38` / 56 / `0xF9` / sub `0` / head `0x0B` | `v10=56`、`v11=56`、`v12=-7`、`v13=720896`（`0x0B0000` ⇒ `[8]=0x0B`） |
| `[10..11]` | 会话号 u16 | `v14 = v2`（`a2` = 对象索引） |
| `[12..22]` | 账号 11B | `*(QWORD*)v15 = *(v3+131)` + `*(DWORD*)(v15+7) = *(v3+138)` |
| `[23]` | 0（原生未写，栈残留） | 无写点 ⇒ 本仓固定 0 |
| `[24..31]` | 句柄 i64（原生 `obj+8`） | `*(QWORD*)&v15[3] = v6` |
| `[32..41]` | 旧名 **10B** | `*(QWORD*)v16 = *(a1+4)`（8B）+ `v8 = [pkt11,pkt12,pkt13,0]` 写 `[39..42]` |
| `[42]` | **NUL** | `HIBYTE(v8) = 0` |
| `[43..52]` | 新名 **10B** | `*(QWORD*)v17 = *(a1+14)` + `v9 = [pkt21,pkt22,pkt23,0]` 写 `[50..53]` |
| `[53]` | **NUL** | `HIBYTE(v9) = 0` |

**回程（`sub_1403423F0` `case 0xB`，25B `C1 19 A0 37`）**：`*(DWORD*)_8$ = 933239233 = 0x37A019C1`；
`[4..13]` = DG 回包 `[32..41]`（旧名 10B）、`[14..23]` = 回包 `[43..52]`（新名 10B）、`[24]` = 回包 `[54]`（结果码）。
门 = 会话槽 / `obj+24 != 0` / `obj+131` 与回包 `[12..22]` 全串相等 / `obj+8 != -1` / 回包 `[24..31] ∈ {-2, obj+8}`；失败 ⇒ 日志 + CloseClient。

**② `F3 30` → DG `0x33/00` 80B（`CharacterOpsProtocol.BuildOptionSaveRequest` / `HandleGameOptionSaveRequest`）**

| 线上偏移 | 值 | 一手依据（`sub_14041EC70`） |
|---|---|---|
| `[0]`/`[1..4]`/`[5]`/`[6]`/`[8]` | `0x38` / 80 / `0xF9` / sub `0` / head `0x33` | `v11=56`(=0x38 标记)、`v12=80`、`v13=-7`、`v14=3342336`（`0x330000`） |
| `[12..22]` / `[23..33]` | 账号 11B / 角色名 11B | `obj+131` / `obj+142`（`*(QWORD*)(v6+142)` + `*(DWORD*)(v6+149)`） |
| `[34..53]` | SkillKey 20B | `v18 = *(_OWORD*)(a1+4)` + `v19 = *(DWORD*)(a1+20)` |
| `[54..59]` | GameOption/Q/W/E/ChatWindow/R | `v20..v25 = *(BYTE*)(a1+24..29)` |
| `[60..63]` | `htonl(pkt[30..33])` = **大端** | `v26 = htonl_0(*(DWORD*)(a1+30))` |
| `[64]` | ChangeSkin（`obj+2332` 低字节） | `v27 = *(BYTE*)(v6+2332)` |
| `[65..71]` | 原生未写（栈） | 无写点 ⇒ 本仓固定 0 |
| `[72..79]` | CharacterIndex i64（`obj+16`） | `v28 = *(_QWORD*)(v6+16)` |

★ **`htonl` 是厂商行为，本仓照抄不修**：原生 DS `sub_140023F30` 把 `*(DWORD*)(req+60)` 原样绑进 `OptionData.QWERLevel`（无 `ntohl`）⇒ 库里这一列是字节反的。
★ **本帧 DS 不回包**（`COptionDataSaveHandler` 全函数无发送）⇒ GS 侧不得登记待答，否则 30s 超时会把会话踢掉（现码走 `TrySendToUpstream`）。



### 11.10 `F3 26` / `F3 60` 两条腿的现码落点（2026-11-05）

> 本节记「一手伪码 → 现码字节」，逐格可对；缺口编号见[总账 G-52](GS缺口总账_2026-10-25.md)，结论归[完成归档 6.14](GameServer_流水归档_2026-09-27.md](#614-2026-11-05-g-52-续刀f3-26--f3-60-两条腿)。

**① `F3 26` → 8B `C1 08 A0 40 <i32>`（`CharacterOpsProtocol.BuildBattleCoreNoticeReply`）**

| 项 | 值 | 一手依据（`sub_14041EC20`） |
|---|---|---|
| 门 | `*(int*)(sess+24) == 3`（InGame） | 函数首行 `if (*(_DWORD*)(obj+24) == 3)` |
| 帧头 | `C1 08 A0 40` | `n1084229825 = 1084229825 = 0x40A008C1`（LE 展开） |
| 载荷 | `[4..7] = i32`，**小端直写** | `v3 = dword_1444D42AC` 直接入栈，无 `htonl` |
| 数据源 | Common.dat `[GameServerInfo] BattleCoreNotice` | 装载器 `sub_14043FB70`：`*(a1+60860) = GetPrivateProfileIntA("GameServerInfo","BattleCoreNotice",0,".\\Data\\GameServerInfo - Common.dat")`；`a1+60856` = `IsBattleCoreServer`（keyslots 已登记）⇒ `60860` = cfg_disp **0xEDBC** = **0x1444D42AC** |

⚠ 旧账「`dword_1444D42AC` 静态全 0 且未建模」**按一手订正**：静态镜像全 0 是因为它是**装载槽**（运行期由 Common.dat 写），部署件第 38 行就有 `BattleCoreNotice = 0`；本仓 `GameServerConfig` 本轮补同名键，回帧才有真数据源。

**② `F3 60` → 5B `C1 05 A0 51 <bool>`（`CharacterOpsProtocol.BuildEffectRemovalStateReply`）**

| 项 | 值 | 一手依据（`sub_14041EE20`） |
|---|---|---|
| 门 | `*(int*)(sess+24) == 3` | 同函数 `if (*(_DWORD*)(v2+24) == 3)` |
| 帧头 | `C1 05 A0 51` | `p_n5057_1 = 1369441729 = 0x51A005C1`（LE 展开） |
| bool 源 | effect **292** 的实例 `+35` | `n0x38 = *(u8*)(*(QWORD*)(obj+1968) + 876)`；反查表 **3B/项** ⇒ `876/3 = 292` |
| 哨兵支 | `pos >= 0x38`（含空哨兵 `0xFF`）⇒ **1** | `if ((u8)n0x38 < 0x38u) … else v5 = 1;` |
| 命中支 | `*(u8*)(*(QWORD*)(obj+1960) + 8*(5*pos) + 35) == 1` | `8*(5*pos) = 40*pos`，即 40B 实例槽的 `+35` 摘除旗 |

ⓘ Effect.txt 第 292 行 = `"Switch Mode"`（Group 284 / Item 7621 / Save 1 / Type 1 / Flag 0）⇒ 这条查询是「切换形态 effect 是否处于摘除态」。本仓 `EffectInstances` 的 56×40B 实例与 3×500 反查表就是 `obj+1960/+1968`（类文档已登记），新增 `IsEffectRemovalPending(292)` 把「未挂载/哨兵 ⇒ 1」这一支写成显式判据。

**台架**：`SelfTestCharOpsLegs` +11 条（两条帧头/端序/1-0 位 + 292 探针在「未挂 / 挂 291 / 挂 292 / 摘 292」四态下的取值 + `BattleCoreNotice` 配置装载）；真 socket 用例 `RunCharOpsRenameOptionSocketTestAsync` 追加两段（InGame 发 `F3 26` 得 `04 03 02 01`；发 `F3 60` 得 `01`）。
**变异**：把 `F3 26` 载荷改大端 ⇒ 单元与 socket 两处同时红；把探针 292 改 291 ⇒ 「挂 291 后 292 仍回 1」那条当场红。

### 11.11 `F3 E3` 主技能选择的现码落点（2026-11-05）

> 本节记「一手反汇编 → 现码字节」，逐格可对；缺口编号见[总账 G-52](GS缺口总账_2026-10-25.md)，结论归[完成归档 6.15](GameServer_流水归档_2026-09-27.md#615-2026-11-05-g-52-续刀二f3-e3-主技能选择)。

**反汇编一手（`0x14041EEA0`，IDA 直连，2026-11-05）**

| 线上/对象 | 指令证据 | 语义 |
|---|---|---|
| `[4..5]` | `movzx eax,[rcx+5]; movzx r11d,[rcx+4]; shl r11d,8; or r11d,eax` | 技能号 **大端** u16 |
| `obj+5288` | `cmp eax,r11d; jz ret` / `mov [rbx+14A8h],r11w` | 与当前相同 ⇒ 裸返回；否则存**原值** |
| 已学门 | `call sub_140464860`（`test rax,rax; jz ret`） | 82 槽 / 3B 索引图查技能（58→40、395→392） |
| `obj+128` | `cmp word ptr [rbx+80h],1` | 仅 User 才重算强化值 |
| 技能槽 | `call sub_140465260(obj, r11w, 0FFh)` | `obj+4376` 120×32B，组通配 |
| 强化值 | `mov r8d,3F0h; call sub_14028B820` | 选择子 **1008**，组 = 槽 `+14` |
| `obj+4416` | `mov [rbx+1140h],eax` | EnhancedSkillSpeed（仅 `skill!=0` 支写） |
| `obj+3768` | `mov rcx,[rbx+0EB8h]; test; jz` | 非空才刷动画时钟（本仓未建模 ⇒ 按空跳过） |
| 回帧 | `mov [rsp+..],94550CC1h` + `[rbx+39Ch]+edx` + `[rbx+3A0h]+edx` + `r9d=0Ch` | 12B `C1 0C 55 94`：physi+enh / magic+enh |
| 收尾 | `[rbx+14ACh]=0` / `[rbx+14AAh]=0` / `GetTickCount → [rbx+14B0h]` | 清 5292/5290、写 5296 时刻 |

**现码**：`CharacterOpsProtocol.BuildMainSkillSelectedReply` + `GameServerHost.HandleMainSkillSelect`（`case CgSubMainSkillSelect`）。字段名全部复用 `GameObjectProperties` 的既有建模：`MainSkillSelected(5288)/MainSkillSelectedReqCount(5292)/MainSkillSelectedReqCheck(5290)/MainSkillSelectedTicket(5296)/EnhancedSkillSpeed(4416)/PhysiSpeed(924)/MagicSpeed(928)`。
**已学门** = `session.Skills.FindSlotIndex(NormalizeSkillIndex(skill))`：`ObjectSkillList` 类文档已证它与 `sub_140464860` 的「图缺失 ⇒ 扫 82 槽」支同集（本仓有意不建 3B 索引图）。
**台架**：`SelfTestCharOpsLegs` +7 条（12B/两格小端/58→40 不误命中 41/40 命中/3000 越界）；真 socket 用例给 MagicList 槽 0 写技能 41（DK Twisting Slash），断言 12B 帧、`obj+5288=0x29`、三格收尾，且重复选择与未学技能两支必须静默。

### UseControlIP 与个人商店在线状态（2026-11-05订正）

UseControlIP是GS原生IP连接计数，精确值1启用；不读DS/JS的AllowableIpList。fnCondition→sub_1402B9CA0管未知IP三次/15秒与运行期验证旗，JS0x50→sub_1402BA100置旗，包速率ban→sub_1402B9FE0清旗。sub_14048EAA0对DataRecv返回0关闭连接，不能只break内层拆包循环。细节与边界在现有流水归档本轮节。

PShopOpen(+1396)的在线生产者是EXDS0x7C/02回程sub_14027B570：帧[36]分支0关、1开、2保持；已接HandleShopProfileReply相关性校验后的实体写点。重登DS DEVS 0x7C/00的sub_14027D700另按帧[82]==1回填，GS请求/回填链仍开放，不拿公开D8缓存的Open旗随意替代。
