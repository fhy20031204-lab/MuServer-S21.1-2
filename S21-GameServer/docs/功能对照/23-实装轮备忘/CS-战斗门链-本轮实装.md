# CS · 战斗门链（CheckSkill* 释放门 + 减伤分支形）—— 本轮实装

> 轮次：第九十七轮（2026-10）。域：`S21-GameServer/src/CombatPipeline.cs`（本轮唯一改动文件）。
> 口径：只补「伤害落地之前必须过的门链」与「减伤分支形状」；不重写第九十四轮的
> 爆炸族 ×2 / HitJudge（sub_1404629E0）/ TargetFilter（sub_140463AD0）——Range/Target 两门
> 以**别名转发**接入，零重复逻辑。
> 缺口对应：03 档 G1 的「技能释放门」半边（`_功能面对照/03-技能战斗与数值成长.md:18/:100/:129-133`）；
> 15d 档矩阵行 ③（`_功能面对照/15d-技能战斗与数值成长·第七季补列.md:89`）。

## 一、API 形态（全部落在 `CombatPipeline.cs`）

### ① 记录双门 + 两取值器（shard_002 全文复刻）

| API | 原版 | 语义 |
|---|---|---|
| `SkillRecordValid(skill)` | sub_14003DBA0 前置双门 | `n ≤ 0xBB7 ∧ record+0(自索引) ≤ 0xBB7`；字段读取器未接线 = 表未装载 ⇒ 恒拒（同 `GameObjectSkillTable` 未装载恒 -1 口径） |
| `GetSkillMana(skill)` | sub_14003DBA0（`GetSkillMana` 注册器 0x140067710） | record+264；无记录 ⇒ -1（原版 0xFFFFFFFF） |
| `GetSkillBp(skill)` | sub_14003DBD0（注册器 0x1400677A0） | record+268 |

注入点（与既有 `SkillRadio` 同款委托模式）：
`SkillRecordField(skill, recordOffset) → int`（-1 = 无记录/未装载）。
记录偏移常量全部落名：`RecordSelfIndex=0 / RecordManaCost=264 / RecordBpCost=268 / RecordDelay=280 / RecordRequireEnergy=296 / RecordGuildStatus=308 / RecordClassRequireBase=344`（2584B/条，qword_144556418）。

### ② 12 道释放门

