# GS · 第九十八轮：生产接线 + 两个新盲区（2026-10-23）

> **轮次**：第九十八轮（并行 5 路子代理 + 主控落码）。
> **域**：`S21-GameServer/src/`（95 个 .cs / 57,161 行 → 本轮收尾 97 文件 / 58,000+ 行）。
> **真值**：本仓 S21 原版加壳二进制伪码（`ida_pseudo/GameServer_pseudo/shard_*.json`）。
> **口径**：只按**职责与结构**判同异；码值/枚举/偏移不作差异依据；**唯一真值 = 伪码**。

---

## 〇、一句话结论

**本轮 GS 侧的真问题不是「缺功能」，而是「上一轮已实装完但零生产调用者」。**

第九十七轮把战斗门链、公会投影、任务钩子、交易三件套、事件循环骨架都落码并写了台架，
但**一个都没接到生产路径** —— 实测（排除 `SelfTest.cs` / `IntegrationSelfTest.cs`）：

| 类 | 生产引用 | 后果 |
|---|---|---|
| `AntiHackManager` | **0（整类从未实例化）** | 技能 CD / 瞬移距离 / 穿戴职业门三项判定**全是死代码** |
| `QuestObjectiveHooks` | 0 | 任务击杀计数**永不推进**（除扣钱类外所有任务达不到阈值） |
| `GuildProjection` | 0（仅 3 处注释） | 入会申请**恒回常量 `E2 04`** |
| `TradeRollback` | 0 | 交易取消/掉线**无处可滚** |
| `TradeSession` / `TradeAntiDup` | 0（仅三个文件内部互引） | 确认瞬间**无 AntiDup 拦截** |
| `InventoryCointManager` / `QuestWindowsManager` / `Viewport` | 0 | 见 §三 |
| `EventLoop` | 0 | 「定时/状态驱动型全缺」的第二大类缺口无落点 |

⇒ **接线 ≠ 重写**：这些模块的实现本体、门序、字节布局都已取证落码，缺的只是宿主挂点。

---

## 一、本轮已落码（主控在主树完成，三道台架全绿）

### ① 反作弊判定器接线 + 三处形态漂移解耦（`470abfc`）

**根因（两层）**：
1. `AntiHackManager` 整类从未被实例化 ⇒ 三项判定是死代码。
   原版 `0x1402BBC70`（技能 CD）/ `0x1402BCD80`（瞬移距离）/ `0x140390730`（穿戴职业门）**恒执行**。
   这是 `_功能面对照/08` §G1 判定的核心（原文写「**比原判更重**」）。
2. **形态漂移（更隐蔽）**：三项判定开头各有 `if (!_config.WriteAntiHackLog) return true;`
   ⇒ 判定被绑在**日志开关**上 ⇒ **运营关掉日志即静默关闭反作弊**。
   同文件 `CheckMapMoveDistance` / `CheckSkillDelay` / `CheckJumper` 重载 / `AnnounceCheater`
   **已是正确形态**（判定恒执行 · 日志另走）⇒ 照其解耦，不新造形态。

**改动**：
- `AntiHackManager.cs`：删三处日志开关早退；`CheckJumper` / `CheckItemEquip` 的 `_log.Warn`
  包进 `if (_config.WriteAntiHackLog)`；三处补「判定恒执行 · 日志另走」的注释。
- `GameServerHost.cs`：新增 `_antiHack` 字段 + 构造时 `new AntiHackManager(config, log)` +
  `internal` 访问器；`HandleSkillAttack` 内挂**技能 CD 门**。

**挂点口径**：位置 = **技能号归一化之后**（按归一化后的 `skillIndex` 记 CD）、
**12 道释放门链之前**（原版同序：命中即拒、不发技能帧）。
`tDelSeconds` 传 **0** = 不设 CD 阈值（**不臆造阈值**）—— 原版的每图 CD 表
（`dword_1444D43C4[map]`）在本仓**未建模**（配置面无该键），照抄需要那张表；
本轮只把「判定点接通 + 记录最后施放时刻」做实，**阈值留挂账**。

