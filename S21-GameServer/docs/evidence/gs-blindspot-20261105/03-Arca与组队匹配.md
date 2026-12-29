# GS 盲区取证 · ArcaBattle（2）+ 组队匹配（2）

> 2026-11-05 · 只读。语料：`ida_pseudo/GameServer_pseudo/shard_009.json` / `shard_011.json`
> 工作副本：`pseudo/0x*.c（tools/dump_fn.py 生成）`
> 证据级：**A = 关键段逐行**；**B = 骨架级**。

## 〇、帧面（常量已按小端拆）

| 帧 | 字节 | 长度 | 出处 |
|---|---|---|---|
| 方尖碑/光环状态广播 | `C1 1A F8 49 …` | **26** | `0x140192AC0.c:187-206`（`n1240996545=0x49F81AC1`） |
| 玩家光环状态 | `C1 08 F8 37 <auraIdx> <s1> <s2> <s3>` | **8** | `0x140192AC0.c:271-330`（`n939002049=0x37F808C1`） |
| 组队匹配应答（换队长/删人） | `C1 06 EF 07 <res> <00>` | **6** | `0x140267030.c:101-103/129-131`（`133105345=0x07EF06C1`） |

### 26B 帧的字段（按栈布局直算，A 级）

| 偏移 | 宽度 | 来源 |
|---|---:|---|
| 0..3 | 4 | `C1 1A F8 49` |
| 4..7 | 4 | `v54 = *(u32*)((char*)&unk_144CC99EC + 88*m)`（**推定地图号**，未定名） |
| 8..11 | 4 | `v55 = dword_144CC99F0[22*m]`（**推定光环/方尖碑编号**，未定名） |
| 12 | 1 | `v56`（=1；另一支为 0） |
| 13..16 | 4 | `v57 =  guild id`（`obj+700`） |
| 17..24 | 8 | `v58` = guild 记录 `+4` 起的 8B（公会名前 8B） |
| 25 | 1 | `v59` = guild 记录 `+12` 的字节 |

> 8B 帧：`[4]` = `dword_144CC99F0[22*m]`（光环号），`[5..7]` = 三个光环的状态（0 无 / 1 占 / 2 同会 / 3 异会；异会时原值 +2）。

## 一、`CArcaBattle::SetObelisk` `0x140191FC0`（A 级）

- 先删怪：5 个方尖碑位置上的旧怪（`sub_1404A8540`），日志 `[ArcaBattle][Obelisk] Delete Monster - %d`，并校验 `_bittest(&n524817, idx)`（idx 必须 < 0x13 且位图置位）。
- 遍历方尖碑表（`qword_144CC9EC8` 高 dword = 数量；`qword_144CEFCCC` 高 dword = 被排除的索引，**疑己方/当前索引，未定名**，跳过）。
- 每座方尖碑建 **两个怪物对象**（均 `sub_1403C5F30(map)` + `sub_1403C3150(idx, 603)`）：
  - **Obelisk**：`+180=603`（怪物号）、`+358=map`、`+352/+354=x/y`、`+386/+388/+382/+384` 同坐标镜像、`+380/+381` 字节坐标、`+356=1`、`+130=1`、`+562=0`、`+540=1`、`+572=0`、`+256/+252 = (float)unk_144CC99F4[+88*m]`（**HP 来自配置**）。
  - **Aura**：同门，`+256/+252 = 1.0f`（`1065353216`），坐标取 `byte_144CC9A1C/A20`。
- 记对象号：`qword_144CC9BA4 + 21*idx + 1`（碑）、`si128 + 21*idx + 3`（光环）；日志 `[ArcaBattle] (%d) Obelisk be created.` / `Aura be created.`。

## 二、`ChkAuraUserHover` `0x140192AC0`（A 级）

状态机（每帧/每 tick）：