| API | 原版实现体 | 复刻状态 |
|---|---|---|
| `CheckSkillMana(caster, skill)` | sub_14003DEA0 全文 | **全文**：`(obj+2780 + MPConsumptionRate(+3200,f32)) × cost ÷ dword_14083F9BC ≤ Mana(+264,f32)`。obj+2780 未建模 ⇒ 假定基档 100（`ManaRateBaseAssumed`，计 `RateBaseAssumed`）；除数常量值未 dump ⇒ 假定 100.0f（`SkillManaDivisor`，登记） |
| `CheckSkillBp(caster, skill)` | sub_14003DF00 全文 | **全文**（整数运算照抄）：`BP(+320) ≥ cost × (obj+2784 + BPConsumptionRate(+3204)) ÷ 100`。obj+2784 未建模 ⇒ 假定基档 100（同上计数） |
| `CheckSkillRange(...)` | sub_14003DF60 = 转发 sub_1404629E0 | **别名** → 既有 `HitJudge`（94 轮全文） |
| `CheckSkillTarget(caster, idx, type)` | sub_14003E030 = 转发 sub_140463AD0(a1,a1,a2,a3,a4) | **别名** → 既有 `TargetFilter`（primary = 施法者自身，照抄转发实参形） |
| `CheckSkillDelay(caster, skill, nowMs)` | sub_14003E010 → sub_140463800（shard_017 前半全文） | **形状**：记录双门 + record+280 延迟 vs 每对象上次过门时刻（`LastSkillUseTick`，原版存 obj+1016/1020/1028、字段未建模 ⇒ 管线内等价状态，随 `ResetCounters` 清）。诚实桩：头部快路径（263/284/2001 三例外）、大师树三段公式加成（sub_1403B39C0 0x2FE/0x301/0x2BD）⇒ 计 `DelayMasterBonusSkipped`；字段读取器缺 ⇒ 宽容计 `DelayGateSkipped` |
| `CheckSkillRequireEnergy` | sub_14003E090 全文 | **全文**：`Energy(+244) + AddEnergy(+292) ≥ record[74](+296)` |
| `CheckSkillRequireLevel` | sub_14003E050 **未进 shard 转储** | **诚实桩**：记录双门 + 宽容放行，计 `RequireLevelStubbed`（不照抄 S13 数值；S13 `SkillManager.cpp:749` 仅作旁证登记） |
| `CheckSkillRequireLeadership` | sub_14003E0D0 未进转储 | 诚实桩，计 `RequireLeadershipStubbed` |
| `CheckSkillRequireKillPoint` | sub_14003E110 未进转储 | 诚实桩，计 `RequireKillPointStubbed` |
| `CheckSkillRequireGuildStatus` | sub_14003E150 全文 | **全文**：record+308==0 ⇒ 过；否则 `(v&0x20)==GuildStatus(+724) ∨ (v&0x40)== ∨ (v&0x80)==`（含原版「掩码结果与状态全等」怪癖，逐字照抄） |
| `CheckSkillRequireClass` | sub_14003E1B0 全文 | **全文**：`Class(+180,u16) < 0x10 ∧ record[+344+4×Class] ≠ 0 ∧ ChangeUp(+183,u8)+1 ≥ 该值` |
| `CheckSkillRequireWeapon` | sub_14003E210 → sub_140463ED0 + 名单 sub_140463D80（shard_017） | **名单全文**（`RequiresWeaponCheck`：>740 ⇒ {2098,2099}；==740；{18..24,49,56,62,76,260,261,270}）+ 三件具名武器扫描（49→6659 / 76→6693 / 62→6660∨10487，62 两件与 94 轮 `WeaponItemIndexA/B` 同号互证）。诚实桩：扫描器未接线宽容计 `WeaponScanSkipped`；2098/2099 十二槽背包尾扫语义未闭环计 `WeaponTailStubbed` |

聚合器：`ValidateSkillUse(caster, skill, targetIdx, entryType, casterXY, targetXY, nowMs)`。
门序 = 原版串表注册序（`recovered_strings.txt:85600-85610`：Mana→Range→BP→Target→Delay→Require{Energy,Level,KillPoint,Leadership,Class,GuildStatus,Weapon}）；⚠ **运行期真实顺序在 129KB 引擎内未逐指令取证**（15d 风险①同款）⇒ 序为弱证据，已登记。前置「已学技能」探针（`LearnedSkillProbe`）属分发层职责、非 CheckSkill* 家族成员，未接线宽容计 `LearnedCheckSkipped`。

### ③ 减伤分支形（`ApplyDamage` 扩展，默认关）

`MitigationEnabled { get; set; } = false`（仓库惯例：改变运行期行为的新子系统未接线前恒关，同 EventLoop `Enabled=false`）。

- **关（默认）**：P1 契约逐字原样 —— `MitigationSkipped++` → HP 直减 → 死亡判定。既有断言零触碰。
- **开**：`MitigateDamage` 分支形 = 防御直减（`Defense(+932)`，下限 0，计 `DefenseMitigated`）→ %-减免/无视（桩，计 `ReductionStubbed`）→ 暴击/卓越（桩，计 `CriticalStubbed`）→ 元素（桩，计 `ElementalStubbed`）→ PvP 分表（双方皆用户才计 `PvpStubbed`）→ **SD 优先扣、不足溢出 HP**（`Shield(+368)` 字段已建模，计 `ShieldAbsorbed`/`ShieldOverflowToHp`）。
- 分支序证据 = 03 档 :133 补实现要点；SD-先-HP 序 = 15d 结论 4（唯一获五季背书的跨季不变口径）。**S21 引擎内部真实顺序与数值口径均未证** ⇒ 全部诚实桩，只落形状。