### ② 公会 GS 投影接线（`afd8c4d`）

**根因**：`GuildProjection`（公会求值层，原版 `sub_140364770` 判定序）零生产调用者
⇒ 入会申请恒走常量拒帧 `E2 04`。

**改动**：`GameServerHost.cs`
- 新增 `internal GuildProjection Guilds { get; } = new();`（`Enabled` 默认 false）
- `HandleGuildJoinRequest`：常量拒帧 ⇒ `Guilds.EvaluateJoin(applicant, target)`，
  按 verdict 分派五支（`NotProjected` / `Silent` / `Reject` / `Deferred` / `Accepted`）
- 新增 `BuildGuildPlayerView(session)`：从 `ClientSession` 填求值快照
  （公会号取 0 = 无公会；状态字 `+1164` 取 0；gens 取 0 —— **GS 侧无权威源，不臆造**）

**★ 安全不变量（接线不改变任何现网行为）**：
- `Enabled` 默认 false ⇒ `EvaluateJoin` 短路返回 `NotProjected` ⇒ 走常量回退支
  ⇒ **与接线前逐字节同构**（`E2 04` = `BuildGuildError(4)`）。
- 本仓 GS 侧**无 DS `'0x38'` 回包接收点**（`GuildProtocol.cs:352` 只有 GS→DS 构造器）
  ⇒ 投影恒未灌注 ⇒ 即便 `Enabled` 置真也仍停在「对端无公会 ⇒ `E2 04`」。
- `Accepted` 支：成功帧布局未取证 ⇒ **如实留桩**为常量拒帧 + 日志，**不臆造成功帧**。
- ⇒ 真正解锁还需两件事：① `Enabled` 置真 ② **DS→GS 公会状态回灌**（跨进程链，下一轮）。

### ③ preflight 16 道门全绿（`95d2d50`，L5 产出 + 主控主树复算）

前轮遗留 **7 门红**（G1/G2/G3/G6/G7/G8/G10）已全部偿清。关键在于**根因而非体力**：

- **G3 的根因不是「漏登 470 份」**，而是「三个 `build/` 中间产物目录 + 四个过程工作区
  **未跟踪且未被 `.gitignore` 忽略**」⇒ 落进「已跟踪 ∪ 未跟踪未忽略」范围。
  `.gitignore` 纳入后：漏登 **470 → 0**、VT 控制字节 **15 → 0**。
  ★ **交付物一律不 ignore**（10 份前轮交付档已 `git add` 入库）。
- **G1**：`gs_size_census.py` 的 `GROUPS` 是**硬编码成员表** —— 新 `.cs` 必须归组否则门红。
  补 6 个新文件：`EventLoop`→(1) 骨架层 · `QuestObjectiveHooks`→(2) 角色层 ·
  `GuildProjection`+`Trade` 三件→(3) 物品层；§二 逐文件表 + 三组小计同步回写。
- **G7**：C30 改判（`GameServerHost.cs` 里 `CombatPipeline.` 引用数 0 → 7，因基线已接线）
  ⇒ 改 §四-46 叙述 + 改期望值，**不删行**。
- **G8**：`gs_func_index.py --build` 重生成 944 行自动列。
- **G10**：前轮 28 个未跟踪源码入库 + 1 条删除登记 ⇒ 13 目录逐个闭合（383 == 383）。

⚠ **worktree 法的已知偏差**：worktree 只 checkout **已跟踪**文件 ⇒
凡判据依赖「未跟踪集合」的门（**G3 / G10**）在 worktree 里会**假绿** ⇒ **最终验收必须在主树做**。

---

## 二、两个新盲区的实装（L2：GM 命令族）

`_伪码索引/audit/C` §N-1 判定 GM 命令族是旧账零覆盖的新盲区
（原版 **43 命令 tag / 66 函数 / 9,335 行**；主侧此前只落地 2 个）。

