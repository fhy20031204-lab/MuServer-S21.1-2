# Test Bot —— MU S21 协议机器人

> 目标：让一台**不装客户端的进程**按 wire 协议登录、选角、进图、发业务帧，作为服务器的
> 人机（陪玩/填人气）与测试激励源。
> 目录建立：2026-11-04。本次为**搬迁收拢**，代码内容只做路径与链接修正，不改协议行为。

## 目录

```
Test Bot/
├── config.py             集中配置：端口/账号/HWID/GOBJ_BASE/节奏/善后 SQL（env 可覆盖）
├── mu_client_bot.py      L0-L1 层：加密链（仿射/DESX/XOR32）+ CS 选服 + GsClient 会话
├── bot_session.py        ★ 常驻会话：登录→进图→收帧分发→心跳(20s)→断线重连
├── bot_frames.py         L1 帧级 API：send_frame / recv_frame / drain + 场景脚本
├── downlink.py           L2 下行解码注册表：head → 字段事件（未知进桶，带 settled/unverified 分级）
├── world.py              L2 世界模型：自己/周围对象/血量（只吃 downlink 事件，可离线回放）
├── world_check.py        ★ 交叉验收：wire 世界模型 vs 原版内存（坐标/血量 8/8 一致）
├── ab_diff.py            ★ P2 跨侧对拍：同输入跑原版/重写，规范化后只报稳定差异
├── mapdata.py            ★ P3 地基：读 Terrain\*.att 的通行表（可落/安全区/BFS 寻路）
├── walk_dirs.py          8 方向一步可走性活体探针（与地形表互为验证）
├── dual_walk_check.py    ★ 双 bot：A 走、B **纯 wire** 看它走（视野/广播/0x14 联动）
├── viewport_range_probe.py  视野半径实测：A 逐步走开，B 判「第几格看不见」
├── parity_gaps.py        ★ 跨侧差异登记单：validate / list / emit（tier 恒 live-bot）
├── gaps/
│   └── bot_parity_gaps_20261105.json   8 条重写侧差异（机器可读，带证据与复现命令）
├── idle_timeout_probe.py 静默踢线阈值 + 心跳保活实测（wire-only，两段实验）
├── tests/test_codec.py   ★ 离线回归：codec / 122 帧分帧 / 登录金标向量 / 重映射表
├── golden_capture.py     固定输入 → 原版回帧 → golden JSON
├── probe_client.py       只连不登录，看服务端 accept 后主动推什么
├── l6_hello_probe.py     就绪度探针①：两侧 server-hello 形态 + 变量字节采样
├── l6_login_probe.py     就绪度探针②：同一套腿分别登录原版/重写
├── logs/                 运行时 JSONL（bot_frames.jsonl / bot_session.jsonl，gitignored）
├── evidence/             探针实测件（l6_readiness_* / heartbeat_wire_0x10_* / …）
└── docs/
    ├── ROADMAP_20261105.md               下一步开发路线（P0–P5，含验收判据）
    ├── GS客户端链路_总册_20261102.md      机器人 + 客户端链路取证总册
    └── evidence/gs-frame-golden/          金标帧族（AB 对拍 / 会话 state / 坐标轮询）
```

## 快速开始

命令一律**在仓库根执行**（脚本内部用 `__file__` 定位，不依赖 cwd）。