## 二、切法理由（为什么不照抄）

1. **RequireLevel/Leadership/KillPoint 三个实现体（sub_14003E050/E0D0/E110）不在 19,496 函数转储集内** —— 记录字段偏移零证据 ⇒ 按仓库惯例落「记录双门 + 宽容 + 计数」，不拿 S13 数值冒充 S21。
2. **Delay 内核 sub_140463800 只取到前半**（快路径字段 obj+1016/1020/1028 与大师树公式加成未建模；15d 风险②「延迟源未钉」）⇒ 只落「record+280 vs 上次时刻」主干形状。
3. **减伤默认关** —— 打开会改变爆炸族既有直减行为；`VerifyCombatPipeline`（SelfTest.cs:8701）与 94 轮语义边界都以直减为前提，未获数值证据前不翻。
4. **Weapon 扫描面折算** —— 原版扫背包 312B×12 记录（obj+1176），本仓背包在会话侧、CombatPipeline 无会话反查（94 轮已登记同款限制）⇒ 注入点折算为 (objIdx, weaponSlot 0..2) → itemId 等价面。

## 三、接线规格（★ 由协调 agent 合入；本次**未改** GameServerHost.cs / SelfTest.cs / 任何他人文件）

### 锚点 ① —— `GameServerHost.cs:2220`（`HandleSkillAttackFamily` 的 `default:` 分支，业务分发前置门）

现状：过五重门后仅 `_log.Info("…战斗分支未接线…")`。0x19 帧（skill/target/coords）**尚无解析器**（`SkillAttackProtocol` 只有 `TryParseSkillCancel`），故本锚点分两步：

```csharp
// 步骤 A（先决）：SkillAttackProtocol 增 TryParseSkillAttack(frame, out skill, out targetIdx, out tx, out ty)
//   —— 帧布局取证归 0x19 分发簇 0x140482D60..（本轮未展开，勿凭空写偏移）。
// 步骤 B：default 分支内、_log.Info 之前插：
//   if (code == SkillAttackProtocol.CgSkillAttack
//       && SkillAttackProtocol.TryParseSkillAttack(packet, out int sk, out int ti, out int tx, out int ty)
//       && session.GameObject is { } go
//       && !CombatPipeline.ValidateSkillUse(go, sk, ti, /*entryType*/1,
//              /*casterX*/GetX(go), /*casterY*/GetY(go), tx, ty, Environment.TickCount64))
//   {
//       _log.Info($"[SkillAttack] 0x19 skill={sk} 被释放门链拒绝 ⇒ 静默（原版同形，不回帧）");
//       return;
//   }
```

（坐标取值：GameObject 的 "X"/"Y" 属性即原版 +188/+192，`GetX/GetY` 指宿主侧自取的等价读法；entryType 的实参口径需随 0x19 分发簇取证定，先按 1=用户侧登记。）

### 锚点 ② —— `GameServerHost.cs:637-658`（技能表装载段，`CombatPipeline.SkillRadio` 生产接线处旁）

现状：生产侧只接了台架（SelfTest.cs:8731），`SkillRadio`/`SkillRecordField` 在宿主均为 null ⇒ 门链在生产恒拒（fail-closed，安全默认）。接线：

```csharp
// 2584B 记录字段读取器：需要 Skill.xml 装载面把 +264/+268/+280/+296/+308/+344.. 列读出
// （SkillTableXmlLoader 现只取 Index/Radio/SkillUseType/16 职业旗 —— 扩列属该文件所有者，本轮未动）。
// 扩列就绪后：
CombatPipeline.SkillRecordField = (skill, offset) => SkillRecordStore.Read(skill, offset); // -1 = 无记录
CombatPipeline.SkillRadio = skill => SkillRecordStore.Read(skill, /*Radio 列，原版 +276*/ 276);
CombatPipeline.ResolveEquippedItemId = (idx, slot) => /* 会话背包武器槽 → itemId */;
CombatPipeline.LearnedSkillProbe = (idx, skill) => /* 角色已学技能表 */;
```