**★ 推翻了「GM 命令是 DEVS 帧」的假设** —— 实为**聊天帧正文以 `/` 开头的文本命令**
（走客户端聊天路径）。这类「连入口方向都搞错」的坑只有真读伪码能避。

产出 **3,508 行**（`b7464b8` + `4b792ba`）：
- `GmCommandProtocol.cs`（898）· `GmCommandHandlers.cs`（1,181）· `GmCommandContext.cs`（495）
  · `SelfTest.GmCommand.cs`（920，含 **140 断言**）
- **74 个 tag 登记**（含未实装者的占位与标注）· **14 个命令实装**
- 实装档：`_功能面对照/game/GS-GM命令族-本轮实装.md`

**★ 跨模块冲突已仲裁（0x0D 通知帧布局）**：
| | 布局 | 证据强度 |
|---|---|---|
| `LuaBridgeHost.BuildNoticePayload` | `C1 <len> <type> <msg>`，len = len+2 | **未取证猜想**（自述「未经一手取证」· 零调用方） |
| L2 按 `sub_1403EB490` 伪码 | `[2]=0x0D` 子码 · len = 正文长+17 · 正文起始偏移 16 | **一手伪码 + 双重交叉验证** |

⇒ **裁决：以伪码为准**；既有函数**实现零改动**（只加 14 行注释交叉引用）。
主控**独立复核通过**（读伪码原文 + 独立验算：栈偏移直算得 13，
但「发送长度 = len+17」+「正文是末字段且含 NUL」两条硬证据 ⇒ 正文起始 = 16，
差 3 字节即 L2 如实登记的「[13..15] 未取证」挂账）。

---

## 三、本轮**确认接不了**的接线点（各有硬阻塞，不臆造）

| 模块 | 阻塞 | 依赖方 |
|---|---|---|
| `QuestObjectiveHooks.MonsterKill` | 触发源是「**怪物死亡**」，而本仓 `GameObject.ObjectType` 只有 `ObjectTypeUser = 1`；`ClientListener.cs:99` 明写「**本重写版未建模怪物/NPC 系统，20,000+ 怪物槽不存在**」 | **L4 缺口**（实体表 + 怪物生命周期）|
| `TradeSession` / `TradeAntiDup` / `TradeRollback` | 三件套（1,261 行）**完全未进宿主**：`TradePartyProtocol` 有**构造器无交易码解析**（只有队伍解析），交易 5 码（`0x36/0x37/0x3A/0x3C/0x3D`）在宿主侧只到「五重门 + 帧层解析 + 不回帧」。完整接线需五层：解析 + 会话状态机 + AntiDup + 回滚 + 交换 | 需一轮完整施工 |
| `MovementProtocol` 步进 | **前轮已接**（`GameServerHost.cs:4632` 已是 `WalkStepIntervalForObject(go, step.Dir)`） | — |
| `InventoryCointManager` / `QuestWindowsManager` / `Viewport` | 依赖数据源（怪物/NPC 槽、任务窗数据源、视口 26,000 槽）在本仓**不存在** | L4 缺口 |

⚠ **`MonsterKill` 若硬接会把 PvP 击杀误当怪物击杀**（`CombatPipeline.SubtractLife` 的
`target` 泛型，含玩家）⇒ **明确不接**。

---

## 四、L3 / L4 的**已取证锚点**（本轮未完成 ⇒ 沉到下轮，**不重做**）

L3（BossZone 三子项）与 L4（GS 世界模拟）本轮**未完成落码**（长时取证 + 各自上游流中断），
但已取得的取证锚点**已在下表固化** ⇒ 下轮直接从此处起手，**不必重新挖**。

### L3 · BossZone 三子项 —— 已定位的函数簇与全局状态变量

**函数簇**（`gs_kw.py Acheron Silvester Magriffi` ⇒ 14 个函数；`shard_013`/`shard_015`）：