```powershell
# 离线回归：不连服务器，0.2 秒跑完 18 条断言（改 cipher 后第一件事）
python "Test Bot"\tests\test_codec.py

# 常驻会话：登录 → 进图 → 收帧 + 20s 心跳 + 断线重连（--print 逐帧看）
python "Test Bot"\bot_session.py --minutes 5 --print
python "Test Bot"\bot_session.py --port 55911 --minutes 2      # 重写侧同一条腿

# 静默阈值 + 心跳保活实测（两段各一条连接，中间自动冷却）
python "Test Bot"\idle_timeout_probe.py --max 90 --keepalive 60

# 下行解码：golden 122 帧 / 活体会话日志（带 settled/unverified 分级 + unknown 桶）
python "Test Bot"\downlink.py --golden
python "Test Bot"\downlink.py --jsonl "Test Bot"\logs\bot_session_p0.jsonl --unknown

# 世界模型：离线回放日志（自己在哪/身边有谁/多少血）——不连服务器
python "Test Bot"\world.py --jsonl "Test Bot"\logs\bot_session_p0.jsonl --me bot1

# 交叉验收：wire 推出的坐标/血量 vs 原版内存（要 GS pid；会写 MEMB_STAT）
python "Test Bot"\world_check.py --seconds 40 --pid <GS_PID> --me bot1

# 跨侧对拍：同输入跑 55901 与 55911，规范化后只报「两侧各自恒定且不同」的字节
python "Test Bot"\ab_diff.py --seconds 8 --cooldown 25
python "Test Bot"\ab_diff.py --a-log "Test Bot"\logs\ab_original.jsonl --b-log "Test Bot"\logs\ab_rewrite.jsonl

# 地形通行表（离线）：某格能不能站 / 哪几个方向能走 / 怎么绕过去
python "Test Bot"\mapdata.py --map 0 --cell 137 145
python "Test Bot"\mapdata.py --map 0 --dirs 137 145
python "Test Bot"\mapdata.py --map 0 --path 137,148 113,131

# 双 bot：A 走、B 用 wire 看（会写 MEMB_STAT；两个账号机器人，两侧同库注意别并发）
python "Test Bot"\dual_walk_check.py --steps 3 --dir 5 --near 4

# 视野半径：A 逐步走开、B 判在第几格看不见（同上双账号）
python "Test Bot"\viewport_range_probe.py --dirs 5 --max 18

# 跨侧差异登记单（离线）：校验 / 打表 / 导出向量（tier 恒 live-bot，不会顶高 L6）
python "Test Bot"\parity_gaps.py validate
python "Test Bot"\parity_gaps.py list
python "Test Bot"\parity_gaps.py emit --out "Test Bot"\evidence\bot_vectors_20261105.json

# 只读迎宾（零副作用，最适合先验环境）
python "Test Bot"\l6_hello_probe.py

# 双端登录（会写 MEMB_STAT，跑完看「善后」）
python "Test Bot"\l6_login_probe.py

# 采 golden
python "Test Bot"\golden_capture.py

# 走路（发一帧 C1 07 A2 X Y dir|steps）
python "Test Bot"\bot_frames.py --scenario walk --x 138 --y 129 --dir 3 --steps 1

# 走路 + 逐帧读原版对象坐标验证（要 GS pid）
python "Test Bot"\walk_probe.py --pid <GS_PID> --dir 3 --repeat 5 --rotate
```

依赖：Python 3.10+、`cryptography`（DESX/TripleDES；已用 24B 密钥形式，规避 8B 单密钥的移除计划）。

## 现状（2026-11-05 实测）

| 层 | 内容 | 现状 |
|---|---|---|
| L0 连接 | CS 选服 → GS 迎宾 → HWID → 信封登录 | ✅ 原版 55901 与重写 55911 **同一套腿都登录成功**（回 `C1 05 22 FE 01`） |
| L1 会话 | 角色列表 → 选角 → 进图首波 | ✅ |
| L2 感知 | 解下行字段（自身/怪物/地面物品） | 🟡 **纯 wire 已能看自己**：`0x12` 玩家出现（槽/坐标/名字）、`0x13` 对象出现（怪物/NPC 批量）、**`0x14` 对象移除**（= 视野生命周期闭环）、`0x37` **Life+Shield**、`0x27` **Mana**、`0x55 0x57` **五维属性**（52B 重算帧）、`0x3D` 移动广播 —— `world_check.py` 8/8 与内存一致；半解 `0x55` 其余 sub / `0x0D` `0x01` 文本 / `0x0F` 子码 / `0x59` `0x79` `0xD2`；活体字段可用率 **41%+** |
| L3 决策 | 去哪 / 打谁 / 捡什么 | 🟡 **寻路地基已就位**：地形表（`mapdata.py`）能预测可落格并 BFS；双 bot 实测 A 走 3 步、B **纯 wire** 逐步看对（3/3）。决策/战斗选择未做 |
| L4 动作 | 走 / 打 / 捡 / 用 / 加点 | 🟡 走路(`A2`)、动作/攻击(`42`，**真机验证是 C3 信封**)、拾取(`00`) 帧格式全定案；走路真位移；攻击能进门但伤害未落地 |
| L5 生存 | 心跳节奏 / 重连 / 死亡复活 / 背包满 | 🟡 **常驻会话已通**：心跳 20s（wire `0x10`）+ 断线重连，实测 300s 不掉线、0 重连；死亡复活/背包满未做 |
| L6 合规 | anti-hack 四道门（速度/CD/跳跃/距离） | ❌ |
| L7 运维 | 多开 / 编排 / 监控 | 🟡 双开观测已通（`dual_probe.py`） |