### 锚点 ③ —— `SelfTest.cs:8701 VerifyCombatPipeline`（台架断言，见 §四；本轮未改）

## 四、建议补的自测断言（**本次未改 SelfTest.cs**）

1. **Mana 门**：`SkillRecordField = (s,o) => s==1 ? (o==0?1:o==264?100:-1) : -1`；caster Mana=50 ⇒ `CheckSkillMana` false 且 `ManaGateRejects==1`；Mana=200 ⇒ true（基档 100 + MPConsumptionRate 0 ⇒ required=100）。
2. **Class 门**：record(+344+4×Class)=1、ChangeUp=0 ⇒ 过；ChangeUp 无、要求 2 ⇒ `ClassGateRejects==1`；record 值 0 ⇒ 拒（0 = 不允许，非「无需求」—— sub_14003E1B0 的 `!= 0` 判据）。
3. **GuildStatus 怪癖**：mask=0x20、GuildStatus=0x20 ⇒ 过；GuildStatus=0 ⇒ 拒（全等比较，非按位包含）。
4. **武器名单**：`RequiresWeaponCheck(741)==false`、`(2098)==true`、`(49)==true`、`(25)==false` —— sub_140463D80 逐支。
5. **Delay 门**：delay=1000，同 caster t=0 过、t=500 拒（`DelayGateRejects==1`）、t=1000 过；`ResetCounters` 后状态清空。
6. **减伤关/开对偶**：默认 `MitigationEnabled==false` ⇒ 直减且 `MitigationSkipped==1`；开后 Shield=30、damage=50、Defense=10 ⇒ Shield 0、Life −10、`ShieldAbsorbed==1 && ShieldOverflowToHp==1 && DefenseMitigated==1`；`ResetCounters` 把开关复位为 false。
7. **聚合器**：全委托未接线 ⇒ `ValidateSkillUse` false（fail-closed）且 `LearnedCheckSkipped==1`。

## 五、遗留风险（按严重度）

1. **门序弱证据**：ValidateSkillUse 的顺序取自串表注册序，非引擎运行期取证；顺序不同的可观测差异仅在「多门同时不过时哪个计数先涨」。
2. **基档假定**：obj+2780/+2784 = 100、dword_14083F9BC = 100.0f 均无 dump 值 ⇒ Mana/BP 门的数值刻度可能整体偏（形状不受影响）；接线前建议对常量段做一次字节级 dump 复核。
3. **RequireLevel/Leadership/KillPoint 宽容放行**：原版是拒绝门 ⇒ 接线后低等级可放技能，直到三实现体补证（需对 sub_14003E050/E0D0/E110 单独反编译）。
4. **Delay 状态在管线内**（非对象字段）：换图/重登不清（原版存对象上随对象生命周期）；`ResetCounters` 只服务台架。
5. **MitigationEnabled 打开即改爆炸族行为**：94 轮既有断言以直减为前提 ⇒ 翻开前必须先补 §四.6 的对偶断言。
6. **武器尾扫（2098/2099）与快路径**未闭环：宽容方向，登记在计数器。

## 六、验证记录（2026-10，worktree agent-general-purpose-231ad42e，基于 master 033e571 快进）

- `dotnet build S21-GameServer/src/MuServer.GameServer.csproj -c Debug` ⇒ **0 警告 / 0 错误**（TreatWarningsAsErrors=true）。
- `--self-test` ⇒ **SELF-TEST PASSED，ASSERTIONS EXECUTED: 5966**（= 基线，零回归；本轮未加断言，建议见 §四）。
- `--golden-test` ⇒ **GOLDEN-TEST PASSED (31/32，1 已知偏差 live-character-list-amon-53B)**（= 基线；本轮不触帧构造）。
- 备注：worktree 基点原为 ed6e2c9（无 CombatPipeline.cs），已 `git merge --ff-only 033e571` 快进到 master 后实施；未 commit。