| addr | 行 | shard | 原版日志锚（= 伪码里的字符串常量） |
|---|---|---|---|
| `0x1403C1540` | 1101 | 015 | `[LordSilvester][clearbattleinfo] battle finished deleting information` |
| `0x1403CAFE0` | 736 | 015 | `[CoreMagriffi][error] check not found, core magriffi boss index is invalid. (%d)` |
| `0x1403C3DF0` | 410 | 015 | `[LordSilvester][clearbattleinfo] …` |
| `0x1402F9EA0` | 209 | 013 | `[CoreMagriffi][error] exist previous illusion monster. [real: %d, live(%d) / fake…]` |
| `0x1402F97D0` | 203 | 013 | `[CoreMagriffi] die core magriffi illusion monster. (%d) matching boss index (%d)` |
| `0x1403167B0` | 132 | 013 | — |
| `0x140473CF0` | 126 | 017 | — |
| `0x14043F970` | 114 | 016 | — |
| `0x1402B8DD0` | 112 | 012 | — |
| `0x1402B9150` / `0x1402B9290` / `0x1402B9590` / `0x1402B9500` | 64/59/59/30 | 012 | — |
| `0x14007A460` | 48 | 004 | — |

★ **已坐实的机制线索**：
- 原版日志 tag 是 `[LordSilvester]` / `[CoreMagriffi]` **同形** ⇒ **极可能是同一套机制的三份参数化**
  （⇒ 按「配置化」实装，别造三套平行代码）。
- **`illusion monster`（真身/幻影双体）** 是 CoreMagriffi 的关键形态：原版有「前一个幻影是否存在」
  的判定（`[real: %d, live(%d) / fake…]`）与「幻影死亡时按 boss index 配对」
  （`matching boss index (%d)`）⇒ 存在**真身/幻影双体 + 按 boss index 配对**的概念。
- LordSilvester 侧主体现形是 **`clearbattleinfo`**（战斗结束清信息）。

★ **已定位的全局状态变量**（L3 跑 IDA 读出的确切地址，`gs_ida.py` 载荷见
`S21-GameServer/.ida-runs/20261023_180538/_user_payload.py`）：

| 地址 | 语义（L3 标注） |
|---|---|
| `0x140B6EF68` | LordSilvester 战斗标志（word） |
| `0x140B6EF6C` | 上次 tick |
| `0x140B6EF70` | 恢复速率 |
| `0x140B6EF74` | 恢复超时 |
| `0x140B6EF78` | （8 字节，未标注） |

另 L3 用 IDA 追了 8 个相关函数的**调用目标**：
`0x140316300` / `0x1403164F0` / `0x1403167B0` / `0x140473CF0` / `0x1402B8860` / `0x1402B8D10` /
`0x1402F9EA0` / `0x1402F97D0`（载荷见 `.ida-runs/20261023_182225/_user_payload.py`）。
L3 还读过 4 个数据表的原始字节：`0x1406E8FC0`(24B) / `0x1406E8FA0`(32B) /
`0x14083D2E0`(20B) / `0x14083D2F8`(20B)（载荷见 `.ida-runs/20261023_182039/_user_payload.py`）。

### L4 · GS 世界模拟 —— 已定的切面与现成抓手

- **切面已定**：L4 自选「GS 权威实体表 + 怪物生命周期 + 世界 tick」（对应 L4 缺口的头号根因）。
- **现成抓手（不必重造）**：
  - `EventLoop.cs`（804 行）骨架已就绪 —— `EventLoop` / `EventLoopTable` / `EventStateStore` /
    `EventLoopOptions`，四档间隔常量**全部现成**（AI 100ms / 视口 1000ms / 事件 1000ms / 存盘 60000ms），
    `Start()` / `TickOnce(nowMs)` / `CollectDue` 都有 ⇒ **tick 侧应"挂到 EventLoop 的调度项上"，
    不是另造一个 tick 引擎**。骨架档 `game/03-EventLoop骨架.md`。
  - `MapGroundItems.cs`（404 行）已实装地面物品面（`CMapClass` 地面面 300×344B + 状态机 tick 1→2/3..7/8
    + 墓碑≠memset + `CheckItemGive` 门序）⇒ **掉落环节应复用它**。