**一句话：L1 定版——能上线、能走、能发帧、能观测；战斗（伤害/击杀/掉落/拾取）待解。**

> 下一步：[ROADMAP_20261105.md](docs/ROADMAP_20261105.md) —— 主线是「内存探针 → 纯协议机器人」
> （P0 工程收口/常驻会话 → P1 下行解码 5 族 → P2 跨侧 A/B 对拍），战斗押后到 L2 落地之后。

> 定版范围与六轮战斗尝试的全表见 [总册 §16](docs/GS客户端链路_总册_20261102.md)；
> 机读件 [combat_state_20261104.json](evidence/combat_state_20261104.json)。

## 五个已知坑（踩过，别再踩）

1. **`0xA2` 是无 sub 帧**
   `C1 07 A2 <X> <Y> <dir<<4|steps> <dir<<4>`。多塞一个 sub 会把 X 顶到字节 4，
   服务端按字节 3 取 X ⇒ 当场报 `[AntiHack] Map Move Distance`。
   另一个同名坑：**wire `0x10` 不是走路**，它经重映射落到内码 `0x0E`（心跳）——见坑 #5。
   定案见 [总册 §11](docs/GS客户端链路_总册_20261102.md)。

2. **原版 accept 层有速率准入**
   高频重复连接（实测 0.4s 间隔连 6 次）会被 reset（10054），重写侧不受影响。
   **它是时间窗，等 20–30s 自恢复；DB 没有 IP 封禁表，重启 GS 也能清但没必要。**
   正解：一次登录多帧复用（`--repeat`）。

3. **`GsClient.drain()` 返回 int，不是帧列表**
   要收帧用 `on_frame=` 回调。写成 `for f in drain(...)` 会抛 `TypeError`，
   而脚本 `finally: close()` 会让人误判成“服务端踢线”。

4. **登录会写 `MEMB_STAT`**
   异常退出会留下 `ConnectStat=1`，下次登录超时。善后：

   ```sql
   UPDATE MEMB_STAT SET ConnectStat=0 WHERE memb___id='robot';
   ```

   `bot_session.py --cleanup` 会自动做这一步。

   登录回执 `c1 05 22 fe <code>`：`01` 成功、**`03` = 账号已在游戏内**（双开同号 / 上个会话没断干净）。
   吃到 `03` 后紧接着重连还会撞 accept 限流（实测 25s 后仍 10054）⇒ 双开请用不同账号。

5. **★ 心跳 = wire `0x10`，不是 `0x0E`；不发就 60 秒整被踢**
   原版 `gObjSecondProc` 的看门狗：`state ≥ 2` 时 60s、`state < 2` 时 30s 没收到「活跃帧」即
   `closesocket` + `[60000] Game response error causes conclusion`（伪码 `sub_1404AF910`）。
   刷新它的**唯一**入口是内码 `0x0E`（CGLiveClientRecv），而重映射表里
   **wire `0x10` → 内码 `0x0E`**、wire `0x0E` → 内码 `0x00`（不相干分支）。
   真客户端实发形状：`C1 0C 10 00` + 8B（66 条上行里 38 条是它）。
   ⇒ 用 `bot_session.heartbeat()`（20s 一次），回执 `C1 03 0E`。
   实测件 [heartbeat_wire_0x10_20261105.json](evidence/heartbeat_wire_0x10_20261105.json)。