1. 清零 3 组光环占用表（每碑 84B ×3）。
2. 扫 23000..25999 玩家：在游戏内（`obj+24==3`）且 `obj+128==1`；按 `obj+352/354/358`（x/y/map）匹配三座光环坐标 ⇒ 置占用位、记对象号。
3. 对每碑统计三光环：
   - 三个都占 ⇒ `state=2`；比较三人 `obj+700`（guild）：
     - 不同会 ⇒ `state=1`（争夺）
     - 同会 ⇒ 若 `dword_144CC9BB0[碑]` 变化（新会占下）⇒ 找公会表（红黑树，`n`），找不到记 `[ArcaBattle] Error Can Not Find Guild ChkAuraUserHover() Guild NULL GuildName : %s`；找到则按 `dword_144CC9BB4[碑]==1` 选 `unk_144CC99F8`（OCCUPY HP）或 `unk_144CC99F4`（HP）**回满碑血**（`obj+252`），日志 `Obelisk OCCUPY HP Refill` / `Obelisk HP Refill`。
     - 之后置三光环 `=2`，并 `sub_140196760(2, 0, guild)`。
   - 部分占 ⇒ `state=1`，按 `dword_144CC9BB4` 走 `sub_140196680(...)` 或发 26B 帧。
4. 末尾对每个在游戏玩家（23000..25999）发 8B 光环状态帧；`n8=8` 起，收到后按 `BYTE1` 复位。

**常量**：`dword_144CC99F0[22*m]` 同时用作 26B 帧 `[8..11]` 与 8B 帧 `[4]`；`dword_144CC9BB0/BB4/BB8/BB C` 是每碑的「上次占会 / 模式 / 备用值」。

## 三、组队匹配两件（B 级）

### 3.1 `DGAnsSwapLeader_Proc` `0x140267030`

- 入包：`+4 = OldLeaderIdx`、`+8 = NewLeaderIdx`、`+12 = Result`、`+16 = Type`（:78-87）。
- 非法索引 ⇒ `[PMATCHING_R][ExDBAnsSwapLeader] Invalid Index …`。
- 队伍表 `dword_146DA3340[35*partyId + k]`：`[0]`=人数、`[1..5]`=成员对象号、`[6..10]`=成员次键、`[15]`=标志。
- 门：目标 `obj+24==3`、`obj+128 ∈ {1,6}`、`obj+30 <= 0`、`obj+3432 == 0`。
- 应答 6B `C1 06 EF 07 <res> 00`；`Type==0` 发旧队长、`Type==2` 发新队长（`WORD2=257` ⇒ `[4]=01,[5]=01`）。
- 日志 `[PMATCHING_R][ExDBAnsSwapLeader] PNum:%d, OldLeaderIdx:%d, NewLeaderIdx:%d, Result:%d, Type:%d`。

### 3.2 `DGAnsDelPartyMember_Proc` `0x140266700`

- 门：`obj+24==3`、`obj+128∈{1,6}`、`obj+30<=0`、`obj+3432==0`、包内 `+28` 对象号合法（:76-91）。
- 从包 `+12` 取成员名（`sub_14017B510`），在队伍表按名查找（`sub_140267E00`）；找不到返回。
- `sub_140263650` 执行删除；置 `dword_146DA3340[35*idx+15]=1`；再按 5 个成员槽做一致性检查与后续处理。
- 日志 `[PMATCHING_R][DelPartyMember] PNum:%d, Slot:%d, MemberIdx:%d, MemberName:%s`（串在函数内）。
- 其余分支涉及 `dword_1444D42A8 == 1` 的开关与 `obj+2152` 字段（:284-300）。

## 四、仍未取证

- 26B 帧 `[4..7]`/`[8..11]` 的语义名（地图？光环号？）——只按来源登记，不硬命名。
- `unk_144CC99EC/99F0/99F4/99F8` 的装载者与配置键。
- `dword_146DA3340[6..10]` 的次键含义；`obj+3432` 字段名。
- `sub_140196680/140196760` 的两条公会通知腿。
- `0x140266700` 的完整分支（只读了门与前半段）。

## 五、复跑

```powershell
python -X utf8 tools\dump_fn.py 0x140191FC0 0x140192AC0 0x140266700 0x140267030
python -X utf8 tools\skeleton.py 0x140266700
```