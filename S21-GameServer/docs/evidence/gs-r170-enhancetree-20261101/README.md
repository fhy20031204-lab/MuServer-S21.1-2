# R170 · S21 GS 强化/被动技能树装载回帧取证（2026-11-01）

> **本文是什么**：`EnhancePassivePoints` 唯一生产者（DG `0x0D/0x31`）的一手取证与落码边界。
> **本文不是什么**：不登记进度（→ `GS缺口总账_2026-10-25.md` §1.2 / G-06·20·26 ③）。
> **取数形态**：离线伪码快照 + PE 段表自解析的调用扫描，不经 IDA 会话。

## 一、原生函数

`CEnhanceSkillTree::DGEnhanceSkillTreeRecv` = **`sub_14028F1A0`**（185 行伪码，
`r170_sub_14028F1A0_enhance_tree_recv.c`）；唯一调用点 = DS 分派器 **`sub_1403423F0` @`0x140342976`**
（`r170_caller.txt`）。另有一条 `sub_1402888B0` 的取址引用（同族加载器，未展开）。

## 二、帧形（DG 方向，DEVS 头 `0x38 / len / 0x0D / sub 0x31`）

| 偏移 | 含义 |
|---|---|
| `[0x0A]` | u16 会话号（`< 0x6590`） |
| `[0x0C]` | 账号串（11B，与 `obj+131` 比对） |
| `[0x18]` | i64 句柄（`-2` 通配；与 `obj+8` 比对） |
| `[0x2C]` | i32 **被动树可用点数池**（→ `obj+4372`） |
| `[0x30]` | **120 × 4B** 强化技能记录（→ `obj+4376`，32B/槽） |
| `[0x210]` | **40 × 4B** 被动技能记录（→ `obj+4384`，32B/槽） |

整帧最小 **688 = 0x2B0** 字节（`528 + 40*4`）。

## 三、记录 4 字节的字段序（由写者日志坐实）

写者 `sub_140464BA0`（`CSkillManager::AddEnhanceSkill`）与 `sub_140464EB0`
（`AddEnhancePassiveSkill`）的失败日志是：

```
[CSkillManager][AddEnhanceSkill][Fail][Account:%s][Name:%s] #1 CheckSkillRequireLevel error index:%d,level:%d,group:%d
```

而调用实参序是 `(key, a4, a5)`，其中 `key = indexLow | indexHigh<<8`、`a4 = rec[1]`、`a5 = rec[3]`
⇒ **记录 = `{ u8 indexLow, u8 level, u8 indexHigh, u8 group }`**。

两条特判（照抄）：
- `indexLow == 0xFF ∧ indexHigh == 0` ⇒ 原版把 indexHigh 改写成 `0xFF` ⇒ 键 `0xFFFF` ⇒ **空槽**；
- 键 `0xFFFF` ⇒ 槽写 `-1`（本仓 `GameObjectEnhanceSkillSlot.Empty`）。
- ⚠ **全零记录（`00 00 00 00`）⇒ 键 0，是「技能 0」这一条真记录，不是空槽** ——
  台架专门钉了这一条，防把未触及的帧尾误当空槽。

## 四、一次性门与收尾

- **一次性门** = `obj+4368`（伪码 `p_n26000[1092]`）：置 1 后同帧**一律直接返回**
  （点数不刷新、槽不重载）。本仓 = `ClientSession.EnhanceSkillTreeLoaded`。
- 收尾三段：`sub_1404018B0`（`+228` 有效旗重建 —— 本仓 `InventoryLedger.RebuildEquipmentOccupiedFlags`
  等价物）· `sub_14028EBC0` · `sub_14028EE90`（后两者**未建模，只登记**）。

## 五、未闭边界（如实登记）

1. **逐槽写者已复刻到第 5 字段（R171）**：`EnhanceSkillSlotWriter.cs` = `sub_14045D970` 的
   `+8` 等级 / `+10` 映射号 / `+12` 技能号 / `+14` 组 / `+16` 定义标记 + 覆盖门
   （`*(u16*)(slot+12) != 0xFFFF ∧ key < 300 ⇒ return 0`）。**仍开**：
   ① 映射号的两级表查（`sub_1403B39C0` 的 `+116` / `sub_14028B6F0` 的 `+196`）未建模
   ⇒ 按原版**最后一条兜底支**取 `mappedIndex = key`；
   ② 槽 `+20` 定义号与 `+24 = 定义号 + 定义号/2` 未建模；
   ③ 写者前置的四门 `#1`~`#4`（等级 / 能量 / 领导力 / 职业，后者含 `obj+183` 与表 `+86` 比对）未建模。
   ⚠ 另记一条**原版行为**：装载槽的 `+16` 恒写 `0xFFFF`，而 `sub_140465260` 的「已登记」判据是
   `marker != 0xFFFF ∨ 残留技能构成有效大师头` ⇒ **装载路径写入的普通技能槽不参与去重**，
   台架专门钉了这条，防把它当成本仓的取舍。