- **★ 下轮必须先解决的前置（主控已查清）**：
  `GameObject.ObjectType` **只有 `ObjectTypeUser = 1`**；`ClientListener.cs:99` 明写
  「**本重写版未建模怪物/NPC 系统，20,000+ 怪物槽不存在**」⇒
  **怪物实体表是 `QuestObjectiveHooks.MonsterKill` 接线的硬前置**
  （本仓没有怪物 ⇒ 任务击杀计数无法推进；且 `CombatPipeline.SubtractLife` 的 target 泛型含玩家
  ⇒ **硬接会把 PvP 击杀误当怪物击杀**）。

---


## 四之二、主控新造两件仓内工具（已入库，本轮并行提速的关键）

| 工具 | 作用 | 为什么必要 |
|---|---|---|
| `S21-GameServer/tools/gs_kw.py` | 按**函数名 + strings 数组**检索 `gs_map_[A-F].jsonl`（19,496 函数），输出 addr/lines/shard/命中串/src | 直接 grep jsonl 的 `"strings": [...]` **跨行匹配失真**（实测 6 个 GM 关键词只中 1 条）|
| `S21-GameServer/tools/gs_fn.py` | **按地址/正则直抽伪码函数体**（自动定位 shard；`--ctx N` 只看头 N 行） | 伪码 = `ida_pseudo/GameServer_pseudo/shard_NNN.json` 的 dict（key=地址，value=伪码文本，UTF-8）|

实测产出：GM 命令族 11 函数（全在 shard_013）· BossZone 14 函数（shard_013/015）·
攻城面 shard_009 一簇 + shard_003 五个 26 行同族变体 · EventLoop 调度面 `sub_14024E210`（1596 行，shard_011）。

---

## 五、并行组织法（本轮新增，可复用）

**并行子 agent 的唯一可靠隔离 = `git worktree`**（`.wt/gs_laneN`，`git worktree add --detach`）。
走过的三条弯路（**根因都是 `Common/Protocol` 是 ProjectReference、`obj/` 由 MSBuild 共享**）：
① `-p:BaseIntermediateOutputPath` 覆盖 ⇒ CS0579 AssemblyInfo 重复
② `--artifacts-path` ⇒ 同撞 ③ `BaseOutputPath` 外置 ⇒ 同撞。
worktree 天然各带独立 obj ⇒ 实测 5 路可并行 build + `--self-test` 互不干扰。

**5 路切分（文件零重叠）**：
L1 生产接线（独占 `GameServerHost.cs`）· L2 GM 命令族（新建 `Gm*`）·
L3 BossZone 三子项（新建 `BossZone*`）· L4 GS 世界模拟（新建文件）· L5 preflight 门（只改文档）。
**L2/L3/L4 一律不许碰 `GameServerHost.cs` 与 `SelfTest.cs`** ⇒ 零冲突。

**合并**：`git rev-list --reverse --cherry-pick --right-only BASE...HEAD` 筛出
「相对基线新、且主树还没有」的提交再 pick（避免重复应用主树已有提交）。
独立测试类（`SelfTest.*.cs`）由主控统一挂载进 `SelfTest.Run()`（挂点 = `VerifyEventRewardProtocol();` 之后）。

---

## 六、终验基线（合并后复跑）

```
dotnet build MuServer.GameServer.csproj -v q --nologo   → 0 错 0 警（TreatWarningsAsErrors=true）
dotnet run -- --self-test                                 → SELF-TEST PASSED，断言数 5966
dotnet run -- --golden-test                                → GOLDEN-TEST PASSED 31/32
                                                            （1 已知偏差 live-character-list-amon-53B）
preflight.py                                               → PREFLIGHT OK —— 16 道门全过
```