## ★ 已抓到的重写侧差异（bot 产出，2026-11-05）

| # | 差异 | 严重度 | 证据 |
|---|---|---|---|
| 1 | **不发 `0x12`（玩家出现）** ⇒ 客户端拿不到玩家/自己的外观 | 高 | `ab_diff` 只在原版侧出现 |
| 2 | **不发 `0x37`（Life/Shield 同步）** ⇒ 血条不刷新 | 高 | 同上 |
| 3 | **不发 `0x55`（五维重算帧）** ⇒ 属性面板不更新 | 高 | 同上 |
| 4 | **无 60s 会话看门狗**（`LastLiveTickMs` 只写不读） ⇒ 挂死连接不会自清 | 中 | `heartbeat_wire_0x10_20261105.json` |
| 5 | **视野半径 15 vs 原版 12**（切比雪夫） ⇒ 13~15 格目标会「出现却不消失」 | 高 | `viewport_range_analysis_20261105.json` |
| 6 | **`0x12` 记录里角色名落在 [26..33]**，原版在 **[24..31]**（总长同为 30B，自测抓不到） | 高 | `ab_appear_offset_20261105.json` |
| 7 | `0x13` 对象出现：重写**单条 33B × N**，原版**批量（5 + 28×N）** | 中 | `ab_diff_20261105.json` |
| 8 | `0x0D` 文本尾部 3 字节：原版非零、重写恒 0 | 低（待证语义） | 同上 |

> 机读版：[`gaps/bot_parity_gaps_20261105.json`](gaps/bot_parity_gaps_20261105.json)（8 条，带证据与复现命令）；
> `python "Test Bot"\parity_gaps.py list` 打表，`… emit` 导出 golden-vectors 兼容形状。
> **导出时 tier 恒为 `live-bot`** —— `gs_gap_reconcile.py` 的 L6 判据只认 `live-original`，
> 所以机器人向量不可能把 L6 顶高；这条由 `parity_gaps.emit` 硬编，并有测试复刻该判据逐码验证。

## 与 L6 对拍的关系（口径，别混）

- **能替**：激励端（发帧）、非确定性字段定性、连接/速率类准入面、多客户端对端、被键盘拦下的码。
- **拿不到**：真客户端解码/渲染/消费、客户端自发行为序列、端到端可玩。
- 本目录的 `mu_client_bot.py` 是 `S21-GameServer/src/TransportCipher.cs` 的移植 ⇒
  **上行有独立 oracle（原版接受即证）**，**下行与重写侧同源，不能自证“真客户端能解”**。
- 现状 `L6 = 0/136`，且 `gs_gap_reconcile.py` 的 L6 判据只认“向量 id/source 里出现 `0x<code>`
  且 tier=live-original”，**没有激励来源维度** ⇒ 机器人产的向量会让 L6 假涨，登记前先拆口径。
- 现在有了 `ab_diff.py`：它出的每条差异都自带**激励来源（bot）+ 两侧形状**，
  正好补上缺的那个维度 —— 登记时把 `source=bot` 与 `side=original|rewrite` 一起写进向量，
  就不会和「真客户端抓包」的向量混在一起。

## 外部消费者

- `build/chat-l14-20261104/l14_*.py`（7 个）：2026-11-04 Chat 三轮的双 bot 驱动（build 过程区，
  gitignored，未迁入）。其 `sys.path` 已同步改指本目录，现场可直接复跑。

## 历史

- 2026-10-31：登录链对原生 MUPAK 栈打通（`mu_client_bot.py`）。
- 2026-11-02：帧级 API + 0x0E/0x10 对拍（`bot_frames.py` / `golden_capture.py`）。
- 2026-11-04 上午：双 bot 打穿 GS→EXDS→Chat 三跳。
- 2026-11-04 晚：收拢到本目录；新增两台就绪度探针与实测件。