2. **收尾后两段未建模**：`sub_14028EBC0` / `sub_14028EE90`。
3. **DS 侧生产者未验**（跨服）：`0x0D/0x31` 由 DataServer 发出，本仓只做消费侧；
   DS 侧的点数来源与写入时机不在本册范围。

## 六、复现命令

```powershell
cd E:\MU单机\S20S21服务端逆向
python .ida-mcp\_r167_callscan.py 0x14028F1A0
python .ida-mcp\_r167_grep.py 0x140464BA0 0x140464EB0     # 写者日志里的 index/level/group 序
```

台架：`--self-test` 里的 `SelfTestEnhanceSkillTree`（21 条）。

## 七、R172：两个「诚实桩」的门其实被内联在这里

`CombatPipeline.CheckSkillRequireLevel`（`sub_14003E050`）与 `CheckSkillRequireLeadership`
（`sub_14003E0D0`）此前在总账里挂的是「实现体未进 shard 转储 ⇒ 诚实桩、宽容放行」。
但这两道门的判定被**内联**进了 `CSkillManager::AddEnhanceSkill`（`sub_140464BA0`），
全文见 `r172_sub_140464BA0_inline_require_gates.c`：

```c
// #1 CheckSkillRequireLevel
if ( n0xBB7 > 0xBB7
  || (v9 = (_DWORD *)(n3000_0 + 2584LL * n0xBB7), *v9 > 0xBB7u)
  || *((__int16 *)p_n26000 + 92) < v9[73] )      // Level(+184,I16) < 记录+292 ⇒ 拒
// #2 CheckSkillRequireEnergy
if ( (signed int)(p_n26000[61] + p_n26000[73]) < v9[74] )   // Energy(244)+AddEnergy(292) < 记录+296
// #3 CheckSkillRequireLeadership
if ( (signed int)(p_n26000[62] + p_n26000[74]) < v9[75] )   // Leadership(248)+AddLeadership(296) < 记录+300
```

三条都是「**小于即拒**」⇒ 等于需求值必须放行。偏移双向坐实：
`v9[73]/[74]/[75]` = 记录 `+292/+296/+300`（`RecordRequireEnergy = 296` 早已在仓里），
`obj[61..62]` = `Energy@244`/`Leadership@248`、`obj[73..74]` = `AddEnergy@292`/`AddLeadership@296`
（`GameObjectProperties` 定名一致），`*((i16*)obj+92)` = `Level@184(I16)`。

⇒ R172 把 `CheckSkillRequireLevel` / `CheckSkillRequireLeadership` 两道桩换成真实实现，
`CheckSkillRequireClass`（`#4`，`Class@180` + `ChangeUp@183` + 记录 `+344+4×Class`）仓里**本来就已按此实现**。

### 7.1 R173：三份门体直接反汇编（`r173_sub_14003E050_level.txt`）

这三道门的伪码都不在 shard 转储里（`sub_14003E110` 只作为 Lua 全局的函数指针被
`sub_1400685B0` 压栈），但**函数体在镜像里是完整的**，直接反汇编即得 —— 而且互相自洽：

```asm
; sub_14003E050  CheckSkillRequireLevel
14003e072  movsx    eax, word ptr [rcx + 0xb8]      ; Level@184 (I16, 有符号)
14003e079  cmp      eax, dword ptr [r8 + 0x124]     ; 记录 +292
14003e080  setge    al

; sub_14003E0D0  CheckSkillRequireLeadership
14003e0f2  mov      eax, dword ptr [rcx + 0x128]    ; AddLeadership@296
14003e0f8  add      eax, dword ptr [rcx + 0xf8]     ; + Leadership@248
14003e0fe  cmp      eax, dword ptr [r8 + 0x12c]     ; 记录 +300
14003e105  setge    al

; sub_14003E110  CheckSkillRequireKillPoint
14003e132  movzx    eax, byte ptr [rcx + 0xd80]     ; KillCount@3456 (U8, 无符号)
14003e139  cmp      eax, dword ptr [r8 + 0x130]     ; 记录 +304
14003e140  setge    al
```

三份的共同骨架：`cmp edx,0xbb7` → `imul r8, rax, 0xa18`（记录步长 2584）→ `cmp [r8],0xbb7`
（记录自索引）→ 比数值 → `setge`。**四道数值门的记录偏移 = 292 / 296 / 300 / 304**，
相邻且各差 4，与 `_DWORD[73]/[74]/[75]/[76]` 完全对上。
⚠ 一个易错点：等级门用 `movsx`（有符号字）、击杀数门用 `movzx`（无符号字节）——
两者在 255 以上会给出不同答案，台架对 `KillCount = 255` 单独钉了一格。

⇒ R173 据此把最后一道 `CheckSkillRequireKillPoint` 也换成真实实现；
R172 的两道门被同法**独立复核**，逐条相符。台架：`SelfTestSkillRequirements`（21 条）。

